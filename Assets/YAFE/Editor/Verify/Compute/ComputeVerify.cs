using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using YAFE.Compute;
using NComplex = System.Numerics.Complex;

// Verification for the CPU compute core. Run each method with
//   Unity -batchmode -quit -projectPath <worktree> -executeMethod YAFE.Verify.Compute.ComputeVerify.<Method> -yafeOut <dir> -logFile <log>
// RenderPngs     750x750 PNGs of every family / several colormaps rendered by the new kernel.
// Benchmark      old-equivalent vs new single-thread vs new parallel at 750x750, 500 iterations -> benchmark.csv
// DumpReference  raw RGBA buffers + packed params for the JS Web Worker parity check (node script).
namespace YAFE.Verify.Compute {

    public static class ComputeVerify {

        private const string DefaultOut = "/Users/adry/yafe-work/cpu-webgl-threads";

        private static string OutDir(string sub) {
            string dir = DefaultOut;
            string[] args = Environment.GetCommandLineArgs();
            for (int k = 0; k < args.Length - 1; k++) {
                if (args[k] == "-yafeOut") dir = args[k + 1];
            }
            dir = Path.Combine(dir, sub);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static KernelParams View(int size, double xmax, double panX, double panY, int iters, FractalFamily family,
                                         int colormap, bool julia = false, double cRe = 0, double cIm = 0,
                                         FractalAlgorithm algorithm = FractalAlgorithm.Escape, int degree = 2, double threshold = 2.0) {
            return KernelParams.FromView(size, size, xmax, xmax, panX, panY, iters, threshold, degree, 5000, family, algorithm,
                                         julia, cRe, cIm, colormap, Colormaps.IsSmooth(colormap));
        }

        private static readonly (string name, KernelParams p)[] Scenes = {
            ("mandelbrot_sin", View(750, 2.0, -0.5, 0.0, 100, FractalFamily.Polynomial, Colormaps.Sin)),
            ("mandelbrot_ultrafractal", View(750, 2.0, -0.5, 0.0, 500, FractalFamily.Polynomial, Colormaps.UltraFractal)),
            ("mandelbrot_henriksen", View(750, 2.0, -0.5, 0.0, 200, FractalFamily.Polynomial, Colormaps.Gradient, algorithm: FractalAlgorithm.Henriksen)),
            ("julia_dendrite_cos", View(750, 1.6, 0.0, 0.0, 300, FractalFamily.Polynomial, Colormaps.Cos, julia: true, cRe: -0.8, cIm: 0.156)),
            ("julia_ocean", View(750, 1.6, 0.0, 0.0, 500, FractalFamily.Polynomial, Colormaps.Ocean, julia: true, cRe: -0.7269, cIm: 0.1889)),
            ("burningship_fire", View(750, 1.8, -0.4, -0.5, 500, FractalFamily.BurningShip, Colormaps.Fire)),
            ("burningship_detail_ultra", View(750, 0.06, -1.76, -0.03, 500, FractalFamily.BurningShip, Colormaps.UltraFractal)),
            ("tricorn_gray", View(750, 2.0, 0.0, 0.0, 300, FractalFamily.Tricorn, Colormaps.GrayscaleSmooth)),
            ("celtic_ultra", View(750, 2.0, -0.4, 0.0, 300, FractalFamily.Celtic, Colormaps.UltraFractal)),
            ("mandelbrot_deg3_bw", View(750, 1.6, 0.0, 0.0, 100, FractalFamily.Polynomial, Colormaps.BlackAndWhite, degree: 3)),
        };

        // ------------------------------------------------------------------ PNGs

        public static void RenderPngs() {
            int code = 0;
            try {
                string dir = OutDir("png");
                foreach (var scene in Scenes) {
                    KernelParams p = scene.p;
                    System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
                    ParallelRenderJob job = new ParallelRenderJob(p);
                    job.RunBlocking();
                    w.Stop();
                    Texture2D tex = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, false);
                    tex.SetPixels32(job.Pixels);
                    tex.Apply(false);
                    string file = Path.Combine(dir, scene.name + ".png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log("[ComputeVerify] wrote " + file + " in " + w.ElapsedMilliseconds + " ms");
                }
            } catch (Exception e) {
                Debug.LogException(e);
                code = 1;
            }
            Finish(code);
        }

        // ------------------------------------------------------------------ benchmark

        public static void Benchmark() {
            int code = 0;
            try {
                string dir = OutDir("bench");
                const int runs = 3;
                var rows = new List<string> { "case,method,threads,run,ms,mpix_per_s" };
                var cases = new (string name, KernelParams p)[] {
                    ("mandelbrot_escape", View(750, 2.0, -0.5, 0.0, 500, FractalFamily.Polynomial, Colormaps.Sin)),
                    ("mandelbrot_henriksen", View(750, 2.0, -0.5, 0.0, 500, FractalFamily.Polynomial, Colormaps.Sin, algorithm: FractalAlgorithm.Henriksen)),
                    ("julia_escape", View(750, 1.6, 0.0, 0.0, 500, FractalFamily.Polynomial, Colormaps.Sin, julia: true, cRe: -0.8, cIm: 0.156)),
                };
                var summary = new StringBuilder();
                foreach (var c in cases) {
                    KernelParams p = c.p;
                    double mpix = p.Width * p.Height / 1e6;
                    var methods = new (string name, int threads, Func<KernelParams, double> run)[] {
                        ("old_single_thread", 1, OldSingleThread),
                        ("old_parallel_nested", Environment.ProcessorCount, OldParallelNested),
                        ("new_single_thread", 1, NewSingleThread),
                        ("new_parallel_bands", Environment.ProcessorCount, NewParallel),
                    };
                    foreach (var m in methods) {
                        m.run(p); // warm-up (JIT)
                        double best = double.MaxValue;
                        for (int r = 0; r < runs; r++) {
                            double ms = m.run(p);
                            best = Math.Min(best, ms);
                            rows.Add(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F1},{5:F2}", c.name, m.name, m.threads, r + 1, ms, mpix / (ms / 1000.0)));
                        }
                        summary.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1}: best {2:F1} ms", c.name, m.name, best));
                    }
                }
                File.WriteAllLines(Path.Combine(dir, "benchmark.csv"), rows);
                File.WriteAllText(Path.Combine(dir, "benchmark-summary.txt"),
                                  "cpu=" + SystemInfo.processorType + " cores=" + Environment.ProcessorCount + "\n" + summary);
                Debug.Log("[ComputeVerify] benchmark\n" + summary);
            } catch (Exception e) {
                Debug.LogException(e);
                code = 1;
            }
            Finish(code);
        }

        private static double NewSingleThread(KernelParams p) {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            Color32[] px = FractalKernel.Render(in p);
            Texture2D tex = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply(false);
            w.Stop();
            UnityEngine.Object.DestroyImmediate(tex);
            return w.Elapsed.TotalMilliseconds;
        }

        private static double NewParallel(KernelParams p) {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            ParallelRenderJob job = new ParallelRenderJob(p);
            job.RunBlocking();
            Texture2D tex = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, false);
            tex.SetPixels32(job.Pixels);
            tex.Apply(false);
            w.Stop();
            UnityEngine.Object.DestroyImmediate(tex);
            return w.Elapsed.TotalMilliseconds;
        }

        // Old-equivalent code paths: the original MandelbrotCPU/JuliaCPU loops (System.Numerics Complex.Pow,
        // a lock and shared viewport writes per pixel, Color + SetPixel per pixel), without the coroutine waits.
        private sealed class OldState {
            public double viewPortX, viewPortY;
            public int count;
        }

        private static readonly object oldLock = new object();

        private static Color OldPickColor(int i, int maxIters) {
            if (i == maxIters) return new Color(0f, 0f, 0f, 1f);
            return new Color(Mathf.Sin((float)i/4) / 4.0f + 0.75f, Mathf.Sin((float)i/5) / 4.0f + 0.75f, Mathf.Sin((float)i/7) / 4.0f + 0.75f, 1.0f);
        }

        private static Color OldPixel(KernelParams p, OldState s, int x, int y) {
            NComplex z, c, w = NComplex.Zero, dz;
            lock (oldLock) {
                s.viewPortX = p.XMin + ((double) x / p.Width) * p.ViewWidth + p.PanX;
                s.viewPortY = p.YMin + ((double) y / p.Height) * p.ViewHeight + p.PanY;
                if (p.Julia) {
                    z = new NComplex(s.viewPortX, s.viewPortY);
                    w = z;
                    c = new NComplex(p.CRe, p.CIm);
                } else {
                    z = NComplex.Zero;
                    c = new NComplex(s.viewPortX, s.viewPortY);
                }
            }
            int i = 0;
            if (p.Algorithm == FractalAlgorithm.Henriksen) {
                dz = NComplex.One;
                double tol = p.ViewWidth / p.Detail;
                bool orbit = false;
                while (i < p.MaxIters && !orbit) {
                    dz = p.Degree * NComplex.Pow(z, p.Degree - 1) * dz + (p.Julia ? 0 : 1);
                    z = NComplex.Pow(z, p.Degree) + c;
                    if (NComplex.Abs(z) > 500) return OldPickColor(i, p.MaxIters);
                    NComplex eps = p.Julia ? (w - z) / (dz - 1.0) : z / dz;
                    if (NComplex.Abs(eps) < tol) { orbit = true; break; }
                    i++;
                }
                return orbit ? Color.black : new Color(184/255.0f, 28/255.0f, 74/255.0f);
            }
            while (NComplex.Abs(z) < p.Threshold && i < p.MaxIters) {
                z = NComplex.Pow(z, p.Degree) + c;
                i++;
            }
            return OldPickColor(i, p.MaxIters);
        }

        private static double OldSingleThread(KernelParams p) {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            OldState s = new OldState();
            Texture2D tex = new Texture2D(p.Width, p.Height);
            for (int x = 0; x < p.Width; x++) {
                for (int y = 0; y < p.Height; y++) {
                    tex.SetPixel(x, y, OldPixel(p, s, x, y));
                    s.count++;
                }
            }
            tex.Apply();
            w.Stop();
            UnityEngine.Object.DestroyImmediate(tex);
            return w.Elapsed.TotalMilliseconds;
        }

        private sealed class ColorData {
            public Color color; public int x, y;
            public ColorData(Color color, int x, int y) { this.color = color; this.x = x; this.y = y; }
        }

        private static double OldParallelNested(KernelParams p) {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            OldState s = new OldState();
            ArrayList results = ArrayList.Synchronized(new ArrayList());
            Parallel.For(0, p.Width, x => {
                Parallel.For(0, p.Height, y => {
                    results.Add(new ColorData(OldPixel(p, s, x, y), x, y));
                    lock (oldLock) { s.count++; }
                });
            });
            Texture2D tex = new Texture2D(p.Width, p.Height);
            foreach (ColorData c in results) tex.SetPixel(c.x, c.y, c.color);
            tex.Apply();
            w.Stop();
            UnityEngine.Object.DestroyImmediate(tex);
            return w.Elapsed.TotalMilliseconds;
        }

        // ------------------------------------------------------------------ JS parity reference

        public static void DumpReference() {
            int code = 0;
            try {
                string dir = OutDir("parity");
                var index = new StringBuilder("[\n");
                int n = 0;
                foreach (var scene in Scenes) {
                    KernelParams p = scene.p.WithSize(200, 200);
                    Color32[] px = FractalKernel.Render(in p);
                    byte[] raw = new byte[px.Length * 4];
                    for (int k = 0; k < px.Length; k++) {
                        raw[4 * k] = px[k].r; raw[4 * k + 1] = px[k].g; raw[4 * k + 2] = px[k].b; raw[4 * k + 3] = px[k].a;
                    }
                    File.WriteAllBytes(Path.Combine(dir, scene.name + ".rgba"), raw);
                    double[] packed = p.ToArray();
                    var nums = new List<string>();
                    foreach (double d in packed) nums.Add(d.ToString("R", CultureInfo.InvariantCulture));
                    index.Append(n++ > 0 ? ",\n" : "").Append("  {\"name\": \"" + scene.name + "\", \"params\": [" + string.Join(", ", nums) + "]}");
                }
                index.Append("\n]\n");
                File.WriteAllText(Path.Combine(dir, "cases.json"), index.ToString());
                Debug.Log("[ComputeVerify] wrote parity references to " + dir);
            } catch (Exception e) {
                Debug.LogException(e);
                code = 1;
            }
            Finish(code);
        }

        /// <summary>All three in one Unity session (PNGs, parity references, benchmark).</summary>
        public static void All() {
            RunWithoutExit(RenderPngs);
            RunWithoutExit(DumpReference);
            RunWithoutExit(Benchmark);
            EditorApplication.Exit(failed ? 1 : 0);
        }

        private static bool failed;
        private static bool suppressExit;

        private static void Finish(int code) {
            if (suppressExit) {
                if (code != 0) failed = true;
            } else {
                EditorApplication.Exit(code);
            }
        }

        private static void RunWithoutExit(Action a) {
            suppressExit = true;
            try { a(); } catch (Exception e) { Debug.LogException(e); failed = true; }
            suppressExit = false;
        }
    }
}
