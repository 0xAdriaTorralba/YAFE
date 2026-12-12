using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.GPU;
using YAFE.GPU.TestShared;
using YAFE.UI;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Custom colour palettes (local issue [22]) in the running app:
    ///  - the CPU kernel and the GPU shader colour the same view with the same palette;
    ///  - a saved palette is in the colormap choice of the CPU and GPU pages and colours both pages;
    ///  - the options row "Edit palettes..." opens the editor; the controls (add stop, colour sliders, name,
    ///    gradient bar, stop handle) change the palette; Save keeps it after a reload of the scene;
    ///  - a shared link carries the colour stops of a custom palette; a link to an unknown palette does not
    ///    change the colormap.
    /// The page scripts and the editor live in Assembly-CSharp, which an asmdef cannot reference, so the test
    /// reaches them by name and reflection.
    /// </summary>
    public class PalettePlayModeTests {

        const string SceneName = "FractalsUIScene";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        string savedPalettes;
        readonly List<string> logs = new List<string>();

        [SetUp]
        public void SetUp() {
            // The palettes are not yafe.* view settings (YafePrefs.DeleteAll keeps them): keep the saved list of
            // this machine and give it back after the test.
            savedPalettes = PlayerPrefs.HasKey(PaletteStore.PrefKey) ? PlayerPrefs.GetString(PaletteStore.PrefKey) : null;
            PlayerPrefs.DeleteKey(PaletteStore.PrefKey);
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            logs.Clear();
            Application.logMessageReceived += OnLog;
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void TearDown() {
            Application.logMessageReceived -= OnLog;
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            if (savedPalettes != null) PlayerPrefs.SetString(PaletteStore.PrefKey, savedPalettes);
            else PlayerPrefs.DeleteKey(PaletteStore.PrefKey);
            PlayerPrefs.Save();
            PaletteStore.Instance.Reload();
            LogAssert.ignoreFailingMessages = false;
        }

        void OnLog(string condition, string stackTrace, LogType type) { logs.Add(condition); }

        // ------------------------------------------------------------------ helpers

        static string OutDir() {
            string dir = Environment.GetEnvironmentVariable("YAFE_VERIFY_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.temporaryCachePath, "yafe-verify");
            dir = Path.Combine(dir, "palettes-playmode");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void SavePng(Color32[] px, int w, int h, string file) {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(OutDir(), file), tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }

        // Warm colours without black (black is the inside of the set in both renderers).
        static PaletteGradient TestPalette(string name) {
            var g = new PaletteGradient(name);
            g.Add(0.0, new Color32(20, 30, 120, 255));
            g.Add(0.2, new Color32(250, 250, 250, 255));
            g.Add(0.45, new Color32(255, 170, 0, 255));
            g.Add(0.7, new Color32(160, 20, 40, 255));
            g.Add(0.85, new Color32(40, 200, 120, 255));
            return g;
        }

        static void SavePalettes(params PaletteGradient[] palettes) {
            PlayerPrefs.SetString(PaletteStore.PrefKey, PaletteCodec.ToJson(new List<PaletteGradient>(palettes), false));
            PlayerPrefs.Save();
        }

        static Type AppType(string name) {
            var t = Type.GetType(name + ", Assembly-CSharp");
            Assert.IsNotNull(t, name + " type not found");
            return t;
        }

        static object Page(string name) { return Enum.Parse(AppType("YAFE.UI.YafePage"), name); }

        static object StaticGet(Type type, string name) {
            var p = type.GetProperty(name, AnyStatic);
            if (p != null) return p.GetValue(null);
            var f = type.GetField(name, AnyStatic);
            Assert.IsNotNull(f, type.Name + "." + name + " not found");
            return f.GetValue(null);
        }

        // A field or property of the object, also a private one of a base class (FractalCPU.renderParams).
        static object Get(object target, string name) {
            for (var type = target.GetType(); type != null; type = type.BaseType) {
                var p = type.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(target);
                var f = type.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        static object Call(object target, string name, params object[] args) {
            foreach (var m in target.GetType().GetMethods(Any)) {
                if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(target, args);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        static Component Find(string typeName) {
            var found = UnityEngine.Object.FindObjectsByType(AppType(typeName), FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.IsNotEmpty(found, typeName + " not found in the scene");
            return (Component)found[0];
        }

        static object Layout() { return StaticGet(AppType("YAFE.UI.ResponsiveLayout"), "Instance"); }

        static string ActivePage() {
            var layout = Layout();
            return layout == null ? "" : Get(layout, "ActivePage").ToString();
        }

        static bool PageReady(string page) {
            var layout = Layout();
            return layout != null && (bool)Call(layout, "IsPageReady", Page(page));
        }

        static string ColormapOf(string page) {
            return (string)AppType("YAFE.UI.PaletteRuntime").GetMethod("ColormapOf").Invoke(null, new[] { Page(page) });
        }

        static bool UseOnPage(string page, string name) {
            return (bool)AppType("YAFE.UI.PaletteRuntime").GetMethod("UseOnPage").Invoke(null, new[] { Page(page), name });
        }

        static Component Editor() {
            var e = (Component)StaticGet(AppType("YAFE.UI.PaletteEditor"), "Instance");
            return e != null ? e : null;
        }

        static bool EditorOpen() {
            var e = Editor();
            return e != null && (bool)Get(e, "IsOpen");
        }

        static PaletteEditSession Session() { return (PaletteEditSession)Get(Editor(), "Session"); }

        static string EditorStatus() { return (string)Get(Editor(), "StatusText"); }

        static string FpColormap(Component fractal) { return (string)Get(Get(fractal, "fp"), "colorMap"); }

        static KernelParams RenderParams(Component cpuFractal) { return (KernelParams)Get(cpuFractal, "renderParams"); }

        static bool RenderFinished(Component cpuFractal) { return (bool)Get(Get(cpuFractal, "rp"), "finished"); }

        static IEnumerator WaitUntil(Func<bool> condition, float timeout, Func<string> what) {
            float start = Time.realtimeSinceStartup;
            while (!condition()) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail(what() + " (waited " + timeout + " s)");
                yield return null;
            }
        }

        static IEnumerator OpenScene(string hash, string page) {
            ViewLinkBridge.SetStartupHash(hash);
            SceneManager.LoadScene(SceneName);
            yield return null;
            yield return null;
            yield return WaitUntil(() => ActivePage() == page && PageReady(page), 30f,
                                   () => "page " + page + " not ready (active page: " + ActivePage() + ")");
            if (hash == null) yield break;
            // The link is applied some frames after the page is ready.
            yield return WaitUntil(() => {
                var go = GameObject.Find("YAFE View Link");
                var controller = go != null ? go.GetComponent("ViewLinkController") : null;
                return controller != null && (int)Get(controller, "AppliedCount") >= 1;
            }, 30f, () => "the link was not applied");
        }

        static Transform FindDeep(Transform root, string name) {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) {
                var t = FindDeep(root.GetChild(i), name);
                if (t != null) return t;
            }
            return null;
        }

        static GameObject EditorChild(string name) {
            var t = FindDeep(Editor().transform, name);
            Assert.IsNotNull(t, "editor control '" + name + "' not found");
            return t.gameObject;
        }

        // An active object of the scene with this name (the options rows are made at runtime).
        static GameObject FindActive(string name) {
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)) {
                if (t.name == name && t.gameObject.activeInHierarchy) return t.gameObject;
            }
            return null;
        }

        static Camera EventCamera(GameObject go) {
            var canvas = go.GetComponentInParent<Canvas>();
            canvas = canvas != null ? canvas.rootCanvas : null;
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }

        // Screen point at the normalised place (0..1, 0..1) of a UI rectangle.
        static Vector2 ScreenPoint(GameObject go, Vector2 normalised) {
            var rt = (RectTransform)go.transform;
            Rect r = rt.rect;
            Vector3 world = rt.TransformPoint(new Vector3(r.xMin + normalised.x * r.width, r.yMin + normalised.y * r.height, 0f));
            return RectTransformUtility.WorldToScreenPoint(EventCamera(go), world);
        }

        static PointerEventData Pointer(GameObject target, Vector2 screen) {
            var data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = screen };
            var canvas = target.GetComponentInParent<Canvas>();
            var raycaster = canvas != null ? canvas.rootCanvas.GetComponent<GraphicRaycaster>() : null;
            var hit = new RaycastResult { gameObject = target, module = raycaster, screenPosition = screen };
            data.pointerPressRaycast = hit;
            data.pointerCurrentRaycast = hit;
            return data;
        }

        // A click as the event system sends it (the Button checks that it is active and interactable).
        static void Click(GameObject go) {
            var button = go.GetComponentInChildren<Button>(true);
            Assert.IsNotNull(button, go.name + " has no button");
            Assert.IsTrue(button.IsActive() && button.IsInteractable(), go.name + " is not active and interactable");
            ExecuteEvents.Execute(button.gameObject, Pointer(button.gameObject, ScreenPoint(button.gameObject, new Vector2(0.5f, 0.5f))),
                                  ExecuteEvents.pointerClickHandler);
        }

        static int Escaped(Color32 c) { return c.r + c.g + c.b; }

        // ------------------------------------------------------------------ tests

        [UnityTest]
        public IEnumerator CpuKernelAndGpuShaderShowTheSameCustomPalette() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return null;
            var g = TestPalette("Test Ember");
            Color32[] lut = g.BuildLut();
            var names = new List<string> { g.name };
            var tables = new List<Color32[]> { lut };
            Colormaps.SetCustomPalettes(names, tables);
            FractalCatalog.SetCustomPalettes(names, tables);
            Material m = null;
            RenderTexture rt = null;
            try {
                // A view that is symmetric to the real axis, so the result does not depend on the row order of
                // the GPU read-back.
                const int w = 240, h = 180;
                var s = new Fractal2DSettings {
                    colorMode = g.name, zoom = 3.0, panX = 0.6, panY = 0.0, iterations = 200, threshold = 2,
                    aspect = (float)h / w
                };
                m = FractalShaderSetup.CreateMaterial(s);
                Assert.IsNotNull(m, "no material for the custom palette");
                Assert.AreEqual((float)ColorModeKind.SmoothTexture, m.GetFloat("_ColorMode"), "custom palette = palette texture mode");
                var paletteTex = m.GetTexture("_PaletteTex") as Texture2D;
                Assert.IsNotNull(paletteTex, "palette texture");
                Color32[] texels = paletteTex.GetPixels32();
                Assert.AreEqual(lut.Length, texels.Length);
                for (int k = 0; k < lut.Length; k++) {
                    Assert.IsTrue(texels[k].r == lut[k].r && texels[k].g == lut[k].g && texels[k].b == lut[k].b,
                                  "texel " + k + " is " + texels[k] + ", the table has " + lut[k]);
                }

                rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(null, rt, m);
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = rt;
                var read = new Texture2D(w, h, TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
                RenderTexture.active = previous;
                Color32[] gpu = read.GetPixels32();
                UnityEngine.Object.Destroy(read);

                // The CPU kernel at the pixel centres of the shader (uv - 0.5) * zoom * (1, aspect) - pan.
                int colormap = Colormaps.IndexOf(g.name);
                Assert.IsTrue(Colormaps.IsCustom(colormap), "the CPU colormap list has the palette");
                KernelParams p = KernelParams.FromView(w, h, 2.0, 2.0, 0.0, 0.0, s.iterations, 2.0, 2, 5000,
                                                       FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0.0, 0.0,
                                                       colormap, true);
                Assert.IsNotNull(p.Lut, "the kernel parameters carry the table");
                var cpu = new Color32[w * h];
                for (int j = 0; j < h; j++) {
                    double y = ((j + 0.5) / h - 0.5) * s.zoom * s.aspect - s.panY;
                    for (int i = 0; i < w; i++) {
                        double x = ((i + 0.5) / w - 0.5) * s.zoom - s.panX;
                        cpu[j * w + i] = FractalKernel.Shade(in p, FractalKernel.Evaluate(in p, x, y));
                    }
                }

                int both = 0, close = 0, onlyOne = 0, maxDiff = 0;
                long sum = 0;
                var side = new Color32[2 * w * h];
                for (int k = 0; k < cpu.Length; k++) {
                    side[(k / w) * 2 * w + (k % w)] = cpu[k];
                    side[(k / w) * 2 * w + w + (k % w)] = gpu[k];
                    bool c = Escaped(cpu[k]) > 0, gg = Escaped(gpu[k]) > 0;
                    if (c != gg) { onlyOne++; continue; }
                    if (!c) continue;
                    both++;
                    int d = Math.Max(Math.Abs(cpu[k].r - gpu[k].r), Math.Max(Math.Abs(cpu[k].g - gpu[k].g), Math.Abs(cpu[k].b - gpu[k].b)));
                    sum += d;
                    if (d > maxDiff) maxDiff = d;
                    if (d <= 8) close++;
                }
                SavePng(cpu, w, h, "cpu_custom_palette.png");
                SavePng(gpu, w, h, "gpu_custom_palette.png");
                SavePng(side, 2 * w, h, "cpu_left_gpu_right.png");
                string report = "escaped in both=" + both + " within 8 levels=" + close + " escaped in one only=" + onlyOne
                                + " mean diff=" + (both > 0 ? (double)sum / both : 0).ToString("F2") + " max diff=" + maxDiff;
                Debug.Log("[Palettes] cpu-vs-gpu " + report);
                Assert.Greater(both, w * h / 3, "too few coloured pixels: " + report);
                Assert.GreaterOrEqual(close, (int)(both * 0.98), "CPU and GPU colours differ: " + report);
                Assert.LessOrEqual(onlyOne, w * h / 50, "inside/outside differs: " + report);
            } finally {
                if (m != null) UnityEngine.Object.Destroy(m);
                if (rt != null) rt.Release();
                // The tables of the saved palettes again.
                PaletteStore.Instance.Reload();
            }
        }

        [UnityTest]
        public IEnumerator SavedPaletteColoursTheCpuPageAndGoesIntoTheSharedLink() {
            var g = TestPalette("Test Ember");
            SavePalettes(g);
            yield return OpenScene("v=1&t=cpu2d", "Cpu2D");

            yield return WaitUntil(() => UseOnPage("Cpu2D", g.name), 10f, () => "the CPU colormap list has no '" + g.name + "'");
            int colormap = Colormaps.IndexOf(g.name);
            Assert.IsTrue(Colormaps.IsCustom(colormap));
            var mandel = Find("MandelbrotCPU");
            var julia = Find("JuliaCPU");
            yield return WaitUntil(() => RenderParams(mandel).Colormap == colormap && RenderFinished(mandel), 60f,
                                   () => "Mandelbrot did not render with the palette (colormap " + RenderParams(mandel).Colormap + ")");
            Assert.AreEqual(g.name, FpColormap(mandel));
            Assert.AreEqual(g.name, FpColormap(julia), "both views of the page use the colormap");

            KernelParams p = RenderParams(mandel);
            Assert.IsNotNull(p.Lut, "the render parameters carry the table");
            var tex = (Texture2D)Get(Get(mandel, "rp"), "tex2D");
            Color32[] shown = tex.GetPixels32();
            Color32[] expected = FractalKernel.Render(in p);
            Assert.AreEqual(expected.Length, shown.Length);
            int diff = 0;
            for (int k = 0; k < shown.Length; k++) if (!shown[k].Equals(expected[k])) diff++;
            SavePng(shown, tex.width, tex.height, "cpu_page_custom_palette.png");
            Assert.AreEqual(0, diff, "the CPU page image differs from the kernel with the palette table");

            // A palette colour is in the image: the brightest pixel is close to the white stop.
            int brightest = 0;
            foreach (var c in shown) brightest = Math.Max(brightest, Escaped(c));
            Assert.Greater(brightest, 600, "no light palette colour in the image");

            // The shared link of the view carries the colour stops.
            yield return WaitUntil(() => ViewLinkBridge.GetHash().Contains("&pal="), 5f, () => "hash without pal: " + ViewLinkBridge.GetHash());
            string hash = ViewLinkBridge.GetHash();
            StringAssert.Contains("cm=" + Uri.EscapeDataString(g.name), hash);
            int start = hash.IndexOf("&pal=", StringComparison.Ordinal) + 5;
            int end = hash.IndexOf('&', start);
            string code = Uri.UnescapeDataString(end < 0 ? hash.Substring(start) : hash.Substring(start, end - start));
            var fromLink = PaletteCodec.FromLinkCode(g.name, code);
            Assert.IsNotNull(fromLink, "the pal code of the hash cannot be read: " + code);
            Assert.IsTrue(fromLink.SameStopsAs(g), "the link has other colour stops");
        }

        [UnityTest]
        public IEnumerator SavedPaletteColoursTheGpuPageAndItsOptionsRowOpensTheEditor() {
            GpuTestGuard.RequireGraphicsDevice();
            var g = TestPalette("Test Ember");
            SavePalettes(g);
            yield return OpenScene("v=1&t=gpu2d", "Gpu2D");

            yield return WaitUntil(() => UseOnPage("Gpu2D", g.name), 10f, () => "the GPU colormap list has no '" + g.name + "'");
            var mandel = Find("MandelbrotGPU");
            var settings = (Fractal2DSettings)Get(mandel, "Settings");
            yield return WaitUntil(() => settings.colorMode == g.name, 5f, () => "GPU colour mode is " + settings.colorMode);
            yield return null;
            Material m = mandel.GetComponent<RawImage>().material;
            Assert.AreEqual((float)ColorModeKind.SmoothTexture, m.GetFloat("_ColorMode"), "palette texture mode");
            var paletteTex = (Texture2D)m.GetTexture("_PaletteTex");
            Color32[] lut = g.BuildLut();
            Color32[] texels = paletteTex.GetPixels32();
            for (int k = 0; k < lut.Length; k++) {
                Assert.IsTrue(texels[k].r == lut[k].r && texels[k].g == lut[k].g && texels[k].b == lut[k].b, "texel " + k);
            }

            // The options row of the GPU page opens the editor with the palette of the page.
            Call(Layout(), "SetDockOpen", true);
            GameObject row = null;
            yield return WaitUntil(() => (row = FindActive("Button Edit palettes...")) != null, 10f, () => "no active 'Edit palettes...' row");
            Click(row);
            yield return WaitUntil(EditorOpen, 5f, () => "the editor did not open");
            Assert.AreEqual(g.name, Session().Working.name, "the editor opens the palette of the page");
            Assert.IsFalse(Session().Dirty);
            Assert.AreEqual("Gpu2D", Get(Editor(), "Page").ToString());
            Click(EditorChild("Palette Close Button"));
            yield return null;
            Assert.IsFalse(EditorOpen(), "Close closes an editor without changes at once");
        }

        [UnityTest]
        public IEnumerator EditorRowCreatesAPaletteThatStaysAfterAReload() {
            yield return OpenScene("v=1&t=cpu2d", "Cpu2D");
            string before = ColormapOf("Cpu2D");
            Assert.IsNotNull(before);

            Call(Layout(), "SetDockOpen", true);
            GameObject row = null;
            yield return WaitUntil(() => (row = FindActive("Button Edit palettes...")) != null, 10f, () => "no active 'Edit palettes...' row");
            Click(row);
            yield return WaitUntil(EditorOpen, 5f, () => "the editor did not open");
            Assert.AreEqual("Cpu2D", Get(Editor(), "Page").ToString());
            var session = Session();
            Assert.IsTrue(session.IsNew, "a built-in colormap on the page: the editor starts a new palette");
            int stops = session.Working.Count;

            // Add a stop, colour it with the sliders, name the palette.
            Click(EditorChild("Palette Add Stop Button"));
            yield return null;
            Assert.AreEqual(stops + 1, session.Working.Count, "Add stop");
            EditorChild("Palette Saturation Slider").GetComponent<Slider>().value = 80f;
            EditorChild("Palette Brightness Slider").GetComponent<Slider>().value = 90f;
            EditorChild("Palette Hue Slider").GetComponent<Slider>().value = 200f;
            yield return null;
            Color32 expectedColour = Color.HSVToRGB(200f / 360f, 0.8f, 0.9f);
            Color32 got = session.SelectedStop.Color;
            Assert.LessOrEqual(Math.Abs(got.r - expectedColour.r) + Math.Abs(got.g - expectedColour.g) + Math.Abs(got.b - expectedColour.b), 3,
                               "slider colour " + got + ", expected " + expectedColour);
            var nameField = EditorChild("Palette Name Field").GetComponent<TMP_InputField>();
            nameField.text = "Test Night";
            nameField.onEndEdit.Invoke(nameField.text);
            yield return null;
            Assert.AreEqual("Test Night", session.Working.name);

            // A click on the gradient bar adds a stop there; a drag of its handle moves it.
            var bar = EditorChild("Palette Gradient Bar");
            int count = session.Working.Count;
            float free = LargestGapMiddle(session.Working);
            ExecuteEvents.Execute(bar, Pointer(bar, ScreenPoint(bar, new Vector2(free, 0.5f))), ExecuteEvents.pointerClickHandler);
            yield return null;
            Assert.AreEqual(count + 1, session.Working.Count, "a click on the bar adds a stop");
            float added = session.SelectedStop.position / (float)PaletteGradient.Scale;
            Assert.AreEqual(free, added, 0.02f, "the new stop is where the bar was clicked");
            int selected = session.Selected;
            var handle = EditorChild("Palette Stop " + selected);
            Vector2 from = ScreenPoint(bar, new Vector2(added, 0.5f));
            float target = added > 0.5f ? added - 0.08f : added + 0.08f;
            Vector2 to = ScreenPoint(bar, new Vector2(target, 0.5f));
            var drag = Pointer(handle, from);
            ExecuteEvents.Execute(handle, drag, ExecuteEvents.pointerDownHandler);
            drag.position = Vector2.Lerp(from, to, 0.5f);
            ExecuteEvents.Execute(handle, drag, ExecuteEvents.beginDragHandler);
            drag.position = to;
            ExecuteEvents.Execute(handle, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(handle, drag, ExecuteEvents.endDragHandler);
            yield return null;
            Assert.AreEqual(target, session.SelectedStop.position / (float)PaletteGradient.Scale, 0.02f, "the handle drag moves the stop");

            // Save: the palette is saved and the page uses it.
            Click(EditorChild("Palette Save Button"));
            yield return null;
            StringAssert.Contains("Saved", EditorStatus());
            Assert.AreEqual(1, PaletteStore.Instance.Count);
            PaletteGradient saved = PaletteStore.Instance.Find("Test Night");
            Assert.IsNotNull(saved, "the store has the palette");
            Assert.IsTrue(saved.SameStopsAs(session.Working));
            Assert.AreEqual("Test Night", ColormapOf("Cpu2D"), "Save selects the palette on the page");
            var mandel = Find("MandelbrotCPU");
            int colormap = Colormaps.IndexOf("Test Night");
            yield return WaitUntil(() => RenderParams(mandel).Colormap == colormap && RenderFinished(mandel), 60f,
                                   () => "Mandelbrot did not render with the new palette");
            Assert.AreEqual("Test Night", FpColormap(mandel));
            var preview = (Color32[])Call(Editor(), "PreviewPixels");
            Assert.IsNotNull(preview, "editor preview");

            // Close: one click without unsaved changes.
            Click(EditorChild("Palette Close Button"));
            yield return null;
            Assert.IsFalse(EditorOpen(), "the editor closes");

            // Reload without a link: the saved tab, the palette list and the colormap of the page come back.
            ViewLinkBridge.SetStartupHash(null);
            SceneManager.LoadScene(SceneName);
            yield return null;
            yield return null;
            yield return WaitUntil(() => ActivePage() == "Cpu2D" && PageReady("Cpu2D") && ColormapOf("Cpu2D") == "Test Night", 30f,
                                   () => "after the reload: page " + ActivePage() + " colormap " + ColormapOf("Cpu2D"));
            Assert.IsTrue(PaletteStore.Instance.Find("Test Night").SameStopsAs(saved), "the palette after the reload");
            mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == "Test Night", 10f, () => "page colormap " + FpColormap(mandel));
        }

        // Middle of the largest free space between stops (cyclic), as a phase 0..1, kept away from the ends.
        static float LargestGapMiddle(PaletteGradient g) {
            var positions = new List<int>();
            foreach (var s in g.Stops) positions.Add(s.position);
            positions.Sort();
            float best = 0.5f, bestGap = -1f;
            for (int i = 0; i < positions.Count; i++) {
                float a = positions[i] / (float)PaletteGradient.Scale;
                float b = i + 1 < positions.Count ? positions[i + 1] / (float)PaletteGradient.Scale : 1f;
                if (b - a > bestGap) { bestGap = b - a; best = (a + b) * 0.5f; }
            }
            return Mathf.Clamp(best, 0.1f, 0.9f);
        }

        [UnityTest]
        public IEnumerator LinkWithPaletteStopsAddsThePaletteAndUnknownPaletteKeepsTheColormap() {
            var g = TestPalette("Test Link");
            string code = PaletteCodec.ToLinkCode(g);
            yield return OpenScene("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(g.name) + "&pal=" + Uri.EscapeDataString(code), "Cpu2D");
            var mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == g.name, 10f, () => "colormap " + FpColormap(mandel));
            var added = PaletteStore.Instance.Find(g.name);
            Assert.IsNotNull(added, "the link adds its palette");
            Assert.IsTrue(added.SameStopsAs(g));
            Assert.IsTrue(logs.Exists(l => l.Contains("of the link was added")), "log line about the added palette");

            // The same link again: no second copy.
            yield return OpenScene("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(g.name) + "&pal=" + Uri.EscapeDataString(code), "Cpu2D");
            mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == g.name, 10f, () => "colormap " + FpColormap(mandel));
            Assert.AreEqual(1, PaletteStore.Instance.Count, "the same palette is not added two times");

            // A link to a palette this device does not have, without its stops: the colormap stays.
            logs.Clear();
            yield return OpenScene("v=1&t=cpu2d&cm=" + Uri.EscapeDataString("Unknown Palette"), "Cpu2D");
            mandel = Find("MandelbrotCPU");
            for (int k = 0; k < 10; k++) yield return null;
            Assert.AreNotEqual("Unknown Palette", FpColormap(mandel));
            Assert.IsTrue(Colormaps.IndexOf(FpColormap(mandel)) >= 0, "the page has a known colormap");
            Assert.IsTrue(logs.Exists(l => l.Contains("is not on this device")), "log line about the missing palette");
            Assert.IsNull(PaletteStore.Instance.Find("Unknown Palette"));
        }
    }
}
