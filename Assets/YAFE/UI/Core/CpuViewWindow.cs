using System;
using System.Globalization;

namespace YAFE.UI {

    /// <summary>
    /// The limits and the precision of the window of a CPU view (its centre and its half size in the complex plane).
    /// </summary>
    public static class CpuViewWindow {

        public const double MinHalfSize = 4e-13, MaxHalfSize = 2.0, MaxCentre = 2.0;

        public static double ClampHalfSize(double v) { return Clamp(v, MinHalfSize, MaxHalfSize); }

        public static double ClampCentre(double v) { return Clamp(v, -MaxCentre, MaxCentre); }

        static double Clamp(double v, double min, double max) { return Math.Max(min, Math.Min(max, v)); }

        /// <summary>
        /// The value with 14 decimals. Every render of a CPU view uses window values with this precision, so an image
        /// is the same, pixel by pixel, as the image of an old link or bookmark. The round trip through the decimal
        /// text is part of that: Math.Round gives another last bit for some values.
        /// </summary>
        public static double Round(double v) {
            return double.Parse(v.ToString("F14", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
    }
}
