// YAFE colouring for the 2D GPU fractals.
//
// _ColorMode (float uniform, see YAFE.GPU.FractalCatalog.ColorModes):
//   0 = legacy "Colormap 1 (Sin)"   integer iteration count (master look)
//   1 = legacy "Colormap 2 (Cos)"
//   2 = legacy "Colormap 3 (Tan)"
//   3 = smooth iteration count -> cosine gradient (iq: a + b*cos(2pi(c*t + d)))
//   4 = smooth iteration count -> palette texture (_PaletteTex, 256x1, repeat)
//   5 = orbit trap (point)  -> palette texture (needs keyword _ORBIT_TRAP)
//   6 = orbit trap (line)   -> palette texture (needs keyword _ORBIT_TRAP)
//  -1 = no colour: the result of the loop (iterations, escaped, last z) for the tests, on a float target
// The mode branch runs once per pixel after the iteration loop, on a uniform,
// so it costs almost nothing compared with the loop.
//
// _InsideMode: 0 = black, 1 = _InsideColor, 2 = palette by final |z|.
#ifndef YAFE_PALETTE_INCLUDED
#define YAFE_PALETTE_INCLUDED

sampler2D _PaletteTex;
float _ColorMode;
float _PaletteOffset;
float _PaletteScale;
float _CycleSpeed;
float4 _CosA;
float4 _CosB;
float4 _CosC;
float4 _CosD;
float _InsideMode;
float4 _InsideColor;
float4 _TrapParams;   // xy = trap point, z = line angle (radians), w = trap colour scale

inline float yafe_cycle() {
    return _PaletteOffset + _Time.y * _CycleSpeed;
}

inline float3 yafe_cosinePalette(float t) {
    return _CosA.rgb + _CosB.rgb * cos(YAFE_TAU * (_CosC.rgb * t + _CosD.rgb));
}

inline float3 yafe_texturePalette(float t) {
    // tex2Dlod: no derivatives needed, so it is valid inside dynamic branches.
    return tex2Dlod(_PaletteTex, float4(frac(t), 0.5, 0, 0)).rgb;
}

// Continuous ("normalised") iteration count, no histogram needed.
// n = escape iteration, z = first orbit point outside the bailout radius.
inline float yafe_smoothIter(float n, float2 z, float logDegree) {
    float lz = max(log(dot(z, z)) * 0.5, 1e-6);
    return n + 1.0 - log(lz) / logDegree;
}

// Distance from z to the orbit trap (point or line), used inside the loop.
inline float yafe_trapDistance(float2 z) {
    float2 d = z - _TrapParams.xy;
    if (_ColorMode > 5.5) {
        float2 nrm = float2(-sin(_TrapParams.z), cos(_TrapParams.z));
        return abs(dot(d, nrm));
    }
    return length(d);
}

// One return only: early returns here gave a false "potentially uninitialized" warning on Metal.
inline float4 yafe_inside(float2 z) {
    float3 rgb = float3(0.0, 0.0, 0.0);
    if (_InsideMode > 1.5) {
        rgb = yafe_texturePalette(length(z) * 0.5 + yafe_cycle()) * 0.6;
    } else if (_InsideMode > 0.5) {
        rgb = _InsideColor.rgb;
    }
    return float4(rgb, 1.0);
}

// escaped: the orbit left the bailout radius at iteration n.
inline float4 yafe_shade(bool escaped, float n, float2 z, float logDegree, float trap) {
    // Probe output (the tests compare iteration counts with a reference calculation).
    if (_ColorMode < -0.5) return float4(n, escaped ? 1.0 : 0.0, z.x, z.y);
    if (_ColorMode < 2.5) {
        // Legacy colormaps: exact formula of the master shaders. A pixel that does not escape is black.
        // The black is a multiplication by 0, and not a choice between the colour and black. For such a choice the
        // GLSL that Unity generates for WebGL has a bit AND of the colour with `escaped`, and it keeps `escaped`
        // in a float variable as the bits 0xFFFFFFFF: a NaN. The Metal backend of the browsers changes the bits of
        // a NaN, and the AND kept only the exponent and the first bit of each channel (local issue 55).
        // `escaped ? 1.0 : 0.0` is an AND with the bits of 1.0, which gives 1.0 for each NaN.
        // WebGlShaderCodeTests reads the generated GLSL.
        // The colour goes to the range 0 to 1 before the multiplication: an infinite value of tan() times 0 is a
        // NaN, and not black. A value out of that range has no place in a picture with 8 bits for each channel (the
        // view cache, the tiles of an export, the video frames, the thumbnails), so the range does not change those.
        float3 s;
        if (_ColorMode < 0.5)      s = sin(float3(n / 4.0, n / 5.0, n / 7.0));
        else if (_ColorMode < 1.5) s = cos(float3(n / 4.0, n / 5.0, n / 7.0));
        else                       s = tan(float3(n / 4.0, n / 5.0, n / 7.0));
        float lit = escaped ? 1.0 : 0.0;
        return float4(saturate(s / 4.0 + 0.75) * lit, 1.0);
    }
    if (_ColorMode > 4.5) {
        // Orbit trap colouring is defined for every pixel (inside and outside).
        float t = sqrt(trap) * _TrapParams.w + yafe_cycle();
        float shade = escaped ? 1.0 : 0.75;
        return float4(yafe_texturePalette(t) * shade, 1.0);
    }
    if (!escaped) return yafe_inside(z);
    float mu = yafe_smoothIter(n, z, logDegree);
    float t = mu * _PaletteScale + yafe_cycle();
    float3 col = _ColorMode < 3.5 ? yafe_cosinePalette(t) : yafe_texturePalette(t);
    return float4(saturate(col), 1.0);
}

#endif
