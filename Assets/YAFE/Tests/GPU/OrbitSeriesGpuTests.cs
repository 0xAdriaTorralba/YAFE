using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.Export;
using YAFE.Numerics;
using Object = UnityEngine.Object;

namespace YAFE.GPU.Tests {

    /// The skip of iterations on the GPU (docs/deep-zoom/DESIGN.md, section 16): which series a draw gets, and that the
    /// counts are those of the reference program. PerturbationGpuTests draws the views of the bar with the skip.
    public class OrbitSeriesGpuTests {

        Fractal2DSettings s;
        Material material;

        [SetUp]
        public void SetUp() {
            if (!DeepZoomViews.CanRun || !FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs a graphics device with float textures");
            FractalShaderSetup.SkipIterations = true;
            s = DeepZoomViews.Settings(DeepZoomViews.Find(DeepZoomViews.Bar, "seahorse_1e-30"), 2);
            material = FractalShaderSetup.CreateMaterial(s);
            Assert.IsNotNull(material, "material");
        }

        [TearDown]
        public void TearDown() {
            FractalShaderSetup.SkipIterations = true;
            if (material != null) Object.DestroyImmediate(material);
            if (s != null) s.ReleaseOrbit();
        }

        static int Skip(Material m) { return Mathf.RoundToInt(m.GetVector("_SeriesInfo").x); }

        // The largest distance of the image from the reference point, in view units.
        static double Needed(Fractal2DSettings s) {
            s.Orbit.Offset(s.originX, s.originY, -s.panX, -s.panY, out double x, out double y);
            return Math.Sqrt(Math.Pow(Math.Abs(x) + 0.5 * s.zoom, 2) + Math.Pow(Math.Abs(y) + 0.5 * s.zoom * s.aspect, 2));
        }

        // The material has the series of the orbit that it has: the first term is the derivative of that orbit. The disc
        // has the image and is not more than 2 times too large.
        static void AssertTheSeriesIsThatOfTheOrbit(Material m, Fractal2DSettings s, string what) {
            Vector4 info = m.GetVector("_SeriesInfo");
            int skip = Skip(m);
            Assert.Greater(skip, 0, what + ": skip");
            Assert.AreSame(s.Orbit.Texture, m.GetTexture("_RefTex"), what);
            Assert.Less(skip, s.Orbit.Count - 1, what);
            Assert.Less(skip, s.iterations, what);

            double unit = FractalShaderSetup.PerturbationUnit(s), p = unit / info.y, radius = p * Math.Sqrt(info.z), needed = Needed(s);
            Assert.GreaterOrEqual(radius, needed * (ReferenceOrbit.SeriesMargin - 1e-5), what + ": the disc has the image and the margin");
            Assert.LessOrEqual(radius, needed * (ReferenceOrbit.SeriesMargin * ReferenceOrbit.SeriesLargestDisc + 1e-5), what + ": the disc is not too large");

            // The derivative of the orbit in the texture after skip iterations.
            var data = s.Orbit.Texture.GetPixelData<float>(0);
            double re = 0.0, im = 0.0;
            for (int n = 0; n < skip; n++) {
                double zx = (double)data[4 * n] + data[4 * n + 2], zy = (double)data[4 * n + 1] + data[4 * n + 3];
                double next = 2.0 * (zx * re - zy * im) + 1.0;
                im = 2.0 * (zx * im + zy * re);
                re = next;
            }
            Vector4 first = m.GetVectorArray("_SeriesTerms")[0];
            re *= p / unit;
            im *= p / unit;
            double ex = (double)first.x + first.z - re, ey = (double)first.y + first.w - im;
            Assert.Less(Math.Sqrt((ex * ex + ey * ey) / (re * re + im * im)), 1e-9, what + ": the first term is the derivative of this orbit");
        }

        // ---------------------------------------------------------------- pan, pinch, a new orbit

        [Test]
        public void SameView_DoesNotCalculateTheSeriesAgain() {
            AssertTheSeriesIsThatOfTheOrbit(material, s, "first");
            Assert.AreEqual(1, s.Orbit.SeriesBuilds);
            for (int i = 0; i < 5; i++) FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.SeriesBuilds, "the page applies its settings each frame");
        }

        [Test]
        public void Pan_GivesASeriesWhoseDiscHasTheImage() {
            // 0.3 view sizes for each step: the orbit stays for 6 steps, then a new one comes.
            double size = s.zoom;
            int orbits = s.Orbit.Builds;
            for (int i = 1; i <= 14; i++) {
                s.panX -= 0.3 * size;
                s.panY += 0.1 * size;
                FractalShaderSetup.Apply(material, s);
                AssertTheSeriesIsThatOfTheOrbit(material, s, "step " + i + ", orbit " + s.Orbit.Builds);
            }
            Assert.Greater(s.Orbit.Builds, orbits, "a new orbit");
        }

        [Test]
        public void Pinch_GivesASeriesWhoseDiscHasTheImage() {
            // Out by 1.3 for each step to 1e-28 and in again to 1e-31, with a small move of the centre.
            double factor = 1.3;
            int shortest = int.MaxValue, longest = 0;
            for (int i = 1; i <= 45; i++) {
                if (s.zoom > 1e-28) factor = 1.0 / 1.3;
                s.zoom *= factor;
                s.panX += 0.05 * s.zoom;
                FractalShaderSetup.Apply(material, s);
                AssertTheSeriesIsThatOfTheOrbit(material, s, "step " + i + ", size " + s.zoom);
                shortest = Math.Min(shortest, Skip(material));
                longest = Math.Max(longest, Skip(material));
            }
            Assert.Greater(longest, shortest + 100, "a smaller view skips more");
        }

        // While a drag or a pinch out goes on, each frame needs a larger disc than the one before. One series is for
        // many frames.
        [Test]
        public void DragAndPinchOut_DoNotCalculateTheSeriesInEachFrame() {
            double size = s.zoom;
            for (int frame = 1; frame <= 100; frame++) {
                s.panX -= 0.012 * size;
                FractalShaderSetup.Apply(material, s);
                AssertTheSeriesIsThatOfTheOrbit(material, s, "drag, frame " + frame);
            }
            Assert.AreEqual(1, s.Orbit.Builds, "one orbit");
            Assert.LessOrEqual(s.Orbit.SeriesBuilds, 8, "the drag");

            s.panX += 1.2 * size;
            FractalShaderSetup.Apply(material, s);
            int before = s.Orbit.SeriesBuilds;
            for (int frame = 1; frame <= 100; frame++) {
                s.zoom *= 1.02;
                FractalShaderSetup.Apply(material, s);
                AssertTheSeriesIsThatOfTheOrbit(material, s, "pinch out, frame " + frame);
            }
            Assert.AreEqual(1, s.Orbit.Builds, "one orbit");
            Assert.LessOrEqual(s.Orbit.SeriesBuilds - before, 12, "the pinch out");
        }

        // A new orbit with a view for which the numbers of the old series would be good (the same radius, escape radius
        // and iterations): the series is calculated again all the same.
        [Test]
        public void NewOrbit_NeverHasTheSeriesOfTheOldOne() {
            Vector4 before = material.GetVectorArray("_SeriesTerms")[0];
            double needed = Needed(s);
            int series = s.Orbit.SeriesBuilds, orbits = s.Orbit.Builds;
            s.panX -= 100.0 * s.zoom;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(orbits + 1, s.Orbit.Builds);
            Assert.AreEqual(needed, Needed(s), 1e-9 * needed, "the same disc around another point");
            Assert.AreEqual(series + 1, s.Orbit.SeriesBuilds);
            AssertTheSeriesIsThatOfTheOrbit(material, s, "new orbit");
            Assert.AreNotEqual(before, material.GetVectorArray("_SeriesTerms")[0]);

            // After Release and a new calculation too.
            s.ReleaseOrbit();
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.SeriesBuilds);
            AssertTheSeriesIsThatOfTheOrbit(material, s, "after Release");
        }

        // A pixel outside the disc starts at iteration 0 (the shader looks at each pixel). Here the disc is made
        // smaller than the image: the counts stay right, inside the disc and outside it.
        [Test]
        public void PixelOutsideTheDisc_DoesNotSkip() {
            DeepView view = DeepZoomViews.Find(DeepZoomViews.Bar, "seahorse_1e-30");
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            const int size = PerturbationGpuTests.Pixels;
            Vector4 info = material.GetVector("_SeriesInfo");
            Vector4[] terms = material.GetVectorArray("_SeriesTerms");
            info.z *= 0.2f;
            RawImage small = Draw(size, m => m.SetVector("_SeriesInfo", info));
            PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(small, reference.Radius2, view.Iterations), "a small disc");
            // Then with wrong terms: only the pixels of the small disc change.
            var wrong = new Vector4[terms.Length];
            RawImage broken = Draw(size, m => { m.SetVector("_SeriesInfo", info); m.SetVectorArray("_SeriesTerms", wrong); });
            double p = FractalShaderSetup.PerturbationUnit(s) / info.y, radius = p * Math.Sqrt(info.z) / s.zoom * size;    // in pixels
            int changed = 0, inside = 0;
            for (int y = 0; y < size; y++) {
                for (int x = 0; x < size; x++) {
                    double distance = Math.Sqrt(Math.Pow(x + 0.5 - 0.5 * size, 2) + Math.Pow(y + 0.5 - 0.5 * size, 2));
                    int at = 4 * (y * size + x);
                    bool same = small.Values[at] == broken.Values[at];
                    if (distance > radius + 0.01) Assert.IsTrue(same, "pixel " + x + ", " + y + " is outside the disc");
                    if (distance < radius - 0.01) {
                        inside++;
                        if (!same) changed++;
                    }
                }
            }
            Assert.Greater(inside, 500);
            Assert.Greater(changed, inside / 2, "the pixels inside the disc use the terms");
        }

        // The image of s as DeepZoomViews.Draw makes it, with a change of the uniforms before the draw.
        RawImage Draw(int size, Action<Material> change) {
            var image = new RawImage { Width = size, Height = size, Values = new float[4 * size * size] };
            FractalShaderSetup.Apply(material, s);
            material.SetFloat("_ColorMode", -1f);
            PlaneView whole = ExportGeometry.GpuExportView(s, size, size);
            ExportGeometry.ApplyGpuTileView(material, whole, whole, s, size, size);
            change(material);
            DeepZoomViews.DrawPart(material, new PixelRect(0, 0, size, size), image);
            return image;
        }

        // ---------------------------------------------------------------- tiles

        // Each tile has its own offset. The series is that of the whole image, so all tiles skip the same iterations, also
        // in an image that is much wider than the view (its last tiles are more than 2 view sizes from the centre).
        [Test]
        public void Tiles_HaveOneOrbitAndOneSeries([Values(64, 384)] int width) {
            const int height = 64, tile = 32;
            PlaneView whole = ExportGeometry.GpuExportView(s, width, height);
            Assert.AreEqual(s.zoom * width / height, whole.ExtentX, 1e-9 * whole.ExtentX, "the image is wider than the view");
            var offsets = new HashSet<Vector4>();
            Vector4 info = Vector4.zero;
            Vector4[] terms = null;
            int series = 0;
            foreach (PixelRect rect in ExportGeometry.Tiles(width, height, tile, tile)) {
                ExportGeometry.ApplyGpuTileView(material, ExportGeometry.TileView(whole, width, height, rect), whole, s, rect.Width, rect.Height);
                offsets.Add(material.GetVector("_PerturbView"));
                if (terms == null) {
                    info = material.GetVector("_SeriesInfo");
                    terms = material.GetVectorArray("_SeriesTerms");
                    series = s.Orbit.SeriesBuilds;
                    Assert.Greater(Skip(material), 2000);
                    double p = FractalShaderSetup.PerturbationUnit(s) / info.y;
                    double radius = p * Math.Sqrt(info.z), needed = 0.5 * Math.Sqrt(whole.ExtentX * whole.ExtentX + whole.ExtentY * whole.ExtentY);
                    Assert.Greater(radius, needed, "the disc has the whole image");
                    Assert.Less(radius, 1.03 * needed, "and it is not larger: nothing moves here");
                }
                Assert.AreEqual(info, material.GetVector("_SeriesInfo"), "tile " + rect.X + ", " + rect.Y);
                CollectionAssert.AreEqual(terms, material.GetVectorArray("_SeriesTerms"), "tile " + rect.X + ", " + rect.Y);
            }
            Assert.AreEqual(width / tile * 2, offsets.Count, "each tile has its own offset");
            Assert.AreEqual(1, s.Orbit.Builds, "one orbit");
            Assert.AreEqual(series, s.Orbit.SeriesBuilds, "one series");
        }

        // The tiles of a wide image have the pixels of one draw of that image. (The pixel index of a tile and that of the
        // whole image give the same point, but not the same last bit, and this view is chaotic at that size.)
        [Test]
        public void WideImage_InTiles_IsTheImageInOneDraw([Values("spiral_1e-20", "minibrot_1e-30")] string name) {
            Fractal2DSettings wide = DeepZoomViews.Settings(DeepZoomViews.Find(DeepZoomViews.Bar, name), 2);
            const int width = 320, height = 64;
            try {
                RawImage one = DeepZoomViews.Draw(wide, width, height), tiles = DeepZoomViews.Draw(wide, width, height, 32);
                int different = 0;
                for (int p = 0; p < width * height; p++) if (one.Values[4 * p] != tiles.Values[4 * p]) different++;
                Assert.LessOrEqual(different, width * height / 1000, "pixels with another count");
            } finally {
                wide.ReleaseOrbit();
            }
        }

        // The frames of a zoom video: each has another size, and the orbit and the series stay or change with it.
        [Test]
        public void ZoomFrames_HaveTheirSeries() {
            double size = 1e-26;
            for (int frame = 0; frame < 40; frame++, size *= 0.8) {
                s.zoom = size;
                FractalShaderSetup.Apply(material, s);
                PlaneView whole = ExportGeometry.GpuExportView(s, 192, 108);
                int skip = -1;
                foreach (PixelRect rect in ExportGeometry.Tiles(192, 108, 64, 64)) {
                    ExportGeometry.ApplyGpuTileView(material, ExportGeometry.TileView(whole, 192, 108, rect), whole, s, rect.Width, rect.Height);
                    if (skip < 0) skip = Skip(material);
                    Assert.AreEqual(skip, Skip(material), "one skip for the tiles of frame " + frame);
                }
                Assert.Greater(skip, 2000, "frame " + frame);
            }
            Assert.AreEqual(1, s.Orbit.Builds, "one centre: one orbit");
        }

        // ---------------------------------------------------------------- the escape radius and the iterations

        [Test]
        public void EscapeRadiusAndIterations_ChangeTheSeriesWithTheSameOrbit() {
            // C = 0.3 + 0.6i escapes after 14 to 17 iterations: the escape ends the skip.
            s.ReleaseOrbit();
            s = new Fractal2DSettings { panX = -0.3, panY = -0.6, zoom = 1e-14, iterations = 300, threshold = 100 };
            FractalShaderSetup.Apply(material, s);
            int large = Skip(material);
            Assert.AreEqual(OrbitSeriesEnd.Escape, s.Orbit.Series(Needed(s), 100.0, 300).End);
            s.threshold = 2;
            FractalShaderSetup.Apply(material, s);
            int small = Skip(material);
            Assert.Greater(small, 0);
            Assert.Less(small, large, "a smaller escape radius: a shorter skip");
            s.threshold = 100;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(large, Skip(material), "and back");

            s.iterations = 5;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(4, Skip(material), "one iteration stays for the loop");
            s.iterations = 300;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(large, Skip(material));
            Assert.AreEqual(1, s.Orbit.Builds, "the same orbit");
        }

        // A video writes the escape radius of its first frame after Apply (PlaneVideoFrames.KeepColours). The series of
        // the tiles then has the escape radius of the material, not that of the settings.
        [Test]
        public void EscapeRadiusOfTheMaterial_IsThatOfTheSeries() {
            s.ReleaseOrbit();
            s = new Fractal2DSettings { panX = -0.3, panY = -0.6, zoom = 1e-14, iterations = 300, threshold = 100 };
            FractalShaderSetup.Apply(material, s);
            int large = Skip(material);
            material.SetFloat("_BailoutSq", 4f);
            PlaneView whole = ExportGeometry.GpuExportView(s, 64, 64);
            ExportGeometry.ApplyGpuTileView(material, whole, whole, s, 64, 64);
            Assert.Less(Skip(material), large);
        }

        // Counts at the edges of the iteration limit: N one below, at and one above the skip of the view.
        [Test]
        public void IterationLimitNearTheSkip_GivesTheCountsOfTheLoop([Values(-1, 0, 1, 2)] int difference) {
            s.iterations = Skip(material) + difference;
            RawImage skipped = DeepZoomViews.Draw(s, 32, 32);
            FractalShaderSetup.SkipIterations = false;
            RawImage without = DeepZoomViews.Draw(s, 32, 32);
            for (int p = 0; p < 32 * 32; p++) {
                Assert.AreEqual(s.iterations, without.Values[4 * p], "no pixel of this view escapes so early");
                Assert.AreEqual(without.Values[4 * p], skipped.Values[4 * p]);
                Assert.AreEqual(without.Values[4 * p + 1], skipped.Values[4 * p + 1]);
            }
        }

        // ---------------------------------------------------------------- no skip

        [Test]
        public void OrbitTrapJuliaAndTheSwitch_HaveNoSkip_AndNothingStaysInTheMaterial() {
            int skip = Skip(material);
            Assert.Greater(skip, 0);
            int series = s.Orbit.SeriesBuilds;

            foreach (string trap in new[] { "Orbit Trap (point)", "Orbit Trap (line)" }) {
                string before = s.colorMode;
                s.colorMode = trap;
                FractalShaderSetup.Apply(material, s);
                CollectionAssert.Contains(FractalShaderSetup.Keywords(s), "_ORBIT_TRAP");
                CollectionAssert.Contains(FractalShaderSetup.Keywords(s), "_PERTURB");
                Assert.AreEqual(Vector4.zero, material.GetVector("_SeriesInfo"), trap);
                s.colorMode = before;
                FractalShaderSetup.Apply(material, s);
                Assert.AreEqual(skip, Skip(material), "the skip comes back after " + trap);
            }

            FractalShaderSetup.SkipIterations = false;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(Vector4.zero, material.GetVector("_SeriesInfo"), "the switch is off");
            FractalShaderSetup.SkipIterations = true;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(skip, Skip(material), "the switch is on");
            Assert.AreEqual(series, s.Orbit.SeriesBuilds, "one series for all of this");

            // The same settings object and the same material: a Julia view, and the Mandelbrot view again.
            s.julia = true;
            s.seedX = -0.8f;
            s.seedY = 0.156f;
            FractalShaderSetup.Apply(material, s);
            CollectionAssert.Contains(FractalShaderSetup.Keywords(s), "_PERTURB");
            Assert.IsTrue(s.Orbit.Julia);
            Assert.AreEqual(Vector4.zero, material.GetVector("_SeriesInfo"), "Julia");
            Assert.IsNull(s.Orbit.Series(1e-30, 2.0, 5000), "no series for the orbits of a Julia set");
            s.julia = false;
            FractalShaderSetup.Apply(material, s);
            AssertTheSeriesIsThatOfTheOrbit(material, s, "after a Julia view");
            Assert.AreEqual(skip, Skip(material));
        }

        // The orbit traps look at each iteration. The picture with the skip switched on is the picture without it.
        [Test]
        public void OrbitTrapPicture_DoesNotChangeWithTheSwitch() {
            s.colorMode = "Orbit Trap (point)";
            float[] skipped = Colours();
            FractalShaderSetup.SkipIterations = false;
            CollectionAssert.AreEqual(Colours(), skipped);
        }

        float[] Colours() {
            var image = new RawImage { Width = 32, Height = 32, Values = new float[4 * 32 * 32] };
            FractalShaderSetup.Apply(material, s);
            DeepZoomViews.DrawPart(material, new PixelRect(0, 0, 32, 32), image);
            return image.Values;
        }

        // ---------------------------------------------------------------- the counts

        // The images of the bar have the skip in PerturbationGpuTests. This test is for the switch: the loop from
        // iteration 0 passes the same limits, so a comparison of the two in one session is one of two right images.
        [Test]
        public void ImageWithoutTheSkip_HasTheCountsOfTheReference([Values("minibrot_1e-30", "seahorse_1e-15", "spiral_1e-30")] string name) {
            DeepView view = DeepZoomViews.Find(DeepZoomViews.Bar, name);
            ReferenceCounts reference = DeepZoomViews.Fixture(view);
            Fractal2DSettings v = DeepZoomViews.Settings(view, 2);
            try {
                FractalShaderSetup.SkipIterations = false;
                RawImage without = DeepZoomViews.Draw(v, PerturbationGpuTests.Pixels, PerturbationGpuTests.Pixels);
                Assert.AreEqual(0, v.Orbit.SeriesBuilds);
                PerturbationGpuTests.AssertLikeTheReference(DeepZoomViews.Measure(without, reference.Radius2, view.Iterations), name);
            } finally {
                v.ReleaseOrbit();
            }
        }
    }
}
