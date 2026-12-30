using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.UI {

    /// Result of reading palettes from text.
    public sealed class PaletteParseResult {
        public readonly List<PaletteGradient> palettes = new List<PaletteGradient>();
        /// "json", "map" or "ugr".
        public string format = "";
        /// Why nothing was read; null when at least one palette was read.
        public string error;
        /// Palettes in the text that were not usable or were over the limit of one file.
        public int skipped;
        /// The text is a palette list without an entry (all palettes are deleted).
        public bool emptyList;

        public bool Ok { get { return palettes.Count > 0; } }
    }

    /// <summary>
    /// Text formats of the custom palettes.
    ///  - YAFE palette file (JSON), read and written:
    ///      {"format":"yafe-palettes","version":1,"palettes":[{"name":"Sunset","stops":[{"pos":0,"color":"#0B1026"}]}]}
    ///    "pos" is the position in the cycle, 0 .. 1. Also read: one palette object, or an array of palette objects.
    ///  - Fractint colour map (.map), read: one "R G B" line for each colour, at most 256 lines.
    ///  - Ultra Fractal gradient (.ugr, also the gradient of a parameter file), read: the "index=" and "color="
    ///    pairs of each "gradient:" section, 400 index positions for one cycle. The curve option "smooth=yes" and
    ///    the "rotation" and opacity values are not used: the colours between two points are linear.
    ///  - Link code: the stops of one palette for a shared-view link (ViewLink, key "pal").
    /// </summary>
    public static class PaletteCodec {

        public const string FormatName = "yafe-palettes";
        public const int FormatVersion = 1;
        public const int MaxTextLength = 2 * 1024 * 1024;
        public const int MaxPalettesPerFile = 64;
        /// Stops read for one palette of a file; more stops are ignored.
        public const int MaxStopsRead = 4096;
        /// Largest difference (levels, each channel) a .map import accepts to get fewer stops.
        public const int MapTolerance = 1;
        public const int UgrIndexCount = 400;
        public const char LinkVersion = '1';
        /// Longest link code: the version character and 8 characters for each stop.
        public const int MaxLinkCodeLength = 1 + 8 * PaletteGradient.MaxStops;

        // ---------------------------------------------------------------- writing JSON

        public static string ToJson(IList<PaletteGradient> palettes, bool indented) {
            var sb = new StringBuilder();
            string nl = indented ? "\n" : "";
            string i1 = indented ? "  " : "", i2 = indented ? "    " : "", i3 = indented ? "      " : "";
            string sep = indented ? ": " : ":";
            sb.Append('{').Append(nl);
            sb.Append(i1).Append("\"format\"").Append(sep).Append('"').Append(FormatName).Append("\",").Append(nl);
            sb.Append(i1).Append("\"version\"").Append(sep).Append(FormatVersion.ToString(CultureInfo.InvariantCulture)).Append(',').Append(nl);
            sb.Append(i1).Append("\"palettes\"").Append(sep).Append('[').Append(nl);
            int count = palettes != null ? palettes.Count : 0;
            for (int p = 0; p < count; p++) {
                var g = palettes[p];
                sb.Append(i2).Append("{\"name\"").Append(sep);
                AppendString(sb, g.name ?? "");
                sb.Append(indented ? ", " : ",").Append("\"stops\"").Append(sep).Append('[').Append(nl);
                for (int s = 0; s < g.Count; s++) {
                    var stop = g[s];
                    sb.Append(i3).Append("{\"pos\"").Append(sep).Append(PositionText(stop.position));
                    sb.Append(indented ? ", " : ",").Append("\"color\"").Append(sep).Append('"').Append(PaletteGradient.ToHex(stop.Color)).Append("\"}");
                    if (s < g.Count - 1) sb.Append(',');
                    sb.Append(nl);
                }
                sb.Append(i2).Append("]}");
                if (p < count - 1) sb.Append(',');
                sb.Append(nl);
            }
            sb.Append(i1).Append(']').Append(nl);
            sb.Append('}').Append(nl);
            return sb.ToString();
        }

        /// A position as a decimal number 0 .. 1 with at most 6 decimals (exact).
        public static string PositionText(int position) {
            position = PaletteGradient.ClampPosition(position);
            if (position == PaletteGradient.Scale) return "1";
            if (position == 0) return "0";
            string digits = position.ToString("D6", CultureInfo.InvariantCulture).TrimEnd('0');
            return "0." + digits;
        }

        static void AppendString(StringBuilder sb, string s) {
            sb.Append('"');
            foreach (char c in s) {
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------------------------------------------------------------- reading: format choice

        /// Reads palettes from the text of a file. The file name gives the format (.json, .map, .ugr, .upr);
        /// without a known extension the text decides.
        public static PaletteParseResult Parse(string text, string fileName) {
            var result = new PaletteParseResult();
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0) {
                result.error = Loc.T("The file is empty.");
                return result;
            }
            if (text.Length > MaxTextLength) {
                result.error = Loc.T("The file is too large (limit 2 MB).");
                return result;
            }
            if (text[0] == '\uFEFF') text = text.Substring(1);
            string ext = Extension(fileName);
            string baseName = PaletteGradient.CleanName(BaseName(fileName));
            if (ext == "json") return ParseJson(text);
            if (ext == "map") return ParseMap(text, baseName);
            if (ext == "ugr" || ext == "upr") return ParseUgr(text);
            string head = text.TrimStart();
            if (head.Length > 0 && (head[0] == '{' || head[0] == '[')) {
                var json = ParseJson(text);
                if (json.Ok) return json;
            }
            if (text.IndexOf("gradient:", StringComparison.OrdinalIgnoreCase) >= 0) return ParseUgr(text);
            var map = ParseMap(text, baseName);
            if (map.Ok) return map;
            if (head.Length > 0 && (head[0] == '{' || head[0] == '[')) return ParseJson(text);
            map.error = Loc.T("This is not a palette file (YAFE .json, Fractint .map or Ultra Fractal .ugr).");
            return map;
        }

        static string Extension(string fileName) {
            if (string.IsNullOrEmpty(fileName)) return "";
            int dot = fileName.LastIndexOf('.');
            int slash = Math.Max(fileName.LastIndexOf('/'), fileName.LastIndexOf('\\'));
            return dot > slash && dot < fileName.Length - 1 ? fileName.Substring(dot + 1).ToLowerInvariant() : "";
        }

        static string BaseName(string fileName) {
            if (string.IsNullOrEmpty(fileName)) return "";
            int slash = Math.Max(fileName.LastIndexOf('/'), fileName.LastIndexOf('\\'));
            string name = fileName.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }

        // ---------------------------------------------------------------- reading JSON

        public static PaletteParseResult ParseJson(string text) {
            var result = new PaletteParseResult { format = "json" };
            object root;
            try {
                root = new JsonReader(text).ReadDocument();
            } catch (FormatException e) {
                result.error = Loc.T("The JSON text is not valid: {0}", e.Message);
                return result;
            }
            IList<object> list = null;
            var obj = root as Dictionary<string, object>;
            if (obj != null) {
                object palettes;
                if (obj.TryGetValue("palettes", out palettes)) list = palettes as IList<object>;
                else if (obj.ContainsKey("stops")) list = new List<object> { obj };
            } else {
                list = root as IList<object>;
            }
            if (list == null) {
                result.error = Loc.T("The JSON text has no \"palettes\" list.");
                return result;
            }
            result.emptyList = list.Count == 0;
            foreach (object item in list) {
                if (result.palettes.Count >= MaxPalettesPerFile) { result.skipped++; continue; }
                var g = ReadPalette(item as Dictionary<string, object>, result.palettes.Count + 1);
                if (g != null) result.palettes.Add(g); else result.skipped++;
            }
            if (!result.Ok) result.error = Loc.T("The file has no usable palette (a palette needs a name and 2 or more stops).");
            return result;
        }

        static PaletteGradient ReadPalette(Dictionary<string, object> obj, int number) {
            if (obj == null) return null;
            object stopsValue;
            if (!obj.TryGetValue("stops", out stopsValue)) return null;
            var stops = stopsValue as IList<object>;
            if (stops == null) return null;
            object nameValue;
            string name = obj.TryGetValue("name", out nameValue) ? PaletteGradient.CleanName(nameValue as string) : "";
            if (name.Length == 0) name = Loc.T("Palette {0}", number);
            var read = new List<PaletteStop>();
            foreach (object s in stops) {
                if (read.Count >= MaxStopsRead) break;
                var so = s as Dictionary<string, object>;
                if (so == null) continue;
                object posValue, colorValue;
                if (!so.TryGetValue("pos", out posValue) && !so.TryGetValue("position", out posValue)) continue;
                if (!so.TryGetValue("color", out colorValue) && !so.TryGetValue("colour", out colorValue)) continue;
                if (!(posValue is double)) continue;
                Color32 c;
                if (!ReadColor(colorValue, out c)) continue;
                read.Add(new PaletteStop(PaletteGradient.ToPosition((double)posValue), c));
            }
            if (read.Count < PaletteGradient.MinStops) return null;
            return Build(name, read);
        }

        static bool ReadColor(object value, out Color32 color) {
            color = new Color32(0, 0, 0, 255);
            var text = value as string;
            if (text != null) return PaletteGradient.TryParseHex(text, out color);
            var list = value as IList<object>;
            if (list == null || list.Count < 3) return false;
            int[] v = new int[3];
            for (int i = 0; i < 3; i++) {
                if (!(list[i] is double)) return false;
                double d = (double)list[i];
                if (!(d >= 0.0) || d > 255.0) return false;
                v[i] = (int)Math.Floor(d + 0.5);
            }
            color = new Color32((byte)v[0], (byte)v[1], (byte)v[2], 255);
            return true;
        }

        // A palette from stops in any order. More stops than a palette holds: the palette table decides the stops.
        static PaletteGradient Build(string name, List<PaletteStop> stops) {
            var g = new PaletteGradient(name);
            if (stops.Count <= PaletteGradient.MaxStops) {
                foreach (var s in SortedByPosition(stops)) g.Add(s.position, s.Color);
                return g;
            }
            return PaletteGradient.FromEntries(name, PaletteGradient.LutOf(SortedByPosition(stops)), MapTolerance);
        }

        static List<PaletteStop> SortedByPosition(List<PaletteStop> stops) {
            // Stable insertion sort: stops with one position keep their order (a hard edge).
            var sorted = new List<PaletteStop>(stops.Count);
            foreach (var s in stops) {
                int i = sorted.Count;
                while (i > 0 && sorted[i - 1].position > s.position) i--;
                sorted.Insert(i, s);
            }
            return sorted;
        }

        // ---------------------------------------------------------------- reading Fractint .map

        public static PaletteParseResult ParseMap(string text, string name) {
            var result = new PaletteParseResult { format = "map" };
            var entries = new List<Color32>();
            foreach (string raw in text.Split('\n')) {
                if (entries.Count >= PaletteGradient.LutSize) break;
                string line = raw.Trim();
                if (line.Length == 0) continue;
                var parts = line.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3) continue;
                int r, g, b;
                if (!TryByte(parts[0], out r) || !TryByte(parts[1], out g) || !TryByte(parts[2], out b)) continue;
                entries.Add(new Color32((byte)r, (byte)g, (byte)b, 255));
            }
            if (entries.Count < 2) {
                result.error = Loc.T("The file has no colour lines (a .map file has one \"R G B\" line for each colour).");
                return result;
            }
            string clean = PaletteGradient.CleanName(name);
            result.palettes.Add(PaletteGradient.FromEntries(clean.Length > 0 ? clean : Loc.T("Imported map"), entries, MapTolerance));
            return result;
        }

        static bool TryByte(string s, out int value) {
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0 && value <= 255;
        }

        // ---------------------------------------------------------------- reading Ultra Fractal gradients

        public static PaletteParseResult ParseUgr(string text) {
            var result = new PaletteParseResult { format = "ugr" };
            int i = 0, n = text.Length;
            var header = new StringBuilder();
            while (i < n) {
                char c = text[i];
                if (c == ';') {            // comment line outside an entry
                    while (i < n && text[i] != '\n') i++;
                    continue;
                }
                if (c != '{') { header.Append(c); i++; continue; }
                i++;
                string entryName = LastLine(header.ToString());
                header.Length = 0;
                var stops = new List<PaletteStop>();
                string title = null;
                string section = "";
                int gradientSections = 0;   // a parameter file can have one gradient for each layer: the first is read
                int index = -1;
                bool hasIndex = false;
                while (i < n && text[i] != '}') {
                    c = text[i];
                    if (char.IsWhiteSpace(c)) { i++; continue; }
                    if (c == ';') { while (i < n && text[i] != '\n') i++; continue; }
                    // One token: up to white space, with quoted text kept together.
                    int start = i;
                    bool quoted = false;
                    while (i < n && (quoted || (!char.IsWhiteSpace(text[i]) && text[i] != '}'))) {
                        if (text[i] == '"') quoted = !quoted;
                        if (quoted && text[i] == '\n') { quoted = false; break; }
                        i++;
                    }
                    string token = text.Substring(start, i - start);
                    if (token.EndsWith(":", StringComparison.Ordinal) && token.IndexOf('=') < 0) {
                        section = token.Substring(0, token.Length - 1).ToLowerInvariant();
                        if (section == "gradient") gradientSections++;
                        hasIndex = false;
                        continue;
                    }
                    if (section != "gradient" || gradientSections != 1) continue;
                    int eq = token.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = token.Substring(0, eq).ToLowerInvariant();
                    string value = token.Substring(eq + 1).Trim('"');
                    int number;
                    if (key == "title") {
                        title = value;
                    } else if (key == "index") {
                        hasIndex = int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out index);
                    } else if (key == "color" && hasIndex && stops.Count < MaxStopsRead
                               && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number)) {
                        int wrapped = ((index % UgrIndexCount) + UgrIndexCount) % UgrIndexCount;
                        // The colour number is blue * 65536 + green * 256 + red.
                        stops.Add(new PaletteStop(wrapped * (PaletteGradient.Scale / UgrIndexCount),
                                                  (byte)(number & 255), (byte)((number >> 8) & 255), (byte)((number >> 16) & 255)));
                        hasIndex = false;
                    }
                }
                i++;   // the closing bracket
                if (stops.Count < PaletteGradient.MinStops) {
                    if (stops.Count > 0) result.skipped++;
                    continue;
                }
                if (result.palettes.Count >= MaxPalettesPerFile) { result.skipped++; continue; }
                string name = PaletteGradient.CleanName(!string.IsNullOrEmpty(title) ? title : entryName);
                if (name.Length == 0) name = Loc.T("Gradient {0}", result.palettes.Count + 1);
                result.palettes.Add(Build(name, stops));
            }
            if (!result.Ok) result.error = Loc.T("The file has no Ultra Fractal gradient (a \"gradient:\" section with index and color values).");
            return result;
        }

        static string LastLine(string text) {
            string[] lines = text.Split('\n');
            for (int k = lines.Length - 1; k >= 0; k--) {
                string line = lines[k].Trim();
                if (line.Length > 0) return line;
            }
            return "";
        }

        // ---------------------------------------------------------------- link code

        /// The stops of a palette as text for a link: the version character, then 6 bytes for each stop (position
        /// in 3 bytes, red, green, blue) in URL-safe base64. Null when the palette has no stops.
        public static string ToLinkCode(PaletteGradient g) {
            if (g == null || g.Count == 0 || g.Count > PaletteGradient.MaxStops) return null;
            var bytes = new byte[g.Count * 6];
            for (int s = 0; s < g.Count; s++) {
                var stop = g[s];
                int p = PaletteGradient.ClampPosition(stop.position);
                bytes[6 * s] = (byte)(p >> 16);
                bytes[6 * s + 1] = (byte)(p >> 8);
                bytes[6 * s + 2] = (byte)p;
                bytes[6 * s + 3] = stop.r;
                bytes[6 * s + 4] = stop.g;
                bytes[6 * s + 5] = stop.b;
            }
            return LinkVersion + Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
        }

        /// True when the text has the form of a link code (the characters and the length; not the content).
        public static bool IsLinkCode(string code) {
            if (string.IsNullOrEmpty(code) || code[0] != LinkVersion) return false;
            int body = code.Length - 1;
            if (body < 8 * PaletteGradient.MinStops || body % 8 != 0 || code.Length > MaxLinkCodeLength) return false;
            for (int i = 1; i < code.Length; i++) {
                char c = code[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        /// The palette of a link code, or null when the code is not valid.
        public static PaletteGradient FromLinkCode(string name, string code) {
            if (!IsLinkCode(code)) return null;
            byte[] bytes;
            try {
                bytes = Convert.FromBase64String(code.Substring(1).Replace('-', '+').Replace('_', '/'));
            } catch (FormatException) {
                return null;
            }
            if (bytes.Length % 6 != 0) return null;
            var stops = new List<PaletteStop>(bytes.Length / 6);
            for (int s = 0; s < bytes.Length / 6; s++) {
                int p = (bytes[6 * s] << 16) | (bytes[6 * s + 1] << 8) | bytes[6 * s + 2];
                if (p > PaletteGradient.Scale) return null;
                stops.Add(new PaletteStop(p, bytes[6 * s + 3], bytes[6 * s + 4], bytes[6 * s + 5]));
            }
            var g = new PaletteGradient(PaletteGradient.CleanName(name));
            foreach (var stop in SortedByPosition(stops)) g.Add(stop.position, stop.Color);
            return g;
        }

        // ---------------------------------------------------------------- small JSON reader

        // Reads objects (Dictionary<string, object>), arrays (List<object>), strings, numbers (double), true, false
        // and null. A FormatException tells where the text is not JSON.
        sealed class JsonReader {
            const int MaxDepth = 16;
            readonly string s;
            int i;

            public JsonReader(string text) { s = text; }

            public object ReadDocument() {
                object value = ReadValue(0);
                SkipSpace();
                if (i < s.Length) throw Error("text after the end of the document");
                return value;
            }

            FormatException Error(string what) {
                return new FormatException(Loc.T("{0} at character {1}", Loc.T(what), i + 1));
            }

            void SkipSpace() {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
            }

            object ReadValue(int depth) {
                if (depth > MaxDepth) throw Error("too many nested levels");
                SkipSpace();
                if (i >= s.Length) throw Error("unexpected end");
                char c = s[i];
                if (c == '{') return ReadObject(depth);
                if (c == '[') return ReadArray(depth);
                if (c == '"') return ReadString();
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                if (Word("true")) return true;
                if (Word("false")) return false;
                if (Word("null")) return null;
                throw Error("unexpected character");
            }

            bool Word(string w) {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
                i += w.Length;
                return true;
            }

            Dictionary<string, object> ReadObject(int depth) {
                var obj = new Dictionary<string, object>(StringComparer.Ordinal);
                i++;
                SkipSpace();
                if (i < s.Length && s[i] == '}') { i++; return obj; }
                while (true) {
                    SkipSpace();
                    if (i >= s.Length || s[i] != '"') throw Error("a name in quotes is expected");
                    string key = ReadString();
                    SkipSpace();
                    if (i >= s.Length || s[i] != ':') throw Error("':' is expected");
                    i++;
                    obj[key] = ReadValue(depth + 1);
                    SkipSpace();
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return obj; }
                    throw Error("',' or '}' is expected");
                }
            }

            List<object> ReadArray(int depth) {
                var list = new List<object>();
                i++;
                SkipSpace();
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true) {
                    list.Add(ReadValue(depth + 1));
                    SkipSpace();
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw Error("',' or ']' is expected");
                }
            }

            string ReadString() {
                var sb = new StringBuilder();
                i++;
                while (true) {
                    if (i >= s.Length) throw Error("the text in quotes has no end");
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) throw Error("the text in quotes has no end");
                    char e = s[i++];
                    switch (e) {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u': {
                            int code;
                            if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier,
                                                                    CultureInfo.InvariantCulture, out code)) throw Error("bad \\u code");
                            sb.Append((char)code);
                            i += 4;
                            break;
                        }
                        default: throw Error("bad escape code");
                    }
                }
            }

            double ReadNumber() {
                int start = i;
                while (i < s.Length && (s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E'
                                        || (s[i] >= '0' && s[i] <= '9'))) i++;
                double d;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                    || double.IsNaN(d) || double.IsInfinity(d)) {
                    i = start;
                    throw Error("bad number");
                }
                return d;
            }
        }
    }
}
