using System;

namespace YAFE.Numerics {

    /// Why the skip of an OrbitSeries ends: the condition that the next iteration breaks.
    public enum OrbitSeriesEnd { None, Error, Rebase, Escape, Orbit }

    /// The series that skips iterations of a deep view of the Mandelbrot plane (docs/deep-zoom/DESIGN.md, section 16).
    /// For the pixels c = C + dc with |dc| <= Radius the delta from the orbit of C after Skip iterations is
    ///     d = a(1) x + a(2) x^2 + ... + a(Terms) x^Terms,    x = dc / Radius.
    /// Skip is the largest number of iterations for which the four conditions of section 16 hold for the whole disc:
    /// a small error, no rebase, no escape, and the end of the orbit and of the iterations is not reached.
    public sealed class OrbitSeries {

        /// The terms of the series (K in the design).
        public const int Terms = 16;

        /// The largest error of the series, as a move of the pixel in radii: 2^-48, one rounding of the loop.
        public const double LargestMove = 1.0 / (1L << 48);

        // 1 + sqrt(2): with |Z| >= this * |d| the largest component of Z + d is not smaller than that of d.
        const double NoRebase = 2.4142135623730951;

        // A term that is smaller than this part of the first one becomes 0, and its size goes to the error. So most of
        // the iterations have 1 to 5 terms and not 16. 10 000 iterations add about 2^-62 radii to Move.
        const double Negligible = 1.0 / (1L << 40) / (1L << 40);

        // Index 1 .. Terms.
        double[] re = new double[Terms + 1], im = new double[Terms + 1];
        double[] nextRe = new double[Terms + 1], nextIm = new double[Terms + 1];
        readonly double[] size = new double[Terms + 1];
        readonly double[] sizeFrom = new double[Terms + 2];     // size[k] + size[k + 1] + ... + size[Terms]

        /// The iterations that a pixel of the disc can skip. 0: no skip.
        public int Skip { get; private set; }

        /// The disc around C, the escape radius and the iteration limit that the series was calculated for.
        public double Radius { get; private set; }
        public double EscapeRadius { get; private set; }
        public int Iterations { get; private set; }

        /// The limit of the error at Skip, as a move of the pixel in radii (LargestMove or less).
        public double Move { get; private set; }

        public OrbitSeriesEnd End { get; private set; }

        /// The coefficient a(k), k = 1 .. Terms.
        public double Re(int k) { return re[k]; }
        public double Im(int k) { return im[k]; }

        /// orbit: the values Z(0) = 0, Z(1), ... Z(count - 1) of C as pairs of doubles (Re, Im).
        /// iterations: the limit N of the pixels.
        public void Calculate(double[] orbit, int count, double radius, double escapeRadius, int iterations) {
            if (orbit == null) throw new ArgumentNullException(nameof(orbit));
            if (count < 1 || orbit.LongLength < 2L * count) throw new ArgumentOutOfRangeException(nameof(count));
            Radius = radius;
            EscapeRadius = escapeRadius;
            Iterations = iterations;
            Skip = 0;
            Move = 0.0;
            End = OrbitSeriesEnd.Orbit;
            Array.Clear(re, 0, re.Length);
            Array.Clear(im, 0, im.Length);
            Array.Clear(size, 0, size.Length);
            Array.Clear(sizeFrom, 0, sizeFrom.Length);

            // The loop runs one time or more after the skip, and the end of the orbit stays in the loop.
            int largest = Math.Min(iterations - 1, count - 2);
            double error = 0.0;                     // E(n)
            double z = Length(orbit[0], orbit[1]);  // |Z(n)|
            int top = 1;                            // the terms above this one are 0
            for (int n = 0; n < largest; n++) {
                // E(n + 1): the error of before, and the products of the terms that the series does not have.
                double leftOut = 0.0;
                if (2 * top > Terms) {
                    for (int i = 1; i <= top; i++) leftOut += size[i] * sizeFrom[Terms + 1 - i];
                }
                error = (2.0 * z + 2.0 * sizeFrom[1] + error) * error + leftOut;

                // a(n + 1, k) = 2 Z(n) a(n, k) + the sum of a(n, i) a(n, k - i), and + dc in the first term.
                double zx = 2.0 * orbit[2 * n], zy = 2.0 * orbit[2 * n + 1];
                int reach = Math.Min(2 * top, Terms);
                for (int k = 1; k <= reach; k++) {
                    double x = 0.0, y = 0.0;
                    int i = Math.Max(1, k - top), j = k - i;
                    for (; i < j; i++, j--) {
                        x += re[i] * re[j] - im[i] * im[j];
                        y += re[i] * im[j] + im[i] * re[j];
                    }
                    x *= 2.0;
                    y *= 2.0;
                    if (i == j) {
                        x += re[i] * re[i] - im[i] * im[i];
                        y += 2.0 * re[i] * im[i];
                    }
                    nextRe[k] = zx * re[k] - zy * im[k] + x;
                    nextIm[k] = zx * im[k] + zy * re[k] + y;
                }
                nextRe[1] += radius;

                // The sizes, and the terms that are too small to count.
                double first = Length(nextRe[1], nextIm[1]);
                double slope = first;               // M: the derivative is not smaller than this in the disc
                top = 1;
                for (int k = Terms; k >= 2; k--) {
                    double length = k <= reach ? Length(nextRe[k], nextIm[k]) : 0.0;
                    if (length < Negligible * first) {
                        error += length;
                        length = 0.0;
                    }
                    if (length == 0.0) nextRe[k] = nextIm[k] = 0.0;
                    else if (top == 1) top = k;
                    size[k] = length;
                    sizeFrom[k] = sizeFrom[k + 1] + length;
                    slope -= k * length;
                }
                size[1] = first;
                sizeFrom[1] = sizeFrom[2] + first;

                // The conditions at n + 1. Each comparison is false for a NaN, and then the skip ends.
                double delta = sizeFrom[1] + error;
                z = Length(orbit[2 * n + 2], orbit[2 * n + 3]);
                if (!(z + delta < escapeRadius)) { End = OrbitSeriesEnd.Escape; break; }
                if (!(z >= NoRebase * delta)) { End = OrbitSeriesEnd.Rebase; break; }
                if (!(slope > 0.0 && error <= LargestMove * slope)) { End = OrbitSeriesEnd.Error; break; }

                double[] t = re; re = nextRe; nextRe = t;
                t = im; im = nextIm; nextIm = t;
                Skip = n + 1;
                Move = error / slope;
            }
        }

        static double Length(double x, double y) { return Math.Sqrt(x * x + y * y); }
    }
}
