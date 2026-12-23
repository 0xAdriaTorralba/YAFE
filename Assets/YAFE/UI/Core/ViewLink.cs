using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using YAFE.Numerics;

namespace YAFE.UI {

    // State of one page that a shared link restores. Null fields were not in the link and keep their current value.
    public sealed class ViewLinkState {
        public const int PageCpu2D = 1, PageGpu2D = 2, PageGpu3D = 3;

        public int page;                  // PageCpu2D, PageGpu2D or PageGpu3D
        public bool juliaView;            // portrait layout shows the Julia view

        // 2D views: centre and half size of the visible window in the complex plane.
        public double? mx, my, mz;        // Mandelbrot view

        // GPU 2D page, deep zoom: the centre of the Mandelbrot view with all its digits (a double holds 17, and a
        // view that is 1e-30 wide needs 37). Null when the link has no more digits than a double: then mx and my
        // are the centre, as before. When they are set, mx and my hold the same numbers rounded to a double.
        public DeepNumber mxDeep, myDeep;
        public double? jx, jy, jz;        // Julia view
        // The same for the centre of the Julia view (jx, jy).
        public DeepNumber jxDeep, jyDeep;
        public double? cr, ci;            // Julia constant c

        // Options (2D and 3D). The names are the option texts of the page dropdowns.
        public string algorithm, colormap, family, type3D;
        public int? iterations, threshold, degree;

        // 2D views, custom palette only: the colour stops of the palette that "colormap" names (PaletteCodec link
        // code), so the link shows the same colours on a device that does not have the palette. Null for the
        // built-in colormaps.
        public string palette;

        // 3D camera.
        public float[] position;          // x, y, z
        public float[] rotation;          // quaternion x, y, z, w

        public bool Is2D { get { return page == PageCpu2D || page == PageGpu2D; } }
    }

    // URL-hash format of a shared view, for example
    //   #v=1&t=cpu2d&mx=-0.5&my=0&mz=2&cr=-0.8&ci=0.156&it=200&cm=Colormap%201%20(Sin)
    // A custom palette adds its colour stops: &cm=Sunset&pal=1AAAA... ("pal" is not written for the built-in maps).
    // Numbers use the invariant culture and the round-trip format, so a link opens the same view on every locale.
    // Decoding clamps every value to the ranges the pages accept and ignores unknown keys.
    // A deep view of the GPU page (docs/deep-zoom/DESIGN.md, section 8) writes mx and my as decimal numbers with
    // more digits than a double holds, for example mx=-0.7766105925997018565640395025529947493&mz=1e-30.
    // A deep Julia view writes jx and jy in the same way (section 15).
    // The keys and the version are the same: a link with 17 digits or fewer decodes as before.
    public static class ViewLink {
        public const int Version = 1;

        // Same limits as InterfaceController.SetViewWindow and CameraMovementController. mz / jz is the CPU half size
        // (the CPU page limits it to 2) or the width of the square GPU view (4.5, or more when the UI Toolkit shell
        // crops the square: CameraMovementController.MaxZoomNow). Each page limits the value again when it opens it.
        public const double MinHalfSize = 4e-13, MaxZoom = 16.0, MaxCentre = 2.0, MaxSeed = 4.0;
        // The smallest width of a view of the GPU page, mz and jz (YAFE.GPU.FractalShaderSetup.MinPerturbationSize).
        // The page limits the value again: a fractal without the perturbation path stops at 1e-13.
        public const double MinGpuZoom = 1e-32;
        // A number text with more significant digits than this is read with all its digits (GPU page: mx, my, jx, jy).
        public const int DoubleDigits = 17;
        public const int MinIterations = 10, MaxIterations = 10000, MinThreshold = 2, MaxThreshold = 100,
                         MinDegree = 1, MaxDegree = 16;
        public const float MaxCameraDistance = 100f;
        public const int MaxTextLength = 64;

        static readonly string[] PageCodes = { null, "cpu2d", "gpu2d", "gpu3d" };

        public static string PageCode(int page) {
            return page >= 1 && page < PageCodes.Length ? PageCodes[page] : null;
        }

        public static string Encode(ViewLinkState s) {
            if (s == null || PageCode(s.page) == null) return "";
            var sb = new StringBuilder();
            Add(sb, "v", Version.ToString(CultureInfo.InvariantCulture));
            Add(sb, "t", PageCode(s.page));
            if (s.Is2D) {
                Add(sb, "w", s.juliaView ? "j" : "m");
                AddCentre(sb, "mx", s.mxDeep, s.mx, s.mz); AddCentre(sb, "my", s.myDeep, s.my, s.mz); Add(sb, "mz", s.mz);
                Add(sb, "cr", s.cr); Add(sb, "ci", s.ci);
                AddCentre(sb, "jx", s.jxDeep, s.jx, s.jz); AddCentre(sb, "jy", s.jyDeep, s.jy, s.jz); Add(sb, "jz", s.jz);
                Add(sb, "fam", s.family);
                Add(sb, "alg", s.algorithm);
                Add(sb, "cm", s.colormap);
                if (PaletteCodec.IsLinkCode(s.palette)) Add(sb, "pal", s.palette);
                Add(sb, "th", s.threshold);
            } else {
                Add(sb, "type", s.type3D);
                if (s.position != null && s.position.Length == 3) Add(sb, "pos", Join(s.position));
                if (s.rotation != null && s.rotation.Length == 4) Add(sb, "rot", Join(s.rotation));
            }
            Add(sb, "it", s.iterations);
            Add(sb, "deg", s.degree);
            return sb.ToString();
        }

        // Accepts the hash with or without the leading '#'. Returns false for an empty hash, another version,
        // an unknown page or a link without a single usable value.
        public static bool TryDecode(string hash, out ViewLinkState state) {
            state = null;
            if (string.IsNullOrEmpty(hash)) return false;
            if (hash[0] == '#') hash = hash.Substring(1);
            var map = Parse(hash);
            if (!map.TryGetValue("v", out var v) || v != Version.ToString(CultureInfo.InvariantCulture)) return false;
            if (!map.TryGetValue("t", out var t)) return false;
            int page = Array.IndexOf(PageCodes, t);
            if (page < 1) return false;

            var s = new ViewLinkState { page = page };
            if (s.Is2D) {
                s.juliaView = map.TryGetValue("w", out var w) && w == "j";
                s.mx = Num(map, "mx", -MaxCentre, MaxCentre);
                s.my = Num(map, "my", -MaxCentre, MaxCentre);
                s.mz = Num(map, "mz", page == ViewLinkState.PageGpu2D ? MinGpuZoom : MinHalfSize, MaxZoom);
                if (page == ViewLinkState.PageGpu2D) {
                    if (s.mx.HasValue) s.mxDeep = Deep(map, "mx", MaxCentre);
                    if (s.my.HasValue) s.myDeep = Deep(map, "my", MaxCentre);
                }
                s.jx = Num(map, "jx", -MaxCentre, MaxCentre);
                s.jy = Num(map, "jy", -MaxCentre, MaxCentre);
                s.jz = Num(map, "jz", page == ViewLinkState.PageGpu2D ? MinGpuZoom : MinHalfSize, MaxZoom);
                if (page == ViewLinkState.PageGpu2D) {
                    if (s.jx.HasValue) s.jxDeep = Deep(map, "jx", MaxCentre);
                    if (s.jy.HasValue) s.jyDeep = Deep(map, "jy", MaxCentre);
                }
                s.cr = Num(map, "cr", -MaxSeed, MaxSeed);
                s.ci = Num(map, "ci", -MaxSeed, MaxSeed);
                s.family = Text(map, "fam");
                s.algorithm = Text(map, "alg");
                s.colormap = Text(map, "cm");
                s.palette = PaletteCode(map, "pal");
                s.threshold = Int(map, "th", MinThreshold, MaxThreshold);
            } else {
                s.type3D = Text(map, "type");
                s.position = Floats(map, "pos", 3, -MaxCameraDistance, MaxCameraDistance);
                s.rotation = Quaternion(map, "rot");
            }
            s.iterations = Int(map, "it", MinIterations, MaxIterations);
            s.degree = Int(map, "deg", MinDegree, MaxDegree);
            state = s;
            return true;
        }

        // ---- encoding helpers ----

        static void Add(StringBuilder sb, string key, string value) {
            if (string.IsNullOrEmpty(value)) return;
            if (sb.Length > 0) sb.Append('&');
            sb.Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }

        static void Add(StringBuilder sb, string key, double? value) {
            if (value.HasValue && IsFinite(value.Value)) Add(sb, key, value.Value.ToString("R", CultureInfo.InvariantCulture));
        }

        static void Add(StringBuilder sb, string key, int? value) {
            if (value.HasValue) Add(sb, key, value.Value.ToString(CultureInfo.InvariantCulture));
        }

        // A part of the centre of a view: the deep number when there is one, else the double.
        static void AddCentre(StringBuilder sb, string key, DeepNumber deep, double? value, double? size) {
            if (ReferenceEquals(deep, null)) Add(sb, key, value);
            else Add(sb, key, CentreText(deep, size));
        }

        /// The text of a part of a deep centre: CentreDigits fraction digits, and more for a small value (the zeros
        /// at the start are not digits of the number), until the text has more digits than a double holds. The
        /// decoder then reads the text as a number with many digits, and the text of the link does not change
        /// when it is read and written again. A value below 1e-39 cannot get that many digits; the decoder reads
        /// it as a double, which holds it to 1e-55.
        public static string CentreText(DeepNumber value, double? size) {
            const int most = DeepNumber.MaxFractionDigits;
            int least = CentreDigits(size);
            if (value.Sign == 0 || least >= most) return DeepText(value, least);
            // The zeros at the start of the fraction, from the text with all the digits (below 0 for a number of
            // 1 or more: then the digits of the size are sufficient). The digits do not come from the short
            // text: a short text that rounds up to a power of ten would give another number of digits to the
            // number that the decoder reads, and the text of the link would change.
            int all = SignificantDigits(DeepText(value, most));
            if (all == 0) return DeepText(value, least);
            int zeros = most - all;
            string text = null;
            for (int pass = 0; pass < 2; pass++) {
                int digits = Math.Min(most, Math.Max(least, zeros + DoubleDigits + 1));
                text = DeepText(value, digits);
                // A value that rounds up to the next power of ten (0.000999... to 0.001) has one zero fewer: the
                // digits follow the text that is written, so the text of the rounded value is the same text.
                int now = digits - SignificantDigits(text);
                if (now >= zeros) break;
                zeros = now;
            }
            return text;
        }

        /// Fraction digits of a deep centre for a view of this size: the rounding moves the view by 1e-7 of its
        /// size or less. Not fewer than 18. CentreText adds digits for a small value.
        public static int CentreDigits(double? size) {
            double z = size.HasValue && size.Value > 0.0 && IsFinite(size.Value) ? size.Value : 1.0;
            int digits = (int)Math.Ceiling(-Math.Log10(z)) + 7;
            return Math.Max(DoubleDigits + 1, Math.Min(DeepNumber.MaxFractionDigits, digits));
        }

        /// Decimal text with exactly this number of fraction digits: the zeros at the end are written, so the
        /// number of digits says that the text is a deep number ("-0.750000000000000000" is not the double -0.75
        /// for the decoder, but the same number with all its digits).
        public static string DeepText(DeepNumber value, int fractionDigits) {
            string text = value.ToString(fractionDigits);
            int point = text.IndexOf('.');
            int have = point < 0 ? 0 : text.Length - point - 1;
            if (have >= fractionDigits) return text;
            return text + (point < 0 ? "." : "") + new string('0', fractionDigits - have);
        }

        static string Join(float[] values) {
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++) parts[i] = values[i].ToString("R", CultureInfo.InvariantCulture);
            return string.Join(",", parts);
        }

        // ---- decoding helpers ----

        static Dictionary<string, string> Parse(string query) {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in query.Split('&')) {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string key = eq < 0 ? pair : pair.Substring(0, eq);
                string value = eq < 0 ? "" : pair.Substring(eq + 1);
                try { value = Uri.UnescapeDataString(value.Replace('+', ' ')); } catch (UriFormatException) { continue; }
                if (!map.ContainsKey(key)) map[key] = value;
            }
            return map;
        }

        static bool IsFinite(double d) { return !double.IsNaN(d) && !double.IsInfinity(d); }

        static double? Num(Dictionary<string, string> map, string key, double min, double max) {
            if (!map.TryGetValue(key, out var s)) return null;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !IsFinite(d)) return null;
            return Math.Max(min, Math.Min(max, d));
        }

        // A number with more digits than a double holds, inside [-max, max]. Null for every other text: then the
        // double of Num is the value, as it was before deep numbers.
        static DeepNumber Deep(Dictionary<string, string> map, string key, double max) {
            if (!map.TryGetValue(key, out var s)) return null;
            s = s.Trim();
            if (SignificantDigits(s) <= DoubleDigits) return null;
            if (!DeepNumber.TryParse(s, out DeepNumber value)) return null;
            DeepNumber limit = DeepNumber.FromDouble(max);
            return value.CompareTo(limit) <= 0 && value.CompareTo(limit.Negate()) >= 0 ? value : null;
        }

        /// The digits of a number text without the zeros at its start ("0.00120" has 3) and without the exponent.
        public static int SignificantDigits(string text) {
            int count = 0;
            if (text == null) return 0;
            foreach (char c in text) {
                if (c == 'e' || c == 'E') break;
                if (c < '0' || c > '9') continue;
                if (count == 0 && c == '0') continue;
                count++;
            }
            return count;
        }

        static int? Int(Dictionary<string, string> map, string key, int min, int max) {
            var d = Num(map, key, min, max);
            if (!d.HasValue) return null;
            return (int)Math.Round(d.Value);
        }

        static string Text(Dictionary<string, string> map, string key) {
            if (!map.TryGetValue(key, out var s)) return null;
            s = s.Trim();
            if (s.Length == 0) return null;
            return s.Length > MaxTextLength ? s.Substring(0, MaxTextLength) : s;
        }

        // The stops of a custom palette; a value that does not have the form of a palette code is dropped.
        static string PaletteCode(Dictionary<string, string> map, string key) {
            if (!map.TryGetValue(key, out var s)) return null;
            s = s.Trim();
            return PaletteCodec.IsLinkCode(s) ? s : null;
        }

        static float[] Floats(Dictionary<string, string> map, string key, int count, float min, float max) {
            if (!map.TryGetValue(key, out var s)) return null;
            var parts = s.Split(',');
            if (parts.Length != count) return null;
            var values = new float[count];
            for (int i = 0; i < count; i++) {
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
                    || float.IsNaN(f) || float.IsInfinity(f)) return null;
                values[i] = Math.Max(min, Math.Min(max, f));
            }
            return values;
        }

        // A unit quaternion; a zero or invalid quaternion is dropped.
        static float[] Quaternion(Dictionary<string, string> map, string key) {
            var q = Floats(map, key, 4, -2f, 2f);
            if (q == null) return null;
            double n = Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            if (n < 1e-6) return null;
            for (int i = 0; i < 4; i++) q[i] = (float)(q[i] / n);
            return q;
        }
    }
}
