using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The interface of the app in UI Toolkit ([43]; the only interface since task E, the uGUI interface is removed).
    //  - The fractal views stay in the uGUI canvas, under this panel, with their renderers unchanged. ResponsiveLayout
    //    hides its own chrome and places the views where this shell asks (ResponsiveLayout.IViewHost): one view covers
    //    the screen, the other one sits under the PiP frame; "Both" shows the two views side by side.
    //  - The controls are UI Toolkit elements per size class (SizeClass): nav bar + toolbar + bottom sheet on a phone,
    //    a side panel in phone landscape, islands + sidebar + inspector on iPad and desktop.
    //  - The options are generated from the OptionsPanelRegistry descriptors (OptionsView).
    //  - Immersive mode: a tap on the fractal (touch) or F / U (pointer) hides and shows the controls.
    // It adds itself on scene load, as BookmarkController does; the scene file is not changed.
    [DefaultExecutionOrder(90)]   // before ResponsiveLayout (100): the view rects are current when it lays out
    public partial class ToolkitShell : MonoBehaviour, ResponsiveLayout.IViewHost {

        public const string ObjectName = "YAFE Toolkit Shell";
        public static ToolkitShell Instance { get; private set; }

        public SizeClass Class { get; private set; } = SizeClass.Regular;
        public bool Touch { get; private set; }
        public bool Immersive { get; private set; }
        public ShellPanel Panel { get; private set; } = ShellPanel.None;
        public OptionSection Tab { get; private set; } = OptionSection.View;
        public Detent SheetDetent { get; private set; } = Detent.Medium;
        public ViewMode Mode { get; private set; } = ViewMode.Both;
        public bool SidebarOpen { get; private set; }
        public bool ChromeShown { get; private set; } = true;   // always true since the uGUI overlays are removed (task E)
        public Vector2 ScreenPt { get; private set; }          // at the text size in use
        public Vector2 FullPt { get; private set; }            // at 100 %
        public Rect SafePt { get; private set; }               // top-left origin, points
        public float Scale { get; private set; } = 1f;         // pixels per point (density x text size)
        public YafePage Page { get { var l = ResponsiveLayout.Instance; return l != null ? l.ActivePage : YafePage.Welcome; } }
        public bool OptionsBuilt { get { return options != null && options.Built; } }
        public int OptionRows { get { return options != null ? options.RowCount : 0; } }
        public VisualElement Root { get { return root; } }
        public float SheetHeight { get { return sheet != null && sheet.resolvedStyle.display == DisplayStyle.Flex ? sheet.resolvedStyle.height : 0f; } }
        public int Relayouts { get; private set; }
        // Tests: a screen size in points (null = the real screen).
        public static Vector2? SimulatedScreenPt { get; set; }
        // Tests: safe-area insets in points (x = top, y = bottom, z = left, w = right) with SimulatedScreenPt.
        public static Vector4? SimulatedInsets { get; set; }
        Vector2 simulatedApplied;

        UIDocument doc;
        PanelSettings settings;
        VisualElement root, chromeLayer, panelLayer, overlayLayer;
        OptionsView options;
        bool userChoseMode, startPageDone;
        int startFrames;
        string layoutKey = "";
        Rect viewM, viewJ, viewer;
        Rect lastM, lastJ, lastViewer;
        float nextReadout, nextSync;

        // ---- creation ----

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
            if (Instance != null) return;
            if (PageSwitcher.Find() == null) return; // only the app scene
            new GameObject(ObjectName).AddComponent<ToolkitShell>();
        }

        void Awake() {
            Instance = this;
            Debug.Log("[Toolkit] UI Toolkit shell on");
            BuildDocument();
            YAFE.Input.FractalGestureInput.Tapped += OnViewTapped;
            YAFE.Input.OrbitGestureInput.Tapped += OnViewTapped;
            YAFE.Input.FractalGestureInput.SeedHoldStarted += OnSeedHold;
            YAFE.Input.FractalGestureInput.ZoomLimitReached += OnZoomLimit;
            YAFE.Input.OrbitGestureInput.LimitReached += OnZoomLimit;
            BookmarkController.Saved += OnBookmarkSaved;
            ExportListener.Exported += OnExported;
            OptionsPanelRegistry.Changed += OnRegistryChanged;
            Loc.Changed += OnLanguageChanged;
            Loc.TellBrowser();
            lastExport = YAFE.Export.ExportPipeline.Last;
            ShellPointer.Probe = OverShell;
        }

        void OnDestroy() {
            YAFE.Platform.ScreenSleep.Keep(false);
            if (ReferenceEquals(BookmarkController.ShellSurface, library)) BookmarkController.ShellSurface = null;
            if (ReferenceEquals(PaletteRuntime.ShellEditor, paletteHook)) PaletteRuntime.ShellEditor = null;
            if (PaletteRuntime.Previewing) PaletteRuntime.PreviewOff();
            foreach (var t in new[] { paletteBarTex, paletteSatTex, paletteValTex }) if (t != null) Destroy(t);
            foreach (var kv in savedPictures.Values) if (kv.Value != null) Destroy(kv.Value);
            YAFE.Input.FractalGestureInput.Tapped -= OnViewTapped;
            YAFE.Input.OrbitGestureInput.Tapped -= OnViewTapped;
            YAFE.Input.FractalGestureInput.SeedHoldStarted -= OnSeedHold;
            YAFE.Input.FractalGestureInput.ZoomLimitReached -= OnZoomLimit;
            YAFE.Input.OrbitGestureInput.LimitReached -= OnZoomLimit;
            BookmarkController.Saved -= OnBookmarkSaved;
            ExportListener.Exported -= OnExported;
            OptionsPanelRegistry.Changed -= OnRegistryChanged;
            Loc.Changed -= OnLanguageChanged;
            if (ShellPointer.Probe == (Func<Vector2, bool>)OverShell) ShellPointer.Probe = null;
            if (ReferenceEquals(ResponsiveLayout.Host, this)) ResponsiveLayout.Host = null;
            if (settings != null) Destroy(settings);
            if (Instance == this) Instance = null;
        }

        void BuildDocument() {
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "YAFE Toolkit Panel";
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("YafeToolkit/YafeTheme");
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.scale = 1f;
            settings.sortingOrder = 10;
            settings.clearColor = false;
            gameObject.SetActive(false);
            doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = settings;
            doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("YafeToolkit/YafeShell");
            gameObject.SetActive(true);
            var top = doc.rootVisualElement;
            top.pickingMode = PickingMode.Ignore;
            foreach (var child in top.Children()) child.pickingMode = PickingMode.Ignore;
            root = top.Q("Tk Root");
            if (root == null) {
                // The tree asset is missing (should not happen): build the layers here.
                var sheetStyle = Resources.Load<StyleSheet>("YafeToolkit/YafeShell");
                if (sheetStyle != null) top.styleSheets.Add(sheetStyle);
                root = Tk.Pass("Tk Root", "tk-root");
                root.Add(Tk.Pass("Tk Chrome", "tk-layer", "tk-chrome"));
                root.Add(Tk.Pass("Tk Panels", "tk-layer"));
                root.Add(Tk.Pass("Tk Overlay", "tk-layer"));
                top.Add(root);
            }
            chromeLayer = root.Q("Tk Chrome");
            panelLayer = root.Q("Tk Panels");
            overlayLayer = root.Q("Tk Overlay");
            options = new OptionsView((anchor, choices, selected, pick, display) => OpenMenu(anchor, choices, selected, pick, null, null, display));
            BuildChrome();
            BuildFocus();
        }

        // ---- language ----

        bool languageChanged;

        // The change can come from a click on a control of the shell: the controls are built again in the next frame.
        void OnLanguageChanged() { languageChanged = true; }

        // Builds every control again in the new language. The open panel, its tab and the views stay.
        void Rebuild() {
            languageChanged = false;
            CloseMenu();
            if (dialog != null && dialog.IsOpen) dialog.Cancel();
            exportHold?.Pause();
            exportPressed = sheetDragging = paletteDragging = barPressed = false;
            float sheetHeight = SheetHeight;
            options.Scroll.RemoveFromHierarchy();
            options.Clear();
            foreach (var layer in new[] { chromeLayer, panelLayer, overlayLayer }) layer.Clear();
            tabs.Clear();
            paletteHandles.Clear();
            helpKey = "";
            paletteShown = -1;
            librarySignature = -1;
            toastLogCount = LogsController.Count;   // an old message is in the old language
            BuildChrome();
            quietUntil = 0f;
            // An open sheet stays where it is (Relayout eases a new one in from the bottom edge).
            keepSheetHeight = sheetHeight;
            layoutKey = "";
            nextReadout = nextSync = 0f;
            Debug.Log("[Toolkit] controls in " + Loc.Code(Loc.Current));
        }

        float keepSheetHeight;

        void OnRegistryChanged(YafePage page) {
            if (options != null && options.Page == page) options.Clear();
        }

        // ---- every frame ----

        void Update() {
            var layout = ResponsiveLayout.Instance;
            var rc = ResponsiveCanvas.Instance;
            if (layout == null || rc == null) return;
            if (!ReferenceEquals(ResponsiveLayout.Host, this)) {
                ResponsiveLayout.Host = this;
                layout.MarkDirty();
            }
            if (languageChanged) Rebuild();
            ChooseStartPage(layout);
            float scaleBefore = Scale;
            bool touchBefore = Touch;
            UpdateMetrics(rc);
            if (root != null && (Touch != touchBefore || !Mathf.Approximately(Scale, scaleBefore))) Tk.ForgetKeptHeights(root);
            EnsureOptions(layout);
            HandleKeys();

            string key = LayoutKey();
            if (key != layoutKey) {
                layoutKey = key;
                Relayout();
                Relayouts++;
            }
            if (Time.unscaledTime >= nextReadout) {
                nextReadout = Time.unscaledTime + 0.25f;
                UpdateReadout(layout);
            }
            if (Time.unscaledTime >= nextSync) {
                nextSync = Time.unscaledTime + 0.15f;
                if (options != null && options.Built && Panel == ShellPanel.Options) options.Sync(false);
                SyncButtons();
                UpdateLibrary();
                if (Panel == ShellPanel.Export) SyncExport();
                UpdateSleep();
            }
            SyncPalette();
            WatchExport();
            UpdateToast();
            PlaceIslands();   // the widths of the islands are known one frame after a layout
            UpdateViews(layout, rc);
            UpdateFocus();
            UpdateVoice();
        }

        // Tests: the focus of the app (null = the real one).
        public static bool? SimulatedFocus { get; set; }

        // The screen stays on while a video is written, and in front while the colours move.
        void UpdateSleep() {
            YAFE.Platform.ScreenSleep.Keep(YAFE.Platform.ScreenSleep.Wanted(
                SimulatedFocus ?? Application.isFocused, ColoursMove(), YAFE.Export.VideoExport.Running));
        }

        // Colour cycling is the only animation. The old colormaps do not move with it; the inside by palette does.
        bool ColoursMove() {
            if (Page != YafePage.Gpu2D) return false;
            foreach (var f in ResponsiveLayout.Instance.GetPage(YafePage.Gpu2D).GetComponentsInChildren<FractalGPU>(false)) {
                var s = f.Settings;
                if (s.cycleSpeed != 0f && (s.inside == YAFE.GPU.InsideMode.Orbit
                    || !YAFE.GPU.FractalCatalog.FindColorMode(s.colorMode).IsLegacy)) return true;
            }
            return false;
        }

        // The app opens on the 2D GPU page (decision 4 of G1). On the first open it shows the Seahorse view and the
        // welcome (ToolkitShellWelcome.cs).
        void ChooseStartPage(ResponsiveLayout layout) {
            if (startPageDone) return;
            if (layout.ActivePage != YafePage.Welcome) { startPageDone = true; return; }
            if (ViewLinkController.StartupLink != null) return;   // the link selects its page
            if (++startFrames < 3) return;
            startPageDone = true;
            if (!StartWithWelcome()) SelectPage(YafePage.Gpu2D);
        }

        public static void SelectPage(YafePage page) {
            PageSwitcher.SelectPage(page);
        }

        void UpdateMetrics(ResponsiveCanvas rc) {
            float density = ResponsiveMath.Density(ResponsiveCanvas.DeviceDpi());
            Vector2 px = rc.PixelSize;
            if (px.x < 1f || px.y < 1f) px = new Vector2(Screen.width, Screen.height);
            FullPt = SimulatedScreenPt ?? px / density;
            float text = ShellTextSize.Effective(FullPt.x, FullPt.y) / 100f;
            float scale = density * text;
            if (!Mathf.Approximately(scale, settings.scale)) settings.scale = scale;
            Scale = scale;
            ScreenPt = px / scale;
            Rect safePx = rc.SafeAreaPixels;
            if (safePx.width < 1f || safePx.height < 1f) safePx = new Rect(0f, 0f, px.x, px.y);
            Rect safe = new Rect(safePx.xMin / scale, (px.y - safePx.yMax) / scale, safePx.width / scale, safePx.height / scale);
            if (SimulatedScreenPt.HasValue) {
                // Tests: the shell lays out for this size; the root takes it, so right and bottom offsets follow.
                ScreenPt = FullPt / text;
                safe = new Rect(0f, 0f, ScreenPt.x, ScreenPt.y);
                if (SimulatedInsets.HasValue) {
                    Vector4 i = SimulatedInsets.Value / text;
                    safe = Rect.MinMaxRect(i.z, i.x, ScreenPt.x - i.w, ScreenPt.y - i.y);
                }
                if (root != null && simulatedApplied != ScreenPt) {
                    simulatedApplied = ScreenPt;
                    root.style.right = StyleKeyword.Auto; root.style.bottom = StyleKeyword.Auto;
                    root.style.width = ScreenPt.x; root.style.height = ScreenPt.y;
                }
            } else if (root != null && simulatedApplied.x > 0f) {
                simulatedApplied = Vector2.zero;
                root.style.right = StyleKeyword.Null; root.style.bottom = StyleKeyword.Null;
                root.style.width = StyleKeyword.Null; root.style.height = StyleKeyword.Null;
            }
            if (ToolkitSwitch.TryGetInsets(out float t, out float b, out float l, out float r)) {
                safe = Rect.MinMaxRect(l / text, t / text, ScreenPt.x - r / text, ScreenPt.y - b / text);
            }
            SafePt = safe;
            Touch = HasTouch(rc);
            var c = ShellLayout.Classify(ScreenPt.x, ScreenPt.y);
            if (c != Class) {
                Class = c;
                if (!userChoseMode) Mode = ShellLayout.DefaultMode(c);
            }
            if (!userChoseMode && Mode != ShellLayout.ForClass(Mode, c)) Mode = ShellLayout.ForClass(Mode, c);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int YAFE_TK_HasTouch();
#endif

        // Touch or pointer sizes. In a browser the page says if it has a touch screen; elsewhere ResponsiveCanvas.
        static bool HasTouch(ResponsiveCanvas rc) {
            if (ResponsiveCanvas.SimulatedTouch.HasValue) return ResponsiveCanvas.SimulatedTouch.Value;
#if UNITY_WEBGL && !UNITY_EDITOR
            try { return YAFE_TK_HasTouch() != 0; } catch (Exception) { }
#endif
            return rc.IsTouch;
        }

        void EnsureOptions(ResponsiveLayout layout) {
            var page = layout.ActivePage;
            if (page == YafePage.Welcome || !layout.IsPageReady(page)) return;
            if (options.Built && options.Page == page && builtTouch == Touch) return;
            builtTouch = Touch;
            options.Touch = Touch;
            options.Build(page, OptionsPanelBindings.Build(page, layout.GetPage(page)));
            ApplyTabToOptions();
            layoutKey = "";
            Debug.Log("[Toolkit] options of " + page + ": " + options.RowCount + " rows");
        }

        bool builtTouch;

        string LayoutKey() {
            return Class + "|" + Touch + "|" + Immersive + "|" + Panel + "|" + Tab + "|" + SheetDetent + "|" + Mode + "|" + SidebarOpen
                + "|" + ChromeShown + "|" + Page + "|" + ScreenPt.x.ToString("0.#", CultureInfo.InvariantCulture) + "x" + ScreenPt.y.ToString("0.#", CultureInfo.InvariantCulture)
                + "|" + SafePt.ToString() + "|" + (options != null && options.Built ? options.Page.ToString() : "-") + "|" + sheetDragging;
        }

        // ---- actions ----

        public void SetImmersive(bool on) {
            if (Immersive == on) return;
            Immersive = on;
            if (on) CloseMenu();
            Debug.Log("[Toolkit] immersive " + (on ? "on" : "off"));
        }

        public void OpenOptions(OptionSection tab) {
            Tab = OptionsView.TabOf(tab);
            Panel = ShellPanel.Options;
            if (SheetDetent == Detent.Closed) SheetDetent = Detent.Medium;
            Immersive = false;
            ApplyTabToOptions();
        }

        public void OpenExport() {
            Panel = ShellPanel.Export;
            SheetDetent = Detent.Medium;
            Immersive = false;
            ApplyTabToOptions();
        }

        public void ClosePanel() {
            if (Panel == ShellPanel.Welcome) MarkWelcomeSeen();
            if (Panel == ShellPanel.Palette) { ClosePaletteEditor(false); return; }   // unsaved changes: warns first
            Panel = ShellPanel.None;
            CloseMenu();
        }

        public void SetTab(OptionSection tab) {
            Tab = OptionsView.TabOf(tab);
            ApplyTabToOptions();
        }

        public void SetDetent(Detent d) {
            if (d == Detent.Closed) { ClosePanel(); return; }
            SheetDetent = d;
        }

        public void SetMode(ViewMode mode) {
            userChoseMode = true;
            Mode = ShellLayout.ForClass(mode, Class);
        }

        // The 2D view of the shared link ("w=j"): the Julia view is the main view (single-view layouts), or the link
        // named it while both views show. ViewLinkController reads and applies it while the shell is on.
        bool linkJulia;
        public bool JuliaShown {
            get {
                var m = ShellLayout.ForClass(Mode, Class);
                return m == ViewMode.Julia || (m == ViewMode.Both && linkJulia);
            }
        }

        // The layout shows one 2D view (the main view), not both.
        public bool ShowsOneView { get { return ShellLayout.ForClass(Mode, Class) != ViewMode.Both; } }

        public void ApplyLinkView(bool julia) {
            linkJulia = julia;
            if (ShellLayout.ForClass(Mode, Class) != ViewMode.Both) Mode = julia ? ViewMode.Julia : ViewMode.Mandelbrot;
        }

        public void SwapViews() {
            userChoseMode = true;
            Mode = ShellLayout.Swap(Mode == ViewMode.Both ? ViewMode.Julia : Mode);
            Debug.Log("[Toolkit] main view " + Mode);
        }

        public void ToggleSidebar() { SidebarOpen = !SidebarOpen; }

        void ApplyTabToOptions() {
            if (options == null || !options.Built) return;
            options.ShowTab(Tab);
        }

        void OnViewTapped() {
            if (VoiceOn) { VoiceTapped(); return; }
            // A tap on the fractal (touch) shows or hides the controls; an open panel closes first.
            if (menuOpen) { CloseMenu(); return; }
            if (!Immersive && Panel != ShellPanel.None && ShellLayout.IsCompact(Class)) { ClosePanel(); return; }
            SetImmersive(!Immersive);
        }

        static void Share(bool arm) {
            var v = ViewLinkController.Instance;
            if (v == null) return;
            if (arm) v.BeginShare(); else v.FinishShare();
        }

        static void ResetView() {
            var l = ResponsiveLayout.Instance;
            if (l != null) l.ResetView();
        }

        static void SaveView() {
            var b = BookmarkController.Instance;
            if (b != null) b.SaveCurrentView();
        }

        void OpenGallery() { OpenLibrary(LibrarySection.Gallery); }

        // The toolbar tab Saved and the key B: the library opens on saved views, or closes.
        void ToggleLibrary() {
            bool shown = LibraryShown && Section != LibrarySection.Palettes;
            if (shown && ShellLayout.IsCompact(Class)) { ClosePanel(); return; }
            if (shown && Section == LibrarySection.Saved) { SidebarOpen = false; return; }
            OpenLibrary(LibrarySection.Saved);
        }

        void ToggleRotate() {
            var d = options != null ? options.Find("toggle:Automatic Cam Toggle") as ToggleOption : null;
            if (d == null || d.get == null || d.set == null) return;
            d.set(!d.get());
        }

        // ---- haptics ([43] M4; YAFE.Platform.Haptics plays them on iOS only) ----

        YAFE.Export.ExportResult lastExport;
        float nextLimitHaptic;

        void OnSeedHold() { ShellHaptics.ImpactLight(); }

        // A pinch or a double tap that hits the zoom limit; at most one feedback per 0.6 s (a pinch can stay there).
        void OnZoomLimit() {
            if (Time.unscaledTime < nextLimitHaptic) return;
            nextLimitHaptic = Time.unscaledTime + 0.6f;
            ShellHaptics.ImpactLight();
        }

        void OnBookmarkSaved(string id) { ShellHaptics.Success(); }

        // One success feedback per finished export. An export can tell its end on two routes (ExportListener.Exported
        // and a new ExportPipeline.Last), so a second success within ExportSuccessGap is the same export.
        const float ExportSuccessGap = 0.5f;
        float lastExportSuccess = -10f;

        void ExportSucceeded() {
            if (Time.unscaledTime - lastExportSuccess < ExportSuccessGap) return;
            lastExportSuccess = Time.unscaledTime;
            ShellHaptics.Success();
        }

        // Every export button tells its saved exports through ExportListener.Exported: the 2D pages ([43] M4.1) and the
        // 3D page (ExportListener3DScene, M4.2), Screen and tiled sizes.
        void OnExported(string fileName) { ExportSucceeded(); }

        // The tiled exports end with a new ExportPipeline.Last.
        void WatchExport() {
            var last = YAFE.Export.ExportPipeline.Last;
            if (ReferenceEquals(last, lastExport)) return;
            lastExport = last;
            if (last != null && last.Succeeded) ExportSucceeded();
        }

        // ShellPointer.Probe: a control of the shell under the screen point (pixels, origin at the bottom left).
        bool OverShell(Vector2 px) {
            if (root == null || root.panel == null || !isActiveAndEnabled) return false;
            return ControlAt(RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(px.x, Screen.height - px.y)));
        }

        // The same for a point of the panel.
        bool ControlAt(Vector2 p) {
            var picked = root.panel.Pick(p);
            // The root and the full-screen layers let the pointer through to the views.
            return picked != null && picked != root && picked != chromeLayer && picked != panelLayer && picked != overlayLayer
                && picked != doc.rootVisualElement && picked.pickingMode == PickingMode.Position;
        }

        // ---- keys (pointer) ----

        void HandleKeys() {
            if (FocusKeys()) return;   // Tab, and the keys of the control or view with the keyboard focus
            if (!UnityEngine.Input.anyKeyDown) return;
            // The bookmark dialog takes its keys through BookmarkController (Escape cancels, Return confirms).
            if (DialogOpen || (dialog != null && dialog.ClosedFrame == Time.frameCount)) return;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) {
                if (TextFieldFocused()) return;   // the value field reverts and blurs itself
                if (menuOpen) { CloseMenu(); return; }
                if (Panel != ShellPanel.None) { ClosePanel(); return; }
                if (Immersive) { SetImmersive(false); return; }
                ClearFocus();
                return;
            }
            if (TextFieldFocused()) return;
            if (Panel == ShellPanel.Palette && paletteSession != null) PaletteKeys();
            var page = Page;
            // F1 (every page) and H (not on the 3D page: H is its shadows key) open and close the help.
            if (UnityEngine.Input.GetKeyDown(KeyCode.F1) || (page != YafePage.Gpu3D && UnityEngine.Input.GetKeyDown(KeyCode.H))) { ToggleHelp(); return; }
            if (page == YafePage.Welcome) return;
            // F hides the controls on every page (DIRECTION.md); the 3D fog is on G. U does the same.
            bool f = UnityEngine.Input.GetKeyDown(KeyCode.F);
            if (f || UnityEngine.Input.GetKeyDown(KeyCode.U)) { SetImmersive(!Immersive); return; }
            if (UnityEngine.Input.GetKeyDown(KeyCode.M)) { if (Panel == ShellPanel.Options) ClosePanel(); else OpenOptions(Tab); return; }
            if (UnityEngine.Input.GetKeyDown(KeyCode.K)) { OpenOptions(OptionSection.Colour); return; }
            if (UnityEngine.Input.GetKeyDown(KeyCode.X)) { OpenExport(); return; }
            if (UnityEngine.Input.GetKeyDown(KeyCode.L)) { Share(true); Share(false); return; }
            if (UnityEngine.Input.GetKeyDown(KeyCode.B)) { ToggleLibrary(); return; }
        }

        // True while a text field of the shell has the keyboard focus: the keys of the pages
        // (R resets a view, W A S D and +/- move the GPU view, P draws orbits) must not act on the typed text.
        // The same while a dialog is open, also when its buttons have the focus.
        public static bool Typing { get { return Instance != null && (Instance.TextFieldFocused() || Instance.DialogOpen); } }

        bool TextFieldFocused() {
            var fc = root != null && root.panel != null ? root.panel.focusController : null;
            return fc != null && fc.focusedElement is TextField;
        }

        // ---- views (ResponsiveLayout.IViewHost) ----

        public void ViewRects(YafePage page, out Rect mandelbrot, out Rect julia) {
            mandelbrot = viewM;
            julia = viewJ;
        }

        public Rect ViewerArea() { return viewer; }

        // Stage = the part of the screen the fractal fills (top-left origin, points).
        Rect StageRect() {
            float W = ScreenPt.x, H = ScreenPt.y;
            if (Class == SizeClass.Regular) {
                bool pointer = !Touch;
                bool push = ShellLayout.Pushes(W);
                float left = PanelsVisible && SidebarOpen ? ShellLayout.SidebarWidth(pointer) + SafePt.xMin : 0f;
                bool inspectorOn = Panel == ShellPanel.Options || Panel == ShellPanel.Palette;
                float right = PanelsVisible && inspectorOn ? ShellLayout.InspectorWidth(pointer) + Mathf.Max(0f, W - SafePt.xMax) : 0f;
                float l = push ? left : 0f, r = push ? right : 0f;
                return new Rect(l, 0f, Mathf.Max(1f, W - l - r), H);
            }
            float sheetH = PanelsVisible && Panel != ShellPanel.None ? SheetHeight : 0f;
            if (Class == SizeClass.CompactHeight) {
                float pw = sheetH > 0f ? ShellLayout.SidePanelWidth + (W - SafePt.xMax) - 12f : 0f;
                return new Rect(0f, 0f, Mathf.Max(1f, W - pw), H);
            }
            return new Rect(0f, 0f, W, Mathf.Max(1f, H - (sheetH > 0f ? sheetH - 12f : 0f)));
        }

        bool PanelsVisible { get { return !Immersive && ChromeShown; } }

        void UpdateViews(ResponsiveLayout layout, ResponsiveCanvas rc) {
            Rect stage = StageRect();
            Rect m = Rect.zero, j = Rect.zero;
            var mode = ShellLayout.ForClass(Mode, Class);
            // Cells: the views fill them edge to edge (ResponsiveLayout crops each square view to its cell).
            if (mode == ViewMode.Both) {
                ShellLayout.ViewCells(stage, true, out Rect a, out Rect b);
                m = a;
                j = b;
            } else {
                Rect main = stage;
                Rect other = PipRect();
                if (mode == ViewMode.Julia) { j = main; m = other; } else { m = main; j = other; }
            }
            Vector2 canvas = rc.CanvasSize;
            viewM = m.width > 0f ? ShellLayout.ToCanvas(m, ScreenPt, canvas) : Rect.zero;
            viewJ = j.width > 0f ? ShellLayout.ToCanvas(j, ScreenPt, canvas) : Rect.zero;
            viewer = ShellLayout.ToCanvas(stage, ScreenPt, canvas);
            if (viewM != lastM || viewJ != lastJ || viewer != lastViewer) {
                lastM = viewM; lastJ = viewJ; lastViewer = viewer;
                layout.MarkDirty();
            }
            PlaceJuliaChip(mode, stage);
            cellM = m; cellJ = j; cellStage = stage;   // for the focus ring
        }

        // The PiP frame (inside its 1 pt border), when it is on screen.
        Rect PipRect() {
            if (pip == null || !PanelsVisible || Page == YafePage.Gpu3D || Class == SizeClass.Regular) return Rect.zero;
            if (pip.resolvedStyle.display != DisplayStyle.Flex || hud.resolvedStyle.display != DisplayStyle.Flex) return Rect.zero;
            Rect r = pip.worldBound;
            if (float.IsNaN(r.width) || r.width < 2f) return Rect.zero;
            return new Rect(r.xMin + 1f, r.yMin + 1f, r.width - 2f, r.height - 2f);
        }

        // ---- remote control (browser checks and tests; SendMessage takes one argument at most) ----

        // "immersive 1", "panel options View|Colour|Compute", "panel export", "panel none", "detent medium|large",
        // "mode Both|Mandelbrot|Julia", "swap", "sidebar 1", "page Cpu2D|Gpu2D|Gpu3D", "welcome 1|0",
        // "panel library Saved|Gallery|Palettes", "panel palette", "panel help", "export now", "export size screen|1080p|4k|8k",
        // "export view Mandelbrot|Julia", "menu more" (opens the more menu), "haptics on|off",
        // "panel settings", "language ca|es|en|system", "focus next|prev|press|left|right|up|down|clear",
        // "video zoom|julia|power <seconds> <height> [png]", "video cancel",
        // "textsize 100..200|system", "voice 1|0" (acts as if a screen reader is on), "voicedump".
        public void Command(string text) {
            var p = (text ?? "").Trim().Split(' ');
            string a = p.Length > 1 ? p[1] : "";
            switch (p[0]) {
                case "immersive": SetImmersive(a == "1" || a == "on" || a == "true"); break;
                case "panel":
                    if (a == "options") OpenOptions(p.Length > 2 && Enum.TryParse(p[2], out OptionSection s) ? s : OptionSection.View);
                    else if (a == "export") OpenExport();
                    else if (a == "library") OpenLibrary(p.Length > 2 && Enum.TryParse(p[2], out LibrarySection ls) ? ls : LibrarySection.Saved);
                    else if (a == "palette") OpenPaletteEditor(p.Length > 2 ? string.Join(" ", p, 2, p.Length - 2) : null);
                    else if (a == "help") OpenHelp();
                    else if (a == "settings") OpenSettings();
                    else ClosePanel();
                    break;
                case "export":
                    if (a == "now") QuickExport();
                    else if (a == "size" && p.Length > 2) ExportSelection_Select(p[2]);
                    else if (a == "view" && p.Length > 2) { exportJulia = p[2] == "Julia"; exportViewChosen = true; SyncExport(); }
                    break;
                case "video": VideoCommand(p); break;
                case "detent": SetDetent(a == "large" ? Detent.Large : a == "closed" ? Detent.Closed : Detent.Medium); break;
                case "mode": if (Enum.TryParse(a, out ViewMode vm)) SetMode(vm); break;
                case "swap": SwapViews(); break;
                case "sidebar": SidebarOpen = a == "1" || a == "on" || a == "true"; break;
                case "page": if (Enum.TryParse(a, out YafePage pg)) SelectPage(pg); break;
                case "welcome": if (a == "1" || a == "on" || a == "true") OpenWelcome(); else CloseWelcome(false); break;   // 0: closed and seen
                case "menu": if (a == "more" && moreButton != null && IsShown(moreButton)) OpenMoreMenu(moreButton); else CloseMenu(); break;
                case "language": Loc.Choice = Loc.FromCode(a); break;   // "language system": no choice
                case "focus": FocusCommand(a); break;
                case "textsize": ShellTextSize.Choice = int.TryParse(a, out int percent) ? percent : (int?)null; break;   // "textsize system": no choice
                case "voice": SimulateVoice(a == "1" || a == "on"); break;
                case "voicedump": DumpVoice(); break;
                case "haptics": SetHaptics(a == "1" || a == "on" || a == "true"); break;
                default: Debug.LogWarning("[Toolkit] unknown command '" + text + "'"); return;
            }
            Debug.Log("[Toolkit] command " + text);
        }

        [Serializable]
        class StateDump {
            public string sizeClass, panel, tab, detent, mode, page, section, exportSize, exportView, exportFormat, palette, paletteStatus;
            public string place, colormap, language, languageChoice, focus;
            public bool touch, immersive, sidebar, chrome, optionsBuilt, dialog, exportBusy, paletteDirty, previewing;
            public bool hapticsOn, menuOpen;
            public int textSize, rows, relayouts, libraryRows, paletteStops, paletteCount, exportSizes;
            public int hapticSelection, hapticLight, hapticSuccess, hapticDropped;
            public float width, height, scale, sheetHeight;
            public float[] safe;
        }

        // One line of JSON in the log: "[Toolkit] state {...}".
        public void DumpState() {
            var d = new StateDump {
                sizeClass = Class.ToString(), panel = Panel.ToString(), tab = Tab.ToString(), detent = SheetDetent.ToString(),
                mode = ShellLayout.ForClass(Mode, Class).ToString(), page = Page.ToString(), touch = Touch, immersive = Immersive,
                sidebar = SidebarOpen, chrome = ChromeShown, optionsBuilt = OptionsBuilt, rows = OptionRows, relayouts = Relayouts,
                width = ScreenPt.x, height = ScreenPt.y, scale = Scale, sheetHeight = SheetHeight,
                safe = new[] { SafePt.xMin, SafePt.yMin, SafePt.width, SafePt.height },
                section = Section.ToString(), libraryRows = LibraryRowCount, dialog = DialogOpen,
                exportSize = YAFE.Export.ExportSelection.Selected.Id, exportView = Page == YafePage.Gpu3D ? "3D" : exportJulia ? "Julia" : "Mandelbrot",
                exportFormat = FormatName(), exportBusy = YAFE.Export.ExportPipeline.Busy,
                palette = paletteSession != null ? paletteSession.Working.name : "", paletteStops = paletteSession != null ? paletteSession.Working.Count : 0,
                paletteDirty = paletteSession != null && paletteSession.Dirty, paletteStatus = paletteSession != null ? paletteSession.Status : "",
                language = Loc.Code(Loc.Current), languageChoice = Loc.Choice.HasValue ? Loc.Code(Loc.Choice.Value) : "",
                place = CurrentPlaceId ?? "", colormap = PaletteRuntime.ColormapOf(Page) ?? "", previewing = PaletteRuntime.Previewing,
                paletteCount = PaletteCount(Page), exportSizes = ExportSizeRowCount,
                hapticSelection = ShellHaptics.Count(HapticKind.Selection), hapticLight = ShellHaptics.Count(HapticKind.ImpactLight),
                hapticSuccess = ShellHaptics.Count(HapticKind.Success), hapticDropped = ShellHaptics.Dropped,
                hapticsOn = ShellHaptics.Enabled, menuOpen = menuOpen, focus = FocusName, textSize = Mathf.RoundToInt(100f * FullPt.x / Mathf.Max(1f, ScreenPt.x))
            };
            Debug.Log("[Toolkit] state " + JsonUtility.ToJson(d));
        }

        // ---- DescribeUi for the shell (BookmarkController.DescribeUi asks here first) ----

        // The element with this name (or "Parent/Child"), when it is shown: its rect as screen fractions with the origin
        // at the top left ("x y w h"), the format of BookmarkController.DescribeUi.
        public bool TryDescribe(string name, out string line) {
            line = null;
            var e = FindShown(name);
            if (e == null) return false;
            Rect r = e.worldBound;
            Vector2 s = ScreenPt;
            if (s.x <= 0f || s.y <= 0f) return false;
            line = F(r.xMin / s.x) + " " + F(r.yMin / s.y) + " " + F(r.width / s.x) + " " + F(r.height / s.y);
            return true;
        }

        public VisualElement FindShown(string path) {
            if (root == null || string.IsNullOrEmpty(path)) return null;
            VisualElement current = root;
            foreach (var part in path.Split('/')) {
                VisualElement found = null;
                current.Query<VisualElement>(part).ForEach(e => { if (found == null && IsShown(e)) found = e; });
                if (found == null) return null;
                current = found;
            }
            return current;
        }

        // Shown = displayed, visible and not faded out along its ancestors.
        public static bool IsShown(VisualElement e) {
            for (var x = e; x != null; x = x.hierarchy.parent) {
                var rs = x.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden || rs.opacity < 0.01f) return false;
            }
            var b = e.worldBound;
            return !float.IsNaN(b.width) && b.width > 0f && b.height > 0f;
        }

        static string F(float v) {
            return v.ToString("0.#####", CultureInfo.InvariantCulture);
        }

        void ExportSelection_Select(string id) {
            bool ok = YAFE.Export.ExportSelection.Select(id);
            Debug.Log("[Toolkit] export size " + (ok ? id : id + " is not available here"));
            SyncExport();
        }

        [Serializable]
        class Target {
            public string name;
            public float x, y, w, h;
            public bool scroll;
        }

        [Serializable]
        class TextRun {
            public string text;
            public float x, y, w, h, need;
            public bool clipped, scroll;
        }

        [Serializable]
        class TargetDump {
            public string sizeClass;
            public bool touch;
            public float width, height, minTarget;
            public float[] safe;
            public Target[] targets;
            public TextRun[] texts;
        }

        // Why a text that is shown does not fit, or null. Checks the width of the line (a text that wraps: of its longest
        // word, and the height of all its lines), the screen, the ancestors that clip, and the control that has the text.
        public static string TextProblem(Label l, Rect screen) {
            Rect r = l.worldBound;
            var rs = l.resolvedStyle;
            float width = r.width - rs.paddingLeft - rs.paddingRight, height = r.height - rs.paddingTop - rs.paddingBottom;
            const VisualElement.MeasureMode Free = VisualElement.MeasureMode.Undefined;
            if (rs.whiteSpace == WhiteSpace.Normal) {
                if (!l.text.Contains("<")) {
                    foreach (string word in l.text.Split(' ', '\n')) {
                        if (word.Length > 0 && l.MeasureTextSize(word, 0f, Free, 0f, Free).x > width + 0.75f) return "the word '" + word + "' is wider than its label";
                    }
                }
                if (Tk.LinesHeight(l) > height + 1.5f) return "the lines are higher than the label";
            } else if (l.MeasureTextSize(l.text, 0f, Free, 0f, Free).x > width + 0.75f) return "the text is wider than its label";
            if (!InScroll(l) && (r.xMin < screen.xMin - 0.5f || r.xMax > screen.xMax + 0.5f)) return "outside the screen";
            if (CutByAncestor(l, r)) return "cut by a parent";
            // A label can be wider than its button without a clip: the text runs over the next control.
            for (var e = l.hierarchy.parent; e != null; e = e.hierarchy.parent) {
                if (!e.ClassListContains(Tk.Hit)) continue;
                Rect b = e.worldBound;
                if (r.xMin < b.xMin - 0.5f || r.xMax > b.xMax + 0.5f || r.yMin < b.yMin - 0.5f || r.yMax > b.yMax + 0.5f) return "outside its control " + e.name;
                break;
            }
            return null;
        }

        // Every control a finger can use (class tk-hit) and every text run that is shown, in points (top-left origin):
        // "[Toolkit] targets {...}". A text run is clipped when its text needs more width than it has, or when the
        // screen edge or a clipping ancestor cuts it. Runs inside the options scroll area are scroll content.
        public void DescribeTargets() {
            var targets = new List<Target>();
            var texts = new List<TextRun>();
            Rect screen = new Rect(0f, 0f, ScreenPt.x, ScreenPt.y);
            root.Query<VisualElement>(className: Tk.Hit).ForEach(e => {
                if (!IsShown(e)) return;
                var r = e.worldBound;
                if (InScroll(e) && !VisibleInScroll(e)) return;
                targets.Add(new Target { name = e.name, x = r.xMin, y = r.yMin, w = r.width, h = r.height, scroll = InScroll(e) });
            });
            root.Query<Label>().ForEach(l => {
                if (string.IsNullOrEmpty(l.text) || !IsShown(l)) return;
                bool scroll = InScroll(l);
                if (scroll && !VisibleInScroll(l)) return;
                var r = l.worldBound;
                var need = l.MeasureTextSize(l.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                bool clipped = TextProblem(l, screen) != null;
                texts.Add(new TextRun { text = l.text, x = r.xMin, y = r.yMin, w = r.width, h = r.height, need = need.x, clipped = clipped, scroll = scroll });
            });
            var d = new TargetDump {
                sizeClass = Class.ToString(), touch = Touch, width = ScreenPt.x, height = ScreenPt.y, minTarget = ShellLayout.MinTarget(Touch),
                safe = new[] { SafePt.xMin, SafePt.yMin, SafePt.width, SafePt.height },
                targets = targets.ToArray(), texts = texts.ToArray()
            };
            // The browser console cuts a log line at about 8 KB: a long dump comes in parts
            // ("[Toolkit] targets-part <i> <n> <text>"), joined by the checks.
            string json = JsonUtility.ToJson(d);
            const int part = 6000;
            if (json.Length <= part) { Debug.Log("[Toolkit] targets " + json); return; }
            int n = (json.Length + part - 1) / part;
            for (int i = 0; i < n; i++)
                Debug.Log("[Toolkit] targets-part " + (i + 1) + " " + n + " " + json.Substring(i * part, Mathf.Min(part, json.Length - i * part)));
        }

        static bool InScroll(VisualElement e) {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) if (x is ScrollView) return true;
            return false;
        }

        static bool VisibleInScroll(VisualElement e) {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) {
                if (x is ScrollView sv) {
                    Rect v = sv.contentViewport.worldBound, r = e.worldBound;
                    return r.yMin >= v.yMin - 0.5f && r.yMax <= v.yMax + 0.5f;
                }
            }
            return true;
        }

        // A horizontal cut by an ancestor that clips its children (the shell's clipping containers: the PiP, the sheet,
        // the panels, the islands). Vertical scroll areas do not count.
        static readonly string[] Clipping = { "tk-pip", "tk-sheet", "tk-panel", "tk-island", "tk-chip", "tk-statusbtn", "tk-menu" };

        static bool CutByAncestor(VisualElement e, Rect r) {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) {
                if (x is ScrollView) return false;
                bool clips = false;
                foreach (var cls in Clipping) if (x.ClassListContains(cls)) { clips = true; break; }
                if (!clips) continue;
                Rect c = x.worldBound;
                if (r.xMin < c.xMin - 0.5f || r.xMax > c.xMax + 0.5f) return true;
            }
            return false;
        }
    }
}
