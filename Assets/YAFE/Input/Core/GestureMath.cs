using UnityEngine;
using YAFE.Numerics;

namespace YAFE.Input {

    // Visible window of a 2D fractal: centre (cx, cy) and half extents (hx, hy) in the complex plane.
    // A view coordinate u in [0,1] maps to c = centre + half * (2u - 1).
    //
    // Deep zoom (docs/deep-zoom/DESIGN.md, section 8): a double cannot hold the centre of a view that is 1e-30 wide.
    // Such a window has an origin with many digits (ox, oy), and cx, cy are the small offset from it:
    // centre = origin + (cx, cy). A null origin is 0: then cx, cy are the centre, as in every window of before.
    // The functions of GestureMath keep the origin of a window, so a pan or a zoom step is exact at any depth.
    public struct ViewWindow {
        public double cx, cy, hx, hy;
        public DeepNumber ox, oy;

        public ViewWindow(double cx, double cy, double hx, double hy) {
            this.cx = cx; this.cy = cy; this.hx = hx; this.hy = hy;
            ox = null; oy = null;
        }

        public ViewWindow(DeepNumber ox, DeepNumber oy, double cx, double cy, double hx, double hy) {
            this.cx = cx; this.cy = cy; this.hx = hx; this.hy = hy;
            this.ox = ox; this.oy = oy;
        }

        public bool HasOrigin { get { return !ReferenceEquals(ox, null) || !ReferenceEquals(oy, null); } }

        // The centre as a double (origin + offset, rounded one time).
        public double CentreX { get { return Sum(ox, cx); } }
        public double CentreY { get { return Sum(oy, cy); } }

        // The centre with all its digits. The offset must be a number below DeepRange (GestureMath.Anchor
        // makes sure of that before it reads these).
        public DeepNumber DeepCentreX { get { return (ReferenceEquals(ox, null) ? DeepNumber.Zero : ox).Add(cx); } }
        public DeepNumber DeepCentreY { get { return (ReferenceEquals(oy, null) ? DeepNumber.Zero : oy).Add(cy); } }

        // The point of the plane at a view coordinate, as a double.
        public double ToComplexX(double u) { return Sum(ox, cx + hx * (2.0 * u - 1.0)); }
        public double ToComplexY(double v) { return Sum(oy, cy + hy * (2.0 * v - 1.0)); }

        // The numbers with many digits hold values below 2^32. An offset above this limit, or one that is not a
        // number, is added as a double (the digits of the origin have no use then).
        public const double DeepRange = 1e9;

        static double Sum(DeepNumber origin, double offset) {
            if (ReferenceEquals(origin, null)) return offset;
            if (!(System.Math.Abs(offset) < DeepRange)) return origin.ToDouble() + offset;
            return origin.Add(offset).ToDouble();
        }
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

        // ---- origin of a deep window ----

        // A window with a half size below this has an origin (Anchor). Above it a double holds the centre.
        public const double DeepHalfSize = 0.5e-9;

        // A deep window gets a new origin when its offset from the origin is above this many half sizes: a double
        // then still holds the offset with 13 digits below the size of the view.
        public const double MaxOffsetInHalfSizes = 2048.0;

        // a - b for two origins (null is 0), as a double.
        static double OriginDifference(DeepNumber a, DeepNumber b) {
            if (ReferenceEquals(a, b)) return 0.0;
            if (ReferenceEquals(a, null)) return -b.ToDouble();
            if (ReferenceEquals(b, null)) return a.ToDouble();
            return a.Subtract(b).ToDouble();
        }

        // The same window with another origin: the offset changes by the difference of the origins (rounded to a
        // double, so the result is exact only when the two origins are near in units of the window).
        public static ViewWindow Rebase(ViewWindow w, DeepNumber ox, DeepNumber oy) {
            var r = w;
            r.cx = w.cx + OriginDifference(w.ox, ox);
            r.cy = w.cy + OriginDifference(w.oy, oy);
            r.ox = ox;
            r.oy = oy;
            return r;
        }

        // The same window with the origin that its size needs:
        //  - not deep (half size deepHalf or more): no origin, the centre is a double, as before;
        //  - deep: an origin, and a new one (the centre of the window) when the offset is too large for a double.
        // A window that is in order comes back with the same origin objects.
        public static ViewWindow Anchor(ViewWindow w, double deepHalf = DeepHalfSize, double maxOffset = MaxOffsetInHalfSizes) {
            double h = System.Math.Abs(w.hx);
            if (!(h < deepHalf)) {
                return w.HasOrigin ? new ViewWindow(w.CentreX, w.CentreY, w.hx, w.hy) : w;
            }
            double limit = maxOffset * h;
            if (w.HasOrigin && System.Math.Abs(w.cx) <= limit && System.Math.Abs(w.cy) <= limit) return w;
            // An offset that is not a number, or one outside the range of the numbers: the window stays as it is.
            if (!(System.Math.Abs(w.cx) < ViewWindow.DeepRange) || !(System.Math.Abs(w.cy) < ViewWindow.DeepRange)) return w;
            return new ViewWindow(w.DeepCentreX, w.DeepCentreY, 0.0, 0.0, w.hx, w.hy);
        }

        // Zooms by factor (> 1 = in) keeping the complex point under the pivot (view coords u, v in [0,1]) fixed.
        public static ViewWindow ZoomAbout(ViewWindow w, double factor, double pivotU, double pivotV) {
            if (factor <= 0.0) return w;
            // Offsets from the origin of the window: the result has the same origin.
            double px = w.cx + w.hx * (2.0 * pivotU - 1.0), py = w.cy + w.hy * (2.0 * pivotV - 1.0);
            var r = w;
            r.hx = w.hx / factor;
            r.hy = w.hy / factor;
            r.cx = px + (w.cx - px) / factor;
            r.cy = py + (w.cy - py) / factor;
            return r;
        }

        // Moves the window so the content follows a drag of (du, dv) view fractions.
        public static ViewWindow PanBy(ViewWindow w, double du, double dv) {
            var r = w;
            r.cx = w.cx - 2.0 * w.hx * du;
            r.cy = w.cy - 2.0 * w.hy * dv;
            return r;
        }

        // Transform that shows an image rendered for window 'rendered' as if it were window 'target':
        // uniform scale and offset in view fractions (multiply the offset by the view size).
        public static void PreviewTransform(ViewWindow rendered, ViewWindow target, out float scale, out Vector2 offsetFraction) {
            double k = target.hx != 0.0 ? rendered.hx / target.hx : 1.0;
            scale = (float)k;
            double dx = rendered.cx - target.cx + OriginDifference(rendered.ox, target.ox);
            double dy = rendered.cy - target.cy + OriginDifference(rendered.oy, target.oy);
            double ox = target.hx != 0.0 ? dx / (2.0 * target.hx) : 0.0;
            double oy = target.hy != 0.0 ? dy / (2.0 * target.hy) : 0.0;
            offsetFraction = new Vector2((float)ox, (float)oy);
        }

        // Size on screen of one block of an image, measured in pixels of a full-resolution image of the window 'view'.
        // The image was drawn for 'imageWindow' in blocks of 'block' pixels (1 = full resolution; a coarse pass of a
        // progressive render has larger blocks). Not below 1: the screen shows no finer detail than its own pixels.
        public static double ScreenBlock(int block, ViewWindow imageWindow, ViewWindow view) {
            double b = block < 1 ? 1.0 : block;
            if (view.hx == 0.0) return b;
            double s = b * System.Math.Abs(imageWindow.hx / view.hx);
            return s < 1.0 ? 1.0 : s;
        }

        // True when image A shows at least the detail of image B on a view of the window 'view'. 'slack' lets A be that
        // many times coarser (1 = not coarser at all; 0 = never true).
        public static bool ShowsDetailOf(int blockA, ViewWindow windowA, int blockB, ViewWindow windowB, ViewWindow view, double slack) {
            return ScreenBlock(blockA, windowA, view) <= ScreenBlock(blockB, windowB, view) * slack;
        }

        // Draw order of two preview images, given their ScreenBlock values: true when the back image must go in front.
        // A newer image goes in front when it shows about the same detail or more. An older image goes in front only
        // when it shows clearly more detail. The two rules exclude each other, so the order does not flip back and forth.
        public static bool BackGoesInFront(double frontScreenBlock, double backScreenBlock, bool backIsNewer, double slack) {
            return backIsNewer ? backScreenBlock <= frontScreenBlock * slack : backScreenBlock * slack < frontScreenBlock;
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
            double dx = a.cx - b.cx + OriginDifference(a.ox, b.ox), dy = a.cy - b.cy + OriginDifference(a.oy, b.oy);
            return System.Math.Abs(a.hx - b.hx) > s * relEps || System.Math.Abs(a.hy - b.hy) > s * relEps
                || System.Math.Abs(dx) > s * relEps || System.Math.Abs(dy) > s * relEps;
        }

        // Keeps the half size in [minHalf, maxHalf] (both axes scaled together) and the centre in [-maxCentre, maxCentre].
        public static ViewWindow ClampWindow(ViewWindow w, double minHalf, double maxHalf, double maxCentre) {
            var r = w;
            double h = System.Math.Max(System.Math.Abs(w.hx), 1e-300);
            double clamped = System.Math.Min(maxHalf, System.Math.Max(minHalf, h));
            double f = clamped / h;
            r.hx = w.hx * f;
            r.hy = w.hy * f;
            r.cx = ClampOffset(w.cx, w.ox, maxCentre);
            r.cy = ClampOffset(w.cy, w.oy, maxCentre);
            return r;
        }

        // The offset c from an origin o, with o + c in [-max, max]. Without an origin c is the centre.
        static double ClampOffset(double c, DeepNumber o, double max) {
            if (ReferenceEquals(o, null)) return System.Math.Min(max, System.Math.Max(-max, c));
            double origin = o.ToDouble();
            // Inside the limits (every deep view is): the offset stays as it is, with all its digits.
            if (origin + c <= max && origin + c >= -max) return c;
            return System.Math.Min(max - origin, System.Math.Max(-max - origin, c));
        }

        // True when a touch starts a finger of this view this frame. Unity 6000.7 WebGL can report the second finger
        // of a two-finger touchstart as Moved in its first frame, without a Began (seen after a long frame). Such a
        // finger counts as new only as the companion of a finger this view already tracks; a lone finger that began
        // elsewhere (on another view or control) still needs a Began here.
        public static bool StartsThisFrame(TouchPhase phase, bool seenLastFrame, bool viewHasFinger) {
            if (phase == TouchPhase.Began) return true;
            return viewHasFinger && !seenLastFrame && (phase == TouchPhase.Moved || phase == TouchPhase.Stationary);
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
