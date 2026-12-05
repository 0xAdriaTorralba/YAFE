// YAFE Henriksen algorithm on the GPU, same rules as the CPU version
// (MandelbrotCPU / JuliaCPU.ComputeConvergenceHenriksenColor):
//   Mandelbrot : track dz/dc. When the Newton step |z_n / z_n'| < tol, c is
//                close to a nucleus (centre of a hyperbolic component) -> black.
//   _JULIA     : track dz/dz0. When the Newton step for z_n(w) = w,
//                (w - z_n) / (z_n' - 1), is below tol, w is close to a periodic
//                point -> black (only after 5 iterations, as on the CPU).
//   escaped (|z| > 500) -> colour by iteration count (any colour mode),
//   otherwise          -> (184, 28, 74).
// tol = view width / detail, computed in C# (_HenriksenTol).
Shader "YAFE/Henriksen2D" {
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

            #include "Include/YAFE2DCommon.cginc"
            #include "Include/YAFEComplex.cginc"
            #include "Include/YAFEPalette.cginc"

            float _HenriksenTol;

            float4 frag (yafe_v2f i) : SV_Target {
                float2 p = yafe_pixelOffset(i.uv) - _Pan.xy;
                int iters = yafe_iterations();
                int deg = max(yafe_degree(), 2);
                float fdeg = (float)deg;
                float tol = _HenriksenTol;
                bool found = false;
                float n = 0.0;
            #if defined(_JULIA)
                float2 w = p;
                float2 z = p;
                float2 c = _Seed.xy;
            #else
                float2 z = float2(0.0, 0.0);
                float2 c = p;
            #endif
                float2 dz = float2(1.0, 0.0);
                for (int it = 0; it < iters; it++) {
                    float2 zd1 = cpowi(z, max(deg - 1, 1));
                    if (deg == 1) zd1 = float2(1.0, 0.0);
            #if defined(_JULIA)
                    dz = fdeg * cmul(zd1, dz);
            #else
                    dz = fdeg * cmul(zd1, dz) + float2(1.0, 0.0);
            #endif
                    z = cmul(zd1, z) + c;
                    if (dot(z, z) > 250000.0) {
                        return yafe_shade(true, n, z, log(fdeg), 0.0);
                    }
            #if defined(_JULIA)
                    float2 d1 = dz - float2(1.0, 0.0);
                    if (dot(d1, d1) > 1e-24) {
                        float2 eps = cdiv(w - z, d1);
                        if (abs(eps.x) < tol && abs(eps.y) < tol) { found = true; break; }
                    }
            #else
                    float2 eps = cdiv(z, dz);
                    if (dot(eps, eps) < tol * tol) { found = true; break; }
            #endif
                    n += 1.0;
                }
            #if defined(_JULIA)
                if (found && n > 5.0) return float4(0.0, 0.0, 0.0, 1.0);
            #else
                if (found) return float4(0.0, 0.0, 0.0, 1.0);
            #endif
                return float4(184.0 / 255.0, 28.0 / 255.0, 74.0 / 255.0, 1.0);
            }
            ENDCG
        }
    }
}
