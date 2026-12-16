using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;
using YAFE.Input;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Orbit drawing of the Julia views (YAFE.Input.OrbitMath): the images of z0 under the map of each family, where
    /// the orbit stops, and the view geometry (view fractions, segment clipping).
    /// </summary>
    public class OrbitMathTests {

        static double[] xs = new double[OrbitMath.MaxImages + 1], ys = new double[OrbitMath.MaxImages + 1];

        [Test]
        public void FormulaFromName_KnowsTheCpuAndGpuFamilyNames() {
            Assert.AreEqual(OrbitFormula.Polynomial, OrbitMath.FormulaFromName("Polynomial"));
            Assert.AreEqual(OrbitFormula.BurningShip, OrbitMath.FormulaFromName("Burning Ship"));
            Assert.AreEqual(OrbitFormula.Tricorn, OrbitMath.FormulaFromName("Tricorn (Mandelbar)"));
            Assert.AreEqual(OrbitFormula.Celtic, OrbitMath.FormulaFromName("Celtic"));
            Assert.AreEqual(OrbitFormula.Phoenix, OrbitMath.FormulaFromName("Phoenix"));
            Assert.AreEqual(OrbitFormula.Newton, OrbitMath.FormulaFromName("Newton"));
            Assert.AreEqual(OrbitFormula.Polynomial, OrbitMath.FormulaFromName(null));
            Assert.AreEqual(OrbitFormula.Polynomial, OrbitMath.FormulaFromName("Unknown"));
        }

        [Test]
        public void EscapeTimeFamilies_MatchTheCpuKernelStep() {
            string[] names = FractalKernel.FamilyNames;
            foreach (string name in names) {
                for (int degree = 2; degree <= 5; degree++) {
                    double cx = -0.12, cy = 0.74, zx = 0.21, zy = -0.33;
                    int n = OrbitMath.Orbit(OrbitMath.FormulaFromName(name), degree, zx, zy, cx, cy, 0, 0, 20, xs, ys);
                    Assert.Greater(n, 1, name + " d" + degree);
                    double x = zx, y = zy;
                    for (int k = 1; k < n; k++) {
                        FractalKernel.Step(FractalKernel.FamilyFromName(name), degree, ref x, ref y, cx, cy);
                        Assert.AreEqual(x, xs[k], 1e-12, name + " d" + degree + " image " + k + " re");
                        Assert.AreEqual(y, ys[k], 1e-12, name + " d" + degree + " image " + k + " im");
                    }
                }
            }
        }

        [Test]
        public void Orbit_StartsAtZ0_AndHasTheAskedNumberOfImagesInsideTheSet() {
            // c = 0, |z0| < 1: the orbit z^2 stays inside the unit disc.
            int n = OrbitMath.Orbit(OrbitFormula.Polynomial, 2, 0.5, 0.25, 0, 0, 0, 0, 7, xs, ys);
            Assert.AreEqual(8, n);
            Assert.AreEqual(0.5, xs[0]);
            Assert.AreEqual(0.25, ys[0]);
            Assert.AreEqual(0.5 * 0.5 - 0.25 * 0.25, xs[1], 1e-15);
            Assert.AreEqual(2 * 0.5 * 0.25, ys[1], 1e-15);
        }

        [Test]
        public void Orbit_StopsAfterTheFirstImageOutsideRadiusTwo() {
            // z0 = 1.5, c = 0: 2.25 is outside |z| <= 2 and is the last point.
            int n = OrbitMath.Orbit(OrbitFormula.Polynomial, 2, 1.5, 0, 0, 0, 0, 0, 10, xs, ys);
            Assert.AreEqual(2, n);
            Assert.AreEqual(2.25, xs[1], 1e-15);
        }

        [Test]
        public void Orbit_RespectsTheArrayLength_AndZeroImages() {
            var sx = new double[4];
            var sy = new double[4];
            Assert.AreEqual(4, OrbitMath.Orbit(OrbitFormula.Polynomial, 2, 0.1, 0.1, 0, 0, 0, 0, 50, sx, sy));
            Assert.AreEqual(1, OrbitMath.Orbit(OrbitFormula.Polynomial, 2, 0.1, 0.1, 0, 0, 0, 0, 0, sx, sy));
            Assert.AreEqual(0, OrbitMath.Orbit(OrbitFormula.Polynomial, 2, 0.1, 0.1, 0, 0, 0, 0, 5, new double[0], sy));
        }

        [Test]
        public void Phoenix_UsesThePreviousPoint() {
            double cx = 0.56667, cy = 0, px = -0.5, py = 0;
            int n = OrbitMath.Orbit(OrbitFormula.Phoenix, 2, 0.1, 0.2, cx, cy, px, py, 5, xs, ys);
            Assert.Greater(n, 3);
            // z1 = z0^2 + c + p * 0; z2 = z1^2 + c + p * z0.
            double z1x = 0.1 * 0.1 - 0.2 * 0.2 + cx, z1y = 2 * 0.1 * 0.2 + cy;
            Assert.AreEqual(z1x, xs[1], 1e-15);
            Assert.AreEqual(z1y, ys[1], 1e-15);
            double z2x = z1x * z1x - z1y * z1y + cx + px * 0.1, z2y = 2 * z1x * z1y + cy + px * 0.2;
            Assert.AreEqual(z2x, xs[2], 1e-14);
            Assert.AreEqual(z2y, ys[2], 1e-14);
        }

        [Test]
        public void Newton_ConvergesToARootOfZCubedMinusOne_AndStopsThere() {
            int n = OrbitMath.Orbit(OrbitFormula.Newton, 3, 1.3, 0.2, 0, 0, 0, 0, OrbitMath.MaxImages, xs, ys);
            Assert.Less(n, OrbitMath.MaxImages + 1, "the orbit stops on the root");
            Assert.AreEqual(1.0, xs[n - 1], 1e-4);
            Assert.AreEqual(0.0, ys[n - 1], 1e-4);
            // The critical point z = 0 has no Newton step: the orbit is z0 only.
            Assert.AreEqual(1, OrbitMath.Orbit(OrbitFormula.Newton, 3, 0, 0, 0, 0, 0, 0, 10, xs, ys));
        }

        [Test]
        public void ToView_IsTheInverseOfViewWindowToComplex() {
            var w = new ViewWindow(-0.5, 0.25, 1.5, 0.75);
            OrbitMath.ToView(w, w.ToComplexX(0.3), w.ToComplexY(0.8), out double u, out double v);
            Assert.AreEqual(0.3, u, 1e-12);
            Assert.AreEqual(0.8, v, 1e-12);
        }

        [Test]
        public void ClipSegment_KeepsTheInsidePart() {
            double ax = -1, ay = 0.5, bx = 2, by = 0.5;
            Assert.IsTrue(OrbitMath.ClipSegment(ref ax, ref ay, ref bx, ref by, 0, 0, 1, 1));
            Assert.AreEqual(0.0, ax, 1e-12);
            Assert.AreEqual(1.0, bx, 1e-12);
            Assert.AreEqual(0.5, ay, 1e-12);

            double cx = 0.2, cy = 0.2, dx = 0.4, dy = 0.6;
            Assert.IsTrue(OrbitMath.ClipSegment(ref cx, ref cy, ref dx, ref dy, 0, 0, 1, 1));
            Assert.AreEqual(0.2, cx, 1e-12);
            Assert.AreEqual(0.6, dy, 1e-12);

            double ex = 2, ey = 2, fx = 3, fy = 5;
            Assert.IsFalse(OrbitMath.ClipSegment(ref ex, ref ey, ref fx, ref fy, 0, 0, 1, 1));
            // Far away points (an escaped image at deep zoom) clip to finite values.
            double gx = 0.5, gy = 0.5, hx = 1e300, hy = -1e300;
            Assert.IsTrue(OrbitMath.ClipSegment(ref gx, ref gy, ref hx, ref hy, 0, 0, 1, 1));
            Assert.That(hx, Is.InRange(0.0, 1.0));
            Assert.That(hy, Is.InRange(0.0, 1.0));
        }

        [Test]
        public void StepColour_IsWhiteAtZ0_YellowFirst_BlueLast() {
            Assert.AreEqual(Color.white, OrbitMath.StepColour(0, 10));
            Color first = OrbitMath.StepColour(1, 10), last = OrbitMath.StepColour(10, 10);
            Assert.Greater(first.r, 0.9f); Assert.Greater(first.g, 0.8f); Assert.Less(first.b, 0.3f);
            Assert.Less(last.r, 0.4f); Assert.Greater(last.b, 0.9f);
            // Every image has another colour than the next one.
            for (int k = 1; k < 10; k++) Assert.AreNotEqual(OrbitMath.StepColour(k, 10), OrbitMath.StepColour(k + 1, 10), "image " + k);
            Assert.AreEqual(OrbitMath.StepColour(1, 1), first, "one image: yellow");
        }

        [Test]
        public void PickLabels_KeepsOrderSpacingAreaAndMaximum() {
            var pts = new List<Vector2> { new Vector2(0, 0), new Vector2(5, 0), new Vector2(30, 0), new Vector2(500, 0), new Vector2(60, 0), new Vector2(31, 2) };
            var picked = new List<int>();
            OrbitMath.PickLabels(pts, new Rect(-10, -10, 200, 200), 18f, 40, picked);
            CollectionAssert.AreEqual(new[] { 0, 2, 4 }, picked, "5 is too near 0, 500 is outside, (31, 2) is too near 30");
            OrbitMath.PickLabels(pts, new Rect(-10, -10, 200, 200), 18f, 2, picked);
            CollectionAssert.AreEqual(new[] { 0, 2 }, picked, "at most 2");
        }

        [Test]
        public void ClampImages_KeepsTheRange() {
            Assert.AreEqual(OrbitMath.MinImages, OrbitMath.ClampImages(0));
            Assert.AreEqual(OrbitMath.MaxImages, OrbitMath.ClampImages(1000));
            Assert.AreEqual(12, OrbitMath.ClampImages(12));
        }
    }
}
