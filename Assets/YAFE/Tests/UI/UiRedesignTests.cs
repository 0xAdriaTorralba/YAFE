using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.UI;

namespace YAFE.Tests.UI {

    // Pure logic of the UI redesign ([41]): contrast math, the status readout text, the shortcut table, the option
    // groups and the line icons. The token pairs themselves are checked in PlayMode (UIStyle lives in Assembly-CSharp).
    public class UiRedesignTests {

        // ---- ColorMath ----

        [Test]
        public void ContrastOfBlackAndWhiteIs21AndOfEqualColoursIs1() {
            Assert.AreEqual(21f, ColorMath.Contrast(Color.white, Color.black), 0.01f);
            Assert.AreEqual(21f, ColorMath.Contrast(Color.black, Color.white), 0.01f);
            Assert.AreEqual(1f, ColorMath.Contrast(ColorMath.Hex(0x1C2B5A), ColorMath.Hex(0x1C2B5A)), 0.001f);
        }

        [Test]
        public void ContrastMatchesKnownWcagValues() {
            // #767676 on white is the classic 4.54:1 grey.
            Assert.AreEqual(4.54f, ColorMath.Contrast(ColorMath.Hex(0x767676), Color.white), 0.01f);
            // The brand navy under the primary text: measured 12.50 in DESIGN.md.
            Assert.AreEqual(12.50f, ColorMath.Contrast(ColorMath.Hex(0xF3F5FC), ColorMath.Hex(0x1C2B5A)), 0.02f);
        }

        [Test]
        public void TranslucentForegroundIsCompositedOverTheBackground() {
            var half = new Color(1f, 1f, 1f, 0.5f);
            var over = ColorMath.Over(half, Color.black);
            Assert.AreEqual(0.5f, over.r, 1e-4f);
            Assert.AreEqual(1f, over.a, 1e-4f);
            Assert.Less(ColorMath.Contrast(half, Color.black), ColorMath.Contrast(Color.white, Color.black));
        }

        [Test]
        public void HexRoundTrip() {
            var navy = ColorMath.Hex(0x1C2B5A);
            Assert.AreEqual(0x1C / 255f, navy.r, 1e-4f);
            Assert.AreEqual(0x2B / 255f, navy.g, 1e-4f);
            Assert.AreEqual(0x5A / 255f, navy.b, 1e-4f);
            StringAssert.AreEqualIgnoringCase("#1C2B5A", ColorMath.ToHex(navy));
        }

        // ---- StatusText ----

        [TestCase("2", "×1")]
        [TestCase("0.8", "×2.5")]
        [TestCase("0.0325", "×62")]
        [TestCase("0.000166666", "×12,000")]
        [TestCase("0.0000002", "×1.0e7")]
        [TestCase(" 0.5\u200B", "×4")]
        public void ZoomIsTheMagnificationOfTheStartView(string halfWidth, string expected) {
            Assert.AreEqual(expected, StatusText.Zoom(halfWidth));
        }

        [TestCase(0L, "")]
        [TestCase(-5L, "")]
        [TestCase(850L, "850 samples")]
        [TestCase(12_340L, "12.3 k samples")]
        [TestCase(999_499L, "999 k samples")]
        [TestCase(999_500L, "1.0 M samples")]
        [TestCase(45_800_000L, "45.8 M samples")]
        [TestCase(123_000_000L, "123 M samples")]
        [TestCase(1_200_000_000L, "1.2 G samples")]
        public void SamplesReadOut(long n, string expected) {
            Assert.AreEqual(expected, StatusText.Samples(n));
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("abc")]
        [TestCase("0")]
        [TestCase("-1")]
        public void ZoomOfANonPositiveOrInvalidFieldIsEmpty(string halfWidth) {
            Assert.AreEqual("", StatusText.Zoom(halfWidth));
        }

        [TestCase("Julia drawing corroutine finished successfully in 2.68s! (Web Workers x10, workers 2683 ms, first image after 0.49s)",
                  "Julia drawn in 2.68 s (Web Workers x10, workers 2683 ms, first image after 0.49s)")]
        [TestCase("Mandelbrot drawing corroutine finished successfully in 0.50s! ()", "Mandelbrot drawn in 0.50 s ()")]
        [TestCase("Mandelbrot drawing corroutine started.", "Drawing Mandelbrot")]
        [TestCase("Julia drawing corroutine stopped.", "Julia drawing stopped")]
        [TestCase("Opened the shared view.", "Opened the shared view.")]
        [TestCase("Julia drawing corroutine finished early", "Julia drawing corroutine finished early")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void MessageRewordsTheDrawingLinesOnly(string log, string expected) {
            Assert.AreEqual(expected, StatusText.Message(log));
        }

        [Test]
        public void FitKeepsEveryPartWhenThereIsRoom() {
            var parts = new[] { "Zoom ×62", "300 iterations", "Web Workers ×10", "Ready" };
            Assert.AreEqual("Zoom ×62  ·  300 iterations  ·  Web Workers ×10  ·  Ready",
                            StatusText.Fit(parts, new[] { 3, 2, 4, 1 }, s => s.Length, 1000f));
            Assert.AreEqual(StatusText.Fit(parts, null, null, 0f), StatusText.Fit(parts, null, s => s.Length, 0f));
        }

        [Test]
        public void FitDropsTheLeastImportantPartsFirst() {
            var parts = new[] { "A", "BB", "CCC" };
            var priority = new[] { 1, 3, 2 };
            // "A  ·  BB  ·  CCC" is 16 characters; without "BB" (priority 3) 9; then without "CCC" (2) 1.
            Assert.AreEqual("A  ·  BB  ·  CCC", StatusText.Fit(parts, priority, s => s.Length, 16f));
            Assert.AreEqual("A  ·  CCC", StatusText.Fit(parts, priority, s => s.Length, 10f));
            Assert.AreEqual("A", StatusText.Fit(parts, priority, s => s.Length, 3f));
            Assert.AreEqual("", StatusText.Fit(parts, priority, s => s.Length, 0.5f));
        }

        [Test]
        public void FitSkipsEmptyParts() {
            Assert.AreEqual("A  ·  C", StatusText.Fit(new[] { "A", "", "C", null }, null, null, 0f));
            Assert.AreEqual("", StatusText.Fit(null, null, null, 0f));
        }

        [Test]
        public void ReadoutAndBackendTexts() {
            Assert.AreEqual("300 iterations  ·  GPU  ·  11 fps", StatusText.Readout(300, "GPU", -1, 11.2f));
            Assert.AreEqual("300 iterations  ·  Main thread  ·  Rendering 64 %", StatusText.Readout(300, "Main thread", 64, 0f));
            Assert.AreEqual("Ready", StatusText.Readout(0, null, 100, 0f));
            Assert.AreEqual("Web Workers ×10", StatusText.CpuBackend(true, 10));
            Assert.AreEqual("Multi-thread", StatusText.CpuBackend(true, 0));
            Assert.AreEqual("Main thread", StatusText.CpuBackend(false, 10));
        }

        [Test]
        public void ParsersOfTheOriginalLabels() {
            Assert.AreEqual(11f, StatusText.ParseFps("88.7 ms (11 FPS)"), 1e-4f);
            Assert.AreEqual(0f, StatusText.ParseFps("no frame rate"));
            Assert.AreEqual(64, StatusText.ParsePercent("64%"));
            Assert.AreEqual(100, StatusText.ParsePercent("150"));
            Assert.AreEqual(-1, StatusText.ParsePercent("abc"));
            Assert.AreEqual(-1, StatusText.ParsePercent(""));
        }

        // ---- Shortcuts ----

        [Test]
        public void EveryActionHasOneKeyAndNoKeyIsUsedTwice() {
            var keys = new HashSet<KeyCode>();
            var actions = new HashSet<UiAction>();
            foreach (var e in Shortcuts.Table) {
                Assert.IsTrue(keys.Add(e.key), "key used twice: " + e.key);
                Assert.IsTrue(actions.Add(e.action), "action listed twice: " + e.action);
                Assert.IsNotEmpty(e.label, e.action + " has no label");
                Assert.IsNotEmpty(e.description, e.action + " has no description");
            }
            foreach (UiAction a in System.Enum.GetValues(typeof(UiAction))) {
                Assert.IsNotEmpty(Shortcuts.LabelFor(a), a + " has no shortcut");
            }
        }

        [Test]
        public void AppShortcutsNeverTakeAKeyOfTheFractalViews() {
            foreach (var e in Shortcuts.Table) {
                if (e.handledByViews) {
                    Assert.IsTrue(Shortcuts.IsViewKey(e.key), e.key + " is documented as a view key but is not one");
                    continue;
                }
                Assert.IsFalse(Shortcuts.IsViewKey(e.key), e.key + " (" + e.action + ") is also a key of the fractal views");
            }
        }

        [Test]
        public void ColourAndExportHaveShortcuts() {
            Assert.AreEqual("K", Shortcuts.LabelFor(UiAction.Colour));
            Assert.AreEqual("X", Shortcuts.LabelFor(UiAction.Export));
            Assert.AreEqual("Esc", Shortcuts.LabelFor(UiAction.Close));
        }

        // ---- OptionSections ----

        [Test]
        public void GroupsAreOrderedByTaskWithTheAdvancedOnesFolded() {
            CollectionAssert.AreEqual(new[] { OptionSection.View, OptionSection.Colour, OptionSection.Compute,
                                              OptionSection.Export, OptionSection.Share, OptionSection.More },
                                      OptionSections.Order);
            foreach (var s in OptionSections.Order) {
                bool folded = s == OptionSection.Compute || s == OptionSection.More;
                Assert.AreEqual(folded, OptionSections.FoldedByDefault(s), s.ToString());
                Assert.IsNotEmpty(OptionSections.Title(s));
            }
        }

        [TestCase("slider:Max Iterations Slider", OptionSection.View)]
        [TestCase("dropdown:Colormap Dropdown", OptionSection.Colour)]
        [TestCase("palettes:edit", OptionSection.Colour)]
        [TestCase("toggle:Parallel Toggle", OptionSection.Compute)]
        [TestCase("export:resolution", OptionSection.Export)]
        [TestCase("share:view", OptionSection.Share)]
        [TestCase("bookmarks:open", OptionSection.Share)]
        [TestCase("something:new", OptionSection.More)]
        public void RowsGoToTheirTask(string id, OptionSection expected) {
            Assert.AreEqual(expected, OptionSections.SectionFor(id));
        }

        [Test]
        public void HeadersBelongToNoGroup() {
            Assert.IsNull(OptionSections.SectionFor("header:Fractal"));
        }

        [Test]
        public void FrequentRowsComeFirstInsideAGroup() {
            Assert.Less(OptionSections.Rank("dropdown:Family Dropdown"), OptionSections.Rank("dropdown:Rendering Algorithm Dropdown"));
            Assert.Less(OptionSections.Rank("dropdown:Rendering Algorithm Dropdown"), OptionSections.Rank("slider:Max Iterations Slider"));
            Assert.Less(OptionSections.Rank("export:resolution"), OptionSections.Rank("button:Save Mandelbrot Button"));
            Assert.Less(OptionSections.Rank("dropdown:Colormap Dropdown"), OptionSections.Rank("palettes:edit"));
        }

        [TestCase("slider:Max Iterations Slider", "Max iterations", "Iterations")]
        [TestCase("dropdown:Format Mandelbrot Dropdown", "Mandelbrot format", "Mandelbrot")]
        [TestCase("export:resolution", "Export resolution", "Resolution")]
        [TestCase("dropdown:Family Dropdown", "Family", "Family")]
        public void LongLabelsAreShortenedInsideTheirGroup(string id, string label, string expected) {
            Assert.AreEqual(expected, OptionSections.DisplayLabel(id, label));
        }

        [Test]
        public void GroupSortsByRankAndKeepsTheRegistrationOrder() {
            var rows = new[] { "button:Save Mandelbrot Button", "slider:Max Iterations Slider", "export:resolution",
                               "header:Rendering", "dropdown:Family Dropdown", "slider:Degree Slider", "share:view" };
            var groups = OptionSections.Group(rows, r => r);
            var order = new List<OptionSection>();
            foreach (var g in groups) order.Add(g.Key);
            CollectionAssert.AreEqual(new[] { OptionSection.View, OptionSection.Export, OptionSection.Share }, order);
            CollectionAssert.AreEqual(new[] { "dropdown:Family Dropdown", "slider:Max Iterations Slider", "slider:Degree Slider" },
                                      groups[0].Value);
            CollectionAssert.AreEqual(new[] { "export:resolution", "button:Save Mandelbrot Button" }, groups[1].Value);
            foreach (var g in groups) CollectionAssert.DoesNotContain(g.Value, "header:Rendering");
        }

        // ---- LineIconShapes ----

        static readonly string[] RequiredIcons = {
            "options", "palette", "export", "link", "bookmark", "reset", "eye", "eye-off", "help", "fullscreen",
            "fullscreen-exit", "close", "chevron-left", "chevron-right", "chevron-up", "chevron-down", "zoom-in",
            "zoom-out", "redraw", "info", "pencil", "trash", "picture", "check", "home", "user",
        };

        [Test]
        public void EveryIconTheUiUsesExistsAndParses() {
            foreach (var name in RequiredIcons) {
                Assert.IsTrue(LineIconShapes.Icons.ContainsKey(name), "missing icon " + name);
            }
            foreach (var kv in LineIconShapes.Icons) {
                Assert.IsTrue(LineIconShapes.IsValid(kv.Value), "icon " + kv.Key + " does not parse");
            }
        }

        [Test]
        public void IconsAreLinesNotBlobs() {
            // One stroke on a 24 grid: each icon has solid ink, but most of its square stays empty.
            foreach (var kv in LineIconShapes.Icons) {
                var alpha = LineIconShapes.Rasterise(kv.Value, 48);
                float max = 0f, sum = 0f;
                foreach (var a in alpha) { max = Mathf.Max(max, a); sum += a; }
                Assert.Greater(max, 0.9f, kv.Key + " has no solid stroke");
                Assert.Less(sum / alpha.Length, 0.5f, kv.Key + " is mostly filled");
            }
        }
    }
}
