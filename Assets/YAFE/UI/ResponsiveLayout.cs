using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YAFE.Input;

namespace YAFE.UI {

    // Lays out FractalsUIScene for the current screen: top tab bar, the four pages, and the options dock.
    // Landscape: fractal views side by side, options panel on the right. Portrait: views stacked, options as a
    // bottom sheet. The dock collapses to a toolbar, and focus mode hides every control around the views.
    // The scene keeps its original controls; existing groups (headers, utility bars, views) are moved and
    // scaled as rigid blocks so their internal layout and the code that reads their coordinates keep working.
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public partial class ResponsiveLayout : MonoBehaviour {

        [Header("Scene references (set by YAFE > Scene Tools > Apply Responsive UI)")]
        public RectTransform safeArea;
        public RectTransform tabBar;
        public RectTransform pageArea;
        public RectTransform welcomePage, cpuPage, gpuPage, page3D;
        public Sprite panelIcon;

        public static ResponsiveLayout Instance { get; private set; }

        public YafePage ActivePage { get; private set; } = YafePage.Welcome;
        public bool DockOpen { get; private set; }
        public bool Focus { get; private set; }
        public ControlDock Dock { get { return dock; } }
        public LayoutMode Mode { get { return ResponsiveCanvas.Instance != null ? ResponsiveCanvas.Instance.Mode : LayoutMode.Landscape; } }

        public struct Metrics {
            public float bar, handle, panelWidth, sheetFraction, logsHeight, logFont, gap, margin, rowHeight, font, padding, touch;
        }

        public Metrics Current { get; private set; }

        // The UI Toolkit shell ([43] phase 2b, behind ToolkitSwitch) draws every control itself. While a host is set,
        // this layout hides its own chrome (tab bar, dock, status bars, card headers) and only places the fractal
        // views where the host asks. The views, their renderers and the bound originals stay as they are.
        public interface IViewHost {
            // Cells of the Mandelbrot and Julia views of a 2D page, in canvas units with the origin at the bottom
            // left of the whole canvas (the screen, insets included). Each view fills its cell edge to edge with a
            // crop of its square (ViewCrop). A rect of width 0 collapses the view.
            void ViewRects(YafePage page, out Rect mandelbrot, out Rect julia);
            // Area the 3D viewer covers, in the same space.
            Rect ViewerArea();
        }

        // Setting or clearing the host lays the page out again. Without a host the views go back to the uGUI layout
        // and show their whole square again (crop restore, [43] M4.2).
        public static IViewHost Host {
            get { return host; }
            set {
                if (ReferenceEquals(host, value)) return;
                host = value;
                if (Instance != null) Instance.MarkDirty();
            }
        }
        static IViewHost host;
        bool hosted;   // the last Apply was hosted

        private UIStyle style;
        private ControlDock dock;
        private HelpOverlay help;
        private readonly OriginalState original = new OriginalState();
        private readonly HashSet<YafePage> builtPanels = new HashSet<YafePage>();
        private int appliedVersion = -1;
        private bool dirty = true;
        private bool started;
        private LayoutMode? lastMode;

        const string PrefDockOpen = "yafe.dock.open.";

        void Awake() {
            Instance = this;
        }

        void Start() {
            style = new UIStyle();
            style.CaptureFrom(transform);
            UIStyle.Shared = style;
            // panelIcon (the pixel-art sprite of the scene) is kept as a field; the rail draws line icons.
            if (style.uiSprite == null) style.uiSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/UISprite.psd");
            if (style.knobSprite == null) style.knobSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/Knob.psd");
            if (style.checkmarkSprite == null) style.checkmarkSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/Checkmark.psd");
            if (style.dropdownArrow == null) style.dropdownArrow = Resources.GetBuiltinResource<Sprite>("UI/Skin/DropdownArrow.psd");

            // Fill the unsafe insets (notch, home indicator, rounded corners) so they are not
            // left as the camera clear colour.
            if (safeArea != null && safeArea.parent == transform && transform.Find("Unsafe Area Background") == null) {
                var bg = UIFactory.CreateRect("Unsafe Area Background", transform);
                UIFactory.Stretch(bg);
                UIFactory.AddImage(bg, UIStyle.Surface, null, false);
                bg.SetSiblingIndex(safeArea.GetSiblingIndex());
            }

            Transform dockParent = safeArea != null ? safeArea : transform;
            dock = ControlDock.Create(dockParent, style);
            dock.PanelToggled += () => SetDockOpen(!DockOpen);
            dock.FocusToggled += () => SetFocus(!Focus);
            dock.ResetRequested += ResetView;
            dock.HelpRequested += ToggleHelp;
            dock.FullscreenRequested += ToggleFullscreen;
            dock.ShareArmed += () => { var v = ViewLinkController.Instance; if (v != null) v.BeginShare(); };
            dock.ShareRequested += () => { var v = ViewLinkController.Instance; if (v != null) v.FinishShare(); };
            dock.ExportRequested += () => RevealSection(OptionSection.Export);
            dock.ColourRequested += () => RevealSection(OptionSection.Colour);
            dock.BookmarksRequested += OpenBookmarks;
            help = HelpOverlay.Create(dockParent, style);
            BuildChrome(dockParent);
            SkinPages();

            if (pageArea != null && pageArea.GetComponent<RectMask2D>() == null) pageArea.gameObject.AddComponent<RectMask2D>();
            // 2D GPU export cameras: keep them framed at any canvas scale.
            AuxiliaryCameraFit.AttachAll(gpuPage);
            OptionsPanelRegistry.Changed += page => builtPanels.Remove(page);
            YAFE.Input.FractalGestureInput.SeedPicked += OnSeedPicked;
            started = true;
            dirty = true;
        }

        void OnDestroy() {
            YAFE.Input.FractalGestureInput.SeedPicked -= OnSeedPicked;
            if (Instance == this) Instance = null;
        }

        RectTransform PageRect(YafePage p) {
            switch (p) {
                case YafePage.Cpu2D: return cpuPage;
                case YafePage.Gpu2D: return gpuPage;
                case YafePage.Gpu3D: return page3D;
                default: return welcomePage;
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

            if (lastMode != rc.Mode) {
                lastMode = rc.Mode;
                // Default: panel open on large landscape screens, closed on phones and portrait.
                bool def = rc.Mode == LayoutMode.Landscape;
                DockOpen = PlayerPrefs.GetInt(PrefDockOpen + rc.Mode, def ? 1 : 0) == 1;
                dirty = true;
            }

            var page = DetectActivePage();
            bool pageChanged = page != ActivePage;
            if (pageChanged) {
                ActivePage = page;
                dirty = true;
                if (help != null && help.IsOpen) help.Hide();
            }

            if (page != YafePage.Welcome) {
                // Only on a page change and until the panel is built (not every frame).
                if (pageChanged || !builtPanels.Contains(page)) EnsureOriginals(page);
                if (!builtPanels.Contains(page) && OriginalsReady(page)) {
                    var panel = dock.PanelFor(page);
                    panel.Build(OptionsPanelBindings.Build(page, PageRect(page)));
                    builtPanels.Add(page);
                    dirty = true;
                }
            }

            if (dirty || appliedVersion != rc.Version) Apply(rc);
            ApplyPendingReveal();
            HandleKeys();
            UpdateReadouts();
            if (dock != null && Screen.fullScreen != fullscreenShown) {
                fullscreenShown = Screen.fullScreen;
                dock.SetFullscreenShown(fullscreenShown);
            }
        }

        private bool fullscreenShown;

        // ---- originals ------------------------------------------------------------------------------------

        private readonly Dictionary<YafePage, int> readyFrames = new Dictionary<YafePage, int>();

        void EnsureOriginals(YafePage page) {
            var root = PageRect(page);
            bool changed = false;
            foreach (var path in OptionsPanelBindings.RequiredActive(page)) {
                var t = root.Find(path);
                if (t != null && !t.gameObject.activeSelf) { t.gameObject.SetActive(true); changed = true; }
            }
            foreach (var path in OptionsPanelBindings.HiddenOriginals(page)) {
                var t = root.Find(path);
                if (t != null) UIFactory.SetHidden(t.gameObject, true);
            }
            readyFrames.TryGetValue(page, out int n);
            readyFrames[page] = changed ? 0 : n + 1;
        }

        // The original listeners register in Start, so wait a few frames after activation before binding.
        bool OriginalsReady(YafePage page) {
            return readyFrames.TryGetValue(page, out int n) && n >= 3;
        }

        // ---- public actions ------------------------------------------------------------------------------

        public void SetDockOpen(bool open) {
            DockOpen = open;
            if (open && Focus) Focus = false;
            var rc = ResponsiveCanvas.Instance;
            if (rc != null) {
                PlayerPrefs.SetInt(PrefDockOpen + rc.Mode, open ? 1 : 0);
                PlayerPrefs.Save();
            }
            dirty = true;
        }

        public void SetFocus(bool focus) {
            Focus = focus;
            if (focus) DockOpen = false;
            dirty = true;
        }

        public bool HelpOpen { get { return help != null && help.IsOpen; } }

        public void ToggleHelp() {
            // The UI Toolkit shell has its own help ([43] M4): the uGUI overlay does not open while the shell is on.
            var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
            if (shell != null) { shell.ToggleHelp(); return; }
            var rc = ResponsiveCanvas.Instance;
            if (help == null || rc == null) return;
            if (help.IsOpen) { help.Hide(); return; }
            Rect safe = SafeAreaFitter.SafeRectUnits(rc);
            help.Show(ActivePage, rc.IsTouch, Current.font, safe.size);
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

        // App shortcuts (Shortcuts.Table): ResponsiveLayoutChrome.HandleShortcuts.
        void HandleKeys() {
            if (Host != null) return;   // the UI Toolkit shell has its own keys
            HandleShortcuts();
        }

        static bool InputFieldFocused() {
            var es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            var f = es.currentSelectedGameObject.GetComponent<TMP_InputField>();
            return f != null && f.isFocused;
        }

        // ---- layout --------------------------------------------------------------------------------------

        // Sizes from the type, spacing and touch tokens (DESIGN.md), in canvas units: pt = rc.Units(1).
        Metrics ComputeMetrics(ResponsiveCanvas rc, Vector2 safeSize) {
            var m = new Metrics();
            float pt = rc.Units(1f);
            PointUnits = pt;
            bool touch = rc.IsTouch;
            m.touch = rc.MinTouchUnits;
            m.font = Mathf.Round(Mathf.Max(16f * pt, rc.Units(ResponsiveMath.MinTextPoints + 2f)));
            m.logFont = Mathf.Round(Mathf.Max(13f * pt, rc.Units(ResponsiveMath.MinTextPoints)));
            float rail = Mathf.Round(Mathf.Max(48f * pt, touch ? m.touch + 12f * pt : 0f));
            switch (rc.Mode) {
                case LayoutMode.Portrait:
                    m.bar = Mathf.Round(Mathf.Max(48f * pt, m.touch));
                    m.handle = Mathf.Round(Mathf.Max(56f * pt, m.touch + 12f * pt));
                    m.sheetFraction = 0.45f;   // as before: the view keeps the larger part (the fractal is the hero)
                    m.logsHeight = Mathf.Round(28f * pt);
                    m.margin = Mathf.Round(UIStyle.Space2 * pt);
                    m.gap = Mathf.Round(UIStyle.Space2 * pt);
                    break;
                case LayoutMode.CompactLandscape:
                    m.bar = Mathf.Round(Mathf.Max(40f * pt, m.touch));
                    m.handle = rail;
                    m.logsHeight = Mathf.Round(28f * pt);
                    m.margin = Mathf.Round(UIStyle.Space2 * pt);
                    m.gap = Mathf.Round(UIStyle.Space4 * pt);
                    break;
                default:
                    m.bar = Mathf.Round(Mathf.Max(44f * pt, m.touch));
                    m.handle = rail;
                    m.logsHeight = Mathf.Round(32f * pt);
                    m.margin = Mathf.Round(UIStyle.Space4 * pt);
                    m.gap = Mathf.Round(UIStyle.Space6 * pt);
                    break;
            }
            // The dock width includes the rail.
            m.panelWidth = Mathf.Round(Mathf.Min(320f * pt, safeSize.x * 0.42f)) + m.handle;
            m.rowHeight = Mathf.Round(Mathf.Max(touch ? 52f * pt : 40f * pt, m.touch, m.font * 1.75f));
            m.padding = Mathf.Round(UIStyle.Space4 * pt);
            return m;
        }

        // True once the options panel of the page is bound to the original controls (their listeners are live).
        public bool IsPageReady(YafePage page) {
            return builtPanels.Contains(page);
        }

        public RectTransform GetPage(YafePage page) {
            return PageRect(page);
        }

        public void MarkDirty() {
            dirty = true;
        }

        void Apply(ResponsiveCanvas rc) {
            dirty = false;
            appliedVersion = rc.Version;
            Rect safe = SafeAreaFitter.SafeRectUnits(rc);
            var m = ComputeMetrics(rc, safe.size);
            Current = m;
            var mode = rc.Mode;

            if (safeArea != null) {
                var fitter = safeArea.GetComponent<SafeAreaFitter>();
                if (fitter != null) fitter.Apply(true);
            }
            if (Host != null) {
                hosted = true;
                ApplyHosted(rc, m);
                return;
            }
            if (hosted) {
                hosted = false;
                LeaveHosted();
            }

            bool dockVisible = ActivePage != YafePage.Welcome;
            // Focus mode: the fractal only, and one button that brings the controls back (Esc and U too).
            bool bare = Focus && dockVisible;
            float bar = bare ? 0f : m.bar;
            LayoutTabBar(safe.size.x, m, rc);
            if (tabBar != null) UIFactory.SetHidden(tabBar.gameObject, bare);

            Vector2 pageSize = new Vector2(safe.width, safe.height - bar);
            if (pageArea != null) {
                original.Save(pageArea);
                pageArea.anchorMin = Vector2.zero;
                pageArea.anchorMax = Vector2.one;
                pageArea.pivot = new Vector2(0.5f, 0.5f);
                pageArea.offsetMin = Vector2.zero;
                pageArea.offsetMax = new Vector2(0f, -bar);
                pageArea.localScale = Vector3.one;
            }
            foreach (var p in new[] { welcomePage, cpuPage, gpuPage, page3D }) {
                if (p == null) continue;
                original.Save(p);
                UIFactory.Stretch(p);
            }

            bool open = DockOpen && !Focus && dockVisible;
            var regions = ResponsiveMath.SplitPage(pageSize, mode, open, !bare, m.handle, m.panelWidth, m.sheetFraction,
                                                   bare ? 0f : m.logsHeight);

            LayoutWelcome(pageSize, m, rc);
            if (cpuPage != null) Layout2D(cpuPage, true, pageSize, mode, m, open);
            if (gpuPage != null) Layout2D(gpuPage, false, pageSize, mode, m, open);
            if (page3D != null) Layout3D(page3D, pageSize, mode, m, open);

            if (dock != null) {
                dock.Root.gameObject.SetActive(dockVisible && !bare);
                dock.Root.SetSiblingIndex(pageArea != null ? pageArea.GetSiblingIndex() + 1 : dock.Root.GetSiblingIndex());
                if (dockVisible && !bare) {
                    dock.Show(ActivePage);
                    dock.PointUnits = PointUnits;
                    dock.TouchUnits = m.touch;
                    dock.SmallFont = m.logFont;
                    bool showReset = true;   // also with a mouse: the R key works only with the pointer over a view
                    bool showFullscreen = !Application.isMobilePlatform;
                    dock.Layout(regions.dock, mode, open, Focus, m.handle, m.font, m.rowHeight, m.padding, showReset, showFullscreen);
                    if (dock.TryGetPanel(ActivePage, out var panel) && builtPanels.Contains(ActivePage)) {
                        dock.ColourButton.interactable = panel.HasSection(OptionSection.Colour);
                        dock.ExportButton.interactable = panel.HasSection(OptionSection.Export);
                    }
                }
            }
            LayoutChrome(safe, m, rc);
        }

        // ---- hosted by the UI Toolkit shell ----------------------------------------------------------------

        // The host is gone (the shell was removed at runtime): every 2D view shows its whole square again and the
        // controls the hosted layout hid come back. The layout below places them as before the host.
        void LeaveHosted() {
            foreach (var page in new[] { cpuPage, gpuPage }) {
                if (page == null) continue;
                foreach (var n in new[] { "Fractal Mandelbrot", "Fractal Julia" }) {
                    var view = page.Find(n) as RectTransform;
                    if (view == null) continue;
                    ViewCrop.Set(view, ViewCrop.Full);
                    original.Restore(view);
                }
                foreach (var n in new[] { "Complex Number Mandelbrot", "Utilities Mandelbrot", "Complex Number Julia", "Utilities Julia", "Logs" }) {
                    var t = page.Find(n) as RectTransform;
                    if (t != null) original.Restore(t);
                }
            }
            if (page3D != null) {
                var viewer = page3D.Find("Mandelbulb Scene Viewer") as RectTransform;
                if (viewer != null) original.Restore(viewer);
            }
            if (tabBar != null) UIFactory.SetHidden(tabBar.gameObject, false);
        }

        void ApplyHosted(ResponsiveCanvas rc, Metrics m) {
            if (tabBar != null) UIFactory.SetHidden(tabBar.gameObject, true);
            if (dock != null) dock.Root.gameObject.SetActive(false);
            if (help != null && help.IsOpen) help.Hide();
            if (wordmark != null) wordmark.gameObject.SetActive(false);
            if (showControls != null) showControls.gameObject.SetActive(false);
            if (chip3D != null) chip3D.gameObject.SetActive(false);

            // The views run under the insets, as the bars do on iOS: the page area reaches the edges of the canvas.
            Vector2 canvas = rc.CanvasSize;
            if (pageArea != null) {
                original.Save(pageArea);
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
            foreach (var p in new[] { welcomePage, cpuPage, gpuPage, page3D }) {
                if (p == null) continue;
                original.Save(p);
                UIFactory.Stretch(p);
            }
            LayoutWelcome(canvas, m, rc);
            if (cpuPage != null) LayoutHosted2D(cpuPage, YafePage.Cpu2D, 750f);
            if (gpuPage != null) LayoutHosted2D(gpuPage, YafePage.Gpu2D, 800f);
            if (page3D != null) {
                var viewer = page3D.Find("Mandelbulb Scene Viewer") as RectTransform;
                if (viewer != null) {
                    original.Save(viewer);
                    Vector2 design = original.SizeOf(viewer);
                    float aspect = design.y > 0f ? design.x / design.y : 16f / 9f;
                    Rect area = Host.ViewerArea();
                    Vector2 size = ResponsiveMath.CoverSize(area.size, aspect);
                    UIFactory.Place(viewer, new Rect(area.center - size * 0.5f, size));
                }
                var fps = page3D.Find("FPS") as RectTransform;
                if (fps != null) UIFactory.SetHidden(fps.gameObject, true);
            }
        }

        void LayoutHosted2D(RectTransform page, YafePage id, float viewDesign) {
            foreach (var n in new[] { "Complex Number Mandelbrot", "Utilities Mandelbrot", "Complex Number Julia", "Utilities Julia", "Logs", "FPS" }) {
                var t = page.Find(n) as RectTransform;
                if (t != null) UIFactory.SetHidden(t.gameObject, true);
            }
            if (viewSwitches.TryGetValue(page, out var sw) && sw != null) UIFactory.SetHidden(sw.gameObject, true);
            Host.ViewRects(id, out Rect rm, out Rect rj);
            PlaceHostedView(page, "Fractal Mandelbrot", rm, viewDesign);
            PlaceHostedView(page, "Fractal Julia", rj, viewDesign);
        }

        void PlaceHostedView(RectTransform page, string name, Rect r, float viewDesign) {
            var view = page.Find(name) as RectTransform;
            if (view == null) return;
            original.Save(view);
            if (r.width < 1f || r.height < 1f) {
                view.localScale = Vector3.zero;
                UIFactory.SetHidden(view.gameObject, true);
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
            UIFactory.SetHidden(view.gameObject, false);
        }

        // Text tabs after the wordmark; an Accent line under the tab of the page shown. The pixel-art icons of the
        // scene are hidden (the tabs keep their buttons and the TabGroupMain colours: Surface, HoverFill on hover).
        void LayoutTabBar(float width, Metrics m, ResponsiveCanvas rc) {
            if (tabBar == null) return;
            original.Save(tabBar);
            tabBar.anchorMin = new Vector2(0f, 1f);
            tabBar.anchorMax = new Vector2(1f, 1f);
            tabBar.pivot = new Vector2(0.5f, 1f);
            tabBar.anchoredPosition = Vector2.zero;
            tabBar.sizeDelta = new Vector2(0f, m.bar);
            tabBar.localScale = Vector3.one;
            int n = tabBar.childCount;
            if (n == 0) return;
            float pt = PointUnits;
            bool wide = WordmarkShown(width);
            float left = wide ? WordmarkWidth(m) : 0f;
            float avail = Mathf.Max(1f, width - left);
            float w = wide ? Mathf.Min(avail / n, Mathf.Round(184f * pt)) : avail / n;
            int selected = (int)ActivePage - 1;   // tabs 1..3: Cpu2D, Gpu2D, Gpu3D
            float inset = Mathf.Round(UIStyle.Space3 * pt);
            for (int i = 0; i < n; i++) {
                var tab = tabBar.GetChild(i) as RectTransform;
                if (tab == null) continue;
                original.Save(tab);
                UIFactory.Place(tab, new Rect(left + i * w, 0f, w, m.bar));
                bool on = i == selected;
                TextMeshProUGUI title = null;
                for (int c = 0; c < tab.childCount; c++) {
                    var child = tab.GetChild(c) as RectTransform;
                    if (child == null || child.name == "Selected Indicator" || child.name == "Focus Ring") continue;
                    var t = child.GetComponent<TextMeshProUGUI>();
                    if (t != null) title = t;
                    else if (child.GetComponent<Image>() != null) { original.Save(child); UIFactory.SetHidden(child.gameObject, true); }
                }
                var line = tab.Find("Selected Indicator") as RectTransform;
                if (line == null) {
                    line = UIFactory.CreateRect("Selected Indicator", tab);
                    UIFactory.AddImage(line, UIStyle.Accent, null, false);
                }
                line.anchorMin = new Vector2(0f, 0f);
                line.anchorMax = new Vector2(1f, 0f);
                line.pivot = new Vector2(0.5f, 0f);
                line.offsetMin = new Vector2(inset, 0f);
                line.offsetMax = new Vector2(-inset, Mathf.Max(2f, Mathf.Round(3f * pt)));
                line.localScale = Vector3.one;
                line.gameObject.SetActive(on);
                if (title != null) {
                    original.Save(title);
                    var trt = title.rectTransform;
                    trt.anchorMin = Vector2.zero;
                    trt.anchorMax = Vector2.one;
                    trt.pivot = new Vector2(0.5f, 0.5f);
                    trt.offsetMin = new Vector2(Mathf.Round(UIStyle.Space2 * pt), 0f);
                    trt.offsetMax = new Vector2(-Mathf.Round(UIStyle.Space2 * pt), 0f);
                    trt.localScale = Vector3.one;
                    UIStyle.Type(title, style, m.font, on ? UIStyle.TextPrimary : UIStyle.TextSecondary, on);
                    title.alignment = TextAlignmentOptions.Center;
                    title.textWrappingMode = TextWrappingModes.NoWrap;
                    title.overflowMode = TextOverflowModes.Ellipsis;
                    string full = original.TextOf(title);
                    float room = w - 2f * Mathf.Round(UIStyle.Space2 * pt);
                    title.text = title.GetPreferredValues(full).x <= room ? full : full.Replace("Fractals ", "");
                }
            }
        }

        // ---- 2D pages ------------------------------------------------------------------------------------

        void Layout2D(RectTransform page, bool cpu, Vector2 pageSize, LayoutMode mode, Metrics m, bool open) {
            var regions = ResponsiveMath.SplitPage(pageSize, mode, open, !Focus, m.handle, m.panelWidth, m.sheetFraction,
                                                   Focus ? 0f : m.logsHeight);
            LayoutLogs(page, regions.logs, m);

            Rect area = regions.views;
            area = new Rect(area.xMin + m.margin, area.yMin + m.margin * 0.5f, area.width - 2f * m.margin, area.height - m.margin);
            float viewDesign = cpu ? 750f : 800f;
            var viewSwitch = SwitchFor(page, cpu);
            if (ViewSwitch.UsesSingleView(mode)) {
                // Portrait: one view at a time at the full width, chosen with the segmented control.
                Rect cell = area;
                if (!Focus) {
                    // Each segment is inset inside the track, so the track adds the inset to stay >= 44 pt.
                    float minTrack = m.touch + 2f * ViewSegmentedControl.Inset;
                    float controlHeight = Mathf.Max(minTrack, m.font * 1.9f);
                    ViewSwitch.SplitSingle(area, controlHeight, minTrack, 560f, m.gap, out Rect control, out cell);
                    viewSwitch.Layout(control, m.font);
                }
                UIFactory.SetHidden(viewSwitch.gameObject, Focus);
                ViewSwitch.Visible(mode, viewSwitch.Choice, out bool showM, out bool showJ);
                PlaceCard(page, "Complex Number Mandelbrot", "Fractal Mandelbrot", "Utilities Mandelbrot", cell, viewDesign);
                PlaceCard(page, "Complex Number Julia", "Fractal Julia", "Utilities Julia", cell, viewDesign);
                if (!showM) CollapseCard(page, "Complex Number Mandelbrot", "Fractal Mandelbrot", "Utilities Mandelbrot");
                if (!showJ) CollapseCard(page, "Complex Number Julia", "Fractal Julia", "Utilities Julia");
            } else {
                UIFactory.SetHidden(viewSwitch.gameObject, true);
                ResponsiveMath.SplitViews(area, true, m.gap, out Rect a, out Rect b);
                PlaceCard(page, "Complex Number Mandelbrot", "Fractal Mandelbrot", "Utilities Mandelbrot", a, viewDesign);
                PlaceCard(page, "Complex Number Julia", "Fractal Julia", "Utilities Julia", b, viewDesign);
            }

            // The FPS label stays hidden: the status readout shows the frame rate (UpdateReadouts).
            var fps = page.Find("FPS") as RectTransform;
            if (fps != null) UIFactory.SetHidden(fps.gameObject, true);
        }

        // ---- portrait view switch ----

        private readonly Dictionary<RectTransform, ViewSegmentedControl> viewSwitches = new Dictionary<RectTransform, ViewSegmentedControl>();

        ViewSegmentedControl SwitchFor(RectTransform page, bool cpu) {
            if (viewSwitches.TryGetValue(page, out var c) && c != null) return c;
            c = ViewSegmentedControl.Create(page, style, cpu);
            c.transform.SetAsLastSibling();
            c.Changed += _ => dirty = true;
            viewSwitches[page] = c;
            return c;
        }

        public ViewSegmentedControl ViewSwitchFor(YafePage page) {
            var root = PageRect(page);
            return root != null && viewSwitches.TryGetValue(root, out var c) ? c : null;
        }

        // Hides a card without deactivating it: the renderer, its listeners and coroutines stay alive.
        // Zero scale (not alpha) because the fractal shaders do not read the UI vertex alpha. The card also stops
        // taking pointer hits and keyboard focus (uGUI navigation, the Tab cycle of the text fields).
        void CollapseCard(RectTransform page, string headerName, string viewName, string footerName) {
            foreach (var name in new[] { headerName, viewName, footerName }) {
                var t = page.Find(name) as RectTransform;
                if (t == null) continue;
                t.localScale = Vector3.zero;
                UIFactory.SetHidden(t.gameObject, true);
            }
        }

        void OnSeedPicked(YAFE.Input.FractalGestureInput source) {
            var rc = ResponsiveCanvas.Instance;
            if (rc == null || source == null) return;
            foreach (var kv in viewSwitches) {
                if (kv.Value == null || !source.transform.IsChildOf(kv.Key)) continue;
                if (ViewSwitch.HighlightJuliaAfterSeedPick(rc.Mode, kv.Value.Choice)) kv.Value.PulseJulia();
                var next = ViewSwitch.AfterSeedPick(kv.Value.Choice);
                if (next != kv.Value.Choice) kv.Value.Select(next, true);
            }
        }

        void PlaceText(RectTransform rt, Rect r, float size) {
            original.Save(rt);
            UIFactory.Place(rt, r);
            var t = rt.GetComponent<TextMeshProUGUI>();
            if (t != null) {
                original.Save(t);
                t.enableAutoSizing = true;
                t.fontSizeMax = size;
                t.fontSizeMin = Mathf.Max(10f, size * 0.6f);
                t.alignment = TextAlignmentOptions.MidlineRight;
                t.textWrappingMode = TextWrappingModes.NoWrap;
            }
        }

        void PlaceCard(RectTransform page, string headerName, string viewName, string footerName, Rect cell, float viewDesign) {
            var header = page.Find(headerName) as RectTransform;
            var view = page.Find(viewName) as RectTransform;
            var footer = page.Find(footerName) as RectTransform;
            if (view == null) return;
            Vector2 hd = header != null ? original.SizeOf(header) : new Vector2(750f, 66f);
            Vector2 fd = footer != null ? original.SizeOf(footer) : new Vector2(750f, 0f);
            bool chrome = !Focus;
            var fit = ResponsiveMath.FitCard(cell, 750f, hd.y, viewDesign, fd.y, 6f, 0.5f, 1f, chrome, 0.3f);
            if (header != null) {
                original.Save(header);
                UIFactory.Place(header, fit.header.height > 0f ? fit.header : new Rect(fit.view.xMin, fit.view.yMax, 750f * fit.chromeScale, hd.y * fit.chromeScale), hd);
                UIFactory.SetHidden(header.gameObject, !chrome);
            }
            original.Save(view);
            // Always placed, also while a gesture preview is held: the preview is a child of the view and
            // follows it, and a view collapsed by the portrait switch must come back at once.
            UIFactory.Place(view, fit.view, new Vector2(viewDesign, viewDesign));
            UIFactory.SetHidden(view.gameObject, false);
            if (footer != null) {
                original.Save(footer);
                UIFactory.Place(footer, fit.footer.height > 0f ? fit.footer : new Rect(fit.view.xMin, fit.view.yMin - fd.y * fit.chromeScale, 750f * fit.chromeScale, fd.y * fit.chromeScale), fd);
                UIFactory.SetHidden(footer.gameObject, !chrome);
            }
        }

        // The "Logs" strip of the scene is the status bar: the newest message on the left, the readout on the right.
        // The original icon and text lines stay alive (LogsController writes them) but are hidden.
        void LayoutLogs(RectTransform page, Rect r, Metrics m) {
            var logs = page.Find("Logs") as RectTransform;
            if (logs == null) return;
            original.Save(logs);
            bool show = r.height >= 1f;
            UIFactory.Place(logs, show ? r : new Rect(r.xMin, r.yMin, Mathf.Max(1f, r.width), 1f));
            UIFactory.SetHidden(logs.gameObject, !show);
            if (logs.GetComponent<RectMask2D>() == null) logs.gameObject.AddComponent<RectMask2D>();
            var img = logs.Find("Image Logs") as RectTransform;
            if (img != null) UIFactory.SetHidden(img.gameObject, true);
            var text = logs.Find("Text Logs") as RectTransform;
            if (text != null) {
                original.Save(text);
                UIFactory.Stretch(text);
                UIFactory.SetHidden(text.gameObject, true);
            }
            PlaceStatusBar(page, r, m);
        }

        // ---- 3D page -------------------------------------------------------------------------------------

        void Layout3D(RectTransform page, Vector2 pageSize, LayoutMode mode, Metrics m, bool open) {
            var regions = ResponsiveMath.SplitPage(pageSize, mode, open, !Focus, m.handle, m.panelWidth, m.sheetFraction, 0f);
            var viewer = page.Find("Mandelbulb Scene Viewer") as RectTransform;
            if (viewer != null) {
                original.Save(viewer);
                Vector2 design = original.SizeOf(viewer);
                float aspect = design.y > 0f ? design.x / design.y : 16f / 9f;
                Vector2 size = ResponsiveMath.CoverSize(regions.views.size, aspect);
                UIFactory.Place(viewer, new Rect(regions.views.center - size * 0.5f, size));
            }
            // The FPS label stays hidden; a readout chip in the lower left corner of the view shows the frame rate.
            var fps = page.Find("FPS") as RectTransform;
            if (fps != null) UIFactory.SetHidden(fps.gameObject, true);
            PlaceChip3D(regions.views, m);
        }

        // ---- welcome page --------------------------------------------------------------------------------

        void LayoutWelcome(Vector2 P, Metrics m, ResponsiveCanvas rc) {
            if (welcomePage == null) return;
            var page = welcomePage;
            var title = page.Find("Welcome Text") as RectTransform;
            var info = page.Find("Info about App") as RectTransform;
            var tabs = page.Find("Tab Area") as RectTransform;
            var about = page.Find("About Button") as RectTransform;
            var dialog = page.Find("Dialog Box") as RectTransform;
            var panels = new List<RectTransform>();
            foreach (var n in new[] { "2D Fractals CPU Information", "2D Fractals GPU Information", "3D Fractals GPU Information" }) {
                var p = page.Find(n) as RectTransform;
                if (p != null) panels.Add(p);
            }

            // Landscape canvases are at least 1920x1200 units, so the original composition fits: restore it.
            if (rc.Mode == LayoutMode.Landscape) {
                original.RestoreTree(page);
                return;
            }

            float margin = 24f;
            float bodyText = Mathf.Max(22f, rc.Units(ResponsiveMath.MinTextPoints));
            float aboutSize = Mathf.Max(96f, m.touch * 1.4f);
            bool portrait = rc.Mode == LayoutMode.Portrait;
            float y = P.y - margin;

            if (title != null) {
                float th = portrait ? 210f : 96f;
                float tw = portrait ? P.x - 2f * margin : P.x - 3f * margin - aboutSize;
                original.Save(title);
                UIFactory.Place(title, new Rect(margin, y - th, tw, th));
                var t = title.GetComponent<TextMeshProUGUI>();
                if (t != null) {
                    original.Save(t);
                    t.textWrappingMode = portrait ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                    t.enableAutoSizing = true;
                    t.fontSizeMax = portrait ? 90f : 64f;
                    t.fontSizeMin = Mathf.Min(t.fontSizeMax, Mathf.Max(28f, bodyText));
                    t.alignment = TextAlignmentOptions.Center;
                }
                y -= th + 8f;
            }

            if (info != null) {
                float ih = portrait ? 120f : 64f;
                original.Save(info);
                UIFactory.Place(info, new Rect(margin, y - ih, P.x - 2f * margin, ih));
                var img = info.Find("Info Image") as RectTransform;
                float icon = Mathf.Min(ih - 16f, 80f);
                if (img != null) {
                    original.Save(img);
                    img.anchorMin = img.anchorMax = new Vector2(0f, 0.5f);
                    img.pivot = new Vector2(0f, 0.5f);
                    img.sizeDelta = new Vector2(icon, icon);
                    img.anchoredPosition = Vector2.zero;
                    img.localScale = Vector3.one;
                }
                var txt = info.Find("Info Text") as RectTransform;
                if (txt != null) {
                    original.Save(txt);
                    txt.anchorMin = Vector2.zero;
                    txt.anchorMax = Vector2.one;
                    txt.pivot = new Vector2(0.5f, 0.5f);
                    txt.offsetMin = new Vector2(icon + 20f, 0f);
                    txt.offsetMax = Vector2.zero;
                    txt.localScale = Vector3.one;
                    var t = txt.GetComponent<TextMeshProUGUI>();
                    if (t != null) {
                        original.Save(t);
                        t.textWrappingMode = TextWrappingModes.Normal;
                        t.enableAutoSizing = true;
                        t.fontSizeMax = 38f;
                        t.fontSizeMin = Mathf.Min(38f, bodyText);
                        t.alignment = TextAlignmentOptions.MidlineLeft;
                    }
                }
                y -= ih + 16f;
            }

            Rect panelArea;
            if (portrait) {
                // Tab buttons in one row, the selected information panel below, About at the bottom right.
                float gap = 12f;
                float tabW = (P.x - 2f * margin - 2f * gap) / 3f;
                float k = Mathf.Min(1f, tabW / 325f);
                float tabH = 145f * k;
                if (tabs != null) {
                    original.Save(tabs);
                    UIFactory.Place(tabs, new Rect(margin, y - tabH, P.x - 2f * margin, tabH));
                    UIFactory.SetHidden(tabs.gameObject, false);
                    for (int i = 0; i < tabs.childCount; i++) {
                        var tab = tabs.GetChild(i) as RectTransform;
                        original.Save(tab);
                        UIFactory.Place(tab, new Rect(i * (tabW + gap), 0f, tabW, tabH), new Vector2(325f, 145f));
                    }
                }
                y -= tabH + 16f;
                if (about != null) {
                    original.Save(about);
                    UIFactory.Place(about, new Rect(P.x - margin - aboutSize, margin, aboutSize, aboutSize), original.SizeOf(about));
                }
                panelArea = Rect.MinMaxRect(margin, margin + aboutSize + 12f, P.x - margin, y);
            } else {
                // Compact landscape: tab buttons in a column on the left, information panel on the right.
                float avail = y - margin;
                float k = Mathf.Min(1f, (P.x * 0.24f) / 325f, (avail - 24f) / (3f * 145f));
                float tabW = 325f * k, tabH = 145f * k, gap = 12f;
                if (tabs != null) {
                    original.Save(tabs);
                    UIFactory.Place(tabs, new Rect(margin, y - (3f * tabH + 2f * gap), tabW, 3f * tabH + 2f * gap));
                    for (int i = 0; i < tabs.childCount; i++) {
                        var tab = tabs.GetChild(i) as RectTransform;
                        original.Save(tab);
                        float ty = (tabs.childCount - 1 - i) * (tabH + gap);
                        UIFactory.Place(tab, new Rect(0f, ty, tabW, tabH), new Vector2(325f, 145f));
                    }
                }
                if (about != null) {
                    original.Save(about);
                    UIFactory.Place(about, new Rect(P.x - margin - aboutSize, P.y - margin - aboutSize, aboutSize, aboutSize), original.SizeOf(about));
                }
                panelArea = Rect.MinMaxRect(margin + tabW + 24f, margin, P.x - margin, y);
            }

            foreach (var p in panels) {
                original.Save(p);
                UIFactory.Place(p, panelArea);
                var bg = p.Find("Background") as RectTransform;
                if (bg != null) { original.Save(bg); UIFactory.Stretch(bg); }
                var connector = p.Find("Connector") as RectTransform;
                if (connector != null) { original.Save(connector); UIFactory.SetHidden(connector.gameObject, true); }
                var txt = p.Find("Text") as RectTransform;
                if (txt != null) {
                    original.Save(txt);
                    UIFactory.Stretch(txt, 24f, 20f, 24f, 20f);
                    var t = txt.GetComponent<TextMeshProUGUI>();
                    if (t != null) {
                        original.Save(t);
                        t.textWrappingMode = TextWrappingModes.Normal;
                        t.enableAutoSizing = true;
                        t.fontSizeMax = 31f;
                        t.fontSizeMin = Mathf.Min(31f, bodyText);
                        t.overflowMode = TextOverflowModes.Ellipsis;
                    }
                }
            }

            if (dialog != null) {
                original.Save(dialog);
                Vector2 d = original.SizeOf(dialog);
                float k = Mathf.Min(1f, (P.x - 2f * margin) / d.x, (P.y * 0.6f) / d.y);
                UIFactory.Place(dialog, new Rect((P.x - d.x * k) * 0.5f, margin + (portrait ? aboutSize + 12f : 0f), d.x * k, d.y * k), d);
            }
        }
    }

    // Remembers the original layout of scene elements so a mode switch can restore them.
    public class OriginalState {
        struct RectState {
            public Vector2 anchorMin, anchorMax, pivot, anchoredPosition, sizeDelta;
            public Vector3 scale;
        }

        struct TextState {
            public float size, min, max;
            public bool auto, wrap;
            public TextAlignmentOptions align;
            public TextOverflowModes overflow;
            public string text;
        }

        readonly Dictionary<RectTransform, RectState> rects = new Dictionary<RectTransform, RectState>();
        readonly Dictionary<TextMeshProUGUI, TextState> texts = new Dictionary<TextMeshProUGUI, TextState>();
        readonly HashSet<GameObject> hidden = new HashSet<GameObject>();

        public void Save(RectTransform rt) {
            if (rt == null || rects.ContainsKey(rt)) return;
            rects[rt] = new RectState {
                anchorMin = rt.anchorMin, anchorMax = rt.anchorMax, pivot = rt.pivot,
                anchoredPosition = rt.anchoredPosition, sizeDelta = rt.sizeDelta, scale = rt.localScale
            };
            var cg = rt.GetComponent<CanvasGroup>();
            if (cg == null || cg.alpha > 0f) hidden.Add(rt.gameObject); // visible originally
        }

        public void Save(TextMeshProUGUI t) {
            if (t == null || texts.ContainsKey(t)) return;
            texts[t] = new TextState {
                size = t.fontSize, min = t.fontSizeMin, max = t.fontSizeMax, auto = t.enableAutoSizing,
                wrap = t.textWrappingMode != TextWrappingModes.NoWrap, align = t.alignment, overflow = t.overflowMode, text = t.text
            };
        }

        public string TextOf(TextMeshProUGUI t) {
            Save(t);
            return texts[t].text;
        }

        public Vector2 SizeOf(RectTransform rt) {
            Save(rt);
            return rects[rt].sizeDelta;
        }

        public void Restore(RectTransform rt) {
            if (rt == null || !rects.TryGetValue(rt, out var s)) return;
            rt.anchorMin = s.anchorMin;
            rt.anchorMax = s.anchorMax;
            rt.pivot = s.pivot;
            rt.anchoredPosition = s.anchoredPosition;
            rt.sizeDelta = s.sizeDelta;
            rt.localScale = s.scale;
            if (hidden.Contains(rt.gameObject)) UIFactory.SetHidden(rt.gameObject, false);
        }

        public void Restore(TextMeshProUGUI t) {
            if (t == null || !texts.TryGetValue(t, out var s)) return;
            t.enableAutoSizing = s.auto;
            t.fontSizeMin = s.min;
            t.fontSizeMax = s.max;
            t.fontSize = s.size;
            t.textWrappingMode = s.wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            t.alignment = s.align;
            t.overflowMode = s.overflow;
        }

        public void RestoreTree(Transform root) {
            foreach (var rt in root.GetComponentsInChildren<RectTransform>(true)) {
                if (rt == root) continue;
                Restore(rt);
                var t = rt.GetComponent<TextMeshProUGUI>();
                if (t != null) Restore(t);
            }
        }
    }
}
