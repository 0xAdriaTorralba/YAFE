/* A model of the perturbation loop of the YAFE shader, in C with 32 bit floats (docs/deep-zoom/DESIGN.md,
 * section 15). It checked the method for Julia sets before the shader was written.
 *
 * The model does what Escape2D.shader does with _PERTURB: the reference orbits are calculated with many digits
 * (GMP, 192 fraction bits, as YAFE.Numerics.DeepOrbit) and stored as pairs of floats; the loop of a pixel uses
 * real arithmetic only, with the double-single sums and products of YAFEDoubleSingle.cginc. A C compiler
 * without fast math does each real operation as it is written, which is what the bit-cast barrier of the
 * shader gives on a GPU.
 *
 * Build:  clang -O2 -ffp-contract=off -o shader_model Scripts/deepzoom/shader_model.c -I/opt/homebrew/include -L/opt/homebrew/lib -lgmp -lpthread
 *         With -DWIDE each number of the loop is a pair of 64 bit floats (about 104 bits), not a pair of 32 bit
 *         floats (about 48 bits). That is not the shader: it shows which differences come from the method and
 *         which from the 48 bits.
 * Use:    shader_model [julia <seed x> <seed y>] <centre x> <centre y> <view width> <pixels> <iterations> <radius> <output file> [option ...]
 * Options:
 *   unit=<e>        the unit of the deltas is 2^e. Without it: the Mandelbrot plane has the unit of the app,
 *                   2^(floor(log2(width)) + 24); the Julia plane has 2^-83.
 *   ref=<ax>,<ay>   the reference point is the view centre + (ax, ay) view widths (0,0 without it)
 *   direct=1        Julia plane: no orbit of 0. A rebase goes to direct iteration with double-single numbers.
 *                   This is not the method; it shows what the orbit of 0 is for.
 *   series=<K>      skip iterations with a series of K terms (section 16). The method of the app has K = 16.
 *   series48=1      the series uses the orbit values as pairs of floats (48 bits). Without it: as doubles.
 *   bla=<bits>      skip iterations with a table of linear steps, each with an error of 2^-bits or less (section 16).
 *                   This is not the method; it counts the steps of the other known method.
 *   check=<n>       with series: compare n x n pixels with their exact orbits at the end of the skip
 *   denormals=0     a result below the smallest normal float (2^-126) is 0, as a GPU can do it (Apple silicon and
 *                   x86 only; other computers ignore the option)
 *   threads=<n>     4 without it
 *
 * Output file: the .gpu format of bar.py (int32 width, height, N; then for each pixel, bottom row first, 4 float32:
 * count, escaped, Re z, Im z of the last iteration). bar.py compare reads it.
 * To stderr: the number of rebases by each rule, the smallest and the largest |s| of the image, and the passes of the
 * loop: their mean for a pixel, and the mean over blocks of 8 x 8 pixels of the largest number in the block (a GPU
 * draws pixels in groups, and a group waits for its slowest pixel).
 */
#include <fenv.h>
#include <gmp.h>
#include <math.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define FRACTION_BITS 192
#define END_RADIUS 256

/* ---------------------------------------------------------------- double-single, as YAFEDoubleSingle.cginc */

#ifdef WIDE
typedef double real;
#define SPLITTER 134217729.0            /* 2^27 + 1 */
#define LARGEST 1.0e300
#else
typedef float real;
#define SPLITTER 4097.0f                /* 2^12 + 1 */
#define LARGEST 3.0e38f
#endif

typedef struct { real x, y; } f2;       /* x = high part, y = low part */

static inline f2 mk(real x, real y) { f2 r; r.x = x; r.y = y; return r; }
static inline f2 scale(f2 a, real k) { return mk(a.x * k, a.y * k); }
static inline f2 neg(f2 a) { return mk(-a.x, -a.y); }
static inline real largest(real a, real b) { a = a < 0 ? -a : a; b = b < 0 ? -b : b; return a > b ? a : b; }

static inline f2 two_sum(real a, real b) {
    real s = a + b;
    real v = s - a;
    real sv = s - v;
    real da = a - sv;
    real db = b - v;
    return mk(s, da + db);
}

static inline f2 quick_two_sum(real a, real b) {
    real s = a + b;
    real sa = s - a;
    return mk(s, b - sa);
}

static inline f2 split(real a) {
    real t = SPLITTER * a;
    real ta = t - a;
    real hi = t - ta;
    return mk(hi, a - hi);
}

static inline f2 two_prod(real a, real b) {
    real p = a * b;
    f2 sa = split(a), sb = split(b);
    real e1 = sa.x * sb.x - p;
    real e2 = e1 + sa.x * sb.y;
    real e3 = e2 + sa.y * sb.x;
    return mk(p, e3 + sa.y * sb.y);
}

static inline f2 ds_add(f2 a, f2 b) {
    f2 s = two_sum(a.x, b.x);
    f2 t = two_sum(a.y, b.y);
    s.y = s.y + t.x;
    s = quick_two_sum(s.x, s.y);
    s.y = s.y + t.y;
    return quick_two_sum(s.x, s.y);
}

static inline f2 ds_mul(f2 a, f2 b) {
    f2 p = two_prod(a.x, b.x);
    p.y = p.y + (a.x * b.y + a.y * b.x);
    return quick_two_sum(p.x, p.y);
}

static inline f2 ds_sqr(f2 a) {
    f2 p = two_prod(a.x, a.x);
    p.y = p.y + (real)2 * a.x * a.y;
    return quick_two_sum(p.x, p.y);
}

/* The two helpers of the perturbation loop of Escape2D.shader. */
static inline f2 ds_add_fast(f2 a, f2 b) {
    f2 s = two_sum(a.x, b.x);
    s.y = s.y + (a.y + b.y);
    return quick_two_sum(s.x, s.y);
}

static inline f2 ds_mul_split(f2 a, f2 ah, f2 b, f2 bh) {
    real p = a.x * b.x;
    real e1 = ah.x * bh.x - p;
    real e2 = e1 + ah.x * bh.y;
    real e3 = e2 + ah.y * bh.x;
    real lo = e3 + ah.y * bh.y + (a.x * b.y + a.y * b.x);
    return quick_two_sum(p, lo);
}

/* ---------------------------------------------------------------- the view */

static int g_julia, g_pixels, g_iterations, g_threads = 4, g_direct, g_denormals = 1;
static real g_bailout_sq;
static real *g_orbit;               /* 4 numbers for each value: Re high, Im high, Re low, Im low */
static double *g_orbit_double;      /* the same values as doubles (Re, Im), for the series */
static int g_series_pairs;          /* series48=1: the series uses the pairs of floats, not the doubles */
static int g_count;                 /* values of the orbit at index 0 (the orbit that a rebase goes back to) */
static int g_start, g_start_last;   /* Julia plane: index of the first and of the last value of the orbit of the reference point */
static real g_unit, g_per_unit;
static f2 g_step, g_offset_x, g_offset_y, g_seed_x, g_seed_y;
static float *g_out;
static long g_rebase_small, g_rebase_end;
static int *g_passes;                /* passes of the loop, for each pixel */
static real g_smallest = LARGEST, g_biggest = 0;
static pthread_mutex_t g_lock = PTHREAD_MUTEX_INITIALIZER;
static int g_next_row;
static int g_probe_at = -1;             /* check: the loop writes its delta before this iteration */
static real g_probe[4];

static int parse_fixed(mpz_t out, const char *text, int bits) {
    mpz_t num, den, ten;
    char *digits = malloc(strlen(text) + 1);
    const char *p = text;
    size_t n = 0;
    long exponent = 0, fraction_digits = 0;
    int negative = 0, seen_point = 0, any = 0;

    if (*p == '+' || *p == '-') negative = *p++ == '-';
    for (; *p; p++) {
        if (*p >= '0' && *p <= '9') {
            digits[n++] = *p;
            any = 1;
            if (seen_point) fraction_digits++;
        } else if (*p == '.' && !seen_point) {
            seen_point = 1;
        } else {
            break;
        }
    }
    digits[n] = 0;
    if (!any) { free(digits); return 0; }
    if (*p == 'e' || *p == 'E') {
        char *end;
        exponent = strtol(p + 1, &end, 10);
        if (end == p + 1 || *end) { free(digits); return 0; }
    } else if (*p) {
        free(digits);
        return 0;
    }
    mpz_inits(num, den, ten, NULL);
    mpz_set_str(num, digits, 10);
    mpz_set_ui(ten, 10);
    exponent -= fraction_digits;
    mpz_set_ui(den, 1);
    if (exponent >= 0) {
        mpz_pow_ui(ten, ten, (unsigned long)exponent);
        mpz_mul(num, num, ten);
    } else {
        mpz_pow_ui(den, ten, (unsigned long)(-exponent));
    }
    mpz_mul_2exp(num, num, (mp_bitcnt_t)bits + 1);
    mpz_fdiv_q(num, num, den);
    mpz_add_ui(num, num, 1);
    mpz_fdiv_q_2exp(out, num, 1);
    if (negative) mpz_neg(out, out);
    mpz_clears(num, den, ten, NULL);
    free(digits);
    return 1;
}

static double fixed_to_double(const mpz_t v) {
    return ldexp(mpz_get_d(v), -FRACTION_BITS);
}

/* A double as a pair, as FractalShaderSetup does it: the nearest float and the rest. */
static f2 pair(double v) {
    real hi = (real)v;
    return mk(hi, (real)(v - (double)hi));
}

/* A fixed point number times 2^shift as a pair. With floats: the number as a double, then the nearest float and
 * the rest, as DeepOrbit writes an orbit value. With -DWIDE: the nearest double and the rest after it. */
static f2 pair_fixed(const mpz_t v, int shift) {
#ifndef WIDE
    return pair(ldexp(mpz_get_d(v), shift - FRACTION_BITS));
#else
    mpz_t t;
    f2 r;
    r.x = ldexp(mpz_get_d(v), shift - FRACTION_BITS);
    mpz_init(t);
    mpz_set_d(t, ldexp((double)r.x, FRACTION_BITS - shift));
    mpz_sub(t, v, t);
    r.y = ldexp(mpz_get_d(t), shift - FRACTION_BITS);
    mpz_clear(t);
    return r;
#endif
}

/* The orbit of (zx, zy) for z = z^2 + (cx, cy), as DeepOrbit: the values 0 .. count - 1 go to out. It ends at
 * the iteration limit, or at the first value with |z| > END_RADIUS (that value is the last one). */
static int orbit(const mpz_t zx, const mpz_t zy, const mpz_t cx, const mpz_t cy, int iterations, real *out, double *out_double) {
    mpz_t x, y, xx, yy, xy, t, radius, radius_sq;
    int k;
    mpz_inits(x, y, xx, yy, xy, t, radius, radius_sq, NULL);
    mpz_set(x, zx);
    mpz_set(y, zy);
    mpz_set_ui(radius, END_RADIUS);
    mpz_mul_2exp(radius, radius, FRACTION_BITS);
    mpz_set_ui(radius_sq, END_RADIUS * END_RADIUS);
    mpz_mul_2exp(radius_sq, radius_sq, 2 * FRACTION_BITS);
    for (k = 0; ; k++) {
        f2 re = pair_fixed(x, 0), im = pair_fixed(y, 0);
        out[4 * k] = re.x;
        out[4 * k + 1] = im.x;
        out[4 * k + 2] = re.y;
        out[4 * k + 3] = im.y;
        out_double[2 * k] = fixed_to_double(x);
        out_double[2 * k + 1] = fixed_to_double(y);
        if (k == iterations) break;
        if (mpz_cmpabs(x, radius) >= 0 || mpz_cmpabs(y, radius) >= 0) break;
        mpz_mul(xx, x, x);
        mpz_mul(yy, y, y);
        mpz_add(t, xx, yy);
        if (mpz_cmp(t, radius_sq) > 0) break;
        mpz_mul(xy, x, y);
        mpz_sub(t, xx, yy);
        mpz_fdiv_q_2exp(t, t, FRACTION_BITS);
        mpz_add(x, t, cx);
        mpz_fdiv_q_2exp(t, xy, FRACTION_BITS - 1);
        mpz_add(y, t, cy);
    }
    mpz_clears(x, y, xx, yy, xy, t, radius, radius_sq, NULL);
    return k + 1;
}

/* ---------------------------------------------------------------- skip iterations: the series (section 16) */

#define MAX_TERMS 64
static int g_terms, g_skip;             /* K, and the iterations that the series skips */
static double g_series[MAX_TERMS + 1][2];   /* a(n,k) for x = dc / radius */
static double g_radius, g_series_error; /* radius of the disc; E / M: the error as a move of the pixel, in radii */
static const char *g_stop = "";
static f2 g_series_x[MAX_TERMS + 1], g_series_y[MAX_TERMS + 1];     /* in units U, for x = dc / g_disc */
static real g_to_disc;                  /* U / g_disc, a power of two */

/* The coefficients after the longest skip that the four conditions of section 16 permit. first: index of the first
 * value of the orbit of the pixels; last: index of its last value. */
static void make_series(int terms, int first, int last, double radius, double bailout, double unit) {
    double a[MAX_TERMS + 1][2] = {{0}}, b[MAX_TERMS + 1][2], size[MAX_TERMS + 1], e = 0;
    int n, k, i, exponent;
    a[1][0] = g_julia ? radius : 0;
    g_skip = 0;
    g_terms = terms;
    g_radius = radius;
    g_series_error = 0;
    memcpy(g_series, a, sizeof a);
    for (n = 0; ; n++) {
        const real *t = g_orbit + 4 * (long)(first + n);
        double zx = g_series_pairs ? (double)t[0] + t[2] : g_orbit_double[2 * (first + n)];
        double zy = g_series_pairs ? (double)t[1] + t[3] : g_orbit_double[2 * (first + n) + 1];
        double z = hypot(zx, zy), d = 0, m, left_out = 0;
        for (k = 1; k <= terms; k++) d += size[k] = hypot(a[k][0], a[k][1]);
        m = size[1];
        for (k = 2; k <= terms; k++) m -= k * size[k];
        if (n > 0) {
            if (n > g_iterations - 1 || first + n > last - 1) { g_stop = "end of the orbit or of the iterations"; break; }
            if (!(z + d + e < bailout)) { g_stop = "a pixel can escape"; break; }
            if (!(z >= 2.4142135623730951 * (d + e))) { g_stop = "a pixel can rebase"; break; }
            if (!(m > 0 && e <= ldexp(m, -48))) { g_stop = "error"; break; }
            g_skip = n;
            g_series_error = e / m;
            memcpy(g_series, a, sizeof a);
        }
        for (k = 1; k <= terms; k++) {
            double x = 2 * (zx * a[k][0] - zy * a[k][1]), y = 2 * (zx * a[k][1] + zy * a[k][0]);
            for (i = 1; i < k; i++) {
                x += a[i][0] * a[k - i][0] - a[i][1] * a[k - i][1];
                y += a[i][0] * a[k - i][1] + a[i][1] * a[k - i][0];
            }
            b[k][0] = x;
            b[k][1] = y;
        }
        for (i = 1; i <= terms; i++) for (k = terms + 1 - i; k <= terms; k++) left_out += size[i] * size[k];
        e = (2 * z + 2 * d + e) * e + left_out;
        if (!g_julia) b[1][0] += radius;
        memcpy(a, b, sizeof a);
    }
    /* What the shader gets: units of U, and x = dc / P with P a power of two, P >= radius. */
    frexp(radius, &exponent);
    g_to_disc = (real)ldexp(unit, -exponent);
    for (k = 1; k <= terms; k++) {
        double f = pow(ldexp(1.0, exponent) / radius, k) / unit;
        g_series_x[k] = pair(g_series[k][0] * f);
        g_series_y[k] = pair(g_series[k][1] * f);
    }
}

/* ---------------------------------------------------------------- skip iterations: linear steps (section 16) */

/* Level l has the steps of 2^l iterations that start at the indices 1, 1 + 2^l, 1 + 2 * 2^l, ... */
typedef struct { f2 ax, ay, bx, by; double a[2], b[2], r; } linear_step;
static linear_step *g_step_table[32];
static int g_levels;

static void make_steps(int bits, double largest_dc) {
    int l, i, last = g_count - 1, count = last - 1;     /* steps from index 1 .. last - 1 */
    for (l = 0; count > 0 && l < 32; l++, count /= 2) {
        g_step_table[l] = calloc((size_t)count, sizeof(linear_step));
        for (i = 0; i < count; i++) {
            linear_step *s = &g_step_table[l][i];
            if (l == 0) {
                const real *t = g_orbit + 4 * (long)(i + 1);
                s->a[0] = 2 * ((double)t[0] + t[2]);
                s->a[1] = 2 * ((double)t[1] + t[3]);
                s->b[0] = 1;
                s->r = ldexp(hypot(s->a[0], s->a[1]), -bits);
            } else {
                const linear_step *x = &g_step_table[l - 1][2 * i], *y = x + 1;
                double r = (y->r - hypot(x->b[0], x->b[1]) * largest_dc) / hypot(x->a[0], x->a[1]);
                s->a[0] = y->a[0] * x->a[0] - y->a[1] * x->a[1];
                s->a[1] = y->a[0] * x->a[1] + y->a[1] * x->a[0];
                s->b[0] = y->a[0] * x->b[0] - y->a[1] * x->b[1] + y->b[0];
                s->b[1] = y->a[0] * x->b[1] + y->a[1] * x->b[0] + y->b[1];
                s->r = r > 0 ? (r < x->r ? r : x->r) : 0;
            }
            s->ax = pair(s->a[0]);
            s->ay = pair(s->a[1]);
            s->bx = pair(s->b[0]);
            s->by = pair(s->b[1]);
        }
        g_levels = l + 1;
    }
}

/* ---------------------------------------------------------------- the loop of a pixel */

static inline void ref_orbit(real m, f2 *zx, f2 *zy) {
    const real *t = g_orbit + 4 * (long)m;
    *zx = mk(t[0], t[2]);
    *zy = mk(t[1], t[3]);
}

typedef struct { float n; int escaped; real zx, zy; long small, end; real smallest, biggest; long passes; } pixel_result;

static pixel_result pixel(int px, int py) {
    pixel_result r = { 0.0f, 0, 0, 0, 0, 0, LARGEST, 0, 0 };
    /* ds_perturbOffset with a pixel grid: index + 0.5 - size / 2 is exact in a float. */
    real kx = (real)px + (real)0.5 - (real)0.5 * (real)g_pixels;
    real ky = (real)py + (real)0.5 - (real)0.5 * (real)g_pixels;
    f2 dcx = ds_add(ds_mul(mk(kx, 0.0f), g_step), g_offset_x);
    f2 dcy = ds_add(ds_mul(mk(ky, 0.0f), g_step), g_offset_y);
    f2 sx, sy, Zx, Zy;
    real m, last, unit = g_unit, per_unit = g_per_unit;
    int direct = 0;                 /* direct=1: after the first rebase, z itself as double-single numbers */
    f2 zx = mk(0, 0), zy = mk(0, 0);
    int k;

    if (g_julia) {
        sx = dcx;
        sy = dcy;
        m = (real)g_start;
        last = (real)g_start_last;
        ref_orbit(m, &Zx, &Zy);
    } else {
        sx = mk(0, 0);
        sy = mk(0, 0);
        Zx = mk(0, 0);
        Zy = mk(0, 0);
        m = 0;
        last = (real)g_count - 1;
    }
    if (g_skip > 0) {
        /* Horner: s = (..(a(K) x + a(K-1)) x + .. + a(1)) x */
        f2 x = scale(dcx, g_to_disc), y = scale(dcy, g_to_disc), xh = split(x.x), yh = split(y.x);
        sx = g_series_x[g_terms];
        sy = g_series_y[g_terms];
        for (k = g_terms - 1; k >= 0; k--) {
            f2 sxh = split(sx.x), syh = split(sy.x);
            f2 nx = ds_add_fast(ds_mul_split(sx, sxh, x, xh), neg(ds_mul_split(sy, syh, y, yh)));
            f2 ny = ds_add_fast(ds_mul_split(sx, sxh, y, yh), ds_mul_split(sy, syh, x, xh));
            sx = k ? ds_add_fast(nx, g_series_x[k]) : nx;
            sy = k ? ds_add_fast(ny, g_series_y[k]) : ny;
        }
        m += (real)g_skip;
        r.n = (float)g_skip;
        ref_orbit(m, &Zx, &Zy);
    }
    for (k = g_skip; k < g_iterations; k++) {
        real zfx, zfy;
        if (k == g_probe_at) { g_probe[0] = sx.x; g_probe[1] = sx.y; g_probe[2] = sy.x; g_probe[3] = sy.y; }
        int stepped = 0;
        r.passes++;
        if (g_levels && m >= 1) {
            /* The longest linear step from this index. Then the tests of the loop for its last iteration: the
             * reference orbit can be near 0 there, so a rebase can be necessary. */
            int l, at = (int)m - 1;
            double d = hypot((double)sx.x, (double)sy.x) * unit;
            const linear_step *best = NULL;
            for (l = 0; l < g_levels && (at & ((1 << l) - 1)) == 0; l++) {
                const linear_step *t = &g_step_table[l][at >> l];
                if (at + (1 << l) > g_count - 3 || k + (1 << l) > g_iterations - 1 || !(d < t->r)) break;
                best = t;
            }
            if (best) {
                f2 nx = ds_add(ds_add(ds_mul(best->ax, sx), neg(ds_mul(best->ay, sy))), ds_add(ds_mul(best->bx, dcx), neg(ds_mul(best->by, dcy))));
                f2 ny = ds_add(ds_add(ds_mul(best->ax, sy), ds_mul(best->ay, sx)), ds_add(ds_mul(best->bx, dcy), ds_mul(best->by, dcx)));
                l--;
                sx = nx;
                sy = ny;
                m += (real)(1 << l);
                r.n += (float)((1 << l) - 1);
                k += (1 << l) - 1;
                stepped = 1;
            }
        }
        if (direct) {
            f2 x2 = ds_sqr(zx), y2 = ds_sqr(zy);
            f2 im = scale(ds_mul(zx, zy), 2);
            zx = ds_add(ds_add(x2, neg(y2)), g_seed_x);
            zy = ds_add(im, g_seed_y);
            zfx = zx.x;
            zfy = zy.x;
            if (zfx * zfx + zfy * zfy > g_bailout_sq) { r.escaped = 1; r.zx = zfx; r.zy = zfy; break; }
            r.n += 1.0f;
            r.zx = zfx;
            r.zy = zfy;
            continue;
        }
        if (!stepped) {
            f2 wx = ds_add_fast(mk(2 * Zx.x, 2 * Zx.y), scale(sx, unit));
            f2 wy = ds_add_fast(mk(2 * Zy.x, 2 * Zy.y), scale(sy, unit));
            f2 wxh = split(wx.x), wyh = split(wy.x);
            f2 sxh = split(sx.x), syh = split(sy.x);
            f2 nx = ds_add_fast(ds_mul_split(wx, wxh, sx, sxh), neg(ds_mul_split(wy, wyh, sy, syh)));
            f2 ny = ds_add_fast(ds_mul_split(wx, wxh, sy, syh), ds_mul_split(wy, wyh, sx, sxh));
            if (!g_julia) {
                nx = ds_add_fast(nx, dcx);
                ny = ds_add_fast(ny, dcy);
            }
            sx = nx;
            sy = ny;
            if (largest(sx.x, sy.x) > r.biggest) r.biggest = largest(sx.x, sy.x);
            m += 1;
        }
        ref_orbit(m, &Zx, &Zy);
        zfx = Zx.x + sx.x * unit;
        zfy = Zy.x + sy.x * unit;
        r.zx = zfx;
        r.zy = zfy;
        if (zfx * zfx + zfy * zfy > g_bailout_sq) { r.escaped = 1; break; }
        r.n += 1.0f;
        {
            real size = largest(sx.x, sy.x);
            real zsx = Zx.x * per_unit + sx.x, zsy = Zy.x * per_unit + sy.x;
            int small = largest(zsx, zsy) < size;
            if (size < r.smallest) r.smallest = size;
            if (small || m >= last) {
                if (small) r.small++; else r.end++;
                sx = ds_add(scale(Zx, per_unit), sx);
                sy = ds_add(scale(Zy, per_unit), sy);
                Zx = mk(0, 0);
                Zy = mk(0, 0);
                m = 0;
                last = (real)g_count - 1;
                if (g_direct) {
                    direct = 1;
                    zx = scale(sx, unit);
                    zy = scale(sy, unit);
                }
            }
        }
    }
    return r;
}

static void *worker(void *unused) {
    long small = 0, end = 0;
    real smallest = LARGEST, biggest = 0;
    (void)unused;
#ifdef FE_DFL_DISABLE_DENORMS_ENV
    if (!g_denormals) fesetenv(FE_DFL_DISABLE_DENORMS_ENV);     /* the mode belongs to the thread */
#endif
    for (;;) {
        int py, px;
        pthread_mutex_lock(&g_lock);
        py = g_next_row++;
        pthread_mutex_unlock(&g_lock);
        if (py >= g_pixels) break;
        for (px = 0; px < g_pixels; px++) {
            pixel_result r = pixel(px, py);
            float *o = g_out + 4 * ((long)py * g_pixels + px);
            o[0] = r.n;
            o[1] = r.escaped ? 1.0f : 0.0f;
            o[2] = (float)r.zx;
            o[3] = (float)r.zy;
            g_passes[(long)py * g_pixels + px] = (int)r.passes;
            small += r.small;
            end += r.end;
            if (r.smallest < smallest) smallest = r.smallest;
            if (r.biggest > biggest) biggest = r.biggest;
        }
    }
    pthread_mutex_lock(&g_lock);
    g_rebase_small += small;
    g_rebase_end += end;
    if (smallest < g_smallest) g_smallest = smallest;
    if (biggest > g_biggest) g_biggest = biggest;
    pthread_mutex_unlock(&g_lock);
    return NULL;
}

/* The state of a grid of pixels at the end of the skip against their exact orbits: the difference as a move of the
 * pixel in view widths (error / |derivative|, with the derivative of the exact orbit). series: the pairs that the loop
 * gets. loop: the same iterations with the loop of the shader, without the skip. */
static void check_series(int grid, const mpz_t cx, const mpz_t cy, const mpz_t rx, const mpz_t ry, const mpz_t width, double unit) {
    int i, j, k, n, skip = g_skip, iterations = g_iterations;
    double worst[2] = {0, 0}, sum[2] = {0, 0}, w = fixed_to_double(width);
    mpz_t x, y, zx, zy, px, py, t, u, v;
    mpz_inits(x, y, zx, zy, px, py, t, u, v, NULL);
    for (j = 0; j < grid; j++) for (i = 0; i < grid; i++) {
        int column = grid > 1 ? i * (g_pixels - 1) / (grid - 1) : g_pixels / 2, row = grid > 1 ? j * (g_pixels - 1) / (grid - 1) : g_pixels / 2;
        double dx = 0, dy = 0, exact[2];
        mpz_mul_si(px, width, 2 * column + 1 - g_pixels);
        mpz_fdiv_q_ui(px, px, 2 * (unsigned long)g_pixels);
        mpz_add(px, px, cx);
        mpz_mul_si(py, width, 2 * row + 1 - g_pixels);
        mpz_fdiv_q_ui(py, py, 2 * (unsigned long)g_pixels);
        mpz_add(py, py, cy);
        /* The pixel and the reference point together, with 192 bits; and the derivative of the pixel. */
        mpz_set_ui(x, 0); mpz_set_ui(y, 0); mpz_set_ui(zx, 0); mpz_set_ui(zy, 0);
        for (n = 0; n < skip; n++) {
            double a = fixed_to_double(x), b = fixed_to_double(y), next = 2 * (a * dx - b * dy) + 1;
            dy = 2 * (a * dy + b * dx);
            dx = next;
            for (k = 0; k < 2; k++) {
                mpz_t *p = k ? &zx : &x, *q = k ? &zy : &y;
                mpz_mul(t, *p, *p);
                mpz_mul(u, *q, *q);
                mpz_sub(t, t, u);
                mpz_mul(u, *p, *q);
                mpz_fdiv_q_2exp(t, t, FRACTION_BITS);
                mpz_fdiv_q_2exp(u, u, FRACTION_BITS - 1);
                mpz_add(*p, t, k ? rx : px);
                mpz_add(*q, u, k ? ry : py);
            }
        }
        mpz_sub(t, x, zx);
        mpz_sub(u, y, zy);
        exact[0] = fixed_to_double(t);
        exact[1] = fixed_to_double(u);
        for (k = 0; k < 2; k++) {
            pixel_result r;
            double error;
            /* One pass more than the skip; the state before it is in g_probe. */
            g_skip = k ? 0 : skip;
            g_iterations = skip + 1;
            g_probe_at = skip;
            r = pixel(column, row);
            (void)r;
            error = hypot(((double)g_probe[0] + g_probe[1]) * unit - exact[0], ((double)g_probe[2] + g_probe[3]) * unit - exact[1]) / hypot(dx, dy) / w;
            sum[k] += error * error;
            if (error > worst[k]) worst[k] = error;
        }
    }
    g_skip = skip;
    g_iterations = iterations;
    g_probe_at = -1;
    fprintf(stderr, "check of %d pixels at iteration %d, error as a move in view widths: series rms %.1e, largest %.1e; loop rms %.1e, largest %.1e\n",
            grid * grid, skip, sqrt(sum[0] / (grid * grid)), worst[0], sqrt(sum[1] / (grid * grid)), worst[1]);
    mpz_clears(x, y, zx, zy, px, py, t, u, v, NULL);
}

int main(int argc, char **argv) {
    const char *seed_x = NULL, *seed_y = NULL;
    mpz_t cx, cy, width, sx, sy, rx, ry, zero, t;
    double width_d, unit, ref_x = 0.0, ref_y = 0.0, radius;
    int unit_exponent = 0, unit_set = 0, i, centre_count = 0, terms = 0, bits = 0, check = 0;
    pthread_t ids[64];
    FILE *f;
    int32_t header[3];

    if (argc > 3 && strcmp(argv[1], "julia") == 0) {
        g_julia = 1;
        seed_x = argv[2];
        seed_y = argv[3];
        argv += 3;
        argc -= 3;
    }
    if (argc < 8) {
        fprintf(stderr, "use: shader_model [julia <seed x> <seed y>] <centre x> <centre y> <view width> <pixels> <iterations> <radius> <output file> [unit=<e>] [ref=<ax>,<ay>] [direct=1] [series=<K>] [series48=1] [bla=<bits>] [check=<n>] [denormals=0] [threads=<n>]\n");
        return 2;
    }
    g_pixels = atoi(argv[4]);
    g_iterations = atoi(argv[5]);
    radius = atof(argv[6]);
    for (i = 8; i < argc; i++) {
        if (sscanf(argv[i], "unit=%d", &unit_exponent) == 1) unit_set = 1;
        else if (sscanf(argv[i], "ref=%lf,%lf", &ref_x, &ref_y) == 2) continue;
        else if (sscanf(argv[i], "direct=%d", &g_direct) == 1) continue;
        else if (sscanf(argv[i], "denormals=%d", &g_denormals) == 1) continue;
        else if (sscanf(argv[i], "threads=%d", &g_threads) == 1) continue;
        else if (sscanf(argv[i], "series=%d", &terms) == 1 && terms >= 1 && terms <= MAX_TERMS) continue;
        else if (sscanf(argv[i], "series48=%d", &g_series_pairs) == 1) continue;
        else if (sscanf(argv[i], "bla=%d", &bits) == 1 && bits >= 1) continue;
        else if (sscanf(argv[i], "check=%d", &check) == 1) continue;
        else { fprintf(stderr, "shader_model: unknown option %s\n", argv[i]); return 2; }
    }
    if ((bits && (terms || g_julia)) || (check && (!terms || g_julia)) || g_pixels < 1 || g_pixels > 8192 || g_iterations < 1 || g_threads < 1 || g_threads > 64 || !(radius >= 2.0)) {
        fprintf(stderr, "shader_model: a number is out of range\n");
        return 2;
    }
    mpz_inits(cx, cy, width, sx, sy, rx, ry, zero, t, NULL);
    if (!parse_fixed(cx, argv[1], FRACTION_BITS) || !parse_fixed(cy, argv[2], FRACTION_BITS) || !parse_fixed(width, argv[3], FRACTION_BITS)
        || (g_julia && (!parse_fixed(sx, seed_x, FRACTION_BITS) || !parse_fixed(sy, seed_y, FRACTION_BITS)))) {
        fprintf(stderr, "shader_model: a text is not a decimal number\n");
        return 2;
    }
    width_d = fixed_to_double(width);
    g_bailout_sq = (real)(radius * radius);

    /* The unit of the deltas. */
    if (!unit_set) {
        int e;
        frexp(width_d, &e);                 /* width = f * 2^e with 0.5 <= f < 1: floor(log2(width)) = e - 1 */
        unit_exponent = g_julia ? -83 : e - 1 + 24;
        if (unit_exponent < -100) unit_exponent = -100;
        if (unit_exponent > 0) unit_exponent = 0;
    }
    unit = ldexp(1.0, unit_exponent);
    g_unit = (real)unit;
    g_per_unit = (real)(1.0 / unit);

    /* The reference point: the view centre + (ref_x, ref_y) widths. The shader gets (centre - reference point) / U. */
    mpz_set_d(t, ldexp(ref_x * width_d, FRACTION_BITS));
    mpz_add(rx, cx, t);
    mpz_sub(t, cx, rx);
    g_offset_x = pair(fixed_to_double(t) / unit);
    mpz_set_d(t, ldexp(ref_y * width_d, FRACTION_BITS));
    mpz_add(ry, cy, t);
    mpz_sub(t, cy, ry);
    g_offset_y = pair(fixed_to_double(t) / unit);
#ifdef WIDE
    /* A step with all the bits of the pair: the step of the app is a double. */
    mpz_fdiv_q_ui(t, width, (unsigned long)g_pixels);
    g_step = pair_fixed(t, -unit_exponent);
#else
    g_step = pair(width_d / unit / g_pixels);
#endif

    g_orbit = calloc(8 * ((size_t)g_iterations + 2), sizeof(real));
    g_orbit_double = calloc(4 * ((size_t)g_iterations + 2), sizeof(double));
    g_out = calloc(4 * (size_t)g_pixels * g_pixels, sizeof(float));
    g_passes = calloc((size_t)g_pixels * g_pixels, sizeof(int));
    if (!g_orbit || !g_orbit_double || !g_out || !g_passes) return 1;
    if (g_julia) {
        /* The orbit of 0 for the seed at index 0, then the orbit of the reference point. */
        g_count = orbit(zero, zero, sx, sy, g_iterations, g_orbit, g_orbit_double);
        g_start = g_count;
        centre_count = orbit(rx, ry, sx, sy, g_iterations, g_orbit + 4 * (size_t)g_start, g_orbit_double + 2 * (size_t)g_start);
        g_start_last = g_start + centre_count - 1;
        g_seed_x = pair_fixed(sx, 0);
        g_seed_y = pair_fixed(sy, 0);
    } else {
        g_count = orbit(zero, zero, rx, ry, g_iterations, g_orbit, g_orbit_double);
    }

    if (terms || bits) {
        /* The disc around the reference point that has all the pixel centres. */
        double half = 0.5 * width_d, disc = hypot(fabs(ref_x) * width_d + half, fabs(ref_y) * width_d + half);
        if (terms) make_series(terms, g_start, g_julia ? g_start_last : g_count - 1, disc, radius, unit);
        else make_steps(bits, disc);
    }
    if (check) check_series(check, cx, cy, rx, ry, width, unit);

    for (i = 0; i < g_threads; i++) pthread_create(&ids[i], NULL, worker, NULL);
    for (i = 0; i < g_threads; i++) pthread_join(ids[i], NULL);

    fprintf(stderr, "unit 2^%d; orbit of %s: %d values", unit_exponent, g_julia ? "0" : "the reference point", g_count);
    if (g_julia) fprintf(stderr, "; orbit of the reference point: %d values", centre_count);
    fprintf(stderr, "; rebases: %ld (z smaller than the delta), %ld (end of an orbit); smallest |s| 2^%.1f, largest 2^%.1f\n",
            g_rebase_small, g_rebase_end, g_smallest > 0 ? log2((double)g_smallest) : -999.0,
            g_biggest > 0 ? log2((double)g_biggest) : -999.0);

    {
        double all = 0, blocks = 0, count = 0, iterations = 0;
        int bx, by, x, y;
        for (by = 0; by < g_pixels; by += 8) for (bx = 0; bx < g_pixels; bx += 8) {
            int most = 0;
            for (y = by; y < by + 8 && y < g_pixels; y++) for (x = bx; x < bx + 8 && x < g_pixels; x++) {
                int p = g_passes[(long)y * g_pixels + x];
                all += p;
                iterations += g_out[4 * ((long)y * g_pixels + x)] + g_out[4 * ((long)y * g_pixels + x) + 1];
                if (p > most) most = p;
            }
            blocks += most;
            count++;
        }
        all /= (double)g_pixels * g_pixels;
        iterations /= (double)g_pixels * g_pixels;
        fprintf(stderr, "iterations of a pixel: %.1f; passes of the loop: %.1f; largest of 8 x 8 pixels: %.1f", iterations, all, blocks / count);
        if (terms) fprintf(stderr, "; series of %d terms: skip %d, error %.1e radii, stop: %s", terms, g_skip, g_series_error, g_stop);
        fprintf(stderr, "\n");
    }

    f = fopen(argv[7], "wb");
    if (!f) { perror(argv[7]); return 1; }
    header[0] = g_pixels;
    header[1] = g_pixels;
    header[2] = g_iterations;
    fwrite(header, sizeof(int32_t), 3, f);
    fwrite(g_out, sizeof(float), 4 * (size_t)g_pixels * g_pixels, f);
    fclose(f);
    return 0;
}
