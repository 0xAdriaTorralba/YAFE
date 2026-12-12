using NUnit.Framework;
using UnityEngine;
using YAFE.Input;

namespace YAFE.Tests.UI {
    public class GestureMathTests {

        [Test]
        public void PinchFactor_ApartIsZoomIn() {
            float f = GestureMath.PinchFactor(new Vector2(100, 100), new Vector2(200, 100), new Vector2(50, 100), new Vector2(250, 100));
            Assert.AreEqual(2f, f, 1e-5f);
        }

        [Test]
        public void PinchFactor_TooCloseIsNeutral() {
            Assert.AreEqual(1f, GestureMath.PinchFactor(Vector2.zero, new Vector2(2, 0), Vector2.zero, new Vector2(200, 0)));
        }

        [Test]
        public void Midpoint_IsPinchPivot() {
            Assert.AreEqual(new Vector2(150, 75), GestureMath.Midpoint(new Vector2(100, 50), new Vector2(200, 100)));
        }

        [Test]
        public void Twist_CounterClockwisePositive() {
            float a = GestureMath.TwistDegrees(Vector2.zero, new Vector2(100, 0), Vector2.zero, new Vector2(0, 100));
            Assert.AreEqual(90f, a, 1e-3f);
        }

        [Test]
        public void ZoomAbout_KeepsPivotPointFixed() {
            var w = new ViewWindow(-0.5, 0.0, 2.0, 2.0);
            double u = 0.8, v = 0.3;
            double before = w.ToComplexX(u), beforeY = w.ToComplexY(v);
            var z = GestureMath.ZoomAbout(w, 4.0, u, v);
            Assert.AreEqual(0.5, z.hx, 1e-12);
            Assert.AreEqual(0.5, z.hy, 1e-12);
            Assert.AreEqual(before, z.ToComplexX(u), 1e-12);
            Assert.AreEqual(beforeY, z.ToComplexY(v), 1e-12);
        }

        [Test]
        public void ZoomAbout_CentrePivotKeepsCentre() {
            var w = new ViewWindow(0.3, -0.2, 1.0, 1.0);
            var z = GestureMath.ZoomAbout(w, 2.0, 0.5, 0.5);
            Assert.AreEqual(0.3, z.cx, 1e-12);
            Assert.AreEqual(-0.2, z.cy, 1e-12);
        }

        [Test]
        public void PanBy_ContentFollowsFinger() {
            var w = new ViewWindow(0, 0, 1, 1);
            double cUnderFinger = w.ToComplexX(0.25);
            var p = GestureMath.PanBy(w, 0.25, 0.0); // finger moves from u=0.25 to u=0.5
            Assert.AreEqual(cUnderFinger, p.ToComplexX(0.5), 1e-12);
        }

        [Test]
        public void PreviewTransform_MatchesZoomAndPan() {
            var rendered = new ViewWindow(0, 0, 2, 2);
            var target = GestureMath.ZoomAbout(rendered, 2.0, 0.75, 0.5);
            GestureMath.PreviewTransform(rendered, target, out float scale, out Vector2 offset);
            Assert.AreEqual(2f, scale, 1e-5f);
            // the rendered pixel at u=0.75 must appear at u=0.75 after the transform:
            // u' = scale * (u - 0.5) + 0.5 + offset
            float u = 0.75f;
            float shown = scale * (u - 0.5f) + 0.5f + offset.x;
            Assert.AreEqual(0.75f, shown, 1e-5f);
        }

        [Test]
        public void Tap_AndDoubleTap() {
            Assert.IsTrue(GestureMath.IsTap(0.1f, 5f));
            Assert.IsFalse(GestureMath.IsTap(0.6f, 5f));
            Assert.IsFalse(GestureMath.IsTap(0.1f, 60f));
            Assert.IsTrue(GestureMath.IsDoubleTap(1.0f, new Vector2(10, 10), 1.2f, new Vector2(20, 15)));
            Assert.IsFalse(GestureMath.IsDoubleTap(1.0f, new Vector2(10, 10), 1.6f, new Vector2(10, 10)));
            Assert.IsFalse(GestureMath.IsDoubleTap(1.0f, new Vector2(10, 10), 1.1f, new Vector2(200, 10)));
            Assert.IsFalse(GestureMath.IsDoubleTap(-1f, Vector2.zero, 1.1f, Vector2.zero));
        }

        [Test]
        public void WheelFactor_PositiveZoomsIn() {
            Assert.Greater(GestureMath.WheelFactor(1f), 1f);
            Assert.Less(GestureMath.WheelFactor(-1f), 1f);
            Assert.AreEqual(1f, GestureMath.WheelFactor(0f));
        }

        // ---- CPU preview: the view geometry stays fixed, the preview image moves inside it ----

        // The preview must show, at every base view position, the complex point of the target window.
        static void AssertPreviewMatchesTarget(ViewWindow start, ViewWindow target) {
            GestureMath.PreviewTransform(start, target, out float k, out Vector2 off);
            foreach (var b in new[] { new Vector2(0.1f, 0.2f), new Vector2(0.5f, 0.5f), new Vector2(0.9f, 0.7f) }) {
                Vector2 p = GestureMath.PreviewUV(b, k, off);
                double tol = 1e-5 * target.hx * 4.0;
                Assert.AreEqual(target.ToComplexX(b.x), start.ToComplexX(p.x), tol);
                Assert.AreEqual(target.ToComplexY(b.y), start.ToComplexY(p.y), tol);
            }
        }

        [Test]
        public void Preview_PinchThenMove_ImageFollowsTheFinger() {
            var start = new ViewWindow(-0.5, 0.0, 1.5, 1.5);
            var zoomed = GestureMath.ZoomAbout(start, 2.0, 0.5, 0.5);
            // Finger moves 0.1 view widths: UV comes from the fixed geometry, so du = 0.1 at any zoom.
            var moved = GestureMath.PanBy(zoomed, 0.1, 0.0);
            GestureMath.PreviewTransform(start, zoomed, out float k1, out Vector2 o1);
            GestureMath.PreviewTransform(start, moved, out float k2, out Vector2 o2);
            Assert.AreEqual(2f, k2, 1e-5f);
            Assert.AreEqual(0.1f, o2.x - o1.x, 1e-5f, "image must move 1:1 with the finger, not at 1/k");
            AssertPreviewMatchesTarget(start, moved);
        }

        [Test]
        public void Preview_PanThenPinch_PivotStaysUnderTheFingers() {
            var start = new ViewWindow(0.0, 0.0, 2.0, 2.0);
            var panned = GestureMath.PanBy(start, 0.3, 0.0);
            var pinched = GestureMath.ZoomAbout(panned, 3.0, 0.7, 0.4);
            // The complex point under the pinch centre does not move.
            Assert.AreEqual(panned.ToComplexX(0.7), pinched.ToComplexX(0.7), 1e-12);
            Assert.AreEqual(panned.ToComplexY(0.4), pinched.ToComplexY(0.4), 1e-12);
            AssertPreviewMatchesTarget(start, pinched);
        }

        [Test]
        public void Preview_WheelMoveWheel_ZoomsAboutThePointer() {
            var start = new ViewWindow(-0.75, 0.1, 1.2, 1.2);
            var w1 = GestureMath.ZoomAbout(start, GestureMath.WheelFactor(3f), 0.2, 0.8);
            var w2 = GestureMath.ZoomAbout(w1, GestureMath.WheelFactor(4f), 0.6, 0.3);
            Assert.AreEqual(w1.ToComplexX(0.6), w2.ToComplexX(0.6), 1e-12);
            AssertPreviewMatchesTarget(start, w2);
        }

        [Test]
        public void PreviewUV_IdentityWithoutChange() {
            var b = new Vector2(0.3f, 0.6f);
            Assert.AreEqual(b, GestureMath.PreviewUV(b, 1f, Vector2.zero));
        }

        // ---- limits and thresholds ----

        [Test]
        public void ClampWindow_KeepsZoomAndPanLimits() {
            var deep = GestureMath.ClampWindow(new ViewWindow(0.3, -0.2, 1e-9, 2e-9), 5e-6, 2.0, 2.0);
            Assert.AreEqual(5e-6, deep.hx, 1e-18);
            Assert.AreEqual(1e-5, deep.hy, 1e-18, "aspect ratio is kept");
            var wide = GestureMath.ClampWindow(new ViewWindow(5.0, -9.0, 10.0, 10.0), 5e-6, 2.0, 2.0);
            Assert.AreEqual(2.0, wide.hx, 1e-12);
            Assert.AreEqual(2.0, wide.cx, 1e-12);
            Assert.AreEqual(-2.0, wide.cy, 1e-12);
            var inside = new ViewWindow(0.1, 0.2, 0.5, 0.5);
            Assert.IsFalse(GestureMath.WindowChanged(inside, GestureMath.ClampWindow(inside, 5e-6, 2.0, 2.0)));
        }

        [Test]
        public void WindowChanged_IgnoresNoMove() {
            var w = new ViewWindow(-0.5, 0.0, 1e-8, 1e-8);
            Assert.IsFalse(GestureMath.WindowChanged(w, w));
            Assert.IsTrue(GestureMath.WindowChanged(w, GestureMath.PanBy(w, 0.01, 0.0)));
            Assert.IsTrue(GestureMath.WindowChanged(w, GestureMath.ZoomAbout(w, 1.01, 0.5, 0.5)));
        }

        [TestCase(0f, 1f)]
        [TestCase(96f, 1f)]
        [TestCase(160f, 1f)]
        [TestCase(326f, 2.0375f)]
        [TestCase(2000f, 4f)]
        public void DpiScale_ScalesThresholdsOnDenseScreens(float dpi, float expected) {
            Assert.AreEqual(expected, GestureMath.DpiScale(dpi), 1e-4f);
        }

        [Test]
        public void PinchFactor_UsesScaledMinimumDistance() {
            // 12 px apart: a pinch at 1x, too close at 2x (min 16 px).
            Assert.AreNotEqual(1f, GestureMath.PinchFactor(Vector2.zero, new Vector2(12, 0), Vector2.zero, new Vector2(24, 0), 8f));
            Assert.AreEqual(1f, GestureMath.PinchFactor(Vector2.zero, new Vector2(12, 0), Vector2.zero, new Vector2(24, 0), 16f));
        }

        [Test]
        public void StartsThisFrame_AcceptsAFingerThatArrivesWithoutBegan() {
            Assert.IsTrue(GestureMath.StartsThisFrame(TouchPhase.Began, false, false));
            Assert.IsTrue(GestureMath.StartsThisFrame(TouchPhase.Began, true, true));
            // Unity 6000.7 WebGL: second finger of a two-finger touchstart, first seen as Moved.
            Assert.IsTrue(GestureMath.StartsThisFrame(TouchPhase.Moved, false, true));
            Assert.IsTrue(GestureMath.StartsThisFrame(TouchPhase.Stationary, false, true));
            // A lone finger that began elsewhere is not taken over.
            Assert.IsFalse(GestureMath.StartsThisFrame(TouchPhase.Moved, false, false));
            Assert.IsFalse(GestureMath.StartsThisFrame(TouchPhase.Moved, true, true));
            Assert.IsFalse(GestureMath.StartsThisFrame(TouchPhase.Stationary, true, true));
            Assert.IsFalse(GestureMath.StartsThisFrame(TouchPhase.Ended, false, true));
            Assert.IsFalse(GestureMath.StartsThisFrame(TouchPhase.Canceled, false, true));
        }
    }
}
