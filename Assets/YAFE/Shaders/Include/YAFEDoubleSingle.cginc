// YAFE emulated double precision ("double-single" / float-float arithmetic).
//
// A value is stored as float2(hi, lo) with value = hi + lo and |lo| <= ulp(hi)/2.
// This gives ~48 bits of mantissa (about 1e-14 relative), enough for zooms to
// ~1e-11 on the Mandelbrot set, versus ~1e-5 with plain 32-bit floats.
//
// Compiler caveat. Error-free transformations such as e = b - ((a + b) - a) are
// algebraically zero, so a compiler that re-associates floating point (fast
// math: Metal by default, some GLSL drivers / ANGLE back-ends) removes them.
// Measured with Hidden/YAFE/DSProbe on Metal (Apple M1 Max, Unity 2021.3):
//   * the classic "uniform ONE" trick (multiply by a uniform 1.0) was NOT
//     enough: QuickTwoSum and the Dekker split collapsed to lo = 0;
//   * the HLSL `precise` qualifier did not change that either.
// What works: a bit-cast barrier on every intermediate,
//     ds_opaque(x) = asfloat(asuint(x) ^ mask),  mask = asuint(_DSOne) ^ asuint(1.0)
// The mask is 0 at runtime (C# sets _DSOne = 1), but the compiler cannot know
// it, and floating-point algebra cannot see through an integer XOR. So every
// rounding step happens exactly where it is written. Bit casts exist in GLSL ES
// 3.0 (floatBitsToUint / uintBitsToFloat), so this also works on WebGL 2.
// FMA contraction of a*b+c stays harmless (it only makes error terms more exact).
#ifndef YAFE_DOUBLE_SINGLE_INCLUDED
#define YAFE_DOUBLE_SINGLE_INCLUDED

uniform float _DSOne;

// Identity at runtime, opaque to the optimiser.
inline float ds_opaque(float x) {
    uint mask = asuint(_DSOne) ^ 0x3f800000u;
    return asfloat(asuint(x) ^ mask);
}

// Error-free sum of two floats (Knuth TwoSum).
inline float2 ds_twoSum(float a, float b) {
    float s = ds_opaque(a + b);
    float v = ds_opaque(s - a);
    float sv = ds_opaque(s - v);
    float da = ds_opaque(a - sv);
    float db = ds_opaque(b - v);
    return float2(s, da + db);
}

// Error-free sum when |a| >= |b| (Dekker QuickTwoSum).
inline float2 ds_quickTwoSum(float a, float b) {
    float s = ds_opaque(a + b);
    float sa = ds_opaque(s - a);
    return float2(s, b - sa);
}

// Dekker split of a float into two 12-bit halves.
inline float2 ds_split(float a) {
    float t = ds_opaque(4097.0 * a);
    float ta = ds_opaque(t - a);
    float hi = ds_opaque(t - ta);
    return float2(hi, a - hi);
}

// Error-free product of two floats (Dekker TwoProduct).
inline float2 ds_twoProd(float a, float b) {
    float p = ds_opaque(a * b);
    float2 sa = ds_split(a);
    float2 sb = ds_split(b);
    float e1 = ds_opaque(sa.x * sb.x - p);
    float e2 = ds_opaque(e1 + sa.x * sb.y);
    float e3 = ds_opaque(e2 + sa.y * sb.x);
    return float2(p, e3 + sa.y * sb.y);
}

inline float2 ds_add(float2 a, float2 b) {
    float2 s = ds_twoSum(a.x, b.x);
    float2 t = ds_twoSum(a.y, b.y);
    s.y = ds_opaque(s.y + t.x);
    s = ds_quickTwoSum(s.x, s.y);
    s.y = ds_opaque(s.y + t.y);
    return ds_quickTwoSum(s.x, s.y);
}

inline float2 ds_neg(float2 a) {
    return -a;
}

inline float2 ds_sub(float2 a, float2 b) {
    return ds_add(a, -b);
}

inline float2 ds_mul(float2 a, float2 b) {
    float2 p = ds_twoProd(a.x, b.x);
    p.y = ds_opaque(p.y + (a.x * b.y + a.y * b.x));
    return ds_quickTwoSum(p.x, p.y);
}

inline float2 ds_sqr(float2 a) {
    float2 p = ds_twoProd(a.x, a.x);
    p.y = ds_opaque(p.y + 2.0 * a.x * a.y);
    return ds_quickTwoSum(p.x, p.y);
}

inline float2 ds_abs(float2 a) {
    return a.x < 0.0 ? -a : a;
}

inline float2 ds_from(float a) {
    return float2(a, 0.0);
}

#endif
