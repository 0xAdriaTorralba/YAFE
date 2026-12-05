using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using YAFE.GPU;

namespace YAFE.Verify.GPU {

    /// Runs Hidden/YAFE/DSProbe on the GPU and compares the double-single results with C# doubles.
    /// Exit code 0 when ds_add keeps the per-pixel offsets (error <= 1e-13 relative to the step).
    public static class DoubleSingleProbe {

        [MenuItem("YAFE/Verify/Double-single probe")]
        public static void Run() {
            int failures = 0;
            var sb = new StringBuilder();
            try {
                Directory.CreateDirectory(GpuFractalRenderVerify.OutDir());
                var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/YAFE/Tests/GPU/Shaders/DSProbe.shader");
                var m = new Material(shader);
                const int W = 16;
                double baseValue = -0.743643887037151;
                float step = 1e-11f;
                Vector4 b = DoubleSingle.SplitPair(baseValue, 0);
                m.SetVector("_Base", new Vector4(b.x, b.y, 0, 0));
                m.SetFloat("_Step", step);
                m.SetFloat("_Width", W);
                m.SetFloat("_DSOne", 1f);
                var rt = new RenderTexture(W, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                rt.Create();
                Graphics.Blit(null, rt, m);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(W, 1, TextureFormat.RGBAFloat, false, true);
                tex.ReadPixels(new Rect(0, 0, W, 1), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                Color[] px = tex.GetPixels();
                sb.AppendLine("graphics: " + SystemInfo.graphicsDeviceType);
                for (int i = 0; i < W; i++) {
                    double expected = baseValue + i * (double)step;
                    double got = (double)px[i].r + (double)px[i].g;
                    double err = Math.Abs(got - expected);
                    double twoSumExpected = (double)b.x + (double)(i * step) - (double)(float)((double)b.x + (double)(i * step));
                    sb.AppendLine(string.Format("i={0,2} add.hi={1:R} add.lo={2:R} err={3:E2} twoSum.lo={4:R} (exp {5:R}) mul.lo={6:R}",
                        i, px[i].r, px[i].g, err, px[i].b, twoSumExpected, px[i].a));
                    if (err > 1e-15) failures++;
                    if (i == 0) {
                        // ds_mul(base, base): hi is the rounded float product, lo carries the rest.
                        double square = (double)b.x * b.x + 2.0 * (double)b.x * b.y;
                        double mulGot = (double)(float)((double)b.x * b.x) + (double)px[i].a;
                        double mulErr = Math.Abs(mulGot - square);
                        sb.AppendLine(string.Format("ds_mul(base, base) error = {0:E2} (float alone: {1:E2})",
                            mulErr, Math.Abs((double)(float)((double)b.x * b.x) - square)));
                        if (mulErr > 1e-14) failures++;
                    }
                }
                File.WriteAllText(Path.Combine(GpuFractalRenderVerify.OutDir(), "ds_probe.txt"), sb.ToString());
                Debug.Log("YAFE DS probe (" + failures + " failures):\n" + sb);
            } catch (Exception e) {
                Debug.LogException(e);
                failures++;
            }
            if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
