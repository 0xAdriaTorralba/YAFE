// YAFE escape-time 2D fractals: Mandelbrot / Multibrot, Burning Ship, Tricorn
// (Mandelbar), Celtic, each with its Julia version.
//
// Variants (all multi_compile_local, so every combination exists at runtime):
//   formula   : _FORMULA_MANDEL _FORMULA_BURNINGSHIP _FORMULA_TRICORN _FORMULA_CELTIC
//   plane     : (none) = parameter plane (z0 = 0, c = pixel), _JULIA = z0 = pixel, c = _Seed
//   precision : (none) = float, degree 2 fast path
//               _GENERAL_DEGREE = float, integer degree 2..8 (_Degree) by repeated multiplication
//               _DEEP_ZOOM = emulated double precision (double-single), degree 2 only
//   colouring : _ORBIT_TRAP adds the orbit-trap distance to the loop
// 4 * 2 * 3 * 2 = 48 variants, each one a tight loop without per-iteration branches.
Shader "YAFE/Escape2D" {
    Properties {
        _MainTex ("Texture (unused, RawImage needs it)", 2D) = "white" {}
        _PaletteTex ("Palette", 2D) = "white" {}
    }
    SubShader {
        // UI material (RawImage on a Screen Space - Camera canvas): the Transparent queue keeps the
        // canvas hierarchy order, so the page background is drawn first and the fractal on top.
        // (In the Geometry queue with ZWrite Off the later background covered the image.)
        Tags { "RenderType"="Opaque" "Queue"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        LOD 100
        Cull Off ZWrite Off

        Pass {
            CGPROGRAM
            #pragma vertex yafe_vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _FORMULA_MANDEL _FORMULA_BURNINGSHIP _FORMULA_TRICORN _FORMULA_CELTIC
            #pragma multi_compile_local __ _JULIA
            #pragma multi_compile_local __ _GENERAL_DEGREE _DEEP_ZOOM
            #pragma multi_compile_local __ _ORBIT_TRAP

            #include "Include/YAFE2DCommon.cginc"
            #include "Include/YAFEComplex.cginc"
            #include "Include/YAFEDoubleSingle.cginc"
            #include "Include/YAFEPalette.cginc"

            float4 frag (yafe_v2f i) : SV_Target {
                float2 off = yafe_pixelOffset(i.uv);
                int iters = yafe_iterations();
                float n = 0.0;
                bool escaped = false;
                float trap = 1e20;
                float2 zf = float2(0.0, 0.0);

            #if defined(_DEEP_ZOOM)
                // Pixel position = centre (double-single) + offset (float).
                float2 px = ds_add(_CenterDS.xy, ds_from(off.x));
                float2 py = ds_add(_CenterDS.zw, ds_from(off.y));
                #if defined(_FORMULA_BURNINGSHIP)
                    py = -py;   // flip so the ship is upright (imaginary axis down)
                #endif
                #if defined(_JULIA)
                    float2 zx = px, zy = py;
                    float2 cx = ds_from(_Seed.x);
                    #if defined(_FORMULA_BURNINGSHIP)
                        float2 cy = ds_from(-_Seed.y);
                    #else
                        float2 cy = ds_from(_Seed.y);
                    #endif
                #else
                    float2 zx = float2(0.0, 0.0), zy = float2(0.0, 0.0);
                    float2 cx = px, cy = py;
                #endif
                for (int k = 0; k < iters; k++) {
                    #if defined(_FORMULA_BURNINGSHIP)
                        zx = ds_abs(zx);
                        zy = ds_abs(zy);
                    #endif
                    float2 x2 = ds_sqr(zx);
                    float2 y2 = ds_sqr(zy);
                    float2 im = ds_mul(zx, zy) * 2.0;   // *2 is exact on both parts
                    float2 re = ds_sub(x2, y2);
                    #if defined(_FORMULA_CELTIC)
                        re = ds_abs(re);
                    #endif
                    #if defined(_FORMULA_TRICORN)
                        im = -im;
                    #endif
                    zx = ds_add(re, cx);
                    zy = ds_add(im, cy);
                    zf = float2(zx.x, zy.x);
                    #if defined(_ORBIT_TRAP)
                        trap = min(trap, yafe_trapDistance(zf));
                    #endif
                    if (dot(zf, zf) > _BailoutSq) { escaped = true; break; }
                    n += 1.0;
                }
                float logDeg = 0.69314718;
            #else
                float2 p = off - _Pan.xy;
                #if defined(_FORMULA_BURNINGSHIP)
                    p.y = -p.y;
                #endif
                #if defined(_JULIA)
                    float2 z = p;
                    #if defined(_FORMULA_BURNINGSHIP)
                        float2 c = float2(_Seed.x, -_Seed.y);
                    #else
                        float2 c = _Seed.xy;
                    #endif
                #else
                    float2 z = float2(0.0, 0.0);
                    float2 c = p;
                #endif
                #if defined(_GENERAL_DEGREE)
                    int deg = yafe_degree();
                    float logDeg = _LogDegree;
                #else
                    float logDeg = 0.69314718;
                #endif
                for (int k = 0; k < iters; k++) {
                    #if defined(_FORMULA_BURNINGSHIP)
                        z = abs(z);
                    #elif defined(_FORMULA_TRICORN)
                        z = cconj(z);
                    #endif
                    #if defined(_GENERAL_DEGREE)
                        float2 w = cpowi(z, deg);
                    #else
                        float2 w = csqr(z);
                    #endif
                    #if defined(_FORMULA_CELTIC)
                        w.x = abs(w.x);
                    #endif
                    z = w + c;
                    #if defined(_ORBIT_TRAP)
                        trap = min(trap, yafe_trapDistance(z));
                    #endif
                    if (dot(z, z) > _BailoutSq) { escaped = true; break; }
                    n += 1.0;
                }
                zf = z;
            #endif
                return yafe_shade(escaped, n, zf, logDeg, trap);
            }
            ENDCG
        }
    }
}
