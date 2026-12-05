using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    public class FractalCatalogTests {

        [Test]
        public void Families2D_FirstIsPolynomial_NamesUnique() {
            Assert.AreEqual("Polynomial", FractalCatalog.Families2D[0].DisplayName);
            var names = FractalCatalog.FamilyNames();
            Assert.AreEqual(names.Count, names.Distinct().Count());
            CollectionAssert.IsSubsetOf(
                new[] { "Polynomial", "Burning Ship", "Tricorn (Mandelbar)", "Celtic", "Phoenix", "Newton" }, names);
        }

        [Test]
        public void Families2D_HaveShaderAndValidDegreeRange() {
            foreach (var f in FractalCatalog.Families2D) {
                Assert.IsFalse(string.IsNullOrEmpty(f.ShaderName), f.DisplayName);
                Assert.LessOrEqual(f.MinDegree, f.DefaultDegree, f.DisplayName);
                Assert.LessOrEqual(f.DefaultDegree, f.MaxDegree, f.DisplayName);
                Assert.LessOrEqual(f.MaxDegree, 8, f.DisplayName + ": cpowi supports degree <= 8");
                if (f.ShaderName == FractalCatalog.ShaderEscape) {
                    StringAssert.StartsWith("_FORMULA_", f.FormulaKeyword, f.DisplayName);
                }
            }
            Assert.AreEqual(8, FractalCatalog.FindFamily("Polynomial").MaxDegree, "Multibrot up to degree 8");
        }

        [Test]
        public void FindFamily_UnknownFallsBackToPolynomial() {
            Assert.AreEqual("Polynomial", FractalCatalog.FindFamily("does not exist").DisplayName);
            Assert.AreEqual("Polynomial", FractalCatalog.FindFamily(null).DisplayName);
            Assert.AreEqual(Formula2D.Newton, FractalCatalog.FindFamily("Newton").Formula);
        }

        [Test]
        public void ColorModes_KeepLegacyNamesAndOrder() {
            // The scene and the CPU tab use these exact captions.
            Assert.AreEqual("Colormap 1 (Sin)", FractalCatalog.ColorModes2D[0].DisplayName);
            Assert.AreEqual("Colormap 2 (Cos)", FractalCatalog.ColorModes2D[1].DisplayName);
            Assert.AreEqual("Colormap 3 (Tan)", FractalCatalog.ColorModes2D[2].DisplayName);
            Assert.AreEqual(ColorModeKind.LegacySin, FractalCatalog.ColorModes2D[0].Kind);
            var names = FractalCatalog.ColorModeNames();
            Assert.AreEqual(names.Count, names.Distinct().Count());
        }

        [Test]
        public void ColorModes_ReferenceExistingPalettes() {
            var paletteNames = FractalCatalog.Palettes.Select(p => p.Name).ToList();
            foreach (var mode in FractalCatalog.ColorModes2D) {
                CollectionAssert.Contains(paletteNames, mode.PaletteName, mode.DisplayName);
            }
            Assert.IsTrue(FractalCatalog.ColorModes2D.Any(m => m.Kind == ColorModeKind.OrbitTrapPoint));
            Assert.IsTrue(FractalCatalog.ColorModes2D.Any(m => m.Kind == ColorModeKind.OrbitTrapLine));
            Assert.IsTrue(FractalCatalog.ColorModes2D.Any(m => m.Kind == ColorModeKind.SmoothTexture));
            Assert.IsTrue(FractalCatalog.ColorModes2D.Any(m => m.Kind == ColorModeKind.SmoothCosine));
        }

        [Test]
        public void Fractals3D_KeepLegacyTypeIndices() {
            // RaymarchController.type 1..3 were Mandelbulb, Sierpinski, Menger Sponge in the master scene.
            Assert.AreEqual("Mandelbulb", FractalCatalog.Get3D(1).DisplayName);
            Assert.AreEqual("Sierpinski", FractalCatalog.Get3D(2).DisplayName);
            Assert.AreEqual("Menger Sponge", FractalCatalog.Get3D(3).DisplayName);
            var names = FractalCatalog.Fractal3DNames();
            CollectionAssert.IsSubsetOf(new[] { "Mandelbox", "Quaternion Julia", "Kaleidoscopic IFS" }, names);
            Assert.AreEqual(names.Count, names.Distinct().Count());
            Assert.AreEqual(FractalCatalog.Fractals3D.Length,
                FractalCatalog.Fractals3D.Select(f => f.Keyword).Distinct().Count());
        }

        [Test]
        public void Fractals3D_TypeLookupRoundTripsAndClamps() {
            for (int type = 1; type <= FractalCatalog.Fractals3D.Length; type++) {
                Assert.AreEqual(type, FractalCatalog.Find3DType(FractalCatalog.Get3D(type).DisplayName));
            }
            Assert.AreEqual("Mandelbulb", FractalCatalog.Get3D(0).DisplayName);
            Assert.AreEqual(FractalCatalog.Fractals3D.Last().DisplayName, FractalCatalog.Get3D(99).DisplayName);
            Assert.AreEqual(1, FractalCatalog.Find3DType("unknown"));
        }

        [Test]
        public void Options_HaveUniqueNamesAndShortcuts() {
            var keys = FractalCatalog.Options.Select(o => o.Scope + "/" + o.Name).ToList();
            Assert.AreEqual(keys.Count, keys.Distinct().Count());
            foreach (var o in FractalCatalog.Options) {
                Assert.IsFalse(string.IsNullOrEmpty(o.Shortcut), o.Name);
                Assert.LessOrEqual(o.Min, o.Default, o.Name);
                Assert.LessOrEqual(o.Default, o.Max, o.Name);
            }
        }

        [Test]
        public void Algorithms_HenriksenDetection() {
            Assert.IsTrue(FractalCatalog.IsHenriksen("Henriksen Algorithm"));
            Assert.IsFalse(FractalCatalog.IsHenriksen("Escape Algorithm"));
            Assert.IsFalse(FractalCatalog.IsHenriksen(null));
        }

        [Test]
        public void Shaders_ExistAndDeclareTheCatalogKeywords() {
            var shaderNames = new HashSet<string> {
                FractalCatalog.ShaderEscape, FractalCatalog.ShaderPhoenix,
                FractalCatalog.ShaderNewton, FractalCatalog.ShaderHenriksen, FractalCatalog.Shader3D
            };
            foreach (var name in shaderNames) {
                var shader = Shader.Find(name);
                Assert.IsNotNull(shader, name);
                Assert.IsTrue(shader.isSupported, name + " is not supported on this graphics API");
            }
            var escape = Shader.Find(FractalCatalog.ShaderEscape);
            foreach (var f in FractalCatalog.Families2D.Where(f => f.ShaderName == FractalCatalog.ShaderEscape)) {
                Assert.IsTrue(escape.keywordSpace.FindKeyword(f.FormulaKeyword).isValid, f.FormulaKeyword);
            }
            foreach (var k in new[] { "_JULIA", "_GENERAL_DEGREE", "_DEEP_ZOOM", "_ORBIT_TRAP" }) {
                Assert.IsTrue(escape.keywordSpace.FindKeyword(k).isValid, k);
            }
            var raymarch = Shader.Find(FractalCatalog.Shader3D);
            foreach (var f in FractalCatalog.Fractals3D) {
                Assert.IsTrue(raymarch.keywordSpace.FindKeyword(f.Keyword).isValid, f.Keyword);
            }
            Assert.IsTrue(raymarch.keywordSpace.FindKeyword("_SOFT_SHADOWS").isValid);
            Assert.IsTrue(raymarch.keywordSpace.FindKeyword("_AMBIENT_OCCLUSION").isValid);
        }
    }
}
