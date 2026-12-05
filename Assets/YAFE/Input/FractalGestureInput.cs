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
        public void PickJuliaSeed(double re, double im) { if (controller != null) controller.SelectJuliaSeed(re, im); }
    }

    // Touch, wheel/trackpad and middle-drag input for one 2D fractal view.
    //  - one finger drag: pan          - pinch: zoom around the pinch centre (with simultaneous pan)
    //  - double tap: zoom in x2        - tap on the Mandelbrot set: pick the Julia constant
    //  - mouse wheel / trackpad scroll on CPU views: zoom around the pointer (GPU views keep their own wheel zoom)
    //  - middle mouse drag: pan
    // Existing mouse and keyboard controls stay in InterfaceController / CameraMovementController.
    [RequireComponent(typeof(RectTransform))]
    public class FractalGestureInput : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {

        public float doubleTapZoom = 2f;
        public float wheelCommitDelay = 0.25f;

        public bool IsPreviewing { get; private set; }

        private RectTransform rt;
        private IFractalViewTarget target;
        private Camera uiCamera;
        private bool pointerInside;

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

        private float wheelIdleTime;
        private bool middleDragging;
        private Vector2 lastMouse;

        private Vector2 baseAnchored;
        private Vector3 baseScale;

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
            seenLastFrame.Clear();
            fingers.Clear();
            lastPos.Clear();
            pointerInside = false;
        }

        // View coordinates (0..1, origin bottom-left) of a screen point.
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

        void Update() {
            if (target == null) return;
            if (UnityEngine.Input.touchCount > 0 || fingers.Count > 0) {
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

        void HandleTouches() {
            int count = UnityEngine.Input.touchCount;
            var current = new Dictionary<int, Vector2>();
            seenThisFrame.Clear();
            Vector2? quickTap = null;
            for (int i = 0; i < count; i++) {
                var t = UnityEngine.Input.GetTouch(i);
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
                bool tap = maxFingers == 1 && GestureMath.IsTap(duration, travel);
                if (tap) {
                    EndGesture(false);
                    OnTap(touchStartPos);
                } else {
                    EndGesture(true);
                }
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
                Vector2 d = ToUV(a1) - ToUV(a0);
                currentWindow = GestureMath.PanBy(currentWindow, d.x, d.y);
            } else {
                Vector2 a0 = lastPos[ids[0]], b0 = lastPos[ids[1]];
                Vector2 a1 = current[ids[0]], b1 = current[ids[1]];
                travel += 100f;
                Vector2 m0 = ToUV(GestureMath.Midpoint(a0, b0));
                Vector2 m1 = ToUV(GestureMath.Midpoint(a1, b1));
                currentWindow = GestureMath.PanBy(currentWindow, m1.x - m0.x, m1.y - m0.y);
                float f = GestureMath.PinchFactor(a0, b0, a1, b1);
                currentWindow = GestureMath.ZoomAbout(currentWindow, f, m1.x, m1.y);
            }
            Show(currentWindow);
        }

        void OnTap(Vector2 screen) {
            Vector2 uv = ToUV(screen);
            float now = Time.unscaledTime;
            if (GestureMath.IsDoubleTap(lastTapTime, lastTapPos, now, screen)) {
                lastTapTime = -1f;
                var w = GestureMath.ZoomAbout(target.GetWindow(), doubleTapZoom, uv.x, uv.y);
                target.SetWindow(w, true);
                return;
            }
            lastTapTime = now;
            lastTapPos = screen;
            if (target.IsMandelbrot) {
                var w = target.GetWindow();
                target.PickJuliaSeed(w.ToComplexX(uv.x), w.ToComplexY(uv.y));
                SeedPicked?.Invoke(this);
            }
        }

        // ---- mouse / trackpad ----

        void HandleMouse() {
            if (!UnityEngine.Input.mousePresent) return;
            Vector2 mouse = UnityEngine.Input.mousePosition;

            // Middle button drag pans (left and right buttons keep their original meaning).
            if (UnityEngine.Input.GetMouseButtonDown(2) && pointerInside) {
                middleDragging = true;
                lastMouse = mouse;
                BeginGesture();
            }
            if (middleDragging) {
                if (UnityEngine.Input.GetMouseButton(2)) {
                    Vector2 d = ToUV(mouse) - ToUV(lastMouse);
                    lastMouse = mouse;
                    currentWindow = GestureMath.PanBy(currentWindow, d.x, d.y);
                    Show(currentWindow);
                } else {
                    middleDragging = false;
                    EndGesture(true);
                }
                return;
            }

            // Wheel / two-finger trackpad scroll: CPU views only (GPU views zoom in CameraMovementController).
            if (!target.LiveUpdates) {
                float scroll = UnityEngine.Input.mouseScrollDelta.y;
                if (pointerInside && Mathf.Abs(scroll) > 0.01f) {
                    if (!gestureActive) BeginGesture();
                    Vector2 uv = ToUV(mouse);
                    currentWindow = GestureMath.ZoomAbout(currentWindow, GestureMath.WheelFactor(scroll), uv.x, uv.y);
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
            startWindow = target.GetWindow();
            currentWindow = startWindow;
            if (!target.LiveUpdates) {
                baseAnchored = rt.anchoredPosition;
                baseScale = rt.localScale;
                IsPreviewing = true;
            }
        }

        void Show(ViewWindow w) {
            if (target.LiveUpdates) {
                target.SetWindow(w, false);
                return;
            }
            // CPU preview: move and scale the last rendered image as if it were drawn for the new window.
            GestureMath.PreviewTransform(startWindow, w, out float k, out Vector2 offset);
            k = Mathf.Clamp(k, 0.05f, 50f);
            Rect r = rt.rect;
            rt.localScale = new Vector3(baseScale.x * k, baseScale.y * k, 1f);
            rt.anchoredPosition = baseAnchored + new Vector2(offset.x * r.width * baseScale.x, offset.y * r.height * baseScale.y);
        }

        void EndGesture(bool commit) {
            gestureActive = false;
            if (!target.LiveUpdates) {
                rt.anchoredPosition = baseAnchored;
                rt.localScale = baseScale;
                IsPreviewing = false;
            }
            if (commit) target.SetWindow(currentWindow, true);
        }
    }
}
