using System;
using System.Text;

namespace YAFE.Numerics {

    /// A number with more digits than a double, for the deep zoom: the view centre and the reference orbit.
    /// Binary fixed point with a sign: 32 integer bits and 192 fraction bits (one unit is 2^-192, about 1.6e-58).
    /// |value| < 2^32: a result outside that range is an OverflowException.
    /// A DeepNumber does not change after it is made.
    public sealed class DeepNumber : IEquatable<DeepNumber>, IComparable<DeepNumber> {

        /// The largest number of decimal fraction digits that ToString writes.
        ///
        /// Text to number to text is exact: a text that ToString can write (no '+', no exponent, no zeros that are
        /// not necessary, at most this many fraction digits) comes back the same from TryParse and ToString.
        /// Number to text to number is not exact: one step of the last decimal digit (1e-56) holds about 63
        /// numbers, so the number that comes back can be up to 0.5e-56 away. One case has no way back: a number
        /// less than 0.5e-56 below 2^32 is written as "4294967296", and TryParse refuses that text.
        public const int MaxFractionDigits = 56;

        /// TryParse reads at most this many fraction digits; the digits after them are below the last bit.
        const int MaxParsedDigits = 80;

        // Extra words below the fraction while a decimal text is read, so the result has a correct last bit.
        const int GuardWords = 2;

        readonly uint[] words;      // magnitude, DeepWords layout
        readonly bool negative;     // false for zero

        public static readonly DeepNumber Zero = new DeepNumber(new uint[DeepWords.Words], false);

        DeepNumber(uint[] words, bool negative) {
            this.words = words;
            this.negative = negative && !DeepWords.IsZero(words);
        }

        /// The magnitude (DeepWords layout). This is the array of the number, not a copy, and other numbers can
        /// share it (Negate, Zero): never give it to a DeepWords function as the result. Use CopyWordsTo for a
        /// buffer that changes.
        internal uint[] Words { get { return words; } }

        /// Copies the magnitude to target (DeepWords.Words words).
        internal void CopyWordsTo(uint[] target) {
            Array.Copy(words, target, DeepWords.Words);
        }

        internal bool IsNegative { get { return negative; } }

        /// A copy of the words becomes the number.
        internal static DeepNumber FromWords(uint[] source, bool negative) {
            var copy = new uint[DeepWords.Words];
            Array.Copy(source, copy, DeepWords.Words);
            return new DeepNumber(copy, negative);
        }

        /// -1, 0 or 1.
        public int Sign { get { return negative ? -1 : DeepWords.IsZero(words) ? 0 : 1; } }

        // ---------------------------------------------------------------- double

        /// The exact value of a double. Bits below 2^-192 are cut off. |v| must be less than 2^32.
        public static DeepNumber FromDouble(double v) {
            var w = new uint[DeepWords.Words];
            if (!DeepWords.FromDouble(v, w)) throw new ArgumentOutOfRangeException(nameof(v), "Not a number below 2^32.");
            return new DeepNumber(w, v < 0.0);
        }

        /// The nearest double (within one unit of its last bit).
        public double ToDouble() {
            return DeepWords.ToDouble(words, negative);
        }

        // ---------------------------------------------------------------- arithmetic

        public DeepNumber Negate() {
            return new DeepNumber(words, !negative);
        }

        /// The sum (exact). OverflowException when |sum| is 2^32 or more.
        public DeepNumber Add(DeepNumber other) {
            if (ReferenceEquals(other, null)) throw new ArgumentNullException(nameof(other));
            return Sum(other.words, other.negative);
        }

        /// The difference (exact). OverflowException when |difference| is 2^32 or more.
        public DeepNumber Subtract(DeepNumber other) {
            if (ReferenceEquals(other, null)) throw new ArgumentNullException(nameof(other));
            return Sum(other.words, !other.negative);
        }

        DeepNumber Sum(uint[] otherWords, bool otherNegative) {
            var r = new uint[DeepWords.Words];
            bool neg = DeepWords.AddSigned(words, negative, otherWords, otherNegative, r, out bool overflow);
            if (overflow) throw new OverflowException("The sum is not below 2^32.");
            return new DeepNumber(r, neg);
        }

        /// This number plus a double (exact: a pan or zoom step of the view).
        public DeepNumber Add(double v) {
            return v == 0.0 ? this : Add(FromDouble(v));
        }

        /// The product; the bits below 2^-192 are cut off. OverflowException when |product| is 2^32 or more.
        public DeepNumber Multiply(DeepNumber other) {
            if (ReferenceEquals(other, null)) throw new ArgumentNullException(nameof(other));
            var r = new uint[DeepWords.Words];
            if (DeepWords.Multiply(words, other.words, r, new uint[2 * DeepWords.Words]) != 0) {
                throw new OverflowException("The product is not below 2^32.");
            }
            return new DeepNumber(r, negative != other.negative);
        }

        // ---------------------------------------------------------------- comparison

        public int CompareTo(DeepNumber other) {
            if (ReferenceEquals(other, null)) return 1;
            if (negative != other.negative) return negative ? -1 : 1;
            int c = DeepWords.Compare(words, other.words);
            return negative ? -c : c;
        }

        public bool Equals(DeepNumber other) {
            return !ReferenceEquals(other, null) && negative == other.negative && DeepWords.Compare(words, other.words) == 0;
        }

        public override bool Equals(object obj) {
            return Equals(obj as DeepNumber);
        }

        /// Compares the values (two numbers are equal when Equals says so; null is equal to null only).
        public static bool operator ==(DeepNumber a, DeepNumber b) {
            return ReferenceEquals(a, null) ? ReferenceEquals(b, null) : a.Equals(b);
        }

        public static bool operator !=(DeepNumber a, DeepNumber b) {
            return !(a == b);
        }

        public override int GetHashCode() {
            uint h = negative ? 0x9E3779B9u : 0u;
            for (int i = 0; i < DeepWords.Words; i++) h = unchecked(h * 31u + words[i]);
            return unchecked((int)h);
        }

        // ---------------------------------------------------------------- decimal text

        /// Reads a decimal number: "-0.75", "+.5", "3.", "1.5e-7", "-1.999999999999999999999999999999".
        /// The result is the nearest fixed-point number: the error is at most half a unit (2^-193), plus 2^-255
        /// from the conversion. False for a text that is not such a number, for a value that is 2^32 or more
        /// after rounding, and for an exponent of 1 000 000 or more (with either sign).
        public static bool TryParse(string text, out DeepNumber value) {
            value = null;
            if (text == null) return false;
            int n = text.Length, i = 0;
            bool neg = false;
            if (i < n && (text[i] == '+' || text[i] == '-')) {
                neg = text[i] == '-';
                i++;
            }
            int intStart = i;
            while (i < n && IsDigit(text[i])) i++;
            int intEnd = i, fracStart = i, fracEnd = i;
            if (i < n && text[i] == '.') {
                i++;
                fracStart = i;
                while (i < n && IsDigit(text[i])) i++;
                fracEnd = i;
            }
            if (intEnd == intStart && fracEnd == fracStart) return false;      // no digit
            int exponent = 0;
            if (i < n && (text[i] == 'e' || text[i] == 'E')) {
                i++;
                bool expNeg = false;
                if (i < n && (text[i] == '+' || text[i] == '-')) {
                    expNeg = text[i] == '-';
                    i++;
                }
                int expStart = i;
                while (i < n && IsDigit(text[i])) {
                    if (exponent >= 100000) return false;                      // a seventh digit
                    exponent = exponent * 10 + (text[i] - '0');
                    i++;
                }
                if (i == expStart) return false;
                if (expNeg) exponent = -exponent;
            }
            if (i != n) return false;

            // All digits in one row; 'point' is the number of digits before the decimal point.
            var digits = new StringBuilder(intEnd - intStart + fracEnd - fracStart);
            digits.Append(text, intStart, intEnd - intStart).Append(text, fracStart, fracEnd - fracStart);
            long point = (long)(intEnd - intStart) + exponent;

            int first = 0;
            while (first < digits.Length && digits[first] == '0') first++;
            if (first == digits.Length) {
                value = Zero;
                return true;
            }
            if (point - first > 10) return false;                              // 11 digits: above 2^32 for sure
            if (point < -MaxParsedDigits) {
                value = Zero;                                                  // below the last bit
                return true;
            }

            // Integer part: the digits before the point.
            ulong integer = 0;
            for (long k = first; k < point; k++) {
                integer = integer * 10 + (ulong)(k < digits.Length ? digits[(int)k] - '0' : 0);
            }
            if (integer > uint.MaxValue) return false;

            // Fraction: digit k (k >= point) has the weight 10^(point - k - 1). From the last digit to the first:
            // f = (digit + f) / 10, in words with GuardWords extra words below the fraction.
            var f = new uint[DeepWords.FractionWords + GuardWords];
            long last = Math.Min(digits.Length, point + MaxParsedDigits) - 1;
            for (long k = last; k >= Math.Max(point, 0L); k--) TenthOf(f, digits[(int)k] - '0');
            // A negative point puts zeros between the decimal point and the first digit.
            for (long k = point; k < 0; k++) TenthOf(f, 0);

            var r = new uint[DeepWords.Words];
            for (int w = 0; w < DeepWords.FractionWords; w++) r[w] = f[w + GuardWords];
            r[DeepWords.FractionWords] = (uint)integer;
            // Round to the nearest: the top guard bit.
            if ((f[GuardWords - 1] & 0x80000000u) != 0) {
                int w = 0;
                while (w < DeepWords.Words && ++r[w] == 0) w++;
                if (w == DeepWords.Words) return false;                        // rounded up to 2^32
            }
            value = new DeepNumber(r, neg);
            return true;
        }

        /// f = (digit + f) / 10, where f is a fraction (all words below the decimal point).
        static void TenthOf(uint[] f, int digit) {
            ulong remainder = (ulong)digit;
            for (int w = f.Length - 1; w >= 0; w--) {
                ulong t = (remainder << 32) | f[w];
                f[w] = (uint)(t / 10);
                remainder = t % 10;
            }
        }

        static bool IsDigit(char c) {
            return c >= '0' && c <= '9';
        }

        /// The number rounded to MaxFractionDigits fraction digits. The number has more binary digits than that
        /// (see MaxFractionDigits): the text is not an exact copy of the number.
        public override string ToString() {
            return ToString(MaxFractionDigits);
        }

        /// Decimal text without an exponent, rounded to at most fractionDigits fraction digits (half away from
        /// zero). Zeros at the end of the fraction are not written: "-0.75", "2", "0.000000000000000000000000000001".
        public string ToString(int fractionDigits) {
            fractionDigits = Math.Max(0, Math.Min(MaxFractionDigits, fractionDigits));
            var f = new uint[DeepWords.FractionWords];
            Array.Copy(words, f, DeepWords.FractionWords);
            ulong integer = words[DeepWords.FractionWords];

            var frac = new char[fractionDigits];
            for (int d = 0; d < fractionDigits; d++) {
                ulong carry = 0;
                for (int w = 0; w < f.Length; w++) {
                    ulong t = (ulong)f[w] * 10 + carry;
                    f[w] = (uint)t;
                    carry = t >> 32;
                }
                frac[d] = (char)('0' + (int)carry);
            }
            // The rest of the fraction is at least one half: round up.
            if (f.Length > 0 && (f[f.Length - 1] & 0x80000000u) != 0) {
                int d = fractionDigits - 1;
                while (d >= 0 && frac[d] == '9') frac[d--] = '0';
                if (d >= 0) frac[d]++;
                else integer++;
            }
            int length = fractionDigits;
            while (length > 0 && frac[length - 1] == '0') length--;

            var sb = new StringBuilder(length + 12);
            if (negative && (integer != 0 || length > 0)) sb.Append('-');
            sb.Append(integer.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (length > 0) sb.Append('.').Append(frac, 0, length);
            return sb.ToString();
        }
    }
}
