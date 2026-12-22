using System;

namespace YAFE.Numerics {

    /// The reference orbit of the deep zoom (docs/deep-zoom/DESIGN.md, section 4): the Mandelbrot iteration of one
    /// point, calculated with all the digits of DeepNumber and written as floats for the GPU.
    public static class DeepOrbit {

        /// The orbit ends when |Z| is above this. It is larger than every escape radius of the 2D page.
        public const int EndRadius = 256;

        /// Floats for each orbit value: Re Z and Im Z, each as a pair of floats (high part, low part).
        public const int Stride = 4;

        /// Z(0) = 0, Z(n + 1) = Z(n)^2 + C for C = (cx, cy). Returns count (2 .. iterations + 1) and writes
        /// Z(0) .. Z(count - 1). Each value is 4 floats, the texel of an RGBA texture:
        ///     orbit[4n] = high part of Re Z(n),  orbit[4n + 1] = high part of Im Z(n),
        ///     orbit[4n + 2] = low part of Re Z(n),  orbit[4n + 3] = low part of Im Z(n).
        /// High part + low part is Z with the digits of a double (48 bits or more). One float (24 bits) is not
        /// sufficient: near a cycle the same rounding error comes back each period and the errors add up.
        /// The orbit ends at Z(iterations), or earlier at the first Z with |Z| > EndRadius: that value is the
        /// last one in the orbit. orbit must have 4 * (iterations + 1) values or more.
        public static int Mandelbrot(DeepNumber cx, DeepNumber cy, int iterations, float[] orbit) {
            if (ReferenceEquals(cx, null)) throw new ArgumentNullException(nameof(cx));
            if (ReferenceEquals(cy, null)) throw new ArgumentNullException(nameof(cy));
            if (iterations < 1) throw new ArgumentOutOfRangeException(nameof(iterations));
            if (orbit == null || orbit.LongLength < (long)Stride * (iterations + 1)) throw new ArgumentException("The orbit array is too small.", nameof(orbit));

            const int n = DeepWords.Words;
            uint[] x = new uint[n], y = new uint[n];            // magnitudes of Re Z and Im Z
            bool xNeg = false, yNeg = false;
            uint[] x2 = new uint[n], y2 = new uint[n], xy = new uint[n], t = new uint[n], wide = new uint[2 * n];
            uint[] cxWords = cx.Words, cyWords = cy.Words;      // read only
            bool cxNeg = cx.IsNegative, cyNeg = cy.IsNegative;

            for (int k = 0; ; k++) {
                double re = DeepWords.ToDouble(x, xNeg), im = DeepWords.ToDouble(y, yNeg);
                float reHigh = (float)re, imHigh = (float)im;
                orbit[Stride * k] = reHigh;
                orbit[Stride * k + 1] = imHigh;
                orbit[Stride * k + 2] = (float)(re - reHigh);       // the difference is exact in a double
                orbit[Stride * k + 3] = (float)(im - imHigh);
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
