// YAFE Phoenix fractal (Ushiki): z(n+1) = z(n)^2 + c + p * z(n-1)
//   parameter plane : z0 = z(-1) = 0, c = pixel, p = _PhoenixP.xy
//   _JULIA          : z0 = pixel, z(-1) = 0, c = _Seed.xy, p = _PhoenixP.xy
//                     (classic Phoenix: c = 0.5667, p = -0.5)
Shader "YAFE/Phoenix2D" {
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
            #pragma multi_compile_local __ _JULIA
            #pragma multi_compile_local __ _ORBIT_TRAP

            #include "Include/YAFE2DCommon.cginc"
            #include "Include/YAFEComplex.cginc"
            #include "Include/YAFEPalette.cginc"

            float4 _PhoenixP;

            float4 frag (yafe_v2f i) : SV_Target {
                float2 p = yafe_pixelOffset(i.uv) - _Pan.xy;
                int iters = yafe_iterations();
            #if defined(_JULIA)
                float2 z = p;
                float2 c = _Seed.xy;
            #else
                float2 z = float2(0.0, 0.0);
                float2 c = p;
            #endif
                float2 zPrev = float2(0.0, 0.0);
                float2 k = _PhoenixP.xy;
                float n = 0.0;
                bool escaped = false;
                float trap = 1e20;
                for (int it = 0; it < iters; it++) {
                    float2 zNext = csqr(z) + c + cmul(k, zPrev);
                    zPrev = z;
                    z = zNext;
                    #if defined(_ORBIT_TRAP)
                        trap = min(trap, yafe_trapDistance(z));
                    #endif
                    if (dot(z, z) > _BailoutSq) { escaped = true; break; }
                    n += 1.0;
                }
                return yafe_shade(escaped, n, z, 0.69314718, trap);
            }
            ENDCG
        }
    }
}
