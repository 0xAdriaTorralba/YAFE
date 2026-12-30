// YAFE shared vertex stage and view uniforms for the 2D GPU fractal shaders.
// The view mapping is the one of the master shaders, so the C# side
// (FractalGPU) and the coordinate read-out stay unchanged:
//     c = (uv - 0.5) * _Zoom.xy * (1, _Aspect) - _Pan.xy
#ifndef YAFE_2D_COMMON_INCLUDED
#define YAFE_2D_COMMON_INCLUDED

#include "UnityCG.cginc"

float4 _Zoom;          // xy = view size (zoom, zoom)
float4 _Pan;           // xy = pan (the view centre is -_Pan)
float4 _CenterDS;      // view centre (-_Pan) as double-single: (x.hi, x.lo, y.hi, y.lo)
float _Aspect;
float _Iterations;     // floats on purpose: Material.SetInt stores floats anyway
float _BailoutSq;      // squared escape radius
float _Degree;
float _LogDegree;      // log(_Degree), for the smooth iteration count
float4 _Seed;          // Julia constant / Newton relaxation / Phoenix c (xy)

// Perturbation path (_PERTURB, the deep zoom of the Mandelbrot set and of its Julia sets): docs/deep-zoom/DESIGN.md.
// A full precision sampler: the loop needs the 24 bits of each channel. On the targets where the shader compiler
// knows precisions (GLSL ES, Metal on mobile devices) a plain sampler2D is a low precision sampler.
sampler2D_float _RefTex;   // reference orbit: texel m = Z(m) as (Re, Im, low part of Re, low part of Im),
                           // 2048 texels in a row, point sampled
float4 _RefInfo;       // x = 1 / 2048, y = 1 / rows, z = number of values of the orbit that starts at texel 0
float4 _RefStart;      // _JULIA: the orbit of the reference point comes after the orbit of 0.
                       // x = index of its first value, y = index of its last value
float4 _PerturbView;   // xy = view extents / U, zw = (view centre - reference point) / U
float4 _PerturbGrid;   // xy = size of the render target in pixels (0 = not known), zw = low part of _PerturbView.zw
float4 _PerturbStep;   // one pixel of the grid / U: xy = high part, zw = low part
float4 _PerturbUnit;   // x = U, the unit of the deltas (a power of two), y = 1 / U

// The skip of iterations (section 16), for the Mandelbrot plane without orbit traps.
float4 _SeriesTerms[16]; // the terms of the series, in units of U: (Re, Im, low part of Re, low part of Im)
float4 _SeriesInfo;    // x = iterations to skip (0 = no skip), y = U / P: the series is a sum in dc / P,
                       // z = the square of the radius of its disc, in units of P

struct yafe_appdata {
    float4 vertex : POSITION;
    float2 texcoord : TEXCOORD0;
};

struct yafe_v2f {
    float4 vertex : SV_POSITION;
    float2 uv : TEXCOORD0;
};

yafe_v2f yafe_vert(yafe_appdata v) {
    yafe_v2f o;
    o.vertex = UnityObjectToClipPos(v.vertex);
    o.uv = v.texcoord;
    return o;
}

// Offset of this pixel from the view centre (full relative precision even at deep zoom).
inline float2 yafe_pixelOffset(float2 uv) {
    return (uv - 0.5) * _Zoom.xy * float2(1.0, _Aspect);
}

inline int yafe_iterations() {
    return (int)(_Iterations + 0.5);
}

inline int yafe_degree() {
    return (int)(_Degree + 0.5);
}


// Z(m) of the reference orbit: xy = Z as floats, zw = the rest of Z below the floats (Z = xy + zw).
// m is a whole number below 2^24, so the row and the column are exact.
inline float4 yafe_refOrbit(float m) {
    float row = floor(m * _RefInfo.x);
    float col = m - row * 2048.0;
    return tex2Dlod(_RefTex, float4((col + 0.5) * _RefInfo.x, (row + 0.5) * _RefInfo.y, 0.0, 0.0));
}

#endif
