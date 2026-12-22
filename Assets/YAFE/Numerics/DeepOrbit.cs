using System;

namespace YAFE.Numerics {

    /// The reference orbit of the deep zoom (docs/deep-zoom/DESIGN.md, section 4): the Mandelbrot iteration of one
    /// point, calculated with all the digits of DeepNumber and written as floats for the GPU.
    public static class DeepOrbit {

        /// The orbit ends when |Z| is above this. It is larger than every escape radius of the 2D page.
        public const int EndRadius = 256;

        /// Z(0) = 0, Z(n + 1) = Z(n)^2 + C for C = (cx, cy). Writes Re Z(n) to orbit[stride * n] and Im Z(n) to
        /// orbit[stride * n + 1], for n = 0 .. count - 1, and returns count (2 .. iterations + 1).
        /// The orbit ends at Z(iterations), or earlier at the first Z with |Z| > EndRadius: that value is the
        /// last one in the orbit. orbit must have stride * (iterations + 1) values or more; stride is 2 or more
        /// (4 for the texels of an RGBA texture).
        public static int Mandelbrot(DeepNumber cx, DeepNumber cy, int iterations, float[] orbit, int stride = 2) {
            if (ReferenceEquals(cx, null)) throw new ArgumentNullException(nameof(cx));
            if (ReferenceEquals(cy, null)) throw new ArgumentNullException(nameof(cy));
            if (iterations < 1) throw new ArgumentOutOfRangeException(nameof(iterations));
            if (stride < 2) throw new ArgumentOutOfRangeException(nameof(stride));
            if (orbit == null || orbit.LongLength < (long)stride * (iterations + 1)) throw new ArgumentException("The orbit array is too small.", nameof(orbit));

            const int n = DeepWords.Words;
            uint[] x = new uint[n], y = new uint[n];            // magnitudes of Re Z and Im Z
            bool xNeg = false, yNeg = false;
            uint[] x2 = new uint[n], y2 = new uint[n], xy = new uint[n], t = new uint[n], wide = new uint[2 * n];
            uint[] cxWords = cx.Words, cyWords = cy.Words;      // read only
            bool cxNeg = cx.IsNegative, cyNeg = cy.IsNegative;

            for (int k = 0; ; k++) {
                orbit[stride * k] = (float)DeepWords.ToDouble(x, xNeg);
                orbit[stride * k + 1] = (float)DeepWords.ToDouble(y, yNeg);
                if (k == iterations) return k + 1;
                // The end test looks at the integer parts first, so the squares below are at most 65536 each
                // and nothing goes above the 32 integer bits.
                if (x[n - 1] >= EndRadius || y[n - 1] >= EndRadius) return k + 1;
                DeepWords.Multiply(x, x, x2, wide);
                DeepWords.Multiply(y, y, y2, wide);
                DeepWords.Add(x2, y2, t);
                if (AboveEndRadius(t)) return k + 1;
                DeepWords.Multiply(x, y, xy, wide);
                // Re: x^2 - y^2 + cx.
                bool neg = DeepWords.AddSigned(x2, false, y2, true, t, out _);
                bool nextXNeg = DeepWords.AddSigned(t, neg, cxWords, cxNeg, x, out _);
                // Im: 2 x y + cy.
                DeepWords.Add(xy, xy, xy);
                yNeg = DeepWords.AddSigned(xy, xNeg != yNeg, cyWords, cyNeg, y, out _);
                xNeg = nextXNeg;
            }
        }

        /// True when the magnitude is above EndRadius^2.
        static bool AboveEndRadius(uint[] squared) {
            const uint limit = EndRadius * EndRadius;
            uint integer = squared[DeepWords.Words - 1];
            if (integer != limit) return integer > limit;
            for (int i = 0; i < DeepWords.FractionWords; i++) {
                if (squared[i] != 0) return true;
            }
            return false;
        }
    }
}
