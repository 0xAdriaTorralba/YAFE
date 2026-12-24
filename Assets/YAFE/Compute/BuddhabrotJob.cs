using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace YAFE.Compute {

    /// <summary>
    /// Desktop/editor backend of the orbit accumulation. Dedicated background threads (below normal priority, one
    /// core left to the main thread) run batches of samples (<see cref="BuddhabrotKernel.RunBatch"/>) into their own
    /// histograms until the job is cancelled; nothing is shared while they count. <see cref="Collect"/> merges the
    /// histograms into a <see cref="BuddhabrotImage"/>: threads 0, 2, 4, ... into half A and threads 1, 3, 5, ... into
    /// half B, so the two halves are independent estimates of the same image (noise estimate). It reads the
    /// histograms while the threads write them; a count can be one batch late, which only matters for the display.
    /// An unpooled job keeps its histograms after its threads have ended: a Collect after <see cref="IsCompleted"/>
    /// gives the exact totals of the finished batches (an export cancels the job, waits and collects once more).
    /// The batch size follows the time per batch (about <see cref="TargetBatchMs"/>), so a cancel ends every thread
    /// within a few milliseconds. Not usable on WebGL: managed threads do not run there (BuddhabrotWebWorkers).
    /// </summary>
    public sealed class BuddhabrotJob {

        public readonly BuddhabrotParams Params;
        public readonly int ThreadCount;

        /// <summary>Wall time of one batch that the threads aim at, in milliseconds.</summary>
        public const double TargetBatchMs = 8.0;
        /// <summary>Limits of the samples of one batch.</summary>
        public const int MinBatch = 8, MaxBatch = 1 << 16;
        private const int FirstBatch = 128;

        private sealed class Worker {
            public float[] Hist;
            public double[] CellCost;
            public double[] CellHits;
            public long Samples;
            public long Hits;
        }

        private readonly Worker[] workers;
        private readonly bool pooled;
        private readonly CancellationTokenSource cts = new CancellationTokenSource();
        private BuddhabrotCellTable table;
        private int nextBatch = -1;
        private int running;
        private bool started;
        private Exception error;

        private static int liveThreads;

        /// <param name="threads">Sampler threads (0 = <see cref="DefaultThreadCount"/>; at least 2).</param>
        /// <param name="pooled">The threads take their histograms from a pool and give them back (a view restarts
        /// with histograms of the same size). False for a one-off job such as an export: the histograms stay with
        /// the job after its threads end (a last Collect reads the exact totals) and go to the garbage collector
        /// with it.</param>
        public BuddhabrotJob(in BuddhabrotParams p, int threads = 0, bool pooled = true) {
            Params = p;
            this.pooled = pooled;
            ThreadCount = threads > 0 ? Math.Max(2, threads) : DefaultThreadCount;
            workers = new Worker[ThreadCount];
            for (int i = 0; i < ThreadCount; i++) workers[i] = new Worker();
        }

        /// <summary>One thread per core but one (the main thread keeps a core), and at least two (two halves).</summary>
        public static int DefaultThreadCount {
            get { return Math.Max(2, Environment.ProcessorCount - 1); }
        }

        /// <summary>Sampler threads of all jobs that have not ended yet (tests check that a cancel stops them).</summary>
        public static int LiveThreads { get { return Volatile.Read(ref liveThreads); } }

        /// <summary>Starts the threads and returns immediately.</summary>
        public BuddhabrotJob Start() {
            if (started) throw new InvalidOperationException("Job already started.");
            started = true;
            running = ThreadCount;
            for (int i = 0; i < ThreadCount; i++) {
                Interlocked.Increment(ref liveThreads);
                var thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "YAFE Buddhabrot " + i };
                thread.Start(i);
            }
            return this;
        }

        public void Cancel() {
            cts.Cancel();
        }

        public bool IsCancelled { get { return cts.IsCancellationRequested; } }

        /// <summary>True once every thread has ended (after a cancel or an error).</summary>
        public bool IsCompleted { get { return started && Volatile.Read(ref running) == 0; } }

        public Exception Error { get { return Volatile.Read(ref error); } }

        /// <summary>Samples of the finished batches, all threads.</summary>
        public long Samples {
            get {
                long s = 0;
                foreach (var w in workers) s += Volatile.Read(ref w.Samples);
                return s;
            }
        }

        /// <summary>Batches that the threads have started, all threads. After a <see cref="Cancel"/> a thread starts one
        /// more batch at most.</summary>
        public int BatchesStarted { get { return Volatile.Read(ref nextBatch) + 1; } }

        /// <summary>
        /// For tests: called by each thread after each of its batches, with the index of the thread, the samples of the
        /// batch, its time in milliseconds and whether the batch was the first with a new table. Set it before
        /// <see cref="Start"/>.
        /// </summary>
        public Action<int, int, double, bool> BatchEnded;

        /// <summary>Samples of the next batch of a thread, after a batch of <paramref name="samples"/> that took
        /// <paramref name="ms"/> milliseconds.</summary>
        public static int NextBatchSamples(int samples, double ms) {
            if (ms < TargetBatchMs * 0.5 && samples < MaxBatch) return Math.Min(MaxBatch, samples * 2);
            if (ms > TargetBatchMs * 2.0 && samples > MinBatch) return Math.Max(MinBatch, (int)(samples * TargetBatchMs / ms));
            return samples;
        }

        /// <summary>
        /// Samples of the first batch with a new table. The table can make a sample much dearer (it moves the samples to
        /// long orbits): the batches start small again, so one batch never runs for long (cancel, fresh snapshots).
        /// </summary>
        public static int BatchSamplesAfterTable(int samples) {
            return Math.Max(MinBatch, samples / 16);
        }

        /// <summary>Importance table of the next batches (null = uniform samples).</summary>
        public BuddhabrotCellTable Table { get { return Volatile.Read(ref table); } }

        public void SetTable(BuddhabrotCellTable t) {
            if (t != null && t.Cells != Params.Cells) throw new ArgumentException("Table of another grid.", nameof(t));
            Volatile.Write(ref table, t);
        }

        /// <summary>
        /// Replaces the counts, sample numbers and cell statistics of <paramref name="image"/> with the totals so far.
        /// Call from one thread at a time; the sampler threads go on.
        /// </summary>
        public void Collect(BuddhabrotImage image) {
            if (image.Params.HistogramLength != Params.HistogramLength || image.Params.Cells != Params.Cells) {
                throw new ArgumentException("Image of another size.", nameof(image));
            }
            bool firstA = true, firstB = true;
            long samplesA = 0, samplesB = 0, hits = 0;
            Array.Clear(image.CellCost, 0, image.CellCost.Length);
            Array.Clear(image.CellHits, 0, image.CellHits.Length);
            for (int i = 0; i < workers.Length; i++) {
                Worker w = workers[i];
                float[] h = Volatile.Read(ref w.Hist);
                if (h == null) continue;
                bool even = (i & 1) == 0;
                // The sample number first: the histogram then holds at least those samples.
                long s = Volatile.Read(ref w.Samples);
                float[] dst = even ? image.A : image.B;
                if (even ? firstA : firstB) {
                    Array.Copy(h, dst, dst.Length);
                    if (even) firstA = false; else firstB = false;
                } else {
                    for (int k = 0; k < dst.Length; k++) dst[k] += h[k];
                }
                double[] cs = w.CellCost, ch = w.CellHits;
                if (cs != null && ch != null) {
                    for (int k = 0; k < cs.Length; k++) {
                        image.CellCost[k] += cs[k];
                        image.CellHits[k] += ch[k];
                    }
                }
                if (even) samplesA += s; else samplesB += s;
                hits += Volatile.Read(ref w.Hits);
            }
            if (firstA) Array.Clear(image.A, 0, image.A.Length);
            if (firstB) Array.Clear(image.B, 0, image.B.Length);
            image.SamplesA = samplesA;
            image.SamplesB = samplesB;
            image.Hits = hits;
        }

        private void Run(object state) {
            int index = (int)state;
            Worker w = workers[index];
            CancellationToken token = cts.Token;
            BuddhabrotParams p = Params;
            float[] hist = null;
            try {
                hist = pooled ? HistogramPool.Rent(p.HistogramLength) : new float[p.HistogramLength];
                double[] cellCost = new double[p.Cells], cellHits = new double[p.Cells];
                double[] orbitX = new double[p.MaxIters], orbitY = new double[p.MaxIters];
                w.CellCost = cellCost;
                w.CellHits = cellHits;
                Volatile.Write(ref w.Hist, hist);
                int batchSamples = FirstBatch;
                BuddhabrotCellTable lastTable = null;
                Stopwatch watch = new Stopwatch();
                while (!token.IsCancellationRequested) {
                    uint batch = (uint)Interlocked.Increment(ref nextBatch);
                    BuddhabrotCellTable t = Volatile.Read(ref table);
                    bool newTable = t != lastTable;
                    if (newTable) {
                        lastTable = t;
                        batchSamples = BatchSamplesAfterTable(batchSamples);
                    }
                    watch.Restart();
                    long hits = BuddhabrotKernel.RunBatch(in p, t, batch, batchSamples, hist, orbitX, orbitY, cellCost, cellHits);
                    double ms = watch.Elapsed.TotalMilliseconds;
                    Interlocked.Add(ref w.Samples, batchSamples);
                    Interlocked.Add(ref w.Hits, hits);
                    BatchEnded?.Invoke(index, batchSamples, ms, newTable);
                    batchSamples = NextBatchSamples(batchSamples, ms);
                }
            } catch (Exception e) {
                Interlocked.CompareExchange(ref error, e, null);
                cts.Cancel();
            } finally {
                // A pooled histogram goes back to the pool for the next job; this job is over and no image reads it
                // again. An unpooled one stays: it holds whole batches only (the token is checked between batches),
                // so a Collect after the end reads the exact totals.
                if (pooled) {
                    Volatile.Write(ref w.Hist, null);
                    if (hist != null) HistogramPool.Return(hist);
                }
                // LiveThreads first: once IsCompleted is true, the count of live threads is already down.
                Interlocked.Decrement(ref liveThreads);
                Interlocked.Decrement(ref running);
            }
        }

        /// <summary>
        /// Reuses the large per-thread histograms from one job to the next (a pan or zoom starts a new job; without
        /// the pool every restart would leave tens of megabytes to the garbage collector). Rented arrays are cleared.
        /// </summary>
        private static class HistogramPool {
            private const int MaxPooled = 48;
            private static readonly object gate = new object();
            private static readonly Dictionary<int, Stack<float[]>> free = new Dictionary<int, Stack<float[]>>();
            private static int pooled;

            public static float[] Rent(int length) {
                float[] a = null;
                lock (gate) {
                    if (free.TryGetValue(length, out var stack) && stack.Count > 0) {
                        a = stack.Pop();
                        pooled--;
                    }
                }
                if (a == null) return new float[length];
                Array.Clear(a, 0, a.Length);
                return a;
            }

            public static void Return(float[] a) {
                lock (gate) {
                    if (pooled >= MaxPooled) return;
                    if (!free.TryGetValue(a.Length, out var stack)) {
                        stack = new Stack<float[]>();
                        free[a.Length] = stack;
                    }
                    stack.Push(a);
                    pooled++;
                }
            }
        }
    }
}
