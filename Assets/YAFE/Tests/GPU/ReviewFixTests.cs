using NUnit.Framework;
using UnityEngine;
using YAFE.GPU.TestShared;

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
            GpuTestGuard.RequireGraphicsDevice();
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

        // Re-review N-b: the old zero-derivative guard shifted every |z| < ~0.005 by (1e-3, 1e-3), so a
        // zoom on the origin showed one basin (a shifted copy). Exact Newton sends points near 0 to
        // different roots by angle, so an origin zoom at degree 8 must show many root colours.
        [Test]
        public void Newton_OriginZoom_ShowsManyBasins() {
            GpuTestGuard.RequireGraphicsDevice();
            var s = S("Newton", "Smooth Rainbow");
            s.degree = 8;
            s.zoom = 1e-3;
            s.iterations = 1000;
            Material m = FractalShaderSetup.CreateMaterial(s);
            var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32);
            try {
                Graphics.Blit(null, rt, m);
                RenderTexture.active = rt;
                var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                var colours = new System.Collections.Generic.HashSet<int>();
                int black = 0;
                foreach (Color32 c in tex.GetPixels32()) {
                    if (c.r + c.g + c.b < 8) { black++; continue; }
                    colours.Add((c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3));
                }
                Object.DestroyImmediate(tex);
                Assert.Less(black, 64 * 64 / 10, "not converged pixels");
                Assert.GreaterOrEqual(colours.Count, 6, "root colours in an origin zoom at degree 8");
            } finally {
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(m);
            }
        }

        // Local issue 63: the screen stays on while the colours cycle. The cycling adds to the palette offset
        // (yafe_cycle), so the rule must say "moves" exactly where another offset gives another picture.
        [Test]
        public void ColoursMove_SaysWhereTheCyclingChangesThePicture() {
            GpuTestGuard.RequireGraphicsDevice();
            foreach (var family in FractalCatalog.Families2D)
                foreach (string mode in new[] { "Colormap 1 (Sin)", "Colormap 2 (Cos)", "Colormap 3 (Tan)", "Smooth Rainbow", "Smooth Ultra (gradient)", "Orbit Trap (point)" })
                    foreach (InsideMode inside in new[] { InsideMode.Black, InsideMode.Orbit })
                        foreach (bool henriksen in new[] { false, true }) {
                            var s = S(family.DisplayName, mode);
                            s.inside = inside;
                            s.henriksen = henriksen;
                            s.iterations = 60;
                            string what = family.DisplayName + ", " + mode + ", " + inside + (henriksen ? ", Henriksen" : "");
                            Assert.IsFalse(FractalShaderSetup.ColoursMove(s), what + ": no cycling");
                            Color32[] first = Picture(s);
                            s.paletteOffset = 0.37f;
                            bool moves = false;
                            Color32[] second = Picture(s);
                            for (int k = 0; k < first.Length && !moves; k++)
                                moves = first[k].r != second[k].r || first[k].g != second[k].g || first[k].b != second[k].b;
                            s.cycleSpeed = 0.1f;
                            Assert.AreEqual(moves, FractalShaderSetup.ColoursMove(s), what);
                        }
        }

        static Color32[] Picture(Fractal2DSettings s) {
            Material m = FractalShaderSetup.CreateMaterial(s);
            var rt = RenderTexture.GetTemporary(32, 32, 0, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            try {
                Graphics.Blit(null, rt, m);
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 32, 32), 0, 0);
                return tex.GetPixels32();
            } finally {
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(m);
            }
        }
    }
}
