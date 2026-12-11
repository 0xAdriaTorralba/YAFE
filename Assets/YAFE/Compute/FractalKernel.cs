using System;
using UnityEngine;

namespace YAFE.Compute {

    public enum PixelKind {
        Escaped = 0,          // |z| left the bailout radius
        Interior = 1,         // escape-time: reached maxIters
        PeriodicOrbit = 2,    // Henriksen: periodic orbit found (interior)
        Unknown = 3           // Henriksen: neither escape nor orbit within maxIters
    }

    public struct PixelResult {
        public PixelKind Kind;
        public int Iter;
        public double Mu;     // continuous iteration count (equals Iter when smooth colouring is off)
    }

    /// <summary>
    /// Pure CPU fractal kernel. Thread-safe: it reads only its arguments and writes only the destination
    /// range it is given. Port of this math for Web Workers: Assets/Plugins/WebGL/YAFEFractalWorkers.jslib.
    /// </summary>
    public static class FractalKernel {

        /// <summary>Escape radius used by the Henriksen algorithm (same value as the original code).</summary>
        public const double HenriksenBailout = 500.0;
        /// <summary>Minimum escape radius when smooth colouring is on (a large radius makes the count continuous).</summary>
        public const double SmoothBailout = 256.0;

        public static readonly string[] AlgorithmNames = { "Escape Algorithm", "Henriksen Algorithm" };
        public static readonly string[] FamilyNames = { "Polynomial", "Burning Ship", "Tricorn (Mandelbar)", "Celtic" };

        public static FractalAlgorithm AlgorithmFromName(string name) {
            return string.Equals(name, AlgorithmNames[1], StringComparison.Ordinal) ? FractalAlgorithm.Henriksen : FractalAlgorithm.Escape;
        }

        public static FractalFamily FamilyFromName(string name) {
            if (name != null) {
                for (int k = 0; k < FamilyNames.Length; k++) {
                    if (string.Equals(FamilyNames[k], name, StringComparison.Ordinal)) return (FractalFamily) k;
                }
            }
            return FractalFamily.Polynomial;
        }

        /// <summary>True when the Henriksen algorithm is defined for the family (it needs a holomorphic map).</summary>
        public static bool SupportsHenriksen(FractalFamily family) {
            return family == FractalFamily.Polynomial;
        }

        // ---------------------------------------------------------------- complex power

        /// <summary>z^n for integer n &gt;= 0. Degree 2 takes a dedicated fast path.</summary>
        public static void PowInt(double x, double y, int n, out double rx, out double ry) {
            if (n == 2) {
                rx = x * x - y * y;
                ry = 2.0 * x * y;
                return;
            }
            PowGeneric(x, y, n, out rx, out ry);
        }

        /// <summary>z^n by binary exponentiation (no special cases). Used by tests to check the fast path.</summary>
        public static void PowGeneric(double x, double y, int n, out double rx, out double ry) {
            double ax = 1.0, ay = 0.0, bx = x, by = y;
            while (n > 0) {
                if ((n & 1) != 0) {
                    double t = ax * bx - ay * by;
                    ay = ax * by + ay * bx;
                    ax = t;
                }
                n >>= 1;
                if (n > 0) {
                    double t = bx * bx - by * by;
                    by = 2.0 * bx * by;
                    bx = t;
                }
            }
            rx = ax;
            ry = ay;
        }

        /// <summary>One iteration z -> f(z) + c of the given family.</summary>
        public static void Step(FractalFamily family, int degree, ref double x, ref double y, double cx, double cy) {
            double rx, ry;
            switch (family) {
                case FractalFamily.BurningShip:
                    PowInt(Math.Abs(x), Math.Abs(y), degree, out rx, out ry);
                    break;
                case FractalFamily.Tricorn:
                    PowInt(x, -y, degree, out rx, out ry);
                    break;
                case FractalFamily.Celtic:
                    PowInt(x, y, degree, out rx, out ry);
                    rx = Math.Abs(rx);
                    break;
                default:
                    PowInt(x, y, degree, out rx, out ry);
                    break;
            }
            x = rx + cx;
            y = ry + cy;
        }

        // ---------------------------------------------------------------- per pixel

        /// <summary>Evaluates the point (x, y) of the complex plane.</summary>
        public static PixelResult Evaluate(in KernelParams p, double x, double y) {
            if (p.Algorithm == FractalAlgorithm.Henriksen && SupportsHenriksen(p.Family)) {
                return p.Julia ? HenriksenJulia(in p, x, y) : HenriksenMandelbrot(in p, x, y);
            }
            return EscapeTime(in p, x, y);
        }

        public static PixelResult EscapeTime(in KernelParams p, double px, double py) {
            double zx, zy, cx, cy;
            if (p.Julia) {
                zx = px; zy = py; cx = p.CRe; cy = p.CIm;
            } else {
                zx = 0.0; zy = 0.0; cx = px; cy = py;
            }
            double radius = p.Smooth ? Math.Max(p.Threshold, SmoothBailout) : p.Threshold;
            double bail2 = radius * radius;
            int maxIters = p.MaxIters;
            int i = 0;

            if (p.Family == FractalFamily.Polynomial && p.Degree == 2) {
                // Hot path: classic quadratic map, no calls.
                double x2 = zx * zx, y2 = zy * zy;
                while (x2 + y2 < bail2 && i < maxIters) {
                    zy = 2.0 * zx * zy + cy;
                    zx = x2 - y2 + cx;
                    x2 = zx * zx;
                    y2 = zy * zy;
                    i++;
                }
            } else {
                FractalFamily family = p.Family;
                int degree = p.Degree;
                while (zx * zx + zy * zy < bail2 && i < maxIters) {
                    Step(family, degree, ref zx, ref zy, cx, cy);
                    i++;
                }
            }

            PixelResult r;
            r.Iter = i;
            if (i >= maxIters) {
                r.Kind = PixelKind.Interior;
                r.Mu = i;
            } else {
                r.Kind = PixelKind.Escaped;
                r.Mu = p.Smooth ? SmoothCount(i, zx * zx + zy * zy, p.Degree) : i;
            }
            return r;
        }

        /// <summary>Continuous iteration count: i + 1 - log(log|z|) / log(d), clamped at 0.</summary>
        public static double SmoothCount(int i, double r2, int degree) {
            if (degree < 2 || r2 <= 1.0) return i;
            double logZ = 0.5 * Math.Log(r2);
            double mu = i + 1.0 - Math.Log(logZ) / Math.Log(degree);
            return mu < 0.0 ? 0.0 : mu;
        }

        /// <summary>
        /// Henriksen periodic-orbit test for the Mandelbrot set (port of the original
        /// MandelbrotCPU.ComputeConvergenceHenriksenColor): dz = d z^(d-1) dz + 1, z = z^d + c,
        /// orbit found when |z / dz| &lt; viewWidth / detail.
        /// </summary>
        public static PixelResult HenriksenMandelbrot(in KernelParams p, double cx, double cy) {
            double zx = 0.0, zy = 0.0, dzx = 1.0, dzy = 0.0;
            double tol = p.ViewWidth / p.Detail;
            double tol2 = tol * tol;
            double bail2 = HenriksenBailout * HenriksenBailout;
            int d = p.Degree;
            int i = 0;
            PixelResult r;
            while (i < p.MaxIters) {
                double px, py;
                PowInt(zx, zy, d - 1, out px, out py);
                // dz = d * z^(d-1) * dz + 1
                double tx = d * (px * dzx - py * dzy) + 1.0;
                double ty = d * (px * dzy + py * dzx);
                dzx = tx;
                dzy = ty;
                Step(FractalFamily.Polynomial, d, ref zx, ref zy, cx, cy);

                double z2 = zx * zx + zy * zy;
                if (z2 > bail2) {
                    r.Kind = PixelKind.Escaped;
                    r.Iter = i;
                    r.Mu = p.Smooth ? SmoothCount(i, z2, d) : i;
                    return r;
                }
                // |z / dz| < tol  <=>  |z|^2 < tol^2 |dz|^2  (no division)
                if (z2 < tol2 * (dzx * dzx + dzy * dzy)) {
                    r.Kind = PixelKind.PeriodicOrbit;
                    r.Iter = i;
                    r.Mu = i;
                    return r;
                }
                i++;
            }
            r.Kind = PixelKind.Unknown;
            r.Iter = i;
            r.Mu = i;
            return r;
        }

        /// <summary>
        /// Henriksen test for Julia sets (port of the original JuliaCPU.ComputeConvergenceHenriksenColor).
        /// The original skipped i++ when |dz - 1| was tiny, which could loop forever; here i always advances.
        /// An orbit counts as interior only after 5 iterations, as in the original.
        /// </summary>
        public static PixelResult HenriksenJulia(in KernelParams p, double wx, double wy) {
            double zx = wx, zy = wy, dzx = 1.0, dzy = 0.0;
            double cx = p.CRe, cy = p.CIm;
            double tol = p.ViewWidth / p.Detail;
            double bail2 = HenriksenBailout * HenriksenBailout;
            int d = p.Degree;
            int i = 0;
            bool orbit = false;
            PixelResult r;
            while (i < p.MaxIters) {
                double px, py;
                PowInt(zx, zy, d - 1, out px, out py);
                // dz = d * z^(d-1) * dz
                double tx = d * (px * dzx - py * dzy);
                double ty = d * (px * dzy + py * dzx);
                dzx = tx;
                dzy = ty;
                Step(FractalFamily.Polynomial, d, ref zx, ref zy, cx, cy);

                double z2 = zx * zx + zy * zy;
                if (z2 > bail2) {
                    r.Kind = PixelKind.Escaped;
                    r.Iter = i;
                    r.Mu = p.Smooth ? SmoothCount(i, z2, d) : i;
                    return r;
                }
                double ddx = dzx - 1.0, ddy = dzy;
                double den = ddx * ddx + ddy * ddy;
                if (Math.Sqrt(den) > 1e-12) {
                    // epsilon = (w - z) / (dz - 1)
                    double nx = wx - zx, ny = wy - zy;
                    double ex = (nx * ddx + ny * ddy) / den;
                    double ey = (ny * ddx - nx * ddy) / den;
                    if (Math.Abs(ex) < tol && Math.Abs(ey) < tol) {
                        orbit = true;
                        break;
                    }
                }
                i++;
            }
            r.Iter = i;
            r.Mu = i;
            r.Kind = (orbit && i > 5) ? PixelKind.PeriodicOrbit : PixelKind.Unknown;
            return r;
        }

        /// <summary>
        /// Continuous count of the iterations before the escape, for the custom palettes (PaletteLut.Shade). The
        /// escape-time loop counts the iteration that leaves the radius (r.Mu is one more than this count); the
        /// Henriksen loops do not. The GPU shaders give this count for both algorithms, so a custom palette has
        /// the same phase on the CPU page and on the GPU page.
        /// </summary>
        public static double PaletteCount(in KernelParams p, PixelResult r) {
            bool henriksen = p.Algorithm == FractalAlgorithm.Henriksen && SupportsHenriksen(p.Family);
            return r.Mu - (henriksen ? 0.0 : 1.0);
        }

        public static Color32 Shade(in KernelParams p, PixelResult r) {
            switch (r.Kind) {
                case PixelKind.Escaped:
                    // Custom palette: the table is in the parameters. Built-in maps: formulas of Colormaps.
                    return p.Lut != null ? p.Lut.Shade(PaletteCount(in p, r)) : Colormaps.Escaped(p.Colormap, r.Iter, r.Mu, p.MaxIters);
                case PixelKind.Interior:
                    return Colormaps.Interior(p.Colormap);
                case PixelKind.PeriodicOrbit:
                    return Colormaps.Black;
                default:
                    return Colormaps.HenriksenUnknown;
            }
        }

        // ---------------------------------------------------------------- rows

        /// <summary>Renders one row (row 0 = bottom) into dst[row * Width .. row * Width + Width - 1].</summary>
        public static void RenderRow(in KernelParams p, int row, Color32[] dst) {
            double y = p.PixelY(row);
            int offset = row * p.Width;
            for (int px = 0; px < p.Width; px++) {
                PixelResult r = Evaluate(in p, p.PixelX(px), y);
                dst[offset + px] = Shade(in p, r);
            }
        }

        /// <summary>Renders rows [rowStart, rowEnd) into dst (full-image buffer of Width * Height pixels).</summary>
        public static void RenderRows(in KernelParams p, int rowStart, int rowEnd, Color32[] dst) {
            for (int row = rowStart; row < rowEnd; row++) {
                RenderRow(in p, row, dst);
            }
        }

        /// <summary>Renders the full image on the calling thread.</summary>
        public static Color32[] Render(in KernelParams p) {
            Color32[] dst = new Color32[p.Width * p.Height];
            RenderRows(in p, 0, p.Height, dst);
            return dst;
        }

        // ---------------------------------------------------------------- progressive passes

        /// <summary>
        /// Renders one sample row of a progressive pass (see <see cref="ProgressivePlan"/>) into the full-image
        /// buffer: evaluates the pixels (i * step, sampleRow * step) that the pass with <paramref name="prevStep"/>
        /// did not evaluate (prevStep 0 = no earlier pass) and paints each one as its block of step x step pixels.
        /// A pixel is evaluated with the same calls as <see cref="RenderRow"/>, so its colour is the same.
        /// Sample rows of one pass paint disjoint pixel rows, so different threads can render them at once.
        /// Returns the number of pixels evaluated.
        /// </summary>
        public static int RenderPassRow(in KernelParams p, int step, int prevStep, int sampleRow, Color32[] dst) {
            int width = p.Width;
            if (step == 1 && prevStep == 0) {
                RenderRow(in p, sampleRow, dst);
                return width;
            }
            int py = sampleRow * step;
            double y = p.PixelY(py);
            bool rowHasOldSamples = prevStep != 0 && py % prevStep == 0;
            int evaluated = 0;
            if (step == 1) {
                // Last pass: every block is one pixel.
                int offset = py * width;
                for (int px = 0; px < width; px++) {
                    if (rowHasOldSamples && px % prevStep == 0) continue;
                    PixelResult r = Evaluate(in p, p.PixelX(px), y);
                    dst[offset + px] = Shade(in p, r);
                    evaluated++;
                }
                return evaluated;
            }
            int height = p.Height;
            int cols = ProgressivePlan.SampleCount(width, step);
            int y0 = ProgressivePlan.BlockStart(sampleRow, step);
            int y1 = ProgressivePlan.BlockEnd(sampleRow, step, height);
            int half = step / 2;
            for (int i = 0; i < cols; i++) {
                int px = i * step;
                if (rowHasOldSamples && px % prevStep == 0) continue;
                PixelResult r = Evaluate(in p, p.PixelX(px), y);
                Color32 colour = Shade(in p, r);
                evaluated++;
                int x0 = i == 0 ? 0 : px - half;
                int x1 = i == cols - 1 ? width : px - half + step;
                for (int yy = y0; yy < y1; yy++) {
                    int offset = yy * width;
                    for (int xx = x0; xx < x1; xx++) {
                        dst[offset + xx] = colour;
                    }
                }
            }
            return evaluated;
        }

        /// <summary>Renders every pass of the plan on the calling thread (the image equals <see cref="Render"/>).</summary>
        public static Color32[] RenderProgressive(in KernelParams p, int[] steps) {
            if (!ProgressivePlan.IsValid(steps)) throw new ArgumentException("Invalid pass steps.", nameof(steps));
            Color32[] dst = new Color32[p.Width * p.Height];
            for (int pass = 0; pass < steps.Length; pass++) {
                int step = steps[pass], prev = ProgressivePlan.PrevStep(steps, pass);
                int rows = ProgressivePlan.SampleCount(p.Height, step);
                for (int row = 0; row < rows; row++) {
                    RenderPassRow(in p, step, prev, row, dst);
                }
            }
            return dst;
        }
    }
}
