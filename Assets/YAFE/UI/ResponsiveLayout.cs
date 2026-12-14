using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YAFE.Input;

namespace YAFE.UI {

    // Places the fractal views of FractalsUIScene where the UI Toolkit shell asks (IViewHost). The shell draws every
    // control; since task E of [43] (2026-12-14) the uGUI interface (tab bar, options dock, help, welcome page) is
    // removed. The views, their renderers and the hidden parameter controls of the pages stay in the uGUI canvas:
    // the engine scripts read and write those controls, and the shell options bind to them (OptionsPanelBindings).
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

        // The parts of a 2D page that the shell replaces: the card headers and footers of the views (the hidden
        // parameter controls inside them stay alive) and the FPS label.
        static readonly string[] Hidden2D = { "Complex Number Mandelbrot", "Utilities Mandelbrot", "Complex Number Julia", "Utilities Julia", "FPS" };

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
            // Only on a page change and until the originals are ready (not every frame).
            if (page != YafePage.Welcome && (pageChanged || !IsPageReady(page))) EnsureOriginals(page);

            if (dirty || appliedVersion != rc.Version) Apply(rc);
        }

        // ---- originals ------------------------------------------------------------------------------------

        void EnsureOriginals(YafePage page) {
            var root = PageRect(page);
            if (root == null) return;
            bool changed = false;
            foreach (var path in OptionsPanelBindings.RequiredActive(page)) {
                var t = root.Find(path);
                if (t != null && !t.gameObject.activeSelf) { t.gameObject.SetActive(true); changed = true; }
            }
            foreach (var path in OptionsPanelBindings.HiddenOriginals(page)) {
                var t = root.Find(path);
                if (t != null) SetHidden(t.gameObject, true);
            }
            readyFrames.TryGetValue(page, out int n);
            readyFrames[page] = changed ? 0 : n + 1;
        }

        // True once the hidden parameter controls of the page are live: they register their listeners in Start, so
        // the options bind a few frames after the page became active.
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

        public void ToggleFullscreen() {
            Screen.fullScreen = !Screen.fullScreen;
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
                var fps = page3D.Find("FPS") as RectTransform;
                if (fps != null) SetHidden(fps.gameObject, true);
            }
        }

        void Layout2D(RectTransform page, YafePage id, float viewDesign) {
            foreach (var n in Hidden2D) {
                var t = page.Find(n) as RectTransform;
                if (t != null) SetHidden(t.gameObject, true);
            }
            Host.ViewRects(id, out Rect rm, out Rect rj);
            PlaceView(page, "Fractal Mandelbrot", rm, viewDesign);
            PlaceView(page, "Fractal Julia", rj, viewDesign);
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
