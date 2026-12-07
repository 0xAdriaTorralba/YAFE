using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.Export {

    /// 2D CPU export: renders the image in full-width bands with the pure kernel (YAFE.Compute), through its public
    /// API only. Backend per band, as the CPU page uses them: Web Workers on WebGL (WebWorkerRenderer), managed
    /// threads on desktop (ParallelRenderJob), else one thread within a frame budget.
    public sealed class CpuFractalTiles : ITiledRenderer {

        public int Width { get; }
        public int Height { get; }
        public float Progress { get; private set; }
        public string Error { get; private set; }

        /// Kernel parameters of the whole export image.
        public KernelParams Full { get; }
        public IReadOnlyList<PixelRect> Bands { get { return bands; } }
        /// Backend of the last band ("Web Workers", "threads", "single thread").
        public string Backend { get; private set; }

        public bool AllowWorkers = true;
        public bool AllowThreads = true;
        public float SingleThreadBudgetMs = 25f;
        public float WorkerStallSeconds = 10f;

        readonly List<PixelRect> bands;
        ParallelRenderJob parallelJob;
        int webJob;

        /// screen: kernel parameters of the on-screen render (FractalCPU.BuildParams). bandRows 0 = automatic.
        public CpuFractalTiles(KernelParams screen, int width, int height, int bandRows = 0)
            : this(ExportGeometry.CpuExportParams(screen, width, height), bandRows, true) {
        }

        CpuFractalTiles(KernelParams full, int bandRows, bool unused) {
            Full = full;
            Width = full.Width;
            Height = full.Height;
            int rows = bandRows > 0 ? Math.Min(bandRows, Height) : ExportGeometry.CpuBandRows(Width, Height);
            bands = ExportGeometry.Bands(Width, Height, rows);
        }

        /// Renders the given whole-image parameters as they are (tests compare it with a one-pass render).
        public static CpuFractalTiles FromExportParams(KernelParams full, int bandRows = 0) {
            return new CpuFractalTiles(full, bandRows, true);
        }

        public string Description {
            get { return "CPU, " + bands.Count + (bands.Count == 1 ? " band" : " bands") + " of up to " + bands[0].Height + " rows"; }
        }

        static bool ManagedThreadsAvailable {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        public IEnumerator Render(byte[] rgb) {
            if (rgb == null || rgb.LongLength < ExportGeometry.RgbBytes(Width, Height)) {
                Error = "image buffer too small";
                yield break;
            }
            int maxRows = 0;
            foreach (var b in bands) maxRows = Math.Max(maxRows, b.Height);
            Color32[] pixels = null;
            byte[] raw = null;
            int rowsDone = 0;

            foreach (PixelRect band in bands) {
                KernelParams p = ExportGeometry.CpuBandParams(Full, band.Y, band.Height);
                bool done = false;

                if (AllowWorkers && WebWorkerRenderer.IsAvailable) {
                    int job = WebWorkerRenderer.Start(p);
                    webJob = job;
                    var state = job != 0 ? WebWorkerRenderer.State(job) : WebWorkerRenderer.JobState.Failed;
                    var watchdog = new WorkerStallWatchdog(WorkerStallSeconds);
                    while (state == WebWorkerRenderer.JobState.Running) {
                        SetProgress(rowsDone, band.Height * Mathf.Clamp01(WebWorkerRenderer.Progress(job)));
                        if (watchdog.Tick(WebWorkerRenderer.PoolActivity(), Time.unscaledDeltaTime)) {
                            UnityEngine.Debug.LogWarning("[YAFE-Export] Web Worker pool returned no band for " + WorkerStallSeconds + " s; this band renders on one thread.");
                            state = WebWorkerRenderer.JobState.Failed;
                            break;
                        }
                        yield return null;
                        state = WebWorkerRenderer.State(job);
                    }
                    if (state == WebWorkerRenderer.JobState.Done) {
                        int bytes = p.Width * p.Height * 4;
                        if (raw == null) raw = new byte[Width * maxRows * 4];
                        if (bytes <= raw.Length && WebWorkerRenderer.CopyResult(job, raw)) {
                            TileStitcher.CopyRgba(raw, p.Width * 4, band, rgb, Width);
                            done = true;
                            Backend = "Web Workers";
                        }
                    }
                    if (!done) WebWorkerRenderer.Cancel(job);
                    webJob = 0;
                }

                if (!done && AllowThreads && ManagedThreadsAvailable) {
                    if (pixels == null) pixels = new Color32[Width * maxRows];
                    var job = new ParallelRenderJob(p, pixels).Start();
                    parallelJob = job;
                    while (!job.IsCompleted) {
                        SetProgress(rowsDone, job.RowsDone);
                        yield return null;
                    }
                    parallelJob = null;
                    if (job.Error != null) {
                        Error = "CPU render failed: " + job.Error.GetBaseException().Message;
                        yield break;
                    }
                    if (job.Succeeded) {
                        TileStitcher.CopyColor32(pixels, band, rgb, Width);
                        done = true;
                        Backend = "threads";
                    } else {
                        // A cancelled job can still finish its current row: never reuse its buffer.
                        pixels = null;
                    }
                }

                if (!done) {
                    if (pixels == null) pixels = new Color32[Width * maxRows];
                    int row = 0;
                    var watch = Stopwatch.StartNew();
                    while (row < p.Height) {
                        FractalKernel.RenderRow(in p, row, pixels);
                        row++;
                        if (row < p.Height && watch.Elapsed.TotalMilliseconds >= SingleThreadBudgetMs) {
                            SetProgress(rowsDone, row);
                            yield return null;
                            watch.Reset();
                            watch.Start();
                        }
                    }
                    TileStitcher.CopyColor32(pixels, band, rgb, Width);
                    Backend = "single thread";
                }

                rowsDone += band.Height;
                SetProgress(rowsDone, 0f);
            }
        }

        void SetProgress(int rowsDone, float bandRows) {
            Progress = Mathf.Clamp01((rowsDone + bandRows) / Height);
        }

        public void Dispose() {
            if (parallelJob != null) {
                parallelJob.Cancel();
                parallelJob = null;
            }
            if (webJob != 0) {
                WebWorkerRenderer.Cancel(webJob);
                webJob = 0;
            }
        }
    }
}
