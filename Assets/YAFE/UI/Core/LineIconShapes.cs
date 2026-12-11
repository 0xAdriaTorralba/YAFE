using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace YAFE.UI {

    // The line icons of the YAFE interface: one 24 x 24 grid, one stroke width, round ends, no image files.
    // Each icon is a short drawing in this language (origin bottom-left, y up, angles in degrees, counter-clockwise):
    //   L x1 y1 x2 y2          line
    //   P x1 y1 x2 y2 ...      open polyline
    //   Z x1 y1 x2 y2 ...      closed polyline
    //   C cx cy r              circle
    //   A cx cy r from to      arc from 'from' to 'to' (to > from)
    //   R x y w h r            rounded rectangle
    //   D cx cy r              filled dot
    //   E x1 y1 x2 y2 w        eraser: clears a band of width w from what is drawn before it
    // Rasterise gives an anti-aliased alpha mask from the signed distance to the strokes.
    public static class LineIconShapes {

        public const float Grid = 24f;
        public const float Stroke = 2f;

        public static readonly Dictionary<string, string> Icons = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "options", "L 4 17 20 17; L 4 12 20 12; L 4 7 20 7; D 15 17 2.6; D 9 12 2.6; D 13.5 7 2.6" },
            { "link", "A 7.5 12 4.5 90 270; L 7.5 16.5 10 16.5; L 7.5 7.5 10 7.5; A 16.5 12 4.5 -90 90; L 14 16.5 16.5 16.5; L 14 7.5 16.5 7.5; L 9 12 15 12" },
            { "export", "L 12 20 12 8.5; P 7.5 13 12 8.5 16.5 13; P 4 10 4 4 20 4 20 10" },
            { "bookmark", "Z 6.5 20.5 17.5 20.5 17.5 3.5 12 8.5 6.5 3.5" },
            { "reset", "A 12 11.5 7.5 -150 115; P 4.6 19.6 8.8 18.3 8 14" },
            { "redraw", "A 12 11.5 7.5 65 330; P 19.4 19.6 15.2 18.3 16 14" },
            { "eye", "A 12 8.25 9.75 22.62 157.38; A 12 15.75 9.75 202.62 337.38; C 12 12 3" },
            { "eye-off", "A 12 8.25 9.75 22.62 157.38; A 12 15.75 9.75 202.62 337.38; C 12 12 3; E 4 20 20 4 5; L 4 20 20 4" },
            { "help", "C 12 12 9; A 12 14.2 2.8 -50 160; P 13.8 12.06 12 10.7 12 9.6; D 12 6.8 1.3" },
            { "fullscreen", "P 4 9 4 4 9 4; P 15 4 20 4 20 9; P 20 15 20 20 15 20; P 9 20 4 20 4 15" },
            { "fullscreen-exit", "P 9 4 9 9 4 9; P 15 4 15 9 20 9; P 20 15 15 15 15 20; P 4 15 9 15 9 20" },
            { "close", "L 6 6 18 18; L 18 6 6 18" },
            { "chevron-down", "P 6 14.5 12 8.5 18 14.5" },
            { "chevron-up", "P 6 9.5 12 15.5 18 9.5" },
            { "chevron-right", "P 9.5 6 15.5 12 9.5 18" },
            { "chevron-left", "P 14.5 6 8.5 12 14.5 18" },
            { "check", "P 5 12 10 7 19 16" },
            { "zoom-in", "C 10.5 13.5 6.5; L 15.2 8.8 20 4; L 7.5 13.5 13.5 13.5; L 10.5 10.5 10.5 16.5" },
            { "zoom-out", "C 10.5 13.5 6.5; L 15.2 8.8 20 4; L 7.5 13.5 13.5 13.5" },
            { "home", "P 3.5 11.5 12 19.5 20.5 11.5; P 6 13.5 6 4 18 4 18 13.5; P 10 4 10 10 14 10 14 4" },
            { "info", "C 12 12 9; L 12 6.5 12 12.5; D 12 16 1.3" },
            { "user", "C 12 16 3.5; A 12 2.5 7 0 180" },
            { "plus", "L 5 12 19 12; L 12 5 12 19" },
            { "minus", "L 5 12 19 12" },
            { "picture", "R 3.5 5 17 14 2; P 3.5 9 8.5 13.5 13 9 15.5 11.5 20.5 7; D 15.5 15.5 1.6" },
            { "pencil", "Z 4 4 4 8 15 19 19 15 8 4; L 13 17 17 13" },
            { "trash", "L 4 17.5 20 17.5; P 9 17.5 9 20 15 20 15 17.5; P 6 17.5 7 4 17 4 18 17.5; L 10.5 7 10.5 14; L 13.5 7 13.5 14" },
            { "palette", "A 12 12 9 -60 300; D 8 15 1.4; D 12 17 1.4; D 16 15 1.4; D 8 10 1.4" },
        };

        struct Command {
            public char kind;
            public float[] a;
        }

        static readonly Dictionary<string, Command[]> parsed = new Dictionary<string, Command[]>(StringComparer.Ordinal);

        // The commands of a drawing; throws FormatException for a malformed one (tests check every icon).
        static Command[] Parse(string spec) {
            if (parsed.TryGetValue(spec, out var cached)) return cached;
            var list = new List<Command>();
            foreach (string part in spec.Split(';')) {
                string[] t = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length == 0) continue;
                if (t[0].Length != 1) throw new FormatException("bad command '" + t[0] + "'");
                var a = new float[t.Length - 1];
                for (int i = 1; i < t.Length; i++) a[i - 1] = float.Parse(t[i], NumberStyles.Float, CultureInfo.InvariantCulture);
                char k = t[0][0];
                int n = a.Length;
                bool ok;
                switch (k) {
                    case 'L': ok = n == 4; break;
                    case 'P': ok = n >= 4 && n % 2 == 0; break;
                    case 'Z': ok = n >= 6 && n % 2 == 0; break;
                    case 'C': ok = n == 3; break;
                    case 'A': ok = n == 5 && a[4] > a[3]; break;
                    case 'R': ok = n == 5; break;
                    case 'D': ok = n == 3; break;
                    case 'E': ok = n == 5; break;
                    default: ok = false; break;
                }
                if (!ok) throw new FormatException("bad arguments for '" + k + "' in '" + part.Trim() + "'");
                list.Add(new Command { kind = k, a = a });
            }
            var result = list.ToArray();
            parsed[spec] = result;
            return result;
        }

        public static bool IsValid(string spec) {
            try { Parse(spec); return true; } catch (FormatException) { return false; }
        }

        static float Segment(float px, float py, float ax, float ay, float bx, float by) {
            float dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            float t = l2 > 0f ? Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / l2) : 0f;
            float x = ax + t * dx - px, y = ay + t * dy - py;
            return Mathf.Sqrt(x * x + y * y);
        }

        static float Arc(float px, float py, float cx, float cy, float r, float a0, float a1) {
            float ang = Mathf.Atan2(py - cy, px - cx) * Mathf.Rad2Deg;
            while (ang < a0) ang += 360f;
            while (ang >= a0 + 360f) ang -= 360f;
            if (ang <= a1) return Mathf.Abs(Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) - r);
            float e0x = cx + r * Mathf.Cos(a0 * Mathf.Deg2Rad), e0y = cy + r * Mathf.Sin(a0 * Mathf.Deg2Rad);
            float e1x = cx + r * Mathf.Cos(a1 * Mathf.Deg2Rad), e1y = cy + r * Mathf.Sin(a1 * Mathf.Deg2Rad);
            return Mathf.Min(Mathf.Sqrt((px - e0x) * (px - e0x) + (py - e0y) * (py - e0y)),
                             Mathf.Sqrt((px - e1x) * (px - e1x) + (py - e1y) * (py - e1y)));
        }

        static float RoundRect(float px, float py, float x, float y, float w, float h, float r) {
            float qx = Mathf.Abs(px - (x + w * 0.5f)) - (w * 0.5f - r);
            float qy = Mathf.Abs(py - (y + h * 0.5f)) - (h * 0.5f - r);
            float outside = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f));
            return Mathf.Abs(outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - r);
        }

        static float Polyline(float px, float py, float[] a, bool closed) {
            float d = float.MaxValue;
            int n = a.Length / 2;
            for (int i = 0; i + 1 < n; i++) d = Mathf.Min(d, Segment(px, py, a[2 * i], a[2 * i + 1], a[2 * i + 2], a[2 * i + 3]));
            if (closed) d = Mathf.Min(d, Segment(px, py, a[2 * n - 2], a[2 * n - 1], a[0], a[1]));
            return d;
        }

        // Alpha (0..1) of a size x size mask, row by row from the bottom (the Texture2D order).
        public static float[] Rasterise(string spec, int size, float stroke = Stroke) {
            var cmds = Parse(spec);
            var alpha = new float[size * size];
            float px = Grid / size, half = stroke * 0.5f;
            for (int j = 0; j < size; j++) {
                float y = (j + 0.5f) * px;
                for (int i = 0; i < size; i++) {
                    float x = (i + 0.5f) * px;
                    float ink = 0f;
                    foreach (var c in cmds) {
                        var a = c.a;
                        float d;
                        switch (c.kind) {
                            case 'E': {
                                float e = Mathf.Clamp01(0.5f - (Segment(x, y, a[0], a[1], a[2], a[3]) - a[4] * 0.5f) / px);
                                ink *= 1f - e;
                                continue;
                            }
                            case 'D': d = Mathf.Sqrt((x - a[0]) * (x - a[0]) + (y - a[1]) * (y - a[1])) - a[2]; break;
                            case 'L': d = Segment(x, y, a[0], a[1], a[2], a[3]) - half; break;
                            case 'P': d = Polyline(x, y, a, false) - half; break;
                            case 'Z': d = Polyline(x, y, a, true) - half; break;
                            case 'C': d = Mathf.Abs(Mathf.Sqrt((x - a[0]) * (x - a[0]) + (y - a[1]) * (y - a[1])) - a[2]) - half; break;
                            case 'A': d = Arc(x, y, a[0], a[1], a[2], a[3], a[4]) - half; break;
                            case 'R': d = RoundRect(x, y, a[0], a[1], a[2], a[3], a[4]) - half; break;
                            default: continue;
                        }
                        ink = Mathf.Max(ink, Mathf.Clamp01(0.5f - d / px));
                    }
                    alpha[j * size + i] = ink;
                }
            }
            return alpha;
        }
    }
}
