using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    public class LineRasterTests {

        private static List<(int x, int y)> Collect(double x0, double y0, double x1, double y1, int w = 750, int h = 750) {
            var pts = new List<(int, int)>();
            LineRaster.Draw(x0, y0, x1, y1, w, h, (x, y) => pts.Add((x, y)));
            return pts;
        }

        [Test]
        public void HorizontalSegment_PlotsEveryPixelOnce() {
            var pts = Collect(10, 20, 30, 20);
            Assert.AreEqual(21, pts.Count);
            for (int k = 0; k < pts.Count; k++) {
                Assert.AreEqual((10 + k, 20), pts[k]);
            }
        }

        [Test]
        public void DiagonalSegment_IsContinuous() {
            var pts = Collect(0, 0, 99, 49, 100, 100);
            Assert.AreEqual(100, pts.Count);
            for (int k = 1; k < pts.Count; k++) {
                Assert.LessOrEqual(Math.Abs(pts[k].x - pts[k - 1].x), 1);
                Assert.LessOrEqual(Math.Abs(pts[k].y - pts[k - 1].y), 1);
            }
        }

        [Test]
        public void HugeSegment_FinishesQuickly_AndStaysInsideTexture() {
            // Regression: the old float-step DrawLine looped forever once the segment was ~3.4e7 px long
            // (Julia zoom below ~1e-6 with the orbit overlay).
            Stopwatch w = Stopwatch.StartNew();
            var pts = Collect(375, 375, 4e9, -3e9);
            var far = Collect(-1e12, 375.5, 1e12, 375.5);
            w.Stop();
            Assert.Less(w.ElapsedMilliseconds, 1000);
            Assert.Greater(pts.Count, 0);
            Assert.LessOrEqual(pts.Count, 2 * 750);
            Assert.AreEqual(750, far.Count);   // crosses the full width once
            foreach (var p in pts) {
                Assert.That(p.x, Is.InRange(0, 749));
                Assert.That(p.y, Is.InRange(0, 749));
            }
        }

        [Test]
        public void SegmentOutsideTexture_PlotsNothing() {
            Assert.AreEqual(0, Collect(-100, -100, -10, 800).Count);
            Assert.AreEqual(0, Collect(800, 10, 2000, 700).Count);
        }

        [Test]
        public void NonFiniteEndpoint_PlotsNothing() {
            Assert.AreEqual(0, Collect(10, 10, double.NaN, 10).Count);
            Assert.AreEqual(0, Collect(10, 10, double.PositiveInfinity, 10).Count);
        }

        [Test]
        public void SinglePointSegment_PlotsOnePixel() {
            Assert.AreEqual(1, Collect(5.5, 6.5, 5.5, 6.5).Count);
        }
    }
}
