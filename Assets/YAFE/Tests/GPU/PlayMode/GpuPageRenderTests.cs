using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TMPro;
using YAFE.GPU.TestShared;

namespace YAFE.GPU.PlayModeTests {

    /// Runs the real scene in Play Mode, opens a GPU tab like a user click, renders the canvas
    /// into a texture and checks that the fractal images show content. This covers the UI path
    /// (RawImage + runtime material) that the Editor render verification (Graphics.Blit) does not.
    /// Output: PNG + diagnostics in -yafeOut <dir> (default <project>/Temp/YAFE-PlayMode).
    public class GpuPageRenderTests {

        const string SceneName = "FractalsUIScene";

        static string OutDir() {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) {
                if (args[i] == "-yafeOut") return args[i + 1];
            }
            return Path.Combine(Application.dataPath, "../Temp/YAFE-PlayMode");
        }

        // Finds "Root/A/B": the root object, then each next name as the shallowest descendant (inactive included),
        // so containers added around the original hierarchy (Canvas/Safe Area/...) do not break the lookup.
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

        // Breadth first: the shallowest match wins (pages contain their own inner "Tab Area" / "Page Area").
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

        // Saved UI state (tab, view switch, options) would change what the scene shows.
        [SetUp]
        public void ClearSavedUiState() { YAFE.UI.YafePrefs.DeleteAll(); AppScene.SkipWelcome(); }

        [TearDown]
        public void ClearSavedUiStateAfter() { YAFE.UI.YafePrefs.DeleteAll(); }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        /// Renders the whole canvas through a temporary camera (the scene canvas is Screen Space Overlay,
        /// which a batch-mode Editor never presents). Only the runtime copy changes; the scene asset does not.
        static Texture2D RenderCanvas(Canvas canvas, int w, int h, out Camera cam, bool sRGB = true) {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32,
                sRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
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
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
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

        static int DistinctColours(Texture2D tex, RectInt r) {
            var set = new HashSet<int>();
            int step = Mathf.Max(1, Mathf.Min(r.width, r.height) / 64);
            for (int y = r.yMin; y < r.yMax; y += step) {
                for (int x = r.xMin; x < r.xMax; x += step) {
                    Color32 c = tex.GetPixel(x, y);
                    set.Add((c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3));
                }
            }
            return set.Count;
        }

        static void Describe(StringBuilder sb, string label, RawImage img) {
            sb.AppendLine(label + ": activeInHierarchy=" + img.gameObject.activeInHierarchy + " enabled=" + img.enabled +
                          " color=" + img.color + " rect=" + img.rectTransform.rect.size);
            Material m = img.material;
            Material r = img.materialForRendering;
            sb.AppendLine("  material=" + (m ? m.name + " / " + m.shader.name + " supported=" + m.shader.isSupported : "null"));
            sb.AppendLine("  materialForRendering=" + (r ? r.name + " / " + r.shader.name : "null"));
            if (m) {
                sb.AppendLine("  keywords=" + string.Join(" ", m.shaderKeywords));
                var local = new List<string>();
                foreach (var k in m.enabledKeywords) local.Add(k.name);
                sb.AppendLine("  enabledKeywords=" + string.Join(" ", local));
                // Same material straight into a texture: separates "material is wrong" from "UI draw is wrong".
                var rt = RenderTexture.GetTemporary(128, 128, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(null, rt, m);
                RenderTexture.active = rt;
                var t = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
                t.Apply();
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                sb.AppendLine("  direct Blit distinct colours=" + DistinctColours(t, new RectInt(0, 0, 128, 128)) +
                              " centre=" + t.GetPixel(64, 64));
                foreach (string p in new[] { "_Zoom", "_Pan", "_TrapParams" }) {
                    if (m.HasProperty(p)) sb.AppendLine("  " + p + "=" + m.GetVector(p));
                }
                foreach (string p in new[] { "_Iterations", "_BailoutSq", "_ColorMode", "_Aspect", "_DSOne", "_Degree" }) {
                    if (m.HasProperty(p)) sb.AppendLine("  " + p + "=" + m.GetFloat(p));
                }
            }
        }

        [UnityTest]
        public IEnumerator Page2D_GPU_ShowsMandelbrotAndJulia() {
            GpuTestGuard.RequireGraphicsDevice();
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(2);
            yield return Frames(30);

            GameObject mandel = FindPath("Canvas/Page Area/Page 2 - 2D Fractals GPU/Fractal Mandelbrot");
            GameObject julia = FindPath("Canvas/Page Area/Page 2 - 2D Fractals GPU/Fractal Julia");
            Assert.IsNotNull(mandel, "Fractal Mandelbrot");
            Assert.IsNotNull(julia, "Fractal Julia");
            var sb = new StringBuilder();
            Describe(sb, "Mandelbrot", mandel.GetComponent<RawImage>());
            Describe(sb, "Julia", julia.GetComponent<RawImage>());

            Canvas canvas = FindPath("Canvas").GetComponent<Canvas>();
            const int w = 1280, h = 800;
            Camera cam;
            Texture2D tex = RenderCanvas(canvas, w, h, out cam);
            RectInt rm = ScreenRect(mandel.GetComponent<RectTransform>(), cam, w, h);
            RectInt rj = ScreenRect(julia.GetComponent<RectTransform>(), cam, w, h);
            int dm = DistinctColours(tex, rm);
            int dj = DistinctColours(tex, rj);
            sb.AppendLine("screen rect Mandelbrot=" + rm + " distinct colours=" + dm);
            sb.AppendLine("screen rect Julia=" + rj + " distinct colours=" + dj);

            string dir = OutDir();
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "playmode_page2d_gpu.png"), tex.EncodeToPNG());
            File.WriteAllText(Path.Combine(dir, "playmode_page2d_gpu.txt"), sb.ToString());
            Debug.Log("[GpuPageRenderTests]\n" + sb);

            Assert.Greater(dm, 20, "Mandelbrot image looks empty:\n" + sb);
            // The scene starts with c = 0, whose Julia set is the unit disk: black inside, a few bands outside.
            Assert.Greater(dj, 3, "Julia image looks empty:\n" + sb);
            Color centre = tex.GetPixel(rj.xMin + rj.width / 2, rj.yMin + rj.height / 2);
            Color corner = tex.GetPixel(rj.xMin + 2, rj.yMin + 2);
            Assert.Less(centre.r + centre.g + centre.b, 0.05f, "Julia centre (inside the set) should be black:\n" + sb);
            Assert.Greater(corner.r + corner.g + corner.b, 0.5f, "Julia corner (outside) should be coloured:\n" + sb);
        }

        [UnityTest]
        public IEnumerator Page3D_GPU_ShowsFractal() {
            GpuTestGuard.RequireGraphicsDevice();
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(3);
            yield return Frames(30);

            RawImage target = null;
            foreach (RawImage img in UnityEngine.Object.FindObjectsByType<RawImage>(FindObjectsSortMode.None)) {
                if (img.CompareTag("Mandelbulb")) target = img;
            }
            Assert.IsNotNull(target, "RawImage tagged Mandelbulb");
            Canvas canvas = FindPath("Canvas").GetComponent<Canvas>();
            const int w = 1280, h = 800;
            Camera cam;
            Texture2D tex = RenderCanvas(canvas, w, h, out cam);
            RectInt r = ScreenRect(target.rectTransform, cam, w, h);
            int d = DistinctColours(tex, r);
            string dir = OutDir();
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "playmode_page3d_gpu.png"), tex.EncodeToPNG());
            Assert.Greater(d, 20, "3D image looks empty (distinct colours " + d + ")");
        }

        // ---------------------------------------------------------------- review fixes

        const string Page2 = "Canvas/Page Area/Page 2 - 2D Fractals GPU";

        /// The parameter listener lives on "Preferences Area", inactive until the user opens the
        /// settings panel; its Start fills the dropdowns. Open it like the user does.
        static IEnumerator OpenPreferences() {
            GameObject prefs = FindPath(Page2 + "/Page Area/Preferences Area");
            Assert.IsNotNull(prefs, "Preferences Area");
            prefs.SetActive(true);
            yield return Frames(5);
            Assert.IsNotNull(prefs.GetComponent("FractalParametersListenerGPU"), "listener on Preferences Area");
        }

        static T Tagged<T>(string tag) where T : Component {
            foreach (T c in FindPath(Page2).GetComponentsInChildren<T>(true)) {
                if (c.CompareTag(tag)) return c;
            }
            Assert.Fail("no " + typeof(T).Name + " tagged " + tag + " under " + Page2);
            return null;
        }

        static void Select(TMP_Dropdown dropdown, string caption) {
            int index = dropdown.options.FindIndex(o => o.text == caption);
            Assert.GreaterOrEqual(index, 0, caption + " not in dropdown " + dropdown.name);
            dropdown.value = index;   // fires onValueChanged like a user choice
        }

        static Fractal2DSettings SettingsOf(GameObject go, string component) {
            Component c = go.GetComponent(component);
            Assert.IsNotNull(c, component);
            return (Fractal2DSettings)c.GetType().GetProperty("Settings").GetValue(c);
        }

        static Texture2D ReadRT(RenderTexture rt) {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            return tex;
        }

        /// Mean absolute RGB difference of two images (or regions), each box-averaged to n x n cells.
        static float MeanDiff(Texture2D a, RectInt ra, Texture2D b, RectInt rb, int n, bool flipB) {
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

        static Color Cell(Texture2D t, RectInt r, int i, int j, int n) {
            int x0 = r.xMin + r.width * i / n, x1 = r.xMin + r.width * (i + 1) / n;
            int y0 = r.yMin + r.height * j / n, y1 = r.yMin + r.height * (j + 1) / n;
            Color acc = Color.clear;
            int count = 0;
            for (int y = y0; y < y1; y++) {
                for (int x = x0; x < x1; x++) { acc += t.GetPixel(x, y); count++; }
            }
            return count > 0 ? acc / count : acc;
        }

        // CRITICAL 1: Export reads the auxiliary camera RenderTexture; it must show the same fractal as the screen.
        [UnityTest]
        public IEnumerator Export_AuxiliaryRender_MatchesScreenAfterFamilyAndZoomChange() {
            GpuTestGuard.RequireGraphicsDevice();
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(2);
            yield return Frames(30);
            yield return OpenPreferences();

            Select(Tagged<TMP_Dropdown>("DropdownFamily"), "Burning Ship");
            GameObject mandel = FindPath(Page2 + "/Fractal Mandelbrot");
            // A view with structure everywhere (the default view is mostly the black inside).
            Component move = mandel.GetComponent("CameraMovementController");
            Assert.IsNotNull(move, "CameraMovementController");
            move.GetType().GetMethod("SetZoom").Invoke(move, new object[] { 1.2f });
            move.GetType().GetMethod("SetPosition").Invoke(move, new object[] { 0.45f, -0.5f });
            yield return Frames(200);                       // smooth zoom and pan settle

            Fractal2DSettings s = SettingsOf(mandel, "MandelbrotGPU");
            Assert.AreEqual("Burning Ship", s.family);
            Assert.Less(s.zoom, 1.3, "zoom change did not reach the fractal");

            // What ExportListener does: activate the auxiliary renderer, then read the RawImage texture.
            GameObject aux = FindPath(Page2 + "/Mandelbrot Auxiliar Renderer");
            Assert.IsNotNull(aux, "Mandelbrot Auxiliar Renderer");
            aux.SetActive(true);
            yield return Frames(3);
            var image = mandel.GetComponent<RawImage>();
            var exportRT = image.texture as RenderTexture;
            Assert.IsNotNull(exportRT, "RawImage texture is the export RenderTexture");
            Camera auxCam = aux.GetComponentInChildren<Camera>(true);

            // Same frame: export first. The auxiliary camera and quad are children of the Canvas, and
            // RenderCanvas changes the canvas camera/plane distance (which moves them), so render it before.
            auxCam.Render();
            Texture2D export = ReadRT(exportRT);
            Canvas canvas = FindPath("Canvas").GetComponent<Canvas>();
            const int w = 1280, h = 800;
            Camera cam;
            // The compact size classes draw the Julia view as the PiP over the Mandelbrot view (the batch-mode screen
            // is 640x480, and its class follows the display): leave it out of the screen copy, the export has no PiP.
            var juliaImage = FindPath(Page2 + "/Fractal Julia").GetComponent<RawImage>();
            bool juliaShown = juliaImage.enabled;
            juliaImage.enabled = false;
            Texture2D screen = RenderCanvas(canvas, w, h, out cam, exportRT.sRGB);
            juliaImage.enabled = juliaShown;
            RectInt rs = ScreenRect(image.rectTransform, cam, w, h);
            // The shell shows a crop of the square view (ViewCrop, RawImage.uvRect); the export is the whole square.
            Rect crop = image.uvRect;
            var re = new RectInt(Mathf.RoundToInt(crop.x * export.width), Mathf.RoundToInt(crop.y * export.height),
                                 Mathf.RoundToInt(crop.width * export.width), Mathf.RoundToInt(crop.height * export.height));
            float diff = MeanDiff(screen, rs, export, re, 32, false);
            float diffFlipped = MeanDiff(screen, rs, export, re, 32, true);

            string dir = OutDir();
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "playmode_export_screen.png"), screen.EncodeToPNG());
            File.WriteAllBytes(Path.Combine(dir, "playmode_export_rt.png"), export.EncodeToPNG());
            string info = "export vs screen mean diff=" + diff.ToString("F4") + " (flipped " + diffFlipped.ToString("F4") +
                          "), export material=" + auxCam.name + " quad=" +
                          aux.GetComponentInChildren<MeshRenderer>(true).sharedMaterial.name;
            File.WriteAllText(Path.Combine(dir, "playmode_export.txt"), info);
            Debug.Log("[GpuPageRenderTests] " + info);
            Assert.AreEqual(image.material, aux.GetComponentInChildren<MeshRenderer>(true).sharedMaterial,
                "the export quad must use the runtime material");
            Assert.Greater(DistinctColours(export, re), 20, "export image has no structure: " + info);
            Assert.Less(diff, 0.05f, info);
            Assert.Greater(diffFlipped, diff * 2f, "the view must not be symmetric, else the comparison proves little: " + info);
        }

        // WARNING 3: a rejected Henriksen choice must not change the degree.
        [UnityTest]
        public IEnumerator RejectedHenriksen_KeepsTheDegree() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(2);
            yield return Frames(30);
            yield return OpenPreferences();

            Select(Tagged<TMP_Dropdown>("DropdownFamily"), "Burning Ship");
            yield return Frames(3);
            Slider degree = Tagged<Slider>("SliderDegree");
            degree.value = 5;
            yield return Frames(3);
            GameObject mandel = FindPath(Page2 + "/Fractal Mandelbrot");
            Assert.AreEqual(5, SettingsOf(mandel, "MandelbrotGPU").degree, "precondition");

            Select(Tagged<TMP_Dropdown>("DropdownAlgorithm"), FractalCatalog.AlgorithmHenriksen);
            yield return Frames(3);
            Assert.AreEqual(5, SettingsOf(mandel, "MandelbrotGPU").degree, "Mandelbrot degree after rejected Henriksen");
            Assert.AreEqual(5, SettingsOf(FindPath(Page2 + "/Fractal Julia"), "JuliaGPU").degree, "Julia degree");
            Assert.AreEqual(5, (int)degree.value, "slider");
            Assert.IsFalse(SettingsOf(mandel, "MandelbrotGPU").henriksen);
        }

        // WARNING 4: with automatic rotation (on at start), a still user view must reach full resolution.
        [UnityTest]
        public IEnumerator AutoRotation_DoesNotKeepAdaptiveQualityReduced() {
            GpuTestGuard.RequireGraphicsDevice();
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(3);
            yield return Frames(60);
            Component raymarch = null;
            foreach (Camera c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) {
                Component r = c.GetComponent("RaymarchController");
                if (r != null && c.isActiveAndEnabled) raymarch = r;
            }
            Assert.IsNotNull(raymarch, "active RaymarchController");
            var type = raymarch.GetType();
            Assert.IsTrue((bool)type.GetField("adaptiveQuality").GetValue(raymarch), "adaptive quality is on by default");
            Assert.IsTrue((bool)type.GetField("continuousCameraMotion").GetValue(raymarch), "automatic rotation is on at start");
            Assert.IsFalse((bool)type.GetProperty("LastFrameReduced").GetValue(raymarch),
                "automatic rotation must not keep the view at reduced resolution");
        }

        // ---------------------------------------------------------------- shell options (integration)

        // The GPU catalog options (FractalCatalog.Options) appear as rows of the shell options and drive both 2D
        // fractals.
        [UnityTest]
        public IEnumerator ShellOptions_ShowGpuCatalogOptions_2D() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(AppScene.Gpu2D);
            object offset = null, inside = null;
            yield return AppScene.WaitShellRow(AppScene.Gpu2D, "Palette offset", r => offset = r);
            foreach (string row in new[] { "Deep zoom", "Palette density", "Palette cycle speed", "Inside colouring",
                                           "Line trap angle", "Phoenix p" }) {
                Assert.IsNotNull(AppScene.ShellRow(AppScene.Gpu2D, row), "shell options row '" + row + "'");
            }
            AppScene.RowField<Action<float>>(offset, "set")(0.4f);
            yield return null;
            GameObject mandel = FindPath(Page2 + "/Fractal Mandelbrot");
            GameObject julia = FindPath(Page2 + "/Fractal Julia");
            Assert.AreEqual(0.4f, SettingsOf(mandel, "MandelbrotGPU").paletteOffset, 1e-4f, "Mandelbrot palette offset");
            Assert.AreEqual(0.4f, SettingsOf(julia, "JuliaGPU").paletteOffset, 1e-4f, "Julia palette offset");
            inside = AppScene.ShellRow(AppScene.Gpu2D, "Inside colouring");
            AppScene.RowField<Action<int>>(inside, "set")(2);
            yield return null;
            Assert.AreEqual(InsideMode.Orbit, SettingsOf(mandel, "MandelbrotGPU").inside, "inside colouring");
        }

        // W6: the shell slider follows the degree range that the family sets on the original slider.
        [UnityTest]
        public IEnumerator ShellOptions_DegreeRangeFollowsFamily() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(AppScene.Gpu2D);
            yield return Frames(40);
            yield return OpenPreferences();
            object row = null;
            yield return AppScene.WaitShellRow(AppScene.Gpu2D, "slider:Degree Slider", r => row = r);
            Slider original = Tagged<Slider>("SliderDegree");
            var getMin = AppScene.RowField<Func<float>>(row, "getMin");
            var getMax = AppScene.RowField<Func<float>>(row, "getMax");
            var get = AppScene.RowField<Func<float>>(row, "get");
            foreach (string family in new[] { "Newton", "Phoenix", "Polynomial" }) {
                Select(Tagged<TMP_Dropdown>("DropdownFamily"), family);
                yield return Frames(3);
                Assert.AreEqual(original.minValue, getMin(), 1e-4f, family + " min");
                Assert.AreEqual(original.maxValue, getMax(), 1e-4f, family + " max");
                Assert.AreEqual(original.value, get(), 1e-4f, family + " value");
                if (family == "Newton") Assert.AreEqual(3f, getMin(), 1e-4f, "Newton starts at degree 3");
                if (family == "Phoenix") Assert.AreEqual(2f, getMax(), 1e-4f, "Phoenix has degree 2 only");
            }
        }

        [UnityTest]
        public IEnumerator ShellOptions_ShowGpuCatalogOptions_3D() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(AppScene.Gpu3D);
            yield return AppScene.WaitShellRow(AppScene.Gpu3D, "Soft shadows", r => { });
            foreach (string row in new[] { "Ambient occlusion", "Fog", "Colour", "Adaptive quality", "Surface epsilon",
                                           "Fractal parameter" }) {
                Assert.IsNotNull(AppScene.ShellRow(AppScene.Gpu3D, row), "shell options row '" + row + "'");
            }
        }

        static object Field(Component c, string name) {
            return c.GetType().GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                                              System.Reflection.BindingFlags.Instance).GetValue(c);
        }

        static void SetField(Component c, string name, object value) {
            c.GetType().GetField(name).SetValue(c, value);
        }

        // B1: page 3 has two RaymarchControllers (the inactive "Mandelbulb Camera iOS" comes first). The shell rows
        // must drive the one that renders, which is also the one the H/O/F/C/V/[ ]/, . shortcuts change.
        [UnityTest]
        public IEnumerator ShellOptions_3DRows_DriveTheActiveRaymarchController() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            AppScene.SelectPage(AppScene.Gpu3D);
            object fog = null, shadows = null, epsilon = null;
            yield return AppScene.WaitShellRow(AppScene.Gpu3D, "Fog", r => fog = r);
            shadows = AppScene.ShellRow(AppScene.Gpu3D, "Soft shadows");
            epsilon = AppScene.ShellRow(AppScene.Gpu3D, "Surface epsilon");
            Assert.IsNotNull(shadows, "Soft shadows row");
            Assert.IsNotNull(epsilon, "Surface epsilon row");

            Type rcType = AppScene.AppType("RaymarchController");
            GameObject page = FindPath("Canvas/Page Area/Page 3 - 3D Fractals GPU");
            Assert.IsNotNull(page, "3D page");
            Component active = null, inactive = null;
            foreach (Component c in page.GetComponentsInChildren(rcType, true)) {
                if (((Behaviour)c).isActiveAndEnabled) active = c; else inactive = c;
            }
            Assert.IsNotNull(active, "active RaymarchController");
            Assert.IsNotNull(inactive, "inactive RaymarchController (iOS camera); without it this test proves little");
            Component shortcuts = active.GetComponent("Fractal3D");
            Assert.IsNotNull(shortcuts, "Fractal3D on the active camera");
            Assert.AreSame(active, Field(shortcuts, "raymarching"), "the shortcuts change the active controller");

            float inactiveFog = (float)Field(inactive, "fogDensity");
            bool inactiveShadows = (bool)Field(inactive, "softShadows");
            float inactiveEpsilon = (float)Field(inactive, "epsilonScale");

            // Rows -> active controller.
            AppScene.RowField<Action<int>>(fog, "set")(2);                          // Dense
            bool shadowsBefore = (bool)Field(active, "softShadows");
            AppScene.RowField<Action<bool>>(shadows, "set")(!shadowsBefore);
            AppScene.RowField<Action<float>>(epsilon, "set")(2f);
            yield return null;
            Assert.AreEqual(0.15f, (float)Field(active, "fogDensity"), 1e-6f, "Fog row -> active fogDensity");
            Assert.AreEqual(!shadowsBefore, (bool)Field(active, "softShadows"), "Soft shadows row -> active controller");
            Assert.AreEqual(2f, (float)Field(active, "epsilonScale"), 1e-4f, "Surface epsilon row -> active controller");
            Assert.AreEqual(inactiveFog, (float)Field(inactive, "fogDensity"), "inactive controller fog unchanged");
            Assert.AreEqual(inactiveShadows, (bool)Field(inactive, "softShadows"), "inactive controller shadows unchanged");
            Assert.AreEqual(inactiveEpsilon, (float)Field(inactive, "epsilonScale"), "inactive controller epsilon unchanged");

            // Shortcut path (what H and F write on Fractal3D.raymarching) -> rows.
            SetField(active, "softShadows", shadowsBefore);
            SetField(active, "fogDensity", 0.04f);
            yield return null;
            Assert.AreEqual(shadowsBefore, AppScene.RowField<Func<bool>>(shadows, "get")(), "Soft shadows row follows the H shortcut");
            Assert.AreEqual(1, AppScene.RowField<Func<int>>(fog, "get")(), "Fog row follows the F shortcut");
        }
    }
}
