namespace YAFE.Numerics {

    /// Word arithmetic of the fixed-point numbers of the deep zoom (DeepNumber, and the reference orbit).
    /// A magnitude is Words words of 32 bits, least significant word first. The last word is the integer part;
    /// the other words are the fraction. No function here allocates memory.
    static class DeepWords {

        public const int Words = 7;
        public const int FractionWords = Words - 1;
        public const int FractionBits = 32 * FractionWords;

        public static bool IsZero(uint[] a) {
            for (int i = 0; i < Words; i++) {
                if (a[i] != 0) return false;
            }
            return true;
        }

        /// -1, 0 or 1 for a < b, a = b, a > b.
        public static int Compare(uint[] a, uint[] b) {
            for (int i = Words - 1; i >= 0; i--) {
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            }
            return 0;
        }

        /// r = a + b. r can be a or b. Returns the carry out of the integer word (0 when the sum fits).
        public static uint Add(uint[] a, uint[] b, uint[] r) {
            ulong carry = 0;
            for (int i = 0; i < Words; i++) {
                carry += (ulong)a[i] + b[i];
                r[i] = (uint)carry;
                carry >>= 32;
            }
            return (uint)carry;
        }

        /// r = a - b, for a >= b. r can be a or b.
        public static void Subtract(uint[] a, uint[] b, uint[] r) {
            long borrow = 0;
            for (int i = 0; i < Words; i++) {
                long d = (long)a[i] - b[i] + borrow;
                r[i] = unchecked((uint)d);
                borrow = d < 0 ? -1 : 0;
            }
        }

        /// r = a + b for numbers with a sign (true = negative). r can be a or b. Returns the sign of r.
        /// overflow: |a + b| is 2^32 or more; r is then the sum without its top bit.
        public static bool AddSigned(uint[] a, bool aNegative, uint[] b, bool bNegative, uint[] r, out bool overflow) {
            overflow = false;
            if (aNegative == bNegative) {
                overflow = Add(a, b, r) != 0;
                return aNegative && !IsZero(r);
            }
            int c = Compare(a, b);
            if (c == 0) {
                for (int i = 0; i < Words; i++) r[i] = 0;
                return false;
            }
            if (c > 0) {
                Subtract(a, b, r);
                return aNegative;
            }
            Subtract(b, a, r);
            return bNegative;
        }

        /// r = a * b. The part of the product below the last fraction bit is cut off. r can be a or b.
        /// wide: work space of 2 * Words words. Returns the part of the product at 2^32 and above, in units of
        /// 2^32: it is 0 when the product fits. When it is not 0, r is the product without that part.
        public static uint Multiply(uint[] a, uint[] b, uint[] r, uint[] wide) {
            for (int i = 0; i < 2 * Words; i++) wide[i] = 0;
            for (int i = 0; i < Words; i++) {
                ulong ai = a[i];
                if (ai == 0) continue;
                ulong carry = 0;
                for (int j = 0; j < Words; j++) {
                    // At most (2^32 - 1)^2 + 2 (2^32 - 1) = 2^64 - 1: no overflow.
                    ulong t = ai * b[j] + wide[i + j] + carry;
                    wide[i + j] = (uint)t;
                    carry = t >> 32;
                }
                wide[i + Words] = (uint)carry;
            }
            for (int i = 0; i < Words; i++) r[i] = wide[i + FractionWords];
            return wide[2 * Words - 1];
        }

        /// The value as a double (the nearest one, within one unit of its last bit).
        public static double ToDouble(uint[] a, bool negative) {
            int top = Words - 1;
            while (top >= 0 && a[top] == 0) top--;
            if (top < 0) return 0.0;
            // The top three words hold at least 65 significant bits: more than a double keeps.
            double v = 0.0;
            for (int i = top; i >= 0 && i > top - 3; i--) {
                v += a[i] * WordValue[i];
            }
            return negative ? -v : v;
        }

        /// WordValue[i] = 2^(32 (i - FractionWords)): the value of one unit of word i.
        static readonly double[] WordValue = MakeWordValues();

        static double[] MakeWordValues() {
            // Divisions by 2^32 are exact on every platform (a library power function does not have to be).
            var values = new double[Words];
            values[FractionWords] = 1.0;
            for (int i = FractionWords - 1; i >= 0; i--) values[i] = values[i + 1] / 4294967296.0;
            return values;
        }

        /// Writes |v| to r. The bits of v below the last fraction bit are cut off. False when |v| >= 2^32 or v is
        /// not a number (r is then 0).
        public static bool FromDouble(double v, uint[] r) {
            for (int i = 0; i < Words; i++) r[i] = 0;
            if (double.IsNaN(v) || double.IsInfinity(v)) return false;
            long bits = System.BitConverter.DoubleToInt64Bits(v);
            int exponent = (int)((bits >> 52) & 0x7FF);
            ulong mantissa = (ulong)bits & 0xFFFFFFFFFFFFFUL;
            if (exponent == 0) {
                if (mantissa == 0) return true;
                exponent = 1;                       // subnormal: far below the last fraction bit, but keep it exact
            } else {
                mantissa |= 1UL << 52;
            }
            // |v| = mantissa * 2^(exponent - 1075). Bit 0 of the magnitude is 2^-FractionBits.
            int shift = exponent - 1075 + FractionBits;
            if (shift > 32 * Words - 53) return false;      // the top bit would be at or above 2^32
            if (shift <= -64) return true;
            if (shift < 0) {
                mantissa >>= -shift;
                shift = 0;
            }
            int word = shift / 32, bit = shift % 32;
            ulong low = mantissa << bit;
            ulong high = bit == 0 ? 0 : mantissa >> (64 - bit);
            if (word < Words) r[word] = (uint)low;
            if (word + 1 < Words) r[word + 1] = (uint)(low >> 32);
            if (word + 2 < Words) r[word + 2] = (uint)high;
            return true;
        }
    }
}
