using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace YAFE.GPU.Tests {

    /// Runs Hidden/YAFE/DSProbe on the GPU and compares the double-single results with C# doubles. A shader compiler
    /// that simplifies the error terms of YAFEDoubleSingle.cginc breaks deep zoom; only a run on the GPU shows it.
    public class DoubleSingleGpuTests {

        const string ProbeShader = "Assets/YAFE/Tests/GPU/Shaders/DSProbe.shader";
        const int Width = 16;
        const double BaseValue = -0.743643887037151;
        const float Step = 1e-11f;

        Vector4 split;
        Color[] pixels;

        [OneTimeSetUp]
        public void RunProbe() {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ProbeShader);
            Assert.IsNotNull(shader, ProbeShader);
            if (!shader.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat)) {
                Assert.Ignore("needs a graphics device with float render textures");
            }
            split = DoubleSingle.SplitPair(BaseValue, 0);
            var material = new Material(shader);
            var target = new RenderTexture(Width, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var copy = new Texture2D(Width, 1, TextureFormat.RGBAFloat, false, true);
            var previous = RenderTexture.active;
            try {
                material.SetVector("_Base", new Vector4(split.x, split.y, 0, 0));
                material.SetFloat("_Step", Step);
                material.SetFloat("_Width", Width);
                material.SetFloat("_DSOne", 1f);
                Graphics.Blit(null, target, material);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, Width, 1), 0, 0);
                copy.Apply();
                pixels = copy.GetPixels();
            } finally {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void Add_KeepsTheOffsetOfEveryPixel() {
            for (int i = 0; i < Width; i++) {
                double expected = BaseValue + i * (double)Step;
                double actual = (double)pixels[i].r + pixels[i].g;
                Assert.AreEqual(expected, actual, 1e-15, "pixel " + i);
            }
        }

        [Test]
        public void Multiply_KeepsTheRestOfTheFloatProduct() {
            double hi = split.x, lo = split.y;
            double square = hi * hi + 2.0 * hi * lo;
            double actual = (double)(float)(hi * hi) + pixels[0].a;
            Assert.AreEqual(square, actual, 1e-14);
        }
    }
}
