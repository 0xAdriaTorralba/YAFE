using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YAFE.Input;

namespace YAFE.UI {

    // Places the fractal views of FractalsUIScene where the UI Toolkit shell asks (IViewHost). The shell draws every
    // control; only the views and their renderers are in the uGUI canvas.
    // Each view is moved and scaled as a rigid block, so the code that reads its coordinates keeps working.
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public class ResponsiveLayout : MonoBehaviour {

        [Header("Scene references")]
        public RectTransform safeArea;
        public RectTransform pageArea;
        public RectTransform cpuPage, gpuPage, page3D;

        public static ResponsiveLayout Instance { get; private set; }

        // The page shown; Welcome when no fractal page is active (only for a short time at the start).
        public YafePage ActivePage { get; private set; } = YafePage.Welcome;
        public LayoutMode Mode { get { return ResponsiveCanvas.Instance != null ? ResponsiveCanvas.Instance.Mode : LayoutMode.Landscape; } }

        // The UI Toolkit shell tells where the views go.
        public interface IViewHost {
            // Cells of the Mandelbrot and Julia views of a 2D page, in canvas units with the origin at the bottom
            // left of the whole canvas (the screen, insets included). Each view fills its cell edge to edge with a
            // crop of its square (ViewCrop). A rect of width 0 collapses the view.
            void ViewRects(YafePage page, out Rect mandelbrot, out Rect julia);
            // Area the 3D viewer covers, in the same space.
            Rect ViewerArea();
        }

        // Setting or clearing the host lays the page out again. Without a host the views stay where they are.
        public static IViewHost Host {
            get { return host; }
            set {
                if (ReferenceEquals(host, value)) return;
                host = value;
                if (Instance != null) Instance.MarkDirty();
            }
        }
        static IViewHost host;

        // Design sizes of the elements this layout moves, saved before the first change.
        readonly Dictionary<RectTransform, Vector2> designSizes = new Dictionary<RectTransform, Vector2>();
        readonly Dictionary<YafePage, int> readyFrames = new Dictionary<YafePage, int>();
        int appliedVersion = -1;
        bool dirty = true;
        bool started;

        void Awake() {
            Instance = this;
        }

        void Start() {
            if (pageArea != null && pageArea.GetComponent<RectMask2D>() == null) pageArea.gameObject.AddComponent<RectMask2D>();
            // 2D GPU export cameras: keep them framed at any canvas scale.
            AuxiliaryCameraFit.AttachAll(gpuPage);
            OptionsPanelRegistry.Changed += OnRegistryChanged;
            started = true;
            dirty = true;
        }

        void OnDestroy() {
            OptionsPanelRegistry.Changed -= OnRegistryChanged;
            if (Instance == this) Instance = null;
        }

        void OnRegistryChanged(YafePage page) {
            readyFrames.Remove(page);
        }

        RectTransform PageRect(YafePage p) {
            switch (p) {
                case YafePage.Cpu2D: return cpuPage;
                case YafePage.Gpu2D: return gpuPage;
                case YafePage.Gpu3D: return page3D;
                default: return null;
            }
        }

        YafePage DetectActivePage() {
            if (cpuPage != null && cpuPage.gameObject.activeInHierarchy) return YafePage.Cpu2D;
            if (gpuPage != null && gpuPage.gameObject.activeInHierarchy) return YafePage.Gpu2D;
            if (page3D != null && page3D.gameObject.activeInHierarchy) return YafePage.Gpu3D;
            return YafePage.Welcome;
        }

        void LateUpdate() {
            if (!started) return;
            var rc = ResponsiveCanvas.Instance;
            if (rc == null) return;

            var page = DetectActivePage();
            bool pageChanged = page != ActivePage;
            if (pageChanged) {
                ActivePage = page;
                dirty = true;
            }
            if (page != YafePage.Welcome && !IsPageReady(page)) {
                readyFrames.TryGetValue(page, out int n);
                readyFrames[page] = n + 1;
            }

            if (dirty || appliedVersion != rc.Version) Apply(rc);
        }

        // True a few frames after the page opened for the first time: the page scripts fill their option models in Awake
        // and Start.
        public bool IsPageReady(YafePage page) {
            return readyFrames.TryGetValue(page, out int n) && n >= 3;
        }

        // ---- public actions ------------------------------------------------------------------------------

        public RectTransform GetPage(YafePage page) {
            return PageRect(page);
        }

        public void MarkDirty() {
            dirty = true;
        }

        public void ResetView() {
            var root = PageRect(ActivePage);
            if (root == null) return;
            switch (ActivePage) {
                case YafePage.Cpu2D: {
                    var ic = root.GetComponentInChildren<InterfaceController>();
                    if (ic != null) ic.ResetViews();
                    break;
                }
                case YafePage.Gpu2D: {
                    var ic = root.GetComponentInChildren<InterfaceControllerGPU>();
                    if (ic != null) ic.ResetViews();
                    break;
                }
                case YafePage.Gpu3D: {
                    var orbit = root.GetComponentInChildren<OrbitGestureInput>();
                    if (orbit != null) orbit.ResetCamera();
                    break;
                }
            }
        }

        // ---- layout --------------------------------------------------------------------------------------

        void Apply(ResponsiveCanvas rc) {
            dirty = false;
            appliedVersion = rc.Version;
            if (safeArea != null) {
                var fitter = safeArea.GetComponent<SafeAreaFitter>();
                if (fitter != null) fitter.Apply(true);
            }
            if (Host == null) return;

            // The views run under the insets, as the bars do on iOS: the page area reaches the edges of the canvas.
            if (pageArea != null) {
                pageArea.anchorMin = Vector2.zero;
                pageArea.anchorMax = Vector2.one;
                pageArea.pivot = new Vector2(0.5f, 0.5f);
                pageArea.localScale = Vector3.one;
                pageArea.offsetMin = Vector2.zero;
                pageArea.offsetMax = Vector2.zero;
                var parent = pageArea.parent as RectTransform;
                if (parent != null && parent != transform) {
                    var corners = new Vector3[4];
                    ((RectTransform)transform).GetWorldCorners(corners);
                    Vector2 min = parent.InverseTransformPoint(corners[0]);
                    Vector2 max = parent.InverseTransformPoint(corners[2]);
                    Rect pr = parent.rect;
                    pageArea.offsetMin = min - pr.min;
                    pageArea.offsetMax = max - pr.max;
                }
            }
            foreach (var p in new[] { cpuPage, gpuPage, page3D }) {
                if (p != null) Stretch(p);
            }
            if (cpuPage != null) Layout2D(cpuPage, YafePage.Cpu2D, 750f);
            if (gpuPage != null) Layout2D(gpuPage, YafePage.Gpu2D, 800f);
            if (page3D != null) {
                var viewer = page3D.Find("Mandelbulb Scene Viewer") as RectTransform;
                if (viewer != null) {
                    Vector2 design = DesignSize(viewer);
                    float aspect = design.y > 0f ? design.x / design.y : 16f / 9f;
                    Rect area = Host.ViewerArea();
                    Vector2 size = ResponsiveMath.CoverSize(area.size, aspect);
                    Place(viewer, new Rect(area.center - size * 0.5f, size));
                }
            }
        }

        void Layout2D(RectTransform page, YafePage id, float viewDesign) {
            Host.ViewRects(id, out Rect rm, out Rect rj);
            PlaceView(page, "Fractal Mandelbrot", rm, viewDesign);
            PlaceView(page, "Fractal Julia", rj, viewDesign);
            OrderViews(page.Find("Fractal Mandelbrot"), page.Find("Fractal Julia"), YAFE.UI.Toolkit.ShellLayout.InFront(rm, rj));
        }

        // The canvas draws the children of a page in their order, and the scene has the Julia view after the
        // Mandelbrot view. On a phone one view sits under the PiP frame, over the view that covers the screen: when
        // that is the Mandelbrot view, it takes the place of the Julia view (local issue 58: the Julia view covered
        // it). In every other case the two views have the order of the scene. Only these two children change
        // places; the others keep theirs.
        static void OrderViews(Transform mandelbrot, Transform julia, bool mandelbrotInFront) {
            if (mandelbrot == null || julia == null || mandelbrot.parent != julia.parent) return;
            int m = mandelbrot.GetSiblingIndex(), j = julia.GetSiblingIndex();
            if ((m > j) == mandelbrotInFront) return;
            Transform front = mandelbrotInFront ? mandelbrot : julia, back = mandelbrotInFront ? julia : mandelbrot;
            int first = Mathf.Min(m, j), last = Mathf.Max(m, j);
            front.SetSiblingIndex(last);    // the children between the two move one place down...
            back.SetSiblingIndex(first);    // ...and one place up again
        }

        void PlaceView(RectTransform page, string name, Rect r, float viewDesign) {
            var view = page.Find(name) as RectTransform;
            if (view == null) return;
            if (r.width < 1f || r.height < 1f) {
                // Hidden without deactivating: the renderer, its listeners and coroutines stay alive. Zero scale
                // (not alpha) because the fractal shaders do not read the UI vertex alpha.
                view.localScale = Vector3.zero;
                SetHidden(view.gameObject, true);
                return;
            }
            // Full bleed: the view covers the cell; it shows the crop of its square that falls in the cell.
            Rect crop = YAFE.UI.Toolkit.ShellLayout.CoverCrop(r, out Rect square);
            float k = square.width / viewDesign;
            view.anchorMin = Vector2.zero;
            view.anchorMax = Vector2.zero;
            view.pivot = new Vector2(0.5f, 0.5f);
            view.anchoredPosition = r.center;
            view.sizeDelta = new Vector2(viewDesign * crop.width, viewDesign * crop.height);
            view.localScale = new Vector3(k, k, 1f);
            ViewCrop.Set(view, crop);
            SetHidden(view.gameObject, false);
        }

        // ---- helpers -------------------------------------------------------------------------------------

        Vector2 DesignSize(RectTransform rt) {
            if (!designSizes.TryGetValue(rt, out var s)) {
                s = rt.sizeDelta;
                designSizes[rt] = s;
            }
            return s;
        }

        static void Stretch(RectTransform rt) {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;
        }

        // Places a RectTransform at a rect given in its parent's space (origin bottom left of the parent).
        static void Place(RectTransform rt, Rect r) {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = r.center;
            rt.sizeDelta = r.size;
            rt.localScale = Vector3.one;
        }

        // Hides an element without deactivating it: it stays alive, takes no pointer hits and no keyboard focus.
        public static void SetHidden(GameObject go, bool hidden) {
            if (go == null) return;
            var cg = go.GetComponent<CanvasGroup>();
            if (cg == null) {
                if (!hidden) return;
                cg = go.AddComponent<CanvasGroup>();
            }
            cg.alpha = hidden ? 0f : 1f;
            cg.blocksRaycasts = !hidden;
            cg.interactable = !hidden;
        }
    }
}
