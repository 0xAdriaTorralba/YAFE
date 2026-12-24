using UnityEngine;

namespace YAFE.UI.Toolkit {

    // Size classes of the shell (DIRECTION.md, "Layout per size class").
    //  Compact:       iPhone portrait, iPad Split View 1/2, windows under 600 pt. Nav bar, toolbar, bottom sheet.
    //  CompactHeight: iPhone landscape (height under 500 pt). Same bars; the sheet is a side panel.
    //  Regular:       iPad full screen, desktop and web. Floating islands, sidebar and inspector.
    public enum SizeClass { Compact, CompactHeight, Regular }

    // Which 2D views the stage shows. Compact classes show one view and the PiP of the other.
    public enum ViewMode { Both, Mandelbrot, Julia }

    // Height steps of the bottom sheet.
    public enum Detent { Closed, Medium, Large }

    // Which panel is open. Library is the Saved sheet of compact screens (regular screens show the library in the
    // sidebar); Palette is the palette editor (sheet or inspector); Help and Settings are
    // a sheet (compact) or a card (regular).
    public enum ShellPanel { None, Options, Export, Welcome, Library, Palette, Help, Settings }

    // Type scale and control sizes in points: touch 13 / 15 / 17 / 22, pointer 13 / 14 / 15 / 20.
    public struct TypeScale {
        public float small, medium, body, title, row, button, segment;
    }

    // Pure layout math of the shell, in points with the origin at the top left (the UI Toolkit space).
    public static class ShellLayout {

        public const float CompactMaxWidth = 600f;
        public const float CompactMaxHeight = 500f;
        public const float PushMinWidth = 1100f;
        public const float SidePanelWidth = 380f;
        public const float MinTouchTarget = 44f;
        public const float MinPointerTarget = 28f;
        public const float FadeMs = 160f;

        public static SizeClass Classify(float widthPt, float heightPt) {
            if (widthPt <= 0f || heightPt <= 0f) return SizeClass.Regular;
            if (widthPt > heightPt && heightPt < CompactMaxHeight) return SizeClass.CompactHeight;
            if (widthPt < CompactMaxWidth) return SizeClass.Compact;
            return SizeClass.Regular;
        }

        public static bool IsCompact(SizeClass c) { return c != SizeClass.Regular; }

        // Sidebar and inspector push the fractal at >= 1100 pt and lie over it below.
        public static bool Pushes(float widthPt) { return widthPt >= PushMinWidth; }

        public static float InspectorWidth(bool pointer) { return pointer ? 320f : 340f; }
        public static float SidebarWidth(bool pointer) { return pointer ? 280f : 300f; }

        public static TypeScale Type(bool touch) {
            return touch
                ? new TypeScale { small = 13f, medium = 15f, body = 17f, title = 22f, row = 48f, button = 44f, segment = 44f }
                : new TypeScale { small = 13f, medium = 14f, body = 15f, title = 20f, row = 36f, button = 36f, segment = 32f };
        }

        public static float MinTarget(bool touch) { return touch ? MinTouchTarget : MinPointerTarget; }

        // ---- bottom sheet ----

        // Medium detent: 52 % of the screen (45 % on tall screens such as Split View on iPad 13").
        public static float MediumHeight(float screenH) {
            return Mathf.Round(screenH * (screenH > 1000f ? 0.45f : 0.52f));
        }

        // Large detent: up to 10 pt under the top inset.
        public static float LargeHeight(float screenH, float safeTop) {
            return Mathf.Max(MediumHeight(screenH), screenH - safeTop - 10f);
        }

        public static float DetentHeight(Detent d, float screenH, float safeTop) {
            switch (d) {
                case Detent.Medium: return MediumHeight(screenH);
                case Detent.Large: return LargeHeight(screenH, safeTop);
                default: return 0f;
            }
        }

        // The detent a released drag settles on. The drag keeps its speed for 0.15 s (velocity in pt/s, positive
        // = the sheet grows), then the nearest detent wins. A fast flick down from medium closes the sheet.
        public static Detent Snap(float height, float velocity, float screenH, float safeTop) {
            float projected = height + velocity * 0.15f;
            float m = MediumHeight(screenH), l = LargeHeight(screenH, safeTop);
            if (projected < m * 0.5f) return Detent.Closed;
            return Mathf.Abs(projected - m) <= Mathf.Abs(projected - l) ? Detent.Medium : Detent.Large;
        }

        // ---- views ----

        // Cells of the 2D views inside the stage. One view: the whole stage. Both: side by side in landscape, stacked in
        // portrait, with a 1 pt gap. 'second' is empty when only one view shows.
        public static void ViewCells(Rect stage, bool both, out Rect first, out Rect second) {
            second = Rect.zero;
            if (!both) { first = stage; return; }
            const float gap = 1f;
            if (stage.width >= stage.height) {
                float w = (stage.width - gap) * 0.5f;
                first = new Rect(stage.xMin, stage.yMin, w, stage.height);
                second = new Rect(stage.xMin + w + gap, stage.yMin, stage.width - w - gap, stage.height);
            } else {
                float h = (stage.height - gap) * 0.5f;
                first = new Rect(stage.xMin, stage.yMin, stage.width, h);
                second = new Rect(stage.xMin, stage.yMin + h + gap, stage.width, stage.height - h - gap);
            }
        }

        // The square that covers a cell (the fractal views are square): it fills the cell and is cut at the edges.
        public static Rect CoverSquare(Rect cell) {
            float s = Mathf.Max(cell.width, cell.height);
            return new Rect(cell.center.x - s * 0.5f, cell.center.y - s * 0.5f, s, s);
        }

        // A square view that fills a cell edge to edge: the covering square and the crop of it the cell shows
        // (normalized; any origin, the same for both rects).
        public static Rect CoverCrop(Rect cell, out Rect square) {
            square = CoverSquare(cell);
            if (square.width <= 0f) return new Rect(0f, 0f, 1f, 1f);
            return new Rect((cell.xMin - square.xMin) / square.width, (cell.yMin - square.yMin) / square.height,
                cell.width / square.width, cell.height / square.height);
        }

        // 0..1 of the visible part of a cropped view -> 0..1 of the whole square (crop: normalized, origin bottom-left).
        public static Vector2 CropToFull(Rect crop, Vector2 visible01) {
            return new Vector2(crop.xMin + visible01.x * crop.width, crop.yMin + visible01.y * crop.height);
        }

        // The whole square of a cropped view in the local space of its visible rect. An empty crop gives the visible rect.
        public static Rect CropFullRect(Rect visible, Rect crop) {
            if (!(crop.width > 1e-5f) || !(crop.height > 1e-5f)) return visible;
            float w = visible.width / crop.width, h = visible.height / crop.height;
            return new Rect(visible.xMin - crop.xMin * w, visible.yMin - crop.yMin * h, w, h);
        }

        // True when the view of 'cell' must be drawn in front of the view of 'other': the two cells overlap and
        // 'cell' is the smaller one (the view under the PiP frame, over the view that covers the stage). False for
        // cells side by side and for an empty cell.
        public static bool InFront(Rect cell, Rect other) {
            if (cell.width < 1f || cell.height < 1f || other.width < 1f || other.height < 1f) return false;
            return cell.Overlaps(other) && cell.width * cell.height < other.width * other.height;
        }

        // The largest square inside a cell, centred.
        public static Rect ContainSquare(Rect cell) {
            float s = Mathf.Min(cell.width, cell.height);
            return new Rect(cell.center.x - s * 0.5f, cell.center.y - s * 0.5f, s, s);
        }

        // Converts a rect from the top-left origin (points) to the bottom-left origin of a uGUI canvas (units).
        public static Rect ToCanvas(Rect topLeftPt, Vector2 screenPt, Vector2 canvasUnits) {
            float kx = screenPt.x > 0f ? canvasUnits.x / screenPt.x : 1f;
            float ky = screenPt.y > 0f ? canvasUnits.y / screenPt.y : 1f;
            return new Rect(topLeftPt.xMin * kx, (screenPt.y - topLeftPt.yMax) * ky, topLeftPt.width * kx, topLeftPt.height * ky);
        }

        // Default view mode: regular screens show both views; compact screens one (the PiP shows the other).
        public static ViewMode DefaultMode(SizeClass c) {
            return c == SizeClass.Regular ? ViewMode.Both : ViewMode.Mandelbrot;
        }

        // A compact class cannot show both views: the main view is the one shown last.
        public static ViewMode ForClass(ViewMode mode, SizeClass c) {
            return c != SizeClass.Regular && mode == ViewMode.Both ? ViewMode.Mandelbrot : mode;
        }

        public static ViewMode Swap(ViewMode mode) {
            return mode == ViewMode.Julia ? ViewMode.Mandelbrot : ViewMode.Julia;
        }

        // Rect r lies inside the safe rect (both top-left origin, points), with a tolerance of 0.5 pt.
        public static bool InsideSafe(Rect r, Rect safe) {
            const float e = 0.5f;
            return r.xMin >= safe.xMin - e && r.yMin >= safe.yMin - e && r.xMax <= safe.xMax + e && r.yMax <= safe.yMax + e;
        }
    }

    // Pan inertia: the speed of the last moves of a drag, then an exponential slowdown after the release.
    public struct Inertia {
        public Vector2 velocity;     // units per second
        float lastTime;
        bool tracking;

        // Time constant of the slowdown (s) and the speed under which the motion stops (units/s).
        public const float Tau = 0.325f;
        public const float StopSpeed = 0.02f;
        // Moves older than this (s) before the release give no speed (the finger rested).
        public const float RestTime = 0.08f;

        public void Reset() { velocity = Vector2.zero; tracking = false; lastTime = 0f; }

        // One move of the drag: delta units at time 'time' (s).
        public void Track(Vector2 delta, float time) {
            if (!tracking) { tracking = true; lastTime = time; velocity = Vector2.zero; return; }
            float dt = time - lastTime;
            lastTime = time;
            if (dt <= 1e-4f) { velocity += delta / 0.016f * 0.5f; return; }
            Vector2 v = delta / dt;
            // Recent moves count more: exponential smoothing with a 50 ms window.
            float a = Mathf.Clamp01(dt / 0.05f);
            velocity = Vector2.Lerp(velocity, v, a);
        }

        // The speed at the release (zero when the finger rested before it).
        public Vector2 Release(float time, float maxSpeed) {
            tracking = false;
            if (time - lastTime > RestTime) velocity = Vector2.zero;
            if (velocity.magnitude > maxSpeed) velocity = velocity.normalized * maxSpeed;
            return velocity;
        }

        // Advances the glide by dt; returns the move and false once the glide has stopped.
        public bool Step(float dt, out Vector2 delta) {
            delta = Vector2.zero;
            if (velocity.magnitude < StopSpeed || dt <= 0f) { velocity = Vector2.zero; return false; }
            float k = Mathf.Exp(-dt / Tau);
            // Exact integral of v * exp(-t / tau) over dt.
            delta = velocity * Tau * (1f - k);
            velocity *= k;
            return true;
        }
    }

    // Press and hold: a touch that stays still for HoldSeconds picks the Julia seed (decision 1 of G1).
    public static class Hold {
        public const float HoldSeconds = 0.35f;

        public static bool IsHold(float duration, float travelPx, float slopPx) {
            return duration >= HoldSeconds && travelPx <= slopPx;
        }
    }
}
