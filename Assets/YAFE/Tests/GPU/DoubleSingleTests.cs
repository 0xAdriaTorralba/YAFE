using System;
using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    public class DoubleSingleTests {

        static double Ulp(float f) {
            float next = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(Math.Abs(f)) + 1);
            return (double)next - Math.Abs(f);
        }

        [Test]
        public void Split_HiIsRoundedFloat_LoIsTheRemainder() {
            double v = -0.743643887037151;
            float hi, lo;
            DoubleSingle.Split(v, out hi, out lo);
            Assert.AreEqual((float)v, hi);
            Assert.LessOrEqual(Math.Abs((double)lo), Ulp(hi) * 0.5 + 1e-30);
        }

        [Test]
        public void Split_JoinKeepsAbout48Bits() {
            var rng = new System.Random(1234);
            for (int i = 0; i < 10000; i++) {
                double v = (rng.NextDouble() * 4.0 - 2.0) * Math.Pow(10, -rng.Next(0, 6));
                float hi, lo;
                DoubleSingle.Split(v, out hi, out lo);
                double back = DoubleSingle.Join(hi, lo);
                // float has 24 bits; hi + lo carries ~48 bits -> relative error <= 2^-47.
                Assert.LessOrEqual(Math.Abs(back - v), Math.Abs(v) * Math.Pow(2, -47) + 1e-300, "v=" + v.ToString("R"));
            }
        }

        [Test]
        public void Split_ResolvesDeepZoomPixelSteps() {
            // At zoom 1e-9 over ~1000 pixels a pixel is 1e-12; plain float cannot separate the centres, hi+lo can.
            double centre = -0.743643887037151;
            double pixel = 1e-12;
            float aHi, aLo, bHi, bLo;
            DoubleSingle.Split(centre, out aHi, out aLo);
            DoubleSingle.Split(centre + pixel, out bHi, out bLo);
            Assert.AreEqual((float)centre, (float)(centre + pixel), "float alone collapses both pixels");
            double diff = DoubleSingle.Join(bHi, bLo) - DoubleSingle.Join(aHi, aLo);
            Assert.AreEqual(pixel, diff, pixel * 0.01);
        }

        [Test]
        public void SplitPair_UsesCenterDSLayout() {
            Vector4 p = DoubleSingle.SplitPair(0.1, -0.2);
            Assert.AreEqual(0.1, DoubleSingle.Join(p.x, p.y), 1e-16);
            Assert.AreEqual(-0.2, DoubleSingle.Join(p.z, p.w), 1e-16);
            Assert.AreEqual((float)0.1, p.x);
            Assert.AreEqual((float)-0.2, p.z);
        }

        [Test]
        public void Split_ExactFloatsHaveZeroLo() {
            float hi, lo;
            DoubleSingle.Split(0.5, out hi, out lo);
            Assert.AreEqual(0.5f, hi);
            Assert.AreEqual(0f, lo);
        }
    }

    public class PaletteLibraryTests {

        [Test]
        public void Evaluate_HitsGradientKeys() {
            foreach (var p in FractalCatalog.Palettes) {
                Assert.AreEqual(p.GradientColors.Length, p.GradientPositions.Length, p.Name);
                for (int k = 0; k < p.GradientPositions.Length; k++) {
                    Color c = PaletteLibrary.Evaluate(p, p.GradientPositions[k]);
                    Assert.AreEqual(p.GradientColors[k].r, c.r, 1e-5f, p.Name);
                    Assert.AreEqual(p.GradientColors[k].g, c.g, 1e-5f, p.Name);
                    Assert.AreEqual(p.GradientColors[k].b, c.b, 1e-5f, p.Name);
                }
            }
        }

        [Test]
        public void Texture_Is256x1Repeat() {
            Texture2D t = PaletteLibrary.GetTexture(FractalCatalog.FindPalette("Ultra"));
            Assert.AreEqual(PaletteLibrary.Width, t.width);
            Assert.AreEqual(1, t.height);
            Assert.AreEqual(TextureWrapMode.Repeat, t.wrapMode);
            Assert.AreSame(t, PaletteLibrary.GetTexture(FractalCatalog.FindPalette("Ultra")), "cached");
        }

        [Test]
        public void CosinePalette_StaysInRange() {
            foreach (var p in FractalCatalog.Palettes) {
                for (float t = 0f; t <= 1f; t += 0.01f) {
                    Color c = PaletteLibrary.EvaluateCosine(p, t);
                    Assert.That(c.r, Is.InRange(-0.001f, 1.001f), p.Name);
                    Assert.That(c.g, Is.InRange(-0.001f, 1.001f), p.Name);
                    Assert.That(c.b, Is.InRange(-0.001f, 1.001f), p.Name);
                }
            }
        }
    }
}
