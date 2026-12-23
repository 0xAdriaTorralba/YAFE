using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Export;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The export flow ([43] phase 2b M3, mockup state h, decision 5 of M2):
    //  - The options: View (Mandelbrot / Julia, 2D pages), Size (Screen, 1080p, 4K, 8K; sizes this platform cannot
    //    make are greyed with "desktop app only"), Format (PNG / JPG, 2D pages) and "Export 4K PNG".
    //  - iPad and desktop: a click on the export button of the island exports at once with the last settings; a hold
    //    or a right-click opens the options in a popover under the button.
    //  - Phone: the Export tab opens the options in the sheet.
    // The export itself is the page's (ExportListener, through its option descriptors):
    // in the browser a download starts from the press of the export button.
    public partial class ToolkitShell {

        ScrollView exportScroll;
        VisualElement exportView, exportSizes, exportGo, exportViewCap, exportFormatCap;
        TkSegmented exportViews, exportFormats;
        Label exportGoLabel, exportNote;
        readonly Dictionary<string, VisualElement> exportSizeRows = new Dictionary<string, VisualElement>();
        bool exportJulia, exportViewChosen;
        // The press on the island button: a hold opens the options.
        bool exportPressed, exportHoldDone;
        float exportPressTime;
        IVisualElementScheduledItem exportHold;
        string exportSizeSignature;

        public string ExportSizeId { get { return ExportSelection.Selected.Id; } }

        // ---- build ----

        void BuildExport() {
            exportView = Tk.Pass("Tk Export View", "tk-export");
            // Image or video. The view choice is for both; the rest is in imageView and videoView.
            exportKind = new TkSegmented("Tk Export Kinds", new[] { "Image", "Video" }, null, "Tk Export Kind");
            exportKind.Changed += i => { exportVideo = i == 1; SyncExport(); };
            exportView.Add(exportKind);
            exportViewCap = Tk.Text(Loc.T("View"), "tk-elab", "tk-elab-gap");
            exportView.Add(exportViewCap);
            exportViews = new TkSegmented("Tk Export Views", new[] { "Mandelbrot", "Julia" }, null, "Tk Export View");
            exportViews.Changed += i => { exportJulia = i == 1; exportViewChosen = true; SyncExport(); };
            exportView.Add(exportViews);
            imageView = Tk.Pass("Tk Image View", "tk-export");
            exportView.Add(imageView);
            imageView.Add(Tk.Text(Loc.T("Size"), "tk-elab", "tk-elab-gap"));
            exportSizes = Tk.Pass("Tk Export Sizes");
            imageView.Add(exportSizes);
            exportFormatCap = Tk.Text(Loc.T("Format"), "tk-elab", "tk-elab-gap");
            imageView.Add(exportFormatCap);
            exportFormats = new TkSegmented("Tk Export Formats", new[] { "PNG", "JPG" }, null, "Tk Export Format");
            exportFormats.Changed += PickFormat;
            imageView.Add(exportFormats);
            exportGo = Tk.Button("Tk Export Go", "Export", () => { var d = ExportButton(); if (d != null && ExportReady(false)) d.click?.Invoke(); }, true,
                () => { var d = ExportButton(); if (d != null && ExportReady(true)) d.pointerDown?.Invoke(); });
            exportGo.Insert(0, ToolkitIcons.Icon("export", "tk-s20"));
            exportGo.AddToClassList("tk-btn-wide");
            exportGo.AddToClassList("tk-btn-go");
            exportGoLabel = exportGo.Q<Label>();
            imageView.Add(exportGo);
            exportNote = Tk.Text("", "tk-enote");
            imageView.Add(exportNote);
            BuildVideo();
            exportView.Add(videoView);
            exportScroll = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Export Scroll" };
            exportScroll.AddToClassList("tk-scroll");
            exportScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            exportScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            exportScroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            exportScroll.Add(exportView);
            BuildSizeRows();
        }

        void BuildSizeRows() {
            exportSizes.Clear();
            exportSizeRows.Clear();
            var available = ExportSelection.Available;
            foreach (var p in ExportPresets.All) {
                bool can = available.Contains(p);
                // Decision 5 of M4: compact screens show only the sizes this device can export; regular screens show
                // the others greyed ("desktop app only").
                if (!can && ShellLayout.IsCompact(Class)) continue;
                var row = Tk.Pass("Tk Export Size " + p.Id, "tk-radio");
                var ck = Tk.Pass("Check", "tk-ck");
                row.Add(ck);
                row.Add(Tk.Text(ShownLabel(p), "tk-rname"));
                row.Add(Tk.Text(can ? Dims(p) : Loc.T("desktop app only"), "tk-px"));
                if (can) {
                    string id = p.Id;
                    Tk.OnClick(row, () => {
                        if (ExportSelection.Selected.Id != id) ShellHaptics.Selection();
                        ExportSelection.Select(id); Debug.Log("[Toolkit] export size " + id); SyncExport();
                    });
                } else {
                    row.AddToClassList("tk-disabled");
                }
                exportSizes.Add(row);
                exportSizeRows[p.Id] = row;
            }
            exportSizeSignature = SizeSignature();
        }

        static string ShortLabel(ExportPreset p) {
            int i = p.Label.IndexOf(" (", StringComparison.Ordinal);
            return i > 0 ? p.Label.Substring(0, i) : p.Label;
        }

        // "Screen" in the language in use; "1080p", "4K" and "8K" are the same in all.
        static string ShownLabel(ExportPreset p) { return p.IsScreen ? Loc.T("Screen") : ShortLabel(p); }

        string Dims(ExportPreset p) {
            if (!p.IsScreen) return p.Width.ToString(CultureInfo.InvariantCulture) + " × " + p.Height.ToString(CultureInfo.InvariantCulture);
            Vector2Int s = ScreenExportSize();
            return s.x > 0 ? s.x.ToString(CultureInfo.InvariantCulture) + " × " + s.y.ToString(CultureInfo.InvariantCulture) : Loc.T("as shown");
        }

        string SizeSignature() { return Page + "|" + Class + "|" + ExportSelection.Platform + "|" + (exportJulia ? "j" : "m") + "|" + Dims(ExportPresets.Screen); }

        // The size rows the export panel shows (DumpState "exportSizes").
        int ExportSizeRowCount { get { return exportSizeRows.Count; } }

        // The size of the Screen export: the image of the view (2D) or the screen (3D).
        Vector2Int ScreenExportSize() {
            var layout = ResponsiveLayout.Instance;
            var root = layout != null ? layout.GetPage(Page) : null;
            if (root == null) return Vector2Int.zero;
            if (Page == YafePage.Gpu3D) return new Vector2Int(Screen.width, Screen.height);
            foreach (var f in root.GetComponentsInChildren<FractalGPU>(false)) {
                if ((f is JuliaGPU) != exportJulia) continue;
                var raw = f.GetComponent<UnityEngine.UI.RawImage>();
                if (raw != null && raw.texture != null) return new Vector2Int(raw.texture.width, raw.texture.height);
            }
            foreach (var f in root.GetComponentsInChildren<FractalCPU>(false)) {
                if ((f is JuliaCPU) != exportJulia) continue;
                var img = f.GetComponent<UnityEngine.UI.Image>();
                if (img != null && img.sprite != null) return new Vector2Int(img.sprite.texture.width, img.sprite.texture.height);
            }
            return Vector2Int.zero;
        }

        // ---- the page's export controls (option descriptors) ----

        string ExportButtonId() {
            if (Page == YafePage.Gpu3D) return "button:Save Button";
            return exportJulia ? "button:Save Julia Button" : "button:Save Mandelbrot Button";
        }

        ButtonOption ExportButton() {
            return options != null ? options.Find(ExportButtonId()) as ButtonOption : null;
        }

        DropdownOption FormatOption() {
            if (Page == YafePage.Gpu3D || options == null) return null;
            return options.Find(exportJulia ? "dropdown:Format Julia Dropdown" : "dropdown:Format Mandelbrot Dropdown") as DropdownOption;
        }

        // The page can export now: the view is complete and no export runs.
        bool ExportReady(bool say) {
            if (ExportPipeline.Busy) { if (say) ShowToast(Loc.T("An export is already running.")); return false; }
            var ready = ExportButton()?.interactable;
            if (ready != null && !ready()) { if (say) ShowToast(Loc.T("The image is still being drawn. Export when it is complete.")); return false; }
            return true;
        }

        string FormatName() {
            var d = FormatOption();
            if (d == null || d.options == null || d.get == null) return "PNG";
            var list = d.options();
            int i = d.get();
            return list != null && i >= 0 && i < list.Count ? list[i].Trim().TrimStart('.').ToUpperInvariant() : "PNG";
        }

        void PickFormat(int i) {
            var d = FormatOption();
            if (d == null || d.set == null) return;
            d.set(i);
            SyncExport();
        }

        // ---- the island button: click = export now, hold or right-click = the options ----

        void BuildExportButton() {
            exportButton = Tk.El("Tk Export", "tk-ib", Tk.Hit);
            exportButton.Add(ToolkitIcons.Icon("export", "tk-s20"));
            exportButton.pickingMode = PickingMode.Position;
            exportButton.tooltip = Loc.T("Export (hold or right-click for the options)");
            Tk.SetPress(exportButton, () => { if (Panel == ShellPanel.Export) ClosePanel(); else QuickExport(); });   // X opens the options
            exportButton.RegisterCallback<PointerDownEvent>(ExportDown);
            exportButton.RegisterCallback<PointerUpEvent>(ExportUp);
            exportButton.RegisterCallback<PointerCaptureOutEvent>(_ => { exportPressed = false; exportButton.RemoveFromClassList("tk-pressed"); });
        }

        void ExportDown(PointerDownEvent e) {
            e.StopPropagation();
            if (exportButton.ClassListContains("tk-disabled")) return;
            if (e.button == 1) { ToggleExport(); return; }
            if (e.button != 0) return;
            exportPressed = true;
            exportHoldDone = false;
            exportPressTime = Time.unscaledTime;
            exportButton.CapturePointer(e.pointerId);
            exportButton.AddToClassList("tk-pressed");
            exportHold?.Pause();
            exportHold = exportButton.schedule.Execute(() => {
                if (!exportPressed || exportHoldDone) return;
                exportHoldDone = true;
                OpenExport();
                Debug.Log("[Toolkit] export options (hold)");
            }).StartingIn((long)(Hold.HoldSeconds * 1000f));
        }

        void ExportUp(PointerUpEvent e) {
            if (e.button != 0 || !exportPressed) return;
            e.StopPropagation();
            exportPressed = false;
            exportHold?.Pause();
            if (exportButton.HasPointerCapture(e.pointerId)) exportButton.ReleasePointer(e.pointerId);
            exportButton.RemoveFromClassList("tk-pressed");
            if (exportHoldDone) return;
            if (Time.unscaledTime - exportPressTime >= Hold.HoldSeconds) { OpenExport(); return; }
            if (!exportButton.worldBound.Contains(e.position)) return;   // released outside: no action
            if (Panel == ShellPanel.Export) { ClosePanel(); return; }
            QuickExport();
        }

        // Exports with the last settings (size, view, format).
        public void QuickExport() {
            if (!exportViewChosen) exportJulia = ShellLayout.ForClass(Mode, Class) == ViewMode.Julia;
            var d = ExportButton();
            if (d == null) { OpenExport(); return; }
            if (!ExportReady(true)) return;
            Debug.Log("[Toolkit] export now " + ExportSelection.Selected.Id + " " + FormatName() + " " + (Page == YafePage.Gpu3D ? "3d" : exportJulia ? "julia" : "mandelbrot"));
            // In the browser the export starts on the press (download in the gesture),
            // elsewhere on the click.
            d.pointerDown?.Invoke();
            d.click?.Invoke();
        }

        // ---- show ----

        void LayoutExport(VisualElement parent, bool on) {
            if (!on) {
                if (exportScroll.parent == parent) exportScroll.RemoveFromHierarchy();
                return;
            }
            if (exportScroll.parent != parent) {
                parent.Add(exportScroll);
                if (!exportViewChosen) exportJulia = ShellLayout.ForClass(Mode, Class) == ViewMode.Julia;
            }
            // The phone sheet: the content keeps clear of the home indicator.
            exportScroll.contentContainer.style.paddingBottom = parent == sheetBody ? Mathf.Max(0f, ScreenPt.y - SafePt.yMax) + 12f : 0f;
            exportScroll.contentContainer.style.paddingLeft = parent == sheetBody ? 16f : 0f;
            if (parent != sheetBody) exportScroll.contentContainer.style.paddingRight = 0f;
            SyncExport();
        }

        void SyncExport() {
            if (exportScroll == null || exportScroll.parent == null) return;
            bool d2 = Page != YafePage.Gpu3D;
            Tk.SetShown(exportViewCap, d2);
            Tk.SetShown(exportViews, d2);
            Tk.SetShown(exportFormatCap, d2);
            Tk.SetShown(exportFormats, d2);
            exportViews.Select(exportJulia ? 1 : 0, false);
            if (SizeSignature() != exportSizeSignature) BuildSizeRows();
            var sel = ExportSelection.Selected;
            foreach (var kv in exportSizeRows) {
                bool on = kv.Key == sel.Id;
                var ck = kv.Value.Q("Check");
                if (on && ck.childCount == 0) ck.Add(ToolkitIcons.Icon("check", "tk-s20"));
                if (!on && ck.childCount > 0) ck.Clear();
                kv.Value.EnableInClassList("tk-sel", on);
            }
            var f = FormatOption();
            if (f != null && f.options != null) {
                var list = f.options();
                if (list != null) for (int i = 0; i < list.Count && i < 2; i++) exportFormats.SetLabel(i, list[i].Trim().TrimStart('.').ToUpperInvariant());
                exportFormats.Select(f.get != null ? f.get() : 0, false);
            }
            string what = sel.IsScreen ? "" : ShortLabel(sel) + " ";
            string text = Loc.T("Export {0}", what + (d2 ? FormatName() : "PNG"));
            if (exportGoLabel.text != text) exportGoLabel.text = text;
            exportGo.EnableInClassList("tk-disabled", ExportPipeline.Busy || ExportButton() == null);
            string note = Loc.T(sel.IsScreen ? "Saves the image as it is on the screen." : "Drawn in tiles. You can keep exploring while it runs.");
            if (exportNote.text != note) exportNote.text = note;
            SyncVideo();
        }
    }
}
