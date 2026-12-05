using NUnit.Framework;
using UnityEngine;
using YAFE.UI;

namespace YAFE.Tests.UI {
    public class ResponsiveMathTests {

        [TestCase(390, 844, 0f, LayoutMode.Portrait)]
        [TestCase(820, 1180, 0f, LayoutMode.Portrait)]
        [TestCase(844, 390, 0f, LayoutMode.CompactLandscape)]
        [TestCase(1280, 720, 0f, LayoutMode.Landscape)]
        [TestCase(1920, 1080, 0f, LayoutMode.Landscape)]
        [TestCase(3440, 1440, 0f, LayoutMode.Landscape)]
        // Real iPhone 14 landscape: 2532x1170 px at 460 dpi is 407 pt high -> compact.
        [TestCase(2532, 1170, 460f, LayoutMode.CompactLandscape)]
        // iPad landscape 2360x1640 px at 264 dpi is ~994 pt high -> landscape.
        [TestCase(2360, 1640, 264f, LayoutMode.Landscape)]
        // Square window counts as landscape.
        [TestCase(1000, 1000, 0f, LayoutMode.Landscape)]
        public void Classify_AspectAndHeight(int w, int h, float dpi, LayoutMode expected) {
            Assert.AreEqual(expected, ResponsiveMath.Classify(w, h, dpi));
        }

        [Test]
        public void Density_DesktopAndUnknownIsOne() {
            Assert.AreEqual(1f, ResponsiveMath.Density(0f));
            Assert.AreEqual(1f, ResponsiveMath.Density(96f));
            Assert.AreEqual(2.875f, ResponsiveMath.Density(460f), 1e-4f);
            Assert.AreEqual(4f, ResponsiveMath.Density(2000f));
        }

        [Test]
        public void Match_WideScreenMatchesHeight_NarrowMatchesWidth() {
            var reference = ResponsiveMath.LandscapeReference;
            Assert.AreEqual(1f, ResponsiveMath.MatchFor(1920, 1080, reference)); // 16:9 wider than 16:10
            Assert.AreEqual(1f, ResponsiveMath.MatchFor(3440, 1440, reference));
            Assert.AreEqual(0f, ResponsiveMath.MatchFor(1024, 768, reference));  // 4:3 narrower
        }

        [Test]
        public void CanvasScalerFactor_EqualsReferenceFormula() {
            var reference = new Vector2(1920, 1200);
            Assert.AreEqual(0.9f, ResponsiveMath.CanvasScalerFactor(1920, 1080, reference, 1f), 1e-4f);
            Assert.AreEqual(1f, ResponsiveMath.CanvasScalerFactor(1920, 1080, reference, 0f), 1e-4f);
            // match 0.5 is the geometric mean
            Assert.AreEqual(Mathf.Sqrt(0.9f), ResponsiveMath.CanvasScalerFactor(1920, 1080, reference, 0.5f), 1e-4f);
        }

        [Test]
        public void ComputeScale_ReferenceAreaAlwaysFits() {
            Vector2[] sizes = {
                new Vector2(390, 844), new Vector2(844, 390), new Vector2(820, 1180),
                new Vector2(1280, 720), new Vector2(1920, 1080), new Vector2(3440, 1440), new Vector2(1024, 768)
            };
            foreach (var s in sizes) {
                var mode = ResponsiveMath.Classify(s.x, s.y, 0f);
                float scale = ResponsiveMath.ComputeScale(s.x, s.y, mode);
                Vector2 canvas = s / scale;
                Vector2 reference = ResponsiveMath.ReferenceFor(mode);
                Assert.GreaterOrEqual(canvas.x + 0.01f, reference.x, "width " + s);
                Assert.GreaterOrEqual(canvas.y + 0.01f, reference.y, "height " + s);
                // and one side matches the reference exactly
                Assert.IsTrue(Mathf.Abs(canvas.x - reference.x) < 0.5f || Mathf.Abs(canvas.y - reference.y) < 0.5f, "tight " + s);
            }
        }

        [Test]
        public void ComputeScale_PhonePortrait() {
            float s = ResponsiveMath.ComputeScale(390, 844, LayoutMode.Portrait);
            Assert.AreEqual(390f / 720f, s, 1e-4f);
        }

        [Test]
        public void MinTouchUnits_IsFortyFourPoints() {
            // 390 pt wide phone at 3x (1170 px, 460 dpi): scale = 1170/720 px per unit.
            float scale = ResponsiveMath.ComputeScale(1170, 2532, LayoutMode.Portrait);
            float units = ResponsiveMath.MinTouchUnits(scale, 460f, true);
            float points = units * scale / ResponsiveMath.Density(460f);
            Assert.AreEqual(44f, points, 1e-3f);
            Assert.AreEqual(0f, ResponsiveMath.MinTouchUnits(scale, 460f, false));
        }

        [Test]
        public void SafeAreaAnchors_NotchAndHomeIndicator() {
            ResponsiveMath.SafeAreaAnchors(new Rect(0, 34, 390, 763), 390, 844, out var min, out var max);
            Assert.AreEqual(0f, min.x, 1e-5f);
            Assert.AreEqual(34f / 844f, min.y, 1e-5f);
            Assert.AreEqual(1f, max.x, 1e-5f);
            Assert.AreEqual(797f / 844f, max.y, 1e-5f);
        }

        [Test]
        public void SafeAreaAnchors_LandscapeSideInsets() {
            ResponsiveMath.SafeAreaAnchors(new Rect(47, 21, 750, 369), 844, 390, out var min, out var max);
            Assert.AreEqual(47f / 844f, min.x, 1e-5f);
            Assert.AreEqual(797f / 844f, max.x, 1e-5f);
            Assert.AreEqual(21f / 390f, min.y, 1e-5f);
            Assert.AreEqual(1f, max.y, 1e-5f);
        }

        [Test]
        public void SafeAreaAnchors_InvalidOrOutsideIsClamped() {
            ResponsiveMath.SafeAreaAnchors(new Rect(-10, -10, 2000, 2000), 100, 100, out var min, out var max);
            Assert.AreEqual(Vector2.zero, min);
            Assert.AreEqual(Vector2.one, max);
            ResponsiveMath.SafeAreaAnchors(new Rect(0, 0, 0, 0), 100, 100, out min, out max);
            Assert.AreEqual(Vector2.zero, min);
            Assert.AreEqual(Vector2.one, max);
        }

        [Test]
        public void SplitViews_SideBySideAndStacked() {
            var area = new Rect(0, 0, 1000, 600);
            ResponsiveMath.SplitViews(area, true, 20, out var a, out var b);
            Assert.AreEqual(490f, a.width, 1e-4f);
            Assert.AreEqual(510f, b.xMin, 1e-4f);
            ResponsiveMath.SplitViews(area, false, 20, out a, out b);
            Assert.Greater(a.yMin, b.yMin); // first on top
            Assert.AreEqual(290f, a.height, 1e-4f);
            Assert.IsFalse(a.Overlaps(b));
        }

        [Test]
        public void FitCard_StaysInsideCellAndKeepsSquareView() {
            var cell = new Rect(10, 20, 700, 620);
            var fit = ResponsiveMath.FitCard(cell, 750, 66, 750, 160, 8, 0.5f, 1f, true);
            Assert.AreEqual(fit.view.width, fit.view.height, 1e-4f);
            Assert.LessOrEqual(fit.view.width, cell.width + 1e-3f);
            Assert.GreaterOrEqual(fit.footer.yMin, cell.yMin - 1e-3f);
            Assert.LessOrEqual(fit.header.yMax, cell.yMax + 1e-3f);
            Assert.GreaterOrEqual(fit.header.yMin, fit.view.yMax - 1e-3f); // header above view
            Assert.LessOrEqual(fit.footer.yMax, fit.view.yMin + 1e-3f);    // footer below view
            Assert.AreEqual(700f / 750f, fit.chromeScale, 1e-4f);
        }

        [Test]
        public void FitCard_WithoutChromeViewFillsCell() {
            var cell = new Rect(0, 0, 500, 800);
            var fit = ResponsiveMath.FitCard(cell, 750, 66, 750, 160, 8, 0.5f, 1f, false);
            Assert.AreEqual(500f, fit.view.width, 1e-4f);
            Assert.AreEqual(500f / 750f, fit.viewScale, 1e-4f);
        }

        [Test]
        public void CoverSize_FillsAreaWithoutLetterbox() {
            var s = ResponsiveMath.CoverSize(new Vector2(720, 1300), 16f / 9f);
            Assert.AreEqual(1300f, s.y, 1e-3f);
            Assert.GreaterOrEqual(s.x, 720f);
            s = ResponsiveMath.CoverSize(new Vector2(3000, 1000), 16f / 9f);
            Assert.AreEqual(3000f, s.x, 1e-3f);
            Assert.GreaterOrEqual(s.y, 1000f);
        }

        [Test]
        public void SplitPage_LandscapeSidePanelAndPortraitSheet() {
            var r = ResponsiveMath.SplitPage(new Vector2(2000, 1100), LayoutMode.Landscape, true, true, 64, 480, 0.45f, 120);
            Assert.AreEqual(480f, r.dock.width, 1e-3f);
            Assert.AreEqual(2000f, r.dock.xMax, 1e-3f);
            Assert.AreEqual(1520f, r.views.width, 1e-3f);
            Assert.AreEqual(120f, r.logs.height, 1e-3f);

            var closed = ResponsiveMath.SplitPage(new Vector2(2000, 1100), LayoutMode.Landscape, false, true, 64, 480, 0.45f, 120);
            Assert.AreEqual(64f, closed.dock.width, 1e-3f);

            var p = ResponsiveMath.SplitPage(new Vector2(720, 1400), LayoutMode.Portrait, true, true, 90, 480, 0.45f, 48);
            Assert.AreEqual(0f, p.dock.yMin, 1e-3f);
            Assert.AreEqual(630f, p.dock.height, 1e-3f);
            Assert.AreEqual(720f, p.views.width, 1e-3f);
            Assert.AreEqual(p.dock.yMax, p.logs.yMin, 1e-3f);
            Assert.AreEqual(1400f, p.views.yMax, 1e-3f);
        }
    }
}
