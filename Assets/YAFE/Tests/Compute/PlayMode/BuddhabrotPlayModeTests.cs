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
using YAFE.UI;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Orbit images (Buddhabrot, Anti-Buddhabrot, Nebulabrot) on the real 2D CPU tab of FractalsUIScene: the
    /// accumulation converges and shows an image about every 0.5 s, exposure and gamma change the image without a
    /// restart, pan and zoom restart it, cancelling stops every sampler, the Julia view keeps its escape-time image,
    /// and a shared-view link restores the orbit mode (key "alg"). The last test measures the time to convergence.
    /// The scene scripts live in Assembly-CSharp, so the test reads them through reflection.
    /// </summary>
    public class BuddhabrotPlayModeTests {

        private const string SceneName = "FractalsUIScene";
        private const string CpuPageName = "Page 1 - 2D Fractals CPU";
        private const int LongTestMs = 900000;
        // The sampler threads run below normal priority, so on a busy machine they get little CPU time; a thread ends,
        // and a snapshot or tone task on the pool finishes, only when it runs again. A test waits up to this long for
        // such an event (on a quiet machine it comes at once); the times go to the log, not into an assertion.
        private const float BusyWaitSeconds = 120f;
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<string> errors = new List<string>();
        private readonly List<string> allLogs = new List<string>();

        private Component mandelbrot;
        private Component julia;

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
        }

        [TearDown]
        public void TearDown() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
        }

        private void OnLog(string condition, string stackTrace, LogType type) {
            allLogs.Add(condition);
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            string all = condition + "\n" + stackTrace;
            if (all.Contains("FractalCPU") || all.Contains("MandelbrotCPU") || all.Contains("JuliaCPU") || all.Contains("YAFE.Compute")
                || all.Contains("Buddhabrot")) {
                errors.Add(condition + "\n" + stackTrace);
            }
        }

        private static string OutDir() {
            string dir = Environment.GetEnvironmentVariable("YAFE_VERIFY_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.temporaryCachePath, "yafe-verify");
            dir = Path.Combine(dir, "buddhabrot");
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
            return (T)p.GetValue(o);
        }

        private static object Call(object target, string name, params object[] args) {
            foreach (MethodInfo m in target.GetType().GetMethods(All)) {
                if (m.Name != name) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != args.Length) continue;
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++) {
                    ok = args[i] == null ? !ps[i].ParameterType.IsValueType : ps[i].ParameterType.IsInstanceOfType(args[i]);
                }
                if (ok) return m.Invoke(target, args);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        private static Component Find(string typeName) {
            Type type = Type.GetType(typeName + ", Assembly-CSharp");
            Assert.IsNotNull(type, typeName + " type not found");
            UnityEngine.Object[] found = UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.IsNotEmpty(found, typeName + " not found in the scene");
            return (Component)found[0];
        }

        private static object Rp(Component fractal) { return Field(fractal, "rp"); }
        private static object Fp(Component fractal) { return Field(fractal, "fp"); }
        private static bool Finished(Component fractal) { return (bool)Field(Rp(fractal), "finished"); }
        private static Texture2D Texture(Component fractal) { return (Texture2D)Field(Rp(fractal), "tex2D"); }
        private static Color32[] Pixels(Component fractal) { return Texture(fractal).GetPixels32(); }
        private static int RenderSerial(Component fractal) { return Prop<int>(fractal, "RenderSerial"); }
        private static int ImageSerial(Component fractal) { return Prop<int>(fractal, "ImageSerial"); }
        private static int ImageContent(Component fractal) { return Prop<int>(fractal, "ImageContent"); }
        private static bool Running(Component fractal) { return Prop<bool>(fractal, "BuddhabrotRunning"); }
        private static int Images(Component fractal) { return Prop<int>(fractal, "BuddhabrotImageCount"); }
        private static int Uploads(Component fractal) { return Prop<int>(fractal, "BuddhabrotUploads"); }
        private static BuddhabrotImage Current(Component fractal) { return Prop<BuddhabrotImage>(fractal, "CurrentBuddhabrot"); }
        private static string Stop(Component fractal) { return Prop<string>(fractal, "LastBuddhabrotStop"); }
        private static BuddhabrotMode OrbitMode(Component fractal) { return Prop<BuddhabrotMode>(fractal, "RenderOrbitMode"); }

        private static KernelParams Params(Component fractal) {
            return (KernelParams)fractal.GetType().GetMethod("BuildParams").Invoke(fractal, null);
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

        /// <summary>The algorithm as the dropdown sets it: on both views (FractalParametersListener).</summary>
        private void SetAlgorithm(string name) {
            SetField(Fp(mandelbrot), "algorithm", name);
            SetField(Fp(julia), "algorithm", name);
        }

        private void SetTone(float exposure, float gamma) {
            Call(mandelbrot, "SetBuddhabrotTone", exposure, gamma);
        }

        private static IEnumerator WaitFinished(Component fractal, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (!Finished(fractal)) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail(fractal.name + " did not finish within " + timeout + " s");
                yield return null;
            }
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float timeout, string what) {
            float start = Time.realtimeSinceStartup;
            while (!condition()) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail(what + " (waited " + timeout + " s)");
                yield return null;
            }
        }

        private static int Differing(Color32[] a, Color32[] b) {
            Assert.AreEqual(a.Length, b.Length, "image size");
            int diff = 0;
            for (int k = 0; k < a.Length; k++) if (!a[k].Equals(b[k])) diff++;
            return diff;
        }

        private static double MeanGrey(Color32[] a) {
            double s = 0.0;
            foreach (Color32 c in a) s += c.r + c.g + c.b;
            return s / (3.0 * a.Length);
        }

        /// <summary>
        /// The look of an orbit image of a view centred on the real axis: the mean brightness of the halo band
        /// 1.7 &lt;= |z| &lt; 2 away from the real axis (|y| &gt; 0.2, no figure there), the 99th percentile of the brightness
        /// inside |z| &lt; 2 (the figure), and the brightest pixel outside |z| &gt; 2.02 (no orbit point lies there).
        /// Brightness of a pixel: its brightest channel. pixels: row 0 at the bottom, the pixel mapping of k.
        /// </summary>
        private static void Look(in KernelParams k, Color32[] pixels, out double ring, out int figure, out int outside) {
            var inside = new List<int>();
            double sum = 0.0;
            int n = 0;
            outside = 0;
            double dx = k.ViewWidth / k.Width, dy = k.ViewHeight / k.Height;
            for (int y = 0; y < k.Height; y++) {
                double cy = k.PixelY(y) + 0.5 * dy;
                for (int x = 0; x < k.Width; x++) {
                    double cx = k.PixelX(x) + 0.5 * dx;
                    double r = Math.Sqrt(cx * cx + cy * cy);
                    Color32 c = pixels[y * k.Width + x];
                    int v = Math.Max(c.r, Math.Max(c.g, c.b));
                    if (r < 2.0) inside.Add(v);
                    if (r > 2.02) outside = Math.Max(outside, v);
                    if (r >= 1.7 && r < 2.0 && Math.Abs(cy) > 0.2) {
                        sum += v;
                        n++;
                    }
                }
            }
            inside.Sort();
            ring = n > 0 ? sum / n : 0.0;
            figure = inside.Count > 0 ? inside[(int)(0.99 * (inside.Count - 1))] : 0;
        }

        /// <summary>
        /// Review of 48accbf: the default look is a dark background with a bright figure. The halo of the escaping
        /// orbits fills the escape radius; at the default tone it stays dark (measured with the JS port: Buddhabrot
        /// 12 of 255, Nebulabrot 31) and the figure bright (99th percentile 230 and 249).
        /// </summary>
        private static void AssertDefaultLook(string what, in KernelParams k, Color32[] pixels, double maxRing) {
            Look(in k, pixels, out double ring, out int figure, out int outside);
            Debug.Log("[YAFE-TEST] look of " + what + ": halo band " + ring.ToString("F1") + "/255, figure (99th percentile) " + figure +
                      "/255, brightest pixel outside |z| = 2: " + outside);
            Assert.LessOrEqual(ring, maxRing, what + ": the halo inside the escape radius is too bright");
            Assert.GreaterOrEqual(figure, 150, what + ": the figure is too dark");
            Assert.AreEqual(0, outside, what + ": counts outside the escape radius");
        }

        private static void Save(Component fractal, string name) {
            File.WriteAllBytes(Path.Combine(OutDir(), name + ".png"), Texture(fractal).EncodeToPNG());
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
            for (int k = 0; k < 3; k++) yield return null;
            yield return WaitFinished(mandelbrot, 60f);
            yield return WaitFinished(julia, 60f);
            yield return null;
        }

        private IEnumerator Guarded(Func<IEnumerator> body, bool openTab = true) {
            errors.Clear();
            allLogs.Clear();
            Application.logMessageReceived += OnLog;
            LogAssert.ignoreFailingMessages = true;
            int threadsBefore = BuddhabrotJob.LiveThreads;
            if (!openTab) {
                mandelbrot = null;
                julia = null;
            }
            try {
                if (openTab) yield return OpenCpuTab();
                yield return body();
                Assert.IsEmpty(errors, "Errors from CPU renderer scripts:\n" + string.Join("\n---\n", errors));
            } finally {
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = false;
                if (mandelbrot != null) {
                    // Leave no sampler running for the next test.
                    SetField(Fp(mandelbrot), "algorithm", "Escape Algorithm");
                    Call(mandelbrot, "StopBuddhabrot");
                }
            }
            yield return WaitUntil(() => BuddhabrotJob.LiveThreads <= threadsBefore, BusyWaitSeconds, "sampler threads still run after the test");
        }

        /// <summary>
        /// Starts an orbit render of the default view and follows it to its end: the times of the images, the texture
        /// after each of them (the first eight are kept), the frames and the largest frame time.
        /// </summary>
        private sealed class Run {
            public string what;
            public double totalMs, firstImageMs, maxFrameMs, fps;
            public long samples;
            public double noise;
            public int images, frames;
            public string stop, backend;
            public readonly List<double> imageTimes = new List<double>();
            public readonly List<Color32[]> states = new List<Color32[]>();
        }

        private IEnumerator Follow(Run run, float timeout) {
            int serial = RenderSerial(mandelbrot);
            int uploads = Uploads(mandelbrot), images = 0;
            float start = Time.realtimeSinceStartup;
            float last = start;
            double worst = 0.0;
            int frames = 0;
            while (!Finished(mandelbrot)) {
                float now = Time.realtimeSinceStartup;
                Assert.Less(now - start, timeout, run.what + ": the accumulation did not end");
                worst = Math.Max(worst, (now - last) * 1000.0);
                last = now;
                frames++;
                if (Images(mandelbrot) != images && ImageSerial(mandelbrot) == serial) {
                    images = Images(mandelbrot);
                    run.imageTimes.Add((now - start) * 1000.0);
                    if (run.states.Count < 8) run.states.Add(Pixels(mandelbrot));
                }
                yield return null;
            }
            float seconds = Time.realtimeSinceStartup - start;
            run.frames = frames;
            run.fps = frames / Math.Max(1e-3, seconds);
            run.totalMs = Prop<double>(mandelbrot, "LastRenderMs");
            run.firstImageMs = Prop<double>(mandelbrot, "LastFirstImageMs");
            run.maxFrameMs = Prop<double>(mandelbrot, "LastBuddhabrotMaxFrameMs");
            run.samples = Prop<long>(mandelbrot, "LastBuddhabrotSamples");
            run.noise = Prop<double>(mandelbrot, "LastBuddhabrotNoise");
            run.images = Images(mandelbrot);
            run.stop = Stop(mandelbrot);
            run.backend = Prop<string>(mandelbrot, "LastRenderBackend");
            Assert.Greater(Uploads(mandelbrot), uploads, run.what + ": no image was uploaded");
            Debug.Log("[YAFE-TEST] " + run.what + ": ms=" + run.totalMs.ToString("F0") + " firstImageMs=" + run.firstImageMs.ToString("F0") +
                      " samples=" + run.samples + " noise=" + run.noise.ToString("F4") + " stop=" + run.stop + " images=" + run.images +
                      " backend=" + run.backend + " fps=" + run.fps.ToString("F0") + " worstFrameMs=" + worst.ToString("F0") +
                      " routineMaxFrameMs=" + run.maxFrameMs.ToString("F1"));
        }

        // ---- tests ----

        // Acceptance: a converging image at the default view, refined about every 0.5 s, without a frame-rate collapse.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_DefaultView_ConvergesAndRefinesProgressively() {
            yield return Guarded(ConvergesBody);
        }

        private IEnumerator ConvergesBody() {
            SetField(Rp(mandelbrot), "parallel", true);
            SetView(mandelbrot, -0.5, 0.0, 2.0);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            SetAlgorithm("Buddhabrot");
            Color32[] escape = Pixels(mandelbrot);
            Draw(mandelbrot);
            Assert.AreEqual(BuddhabrotMode.Buddhabrot, OrbitMode(mandelbrot));
            Assert.IsTrue(Running(mandelbrot));
            Assert.IsFalse(Finished(mandelbrot));
            var run = new Run { what = "Buddhabrot default view (threads)" };
            yield return Follow(run, 300f);

            Assert.AreEqual("converged", run.stop, "the accumulation did not converge");
            StringAssert.Contains("threads", run.backend);
            Assert.LessOrEqual(run.noise, (double)(float)Field(mandelbrot, "buddhabrotTargetNoise"));
            // Progressive: a first image soon, then about one image every 0.5 s, each one a refinement (a fast machine
            // can converge after two images here; the Nebulabrot test checks the cadence over many images). The first
            // image is compared with the whole run, as in CpuProgressivePlayModeTests: a busy machine slows both.
            Assert.Less(run.firstImageMs, run.totalMs * 0.5, "first image after " + run.firstImageMs.ToString("F0") + " ms of " +
                                                              run.totalMs.ToString("F0") + " ms");
            Assert.GreaterOrEqual(run.images, 2, "images of the accumulation");
            AssertCadence(run);
            Color32[] final = Pixels(mandelbrot);
            Assert.Greater(Differing(escape, final), final.Length / 4, "the texture still shows the escape-time image");
            Assert.Greater(Differing(run.states[0], final), 0, "the first image equals the final image");
            for (int i = 0; i < run.states.Count; i++) {
                File.WriteAllBytes(Path.Combine(OutDir(), "default-view-state-" + i + ".png"), EncodeLike(final, run.states[i]));
            }
            Save(mandelbrot, "default-view-final");
            // Symmetric about the real axis (the default view is centred on it).
            int w = Texture(mandelbrot).width, h = Texture(mandelbrot).height, asym = 0;
            for (int y = 0; y < h / 2; y++) for (int x = 0; x < w; x++) if (!final[y * w + x].Equals(final[(h - 1 - y) * w + x])) asym++;
            Assert.Less(asym, final.Length / 100, "the image is not symmetric");
            // The default tone: a dark halo and a bright figure.
            Assert.AreEqual(BuddhabrotTone.Default, Prop<BuddhabrotTone>(mandelbrot, "OrbitTone"));
            AssertDefaultLook("the Buddhabrot of the default view", Params(mandelbrot), final, 40.0);
            // Finished: the render state of a finished image.
            Assert.AreEqual(1f, (float)mandelbrot.GetType().GetMethod("GetProgress").Invoke(mandelbrot, null), 1e-6f);
            Assert.AreEqual(1, Prop<int>(mandelbrot, "ImageBlock"));
            Assert.AreEqual(RenderSerial(mandelbrot), ImageSerial(mandelbrot));
            Assert.IsFalse(Running(mandelbrot));
            // The UI frame rate does not collapse: the routine uses little main-thread time per frame.
            Assert.Less(run.maxFrameMs, 100.0, "largest main-thread time of the accumulation in one frame");
            Assert.IsTrue(allLogs.Exists(l => l.StartsWith("[YAFE] Mandelbrot Buddhabrot 750x750 iters=100 backend=CPU ", StringComparison.Ordinal)
                                              && l.Contains(" stop=converged")), "log line of the accumulation");
        }

        /// <summary>
        /// About one image every 0.5 s (buddhabrotSnapshotSeconds): the median gap between images. A gap is the 0.5 s
        /// wait after an image plus the work of the next snapshot on a pool thread. That work is short on a quiet
        /// machine (gaps of 0.5–0.6 s in the measurement) and slower on a busy one (1.4 s at a load average of about
        /// 600), so the upper limit only catches a schedule that has stopped refining the image.
        /// </summary>
        private static void AssertCadence(Run run) {
            if (run.imageTimes.Count < 3) return;
            var gaps = new List<double>();
            for (int i = 1; i < run.imageTimes.Count; i++) gaps.Add(run.imageTimes[i] - run.imageTimes[i - 1]);
            gaps.Sort();
            double median = gaps[gaps.Count / 2];
            Debug.Log("[YAFE-TEST] " + run.what + ": median time between images " + median.ToString("F0") + " ms over " + gaps.Count + " gaps");
            Assert.Greater(median, 450.0, run.what + ": images come too often");
            Assert.Less(median, 5000.0, run.what + ": images come too rarely");
        }

        private static byte[] EncodeLike(Color32[] reference, Color32[] state) {
            int side = (int)Math.Round(Math.Sqrt(reference.Length));
            var t = new Texture2D(side, reference.Length / side, TextureFormat.RGBA32, false);
            t.SetPixels32(state);
            t.Apply(false);
            byte[] png = t.EncodeToPNG();
            UnityEngine.Object.Destroy(t);
            return png;
        }

        // Acceptance: exposure and gamma change the picture without restarting the accumulation, while it runs and
        // after it has ended.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_ExposureAndGamma_ChangeThePicture_WithoutARestart() {
            yield return Guarded(ToneBody);
        }

        private IEnumerator ToneBody() {
            SetField(Rp(mandelbrot), "parallel", true);
            SetView(mandelbrot, -0.5, 0.0, 2.0);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            // A noise target that the test never reaches: the accumulation runs until the stop row ends it, however
            // fast the machine is (at 0.015 a free machine converges in 0.7 s, before the test changes the tone).
            SetField(mandelbrot, "buddhabrotTargetNoise", 0.0005f);
            SetField(Fp(mandelbrot), "maxIters", 500);
            SetTone(0f, 2f);
            SetAlgorithm("Buddhabrot");
            Draw(mandelbrot);
            int serial = RenderSerial(mandelbrot);
            yield return WaitUntil(() => Images(mandelbrot) >= 2 || Finished(mandelbrot), 60f, "no image");
            Assert.IsTrue(Running(mandelbrot), "the accumulation ended before the test could change the tone");

            // While it runs.
            long samplesBefore = Current(mandelbrot).Samples;
            int uploads = Uploads(mandelbrot);
            Color32[] before = Pixels(mandelbrot);
            SetTone(1.5f, 2f);
            yield return WaitUntil(() => Uploads(mandelbrot) > uploads, BusyWaitSeconds, "the new exposure was not shown");
            Color32[] brighter = Pixels(mandelbrot);
            Assert.AreEqual(serial, RenderSerial(mandelbrot), "the exposure restarted the render");
            Assert.IsTrue(Running(mandelbrot) || Stop(mandelbrot) == "converged", "the exposure stopped the accumulation");
            Assert.GreaterOrEqual(Current(mandelbrot).Samples, samplesBefore, "the counts were cleared");
            Assert.Greater(MeanGrey(brighter), MeanGrey(before), "more exposure did not brighten the image");
            yield return WaitUntil(() => Images(mandelbrot) >= 4 || Finished(mandelbrot), 60f, "no new image after the tone change");
            Assert.AreEqual(1.5f, Current(mandelbrot).Tone.Exposure, "the next images keep the tone");

            // After the end (the stop row ends it): only the tone changes; the counts, the render and the finished
            // state stay.
            Call(mandelbrot, "StopBuddhabrot");
            yield return WaitFinished(mandelbrot, 60f);
            Assert.AreEqual("stopped", Stop(mandelbrot));
            Assert.AreEqual(serial, RenderSerial(mandelbrot));
            long samples = Prop<long>(mandelbrot, "LastBuddhabrotSamples");
            Color32[] done = Pixels(mandelbrot);
            uploads = Uploads(mandelbrot);
            SetTone(1.5f, 3.5f);
            yield return WaitUntil(() => Uploads(mandelbrot) > uploads, BusyWaitSeconds, "the new gamma was not shown");
            Assert.Greater(MeanGrey(Pixels(mandelbrot)), MeanGrey(done), "a higher gamma did not brighten the faint orbits");
            Assert.AreEqual(serial, RenderSerial(mandelbrot), "the gamma restarted the render");
            Assert.IsTrue(Finished(mandelbrot));
            Assert.AreEqual(samples, Current(mandelbrot).Samples, "the gamma changed the counts");
            Save(mandelbrot, "tone-exposure1.5-gamma3.5");
            uploads = Uploads(mandelbrot);
            SetTone(-1f, 2f);
            yield return WaitUntil(() => Uploads(mandelbrot) > uploads, BusyWaitSeconds, "the lower exposure was not shown");
            Assert.Less(MeanGrey(Pixels(mandelbrot)), MeanGrey(done), "less exposure did not darken the image");
            SetTone(0f, 2f);
            yield return null;
        }

        // Acceptance: pan and zoom restart the accumulation (a new render with new counts of the new view).
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_PanAndZoom_RestartTheAccumulation() {
            yield return Guarded(PanZoomBody);
        }

        private IEnumerator PanZoomBody() {
            SetField(Rp(mandelbrot), "parallel", true);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            SetView(mandelbrot, -0.5, 0.0, 2.0);
            SetAlgorithm("Buddhabrot");
            Draw(mandelbrot);
            yield return WaitUntil(() => Images(mandelbrot) >= 2, 60f, "no image");
            Component controller = Find("InterfaceController");
            MethodInfo window = mandelbrot.GetType().GetMethod("TryGetImageWindow");
            double[][] views = { new[] { -0.2, 0.3, 2.0 }, new[] { -0.2, 0.3, 0.6 }, new[] { -0.9, 0.25, 0.3 } };
            foreach (double[] v in views) {
                int serial = RenderSerial(mandelbrot);
                int content = ImageContent(mandelbrot);
                BuddhabrotImage old = Current(mandelbrot);
                long oldSamples = old.Samples;
                Call(controller, "SetViewWindow", mandelbrot, v[0], v[1], v[2], v[2]);
                Assert.AreEqual(serial + 1, RenderSerial(mandelbrot), "the view change did not start a render");
                Assert.IsTrue(Running(mandelbrot));
                Assert.AreEqual(0, Current(mandelbrot).Samples, "the new accumulation does not start from zero");
                yield return WaitUntil(() => ImageSerial(mandelbrot) == serial + 1, BusyWaitSeconds, "no image of the new view");
                Assert.AreNotEqual(content, ImageContent(mandelbrot), "the gesture preview must give way to the new image");
                object[] args = { 0.0, 0.0, 0.0, 0.0 };
                Assert.IsTrue((bool)window.Invoke(mandelbrot, args));
                Assert.AreEqual(v[0], (double)args[0], 1e-12, "image centre x");
                Assert.AreEqual(v[1], (double)args[1], 1e-12, "image centre y");
                Assert.AreEqual(v[2], (double)args[2], 1e-12, "image half width");
                BuddhabrotParams p = Current(mandelbrot).Params;
                Assert.AreEqual(v[0] - v[2], p.X0, 1e-12, "accumulation of the new view");
                Assert.GreaterOrEqual(oldSamples, 0L);
            }
            Save(mandelbrot, "zoomed-first-image");
            yield return WaitFinished(mandelbrot, 300f);
            Save(mandelbrot, "zoomed-final");
            Debug.Log("[YAFE-TEST] zoomed view: stop=" + Stop(mandelbrot) + " ms=" + Prop<double>(mandelbrot, "LastRenderMs").ToString("F0") +
                      " samples=" + Prop<long>(mandelbrot, "LastBuddhabrotSamples"));
        }

        // Acceptance: cancelling works. The stop button ends the accumulation and stops every sampler thread; a
        // disabled view and a change back to the escape-time algorithm do the same.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_Cancel_StopsEverySampler() {
            yield return Guarded(CancelBody);
        }

        private IEnumerator CancelBody() {
            SetField(Rp(mandelbrot), "parallel", true);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            SetView(mandelbrot, -0.5, 0.0, 2.0);
            // Never converged here (a noise target the test does not reach): each part ends the accumulation itself,
            // however fast the machine is.
            SetField(mandelbrot, "buddhabrotTargetNoise", 0.0005f);
            SetField(Fp(mandelbrot), "maxIters", 1000);
            SetAlgorithm("Buddhabrot");

            // 1. The stop button (StopBuddhabrot).
            Draw(mandelbrot);
            yield return WaitUntil(() => Images(mandelbrot) >= 2, 60f, "no image");
            Assert.Greater(BuddhabrotJob.LiveThreads, 0, "no sampler thread runs");
            int serial = RenderSerial(mandelbrot);
            int imagesAtStop = Images(mandelbrot);
            Call(mandelbrot, "StopBuddhabrot");
            float t0 = Time.realtimeSinceStartup;
            // The render ends after the snapshot in progress (if any); the threads end after their current batch.
            // How long that takes depends on the machine load (BusyWaitSeconds); what the stop may still do does not.
            yield return WaitUntil(() => Finished(mandelbrot), BusyWaitSeconds, "the stop did not end the render");
            float stopSeconds = Time.realtimeSinceStartup - t0;
            Assert.AreEqual("stopped", Stop(mandelbrot));
            Assert.AreEqual(serial, ImageSerial(mandelbrot), "the texture keeps the last image of the accumulation");
            Assert.LessOrEqual(Images(mandelbrot), imagesAtStop + 1, "a snapshot started after the stop");
            yield return WaitUntil(() => BuddhabrotJob.LiveThreads == 0, BusyWaitSeconds, "sampler threads still run after the stop");
            float threadsSeconds = Time.realtimeSinceStartup - t0;
            Color32[] stopped = Pixels(mandelbrot);
            int uploads = Uploads(mandelbrot);
            for (int k = 0; k < 30; k++) yield return null;
            Assert.AreEqual(uploads, Uploads(mandelbrot), "the texture changed after the stop");
            Assert.AreEqual(0, Differing(stopped, Pixels(mandelbrot)));
            Debug.Log("[YAFE-TEST] stop: render ended after " + (stopSeconds * 1000f).ToString("F0") + " ms, threads after " +
                      (threadsSeconds * 1000f).ToString("F0") + " ms");

            // 2. The view is disabled (page change): the samplers stop; enabled again, the accumulation restarts.
            Draw(mandelbrot);
            yield return WaitUntil(() => Images(mandelbrot) >= 1, 60f, "no image");
            serial = RenderSerial(mandelbrot);
            mandelbrot.gameObject.SetActive(false);
            Assert.IsFalse(Running(mandelbrot));
            t0 = Time.realtimeSinceStartup;
            yield return WaitUntil(() => BuddhabrotJob.LiveThreads == 0, BusyWaitSeconds, "sampler threads still run while the view is disabled");
            Debug.Log("[YAFE-TEST] disabled view: threads ended after " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms");
            mandelbrot.gameObject.SetActive(true);
            Assert.AreEqual(serial + 1, RenderSerial(mandelbrot), "the accumulation did not restart");
            Assert.IsTrue(Running(mandelbrot));

            // 3. Back to the escape-time algorithm: the samplers stop and the kernel image comes back.
            yield return WaitUntil(() => Images(mandelbrot) >= 1, 60f, "no image");
            SetField(Fp(mandelbrot), "maxIters", 100);
            SetAlgorithm("Escape Algorithm");
            Draw(mandelbrot);
            Assert.AreEqual(BuddhabrotMode.None, OrbitMode(mandelbrot));
            t0 = Time.realtimeSinceStartup;
            yield return WaitUntil(() => BuddhabrotJob.LiveThreads == 0, BusyWaitSeconds, "sampler threads still run after the algorithm change");
            Debug.Log("[YAFE-TEST] algorithm change: threads ended after " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms");
            yield return WaitFinished(mandelbrot, 120f);
            KernelParams p = Params(mandelbrot);
            Assert.AreEqual(0, Differing(FractalKernel.Render(in p), Pixels(mandelbrot)), "escape-time image after the orbit image");
        }

        // The Julia view keeps working while the Mandelbrot view shows an orbit image: it renders the escape-time image
        // of its constant.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_JuliaView_KeepsItsEscapeTimeImage() {
            yield return Guarded(JuliaBody);
        }

        private IEnumerator JuliaBody() {
            SetField(Rp(mandelbrot), "parallel", true);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            SetAlgorithm("Anti-Buddhabrot");
            Draw(mandelbrot);
            julia.GetType().GetMethod("StartDraw", new[] { typeof(double), typeof(double) }).Invoke(julia, new object[] { -0.12, 0.75 });
            Assert.AreEqual(BuddhabrotMode.None, OrbitMode(julia));
            Assert.AreEqual(BuddhabrotMode.AntiBuddhabrot, OrbitMode(mandelbrot));
            yield return WaitFinished(julia, 120f);
            KernelParams p = Params(julia);
            Assert.AreEqual(0, Differing(FractalKernel.Render(in p), Pixels(julia)), "Julia image");
            Assert.IsFalse(Prop<bool>(julia, "BuddhabrotRunning"));
            yield return WaitFinished(mandelbrot, 300f);
            Save(mandelbrot, "anti-buddhabrot-final");
            Assert.AreEqual("converged", Stop(mandelbrot), "Anti-Buddhabrot");
        }

        // Nebulabrot (three iteration limits as red, green and blue) and the main-thread backend (Multi-thread off).
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_NebulabrotAndMainThread() {
            yield return Guarded(NebulabrotBody);
        }

        private IEnumerator NebulabrotBody() {
            SetField(Rp(mandelbrot), "parallel", true);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            SetView(mandelbrot, -0.5, 0.0, 2.0);
            // The default view (100 iterations, limits 100/45/20): no blue disk (review of 48accbf).
            SetField(Fp(mandelbrot), "maxIters", 100);
            SetAlgorithm("Nebulabrot");
            Draw(mandelbrot);
            var first = new Run { what = "Nebulabrot default view (threads)" };
            yield return Follow(first, 300f);
            Assert.AreEqual("converged", first.stop, "Nebulabrot 100");
            CollectionAssert.AreEqual(new[] { 100, 45, 20 }, new[] { Current(mandelbrot).Params.Limit0, Current(mandelbrot).Params.Limit1,
                                                                  Current(mandelbrot).Params.Limit2 }, "limits of the default view");
            AssertDefaultLook("the Nebulabrot of the default view", Params(mandelbrot), Pixels(mandelbrot), 60.0);
            Save(mandelbrot, "nebulabrot-100-final");

            SetField(Fp(mandelbrot), "maxIters", 500);
            Draw(mandelbrot);
            var run = new Run { what = "Nebulabrot 500 (threads)" };
            yield return Follow(run, 300f);
            Assert.AreEqual("converged", run.stop, "Nebulabrot");
            Assert.GreaterOrEqual(run.images, 3, "Nebulabrot images");
            AssertCadence(run);
            Color32[] neb = Pixels(mandelbrot);
            int coloured = 0;
            foreach (Color32 c in neb) if (c.r != c.g || c.g != c.b) coloured++;
            Assert.Greater(coloured, neb.Length / 20, "the Nebulabrot is not coloured");
            Save(mandelbrot, "nebulabrot-500-final");

            // Main thread: images come, the frame keeps its budget.
            SetField(Rp(mandelbrot), "parallel", false);
            SetField(Fp(mandelbrot), "maxIters", 100);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 8f);
            SetAlgorithm("Buddhabrot");
            Draw(mandelbrot);
            var main = new Run { what = "Buddhabrot default view (main thread, 8 s limit)" };
            yield return Follow(main, 120f);
            Assert.AreEqual("main thread", main.backend);
            Assert.That(main.stop == "converged" || main.stop == "time limit", "main thread: " + main.stop);
            Assert.GreaterOrEqual(main.images, 4, "main thread images");
            Assert.Less(main.maxFrameMs, 60.0, "main thread: largest time of the accumulation in one frame");
            Save(mandelbrot, "main-thread-8s");
            SetField(Rp(mandelbrot), "parallel", true);
        }

        // Shared-view links store the dropdown text: "alg=Buddhabrot" opens the orbit mode, and the link of the
        // visible view carries it again.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_ViewLink_RoundTripsTheAlgorithm() {
            yield return Guarded(LinkBody, false);
        }

        private IEnumerator LinkBody() {
            ViewLinkBridge.SetStartupHash("v=1&t=cpu2d&mx=-0.5&my=0&mz=2&it=100&alg=" + Uri.EscapeDataString("Anti-Buddhabrot"));
            SceneManager.LoadScene(SceneName);
            yield return null;
            Component controller = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 30f) {
                GameObject go = GameObject.Find("YAFE View Link");
                controller = go != null ? go.GetComponent("ViewLinkController") : null;
                if (controller != null && Prop<int>(controller, "AppliedCount") >= 1) break;
                yield return null;
            }
            Assert.IsNotNull(controller, "ViewLinkController was not created");
            Assert.GreaterOrEqual(Prop<int>(controller, "AppliedCount"), 1, "the link was not applied within 30 s");
            mandelbrot = Find("MandelbrotCPU");
            julia = Find("JuliaCPU");
            Assert.AreEqual("Anti-Buddhabrot", (string)Field(Fp(mandelbrot), "algorithm"), "the link did not select the orbit mode");
            Assert.AreEqual("Anti-Buddhabrot", (string)Field(Fp(julia), "algorithm"));
            Assert.AreEqual(BuddhabrotMode.AntiBuddhabrot, OrbitMode(mandelbrot));
            string hash = ViewLinkBridge.GetHash();
            StringAssert.Contains("alg=Anti-Buddhabrot", hash, "the link of the view");
            Assert.IsTrue(ViewLink.TryDecode(hash, out ViewLinkState state));
            Assert.AreEqual("Anti-Buddhabrot", state.algorithm);

            // The dropdown has every orbit mode after the escape-time algorithms. (TMP_Dropdown is read through
            // reflection: this test assembly does not reference TextMeshPro.)
            Component layout = Find("YAFE.UI.ResponsiveLayout");
            object page = Prop<object>(layout, "ActivePage");
            Transform root = (Transform)layout.GetType().GetMethod("GetPage").Invoke(layout, new[] { page });
            Type dropdownType = Type.GetType("TMPro.TMP_Dropdown, Unity.TextMeshPro");
            Assert.IsNotNull(dropdownType, "TMP_Dropdown type");
            Component dropdown = null;
            foreach (Component d in root.GetComponentsInChildren(dropdownType, true)) {
                if (d.name == "Rendering Algorithm Dropdown") dropdown = d;
            }
            Assert.IsNotNull(dropdown, "algorithm dropdown");
            var texts = new List<string>();
            foreach (object option in (IEnumerable)Prop<object>(dropdown, "options")) texts.Add(Prop<string>(option, "text"));
            CollectionAssert.AreEqual(new[] { "Escape Algorithm", "Henriksen Algorithm", "Buddhabrot", "Anti-Buddhabrot", "Nebulabrot" }, texts);
            Assert.AreEqual("Anti-Buddhabrot", texts[Prop<int>(dropdown, "value")]);

            // Selecting another entry (as a user does) changes the mode and the link.
            dropdownType.GetProperty("value").SetValue(dropdown, texts.IndexOf("Buddhabrot"));
            Assert.AreEqual("Buddhabrot", (string)Field(Fp(mandelbrot), "algorithm"));
            Assert.AreEqual(BuddhabrotMode.Buddhabrot, OrbitMode(mandelbrot));
            yield return WaitUntil(() => ViewLinkBridge.GetHash().Contains("alg=Buddhabrot&") || ViewLinkBridge.GetHash().EndsWith("alg=Buddhabrot", StringComparison.Ordinal),
                                   5f, "the link does not follow the algorithm: " + ViewLinkBridge.GetHash());
            // And a pasted link applies the mode to the open page.
            int applied = Prop<int>(controller, "AppliedCount");
            Call(controller, "OnHashChanged", "v=1&t=cpu2d&alg=Nebulabrot&it=200");
            yield return WaitUntil(() => Prop<int>(controller, "AppliedCount") > applied, 10f, "the pasted link was not applied");
            Assert.AreEqual("Nebulabrot", (string)Field(Fp(mandelbrot), "algorithm"));
            Assert.AreEqual(BuddhabrotMode.Nebulabrot, OrbitMode(mandelbrot));
            yield return WaitUntil(() => Images(mandelbrot) >= 1, 60f, "no Nebulabrot image after the pasted link");
        }

        // The options rows of the CPU page drive the tone and the stop: the Exposure and Gamma sliders and the "Stop
        // accumulation" button (OptionsPanel rows "Slider Exposure", "Slider Gamma", "Button Stop accumulation"). They
        // show only in an orbit mode; the button only while an accumulation runs.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_OptionsRows_DriveToneAndStop() {
            yield return Guarded(RowsBody);
        }

        private static GameObject PanelRow(string name) {
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>()) {
                if (t.name == name && t.gameObject.scene.IsValid()) return t.gameObject;
            }
            return null;
        }

        private IEnumerator RowsBody() {
            // A closed dock does not update its rows (the panel syncs them in its Update); open it like the Options
            // button does (as GpuPageRenderTests do), and give it back its state at the end (the state is a PlayerPref).
            Component layout = Find("YAFE.UI.ResponsiveLayout");
            bool dockWasOpen = Prop<bool>(layout, "DockOpen");
            Call(layout, "SetDockOpen", true);
            try {
                yield return RowsSteps();
            } finally {
                Call(layout, "SetDockOpen", dockWasOpen);
            }
        }

        private IEnumerator RowsSteps() {
            yield return WaitUntil(() => PanelRow("Slider Exposure") != null, 10f, "no Exposure row in the options panel");
            GameObject exposureRow = PanelRow("Slider Exposure"), gammaRow = PanelRow("Slider Gamma");
            GameObject stopRow = PanelRow("Button Stop accumulation");
            Assert.IsNotNull(gammaRow, "Gamma row");
            Assert.IsNotNull(stopRow, "Stop row");
            // Escape-time algorithm: the rows are hidden.
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.IsFalse(exposureRow.activeSelf, "Exposure row in escape-time mode");
            Assert.IsFalse(stopRow.activeSelf, "Stop row in escape-time mode");

            SetField(Rp(mandelbrot), "parallel", true);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            // Never converged here (a noise target the test does not reach): it still runs when the rows are used,
            // however fast the machine is; the Stop row ends it.
            SetField(mandelbrot, "buddhabrotTargetNoise", 0.0005f);
            SetField(Fp(mandelbrot), "maxIters", 1000);
            SetAlgorithm("Buddhabrot");
            Draw(mandelbrot);
            yield return WaitUntil(() => Images(mandelbrot) >= 1, 60f, "no image");
            // The panel shows or hides its rows every 0.15 s.
            yield return WaitUntil(() => exposureRow.activeSelf && gammaRow.activeSelf, 10f, "Exposure and Gamma rows in orbit mode");
            yield return WaitUntil(() => stopRow.activeSelf, 10f, "Stop row while the accumulation runs");
            Assert.IsTrue(Running(mandelbrot), "the accumulation ended before the test could use the rows");

            UnityEngine.UI.Slider exposure = exposureRow.GetComponentInChildren<UnityEngine.UI.Slider>(true);
            UnityEngine.UI.Slider gamma = gammaRow.GetComponentInChildren<UnityEngine.UI.Slider>(true);
            Assert.AreEqual(-4f, exposure.minValue, 1e-6f);
            Assert.AreEqual(4f, exposure.maxValue, 1e-6f);
            int serial = RenderSerial(mandelbrot);
            int uploads = Uploads(mandelbrot);
            exposure.value = 1.5f;
            gamma.value = 3f;
            yield return null;
            var tone = Prop<BuddhabrotTone>(mandelbrot, "OrbitTone");
            Assert.AreEqual(1.5f, tone.Exposure, 1e-4f, "Exposure row -> view");
            Assert.AreEqual(3f, tone.Gamma, 1e-4f, "Gamma row -> view");
            yield return WaitUntil(() => Uploads(mandelbrot) > uploads, BusyWaitSeconds, "the new tone was not shown");
            Assert.AreEqual(serial, RenderSerial(mandelbrot), "the sliders restarted the render");

            stopRow.GetComponentInChildren<UnityEngine.UI.Button>(true).onClick.Invoke();
            yield return WaitUntil(() => Finished(mandelbrot), BusyWaitSeconds, "the Stop row did not end the accumulation");
            Assert.AreEqual("stopped", Stop(mandelbrot));
            yield return WaitUntil(() => !stopRow.activeSelf, 10f, "Stop row after the end");
            Assert.IsTrue(exposureRow.activeSelf, "Exposure row stays for the finished orbit image");

            SetAlgorithm("Escape Algorithm");
            yield return WaitUntil(() => !exposureRow.activeSelf, 10f, "Exposure row after the change back to escape time");
            exposure.value = 0f;
            gamma.value = 2f;
        }

        // Export of an orbit image, through the export button (ExportListener) as a user starts it. "Screen" saves the
        // texture of the view. 1080p accumulates the orbits again at 1920x1080 (CpuFractalTiles forwards to
        // OrbitExportTiles): a grey orbit image of the wider export view, symmetric about the real axis, black outside
        // the escape radius, with the dark halo and the bright figure of the default tone, and the escape-time
        // export of the same view is not that image. 8K is above the size limit of orbit exports (4K on desktop):
        // the file is the orbit image of the screen. A view with the escape-time algorithm exports its escape-time
        // image.
        [UnityTest]
        [Timeout(LongTestMs)]
        public IEnumerator Buddhabrot_Export_AccumulatesAtTheExportSize() {
            yield return Guarded(ExportBody);
        }

        private IEnumerator ExportBody() {
            Type pipeline = Type.GetType("YAFE.Export.ExportPipeline, YAFE.Export");
            Type selection = Type.GetType("YAFE.Export.ExportSelection, YAFE.Export");
            Type geometry = Type.GetType("YAFE.Export.ExportGeometry, YAFE.Export");
            Type orbitExport = Type.GetType("YAFE.Export.OrbitExport, YAFE.Export");
            Type listenerType = Type.GetType("ExportListener, Assembly-CSharp");
            Assert.IsNotNull(pipeline, "ExportPipeline");
            Assert.IsNotNull(selection, "ExportSelection");
            Assert.IsNotNull(geometry, "ExportGeometry");
            Assert.IsNotNull(orbitExport, "OrbitExport");
            Assert.IsNotNull(listenerType, "ExportListener");
            FieldInfo sink = pipeline.GetField("TestSink");
            PropertyInfo busy = pipeline.GetProperty("Busy");
            MethodInfo select = selection.GetMethod("Select");
            var files = new List<KeyValuePair<string, byte[]>>();
            sink.SetValue(null, (Action<byte[], string>)((data, name) => files.Add(new KeyValuePair<string, byte[]>(name, data))));
            try {
                Component listener = null;
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsByType(listenerType, FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    var c = (Component)o;
                    if ((GameObject)Field(c, "GOfractal") == mandelbrot.gameObject) listener = c;
                }
                Assert.IsNotNull(listener, "export button of the CPU Mandelbrot view");
                SetField(Rp(mandelbrot), "parallel", true);
                SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
                SetView(mandelbrot, -0.5, 0.0, 2.0);
                SetAlgorithm("Buddhabrot");
                Draw(mandelbrot);
                yield return WaitFinished(mandelbrot, 300f);
                KernelParams screen = Params(mandelbrot);

                // Screen: the file is the orbit image of the texture.
                Assert.IsTrue((bool)select.Invoke(null, new object[] { "screen" }));
                Call(listener, "OnClick");
                yield return WaitUntil(() => files.Count >= 1, 10f, "no Screen export");
                var decoded = new Texture2D(2, 2);
                Assert.IsTrue(decoded.LoadImage(files[0].Value), "the Screen file decodes");
                Assert.AreEqual(0, Differing(Pixels(mandelbrot), decoded.GetPixels32()), "the Screen export is the orbit image of the view");
                File.WriteAllBytes(Path.Combine(OutDir(), "export-screen-buddhabrot.png"), files[0].Value);

                // 1080p: a new accumulation at 1920x1080, with the view's noise target and its time limit (60 s here).
                SetField(mandelbrot, "buddhabrotMaxSeconds", 60f);
                Assert.IsTrue((bool)select.Invoke(null, new object[] { "1080p" }));
                float t0 = Time.realtimeSinceStartup;
                Call(listener, "OnClick");
                Assert.IsTrue((bool)busy.GetValue(null), "the 1080p export did not start");
                yield return WaitUntil(() => files.Count >= 2 && !(bool)busy.GetValue(null), 300f, "no 1080p export");
                float exportSeconds = Time.realtimeSinceStartup - t0;
                object orbit = orbitExport.GetProperty("Last").GetValue(null);
                Assert.IsNotNull(orbit, "the 1080p export of an orbit view is not an orbit accumulation");
                string stop = Prop<string>(orbit, "Stop");
                double noise = Prop<double>(orbit, "Noise");
                Assert.AreEqual(1920, Prop<int>(orbit, "Width"));
                Assert.AreEqual(1080, Prop<int>(orbit, "Height"));
                Assert.That(stop == "converged" || stop == "time limit", "stop of the export accumulation: " + stop);
                if (stop == "converged") Assert.LessOrEqual(noise, (double)(float)Field(mandelbrot, "buddhabrotTargetNoise"));
                Assert.GreaterOrEqual(Prop<int>(orbit, "Snapshots"), 1);
                StringAssert.Contains("threads", Prop<string>(orbit, "Backend"));
                Assert.AreEqual(Prop<BuddhabrotTone>(mandelbrot, "OrbitTone"), (BuddhabrotTone)Field(Prop<object>(orbit, "View"), "Tone"),
                                "the export uses the tone of the view");
                File.WriteAllBytes(Path.Combine(OutDir(), "export-1080p-buddhabrot.png"), files[1].Value);
                Assert.IsTrue(decoded.LoadImage(files[1].Value), "the 1080p file decodes");
                Assert.AreEqual(1920, decoded.width);
                Assert.AreEqual(1080, decoded.height);
                Color32[] px = decoded.GetPixels32();
                int coloured = 0, asym = 0;
                foreach (Color32 c in px) if (c.r != c.g || c.g != c.b) coloured++;
                Assert.AreEqual(0, coloured, "a Buddhabrot export is grey (the escape-time colours would show here)");
                // Every orbit point counts at its mirror image too, and the export takes the exact totals of the
                // threads once they have ended: mirrored pixels are equal (rounding at a row edge aside).
                for (int y = 0; y < 540; y++) for (int x = 0; x < 1920; x++) if (!px[y * 1920 + x].Equals(px[(1079 - y) * 1920 + x])) asym++;
                Debug.Log("[YAFE-TEST] export 1080p Buddhabrot: " + asym + " pixels differ from their mirror image");
                Assert.LessOrEqual(asym, px.Length / 100000, "the 1080p orbit image is not symmetric about the real axis");
                var full = (KernelParams)geometry.GetMethod("CpuExportParams").Invoke(null, new object[] { screen, 1920, 1080 });
                AssertDefaultLook("the 1080p Buddhabrot export", in full, px, 40.0);
                Debug.Log("[YAFE-TEST] export 1080p Buddhabrot: stop=" + stop + " noise=" + noise.ToString("F4") + " samples=" + Prop<long>(orbit, "Samples") +
                          " snapshots=" + Prop<int>(orbit, "Snapshots") + " backend=" + Prop<string>(orbit, "Backend") +
                          " accumulateMs=" + Prop<double>(orbit, "AccumulateMs").ToString("F0") + " exportSeconds=" + exportSeconds.ToString("F1") +
                          " bytes=" + files[1].Value.Length);

                // 8K: above the size limit, the file is the orbit image of the screen at its own size.
                Assert.IsTrue((bool)select.Invoke(null, new object[] { "8k" }));
                Call(listener, "OnClick");
                yield return WaitUntil(() => files.Count >= 3 && !(bool)busy.GetValue(null), 60f, "no 8K export");
                object fallback = orbitExport.GetProperty("LastScreen").GetValue(null);
                Assert.IsNotNull(fallback, "8K did not use the screen image");
                Assert.AreEqual(7680, Prop<int>(fallback, "RequestedWidth"));
                StringAssert.Contains("is above the 3840x2160 limit of orbit exports", Prop<string>(fallback, "Description"));
                Assert.IsTrue(decoded.LoadImage(files[2].Value), "the 8K file decodes");
                Assert.AreEqual(Texture(mandelbrot).width, decoded.width, "the 8K export has the size of the screen image");
                StringAssert.Contains("_" + decoded.width + "x" + decoded.height + "_", files[2].Key,
                                      "the file name gives the real image size, not the requested 8K");
                Assert.AreEqual(0, Differing(Pixels(mandelbrot), decoded.GetPixels32()), "the 8K export is the orbit image of the screen");
                Assert.IsTrue(allLogs.Exists(l => l.Contains("[YAFE-Export]") && l.Contains("7680x4320 is above the 3840x2160 limit")),
                              "log line of the 8K export");
                UnityEngine.Object.Destroy(decoded);

                // The escape-time algorithm: the export renders the escape-time image (no orbit renderer).
                SetAlgorithm("Escape Algorithm");
                Draw(mandelbrot);
                yield return WaitFinished(mandelbrot, 120f);
                object tiles = Call(listener, "CreateRenderer", 1920, 1080, 0);
                Assert.IsNull(Prop<object>(tiles, "Orbit"), "an escape-time view exported as an orbit image");
                StringAssert.StartsWith("CPU, ", Prop<string>(tiles, "Description"));
                ((IDisposable)tiles).Dispose();
            } finally {
                sink.SetValue(null, null);
                select.Invoke(null, new object[] { "screen" });
            }
        }

        // Measurement for the report: time to convergence at the default view for the three modes on the desktop thread
        // backend (median of three runs; one run without YAFE_MEASURE=1). Written as buddhabrot-convergence.tsv.
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Buddhabrot_TimeToConvergence_Measured() {
            yield return Guarded(MeasureBody);
        }

        private IEnumerator MeasureBody() {
            bool all = Environment.GetEnvironmentVariable("YAFE_MEASURE") == "1";
            int repeats = all ? 3 : 1;
            string[] modes = { "Buddhabrot", "Anti-Buddhabrot", "Nebulabrot" };
            int[] iters = { 100, 100, 500 };
            var report = new StringBuilder();
            report.AppendLine("mode\titers\tbackend\tthreads\tms_median\tms_min\tfirst_image_ms\tsamples\tnoise\timages\tfps\troutine_max_frame_ms\tstop\trepeats");
            SetField(Rp(mandelbrot), "parallel", true);
            SetField(mandelbrot, "buddhabrotMaxSeconds", 300f);
            SetView(mandelbrot, -0.5, 0.0, 2.0);
            for (int m = 0; m < modes.Length; m++) {
                if (!all && m > 0) continue;
                var runs = new List<Run>();
                for (int r = 0; r < repeats; r++) {
                    SetField(Fp(mandelbrot), "maxIters", iters[m]);
                    SetAlgorithm(modes[m]);
                    Draw(mandelbrot);
                    var run = new Run { what = modes[m] + " " + iters[m] + " run " + r };
                    yield return Follow(run, 600f);
                    runs.Add(run);
                }
                runs.Sort((a, b) => a.totalMs.CompareTo(b.totalMs));
                Run med = runs[runs.Count / 2];
                string line = string.Format(CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2}\t{3}\t{4:F0}\t{5:F0}\t{6:F0}\t{7}\t{8:F4}\t{9}\t{10:F0}\t{11:F1}\t{12}\t{13}",
                    modes[m], iters[m], med.backend, Environment.ProcessorCount, med.totalMs, runs[0].totalMs, med.firstImageMs,
                    med.samples, med.noise, med.images, med.fps, med.maxFrameMs, med.stop, repeats);
                report.AppendLine(line);
                Debug.Log("[YAFE-MEASURE] " + line.Replace('\t', ' '));
                Assert.AreEqual("converged", med.stop, modes[m]);
            }
            string path = Path.Combine(OutDir(), "buddhabrot-convergence.tsv");
            File.WriteAllText(path, report.ToString());
            Debug.Log("[YAFE-MEASURE] report " + path);
        }
    }
}
