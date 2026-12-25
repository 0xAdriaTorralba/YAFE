using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.GPU;
using YAFE.GPU.TestShared;

namespace YAFE.Export.PlayModeTests {

    /// Tiled export in Play Mode:
    ///   * a tiled render equals a one-pass render of the same image (2D GPU with and without deep zoom, 2D CPU, 3D);
    ///   * an export shows the on-screen view (same centre, zoom, colours; the screen view sits in the middle);
    ///   * the export rows of the three pages save a file of the chosen size and format (ExportPipeline.TestSink).
    /// The scene scripts live in Assembly-CSharp, which an asmdef cannot reference: the test reaches them by name.
    /// Images go to $YAFE_EXPORT_TEST_OUT, else -yafeOut, else <project>/Temp/YAFE-PlayMode.
    public class TiledExportPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const string Page1 = "Canvas/Page Area/Page 1 - 2D Fractals CPU";
        const string Page2 = "Canvas/Page Area/Page 2 - 2D Fractals GPU";
        const string Viewer3D = "Canvas/Page Area/Page 3 - 3D Fractals GPU/Mandelbulb Scene Viewer";

        // Option rows of the shell.
        const string SaveMandelbrot = "button:Save Mandelbrot Button";
        const string FormatMandelbrot = "dropdown:Format Mandelbrot Dropdown";

        // A pixel "differs a lot" above this many levels (of 255) in one channel.
        const int LargeDiff = 24;

        [SetUp]
        public void SetUp() {
            YAFE.UI.YafePrefs.DeleteAll();
            ExportPipeline.TestSink = null;
            ExportSelection.Selected = ExportPresets.Screen;
        }

        [TearDown]
        public void TearDown() {
            Time.captureDeltaTime = 0f;   // Open3DStill: a failed check can skip its finally
            ExportPipeline.TestSink = null;
            ExportSelection.Selected = ExportPresets.Screen;
            YAFE.UI.YafePrefs.DeleteAll();
        }

        // ---------------------------------------------------------------- helpers

        static string OutDir() {
            string dir = Environment.GetEnvironmentVariable("YAFE_EXPORT_TEST_OUT");
            if (string.IsNullOrEmpty(dir)) {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++) {
                    if (args[i] == "-yafeOut") dir = args[i + 1];
                }
            }
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.dataPath, "../Temp/YAFE-PlayMode");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void SavePng(string file, byte[] rgb, int w, int h) {
            File.WriteAllBytes(Path.Combine(OutDir(), file), ExportEncoder.Encode(rgb, w, h, ExportFormat.Png));
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        // "Root/A/B": the root object, then each next name as the shallowest descendant (inactive included).
        static GameObject FindPath(string path) {
            string[] parts = path.Split('/');
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects()) {
                if (root.name != parts[0]) continue;
                Transform t = root.transform;
                for (int i = 1; i < parts.Length && t != null; i++) t = FindDescendant(t, parts[i]);
                if (t != null) return t.gameObject;
            }
            return null;
        }

        static Transform FindDescendant(Transform parent, string name) {
            var queue = new Queue<Transform>();
            queue.Enqueue(parent);
            while (queue.Count > 0) {
                Transform t = queue.Dequeue();
                foreach (Transform child in t) {
                    if (child.name == name) return child;
                    queue.Enqueue(child);
                }
            }
            return null;
        }

        // Loads the scene and shows a page (1 CPU 2D, 2 GPU 2D, 3 GPU 3D) with the page switcher of the shell.
        static IEnumerator OpenPage(int page, int frames) {
            yield return AppScene.Open(page, frames);
        }

        static Component Listener(string path, string type) {
            GameObject go = FindPath(path);
            Assert.IsNotNull(go, path);
            Assert.IsTrue(go.activeInHierarchy, path + " must be active (its Awake sets it up)");
            Component c = go.GetComponent(type);
            Assert.IsNotNull(c, type + " on " + path);
            return c;
        }

        /// ExportListener.CreateRenderer (instance) or ExportListener3DScene.CreateRenderer (static).
        static ITiledRenderer CreateRenderer(Component listener, int width, int height, int tileSize) {
            MethodInfo m = listener.GetType().GetMethod("CreateRenderer");
            Assert.IsNotNull(m, listener.GetType().Name + ".CreateRenderer");
            var r = (ITiledRenderer)m.Invoke(m.IsStatic ? null : listener, new object[] { width, height, tileSize });
            Assert.IsNotNull(r, "no renderer from " + listener.name);
            return r;
        }

        /// Renders in this frame (GPU renderers only yield between tiles).
        static byte[] RenderNow(ITiledRenderer r) {
            var rgb = new byte[ExportGeometry.RgbBytes(r.Width, r.Height)];
            var stack = new Stack<IEnumerator>();
            stack.Push(r.Render(rgb));
            int guard = 0;
            while (stack.Count > 0) {
                if (++guard > 10000000) Assert.Fail("render did not finish");
                IEnumerator top = stack.Peek();
                if (!top.MoveNext()) { stack.Pop(); continue; }
                if (top.Current is IEnumerator nested) stack.Push(nested);
            }
            Assert.IsNull(r.Error, r.Description);
            Assert.AreEqual(1f, r.Progress, 1e-6f, r.Description);
            r.Dispose();
            return rgb;
        }

        /// Renders over frames (CPU backends poll their jobs once per frame).
        static IEnumerator RenderOverFrames(ITiledRenderer r, byte[] rgb, float timeoutSeconds) {
            float start = Time.realtimeSinceStartup;
            IEnumerator e = r.Render(rgb);
            while (e.MoveNext()) {
                if (Time.realtimeSinceStartup - start > timeoutSeconds) {
                    r.Dispose();
                    Assert.Fail(r.Description + " did not finish within " + timeoutSeconds + " s");
                }
                yield return e.Current;
            }
            Assert.IsNull(r.Error, r.Description);
            r.Dispose();
        }

        static IEnumerator WaitForExport(float timeoutSeconds) {
            float start = Time.realtimeSinceStartup;
            while (ExportPipeline.Busy) {
                if (Time.realtimeSinceStartup - start > timeoutSeconds) {
                    Assert.Fail("the export did not finish within " + timeoutSeconds + " s");
                }
                yield return null;
            }
        }

        static List<KeyValuePair<string, byte[]>> CaptureFiles() {
            var files = new List<KeyValuePair<string, byte[]>>();
            ExportPipeline.TestSink = (data, name) => files.Add(new KeyValuePair<string, byte[]>(name, data));
            return files;
        }

        static T Field<T>(object o, string name) {
            FieldInfo f = o.GetType().GetField(name);
            Assert.IsNotNull(f, o.GetType().Name + "." + name);
            return (T)f.GetValue(o);
        }

        static Fractal2DSettings SettingsOf(GameObject go, string component) {
            Component c = go.GetComponent(component);
            Assert.IsNotNull(c, component);
            return (Fractal2DSettings)c.GetType().GetProperty("Settings").GetValue(c);
        }

        static IEnumerator WaitCpuFinished(Component fractal, float timeoutSeconds) {
            Assert.IsNotNull(fractal, "CPU fractal component");
            float start = Time.realtimeSinceStartup;
            while (!Field<bool>(Field<object>(fractal, "rp"), "finished")) {
                if (Time.realtimeSinceStartup - start > timeoutSeconds) {
                    Assert.Fail(fractal.name + " did not finish within " + timeoutSeconds + " s");
                }
                yield return null;
            }
        }

        /// Renders the whole canvas through a temporary camera (the scene canvas is Screen Space Overlay, which a
        /// batch-mode Editor never presents). sRGB target: the bytes the screen shows.
        static Texture2D RenderCanvas(Canvas canvas, int w, int h, out Camera cam) {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.Create();
            var go = new GameObject("YAFE test UI camera");
            cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.magenta;
            cam.orthographic = true;
            cam.targetTexture = rt;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 10f;
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            return tex;
        }

        static RectInt ScreenRect(RectTransform rt, Camera cam, int w, int h) {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            int x0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(a.x, b.x)), 0, w - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(a.y, b.y)), 0, h - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(a.x, b.x)), 0, w - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(a.y, b.y)), 0, h - 1);
            return new RectInt(x0, y0, Mathf.Max(1, x1 - x0), Mathf.Max(1, y1 - y0));
        }

        delegate Color Sampler(int x, int y);

        static Sampler Of(byte[] rgb, int width) {
            return (x, y) => {
                int i = (y * width + x) * 3;
                return new Color(rgb[i] / 255f, rgb[i + 1] / 255f, rgb[i + 2] / 255f);
            };
        }

        static Sampler Of(Texture2D tex) {
            Color32[] px = tex.GetPixels32();
            int w = tex.width;
            return (x, y) => px[y * w + x];
        }

        static Color Cell(Sampler s, RectInt r, int i, int j, int n) {
            int x0 = r.xMin + r.width * i / n, x1 = r.xMin + r.width * (i + 1) / n;
            int y0 = r.yMin + r.height * j / n, y1 = r.yMin + r.height * (j + 1) / n;
            Color acc = Color.clear;
            int count = 0;
            for (int y = y0; y < y1; y++) {
                for (int x = x0; x < x1; x++) { acc += s(x, y); count++; }
            }
            return count > 0 ? acc / count : acc;
        }

        /// Mean absolute RGB difference of two regions, each box-averaged to n x n cells (0..1).
        static float MeanCellDiff(Sampler a, RectInt ra, Sampler b, RectInt rb, int n, bool flipB) {
            float sum = 0f;
            for (int j = 0; j < n; j++) {
                for (int i = 0; i < n; i++) {
                    Color ca = Cell(a, ra, i, j, n);
                    Color cb = Cell(b, rb, i, flipB ? n - 1 - j : j, n);
                    sum += (Mathf.Abs(ca.r - cb.r) + Mathf.Abs(ca.g - cb.g) + Mathf.Abs(ca.b - cb.b)) / 3f;
                }
            }
            return sum / (n * n);
        }

        struct PixelStats {
            public int Large;        // pixels with a channel difference above LargeDiff
            public double Mean;      // mean absolute difference per channel, in levels
            public int Pixels;
            public override string ToString() {
                return "large=" + Large + "/" + Pixels + " mean=" + Mean.ToString("F3");
            }
        }

        /// Pixel by pixel; shiftX compares a(x, y) with b(x + shiftX, y).
        static PixelStats Compare(byte[] a, byte[] b, int width, int height, int shiftX = 0) {
            var s = new PixelStats();
            long sum = 0;
            for (int y = 0; y < height; y++) {
                for (int x = 0; x + shiftX < width; x++) {
                    int i = (y * width + x) * 3, k = (y * width + x + shiftX) * 3;
                    int dr = Math.Abs(a[i] - b[k]), dg = Math.Abs(a[i + 1] - b[k + 1]), db = Math.Abs(a[i + 2] - b[k + 2]);
                    sum += dr + dg + db;
                    if (Math.Max(dr, Math.Max(dg, db)) > LargeDiff) s.Large++;
                    s.Pixels++;
                }
            }
            s.Mean = sum / (3.0 * Math.Max(1, s.Pixels));
            return s;
        }

        /// Mean difference (levels) between tile t of the tiled image and the one-pass image moved by (dx, dy).
        static double TileShiftDiff(byte[] onePass, byte[] tiled, int width, int height, PixelRect t, int dx, int dy) {
            long sum = 0;
            int n = 0;
            for (int y = t.Y; y < t.Y + t.Height; y++) {
                int sy = y + dy;
                if (sy < 0 || sy >= height) continue;
                for (int x = t.X; x < t.X + t.Width; x++) {
                    int sx = x + dx;
                    if (sx < 0 || sx >= width) continue;
                    int i = (y * width + x) * 3, k = (sy * width + sx) * 3;
                    sum += Math.Abs(tiled[i] - onePass[k]) + Math.Abs(tiled[i + 1] - onePass[k + 1]) + Math.Abs(tiled[i + 2] - onePass[k + 2]);
                    n++;
                }
            }
            return sum / (3.0 * Math.Max(1, n));
        }

        /// Alignment of every tile: the tiled pixels must match the one-pass pixels at the same place better than at
        /// any one-pixel shift. Tiles without structure (every shift matches) prove nothing and are skipped.
        /// Returns the number of tiles checked; misaligned tiles are listed in 'problems'.
        static int CheckTileAlignment(byte[] onePass, byte[] tiled, int width, int height, IEnumerable<PixelRect> tiles,
                                      List<string> problems) {
            int checkedTiles = 0;
            foreach (PixelRect t in tiles) {
                double d0 = TileShiftDiff(onePass, tiled, width, height, t, 0, 0);
                double best = double.MaxValue;
                for (int dy = -1; dy <= 1; dy++) {
                    for (int dx = -1; dx <= 1; dx++) {
                        if (dx == 0 && dy == 0) continue;
                        best = Math.Min(best, TileShiftDiff(onePass, tiled, width, height, t, dx, dy));
                    }
                }
                if (best < 1.0) continue;
                checkedTiles++;
                if (!(d0 < best)) {
                    problems.Add("tile " + t.X + "," + t.Y + " " + t.Width + "x" + t.Height + ": in place " + d0.ToString("F2") +
                                 ", best one-pixel shift " + best.ToString("F2"));
                }
            }
            return checkedTiles;
        }

        /// The tile with the largest mean difference (a misplaced or mis-framed tile shows here).
        static double WorstTile(byte[] a, byte[] b, int width, IEnumerable<PixelRect> tiles, out PixelRect worst) {
            double max = -1;
            worst = default(PixelRect);
            foreach (PixelRect t in tiles) {
                long sum = 0;
                for (int y = t.Y; y < t.Y + t.Height; y++) {
                    for (int x = t.X; x < t.X + t.Width; x++) {
                        int i = (y * width + x) * 3;
                        sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
                    }
                }
                double mean = sum / (3.0 * t.Width * t.Height);
                if (mean > max) { max = mean; worst = t; }
            }
            return max;
        }

        static int DistinctColours(byte[] rgb) {
            var set = new HashSet<int>();
            for (int i = 0; i + 2 < rgb.Length; i += 3 * 7) set.Add(rgb[i] << 16 | rgb[i + 1] << 8 | rgb[i + 2]);
            return set.Count;
        }

        static int DistinctColours(Texture2D tex) {
            var set = new HashSet<int>();
            Color32[] px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i += 7) set.Add(px[i].r << 16 | px[i].g << 8 | px[i].b);
            return set.Count;
        }

        static Texture2D Decode(byte[] file) {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Assert.IsTrue(tex.LoadImage(file), "the file decodes");
            return tex;
        }

        // ---------------------------------------------------------------- 2D GPU: tiles vs one pass

        // Seahorse valley of the Mandelbrot set: filaments everywhere (chaotic boundary pixels).
        static Fractal2DSettings SeahorseValley(double zoom, int iterations) {
            return new Fractal2DSettings {
                zoom = zoom, panX = 0.743643887037151, panY = -0.131825904205330, iterations = iterations, aspect = 9f / 16f
            };
        }

        // The whole set at 100 iterations: smooth bands outside, few boundary pixels.
        static Fractal2DSettings WholeSet() {
            return new Fractal2DSettings { zoom = 3.2, panX = 0.6, panY = 0.0, iterations = 100, aspect = 9f / 16f };
        }

        /// One-pass vs 28 tiles of odd sizes. A tile view is the one-pass view up to float rounding of c, so pixels
        /// whose orbit is chaotic (filaments at the set boundary) can change colour: maxLargeFraction allows them.
        /// Misplaced tiles, seams or a wrong tile view fail the alignment check and the mean.
        static void CheckGpuTilesAgainstOnePass(Fractal2DSettings s, DeepZoomMode expectedPath, string name,
                                                double maxLargeFraction, double maxMean) {
            const int W = 640, H = 360;
            var one = new GpuFractalTiles(s, W, H, 0f, 1024);
            var tiled = new GpuFractalTiles(s, W, H, 0f, 97);
            Assert.AreEqual(1, one.Tiles.Count, "reference: one pass");
            Assert.Greater(tiled.Tiles.Count, 20, "many tiles with odd sizes");
            Assert.AreEqual(expectedPath, tiled.Settings.deepZoom, "shader path under test");
            var tiles = new List<PixelRect>(tiled.Tiles);
            byte[] a = RenderNow(one);
            byte[] b = RenderNow(tiled);
            SavePng(name + "_onepass.png", a, W, H);
            SavePng(name + "_tiled.png", b, W, H);

            PixelStats same = Compare(a, b, W, H);
            PixelStats shifted = Compare(a, b, W, H, 1);
            PixelRect worst;
            double worstMean = WorstTile(a, b, W, tiles, out worst);
            var problems = new List<string>();
            int aligned = CheckTileAlignment(a, b, W, H, tiles, problems);
            string info = name + ": tiled vs one pass " + same + "; shifted by one pixel " + shifted + "; worst tile " +
                          worst.X + "," + worst.Y + " " + worst.Width + "x" + worst.Height + " mean=" + worstMean.ToString("F3") +
                          "; tiles with structure checked for alignment " + aligned + "/" + tiles.Count +
                          "; distinct colours " + DistinctColours(a);
            Debug.Log("[TiledExportPlayModeTests] " + info);
            Assert.Greater(DistinctColours(a), 50, "the view has structure, so the comparison means something: " + info);
            Assert.IsEmpty(problems, "misaligned tiles: " + string.Join("; ", problems) + "\n" + info);
            Assert.GreaterOrEqual(aligned, 3, "enough tiles with structure to check the alignment: " + info);
            Assert.LessOrEqual(same.Large, (int)(maxLargeFraction * W * H), info);
            Assert.Less(same.Mean, maxMean, info);
            Assert.Greater(shifted.Mean, 2.0 * same.Mean + 0.5, "a one-pixel shift must show: " + info);
        }

        [UnityTest]
        public IEnumerator GpuTiles_MatchOnePassRender_WholeSet() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return null;
            CheckGpuTilesAgainstOnePass(WholeSet(), DeepZoomMode.Off, "gpu_tiles_whole", 0.002, 0.2);
        }

        [UnityTest]
        public IEnumerator GpuTiles_MatchOnePassRender_Filaments() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return null;
            CheckGpuTilesAgainstOnePass(SeahorseValley(0.05, 400), DeepZoomMode.Off, "gpu_tiles", 0.03, 2.5);
        }

        [UnityTest]
        public IEnumerator GpuTiles_MatchOnePassRender_DeepZoom() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return null;
            CheckGpuTilesAgainstOnePass(SeahorseValley(1e-4, 800), DeepZoomMode.On, "gpu_tiles_deep", 0.05, 2.5);
        }

        // ---------------------------------------------------------------- 2D GPU: export vs screen

        [UnityTest]
        public IEnumerator Gpu2D_Export_ShowsTheScreenView() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return CheckExportShowsTheScreen(false, "gpu2d");
        }

        // Deep zoom forced On from the shell options: the screen and the export draw with the double-single path.
        [UnityTest]
        public IEnumerator Gpu2D_Export_ShowsTheScreenView_DeepZoomPath() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return CheckExportShowsTheScreen(true, "gpu2d_deep");
        }

        static IEnumerator CheckExportShowsTheScreen(bool forceDeepZoom, string name) {
            yield return OpenPage(2, 30);
            GameObject mandel = FindPath(Page2 + "/Fractal Mandelbrot");
            Assert.IsNotNull(mandel, "Fractal Mandelbrot");
            if (forceDeepZoom) {
                // The Deep zoom row of the shell options (a dropdown descriptor of the GPU catalog).
                object row = null;
                yield return AppScene.WaitShellRow(AppScene.Gpu2D, "Deep zoom", r => row = r);
                var choices = AppScene.RowField<Func<IList<string>>>(row, "options")();
                int on = -1;
                for (int i = 0; i < choices.Count; i++) if (choices[i] == "On") on = i;
                Assert.GreaterOrEqual(on, 0, "'On' in the Deep zoom row");
                AppScene.RowField<Action<int>>(row, "set")(on);
            }
            // An asymmetric view with structure (the default view is mostly the black inside).
            Component move = mandel.GetComponent("CameraMovementController");
            Assert.IsNotNull(move, "CameraMovementController");
            move.GetType().GetMethod("SetZoom").Invoke(move, new object[] { 1.2 });
            move.GetType().GetMethod("SetPosition").Invoke(move, new object[] { 0.45, -0.5 });
            yield return Frames(200);   // smooth zoom and pan settle

            // The shell shows a crop of the square view (ViewCrop, RawImage.uvRect); the export has the whole square.
            var image = mandel.GetComponent<RawImage>();
            Rect crop = image.uvRect;
            Fractal2DSettings s = SettingsOf(mandel, "MandelbrotGPU");
            Assert.AreEqual(forceDeepZoom ? DeepZoomMode.On : DeepZoomMode.Auto, s.deepZoom, "deep zoom mode on screen");
            Canvas canvas = FindPath("Canvas").GetComponent<Canvas>();
            const int w = 1280, h = 800;
            Camera cam;
            Texture2D screen = RenderCanvas(canvas, w, h, out cam);
            RectInt rs = ScreenRect(image.rectTransform, cam, w, h);

            // Same frame: the button's own renderer, 16:9.
            const int W = 1280, H = 720;
            var renderer = (GpuFractalTiles)CreateRenderer(Listener(Page2 + "/Fractal Mandelbrot", "ExportListener"), W, H, 0);
            Assert.AreEqual(forceDeepZoom ? DeepZoomMode.On : DeepZoomMode.Off, renderer.Settings.deepZoom, "export shader path");
            byte[] rgb = RenderNow(renderer);
            // "Contain": the screen view sits in the middle of the export.
            PlaneView full = ExportGeometry.GpuExportView(s, W, H);
            double fx = Math.Abs(s.zoom) / Math.Abs(full.ExtentX), fy = Math.Abs(s.zoom * s.aspect) / Math.Abs(full.ExtentY);
            int subW = (int)Math.Round(W * fx), subH = (int)Math.Round(H * fy);
            var square = new RectInt((W - subW) / 2, (H - subH) / 2, subW, subH);
            // The part of the square the screen shows.
            var re = new RectInt(square.x + Mathf.RoundToInt(crop.x * square.width), square.y + Mathf.RoundToInt(crop.y * square.height),
                                 Mathf.RoundToInt(crop.width * square.width), Mathf.RoundToInt(crop.height * square.height));
            float diff = MeanCellDiff(Of(screen), rs, Of(rgb, W), re, 32, false);
            float flipped = MeanCellDiff(Of(screen), rs, Of(rgb, W), re, 32, true);

            File.WriteAllBytes(Path.Combine(OutDir(), name + "_screen.png"), screen.EncodeToPNG());
            SavePng(name + "_export_1280x720.png", rgb, W, H);
            string info = name + ": export vs screen mean diff=" + diff.ToString("F4") + " (flipped " + flipped.ToString("F4") +
                          "); screen rect " + rs + "; screen view in export " + re + " (crop " + crop + "); zoom=" + s.zoom + " aspect=" + s.aspect;
            Debug.Log("[TiledExportPlayModeTests] " + info);
            Assert.Greater(DistinctColours(rgb), 20, "export has structure: " + info);
            Assert.Less(diff, 0.05f, info);
            Assert.Greater(flipped, diff * 2f, "the view must not be symmetric, else the comparison proves little: " + info);
        }

        // ---------------------------------------------------------------- 2D CPU

        [UnityTest]
        public IEnumerator Cpu2D_ScreenSizeExport_IsTheScreenImage_AndBandsStitch() {
            yield return OpenPage(1, 10);
            GameObject go = FindPath(Page1 + "/Fractal Mandelbrot");
            Assert.IsNotNull(go, "CPU Fractal Mandelbrot");
            Component fractal = go.GetComponent("MandelbrotCPU");
            Assert.IsNotNull(fractal, "MandelbrotCPU");
            yield return WaitCpuFinished(fractal, 120f);
            Texture2D tex = Field<Texture2D>(Field<object>(fractal, "rp"), "tex2D");
            Color32[] screen = tex.GetPixels32();
            int W = tex.width, H = tex.height;
            Component listener = Listener(Page1 + "/Fractal Mandelbrot", "ExportListener");

            // Screen size, automatic bands: the same kernel parameters, so the same pixels.
            var whole = new byte[ExportGeometry.RgbBytes(W, H)];
            yield return RenderOverFrames(CreateRenderer(listener, W, H, 0), whole, 120f);
            // Thin bands (37 rows): x is bit-exact, y within rounding.
            var bands = new byte[whole.Length];
            ITiledRenderer banded = CreateRenderer(listener, W, H, 37);
            string bandInfo = banded.Description;
            yield return RenderOverFrames(banded, bands, 120f);

            int diffWhole = 0;
            var screenRgb = new byte[whole.Length];
            for (int k = 0; k < screen.Length; k++) {
                screenRgb[k * 3] = screen[k].r; screenRgb[k * 3 + 1] = screen[k].g; screenRgb[k * 3 + 2] = screen[k].b;
                if (screen[k].r != whole[k * 3] || screen[k].g != whole[k * 3 + 1] || screen[k].b != whole[k * 3 + 2]) diffWhole++;
            }
            PixelStats banding = Compare(screenRgb, bands, W, H);
            SavePng("cpu2d_screen.png", screenRgb, W, H);
            SavePng("cpu2d_export_screen_size.png", whole, W, H);
            SavePng("cpu2d_export_bands37.png", bands, W, H);
            string info = W + "x" + H + ": screen-size export differs at " + diffWhole + " pixels; " + bandInfo + " vs screen " + banding;
            Debug.Log("[TiledExportPlayModeTests] " + info);
            Assert.Greater(DistinctColours(screenRgb), 10, "the screen image has structure: " + info);
            Assert.AreEqual(0, diffWhole, info);
            Assert.LessOrEqual(banding.Large, W * H / 1000, info);
        }

        // ---------------------------------------------------------------- export buttons (end to end)

        [UnityTest]
        public IEnumerator Gpu2D_ExportButton_SavesScreenAnd1080p() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return OpenPage(2, 30);
            var files = CaptureFiles();
            yield return AppScene.WaitShellRow(AppScene.Gpu2D, SaveMandelbrot, r => { });

            ExportSelection.Selected = ExportPresets.Screen;
            yield return null;   // the button follows the state of the view in its Update
            AppScene.Click(AppScene.Gpu2D, SaveMandelbrot);
            float start = Time.realtimeSinceStartup;
            while (files.Count == 0 && Time.realtimeSinceStartup - start < 10f) yield return null;
            Assert.AreEqual(1, files.Count, "Screen export");
            Assert.AreEqual("MandelbrotImage_0.png", files[0].Key);
            Texture2D shot = Decode(files[0].Value);
            Assert.Greater(DistinctColours(shot), 20, "Screen export has content");

            Assert.IsTrue(ExportSelection.Select("1080p"));
            yield return null;   // the button follows the state of the view in its Update
            AppScene.Click(AppScene.Gpu2D, SaveMandelbrot);
            yield return WaitForExport(120f);
            Assert.AreEqual(2, files.Count, "1080p export; last: " + ExportPipeline.Last);
            Assert.AreEqual("MandelbrotImage_1920x1080_1.png", files[1].Key);
            int w, h;
            Assert.IsTrue(ExportEncoder.TryReadPngSize(files[1].Value, out w, out h));
            Assert.AreEqual(1920, w);
            Assert.AreEqual(1080, h);
            Assert.Greater(DistinctColours(Decode(files[1].Value)), 20, "1080p export has content");
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
            File.WriteAllBytes(Path.Combine(OutDir(), "e2e_gpu2d_1080p.png"), files[1].Value);
            Debug.Log("[TiledExportPlayModeTests] GPU 1080p: " + ExportPipeline.Last);
        }

        [UnityTest]
        public IEnumerator Cpu2D_ExportButton_Saves1080pJpg() {
            yield return OpenPage(1, 10);
            GameObject go = FindPath(Page1 + "/Fractal Mandelbrot");
            Assert.IsNotNull(go, "CPU Fractal Mandelbrot");
            yield return WaitCpuFinished(go.GetComponent("MandelbrotCPU"), 120f);
            yield return AppScene.WaitShellRow(AppScene.Cpu2D, FormatMandelbrot, r => { });
            AppScene.Choose(AppScene.Cpu2D, FormatMandelbrot, "JPG");

            var files = CaptureFiles();
            Assert.IsTrue(ExportSelection.Select("1080p"));
            yield return null;   // the button follows the state of the view in its Update
            AppScene.Click(AppScene.Cpu2D, SaveMandelbrot);
            yield return WaitForExport(180f);
            Assert.AreEqual(1, files.Count, "one file; last: " + ExportPipeline.Last);
            Assert.AreEqual("MandelbrotImage_1920x1080_0.jpg", files[0].Key);
            byte[] data = files[0].Value;
            Assert.AreEqual(0xFF, data[0]);
            Assert.AreEqual(0xD8, data[1], "JPEG");
            Texture2D tex = Decode(data);
            Assert.AreEqual(1920, tex.width);
            Assert.AreEqual(1080, tex.height);
            Assert.Greater(DistinctColours(tex), 10, "JPG export has content");
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
            File.WriteAllBytes(Path.Combine(OutDir(), "e2e_cpu2d_1080p.jpg"), data);
            Debug.Log("[TiledExportPlayModeTests] CPU 1080p: " + ExportPipeline.Last);
        }

        // A page switch deactivates the page of the export button (PageSwitcher), and Unity stops the coroutines of a
        // deactivated object. The export must finish anyway, and the next export must start.
        [UnityTest]
        public IEnumerator Cpu2D_PageSwitchDuringExport_TheExportFinishes() {
            yield return OpenPage(1, 10);
            GameObject go = FindPath(Page1 + "/Fractal Mandelbrot");
            Assert.IsNotNull(go, "CPU Fractal Mandelbrot");
            yield return WaitCpuFinished(go.GetComponent("MandelbrotCPU"), 120f);
            yield return AppScene.WaitShellRow(AppScene.Cpu2D, FormatMandelbrot, r => { });
            AppScene.Choose(AppScene.Cpu2D, FormatMandelbrot, "PNG");
            Component listener = Listener(Page1 + "/Fractal Mandelbrot", "ExportListener");

            var files = CaptureFiles();
            Assert.IsTrue(ExportSelection.Select("4k"));
            yield return null;   // the button follows the state of the view in its Update
            AppScene.Click(AppScene.Cpu2D, SaveMandelbrot);
            Assert.IsTrue(ExportPipeline.Busy, "the 4K export runs; last: " + ExportPipeline.Last);
            AppScene.SelectPage(AppScene.Gpu2D);
            Assert.IsFalse(listener.gameObject.activeInHierarchy, "the CPU page closed during the export");
            Assert.IsTrue(ExportPipeline.Busy, "the export still runs after the page switch");

            yield return WaitForExport(240f);
            Assert.AreEqual(1, files.Count, "one file; last: " + ExportPipeline.Last);
            Assert.AreEqual("MandelbrotImage_3840x2160_0.png", files[0].Key);
            int w, h;
            Assert.IsTrue(ExportEncoder.TryReadPngSize(files[0].Value, out w, out h));
            Assert.AreEqual(3840, w);
            Assert.AreEqual(2160, h);
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
            Debug.Log("[TiledExportPlayModeTests] CPU 4K across a page switch: " + ExportPipeline.Last);

            // The CPU button counted its file (ExportRequest.Done ran while its page was closed).
            FieldInfo counted = listener.GetType().GetField("countMandelbrot", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(counted, "ExportListener.countMandelbrot");
            Assert.AreEqual(1, (int)counted.GetValue(listener), "the CPU export was counted");

            // The next export starts: the GPU page, open now, exports at 1080p.
            Assert.IsTrue(ExportSelection.Select("1080p"));
            yield return AppScene.WaitShellRow(AppScene.Gpu2D, SaveMandelbrot, r => { });
            yield return null;   // the button follows the state of the view in its Update
            AppScene.Click(AppScene.Gpu2D, SaveMandelbrot);
            yield return WaitForExport(120f);
            Assert.AreEqual(2, files.Count, "second file; last: " + ExportPipeline.Last);
            Assert.AreEqual("MandelbrotImage_1920x1080_0.png", files[1].Key);
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
        }

        // ---------------------------------------------------------------- 3D

        static Component ActiveRaymarch() {
            foreach (Camera c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) {
                Component r = c.GetComponent("RaymarchController");
                if (r != null && c.isActiveAndEnabled) return r;
            }
            Assert.Fail("no active RaymarchController");
            return null;
        }

        static RawImage MandelbulbImage() {
            foreach (RawImage img in UnityEngine.Object.FindObjectsByType<RawImage>(FindObjectsSortMode.None)) {
                if (img.CompareTag("Mandelbulb")) return img;
            }
            Assert.Fail("no RawImage tagged Mandelbulb");
            return null;
        }

        /// The 3D page with a still camera at full resolution (no automatic rotation, no adaptive quality).
        /// The camera glides on after the rotation stops (SimpleCameraController), and the image on the screen is one frame
        /// older than an export. A slow frame just before the images makes that step large (local issue 66). The fixed frame
        /// times force this case in every run: fast frames, then a slow one.
        static IEnumerator Open3DStill() {
            try {
                Time.captureDeltaTime = 0.002f;
                yield return OpenPage(3, 60);
                const string rotation = "toggle:Automatic Cam Toggle";
                yield return AppScene.WaitShellRow(AppScene.Gpu3D, rotation, r => { });
                AppScene.Switch(AppScene.Gpu3D, rotation, false);
                Component raymarch = ActiveRaymarch();
                raymarch.GetType().GetField("adaptiveQuality").SetValue(raymarch, false);
                yield return Frames(9);
                Time.captureDeltaTime = 0.033f;
                yield return null;
            } finally {
                Time.captureDeltaTime = 0f;
            }
            yield return CameraStill(ActiveRaymarch().transform);
        }

        /// Waits until the camera has the same position and rotation in three frames, so the screen shows that view.
        static IEnumerator CameraStill(Transform camera) {
            float start = Time.realtimeSinceStartup;
            Vector3 position = camera.position;
            Quaternion rotation = camera.rotation;
            for (int same = 0; same < 3;) {
                if (Time.realtimeSinceStartup - start > 20f) Assert.Fail("the 3D camera still moves after 20 s");
                yield return null;
                // Equals: the == of Unity takes positions as equal that differ by 0.00001.
                same = camera.position.Equals(position) && camera.rotation.Equals(rotation) ? same + 1 : 0;
                position = camera.position;
                rotation = camera.rotation;
            }
        }

        [UnityTest]
        public IEnumerator Gpu3D_TiledExport_MatchesOnePass_AndTheScreen() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return Open3DStill();
            Component listener = Listener(Viewer3D, "ExportListener3DScene");

            // Tiles vs one pass, same frozen camera.
            const int W = 320, H = 180;
            var tiledRenderer = (RaymarchTiles)CreateRenderer(listener, W, H, 37);
            var tiles = new List<PixelRect>(tiledRenderer.Tiles);
            byte[] one = RenderNow(CreateRenderer(listener, W, H, 1024));
            byte[] tiled = RenderNow(tiledRenderer);
            SavePng("gpu3d_onepass.png", one, W, H);
            SavePng("gpu3d_tiled.png", tiled, W, H);
            PixelStats same = Compare(one, tiled, W, H);
            PixelStats shifted = Compare(one, tiled, W, H, 1);
            PixelRect worst;
            double worstMean = WorstTile(one, tiled, W, tiles, out worst);
            string info = "3D tiled vs one pass " + same + "; shifted " + shifted + "; worst tile " + worst.X + "," + worst.Y +
                          " mean=" + worstMean.ToString("F3") + "; tiles " + tiles.Count + "; distinct " + DistinctColours(one);
            Debug.Log("[TiledExportPlayModeTests] " + info);
            Assert.Greater(DistinctColours(one), 20, "the 3D view has structure: " + info);
            Assert.Less(same.Large, W * H / 50, info);
            Assert.Less(same.Mean, 2.0, info);
            Assert.Less(worstMean, 8.0, info);
            Assert.Greater(shifted.Mean, 2.0 * same.Mean + 0.2, "a one-pixel shift must show: " + info);

            // The export vs the camera's own image (the render texture the 3D view shows), same frame. The cameras
            // are children of the Canvas, so nothing here may touch the canvas before the snapshot.
            RawImage image = MandelbulbImage();
            var rt = image.texture as RenderTexture;
            Assert.IsNotNull(rt, "the 3D view shows the camera's render texture");
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), image.uvRect, "the view shows the whole render texture");
            int CW = rt.width, CH = rt.height;
            byte[] camera = ReadScreenBytes(rt);
            byte[] atSize = RenderNow(CreateRenderer(listener, CW, CH, 0));
            // Twice as wide: "contain" keeps the vertical field of view, so the camera image is the middle half.
            byte[] wide = RenderNow(CreateRenderer(listener, 2 * CW, CH, 0));
            byte[] middle = Crop(wide, 2 * CW, new RectInt(CW / 2, 0, CW, CH));
            SavePng("gpu3d_camera.png", camera, CW, CH);
            SavePng("gpu3d_export_camera_size.png", atSize, CW, CH);
            SavePng("gpu3d_export_double_width.png", wide, 2 * CW, CH);

            PixelStats vsCamera = Compare(camera, atSize, CW, CH);
            PixelStats vsCameraWide = Compare(camera, middle, CW, CH);
            // The default view looks at the bulb head-on (nearly mirror-symmetric), so the orientation check is
            // per pixel: an upside-down export must differ far more than the export does.
            PixelStats vsFlipped = Compare(camera, FlipRows(atSize, CW, CH), CW, CH);
            string info2 = "3D camera " + CW + "x" + CH + " (sRGB " + rt.sRGB + "): export at camera size " + vsCamera +
                           "; middle half of a double-width export " + vsCameraWide + "; upside-down export " + vsFlipped +
                           "; distinct " + DistinctColours(camera);
            Debug.Log("[TiledExportPlayModeTests] " + info2);
            Assert.Greater(DistinctColours(camera), 20, "the camera image has structure: " + info2);
            Assert.LessOrEqual(vsCamera.Large, CW * CH / 50, info2);
            Assert.Less(vsCamera.Mean, 2.0, info2);
            Assert.LessOrEqual(vsCameraWide.Large, CW * CH / 50, info2);
            Assert.Less(vsCameraWide.Mean, 2.0, info2);
            Assert.Greater(vsFlipped.Mean, 10.0 * vsCamera.Mean + 0.5, "an upside-down export must show: " + info2);
        }

        static byte[] FlipRows(byte[] rgb, int width, int height) {
            var flipped = new byte[rgb.Length];
            for (int y = 0; y < height; y++) {
                Buffer.BlockCopy(rgb, y * width * 3, flipped, (height - 1 - y) * width * 3, width * 3);
            }
            return flipped;
        }

        /// The bytes the screen shows for a render texture: a linear target holds linear values, which the UI
        /// writes sRGB-encoded to the screen; an sRGB target already holds the encoded bytes.
        static byte[] ReadScreenBytes(RenderTexture rt) {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            Color32[] px = tex.GetPixels32();
            UnityEngine.Object.Destroy(tex);
            bool encode = !rt.sRGB;
            var rgb = new byte[px.Length * 3];
            for (int k = 0; k < px.Length; k++) {
                rgb[k * 3] = encode ? ToSrgb(px[k].r) : px[k].r;
                rgb[k * 3 + 1] = encode ? ToSrgb(px[k].g) : px[k].g;
                rgb[k * 3 + 2] = encode ? ToSrgb(px[k].b) : px[k].b;
            }
            return rgb;
        }

        static byte ToSrgb(byte linear) {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(linear / 255f) * 255f), 0, 255);
        }

        static byte[] Crop(byte[] rgb, int width, RectInt r) {
            var outRgb = new byte[r.width * r.height * 3];
            for (int y = 0; y < r.height; y++) {
                Buffer.BlockCopy(rgb, ((r.y + y) * width + r.x) * 3, outRgb, y * r.width * 3, r.width * 3);
            }
            return outRgb;
        }

        [UnityTest]
        public IEnumerator Gpu3D_SaveButton_Saves1080pPng() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return Open3DStill();
            var files = CaptureFiles();
            Assert.IsTrue(ExportSelection.Select("1080p"));
            yield return null;   // the button follows the state of the view in its Update
            AppScene.Click(AppScene.Gpu3D, "button:Save Button");
            yield return WaitForExport(180f);
            Assert.AreEqual(1, files.Count, "one file; last: " + ExportPipeline.Last);
            Assert.AreEqual("Fractal3D_1920x1080_0.png", files[0].Key);
            int w, h;
            Assert.IsTrue(ExportEncoder.TryReadPngSize(files[0].Value, out w, out h));
            Assert.AreEqual(1920, w);
            Assert.AreEqual(1080, h);
            Assert.Greater(DistinctColours(Decode(files[0].Value)), 20, "3D export has content");
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
            File.WriteAllBytes(Path.Combine(OutDir(), "e2e_gpu3d_1080p.png"), files[0].Value);
            Debug.Log("[TiledExportPlayModeTests] 3D 1080p: " + ExportPipeline.Last);
        }

        // ---------------------------------------------------------------- options row

        // The "Export resolution" row is in the shell options of the three pages and sets the export choice.
        [UnityTest]
        public IEnumerator ExportResolutionRow_IsInTheShellOptions_OfTheThreePages() {
            foreach (int page in new[] { AppScene.Cpu2D, AppScene.Gpu2D, AppScene.Gpu3D }) {
                yield return OpenPage(page, 5);
                object row = null;
                float start = Time.realtimeSinceStartup;
                while (row == null && Time.realtimeSinceStartup - start < 30f) {
                    row = ShellRow("export:resolution", page);
                    if (row == null) yield return null;
                }
                Assert.IsNotNull(row, "'Export resolution' row on page " + page);
                var options = (Func<IList<string>>)row.GetType().GetField("options").GetValue(row);
                CollectionAssert.AreEqual(ExportSelection.Labels(), options(), "page " + page);
                var set = (Action<int>)row.GetType().GetField("set").GetValue(row);
                set(new List<string>(options()).IndexOf(ExportPresets.UHD4K.Label));   // a user choice
                yield return null;
                Assert.AreSame(ExportPresets.UHD4K, ExportSelection.Selected, "the row sets the choice on page " + page);
                ExportSelection.Selected = ExportPresets.Screen;
            }
        }

        // A row of the options the shell built for the page, or null.
        static object ShellRow(string id, int page) {
            GameObject go = GameObject.Find("YAFE Toolkit Shell");
            if (go == null) return null;
            Component shell = go.GetComponent(Type.GetType("YAFE.UI.Toolkit.ToolkitShell, Assembly-CSharp"));
            if (shell == null) return null;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            object options = shell.GetType().GetField("options", all).GetValue(shell);
            if (options == null || !(bool)options.GetType().GetProperty("Built").GetValue(options)) return null;
            if (Convert.ToInt32(options.GetType().GetProperty("Page").GetValue(options)) != page) return null;
            return options.GetType().GetMethod("Find").Invoke(options, new object[] { id });
        }
    }
}
