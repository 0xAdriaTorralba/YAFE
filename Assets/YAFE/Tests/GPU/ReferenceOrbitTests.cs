using System.Collections;
using NUnit.Framework;
using UnityEngine;
using YAFE.Export;
using YAFE.Numerics;

namespace YAFE.GPU.Tests {

    /// The reference orbit that a Fractal2DSettings object owns for the perturbation path: when it is calculated,
    /// when a view keeps it, and who destroys its texture.
    public class ReferenceOrbitTests {

        const double Size = 1e-12;

        Fractal2DSettings s;
        Material material;

        [SetUp]
        public void SetUp() {
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs a graphics device with float textures");
            // Centre (-0.75, 0.1): outside the set, the orbit goes above the end radius after about 35 iterations.
            s = new Fractal2DSettings { panX = 0.75, panY = -0.1, zoom = Size, iterations = 300 };
            material = FractalShaderSetup.CreateMaterial(s);
            Assert.IsNotNull(material, "material");
        }

        [TearDown]
        public void TearDown() {
            if (material != null) Object.DestroyImmediate(material);
            if (s != null) s.ReleaseOrbit();
        }

        static double Offset(Material m, bool y) {
            Vector4 view = m.GetVector("_PerturbView"), grid = m.GetVector("_PerturbGrid");
            return y ? (double)view.w + grid.w : (double)view.z + grid.z;
        }

        [Test]
        public void Apply_CalculatesTheOrbitOneTime() {
            Assert.IsNotNull(s.Orbit, "orbit");
            Assert.AreEqual(1, s.Orbit.Builds);
            Assert.IsTrue(s.Orbit.Escaped, "the orbit of a point outside the set ends before the iteration limit");
            Assert.Less(s.Orbit.Count, 100);
            Assert.AreEqual(-0.75, s.Orbit.X.ToDouble());
            Assert.AreEqual(0.1, s.Orbit.Y.ToDouble());
            Assert.IsTrue(s.Orbit.Texture != null, "texture");
            Assert.AreEqual(TextureFormat.RGBAFloat, s.Orbit.Texture.format);
            Assert.AreEqual(ReferenceOrbit.RowWidth, s.Orbit.Texture.width);
            Assert.AreEqual(s.Orbit.Count, material.GetVector("_RefInfo").z);
            Assert.AreEqual(0.0, Offset(material, false));
            Assert.AreEqual(0.0, Offset(material, true));

            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.Builds, "the same view does not calculate the orbit again");
        }

        [Test]
        public void SmallPan_KeepsTheOrbitAndGivesTheOffset() {
            s.panX -= 1.5 * Size;       // the centre moves 1.5 view sizes to the right
            s.panY += 0.25 * Size;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.Builds);
            Assert.AreEqual(-0.75, s.Orbit.X.ToDouble(), "the reference point stays");
            double unit = FractalShaderSetup.PerturbationUnit(Size);
            // The offset is the difference of two doubles near 0.75: exact to about 1e-16, which is 1e-4 of the view.
            Assert.AreEqual(1.5 * Size / unit, Offset(material, false), 2e-4 * Size / unit);
            Assert.AreEqual(-0.25 * Size / unit, Offset(material, true), 2e-4 * Size / unit);
        }

        [Test]
        public void LargePan_CalculatesTheOrbitAgain() {
            s.panX -= 2.5 * Size;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(2, s.Orbit.Builds);
            Assert.AreEqual(-s.panX, s.Orbit.X.ToDouble());
            Assert.AreEqual(0.0, Offset(material, false));
        }

        [Test]
        public void ZoomIn_KeepsTheOrbitWhileTheCentreIsNear() {
            s.zoom = Size / 8;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.Builds, "the same centre");
            s.panX -= Size;             // 8 view sizes of the new view
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(2, s.Orbit.Builds, "the centre is 8 view sizes away");
        }

        [Test]
        public void OrbitThatEnded_IsGoodForMoreIterations() {
            s.iterations = 5000;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.Builds);
        }

        [Test]
        public void OrbitInsideTheSet_IsCalculatedAgainOnlyForMoreIterations() {
            s.panX = 0.1;               // centre (-0.1, 0.1): inside the main cardioid, the orbit has no end
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(2, s.Orbit.Builds);
            Assert.IsFalse(s.Orbit.Escaped);
            Assert.AreEqual(301, s.Orbit.Count, "Z(0) to Z(300)");
            Assert.AreEqual(1, s.Orbit.Rows);

            s.iterations = 100;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(2, s.Orbit.Builds, "fewer iterations: the orbit is long enough");

            s.iterations = 5000;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(3, s.Orbit.Builds, "more iterations: a longer orbit");
            Assert.AreEqual(5001, s.Orbit.Count);
            Assert.AreEqual(3, s.Orbit.Rows, "5001 values in rows of 2048");
            Vector4 info = material.GetVector("_RefInfo");
            Assert.AreEqual(1f / 3f, info.y);
            Assert.AreEqual(5001f, info.z);
            Assert.AreEqual(3, s.Orbit.Texture.height);
        }

        [Test]
        public void Origin_MovesTheReferencePoint() {
            // 5e-23 and 2e-23 from the first reference point: a double cannot hold these digits.
            Assert.IsTrue(DeepNumber.TryParse("-0.74999999999999999999995", out DeepNumber x));
            Assert.IsTrue(DeepNumber.TryParse("0.10000000000000000000002", out DeepNumber y));
            s.originX = x;
            s.originY = y;
            s.panX = 0.0;
            s.panY = 0.0;
            s.zoom = 1e-30;
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(2, s.Orbit.Builds);
            Assert.IsTrue(s.Orbit.X == x, "the reference point is the origin, with all its digits");
            Assert.IsTrue(s.Orbit.Y == y);

            s.panX = -1e-30;            // the centre is origin - pan
            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(2, s.Orbit.Builds);
            double unit = FractalShaderSetup.PerturbationUnit(1e-30);
            Assert.AreEqual(1e-30 / unit, Offset(material, false), 1e-36 / unit);
        }

        // The page applies its settings each frame. Prepare keeps the last view and its offset.
        [Test]
        public void Prepare_GivesTheOffset_AndCalculatesOnlyWhenTheViewNeedsIt() {
            Assert.IsTrue(DeepNumber.TryParse("-0.74999999999999999999995", out DeepNumber x));
            Assert.IsTrue(DeepNumber.TryParse("0.12500000000000000000002", out DeepNumber y));
            var orbit = new ReferenceOrbit();
            try {
                orbit.Prepare(x, y, 0.0, 0.0, 1e-30, 300, out double ox, out double oy);
                Assert.AreEqual(1, orbit.Builds);
                Assert.AreEqual(0.0, ox);
                Assert.AreEqual(0.0, oy);
                Assert.IsTrue(orbit.X == x);
                Assert.IsTrue(orbit.Y == y);

                orbit.Prepare(x, y, 0.0, 0.0, 1e-30, 300, out ox, out oy);
                Assert.AreEqual(1, orbit.Builds, "the same view");
                Assert.AreEqual(0.0, ox);

                // The centre moves by half a view: the orbit stays, the offset is centre - reference point.
                orbit.Prepare(x, y, 5e-31, -2.5e-31, 1e-30, 300, out ox, out oy);
                Assert.AreEqual(1, orbit.Builds);
                Assert.AreEqual(5e-31, ox, 1e-44);
                Assert.AreEqual(-2.5e-31, oy, 1e-44);
                orbit.Prepare(x, y, 5e-31, -2.5e-31, 1e-30, 300, out double ox2, out double oy2);
                Assert.AreEqual(ox, ox2);
                Assert.AreEqual(oy, oy2);

                // Another origin object with the same view: the offset is the same, and there is no new orbit.
                orbit.Prepare(x.Add(5e-31), y.Add(-2.5e-31), 0.0, 0.0, 1e-30, 300, out ox2, out oy2);
                Assert.AreEqual(1, orbit.Builds);
                Assert.AreEqual(ox, ox2, 1e-44);
                Assert.AreEqual(oy, oy2, 1e-44);

                // A null origin is 0. A larger view that the reference point is in keeps the orbit (the orbit
                // of a point outside the set is complete for every iteration limit). -0.75 and 0.125 are exact
                // doubles, so the offset is the difference of the texts.
                orbit.Prepare(null, null, -0.75, 0.125, 1e-12, 400, out ox, out oy);
                Assert.AreEqual(1, orbit.Builds);
                Assert.AreEqual(-5e-23, ox, 1e-30);
                Assert.AreEqual(-2e-23, oy, 1e-30);

                // A view that is far from the reference point: a new orbit, at the centre of that view.
                orbit.Prepare(null, null, 0.3, 0.5, 1e-12, 400, out ox, out oy);
                Assert.AreEqual(2, orbit.Builds);
                Assert.AreEqual(0.3, orbit.X.ToDouble());
                Assert.AreEqual(0.5, orbit.Y.ToDouble());
                Assert.AreEqual(0.0, ox);
                Assert.AreEqual(0.0, oy);

                orbit.Release();
                Assert.IsTrue(orbit.Texture == null);
                orbit.Prepare(null, null, 0.3, 0.5, 1e-12, 400, out ox, out oy);
                Assert.AreEqual(3, orbit.Builds, "after Release the same view calculates the orbit again");
                Assert.IsTrue(orbit.Texture != null);
            } finally {
                orbit.Release();
            }
        }

        [Test]
        public void Clone_HasNoOrbit() {
            Fractal2DSettings copy = s.Clone();
            Assert.IsNull(copy.Orbit, "the copy gets its own orbit when it is drawn");
            Assert.IsNotNull(s.Orbit);
            Assert.AreEqual(s.panX, copy.panX);
            Assert.AreEqual(s.zoom, copy.zoom);
            Assert.AreEqual(s.iterations, copy.iterations);
            copy.ReleaseOrbit();        // nothing to release: no error
            Assert.IsNotNull(s.Orbit.Texture);
        }

        // The tiled export works on a copy of the settings, with its own orbit. It destroys that orbit when the
        // image is complete, and when the export stops before that (an error in a later tile).
        [Test]
        public void TiledExport_DestroysItsOrbit([Values(false, true)] bool stopEarly) {
            var renderer = new GpuFractalTiles(s, 64, 64, 0f, 32);
            renderer.FrameBudgetMs = 0f;        // one tile for each step
            var rgb = new byte[ExportGeometry.RgbBytes(64, 64)];
            IEnumerator steps = renderer.Render(rgb);
            try {
                Assert.AreEqual(4, renderer.Tiles.Count);
                Assert.IsTrue(steps.MoveNext(), "the export stops after its first tile");
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(renderer.Settings), "perturbation path");
                ReferenceOrbit orbit = renderer.Settings.Orbit;
                Assert.IsNotNull(orbit, "orbit of the export");
                Assert.AreNotSame(s.Orbit, orbit, "not the orbit of the screen");
                Texture2D texture = orbit.Texture;
                Assert.IsTrue(texture != null, "texture of the export");

                if (stopEarly) {
                    renderer.Dispose();
                } else {
                    while (steps.MoveNext()) { }
                    Assert.IsNull(renderer.Error, renderer.Error);
                }
                Assert.IsNull(renderer.Settings.Orbit);
                Assert.IsTrue(texture == null, "the texture of the export is destroyed");
                Assert.IsTrue(s.Orbit.Texture != null, "the orbit of the screen stays");
            } finally {
                renderer.Dispose();
            }
        }

        [Test]
        public void ReleaseOrbit_DestroysTheTexture() {
            Texture2D texture = s.Orbit.Texture;
            Assert.IsTrue(texture != null);
            s.ReleaseOrbit();
            Assert.IsNull(s.Orbit);
            Assert.IsTrue(texture == null, "the texture is destroyed");
            s.ReleaseOrbit();           // a second call does nothing

            FractalShaderSetup.Apply(material, s);
            Assert.AreEqual(1, s.Orbit.Builds, "a view that is drawn again gets a new orbit");
        }

        [Test]
        public void ViewAboveTheThreshold_DoesNotCalculateAnOrbit() {
            var normal = new Fractal2DSettings { panX = 0.75, panY = -0.1, zoom = 1e-6 };
            Material m = FractalShaderSetup.CreateMaterial(normal);
            try {
                Assert.IsNull(normal.Orbit);
            } finally {
                Object.DestroyImmediate(m);
            }
        }
    }
}
