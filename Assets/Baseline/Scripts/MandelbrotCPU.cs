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
    /// WebGL benchmark (750x750 at 500 iterations, current view): times the real UI paths (progressive
    /// single-thread coroutine vs Web Workers), plus a blocking single-thread wasm render, and compares
    /// the Web Worker image with the C# kernel image. Results go to the browser console as "[YAFE-BENCH]".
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
        fp.maxIters = 500;
        KernelParams p = BuildParams();
        Debug.Log("[YAFE-BENCH] start " + p.Width + "x" + p.Height + " iters=" + p.MaxIters +
                  " workersAvailable=" + WebWorkerRenderer.IsAvailable + " workers=" + WebWorkerRenderer.WorkerCount);

        // 1. Blocking single-thread render of the C# kernel (wasm) on the main thread.
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        Color32[] reference = FractalKernel.Render(in p);
        watch.Stop();
        Debug.Log("[YAFE-BENCH] wasm-single-thread-blocking ms=" + watch.Elapsed.TotalMilliseconds.ToString("F1"));
        yield return null;

        // 2. The UI single-thread path (progressive coroutine, frame budget).
        rp.parallel = false;
        StartDraw();
        yield return null;
        while (!rp.finished){
            yield return null;
        }
        Debug.Log("[YAFE-BENCH] ui-single-thread-progressive ms=" + LastRenderMs.ToString("F1") + " backend=" + LastRenderBackend);

        // 3. The UI parallel path (Web Workers on WebGL).
        rp.parallel = true;
        StartDraw();
        yield return null;
        while (!rp.finished){
            yield return null;
        }
        Debug.Log("[YAFE-BENCH] ui-parallel ms=" + LastRenderMs.ToString("F1") + " backend=" + LastRenderBackend);

        // 4. Compare the parallel image with the C# kernel image.
        Color32[] parallelImage = rp.tex2D.GetPixels32();
        int differing = 0, maxDiff = 0;
        for (int k = 0; k < reference.Length; k++){
            int d = Math.Max(Math.Max(Math.Abs(reference[k].r - parallelImage[k].r), Math.Abs(reference[k].g - parallelImage[k].g)),
                             Math.Abs(reference[k].b - parallelImage[k].b));
            if (d > 0) differing++;
            if (d > maxDiff) maxDiff = d;
        }
        Debug.Log("[YAFE-BENCH] compare workers-vs-csharp pixels=" + reference.Length + " differing=" + differing + " maxChannelDiff=" + maxDiff);

        fp.maxIters = savedIters;
        rp.parallel = savedParallel;
        Debug.Log("[YAFE-BENCH] done");
    }
}
