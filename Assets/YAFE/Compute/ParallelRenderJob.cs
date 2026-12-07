using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace YAFE.Compute {

    /// <summary>
    /// Desktop/editor backend: renders a KernelParams image with row-band parallelism.
    /// The job runs the passes of a <see cref="ProgressivePlan"/> one after the other (one pass = today's full
    /// render). In each pass the sample rows are split into bands and Parallel.For renders the bands; bands of
    /// one pass paint disjoint pixel rows of the shared buffer. Cancellation is checked before every row.
    /// After the first pass (<see cref="PassesDone"/> &gt;= 1) the buffer holds a complete image at any moment,
    /// so the owner can show it while the later passes refine it; the buffer is exact when the job succeeded.
    /// Not usable on WebGL: managed threads do not run there (see WebWorkerRenderer).
    /// </summary>
    public sealed class ParallelRenderJob {

        public readonly KernelParams Params;
        public readonly Color32[] Pixels;
        /// <summary>Pixel rows per band. Bands of the last pass have this many rows.</summary>
        public readonly int RowsPerBand;
        /// <summary>Bands of the last (full-resolution) pass.</summary>
        public readonly int BandCount;
        /// <summary>Block size of each pass; { 1 } is one full-resolution pass.</summary>
        public readonly int[] Steps;

        private readonly CancellationTokenSource cts = new CancellationTokenSource();
        private readonly int totalPixels;
        private int pixelsDone;
        private int passesDone;
        private Task task;

        /// <summary>Rows per band. Small bands balance the uneven cost of fractal rows across cores.</summary>
        public const int DefaultRowsPerBand = 8;

        public ParallelRenderJob(KernelParams p, Color32[] pixels = null, int rowsPerBand = DefaultRowsPerBand, int[] steps = null) {
            Params = p;
            totalPixels = p.Width * p.Height;
            if (pixels != null && pixels.Length < totalPixels) throw new ArgumentException("Pixel buffer too small.", nameof(pixels));
            if (steps != null && !ProgressivePlan.IsValid(steps)) throw new ArgumentException("Invalid pass steps.", nameof(steps));
            Pixels = pixels ?? new Color32[totalPixels];
            RowsPerBand = Math.Max(1, rowsPerBand);
            BandCount = (p.Height + RowsPerBand - 1) / RowsPerBand;
            Steps = steps ?? ProgressivePlan.SinglePass;
        }

        /// <summary>Starts the job on the thread pool and returns immediately.</summary>
        public ParallelRenderJob Start() {
            if (task != null) throw new InvalidOperationException("Job already started.");
            task = Task.Run(() => Run());
            return this;
        }

        /// <summary>Runs the job and blocks the caller until it ends (benchmarks, tests).</summary>
        public void RunBlocking() {
            if (task != null) throw new InvalidOperationException("Job already started.");
            Run();
        }

        private void Run() {
            ParallelOptions po = new ParallelOptions { CancellationToken = cts.Token };
            try {
                for (int pass = 0; pass < Steps.Length; pass++) {
                    int step = Steps[pass];
                    int prevStep = ProgressivePlan.PrevStep(Steps, pass);
                    int sampleRows = ProgressivePlan.SampleCount(Params.Height, step);
                    // A band covers about RowsPerBand pixel rows in every pass.
                    int rowsPerBand = Math.Max(1, RowsPerBand / step);
                    int bands = (sampleRows + rowsPerBand - 1) / rowsPerBand;
                    Parallel.For(0, bands, po, (band, state) => RenderBand(step, prevStep, band * rowsPerBand,
                                 Math.Min((band + 1) * rowsPerBand, sampleRows), state));
                    // A band that saw the cancellation stops the loop without an exception.
                    if (cts.IsCancellationRequested) return;
                    Volatile.Write(ref passesDone, pass + 1);
                }
            } catch (OperationCanceledException) {
                // Cancelled: the caller discards the partial buffer.
            }
        }

        private void RenderBand(int step, int prevStep, int rowStart, int rowEnd, ParallelLoopState state) {
            CancellationToken token = cts.Token;
            KernelParams p = Params;
            for (int row = rowStart; row < rowEnd; row++) {
                if (token.IsCancellationRequested) {
                    state.Stop();
                    return;
                }
                int evaluated = FractalKernel.RenderPassRow(in p, step, prevStep, row, Pixels);
                Interlocked.Add(ref pixelsDone, evaluated);
            }
        }

        public void Cancel() {
            cts.Cancel();
        }

        public bool IsCancelled {
            get { return cts.IsCancellationRequested; }
        }

        /// <summary>True once the worker threads have stopped (finished, cancelled or failed).</summary>
        public bool IsCompleted {
            get { return task == null ? PixelsDone >= totalPixels : task.IsCompleted; }
        }

        /// <summary>True when every pixel was rendered and the job was not cancelled.</summary>
        public bool Succeeded {
            get { return IsCompleted && !IsCancelled && PixelsDone >= totalPixels; }
        }

        public Exception Error {
            get { return task != null ? task.Exception : null; }
        }

        /// <summary>Pixels evaluated so far (every pixel is evaluated one time; Width * Height at the end).</summary>
        public int PixelsDone {
            get { return Volatile.Read(ref pixelsDone); }
        }

        /// <summary>
        /// Evaluated pixels counted in pixel rows (Height at the end). In a one-pass job this is the number of
        /// rows that are complete. Callers that render one pass and show a row count use it (the tiled export).
        /// </summary>
        public int RowsDone {
            get { return Params.Width > 0 ? PixelsDone / Params.Width : 0; }
        }

        /// <summary>Passes that are complete. From 1 on, <see cref="Pixels"/> holds a complete image.</summary>
        public int PassesDone {
            get { return Volatile.Read(ref passesDone); }
        }

        /// <summary>Block size of the last complete pass (1 = final image); 0 before the first pass is complete.</summary>
        public int Block {
            get {
                int done = PassesDone;
                return done > 0 ? Steps[done - 1] : 0;
            }
        }

        public float Progress {
            get { return (float) PixelsDone / totalPixels; }
        }
    }
}
