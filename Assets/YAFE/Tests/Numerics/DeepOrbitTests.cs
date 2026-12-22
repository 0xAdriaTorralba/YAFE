using System;
using System.Numerics;
using NUnit.Framework;

namespace YAFE.Numerics.Tests {

    /// The reference orbit of the deep zoom, checked against System.Numerics.BigInteger and against orbit
    /// lengths from an independent calculation (Python integers, 320 fraction bits).
    public class DeepOrbitTests {

        static readonly BigInteger One = BigInteger.One << DeepWords.FractionBits;

        static DeepNumber Parse(string text) {
            Assert.IsTrue(DeepNumber.TryParse(text, out var value), text);
            return value;
        }

        static BigInteger Units(DeepNumber n) {
            BigInteger v = BigInteger.Zero;
            for (int i = DeepWords.Words - 1; i >= 0; i--) v = (v << 32) | n.Words[i];
            return n.IsNegative ? -v : v;
        }

        static double ToDouble(BigInteger units) {
            var words = new uint[DeepWords.Words];
            BigInteger magnitude = BigInteger.Abs(units);
            for (int i = 0; i < DeepWords.Words; i++) words[i] = (uint)((magnitude >> (32 * i)) & 0xFFFFFFFFu);
            return DeepNumber.FromWords(words, units.Sign < 0).ToDouble();
        }

        // The value k of an orbit: high part + low part, for Re (part 0) or Im (part 1).
        static double Value(float[] orbit, int k, int part) {
            return (double)orbit[4 * k + part] + orbit[4 * k + 2 + part];
        }

        // The pair (high, low) of a double: high is the nearest float, low is the rest.
        static void AssertPair(double expected, float[] orbit, int k, int part, string what) {
            float high = (float)expected;
            Assert.AreEqual(high, orbit[4 * k + part], what + " high part, value " + k);
            Assert.AreEqual((float)(expected - high), orbit[4 * k + 2 + part], what + " low part, value " + k);
        }

        // Product of two fixed-point numbers, cut towards zero (the rule of DeepWords.Multiply).
        static BigInteger Product(BigInteger a, BigInteger b) {
            BigInteger p = (BigInteger.Abs(a) * BigInteger.Abs(b)) >> DeepWords.FractionBits;
            return a.Sign * b.Sign < 0 ? -p : p;
        }

        [TestCase("0.25", "0.5", 400)]
        [TestCase("-0.75", "0.1", 400)]
        [TestCase("-1.7499999999999999999999999999123456789012", "0.0000000000000000000000000000000001", 400)]
        [TestCase("0.3", "0.6", 400)]
        [TestCase("-0.776610592599701856564039502552994749328170321", "0.134608961675028166056737270233057809541187496", 400)]
        public void Orbit_IsTheIterationWithAllDigits(string x, string y, int iterations) {
            DeepNumber cx = Parse(x), cy = Parse(y);
            var orbit = new float[4 * (iterations + 1)];
            int count = DeepOrbit.Mandelbrot(cx, cy, iterations, orbit);

            BigInteger bx = Units(cx), by = Units(cy), zx = 0, zy = 0;
            BigInteger limit = new BigInteger(DeepOrbit.EndRadius * DeepOrbit.EndRadius) * One;
            int expected = 0;
            for (int k = 0; ; k++) {
                Assert.Less(k, count, "the orbit is too short");
                AssertPair(ToDouble(zx), orbit, k, 0, "Re");
                AssertPair(ToDouble(zy), orbit, k, 1, "Im");
                expected = k + 1;
                BigInteger x2 = Product(zx, zx), y2 = Product(zy, zy);
                if (k == iterations || x2 + y2 > limit) break;
                BigInteger xy = Product(zx, zy);
                zx = x2 - y2 + bx;
                zy = 2 * xy + by;
            }
            Assert.AreEqual(expected, count);
        }

        [Test]
        public void Orbit_OfSimplePoints() {
            var orbit = new float[4 * 11];
            Assert.AreEqual(11, DeepOrbit.Mandelbrot(DeepNumber.Zero, DeepNumber.Zero, 10, orbit));
            CollectionAssert.AreEqual(new float[44], orbit, "c = 0 stays at 0");

            Assert.AreEqual(11, DeepOrbit.Mandelbrot(DeepNumber.FromDouble(-1.0), DeepNumber.Zero, 10, orbit));
            for (int k = 0; k <= 10; k++) {
                Assert.AreEqual(k % 2 == 0 ? 0f : -1f, orbit[4 * k], "c = -1 has period 2");
                Assert.AreEqual(0f, orbit[4 * k + 1]);
                Assert.AreEqual(0f, orbit[4 * k + 2], "a whole number has no low part");
                Assert.AreEqual(0f, orbit[4 * k + 3]);
            }

            Assert.AreEqual(11, DeepOrbit.Mandelbrot(DeepNumber.Zero, DeepNumber.FromDouble(1.0), 10, orbit));
            float[] i = { 0, 0, 0, 1, -1, 1, 0, -1, -1, 1, 0, -1 };       // c = i: 0, i, -1 + i, -i, -1 + i, -i
            for (int k = 0; k < i.Length / 2; k++) {
                Assert.AreEqual(i[2 * k], orbit[4 * k], "c = i, Re of value " + k);
                Assert.AreEqual(i[2 * k + 1], orbit[4 * k + 1], "c = i, Im of value " + k);
            }
        }

        [Test]
        public void Orbit_HasTheDigitsBelowAFloatInTheLowParts() {
            // Z(1) = c. A float keeps 24 bits of 0.1; the two parts together keep the 53 bits of the double.
            var orbit = new float[4 * 3];
            DeepOrbit.Mandelbrot(DeepNumber.FromDouble(0.1), DeepNumber.FromDouble(-0.7), 2, orbit);
            Assert.AreEqual(0.1f, orbit[4]);
            Assert.AreNotEqual(0f, orbit[6], "0.1 is not a float");
            Assert.AreEqual(0.1, Value(orbit, 1, 0), 0.1 * Math.Pow(2.0, -47));
            Assert.AreEqual(-0.7, Value(orbit, 1, 1), 0.7 * Math.Pow(2.0, -47));
            Assert.Less(Math.Abs(orbit[6]), 0.1 * Math.Pow(2.0, -24), "the low part is below the last bit of the high part");
        }

        [Test]
        public void Orbit_EndsAtTheFirstValueAboveTheEndRadius() {
            var orbit = new float[4 * 101];
            // c = 2: 0, 2, 6, 38, 1446 (> 256).
            Assert.AreEqual(5, DeepOrbit.Mandelbrot(DeepNumber.FromDouble(2.0), DeepNumber.Zero, 100, orbit));
            Assert.AreEqual(38f, orbit[12]);
            Assert.AreEqual(1446f, orbit[16]);
            // |c| > 256: the orbit is 0, c.
            Assert.AreEqual(2, DeepOrbit.Mandelbrot(DeepNumber.FromDouble(300.0), DeepNumber.Zero, 100, orbit));
            Assert.AreEqual(2, DeepOrbit.Mandelbrot(DeepNumber.Zero, DeepNumber.FromDouble(-256.0), 100, orbit));
            Assert.AreEqual(-256f, orbit[5]);
            Assert.AreEqual(2, DeepOrbit.Mandelbrot(DeepNumber.FromDouble(4e9), DeepNumber.FromDouble(-4e9), 100, orbit));
            // |Z(1)| = 255.99 is not above the radius; Z(2) = 255.99^2 + 255.99 = 65786.87 is, and it is in range.
            Assert.AreEqual(3, DeepOrbit.Mandelbrot(Parse("255.99"), DeepNumber.Zero, 100, orbit));
            Assert.AreEqual(65786.8701, Value(orbit, 2, 0), 1e-9);
            // 181.1 + 181.1i: each part is below 256, but |Z| = 256.1.
            Assert.AreEqual(2, DeepOrbit.Mandelbrot(Parse("181.1"), Parse("181.1"), 100, orbit));
            // 181 + 181i: |Z| = 255.97, so the orbit goes on to Z(2) = (181, 65703).
            Assert.AreEqual(3, DeepOrbit.Mandelbrot(Parse("181"), Parse("181"), 100, orbit));
            Assert.AreEqual(65703f, orbit[9]);
        }

        // The view centres of the acceptance bar (docs/deep-zoom/DESIGN.md, section 9). The index of the first
        // |Z| > 256 comes from an independent calculation: 534, 4638 and 264.
        [TestCase("0.00000000000000056548912000782927956224304468", "1.000000000000000466324773730014453453107488357", 535)]
        [TestCase("-0.776610592599701856564039502552994749328170321", "0.134608961675028166056737270233057809541187496", 4639)]
        [TestCase("-0.101096363845622161025785445738312565463805443", "0.956286510809141500771096057730147435809833337", 265)]
        public void Orbit_OfTheBarPoints_HasTheLengthOfTheIndependentCalculation(string x, string y, int expected) {
            var orbit = new float[4 * 10001];
            Assert.AreEqual(expected, DeepOrbit.Mandelbrot(Parse(x), Parse(y), 10000, orbit));
            double re = Value(orbit, expected - 1, 0), im = Value(orbit, expected - 1, 1);
            Assert.Greater(re * re + im * im, 65536.0, "the last value is above the end radius");
            re = Value(orbit, expected - 2, 0);
            im = Value(orbit, expected - 2, 1);
            Assert.LessOrEqual(re * re + im * im, 65536.0, "the value before it is not");
        }

        [Test]
        public void Orbit_StopsAtTheIterationLimit() {
            var orbit = new float[4 * 7];
            for (int k = 0; k < orbit.Length; k++) orbit[k] = 9f;
            Assert.AreEqual(6, DeepOrbit.Mandelbrot(DeepNumber.FromDouble(-1.0), DeepNumber.Zero, 5, orbit));
            for (int k = 0; k < 6; k++) Assert.AreEqual(k % 2 == 0 ? 0f : -1f, orbit[4 * k]);
            Assert.AreEqual(9f, orbit[4 * 6], "nothing is written after the last value");
            Assert.Throws<ArgumentException>(() => DeepOrbit.Mandelbrot(DeepNumber.Zero, DeepNumber.Zero, 7, orbit));
            Assert.Throws<ArgumentException>(() => DeepOrbit.Mandelbrot(DeepNumber.Zero, DeepNumber.Zero, 2, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => DeepOrbit.Mandelbrot(DeepNumber.Zero, DeepNumber.Zero, 0, orbit));
            Assert.Throws<ArgumentNullException>(() => DeepOrbit.Mandelbrot(null, DeepNumber.Zero, 2, orbit));
        }

        [Test]
        public void Orbit_DoesNotChangeItsInputs() {
            DeepNumber cx = Parse("-0.75"), cy = Parse("0.1");
            BigInteger bx = Units(cx), by = Units(cy);
            DeepOrbit.Mandelbrot(cx, cy, 50, new float[204]);
            Assert.AreEqual(bx, Units(cx));
            Assert.AreEqual(by, Units(cy));
            Assert.AreEqual(BigInteger.Zero, Units(DeepNumber.Zero));
        }
    }
}
