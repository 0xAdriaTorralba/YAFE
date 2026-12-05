using System;
using UnityEngine;

namespace YAFE.Compute {

    /// <summary>
    /// Colormaps for the CPU renderer. The legacy maps (index 0-4) keep the names and formulas of the
    /// original MandelbrotCPU.PickColor, computed in double precision. The smooth maps (index 5+) use
    /// the continuous iteration count. The JS Web Worker kernel (YAFEFractalWorkers.jslib) ports the
    /// same formulas; keep both files in sync.
    /// </summary>
    public static class Colormaps {

        public const int Sin = 0;
        public const int Cos = 1;
        public const int Tan = 2;
        public const int Gradient = 3;
        public const int BlackAndWhite = 4;
        public const int UltraFractal = 5;
        public const int Fire = 6;
        public const int Ocean = 7;
        public const int GrayscaleSmooth = 8;

        public static readonly string[] Names = {
            "Colormap 1 (Sin)",
            "Colormap 2 (Cos)",
            "Colormap 3 (Tan)",
            "Gradient",
            "Black and White",
            "Ultra Fractal",
            "Fire",
            "Ocean",
            "Grayscale smooth"
        };

        public static readonly Color32 Black = new Color32(0, 0, 0, 255);
        /// <summary>Henriksen: no escape and no periodic orbit found within maxIters.</summary>
        public static readonly Color32 HenriksenUnknown = new Color32(184, 28, 74, 255);

        private static readonly Color32[] gradientTable = BuildGradientTable();

        // Gradient stops: position, r, g, b (0-255).
        private static readonly double[] ultraStops = {
            0.0,    0,   7, 100,
            0.16,  32, 107, 203,
            0.42, 237, 255, 255,
            0.6425, 255, 170, 0,
            0.8575, 0,   2,   0,
            1.0,    0,   7, 100
        };
        private static readonly double[] fireStops = {
            0.0,   0,   0,   0,
            0.35, 170,  20,   0,
            0.6,  255, 120,   0,
            0.85, 255, 230,  60,
            1.0,  255, 255, 255
        };
        private static readonly double[] oceanStops = {
            0.0,   0,  15,  50,
            0.3,   0,  90, 170,
            0.6,  60, 200, 220,
            0.8, 230, 250, 255,
            1.0,   0,  15,  50
        };

        /// <summary>Returns the index for a UI name; unknown names map to Sin (the old default branch).</summary>
        public static int IndexOf(string name) {
            if (name != null) {
                for (int k = 0; k < Names.Length; k++) {
                    if (string.Equals(Names[k], name, StringComparison.Ordinal)) return k;
                }
            }
            return Sin;
        }

        public static bool IsSmooth(int colormap) {
            return colormap >= UltraFractal;
        }

        public static byte ToByte(double v) {
            if (!(v > 0.0)) return 0;   // also maps NaN to 0
            if (v >= 1.0) return 255;
            return (byte) Math.Floor(v * 255.0 + 0.5);
        }

        /// <summary>Colour of a pixel that escaped after <paramref name="iter"/> iterations.</summary>
        /// <param name="mu">Continuous iteration count; equals iter when smooth colouring is off.</param>
        public static Color32 Escaped(int colormap, int iter, double mu, int maxIters) {
            double i = iter;
            switch (colormap) {
                case Sin:
                    return new Color32(ToByte(Math.Sin(i / 4.0) / 4.0 + 0.75), ToByte(Math.Sin(i / 5.0) / 4.0 + 0.75), ToByte(Math.Sin(i / 7.0) / 4.0 + 0.75), 255);
                case Cos:
                    return new Color32(ToByte(Math.Cos(i / 4.0) / 4.0 + 0.75), ToByte(Math.Cos(i / 5.0) / 4.0 + 0.75), ToByte(Math.Cos(i / 7.0) / 4.0 + 0.75), 255);
                case Tan:
                    return new Color32(ToByte(Math.Tan(i / 4.0) / 4.0 + 0.75), ToByte(Math.Tan(i / 5.0) / 4.0 + 0.75), ToByte(Math.Tan(i / 7.0) / 4.0 + 0.75), 255);
                case Gradient: {
                    int idx = (int) (255.0 * i / maxIters);
                    if (idx < 0) idx = 0;
                    if (idx > 255) idx = 255;
                    return gradientTable[idx];
                }
                case BlackAndWhite:
                    return new Color32(255, 255, 255, 255);
                case UltraFractal:
                    return Stops(ultraStops, Frac(mu * 0.025));
                case Fire:
                    return Stops(fireStops, 1.0 - Math.Exp(-mu / 20.0));
                case Ocean:
                    return Stops(oceanStops, Frac(mu * 0.03));
                case GrayscaleSmooth: {
                    byte g = ToByte(1.0 - Math.Exp(-mu / 30.0));
                    return new Color32(g, g, g, 255);
                }
                default:
                    return Escaped(Sin, iter, mu, maxIters);
            }
        }

        /// <summary>
        /// Colour of a pixel that reached maxIters in escape-time mode. Matches the old PickColor(maxIters):
        /// black for every legacy map (Gradient index 255 is black too).
        /// </summary>
        public static Color32 Interior(int colormap) {
            return Black;
        }

        private static double Frac(double v) {
            return v - Math.Floor(v);
        }

        private static Color32 Stops(double[] s, double t) {
            if (!(t > 0.0)) t = 0.0;
            if (t > 1.0) t = 1.0;
            int n = s.Length / 4;
            for (int k = 0; k < n - 1; k++) {
                double p0 = s[4 * k], p1 = s[4 * (k + 1)];
                if (t <= p1 || k == n - 2) {
                    double f = p1 > p0 ? (t - p0) / (p1 - p0) : 0.0;
                    double r = s[4 * k + 1] + (s[4 * k + 5] - s[4 * k + 1]) * f;
                    double g = s[4 * k + 2] + (s[4 * k + 6] - s[4 * k + 2]) * f;
                    double b = s[4 * k + 3] + (s[4 * k + 7] - s[4 * k + 3]) * f;
                    return new Color32(ToByte(r / 255.0), ToByte(g / 255.0), ToByte(b / 255.0), 255);
                }
            }
            return Black;
        }

        /// <summary>Same table as the old MandelbrotCPU.Start(): HSV(i/256, 1, 1) for i &lt; 255, black at 255.</summary>
        private static Color32[] BuildGradientTable() {
            Color32[] t = new Color32[256];
            for (int k = 0; k < 255; k++) {
                double r, g, b;
                HueToRgb(k / 256.0, out r, out g, out b);
                t[k] = new Color32(ToByte(r), ToByte(g), ToByte(b), 255);
            }
            t[255] = Black;
            return t;
        }

        /// <summary>HSV to RGB with S = V = 1 (equivalent to Color.HSVToRGB(h, 1, 1)).</summary>
        public static void HueToRgb(double h, out double r, out double g, out double b) {
            double h6 = h * 6.0;
            int sector = (int) Math.Floor(h6);
            double f = h6 - sector;
            double q = 1.0 - f;
            switch (((sector % 6) + 6) % 6) {
                case 0: r = 1; g = f; b = 0; break;
                case 1: r = q; g = 1; b = 0; break;
                case 2: r = 0; g = 1; b = f; break;
                case 3: r = 0; g = q; b = 1; break;
                case 4: r = f; g = 0; b = 1; break;
                default: r = 1; g = 0; b = q; break;
            }
        }
    }
}
