using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using YAFE.Numerics;

namespace YAFE.GPU.Tests {

    /// Frame time of the 2D GPU shaders (docs/deep-zoom/DESIGN.md, section 10). These are measurements, not
    /// tests: they run only when they are selected by name, and they write their numbers to the file that the
    /// environment variable YAFE_BENCH_OUT names.
    public class FrameTimeBench {

        public const int Size = 1024;
        public const int Draws = 30;
        const int WarmUp = 5;

        public static Fractal2DSettings View(double centreX, double centreY, double width, int iterations) {
            return new Fractal2DSettings { panX = -centreX, panY = -centreY, zoom = width, iterations = iterations };
        }

        /// Median, smallest and largest time in milliseconds of Draws draws of a Size x Size image, each with
        /// a read-back that waits for the GPU.
        public static double[] Measure(Material material, int size = Size) {
            var target = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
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
            return string.Format(CultureInfo.InvariantCulture, "{0,-34} median {1,8:F3} ms  min {2,8:F3}  max {3,8:F3}  [{4}]",
                                 name, t[0], t[1], t[2], string.Join(" ", FractalShaderSetup.Keywords(s)));
        }

        static string Output() {
            string output = Environment.GetEnvironmentVariable("YAFE_BENCH_OUT");
            if (string.IsNullOrEmpty(output)) Assert.Ignore("YAFE_BENCH_OUT is not set");
            return output;
        }

        static List<KeyValuePair<string, Fractal2DSettings>> NormalViews() {
            return new List<KeyValuePair<string, Fractal2DSettings>> {
                new KeyValuePair<string, Fractal2DSettings>("whole set (float)", View(-0.5, 0.0, 3.0, 500)),
                new KeyValuePair<string, Fractal2DSettings>("seahorse 1e-2 (float)", View(-0.745, 0.11, 1e-2, 500)),
                new KeyValuePair<string, Fractal2DSettings>("seahorse 1e-6 (double-single)", View(-0.743643887037151, 0.131825904205330, 1e-6, 500)),
                // A view of a Julia set (docs/deep-zoom/DESIGN.md, section 15): the dust seed at its bar point.
                new KeyValuePair<string, Fractal2DSettings>("julia dust 1e-6 (double-single)", JuliaView(-0.52750312452805108, 0.075912179483787049, 1e-6, 500)),
            };
        }

        static Fractal2DSettings JuliaView(double centreX, double centreY, double width, int iterations) {
            Fractal2DSettings s = View(centreX, centreY, width, iterations);
            s.julia = true;
            s.seedX = -0.8f;
            s.seedY = 0.156f;
            return s;
        }

        /// The views of the normal zoom. With YAFE_BENCH_SHADER_B (the name of a second shader, for example a
        /// copy of the escape shader of an older commit) each view is measured with the two shaders in turn,
        /// with the same uniforms and keywords: the two numbers of a pair are from the same minute.
        [Test, Explicit("A measurement: set YAFE_BENCH_OUT and select the test by name.")]
        public void FrameTime_OfTheNormalZoom() {
            string output = Output();
            string nameB = Environment.GetEnvironmentVariable("YAFE_BENCH_SHADER_B");
            Shader shaderB = string.IsNullOrEmpty(nameB) ? null : Shader.Find(nameB);
            if (!string.IsNullOrEmpty(nameB)) Assert.IsNotNull(shaderB, "shader " + nameB);
            var lines = new List<string>();
            // Several rounds: the Mac runs other work, and the rounds show how much the numbers move.
            int rounds = shaderB != null ? 7 : 3;
            for (int round = 1; round <= rounds; round++) {
                foreach (var view in NormalViews()) {
                    Material material = FractalShaderSetup.CreateMaterial(view.Value);
                    Assert.IsNotNull(material, view.Key);
                    Material materialB = null;
                    try {
                        if (shaderB != null) materialB = SameUniforms(shaderB, material);
                        // The order changes with the round: a draw that follows another one has no advantage.
                        if (materialB != null && round % 2 == 0) lines.Add("round " + round + "  " + Line("B " + view.Key, view.Value, Measure(materialB)));
                        lines.Add("round " + round + "  " + Line((shaderB != null ? "A " : "") + view.Key, view.Value, Measure(material)));
                        if (materialB != null && round % 2 == 1) lines.Add("round " + round + "  " + Line("B " + view.Key, view.Value, Measure(materialB)));
                    } finally {
                        UnityEngine.Object.DestroyImmediate(material);
                        if (materialB != null) UnityEngine.Object.DestroyImmediate(materialB);
                    }
                }
            }
            File.AppendAllLines(output, lines);
        }

        // The uniforms that FractalShaderSetup.Apply writes for a view of the normal zoom. A material does not keep
        // them when its shader changes (the shader does not declare them as properties), so they are copied by name.
        static readonly string[] Floats = {
            "_DSOne", "_Aspect", "_Iterations", "_BailoutSq", "_Degree", "_LogDegree", "_HenriksenTol", "_ColorMode",
            "_PaletteOffset", "_PaletteScale", "_CycleSpeed", "_InsideMode",
        };
        static readonly string[] Vectors = {
            "_Zoom", "_Pan", "_CenterDS", "_Seed", "_PhoenixP", "_CosA", "_CosB", "_CosC", "_CosD", "_InsideColor", "_TrapParams",
        };

        static Material SameUniforms(Shader shader, Material from) {
            var m = new Material(shader);
            m.hideFlags = HideFlags.DontSave;
            m.shaderKeywords = from.shaderKeywords;
            foreach (string name in Floats) m.SetFloat(name, from.GetFloat(name));
            foreach (string name in Vectors) m.SetVector(name, from.GetVector(name));
            m.SetTexture("_PaletteTex", from.GetTexture("_PaletteTex"));
            Assert.AreEqual(from.GetFloat("_Iterations"), m.GetFloat("_Iterations"), "the copy has the iteration limit");
            return m;
        }

        // The uniforms of the perturbation path that the shader of before the skip of iterations has too.
        static readonly string[] DeepVectors = {
            "_RefInfo", "_RefStart", "_PerturbView", "_PerturbGrid", "_PerturbStep", "_PerturbUnit",
        };

        /// The skip of iterations (docs/deep-zoom/DESIGN.md, section 16, bars 1 to 3): each view with the skip (A), with
        /// the same shader and the switch off (A0), and with the shader that YAFE_BENCH_SHADER_B names (B, the escape
        /// shader of before), in turn, 7 rounds, 512 x 512 pixels. Then the time of a new orbit with its series.
        [Test, Explicit("A measurement: set YAFE_BENCH_OUT and select the test by name.")]
        public void FrameTime_OfTheSkip() {
            string output = Output();
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            string nameB = Environment.GetEnvironmentVariable("YAFE_BENCH_SHADER_B");
            Shader shaderB = string.IsNullOrEmpty(nameB) ? null : Shader.Find(nameB);
            if (!string.IsNullOrEmpty(nameB)) Assert.IsNotNull(shaderB, "shader " + nameB);
            const int rounds = 7, size = 512;
            var lines = new List<string>();
            var views = new List<DeepView> {
                DeepZoomViews.HighCounts[0], DeepZoomViews.Find(DeepZoomViews.Bar, "seahorse_1e-30"),
                DeepZoomViews.Find(DeepZoomViews.Bar, "seahorse_1e-15"), DeepZoomViews.Find(DeepZoomViews.Bar, "minibrot_1e-30"),
            };
            var medians = new Dictionary<string, List<double>>();
            try {
                for (int round = 1; round <= rounds; round++) {
                    foreach (DeepView view in views) {
                        Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
                        FractalShaderSetup.SkipIterations = true;
                        Material skipped = FractalShaderSetup.CreateMaterial(s);
                        FractalShaderSetup.SkipIterations = false;
                        Material without = FractalShaderSetup.CreateMaterial(s), before = null;
                        try {
                            Assert.Greater(skipped.GetVector("_SeriesInfo").x, 0f, view.Name);
                            Assert.AreEqual(0f, without.GetVector("_SeriesInfo").x, view.Name);
                            var kinds = new List<KeyValuePair<string, Material>> {
                                new KeyValuePair<string, Material>("A ", skipped), new KeyValuePair<string, Material>("A0", without),
                            };
                            if (shaderB != null) {
                                before = SameUniforms(shaderB, without);
                                foreach (string name in DeepVectors) before.SetVector(name, without.GetVector(name));
                                before.SetTexture("_RefTex", s.Orbit.Texture);     // GetTexture gives null: it is no property
                                kinds.Add(new KeyValuePair<string, Material>("B ", before));
                                if (round == 1) CollectionAssert.AreEqual(Counts(without), Counts(before), view.Name + ": B draws the picture of A0");
                            }
                            for (int i = 0; i < kinds.Count; i++) {
                                // The order changes with the round.
                                var kind = kinds[(i + round) % kinds.Count];
                                double[] t = Measure(kind.Value, size);
                                string key = kind.Key + " " + view.Name;
                                lines.Add("round " + round + "  " + Line(key, s, t));
                                if (!medians.ContainsKey(key)) medians[key] = new List<double>();
                                medians[key].Add(t[0]);
                            }
                        } finally {
                            UnityEngine.Object.DestroyImmediate(skipped);
                            UnityEngine.Object.DestroyImmediate(without);
                            if (before != null) UnityEngine.Object.DestroyImmediate(before);
                            s.ReleaseOrbit();
                        }
                    }
                }
                foreach (var pair in medians) {
                    pair.Value.Sort();
                    lines.Add(string.Format(CultureInfo.InvariantCulture, "median of {0} rounds  {1,-24} {2,9:F3} ms", rounds, pair.Key, pair.Value[rounds / 2]));
                }

                // A new view: the orbit, the series, the uploads and one draw with a read-back.
                // "Before" is the switch off: the loop from iteration 0. The two are in turn; the first pair is not counted.
                var all = new[] { new List<double>(), new List<double>() };
                var orbits = new[] { new List<double>(), new List<double>() };
                var series = new[] { new List<double>(), new List<double>() };
                for (int i = 0; i < 10; i++) {
                    for (int turn = 0; turn < 2; turn++) {
                        int kind = (i + turn) % 2;      // 0 = with the skip, 1 = without it
                        FractalShaderSetup.SkipIterations = kind == 0;
                        Fractal2DSettings s = DeepZoomViews.Settings(views[0], 2);
                        var watch = Stopwatch.StartNew();
                        Material m = FractalShaderSetup.CreateMaterial(s);
                        DrawOnce(m, size);
                        if (i > 0) {
                            all[kind].Add(watch.Elapsed.TotalMilliseconds);
                            orbits[kind].Add(s.Orbit.LastBuildMilliseconds);
                            series[kind].Add(s.Orbit.LastSeriesMilliseconds);
                        }
                        UnityEngine.Object.DestroyImmediate(m);
                        s.ReleaseOrbit();
                    }
                }
                for (int kind = 0; kind < 2; kind++) {
                    all[kind].Sort();
                    orbits[kind].Sort();
                    series[kind].Sort();
                    lines.Add(string.Format(CultureInfo.InvariantCulture,
                        "new view {0}, skip {1}: all median {2:F3} ms  min {3:F3}  orbit median {4:F3}  min {5:F3}  series median {6:F3}  min {7:F3}",
                        views[0].Name, kind == 0 ? "on" : "off", all[kind][4], all[kind][0], orbits[kind][4], orbits[kind][0],
                        series[kind][4], series[kind][0]));
                }

                // The series alone, in one object, as in a pan: no first call in it.
                FractalShaderSetup.SkipIterations = true;
                Fractal2DSettings pan = DeepZoomViews.Settings(views[0], 2);
                try {
                    UnityEngine.Object.DestroyImmediate(FractalShaderSetup.CreateMaterial(pan));
                    var times = new List<double>();
                    double radius = Math.Sqrt(0.5) * pan.zoom;
                    for (int i = 0; i < 60; i++) {
                        // Another iteration limit than the call before, so each call calculates.
                        pan.Orbit.Series(radius, 2.0, pan.iterations - 1 + i % 2);
                        times.Add(pan.Orbit.LastSeriesMilliseconds);
                    }
                    Assert.AreEqual(61, pan.Orbit.SeriesBuilds, "each of the 60 is a new calculation");
                    times.Sort();
                    lines.Add(string.Format(CultureInfo.InvariantCulture, "series of {0} alone: median {1:F3} ms  min {2:F3}  max {3:F3} (60 times)",
                                            views[0].Name, times[30], times[0], times[59]));
                } finally {
                    pan.ReleaseOrbit();
                }
            } finally {
                FractalShaderSetup.SkipIterations = true;
            }
            File.AppendAllLines(output, lines);
        }

        // The probe output of the loop (count, escaped, Re z, Im z) for 64 x 64 pixels.
        static float[] Counts(Material material) {
            var image = new RawImage { Width = 64, Height = 64, Values = new float[4 * 64 * 64] };
            float mode = material.GetFloat("_ColorMode");
            material.SetFloat("_ColorMode", -1f);
            DeepZoomViews.DrawPart(material, new YAFE.Export.PixelRect(0, 0, 64, 64), image);
            material.SetFloat("_ColorMode", mode);
            return image.Values;
        }

        static void DrawOnce(Material material, int size) {
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var copy = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            Graphics.Blit(null, target, material);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0, 0, 4, 4), 0, 0);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(copy);
        }

        static Fractal2DSettings BarPoint(string name, string width, int iterations) {
            DeepView view = Array.Find(DeepZoomViews.Bar, v => v.Name.StartsWith(name, StringComparison.Ordinal));
            Assert.IsNotNull(view, name);
            Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
            s.zoom = double.Parse(width, CultureInfo.InvariantCulture);
            s.iterations = iterations;
            return s;
        }

        /// The perturbation path at the points of the acceptance bar, and the calculation of the reference orbit.
        /// There is no bar for these numbers: the path is new.
        [Test, Explicit("A measurement: set YAFE_BENCH_OUT and select the test by name.")]
        public void FrameTime_OfTheDeepZoom() {
            string output = Output();
            if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("needs float textures");
            var lines = new List<string>();
            var views = new List<KeyValuePair<string, Fractal2DSettings>>();
            foreach (string width in new[] { "1e-10", "1e-15", "1e-20", "1e-30" }) {
                views.Add(new KeyValuePair<string, Fractal2DSettings>("minibrot " + width + " N=1000", BarPoint("minibrot", width, 1000)));
            }
            views.Add(new KeyValuePair<string, Fractal2DSettings>("minibrot 1e-30 N=2000", BarPoint("minibrot", "1e-30", 2000)));
            views.Add(new KeyValuePair<string, Fractal2DSettings>("spiral 1e-30 N=500", BarPoint("spiral", "1e-30", 500)));
            views.Add(new KeyValuePair<string, Fractal2DSettings>("seahorse 1e-30 N=1000", BarPoint("seahorse", "1e-30", 1000)));
            views.Add(new KeyValuePair<string, Fractal2DSettings>("seahorse 1e-30 N=5000", BarPoint("seahorse", "1e-30", 5000)));
            // Julia sets (section 15): the views of their bar.
            foreach (string name in new[] { "rabbit_1e-30", "dendrite_1e-30", "dust_1e-15", "dust_1e-30" }) {
                DeepView view = DeepZoomViews.Find(DeepZoomViews.JuliaBar, name);
                views.Add(new KeyValuePair<string, Fractal2DSettings>("julia " + name + " N=" + view.Iterations, DeepZoomViews.Settings(view, 2)));
            }
            // The double-single path for the same picture as the first view: the cost of the path that drew
            // this depth before. The centre is a double here, because that path does not read the origin.
            Fractal2DSettings doubleSingle = View(5.6548912000782928e-16, 1.0000000000000004663, 1e-10, 1000);
            for (int round = 1; round <= 2; round++) {
                foreach (var view in views) {
                    Material material = FractalShaderSetup.CreateMaterial(view.Value);
                    Assert.IsNotNull(material, view.Key);
                    try {
                        lines.Add("round " + round + "  " + Line(view.Key, view.Value, Measure(material)));
                    } finally {
                        UnityEngine.Object.DestroyImmediate(material);
                        view.Value.ReleaseOrbit();
                    }
                }
                Material ds = FractalShaderSetup.CreateMaterial(doubleSingle);
                try {
                    ds.shaderKeywords = new[] { "_FORMULA_MANDEL", "_DEEP_ZOOM" };
                    double[] t = Measure(ds);
                    lines.Add(string.Format(CultureInfo.InvariantCulture, "round {0}  {1,-34} median {2,8:F3} ms  min {3,8:F3}  max {4,8:F3}  [_FORMULA_MANDEL _DEEP_ZOOM, forced]",
                                            round, "minibrot 1e-10 N=1000", t[0], t[1], t[2]));
                } finally {
                    UnityEngine.Object.DestroyImmediate(ds);
                    doubleSingle.ReleaseOrbit();
                }
            }

            // The reference orbit of a point inside the set (it has no end): calculation and upload.
            foreach (int iterations in new[] { 1000, 10000 }) {
                var orbit = new ReferenceOrbit();
                var times = new List<double>();
                try {
                    for (int i = 0; i < 7; i++) {
                        orbit.Build(DeepNumber.Zero.Add(-0.1), DeepNumber.Zero.Add(0.1), iterations);
                        times.Add(orbit.LastBuildMilliseconds);
                    }
                    Assert.AreEqual(iterations + 1, orbit.Count);
                } finally {
                    orbit.Release();
                }
                times.Sort();
                lines.Add(string.Format(CultureInfo.InvariantCulture, "reference orbit of {0,5} iterations: median {1,7:F3} ms  min {2,7:F3}  max {3,7:F3}",
                                        iterations, times[3], times[0], times[6]));
            }
            File.AppendAllLines(output, lines);
        }
    }
}
