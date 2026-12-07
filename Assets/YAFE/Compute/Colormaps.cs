using System;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.Compute {

    /// <summary>
    /// A custom palette as the renderers use it: the 256 colours of one cycle. Entry k is the colour at the phase
    /// (k + 0.5) / 256; between two entries the colour is interpolated, and entry 255 continues with entry 0.
    /// A 256 x 1 texture with bilinear filtering and wrap mode Repeat gives the same colours, so the CPU kernel,
    /// the JS Web Worker kernel (YAFEFractalWorkers.jslib, shadeLut) and the GPU palette texture agree.
    /// The object is read-only after construction, so worker threads share it.
    /// </summary>
    public sealed class PaletteLut {

        public const int Size = 256;

        /// <summary>
        /// Colormap index of this table (Colormaps.CustomBase or more). No other table of the session has the
        /// same index, so the index in KernelParams.Colormap identifies the colours of a render.
        /// </summary>
        public readonly int Index;

        private readonly Color32[] colors;
        private readonly byte[] rgba;

        internal PaletteLut(int index, Color32[] source) {
            Index = index;
            colors = new Color32[Size];
            rgba = new byte[Size * 4];
            for (int k = 0; k < Size; k++) {
                Color32 c = source[k];
                colors[k] = new Color32(c.r, c.g, c.b, 255);
                rgba[4 * k] = c.r;
                rgba[4 * k + 1] = c.g;
                rgba[4 * k + 2] = c.b;
                rgba[4 * k + 3] = 255;
            }
        }

        public Color32 this[int k] { get { return colors[k]; } }

        /// <summary>The colours as RGBA bytes (1024), the layout the Web Workers read. Do not change the array.</summary>
        public byte[] Rgba { get { return rgba; } }

        public Color32[] ToArray() { return (Color32[]) colors.Clone(); }

        public bool HasColors(Color32[] other) {
            if (other == null || other.Length != Size) return false;
            for (int k = 0; k < Size; k++) {
                if (colors[k].r != other[k].r || colors[k].g != other[k].g || colors[k].b != other[k].b) return false;
            }
            return true;
        }

        /// <summary>
        /// Colour for the continuous count of the iterations before the escape. This is the count of the GPU
        /// shaders (yafe_smoothIter): FractalKernel.PaletteCount gives it for a kernel result. The same palette then
        /// gives the same picture on the CPU page and on the GPU page (GPU palette density
        /// Colormaps.CustomDensity, offset 0). Keep in sync with shadeLut in YAFEFractalWorkers.jslib.
        /// </summary>
        public Color32 Shade(double count) {
            return ShadeTable(colors, count);
        }

        /// <summary>
        /// <see cref="Shade"/> for any table of <see cref="Size"/> colours, also one that is not registered (the
        /// preview of the palette editor uses it for a palette that is not saved yet).
        /// </summary>
        public static Color32 ShadeTable(Color32[] table, double count) {
            double t = count * Colormaps.CustomDensity;
            t -= Math.Floor(t);
            if (!(t >= 0.0) || t >= 1.0) t = 0.0;   // NaN, infinity and the rounding case t == 1
            double x = t * 256.0 - 0.5;
            double fl = Math.Floor(x);
            double f = x - fl;
            int i0 = ((int) fl) & 255;              // fl is -1 .. 255; -1 is entry 255
            int i1 = (i0 + 1) & 255;
            Color32 a = table[i0], b = table[i1];
            return new Color32((byte) Math.Floor(a.r + (b.r - a.r) * f + 0.5),
                               (byte) Math.Floor(a.g + (b.g - a.g) * f + 0.5),
                               (byte) Math.Floor(a.b + (b.b - a.b) * f + 0.5), 255);
        }
    }

    /// <summary>
    /// Colormaps for the CPU renderer. The legacy maps (index 0-4) keep the names and formulas of the
    /// original MandelbrotCPU.PickColor, computed in double precision. The smooth maps (index 5+) use
    /// the continuous iteration count. The JS Web Worker kernel (YAFEFractalWorkers.jslib) ports the
    /// same formulas; keep both files in sync.
    ///
    /// Custom palettes (the colour palette editor) are tables of 256 colours (<see cref="PaletteLut"/>). They are
    /// registered with <see cref="SetCustomPalettes"/> and selected by name like the built-in maps. Their colormap
    /// index is <see cref="CustomBase"/> or more and changes when the colours change.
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

        /// <summary>First colormap index of the custom palettes.</summary>
        public const int CustomBase = 1000;

        /// <summary>
        /// Palette cycles per iteration for the custom palettes. Same value as the default palette density of the
        /// GPU page (Fractal2DSettings.paletteScale), so both pages draw a custom palette the same.
        /// </summary>
        public const double CustomDensity = 0.03;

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

        // ---------------------------------------------------------------- custom palettes

        private sealed class CustomSet {
            public readonly string[] Names;
            public readonly PaletteLut[] Luts;
            public CustomSet(string[] names, PaletteLut[] luts) { Names = names; Luts = luts; }
        }

        private static readonly object customLock = new object();
        private static volatile CustomSet custom = new CustomSet(new string[0], new PaletteLut[0]);
        private static int customSerial;
        // Every table made in this session, by index, for as long as something still uses it: a render or an
        // export that holds a KernelParams of an older palette version still finds its table.
        private static readonly Dictionary<int, WeakReference<PaletteLut>> customByIndex =
            new Dictionary<int, WeakReference<PaletteLut>>();

        /// <summary>
        /// Replaces the list of custom palettes. Each table has PaletteLut.Size colours. A palette whose colours
        /// did not change keeps its table and its index, so a render with that palette stays valid.
        /// Names equal to a built-in name are ignored (the built-in map wins in <see cref="IndexOf"/>).
        /// </summary>
        public static void SetCustomPalettes(IList<string> names, IList<Color32[]> tables) {
            int n = names != null ? names.Count : 0;
            if (n != (tables != null ? tables.Count : 0)) throw new ArgumentException("One table for each name.", nameof(tables));
            lock (customLock) {
                CustomSet old = custom;
                var newNames = new List<string>(n);
                var newLuts = new List<PaletteLut>(n);
                for (int k = 0; k < n; k++) {
                    string name = names[k];
                    Color32[] table = tables[k];
                    if (string.IsNullOrEmpty(name) || table == null || table.Length != PaletteLut.Size) {
                        throw new ArgumentException("Palette " + k + " needs a name and " + PaletteLut.Size + " colours.", nameof(tables));
                    }
                    if (newNames.Contains(name)) throw new ArgumentException("Palette name used two times: " + name, nameof(names));
                    PaletteLut lut = null;
                    for (int j = 0; j < old.Luts.Length && lut == null; j++) {
                        if (string.Equals(old.Names[j], name, StringComparison.Ordinal) && old.Luts[j].HasColors(table)) lut = old.Luts[j];
                    }
                    for (int j = 0; j < old.Luts.Length && lut == null; j++) {
                        if (old.Luts[j].HasColors(table)) lut = old.Luts[j];   // renamed palette
                    }
                    if (lut == null) {
                        lut = new PaletteLut(CustomBase + customSerial++, table);
                        customByIndex[lut.Index] = new WeakReference<PaletteLut>(lut);
                    }
                    newNames.Add(name);
                    newLuts.Add(lut);
                }
                if (customByIndex.Count > 256 + n) {
                    var dead = new List<int>();
                    foreach (var pair in customByIndex) {
                        PaletteLut alive;
                        if (!pair.Value.TryGetTarget(out alive)) dead.Add(pair.Key);
                    }
                    foreach (int index in dead) customByIndex.Remove(index);
                }
                custom = new CustomSet(newNames.ToArray(), newLuts.ToArray());
            }
        }

        /// <summary>Names of the custom palettes, in the order of <see cref="SetCustomPalettes"/>.</summary>
        public static string[] CustomNames() {
            return (string[]) custom.Names.Clone();
        }

        /// <summary>Built-in names followed by the custom palette names: the options of the colormap choice.</summary>
        public static List<string> AllNames() {
            var all = new List<string>(Names);
            foreach (string name in custom.Names) {
                if (!all.Contains(name)) all.Add(name);
            }
            return all;
        }

        public static bool IsCustom(int colormap) {
            return colormap >= CustomBase;
        }

        /// <summary>The table of a custom colormap index, or null (built-in index, or a table no longer in use).</summary>
        public static PaletteLut CustomLut(int colormap) {
            if (colormap < CustomBase) return null;
            CustomSet set = custom;
            for (int k = 0; k < set.Luts.Length; k++) {
                if (set.Luts[k].Index == colormap) return set.Luts[k];
            }
            lock (customLock) {
                WeakReference<PaletteLut> reference;
                PaletteLut lut;
                return customByIndex.TryGetValue(colormap, out reference) && reference.TryGetTarget(out lut) ? lut : null;
            }
        }

        /// <summary>The current table of a custom palette name, or null.</summary>
        public static PaletteLut CustomLut(string name) {
            CustomSet set = custom;
            for (int k = 0; k < set.Names.Length; k++) {
                if (string.Equals(set.Names[k], name, StringComparison.Ordinal)) return set.Luts[k];
            }
            return null;
        }

        /// <summary>
        /// Returns the index for a UI name; unknown names map to Sin (the old default branch). A custom palette
        /// gives the index of its current table (<see cref="CustomBase"/> or more).
        /// </summary>
        public static int IndexOf(string name) {
            if (name != null) {
                for (int k = 0; k < Names.Length; k++) {
                    if (string.Equals(Names[k], name, StringComparison.Ordinal)) return k;
                }
                PaletteLut lut = CustomLut(name);
                if (lut != null) return lut.Index;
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

        /// <summary>
        /// Colour of a pixel that escaped after <paramref name="iter"/> iterations. For a custom palette index,
        /// mu is the count of the escape-time algorithm (see FractalKernel.PaletteCount).
        /// </summary>
        /// <param name="mu">Continuous iteration count; equals iter when smooth colouring is off.</param>
        public static Color32 Escaped(int colormap, int iter, double mu, int maxIters) {
            if (colormap >= CustomBase) {
                // The kernel does not come here: KernelParams holds the table (FractalKernel.Shade).
                PaletteLut lut = CustomLut(colormap);
                return lut != null ? lut.Shade(mu - 1.0) : Escaped(Sin, iter, mu, maxIters);
            }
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
