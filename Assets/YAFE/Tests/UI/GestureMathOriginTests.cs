using System;
using NUnit.Framework;
using UnityEngine;
using YAFE.Input;
using YAFE.Numerics;

namespace YAFE.Tests.UI {

    // Deep views: a window with an origin of many digits (docs/deep-zoom/DESIGN.md, section 8).
    public class GestureMathOriginTests {

        // The Seahorse point of the deep zoom bar: 45 digits.
        const string X = "-0.776610592599701856564039502552994749328170321";
        const string Y = "0.134608961675028166056737270233057809541187496";

        static DeepNumber D(string text) {
            Assert.IsTrue(DeepNumber.TryParse(text, out DeepNumber d), text);
            return d;
        }

        static ViewWindow Deep(double half, double cx = 0.0, double cy = 0.0) {
            return new ViewWindow(D(X), D(Y), cx, cy, half, half);
        }

        // a - b as a double.
        static double Diff(DeepNumber a, DeepNumber b) { return a.Subtract(b).ToDouble(); }

        // The point of the plane at the view coordinate u, with all its digits.
        static DeepNumber PointX(ViewWindow w, double u) { return w.DeepCentreX.Add(w.hx * (2.0 * u - 1.0)); }
        static DeepNumber PointY(ViewWindow w, double v) { return w.DeepCentreY.Add(w.hy * (2.0 * v - 1.0)); }

        [Test]
        public void Window_WithoutAnOrigin_IsAsBefore() {
            var w = new ViewWindow(0.3, -0.2, 1.0, 0.5);
            Assert.IsFalse(w.HasOrigin);
            Assert.AreEqual(0.3, w.CentreX);
            Assert.AreEqual(-0.2, w.CentreY);
            Assert.AreEqual(0.3, w.DeepCentreX.ToDouble());
            Assert.AreEqual(-0.2, w.DeepCentreY.ToDouble());
            Assert.AreEqual(0.3 + 1.0 * 0.5, w.ToComplexX(0.75));
            Assert.AreEqual(-0.2 - 0.5 * 0.5, w.ToComplexY(0.25));
        }

        [Test]
        public void Window_WithAnOrigin_HasTheCentreWithAllTheDigits() {
            var w = Deep(5e-31, 3e-31, -2e-31);
            Assert.IsTrue(w.HasOrigin);
            Assert.AreEqual(3e-31, Diff(w.DeepCentreX, D(X)), 1e-45);
            Assert.AreEqual(-2e-31, Diff(w.DeepCentreY, D(Y)), 1e-45);
            // As a double the centre is the origin: the offset is below the digits of a double.
            Assert.AreEqual(D(X).ToDouble(), w.CentreX);
            Assert.AreEqual(D(Y).ToDouble(), w.CentreY);
            Assert.AreEqual(D(X).ToDouble(), w.ToComplexX(0.9));
            // One part of the origin can be null (0).
            var half = new ViewWindow(D(X), null, 0.0, 0.25, 1e-20, 1e-20);
            Assert.IsTrue(half.HasOrigin);
            Assert.AreEqual(0.25, half.CentreY);
            Assert.AreEqual(0.25, half.DeepCentreY.ToDouble());
        }

        [Test]
        public void ZoomAbout_KeepsTheOriginAndThePivot_AtDepth() {
            var w = Deep(5e-31, 1e-31, -1e-31);
            double u = 0.8, v = 0.3;
            var z = GestureMath.ZoomAbout(w, 4.0, u, v);
            Assert.AreSame(w.ox, z.ox);
            Assert.AreSame(w.oy, z.oy);
            Assert.AreEqual(1.25e-31, z.hx, 1e-45);
            Assert.AreEqual(1.25e-31, z.hy, 1e-45);
            Assert.AreEqual(0.0, Diff(PointX(z, u), PointX(w, u)), 1e-44);
            Assert.AreEqual(0.0, Diff(PointY(z, v), PointY(w, v)), 1e-44);
        }

        [Test]
        public void PanBy_KeepsTheOrigin_AndMovesTheOffset() {
            var w = Deep(5e-31);
            var p = GestureMath.PanBy(w, 0.25, -0.5);
            Assert.AreSame(w.ox, p.ox);
            Assert.AreSame(w.oy, p.oy);
            Assert.AreEqual(-2.5e-31, p.cx, 1e-45);
            Assert.AreEqual(5e-31, p.cy, 1e-45);
            // The point under the finger at u = 0.25 is at u = 0.5 after the drag.
            Assert.AreEqual(0.0, Diff(PointX(p, 0.5), PointX(w, 0.25)), 1e-44);
        }

        [Test]
        public void Anchor_GivesNoOriginToAViewThatADoubleHolds() {
            var wide = new ViewWindow(D(X), D(Y), 1e-4, -2e-4, 1e-3, 1e-3);
            var a = GestureMath.Anchor(wide);
            Assert.IsFalse(a.HasOrigin);
            Assert.AreEqual(D(X).Add(1e-4).ToDouble(), a.cx);
            Assert.AreEqual(D(Y).Add(-2e-4).ToDouble(), a.cy);
            Assert.AreEqual(1e-3, a.hx);

            var plain = new ViewWindow(0.3, -0.2, 1.0, 1.0);
            var b = GestureMath.Anchor(plain);
            Assert.IsFalse(b.HasOrigin);
            Assert.AreEqual(0.3, b.cx);
            Assert.AreEqual(-0.2, b.cy);

            // The limit: a half size of DeepHalfSize has no origin, a smaller one has.
            Assert.IsFalse(GestureMath.Anchor(new ViewWindow(0.3, -0.2, GestureMath.DeepHalfSize, GestureMath.DeepHalfSize)).HasOrigin);
            double below = GestureMath.DeepHalfSize * 0.999;
            Assert.IsTrue(GestureMath.Anchor(new ViewWindow(0.3, -0.2, below, below)).HasOrigin);
        }

        [Test]
        public void Anchor_GivesAnOriginToADeepView() {
            var w = new ViewWindow(-0.75, 0.1, 1e-12, 2e-12);
            var a = GestureMath.Anchor(w);
            Assert.IsTrue(a.HasOrigin);
            Assert.AreEqual(0.0, a.cx);
            Assert.AreEqual(0.0, a.cy);
            Assert.AreEqual(-0.75, a.ox.ToDouble());
            Assert.AreEqual(0.1, a.oy.ToDouble());
            Assert.AreEqual(1e-12, a.hx);
            Assert.AreEqual(2e-12, a.hy);
        }

        [Test]
        public void Anchor_KeepsAnOriginThatIsNear() {
            var w = Deep(5e-31, 1000 * 5e-31, -2000 * 5e-31);
            var a = GestureMath.Anchor(w);
            Assert.AreSame(w.ox, a.ox);
            Assert.AreSame(w.oy, a.oy);
            Assert.AreEqual(w.cx, a.cx);
            Assert.AreEqual(w.cy, a.cy);
        }

        [Test]
        public void Anchor_MovesAnOriginThatIsFar() {
            var w = Deep(5e-31, 5000 * 5e-31, 1e-31);
            var a = GestureMath.Anchor(w);
            Assert.AreEqual(0.0, a.cx);
            Assert.AreEqual(0.0, a.cy);
            Assert.IsTrue(a.DeepCentreX == w.DeepCentreX, "the window is at the same place");
            Assert.IsTrue(a.DeepCentreY == w.DeepCentreY);
            Assert.AreEqual(5000 * 5e-31, Diff(a.ox, D(X)), 1e-40);
            Assert.AreEqual(5e-31, a.hx);
            // The window is in order now: the next call keeps the origin.
            var again = GestureMath.Anchor(a);
            Assert.AreSame(a.ox, again.ox);
            Assert.AreSame(a.oy, again.oy);
        }

        [Test]
        public void Anchor_LeavesAWindowWithBadNumbers() {
            var w = new ViewWindow(double.NaN, 0.0, 1e-20, 1e-20);
            var a = GestureMath.Anchor(w);
            Assert.IsFalse(a.HasOrigin);
            Assert.IsTrue(double.IsNaN(a.cx));
            w = new ViewWindow(0.0, double.PositiveInfinity, 1e-20, 1e-20);
            Assert.IsFalse(GestureMath.Anchor(w).HasOrigin);
            // An offset outside the range of the numbers with many digits (2^32).
            w = new ViewWindow(1e12, 0.0, 1e-20, 1e-20);
            Assert.IsFalse(GestureMath.Anchor(w).HasOrigin);
            w = Deep(1e-20, -1e12, double.NaN);
            a = GestureMath.Anchor(w);
            Assert.AreSame(w.ox, a.ox);
            Assert.AreEqual(-1e12, a.cx);
        }

        // A window with an origin and an offset that is not a number, or a very large one: no error. The values
        // as doubles are what a sum of doubles gives.
        [Test]
        public void Window_WithAnOriginAndBadNumbers_GivesDoublesWithoutAnError() {
            var w = Deep(1e-20, double.NaN, double.PositiveInfinity);
            Assert.IsTrue(double.IsNaN(w.CentreX));
            Assert.IsTrue(double.IsPositiveInfinity(w.CentreY));
            Assert.IsTrue(double.IsNaN(w.ToComplexX(0.5)));
            w = Deep(1e-20, 1e12, -1e12);
            Assert.AreEqual(1e12, w.CentreX, 1.0);
            Assert.AreEqual(-1e12, w.ToComplexY(0.5), 1.0);
            w = Deep(double.NaN);
            Assert.IsTrue(double.IsNaN(w.ToComplexX(0.25)));
            Assert.AreEqual(D(X).ToDouble(), w.CentreX);
        }

        // A long zoom about a point that is not the centre, from the start view to a view 1e-30 wide. In each
        // step the point under the pivot must stay at its place to a small fraction of the view: 1e-6 while a
        // double holds the centre (its last digit), 1e-9 after that (with doubles only, the point moves by the
        // size of the view at about 1e-16).
        [Test]
        public void LongZoom_FromTheStartViewToDepth_KeepsThePivotInEachStep() {
            double u = 0.7, v = 0.4;
            var w = new ViewWindow(-0.75, 0.1, 1.0, 1.0);
            for (int i = 0; i < 105; i++) {
                var z = GestureMath.Anchor(GestureMath.ZoomAbout(w, 2.0, u, v));
                double tolerance = (w.HasOrigin ? 1e-9 : 1e-6) * z.hx;
                Assert.LessOrEqual(Math.Abs(Diff(PointX(z, u), PointX(w, u))), tolerance, "x, step " + i + ", half size " + z.hx);
                Assert.LessOrEqual(Math.Abs(Diff(PointY(z, v), PointY(w, v))), tolerance, "y, step " + i + ", half size " + z.hx);
                Assert.AreEqual(z.hx < GestureMath.DeepHalfSize, z.HasOrigin, "origin at half size " + z.hx);
                if (z.HasOrigin) {
                    Assert.LessOrEqual(Math.Abs(z.cx), GestureMath.MaxOffsetInHalfSizes * z.hx, "offset, step " + i);
                    Assert.LessOrEqual(Math.Abs(z.cy), GestureMath.MaxOffsetInHalfSizes * z.hy, "offset, step " + i);
                }
                w = z;
            }
            Assert.Less(w.hx, 1e-30);
            Assert.IsTrue(w.HasOrigin);
        }

        // The way back: the window loses its origin above the deep size, and the view does not jump.
        [Test]
        public void LongZoomOut_FromDepth_GivesAWindowWithoutAnOrigin() {
            double u = 0.2, v = 0.9;
            var w = Deep(5e-31, 1e-31, -3e-31);
            for (int i = 0; i < 105; i++) {
                var z = GestureMath.Anchor(GestureMath.ZoomAbout(w, 0.5, u, v));
                double tolerance = (z.HasOrigin ? 1e-9 : 1e-6) * z.hx;
                Assert.LessOrEqual(Math.Abs(Diff(PointX(z, u), PointX(w, u))), tolerance, "x, step " + i + ", half size " + z.hx);
                Assert.LessOrEqual(Math.Abs(Diff(PointY(z, v), PointY(w, v))), tolerance, "y, step " + i + ", half size " + z.hx);
                w = z;
            }
            Assert.Greater(w.hx, 1.0);
            Assert.IsFalse(w.HasOrigin);
        }

        [Test]
        public void Rebase_KeepsThePlaceOfTheWindow() {
            var w = Deep(5e-31, 1e-31, 4e-31);
            DeepNumber other = D(X).Add(7e-31);
            var r = GestureMath.Rebase(w, other, w.oy);
            Assert.AreSame(other, r.ox);
            Assert.AreSame(w.oy, r.oy);
            Assert.AreEqual(-6e-31, r.cx, 1e-44);
            Assert.AreEqual(w.cy, r.cy, "the same origin: the offset does not change");
            Assert.AreEqual(0.0, Diff(r.DeepCentreX, w.DeepCentreX), 1e-44);
            Assert.AreEqual(w.hx, r.hx);

            // No origin: the offset becomes the centre, rounded to a double.
            var plain = GestureMath.Rebase(w, null, null);
            Assert.IsFalse(plain.HasOrigin);
            Assert.AreEqual(D(X).ToDouble(), plain.cx, 1e-15);
            Assert.AreEqual(D(Y).ToDouble(), plain.cy, 1e-15);
        }

        [Test]
        public void WindowChanged_AndPreviewTransform_CompareWindowsWithOtherOrigins() {
            var a = Deep(5e-31, 1e-31, 4e-31);
            var b = GestureMath.Rebase(a, D(X).Add(7e-31), D(Y).Add(-3e-31));
            Assert.IsFalse(GestureMath.WindowChanged(a, b), "the same window with another origin");
            GestureMath.PreviewTransform(a, b, out float scale, out Vector2 offset);
            Assert.AreEqual(1f, scale, 1e-6f);
            Assert.AreEqual(0f, offset.x, 1e-6f);
            Assert.AreEqual(0f, offset.y, 1e-6f);

            var moved = GestureMath.PanBy(b, 0.1, -0.2);
            Assert.IsTrue(GestureMath.WindowChanged(a, moved));
            GestureMath.PreviewTransform(a, moved, out scale, out offset);
            Assert.AreEqual(1f, scale, 1e-6f);
            Assert.AreEqual(0.1f, offset.x, 1e-5f, "the image moves with the finger");
            Assert.AreEqual(-0.2f, offset.y, 1e-5f);

            // A window with an origin and the same window without one (a view that a double holds).
            var wide = new ViewWindow(D(X), D(Y), 1e-4, 0.0, 1e-3, 1e-3);
            Assert.IsFalse(GestureMath.WindowChanged(wide, GestureMath.Anchor(wide)));
        }

        [Test]
        public void ClampWindow_KeepsTheOffsetOfADeepView() {
            var w = Deep(5e-31, 3e-31, -1e-31);
            var c = GestureMath.ClampWindow(w, 0.5e-32, 2.25, 2.0);
            Assert.AreSame(w.ox, c.ox);
            Assert.AreSame(w.oy, c.oy);
            Assert.AreEqual(w.cx, c.cx, "the offset keeps all its digits");
            Assert.AreEqual(w.cy, c.cy);
            Assert.AreEqual(w.hx, c.hx);

            // Below the smallest size: the two axes are scaled together.
            var tiny = GestureMath.ClampWindow(new ViewWindow(D(X), D(Y), 0.0, 0.0, 1e-40, 2e-40), 0.5e-32, 2.25, 2.0);
            Assert.AreEqual(0.5e-32, tiny.hx, 1e-46);
            Assert.AreEqual(1e-32, tiny.hy, 1e-46);

            // An origin outside the limit of the centre: the offset brings the centre back.
            var far = GestureMath.ClampWindow(new ViewWindow(D("2.5"), D("-3"), 0.0, 0.0, 1e-20, 1e-20), 0.5e-32, 2.25, 2.0);
            Assert.AreEqual(2.0, far.CentreX, 1e-15);
            Assert.AreEqual(-2.0, far.CentreY, 1e-15);
        }
    }
}
