using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace YAFE.Input {

    // Touch input for the 3D page, attached to the viewer image.
    //  - one finger drag: orbit around the fractal       - pinch: move closer / further
    //  - two finger twist: turn around the fractal       - two finger drag: move the camera sideways
    //  - double tap: reset the camera
    // Mouse and keyboard stay in SimpleCameraController (right drag, WASD/QE, wheel).
    // With the UI Toolkit shell ([43], YAFE.UI.Toolkit.ToolkitSwitch): a single tap shows or hides the controls
    // (Tapped), and a one-finger orbit glides on after the release (inertia).
    [RequireComponent(typeof(RectTransform))]
    public class OrbitGestureInput : MonoBehaviour {

        public Vector3 pivot = Vector3.zero;
        public float degreesPerScreen = 270f;
        public Vector3 resetPosition = new Vector3(0f, 0f, -3f);

        private RectTransform rt;
        private Camera uiCamera;
        private readonly List<int> fingers = new List<int>();
        private readonly Dictionary<int, Vector2> lastPos = new Dictionary<int, Vector2>();
        private float startTime, travel, lastTapTime = -1f;
        private Vector2 startPos, lastTapPos;
        private int maxFingers;
        private HashSet<int> seenLastFrame = new HashSet<int>(), seenThisFrame = new HashSet<int>();

        // UI Toolkit shell: a single tap (touch). The shell shows or hides its controls.
        public static event Action Tapped;
        static bool Shell { get { return YAFE.UI.Toolkit.ToolkitSwitch.On; } }
        private bool pendingTap;
        private float pendingTapTime;
        private YAFE.UI.Toolkit.Inertia inertia;
        private bool gliding;
        const float GlideStopPx = 20f;
        public bool IsGliding { get { return gliding; } }

        // A one-finger orbit (or its glide) pushed the camera against the pitch limit, or a pinch against the nearest or
        // farthest distance (once per reach: the event comes again only after a move inside the limits). The shell plays
        // a light haptic ([43] M4.1).
        public static event Action LimitReached;
        private YAFE.UI.Toolkit.LimitEdge limit;

        // limited: this step pushes against a limit. away: the camera is clearly inside the limits again (2 degrees of
        // pitch, 5 % of distance), so the next push tells it again. Other steps leave the edge as it is: a small jitter
        // of the finger at the limit does not repeat the event.
        void TellLimit(bool limited, bool away) {
            if (limited) { if (limit.Rises(true)) LimitReached?.Invoke(); }
            else if (away) limit.Rises(false);
        }

        // Would this pitch step pass the pitch limit (the camera stops at +-MaxOrbitPitch)?
        public static bool PitchLimited(float pitch, float step) {
            if (Mathf.Abs(step) < 1e-4f) return false;
            float max = SimpleCameraController.MaxOrbitPitch - 0.01f;
            return (step > 0f && pitch + step > max) || (step < 0f && pitch + step < -max);
        }

        // Would this dolly factor pass the nearest or farthest distance?
        public static bool DollyLimited(float distance, float factor) {
            if (factor <= 0f || Mathf.Abs(factor - 1f) < 1e-4f) return false;
            float d = distance / factor;
            return (factor > 1f && d < SimpleCameraController.MinDollyDistance + 1e-3f)
                || (factor < 1f && d > SimpleCameraController.MaxDollyDistance - 1e-3f);
        }

        void OrbitStep(SimpleCameraController c, float yaw, float pitchStep) {
            float p = c.TargetPitch;
            TellLimit(PitchLimited(p, pitchStep), Mathf.Abs(p + pitchStep) < SimpleCameraController.MaxOrbitPitch - 2f);
            c.Orbit(pivot, yaw, pitchStep);
        }

        void Awake() {
            rt = (RectTransform)transform;
        }

        void Start() {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas != null) canvas = canvas.rootCanvas;
            uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }

        // The camera that renders the fractal (the active one with a Fractal3D component on this page).
        public SimpleCameraController ActiveController() {
            var page = transform.parent;
            if (page == null) return null;
            foreach (var f in page.GetComponentsInChildren<Fractal3D>(false)) {
                var c = f.GetComponent<SimpleCameraController>();
                if (c != null && c.isActiveAndEnabled) return c;
            }
            return null;
        }

        public void ResetCamera() {
            var c = ActiveController();
            if (c != null) c.ResetTo(resetPosition, Quaternion.identity);
        }

        void OnDisable() {
            gliding = false;
            pendingTap = false;
            fingers.Clear();
            lastPos.Clear();
        }

        bool StartsHere(Vector2 screen) {
            if (!RectTransformUtility.RectangleContainsScreenPoint(rt, screen, uiCamera)) return false;
            var es = EventSystem.current;
            if (es == null) return true;
            var hits = new List<RaycastResult>();
            es.RaycastAll(new PointerEventData(es) { position = screen }, hits);
            return hits.Count > 0 && (hits[0].gameObject.transform == transform || hits[0].gameObject.transform.IsChildOf(transform));
        }

        void Update() {
            if (pendingTap && Time.unscaledTime - pendingTapTime > GestureMath.DoubleTapInterval) {
                pendingTap = false;
                Tapped?.Invoke();
            }
            if (gliding) StepGlide();
            int count = UnityEngine.Input.touchCount;
            if (count == 0 && fingers.Count == 0) { seenLastFrame.Clear(); return; }
            var current = new Dictionary<int, Vector2>();
            for (int i = 0; i < count; i++) {
                var t = UnityEngine.Input.GetTouch(i);
                seenThisFrame.Add(t.fingerId);
                if (GestureMath.StartsThisFrame(t.phase, seenLastFrame.Contains(t.fingerId), fingers.Count > 0) && StartsHere(t.position) && !fingers.Contains(t.fingerId)) {
                    gliding = false;
                    if (fingers.Count == 0) { inertia.Reset(); limit = default(YAFE.UI.Toolkit.LimitEdge); }
                    fingers.Add(t.fingerId);
                    lastPos[t.fingerId] = t.position;
                    if (fingers.Count == 1) { startTime = Time.unscaledTime; startPos = t.position; travel = 0f; maxFingers = 1; }
                }
                if (fingers.Contains(t.fingerId) && t.phase != TouchPhase.Ended && t.phase != TouchPhase.Canceled) {
                    current[t.fingerId] = t.position;
                }
            }
            var swap = seenLastFrame; seenLastFrame = seenThisFrame; seenThisFrame = swap; seenThisFrame.Clear();
            maxFingers = Mathf.Max(maxFingers, current.Count);

            var controller = ActiveController();
            if (controller != null) Apply(controller, current);

            var ended = new List<int>();
            foreach (var id in fingers) if (!current.ContainsKey(id)) ended.Add(id);
            foreach (var id in ended) { fingers.Remove(id); lastPos.Remove(id); }
            foreach (var kv in current) lastPos[kv.Key] = kv.Value;

            if (ended.Count > 0 && fingers.Count == 0 && maxFingers == 1 && GestureMath.IsTap(Time.unscaledTime - startTime, travel)) {
                float now = Time.unscaledTime;
                if (GestureMath.IsDoubleTap(lastTapTime, lastTapPos, now, startPos)) {
                    lastTapTime = -1f;
                    pendingTap = false;
                    ResetCamera();
                } else {
                    lastTapTime = now;
                    lastTapPos = startPos;
                    if (Shell) { pendingTap = true; pendingTapTime = now; }
                }
            } else if (Shell && ended.Count > 0 && fingers.Count == 0 && maxFingers == 1) {
                float screen = Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height));
                Vector2 v = inertia.Release(Time.unscaledTime, 4f * screen);
                gliding = v.magnitude > 3f * GlideStopPx;
            }
        }

        // The orbit goes on after the release and slows down (shell only).
        void StepGlide() {
            var c = ActiveController();
            if (c == null || inertia.velocity.magnitude < GlideStopPx || !inertia.Step(Time.unscaledDeltaTime, out Vector2 d)) {
                gliding = false;
                inertia.Reset();
                return;
            }
            float screen = Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height));
            OrbitStep(c, d.x / screen * degreesPerScreen, -d.y / screen * degreesPerScreen);
        }

        void Apply(SimpleCameraController c, Dictionary<int, Vector2> current) {
            var ids = new List<int>();
            foreach (var id in fingers) if (current.ContainsKey(id) && lastPos.ContainsKey(id)) ids.Add(id);
            float screen = Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height));
            if (ids.Count == 1) {
                Vector2 d = current[ids[0]] - lastPos[ids[0]];
                travel += d.magnitude;
                if (Shell) inertia.Track(d, Time.unscaledTime);
                OrbitStep(c, d.x / screen * degreesPerScreen, -d.y / screen * degreesPerScreen);
            } else if (ids.Count >= 2) {
                Vector2 a0 = lastPos[ids[0]], b0 = lastPos[ids[1]], a1 = current[ids[0]], b1 = current[ids[1]];
                travel += 100f;
                float f = GestureMath.PinchFactor(a0, b0, a1, b1);
                float dist0 = Vector3.Distance(c.TargetPosition, pivot), dist1 = f > 0f ? dist0 / f : dist0;
                TellLimit(DollyLimited(dist0, f), dist1 > SimpleCameraController.MinDollyDistance * 1.05f && dist1 < SimpleCameraController.MaxDollyDistance * 0.95f);
                c.Dolly(pivot, f);
                float twist = GestureMath.TwistDegrees(a0, b0, a1, b1);
                c.Orbit(pivot, -twist, 0f);
                Vector2 md = GestureMath.Midpoint(a1, b1) - GestureMath.Midpoint(a0, b0);
                float dist = Vector3.Distance(c.transform.position, pivot);
                c.MoveLocal(new Vector3(-md.x / screen, -md.y / screen, 0f) * dist);
            }
        }
    }
}
