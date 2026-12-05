// YAFE Newton fractal for p(z) = z^d - 1 (d = _Degree, 3..8).
//   z(n+1) = z(n) - a * p(z) / p'(z)
//   plain  : a = 1 (basins of attraction of the d roots of unity)
//   _JULIA : a = 1 + _Seed.xy (relaxed / generalised Newton; the seed comes
//            from a click on the left panel, like the Julia seed)
// Colour: hue = index of the root reached, brightness = convergence speed.
Shader "YAFE/Newton2D" {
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

            float4 frag (yafe_v2f i) : SV_Target {
                float2 z = yafe_pixelOffset(i.uv) - _Pan.xy;
                int iters = yafe_iterations();
                int deg = max(yafe_degree(), 3);
                float fdeg = (float)deg;
            #if defined(_JULIA)
                float2 a = float2(1.0, 0.0) + _Seed.xy;
            #else
                float2 a = float2(1.0, 0.0);
            #endif
                float n = 0.0;
                bool converged = false;
                for (int it = 0; it < iters; it++) {
                    // Away from the roots (|z| > 2 or |z| < 0.5) use the same Newton step written
                    // without z^d:  z - (z^d - 1) / (d z^(d-1)) = z - (z - (1/z)^(d-1)) / d.
                    // Near the origin z^(d-1) ~ 0 throws the step to |z| ~ 1e13..1e35; with z^d and
                    // |f|^2 that overflows float (Inf, then NaN). The reciprocal form stays finite.
                    float r2 = dot(z, z);
                    if (r2 < 1e-10) {
                        // |z| < 1e-5 (z = 0 is the critical point): move radially to |z| = 1e-5 so
                        // (1/z)^(d-1) <= 1e35 stays finite and the basin angle is kept.
                        z = r2 > 0.0 ? z * (1e-5 * rsqrt(r2)) : float2(1e-5, 0.0);
                        r2 = 1e-10;
                    }
                    if (r2 > 4.0 || r2 < 0.25) {
                        float2 u = cpowi(cdiv(float2(1.0, 0.0), z), deg - 1);
                        z -= cmul(a, z - u) / fdeg;
                        n += 1.0;
                        continue;
                    }
                    // 0.5 <= |z| <= 2: the roots (|z| = 1) are here; usual form plus the convergence test.
                    float2 zd1 = cpowi(z, deg - 1);
                    float2 f = cmul(zd1, z) - float2(1.0, 0.0);
                    if (dot(f, f) < 1e-10) { converged = true; break; }
                    float2 fp = fdeg * zd1;
                    z -= cmul(a, cdiv(f, fp));
                    n += 1.0;
                }
                if (!converged) return yafe_inside(z);
                // Root index: the roots of z^d = 1 sit at angles 2*pi*k/d.
                float k = floor(atan2(z.y, z.x) * fdeg / YAFE_TAU + 0.5);
                k = k - fdeg * floor(k / fdeg);
                float t = k / fdeg + yafe_cycle();
                float3 col = _ColorMode > 3.5 ? yafe_texturePalette(t) : yafe_cosinePalette(t);
                float shade = 0.2 + 0.8 * exp(-n * 0.08);
                return float4(saturate(col) * shade, 1.0);
            }
            ENDCG
        }
    }
}
