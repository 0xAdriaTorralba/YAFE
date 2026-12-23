using System;
using NUnit.Framework;

namespace YAFE.GPU.Tests {

    /// The budget of the view caches (docs/deep-zoom/DESIGN.md, section 14): pure arithmetic, no GPU.
    public class ViewCacheBudgetTests {

        const double Frame60 = 1.0 / 60.0;

        // One frame: the views drew 'units' in frame 'frame', and that frame took 'seconds'.
        static void Frame(ViewCacheBudget b, ref int frame, double units, bool limited, double seconds) {
            b.BeginFrame(frame, Frame60);       // the time of the frame before: a frame without a draw
            if (units > 0.0) b.Drew(units, limited);
            frame++;
            b.BeginFrame(frame, seconds);
            frame++;
        }

        [Test]
        public void ANewBudget_HasTheStartUnits_AndLearns() {
            var b = new ViewCacheBudget();
            Assert.AreEqual(ViewCacheBudget.StartUnits, b.UnitsPerFrame);
            Assert.IsTrue(b.Adaptive);
            Assert.AreEqual(Frame60, b.BaseSeconds, 1e-12);
        }

        [Test]
        public void Units_AreIterationsOfPixels_AndADeepViewCountsFourTimes() {
            var normal = new Fractal2DSettings { zoom = 2.0, iterations = 500 };
            var deep = new Fractal2DSettings { zoom = 1e-6, iterations = 500 };
            Assert.IsFalse(FractalShaderSetup.UsesDeepZoom(normal));
            Assert.IsTrue(FractalShaderSetup.UsesDeepZoom(deep));
            Assert.AreEqual(1000.0 * 500.0, ViewCacheBudget.Units(1000, normal));
            Assert.AreEqual(1000.0 * 500.0 * 4.0, ViewCacheBudget.Units(1000, deep));
        }

        [Test]
        public void ASlowFrameWithADraw_MakesTheBudgetSmallerAtOnce() {
            var b = new ViewCacheBudget();
            int frame = 1;
            // 2e9 units made a frame of 50 ms: 33 ms more than a frame without a draw, and 17 ms are allowed.
            Frame(b, ref frame, 2e9, true, 0.050);
            double allowed = ViewCacheBudget.TargetSeconds - Frame60;
            Assert.AreEqual(2e9 * allowed / (0.050 - Frame60), b.UnitsPerFrame, 1.0);
        }

        [Test]
        public void OneSlowFrame_CutsTheBudgetToAQuarterOfItsUnitsAtMost() {
            var b = new ViewCacheBudget();
            int frame = 1;
            Frame(b, ref frame, 2e9, true, 0.9);
            Assert.AreEqual(ViewCacheBudget.LargestCut * 2e9, b.UnitsPerFrame, 1.0);
            // A frame of many seconds too: a slow GPU must not keep its first budget.
            Frame(b, ref frame, 5e8, true, 5.0);
            Assert.AreEqual(ViewCacheBudget.LargestCut * 5e8, b.UnitsPerFrame, 1.0);
        }

        [Test]
        public void ASlowFrameWithASmallDraw_PutsTheBudgetBelowThatDraw() {
            var b = new ViewCacheBudget();
            int frame = 1;
            // The view drew all it wanted (not limited), and the frame was slow: the view is too costly.
            Frame(b, ref frame, 4e8, false, 0.100);
            Assert.Less(b.UnitsPerFrame, 4e8);
            Assert.GreaterOrEqual(b.UnitsPerFrame, ViewCacheBudget.LargestCut * 4e8);
        }

        [Test]
        public void AFastFrameWithALimitedDraw_GrowsTheBudget() {
            var b = new ViewCacheBudget();
            int frame = 1;
            Frame(b, ref frame, 2e9, true, Frame60);
            Assert.AreEqual(ViewCacheBudget.StartUnits * ViewCacheBudget.Growth, b.UnitsPerFrame, 1.0);
        }

        [Test]
        public void AFastFrameWithADrawThatIsNotLimited_KeepsTheBudget() {
            var b = new ViewCacheBudget();
            int frame = 1;
            Frame(b, ref frame, 1e8, false, Frame60);
            Assert.AreEqual(ViewCacheBudget.StartUnits, b.UnitsPerFrame);
        }

        [Test]
        public void AFrameAtTheTarget_KeepsTheBudget() {
            var b = new ViewCacheBudget();
            int frame = 1;
            Frame(b, ref frame, 2e9, true, ViewCacheBudget.TargetSeconds);
            Assert.AreEqual(ViewCacheBudget.StartUnits, b.UnitsPerFrame);
        }

        [Test]
        public void TheBudget_StaysInsideItsLimits() {
            var b = new ViewCacheBudget();
            int frame = 1;
            for (int i = 0; i < 200; i++) Frame(b, ref frame, b.UnitsPerFrame, true, Frame60);
            Assert.AreEqual(ViewCacheBudget.MaxUnits, b.UnitsPerFrame);
            for (int i = 0; i < 200; i++) Frame(b, ref frame, b.UnitsPerFrame, true, 0.9);
            Assert.AreEqual(ViewCacheBudget.MinUnits, b.UnitsPerFrame);
        }

        [Test]
        public void APageThatIsSlowWithoutDraws_DoesNotMakeTheBudgetSmaller() {
            var b = new ViewCacheBudget();
            // 100 frames of 60 ms without a fractal draw: a slow CPU, or a costly interface.
            for (int frame = 1; frame <= 100; frame++) b.BeginFrame(frame, 0.060);
            Assert.AreEqual(0.060, b.BaseSeconds, 0.001);
            // A draw adds 10 ms to such a frame: less resolution would not make the page faster.
            b.Drew(1e9, false);
            b.BeginFrame(101, 0.070);
            Assert.AreEqual(ViewCacheBudget.StartUnits, b.UnitsPerFrame);
        }

        [Test]
        public void TheBaseTime_FollowsAShorterTimeQuickly_AndALongerTimeSlowly() {
            var b = new ViewCacheBudget();
            b.BeginFrame(1, Frame60);
            b.BeginFrame(2, 0.5);                           // one long frame without a draw
            Assert.Less(b.BaseSeconds, Frame60 + 0.06);
            for (int frame = 3; frame < 13; frame++) b.BeginFrame(frame, 0.008);
            Assert.AreEqual(0.008, b.BaseSeconds, 0.001);
        }

        [Test]
        public void AVeryLongFrameWithoutADraw_DoesNotChangeTheBaseTime() {
            var b = new ViewCacheBudget();
            b.BeginFrame(1, Frame60);
            b.BeginFrame(2, 30.0);                          // the page was in the background
            Assert.AreEqual(Frame60, b.BaseSeconds, 1e-12);
            Assert.AreEqual(ViewCacheBudget.StartUnits, b.UnitsPerFrame);
        }

        [Test]
        public void AFrameAfterFramesWithoutAStep_IsNotASample() {
            var b = new ViewCacheBudget();
            b.BeginFrame(1, Frame60);
            b.Drew(2e9, true);
            b.BeginFrame(7, 0.5);                           // the views were hidden for 5 frames
            Assert.AreEqual(ViewCacheBudget.StartUnits, b.UnitsPerFrame);
        }

        [Test]
        public void ABudgetThatDoesNotLearn_KeepsItsUnits() {
            var b = new ViewCacheBudget { Adaptive = false, UnitsPerFrame = 12345.0 };
            int frame = 1;
            Frame(b, ref frame, 2e9, true, 0.9);
            Frame(b, ref frame, 2e9, true, Frame60);
            Assert.AreEqual(12345.0, b.UnitsPerFrame);
        }

        [Test]
        public void SecondCallOfAFrame_ChangesNothing() {
            var b = new ViewCacheBudget();
            b.BeginFrame(1, Frame60);
            b.Drew(2e9, true);
            b.BeginFrame(2, 0.050);
            double after = b.UnitsPerFrame;
            b.BeginFrame(2, 0.9);                           // the other view, in the same frame
            Assert.AreEqual(after, b.UnitsPerFrame);
        }

        [Test]
        public void Share_IsTheBudgetDividedByTheViewsThatDrewInTheLastFrame() {
            var b = new ViewCacheBudget { Adaptive = false, UnitsPerFrame = 1000.0 };
            b.BeginFrame(1, Frame60);
            Assert.AreEqual(1000.0, b.Share(), "no view drew in the frame before");
            b.Drew(10.0, true);
            b.Drew(10.0, true);
            b.BeginFrame(2, Frame60);
            Assert.AreEqual(500.0, b.Share(), "two views drew in the frame before");
            b.Drew(10.0, true);
            b.BeginFrame(3, Frame60);
            Assert.AreEqual(1000.0, b.Share());
        }

        // A display of 60 frames per second and a GPU that draws 'throughput' units per second: the views draw
        // their share for each frame. The frame time must come near the target and stay there.
        [TestCase(5e10, TestName = "TheBudget_Settles_OnAFastGpu")]
        [TestCase(5e9, TestName = "TheBudget_Settles_OnAGpuTenTimesSlower")]
        [TestCase(5e8, TestName = "TheBudget_Settles_OnAGpuAHundredTimesSlower")]
        public void TheBudget_Settles(double throughput) {
            var b = new ViewCacheBudget();
            double last = Frame60;
            double longest = 0.0, shortest = double.MaxValue, smallest = double.MaxValue;
            for (int frame = 1; frame <= 120; frame++) {
                b.BeginFrame(frame, last);
                double units = b.Share();
                b.Drew(units, true);
                // The frame ends at the next refresh of the display after the GPU has finished.
                last = Math.Ceiling((0.004 + units / throughput) / Frame60 - 1e-9) * Frame60;
                if (frame > 60) {
                    longest = Math.Max(longest, last);
                    shortest = Math.Min(shortest, last);
                    smallest = Math.Min(smallest, units);
                }
            }
            Assert.LessOrEqual(longest, 3.0 * Frame60 + 1e-9, "longest frame after the first second");
            // The budget does not fall to a small value: it uses a good part of a frame of the display.
            Assert.GreaterOrEqual(smallest, 0.25 * throughput * Frame60, "smallest draw after the first second");
            Assert.LessOrEqual(shortest, 2.0 * Frame60 + 1e-9);
        }
    }
}
