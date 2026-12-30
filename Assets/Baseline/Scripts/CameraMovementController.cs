using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System;
using YAFE.Input;
using YAFE.Numerics;

public class CameraMovementController : MonoBehaviour
{

    private CoordinatesListener coordinatesListener;

    private FractalGPU fractal;

    private bool smoothMovement = true;

    // View state is kept in double precision so deep zooms are not limited by float.
    public double scale = 5.0;

    // Zoom limit of the double-single rendering. A fractal that the perturbation path draws goes deeper: MinZoomNow.
    public const double MinZoom = 1e-13;

    // The smooth movement ends when the view is within this fraction of the view size of its target (0.1 pixel of
    // a view of 1024 pixels). See Update.
    public const double RestFraction = 1e-4;

    // Origin of the position values, with many digits, for a deep view (docs/deep-zoom/DESIGN.md, section 8):
    // the view centre is origin - position. Null is 0: then the centre is -position, as before. Clamp keeps the
    // origin that the view size needs (GestureMath.Anchor): none above a size of 1e-9, and near the centre below it.
    private DeepNumber originX, originY;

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

    void Awake(){
        // The scene asks for a larger zoom; before the limit was MaxZoom it gave the start view width 2. Keep that.
        if (scale > StartZoom) scale = StartZoom;
        view = GetComponent<RawImage>();
        fractal = GetComponent<FractalGPU>();
        coordinatesListener = GetComponent<CoordinatesListener>();
    }

    // The smallest zoom now: 1e-32 where the perturbation path draws the fractal, else MinZoom.
    public double MinZoomNow {
        get { return fractal != null ? fractal.MinZoom : MinZoom; }
    }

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
        // No keys while the user types in a text field of the shell (W A S D and +/- are letters of a name), or while the
        // shell has the keyboard focus (it moves the view with the focus itself).
        if (YAFE.UI.Toolkit.ToolkitShell.KeysTaken) return;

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

        // The smooth movement ends at its target. Without this the view gets nearer by smaller and smaller amounts
        // for many seconds, and the page draws the view again for each of those frames
        // (docs/deep-zoom/DESIGN.md, section 14).
        if (smoothMovement && AtRest(RestFraction)){
            smoothScale = scale;
            smoothX = newX;
            smoothY = newY;
        }

        fractal.UpdateZoom(smoothScale);
        fractal.UpdateView(originX, originY, smoothX, smoothY);

    }

    private bool HasOrigin { get { return !ReferenceEquals(originX, null) || !ReferenceEquals(originY, null); } }

    private void Clamp(){
        scale = Math.Max(MinZoomNow, Math.Min(MaxZoomNow, scale));
        if (!HasOrigin && scale >= 2.0 * GestureMath.DeepHalfSize){
            // A view that a double holds: as before.
            newX = Math.Max(-2.0, Math.Min(2.0, newX));
            newY = Math.Max(-2.0, Math.Min(2.0, newY));
            return;
        }
        // The centre stays in [-2, 2], and the view gets the origin that its size needs.
        double h = 0.5 * scale;
        ViewWindow target = GestureMath.ClampWindow(new ViewWindow(originX, originY, -newX, -newY, h, h), h, h, 2.0);
        target = GestureMath.Anchor(target);
        MoveOrigin(target.ox, target.oy);
        newX = 0.0 - target.cx;
        newY = 0.0 - target.cy;
    }

    // Changes the origin. The displayed position keeps its place in the plane; the caller sets the target position.
    private void MoveOrigin(DeepNumber ox, DeepNumber oy){
        if (ReferenceEquals(ox, originX) && ReferenceEquals(oy, originY)) return;
        ViewWindow shown = GestureMath.Rebase(new ViewWindow(originX, originY, -smoothX, -smoothY, 0.0, 0.0), ox, oy);
        smoothX = 0.0 - shown.cx;
        smoothY = 0.0 - shown.cy;
        originX = ox;
        originY = oy;
    }

    public void SetZoom(double zoom){
        // A value that is not a number changes nothing (the view would be lost).
        if (double.IsNaN(zoom) || double.IsInfinity(zoom)) return;
        scale = zoom;
    }

    // The view centre becomes (-x, -y): a position without an origin, as before.
    public void SetPosition(double x, double y){
        SetView(null, null, x, y);
    }

    // The view centre becomes origin - (x, y). The origin has many digits (deep zoom); null is 0.
    public void SetView(DeepNumber ox, DeepNumber oy, double x, double y){
        // Values that are not numbers change nothing (the view would be lost).
        if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y)) return;
        MoveOrigin(ox, oy);
        newX = x;
        newY = y;
    }

    // The view centre becomes (x, y), with all the digits.
    public void SetCentre(DeepNumber x, DeepNumber y){
        SetView(x, y, 0.0, 0.0);
    }

    public double GetZoom(){
        return scale;
    }

    // The position without an origin: minus the view centre, rounded to a double.
    public double GetPositionX(){
        return ReferenceEquals(originX, null) ? newX : -GetCentreX().ToDouble();
    }

    public double GetPositionY(){
        return ReferenceEquals(originY, null) ? newY : -GetCentreY().ToDouble();
    }

    // The origin (null is 0) and the position from it: the view centre is origin - position.
    public DeepNumber OriginX { get { return originX; } }
    public DeepNumber OriginY { get { return originY; } }
    public double GetOffsetX(){ return newX; }
    public double GetOffsetY(){ return newY; }

    // The view centre with all its digits. The page reads its view each frame (status line, link), so the
    // number of the last call is kept: a view that does not move makes no new objects.
    public DeepNumber GetCentreX(){
        if (ReferenceEquals(centreX, null) || !ReferenceEquals(centreOriginX, originX) || centreOffsetX != newX){
            centreX = (ReferenceEquals(originX, null) ? DeepNumber.Zero : originX).Add(-newX);
            centreOriginX = originX;
            centreOffsetX = newX;
        }
        return centreX;
    }

    public DeepNumber GetCentreY(){
        if (ReferenceEquals(centreY, null) || !ReferenceEquals(centreOriginY, originY) || centreOffsetY != newY){
            centreY = (ReferenceEquals(originY, null) ? DeepNumber.Zero : originY).Add(-newY);
            centreOriginY = originY;
            centreOffsetY = newY;
        }
        return centreY;
    }

    private DeepNumber centreX, centreY, centreOriginX, centreOriginY;
    private double centreOffsetX, centreOffsetY;

    // Zoom and position drawn this frame (the smoothed values that trail the target while smooth movement runs).
    public double GetDisplayedZoom(){
        return smoothScale;
    }

    public double GetDisplayedPositionX(){
        return ReferenceEquals(originX, null) ? smoothX : -originX.Add(-smoothX).ToDouble();
    }

    public double GetDisplayedPositionY(){
        return ReferenceEquals(originY, null) ? smoothY : -originY.Add(-smoothY).ToDouble();
    }

    // The displayed position from the origin (see GetOffsetX).
    public double GetDisplayedOffsetX(){ return smoothX; }
    public double GetDisplayedOffsetY(){ return smoothY; }

    // True when the drawn view is the target view to within this fraction of the view size.
    public bool AtRest(double fraction){
        double tolerance = Math.Abs(scale) * fraction;
        return Math.Abs(smoothScale - scale) <= tolerance
            && Math.Abs(smoothX - newX) <= tolerance && Math.Abs(smoothY - newY) <= tolerance;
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
