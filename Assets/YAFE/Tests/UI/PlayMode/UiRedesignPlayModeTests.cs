using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.UI;

namespace YAFE.Tests.UI.PlayMode {

    // The UI redesign ([41]) in the running scene: WCAG AA of the token pairs and the button states, the rail (icons,
    // tooltips, shortcuts, touch size), focus mode, the option groups and their session memory, tabular digits, the
    // status readout and no emoji. The scene classes live in Assembly-CSharp, so they are reached by reflection.
    public class UiRedesignPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const string CpuLink = "v=1&t=cpu2d&w=m&mx=-0.7453&my=0.1127&mz=0.0325&cr=-0.7453&ci=0.1127&jx=0&jy=0&jz=1.5&it=300";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            LogAssert.ignoreFailingMessages = true;
            ClearFoldMemory();
        }

        [TearDown]
        public void TearDown() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            ClearFoldMemory();
        }

        // ---- helpers ----

        static Type AppType(string name) {
            var t = Type.GetType("YAFE.UI." + name + ", Assembly-CSharp");
            Assert.IsNotNull(t, "YAFE.UI." + name + " type not found");
            return t;
        }

        static T Get<T>(object target, string name) {
            var type = target.GetType();
            var p = type.GetProperty(name, Any);
            if (p != null) return (T)p.GetValue(target);
            var f = type.GetField(name, Any);
            Assert.IsNotNull(f, type.Name + "." + name + " not found");
            return (T)f.GetValue(target);
        }

        static object Call(object target, string name, params object[] args) {
            foreach (var m in target.GetType().GetMethods(Any)) {
                if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(target, args);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        static void ClearFoldMemory() {
            var f = AppType("OptionsPanel").GetField("foldMemory", AnyStatic);
            Assert.IsNotNull(f, "OptionsPanel.foldMemory not found");
            ((IDictionary)f.GetValue(null)).Clear();
        }

        // Opens the scene on the CPU page (from a shared-view link) and returns its ResponsiveLayout.
        static IEnumerator OpenCpu(Action<Component> done) {
            ViewLinkBridge.SetStartupHash(CpuLink);
            SceneManager.LoadScene(SceneName);
            yield return null;
            var type = AppType("ResponsiveLayout");
            Component layout = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 30f) {
                var all = UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);
                layout = all.Length > 0 ? (Component)all[0] : null;
                if (layout != null && Get<object>(layout, "ActivePage").ToString() == "Cpu2D") break;
                yield return null;
            }
            Assert.IsNotNull(layout, "ResponsiveLayout not found");
            Assert.AreEqual("Cpu2D", Get<object>(layout, "ActivePage").ToString(), "the CPU page did not open within 30 s");
            // The link also sets the options and the views; wait until it is applied.
            Component link = null;
            while (Time.realtimeSinceStartup - start < 30f) {
                var go = GameObject.Find("YAFE View Link");
                link = go != null ? go.GetComponent("ViewLinkController") : null;
                if (link != null && Get<int>(link, "AppliedCount") >= 1) break;
                yield return null;
            }
            Assert.IsNotNull(link, "ViewLinkController was not created");
            Assert.GreaterOrEqual(Get<int>(link, "AppliedCount"), 1, "the link was not applied within 30 s");
            yield return null;
            yield return null;
            done(layout);
        }

        static IEnumerator WaitForCpuPanel(Component layout, Action<object> done) {
            Call(layout, "SetDockOpen", true);
            var dock = Get<object>(layout, "Dock");
            var page = Enum.Parse(AppType("YafePage"), "Cpu2D");
            object panel = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 15f) {
                var args = new object[] { page, null };
                bool found = (bool)dock.GetType().GetMethod("TryGetPanel").Invoke(dock, args);
                panel = found ? args[1] : null;
                if (panel != null && (bool)Call(panel, "HasSection", OptionSection.Compute)) break;
                yield return null;
            }
            Assert.IsNotNull(panel, "no options panel for the CPU page");
            Assert.IsTrue((bool)Call(panel, "HasSection", OptionSection.Compute), "the CPU panel has no Compute group");
            done(panel);
        }

        static bool Hidden(GameObject go) {
            var cg = go.GetComponent<CanvasGroup>();
            return !go.activeInHierarchy || (cg != null && cg.alpha < 0.01f);
        }

        // ---- contrast ----

        [Test]
        public void TokenPairsMeetWcagAA() {
            var pairs = (Array)AppType("UIStyle").GetField("ContrastPairs", AnyStatic).GetValue(null);
            Assert.GreaterOrEqual(pairs.Length, 25, "the AA table lost pairs");
            var failures = new List<string>();
            foreach (var p in pairs) {
                var t = p.GetType();
                string name = (string)t.GetField("name").GetValue(p);
                var fg = (Color)t.GetField("foreground").GetValue(p);
                var bg = (Color)t.GetField("background").GetValue(p);
                float min = (float)t.GetField("minimum").GetValue(p);
                float c = ColorMath.Contrast(fg, bg);
                if (c < min) failures.Add(name + ": " + c.ToString("0.00") + " < " + min);
            }
            Assert.IsEmpty(failures, string.Join("; ", failures));
        }

        [Test]
        public void ButtonStatesKeepTheirTextReadable() {
            // Text buttons need 4.5:1 in every state; icon buttons (Chrome kind) and disabled states 3:1.
            // A clear fill shows the Surface below it (bars, rail, cards).
            var yb = AppType("YafeButton");
            var kinds = Enum.GetValues(yb.GetNestedType("Kind"));
            var states = Enum.GetValues(AppType("ButtonState"));
            var colours = yb.GetMethod("Colours", BindingFlags.Public | BindingFlags.Static);
            var surface = (Color)AppType("UIStyle").GetField("Surface", AnyStatic).GetValue(null);
            var failures = new List<string>();
            int checkedStates = 0;
            foreach (var kind in kinds) {
                bool icons = kind.ToString() == "Chrome";
                foreach (var state in states) {
                    foreach (bool on in new[] { false, true }) {
                        var args = new object[] { kind, state, on, null, null };
                        colours.Invoke(null, args);
                        var bg = ColorMath.Over((Color)args[3], surface);
                        var fg = (Color)args[4];
                        bool disabled = state.ToString() == "Disabled";
                        float min = disabled || icons ? ColorMath.AaNonText : ColorMath.AaText;
                        float c = ColorMath.Contrast(fg, bg);
                        checkedStates++;
                        if (c < min) failures.Add(kind + " " + state + (on ? " on" : "") + ": " + c.ToString("0.00") + " < " + min);
                    }
                }
            }
            Assert.GreaterOrEqual(checkedStates, 40);
            Assert.IsEmpty(failures, string.Join("; ", failures));
        }

        // ---- rail ----

        [UnityTest]
        public IEnumerator RailButtonsHaveIconsTooltipsAndShortcuts() {
            Component layout = null;
            yield return OpenCpu(l => layout = l);
            var rail = Get<RectTransform>(Get<object>(layout, "Dock"), "Rail");
            var tooltip = AppType("Tooltip");
            var withKey = new[] { "Panel Button", "Colour Button", "Export Button", "Share Button", "Bookmarks Button",
                                  "Focus Button", "Help Button", "Reset View Button" };
            foreach (var name in new List<string>(withKey) { "Fullscreen Button" }) {
                var t = rail.Find(name);
                Assert.IsNotNull(t, name + " is not in the rail");
                var tip = t.GetComponent(tooltip);
                Assert.IsNotNull(tip, name + " has no tooltip");
                Assert.IsNotEmpty((string)tooltip.GetField("text").GetValue(tip), name + " has an empty tooltip");
                if (Array.IndexOf(withKey, name) >= 0) {
                    Assert.IsNotEmpty((string)tooltip.GetField("shortcut").GetValue(tip), name + " shows no shortcut");
                }
                var icon = t.Find("Icon");
                Assert.IsNotNull(icon, name + " has no icon");
                Assert.IsNotNull(icon.GetComponent<Image>().sprite, name + " has no icon sprite");
            }
        }

        static void AssertTouchSize(object dock, float touch, string what) {
            var rail = Get<RectTransform>(dock, "Rail");
            int shown = 0;
            foreach (Transform t in rail) {
                if (!t.gameObject.activeSelf || t.GetComponent<Button>() == null) continue;
                shown++;
                var r = (RectTransform)t;
                Assert.GreaterOrEqual(r.sizeDelta.x, touch - 0.01f, what + ": " + t.name + " is narrower than 44 pt");
                Assert.GreaterOrEqual(r.sizeDelta.y, touch - 0.01f, what + ": " + t.name + " is lower than 44 pt");
            }
            foreach (var name in new[] { "Panel Button", "Colour Button", "Export Button", "Share Button", "Bookmarks Button", "Focus Button" }) {
                Assert.IsTrue(rail.Find(name).gameObject.activeSelf, what + ": " + name + " left the bar");
            }
            Assert.GreaterOrEqual(shown, 6, what);
        }

        [UnityTest]
        public IEnumerator RailButtonsKeepTheTouchSizeOnPhones() {
            Component layout = null;
            yield return OpenCpu(l => layout = l);
            var dock = Get<object>(layout, "Dock");
            var type = dock.GetType();
            // A 360 pt wide phone: 2 canvas units per point, 44 pt = 88 units.
            type.GetProperty("PointUnits").SetValue(dock, 2f);
            type.GetProperty("TouchUnits").SetValue(dock, 88f);
            var place = type.GetMethod("Layout");
            // Portrait, nine buttons (reset and full screen too): 9 x 88 does not fit in 720 units.
            place.Invoke(dock, new object[] { new Rect(0f, 0f, 720f, 1280f), LayoutMode.Portrait, false, false, 112f, 30f, 96f, 16f, true, true });
            AssertTouchSize(dock, 88f, "portrait");
            Assert.IsFalse(Get<RectTransform>(dock, "Rail").Find("Fullscreen Button").gameObject.activeSelf, "full screen should leave first");
            // Landscape on a phone: a rail 640 units high.
            place.Invoke(dock, new object[] { new Rect(0f, 0f, 112f, 640f), LayoutMode.CompactLandscape, false, false, 112f, 30f, 96f, 16f, true, true });
            AssertTouchSize(dock, 88f, "landscape");
            // A tall screen keeps every button.
            place.Invoke(dock, new object[] { new Rect(0f, 0f, 112f, 1200f), LayoutMode.Landscape, false, false, 112f, 30f, 96f, 16f, true, true });
            AssertTouchSize(dock, 88f, "tall");
            var rail = Get<RectTransform>(dock, "Rail");
            foreach (var name in new[] { "Help Button", "Reset View Button", "Fullscreen Button" }) {
                Assert.IsTrue(rail.Find(name).gameObject.activeSelf, "tall: " + name + " is missing");
            }
        }

        // ---- focus mode ----

        [UnityTest]
        public IEnumerator FocusModeHidesTheChromeAndAButtonBringsItBack() {
            Component layout = null;
            yield return OpenCpu(l => layout = l);
            var tabBar = Get<RectTransform>(layout, "tabBar");
            var dockRoot = Get<RectTransform>(Get<object>(layout, "Dock"), "Root");
            Assert.IsFalse(Hidden(tabBar.gameObject), "the tab bar is hidden before focus mode");

            Call(layout, "SetFocus", true);
            yield return null;
            yield return null;
            Assert.IsTrue(Get<bool>(layout, "Focus"));
            Assert.IsTrue(Hidden(tabBar.gameObject), "the tab bar is visible in focus mode");
            Assert.IsFalse(dockRoot.gameObject.activeInHierarchy, "the rail and panel are visible in focus mode");
            var show = GameObject.Find("Show Controls Button");
            Assert.IsNotNull(show, "no button to show the controls again");
            var button = show.GetComponent<Button>();
            Assert.IsTrue(button.interactable);

            // The button is the way back on a phone (no keyboard).
            button.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.IsFalse(Get<bool>(layout, "Focus"));
            Assert.IsFalse(Hidden(tabBar.gameObject), "the tab bar stays hidden");
            Assert.IsTrue(dockRoot.gameObject.activeInHierarchy, "the rail stays hidden");
            Assert.IsFalse(show.activeInHierarchy, "the show-controls button stays on screen");
        }

        // ---- option groups ----

        [UnityTest]
        public IEnumerator AdvancedGroupsStartFoldedAndKeepTheirStateForTheSession() {
            Component layout = null;
            object panel = null;
            yield return OpenCpu(l => layout = l);
            yield return WaitForCpuPanel(layout, p => panel = p);
            Assert.IsTrue((bool)Call(panel, "IsFolded", OptionSection.Compute), "Compute should start folded");
            Assert.IsFalse((bool)Call(panel, "IsFolded", OptionSection.View), "View should start open");
            Assert.IsFalse((bool)Call(panel, "IsFolded", OptionSection.Colour), "Colour should start open");

            Call(panel, "SetFolded", OptionSection.Compute, false);
            Call(panel, "SetFolded", OptionSection.View, true);
            // A new scene builds new panels; the folded state stays for the session.
            yield return OpenCpu(l => layout = l);
            yield return WaitForCpuPanel(layout, p => panel = p);
            Assert.IsFalse((bool)Call(panel, "IsFolded", OptionSection.Compute), "Compute did not stay open");
            Assert.IsTrue((bool)Call(panel, "IsFolded", OptionSection.View), "View did not stay folded");
        }

        // ---- type ----

        [UnityTest]
        public IEnumerator NumbersUseTabularDigits() {
            Component layout = null;
            yield return OpenCpu(l => layout = l);
            var shared = AppType("UIStyle").GetProperty("Shared", AnyStatic).GetValue(null);
            Assert.IsNotNull(shared, "UIStyle.Shared");
            foreach (var field in new[] { "bodyFont", "titleFont" }) {
                var font = (TMP_FontAsset)shared.GetType().GetField(field).GetValue(shared);
                Assert.IsNotNull(font, field);
                float advance = -1f;
                foreach (char c in "0123456789") {
                    Assert.IsTrue(font.HasCharacter(c, false, true), field + " has no " + c);
                    float a = font.characterLookupTable[c].glyph.metrics.horizontalAdvance;
                    if (advance < 0f) advance = a;
                    Assert.AreEqual(advance, a, 0.01f, field + ": " + c + " is not as wide as 0");
                }
            }
        }

        // ---- status readout ----

        [UnityTest]
        public IEnumerator StatusBarShowsZoomIterationsAndState() {
            Component layout = null;
            yield return OpenCpu(l => layout = l);
            TMP_Text readout = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 30f) {
                readout = null;
                foreach (var t in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None)) {
                    if (t.name == "Status Readout" && t.isActiveAndEnabled && t.text.Contains("iterations")) { readout = t; break; }
                }
                // The readout updates four times a second; the link's 300 iterations reach it after the link.
                if (readout != null && readout.text.Contains("300 iterations") &&
                    (readout.text.Contains("Ready") || readout.text.Contains("Rendering"))) break;
                yield return null;
            }
            Assert.IsNotNull(readout, "no status readout with the iterations within 30 s");
            StringAssert.Contains("300 iterations", readout.text);
            // The link's half width 0.0325 is a magnification of 2 / 0.0325 = 61.5.
            if (readout.text.Contains("Zoom")) StringAssert.Contains("Zoom ×62", readout.text);
            Assert.IsTrue(readout.text.Contains("Ready") || readout.text.Contains("Rendering"), readout.text);
        }

        // ---- no emoji ----

        static void CheckNoEmoji(string s, string where, List<string> bad) {
            if (string.IsNullOrEmpty(s)) return;
            foreach (char c in s) {
                bool emoji = char.IsSurrogate(c) || (c >= 0x2600 && c <= 0x27BF) || (c >= 0x2B00 && c <= 0x2BFF) || c == 0xFE0F;
                if (emoji) { bad.Add(where + ": U+" + ((int)c).ToString("X4")); return; }
            }
        }

        [UnityTest]
        public IEnumerator NoEmojiInTheInterface() {
            Component layout = null;
            yield return OpenCpu(l => layout = l);
            var bad = new List<string>();
            foreach (var t in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None)) CheckNoEmoji(t.text, t.name, bad);
            foreach (var t in UnityEngine.Object.FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None)) CheckNoEmoji(t.text, t.name, bad);
            var tooltip = AppType("Tooltip");
            foreach (var tip in UnityEngine.Object.FindObjectsByType(tooltip, FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                CheckNoEmoji((string)tooltip.GetField("text").GetValue(tip), ((Component)tip).name + " tooltip", bad);
            }
            CheckNoEmoji(HelpText(), "help", bad);
            Assert.IsEmpty(bad, string.Join("; ", bad));
        }

        static string HelpText() {
            var help = AppType("HelpOverlay").GetMethod("Content", BindingFlags.Public | BindingFlags.Static);
            var pages = Enum.GetValues(AppType("YafePage"));
            var sb = new System.Text.StringBuilder();
            foreach (var p in pages) {
                sb.Append((string)help.Invoke(null, new object[] { p, true }));
                sb.Append((string)help.Invoke(null, new object[] { p, false }));
            }
            return sb.ToString();
        }
    }
}
