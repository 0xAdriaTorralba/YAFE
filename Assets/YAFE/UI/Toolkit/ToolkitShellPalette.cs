using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The palette editor as a panel screen ([43] phase 2b M3, mockup state g): the bottom sheet at 64 % on phones
    // (the fractal above it stays visible), the inspector on iPad and desktop. It edits the saved palettes through
    // PaletteEditSession: palette choice, name, gradient bar (a click adds a
    // stop), stop handles (drag), the selected stop (position, colour, hue / saturation / brightness), Add and Delete
    // stop, Revert and Save; the menu has New, Duplicate, Import, Export and Delete.
    public partial class ToolkitShell {

        PaletteEditSession paletteSession;
        PaletteHook paletteHook;
        YafePage palettePage;
        VisualElement paletteHead, paletteFoot, paletteBar, paletteLane, paletteSwatch, paletteMenuButton;
        ScrollView paletteScroll;
        TkMenuRow paletteChoice;
        TkValueField paletteName, palettePosition, paletteHex;
        Label paletteStopLabel, paletteStatus;
        TkSlider paletteHue, paletteSat, paletteVal;
        readonly List<VisualElement> paletteHandles = new List<VisualElement>();
        Texture2D paletteBarTex, paletteSatTex, paletteValTex;
        static Texture2D paletteHueTex;
        int paletteShown = -1;
        float hue, sat, val;
        Color32 hsvColour;
        bool hsvValid, paletteDragging, barPressed;
        float paletteDragOffset;
        Vector2 barDown;
        // Live preview (decision 2 of M4) and the status toast (decision 3).
        int previewVersion = -1;
        float previewNext;
        string paletteToastShown = "";

        public PaletteEditSession PaletteSession { get { return paletteSession; } }

        // ---- build ----

        void BuildPaletteEditor() {
            if (paletteHook == null) paletteHook = new PaletteHook(this);
            PaletteRuntime.ShellEditor = paletteHook;

            paletteHead = Tk.Pass("Tk Palette Head", "tk-palhead");
            var back = Tk.El("Tk Palette Back", "tk-back");
            back.Add(ToolkitIcons.Icon("chevl", "tk-s20"));
            back.Add(Tk.Text(Loc.T("Colour")));
            Tk.OnClick(back, () => ClosePaletteEditor(true));
            paletteHead.Add(back);
            paletteHead.Add(Tk.Text(Loc.T("Edit palette"), "tk-paltitle"));
            paletteMenuButton = Tk.IconButton("Tk Palette Menu", "more", "Palette menu", () => OpenPaletteMenu(paletteMenuButton));
            paletteHead.Add(paletteMenuButton);

            paletteScroll = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Palette Scroll" };
            paletteScroll.AddToClassList("tk-scroll");
            paletteScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            paletteScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            paletteScroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;

            paletteChoice = new TkMenuRow("Tk Palette Choice", "Palette", () => OpenPaletteList(paletteChoice));
            paletteScroll.Add(paletteChoice);

            var nameRow = Tk.El("Tk Palette Name Row", "tk-row");
            nameRow.pickingMode = PickingMode.Ignore;
            nameRow.Add(Tk.Text(Loc.T("Name"), "tk-lab"));
            paletteName = new TkValueField("Tk Palette Name");
            paletteName.AddToClassList("tk-left");
            paletteName.maxLength = PaletteGradient.MaxNameLength;
            paletteName.Submit = t => { Guard(() => paletteSession.SetName(t)); };
            nameRow.Add(FieldBox(paletteName, 150f, Loc.T("Name of the palette"), () => paletteSession.Working.name, t => paletteSession.SetName(t)));
            paletteScroll.Add(nameRow);

            paletteBar = Tk.El("Tk Palette Bar", "tk-gbar", Tk.Hit);
            paletteBar.RegisterCallback<PointerDownEvent>(BarDown);
            paletteBar.RegisterCallback<PointerUpEvent>(BarUp);
            paletteScroll.Add(paletteBar);
            paletteLane = Tk.El("Tk Palette Stops", "tk-stops");
            paletteLane.tooltip = Loc.T("Colour stops. Left and right: move. Up and down: another stop. Delete: remove.");
            paletteLane.RegisterCallback<PointerDownEvent>(LaneDown);
            paletteLane.RegisterCallback<PointerMoveEvent>(LaneMove);
            paletteLane.RegisterCallback<PointerUpEvent>(LaneUp);
            paletteLane.RegisterCallback<PointerCaptureOutEvent>(_ => paletteDragging = false);
            paletteScroll.Add(paletteLane);

            var stopRow = Tk.El("Tk Palette Stop Row", "tk-row", "tk-stoprow");
            stopRow.pickingMode = PickingMode.Ignore;
            stopRow.Add(Tk.IconButton("Tk Palette Prev", "chevl", "Previous stop", () => Guard(() => paletteSession.SelectNext(-1))));
            var mid = Tk.Pass("Middle", "tk-stopmid");
            paletteStopLabel = Tk.Text("", "tk-stoplab");
            mid.Add(paletteStopLabel);
            palettePosition = new TkValueField("Tk Palette Position");
            palettePosition.Submit = ApplyPosition;
            mid.Add(FieldBox(palettePosition, 64f, Loc.T("Position of the colour stop (0 to 1)"),
                () => PaletteCodec.PositionText(paletteSession.SelectedStop.position), ApplyPosition));
            stopRow.Add(mid);
            stopRow.Add(Tk.IconButton("Tk Palette Next", "chevr", "Next stop", () => Guard(() => paletteSession.SelectNext(1))));
            paletteScroll.Add(stopRow);

            var colourRow = Tk.El("Tk Palette Colour Row", "tk-row");
            colourRow.pickingMode = PickingMode.Ignore;
            paletteSwatch = Tk.Pass("Tk Palette Swatch", "tk-swatchbig");
            colourRow.Add(paletteSwatch);
            colourRow.Add(Tk.Text(Loc.T("Colour"), "tk-lab"));
            paletteHex = new TkValueField("Tk Palette Hex");
            paletteHex.maxLength = 9;
            paletteHex.Submit = ApplyHex;
            colourRow.Add(FieldBox(paletteHex, 96f, Loc.T("Colour of the stop (#RRGGBB)"),
                () => PaletteGradient.ToHex(paletteSession.SelectedStop.Color), ApplyHex));
            paletteScroll.Add(colourRow);

            paletteHue = ColourSlider("Tk Palette Hue", "Hue", 360f, "0°");
            paletteSat = ColourSlider("Tk Palette Saturation", "Saturation", 100f, "0' %'");
            paletteVal = ColourSlider("Tk Palette Brightness", "Brightness", 100f, "0' %'");
            paletteScroll.Add(paletteHue);
            paletteScroll.Add(paletteSat);
            paletteScroll.Add(paletteVal);

            var buttons = Tk.Pass("Tk Palette Stop Buttons", "tk-pbuttons");
            var add = Tk.Button("Tk Palette Add Stop", "Add stop", () => Guard(() => paletteSession.AddStopInLargestGap()));
            var del = Tk.Button("Tk Palette Delete Stop", "Delete stop", () => Guard(() => paletteSession.DeleteStop()));
            add.style.flexGrow = 1; add.style.flexBasis = 0;
            del.style.flexGrow = 1; del.style.flexBasis = 0; del.style.marginLeft = 8;
            buttons.Add(add);
            buttons.Add(del);
            paletteScroll.Add(buttons);

            paletteFoot = Tk.Pass("Tk Palette Footer", "tk-pfoot");
            paletteStatus = Tk.Text("", "tk-pstatus");
            paletteStatus.name = "Tk Palette Status";
            paletteFoot.Add(paletteStatus);
            var revert = Tk.Button("Tk Palette Revert", "Revert", () => Guard(() => paletteSession.Revert()));
            revert.AddToClassList("tk-quiet");
            paletteFoot.Add(revert);
            var save = Tk.Button("Tk Palette Save", "Save", SavePalette, true);
            save.style.marginLeft = 8;
            paletteFoot.Add(save);
        }

        TkSlider ColourSlider(string name, string label, float max, string format) {
            var s = new TkSlider(name, label);
            s.AddToClassList("tk-grad");
            s.SetRange(0f, max, true, format);
            s.OnChange = _ => OnHsvChanged();
            return s;
        }

        // A value field in its box. With a coarse pointer in the browser the field asks with the browser prompt: a tap
        // on the box opens one prompt, and the field never takes the focus (no on-screen keyboard of the page).
        VisualElement FieldBox(TkValueField field, float minWidth, string message, Func<string> current, Action<string> apply) {
            var box = Tk.Pass(field.name + " Box", "tk-field");
            box.style.minWidth = minWidth;
            box.Add(field);
            var catcher = Tk.El(field.name + " Prompt", "tk-catcher");
            // The box is 30 pt high; the tap area reaches 44 pt (the row has the room).
            catcher.style.top = -7f;
            catcher.style.bottom = -7f;
            Tk.OnClick(catcher, () => {
                if (!PaletteFiles.UsesPrompt) return;
                string answer = PaletteFiles.Prompt(message, current());
                if (answer != null) Guard(() => apply(answer));
            });
            box.Add(catcher);
            box.RegisterCallback<GeometryChangedEvent>(_ => {
                bool prompt = PaletteFiles.UsesPrompt;
                Tk.SetShown(catcher, prompt);
                field.focusable = !prompt;
            });
            return box;
        }

        // ---- open and close ----

        // name: a saved palette to edit (the library); null: the palette of the page, or the first one (the options row
        // "Edit palettes"). createNew: a new palette.
        public void OpenPaletteEditor(string name, bool createNew = false) {
            if (paletteSession == null) paletteSession = new PaletteEditSession(PaletteRuntime.Store);
            bool wasOpen = Panel == ShellPanel.Palette;
            palettePage = Page;
            if (createNew) {
                paletteSession.NewPalette();
            } else if (!string.IsNullOrEmpty(name)) {
                int i = paletteSession.Store.IndexOf(name);
                if (i >= 0) paletteSession.SelectPalette(i);
            } else if (!wasOpen && !paletteSession.HasUnsavedWork) {
                paletteSession.Open(PaletteRuntime.ColormapOf(Page));
                if (paletteSession.Status.Length == 0) paletteSession.Say(Loc.T(Touch ? "Tap the gradient to add a colour stop. Drag a stop to move it." : "Click the gradient to add a colour stop. Drag a stop to move it."), false);
            }
            Panel = ShellPanel.Palette;
            if (!wasOpen) SheetDetent = Detent.Medium;   // the 64 % sheet, also after the large library sheet
            Immersive = false;
            CloseMenu();
            paletteShown = -1;
            layoutKey = "";
            if (!wasOpen) paletteScroll.scrollOffset = Vector2.zero;
            Debug.Log("[Toolkit] palette editor open (" + paletteSession.Working.name + ")");
        }

        // Back (toColour) or close. With changes that are not saved, the first request only warns.
        public bool ClosePaletteEditor(bool toColour) {
            if (paletteSession != null && Panel == ShellPanel.Palette && !paletteSession.RequestClose()) {
                paletteShown = -1;
                return false;
            }
            if (toColour) OpenOptions(OptionSection.Colour);
            else { Panel = ShellPanel.None; CloseMenu(); }
            Debug.Log("[Toolkit] palette editor closed");
            return true;
        }

        // ---- actions ----

        void Guard(Action a) {
            try { a(); }
            catch (Exception e) { Debug.LogWarning("[Toolkit] palette editor: " + e.Message); if (paletteSession != null) paletteSession.Say(e.Message, true); }
            paletteShown = -1;
        }

        void SavePalette() {
            Guard(() => {
                if (!paletteSession.Save()) return;
                string n = paletteSession.Working.name;
                PaletteRuntime.PreviewOff(n);   // the page keeps the colours, now as the saved palette
                previewVersion = -1;
                if (PaletteRuntime.UseOnPage(palettePage, n)) {
                    // The page can show this palette already (a link selected it). Then no change event comes, and the
                    // palette is saved here as the choice of the user.
                    RememberSettings.RememberColormap(palettePage, n);
                    paletteSession.Say(Loc.T("Saved '{0}'. The page uses it now.", n), false);
                }
            });
        }

        void ApplyPosition(string text) {
            Guard(() => {
                string s = (text ?? "").Trim();
                bool percent = s.EndsWith("%", StringComparison.Ordinal);
                if (percent) s = s.Substring(0, s.Length - 1).Trim();
                if (double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v)) {
                    if (percent) v /= 100.0;
                    paletteSession.MoveSelected(PaletteGradient.ToPosition(Math.Min(1.0, Math.Max(0.0, v))));
                } else if (s.Length > 0) {
                    paletteSession.Say(Loc.T("Write the position as a number from 0 to 1 (for example 0.25)."), true);
                }
            });
        }

        void ApplyHex(string text) {
            Guard(() => {
                if (PaletteGradient.TryParseHex(text, out Color32 c)) {
                    var old = paletteSession.SelectedStop.Color;
                    if (old.r != c.r || old.g != c.g || old.b != c.b) paletteSession.SetSelectedColor(c);
                } else if (!string.IsNullOrEmpty(text) && text.Trim().Length > 0) {
                    paletteSession.Say(Loc.T("Write the colour as #RRGGBB (for example #FF8800)."), true);
                }
            });
        }

        void OnHsvChanged() {
            if (paletteSession == null || paletteSession.Working.Count == 0) return;
            hue = paletteHue.Value / 360f;
            sat = paletteSat.Value / 100f;
            val = paletteVal.Value / 100f;
            Color32 c = Color.HSVToRGB(Mathf.Clamp01(hue >= 1f ? 0f : hue), sat, val);
            c.a = 255;
            hsvColour = c;
            hsvValid = true;
            paletteSession.SetSelectedColor(c);
            paletteShown = -1;
        }

        void OpenPaletteList(VisualElement anchor) {
            var store = paletteSession.Store;
            var names = store.Names();
            int selected = paletteSession.StoreIndex;
            if (names.Count == 0) { paletteSession.Say(Loc.T("There are no saved palettes yet. Press Save to keep this one."), false); paletteShown = -1; return; }
            OpenMenu(anchor, names, selected, i => Guard(() => paletteSession.SelectPalette(i)), null, null, n => n);
        }

        void OpenPaletteMenu(VisualElement anchor) {
            var items = new[] { "New palette", "Duplicate", "Import a file…", "Export this palette", "Export all palettes", "Delete palette" };
            OpenMenu(anchor, items, -1, i => {
                switch (i) {
                    case 0: Guard(() => paletteSession.NewPalette()); break;
                    case 1: Guard(() => paletteSession.Duplicate()); break;
                    case 2: ImportPalette(); break;
                    case 3: ExportPalette(false); break;
                    case 4: ExportPalette(true); break;
                    case 5: Guard(() => paletteSession.DeletePalette()); break;
                }
            }, i => {
                // The press of "Import": the browser opens its file dialog in the gesture that ends this press.
                if (i == 2) PaletteFiles.BeginImport(PaletteRuntime.HostName, "OnPaletteFile");
            });
        }

        void ImportPalette() {
            PaletteFiles.FinishImport(PaletteRuntime.HostName, "OnPaletteFile",
                (fileName, text) => Guard(() => paletteSession.Import(fileName, text)),
                message => Guard(() => paletteSession.Say(message, true)));
        }

        void ExportPalette(bool all) {
            Guard(() => {
                if (all && paletteSession.Store.Count == 0) { paletteSession.Say(Loc.T("There are no saved palettes to export."), true); return; }
                string message = PaletteFiles.Export(paletteSession.ExportFileName(all), paletteSession.ExportJson(all), out bool failed);
                if (message != null) paletteSession.Say(message, failed);
            });
        }

        // ---- gradient bar and stop handles ----

        float PhaseOf(VisualElement e, Vector2 local) {
            float w = e.resolvedStyle.width;
            return w > 0f ? Mathf.Clamp01(local.x / w) : 0f;
        }

        void BarDown(PointerDownEvent e) {
            if (e.button != 0) return;
            barPressed = true;
            barDown = e.position;
            e.StopPropagation();
        }

        // A click (not a drag) on the bar adds a stop with the colour the gradient has there.
        void BarUp(PointerUpEvent e) {
            if (!barPressed || e.button != 0) return;
            barPressed = false;
            if (((Vector2)e.position - barDown).magnitude > 10f) return;
            float t = PhaseOf(paletteBar, e.localPosition);
            Guard(() => paletteSession.AddStop(PaletteGradient.ToPosition(t)));
            e.StopPropagation();
        }

        // A press near a handle selects it and starts a drag (the nearest handle within 22 pt).
        void LaneDown(PointerDownEvent e) {
            if (e.button != 0 || paletteSession == null) return;
            float w = paletteLane.resolvedStyle.width;
            if (!(w > 0f)) return;
            int best = -1;
            float bestD = 22f;
            var g = paletteSession.Working;
            for (int i = 0; i < g.Count; i++) {
                float x = g[i].position / (float)PaletteGradient.Scale * w;
                float d = Mathf.Abs(x - e.localPosition.x);
                if (d <= bestD) { bestD = d; best = i; }
            }
            if (best < 0) return;
            paletteSession.SelectStop(best);
            paletteDragOffset = PhaseOf(paletteLane, e.localPosition) - paletteSession.SelectedStop.position / (float)PaletteGradient.Scale;
            paletteDragging = true;
            paletteLane.CapturePointer(e.pointerId);
            paletteShown = -1;
            e.StopPropagation();
        }

        void LaneMove(PointerMoveEvent e) {
            if (!paletteDragging || !paletteLane.HasPointerCapture(e.pointerId)) return;
            float t = Mathf.Clamp01(PhaseOf(paletteLane, e.localPosition) - paletteDragOffset);
            Guard(() => paletteSession.MoveSelected(PaletteGradient.ToPosition(t)));
            e.StopPropagation();
        }

        void LaneUp(PointerUpEvent e) {
            if (!paletteDragging) return;
            paletteDragging = false;
            if (paletteLane.HasPointerCapture(e.pointerId)) paletteLane.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        // ---- show ----

        // sar: the right inset of a side panel (iPhone landscape): the footer keeps its buttons inside the safe area.
        void LayoutPalette(VisualElement head, VisualElement body, bool on, float sab, float sar = 0f) {
            if (!on) {
                foreach (var e in new[] { paletteHead, (VisualElement)paletteScroll, paletteFoot }) if (e.parent != null) e.RemoveFromHierarchy();
                return;
            }
            if (paletteHead.parent != head) head.Add(paletteHead);
            if (paletteScroll.parent != body) body.Add(paletteScroll);
            if (paletteFoot.parent != body) body.Add(paletteFoot);
            paletteFoot.style.paddingBottom = 12f + sab;
            paletteFoot.style.paddingRight = 16f + sar;
            paletteShown = -1;
            SyncPalette();
        }

        // The page shows the changes that are not saved yet (a new palette: once it differs from the default) as a temporary colormap (PaletteRuntime.PreviewOn), at most
        // every 0.15 s (GPU) or 0.3 s (CPU, which draws the whole view again). Back, discard, Revert and a page change end
        // the preview: the page goes back to the colormap it had before. Save ends it with the saved palette.
        void UpdatePreview() {
            if (paletteSession == null) return;
            bool page2D = palettePage == YafePage.Cpu2D || palettePage == YafePage.Gpu2D;
            bool want = Panel == ShellPanel.Palette && palettePage == Page && page2D && paletteSession.HasUnsavedWork;
            if (!want) {
                if (PaletteRuntime.Previewing) PaletteRuntime.PreviewOff();
                previewVersion = -1;
                return;
            }
            if (previewVersion == paletteSession.Version || Time.unscaledTime < previewNext) return;
            previewNext = Time.unscaledTime + (palettePage == YafePage.Cpu2D ? 0.3f : 0.15f);
            previewVersion = paletteSession.Version;
            try { PaletteRuntime.PreviewOn(palettePage, paletteSession.Working); }
            catch (Exception e) { Debug.LogWarning("[Toolkit] palette preview: " + e.Message); }
        }

        void SyncPalette() {
            UpdatePreview();
            if (paletteSession == null || Panel != ShellPanel.Palette) return;
            if (palettePage != Page) {
                // Another page is shown (a shared link, the page menu): the editor belongs to its page.
                Panel = ShellPanel.None;
                return;
            }
            if (paletteShown == paletteSession.Version) return;
            paletteShown = paletteSession.Version;
            var s = paletteSession;
            var g = s.Working;
            paletteChoice.SetValue(s.IsNew ? Loc.T("{0} (new)", g.name) : g.name);
            paletteName.Show(g.name);
            var lut = g.BuildLut();
            if (paletteBarTex == null) paletteBarTex = new Texture2D(lut.Length, 1, TextureFormat.RGBA32, false) { name = "tk-palette-bar", wrapMode = TextureWrapMode.Clamp };
            paletteBarTex.SetPixels32(lut);
            paletteBarTex.Apply(false, false);
            paletteBar.style.backgroundImage = new StyleBackground(paletteBarTex);
            // Handles: one per stop, reused (a drag keeps its pointer capture on the lane).
            while (paletteHandles.Count < g.Count) {
                var h = Tk.Pass("Tk Palette Stop " + paletteHandles.Count, "tk-stop");
                h.Add(Tk.Pass("Mark", "tk-mark"));
                paletteLane.Add(h);
                paletteHandles.Add(h);
            }
            while (paletteHandles.Count > g.Count) {
                paletteHandles[paletteHandles.Count - 1].RemoveFromHierarchy();
                paletteHandles.RemoveAt(paletteHandles.Count - 1);
            }
            for (int i = 0; i < g.Count; i++) {
                var h = paletteHandles[i];
                h.style.left = Length.Percent(g[i].position / (float)PaletteGradient.Scale * 100f);
                h.EnableInClassList("tk-sel", i == s.Selected);
                h.Q("Mark").style.backgroundColor = (Color)g[i].Color;
            }
            var stop = s.SelectedStop;
            paletteStopLabel.text = Loc.T("Stop {0} of {1} at", s.Selected + 1, g.Count);
            palettePosition.Show(PaletteCodec.PositionText(stop.position));
            paletteHex.Show(PaletteGradient.ToHex(stop.Color));
            paletteSwatch.style.backgroundColor = (Color)stop.Color;
            // HSV from the colour, unless the colour came from the sliders (the hue of a grey stays).
            Color32 c = stop.Color;
            if (!hsvValid || c.r != hsvColour.r || c.g != hsvColour.g || c.b != hsvColour.b) {
                Color.RGBToHSV(c, out float h, out float sv, out float v);
                if (sv > 0.001f && v > 0.001f) hue = h;
                if (v > 0.001f) sat = sv;
                val = v;
                hsvColour = c;
                hsvValid = true;
            }
            paletteHue.SetValue(Mathf.Round(hue * 360f));
            paletteSat.SetValue(Mathf.Round(sat * 100f));
            paletteVal.SetValue(Mathf.Round(val * 100f));
            ShadeTracks();
            // The footer says only "Not saved" (decision 3 of M4); the messages of the session come as a toast.
            string status = s.Status ?? "";
            if (status != paletteToastShown) {
                paletteToastShown = status;
                if (status.Length > 0) ShowToast(status, s.StatusIsWarning);
            }
            paletteStatus.text = s.Dirty ? Loc.T("Not saved") : "";
            paletteStatus.EnableInClassList("tk-warn", s.Dirty);
        }

        void ShadeTracks() {
            if (paletteHueTex == null) paletteHueTex = Fill(null, 64, t => Color.HSVToRGB(Mathf.Repeat(t, 1f), 1f, 1f), "tk-hue");
            paletteSatTex = Fill(paletteSatTex, 32, t => Color.HSVToRGB(hue, t, Mathf.Max(val, 0.15f)), "tk-sat");
            paletteValTex = Fill(paletteValTex, 32, t => Color.HSVToRGB(hue, sat, t), "tk-val");
            SetRail(paletteHue, paletteHueTex);
            SetRail(paletteSat, paletteSatTex);
            SetRail(paletteVal, paletteValTex);
        }

        static Texture2D Fill(Texture2D tex, int width, Func<float, Color> f, string name) {
            if (tex == null) tex = new Texture2D(width, 1, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[width];
            for (int i = 0; i < width; i++) px[i] = f(i / (width - 1f));
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        static void SetRail(TkSlider s, Texture2D tex) {
            var rail = s.Q("Rail");
            if (rail != null) rail.style.backgroundImage = new StyleBackground(tex);
        }

        // Keys of the editor (pointer): Delete removes the stop, arrows move it, Page Up / Down select another one.
        void PaletteKeys() {
            if (KeyboardFocus && focused != paletteLane) return;   // the keys are for the control with the focus
            if (UnityEngine.Input.GetKeyDown(KeyCode.Delete) || UnityEngine.Input.GetKeyDown(KeyCode.Backspace)) { Guard(() => paletteSession.DeleteStop()); return; }
            if (KeyboardFocus) return;   // the arrows on the stops: FocusArrow
            bool shift = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
            int step = shift ? PaletteGradient.Scale / 32 : PaletteGradient.Scale / 256;
            if (UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow)) Guard(() => paletteSession.MoveSelected(paletteSession.SelectedStop.position - step));
            if (UnityEngine.Input.GetKeyDown(KeyCode.RightArrow)) Guard(() => paletteSession.MoveSelected(paletteSession.SelectedStop.position + step));
            if (UnityEngine.Input.GetKeyDown(KeyCode.PageUp)) Guard(() => paletteSession.SelectNext(-1));
            if (UnityEngine.Input.GetKeyDown(KeyCode.PageDown)) Guard(() => paletteSession.SelectNext(1));
        }

        // ---- the hook of PaletteRuntime (options row, browser file, browser check) ----

        sealed class PaletteHook : IPaletteEditorView {
            readonly ToolkitShell shell;
            public PaletteHook(ToolkitShell shell) { this.shell = shell; }
            public bool IsOpen { get { return shell != null && shell.Panel == ShellPanel.Palette; } }
            public PaletteEditSession Session { get { return shell != null ? shell.paletteSession : null; } }
            public bool Open(YafePage page) {
                if (shell == null) return false;
                shell.OpenPaletteEditor(null);
                return true;
            }
            public void OnBrowserFile(string payload) {
                shell.Guard(() => {
                    if (PaletteFiles.TrySplitBrowserFile(payload, out string fileName, out string text, out string error)) shell.paletteSession.Import(fileName, text);
                    else shell.paletteSession.Say(Loc.T("Import: {0}", Loc.T(error)), true);
                });
            }
        }
    }
}
