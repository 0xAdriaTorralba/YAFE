using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YAFE.GPU;
using YAFE.Input;

namespace YAFE.UI {

    // When the orbit shows: all the time, or only while a finger or the mouse button is down on the Julia view.
    public enum OrbitShowMode { Always = 0, WhileTouching = 1 }

    // The orbit switch of the 2D pages ("Show orbit", "Show" and "Orbit images" in the View section of the shell).
    public static class OrbitTool {
        const string KeyEnabled = "yafe.orbit.show";
        const string KeyImages = "yafe.orbit.images";
        const string KeyMode = "yafe.orbit.mode";

        // One word each: a segmented row shows the first word of a choice.
        public static readonly string[] ModeNames = { "Always", "Touching" };

        static bool loaded;
        static bool enabled;
        static int images = OrbitMath.DefaultImages;
        static OrbitShowMode mode = OrbitShowMode.Always;

        public static event Action Changed;

        static void Load() {
            if (loaded) return;
            loaded = true;
            enabled = PlayerPrefs.GetInt(KeyEnabled, 0) == 1;
            images = OrbitMath.ClampImages(PlayerPrefs.GetInt(KeyImages, OrbitMath.DefaultImages));
            mode = PlayerPrefs.GetInt(KeyMode, 0) == 1 ? OrbitShowMode.WhileTouching : OrbitShowMode.Always;
        }

        // Always: the orbit stays on screen (the mouse moves its start; a press and hold, then a drag, too).
        // While touching: the orbit shows from the press point while a finger or the mouse button is down on the Julia
        // view, and hides at the release.
        public static OrbitShowMode Mode {
            get { Load(); return mode; }
            set {
                Load();
                if (mode == value) return;
                mode = value;
                PlayerPrefs.SetInt(KeyMode, (int)value);
                PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        public static bool Always { get { return Enabled && Mode == OrbitShowMode.Always; } }
        public static bool WhileTouching { get { return Enabled && Mode == OrbitShowMode.WhileTouching; } }

        // The orbit is drawn on the Julia views. It starts at the point under the pointer, or where a press and hold
        // put it (touch).
        public static bool Enabled {
            get { Load(); return enabled; }
            set {
                Load();
                if (enabled == value) return;
                enabled = value;
                PlayerPrefs.SetInt(KeyEnabled, value ? 1 : 0);
                PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        // Number of images of z0 that are drawn (OrbitMath.MinImages..MaxImages).
        public static int Images {
            get { Load(); return images; }
            set {
                Load();
                int v = OrbitMath.ClampImages(value);
                if (images == v) return;
                images = v;
                PlayerPrefs.SetInt(KeyImages, v);
                PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        // The P key held over the Julia view of the CPU page shows the orbit while the switch is off (the shortcut of
        // the old page; on the GPU page O and P change the Phoenix parameter).
        public static bool KeyHeld {
            get {
                if (YAFE.UI.Toolkit.ToolkitShell.Typing) return false;
                try { return UnityEngine.Input.GetKey(KeyCode.P); } catch (InvalidOperationException) { return false; }
            }
        }

        // Enter held on a Julia view with the keyboard focus: the orbit of the centre shows as long as the key is down
        // (ToolkitShellKeyboard sets it each frame).
        public static bool ViewKeyHeld;
    }

    // Draws the orbit of a point of a Julia view on top of the view: z0, its images under the map of the view and the
    // segments between them, with a dark edge so they show on every palette. The order of the images shows twice: z0 is
    // a white disc with the number 0; the images go from yellow (first) to blue (last) (OrbitMath.StepColour), each
    // segment has the colour of the image it goes to, and the images have their numbers 1, 2, 3... (a number that
    // would touch another one is left out, OrbitMath.PickLabels). The same drawing serves the CPU
    // and the GPU page; it follows pan and zoom, because it is computed again for the window on screen each frame.
    // It is a child of the view and covers the view rect; it takes no pointer input.
    [RequireComponent(typeof(CanvasRenderer))]
    public class OrbitOverlay : MaskableGraphic {

        public const string ObjectName = "Orbit Overlay";

        public float lineWidth = 2f;
        public float edgeWidth = 1.5f;
        public float pointRadius = 2.5f;
        public float startRadius = 5f;
        public Color edgeColour = new Color(0f, 0f, 0f, 0.55f);
        public float labelSize = 13f;
        public float labelSpacing = 18f;
        public int maxLabels = 40;
        public Vector2 labelOffset = new Vector2(5f, 3f);

        FractalGestureInput gesture;
        JuliaCPU juliaCpu;
        JuliaGPU juliaGpu;

        bool hasStart;
        double startRe, startIm;     // z0 in the complex plane
        int pointerFrame = -1;       // last frame the pointer set the start point

        readonly double[] xs = new double[OrbitMath.MaxImages + 1];
        readonly double[] ys = new double[OrbitMath.MaxImages + 1];
        int count;
        readonly List<Vector2> local = new List<Vector2>();      // the points in the view rect (not clipped)
        readonly List<Vector4> segments = new List<Vector4>();   // clipped segments (x0, y0, x1, y1)
        readonly List<int> segmentImage = new List<int>();       // the image each segment goes to
        readonly List<Vector2> dots = new List<Vector2>();       // images inside the rect
        readonly List<int> dotImage = new List<int>();
        bool startInside;
        readonly List<Vector4> lastSegments = new List<Vector4>();
        readonly List<Vector2> lastDots = new List<Vector2>();
        bool lastStartInside;
        Vector2 lastStart;
        int lastCount;
        float lastScale;

        readonly List<int> picked = new List<int>();
        readonly List<Text> labels = new List<Text>();
        int labelCount;
        readonly List<Rect> chips = new List<Rect>();            // dark backgrounds of the numbers
        public Color chipColour = new Color(0.02f, 0.03f, 0.06f, 0.9f);

        // ---- state for tests and the help ----

        public bool Showing { get; private set; }
        public int PointCount { get { return Showing ? count : 0; } }
        public double StartRe { get { return startRe; } }
        public double StartIm { get { return startIm; } }
        public Vector2 LocalPoint(int i) { return local[i]; }
        public double PointRe(int i) { return xs[i]; }
        public double PointIm(int i) { return ys[i]; }
        public int SegmentCount { get { return Showing ? segments.Count : 0; } }
        public Color PointColour(int i) { return OrbitMath.StepColour(i, count - 1); }
        public int LabelCount { get { return labelCount; } }
        public string LabelText(int i) { return labels[i].text; }
        public Color LabelColour(int i) { return labels[i].color; }
        // Local position of the point that label i names.
        public Vector2 LabelPoint(int i) { return local[picked[i]]; }

        // The overlay of a view (created on first use).
        public static OrbitOverlay For(FractalGestureInput view) {
            if (view == null) return null;
            var t = view.transform.Find(ObjectName);
            OrbitOverlay o = t != null ? t.GetComponent<OrbitOverlay>() : null;
            if (o == null) {
                var go = new GameObject(ObjectName, typeof(RectTransform), typeof(CanvasRenderer));
                go.layer = view.gameObject.layer;
                var rt = (RectTransform)go.transform;
                rt.SetParent(view.transform, false);
                o = go.AddComponent<OrbitOverlay>();
            }
            o.Attach(view);
            return o;
        }

        void Attach(FractalGestureInput view) {
            gesture = view;
            juliaCpu = view.GetComponent<JuliaCPU>();
            juliaGpu = view.GetComponent<JuliaGPU>();
            raycastTarget = false;
            var rt = rectTransform;
            var parent = (RectTransform)view.transform;
            // Same rect and pivot as the view: local coordinates of the view are local coordinates here.
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = parent.pivot;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
            rt.SetAsLastSibling();
        }

        bool KeyShows { get { return juliaCpu != null && OrbitTool.KeyHeld; } }

        // The start point follows the pointer over the view.
        public bool FollowsPointer { get { return OrbitTool.Always || KeyShows; } }

        // Puts z0 at the point of the view under a screen point.
        public void SetStartAtScreen(Vector2 screen) {
            if (gesture == null) return;
            Vector2 uv = gesture.ToUV(screen);
            var w = gesture.ShownWindow;
            double vx = w.ToComplexX(uv.x), vy = w.ToComplexY(uv.y);
            SetStart(vx, FlipsImaginary() ? -vy : vy);
            pointerFrame = Time.frameCount;
        }

        // The keyboard: z0 at the centre of the view.
        public void SetStartAtCentre() {
            if (gesture == null) return;
            var w = gesture.ShownWindow;
            SetStart(w.CentreX, FlipsImaginary() ? -w.CentreY : w.CentreY);
        }

        public void SetStart(double re, double im) {
            if (double.IsNaN(re) || double.IsNaN(im) || double.IsInfinity(re) || double.IsInfinity(im)) return;
            startRe = re;
            startIm = im;
            hasStart = true;
        }

        bool FlipsImaginary() {
            return juliaGpu != null && FractalShaderSetup.ImaginaryFromView(juliaGpu.Settings, 1.0) < 0.0;
        }

        // The map of the view: family, degree, the constant c and the Phoenix parameter.
        bool ReadMap(out OrbitFormula formula, out int degree, out double cx, out double cy, out double px, out double py) {
            formula = OrbitFormula.Polynomial; degree = 2; cx = cy = px = py = 0.0;
            if (juliaGpu != null) {
                var s = juliaGpu.Settings;
                if (s == null) return false;
                formula = OrbitMath.FormulaFromName(s.family);
                degree = FractalShaderSetup.EffectiveDegree(s);
                cx = s.seedX; cy = s.seedY;
                px = s.phoenixP.x; py = s.phoenixP.y;
                return true;
            }
            if (juliaCpu != null) {
                var fp = juliaCpu.fp;
                formula = OrbitMath.FormulaFromName(fp != null ? fp.family : null);
                degree = fp != null ? fp.degree : 2;
                cx = juliaCpu.reZ; cy = juliaCpu.imZ;
                return true;
            }
            return false;
        }

        void LateUpdate() {
            bool show = false;
            if (gesture != null && gesture.HasTarget && !gesture.IsMandelbrotView && !gesture.IsCollapsed
                && gesture.isActiveAndEnabled) {
                show = OrbitTool.Always || (OrbitTool.WhileTouching && gesture.IsPressed)
                       || OrbitTool.ViewKeyHeld || (KeyShows && pointerFrame >= Time.frameCount - 1);
            }
            if (show && !hasStart) {
                // First use (touch, or the switch turned on without a pointer over the view): the centre of the view.
                var w = gesture.ShownWindow;
                SetStart(w.CentreX, FlipsImaginary() ? -w.CentreY : w.CentreY);
            }
            Showing = show && ReadMap(out var f, out int degree, out double cx, out double cy, out double px, out double py)
                      && Compute(f, degree, cx, cy, px, py);
            if (!Showing) { count = 0; segments.Clear(); segmentImage.Clear(); dots.Clear(); dotImage.Clear(); startInside = false; local.Clear(); }
            if (Showing && transform.parent != null && transform.GetSiblingIndex() != transform.parent.childCount - 1) {
                // The CPU preview layers are children of the view too: stay in front of them.
                transform.SetAsLastSibling();
            }
            if (DrawingChanged()) {
                lastSegments.Clear(); lastSegments.AddRange(segments);
                lastDots.Clear(); lastDots.AddRange(dots);
                lastStartInside = startInside;
                lastStart = local.Count > 0 ? local[0] : Vector2.zero;
                lastCount = count;
                lastScale = ViewScale();
                SetVerticesDirty();
                PlaceLabels();
            }
        }

        bool Compute(OrbitFormula formula, int degree, double cx, double cy, double px, double py) {
            count = OrbitMath.Orbit(formula, degree, startRe, startIm, cx, cy, px, py, OrbitTool.Images, xs, ys);
            if (count <= 0) return false;
            var w = gesture.ShownWindow;
            bool flip = FlipsImaginary();
            Rect r = rectTransform.rect;
            local.Clear(); segments.Clear(); segmentImage.Clear(); dots.Clear(); dotImage.Clear();
            double lx = 0, ly = 0;
            for (int i = 0; i < count; i++) {
                OrbitMath.ToView(w, xs[i], flip ? -ys[i] : ys[i], out double u, out double v);
                gesture.UVToLocal(u, v, out double x, out double y);
                local.Add(new Vector2(Clamp(x), Clamp(y)));
                bool inside = x >= r.xMin && x <= r.xMax && y >= r.yMin && y <= r.yMax;
                if (i == 0) startInside = inside;
                else if (inside) { dots.Add(new Vector2((float)x, (float)y)); dotImage.Add(i); }
                if (i > 0) {
                    double ax = lx, ay = ly, bx = x, by = y;
                    if (OrbitMath.ClipSegment(ref ax, ref ay, ref bx, ref by, r.xMin, r.yMin, r.xMax, r.yMax)) {
                        segments.Add(new Vector4((float)ax, (float)ay, (float)bx, (float)by));
                        segmentImage.Add(i);
                    }
                }
                lx = x; ly = y;
            }
            return true;
        }

        static float Clamp(double v) { return (float)Math.Max(-1e7, Math.Min(1e7, v)); }

        // True when the mesh must be built again (the drawing moved or changed).
        bool DrawingChanged() {
            if (Showing && !Mathf.Approximately(ViewScale(), lastScale)) return true;
            if (count != lastCount || startInside != lastStartInside || segments.Count != lastSegments.Count || dots.Count != lastDots.Count) return true;
            if (startInside && local.Count > 0 && (local[0] - lastStart).sqrMagnitude > 1e-6f) return true;
            for (int i = 0; i < segments.Count; i++) if ((segments[i] - lastSegments[i]).sqrMagnitude > 1e-6f) return true;
            for (int i = 0; i < dots.Count; i++) if ((dots[i] - lastDots[i]).sqrMagnitude > 1e-6f) return true;
            return false;
        }

        protected override void OnPopulateMesh(VertexHelper vh) {
            vh.Clear();
            if (!Showing || count <= 0) return;
            int last = count - 1;
            Color32 edge = edgeColour;
            // The dark edge first, then the coloured drawing on top.
            for (int pass = 0; pass < 2; pass++) {
                float grow = pass == 0 ? edgeWidth : 0f;
                for (int i = 0; i < segments.Count; i++) {
                    var s = segments[i];
                    Color32 c = pass == 0 ? edge : (Color32)OrbitMath.StepColour(segmentImage[i], last);
                    AddSegment(vh, new Vector2(s.x, s.y), new Vector2(s.z, s.w), 0.5f * lineWidth + grow, c);
                }
                for (int i = 0; i < dots.Count; i++) {
                    Color32 c = pass == 0 ? edge : (Color32)OrbitMath.StepColour(dotImage[i], last);
                    AddDisc(vh, dots[i], pointRadius + grow, c, 8);
                }
                if (startInside && local.Count > 0) AddDisc(vh, local[0], startRadius + grow, pass == 0 ? edge : (Color32)Color.white, 16);
            }
            // The numbers sit on dark chips over the lines, so they read on every palette.
            Color32 chip = chipColour;
            foreach (var r in chips) AddRect(vh, r, chip);
        }

        // The numbers of the images (0 = z0), in the colour of their image, on a dark chip.
        void PlaceLabels() {
            if (Showing) OrbitMath.PickLabels(local, rectTransform.rect, labelSpacing, maxLabels, picked);
            else picked.Clear();
            chips.Clear();
            int last = count - 1;
            // The letters are drawn at their size on screen and scaled back, so they are sharp at every size of the view.
            int fontSize = Mathf.Max(1, Mathf.RoundToInt(labelSize * lastScale));
            float toLocal = labelSize / fontSize;
            for (int i = 0; i < picked.Count; i++) {
                var t = Label(i);
                int k = picked[i];
                string text = k.ToString();
                if (t.text != text) t.text = text;
                t.color = OrbitMath.StepColour(k, last);
                Vector2 at = local[k] + labelOffset;
                t.fontSize = fontSize;
                var rt = (RectTransform)t.transform;
                rt.anchoredPosition = at;
                rt.localScale = new Vector3(toLocal, toLocal, 1f);
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                float w = Mathf.Max(t.preferredWidth * toLocal, 0.55f * labelSize * text.Length);
                chips.Add(new Rect(at.x - 3f, at.y - 1f, w + 6f, labelSize + 3f));
            }
            for (int i = picked.Count; i < labels.Count; i++) {
                if (labels[i].gameObject.activeSelf) labels[i].gameObject.SetActive(false);
            }
            labelCount = picked.Count;
        }

        // Size of the view on screen against its design size (ResponsiveLayout scales the views).
        float ViewScale() {
            float root = canvas != null ? canvas.rootCanvas.transform.lossyScale.x : 0f;
            return root > 0f ? transform.lossyScale.x / root : 1f;
        }

        Text Label(int i) {
            while (labels.Count <= i) {
                var go = new GameObject("Orbit Label " + labels.Count, typeof(RectTransform));
                go.layer = gameObject.layer;
                var rt = (RectTransform)go.transform;
                rt.SetParent(transform, false);
                // Anchored at the local origin of the overlay: the anchored position is the local position.
                rt.anchorMin = rt.anchorMax = rectTransform.pivot;
                rt.pivot = Vector2.zero;
                rt.sizeDelta = new Vector2(40f, labelSize + 4f);
                var t = go.AddComponent<Text>();
                t.raycastTarget = false;
                t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                t.fontStyle = FontStyle.Bold;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.alignment = TextAnchor.LowerLeft;
                labels.Add(t);
            }
            return labels[i];
        }

        static void AddSegment(VertexHelper vh, Vector2 a, Vector2 b, float half, Color32 c) {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            Vector2 n = new Vector2(-d.y, d.x) / len * half;
            Vector2 t = d / len * half;   // round the ends a little: extend by the half width
            int i = vh.currentVertCount;
            vh.AddVert(a - t + n, c, Vector2.zero);
            vh.AddVert(b + t + n, c, Vector2.zero);
            vh.AddVert(b + t - n, c, Vector2.zero);
            vh.AddVert(a - t - n, c, Vector2.zero);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }

        static void AddRect(VertexHelper vh, Rect r, Color32 c) {
            int i = vh.currentVertCount;
            vh.AddVert(new Vector2(r.xMin, r.yMin), c, Vector2.zero);
            vh.AddVert(new Vector2(r.xMin, r.yMax), c, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, r.yMax), c, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, r.yMin), c, Vector2.zero);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }

        static void AddDisc(VertexHelper vh, Vector2 p, float r, Color32 c, int sides) {
            int centre = vh.currentVertCount;
            vh.AddVert(p, c, Vector2.zero);
            for (int k = 0; k < sides; k++) {
                float a = k * Mathf.PI * 2f / sides;
                vh.AddVert(p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, c, Vector2.zero);
            }
            for (int k = 0; k < sides; k++) {
                vh.AddTriangle(centre, centre + 1 + k, centre + 1 + (k + 1) % sides);
            }
        }
    }
}
