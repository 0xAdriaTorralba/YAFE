using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using YAFE.GPU;
using YAFE.GPU.TestShared;

namespace YAFE.Export.Tests {

    /// The video export (docs/design/VIDEO.md): the moving values, the movie file, the image sequence, and the frames.
    public class VideoTests {

        string folder;

        [SetUp]
        public void MakeFolder() {
            folder = Path.Combine(Path.GetTempPath(), "yafe-video-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void RemoveFolder() { Directory.Delete(folder, true); }

        // ---- the moving values ----

        [Test]
        public void Zoom_StartsWide_EndsOnTheViewExactly_AndNeverGoesBack() {
            const int n = 300;
            const double to = 1.2345e-30;
            Assert.AreEqual(4.0, VideoPath.ZoomSize(4.0, to, VideoPath.Time(0, n)));
            Assert.AreEqual(to, VideoPath.ZoomSize(4.0, to, VideoPath.Time(n - 1, n)));
            var steps = new List<double>();
            double last = 4.0;
            for (int i = 1; i < n; i++) {
                double size = VideoPath.ZoomSize(4.0, to, VideoPath.Time(i, n));
                Assert.Less(size, last, "frame " + i);
                steps.Add(last / size);
                last = size;
            }
            // One speed in the middle part.
            for (int i = 60; i < 240; i++) Assert.AreEqual(steps[150], steps[i], steps[150] * 1e-6, "step " + i);
            // A soft start and end.
            Assert.Less(Math.Log(steps[0]), 0.1 * Math.Log(steps[150]));
            Assert.Less(Math.Log(steps[n - 2]), 0.1 * Math.Log(steps[150]));
        }

        [TestCase(-0.8, 0.156)]
        [TestCase(0.0, 0.0)]
        public void JuliaLoop_StartsOnTheConstant_AndStaysOnOneCircle(double cx, double cy) {
            const int n = 150;
            const double r = 0.04;
            VideoPath.JuliaLoop(cx, cy, r, 0, n, out double x0, out double y0);
            Assert.AreEqual(cx, x0, 1e-12);
            Assert.AreEqual(cy, y0, 1e-12);
            VideoPath.JuliaLoop(cx, cy, r, n / 2, n, out double hx, out double hy);
            Assert.AreEqual(2 * r, Math.Sqrt((hx - cx) * (hx - cx) + (hy - cy) * (hy - cy)), 1e-12, "half way is the other side of the circle");
            double px = x0, py = y0, step = 2 * r * Math.Sin(Math.PI / n);
            for (int i = 1; i <= n; i++) {   // frame n is frame 0 of the next loop
                VideoPath.JuliaLoop(cx, cy, r, i, n, out double x, out double y);
                Assert.AreEqual(step, Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py)), 1e-12, "the same step at frame " + i);
                px = x; py = y;
            }
            Assert.AreEqual(cx, px, 1e-12);
            Assert.AreEqual(cy, py, 1e-12);
        }

        [Test]
        public void PowerLoop_GoesToTheTop_AndComesBack() {
            Assert.AreEqual(2.0, VideoPath.PowerLoop(2, 8, 0, 300), 1e-12);
            Assert.AreEqual(8.0, VideoPath.PowerLoop(2, 8, 150, 300), 1e-12);
            Assert.AreEqual(VideoPath.PowerLoop(2, 8, 1, 300), VideoPath.PowerLoop(2, 8, 299, 300), 1e-12);
        }

        // ---- the files ----

        static uint U32(byte[] b, long at) { return (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]); }
        static ulong U64(byte[] b, long at) { return (ulong)U32(b, at) << 32 | U32(b, at + 4); }

        // The place of the data of an atom inside [from, to), by its path.
        static long Find(byte[] b, long from, long to, string path, out long end) {
            string name = path.Split('/')[0];
            for (long at = from; at + 8 <= to;) {
                long size = U32(b, at), data = at + 8;
                if (size == 1) { size = (long)U64(b, at + 8); data = at + 16; }
                Assert.GreaterOrEqual(size, 8, "atom size at " + at);
                Assert.LessOrEqual(at + size, to, "the atom at " + at + " is inside its parent");
                if (Encoding.ASCII.GetString(b, (int)at + 4, 4) == name) {
                    end = at + size;
                    return path.Length > name.Length ? Find(b, data, end, path.Substring(name.Length + 1), out end) : data;
                }
                at += size;
            }
            Assert.Fail(path + " not found");
            end = 0;
            return 0;
        }

        static Texture2D Flat(int w, int h, Color32 c) {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = c;
            t.SetPixels32(px);
            t.Apply(false);
            return t;
        }

        [Test]
        public void Movie_HasEachFrameAtItsPlace() {
            string path = Path.Combine(folder, "a.mov");
            var colours = new[] { new Color32(200, 30, 30, 255), new Color32(30, 200, 30, 255), new Color32(30, 30, 200, 255) };
            using (var w = new MjpegMovWriter(path, 64, 32, 30)) {
                foreach (var c in colours) {
                    var t = Flat(64, 32, c);
                    w.Add(t);
                    UnityEngine.Object.DestroyImmediate(t);
                }
                w.Finish();
                Assert.IsNull(w.Error);
                Assert.IsTrue(w.Finished);
            }
            byte[] b = File.ReadAllBytes(path);
            const string table = "moov/trak/mdia/minf/stbl/";
            long stsz = Find(b, 0, b.Length, table + "stsz", out _), co64 = Find(b, 0, b.Length, table + "co64", out _);
            long mdat = Find(b, 0, b.Length, "mdat", out long mdatEnd);
            Assert.AreEqual(3u, U32(b, stsz + 8));
            Assert.AreEqual(3u, U32(b, co64 + 4));
            Assert.AreEqual(30u, U32(b, Find(b, 0, b.Length, "moov/trak/mdia/mdhd", out _) + 12), "time scale");
            Assert.AreEqual(3u, U32(b, Find(b, 0, b.Length, "moov/trak/mdia/mdhd", out _) + 16), "duration");
            long expected = mdat;
            for (int i = 0; i < 3; i++) {
                long at = (long)U64(b, co64 + 8 + 8 * i), size = U32(b, stsz + 12 + 4 * i);
                Assert.AreEqual(expected, at, "frame " + i + " follows the one before");
                expected = at + size;
                var jpeg = new byte[size];
                Array.Copy(b, at, jpeg, 0, size);
                var t = new Texture2D(2, 2);
                Assert.IsTrue(t.LoadImage(jpeg), "frame " + i + " is a JPEG");
                Assert.AreEqual(64, t.width);
                Color32 got = t.GetPixel(20, 10);
                Assert.AreEqual(colours[i].r, got.r, 6);
                Assert.AreEqual(colours[i].g, got.g, 6);
                Assert.AreEqual(colours[i].b, got.b, 6);
                UnityEngine.Object.DestroyImmediate(t);
            }
            Assert.AreEqual(mdatEnd, expected, "the frames fill the data atom");
        }

        [Test]
        public void Movie_ThatIsStopped_LeavesNoFile_AndKeepsTheOldOne() {
            string path = Path.Combine(folder, "a.mov");
            using (var w = new MjpegMovWriter(path, 64, 32, 30)) Assert.AreEqual(1, Directory.GetFiles(folder).Length, "the unfinished file");
            Assert.IsEmpty(Directory.GetFiles(folder));

            // The user chose a file that was there before.
            File.WriteAllText(path, "old");
            using (var w = new MjpegMovWriter(path, 64, 32, 30)) { }
            Assert.AreEqual("old", File.ReadAllText(path), "a video that was stopped does not touch it");
            var t = Flat(64, 32, new Color32(10, 20, 30, 255));
            try {
                using (var w = new MjpegMovWriter(path, 64, 32, 30)) {
                    w.Add(t);
                    w.Finish();
                    Assert.IsTrue(w.Finished, w.Error);
                }
            } finally { UnityEngine.Object.DestroyImmediate(t); }
            Assert.Greater(new FileInfo(path).Length, 500, "a complete video takes its place");
            Assert.AreEqual(1, Directory.GetFiles(folder).Length);
        }

        [Test]
        public void Movie_NeverTouchesAnotherPartFile() {
            string path = Path.Combine(folder, "a.mov");
            File.WriteAllText(path + ".part", "of the user");
            using (var w = new MjpegMovWriter(path, 64, 32, 30)) { }
            Assert.AreEqual("of the user", File.ReadAllText(path + ".part"));
            Assert.AreEqual(1, Directory.GetFiles(folder).Length);
        }

        [Test]
        public void Movie_ThatCannotHaveItsName_GetsAnother() {
            // A folder with the name of the movie: the movie cannot take it.
            string path = Path.Combine(folder, "a.mov");
            Directory.CreateDirectory(path);
            var t = Flat(64, 32, new Color32(10, 20, 30, 255));
            try {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                using (var w = new MjpegMovWriter(path, 64, 32, 30)) {
                    w.Add(t);
                    w.Finish();
                    Assert.IsTrue(w.Finished);
                    Assert.AreNotEqual(path, w.Path);
                    Assert.Greater(new FileInfo(w.Path).Length, 500, "the complete movie is there");
                }
            } finally { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; UnityEngine.Object.DestroyImmediate(t); }
        }

        [Test]
        public void ZoomStart_HasTheWholeSet() {
            Assert.AreEqual(4.0, VideoPath.WideSize(-0.5, 0, 16.0 / 9, true), 1e-12);
            // The spiral near i: the bottom of the set, -1.12, is in the frame.
            Assert.Less(0.9563 - 0.5 * VideoPath.WideSize(-0.1011, 0.9563, 16.0 / 9, true), -1.13);
            Assert.AreEqual(6.0, VideoPath.WideSize(0, 1, 16.0 / 9, false), 1e-12);
        }

        [Test]
        public void ColoursStay_WhenThePaletteChanges() {
            GpuTestGuard.RequireGraphicsDevice();
            Color32[] Table(Color32 c) { var t = new Color32[PaletteLibrary.Width]; for (int i = 0; i < t.Length; i++) t[i] = c; return t; }
            var red = new[] { Table(new Color32(200, 20, 20, 255)) };
            try {
                FractalCatalog.SetCustomPalettes(new[] { "Video Test" }, red);
                var screen = Seahorse(1e-2);
                screen.colorMode = "Video Test";
                using (var frames = new PlaneVideoFrames(screen, VideoMotion.Zoom, 160, 90, 5, 0f)) {
                    var before = Draw(frames, 1);
                    FractalCatalog.SetCustomPalettes(new[] { "Video Test" }, new[] { Table(new Color32(20, 20, 200, 255)) });
                    PaletteLibrary.GetTexture(FractalCatalog.FindPalette(FractalCatalog.FindColorMode("Video Test").PaletteName));
                    Assert.Less(MeanDifference(before, Draw(frames, 1)), 0.01, "changed");
                    FractalCatalog.SetCustomPalettes(new string[0], new Color32[0][]);
                    Assert.Less(MeanDifference(before, Draw(frames, 1)), 0.01, "deleted");
                }
            } finally { FractalCatalog.SetCustomPalettes(new string[0], new Color32[0][]); }
        }

        [Test]
        public void ImageSequence_IsNumbered_AndNeverDeletesOtherFiles() {
            var t = Flat(16, 16, new Color32(10, 20, 30, 255));
            try {
                string done = Path.Combine(folder, "done");
                using (var w = new PngSequenceWriter(done)) { w.Add(t); w.Add(t); w.Finish(); }
                CollectionAssert.AreEquivalent(new[] { "frame_00000.png", "frame_00001.png" }, Names(done));

                string mine = Path.Combine(folder, "mine");
                Directory.CreateDirectory(mine);
                File.WriteAllText(Path.Combine(mine, "notes.txt"), "keep");
                File.WriteAllText(Path.Combine(mine, "frame_00001.png"), "keep");
                using (var w = new PngSequenceWriter(mine)) {
                    w.Add(t);
                    w.Add(t);
                    Assert.IsNotNull(w.Error, "a file with that name was there before");
                }
                CollectionAssert.AreEquivalent(new[] { "notes.txt", "frame_00001.png" }, Names(mine));
                Assert.AreEqual("keep", File.ReadAllText(Path.Combine(mine, "frame_00001.png")));

                string stopped = Path.Combine(folder, "stopped");
                using (var w = new PngSequenceWriter(stopped)) w.Add(t);
                Assert.IsFalse(Directory.Exists(stopped));
            } finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        static List<string> Names(string dir) {
            var list = new List<string>();
            foreach (string f in Directory.GetFiles(dir)) list.Add(Path.GetFileName(f));
            return list;
        }

        // ---- the frames ----

        static Color32[] Draw(VideoFrames frames, int i) {
            IEnumerator steps = frames.Draw(i);
            while (steps.MoveNext()) { }
            Assert.IsNull(frames.Error, frames.Error);
            return frames.Frame.GetPixels32();
        }

        // The image export of the same view.
        static Color32[] Image(Fractal2DSettings s, int w, int h) {
            var renderer = new GpuFractalTiles(s, w, h, 0f);
            try {
                var rgb = new byte[ExportGeometry.RgbBytes(w, h)];
                IEnumerator steps = renderer.Render(rgb);
                while (steps.MoveNext()) { }
                Assert.IsNull(renderer.Error, renderer.Error);
                var px = new Color32[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = TileStitcher.GetPixel(rgb, w, i % w, i / w);
                return px;
            } finally { renderer.Dispose(); }
        }

        static double MeanDifference(Color32[] a, Color32[] b) {
            Assert.AreEqual(a.Length, b.Length);
            double sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
            return sum / (3.0 * a.Length);
        }

        static Fractal2DSettings Seahorse(double size) {
            return new Fractal2DSettings { panX = 0.77661059259970186, panY = -0.13460896167502817, zoom = size, iterations = 800, colorMode = "Smooth Ultra (gradient)" };
        }

        [TestCase(1e-3)]
        [TestCase(1e-13)]   // the last frames use the perturbation path, the first ones do not
        public void ZoomFrames_AreTheImagesOfTheirViews(double size) {
            GpuTestGuard.RequireGraphicsDevice();
            const int w = 320, h = 180, n = 31;
            var screen = Seahorse(size);
            using (var frames = new PlaneVideoFrames(screen, VideoMotion.Zoom, w, h, n, 0f)) {
                // Not in order: a frame depends only on its number.
                foreach (int i in new[] { n - 1, 0, n / 2 }) {
                    var view = screen.Clone();
                    view.zoom = frames.SizeAt(i);
                    Assert.Less(MeanDifference(Draw(frames, i), Image(view, w, h)), 0.01, "frame " + i);
                }
                Assert.AreEqual(4.0, frames.SizeAt(0), 1e-12);
                Assert.AreEqual(size, frames.SizeAt(n - 1), size * 1e-12);
            }
            Assert.AreEqual(size, screen.zoom, "the settings of the screen do not change");
        }

        [Test]
        public void JuliaFrames_Move_AndTheFirstOneIsTheScreen() {
            GpuTestGuard.RequireGraphicsDevice();
            var screen = new Fractal2DSettings { julia = true, seedX = -0.8f, seedY = 0.156f, zoom = 3.0, iterations = 300, colorMode = "Smooth Ultra (gradient)" };
            using (var frames = new PlaneVideoFrames(screen, VideoMotion.JuliaSeed, 320, 180, 60, 0f)) {
                var first = Draw(frames, 0);
                Assert.Less(MeanDifference(first, Image(screen, 320, 180)), 0.01);
                Assert.Greater(MeanDifference(first, Draw(frames, 30)), 5.0, "half way is another picture");
                Assert.Less(MeanDifference(first, Draw(frames, 60)), 0.05, "the loop closes");
            }
        }

        [Test]
        public void FourPointsPerPixel_AreAMean_OfTheSameView() {
            GpuTestGuard.RequireGraphicsDevice();
            var screen = Seahorse(1e-3);
            using (var one = new PlaneVideoFrames(screen, VideoMotion.Zoom, 640, 360, 2, 0f))
            using (var two = new PlaneVideoFrames(screen, VideoMotion.Zoom, 320, 180, 2, 0f, 0.04, 2)) {
                Color32[] fine = Draw(one, 1), mean = Draw(two, 1);
                double sum = 0;
                for (int y = 0; y < 180; y++) for (int x = 0; x < 320; x++) {
                    int g = 0;
                    for (int k = 0; k < 4; k++) g += fine[(2 * y + k / 2) * 640 + 2 * x + k % 2].g;
                    sum += Math.Abs(g / 4.0 - mean[y * 320 + x].g);
                }
                Assert.Less(sum / (320 * 180), 25.0);
            }
        }

        [Test]
        public void CanZoom_NeedsASmallerView() {
            Assert.IsFalse(PlaneVideoFrames.CanZoom(Seahorse(4.0)));
            Assert.IsTrue(PlaneVideoFrames.CanZoom(Seahorse(1.0)));
        }
    }
}
