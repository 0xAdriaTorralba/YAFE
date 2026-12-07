using System;

namespace YAFE.Compute {

    /// <summary>Iteration formula. Every family has a Mandelbrot (c = pixel) and a Julia (z0 = pixel) variant.</summary>
    public enum FractalFamily {
        Polynomial = 0,   // z^d + c
        BurningShip = 1,  // (|Re z| + i|Im z|)^d + c
        Tricorn = 2,      // conj(z)^d + c  (Mandelbar)
        Celtic = 3        // w = z^d; Re w = |Re w|; w + c
    }

    public enum FractalAlgorithm {
        Escape = 0,
        Henriksen = 1     // periodic-orbit detection; only defined for the Polynomial family
    }

    /// <summary>
    /// Immutable description of one render. All viewport state lives here, so worker threads never
    /// read or write shared mutable fields. The pixel (px, py) maps to
    /// x = XMin + (px / Width) * ViewWidth + PanX (same formula as the original Fractal.GetViewPortX).
    /// Row py = 0 is the bottom row, as in Texture2D.
    /// </summary>
    public readonly struct KernelParams {
        public readonly int Width;
        public readonly int Height;
        public readonly double XMin;
        public readonly double YMin;
        public readonly double ViewWidth;
        public readonly double ViewHeight;
        public readonly double PanX;
        public readonly double PanY;
        public readonly int MaxIters;
        public readonly double Threshold;
        public readonly int Degree;
        public readonly int Detail;
        public readonly FractalFamily Family;
        public readonly FractalAlgorithm Algorithm;
        public readonly bool Julia;
        public readonly double CRe;
        public readonly double CIm;
        public readonly int Colormap;
        public readonly bool Smooth;
        /// <summary>
        /// Colours of a custom palette (Colormap is Colormaps.CustomBase or more), else null. The constructor
        /// takes the table from the colormap index, so a copy made with the public constructor (the export does
        /// that) keeps the palette. The table is not part of <see cref="ToArray"/>: WebWorkerRenderer sends it.
        /// </summary>
        public readonly PaletteLut Lut;

        /// <summary>Number of doubles in <see cref="ToArray"/>. The jslib reads the same layout.</summary>
        public const int PackedLength = 19;

        public KernelParams(int width, int height, double xmin, double ymin, double viewWidth, double viewHeight,
                            double panX, double panY, int maxIters, double threshold, int degree, int detail,
                            FractalFamily family, FractalAlgorithm algorithm, bool julia, double cRe, double cIm,
                            int colormap, bool smooth) {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
            Width = width;
            Height = height;
            XMin = xmin;
            YMin = ymin;
            ViewWidth = viewWidth;
            ViewHeight = viewHeight;
            PanX = panX;
            PanY = panY;
            MaxIters = Math.Max(1, maxIters);
            Threshold = threshold;
            Degree = Math.Max(1, degree);
            Detail = Math.Max(1, detail);
            Family = family;
            Algorithm = algorithm;
            Julia = julia;
            CRe = cRe;
            CIm = cIm;
            Colormap = colormap;
            Smooth = smooth;
            Lut = Colormaps.CustomLut(colormap);
        }

        /// <summary>
        /// Builds parameters from the half-extents used by the UI (xmax, ymax are half widths, centred on pan).
        /// Applies the aspect-ratio correction with floating-point division and without mutating the inputs.
        /// </summary>
        public static KernelParams FromView(int width, int height, double xmax, double ymax, double panX, double panY,
                                            int maxIters, double threshold, int degree, int detail,
                                            FractalFamily family, FractalAlgorithm algorithm, bool julia,
                                            double cRe, double cIm, int colormap, bool smooth) {
            double ratio = (double) width / height;
            double hx = xmax, hy = ymax;
            if (ratio > 1.0) {
                hx *= ratio;
            } else {
                hy /= ratio;
            }
            return new KernelParams(width, height, -hx, -hy, 2.0 * hx, 2.0 * hy, panX, panY, maxIters, threshold,
                                    degree, detail, family, algorithm, julia, cRe, cIm, colormap, smooth);
        }

        public KernelParams WithSize(int width, int height) {
            return new KernelParams(width, height, XMin, YMin, ViewWidth, ViewHeight, PanX, PanY, MaxIters, Threshold,
                                    Degree, Detail, Family, Algorithm, Julia, CRe, CIm, Colormap, Smooth);
        }

        public KernelParams WithMaxIters(int maxIters) {
            return new KernelParams(Width, Height, XMin, YMin, ViewWidth, ViewHeight, PanX, PanY, maxIters, Threshold,
                                    Degree, Detail, Family, Algorithm, Julia, CRe, CIm, Colormap, Smooth);
        }

        /// <summary>
        /// True when both renders draw the same fractal with the same colours and image size: every parameter
        /// is equal but the view (XMin, YMin, ViewWidth, ViewHeight, PanX, PanY). An image of one render is then
        /// a valid preview of the other. A custom palette gets another colormap index when its colours change, so
        /// the comparison of Colormap covers the palette colours.
        /// </summary>
        public bool SameFractalAs(in KernelParams other) {
            return Width == other.Width && Height == other.Height && MaxIters == other.MaxIters
                && Threshold == other.Threshold && Degree == other.Degree && Detail == other.Detail
                && Family == other.Family && Algorithm == other.Algorithm && Julia == other.Julia
                && CRe == other.CRe && CIm == other.CIm && Colormap == other.Colormap && Smooth == other.Smooth;
        }

        public double PixelX(int px) {
            return XMin + ((double) px / Width) * ViewWidth + PanX;
        }

        public double PixelY(int py) {
            return YMin + ((double) py / Height) * ViewHeight + PanY;
        }

        /// <summary>Packed layout shared with Assets/Plugins/WebGL/YAFEFractalWorkers.jslib.</summary>
        public double[] ToArray() {
            return new double[] {
                Width, Height, XMin, YMin, ViewWidth, ViewHeight, PanX, PanY,
                MaxIters, Threshold, Degree, Detail,
                (int) Family, (int) Algorithm, Julia ? 1 : 0, CRe, CIm, Colormap, Smooth ? 1 : 0
            };
        }
    }
}
