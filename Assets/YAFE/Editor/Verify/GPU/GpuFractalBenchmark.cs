using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using YAFE.GPU;
using Debug = UnityEngine.Debug;

namespace YAFE.Verify.GPU {

    /// Editor GPU benchmark: before (master shaders) vs after (YAFE shaders).
    ///
    /// Method: each case draws a full-screen quad into a 1920x1080 ARGB32 RenderTexture.
    /// 3 warm-up frames (variant compilation / upload), then n frames are submitted back to back,
    /// then AsyncGPUReadback.Request(rt).WaitForCompletion() blocks until the GPU has finished all of
    /// them. T(n) = CPU stopwatch around submission + wait. Per-frame time is the slope
    /// (T(n2) - T(n1)) / (n2 - n1) with n1 = 10 and n2 sized for ~200 ms, so the fixed
    /// submission/readback cost (about 2 ms here) cancels. Frames alternate between two targets
    /// (see Target). The 3D cases use the same method.
    ///
    /// Limits: wall-clock time on the CPU, not GPU timestamp queries; it includes driver submission
    /// and Editor overhead; GPU clocks can change between cases (we interleave repeats and keep
    /// the median of 3); only meaningful as a relative comparison on one machine and graphics API
    /// (here the Editor's API, Metal on macOS). It does not measure WebGL / GLES3 performance.
    public static class GpuFractalBenchmark {

        const int Width = 1920, Height = 1080;
        const int Repeats = 3;

        struct Case {
            public string name, variant;
            public int iterations;
            public Func<Material> create;
        }

        static Material Master(string shaderName, int degree, int iterations, double zoom, double panX, double panY) {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderName);
            if (shader == null) {
                AssetDatabase.ImportAsset(shaderName, ImportAssetOptions.ForceUpdate);
                shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderName);
            }
            var m = new Material(shader);
            m.SetVector("_Zoom", new Vector4((float)zoom, (float)zoom, 0, 0));
            m.SetVector("_Pan", new Vector4((float)panX, (float)panY, 0, 0));
            m.SetFloat("_Aspect", 1f);
            m.SetInt("_Iterations", iterations);
            m.SetFloat("_Threshold", 2f);
            m.SetInt("_Colormap", 1);
            m.SetInt("_Degree", degree);
            // SetVector, not SetColor: in Linear colour space SetColor converts the value to linear.
            m.SetVector("_Seed", new Vector4(-0.8f, 0.156f, 0f, 0f));
            return m;
        }

        static Material New(Fractal2DSettings s) {
            return FractalShaderSetup.CreateMaterial(s);
        }

        static Fractal2DSettings S(string family, string color, int iterations, int degree = 2, bool julia = false,
                                   double zoom = 3, double panX = 0.5, double panY = 0) {
            return new Fractal2DSettings {
                family = family, colorMode = color, iterations = iterations, degree = degree, julia = julia,
                zoom = zoom, panX = panX, panY = panY, threshold = 2, seedX = -0.8f, seedY = 0.156f
            };
        }

        [MenuItem("YAFE/Verify/GPU benchmark")]
        public static void Run() {
            int exitCode = 0;
            try {
                string dir = GpuFractalRenderVerify.OutDir();
                Directory.CreateDirectory(dir);
                var cases = new List<Case>();
                const string M = "Assets/Baseline/Shaders/MandelbrotShaderUnlit.shader", J = "Assets/Baseline/Shaders/JuliaShaderUnlit.shader";
                foreach (int iters in new[] { 100, 1000 }) {
                    int it = iters;
                    cases.Add(new Case { name = "mandelbrot_d2", variant = "before_master", iterations = it,
                        create = () => Master(M, 2, it, 3, 0.5, 0) });
                    cases.Add(new Case { name = "mandelbrot_d2", variant = "after_legacy_colormap", iterations = it,
                        create = () => New(S("Polynomial", "Colormap 1 (Sin)", it)) });
                    cases.Add(new Case { name = "mandelbrot_d2", variant = "after_smooth", iterations = it,
                        create = () => New(S("Polynomial", "Smooth Rainbow", it)) });
                    cases.Add(new Case { name = "mandelbrot_d5", variant = "before_master", iterations = it,
                        create = () => Master(M, 5, it, 3, 0, 0) });
                    cases.Add(new Case { name = "mandelbrot_d5", variant = "after_legacy_colormap", iterations = it,
                        create = () => New(S("Polynomial", "Colormap 1 (Sin)", it, 5, false, 3, 0, 0)) });
                    cases.Add(new Case { name = "julia_d2", variant = "before_master", iterations = it,
                        create = () => Master(J, 2, it, 3, 0, 0) });
                    cases.Add(new Case { name = "julia_d2", variant = "after_legacy_colormap", iterations = it,
                        create = () => New(S("Polynomial", "Colormap 1 (Sin)", it, 2, true, 3, 0, 0)) });
                    cases.Add(new Case { name = "mandelbrot_d2_deepzoom_ds", variant = "after_double_single", iterations = it,
                        create = () => { var s = S("Polynomial", "Smooth Rainbow", it); s.deepZoom = DeepZoomMode.On; return New(s); } });
                    cases.Add(new Case { name = "burning_ship", variant = "after", iterations = it,
                        create = () => New(S("Burning Ship", "Smooth Fire", it, 2, false, 3.5, 0.45, -0.5)) });
                    cases.Add(new Case { name = "mandelbrot_trap_point", variant = "after", iterations = it,
                        create = () => New(S("Polynomial", "Orbit Trap (point)", it)) });
                    if (it == 100) {
                        // Newton converges in a few steps; the iteration cap does not matter.
                        cases.Add(new Case { name = "newton_d3", variant = "after", iterations = it,
                            create = () => { var s = S("Newton", "Smooth Rainbow", it, 3, false, 3, 0, 0); return New(s); } });
                    }
                    cases.Add(new Case { name = "henriksen_mandelbrot", variant = "after", iterations = it,
                        create = () => { var s = S("Polynomial", "Colormap 1 (Sin)", it); s.henriksen = true; s.detail = 1000; return New(s); } });
                }

                var rt = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
                rt.Create();

                var csv = new StringBuilder();
                csv.AppendLine("case,variant,iterations,width,height,frames,ms_per_frame,mpix_per_s,graphics_api,device");
                var results = new Dictionary<string, double>();
                foreach (var c in cases) {
                    Material m = c.create();
                    int frames;
                    double msPerFrame = MsPerFrame(rt, m, out frames);
                    double mpix = msPerFrame > 0 ? (Width * (double)Height) / (msPerFrame * 1000.0) : 0;
                    results[c.name + "/" + c.variant + "/" + c.iterations] = msPerFrame;
                    csv.AppendLine(string.Join(",", c.name, c.variant, c.iterations.ToString(), Width.ToString(), Height.ToString(),
                        frames.ToString(), msPerFrame.ToString("F3", CultureInfo.InvariantCulture),
                        mpix.ToString("F1", CultureInfo.InvariantCulture), SystemInfo.graphicsDeviceType.ToString(),
                        "\"" + SystemInfo.graphicsDeviceName + "\""));
                    UnityEngine.Object.DestroyImmediate(m);
                }
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);

                // 3D: one frame of each fractal at 1280x720 through the runtime material path.
                csv.Append(Benchmark3D());
                if (pong != null) { pong.Release(); UnityEngine.Object.DestroyImmediate(pong); pong = null; }

                File.WriteAllText(Path.Combine(dir, "benchmark.csv"), csv.ToString());
                Debug.Log("YAFE GPU benchmark:\n" + csv);
            } catch (Exception e) {
                Debug.LogException(e);
                exitCode = 1;
            }
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }

        static string Benchmark3D() {
            var sb = new StringBuilder();
            Camera cam;
            RaymarchController rc;
            GameObject rig = GpuFractalRenderVerify.CreateRaymarchRig(out cam, out rc);
            var mat = new Material(Shader.Find(FractalCatalog.Shader3D));
            var src = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32);
            var dst = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32);
            src.Create();
            dst.Create();
            try {
                cam.aspect = 1280f / 720f;
                foreach (bool full in new[] { false, true }) {
                    for (int type = 1; type <= FractalCatalog.Fractals3D.Length; type++) {
                        var def = FractalCatalog.Get3D(type);
                        rc.type = type;
                        rc.IFSIters = def.DefaultIterations;
                        rc.power = 8;
                        rc.maxsteps = 128;
                        rc.colorMode = 1;
                        rc.ambientOcclusion = full;
                        rc.softShadows = full;
                        rc.ApplyMaterial(mat, cam);
                        int frames;
                        double ms = MsPerFrame(dst, i => RaymarchController.CustomGraphicsBlit(src, Target(dst, i), mat, 0), out frames);
                        sb.AppendLine(string.Join(",", "3d_" + def.DisplayName.Replace(" ", "_").ToLowerInvariant(),
                            full ? "after_ao_shadows" : "after_ao_off_shadows_off", "128steps", "1280", "720", frames.ToString(),
                            ms.ToString("F3", CultureInfo.InvariantCulture),
                            (1280 * 720 / (ms * 1000.0)).ToString("F1", CultureInfo.InvariantCulture),
                            SystemInfo.graphicsDeviceType.ToString(), "\"" + SystemInfo.graphicsDeviceName + "\""));
                    }
                }
            } finally {
                src.Release();
                dst.Release();
                UnityEngine.Object.DestroyImmediate(src);
                UnityEngine.Object.DestroyImmediate(dst);
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(rig);
            }
            return sb.ToString();
        }

        /// Slope method: T(n) = fixed + n * perFrame, so perFrame = (T(n2) - T(n1)) / (n2 - n1).
        /// The fixed submission/readback cost cancels. n2 is chosen so the run lasts about 200 ms.
        static double MsPerFrame(RenderTexture rt, Material m, out int frames) {
            return MsPerFrame(rt, i => Graphics.Blit(null, Target(rt, i), m), out frames);
        }

        // Ping-pong between two targets. Back-to-back full-screen draws into ONE target were
        // measured at ~340 Gpixel/s (physically impossible): the GPU skipped overdrawn work
        // (tile-based hidden-surface removal in a merged pass). Two targets force one pass per frame.
        static RenderTexture pong;
        static RenderTexture Target(RenderTexture rt, int i) {
            if (pong == null || pong.width != rt.width || pong.height != rt.height) {
                if (pong != null) { pong.Release(); UnityEngine.Object.DestroyImmediate(pong); }
                pong = new RenderTexture(rt.width, rt.height, 0, rt.format);
                pong.Create();
            }
            return (i & 1) == 0 ? rt : pong;
        }

        static double MsPerFrame(RenderTexture rt, Action<int> draw, out int frames) {
            const int n1 = 10;
            double probe = Measure(rt, draw, 50) / 50.0;
            int n2 = (int)Math.Max(100, Math.Min(4000, 200.0 / Math.Max(probe, 1e-3)));
            frames = n2;
            var samples = new double[Repeats];
            for (int r = 0; r < Repeats; r++) {
                double t1 = Measure(rt, draw, n1);
                double t2 = Measure(rt, draw, n2);
                samples[r] = (t2 - t1) / (n2 - n1);
            }
            return Math.Max(0.0, Median(samples[0], samples[1], samples[2]));
        }

        static double Measure(RenderTexture rt, Action<int> draw, int frames) {
            for (int i = 0; i < 4; i++) draw(i);
            AsyncGPUReadback.Request(rt).WaitForCompletion();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++) draw(i);
            // The last frame index is frames - 1; wait on the target it wrote (GPU work runs in order).
            if (frames > 0) rt = Target(rt, frames - 1);
            GL.Flush();
            AsyncGPUReadback.Request(rt).WaitForCompletion();
            return sw.Elapsed.TotalMilliseconds;
        }

        static double Median(double a, double b, double c) {
            return Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
        }
    }
}
