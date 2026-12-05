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
    }
}
