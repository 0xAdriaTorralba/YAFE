using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using System;
using TMPro;
using YAFE.Compute;
using YAFE.Export;


/// <summary>
/// Shared CPU renderer for the 2D tab. The math lives in YAFE.Compute.FractalKernel; this class picks
/// the backend and moves the pixels into the texture:
/// - parallel off: single-thread coroutine (time-budgeted rows per frame, image updates as it goes);
/// - parallel on, desktop/editor: row-band System.Threading job (ParallelRenderJob) with real cancellation;
/// - parallel on, WebGL: JavaScript Web Workers (WebWorkerRenderer); falls back to the single-thread path
///   when Workers are not available or the job fails.
///
/// Progressive render (<see cref="progressive"/>): every backend runs the passes of a ProgressivePlan, blocks
/// of 8, 4 and 2 pixels and then the full-resolution pass. The texture gets the coarse image when the first
/// pass is complete (not when the render is about to end, see <see cref="coarseMinRemainingMs"/>) and then
/// the finer states. Every pixel is evaluated one time at its own coordinate, so the finished image is the
/// same as a one-pass render. From the first image on, the texture always holds a complete image of one view
/// (<see cref="ImageSerial"/>, <see cref="ImageBlock"/>, <see cref="TryGetImageWindow"/>).
///
/// Orbit images (Mandelbrot view only, when the algorithm is "Buddhabrot", "Anti-Buddhabrot" or "Nebulabrot"):
/// the render is an orbit accumulation (<see cref="BuddhabrotRoutine"/>) instead of an escape-time render. Sampler
/// threads (desktop), Web Workers (WebGL) or the main thread add orbit counts while the texture shows a new image
/// about every <see cref="buddhabrotSnapshotSeconds"/>; the render ends when the image noise reaches
/// <see cref="buddhabrotTargetNoise"/> (or after <see cref="buddhabrotMaxSeconds"/>, or on
/// <see cref="StopBuddhabrot"/>). <see cref="SetBuddhabrotTone"/> changes exposure and gamma without a restart.
/// The export of an orbit view (1080p and larger) is an orbit image too: the view gives YAFE.Export.OrbitExport its
/// settings (<see cref="OrbitViewOf"/>), and the export accumulates again at its own size.
/// </summary>
public abstract class FractalCPU : Fractal, IOrbitExportSource
{
    // Serialized in the scene on MandelbrotCPU / JuliaCPU (moved here; Unity serializes inherited fields by name).
    public GameObject GOprogressBar;
    public GameObject GOpercentage;

    protected Image progressBar;
    protected TextMeshProUGUI percentage;

    /// <summary>Frame budget of the single-thread coroutine, in milliseconds.</summary>
    public float singleThreadFrameBudgetMs = 25f;

    /// <summary>A Web Worker job that makes no progress for this long is cancelled and rendered on one thread.</summary>
    public float webWorkerStallSeconds = 10f;

    /// <summary>
    /// Shows a coarse image first (blocks of 8, 4 and 2 pixels) and refines it. Off: one full-resolution pass,
    /// as before. The finished image is the same in both modes.
    /// </summary>
    public bool progressive = true;

    /// <summary>
    /// Parallel backends: shortest time between two uploads of an image that is still refining, in milliseconds.
    /// The final image is never delayed.
    /// </summary>
    public float refineIntervalMs = 33f;

    /// <summary>
    /// The first coarse image of a render is shown only when the render still needs at least this many
    /// milliseconds (estimate from the pixels done). A render that ends sooner shows its final image only, so a
    /// fast render does not flash blocks. 0 = always show the coarse image.
    /// </summary>
    public float coarseMinRemainingMs = 50f;

    /// <summary>
    /// Orbit images: display noise (RMS error as a fraction of white, BuddhabrotToneMap.Noise) at which the
    /// accumulation is converged. It then stops and the render is finished. 0.015 is about 4 of 255 grey levels:
    /// at the default view, 0.03 still shows grain in the flat background and 0.02 looks smooth.
    /// </summary>
    public float buddhabrotTargetNoise = 0.015f;

    /// <summary>Orbit images: the accumulation stops after this many seconds, converged or not.</summary>
    public float buddhabrotMaxSeconds = 60f;

    /// <summary>Orbit images: time between two images of a running accumulation, in seconds.</summary>
    public float buddhabrotSnapshotSeconds = 0.5f;

    /// <summary>Orbit images: time from the start of an accumulation to its first image, in seconds.</summary>
    public float buddhabrotFirstImageSeconds = 0.12f;

    /// <summary>Orbit images without threads or Web Workers: sampling time on the main thread per frame, in ms.</summary>
    public float buddhabrotMainThreadBudgetMs = 8f;

    /// <summary>Orbit images on desktop: sampler threads (0 = one per processor core but one).</summary>
    public int buddhabrotThreads = 0;

    /// <summary>Last finished render: wall time in milliseconds and backend description (benchmarks, logs).</summary>
    public double LastRenderMs { get; private set; }
    public string LastRenderBackend { get; private set; }
    /// <summary>Last finished render: time from its start to its first image in the texture, in milliseconds.</summary>
    public double LastFirstImageMs { get; private set; }
    /// <summary>Last finished render: block size of that first image (1 = the first image was the final one).</summary>
    public int LastFirstImageBlock { get; private set; }
    /// <summary>Last finished render: number of passes.</summary>
    public int LastRenderPasses { get; private set; }

    /// <summary>Number of the render started last (0 = none yet). Every BeginRender that starts a render adds 1.</summary>
    public int RenderSerial { get; private set; }
    /// <summary>Number of the render whose image the texture shows (0 = no image yet).</summary>
    public int ImageSerial { get; private set; }
    /// <summary>Block size, in pixels, of the image in the texture: 1 = final image, more = a coarse pass, 0 = no image yet.</summary>
    public int ImageBlock { get; private set; }
    /// <summary>
    /// Changes when the image in the texture is of another fractal than the image before it: a parameter other
    /// than the view changed (iterations, family, Julia constant, colours, ...). Images with the same number
    /// differ only in their view, so one is a valid preview of the other.
    /// </summary>
    public int ImageContent { get; private set; }

    /// <summary>Orbit mode of the render started last (None: an escape-time render).</summary>
    public BuddhabrotMode RenderOrbitMode { get; private set; }
    /// <summary>True while an orbit accumulation runs.</summary>
    public bool BuddhabrotRunning { get; private set; }
    /// <summary>Images (new counts) that the running or last orbit accumulation has put into the texture.</summary>
    public int BuddhabrotImageCount { get; private set; }
    /// <summary>Adds 1 every time the texture gets an orbit image: new counts or a new tone of the same counts.</summary>
    public int BuddhabrotUploads { get; private set; }
    /// <summary>Counts and image of the running or last orbit accumulation (null before the first one).</summary>
    public BuddhabrotImage CurrentBuddhabrot { get { return buddhaImage; } }
    /// <summary>Tone (exposure and gamma) of orbit images.</summary>
    public BuddhabrotTone OrbitTone { get { return buddhaTone; } }
    /// <summary>Last finished orbit accumulation: samples, display noise and why it ended.</summary>
    public long LastBuddhabrotSamples { get; private set; }
    public double LastBuddhabrotNoise { get; private set; }
    /// <summary>"converged", "time limit", "stopped" or "failed".</summary>
    public string LastBuddhabrotStop { get; private set; }
    /// <summary>Last finished orbit accumulation: largest main-thread time it used in one frame, in milliseconds.</summary>
    public double LastBuddhabrotMaxFrameMs { get; private set; }

    protected Color32[] pixels;
    private byte[] rawBuffer;
    private Sprite sprite;
    private ParallelRenderJob parallelJob;
    private int webJob;
    private bool interrupted;
    // View (centre and half size, as rp.panX/panY/xmax/ymax) of the running render and of the image in the texture.
    private double renderCx, renderCy, renderHx, renderHy;
    private double imageCx, imageCy, imageHx, imageHy;
    private double firstImageMs;
    private int firstImageBlock;
    private KernelParams renderParams;
    private int renderContent;
    // Orbit images.
    private BuddhabrotJob buddhaJob;
    private int buddhaWebJob;
    private BuddhabrotImage buddhaImage;
    private int buddhaSerial;           // render serial of buddhaImage
    private Task buddhaTask;            // background work on buddhaImage (snapshot or tone map), if any
    private BuddhabrotTone buddhaTone = BuddhabrotTone.Default;
    private bool buddhaStopRequested;
    private Coroutine toneRoutine;

    protected abstract string FractalName { get; }
    protected abstract bool IsJulia { get; }
    protected virtual double JuliaRe { get { return 0.0; } }
    protected virtual double JuliaIm { get { return 0.0; } }

    protected virtual void Awake(){
        rp.fractalImage = GetComponent<Image>();
        if (GOprogressBar != null) progressBar = GOprogressBar.transform.GetComponent<Image>();
        if (GOpercentage != null) percentage = GOpercentage.transform.GetComponent<TextMeshProUGUI>();
        EnsureTexture(rp.pwidth, rp.pheight);
    }

    /// <summary>
    /// The parallel flag (rp.parallel) has one owner: InterfaceController.Awake (saved choice, default on;
    /// off when no parallel backend exists). The backend is chosen per render in RenderRoutine: Web Workers
    /// on WebGL, managed threads elsewhere, else the single-thread path. Managed threads never run on WebGL.
    /// </summary>
    protected virtual void Start(){
    }

    public abstract void StartDraw();

    public virtual void OnEnable(){
        // The export of this view asks for its orbit image (OrbitViewOf) while the view is enabled.
        OrbitExport.Register(this);
        // A render that was cut off because the object was disabled restarts when it comes back.
        if (interrupted){
            interrupted = false;
            BeginRender();
        }
    }

    protected virtual void OnDisable(){
        OrbitExport.Unregister(this);
        if (!rp.finished && (rp.drawingThread != null || parallelJob != null || webJob != 0 || BuddhabrotRunning)){
            interrupted = true;
        }
        CancelJobs();
        rp.drawingThread = null;
        // Unity stops the coroutines of a disabled object.
        toneRoutine = null;
    }

    protected virtual void OnDestroy(){
        OrbitExport.Unregister(this);
        CancelJobs();
    }

    /// <summary>
    /// Export of an orbit image (IOrbitExportSource): when <paramref name="screen"/> is the view of the render
    /// started last and that render is an orbit accumulation, the settings of the export (mode, tone, noise target,
    /// time limit, threads) and the image in the texture (exports above the size limit). Null otherwise: the export
    /// renders the escape-time image.
    /// </summary>
    public OrbitExportView OrbitViewOf(in KernelParams screen){
        if (RenderSerial == 0 || RenderOrbitMode == BuddhabrotMode.None || !SameView(in screen, in renderParams)){
            return null;
        }
        int serial = RenderSerial;
        Texture2D tex = rp.tex2D;
        return new OrbitExportView {
            Mode = RenderOrbitMode,
            Tone = buddhaTone,
            TargetNoise = buddhabrotTargetNoise,
            MaxSeconds = buddhabrotMaxSeconds,
            SnapshotSeconds = buddhabrotSnapshotSeconds,
            Threads = buddhabrotThreads,
            MainThreadBudgetMs = buddhabrotMainThreadBudgetMs,
            Seed = BuddhabrotRandom.Mix((uint)serial * 0x9E3779B9u + 0x7F4A7C15u),
            ScreenWidth = tex != null ? tex.width : 0,
            ScreenHeight = tex != null ? tex.height : 0,
            // The finished orbit image of this render, as the texture shows it.
            ScreenImage = () => (this != null && tex != null && rp.tex2D == tex && ImageSerial == serial && rp.finished)
                                ? tex.GetPixels32() : null
        };
    }

    private static bool SameView(in KernelParams a, in KernelParams b){
        return a.SameFractalAs(in b) && a.XMin == b.XMin && a.YMin == b.YMin && a.ViewWidth == b.ViewWidth
            && a.ViewHeight == b.ViewHeight && a.PanX == b.PanX && a.PanY == b.PanY;
    }

    public float GetProgress(){
        return (float) rp.count / (rp.pwidth * rp.pheight);
    }

    /// <summary>
    /// View of the image in the texture: centre and half size in the complex plane (the rp.panX, rp.panY, rp.xmax
    /// and rp.ymax of its render). False while the texture has no image.
    /// </summary>
    public bool TryGetImageWindow(out double centerX, out double centerY, out double halfWidth, out double halfHeight){
        centerX = imageCx;
        centerY = imageCy;
        halfWidth = imageHx;
        halfHeight = imageHy;
        return ImageSerial != 0;
    }

    public void ResetRenderParameters(){
        rp.xmax = 2.0;
        rp.ymax = 2.0;
        rp.panX = 0.0;
        rp.panY = 0.0;

    }

    /// <summary>Immutable snapshot of the current UI parameters for the kernel.</summary>
    public KernelParams BuildParams(){
        CorrectAspectRatio();
        int colormap = Colormaps.IndexOf(fp.colorMap);
        FractalFamily family = FractalKernel.FamilyFromName(fp.family);
        FractalAlgorithm algorithm = FractalKernel.AlgorithmFromName(fp.algorithm);
        return new KernelParams(rp.pwidth, rp.pheight, rp.xmin, rp.ymin, rp.viewPortWidth, rp.viewPortHeight,
                                rp.panX, rp.panY, fp.maxIters, fp.threshold, fp.degree, fp.detail,
                                family, algorithm, IsJulia, JuliaRe, JuliaIm, colormap, Colormaps.IsSmooth(colormap));
    }

    /// <summary>Stops the running render (if any) and starts a new one with the current parameters.</summary>
    protected void BeginRender(){
        bool wasRunning = rp.drawingThread != null && !rp.finished;
        StopRender();
        if (wasRunning){
            LogsController.UpdateLogs(new string[] {FractalName + " drawing corroutine stopped."}, "#FFA600");
        }
        rp.finished = false;
        if (!isActiveAndEnabled){
            interrupted = true;
            return;
        }
        KernelParams p = BuildParams();
        BuddhabrotMode mode = OrbitModeOf(fp.algorithm);
        // Every orbit accumulation counts as a new content: the gesture preview of the image before it gives way to
        // its first image (FractalGestureInput), which is never a coarse version of the image before.
        if (RenderSerial == 0 || !p.SameFractalAs(in renderParams) || mode != RenderOrbitMode || mode != BuddhabrotMode.None){
            renderContent++;
        }
        renderParams = p;
        RenderOrbitMode = mode;
        RenderSerial++;
        renderCx = rp.panX;
        renderCy = rp.panY;
        renderHx = rp.xmax;
        renderHy = rp.ymax;
        rp.drawingThread = StartCoroutine(mode != BuddhabrotMode.None ? BuddhabrotRoutine(p, mode, RenderSerial)
                                                                      : RenderRoutine(p, RenderSerial));
    }

    /// <summary>
    /// Orbit mode for an algorithm name: the Buddhabrot modes on the Mandelbrot view, None on the Julia view (it
    /// shows the escape-time image of its constant; FractalKernel treats the orbit names as the Escape Algorithm).
    /// </summary>
    public BuddhabrotMode OrbitModeOf(string algorithm){
        return IsJulia ? BuddhabrotMode.None : BuddhabrotModes.FromName(algorithm);
    }

    protected void StopRender(){
        if (rp.drawingThread != null){
            StopCoroutine(rp.drawingThread);
            rp.drawingThread = null;
        }
        if (toneRoutine != null){
            StopCoroutine(toneRoutine);
            toneRoutine = null;
        }
        CancelJobs();
    }

    private void CancelJobs(){
        if (parallelJob != null){
            parallelJob.Cancel();
        }
        if (webJob != 0){
            WebWorkerRenderer.Cancel(webJob);
            webJob = 0;
        }
        if (buddhaJob != null){
            buddhaJob.Cancel();
            buddhaJob = null;
        }
        if (buddhaWebJob != 0){
            BuddhabrotWebWorkers.Cancel(buddhaWebJob);
            buddhaWebJob = 0;
        }
        BuddhabrotRunning = false;
    }

    private static bool ManagedThreadsAvailable {
        get {
            #if UNITY_WEBGL && !UNITY_EDITOR
                return false;
            #else
                return true;
            #endif
        }
    }

    private IEnumerator RenderRoutine(KernelParams p, int serial){
        LogsController.UpdateLogs(new string[] {FractalName + " drawing corroutine started."}, "#ffffffff");
        if (p.Algorithm == FractalAlgorithm.Henriksen && !FractalKernel.SupportsHenriksen(p.Family)){
            string note = "Henriksen Algorithm needs the Polynomial family; " + fp.family + " uses the Escape Algorithm.";
            Debug.Log("[YAFE] " + note);
            LogsController.UpdateLogs(new string[] {note}, "#FFA600");
        }
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        EnsureTexture(p.Width, p.Height);
        // A cancelled ParallelRenderJob can still finish its current row. Whatever backend runs now,
        // give it its own buffer so that late row cannot land in the new image.
        if (parallelJob != null && !parallelJob.IsCompleted){
            pixels = new Color32[p.Width * p.Height];
        }
        parallelJob = null;
        rp.count = 0;
        UpdateProgress();
        int totalPixels = p.Width * p.Height;
        int[] steps = progressive ? ProgressivePlan.Steps(p.Width, p.Height, p.MaxIters) : ProgressivePlan.SinglePass;
        firstImageMs = -1.0;
        firstImageBlock = 0;

        string backend = null;
        if (rp.parallel && WebWorkerRenderer.IsAvailable){
            int job = WebWorkerRenderer.Start(p, steps);
            webJob = job;
            WebWorkerRenderer.JobState state = job != 0 ? WebWorkerRenderer.State(job) : WebWorkerRenderer.JobState.Failed;
            int bytes = totalPixels * 4;
            if (rawBuffer == null || rawBuffer.Length != bytes) rawBuffer = new byte[bytes];
            // Watchdog on pool activity (band results of any job), not on this job's progress: free workers
            // serve the job in the earliest pass first, so this job can wait while the pool is busy. Frame time
            // is capped per frame, so a page freeze or sleep does not count as a stall.
            WorkerStallWatchdog watchdog = new WorkerStallWatchdog(webWorkerStallSeconds);
            int shownVersion = -1;
            double lastUploadMs = 0.0;
            while (state == WebWorkerRenderer.JobState.Running){
                float progress = WebWorkerRenderer.Progress(job);
                if (watchdog.Tick(WebWorkerRenderer.PoolActivity(), Time.unscaledDeltaTime)){
                    // No band came back from any worker for too long (worker hung without an error event, ...).
                    Debug.LogWarning("[YAFE] Web Worker pool returned no band for " + webWorkerStallSeconds + " s (job #" + job + ").");
                    state = WebWorkerRenderer.JobState.Failed;
                    break;
                }
                int done = Mathf.RoundToInt(Mathf.Max(0f, progress) * totalPixels);
                SetPixelsDone(p, done);
                // Coarse image: from the first complete pass on, the job has a complete image of the new view.
                if (WebWorkerRenderer.PassesDone(job) > 0){
                    int version = WebWorkerRenderer.ImageVersion(job);
                    double nowMs = watch.Elapsed.TotalMilliseconds;
                    if (version != shownVersion && ShowRunningImage(serial, nowMs, lastUploadMs, refineIntervalMs, done, totalPixels)){
                        int block = WebWorkerRenderer.CopyImage(job, rawBuffer);
                        if (block > 0){
                            rp.tex2D.LoadRawTextureData(rawBuffer);
                            rp.tex2D.Apply(false);
                            shownVersion = version;
                            lastUploadMs = nowMs;
                            MarkImage(p, serial, block, watch);
                        }
                    }
                }
                yield return null;
                state = WebWorkerRenderer.State(job);
            }
            webJob = 0;
            if (state == WebWorkerRenderer.JobState.Done){
                double jsMs = WebWorkerRenderer.ElapsedMs(job);
                if (WebWorkerRenderer.CopyResult(job, rawBuffer)){
                    rp.tex2D.LoadRawTextureData(rawBuffer);
                    rp.tex2D.Apply(false);
                    backend = "Web Workers x" + WebWorkerRenderer.WorkerCount + ", workers " + jsMs.ToString("F0") + " ms";
                }
            }
            if (backend == null){
                // Unknown: the JS side released the job, which only happens on Cancel (StopRender also
                // stops this coroutine, so this is a safety net). Failed/stalled jobs fall back to one thread.
                if (state == WebWorkerRenderer.JobState.Unknown || state == WebWorkerRenderer.JobState.Cancelled){
                    yield break;
                }
                WebWorkerRenderer.Cancel(job);   // releases the JS buffer of a failed or stalled job
                Debug.LogWarning("[YAFE] Web Worker render failed (state " + state + "); falling back to the single-thread renderer.");
                LogsController.UpdateLogs(new string[] {FractalName + ": Web Worker render failed, using one thread."}, "#FFA600");
            }
        }else if (rp.parallel && ManagedThreadsAvailable){
            ParallelRenderJob job = new ParallelRenderJob(p, pixels, ParallelRenderJob.DefaultRowsPerBand, steps).Start();
            parallelJob = job;
            int shownPixels = -1;
            double lastUploadMs = 0.0;
            while (!job.IsCompleted){
                int done = job.PixelsDone;
                SetPixelsDone(p, done);
                // Coarse image: from the first complete pass on, the buffer holds a complete image of the new
                // view while the worker threads refine it. Read the block size before the copy, so the image
                // is at least that fine.
                int block = job.Block;
                double nowMs = watch.Elapsed.TotalMilliseconds;
                if (block > 0 && done != shownPixels && ShowRunningImage(serial, nowMs, lastUploadMs, refineIntervalMs, done, totalPixels)){
                    // The worker threads write the buffer during this copy. A pixel can be caught between two
                    // states for one upload; the upload after the job ended is exact.
                    rp.tex2D.SetPixels32(job.Pixels);
                    rp.tex2D.Apply(false);
                    shownPixels = done;
                    lastUploadMs = nowMs;
                    MarkImage(p, serial, block, watch);
                }
                yield return null;
            }
            parallelJob = null;
            if (job.Error != null){
                Debug.LogException(job.Error);
                LogsController.UpdateLogs(new string[] {FractalName + " parallel render failed: " + job.Error.GetBaseException().Message}, "#FF0000");
                yield break;
            }
            if (!job.Succeeded){
                yield break;
            }
            rp.tex2D.SetPixels32(pixels);
            rp.tex2D.Apply(false);
            backend = "CPU " + Environment.ProcessorCount + " threads";
        }

        if (backend == null){
            // Single-thread path: renders sample rows until the frame budget is spent, then shows the image.
            // Progressive: the first upload waits for the first pass, so the texture never mixes two views.
            // Not progressive: the rows show as they are rendered, as before.
            ProgressiveRender render = new ProgressiveRender(p, steps, pixels);
            bool showRows = !progressive;
            System.Diagnostics.Stopwatch frame = new System.Diagnostics.Stopwatch();
            while (!render.IsDone){
                frame.Restart();
                bool show = false;
                do {
                    bool firstPass = render.PassesDone == 0;
                    render.RenderNextRow();
                    // The first complete pass goes to the texture at once; the rest of this frame's budget is
                    // not spent first. (Not when the render ends soon: then the work goes on.)
                    if (firstPass && render.PassesDone > 0 && !showRows && !render.IsDone){
                        show = ShowRunningImage(serial, watch.Elapsed.TotalMilliseconds, 0.0, 0f, render.PixelsDone, totalPixels);
                    }
                } while (!show && !render.IsDone && frame.Elapsed.TotalMilliseconds < singleThreadFrameBudgetMs);
                SetPixelsDone(p, render.PixelsDone);
                if (render.IsDone){
                    break;
                }
                if (showRows){
                    rp.tex2D.SetPixels32(pixels);
                    rp.tex2D.Apply(false);
                }else if (render.PassesDone > 0 && (show || ShowRunningImage(serial, watch.Elapsed.TotalMilliseconds, 0.0, 0f, render.PixelsDone, totalPixels))){
                    rp.tex2D.SetPixels32(pixels);
                    rp.tex2D.Apply(false);
                    MarkImage(p, serial, render.Block, watch);
                }
                yield return null;
            }
            rp.tex2D.SetPixels32(pixels);
            rp.tex2D.Apply(false);
            backend = "single thread";
        }

        SetPixelsDone(p, totalPixels);
        if (backend.StartsWith("Web Workers", StringComparison.Ordinal)){
            // Keep the managed copy in sync for subclasses that redraw from it (Julia orbit overlay).
            pixels = rp.tex2D.GetPixels32();
        }
        MarkImage(p, serial, 1, watch);
        OnRenderComplete();
        watch.Stop();
        LastRenderMs = watch.Elapsed.TotalMilliseconds;
        LastRenderBackend = backend;
        LastFirstImageMs = firstImageMs;
        LastFirstImageBlock = firstImageBlock;
        LastRenderPasses = steps.Length;
        rp.finished = true;
        rp.drawingThread = null;
        Debug.Log("[YAFE] " + FractalName + " render " + p.Width + "x" + p.Height + " iters=" + p.MaxIters +
                  " backend=" + backend + " ms=" + LastRenderMs.ToString("F1") +
                  " firstImageMs=" + LastFirstImageMs.ToString("F1") + " passes=" + string.Join("/", steps));
        string firstNote = firstImageBlock > 1 ? ", first image after " + (LastFirstImageMs/1000.0).ToString("F2") + "s" : "";
        LogsController.UpdateLogs(new string[] {FractalName + " drawing corroutine finished successfully in " + (LastRenderMs/1000.0).ToString("F2") + "s! (" + backend + firstNote + ")"}, "#75FF00");
    }

    // ---------------------------------------------------------------- orbit images

    /// <summary>
    /// Sets the tone (exposure in stops, display gamma) of orbit images. The image in the texture is tone-mapped
    /// again from its counts; a running accumulation goes on with its counts (it does not restart).
    /// </summary>
    public void SetBuddhabrotTone(float exposure, float gamma){
        SetBuddhabrotTone(new BuddhabrotTone(exposure, gamma));
    }

    public void SetBuddhabrotTone(BuddhabrotTone tone){
        if (tone.Equals(buddhaTone)) return;
        buddhaTone = tone;
        // A running accumulation applies the tone itself (BuddhabrotRoutine); a finished one is tone-mapped here.
        if (!BuddhabrotRunning && toneRoutine == null && buddhaImage != null && ImageSerial == buddhaSerial && isActiveAndEnabled){
            toneRoutine = StartCoroutine(BuddhabrotToneRoutine(buddhaImage, buddhaSerial));
        }
    }

    /// <summary>
    /// Ends the running orbit accumulation: the samplers stop and the image of the last snapshot stays as the final
    /// image (the render is finished). Nothing happens when no accumulation runs.
    /// </summary>
    public void StopBuddhabrot(){
        if (BuddhabrotRunning) buddhaStopRequested = true;
    }

    private IEnumerator BuddhabrotToneRoutine(BuddhabrotImage image, int serial){
        while (!image.Tone.Equals(buddhaTone)){
            BuddhabrotTone tone = buddhaTone;
            if (ManagedThreadsAvailable){
                if (buddhaTask != null && !buddhaTask.IsCompleted){
                    yield return null;
                    continue;
                }
                Task task = Task.Run(() => image.ToneMap(tone));
                buddhaTask = task;
                while (!task.IsCompleted){
                    yield return null;
                }
                if (task.IsFaulted){
                    Debug.LogException(task.Exception);
                    break;
                }
            }else{
                image.ToneMap(tone);
            }
            if (BuddhabrotRunning || image != buddhaImage || ImageSerial != serial){
                break;
            }
            UploadBuddhabrot(image);
            if (pixels != null && pixels.Length == image.Pixels.Length){
                Array.Copy(image.Pixels, pixels, pixels.Length);
            }
            yield return null;
        }
        toneRoutine = null;
    }

    private bool UploadBuddhabrot(BuddhabrotImage image){
        Texture2D tex = rp.tex2D;
        if (tex == null || tex.width != image.Params.Width || tex.height != image.Params.Height){
            return false;
        }
        tex.SetPixels32(image.Pixels);
        tex.Apply(false);
        BuddhabrotUploads++;
        return true;
    }

    /// <summary>Estimate for the progress bar: (target / noise)^2 is the share of the samples taken (noise ~ 1/sqrt(samples)).</summary>
    private double BuddhabrotProgress(double noise, double elapsedMs){
        double byNoise = noise > 0.0 && !double.IsInfinity(noise) && !double.IsNaN(noise)
            ? Math.Min(1.0, Math.Pow(buddhabrotTargetNoise / noise, 2.0)) : 0.0;
        double byTime = buddhabrotMaxSeconds > 0f ? elapsedMs / (buddhabrotMaxSeconds * 1000.0) : 0.0;
        return Math.Min(0.99, Math.Max(byNoise, byTime));
    }

    /// <summary>
    /// Orbit accumulation of the Buddhabrot family for the view of <paramref name="k"/>. The samplers (threads, Web
    /// Workers or the main thread) add orbit counts to two independent halves. About every
    /// <see cref="buddhabrotSnapshotSeconds"/> the routine takes their totals, measures the noise from the
    /// difference of the halves, tone-maps the sum and uploads it: with threads a thread-pool task does the work and
    /// the main thread only uploads; without threads the work is spread over three frames. Each snapshot also
    /// rebuilds the importance table from the cell statistics of all samples so far. Exposure and gamma changes
    /// tone-map the counts again without a restart. The render ends when the noise reaches
    /// <see cref="buddhabrotTargetNoise"/>, at <see cref="buddhabrotMaxSeconds"/> or on <see cref="StopBuddhabrot"/>;
    /// the image of the last snapshot is the final image. A new render (pan, zoom, parameters) stops the routine
    /// and cancels the samplers (StopRender, CancelJobs).
    /// </summary>
    private IEnumerator BuddhabrotRoutine(KernelParams k, BuddhabrotMode mode, int serial){
        string modeName = BuddhabrotModes.NameOf(mode);
        LogsController.UpdateLogs(new string[] {FractalName + " " + modeName + " accumulation started."}, "#ffffffff");
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        EnsureTexture(k.Width, k.Height);
        // A cancelled ParallelRenderJob can still finish its current row into the pixel buffer.
        if (parallelJob != null && !parallelJob.IsCompleted){
            pixels = new Color32[k.Width * k.Height];
        }
        parallelJob = null;
        rp.count = 0;
        UpdateProgress();
        int totalPixels = k.Width * k.Height;
        firstImageMs = -1.0;
        firstImageBlock = 0;

        BuddhabrotParams p = BuddhabrotParams.FromKernel(in k, mode, BuddhabrotRandom.Mix((uint)serial + 0x9E3779B9u));
        // The arrays of the last accumulation are reused when no task works on them any more.
        BuddhabrotImage image = buddhaImage;
        if (image == null || (buddhaTask != null && !buddhaTask.IsCompleted) || !image.TryReset(in p)){
            image = new BuddhabrotImage(in p);
        }
        buddhaImage = image;
        buddhaSerial = serial;
        buddhaTask = null;
        buddhaStopRequested = false;
        BuddhabrotRunning = true;
        BuddhabrotImageCount = 0;

        BuddhabrotJob job = null;
        int web = 0;
        string backend = null;
        if (rp.parallel && ManagedThreadsAvailable){
            job = new BuddhabrotJob(in p, buddhabrotThreads).Start();
            buddhaJob = job;
            backend = "CPU " + job.ThreadCount + " threads";
        }else if (rp.parallel && BuddhabrotWebWorkers.IsAvailable && OrbitExport.HoldsWebWorkers){
            // The Web Worker pool serves one accumulation at a time, and an export holds it: this view samples on
            // the main thread (starting a job would end the export's job).
            Debug.Log("[YAFE] " + FractalName + " " + modeName + ": an export uses the Web Workers; the main thread samples.");
            backend = "main thread (an export uses the Web Workers)";
        }else if (rp.parallel && BuddhabrotWebWorkers.IsAvailable){
            web = BuddhabrotWebWorkers.Start(in p);
            if (web != 0){
                buddhaWebJob = web;
                backend = "Web Workers x" + BuddhabrotWebWorkers.WorkerCount;
            }
        }
        if (backend == null){
            backend = "main thread";
        }
        Debug.Log("[YAFE] " + FractalName + " " + modeName + " " + k.Width + "x" + k.Height + " iters=" + k.MaxIters + " start backend=" + backend);

        WorkerStallWatchdog watchdog = new WorkerStallWatchdog(webWorkerStallSeconds);
        BuddhabrotCellTable mainTable = null;   // importance table of the main-thread batches
        int tableVersion = 0;
        double[] orbitX = null, orbitY = null;
        uint mainBatch = 0;
        int mainSamples = 16;
        int lastResults = 0;
        double nextSnapshotMs = buddhabrotFirstImageSeconds * 1000.0;
        int step = 0;                           // snapshot without threads: 1 = references done, 2 = noise done
        Task task = null;
        bool taskIsSnapshot = false;
        string stop = null;
        double maxFrameMs = 0.0;
        System.Diagnostics.Stopwatch frame = new System.Diagnostics.Stopwatch();
        System.Diagnostics.Stopwatch batchWatch = new System.Diagnostics.Stopwatch();

        while (true){
            frame.Restart();
            // Web Workers: a failed or stalled pool hands the accumulation to the main thread; the counts stay.
            if (web != 0){
                bool stalled = watchdog.Tick(BuddhabrotWebWorkers.PoolActivity(), Time.unscaledDeltaTime);
                BuddhabrotWebWorkers.JobState state = BuddhabrotWebWorkers.State(web);
                if (state != BuddhabrotWebWorkers.JobState.Running || stalled){
                    Debug.LogWarning("[YAFE] " + modeName + ": Web Worker job #" + web + (stalled ? " stalled" : " ended (state " + state + ")") +
                                     "; the main thread goes on.");
                    LogsController.UpdateLogs(new string[] {FractalName + ": Web Workers failed, " + modeName + " goes on on one thread."}, "#FFA600");
                    BuddhabrotWebWorkers.Cancel(web);
                    web = 0;
                    buddhaWebJob = 0;
                    backend = "main thread (Web Workers failed)";
                    mainBatch = 0x80000000u;   // streams that the workers did not use
                    step = 0;
                }
            }
            if (job != null && job.Error != null && stop == null){
                Debug.LogException(job.Error);
                LogsController.UpdateLogs(new string[] {FractalName + " " + modeName + " failed: " + job.Error.GetBaseException().Message}, "#FF0000");
                stop = "failed";
            }

            // Main thread (no threads, no Web Workers): batches of samples until the frame budget is spent.
            if (stop == null && job == null && web == 0){
                if (orbitX == null){
                    orbitX = new double[p.MaxIters];
                    orbitY = new double[p.MaxIters];
                }
                do {
                    batchWatch.Restart();
                    image.RunBatch(mainTable, mainBatch++, mainSamples, orbitX, orbitY);
                    double batchMs = batchWatch.Elapsed.TotalMilliseconds;
                    if (batchMs < 0.5 && mainSamples < 65536) mainSamples *= 2;
                    else if (batchMs > 2.0 && mainSamples > 1) mainSamples /= 2;
                } while (frame.Elapsed.TotalMilliseconds < buddhabrotMainThreadBudgetMs);
            }

            double nowMs = watch.Elapsed.TotalMilliseconds;
            bool snapshot = false, toned = false;
            if (job != null){
                // Threads: a pool task takes the totals and tone-maps them; the main thread only uploads.
                if (task == null && stop == null){
                    BuddhabrotTone tone = buddhaTone;
                    if (nowMs >= nextSnapshotMs){
                        BuddhabrotJob sampler = job;
                        task = Task.Run(() => { sampler.Collect(image); image.Update(tone); });
                        taskIsSnapshot = true;
                        buddhaTask = task;
                    }else if (BuddhabrotImageCount > 0 && !image.Tone.Equals(tone)){
                        task = Task.Run(() => image.ToneMap(tone));
                        taskIsSnapshot = false;
                        buddhaTask = task;
                    }
                }
                if (task != null && task.IsCompleted){
                    if (task.IsFaulted){
                        Debug.LogException(task.Exception);
                        stop = "failed";
                    }else if (taskIsSnapshot){
                        snapshot = true;
                    }else{
                        toned = true;
                    }
                    task = null;
                }
            }else if (stop != "failed"){
                // No threads: the snapshot in three steps, one per frame (a frame never holds all of it).
                if (step == 0){
                    if (stop == null && nowMs >= nextSnapshotMs){
                        bool counts;
                        if (web != 0){
                            int results = BuddhabrotWebWorkers.Results(web);
                            counts = results != lastResults && BuddhabrotWebWorkers.Collect(web, image);
                            if (counts) lastResults = results;
                        }else{
                            counts = image.Samples > 0;
                        }
                        if (counts){
                            image.UpdateReferences();
                            step = 1;
                        }
                    }else if (stop == null && BuddhabrotImageCount > 0 && !image.Tone.Equals(buddhaTone)){
                        image.ToneMap(buddhaTone);
                        toned = true;
                    }
                }else if (step == 1){
                    image.UpdateNoise();
                    step = 2;
                }else{
                    image.ToneMap(buddhaTone);
                    step = 0;
                    snapshot = true;
                }
            }

            if (snapshot){
                UploadBuddhabrot(image);
                BuddhabrotImageCount++;
                MarkImage(k, serial, 1, watch);
                double afterMs = watch.Elapsed.TotalMilliseconds;
                nextSnapshotMs = afterMs + buddhabrotSnapshotSeconds * 1000.0;
                SetPixelsDone(k, (int)(BuddhabrotProgress(image.Noise, afterMs) * totalPixels));
                // Importance table from the cell statistics (work and hits) of all samples so far.
                BuddhabrotCellTable table = BuddhabrotCellTable.FromStats(image.CellCost, image.CellHits, image.Samples, ++tableVersion);
                if (table != null){
                    if (job != null) job.SetTable(table);
                    else if (web != 0) BuddhabrotWebWorkers.SetTable(web, table);
                    else mainTable = table;
                }
                if (stop == null && image.Noise <= buddhabrotTargetNoise){
                    stop = "converged";
                }
            }else if (toned){
                UploadBuddhabrot(image);
            }
            if (stop == null && buddhaStopRequested){
                stop = "stopped";
            }
            if (stop == null && nowMs >= buddhabrotMaxSeconds * 1000.0){
                stop = "time limit";
            }
            maxFrameMs = Math.Max(maxFrameMs, frame.Elapsed.TotalMilliseconds);
            // A snapshot in progress finishes first: its image is the final image.
            if (stop != null && (stop == "failed" || (task == null && step == 0))){
                break;
            }
            yield return null;
        }

        if (BuddhabrotImageCount == 0 && stop != "failed"){
            // Ended before the first image (stopped at once): show the counts so far.
            if (job != null) job.Collect(image);
            else if (web != 0) BuddhabrotWebWorkers.Collect(web, image);
            image.Update(buddhaTone);
            UploadBuddhabrot(image);
            BuddhabrotImageCount++;
        }
        // The samplers stop; their later batches are not counted.
        if (job != null){
            job.Cancel();
            if (buddhaJob == job) buddhaJob = null;
        }
        if (web != 0){
            BuddhabrotWebWorkers.Cancel(web);
            if (buddhaWebJob == web) buddhaWebJob = 0;
        }
        if (task != null){
            buddhaTask = task;   // failed with a task still running: the next render does not reuse the arrays
        }else if (stop != "failed" && !image.Tone.Equals(buddhaTone)){
            image.ToneMap(buddhaTone);
            UploadBuddhabrot(image);
        }
        BuddhabrotRunning = false;
        if (pixels != null && pixels.Length == image.Pixels.Length){
            Array.Copy(image.Pixels, pixels, pixels.Length);
        }
        SetPixelsDone(k, totalPixels);
        if (BuddhabrotImageCount > 0){
            MarkImage(k, serial, 1, watch);
        }
        OnRenderComplete();
        watch.Stop();
        LastRenderMs = watch.Elapsed.TotalMilliseconds;
        LastRenderBackend = backend;
        LastFirstImageMs = firstImageMs;
        LastFirstImageBlock = firstImageBlock;
        LastRenderPasses = BuddhabrotImageCount;
        LastBuddhabrotSamples = image.Samples;
        LastBuddhabrotNoise = image.Noise;
        LastBuddhabrotStop = stop;
        LastBuddhabrotMaxFrameMs = maxFrameMs;
        rp.finished = true;
        rp.drawingThread = null;
        Debug.Log("[YAFE] " + FractalName + " " + modeName + " " + k.Width + "x" + k.Height + " iters=" + k.MaxIters +
                  " backend=" + backend + " ms=" + LastRenderMs.ToString("F1") + " firstImageMs=" + LastFirstImageMs.ToString("F1") +
                  " samples=" + image.Samples + " noise=" + image.Noise.ToString("F4") + " target=" + buddhabrotTargetNoise.ToString("F4") +
                  " stop=" + stop + " images=" + BuddhabrotImageCount + " maxFrameMs=" + maxFrameMs.ToString("F1"));
        string ended = stop == "converged" ? "converged" : stop == "time limit" ? "reached the time limit" : stop == "stopped" ? "stopped" : "failed";
        LogsController.UpdateLogs(new string[] {FractalName + " " + modeName + " " + ended + " after " + (LastRenderMs/1000.0).ToString("F2") + "s (" +
                                                image.Samples.ToString("N0") + " samples, " + backend + ")."},
                                  stop == "converged" ? "#75FF00" : "#FFA600");
    }

    /// <summary>
    /// True when the image of a render that still runs goes to the texture now. Its first image: only when the
    /// render is not about to end (see <see cref="coarseMinRemainingMs"/>). Later images: not more often than
    /// <paramref name="minIntervalMs"/>.
    /// </summary>
    private bool ShowRunningImage(int serial, double nowMs, double lastUploadMs, float minIntervalMs, int done, int total){
        if (ImageSerial == serial){
            return nowMs - lastUploadMs >= minIntervalMs;
        }
        return done > 0 && ProgressivePlan.RemainingMs(nowMs, done, total) >= coarseMinRemainingMs;
    }

    /// <summary>
    /// Records that the texture now holds a complete image of the render <paramref name="serial"/>, drawn in
    /// blocks of <paramref name="block"/> pixels. The first call for a render is its first image.
    /// </summary>
    private void MarkImage(KernelParams p, int serial, int block, System.Diagnostics.Stopwatch watch){
        if (ImageSerial != serial){
            ImageSerial = serial;
            ImageContent = renderContent;
            imageCx = renderCx;
            imageCy = renderCy;
            imageHx = renderHx;
            imageHy = renderHy;
            firstImageMs = watch.Elapsed.TotalMilliseconds;
            firstImageBlock = block;
            OnImageReplaced();
            if (block > 1){
                Debug.Log("[YAFE] " + FractalName + " first image " + p.Width + "x" + p.Height + " block=" + block +
                          " ms=" + firstImageMs.ToString("F1"));
            }
        }
        ImageBlock = block;
    }

    /// <summary>Called on the main thread when the texture and <see cref="pixels"/> hold the finished image.</summary>
    protected virtual void OnRenderComplete(){
    }

    /// <summary>
    /// Called on the main thread when the first image of a new render (coarse or final) has replaced the image
    /// of the render before it in the texture. OnRenderComplete follows when that render ends.
    /// </summary>
    protected virtual void OnImageReplaced(){
    }

    private void SetPixelsDone(KernelParams p, int done){
        rp.count = Mathf.Clamp(done, 0, p.Width * p.Height);
        UpdateProgress();
    }

    protected void UpdateProgress(){
        float value = GetProgress();
        if (progressBar != null) progressBar.fillAmount = value;
        if (percentage != null) percentage.text = (int)(value * 100) + "";
    }

    /// <summary>
    /// The part of the square image the view shows (normalized, origin bottom-left; YAFE.UI.ViewCrop). The UI Toolkit
    /// shell fills a non-square cell with the view, so the sprite shows that part of the texture. Full by default.
    /// </summary>
    public Rect DisplayCrop { get; private set; } = new Rect(0f, 0f, 1f, 1f);

    public void SetDisplayCrop(Rect crop){
        if (crop.width <= 0f || crop.height <= 0f) crop = new Rect(0f, 0f, 1f, 1f);
        if (crop == DisplayCrop) return;
        DisplayCrop = crop;
        if (rp.tex2D == null) return;
        var old = sprite;
        sprite = Sprite.Create(rp.tex2D, CropPixels(rp.tex2D.width, rp.tex2D.height), new Vector2(0.5f, 0.5f));
        if (rp.fractalImage != null) rp.fractalImage.sprite = sprite;
        if (old != null && old != sprite) Destroy(old);
    }

    Rect CropPixels(int width, int height){
        Rect c = DisplayCrop;
        float x = Mathf.Clamp(c.xMin * width, 0f, width - 1f), y = Mathf.Clamp(c.yMin * height, 0f, height - 1f);
        float w = Mathf.Clamp(c.width * width, 1f, width - x), h = Mathf.Clamp(c.height * height, 1f, height - y);
        return new Rect(x, y, w, h);
    }

    /// <summary>Creates (or reuses) an RGBA32 texture of the requested size and its sprite.</summary>
    protected void EnsureTexture(int width, int height){
        if (rp.tex2D == null || rp.tex2D.width != width || rp.tex2D.height != height || rp.tex2D.format != TextureFormat.RGBA32){
            rp.tex2D = new Texture2D(width, height, TextureFormat.RGBA32, false);
            sprite = null;
            // The new texture has no image.
            ImageSerial = 0;
            ImageBlock = 0;
        }
        if (pixels == null || pixels.Length != width * height){
            pixels = new Color32[width * height];
        }
        if (sprite == null || sprite.texture != rp.tex2D){
            sprite = Sprite.Create(rp.tex2D, CropPixels(width, height), new Vector2(0.5f, 0.5f));
        }
        if (rp.fractalImage != null && rp.fractalImage.sprite != sprite){
            rp.fractalImage.sprite = sprite;
        }
    }
}
