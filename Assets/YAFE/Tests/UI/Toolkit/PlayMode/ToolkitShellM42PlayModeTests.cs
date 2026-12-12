using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // Milestone 4.2 of the UI Toolkit shell ([43] phase 2b): the 3D export tells ExportListener.Exported (one success
    // feedback per export, no log-text signal any more), the Screen export does not depend on the crop of the view, and
    // the views get their whole square back when the shell goes away (crop restore).
    public partial class ToolkitShellPlayModeTests {

        static Type ViewCropType { get { return AppType("YAFE.UI.ViewCrop"); } }

        static Rect CropOf(Component view) {
            return (Rect)ViewCropType.GetMethod("Get").Invoke(null, new object[] { view });
        }

        static void SetCrop(Component view, Rect crop) {
            ViewCropType.GetMethod("Set").Invoke(null, new object[] { view, crop });
        }

        static RectTransform ViewOf(string page, string name) {
            var layout = FindLayout();
            var root = (Transform)layout.GetType().GetMethod("GetPage").Invoke(layout, new[] { Page(page) });
            Assert.IsNotNull(root, page + " page");
            var view = root.Find(name) as RectTransform;
            Assert.IsNotNull(view, page + "/" + name);
            return view;
        }

        static FieldInfo TestSinkField {
            get { return Type.GetType("YAFE.Export.ExportPipeline, YAFE.Export").GetField("TestSink", BindingFlags.Public | BindingFlags.Static); }
        }

        static bool IsFull(Rect r) { return Mathf.Abs(r.x) < 1e-4f && Mathf.Abs(r.y) < 1e-4f && Mathf.Abs(r.width - 1f) < 1e-4f && Mathf.Abs(r.height - 1f) < 1e-4f; }

        // ---- 3D export: one success per export ----

        [UnityTest]
        public IEnumerator Export3DPlaysOneSuccessPerExport() {
            var sink = TestSinkField;
            object before = sink.GetValue(null);
            var files = new List<string>();
            var heard = new List<HapticKind>();
            ShellHaptics.Enabled = true;
            ShellHaptics.Reset();
            ShellHaptics.Sink = heard.Add;
            var selection = Type.GetType("YAFE.Export.ExportSelection, YAFE.Export");
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                Command(shell, "page Gpu3D");
                yield return WaitForPage(shell, "Gpu3D");
                yield return Seconds(1f);
                ShellHaptics.Reset();
                sink.SetValue(null, (Action<byte[], string>)((d, n) => files.Add(n)));

                // The success line in the console is no signal any more: only the export event is.
                Debug.Log("[YAFE-Export] Image exported successfully! (this page has no log line)");
                Assert.AreEqual(0, ShellHaptics.Count(HapticKind.Success), "the log text plays nothing");

                // Screen.
                Command(shell, "export size screen");
                Command(shell, "export now");
                yield return WaitFor(() => files.Count == 1, 10f, "the 3D Screen export ran");
                yield return Frames(3);
                StringAssert.StartsWith("Fractal3D_", files[0]);
                Assert.AreEqual(1, ShellHaptics.Count(HapticKind.Success), "one success for the 3D Screen export");

                // A tiled size: the event and ExportPipeline.Last both tell it; one success.
                yield return Seconds(0.6f);
                Command(shell, "export size 1080p");
                Command(shell, "export now");
                yield return WaitFor(() => files.Count == 2, 60f, "the 3D 1080p export ran");
                yield return WaitFor(() => !(bool)Type.GetType("YAFE.Export.ExportPipeline, YAFE.Export").GetProperty("Busy").GetValue(null), 30f, "the pipeline is idle");
                yield return Frames(5);
                StringAssert.StartsWith("Fractal3D_1920x1080", files[1]);
                Assert.AreEqual(2, ShellHaptics.Count(HapticKind.Success), "one success for the 3D tiled export");
            } finally {
                sink.SetValue(null, before);
                selection.GetMethod("Select").Invoke(null, new object[] { "screen" });
                ShellHaptics.Sink = null;
                ShellHaptics.Reset();
            }
        }

        // ---- the Screen export and the crop ----

        static Texture2D Png(byte[] data) {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Assert.IsTrue(t.LoadImage(data), "a PNG");
            return t;
        }

        static double MeanDiff(Texture2D a, Texture2D b) {
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            double sum = 0;
            for (int i = 0; i < pa.Length; i++) sum += Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b);
            return sum / (3.0 * pa.Length);
        }

        [UnityTest]
        public IEnumerator ScreenExportIsTheWholeSquareWithAnyCrop() {
            var sink = TestSinkField;
            object before = sink.GetValue(null);
            var data = new List<byte[]>();
            try {
                foreach (string page in new[] { "Gpu2D", "Cpu2D" }) {
                    ViewLinkBridge.SetStartupHash(page == "Cpu2D" ? "v=1&t=cpu2d&mx=-0.5&my=0&mz=1.5&it=200" : "v=1&t=gpu2d&mx=-0.5&my=0&mz=2&it=200");
                    Component shell = null;
                    yield return OpenShell(s => shell = s, page);
                    yield return Resize(shell, 1280f, 800f, false);
                    Command(shell, "mode Both");
                    yield return Seconds(page == "Cpu2D" ? 3f : 1f);
                    var view = ViewOf(page, "Fractal Mandelbrot");
                    Rect crop = CropOf(view);
                    Assert.IsFalse(IsFull(crop), page + ": the Both cell shows a crop of the square (" + crop + ")");

                    sink.SetValue(null, (Action<byte[], string>)((d, n) => data.Add(d)));
                    data.Clear();
                    Command(shell, "export view Mandelbrot");
                    Command(shell, "export size screen");
                    Command(shell, "export now");
                    yield return WaitFor(() => data.Count == 1, 10f, page + ": the Screen export with the crop ran");
                    yield return Frames(2);
                    Assert.AreEqual(crop, CropOf(view), page + ": the export leaves the crop as it was");

                    // The same view with its whole square on screen.
                    SetCrop(view, new Rect(0f, 0f, 1f, 1f));
                    yield return Frames(2);
                    Command(shell, "export now");
                    yield return WaitFor(() => data.Count == 2, 10f, page + ": the Screen export without the crop ran");
                    var a = Png(data[0]);
                    var b = Png(data[1]);
                    try {
                        Assert.AreEqual(a.width, a.height, page + ": the Screen export is the square (" + a.width + "x" + a.height + ")");
                        Assert.AreEqual(b.width, a.width, page + ": same size with and without the crop");
                        Assert.AreEqual(b.height, a.height);
                        double diff = MeanDiff(a, b);
                        Assert.Less(diff, 1.0, page + ": the same image with and without the crop (mean difference " + diff.ToString("F3") + ")");
                    } finally {
                        UnityEngine.Object.Destroy(a);
                        UnityEngine.Object.Destroy(b);
                    }
                    // The next layout gives the crop back.
                    Command(shell, "mode Mandelbrot");
                    yield return Frames(3);
                    Command(shell, "mode Both");
                    yield return Frames(3);
                    Assert.AreEqual(crop, CropOf(view), page + ": the layout gives the crop back");
                    UnityEngine.Object.DestroyImmediate(GameObject.Find(ShellObject));
                    yield return null;
                }
            } finally {
                sink.SetValue(null, before);
            }
        }

        // ---- crop restore when the shell goes away ----

        [UnityTest]
        public IEnumerator ViewsGetTheirWholeSquareBackWithoutTheShell() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "mode Both");
            yield return Frames(4);
            var views = new List<RectTransform>();
            foreach (var page in new[] { "Gpu2D", "Cpu2D" }) {
                views.Add(ViewOf(page, "Fractal Mandelbrot"));
                views.Add(ViewOf(page, "Fractal Julia"));
            }
            Assert.IsFalse(IsFull(CropOf(views[0])), "the shell crops the GPU Mandelbrot view");

            UnityEngine.Object.DestroyImmediate(GameObject.Find(ShellObject));
            yield return Frames(6);
            Assert.IsNull(GetStatic(AppType("YAFE.UI.ResponsiveLayout"), "Host"), "no view host");
            foreach (var v in views) {
                Assert.IsTrue(IsFull(CropOf(v)), v.parent.name + "/" + v.name + ": the whole square (" + CropOf(v) + ")");
            }
            var gpuView = views[0];
            Assert.Greater(gpuView.localScale.x, 0f, "the view is shown");
            Assert.IsTrue(gpuView.gameObject.activeInHierarchy, "the view is active");
            var header = gpuView.parent.Find("Complex Number Mandelbrot");
            if (header != null) {
                var cg = header.GetComponent<CanvasGroup>();
                Assert.IsTrue(cg == null || cg.alpha > 0f, "the uGUI card header is shown again");
            }
            // The uGUI layout places the view as a square again.
            Vector3[] c = new Vector3[4];
            gpuView.GetWorldCorners(c);
            float w = c[2].x - c[0].x, h = c[2].y - c[0].y;
            Assert.AreEqual(1f, w / h, 0.02f, "the uGUI view is square (" + w + "x" + h + ")");
        }
    }
}
