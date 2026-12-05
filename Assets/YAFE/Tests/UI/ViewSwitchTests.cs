using NUnit.Framework;
using UnityEngine;
using YAFE.UI;

namespace YAFE.Tests.UI {
    public class ViewSwitchTests {

        [TestCase(LayoutMode.Portrait, true)]
        [TestCase(LayoutMode.CompactLandscape, false)]
        [TestCase(LayoutMode.Landscape, false)]
        public void SingleViewOnlyInPortrait(LayoutMode mode, bool expected) {
            Assert.AreEqual(expected, ViewSwitch.UsesSingleView(mode));
        }

        [Test]
        public void PortraitShowsOnlyTheChosenView() {
            ViewSwitch.Visible(LayoutMode.Portrait, ViewChoice.Mandelbrot, out bool m, out bool j);
            Assert.IsTrue(m);
            Assert.IsFalse(j);
            ViewSwitch.Visible(LayoutMode.Portrait, ViewChoice.Julia, out m, out j);
            Assert.IsFalse(m);
            Assert.IsTrue(j);
        }

        [TestCase(LayoutMode.Landscape, ViewChoice.Julia)]
        [TestCase(LayoutMode.CompactLandscape, ViewChoice.Mandelbrot)]
        public void LandscapeShowsBothViewsWhateverTheChoice(LayoutMode mode, ViewChoice choice) {
            ViewSwitch.Visible(mode, choice, out bool m, out bool j);
            Assert.IsTrue(m && j);
        }

        [Test]
        public void PrefRoundTripAndFallback() {
            Assert.AreEqual(ViewChoice.Julia, ViewSwitch.FromPref(ViewSwitch.ToPref(ViewChoice.Julia)));
            Assert.AreEqual(ViewChoice.Mandelbrot, ViewSwitch.FromPref(ViewSwitch.ToPref(ViewChoice.Mandelbrot)));
            Assert.AreEqual(ViewChoice.Mandelbrot, ViewSwitch.FromPref(7));
            Assert.AreEqual(ViewChoice.Mandelbrot, ViewSwitch.FromPref(-1));
            Assert.AreNotEqual(ViewSwitch.PrefKey(true), ViewSwitch.PrefKey(false));
        }

        [Test]
        public void ToggleSwitchesBetweenTheTwoViews() {
            Assert.AreEqual(ViewChoice.Julia, ViewSwitch.Toggle(ViewChoice.Mandelbrot));
            Assert.AreEqual(ViewChoice.Mandelbrot, ViewSwitch.Toggle(ViewChoice.Julia));
        }

        [Test]
        public void SeedPickKeepsTheChoiceAndHighlightsJuliaInPortrait() {
            Assert.AreEqual(ViewChoice.Mandelbrot, ViewSwitch.AfterSeedPick(ViewChoice.Mandelbrot));
            Assert.IsTrue(ViewSwitch.HighlightJuliaAfterSeedPick(LayoutMode.Portrait, ViewChoice.Mandelbrot));
            Assert.IsFalse(ViewSwitch.HighlightJuliaAfterSeedPick(LayoutMode.Portrait, ViewChoice.Julia));
            Assert.IsFalse(ViewSwitch.HighlightJuliaAfterSeedPick(LayoutMode.Landscape, ViewChoice.Mandelbrot));
        }

        [Test]
        public void SplitSingleGivesTheViewTheFullWidth() {
            var area = new Rect(10f, 20f, 700f, 1000f);
            ViewSwitch.SplitSingle(area, 60f, 88f, 520f, 10f, out Rect control, out Rect cell);
            // Control: at least the touch minimum high, at the top, centred, at most 520 wide.
            Assert.AreEqual(88f, control.height, 1e-4f);
            Assert.AreEqual(area.yMax, control.yMax, 1e-4f);
            Assert.AreEqual(520f, control.width, 1e-4f);
            Assert.AreEqual(area.center.x, control.center.x, 1e-4f);
            // Cell: full width of the area, below the control and the gap.
            Assert.AreEqual(area.width, cell.width, 1e-4f);
            Assert.AreEqual(area.xMin, cell.xMin, 1e-4f);
            Assert.AreEqual(area.yMin, cell.yMin, 1e-4f);
            Assert.AreEqual(control.yMin - 10f, cell.yMax, 1e-4f);
        }

        [Test]
        public void SplitSingleControlNeverWiderThanTheArea() {
            var area = new Rect(0f, 0f, 300f, 600f);
            ViewSwitch.SplitSingle(area, 40f, 88f, 520f, 8f, out Rect control, out Rect cell);
            Assert.AreEqual(300f, control.width, 1e-4f);
            Assert.GreaterOrEqual(control.height, 88f);
        }

        [Test]
        public void SegmentsSplitTheControlEvenly() {
            var control = new Rect(100f, 50f, 400f, 88f);
            Rect a = ViewSwitch.Segment(control, 0, 2);
            Rect b = ViewSwitch.Segment(control, 1, 2);
            Assert.AreEqual(200f, a.width, 1e-4f);
            Assert.AreEqual(control.xMin, a.xMin, 1e-4f);
            Assert.AreEqual(a.xMax, b.xMin, 1e-4f);
            Assert.AreEqual(control.xMax, b.xMax, 1e-4f);
            Assert.AreEqual(control.height, b.height, 1e-4f);
        }
    }
}
