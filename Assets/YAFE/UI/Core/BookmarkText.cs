using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using YAFE.Localization;

namespace YAFE.UI {

    // Names and descriptions of bookmarks, in the language in use.
    public static class BookmarkText {

        public const string PolynomialFamily = "Polynomial";

        // One line of text: no control characters, single spaces, at most BookmarkStore.MaxNameLength characters.
        public static string Sanitize(string name) {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length);
            bool space = false;
            foreach (char c in name) {
                // Line and paragraph separators count as white space.
                if (char.IsWhiteSpace(c) || char.IsControl(c)) {
                    space = sb.Length > 0;
                    continue;
                }
                if (space) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            if (sb.Length > BookmarkStore.MaxNameLength) {
                int cut = BookmarkStore.MaxNameLength;
                if (char.IsHighSurrogate(sb[cut - 1])) cut--; // do not keep half of a character
                sb.Length = cut;
                while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            }
            return sb.ToString();
        }

        // The log line of the pages is rich text: a name must not open or close a tag there.
        public static string ForLog(string name) {
            return string.IsNullOrEmpty(name) ? "" : name.Replace('<', '(').Replace('>', ')');
        }

        // Text for the UI font (Ubuntu): it has the Latin letters with their accents and the usual punctuation. Any other
        // character becomes '?'; the browser build has no other font to take it from.
        public static string ForDisplay(string text) {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = null;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                // One '?' for a character made of two code units.
                bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
                char d = DisplayChar(c);
                if (sb == null && (d != c || pair)) sb = new StringBuilder(text, 0, i, text.Length);
                if (sb != null) sb.Append(d);
                if (pair) i++;
            }
            return sb != null ? sb.ToString() : text;
        }

        public static char DisplayChar(char c) {
            if (c >= ' ' && c <= '~') return c;
            if (c == '\u00AD') return '-';                                      // soft hyphen
            if (c >= '\u00A0' && c <= '\u017F') return c;                       // Latin-1 and Latin Extended-A
            switch (c) {
                case '\u2013': case '\u2014': case '\u2018': case '\u2019': case '\u201A': case '\u201C': case '\u201D':
                case '\u201E': case '\u2026': case '\u2212': return c;          // dashes, quotes, ellipsis, minus
                case '\u2010': case '\u2011': case '\u2012': return '-';
                default: return '?';
            }
        }

        // Name for a view the user did not name, for example "Mandelbrot -0.7453 + 0.1127i",
        // "Julia c = -0.1226 + 0.7449i" or "Mandelbulb view".
        public static string DefaultName(ViewLinkState s) {
            if (s == null) return Loc.T("Bookmark");
            if (!s.Is2D) return Sanitize(string.IsNullOrEmpty(s.type3D) ? Loc.T("3D fractal view") : Loc.T("{0} view", Loc.T(s.type3D)));
            string family = string.IsNullOrEmpty(s.family) || s.family == PolynomialFamily ? null : s.family;
            string name;
            if (s.juliaView) {
                name = family != null ? Loc.T("{0} Julia", Loc.T(family)) : "Julia";
                if (s.cr.HasValue && s.ci.HasValue) name += " c = " + Complex(s.cr.Value, s.ci.Value, 4);
                else if (family == null) name = Loc.T("Julia set");
            } else {
                name = family != null ? Loc.T(family) : "Mandelbrot";
                name = s.mx.HasValue && s.my.HasValue ? name + " " + Complex(s.mx.Value, s.my.Value, Decimals(s.mz)) : Loc.T("{0} view", name);
            }
            return Sanitize(name);
        }

        // Second line of a list row, for example "CPU 2D, Mandelbrot view, zoom 61x" or "GPU 3D, Mandelbulb".
        public static string Subtitle(ViewLinkState s) {
            if (s == null) return "";
            if (!s.Is2D) return PageName(s.page) + (string.IsNullOrEmpty(s.type3D) ? "" : ", " + Loc.T(s.type3D));
            var sb = new StringBuilder(PageName(s.page));
            if (!string.IsNullOrEmpty(s.family) && s.family != PolynomialFamily) sb.Append(", ").Append(Loc.T(s.family));
            sb.Append(", ").Append(Loc.T("{0} view|subtitle", s.juliaView ? "Julia" : "Mandelbrot"));
            double? zoom = s.juliaView ? s.jz : s.mz;
            if (zoom.HasValue) sb.Append(", ").Append(Loc.T("zoom")).Append(' ').Append(Magnification(zoom.Value));
            return sb.ToString();
        }

        public static string PageName(int page) {
            switch (page) {
                case ViewLinkState.PageCpu2D: return "CPU 2D";
                case ViewLinkState.PageGpu2D: return "GPU 2D";
                case ViewLinkState.PageGpu3D: return "GPU 3D";
                default: return "";
            }
        }

        // Magnification against the start view of the 2D pages (zoom value 2): "1x", "2.5x", "61x", "1.3e+07x".
        public static string Magnification(double zoom) {
            if (!(zoom > 0.0) || double.IsInfinity(zoom)) return "1x";
            double m = 2.0 / zoom;
            string text;
            if (m < 9.95) text = Math.Round(m, 1).ToString("0.#", CultureInfo.InvariantCulture);
            else if (m < 999999.5) text = Math.Round(m).ToString("0", CultureInfo.InvariantCulture);
            else text = m.ToString("0.#e+0", CultureInfo.InvariantCulture);
            return text + "x";
        }

        // 'name' when no bookmark has it, else "name (2)", "name (3)" ...
        public static string UniqueName(string name, IEnumerable<string> existing) {
            name = Sanitize(name);
            var taken = new HashSet<string>(StringComparer.Ordinal);
            if (existing != null) {
                foreach (var e in existing) {
                    if (e != null) taken.Add(e);
                }
            }
            if (!taken.Contains(name)) return name;
            for (int n = 2; n < 10000; n++) {
                string suffix = " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                string head = name;
                int room = BookmarkStore.MaxNameLength - suffix.Length;
                if (head.Length > room) head = head.Substring(0, room).TrimEnd();
                string candidate = head + suffix;
                if (!taken.Contains(candidate)) return candidate;
            }
            return name;
        }

        // ---- numbers ----

        // Decimals that show a position at this zoom value: 2 for the whole set, more for a deeper view.
        static int Decimals(double? zoom) {
            if (!zoom.HasValue || !(zoom.Value > 0.0)) return 4;
            int d = (int)Math.Ceiling(-Math.Log10(zoom.Value)) + 2;
            return Math.Max(2, Math.Min(12, d));
        }

        static string Complex(double re, double im, int decimals) {
            return Number(re, decimals) + (im < 0.0 && Number(im, decimals) != "0" ? " - " : " + ")
                   + Number(Math.Abs(im), decimals) + "i";
        }

        static string Number(double v, int decimals) {
            double r = Math.Round(v, decimals);
            if (r == 0.0) return "0"; // also for a rounded negative value: never "-0"
            return r.ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);
        }
    }
}
