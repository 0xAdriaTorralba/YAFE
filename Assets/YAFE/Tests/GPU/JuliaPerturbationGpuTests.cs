using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.Export;

namespace YAFE.GPU.Tests {

    /// The perturbation path for Julia sets on the GPU (docs/deep-zoom/DESIGN.md, section 15) against the iteration
    /// counts of an independent program with arbitrary precision (Scripts/deepzoom/reference.c julia). The
    /// fixtures are the views of the bar of the Julia sets at 64 x 64 pixels. The limits are those of
    /// PerturbationGpuTests. A fixture has marked pixels: measure 1a does not use them (see ReferenceCounts).
    public class JuliaPerturbationGpuTests {

        const int Pixels = PerturbationGpuTests.Pixels;

        [OneTimeSetUp]
        public void NeedsFloatTextures() {
            if (!DeepZoomViews.CanRun || !FractalShaderSetup.PerturbationSupported) {
                Assert.Ignore("needs a graphics device with float textures");
            }
        }

        [Test]
        public void Image_HasTheCountsOfTheReference(
                [ValueSource(typeof(DeepZoomViews), nameof(DeepZoomViews.JuliaBar))] DeepView view, [Values(2, 32)] int radius) {
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            int size = view.Tiled ? 2 * Pixels : Pixels;
            Assert.AreEqual(view.Iterations, reference.Iterations, "N of the fixture");
            Assert.AreEqual(size, reference.Width, "width of the fixture");
            Assert.AreEqual(size, reference.Height, "height of the fixture");

            Fractal2DSettings s = DeepZoomViews.Settings(view, radius);
            try {
                Assert.IsTrue(s.julia, "a view of a Julia set");
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "perturbation path");
                RawImage image = DeepZoomViews.Draw(s, size, size, view.Tiled ? Pixels : 0);
                Assert.IsTrue(s.Orbit.Julia, "the two orbits of a Julia view");
                Assert.AreEqual(1, s.Orbit.Builds, "one calculation of the orbits for the image (and for all its tiles)");
                PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(image, reference, radius), view.Name);
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// The fixtures of the dust have marked pixels, and the other fixtures have few or none: the marks are
        /// for pixels whose count changes with a move of 1e-12 of the view, not a way to leave pixels out.
        [Test]
        public void Fixtures_HaveMarksOnlyWhereTheSetIsChaoticAtTheSizeOfAPixel() {
            foreach (DeepView view in DeepZoomViews.JuliaBar) {
                ReferenceCounts reference = DeepZoomViews.Fixture(view);
                foreach (int radius in DeepZoomViews.Radii) {
                    int marked = 0;
                    foreach (bool mark in reference.MarkedFor(radius)) if (mark) marked++;
                    int pixels = reference.Width * reference.Height;
                    if (view.Name.StartsWith("dust", System.StringComparison.Ordinal)) {
                        Assert.LessOrEqual(marked, pixels * 3 / 100, view.Name + ": marked pixels of the dust");
                    } else {
                        Assert.LessOrEqual(marked, 2, view.Name + ": marked pixels");
                    }
                    foreach (int count in reference.For(radius)) Assert.That(count, Is.InRange(0, view.Iterations), view.Name);
                }
            }
            // The fixtures of the Mandelbrot plane have no marks.
            foreach (DeepView view in DeepZoomViews.Bar) {
                ReferenceCounts reference = DeepZoomViews.Fixture(view);
                CollectionAssert.DoesNotContain(reference.Marked2, true, view.Name);
                CollectionAssert.DoesNotContain(reference.Marked32, true, view.Name);
            }
        }

        /// The screen has no pixel grid: a pixel can be about 1e-6 of the view away from its exact place
        /// (FractalShaderSetup.ApplyPerturbation). Where the set is not chaotic at that size, the counts are the
        /// counts of the reference.
        [Test]
        public void ImageOfTheScreen_HasTheCountsOfTheReference([Values("rabbit_1e-30", "dendrite_1e-20")] string name) {
            DeepView view = DeepZoomViews.Find(DeepZoomViews.JuliaBar, name);
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
            try {
                RawImage image = DeepZoomViews.DrawAsOnScreen(s, Pixels, Pixels);
                PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(image, reference, 2), name);
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// After a pan the reference point is not the view centre (ReferenceOrbit.ReuseDistance). Here the orbit
        /// of the reference point is that of a point 1.5 view sizes to the right of the centre and 1.2 below
        /// it. The fold view is the hardest one: all its pixels come near 0 at their first step.
        [Test]
        public void Image_WithAReferencePointAwayFromTheCentre_HasTheCountsOfTheReference(
                [Values("rabbit_1e-30", "dendrite_1e-30", "dust_1e-30", "dust_1e-32", "fold_1e-20")] string name,
                [Values(2, 32)] int radius) {
            DeepView view = DeepZoomViews.Find(DeepZoomViews.JuliaBar, name);
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            Fractal2DSettings s = DeepZoomViews.Settings(view, radius);
            try {
                PerturbationGpuTests.OrbitOfAnotherPoint(s, 1.5, -1.2);
                RawImage image = DeepZoomViews.Draw(s, Pixels, Pixels);
                PerturbationGpuTests.AssertOrbitOfAnotherPoint(s, 1.5, -1.2);
                PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(image, reference, radius), name);
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// The same on the screen path (no pixel grid), for the two views of ImageOfTheScreen.
        [Test]
        public void ImageOfTheScreen_WithAReferencePointAwayFromTheCentre_HasTheCountsOfTheReference(
                [Values("rabbit_1e-30", "dendrite_1e-20")] string name) {
            DeepView view = DeepZoomViews.Find(DeepZoomViews.JuliaBar, name);
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
            try {
                PerturbationGpuTests.OrbitOfAnotherPoint(s, -1.7, 0.9);
                RawImage image = DeepZoomViews.DrawAsOnScreen(s, Pixels, Pixels);
                PerturbationGpuTests.AssertOrbitOfAnotherPoint(s, -1.7, 0.9);
                PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(image, reference, 2), name);
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// The picture must not jump where the path changes (view size 1e-9): at a view size of 5e-10 the
        /// perturbation path and the double-single path give the same counts, but for some pixels at the
        /// borders between two counts (double-single has an error of some thousandths of a pixel there).
        /// The view is that of the dendrite point of the bar: all its pixels escape.
        [Test]
        public void PerturbationAndDoubleSingle_GiveTheSameCounts() {
            var s = new Fractal2DSettings {
                julia = true, seedX = 0f, seedY = 1f,
                panX = 0.30024259022012042, panY = -0.62481053384382659,
                zoom = 5e-10, iterations = 500, threshold = 2,
            };
            try {
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "perturbation path");
                RawImage perturbation = DeepZoomViews.Draw(s, Pixels, Pixels, 0, new[] { "_JULIA", "_FORMULA_MANDEL", "_PERTURB" });
                RawImage doubleSingle = DeepZoomViews.Draw(s, Pixels, Pixels, 0, new[] { "_JULIA", "_FORMULA_MANDEL", "_DEEP_ZOOM" });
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

        /// The Mandelbrot plane and the Julia set of the same settings object: a change of the plane gives the
        /// picture of that plane (the orbits of the other plane are not used).
        [Test]
        public void SameSettings_AsMandelbrotPlaneAndAsJuliaSet_GiveTheirOwnPictures() {
            DeepView view = DeepZoomViews.Find(DeepZoomViews.JuliaBar, "dendrite_1e-20");
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
            try {
                s.julia = false;
                RawImage plane = DeepZoomViews.Draw(s, Pixels, Pixels);
                Assert.IsFalse(s.Orbit.Julia);
                s.julia = true;
                RawImage julia = DeepZoomViews.Draw(s, Pixels, Pixels);
                Assert.IsTrue(s.Orbit.Julia);
                Assert.AreEqual(2, s.Orbit.Builds);
                PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(julia, reference, 2), view.Name);
                int different = 0;
                for (int p = 0; p < Pixels * Pixels; p++) {
                    if (Mathf.RoundToInt(plane.Values[4 * p]) != Mathf.RoundToInt(julia.Values[4 * p])) different++;
                }
                Assert.Greater(different, Pixels * Pixels / 2, "the picture of the Mandelbrot plane at this point is another picture");
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// The colours of the page, not the probe output: a smooth colour mode and the two orbit traps. The
        /// perturbation path and the double-single path draw the same picture of the view of
        /// PerturbationAndDoubleSingle_GiveTheSameCounts. So the shader variant with _PERTURB, _JULIA and
        /// _ORBIT_TRAP compiles, and the trap and the last z of its pixels are those of the other path. All the
        /// pixels of this view escape: the test does not draw the colour of a pixel that does not escape.
        [Test]
        public void Colours_OfThePerturbationPath_AreThoseOfTheDoubleSinglePath(
                [Values("Smooth Rainbow", "Orbit Trap (point)", "Orbit Trap (line)")] string colorMode) {
            var s = new Fractal2DSettings {
                julia = true, seedX = 0f, seedY = 1f,
                panX = 0.30024259022012042, panY = -0.62481053384382659,
                zoom = 5e-10, iterations = 500, threshold = 2, colorMode = colorMode,
            };
            try {
                List<string> perturbation = FractalShaderSetup.Keywords(s);
                CollectionAssert.Contains(perturbation, "_PERTURB");
                CollectionAssert.Contains(perturbation, "_JULIA");
                bool trap = colorMode.StartsWith("Orbit Trap", System.StringComparison.Ordinal);
                Assert.AreEqual(trap, perturbation.Contains("_ORBIT_TRAP"), "orbit trap keyword");
                var doubleSingle = new List<string>(perturbation);
                doubleSingle[doubleSingle.IndexOf("_PERTURB")] = "_DEEP_ZOOM";
                CollectionAssert.DoesNotContain(doubleSingle, "_PERTURB");

                Color32[] a = Colours(s, perturbation.ToArray());
                Color32[] b = Colours(s, doubleSingle.ToArray());
                var colours = new HashSet<int>();
                int same = 0, largest = 0;
                long sum = 0;
                for (int p = 0; p < a.Length; p++) {
                    colours.Add(a[p].r << 16 | a[p].g << 8 | a[p].b);
                    int d = Mathf.Max(Mathf.Abs(a[p].r - b[p].r), Mathf.Max(Mathf.Abs(a[p].g - b[p].g), Mathf.Abs(a[p].b - b[p].b)));
                    if (d <= 8) same++;
                    largest = Mathf.Max(largest, d);
                    sum += d;
                }
                string result = colorMode + ": " + same + " of " + a.Length + " pixels with a difference of 8 or less, largest difference "
                    + largest + ", mean " + (sum / (double)a.Length).ToString("F3") + ", " + colours.Count + " colours";
                Debug.Log(result);
                Assert.Greater(colours.Count, 32, "the picture must have many colours. " + result);
                Assert.GreaterOrEqual(same, a.Length * 95 / 100, result);
            } finally {
                s.ReleaseOrbit();
            }
        }

        // One draw of the colours of the page with a keyword set (to force a shader path).
        static Color32[] Colours(Fractal2DSettings s, string[] keywords) {
            Material material = FractalShaderSetup.CreateMaterial(s);
            Assert.IsNotNull(material, "material");
            var target = new RenderTexture(Pixels, Pixels, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.filterMode = FilterMode.Point;
            var copy = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try {
                PlaneView whole = ExportGeometry.GpuExportView(s, Pixels, Pixels);
                ExportGeometry.ApplyGpuTileView(material, whole, whole, s, Pixels, Pixels);
                material.shaderKeywords = keywords;
                // The material has the path keyword of this draw and not the other one (ApplyGpuTileView sets the
                // keywords of the settings before this line). The check fails when the shader does not declare a
                // keyword of the list; it does not show which branch of the shader the draw used.
                foreach (string path in new[] { "_PERTURB", "_DEEP_ZOOM" }) {
                    Assert.AreEqual(System.Array.IndexOf(keywords, path) >= 0, material.IsKeywordEnabled(path), path + " at the draw");
                }
                Graphics.Blit(null, target, material);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, Pixels, Pixels), 0, 0, false);
                return copy.GetPixels32();
            } finally {
                RenderTexture.active = previous;
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(copy);
            }
        }

        /// An orbit with two values: its second value is above the end radius of the orbits (256). Each pixel
        /// escapes at its first iteration. The test looks at the counts, not at the reads of the texture: the
        /// shader reads no third value because its loop ends at the escape, before the next read (Escape2D.shader,
        /// the Julia block of the perturbation path). The first case is orbit B (a view centre far from the set),
        /// the second case is the two orbits (a seed far from the set).
        [TestCase(-0.8f, 0.156f, 20.0, 0.0, 227)]
        [TestCase(300f, 0f, 0.1, 0.1, 2)]
        public void OrbitWithTwoValues_EachPixelEscapesAtItsFirstIteration(
                float seedX, float seedY, double centreX, double centreY, int valuesOfTheOrbitOfZero) {
            var s = new Fractal2DSettings {
                julia = true, seedX = seedX, seedY = seedY,
                panX = -centreX, panY = -centreY,                       // the view centre is -pan
                zoom = 1e-12, iterations = 500, threshold = 2,
            };
            try {
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "perturbation path");
                RawImage image = DeepZoomViews.Draw(s, Pixels, Pixels);
                Assert.IsTrue(s.Orbit.Julia);
                Assert.AreEqual(valuesOfTheOrbitOfZero, s.Orbit.Count, "values of the orbit of 0");
                Assert.AreEqual(1, s.Orbit.Last - s.Orbit.Start, "the orbit of the reference point has two values");
                int right = 0;
                for (int p = 0; p < Pixels * Pixels; p++) {
                    if (image.Values[4 * p + 1] > 0.5f && Mathf.RoundToInt(image.Values[4 * p]) == 0) right++;
                }
                Assert.AreEqual(Pixels * Pixels, right, "pixels that escape with the count 0");
            } finally {
                s.ReleaseOrbit();
            }
        }

        /// Pixels that can go to an orbit of 0 with two values. The seed is 300 and the view centre is the double
        /// nearest to i sqrt(300). The first value of each pixel is then near 0 (below 1e-10) and its second value is
        /// near 300. The orbit of 0 is 0, 300. The orbit of the reference point has three values. A pixel whose
        /// first value is smaller than its delta goes to the start of the orbit of 0 (a rebase), and the other pixels
        /// stay on the orbit of the reference point. The test does not see which pixels do which. On the two ways a
        /// pixel escapes at its second iteration: the count is 1.
        [Test]
        public void OrbitOfZeroWithTwoValues_EachPixelEscapesAtItsSecondIteration() {
            var s = new Fractal2DSettings {
                julia = true, seedX = 300f, seedY = 0f,
                panX = 0.0, panY = -17.3205080756887729,              // the view centre is -pan
                zoom = 1e-12, iterations = 500, threshold = 2,
            };
            try {
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "perturbation path");
                RawImage image = DeepZoomViews.Draw(s, Pixels, Pixels);
                Assert.IsTrue(s.Orbit.Julia);
                Assert.AreEqual(2, s.Orbit.Count, "values of the orbit of 0");
                Assert.AreEqual(2, s.Orbit.Last - s.Orbit.Start, "the orbit of the reference point has three values");
                int right = 0;
                for (int p = 0; p < Pixels * Pixels; p++) {
                    if (image.Values[4 * p + 1] > 0.5f && Mathf.RoundToInt(image.Values[4 * p]) == 1) right++;
                }
                Assert.AreEqual(Pixels * Pixels, right, "pixels that escape with the count 1");
            } finally {
                s.ReleaseOrbit();
            }
        }
    }
}
