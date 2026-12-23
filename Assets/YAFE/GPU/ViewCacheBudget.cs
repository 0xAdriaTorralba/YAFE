using System;

namespace YAFE.GPU {

    /// How much one view cache may draw in one frame (docs/deep-zoom/DESIGN.md, section 14).
    /// The unit is one iteration of one pixel; an iteration of a deep view counts as 4 (the cost model of the
    /// export tiles, ExportGeometry.GpuTileSize). The budget learns from the frame times: it gets smaller when a
    /// frame with a draw is much longer than a frame without one, and it grows step by step while it limits a
    /// draw and the frames are fast.
    /// The frame times answer late: the page gets some frames ahead of the GPU, so a draw that is too large makes
    /// a later frame long, and the frames after it too, until the GPU has done its queue. So the budget waits
    /// after a cut, and it grows slowly near the value that was too large.
    /// Each view has its own budget: the cost of a unit is not the same in two views (a pixel can leave after a
    /// few iterations, or use all of them).
    public sealed class ViewCacheBudget {

        public const double StartUnits = 2e9;
        public const double MinUnits = 2e6;
        public const double MaxUnits = 3.2e10;

        /// The frame time that the budget aims for while a costly view changes.
        public const double TargetSeconds = 1.0 / 30.0;

        /// The budget grows by this factor for each fast frame while it limits a draw...
        public const double Growth = 1.25;

        /// ...and by this factor above NearTooLarge x the budget of the last cut.
        public const double SlowGrowth = 1.04;
        public const double NearTooLarge = 0.6;

        /// One slow frame makes the budget not smaller than this part of the units of that frame.
        public const double LargestCut = 0.25;

        /// The frames after a cut that are not samples: they show the draws of before the cut.
        public const int FramesAfterACut = 3;

        /// A frame without a draw is a sample of the base time only after this many of them, for the same reason.
        public const int QuietFrames = 3;

        /// A frame without a draw that is longer than this does not change the base time (a page in the
        /// background, a pause, the start).
        public const double LongestBaseSeconds = 1.0;

        /// The values of the budget of a new view of the page. Without a display (batch mode: the tests) the frame
        /// time says nothing about the GPU, so the budget does not learn there.
        public static double PageUnits = StartUnits;
        public static bool PageLearns = !UnityEngine.Application.isBatchMode;

        public static ViewCacheBudget ForAView() {
            return new ViewCacheBudget { UnitsPerFrame = PageUnits, Adaptive = PageLearns, Work = PageWork };
        }

        /// The units that all the views of a page drew in the last two frames.
        public sealed class FrameWork {
            int frame = int.MinValue;
            double units, unitsBefore;

            internal void Add(int frameIndex, double drawn) {
                if (frameIndex != frame) {
                    unitsBefore = frameIndex == frame + 1 ? units : 0.0;
                    units = 0.0;
                    frame = frameIndex;
                }
                units += drawn;
            }

            internal double In(int frameIndex) {
                return frameIndex == frame ? units : frameIndex == frame - 1 ? unitsBefore : 0.0;
            }
        }

        static readonly FrameWork PageWork = new FrameWork();

        /// The frames of this budget. The views of the page share one object.
        public FrameWork Work = new FrameWork();

        /// A view that drew less than this part of the units of all the views did not make the frame long: its
        /// budget gets no cut for that frame, and it can grow.
        public const double SmallPart = 0.1;

        /// Units that the view may draw in one frame.
        public double UnitsPerFrame = StartUnits;

        /// False: the frame times do not change UnitsPerFrame.
        public bool Adaptive = true;

        /// The time of a frame without a draw of this view (learnt).
        public double BaseSeconds { get; private set; }

        /// The units that were too many at the last cut. Infinity: no cut yet.
        public double TooLarge { get; private set; }

        int frame = int.MinValue;
        double unitsThisFrame;
        bool limitedThisFrame;
        int wait;           // frames that are not samples
        int quiet;          // frames without a draw, one after the other

        public ViewCacheBudget() {
            BaseSeconds = 1.0 / 60.0;
            TooLarge = double.PositiveInfinity;
        }

        /// The cost of a number of pixels of a view.
        public static double Units(double pixels, Fractal2DSettings s) {
            return pixels * Math.Max(1, s.iterations) * (FractalShaderSetup.UsesDeepZoom(s) ? 4.0 : 1.0);
        }

        /// The view calls this at the start of its step. lastFrameSeconds is the time of the frame before
        /// (Time.unscaledDeltaTime). A second call in the same frame changes nothing.
        public void BeginFrame(int frameIndex, double lastFrameSeconds) {
            if (frameIndex == frame) return;
            if (Adaptive && frameIndex == frame + 1 && lastFrameSeconds > 0.0) {
                Learn(unitsThisFrame, Work.In(frame), limitedThisFrame, lastFrameSeconds);
            }
            frame = frameIndex;
            unitsThisFrame = 0.0;
            limitedThisFrame = false;
        }

        /// The view drew this many units in this frame. limited: it drew less than it wanted, because of the budget.
        public void Drew(double units, bool limited) {
            unitsThisFrame += units;
            limitedThisFrame |= limited;
            Work.Add(frame, units);
        }

        void Learn(double units, double unitsOfAllViews, bool limited, double seconds) {
            bool waits = wait > 0;
            if (waits) wait--;
            if (units <= 0.0) {
                // A frame without a draw: the time of the rest of the page. It follows a shorter time quickly and a
                // longer time slowly, so one long frame does not change it much.
                quiet++;
                if (quiet > QuietFrames && seconds <= LongestBaseSeconds) {
                    BaseSeconds += (seconds - BaseSeconds) * (seconds < BaseSeconds ? 0.5 : 0.1);
                }
                return;
            }
            quiet = 0;
            if (units < SmallPart * unitsOfAllViews) {
                if (limited) Grow();
                return;
            }
            if (waits) return;
            // The time that the draws may add to a frame. A page that is slower than the target without a draw
            // (a slow CPU) still gets half of its frame time: less resolution would not make it faster.
            double allowed = Math.Max(TargetSeconds - BaseSeconds, 0.5 * BaseSeconds);
            double extra = seconds - BaseSeconds;
            if (extra > 1.5 * allowed) {
                TooLarge = Math.Min(UnitsPerFrame, units);
                double fit = Math.Max(units * allowed / extra, LargestCut * units);
                UnitsPerFrame = Math.Max(MinUnits, Math.Min(UnitsPerFrame, fit));
                wait = FramesAfterACut;
            } else if (limited && extra < 0.6 * allowed) {
                Grow();
            }
        }

        void Grow() {
            double growth = UnitsPerFrame * Growth <= NearTooLarge * TooLarge ? Growth : SlowGrowth;
            UnitsPerFrame = Math.Min(MaxUnits, UnitsPerFrame * growth);
        }
    }
}
