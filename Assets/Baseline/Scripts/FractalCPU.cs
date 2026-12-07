using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System;
using TMPro;
using YAFE.Compute;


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
/// </summary>
public abstract class FractalCPU : Fractal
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
        // A render that was cut off because the object was disabled restarts when it comes back.
        if (interrupted){
            interrupted = false;
            BeginRender();
        }
    }

    protected virtual void OnDisable(){
        if (!rp.finished && (rp.drawingThread != null || parallelJob != null || webJob != 0)){
            interrupted = true;
        }
        CancelJobs();
        rp.drawingThread = null;
    }

    protected virtual void OnDestroy(){
        CancelJobs();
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
        if (RenderSerial == 0 || !p.SameFractalAs(in renderParams)){
            renderContent++;
        }
        renderParams = p;
        RenderSerial++;
        renderCx = rp.panX;
        renderCy = rp.panY;
        renderHx = rp.xmax;
        renderHy = rp.ymax;
        rp.drawingThread = StartCoroutine(RenderRoutine(p, RenderSerial));
    }

    protected void StopRender(){
        if (rp.drawingThread != null){
            StopCoroutine(rp.drawingThread);
            rp.drawingThread = null;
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
            sprite = Sprite.Create(rp.tex2D, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f));
        }
        if (rp.fractalImage != null && rp.fractalImage.sprite != sprite){
            rp.fractalImage.sprite = sprite;
        }
    }
}
