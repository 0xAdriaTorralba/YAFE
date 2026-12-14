using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using YAFE.Input;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // Milestone 4.1 of the UI Toolkit shell ([43] phase 2b): the default switch for gate G2 (both values), the export
    // event of ExportListener, the haptics setting, the limits of the GPU wheel and of the 3D orbit, and the palette
    // preview that is never saved in the prefs.
    public partial class ToolkitShellPlayModeTests {

        static void SetField(object target, string name, object value) {
            var f = target.GetType().GetField(name, Any);
            Assert.IsNotNull(f, target.GetType().Name + "." + name + " not found");
            f.SetValue(target, value);
        }

        static bool CallStatic(Type type, string method, params object[] args) {
            var m = type.GetMethod(method, AnyStatic);
            Assert.IsNotNull(m, type.Name + "." + method + " not found");
            return (bool)m.Invoke(null, args);
        }

        // ---- default switch (gate G2), both values ----

        [UnityTest]
        public IEnumerator DefaultSwitchPicksTheInterface() {
            bool hadKey = PlayerPrefs.HasKey(ToolkitSwitch.PrefKey);
            int saved = PlayerPrefs.GetInt(ToolkitSwitch.PrefKey, -1);
            try {
                ToolkitSwitch.Override = null;
                PlayerPrefs.DeleteKey(ToolkitSwitch.PrefKey);

                // Default on, nothing names an interface: the shell.
                ToolkitSwitch.DefaultOverride = true;
                ToolkitSwitch.Reset();
                SceneManager.LoadScene(SceneName);
                yield return WaitFor(() => GameObject.Find(ShellObject) != null, 20f, "default on: the shell is built");
                yield return Frames(10);
                Assert.IsTrue(ToolkitSwitch.On);
                Assert.IsNotNull(UnityEngine.Object.FindAnyObjectByType<UIDocument>(), "the UI Toolkit document exists");

                // Default off (today): the old interface.
                ToolkitSwitch.DefaultOverride = false;
                ToolkitSwitch.Reset();
                SceneManager.LoadScene(SceneName);
                yield return Frames(15);
                Assert.IsFalse(ToolkitSwitch.On);
                Assert.IsNull(GameObject.Find(ShellObject), "default off: no shell");
                Assert.IsNotNull(FindLayout(), "the old interface runs");

                // Default on, but the app's saved key says uGUI (the editor and app form of "ui=ugui"): the old interface.
                ToolkitSwitch.DefaultOverride = true;
                PlayerPrefs.SetInt(ToolkitSwitch.PrefKey, 0);
                ToolkitSwitch.Reset();
                SceneManager.LoadScene(SceneName);
                yield return Frames(15);
                Assert.IsFalse(ToolkitSwitch.On);
                Assert.IsNull(GameObject.Find(ShellObject), "a saved uGUI choice wins over the default");
            } finally {
                ToolkitSwitch.DefaultOverride = null;
                if (hadKey) PlayerPrefs.SetInt(ToolkitSwitch.PrefKey, saved); else PlayerPrefs.DeleteKey(ToolkitSwitch.PrefKey);
                ToolkitSwitch.Reset();
            }
        }

        // ---- export success (open choice 1 of M4) ----

        [UnityTest]
        public IEnumerator ExportEventPlaysOneSuccess() {
            var heard = new List<HapticKind>();
            var sinkField = Type.GetType("YAFE.Export.ExportPipeline, YAFE.Export").GetField("TestSink", BindingFlags.Public | BindingFlags.Static);
            object sink = sinkField.GetValue(null);
            var files = new List<string>();
            ShellHaptics.Enabled = true;
            ShellHaptics.Reset();
            ShellHaptics.Sink = heard.Add;
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                ShellHaptics.Reset();

                // A real Screen export through the shell: ExportListener tells Exported, the shell plays Success once.
                sinkField.SetValue(null, (Action<byte[], string>)((d, n) => files.Add(n)));
                Command(shell, "export size screen");
                Command(shell, "export now");
                yield return WaitFor(() => files.Count == 1, 10f, "the Screen export ran");
                yield return Frames(3);
                Assert.AreEqual(1, ShellHaptics.Count(HapticKind.Success), "one success for the Screen export");

                // The event alone; a second report of the same export (within 0.5 s) plays nothing.
                yield return Seconds(0.6f);
                var listener = AppType("ExportListener");
                listener.GetMethod("ReportExported").Invoke(null, new object[] { "a.png" });
                listener.GetMethod("ReportExported").Invoke(null, new object[] { "a.png" });
                Assert.AreEqual(2, ShellHaptics.Count(HapticKind.Success), "one success per export");

                // M4.2: the 3D page tells the event too (Export3DPlaysOneSuccessPerExport); its log line is no signal.
                yield return Seconds(0.6f);
                Command(shell, "page Gpu3D");
                yield return WaitForPage(shell, "Gpu3D");
                Debug.Log("[YAFE-Export] Image exported successfully! (this page has no log line)");
                Assert.AreEqual(2, ShellHaptics.Count(HapticKind.Success), "the 3D log line plays nothing");

                // The 3D orbit limit plays the light impact.
                Raise(AppType("YAFE.Input.OrbitGestureInput"), "LimitReached");
                Assert.AreEqual(1, ShellHaptics.Count(HapticKind.ImpactLight), "the orbit limit");
            } finally {
                sinkField.SetValue(null, sink);
                ShellHaptics.Sink = null;
                ShellHaptics.Reset();
            }
        }

        // ---- haptics setting ----

        [UnityTest]
        public IEnumerator HapticsCanBeTurnedOff() {
            bool hadKey = PlayerPrefs.HasKey(ShellHaptics.PrefKey);
            int saved = PlayerPrefs.GetInt(ShellHaptics.PrefKey, 1);
            var heard = new List<HapticKind>();
            ShellHaptics.Enabled = true;
            ShellHaptics.Sink = heard.Add;
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                Assert.IsTrue(ShellPointer.ShellActive, "the shell owns Esc while it runs");

                // Phone: the more menu has the setting, checked when on.
                yield return Resize(shell, 393f, 852f, true);
                Command(shell, "menu more");
                yield return Frames(3);
                var item = Shown(shell, "Tk Menu Item " + "Haptic feedback");
                Assert.IsNotNull(item, "the more menu lists the haptics setting");
                Assert.AreEqual(1, item.Q("Check").childCount, "on: checked");
                Command(shell, "menu none");
                Command(shell, "haptics off");
                yield return Frames(3);
                Assert.IsFalse(ShellHaptics.Enabled);
                Assert.AreEqual(0, PlayerPrefs.GetInt(ShellHaptics.PrefKey, 1), "saved in the prefs");
                Command(shell, "menu more");
                yield return Frames(3);
                Assert.AreEqual(0, Shown(shell, "Tk Menu Item Haptic feedback").Q("Check").childCount, "off: no check");
                Command(shell, "menu none");

                // Off: a selection plays nothing.
                ShellHaptics.Reset();
                heard.Clear();
                Call(Get(shell, "modeSeg"), "Pick", 2);
                yield return Frames(2);
                Assert.AreEqual(0, heard.Count, "no haptic when off");
                Assert.AreEqual(1, ShellHaptics.Dropped);

                // The help has the switch on touch screens (also regular ones, which have no more menu).
                Command(shell, "panel help");
                yield return Seconds(0.6f);
                var sw = Shown(shell, "Tk Help Haptics");
                Assert.IsNotNull(sw, "phone: the help has the haptics switch");
                Assert.IsFalse((bool)Get(sw, "Value"));
                Command(shell, "panel none");
                yield return Resize(shell, 1180f, 820f, true);
                Command(shell, "panel help");
                yield return Seconds(0.4f);
                Assert.IsNotNull(Shown(shell, "Tk Help Haptics"), "regular touch screen: the help has the switch");
                Command(shell, "haptics on");
                yield return Frames(3);
                Assert.IsTrue((bool)Get(Shown(shell, "Tk Help Haptics"), "Value"), "the switch follows the setting");
                Assert.AreEqual(1, heard.Count, "turning it on plays one feedback");
                Command(shell, "panel none");

                // Pointer screens: no haptics setting.
                yield return Resize(shell, 1280f, 800f, false);
                Command(shell, "panel help");
                yield return Seconds(0.4f);
                Assert.IsNull(Shown(shell, "Tk Help Haptics"), "pointer screens have no haptics switch");
            } finally {
                ShellHaptics.Sink = null;
                ShellHaptics.Reset();
                if (hadKey) PlayerPrefs.SetInt(ShellHaptics.PrefKey, saved); else PlayerPrefs.DeleteKey(ShellHaptics.PrefKey);
                ShellHaptics.ReloadSetting();
            }
        }

        // ---- zoom and orbit limits (open choice 4 of M4) ----

        sealed class WheelInput : GestureInputSource {
            public Vector2 scroll;
            public override int TouchCount { get { return 0; } }
            public override bool MousePresent { get { return true; } }
            public Vector2? position;
            public override Vector2 MousePosition { get { return position ?? new Vector2(Screen.width * 0.25f, Screen.height * 0.5f); } }
            public override Vector2 MouseScrollDelta { get { return scroll; } }
            public override bool GetMouseButtonDown(int button) { return false; }
            public override bool GetMouseButton(int button) { return false; }
        }

        [UnityTest]
        public IEnumerator GpuWheelAndOrbitTellTheirLimits() {
            // The orbit limit tests (pure, static).
            var orbit = AppType("YAFE.Input.OrbitGestureInput");
            Assert.IsTrue(CallStatic(orbit, "PitchLimited", 88.5f, 1f), "up past the pole");
            Assert.IsFalse(CallStatic(orbit, "PitchLimited", 88.5f, -1f), "back from the pole");
            Assert.IsFalse(CallStatic(orbit, "PitchLimited", 0f, 10f));
            Assert.IsTrue(CallStatic(orbit, "PitchLimited", -88.9f, -0.5f), "down past the pole");
            Assert.IsFalse(CallStatic(orbit, "PitchLimited", 89f, 0f), "no pitch step");
            Assert.IsTrue(CallStatic(orbit, "DollyLimited", 0.21f, 1.2f), "too near");
            Assert.IsFalse(CallStatic(orbit, "DollyLimited", 0.21f, 0.8f));
            Assert.IsTrue(CallStatic(orbit, "DollyLimited", 19.9f, 0.9f), "too far");
            Assert.IsFalse(CallStatic(orbit, "DollyLimited", 5f, 1.5f));
            Assert.IsFalse(CallStatic(orbit, "DollyLimited", 5f, 1f), "no pinch");

            // The GPU wheel: a wheel step past the zoom limit of a GPU view tells ZoomLimitReached once per reach.
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Component view = null;
            foreach (var o in UnityEngine.Object.FindObjectsByType(AppType("YAFE.Input.FractalGestureInput"), FindObjectsSortMode.None)) {
                var c = (Component)o;
                var t = Get(c, "target");
                if (c.gameObject.activeInHierarchy && t != null && t.GetType().Name == "GpuViewTarget" && (bool)Get(t, "IsMandelbrot")) { view = c; break; }
            }
            Assert.IsNotNull(view, "the GPU Mandelbrot view");
            var target = Get(view, "target");
            int told = 0;
            var evt = AppType("YAFE.Input.FractalGestureInput").GetEvent("ZoomLimitReached");
            Action count = () => told++;
            evt.AddEventHandler(null, count);
            var input = new WheelInput();
            try {
                GestureInputSource.Current = input;
                SetField(view, "pointerInside", true);
                input.position = ScreenAt(view, 0.5f, 0.5f);   // the shell wheel needs the pointer on the view ([43] task D)
                // The widest window (half size MaxZoomNow / 2, [43] G2): a step out is past the limit.
                var cam = view.GetComponent(AppType("CameraMovementController"));
                double widest = 0.5 * (double)Get(cam, "MaxZoomNow");
                Assert.GreaterOrEqual(widest, 2.0 - 1e-9, "the GPU view zooms out to half size 2 or more");
                target.GetType().GetMethod("SetWindow").Invoke(target, new object[] { new ViewWindow(-0.5, 0.0, widest, widest), true });
                yield return null;
                double hx = ((ViewWindow)target.GetType().GetMethod("GetWindow").Invoke(target, null)).hx;
                Assert.AreEqual(widest, hx, 1e-6, "the GPU view is zoomed out fully");
                // The shell wheel zooms from the window on screen: wait until the smooth movement reaches it ([43] task D).
                yield return WaitFor(() => Math.Abs(((ViewWindow)target.GetType().GetMethod("GetDisplayedWindow").Invoke(target, null)).hx - widest) < 1e-4 * widest, 10f, "the GPU view shows the widest window");
                input.scroll = new Vector2(0f, -1f);
                yield return Frames(3);
                Assert.AreEqual(1, told, "three wheel steps out at the limit tell it once");
                input.scroll = Vector2.zero;
                yield return Frames(2);
                Assert.AreEqual(1, told, "no wheel: nothing");
                input.scroll = new Vector2(0f, 1f);
                yield return null;
                input.scroll = new Vector2(0f, -1f);
                yield return Frames(2);
                Assert.AreEqual(2, told, "a step inside the limits, then out again: told again");
            } finally {
                GestureInputSource.Current = null;
                evt.RemoveEventHandler(null, count);
                if (view != null) SetField(view, "pointerInside", false);
            }
        }

        // ---- palette preview is never saved (open choice 3 of M4) ----

        [UnityTest]
        public IEnumerator PalettePreviewIsNeverSaved() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            const string key = "yafe.gpu2d.colormap.name";
            string before = ColormapOf("Gpu2D");
            string savedBefore = PlayerPrefs.GetString(key, "");
            Command(shell, "panel palette");
            yield return Frames(4);
            var session = (PaletteEditSession)Get(shell, "PaletteSession");
            Call(shell, "Guard", (Action)(() => session.AddStopInLargestGap()));
            yield return Seconds(0.4f);
            Assert.IsTrue(Previewing, "the edit shows on the page");
            Assert.AreEqual(PreviewName, ColormapOf("Gpu2D"));
            Assert.AreEqual(savedBefore, PlayerPrefs.GetString(key, ""), "the preview colormap is not saved");
            Assert.IsTrue((bool)AppType("YAFE.UI.RememberSettings").GetMethod("IsUnsaved").Invoke(null, new object[] { PreviewName }));

            Call(shell, "Guard", (Action)(() => session.Revert()));
            yield return Seconds(0.3f);
            Assert.IsFalse(Previewing);
            Assert.AreEqual(before, ColormapOf("Gpu2D"));
            // The real colormap goes back to the page as a change of the list: it is saved again (the listener runs).
            Assert.AreEqual(before, PlayerPrefs.GetString(key, ""), "the colormap from before is the saved one");
        }
    }
}
