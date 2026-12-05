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
/// - parallel off: progressive single-thread coroutine (time-budgeted rows per frame, image updates as it goes);
/// - parallel on, desktop/editor: row-band System.Threading job (ParallelRenderJob) with real cancellation;
/// - parallel on, WebGL: JavaScript Web Workers (WebWorkerRenderer); falls back to the single-thread path
///   when Workers are not available or the job fails.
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

    /// <summary>Last finished render: wall time in milliseconds and backend description (benchmarks, logs).</summary>
    public double LastRenderMs { get; private set; }
    public string LastRenderBackend { get; private set; }

    protected Color32[] pixels;
    private byte[] rawBuffer;
    private Sprite sprite;
    private ParallelRenderJob parallelJob;
    private int webJob;
    private bool interrupted;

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
    /// WebGL: InterfaceController.Awake turns the parallel toggle off because C# threads do not run in the
    /// browser. The CPU renderer runs in JavaScript Web Workers there, so turn parallel rendering back on
    /// when the browser supports Workers. MandelbrotCPU and JuliaCPU run Start before InterfaceController
    /// (DefaultExecutionOrder -50), so this happens after its Awake and before its first render.
    /// </summary>
    protected virtual void Start(){
        #if UNITY_WEBGL && !UNITY_EDITOR
            if (!WebWorkerRenderer.IsAvailable){
                Debug.Log("[YAFE] Web Workers unavailable: " + FractalName + " CPU renders stay single-threaded.");
                return;
            }
            rp.parallel = true;
            if (!webToggleEnabled){
                webToggleEnabled = true;
                GameObject toggleObject = GameObject.FindGameObjectWithTag("ParallelToggle");
                Toggle toggle = toggleObject != null ? toggleObject.GetComponent<Toggle>() : null;
                if (toggle != null){
                    toggle.interactable = true;
                    toggle.SetIsOnWithoutNotify(true);
                }
                Debug.Log("[YAFE] Parallel CPU rendering enabled with " + WebWorkerRenderer.WorkerCount + " Web Workers.");
            }
        #endif
    }

    private static bool webToggleEnabled;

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
        rp.drawingThread = StartCoroutine(RenderRoutine(BuildParams()));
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

    private IEnumerator RenderRoutine(KernelParams p){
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

        string backend = null;
        if (rp.parallel && WebWorkerRenderer.IsAvailable){
            int job = WebWorkerRenderer.Start(p);
            webJob = job;
            WebWorkerRenderer.JobState state = job != 0 ? WebWorkerRenderer.State(job) : WebWorkerRenderer.JobState.Failed;
            // Watchdog on pool activity (band results of any job), not on this job's progress: free workers
            // serve the oldest job first, so this job can wait while the pool is busy. Frame time is capped
            // per frame, so a page freeze or sleep does not count as a stall.
            WorkerStallWatchdog watchdog = new WorkerStallWatchdog(webWorkerStallSeconds);
            while (state == WebWorkerRenderer.JobState.Running){
                float progress = WebWorkerRenderer.Progress(job);
                if (watchdog.Tick(WebWorkerRenderer.PoolActivity(), Time.unscaledDeltaTime)){
                    // No band came back from any worker for too long (worker hung without an error event, ...).
                    Debug.LogWarning("[YAFE] Web Worker pool returned no band for " + webWorkerStallSeconds + " s (job #" + job + ").");
                    state = WebWorkerRenderer.JobState.Failed;
                    break;
                }
                SetRowsDone(p, Mathf.RoundToInt(Mathf.Max(0f, progress) * p.Height));
                yield return null;
                state = WebWorkerRenderer.State(job);
            }
            webJob = 0;
            if (state == WebWorkerRenderer.JobState.Done){
                int bytes = p.Width * p.Height * 4;
                if (rawBuffer == null || rawBuffer.Length != bytes) rawBuffer = new byte[bytes];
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
            ParallelRenderJob job = new ParallelRenderJob(p, pixels).Start();
            parallelJob = job;
            while (!job.IsCompleted){
                SetRowsDone(p, job.RowsDone);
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
            // Progressive single-thread path: renders rows until the frame budget is spent, then shows them.
            int row = 0;
            while (row < p.Height){
                row = RenderRowsWithinBudget(p, row, singleThreadFrameBudgetMs);
                SetRowsDone(p, row);
                rp.tex2D.SetPixels32(pixels);
                rp.tex2D.Apply(false);
                if (row < p.Height){
                    yield return null;
                }
            }
            backend = "single thread";
        }

        SetRowsDone(p, p.Height);
        if (backend.StartsWith("Web Workers", StringComparison.Ordinal)){
            // Keep the managed copy in sync for subclasses that redraw from it (Julia orbit overlay).
            pixels = rp.tex2D.GetPixels32();
        }
        OnRenderComplete();
        watch.Stop();
        LastRenderMs = watch.Elapsed.TotalMilliseconds;
        LastRenderBackend = backend;
        rp.finished = true;
        rp.drawingThread = null;
        Debug.Log("[YAFE] " + FractalName + " render " + p.Width + "x" + p.Height + " iters=" + p.MaxIters +
                  " backend=" + backend + " ms=" + LastRenderMs.ToString("F1"));
        LogsController.UpdateLogs(new string[] {FractalName + " drawing corroutine finished successfully in " + (LastRenderMs/1000.0).ToString("F2") + "s! (" + backend + ")"}, "#75FF00");
    }

    private int RenderRowsWithinBudget(KernelParams p, int row, float budgetMs){
        System.Diagnostics.Stopwatch frame = System.Diagnostics.Stopwatch.StartNew();
        do {
            FractalKernel.RenderRow(in p, row, pixels);
            row++;
        } while (row < p.Height && frame.Elapsed.TotalMilliseconds < budgetMs);
        return row;
    }

    /// <summary>Called on the main thread when the texture and <see cref="pixels"/> hold the finished image.</summary>
    protected virtual void OnRenderComplete(){
    }

    private void SetRowsDone(KernelParams p, int rows){
        rp.count = Mathf.Clamp(rows, 0, p.Height) * p.Width;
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
