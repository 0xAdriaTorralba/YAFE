using NUnit.Framework;
using YAFE.Input;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Detail rules of the gesture preview (GestureMath): when a progressive render shows at least the detail of
    /// an older image that is moved and scaled over it, and which of two older images is drawn in front.
    /// </summary>
    public class PreviewDetailTests {

        const double Slack = 1.4;

        static ViewWindow Window(double half, double cx = 0.0, double cy = 0.0) {
            return new ViewWindow(cx, cy, half, half);
        }

        [Test]
        public void ScreenBlock_ScalesWithTheZoomBetweenImageAndView() {
            ViewWindow view = Window(1.0);
            Assert.AreEqual(1.0, GestureMath.ScreenBlock(1, view, view), 1e-12);
            Assert.AreEqual(8.0, GestureMath.ScreenBlock(8, view, view), 1e-12);
            // The view zoomed in 2x on an image of a window twice as large: every image pixel covers 2 pixels.
            Assert.AreEqual(2.0, GestureMath.ScreenBlock(1, Window(2.0), view), 1e-12);
            Assert.AreEqual(16.0, GestureMath.ScreenBlock(8, Window(2.0), view), 1e-12);
            // The view zoomed out: the image is drawn smaller.
            Assert.AreEqual(4.0, GestureMath.ScreenBlock(8, Window(0.5), view), 1e-12);
            // A pan does not change the size.
            Assert.AreEqual(2.0, GestureMath.ScreenBlock(2, Window(1.0, 0.7, -0.3), view), 1e-12);
        }

        [Test]
        public void ScreenBlock_IsNotBelowOnePixel() {
            ViewWindow view = Window(1.0);
            Assert.AreEqual(1.0, GestureMath.ScreenBlock(1, Window(0.5), view), 1e-12, "a full-resolution image drawn at half size");
            Assert.AreEqual(1.0, GestureMath.ScreenBlock(2, Window(0.25), view), 1e-12);
            Assert.AreEqual(1.0, GestureMath.ScreenBlock(0, view, view), 1e-12, "block 0 (no pass yet) counts as 1");
            Assert.AreEqual(1.0, GestureMath.ScreenBlock(-3, view, view), 1e-12);
            Assert.AreEqual(4.0, GestureMath.ScreenBlock(4, view, Window(0.0)), 1e-12, "a view without size leaves the block as it is");
        }

        // Render image of the view window in blocks of 'renderBlock', against a full-resolution image of a window
        // 'zoom' times as large (zoom 2 = the user zoomed in 2x since that image).
        static bool RenderShowsPreviewDetail(int renderBlock, double zoom, int previewBlock = 1, double slack = Slack) {
            ViewWindow view = Window(1.0);
            return GestureMath.ShowsDetailOf(renderBlock, view, previewBlock, Window(zoom), view, slack);
        }

        [Test]
        public void ShowsDetailOf_Pan_NeedsTheFinalImage() {
            Assert.IsFalse(RenderShowsPreviewDetail(8, 1.0));
            Assert.IsFalse(RenderShowsPreviewDetail(4, 1.0));
            Assert.IsFalse(RenderShowsPreviewDetail(2, 1.0));
            Assert.IsTrue(RenderShowsPreviewDetail(1, 1.0));
        }

        [Test]
        public void ShowsDetailOf_ZoomIn_IsReachedByACoarsePass() {
            // Double tap (2x): the pass with blocks of 2 pixels shows what the enlarged old image shows.
            Assert.IsFalse(RenderShowsPreviewDetail(8, 2.0));
            Assert.IsFalse(RenderShowsPreviewDetail(4, 2.0));
            Assert.IsTrue(RenderShowsPreviewDetail(2, 2.0));
            Assert.IsTrue(RenderShowsPreviewDetail(1, 2.0));
            // 4x: the pass with blocks of 4. 8x: the first pass.
            Assert.IsFalse(RenderShowsPreviewDetail(8, 4.0));
            Assert.IsTrue(RenderShowsPreviewDetail(4, 4.0));
            Assert.IsTrue(RenderShowsPreviewDetail(8, 8.0));
            // The slack: 1.5x is close enough to blocks of 2; 1.25x is not.
            Assert.IsTrue(RenderShowsPreviewDetail(2, 1.5));
            Assert.IsFalse(RenderShowsPreviewDetail(2, 1.25));
        }

        [Test]
        public void ShowsDetailOf_ZoomOut_NeedsTheFinalImage() {
            // The old image is drawn smaller than it was rendered: it shows full detail where it is.
            Assert.IsFalse(RenderShowsPreviewDetail(2, 0.5));
            Assert.IsFalse(RenderShowsPreviewDetail(8, 0.1));
            Assert.IsTrue(RenderShowsPreviewDetail(1, 0.5));
        }

        [Test]
        public void ShowsDetailOf_ACoarsePreviewIsMatchedSooner() {
            // The old image is itself a coarse pass (blocks of 8), then a pan: the first pass of the render matches it.
            Assert.IsTrue(RenderShowsPreviewDetail(8, 1.0, previewBlock: 8));
            Assert.IsFalse(RenderShowsPreviewDetail(8, 1.0, previewBlock: 4));
            Assert.IsTrue(RenderShowsPreviewDetail(4, 1.0, previewBlock: 4));
            Assert.IsTrue(RenderShowsPreviewDetail(8, 2.0, previewBlock: 4));
        }

        [Test]
        public void ShowsDetailOf_SlackZero_IsNeverTrue() {
            Assert.IsFalse(RenderShowsPreviewDetail(1, 1.0, slack: 0.0));
            Assert.IsFalse(RenderShowsPreviewDetail(1, 8.0, slack: 0.0));
            Assert.IsFalse(RenderShowsPreviewDetail(8, 8.0, previewBlock: 8, slack: 0.0));
        }

        [Test]
        public void BackGoesInFront_NewerImageWithAboutTheSameDetail() {
            Assert.IsTrue(GestureMath.BackGoesInFront(1.0, 1.0, true, Slack), "same detail: the newer image");
            Assert.IsTrue(GestureMath.BackGoesInFront(1.0, 1.4, true, Slack), "a little coarser: still the newer image");
            Assert.IsFalse(GestureMath.BackGoesInFront(1.0, 2.0, true, Slack), "clearly coarser: it stays at the back");
            Assert.IsFalse(GestureMath.BackGoesInFront(1.0, 8.0, true, Slack));
            Assert.IsTrue(GestureMath.BackGoesInFront(4.0, 1.0, true, Slack));
        }

        [Test]
        public void BackGoesInFront_OlderImageOnlyWithClearlyMoreDetail() {
            Assert.IsFalse(GestureMath.BackGoesInFront(1.0, 1.0, false, Slack));
            Assert.IsFalse(GestureMath.BackGoesInFront(1.3, 1.0, false, Slack));
            Assert.IsTrue(GestureMath.BackGoesInFront(2.0, 1.0, false, Slack));
            Assert.IsFalse(GestureMath.BackGoesInFront(1.0, 2.0, false, Slack));
        }

        [Test]
        public void BackGoesInFront_TheOrderDoesNotFlipBack() {
            double[] blocks = { 1.0, 1.2, 1.4, 1.41, 1.9, 2.0, 2.8, 3.0, 4.0, 8.0, 11.2, 16.0 };
            foreach (double slack in new[] { 0.0, 0.5, 1.0, 1.4, 2.0 }) {
                foreach (double front in blocks) {
                    foreach (double back in blocks) {
                        foreach (bool backIsNewer in new[] { true, false }) {
                            if (!GestureMath.BackGoesInFront(front, back, backIsNewer, slack)) continue;
                            // After the swap the old front is the back, and it has the other age.
                            Assert.IsFalse(GestureMath.BackGoesInFront(back, front, !backIsNewer, slack),
                                           "front " + front + " back " + back + " newer " + backIsNewer + " slack " + slack);
                        }
                    }
                }
            }
        }

        [Test]
        public void BackGoesInFront_SlackZero_KeepsTheFirstImageInFront() {
            // The back layer starts as the newer image: with slack 0 it never goes in front.
            Assert.IsFalse(GestureMath.BackGoesInFront(8.0, 1.0, true, 0.0));
            Assert.IsFalse(GestureMath.BackGoesInFront(1.0, 1.0, true, 0.0));
        }
    }
}
