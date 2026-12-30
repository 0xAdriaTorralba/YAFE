using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.Tests.Localization {

    // The texts of the interface in the three languages (docs/design/LANGUAGES.md).
    public class LocTests {

        bool hadChoice;
        string choice;

        [SetUp]
        public void SetUp() {
            hadChoice = PlayerPrefs.HasKey(Loc.PrefKey);
            choice = PlayerPrefs.GetString(Loc.PrefKey, "");
            PlayerPrefs.DeleteKey(Loc.PrefKey);
            Loc.SimulatedSystem = Language.English;
            Loc.Reload();
        }

        [TearDown]
        public void TearDown() {
            if (hadChoice) PlayerPrefs.SetString(Loc.PrefKey, choice); else PlayerPrefs.DeleteKey(Loc.PrefKey);
            Loc.SimulatedSystem = Language.English;
            Loc.Pseudo = false;
            Loc.Reload();
            Loc.ClearMissing();
        }

        static IEnumerable<string> Keys() {
            var cells = LocTable.Cells;
            for (int i = 0; i < cells.Count; i += LocTable.Columns) yield return cells[i];
        }

        // ---- the table ----

        [Test]
        public void EveryKeyHasATextInEveryLanguage() {
            Assert.AreEqual(0, LocTable.Cells.Count % LocTable.Columns, "a row is not complete");
            var bad = new List<string>();
            foreach (string key in Keys()) {
                foreach (var l in new[] { Language.Catalan, Language.Spanish }) {
                    if (string.IsNullOrWhiteSpace(LocTable.Find(l, key))) bad.Add(Loc.Code(l) + ": " + key);
                }
            }
            CollectionAssert.IsEmpty(bad);
        }

        [Test]
        public void NoKeyIsTwoTimesInTheTable() {
            CollectionAssert.IsEmpty(Keys().GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key));
        }

        // The values {0}, {1} of a text are in all its translations.
        [Test]
        public void TranslationsHaveTheValuesOfTheKey() {
            var bad = new List<string>();
            Func<string, string> values = t => string.Join(" ", Regex.Matches(t, @"\{\d\}").Cast<Match>().Select(m => m.Value).OrderBy(v => v));
            foreach (string key in Keys()) {
                foreach (var l in new[] { Language.Catalan, Language.Spanish }) {
                    if (values(key) != values(LocTable.Find(l, key))) bad.Add(Loc.Code(l) + ": " + key);
                }
            }
            CollectionAssert.IsEmpty(bad);
        }

        // A translation starts and ends as its key: no lost space, ellipsis or full stop.
        [Test]
        public void TranslationsEndAsTheKey() {
            var bad = new List<string>();
            foreach (string key in Keys()) {
                string en = Loc.English(key);
                foreach (var l in new[] { Language.Catalan, Language.Spanish }) {
                    string t = LocTable.Find(l, key);
                    foreach (string end in new[] { "…", ".", "?", ":" }) {
                        if (en.EndsWith(end, StringComparison.Ordinal) != t.EndsWith(end, StringComparison.Ordinal)) bad.Add(Loc.Code(l) + ": " + t);
                    }
                    if (t != t.Trim() || t.Contains("  ")) bad.Add(Loc.Code(l) + " (spaces): " + t);
                }
            }
            CollectionAssert.IsEmpty(bad);
        }

        // The Ubuntu font of the interface has every character of the three languages.
        [Test]
        public void TheFontHasEveryCharacter() {
            var bad = new HashSet<char>();
            foreach (string path in new[] { "Assets/Fonts/Ubuntu-Regular.ttf", "Assets/Fonts/Ubuntu-Medium.ttf" }) {
                var font = AssetDatabase.LoadAssetAtPath<Font>(path);
                Assert.IsNotNull(font, path);
                foreach (string cell in LocTable.Cells) {
                    foreach (char c in cell + cell.ToUpperInvariant()) if (!font.HasCharacter(c)) bad.Add(c);
                }
            }
            CollectionAssert.IsEmpty(bad.Select(c => c + " U+" + ((int)c).ToString("X4")));
        }

        // ---- the code ----

        static IEnumerable<string> Sources() {
            foreach (string pattern in new[] { "*.cs", "*.jslib" }) {
                foreach (string f in Directory.GetFiles(Application.dataPath, pattern, SearchOption.AllDirectories)) {
                    string p = f.Replace('\\', '/');
                    if (p.Contains("/YAFE/") || p.Contains("/Baseline/") || p.Contains("/Plugins/WebGL/")) {
                        if (!p.Contains("/Tests/") && !p.Contains("/YAFE/Localization/")) yield return p;
                    }
                }
            }
        }

        static string Unescape(string literal) {
            return Regex.Unescape(literal);
        }

        // Every text that the code asks for with a literal is in the table: Loc.T("..."), Loc.T(a ? "..." : "..."), Loc.Count(n, "...", "...").
        [Test]
        public void TheTableHasEveryKeyOfTheCode() {
            var bad = new List<string>();
            int found = 0;
            foreach (string file in Sources()) {
                string s = File.ReadAllText(file);
                // Loc.T, Loc.Count and the helpers that pass their text to them.
                foreach (Match m in Regex.Matches(s, @"\b(?:Loc\.(T|Count)|NotSaved|HelpSection|Log(?:Switch|Number))\(")) {
                    foreach (string literal in Literals(s, m.Index + m.Length, m.Groups[1].Value == "Count")) {
                        found++;
                        string key = Unescape(literal);
                        // "|fog" is added to a word that the code has in a variable.
                        if (key.StartsWith("|", StringComparison.Ordinal)) continue;
                        if (!LocTable.Has(key)) bad.Add(Path.GetFileName(file) + ": " + key);
                    }
                }
            }
            Assert.Greater(found, 150, "the search does not find the texts of the code");
            CollectionAssert.IsEmpty(bad);
        }

        // The string literals of the first argument (all arguments for Count), without those of calls inside it.
        static IEnumerable<string> Literals(string s, int i, bool all) {
            int depth = 1;
            bool first = true;
            for (; i < s.Length && depth > 0; i++) {
                char c = s[i];
                if (c == '"') {
                    int e = i + 1;
                    while (s[e] != '"') e += s[e] == '\\' ? 2 : 1;
                    if (depth == 1 && (first || all)) yield return s.Substring(i + 1, e - i - 1);
                    i = e;
                } else if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == ',' && depth == 1) first = false;
            }
        }

        // Short names that Swatches.ShortName makes from the names of the colour modes, and the name of an enum value
        // (DeepZoomMode.Auto), and the export rows ("Export " + view + " image").
        static readonly string[] MadeInCode = { "Sin", "Cos", "Tan", "Trap point", "Trap line", "Auto",
            "Export Mandelbrot image", "Export Julia image" };

        // A key that no code has is a text that nobody sees, or a text that changed in the code only.
        [Test]
        public void EveryKeyIsInTheCode() {
            string code = string.Join("\n", Sources().Select(File.ReadAllText));
            var bad = new List<string>();
            foreach (string key in Keys()) {
                if (MadeInCode.Contains(key)) continue;
                string word = Loc.English(key).Replace("\\", "\\\\").Replace("\"", "\\\"");
                // "Phoenix p (real part)": the label ends before the bracket. "EThe file ...": an error of a jslib.
                bool used = code.Contains("\"" + word + "\"") || code.Contains("\"" + word + " (") || code.Contains("\"E" + word + "\"")
                    || code.Contains("\"" + word.Replace("…", "\\u2026") + "\"") || code.Contains("\"" + key + "\"");
                if (!used) bad.Add(key);
            }
            CollectionAssert.IsEmpty(bad);
        }

        // The loading screen of the page has its own texts: the app is not there yet.
        [Test]
        public void TheLoadingScreenHasEveryLanguage() {
            string page = File.ReadAllText(Path.Combine(Application.dataPath, "WebGLTemplates/YAFE/index.html"));
            foreach (var l in Loc.All) {
                var row = Regex.Match(page, "\\b" + Loc.Code(l) + ": \\{([^}]*)\\}");
                Assert.IsTrue(row.Success, Loc.Code(l));
                foreach (string name in new[] { "loading", "starting", "label", "copy" }) {
                    Assert.IsTrue(Regex.IsMatch(row.Groups[1].Value, name + ": \"[^\"]+\""), Loc.Code(l) + " " + name);
                }
            }
        }

        // ---- the language in use ----

        [Test]
        public void TheSystemLanguageIsTheDefault() {
            foreach (var l in Loc.All) {
                Loc.SimulatedSystem = l;
                Loc.Reload();
                Assert.AreEqual(l, Loc.Current);
                Assert.IsNull(Loc.Choice);
            }
        }

        [Test]
        public void TheChoiceIsSavedAndWins() {
            int changes = 0;
            Action count = () => changes++;
            Loc.Changed += count;
            try {
                Loc.Choice = Language.Catalan;
                Assert.AreEqual("ca", PlayerPrefs.GetString(Loc.PrefKey));
                Assert.AreEqual(1, changes);
                Loc.SimulatedSystem = Language.Spanish;
                Loc.Reload();
                Assert.AreEqual(Language.Catalan, Loc.Current, "the choice wins over the system");
                Loc.Choice = null;
                Assert.IsFalse(PlayerPrefs.HasKey(Loc.PrefKey));
                Assert.AreEqual(Language.Spanish, Loc.Current, "back to the system");
                Assert.AreEqual(2, changes);
                Loc.Choice = Language.Spanish;
                Assert.AreEqual(2, changes, "the same language: nothing to build again");
            } finally {
                Loc.Changed -= count;
            }
        }

        [TestCase("ca-ES", Language.Catalan)]
        [TestCase("es_MX", Language.Spanish)]
        [TestCase("EN", Language.English)]
        public void TagsGiveALanguage(string tag, Language expected) { Assert.AreEqual(expected, Loc.FromCode(tag)); }

        [TestCase("fr")]
        [TestCase("")]
        [TestCase(null)]
        [TestCase("cab")]
        public void OtherTagsGiveNone(string tag) { Assert.IsNull(Loc.FromCode(tag)); }

        [Test]
        public void TextsWithValuesAndContext() {
            Loc.Choice = Language.Catalan;
            Assert.AreEqual("Desa", Loc.T("Save"));
            Assert.AreEqual("S'ha desat «Foc».", Loc.T("Saved '{0}'.", "Foc"));
            Assert.AreEqual("Llum", Loc.T("Light"));
            Assert.AreEqual("Lleugera", Loc.T("Light|fog"));
            Assert.AreEqual("S'ha importat 1 paleta.", Loc.Count(1, "Imported {0} palette.", "Imported {0} palettes."));
            Assert.AreEqual("S'han importat 3 paletes.", Loc.Count(3, "Imported {0} palette.", "Imported {0} palettes."));
            Loc.Choice = Language.English;
            Assert.AreEqual("Light", Loc.T("Light|fog"), "the context is never shown");
            Assert.AreEqual("|Re(z^d)| + i Im(z^d) + c.", Loc.T("|Re(z^d)| + i Im(z^d) + c."), "the bars of a formula stay");
        }

        [Test]
        public void AKeyThatIsNotInTheTableIsRecorded() {
            Loc.ClearMissing();
            Loc.Choice = Language.Spanish;
            Assert.AreEqual("No such text", Loc.T("No such text"));
            CollectionAssert.AreEqual(new[] { "No such text" }, Loc.Missing);
        }
    }
}
