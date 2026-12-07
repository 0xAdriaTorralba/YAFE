using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Export of orbit images without the scene (YAFE.Export: OrbitExport, OrbitExportTiles, OrbitScreenTiles): the
    /// accumulation at the export size on the main thread and on sampler threads, its stops (noise target, time limit,
    /// cancel), the progress, the thread budget and the screen image above the size limit. This test assembly does
    /// not reference YAFE.Export, so the tests reach it by reflection (no assembly definition changes). The PlayMode
    /// test Buddhabrot_Export_AccumulatesAtTheExportSize covers the path from the export button.
    /// </summary>
    public class BuddhabrotExportTests {

        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        // ---- helpers ----

        private static Type ExportType(string name) {
            Type t = Type.GetType("YAFE.Export." + name + ", YAFE.Export");
            Assert.IsNotNull(t, "type YAFE.Export." + name);
            return t;
        }

        /// <summary>Property or field of an object, or static member of a type.</summary>
        private static object Get(object target, string name) {
            Type t = target as Type ?? target.GetType();
            object instance = target is Type ? null : target;
            PropertyInfo prop = t.GetProperty(name, Any);
            if (prop != null) return prop.GetValue(instance);
            FieldInfo field = t.GetField(name, Any);
            Assert.IsNotNull(field, t.Name + "." + name);
            return field.GetValue(instance);
        }

        private static void Set(object target, string name, object value) {
            Type t = target as Type ?? target.GetType();
            object instance = target is Type ? null : target;
            FieldInfo field = t.GetField(name, Any);
            if (field != null) {
                field.SetValue(instance, value);
                return;
            }
            PropertyInfo prop = t.GetProperty(name, Any);
            Assert.IsNotNull(prop, t.Name + "." + name);
            prop.SetValue(instance, value);
        }

        private static object Call(object target, string name, params object[] args) {
            Type t = target as Type ?? target.GetType();
            object instance = target is Type ? null : target;
            MethodInfo m = t.GetMethod(name, Any);
            Assert.IsNotNull(m, t.Name + "." + name);
            return m.Invoke(instance, args);
        }

        private static int Running { get { return (int)Get(ExportType("OrbitExport"), "Running"); } }

        /// <summary>The default CPU view (centre -0.5 + 0i, half size 2) at another size.</summary>
        private static KernelParams View(int width, int height, int iters) {
            double ratio = (double)width / height;
            double hx = 2.0, hy = 2.0;
            if (ratio > 1.0) hx *= ratio; else hy /= ratio;
            return new KernelParams(width, height, -hx, -hy, 2.0 * hx, 2.0 * hy, -0.5, 0.0, iters, 2, 2, 3000,
                                    FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0.0, 0.0, 0, false);
        }

        private static BuddhabrotParams Params(BuddhabrotMode mode, int width, int height, int iters) {
            KernelParams k = View(width, height, iters);
            return BuddhabrotParams.FromKernel(in k, mode, 11u);
        }

        private static object NewView(BuddhabrotMode mode, double targetNoise, float maxSeconds) {
            object view = Activator.CreateInstance(ExportType("OrbitExportView"));
            Set(view, "Mode", mode);
            Set(view, "Tone", BuddhabrotTone.Default);
            Set(view, "TargetNoise", targetNoise);
            Set(view, "MaxSeconds", maxSeconds);
            Set(view, "SnapshotSeconds", 0.1f);
            Set(view, "Threads", 2);
            Set(view, "MainThreadBudgetMs", 4f);
            return view;
        }

        private static object NewTiles(in BuddhabrotParams p, object view, bool threads) {
            ConstructorInfo ctor = ExportType("OrbitExportTiles").GetConstructors()[0];
            object tiles = ctor.Invoke(new object[] { p, view });
            Set(tiles, "AllowThreads", threads);
            Set(tiles, "AllowWorkers", false);
            return tiles;
        }

        /// <summary>Steps a render as the export coroutine does, one step per millisecond or so.</summary>
        private static void RunToEnd(IEnumerator render, double limitMs) {
            var watch = Stopwatch.StartNew();
            while (render.MoveNext()) {
                Assert.Less(watch.Elapsed.TotalMilliseconds, limitMs, "the render did not end in time");
                Thread.Sleep(1);
            }
        }

        /// <summary>A tone-mapped orbit image: lit pixels, a bright figure, black outside |z| = 2 (the corner).</summary>
        private static void AssertOrbitImage(string what, byte[] rgb, int width, int height) {
            int lit = 0, max = 0;
            for (int i = 0; i < width * height; i++) {
                int v = Math.Max(rgb[3 * i], Math.Max(rgb[3 * i + 1], rgb[3 * i + 2]));
                if (v > 0) lit++;
                if (v > max) max = v;
            }
            Assert.Greater(lit, width * height / 50, what + ": lit pixels");
            Assert.GreaterOrEqual(max, 200, what + ": brightest pixel");
            Assert.AreEqual(0, rgb[0] + rgb[1] + rgb[2], what + ": corner pixel, outside |z| = 2");
        }

        private static string Stats(object tiles) {
            var inv = CultureInfo.InvariantCulture;
            return "stop=" + Get(tiles, "Stop") + " backend=" + Get(tiles, "Backend") + " samples=" + Get(tiles, "Samples") +
                   " noise=" + ((double)Get(tiles, "Noise")).ToString("F4", inv) + " snapshots=" + Get(tiles, "Snapshots") +
                   " accumulateMs=" + ((double)Get(tiles, "AccumulateMs")).ToString("F0", inv);
        }

        // ---- tests ----

        [Test]
        public void Export_Progress_ThreadBudget_AndNoOrbitViewWithoutASource() {
            Type e = ExportType("OrbitExport");
            Func<double, double, double, double, double> progress = (noise, target, elapsedMs, maxMs) =>
                (double)Call(e, "ProgressOf", noise, target, elapsedMs, maxMs);
            Assert.AreEqual(0.0, progress(double.PositiveInfinity, 0.015, 0.0, 60000.0), 1e-12, "no snapshot yet");
            Assert.AreEqual(0.25, progress(0.03, 0.015, 0.0, 60000.0), 1e-12, "noise falls as 1 / sqrt(samples)");
            Assert.AreEqual(0.5, progress(0.1, 0.015, 30000.0, 60000.0), 1e-12, "the time share when it is larger");
            Assert.AreEqual(0.5, progress(double.NaN, 0.015, 30000.0, 60000.0), 1e-12, "no noise measure");
            Assert.AreEqual(0.99, progress(0.01, 0.015, 0.0, 60000.0), 1e-12, "below 1 until the end");
            Assert.AreEqual(0.99, progress(0.1, 0.015, 90000.0, 60000.0), 1e-12, "below 1 until the end");

            // Sampler threads: the view's number, fewer when their histograms pass the budget, at least 2.
            BuddhabrotParams small = Params(BuddhabrotMode.Buddhabrot, 64, 48, 50);
            Assert.AreEqual(3, (int)Call(e, "ThreadsFor", small, 3));
            Assert.AreEqual(2, (int)Call(e, "ThreadsFor", small, 1), "two halves");
            BuddhabrotParams uhd = Params(BuddhabrotMode.Nebulabrot, 3840, 2160, 50);
            long budget = (long)Get(e, "SamplerBudgetBytes");
            Assert.AreEqual(512L * 1024L * 1024L, budget);
            Assert.AreEqual(5, (int)Call(e, "ThreadsFor", uhd, 64), "4K Nebulabrot: 100 MB per thread");
            try {
                Set(e, "SamplerBudgetBytes", 1L);
                Assert.AreEqual(2, (int)Call(e, "ThreadsFor", uhd, 64));
            } finally {
                Set(e, "SamplerBudgetBytes", budget);
            }

            // Desktop limit; no registered view shows this view as an orbit image: the escape-time export.
            Assert.AreEqual(3840L * 2160L, (long)Get(e, "MaxPixels"));
            KernelParams screen = View(750, 750, 100);
            Assert.IsNull(Call(e, "CreateRenderer", screen, 1920, 1080));
        }

        [Test]
        public void Export_MainThread_StopsAtTheTimeLimit_AndWritesTheImage() {
            const int w = 160, h = 120;
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, w, h, 50);
            object view = NewView(BuddhabrotMode.Buddhabrot, 1e-9, 0.4f);
            int running = Running;
            object tiles = NewTiles(in p, view, false);
            StringAssert.StartsWith("Buddhabrot accumulated at 160x120 until noise 0 or 0.4 s", (string)Get(tiles, "Description"));
            var rgb = new byte[w * h * 3];
            try {
                RunToEnd((IEnumerator)Call(tiles, "Render", rgb), 120000.0);
            } finally {
                ((IDisposable)tiles).Dispose();
            }
            UnityEngine.Debug.Log("[YAFE-TEST] export on the main thread: " + Stats(tiles));
            Assert.IsNull(Get(tiles, "Error"));
            Assert.AreEqual("time limit", Get(tiles, "Stop"));
            Assert.AreEqual("main thread", Get(tiles, "Backend"));
            Assert.GreaterOrEqual((int)Get(tiles, "Snapshots"), 1);
            Assert.Greater((long)Get(tiles, "Samples"), 0L);
            Assert.Greater((double)Get(tiles, "Noise"), 1e-9);
            Assert.GreaterOrEqual((double)Get(tiles, "AccumulateMs"), 400.0);
            Assert.AreEqual(1f, (float)Get(tiles, "Progress"));
            Assert.AreEqual(running, Running, "the export has ended");
            Assert.AreSame(tiles, Get(ExportType("OrbitExport"), "Last"));
            AssertOrbitImage("main thread", rgb, w, h);
        }

        [Test]
        public void Export_Threads_ConvergeToTheNoiseTarget() {
            const int w = 160, h = 120;
            BuddhabrotParams p = Params(BuddhabrotMode.Nebulabrot, w, h, 100);
            object view = NewView(BuddhabrotMode.Nebulabrot, 0.05, 120f);
            int running = Running;
            object tiles = NewTiles(in p, view, true);
            var rgb = new byte[w * h * 3];
            try {
                RunToEnd((IEnumerator)Call(tiles, "Render", rgb), 180000.0);
            } finally {
                ((IDisposable)tiles).Dispose();
            }
            UnityEngine.Debug.Log("[YAFE-TEST] export on threads: " + Stats(tiles));
            Assert.IsNull(Get(tiles, "Error"));
            Assert.AreEqual("converged", Get(tiles, "Stop"));
            Assert.AreEqual("CPU 2 threads", Get(tiles, "Backend"));
            Assert.LessOrEqual((double)Get(tiles, "Noise"), 0.05);
            Assert.AreEqual(1f, (float)Get(tiles, "Progress"));
            Assert.AreEqual(running, Running);
            AssertOrbitImage("threads", rgb, w, h);
            // The image is the exact totals of the threads after their end (not a copy made while they write):
            // every count has its mirror image, so mirrored pixels are equal.
            int asym = 0;
            for (int y = 0; y < h / 2; y++) {
                for (int x = 0; x < w; x++) {
                    int a = 3 * (y * w + x), b = 3 * ((h - 1 - y) * w + x);
                    if (rgb[a] != rgb[b] || rgb[a + 1] != rgb[b + 1] || rgb[a + 2] != rgb[b + 2]) asym++;
                }
            }
            Assert.AreEqual(0, asym, "pixels that differ from their mirror image");
            // Nebulabrot colours: some pixels are not grey.
            int coloured = 0;
            for (int i = 0; i < w * h; i++) if (rgb[3 * i] != rgb[3 * i + 2]) coloured++;
            Assert.Greater(coloured, w * h / 100, "coloured pixels");
        }

        [Test]
        public void Export_Dispose_CancelsTheRender() {
            const int w = 320, h = 240;
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, w, h, 200);
            object view = NewView(BuddhabrotMode.Buddhabrot, 1e-9, 600f);
            int running = Running;
            object tiles = NewTiles(in p, view, true);
            var rgb = new byte[w * h * 3];
            IEnumerator render = (IEnumerator)Call(tiles, "Render", rgb);
            try {
                Assert.IsTrue(render.MoveNext());
                Assert.AreEqual(running + 1, Running, "the export has started");
                for (int k = 0; k < 20; k++) {
                    Assert.IsTrue(render.MoveNext());
                    Thread.Sleep(5);
                }
            } finally {
                ((IDisposable)tiles).Dispose();
            }
            Assert.AreEqual("cancelled", Get(tiles, "Stop"));
            Assert.AreEqual(running, Running, "Dispose ends the export");
            Assert.IsFalse(render.MoveNext(), "the render ends at its next step");
            Assert.AreEqual(running, Running);
            Assert.Less((float)Get(tiles, "Progress"), 1f);
            Assert.IsNull(Get(tiles, "Error"));
            // Every sampler thread ends (each finishes its batch first).
            var watch = Stopwatch.StartNew();
            while (BuddhabrotJob.LiveThreads > 0 && watch.Elapsed.TotalSeconds < 30.0) Thread.Sleep(5);
            Assert.AreEqual(0, BuddhabrotJob.LiveThreads, "sampler threads after the cancel");
            UnityEngine.Debug.Log("[YAFE-TEST] export cancel: threads ended " + watch.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms after Dispose");
        }

        [Test]
        public void Export_SmallBuffer_IsAnError() {
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, 64, 48, 50);
            int running = Running;
            object tiles = NewTiles(in p, NewView(BuddhabrotMode.Buddhabrot, 0.05, 10f), false);
            RunToEnd((IEnumerator)Call(tiles, "Render", new byte[64 * 48 * 3 - 1]), 10000.0);
            ((IDisposable)tiles).Dispose();
            Assert.AreEqual("image buffer too small", Get(tiles, "Error"));
            Assert.IsNull(Get(tiles, "Stop"));
            Assert.AreEqual(running, Running);
        }

        [Test]
        public void Export_AboveTheLimit_IsTheScreenImage_AndSaysSo() {
            object view = NewView(BuddhabrotMode.Nebulabrot, 0.015, 60f);
            var pixels = new Color32[4 * 3];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32((byte)(1 + i), (byte)(2 * i), (byte)(3 * i), 255);
            Set(view, "ScreenImage", (Func<Color32[]>)(() => pixels));
            Set(view, "ScreenWidth", 4);
            Set(view, "ScreenHeight", 3);
            Type screenTiles = ExportType("OrbitScreenTiles");
            object tiles = Activator.CreateInstance(screenTiles, view, 7680, 4320);
            Assert.AreEqual(4, Get(tiles, "Width"));
            Assert.AreEqual(3, Get(tiles, "Height"));
            Assert.AreEqual(7680, Get(tiles, "RequestedWidth"));
            Assert.AreEqual(4320, Get(tiles, "RequestedHeight"));
            string description = (string)Get(tiles, "Description");
            StringAssert.Contains("7680x4320 is above the 3840x2160 limit of orbit exports", description);
            StringAssert.Contains("this is the 4x3 Nebulabrot image of the screen", description);
            var rgb = new byte[4 * 3 * 3];
            RunToEnd((IEnumerator)Call(tiles, "Render", rgb), 10000.0);
            Assert.IsNull(Get(tiles, "Error"));
            Assert.AreEqual(1f, (float)Get(tiles, "Progress"));
            for (int i = 0; i < pixels.Length; i++) {
                Assert.AreEqual(pixels[i].r, rgb[3 * i], "r " + i);
                Assert.AreEqual(pixels[i].g, rgb[3 * i + 1], "g " + i);
                Assert.AreEqual(pixels[i].b, rgb[3 * i + 2], "b " + i);
            }

            // A view without a finished image: an error, so the pipeline writes no file.
            Set(view, "ScreenImage", (Func<Color32[]>)(() => null));
            object empty = Activator.CreateInstance(screenTiles, view, 7680, 4320);
            RunToEnd((IEnumerator)Call(empty, "Render", new byte[4 * 3 * 3]), 10000.0);
            StringAssert.Contains("has no Nebulabrot image yet", (string)Get(empty, "Error"));
        }
    }
}
