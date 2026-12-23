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
 *   denormals=0     a result below the smallest normal float (2^-126) is 0, as a GPU can do it (Apple silicon and
 *                   x86 only; other computers ignore the option)
 *   threads=<n>     4 without it
 *
 * Output file: the .gpu format of bar.py (int32 width, height, N; then for each pixel, bottom row first, 4 float32:
 * count, escaped, Re z, Im z of the last iteration). bar.py compare reads it.
 * To stderr: the number of rebases by each rule, and the smallest and the largest |s| of the image.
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
static int g_count;                 /* values of the orbit at index 0 (the orbit that a rebase goes back to) */
static int g_start, g_start_last;   /* Julia plane: index of the first and of the last value of the orbit of the reference point */
static real g_unit, g_per_unit;
static f2 g_step, g_offset_x, g_offset_y, g_seed_x, g_seed_y;
static float *g_out;
static long g_rebase_small, g_rebase_end;
static real g_smallest = LARGEST, g_biggest = 0;
static pthread_mutex_t g_lock = PTHREAD_MUTEX_INITIALIZER;
static int g_next_row;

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
static int orbit(const mpz_t zx, const mpz_t zy, const mpz_t cx, const mpz_t cy, int iterations, real *out) {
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

/* ---------------------------------------------------------------- the loop of a pixel */

static inline void ref_orbit(real m, f2 *zx, f2 *zy) {
    const real *t = g_orbit + 4 * (long)m;
    *zx = mk(t[0], t[2]);
    *zy = mk(t[1], t[3]);
}

typedef struct { float n; int escaped; real zx, zy; long small, end; real smallest, biggest; } pixel_result;

static pixel_result pixel(int px, int py) {
    pixel_result r = { 0.0f, 0, 0, 0, 0, 0, LARGEST, 0 };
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
    for (k = 0; k < g_iterations; k++) {
        real zfx, zfy;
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

int main(int argc, char **argv) {
    const char *seed_x = NULL, *seed_y = NULL;
    mpz_t cx, cy, width, sx, sy, rx, ry, zero, t;
    double width_d, unit, ref_x = 0.0, ref_y = 0.0, radius;
    int unit_exponent = 0, unit_set = 0, i, centre_count = 0;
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
        fprintf(stderr, "use: shader_model [julia <seed x> <seed y>] <centre x> <centre y> <view width> <pixels> <iterations> <radius> <output file> [unit=<e>] [ref=<ax>,<ay>] [direct=1] [denormals=0] [threads=<n>]\n");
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
        else { fprintf(stderr, "shader_model: unknown option %s\n", argv[i]); return 2; }
    }
    if (g_pixels < 1 || g_pixels > 8192 || g_iterations < 1 || g_threads < 1 || g_threads > 64 || !(radius >= 2.0)) {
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
    g_out = calloc(4 * (size_t)g_pixels * g_pixels, sizeof(float));
    if (!g_orbit || !g_out) return 1;
    if (g_julia) {
        /* The orbit of 0 for the seed at index 0, then the orbit of the reference point. */
        g_count = orbit(zero, zero, sx, sy, g_iterations, g_orbit);
        g_start = g_count;
        centre_count = orbit(rx, ry, sx, sy, g_iterations, g_orbit + 4 * (size_t)g_start);
        g_start_last = g_start + centre_count - 1;
        g_seed_x = pair_fixed(sx, 0);
        g_seed_y = pair_fixed(sy, 0);
    } else {
        g_count = orbit(zero, zero, rx, ry, g_iterations, g_orbit);
    }

    for (i = 0; i < g_threads; i++) pthread_create(&ids[i], NULL, worker, NULL);
    for (i = 0; i < g_threads; i++) pthread_join(ids[i], NULL);

    fprintf(stderr, "unit 2^%d; orbit of %s: %d values", unit_exponent, g_julia ? "0" : "the reference point", g_count);
    if (g_julia) fprintf(stderr, "; orbit of the reference point: %d values", centre_count);
    fprintf(stderr, "; rebases: %ld (z smaller than the delta), %ld (end of an orbit); smallest |s| 2^%.1f, largest 2^%.1f\n",
            g_rebase_small, g_rebase_end, g_smallest > 0 ? log2((double)g_smallest) : -999.0,
            g_biggest > 0 ? log2((double)g_biggest) : -999.0);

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
