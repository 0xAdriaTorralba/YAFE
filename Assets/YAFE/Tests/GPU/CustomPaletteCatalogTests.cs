using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    // Custom palettes (colour palette editor) in the GPU catalog: colour modes after the built-in modes, and a
    // palette texture whose texels are the table of the palette.
    public class CustomPaletteCatalogTests {

        [TearDown]
        public void TearDown() {
            FractalCatalog.SetCustomPalettes(new string[0], new List<Color32[]>());
        }

        static Color32[] Table(int seed) {
            var random = new System.Random(seed);
            var t = new Color32[PaletteLibrary.Width];
            for (int k = 0; k < t.Length; k++) t[k] = new Color32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255);
            return t;
        }

        static void Set(params object[] nameThenTable) {
            var names = new List<string>();
            var tables = new List<Color32[]>();
            for (int k = 0; k < nameThenTable.Length; k += 2) {
                names.Add((string)nameThenTable[k]);
                tables.Add((Color32[])nameThenTable[k + 1]);
            }
            FractalCatalog.SetCustomPalettes(names, tables);
        }

        [Test]
        public void CustomPalettes_AreColourModesAfterTheBuiltInModes() {
            List<string> builtIn = FractalCatalog.ColorModeNames();
            int palettes = FractalCatalog.Palettes.Length;
            Assert.AreEqual(0, FractalCatalog.CustomPaletteNames().Count);

            Set("Sunset", Table(1), "Ice", Table(2));
            List<string> names = FractalCatalog.ColorModeNames();
            CollectionAssert.AreEqual(builtIn.Concat(new[] { "Sunset", "Ice" }).ToList(), names);
            Assert.AreEqual(names.Count, names.Distinct().Count());
            CollectionAssert.AreEqual(new[] { "Sunset", "Ice" }, FractalCatalog.CustomPaletteNames());
            Assert.AreEqual(palettes, FractalCatalog.Palettes.Length, "the built-in palette list (3D page) does not change");

            ColorMode2D mode = FractalCatalog.FindColorMode("Ice");
            Assert.AreEqual("Ice", mode.DisplayName);
            Assert.AreEqual(ColorModeKind.SmoothTexture, mode.Kind);
            Assert.IsTrue(mode.IsCustom);
            Assert.IsFalse(mode.IsLegacy);
            Assert.IsFalse(mode.NeedsOrbitTrap);
            PaletteDefinition palette = FractalCatalog.FindPalette(mode.PaletteName);
            Assert.AreEqual(FractalCatalog.CustomPalettePrefix + "Ice", palette.Name);
            Color32[] expected = Table(2);
            for (int k = 0; k < expected.Length; k++) Assert.AreEqual(expected[k].g, palette.Lut[k].g, "entry " + k);

            foreach (var c in FractalCatalog.ColorModes2D) Assert.IsFalse(c.IsCustom, c.DisplayName);
            foreach (var p in FractalCatalog.Palettes) Assert.IsNull(p.Lut, p.Name);
        }

        // The swatch of a colour mode (YAFE.UI.Swatches) reads the palette with Evaluate.
        [Test]
        public void ACustomPalette_CanBeEvaluated() {
            Color32[] table = Table(3);
            Set("Swatch", table);
            PaletteDefinition palette = FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "Swatch");
            foreach (int k in new[] { 0, 100, PaletteLibrary.Width - 1 }) {
                Assert.AreEqual((Color)table[k], PaletteLibrary.Evaluate(palette, k / (PaletteLibrary.Width - 1f)), "entry " + k);
            }
            Assert.AreEqual((Color)table[0], PaletteLibrary.Evaluate(palette, -1f));
        }

        [Test]
        public void ARemovedPalette_FallsBackToTheFirstColourMode() {
            Set("Gone", Table(1));
            Assert.AreEqual("Gone", FractalCatalog.FindColorMode("Gone").DisplayName);
            Set();
            Assert.AreSame(FractalCatalog.ColorModes2D[0], FractalCatalog.FindColorMode("Gone"));
            Assert.AreSame(FractalCatalog.Palettes[0], FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "Gone"));
        }

        [Test]
        public void SetCustomPalettes_ChecksItsArguments() {
            Assert.Throws<ArgumentException>(() => Set("A", new Color32[5]));
            Assert.Throws<ArgumentException>(() => Set("", Table(1)));
            Assert.Throws<ArgumentException>(() => Set("A", Table(1), "A", Table(2)));
            Assert.Throws<ArgumentException>(() => Set(FractalCatalog.ColorModes2D[0].DisplayName, Table(1)));
            Assert.Throws<ArgumentException>(() => FractalCatalog.SetCustomPalettes(new[] { "A" }, null));
            Assert.AreEqual(0, FractalCatalog.CustomPaletteNames().Count, "a refused list changes nothing");
        }

        [Test]
        public void TheDefinitionFollowsTheColours() {
            Color32[] a = Table(1);
            Set("A", a);
            PaletteDefinition first = FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "A");
            Set("A", (Color32[])a.Clone(), "B", Table(2));
            Assert.AreSame(first, FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "A"), "the same colours keep the definition");
            Color32[] changed = (Color32[])a.Clone();
            changed[3] = new Color32(1, 2, 3, 255);
            Set("A", changed);
            PaletteDefinition second = FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "A");
            Assert.AreNotSame(first, second);
            Assert.AreNotEqual(first.Version, second.Version);
            // The table is a copy: a later change of the source array does not change the palette.
            changed[4] = new Color32(9, 9, 9, 255);
            Assert.AreEqual(a[4].r, second.Lut[4].r);
        }

        [Test]
        public void PaletteTexture_HasTheTableColours_AndIsUpdatedInPlace() {
            Color32[] a = Table(1);
            Set("Tex", a);
            PaletteDefinition palette = FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "Tex");
            Texture2D tex = PaletteLibrary.GetTexture(palette);
            Assert.AreEqual(PaletteLibrary.Width, tex.width);
            Assert.AreEqual(1, tex.height);
            Assert.AreEqual(TextureWrapMode.Repeat, tex.wrapMode);
            Assert.AreEqual(FilterMode.Bilinear, tex.filterMode);
            Color32[] pixels = tex.GetPixels32();
            for (int k = 0; k < a.Length; k++) {
                Assert.AreEqual(a[k].r, pixels[k].r, "texel " + k);
                Assert.AreEqual(a[k].g, pixels[k].g, "texel " + k);
                Assert.AreEqual(a[k].b, pixels[k].b, "texel " + k);
                Assert.AreEqual(255, pixels[k].a, "texel " + k);
            }
            Assert.AreSame(tex, PaletteLibrary.GetTexture(palette), "no new texture for the same colours");

            // New colours for the same name: the same texture object with new texels, so a material that has the
            // texture shows the new colours.
            Color32[] b = Table(2);
            Set("Tex", b);
            PaletteDefinition changed = FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + "Tex");
            Texture2D again = PaletteLibrary.GetTexture(changed);
            Assert.AreSame(tex, again);
            pixels = again.GetPixels32();
            for (int k = 0; k < b.Length; k++) Assert.AreEqual(b[k].b, pixels[k].b, "texel " + k + " after the change");
        }

        [Test]
        public void ShaderSetup_TreatsACustomPaletteAsASmoothTexturePalette() {
            Set("Mine", Table(3));
            var custom = new Fractal2DSettings { colorMode = "Mine" };
            var ultra = new Fractal2DSettings { colorMode = "Smooth Ultra (gradient)" };
            Assert.AreEqual(ColorModeKind.SmoothTexture, FractalShaderSetup.EffectiveColorKind(custom));
            Assert.AreEqual(FractalShaderSetup.BailoutSquared(ultra), FractalShaderSetup.BailoutSquared(custom));
            Assert.IsFalse(FractalShaderSetup.UsesOrbitTrap(custom));
            CollectionAssert.AreEqual(FractalShaderSetup.Keywords(ultra), FractalShaderSetup.Keywords(custom));
            Assert.AreEqual(FractalShaderSetup.ShaderName(ultra), FractalShaderSetup.ShaderName(custom));
            foreach (string family in FractalCatalog.FamilyNames()) {
                custom.family = family;
                ultra.family = family;
                CollectionAssert.AreEqual(FractalShaderSetup.Keywords(ultra), FractalShaderSetup.Keywords(custom), family);
            }
        }
    }
}
