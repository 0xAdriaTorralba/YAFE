using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using YAFE.UI;

namespace YAFE.Tests.UI {

    // The palette model of the colour palette editor: gradient -> table, text formats, link code and the store.
    public class PaletteModelTests {

        const string TestKey = "yafe.palettes.test";

        string directory;

        [SetUp]
        public void SetUp() {
            PlayerPrefs.DeleteKey(TestKey);
            PlayerPrefs.DeleteKey(TestKey + PaletteStore.MovedSuffix);
            directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "yafe-palette-tests-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown() {
            PlayerPrefs.DeleteKey(TestKey);
            PlayerPrefs.DeleteKey(TestKey + PaletteStore.MovedSuffix);
            if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
        }

        static Color32 Rgb(int r, int g, int b) { return new Color32((byte)r, (byte)g, (byte)b, 255); }

        static void AssertColor(Color32 expected, Color32 actual, string what, int tolerance = 0) {
            Assert.LessOrEqual(Math.Abs(expected.r - actual.r), tolerance, what + ": red " + actual.r + " (expected " + expected.r + ")");
            Assert.LessOrEqual(Math.Abs(expected.g - actual.g), tolerance, what + ": green " + actual.g + " (expected " + expected.g + ")");
            Assert.LessOrEqual(Math.Abs(expected.b - actual.b), tolerance, what + ": blue " + actual.b + " (expected " + expected.b + ")");
        }

        static void AssertSameLut(Color32[] expected, Color32[] actual, int tolerance = 0) {
            Assert.AreEqual(PaletteGradient.LutSize, actual.Length);
            for (int k = 0; k < expected.Length; k++) AssertColor(expected[k], actual[k], "entry " + k, tolerance);
        }

        // 256 colours that change slowly (three sine waves), as a palette file made by a gradient tool.
        static Color32[] SmoothEntries(int n = 256) {
            var e = new Color32[n];
            for (int k = 0; k < n; k++) {
                double t = (k + 0.5) / n;
                e[k] = Rgb((int)Math.Round(127.5 + 127.5 * Math.Sin(2 * Math.PI * t)),
                           (int)Math.Round(127.5 + 127.5 * Math.Sin(2 * Math.PI * (2 * t + 0.3))),
                           (int)Math.Round(127.5 + 127.5 * Math.Cos(2 * Math.PI * t)));
            }
            return e;
        }

        static Color32[] RandomEntries(int seed) {
            var random = new System.Random(seed);
            var e = new Color32[256];
            for (int k = 0; k < e.Length; k++) e[k] = Rgb(random.Next(256), random.Next(256), random.Next(256));
            return e;
        }

        static PaletteGradient Sample(string name = "Sample") {
            var g = new PaletteGradient(name);
            g.Add(0, Rgb(0, 7, 100));
            g.Add(160000, Rgb(32, 107, 203));
            g.Add(420000, Rgb(237, 255, 255));
            g.Add(642500, Rgb(255, 170, 0));
            g.Add(857500, Rgb(0, 2, 0));
            return g;
        }

        // ---------------------------------------------------------------- gradient -> table

        [Test]
        public void Lut_EntryIsTheColourAtTheCentreOfItsCell() {
            var g = new PaletteGradient("ramp");
            g.Add(0, Rgb(0, 0, 0));
            g.Add(500000, Rgb(255, 255, 255));
            Color32[] lut = g.BuildLut();
            Assert.AreEqual(256, lut.Length);
            // Entry 31: phase 31.5 / 256, on the way up: 255 * (31.5 / 256) / 0.5 = 62.75.
            AssertColor(Rgb(63, 63, 63), lut[31], "entry 31");
            // Entry 223: phase 223.5 / 256, on the way down to the first stop of the next cycle: 255 * (32.5 / 256) / 0.5 = 64.75.
            AssertColor(Rgb(65, 65, 65), lut[223], "entry 223");
            for (int k = 0; k < 256; k++) Assert.AreEqual(255, lut[k].a, "alpha of entry " + k);
        }

        [Test]
        public void Lut_GradientIsCyclic_LastStopContinuesToFirstStop() {
            var g = new PaletteGradient("cyclic");
            g.Add(250000, Rgb(255, 0, 0));
            g.Add(750000, Rgb(0, 0, 255));
            Color32[] lut = g.BuildLut();
            // Phase 0 is the middle of the segment from blue (0.75) to red (1.25).
            AssertColor(Rgb(128, 0, 127), lut[0], "entry 0", 1);
            AssertColor(Rgb(127, 0, 128), lut[255], "entry 255", 1);
            AssertColor(Rgb(254, 0, 1), lut[64], "entry 64", 1);
            AssertColor(Rgb(1, 0, 254), lut[192], "entry 192", 1);
        }

        [Test]
        public void Lut_StopsAtZeroAndOne_MakeAHardEdge() {
            var g = new PaletteGradient("edge");
            g.Add(0, Rgb(0, 0, 0));
            g.Add(PaletteGradient.Scale, Rgb(255, 255, 255));
            Color32[] lut = g.BuildLut();
            Assert.LessOrEqual(lut[0].r, 1, "the first entry is not mixed with white");
            Assert.GreaterOrEqual(lut[255].r, 254, "the last entry is not mixed with black");
            Assert.AreEqual(128, lut[128].r, 1);
        }

        [Test]
        public void Lut_OneStopIsAFlatColour_NoStopsIsBlack() {
            var g = new PaletteGradient("flat");
            Assert.AreEqual(0, g.BuildLut()[10].r);
            g.Add(300000, Rgb(10, 20, 30));
            foreach (Color32 c in g.BuildLut()) AssertColor(Rgb(10, 20, 30), c, "flat");
        }

        [Test]
        public void FromEntries_256EntriesWithoutTolerance_GiveExactlyThatTable() {
            foreach (int seed in new[] { 1, 2, 3 }) {
                Color32[] entries = RandomEntries(seed);
                var g = PaletteGradient.FromEntries("random", entries, 0);
                Assert.AreEqual(256, g.Count);
                AssertSameLut(entries, g.BuildLut());
            }
        }

        [Test]
        public void Simplify_RemovesStops_AndKeepsTheTableWithinTheTolerance() {
            Color32[] entries = SmoothEntries();
            var full = PaletteGradient.FromEntries("smooth", entries, 0);
            foreach (int tolerance in new[] { 1, 2, 4 }) {
                var g = full.Clone();
                int removed = g.Simplify(tolerance);
                Assert.Greater(removed, 100, "tolerance " + tolerance + ": a smooth table needs few stops");
                Assert.AreEqual(256 - removed, g.Count);
                AssertSameLut(entries, g.BuildLut(), tolerance);
            }
        }

        [Test]
        public void Simplify_RandomTable_StaysWithinTolerance() {
            Color32[] entries = RandomEntries(7);
            var g = PaletteGradient.FromEntries("random", entries, 1);
            Assert.LessOrEqual(g.Count, 256);
            AssertSameLut(entries, g.BuildLut(), 1);
        }

        [Test]
        public void FromEntries_FewEntries_SpreadOverTheCycle() {
            var g = PaletteGradient.FromEntries("four", new[] { Rgb(255, 0, 0), Rgb(0, 255, 0), Rgb(0, 0, 255), Rgb(255, 255, 255) }, 0);
            Assert.AreEqual(4, g.Count);
            Assert.AreEqual(125000, g[0].position);
            Assert.AreEqual(875000, g[3].position);
            Color32[] lut = g.BuildLut();
            AssertColor(Rgb(255, 0, 0), lut[32], "centre of entry 0", 2);
            AssertColor(Rgb(0, 255, 0), lut[96], "centre of entry 1", 2);
        }

        // ---------------------------------------------------------------- editing

        [Test]
        public void Add_KeepsTheStopsSorted_MoveGivesTheNewIndex() {
            var g = new PaletteGradient("edit");
            Assert.AreEqual(0, g.Add(500000, Rgb(1, 1, 1)));
            Assert.AreEqual(0, g.Add(100000, Rgb(2, 2, 2)));
            Assert.AreEqual(2, g.Add(900000, Rgb(3, 3, 3)));
            Assert.AreEqual(2, g.Add(500000, Rgb(4, 4, 4)), "a stop with a used position goes after the older stop");
            Assert.AreEqual(4, g.Count);
            for (int i = 1; i < g.Count; i++) Assert.LessOrEqual(g[i - 1].position, g[i].position);

            int moved = g.Move(0, 950000);
            Assert.AreEqual(3, moved);
            Assert.AreEqual(2, g[moved].r);
            moved = g.Move(moved, -5);
            Assert.AreEqual(0, moved);
            Assert.AreEqual(0, g[0].position, "positions are clamped");
            moved = g.Move(0, PaletteGradient.Scale + 100);
            Assert.AreEqual(PaletteGradient.Scale, g[moved].position);
            for (int i = 1; i < g.Count; i++) Assert.LessOrEqual(g[i - 1].position, g[i].position);

            g.SetColor(1, Rgb(9, 8, 7));
            AssertColor(Rgb(9, 8, 7), g[1].Color, "SetColor");
            Assert.IsTrue(g.RemoveAt(1));
            Assert.AreEqual(3, g.Count);
            Assert.IsFalse(g.RemoveAt(7));
        }

        [Test]
        public void Add_StopsAtTheLimit() {
            var g = new PaletteGradient("full");
            for (int i = 0; i < PaletteGradient.MaxStops; i++) Assert.GreaterOrEqual(g.Add(i * 1000, Rgb(i, i, i)), 0);
            Assert.AreEqual(-1, g.Add(5, Rgb(1, 2, 3)));
            Assert.AreEqual(PaletteGradient.MaxStops, g.Count);
        }

        [Test]
        public void ColorAt_GivesTheInterpolatedColour() {
            var g = new PaletteGradient("at");
            g.Add(0, Rgb(0, 0, 0));
            g.Add(500000, Rgb(200, 100, 50));
            AssertColor(Rgb(100, 50, 25), g.ColorAt(250000), "middle of the first segment");
            AssertColor(Rgb(200, 100, 50), g.ColorAt(500000), "at a stop");
            AssertColor(Rgb(100, 50, 25), g.ColorAt(750000), "middle of the wrap segment");
        }

        [Test]
        public void CloneAndSameAs() {
            var a = Sample();
            var b = a.Clone();
            Assert.IsTrue(a.SameAs(b));
            b.SetColor(2, Rgb(1, 2, 3));
            Assert.IsFalse(a.SameAs(b));
            Assert.IsFalse(a.SameStopsAs(b));
            var c = a.Clone();
            c.name = "Other";
            Assert.IsFalse(a.SameAs(c));
            Assert.IsTrue(a.SameStopsAs(c));
            Assert.IsFalse(a.SameAs(null));
        }

        [Test]
        public void ToPosition_RoundsAndClamps() {
            Assert.AreEqual(0, PaletteGradient.ToPosition(-1));
            Assert.AreEqual(0, PaletteGradient.ToPosition(double.NaN));
            Assert.AreEqual(PaletteGradient.Scale, PaletteGradient.ToPosition(1.5));
            Assert.AreEqual(160000, PaletteGradient.ToPosition(0.16));
            Assert.AreEqual(642500, PaletteGradient.ToPosition(0.6425));
            Assert.AreEqual(1, PaletteGradient.ToPosition(0.0000012));
        }

        [Test]
        public void CleanName_RemovesWhatANameCannotHave() {
            Assert.AreEqual("My palette", PaletteGradient.CleanName("  My   palette \n"));
            Assert.AreEqual("bbold", PaletteGradient.CleanName("<b>bold"));
            Assert.AreEqual("", PaletteGradient.CleanName(" \t "));
            Assert.AreEqual("", PaletteGradient.CleanName(null));
            Assert.AreEqual(PaletteGradient.MaxNameLength, PaletteGradient.CleanName(new string('x', 200)).Length);
            Assert.AreEqual("Càlid 2", PaletteGradient.CleanName("Càlid\u00012"), "a control character is a separator");
        }

        [Test]
        public void Hex_ReadAndWrite() {
            Assert.AreEqual("#0A141E", PaletteGradient.ToHex(Rgb(10, 20, 30)));
            Color32 c;
            Assert.IsTrue(PaletteGradient.TryParseHex("#0a141e", out c));
            AssertColor(Rgb(10, 20, 30), c, "six digits");
            Assert.IsTrue(PaletteGradient.TryParseHex(" FFAA00 ", out c));
            AssertColor(Rgb(255, 170, 0), c, "no number sign");
            Assert.IsTrue(PaletteGradient.TryParseHex("#f80", out c));
            AssertColor(Rgb(255, 136, 0), c, "three digits");
            Assert.IsFalse(PaletteGradient.TryParseHex("#12345", out c));
            Assert.IsFalse(PaletteGradient.TryParseHex("#GGGGGG", out c));
            Assert.IsFalse(PaletteGradient.TryParseHex("", out c));
            Assert.IsFalse(PaletteGradient.TryParseHex(null, out c));
        }

        // ---------------------------------------------------------------- JSON

        [Test]
        public void Json_RoundTripIsExact_IndentedAndCompact() {
            var a = Sample("Ultra \"copy\" \\ 1");
            var b = new PaletteGradient("Edges");
            b.Add(0, Rgb(0, 0, 0));
            b.Add(1, Rgb(1, 2, 3));
            b.Add(123456, Rgb(4, 5, 6));
            b.Add(999999, Rgb(7, 8, 9));
            b.Add(PaletteGradient.Scale, Rgb(255, 255, 255));
            foreach (bool indented in new[] { true, false }) {
                string json = PaletteCodec.ToJson(new List<PaletteGradient> { a, b }, indented);
                var result = PaletteCodec.ParseJson(json);
                Assert.IsNull(result.error, json);
                Assert.AreEqual(2, result.palettes.Count);
                Assert.AreEqual(0, result.skipped);
                Assert.IsTrue(a.SameAs(result.palettes[0]), "first palette, indented " + indented + ":\n" + json);
                Assert.IsTrue(b.SameAs(result.palettes[1]), "second palette, indented " + indented);
            }
        }

        [Test]
        public void Json_UsesTheDocumentedNames() {
            string json = PaletteCodec.ToJson(new List<PaletteGradient> { Sample() }, false);
            StringAssert.Contains("\"format\":\"yafe-palettes\"", json);
            StringAssert.Contains("\"version\":1", json);
            StringAssert.Contains("{\"pos\":0.16,\"color\":\"#206BCB\"}", json);
            StringAssert.Contains("{\"pos\":0.6425,\"color\":\"#FFAA00\"}", json);
            Assert.AreEqual("0", PaletteCodec.PositionText(0));
            Assert.AreEqual("1", PaletteCodec.PositionText(PaletteGradient.Scale));
            Assert.AreEqual("0.000001", PaletteCodec.PositionText(1));
            Assert.AreEqual("0.5", PaletteCodec.PositionText(500000));
        }

        [Test]
        public void Json_DoesNotDependOnTheCulture() {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("es-ES");   // decimal comma
                var a = Sample();
                var result = PaletteCodec.ParseJson(PaletteCodec.ToJson(new List<PaletteGradient> { a }, true));
                Assert.IsTrue(result.Ok, result.error);
                Assert.IsTrue(a.SameAs(result.palettes[0]));
            } finally {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Test]
        public void Json_ReadsOnePaletteObject_AnArray_AndOtherColourForms() {
            var one = PaletteCodec.ParseJson("{\"name\":\"One\",\"stops\":[{\"pos\":0,\"color\":\"#000\"},{\"position\":0.5,\"colour\":[255,128,0]}]}");
            Assert.IsTrue(one.Ok, one.error);
            Assert.AreEqual("One", one.palettes[0].name);
            Assert.AreEqual(2, one.palettes[0].Count);
            AssertColor(Rgb(255, 128, 0), one.palettes[0][1].Color, "array colour");

            var list = PaletteCodec.ParseJson("[{\"name\":\"A\",\"stops\":[{\"pos\":0.9,\"color\":\"#FFFFFF\"},{\"pos\":0.1,\"color\":\"#000000\"}]},"
                                              + "{\"stops\":[{\"pos\":0,\"color\":\"#111111\"},{\"pos\":1,\"color\":\"#222222\"}]}]");
            Assert.IsTrue(list.Ok, list.error);
            Assert.AreEqual(2, list.palettes.Count);
            Assert.AreEqual(100000, list.palettes[0][0].position, "stops are sorted by position");
            Assert.AreEqual("Palette 2", list.palettes[1].name, "a palette without a name gets one");
        }

        [Test]
        public void Json_BadText_GivesAnErrorAndNoException() {
            foreach (string bad in new[] { "{", "[1,2", "{\"palettes\":3}", "nonsense", "{\"palettes\":[{\"name\":\"x\",\"stops\":[]}]}",
                                           "{\"palettes\":[{\"name\":\"x\",\"stops\":[{\"pos\":0,\"color\":\"#000000\"}]}]}", "{\"a\":\"\\q\"}" }) {
                var result = PaletteCodec.ParseJson(bad);
                Assert.IsFalse(result.Ok, bad);
                Assert.IsFalse(string.IsNullOrEmpty(result.error), bad);
            }
            var partly = PaletteCodec.ParseJson("{\"palettes\":[{\"name\":\"bad\",\"stops\":[]},{\"name\":\"good\",\"stops\":["
                                                + "{\"pos\":0,\"color\":\"#000000\"},{\"pos\":0.5,\"color\":\"#FFFFFF\"},{\"pos\":\"x\",\"color\":\"#FFFFFF\"}]}]}");
            Assert.IsTrue(partly.Ok);
            Assert.AreEqual(1, partly.palettes.Count);
            Assert.AreEqual(1, partly.skipped);
            Assert.AreEqual(2, partly.palettes[0].Count, "a stop without a number position is left out");
        }

        [Test]
        public void Json_MoreStopsThanAPaletteHolds_KeepsTheColours() {
            var sb = new System.Text.StringBuilder("{\"name\":\"Big\",\"stops\":[");
            int n = 1000;
            for (int i = 0; i < n; i++) {
                if (i > 0) sb.Append(',');
                int v = (int)Math.Round(127.5 + 127.5 * Math.Sin(2 * Math.PI * i / n));
                sb.Append("{\"pos\":").Append((i / (double)n).ToString("0.######", CultureInfo.InvariantCulture))
                  .Append(",\"color\":[").Append(v).Append(",0,").Append(255 - v).Append("]}");
            }
            sb.Append("]}");
            var result = PaletteCodec.ParseJson(sb.ToString());
            Assert.IsTrue(result.Ok, result.error);
            var g = result.palettes[0];
            Assert.LessOrEqual(g.Count, PaletteGradient.MaxStops);
            Color32[] lut = g.BuildLut();
            for (int k = 0; k < 256; k++) {
                int expected = (int)Math.Round(127.5 + 127.5 * Math.Sin(2 * Math.PI * (k + 0.5) / 256));
                Assert.AreEqual(expected, lut[k].r, 3, "entry " + k);
            }
        }

        // ---------------------------------------------------------------- Fractint .map

        [Test]
        public void Map_256Lines_GiveThatTable() {
            Color32[] entries = SmoothEntries();
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < entries.Length; k++) {
                sb.Append(entries[k].r).Append(' ').Append(entries[k].g).Append("  ").Append(entries[k].b);
                if (k == 0) sb.Append("   first colour");
                sb.Append(k % 2 == 0 ? "\n" : "\r\n");
            }
            var result = PaletteCodec.Parse(sb.ToString(), "/some/folder/Blue Fire.map");
            Assert.IsTrue(result.Ok, result.error);
            Assert.AreEqual("map", result.format);
            Assert.AreEqual("Blue Fire", result.palettes[0].name);
            Assert.Less(result.palettes[0].Count, 200, "stops that a straight segment replaces are removed");
            AssertSameLut(entries, result.palettes[0].BuildLut(), PaletteCodec.MapTolerance);
        }

        [Test]
        public void Map_IgnoresOtherLines_AndNeedsTwoColours() {
            var result = PaletteCodec.ParseMap("; a comment\n\n0 0 0\n255 300 0\nabc\n255 255 255 white\n10,20,30\n", "");
            Assert.IsTrue(result.Ok, result.error);
            Assert.AreEqual("Imported map", result.palettes[0].name);
            Assert.AreEqual(3, result.palettes[0].Count, "a line with a value over 255 is not a colour line");
            Assert.IsFalse(PaletteCodec.ParseMap("1 2 3\n", "x").Ok);
            Assert.IsFalse(PaletteCodec.ParseMap("hello world\n", "x").Ok);
        }

        // ---------------------------------------------------------------- Ultra Fractal gradient

        const string UgrText =
            "Default {\n" +
            "gradient:\n" +
            "  title=\"Default Muted\" smooth=yes rotation=0\n" +
            "  index=0 color=6555392 index=64 color=13331232\n" +
            "  index=168 color=16777197 index=257\n" +
            "  color=43775 index=343 color=512\n" +
            "opacity:\n" +
            "  smooth=no index=0 opacity=255 index=200 opacity=0\n" +
            "}\n" +
            "\n" +
            "; a comment between the entries\n" +
            "Second {\n" +
            "gradient:\n" +
            "  smooth=no index=-100 color=255 index=408 color=65280\n" +
            "}\n" +
            "Empty {\n" +
            "gradient:\n" +
            "  index=5 color=1\n" +
            "}\n";

        [Test]
        public void Ugr_ReadsIndexAndColourPairs() {
            var result = PaletteCodec.Parse(UgrText, "pack.ugr");
            Assert.IsTrue(result.Ok, result.error);
            Assert.AreEqual("ugr", result.format);
            Assert.AreEqual(2, result.palettes.Count);
            Assert.AreEqual(1, result.skipped, "an entry with one colour is not a palette");

            var g = result.palettes[0];
            Assert.AreEqual("Default Muted", g.name, "the title is the name");
            Assert.AreEqual(5, g.Count);
            int[] positions = { 0, 160000, 420000, 642500, 857500 };
            Color32[] colors = { Rgb(0, 7, 100), Rgb(32, 107, 203), Rgb(237, 255, 255), Rgb(255, 170, 0), Rgb(0, 2, 0) };
            for (int i = 0; i < 5; i++) {
                Assert.AreEqual(positions[i], g[i].position, "position of stop " + i);
                AssertColor(colors[i], g[i].Color, "colour of stop " + i);
            }

            var second = result.palettes[1];
            Assert.AreEqual("Second", second.name, "without a title the entry name is the name");
            Assert.AreEqual(2, second.Count);
            Assert.AreEqual(20000, second[0].position, "index 408 is index 8");
            AssertColor(Rgb(0, 255, 0), second[0].Color, "green");
            Assert.AreEqual(750000, second[1].position, "index -100 is index 300");
            AssertColor(Rgb(255, 0, 0), second[1].Color, "red");
        }

        [Test]
        public void Ugr_TextWithoutAGradient_GivesAnError() {
            Assert.IsFalse(PaletteCodec.ParseUgr("Name {\nfractal:\n  title=\"x\"\n}\n").Ok);
            Assert.IsFalse(PaletteCodec.ParseUgr("no brackets here").Ok);
            Assert.IsFalse(PaletteCodec.ParseUgr("Open {\ngradient:\n index=0 color=").Ok);
        }

        // ---------------------------------------------------------------- format choice

        [Test]
        public void Parse_ChoosesTheFormat() {
            string json = PaletteCodec.ToJson(new List<PaletteGradient> { Sample() }, true);
            Assert.AreEqual("json", PaletteCodec.Parse(json, "palettes.JSON").format);
            Assert.AreEqual("json", PaletteCodec.Parse("\uFEFF" + json, "no-extension").format);
            Assert.IsTrue(PaletteCodec.Parse("\uFEFF" + json, null).Ok);
            Assert.AreEqual("ugr", PaletteCodec.Parse(UgrText, "export.txt").format);
            Assert.AreEqual("map", PaletteCodec.Parse("0 0 0\n255 255 255\n", "colours.txt").format);
            var bad = PaletteCodec.Parse("not a palette", "x.txt");
            Assert.IsFalse(bad.Ok);
            Assert.IsFalse(string.IsNullOrEmpty(bad.error));
            Assert.IsFalse(PaletteCodec.Parse("", "x.json").Ok);
            Assert.IsFalse(PaletteCodec.Parse(new string(' ', PaletteCodec.MaxTextLength + 1), "x.json").Ok);
        }

        // ---------------------------------------------------------------- link code

        [Test]
        public void LinkCode_RoundTripIsExact() {
            var a = Sample();
            a.Add(PaletteGradient.Scale, Rgb(255, 254, 253));
            string code = PaletteCodec.ToLinkCode(a);
            Assert.AreEqual(1 + 8 * a.Count, code.Length);
            Assert.IsTrue(PaletteCodec.IsLinkCode(code), code);
            Assert.AreEqual(code, Uri.EscapeDataString(code), "the code needs no escape in a URL");
            var b = PaletteCodec.FromLinkCode("Sample", code);
            Assert.IsNotNull(b);
            Assert.IsTrue(a.SameAs(b));
            AssertSameLut(a.BuildLut(), b.BuildLut());
        }

        [Test]
        public void LinkCode_FullPaletteFitsTheLimit() {
            var g = PaletteGradient.FromEntries("full", RandomEntries(5), 0);
            string code = PaletteCodec.ToLinkCode(g);
            Assert.AreEqual(PaletteCodec.MaxLinkCodeLength, code.Length);
            Assert.IsTrue(g.SameStopsAs(PaletteCodec.FromLinkCode("full", code)));
        }

        [Test]
        public void LinkCode_BadCodesGiveNull() {
            string good = PaletteCodec.ToLinkCode(Sample());
            Assert.IsNull(PaletteCodec.FromLinkCode("x", null));
            Assert.IsNull(PaletteCodec.FromLinkCode("x", ""));
            Assert.IsNull(PaletteCodec.FromLinkCode("x", "2" + good.Substring(1)), "another version");
            Assert.IsNull(PaletteCodec.FromLinkCode("x", good.Substring(0, good.Length - 3)), "cut code");
            Assert.IsNull(PaletteCodec.FromLinkCode("x", good.Substring(0, 9)), "one stop");
            Assert.IsNull(PaletteCodec.FromLinkCode("x", good.Substring(0, 5) + "+" + good.Substring(6)), "a character that is not URL-safe");
            // A position over the scale: the first three bytes are 0xFF.
            Assert.IsNull(PaletteCodec.FromLinkCode("x", "1" + "____AAAA" + "AAAAAAAA"));
            Assert.IsNull(PaletteCodec.ToLinkCode(new PaletteGradient("empty")));
        }

        // ---------------------------------------------------------------- store

        static PaletteStore NewStore() {
            var store = new PaletteStore(TestKey);
            store.IsReservedName = name => string.Equals(name, "Fire", StringComparison.OrdinalIgnoreCase);
            store.Load();
            return store;
        }

        [Test]
        public void Store_SavesAndLoadsFromPlayerPrefs() {
            var store = NewStore();
            Assert.AreEqual(0, store.Count);
            string problem;
            int index = store.Save(Sample("First"), -1, out problem);
            Assert.AreEqual(0, index, problem);
            Assert.AreEqual(1, store.Save(Sample("Second"), -1, out problem), problem);
            Assert.IsTrue(PlayerPrefs.HasKey(TestKey));

            var again = NewStore();
            Assert.AreEqual(2, again.Count);
            Assert.AreEqual("First", again.NameAt(0));
            Assert.IsTrue(Sample("Second").SameAs(again.Get(1)));

            Assert.IsTrue(again.Delete(0));
            Assert.IsTrue(again.Delete(0));
            Assert.IsFalse(again.Delete(0));
            Assert.IsFalse(PlayerPrefs.HasKey(TestKey), "an empty list removes the key");
            Assert.AreEqual(0, NewStore().Count);
        }

        [Test]
        public void Store_GetGivesACopy() {
            var store = NewStore();
            string problem;
            store.Save(Sample("Copy"), -1, out problem);
            var g = store.Get(0);
            g.SetColor(0, Rgb(1, 1, 1));
            g.name = "Changed";
            Assert.IsTrue(Sample("Copy").SameAs(store.Get(0)));
        }

        // The palette of a link is in the colormap lists but not in the store.
        [Test]
        public void Store_DoesNotUseTheNameOfATemporaryPalette() {
            var store = NewStore();
            store.IsNameInUse = name => string.Equals(name, "From Link", StringComparison.OrdinalIgnoreCase);
            string problem;
            Assert.AreEqual(-1, store.Save(Sample("from link"), -1, out problem));
            StringAssert.Contains("from link", problem);
            Assert.AreEqual("From Link 2", store.UniqueName("From Link"));
            store.IsNameInUse = null;
            Assert.AreEqual(0, store.Save(Sample("From Link"), -1, out problem), problem);
            // A saved palette with that name is not lost.
            store.IsNameInUse = name => string.Equals(name, "From Link", StringComparison.OrdinalIgnoreCase);
            store.Load();
            Assert.AreEqual("From Link 2", store.NameAt(0));
        }

        [Test]
        public void Store_RefusesPalettesItCannotKeep() {
            var store = NewStore();
            string problem;
            Assert.AreEqual(0, store.Save(Sample("Mine"), -1, out problem));

            Assert.AreEqual(-1, store.Save(Sample(""), -1, out problem));
            StringAssert.Contains("name", problem);
            Assert.AreEqual(-1, store.Save(Sample("fire"), -1, out problem), "the name of a built-in colormap");
            StringAssert.Contains("built-in", problem);
            Assert.AreEqual(-1, store.Save(Sample("MINE"), -1, out problem), "a used name, also with other letter case");
            Assert.AreEqual(-1, store.Save(Sample("a <b> name"), -1, out problem), "a name that is not clean");
            var oneStop = new PaletteGradient("One");
            oneStop.Add(0, Rgb(1, 2, 3));
            Assert.AreEqual(-1, store.Save(oneStop, -1, out problem));
            Assert.AreEqual(-1, store.Save(null, -1, out problem));
            Assert.AreEqual(1, store.Count);

            // The palette can keep its own name, and change its letter case.
            Assert.AreEqual(0, store.Save(Sample("MINE"), 0, out problem), problem);
            Assert.AreEqual("MINE", store.NameAt(0));
        }

        [Test]
        public void Store_HasALimitForPalettesAndStops() {
            var store = NewStore();
            string problem;
            for (int i = 0; i < PaletteStore.MaxPalettes; i++) {
                Assert.AreEqual(i, store.Save(Sample("P" + i), -1, out problem), problem);
            }
            Assert.AreEqual(-1, store.Save(Sample("One more"), -1, out problem));
            StringAssert.Contains("full", problem);
            Assert.AreEqual(3, store.Save(Sample("Replaced"), 3, out problem), "a full list still accepts a change");

            var other = NewStore();
            for (int i = other.Count - 1; i >= 0; i--) other.Delete(i);
            var big = PaletteGradient.FromEntries("Big", RandomEntries(3), 0);
            int saved = 0;
            for (int i = 0; i < 20; i++) {
                big.name = "Big " + i;
                if (other.Save(big, -1, out problem) >= 0) saved++;
            }
            Assert.AreEqual(PaletteStore.MaxTotalStops / 256, saved);
            Assert.LessOrEqual(other.TotalStops, PaletteStore.MaxTotalStops);
        }

        [Test]
        public void Store_TellsAboutChangesAndRenames() {
            var store = NewStore();
            var events = new List<string>();
            store.Changed += (oldName, newName) => events.Add((oldName ?? "-") + ">" + (newName ?? "-"));
            string problem;
            store.Save(Sample("A"), -1, out problem);
            store.Save(Sample("B"), 0, out problem);
            var changed = Sample("B");
            changed.SetColor(0, Rgb(9, 9, 9));
            store.Save(changed, 0, out problem);
            store.Delete(0);
            CollectionAssert.AreEqual(new[] { "->-", "A>B", "->-", "->-" }, events);
        }

        [Test]
        public void Store_UniqueName() {
            var store = NewStore();
            string problem;
            store.Save(Sample("Sunset"), -1, out problem);
            store.Save(Sample("Sunset 2"), -1, out problem);
            Assert.AreEqual("sunset 3", store.UniqueName("sunset"), "letter case does not make a name free");
            Assert.AreEqual("Sunset", store.UniqueName("Sunset", 0), "the palette at the index keeps its name");
            Assert.AreEqual("Fire 2", store.UniqueName("Fire"), "the name of a built-in colormap is not free");
            Assert.AreEqual("Palette", store.UniqueName("  "));
            string longName = new string('n', 40);
            store.Save(Sample(PaletteGradient.CleanName(longName)), -1, out problem);
            string unique = store.UniqueName(longName);
            Assert.LessOrEqual(unique.Length, PaletteGradient.MaxNameLength);
            Assert.IsTrue(unique.EndsWith(" 2", StringComparison.Ordinal), unique);
        }

        [Test]
        public void Store_Import_AddsNewPalettes_AndDoesNotAddTheSameOneAgain() {
            var store = NewStore();
            string problem;
            store.Save(Sample("Keep"), -1, out problem);
            var other = Sample("Keep");
            other.SetColor(1, Rgb(1, 1, 1));
            var one = new PaletteGradient("One stop");
            one.Add(0, Rgb(1, 1, 1));
            int notAdded, first;
            int added = store.Import(new List<PaletteGradient> { Sample("Keep"), other, Sample("New"), one, null }, out notAdded, out first);
            Assert.AreEqual(2, added);
            Assert.AreEqual(2, notAdded);
            Assert.AreEqual(0, first, "the equal palette that was in the list");
            CollectionAssert.AreEqual(new[] { "Keep", "Keep 2", "New" }, store.Names());
            Assert.IsTrue(other.SameStopsAs(store.Get(1)));
            Assert.AreEqual(3, NewStore().Count, "the import is saved");

            added = store.Import(new List<PaletteGradient> { Sample("New") }, out notAdded, out first);
            Assert.AreEqual(0, added);
            Assert.AreEqual(2, first);
        }

        [Test]
        public void Store_ExportIsAFileTheImportReads() {
            var store = NewStore();
            string problem;
            store.Save(Sample("A"), -1, out problem);
            store.Save(Sample("B"), -1, out problem);
            var one = PaletteCodec.Parse(store.ExportJson(1), "b.json");
            Assert.AreEqual(1, one.palettes.Count);
            Assert.AreEqual("B", one.palettes[0].name);
            var all = PaletteCodec.Parse(store.ExportJson(-1), "all.json");
            Assert.AreEqual(2, all.palettes.Count);
        }

        [Test]
        public void Store_Load_SurvivesBadSavedText() {
            PlayerPrefs.SetString(TestKey, "{ not json");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("saved palettes could not be read"));
            Assert.AreEqual(0, NewStore().Count);

            // Saved names that are not usable any more get a new name.
            PlayerPrefs.SetString(TestKey, "{\"palettes\":[{\"name\":\"Fire\",\"stops\":[{\"pos\":0,\"color\":\"#000000\"},{\"pos\":0.5,\"color\":\"#FFFFFF\"}]},"
                                           + "{\"name\":\"Twin\",\"stops\":[{\"pos\":0,\"color\":\"#000000\"},{\"pos\":0.5,\"color\":\"#FFFFFF\"}]},"
                                           + "{\"name\":\"twin\",\"stops\":[{\"pos\":0,\"color\":\"#000000\"},{\"pos\":0.5,\"color\":\"#FF0000\"}]}]}");
            var store = NewStore();
            CollectionAssert.AreEqual(new[] { "Fire 2", "Twin", "twin 2" }, store.Names());
        }

        // ---- the file of the browser build (Scripts/test_storage.js tests two tabs) ----

        PaletteStore NewFileStore() {
            var store = new PaletteStore(TestKey, directory);
            store.Load();
            return store;
        }

        [Test]
        public void File_KeepsThePalettesOutOfPlayerPrefs() {
            var store = NewFileStore();
            string problem;
            Assert.AreEqual(0, store.Save(Sample("First"), -1, out problem), problem);
            Assert.AreEqual(1, store.Save(Sample("Second"), -1, out problem), problem);
            Assert.IsFalse(PlayerPrefs.HasKey(TestKey), "nothing in the settings file");
            var again = NewFileStore();
            CollectionAssert.AreEqual(new[] { "First", "Second" }, again.Names());
            Assert.IsTrue(Sample("Second").SameAs(again.Get(1)));
            Assert.IsTrue(again.Delete(0));
            Assert.IsTrue(again.Delete(0));
            Assert.AreEqual(0, NewFileStore().Count);
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();   // an empty list is not a list that cannot be read
        }

        [Test]
        public void File_ReadsThePalettesOfAnEarlierVersionOneTime() {
            var old = NewStore();
            string problem;
            old.Save(Sample("A"), -1, out problem);
            old.Save(Sample("B"), -1, out problem);
            string text = PlayerPrefs.GetString(TestKey);

            var store = NewFileStore();
            CollectionAssert.AreEqual(new[] { "A", "B" }, store.Names());
            Assert.IsTrue(Sample("A").SameAs(store.Get(0)));
            Assert.AreEqual(text, PlayerPrefs.GetString(TestKey), "the earlier version still has its palettes");

            // A palette that is deleted later does not come back from the old copy.
            store.Delete(0);
            CollectionAssert.AreEqual(new[] { "B" }, NewFileStore().Names());
            store.Delete(0);
            Assert.AreEqual(0, NewFileStore().Count, "also when it was the last one");
        }

        [Test]
        public void File_ReadsWhatTheEarlierVersionSavesLater() {
            var old = NewStore();
            string problem;
            old.Save(Sample("A"), -1, out problem);
            NewFileStore().Save(Sample("New"), -1, out problem);
            old.Save(Sample("C"), -1, out problem);
            CollectionAssert.AreEqual(new[] { "A", "New", "C" }, NewFileStore().Names(), "A is there one time");
            System.IO.File.Delete(System.IO.Path.Combine(directory, PaletteStore.FileName));
            CollectionAssert.AreEqual(new[] { "A", "C" }, NewFileStore().Names(), "without the file, the old copy is read again");
        }

        // YAFEStorage.jslib writes the keys of the deleted entries in the list files.
        [Test]
        public void File_TheDeletedKeysChangeNothing() {
            string problem, error;
            var store = NewFileStore();
            store.Save(Sample("A"), -1, out problem);
            string text = store.ExportJson(-1);
            text = text.Substring(0, text.LastIndexOf('}')) + ",\"deleted\":[\"b\"]}";
            Assert.IsTrue(BookmarkFile.Write(directory, PaletteStore.FileName, text, out error), error);
            CollectionAssert.AreEqual(new[] { "A" }, NewFileStore().Names());

            var bookmarks = BookmarkStore.FromJson("{\"version\":1,\"bookmarks\":[{\"id\":\"a\",\"name\":\"n\",\"hash\":\"v=1&t=cpu2d&mx=0\","
                                                   + "\"created\":1,\"thumb\":\"\"}],\"deleted\":[\"b\"]}", out var report);
            Assert.AreEqual(1, bookmarks.Count);
            Assert.IsFalse(report.unreadable);
            Assert.AreEqual(0, report.repaired + report.dropped);
        }
    }
}
