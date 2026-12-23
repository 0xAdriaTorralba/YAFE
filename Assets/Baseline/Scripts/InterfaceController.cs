using System.Collections;
using UnityEngine;
using YAFE.UI;

/// The two views of the 2D CPU page: their window in the complex plane, the Julia constant and the multi-thread
/// choice. The shell, the gestures (YAFE.Input) and the shared links call it.
[RequireComponent(typeof(FractalParametersListener))]
public class InterfaceController : MonoBehaviour
{

    public const string PrefParallel = "yafe.parallel";

    // Factor of the view size for one right click.
    private const double ZoomStep = 0.5;

    [SerializeField] private MandelbrotCPU fractalMandelbrot;
    [SerializeField] private JuliaCPU fractalJulia;

    private CoordinatesListener clMandelbrot, clJulia;

    void Awake()
    {
        clMandelbrot = fractalMandelbrot.GetComponent<CoordinatesListener>();
        clJulia = fractalJulia.GetComponent<CoordinatesListener>();

        // This is the one place that sets the parallel flag at start. Multi-threaded rendering is on by
        // default on every platform and a saved "off" is respected. On WebGL it runs in Web Workers; when the
        // browser has none, the option is shown off and disabled and renders use one thread (the saved
        // choice is kept for a browser that has Workers).
        bool available = ParallelBackendAvailable();
        bool parallel = available && PlayerPrefs.GetInt(PrefParallel, 1) == 1;
        fractalJulia.rp.parallel = parallel;
        fractalMandelbrot.rp.parallel = parallel;
        SwitchParameter option = GetComponent<FractalParametersListener>().CpuOptions.Parallel;
        option.Reset(parallel, available);
        option.Changed += SetParallel;
        #if UNITY_WEBGL && !UNITY_EDITOR
            Debug.Log(available
                ? "[YAFE] Parallel CPU rendering " + (parallel ? "on" : "off (saved choice)") + "; " + YAFE.Compute.WebWorkerRenderer.WorkerCount + " Web Workers available."
                : "[YAFE] Web Workers unavailable: CPU renders use one thread.");
        #endif
    }

    void OnEnable(){
        StartCoroutine(DrawOpenedPage());
    }

    private IEnumerator DrawOpenedPage(){
        yield return new WaitForSeconds(0.1f);
        RefreshFractalMandelbrot();
        RefreshFractalJulia();
    }

    // WebGL: Web Workers (C# threads do not run in the browser). Other platforms: managed threads.
    public static bool ParallelBackendAvailable(){
        #if UNITY_WEBGL && !UNITY_EDITOR
            return YAFE.Compute.WebWorkerRenderer.IsAvailable;
        #else
            return true;
        #endif
    }

    private void SetParallel(bool value){
        PlayerPrefs.SetInt(PrefParallel, value ? 1 : 0);
        PlayerPrefs.Save();
        fractalMandelbrot.rp.parallel = value;
        fractalJulia.rp.parallel = value;
        RefreshFractalMandelbrot();
        RefreshFractalJulia();
    }

    public void RefreshFractalMandelbrot(){
        RoundWindow(fractalMandelbrot.rp);
        fractalMandelbrot.StartDraw();
    }

    public void RefreshFractalJulia(){
        RoundWindow(fractalJulia.rp);
        fractalJulia.RedrawCurrent();
    }

    private static void RoundWindow(RenderingParameters rp){
        rp.xmax = CpuViewWindow.Round(rp.xmax);
        rp.ymax = rp.xmax;
        rp.panX = CpuViewWindow.Round(rp.panX);
        rp.panY = CpuViewWindow.Round(rp.panY);
    }

    // ---- API for the input layer (YAFE.Input) and the shell ----

    // Sets the Julia constant c and redraws the Julia set (left click or tap on the Mandelbrot view).
    public void SelectJuliaSeed(double re, double im){
        fractalJulia.ResetRenderParameters();
        fractalJulia.StartDraw(re, im);
    }

    // Sets the visible window (centre and half size in the complex plane) of one view and redraws it.
    public void SetViewWindow(Fractal fractal, double centerX, double centerY, double halfWidth, double halfHeight){
        fractal.rp.xmax = CpuViewWindow.ClampHalfSize(halfWidth);
        fractal.rp.ymax = CpuViewWindow.ClampHalfSize(halfHeight);
        fractal.rp.panX = CpuViewWindow.ClampCentre(centerX);
        fractal.rp.panY = CpuViewWindow.ClampCentre(centerY);
        if (fractal is MandelbrotCPU){
            RefreshFractalMandelbrot();
        }else{
            RefreshFractalJulia();
        }
    }

    // Reset view button (touch screens); same as the R key over each view.
    public void ResetViews(){
        ResetMandelbrot();
        ResetJulia();
    }

    public void ResetMandelbrot(){
        fractalMandelbrot.ResetRenderParameters();
        fractalMandelbrot.StartDraw();
    }

    public void ResetJulia(){
        fractalJulia.ResetRenderParameters();
        fractalJulia.RedrawCurrent();
    }

    // The left button pans, and a click picks c, in FractalGestureInput ([43] task D).
    void Update()
    {
        if (Input.GetMouseButtonDown(1)){
            double factor = Input.GetKey(KeyCode.LeftShift) ? 1.0 / ZoomStep : ZoomStep;
            if (clMandelbrot.getIsPointerIn()){
                ZoomAtPointer(fractalMandelbrot, clMandelbrot, factor);
                fractalMandelbrot.StartDraw();
            }
            if (clJulia.getIsPointerIn()){
                ZoomAtPointer(fractalJulia, clJulia, factor);
                fractalJulia.RedrawCurrent();
            }
        }

        // The page keys do nothing while the user types in a text field of the shell (a bookmark name, a value).
        if (Input.GetKeyDown(KeyCode.R) && !YAFE.UI.Toolkit.ToolkitShell.KeysTaken){
            if (clMandelbrot.getIsPointerIn() && fractalMandelbrot.GetFinished()) ResetMandelbrot();
            if (clJulia.getIsPointerIn() && fractalJulia.GetFinished()) ResetJulia();
        }
    }

    // The point under the pointer becomes the centre of the view.
    private static void ZoomAtPointer(Fractal fractal, CoordinatesListener pointer, double factor){
        double re = fractal.GetViewPortX(pointer.getX());
        double im = fractal.GetViewPortY(pointer.getY());
        fractal.rp.panX = re;
        fractal.rp.panY = im;
        fractal.rp.xmax *= factor;
        fractal.rp.ymax *= factor;
    }

}
