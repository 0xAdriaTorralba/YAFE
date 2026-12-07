using System;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    public class FractalKernelTests {

        private static KernelParams Make(FractalFamily family = FractalFamily.Polynomial,
                                         FractalAlgorithm algorithm = FractalAlgorithm.Escape,
                                         bool julia = false, double cRe = 0.0, double cIm = 0.0,
                                         int degree = 2, int maxIters = 200, double threshold = 2.0,
                                         int colormap = Colormaps.Sin, bool smooth = false,
                                         int width = 64, int height = 64, double panX = -0.5, int detail = 5000) {
            return KernelParams.FromView(width, height, 2.0, 2.0, panX, 0.0, maxIters, threshold, degree, detail,
                                         family, algorithm, julia, cRe, cIm, colormap, smooth);
        }

        // ------------------------------------------------------------ Mandelbrot escape time

        [TestCase(0.0, 0.0)]
        [TestCase(-1.0, 0.0)]
        [TestCase(-0.1, 0.1)]
        [TestCase(-1.7548776662, 0.0)]   // centre of the period-3 component on the real axis
        public void Mandelbrot_PointsInsideSet_ReachMaxIters(double cx, double cy) {
            KernelParams p = Make();
            PixelResult r = FractalKernel.Evaluate(in p, cx, cy);
            Assert.AreEqual(PixelKind.Interior, r.Kind);
            Assert.AreEqual(p.MaxIters, r.Iter);
        }

        [TestCase(1.0, 0.0, 2)]    // 0 -> 1 -> 2 : |2| is not < 2
        [TestCase(2.0, 2.0, 1)]
        [TestCase(0.5, 0.0, 5)]    // 0, .5, .75, 1.0625, 1.6289, 3.15
        public void Mandelbrot_PointsOutsideSet_EscapeAtKnownIteration(double cx, double cy, int expected) {
            KernelParams p = Make();
            PixelResult r = FractalKernel.Evaluate(in p, cx, cy);
            Assert.AreEqual(PixelKind.Escaped, r.Kind);
            Assert.AreEqual(expected, r.Iter);
        }

        [Test]
        public void Mandelbrot_HigherDegree_InteriorAndExterior() {
            KernelParams p = Make(degree: 3);
            Assert.AreEqual(PixelKind.Interior, FractalKernel.Evaluate(in p, 0.0, 0.0).Kind);
            Assert.AreEqual(PixelKind.Escaped, FractalKernel.Evaluate(in p, 1.0, 1.0).Kind);
        }

        // ------------------------------------------------------------ Julia

        [TestCase(0.5, 0.0)]
        [TestCase(0.0, -0.9)]
        [TestCase(0.6, 0.6)]
        public void Julia_CZero_PointsInsideUnitDiskAreInterior(double x, double y) {
            KernelParams p = Make(julia: true, panX: 0.0);
            Assert.AreEqual(PixelKind.Interior, FractalKernel.Evaluate(in p, x, y).Kind);
        }

        [TestCase(1.1, 0.0)]
        [TestCase(0.0, -1.5)]
        [TestCase(0.8, 0.8)]
        public void Julia_CZero_PointsOutsideUnitDiskEscape(double x, double y) {
            KernelParams p = Make(julia: true, panX: 0.0);
            Assert.AreEqual(PixelKind.Escaped, FractalKernel.Evaluate(in p, x, y).Kind);
        }

        // ------------------------------------------------------------ complex power

        [Test]
        public void DegreeTwoFastPath_EqualsGenericPath_Exactly() {
            System.Random rng = new System.Random(1234);
            for (int k = 0; k < 10000; k++) {
                double x = rng.NextDouble() * 8.0 - 4.0, y = rng.NextDouble() * 8.0 - 4.0;
                double fx, fy, gx, gy;
                FractalKernel.PowInt(x, y, 2, out fx, out fy);
                FractalKernel.PowGeneric(x, y, 2, out gx, out gy);
                Assert.AreEqual(gx, fx, 0.0);
                Assert.AreEqual(gy, fy, 0.0);
            }
        }

        [Test]
        public void EscapeTimeHotLoop_EqualsGenericStepLoop() {
            KernelParams p = Make(maxIters: 300);
            System.Random rng = new System.Random(99);
            for (int k = 0; k < 4000; k++) {
                double cx = rng.NextDouble() * 3.0 - 2.25, cy = rng.NextDouble() * 3.0 - 1.5;
                double zx = 0.0, zy = 0.0;
                int i = 0;
                while (zx * zx + zy * zy < 4.0 && i < p.MaxIters) {
                    double rx, ry;
                    FractalKernel.PowGeneric(zx, zy, 2, out rx, out ry);
                    zx = rx + cx;
                    zy = ry + cy;
                    i++;
                }
                Assert.AreEqual(i, FractalKernel.Evaluate(in p, cx, cy).Iter, "c = " + cx + " + " + cy + "i");
            }
        }

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(8)]
        public void PowGeneric_MatchesSystemNumerics(int n) {
            System.Random rng = new System.Random(n);
            for (int k = 0; k < 1000; k++) {
                double x = rng.NextDouble() * 3.0 - 1.5, y = rng.NextDouble() * 3.0 - 1.5;
                double rx, ry;
                FractalKernel.PowGeneric(x, y, n, out rx, out ry);
                System.Numerics.Complex expected = System.Numerics.Complex.Pow(new System.Numerics.Complex(x, y), n);
                double tol = 1e-9 * Math.Max(1.0, expected.Magnitude);
                Assert.AreEqual(expected.Real, rx, tol);
                Assert.AreEqual(expected.Imaginary, ry, tol);
            }
        }

        // ------------------------------------------------------------ Henriksen

        [Test]
        public void Henriksen_PeriodTwoBulbCentre_IsPeriodicOrbit() {
            KernelParams p = Make(algorithm: FractalAlgorithm.Henriksen);
            PixelResult r = FractalKernel.Evaluate(in p, -1.0, 0.0);
            Assert.AreEqual(PixelKind.PeriodicOrbit, r.Kind);
            Assert.AreEqual(Colormaps.Black, FractalKernel.Shade(in p, r));
        }

        [Test]
        public void Henriksen_MainCardioidCentre_IsPeriodicOrbit() {
            KernelParams p = Make(algorithm: FractalAlgorithm.Henriksen);
            Assert.AreEqual(PixelKind.PeriodicOrbit, FractalKernel.Evaluate(in p, 0.0, 0.0).Kind);
        }

        [Test]
        public void Henriksen_InteriorPointOffCentre_DoesNotEscape() {
            // The original criterion |z / dz| < tol only fires near component centres; other interior
            // points end as Unknown (the pink colour of the original), never as Escaped.
            KernelParams p = Make(algorithm: FractalAlgorithm.Henriksen, maxIters: 500);
            Assert.AreNotEqual(PixelKind.Escaped, FractalKernel.Evaluate(in p, -1.05, 0.05).Kind);
            Assert.AreNotEqual(PixelKind.Escaped, FractalKernel.Evaluate(in p, -0.1, 0.1).Kind);
        }

        [Test]
        public void Henriksen_OutsidePoint_Escapes() {
            KernelParams p = Make(algorithm: FractalAlgorithm.Henriksen);
            Assert.AreEqual(PixelKind.Escaped, FractalKernel.Evaluate(in p, 0.5, 0.5).Kind);
        }

        [Test]
        public void Henriksen_NonPolynomialFamily_FallsBackToEscapeTime() {
            KernelParams h = Make(family: FractalFamily.BurningShip, algorithm: FractalAlgorithm.Henriksen);
            KernelParams e = Make(family: FractalFamily.BurningShip, algorithm: FractalAlgorithm.Escape);
            PixelResult rh = FractalKernel.Evaluate(in h, -1.0, 0.0);
            PixelResult re = FractalKernel.Evaluate(in e, -1.0, 0.0);
            Assert.AreEqual(re.Kind, rh.Kind);
            Assert.AreEqual(re.Iter, rh.Iter);
        }

        // ------------------------------------------------------------ families

        [Test]
        public void Families_StepFormulas() {
            double x = 0.3, y = -0.4;
            FractalKernel.Step(FractalFamily.BurningShip, 2, ref x, ref y, 0.0, 0.0);
            Assert.AreEqual(0.09 - 0.16, x, 1e-15);
            Assert.AreEqual(2.0 * 0.3 * 0.4, y, 1e-15);

            x = 0.3; y = -0.4;
            FractalKernel.Step(FractalFamily.Tricorn, 2, ref x, ref y, 0.0, 0.0);
            Assert.AreEqual(0.09 - 0.16, x, 1e-15);
            Assert.AreEqual(2.0 * 0.3 * 0.4, y, 1e-15);   // conj(z)^2 = (x - iy)^2 -> -2xy with y = -0.4

            x = 0.3; y = -0.4;
            FractalKernel.Step(FractalFamily.Celtic, 2, ref x, ref y, 0.0, 0.0);
            Assert.AreEqual(Math.Abs(0.09 - 0.16), x, 1e-15);
            Assert.AreEqual(2.0 * 0.3 * -0.4, y, 1e-15);
        }

        [Test]
        public void BurningShip_KnownPoints() {
            KernelParams p = Make(family: FractalFamily.BurningShip);
            Assert.AreEqual(PixelKind.Interior, FractalKernel.Evaluate(in p, 0.0, 0.0).Kind);
            Assert.AreEqual(PixelKind.Interior, FractalKernel.Evaluate(in p, -0.2, 0.0).Kind);
            Assert.AreEqual(PixelKind.Escaped, FractalKernel.Evaluate(in p, 1.0, 1.0).Kind);
        }

        // ------------------------------------------------------------ smooth colouring

        [Test]
        public void SmoothCount_IsContinuousAndNearIntegerCount() {
            KernelParams p = Make(colormap: Colormaps.UltraFractal, smooth: true);
            PixelResult r = FractalKernel.Evaluate(in p, 0.5, 0.5);
            Assert.AreEqual(PixelKind.Escaped, r.Kind);
            // |z| is between 256 and 256^2 at escape, so mu lies in [iter - 2.47, iter - 1.46].
            Assert.That(r.Mu, Is.GreaterThan(r.Iter - 3.0).And.LessThan((double) r.Iter));
            PixelResult r2 = FractalKernel.Evaluate(in p, 0.5001, 0.5);
            Assert.That(Math.Abs(r2.Mu - r.Mu), Is.LessThan(0.1));
        }

        // ------------------------------------------------------------ colormaps

        [Test]
        public void Colormaps_KeepLegacyNamesInOrder() {
            CollectionAssert.AreEqual(new[] { "Colormap 1 (Sin)", "Colormap 2 (Cos)", "Colormap 3 (Tan)", "Gradient", "Black and White" },
                                      new ArraySegment<string>(Colormaps.Names, 0, 5));
            Assert.AreEqual(Colormaps.Sin, Colormaps.IndexOf("unknown"));
            Assert.AreEqual(Colormaps.Gradient, Colormaps.IndexOf("Gradient"));
            Assert.IsTrue(Colormaps.IsSmooth(Colormaps.IndexOf("Fire")));
            Assert.IsFalse(Colormaps.IsSmooth(Colormaps.IndexOf("Black and White")));
        }

        [Test]
        public void Colormaps_LegacyFormulaMatchesOriginalPickColor() {
            // Original: Color(Mathf.Sin(i/4)/4 + 0.75, ...) converted to Color32.
            for (int i = 0; i < 100; i++) {
                Color legacy = new Color(Mathf.Sin((float)i/4) / 4.0f + 0.75f, Mathf.Sin((float)i/5) / 4.0f + 0.75f, Mathf.Sin((float)i/7) / 4.0f + 0.75f, 1.0f);
                Color32 expected = legacy;
                Color32 actual = Colormaps.Escaped(Colormaps.Sin, i, i, 100);
                Assert.LessOrEqual(Math.Abs(expected.r - actual.r), 1);
                Assert.LessOrEqual(Math.Abs(expected.g - actual.g), 1);
                Assert.LessOrEqual(Math.Abs(expected.b - actual.b), 1);
            }
        }

        [Test]
        public void Colormaps_GradientTableMatchesUnityHsv() {
            Assert.AreEqual(Colormaps.Black, Colormaps.Escaped(Colormaps.Gradient, 100, 100, 100));
            for (int k = 0; k < 255; k++) {
                Color32 expected = Color.HSVToRGB(k / 256.0f, 1.0f, 1.0f);
                double r, g, b;
                Colormaps.HueToRgb(k / 256.0, out r, out g, out b);
                Assert.LessOrEqual(Math.Abs(expected.r - Colormaps.ToByte(r)), 1, "r at " + k);
                Assert.LessOrEqual(Math.Abs(expected.g - Colormaps.ToByte(g)), 1, "g at " + k);
                Assert.LessOrEqual(Math.Abs(expected.b - Colormaps.ToByte(b)), 1, "b at " + k);
            }
        }

        // ------------------------------------------------------------ viewport

        [Test]
        public void FromView_UsesFloatingPointAspectRatio() {
            KernelParams wide = KernelParams.FromView(200, 100, 2.0, 2.0, 0, 0, 100, 2, 2, 5000,
                                                      FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0, 0, 0, false);
            Assert.AreEqual(8.0, wide.ViewWidth, 1e-12);
            Assert.AreEqual(4.0, wide.ViewHeight, 1e-12);
            KernelParams tall = KernelParams.FromView(100, 300, 2.0, 2.0, 0, 0, 100, 2, 2, 5000,
                                                      FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0, 0, 0, false);
            Assert.AreEqual(4.0, tall.ViewWidth, 1e-12);
            Assert.AreEqual(12.0, tall.ViewHeight, 1e-12);
            Assert.AreEqual(-2.0, tall.PixelX(0), 1e-12);
        }

        [Test]
        public void PackedLayout_HasExpectedLength() {
            Assert.AreEqual(KernelParams.PackedLength, Make().ToArray().Length);
        }

        // ------------------------------------------------------------ banded render

        private static readonly KernelParams[] RenderCases = {
            Make(),
            Make(colormap: Colormaps.Gradient, maxIters: 150),
            Make(algorithm: FractalAlgorithm.Henriksen, colormap: Colormaps.Cos),
            Make(julia: true, cRe: -0.8, cIm: 0.156, panX: 0.0, colormap: Colormaps.Tan),
            Make(julia: true, cRe: -0.12, cIm: 0.75, panX: 0.0, algorithm: FractalAlgorithm.Henriksen),
            Make(family: FractalFamily.BurningShip, colormap: Colormaps.Fire, smooth: true),
            Make(family: FractalFamily.Tricorn, degree: 3, colormap: Colormaps.Ocean, smooth: true),
            Make(family: FractalFamily.Celtic, colormap: Colormaps.UltraFractal, smooth: true),
        };

        [Test]
        public void BandedParallelRender_EqualsSingleRender_ByteForByte([ValueSource(nameof(RenderCases))] KernelParams p,
                                                                        [Values(1, 3, 8, 64)] int rowsPerBand) {
            Color32[] single = FractalKernel.Render(in p);
            ParallelRenderJob job = new ParallelRenderJob(p, null, rowsPerBand);
            job.RunBlocking();
            Assert.IsTrue(job.Succeeded);
            Assert.AreEqual(p.Width * p.Height, job.PixelsDone);
            Assert.AreEqual(1.0f, job.Progress);
            Assert.AreEqual(single.Length, job.Pixels.Length);
            for (int k = 0; k < single.Length; k++) {
                if (!single[k].Equals(job.Pixels[k])) {
                    Assert.Fail("Pixel " + k + " differs: " + single[k] + " vs " + job.Pixels[k]);
                }
            }
        }

        [Test]
        public void ParallelRender_Cancel_StopsEarly() {
            KernelParams p = Make(width: 600, height: 600, maxIters: 5000, panX: -0.5);
            ParallelRenderJob job = new ParallelRenderJob(p, null, 1).Start();
            job.Cancel();
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            while (!job.IsCompleted && w.ElapsedMilliseconds < 20000) {
                System.Threading.Thread.Sleep(1);
            }
            Assert.IsTrue(job.IsCompleted, "job did not stop after Cancel()");
            Assert.IsTrue(job.IsCancelled);
            Assert.IsFalse(job.Succeeded);
            Assert.Less(job.PixelsDone, p.Width * p.Height);
        }
    }
}
