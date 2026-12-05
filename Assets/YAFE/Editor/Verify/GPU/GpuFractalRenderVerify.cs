using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using YAFE.GPU;

namespace YAFE.Verify.GPU {

    /// Renders every 2D and 3D GPU fractal to PNG for visual checks, and compares the deep zoom
    /// (double-single) and plain float paths against a CPU double-precision reference.
    /// Run without -nographics:
    ///   Unity -batchmode -quit -projectPath <wt> -executeMethod YAFE.Verify.GPU.GpuFractalRenderVerify.Run -yafeOut <dir>
    public static class GpuFractalRenderVerify {

        /// Default output: <project>/Builds/YAFE-Verify/GPU (ignored by .gitignore). Override with -yafeOut <dir>.
        static string DefaultOut {
            get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "YAFE-Verify", "GPU")); }
        }

        public static string OutDir() {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) {
                if (args[i] == "-yafeOut") return args[i + 1];
            }
            return DefaultOut;
        }

        [MenuItem("YAFE/Verify/Render GPU fractals")]
        public static void Run() {
            int failures = 0;
            var report = new StringBuilder();
            try {
                string dir = OutDir();
                Directory.CreateDirectory(dir);
                report.AppendLine("graphics device: " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);
                Render2D(dir, report);
                failures += DeepZoomCheck(dir, report);
                failures += MasterComparison(dir, report);
                Render3D(dir, report);
                File.WriteAllText(Path.Combine(dir, "report.txt"), report.ToString());
                Debug.Log("YAFE GPU render verify:\n" + report);
            } catch (Exception e) {
                Debug.LogException(e);
                failures++;
            }
            if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        // ------------------------------------------------------------------ 2D

        static Fractal2DSettings S(string family, double zoom, double panX, double panY, string color = "Smooth Rainbow", int iters = 300) {
            return new Fractal2DSettings {
                family = family, zoom = zoom, panX = panX, panY = panY, colorMode = color, iterations = iters, threshold = 2
            };
        }

        static void Render2D(string dir, StringBuilder report) {
            var cases = new List<KeyValuePair<string, Fractal2DSettings>>();
            void Add(string name, Fractal2DSettings s) { cases.Add(new KeyValuePair<string, Fractal2DSettings>(name, s)); }

            Add("2d_mandelbrot_legacy_sin", S("Polynomial", 2, 0, 0, "Colormap 1 (Sin)", 100));
            Add("2d_mandelbrot_smooth_rainbow", S("Polynomial", 3, 0.5, 0));
            Add("2d_mandelbrot_smooth_ultra", S("Polynomial", 3, 0.5, 0, "Smooth Ultra (gradient)"));
            var inside = S("Polynomial", 3, 0.5, 0, "Smooth Ocean");
            inside.inside = InsideMode.Orbit;
            Add("2d_mandelbrot_inside_orbit", inside);
            Add("2d_mandelbrot_trap_point", S("Polynomial", 3, 0.5, 0, "Orbit Trap (point)"));
            var line = S("Polynomial", 3, 0.5, 0, "Orbit Trap (line)");
            line.trapAngleDegrees = 30f;
            Add("2d_mandelbrot_trap_line", line);
            for (int d = 3; d <= 8; d++) {
                var m = S("Polynomial", 3, 0, 0);
                m.degree = d;
                Add("2d_multibrot_d" + d, m);
            }
            var julia = S("Polynomial", 3, 0, 0, "Smooth Fire");
            julia.julia = true; julia.seedX = -0.8f; julia.seedY = 0.156f;
            Add("2d_julia_smooth_fire", julia);

            // Burning ship: imaginary axis points down, the screen centre is (-panX, +panY).
            Add("2d_burningship_overview", S("Burning Ship", 3.5, 0.45, -0.5, "Smooth Fire"));
            Add("2d_burningship_ship", S("Burning Ship", 0.12, 1.762, -0.035, "Smooth Fire", 500));
            var bsj = S("Burning Ship", 3.5, 0, 0, "Smooth Fire");
            bsj.julia = true; bsj.seedX = -1.5f; bsj.seedY = 0f;
            Add("2d_burningship_julia", bsj);
            Add("2d_tricorn", S("Tricorn (Mandelbar)", 3.5, 0.3, 0));
            var tj = S("Tricorn (Mandelbar)", 3.5, 0, 0);
            tj.julia = true; tj.seedX = -1.0f; tj.seedY = 0.05f;
            Add("2d_tricorn_julia", tj);
            Add("2d_celtic", S("Celtic", 3.5, 0.5, 0, "Smooth Ultra (gradient)"));
            var phoenix = S("Phoenix", 3.5, 0, 0, "Smooth Ocean");
            Add("2d_phoenix_plane", phoenix);
            var pj = S("Phoenix", 3.2, 0, 0, "Smooth Ocean");
            pj.julia = true; pj.seedX = 0.5667f; pj.seedY = 0f;
            Add("2d_phoenix_julia_classic", pj);
            var newton = S("Newton", 3, 0, 0, "Smooth Rainbow", 50);
            newton.degree = 3;
            Add("2d_newton_d3", newton);
            var newton5 = S("Newton", 3, 0, 0, "Smooth Ultra (gradient)", 50);
            newton5.degree = 5;
            Add("2d_newton_d5", newton5);
            var newton8 = S("Newton", 3, 0, 0, "Smooth Rainbow", 50);
            newton8.degree = 8;
            Add("2d_newton_d8", newton8);
            var newtonJ = S("Newton", 3, 0, 0, "Smooth Rainbow", 80);
            newtonJ.julia = true; newtonJ.degree = 3; newtonJ.seedX = -0.3f; newtonJ.seedY = 0.2f;
            Add("2d_newton_relaxed", newtonJ);
            var hm = S("Polynomial", 3, 0.5, 0, "Colormap 1 (Sin)", 100);
            hm.henriksen = true; hm.detail = 1000;
            Add("2d_henriksen_mandelbrot", hm);
            var ht = S("Polynomial", 3, 0.5, 0, "Orbit Trap (point)", 100);
            ht.henriksen = true; ht.detail = 1000;
            Add("2d_henriksen_trap_fallback", ht);
            var hj = S("Polynomial", 3, 0, 0, "Colormap 1 (Sin)", 100);
            hj.henriksen = true; hj.julia = true; hj.detail = 1000; hj.seedX = -0.12f; hj.seedY = 0.75f;
            Add("2d_henriksen_julia", hj);

            foreach (var c in cases) {
                RenderToPng(c.Value, 800, 800, Path.Combine(dir, c.Key + ".png"), false);
                report.AppendLine("rendered " + c.Key + " (" + FractalShaderSetup.ShaderName(c.Value) + " " +
                                  string.Join(" ", FractalShaderSetup.Keywords(c.Value)) + ")");
            }
        }

        public static Texture2D Render(Fractal2DSettings s, int w, int h, bool linear) {
            Material m = FractalShaderSetup.CreateMaterial(s);
            if (m == null) throw new Exception("no material for " + s.family);
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32,
                linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default);
            rt.Create();
            Graphics.Blit(null, rt, m);
            Texture2D tex = ReadBack(rt);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(m);
            return tex;
        }

        static Texture2D ReadBack(RenderTexture rt) {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        static void RenderToPng(Fractal2DSettings s, int w, int h, string path, bool linear) {
            Texture2D tex = Render(s, w, h, linear);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        // ------------------------------------------------------------------ deep zoom vs CPU reference

        /// CPU double-precision Mandelbrot with the legacy Sin colormap, same pixel mapping as the shader.
        static Color32 CpuLegacyPixel(double cx, double cy, int iters) {
            double x = 0, y = 0;
            int n = 0;
            for (int k = 0; k < iters; k++) {
                double nx = x * x - y * y + cx;
                y = 2 * x * y + cy;
                x = nx;
                if (x * x + y * y > 4.0) {
                    float m = n;
                    return new Color(Mathf.Sin(m / 4f) / 4f + 0.75f, Mathf.Sin(m / 5f) / 4f + 0.75f, Mathf.Sin(m / 7f) / 4f + 0.75f, 1f);
                }
                n++;
            }
            return new Color32(0, 0, 0, 255);
        }

        static double MatchRatio(Texture2D gpu, Fractal2DSettings s) {
            int w = gpu.width, h = gpu.height, match = 0;
            Color32[] px = gpu.GetPixels32();
            for (int j = 0; j < h; j++) {
                for (int i = 0; i < w; i++) {
                    double ox = ((i + 0.5) / w - 0.5) * s.zoom;
                    double oy = ((j + 0.5) / h - 0.5) * s.zoom * s.aspect;
                    Color32 cpu = CpuLegacyPixel(ox - s.panX, oy - s.panY, s.iterations);
                    Color32 g = px[j * w + i];
                    if (Math.Abs(cpu.r - g.r) <= 3 && Math.Abs(cpu.g - g.g) <= 3 && Math.Abs(cpu.b - g.b) <= 3) match++;
                }
            }
            return match / (double)(w * h);
        }

        static int CountDistinctColumns(Texture2D tex) {
            // Number of distinct pixel columns in the middle row: a pixelated (precision-starved) image repeats columns.
            int w = tex.width, row = tex.height / 2, distinct = 1;
            Color32[] px = tex.GetPixels32();
            for (int i = 1; i < w; i++) {
                Color32 a = px[row * w + i], b = px[row * w + i - 1];
                if (a.r != b.r || a.g != b.g || a.b != b.b) distinct++;
            }
            return distinct;
        }

        static int DeepZoomCheck(string dir, StringBuilder report) {
            int failures = 0;
            // Seahorse valley point; screen centre = (-panX, -panY).
            const double cx = -0.743643887037151, cy = 0.131825904205330;
            foreach (double zoom in new[] { 1e-5, 1e-9 }) {
                foreach (DeepZoomMode mode in new[] { DeepZoomMode.Off, DeepZoomMode.On }) {
                    var s = S("Polynomial", zoom, -cx, -cy, "Smooth Ultra (gradient)", 3000);
                    s.deepZoom = mode;
                    string tag = (mode == DeepZoomMode.On ? "ds" : "float") + "_" + zoom.ToString("0e0");
                    RenderToPng(s, 800, 800, Path.Combine(dir, "2d_deepzoom_" + tag + ".png"), false);

                    var legacy = S("Polynomial", zoom, -cx, -cy, "Colormap 1 (Sin)", 3000);
                    legacy.deepZoom = mode;
                    Texture2D small = Render(legacy, 160, 160, true);
                    File.WriteAllBytes(Path.Combine(dir, "2d_deepzoom_legacy_" + tag + "_160.png"), small.EncodeToPNG());
                    double ratio = MatchRatio(small, legacy);
                    int distinct = CountDistinctColumns(small);
                    UnityEngine.Object.DestroyImmediate(small);
                    report.AppendLine(string.Format("deep zoom {0}: match vs CPU double = {1:P1}, distinct columns in middle row = {2}/160",
                        tag, ratio, distinct));
                    // Near the boundary the orbit is chaotic: 48-bit (GPU) and 53-bit (CPU) results diverge on
                    // individual pixels, so the pass rule is structural: at 1e-9 the double-single image must
                    // resolve the pixel grid (float collapses to one colour) and agree with the CPU on most pixels.
                    if (mode == DeepZoomMode.On && zoom < 1e-6 && (distinct < 100 || ratio < 0.8)) {
                        report.AppendLine("  FAIL: double-single path must resolve >= 100 distinct columns and match >= 80% of the CPU pixels");
                        failures++;
                    }
                }
            }
            return failures;
        }

        // ------------------------------------------------------------------ master shader comparison

        static int MasterComparison(string dir, StringBuilder report) {
            const string masterPath = "Assets/Baseline/Shaders/MandelbrotShaderUnlit.shader";
            Shader master = AssetDatabase.LoadAssetAtPath<Shader>(masterPath);
            if (master == null) {
                AssetDatabase.ImportAsset(masterPath, ImportAssetOptions.ForceUpdate);
                master = AssetDatabase.LoadAssetAtPath<Shader>(masterPath);
            }
            if (master == null) {
                report.AppendLine("FAIL: master shader Assets/Baseline/Shaders/MandelbrotShaderUnlit.shader not found");
                return 1;
            }
            int failures = 0;
            foreach (int degree in new[] { 2, 4 }) {
                var m = new Material(master);
                m.SetVector("_Zoom", new Vector4(2, 2, 0, 0));
                m.SetVector("_Pan", Vector4.zero);
                m.SetFloat("_Aspect", 1f);
                m.SetInt("_Iterations", 100);
                m.SetFloat("_Threshold", 2f);
                m.SetInt("_Colormap", 1);
                m.SetInt("_Degree", degree);
                var rt = new RenderTexture(800, 800, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                rt.Create();
                Graphics.Blit(null, rt, m);
                Texture2D before = ReadBack(rt);
                File.WriteAllBytes(Path.Combine(dir, "compare_mandelbrot_d" + degree + "_before_master.png"), before.EncodeToPNG());

                var s = S("Polynomial", 2, 0, 0, "Colormap 1 (Sin)", 100);
                s.degree = degree;
                Texture2D after = Render(s, 800, 800, false);
                File.WriteAllBytes(Path.Combine(dir, "compare_mandelbrot_d" + degree + "_after.png"), after.EncodeToPNG());

                Color32[] a = before.GetPixels32(), b = after.GetPixels32();
                int same = 0;
                for (int i = 0; i < a.Length; i++) {
                    if (Math.Abs(a[i].r - b[i].r) <= 2 && Math.Abs(a[i].g - b[i].g) <= 2 && Math.Abs(a[i].b - b[i].b) <= 2) same++;
                }
                double ratio = same / (double)a.Length;
                report.AppendLine(string.Format("master vs new, Mandelbrot degree {0}, legacy Sin colormap, 100 iterations: {1:P2} pixels equal (+-2)", degree, ratio));
                if (ratio < 0.97) {
                    report.AppendLine("  FAIL: the legacy colormap must reproduce the master image");
                    failures++;
                }
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(m);
                UnityEngine.Object.DestroyImmediate(before);
                UnityEngine.Object.DestroyImmediate(after);
            }
            return failures;
        }

        // ------------------------------------------------------------------ 3D

        public static GameObject CreateRaymarchRig(out Camera cam, out RaymarchController rc) {
            var go = new GameObject("YAFE Verify Raymarch Camera");
            go.hideFlags = HideFlags.HideAndDontSave;
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = 50f;
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            go.transform.position = new Vector3(0f, 0f, -3f);
            go.transform.rotation = Quaternion.identity;
            rc = go.AddComponent<RaymarchController>();
            rc._RaymarchDrawDistance = 2500;
            rc.maxsteps = 160;
            rc.adaptiveQuality = false;
            return go;
        }

        /// Raymarches one frame with RaymarchController.ApplyMaterial + CustomGraphicsBlit (the runtime path).
        public static Texture2D Render3D(RaymarchController rc, Camera cam, Material mat, int w, int h) {
            var src = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var dst = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            cam.aspect = w / (float)h;
            rc.ApplyMaterial(mat, cam);
            RaymarchController.CustomGraphicsBlit(src, dst, mat, 0);
            Texture2D tex = ReadBack(dst);
            RenderTexture.ReleaseTemporary(src);
            RenderTexture.ReleaseTemporary(dst);
            return tex;
        }

        static void Render3D(string dir, StringBuilder report) {
            Camera cam;
            RaymarchController rc;
            GameObject rig = CreateRaymarchRig(out cam, out rc);
            var mat = new Material(Shader.Find(FractalCatalog.Shader3D));
            try {
                for (int type = 1; type <= FractalCatalog.Fractals3D.Length; type++) {
                    Fractal3DDefinition def = FractalCatalog.Get3D(type);
                    rc.type = type;
                    rc.IFSIters = def.DefaultIterations;
                    rc.power = 8;
                    string name = def.DisplayName.Replace(" ", "").ToLowerInvariant();
                    // Slightly rotated view so folds and holes show.
                    cam.transform.position = Quaternion.Euler(20f, -30f, 0f) * new Vector3(0f, 0f, -3f);
                    cam.transform.rotation = Quaternion.LookRotation(-cam.transform.position.normalized);

                    rc.colorMode = 1; rc.softShadows = false; rc.ambientOcclusion = true; rc.fogDensity = 0f;
                    Save(Render3D(rc, cam, mat, 960, 540), Path.Combine(dir, "3d_" + name + "_lit.png"));
                    rc.colorMode = 0; rc.ambientOcclusion = false;
                    Save(Render3D(rc, cam, mat, 960, 540), Path.Combine(dir, "3d_" + name + "_classic.png"));
                    rc.colorMode = 4; rc.softShadows = true; rc.ambientOcclusion = true; rc.fogDensity = 0.04f;
                    Save(Render3D(rc, cam, mat, 960, 540), Path.Combine(dir, "3d_" + name + "_shadows_ao_fog.png"));
                    report.AppendLine("rendered 3D " + def.DisplayName + " (iterations " + rc.FractalIterations + ")");
                }
                // Master default: Mandelbulb power 2, front view.
                rc.type = 1; rc.power = 2; rc.colorMode = 1; rc.softShadows = false; rc.ambientOcclusion = true; rc.fogDensity = 0f;
                cam.transform.position = new Vector3(0f, 0f, -3f);
                cam.transform.rotation = Quaternion.identity;
                Save(Render3D(rc, cam, mat, 960, 540), Path.Combine(dir, "3d_mandelbulb_power2_front.png"));

                // Full camera path: Camera.Render -> OnRenderImage -> adaptive quality off.
                var target = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
                target.Create();
                cam.targetTexture = target;
                rc.type = 1; rc.power = 8;
                cam.Render();
                Save(ReadBack(target), Path.Combine(dir, "3d_camera_render_path.png"));
                cam.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                report.AppendLine("rendered 3D through Camera.Render / OnRenderImage");
            } finally {
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(rig);
            }
        }

        static void Save(Texture2D tex, string path) {
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }
}
