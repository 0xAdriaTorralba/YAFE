using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using YAFE.Export;
using YAFE.Numerics;

namespace YAFE.GPU.Tests {

    /// One view of the acceptance bar of the deep zoom (docs/deep-zoom/DESIGN.md, section 9; section 15 for the
    /// Julia sets).
    public sealed class DeepView {
        public string Name, X, Y, Width;
        public int Iterations;
        public bool Tiled;          // drawn as 2 x 2 tiles with one reference orbit
        public bool Julia;          // a view of the Julia set of the seed (SeedX, SeedY)
        public float SeedX, SeedY;

        public override string ToString() { return Name; }
    }

    /// The result of the loop for one image: 4 floats for each pixel (count, escaped, Re z, Im z), bottom row first.
    public sealed class RawImage {
        public int Width, Height;
        public float[] Values;
        public double DrawMilliseconds;
    }

    /// Reference counts of one view (Scripts/deepzoom/reference.c): a count of Iterations means "not escaped".
    /// A view of a Julia set has marked pixels (docs/deep-zoom/DESIGN.md, section 15, "Marked pixels"): the count
    /// of such a pixel changes when the pixel moves by 1e-12 of the view. Measure 1a does not use them.
    public sealed class ReferenceCounts {
        public int Width, Height, Iterations;
        public int[] Radius2, Radius32;
        public bool[] Marked2, Marked32;

        public int[] For(int radius) { return radius == 2 ? Radius2 : Radius32; }
        public bool[] MarkedFor(int radius) { return radius == 2 ? Marked2 : Marked32; }
    }

    /// The measures of section 9 for one image.
    public struct BarMeasures {
        public int Escaped, Inside;
        public int Marked;              // pixels that measure 1a does not use (section 15)
        public double SameCount;        // 1a: % of the escaped pixels of the reference with the same count
        public double SameCountAll;     // 1a with the marked pixels too (it has no limit)
        public double SameInside;       // 1b: % of the not escaped pixels of the reference that do not escape
        public int LargestGroup;        // 2: pixels
        public double LargePixels;      // 3: % of the pairs

        public bool Pass { get { return SameCount >= 99.0 && SameInside >= 99.0 && LargestGroup <= 32 && LargePixels <= 0.1; } }

        public override string ToString() {
            return string.Format(CultureInfo.InvariantCulture, "1a {0:F3} %  1b {1:F3} %  2: {2} px  3: {3:F3} %  (escaped {4}, inside {5}, marked {6}, 1a with them {7:F3} %)",
                                 SameCount, SameInside, LargestGroup, LargePixels, Escaped, Inside, Marked, SameCountAll);
        }
    }

    /// The views of the acceptance bar, how to draw them with the probe output, and the measures.
    /// Scripts/deepzoom/bar.py has the same list of views; the reference files hold N, so a difference fails a test.
    public static class DeepZoomViews {

        public const string FixtureFolder = "Assets/YAFE/Tests/GPU/Fixtures/DeepZoom";
        public static readonly int[] Radii = { 2, 32 };

        const string MinibrotX = "0.00000000000000056548912000782927956224304468";
        const string MinibrotY = "1.000000000000000466324773730014453453107488357";
        const string SeahorseX = "-0.776610592599701856564039502552994749328170321";
        const string SeahorseY = "0.134608961675028166056737270233057809541187496";
        const string SpiralX = "-0.101096363845622161025785445738312565463805443";
        const string SpiralY = "0.956286510809141500771096057730147435809833337";

        public static readonly DeepView[] Bar = {
            View("minibrot", MinibrotX, MinibrotY, "1e-15", 2000),
            View("minibrot", MinibrotX, MinibrotY, "1e-20", 2000),
            View("minibrot", MinibrotX, MinibrotY, "1e-30", 2000),
            View("seahorse", SeahorseX, SeahorseY, "1e-15", 5000),
            View("seahorse", SeahorseX, SeahorseY, "1e-20", 5000),
            View("seahorse", SeahorseX, SeahorseY, "1e-30", 5000),
            View("spiral", SpiralX, SpiralY, "1e-15", 500),
            View("spiral", SpiralX, SpiralY, "1e-20", 500),
            View("spiral", SpiralX, SpiralY, "1e-30", 500),
            View("seahorse", SeahorseX, SeahorseY, "1e-32", 5000),
            new DeepView { Name = "minibrot_1e-30_tiled", X = MinibrotX, Y = MinibrotY, Width = "1e-30", Iterations = 2000, Tiled = true },
        };

        /// Not a view of the bar: the measurement for high iteration counts (docs/deep-zoom/DESIGN.md, section 13).
        /// A Misiurewicz point in Seahorse Valley nearer to the cusp; the pixels of this view escape between
        /// iteration 8248 and iteration 9974.
        const string ValleyX = "-0.761845310962800517750111210526890637684447309";
        const string ValleyY = "0.087562212010009698615732278380133032325322002";

        public static readonly DeepView[] HighCounts = {
            View("valley", ValleyX, ValleyY, "1e-30", 10000),
        };

        // The bar of the Julia sets (section 15). A seed is a pair of floats, as the page has it: a set with a
        // large interior (the rabbit), one with almost no interior (the dendrite, c = i) and one without interior
        // whose view is a spiral (the dust). Scripts/deepzoom/julia_points.py prints the points.
        const float RabbitSeedX = -0.123f, RabbitSeedY = 0.745f, DustSeedX = -0.8f, DustSeedY = 0.156f;
        const string RabbitX = "-0.276581952411925609150890492026361004989525305";
        const string RabbitY = "0.479666056141617695810787904054194361718951343";
        const string DendriteX = "-0.300242590220120419158909820749211388548532819";
        const string DendriteY = "0.624810533843826586879604447443021444005234456";
        const string DustX = "-0.527503124528051084621402242574265630187838625";
        const string DustY = "0.075912179483787049024250523609901044905564183";
        // The point sqrt(-i) of the dendrite (its image is the critical point 0), moved by (0.31, 0.17) widths of
        // the 1e-20 view: all the pixels come near 0 at their first step.
        const string FoldX = "0.707106781186547524403944362104849039284835938";
        const string FoldY = "-0.707106781186547524399144362104849039284835938";

        public static readonly DeepView[] JuliaBar = {
            Julia("rabbit", RabbitX, RabbitY, "1e-15", 1000, RabbitSeedX, RabbitSeedY),
            Julia("rabbit", RabbitX, RabbitY, "1e-20", 1000, RabbitSeedX, RabbitSeedY),
            Julia("rabbit", RabbitX, RabbitY, "1e-30", 1000, RabbitSeedX, RabbitSeedY),
            Julia("dendrite", DendriteX, DendriteY, "1e-15", 500, 0f, 1f),
            Julia("dendrite", DendriteX, DendriteY, "1e-20", 500, 0f, 1f),
            Julia("dendrite", DendriteX, DendriteY, "1e-30", 500, 0f, 1f),
            Julia("dust", DustX, DustY, "1e-15", 5000, DustSeedX, DustSeedY),
            Julia("dust", DustX, DustY, "1e-20", 5000, DustSeedX, DustSeedY),
            Julia("dust", DustX, DustY, "1e-30", 5000, DustSeedX, DustSeedY),
            Julia("dust", DustX, DustY, "1e-32", 5000, DustSeedX, DustSeedY),
            new DeepView { Name = "rabbit_1e-30_tiled", X = RabbitX, Y = RabbitY, Width = "1e-30", Iterations = 1000, Tiled = true,
                           Julia = true, SeedX = RabbitSeedX, SeedY = RabbitSeedY },
            Julia("fold", FoldX, FoldY, "1e-15", 500, 0f, 1f),
            Julia("fold", FoldX, FoldY, "1e-20", 500, 0f, 1f),
        };

        static DeepView Julia(string point, string x, string y, string width, int iterations, float seedX, float seedY) {
            DeepView view = View(point, x, y, width, iterations);
            view.Julia = true;
            view.SeedX = seedX;
            view.SeedY = seedY;
            return view;
        }

        /// The view of a bar with this name.
        public static DeepView Find(DeepView[] views, string name) {
            DeepView view = Array.Find(views, v => v.Name == name);
            Assert.IsNotNull(view, name);
            return view;
        }

        static DeepView View(string point, string x, string y, string width, int iterations) {
            return new DeepView { Name = point + "_" + width, X = x, Y = y, Width = width, Iterations = iterations };
        }

        /// Settings of a view: the centre is the origin (all digits), the pan is 0.
        public static Fractal2DSettings Settings(DeepView view, int radius) {
            Assert.IsTrue(DeepNumber.TryParse(view.X, out var x), view.X);
            Assert.IsTrue(DeepNumber.TryParse(view.Y, out var y), view.Y);
            return new Fractal2DSettings {
                originX = x, originY = y,
                zoom = double.Parse(view.Width, CultureInfo.InvariantCulture),
                iterations = view.Iterations,
                threshold = radius,             // the legacy colour mode uses the threshold as the escape radius
                julia = view.Julia, seedX = view.SeedX, seedY = view.SeedY,
            };
        }

        /// True when this device can run the probe (float render targets and the perturbation path).
        public static bool CanRun {
            get {
                return SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat)
                    && SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat);
            }
        }

        // ---------------------------------------------------------------- drawing

        /// Draws the view of s with the probe output. tile 0: one draw. tile > 0: tiles of that size, with the
        /// view of each tile from the export code (ExportGeometry) and the one reference orbit of s.
        /// keywords: when not null, these keywords replace the ones of s (to force a shader path).
        public static RawImage Draw(Fractal2DSettings s, int width, int height, int tile = 0, string[] keywords = null) {
            var image = new RawImage { Width = width, Height = height, Values = new float[4 * width * height] };
            Material material = FractalShaderSetup.CreateMaterial(s);
            Assert.IsNotNull(material, "material");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try {
                if (keywords != null) material.shaderKeywords = keywords;
                material.SetFloat("_ColorMode", -1f);
                PlaneView whole = ExportGeometry.GpuExportView(s, width, height);
                foreach (PixelRect rect in ExportGeometry.Tiles(width, height, tile <= 0 ? width : tile, tile <= 0 ? height : tile)) {
                    ExportGeometry.ApplyGpuTileView(material, ExportGeometry.TileView(whole, width, height, rect), whole, s, rect.Width, rect.Height);
                    if (keywords != null) material.shaderKeywords = keywords;
                    DrawPart(material, rect, image);
                }
            } finally {
                UnityEngine.Object.DestroyImmediate(material);
            }
            image.DrawMilliseconds = watch.Elapsed.TotalMilliseconds;
            return image;
        }

        /// Draws the view of s as the screen does: with FractalShaderSetup.Apply only. The shader then has no
        /// pixel grid and calculates each pixel from the texture coordinate.
        public static RawImage DrawAsOnScreen(Fractal2DSettings s, int width, int height) {
            var image = new RawImage { Width = width, Height = height, Values = new float[4 * width * height] };
            Material material = FractalShaderSetup.CreateMaterial(s);
            Assert.IsNotNull(material, "material");
            try {
                material.SetFloat("_ColorMode", -1f);
                DrawPart(material, new PixelRect(0, 0, width, height), image);
            } finally {
                UnityEngine.Object.DestroyImmediate(material);
            }
            return image;
        }

        internal static void DrawPart(Material material, PixelRect rect, RawImage image) {
            var target = new RenderTexture(rect.Width, rect.Height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            target.filterMode = FilterMode.Point;
            var copy = new Texture2D(rect.Width, rect.Height, TextureFormat.RGBAFloat, false, true);
            var previous = RenderTexture.active;
            try {
                Graphics.Blit(null, target, material);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, rect.Width, rect.Height), 0, 0, false);
                var data = copy.GetRawTextureData<float>();
                var row = new float[4 * rect.Width];
                for (int y = 0; y < rect.Height; y++) {
                    Unity.Collections.NativeArray<float>.Copy(data, 4 * rect.Width * y, row, 0, row.Length);
                    Array.Copy(row, 0, image.Values, 4 * ((rect.Y + y) * image.Width + rect.X), row.Length);
                }
            } finally {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        // ---------------------------------------------------------------- files

        /// The reference counts of a view at 64 x 64 pixels (the tiled view: 128 x 128), from the fixture folder.
        public static ReferenceCounts Fixture(DeepView view) {
            return ReadReference(Path.Combine(FixtureFolder, view.Name + ".bytes"));
        }

        /// Reads a reference file: int32 width, height, N, then the counts for the radius 2 and for the radius 32.
        /// A marked pixel with the count c is stored as -1 - c.
        public static ReferenceCounts ReadReference(string path) {
            byte[] bytes = File.ReadAllBytes(path);
            var r = new ReferenceCounts {
                Width = BitConverter.ToInt32(bytes, 0), Height = BitConverter.ToInt32(bytes, 4), Iterations = BitConverter.ToInt32(bytes, 8),
            };
            int pixels = r.Width * r.Height;
            Assert.AreEqual(12 + 8 * pixels, bytes.Length, path);
            r.Radius2 = new int[pixels];
            r.Radius32 = new int[pixels];
            Buffer.BlockCopy(bytes, 12, r.Radius2, 0, 4 * pixels);
            Buffer.BlockCopy(bytes, 12 + 4 * pixels, r.Radius32, 0, 4 * pixels);
            r.Marked2 = TakeMarks(r.Radius2);
            r.Marked32 = TakeMarks(r.Radius32);
            return r;
        }

        static bool[] TakeMarks(int[] counts) {
            var marked = new bool[counts.Length];
            for (int p = 0; p < counts.Length; p++) {
                if (counts[p] >= 0) continue;
                marked[p] = true;
                counts[p] = -1 - counts[p];
            }
            return marked;
        }

        /// Writes a GPU image for Scripts/deepzoom/bar.py: int32 width, height, N, then 4 float32 for each pixel.
        public static void WriteImage(string path, RawImage image, int iterations) {
            var bytes = new byte[12 + 4 * image.Values.Length];
            Buffer.BlockCopy(new[] { image.Width, image.Height, iterations }, 0, bytes, 0, 12);
            Buffer.BlockCopy(image.Values, 0, bytes, 12, 4 * image.Values.Length);
            File.WriteAllBytes(path, bytes);
        }

        // ---------------------------------------------------------------- measures

        /// The measures of section 9 for the image of a view and a radius.
        public static BarMeasures Measure(RawImage image, ReferenceCounts reference, int radius) {
            return Measure(image, reference.For(radius), reference.Iterations, reference.MarkedFor(radius));
        }

        /// The measures of section 9 (the same as in Scripts/deepzoom/bar.py).
        /// marked: null, or true for each pixel that measure 1a does not use (section 15). The other measures
        /// use all the pixels.
        public static BarMeasures Measure(RawImage image, int[] reference, int iterations, bool[] marked = null) {
            int w = image.Width, h = image.Height;
            Assert.AreEqual(w * h, reference.Length, "size of the reference");
            var m = new BarMeasures();
            var wrong = new bool[w * h];
            int sameCount = 0, sameInside = 0, used = 0, sameUsed = 0;
            for (int p = 0; p < w * h; p++) {
                int count = Mathf.RoundToInt(image.Values[4 * p]);
                bool escaped = image.Values[4 * p + 1] > 0.5f;
                bool use = marked == null || !marked[p];
                if (!use) m.Marked++;
                if (reference[p] < iterations) {
                    m.Escaped++;
                    if (use) used++;
                    if (escaped && count == reference[p]) {
                        sameCount++;
                        if (use) sameUsed++;
                    } else {
                        wrong[p] = true;
                    }
                } else {
                    m.Inside++;
                    if (!escaped) sameInside++;
                    else wrong[p] = true;
                }
            }
            m.SameCount = used > 0 ? 100.0 * sameUsed / used : 100.0;
            m.SameCountAll = m.Escaped > 0 ? 100.0 * sameCount / m.Escaped : 100.0;
            m.SameInside = m.Inside > 0 ? 100.0 * sameInside / m.Inside : 100.0;
            m.LargestGroup = LargestGroup(wrong, w, h);

            int pairs = 0, same = 0;
            for (int y = 0; y < h; y++) {
                for (int x = 0; x + 1 < w; x++) {
                    int p = 4 * (y * w + x);
                    if (image.Values[p + 1] > 0.5f && image.Values[p + 5] > 0.5f) {
                        pairs++;
                        if (SameBits(image.Values[p + 2], image.Values[p + 6]) && SameBits(image.Values[p + 3], image.Values[p + 7])) same++;
                    }
                }
            }
            m.LargePixels = pairs > 0 ? 100.0 * same / pairs : 0.0;
            return m;
        }

        static bool SameBits(float a, float b) {
            return BitConverter.ToInt32(BitConverter.GetBytes(a), 0) == BitConverter.ToInt32(BitConverter.GetBytes(b), 0);
        }

        /// Size of the largest 4-connected group of true pixels.
        public static int LargestGroup(bool[] mask, int w, int h) {
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            int best = 0;
            for (int start = 0; start < w * h; start++) {
                if (!mask[start] || seen[start]) continue;
                seen[start] = true;
                stack.Push(start);
                int size = 0;
                while (stack.Count > 0) {
                    int p = stack.Pop();
                    size++;
                    int x = p % w, y = p / w;
                    if (x > 0) Visit(p - 1, mask, seen, stack);
                    if (x < w - 1) Visit(p + 1, mask, seen, stack);
                    if (y > 0) Visit(p - w, mask, seen, stack);
                    if (y < h - 1) Visit(p + w, mask, seen, stack);
                }
                best = Math.Max(best, size);
            }
            return best;
        }

        static void Visit(int q, bool[] mask, bool[] seen, Stack<int> stack) {
            if (mask[q] && !seen[q]) {
                seen[q] = true;
                stack.Push(q);
            }
        }
    }
}
