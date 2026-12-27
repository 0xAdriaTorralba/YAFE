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
using YAFE.UI;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Custom colour palettes (local issue [22]) in the running app:
    ///  - the CPU kernel and the GPU shader colour the same view with the same palette;
    ///  - a saved palette is in the colormap choice of the CPU and GPU pages and colours both pages;
    ///  - the options row "Edit palettes..." opens the editor; the controls (add stop, colour sliders, name,
    ///    gradient bar, stop handle) change the palette; Save keeps it after a reload of the scene;
    ///  - a shared link carries the colour stops of a custom palette, which is temporary until the user saves it; a
    ///    link to an unknown palette does not change the colormap.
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
            AppScene.SkipWelcome();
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

        // The palette editor of the UI Toolkit shell (PaletteRuntime.ShellEditor) and the shell itself.
        static object Editor() { return StaticGet(AppType("YAFE.UI.PaletteRuntime"), "ShellEditor"); }

        static Component Shell() {
            var go = GameObject.Find("YAFE Toolkit Shell");
            return go != null ? go.GetComponent(AppType("YAFE.UI.Toolkit.ToolkitShell")) : null;
        }

        static bool EditorOpen() {
            var e = Editor();
            return e != null && (bool)Get(e, "IsOpen") && Get(e, "Session") != null;
        }

        static PaletteEditSession Session() { return (PaletteEditSession)Get(Editor(), "Session"); }

        static string EditorStatus() { return Session().Status; }

        // The "Edit palettes..." row of the shell options of the page.
        static IEnumerator ClickEditRow(int page) {
            object row = null;
            yield return AppScene.WaitShellRow(page, "palettes:edit", r => row = r);
            AppScene.RowField<Action>(row, "click")();
        }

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
            // The material with the fractal shader (the RawImage shows the picture that the view cache drew with it).
            Material m = (Material)Get(mandel, "FractalMaterial");
            Assert.AreEqual((float)ColorModeKind.SmoothTexture, m.GetFloat("_ColorMode"), "palette texture mode");
            var paletteTex = (Texture2D)m.GetTexture("_PaletteTex");
            Color32[] lut = g.BuildLut();
            Color32[] texels = paletteTex.GetPixels32();
            for (int k = 0; k < lut.Length; k++) {
                Assert.IsTrue(texels[k].r == lut[k].r && texels[k].g == lut[k].g && texels[k].b == lut[k].b, "texel " + k);
            }

            // The options row of the GPU page opens the shell editor with the palette of the page.
            yield return ClickEditRow(AppScene.Gpu2D);
            yield return WaitUntil(EditorOpen, 5f, () => "the editor did not open");
            Assert.AreEqual(g.name, Session().Working.name, "the editor opens the palette of the page");
            Assert.IsFalse(Session().Dirty);
            Assert.IsTrue((bool)Call(Shell(), "ClosePaletteEditor", true), "Back closes an editor without changes at once");
            yield return null;
            Assert.IsFalse((bool)Get(Editor(), "IsOpen"), "the editor is closed");
        }

        [UnityTest]
        public IEnumerator EditorRowCreatesAPaletteThatStaysAfterAReload() {
            // The user opens the tab (a tab that a link opens is not saved).
            yield return AppScene.Open(AppScene.Cpu2D);
            yield return WaitUntil(() => ActivePage() == "Cpu2D" && PageReady("Cpu2D") && ColormapOf("Cpu2D") != null, 30f, () => "page " + ActivePage());
            string before = ColormapOf("Cpu2D");
            Assert.IsNotNull(before);

            yield return ClickEditRow(AppScene.Cpu2D);
            yield return WaitUntil(EditorOpen, 5f, () => "the editor did not open");
            var session = Session();
            Assert.IsTrue(session.IsNew, "a built-in colormap on the page: the editor starts a new palette");
            int stops = session.Working.Count;

            // Add a stop, colour it, name the palette (what the shell controls call).
            session.AddStopInLargestGap();
            yield return null;
            Assert.AreEqual(stops + 1, session.Working.Count, "Add stop");
            Color32 expectedColour = Color.HSVToRGB(200f / 360f, 0.8f, 0.9f);
            session.SetSelectedColor(expectedColour);
            Color32 got = session.SelectedStop.Color;
            Assert.LessOrEqual(Math.Abs(got.r - expectedColour.r) + Math.Abs(got.g - expectedColour.g) + Math.Abs(got.b - expectedColour.b), 3,
                               "stop colour " + got + ", expected " + expectedColour);
            session.SetName("Test Night");
            yield return null;
            Assert.AreEqual("Test Night", session.Working.name);

            // Save: the palette is saved and the page uses it.
            Call(Shell(), "SavePalette");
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

            // Close: at once without unsaved changes.
            Assert.IsTrue((bool)Call(Shell(), "ClosePaletteEditor", true), "the editor closes");
            yield return null;
            Assert.IsFalse((bool)Get(Editor(), "IsOpen"), "the editor is closed");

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

        static string LinkTo(PaletteGradient g, string page = "cpu2d") {
            return "v=1&t=" + page + "&cm=" + Uri.EscapeDataString(g.name) + "&pal=" + Uri.EscapeDataString(PaletteCodec.ToLinkCode(g));
        }

        // A link that the open page gets (a changed address): waits until it is applied.
        static IEnumerator ChangeHash(string hash) {
            var controller = Find("YAFE.UI.ViewLinkController");
            int before = (int)Get(controller, "AppliedCount");
            Call(controller, "OnHashChanged", hash);
            yield return WaitUntil(() => (int)Get(controller, "AppliedCount") > before, 30f, () => "the link was not applied: " + hash);
        }

        static string ColormapPref(string page) { return PlayerPrefs.GetString("yafe." + page + ".colormap.name", ""); }

        // Audit YF-1: the palette of a link shows, but only the button "Save palette" puts it in the saved palettes.
        [UnityTest]
        public IEnumerator ThePaletteOfALinkIsTemporaryUntilTheUserSavesIt() {
            var g = TestPalette("Test Link");
            yield return OpenScene(LinkTo(g), "Cpu2D");
            var mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == g.name, 10f, () => "colormap " + FpColormap(mandel));
            Assert.AreEqual(0, PaletteStore.Instance.Count, "the link does not change the saved palettes");
            Assert.IsFalse(PlayerPrefs.HasKey(PaletteStore.PrefKey), "nothing is written");
            Assert.IsTrue(logs.Exists(l => l.Contains("comes from the link")), "log line about the palette of the link");

            // The view has the colours of the link, and the address keeps them (a reload, a new share).
            Color32[] expected = g.BuildLut();
            Assert.IsTrue(Colormaps.IsCustom(Colormaps.IndexOf(g.name)));
            CollectionAssert.AreEqual(expected, FractalCatalog.FindPalette("custom:" + g.name).Lut, "the colours of the link");
            StringAssert.Contains(PaletteCodec.ToLinkCode(g), ViewLinkBridge.GetHash());

            // The same link again: the same palette, not a second one.
            yield return ChangeHash(LinkTo(g) + "&it=150");
            Assert.AreEqual(g.name, FpColormap(mandel));
            CollectionAssert.AreEqual(new[] { g.name }, Colormaps.CustomNames());

            // The editor cannot make another palette with the name that the page shows.
            Assert.AreEqual(g.name + " 2", PaletteStore.Instance.UniqueName(g.name));

            // The user saves it.
            object save = null;
            yield return AppScene.WaitShellRow(1, "palettes:save", r => save = r);
            var visible = AppScene.RowField<Func<bool>>(save, "visible");
            Assert.IsTrue(visible(), "the button is there while the page shows the palette of the link");

            // The strip of colours has a swatch for every choice, also for this palette and the ones after it.
            Call(Shell(), "Command", "panel options Colour");
            var scroll = (UnityEngine.UIElements.VisualElement)Get(AppScene.ShellOptions(1), "Scroll");
            var strip = UnityEngine.UIElements.UQueryExtensions.Q(scroll, "Tk Row dropdown:Colormap Dropdown");
            Assert.IsNotNull(strip, "the strip of colours");
            // The shell fills the rows some frames after the panel opens.
            yield return WaitUntil(() => ((IList<int>)Get(strip, "DisplayOrder")).Count > 0, 5f, () => "the strip of colours is empty");
            CollectionAssert.AreEquivalent(System.Linq.Enumerable.Range(0, Colormaps.AllNames().Count), (IList<int>)Get(strip, "DisplayOrder"));
            Assert.AreEqual(UnityEngine.UIElements.DisplayStyle.Flex,
                            UnityEngine.UIElements.UQueryExtensions.Q(scroll, "Tk Row palettes:save").resolvedStyle.display, "the button shows");
            Assert.AreNotEqual(g.name, ColormapPref("cpu2d"), "the link does not change the setting");
            AppScene.RowField<Action>(save, "click")();
            Assert.AreEqual(1, PaletteStore.Instance.Count, "saved");
            Assert.AreEqual(g.name, ColormapPref("cpu2d"), "Save palette makes the palette the setting of the user");
            Assert.IsTrue(PaletteStore.Instance.Find(g.name).SameStopsAs(g));
            Assert.AreEqual(g.name, FpColormap(mandel), "the page keeps the colours");
            CollectionAssert.AreEqual(new[] { g.name }, Colormaps.CustomNames());
            Assert.IsFalse(visible(), "nothing to save any more");

            // The saved palette is there after a reload; a link with it uses it.
            yield return OpenScene(LinkTo(g), "Cpu2D");
            mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == g.name, 10f, () => "colormap " + FpColormap(mandel));
            Assert.AreEqual(1, PaletteStore.Instance.Count, "the same palette is not added two times");
        }

        // Audit YF-1: another web page can change the address of the open app many times.
        [UnityTest]
        public IEnumerator ManyLinksDoNotFillThePaletteList() {
            yield return OpenScene("v=1&t=cpu2d", "Cpu2D");
            var mandel = Find("MandelbrotCPU");
            var picture = AppType("YAFE.UI.Swatches").GetMethod("ColourMode");
            var pictures = new HashSet<object>();
            for (int k = 0; k < 6; k++) {
                // One name, other colours each time.
                var g = new PaletteGradient("Spam");
                g.Add(0.0, new Color32((byte)(40 * k), 30, 120, 255));
                g.Add(1.0, new Color32(250, (byte)(40 * k), 20, 255));
                yield return ChangeHash(LinkTo(g));
                string shown = FpColormap(mandel);
                StringAssert.StartsWith("Spam", shown);
                CollectionAssert.AreEqual(g.BuildLut(), FractalCatalog.FindPalette("custom:" + shown).Lut, "link " + k + " shows its colours");
                Assert.IsTrue(pictures.Add(picture.Invoke(null, new object[] { shown })), "link " + k + ": the picture of the colours is new too");
                Assert.LessOrEqual(Colormaps.CustomNames().Length, 3, "old palettes of links go away");
            }
            Assert.AreEqual(0, PaletteStore.Instance.Count, "the saved palettes of the user do not change");

            // A preview of the editor over the palette of a link: its end gives the colours of the link back, and saves nothing.
            string before = FpColormap(mandel);
            var runtime = AppType("YAFE.UI.PaletteRuntime");
            Assert.IsTrue((bool)runtime.GetMethod("PreviewOn").Invoke(null, new[] { Page("Cpu2D"), TestPalette("Working") }));
            runtime.GetMethod("PreviewOff").Invoke(null, new object[] { null });
            Assert.AreEqual(before, FpColormap(mandel));
            Assert.AreEqual("", ColormapPref("cpu2d"));

            // The palette of a link on the other page stays while its page uses it.
            var other = TestPalette("Other Page");
            yield return ChangeHash(LinkTo(other, "gpu2d"));
            Assert.AreEqual(other.name, ColormapOf("Gpu2D"));
            Assert.AreEqual(before, ColormapOf("Cpu2D"), "the CPU page keeps the colours of its link");
        }

        // The palette editor over the colours of a link: only a Save makes them the setting of the user.
        [UnityTest]
        public IEnumerator APreviewOverALinkSavesOnlyWhatTheUserSaves() {
            string mine = Colormaps.Names[0], first = Colormaps.Names[1], second = Colormaps.Names[2];
            PlayerPrefs.SetString("yafe.cpu2d.colormap.name", mine);
            var g = TestPalette("Mine Too");
            SavePalettes(g);
            var runtime = AppType("YAFE.UI.PaletteRuntime");
            Action<PaletteGradient> previewOn = p => Assert.IsTrue((bool)runtime.GetMethod("PreviewOn").Invoke(null, new[] { Page("Cpu2D"), p }));
            Action<string> previewOff = use => runtime.GetMethod("PreviewOff").Invoke(null, new object[] { use });

            // A second link comes while the preview is over the colours of the first one.
            yield return OpenScene("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(first), "Cpu2D");
            previewOn(TestPalette("Working"));
            yield return ChangeHash("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(second));
            previewOff(null);
            Assert.AreEqual(first, ColormapOf("Cpu2D"));
            Assert.AreEqual(mine, ColormapPref("cpu2d"), "the end of the preview saves nothing");

            // The user changes the saved palette of a link and saves it with the same name.
            yield return ChangeHash(LinkTo(g));
            Assert.AreEqual(mine, ColormapPref("cpu2d"));
            var swatches = AppType("YAFE.UI.Swatches");
            var picture = swatches.GetMethod("ColourMode");
            object oldPicture = picture.Invoke(null, new object[] { g.name });
            int version = (int)StaticGet(swatches, "Version");
            var changed = PaletteStore.Instance.Find(g.name);
            changed.Add(0.95, new Color32(1, 200, 250, 255));
            previewOn(changed);
            Assert.AreEqual(0, PaletteStore.Instance.Save(changed, 0, out string problem), problem);
            previewOff(g.name);
            Assert.AreEqual(g.name, ColormapOf("Cpu2D"));
            Assert.AreEqual(g.name, ColormapPref("cpu2d"), "the user saved these colours");
            Assert.AreNotSame(oldPicture, picture.Invoke(null, new object[] { g.name }), "the picture has the new colours");
            Assert.Greater((int)StaticGet(swatches, "Version"), version, "the strip of colours is built again");
        }

        // Local issue 53: a link selects a saved palette, so the page shows it but the setting of the user is another
        // colormap. Save in the editor, without a change, makes the palette the setting.
        [UnityTest]
        public IEnumerator SaveInTheEditorWithoutAChangeMakesThePaletteOfALinkTheSetting() {
            string mine = Colormaps.Names[0];
            PlayerPrefs.SetString("yafe.cpu2d.colormap.name", mine);
            var g = TestPalette("Link Saved");
            SavePalettes(g);
            yield return OpenScene(LinkTo(g), "Cpu2D");
            var mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == g.name, 10f, () => "colormap " + FpColormap(mandel));
            Assert.AreEqual(1, PaletteStore.Instance.Count, "the link uses the saved palette");
            Assert.AreEqual(mine, ColormapPref("cpu2d"), "the link does not change the setting");

            yield return ClickEditRow(AppScene.Cpu2D);
            yield return WaitUntil(EditorOpen, 5f, () => "the editor did not open");
            var session = Session();
            Assert.AreEqual(g.name, session.Working.name, "the editor has the palette of the page");
            Assert.IsFalse(session.HasUnsavedWork, "no change");

            Call(Shell(), "SavePalette");
            yield return null;
            StringAssert.Contains("The page uses it now", EditorStatus());
            Assert.AreEqual(g.name, ColormapOf("Cpu2D"), "the page keeps the palette");
            Assert.AreEqual(g.name, ColormapPref("cpu2d"), "Save makes the palette the setting of the user");
            Assert.AreEqual(1, PaletteStore.Instance.Count);

            // The browser build: the answer of the browser comes after the message (local issue 68).
            var host = Find("YAFE.UI.PaletteHost");
            Call(host, "OnStorageFlushed", "ok");
            StringAssert.Contains("The page uses it now", EditorStatus());
            Call(host, "OnStorageFlushed", "error: QuotaExceededError");
            Assert.AreEqual("The browser did not store the palette list.", EditorStatus());
        }

        // The same fault with a built-in colormap (review of the fix of local issue 53): a link selects it, and the user
        // picks it where the page shows it as the choice. The pick gives no change event.
        static IEnumerator OpenALinkWithAColormapThatIsNotTheSetting(string mine, string linked) {
            PlayerPrefs.SetString("yafe.cpu2d.colormap.name", mine);
            yield return OpenScene("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(linked), "Cpu2D");
            var mandel = Find("MandelbrotCPU");
            yield return WaitUntil(() => FpColormap(mandel) == linked, 10f, () => "colormap " + FpColormap(mandel));
            Assert.AreEqual(mine, ColormapPref("cpu2d"), "the link does not change the setting");
        }

        [UnityTest]
        public IEnumerator APickInTheStripOfTheColormapOfALinkMakesItTheSetting() {
            string mine = Colormaps.Names[0], linked = Colormaps.Names[2];
            yield return OpenALinkWithAColormapThatIsNotTheSetting(mine, linked);
            object strip = null;
            yield return AppScene.WaitShellRow(AppScene.Cpu2D, "dropdown:Colormap Dropdown", r => strip = r);
            int shown = AppScene.RowField<Func<int>>(strip, "get")();
            Assert.AreEqual(linked, AppScene.RowField<Func<IList<string>>>(strip, "options")()[shown], "the strip shows the colormap of the link");
            AppScene.RowField<Action<int>>(strip, "set")(shown);
            Assert.AreEqual(linked, ColormapOf("Cpu2D"), "the page keeps the colormap");
            Assert.AreEqual(linked, ColormapPref("cpu2d"), "the pick makes the colormap the setting of the user");
        }

        [UnityTest]
        public IEnumerator ATapOnTheLibraryRowOfTheColormapOfALinkMakesItTheSetting() {
            string mine = Colormaps.Names[0], linked = Colormaps.Names[2];
            yield return OpenALinkWithAColormapThatIsNotTheSetting(mine, linked);
            // A wide window: a narrow one has no list of palettes in the library.
            var screen = AppType("YAFE.UI.Toolkit.ToolkitShell").GetProperty("SimulatedScreenPt", AnyStatic);
            Assert.IsNotNull(screen, "ToolkitShell.SimulatedScreenPt");
            screen.SetValue(null, (Vector2?)new Vector2(1280f, 800f));
            try {
                yield return null;
                yield return null;
                Call(Shell(), "Command", "panel library Palettes");
                UnityEngine.UIElements.VisualElement row = null;
                yield return WaitUntil(() => (row = LibraryRowInUse()) != null, 5f, () => "the library has no row in use");
                var name = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(row, null, "tk-nm");
                Assert.IsNotNull(name, "the name of the row");
                bool pressed = (bool)AppType("YAFE.UI.Toolkit.Tk").GetMethod("Press", AnyStatic).Invoke(null, new object[] { row });
                Assert.IsTrue(pressed, "the row '" + name.text + "' takes a tap");
                Assert.AreEqual(linked, ColormapOf("Cpu2D"), "the page keeps the colormap");
                Assert.AreEqual(linked, ColormapPref("cpu2d"), "the tap makes the colormap the setting of the user");
            } finally {
                screen.SetValue(null, null);
            }
        }

        // Local issue 57, point 3. A bookmark or a place of the gallery is a choice of the user: when its colormap is
        // not the one on the page, the change event makes it the setting. With the colormap of a link on the page, a
        // bookmark or a place with that same colormap gives no change event.
        [UnityTest]
        public IEnumerator ABookmarkWithTheColormapOfALinkMakesItTheSetting() {
            string mine = Colormaps.Names[0], linked = Colormaps.Names[2];
            yield return OpenALinkWithAColormapThatIsNotTheSetting(mine, linked);
            var bookmarks = StaticGet(AppType("YAFE.UI.BookmarkController"), "Instance");
            Assert.IsNotNull(bookmarks, "BookmarkController");
            var store = (BookmarkStore)Get(bookmarks, "Store");
            // Only in the memory of this scene: the test does not save the list.
            var bookmark = store.Add("Local issue 57", "v=1&t=cpu2d&cm=" + Uri.EscapeDataString(linked), "", 0L);
            Assert.IsNotNull(bookmark, "the bookmark");
            Assert.AreEqual(linked, BookmarkStore.StateOf(bookmark).colormap, "the bookmark has the colormap of the link");
            int applied = AppliedLinks();
            Call(bookmarks, "OpenBookmark", bookmark.id);
            yield return WaitUntil(() => AppliedLinks() > applied, 30f, () => "the bookmark was not opened");
            Assert.AreEqual(linked, ColormapOf("Cpu2D"), "the page keeps the colormap");
            Assert.AreEqual(linked, ColormapPref("cpu2d"), "the bookmark makes its colormap the setting of the user");
        }

        [UnityTest]
        public IEnumerator APlaceOfTheGalleryWithTheColormapOfALinkMakesItTheSetting() {
            string mine = Colormaps.Names[0], linked = BookmarkGallery.CpuColormap;
            Assert.AreNotEqual(mine, linked);
            yield return OpenALinkWithAColormapThatIsNotTheSetting(mine, linked);
            GalleryPlace place = null;
            foreach (var p in BookmarkGallery.Places) {
                if (BookmarkGallery.PageFor(p, ViewLinkState.PageCpu2D) == ViewLinkState.PageCpu2D) { place = p; break; }
            }
            Assert.IsNotNull(place, "a place of the gallery for the CPU page");
            var bookmarks = StaticGet(AppType("YAFE.UI.BookmarkController"), "Instance");
            Assert.IsNotNull(bookmarks, "BookmarkController");
            int applied = AppliedLinks();
            Call(bookmarks, "OpenGalleryPlace", place.id);
            yield return WaitUntil(() => AppliedLinks() > applied, 30f, () => "the place was not opened");
            Assert.AreEqual(linked, ColormapOf("Cpu2D"), "the page keeps the colormap");
            Assert.AreEqual(linked, ColormapPref("cpu2d"), "the place makes its colormap the setting of the user");
        }

        static int AppliedLinks() {
            var go = GameObject.Find("YAFE View Link");
            var controller = go != null ? go.GetComponent("ViewLinkController") : null;
            return controller != null ? (int)Get(controller, "AppliedCount") : -1;
        }

        // The row of a built-in colormap in the library that the page uses.
        static UnityEngine.UIElements.VisualElement LibraryRowInUse() {
            var root = (UnityEngine.UIElements.VisualElement)Get(Shell(), "root");
            UnityEngine.UIElements.VisualElement found = null;
            UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.VisualElement>(root).ForEach(e => {
                if (e.name != null && e.name.StartsWith("Tk Builtin Palette ", StringComparison.Ordinal) && e.ClassListContains("tk-sel")) found = e;
            });
            return found;
        }

        [UnityTest]
        public IEnumerator ALinkToAnUnknownPaletteKeepsTheColormap() {
            // A link to a palette this device does not have, without its stops: the colormap stays.
            yield return OpenScene("v=1&t=cpu2d&cm=" + Uri.EscapeDataString("Unknown Palette"), "Cpu2D");
            var mandel = Find("MandelbrotCPU");
            for (int k = 0; k < 10; k++) yield return null;
            Assert.AreNotEqual("Unknown Palette", FpColormap(mandel));
            Assert.IsTrue(Colormaps.IndexOf(FpColormap(mandel)) >= 0, "the page has a known colormap");
            Assert.IsTrue(logs.Exists(l => l.Contains("is not on this device")), "log line about the missing palette");
            Assert.IsNull(PaletteStore.Instance.Find("Unknown Palette"));
        }
    }
}
