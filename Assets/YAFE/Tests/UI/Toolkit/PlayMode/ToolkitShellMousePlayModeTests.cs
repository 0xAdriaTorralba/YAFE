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

    // [43] task D: the mouse and the trackpad on the 2D pages of the shell (FractalGestureInput.HandleShellPointer).
    // Left drag pans 1:1, a click on the Mandelbrot view picks the Julia constant, press and hold then drag moves it,
    // the wheel zooms around the pointer by x1.2 per notch, and nothing starts over a control of the shell.
    public partial class ToolkitShellPlayModeTests {

        class MouseInput : GestureInputSource {
            public Vector2 position;
            public bool down;
            public Vector2 scroll;
            bool wasDown;
            int frame = -1;
            bool pressedThisFrame;
            public override int TouchCount { get { return 0; } }
            public override bool MousePresent { get { return true; } }
            public override Vector2 MousePosition { get { return position; } }
            public override Vector2 MouseScrollDelta { get { return scroll; } }
            public override bool GetMouseButtonDown(int button) {
                if (button != 0) return false;
                if (frame != Time.frameCount) { frame = Time.frameCount; pressedThisFrame = down && !wasDown; wasDown = down; }
                return pressedThisFrame;
            }
            public override bool GetMouseButton(int button) { return button == 0 && down; }
        }

        static Component GestureOf(Component view) {
            var g = view.GetComponent(AppType("YAFE.Input.FractalGestureInput"));
            Assert.IsNotNull(g, view.name + ": FractalGestureInput");
            return g;
        }

        static ViewWindow WindowOf(Component gesture) {
            var t = Get(gesture, "target");
            return (ViewWindow)t.GetType().GetMethod("GetWindow").Invoke(t, null);
        }

        static Vector2 UVOf(Component gesture, Vector2 screen) {
            return (Vector2)gesture.GetType().GetMethod("ToUV").Invoke(gesture, new object[] { screen });
        }

        // The screen point (pixels, origin bottom-left) at view fractions (u, v) of the visible rect.
        static Vector2 ScreenAt(Component view, float u, float v) {
            var rt = (RectTransform)view.transform;
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            var canvas = rt.GetComponentInParent<Canvas>().rootCanvas;
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, c[0]), b = RectTransformUtility.WorldToScreenPoint(cam, c[2]);
            return new Vector2(Mathf.Lerp(a.x, b.x, u), Mathf.Lerp(a.y, b.y, v));
        }

        static Vector2 Seed() {
            var s = (ViewLinkState)AppType("YAFE.UI.ViewLinkController").GetMethod("Read").Invoke(null, null);
            return new Vector2((float)(s.cr ?? double.NaN), (float)(s.ci ?? double.NaN));
        }

        static IEnumerator Settle(string page) { yield return Seconds(page == "Cpu2D" ? 1.2f : 0.4f); }

        // Moves the pressed mouse from a to b over n frames, then rests 'rest' seconds before the release.
        static IEnumerator Drag(MouseInput m, Vector2 a, Vector2 b, int n, float rest) {
            m.position = a;
            m.down = true;
            yield return null;
            for (int i = 1; i <= n; i++) { m.position = Vector2.Lerp(a, b, i / (float)n); yield return null; }
            if (rest > 0f) yield return Seconds(rest);
            m.down = false;
            yield return Frames(3);
        }

        IEnumerator MouseOnPage(string page) {
            ViewLinkBridge.SetStartupHash(page == "Cpu2D" ? "v=1&t=cpu2d&mx=-0.5&my=0&mz=2&it=100" : "v=1&t=gpu2d&mx=-0.5&my=0&mz=2&it=200");
            Component shell = null;
            yield return OpenShell(s => shell = s, page);
            yield return Resize(shell, 1280f, 800f, false);
            Command(shell, "mode Both");
            yield return Frames(4);
            yield return Settle(page);
            var mView = ViewOf(page, "Fractal Mandelbrot");
            var jView = ViewOf(page, "Fractal Julia");
            var m = GestureOf(mView);
            var j = GestureOf(jView);
            var input = new MouseInput();
            GestureInputSource.Current = input;
            try {
                // Left drag pans 1:1 and leaves the seed alone.
                Vector2 seed0 = Seed();
                ViewWindow w0 = WindowOf(m);
                Vector2 a = ScreenAt(mView, 0.5f, 0.5f), b = a + new Vector2(150f, -80f);
                Vector2 du = UVOf(m, b) - UVOf(m, a);
                yield return Drag(input, a, b, 10, 0.25f);
                yield return Settle(page);
                ViewWindow w1 = WindowOf(m);
                double ex = -2.0 * w0.hx * du.x, ey = -2.0 * w0.hy * du.y;
                Assert.AreEqual(ex, w1.cx - w0.cx, Math.Abs(ex) * 0.05, page + ": the drag moves the centre in x 1:1");
                Assert.AreEqual(ey, w1.cy - w0.cy, Math.Abs(ey) * 0.05, page + ": the drag moves the centre in y 1:1");
                Assert.AreEqual(w0.hx, w1.hx, w0.hx * 1e-6, page + ": the drag does not zoom");
                Assert.AreEqual(seed0, Seed(), page + ": the drag does not change the seed");

                // Three wheel notches in around the centre: x1.2^3 (in, so the zoom limit of the view does not stop it).
                input.position = ScreenAt(mView, 0.5f, 0.5f);
                for (int i = 0; i < 3; i++) { input.scroll = new Vector2(0f, 1f); yield return null; }
                input.scroll = Vector2.zero;
                yield return Seconds(0.5f);   // the wheel commit
                yield return Settle(page);
                ViewWindow w2 = WindowOf(m);
                Assert.AreEqual(Math.Pow(1.2, 3), w1.hx / w2.hx, 0.01, page + ": three notches zoom in x1.2^3");

                // A click on the Mandelbrot view picks the c under the pointer.
                Vector2 p = ScreenAt(mView, 0.42f, 0.55f);
                Vector2 uv = UVOf(m, p);
                ViewWindow wc = WindowOf(m);
                yield return Drag(input, p, p, 1, 0f);
                yield return Settle(page);
                Vector2 s1 = Seed();
                Assert.AreEqual(wc.ToComplexX(uv.x), s1.x, 2.0 * wc.hx * 0.01, page + ": the click picks Re c");
                Assert.AreEqual(wc.ToComplexY(uv.y), s1.y, 2.0 * wc.hy * 0.01, page + ": the click picks Im c");

                // Press and hold, then drag: the seed follows to the release point.
                Vector2 h0 = ScreenAt(mView, 0.45f, 0.5f), h1 = ScreenAt(mView, 0.55f, 0.6f);
                input.position = h0;
                input.down = true;
                yield return null;
                yield return Seconds(Hold.HoldSeconds + 0.2f);
                Assert.IsTrue((bool)Get(m, "IsSeedHold"), page + ": the hold starts the seed pick");
                for (int i = 1; i <= 10; i++) { input.position = Vector2.Lerp(h0, h1, i / 10f); yield return null; }
                input.down = false;
                yield return Frames(3);
                yield return Settle(page);
                Vector2 uvh = UVOf(m, h1);
                ViewWindow wh = WindowOf(m);
                Vector2 s2 = Seed();
                Assert.AreEqual(wh.ToComplexX(uvh.x), s2.x, 2.0 * wh.hx * 0.01, page + ": the held seed follows the drag (Re)");
                Assert.AreEqual(wh.ToComplexY(uvh.y), s2.y, 2.0 * wh.hy * 0.01, page + ": the held seed follows the drag (Im)");
                Assert.AreEqual(wc.cx, wh.cx, 1e-9, page + ": the seed drag does not pan");

                // A left drag on the Julia view pans it and keeps the seed.
                ViewWindow jw0 = WindowOf(j);
                Vector2 ja = ScreenAt(jView, 0.5f, 0.5f);
                yield return Drag(input, ja, ja + new Vector2(-120f, 60f), 10, 0.25f);
                yield return Settle(page);
                Assert.Greater(WindowOf(j).cx - jw0.cx, 0.0, page + ": a drag to the left moves the Julia centre to the right");
                Assert.AreEqual(s2, Seed(), page + ": the Julia drag keeps the seed");

                // Nothing starts over a control of the shell.
                var probe = ShellPointer.Probe;
                ShellPointer.Probe = _ => true;
                try {
                    ViewWindow wo = WindowOf(m);
                    Vector2 o = ScreenAt(mView, 0.5f, 0.5f);
                    yield return Drag(input, o, o + new Vector2(100f, 0f), 6, 0.2f);
                    input.position = o;
                    input.scroll = new Vector2(0f, 1f);
                    yield return null;
                    input.scroll = Vector2.zero;
                    yield return Seconds(0.5f);
                    Assert.AreEqual(wo.cx, WindowOf(m).cx, 1e-12, page + ": a drag over a control does not pan");
                    Assert.AreEqual(wo.hx, WindowOf(m).hx, 1e-12, page + ": the wheel over a control does not zoom");
                    Assert.AreEqual(s2, Seed(), page + ": a click over a control does not pick");
                } finally { ShellPointer.Probe = probe; }
            } finally {
                GestureInputSource.Current = null;
            }
        }

        [UnityTest]
        public IEnumerator MouseOnTheGpuPage() { yield return MouseOnPage("Gpu2D"); }

        [UnityTest]
        public IEnumerator MouseOnTheCpuPage() { yield return MouseOnPage("Cpu2D"); }

        [Test]
        public void HelpListsTheMouseOfTheShell() {
            var topics = AppType("YAFE.UI.HelpTopics");
            foreach (var page in new[] { "Cpu2D", "Gpu2D" }) {
                var sections = (IEnumerable)topics.GetMethod("Sections").Invoke(null, new[] { Page(page), false, true });
                var keys = new List<string>();
                foreach (var s in sections) {
                    if ((string)Get(s, "title") != "Mouse and trackpad") continue;
                    foreach (var r in (IEnumerable)Get(s, "rows")) keys.Add((string)Get(r, "keys"));
                }
                foreach (var k in new[] { "Drag", "Wheel", "Pinch", "Click", "Hold and drag", "Middle drag" })
                    CollectionAssert.Contains(keys, k, page + ": the shell help has the mouse row " + k);
                var old = (IEnumerable)topics.GetMethod("Sections").Invoke(null, new[] { Page(page), false, false });
                bool middle = false;
                foreach (var s in old) if ((string)Get(s, "title") == "Mouse") foreach (var r in (IEnumerable)Get(s, "rows")) middle |= (string)Get(r, "keys") == "Middle drag";
                Assert.IsTrue(middle, page + ": the old help keeps its mouse section");
            }
        }
    }
}
