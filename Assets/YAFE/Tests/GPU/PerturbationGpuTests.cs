using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    /// The perturbation path on the GPU against the iteration counts of an independent program with arbitrary
    /// precision (Scripts/deepzoom/reference.c). The fixtures are the views of the acceptance bar at 64 x 64
    /// pixels. docs/deep-zoom/DESIGN.md, section 9, has the bar and its results at 512 x 512 pixels; the limits
    /// here are the limits of the bar, and the group limit is smaller because the image is smaller.
    public class PerturbationGpuTests {

        const int Pixels = 64;
        const int LargestGroup = 4;

        [OneTimeSetUp]
        public void NeedsFloatTextures() {
            if (!DeepZoomViews.CanRun || !FractalShaderSetup.PerturbationSupported) {
                Assert.Ignore("needs a graphics device with float textures");
            }
        }

        static void AssertLikeTheReference(BarMeasures m, string what) {
            Assert.GreaterOrEqual(m.SameCount, 99.0, what + ": escaped pixels with the count of the reference. " + m);
            Assert.GreaterOrEqual(m.SameInside, 99.0, what + ": pixels that do not escape, as in the reference. " + m);
            Assert.LessOrEqual(m.LargestGroup, LargestGroup, what + ": largest group of wrong pixels. " + m);
            Assert.LessOrEqual(m.LargePixels, 0.1, what + ": pairs of pixels with the same last z (large pixels). " + m);
        }

        [Test]
        public void Image_HasTheCountsOfTheReference(
                [ValueSource(typeof(DeepZoomViews), nameof(DeepZoomViews.Bar))] DeepView view, [Values(2, 32)] int radius) {
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            int size = view.Tiled ? 2 * Pixels : Pixels;
            Assert.AreEqual(view.Iterations, reference.Iterations, "N of the fixture");
            Assert.AreEqual(size, reference.Width, "width of the fixture");
            Assert.AreEqual(size, reference.Height, "height of the fixture");

            Fractal2DSettings s = DeepZoomViews.Settings(view, radius);
            try {
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "perturbation path");
                RawImage image = DeepZoomViews.Draw(s, size, size, view.Tiled ? Pixels : 0);
                Assert.AreEqual(1, s.Orbit.Builds, "one reference orbit for the image (and for all its tiles)");
                AssertLikeTheReference(DeepZoomViews.Measure(image, reference.For(radius), view.Iterations), view.Name);
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// The screen has no pixel grid (FractalShaderSetup.Apply does not know the size of the target): a pixel
        /// can be 1e-6 of the view away from its exact place. Where the set is not chaotic at that size, the
        /// counts are the counts of the reference.
        [Test]
        public void ImageOfTheScreen_HasTheCountsOfTheReference([Values("minibrot_1e-30", "spiral_1e-20")] string name) {
            DeepView view = System.Array.Find(DeepZoomViews.Bar, v => v.Name == name);
            Assert.IsNotNull(view, name);
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
            try {
                RawImage image = DeepZoomViews.DrawAsOnScreen(s, Pixels, Pixels);
                AssertLikeTheReference(DeepZoomViews.Measure(image, reference.Radius2, view.Iterations), name);
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// The picture must not jump where the path changes (view size 1e-9): at a view size of 5e-10 the
        /// perturbation path and the double-single path give the same counts. Double-single has an error of
        /// some thousandths of a pixel there, so some counts differ at the borders between two counts.
        [Test]
        public void PerturbationAndDoubleSingle_GiveTheSameCounts() {
            var s = new Fractal2DSettings {
                panX = 0.10109636384562216, panY = -0.9562865108091415,     // centre: the spiral point of the bar
                zoom = 5e-10, iterations = 500, threshold = 2,
            };
            try {
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "perturbation path");
                RawImage perturbation = DeepZoomViews.Draw(s, Pixels, Pixels, 0, new[] { "_FORMULA_MANDEL", "_PERTURB" });
                RawImage doubleSingle = DeepZoomViews.Draw(s, Pixels, Pixels, 0, new[] { "_FORMULA_MANDEL", "_DEEP_ZOOM" });
                int same = 0, escaped = 0, different = 0;
                for (int p = 0; p < Pixels * Pixels; p++) {
                    bool a = perturbation.Values[4 * p + 1] > 0.5f, b = doubleSingle.Values[4 * p + 1] > 0.5f;
                    if (a) escaped++;
                    if (a == b && Mathf.RoundToInt(perturbation.Values[4 * p]) == Mathf.RoundToInt(doubleSingle.Values[4 * p])) same++;
                    else different++;
                }
                string result = "same " + same + ", different " + different + ", escaped " + escaped + " of " + (Pixels * Pixels);
                Assert.Greater(escaped, Pixels * Pixels / 2, "the view must have escaped pixels. " + result);
                Assert.GreaterOrEqual(same, Pixels * Pixels * 98 / 100, result);
            } finally {
                s.ReleaseOrbit();
            }
        }
    }
}
