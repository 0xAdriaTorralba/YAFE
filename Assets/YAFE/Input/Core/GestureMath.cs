using UnityEngine;

namespace YAFE.Input {

    // Visible window of a 2D fractal: centre (cx, cy) and half extents (hx, hy) in the complex plane.
    // A view coordinate u in [0,1] maps to c = centre + half * (2u - 1).
    public struct ViewWindow {
        public double cx, cy, hx, hy;

        public ViewWindow(double cx, double cy, double hx, double hy) {
            this.cx = cx; this.cy = cy; this.hx = hx; this.hy = hy;
        }

        public double ToComplexX(double u) { return cx + hx * (2.0 * u - 1.0); }
        public double ToComplexY(double v) { return cy + hy * (2.0 * v - 1.0); }
    }

    // Pure gesture math. No scene access, so it is covered by EditMode tests.
    public static class GestureMath {

        public const float MinPinchDistance = 8f;

        // Ratio of finger distances: > 1 when the fingers move apart (zoom in).
        public static float PinchFactor(Vector2 a0, Vector2 b0, Vector2 a1, Vector2 b1, float minDistance = MinPinchDistance) {
            float d0 = Vector2.Distance(a0, b0);
            float d1 = Vector2.Distance(a1, b1);
            if (d0 < minDistance || d1 < minDistance) return 1f;
            return d1 / d0;
        }

        public static Vector2 Midpoint(Vector2 a, Vector2 b) {
            return (a + b) * 0.5f;
        }

        // Signed rotation of the finger pair in degrees (counter-clockwise positive).
        public static float TwistDegrees(Vector2 a0, Vector2 b0, Vector2 a1, Vector2 b1) {
            Vector2 v0 = b0 - a0, v1 = b1 - a1;
            if (v0.sqrMagnitude < 1e-6f || v1.sqrMagnitude < 1e-6f) return 0f;
            return Vector2.SignedAngle(v0, v1);
        }

        // Zooms by factor (> 1 = in) keeping the complex point under the pivot (view coords u, v in [0,1]) fixed.
        public static ViewWindow ZoomAbout(ViewWindow w, double factor, double pivotU, double pivotV) {
            if (factor <= 0.0) return w;
            double px = w.ToComplexX(pivotU), py = w.ToComplexY(pivotV);
            var r = new ViewWindow();
            r.hx = w.hx / factor;
            r.hy = w.hy / factor;
            r.cx = px + (w.cx - px) / factor;
            r.cy = py + (w.cy - py) / factor;
            return r;
        }

        // Moves the window so the content follows a drag of (du, dv) view fractions.
        public static ViewWindow PanBy(ViewWindow w, double du, double dv) {
            return new ViewWindow(w.cx - 2.0 * w.hx * du, w.cy - 2.0 * w.hy * dv, w.hx, w.hy);
        }

        // Transform that shows an image rendered for window 'rendered' as if it were window 'target':
        // uniform scale and offset in view fractions (multiply the offset by the view size).
        public static void PreviewTransform(ViewWindow rendered, ViewWindow target, out float scale, out Vector2 offsetFraction) {
            double k = target.hx != 0.0 ? rendered.hx / target.hx : 1.0;
            scale = (float)k;
            double ox = target.hx != 0.0 ? (rendered.cx - target.cx) / (2.0 * target.hx) : 0.0;
            double oy = target.hy != 0.0 ? (rendered.cy - target.cy) / (2.0 * target.hy) : 0.0;
            offsetFraction = new Vector2((float)ox, (float)oy);
        }

        // Thresholds are given for a 160 dpi screen; this scales them to the device (1x .. 4x).
        public static float DpiScale(float dpi) {
            return dpi > 0f ? Mathf.Clamp(dpi / 160f, 1f, 4f) : 1f;
        }

        // UV inside the preview image that is shown at baseUV of the (unmoved) view, when the preview image is
        // scaled by k and offset by offsetFraction view sizes (see PreviewTransform).
        public static Vector2 PreviewUV(Vector2 baseUV, float k, Vector2 offsetFraction) {
            if (k == 0f) return baseUV;
            return (baseUV - new Vector2(0.5f, 0.5f) - offsetFraction) / k + new Vector2(0.5f, 0.5f);
        }

        // True when two windows differ by more than a tiny fraction of their size (no redraw needed otherwise).
        public static bool WindowChanged(ViewWindow a, ViewWindow b, double relEps = 1e-9) {
            double s = System.Math.Max(System.Math.Abs(a.hx), 1e-300);
            return System.Math.Abs(a.hx - b.hx) > s * relEps || System.Math.Abs(a.hy - b.hy) > s * relEps
                || System.Math.Abs(a.cx - b.cx) > s * relEps || System.Math.Abs(a.cy - b.cy) > s * relEps;
        }

        // Keeps the half size in [minHalf, maxHalf] (both axes scaled together) and the centre in [-maxCentre, maxCentre].
        public static ViewWindow ClampWindow(ViewWindow w, double minHalf, double maxHalf, double maxCentre) {
            var r = w;
            double h = System.Math.Max(System.Math.Abs(w.hx), 1e-300);
            double clamped = System.Math.Min(maxHalf, System.Math.Max(minHalf, h));
            double f = clamped / h;
            r.hx = w.hx * f;
            r.hy = w.hy * f;
            r.cx = System.Math.Min(maxCentre, System.Math.Max(-maxCentre, w.cx));
            r.cy = System.Math.Min(maxCentre, System.Math.Max(-maxCentre, w.cy));
            return r;
        }

        public static bool IsTap(float duration, float travelPx, float maxDuration = 0.3f, float maxTravelPx = 20f) {
            return duration <= maxDuration && travelPx <= maxTravelPx;
        }

        public const float DoubleTapInterval = 0.35f;

        public static bool IsDoubleTap(float previousTapTime, Vector2 previousTapPos, float tapTime, Vector2 tapPos,
                                       float maxInterval = DoubleTapInterval, float maxDistancePx = 50f) {
            if (previousTapTime < 0f) return false;
            float dt = tapTime - previousTapTime;
            return dt > 0f && dt <= maxInterval && Vector2.Distance(previousTapPos, tapPos) <= maxDistancePx;
        }

        // Zoom factor for a scroll wheel or trackpad delta (positive = zoom in). 1 notch = 10 %.
        public static float WheelFactor(float scrollDelta, float perNotch = 1.1f) {
            return Mathf.Pow(perNotch, scrollDelta);
        }
    }
}
