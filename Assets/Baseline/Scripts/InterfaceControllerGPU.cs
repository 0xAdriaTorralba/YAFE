using UnityEngine;

/// The two views of the 2D GPU page: reset, the Julia constant and the smooth movement of their cameras.
/// The shell, the gestures (YAFE.Input) and the shared links call it.
[RequireComponent(typeof(FractalParametersListenerGPU))]
public class InterfaceControllerGPU : MonoBehaviour
{

    [SerializeField] private MandelbrotGPU fractalMandelbrot;
    [SerializeField] private JuliaGPU fractalJulia;

    private CoordinatesListener clMandelbrot, clJulia;
    private CameraMovementController cameraMandelbrot, cameraJulia;

    void Awake()
    {
        clMandelbrot = fractalMandelbrot.GetComponent<CoordinatesListener>();
        clJulia = fractalJulia.GetComponent<CoordinatesListener>();
        cameraMandelbrot = fractalMandelbrot.GetComponent<CameraMovementController>();
        cameraJulia = fractalJulia.GetComponent<CameraMovementController>();
        GetComponent<FractalParametersListenerGPU>().GpuOptions.SmoothMovement.Changed += on => {
            cameraMandelbrot.ToggleSmoothMovement();
            cameraJulia.ToggleSmoothMovement();
        };
    }

    public void RestartFractalMandelbrot(){
        Restart(cameraMandelbrot);
    }

    public void RestartFractalJulia(){
        Restart(cameraJulia);
    }

    private static void Restart(CameraMovementController view){
        view.SetZoom(2.0f);
        view.SetPosition(0.0f, 0.0f);
    }

    // Sets the Julia constant c (mouse on the Mandelbrot view, or a tap on touch screens).
    public void SelectJuliaSeed(double re, double im){
        fractalJulia.UpdateSeed((float)re, (float)im);
        RestartFractalJulia();
    }

    // Reset view button (touch screens); same as the R key over each view.
    public void ResetViews(){
        RestartFractalMandelbrot();
        RestartFractalJulia();
    }

    // The left button pans, and a click or a hold picks c, in FractalGestureInput ([43] task D).
    void Update()
    {
        // The page keys do nothing while the user types in a text field of the shell (a bookmark name, a value).
        if (!Input.GetKey(KeyCode.R) || YAFE.UI.Toolkit.ToolkitShell.KeysTaken) return;
        if (clMandelbrot.getIsPointerIn()) RestartFractalMandelbrot();
        if (clJulia.getIsPointerIn()) RestartFractalJulia();
    }

}
