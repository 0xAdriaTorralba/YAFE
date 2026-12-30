using System.Collections.Generic;
using UnityEngine;

namespace YAFE.GPU {

    /// Builds (and caches) 256x1 palette textures from the gradient keys in FractalCatalog.Palettes, and from the
    /// colour tables of the custom palettes (PaletteDefinition.Lut).
    public static class PaletteLibrary {

        public const int Width = 256;

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();
        // Custom palettes: the PaletteDefinition.Version each cached texture holds.
        static readonly Dictionary<string, int> lutVersions = new Dictionary<string, int>();

        public static Texture2D GetTexture(PaletteDefinition palette) {
            Texture2D tex;
            if (palette.Lut != null) return GetLutTexture(palette);
            if (cache.TryGetValue(palette.Name, out tex) && tex != null) return tex;
            tex = NewTexture(palette.Name);
            var pixels = new Color[Width];
            for (int i = 0; i < Width; i++) {
                pixels[i] = Evaluate(palette, i / (float)(Width - 1));
            }
            tex.SetPixels(pixels);
            tex.Apply(false, false);
            cache[palette.Name] = tex;
            return tex;
        }

        static Texture2D NewTexture(string paletteName) {
            var tex = new Texture2D(Width, 1, TextureFormat.RGBA32, false, false);
            tex.name = "YAFE Palette " + paletteName;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontSave;
            return tex;
        }

        /// Custom palette: texel k is Lut[k]. With bilinear filtering and wrap mode Repeat the shader reads the
        /// table as the CPU kernel does (YAFE.Compute.PaletteLut): the colour at the phase (k + 0.5) / 256 is
        /// Lut[k], with interpolation between two texels and from the last texel to the first one.
        /// The texture of a palette name is kept: when the colours change, its pixels change, so every material
        /// that has the texture shows the new colours at once.
        static Texture2D GetLutTexture(PaletteDefinition palette) {
            Texture2D tex;
            bool cached = cache.TryGetValue(palette.Name, out tex) && tex != null;
            int version;
            if (cached && lutVersions.TryGetValue(palette.Name, out version) && version == palette.Version) return tex;
            if (!cached) tex = NewTexture(palette.Name);
            var pixels = new Color32[Width];
            for (int i = 0; i < Width; i++) {
                Color32 c = palette.Lut[i];
                pixels[i] = new Color32(c.r, c.g, c.b, 255);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            cache[palette.Name] = tex;
            lutVersions[palette.Name] = palette.Version;
            return tex;
        }

        /// Linear interpolation between the gradient keys; a custom palette has no keys and gives the nearest colour of its
        /// table. t is clamped to [0, 1].
        public static Color Evaluate(PaletteDefinition palette, float t) {
            t = Mathf.Clamp01(t);
            if (palette.Lut != null) return palette.Lut[Mathf.RoundToInt(t * (palette.Lut.Length - 1))];
            var colors = palette.GradientColors;
            var positions = palette.GradientPositions;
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
