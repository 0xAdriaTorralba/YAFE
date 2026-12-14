using System;

namespace YAFE.UI.Toolkit {

    // Wheel and trackpad zoom of the 2D views in the UI Toolkit shell ([43] task D, desktop mouse).
    // The browser gives wheel events in pixels (deltaMode 0), lines (1) or pages (2); a mouse notch is about 100-120 px,
    // a two-finger trackpad scroll gives many small deltas, and a trackpad pinch comes as a wheel event with ctrlKey.
    // The values here are the natural log of the zoom factor (positive = zoom in), so the events of a frame add up.
    //  - Wheel and trackpad scroll: x1.2 per 120 px, proportional to the delta (the same on the CPU and GPU pages).
    //  - Pinch (ctrlKey): exp(-deltaY / 100), each event limited to 50 px, so a smooth zoom that follows the fingers.
    public static class PointerWheel {

        public const double NotchPixels = 120.0;
        public const double PerNotch = 1.2;
        public const double LinePixels = 40.0;     // Firefox: 3 lines per notch
        public const double PagePixels = 800.0;
        public const double PinchPixels = 100.0;   // e-fold of the pinch zoom
        public const double PinchMaxPixels = 50.0;

        // A browser deltaY in pixels.
        public static double ToPixels(double deltaY, int deltaMode) {
            if (deltaMode == 1) return deltaY * LinePixels;
            if (deltaMode == 2) return deltaY * PagePixels;
            return deltaY;
        }

        // ln(zoom factor) of a wheel or trackpad scroll of deltaY pixels (positive deltaY = scroll down = zoom out).
        public static double LogFactorScroll(double deltaYPixels) {
            if (double.IsNaN(deltaYPixels) || double.IsInfinity(deltaYPixels)) return 0.0;
            return -deltaYPixels / NotchPixels * Math.Log(PerNotch);
        }

        // ln(zoom factor) of one pinch event (a wheel event with ctrlKey) of deltaY pixels.
        public static double LogFactorPinch(double deltaYPixels) {
            if (double.IsNaN(deltaYPixels) || double.IsInfinity(deltaYPixels)) return 0.0;
            double d = Math.Max(-PinchMaxPixels, Math.Min(PinchMaxPixels, deltaYPixels));
            return -d / PinchPixels;
        }

        // ln(zoom factor) of Unity scroll notches (Input.mouseScrollDelta.y: +1 per notch up = zoom in).
        public static double LogFactorNotches(double notches) {
            if (double.IsNaN(notches) || double.IsInfinity(notches)) return 0.0;
            return notches * Math.Log(PerNotch);
        }

        // The zoom factor for GestureMath.ZoomAbout (> 1 zooms in), limited to x0.1..x10 per frame.
        public static float Factor(double logFactor) {
            double l = Math.Max(-Math.Log(10.0), Math.Min(Math.Log(10.0), logFactor));
            return (float)Math.Exp(l);
        }
    }
}
