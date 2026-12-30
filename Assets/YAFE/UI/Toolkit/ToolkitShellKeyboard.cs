using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Input;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The keyboard route to every action (issue 25; docs/design/ACCESSIBILITY.md).
    //  - Tab and Shift+Tab go through the stops: the fractal views, then the controls in the order of the tree. An open
    //    menu or dialog keeps the focus inside. A segmented control, a picture choice and a menu are one stop: the
    //    arrows move inside them.
    //  - Enter and Space press the control. Arrows change a slider, move a colour stop, or go to the next control.
    //  - On a view the arrows move it (3D: they turn around the fractal), + and - zoom, Enter picks the Julia constant at
    //    the centre of the Mandelbrot view and shows the orbit of the centre of the Julia view.
    //  - Esc closes the open panel (HandleKeys); the focus goes back to the control that opened it.
    // The shell has its own focus: UI Toolkit gives the focus only to text fields here. A press with the pointer ends it.
    // Command("focus next|prev|press|left|right|up|down|clear") does the same for the tests.
    public partial class ToolkitShell {

        enum FocusView { None, Mandelbrot, Julia, Three }

        VisualElement focusRing, focusCross, focusTip;
        Label focusTipLabel;
        VisualElement focused;
        FocusView focusedView;
        string focusedName = "";
        // The controls that opened the open panel and the open menu or dialog, by level (0 none, 1 panel, 2 on top).
        readonly string[] openers = new string[3];
        int focusLevel;
        string panelUnder = "";        // the panel that was open when the menu or the dialog came
        string focusScope = "";
        int focusWait;                 // frames left to find the first stop of a scope that has no layout yet
        int focusLost;                 // frames since the control with the focus went away
        bool sidebarWasOpen;
        float nextRepeat;
        Rect cellM, cellJ, cellStage;  // the views on the screen, in points
        TkSlider nudged;               // a slider that an arrow key moved: committed when the key goes up
        VisualElement hovered;
        float hoverSince;

        public bool KeyboardFocus { get { return focused != null || focusedView != FocusView.None; } }

        // The keys of the pages that move a view must not act while the shell has the keyboard focus: the shell moves the
        // view with the focus itself, and the arrows belong to the control with the focus.
        public static bool KeysTaken { get { return Typing || (Instance != null && Instance.KeyboardFocus); } }

        // For the state dump: the name of the control or of the view with the focus.
        string FocusName { get { return focused != null ? focused.name : focusedView == FocusView.None ? "" : "view " + focusedView; } }

        // ---- build ----

        void BuildFocus() {
            focusRing = Tk.Pass("Tk Focus Ring", "tk-focusring");
            focusRing.Add(Tk.Pass("Edge", "tk-focusedge"));
            focusCross = Tk.Pass("Tk Focus Cross", "tk-focuscross");
            focusCross.Add(ToolkitIcons.Icon("plus", "tk-s20"));
            focusRing.Add(focusCross);
            focusTip = Tk.Pass("Tk Focus Tip", "tk-focustip");
            focusTipLabel = Tk.Text("");
            focusTip.Add(focusTipLabel);
            root.Add(focusRing);
            root.Add(focusTip);
            Tk.SetShown(focusRing, false);
            Tk.SetShown(focusTip, false);
            root.RegisterCallback<PointerDownEvent>(_ => ClearFocus(), TrickleDown.TrickleDown);
            // UI Toolkit moves its own focus with Tab and the arrows; here only the shell does.
            root.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Tab || e.character == '\t') Swallow(e); }, TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationMoveEvent>(Swallow, TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(Swallow, TrickleDown.TrickleDown);
        }

        void Swallow(EventBase e) {
            e.StopImmediatePropagation();
            root.panel?.focusController?.IgnoreEvent(e);
        }

        // ---- stops ----

        struct Stop {
            public VisualElement e;
            public FocusView view;
        }

        bool IsStop(VisualElement e) {
            if (e is TextField f) return f.focusable && f.enabledInHierarchy && IsShown(e) && Reachable(e);
            if (e == paletteLane) return IsShown(e);
            // "Add stop" and the position field do what a click on the gradient bar does.
            if (!e.ClassListContains(Tk.Hit) || e == paletteBar || e.pickingMode == PickingMode.Ignore) return false;
            for (var x = e; x != null; x = x.hierarchy.parent) if (x.ClassListContains("tk-disabled")) return false;
            return IsShown(e) && Reachable(e);
        }

        // Controls in a scroll area can be out of sight: the focus scrolls there. In sight they can be under a card.
        bool Reachable(VisualElement e) {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) {
                if (!(x is ScrollView sv)) continue;
                Vector2 c = e.worldBound.center;
                if (!sv.contentViewport.worldBound.Contains(c)) return true;
                var p = root.panel.Pick(c);
                return p == null || p.Contains(e) || sv.hierarchy.parent.Contains(p);
            }
            return Uncovered(e);
        }

        // False for a control under a sheet or a card.
        bool Uncovered(VisualElement e) {
            var p = root.panel.Pick(e.worldBound.center);
            return p == null || p == e || e.Contains(p);
        }

        // The control whose parts are one stop: a segmented control, a picture choice, the menu.
        static VisualElement GroupOf(VisualElement e) {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) {
                if (x is TkSegmented || x is TkPictureChoice || x.name == "Tk Menu") return x;
                if (x is TkSlider) return null;
            }
            return null;
        }

        VisualElement ScopeRoot() {
            if (menuOpen) return menu;
            if (DialogOpen) return overlayLayer.Q("Tk Dialog");
            return root;
        }

        void Collect(VisualElement e, List<VisualElement> into) {
            if (e.resolvedStyle.display == DisplayStyle.None) return;
            if (IsStop(e)) { into.Add(e); if (e is TextField) return; }
            foreach (var c in e.hierarchy.Children()) Collect(c, into);
        }

        List<Stop> Stops(VisualElement scope) {
            var list = new List<Stop>();
            if (scope == null) return list;
            if (scope == root && Page != YafePage.Welcome) {
                if (Page == YafePage.Gpu3D) list.Add(new Stop { view = FocusView.Three });
                else {
                    var mode = ShellLayout.ForClass(Mode, Class);
                    if (mode != ViewMode.Julia) list.Add(new Stop { view = FocusView.Mandelbrot });
                    if (mode != ViewMode.Mandelbrot) list.Add(new Stop { view = FocusView.Julia });
                }
            }
            var all = new List<VisualElement>();
            Collect(scope, all);
            var done = new HashSet<VisualElement>();
            var focusGroup = focused != null ? GroupOf(focused) : null;
            foreach (var e in all) {
                var g = GroupOf(e);
                if (g == null) { list.Add(new Stop { e = e }); continue; }
                if (!done.Add(g)) continue;
                VisualElement best = null;
                foreach (var m in all) {
                    if (GroupOf(m) != g) continue;
                    if (g == focusGroup && m == focused) { best = m; break; }
                    if (best == null || (m.ClassListContains("tk-sel") && !best.ClassListContains("tk-sel"))) best = m;
                }
                list.Add(new Stop { e = best });
            }
            return list;
        }

        // ---- moves ----

        public void FocusStep(int dir) {
            var scope = ScopeRoot();
            // A field that was clicked has only the focus of UI Toolkit: Tab goes on from there.
            if (!KeyboardFocus && TextFieldFocused()) focused = (VisualElement)root.panel.focusController.focusedElement;
            var stops = Stops(scope);
            if (stops.Count == 0) return;
            int at = stops.FindIndex(s => s.e != null ? s.e == focused : focusedView != FocusView.None && s.view == focusedView);
            int next;
            if (at >= 0) next = (at + dir + stops.Count) % stops.Count;
            else if (FocusAlive && scope != null && scope.Contains(focused)) next = NextTo(focused, scope, stops, dir);
            else {
                // The first Tab goes into the open panel, else to the fractal.
                var panelRoot = scope == root ? PanelRoot() : null;
                next = dir > 0 ? 0 : stops.Count - 1;
                if (panelRoot != null && dir > 0) {
                    int i = FirstIn(stops, panelRoot);
                    if (i >= 0) next = i;
                }
            }
            SetFocus(stops[next]);
        }

        // The stop before or after a control that is not a stop any more (a "+" button at its limit).
        static int NextTo(VisualElement e, VisualElement scope, List<Stop> stops, int dir) {
            var order = scope.Query<VisualElement>().ToList();
            int place = order.IndexOf(e), after = stops.FindIndex(s => s.e != null && order.IndexOf(s.e) > place);
            if (after < 0) after = stops.Count;
            return ((dir > 0 ? after : after - 1) + stops.Count) % stops.Count;
        }

        // The first stop of a panel; the grabber and the close button only when there is nothing else.
        int FirstIn(List<Stop> stops, VisualElement panelRoot) {
            int other = -1;
            for (int i = 0; i < stops.Count; i++) {
                var e = stops[i].e;
                if (e == null || !panelRoot.Contains(e)) continue;
                if (e == grabHit || e.name.EndsWith(" Close", StringComparison.Ordinal)) { if (other < 0) other = i; continue; }
                return i;
            }
            return other;
        }

        void SetFocus(Stop s) {
            // The keys that are down belong to the control that loses the focus.
            CommitNudge();
            OrbitTool.ViewKeyHeld = false;
            BlurField();
            focused = s.e;
            focusedView = s.e != null ? FocusView.None : s.view;
            focusedName = focused != null ? focused.name : "";
            if (focusScope.Length == 0) RememberScope();
            if (focused == null) return;
            if (focused is TextField f) f.Focus();
            for (var x = focused.hierarchy.parent; x != null; x = x.hierarchy.parent) if (x is ScrollView sv) sv.ScrollTo(focused);
        }

        public void ClearFocus() {
            CommitNudge();
            focused = null;
            focusedView = FocusView.None;
            focusedName = focusScope = "";
            focusLevel = focusWait = 0;
            OrbitTool.ViewKeyHeld = false;
        }

        // The field with the native focus gives its value (focus out submits) before the focus goes on.
        void BlurField() {
            if (TextFieldFocused()) ((VisualElement)root.panel.focusController.focusedElement).Blur();
        }

        // Enter or Space. True when a control took it.
        public bool FocusPress() {
            if (focusedView == FocusView.Mandelbrot) {
                var g = Gesture(true);
                if (g != null) { var w = g.Target.GetWindow(); g.Target.PickJuliaSeed(w.CentreX, w.CentreY); ShellHaptics.ImpactLight(); }
                return true;
            }
            if (focusedView == FocusView.Julia) {
                var g = Gesture(false);
                if (g != null) g.Orbit.SetStartAtCentre();
                return true;
            }
            if (focused == null) return false;
            if (focused is TextField f) { f.Focus(); return true; }
            return Tk.Press(focused);
        }

        public void FocusArrow(int dx, int dy, bool big = false) {
            if (focusedView != FocusView.None) { MoveView(dx * 0.12f, dy * 0.12f, 1f); return; }
            if (focused == null) return;
            if (dy != 0 && Panel == ShellPanel.Help && !menuOpen && !DialogOpen && PanelRoot().Contains(focused)) { ScrollHelp(-dy * 48f); return; }
            var slider = focused.GetFirstAncestorOfType<TkSlider>();
            if (slider != null && focused.ClassListContains("tk-track")) {
                nudged = slider;
                slider.Nudge(dx != 0 ? dx : dy, big);
                return;
            }
            if (focused == paletteLane) {
                if (dy != 0) Guard(() => paletteSession.SelectNext(-dy));
                else Guard(() => paletteSession.MoveSelected(paletteSession.SelectedStop.position + dx * PaletteGradient.Scale / (big ? 32 : 256)));
                return;
            }
            var group = GroupOf(focused);
            if (group != null) { MoveInGroup(group, dx, dy); return; }
            FocusStep(dx != 0 ? dx : -dy);
        }

        void MoveInGroup(VisualElement group, int dx, int dy) {
            var all = new List<VisualElement>();
            Collect(group, all);
            all.RemoveAll(e => GroupOf(e) != group);
            int at = all.IndexOf(focused);
            if (at < 0 || all.Count < 2) return;
            int step = dx != 0 ? dx : -dy;
            if (dy != 0 && group is TkPictureChoice) {
                // Pictures in lines: up and down go to the nearest picture of the other line.
                Rect from = focused.worldBound;
                VisualElement best = null;
                float bestD = float.MaxValue;
                foreach (var e in all) {
                    Rect r = e.worldBound;
                    float down = r.center.y - from.center.y;
                    if (down * -dy < from.height * 0.5f) continue;
                    float d = Mathf.Abs(down) * 4f + Mathf.Abs(r.center.x - from.center.x);
                    if (d < bestD) { bestD = d; best = e; }
                }
                if (best != null) SetFocus(new Stop { e = best });
                return;
            }
            SetFocus(new Stop { e = all[(at + step + all.Count) % all.Count] });
        }

        void CommitNudge() {
            if (nudged != null) nudged.CommitNudge();
            nudged = null;
        }

        void ScrollHelp(float by) {
            float max = Mathf.Max(0f, helpScroll.contentContainer.layout.height - helpScroll.contentViewport.layout.height);
            if (float.IsNaN(max)) return;
            helpScroll.scrollOffset = new Vector2(0f, Mathf.Clamp(helpScroll.scrollOffset.y + by, 0f, max));
        }

        void FocusCommand(string what) {
            switch (what) {
                case "next": FocusStep(1); break;
                case "prev": FocusStep(-1); break;
                case "press": FocusPress(); break;
                case "left": FocusArrow(-1, 0); CommitNudge(); break;
                case "right": FocusArrow(1, 0); CommitNudge(); break;
                case "up": FocusArrow(0, 1); CommitNudge(); break;
                case "down": FocusArrow(0, -1); CommitNudge(); break;
                default: ClearFocus(); break;
            }
        }

        // ---- the views ----

        FractalGestureInput Gesture(bool mandelbrot) {
            var l = ResponsiveLayout.Instance;
            var page = l != null ? l.GetPage(l.ActivePage) : null;
            if (page == null) return null;
            foreach (var g in page.GetComponentsInChildren<FractalGestureInput>(false)) if (g.HasTarget && g.IsMandelbrotView == mandelbrot) return g;
            return null;
        }

        OrbitGestureInput Orbit3D() {
            var l = ResponsiveLayout.Instance;
            var page = l != null ? l.GetPage(YafePage.Gpu3D) : null;
            return page != null ? page.GetComponentInChildren<OrbitGestureInput>(false) : null;
        }

        // dx, dy: parts of the shown view (to the right, up). zoom: the factor of the view size (below 1 goes in).
        void MoveView(float dx, float dy, float zoom, bool look = false) {
            if (focusedView == FocusView.Three) {
                var o = Orbit3D();
                var c = o != null ? o.ActiveController() : null;
                if (c == null) return;
                if (look) c.Look(dx * 60f, -dy * 60f);
                else if (dx != 0f || dy != 0f) c.Orbit(o.pivot, dx * 90f, -dy * 90f);
                if (zoom != 1f) c.Dolly(o.pivot, 1f / zoom);
                return;
            }
            var g = Gesture(focusedView == FocusView.Mandelbrot);
            if (g == null) return;
            var w = g.Target.GetWindow();
            Rect crop = ViewCrop.Get(g);
            double side = Math.Min(crop.width, crop.height);
            w.cx += dx * 2.0 * w.hx * side;
            w.cy += dy * 2.0 * w.hy * side;
            w.hx *= zoom;
            w.hy *= zoom;
            g.Target.SetWindow(g.Target.ClampWindow(w), true);
        }

        void ResetFocusedView() {
            if (focusedView == FocusView.Mandelbrot || focusedView == FocusView.Julia) {
                var g = Gesture(focusedView == FocusView.Mandelbrot);
                if (g != null) g.Target.Reset();
            } else ResetView();
        }

        // ---- keys ----

        static bool Down(KeyCode k) { return UnityEngine.Input.GetKeyDown(k); }
        static bool Held(KeyCode k) { return UnityEngine.Input.GetKey(k); }
        static bool Shift { get { return Held(KeyCode.LeftShift) || Held(KeyCode.RightShift); } }
        static bool PlusHeld { get { return Held(KeyCode.Plus) || Held(KeyCode.KeypadPlus) || Held(KeyCode.Equals); } }
        static bool MinusHeld { get { return Held(KeyCode.Minus) || Held(KeyCode.KeypadMinus); } }

        // Every frame: the keys that act while they are down. Returns true when the focus took the key of this frame.
        bool FocusKeys() {
            if (Down(KeyCode.Tab)) {
                if (Held(KeyCode.LeftAlt) || Held(KeyCode.LeftControl) || Held(KeyCode.LeftCommand)) return false;
                FocusStep(Shift ? -1 : 1);
                return true;
            }
            if (!KeyboardFocus) return false;
            if (TextFieldFocused()) return false;
            bool enter = Down(KeyCode.Return) || Down(KeyCode.KeypadEnter), space = Down(KeyCode.Space);
            // In a dialog BookmarkController takes Return (DialogView.SubmitKey asks FocusPress first).
            if ((enter && !DialogOpen) || space) { FocusPress(); return true; }
            if (focusedView != FocusView.None && !menuOpen && !DialogOpen) return ViewKeys();
            if (Down(KeyCode.R) && !menuOpen && !DialogOpen) { ResetView(); return true; }
            int dx = 0, dy = 0;
            if (Held(KeyCode.LeftArrow)) dx = -1; else if (Held(KeyCode.RightArrow)) dx = 1;
            else if (Held(KeyCode.UpArrow)) dy = 1; else if (Held(KeyCode.DownArrow)) dy = -1;
            if (dx != 0 || dy != 0) {
                bool first = Down(KeyCode.LeftArrow) || Down(KeyCode.RightArrow) || Down(KeyCode.UpArrow) || Down(KeyCode.DownArrow);
                if (!first && Time.unscaledTime < nextRepeat) return false;
                bool slider = focused != null && focused.ClassListContains("tk-track");
                nextRepeat = Time.unscaledTime + (first ? 0.4f : slider ? 0.04f : 0.09f);
                FocusArrow(dx, dy, Shift);
                return true;
            }
            CommitNudge();
            int page = Down(KeyCode.PageUp) ? 1 : Down(KeyCode.PageDown) ? -1 : 0;
            int end = Down(KeyCode.Home) ? -1 : Down(KeyCode.End) ? 1 : 0;
            if (page == 0 && end == 0) return false;
            if (Panel == ShellPanel.Help) { ScrollHelp(end != 0 ? end * 1e6f : -page * helpScroll.contentViewport.layout.height * 0.9f); return true; }
            if (focused != null && focused.ClassListContains("tk-track")) {
                var s = focused.GetFirstAncestorOfType<TkSlider>();
                if (end != 0) s.NudgeToEnd(end); else s.Nudge(page, true);
                s.CommitNudge();
                return true;
            }
            return false;
        }

        // The view with the focus: smooth on the GPU pages, in steps on the CPU page (each step draws the image again).
        bool ViewKeys() {
            bool letters = Page != YafePage.Gpu3D;   // W A S D move the 3D camera in SimpleCameraController
            float dx = (Held(KeyCode.RightArrow) || (letters && Held(KeyCode.D)) ? 1f : 0f) - (Held(KeyCode.LeftArrow) || (letters && Held(KeyCode.A)) ? 1f : 0f);
            float dy = (Held(KeyCode.UpArrow) || (letters && Held(KeyCode.W)) ? 1f : 0f) - (Held(KeyCode.DownArrow) || (letters && Held(KeyCode.S)) ? 1f : 0f);
            float zoom = (PlusHeld ? 1f : 0f) - (MinusHeld ? 1f : 0f);
            OrbitTool.ViewKeyHeld = focusedView == FocusView.Julia
                && ((OrbitTool.Enabled && (Held(KeyCode.Return) || Held(KeyCode.KeypadEnter) || Held(KeyCode.Space))) || (Page == YafePage.Cpu2D && Held(KeyCode.P)));
            if (Down(KeyCode.R)) { ResetFocusedView(); return true; }
            if (focusedView == FocusView.Three) {
                int speed = Down(KeyCode.PageUp) ? 1 : Down(KeyCode.PageDown) ? -1 : 0;
                if (speed != 0) { var o = Orbit3D(); var c = o != null ? o.ActiveController() : null; if (c != null) c.boost += speed * 0.5f; return true; }
            }
            if (dx == 0f && dy == 0f && zoom == 0f) { nextRepeat = 0f; return false; }
            if (Page == YafePage.Cpu2D) {
                if (Time.unscaledTime < nextRepeat) return false;
                nextRepeat = Time.unscaledTime + (nextRepeat == 0f ? 0.4f : 0.2f);
                MoveView(dx * 0.12f, dy * 0.12f, zoom == 0f ? 1f : zoom > 0f ? 0.8f : 1.25f);
                return false;
            }
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime) * (Shift && Page != YafePage.Gpu3D ? 2.5f : 1f);
            MoveView(dx * dt * 0.6f, dy * dt * 0.6f, Mathf.Exp(-zoom * dt * 1.2f), Shift && Page == YafePage.Gpu3D);
            return false;   // M, K, F and the other shortcuts still work with an arrow down
        }

        // ---- every frame ----

        VisualElement PanelRoot() {
            if (Panel == ShellPanel.None) return null;
            if (ShellLayout.IsCompact(Class)) return sheet;
            switch (Panel) {
                case ShellPanel.Options: case ShellPanel.Palette: return inspector;
                case ShellPanel.Export: return exportPopover;
                case ShellPanel.Help: return helpCard;
                case ShellPanel.Settings: return settingsCard;
                case ShellPanel.Welcome: return welcomePopover;
                default: return null;
            }
        }

        int Level() { return menuOpen || DialogOpen ? 2 : Panel != ShellPanel.None ? 1 : 0; }

        string Scope() { return menuOpen ? "menu" : DialogOpen ? "dialog" : Panel.ToString(); }

        void RememberScope() { focusScope = Scope(); focusLevel = Level(); sidebarWasOpen = SidebarOpen; }

        bool FocusAlive { get { return focused != null && focused.panel != null && IsShown(focused); } }

        // A press on a control goes through the panel; a press on a fractal does not, so the pointer is asked here too.
        static bool PointerPressed() {
            for (int i = 0; i < 3; i++) if (UnityEngine.Input.GetMouseButtonDown(i)) return true;
            for (int i = 0; i < UnityEngine.Input.touchCount; i++) if (UnityEngine.Input.GetTouch(i).phase == TouchPhase.Began) return true;
            return false;
        }

        void UpdateFocus() {
            if (KeyboardFocus && PointerPressed()) ClearFocus();
            if (KeyboardFocus) FollowScope();
            DrawFocus();
        }

        void FollowScope() {
            string scope = Scope();
            int level = Level();
            if (scope != focusScope) {
                if (level == 2 && focusLevel < 2) panelUnder = Panel.ToString();
                if (level > focusLevel) { for (int i = focusLevel; i < level; i++) openers[i] = focused != null ? focused.name : ""; focusWait = 40; }
                else if (level == focusLevel) focusWait = level > 0 ? 40 : 0;
                else if (level == 1 && scope != panelUnder) focusWait = 40;   // a row of the menu opened this panel
                else {
                    focusWait = 0;
                    if (!FocusAlive) ReturnTo(openers[level]);
                }
                focusScope = scope;
                focusLevel = level;
            } else if (SidebarOpen != sidebarWasOpen && Class == SizeClass.Regular) {
                if (SidebarOpen) focusWait = 40; else ReturnTo(sidebarButton.name);
            }
            if (focusWait > 0) {
                // A panel that has just opened has its layout one or two frames later.
                focusWait--;
                var into = level == 2 ? ScopeRoot() : SidebarOpen != sidebarWasOpen ? sidebar : PanelRoot();
                var stops = into != null ? Stops(level == 2 ? into : root) : new List<Stop>();
                int i = into != null ? FirstIn(stops, into) : -1;
                if (i >= 0) { focusWait = 0; sidebarWasOpen = SidebarOpen; if (!TextFieldFocused()) SetFocus(stops[i]); else { focused = (VisualElement)root.panel.focusController.focusedElement; focusedView = FocusView.None; focusedName = focused.name; } }
                return;
            }
            sidebarWasOpen = SidebarOpen;
            if (focused == null || FocusAlive) { focusLost = 0; if (Immersive && focused != null) FocusMainView(); return; }
            // The control is not there any more (a list, the options, or all controls after a change of the language were
            // built again): the new one with its name. It has its layout some frames later.
            if (FindStop(focusedName) == null && ++focusLost < 20) return;
            focusLost = 0;
            ReturnTo(focusedName);
        }

        void ReturnTo(string name) {
            var e = string.IsNullOrEmpty(name) ? null : FindStop(name);
            if (e != null) { SetFocus(new Stop { e = e }); return; }
            var stops = Stops(ScopeRoot());
            var p = PanelRoot();
            int i = p != null ? FirstIn(stops, p) : -1;
            if (i >= 0) SetFocus(stops[i]); else FocusMainView();
        }

        VisualElement FindStop(string name) {
            VisualElement found = null;
            ScopeRoot()?.Query<VisualElement>(name).ForEach(e => { if (found == null && IsStop(e)) found = e; });
            return found;
        }

        void FocusMainView() {
            var v = Page == YafePage.Gpu3D ? FocusView.Three : ShellLayout.ForClass(Mode, Class) == ViewMode.Julia ? FocusView.Julia : FocusView.Mandelbrot;
            SetFocus(new Stop { view = v });
        }

        // The ring around the control or the view, and the name of an icon button next to it. One element that follows the
        // focus: no control changes its size, and the dark edge shows it on a light fractal.
        void DrawFocus() {
            bool on = KeyboardFocus && (focused == null || FocusAlive);
            Tk.SetShown(focusRing, on);
            Rect r = Rect.zero;
            if (on) {
                if (focused != null) r = Grow(focused.worldBound, 3f);
                else r = Grow(focusedView == FocusView.Mandelbrot ? cellM : focusedView == FocusView.Julia ? cellJ : cellStage, -3f);
                r = Rect.MinMaxRect(Mathf.Max(r.xMin, 2f), Mathf.Max(r.yMin, 2f), Mathf.Min(r.xMax, ScreenPt.x - 2f), Mathf.Min(r.yMax, ScreenPt.y - 2f));
                Tk.Place(focusRing, r.xMin, r.yMin, null, null, Mathf.Max(8f, r.width), Mathf.Max(8f, r.height));
                Tk.SetShown(focusCross, focusedView == FocusView.Mandelbrot || (focusedView == FocusView.Julia && OrbitTool.Enabled));
            }
            string tip = on ? (focused != null ? focused.tooltip : ViewTip()) : HoverTip(out r);
            Tk.SetShown(focusTip, !string.IsNullOrEmpty(tip));
            if (string.IsNullOrEmpty(tip)) return;
            if (focusTipLabel.text != tip) focusTipLabel.text = tip;
            focusTip.style.maxWidth = Mathf.Min(420f, ScreenPt.x - 24f);
            Vector2 size = focusTip.layout.size;
            if (float.IsNaN(size.x)) size = Vector2.zero;
            float x = Mathf.Clamp(r.center.x - size.x * 0.5f, SafePt.xMin + 8f, Mathf.Max(SafePt.xMin + 8f, SafePt.xMax - size.x - 8f));
            float y = r.yMax + 6f;
            if (on && focused == null) y = Mathf.Max(SafePt.yMin, r.yMin) + 72f;             // inside the view, under the islands
            else if (y + size.y > SafePt.yMax - 4f) y = r.yMin - size.y - 6f;
            Tk.Place(focusTip, x, y, null, null);
        }

        static Rect Grow(Rect r, float by) { return new Rect(r.x - by, r.y - by, r.width + 2f * by, r.height + 2f * by); }

        string ViewTip() {
            if (focusedView == FocusView.Three) return Loc.T("Arrows: turn around the fractal. + and −: closer or further away.");
            if (focusedView == FocusView.Mandelbrot) return Loc.T("Mandelbrot. Arrows: move. + and −: zoom. Enter: Julia constant at the centre.");
            return Loc.T(OrbitTool.Enabled ? "Julia. Arrows: move. + and −: zoom. Enter: orbit of the centre." : "Julia. Arrows: move. + and −: zoom.");
        }

        // The name of the button under a pointer that rests on it.
        string HoverTip(out Rect r) {
            r = Rect.zero;
            if (Touch || root.panel == null || UnityEngine.Input.GetMouseButton(0)) { hovered = null; return null; }
            Vector2 m = UnityEngine.Input.mousePosition;
            var e = root.panel.Pick(RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(m.x, Screen.height - m.y)));
            while (e != null && string.IsNullOrEmpty(e.tooltip)) e = e.hierarchy.parent;
            if (e != hovered) { hovered = e; hoverSince = Time.unscaledTime; }
            if (e == null || Time.unscaledTime - hoverSince < 0.6f) return null;
            r = e.worldBound;
            return e.tooltip;
        }
    }
}
