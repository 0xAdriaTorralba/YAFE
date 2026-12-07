using System.Globalization;
using UnityEngine;

namespace YAFE.UI {

    // WCAG 2.x contrast of sRGB colours, and alpha compositing. Used by the design tokens (UIStyle) and their tests.
    public static class ColorMath {

        // Minimum contrast ratios of WCAG 2.x level AA.
        public const float AaText = 4.5f;      // normal text
        public const float AaLargeText = 3f;   // text of 24 px, or 18.66 px in bold, and larger
        public const float AaNonText = 3f;     // icons, focus rings, control edges

        // 0xRRGGBB to a colour.
        public static Color Hex(uint rgb, float alpha = 1f) {
            return new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
        }

        // "#RRGGBB" (or "#RRGGBBAA" with alpha) for rich text and documents.
        public static string ToHex(Color c, bool alpha = false) {
            Color32 c32 = c;
            string s = "#" + c32.r.ToString("X2", CultureInfo.InvariantCulture) + c32.g.ToString("X2", CultureInfo.InvariantCulture)
                       + c32.b.ToString("X2", CultureInfo.InvariantCulture);
            return alpha ? s + c32.a.ToString("X2", CultureInfo.InvariantCulture) : s;
        }

        static float Channel(float c) {
            c = Mathf.Clamp01(c);
            return c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        // Relative luminance (0 black .. 1 white).
        public static float Luminance(Color c) {
            return 0.2126f * Channel(c.r) + 0.7152f * Channel(c.g) + 0.0722f * Channel(c.b);
        }

        // The colour seen when 'top' (with its alpha) is drawn over an opaque 'bottom'.
        public static Color Over(Color top, Color bottom) {
            float a = Mathf.Clamp01(top.a);
            return new Color(top.r * a + bottom.r * (1f - a), top.g * a + bottom.g * (1f - a), top.b * a + bottom.b * (1f - a), 1f);
        }

        // Contrast ratio (1 .. 21) of a foreground, composited over an opaque background, against that background.
        public static float Contrast(Color foreground, Color background) {
            Color bg = new Color(background.r, background.g, background.b, 1f);
            float l1 = Luminance(Over(foreground, bg)), l2 = Luminance(bg);
            if (l1 < l2) { float t = l1; l1 = l2; l2 = t; }
            return (l1 + 0.05f) / (l2 + 0.05f);
        }
    }
}
