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

#endif
