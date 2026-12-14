using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using YAFE.Input;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // [43] G2, tasks A and C: the GPU 2D page zooms out until the whole Mandelbrot set is on screen with a margin. At
    // the widest zoom the narrow side of the part on screen is 4.5 wide (CameraMovementController.MaxZoom). The shell
    // shows a crop of the square view, so there the square gets wider; without the shell the square view is 4.5 wide.
    // At the start centre 0 the margin is 0.25 on the left (the tip at x -2).
    public partial class ToolkitShellPlayModeTests {

        // The whole Mandelbrot set: x -2..0.4716, y -1.1226..1.1226.
        static readonly Rect WholeSet = Rect.MinMaxRect(-2.0f, -1.1226f, 0.4716f, 1.1226f);
        const double Widest = 4.5;
        const float Margin = 0.2f;   // the least margin around the whole set at the widest zoom (0.25 at centre 0)

        static Component CameraOf(Component view) {
            var cam = view.GetComponent(AppType("CameraMovementController"));
            Assert.IsNotNull(cam, view.name + ": CameraMovementController");
            return cam;
        }

        static double Zoom(Component cam) { return (double)cam.GetType().GetMethod("GetZoom").Invoke(cam, null); }
        static double MaxZoomNow(Component cam) { return (double)Get(cam, "MaxZoomNow"); }

        static void ZoomOutFully(Component cam, double centreX, double centreY) {
            cam.GetType().GetMethod("SetPosition").Invoke(cam, new object[] { -centreX, -centreY });
            cam.GetType().GetMethod("SetZoom").Invoke(cam, new object[] { 1000.0 });
        }

        // The part of the complex plane on screen: the square window (centre -position, width zoom) through the crop.
        static Rect VisiblePlane(Component cam, Rect crop) {
            double w = Zoom(cam);
            double cx = -(double)cam.GetType().GetMethod("GetPositionX").Invoke(cam, null);
            double cy = -(double)cam.GetType().GetMethod("GetPositionY").Invoke(cam, null);
            return Rect.MinMaxRect((float)(cx + (crop.xMin - 0.5) * w), (float)(cy + (crop.yMin - 0.5) * w),
                                   (float)(cx + (crop.xMax - 0.5) * w), (float)(cy + (crop.yMax - 0.5) * w));
        }

        static void AssertWholeSetInside(Rect plane, string what) {
            string msg = what + ": the whole set " + WholeSet + " is on screen with a margin of " + Margin + " " + plane;
            Assert.LessOrEqual(plane.xMin, WholeSet.xMin - Margin, msg);
            Assert.GreaterOrEqual(plane.xMax, WholeSet.xMax + Margin, msg);
            Assert.LessOrEqual(plane.yMin, WholeSet.yMin - Margin, msg);
            Assert.GreaterOrEqual(plane.yMax, WholeSet.yMax + Margin, msg);
        }

        [UnityTest]
        public IEnumerator GpuZoomsOutToTheWholeSetInTheShell() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            var sizes = new[] {
                new { w = 390f, h = 844f, touch = true, mode = "Mandelbrot", name = "phone portrait" },
                new { w = 1280f, h = 800f, touch = false, mode = "Mandelbrot", name = "desktop" },
                new { w = 1280f, h = 800f, touch = false, mode = "Both", name = "desktop, both views" },
            };
            foreach (var size in sizes) {
                yield return Resize(shell, size.w, size.h, size.touch);
                Command(shell, "mode " + size.mode);
                yield return Frames(4);
                var view = ViewOf("Gpu2D", "Fractal Mandelbrot");
                var cam = CameraOf(view);
                Rect crop = CropOf(view);
                float side = Mathf.Min(crop.width, crop.height);
                Assert.AreEqual(Widest / side, MaxZoomNow(cam), 1e-4, size.name + ": the widest zoom follows the crop " + crop);

                // From the start centre (0) and from the centre of the set.
                foreach (double cx in new[] { 0.0, -0.765 }) {
                    ZoomOutFully(cam, cx, 0.0);
                    yield return Frames(2);
                    Assert.AreEqual(MaxZoomNow(cam), Zoom(cam), 1e-9, size.name + ": the zoom stops at the limit");
                    Rect plane = VisiblePlane(cam, CropOf(view));
                    Assert.AreEqual((float)Widest, Mathf.Min(plane.width, plane.height), 1e-3f, size.name + ": the narrow side on screen is 4.5 wide");
                    AssertWholeSetInside(plane, size.name + ", centre " + cx);
                }

                // The gestures stop at the same limit (ClampWindow, the zoom-limit haptic).
                var input = view.GetComponent(AppType("YAFE.Input.FractalGestureInput"));
                var target = Get(input, "target");
                var w = (ViewWindow)target.GetType().GetMethod("ClampWindow").Invoke(target, new object[] { new ViewWindow(-0.5, 0.0, 50.0, 50.0) });
                Assert.AreEqual(0.5 * MaxZoomNow(cam), w.hx, 1e-9, size.name + ": the gesture limit is the same");
            }
        }

        [UnityTest]
        public IEnumerator GpuZoomsOutToTheWholeSetWithoutTheShell() {
            // The old interface, opened on the GPU page by a link that asks for more than the limit.
            ToolkitSwitch.Override = false;
            ViewLinkBridge.SetStartupHash("v=1&t=gpu2d&w=m&mx=0&my=0&mz=50&it=200");
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            Assert.IsNull(GameObject.Find(ShellObject), "no shell");
            Component cam = null;
            Component view = null;
            yield return WaitFor(() => {
                var layout = FindLayout();
                if (layout == null || Get(layout, "ActivePage").ToString() != "Gpu2D") return false;
                view = ViewOf("Gpu2D", "Fractal Mandelbrot");
                cam = CameraOf(view);
                return Math.Abs(Zoom(cam) - Widest) < 1e-9;
            }, 40f, "the GPU page opens the link and stops at width 4.5");
            Assert.IsTrue(IsFull(CropOf(view)), "no crop without the shell");
            Assert.AreEqual(Widest, MaxZoomNow(cam), 1e-12, "the widest zoom is 4.5 without a crop");
            Assert.AreEqual(Widest, (double)AppType("CameraMovementController").GetField("MaxZoom").GetValue(null), 1e-12);
            AssertWholeSetInside(VisiblePlane(cam, CropOf(view)), "the old interface, centre 0");
            // The start view is still width 2: the reset button of the page goes back to it.
            var controller = UnityEngine.Object.FindAnyObjectByType(AppType("InterfaceControllerGPU"));
            controller.GetType().GetMethod("RestartFractalMandelbrot").Invoke(controller, null);
            yield return Frames(2);
            Assert.AreEqual(2.0, Zoom(cam), 1e-9, "the reset view is width 2");
        }

        [UnityTest]
        public IEnumerator GpuStartViewIsStillWidth2() {
            Component shell = null;
            yield return OpenShell(s => shell = s);
            var cam = CameraOf(ViewOf("Gpu2D", "Fractal Mandelbrot"));
            Assert.AreEqual(2.0, Zoom(cam), 1e-9, "the GPU start view (the scene asks for 10; it starts at width 2 as before)");
            var julia = CameraOf(ViewOf("Gpu2D", "Fractal Julia"));
            Assert.AreEqual(2.0, Zoom(julia), 1e-9, "the GPU Julia start view");
        }
    }
}
