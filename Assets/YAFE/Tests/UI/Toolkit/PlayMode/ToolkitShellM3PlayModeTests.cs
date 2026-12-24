using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using YAFE.UI;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // [43] phase 2b M3: the library (saved views, gallery, palettes), the bookmark dialogs, the palette editor panel and
    // the export options in the UI Toolkit shell. None of them may open the old uGUI overlays while the switch is on.
    public partial class ToolkitShellPlayModeTests {

        static Component Bookmarks() {
            var t = AppType("YAFE.UI.BookmarkController");
            var b = (Component)t.GetProperty("Instance").GetValue(null);
            Assert.IsNotNull(b, "BookmarkController not found");
            return b;
        }

        static object Call(object target, string method, params object[] args) {
            var m = target.GetType().GetMethod(method, Any);
            Assert.IsNotNull(m, target.GetType().Name + "." + method + " not found");
            return m.Invoke(target, args);
        }

        static void AssertNoUguiOverlays() {
            var overlay = GameObject.Find("YAFE Bookmarks Overlay");
            Assert.IsTrue(overlay == null || !overlay.activeInHierarchy, "the uGUI bookmark overlay is removed");
            var editor = GameObject.Find("Palette Editor");
            Assert.IsTrue(editor == null || !editor.activeInHierarchy, "the uGUI palette editor is removed");
        }

        static IEnumerator WaitFor(Func<bool> cond, float seconds, string what) {
            float start = Time.realtimeSinceStartup;
            while (!cond() && Time.realtimeSinceStartup - start < seconds) yield return null;
            Assert.IsTrue(cond(), what);
        }

        // Regular screen: the sidebar lists the saved views; save, rename and delete go through the shell's dialog.
        [UnityTest]
        public IEnumerator LibrarySidebarSavesRenamesAndDeletes() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            var b = Bookmarks();
            var store = (BookmarkStore)Get(b, "Store");
            Assert.AreEqual(0, store.Count, "a new profile has no bookmarks");

            Command(shell, "panel library Saved");
            yield return Frames(4);
            Assert.IsTrue((bool)Get(shell, "SidebarOpen"), "the library opens in the sidebar");
            Assert.AreEqual("Saved", Get(shell, "Section").ToString());
            Bounds(shell, "Tk Library Save");
            Bounds(shell, "Tk Library Gallery");
            Assert.IsTrue(Shown(shell, "Tk Library Saved").ClassListContains("tk-sel"), "the Saved views row is selected");

            Call(b, "SaveCurrentView");
            yield return Frames(4);
            Assert.IsTrue((bool)Get(shell, "DialogOpen"), "Save opens the shell's dialog");
            Assert.AreEqual("Save bookmark", Get(b, "DialogTitle"));
            Bounds(shell, "Tk Dialog");
            Bounds(shell, "Tk Dialog Choice Julia");
            Bounds(shell, "Tk Dialog Field");
            Assert.AreNotEqual("BookmarkOverlay", Get(b, "Overlay").GetType().Name, "the controller draws on the shell");
            AssertNoUguiOverlays();
            Assert.IsTrue((bool)Get(shell, "ChromeShown"), "the shell stays shown under its own dialog");
            Call(b, "DialogSetText", "Sidebar view");
            Call(b, "DialogConfirm");
            yield return Frames(6);
            Assert.AreEqual(1, store.Count, "the view is saved");
            Assert.AreEqual("Sidebar view", store.Items[0].name);
            Assert.IsFalse((bool)Get(shell, "DialogOpen"), "the dialog closes after the save");
            string id = store.Items[0].id;
            Bounds(shell, "Tk Saved " + id);
            Bounds(shell, "Tk Saved More " + id);
            Assert.AreEqual(1, (int)Get(Get(b, "Overlay"), "RowCount"), "one row in the saved list");

            Call(b, "RenameBookmarkAt", 0);
            yield return Frames(3);
            Assert.AreEqual("Rename bookmark", Get(b, "DialogTitle"));
            Call(b, "DialogSetText", "Renamed view");
            Call(b, "DialogConfirm");
            yield return Frames(6);
            Assert.AreEqual("Renamed view", store.Items[0].name, "rename");
            var row = Shown(shell, "Tk Saved " + id);
            Assert.IsNotNull(row);
            Assert.IsTrue(row.Query<Label>().ToList().Exists(l => l.text == "Renamed view"), "the row shows the new name");

            Call(b, "DeleteBookmarkAt", 0);
            yield return Frames(3);
            Assert.AreEqual("Delete bookmark?", Get(b, "DialogTitle"));
            Assert.IsTrue(Shown(shell, "Tk Dialog Confirm").ClassListContains("tk-danger"), "delete is a destructive button");
            Call(b, "DialogConfirm");
            yield return Frames(6);
            Assert.AreEqual(0, store.Count, "delete");
            AssertHidden(shell, "Tk Saved " + id);
            AssertNoUguiOverlays();
        }

        // Compact screen: the Saved sheet with Saved / Gallery tabs and two cards per line; a place opens and the sheet closes.
        [UnityTest]
        public IEnumerator CompactSavedSheetAndGallery() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            var b = Bookmarks();
            Call(shell, "ToggleLibrary");
            yield return Seconds(0.5f);
            Assert.AreEqual("Library", Get(shell, "Panel").ToString(), "the Saved tab opens the library sheet");
            Assert.AreEqual("Saved", Get(shell, "Section").ToString());
            Bounds(shell, "Tk Library Tabs");
            Bounds(shell, "Tk Library Save");
            Assert.Greater((float)Get(shell, "SheetHeight"), 852f * 0.8f, "the library sheet is large");

            Command(shell, "panel library Gallery");
            yield return Seconds(0.3f);
            var card = Bounds(shell, "Tk Place seahorse-valley");
            var second = Bounds(shell, "Tk Place elephant-valley");
            Assert.AreEqual(card.yMin, second.yMin, 1f, "two cards per line");
            Assert.Greater(second.xMin, card.xMax, "the second card is on the right");
            var pic = Shown(shell, "Tk Place seahorse-valley").Q("Picture");
            Assert.IsNotNull(pic.resolvedStyle.backgroundImage.texture, "the card shows the place picture");
            Assert.AreEqual(pic.worldBound.width, pic.worldBound.height, 1f, "square pictures");
            Assert.AreEqual(BookmarkGallery.Places.Count, (int)Get(shell, "LibraryRowCount"), "one card per place");

            // The name comes from the prompt on touch (the browser prompt in the WebGL build).
            Command(shell, "panel library Saved");
            yield return Frames(3);
            Func<string, string, string> prompt = (title, value) => "From the prompt";
            SetStatic(AppType("YAFE.UI.BookmarkController"), "TextPrompt", prompt);
            Call(b, "SaveCurrentView");
            yield return Frames(4);
            Bounds(shell, "Tk Dialog Prompt");
            Call(Get(shell, "dialog"), "AskText");
            Assert.AreEqual("From the prompt", Get(b, "DialogText"), "the prompt answer is the name");
            Call(b, "DialogConfirm");
            yield return Frames(6);
            var store = (BookmarkStore)Get(b, "Store");
            Assert.AreEqual(1, store.Count);
            Bounds(shell, "Tk Saved " + store.Items[0].id);
            AssertNoUguiOverlays();

            Command(shell, "panel library Gallery");
            yield return Frames(3);
            Call(b, "OpenGalleryPlace", "seahorse-valley");
            yield return Frames(4);
            Assert.AreEqual("None", Get(shell, "Panel").ToString(), "opening a place closes the sheet");
            AssertNoUguiOverlays();
        }

        // The options row "Edit palettes" opens the panel screen (inspector on regular screens, a 64 % sheet on phones).
        [UnityTest]
        public IEnumerator PaletteEditorIsAPanelScreen() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            var row = Descriptor(shell, "palettes:edit");
            ((Delegate)row.GetType().GetField("click").GetValue(row)).DynamicInvoke();
            yield return Frames(4);
            Assert.AreEqual("Palette", Get(shell, "Panel").ToString(), "Edit palettes opens the editor panel");
            AssertNoUguiOverlays();
            var hook = GetStatic(AppType("YAFE.UI.PaletteRuntime"), "ShellEditor");
            Assert.IsTrue(hook != null && (bool)Get(hook, "IsOpen"), "the palette host sees the shell editor");
            var inspector = Bounds(shell, "Tk Inspector");
            var bar = Bounds(shell, "Tk Palette Bar");
            Assert.Greater(bar.xMin, inspector.xMin - 1f, "the editor is in the inspector");
            Bounds(shell, "Tk Palette Save");
            Bounds(shell, "Tk Palette Back");
            Bounds(shell, "Tk Palette Hue");

            var session = (PaletteEditSession)Get(shell, "PaletteSession");
            int stops = session.Working.Count;
            Call(shell, "Guard", (Action)(() => session.AddStopInLargestGap()));
            yield return Frames(3);
            Assert.AreEqual(stops + 1, session.Working.Count, "Add stop");
            Assert.AreEqual(stops + 1, Shown(shell, "Tk Palette Stops").Query(className: "tk-stop").ToList().Count, "one handle per stop");
            StringAssert.StartsWith("Stop " + (session.Selected + 1), Shown(shell, "Tk Palette Stop Row").Q<Label>(className: "tk-stoplab").text);

            var hex = Shown(shell, "Tk Palette Hex") as TextField;
            Assert.IsNotNull(hex, "the colour is an editable field");
            hex.value = "#1E90FF";
            yield return Frames(3);
            Assert.AreEqual("#1E90FF", PaletteGradient.ToHex(session.SelectedStop.Color).ToUpperInvariant(), "the hex field sets the colour");
            var name = Shown(shell, "Tk Palette Name") as TextField;
            name.value = "Shell Palette";
            yield return Frames(3);
            Assert.AreEqual("Shell Palette", session.Working.name, "the name field names the palette");
            Call(shell, "SavePalette");
            yield return Frames(6);
            Assert.GreaterOrEqual(PaletteStore.Instance.IndexOf("Shell Palette"), 0, "Save stores the palette");
            var runtime = AppType("YAFE.UI.PaletteRuntime");
            var gpu2d = Enum.Parse(AppType("YAFE.UI.YafePage"), "Gpu2D");
            Assert.AreEqual("Shell Palette", runtime.GetMethod("ColormapOf").Invoke(null, new[] { gpu2d }), "the page uses the saved palette");
            Assert.IsFalse(session.Dirty);

            // The library's Palettes section lists it.
            Command(shell, "panel library Palettes");
            yield return Frames(4);
            Bounds(shell, "Tk Palette Row 0");

            // Phone: the editor is a sheet at 64 % of the screen.
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel palette");
            yield return Seconds(0.6f);
            Assert.AreEqual("Palette", Get(shell, "Panel").ToString());
            Assert.AreEqual(Mathf.Round(852f * 0.64f), (float)Get(shell, "SheetHeight"), 2f, "the palette sheet is 64 % high");
            Bounds(shell, "Tk Palette Back");
            Bounds(shell, "Tk Palette Footer");
            // Back returns to the Colour options.
            Call(shell, "ClosePaletteEditor", true);
            yield return Frames(3);
            Assert.AreEqual("Options", Get(shell, "Panel").ToString());
            Assert.AreEqual("Colour", Get(shell, "Tab").ToString());
            AssertNoUguiOverlays();
        }

        // The export options: popover under the button (regular), sheet (compact); sizes the platform cannot make are greyed.
        [UnityTest]
        public IEnumerator ExportOptionsPopoverAndSheet() {
            var selection = Type.GetType("YAFE.Export.ExportSelection, YAFE.Export");
            Assert.IsNotNull(selection, "ExportSelection");
            var platformField = selection.GetField("Platform");
            object platform = platformField.GetValue(null);
            var webPlatform = Enum.Parse(platformField.FieldType, "Web");
            platformField.SetValue(null, webPlatform);
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                Command(shell, "panel export");
                yield return Frames(6);
                var pop = Bounds(shell, "Tk Export Popover");
                var button = Bounds(shell, "Tk Export");
                Assert.Greater(pop.yMin, button.yMax, "the popover is under the export button");
                Bounds(shell, "Tk Export View Julia");
                Bounds(shell, "Tk Export Size 4k");
                Bounds(shell, "Tk Export Format JPG");
                var big = Shown(shell, "Tk Export Size 16k");
                Assert.IsNotNull(big, "16K shows in the browser");
                Assert.IsTrue(big.ClassListContains("tk-disabled"), "16K is greyed in the browser");
                Assert.IsTrue(big.Query<Label>().ToList().Exists(l => l.text == "desktop app only"), "16K says why");
                Command(shell, "export size 4k");
                yield return Frames(4);
                var go = Shown(shell, "Tk Export Go");
                Assert.AreEqual("Export 4K PNG", go.Q<Label>().text, "the button names the size and the format");
                Assert.IsTrue(Shown(shell, "Tk Export Size 4k").ClassListContains("tk-sel"));
                Command(shell, "export size 16k");
                yield return Frames(3);
                Assert.AreEqual("4k", Get(shell, "ExportSizeId"), "16K cannot be chosen in the browser");
                AssertHidden(shell, "Tk Options Scroll");
                AssertNoUguiOverlays();

                yield return Resize(shell, 393f, 852f, true);
                Command(shell, "panel export");
                yield return Seconds(0.6f);
                Assert.GreaterOrEqual((float)Get(shell, "SheetHeight"), Mathf.Round(852f * 0.52f) - 1f, "the export sheet");
                Bounds(shell, "Tk Export Go");
                Bounds(shell, "Tk Close");
                var title = Shown(shell, "Tk Sheet").Q<Label>(className: "tk-ttl");
                Assert.AreEqual("Export", title.text);
                Command(shell, "export size screen");
                yield return Frames(3);
                Assert.AreEqual("Export PNG", Shown(shell, "Tk Export Go").Q<Label>().text);
            } finally {
                platformField.SetValue(null, platform);
                selection.GetMethod("Select").Invoke(null, new object[] { "screen" });
            }
        }

        // Colour modes: gradients first and the legacy Sin / Cos / Tan last; the swipe hint on touch; the threshold as 2.0.
        [UnityTest]
        public IEnumerator ColourStripOrderAndNumberFormats() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Command(shell, "panel options Colour");
            yield return Seconds(0.6f);
            var strip = Shown(shell, "Tk Row dropdown:Colormap Dropdown");
            Assert.IsNotNull(strip);
            var labels = new List<string>();
            strip.Query<Label>(className: "tk-pic-label").ForEach(l => labels.Add(l.text));
            Assert.Greater(labels.Count, 6);
            Assert.AreEqual("Fire", labels[0], "the strip starts with the gradients: " + string.Join(", ", labels));
            Assert.AreEqual("Tan", labels[labels.Count - 1], "the legacy modes come last: " + string.Join(", ", labels));
            Assert.Less(labels.IndexOf("Trap point"), labels.IndexOf("Sin"), "orbit traps before Sin / Cos / Tan");
            Assert.IsTrue(strip.Query<Label>(className: "tk-note").ToList().Exists(l => l.text.StartsWith("Swipe")), "the swipe hint on touch");
            // A pick in display order selects the right colour mode.
            var modes = Descriptor(shell, "dropdown:Colormap Dropdown");
            var names = (System.Collections.IList)((Delegate)modes.GetType().GetField("options").GetValue(modes)).DynamicInvoke();
            var cell = strip.Query(className: "tk-swatch").First();
            var pick = (Action<int>)strip.GetType().GetField("OnPick").GetValue(strip);
            var order = (IList<int>)strip.GetType().GetProperty("DisplayOrder").GetValue(strip);
            pick(order[0]);
            yield return Frames(4);
            int selected = Convert.ToInt32(((Delegate)modes.GetType().GetField("get").GetValue(modes)).DynamicInvoke());
            StringAssert.Contains("Fire", names[selected].ToString(), "the first swatch is Fire");
            Assert.IsTrue(cell.ClassListContains("tk-sel"), "the picked swatch is selected");

            Command(shell, "panel options View");
            yield return Seconds(0.4f);
            var threshold = Shown(shell, "Tk Row slider:Threshold Slider Field") as TextField;
            Assert.IsNotNull(threshold);
            StringAssert.Contains(".", threshold.value, "the escape threshold shows one decimal (" + threshold.value + ")");

            // Pointer screens wrap the swatches: no swipe hint.
            yield return Resize(shell, 1280f, 800f, false);
            yield return Frames(30);
            Command(shell, "panel options Colour");
            yield return Seconds(0.4f);
            var wrapped = Shown(shell, "Tk Row dropdown:Colormap Dropdown");
            Assert.IsNotNull(wrapped);
            Assert.IsFalse(wrapped.Query<Label>(className: "tk-note").ToList().Exists(l => IsShownLabel(l)), "no swipe hint with a pointer");
        }

        // The link's view (w=j) is the main view on a phone, and the hash reads it back from the shell.
        [UnityTest]
        public IEnumerator LinkViewFollowsTheShellMainView() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 393f, 852f, true);
            Call(shell, "ApplyLinkView", true);
            yield return Frames(4);
            Assert.IsTrue((bool)Get(shell, "JuliaShown"), "w=j shows the Julia view on a phone");
            Assert.AreEqual("Julia", Get(shell, "Mode").ToString());
            Call(shell, "ApplyLinkView", false);
            yield return Frames(2);
            Assert.IsFalse((bool)Get(shell, "JuliaShown"));
            Call(shell, "SwapViews");
            yield return Frames(2);
            Assert.IsTrue((bool)Get(shell, "JuliaShown"), "a swap to the Julia view is the view of the link");
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "mode Both");
            Call(shell, "ApplyLinkView", true);
            yield return Frames(2);
            Assert.AreEqual("Both", Get(shell, "Mode").ToString(), "both views stay on a regular screen");
            Assert.IsTrue((bool)Get(shell, "JuliaShown"), "the link's Julia view is kept for the hash");
        }

        // Local issue 58. On a phone the other view sits under the PiP frame, in front of the main view. The canvas
        // draws the children of a page in their order, so the view of the PiP must come after the view that covers
        // the screen. That holds for the Julia view as the main view too, and after each change of the main view.
        [UnityTest]
        public IEnumerator TheViewOfThePipIsDrawnInFrontOfTheMainView() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            var layout = AppType("YAFE.UI.ResponsiveLayout").GetProperty("Instance").GetValue(null);
            Assert.IsNotNull(layout, "no ResponsiveLayout");
            var pages = new[] { (RectTransform)Get(layout, "gpuPage"), (RectTransform)Get(layout, "cpuPage") };
            // The places of the other children in the scene: on a regular screen the views do not overlap, so
            // nothing has changed the order yet.
            var others = new Dictionary<Transform, string>();
            foreach (var page in pages) {
                var m = page.Find("Fractal Mandelbrot");
                var j = page.Find("Fractal Julia");
                Assert.IsNotNull(m, page.name + " has no Mandelbrot view");
                Assert.IsNotNull(j, page.name + " has no Julia view");
                Assert.Less(m.GetSiblingIndex(), j.GetSiblingIndex(), page.name + ": the order of the scene");
                others[page] = OtherChildren(page, m, j);
            }
            yield return Resize(shell, 393f, 852f, true);
            foreach (string main in new[] { "Julia", "Mandelbrot", "Julia" }) {
                Command(shell, "mode " + main);
                yield return Frames(4);
                Assert.AreEqual(main, Get(shell, "Mode").ToString());
                Rect pip = Bounds(shell, "Tk PiP");
                Assert.Greater(pip.width, 40f, "the PiP frame is on the screen");
                foreach (var page in pages) {
                    var m = page.Find("Fractal Mandelbrot") as RectTransform;
                    var j = page.Find("Fractal Julia") as RectTransform;
                    Assert.IsNotNull(m, page.name + " has no Mandelbrot view");
                    Assert.IsNotNull(j, page.name + " has no Julia view");
                    var small = main == "Julia" ? m : j;
                    var large = main == "Julia" ? j : m;
                    string where = page.name + ", main view " + main + ": ";
                    Assert.AreSame(m.parent, j.parent, where + "the two views are children of the same element");
                    Assert.IsNull(m.GetComponent<Canvas>(), where + "the Mandelbrot view has no canvas of its own");
                    Assert.IsNull(j.GetComponent<Canvas>(), where + "the Julia view has no canvas of its own");
                    Assert.Greater(small.localScale.x, 0f, where + "the view of the PiP is shown");
                    Assert.Greater(WorldWidth(large), 3f * WorldWidth(small), where + "the main view is the large one");
                    Assert.Greater(small.GetSiblingIndex(), large.GetSiblingIndex(),
                        where + "the view of the PiP is drawn after the main view");
                    // The other children of the page keep the places that they have in the scene.
                    Assert.AreEqual(others[page], OtherChildren(page, m, j), where + "the other children of the page keep their places");
                }
            }
        }

        static string OtherChildren(Transform page, Transform a, Transform b) {
            var names = new List<string>();
            for (int i = 0; i < page.childCount; i++) {
                var c = page.GetChild(i);
                if (c != a && c != b) names.Add(i + " " + c.name);
            }
            return string.Join(", ", names);
        }

        static float WorldWidth(RectTransform rt) {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            return Vector3.Distance(c[0], c[3]);
        }

        static bool IsShownLabel(Label l) {
            return l.resolvedStyle.display == DisplayStyle.Flex && l.worldBound.width > 0f;
        }
    }
}
