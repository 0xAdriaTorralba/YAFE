using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using YAFE.Localization;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // The languages of the shell (docs/design/LANGUAGES.md): every text comes from the table, every text fits in Catalan,
    // Spanish and English on every screen size, and a change of the language keeps the place of the user.
    public partial class ToolkitShellPlayModeTests {

        struct TestScreen {
            public string name;
            public float w, h;
            public bool touch;
            public int textSize;   // percent
            public TestScreen(string name, float w, float h, bool touch, int textSize = 100) { this.name = name; this.w = w; this.h = h; this.touch = touch; this.textSize = textSize; }
        }

        static readonly TestScreen[] LanguageScreens = {
            new TestScreen("small phone", 320f, 568f, true),
            new TestScreen("phone", 393f, 852f, true),
            new TestScreen("phone landscape", 852f, 393f, true),
            new TestScreen("tablet portrait", 744f, 1133f, true),
            new TestScreen("tablet", 1180f, 820f, true),
            new TestScreen("desktop", 1280f, 800f, false),
            new TestScreen("desktop, text 150 %", 1280f, 800f, false, 150),
            new TestScreen("desktop, text 200 %", 1280f, 800f, false, 200),
        };

        static readonly string[] LanguagePanels = {
            "panel none", "panel options View", "panel options Colour", "panel options Compute", "panel library Saved", "panel library Gallery",
            "panel library Palettes", "panel palette", "panel export", "panel help", "panel settings", "welcome 1", "menu more",
        };

        static void ResetLanguage() {
            PlayerPrefs.DeleteKey(Loc.PrefKey);
            ShellTextSize.Choice = null;
            Loc.SimulatedSystem = Language.English;
            Loc.Pseudo = false;
            Loc.Reload();
            Loc.ClearMissing();
        }

        static VisualElement Root(Component shell) { return (VisualElement)Get(shell, "root"); }

        static List<Label> ShownLabels(Component shell) {
            var shown = ShellType().GetMethod("IsShown", AnyStatic);
            var list = new List<Label>();
            Root(shell).Query<Label>().ForEach(l => {
                if (!string.IsNullOrEmpty(l.text) && (bool)shown.Invoke(null, new object[] { l })) list.Add(l);
            });
            return list;
        }

        static IEnumerator OpenPanel(Component shell, string command) {
            Command(shell, "menu none");
            Command(shell, "panel none");
            if (command != "panel none") Command(shell, command);
            // The width of a text does not follow the transition of the sheet, so there is no wait for it.
            yield return Frames(4);
        }

        // ---- every text fits ----

        // The pixels per point are fixed: Screen.dpi is that of the display of the machine, and it changes with the
        // resolution that the user chooses (local issue 56: 303 dpi in most runs and about 254 dpi in some).
        [UnityTest]
        public IEnumerator EveryTextFits([Values("ca", "es", "en")] string code, [Values("Gpu2D", "Cpu2D", "Gpu3D")] string page) {
            yield return CheckEveryText(code, page, 320f);
        }

        // The layout puts the edges of a label on whole pixels, so its width changes by a part of a point with the
        // density of the display. A line break at that place must not give a line more than the label has. The
        // densities: a display at 1x, zooms of a browser, two of a MacBook Pro (254 dpi and 303 dpi, and 255 dpi, which
        // had a text that did not fit), Android at 2.625x and an iPhone at 3x.
        [UnityTest]
        public IEnumerator EveryTextFitsAtEachDensity([Values("ca", "es", "en")] string code, [Values(160f, 176f, 200f, 240f, 254f, 255f, 303f, 420f, 480f)] float dpi) {
            yield return CheckEveryText(code, "Gpu2D", dpi);
        }

        // A label that got the height of its lines gives it back when the font gets smaller (a pointer has a smaller font
        // than a touch screen): no blank line stays.
        [UnityTest]
        public IEnumerator AKeptHeight_GoesAwayWithASmallerFont() {
            Component shell = null;
            try {
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedDpi", (float?)320f);
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", (bool?)true);
                SetStatic(ShellType(), "SimulatedScreenPt", (Vector2?)new Vector2(1280f, 800f));
                yield return OpenShell(s => shell = s);
                // A label of the test: the shell builds most of its labels again, or gives them another text.
                var tk = AppType("YAFE.UI.Toolkit.Tk");
                var label = (Label)tk.GetMethod("Text", AnyStatic).Invoke(null, new object[] { "short", new[] { "tk-wline" } });
                label.style.position = Position.Absolute;
                label.style.width = 300f;
                Root(shell).Add(label);
                yield return Frames(4);
                label.text = string.Join(" ", Enumerable.Repeat("the point under the finger", 20));
                yield return Frames(4);
                float before = label.layout.height;
                Assert.Greater(label.style.minHeight.value.value, 0f, "the label did not keep a height: the test checks nothing");
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", (bool?)false);
                yield return Frames(6);
                float need = (float)tk.GetMethod("LinesHeight", AnyStatic).Invoke(null, new object[] { label });
                Assert.Less(need, before - 1f, "the smaller font needs less height");
                Assert.AreEqual(need, label.contentRect.height, 1.5f, "height of the label");
            } finally {
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedDpi", null);
            }
        }

        // The content of a closed panel is not in the tree, so ForgetKeptHeights does not reach its labels (local issue 62).
        // They give the height back when the panel opens again: Unity sends a GeometryChangedEvent to an element that comes
        // back to the tree, also when its size is the same, and KeepEveryLine runs.
        [UnityTest]
        public IEnumerator AKeptHeight_GoesAwayInAPanelThatWasClosed() {
            Component shell = null;
            try {
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedDpi", (float?)320f);
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", (bool?)true);
                SetStatic(ShellType(), "SimulatedScreenPt", (Vector2?)new Vector2(1280f, 800f));
                yield return OpenShell(s => shell = s);
                Command(shell, "panel settings");
                yield return Frames(4);
                var tk = AppType("YAFE.UI.Toolkit.Tk");
                var label = (Label)tk.GetMethod("Text", AnyStatic).Invoke(null, new object[] { "short", new[] { "tk-wline" } });
                label.style.position = Position.Absolute;
                label.style.width = 300f;
                ((VisualElement)Get(shell, "settingsScroll")).Add(label);
                yield return Frames(4);
                label.text = string.Join(" ", Enumerable.Repeat("the point under the finger", 20));
                yield return Frames(4);
                float before = label.layout.height;
                Assert.Greater(label.style.minHeight.value.value, 0f, "the label did not keep a height: the test checks nothing");
                Command(shell, "panel none");
                yield return Frames(4);
                Assert.IsNull(label.panel, "the closed panel is in the tree: the test checks nothing");
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", (bool?)false);
                yield return Frames(6);
                Command(shell, "panel settings");
                yield return Frames(6);
                Assert.IsNotNull(label.panel, "the panel is open again");
                float need = (float)tk.GetMethod("LinesHeight", AnyStatic).Invoke(null, new object[] { label });
                Assert.Less(need, before - 1f, "the smaller font needs less height");
                Assert.AreEqual(need, label.contentRect.height, 1.5f, "height of the label");
            } finally {
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedDpi", null);
            }
        }

        static IEnumerator CheckEveryText(string code, string page, float dpi) {
            var problem = ShellType().GetMethod("TextProblem", AnyStatic);
            var bad = new List<string>();
            int checkedTexts = 0;
            Component shell = null;
            try {
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedDpi", (float?)dpi);
                Loc.Choice = Loc.FromCode(code);
                yield return OpenShell(s => shell = s);
                Loc.ClearMissing();
                if (page != "Gpu2D") { Command(shell, "page " + page); yield return Seconds(1f); }
                foreach (var screen in LanguageScreens) {
                    SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedTouch", (bool?)screen.touch);
                    SetStatic(ShellType(), "SimulatedScreenPt", (Vector2?)new Vector2(screen.w, screen.h));
                    Command(shell, "textsize " + (screen.textSize == 100 ? "system" : screen.textSize.ToString()));
                    Command(shell, "sidebar 0");
                    yield return Frames(6);
                    var rect = new Rect(0f, 0f, screen.w * 100f / screen.textSize, screen.h * 100f / screen.textSize);
                    foreach (string panel in LanguagePanels) {
                        yield return OpenPanel(shell, panel);
                        foreach (var l in ShownLabels(shell)) {
                            checkedTexts++;
                            if (l.style.minHeight.value.value > 0f) Debug.Log("[Test] " + dpi + " dpi, " + screen.name + ", " + panel + ": got the height of its lines: " + l.text);
                            if (problem.Invoke(null, new object[] { l, rect }) is string why) bad.Add(screen.name + ", " + panel + ": '" + l.text + "' " + why);
                        }
                        string over = IslandsOverlap(shell);
                        if (over != null) bad.Add(screen.name + ", " + panel + ": " + over);
                    }
                }
                Debug.Log("[Test] " + code + " " + page + " " + dpi + " dpi: " + checkedTexts + " texts checked");
                Assert.Greater(checkedTexts, 500);
                foreach (string b in bad.Distinct()) Debug.Log("[Test] does not fit: " + b);
                Assert.IsEmpty(bad, string.Join("\n", bad.Distinct().Take(60)));
                CollectionAssert.IsEmpty(Loc.Missing, "texts that are not in the table");
            } finally {
                SetStatic(AppType("YAFE.UI.ResponsiveCanvas"), "SimulatedDpi", null);
                ResetLanguage();
            }
        }

        static string IslandsOverlap(Component shell) {
            var islands = new[] { "Tk Island Left", "Tk Island Right", "Tk Mode Island", "Tk Readout Chip" }.Select(n => Shown(shell, n)).Where(e => e != null).ToList();
            for (int i = 0; i < islands.Count; i++)
                for (int k = i + 1; k < islands.Count; k++)
                    if (islands[i].worldBound.Overlaps(islands[k].worldBound)) return islands[i].name + " is over " + islands[k].name;
            return null;
        }

        // ---- every text comes from the table ----

        // Text that is the same in every language: names, units, formulas, keys.
        static readonly Regex SameEverywhere = new Regex(@"^(YAFE|Mandelbrot|Julia|CPU|GPU|Web Workers|Català|Español|English|Esc|Tab|PNG|JPG|Shift|Buddhabrot)$");

        [UnityTest]
        public IEnumerator EveryTextIsLocalised() {
            var bad = new HashSet<string>();
            Component shell = null;
            try {
                Loc.Pseudo = true;
                yield return OpenShell(s => shell = s);
                foreach (string page in new[] { "Gpu2D", "Cpu2D", "Gpu3D" }) {
                    Command(shell, "page " + page);
                    yield return Seconds(1f);
                    foreach (var screen in new[] { LanguageScreens[1], LanguageScreens[5] }) {
                        yield return Resize(shell, screen.w, screen.h, screen.touch);
                        foreach (string panel in LanguagePanels) {
                            yield return OpenPanel(shell, panel);
                            foreach (var l in ShownLabels(shell)) CheckLocalised(l.text, bad, page + " " + panel);
                            Root(shell).Query<VisualElement>().ForEach(e => {
                                if (!string.IsNullOrEmpty(e.tooltip)) CheckLocalised(e.tooltip, bad, "tooltip");
                            });
                        }
                    }
                }
                Assert.IsEmpty(bad, string.Join("\n", bad));
            } finally {
                ResetLanguage();
            }
        }

        // Words out of the marks ‹...› did not come from Loc.T.
        static void CheckLocalised(string text, HashSet<string> bad, string where) {
            string rest = Regex.Replace(text, "<[^>]+>", " ");
            // The marks can be inside each other: "‹Saved '‹Fire›'.›".
            for (string before = null; before != rest;) { before = rest; rest = Regex.Replace(rest, "‹[^‹›]*›", " "); }
            foreach (Match word in Regex.Matches(rest, @"[\p{L}]{3,}(?: Workers)?")) {
                if (!SameEverywhere.IsMatch(word.Value)) { bad.Add(where + ": '" + text + "'"); return; }
            }
        }

        // ---- the selector ----

        [UnityTest]
        public IEnumerator TheSettingsChangeTheLanguage() {
            Component shell = null;
            try {
                ResetLanguage();
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 393f, 852f, true);
                Command(shell, "panel settings");
                yield return Seconds(0.5f);
                foreach (string row in new[] { "system", "ca", "es", "en" })
                    Assert.GreaterOrEqual(Bounds(shell, "Tk Language " + row).height, 44f, row);
                Assert.AreEqual(1, Shown(shell, "Tk Language system").Q("Check").childCount, "no choice yet: the language of the device");

                Command(shell, "language ca");
                yield return Seconds(0.5f);
                Assert.AreEqual("ca", PlayerPrefs.GetString(Loc.PrefKey), "the choice is saved");
                Assert.AreEqual("Settings", Get(shell, "Panel").ToString(), "the panel stays open");
                Assert.AreEqual(1, Shown(shell, "Tk Language ca").Q("Check").childCount, "the check moves");
                Assert.AreEqual(0, Shown(shell, "Tk Language system").Q("Check").childCount);
                Assert.IsTrue(ShownLabels(shell).Any(l => l.text == "Configuració"), "the title is in Catalan");

                Command(shell, "panel options Colour");
                yield return Seconds(0.5f);
                Command(shell, "language es");
                yield return Seconds(0.5f);
                Assert.AreEqual("Options", Get(shell, "Panel").ToString());
                Assert.AreEqual("Colour", Get(shell, "Tab").ToString(), "the section stays");
                Assert.IsTrue(ShownLabels(shell).Any(l => l.text == "Editar paletas"), "the rows are in Spanish");
                Assert.AreEqual("Gpu2D", OptionsPage(shell));

                Command(shell, "language system");
                yield return Seconds(0.5f);
                Assert.IsFalse(PlayerPrefs.HasKey(Loc.PrefKey), "no choice: nothing saved");
                Assert.AreEqual(Language.English, Loc.Current);
            } finally {
                ResetLanguage();
            }
        }
    }
}
