using System;
using UnityEngine;

namespace YAFE.Compute {

    /// <summary>
    /// One progressive render on the calling thread, advanced one sample row at a time (the single-thread
    /// backend runs it inside a frame budget). The passes come from <see cref="ProgressivePlan"/>; after the
    /// first pass the buffer always holds a complete image, and the finished buffer equals FractalKernel.Render.
    /// </summary>
    public sealed class ProgressiveRender {

        public readonly KernelParams Params;
        public readonly Color32[] Pixels;
        public readonly int[] Steps;

        private int pass;
        private int sampleRow;

        public ProgressiveRender(KernelParams p, int[] steps, Color32[] pixels = null) {
            if (!ProgressivePlan.IsValid(steps)) throw new ArgumentException("Invalid pass steps.", nameof(steps));
            int size = p.Width * p.Height;
            if (pixels != null && pixels.Length < size) throw new ArgumentException("Pixel buffer too small.", nameof(pixels));
            Params = p;
            Steps = steps;
            Pixels = pixels ?? new Color32[size];
        }

        /// <summary>Passes that are complete. The buffer holds a full image once this is at least 1.</summary>
        public int PassesDone { get { return pass; } }

        /// <summary>Pixels evaluated so far; Width * Height when the render is done.</summary>
        public int PixelsDone { get; private set; }

        public bool IsDone { get { return pass >= Steps.Length; } }

        /// <summary>Block size of the last complete pass (1 = final image); 0 before the first pass is complete.</summary>
        public int Block { get { return pass > 0 ? Steps[pass - 1] : 0; } }

        public float Progress { get { return (float) PixelsDone / (Params.Width * Params.Height); } }

        /// <summary>Renders the next sample row. Returns false when the render was already done.</summary>
        public bool RenderNextRow() {
            if (IsDone) return false;
            int step = Steps[pass];
            KernelParams p = Params;
            PixelsDone += FractalKernel.RenderPassRow(in p, step, ProgressivePlan.PrevStep(Steps, pass), sampleRow, Pixels);
            sampleRow++;
            if (sampleRow >= ProgressivePlan.SampleCount(p.Height, step)) {
                sampleRow = 0;
                pass++;
            }
            return true;
        }

        /// <summary>Renders the rest of the image.</summary>
        public void RenderAll() {
            while (RenderNextRow()) { }
        }
    }
}
