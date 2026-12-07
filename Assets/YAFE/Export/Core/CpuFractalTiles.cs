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
    /// A view that shows an orbit image (Buddhabrot, Anti-Buddhabrot, Nebulabrot) exports that orbit image instead:
    /// the public constructor asks OrbitExport, and this object then forwards to the orbit renderer (Orbit).
    public sealed class CpuFractalTiles : ITiledRenderer {

        public int Width { get { return Orbit != null ? Orbit.Width : width; } }
        public int Height { get { return Orbit != null ? Orbit.Height : height; } }
        public float Progress { get { return Orbit != null ? Orbit.Progress : progress; } }
        public string Error { get { return Orbit != null ? Orbit.Error : error; } }

        /// The orbit image export of the view (OrbitExportTiles at the export size, OrbitScreenTiles above the size
        /// limit); null when the view shows an escape-time image.
        public ITiledRenderer Orbit { get; }

        /// Kernel parameters of the whole export image.
        public KernelParams Full { get; }
        public IReadOnlyList<PixelRect> Bands { get { return bands; } }
        /// Backend of the last band ("Web Workers", "threads", "single thread"), or of the orbit accumulation.
        public string Backend {
            get {
                if (Orbit is OrbitExportTiles orbit) return orbit.Backend;
                if (Orbit != null) return "screen image";
                return backend;
            }
        }

        readonly int width;
        readonly int height;
        float progress;
        string error;
        string backend;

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
            Orbit = OrbitExport.CreateRenderer(in screen, width, height);
        }

        CpuFractalTiles(KernelParams full, int bandRows, bool unused) {
            Full = full;
            width = full.Width;
            height = full.Height;
            int rows = bandRows > 0 ? Math.Min(bandRows, height) : ExportGeometry.CpuBandRows(width, height);
            bands = ExportGeometry.Bands(width, height, rows);
        }

        /// Renders the given whole-image parameters as they are (tests compare it with a one-pass render).
        public static CpuFractalTiles FromExportParams(KernelParams full, int bandRows = 0) {
            return new CpuFractalTiles(full, bandRows, true);
        }

        public string Description {
            get {
                if (Orbit != null) return Orbit.Description;
                return "CPU, " + bands.Count + (bands.Count == 1 ? " band" : " bands") + " of up to " + bands[0].Height + " rows";
            }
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
            return Orbit != null ? Orbit.Render(rgb) : RenderBands(rgb);
        }

        IEnumerator RenderBands(byte[] rgb) {
            if (rgb == null || rgb.LongLength < ExportGeometry.RgbBytes(width, height)) {
                error = "image buffer too small";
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
                        if (raw == null) raw = new byte[width * maxRows * 4];
                        if (bytes <= raw.Length && WebWorkerRenderer.CopyResult(job, raw)) {
                            TileStitcher.CopyRgba(raw, p.Width * 4, band, rgb, width);
                            done = true;
                            backend = "Web Workers";
                        }
                    }
                    if (!done) WebWorkerRenderer.Cancel(job);
                    webJob = 0;
                }

                if (!done && AllowThreads && ManagedThreadsAvailable) {
                    if (pixels == null) pixels = new Color32[width * maxRows];
                    var job = new ParallelRenderJob(p, pixels).Start();
                    parallelJob = job;
                    while (!job.IsCompleted) {
                        SetProgress(rowsDone, job.RowsDone);
                        yield return null;
                    }
                    parallelJob = null;
                    if (job.Error != null) {
                        error = "CPU render failed: " + job.Error.GetBaseException().Message;
                        yield break;
                    }
                    if (job.Succeeded) {
                        TileStitcher.CopyColor32(pixels, band, rgb, width);
                        done = true;
                        backend = "threads";
                    } else {
                        // A cancelled job can still finish its current row: never reuse its buffer.
                        pixels = null;
                    }
                }

                if (!done) {
                    if (pixels == null) pixels = new Color32[width * maxRows];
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
                    TileStitcher.CopyColor32(pixels, band, rgb, width);
                    backend = "single thread";
                }

                rowsDone += band.Height;
                SetProgress(rowsDone, 0f);
            }
        }

        void SetProgress(int rowsDone, float bandRows) {
            progress = Mathf.Clamp01((rowsDone + bandRows) / height);
        }

        public void Dispose() {
            if (Orbit != null) Orbit.Dispose();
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
