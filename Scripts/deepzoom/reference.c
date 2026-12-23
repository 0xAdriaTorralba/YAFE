/* Independent reference for the deep zoom of YAFE (docs/deep-zoom/DESIGN.md, sections 9 and 15).
 *
 * Calculates the iteration z = z^2 + c for the centre of each pixel of an image, in fixed point with GMP
 * integers, and counts the iterations before |z| > radius, for the radius 2 and the radius 32.
 * Mandelbrot plane: z starts at 0 and c is the pixel. Julia plane: z starts at the pixel and c is the seed.
 * It shares no code with the app.
 *
 * Build:  cc -O2 -o reference Scripts/deepzoom/reference.c -I/opt/homebrew/include -L/opt/homebrew/lib -lgmp -lpthread
 * Use:    reference <centre x> <centre y> <view width> <pixels> <iterations> <output file> [threads] [bits]
 *         reference -0.75 0.1 1e-30 512 2000 counts.bin
 *         reference julia <seed x> <seed y> <centre x> <centre y> <view width> <pixels> <iterations> <output file> [threads] [bits]
 *         reference julia -0.800000011920928955078125 0.156000003218650817871094 0.1 0.2 1e-30 512 2000 counts.bin
 * The centre, the seed and the width are decimal texts ("1e-30" is also valid for the width).
 *
 * Pixel (px, py), py = 0 at the bottom row, is the point
 *     c = centre + ((px + 0.5) / pixels - 0.5) * width      (the same for y)
 * which is the mapping of the app shaders for a square view.
 *
 * Count of a pixel: z = 0; n = 0; repeat { z = z^2 + c; if |z|^2 > radius^2 stop; n = n + 1 } while n < iterations.
 * A pixel that does not escape has n = iterations. The Julia plane has the same count with z = pixel at the
 * start and c = seed: the first test is after the first iteration, as in the app shaders.
 *
 * Output file, little endian: int32 pixels, int32 pixels, int32 iterations, then pixels * pixels int32 counts
 * for the radius 2 (row py = 0 first), then pixels * pixels int32 counts for the radius 32.
 */
#include <gmp.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int g_pixels, g_iterations, g_bits, g_julia;
static mpz_t g_cx, g_cy, g_width;          /* fixed point: value * 2^bits */
static mpz_t g_seed_x, g_seed_y;           /* Julia plane: the constant c */
static int32_t *g_count2, *g_count32;
static int g_next_row;
static pthread_mutex_t g_lock = PTHREAD_MUTEX_INITIALIZER;

/* Decimal text (sign, digits, point, optional exponent) to fixed point, rounded to the nearest. */
static int parse_fixed(mpz_t out, const char *text, int bits) {
    mpq_t q;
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
    mpq_init(q);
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
    /* out = round(num * 2^bits / den) */
    mpz_mul_2exp(num, num, (mp_bitcnt_t)bits + 1);
    mpz_fdiv_q(num, num, den);
    mpz_add_ui(num, num, 1);
    mpz_fdiv_q_2exp(out, num, 1);
    if (negative) mpz_neg(out, out);
    mpz_clears(num, den, ten, NULL);
    mpq_clear(q);
    free(digits);
    return 1;
}

static void *worker(void *unused) {
    mpz_t cx, cy, px_x, px_y, x, y, xx, yy, xy, t, limit4, limit1024;
    (void)unused;
    mpz_inits(cx, cy, px_x, px_y, x, y, xx, yy, xy, t, limit4, limit1024, NULL);
    /* |z|^2 limits in fixed point. */
    mpz_set_ui(limit4, 4);
    mpz_mul_2exp(limit4, limit4, (mp_bitcnt_t)g_bits);
    mpz_set_ui(limit1024, 1024);
    mpz_mul_2exp(limit1024, limit1024, (mp_bitcnt_t)g_bits);

    for (;;) {
        int py, px;
        pthread_mutex_lock(&g_lock);
        py = g_next_row++;
        pthread_mutex_unlock(&g_lock);
        if (py >= g_pixels) break;

        /* pixel = centre + width * (2 p + 1 - pixels) / (2 pixels) */
        mpz_mul_si(t, g_width, 2L * py + 1 - g_pixels);
        mpz_fdiv_q_ui(t, t, 2UL * (unsigned long)g_pixels);
        mpz_add(px_y, g_cy, t);
        for (px = 0; px < g_pixels; px++) {
            int n = 0, n2 = -1;
            mpz_mul_si(t, g_width, 2L * px + 1 - g_pixels);
            mpz_fdiv_q_ui(t, t, 2UL * (unsigned long)g_pixels);
            mpz_add(px_x, g_cx, t);
            if (g_julia) {
                mpz_set(x, px_x);
                mpz_set(y, px_y);
                mpz_set(cx, g_seed_x);
                mpz_set(cy, g_seed_y);
            } else {
                mpz_set_ui(x, 0);
                mpz_set_ui(y, 0);
                mpz_set(cx, px_x);
                mpz_set(cy, px_y);
            }
            while (n < g_iterations) {
                /* z = z^2 + c */
                mpz_mul(xx, x, x);
                mpz_mul(yy, y, y);
                mpz_mul(xy, x, y);
                mpz_sub(t, xx, yy);
                mpz_fdiv_q_2exp(t, t, (mp_bitcnt_t)g_bits);
                mpz_add(x, t, cx);
                mpz_fdiv_q_2exp(t, xy, (mp_bitcnt_t)g_bits - 1);
                mpz_add(y, t, cy);
                /* |z|^2 */
                mpz_mul(xx, x, x);
                mpz_mul(yy, y, y);
                mpz_add(t, xx, yy);
                mpz_fdiv_q_2exp(t, t, (mp_bitcnt_t)g_bits);
                if (n2 < 0 && mpz_cmp(t, limit4) > 0) n2 = n;
                if (mpz_cmp(t, limit1024) > 0) break;
                n++;
            }
            g_count2[py * g_pixels + px] = n2 < 0 ? g_iterations : n2;
            g_count32[py * g_pixels + px] = n;
        }
    }
    mpz_clears(cx, cy, px_x, px_y, x, y, xx, yy, xy, t, limit4, limit1024, NULL);
    return NULL;
}

static void write_int32(FILE *f, int32_t v) {
    unsigned char b[4];
    b[0] = (unsigned char)(v & 255);
    b[1] = (unsigned char)((v >> 8) & 255);
    b[2] = (unsigned char)((v >> 16) & 255);
    b[3] = (unsigned char)((v >> 24) & 255);
    fwrite(b, 1, 4, f);
}

int main(int argc, char **argv) {
    int threads, i;
    size_t total, k;
    pthread_t *ids;
    FILE *f;

    const char *seed_x = NULL, *seed_y = NULL;

    if (argc > 3 && strcmp(argv[1], "julia") == 0) {
        g_julia = 1;
        seed_x = argv[2];
        seed_y = argv[3];
        argv += 3;
        argc -= 3;
    }
    if (argc < 7) {
        fprintf(stderr, "use: reference [julia <seed x> <seed y>] <centre x> <centre y> <view width> <pixels> <iterations> <output file> [threads] [bits]\n");
        return 2;
    }
    g_pixels = atoi(argv[4]);
    g_iterations = atoi(argv[5]);
    threads = argc > 7 ? atoi(argv[7]) : 4;
    g_bits = argc > 8 ? atoi(argv[8]) : 256;
    if (g_pixels < 1 || g_pixels > 8192 || g_iterations < 1 || threads < 1 || threads > 64 || g_bits < 64 || g_bits > 4096) {
        fprintf(stderr, "reference: a number is out of range\n");
        return 2;
    }
    mpz_inits(g_cx, g_cy, g_width, g_seed_x, g_seed_y, NULL);
    if (!parse_fixed(g_cx, argv[1], g_bits) || !parse_fixed(g_cy, argv[2], g_bits) || !parse_fixed(g_width, argv[3], g_bits)) {
        fprintf(stderr, "reference: the centre or the width is not a decimal number\n");
        return 2;
    }
    if (g_julia && (!parse_fixed(g_seed_x, seed_x, g_bits) || !parse_fixed(g_seed_y, seed_y, g_bits))) {
        fprintf(stderr, "reference: the seed is not a decimal number\n");
        return 2;
    }
    total = (size_t)g_pixels * (size_t)g_pixels;
    g_count2 = malloc(total * sizeof(int32_t));
    g_count32 = malloc(total * sizeof(int32_t));
    ids = malloc((size_t)threads * sizeof(pthread_t));
    if (!g_count2 || !g_count32 || !ids) return 1;
    for (i = 0; i < threads; i++) pthread_create(&ids[i], NULL, worker, NULL);
    for (i = 0; i < threads; i++) pthread_join(ids[i], NULL);

    f = fopen(argv[6], "wb");
    if (!f) {
        perror(argv[6]);
        return 1;
    }
    write_int32(f, g_pixels);
    write_int32(f, g_pixels);
    write_int32(f, g_iterations);
    for (k = 0; k < total; k++) write_int32(f, g_count2[k]);
    for (k = 0; k < total; k++) write_int32(f, g_count32[k]);
    fclose(f);
    return 0;
}
