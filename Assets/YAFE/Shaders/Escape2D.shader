// YAFE escape-time 2D fractals: Mandelbrot / Multibrot, Burning Ship, Tricorn
// (Mandelbar), Celtic, each with its Julia version.
//
// Variants (all multi_compile_local, so every combination exists at runtime):
//   formula   : _FORMULA_MANDEL _FORMULA_BURNINGSHIP _FORMULA_TRICORN _FORMULA_CELTIC
//   plane     : (none) = parameter plane (z0 = 0, c = pixel), _JULIA = z0 = pixel, c = _Seed
//   precision : (none) = float, degree 2 fast path
//               _GENERAL_DEGREE = float, integer degree 2..8 (_Degree) by repeated multiplication
//               _DEEP_ZOOM = emulated double precision (double-single), degree 2 only
//               _PERTURB = perturbation of a reference orbit (docs/deep-zoom/DESIGN.md): Mandelbrot plane
//                          and Julia sets, degree 2, view sizes below 1e-9. With another formula it is the
//                          float path. On the Mandelbrot plane without _ORBIT_TRAP a series skips the first
//                          iterations (section 16 of that document).
//   colouring : _ORBIT_TRAP adds the orbit-trap distance to the loop
// 4 * 2 * 4 * 2 = 64 variants, each one a tight loop (the perturbation loop has one branch: the rebase).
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
            #pragma multi_compile_local __ _GENERAL_DEGREE _DEEP_ZOOM _PERTURB
            #pragma multi_compile_local __ _ORBIT_TRAP

            #include "Include/YAFE2DCommon.cginc"
            #include "Include/YAFEComplex.cginc"
            #include "Include/YAFEDoubleSingle.cginc"
            #include "Include/YAFEPalette.cginc"

            // Perturbation path: (c - C) / U of this pixel, its offset from the reference point in units of U, as two
            // double-single numbers.
            // With a pixel grid (a render target of a known size) the offset is that of the exact pixel centre.
            // Without one it comes from the texture coordinate, which is a float: its last bit is 6e-8 of the
            // view, and the interpolation of the GPU adds to that (the design takes 1e-6 of the view as the limit).
            inline void ds_perturbOffset(float2 uv, out float2 dx, out float2 dy) {
                if (_PerturbGrid.x > 0.5) {
                    // Pixel index + 0.5 - size / 2: a whole number or a half, exact in a float.
                    float2 k = floor(uv * _PerturbGrid.xy) + 0.5 - 0.5 * _PerturbGrid.xy;
                    dx = ds_add(ds_mul(float2(k.x, 0.0), float2(_PerturbStep.x, _PerturbStep.z)), float2(_PerturbView.z, _PerturbGrid.z));
                    dy = ds_add(ds_mul(float2(k.y, 0.0), float2(_PerturbStep.y, _PerturbStep.w)), float2(_PerturbView.w, _PerturbGrid.w));
                } else {
                    float2 f = (uv - 0.5) * _PerturbView.xy;
                    dx = ds_add(float2(f.x, 0.0), float2(_PerturbView.z, _PerturbGrid.z));
                    dy = ds_add(float2(f.y, 0.0), float2(_PerturbView.w, _PerturbGrid.w));
                }
            }

            // Sum of two double-single numbers with one error-free step. Its error is 2^-48 of the larger
            // operand (ds_add: of the result). That is sufficient in the loop below: each operand is a product
            // or a sum with that error already.
            inline float2 ds_addFast(float2 a, float2 b) {
                float2 s = ds_twoSum(a.x, b.x);
                s.y = ds_opaque(s.y + (a.y + b.y));
                return ds_quickTwoSum(s.x, s.y);
            }

            // ds_mul with the Dekker splits of a.x and b.x as parameters (ah = ds_split(a.x), bh = ds_split(b.x)).
            // The loop below uses each factor in two products, so it splits each factor one time.
            inline float2 ds_mulSplit(float2 a, float2 ah, float2 b, float2 bh) {
                float p = ds_opaque(a.x * b.x);
                float e1 = ds_opaque(ah.x * bh.x - p);
                float e2 = ds_opaque(e1 + ah.x * bh.y);
                float e3 = ds_opaque(e2 + ah.y * bh.x);
                float lo = ds_opaque(e3 + ah.y * bh.y + (a.x * b.y + a.y * b.x));
                return ds_quickTwoSum(p, lo);
            }

            // (sx + i sy) = (sx + i sy) * (qx + i qy), four double-single numbers. qxh and qyh are the splits of q.
            inline void ds_mulComplex(inout float2 sx, inout float2 sy, float2 qx, float2 qxh, float2 qy, float2 qyh) {
                float2 sxh = ds_split(sx.x), syh = ds_split(sy.x);
                float2 nx = ds_addFast(ds_mulSplit(sx, sxh, qx, qxh), -ds_mulSplit(sy, syh, qy, qyh));
                float2 ny = ds_addFast(ds_mulSplit(sx, sxh, qy, qyh), ds_mulSplit(sy, syh, qx, qxh));
                sx = nx;
                sy = ny;
            }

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
                    // _Seed is the true c (FractalGPU.GetViewPortY reads Burning Ship with the flip).
                    float2 cx = ds_from(_Seed.x);
                    float2 cy = ds_from(_Seed.y);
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
            #elif defined(_PERTURB) && defined(_FORMULA_MANDEL) && !defined(_JULIA)
                // The pixel is c = C + dc and its orbit is z(n) = Z(m) + d, where Z is the orbit of the
                // reference point C (a texture). The delta is kept as s = d / U, so that a float holds it
                // at a view size of 1e-30:   s' = (2 Z + d) s + dc / U,   d = U s.
                // s, Z and dc / U are double-single numbers (float2(high, low) for each of Re and Im).
                // One float is not sufficient: a rounding error of 6e-8 in each of 3000 iterations moves
                // the pixel by more than 1e-5 of the view, and that changes the iteration count of every
                // tenth pixel where the set is chaotic at the size of a pixel.
                float2 dcx, dcy;
                ds_perturbOffset(i.uv, dcx, dcy);
                float2 sx = float2(0.0, 0.0), sy = float2(0.0, 0.0);
                float4 Z = float4(0.0, 0.0, 0.0, 0.0);    // Z(m): xy = high parts, zw = low parts
                float m = 0.0;
                float last = _RefInfo.z - 1.0;            // index of the last orbit value
                float unit = _PerturbUnit.x, perUnit = _PerturbUnit.y;
                #if !defined(_ORBIT_TRAP)
                    // Skip iterations (section 16): the delta after the first _SeriesInfo.x iterations is a
                    // polynomial in q = dc / P, the same for all pixels of a disc. No pixel of the disc escapes or
                    // rebases in that part. A pixel outside the disc starts at iteration 0.
                    float2 qx = dcx * _SeriesInfo.y, qy = dcy * _SeriesInfo.y;     // P is a power of two: exact
                    if (_SeriesInfo.x > 0.5 && qx.x * qx.x + qy.x * qy.x <= _SeriesInfo.z) {
                        float2 qxh = ds_split(qx.x), qyh = ds_split(qy.x);
                        sx = _SeriesTerms[15].xz;
                        sy = _SeriesTerms[15].yw;
                        for (int j = 14; j >= 0; j--) {
                            ds_mulComplex(sx, sy, qx, qxh, qy, qyh);
                            sx = ds_addFast(sx, _SeriesTerms[j].xz);
                            sy = ds_addFast(sy, _SeriesTerms[j].yw);
                        }
                        ds_mulComplex(sx, sy, qx, qxh, qy, qyh);
                        m = _SeriesInfo.x;
                        n = m;
                        iters -= (int)(m + 0.5);
                        Z = yafe_refOrbit(m);
                    }
                #endif
                for (int k = 0; k < iters; k++) {
                    // W = 2 Z + d. U is a power of two, so d = U s is exact in both parts. The sums go
                    // through the bit-cast barrier of ds_twoSum, so the compiler cannot join U s with the
                    // products below (s * s is above the float range).
                    float2 wx = ds_addFast(float2(2.0 * Z.x, 2.0 * Z.z), sx * unit);
                    float2 wy = ds_addFast(float2(2.0 * Z.y, 2.0 * Z.w), sy * unit);
                    float2 wxh = ds_split(wx.x), wyh = ds_split(wy.x);
                    float2 sxh = ds_split(sx.x), syh = ds_split(sy.x);
                    float2 nx = ds_addFast(ds_addFast(ds_mulSplit(wx, wxh, sx, sxh), -ds_mulSplit(wy, wyh, sy, syh)), dcx);
                    float2 ny = ds_addFast(ds_addFast(ds_mulSplit(wx, wxh, sy, syh), ds_mulSplit(wy, wyh, sx, sxh)), dcy);
                    sx = nx;
                    sy = ny;
                    m += 1.0;
                    Z = yafe_refOrbit(m);
                    zf = Z.xy + float2(sx.x, sy.x) * unit;
                    #if defined(_ORBIT_TRAP)
                        trap = min(trap, yafe_trapDistance(zf));
                    #endif
                    if (dot(zf, zf) > _BailoutSq) { escaped = true; break; }
                    n += 1.0;
                    // Rebase: when z is smaller than the delta (the sum Z + d cancels: a glitch), or at
                    // the end of the reference orbit, z becomes the delta and the orbit starts again at
                    // Z(0) = 0. The test uses z / U and the largest components: no small number is squared.
                    float2 zs = Z.xy * perUnit + float2(sx.x, sy.x);
                    if (max(abs(zs.x), abs(zs.y)) < max(abs(sx.x), abs(sy.x)) || m >= last) {
                        sx = ds_add(float2(Z.x, Z.z) * perUnit, sx);
                        sy = ds_add(float2(Z.y, Z.w) * perUnit, sy);
                        Z = float4(0.0, 0.0, 0.0, 0.0);
                        m = 0.0;
                    }
                }
                float logDeg = 0.69314718;
            #elif defined(_PERTURB) && defined(_FORMULA_MANDEL) && defined(_JULIA)
                // A Julia set (docs/deep-zoom/DESIGN.md, section 15): all pixels have the same c, and a pixel
                // is a start value. Its orbit is z(n) = Z(m) + d with   s' = (2 Z + d) s,   d = U s:
                // the loop above without dc / U. The delta starts as the offset of the pixel from the
                // reference point.
                // The texture has two orbits: the orbit of 0 for the seed from texel 0, and after it the orbit
                // of the reference point. A pixel starts on the second one. A rebase puts it on the orbit of
                // 0 (it needs Z(0) = 0), and there it stays.
                float2 sx, sy;
                ds_perturbOffset(i.uv, sx, sy);
                float m = _RefStart.x;
                float last = _RefStart.y;                 // index of the last value of the orbit of the pixel
                float4 Z = yafe_refOrbit(m);              // Z(m): xy = high parts, zw = low parts
                float unit = _PerturbUnit.x, perUnit = _PerturbUnit.y;
                for (int k = 0; k < iters; k++) {
                    // W = 2 Z + d, as in the loop above (the same barrier against s * s).
                    float2 wx = ds_addFast(float2(2.0 * Z.x, 2.0 * Z.z), sx * unit);
                    float2 wy = ds_addFast(float2(2.0 * Z.y, 2.0 * Z.w), sy * unit);
                    float2 wxh = ds_split(wx.x), wyh = ds_split(wy.x);
                    float2 sxh = ds_split(sx.x), syh = ds_split(sy.x);
                    float2 nx = ds_addFast(ds_mulSplit(wx, wxh, sx, sxh), -ds_mulSplit(wy, wyh, sy, syh));
                    float2 ny = ds_addFast(ds_mulSplit(wx, wxh, sy, syh), ds_mulSplit(wy, wyh, sx, sxh));
                    sx = nx;
                    sy = ny;
                    m += 1.0;
                    Z = yafe_refOrbit(m);
                    zf = Z.xy + float2(sx.x, sy.x) * unit;
                    #if defined(_ORBIT_TRAP)
                        trap = min(trap, yafe_trapDistance(zf));
                    #endif
                    if (dot(zf, zf) > _BailoutSq) { escaped = true; break; }
                    n += 1.0;
                    // Rebase: when z is smaller than the delta, or at the end of the orbit of the pixel, z
                    // becomes the delta and the pixel goes to the start of the orbit of 0.
                    float2 zs = Z.xy * perUnit + float2(sx.x, sy.x);
                    if (max(abs(zs.x), abs(zs.y)) < max(abs(sx.x), abs(sy.x)) || m >= last) {
                        sx = ds_add(float2(Z.x, Z.z) * perUnit, sx);
                        sy = ds_add(float2(Z.y, Z.w) * perUnit, sy);
                        Z = float4(0.0, 0.0, 0.0, 0.0);
                        m = 0.0;
                        last = _RefInfo.z - 1.0;
                    }
                }
                float logDeg = 0.69314718;
            #else
                float2 p = off - _Pan.xy;
                #if defined(_FORMULA_BURNINGSHIP)
                    p.y = -p.y;
                #endif
                #if defined(_JULIA)
                    float2 z = p;
                    float2 c = _Seed.xy;   // the true c, also for Burning Ship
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
