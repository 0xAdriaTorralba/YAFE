using System;

namespace YAFE.Compute {

    /// <summary>Orbit-density images of the 2D Mandelbrot view (Buddhabrot family).</summary>
    public enum BuddhabrotMode {
        /// <summary>No orbit image: the view shows the escape-time image (FractalKernel).</summary>
        None = 0,
        /// <summary>Density of the orbits of the points c that escape.</summary>
        Buddhabrot = 1,
        /// <summary>Density of the orbits of the points c that do not escape within the iteration limit.</summary>
        AntiBuddhabrot = 2,
        /// <summary>Buddhabrot with three iteration limits, shown as red, green and blue.</summary>
        Nebulabrot = 3
    }

    /// <summary>Names of the modes. The texts are the entries of the "Rendering Algorithm" dropdown.</summary>
    public static class BuddhabrotModes {

        /// <summary>Dropdown texts, in mode order (index 0 = <see cref="BuddhabrotMode.Buddhabrot"/>).</summary>
        public static readonly string[] Names = { "Buddhabrot", "Anti-Buddhabrot", "Nebulabrot" };

        /// <summary>The mode of a dropdown text; <see cref="BuddhabrotMode.None"/> for every other text.</summary>
        public static BuddhabrotMode FromName(string name) {
            if (name != null) {
                for (int k = 0; k < Names.Length; k++) {
                    if (string.Equals(Names[k], name, StringComparison.Ordinal)) return (BuddhabrotMode)(k + 1);
                }
            }
            return BuddhabrotMode.None;
        }

        public static string NameOf(BuddhabrotMode mode) {
            int k = (int)mode - 1;
            return k >= 0 && k < Names.Length ? Names[k] : null;
        }

        /// <summary>Number of colour channels of the histogram: 3 for the Nebulabrot, else 1.</summary>
        public static int ChannelsOf(BuddhabrotMode mode) {
            return mode == BuddhabrotMode.Nebulabrot ? 3 : 1;
        }

        /// <summary>Shortest iteration limit of a Nebulabrot channel (see <see cref="Limits"/>).</summary>
        public const int MinNebulabrotLimit = 20;

        /// <summary>
        /// Iteration limits of the channels. Buddhabrot and Anti-Buddhabrot: the iteration limit. Nebulabrot: the
        /// limit (red), a tenth of it (green) and a hundredth of it (blue), the classic 5000/500/50 ratios, with two
        /// lower bounds: blue counts orbits of at least <see cref="MinNebulabrotLimit"/> iterations, and green is at
        /// least the geometric mean of red and blue. Orbits that escape within a few iterations make no figure, only
        /// a halo that fills the escape radius; each channel is scaled to its own reference level, so a 5-iteration
        /// channel would show that halo as a bright disk. The default 100 iterations give 100/45/20; 5000 gives
        /// 5000/500/50. The limits never increase from one channel to the next and never exceed the iteration limit.
        /// </summary>
        public static int[] Limits(BuddhabrotMode mode, int maxIters) {
            maxIters = Math.Max(1, maxIters);
            if (mode != BuddhabrotMode.Nebulabrot) return new[] { maxIters };
            int blue = Math.Min(maxIters, Math.Max(MinNebulabrotLimit, maxIters / 100));
            int mean = (int)Math.Round(Math.Sqrt((double)maxIters * blue));
            int green = Math.Min(maxIters, Math.Max(maxIters / 10, mean));
            return new[] { maxIters, green, Math.Min(green, blue) };
        }
    }

    /// <summary>
    /// Immutable description of one orbit accumulation. The view uses the pixel mapping of <see cref="KernelParams"/>:
    /// pixel (px, py) covers x in [X0 + px / ScaleX, X0 + (px + 1) / ScaleX), row py = 0 at the bottom. Sample points c
    /// come from a rectangle of the plane (the domain); for a map that commutes with complex conjugation only its
    /// upper half is sampled and every orbit point is also counted at its mirror image (<see cref="Mirror"/>).
    /// The JS Web Worker port (Assets/Plugins/WebGL/YAFEBuddhabrotWorkers.jslib) reads <see cref="ToArray"/>.
    /// </summary>
    public readonly struct BuddhabrotParams {
        public readonly int Width;
        public readonly int Height;
        /// <summary>Plane coordinates of the left and bottom edge of the image.</summary>
        public readonly double X0;
        public readonly double Y0;
        /// <summary>Pixels per plane unit.</summary>
        public readonly double ScaleX;
        public readonly double ScaleY;
        public readonly int MaxIters;
        /// <summary>Squared escape radius. An orbit point counts while |z|^2 is below it.</summary>
        public readonly double Bailout2;
        public readonly int Degree;
        public readonly FractalFamily Family;
        public readonly BuddhabrotMode Mode;
        public readonly int Channels;
        /// <summary>Iteration limit of channel 0, 1 and 2 (unused channels repeat the last limit).</summary>
        public readonly int Limit0;
        public readonly int Limit1;
        public readonly int Limit2;
        /// <summary>Rectangle of the sample points c.</summary>
        public readonly double DomainX;
        public readonly double DomainY;
        public readonly double DomainWidth;
        public readonly double DomainHeight;
        public readonly bool Mirror;
        /// <summary>Points of the main cardioid and the period-2 bulb are not iterated (escaping modes of z^2 + c).</summary>
        public readonly bool SkipCardioid;
        public readonly uint Seed;
        /// <summary>Grid of the importance table over the domain.</summary>
        public readonly int CellsX;
        public readonly int CellsY;

        /// <summary>Number of doubles in <see cref="ToArray"/>. The jslib reads the same layout.</summary>
        public const int PackedLength = 24;
        /// <summary>Columns of the importance grid.</summary>
        public const int GridColumns = 128;

        public BuddhabrotParams(int width, int height, double x0, double y0, double scaleX, double scaleY,
                                int maxIters, double bailout, int degree, FractalFamily family, BuddhabrotMode mode,
                                uint seed) {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
            if (mode == BuddhabrotMode.None) throw new ArgumentException("No orbit mode.", nameof(mode));
            Width = width;
            Height = height;
            X0 = x0;
            Y0 = y0;
            ScaleX = scaleX;
            ScaleY = scaleY;
            MaxIters = Math.Max(1, maxIters);
            double r = double.IsNaN(bailout) ? 2.0 : Math.Max(2.0, bailout);
            Bailout2 = r * r;
            Degree = Math.Max(1, degree);
            Family = family;
            Mode = mode;
            Channels = BuddhabrotModes.ChannelsOf(mode);
            int[] limits = BuddhabrotModes.Limits(mode, MaxIters);
            Limit0 = limits[0];
            Limit1 = limits[Math.Min(1, limits.Length - 1)];
            Limit2 = limits[Math.Min(2, limits.Length - 1)];
            // Conjugate symmetry: z^d + c, conj(z)^d + c and the Celtic map commute with conjugation; the Burning
            // Ship does not.
            Mirror = family != FractalFamily.BurningShip;
            bool quadratic = family == FractalFamily.Polynomial && Degree == 2;
            SkipCardioid = quadratic && mode != BuddhabrotMode.AntiBuddhabrot;
            // Points that stay bounded lie in the Mandelbrot set, which fits in [-2, 0.5] x [-1.15, 1.15] for z^2 + c.
            // Escaping orbits and the other maps use the square [-2, 2]^2 (every point outside it escapes at once).
            if (mode == BuddhabrotMode.AntiBuddhabrot && quadratic) {
                DomainX = -2.0;
                DomainWidth = 2.5;
                DomainY = Mirror ? 0.0 : -1.15;
                DomainHeight = Mirror ? 1.15 : 2.3;
            } else {
                DomainX = -2.0;
                DomainWidth = 4.0;
                DomainY = Mirror ? 0.0 : -2.0;
                DomainHeight = Mirror ? 2.0 : 4.0;
            }
            Seed = seed;
            CellsX = GridColumns;
            CellsY = Math.Max(1, (int)Math.Round(GridColumns * DomainHeight / DomainWidth));
        }

        /// <summary>Accumulation for the view of an escape-time render (same image size and pixel mapping).</summary>
        public static BuddhabrotParams FromKernel(in KernelParams k, BuddhabrotMode mode, uint seed) {
            return new BuddhabrotParams(k.Width, k.Height, k.XMin + k.PanX, k.YMin + k.PanY,
                                        k.Width / k.ViewWidth, k.Height / k.ViewHeight,
                                        k.MaxIters, k.Threshold, k.Degree, k.Family, mode, seed);
        }

        public int Pixels { get { return Width * Height; } }

        /// <summary>Length of a histogram: Pixels * Channels floats, channels of one pixel next to each other.</summary>
        public int HistogramLength { get { return Width * Height * Channels; } }

        public int Cells { get { return CellsX * CellsY; } }

        public int Limit(int channel) {
            return channel <= 0 ? Limit0 : channel == 1 ? Limit1 : Limit2;
        }

        /// <summary>True when both accumulations count the same orbits into the same pixels.</summary>
        public bool SameAs(in BuddhabrotParams o) {
            return Width == o.Width && Height == o.Height && X0 == o.X0 && Y0 == o.Y0 && ScaleX == o.ScaleX
                && ScaleY == o.ScaleY && MaxIters == o.MaxIters && Bailout2 == o.Bailout2 && Degree == o.Degree
                && Family == o.Family && Mode == o.Mode && Seed == o.Seed;
        }

        /// <summary>Packed layout shared with Assets/Plugins/WebGL/YAFEBuddhabrotWorkers.jslib.</summary>
        public double[] ToArray() {
            return new double[] {
                Width, Height, X0, Y0, ScaleX, ScaleY, MaxIters, Bailout2, Degree, (int)Family, (int)Mode, Channels,
                Limit0, Limit1, Limit2, DomainX, DomainY, DomainWidth, DomainHeight, Mirror ? 1 : 0, SkipCardioid ? 1 : 0,
                Seed, CellsX, CellsY
            };
        }
    }
}
