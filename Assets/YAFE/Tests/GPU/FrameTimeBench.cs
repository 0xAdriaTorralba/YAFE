using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    /// Frame time of the 2D GPU shaders (docs/deep-zoom/DESIGN.md, section 10). This is a measurement, not a
    /// test: it runs only when it is selected by name, and it writes its numbers to the file that the environment
    /// variable YAFE_BENCH_OUT names.
    public class FrameTimeBench {

        public const int Size = 1024;
        public const int Draws = 30;
        const int WarmUp = 5;

        public static Fractal2DSettings View(double centreX, double centreY, double width, int iterations) {
            return new Fractal2DSettings { panX = -centreX, panY = -centreY, zoom = width, iterations = iterations };
        }

        /// Median, smallest and largest time in milliseconds of Draws draws of a Size x Size image, each with
        /// a read-back that waits for the GPU.
        public static double[] Measure(Material material) {
            var target = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var copy = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            var times = new List<double>();
            try {
                var watch = new Stopwatch();
                for (int i = 0; i < WarmUp + Draws; i++) {
                    watch.Restart();
                    Graphics.Blit(null, target, material);
                    RenderTexture.active = target;
                    copy.ReadPixels(new Rect(0, 0, 4, 4), 0, 0);
                    watch.Stop();
                    if (i >= WarmUp) times.Add(watch.Elapsed.TotalMilliseconds);
                }
            } finally {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(copy);
            }
            times.Sort();
            return new[] { 0.5 * (times[Draws / 2 - 1] + times[Draws / 2]), times[0], times[times.Count - 1] };
        }

        public static string Line(string name, Fractal2DSettings s, double[] t) {
            return string.Format(CultureInfo.InvariantCulture, "{0,-28} median {1,8:F3} ms  min {2,8:F3}  max {3,8:F3}  [{4}]",
                                 name, t[0], t[1], t[2], string.Join(" ", FractalShaderSetup.Keywords(s)));
        }

        [Test, Explicit("A measurement: set YAFE_BENCH_OUT and select the test by name.")]
        public void FrameTime_OfTheNormalZoom() {
            string output = Environment.GetEnvironmentVariable("YAFE_BENCH_OUT");
            if (string.IsNullOrEmpty(output)) Assert.Ignore("YAFE_BENCH_OUT is not set");
            var views = new List<KeyValuePair<string, Fractal2DSettings>> {
                new KeyValuePair<string, Fractal2DSettings>("whole set (float)", View(-0.5, 0.0, 3.0, 500)),
                new KeyValuePair<string, Fractal2DSettings>("seahorse 1e-2 (float)", View(-0.745, 0.11, 1e-2, 500)),
                new KeyValuePair<string, Fractal2DSettings>("seahorse 1e-6 (double-single)", View(-0.743643887037151, 0.131825904205330, 1e-6, 500)),
            };
            var lines = new List<string>();
            // Three rounds: the Mac runs other work, and the rounds show how much the numbers move.
            for (int round = 1; round <= 3; round++) {
                foreach (var view in views) {
                    Material material = FractalShaderSetup.CreateMaterial(view.Value);
                    Assert.IsNotNull(material, view.Key);
                    try {
                        lines.Add("round " + round + "  " + Line(view.Key, view.Value, Measure(material)));
                    } finally {
                        UnityEngine.Object.DestroyImmediate(material);
                    }
                }
            }
            File.AppendAllLines(output, lines);
        }
    }
}
