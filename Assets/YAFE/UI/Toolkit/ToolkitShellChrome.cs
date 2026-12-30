using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The controls of the shell and their layout per size class, as in the approved mockups (src/app.js: compact() and
    // regular()). Positions that depend on the safe area are inline styles; looks are in YafeShell.uss.
    public partial class ToolkitShell {

        static readonly Color ChipColour = new Color(14f / 255f, 22f / 255f, 49f / 255f, 0.80f);
        const string Dim = "#AEB9DD";
        const string Sep = "<color=#AEB9DD>  ·  </color>";

        // compact
        VisualElement navBar, navIn, pageButton, toolbar, toolbarIn, hud, statusButton, pip, rotateCompact;
        Label pageLabel, statusLabel, pipLabel;
        readonly Dictionary<string, VisualElement> tabs = new Dictionary<string, VisualElement>();
        // sheet and phone side panel
        VisualElement sheet, grab, grabHit, sheetHead, sheetClose, sheetBody;
        TkSegmented sheetTabs;
        Label sheetTitle;
        bool sheetDragging, dragMoved;
        float dragStartY, dragStartH, dragLastY, dragLastT, dragVelocity;
        // regular
        VisualElement islandLeft, sidebarButton, leftSep, pageButtonRegular, islandRight, exportButton, colourButton, inspectorButton;
        VisualElement bottomHud, readoutChip, modeIsland, rotateButton, juliaChip, inspector, inspectorHead, inspectorPalHead, inspectorBody, sidebar, exportPopover;
        TkSegmented pagesSeg, modeSeg, inspectorTabs;
        Label pageLabelRegular, readoutLabel, juliaLabel, savedCount, paletteCount;
        // menu and toast
        VisualElement scrim, menu, toast;
        Label toastLabel;
        bool menuOpen;
        VisualElement moreButton;   // compact nav bar
        float toastUntil, quietUntil;
        int toastLogCount = -1;

        // ---- build ----

        void BuildChrome() {
            quietUntil = Time.unscaledTime + 4f;
            panelLayer.AddToClassList("tk-chrome");
            BuildCompact();
            BuildSheet();
            BuildLibrary();
            BuildExport();
            BuildRegular();
            BuildWelcome();
            BuildPaletteEditor();
            BuildHelp();
            BuildSettings();
            toast = Tk.Pass("Tk Toast", "tk-toast", "tk-faded");
            toastLabel = Tk.Text("");
            toastLabel.enableRichText = false;   // a message can have a name from outside the app (a link, a file)
            toast.Add(toastLabel);
            overlayLayer.Add(toast);
            Tk.SetShown(toast, false);
        }

        void BuildCompact() {
            navBar = Tk.El("Tk Nav Bar", "tk-navbar");
            navIn = Tk.Pass("In", "tk-in");
            pageButton = Tk.El("Tk Page Menu", "tk-pagebtn");
            pageLabel = Tk.Text("2D GPU");
            pageButton.Add(pageLabel);
            pageButton.Add(ToolkitIcons.Icon("chevd", "tk-s18"));
            Tk.OnClick(pageButton, () => OpenPageMenu(pageButton));
            navIn.Add(pageButton);
            navIn.Add(Tk.Pass("Spacer", "tk-spacer"));
            VisualElement more = null;
            navIn.Add(Tk.IconButton("Tk Help", "help", "Help", ToggleHelp, null));
            more = Tk.IconButton("Tk More", "more", "More", () => OpenMoreMenu(more), null);
            moreButton = more;
            navIn.Add(more);
            navBar.Add(navIn);
            chromeLayer.Add(navBar);

            hud = Tk.Pass("Tk Hud", "tk-hud");
            statusButton = Tk.El("Tk Readout", "tk-statusbtn");
            statusButton.Add(Tk.IconButton("Tk Reset", "reset", "Reset the view", ResetView));
            statusLabel = Tk.Text("");
            statusButton.Add(statusLabel);
            hud.Add(statusButton);
            hud.Add(Tk.Pass("Spacer", "tk-spacer"));
            pip = Tk.El("Tk PiP", "tk-pip");
            Tk.OnClick(pip, SwapViews);
            pip.tooltip = Loc.T("Swap Mandelbrot and Julia");
            var pipChip = Tk.Pass("Chip", "tk-chip");
            pipLabel = Tk.Text("Julia");
            pipChip.Add(pipLabel);
            pip.Add(pipChip);
            hud.Add(pip);
            rotateCompact = Tk.IconButton("Tk Rotate", "orbit", "Rotate the camera", ToggleRotate, null);
            rotateCompact.style.backgroundColor = ChipColour;
            rotateCompact.style.width = 44;
            rotateCompact.style.height = 44;
            hud.Add(rotateCompact);
            chromeLayer.Add(hud);

            toolbar = Tk.El("Tk Toolbar", "tk-toolbar");
            toolbarIn = Tk.Pass("In", "tk-in");
            AddTab("Options", "sliders", () => ToggleOptions(OptionSection.View));
            AddTab("Colour", "palette", () => ToggleOptions(OptionSection.Colour));
            AddTab("Saved", "bookmark", ToggleLibrary);
            AddTab("Share", "share", () => Share(false), () => Share(true));
            AddTab("Export", "export", ToggleExport);
            toolbar.Add(toolbarIn);
            chromeLayer.Add(toolbar);
        }

        void AddTab(string label, string icon, Action click, Action down = null) {
            var t = Tk.El("Tk Tab " + label, "tk-tab");
            t.Add(ToolkitIcons.Icon(icon));
            t.Add(Tk.Text(Loc.T(label)));
            Tk.OnClick(t, () => { ShellHaptics.Selection(); click(); }, down);
            toolbarIn.Add(t);
            tabs[label] = t;
        }

        void BuildSheet() {
            sheet = Tk.El("Tk Sheet", "tk-sheet");
            grab = Tk.Pass("Grab", "tk-grab");
            var bar = Tk.Pass("Bar", "tk-bar");
            bar.style.left = Length.Percent(50);
            bar.style.marginLeft = -18;
            grab.Add(bar);
            grabHit = Tk.El("Tk Sheet Grabber", "tk-hitzone", Tk.Hit);
            grabHit.style.left = Length.Percent(50);
            grabHit.style.marginLeft = -60;
            grabHit.RegisterCallback<PointerDownEvent>(DragDown);
            grabHit.RegisterCallback<PointerMoveEvent>(DragMove);
            grabHit.RegisterCallback<PointerUpEvent>(DragUp);
            grabHit.RegisterCallback<PointerCaptureOutEvent>(_ => { if (sheetDragging) FinishDrag(); });
            Tk.SetPress(grabHit, () => SetDetent(SheetDetent == Detent.Large ? Detent.Medium : Detent.Large));
            grabHit.tooltip = Loc.T("Height of the panel");
            grab.Add(grabHit);
            sheet.Add(grab);
            sheetHead = Tk.Pass("Head", "tk-shead");
            sheetTabs = new TkSegmented("Tk Sections", new[] { "View", "Colour", "Compute" }, null, "Tk Section");
            sheetTabs.Changed += i => SetTab(OptionsView.Tabs[i]);
            sheetHead.Add(sheetTabs);
            sheetTitle = Tk.Text("", "tk-ttl");
            sheetHead.Add(sheetTitle);
            sheetClose = Tk.IconButton("Tk Close", "close", "Close", ClosePanel);
            sheetHead.Add(sheetClose);
            sheet.Add(sheetHead);
            sheetBody = Tk.Pass("Body");
            sheetBody.style.flexGrow = 1;
            sheetBody.style.flexShrink = 1;
            sheet.Add(sheetBody);
            panelLayer.Add(sheet);
            Tk.SetShown(sheet, false);
        }

        void BuildRegular() {
            islandLeft = Tk.El("Tk Island Left", "tk-island");
            sidebarButton = Tk.IconButton("Tk Sidebar Button", "sidebar", "Library", ToggleSidebar);
            islandLeft.Add(sidebarButton);
            leftSep = Tk.Pass("Sep", "tk-sep");
            islandLeft.Add(leftSep);
            pagesSeg = new TkSegmented("Tk Pages", new[] { "2D CPU", "2D GPU", "3D" }, null, "Tk Page");
            pagesSeg.AddToClassList("tk-fit");
            pagesSeg.Changed += i => SelectPage((YafePage)(i + 1));
            islandLeft.Add(pagesSeg);
            pageButtonRegular = Tk.El("Tk Page Menu Regular", "tk-pagebtn");
            pageLabelRegular = Tk.Text("2D GPU");
            pageLabelRegular.style.fontSize = new StyleLength(StyleKeyword.Null);
            pageLabelRegular.AddToClassList("tk-t-b");
            pageButtonRegular.Add(pageLabelRegular);
            pageButtonRegular.Add(ToolkitIcons.Icon("chevd", "tk-s18"));
            Tk.OnClick(pageButtonRegular, () => OpenPageMenu(pageButtonRegular));
            islandLeft.Add(pageButtonRegular);
            helpButtonRegular = Tk.IconButton("Tk Help Button", "help", "Help (F1)", ToggleHelp);
            islandLeft.Add(helpButtonRegular);
            settingsButton = Tk.IconButton("Tk Settings Button", "settings", "Settings", ToggleSettings);
            islandLeft.Add(settingsButton);
            chromeLayer.Add(islandLeft);

            islandRight = Tk.El("Tk Island Right", "tk-island");
            islandRight.Add(Tk.IconButton("Tk Reset View", "reset", "Reset the view", ResetView));
            islandRight.Add(Tk.IconButton("Tk Share", "share", "Share", () => Share(false), "tk-s20", () => Share(true)));
            islandRight.Add(Tk.IconButton("Tk Save View", "bookmarkplus", "Save this view", SaveView));
            BuildExportButton();
            islandRight.Add(exportButton);
            islandRight.Add(Tk.Pass("Sep", "tk-sep"));
            colourButton = Tk.IconButton("Tk Colour", "palette", "Colour", () => ToggleOptions(OptionSection.Colour));
            islandRight.Add(colourButton);
            inspectorButton = Tk.IconButton("Tk Inspector Button", "inspector", "Options", ToggleInspector);
            islandRight.Add(inspectorButton);
            chromeLayer.Add(islandRight);

            bottomHud = Tk.Pass("Tk Bottom Hud", "tk-hud");
            readoutChip = Tk.Pass("Tk Readout Chip", "tk-chip");
            readoutLabel = Tk.Text("");
            readoutChip.Add(readoutLabel);
            modeIsland = Tk.El("Tk Mode Island", "tk-island");
            modeIsland.style.position = Position.Relative;
            modeSeg = new TkSegmented("Tk Modes", new[] { "Both", "Mandelbrot", "Julia" }, new[] { "split", null, null }, "Tk Mode");
            modeSeg.AddToClassList("tk-fit");
            modeSeg.Changed += i => SetMode((ViewMode)i);
            modeIsland.Add(modeSeg);
            rotateButton = Tk.IconButton("Tk Rotate Camera", "orbit", "Rotate the camera", ToggleRotate);
            modeIsland.Add(rotateButton);
            bottomHud.Add(readoutChip);
            bottomHud.Add(modeIsland);
            chromeLayer.Add(bottomHud);

            juliaChip = Tk.Pass("Tk Julia Chip", "tk-chip");
            juliaLabel = Tk.Text("");
            juliaChip.Add(juliaLabel);
            chromeLayer.Add(juliaChip);

            inspector = Tk.El("Tk Inspector", "tk-panel", "tk-right");
            var ih = Tk.Pass("Head", "tk-phead");
            inspectorHead = ih;
            inspectorTabs = new TkSegmented("Tk Inspector Sections", new[] { "View", "Colour", "Compute" }, null, "Tk Inspector Section");
            inspectorTabs.Changed += i => SetTab(OptionsView.Tabs[i]);
            ih.Add(inspectorTabs);
            ih.Add(Tk.IconButton("Tk Inspector Close", "close", "Close", ClosePanel));
            inspector.Add(ih);
            inspectorPalHead = Tk.Pass("Palette Head", "tk-phead");
            inspector.Add(inspectorPalHead);
            inspectorBody = Tk.Pass("Body");
            inspectorBody.style.flexGrow = 1;
            inspectorBody.style.flexShrink = 1;
            inspector.Add(inspectorBody);
            panelLayer.Add(inspector);

            sidebar = Tk.El("Tk Sidebar", "tk-panel", "tk-left");
            var sh = Tk.Pass("Head", "tk-phead");
            sh.Add(Tk.Text("YAFE", "tk-wordmark"));
            var sbOn = Tk.IconButton("Tk Sidebar Close", "sidebar", "Close the library", ToggleSidebar);
            Tk.SetOn(sbOn, true);
            sh.Add(sbOn);
            sidebar.Add(sh);
            var sv = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Library Scroll" };
            sv.AddToClassList("tk-scroll");
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            var cap = Tk.Text(Loc.T("Library").ToUpperInvariant(), "tk-cap");
            cap.style.marginTop = 4;
            cap.style.marginBottom = 4;
            sv.Add(cap);
            LibraryRows(sv);
            sidebar.Add(sv);
            panelLayer.Add(sidebar);

            exportPopover = Tk.El("Tk Export Popover", "tk-menu", "tk-epop");
            panelLayer.Add(exportPopover);

            foreach (var e in new[] { islandLeft, islandRight, bottomHud, juliaChip, inspector, sidebar, exportPopover }) Tk.SetShown(e, false);
        }

        VisualElement LibraryRow(string name, string icon, string label, out Label count, Action click) {
            var r = Tk.El(name, "tk-srow");
            r.Add(ToolkitIcons.Icon(icon, "tk-s20"));
            r.Add(Tk.Text(Loc.T(label)));
            count = Tk.Text("", "tk-n");
            r.Add(count);
            Tk.OnClick(r, click);
            return r;
        }

        // ---- actions of the controls ----

        void ToggleOptions(OptionSection tab) {
            if (Panel == ShellPanel.Options && Tab == OptionsView.TabOf(tab)) ClosePanel();
            else OpenOptions(tab);
        }

        void ToggleInspector() {
            if (Panel == ShellPanel.Options) ClosePanel();
            else OpenOptions(Tab);
        }

        void ToggleExport() {
            if (Panel == ShellPanel.Export) ClosePanel();
            else OpenExport();
        }

        static string PageName(YafePage p) {
            switch (p) {
                case YafePage.Cpu2D: return "2D CPU";
                case YafePage.Gpu2D: return "2D GPU";
                case YafePage.Gpu3D: return "3D";
                default: return "YAFE";
            }
        }

        void OpenPageMenu(VisualElement anchor) {
            OpenMenu(anchor, new[] { "2D CPU", "2D GPU", "3D" }, (int)Page - 1, i => SelectPage((YafePage)(i + 1)));
        }

        void OpenMoreMenu(VisualElement anchor) {
            var items = new List<string> { "Copy link", "Saved views", "Gallery of famous places", "Settings" };
            var acts = new List<Action> { () => { Share(true); Share(false); }, () => OpenLibrary(LibrarySection.Saved), () => OpenLibrary(LibrarySection.Gallery), OpenSettings };
            if (!Application.isMobilePlatform) {
                items.Add(Screen.fullScreen ? "Leave full screen" : "Full screen");
                acts.Add(() => Screen.fullScreen = !Screen.fullScreen);
            }
            OpenMenu(anchor, items, -1, i => acts[i]());
        }

        // The shell menu (page menu, dropdown rows): under the anchor, inside the safe area; a press outside closes it.
        // down(i): the press of item i (browser actions that need the gesture: the file dialog of Import).
        // isChecked(i): more items with a check mark (settings that are on).
        // choices are keys (LocTable) and name the elements; display gives the shown text when a choice is not a key.
        bool OpenMenu(VisualElement anchor, IList<string> choices, int selected, Action<int> pick, Action<int> down = null, Func<int, bool> isChecked = null, Func<string, string> display = null) {
            CloseMenu();
            if (choices == null || choices.Count == 0) return false;
            scrim = Tk.El("Tk Menu Scrim", "tk-scrim");
            scrim.RegisterCallback<PointerDownEvent>(e => { CloseMenu(); e.StopPropagation(); });
            menu = Tk.El("Tk Menu", "tk-menu");
            var sv = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Menu Scroll" };
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.style.flexGrow = 1;
            var texts = new List<Label>();
            for (int i = 0; i < choices.Count; i++) {
                int index = i;
                var item = Tk.El("Tk Menu Item " + choices[i], "tk-menu-item");
                var ck = Tk.Pass("Check", "tk-ck");
                if (i == selected || (isChecked != null && isChecked(i))) ck.Add(ToolkitIcons.Icon("check", "tk-s20"));
                item.Add(ck);
                var text = Tk.Text(display != null ? display(choices[i]) : Loc.T(choices[i]));
                texts.Add(text);
                item.Add(text);
                Tk.OnClick(item, () => { CloseMenu(); pick(index); }, down != null ? () => down(index) : (Action)null);
                sv.Add(item);
            }
            menu.Add(sv);
            float rowH = Touch ? 48f : 36f;
            float longest = 0f;
            foreach (var t in texts) longest = Mathf.Max(longest, t.text.Length);
            // The width comes from the number of characters: the texts have no size before the layout. A menu that needs
            // more gets the measured width one frame later.
            float widest = Mathf.Min(360f, SafePt.width - 16f);
            float w = Mathf.Clamp(longest * (Touch ? 9.5f : 8.5f) + 72f, 200f, widest);
            float h = Mathf.Min(choices.Count * rowH + 10f, SafePt.height * 0.6f);
            Rect a = anchor.worldBound;
            float x = Mathf.Clamp(a.xMax - w, SafePt.xMin + 8f, SafePt.xMax - w - 8f);
            if (a.center.x < ScreenPt.x * 0.5f) x = Mathf.Clamp(a.xMin, SafePt.xMin + 8f, SafePt.xMax - w - 8f);
            float y = a.yMax + 4f;
            if (y + h > SafePt.yMax - 8f) y = Mathf.Max(SafePt.yMin + 8f, a.yMin - 4f - h);
            Tk.Place(menu, x, y, null, null, w, h);
            var opened = menu;
            opened.schedule.Execute(() => {
                float need = 0f;
                foreach (var t in texts) need = Mathf.Max(need, t.MeasureTextSize(t.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x);
                float fit = Mathf.Clamp(Mathf.Ceil(need) + 62f, 200f, widest);   // the check mark, the paddings and the border
                if (fit <= w) return;
                opened.style.width = fit;
                opened.style.left = Mathf.Clamp(a.center.x < ScreenPt.x * 0.5f ? a.xMin : a.xMax - fit, SafePt.xMin + 8f, SafePt.xMax - fit - 8f);
            });
            overlayLayer.Add(scrim);
            overlayLayer.Add(menu);
            menuOpen = true;
            if (selected >= 0) sv.schedule.Execute(() => { if (sv.contentContainer.childCount > selected) sv.ScrollTo(sv.contentContainer[selected]); });
            return true;
        }

        float menuClosedAt = -10f;

        void CloseMenu() {
            if (menuOpen) menuClosedAt = Time.unscaledTime;
            if (scrim != null) scrim.RemoveFromHierarchy();
            if (menu != null) menu.RemoveFromHierarchy();
            scrim = menu = null;
            menuOpen = false;
        }

        // ---- layout ----

        void Relayout() {
            bool compact = ShellLayout.IsCompact(Class), land = Class == SizeClass.CompactHeight;
            root.EnableInClassList("tk-touch", Touch);
            root.EnableInClassList("tk-pointer", !Touch);
            root.EnableInClassList("tk-land", land);
            root.EnableInClassList("tk-narrow", ScreenPt.x < 350f);
            float W = ScreenPt.x, H = ScreenPt.y;
            float sat = SafePt.yMin, sab = Mathf.Max(0f, H - SafePt.yMax), sal = SafePt.xMin, sar = Mathf.Max(0f, W - SafePt.xMax);
            var page = Page;
            bool fractal = page != YafePage.Welcome;
            bool shown = ChromeShown && fractal;

            // Immersive: the controls fade out in 160 ms, then stop taking the pointer.
            foreach (var layer in new[] { chromeLayer, panelLayer }) {
                if (!shown) { layer.style.visibility = Visibility.Hidden; continue; }
                if (Immersive) {
                    layer.AddToClassList("tk-faded");
                    var l = layer;
                    l.schedule.Execute(() => { if (Immersive) l.style.visibility = Visibility.Hidden; }).StartingIn((long)ShellLayout.FadeMs + 10);
                } else {
                    layer.style.visibility = Visibility.Visible;
                    layer.RemoveFromClassList("tk-faded");
                }
            }
            if (!shown || Immersive) CloseMenu();

            Tk.SetOn(settingsButton, Panel == ShellPanel.Settings);
            pageLabel.text = PageName(page);
            pageLabelRegular.text = PageName(page);
            pagesSeg.Select((int)page - 1, false);
            for (int i = 0; i < OptionsView.Tabs.Length; i++) {
                string t = Loc.T(OptionsView.TabTitle(OptionsView.Tabs[i], page));
                sheetTabs.SetLabel(i, t);
                inspectorTabs.SetLabel(i, t);
            }
            int tabIndex = Array.IndexOf(OptionsView.Tabs, Tab);
            sheetTabs.Select(tabIndex, false);
            inspectorTabs.Select(tabIndex, false);
            var mode = ShellLayout.ForClass(Mode, Class);
            modeSeg.Select((int)mode, false);
            bool colourOn = (Panel == ShellPanel.Options && Tab == OptionSection.Colour) || Panel == ShellPanel.Palette;
            Tk.SetOn(tabs["Options"], Panel == ShellPanel.Options && Tab != OptionSection.Colour);
            Tk.SetOn(tabs["Colour"], colourOn);
            Tk.SetOn(tabs["Saved"], Panel == ShellPanel.Library);
            Tk.SetOn(tabs["Export"], Panel == ShellPanel.Export);
            Tk.SetOn(helpButtonRegular, Panel == ShellPanel.Help);
            Tk.SetOn(colourButton, colourOn);
            Tk.SetOn(inspectorButton, Panel == ShellPanel.Options);
            Tk.SetOn(exportButton, Panel == ShellPanel.Export);
            pipLabel.text = mode == ViewMode.Julia ? "Mandelbrot" : "Julia";

            if (compact) LayoutCompact(W, H, sat, sab, sal, sar, land, page);
            else LayoutRegular(W, H, sat, sab, sal, sar, page);
            UpdateFollowers();
        }

        void LayoutCompact(float W, float H, float sat, float sab, float sal, float sar, bool land, YafePage page) {
            foreach (var e in new[] { islandLeft, islandRight, bottomHud, juliaChip, inspector, sidebar, exportPopover, helpCard, settingsCard }) Tk.SetShown(e, false);
            Tk.SetShown(navBar, true);
            bool open = Panel != ShellPanel.None;
            float tb = land ? 44f : 56f;
            float side = ShellLayout.SidePanelWidth + sar;

            Tk.Place(navBar, 0f, 0f, 0f, null, null, sat + 44f);
            navIn.style.marginTop = sat;
            navIn.style.paddingLeft = 6f + sal;
            navIn.style.paddingRight = 6f + (land && open ? side : sar);

            bool toolbarShown = !open || land;
            Tk.SetShown(toolbar, toolbarShown);
            Tk.Place(toolbar, 0f, null, 0f, 0f, null, tb + sab + 1f);
            toolbar.style.paddingLeft = sal;
            toolbar.style.paddingRight = land && open ? side : sar;
            foreach (var t in tabs.Values) {
                var l = t.Q<Label>();
                if (l != null) Tk.SetShown(l, !(land && open));
            }

            Tk.SetShown(sheet, open);
            bool opts = Panel == ShellPanel.Options, export = Panel == ShellPanel.Export, welcomeOn = Panel == ShellPanel.Welcome;
            bool lib = Panel == ShellPanel.Library, pal = Panel == ShellPanel.Palette, helpOn = Panel == ShellPanel.Help;
            bool settingsOn = Panel == ShellPanel.Settings;
            if (open) {
                if (opts) MoveOptionsTo(sheetBody);
                if (options.Scroll.parent == sheetBody) Tk.SetShown(options.Scroll, opts);
                Tk.SetShown(sheetTabs, opts);
                Tk.SetShown(sheetTitle, export || helpOn || settingsOn);
                sheetTitle.text = Loc.T(helpOn ? "Help" : settingsOn ? "Settings" : "Export");
                Tk.SetShown(sheetClose, !pal);
                if (land) {
                    sheet.RemoveFromClassList("tk-animate");
                    Tk.Place(sheet, null, 0f, 0f, 0f, side, null);
                    Tk.SetShown(grab, false);
                    sheetHead.style.paddingTop = 12f + sat;
                    sheetHead.style.paddingRight = 8f + sar;
                    SetSheetContentRight(16f + sar);
                } else {
                    if (!sheetDragging) {
                        sheet.AddToClassList("tk-animate");
                        float h = SheetHeightFor(Panel, H, sat, sab);
                        if (keepSheetHeight > 0f) {
                            sheet.RemoveFromClassList("tk-animate");
                            sheet.style.height = h;
                            sheet.schedule.Execute(() => sheet.AddToClassList("tk-animate"));
                        } else if (sheet.resolvedStyle.display != DisplayStyle.Flex || float.IsNaN(sheet.resolvedStyle.height) || sheet.resolvedStyle.height < 1f) {
                            // Opening: start from the bottom edge so the height eases in.
                            sheet.style.height = 0f;
                            sheet.schedule.Execute(() => sheet.style.height = h);
                        } else {
                            sheet.style.height = h;
                        }
                        sheet.style.position = Position.Absolute;
                        sheet.style.left = 0f;
                        sheet.style.right = 0f;
                        sheet.style.bottom = 0f;
                        sheet.style.top = new StyleLength(StyleKeyword.Auto);
                        sheet.style.width = new StyleLength(StyleKeyword.Auto);
                    }
                    Tk.SetShown(grab, true);
                    sheetHead.style.paddingTop = 0f;
                    sheetHead.style.paddingRight = 8f;
                    SetSheetContentRight(16f);
                }
                options.Scroll.contentContainer.style.paddingBottom = sab + 8f;
            } else {
                sheet.style.height = 0f;
            }
            LayoutLibraryCompact(open && lib, sab);
            LayoutExport(sheetBody, open && export);
            LayoutPalette(sheetHead, sheetBody, open && pal, sab, land ? sar : 0f);   // the side panel reaches the bottom edge too
            keepSheetHeight = 0f;
            LayoutHelp(true, open && helpOn, W, H, sat, sab, sal, sar);
            LayoutSettings(true, open && settingsOn, W, H, sat, sab, sal, sar);
            Tk.SetShown(sheetHead, Panel != ShellPanel.Welcome);   // the welcome has no tabs and no close (mockup i)
            LayoutWelcome(true, H, sab, sat, sar, land);

            // The hud sits above the sheet: a tall sheet (the large detent) leaves no room for it under the nav bar.
            bool hudRoom = !open || land || H - SheetHeightFor(Panel, H, sat, sab) - 12f - 44f >= sat + 44f + 8f;
            bool hudShown = !(land && open) && hudRoom && Panel != ShellPanel.Library && Panel != ShellPanel.Palette && Panel != ShellPanel.Help && !settingsOn;
            Tk.SetShown(hud, hudShown);
            Tk.Place(hud, 12f + sal, null, 12f + sar, tb + sab + 12f);
            bool d3 = page == YafePage.Gpu3D;
            float pipSize = land ? 88f : 104f;
            // A tall sheet (export on a small phone, the large detent) leaves no room for the PiP above it.
            bool pipRoom = !open || land || H - SheetHeightFor(Panel, H, sat, sab) - pipSize - 12f >= sat + 56f;
            Tk.SetShown(pip, !d3 && Panel != ShellPanel.Welcome && pipRoom);
            Tk.SetShown(rotateCompact, d3);
            pip.style.width = pipSize;
            pip.style.height = pipSize;
            pip.style.marginLeft = 12f;
        }

        // sal / sar: side insets (iPadOS windowed apps report the window controls in the safe area).
        void LayoutRegular(float W, float H, float sat, float sab, float sal, float sar, YafePage page) {
            foreach (var e in new[] { navBar, toolbar, hud, sheet }) Tk.SetShown(e, false);
            bool pointer = !Touch;
            float pw = ShellLayout.InspectorWidth(pointer), sw = ShellLayout.SidebarWidth(pointer);
            bool push = ShellLayout.Pushes(W);
            bool inspectorOn = Panel == ShellPanel.Options || Panel == ShellPanel.Palette;
            float right = inspectorOn ? pw + sar : 0f;
            float left = SidebarOpen ? sw + sal : 0f;
            float top = sat + 12f;
            float visW0 = W - left - right;
            bool d3 = page == YafePage.Gpu3D;

            Tk.SetShown(islandLeft, true);
            Tk.Place(islandLeft, (SidebarOpen ? left : sal) + 12f, top, null, null);
            Tk.SetShown(sidebarButton, !SidebarOpen);
            Tk.SetShown(leftSep, !SidebarOpen);
            // The page names and the two islands do not fit side by side below this width (iPad mini: 744 pt).
            bool narrowPages = visW0 < 780f;
            Tk.SetShown(pagesSeg, !narrowPages);
            Tk.SetShown(pageButtonRegular, narrowPages);

            Tk.SetShown(islandRight, true);
            Tk.Place(islandRight, null, top, (inspectorOn ? right : sar) + 12f, null);

            float visW = push ? W - left - right : W - right;
            bool narrow = visW < 700f;
            Tk.SetShown(bottomHud, Panel != ShellPanel.Welcome);
            Tk.Place(bottomHud, Mathf.Max(push ? left : 0f, sal) + 12f, null, Mathf.Max(right, sar) + 12f, sab + 12f);
            bottomHud.style.flexDirection = narrow ? FlexDirection.Column : FlexDirection.Row;
            bottomHud.style.alignItems = narrow ? Align.FlexStart : Align.FlexEnd;
            bottomHud.style.justifyContent = narrow ? Justify.FlexEnd : Justify.SpaceBetween;
            bottomHud.Clear();
            if (narrow) { bottomHud.Add(modeIsland); bottomHud.Add(readoutChip); }
            else { bottomHud.Add(readoutChip); bottomHud.Add(modeIsland); }
            readoutChip.style.marginTop = narrow ? 8f : 0f;
            readoutChip.style.height = pointer ? 28f : 32f;
            Tk.SetShown(modeSeg, !d3);
            Tk.SetShown(rotateButton, d3);

            Tk.SetShown(inspector, inspectorOn);
            Tk.SetShown(inspectorHead, Panel == ShellPanel.Options);
            Tk.SetShown(inspectorPalHead, Panel == ShellPanel.Palette);
            Tk.Place(inspector, null, 0f, 0f, 0f, pw + sar, null);
            inspector.style.paddingTop = sat;
            inspector.style.paddingBottom = sab;
            inspector.style.paddingRight = sar;
            Tk.SetShown(sidebar, SidebarOpen);
            Tk.Place(sidebar, 0f, 0f, null, 0f, sw + sal, null);
            sidebar.style.paddingTop = sat;
            sidebar.style.paddingBottom = sab;
            sidebar.style.paddingLeft = sal;
            if (SidebarOpen) { RefreshLibrary(); UpdateLibrary(); }

            Tk.SetShown(exportPopover, Panel == ShellPanel.Export);
            exportPopover.style.width = pointer ? 320f : 360f;
            exportPopover.style.maxHeight = H - top - 70f - sab;
            if (Panel == ShellPanel.Options) MoveOptionsTo(inspectorBody);
            options.Scroll.contentContainer.style.paddingRight = 16f;
            options.Scroll.contentContainer.style.paddingBottom = 8f;
            options.Scroll.contentContainer.style.paddingLeft = 16f;
            Tk.SetShown(options.Scroll, Panel == ShellPanel.Options);
            LayoutLibraryCompact(false, sab);
            LayoutExport(exportPopover, Panel == ShellPanel.Export);
            LayoutPalette(inspectorPalHead, inspectorBody, Panel == ShellPanel.Palette, sab);
            LayoutHelp(false, Panel == ShellPanel.Help, W, H, sat, sab, sal, sar);
            LayoutSettings(false, Panel == ShellPanel.Settings, W, H, sat, sab, sal, sar);
            LayoutWelcome(false, H, sab);
        }

        // Height of the phone sheet per panel (mockups): the large detent for the library; 64 % for the palette editor
        // (the fractal above it is the preview); max(medium, 560 + bottom inset) for the export; the welcome its own.
        float SheetHeightFor(ShellPanel p, float H, float sat, float sab) {
            float large = ShellLayout.LargeHeight(H, sat);
            if (p == ShellPanel.Welcome) return WelcomeHeight(H, sab);
            if (SheetDetent == Detent.Large || p == ShellPanel.Library || p == ShellPanel.Help) return large;
            if (p == ShellPanel.Settings) return SettingsHeight(large, sab);
            if (p == ShellPanel.Palette) return Mathf.Min(large, Mathf.Round(H * 0.64f));
            if (p == ShellPanel.Export) return Mathf.Max(ShellLayout.MediumHeight(H), Mathf.Min(large, 560f + sab));
            return ShellLayout.DetentHeight(SheetDetent, H, sat);
        }

        void SetSheetContentRight(float right) {
            foreach (var sv in new[] { options.Scroll, libraryGrid, exportScroll, paletteScroll, settingsScroll }) {
                if (sv != null) sv.contentContainer.style.paddingRight = right;
            }
        }

        void MoveOptionsTo(VisualElement parent) {
            if (options.Scroll.parent != parent) parent.Add(options.Scroll);
            if (Panel == ShellPanel.Options) {
                options.Scroll.contentContainer.style.paddingLeft = 16f;
            }
        }

        void RefreshLibrary() {
            var b = BookmarkController.Instance;
            savedCount.text = b != null && b.Store != null ? b.Store.Count.ToString(CultureInfo.InvariantCulture) : "";
            paletteCount.text = PaletteCount(Page).ToString(CultureInfo.InvariantCulture);
        }

        // Positions that follow other elements every frame: the hud above the moving sheet, the export popover under its
        // button.
        void UpdateFollowers() {
            if (ShellLayout.IsCompact(Class) && Class == SizeClass.Compact && Panel != ShellPanel.None && sheet.resolvedStyle.display == DisplayStyle.Flex) {
                float h = sheet.resolvedStyle.height;
                if (!float.IsNaN(h)) hud.style.bottom = h + 12f;
            } else if (ShellLayout.IsCompact(Class)) {
                float tb = Class == SizeClass.CompactHeight ? 44f : 56f;
                hud.style.bottom = tb + Mathf.Max(0f, ScreenPt.y - SafePt.yMax) + 12f;
            }
            PlaceIslands();
            if (Class == SizeClass.Regular && Panel == ShellPanel.Export) {
                Rect a = exportButton.worldBound;
                float w = exportPopover.resolvedStyle.width;
                if (!float.IsNaN(a.width) && !float.IsNaN(w)) {
                    exportPopover.style.position = Position.Absolute;
                    exportPopover.style.left = Mathf.Clamp(a.xMax - w + 4f, 12f, ScreenPt.x - w - 12f);
                    exportPopover.style.top = a.yMax + 12f;
                    exportPopover.style.maxHeight = Mathf.Max(160f, SafePt.yMax - a.yMax - 24f);
                }
            }
        }

        void PlaceIslands() {
            if (Class == SizeClass.Regular) {
                // Between an open sidebar and an open inspector the two islands do not fit in one line on an iPad mini:
                // the right one goes under the left one.
                Rect l = islandLeft.worldBound, r = islandRight.worldBound;
                if (l.width > 0f && r.width > 0f) islandRight.style.top = SafePt.yMin + 12f + (l.xMax + 8f > r.xMin ? l.height + 8f : 0f);
            }
        }

        void PlaceJuliaChip(ViewMode mode, Rect stage) {
            bool show = Class == SizeClass.Regular && mode == ViewMode.Both && Page != YafePage.Gpu3D && Page != YafePage.Welcome;
            Tk.SetShown(juliaChip, show);
            if (!show) return;
            ShellLayout.ViewCells(stage, true, out Rect a, out Rect b);
            Rect sq = ShellLayout.ContainSquare(b);
            bool portrait = stage.height > stage.width;
            float top = portrait ? sq.yMin + 12f : SafePt.yMin + 12f + (Touch ? 54f : 46f) + 8f;
            top = Mathf.Max(top, sq.yMin + 12f);
            Tk.Place(juliaChip, sq.xMin + 12f, top, null, null);
            UpdateFollowers();
        }

        // ---- sheet drag ----

        void DragDown(PointerDownEvent e) {
            if (Class != SizeClass.Compact) return;
            sheetDragging = true;
            dragMoved = false;
            grabHit.CapturePointer(e.pointerId);
            dragStartY = dragLastY = e.position.y;
            dragLastT = Time.unscaledTime;
            dragStartH = sheet.resolvedStyle.height;
            dragVelocity = 0f;
            sheet.RemoveFromClassList("tk-animate");
            e.StopPropagation();
        }

        void DragMove(PointerMoveEvent e) {
            if (!sheetDragging || !grabHit.HasPointerCapture(e.pointerId)) return;
            float y = e.position.y;
            if (Mathf.Abs(y - dragStartY) > 6f) dragMoved = true;
            float now = Time.unscaledTime, dt = now - dragLastT;
            if (dt > 1e-4f) dragVelocity = Mathf.Lerp(dragVelocity, -(y - dragLastY) / dt, Mathf.Clamp01(dt / 0.05f));
            dragLastY = y;
            dragLastT = now;
            float large = ShellLayout.LargeHeight(ScreenPt.y, SafePt.yMin);
            sheet.style.height = Mathf.Clamp(dragStartH - (y - dragStartY), 0f, large);
            e.StopPropagation();
        }

        void DragUp(PointerUpEvent e) {
            if (!sheetDragging) return;
            grabHit.ReleasePointer(e.pointerId);
            e.StopPropagation();
            FinishDrag();
        }

        void FinishDrag() {
            sheetDragging = false;
            sheet.AddToClassList("tk-animate");
            if (!dragMoved) {
                // A tap on the grabber steps between the detents.
                SheetDetent = SheetDetent == Detent.Large ? Detent.Medium : Detent.Large;
            } else {
                if (Time.unscaledTime - dragLastT > 0.08f) dragVelocity = 0f;
                var d = ShellLayout.Snap(sheet.resolvedStyle.height, dragVelocity, ScreenPt.y, SafePt.yMin);
                if (d == Detent.Closed) ClosePanel();
                else SheetDetent = d;
            }
            layoutKey = "";
        }

        // ---- read-outs ----

        // The read-out without the parts that change all the time (frames per second, samples): a screen reader starts to
        // read again each time that a value changes.
        string readoutVoice = "";

        static string JoinVoice(params string[] parts) { return Plain(string.Join(", ", Array.FindAll(parts, s => !string.IsNullOrEmpty(s)))); }

        void UpdateReadout(ResponsiveLayout layout) {
            var page = layout.ActivePage;
            if (page == YafePage.Welcome) return;
            var root3 = layout.GetPage(page);
            string fpsText = "";
            var fps = root3 != null ? root3.GetComponent<FPSDisplay>() : null;
            if (fps != null) {
                float f = fps.FramesPerSecond;
                if (f > 0f) fpsText = f.ToString(f >= 10f ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + Loc.T("fps");
            }
            if (page == YafePage.Gpu3D) {
                string type = OptionText("dropdown:Type Dropdown");
                SetReadout(new[] { type, fpsText }, new[] { type, fpsText });
                readoutVoice = JoinVoice(type);
                return;
            }
            var s = ViewLinkController.Read();
            if (s == null) return;
            bool julia = ShellLayout.ForClass(Mode, Class) == ViewMode.Julia;
            double? cx = julia ? s.jx : s.mx, cy = julia ? s.jy : s.my, half = julia ? s.jz : s.mz;
            string zoom = half.HasValue ? StatusText.Zoom(half.Value.ToString("R", CultureInfo.InvariantCulture)) : "";
            string it = s.iterations.HasValue ? s.iterations.Value.ToString(CultureInfo.InvariantCulture) + " " + Loc.T("it") : "";
            string centre = cx.HasValue && cy.HasValue ? Complex(cx.Value, cy.Value, 6) : "";
            string zoomFull = zoom.Length > 0 ? "<color=" + Dim + ">" + Loc.T("zoom") + "</color> " + zoom : "";
            readoutVoice = JoinVoice(centre, zoomFull, it);
            if (page == YafePage.Cpu2D) {
                string algorithm = OptionText("dropdown:Rendering Algorithm Dropdown");
                string state = CpuState(root3, julia);
                var cpu = PageOptions.For2D(root3) as CpuOptions;
                string backend = StatusText.CpuBackend(cpu == null || cpu.Parallel.On, YAFE.Compute.WebWorkerRenderer.IsAvailable ? YAFE.Compute.WebWorkerRenderer.WorkerCount : 0);
                var orbit = OrbitView(root3, julia);
                if (orbit != null) {
                    // Orbit image (mockup iphone15-c): "Buddhabrot · 45.8 M samples"; full: + iterations, backend, state.
                    var image = orbit.CurrentBuddhabrot;
                    string n = StatusText.Samples(image != null ? image.Samples : 0);
                    string name = algorithm.Length > 0 ? algorithm : "Buddhabrot";
                    if (orbit.BuddhabrotRunning && state.Length == 0) state = Loc.T("accumulating");
                    SetReadout(new[] { name, n }, new[] { name, n, it, backend, state });
                } else {
                    SetReadout(new[] { zoom, it, state }, new[] { centre, zoomFull, it, backend, state.Length > 0 ? state : algorithm });
                }
            } else {
                SetReadout(new[] { zoom, it }, new[] { centre, zoomFull, it, "GPU", fpsText });
            }
            if (s.cr.HasValue && s.ci.HasValue) juliaLabel.text = "Julia  <color=" + Dim + ">c = " + Complex(s.cr.Value, s.ci.Value, 4) + "</color>";
        }

        // The CPU view of the main fractal when it shows an orbit image (Buddhabrot and its variants), else null.
        static FractalCPU OrbitView(Transform root, bool julia) {
            if (root == null) return null;
            foreach (var f in root.GetComponentsInChildren<FractalCPU>(false)) {
                if (f.RenderOrbitMode == YAFE.Compute.BuddhabrotMode.None) continue;
                if ((f is JuliaCPU) == julia) return f;
            }
            return null;
        }

        static string CpuState(Transform root, bool julia) {
            if (root == null) return "";
            FractalCPU view = julia ? root.GetComponentInChildren<JuliaCPU>() : root.GetComponentInChildren<MandelbrotCPU>();
            if (view == null || view.RenderSerial == 0) return "";   // nothing drawn yet
            int p = Mathf.Clamp((int)(view.GetProgress() * 100f), 0, 100);
            return p >= 100 ? Loc.T("done") : p.ToString(CultureInfo.InvariantCulture) + " %";
        }

        string OptionText(string id) {
            var d = options != null ? options.Find(id) as DropdownOption : null;
            if (d == null || d.options == null || d.get == null) return "";
            var list = d.options();
            int i = d.get();
            return list != null && i >= 0 && i < list.Count ? d.Display(list[i]) : "";
        }

        static string Complex(double re, double im, int digits) {
            string f = "0." + new string('0', digits);
            string r = (re < 0 ? "−" : "") + Math.Abs(re).ToString(f, CultureInfo.InvariantCulture);
            string i = Math.Abs(im).ToString(f, CultureInfo.InvariantCulture);
            return r + (im < 0 ? " − " : " + ") + i + "i";
        }

        void SetReadout(string[] phone, string[] full) {
            string p = Join(phone), f = Join(full);
            if (statusLabel.text != p) statusLabel.text = p;
            if (readoutLabel.text != f) readoutLabel.text = f;
        }

        static string Join(string[] parts) {
            var sb = new StringBuilder();
            foreach (var part in parts) {
                if (string.IsNullOrEmpty(part)) continue;
                if (sb.Length > 0) sb.Append(Sep);
                sb.Append(part);
            }
            return sb.ToString();
        }

        void SyncButtons() {
            var rot = options != null ? options.Find("toggle:Automatic Cam Toggle") as ToggleOption : null;
            bool on = rot != null && rot.get != null && rot.get();
            Tk.SetOn(rotateButton, on);
            Tk.SetOn(rotateCompact, on);
            if (options != null && options.Built) {
                exportButton.EnableInClassList("tk-disabled", !options.Has(OptionSection.Export));
                colourButton.EnableInClassList("tk-disabled", !options.Has(OptionSection.Colour));
            }
            UpdateFollowers();
        }

        // ---- toast: the app messages (LogsController) that the old status bar showed ----

        void UpdateToast() {
            if (toastLogCount != LogsController.Count) {
                toastLogCount = LogsController.Count;
                string m = LogsController.LastMessage;
                if (Time.unscaledTime >= quietUntil && !string.IsNullOrEmpty(m) && ChromeShown) ShowToast(m);
            }
            if (toast.resolvedStyle.display == DisplayStyle.Flex && Time.unscaledTime > toastUntil) {
                if (!toast.ClassListContains("tk-faded")) toast.AddToClassList("tk-faded");
                if (Time.unscaledTime > toastUntil + 0.2f) Tk.SetShown(toast, false);
            }
        }

        void ShowToast(string text, bool warn = false) {
            toastLabel.text = text;
            toast.EnableInClassList("tk-warn", warn);
            float w = Mathf.Min(420f, ScreenPt.x - 32f);
            float top = ShellLayout.IsCompact(Class) ? SafePt.yMin + 44f + 12f : SafePt.yMin + 12f + 54f + 12f;
            Tk.Place(toast, (ScreenPt.x - w) * 0.5f, top, null, null, w, null);
            Tk.SetShown(toast, true);
            toast.RemoveFromClassList("tk-faded");
            toastUntil = Time.unscaledTime + 2.8f;
        }
    }
}
