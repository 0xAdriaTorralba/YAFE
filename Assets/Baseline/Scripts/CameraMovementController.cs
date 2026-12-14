using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System;

public class CameraMovementController : MonoBehaviour
{

    private CoordinatesListener coordinatesListener;

    private FractalGPU fractal;

    private bool smoothMovement = true;

    // View state is kept in double precision so deep zooms are not limited by float.
    public double scale = 5.0;

    // Zoom limit: about 1e-13 with the double-precision GPU API (yafe/shaders-fractals),
    // 5e-6 with the float API, where smaller values only show float pixelation.
    public const double MinZoomDouble = 1e-13;
    public const double MinZoomFloat = 5e-6;
    private double minZoom = MinZoomFloat;

    // The zoom value is the width of the square view. At the widest zoom the narrow side of the part on screen is
    // MaxZoom wide: 4.5 shows the whole Mandelbrot set (x -2..0.47, y +-1.12) with a margin of 0.25 at the start
    // centre 0, also the thin tip at x -2 ([43] G2). The UI Toolkit shell shows a crop of the square
    // (RawImage.uvRect, YAFE.UI.ViewCrop), so there the square can be wider; without a crop the limit is MaxZoom.
    // The start view stays at width 2.
    public const double MaxZoom = 4.5;
    public const double StartZoom = 2.0;
    private RawImage view;

    private double smoothScale;
    private double newX, newY, smoothX, smoothY;

    private Action<double> pushZoom;
    private Action<double, double> pushPosition;

    void Awake(){
        // The scene asks for a larger zoom; before the limit was MaxZoom it gave the start view width 2. Keep that.
        if (scale > StartZoom) scale = StartZoom;
        view = GetComponent<RawImage>();
        fractal = GetComponent<FractalGPU>();
        coordinatesListener = GetComponent<CoordinatesListener>();
        if (fractal != null){
            pushZoom = YAFE.UI.FractalGpuBridge.ZoomSetter(fractal);
            pushPosition = YAFE.UI.FractalGpuBridge.PositionSetter(fractal);
            minZoom = YAFE.UI.FractalGpuBridge.HasDoubleApi(fractal) ? MinZoomDouble : MinZoomFloat;
        }
    }

    void Start()
    {
        if (fractal is MandelbrotGPU){
            fractal = (MandelbrotGPU) fractal;
        }
        if (fractal is JuliaGPU){
            fractal = (JuliaGPU) fractal;
        }
    }

    public double MinZoom { get { return minZoom; } }

    // The widest zoom now: MaxZoom over the narrow side of the crop on screen (MaxZoom without a crop).
    public double MaxZoomNow {
        get {
            if (view == null) return MaxZoom;
            Rect c = view.uvRect;
            double side = Math.Min(c.width, c.height);
            return side > 0.05 && side < 1.0 ? MaxZoom / side : MaxZoom;
        }
    }

    private void HandleInputs(){
        // No keys while the user types in a text field of the shell (W A S D and +/- are letters of a name).
        if (YAFE.UI.Toolkit.ToolkitShell.Typing) return;

        // Capture inputs
        // Plus also on the '=' key and the keypad (most layouts have no dedicated Plus key).
        bool zoomInKey = Input.GetKey(KeyCode.Plus) || Input.GetKey(KeyCode.KeypadPlus) || Input.GetKey(KeyCode.Equals);
        bool zoomOutKey = Input.GetKey(KeyCode.Minus) || Input.GetKey(KeyCode.KeypadMinus);
        // The wheel zooms around the pointer in FractalGestureInput ([43] task D); the keys zoom here.
        if (zoomInKey){
            scale *= .98;

        }else if (zoomOutKey){
            scale *= 1.02;
        }

        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
        {
            newY -= .01 * scale;
        }
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
        {
            newY += .01 * scale;
        }
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
        {
            newX += .01 * scale;
        }
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
        {
            newX -= .01 * scale;
        }


    }

    void Update(){
        if (coordinatesListener.getIsPointerIn()){
            HandleInputs();

        }
        if (smoothMovement){
            // Apply Lerp function for smooth view
            smoothScale += (scale - smoothScale) * .05;
            smoothX += (newX - smoothX) * .05;
            smoothY += (newY - smoothY) * .05;
        }else{
            smoothScale = scale;
            smoothX = newX;
            smoothY = newY;
        }

        Clamp();

        pushZoom(smoothScale);
        pushPosition(smoothX, smoothY);

    }

    private void Clamp(){
        newX = Math.Max(-2.0, Math.Min(2.0, newX));
        newY = Math.Max(-2.0, Math.Min(2.0, newY));
        scale = Math.Max(minZoom, Math.Min(MaxZoomNow, scale));
    }

    public void SetZoom(double zoom){
        scale = zoom;
    }

    public void SetPosition(double x, double y){
        newX = x;
        newY = y;
    }

    public double GetZoom(){
        return scale;
    }

    public double GetPositionX(){
        return newX;
    }

    public double GetPositionY(){
        return newY;
    }

    public Vector2 GetPosition(){
        return new Vector2((float)newX, (float)newY);
    }

    // Zoom and position drawn this frame (the smoothed values that trail the target while smooth movement runs).
    public double GetDisplayedZoom(){
        return smoothScale;
    }

    public double GetDisplayedPositionX(){
        return smoothX;
    }

    public double GetDisplayedPositionY(){
        return smoothY;
    }

    // Shows the target zoom and position at once (direct manipulation with touch gestures).
    public void SnapToTarget(){
        Clamp();
        smoothScale = scale;
        smoothX = newX;
        smoothY = newY;
    }

    public void ToggleSmoothMovement(){
        smoothMovement = !smoothMovement;
    }

}
