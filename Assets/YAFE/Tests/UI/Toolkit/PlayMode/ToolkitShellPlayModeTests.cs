using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // The UI Toolkit shell ([43] phase 2b, milestone 1) in the running scene: the shell is the only interface (task E),
    // the layout per size class and the sheet detents. The shell lives in Assembly-CSharp, so it is reached by reflection.
    public partial class ToolkitShellPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const string ShellObject = "YAFE Toolkit Shell";
        const string WelcomeKey = "yafe.welcome.seen";
        const string OldSwitchKey = "yafe.ui.toolkit";   // the saved switch before task E: accepted and ignored
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        string bookmarkDir, savedPalettes;

        [SetUp]
        public void SetUp() {
            // Bookmarks go to a temporary directory; the saved palettes of this machine come back after the test.
            bookmarkDir = System.IO.Path.Combine(Application.temporaryCachePath, "yafe-tk-tests-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(bookmarkDir);
            SetStatic(AppType("YAFE.UI.BookmarkController"), "DirectoryOverride", bookmarkDir);
            SetStatic(AppType("YAFE.UI.BookmarkController"), "TextPrompt", null);
            savedPalettes = PlayerPrefs.HasKey(PaletteStore.PrefKey) ? PlayerPrefs.GetString(PaletteStore.PrefKey) : null;
            PlayerPrefs.DeleteKey(PaletteStore.PrefKey);
            YafePrefs.DeleteAll();
            ShellTextSize.SimulatedSystem = 1f;
            ShellTextSize.Choice = null;
            PlayerPrefs.SetInt(WelcomeKey, 1);   // the welcome has its own tests
            ViewLinkBridge.SetStartupHash(null);
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void TearDown() {
            var go = GameObject.Find(ShellObject);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
            PlayerPrefs.DeleteKey(OldSwitchKey);
            SetStatic(ShellType(), "SimulatedScreenPt", null);
            SetStatic(ShellType(), "SimulatedInsets", null);
            SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", null);
            ShellTextSize.SimulatedSystem = null;
            ShellTextSize.Choice = null;
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            SetStatic(AppType("YAFE.UI.BookmarkController"), "DirectoryOverride", null);
            SetStatic(AppType("YAFE.UI.BookmarkController"), "TextPrompt", null);
            try { System.IO.Directory.Delete(bookmarkDir, true); } catch (Exception) { }
            if (savedPalettes != null) PlayerPrefs.SetString(PaletteStore.PrefKey, savedPalettes);
            else PlayerPrefs.DeleteKey(PaletteStore.PrefKey);
            PlayerPrefs.Save();
            PaletteStore.Instance.Reload();
        }

        // ---- helpers ----

        static Type AppType(string name) {
            var t = Type.GetType(name + ", Assembly-CSharp");
            Assert.IsNotNull(t, name + " type not found");
            return t;
        }

        static Type ShellType() { return AppType("YAFE.UI.Toolkit.ToolkitShell"); }

        static object Get(object target, string name) {
            var type = target.GetType();
            var p = type.GetProperty(name, Any);
            if (p != null) return p.GetValue(target);
            var f = type.GetField(name, Any);
            Assert.IsNotNull(f, type.Name + "." + name + " not found");
            return f.GetValue(target);
        }

        static void SetStatic(Type type, string name, object value) {
            var p = type.GetProperty(name, AnyStatic);
            Assert.IsNotNull(p, type.Name + "." + name + " not found");
            p.SetValue(null, value);
        }

        static object GetStatic(Type type, string name) {
            var p = type.GetProperty(name, AnyStatic);
            Assert.IsNotNull(p, type.Name + "." + name + " not found");
            return p.GetValue(null);
        }

        static void Command(Component shell, string text) {
            shell.GetType().GetMethod("Command").Invoke(shell, new object[] { text });
        }

        static VisualElement Shown(Component shell, string name) {
            return (VisualElement)shell.GetType().GetMethod("FindShown").Invoke(shell, new object[] { name });
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        static IEnumerator Seconds(float s) {
            float end = Time.realtimeSinceStartup + s;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        static Component FindLayout() {
            var all = UnityEngine.Object.FindObjectsByType(AppType("YAFE.UI.ResponsiveLayout"), FindObjectsInactive.Include, FindObjectsSortMode.None);
            return all.Length > 0 ? (Component)all[0] : null;
        }

        // Loads the scene and waits until the shell has opened the 2D GPU page and built its options.
        static IEnumerator OpenShell(Action<Component> done, string page = "Gpu2D") {
            SceneManager.LoadScene(SceneName);
            yield return null;
            Component shell = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 40f) {
                var go = GameObject.Find(ShellObject);
                shell = go != null ? go.GetComponent(ShellType()) : null;
                if (shell != null && Get(shell, "Page").ToString() == page && (bool)Get(shell, "OptionsBuilt")
                    && OptionsPage(shell) == page) break;
                yield return null;
            }
            Assert.IsNotNull(shell, "the shell was not created");
            Assert.AreEqual(page, Get(shell, "Page").ToString(), "the shell did not open the " + page + " page");
            Assert.IsTrue((bool)Get(shell, "OptionsBuilt"), "the options were not built within 40 s");
            yield return Frames(3);
            done(shell);
        }

        static string OptionsPage(Component shell) {
            var options = Get(shell, "options");
            return options != null ? Get(options, "Page").ToString() : "";
        }

        static IEnumerator Resize(Component shell, float w, float h, bool touch) {
            SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", (bool?)touch);
            SetStatic(ShellType(), "SimulatedScreenPt", (Vector2?)new Vector2(w, h));
            yield return Frames(4);
            yield return Seconds(0.4f);   // the sheet and fade transitions
        }

        static Rect Bounds(Component shell, string name) {
            var e = Shown(shell, name);
            Assert.IsNotNull(e, name + " is not shown");
            return e.worldBound;
        }

        static void AssertHidden(Component shell, string name) {
            Assert.IsNull(Shown(shell, name), name + " should be hidden");
        }

        // ---- the only interface ----

        // The saved switch of the old builds ("yafe.ui.toolkit" = 0, the way back to uGUI) no longer switches: the shell
        // runs and the uGUI tab bar, dock and welcome page are gone from the scene.
        [UnityTest]
        public IEnumerator OldSwitchKeyIsIgnored() {
            PlayerPrefs.SetInt(OldSwitchKey, 0);
            Component shell = null;
            yield return OpenShell(s => shell = s);
            Assert.AreSame(shell, GetStatic(AppType("YAFE.UI.ResponsiveLayout"), "Host"), "the shell places the views");
            foreach (var name in new[] { "Tab Area", "Page 0 - Welcome Page", "YAFE Control Dock", "LogsController" })
                Assert.IsNull(GameObject.Find(name), name + " is removed from the scene");
            Assert.IsNotNull(UnityEngine.Object.FindAnyObjectByType(AppType("YAFE.UI.PageSwitcher")), "the page switcher shows the pages");
        }

        [UnityTest]
        public IEnumerator SwitchOnBuildsTheShell() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            Assert.AreSame(shell, GetStatic(AppType("YAFE.UI.ResponsiveLayout"), "Host"), "the shell places the views");
            Assert.Greater((int)Get(shell, "OptionRows"), 10, "the inspector rows come from the option descriptors");
            Assert.IsNotNull(UnityEngine.Object.FindAnyObjectByType<UIDocument>(), "the UI Toolkit document exists");
            Assert.AreEqual("None", Get(shell, "Panel").ToString(), "no welcome once it was seen");
        }

        // ---- layout per size class ----

        [UnityTest]
        public IEnumerator CompactPortraitHasBarsAndPip() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Assert.AreEqual("Compact", Get(shell, "Class").ToString());
            Assert.AreEqual("Mandelbrot", Get(shell, "Mode").ToString(), "one view on compact screens");
            var nav = Bounds(shell, "Tk Nav Bar");
            Assert.AreEqual(0f, nav.yMin, 1f, "the nav bar is at the top");
            var bar = Bounds(shell, "Tk Toolbar");
            Assert.AreEqual(852f, bar.yMax, 1f, "the toolbar is at the bottom");
            foreach (var tab in new[] { "Options", "Colour", "Saved", "Share", "Export" }) {
                var r = Bounds(shell, "Tk Tab " + tab);
                Assert.GreaterOrEqual(r.height, 44f, tab + " tab under 44 pt");
            }
            Bounds(shell, "Tk PiP");
            Bounds(shell, "Tk Readout");
            AssertHidden(shell, "Tk Island Left");
            AssertHidden(shell, "Tk Inspector");
        }

        [UnityTest]
        public IEnumerator CompactLandscapeUsesASidePanel() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 852f, 393f, true);
            Assert.AreEqual("CompactHeight", Get(shell, "Class").ToString());
            Command(shell, "panel options View");
            yield return Seconds(0.5f);
            var sheet = Bounds(shell, "Tk Sheet");
            Assert.AreEqual(ShellLayout.SidePanelWidth, sheet.width, 1f, "the landscape panel is a side panel");
            Assert.Greater(sheet.height, 300f, "the side panel is full height");
        }

        [UnityTest]
        public IEnumerator RegularHasIslandsAndAClosedInspector() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Assert.AreEqual("Regular", Get(shell, "Class").ToString());
            Assert.AreEqual("Both", Get(shell, "Mode").ToString(), "both views on regular screens");
            Assert.AreEqual("None", Get(shell, "Panel").ToString(), "the inspector starts closed (decision 3)");
            Bounds(shell, "Tk Island Left");
            Bounds(shell, "Tk Island Right");
            Bounds(shell, "Tk Bottom Hud");
            AssertHidden(shell, "Tk Toolbar");
            AssertHidden(shell, "Tk Nav Bar");
            AssertHidden(shell, "Tk Inspector");

            Command(shell, "panel options Colour");
            yield return Seconds(0.4f);
            var inspector = Bounds(shell, "Tk Inspector");
            Assert.AreEqual(ShellLayout.InspectorWidth(true), inspector.width, 1f, "pointer inspector width");
            Assert.Greater(inspector.xMin, 1280f * 0.5f, "the inspector is on the right");
            Command(shell, "sidebar 1");
            yield return Seconds(0.4f);
            var sidebar = Bounds(shell, "Tk Sidebar");
            Assert.AreEqual(0f, sidebar.xMin, 16f, "the sidebar is on the left");
        }

        // iPadOS windowed apps: the window controls sit in the top-left safe-area inset; the islands keep clear of it.
        [UnityTest]
        public IEnumerator RegularKeepsClearOfSideInsets() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            SetStatic(ShellType(), "SimulatedInsets", (Vector4?)new Vector4(24f, 20f, 60f, 30f));
            yield return Resize(shell, 1194f, 834f, true);
            var left = Bounds(shell, "Tk Island Left");
            Assert.GreaterOrEqual(left.xMin, 60f, "the left island clears the left inset");
            Assert.GreaterOrEqual(left.yMin, 24f, "the left island clears the top inset");
            var right = Bounds(shell, "Tk Island Right");
            Assert.LessOrEqual(right.xMax, 1194f - 30f, "the right island clears the right inset");
            var hud = Bounds(shell, "Tk Bottom Hud");
            Assert.GreaterOrEqual(hud.xMin, 60f, "the bottom HUD clears the left inset");
            Assert.LessOrEqual(hud.yMax, 834f - 20f, "the bottom HUD clears the bottom inset");
        }

        [UnityTest]
        public IEnumerator ImmersiveHidesTheChrome() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "immersive 1");
            yield return Seconds(0.5f);
            AssertHidden(shell, "Tk Toolbar");
            AssertHidden(shell, "Tk Nav Bar");
            Command(shell, "immersive 0");
            yield return Seconds(0.5f);
            Bounds(shell, "Tk Toolbar");
        }

        // ---- sheet detents ----

        [UnityTest]
        public IEnumerator SheetDetents() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Assert.AreEqual(0f, (float)Get(shell, "SheetHeight"), "the sheet starts closed");

            Command(shell, "panel options View");
            yield return Seconds(0.6f);
            Assert.AreEqual(ShellLayout.MediumHeight(852f), (float)Get(shell, "SheetHeight"), 2f, "medium detent");
            Assert.AreEqual(852f, Bounds(shell, "Tk Sheet").yMax, 1f, "the sheet sits on the bottom edge");
            Bounds(shell, "Tk Sheet Grabber");
            Bounds(shell, "Tk Options Scroll");

            Command(shell, "detent large");
            yield return Seconds(0.6f);
            Assert.AreEqual(ShellLayout.LargeHeight(852f, 0f), (float)Get(shell, "SheetHeight"), 2f, "large detent");

            Command(shell, "detent medium");
            yield return Seconds(0.6f);
            Assert.AreEqual(ShellLayout.MediumHeight(852f), (float)Get(shell, "SheetHeight"), 2f, "back to medium");

            Command(shell, "detent closed");
            yield return Seconds(0.6f);
            Assert.AreEqual("None", Get(shell, "Panel").ToString());
            AssertHidden(shell, "Tk Sheet");
        }

        // ---- M2: full-bleed views ----

        static RectTransform View(Component shell, string page, string name) {
            var layout = FindLayout();
            var pageEnum = Enum.Parse(AppType("YAFE.UI.YafePage"), page);
            var root = (RectTransform)layout.GetType().GetMethod("GetPage").Invoke(layout, new[] { pageEnum });
            Assert.IsNotNull(root, page + " page not found");
            var view = root.Find(name) as RectTransform;
            Assert.IsNotNull(view, name + " not found on " + page);
            return view;
        }

        static Rect Crop(Component view) {
            return (Rect)AppType("YAFE.UI.ViewCrop").GetMethod("Get").Invoke(null, new object[] { view });
        }

        // A view placed by the shell covers its cell edge to edge and shows the cover crop of its square.
        static void AssertFillsCell(RectTransform view, Rect cell, string what) {
            Assert.Greater(cell.width, 1f, what + ": no cell");
            Vector2 size = Vector2.Scale(view.sizeDelta, view.localScale);
            Assert.AreEqual(cell.width, size.x, 1f, what + ": width of the view vs its cell");
            Assert.AreEqual(cell.height, size.y, 1f, what + ": height of the view vs its cell");
            Assert.AreEqual(cell.center.x, view.anchoredPosition.x, 1f, what + ": centre x");
            Assert.AreEqual(cell.center.y, view.anchoredPosition.y, 1f, what + ": centre y");
            Rect expected = ShellLayout.CoverCrop(cell, out _);
            Rect crop = Crop(view);
            Assert.AreEqual(expected.xMin, crop.xMin, 1e-3f, what + ": crop x");
            Assert.AreEqual(expected.yMin, crop.yMin, 1e-3f, what + ": crop y");
            Assert.AreEqual(expected.width, crop.width, 1e-3f, what + ": crop width");
            Assert.AreEqual(expected.height, crop.height, 1e-3f, what + ": crop height");
        }

        [UnityTest]
        public IEnumerator BothModeViewsFillTheirCells() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Assert.AreEqual("Both", Get(shell, "Mode").ToString());
            Rect m = (Rect)Get(shell, "viewM"), j = (Rect)Get(shell, "viewJ");
            var vm = View(shell, "Gpu2D", "Fractal Mandelbrot");
            var vj = View(shell, "Gpu2D", "Fractal Julia");
            AssertFillsCell(vm, m, "Mandelbrot");
            AssertFillsCell(vj, j, "Julia");
            // Halves that are not square show a band of their square (one side of the crop is whole).
            if (Mathf.Abs(m.width - m.height) > 2f) {
                Assert.Less(Mathf.Min(Crop(vm).width, Crop(vm).height), 0.99f, "the Mandelbrot view is cropped");
                Assert.AreEqual(1f, Mathf.Max(Crop(vm).width, Crop(vm).height), 1e-3f, "one side of the view is whole");
            }
            // Together the two cells span the screen (no letterbox bands).
            var rc = AppType("YAFE.UI.ResponsiveCanvas").GetProperty("Instance", AnyStatic).GetValue(null);
            Vector2 canvas = (Vector2)Get(rc, "CanvasSize");
            Assert.AreEqual(canvas.x, j.xMax - m.xMin, 2f, "the cells span the width");
            Assert.AreEqual(canvas.y, m.height, 2f, "the cells span the height");
        }

        [UnityTest]
        public IEnumerator CompactSingleViewFillsTheStage() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            var vm = View(shell, "Gpu2D", "Fractal Mandelbrot");
            AssertFillsCell(vm, (Rect)Get(shell, "viewM"), "Mandelbrot");
            // The test screen maps onto the editor's canvas, so the cell has the canvas aspect: any non-square cell crops.
            Rect m = (Rect)Get(shell, "viewM");
            if (Mathf.Abs(m.width - m.height) > 2f)
                Assert.Less(Mathf.Min(Crop(vm).width, Crop(vm).height), 0.99f, "a non-square stage shows a band of the square");
        }

        // ---- M2: hinted inspector rows ----

        static object Descriptor(Component shell, string id) {
            var options = Get(shell, "options");
            var d = options.GetType().GetMethod("Find").Invoke(options, new object[] { id });
            Assert.IsNotNull(d, id + " descriptor not found");
            return d;
        }

        static float SliderValue(object descriptor) {
            var get = (Delegate)descriptor.GetType().GetField("get").GetValue(descriptor);
            return Convert.ToSingle(get.DynamicInvoke());
        }

        [UnityTest]
        public IEnumerator HintedRowsOfThe2DViewTab() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel options View");
            yield return Seconds(0.6f);
            Bounds(shell, "Tk Subhead Fractal");
            var stepper = Shown(shell, "Tk Row slider:Degree Slider");
            Assert.IsNotNull(stepper, "Degree is a stepper row");
            Bounds(shell, "Tk Row slider:Degree Slider Plus");
            var degree = Descriptor(shell, "slider:Degree Slider");
            float before = SliderValue(degree);
            var onStep = (Action<int>)stepper.GetType().GetField("OnStep").GetValue(stepper);
            onStep(1);
            yield return Frames(3);
            Assert.AreEqual(before + 1f, SliderValue(degree), 1e-3f, "plus adds one to the degree");
            onStep(-1);
            yield return Frames(3);
            Assert.AreEqual(before, SliderValue(degree), 1e-3f, "minus takes one off");

            // Editable value field: a typed value goes to the option.
            var field = Shown(shell, "Tk Row slider:Max Iterations Slider Field") as TextField;
            Assert.IsNotNull(field, "the iterations value is an editable field");
            var iterations = Descriptor(shell, "slider:Max Iterations Slider");
            field.value = "321";
            yield return Frames(3);
            Assert.AreEqual(321f, SliderValue(iterations), 1f, "the typed value is applied");
            field.value = "abc";
            yield return Frames(3);
            Assert.AreEqual(321f, SliderValue(iterations), 1f, "text that is not a number changes nothing");

            Command(shell, "panel options Colour");
            yield return Seconds(0.3f);
            // Colour cycling is for gradient colour modes: pick one.
            var modes = Descriptor(shell, "dropdown:Colormap Dropdown");
            var names = (System.Collections.IList)((Delegate)modes.GetType().GetField("options").GetValue(modes)).DynamicInvoke();
            int gradient = -1;
            for (int i = 0; i < names.Count && gradient < 0; i++) if (names[i].ToString().Contains("(gradient)")) gradient = i;
            Assert.GreaterOrEqual(gradient, 0, "no gradient colour mode");
            ((Delegate)modes.GetType().GetField("set").GetValue(modes)).DynamicInvoke(gradient);
            yield return Seconds(0.6f);
            var strip = Shown(shell, "Tk Row dropdown:Colormap Dropdown");
            Assert.IsNotNull(strip, "the colour modes are a swatch strip");
            Assert.Greater(strip.Query(className: "tk-swatch").ToList().Count, 3, "the strip has swatches");
            Bounds(shell, "Tk Row gpu:2D:insideMode");
            Bounds(shell, "Tk Row gpu:2D:cycleSpeed Play");
            Bounds(shell, "Tk Row palettes:edit");
        }

        // The iterations of the GPU page go from 10 to 10000 on a logarithmic track (docs/deep-zoom/DESIGN.md,
        // section 13): each factor of 10 has one third of the track.
        [UnityTest]
        public IEnumerator IterationsOfTheGpuPage_GoTo10000OnALogarithmicTrack() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel options View");
            yield return Seconds(0.6f);
            var iterations = Descriptor(shell, "slider:Max Iterations Slider");
            var slider = Shown(shell, "Tk Row slider:Max Iterations Slider");
            Assert.IsNotNull(slider, "the iterations row");
            var field = Shown(shell, "Tk Row slider:Max Iterations Slider Field") as TextField;
            Assert.IsNotNull(field, "the value field");
            var track = Shown(shell, "Tk Row slider:Max Iterations Slider Track");
            Assert.IsNotNull(track, "the track");
            var knob = track.Q("Knob");
            Assert.IsNotNull(knob, "the knob");
            Func<float> knobPercent = () => knob.style.left.value.value;

            Assert.AreEqual(100f, SliderValue(iterations), "the start value");
            Assert.AreEqual(100f / 3f, knobPercent(), 0.05f, "100 is at one third of the track");

            field.value = "5000";
            yield return Frames(3);
            Assert.AreEqual(5000f, SliderValue(iterations), "a typed value above 1000 is applied");
            Assert.AreEqual(100f * Mathf.Log10(500f) / 3f, knobPercent(), 0.05f, "5000 on the track");
            field.value = "20000";
            yield return Frames(3);
            Assert.AreEqual(10000f, SliderValue(iterations), "the largest value");
            Assert.AreEqual(100f, knobPercent(), 0.05f);

            // A press in the middle of the track: 10 x 1000^0.5 = 316 (the linear scale gives 5005).
            float width = track.resolvedStyle.width;
            Assert.Greater(width, 100f, "the track has a width");
            var setFromX = slider.GetType().GetMethod("SetFromX", Any);
            Assert.IsNotNull(setFromX, "TkSlider.SetFromX");
            setFromX.Invoke(slider, new object[] { width * 0.5f });
            yield return Frames(3);
            Assert.AreEqual(316f, SliderValue(iterations), "the middle of the track");
            Assert.AreEqual(50f, knobPercent(), 0.1f);
            setFromX.Invoke(slider, new object[] { -50f });
            Assert.AreEqual(10f, SliderValue(iterations), "the start of the track");
            setFromX.Invoke(slider, new object[] { width + 50f });
            Assert.AreEqual(10000f, SliderValue(iterations), "the end of the track");
        }

        [UnityTest]
        public IEnumerator TypeGridOfThe3DPage() {
            ViewLinkBridge.SetStartupHash("v=1&t=gpu3d");
            Component shell = null;
            yield return OpenShell(s => shell = s, "Gpu3D");
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel options View");
            yield return Seconds(0.6f);
            var grid = Shown(shell, "Tk Row dropdown:Type Dropdown");
            Assert.IsNotNull(grid, "the 3D types are a picture grid");
            var cells = grid.Query(className: "tk-type").ToList();
            Assert.GreaterOrEqual(cells.Count, 6, "one cell per type");
            int pictures = 0;
            foreach (var c in cells) {
                var pic = c.Q(className: "tk-pic");
                if (pic != null && pic.resolvedStyle.backgroundImage.texture != null) pictures++;
            }
            Assert.GreaterOrEqual(pictures, 6, "the cells show the type thumbnails");
            Bounds(shell, "Tk Row slider:Degree Slider Plus");
        }

        // The CPU orbit image (mockup iphone15-c): the Orbit image rows in the View tab and the samples read-out.
        [UnityTest]
        public IEnumerator CpuOrbitImageRowsAndSamples() {
            ViewLinkBridge.SetStartupHash("v=1&t=cpu2d&mx=-0.5&my=0&mz=1.5&it=100&alg=Buddhabrot");
            Component shell = null;
            yield return OpenShell(s => shell = s, "Cpu2D");
            yield return Resize(shell, 393f, 852f, true);
            var vm = View(shell, "Cpu2D", "Fractal Mandelbrot");
            AssertFillsCell(vm, (Rect)Get(shell, "viewM"), "CPU Mandelbrot");
            Command(shell, "panel options View");
            float start = Time.realtimeSinceStartup;
            while (Shown(shell, "Tk Row buddhabrot:exposure") == null && Time.realtimeSinceStartup - start < 20f) yield return null;
            Bounds(shell, "Tk Subhead Orbit image");
            Bounds(shell, "Tk Row buddhabrot:exposure");
            Bounds(shell, "Tk Row buddhabrot:gamma");
            Bounds(shell, "Tk Row buddhabrot:stop");
            string text = "";
            start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 30f) {
                var chip = Shown(shell, "Tk Readout");
                var label = chip != null ? chip.Q<Label>() : null;
                text = label != null ? label.text : "";
                if (text.Contains("samples")) break;
                yield return null;
            }
            StringAssert.Contains("Buddhabrot", text, "the read-out names the orbit image");
            StringAssert.Contains("samples", text, "the read-out counts the samples");
        }

        // ---- M2: welcome ----

        [UnityTest]
        public IEnumerator WelcomeOnTheFirstOpen() {
            PlayerPrefs.DeleteKey(WelcomeKey);
            Component shell = null;
            yield return OpenShell(s => shell = s);
            Assert.AreEqual("Welcome", Get(shell, "Panel").ToString(), "the first open shows the welcome");
            yield return Resize(shell, 393f, 852f, true);
            yield return Seconds(0.6f);
            Bounds(shell, "Tk Welcome Start");
            Bounds(shell, "Tk Welcome Gallery");
            Assert.GreaterOrEqual((float)Get(shell, "SheetHeight"), 380f, "the welcome sheet is at least 380 pt high");
            AssertHidden(shell, "Tk PiP");
            AssertHidden(shell, "Tk Sections");
            // The welcome opens the Seahorse view.
            var links = AppType("YAFE.UI.ViewLinkController");
            float start = Time.realtimeSinceStartup;
            while ((bool)links.GetProperty("Applying").GetValue(links.GetProperty("Instance").GetValue(null))
                   && Time.realtimeSinceStartup - start < 20f) yield return null;
            var state = (ViewLinkState)links.GetMethod("Read").Invoke(null, null);
            Assert.IsNotNull(state);
            Assert.AreEqual(-0.743644, state.mx.Value, 1e-4, "Seahorse centre x");
            Assert.AreEqual(0.131826, state.my.Value, 1e-4, "Seahorse centre y");

            // Regular screens: a popover at the bottom left.
            yield return Resize(shell, 1280f, 800f, false);
            var pop = Bounds(shell, "Tk Welcome Popover");
            Assert.AreEqual(12f, pop.xMin, 1f, "the popover is at the left");
            Assert.AreEqual(800f - 12f, pop.yMax, 1f, "the popover is at the bottom");
            Assert.AreEqual(380f, pop.width, 1f, "pointer popover width");
            AssertHidden(shell, "Tk Bottom Hud");

            Command(shell, "panel none");
            yield return Frames(3);
            Assert.AreEqual("None", Get(shell, "Panel").ToString());
            Assert.AreEqual(1, PlayerPrefs.GetInt(WelcomeKey, 0), "closing the welcome saves that it was seen");
            AssertHidden(shell, "Tk Welcome Popover");
            Bounds(shell, "Tk Bottom Hud");
        }

        [UnityTest]
        public IEnumerator SharedLinkSkipsTheWelcome() {
            PlayerPrefs.DeleteKey(WelcomeKey);
            ViewLinkBridge.SetStartupHash("v=1&t=gpu2d&mx=-0.5&my=0&mz=1.5");
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Frames(10);
            Assert.AreEqual("None", Get(shell, "Panel").ToString(), "a shared link opens without the welcome");
            Assert.AreEqual(0, PlayerPrefs.GetInt(WelcomeKey, 0), "the welcome stays for a later open");
        }

        // ---- a page change during a CPU render (local issue 43) ----

        static object CpuParameter(Component fractal, string group, string name) {
            object p = fractal.GetType().GetField(group).GetValue(fractal);
            return p.GetType().GetField(name).GetValue(p);
        }

        static void SetCpuParameter(Component fractal, string group, string name, object value) {
            object p = fractal.GetType().GetField(group).GetValue(fractal);
            p.GetType().GetField(name).SetValue(p, value);
        }

        static bool CpuFinished(Component fractal) { return (bool)CpuParameter(fractal, "rp", "finished"); }

        // The CPU page closes during its renders and opens again. A view continues its render in OnEnable, before the other
        // scripts of the page wake: the message line gets the texts of that render, the toast shows them, and the render ends.
        [UnityTest]
        public IEnumerator PageChangeDuringACpuRender_TheContinuedRenderLogsAndEnds([Values("threads", "single thread", "Buddhabrot")] string kind) {
            bool orbit = kind == "Buddhabrot";
            string name = orbit ? kind : "Mandelbrot";
            var logged = new List<string>();
            var errors = new List<string>();
            Action<string, string> onLogged = (text, colour) => logged.Add(text);
            Application.LogCallback onConsole = (text, stack, type) => {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                string all = text + "\n" + stack;
                if (all.Contains("LogsController") || all.Contains("FractalCPU") || all.Contains("Coroutine")) errors.Add(all);
            };
            var log = AppType("LogsController");
            log.GetEvent("Logged").AddEventHandler(null, onLogged);
            Application.logMessageReceived += onConsole;
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                Command(shell, "page Cpu2D");
                yield return WaitForPage(shell, "Cpu2D");
                var mandelbrot = GameObject.FindGameObjectWithTag("Mandelbrot").GetComponent("MandelbrotCPU");
                var julia = GameObject.FindGameObjectWithTag("Julia").GetComponent("JuliaCPU");
                // The shell shows no message in its first 4 seconds; the page draws its views 0.1 s after it opens.
                yield return Seconds(4.2f);
                yield return WaitFor(() => CpuFinished(mandelbrot) && CpuFinished(julia), 60f, "the first renders end");
                foreach (var f in new[] { mandelbrot, julia }) {
                    SetCpuParameter(f, "rp", "parallel", kind != "single thread");
                    SetCpuParameter(f, "fp", "maxIters", 2000);   // long enough to be cut off
                }
                if (orbit) {
                    SetCpuParameter(mandelbrot, "fp", "algorithm", kind);
                    mandelbrot.GetType().GetField("buddhabrotMaxSeconds").SetValue(mandelbrot, 1f);
                }

                // First without the draw of the opened page (InterfaceController): only the continued render can end.
                foreach (bool pageDraws in new[] { false, true }) {
                    string round = pageDraws ? "page draws: " : "continued render: ";
                    mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                    julia.GetType().GetMethod("RedrawCurrent").Invoke(julia, null);
                    int serial = (int)Get(mandelbrot, "RenderSerial");
                    Assert.IsFalse(CpuFinished(mandelbrot), round + "the render ended before the page change: the test checks nothing");
                    Command(shell, "page Gpu2D");
                    Assert.IsFalse(mandelbrot.gameObject.activeInHierarchy, round + "the CPU page is closed");
                    yield return Frames(3);
                    Assert.IsFalse(CpuFinished(mandelbrot), round + "the render is cut off");

                    logged.Clear();
                    Command(shell, "page Cpu2D");
                    Assert.AreEqual(serial + 1, (int)Get(mandelbrot, "RenderSerial"), round + "the render continues when the page opens");
                    CollectionAssert.Contains(logged, "Drawing " + name, round + "the start is in the message line");
                    if (pageDraws) yield return Seconds(0.3f);
                    else ((MonoBehaviour)UnityEngine.Object.FindAnyObjectByType(AppType("InterfaceController"))).StopAllCoroutines();
                    yield return WaitFor(() => CpuFinished(mandelbrot) && CpuFinished(julia), 60f, round + "the renders end");
                    if (!pageDraws) Assert.AreEqual(serial + 1, (int)Get(mandelbrot, "RenderSerial"), round + "no other render started");
                    Assert.AreEqual((int)Get(mandelbrot, "RenderSerial"), (int)Get(mandelbrot, "ImageSerial"), round + "the texture has the image of the last render");
                    Assert.AreEqual(1, (int)Get(mandelbrot, "ImageBlock"), round + "the image is the final one");
                    Assert.IsTrue(logged.Exists(m => m.StartsWith(name + " drawn in ") || m.StartsWith(name + ": time limit after ")),
                                  round + "the end is in the message line: " + string.Join(" | ", logged));
                    yield return Frames(3);
                    Assert.AreEqual(logged[logged.Count - 1], ToastText(shell), round + "the toast shows the last message");
                }

                // The next render ends too.
                mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                yield return WaitFor(() => CpuFinished(mandelbrot), 60f, "the next render ends");
                Assert.IsEmpty(errors, string.Join("\n---\n", errors));
            } finally {
                log.GetEvent("Logged").RemoveEventHandler(null, onLogged);
                Application.logMessageReceived -= onConsole;
            }
        }
    }
}
