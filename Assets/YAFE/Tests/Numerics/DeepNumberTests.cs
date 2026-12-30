using System;
using System.Globalization;
using System.Numerics;
using NUnit.Framework;

namespace YAFE.Numerics.Tests {

    /// The fixed-point numbers of the deep zoom, checked against System.Numerics.BigInteger.
    public class DeepNumberTests {

        static readonly BigInteger One = BigInteger.One << DeepWords.FractionBits;

        static BigInteger ToBig(uint[] words) {
            BigInteger v = BigInteger.Zero;
            for (int i = DeepWords.Words - 1; i >= 0; i--) v = (v << 32) | words[i];
            return v;
        }

        static BigInteger ToBig(DeepNumber n) {
            BigInteger v = ToBig(n.Words);
            return n.IsNegative ? -v : v;
        }

        static uint[] WordsOf(params uint[] lowWords) {
            var w = new uint[DeepWords.Words];
            Array.Copy(lowWords, w, lowWords.Length);
            return w;
        }

        /// 2^exponent, by exact steps.
        static double PowerOfTwo(int exponent) {
            double v = 1.0;
            for (int i = 0; i < Math.Abs(exponent); i++) v = exponent < 0 ? v * 0.5 : v * 2.0;
            return v;
        }

        /// The double nearest to magnitude * 2^-192 (ties to even), calculated with integers.
        static double NearestDouble(BigInteger magnitude) {
            if (magnitude.IsZero) return 0.0;
            int length = 0;
            while (!(magnitude >> length).IsZero) length++;
            if (length <= 53) return (double)(ulong)magnitude * PowerOfTwo(-DeepWords.FractionBits);
            int shift = length - 53;
            BigInteger q = magnitude >> shift;
            BigInteger rest = magnitude - (q << shift);
            BigInteger half = BigInteger.One << (shift - 1);
            if (rest > half || (rest == half && !q.IsEven)) q += 1;
            return (double)(ulong)q * PowerOfTwo(shift - DeepWords.FractionBits);
        }

        static uint[] RandomWords(Random rng, uint integerLimit) {
            var w = new uint[DeepWords.Words];
            for (int i = 0; i < DeepWords.FractionWords; i++) {
                // Words of all zeros and all ones are the hard cases for carries.
                int kind = rng.Next(8);
                w[i] = kind == 0 ? 0u : kind == 1 ? 0xFFFFFFFFu : (uint)rng.Next() ^ ((uint)rng.Next() << 1);
            }
            w[DeepWords.FractionWords] = (uint)rng.Next((int)integerLimit);
            return w;
        }

        // ---------------------------------------------------------------- words

        [Test]
        public void Words_AddAndSubtract_AreExact() {
            var rng = new Random(11);
            var r = new uint[DeepWords.Words];
            for (int n = 0; n < 2000; n++) {
                uint[] a = RandomWords(rng, 40000), b = RandomWords(rng, 40000);
                Assert.AreEqual(0u, DeepWords.Add(a, b, r));
                Assert.AreEqual(ToBig(a) + ToBig(b), ToBig(r));
                if (DeepWords.Compare(a, b) < 0) { var t = a; a = b; b = t; }
                DeepWords.Subtract(a, b, r);
                Assert.AreEqual(ToBig(a) - ToBig(b), ToBig(r));
            }
        }

        [Test]
        public void Words_AddSigned_HasTheSignOfTheSum() {
            var rng = new Random(12);
            var r = new uint[DeepWords.Words];
            for (int n = 0; n < 2000; n++) {
                uint[] a = RandomWords(rng, 40000), b = n % 50 == 0 ? (uint[])a.Clone() : RandomWords(rng, 40000);
                bool an = rng.Next(2) == 0, bn = rng.Next(2) == 0;
                bool rn = DeepWords.AddSigned(a, an, b, bn, r, out bool overflow);
                BigInteger expected = (an ? -ToBig(a) : ToBig(a)) + (bn ? -ToBig(b) : ToBig(b));
                Assert.AreEqual(expected, rn ? -ToBig(r) : ToBig(r));
                Assert.AreEqual(expected.Sign < 0, rn, "zero is not negative");
                Assert.IsFalse(overflow);
            }
        }

        [Test]
        public void Words_AddSigned_WorksInPlace() {
            var rng = new Random(13);
            for (int n = 0; n < 500; n++) {
                uint[] a = RandomWords(rng, 40000), b = RandomWords(rng, 40000);
                bool an = rng.Next(2) == 0, bn = rng.Next(2) == 0;
                BigInteger expected = (an ? -ToBig(a) : ToBig(a)) + (bn ? -ToBig(b) : ToBig(b));
                uint[] result = n % 2 == 0 ? a : b;         // the result is the first or the second input
                bool rn = DeepWords.AddSigned(a, an, b, bn, result, out _);
                Assert.AreEqual(expected, rn ? -ToBig(result) : ToBig(result));
            }
        }

        [Test]
        public void Words_Overflow_IsReported() {
            var r = new uint[DeepWords.Words];
            var wide = new uint[2 * DeepWords.Words];
            uint[] top = WordsOf(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu);
            uint[] unit = WordsOf(1u);
            Assert.AreEqual(1u, DeepWords.Add(top, unit, r), "2^32 - unit + unit");
            Assert.IsTrue(DeepWords.IsZero(r));

            DeepWords.AddSigned(top, false, unit, false, r, out bool overflow);
            Assert.IsTrue(overflow);
            DeepWords.AddSigned(top, true, unit, true, r, out overflow);
            Assert.IsTrue(overflow);
            DeepWords.AddSigned(top, true, unit, false, r, out overflow);
            Assert.IsFalse(overflow, "a difference cannot overflow");

            uint[] a = WordsOf(0, 0, 0, 0, 0, 0, 65536u), b = WordsOf(0, 0, 0, 0, 0, 0, 65536u);
            Assert.AreEqual(1u, DeepWords.Multiply(a, b, r, wide), "65536 * 65536 = 2^32");
            Assert.IsTrue(DeepWords.IsZero(r));
            a[DeepWords.FractionWords] = 65535u;
            Assert.AreEqual(0u, DeepWords.Multiply(a, b, r, wide));
            Assert.AreEqual(new BigInteger(4294901760u) * One, ToBig(r));
            // The largest product: (2^32 - unit)^2 is just below 2^64.
            Assert.AreEqual(0xFFFFFFFFu, DeepWords.Multiply(top, top, r, wide));
        }

        [Test]
        public void Words_Multiply_IsTheProductCutAtTheLastBit() {
            var rng = new Random(14);
            var r = new uint[DeepWords.Words];
            var wide = new uint[2 * DeepWords.Words];
            for (int n = 0; n < 2000; n++) {
                uint[] a = RandomWords(rng, 60000), b = RandomWords(rng, 60000);
                BigInteger expected = (ToBig(a) * ToBig(b)) >> DeepWords.FractionBits;
                DeepWords.Multiply(a, b, r, wide);
                Assert.AreEqual(expected, ToBig(r));
            }
        }

        [Test]
        public void Words_Multiply_InPlaceSquare() {
            var rng = new Random(15);
            var wide = new uint[2 * DeepWords.Words];
            for (int n = 0; n < 500; n++) {
                uint[] a = RandomWords(rng, 60000);
                BigInteger expected = (ToBig(a) * ToBig(a)) >> DeepWords.FractionBits;
                DeepWords.Multiply(a, a, a, wide);
                Assert.AreEqual(expected, ToBig(a));
            }
        }

        [Test]
        public void Words_Multiply_ResultCanBeAnInput() {
            var rng = new Random(16);
            var wide = new uint[2 * DeepWords.Words];
            for (int n = 0; n < 500; n++) {
                uint[] a = RandomWords(rng, 60000), b = RandomWords(rng, 60000);
                BigInteger expected = (ToBig(a) * ToBig(b)) >> DeepWords.FractionBits;
                uint[] result = n % 2 == 0 ? a : b;
                Assert.AreEqual(0u, DeepWords.Multiply(a, b, result, wide));
                Assert.AreEqual(expected, ToBig(result));
            }
        }

        // ---------------------------------------------------------------- double

        [Test]
        public void FromDouble_IsExact_AndComesBack() {
            var rng = new Random(21);
            for (int n = 0; n < 5000; n++) {
                // Magnitudes from 4.2e9 (just below 2^32) down to 1e-40: every bit of the double is above 2^-192.
                double v = (rng.NextDouble() * 2.0 - 1.0) * Math.Pow(2.0, rng.Next(-130, 33));
                var d = DeepNumber.FromDouble(v);
                Assert.AreEqual(v, d.ToDouble(), "v=" + v.ToString("R", CultureInfo.InvariantCulture));
                Assert.AreEqual(Math.Sign(v), d.Sign);
            }
            Assert.AreEqual(0, DeepNumber.FromDouble(0.0).Sign);
            Assert.AreEqual(0, DeepNumber.FromDouble(-0.0).Sign);
            Assert.AreEqual(One, ToBig(DeepNumber.FromDouble(1.0)));
            Assert.AreEqual(-(One >> 2), ToBig(DeepNumber.FromDouble(-0.25)));
            Assert.AreEqual(One * 2147483648u, ToBig(DeepNumber.FromDouble(2147483648.0)), "2^31 is the top bit");
            // The largest double below 2^32: 53 ones from the top bit down.
            double largest = 4294967295.9999995;
            var words = DeepNumber.FromDouble(largest).Words;
            Assert.AreEqual(0xFFFFFFFFu, words[6]);
            Assert.AreEqual(0xFFFFF800u, words[5]);
            Assert.AreEqual(0u, words[4]);
            Assert.AreEqual(largest, DeepNumber.FromDouble(largest).ToDouble());
        }

        [Test]
        public void FromDouble_CutsWhatIsBelowTheLastBit_AndRefusesLargeNumbers() {
            Assert.AreEqual(BigInteger.One, ToBig(DeepNumber.FromDouble(Math.Pow(2.0, -192))));
            Assert.AreEqual(BigInteger.Zero, ToBig(DeepNumber.FromDouble(Math.Pow(2.0, -193))));
            Assert.AreEqual(new BigInteger(3), ToBig(DeepNumber.FromDouble(3.5 * Math.Pow(2.0, -192))));
            Assert.AreEqual(BigInteger.Zero, ToBig(DeepNumber.FromDouble(double.Epsilon)));
            Assert.Throws<ArgumentOutOfRangeException>(() => DeepNumber.FromDouble(4294967296.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => DeepNumber.FromDouble(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => DeepNumber.FromDouble(double.PositiveInfinity));
        }

        [Test]
        public void ToDouble_IsWithinOneUnitOfTheLastBit() {
            var rng = new Random(22);
            for (int n = 0; n < 4000; n++) {
                uint[] w = RandomWords(rng, 3);
                // Integer parts of all sizes, and numbers whose top word is any of the 7 words.
                int kind = rng.Next(4);
                if (kind == 1) w[DeepWords.FractionWords] = (uint)rng.Next() << 1 | 1u;
                if (kind == 2) w[DeepWords.FractionWords] = (uint)rng.Next(1 << 21, 1 << 30);
                if (kind == 3) {
                    for (int i = rng.Next(1, DeepWords.Words); i < DeepWords.Words; i++) w[i] = 0;
                }
                var d = DeepNumber.FromWords(w, rng.Next(2) == 0);
                double nearest = NearestDouble(ToBig(w));
                double got = Math.Abs(d.ToDouble());
                // One unit of the last bit of a double v is at most |v| * 2^-52.
                Assert.LessOrEqual(Math.Abs(got - nearest), nearest * PowerOfTwo(-52), ToBig(w).ToString());
                Assert.AreEqual(d.Sign, Math.Sign(d.ToDouble()));
            }
        }

        [Test]
        public void ToDouble_SmallAndLargeNumbers() {
            // Only the lowest word: (2^31 + 1) units. A double holds that number exactly.
            Assert.AreEqual(2147483649.0 * PowerOfTwo(-192), DeepNumber.FromWords(WordsOf(0x80000001u), false).ToDouble());
            Assert.AreEqual(-PowerOfTwo(-192), DeepNumber.FromWords(WordsOf(1u), true).ToDouble());
            // 2^32 - 2^-64: the nearest double is 2^32.
            Assert.AreEqual(4294967296.0,
                DeepNumber.FromWords(WordsOf(0, 0, 0, 0, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu), false).ToDouble());
            Assert.AreEqual(0.0, DeepNumber.Zero.ToDouble());
        }

        // ---------------------------------------------------------------- arithmetic

        [Test]
        public void Arithmetic_KeepsWhatADoubleLoses() {
            // A view centre with 40 digits, and a pan step of 1e-33: a double cannot hold their sum.
            Assert.IsTrue(DeepNumber.TryParse("-1.7499999999999999999999999999123456789012", out var centre));
            double step = 1e-33;
            DeepNumber moved = centre.Add(step);
            Assert.AreNotEqual(centre, moved);
            Assert.AreEqual(1, moved.CompareTo(centre));
            Assert.AreEqual(step, moved.Subtract(centre).ToDouble(), step * 1e-12);
            Assert.AreEqual(centre, moved.Add(-step));
            Assert.AreEqual(-1.75, centre.ToDouble());
        }

        [Test]
        public void Arithmetic_MatchesBigInteger() {
            var rng = new Random(23);
            for (int n = 0; n < 1000; n++) {
                var a = DeepNumber.FromWords(RandomWords(rng, 60000), rng.Next(2) == 0);
                var b = DeepNumber.FromWords(RandomWords(rng, 60000), rng.Next(2) == 0);
                BigInteger x = ToBig(a), y = ToBig(b);
                Assert.AreEqual(x + y, ToBig(a.Add(b)));
                Assert.AreEqual(x - y, ToBig(a.Subtract(b)));
                Assert.AreEqual(-x, ToBig(a.Negate()));
                // The product is cut towards zero.
                BigInteger product = (BigInteger.Abs(x) * BigInteger.Abs(y)) >> DeepWords.FractionBits;
                Assert.AreEqual(x.Sign * y.Sign < 0 ? -product : product, ToBig(a.Multiply(b)));
                Assert.AreEqual(x.CompareTo(y), a.CompareTo(b));
                Assert.AreEqual(x == y, a.Equals(b));
            }
        }

        [Test]
        public void Arithmetic_OutOfRange_IsAnException() {
            var big = DeepNumber.FromDouble(4e9);
            Assert.Throws<OverflowException>(() => big.Add(big));
            Assert.Throws<OverflowException>(() => big.Negate().Subtract(big));
            Assert.Throws<OverflowException>(() => big.Add(4e9));
            Assert.AreEqual(DeepNumber.Zero, big.Subtract(big));
            var side = DeepNumber.FromDouble(65536.0);
            Assert.Throws<OverflowException>(() => side.Multiply(side));
            Assert.Throws<OverflowException>(() => side.Multiply(side.Negate()));
            Assert.AreEqual("4294901760", DeepNumber.FromDouble(65535.0).Multiply(side).ToString());
        }

        [Test]
        public void Operators_CompareTheValues() {
            Assert.IsTrue(DeepNumber.TryParse("0.5", out var a));
            var b = DeepNumber.FromDouble(0.5);
            Assert.IsFalse(ReferenceEquals(a, b));
            Assert.IsTrue(a == b);
            Assert.IsFalse(a != b);
            Assert.IsTrue(a != b.Negate());
            DeepNumber none = null;
            Assert.IsTrue(none == null);
            Assert.IsFalse(a == none);
            Assert.IsTrue(none != a);
        }

        [Test]
        public void Zero_HasNoSign() {
            var a = DeepNumber.FromDouble(0.5);
            DeepNumber zero = a.Subtract(a);
            Assert.AreEqual(0, zero.Sign);
            Assert.AreEqual(DeepNumber.Zero, zero);
            Assert.AreEqual(DeepNumber.Zero, zero.Negate());
            Assert.AreEqual(DeepNumber.Zero.GetHashCode(), zero.Negate().GetHashCode());
            Assert.AreEqual("0", zero.Negate().ToString());
            Assert.IsFalse(a.Equals(null));
            Assert.AreEqual(1, a.CompareTo(null));
        }

        // ---------------------------------------------------------------- decimal text

        [TestCase("0", "0")]
        [TestCase("-0", "0")]
        [TestCase("+0.000", "0")]
        [TestCase("2", "2")]
        [TestCase("-2", "-2")]
        [TestCase("3.", "3")]
        [TestCase(".5", "0.5")]
        [TestCase("-.25", "-0.25")]
        [TestCase("+1.5", "1.5")]
        [TestCase("007.250", "7.25")]
        [TestCase("0.1", "0.1")]
        [TestCase("-0.75", "-0.75")]
        [TestCase("1e0", "1")]
        [TestCase("1.5e3", "1500")]
        [TestCase("1.5E-3", "0.0015")]
        [TestCase("-25e-4", "-0.0025")]
        [TestCase("12345e-10", "0.0000012345")]
        [TestCase("0.00001e5", "1")]
        [TestCase("0.001e+2", "0.1")]
        [TestCase("1e-30", "0.000000000000000000000000000001")]
        [TestCase("2147483647", "2147483647")]
        [TestCase("2147483648", "2147483648")]
        [TestCase("4294967295", "4294967295")]
        [TestCase("-4294967295", "-4294967295")]
        [TestCase("4294967295.99999999999999999999999999999999999999999999999999999999", "4294967295.99999999999999999999999999999999999999999999999999999999")]
        [TestCase("1e0000000001", "10")]
        [TestCase("25e-0000000001", "2.5")]
        [TestCase("-1.74999999999999999999999999991234567890123456789", "-1.74999999999999999999999999991234567890123456789")]
        [TestCase("0.30000000000000004", "0.30000000000000004")]
        public void Parse_ThenToString(string text, string expected) {
            Assert.IsTrue(DeepNumber.TryParse(text, out var n), text);
            Assert.AreEqual(expected, n.ToString());
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("-")]
        [TestCase(".")]
        [TestCase("e5")]
        [TestCase("1e")]
        [TestCase("1e+")]
        [TestCase("1.2.3")]
        [TestCase("--1")]
        [TestCase("1 ")]
        [TestCase(" 1")]
        [TestCase("1,5")]
        [TestCase("0x10")]
        [TestCase("NaN")]
        [TestCase("Infinity")]
        [TestCase("4294967296")]
        [TestCase("-4294967296")]
        [TestCase("4294967295.99999999999999999999999999999999999999999999999999999999999")]
        [TestCase("1e10")]
        [TestCase("1e1000000")]
        [TestCase("1e-1000000")]
        [TestCase("0.0000001e10000007")]
        [TestCase("99999999999999999999")]
        [TestCase("１２")]
        public void Parse_RefusesWhatIsNotANumberOfTheRange(string text) {
            Assert.IsFalse(DeepNumber.TryParse(text, out var n), text ?? "null");
            Assert.IsNull(n);
        }

        [Test]
        public void Parse_NumbersBelowTheLastBitAreZero() {
            Assert.IsTrue(DeepNumber.TryParse("1e-70", out var tiny));
            Assert.AreEqual(DeepNumber.Zero, tiny);
            Assert.IsTrue(DeepNumber.TryParse("-5e-100000", out tiny));
            Assert.AreEqual(DeepNumber.Zero, tiny);
            Assert.IsTrue(DeepNumber.TryParse("0." + new string('0', 3000) + "7", out tiny));
            Assert.AreEqual(DeepNumber.Zero, tiny);
        }

        [Test]
        public void Parse_IsTheNearestFixedPointNumber() {
            var rng = new Random(31);
            for (int n = 0; n < 500; n++) {
                int digits = rng.Next(1, 70);
                var text = new System.Text.StringBuilder(rng.Next(2) == 0 ? "-" : "");
                text.Append(rng.Next(0, 3)).Append('.');
                BigInteger numerator = BigInteger.Zero;
                for (int k = 0; k < digits; k++) {
                    int d = rng.Next(10);
                    text.Append((char)('0' + d));
                    numerator = numerator * 10 + d;
                }
                Assert.IsTrue(DeepNumber.TryParse(text.ToString(), out var value));
                // Both sides times 10^digits * 2^192: the difference is at most half a unit of the last bit
                // (plus 2^-62 of a unit: the conversion works with 64 more bits, not with all of them).
                BigInteger scale = BigInteger.Pow(10, digits);
                BigInteger integer = text[text[0] == '-' ? 1 : 0] - '0';
                BigInteger exact = (integer * scale + numerator) * One;
                BigInteger got = BigInteger.Abs(ToBig(value)) * scale;
                Assert.LessOrEqual(2 * BigInteger.Abs(got - exact), scale + (scale >> 62), text.ToString());
                Assert.AreEqual(text[0] == '-' && !value.Equals(DeepNumber.Zero), value.Sign < 0);
            }
        }

        [Test]
        public void Parse_RoundsAtHalfAUnit() {
            // One unit is 2^-192 = 1.593e-58; half a unit is 7.965e-59.
            Assert.IsTrue(DeepNumber.TryParse("8e-59", out var up));
            Assert.AreEqual(BigInteger.One, ToBig(up));
            Assert.IsTrue(DeepNumber.TryParse("7.9e-59", out var down));
            Assert.AreEqual(BigInteger.Zero, ToBig(down));
            Assert.IsTrue(DeepNumber.TryParse("-2.4e-58", out var two));        // 1.506 units
            Assert.AreEqual(new BigInteger(-2), ToBig(two));
            // The carry of the rounding goes through all the fraction words into the integer word.
            Assert.IsTrue(DeepNumber.TryParse("0." + new string('9', 70), out var one));
            Assert.AreEqual(One, ToBig(one));
            Assert.IsTrue(DeepNumber.TryParse("2147483647." + new string('9', 59), out var next));
            Assert.AreEqual(One * 2147483648u, ToBig(next));
        }

        [Test]
        public void NumberToTextToNumber_IsNotExact() {
            // The text has 56 fraction digits; the number has 192 fraction bits (57.8 digits).
            Assert.AreEqual("0", DeepNumber.FromWords(WordsOf(1u), true).ToString(), "one unit is below 0.5e-56");
            var forty = DeepNumber.FromWords(WordsOf(40u), false);
            string text = forty.ToString();
            Assert.AreEqual("0." + new string('0', 55) + "1", text);
            Assert.IsTrue(DeepNumber.TryParse(text, out var back));
            Assert.AreEqual(new BigInteger(63), ToBig(back), "1e-56 is 62.8 units");
            // The largest number is written as 2^32, which is outside the range.
            var largest = DeepNumber.FromWords(WordsOf(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu), false);
            Assert.AreEqual("4294967296", largest.ToString());
            Assert.IsFalse(DeepNumber.TryParse(largest.ToString(), out _));
            // The number that comes back is never more than 0.5e-56 away.
            var rng = new Random(33);
            BigInteger limit = One / BigInteger.Pow(10, 56) / 2 + 1;
            for (int n = 0; n < 500; n++) {
                var value = DeepNumber.FromWords(RandomWords(rng, 3), rng.Next(2) == 0);
                Assert.IsTrue(DeepNumber.TryParse(value.ToString(), out var again));
                Assert.LessOrEqual(BigInteger.Abs(ToBig(again) - ToBig(value)), limit);
            }
        }

        [Test]
        public void Text_ComesBackTheSame_UpToMaxFractionDigits() {
            var rng = new Random(32);
            for (int n = 0; n < 2000; n++) {
                int digits = rng.Next(1, DeepNumber.MaxFractionDigits + 1);
                var text = new System.Text.StringBuilder(rng.Next(2) == 0 ? "-" : "");
                text.Append(rng.Next(0, 3)).Append('.');
                for (int k = 0; k < digits - 1; k++) text.Append((char)('0' + rng.Next(10)));
                text.Append((char)('1' + rng.Next(9)));        // no zero at the end: the text is in its short form
                string s = text.ToString();
                Assert.IsTrue(DeepNumber.TryParse(s, out var value));
                Assert.AreEqual(s, value.ToString(), "all digits");
                Assert.AreEqual(s, value.ToString(digits), "exactly its digits");
                // And a second time: the text of a link does not change when a bookmark is saved again.
                Assert.IsTrue(DeepNumber.TryParse(value.ToString(), out var again));
                Assert.AreEqual(value, again);
            }
        }

        [TestCase("0.125", 2, "0.13")]
        [TestCase("-0.125", 2, "-0.13")]
        [TestCase("0.124999", 2, "0.12")]
        [TestCase("0.999", 2, "1")]
        [TestCase("-0.999", 2, "-1")]
        [TestCase("1.999999", 3, "2")]
        [TestCase("0.5", 0, "1")]
        [TestCase("0.25", 0, "0")]
        [TestCase("-0.004", 2, "0")]
        [TestCase("123.456", 1, "123.5")]
        [TestCase("0.000000000000000000000000000001234", 31, "0.0000000000000000000000000000012")]
        public void ToString_RoundsHalfAwayFromZero(string text, int digits, string expected) {
            Assert.IsTrue(DeepNumber.TryParse(text, out var n));
            Assert.AreEqual(expected, n.ToString(digits));
        }

        [Test]
        public void ToString_OfADouble_HasItsDigits() {
            Assert.AreEqual("-0.75", DeepNumber.FromDouble(-0.75).ToString());
            Assert.AreEqual("0.1", DeepNumber.FromDouble(0.1).ToString(16));
            Assert.AreEqual("0.10000000000000001", DeepNumber.FromDouble(0.1).ToString(17));
            Assert.AreEqual("0.1000000000000000055511151231257827021181583404541015625", DeepNumber.FromDouble(0.1).ToString());
            Assert.AreEqual("2", DeepNumber.FromDouble(1.5).ToString(-3), "fewer than 0 digits is 0 digits");
        }
    }
}
