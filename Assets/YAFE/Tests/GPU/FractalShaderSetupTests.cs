using System.Linq;
using NUnit.Framework;
using UnityEngine;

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
