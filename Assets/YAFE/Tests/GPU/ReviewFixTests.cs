using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    /// Regression tests for the review of yafe/shaders-fractals @48b5c66.
    public class ReviewFixTests {

        static Fractal2DSettings S(string family, string colorMode) {
            return new Fractal2DSettings { family = family, colorMode = colorMode };
        }

        // WARNING 2: Henriksen has no orbit, so a trap colormap gave a flat exterior.
        [Test]
        public void OrbitTrap_FallsBackWhenTheShaderHasNoTrap() {
            var henriksen = S("Polynomial", "Orbit Trap (point)");
            henriksen.henriksen = true;
            Assert.IsFalse(FractalShaderSetup.UsesOrbitTrap(henriksen));
            Assert.AreEqual(ColorModeKind.SmoothTexture, FractalShaderSetup.EffectiveColorKind(henriksen));
            CollectionAssert.DoesNotContain(FractalShaderSetup.Keywords(henriksen), "_ORBIT_TRAP");

            var newton = S("Newton", "Orbit Trap (line)");
            Assert.IsFalse(FractalCatalog.FindFamily("Newton").SupportsOrbitTrap);
            Assert.AreEqual(ColorModeKind.SmoothTexture, FractalShaderSetup.EffectiveColorKind(newton));

            var escape = S("Polynomial", "Orbit Trap (point)");
            Assert.IsTrue(FractalShaderSetup.UsesOrbitTrap(escape));
            Assert.AreEqual(ColorModeKind.OrbitTrapPoint, FractalShaderSetup.EffectiveColorKind(escape));
            CollectionAssert.Contains(FractalShaderSetup.Keywords(escape), "_ORBIT_TRAP");
        }

        [Test]
        public void OrbitTrap_ApplyWritesTheEffectiveColorMode() {
            var s = S("Polynomial", "Orbit Trap (line)");
            s.henriksen = true;
            Material m = FractalShaderSetup.CreateMaterial(s);
            try {
                Assert.AreEqual((float)ColorModeKind.SmoothTexture, m.GetFloat("_ColorMode"));
            } finally {
                Object.DestroyImmediate(m);
            }
        }

        // NIT 8: Burning Ship is drawn with the imaginary axis flipped; the read-out reports the drawn c.
        [Test]
        public void BurningShip_ReadOutFlipsTheImaginaryAxis() {
            Assert.AreEqual(-0.25, FractalShaderSetup.ImaginaryFromView(S("Burning Ship", "Smooth Fire"), 0.25), 1e-15);
            Assert.AreEqual(0.25, FractalShaderSetup.ImaginaryFromView(S("Polynomial", "Smooth Fire"), 0.25), 1e-15);
            Assert.AreEqual(0.25, FractalShaderSetup.ImaginaryFromView(S("Tricorn (Mandelbar)", "Smooth Fire"), 0.25), 1e-15);
        }

        // NIT 5: power 2 Mandelbulb reaches radius 2.
        [Test]
        public void Mandelbulb_BoundCoversLowPowers() {
            Fractal3DDefinition bulb = FractalCatalog.Get3D(FractalCatalog.Find3DType("Mandelbulb"));
            Assert.GreaterOrEqual(bulb.BoundFor(2), 2f);
            Assert.GreaterOrEqual(bulb.BoundFor(3), 2f);
            Assert.AreEqual(bulb.BoundRadius, bulb.BoundFor(8));
            Fractal3DDefinition box = FractalCatalog.Get3D(FractalCatalog.Find3DType("Mandelbox"));
            Assert.AreEqual(box.BoundRadius, box.BoundFor(2), "only power-driven fractals change");
        }

        // NIT 6: Newton degree 7-8 overflowed near the origin. There z^(d-1) ~ 0 throws the first step to
        // |z| ~ 1e13..1e24; exact Newton then shrinks z by (d-1)/d per step and converges after ~230-410
        // steps. In float, z^d overflowed (Inf, then NaN) and those pixels never converged (inside colour).
        // With a 1000-iteration budget almost every pixel must converge (coloured), with no NaN/Inf.
        [Test]
        public void Newton_HighDegree_ConvergesNearTheOriginWithoutNaN() {
            foreach (int degree in new[] { 3, 7, 8 }) {
                var s = S("Newton", "Smooth Rainbow");
                s.degree = degree;
                s.zoom = 0.02;          // a small window around the origin
                s.iterations = 1000;
                Material m = FractalShaderSetup.CreateMaterial(s);
                var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGBFloat);
                try {
                    Graphics.Blit(null, rt, m);
                    RenderTexture.active = rt;
                    var tex = new Texture2D(64, 64, TextureFormat.RGBAFloat, false);
                    tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    int bad = 0, black = 0;
                    Color[] pixels = tex.GetPixels();
                    foreach (Color c in pixels) {
                        float sum = c.r + c.g + c.b;
                        if (float.IsNaN(sum) || float.IsInfinity(sum)) bad++;
                        else if (sum < 0.01f) black++;
                    }
                    Object.DestroyImmediate(tex);
                    Assert.AreEqual(0, bad, "NaN/Inf pixels for Newton degree " + degree);
                    Assert.Less(black, pixels.Length / 10, "not converged (inside colour) pixels for Newton degree " + degree);
                } finally {
                    RenderTexture.ReleaseTemporary(rt);
                    Object.DestroyImmediate(m);
                }
            }
        }
    }
}
