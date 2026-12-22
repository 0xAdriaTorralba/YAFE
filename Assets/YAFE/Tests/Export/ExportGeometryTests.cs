using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;
using YAFE.GPU;

namespace YAFE.Export.Tests {

    /// Pure math of the tiled export: framing ("contain"), tile grid, the view of each tile (2D GPU, 2D CPU, 3D) and
    /// the export settings. No rendering here; the PlayMode tests render.
    public class ExportGeometryTests {

        // ---------------------------------------------------------------- framing

        [Test]
        public void Contain_SquareViewIn16x9_KeepsHeightAndCentre_GrowsWidth() {
            double ex, ey;
            ExportGeometry.Contain(2.0, 2.0, 7680, 4320, out ex, out ey);
            Assert.AreEqual(2.0, ey, 0.0, "the short side keeps the on-screen extent");
            Assert.AreEqual(2.0 * 7680 / 4320, ex, 1e-12, "the long side grows with the aspect");
            Assert.AreEqual(ex / 7680, ey / 4320, 1e-15, "square pixels (no stretch)");
        }

        [Test]
        public void Contain_PortraitExport_KeepsWidth() {
            double ex, ey;
            ExportGeometry.Contain(3.0, 3.0, 1080, 1920, out ex, out ey);
            Assert.AreEqual(3.0, ex, 0.0);
            Assert.AreEqual(3.0 * 1920 / 1080, ey, 1e-12);
        }

        [Test]
        public void Contain_SameAspect_IsExactlyTheScreenView() {
            double ex, ey;
            ExportGeometry.Contain(0.123456789012345, 0.123456789012345, 750, 750, out ex, out ey);
            Assert.AreEqual(0.123456789012345, ex, 0.0);
            Assert.AreEqual(0.123456789012345, ey, 0.0);
            ExportGeometry.Contain(1.6, 0.9, 3840, 2160, out ex, out ey);
            Assert.AreEqual(1.6, ex, 1e-15);
            Assert.AreEqual(0.9, ey, 1e-15);
        }

        [Test]
        public void Contain_AspectEqualUpToRounding_KeepsTheScreenNumbers() {
            // FractalCPU builds its view as 2 * xmax * (width / height), which can miss width / height by an ulp.
            int inexact = 0;
            for (int w = 300; w < 1400; w += 7) {
                for (int h = 300; h < 1000; h += 11) {
                    double ratio = (double)w / h;
                    double vx = ratio > 1.0 ? 2.0 * (2.0 * ratio) : 4.0;
                    double vy = ratio > 1.0 ? 4.0 : 2.0 * (2.0 / ratio);
                    double ex, ey;
                    ExportGeometry.Contain(vx, vy, w, h, out ex, out ey);
                    Assert.AreEqual(vx, ex, 0.0, w + "x" + h);
                    Assert.AreEqual(vy, ey, 0.0, w + "x" + h);
                    if (vx * h != vy * w) inexact++;
                }
            }
            Assert.Greater(inexact, 0, "some sizes miss the exact aspect, so the tolerance is exercised");
        }

        [Test]
        public void Contain_WholeScreenViewIsInsideTheExport() {
            var rnd = new System.Random(7);
            for (int k = 0; k < 500; k++) {
                double vx = 0.01 + rnd.NextDouble() * 4, vy = 0.01 + rnd.NextDouble() * 4;
                int w = 16 + rnd.Next(16000), h = 16 + rnd.Next(9000);
                double ex, ey;
                ExportGeometry.Contain(vx, vy, w, h, out ex, out ey);
                Assert.GreaterOrEqual(ex, vx * (1 - 1e-12));
                Assert.GreaterOrEqual(ey, vy * (1 - 1e-12));
                Assert.IsTrue(Math.Abs(ex - vx) < 1e-12 * vx || Math.Abs(ey - vy) < 1e-12 * vy, "one side keeps its extent");
                Assert.AreEqual(ex / w, ey / h, 1e-12 * ex / w, "square pixels");
            }
        }

        [Test]
        public void Contain_FlippedView_KeepsTheSign() {
            double ex, ey;
            ExportGeometry.Contain(-2.0, 2.0, 1920, 1080, out ex, out ey);
            Assert.Less(ex, 0.0);
            Assert.AreEqual(2.0, ey, 0.0);
            Assert.AreEqual(-2.0 * 1920 / 1080, ex, 1e-12);
        }

        // ---------------------------------------------------------------- tiles

        [Test]
        public void Split_PartsDifferByAtMostOne_AndCoverTheRange() {
            for (int total = 1; total < 300; total++) {
                for (int max = 1; max < 70; max += 3) {
                    int[] b = ExportGeometry.Split(total, max);
                    Assert.AreEqual(0, b[0]);
                    Assert.AreEqual(total, b[b.Length - 1]);
                    Assert.AreEqual((total + max - 1) / max, b.Length - 1, "fewest parts");
                    int lo = int.MaxValue, hi = 0;
                    for (int i = 0; i + 1 < b.Length; i++) {
                        int size = b[i + 1] - b[i];
                        lo = Math.Min(lo, size);
                        hi = Math.Max(hi, size);
                    }
                    Assert.LessOrEqual(hi, max);
                    Assert.LessOrEqual(hi - lo, 1, "balanced parts, no thin sliver");
                    Assert.GreaterOrEqual(lo, 1);
                }
            }
        }

        [Test]
        public void Tiles_CoverEveryPixelExactlyOnce() {
            foreach (var size in new[] { new Vector2Int(7680, 4320), new Vector2Int(1920, 1080), new Vector2Int(1, 1),
                                         new Vector2Int(1025, 3), new Vector2Int(97, 61), new Vector2Int(800, 800) }) {
                foreach (int tile in new[] { 1024, 512, 100, 7, 1 }) {
                    if ((long)size.x * size.y / ((long)tile * tile) > 200000) continue;   // keep the test fast
                    var cover = new byte[size.x * size.y];
                    var tiles = ExportGeometry.Tiles(size.x, size.y, tile, tile);
                    foreach (var t in tiles) {
                        Assert.LessOrEqual(t.Width, tile);
                        Assert.LessOrEqual(t.Height, tile);
                        for (int y = t.Y; y < t.Y + t.Height; y++) {
                            for (int x = t.X; x < t.X + t.Width; x++) cover[y * size.x + x]++;
                        }
                    }
                    for (int i = 0; i < cover.Length; i++) {
                        if (cover[i] != 1) Assert.Fail("pixel " + (i % size.x) + "," + (i / size.x) + " covered " + cover[i] + " times (" + size + " tile " + tile + ")");
                    }
                }
            }
        }

        [Test]
        public void Tiles_8K_Has40TilesOf960x864() {
            var tiles = ExportGeometry.Tiles(7680, 4320, 1024, 1024);
            Assert.AreEqual(8 * 5, tiles.Count);
            foreach (var t in tiles) {
                Assert.AreEqual(960, t.Width);
                Assert.AreEqual(864, t.Height);
            }
            Assert.AreEqual(0, tiles[0].X);
            Assert.AreEqual(0, tiles[0].Y, "bottom row first");
        }

        [Test]
        public void Bands_AreFullWidth() {
            var bands = ExportGeometry.Bands(7680, 4320, ExportGeometry.CpuBandRows(7680, 4320));
            int rows = 0;
            foreach (var b in bands) {
                Assert.AreEqual(0, b.X);
                Assert.AreEqual(7680, b.Width);
                Assert.AreEqual(rows, b.Y, "bands follow each other");
                Assert.LessOrEqual((long)b.Width * b.Height, ExportGeometry.CpuBandPixels);
                rows += b.Height;
            }
            Assert.AreEqual(4320, rows);
        }

        // ---------------------------------------------------------------- 2D GPU

        static Fractal2DSettings View(double zoom, double panX, double panY) {
            return new Fractal2DSettings { zoom = zoom, panX = panX, panY = panY, iterations = 200 };
        }

        [Test]
        public void GpuExportView_SameCentre_ContainFit() {
            var s = View(1.5, 0.75, -0.1);
            PlaneView v = ExportGeometry.GpuExportView(s, 7680, 4320);
            Assert.AreEqual(-0.75, v.CenterX, 0.0, "centre is -pan, as in the shader");
            Assert.AreEqual(0.1, v.CenterY, 0.0);
            Assert.AreEqual(1.5, v.ExtentY, 0.0, "the on-screen view is square: the export height shows it whole");
            Assert.AreEqual(1.5 * 16.0 / 9.0, v.ExtentX, 1e-12);
        }

        [Test]
        public void TileView_PixelCentresAreTheOnePassPositions() {
            var rnd = new System.Random(11);
            var s = View(0.0123, -0.743643887, 0.131825904);
            const int W = 7680, H = 4320;
            PlaneView full = ExportGeometry.GpuExportView(s, W, H);
            double tolerance = 1e-12 * Math.Abs(full.ExtentX);
            foreach (var tile in ExportGeometry.Tiles(W, H, 1024, 1024)) {
                PlaneView tv = ExportGeometry.TileView(full, W, H, tile);
                for (int k = 0; k < 20; k++) {
                    int i = rnd.Next(tile.Width), j = rnd.Next(tile.Height);
                    double xt, yt, xf, yf;
                    ExportGeometry.PixelCentre(tv, tile.Width, tile.Height, i, j, out xt, out yt);
                    ExportGeometry.PixelCentre(full, W, H, tile.X + i, tile.Y + j, out xf, out yf);
                    Assert.AreEqual(xf, xt, tolerance, "x of pixel " + (tile.X + i) + "," + (tile.Y + j) + " in tile " + tile);
                    Assert.AreEqual(yf, yt, tolerance, "y of pixel " + (tile.X + i) + "," + (tile.Y + j) + " in tile " + tile);
                }
                // Neighbouring pixels across a tile edge are exactly one pixel apart (no seam, no gap).
                double x0, y0, x1, y1;
                ExportGeometry.PixelCentre(tv, tile.Width, tile.Height, tile.Width - 1, 0, out x0, out y0);
                if (tile.X + tile.Width < W) {
                    PixelRect right = new PixelRect(tile.X + tile.Width, tile.Y, 1, 1);
                    PlaneView rv = ExportGeometry.TileView(full, W, H, right);
                    ExportGeometry.PixelCentre(rv, 1, 1, 0, 0, out x1, out y1);
                    Assert.AreEqual(full.ExtentX / W, x1 - x0, tolerance, "step across the tile edge");
                }
            }
        }

        [Test]
        public void TileView_OneTileIsTheWholeView() {
            var s = View(2.0, 0.5, 0.0);
            PlaneView full = ExportGeometry.GpuExportView(s, 800, 800);
            PlaneView one = ExportGeometry.TileView(full, 800, 800, new PixelRect(0, 0, 800, 800));
            Assert.AreEqual(full.CenterX, one.CenterX, 0.0);
            Assert.AreEqual(full.CenterY, one.CenterY, 0.0);
            Assert.AreEqual(full.ExtentX, one.ExtentX, 0.0);
            Assert.AreEqual(full.ExtentY, one.ExtentY, 0.0);
            Assert.AreEqual(2.0, one.ExtentX, 0.0, "800x800 export of the square view = the screen view");
        }

        [Test]
        public void ExportDeepZoom_FollowsTheExportPixelSize() {
            // Screen (800 px) switches to double-single below zoom 1e-3, i.e. pixels < 1.25e-6.
            var s = View(3e-3, -0.75, 0.1);
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(s), "precondition: float path on screen");
            Assert.IsTrue(ExportGeometry.GpuExportUsesDeepZoom(s, 7680, 4320), "8K pixel 6.9e-7: deep zoom");
            Assert.IsFalse(ExportGeometry.GpuExportUsesDeepZoom(s, 1920, 1080), "1080p pixel 2.8e-6: float");
            var deep = View(5e-4, -0.75, 0.1);
            Assert.IsTrue(ExportGeometry.GpuExportUsesDeepZoom(deep, 1920, 1080), "deep on screen -> deep in every export");
            var off = View(3e-3, -0.75, 0.1);
            off.deepZoom = DeepZoomMode.Off;
            Assert.IsFalse(ExportGeometry.GpuExportUsesDeepZoom(off, 7680, 4320), "Off stays off");
            var henriksen = View(3e-3, -0.75, 0.1);
            henriksen.henriksen = true;
            Assert.IsFalse(ExportGeometry.GpuExportUsesDeepZoom(henriksen, 7680, 4320), "no deep path for Henriksen");
            var cubic = View(3e-3, -0.75, 0.1);
            cubic.degree = 3;
            Assert.IsFalse(ExportGeometry.GpuExportUsesDeepZoom(cubic, 7680, 4320), "deep path is degree 2 only");
        }

        [Test]
        public void ExportSettings_FreezePaletteCycling_FixDeepZoom_KeepScreenSettings() {
            var s = View(3e-3, -0.75, 0.1);
            s.paletteOffset = 0.25f;
            s.cycleSpeed = 0.1f;
            s.colorMode = "Smooth Fire";
            Fractal2DSettings e = ExportGeometry.GpuExportSettings(s, 7680, 4320, 12.5f);
            Assert.AreEqual(0f, e.cycleSpeed, "no cycling inside the export: every tile has the same colours");
            Assert.AreEqual(0.25f + 12.5f * 0.1f, e.paletteOffset, 1e-6f, "phase of the on-screen frame");
            Assert.AreEqual(DeepZoomMode.On, e.deepZoom);
            Assert.AreEqual(0.1f, s.cycleSpeed, "the screen settings are not changed");
            Assert.AreEqual(DeepZoomMode.Auto, s.deepZoom);
            Assert.AreEqual(s.zoom, e.zoom, "zoom stays: the Henriksen tolerance is the on-screen one");
            Assert.AreEqual(FractalShaderSetup.HenriksenTolerance(s), FractalShaderSetup.HenriksenTolerance(e));
            Assert.AreEqual(DeepZoomMode.Off, ExportGeometry.GpuExportSettings(View(1.0, 0, 0), 1920, 1080, 0f).deepZoom);
        }

        [Test]
        public void GpuTileSize_ShrinksForCostlyViews() {
            Assert.AreEqual(1024, ExportGeometry.GpuTileSize(View(1, 0, 0), 16384));
            var costly = View(1, 0, 0);
            costly.iterations = 3000;
            Assert.AreEqual(512, ExportGeometry.GpuTileSize(costly, 16384));
            costly.iterations = 10000;
            Assert.AreEqual(256, ExportGeometry.GpuTileSize(costly, 16384));
            var deep = View(5e-4, -0.75, 0.1);
            deep.iterations = 4000;
            Assert.IsTrue(FractalShaderSetup.UsesDeepZoom(deep), "precondition: a deep view");
            Assert.AreEqual(256, ExportGeometry.GpuTileSize(deep, 16384));
            deep.iterations = MostIterationsOfTheGpuPage;
            Assert.AreEqual(128, ExportGeometry.GpuTileSize(deep, 16384), "the largest cost of the GPU page");
            Assert.AreEqual(300, ExportGeometry.GpuTileSize(View(1, 0, 0), 300), "never above the maximum texture size");
        }

        // The range of the iterations on the GPU page (YAFE.UI.IterationLimits; this assembly does not see it).
        const int LeastIterationsOfTheGpuPage = 10, MostIterationsOfTheGpuPage = 10000;

        // The ladder was made for a page limit of 1000 iterations. With the limit of 10 000, one draw call of a
        // deep view must not cost more than the most costly draw call of before.
        [Test]
        public void GpuTileSize_KeepsOneDrawCallAtTheCostOfBefore_ForEachIterationCountOfThePage() {
            long ceiling = (long)ExportGeometry.DefaultGpuTile * ExportGeometry.DefaultGpuTile * 1000L;
            foreach (double zoom in new[] { 1.0, 5e-4, 1e-30 }) {
                var s = View(zoom, -0.75, 0.1);
                long factor = FractalShaderSetup.UsesDeepZoom(s) ? 4L : 1L;
                Assert.AreEqual(zoom < 1.0 ? 4L : 1L, factor, "precondition: the views below 1e-3 are deep");
                for (int n = LeastIterationsOfTheGpuPage; n <= MostIterationsOfTheGpuPage; n++) {
                    s.iterations = n;
                    long tile = ExportGeometry.GpuTileSize(s, 16384);
                    if (tile * tile * n * factor > ceiling) {
                        Assert.Fail("zoom " + zoom + ", " + n + " iterations: a tile of " + tile + " pixels costs " +
                                    (tile * tile * n * factor) + ", more than " + ceiling);
                    }
                }
            }
        }

        // ---------------------------------------------------------------- 2D CPU

        static KernelParams Screen(FractalAlgorithm algorithm = FractalAlgorithm.Escape, int iters = 300) {
            // Seahorse valley, 750 x 750 like the CPU page.
            return KernelParams.FromView(750, 750, 0.03, 0.03, -0.745, 0.11, iters, 2, 2, 5000,
                                         FractalFamily.Polynomial, algorithm, false, 0, 0, Colormaps.Sin, false);
        }

        [Test]
        public void CpuExportParams_SameCentre_ContainFit_HenriksenToleranceKept() {
            KernelParams s = Screen();
            KernelParams e = ExportGeometry.CpuExportParams(s, 7680, 4320);
            Assert.AreEqual(s.ViewHeight, e.ViewHeight, 0.0);
            Assert.AreEqual(s.ViewWidth * 16.0 / 9.0, e.ViewWidth, 1e-15);
            Assert.AreEqual(s.XMin + s.ViewWidth / 2, e.XMin + e.ViewWidth / 2, 1e-15, "same centre x");
            Assert.AreEqual(s.YMin + s.ViewHeight / 2, e.YMin + e.ViewHeight / 2, 1e-15, "same centre y");
            Assert.AreEqual(s.PanX, e.PanX);
            Assert.AreEqual(s.PanY, e.PanY);
            Assert.AreEqual(s.ViewWidth / s.Detail, e.ViewWidth / e.Detail, 1e-4 * s.ViewWidth / s.Detail, "Henriksen tolerance");
            Assert.AreEqual(s.MaxIters, e.MaxIters);
            Assert.AreEqual(s.Colormap, e.Colormap);
        }

        [Test]
        public void CpuExportParams_ScreenSize_IsTheScreenRender() {
            KernelParams s = Screen();
            KernelParams e = ExportGeometry.CpuExportParams(s, 750, 750);
            for (int k = 0; k < 750; k += 7) {
                Assert.AreEqual(s.PixelX(k), e.PixelX(k), 0.0);
                Assert.AreEqual(s.PixelY(k), e.PixelY(k), 0.0);
            }
            Assert.AreEqual(s.Detail, e.Detail);
        }

        [Test]
        public void CpuBandParams_XIsBitExact_YWithinRounding() {
            KernelParams full = ExportGeometry.CpuExportParams(Screen(), 7680, 4320);
            double ulp = full.ViewHeight / full.Height * 1e-9;
            foreach (var band in ExportGeometry.Bands(7680, 4320, 137)) {
                KernelParams b = ExportGeometry.CpuBandParams(full, band.Y, band.Height);
                Assert.AreEqual(full.Detail, b.Detail);
                Assert.AreEqual(full.ViewWidth, b.ViewWidth, 0.0);
                for (int px = 0; px < 7680; px += 97) Assert.AreEqual(full.PixelX(px), b.PixelX(px), 0.0);
                for (int r = 0; r < band.Height; r += 5) {
                    Assert.AreEqual(full.PixelY(band.Y + r), b.PixelY(r), ulp, "row " + (band.Y + r));
                }
                Assert.AreEqual(full.PixelY(band.Y), b.PixelY(0), 0.0, "first row of a band is exact");
            }
        }

        static void RunToEnd(IEnumerator e) {
            var stack = new Stack<IEnumerator>();
            stack.Push(e);
            // A time limit, not a loop count: a threaded job yields more turns on a busy machine.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (stack.Count > 0) {
                if (clock.Elapsed.TotalSeconds > 120) Assert.Fail("render did not finish in 120 s");
                IEnumerator top = stack.Peek();
                if (!top.MoveNext()) { stack.Pop(); continue; }
                if (top.Current is IEnumerator nested) stack.Push(nested);
            }
        }

        static int Differences(Color32[] a, byte[] rgb, int width, int height, out int seamDiffs, IReadOnlyList<PixelRect> bands) {
            int diffs = 0;
            seamDiffs = 0;
            var seamRows = new HashSet<int>();
            foreach (var b in bands) { seamRows.Add(b.Y); seamRows.Add(b.Y + b.Height - 1); }
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    Color32 p = a[y * width + x];
                    int i = (y * width + x) * 3;
                    if (p.r != rgb[i] || p.g != rgb[i + 1] || p.b != rgb[i + 2]) {
                        diffs++;
                        if (seamRows.Contains(y)) seamDiffs++;
                    }
                }
            }
            return diffs;
        }

        [TestCase(FractalAlgorithm.Escape, true)]
        [TestCase(FractalAlgorithm.Escape, false)]
        [TestCase(FractalAlgorithm.Henriksen, true)]
        public void CpuBands_MatchOnePassRender(FractalAlgorithm algorithm, bool threads) {
            const int W = 320, H = 180;
            KernelParams full = ExportGeometry.CpuExportParams(Screen(algorithm), W, H);
            Color32[] onePass = FractalKernel.Render(in full);
            var tiles = CpuFractalTiles.FromExportParams(full, 7);
            tiles.AllowWorkers = false;
            tiles.AllowThreads = threads;
            tiles.SingleThreadBudgetMs = 1000f;
            var rgb = new byte[W * H * 3];
            RunToEnd(tiles.Render(rgb));
            Assert.IsNull(tiles.Error);
            Assert.AreEqual(1f, tiles.Progress, 1e-6f);
            int seam;
            int diffs = Differences(onePass, rgb, W, H, out seam, tiles.Bands);
            // y of a band differs from the one-pass y by rounding only: a few chaotic boundary pixels may change.
            Assert.LessOrEqual(diffs, W * H / 1000, "pixels that differ from the one-pass render: " + diffs + " (seam rows " + seam + ")");
            var colours = new HashSet<int>();
            for (int i = 0; i < rgb.Length; i += 3) colours.Add(rgb[i] << 16 | rgb[i + 1] << 8 | rgb[i + 2]);
            Assert.Greater(colours.Count, 10, "the view has structure, so the comparison means something");
        }

        // ---------------------------------------------------------------- 3D

        [Test]
        public void RaymarchCorners_SameAspect_AreTheCameraFrustum() {
            Matrix4x4 m = ExportGeometry.RaymarchExportCorners(60f, 16f / 9f, 1920, 1080);
            float tan = Mathf.Tan(30f * Mathf.Deg2Rad);
            Assert.AreEqual(new Vector4(-tan * 16f / 9f, tan, -1f, 0f).ToString("F5"), m.GetRow(0).ToString("F5"), "top left");
            Assert.AreEqual(new Vector4(tan * 16f / 9f, -tan, -1f, 0f).ToString("F5"), m.GetRow(2).ToString("F5"), "bottom right");
            Matrix4x4 square = ExportGeometry.RaymarchExportCorners(60f, 16f / 9f, 1000, 1000);
            Assert.AreEqual(tan * 16f / 9f, square.GetRow(1).x, 1e-5f, "narrower export keeps the horizontal field of view");
            Assert.AreEqual(tan * 16f / 9f, square.GetRow(1).y, 1e-5f, "and grows the vertical one");
        }

        [Test]
        public void RaymarchTileCorners_GiveEveryPixelItsOnePassRay() {
            const int W = 1920, H = 1080;
            Matrix4x4 full = ExportGeometry.RaymarchExportCorners(55f, 16f / 9f, W, H);
            var rnd = new System.Random(3);
            foreach (var tile in ExportGeometry.Tiles(W, H, 512, 512)) {
                Matrix4x4 tc = ExportGeometry.TileCorners(full, W, H, tile);
                for (int k = 0; k < 10; k++) {
                    int i = rnd.Next(tile.Width), j = rnd.Next(tile.Height);
                    Vector4 local = ExportGeometry.RayAt(tc.GetRow(3), tc.GetRow(2), tc.GetRow(0), (i + 0.5) / tile.Width, (j + 0.5) / tile.Height);
                    Vector4 global = ExportGeometry.RayAt(full.GetRow(3), full.GetRow(2), full.GetRow(0),
                                                          (tile.X + i + 0.5) / W, (tile.Y + j + 0.5) / H);
                    Assert.Less((local - global).magnitude, 1e-5f, "ray of pixel " + (tile.X + i) + "," + (tile.Y + j));
                }
            }
        }

        // ---------------------------------------------------------------- memory

        [Test]
        public void RgbBytes_8KIsAbout100MB() {
            Assert.AreEqual(7680L * 4320 * 3, ExportGeometry.RgbBytes(7680, 4320));
            Assert.Less(ExportGeometry.RgbBytes(7680, 4320), 100L * 1024 * 1024);
        }
    }
}
