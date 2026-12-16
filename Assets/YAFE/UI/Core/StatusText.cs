using System.Globalization;
using System.Text;

namespace YAFE.UI {

    // Text of the status readout at the right end of the status bar of the 2D pages.
    public static class StatusText {

        public const string Separator = "  ·  ";

        // "300 iterations  ·  Web Workers ×10  ·  Rendering 64 %" (CPU) or "600 iterations  ·  GPU  ·  11 fps" (GPU).
        // progress < 0 leaves the progress out; fps <= 0 leaves the frame rate out.
        public static string Readout(int iterations, string backend, int progress, float fps) {
            var sb = new StringBuilder();
            if (iterations > 0) sb.Append(iterations.ToString(CultureInfo.InvariantCulture)).Append(" iterations");
            Append(sb, backend);
            if (progress >= 0) Append(sb, progress >= 100 ? "Ready" : "Rendering " + progress.ToString(CultureInfo.InvariantCulture) + " %");
            if (fps > 0f) Append(sb, fps.ToString(fps >= 10f ? "0" : "0.0", CultureInfo.InvariantCulture) + " fps");
            return sb.ToString();
        }

        // Backend of the CPU page: "Web Workers ×10", "Main thread" or "Multi-thread".
        public static string CpuBackend(bool parallel, int webWorkers) {
            if (!parallel) return "Main thread";
            return webWorkers > 0 ? "Web Workers ×" + webWorkers.ToString(CultureInfo.InvariantCulture) : "Multi-thread";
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
            else if (m < 99999.5) text = m.ToString("#,0", CultureInfo.InvariantCulture);
            else text = m.ToString("0.0e0", CultureInfo.InvariantCulture);
            return "×" + text;
        }

        // Orbit samples of a Buddhabrot image: "850 samples", "12.3 k samples", "45.8 M samples", "1.2 G samples".
        // "" for zero or less.
        public static string Samples(long n) {
            if (n <= 0) return "";
            if (n < 1000) return n.ToString(CultureInfo.InvariantCulture) + " samples";
            double v = n;
            string unit;
            if (n < 999_500L) { v /= 1e3; unit = "k"; }
            else if (n < 999_500_000L) { v /= 1e6; unit = "M"; }
            else { v /= 1e9; unit = "G"; }
            return v.ToString(v < 99.95 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + unit + " samples";
        }

        // Joins the parts with Separator. While the text is wider than max (measured with measure), drops the part
        // with the largest priority number (the least important; on a tie the later part). Empty parts are skipped.
        // Without measure or with max <= 0 every part stays.
        public static string Fit(string[] parts, int[] priority, System.Func<string, float> measure, float max) {
            if (parts == null) return "";
            var keep = new bool[parts.Length];
            for (int i = 0; i < parts.Length; i++) keep[i] = !string.IsNullOrEmpty(parts[i]);
            string text = Join(parts, keep);
            if (measure == null || max <= 0f) return text;
            while (text.Length > 0 && measure(text) > max) {
                int drop = -1;
                for (int i = 0; i < parts.Length; i++) {
                    if (!keep[i]) continue;
                    int p = priority != null && i < priority.Length ? priority[i] : i;
                    int q = drop >= 0 ? (priority != null && drop < priority.Length ? priority[drop] : drop) : int.MinValue;
                    if (drop < 0 || p >= q) drop = i;
                }
                if (drop < 0) break;
                keep[drop] = false;
                text = Join(parts, keep);
            }
            return text;
        }

        // The status bar's wording of the drawing lines that FractalCPU writes to the log (the log keeps its text):
        //   "Julia drawing corroutine finished successfully in 2.68s! (Web Workers x10)" -> "Julia drawn in 2.68 s (Web Workers x10)"
        //   "Julia drawing corroutine started." -> "Drawing Julia"; "... stopped." -> "Julia drawing stopped"
        // Other lines are unchanged; null gives "".
        public static string Message(string log) {
            if (string.IsNullOrEmpty(log)) return "";
            const string Key = " drawing corroutine ", Done = "finished successfully in ";
            int i = log.IndexOf(Key, System.StringComparison.Ordinal);
            if (i <= 0) return log;
            string name = log.Substring(0, i), rest = log.Substring(i + Key.Length);
            if (rest == "started.") return "Drawing " + name;
            if (rest == "stopped.") return name + " drawing stopped";
            if (!rest.StartsWith(Done, System.StringComparison.Ordinal)) return log;
            rest = rest.Substring(Done.Length);
            int s = rest.IndexOf("s!", System.StringComparison.Ordinal);
            if (s <= 0) return log;
            string details = rest.Substring(s + 2).Trim();
            return name + " drawn in " + rest.Substring(0, s) + " s" + (details.Length > 0 ? " " + details : "");
        }

        static string Join(string[] parts, bool[] keep) {
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++) if (keep[i]) Append(sb, parts[i]);
            return sb.ToString();
        }

        static void Append(StringBuilder sb, string part) {
            if (string.IsNullOrEmpty(part)) return;
            if (sb.Length > 0) sb.Append(Separator);
            sb.Append(part);
        }
    }
}
