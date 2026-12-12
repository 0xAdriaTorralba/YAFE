using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // Milestone 4 of the UI Toolkit shell ([43] phase 2b): the help panel, the live palette preview and the footer,
    // the current place and the palette count of the library, the export sizes on compact screens and the haptics.
    public partial class ToolkitShellPlayModeTests {

        static object Page(string name) { return Enum.Parse(AppType("YAFE.UI.YafePage"), name); }

        static string ColormapOf(string page) {
            return (string)AppType("YAFE.UI.PaletteRuntime").GetMethod("ColormapOf").Invoke(null, new[] { Page(page) });
        }

        static bool Previewing { get { return (bool)GetStatic(AppType("YAFE.UI.PaletteRuntime"), "Previewing"); } }

        static string PreviewName { get { return (string)AppType("YAFE.UI.PaletteRuntime").GetField("PreviewName").GetValue(null); } }

        static string ToastText(Component shell) {
            var t = Shown(shell, "Tk Toast");
            return t != null ? t.Q<Label>().text : "";
        }

        static string StatusText(Component shell) {
            var l = ((VisualElement)Get(shell, "Root")).Q<Label>("Tk Palette Status");
            Assert.IsNotNull(l, "the palette footer");
            return l.text;
        }

        static IEnumerator WaitForPage(Component shell, string page) {
            yield return WaitFor(() => Get(shell, "Page").ToString() == page && OptionsPage(shell) == page, 40f, "the " + page + " page opens");
            yield return Frames(4);
        }

        // ---- help ----

        // The help is a shell panel: a card on regular screens, the large sheet on phones. The uGUI overlay never opens.
        [UnityTest]
        public IEnumerator HelpIsAShellPanel() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Bounds(shell, "Tk Help Button");
            Call(shell, "ToggleHelp");
            yield return Frames(4);
            Assert.AreEqual("Help", Get(shell, "Panel").ToString());
            var card = Bounds(shell, "Tk Help Card");
            Assert.AreEqual(640f, card.center.x, 2f, "the card is in the middle");
            Bounds(shell, "Tk Help Section Shortcuts");
            var f = Shown(shell, "Tk Help Row F");
            Assert.IsNotNull(f, "the key list has F");
            StringAssert.StartsWith("Hide all controls", f.Q<Label>(className: "tk-help-text").text);
            Assert.IsNotNull(Shown(shell, "Tk Help Row F1 or H"), "F1 or H shows the help");
            Assert.IsNotNull(Shown(shell, "Tk Help Section Touch (touch screens)"), "pointer screens list the touch gestures last");
            Assert.IsNull(Shown(shell, "Tk Help Row U"), "the shell lists F, not U");

            // ResponsiveLayout.ToggleHelp (old routes to the help) goes to the shell: it closes the shell help here.
            var layout = FindLayout();
            layout.GetType().GetMethod("ToggleHelp").Invoke(layout, null);
            yield return Frames(4);
            Assert.AreEqual("None", Get(shell, "Panel").ToString());
            Assert.IsFalse((bool)Get(layout, "HelpOpen"), "the uGUI help overlay stays closed");
            AssertHidden(shell, "Tk Help Card");
            AssertNoUguiOverlays();

            // Phone: the large sheet with the title Help, the touch gestures first.
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel help");
            yield return Seconds(0.6f);
            Assert.AreEqual("Help", Get(shell, "Panel").ToString());
            Assert.AreEqual("Help", Shown(shell, "Tk Sheet").Q<Label>(className: "tk-ttl").text);
            AssertHidden(shell, "Tk Help Card");
            AssertHidden(shell, "Tk Hud");
            Assert.Greater((float)Get(shell, "SheetHeight"), 852f * 0.8f, "the large sheet");
            Assert.AreEqual("TOUCH", Shown(shell, "Tk Help Scroll").Q<Label>(className: "tk-help-sec").text, "touch first");
            StringAssert.Contains("Julia constant", Shown(shell, "Tk Help Row Hold").Q<Label>(className: "tk-help-text").text);
            StringAssert.Contains("controls", Shown(shell, "Tk Help Row Tap").Q<Label>(className: "tk-help-text").text);
            // The options after the help: the medium sheet, with the hud above it inside the screen.
            Command(shell, "panel options View");
            yield return Seconds(0.6f);
            Assert.AreEqual("Medium", Get(shell, "SheetDetent").ToString(), "the help does not change the detent of the options");
            Assert.GreaterOrEqual(Bounds(shell, "Tk Readout").yMin, 44f, "the hud is under the nav bar");
            // The large detent leaves no room for the hud: it hides.
            Command(shell, "detent large");
            yield return Seconds(0.6f);
            AssertHidden(shell, "Tk Readout");
            Command(shell, "detent medium");

            // 3D: G is the fog.
            Command(shell, "page Gpu3D");
            yield return WaitForPage(shell, "Gpu3D");
            Command(shell, "panel help");
            yield return Seconds(0.5f);
            var g = Shown(shell, "Tk Help Row G");
            Assert.IsNotNull(g, "the 3D keys list G");
            Assert.AreEqual("Fog", g.Q<Label>(className: "tk-help-text").text);
            Command(shell, "panel none");
            yield return Frames(3);
            Assert.AreEqual("None", Get(shell, "Panel").ToString());
            AssertNoUguiOverlays();
        }

        // ---- palette editor: live preview and footer (decisions 2 and 3) ----

        [UnityTest]
        public IEnumerator PaletteEditsShowLiveOnThePage() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            string before = ColormapOf("Gpu2D");
            Assert.IsFalse(string.IsNullOrEmpty(before));
            Command(shell, "panel palette");
            yield return Frames(4);
            var session = (PaletteEditSession)Get(shell, "PaletteSession");
            Assert.IsTrue(session.IsNew, "no saved palettes: a new palette");
            yield return Seconds(0.3f);
            Assert.IsFalse(Previewing, "a new palette with the first colours is not shown on the page");

            Call(shell, "Guard", (Action)(() => session.AddStopInLargestGap()));
            yield return Seconds(0.4f);
            Assert.IsTrue(Previewing, "an edit shows on the page");
            Assert.AreEqual(PreviewName, ColormapOf("Gpu2D"));
            Assert.AreEqual("Not saved", StatusText(shell), "the footer");

            Call(shell, "Guard", (Action)(() => session.Revert()));
            yield return Seconds(0.3f);
            Assert.IsFalse(Previewing, "Revert ends the preview");
            Assert.AreEqual(before, ColormapOf("Gpu2D"), "the page has its colours again");
            StringAssert.Contains("first colours again", ToastText(shell), "the status comes as a toast");

            // Save: the page keeps the colours, now as the saved palette.
            Call(shell, "Guard", (Action)(() => session.AddStopInLargestGap()));
            Call(shell, "Guard", (Action)(() => session.SetName("Live Preview")));
            yield return Seconds(0.4f);
            Assert.IsTrue(Previewing);
            Call(shell, "SavePalette");
            yield return Frames(6);
            Assert.IsFalse(Previewing, "Save ends the preview");
            Assert.AreEqual("Live Preview", ColormapOf("Gpu2D"));
            Assert.AreEqual("", StatusText(shell), "saved: the footer is empty");
            StringAssert.StartsWith("Saved 'Live Preview'", ToastText(shell));

            // An edit, then Back twice (the first Back warns): the page shows the saved palette again.
            Call(shell, "Guard", (Action)(() => session.AddStopInLargestGap()));
            yield return Seconds(0.4f);
            Assert.AreEqual(PreviewName, ColormapOf("Gpu2D"));
            Assert.IsFalse((bool)Call(shell, "ClosePaletteEditor", true), "the first Back warns");
            yield return Frames(3);
            Assert.IsTrue(Shown(shell, "Tk Toast").ClassListContains("tk-warn"), "the warning is a warning toast");
            Assert.IsTrue(Previewing, "the preview stays while the editor stays open");
            Assert.IsTrue((bool)Call(shell, "ClosePaletteEditor", true));
            yield return Frames(4);
            Assert.IsFalse(Previewing, "Back ends the preview");
            Assert.AreEqual("Live Preview", ColormapOf("Gpu2D"));
            Assert.AreEqual("Options", Get(shell, "Panel").ToString());
        }

        // ---- library: current place and palette count (decision 4) ----

        [UnityTest]
        public IEnumerator LibraryMarksTheCurrentPlaceAndCountsAllPalettes() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            var bookmarks = GetStatic(AppType("YAFE.UI.BookmarkController"), "Instance");
            Call(bookmarks, "OpenGalleryPlace", "elephant-valley");
            yield return Seconds(1.5f);
            Command(shell, "panel library Gallery");
            yield return WaitFor(() => (string)Get(shell, "CurrentPlaceId") == "elephant-valley", 5f, "the view is Elephant Valley");
            yield return Frames(4);
            var row = Shown(shell, "Tk Place elephant-valley");
            Assert.IsTrue(row.ClassListContains("tk-sel"), "the current place is marked");
            Assert.IsNotNull(Shown(shell, "Tk Place elephant-valley/Tk Place Here"), "You are here");
            Assert.IsFalse(Shown(shell, "Tk Place seahorse-valley").ClassListContains("tk-sel"));
            Assert.IsNull(Shown(shell, "Tk Place seahorse-valley/Tk Place Here"));

            // Zoomed far out: no place.
            Command(shell, "panel none");
            var layout = FindLayout();
            layout.GetType().GetMethod("ResetView").Invoke(layout, null);
            yield return Seconds(1.0f);
            Command(shell, "panel library Gallery");
            yield return WaitFor(() => Get(shell, "CurrentPlaceId") == null, 5f, "the whole set is no gallery place");

            // Phone cards.
            Call(bookmarks, "OpenGalleryPlace", "elephant-valley");
            yield return Seconds(1.5f);
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel library Gallery");
            yield return Seconds(0.8f);
            Assert.IsTrue(Shown(shell, "Tk Place elephant-valley").ClassListContains("tk-card"));
            Assert.IsTrue(Shown(shell, "Tk Place elephant-valley").ClassListContains("tk-sel"), "the card is marked");
            Assert.IsNotNull(Shown(shell, "Tk Place elephant-valley/Tk Place Here"));

            // Palettes: built-in colour modes of the page + saved palettes; the colormap in use is marked.
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "panel library Palettes");
            yield return Frames(6);
            var builtIn = new List<VisualElement>();
            ((VisualElement)Get(shell, "Root")).Query<VisualElement>().ForEach(e => { if (e.name != null && e.name.StartsWith("Tk Builtin Palette ") && ToolkitShellIsShown(e)) builtIn.Add(e); });
            Assert.Greater(builtIn.Count, 5, "the built-in colour modes are listed");
            Assert.AreEqual(1, builtIn.Count(e => e.ClassListContains("tk-sel")), "one colour mode is in use");
            var count = Shown(shell, "Tk Library Palettes").Q<Label>(className: "tk-n");
            Assert.AreEqual((builtIn.Count + PaletteStore.Instance.Count).ToString(), count.text, "Palettes = built-in + saved");
            Assert.AreEqual(builtIn.Count + PaletteStore.Instance.Count, (int)Get(shell, "LibraryRowCount"));
        }

        static bool ToolkitShellIsShown(VisualElement e) {
            return (bool)ShellType().GetMethod("IsShown").Invoke(null, new object[] { e });
        }

        // ---- export sizes (decision 5) ----

        [UnityTest]
        public IEnumerator CompactScreensHideTheSizesTheyCannotExport() {
            var selection = Type.GetType("YAFE.Export.ExportSelection, YAFE.Export");
            var platformField = selection.GetField("Platform");
            object platform = platformField.GetValue(null);
            platformField.SetValue(null, Enum.Parse(platformField.FieldType, "Web"));
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                Command(shell, "panel export");
                yield return Frames(6);
                Assert.IsTrue(Shown(shell, "Tk Export Size 16k").ClassListContains("tk-disabled"), "regular: 16K is greyed");
                Assert.AreEqual(5, (int)Get(shell, "ExportSizeRowCount"));
                yield return Resize(shell, 393f, 852f, true);
                Command(shell, "panel export");
                yield return Seconds(0.6f);
                AssertHidden(shell, "Tk Export Size 16k");
                Bounds(shell, "Tk Export Size 8k");
                Assert.AreEqual(4, (int)Get(shell, "ExportSizeRowCount"), "compact: only the sizes the browser can make");
            } finally {
                platformField.SetValue(null, platform);
                selection.GetMethod("Select").Invoke(null, new object[] { "screen" });
            }
        }

        // ---- haptics ----

        static void Raise(Type type, string evt, params object[] args) {
            var f = type.GetField(evt, BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(f, type.Name + "." + evt);
            var d = f.GetValue(null) as Delegate;
            Assert.IsNotNull(d, evt + " has no listener");
            d.DynamicInvoke(args);
        }

        object lastExport;

        [UnityTest]
        public IEnumerator ShellPlaysTheHaptics() {
            var heard = new List<HapticKind>();
            ShellHaptics.Reset();
            ShellHaptics.Sink = heard.Add;
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                ShellHaptics.Reset();
                heard.Clear();

                // Selection: a segmented control changed by the user; the same segment again plays nothing.
                var modes = Get(shell, "modeSeg");
                Call(modes, "Pick", 1);
                Call(modes, "Pick", 1);
                yield return Frames(2);
                Assert.AreEqual(1, ShellHaptics.Count(HapticKind.Selection), "one selection feedback");
                Assert.AreEqual("Mandelbrot", Get(shell, "Mode").ToString());

                // ImpactLight: the hold picks the seed; the zoom limit once per 0.6 s.
                var input = AppType("YAFE.Input.FractalGestureInput");
                Raise(input, "SeedHoldStarted");
                Raise(input, "ZoomLimitReached");
                Raise(input, "ZoomLimitReached");
                Assert.AreEqual(2, ShellHaptics.Count(HapticKind.ImpactLight));

                // Success: a bookmark save, a finished export (a failed export plays nothing).
                Raise(AppType("YAFE.UI.BookmarkController"), "Saved", "b1");
                var pipeline = Type.GetType("YAFE.Export.ExportPipeline, YAFE.Export");
                var resultType = Type.GetType("YAFE.Export.ExportResult, YAFE.Export");
                var last = pipeline.GetProperty("Last", BindingFlags.Public | BindingFlags.Static);
                lastExport = last.GetValue(null);
                var failed = Activator.CreateInstance(resultType);
                last.SetValue(null, failed);
                yield return Frames(2);
                var ok = Activator.CreateInstance(resultType);
                resultType.GetField("Succeeded").SetValue(ok, true);
                last.SetValue(null, ok);
                yield return Frames(2);
                Assert.AreEqual(2, ShellHaptics.Count(HapticKind.Success), "bookmark + export");
                // M4.1: on a 2D page the log text is no signal any more (the export event of ExportListener is; see
                // ExportEventPlaysOneSuccess).
                yield return Seconds(0.6f);
                // M4.2: the shell does not listen to the log line at all.
                try { AppType("LogsController").GetMethod("UpdateLogs").Invoke(null, new object[] { new[] { "Image exported successfully!" }, "#75FF00" }); }
                catch (TargetInvocationException) { }
                Debug.Log("[YAFE-Export] Image exported successfully! (this page has no log line)");
                Assert.AreEqual(2, ShellHaptics.Count(HapticKind.Success), "no success from the log text on a 2D page");
                CollectionAssert.AreEqual(new[] { HapticKind.Selection, HapticKind.ImpactLight, HapticKind.ImpactLight,
                    HapticKind.Success, HapticKind.Success }, heard);
            } finally {
                ShellHaptics.Sink = null;
                ShellHaptics.Reset();
                var pipeline = Type.GetType("YAFE.Export.ExportPipeline, YAFE.Export");
                pipeline.GetProperty("Last", BindingFlags.Public | BindingFlags.Static).SetValue(null, lastExport);
            }
        }

        // ---- 3D camera (decision 1): a press over the shell is not for the camera ----

        [UnityTest]
        public IEnumerator ShellPointerProbeSeesTheControls() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Assert.IsNotNull(ShellPointer.Probe, "the shell sets the probe");
            var island = Bounds(shell, "Tk Island Right");
            float scale = (float)Get(shell, "Scale");
            // Panel points (top left) to screen pixels (bottom left).
            var over = new Vector2(island.center.x * scale, Screen.height - island.center.y * scale);
            Assert.IsTrue(ShellPointer.IsOver(over), "a press on the right island is over the shell");
            var stage = new Vector2(640f * scale, Screen.height - 400f * scale);
            Assert.IsFalse(ShellPointer.IsOver(stage), "the middle of the fractal is not");
            var go = GameObject.Find(ShellObject);
            UnityEngine.Object.DestroyImmediate(go);
            yield return null;
            Assert.IsNull(ShellPointer.Probe, "no shell: no probe");
        }
    }
}
