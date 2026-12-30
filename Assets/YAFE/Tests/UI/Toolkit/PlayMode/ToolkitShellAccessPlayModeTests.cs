using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // Accessibility of the shell (docs/design/ACCESSIBILITY.md): every control is reached with the keyboard, the ring shows
    // where the focus is, texts and icons have the contrast of WCAG AA as they are drawn, and the screen reader nodes have
    // names. The keys themselves (Tab, Enter, arrows) go through UnityEngine.Input, which a test cannot press: the tests
    // use Command("focus ..."), the call that the keys make. The browser check presses the real keys.
    public partial class ToolkitShellPlayModeTests {

        static readonly TestScreen[] AccessScreens = { new TestScreen("phone", 393f, 852f, true), new TestScreen("desktop", 1280f, 800f, false) };

        static readonly string[] AccessPages = { "Gpu2D", "Cpu2D", "Gpu3D" };

        static string FocusName(Component shell) { return (string)Get(shell, "FocusName"); }

        static object CallShell(Component shell, string method, params object[] args) {
            var m = ShellType().GetMethod(method, Any) ?? ShellType().GetMethod(method, AnyStatic);
            Assert.IsNotNull(m, method + " not found");
            return m.Invoke(m.IsStatic ? null : shell, args);
        }

        static bool IsDisabled(VisualElement e) {
            for (var x = e; x != null; x = x.hierarchy.parent) if (x.ClassListContains("tk-disabled")) return true;
            return false;
        }

        // What a pointer can use now: shown, not disabled, not under a panel (or out of sight in a scroll area).
        static List<VisualElement> PointerTargets(Component shell) {
            var list = new List<VisualElement>();
            var root = Root(shell);
            root.Query<VisualElement>().ForEach(e => {
                if (!(e.ClassListContains("tk-hit") || e is TextField)) return;
                if (!(bool)CallShell(shell, "IsShown", e) || IsDisabled(e) || e.pickingMode == PickingMode.Ignore) return;
                var top = root.panel.Pick(e.worldBound.center);
                var scroll = e.GetFirstAncestorOfType<ScrollView>();
                if (scroll == null) { if (top != null && top != e && !e.Contains(top)) return; }
                // In a scroll area: out of sight it can come into view; in sight it can be under a card.
                else if (scroll.contentViewport.worldBound.Contains(e.worldBound.center) && top != null && !top.Contains(e) && !scroll.parent.Contains(top)) return;
                list.Add(e);
            });
            return list;
        }

        // ---- every action without the mouse ----

        [UnityTest]
        public IEnumerator EveryControlIsReachedWithTheKeyboard([ValueSource(nameof(AccessPages))] string page) {
            Component shell = null;
            var bad = new List<string>();
            int reached = 0;
            yield return OpenShell(s => shell = s);
            if (page != "Gpu2D") { Command(shell, "page " + page); yield return Seconds(1f); }
            foreach (var screen in AccessScreens) {
                yield return Resize(shell, screen.w, screen.h, screen.touch);
                foreach (string panel in LanguagePanels.Concat(new[] { "sidebar 1" })) {
                    if (panel == "sidebar 1" && screen.touch) continue;
                    Command(shell, "sidebar 0");
                    Command(shell, "focus clear");
                    yield return OpenPanel(shell, panel);
                    yield return Frames(12);
                    var targets = PointerTargets(shell);
                    var visited = new HashSet<VisualElement>();
                    var views = new HashSet<string>();
                    string first = null;
                    for (int i = 0; i < 300; i++) {
                        Command(shell, "focus next");
                        var at = (VisualElement)Get(shell, "focused");
                        string key = at != null ? at.name + at.GetHashCode() : FocusName(shell);
                        if (first == null) first = key; else if (key == first) break;
                        if (at == null) { views.Add(key); continue; }
                        visited.Add(at);
                        var group = (VisualElement)CallShell(shell, "GroupOf", at);
                        if (group == null) continue;
                        // The arrows go through a group and come back to the start.
                        for (int k = 0; k < 40; k++) {
                            Command(shell, "focus right");
                            var member = (VisualElement)Get(shell, "focused");
                            if (member == at) break;
                            visited.Add(member);
                        }
                    }
                    reached += visited.Count;
                    foreach (var t in targets)
                        if (!visited.Contains(t) && t.name != "Tk Palette Bar") bad.Add(screen.name + ", " + panel + ": no focus on '" + t.name + "'");
                    bool modal = panel == "menu more" && targets.All(t => InMenu(t));
                    int expected = modal ? 0 : page == "Gpu3D" ? 1 : screen.touch ? 1 : 2;
                    if (views.Count != expected && panel != "menu more") bad.Add(screen.name + ", " + panel + ": " + views.Count + " views in the order, not " + expected);
                }
            }
            Debug.Log("[Test] " + page + ": " + reached + " controls reached");
            foreach (string b in bad.Distinct()) Debug.Log("[Test] keyboard: " + b);
            Assert.IsEmpty(bad, string.Join("\n", bad.Distinct().Take(60)));
            Assert.Greater(reached, 100);
        }

        static bool InMenu(VisualElement e) {
            for (var x = e; x != null; x = x.hierarchy.parent) if (x.name == "Tk Menu") return true;
            return false;
        }

        static IEnumerator FocusOn(Component shell, string name) {
            for (int i = 0; i < 200 && FocusName(shell) != name; i++) Command(shell, "focus next");
            Assert.AreEqual(name, FocusName(shell), "Tab does not reach " + name);
            yield return Frames(3);
        }

        [UnityTest]
        public IEnumerator TheRingIsOnTheControl() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            foreach (var screen in AccessScreens) {
                yield return Resize(shell, screen.w, screen.h, screen.touch);
                Command(shell, "panel none");
                Command(shell, "focus clear");
                yield return Frames(4);
                Assert.IsNull(Shown(shell, "Tk Focus Ring"), "no ring before the first Tab");
                for (int i = 0; i < 12; i++) {
                    Command(shell, "focus next");
                    yield return Frames(3);
                    var ring = Shown(shell, "Tk Focus Ring");
                    Assert.IsNotNull(ring, "the ring of " + FocusName(shell));
                    Rect r = ring.worldBound;
                    Assert.GreaterOrEqual(r.xMin, 0f); Assert.GreaterOrEqual(r.yMin, 0f);
                    Assert.LessOrEqual(r.xMax, screen.w + 0.5f); Assert.LessOrEqual(r.yMax, screen.h + 0.5f);
                    if (Get(shell, "focused") is VisualElement e) {
                        Assert.IsTrue(r.Contains(e.worldBound.center), "the ring is on " + e.name);
                        Assert.GreaterOrEqual(r.width, Mathf.Min(e.worldBound.width, screen.w - 4f) - 0.5f, e.name);
                    }
                }
                Command(shell, "focus clear");
                yield return Frames(3);
                Assert.IsNull(Shown(shell, "Tk Focus Ring"));
            }
        }

        [UnityTest]
        public IEnumerator TheFocusGoesIntoAPanelAndBack() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            yield return FocusOn(shell, "Tk Export");
            Command(shell, "panel export");
            yield return Seconds(0.5f);
            var popover = Shown(shell, "Tk Export Popover");
            var inside = (VisualElement)Get(shell, "focused");
            Assert.IsTrue(popover != null && inside != null && popover.Contains(inside), "the focus is in the export panel, not on " + FocusName(shell));
            Command(shell, "panel none");
            yield return Seconds(0.3f);
            Assert.AreEqual("Tk Export", FocusName(shell), "back on the button that opened it");

            // The settings on Enter; the size of the text with Enter on the stepper.
            Command(shell, "focus clear");
            yield return FocusOn(shell, "Tk Settings Button");
            Command(shell, "focus press");
            yield return Seconds(0.5f);
            Assert.AreEqual("Settings", Get(shell, "Panel").ToString());
            // A language change builds all controls again: the focus stays on the row.
            yield return FocusOn(shell, "Tk Language ca");
            Command(shell, "focus press");
            yield return Seconds(0.5f);
            Assert.AreEqual("ca", PlayerPrefs.GetString(YAFE.Localization.Loc.PrefKey));
            Assert.AreEqual("Tk Language ca", FocusName(shell), "the focus is on the new row");
            ResetLanguage();
        }

        // A row of the menu "More" opens the settings: the focus goes into them, not back to "More".
        [UnityTest]
        public IEnumerator TheFocusGoesIntoAPanelThatAMenuOpened() {
            Component shell = null;
            try {
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 393f, 852f, true);
                var more = (VisualElement)Get(shell, "moreButton");
                yield return FocusOn(shell, more.name);
                Command(shell, "focus press");
                yield return Seconds(0.4f);
                Assert.IsTrue((bool)Get(shell, "menuOpen"));
                for (int i = 0; i < 12 && !FocusName(shell).EndsWith("Settings"); i++) Command(shell, "focus down");
                Command(shell, "focus press");
                yield return Seconds(0.6f);
                Assert.AreEqual("Settings", Get(shell, "Panel").ToString());
                var sheet = (VisualElement)Get(shell, "sheet");
                Assert.IsTrue(sheet.Contains((VisualElement)Get(shell, "focused")), "the focus is in the settings, not on " + FocusName(shell));
                Command(shell, "panel none");
                yield return Seconds(0.4f);
                Assert.AreEqual(more.name, FocusName(shell), "back on the button of the menu");

                // The same for the screen reader; and a closed menu gives the focus back to its row.
                Command(shell, "focus clear");
                Command(shell, "voice 1");
                yield return Seconds(0.4f);
                shell.GetType().GetField("voiceFocus", Any).SetValue(shell, more.name);
                Command(shell, "menu more");
                yield return Seconds(0.5f);
                Command(shell, "menu none");
                yield return Seconds(0.5f);
                Assert.AreEqual(more.name, Get(shell, "voiceFocus"), "back on the button of the menu");
                Command(shell, "menu more");
                yield return Seconds(0.5f);
                Command(shell, "menu none");
                Command(shell, "panel settings");
                yield return Seconds(0.8f);
                Assert.AreNotEqual(more.name, Get(shell, "voiceFocus"), "the screen reader is in the settings");
            } finally { if (shell != null) Command(shell, "voice 0"); }
        }

        // A phone sends a tap to the middle of the node of a view: that place is never a panel.
        [UnityTest]
        public IEnumerator TheNodeOfAViewIsFreeOfPanels([ValueSource(nameof(AccessPages))] string page) {
            Component shell = null;
            try {
                yield return OpenShell(s => shell = s);
                if (page != "Gpu2D") { Command(shell, "page " + page); yield return Seconds(1f); }
                Command(shell, "voice 1");
                var screens = AccessScreens.Append(new TestScreen("tablet", 1180f, 820f, true));
                foreach (var screen in screens) {
                    yield return Resize(shell, screen.w, screen.h, screen.touch);
                    foreach (string mode in page == "Gpu3D" ? new[] { "" } : new[] { "Mandelbrot", "Both" }) {
                        if (mode.Length > 0) Command(shell, "mode " + mode);
                        foreach (string panel in new[] { "none", "settings", "help", "export", "options View" }) {
                            Command(shell, "panel " + panel);
                            yield return Seconds(0.5f);
                            CallShell(shell, "DumpVoice");
                            int views = 0;
                            foreach (object item in (IEnumerable)Get(shell, "voiceItems")) {
                                if (item.GetType().GetField("e").GetValue(item) != null) continue;
                                views++;
                                var r = (Rect)CallShell(shell, "FreeCell", item.GetType().GetField("view").GetValue(item));
                                Assert.IsFalse((bool)CallShell(shell, "ControlAt", r.center), screen.name + ", " + mode + ", " + panel);
                            }
                            if (panel == "none") Assert.Greater(views, 0, screen.name + ", " + mode);
                        }
                    }
                }
            } finally { if (shell != null) Command(shell, "voice 0"); }
        }

        [UnityTest]
        public IEnumerator TheArrowsMoveTheViewAndTheSlider() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            yield return FocusOn(shell, "view Mandelbrot");
            var before = Window(shell, true);
            Command(shell, "focus right");
            yield return Frames(3);
            var moved = Window(shell, true);
            Assert.Greater(moved.x, before.x, "the view goes to the right");
            Command(shell, "focus up");
            yield return Frames(3);
            Assert.Greater(Window(shell, true).y, moved.y, "the view goes up");

            Command(shell, "panel options View");
            yield return Seconds(0.5f);
            var slider = Root(shell).Query<VisualElement>(className: "tk-track").ToList().First(t => (bool)CallShell(shell, "IsShown", t) && !IsDisabled(t));
            yield return FocusOn(shell, slider.name);
            var row = slider.hierarchy.parent;
            while (row.GetType().Name != "TkSlider") row = row.hierarchy.parent;
            float v = (float)row.GetType().GetProperty("Value").GetValue(row);
            string way = v >= (float)row.GetType().GetProperty("Max").GetValue(row) ? "left" : "right";
            Command(shell, "focus " + way);
            yield return Frames(3);
            float after = (float)row.GetType().GetProperty("Value").GetValue(row);
            Assert.AreNotEqual(v, after, "an arrow changes " + slider.name);
            Assert.AreEqual(slider.name, FocusName(shell), "the focus stays on the slider");
        }

        // The centre of a 2D view.
        static Vector2 Window(Component shell, bool mandelbrot) {
            var g = CallShell(shell, "Gesture", mandelbrot);
            var target = g.GetType().GetProperty("Target", Any).GetValue(g);
            var w = target.GetType().GetInterfaces().First(i => i.Name == "IFractalViewTarget").GetMethod("GetWindow").Invoke(target, null);
            return new Vector2(Convert.ToSingle(w.GetType().GetField("cx").GetValue(w)), Convert.ToSingle(w.GetType().GetField("cy").GetValue(w)));
        }

        // ---- contrast ----

        static float Channel(float c) { return c <= 0.03928f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f); }
        static float Luminance(Color c) { return 0.2126f * Channel(c.r) + 0.7152f * Channel(c.g) + 0.0722f * Channel(c.b); }
        static float Contrast(Color a, Color b) {
            float x = Luminance(a), y = Luminance(b);
            return (Mathf.Max(x, y) + 0.05f) / (Mathf.Min(x, y) + 0.05f);
        }

        static Color Over(Color top, Color under) {
            return new Color(top.r * top.a + under.r * (1f - top.a), top.g * top.a + under.g * (1f - top.a), top.b * top.a + under.b * (1f - top.a), 1f);
        }

        // The colour behind an element: the backgrounds of its parents over a fractal of one colour.
        static Color Behind(VisualElement e, Color fractal) {
            var fills = new List<Color>();
            for (var x = e; x != null; x = x.hierarchy.parent) {
                Color b = x.resolvedStyle.backgroundColor;
                if (b.a > 0f) fills.Add(b);
                if (b.a >= 1f) break;
            }
            Color c = fractal;
            for (int i = fills.Count - 1; i >= 0; i--) c = Over(fills[i], c);
            return c;
        }

        static float WorstContrast(VisualElement e, Color ink) {
            float worst = float.MaxValue;
            // A fractal has every colour. The backgrounds are dark, the inks light: white and black are the two ends.
            foreach (Color fractal in new[] { Color.white, Color.black }) {
                Color back = Behind(e, fractal);
                worst = Mathf.Min(worst, Contrast(Over(ink, back), back));
            }
            return worst;
        }

        static readonly Regex ColourTag = new Regex("<color=(#[0-9A-Fa-f]{6,8})>");

        [UnityTest]
        public IEnumerator EveryTextHasContrast([ValueSource(nameof(AccessPages))] string page) {
            Component shell = null;
            var bad = new HashSet<string>();
            float minText = float.MaxValue, minIcon = float.MaxValue;
            string minTextAt = "", minIconAt = "";
            int texts = 0, icons = 0;
            yield return OpenShell(s => shell = s);
            if (page != "Gpu2D") { Command(shell, "page " + page); yield return Seconds(1f); }
            foreach (var screen in AccessScreens) {
                yield return Resize(shell, screen.w, screen.h, screen.touch);
                foreach (string panel in LanguagePanels) {
                    yield return OpenPanel(shell, panel);
                    Command(shell, "focus next");
                    yield return Frames(3);
                    foreach (var l in ShownLabels(shell)) {
                        if (IsDisabled(l)) continue;   // WCAG 1.4.3: a control that is not active is exempt
                        var inks = new List<Color>();
                        foreach (Match m in ColourTag.Matches(l.text)) if (ColorUtility.TryParseHtmlString(m.Groups[1].Value, out Color c)) inks.Add(c);
                        inks.Add(l.resolvedStyle.color);
                        foreach (Color ink in inks) {
                            float ratio = WorstContrast(l, ink);
                            texts++;
                            if (ratio < minText) { minText = ratio; minTextAt = screen.name + ", " + panel + ": '" + l.text + "'"; }
                            if (ratio < 4.5f) bad.Add(screen.name + ", " + panel + ": text '" + l.text + "' " + ratio.ToString("0.00"));
                        }
                    }
                    Root(shell).Query<VisualElement>(className: "tk-icon").ForEach(e => {
                        if (!(bool)CallShell(shell, "IsShown", e) || IsDisabled(e)) return;
                        float ratio = WorstContrast(e, e.resolvedStyle.unityBackgroundImageTintColor);
                        icons++;
                        if (ratio < minIcon) { minIcon = ratio; minIconAt = screen.name + ", " + panel + ": " + e.hierarchy.parent.name; }
                        if (ratio < 3f) bad.Add(screen.name + ", " + panel + ": icon in " + e.hierarchy.parent.name + " " + ratio.ToString("0.00"));
                    });
                }
            }
            Debug.Log("[Test] contrast " + page + ": " + texts + " texts, lowest " + minText.ToString("0.00") + " (" + minTextAt + "); " + icons + " icons, lowest " + minIcon.ToString("0.00") + " (" + minIconAt + ")");
            foreach (string b in bad) Debug.Log("[Test] contrast: " + b);
            Assert.Greater(texts, 200);
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(60)));
        }

        // The ring: its accent line against its own dark edges, and one of the two against every grey of a fractal.
        [UnityTest]
        public IEnumerator TheRingShowsOnEveryColour() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "focus next");
            yield return Frames(3);
            var ring = Shown(shell, "Tk Focus Ring");
            Color line = ring.resolvedStyle.borderTopColor, edge = ring.Q("Edge").resolvedStyle.borderTopColor;
            Assert.GreaterOrEqual(Contrast(line, edge), 3f);
            for (int g = 0; g <= 255; g++) {
                var c = new Color(g / 255f, g / 255f, g / 255f);
                Assert.GreaterOrEqual(Mathf.Max(Contrast(line, c), Contrast(edge, c)), 3f, "grey " + g);
            }
        }

        static void PressControl(Component shell, string name) {
            var e = Shown(shell, name);
            Assert.IsNotNull(e, name + " is not shown");
            AppType("YAFE.UI.Toolkit.Tk").GetMethod("Press", AnyStatic).Invoke(null, new object[] { e });
        }

        // ---- text size ----

        [UnityTest]
        public IEnumerator TheTextSizeMakesEverythingLarger() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "panel settings");
            yield return Seconds(0.3f);
            float scale = (float)Get(shell, "Scale");
            for (int i = 0; i < 3; i++) { PressControl(shell, "Tk Settings Text Size Plus"); yield return Frames(6); }
            Assert.AreEqual(scale * 1.35f, (float)Get(shell, "Scale"), 0.01f, "three steps: 135 %");
            Assert.AreEqual(1280f / 1.35f, ((Vector2)Get(shell, "ScreenPt")).x, 0.5f);
            Assert.AreEqual("Settings", Get(shell, "Panel").ToString(), "the panel stays open");
            Command(shell, "textsize 200");
            yield return Resize(shell, 393f, 852f, true);
            Assert.AreEqual(393f / 1.2f, ((Vector2)Get(shell, "ScreenPt")).x, 0.5f, "a phone keeps 320 points");
            Command(shell, "textsize system");
            yield return Frames(4);
            Assert.AreEqual(393f, ((Vector2)Get(shell, "ScreenPt")).x, 0.5f);
        }

        // Tab goes on from a field that was clicked, and from a button that reached its limit.
        [UnityTest]
        public IEnumerator TabGoesOnFromAField_AndFromAButtonAtItsLimit() {
            Component shell = null;
            try {
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                Command(shell, "panel options View");
                yield return Frames(6);
                Command(shell, "focus clear");
                var field = Root(shell).Query<TextField>().ToList().First(f => (bool)CallShell(shell, "IsShown", f));
                field.Focus();   // what a click does
                yield return Frames(2);
                Command(shell, "focus next");
                string name = FocusName(shell);
                Assert.AreNotEqual(field.name, name);
                Command(shell, "focus prev");
                Assert.AreEqual(field.name, FocusName(shell), "the stop after the field was next to it: " + name);

                Command(shell, "panel settings");
                Command(shell, "textsize 175");
                yield return Frames(8);
                for (int i = 0; i < 40 && FocusName(shell) != "Tk Settings Text Size Plus"; i++) Command(shell, "focus next");
                Command(shell, "focus press");   // 200 %: the button is off now
                yield return Seconds(0.5f);
                Assert.AreEqual("Tk Settings Text Size Plus", FocusName(shell));
                Command(shell, "focus prev");
                Assert.AreEqual("Tk Settings Text Size Minus", FocusName(shell));
            } finally { if (shell != null) Command(shell, "textsize system"); }
        }

        // ---- screen reader ----

        [UnityTest]
        public IEnumerator TheScreenReaderGetsEveryControl([ValueSource(nameof(AccessPages))] string page) {
            Component shell = null;
            var bad = new HashSet<string>();
            try {
                YAFE.Localization.Loc.Pseudo = true;   // a name without marks is not in the table (or is an element name)
                yield return OpenShell(s => shell = s);
                if (page != "Gpu2D") { Command(shell, "page " + page); yield return Seconds(1f); }
                Assert.AreEqual(0, (int)Get(shell, "VoiceNodeCount"), "no nodes without a screen reader");
                Command(shell, "voice 1");
                foreach (var screen in AccessScreens) {
                    yield return Resize(shell, screen.w, screen.h, screen.touch);
                    foreach (string panel in LanguagePanels) {
                        yield return OpenPanel(shell, panel);
                        yield return Seconds(0.3f);
                        CallShell(shell, "DumpVoice");   // now, not at the next quarter of a second
                        var nodes = ((IEnumerable)Get(shell, "voiceNodes")).Cast<UnityEngine.Accessibility.AccessibilityNode>().ToList();
                        Assert.Greater(nodes.Count, 2, panel);
                        foreach (var n in nodes) {
                            if (string.IsNullOrWhiteSpace(n.label)) { bad.Add(panel + ": no name, " + n.role); continue; }
                            CheckLocalised(n.label, bad, page + " " + panel + " " + n.role);
                            if (n.frame.width < 1f || n.frame.height < 1f) bad.Add(panel + ": no frame, " + n.label);
                        }
                        var items = ((IEnumerable)Get(shell, "voiceItems")).Cast<object>().Select(i => i.GetType().GetField("e").GetValue(i) as VisualElement).Where(e => e != null).ToList();
                        foreach (var t in PointerTargets(shell)) if (!items.Contains(t) && t.name != "Tk Palette Bar") bad.Add(screen.name + ", " + panel + ": no node for " + t.name);
                        foreach (var n in nodes) if ((n.label + n.value).Contains(YAFE.Localization.Loc.T("fps"))) bad.Add(panel + ": a value that changes all the time, " + n.label);
                        // Each text on the screen is a node or a part of one.
                        string all = string.Join("\n", nodes.Select(n => n.label + "\n" + n.value));
                        var toast = Root(shell).Q("Tk Toast");
                        Root(shell).Query<Label>().ForEach(l => {
                            string text = Regex.Replace(l.text ?? "", "<[^<>]+>", "").Trim();
                            if (text.Length == 0 || toast.Contains(l) || l == Get(shell, "readoutLabel") || l == Get(shell, "statusLabel") || l.parent.name == "Tk Focus Tip" || !(bool)CallShell(shell, "IsShown", l)) return;
                            var top = Root(shell).panel.Pick(l.worldBound.center);
                            if (top != null && !top.Contains(l)) return;   // under a panel
                            if (!all.Contains(text)) bad.Add(screen.name + ", " + panel + ": no node for the text " + text);
                        });
                    }
                }
                foreach (string b in bad) Debug.Log("[Test] screen reader: " + b);
                Assert.IsEmpty(bad, string.Join("\n", bad.Take(60)));
            } finally {
                if (shell != null) Command(shell, "voice 0");
                ResetLanguage();
            }
        }

        [UnityTest]
        public IEnumerator TheScreenReaderActs() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            try {
                Command(shell, "voice 1");
                yield return Seconds(0.4f);
                Assert.IsTrue((bool)CallShell(shell, "VoicePress", VoiceIndex(shell, "Tk Tab Colour")));
                yield return Seconds(0.6f);
                Assert.AreEqual("Options", Get(shell, "Panel").ToString());
                Assert.AreEqual("Colour", Get(shell, "Tab").ToString());
                var before = Half(shell);
                CallShell(shell, "VoiceAdjust", VoiceIndex(shell, "view Mandelbrot"), 1);
                yield return Frames(3);
                Assert.Less(Half(shell), before, "swipe up on the view: closer");
                Assert.AreEqual("", FocusName(shell), "the screen reader leaves no keyboard focus");
            } finally {
                Command(shell, "voice 0");
            }
            yield return Seconds(0.4f);
            Assert.AreEqual(0, (int)Get(shell, "VoiceNodeCount"));
        }

        // A menu is alone for the screen reader, so it has its own way out, and so has a panel.
        [UnityTest]
        public IEnumerator TheScreenReaderLeavesAMenuAndAPanel() {
            Component shell = null;
            try {
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 393f, 852f, true);
                Command(shell, "voice 1");
                Command(shell, "menu more");
                yield return Seconds(0.4f);
                Assert.IsTrue((bool)Get(shell, "menuOpen"));
                Assert.IsTrue((bool)CallShell(shell, "VoicePress", VoiceIndex(shell, "close menu")));
                yield return Seconds(0.4f);
                Assert.IsFalse((bool)Get(shell, "menuOpen"));
                Command(shell, "menu more");
                yield return Seconds(0.4f);
                Assert.IsTrue((bool)CallShell(shell, "VoiceDismiss"));
                Assert.IsFalse((bool)Get(shell, "menuOpen"));
                Command(shell, "panel settings");
                yield return Seconds(0.4f);
                Assert.IsTrue((bool)CallShell(shell, "VoiceDismiss"));
                Assert.AreEqual("None", Get(shell, "Panel").ToString());
                Assert.IsFalse((bool)CallShell(shell, "VoiceDismiss"), "nothing to close");
            } finally { if (shell != null) Command(shell, "voice 0"); }
        }

        static int VoiceIndex(Component shell, string key) {
            int i = 0;
            foreach (object item in (IEnumerable)Get(shell, "voiceItems")) {
                if ((string)item.GetType().GetField("key").GetValue(item) == key) return i;
                i++;
            }
            Assert.Fail("no node " + key);
            return -1;
        }

        static double Half(Component shell) {
            var g = CallShell(shell, "Gesture", true);
            var target = g.GetType().GetProperty("Target", Any).GetValue(g);
            var w = target.GetType().GetInterfaces().First(i => i.Name == "IFractalViewTarget").GetMethod("GetWindow").Invoke(target, null);
            return Convert.ToDouble(w.GetType().GetField("hx").GetValue(w));
        }
    }
}
