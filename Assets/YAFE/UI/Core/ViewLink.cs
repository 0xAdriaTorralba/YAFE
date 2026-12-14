using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace YAFE.UI {

    // State of one page that a shared link restores. Null fields were not in the link and keep their current value.
    public sealed class ViewLinkState {
        public const int PageCpu2D = 1, PageGpu2D = 2, PageGpu3D = 3;

        public int page;                  // PageCpu2D, PageGpu2D or PageGpu3D
        public bool juliaView;            // portrait layout shows the Julia view

        // 2D views: centre and half size of the visible window in the complex plane.
        public double? mx, my, mz;        // Mandelbrot view
        public double? jx, jy, jz;        // Julia view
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
    public static class ViewLink {
        public const int Version = 1;

        // Same limits as InterfaceController.SetViewWindow and CameraMovementController. mz / jz is the CPU half size
        // (the CPU page limits it to 2) or the width of the square GPU view (4.5, or more when the UI Toolkit shell
        // crops the square: CameraMovementController.MaxZoomNow). Each page limits the value again when it opens it.
        public const double MinHalfSize = 4e-13, MaxZoom = 16.0, MaxCentre = 2.0, MaxSeed = 4.0;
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
                Add(sb, "mx", s.mx); Add(sb, "my", s.my); Add(sb, "mz", s.mz);
                Add(sb, "cr", s.cr); Add(sb, "ci", s.ci);
                Add(sb, "jx", s.jx); Add(sb, "jy", s.jy); Add(sb, "jz", s.jz);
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
                s.mz = Num(map, "mz", MinHalfSize, MaxZoom);
                s.jx = Num(map, "jx", -MaxCentre, MaxCentre);
                s.jy = Num(map, "jy", -MaxCentre, MaxCentre);
                s.jz = Num(map, "jz", MinHalfSize, MaxZoom);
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
