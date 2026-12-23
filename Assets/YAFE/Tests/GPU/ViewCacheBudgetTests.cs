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
            b = new ViewCacheBudget { UnitsPerFrame = 5e8 };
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
            for (int frame = 1; frame <= 5; frame++) b.BeginFrame(frame, Frame60);
            b.BeginFrame(6, 0.5);                           // one long frame without a draw
            Assert.Greater(b.BaseSeconds, Frame60 + 0.04);
            Assert.Less(b.BaseSeconds, Frame60 + 0.06);
            for (int frame = 7; frame < 17; frame++) b.BeginFrame(frame, 0.008);
            Assert.AreEqual(0.008, b.BaseSeconds, 0.001);
        }

        [Test]
        public void AVeryLongFrameWithoutADraw_DoesNotChangeTheBaseTime() {
            var b = new ViewCacheBudget();
            for (int frame = 1; frame <= 5; frame++) b.BeginFrame(frame, Frame60);
            b.BeginFrame(6, 30.0);                          // the page was in the background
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
            b.BeginFrame(2, 0.9);                           // a second step in the same frame
            Assert.AreEqual(after, b.UnitsPerFrame);
        }

        // A display of 60 frames per second and a GPU that draws 'throughput' units per second: the view draws
        // its budget for each frame. The frame time must come near the target and stay there.
        [TestCase(5e10, TestName = "TheBudget_Settles_OnAFastGpu")]
        [TestCase(5e9, TestName = "TheBudget_Settles_OnAGpuTenTimesSlower")]
        [TestCase(5e8, TestName = "TheBudget_Settles_OnAGpuAHundredTimesSlower")]
        public void TheBudget_Settles(double throughput) {
            var b = new ViewCacheBudget();
            double last = Frame60;
            double longest = 0.0, shortest = double.MaxValue, smallest = double.MaxValue;
            for (int frame = 1; frame <= 120; frame++) {
                b.BeginFrame(frame, last);
                double units = b.UnitsPerFrame;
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

        [Test]
        public void TheFramesAfterACut_DoNotCutAgain() {
            var b = new ViewCacheBudget();
            b.BeginFrame(1, Frame60);
            b.Drew(2e9, true);
            b.BeginFrame(2, 0.060);
            double after = b.UnitsPerFrame;
            Assert.Less(after, 2e9);
            Assert.AreEqual(2e9, b.TooLarge);
            for (int k = 0; k < ViewCacheBudget.FramesAfterACut; k++) {
                b.Drew(after, true);
                b.BeginFrame(3 + k, 0.060);                 // the GPU still does its queue
                Assert.AreEqual(after, b.UnitsPerFrame, "frame " + k + " after the cut");
            }
            b.Drew(after, true);
            b.BeginFrame(3 + ViewCacheBudget.FramesAfterACut, 0.060);
            Assert.Less(b.UnitsPerFrame, after, "the budget is still too large: a new cut");
        }

        [Test]
        public void NearTheBudgetOfTheLastCut_TheGrowthIsSlow() {
            var b = new ViewCacheBudget();
            int frame = 1;
            Frame(b, ref frame, 2e9, true, 0.9);            // a cut to a quarter
            Assert.AreEqual(5e8, b.UnitsPerFrame, 1.0);
            for (int i = 0; i < 2; i++) Frame(b, ref frame, 0.0, false, Frame60);
            Frame(b, ref frame, 5e8, true, Frame60);
            Assert.AreEqual(5e8 * ViewCacheBudget.Growth, b.UnitsPerFrame, 1.0, "far from it: the growth is fast");
            while (b.UnitsPerFrame * ViewCacheBudget.Growth <= ViewCacheBudget.NearTooLarge * 2e9) Frame(b, ref frame, b.UnitsPerFrame, true, Frame60);
            double near = b.UnitsPerFrame;
            Frame(b, ref frame, near, true, Frame60);
            Assert.AreEqual(near * ViewCacheBudget.SlowGrowth, b.UnitsPerFrame, 1.0);
        }

        [Test]
        public void TheFirstFramesAfterADraw_AreNotSamplesOfTheBaseTime() {
            var b = new ViewCacheBudget();
            b.BeginFrame(1, Frame60);
            b.Drew(1e8, false);
            b.BeginFrame(2, Frame60);
            for (int k = 0; k < ViewCacheBudget.QuietFrames; k++) b.BeginFrame(3 + k, 0.090);
            Assert.AreEqual(Frame60, b.BaseSeconds, 1e-12);
            b.BeginFrame(3 + ViewCacheBudget.QuietFrames, 0.090);
            Assert.Greater(b.BaseSeconds, Frame60 + 0.005);
        }

        // The page gets up to 'ahead' frames ahead of the GPU, as a browser does: a draw that is too large shows
        // only some frames later, and then in more than one frame. Before the wait after a cut, each of those
        // frames cut the budget again: it fell to 3 % of what the GPU does in one refresh, time after time.
        [Test]
        public void TheBudget_Settles_WhenTheFrameTimesAnswerLate(
            [Values(6.8e10, 6.8e9, 6.8e8)] double throughput, [Values(1, 3, 6)] int ahead) {
            var b = new ViewCacheBudget();
            var done = new System.Collections.Generic.List<double>();       // when the GPU finishes each frame
            double t = 0.0, free = 0.0, last = Frame60, longest = 0.0, smallest = double.MaxValue;
            for (int frame = 1; frame <= 420; frame++) {
                b.BeginFrame(frame, last);
                double units = b.UnitsPerFrame;
                b.Drew(units, true);
                double start = t;
                done.RemoveAll(d => d <= start);
                if (done.Count >= ahead) t = done[done.Count - ahead];
                t = Math.Max(start + Frame60, Math.Ceiling(t / Frame60 - 1e-9) * Frame60);
                free = Math.Max(free, start) + 0.002 + units / throughput;
                done.Add(free);
                last = t - start;
                if (frame > 60) {
                    longest = Math.Max(longest, last);
                    smallest = Math.Min(smallest, units);
                }
            }
            Assert.LessOrEqual(longest, 4.0 * Frame60 + 1e-6, "longest frame after the first 60 frames");
            Assert.GreaterOrEqual(smallest, 0.4 * throughput * Frame60, "smallest draw after the first 60 frames");
        }

        // A small view and a costly view change in each frame (palette cycling). The costly view makes the frames
        // long; the small view must still get its complete picture.
        [Test]
        public void ASmallView_KeepsItsCompletePicture_NextToACostlyView() {
            const double throughput = 6.8e10, large = 2e10, small = 5e7;
            var work = new ViewCacheBudget.FrameWork();
            var a = new ViewCacheBudget { Work = work };
            var b = new ViewCacheBudget { Work = work, UnitsPerFrame = 1e7 };
            double last = Frame60;
            int reduced = 0;
            for (int frame = 1; frame <= 600; frame++) {
                a.BeginFrame(frame, last);
                double unitsA = Math.Min(large, a.UnitsPerFrame);
                a.Drew(unitsA, unitsA < large);
                b.BeginFrame(frame, last);
                double unitsB = Math.Min(small, b.UnitsPerFrame);
                b.Drew(unitsB, unitsB < small);
                last = Math.Ceiling((0.004 + (unitsA + unitsB) / throughput) / Frame60 - 1e-9) * Frame60;
                if (frame > 120 && unitsB < small) reduced++;
            }
            Assert.AreEqual(0, reduced, "frames with less than the complete small picture");
            Assert.Less(a.UnitsPerFrame, large, "the costly view has the cuts");
        }
    }
}
