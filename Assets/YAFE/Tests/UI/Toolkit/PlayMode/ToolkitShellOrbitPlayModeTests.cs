using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using YAFE.Input;
using YAFE.UI;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // The orbit of the Julia views on the 2D CPU and GPU pages (YAFE.UI.OrbitOverlay): the "Show orbit" and "Orbit
    // images" rows, the start point under the pointer, the images of the map of the view, the number of images, a
    // press and hold that moves the start point, and the switch that hides it again.
    public partial class ToolkitShellPlayModeTests {

        static Type OrbitToolType { get { return AppType("YAFE.UI.OrbitTool"); } }

        static Component OverlayOf(Component view) {
            var t = view.transform.Find("Orbit Overlay");
            Assert.IsNotNull(t, view.name + ": the Julia view has no orbit overlay");
            var o = t.GetComponent(AppType("YAFE.UI.OrbitOverlay"));
            Assert.IsNotNull(o, view.name + ": OrbitOverlay");
            return o;
        }

        static Vector2 LocalOf(Component view, Vector2 screen) {
            var rt = (RectTransform)view.transform;
            var canvas = rt.GetComponentInParent<Canvas>().rootCanvas;
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screen, cam, out Vector2 local);
            return local;
        }

        static List<string> OptionRowIds(Component shell) {
            var ids = new List<string>();
            foreach (var r in (IEnumerable)Get(Get(shell, "options"), "rows")) ids.Add((string)Get(Get(r, "d"), "id"));
            return ids;
        }

        IEnumerator OrbitOnPage(string page) {
            ViewLinkBridge.SetStartupHash(page == "Cpu2D" ? "v=1&t=cpu2d&mx=-0.5&my=0&mz=2&it=100&cr=-0.4&ci=0.6"
                                                          : "v=1&t=gpu2d&mx=-0.5&my=0&mz=2&it=200&cr=-0.4&ci=0.6");
            bool savedEnabled = (bool)GetStatic(OrbitToolType, "Enabled");
            int savedImages = (int)GetStatic(OrbitToolType, "Images");
            object savedMode = GetStatic(OrbitToolType, "Mode");
            var modeType = AppType("YAFE.UI.OrbitShowMode");
            Component shell = null;
            yield return OpenShell(s => shell = s, page);
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "mode Both");
            yield return Frames(4);
            yield return Settle(page);
            var ids = OptionRowIds(shell);
            CollectionAssert.Contains(ids, "orbit:show", page + ": the View options have Show orbit");
            CollectionAssert.Contains(ids, "orbit:images", page + ": the View options have Orbit images");

            var jView = ViewOf(page, "Fractal Julia");
            var j = GestureOf(jView);
            var overlay = OverlayOf(jView);
            var input = new MouseInput();
            GestureInputSource.Current = input;
            try {
                SetStatic(OrbitToolType, "Enabled", false);
                SetStatic(OrbitToolType, "Images", 10);
                SetStatic(OrbitToolType, "Mode", Enum.Parse(modeType, "Always"));
                input.position = ScreenAt(jView, 0.6f, 0.4f);
                yield return Frames(4);
                Assert.IsFalse((bool)Get(overlay, "Showing"), page + ": no orbit while the switch is off");

                // On: the orbit starts at the point under the pointer.
                SetStatic(OrbitToolType, "Enabled", true);
                Vector2 p = ScreenAt(jView, 0.55f, 0.45f);
                input.position = p;
                yield return Frames(4);
                Assert.IsTrue((bool)Get(overlay, "Showing"), page + ": the switch shows the orbit");
                int n = (int)Get(overlay, "PointCount");
                Assert.Greater(n, 1, page + ": the orbit has images");
                Assert.LessOrEqual(n, 11, page + ": at most 10 images");
                Vector2 l0 = (Vector2)overlay.GetType().GetMethod("LocalPoint").Invoke(overlay, new object[] { 0 });
                Vector2 expected = LocalOf(jView, p);
                Assert.AreEqual(expected.x, l0.x, 1.0f, page + ": z0 is under the pointer (x)");
                Assert.AreEqual(expected.y, l0.y, 1.0f, page + ": z0 is under the pointer (y)");

                // The images are those of z^2 + c with the c of the Julia view.
                Vector2 seed = Seed();
                Assert.AreEqual(-0.4f, seed.x, 1e-6f, page + ": the c of the link");
                double cx, cy;
                if (page == "Cpu2D") {
                    var jc = jView.GetComponent(AppType("JuliaCPU"));
                    cx = (double)Get(jc, "reZ"); cy = (double)Get(jc, "imZ");
                } else {
                    var settings = Get(jView.GetComponent(AppType("JuliaGPU")), "Settings");
                    cx = (float)Get(settings, "seedX"); cy = (float)Get(settings, "seedY");
                }
                Assert.AreEqual(-0.4, cx, 1e-6, page + ": the c of the Julia view");
                double z0x = (double)Get(overlay, "StartRe"), z0y = (double)Get(overlay, "StartIm");
                var xs = new double[11];
                var ys = new double[11];
                int m = OrbitMath.Orbit(OrbitFormula.Polynomial, 2, z0x, z0y, cx, cy, 0, 0, 10, xs, ys);
                Assert.AreEqual(m, n, page + ": the number of points");
                for (int k = 1; k < n; k++) {
                    double re = (double)overlay.GetType().GetMethod("PointRe").Invoke(overlay, new object[] { k });
                    double im = (double)overlay.GetType().GetMethod("PointIm").Invoke(overlay, new object[] { k });
                    Assert.AreEqual(xs[k], re, 1e-9, page + ": image " + k + " (Re)");
                    Assert.AreEqual(ys[k], im, 1e-9, page + ": image " + k + " (Im)");
                }
                Assert.Greater((int)Get(overlay, "SegmentCount"), 0, page + ": the segments are drawn");

                // The order of the images: numbers (0 at z0) and colours (z0 white, then yellow ... blue).
                var ot = overlay.GetType();
                int labels = (int)Get(overlay, "LabelCount");
                Assert.Greater(labels, 1, page + ": the points have numbers");
                Assert.AreEqual("0", (string)ot.GetMethod("LabelText").Invoke(overlay, new object[] { 0 }), page + ": z0 is number 0");
                Vector2 lp0 = (Vector2)ot.GetMethod("LabelPoint").Invoke(overlay, new object[] { 0 });
                Assert.AreEqual(l0, lp0, page + ": label 0 names z0");
                for (int i = 0; i < labels; i++) {
                    int k = int.Parse((string)ot.GetMethod("LabelText").Invoke(overlay, new object[] { i }));
                    Color lc = (Color)ot.GetMethod("LabelColour").Invoke(overlay, new object[] { i });
                    Color pc = (Color)ot.GetMethod("PointColour").Invoke(overlay, new object[] { k });
                    Assert.AreEqual(pc, lc, page + ": label " + k + " has the colour of its image");
                }
                Assert.AreEqual(Color.white, (Color)ot.GetMethod("PointColour").Invoke(overlay, new object[] { 0 }), page + ": z0 is white");
                if (n > 2) Assert.AreNotEqual(ot.GetMethod("PointColour").Invoke(overlay, new object[] { 1 }),
                                              ot.GetMethod("PointColour").Invoke(overlay, new object[] { n - 1 }), page + ": first and last image differ");

                // Fewer images.
                SetStatic(OrbitToolType, "Images", 2);
                yield return Frames(3);
                Assert.LessOrEqual((int)Get(overlay, "PointCount"), 3, page + ": two images at most");

                // Press and hold on the Julia view, then drag: the start point follows and the view does not pan.
                ViewWindow w0 = WindowOf(j);
                Vector2 h0 = ScreenAt(jView, 0.4f, 0.5f), h1 = ScreenAt(jView, 0.3f, 0.65f);
                input.position = h0;
                input.down = true;
                yield return null;
                yield return Seconds(Hold.HoldSeconds + 0.2f);
                Assert.IsTrue((bool)Get(j, "IsSeedHold"), page + ": the hold on the Julia view moves the orbit");
                for (int i = 1; i <= 10; i++) { input.position = Vector2.Lerp(h0, h1, i / 10f); yield return null; }
                input.down = false;
                yield return Frames(3);
                Vector2 lh = (Vector2)overlay.GetType().GetMethod("LocalPoint").Invoke(overlay, new object[] { 0 });
                Vector2 eh = LocalOf(jView, h1);
                Assert.AreEqual(eh.x, lh.x, 1.0f, page + ": z0 follows the held drag (x)");
                Assert.AreEqual(eh.y, lh.y, 1.0f, page + ": z0 follows the held drag (y)");
                Assert.AreEqual(w0.cx, WindowOf(j).cx, 1e-9, page + ": the orbit drag does not pan");
                Assert.AreEqual(seed, Seed(), page + ": the orbit drag keeps c");

                CollectionAssert.Contains(OptionRowIds(shell), "orbit:mode", page + ": the View options have Show (Always / While touching)");

                // Show: While touching. The pointer alone shows nothing; a press shows the orbit from the press point
                // until the release.
                SetStatic(OrbitToolType, "Mode", Enum.Parse(modeType, "WhileTouching"));
                input.position = ScreenAt(jView, 0.6f, 0.4f);
                yield return Frames(4);
                Assert.IsFalse((bool)Get(overlay, "Showing"), page + ": While touching: no orbit under a pointer with no press");
                Vector2 t0 = ScreenAt(jView, 0.45f, 0.55f);
                input.position = t0;
                input.down = true;
                yield return Frames(3);
                Assert.IsTrue((bool)Get(overlay, "Showing"), page + ": While touching: the press shows the orbit");
                Vector2 lt = (Vector2)overlay.GetType().GetMethod("LocalPoint").Invoke(overlay, new object[] { 0 });
                Vector2 et = LocalOf(jView, t0);
                Assert.AreEqual(et.x, lt.x, 1.0f, page + ": While touching: z0 is at the press point (x)");
                Assert.AreEqual(et.y, lt.y, 1.0f, page + ": While touching: z0 is at the press point (y)");
                input.down = false;
                yield return Frames(3);
                Assert.IsFalse((bool)Get(overlay, "Showing"), page + ": While touching: the release hides the orbit");
                Assert.AreEqual(0, (int)Get(overlay, "LabelCount"), page + ": While touching: the numbers hide too");
                yield return Settle(page);
                SetStatic(OrbitToolType, "Mode", Enum.Parse(modeType, "Always"));

                // Off: hidden again.
                SetStatic(OrbitToolType, "Enabled", false);
                yield return Frames(3);
                Assert.IsFalse((bool)Get(overlay, "Showing"), page + ": the switch hides the orbit");
                Assert.AreEqual(0, (int)Get(overlay, "PointCount"));
                Assert.AreEqual(0, (int)Get(overlay, "LabelCount"), page + ": the numbers hide too");
            } finally {
                GestureInputSource.Current = null;
                SetStatic(OrbitToolType, "Images", savedImages);
                SetStatic(OrbitToolType, "Enabled", savedEnabled);
                SetStatic(OrbitToolType, "Mode", savedMode);
            }
        }

        [UnityTest]
        public IEnumerator OrbitOnTheCpuPage() { yield return OrbitOnPage("Cpu2D"); }

        [UnityTest]
        public IEnumerator OrbitOnTheGpuPage() { yield return OrbitOnPage("Gpu2D"); }
    }
}
