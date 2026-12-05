namespace YAFE.GPU {

    /// Splits doubles into float pairs (hi, lo) for the double-single shader arithmetic
    /// (Assets/YAFE/Shaders/Include/YAFEDoubleSingle.cginc). value ~= hi + lo.
    public static class DoubleSingle {

        public static void Split(double value, out float hi, out float lo) {
            hi = (float)value;
            lo = (float)(value - hi);
        }

        public static double Join(float hi, float lo) {
            return (double)hi + (double)lo;
        }

        /// Pair (x.hi, x.lo, y.hi, y.lo), the layout of the _CenterDS uniform.
        public static UnityEngine.Vector4 SplitPair(double x, double y) {
            float xh, xl, yh, yl;
            Split(x, out xh, out xl);
            Split(y, out yh, out yl);
            return new UnityEngine.Vector4(xh, xl, yh, yl);
        }
    }
}
