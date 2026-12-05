// YAFE 3D raymarcher (image effect driven by RaymarchController).
//
// One fragment shader, one compiled variant per fractal (keywords), so the
// distance estimator (DE) is not branched per step:
//   _FRACTAL_MANDELBULB  power-N Mandelbulb (atan2, correct dr)
//   _FRACTAL_SIERPINSKI  folded Sierpinski tetrahedron (exact tetra DE at the last level)
//   _FRACTAL_MENGER      bounded Menger sponge (iq)
//   _FRACTAL_MANDELBOX   Mandelbox (box fold + sphere fold)
//   _FRACTAL_QUATJULIA   quaternion Julia set, 3D slice w = 0
//   _FRACTAL_KIFS        Menger-type kaleidoscopic IFS (Knighty) with a twist per fold
// Options: _SOFT_SHADOWS, _AMBIENT_OCCLUSION (keywords); fog, palette, colour
// mode, epsilon, max steps, power and fractal parameters (uniforms).
// Normals: tetrahedral 4-sample gradient of the SAME DE that was marched.
Shader "Fractals/3DScene"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _FRACTAL_MANDELBULB _FRACTAL_SIERPINSKI _FRACTAL_MENGER _FRACTAL_MANDELBOX _FRACTAL_QUATJULIA _FRACTAL_KIFS
            #pragma multi_compile_local __ _SOFT_SHADOWS
            #pragma multi_compile_local __ _AMBIENT_OCCLUSION

            #include "UnityCG.cginc"

            uniform sampler2D _MainTex;
            uniform float4 _MainTex_TexelSize;

            uniform float4x4 _CameraInvViewMatrix;
            uniform float4x4 _FrustumCornersES;
            uniform float4 _CameraWS;
            uniform float3 _LightDir;       // direction the light travels (SunLight.forward)

            uniform float _Power;           // Mandelbulb power
            uniform float _FractalIters;    // DE iterations
            uniform float _MaxSteps;        // raymarch steps
            uniform float _HitEpsilon;      // hit threshold, relative to the ray distance
            uniform float _MaxDistance;
            uniform float _BoundRadius;     // bounding sphere of the fractal (world units)

            uniform float _ShadowSoftness;
            uniform float _FogDensity;
            uniform float4 _FogColor;
            uniform float4 _BackgroundColor;
            uniform float _ColorMode3D;     // 0 = classic (master look), 1 = lit palette
            uniform float4 _CosA, _CosB, _CosC, _CosD;
            uniform float _PaletteOffset;

            uniform float4 _QuatC;
            uniform float _MandelboxScale;
            uniform float _MandelboxMinRadius;
            uniform float _KifsAngle;
            uniform float _KifsScale;

            struct appdata
            {
                // z holds the index of the _FrustumCornersES row (see RaymarchController.CustomGraphicsBlit)
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 ray : TEXCOORD1;
            };

            v2f vert (appdata v)
            {
                v2f o;
                half index = v.vertex.z;
                v.vertex.z = 0.1;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv.xy;
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0)
                    o.uv.y = 1 - o.uv.y;
                #endif
                float3 ray = _FrustumCornersES[(int)index].xyz;
                ray /= abs(ray.z);
                o.ray = mul((float3x3)_CameraInvViewMatrix, ray);
                return o;
            }

            // ---------------------------------------------------------------- helpers

            float sdBox(float3 p, float3 b)
            {
                float3 d = abs(p) - b;
                return min(max(d.x, max(d.y, d.z)), 0.0) + length(max(d, 0.0));
            }

            int fractalIters()
            {
                return (int)(_FractalIters + 0.5);
            }

            // ---------------------------------------------------------------- distance estimators
            // Each returns float2(distance, orbit trap value used for colouring).

            float2 deMandelbulb(float3 p)
            {
                float3 z = p;
                float dr = 1.0;
                float r = length(z);
                float trap = 1e10;
                int iters = fractalIters();
                for (int i = 0; i < iters; i++)
                {
                    r = length(z);
                    if (r > 2.0) break;
                    r = max(r, 1e-6);
                    float theta = acos(clamp(z.z / r, -1.0, 1.0));
                    float phi = atan2(z.y, z.x);
                    float rp1 = pow(r, _Power - 1.0);
                    dr = rp1 * _Power * dr + 1.0;
                    float zr = rp1 * r;
                    theta *= _Power;
                    phi *= _Power;
                    float st = sin(theta);
                    z = zr * float3(st * cos(phi), st * sin(phi), cos(theta)) + p;
                    trap = min(trap, dot(z, z));
                }
                r = max(length(z), 1e-6);
                return float2(0.5 * log(r) * r / dr, trap);
            }

            float sdTetra(float3 p)
            {
                float m = max(max(-p.x - p.y - p.z, p.x + p.y - p.z), max(-p.x + p.y + p.z, p.x - p.y + p.z));
                return (m - 1.0) * 0.57735027;
            }

            // Sierpinski and Menger are drawn at 0.75 scale so they fit the default camera (z = -3).
            #define YAFE_IFS_SIZE 0.75

            float2 deSierpinski(float3 z)
            {
                z /= YAFE_IFS_SIZE;
                float trap = 1e10;
                int iters = fractalIters();
                float scaleAcc = YAFE_IFS_SIZE;
                for (int i = 0; i < iters; i++)
                {
                    if (z.x + z.y < 0.0) z.xy = -z.yx;
                    if (z.x + z.z < 0.0) z.xz = -z.zx;
                    if (z.y + z.z < 0.0) z.zy = -z.yz;
                    z = z * 2.0 - 1.0;
                    scaleAcc *= 0.5;
                    trap = min(trap, dot(z, z));
                }
                return float2(sdTetra(z) * scaleAcc, trap);
            }

            float2 deMenger(float3 p)
            {
                p /= YAFE_IFS_SIZE;
                float d = sdBox(p, float3(1.0, 1.0, 1.0));
                float s = 1.0;
                float trap = 0.0;
                int iters = fractalIters();
                for (int m = 0; m < iters; m++)
                {
                    float3 ps = p * s;
                    float3 a = ps - 2.0 * floor(ps * 0.5) - 1.0;
                    s *= 3.0;
                    float3 r = abs(1.0 - 3.0 * abs(a));
                    float da = max(r.x, r.y);
                    float db = max(r.y, r.z);
                    float dc = max(r.z, r.x);
                    float c = (min(da, min(db, dc)) - 1.0) / s;
                    if (c > d)
                    {
                        d = c;
                        trap = (float)(m + 1);
                    }
                }
                return float2(d * YAFE_IFS_SIZE, trap);
            }

            float2 deMandelbox(float3 p)
            {
                // Evaluated in a scaled space so the corners of the fractal sit at radius ~1.3.
                // Measured bounding cube half-size: 2 for scale < -1, 2(s+1)/(s-1) for scale > 1.
                float halfSize = _MandelboxScale > 1.0 ? 2.0 * (_MandelboxScale + 1.0) / (_MandelboxScale - 1.0) : 2.0;
                float fit = halfSize * 1.7320508 / 1.3;
                float3 q = p * fit;
                float3 z = q;
                float dr = 1.0;
                float minR2 = _MandelboxMinRadius * _MandelboxMinRadius;
                float trap = 1e10;
                int iters = fractalIters();
                for (int i = 0; i < iters; i++)
                {
                    z = clamp(z, -1.0, 1.0) * 2.0 - z;
                    float r2 = dot(z, z);
                    trap = min(trap, r2);
                    if (r2 < minR2)
                    {
                        float t = 1.0 / minR2;
                        z *= t;
                        dr *= t;
                    }
                    else if (r2 < 1.0)
                    {
                        float t = 1.0 / r2;
                        z *= t;
                        dr *= t;
                    }
                    z = z * _MandelboxScale + q;
                    dr = dr * abs(_MandelboxScale) + 1.0;
                }
                return float2(length(z) / abs(dr) / fit, trap);
            }

            float4 qsqr(float4 a)
            {
                return float4(a.x * a.x - dot(a.yzw, a.yzw), 2.0 * a.x * a.yzw);
            }

            float4 qmul(float4 a, float4 b)
            {
                return float4(a.x * b.x - dot(a.yzw, b.yzw), a.x * b.yzw + b.x * a.yzw + cross(a.yzw, b.yzw));
            }

            float2 deQuatJulia(float3 p)
            {
                // Scalar running derivative: |d(q^2)| = 2|q||dq| for quaternions, so
                // |dz|^2 is multiplied by 4|z|^2 each step (iq). DE = 0.25 sqrt(m2/dm2) log(m2).
                float4 z = float4(p, 0.0);
                float m2 = dot(z, z);
                float dm2 = 1.0;
                float trap = 1e10;
                int iters = fractalIters();
                for (int i = 0; i < iters; i++)
                {
                    dm2 *= 4.0 * m2;
                    z = qsqr(z) + _QuatC;
                    m2 = dot(z, z);
                    trap = min(trap, m2);
                    if (m2 > 256.0) break;
                }
                return float2(0.25 * sqrt(m2 / max(dm2, 1e-20)) * log(max(m2, 1e-6)), trap);
            }

            // Menger-type kaleidoscopic IFS (Knighty): fold into x >= y >= z >= 0, twist about z,
            // then scale 3 towards the corner (1, 1, 1). Twist 0 gives the Menger sponge; other
            // angles give kaleidoscopic variants. DE: box of the last level, scaled back.
            float2 deKIFS(float3 z)
            {
                z /= YAFE_IFS_SIZE;
                float s, c;
                sincos(_KifsAngle, s, c);
                float scale = _KifsScale;
                float trap = 1e10;
                float scaleAcc = YAFE_IFS_SIZE;
                float shift = 0.5 * (scale - 1.0) / scale;
                int iters = fractalIters();
                for (int i = 0; i < iters; i++)
                {
                    z = abs(z);
                    if (z.x < z.y) z.xy = z.yx;
                    if (z.x < z.z) z.xz = z.zx;
                    if (z.y < z.z) z.yz = z.zy;
                    z.xy = float2(c * z.x - s * z.y, s * z.x + c * z.y);
                    z.z -= shift;
                    z.z = -abs(z.z);
                    z.z += shift;
                    z.x = scale * z.x - (scale - 1.0);
                    z.y = scale * z.y - (scale - 1.0);
                    z.z = scale * z.z;
                    scaleAcc /= scale;
                    trap = min(trap, dot(z, z));
                }
                return float2(sdBox(z, float3(1.0, 1.0, 1.0)) * scaleAcc, trap);
            }

            float2 map(float3 p)
            {
            #if defined(_FRACTAL_MANDELBULB)
                return deMandelbulb(p);
            #elif defined(_FRACTAL_SIERPINSKI)
                return deSierpinski(p);
            #elif defined(_FRACTAL_MENGER)
                return deMenger(p);
            #elif defined(_FRACTAL_MANDELBOX)
                return deMandelbox(p);
            #elif defined(_FRACTAL_QUATJULIA)
                return deQuatJulia(p);
            #else
                return deKIFS(p);
            #endif
            }

            // ---------------------------------------------------------------- lighting

            float3 calcNormal(float3 p, float h)
            {
                const float2 k = float2(1.0, -1.0);
                return normalize(k.xyy * map(p + k.xyy * h).x +
                                 k.yyx * map(p + k.yyx * h).x +
                                 k.yxy * map(p + k.yxy * h).x +
                                 k.xxx * map(p + k.xxx * h).x);
            }

            float calcSoftShadow(float3 ro, float3 rd, float tmin, float tmax)
            {
                float res = 1.0;
                float t = tmin;
                for (int i = 0; i < 48; i++)
                {
                    float h = map(ro + rd * t).x;
                    res = min(res, _ShadowSoftness * h / t);
                    t += clamp(h, 0.002, 0.25);
                    if (res < 0.002 || t > tmax) break;
                }
                return saturate(res);
            }

            float calcAO(float3 p, float3 n)
            {
                float occ = 0.0;
                float sca = 1.0;
                for (int i = 0; i < 5; i++)
                {
                    float hr = 0.01 + 0.12 * (float)i / 4.0;
                    float dd = map(n * hr + p).x;
                    occ += (hr - dd) * sca;
                    sca *= 0.95;
                }
                return saturate(1.0 - 3.0 * occ);
            }

            float3 palette(float t)
            {
                return _CosA.rgb + _CosB.rgb * cos(6.28318530718 * (_CosC.rgb * t + _CosD.rgb));
            }

            // Ray / sphere entry and exit distances; x > y means no hit.
            float2 boundingSphere(float3 ro, float3 rd, float radius)
            {
                float b = dot(ro, rd);
                float c = dot(ro, ro) - radius * radius;
                float h = b * b - c;
                if (h < 0.0) return float2(1.0, -1.0);
                h = sqrt(h);
                return float2(max(-b - h, 0.0), -b + h);
            }

            float4 trace(float3 ro, float3 rd)
            {
                float3 bg = _BackgroundColor.rgb;
                float2 bounds = boundingSphere(ro, rd, _BoundRadius);
                if (bounds.x > bounds.y) return float4(bg, 1.0);

                float tmax = min(bounds.y, _MaxDistance);
                float t = bounds.x;
                int maxSteps = (int)(_MaxSteps + 0.5);
                int steps = 0;
                bool hit = false;
                float2 res = float2(0.0, 0.0);
                for (int i = 0; i < maxSteps; i++)
                {
                    res = map(ro + rd * t);
                    steps = i;
                    if (res.x < _HitEpsilon * max(t, 0.05))
                    {
                        hit = true;
                        break;
                    }
                    t += res.x;
                    if (t > tmax) break;
                }
                if (!hit) return float4(bg, 1.0);

                float3 p = ro + rd * t;
                float3 n = calcNormal(p, max(_HitEpsilon * t, 1e-5) * 0.5);
                float stepRatio = (float)steps / max(_MaxSteps, 1.0);

                float3 col;
                if (_ColorMode3D < 0.5)
                {
                    // Classic: the master look (step count + normal, high contrast).
                    float3 c = saturate(1.0 - stepRatio + n);
                    col = pow(c, 6.2);
                }
                else
                {
                    float3 l = normalize(-_LightDir);
                    float occ = 1.0;
                #if defined(_AMBIENT_OCCLUSION)
                    occ = calcAO(p, n);
                #endif
                    float sh = 1.0;
                #if defined(_SOFT_SHADOWS)
                    sh = calcSoftShadow(p + n * 0.002, l, 0.01, 3.0);
                #endif
                    float trapT = sqrt(max(res.y, 0.0));
                    float3 baseCol = saturate(palette(trapT * 0.6 + _PaletteOffset));
                    float diff = saturate(dot(n, l)) * sh;
                    float amb = 0.35 + 0.15 * n.y;
                    float3 h = normalize(l - rd);
                    float spe = pow(saturate(dot(n, h)), 24.0) * sh * 0.35;
                    // Step-count darkening: a cheap cavity hint that also works without AO.
                    float cavity = 1.0 - 0.5 * stepRatio;
                    col = baseCol * (amb * occ + diff * 0.9) * cavity + spe;
                    col = pow(saturate(col), 0.4545);
                }
                // Exponential-squared fog towards the fog colour.
                float fog = 1.0 - exp(-_FogDensity * t * t);
                col = lerp(col, _FogColor.rgb, saturate(fog));
                return float4(col, 1.0);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 rd = normalize(i.ray.xyz);
                float3 ro = _CameraWS.xyz;
                return trace(ro, rd);
            }
            ENDCG
        }
    }
}
