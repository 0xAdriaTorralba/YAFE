using System;
using System.Globalization;
using System.Numerics;
using NUnit.Framework;

namespace YAFE.Numerics.Tests {

    /// The series that skips iterations (docs/deep-zoom/DESIGN.md, section 16), against orbits with all digits
    /// (System.Numerics.BigInteger) and against the model in C (Scripts/deepzoom/shader_model.c).
    public class OrbitSeriesTests {

        const string MinibrotX = "0.00000000000000056548912000782927956224304468", MinibrotY = "1.000000000000000466324773730014453453107488357";
        const string SeahorseX = "-0.776610592599701856564039502552994749328170321", SeahorseY = "0.134608961675028166056737270233057809541187496";
        const string SpiralX = "-0.101096363845622161025785445738312565463805443", SpiralY = "0.956286510809141500771096057730147435809833337";
        const string ValleyX = "-0.761845310962800517750111210526890637684447309", ValleyY = "0.087562212010009698615732278380133032325322002";

        static readonly double Corner = Math.Sqrt(0.5);     // from the centre of a square view to its corner

        static DeepNumber Parse(string text) {
            Assert.IsTrue(DeepNumber.TryParse(text, out var value), text);
            return value;
        }

        static OrbitSeries Series(string x, string y, double radius, double escapeRadius, int iterations, out double[] orbit, out int count) {
            orbit = new double[2 * (iterations + 1)];
            count = DeepOrbit.Mandelbrot(Parse(x), Parse(y), iterations, new float[DeepOrbit.Stride * (iterations + 1)], orbit);
            var series = new OrbitSeries();
            series.Calculate(orbit, count, radius, escapeRadius, iterations);
            return series;
        }

        static OrbitSeries Series(string x, string y, double radius, double escapeRadius, int iterations) {
            return Series(x, y, radius, escapeRadius, iterations, out _, out _);
        }

        // The model in C calculates the same skip with its own code (series=16, 512 x 512 pixels or any other size).
        [TestCase(MinibrotX, MinibrotY, 1e-15, 2000, 40)]
        [TestCase(MinibrotX, MinibrotY, 1e-20, 2000, 41)]
        [TestCase(MinibrotX, MinibrotY, 1e-30, 2000, 41)]
        [TestCase(SeahorseX, SeahorseY, 1e-15, 5000, 1243)]
        [TestCase(SeahorseX, SeahorseY, 1e-20, 5000, 1787)]
        [TestCase(SeahorseX, SeahorseY, 1e-30, 5000, 2875)]
        [TestCase(SeahorseX, SeahorseY, 1e-32, 5000, 3093)]
        [TestCase(SpiralX, SpiralY, 1e-15, 500, 116)]
        [TestCase(SpiralX, SpiralY, 1e-20, 500, 156)]
        [TestCase(SpiralX, SpiralY, 1e-30, 500, 237)]
        [TestCase(ValleyX, ValleyY, 1e-30, 10000, 7950)]
        public void Skip_IsThatOfTheModel(string x, string y, double width, int iterations, int expected) {
            foreach (double escapeRadius in new[] { 2.0, 32.0 }) {
                OrbitSeries series = Series(x, y, Corner * width, escapeRadius, iterations);
                Assert.AreEqual(expected, series.Skip, 1.0, "escape radius " + escapeRadius);
                Assert.LessOrEqual(series.Move, OrbitSeries.LargestMove);
            }
        }

        // ---------------------------------------------------------------- against exact orbits

        static readonly BigInteger One = BigInteger.One << DeepWords.FractionBits;

        static BigInteger Units(DeepNumber n) {
            BigInteger v = BigInteger.Zero;
            for (int i = DeepWords.Words - 1; i >= 0; i--) v = (v << 32) | n.Words[i];
            return n.IsNegative ? -v : v;
        }

        // A number with 192 fraction bits as a double. (double)BigInteger is right for these sizes (below 2^1023).
        static double ToDouble(BigInteger units) { return (double)units / (double)One; }

        // For pixels on the rim of the disc and in it: the sum of the series is the delta of the exact orbit after
        // Skip iterations, and before that no pixel escapes and none has the condition of a rebase.
        [TestCase(MinibrotX, MinibrotY, 1e-15, 2000, 2.0)]
        [TestCase(MinibrotX, MinibrotY, 1e-30, 2000, 2.0)]
        [TestCase(SeahorseX, SeahorseY, 1e-15, 5000, 2.0)]
        [TestCase(SeahorseX, SeahorseY, 1e-30, 5000, 32.0)]
        [TestCase(SpiralX, SpiralY, 1e-20, 500, 2.0)]
        [TestCase(SpiralX, SpiralY, 1e-30, 500, 32.0)]
        [TestCase("-0.74", "0.18", 1e-10, 2000, 2.0)]
        public void Series_IsTheExactDelta_AndNoPixelEscapesOrRebasesInTheSkip(string x, string y, double width, int iterations, double escapeRadius) {
            double radius = Corner * width;
            OrbitSeries series = Series(x, y, radius, escapeRadius, iterations);
            Assert.Greater(series.Skip, 5, "a skip to test");
            BigInteger cx = Units(Parse(x)), cy = Units(Parse(y));
            for (int p = 0; p < 7; p++) {
                double part = p == 6 ? 0.37 : 1.0, angle = 0.4 + p * Math.PI / 3.0;
                DeepNumber px = DeepNumber.FromDouble(part * radius * Math.Cos(angle)), py = DeepNumber.FromDouble(part * radius * Math.Sin(angle));
                // The pixel as it is after the rounding of its offset to 192 bits.
                double qx = px.ToDouble() / radius, qy = py.ToDouble() / radius;
                BigInteger ox = Units(px), oy = Units(py);

                // Z: the orbit of the reference point. z: that of the pixel. slope: the derivative of z by c.
                BigInteger zx = 0, zy = 0, x1 = 0, y1 = 0;
                double slopeX = 0.0, slopeY = 0.0;
                for (int n = 1; n <= series.Skip; n++) {
                    double a = ToDouble(x1), b = ToDouble(y1), next = 2.0 * (a * slopeX - b * slopeY) + 1.0;
                    slopeY = 2.0 * (a * slopeY + b * slopeX);
                    slopeX = next;
                    Step(ref zx, ref zy, cx, cy);
                    Step(ref x1, ref y1, cx + ox, cy + oy);
                    double dx = ToDouble(x1 - zx), dy = ToDouble(y1 - zy);
                    a = ToDouble(x1);
                    b = ToDouble(y1);
                    if (!(a * a + b * b < escapeRadius * escapeRadius)) Assert.Fail("pixel " + p + " escapes at iteration " + n + " of " + series.Skip);
                    if (Math.Max(Math.Abs(a), Math.Abs(b)) < Math.Max(Math.Abs(dx), Math.Abs(dy))) Assert.Fail("pixel " + p + " must rebase at iteration " + n + " of " + series.Skip);
                }
                double sx = 0.0, sy = 0.0;
                for (int k = OrbitSeries.Terms; k >= 1; k--) {
                    double tx = sx + series.Re(k), ty = sy + series.Im(k);
                    sx = tx * qx - ty * qy;
                    sy = tx * qy + ty * qx;
                }
                double ex = sx - ToDouble(x1 - zx), ey = sy - ToDouble(y1 - zy);
                // The error as a move of the pixel, in radii: the rounding of the double numbers, 2^-52 for each
                // iteration or less (the orbit has a short cycle, so the same rounding error can come back).
                double move = Math.Sqrt((ex * ex + ey * ey) / (slopeX * slopeX + slopeY * slopeY)) / radius;
                Assert.Less(move, OrbitSeries.LargestMove + 2.3e-16 * (series.Skip + 20), string.Format(CultureInfo.InvariantCulture, "pixel {0}, skip {1}", p, series.Skip));
            }
        }

        static void Step(ref BigInteger x, ref BigInteger y, BigInteger cx, BigInteger cy) {
            BigInteger re = ((x * x - y * y) >> DeepWords.FractionBits) + cx;
            y = ((x * y) >> (DeepWords.FractionBits - 1)) + cy;
            x = re;
        }

        // ---------------------------------------------------------------- the end of the skip

        [Test]
        public void Skip_LeavesOneIterationForTheLoop() {
            // The orbit of the seahorse point is long enough for each of these limits.
            foreach (int iterations in new[] { 1, 2, 3, 100, 1000 }) {
                OrbitSeries series = Series(SeahorseX, SeahorseY, Corner * 1e-30, 2.0, iterations);
                Assert.AreEqual(iterations - 1, series.Skip, "N = " + iterations);
                Assert.AreEqual(OrbitSeriesEnd.Orbit, series.End);
            }
            // An orbit for more iterations than the image has: the limit is that of the image.
            Series(SeahorseX, SeahorseY, Corner * 1e-30, 2.0, 1000, out double[] orbit, out int count);
            var other = new OrbitSeries();
            other.Calculate(orbit, count, Corner * 1e-30, 2.0, 200);
            Assert.AreEqual(199, other.Skip);
        }

        [Test]
        public void Skip_EndsBeforeTheLastValueOfTheOrbit() {
            // C = 0.3 + 0.6i escapes. The disc is so small that no other condition ends the skip before the escape.
            OrbitSeries series = Series("0.3", "0.6", 1e-32, 1000.0, 500, out _, out int count);
            Assert.Less(count, 501, "the orbit ends");
            Assert.LessOrEqual(series.Skip, count - 2);
            Assert.AreEqual(count - 2, series.Skip, "the second rebase rule stays in the loop");
            Assert.AreEqual(OrbitSeriesEnd.Orbit, series.End);
        }

        [Test]
        public void Skip_EndsBeforeAPixelCanEscape() {
            OrbitSeries wide = Series("0.3", "0.6", 1e-32, 100.0, 500, out double[] orbit, out _);
            OrbitSeries narrow = Series("0.3", "0.6", 1e-32, 2.0, 500);
            Assert.AreEqual(OrbitSeriesEnd.Escape, wide.End);
            Assert.AreEqual(OrbitSeriesEnd.Escape, narrow.End);
            Assert.Less(narrow.Skip, wide.Skip);
            foreach (OrbitSeries s in new[] { wide, narrow }) {
                int n = s.Skip;
                Assert.Less(orbit[2 * n] * orbit[2 * n] + orbit[2 * n + 1] * orbit[2 * n + 1], s.EscapeRadius * s.EscapeRadius);
                n++;
                Assert.GreaterOrEqual(orbit[2 * n] * orbit[2 * n] + orbit[2 * n + 1] * orbit[2 * n + 1], 0.999 * s.EscapeRadius * s.EscapeRadius);
            }
        }

        [Test]
        public void Skip_IsZeroWhereNothingCanBeSkipped() {
            // The view centre is 0: Z(1) = 0, and each pixel rebases there.
            OrbitSeries series = Series("0", "0", 1e-12, 2.0, 100);
            Assert.AreEqual(0, series.Skip);
            Assert.AreEqual(OrbitSeriesEnd.Rebase, series.End);
            // An escape radius of 0 or NaN (a material without values), and a radius that is not a number.
            Assert.AreEqual(0, Series(SeahorseX, SeahorseY, 1e-20, 0.0, 100).Skip);
            Assert.AreEqual(0, Series(SeahorseX, SeahorseY, 1e-20, double.NaN, 100).Skip);
            Assert.AreEqual(0, Series(SeahorseX, SeahorseY, double.NaN, 2.0, 100).Skip);
            // An orbit with two values: the centre escapes at once.
            series = Series("300", "0", 1e-20, 2.0, 100, out _, out int count);
            Assert.AreEqual(2, count);
            Assert.AreEqual(0, series.Skip);
        }

        // One object calculates many series: nothing stays from the one before.
        [Test]
        public void Calculate_DoesNotDependOnTheSeriesOfBefore() {
            Series(SeahorseX, SeahorseY, 1e-20, 2.0, 5000, out double[] seahorse, out int seahorseCount);
            Series(SpiralX, SpiralY, 1e-15, 2.0, 500, out double[] spiral, out int spiralCount);
            var used = new OrbitSeries();
            used.Calculate(seahorse, seahorseCount, 1e-20, 2.0, 5000);
            used.Calculate(spiral, spiralCount, 1e-15, 2.0, 500);
            var fresh = new OrbitSeries();
            fresh.Calculate(spiral, spiralCount, 1e-15, 2.0, 500);
            Assert.AreEqual(fresh.Skip, used.Skip);
            Assert.AreEqual(fresh.Move, used.Move);
            for (int k = 1; k <= OrbitSeries.Terms; k++) {
                Assert.AreEqual(fresh.Re(k), used.Re(k), "Re " + k);
                Assert.AreEqual(fresh.Im(k), used.Im(k), "Im " + k);
            }
        }

        // A smaller disc never gives a shorter skip, and a larger one never a longer skip.
        [Test]
        public void Skip_GetsShorterWithTheRadius() {
            int before = int.MaxValue;
            for (double radius = 1e-30; radius < 1e-9; radius *= 7.0) {
                int skip = Series(SeahorseX, SeahorseY, radius, 2.0, 5000).Skip;
                Assert.LessOrEqual(skip, before, "radius " + radius);
                Assert.Greater(skip, 0);
                before = skip;
            }
        }
    }
}
