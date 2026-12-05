using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace YAFE.Compute {

    /// <summary>
    /// Desktop/editor backend: renders a KernelParams image with row-band parallelism.
    /// Each band has its own progress counter (rows done, updated with Interlocked) and writes straight
    /// into the shared pixel buffer (bands never overlap). Cancellation is checked before every row.
    /// Not usable on WebGL: managed threads do not run there (see WebWorkerRenderer).
    /// </summary>
    public sealed class ParallelRenderJob {

        public readonly KernelParams Params;
        public readonly Color32[] Pixels;
        public readonly int BandCount;
        public readonly int RowsPerBand;

        private readonly int[] bandRowsDone;
        private readonly CancellationTokenSource cts = new CancellationTokenSource();
        private Task task;

        /// <summary>Rows per band. Small bands balance the uneven cost of fractal rows across cores.</summary>
        public const int DefaultRowsPerBand = 8;

        public ParallelRenderJob(KernelParams p, Color32[] pixels = null, int rowsPerBand = DefaultRowsPerBand) {
            Params = p;
            int size = p.Width * p.Height;
            if (pixels != null && pixels.Length < size) throw new ArgumentException("Pixel buffer too small.", nameof(pixels));
            Pixels = pixels ?? new Color32[size];
            RowsPerBand = Math.Max(1, rowsPerBand);
            BandCount = (p.Height + RowsPerBand - 1) / RowsPerBand;
            bandRowsDone = new int[BandCount];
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
                Parallel.For(0, BandCount, po, RenderBand);
            } catch (OperationCanceledException) {
                // Cancelled: the caller discards the partial buffer.
            }
        }

        private void RenderBand(int band, ParallelLoopState state) {
            CancellationToken token = cts.Token;
            int start = band * RowsPerBand;
            int end = Math.Min(start + RowsPerBand, Params.Height);
            KernelParams p = Params;
            for (int row = start; row < end; row++) {
                if (token.IsCancellationRequested) {
                    state.Stop();
                    return;
                }
                FractalKernel.RenderRow(in p, row, Pixels);
                Interlocked.Increment(ref bandRowsDone[band]);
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
            get { return task == null ? RowsDone >= Params.Height : task.IsCompleted; }
        }

        /// <summary>True when every row was rendered and the job was not cancelled.</summary>
        public bool Succeeded {
            get { return IsCompleted && !IsCancelled && RowsDone >= Params.Height; }
        }

        public Exception Error {
            get { return task != null ? task.Exception : null; }
        }

        public int RowsDone {
            get {
                int sum = 0;
                for (int b = 0; b < bandRowsDone.Length; b++) {
                    sum += Volatile.Read(ref bandRowsDone[b]);
                }
                return sum;
            }
        }

        public float Progress {
            get { return (float) RowsDone / Params.Height; }
        }
    }
}
