using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // The UI Toolkit shell ([43] phase 2b, milestone 1) in the running scene: the switch, the layout per size class
    // and the sheet detents. The shell lives in Assembly-CSharp, so it is reached by reflection.
    public class ToolkitShellPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const string ShellObject = "YAFE Toolkit Shell";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            LogAssert.ignoreFailingMessages = true;
            ToolkitSwitch.Override = null;
        }

        [TearDown]
        public void TearDown() {
            var go = GameObject.Find(ShellObject);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
            ToolkitSwitch.Override = null;
            ToolkitSwitch.Reset();
            SetStatic(ShellType(), "SimulatedScreenPt", null);
            SetStatic(ShellType(), "SimulatedInsets", null);
            SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", null);
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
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

        // Loads the scene with the switch on and waits until the shell has opened the 2D GPU page and built its options.
        static IEnumerator OpenShell(Action<Component> done) {
            ToolkitSwitch.Override = true;
            SceneManager.LoadScene(SceneName);
            yield return null;
            Component shell = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 40f) {
                var go = GameObject.Find(ShellObject);
                shell = go != null ? go.GetComponent(ShellType()) : null;
                if (shell != null && Get(shell, "Page").ToString() == "Gpu2D" && (bool)Get(shell, "OptionsBuilt")) break;
                yield return null;
            }
            Assert.IsNotNull(shell, "the shell was not created");
            Assert.AreEqual("Gpu2D", Get(shell, "Page").ToString(), "the shell did not open the 2D GPU page");
            Assert.IsTrue((bool)Get(shell, "OptionsBuilt"), "the options were not built within 40 s");
            yield return Frames(3);
            done(shell);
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

        // ---- switch ----

        [UnityTest]
        public IEnumerator SwitchOffKeepsTheOldInterface() {
            ToolkitSwitch.Override = false;
            SceneManager.LoadScene(SceneName);
            yield return Frames(10);
            var layout = FindLayout();
            Assert.IsNotNull(layout, "ResponsiveLayout not found");
            Assert.IsNull(GameObject.Find(ShellObject), "the shell must not exist with the switch off");
            Assert.IsNull(GetStatic(AppType("YAFE.UI.ResponsiveLayout"), "Host"), "no view host with the switch off");
            Assert.AreEqual("Welcome", Get(layout, "ActivePage").ToString(), "the old interface opens on the welcome page");
            Assert.IsNull(UnityEngine.Object.FindAnyObjectByType<UIDocument>(), "no UI Toolkit document with the switch off");
        }

        [Test]
        public void SwitchReadsTheSavedKeyInTheEditor() {
            ToolkitSwitch.Override = null;
            PlayerPrefs.SetInt(ToolkitSwitch.PrefKey, 1);
            ToolkitSwitch.Reset();
            try {
                Assert.IsTrue(ToolkitSwitch.On);
            } finally {
                PlayerPrefs.DeleteKey(ToolkitSwitch.PrefKey);
                ToolkitSwitch.Reset();
            }
            Assert.IsFalse(ToolkitSwitch.On);
        }

        [UnityTest]
        public IEnumerator SwitchOnBuildsTheShell() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            Assert.AreSame(shell, GetStatic(AppType("YAFE.UI.ResponsiveLayout"), "Host"), "the shell places the views");
            Assert.Greater((int)Get(shell, "OptionRows"), 10, "the inspector rows come from the option descriptors");
            Assert.IsNotNull(UnityEngine.Object.FindAnyObjectByType<UIDocument>(), "the UI Toolkit document exists");
            // The old tab bar and dock are hidden.
            var tabBar = GameObject.Find("TabBar") ?? GameObject.Find("Tab Bar");
            if (tabBar != null) Assert.IsFalse(tabBar.activeInHierarchy, "the old tab bar is hidden");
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
    }
}
