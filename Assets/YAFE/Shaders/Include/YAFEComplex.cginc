// YAFE complex arithmetic helpers (float2 = re, im).
// Shared by all 2D GPU fractal shaders. GLES3 / Metal / D3D safe.
#ifndef YAFE_COMPLEX_INCLUDED
#define YAFE_COMPLEX_INCLUDED

#define YAFE_TAU 6.28318530718

inline float2 cmul(float2 a, float2 b) {
    return float2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x);
}

inline float2 csqr(float2 a) {
    return float2(a.x * a.x - a.y * a.y, 2.0 * a.x * a.y);
}

inline float2 cdiv(float2 a, float2 b) {
    float d = dot(b, b);
    return float2(a.x * b.x + a.y * b.y, a.y * b.x - a.x * b.y) / max(d, 1e-30);
}

inline float2 cconj(float2 a) {
    return float2(a.x, -a.y);
}

// z^n for an integer 1 <= n <= 8 by repeated multiplication.
// The loop bound is a compile-time constant and the exit uses a uniform value,
// so all pixels take the same path (no divergence) and GLES3 accepts it.
inline float2 cpowi(float2 z, int n) {
    float2 p = z;
    [unroll]
    for (int k = 1; k < 8; k++) {
        if (k >= n) break;
        p = cmul(p, z);
    }
    return p;
}

#endif
