using System;

namespace YAFE.GPU {

    /// How much the view caches of the page may draw in one frame (docs/deep-zoom/DESIGN.md, section 14).
    /// The unit is one iteration of one pixel; an iteration of a deep view counts as 4 (the cost model of the
    /// export tiles, ExportGeometry.GpuTileSize). The budget learns from the frame times: it gets smaller at once
    /// when a frame with a draw is much longer than a frame without one, and it grows step by step while it
    /// limits a draw and the frames are fast.
    public sealed class ViewCacheBudget {

        public const double StartUnits = 2e9;
        public const double MinUnits = 2e6;
        public const double MaxUnits = 3.2e10;

        /// The frame time that the budget aims for while a costly view changes.
        public const double TargetSeconds = 1.0 / 30.0;

        /// The budget grows by this factor for each fast frame while it limits a draw.
        public const double Growth = 1.25;

        /// One slow frame makes the budget not smaller than this part of the units of that frame.
        public const double LargestCut = 0.25;

        /// A frame without a draw that is longer than this does not change the base time (a page in the
        /// background, a pause, the start).
        public const double LongestBaseSeconds = 1.0;

        /// The budget of the page: all its views share it. Without a display (batch mode: the tests) the frame
        /// time says nothing about the GPU, so the budget does not learn there.
        public static readonly ViewCacheBudget Shared = new ViewCacheBudget { Adaptive = !UnityEngine.Application.isBatchMode };

        /// Units that all views together may draw in one frame.
        public double UnitsPerFrame = StartUnits;

        /// False: the frame times do not change UnitsPerFrame.
        public bool Adaptive = true;

        /// The time of a frame without a fractal draw (learnt).
        public double BaseSeconds { get; private set; }

        int frame = int.MinValue;
        double unitsThisFrame;
        bool limitedThisFrame;
        int drawersThisFrame, drawersLastFrame;

        public ViewCacheBudget() {
            BaseSeconds = 1.0 / 60.0;
        }

        /// The cost of a number of pixels of a view.
        public static double Units(double pixels, Fractal2DSettings s) {
            return pixels * Math.Max(1, s.iterations) * (FractalShaderSetup.UsesDeepZoom(s) ? 4.0 : 1.0);
        }

        /// Each view calls this at the start of its step. The first call of a frame closes the frame before:
        /// lastFrameSeconds is the time of that frame (Time.unscaledDeltaTime), and it is the result of the
        /// draws that the views reported in it.
        public void BeginFrame(int frameIndex, double lastFrameSeconds) {
            if (frameIndex == frame) return;
            if (Adaptive && frameIndex == frame + 1 && lastFrameSeconds > 0.0) {
                Learn(unitsThisFrame, limitedThisFrame, lastFrameSeconds);
            }
            drawersLastFrame = drawersThisFrame;
            frame = frameIndex;
            unitsThisFrame = 0.0;
            limitedThisFrame = false;
            drawersThisFrame = 0;
        }

        /// The units that one view may draw in this frame: the budget, divided by the number of views that drew
        /// in the last frame.
        public double Share() {
            return UnitsPerFrame / Math.Max(1, drawersLastFrame);
        }

        /// A view drew this many units in this frame. limited: it drew less than it wanted, because of Share.
        public void Drew(double units, bool limited) {
            unitsThisFrame += units;
            limitedThisFrame |= limited;
            drawersThisFrame++;
        }

        void Learn(double units, bool limited, double seconds) {
            if (units <= 0.0) {
                // A frame without a fractal draw: the time of the rest of the page. It follows a shorter time
                // quickly and a longer time slowly, so one long frame does not change it much.
                if (seconds <= LongestBaseSeconds) BaseSeconds += (seconds - BaseSeconds) * (seconds < BaseSeconds ? 0.5 : 0.1);
                return;
            }
            // The time that the draws may add to a frame. A page that is slower than the target without a draw
            // (a slow CPU) still gets half of its frame time: less resolution would not make it faster.
            double allowed = Math.Max(TargetSeconds - BaseSeconds, 0.5 * BaseSeconds);
            double extra = seconds - BaseSeconds;
            if (extra > 1.5 * allowed) {
                double fit = Math.Max(units * allowed / extra, LargestCut * units);
                UnitsPerFrame = Math.Max(MinUnits, Math.Min(UnitsPerFrame, fit));
            } else if (limited && extra < 0.6 * allowed) {
                UnitsPerFrame = Math.Min(MaxUnits, UnitsPerFrame * Growth);
            }
        }
    }
}
