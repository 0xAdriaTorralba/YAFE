using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Progressive rendering on the real 2D CPU tab of FractalsUIScene (desktop backends: managed threads and the
    /// single-thread coroutine): the finished image equals the one-pass render and the kernel image, coarse images
    /// of the new view come before it, a fast render shows no coarse image, and a render that is cut off in the
    /// middle of a pass leaves no trace in the next image. The last test measures the time to the first image.
    /// The scene scripts live in Assembly-CSharp, so the test reads them through reflection.
    /// </summary>
    public class CpuProgressivePlayModeTests {

        private const string SceneName = "FractalsUIScene";
        private const string CpuPageName = "Page 1 - 2D Fractals CPU";
        // A test waits up to 300 s for one render on a busy machine, and the test framework stops a test after
        // 180 s. The tests with slow renders set this limit for the whole test.
        private const int LongTestMs = 900000;
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<string> errors = new List<string>();
        private readonly List<string> allLogs = new List<string>();

        private Component mandelbrot;
        private Component julia;

        [SetUp]
        public void ClearSavedUiState() { YAFE.UI.YafePrefs.DeleteAll(); }

        [TearDown]
        public void ClearSavedUiStateAfter() { YAFE.UI.YafePrefs.DeleteAll(); }

        private void OnLog(string condition, string stackTrace, LogType type) {
            allLogs.Add(condition);
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            string all = condition + "\n" + stackTrace;
            if (all.Contains("FractalCPU") || all.Contains("MandelbrotCPU") || all.Contains("JuliaCPU") || all.Contains("YAFE.Compute")) {
                errors.Add(condition + "\n" + stackTrace);
            }
        }

        private static string OutDir() {
            string dir = Environment.GetEnvironmentVariable("YAFE_VERIFY_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.temporaryCachePath, "yafe-verify");
            dir = Path.Combine(dir, "progressive");
            Directory.CreateDirectory(dir);
            return dir;
        }

        // ---- reflection helpers ----

        private static object Field(object o, string name) {
            FieldInfo f = o.GetType().GetField(name, All);
            Assert.IsNotNull(f, o.GetType().Name + "." + name);
            return f.GetValue(o);
        }

        private static void SetField(object o, string name, object value) {
            FieldInfo f = o.GetType().GetField(name, All);
            Assert.IsNotNull(f, o.GetType().Name + "." + name);
            f.SetValue(o, value);
        }

        private static T Prop<T>(object o, string name) {
            PropertyInfo p = o.GetType().GetProperty(name, All);
            Assert.IsNotNull(p, o.GetType().Name + "." + name);
            return (T) p.GetValue(o);
        }

        private static object Rp(Component fractal) { return Field(fractal, "rp"); }
        private static object Fp(Component fractal) { return Field(fractal, "fp"); }
        private static bool Finished(Component fractal) { return (bool) Field(Rp(fractal), "finished"); }
        private static Texture2D Texture(Component fractal) { return (Texture2D) Field(Rp(fractal), "tex2D"); }
        private static Color32[] Pixels(Component fractal) { return Texture(fractal).GetPixels32(); }
        private static string Backend(Component fractal) { return Prop<string>(fractal, "LastRenderBackend"); }
        private static int RenderSerial(Component fractal) { return Prop<int>(fractal, "RenderSerial"); }
        private static int ImageSerial(Component fractal) { return Prop<int>(fractal, "ImageSerial"); }
        private static int ImageBlock(Component fractal) { return Prop<int>(fractal, "ImageBlock"); }

        private static KernelParams Params(Component fractal) {
            return (KernelParams) fractal.GetType().GetMethod("BuildParams").Invoke(fractal, null);
        }

        private static void Draw(Component fractal) {
            if (fractal.GetType().Name == "JuliaCPU") fractal.GetType().GetMethod("RedrawCurrent").Invoke(fractal, null);
            else fractal.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(fractal, null);
        }

        private static void SetView(Component fractal, double centreX, double centreY, double half) {
            object rp = Rp(fractal);
            SetField(rp, "panX", centreX);
            SetField(rp, "panY", centreY);
            SetField(rp, "xmax", half);
            SetField(rp, "ymax", half);
        }

        private static void Configure(Component fractal, bool parallel, bool progressive, float coarseMinRemainingMs) {
            SetField(Rp(fractal), "parallel", parallel);
            SetField(fractal, "progressive", progressive);
            SetField(fractal, "coarseMinRemainingMs", coarseMinRemainingMs);
        }

        private static IEnumerator WaitFinished(Component fractal, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (!Finished(fractal)) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail(fractal.name + " did not finish within " + timeout + " s");
                yield return null;
            }
        }

        private static int Differing(Color32[] a, Color32[] b) {
            Assert.AreEqual(a.Length, b.Length, "image size");
            int diff = 0;
            for (int k = 0; k < a.Length; k++) if (!a[k].Equals(b[k])) diff++;
            return diff;
        }

        // Pixels of a state that are not the value of the final image at the nearest sample of a pass grid with a
        // step of 'block' or less. A complete or half-refined progressive image has none.
        private static int NotProgressive(Color32[] state, Color32[] final, int width, int height, int[] steps, int block) {
            int bad = 0;
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    Color32 c = state[y * width + x];
                    bool ok = false;
                    for (int k = 0; k < steps.Length && !ok; k++) {
                        int s = steps[k];
                        if (s > block) continue;
                        int sx = ProgressivePlan.SampleIndexOf(x, s, width) * s;
                        int sy = ProgressivePlan.SampleIndexOf(y, s, height) * s;
                        ok = final[sy * width + sx].Equals(c);
                    }
                    if (!ok) bad++;
                }
            }
            return bad;
        }

        private IEnumerator OpenCpuTab() {
            SceneManager.LoadScene(SceneName);
            yield return null;
            yield return null;
            GameObject page = null;
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>()) {
                if (go.name == CpuPageName && go.scene.IsValid()) { page = go; break; }
            }
            Assert.IsNotNull(page, "CPU page not found");
            Transform t = page.transform;
            while (t != null) { t.gameObject.SetActive(true); t = t.parent; }
            yield return null;
            mandelbrot = GameObject.FindGameObjectWithTag("Mandelbrot").GetComponent("MandelbrotCPU");
            julia = GameObject.FindGameObjectWithTag("Julia").GetComponent("JuliaCPU");
            Assert.IsNotNull(mandelbrot, "MandelbrotCPU missing");
            Assert.IsNotNull(julia, "JuliaCPU missing");
            // InterfaceController renders both fractals once the page is active; let that finish first.
            for (int k = 0; k < 3; k++) yield return null;
            yield return WaitFinished(mandelbrot, 60f);
            yield return WaitFinished(julia, 60f);
            yield return null;
        }

        private IEnumerator Guarded(Func<IEnumerator> body) {
            errors.Clear();
            allLogs.Clear();
            Application.logMessageReceived += OnLog;
            LogAssert.ignoreFailingMessages = true;
            try {
                yield return OpenCpuTab();
                yield return body();
                Assert.IsEmpty(errors, "Errors from CPU renderer scripts:\n" + string.Join("\n---\n", errors));
            } finally {
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = false;
            }
        }

        // ---- tests ----

        // Acceptance: the result is the same image as the one-pass render (today's render) and as the kernel.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Progressive_FinalImage_EqualsTheOnePassRenderAndTheKernel() {
            yield return Guarded(FinalImageBody);
        }

        private IEnumerator FinalImageBody() {
            SetField(Fp(mandelbrot), "maxIters", 400);
            SetField(Fp(julia), "maxIters", 400);
            SetView(mandelbrot, -0.75, 0.1, 0.4);
            foreach (Component fractal in new[] { mandelbrot, julia }) {
                KernelParams p = Params(fractal);
                Color32[] kernel = FractalKernel.Render(in p);
                foreach (bool parallel in new[] { true, false }) {
                    Color32[] onePass = null;
                    foreach (bool progressive in new[] { false, true }) {
                        string what = fractal.GetType().Name + (parallel ? " parallel" : " single thread") + (progressive ? " progressive" : " one pass");
                        Configure(fractal, parallel, progressive, 0f);
                        Draw(fractal);
                        yield return WaitFinished(fractal, 120f);
                        if (parallel) StringAssert.Contains("threads", Backend(fractal), what);
                        else Assert.AreEqual("single thread", Backend(fractal), what);
                        Assert.AreEqual(progressive ? 4 : 1, Prop<int>(fractal, "LastRenderPasses"), what + ": passes");
                        Assert.AreEqual(1, ImageBlock(fractal), what + ": the image in the texture is the final image");
                        Assert.AreEqual(RenderSerial(fractal), ImageSerial(fractal), what + ": the texture shows the last render");
                        Color32[] image = Pixels(fractal);
                        Assert.AreEqual(0, Differing(kernel, image), what + ": pixels that differ from FractalKernel.Render");
                        if (!progressive) {
                            onePass = image;
                            Assert.AreEqual(1, Prop<int>(fractal, "LastFirstImageBlock"), what + ": the only image is the final image");
                        } else {
                            Assert.AreEqual(0, Differing(onePass, image), what + ": pixels that differ from the one-pass render");
                        }
                        File.WriteAllBytes(Path.Combine(OutDir(), what.Replace(' ', '_') + ".png"), Texture(fractal).EncodeToPNG());
                    }
                }
            }
        }

        // Acceptance: the render of a new view shows quickly as coarse passes. Until the first pass is complete the
        // texture keeps the image before it; then every state is a complete image of the new view.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Progressive_ShowsCoarseImagesOfTheNewView_ThenTheFinalImage() {
            yield return Guarded(CoarseImagesBody);
        }

        private IEnumerator CoarseImagesBody() {
            SetField(Fp(mandelbrot), "maxIters", 1500);
            foreach (bool parallel in new[] { true, false }) {
                string what = parallel ? "parallel" : "single thread";
                // A finished image of another view first.
                Configure(mandelbrot, parallel, true, 0f);
                SetView(mandelbrot, -0.5, 0.0, 2.0);
                Draw(mandelbrot);
                yield return WaitFinished(mandelbrot, 300f);
                Color32[] before = Pixels(mandelbrot);

                // The new view: the main cardioid fills most of it, so the render is slow.
                SetView(mandelbrot, -0.3, 0.0, 0.7);
                KernelParams p = Params(mandelbrot);
                int[] steps = ProgressivePlan.Steps(p.Width, p.Height, p.MaxIters);
                CollectionAssert.AreEqual(new[] { 8, 4, 2, 1 }, steps);
                Color32[] final = FractalKernel.Render(in p);
                allLogs.Clear();
                Draw(mandelbrot);
                int serial = RenderSerial(mandelbrot);

                int coarseStates = 0, lastBlock = int.MaxValue, firstBlock = 0, keptOld = 0, worst = 0;
                bool sawCoarse = false;
                float start = Time.realtimeSinceStartup;
                while (!Finished(mandelbrot)) {
                    Assert.Less(Time.realtimeSinceStartup - start, 300f, what + ": render did not finish");
                    if (ImageSerial(mandelbrot) != serial) {
                        // No complete pass yet: nothing of the new render is in the texture.
                        if (keptOld < 3) {
                            Assert.AreEqual(0, Differing(before, Pixels(mandelbrot)), what + ": the texture changed before the first pass was complete");
                            keptOld++;
                        }
                    } else {
                        int block = ImageBlock(mandelbrot);
                        Assert.GreaterOrEqual(block, 1, what);
                        Assert.LessOrEqual(block, lastBlock, what + ": the image got coarser");
                        if (block != lastBlock || coarseStates < 12) {
                            Color32[] state = Pixels(mandelbrot);
                            int bad = NotProgressive(state, final, p.Width, p.Height, steps, block);
                            worst = Math.Max(worst, bad);
                            if (block > 1) {
                                sawCoarse = true;
                                Assert.Greater(Differing(final, state), 0, what + ": a coarse state equals the final image");
                                if (firstBlock == 0) {
                                    File.WriteAllBytes(Path.Combine(OutDir(), "coarse_first_" + what.Replace(' ', '_') + "_block" + block + ".png"), Texture(mandelbrot).EncodeToPNG());
                                }
                            }
                            coarseStates++;
                        }
                        if (firstBlock == 0) firstBlock = block;
                        lastBlock = block;
                    }
                    yield return null;
                }
                // The worker threads write the buffer while the main thread copies it, so the parallel backend may
                // catch a pixel between two states. The single-thread backend may not.
                Debug.Log("[YAFE-TEST] coarse states " + what + ": checked=" + coarseStates + " firstBlock=" + firstBlock + " worstNotProgressive=" + worst);
                Assert.LessOrEqual(worst, parallel ? 16 : 0, what + ": pixels that are not a state of the progressive render");
                Assert.IsTrue(sawCoarse, what + ": no coarse image was shown before the final image");
                Assert.Greater(firstBlock, 1, what + ": the first image was not a coarse image");
                Assert.AreEqual(0, Differing(final, Pixels(mandelbrot)), what + ": final image");
                Assert.AreEqual(1, ImageBlock(mandelbrot), what);
                // The test can miss the very first state (it reads the texture once per frame), not the other way round.
                int loggedFirstBlock = Prop<int>(mandelbrot, "LastFirstImageBlock");
                Assert.Greater(loggedFirstBlock, 1, what + ": LastFirstImageBlock");
                Assert.LessOrEqual(firstBlock, loggedFirstBlock, what);
                double firstMs = Prop<double>(mandelbrot, "LastFirstImageMs"), totalMs = Prop<double>(mandelbrot, "LastRenderMs");
                Assert.Greater(firstMs, 0.0, what);
                Assert.Less(firstMs, totalMs * 0.5, what + ": the first image came late (first " + firstMs + " ms, total " + totalMs + " ms)");
                Assert.IsTrue(allLogs.Exists(l => l.StartsWith("[YAFE] Mandelbrot first image 750x750 block=" + loggedFirstBlock + " ms=", StringComparison.Ordinal)),
                              what + ": first image log line");
                // The line that the release checks parse keeps its start; the new fields come after ms=.
                Assert.IsTrue(allLogs.Exists(l => l.StartsWith("[YAFE] Mandelbrot render 750x750 iters=1500 backend=", StringComparison.Ordinal)
                                                  && l.Contains(" ms=") && l.Contains(" firstImageMs=") && l.EndsWith(" passes=8/4/2/1", StringComparison.Ordinal)),
                              what + ": render log line");
            }
        }

        // A render that ends soon shows only its final image (no flash of blocks). The limit is set very high
        // here, so every render counts as "ends soon".
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Progressive_NoCoarseImage_WhenTheRenderEndsSoon() {
            yield return Guarded(NoCoarseBody);
        }

        private IEnumerator NoCoarseBody() {
            SetField(Fp(mandelbrot), "maxIters", 1500);
            foreach (bool parallel in new[] { true, false }) {
                string what = parallel ? "parallel" : "single thread";
                Configure(mandelbrot, parallel, true, 1e9f);
                SetView(mandelbrot, -0.5, 0.0, 2.0);
                Draw(mandelbrot);
                yield return WaitFinished(mandelbrot, 300f);
                Color32[] before = Pixels(mandelbrot);
                SetView(mandelbrot, -0.3, 0.0, 0.7);
                KernelParams p = Params(mandelbrot);
                Draw(mandelbrot);
                int serial = RenderSerial(mandelbrot);
                int frames = 0;
                while (!Finished(mandelbrot)) {
                    Assert.AreNotEqual(serial, ImageSerial(mandelbrot), what + ": a coarse image was shown");
                    if (frames % 8 == 0) Assert.AreEqual(0, Differing(before, Pixels(mandelbrot)), what + ": the texture changed during the render");
                    frames++;
                    yield return null;
                }
                Assert.Greater(frames, 2, what + ": the render was too fast for this test");
                Assert.AreEqual(serial, ImageSerial(mandelbrot), what);
                Assert.AreEqual(1, Prop<int>(mandelbrot, "LastFirstImageBlock"), what);
                Assert.AreEqual(4, Prop<int>(mandelbrot, "LastRenderPasses"), what);
                Assert.AreEqual(0, Differing(FractalKernel.Render(in p), Pixels(mandelbrot)), what + ": final image");
            }
        }

        // Acceptance: cancelling a render in the middle of a pass still works. The render that follows gives the
        // exact image of its own view, and the texture always tells which view it shows.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Progressive_RestartInTheMiddleOfAPass_GivesTheExactImage() {
            yield return Guarded(RestartBody);
        }

        private IEnumerator RestartBody() {
            SetField(Fp(mandelbrot), "maxIters", 1500);
            double[][] views = {
                new[] { -0.3, 0.0, 0.7 }, new[] { -0.2, 0.05, 0.6 }, new[] { -1.0, 0.0, 0.3 }, new[] { -0.15, 0.0, 0.5 },
            };
            MethodInfo imageWindow = mandelbrot.GetType().GetMethod("TryGetImageWindow");
            Assert.IsNotNull(imageWindow, "TryGetImageWindow");
            foreach (bool parallel in new[] { true, false }) {
                string what = parallel ? "parallel" : "single thread";
                Configure(mandelbrot, parallel, true, 0f);
                int cutInLaterPass = 0;
                for (int round = 0; round < views.Length; round++) {
                    double[] v = views[round];
                    SetView(mandelbrot, v[0], v[1], v[2]);
                    Draw(mandelbrot);
                    int serial = RenderSerial(mandelbrot);
                    // Wait until this render has shown a coarse image and works on a later pass.
                    float start = Time.realtimeSinceStartup;
                    float progress = 0f;
                    while (!Finished(mandelbrot)) {
                        progress = (float) mandelbrot.GetType().GetMethod("GetProgress").Invoke(mandelbrot, null);
                        if (ImageSerial(mandelbrot) == serial && progress > 0.05f) break;
                        Assert.Less(Time.realtimeSinceStartup - start, 300f, what + ": no coarse image");
                        yield return null;
                    }
                    if (!Finished(mandelbrot)) {
                        cutInLaterPass++;
                        Assert.Greater(ImageBlock(mandelbrot), 1, what + " round " + round + ": the render is in a later pass");
                        Assert.Less(progress, 1f, what);
                        // The texture shows the view of the render that is cut off next.
                        object[] args = { 0.0, 0.0, 0.0, 0.0 };
                        Assert.IsTrue((bool) imageWindow.Invoke(mandelbrot, args), what);
                        Assert.AreEqual(v[0], (double) args[0], 1e-15, what + ": image centre x");
                        Assert.AreEqual(v[1], (double) args[1], 1e-15, what + ": image centre y");
                        Assert.AreEqual(v[2], (double) args[2], 1e-15, what + ": image half width");
                    }
                }
                Assert.Greater(cutInLaterPass, 1, what + ": the renders were too fast to be cut off in a pass");

                // The last restart runs to its end.
                SetView(mandelbrot, -0.6, 0.02, 0.9);
                KernelParams p = Params(mandelbrot);
                Draw(mandelbrot);
                yield return WaitFinished(mandelbrot, 300f);
                Assert.AreEqual(0, Differing(FractalKernel.Render(in p), Pixels(mandelbrot)), what + ": image after the restarts");
                Assert.AreEqual(1, ImageBlock(mandelbrot), what);
                Assert.AreEqual(1.0f, (float) mandelbrot.GetType().GetMethod("GetProgress").Invoke(mandelbrot, null), 1e-6f, what + ": progress");
            }
        }

        // Julia: the orbit overlay restores a clean copy of the finished image. A coarse image of a newer render
        // must not be replaced by that copy.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Progressive_JuliaOverlay_DoesNotBringBackTheImageBeforeTheRender() {
            yield return Guarded(JuliaOverlayBody);
        }

        private IEnumerator JuliaOverlayBody() {
            SetField(Fp(julia), "maxIters", 3000);
            Configure(julia, false, true, 0f);
            // The Douady rabbit: a connected Julia set with a large interior, so the render takes many frames.
            julia.GetType().GetMethod("StartDraw", new[] { typeof(double), typeof(double) }).Invoke(julia, new object[] { -0.12, 0.75 });
            yield return WaitFinished(julia, 300f);
            MethodInfo restore = julia.GetType().GetMethod("RestoreImage");
            MethodInfo overlay = julia.GetType().GetMethod("CalculateImageAndDrawImage");

            // Finished image: the overlay draws on it and RestoreImage removes the overlay.
            Color32[] clean = Pixels(julia);
            overlay.Invoke(julia, new object[] { 0.3, 0.2, 300, 300 });
            Assert.Greater(Differing(clean, Pixels(julia)), 0, "the overlay drew nothing");
            restore.Invoke(julia, null);
            Assert.AreEqual(0, Differing(clean, Pixels(julia)), "RestoreImage did not remove the overlay");

            // A new view: when its coarse image is in the texture, RestoreImage must leave it there.
            SetView(julia, 0.1, 0.0, 0.8);
            Draw(julia);
            int serial = RenderSerial(julia);
            float start = Time.realtimeSinceStartup;
            while (ImageSerial(julia) != serial) {
                Assert.IsFalse(Finished(julia), "the render ended before a coarse image was seen");
                Assert.Less(Time.realtimeSinceStartup - start, 300f, "no coarse image");
                yield return null;
            }
            Assert.IsFalse(Finished(julia), "the render ended before a coarse image was seen");
            Color32[] coarse = Pixels(julia);
            Assert.Greater(Differing(clean, coarse), 0, "the coarse image equals the image before it");
            restore.Invoke(julia, null);
            Assert.AreEqual(0, Differing(coarse, Pixels(julia)), "RestoreImage replaced the coarse image");
            yield return WaitFinished(julia, 300f);
            KernelParams p = Params(julia);
            Assert.AreEqual(0, Differing(FractalKernel.Render(in p), Pixels(julia)), "final Julia image");
            // And the clean copy is of the new image again.
            overlay.Invoke(julia, new object[] { 0.3, 0.2, 300, 300 });
            restore.Invoke(julia, null);
            Assert.AreEqual(0, Differing(FractalKernel.Render(in p), Pixels(julia)), "overlay removed from the new image");
        }

        // Measurement for the report: time from the start of a render to its first image, one-pass render against
        // progressive render, on both desktop backends. It checks only that the first image of a slow render comes
        // well before its end. With the environment variable YAFE_MEASURE=1 it measures the full list of views,
        // five times each (some minutes; much longer when other programs use the processor, so the limit of
        // the test is one hour and not the 3 minutes of the test framework).
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Progressive_TimeToFirstImage_Measured() {
            yield return Guarded(MeasureBody);
        }

        private sealed class MeasureCase {
            public string name; public double cx, cy, half; public int iters; public string algorithm;
        }

        private IEnumerator MeasureBody() {
            MeasureCase[] cases = {
                new MeasureCase { name = "default-view-100", cx = -0.5, cy = 0.0, half = 2.0, iters = 100, algorithm = "Escape Algorithm" },
                new MeasureCase { name = "default-view-1000", cx = -0.5, cy = 0.0, half = 2.0, iters = 1000, algorithm = "Escape Algorithm" },
                new MeasureCase { name = "cardioid-3000", cx = -0.3, cy = 0.0, half = 0.7, iters = 3000, algorithm = "Escape Algorithm" },
                new MeasureCase { name = "seahorse-2000", cx = -0.75, cy = 0.1, half = 0.05, iters = 2000, algorithm = "Escape Algorithm" },
                new MeasureCase { name = "henriksen-1000", cx = -0.5, cy = 0.0, half = 2.0, iters = 1000, algorithm = "Henriksen Algorithm" },
            };
            bool all = Environment.GetEnvironmentVariable("YAFE_MEASURE") == "1";
            // Other programs on the machine change the times a lot. Every render is repeated and the median
            // counts. The four modes take turns in every repeat, so a busy minute changes all of them.
            int repeats = all ? 5 : 1;
            const int Modes = 4;   // threads one-pass, threads progressive, single-thread one-pass, single-thread progressive
            StringBuilder report = new StringBuilder();
            report.AppendLine("case\tbackend\tmode\ttotal_ms_median\tfirst_image_ms_median\ttotal_ms_min\tfirst_image_ms_min\tfirst_block\tpasses\trepeats");
            object fp = Fp(mandelbrot);
            for (int index = 0; index < cases.Length; index++) {
                MeasureCase c = cases[index];
                if (!all && index != 1) continue;
                SetField(fp, "algorithm", c.algorithm);
                List<double>[] totals = new List<double>[Modes], firsts = new List<double>[Modes];
                int[] block = new int[Modes], passes = new int[Modes];
                for (int mode = 0; mode < Modes; mode++) {
                    totals[mode] = new List<double>();
                    firsts[mode] = new List<double>();
                }
                for (int repeat = 0; repeat < repeats; repeat++) {
                    for (int mode = 0; mode < Modes; mode++) {
                        // An image of another view first, as before a pan or a zoom. It is not measured, so it
                        // has few iterations.
                        SetField(fp, "maxIters", 100);
                        Configure(mandelbrot, true, false, 0f);
                        SetView(mandelbrot, 0.3, 0.5, 0.2);
                        Draw(mandelbrot);
                        yield return WaitFinished(mandelbrot, 300f);

                        SetField(fp, "maxIters", c.iters);
                        Configure(mandelbrot, mode < 2, mode % 2 == 1, 0f);
                        SetView(mandelbrot, c.cx, c.cy, c.half);
                        Draw(mandelbrot);
                        yield return WaitFinished(mandelbrot, 600f);
                        totals[mode].Add(Prop<double>(mandelbrot, "LastRenderMs"));
                        firsts[mode].Add(Prop<double>(mandelbrot, "LastFirstImageMs"));
                        block[mode] = Math.Max(block[mode], Prop<int>(mandelbrot, "LastFirstImageBlock"));
                        passes[mode] = Prop<int>(mandelbrot, "LastRenderPasses");
                    }
                }
                for (int mode = 0; mode < Modes; mode++) {
                    bool parallel = mode < 2, progressive = mode % 2 == 1;
                    totals[mode].Sort();
                    firsts[mode].Sort();
                    double total = totals[mode][totals[mode].Count / 2], first = firsts[mode][firsts[mode].Count / 2];
                    string line = string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3:F1}\t{4:F1}\t{5:F1}\t{6:F1}\t{7}\t{8}\t{9}",
                                                c.name, parallel ? "threads" : "single-thread", progressive ? "progressive" : "one-pass",
                                                total, first, totals[mode][0], firsts[mode][0], block[mode], passes[mode], repeats);
                    report.AppendLine(line);
                    Debug.Log("[YAFE-MEASURE] " + line.Replace('\t', ' '));
                    if (!progressive) {
                        Assert.AreEqual(1, block[mode], c.name + ": a one-pass render has no coarse image");
                    } else if (total > 400.0) {
                        Assert.Greater(block[mode], 1, c.name + ": a slow progressive render shows a coarse image first");
                        Assert.Less(first, total * 0.5, c.name + ": first image after " + first + " ms of " + total + " ms");
                    }
                }
            }
            SetField(fp, "algorithm", "Escape Algorithm");
            string path = Path.Combine(OutDir(), "time-to-first-image.tsv");
            File.WriteAllText(path, report.ToString());
            Debug.Log("[YAFE-MEASURE] report " + path);
        }
    }
}
