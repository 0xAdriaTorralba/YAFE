using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using YAFE.Compute;


[DefaultExecutionOrder(-50)]
public class MandelbrotCPU : FractalCPU
{
    protected override string FractalName { get { return "Mandelbrot"; } }
    protected override bool IsJulia { get { return false; } }

    protected override void Start(){
        base.Start();
        // WebGL builds only: "?yafeBench=1" in the page URL runs the CPU benchmark and logs it to the console.
        if (!string.IsNullOrEmpty(WebWorkerRenderer.GetQueryParam("yafeBench"))){
            StartCoroutine(WebBenchmark());
        }
    }

    public override void StartDraw(){
        BeginRender();
    }

    public new void ResetRenderParameters(){
        rp.xmax = 2.0;
        rp.ymax = 2.0;
        rp.panX = -0.5;
        rp.panY = 0.0;

    }

    /// <summary>
    /// WebGL benchmark (750x750 at 500 iterations, current view; "yafeBenchIters=N" in the page URL sets other
    /// iterations). It times the real UI paths: the single-thread coroutine and Web Workers, each as a one-pass
    /// render (progressive off) and as a progressive render with its time to the first image. It also times a
    /// blocking single-thread wasm render and compares every image with the C# kernel image.
    /// Results go to the browser console as "[YAFE-BENCH]".
    /// </summary>
    private IEnumerator WebBenchmark(){
        // Let the first renders (Mandelbrot + Julia) finish.
        yield return new WaitForSeconds(1.0f);
        while (!rp.finished){
            yield return null;
        }
        yield return new WaitForSeconds(1.0f);

        int savedIters = fp.maxIters;
        bool savedParallel = rp.parallel;
        bool savedProgressive = progressive;
        float savedCoarseMin = coarseMinRemainingMs;
        int iters;
        if (!int.TryParse(WebWorkerRenderer.GetQueryParam("yafeBenchIters"), out iters)){
            iters = 500;
        }
        fp.maxIters = Mathf.Clamp(iters, 1, 100000);
        KernelParams p = BuildParams();
        Debug.Log("[YAFE-BENCH] start " + p.Width + "x" + p.Height + " iters=" + p.MaxIters +
                  " workersAvailable=" + WebWorkerRenderer.IsAvailable + " workers=" + WebWorkerRenderer.WorkerCount +
                  " view=" + rp.panX.ToString("R") + "," + rp.panY.ToString("R") + "," + rp.xmax.ToString("R"));

        // 1. Blocking single-thread render of the C# kernel (wasm) on the main thread.
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        Color32[] reference = FractalKernel.Render(in p);
        watch.Stop();
        Debug.Log("[YAFE-BENCH] wasm-single-thread-blocking ms=" + watch.Elapsed.TotalMilliseconds.ToString("F1"));
        yield return null;

        // 2. The UI single-thread path, one pass (frame budget, rows shown as they are rendered).
        progressive = false;
        yield return BenchmarkRender(false);
        Debug.Log("[YAFE-BENCH] ui-single-thread-progressive ms=" + LastRenderMs.ToString("F1") + " backend=" + LastRenderBackend);

        // 3. The UI parallel path, one pass (Web Workers on WebGL).
        yield return BenchmarkRender(true);
        Debug.Log("[YAFE-BENCH] ui-parallel ms=" + LastRenderMs.ToString("F1") + " backend=" + LastRenderBackend);

        // 4. Compare the parallel image with the C# kernel image.
        LogCompare("workers-vs-csharp", reference);

        // 5. The same two paths as progressive renders. The coarse image is always shown here, so firstImageMs
        //    is the time from the start of the render to the first complete image in the texture.
        progressive = true;
        coarseMinRemainingMs = 0f;
        yield return BenchmarkRender(false);
        LogPasses("ui-single-thread-passes");
        LogCompare("single-thread-passes-vs-csharp", reference);
        yield return BenchmarkRender(true);
        LogPasses("ui-parallel-passes");
        LogCompare("parallel-passes-vs-csharp", reference);

        fp.maxIters = savedIters;
        rp.parallel = savedParallel;
        progressive = savedProgressive;
        coarseMinRemainingMs = savedCoarseMin;
        Debug.Log("[YAFE-BENCH] done");
    }

    private IEnumerator BenchmarkRender(bool parallel){
        rp.parallel = parallel;
        StartDraw();
        yield return null;
        while (!rp.finished){
            yield return null;
        }
    }

    private void LogPasses(string name){
        Debug.Log("[YAFE-BENCH] " + name + " ms=" + LastRenderMs.ToString("F1") + " firstImageMs=" + LastFirstImageMs.ToString("F1") +
                  " firstBlock=" + LastFirstImageBlock + " passes=" + LastRenderPasses + " backend=" + LastRenderBackend);
    }

    private void LogCompare(string name, Color32[] reference){
        Color32[] image = rp.tex2D.GetPixels32();
        int differing = 0, maxDiff = 0;
        for (int k = 0; k < reference.Length; k++){
            int d = Math.Max(Math.Max(Math.Abs(reference[k].r - image[k].r), Math.Abs(reference[k].g - image[k].g)),
                             Math.Abs(reference[k].b - image[k].b));
            if (d > 0) differing++;
            if (d > maxDiff) maxDiff = d;
        }
        Debug.Log("[YAFE-BENCH] compare " + name + " pixels=" + reference.Length + " differing=" + differing + " maxChannelDiff=" + maxDiff);
    }
}
