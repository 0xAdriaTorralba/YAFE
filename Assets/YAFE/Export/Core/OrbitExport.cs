using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using YAFE.Compute;
using YAFE.Localization;

namespace YAFE.Export {

    /// Orbit view of an export: what the view that shows an orbit image (Buddhabrot, Anti-Buddhabrot, Nebulabrot)
    /// tells the export. An export of that view accumulates the orbits again at the export size with these settings.
    public sealed class OrbitExportView {
        public BuddhabrotMode Mode;
        /// Exposure and gamma of the view.
        public BuddhabrotTone Tone = BuddhabrotTone.Default;
        /// Display noise at which the accumulation ends (BuddhabrotToneMap.Noise), as in the view.
        public double TargetNoise = 0.015;
        /// The accumulation ends after this many seconds, converged or not.
        public float MaxSeconds = 60f;
        /// Time between two measurements of the noise (and new importance tables).
        public float SnapshotSeconds = 0.5f;
        /// Sampler threads on desktop (0 = one per core but one), as in the view; the export uses fewer when their
        /// histograms would pass OrbitExport.SamplerBudgetBytes.
        public int Threads;
        /// Sampling time on the main thread per frame without threads or Web Workers, in milliseconds.
        public float MainThreadBudgetMs = 8f;
        public uint Seed = 1u;
        /// The orbit image on the screen (RGBA, row 0 at the bottom, ScreenWidth x ScreenHeight), for exports above
        /// the size limit; null or returning null when the view has no finished image.
        public Func<Color32[]> ScreenImage;
        public int ScreenWidth;
        public int ScreenHeight;
    }

    /// A view that can show an orbit image (FractalCPU registers itself).
    public interface IOrbitExportSource {
        /// The orbit view of the export of <paramref name="screen"/> (the kernel parameters that the export button
        /// passes to CpuFractalTiles), or null when this source does not show that view as an orbit image.
        OrbitExportView OrbitViewOf(in KernelParams screen);
    }

    /// Export of orbit images. CpuFractalTiles asks CreateRenderer first: when a registered source shows the view as
    /// an orbit image, the export is that orbit image, not the escape-time image of the same parameters.
    ///  - Up to MaxPixels: a new accumulation at the export size (OrbitExportTiles), with the noise target and the
    ///    time limit of the view; the progress follows the noise.
    ///  - Above it: the orbit image of the screen at its own size (OrbitScreenTiles); the log line of the export says
    ///    so. The orbit counts need a full histogram per sampler thread or Web Worker and two halves, which does not
    ///    fit in memory for 8K and 16K.
    public static class OrbitExport {

        /// Largest export, in pixels, that accumulates its own orbit image on desktop (4K).
        public const long DesktopMaxPixels = 3840L * 2160L;
        /// Largest export on WebGL (1080p): every Web Worker keeps a histogram of the image in browser memory.
        public const long WebMaxPixels = 1920L * 1080L;

        /// Limit of this platform; tests can lower it.
        public static long MaxPixels = ManagedThreadsAvailable ? DesktopMaxPixels : WebMaxPixels;

        /// Memory of the per-thread histograms of one export job; the job uses fewer threads when they would need
        /// more (4K Nebulabrot: 100 MB per thread).
        public static long SamplerBudgetBytes = 512L * 1024L * 1024L;

        static readonly List<IOrbitExportSource> sources = new List<IOrbitExportSource>();
        static int running;
        static int webJobs;

        /// The last orbit export that ended (tests, logs).
        public static OrbitExportTiles Last { get; internal set; }
        /// The last export above the limit (tests, logs).
        public static OrbitScreenTiles LastScreen { get; internal set; }

        public static bool ManagedThreadsAvailable {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        /// Orbit exports that have started and not ended.
        public static int Running { get { return running; } }

        /// True while an orbit export samples on the Web Worker pool (BuddhabrotWebWorkers serves one job at a time:
        /// a view that starts its own job then samples on the main thread instead).
        public static bool HoldsWebWorkers { get { return webJobs > 0; } }

        internal static void Began() { running++; }
        internal static void Ended() { running = Math.Max(0, running - 1); }
        internal static void TookWorkers() { webJobs++; }
        internal static void GaveBackWorkers() { webJobs = Math.Max(0, webJobs - 1); }

        public static void Register(IOrbitExportSource source) {
            if (source != null && !sources.Contains(source)) sources.Add(source);
        }

        public static void Unregister(IOrbitExportSource source) {
            sources.Remove(source);
        }

        /// The orbit view of <paramref name="screen"/> from the registered sources, or null.
        public static OrbitExportView ViewOf(in KernelParams screen) {
            for (int i = sources.Count - 1; i >= 0; i--) {
                IOrbitExportSource s = sources[i];
                if (s == null || (s is UnityEngine.Object o && o == null)) {
                    sources.RemoveAt(i);
                    continue;
                }
                OrbitExportView view = s.OrbitViewOf(in screen);
                if (view != null) return view;
            }
            return null;
        }

        /// The renderer of an export of <paramref name="screen"/> at width x height when a source shows that view as
        /// an orbit image; null otherwise (the escape-time export).
        public static ITiledRenderer CreateRenderer(in KernelParams screen, int width, int height) {
            OrbitExportView view = ViewOf(in screen);
            if (view == null) return null;
            if ((long)width * height > MaxPixels) {
                var fallback = new OrbitScreenTiles(view, width, height);
                UnityEngine.Debug.LogWarning("[YAFE-Export] " + fallback.Description);
                LastScreen = fallback;
                return fallback;
            }
            KernelParams full = ExportGeometry.CpuExportParams(screen, width, height);
            BuddhabrotParams p = BuddhabrotParams.FromKernel(in full, view.Mode, view.Seed);
            return new OrbitExportTiles(in p, view);
        }

        /// Sampler threads of an export job: the view's number (0 = BuddhabrotJob.DefaultThreadCount), fewer when their
        /// histograms would pass SamplerBudgetBytes, at least 2 (two halves).
        public static int ThreadsFor(in BuddhabrotParams p, int requested) {
            int threads = requested > 0 ? requested : BuddhabrotJob.DefaultThreadCount;
            long perThread = Math.Max(1L, (long)p.HistogramLength * sizeof(float));
            long fit = SamplerBudgetBytes / perThread;
            return (int)Math.Max(2L, Math.Min(threads, fit));
        }

        /// Share of the work done: (target / noise)^2 (noise falls as 1 / sqrt(samples)) or the share of the time
        /// limit, whichever is larger; below 1 until the end.
        public static double ProgressOf(double noise, double targetNoise, double elapsedMs, double maxMs) {
            double byNoise = noise > 0.0 && !double.IsInfinity(noise) && !double.IsNaN(noise)
                ? Math.Min(1.0, Math.Pow(targetNoise / noise, 2.0)) : 0.0;
            double byTime = maxMs > 0.0 ? elapsedMs / maxMs : 0.0;
            return Math.Min(0.99, Math.Max(0.0, Math.Max(byNoise, byTime)));
        }

        internal static string Size(long pixels) {
            if (pixels == DesktopMaxPixels) return "3840x2160";
            if (pixels == WebMaxPixels) return "1920x1080";
            return pixels.ToString("N0") + " pixels";
        }
    }

    /// Export above OrbitExport.MaxPixels: the orbit image of the screen at its own size.
    public sealed class OrbitScreenTiles : ITiledRenderer {

        public int Width { get; }
        public int Height { get; }
        public float Progress { get; private set; }
        public string Error { get; private set; }
        public string Description { get; }
        /// The same for the user, in the language in use.
        public string Notice {
            get { return Loc.T("Orbit images have a limit of {0}: this is the {1} image of the screen.", OrbitExport.Size(OrbitExport.MaxPixels), Width + "x" + Height); }
        }
        /// The size that the export asked for.
        public int RequestedWidth { get; }
        public int RequestedHeight { get; }

        readonly OrbitExportView view;

        public OrbitScreenTiles(OrbitExportView view, int requestedWidth, int requestedHeight) {
            this.view = view;
            RequestedWidth = requestedWidth;
            RequestedHeight = requestedHeight;
            Width = Math.Max(1, view.ScreenWidth);
            Height = Math.Max(1, view.ScreenHeight);
            Description = requestedWidth + "x" + requestedHeight + " is above the " + OrbitExport.Size(OrbitExport.MaxPixels) +
                          " limit of orbit exports: this is the " + Width + "x" + Height + " " + BuddhabrotModes.NameOf(view.Mode) +
                          " image of the screen";
        }

        public IEnumerator Render(byte[] rgb) {
            if (rgb == null || rgb.LongLength < ExportGeometry.RgbBytes(Width, Height)) {
                Error = "image buffer too small";
                yield break;
            }
            Color32[] pixels = view.ScreenImage != null ? view.ScreenImage() : null;
            if (pixels == null || pixels.Length < Width * Height) {
                Error = "the view has no " + BuddhabrotModes.NameOf(view.Mode) + " image yet";
                yield break;
            }
            for (int i = 0, o = 0; i < Width * Height; i++, o += 3) {
                rgb[o] = pixels[i].r;
                rgb[o + 1] = pixels[i].g;
                rgb[o + 2] = pixels[i].b;
            }
            Progress = 1f;
        }

        public void Dispose() {
        }
    }
}
