using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace YAFE.UI.Toolkit {

    // Line icons for the UI Toolkit shell: the LineIconShapes language (24 grid, one 2 pt stroke, round ends), drawn
    // once per name into a white alpha mask; USS tints it (-unity-background-image-tint-color). The shapes follow the
    // mockups, which follow SF Symbols metaphors (sliders, share box, download tray, sidebar, inspector).
    public static class ToolkitIcons {

        const int Size = 72;   // 3 px per grid unit: sharp on 3x screens

        static readonly Dictionary<string, string> extra = new Dictionary<string, string> {
            { "sliders", "L 4 17 13 17; L 17 17 20 17; L 4 7 7 7; L 11 7 20 7; C 15 17 2; C 9 7 2" },
            { "share", "L 12 21 12 9; P 8 17 12 21 16 17; P 6 13 5 13 5 3 19 3 19 13 18 13" },
            { "more", "D 5.5 12 1.4; D 12 12 1.4; D 18.5 12 1.4" },
            { "updown", "P 8 15 12 19 16 15; P 8 9 12 5 16 9" },
            { "sidebar", "R 3 4 18 16 2; L 9 4 9 20" },
            { "inspector", "R 3 4 18 16 2; L 15 4 15 20" },
            { "split", "R 3 5 18 14 2; L 12 5 12 19" },
            { "bookmarkplus", "Z 6 21 18 21 18 3 12 7 6 3; L 12 17 12 11; L 9 14 15 14" },
            { "gallery", "R 3 5 18 14 2; C 8.5 14 1.5; P 21 8 16 13 8 5" },
            { "pause", "L 9 6 9 18; L 15 6 15 18" },
            { "play", "Z 8 5 19 12 8 19" },
            { "move", "L 12 3 12 21; L 3 12 21 12; P 9 6 12 3 15 6; P 9 18 12 21 15 18; P 6 9 3 12 6 15; P 18 9 21 12 18 15" },
            { "hold", "C 12 12 3; C 12 12 7.5" },
            { "tap", "D 12 12 2.2; C 12 12 6" },
            { "settings", "C 12 12 6; C 12 12 2; L 18.6 12 21 12; L 16.67 16.67 18.36 18.36; L 12 18.6 12 21; L 7.33 16.67 5.64 18.36; L 5.4 12 3 12; L 7.33 7.33 5.64 5.64; L 12 5.4 12 3; L 16.67 7.33 18.36 5.64" },
        };

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        static string Spec(string name) {
            if (name == "orbit") return Orbit();
            if (extra.TryGetValue(name, out string s)) return s;
            if (name == "chevd") name = "chevron-down";
            if (name == "chevr") name = "chevron-right";
            if (name == "chevl") name = "chevron-left";
            return LineIconShapes.Icons.TryGetValue(name, out s) ? s : null;
        }

        // Two crossed ellipses (the mockup's orbit icon) as closed polylines.
        static string Orbit() {
            var sb = new StringBuilder();
            foreach (var r in new[] { new Vector2(9f, 4f), new Vector2(4f, 9f) }) {
                sb.Append(sb.Length > 0 ? "; Z" : "Z");
                for (int i = 0; i < 32; i++) {
                    float a = i / 32f * Mathf.PI * 2f;
                    sb.Append(' ').Append((12f + r.x * Mathf.Cos(a)).ToString("0.###", CultureInfo.InvariantCulture));
                    sb.Append(' ').Append((12f + r.y * Mathf.Sin(a)).ToString("0.###", CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        }

        public static Texture2D Get(string name) {
            if (cache.TryGetValue(name, out var tex) && tex != null) return tex;
            string spec = Spec(name);
            if (spec == null) { Debug.LogWarning("[Toolkit] no icon '" + name + "'"); return null; }
            float[] a = LineIconShapes.Rasterise(spec, Size);
            var px = new Color32[Size * Size];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a[i]) * 255f));
            tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "tk-icon-" + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            cache[name] = tex;
            return tex;
        }

        // An icon element (24 pt; class "tk-s20" etc. for other sizes).
        public static VisualElement Icon(string name, string sizeClass = null) {
            var e = new VisualElement { name = "Icon " + name, pickingMode = PickingMode.Ignore };
            e.AddToClassList("tk-icon");
            if (sizeClass != null) e.AddToClassList(sizeClass);
            var tex = Get(name);
            if (tex != null) e.style.backgroundImage = new StyleBackground(tex);
            return e;
        }

        public static void SetIcon(VisualElement iconElement, string name) {
            var tex = Get(name);
            if (tex != null) iconElement.style.backgroundImage = new StyleBackground(tex);
        }
    }
}
