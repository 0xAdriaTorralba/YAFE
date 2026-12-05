using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Drives the real 2D CPU tab of FractalsUIScene: activates the page, waits for the Mandelbrot and Julia
    /// renders, checks the backend, compares the parallel image with the single-thread image and restarts
    /// renders in quick succession (cancellation). The scene scripts live in Assembly-CSharp, which an asmdef
    /// cannot reference, so the test reads them through reflection.
    /// </summary>
    public class CpuTabPlayModeTests {

        private const string SceneName = "FractalsUIScene";
        private const string CpuPageName = "Page 1 - 2D Fractals CPU";
        private readonly List<string> errors = new List<string>();

        private readonly List<string> allLogs = new List<string>();

        // RememberSettings restores a saved tab two frames after start, which would hide the CPU page this test
        // activates; a saved "parallel off" would skip the parallel path.
        [SetUp]
        public void ClearSavedUiState() { YAFE.UI.YafePrefs.DeleteAll(); }

        [TearDown]
        public void ClearSavedUiStateAfter() { YAFE.UI.YafePrefs.DeleteAll(); }

        private void OnLog(string condition, string stackTrace, LogType type) {
            allLogs.Add(condition);
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            string all = condition + "\n" + stackTrace;
            if (all.Contains("FractalCPU") || all.Contains("MandelbrotCPU") || all.Contains("JuliaCPU") ||
                all.Contains("FractalParametersListener") || all.Contains("YAFE.Compute")) {
                errors.Add(condition + "\n" + stackTrace);
            }
        }

        private static string OutDir() {
            string dir = Environment.GetEnvironmentVariable("YAFE_VERIFY_OUT");
            if (string.IsNullOrEmpty(dir)) dir = "/Users/adry/yafe-work/cpu-webgl-threads";
            dir = Path.Combine(dir, "playmode");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static object Rp(Component fractal) {
            return fractal.GetType().GetField("rp").GetValue(fractal);
        }

        private static T RpField<T>(Component fractal, string name) {
            object rp = Rp(fractal);
            return (T) rp.GetType().GetField(name).GetValue(rp);
        }

        private static void SetRpField(Component fractal, string name, object value) {
            object rp = Rp(fractal);
            rp.GetType().GetField(name).SetValue(rp, value);
        }

        private static string Backend(Component fractal) {
            return (string) fractal.GetType().GetProperty("LastRenderBackend").GetValue(fractal);
        }

        private static IEnumerator WaitFinished(Component fractal, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (!RpField<bool>(fractal, "finished")) {
                if (Time.realtimeSinceStartup - start > timeout) {
                    Assert.Fail(fractal.name + " did not finish within " + timeout + " s");
                }
                yield return null;
            }
        }

        private static Color32[] Snapshot(Component fractal, string file) {
            Texture2D tex = RpField<Texture2D>(fractal, "tex2D");
            Color32[] px = tex.GetPixels32();
            File.WriteAllBytes(Path.Combine(OutDir(), file), tex.EncodeToPNG());
            return px;
        }

        private static int DistinctColours(Color32[] px) {
            HashSet<int> set = new HashSet<int>();
            for (int k = 0; k < px.Length; k += 37) {
                set.Add(px[k].r << 16 | px[k].g << 8 | px[k].b);
            }
            return set.Count;
        }

        [UnityTest]
        public IEnumerator CpuTab_RendersWithParallelAndSingleThreadPaths_AndCancels() {
            errors.Clear();
            allLogs.Clear();
            Application.logMessageReceived += OnLog;
            LogAssert.ignoreFailingMessages = true;
            try {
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

                Component mandelbrot = GameObject.FindGameObjectWithTag("Mandelbrot").GetComponent("MandelbrotCPU");
                Component julia = GameObject.FindGameObjectWithTag("Julia").GetComponent("JuliaCPU");
                Assert.IsNotNull(mandelbrot, "MandelbrotCPU missing");
                Assert.IsNotNull(julia, "JuliaCPU missing");

                // InterfaceController.Start renders both fractals once the page is active; let that finish
                // first so it cannot restart a render the test is waiting on.
                for (int k = 0; k < 3; k++) yield return null;
                yield return WaitFinished(mandelbrot, 60f);
                yield return WaitFinished(julia, 60f);

                // 1. First render with the parallel path.
                SetRpField(mandelbrot, "parallel", true);
                SetRpField(julia, "parallel", true);
                mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                julia.GetType().GetMethod("RedrawCurrent").Invoke(julia, null);
                yield return WaitFinished(mandelbrot, 60f);
                yield return WaitFinished(julia, 60f);
                StringAssert.Contains("threads", Backend(mandelbrot));
                Color32[] parallelM = Snapshot(mandelbrot, "ui_mandelbrot_parallel.png");
                Snapshot(julia, "ui_julia_parallel.png");
                Assert.Greater(DistinctColours(parallelM), 10, "Mandelbrot image looks uniform");
                Assert.AreEqual(1.0f, (float) mandelbrot.GetType().GetMethod("GetProgress").Invoke(mandelbrot, null), 1e-6f,
                                "count=" + RpField<int>(mandelbrot, "count") + " finished=" + RpField<bool>(mandelbrot, "finished") +
                                " backend=" + Backend(mandelbrot) + " frame=" + Time.frameCount);

                // 2. Same view with the progressive single-thread coroutine: identical pixels.
                SetRpField(mandelbrot, "parallel", false);
                mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                yield return WaitFinished(mandelbrot, 120f);
                Assert.AreEqual("single thread", Backend(mandelbrot));
                Color32[] singleM = Snapshot(mandelbrot, "ui_mandelbrot_single.png");
                Assert.AreEqual(parallelM.Length, singleM.Length);
                int diff = 0;
                for (int k = 0; k < singleM.Length; k++) if (!singleM[k].Equals(parallelM[k])) diff++;
                Assert.AreEqual(0, diff, "single-thread and parallel images differ");

                // 3. Restart renders in quick succession: the old jobs are cancelled, the last one finishes.
                SetRpField(mandelbrot, "parallel", true);
                for (int k = 0; k < 5; k++) {
                    mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                    yield return null;
                }
                yield return WaitFinished(mandelbrot, 60f);
                Color32[] again = Snapshot(mandelbrot, "ui_mandelbrot_after_restarts.png");
                diff = 0;
                for (int k = 0; k < again.Length; k++) if (!again[k].Equals(parallelM[k])) diff++;
                Assert.AreEqual(0, diff, "image after restarts differs");

                // 4. Untick parallel right after a parallel render started (cancelled job may still write a
                //    row): the single-thread render that follows must still equal the reference image.
                //    The cancelled render uses another colormap, so any late row from it would show.
                object fpM = mandelbrot.GetType().GetField("fp").GetValue(mandelbrot);
                FieldInfo colorMapField = fpM.GetType().GetField("colorMap");
                string originalColormap = (string) colorMapField.GetValue(fpM);
                for (int round = 0; round < 3; round++) {
                    SetRpField(mandelbrot, "parallel", true);
                    colorMapField.SetValue(fpM, "Fire");
                    mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                    yield return null;
                    colorMapField.SetValue(fpM, originalColormap);
                    SetRpField(mandelbrot, "parallel", false);
                    mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                    yield return WaitFinished(mandelbrot, 120f);
                    Color32[] mixed = Snapshot(mandelbrot, "ui_mandelbrot_parallel_then_single.png");
                    diff = 0;
                    for (int k = 0; k < mixed.Length; k++) if (!mixed[k].Equals(parallelM[k])) diff++;
                    Assert.AreEqual(0, diff, "image after parallel->single switch differs (round " + round + ")");
                }

                // 5. Henriksen with a non-polynomial family: the fallback is reported in the Logs panel.
                object fp = mandelbrot.GetType().GetField("fp").GetValue(mandelbrot);
                fp.GetType().GetField("family").SetValue(fp, "Burning Ship");
                fp.GetType().GetField("algorithm").SetValue(fp, "Henriksen Algorithm");
                SetRpField(mandelbrot, "parallel", true);
                mandelbrot.GetType().GetMethod("StartDraw", Type.EmptyTypes).Invoke(mandelbrot, null);
                yield return WaitFinished(mandelbrot, 60f);
                // LogsController writes the panel at WaitForEndOfFrame, which does not run in batch mode;
                // the same message also goes to the console, which is checked here.
                Assert.IsTrue(allLogs.Exists(l => l.Contains("Henriksen Algorithm needs the Polynomial family")),
                              "Henriksen fallback message missing");
                fp.GetType().GetField("family").SetValue(fp, "Polynomial");
                fp.GetType().GetField("algorithm").SetValue(fp, "Escape Algorithm");

                Assert.IsEmpty(errors, "Errors from CPU renderer scripts:\n" + string.Join("\n---\n", errors));
            } finally {
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = false;
            }
        }
    }
}
