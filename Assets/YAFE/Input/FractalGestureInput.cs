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
        // Window drawn on screen now (GPU views trail the target window while smooth movement runs).
        ViewWindow GetDisplayedWindow();
        // Keeps a window inside the zoom and pan limits of the view.
        ViewWindow ClampWindow(ViewWindow w);
        // False while a CPU render runs.
        bool RenderFinished { get; }
        // Texture shown by the view (CPU views; null for GPU views).
        Texture CurrentTexture { get; }
    }

    // CPU views: InterfaceController owns the render parameters and the text fields.
    public class CpuViewTarget : IFractalViewTarget {
        readonly InterfaceController controller;
        readonly Fractal fractal;
        public CpuViewTarget(InterfaceController controller, Fractal fractal) { this.controller = controller; this.fractal = fractal; }
        public ViewWindow GetWindow() { return new ViewWindow(fractal.rp.panX, fractal.rp.panY, fractal.rp.xmax, fractal.rp.ymax); }
        public void SetWindow(ViewWindow w, bool final) { if (final) controller.SetViewWindow(fractal, w.cx, w.cy, w.hx, w.hy); }
        public bool LiveUpdates { get { return false; } }
        public bool IsMandelbrot { get { return fractal is MandelbrotCPU; } }
        public void PickJuliaSeed(double re, double im) { controller.SelectJuliaSeed(re, im); }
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
    }

    // GPU views: CameraMovementController holds zoom and position; the shader subtracts the pan (centre = -position).
    public class GpuViewTarget : IFractalViewTarget {
        readonly CameraMovementController camera;
        readonly InterfaceControllerGPU controller;
        readonly FractalGPU fractal;
        public GpuViewTarget(CameraMovementController camera, InterfaceControllerGPU controller, FractalGPU fractal) {
            this.camera = camera; this.controller = controller; this.fractal = fractal;
        }
        public ViewWindow GetWindow() {
            double z = camera.GetZoom();
            return new ViewWindow(-camera.GetPositionX(), -camera.GetPositionY(), z, z);
        }
        public void SetWindow(ViewWindow w, bool final) {
            camera.SetZoom(w.hx);
            camera.SetPosition(-w.cx, -w.cy);
            if (!final) camera.SnapToTarget();
        }
        public bool LiveUpdates { get { return true; } }
        public bool IsMandelbrot { get { return fractal is MandelbrotGPU; } }
        // im is the view-space y; Burning Ship is drawn with the imaginary axis flipped, so this reports the c
        // that is drawn under the finger (same read-out as FractalGPU.GetViewPortY).
        public void PickJuliaSeed(double re, double im) {
            if (controller != null) controller.SelectJuliaSeed(re, YAFE.GPU.FractalShaderSetup.ImaginaryFromView(fractal.Settings, im));
        }
        public ViewWindow GetDisplayedWindow() {
            double z = camera.GetDisplayedZoom();
            return new ViewWindow(-camera.GetDisplayedPositionX(), -camera.GetDisplayedPositionY(), z, z);
        }
        // Same limits as CameraMovementController.Clamp.
        public ViewWindow ClampWindow(ViewWindow w) { return GestureMath.ClampWindow(w, camera.MinZoom, 2.0, 2.0); }
        public bool RenderFinished { get { return true; } }
        public Texture CurrentTexture { get { return null; } }
    }

    // Touch, wheel/trackpad and middle-drag input for one 2D fractal view.
    //  - one finger drag: pan          - pinch: zoom around the pinch centre (with simultaneous pan)
    //  - double tap: zoom in x2        - tap on the Mandelbrot set: pick the Julia constant
    //  - mouse wheel / trackpad scroll on CPU views: zoom around the pointer (GPU views keep their own wheel zoom)
    //  - middle mouse drag: pan
    // Existing mouse and keyboard controls stay in InterfaceController / CameraMovementController.
    //
    // CPU views redraw once per change. While a gesture runs they show a preview: a copy of the last image, moved
    // and scaled inside a clipped child of the view. The view RectTransform itself never moves, so pointer
    // coordinates always use the fixed view geometry. The preview stays until the new render has finished.
    [RequireComponent(typeof(RectTransform))]
    public class FractalGestureInput : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {

        public float doubleTapZoom = 2f;
        public float wheelCommitDelay = 0.25f;
        // Thresholds in pixels on a 160 dpi screen (scaled by GestureMath.DpiScale).
        public float tapSlop = 20f;
        public float doubleTapDistance = 50f;
        public float minPinchDistance = GestureMath.MinPinchDistance;
        // Preview hold after a commit: released when the render that started has finished, or after this time
        // when no render starts (an unchanged view does not redraw).
        public float renderStartTimeout = 1f;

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
        private Vector2 pendingTapUV;
        private ViewWindow pendingTapWindow;

        private float wheelIdleTime;
        private bool middleDragging;
        private Vector2 lastMouse;

        // CPU preview.
        private RectTransform previewRoot;
        private RawImage previewImage;
        private Texture2D previewTexture;
        private Graphic viewGraphic;
        private ViewWindow previewWindow;     // window the preview image was rendered for
        private ViewWindow shownWindow;       // window the preview image is placed for now
        private ViewWindow renderedWindow;    // window of the last finished CPU render
        private bool hasRenderedWindow;
        private bool holdingPreview;          // committed; waiting for the new render
        private bool sawRenderBusy;
        private float holdStart;

        // Raised after a tap on a Mandelbrot view picked a new Julia constant.
        public static event Action<FractalGestureInput> SeedPicked;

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
            if (gestureActive) EndGesture(false);
            ReleasePreview();
            tapPending = false;
            seenLastFrame.Clear();
            fingers.Clear();
            lastPos.Clear();
            pointerInside = false;
            middleDragging = false;
        }

        void OnDestroy() {
            if (previewTexture != null) Destroy(previewTexture);
        }

        // View coordinates (0..1, origin bottom-left) of a screen point, from the fixed view geometry.
        public Vector2 ToUV(Vector2 screen) {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screen, uiCamera, out Vector2 local);
            Rect r = rt.rect;
            return new Vector2((local.x - r.xMin) / r.width, (local.y - r.yMin) / r.height);
        }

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
            if (gestureActive) EndGesture(false);
            tapPending = false;
            lastTapTime = -1f;
            fingers.Clear();
            lastPos.Clear();
            seenLastFrame.Clear();
            pointerInside = false;
            middleDragging = false;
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
                if (t.phase == TouchPhase.Began) {
                    if (Contains(t.position) && IsTopmostAt(t.position) && !fingers.Contains(t.fingerId)) {
                        fingers.Add(t.fingerId);
                        lastPos[t.fingerId] = t.position;
                        if (fingers.Count == 1) {
                            touchStartTime = Time.unscaledTime;
                            touchStartPos = t.position;
                            travel = 0f;
                            maxFingers = 1;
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
                // A finger still inside the tap slop does not move the view (a tap stays a tap).
                if (maxFingers == 1 && travel <= tapSlop * dpiScale) return;
                Vector2 d = ToUV(a1) - ToUV(a0);
                currentWindow = GestureMath.PanBy(currentWindow, d.x, d.y);
            } else {
                Vector2 a0 = lastPos[ids[0]], b0 = lastPos[ids[1]];
                Vector2 a1 = current[ids[0]], b1 = current[ids[1]];
                travel += 100f;
                Vector2 m0 = ToUV(GestureMath.Midpoint(a0, b0));
                Vector2 m1 = ToUV(GestureMath.Midpoint(a1, b1));
                currentWindow = GestureMath.PanBy(currentWindow, m1.x - m0.x, m1.y - m0.y);
                float f = GestureMath.PinchFactor(a0, b0, a1, b1, minPinchDistance * dpiScale);
                currentWindow = GestureMath.ZoomAbout(currentWindow, f, m1.x, m1.y);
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
                var w = target.ClampWindow(GestureMath.ZoomAbout(target.GetDisplayedWindow(), doubleTapZoom, uv.x, uv.y));
                if (!target.LiveUpdates) BeginGesture();
                currentWindow = w;
                if (!target.LiveUpdates) Show(w);
                gestureActive = false;
                if (!target.LiveUpdates) HoldPreviewForRender();
                target.SetWindow(w, true);
                return;
            }
            lastTapTime = now;
            lastTapPos = screen;
            if (target.IsMandelbrot) {
                tapPending = true;
                pendingTapTime = now;
                pendingTapUV = uv;
                // The window the user saw when tapping (GPU views may still be gliding to their target).
                pendingTapWindow = target.GetDisplayedWindow();
            }
        }

        // Runs the single-tap action once no second tap can follow.
        void UpdatePendingTap() {
            if (!tapPending || Time.unscaledTime - pendingTapTime <= GestureMath.DoubleTapInterval) return;
            tapPending = false;
            var w = pendingTapWindow;
            target.PickJuliaSeed(w.ToComplexX(pendingTapUV.x), w.ToComplexY(pendingTapUV.y));
            SeedPicked?.Invoke(this);
        }

        // ---- mouse / trackpad ----

        void HandleMouse() {
            var src = Src;
            if (!src.MousePresent) return;
            Vector2 mouse = src.MousePosition;

            // Middle button drag pans (left and right buttons keep their original meaning).
            if (src.GetMouseButtonDown(2) && pointerInside) {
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

            // Wheel / two-finger trackpad scroll: CPU views only (GPU views zoom in CameraMovementController).
            if (!target.LiveUpdates) {
                float scroll = src.MouseScrollDelta.y;
                if (pointerInside && Mathf.Abs(scroll) > 0.01f) {
                    if (!gestureActive) BeginGesture();
                    Vector2 uv = ToUV(mouse);
                    currentWindow = target.ClampWindow(GestureMath.ZoomAbout(currentWindow, GestureMath.WheelFactor(scroll), uv.x, uv.y));
                    Show(currentWindow);
                    wheelIdleTime = 0f;
                } else if (gestureActive) {
                    wheelIdleTime += Time.unscaledDeltaTime;
                    if (wheelIdleTime >= wheelCommitDelay) EndGesture(true);
                }
            }
        }

        // ---- gesture state ----

        void BeginGesture() {
            gestureActive = true;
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
                if (!target.LiveUpdates) HoldPreviewForRender();
                target.SetWindow(currentWindow, true);
            } else if (!target.LiveUpdates) {
                ReleasePreview();
            }
        }

        // ---- CPU preview ----

        // Remembers the window of each finished render (the image on screen shows that window).
        void TrackRender() {
            if (target.LiveUpdates) return;
            bool finished = target.RenderFinished;
            if (finished && !holdingPreview) {
                renderedWindow = target.GetWindow();
                hasRenderedWindow = true;
            }
            if (!holdingPreview) return;
            if (!finished) sawRenderBusy = true;
            float held = Time.unscaledTime - holdStart;
            // Once the render has started, only its end releases the preview (a slow render keeps it).
            // The time limit is only for a commit that started no render.
            bool release = sawRenderBusy ? finished : held > renderStartTimeout;
            if (release) {
                if (finished) {
                    renderedWindow = target.GetWindow();
                    hasRenderedWindow = true;
                }
                ReleasePreview();
            }
        }

        void StartPreview() {
            if (holdingPreview) {
                // The preview still shows the previous image: keep it and its window.
                holdingPreview = false;
                return;
            }
            var src = target.CurrentTexture;
            if (src == null) return;
            EnsurePreviewObjects();
            if (!CopyTexture(src)) return;
            previewWindow = hasRenderedWindow ? renderedWindow : target.GetWindow();
            previewImage.texture = previewTexture;
            previewRoot.gameObject.SetActive(true);
            PlacePreview(previewWindow);
            if (viewGraphic != null) viewGraphic.canvasRenderer.SetAlpha(0f);
        }

        void PlacePreview(ViewWindow w) {
            if (!IsPreviewing) return;
            shownWindow = w;
            GestureMath.PreviewTransform(previewWindow, w, out float k, out Vector2 offset);
            k = Mathf.Clamp(k, 0.02f, 64f);
            Vector2 size = rt.rect.size;
            var img = previewImage.rectTransform;
            img.sizeDelta = size * k;
            img.anchoredPosition = new Vector2(offset.x * size.x, offset.y * size.y);
        }

        // The layout can resize the view while a preview is held (rotation): keep the preview matched to it.
        void OnRectTransformDimensionsChange() {
            if (rt != null && IsPreviewing) PlacePreview(shownWindow);
        }

        void HoldPreviewForRender() {
            if (!IsPreviewing) return;
            holdingPreview = true;
            sawRenderBusy = false;
            holdStart = Time.unscaledTime;
        }

        void ReleasePreview() {
            holdingPreview = false;
            if (previewRoot != null) previewRoot.gameObject.SetActive(false);
            if (viewGraphic != null) viewGraphic.canvasRenderer.SetAlpha(1f);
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
            var imageGo = new GameObject("Preview Image", typeof(RectTransform), typeof(RawImage));
            var irt = (RectTransform)imageGo.transform;
            irt.SetParent(previewRoot, false);
            irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
            irt.pivot = new Vector2(0.5f, 0.5f);
            previewImage = imageGo.GetComponent<RawImage>();
            previewImage.raycastTarget = false;
            root.SetActive(false);
        }

        // Copies the shown image, because CPU renders write into (or replace) the view texture.
        bool CopyTexture(Texture src) {
            if (previewTexture == null || previewTexture.width != src.width || previewTexture.height != src.height) {
                if (previewTexture != null) Destroy(previewTexture);
                previewTexture = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
                previewTexture.wrapMode = TextureWrapMode.Clamp;
            }
            var src2D = src as Texture2D;
            if (src2D != null && src2D.isReadable) {
                previewTexture.SetPixels32(src2D.GetPixels32());
                previewTexture.Apply(false);
                return true;
            }
            if ((SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0
                && src.graphicsFormat == previewTexture.graphicsFormat) {
                Graphics.CopyTexture(src, previewTexture);
                return true;
            }
            return false;
        }
    }
}
