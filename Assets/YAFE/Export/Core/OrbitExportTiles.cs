using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;
using YAFE.Compute;
using YAFE.Localization;

namespace YAFE.Export {

    /// Orbit image export at the export size: a new accumulation of the view at Width x Height (the export view
    /// contains the screen view, ExportGeometry.CpuExportParams), with the view's noise target, time limit, exposure
    /// and gamma. Backends as the view uses them: sampler threads on desktop (BuddhabrotJob, its histograms are not
    /// pooled), the Web Worker pool on WebGL (BuddhabrotWebWorkers; a failed or lost pool hands the sampling to the
    /// main thread, the counts stay), else the main thread within a frame budget. About every SnapshotSeconds the
    /// render takes the totals, measures the noise and sets a new importance table; it ends when the noise reaches
    /// the target or at the time limit, and writes the tone-mapped counts as RGB24 (row 0 at the bottom).
    public sealed class OrbitExportTiles : ITiledRenderer {

        public int Width { get; }
        public int Height { get; }
        public float Progress { get; private set; }
        public string Error { get; private set; }

        public BuddhabrotParams Params { get; }
        public OrbitExportView View { get; }
        /// Sampler threads on desktop.
        public int Threads { get; }
        /// Backend that sampled ("CPU n threads", "Web Workers xn", "main thread").
        public string Backend { get; private set; }
        public long Samples { get; private set; }
        public double Noise { get; private set; } = double.PositiveInfinity;
        /// "converged", "time limit", "failed" or "cancelled" (Dispose during the render) once the render has ended;
        /// null before.
        public string Stop { get; private set; }
        /// Time of the accumulation (without the tone map), in milliseconds.
        public double AccumulateMs { get; private set; }
        /// Measurements of the noise (snapshots) so far.
        public int Snapshots { get; private set; }

        public bool AllowWorkers = true;
        public bool AllowThreads = true;
        public float WorkerStallSeconds = 10f;

        BuddhabrotJob job;
        int web;
        bool began;
        bool holdsWorkers;
        bool disposed;

        public OrbitExportTiles(in BuddhabrotParams p, OrbitExportView view) {
            Params = p;
            View = view ?? throw new ArgumentNullException(nameof(view));
            Width = p.Width;
            Height = p.Height;
            Threads = OrbitExport.ThreadsFor(in p, view.Threads);
        }

        public string Description {
            get {
                var inv = CultureInfo.InvariantCulture;
                return BuddhabrotModes.NameOf(Params.Mode) + " accumulated at " + Width + "x" + Height + " until noise " +
                       View.TargetNoise.ToString("0.###", inv) + " or " + View.MaxSeconds.ToString("0.#", inv) + " s";
            }
        }

        public IEnumerator Render(byte[] rgb) {
            if (rgb == null || rgb.LongLength < ExportGeometry.RgbBytes(Width, Height)) {
                Error = "image buffer too small";
                yield break;
            }
            if (disposed) yield break;
            BuddhabrotParams p = Params;
            BuddhabrotImage image = NewImage(in p);
            if (image == null) {
                Error = Loc.T("there is not enough memory for the orbits of an image of {0} × {1}", Width, Height);
                yield break;
            }
            began = true;
            OrbitExport.Began();
            var watch = Stopwatch.StartNew();
            if (AllowThreads && OrbitExport.ManagedThreadsAvailable) {
                job = new BuddhabrotJob(in p, Threads, false).Start();
                Backend = "CPU " + job.ThreadCount + " threads";
            } else if (AllowWorkers && BuddhabrotWebWorkers.IsAvailable) {
                web = BuddhabrotWebWorkers.Start(in p);
                if (web != 0) {
                    holdsWorkers = true;
                    OrbitExport.TookWorkers();
                    Backend = "Web Workers x" + BuddhabrotWebWorkers.WorkerCount;
                }
            }
            if (Backend == null) Backend = "main thread";
            UnityEngine.Debug.Log("[YAFE-Export] orbit " + BuddhabrotModes.NameOf(p.Mode) + " " + Width + "x" + Height +
                                  " iters=" + p.MaxIters + " start backend=" + Backend);

            var watchdog = new WorkerStallWatchdog(WorkerStallSeconds);
            BuddhabrotCellTable mainTable = null;
            int tableVersion = 0;
            double[] orbitX = null, orbitY = null;
            uint mainBatch = 0;
            int mainSamples = 16;
            int lastResults = 0;
            double snapshotMs = Math.Max(0.05, View.SnapshotSeconds) * 1000.0;
            double maxMs = Math.Max(0.0, View.MaxSeconds) * 1000.0;
            double nextSnapshotMs = Math.Min(snapshotMs, 250.0);
            int step = 0;                 // snapshot without threads: 1 = counts collected, the noise follows
            Task task = null;
            string stop = null;
            var frame = new Stopwatch();
            var batchWatch = new Stopwatch();

            while (true) {
                frame.Restart();
                // Web Workers: a failed, stalled or lost job (the pool serves one job at a time) hands the sampling
                // to the main thread; the counts collected so far stay.
                if (web != 0) {
                    bool stalled = watchdog.Tick(BuddhabrotWebWorkers.PoolActivity(), Time.unscaledDeltaTime);
                    BuddhabrotWebWorkers.JobState state = BuddhabrotWebWorkers.State(web);
                    if (state != BuddhabrotWebWorkers.JobState.Running || stalled) {
                        UnityEngine.Debug.LogWarning("[YAFE-Export] orbit export: Web Worker job #" + web +
                                                     (stalled ? " stalled" : " ended (state " + state + ")") + "; the main thread goes on.");
                        ReleaseWorkers();
                        Backend = "main thread (Web Workers failed)";
                        mainBatch = 0x80000000u;   // streams that the workers did not use
                        step = 0;
                    }
                }
                if (job != null && job.Error != null) {
                    UnityEngine.Debug.LogException(job.Error);
                    Error = "orbit accumulation failed: " + job.Error.GetBaseException().Message;
                    stop = "failed";
                    break;
                }

                // Main thread: batches until the frame budget is spent.
                if (job == null && web == 0) {
                    if (orbitX == null) {
                        orbitX = new double[p.MaxIters];
                        orbitY = new double[p.MaxIters];
                    }
                    do {
                        batchWatch.Restart();
                        image.RunBatch(mainTable, mainBatch++, mainSamples, orbitX, orbitY);
                        double batchMs = batchWatch.Elapsed.TotalMilliseconds;
                        if (batchMs < 0.5 && mainSamples < 65536) mainSamples *= 2;
                        else if (batchMs > 2.0 && mainSamples > 1) mainSamples /= 2;
                    } while (frame.Elapsed.TotalMilliseconds < View.MainThreadBudgetMs);
                }

                double nowMs = watch.Elapsed.TotalMilliseconds;
                bool snapshot = false;
                if (job != null) {
                    // Threads: a pool task merges the thread histograms and measures the noise.
                    if (task == null && nowMs >= nextSnapshotMs) {
                        BuddhabrotJob sampler = job;
                        task = Task.Run(() => { sampler.Collect(image); image.UpdateNoise(); });
                    }
                    if (task != null && task.IsCompleted) {
                        if (task.IsFaulted) {
                            UnityEngine.Debug.LogException(task.Exception);
                            Error = "orbit accumulation failed: " + task.Exception.GetBaseException().Message;
                            stop = "failed";
                            break;
                        }
                        task = null;
                        snapshot = true;
                    }
                } else if (step == 0) {
                    // No threads: the counts in one frame, the noise in the next.
                    if (nowMs >= nextSnapshotMs) {
                        bool counts;
                        if (web != 0) {
                            int results = BuddhabrotWebWorkers.Results(web);
                            counts = results != lastResults && BuddhabrotWebWorkers.Collect(web, image);
                            if (counts) lastResults = results;
                        } else {
                            counts = image.Samples > 0;
                        }
                        if (counts) step = 1;
                    }
                } else {
                    image.UpdateNoise();
                    step = 0;
                    snapshot = true;
                }

                if (snapshot) {
                    Snapshots++;
                    Samples = image.Samples;
                    Noise = image.Noise;
                    nextSnapshotMs = watch.Elapsed.TotalMilliseconds + snapshotMs;
                    BuddhabrotCellTable table = BuddhabrotCellTable.FromStats(image.CellCost, image.CellHits, image.Samples, ++tableVersion);
                    if (table != null) {
                        if (job != null) job.SetTable(table);
                        else if (web != 0) BuddhabrotWebWorkers.SetTable(web, table);
                        else mainTable = table;
                    }
                    if (image.Noise <= View.TargetNoise) stop = "converged";
                }
                double elapsed = watch.Elapsed.TotalMilliseconds;
                // The last 2 % are the tone map.
                Progress = 0.98f * (float)OrbitExport.ProgressOf(Noise, View.TargetNoise, elapsed, maxMs);
                // At the time limit a snapshot in progress finishes first; its counts are the image.
                if (stop == null && elapsed >= maxMs && task == null && step == 0 && Snapshots > 0) stop = "time limit";
                if (stop != null) break;
                yield return null;
                // Dispose (a cancelled export) has stopped the samplers and ended the render.
                if (disposed) yield break;
            }

            AccumulateMs = watch.Elapsed.TotalMilliseconds;
            // The samplers stop. Sampler threads end their batches and the image takes their exact totals: a snapshot
            // reads the histograms while the threads write them, so a point and its mirror image can fall on either
            // side of the copy. Web Workers and the main thread: the image is the counts of the last snapshot.
            BuddhabrotJob last = stop == "failed" ? null : job;
            StopSamplers();
            Stop = stop;
            if (stop == "failed") {
                End();
                yield break;
            }
            if (last != null) {
                var wait = Stopwatch.StartNew();
                while (!last.IsCompleted && wait.Elapsed.TotalSeconds < 10.0) {
                    yield return null;
                    if (disposed) yield break;
                }
                if (!last.IsCompleted) {
                    UnityEngine.Debug.LogWarning("[YAFE-Export] orbit export: the sampler threads did not end within 10 s; the image is the last snapshot.");
                    last = null;
                }
            }

            // Tone map: reference levels and RGB24 (a pool task on desktop, two frames otherwise).
            BuddhabrotTone tone = View.Tone;
            if (OrbitExport.ManagedThreadsAvailable) {
                // The noise stays the measure that stopped the accumulation; the last batches only lower it.
                Task map = Task.Run(() => {
                    if (last != null) last.Collect(image);
                    image.UpdateReferences();
                    image.ToneMapRgb24(tone, rgb);
                });
                while (!map.IsCompleted) {
                    yield return null;
                    if (disposed) yield break;
                }
                if (map.IsFaulted) {
                    UnityEngine.Debug.LogException(map.Exception);
                    Error = "tone map failed: " + map.Exception.GetBaseException().Message;
                    End();
                    yield break;
                }
            } else {
                image.UpdateReferences();
                yield return null;
                if (disposed) yield break;
                image.ToneMapRgb24(tone, rgb);
            }
            Samples = image.Samples;
            Progress = 1f;
            End();
            var inv = CultureInfo.InvariantCulture;
            UnityEngine.Debug.Log("[YAFE-Export] orbit " + BuddhabrotModes.NameOf(p.Mode) + " " + Width + "x" + Height +
                                  " backend=" + Backend + " stop=" + stop + " samples=" + Samples + " noise=" + Noise.ToString("F4", inv) +
                                  " target=" + View.TargetNoise.ToString("F4", inv) + " snapshots=" + Snapshots +
                                  " accumulateMs=" + AccumulateMs.ToString("F0", inv) + " " + View.Tone);
        }

        static BuddhabrotImage NewImage(in BuddhabrotParams p) {
            try {
                return new BuddhabrotImage(in p, false);
            } catch (OutOfMemoryException) {
                return null;
            }
        }

        void StopSamplers() {
            if (job != null) {
                job.Cancel();
                job = null;
            }
            ReleaseWorkers();
        }

        void ReleaseWorkers() {
            if (web != 0) {
                BuddhabrotWebWorkers.Cancel(web);
                web = 0;
            }
            if (holdsWorkers) {
                holdsWorkers = false;
                OrbitExport.GaveBackWorkers();
            }
        }

        void End() {
            if (!began) return;
            began = false;
            OrbitExport.Ended();
            OrbitExport.Last = this;
        }

        /// Stops the samplers; a render in progress ends at its next step ("cancelled").
        public void Dispose() {
            disposed = true;
            StopSamplers();
            if (Stop == null && began) Stop = "cancelled";
            End();
        }
    }
}
