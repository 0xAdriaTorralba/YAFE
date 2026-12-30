using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.Input {

    // What a 2D fractal view exposes to the input layer.
    public interface IFractalViewTarget {
        ViewWindow GetWindow();
        // final = false while a gesture runs (only called when LiveUpdates is true), true when it ends.
        void SetWindow(ViewWindow w, bool final);
        // GPU views redraw every frame; CPU views redraw once per change, so they show a preview while a gesture runs.
        bool LiveUpdates { get; }
        bool IsMandelbrot { get; }
        void PickJuliaSeed(double re, double im);
        // The start view of this fractal (the R key over the view).
        void Reset();
        // Window drawn on screen now (GPU views trail the target window while smooth movement runs).
        ViewWindow GetDisplayedWindow();
        // Keeps a window inside the zoom and pan limits of the view.
        ViewWindow ClampWindow(ViewWindow w);
        // False while a CPU render runs.
        bool RenderFinished { get; }
        // Texture shown by the view (CPU views; null for GPU views).
        Texture CurrentTexture { get; }
        // CPU views, 0 for GPU views. Number of the render started last, and of the render whose image the texture
        // shows now (a progressive render shows coarse images before its final image).
        int RenderSerial { get; }
        int ImageSerial { get; }
        // Block size of the image in the texture: 1 = full resolution, more = a coarse pass.
        int ImageBlock { get; }
        // Changes when the image in the texture is of another fractal (a parameter other than the window changed).
        int ImageContent { get; }
        // Window of the image in the texture. False when the texture has no image.
        bool TryGetImageWindow(out ViewWindow w);
    }

    // CPU views: InterfaceController owns the render parameters and the text fields.
    public class CpuViewTarget : IFractalViewTarget {
        readonly InterfaceController controller;
        readonly FractalCPU fractal;
        public CpuViewTarget(InterfaceController controller, FractalCPU fractal) { this.controller = controller; this.fractal = fractal; }
        public ViewWindow GetWindow() { return new ViewWindow(fractal.rp.panX, fractal.rp.panY, fractal.rp.xmax, fractal.rp.ymax); }
        public void SetWindow(ViewWindow w, bool final) { if (final) controller.SetViewWindow(fractal, w.cx, w.cy, w.hx, w.hy); }
        public bool LiveUpdates { get { return false; } }
        public bool IsMandelbrot { get { return fractal is MandelbrotCPU; } }
        public void PickJuliaSeed(double re, double im) { controller.SelectJuliaSeed(re, im); }
        public void Reset() { if (IsMandelbrot) controller.ResetMandelbrot(); else controller.ResetJulia(); }
        public ViewWindow GetDisplayedWindow() { return GetWindow(); }
        // Same limits as InterfaceController.SetViewWindow.
        public ViewWindow ClampWindow(ViewWindow w) { return GestureMath.ClampWindow(w, 4e-13, 2.0, 2.0); }
        public bool RenderFinished { get { return fractal.GetFinished(); } }
        public Texture CurrentTexture {
            get {
                var img = fractal.rp.fractalImage;
                return img != null && img.sprite != null ? img.sprite.texture : null;
            }
        }
        public int RenderSerial { get { return fractal.RenderSerial; } }
        public int ImageSerial { get { return fractal.ImageSerial; } }
        public int ImageBlock { get { return fractal.ImageBlock; } }
        public int ImageContent { get { return fractal.ImageContent; } }
        public bool TryGetImageWindow(out ViewWindow w) {
            bool has = fractal.TryGetImageWindow(out double cx, out double cy, out double hx, out double hy);
            w = new ViewWindow(cx, cy, hx, hy);
            return has;
        }
    }

    // GPU views: CameraMovementController holds zoom and position; the shader subtracts the pan (centre = -position).
    // The shader draws c = (uv - 0.5) * zoom - pan, so the camera zoom is the view WIDTH: half size = zoom / 2.
    // A deep view has an origin with many digits (centre = origin - position): the window takes it from the camera
    // and gives it back, so a gesture is exact at any depth.
    public class GpuViewTarget : IFractalViewTarget {
        readonly CameraMovementController camera;
        readonly InterfaceControllerGPU controller;
        readonly FractalGPU fractal;
        public GpuViewTarget(CameraMovementController camera, InterfaceControllerGPU controller, FractalGPU fractal) {
            this.camera = camera; this.controller = controller; this.fractal = fractal;
        }
        public ViewWindow GetWindow() {
            double h = 0.5 * camera.GetZoom();
            return new ViewWindow(camera.OriginX, camera.OriginY, -camera.GetOffsetX(), -camera.GetOffsetY(), h, h);
        }
        public void SetWindow(ViewWindow w, bool final) {
            camera.SetZoom(2.0 * w.hx);
            camera.SetView(w.ox, w.oy, -w.cx, -w.cy);
            if (!final) camera.SnapToTarget();
        }
        public bool LiveUpdates { get { return true; } }
        public bool IsMandelbrot { get { return fractal is MandelbrotGPU; } }
        // im is the view-space y; Burning Ship is drawn with the imaginary axis flipped, so this reports the c
        // that is drawn under the finger (same read-out as FractalGPU.GetViewPortY).
        public void PickJuliaSeed(double re, double im) {
            if (controller != null) controller.SelectJuliaSeed(re, YAFE.GPU.FractalShaderSetup.ImaginaryFromView(fractal.Settings, im));
        }
        public void Reset() {
            if (controller == null) return;
            if (IsMandelbrot) controller.RestartFractalMandelbrot(); else controller.RestartFractalJulia();
        }
        public ViewWindow GetDisplayedWindow() {
            double h = 0.5 * camera.GetDisplayedZoom();
            return new ViewWindow(camera.OriginX, camera.OriginY, -camera.GetDisplayedOffsetX(), -camera.GetDisplayedOffsetY(), h, h);
        }
        // Same limits as CameraMovementController.Clamp (zoom MinZoomNow..MaxZoomNow = half size MinZoomNow/2..
        // MaxZoomNow/2; centre +-2). Without a crop MaxZoomNow is 4.5, so the half size goes up to 2.25.
        // The window also gets the origin that its size needs, as the camera does: a gesture keeps its window for
        // many frames, and a long zoom goes from a view that a double holds to a deep one.
        public ViewWindow ClampWindow(ViewWindow w) {
            return GestureMath.Anchor(GestureMath.ClampWindow(w, 0.5 * camera.MinZoomNow, 0.5 * camera.MaxZoomNow, 2.0));
        }
        public bool RenderFinished { get { return true; } }
        public Texture CurrentTexture { get { return null; } }
        public int RenderSerial { get { return 0; } }
        public int ImageSerial { get { return 0; } }
        public int ImageBlock { get { return 1; } }
        public int ImageContent { get { return 0; } }
        public bool TryGetImageWindow(out ViewWindow w) { w = GetDisplayedWindow(); return false; }
    }

    // Touch, mouse and trackpad input for one 2D fractal view of the UI Toolkit shell ([43]).
    // Touch:
    //  - one finger drag: pan (it glides on after the release)   - pinch: zoom around the pinch centre (with pan)
    //  - double tap: zoom in x2   - a single tap shows or hides the controls of the shell (Tapped)
    //  - press and hold on the Mandelbrot set, then drag: pick the Julia constant
    // Mouse and trackpad ([43] task D), on the Mandelbrot and the Julia view:
    //  - left drag: pan (the image follows the pointer; it glides on after a quick release, like touch)
    //  - click on the Mandelbrot view: pick the Julia constant there; press and hold, then drag: move it
    //  - wheel: zoom around the pointer, x1.2 per notch; trackpad scroll in proportion; trackpad pinch (ctrl+wheel)
    //    zooms smoothly (YAFE.UI.Toolkit.BrowserWheel, the same on the CPU and GPU pages)
    //  - middle drag: pan; the right button keeps its old meaning. Nothing starts on a shell control (ShellPointer).
    //
    // CPU views redraw once per change. While a gesture runs they show a preview: copies of earlier images ("layers"),
    // moved and scaled inside a clipped child of the view. The view RectTransform itself never moves, so pointer
    // coordinates always use the fixed view geometry.
    //
    // After the gesture the render of the new window starts. It is progressive: its texture shows a coarse image first
    // and then finer ones. As soon as the texture shows the new window, it is drawn under the layers, so the parts of
    // the view that no layer covers fill at once. A layer is removed when the render shows at least its detail, and
    // all layers are removed when the render has finished. So the view never shows less detail than it has.
    // There are two layers at most. The front layer is the image that shows more detail on the window on screen; the
    // back layer is a coarser image that covers more of it (for example a coarse pass of a render that the next
    // gesture cut off).
    [RequireComponent(typeof(RectTransform))]
    public class FractalGestureInput : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {

        public float doubleTapZoom = 2f;
        public float wheelCommitDelay = 0.25f;
        // Thresholds in pixels on a 160 dpi screen (scaled by GestureMath.DpiScale).
        public float tapSlop = 20f;
        public float doubleTapDistance = 50f;
        public float minPinchDistance = GestureMath.MinPinchDistance;
        // Preview hold after a commit: released by the image of the render that started, or after this time
        // when no render starts.
        public float renderStartTimeout = 1f;
        // A layer is removed when the render under it shows at least the detail of the layer. The render may be this
        // many times coarser. 0 keeps the layers until the render has finished.
        public float previewDetailSlack = 1.4f;

        public bool IsPreviewing { get { return previewRoot != null && previewRoot.gameObject.activeSelf; } }

        private RectTransform rt;
        private IFractalViewTarget target;
        private Camera uiCamera;
        private bool pointerInside;
        private float dpiScale = 1f;

        private readonly List<int> fingers = new List<int>();
        private readonly Dictionary<int, Vector2> lastPos = new Dictionary<int, Vector2>();
        private ViewWindow startWindow, currentWindow;
        private bool gestureActive;
        private float touchStartTime;
        private Vector2 touchStartPos;
        private float travel;
        private int maxFingers;
        private float lastTapTime = -1f;
        private Vector2 lastTapPos;

        // Single tap waiting for the double-tap interval (a second tap cancels it).
        private bool tapPending;
        private float pendingTapTime;

        private float wheelIdleTime;
        private bool middleDragging;
        private Vector2 lastMouse;

        // CPU preview.
        private RectTransform previewRoot;
        private Graphic viewGraphic;
        private bool viewHidden;              // the view graphic is hidden (alpha 0) while the layers replace it
        private RawImage previewImage;        // front layer
        private Texture2D previewTexture;
        private ViewWindow previewWindow;     // window the front image was rendered for
        private int previewBlock = 1;         // block size of the front image (1 = full resolution)
        private int previewSerial;            // render the front image came from
        private int previewContent;           // fractal of the layers (IFractalViewTarget.ImageContent)
        private RawImage underlayImage;       // back layer (optional)
        private Texture2D underlayTexture;
        private ViewWindow underlayWindow;
        private int underlayBlock = 1;
        private int underlaySerial;
        private bool underlayActive;
        private ViewWindow shownWindow;       // window the layers are placed for now
        private bool holdingPreview;          // the gesture has ended; the layers wait for the render
        private bool sawRenderBusy;           // a render started after the commit
        private int holdSerial;               // number of the last render before the commit
        private float holdStart;

        // Raised after a tap on a Mandelbrot view picked a new Julia constant.
        public static event Action<FractalGestureInput> SeedPicked;

        // UI Toolkit shell: a single tap on a view (touch). The shell shows or hides its controls.
        public static event Action Tapped;

        // UI Toolkit shell ([43] M4 haptics): a press and hold starts to pick the Julia constant.
        public static event Action SeedHoldStarted;

        // A pinch, a double tap or the wheel tried to zoom past the zoom limit of the view (once per reach: the event
        // comes again only after a zoom inside the limits).
        public static event Action ZoomLimitReached;
        private YAFE.UI.Toolkit.LimitEdge zoomLimit;

        // The window after the zoom limits; tells ZoomLimitReached when the limit stopped the zoom. from: the window
        // before the zoom step. A step that does not zoom (the fingers did not move this frame) leaves the edge as it
        // is, so a pinch that stays at the limit tells it once.
        ViewWindow ClampZoom(ViewWindow from, ViewWindow w) {
            var c = target.ClampWindow(w);
            bool limited = c.hx != w.hx;
            if ((limited || w.hx != from.hx) && zoomLimit.Rises(limited)) ZoomLimitReached?.Invoke();
            return c;
        }

        // Shell: press and hold picks the seed, then the finger drags it.
        private bool seedHold;
        private float lastPickTime;
        private Vector2 lastPickPos, holdFingerPos;
        // Shell: pan inertia after a one-finger drag.
        private YAFE.UI.Toolkit.Inertia inertia;
        private bool gliding;
        public bool IsGliding { get { return gliding; } }
        public bool IsSeedHold { get { return seedHold; } }

        void Awake() {
            rt = (RectTransform)transform;
            // Touches are handled here; stop Unity from also turning them into mouse clicks
            // (InterfaceController would otherwise treat every pan as a click).
            if (UnityEngine.Input.touchSupported) UnityEngine.Input.simulateMouseWithTouches = false;
        }

        void Start() {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas != null) canvas = canvas.rootCanvas;
            uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            dpiScale = GestureMath.DpiScale(Screen.dpi);
            viewGraphic = GetComponent<Graphic>();
            ResolveTarget();
            // Julia views draw the orbit of a point when the switch is on (YAFE.UI.OrbitOverlay).
            if (target != null && !target.IsMandelbrot) orbit = YAFE.UI.OrbitOverlay.For(this);
        }

        void ResolveTarget() {
            var cpu = GetComponent<FractalCPU>();
            if (cpu != null) {
                var page = transform.parent;
                var ic = page != null ? page.GetComponentInChildren<InterfaceController>(true) : null;
                if (ic != null) target = new CpuViewTarget(ic, cpu);
                return;
            }
            var gpu = GetComponent<FractalGPU>();
            var cam = GetComponent<CameraMovementController>();
            if (gpu != null && cam != null) {
                var page = transform.parent;
                var ic = page != null ? page.GetComponentInChildren<InterfaceControllerGPU>(true) : null;
                target = new GpuViewTarget(cam, ic, gpu);
            }
        }

        public void OnPointerEnter(PointerEventData e) { pointerInside = true; }
        public void OnPointerExit(PointerEventData e) { pointerInside = false; }

        void OnDisable() {
            gliding = false;
            seedHold = false;
            if (gestureActive) EndGesture(false);
            ReleasePreview();
            tapPending = false;
            seenLastFrame.Clear();
            fingers.Clear();
            lastPos.Clear();
            pointerInside = false;
            middleDragging = false;
            leftDown = leftPanning = false;
        }

        void OnDestroy() {
            if (previewTexture != null) Destroy(previewTexture);
            if (underlayTexture != null) Destroy(underlayTexture);
        }

        // View coordinates (0..1, origin bottom-left) of a screen point, from the fixed view geometry.
        public Vector2 ToUV(Vector2 screen) {
            // The view can show a crop of its square (UI Toolkit shell, YAFE.UI.ViewCrop): map through it.
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screen, uiCamera, out Vector2 local);
            Rect r = FullRect();
            return new Vector2((local.x - r.xMin) / r.width, (local.y - r.yMin) / r.height);
        }

        // The whole square view in the local space of the view rect (the rect itself without a crop).
        Rect FullRect() { return YAFE.UI.ViewCrop.FullRect(rt.rect, YAFE.UI.ViewCrop.Get(this)); }

        bool Contains(Vector2 screen) {
            return RectTransformUtility.RectangleContainsScreenPoint(rt, screen, uiCamera);
        }

        // True when the top UI element under the point is this view (not a dropdown list, the dock, a dialog...).
        bool IsTopmostAt(Vector2 screen) {
            var es = EventSystem.current;
            if (es == null) return true;
            var data = new PointerEventData(es) { position = screen };
            var hits = new List<RaycastResult>();
            es.RaycastAll(data, hits);
            if (hits.Count == 0) return false;
            var top = hits[0].gameObject.transform;
            return top == transform || top.IsChildOf(transform);
        }

        // True while the layout has collapsed this view (portrait shows one view; the other has zero scale).
        public bool IsCollapsed {
            get {
                Vector3 s = transform.lossyScale;
                return Mathf.Abs(s.x) < 1e-6f || Mathf.Abs(s.y) < 1e-6f;
            }
        }

        void Update() {
            if (target == null) return;
            TrackRender();
            if (IsCollapsed) {
                // A collapsed view takes no input: a zero-scale rect has no valid view coordinates.
                CancelInput();
                return;
            }
            UpdatePendingTap();
            if (gliding) StepGlide();
            if (Src.TouchCount > 0 || fingers.Count > 0) {
                HandleTouches();
                return;
            }
            seenLastFrame.Clear();
            HandleMouse();
        }

        // ---- touch ----

        // Touch ids reported in the previous frame (any phase, inside or outside this view).
        private HashSet<int> seenLastFrame = new HashSet<int>();
        private HashSet<int> seenThisFrame = new HashSet<int>();

        static GestureInputSource Src { get { return GestureInputSource.Current; } }

        // Drops every gesture in progress without a commit (the pending single tap is cancelled too).
        void CancelInput() {
            gliding = false;
            seedHold = false;
            if (gestureActive) EndGesture(false);
            tapPending = false;
            lastTapTime = -1f;
            fingers.Clear();
            lastPos.Clear();
            seenLastFrame.Clear();
            pointerInside = false;
            middleDragging = false;
            leftDown = leftPanning = false;
            wheelIdleTime = 0f;
        }

        void HandleTouches() {
            int count = Src.TouchCount;
            var current = new Dictionary<int, Vector2>();
            seenThisFrame.Clear();
            Vector2? quickTap = null;
            for (int i = 0; i < count; i++) {
                var t = Src.GetTouch(i);
                seenThisFrame.Add(t.fingerId);
                // A touch that began and ended between two frames can arrive as Ended only.
                if (t.phase == TouchPhase.Ended && !fingers.Contains(t.fingerId) && !seenLastFrame.Contains(t.fingerId)
                    && fingers.Count == 0 && !gestureActive && Contains(t.position) && IsTopmostAt(t.position)) {
                    quickTap = t.position;
                }
                if (GestureMath.StartsThisFrame(t.phase, seenLastFrame.Contains(t.fingerId), fingers.Count > 0)) {
                    if (Contains(t.position) && IsTopmostAt(t.position) && !fingers.Contains(t.fingerId)) {
                        // A new finger stops the glide of the last pan where it is.
                        if (gliding) StopGlide();
                        fingers.Add(t.fingerId);
                        lastPos[t.fingerId] = t.position;
                        if (fingers.Count == 1) {
                            touchStartTime = Time.unscaledTime;
                            touchStartPos = t.position;
                            travel = 0f;
                            maxFingers = 1;
                            OrbitPressAt(t.position);
                        }
                    }
                }
                if (fingers.Contains(t.fingerId)) {
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) continue;
                    current[t.fingerId] = t.position;
                }
            }

            var swap = seenLastFrame; seenLastFrame = seenThisFrame; seenThisFrame = swap;
            if (quickTap.HasValue) {
                OnTap(quickTap.Value);
                return;
            }

            // Fingers that ended this frame.
            var ended = new List<int>();
            foreach (var id in fingers) if (!current.ContainsKey(id)) ended.Add(id);

            if (fingers.Count > 0 && !gestureActive) BeginGesture();

            if (gestureActive && current.Count > 0) {
                maxFingers = Mathf.Max(maxFingers, current.Count);
                if (!seedHold && maxFingers == 1 && current.Count == 1 && CanHold
                    && YAFE.UI.Toolkit.Hold.IsHold(Time.unscaledTime - touchStartTime, travel, tapSlop * dpiScale)) {
                    // Press and hold: the seed follows the finger from now on (decision 1 of G1).
                    seedHold = true;
                    foreach (var kv in current) { holdFingerPos = kv.Value; PickSeedAt(kv.Value, true); }
                    SeedHoldStarted?.Invoke();
                }
                if (seedHold && current.Count > 1) seedHold = false;
                ApplyTouchDelta(current);
            }

            foreach (var id in ended) {
                fingers.Remove(id);
                lastPos.Remove(id);
            }
            foreach (var kv in current) lastPos[kv.Key] = kv.Value;

            if (fingers.Count == 0 && gestureActive) {
                float duration = Time.unscaledTime - touchStartTime;
                bool still = travel <= tapSlop * dpiScale;
                bool tap = maxFingers == 1 && GestureMath.IsTap(duration, travel, 0.3f, tapSlop * dpiScale);
                if (seedHold) {
                    seedHold = false;
                    PickSeedAt(holdFingerPos, true);
                    EndGesture(false);
                    if (target.IsMandelbrot) SeedPicked?.Invoke(this);
                    return;
                }
                if (!tap && !still && maxFingers == 1) {
                    Vector2 v = inertia.Release(Time.unscaledTime, 4f);
                    if (v.magnitude > 0.15f) { gliding = true; return; }
                }
                // A long press without movement neither taps nor redraws.
                EndGesture(!tap && !(maxFingers == 1 && still));
                if (tap) OnTap(touchStartPos);
            }
        }

        void ApplyTouchDelta(Dictionary<int, Vector2> current) {
            // Use up to two fingers that exist in both frames.
            var ids = new List<int>();
            foreach (var id in fingers) if (current.ContainsKey(id) && lastPos.ContainsKey(id)) ids.Add(id);
            if (ids.Count == 0) return;
            if (ids.Count == 1) {
                Vector2 a0 = lastPos[ids[0]], a1 = current[ids[0]];
                travel += (a1 - a0).magnitude;
                if (seedHold) {
                    holdFingerPos = a1;
                    PickSeedAt(a1, false);
                    return;
                }
                // A finger still inside the tap slop does not move the view (a tap stays a tap).
                if (maxFingers == 1 && travel <= tapSlop * dpiScale) return;
                Vector2 d = ToUV(a1) - ToUV(a0);
                inertia.Track(d, Time.unscaledTime);
                currentWindow = GestureMath.PanBy(currentWindow, d.x, d.y);
            } else {
                Vector2 a0 = lastPos[ids[0]], b0 = lastPos[ids[1]];
                Vector2 a1 = current[ids[0]], b1 = current[ids[1]];
                travel += 100f;
                Vector2 m0 = ToUV(GestureMath.Midpoint(a0, b0));
                Vector2 m1 = ToUV(GestureMath.Midpoint(a1, b1));
                currentWindow = GestureMath.PanBy(currentWindow, m1.x - m0.x, m1.y - m0.y);
                float f = GestureMath.PinchFactor(a0, b0, a1, b1, minPinchDistance * dpiScale);
                currentWindow = ClampZoom(currentWindow, GestureMath.ZoomAbout(currentWindow, f, m1.x, m1.y));
            }
            currentWindow = target.ClampWindow(currentWindow);
            Show(currentWindow);
        }

        void OnTap(Vector2 screen) {
            Vector2 uv = ToUV(screen);
            float now = Time.unscaledTime;
            if (GestureMath.IsDoubleTap(lastTapTime, lastTapPos, now, screen, GestureMath.DoubleTapInterval, doubleTapDistance * dpiScale)) {
                // Second tap: zoom about the point the user sees; the first tap's seed pick is cancelled.
                lastTapTime = -1f;
                tapPending = false;
                zoomLimit = default(YAFE.UI.Toolkit.LimitEdge);   // every double tap at the limit tells it
                var shown = target.GetDisplayedWindow();
                var w = ClampZoom(shown, GestureMath.ZoomAbout(shown, doubleTapZoom, uv.x, uv.y));
                if (!target.LiveUpdates) BeginGesture();
                currentWindow = w;
                if (!target.LiveUpdates) Show(w);
                gestureActive = false;
                Commit(w);
                return;
            }
            lastTapTime = now;
            lastTapPos = screen;
            // A single tap shows or hides the controls of the shell, once no second tap can follow.
            tapPending = true;
            pendingTapTime = now;
        }

        // Runs the single-tap action once no second tap can follow.
        void UpdatePendingTap() {
            if (!tapPending || Time.unscaledTime - pendingTapTime <= GestureMath.DoubleTapInterval) return;
            tapPending = false;
            Tapped?.Invoke();
        }

        // ---- mouse / trackpad ----

        void HandleMouse() {
            var src = Src;
            if (!src.MousePresent) return;
            Vector2 mouse = src.MousePosition;

            // Middle button drag pans (without the shell, left and right buttons keep their original meaning).
            if (src.GetMouseButtonDown(2) && pointerInside && !leftDown && !YAFE.UI.Toolkit.ShellPointer.IsOver(mouse)) {
                // Commit a pending wheel zoom first, so it is not lost.
                if (gestureActive) EndGesture(true);
                middleDragging = true;
                lastMouse = mouse;
                BeginGesture();
            }
            if (middleDragging) {
                if (src.GetMouseButton(2)) {
                    Vector2 d = ToUV(mouse) - ToUV(lastMouse);
                    lastMouse = mouse;
                    currentWindow = target.ClampWindow(GestureMath.PanBy(currentWindow, d.x, d.y));
                    Show(currentWindow);
                } else {
                    middleDragging = false;
                    EndGesture(true);
                }
                return;
            }

            HandleShellPointer(src, mouse);
        }

        // ---- shell: mouse and trackpad ([43] task D) ----

        private bool leftDown, leftPanning;
        private float leftDownTime, leftTravel;
        private Vector2 leftDownPos, leftLastPos, leftPanFrom;

        // A click moves at most this many pixels (6 at 96 dpi).
        static float MouseSlop { get { return 6f * Mathf.Max(1f, Screen.dpi / 96f); } }

        // The pointer is over this view and not over a control of the shell or another uGUI element.
        bool PointerOnView(Vector2 screen) {
            return Contains(screen) && !YAFE.UI.Toolkit.ShellPointer.IsOver(screen) && IsTopmostAt(screen);
        }

        void HandleShellPointer(GestureInputSource src, Vector2 mouse) {
            float now = Time.unscaledTime;
            // Julia view: the orbit starts at the point under the pointer (switch "Show orbit", or the P key held).
            if (!leftDown && !target.IsMandelbrot && Orbit.FollowsPointer && PointerOnView(mouse)) {
                Orbit.SetStartAtScreen(mouse);
            }
            if (!leftDown && src.GetMouseButtonDown(0) && PointerOnView(mouse)) {
                if (gliding) StopGlide();
                if (gestureActive) EndGesture(true);   // a wheel zoom that waits for its commit
                leftDown = true;
                leftPanning = false;
                seedHold = false;
                leftDownTime = now;
                leftTravel = 0f;
                leftDownPos = leftLastPos = leftPanFrom = mouse;
                BeginGesture();
                OrbitPressAt(mouse);
            }
            if (leftDown) {
                if (src.GetMouseButton(0)) {
                    leftTravel += (mouse - leftLastPos).magnitude;
                    leftLastPos = mouse;
                    if (!seedHold && !leftPanning && CanHold
                        && YAFE.UI.Toolkit.Hold.IsHold(now - leftDownTime, leftTravel, MouseSlop)) {
                        // Press and hold: the seed follows the pointer from now on (as the touch hold).
                        seedHold = true;
                        holdFingerPos = mouse;
                        PickSeedAt(mouse, true);
                        SeedHoldStarted?.Invoke();
                    }
                    if (seedHold) {
                        holdFingerPos = mouse;
                        PickSeedAt(mouse, false);
                    } else if (leftPanning || leftTravel > MouseSlop) {
                        // The image follows the pointer from the press point (1:1).
                        leftPanning = true;
                        Vector2 d = ToUV(mouse) - ToUV(leftPanFrom);
                        leftPanFrom = mouse;
                        inertia.Track(d, now);
                        currentWindow = target.ClampWindow(GestureMath.PanBy(currentWindow, d.x, d.y));
                        Show(currentWindow);
                    }
                } else {
                    leftDown = false;
                    if (seedHold) {
                        seedHold = false;
                        PickSeedAt(holdFingerPos, true);
                        EndGesture(false);
                        if (target.IsMandelbrot) SeedPicked?.Invoke(this);
                    } else if (leftPanning) {
                        leftPanning = false;
                        Vector2 v = inertia.Release(now, 4f);
                        if (v.magnitude > 0.15f) gliding = true;
                        else EndGesture(true);
                    } else {
                        // A click: on the Mandelbrot view it picks the Julia constant at the press point.
                        EndGesture(false);
                        if (target.IsMandelbrot) {
                            PickSeedAt(leftDownPos, true);
                            SeedPicked?.Invoke(this);
                        }
                    }
                }
                return;
            }

            // Wheel, trackpad scroll and pinch: zoom around the pointer.
            double log = YAFE.UI.Toolkit.BrowserWheel.LogFactorThisFrame;
            if (Math.Abs(log) > 1e-6 && PointerOnView(mouse)) {
                if (gliding) StopGlide();
                if (!gestureActive) BeginGesture();
                Vector2 uv = ToUV(mouse);
                currentWindow = ClampZoom(currentWindow, GestureMath.ZoomAbout(currentWindow, YAFE.UI.Toolkit.PointerWheel.Factor(log), uv.x, uv.y));
                Show(currentWindow);
                wheelIdleTime = 0f;
            } else if (gestureActive && !gliding) {
                wheelIdleTime += Time.unscaledDeltaTime;
                if (wheelIdleTime >= wheelCommitDelay) EndGesture(true);
            }
        }

        // ---- shell: seed by press and hold, pan inertia ----

        // Picks the Julia seed under a screen point. CPU views redraw the Julia set per pick, so a drag picks at most
        // every 0.12 s there; GPU views follow every move.
        void PickSeedAt(Vector2 screen, bool force) {
            if (!target.IsMandelbrot) {
                // Julia view with the orbit on: the hold moves the start point of the orbit (cheap: no throttle).
                Orbit.SetStartAtScreen(screen);
                return;
            }
            float now = Time.unscaledTime;
            if (!force && ((screen - lastPickPos).sqrMagnitude < 1f || (!target.LiveUpdates && now - lastPickTime < 0.12f))) return;
            lastPickTime = now;
            lastPickPos = screen;
            Vector2 uv = ToUV(screen);
            var w = target.GetDisplayedWindow();
            target.PickJuliaSeed(w.ToComplexX(uv.x), w.ToComplexY(uv.y));
        }

        // ---- orbit of the Julia view ----

        // Press and hold picks c on the Mandelbrot view, and moves the start of the orbit on the Julia view while
        // the orbit is on.
        bool CanHold { get { return target.IsMandelbrot || YAFE.UI.OrbitTool.Enabled; } }

        private YAFE.UI.OrbitOverlay orbit;
        // The orbit drawing of this view (created on first use; Julia views only use it).
        public YAFE.UI.OrbitOverlay Orbit {
            get {
                if (orbit == null) orbit = YAFE.UI.OrbitOverlay.For(this);
                return orbit;
            }
        }

        public bool IsMandelbrotView { get { return target != null && target.IsMandelbrot; } }

        // A finger or the left mouse button is down on this view.
        public bool IsPressed { get { return fingers.Count > 0 || leftDown; } }

        // Show "While touching": the orbit starts at the press point. A press and hold, then a drag, moves it; a quick
        // drag pans the view and the orbit stays until the release.
        void OrbitPressAt(Vector2 screen) {
            if (target != null && !target.IsMandelbrot && YAFE.UI.OrbitTool.WhileTouching) Orbit.SetStartAtScreen(screen);
        }
        public bool HasTarget { get { return target != null; } }
        // The view as the keyboard route of the shell uses it (ToolkitShellKeyboard).
        public IFractalViewTarget Target { get { return target; } }

        // The window that the view shows now: the window of the preview layers while a CPU gesture runs, else the
        // window on screen.
        public ViewWindow ShownWindow {
            get {
                if (target == null) return new ViewWindow(0, 0, 2, 2);
                return IsPreviewing ? shownWindow : target.GetDisplayedWindow();
            }
        }

        // Local position (in the view rect) of view fractions of the whole square view; the inverse of ToUV.
        public void UVToLocal(double u, double v, out double x, out double y) {
            Rect r = FullRect();
            x = r.xMin + u * r.width;
            y = r.yMin + v * r.height;
        }

        void StepGlide() {
            if (!gestureActive) { gliding = false; return; }
            if (!inertia.Step(Time.unscaledDeltaTime, out Vector2 d)) {
                StopGlide();
                return;
            }
            currentWindow = target.ClampWindow(GestureMath.PanBy(currentWindow, d.x, d.y));
            Show(currentWindow);
        }

        // Ends the glide where it is and makes that window final.
        void StopGlide() {
            gliding = false;
            inertia.Reset();
            if (gestureActive) EndGesture(true);
        }

        // ---- gesture state ----

        void BeginGesture() {
            gestureActive = true;
            zoomLimit = default(YAFE.UI.Toolkit.LimitEdge);   // a new gesture at the limit tells it again
            inertia.Reset();
            // Start from what is on screen, so the first live update does not jump.
            startWindow = target.GetDisplayedWindow();
            currentWindow = startWindow;
            if (!target.LiveUpdates) StartPreview();
        }

        void Show(ViewWindow w) {
            if (target.LiveUpdates) {
                target.SetWindow(w, false);
                return;
            }
            PlacePreview(w);
        }

        void EndGesture(bool commit) {
            gestureActive = false;
            bool changed = GestureMath.WindowChanged(startWindow, currentWindow);
            if (commit && changed) {
                Commit(currentWindow);
            } else if (!target.LiveUpdates) {
                // Nothing to redraw. When a render still runs (the gesture began before the image of the last commit
                // was complete), the layers stay until that render shows their detail.
                if (IsPreviewing && !target.RenderFinished) ResumeHold();
                else ReleasePreview();
            }
        }

        // Makes the window final. CPU views start a render; the layers stay until that render shows their detail.
        void Commit(ViewWindow w) {
            if (target.LiveUpdates) {
                target.SetWindow(w, true);
                return;
            }
            HoldPreviewForRender();
            target.SetWindow(w, true);
            if (!holdingPreview) return;
            if (target.RenderSerial != holdSerial) sawRenderBusy = true;
            // The view can round or limit the window. Place the layers for the window that is rendered.
            PlacePreview(target.GetWindow());
        }

        // ---- CPU preview ----

        // Keeps the layers in step with the renders of the view.
        void TrackRender() {
            if (target.LiveUpdates || !IsPreviewing) return;
            if (viewGraphic != null) {
                // Keep the view graphic as this component set it (other code can reset the renderer alpha).
                float alpha = viewHidden ? 0f : 1f;
                if (viewGraphic.canvasRenderer.GetAlpha() != alpha) viewGraphic.canvasRenderer.SetAlpha(alpha);
            }
            if (!holdingPreview) {
                // A gesture runs and the view texture is hidden. Its render can go on: keep its image in a layer.
                SyncLayers();
                return;
            }
            int renderSerial = target.RenderSerial;
            if (renderSerial != holdSerial) sawRenderBusy = true;
            if (!sawRenderBusy) {
                // The time limit is only for a commit that started no render.
                if (Time.unscaledTime - holdStart > renderStartTimeout) ReleasePreview();
                return;
            }
            // Once the render has started, only its image releases the layers (a slow render keeps them).
            if (target.ImageSerial != renderSerial || !target.TryGetImageWindow(out ViewWindow imageWindow)) return;
            // The texture shows the window of the new render now, as a coarse image or as the final image.
            int block = Mathf.Max(1, target.ImageBlock);
            if (target.RenderFinished || target.ImageContent != previewContent
                || GestureMath.ShowsDetailOf(block, imageWindow, previewBlock, previewWindow, imageWindow, previewDetailSlack)) {
                ReleasePreview();
                return;
            }
            // The front layer still shows more detail: draw the new image under the layers.
            if (underlayActive && GestureMath.ShowsDetailOf(block, imageWindow, underlayBlock, underlayWindow, imageWindow, previewDetailSlack)) {
                SetUnderlayActive(false);
            }
            if (GestureMath.WindowChanged(shownWindow, imageWindow)) PlacePreview(imageWindow);
            if (viewHidden) SetViewHidden(false);
        }

        // Copies the view texture into a layer when it shows an image that the layers do not have: a finer state of
        // the render of a layer, or the image of a newer render.
        void SyncLayers() {
            int serial = target.ImageSerial;
            if (serial == 0) return;
            int block = Mathf.Max(1, target.ImageBlock);
            if (serial == previewSerial) {
                if (block >= previewBlock) return;
                if (!CopyTexture(target.CurrentTexture, ref previewTexture)) return;
                previewImage.texture = previewTexture;
                previewBlock = block;
            } else {
                if (!target.TryGetImageWindow(out ViewWindow w)) return;
                int content = target.ImageContent;
                if (content != previewContent) {
                    // Another fractal (a parameter changed): the layers are not a preview of it. Its image replaces them.
                    if (!CopyTexture(target.CurrentTexture, ref previewTexture)) return;
                    previewImage.texture = previewTexture;
                    previewWindow = w;
                    previewBlock = block;
                    previewSerial = serial;
                    previewContent = content;
                    SetUnderlayActive(false);
                } else {
                    if (underlayActive && serial == underlaySerial && block >= underlayBlock) return;
                    if (!CopyTexture(target.CurrentTexture, ref underlayTexture)) return;
                    underlayImage.texture = underlayTexture;
                    underlayWindow = w;
                    underlayBlock = block;
                    underlaySerial = serial;
                    SetUnderlayActive(true);
                }
            }
            PlacePreview(shownWindow);
        }

        void StartPreview() {
            if (IsPreviewing) {
                // The layers still show the images of before the last commit: keep them. The view texture cannot move
                // with the gesture, so it is hidden and its image goes into a layer.
                holdingPreview = false;
                SetViewHidden(true);
                SyncLayers();
                return;
            }
            var src = target.CurrentTexture;
            if (src == null) return;
            EnsurePreviewObjects();
            if (!CopyTexture(src, ref previewTexture)) return;
            if (!target.TryGetImageWindow(out previewWindow)) previewWindow = target.GetWindow();
            previewBlock = Mathf.Max(1, target.ImageBlock);
            previewSerial = target.ImageSerial;
            previewContent = target.ImageContent;
            previewImage.texture = previewTexture;
            SetUnderlayActive(false);
            previewRoot.gameObject.SetActive(true);
            PlacePreview(previewWindow);
            SetViewHidden(true);
        }

        void PlacePreview(ViewWindow w) {
            if (!IsPreviewing) return;
            shownWindow = w;
            if (underlayActive) {
                // The image that shows more detail on this window is drawn in front.
                double front = GestureMath.ScreenBlock(previewBlock, previewWindow, w);
                double back = GestureMath.ScreenBlock(underlayBlock, underlayWindow, w);
                if (GestureMath.BackGoesInFront(front, back, underlaySerial > previewSerial, previewDetailSlack)) SwapLayers();
                PlaceLayer(underlayImage, underlayWindow, w);
            }
            PlaceLayer(previewImage, previewWindow, w);
        }

        void PlaceLayer(RawImage layer, ViewWindow layerWindow, ViewWindow w) {
            GestureMath.PreviewTransform(layerWindow, w, out float k, out Vector2 offset);
            k = Mathf.Clamp(k, 0.02f, 64f);
            // Layers are anchored at the centre of the visible rect; the window is the whole (maybe cropped) square.
            Rect full = FullRect();
            Vector2 size = full.size;
            var img = layer.rectTransform;
            img.sizeDelta = size * k;
            img.anchoredPosition = (full.center - rt.rect.center) + new Vector2(offset.x * size.x, offset.y * size.y);
        }

        void SwapLayers() {
            var texture = previewTexture; previewTexture = underlayTexture; underlayTexture = texture;
            var window = previewWindow; previewWindow = underlayWindow; underlayWindow = window;
            int block = previewBlock; previewBlock = underlayBlock; underlayBlock = block;
            int serial = previewSerial; previewSerial = underlaySerial; underlaySerial = serial;
            previewImage.texture = previewTexture;
            underlayImage.texture = underlayTexture;
        }

        void SetUnderlayActive(bool active) {
            underlayActive = active;
            if (underlayImage != null && underlayImage.gameObject.activeSelf != active) underlayImage.gameObject.SetActive(active);
        }

        void SetViewHidden(bool hidden) {
            viewHidden = hidden;
            if (viewGraphic != null) viewGraphic.canvasRenderer.SetAlpha(hidden ? 0f : 1f);
        }

        // The layout can resize the view while a preview is held (rotation): keep the preview matched to it.
        void OnRectTransformDimensionsChange() {
            if (rt != null && IsPreviewing) PlacePreview(shownWindow);
        }

        void HoldPreviewForRender() {
            if (!IsPreviewing) return;
            holdingPreview = true;
            sawRenderBusy = false;
            holdSerial = target.RenderSerial;
            holdStart = Time.unscaledTime;
        }

        // The gesture ended without a new window while a render runs: wait for that render, as after a commit.
        void ResumeHold() {
            holdingPreview = true;
            sawRenderBusy = true;
            holdSerial = target.RenderSerial;
            holdStart = Time.unscaledTime;
            PlacePreview(target.GetWindow());
        }

        void ReleasePreview() {
            holdingPreview = false;
            SetUnderlayActive(false);
            if (previewRoot != null) previewRoot.gameObject.SetActive(false);
            SetViewHidden(false);
        }

        void EnsurePreviewObjects() {
            if (previewRoot != null) return;
            var root = new GameObject("Gesture Preview", typeof(RectTransform), typeof(RectMask2D));
            previewRoot = (RectTransform)root.transform;
            previewRoot.SetParent(rt, false);
            previewRoot.SetAsFirstSibling();
            previewRoot.anchorMin = Vector2.zero;
            previewRoot.anchorMax = Vector2.one;
            previewRoot.offsetMin = Vector2.zero;
            previewRoot.offsetMax = Vector2.zero;
            // Children are drawn in order: the back layer first.
            underlayImage = NewLayer("Preview Underlay");
            underlayImage.gameObject.SetActive(false);
            previewImage = NewLayer("Preview Image");
            root.SetActive(false);
        }

        RawImage NewLayer(string name) {
            var imageGo = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            var irt = (RectTransform)imageGo.transform;
            irt.SetParent(previewRoot, false);
            irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
            irt.pivot = new Vector2(0.5f, 0.5f);
            var image = imageGo.GetComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        // Copies the shown image, because CPU renders write into (or replace) the view texture.
        static bool CopyTexture(Texture src, ref Texture2D dst) {
            if (src == null) return false;
            if (dst == null || dst.width != src.width || dst.height != src.height) {
                if (dst != null) Destroy(dst);
                dst = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
                dst.wrapMode = TextureWrapMode.Clamp;
            }
            var src2D = src as Texture2D;
            if (src2D != null && src2D.isReadable) {
                if (src2D.format == TextureFormat.RGBA32 && src2D.mipmapCount == 1) {
                    // Same layout: copy the raw data, without a managed array of the whole image.
                    dst.LoadRawTextureData(src2D.GetRawTextureData<byte>());
                } else {
                    dst.SetPixels32(src2D.GetPixels32());
                }
                dst.Apply(false);
                return true;
            }
            if ((SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0
                && src.graphicsFormat == dst.graphicsFormat) {
                Graphics.CopyTexture(src, dst);
                return true;
            }
            return false;
        }
    }
}
