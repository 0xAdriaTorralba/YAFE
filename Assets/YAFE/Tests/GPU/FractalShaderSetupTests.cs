using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace YAFE.GPU.Tests {

    public class FractalShaderSetupTests {

        static Fractal2DSettings Default() {
            return new Fractal2DSettings();
        }

        [Test]
        public void Default_IsMandelbrotDegree2Float() {
            var s = Default();
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL" }, FractalShaderSetup.Keywords(s));
            Assert.AreEqual(FractalCatalog.ShaderEscape, FractalShaderSetup.ShaderName(s));
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s));
        }

        [Test]
        public void Julia_AddsJuliaKeyword() {
            var s = Default();
            s.julia = true;
            CollectionAssert.AreEquivalent(new[] { "_JULIA", "_FORMULA_MANDEL" }, FractalShaderSetup.Keywords(s));
        }

        [Test]
        public void Degree5_UsesGeneralDegreePath() {
            var s = Default();
            s.degree = 5;
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_GENERAL_DEGREE" }, FractalShaderSetup.Keywords(s));
        }

        [Test]
        public void DegreeIsClampedToFamilyRange() {
            var s = Default();
            s.degree = 12;
            Assert.AreEqual(8, FractalShaderSetup.EffectiveDegree(s));
            s.family = "Newton";
            s.degree = 2;
            Assert.AreEqual(3, FractalShaderSetup.EffectiveDegree(s));
            s.family = "Phoenix";
            s.degree = 6;
            Assert.AreEqual(2, FractalShaderSetup.EffectiveDegree(s));
        }

        [Test]
        public void DeepZoom_AutoSwitchesBelowThreshold() {
            var s = Default();
            s.zoom = FractalCatalog.DeepZoomThreshold * 2;
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s));
            s.zoom = 1e-9;
            Assert.IsTrue(FractalShaderSetup.UsesDeepZoom(s));
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_DEEP_ZOOM" }, FractalShaderSetup.Keywords(s));
        }

        [Test]
        public void Perturbation_BelowItsThreshold() {
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            var s = Default();
            s.zoom = FractalShaderSetup.PerturbationThreshold;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "at the threshold: double-single");
            s.zoom = 9.9e-10;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s));
            Assert.IsTrue(FractalShaderSetup.UsesDeepZoom(s), "a deep path is active");
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_PERTURB" }, FractalShaderSetup.Keywords(s));
            s.zoom = 1e-30;
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_PERTURB" }, FractalShaderSetup.Keywords(s));
            s.zoom = -1e-30;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "the size of the view is |zoom|");
            s.colorMode = "Orbit Trap (point)";
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_PERTURB", "_ORBIT_TRAP" }, FractalShaderSetup.Keywords(s));
        }

        [Test]
        public void Perturbation_OnlyForTheMandelbrotSetAndItsJuliaSets() {
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            var s = Default();
            s.zoom = 1e-20;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s));

            s.julia = true;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "Julia");
            CollectionAssert.AreEquivalent(new[] { "_JULIA", "_FORMULA_MANDEL", "_PERTURB" }, FractalShaderSetup.Keywords(s));
            s.colorMode = "Orbit Trap (point)";
            CollectionAssert.AreEquivalent(new[] { "_JULIA", "_FORMULA_MANDEL", "_PERTURB", "_ORBIT_TRAP" }, FractalShaderSetup.Keywords(s));
            s.colorMode = Default().colorMode;
            s.zoom = FractalShaderSetup.PerturbationThreshold;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "Julia at the threshold: double-single");
            CollectionAssert.AreEquivalent(new[] { "_JULIA", "_FORMULA_MANDEL", "_DEEP_ZOOM" }, FractalShaderSetup.Keywords(s));
            s.zoom = 1e-20;
            foreach (var name in new[] { "Burning Ship", "Tricorn (Mandelbar)", "Celtic" }) {
                s.family = name;
                Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), name + " Julia");
                CollectionAssert.DoesNotContain(FractalShaderSetup.Keywords(s), "_PERTURB", name + " Julia");
            }
            s.family = Default().family;
            s.julia = false;

            s.degree = 3;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "degree 3");
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_GENERAL_DEGREE" }, FractalShaderSetup.Keywords(s));
            s.degree = 2;

            s.henriksen = true;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "Henriksen");
            Assert.IsEmpty(FractalShaderSetup.Keywords(s));
            s.henriksen = false;

            foreach (var name in new[] { "Burning Ship", "Tricorn (Mandelbar)", "Celtic" }) {
                s.family = name;
                Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), name);
                CollectionAssert.Contains(FractalShaderSetup.Keywords(s), "_DEEP_ZOOM", name);
                CollectionAssert.DoesNotContain(FractalShaderSetup.Keywords(s), "_PERTURB", name);
            }
            foreach (var name in new[] { "Phoenix", "Newton" }) {
                s.family = name;
                Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), name);
                CollectionAssert.DoesNotContain(FractalShaderSetup.Keywords(s), "_PERTURB", name);
            }
        }

        [Test]
        public void Perturbation_ModesAndRange() {
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            var s = Default();
            s.zoom = 1e-20;
            s.deepZoom = DeepZoomMode.Off;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "Off");
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL" }, FractalShaderSetup.Keywords(s));
            s.deepZoom = DeepZoomMode.On;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "On, below the threshold");
            s.zoom = 2.0;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "On, above the threshold: double-single");
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_MANDEL", "_DEEP_ZOOM" }, FractalShaderSetup.Keywords(s));

            s.deepZoom = DeepZoomMode.Auto;
            s.zoom = 0.0;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "a view of size 0");
            s.zoom = double.NaN;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "NaN");
            s.zoom = 1e-20;
            s.panX = 1e9;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "a centre outside the range of the numbers");
            s.panX = 0.0;
            s.panY = double.NaN;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "NaN in the centre");
        }

        [Test]
        public void PerturbationAvailable_DoesNotDependOnTheView_AndGivesTheSmallestSize() {
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            var s = Default();
            foreach (double zoom in new[] { 2.0, 1e-9, 1e-20, 0.0 }) {
                s.zoom = zoom;
                Assert.IsTrue(FractalShaderSetup.PerturbationAvailable(s), "zoom " + zoom);
                Assert.AreEqual(FractalShaderSetup.MinPerturbationSize, FractalShaderSetup.MinViewSize(s));
            }
            Assert.AreEqual(1e-32, FractalShaderSetup.MinPerturbationSize);
            Assert.AreEqual(1e-13, FractalShaderSetup.MinDoubleSingleSize);
            s.panX = 1e12;
            Assert.IsTrue(FractalShaderSetup.PerturbationAvailable(s), "the centre is not a condition");

            // The Julia sets of the Mandelbrot set have the path too (docs/deep-zoom/DESIGN.md, section 15).
            s = Default(); s.julia = true;
            Assert.IsTrue(FractalShaderSetup.PerturbationAvailable(s), "Julia");
            Assert.AreEqual(FractalShaderSetup.MinPerturbationSize, FractalShaderSetup.MinViewSize(s));
            s.seedX = 1e12f;
            Assert.IsTrue(FractalShaderSetup.PerturbationAvailable(s), "the seed is not a condition");
            s.deepZoom = DeepZoomMode.Off;
            Assert.IsFalse(FractalShaderSetup.PerturbationAvailable(s), "Julia, deep zoom Off");
            Assert.AreEqual(FractalShaderSetup.MinDoubleSingleSize, FractalShaderSetup.MinViewSize(s));

            // Every fractal that the perturbation path does not draw stops at the limit of double-single.
            s = Default(); s.deepZoom = DeepZoomMode.Off;
            Assert.IsFalse(FractalShaderSetup.PerturbationAvailable(s), "deep zoom Off");
            Assert.AreEqual(FractalShaderSetup.MinDoubleSingleSize, FractalShaderSetup.MinViewSize(s));
            s = Default(); s.degree = 3;
            Assert.IsFalse(FractalShaderSetup.PerturbationAvailable(s), "degree 3");
            s = Default(); s.henriksen = true;
            Assert.IsFalse(FractalShaderSetup.PerturbationAvailable(s), "Henriksen");
            foreach (var name in new[] { "Burning Ship", "Tricorn (Mandelbar)", "Celtic", "Phoenix", "Newton" }) {
                s = Default(); s.family = name;
                Assert.IsFalse(FractalShaderSetup.PerturbationAvailable(s), name);
                Assert.AreEqual(FractalShaderSetup.MinDoubleSingleSize, FractalShaderSetup.MinViewSize(s), name);
            }
        }

        // A Julia view has two more conditions (docs/deep-zoom/DESIGN.md, section 15): the seed is in the range of
        // the numbers, and each part of the centre is below 128 (the orbit of the reference point needs its
        // second value). Outside them the view has the double-single path, as before.
        [Test]
        public void Perturbation_OfAJuliaView_HasLimitsForTheSeedAndTheCentre() {
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            var s = Default();
            s.julia = true;
            s.seedX = -0.8f;
            s.seedY = 0.156f;
            s.zoom = 1e-20;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s));

            foreach (float seed in new[] { 1e9f, -1e9f, float.NaN, float.PositiveInfinity }) {
                s.seedX = seed;
                Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "seed x " + seed);
                CollectionAssert.AreEquivalent(new[] { "_JULIA", "_FORMULA_MANDEL", "_DEEP_ZOOM" }, FractalShaderSetup.Keywords(s));
                s.seedX = -0.8f;
                s.seedY = seed;
                Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "seed y " + seed);
                s.seedY = 0.156f;
            }
            s.seedX = 9.9e8f;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "a seed inside the range");
            s.seedX = -0.8f;

            Assert.AreEqual(128.0, FractalShaderSetup.PerturbationMaxJuliaCentre);
            s.panX = -127.9;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "centre 127.9");
            s.panX = -128.0;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "centre 128");
            s.panX = 0.0;
            s.panY = 300.0;
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "centre -300 i");
            // The centre is origin - pan.
            s.panY = 0.0;
            s.originX = YAFE.Numerics.DeepNumber.FromDouble(200.0);
            Assert.IsFalse(FractalShaderSetup.UsesPerturbation(s), "an origin of 200");
            s.panX = 100.0;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "origin 200 - pan 100");

            // The Mandelbrot plane does not have these limits.
            s.julia = false;
            s.originX = null;
            s.panX = -300.0;
            s.seedX = float.NaN;
            Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), "Mandelbrot plane");
        }

        // The unit of the deltas: that of section 5 for the Mandelbrot plane, and 2^-83 at all sizes for a Julia view.
        [Test]
        public void PerturbationUnit_OfAJuliaView_IsTheSameAtAllSizes() {
            var s = Default();
            foreach (double zoom in new[] { 9.9e-10, 1e-15, -1e-20, 1e-30, 1e-32 }) {
                s.zoom = zoom;
                s.julia = false;
                Assert.AreEqual(FractalShaderSetup.PerturbationUnit(System.Math.Abs(zoom)), FractalShaderSetup.PerturbationUnit(s), "Mandelbrot plane, " + zoom);
                s.julia = true;
                Assert.AreEqual(System.Math.Pow(2.0, -83), FractalShaderSetup.PerturbationUnit(s), "Julia, " + zoom);
            }
            Assert.AreEqual(System.Math.Pow(2.0, -83), FractalShaderSetup.JuliaPerturbationUnit);
            Assert.AreEqual(FractalShaderSetup.JuliaPerturbationUnit, FractalShaderSetup.PerturbationUnit(FractalShaderSetup.MinPerturbationSize),
                            "the unit of the Mandelbrot plane at its smallest view");
        }

        // The page reads the centre of its view for each frame: a deep view that does not move calculates it one
        // time and makes no new objects.
        [Test]
        public void Centre_OfADeepViewThatDoesNotMove_MakesNoObjects() {
            Assert.IsTrue(YAFE.Numerics.DeepNumber.TryParse("-0.776610592599701856564039502552994749328170321", out var x));
            Assert.IsTrue(YAFE.Numerics.DeepNumber.TryParse("0.134608961675028166056737270233057809541187496", out var y));
            var s = Default();
            s.originX = x;
            s.originY = y;
            s.zoom = 1e-30;
            s.panX = 3e-31;
            s.panY = -2e-31;
            double cx = s.CentreX, cy = s.CentreY;
            Assert.AreEqual(x.Add(-3e-31).ToDouble(), cx);
            Assert.AreEqual(y.Add(2e-31).ToDouble(), cy);
            double sum = 0.0;
            Assert.That(() => { sum += s.CentreX + s.CentreY; }, Is.Not.AllocatingGCMemory());
            Assert.AreEqual(cx + cy, sum);

            // A new pan or a new origin gives the new centre.
            s.panX = 0.25;
            Assert.AreEqual(x.Add(-0.25).ToDouble(), s.CentreX);
            s.originX = YAFE.Numerics.DeepNumber.FromDouble(1.5);
            Assert.AreEqual(1.25, s.CentreX);
            s.originX = null;
            Assert.AreEqual(-0.25, s.CentreX, "without an origin the centre is -pan");
            s.originX = x;
            Assert.AreEqual(x.Add(-0.25).ToDouble(), s.CentreX);
            s.panX = double.NaN;
            Assert.IsTrue(double.IsNaN(s.CentreX), "a pan that is not a number: no error, and no kept value");
            s.panX = 0.25;
            Assert.AreEqual(x.Add(-0.25).ToDouble(), s.CentreX);
            // A copy has its own view.
            var copy = s.Clone();
            copy.panY = 0.5;
            Assert.AreEqual(y.Add(-0.5).ToDouble(), copy.CentreY);
            Assert.AreEqual(cy, s.CentreY);
        }

        // A view with an origin (centre = origin - pan) on the float and the double-single paths: the same
        // uniforms as the view without an origin that has the same centre.
        [Test]
        public void Apply_WithAnOrigin_DrawsTheCentreOfOriginMinusPan() {
            foreach (double zoom in new[] { 2.0, 1e-8 }) {
                var plain = Default();
                plain.zoom = zoom;
                plain.panX = 0.743643887037151;
                plain.panY = -0.131825904205330;
                var withOrigin = Default();
                withOrigin.zoom = zoom;
                withOrigin.originX = YAFE.Numerics.DeepNumber.FromDouble(-0.7);
                withOrigin.originY = YAFE.Numerics.DeepNumber.FromDouble(0.1);
                withOrigin.panX = 0.743643887037151 - 0.7;
                withOrigin.panY = -0.131825904205330 + 0.1;
                Assert.AreEqual(-plain.panX, withOrigin.CentreX, 1e-15);
                Assert.AreEqual(-plain.panY, withOrigin.CentreY, 1e-15);
                Assert.AreEqual(-plain.panX, plain.CentreX, "without an origin the centre is -pan");
                Assert.AreEqual(0.25 - 0.7, withOrigin.PlaneX(0.25), 1e-15);
                Assert.AreEqual(0.25, plain.PlaneX(0.25));
                Assert.AreEqual(-0.5 + 0.1, withOrigin.PlaneY(-0.5), 1e-15);
                // A value that is not a number, or one outside the range of the numbers with many digits: no error.
                Assert.IsTrue(double.IsNaN(withOrigin.PlaneX(double.NaN)));
                Assert.IsTrue(double.IsNegativeInfinity(withOrigin.PlaneY(double.NegativeInfinity)));
                Assert.AreEqual(1e12, withOrigin.PlaneX(1e12), 1.0);

                Assert.IsFalse(FractalShaderSetup.UsesPerturbation(withOrigin), "zoom " + zoom);
                CollectionAssert.AreEquivalent(FractalShaderSetup.Keywords(plain), FractalShaderSetup.Keywords(withOrigin));
                var a = FractalShaderSetup.CreateMaterial(plain);
                var b = FractalShaderSetup.CreateMaterial(withOrigin);
                try {
                    Vector4 panA = a.GetVector("_Pan"), panB = b.GetVector("_Pan");
                    Assert.AreEqual(panA.x, panB.x, 1e-7f, "zoom " + zoom);
                    Assert.AreEqual(panA.y, panB.y, 1e-7f, "zoom " + zoom);
                    Assert.AreEqual((float)plain.panX, panA.x, "the float path of before: _Pan is the pan");
                    Vector4 ca = a.GetVector("_CenterDS"), cb = b.GetVector("_CenterDS");
                    Assert.AreEqual(DoubleSingle.Join(ca.x, ca.y), DoubleSingle.Join(cb.x, cb.y), 1e-15, "zoom " + zoom);
                    Assert.AreEqual(DoubleSingle.Join(ca.z, ca.w), DoubleSingle.Join(cb.z, cb.w), 1e-15, "zoom " + zoom);
                    Assert.AreEqual(-plain.panX, DoubleSingle.Join(ca.x, ca.y), 1e-15);
                } finally {
                    Object.DestroyImmediate(a);
                    Object.DestroyImmediate(b);
                }
            }
        }

        [Test]
        public void PerturbationUnit_IsAPowerOfTwoNearTheViewSizeTimes2To24() {
            Assert.AreEqual(System.Math.Pow(2.0, -6), FractalShaderSetup.PerturbationUnit(1e-9));       // 2^-30 <= 1e-9 < 2^-29
            Assert.AreEqual(System.Math.Pow(2.0, -76), FractalShaderSetup.PerturbationUnit(1e-30));     // 2^-100 <= 1e-30 < 2^-99
            Assert.AreEqual(System.Math.Pow(2.0, -76), FractalShaderSetup.PerturbationUnit(-1e-30));
            Assert.AreEqual(System.Math.Pow(2.0, -16), FractalShaderSetup.PerturbationUnit(System.Math.Pow(2.0, -40)));
            Assert.AreEqual(System.Math.Pow(2.0, -83), FractalShaderSetup.PerturbationUnit(1e-32));     // 2^-107 <= 1e-32 < 2^-106
            Assert.AreEqual(System.Math.Pow(2.0, -100), FractalShaderSetup.PerturbationUnit(1e-40), "not below 2^-100");
            Assert.AreEqual(1.0, FractalShaderSetup.PerturbationUnit(0.5), "not above 1");
            // The unit and 1 / unit are exact floats for every view size.
            foreach (double size in new[] { 9.9e-10, 1e-15, 1e-20, 1e-30, 1e-32, 1e-38 }) {
                double unit = FractalShaderSetup.PerturbationUnit(size);
                Assert.AreEqual(unit, (double)(float)unit, "unit of " + size);
                Assert.AreEqual(1.0 / unit, (double)(float)(1.0 / unit), "1 / unit of " + size);
                Assert.That(size / unit, Is.InRange(System.Math.Pow(2.0, -24), System.Math.Pow(2.0, -23)).Or.LessThan(System.Math.Pow(2.0, -24)), "size / unit of " + size);
            }
        }

        [Test]
        public void DeepZoom_ModesOnOff() {
            var s = Default();
            s.deepZoom = DeepZoomMode.On;
            Assert.IsTrue(FractalShaderSetup.UsesDeepZoom(s));
            s.zoom = 1e-9;
            s.deepZoom = DeepZoomMode.Off;
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s));
        }

        [Test]
        public void DeepZoom_NotForHigherDegreeHenriksenOrUnsupportedFamilies() {
            var s = Default();
            s.zoom = 1e-9;
            s.degree = 3;
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s));
            s.degree = 2;
            s.henriksen = true;
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s));
            s.henriksen = false;
            foreach (var name in new[] { "Phoenix", "Newton" }) {
                s.family = name;
                Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s), name);
            }
            foreach (var name in new[] { "Burning Ship", "Tricorn (Mandelbar)", "Celtic" }) {
                s.family = name;
                Assert.IsTrue(FractalShaderSetup.UsesDeepZoom(s), name);
            }
        }

        [Test]
        public void Henriksen_OnlyForPolynomial() {
            var s = Default();
            s.henriksen = true;
            Assert.AreEqual(FractalCatalog.ShaderHenriksen, FractalShaderSetup.ShaderName(s));
            Assert.IsEmpty(FractalShaderSetup.Keywords(s));
            s.julia = true;
            CollectionAssert.AreEquivalent(new[] { "_JULIA" }, FractalShaderSetup.Keywords(s));
            s.family = "Burning Ship";
            Assert.AreEqual(FractalCatalog.ShaderEscape, FractalShaderSetup.ShaderName(s));
        }

        [Test]
        public void Families_MapToTheirShadersAndKeywords() {
            var s = Default();
            s.family = "Burning Ship";
            CollectionAssert.AreEquivalent(new[] { "_FORMULA_BURNINGSHIP" }, FractalShaderSetup.Keywords(s));
            s.family = "Newton";
            Assert.AreEqual(FractalCatalog.ShaderNewton, FractalShaderSetup.ShaderName(s));
            Assert.IsEmpty(FractalShaderSetup.Keywords(s));
            s.family = "Phoenix";
            s.colorMode = "Orbit Trap (line)";
            Assert.AreEqual(FractalCatalog.ShaderPhoenix, FractalShaderSetup.ShaderName(s));
            CollectionAssert.AreEquivalent(new[] { "_ORBIT_TRAP" }, FractalShaderSetup.Keywords(s));
        }

        [Test]
        public void OrbitTrapModes_AddTrapKeyword() {
            var s = Default();
            s.colorMode = "Orbit Trap (point)";
            CollectionAssert.Contains(FractalShaderSetup.Keywords(s), "_ORBIT_TRAP");
            s.colorMode = "Smooth Rainbow";
            CollectionAssert.DoesNotContain(FractalShaderSetup.Keywords(s), "_ORBIT_TRAP");
        }

        [Test]
        public void Bailout_LegacyUsesThreshold_SmoothUsesLargeRadius() {
            var s = Default();
            s.threshold = 2;
            Assert.AreEqual(4f, FractalShaderSetup.BailoutSquared(s));
            s.threshold = 50;
            Assert.AreEqual(2500f, FractalShaderSetup.BailoutSquared(s));
            s.threshold = 2;
            s.colorMode = "Smooth Fire";
            Assert.AreEqual(FractalShaderSetup.SmoothBailout * FractalShaderSetup.SmoothBailout, FractalShaderSetup.BailoutSquared(s));
        }

        [Test]
        public void HenriksenTolerance_IsViewOverDetail() {
            var s = Default();
            s.zoom = 2.0;
            s.detail = 1000;
            Assert.AreEqual(0.002f, FractalShaderSetup.HenriksenTolerance(s), 1e-9f);
            s.detail = 0;
            Assert.AreEqual(2f, FractalShaderSetup.HenriksenTolerance(s), 1e-9f);
        }

        [Test]
        public void Apply_WritesShaderKeywordsAndUniforms() {
            var s = Default();
            s.julia = true;
            s.zoom = 1e-9;
            s.panX = 0.743643887037151;
            s.panY = -0.131825904205330;
            s.seedX = 0.25f;
            s.seedY = -0.5f;
            var m = FractalShaderSetup.CreateMaterial(s);
            try {
                Assert.IsNotNull(m);
                Assert.AreEqual(FractalCatalog.ShaderEscape, m.shader.name);
                CollectionAssert.AreEquivalent(new[] { "_JULIA", "_FORMULA_MANDEL", "_DEEP_ZOOM" }, m.shaderKeywords);
                Assert.AreEqual(1f, m.GetFloat("_DSOne"));
                Assert.AreEqual(1f, m.GetFloat("_Aspect"));
                Vector4 c = m.GetVector("_CenterDS");
                Assert.AreEqual(-s.panX, DoubleSingle.Join(c.x, c.y), 1e-15);
                Assert.AreEqual(-s.panY, DoubleSingle.Join(c.z, c.w), 1e-15);
                Assert.AreEqual(new Vector4(0.25f, -0.5f, 0, 0), m.GetVector("_Seed"));
                Assert.IsNotNull(m.GetTexture("_PaletteTex"));

                s.julia = false;
                s.zoom = 2;
                s.henriksen = true;
                FractalShaderSetup.Apply(m, s);
                Assert.AreEqual(FractalCatalog.ShaderHenriksen, m.shader.name);
                Assert.IsEmpty(m.shaderKeywords);
            } finally {
                Object.DestroyImmediate(m);
            }
        }
    }
}
