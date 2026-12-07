using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace YAFE.UI {

    /// One colour stop of a palette gradient.
    public struct PaletteStop {
        /// Position in the cycle, in millionths: 0 .. PaletteGradient.Scale.
        public int position;
        public byte r, g, b;

        public PaletteStop(int position, byte r, byte g, byte b) {
            this.position = position;
            this.r = r;
            this.g = g;
            this.b = b;
        }

        public PaletteStop(int position, Color32 c) : this(position, c.r, c.g, c.b) { }

        public Color32 Color { get { return new Color32(r, g, b, 255); } }

        public bool SameAs(PaletteStop o) {
            return position == o.position && r == o.r && g == o.g && b == o.b;
        }
    }

    /// <summary>
    /// A custom colour palette: a name and colour stops on one cycle. The colour between two stops is a linear
    /// interpolation in sRGB. After the last stop the gradient continues to the first stop (the palette repeats along
    /// the iteration count), so a stop at 0 and a stop at 1 with different colours make a hard edge.
    ///
    /// The renderers do not read the stops. They read the table of <see cref="BuildLut"/>: LutSize colours, entry k is
    /// the colour at the phase (k + 0.5) / LutSize. The CPU kernel, the Web Worker kernel and the GPU palette texture
    /// interpolate that table the same way. All arithmetic here is integer arithmetic, so the table of a palette is
    /// the same on every platform.
    /// </summary>
    public sealed class PaletteGradient {

        /// Position units for one cycle (positions are millionths).
        public const int Scale = 1000000;
        public const int LutSize = 256;
        public const int MinStops = 2;
        public const int MaxStops = 256;
        public const int MaxNameLength = 32;

        public string name = "";
        private readonly List<PaletteStop> stops = new List<PaletteStop>();

        public PaletteGradient() { }

        public PaletteGradient(string name) { this.name = name ?? ""; }

        public int Count { get { return stops.Count; } }

        public PaletteStop this[int index] { get { return stops[index]; } }

        public IList<PaletteStop> Stops { get { return stops.AsReadOnly(); } }

        public PaletteGradient Clone() {
            var g = new PaletteGradient(name);
            g.stops.AddRange(stops);
            return g;
        }

        /// True when the names and the stops are equal.
        public bool SameAs(PaletteGradient other) {
            if (other == null || !string.Equals(name, other.name, StringComparison.Ordinal)) return false;
            return SameStopsAs(other);
        }

        public bool SameStopsAs(PaletteGradient other) {
            if (other == null || other.stops.Count != stops.Count) return false;
            for (int i = 0; i < stops.Count; i++) {
                if (!stops[i].SameAs(other.stops[i])) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- editing

        /// Adds a stop and returns its index. Stops stay sorted by position; a stop with the position of an older
        /// stop goes after it. Returns -1 when the palette is full.
        public int Add(int position, Color32 color) {
            if (stops.Count >= MaxStops) return -1;
            var stop = new PaletteStop(ClampPosition(position), color);
            int index = stops.Count;
            while (index > 0 && stops[index - 1].position > stop.position) index--;
            stops.Insert(index, stop);
            return index;
        }

        public int Add(double position01, Color32 color) {
            return Add(ToPosition(position01), color);
        }

        public bool RemoveAt(int index) {
            if (index < 0 || index >= stops.Count || stops.Count <= 1) return false;
            stops.RemoveAt(index);
            return true;
        }

        public void Clear() { stops.Clear(); }

        public void SetColor(int index, Color32 color) {
            var s = stops[index];
            stops[index] = new PaletteStop(s.position, color);
        }

        /// Moves a stop and returns its new index (the stops stay sorted).
        public int Move(int index, int position) {
            var s = stops[index];
            s.position = ClampPosition(position);
            stops.RemoveAt(index);
            int target = index;
            while (target > 0 && stops[target - 1].position > s.position) target--;
            while (target < stops.Count && stops[target].position < s.position) target++;
            stops.Insert(target, s);
            return target;
        }

        public static int ClampPosition(int position) {
            return position < 0 ? 0 : (position > Scale ? Scale : position);
        }

        /// Position units of a phase 0 .. 1 (clamped; NaN gives 0).
        public static int ToPosition(double position01) {
            if (!(position01 > 0.0)) return 0;
            if (position01 >= 1.0) return Scale;
            return (int)Math.Floor(position01 * Scale + 0.5);
        }

        // ---------------------------------------------------------------- colours

        /// Colour at a position of the cycle (position units, 0 .. Scale - 1).
        public Color32 ColorAt(int position) {
            return Sample(stops, ClampPosition(position), 1);
        }

        /// The table the renderers use: entry k is the colour at the phase (k + 0.5) / LutSize.
        public Color32[] BuildLut() {
            return LutOf(stops);
        }

        /// The table of stops sorted by position (any number of stops).
        public static Color32[] LutOf(IList<PaletteStop> sortedStops) {
            var lut = new Color32[LutSize];
            for (int k = 0; k < LutSize; k++) {
                lut[k] = Sample(sortedStops, (long)(2 * k + 1) * Scale, 2 * LutSize);
            }
            return lut;
        }

        // Colour at the position num / den (position units).
        static Color32 Sample(IList<PaletteStop> stops, long num, long den) {
            int n = stops.Count;
            if (n == 0) return new Color32(0, 0, 0, 255);
            if (n == 1) return stops[0].Color;
            // Last stop at or before the position (binary search; the stops are sorted).
            int lo = 0, hi = n;   // stops[lo-1].position * den <= num < stops[hi].position * den
            while (lo < hi) {
                int mid = (lo + hi) >> 1;
                if ((long)stops[mid].position * den <= num) lo = mid + 1; else hi = mid;
            }
            int left = lo - 1;
            PaletteStop a, b;
            long pa, pb;
            if (left < 0) {
                // Before the first stop: the segment from the last stop of the cycle before.
                a = stops[n - 1]; b = stops[0];
                pa = a.position - Scale; pb = b.position;
            } else if (left == n - 1) {
                // After the last stop: the segment to the first stop of the next cycle.
                a = stops[n - 1]; b = stops[0];
                pa = a.position; pb = (long)b.position + Scale;
            } else {
                a = stops[left]; b = stops[left + 1];
                pa = a.position; pb = b.position;
            }
            long span = (pb - pa) * den;
            if (span <= 0) return a.Color;
            long t = num - pa * den;   // 0 .. span
            return new Color32(Lerp(a.r, b.r, t, span), Lerp(a.g, b.g, t, span), Lerp(a.b, b.b, t, span), 255);
        }

        // a + (b - a) * t / span, rounded to the nearest integer (exact integer arithmetic).
        static byte Lerp(int a, int b, long t, long span) {
            long v = (2 * (a * span + (b - a) * t) + span) / (2 * span);
            return (byte)(v < 0 ? 0 : (v > 255 ? 255 : v));
        }

        // ---------------------------------------------------------------- construction

        /// A palette whose table is the given colours: entry j of n entries at the phase (j + 0.5) / n. With
        /// tolerance 0 every entry is a stop. With a larger tolerance, stops are removed while each table colour
        /// stays within that number of levels (0 .. 255) for each channel.
        public static PaletteGradient FromEntries(string name, IList<Color32> entries, int tolerance) {
            var g = new PaletteGradient(name);
            if (entries == null || entries.Count == 0) return g;
            int n = Math.Min(entries.Count, MaxStops);
            for (int j = 0; j < n; j++) {
                long pos = ((long)(2 * j + 1) * Scale + n) / (2L * n);   // rounded (j + 0.5) / n
                g.stops.Add(new PaletteStop((int)pos, entries[j]));
            }
            if (tolerance > 0) g.Simplify(tolerance);
            return g;
        }

        /// Removes stops while every colour of the table stays within the tolerance (levels for each channel) of the
        /// table before the call. The first and the last stop stay. Returns the number of stops removed.
        public int Simplify(int tolerance) {
            int n = stops.Count;
            if (n <= 2) return 0;
            Color32[] target = BuildLut();
            var all = new List<PaletteStop>(stops);
            var kept = new List<PaletteStop> { all[0] };
            var probe = new PaletteGradient();
            int a = 0;
            while (a < n - 1) {
                // Largest run of stops after 'a' that the straight segment to the next kept stop can replace.
                int e = a + 1;
                while (e + 1 < n) {
                    probe.stops.Clear();
                    probe.stops.AddRange(kept);
                    for (int k = e + 1; k < n; k++) probe.stops.Add(all[k]);
                    if (!Within(probe.BuildLut(), target, tolerance)) break;
                    e++;
                }
                kept.Add(all[e]);
                a = e;
            }
            int removed = n - kept.Count;
            if (removed > 0) {
                stops.Clear();
                stops.AddRange(kept);
            }
            return removed;
        }

        static bool Within(Color32[] a, Color32[] b, int tolerance) {
            for (int k = 0; k < a.Length; k++) {
                if (Math.Abs(a[k].r - b[k].r) > tolerance || Math.Abs(a[k].g - b[k].g) > tolerance
                    || Math.Abs(a[k].b - b[k].b) > tolerance) return false;
            }
            return true;
        }

        /// The palette a new palette starts with in the editor.
        public static PaletteGradient Default(string name) {
            var g = new PaletteGradient(name);
            g.Add(0, new Color32(11, 16, 38, 255));
            g.Add(220000, new Color32(91, 42, 134, 255));
            g.Add(450000, new Color32(224, 82, 106, 255));
            g.Add(650000, new Color32(255, 179, 71, 255));
            g.Add(820000, new Color32(255, 243, 196, 255));
            return g;
        }

        // ---------------------------------------------------------------- names and text

        /// A usable palette name: no control characters, no rich-text brackets, single spaces, at most
        /// MaxNameLength characters. Returns "" when nothing usable is left.
        public static string CleanName(string raw) {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            bool space = false;
            foreach (char c in raw) {
                if (char.IsControl(c) || char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
                if (c == '<' || c == '>' || char.IsSurrogate(c)) continue;
                if (space) { sb.Append(' '); space = false; }
                sb.Append(c);
                if (sb.Length >= MaxNameLength) break;
            }
            return sb.ToString().Trim();
        }

        public static string ToHex(Color32 c) {
            return "#" + c.r.ToString("X2") + c.g.ToString("X2") + c.b.ToString("X2");
        }

        /// Reads "#RRGGBB", "RRGGBB", "#RGB" or "RGB".
        public static bool TryParseHex(string text, out Color32 color) {
            color = new Color32(0, 0, 0, 255);
            if (text == null) return false;
            string s = text.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 3 && s.Length != 6) return false;
            int[] v = new int[s.Length];
            for (int i = 0; i < s.Length; i++) {
                v[i] = HexDigit(s[i]);
                if (v[i] < 0) return false;
            }
            if (s.Length == 3) color = new Color32((byte)(v[0] * 17), (byte)(v[1] * 17), (byte)(v[2] * 17), 255);
            else color = new Color32((byte)(v[0] * 16 + v[1]), (byte)(v[2] * 16 + v[3]), (byte)(v[4] * 16 + v[5]), 255);
            return true;
        }

        static int HexDigit(char c) {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }
    }
}
