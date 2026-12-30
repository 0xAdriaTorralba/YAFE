using System.Globalization;
using YAFE.Localization;

namespace YAFE.UI {

    // Parts of the read-out of the 2D pages, in the language in use.
    public static class StatusText {

        // Backend of the CPU page: "Web Workers ×10", "Main thread" or "Multi-thread".
        public static string CpuBackend(bool parallel, int webWorkers) {
            if (!parallel) return Loc.T("Main thread");
            return webWorkers > 0 ? "Web Workers ×" + webWorkers.ToString(CultureInfo.InvariantCulture) : Loc.T("Multi-thread");
        }

        // Half width of a 2D view at the start (the value of its Zoom field before any zoom).
        public const double StartHalfWidth = 2.0;

        // Magnification of a 2D view from its Zoom field (the half width of the view): "×1", "×2.5", "×12,000",
        // "×1.2e7". "" when the field is not a positive number.
        public static string Zoom(string halfWidth) {
            if (string.IsNullOrEmpty(halfWidth)) return "";
            string s = halfWidth.Trim().Replace("\u200B", "");
            double w;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out w) &&
                !double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out w)) return "";
            if (!(w > 0.0) || double.IsInfinity(w)) return "";
            double m = StartHalfWidth / w;
            string text;
            if (m < 9.995) text = m.ToString("0.##", CultureInfo.InvariantCulture);
            else if (m < 99999.5) text = m.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", Loc.ThousandsSeparator);
            else text = m.ToString("0.0e0", CultureInfo.InvariantCulture);
            return "×" + text;
        }

        // Orbit samples of a Buddhabrot image: "850 samples", "12.3 k samples", "45.8 M samples", "1.2 G samples".
        // "" for zero or less.
        public static string Samples(long n) {
            if (n <= 0) return "";
            if (n < 1000) return Loc.T("{0} samples", n);
            double v = n;
            string unit;
            if (n < 999_500L) { v /= 1e3; unit = "k"; }
            else if (n < 999_500_000L) { v /= 1e6; unit = "M"; }
            else { v /= 1e9; unit = "G"; }
            return Loc.T("{0} samples", v.ToString(v < 99.95 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + unit);
        }
    }
}
