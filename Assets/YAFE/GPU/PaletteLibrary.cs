using System.Collections.Generic;
using UnityEngine;

namespace YAFE.GPU {

    /// Builds (and caches) 256x1 palette textures from the gradient keys in FractalCatalog.Palettes.
    public static class PaletteLibrary {

        public const int Width = 256;

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        public static Texture2D GetTexture(PaletteDefinition palette) {
            Texture2D tex;
            if (cache.TryGetValue(palette.Name, out tex) && tex != null) return tex;
            tex = new Texture2D(Width, 1, TextureFormat.RGBA32, false, false);
            tex.name = "YAFE Palette " + palette.Name;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontSave;
            var pixels = new Color[Width];
            for (int i = 0; i < Width; i++) {
                pixels[i] = Evaluate(palette, i / (float)(Width - 1));
            }
            tex.SetPixels(pixels);
            tex.Apply(false, false);
            cache[palette.Name] = tex;
            return tex;
        }

        /// Linear interpolation between the gradient keys; t is clamped to [0, 1].
        public static Color Evaluate(PaletteDefinition palette, float t) {
            var colors = palette.GradientColors;
            var positions = palette.GradientPositions;
            t = Mathf.Clamp01(t);
            if (t <= positions[0]) return colors[0];
            for (int k = 1; k < positions.Length; k++) {
                if (t <= positions[k]) {
                    float span = positions[k] - positions[k - 1];
                    float u = span > 0f ? (t - positions[k - 1]) / span : 0f;
                    return Color.Lerp(colors[k - 1], colors[k], u);
                }
            }
            return colors[colors.Length - 1];
        }

        /// The iq cosine palette, evaluated on the CPU (used by tests and previews).
        public static Color EvaluateCosine(PaletteDefinition p, float t) {
            const float tau = 6.28318530718f;
            return new Color(
                p.CosA.x + p.CosB.x * Mathf.Cos(tau * (p.CosC.x * t + p.CosD.x)),
                p.CosA.y + p.CosB.y * Mathf.Cos(tau * (p.CosC.y * t + p.CosD.y)),
                p.CosA.z + p.CosB.z * Mathf.Cos(tau * (p.CosC.z * t + p.CosD.z)),
                1f);
        }
    }
}
