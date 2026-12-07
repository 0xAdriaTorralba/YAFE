using System;

namespace YAFE.Compute {

    /// <summary>
    /// Pass schedule of a progressive render: a list of block sizes ("steps") such as 8, 4, 2, 1.
    /// The pass with step s evaluates the pixels whose x and y are multiples of s, minus the pixels an earlier
    /// pass evaluated, and paints each result as a block of s x s pixels centred on its pixel. So the first pass
    /// gives a coarse image of the whole view and every later pass makes it finer.
    ///
    /// Every pixel is evaluated one time, at its own full-resolution coordinate (KernelParams.PixelX / PixelY),
    /// and the last pass has step 1. The finished image is therefore the same as a one-pass render, byte for byte.
    /// The Web Worker port of this geometry is in Assets/Plugins/WebGL/YAFEFractalWorkers.jslib.
    /// </summary>
    public static class ProgressivePlan {

        /// <summary>Block size of the first pass of a full-size view.</summary>
        public const int DefaultCoarsestStep = 8;

        /// <summary>The first pass keeps at least this many samples on the short side of the image.</summary>
        public const int MinCoarseSamples = 32;

        /// <summary>
        /// Renders below this many pixel-iterations (width x height x maxIters, the upper bound of the work)
        /// use one pass: they end in a few milliseconds and a coarse pass would only add work.
        /// </summary>
        public const long CheapWork = 2000000;

        /// <summary>One full-resolution pass (the render without coarse passes).</summary>
        public static int[] SinglePass { get { return new[] { 1 }; } }

        /// <summary>
        /// Steps for an image. Tiny and cheap renders get one pass; other renders start at the largest power of
        /// two that is not above <paramref name="coarsestStep"/> and keeps <see cref="MinCoarseSamples"/> samples
        /// on the short side, and halve down to 1.
        /// </summary>
        public static int[] Steps(int width, int height, int maxIters, int coarsestStep = DefaultCoarsestStep) {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
            long work = (long) width * height * Math.Max(1, maxIters);
            if (work < CheapWork) return SinglePass;
            int shortSide = Math.Min(width, height);
            int step = 1;
            while (step * 2 <= coarsestStep && shortSide / (step * 2) >= MinCoarseSamples) step *= 2;
            int count = 1;
            for (int s = step; s > 1; s /= 2) count++;
            int[] steps = new int[count];
            for (int k = 0; k < count; k++) {
                steps[k] = step;
                step /= 2;
            }
            return steps;
        }

        /// <summary>True when the steps are positive, each one divides the step before it, and the last one is 1.</summary>
        public static bool IsValid(int[] steps) {
            if (steps == null || steps.Length == 0 || steps[steps.Length - 1] != 1) return false;
            for (int k = 0; k < steps.Length; k++) {
                if (steps[k] < 1) return false;
                if (k > 0 && (steps[k] >= steps[k - 1] || steps[k - 1] % steps[k] != 0)) return false;
            }
            return true;
        }

        /// <summary>Step of the pass before pass <paramref name="pass"/>; 0 for the first pass (it has no earlier samples).</summary>
        public static int PrevStep(int[] steps, int pass) {
            return pass > 0 ? steps[pass - 1] : 0;
        }

        /// <summary>Number of samples a pass has along one axis: the multiples of step below size.</summary>
        public static int SampleCount(int size, int step) {
            return (size + step - 1) / step;
        }

        /// <summary>True when the pixel was not evaluated by the pass with step <paramref name="prevStep"/> or an earlier one.</summary>
        public static bool IsNewSample(int x, int y, int prevStep) {
            return prevStep == 0 || x % prevStep != 0 || y % prevStep != 0;
        }

        /// <summary>Samples that the pass evaluates in one of its sample rows (pixel row = sampleRow * step).</summary>
        public static int NewSamplesInRow(int width, int step, int prevStep, int sampleRow) {
            int cols = SampleCount(width, step);
            if (prevStep != 0 && (sampleRow * step) % prevStep == 0) cols -= SampleCount(width, prevStep);
            return cols;
        }

        /// <summary>Samples that the pass evaluates in the whole image.</summary>
        public static long NewSamples(int width, int height, int step, int prevStep) {
            long all = (long) SampleCount(width, step) * SampleCount(height, step);
            if (prevStep != 0) all -= (long) SampleCount(width, prevStep) * SampleCount(height, prevStep);
            return all;
        }

        /// <summary>
        /// First pixel of the block of sample <paramref name="index"/> along one axis. Blocks are centred on their
        /// sample (pixel index * step) and tile the axis; the first block starts at pixel 0.
        /// </summary>
        public static int BlockStart(int index, int step) {
            return index == 0 ? 0 : index * step - step / 2;
        }

        /// <summary>End (exclusive) of the block of sample <paramref name="index"/>; the last block ends at size.</summary>
        public static int BlockEnd(int index, int step, int size) {
            return index >= SampleCount(size, step) - 1 ? size : (index + 1) * step - step / 2;
        }

        /// <summary>Index of the sample whose block holds the pixel (the nearest sample of the pass grid).</summary>
        public static int SampleIndexOf(int pixel, int step, int size) {
            int index = (pixel + step / 2) / step;
            int last = SampleCount(size, step) - 1;
            return index > last ? last : index;
        }

        /// <summary>
        /// Estimate of the time a running render still needs, in milliseconds, from the pixels evaluated so far.
        /// The passes sample the whole image, so the cost of the evaluated pixels is typical for the rest.
        /// Infinity while nothing is evaluated; 0 when all pixels are evaluated.
        /// </summary>
        public static double RemainingMs(double elapsedMs, long done, long total) {
            if (done >= total) return 0.0;
            if (done <= 0 || elapsedMs <= 0.0) return double.PositiveInfinity;
            return elapsedMs * (total - done) / done;
        }
    }
}
