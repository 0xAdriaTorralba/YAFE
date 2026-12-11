using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.UI;

namespace YAFE.Tests.UI {

    // The state of the colour palette editor (PaletteEditSession): palettes, stops, the second request of the actions
    // that lose work, import and export. The overlay (PaletteEditor) only shows this state.
    public class PaletteEditSessionTests {

        const string TestKey = "yafe.palettes.session.test";

        PaletteStore store;

        [SetUp]
        public void SetUp() {
            PlayerPrefs.DeleteKey(TestKey);
            store = new PaletteStore(TestKey);
        }

        [TearDown]
        public void TearDown() { PlayerPrefs.DeleteKey(TestKey); }

        static Color32 Rgb(int r, int g, int b) { return new Color32((byte)r, (byte)g, (byte)b, 255); }

        static PaletteGradient TwoStops(string name, Color32 a, Color32 b) {
            var g = new PaletteGradient(name);
            g.Add(0, a);
            g.Add(500000, b);
            return g;
        }

        PaletteEditSession WithSaved(params string[] names) {
            for (int i = 0; i < names.Length; i++) {
                string problem;
                Assert.GreaterOrEqual(store.Save(TwoStops(names[i], Rgb(10 * i, 0, 0), Rgb(0, 0, 200)), -1, out problem), 0, problem);
            }
            return new PaletteEditSession(store);
        }

        [Test]
        public void WithoutSavedPalettes_TheSessionStartsANewPalette() {
            var s = new PaletteEditSession(store);
            Assert.IsTrue(s.IsNew);
            Assert.IsTrue(s.Dirty, "a new palette is not in the store");
            Assert.IsFalse(s.HasUnsavedWork, "the first colours of a new palette are no work to lose");
            Assert.AreEqual("Palette 1", s.Working.name);
            Assert.IsTrue(s.Working.SameStopsAs(PaletteGradient.Default("")));
            Assert.AreEqual(0, s.Selected);
        }

        [Test]
        public void Open_SelectsThePaletteByName_ElseTheFirstOne() {
            var s = WithSaved("Alpha", "Beta");
            Assert.AreEqual("Alpha", s.Working.name, "without a name: the first palette");
            s.Open("Beta");
            Assert.AreEqual(1, s.StoreIndex);
            Assert.IsFalse(s.Dirty);
            s.Open("beta");
            Assert.AreEqual(1, s.StoreIndex, "upper and lower case are equal");
            s.Open("Colormap 1 (Sin)");
            Assert.AreEqual(0, s.StoreIndex, "a built-in colormap name opens the first palette");
        }

        [Test]
        public void Save_NewPalette_AddsIt_AndTellsTheName() {
            var s = new PaletteEditSession(store);
            var saved = new List<string>();
            s.Saved += saved.Add;
            s.SetSelectedColor(Rgb(1, 2, 3));
            Assert.IsTrue(s.HasUnsavedWork);
            Assert.IsTrue(s.Save(), s.Status);
            Assert.AreEqual(1, store.Count);
            Assert.AreEqual(0, s.StoreIndex);
            Assert.IsFalse(s.Dirty);
            Assert.IsFalse(s.HasUnsavedWork);
            CollectionAssert.AreEqual(new[] { "Palette 1" }, saved);
            Assert.IsTrue(store.Get(0).SameAs(s.Working));
            Assert.IsFalse(s.StatusIsWarning);
        }

        [Test]
        public void Save_WithTheNameOfAnotherPalette_Fails_WithAWarning() {
            var s = WithSaved("Alpha", "Beta");
            s.SetName("Beta");
            Assert.IsFalse(s.Save());
            Assert.IsTrue(s.StatusIsWarning);
            StringAssert.Contains("Beta", s.Status);
            Assert.AreEqual("Alpha", store.NameAt(0), "the store did not change");
        }

        [Test]
        public void Save_WithAReservedName_Fails() {
            store.IsReservedName = n => n == "Colormap 1 (Sin)";
            var s = new PaletteEditSession(store);
            s.SetName("Colormap 1 (Sin)");
            Assert.IsFalse(s.Save());
            Assert.IsTrue(s.StatusIsWarning);
            Assert.AreEqual(0, store.Count);
        }

        [Test]
        public void Revert_BringsTheSavedColoursBack() {
            var s = WithSaved("Alpha");
            var before = s.Working.Clone();
            s.SetSelectedColor(Rgb(9, 9, 9));
            s.AddStop(750000);
            s.SetName("Changed");
            Assert.IsTrue(s.Dirty);
            s.Revert();
            Assert.IsFalse(s.Dirty);
            Assert.IsTrue(s.Working.SameAs(before));
        }

        [Test]
        public void ActionsThatLoseWork_NeedASecondRequest() {
            var s = WithSaved("Alpha", "Beta");
            s.SetSelectedColor(Rgb(200, 100, 0));

            Assert.IsFalse(s.SelectPalette(1), "first request: a warning only");
            Assert.IsTrue(s.StatusIsWarning);
            Assert.AreEqual(0, s.StoreIndex);
            Assert.IsTrue(s.SelectPalette(1), "second request");
            Assert.AreEqual(1, s.StoreIndex);
            Assert.IsFalse(s.Dirty);

            s.MoveSelected(100000);
            Assert.IsFalse(s.NewPalette());
            s.AddStop(900000);   // another action between the two requests: the warning is gone
            Assert.IsFalse(s.NewPalette(), "an action in between needs the first request again");
            Assert.IsTrue(s.NewPalette());
            Assert.IsTrue(s.IsNew);

            s.SetSelectedColor(Rgb(1, 1, 1));
            Assert.IsFalse(s.RequestClose());
            Assert.IsTrue(s.RequestClose());
        }

        [Test]
        public void ActionsWithoutWorkToLose_DoNotAsk() {
            var s = WithSaved("Alpha", "Beta");
            Assert.IsTrue(s.SelectPalette(1));
            Assert.IsTrue(s.NewPalette());
            Assert.IsTrue(s.RequestClose(), "the first colours of a new palette are no work to lose");
        }

        [Test]
        public void DeletePalette_NeedsASecondRequest_ThenOpensTheNextPalette() {
            var s = WithSaved("Alpha", "Beta", "Gamma");
            Assert.IsTrue(s.SelectPalette(1));
            Assert.IsFalse(s.DeletePalette());
            Assert.AreEqual(3, store.Count);
            StringAssert.Contains("Beta", s.Status);
            Assert.IsTrue(s.DeletePalette());
            CollectionAssert.AreEqual(new[] { "Alpha", "Gamma" }, store.Names());
            Assert.AreEqual("Gamma", s.Working.name, "the palette after the deleted one");

            Assert.IsTrue(s.SelectPalette(1));
            Assert.IsFalse(s.DeletePalette());
            Assert.IsTrue(s.DeletePalette());
            Assert.AreEqual("Alpha", s.Working.name, "the last palette was deleted: the one before it");
            Assert.IsFalse(s.DeletePalette());
            Assert.IsTrue(s.DeletePalette());
            Assert.AreEqual(0, store.Count);
            Assert.IsTrue(s.IsNew, "no palette left: a new palette");
        }

        [Test]
        public void DeletePalette_OfANewPalette_DropsIt() {
            var s = WithSaved("Alpha");
            Assert.IsTrue(s.NewPalette());
            Assert.IsTrue(s.DeletePalette(), "nothing changed in the new palette: no second request");
            Assert.AreEqual("Alpha", s.Working.name);
            Assert.AreEqual(1, store.Count);
        }

        [Test]
        public void Duplicate_MakesANewPaletteWithTheShownColours() {
            var s = WithSaved("Alpha");
            s.SetSelectedColor(Rgb(5, 6, 7));
            var shown = s.Working.Clone();
            Assert.IsTrue(s.Duplicate());
            Assert.IsTrue(s.IsNew);
            Assert.AreEqual("Alpha copy", s.Working.name);
            Assert.IsTrue(s.Working.SameStopsAs(shown));
            Assert.IsFalse(store.Get(0).SameStopsAs(shown), "the palette it comes from keeps its saved colours");
            Assert.IsTrue(s.Save());
            CollectionAssert.AreEqual(new[] { "Alpha", "Alpha copy" }, store.Names());
        }

        [Test]
        public void AddStop_UsesTheColourOfTheGradientThere_AndSelectsIt() {
            var s = WithSaved("Alpha");   // stops: 0 -> (0,0,0), 0.5 -> (0,0,200)
            int index = s.AddStop(250000);
            Assert.AreEqual(1, index);
            Assert.AreEqual(1, s.Selected);
            Color32 c = s.SelectedStop.Color;
            Assert.AreEqual(0, c.r);
            Assert.AreEqual(100, c.b);
            Assert.AreEqual(250000, s.SelectedStop.position);
        }

        [Test]
        public void AddStopInLargestGap_CountsTheGapOverTheEndOfTheCycle() {
            var s = WithSaved("Alpha");   // gaps: 0 .. 0.5 and 0.5 .. 1 (+0): equal, the first one wins
            s.AddStopInLargestGap();
            Assert.AreEqual(250000, s.SelectedStop.position);
            // Gaps now: 0.25, 0.25 and 0.5 (from 0.5 over the end to 0).
            s.AddStopInLargestGap();
            Assert.AreEqual(750000, s.SelectedStop.position);

            var g = new PaletteGradient("Wrap");
            g.Add(300000, Rgb(1, 1, 1));
            g.Add(400000, Rgb(2, 2, 2));
            string problem;
            store.Save(g, -1, out problem);
            Assert.IsTrue(s.SelectPalette(store.IndexOf("Wrap")) || s.SelectPalette(store.IndexOf("Wrap")));
            s.AddStopInLargestGap();   // largest gap: 0.4 over the end to 0.3 (0.9 long): middle at 0.85
            Assert.AreEqual(850000, s.SelectedStop.position);
        }

        [Test]
        public void DeleteStop_KeepsAtLeastTwoStops() {
            var s = WithSaved("Alpha");
            s.AddStop(750000);
            Assert.AreEqual(3, s.Working.Count);
            Assert.IsTrue(s.DeleteStop());
            Assert.AreEqual(2, s.Working.Count);
            Assert.IsFalse(s.DeleteStop());
            Assert.IsTrue(s.StatusIsWarning);
            Assert.AreEqual(2, s.Working.Count);
        }

        [Test]
        public void MoveSelected_KeepsTheSelectionOnTheMovedStop() {
            var s = WithSaved("Alpha");
            s.AddStop(750000);          // stops 0, 0.5, 0.75; selected: 0.75 (index 2)
            Color32 moved = s.SelectedStop.Color;
            s.MoveSelected(100000);     // now 0, 0.1, 0.5
            Assert.AreEqual(1, s.Selected);
            Assert.AreEqual(100000, s.SelectedStop.position);
            Assert.AreEqual(moved.b, s.SelectedStop.Color.b);
            s.MoveSelected(2000000);    // clamped to the end of the cycle
            Assert.AreEqual(PaletteGradient.Scale, s.SelectedStop.position);
            Assert.AreEqual(2, s.Selected);
        }

        [Test]
        public void SelectNext_GoesRound() {
            var s = WithSaved("Alpha");
            s.AddStop(750000);
            s.SelectStop(2);
            s.SelectNext(1);
            Assert.AreEqual(0, s.Selected);
            s.SelectNext(-1);
            Assert.AreEqual(2, s.Selected);
            s.SelectStop(99);
            Assert.AreEqual(2, s.Selected, "clamped to the last stop");
        }

        [Test]
        public void SetName_CleansTheName_AndAnEmptyNameGivesAWarning() {
            var s = new PaletteEditSession(store);
            s.SetName("  My   <b>palette</b>\n");
            Assert.AreEqual("My bpalette/b", s.Working.name);
            s.SetName("   ");
            Assert.AreEqual("", s.Working.name);
            Assert.IsTrue(s.StatusIsWarning);
            Assert.IsFalse(s.Save());
        }

        [Test]
        public void Version_ChangesWithEveryChange() {
            var s = WithSaved("Alpha");
            int v = s.Version;
            s.SetSelectedColor(Rgb(1, 2, 3));
            Assert.Greater(s.Version, v);
            v = s.Version;
            s.MoveSelected(10);
            Assert.Greater(s.Version, v);
            v = s.Version;
            s.Say("x", false);
            Assert.Greater(s.Version, v);
        }

        [Test]
        public void Import_AddsThePalettes_AndOpensTheFirstOne() {
            var s = WithSaved("Alpha");
            string file = PaletteCodec.ToJson(new List<PaletteGradient> {
                TwoStops("Sunset", Rgb(250, 120, 0), Rgb(40, 0, 80)),
                TwoStops("Alpha", Rgb(1, 2, 3), Rgb(4, 5, 6))   // other colours, same name: a new name
            }, true);
            Assert.AreEqual(2, s.Import("sunset.json", file));
            CollectionAssert.AreEqual(new[] { "Alpha", "Sunset", "Alpha 2" }, store.Names());
            Assert.AreEqual("Sunset", s.Working.name, "without unsaved work the first imported palette is open");
            Assert.IsFalse(s.StatusIsWarning, s.Status);

            Assert.AreEqual(0, s.Import("again.json", file), "the same palettes again: nothing added");
            Assert.AreEqual(3, store.Count);
            StringAssert.Contains("already", s.Status);
        }

        [Test]
        public void Import_KeepsUnsavedWorkOpen() {
            var s = WithSaved("Alpha");
            s.SetSelectedColor(Rgb(7, 7, 7));
            string map = "0 0 0\n255 0 0\n255 255 0\n";
            Assert.AreEqual(1, s.Import("fire.map", map));
            Assert.AreEqual("Alpha", s.Working.name, "the palette with unsaved changes stays open");
            Assert.IsTrue(s.Dirty);
            Assert.AreEqual("fire", store.NameAt(1));
        }

        [Test]
        public void Import_OfTextThatIsNoPalette_GivesAWarning() {
            var s = WithSaved("Alpha");
            Assert.AreEqual(0, s.Import("notes.txt", "hello"));
            Assert.IsTrue(s.StatusIsWarning);
            StringAssert.StartsWith("Import:", s.Status);
            Assert.AreEqual(1, store.Count);
        }

        [Test]
        public void Export_IsAFileTheImportReads() {
            var s = WithSaved("Alpha", "Beta");
            s.SetSelectedColor(Rgb(11, 22, 33));   // the shown colours, not the saved ones
            var shown = PaletteCodec.Parse(s.ExportJson(false), s.ExportFileName(false));
            Assert.IsTrue(shown.Ok);
            Assert.AreEqual(1, shown.palettes.Count);
            Assert.IsTrue(shown.palettes[0].SameAs(s.Working));

            var all = PaletteCodec.Parse(s.ExportJson(true), s.ExportFileName(true));
            Assert.AreEqual(2, all.palettes.Count);
            Assert.IsTrue(all.palettes[0].SameAs(store.Get(0)), "all: the saved palettes");
        }

        [Test]
        public void ExportFileName_IsSafeForEveryFileSystem() {
            var s = new PaletteEditSession(store);
            s.SetName("Deep Sea / Night: 2");
            Assert.AreEqual("yafe-palette-Deep-Sea-Night-2.json", s.ExportFileName(false));
            s.SetName("***");
            Assert.AreEqual("yafe-palette-export.json", s.ExportFileName(false));
            Assert.AreEqual("yafe-palettes.json", s.ExportFileName(true));
        }
    }
}
