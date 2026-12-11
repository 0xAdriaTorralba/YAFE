using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Custom palettes in the CPU colour code: the palette list of Colormaps, the table (PaletteLut) and the
    /// kernel. The built-in maps are covered by FractalKernelTests; here they only show that the custom palettes
    /// did not change their names and indexes.
    /// </summary>
    public class CustomPaletteTests {

        [TearDown]
        public void TearDown() {
            Colormaps.SetCustomPalettes(new string[0], new List<Color32[]>());
        }

        private static Color32[] Table(int seed) {
            var random = new System.Random(seed);
            var t = new Color32[PaletteLut.Size];
            for (int k = 0; k < t.Length; k++) t[k] = new Color32((byte) random.Next(256), (byte) random.Next(256), (byte) random.Next(256), 255);
            return t;
        }

        // A table whose red channel is the entry number: an interpolated colour shows its place in the table.
        private static Color32[] Ramp() {
            var t = new Color32[PaletteLut.Size];
            for (int k = 0; k < t.Length; k++) t[k] = new Color32((byte) k, (byte) (255 - k), 40, 255);
            return t;
        }

        private static void Set(params object[] nameThenTable) {
            var names = new List<string>();
            var tables = new List<Color32[]>();
            for (int k = 0; k < nameThenTable.Length; k += 2) {
                names.Add((string) nameThenTable[k]);
                tables.Add((Color32[]) nameThenTable[k + 1]);
            }
            Colormaps.SetCustomPalettes(names, tables);
        }

        private static KernelParams Make(int colormap, int width = 48, int height = 40, FractalAlgorithm algorithm = FractalAlgorithm.Escape,
                                         bool julia = false, FractalFamily family = FractalFamily.Polynomial, int degree = 2) {
            return KernelParams.FromView(width, height, 2.0, 2.0, julia ? 0.0 : -0.5, 0.0, 120, 2.0, degree, 5000,
                                         family, algorithm, julia, -0.8, 0.156, colormap, Colormaps.IsSmooth(colormap));
        }

        private static void AssertSame(Color32[] expected, Color32[] actual, string what) {
            Assert.AreEqual(expected.Length, actual.Length, what);
            for (int k = 0; k < expected.Length; k++) {
                if (expected[k].r != actual[k].r || expected[k].g != actual[k].g || expected[k].b != actual[k].b || expected[k].a != actual[k].a) {
                    Assert.Fail(what + ": pixel " + k + " is " + actual[k] + ", expected " + expected[k]);
                }
            }
        }

        // ---------------------------------------------------------------- the palette list

        [Test]
        public void BuiltInNamesAndIndexesDoNotChange() {
            Set("Mine", Table(1));
            CollectionAssert.AreEqual(new[] {
                "Colormap 1 (Sin)", "Colormap 2 (Cos)", "Colormap 3 (Tan)", "Gradient", "Black and White",
                "Ultra Fractal", "Fire", "Ocean", "Grayscale smooth" }, Colormaps.Names);
            for (int k = 0; k < Colormaps.Names.Length; k++) {
                Assert.AreEqual(k, Colormaps.IndexOf(Colormaps.Names[k]));
                Assert.IsFalse(Colormaps.IsCustom(k));
                Assert.IsNull(Colormaps.CustomLut(k));
            }
            Assert.AreEqual(Colormaps.Sin, Colormaps.IndexOf("no such colormap"));
            Assert.AreEqual(Colormaps.Sin, Colormaps.IndexOf(null));
        }

        [Test]
        public void CustomPalettes_AreSelectedByName() {
            Assert.AreEqual(0, Colormaps.CustomNames().Length);
            CollectionAssert.AreEqual(Colormaps.Names, Colormaps.AllNames());

            Color32[] a = Table(1), b = Table(2);
            Set("Sunset", a, "Ice", b);
            CollectionAssert.AreEqual(new[] { "Sunset", "Ice" }, Colormaps.CustomNames());
            List<string> all = Colormaps.AllNames();
            Assert.AreEqual(Colormaps.Names.Length + 2, all.Count);
            Assert.AreEqual("Sunset", all[Colormaps.Names.Length], "the custom palettes come after the built-in maps");

            int sunset = Colormaps.IndexOf("Sunset"), ice = Colormaps.IndexOf("Ice");
            Assert.GreaterOrEqual(sunset, Colormaps.CustomBase);
            Assert.GreaterOrEqual(ice, Colormaps.CustomBase);
            Assert.AreNotEqual(sunset, ice);
            Assert.IsTrue(Colormaps.IsCustom(sunset));
            Assert.IsTrue(Colormaps.IsSmooth(sunset), "a custom palette uses the continuous iteration count");
            Assert.IsTrue(Colormaps.CustomLut(sunset).HasColors(a));
            Assert.IsTrue(Colormaps.CustomLut("Ice").HasColors(b));
            Assert.AreEqual(ice, Colormaps.CustomLut("Ice").Index);
            Assert.IsNull(Colormaps.CustomLut("sunset"), "names are compared exactly");
            Assert.AreEqual(Colormaps.Sin, Colormaps.IndexOf("Deleted palette"));
        }

        [Test]
        public void TheIndexFollowsTheColours() {
            Color32[] a = Table(1), b = Table(2);
            Set("A", a, "B", b);
            int indexA = Colormaps.IndexOf("A"), indexB = Colormaps.IndexOf("B");

            // The same colours again (other array objects): the same indexes, also in another order.
            Set("B", (Color32[]) b.Clone(), "A", (Color32[]) a.Clone());
            Assert.AreEqual(indexA, Colormaps.IndexOf("A"));
            Assert.AreEqual(indexB, Colormaps.IndexOf("B"));

            // A renamed palette keeps its table.
            Set("A renamed", a, "B", b);
            Assert.AreEqual(indexA, Colormaps.IndexOf("A renamed"));
            Assert.AreEqual(Colormaps.Sin, Colormaps.IndexOf("A"));

            // Changed colours: a new index. The old table stays available to a render that still has it.
            PaletteLut old = Colormaps.CustomLut(indexB);
            Color32[] changed = (Color32[]) b.Clone();
            changed[17] = new Color32(1, 2, 3, 255);
            Set("A renamed", a, "B", changed);
            int newB = Colormaps.IndexOf("B");
            Assert.AreNotEqual(indexB, newB);
            Assert.IsTrue(Colormaps.CustomLut(newB).HasColors(changed));
            Assert.AreSame(old, Colormaps.CustomLut(indexB));
            Assert.IsTrue(old.HasColors(b), "a table never changes");
            GC.KeepAlive(old);
        }

        [Test]
        public void SetCustomPalettes_ChecksItsArguments() {
            Assert.Throws<ArgumentException>(() => Set("A", new Color32[10]));
            Assert.Throws<ArgumentException>(() => Set("", Table(1)));
            Assert.Throws<ArgumentException>(() => Set("A", Table(1), "A", Table(2)));
            Assert.Throws<ArgumentException>(() => Colormaps.SetCustomPalettes(new[] { "A" }, new List<Color32[]>()));
            Assert.AreEqual(0, Colormaps.CustomNames().Length, "a refused list changes nothing");
            Colormaps.SetCustomPalettes(null, null);
            Assert.AreEqual(0, Colormaps.CustomNames().Length);
        }

        [Test]
        public void ABuiltInNameWins() {
            Set("Fire", Table(1));
            Assert.AreEqual(Colormaps.Fire, Colormaps.IndexOf("Fire"));
            Assert.AreEqual(Colormaps.Names.Length, Colormaps.AllNames().Count, "no name is in the list two times");
        }

        // ---------------------------------------------------------------- the table

        [Test]
        public void Lut_CopiesItsColours() {
            Color32[] source = Table(3);
            Set("Copy", source);
            PaletteLut lut = Colormaps.CustomLut("Copy");
            source[5] = new Color32(0, 0, 0, 255);
            source[6] = new Color32(9, 9, 9, 0);
            Color32[] expected = Table(3);
            for (int k = 0; k < PaletteLut.Size; k++) {
                Assert.AreEqual(expected[k].r, lut[k].r);
                Assert.AreEqual(255, lut[k].a);
                Assert.AreEqual(expected[k].r, lut.Rgba[4 * k]);
                Assert.AreEqual(expected[k].g, lut.Rgba[4 * k + 1]);
                Assert.AreEqual(expected[k].b, lut.Rgba[4 * k + 2]);
                Assert.AreEqual(255, lut.Rgba[4 * k + 3]);
            }
            Assert.AreEqual(1024, lut.Rgba.Length);
            Color32[] copy = lut.ToArray();
            copy[0] = new Color32(1, 1, 1, 1);
            Assert.AreEqual(expected[0].r, lut[0].r);
        }

        [Test]
        public void Shade_EntryIsTheColourAtTheCentreOfItsCell() {
            Set("Ramp", Ramp());
            PaletteLut lut = Colormaps.CustomLut("Ramp");
            for (int k = 0; k < PaletteLut.Size; k++) {
                // count * density = (k + 0.5) / 256
                double count = (k + 0.5) / (PaletteLut.Size * Colormaps.CustomDensity);
                Color32 c = lut.Shade(count);
                Assert.AreEqual(k, c.r, "entry " + k);
                Assert.AreEqual(255 - k, c.g, "entry " + k);
                Assert.AreEqual(255, c.a);
            }
        }

        [Test]
        public void Shade_InterpolatesBetweenEntries_AndFromTheLastToTheFirst() {
            Set("Ramp", Ramp());
            PaletteLut lut = Colormaps.CustomLut("Ramp");
            double cycle = 1.0 / Colormaps.CustomDensity;   // iterations for one turn of the palette
            // A quarter of the way from entry 100 to entry 101, with the green channel going down.
            Color32 c = lut.Shade((100.75 / 256.0) * cycle);
            Assert.AreEqual(100, c.r);
            Assert.AreEqual(155, c.g);
            // The border between two cells: the mean of the two entries.
            c = lut.Shade((101.0 / 256.0) * cycle);
            Assert.AreEqual(100.5, c.r, 0.5, "100 or 101: the last bit of the phase decides");
            // Phase 0 is the border between entry 255 and entry 0.
            c = lut.Shade(0.0);
            Assert.AreEqual(128, c.r);
            Assert.AreEqual(128, c.g);
            // The palette repeats.
            Color32 first = lut.Shade(7.25);
            Color32 later = lut.Shade(7.25 + 3.0 * cycle);
            Assert.AreEqual(first.r, later.r, 1);
            Assert.AreEqual(first.g, later.g, 1);
        }

        [Test]
        public void Shade_AcceptsEveryNumber() {
            Set("Ramp", Ramp());
            PaletteLut lut = Colormaps.CustomLut("Ramp");
            foreach (double count in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1e300, 1e300, -0.0, -3.7, 1e-300 }) {
                Color32 c = lut.Shade(count);
                Assert.AreEqual(255, c.a, "count " + count);
                Assert.AreEqual(40, c.b, "count " + count);
            }
            // A negative count continues the cycle (the count of a pixel that escapes at once can be below zero).
            Color32 a = lut.Shade(-2.0), b = lut.Shade(-2.0 + 1.0 / Colormaps.CustomDensity);
            Assert.AreEqual(a.r, b.r, 1);
        }

        // ---------------------------------------------------------------- the kernel

        [Test]
        public void KernelParams_HoldTheTableOfTheirColormap() {
            Set("Mine", Table(4));
            int index = Colormaps.IndexOf("Mine");
            KernelParams p = Make(index);
            Assert.AreSame(Colormaps.CustomLut(index), p.Lut);
            Assert.IsTrue(p.Smooth);
            Assert.IsNull(Make(Colormaps.Fire).Lut);
            Assert.AreSame(p.Lut, p.WithSize(10, 10).Lut);
            Assert.AreSame(p.Lut, p.WithMaxIters(50).Lut);

            // The packed parameters for the Web Workers did not change: the colormap index tells the table.
            double[] packed = p.ToArray();
            Assert.AreEqual(KernelParams.PackedLength, packed.Length);
            Assert.AreEqual(19, KernelParams.PackedLength);
            Assert.AreEqual(index, (int) packed[17]);
        }

        [Test]
        public void ACopyMadeWithThePublicConstructor_KeepsThePalette() {
            // The export makes its parameters this way (ExportGeometry.CpuExportParams).
            Set("Mine", Table(5));
            KernelParams p = Make(Colormaps.IndexOf("Mine"));
            var copy = new KernelParams(96, 80, p.XMin, p.YMin, p.ViewWidth, p.ViewHeight, p.PanX, p.PanY, p.MaxIters, p.Threshold,
                                        p.Degree, p.Detail, p.Family, p.Algorithm, p.Julia, p.CRe, p.CIm, p.Colormap, p.Smooth);
            Assert.AreSame(p.Lut, copy.Lut);

            // Also after the palette changed: the copy of the older render still has the older colours.
            Set("Mine", Table(6));
            var late = new KernelParams(96, 80, p.XMin, p.YMin, p.ViewWidth, p.ViewHeight, p.PanX, p.PanY, p.MaxIters, p.Threshold,
                                        p.Degree, p.Detail, p.Family, p.Algorithm, p.Julia, p.CRe, p.CIm, p.Colormap, p.Smooth);
            Assert.AreSame(p.Lut, late.Lut);
            Assert.AreNotEqual(p.Colormap, Colormaps.IndexOf("Mine"));
        }

        [Test]
        public void AChangedPalette_IsAnotherFractalForThePreview() {
            Set("Mine", Table(5));
            KernelParams before = Make(Colormaps.IndexOf("Mine"));
            Assert.IsTrue(before.SameFractalAs(Make(Colormaps.IndexOf("Mine"))));
            Set("Mine", Table(6));
            KernelParams after = Make(Colormaps.IndexOf("Mine"));
            Assert.IsFalse(before.SameFractalAs(in after), "the image of the old colours is not a preview of the new colours");
        }

        [Test]
        public void Shade_UsesTheTable_WithTheCountOfTheGpuShaders() {
            Set("Ramp", Ramp());
            int index = Colormaps.IndexOf("Ramp");
            PaletteLut lut = Colormaps.CustomLut(index);

            KernelParams escape = Make(index);
            var r = new PixelResult { Kind = PixelKind.Escaped, Iter = 12, Mu = 12.6 };
            Assert.AreEqual(11.6, FractalKernel.PaletteCount(in escape, r), 1e-12, "the escape loop counts the iteration that leaves the radius");
            Color32 expected = lut.Shade(11.6);
            Color32 actual = FractalKernel.Shade(in escape, r);
            Assert.AreEqual(expected.r, actual.r);
            Assert.AreEqual(expected.g, actual.g);
            // Colormaps.Escaped gives the same colour for callers that have no KernelParams.
            Color32 direct = Colormaps.Escaped(index, 12, 12.6, 120);
            Assert.AreEqual(expected.r, direct.r);

            KernelParams henriksen = Make(index, algorithm: FractalAlgorithm.Henriksen);
            Assert.AreEqual(12.6, FractalKernel.PaletteCount(in henriksen, r), 1e-12, "the Henriksen loop does not");
            Assert.AreEqual(lut.Shade(12.6).r, FractalKernel.Shade(in henriksen, r).r);
            // Henriksen is only for the polynomial family; another family uses the escape loop.
            KernelParams ship = Make(index, algorithm: FractalAlgorithm.Henriksen, family: FractalFamily.BurningShip);
            Assert.AreEqual(11.6, FractalKernel.PaletteCount(in ship, r), 1e-12);

            // Pixels that did not escape keep their colours.
            Color32 inside = FractalKernel.Shade(in escape, new PixelResult { Kind = PixelKind.Interior, Iter = 120, Mu = 120 });
            Assert.AreEqual(0, inside.r + inside.g + inside.b);
            Color32 orbit = FractalKernel.Shade(in henriksen, new PixelResult { Kind = PixelKind.PeriodicOrbit, Iter = 9, Mu = 9 });
            Assert.AreEqual(0, orbit.r + orbit.g + orbit.b);
            Color32 unknown = FractalKernel.Shade(in henriksen, new PixelResult { Kind = PixelKind.Unknown, Iter = 120, Mu = 120 });
            Assert.AreEqual(Colormaps.HenriksenUnknown.r, unknown.r);
        }

        [Test]
        public void AnImageWithACustomPalette_UsesOnlyPaletteColours() {
            // A palette of one colour: every escaped pixel has that colour, every other pixel is black.
            var flat = new Color32[PaletteLut.Size];
            for (int k = 0; k < flat.Length; k++) flat[k] = new Color32(200, 100, 50, 255);
            Set("Flat", flat);
            KernelParams p = Make(Colormaps.IndexOf("Flat"));
            Color32[] image = FractalKernel.Render(in p);
            int escaped = 0, inside = 0;
            foreach (Color32 c in image) {
                if (c.r == 200 && c.g == 100 && c.b == 50) escaped++;
                else if (c.r == 0 && c.g == 0 && c.b == 0) inside++;
                else Assert.Fail("a colour that is not in the palette: " + c);
            }
            Assert.Greater(escaped, image.Length / 4);
            Assert.Greater(inside, image.Length / 20);
        }

        [Test]
        public void EveryRenderPath_GivesTheSameImage() {
            Set("Mine", Table(8));
            int index = Colormaps.IndexOf("Mine");
            KernelParams[] cases = {
                Make(index),
                Make(index, width: 65, height: 33, julia: true),
                Make(index, algorithm: FractalAlgorithm.Henriksen),
                Make(index, algorithm: FractalAlgorithm.Henriksen, julia: true),
                Make(index, family: FractalFamily.BurningShip, degree: 3),
            };
            for (int c = 0; c < cases.Length; c++) {
                KernelParams p = cases[c];
                Color32[] reference = FractalKernel.Render(in p);

                var progressive = new ProgressiveRender(p, new[] { 8, 4, 2, 1 });
                progressive.RenderAll();
                AssertSame(reference, progressive.Pixels, "case " + c + ", progressive passes");

                var job = new ParallelRenderJob(p, null, 4, new[] { 4, 1 });
                job.RunBlocking();
                Assert.IsTrue(job.Succeeded, "case " + c);
                AssertSame(reference, job.Pixels, "case " + c + ", parallel job");
            }
        }

        [Test]
        public void ADeletedPalette_FallsBackToTheFirstColormap() {
            // No table for the index (the palette was deleted and nothing holds its table): Sin, as an unknown name.
            int unused = Colormaps.CustomBase + 900000;
            Assert.IsNull(Colormaps.CustomLut(unused));
            Color32 fallback = Colormaps.Escaped(unused, 7, 7.3, 100);
            Color32 sin = Colormaps.Escaped(Colormaps.Sin, 7, 7.3, 100);
            Assert.AreEqual(sin.r, fallback.r);
            Assert.AreEqual(sin.g, fallback.g);
            Assert.AreEqual(sin.b, fallback.b);
            KernelParams p = Make(unused);
            Assert.IsNull(p.Lut);
            Color32[] image = FractalKernel.Render(in p);   // no exception
            Assert.AreEqual(p.Width * p.Height, image.Length);
        }
    }
}
