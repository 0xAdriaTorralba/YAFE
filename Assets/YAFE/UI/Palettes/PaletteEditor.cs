using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YAFE.Compute;

namespace YAFE.UI {

    // Colours of the palette editor, made from the UIStyle tokens. The coming UI redesign changes them here.
    static class PaletteEditorStyle {
        public static readonly Color Dim = new Color(0.01f, 0.03f, 0.08f, 0.5f);
        public static readonly Color Card = UIStyle.Navy;
        public static readonly Color Button = UIStyle.StripBlue;
        public static readonly Color Primary = UIStyle.Teal;
        public static readonly Color Pressed = UIStyle.NavyHover;
        public static readonly Color Disabled = new Color(0.55f, 0.6f, 0.68f, 0.45f);
        public static readonly Color Text = Color.white;
        public static readonly Color SoftText = new Color(1f, 1f, 1f, 0.82f);
        public static readonly Color FieldText = UIStyle.Ink;
        public static readonly Color Selected = UIStyle.Teal;
        // The warning colour of the page log (#FFA600).
        public static readonly Color Warning = new Color(1f, 0.651f, 0f);
    }

    /// <summary>
    /// The colour palette editor (local issue [22]): an overlay over the 2D pages, built at runtime. It shows the
    /// state of a <see cref="PaletteEditSession"/> (YAFE.UI.Core) and calls its methods:
    ///  - the saved palettes, New, Copy and the name of the palette;
    ///  - the gradient bar: a tap or click adds a colour stop there; the stop handles below it: a tap selects a
    ///    stop, a drag moves it; previous / next stop, the position of the stop, Add stop, Delete stop;
    ///  - the colour of the selected stop: hue, saturation and brightness sliders and a hex field (#RRGGBB);
    ///  - a preview of the Mandelbrot set with the palette as it is shown, shaded as the renderers do (PaletteLut);
    ///  - Save (the page that opened the editor then uses the palette), Revert, Delete, Import, Export, Export all.
    /// It works with mouse, keyboard (Escape, Delete, arrow keys) and touch. In a mobile browser the text fields ask
    /// with a browser dialog, because Unity 2021 WebGL has no on-screen keyboard (PaletteFiles.UsesPrompt).
    /// The scene objects have fixed names ("Palette ..."), so the PlayMode tests and the browser check find them.
    /// </summary>
    public class PaletteEditor : MonoBehaviour {

        public const string RootName = "Palette Editor";
        public const int PreviewWidth = 240, PreviewHeight = 150;

        public static PaletteEditor Instance { get; private set; }

        public PaletteEditSession Session { get; private set; }
        /// The page that opened the editor; Save selects the palette there.
        public YafePage Page { get; private set; }
        public bool IsOpen { get { return this != null && gameObject.activeSelf; } }

        sealed class HsvRow {
            public TextMeshProUGUI label;
            public RectTransform sliderRt, track, area, handle;
            public Slider slider;
            public Texture2D tex;
        }

        sealed class StopHandle {
            public RectTransform root, border;
            public Image borderImage, fill;
        }

        sealed class PendingPrompt {
            public TMP_InputField field;
            public string message;
            public Func<string> current;
            public Action<string> apply;
        }

        UIStyle style;
        RectTransform card, content, closeRt;
        ScrollRect scroll;
        TextMeshProUGUI titleText, nameLabel, stopLabel, statusText, colourLabel, previewLabel;
        Button closeButton, newButton, copyButton, prevButton, nextButton, addStopButton, deleteStopButton;
        Button saveButton, revertButton, deleteButton, importButton, exportButton, exportAllButton;
        TMP_Dropdown listDropdown;
        TMP_InputField nameField, positionField, hexField;
        RawImage gradientImage, previewImage;
        RectTransform stopsRect, marker;
        Image swatch;
        readonly HsvRow[] hsv = new HsvRow[3];
        readonly List<StopHandle> handles = new List<StopHandle>();
        readonly List<TextMeshProUGUI> buttonLabels = new List<TextMeshProUGUI>();
        Texture2D gradientTex, previewTex;
        Color32[] previewPixels;
        static double[] previewCounts;

        int shownVersion = -1, layoutVersion = -1;
        string listKey;
        float font = 24f, row = 56f, handleWidth = 30f, handleHeight = 48f;

        // Colour picker state: the sliders keep hue and saturation when the colour is grey or black.
        float hue, sat, val;
        Color32 hsvColor;
        bool hsvValid;
        float shownHue = -1f, shownSat = -1f, shownVal = -1f;

        // Drag of a stop handle: offset between the pointer and the stop, in phase units.
        float dragOffset;
        PendingPrompt pendingPrompt;
        // The field of the last browser prompt and when the prompt closed (see WirePrompt).
        TMP_InputField promptField;
        int promptClosedFrame = -1000;
        float promptClosedTime = -1000f;
        bool dropPromptSelection;

        // ------------------------------------------------------------------ open and close

        /// <summary>
        /// Opens the editor over the page (the options row "Edit palettes..." of the 2D pages). The editor starts with
        /// the palette the page shows when that is a custom palette; else with the first saved palette, or a new one.
        /// </summary>
        public static PaletteEditor Open(YafePage page) {
            var layout = ResponsiveLayout.Instance;
            if (layout == null) return null;
            if (Instance == null) {
                Transform parent = layout.safeArea != null ? (Transform)layout.safeArea : layout.transform;
                Instance = Create(parent, layout.transform);
            }
            Instance.Show(page);
            return Instance;
        }

        static PaletteEditor Create(Transform parent, Transform styleSource) {
            var rt = UIFactory.CreateRect(RootName, parent);
            UIFactory.Stretch(rt);
            var editor = rt.gameObject.AddComponent<PaletteEditor>();
            editor.style = MakeStyle(styleSource);
            editor.Session = new PaletteEditSession(PaletteRuntime.Store);
            editor.Build(rt);
            rt.gameObject.SetActive(false);
            return editor;
        }

        static UIStyle MakeStyle(Transform source) {
            // The same fonts and sprites as ResponsiveLayout takes for the options panel.
            var s = new UIStyle();
            s.CaptureFrom(source);
            if (s.uiSprite == null) s.uiSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/UISprite.psd");
            if (s.knobSprite == null) s.knobSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/Knob.psd");
            if (s.checkmarkSprite == null) s.checkmarkSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/Checkmark.psd");
            if (s.dropdownArrow == null) s.dropdownArrow = Resources.GetBuiltinResource<Sprite>("UI/Skin/DropdownArrow.psd");
            return s;
        }

        void Show(YafePage page) {
            Page = page;
            if (!IsOpen) {
                Session.Open(PaletteRuntime.ColormapOf(page));
                if (Session.Status.Length == 0) Session.Say(Hint(), false);
            }
            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            Layout();
            Refresh(true);
            if (scroll != null) scroll.verticalNormalizedPosition = 1f;
        }

        static string Hint() {
            var rc = ResponsiveCanvas.Instance;
            string tap = rc != null && rc.IsTouch ? "Tap" : "Click";
            return tap + " the gradient to add a colour stop. Drag a stop to move it.";
        }

        /// <summary>
        /// Close button, Escape, or a tap outside the card. With changes that are not saved, the first request only
        /// writes a warning; a second request closes.
        /// </summary>
        public bool Close() {
            if (!Session.RequestClose()) {
                Refresh(true);
                return false;
            }
            Hide();
            return true;
        }

        public void Hide() {
            pendingPrompt = null;
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null
                && EventSystem.current.currentSelectedGameObject.transform.IsChildOf(transform)) {
                EventSystem.current.SetSelectedGameObject(null);
            }
            gameObject.SetActive(false);
        }

        void OnDestroy() {
            if (Instance == this) Instance = null;
            DestroyTexture(gradientTex);
            DestroyTexture(previewTex);
            foreach (var r in hsv) if (r != null) DestroyTexture(r.tex);
        }

        static void DestroyTexture(Texture2D t) {
            if (t == null) return;
            if (Application.isPlaying) Destroy(t); else DestroyImmediate(t);
        }

        // ------------------------------------------------------------------ frame

        void Update() {
            var layout = ResponsiveLayout.Instance;
            if (layout != null && layout.ActivePage != Page) {
                // Another page is shown (for example by a shared link): the editor belongs to its own page.
                Hide();
                return;
            }
            var rc = ResponsiveCanvas.Instance;
            if (rc != null && rc.Version != layoutVersion) {
                Layout();
                Refresh(true);
            }
            if (dropPromptSelection) {
                dropPromptSelection = false;
                if (promptField != null) {
                    promptField.DeactivateInputField();
                    var es = EventSystem.current;
                    if (es != null && es.currentSelectedGameObject == promptField.gameObject) es.SetSelectedGameObject(null);
                }
            }
            if (pendingPrompt != null) RunPrompt();
            HandleKeys();
            if (Session.Version != shownVersion) Refresh(false);
        }

        void HandleKeys() {
            if (AnyFieldFocused() || listDropdown.IsExpanded) return;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) {
                Close();
                return;
            }
            if (UnityEngine.Input.GetKeyDown(KeyCode.Delete) || UnityEngine.Input.GetKeyDown(KeyCode.Backspace)) {
                Session.DeleteStop();
                Refresh(false);
            }
            bool shift = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
            int step = shift ? PaletteGradient.Scale / 32 : PaletteGradient.Scale / 256;
            if (UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow)) MoveSelectedBy(-step);
            if (UnityEngine.Input.GetKeyDown(KeyCode.RightArrow)) MoveSelectedBy(step);
            if (UnityEngine.Input.GetKeyDown(KeyCode.PageUp)) { Session.SelectNext(-1); Refresh(false); }
            if (UnityEngine.Input.GetKeyDown(KeyCode.PageDown)) { Session.SelectNext(1); Refresh(false); }
        }

        void MoveSelectedBy(int step) {
            if (Session.Working.Count == 0) return;
            Session.MoveSelected(Session.SelectedStop.position + step);
            Refresh(false);
        }

        bool AnyFieldFocused() {
            return (nameField != null && nameField.isFocused) || (positionField != null && positionField.isFocused)
                || (hexField != null && hexField.isFocused);
        }

        // ------------------------------------------------------------------ building

        void Build(RectTransform root) {
            // Background over the page: the page takes no input while the editor is open. A tap there closes.
            var dim = UIFactory.CreateRect("Palette Dim", root);
            UIFactory.Stretch(dim);
            var dimImage = UIFactory.AddImage(dim, PaletteEditorStyle.Dim);
            var dimButton = dim.gameObject.AddComponent<Button>();
            dimButton.targetGraphic = dimImage;
            dimButton.transition = Selectable.Transition.None;
            dimButton.navigation = new Navigation { mode = Navigation.Mode.None };
            dimButton.onClick.AddListener(() => Close());

            card = UIFactory.CreateRect("Palette Card", root);
            UIFactory.AddImage(card, PaletteEditorStyle.Card, style.uiSprite);
            scroll = card.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;
            var viewport = UIFactory.CreateRect("Viewport", card);
            UIFactory.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            UIFactory.AddImage(viewport, new Color(0f, 0f, 0f, 0f));
            content = UIFactory.CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            scroll.viewport = viewport;
            scroll.content = content;

            titleText = MakeText("Palette Title", "Palettes", TextAlignmentOptions.MidlineLeft);
            titleText.fontStyle = FontStyles.Bold;
            if (style.titleFont != null) titleText.font = style.titleFont;
            closeButton = MakeButton("Palette Close Button", "Close", () => Close());
            closeRt = (RectTransform)closeButton.transform;

            listDropdown = MakeDropdown("Palette List Dropdown");
            listDropdown.onValueChanged.AddListener(OnListChanged);
            newButton = MakeButton("Palette New Button", "New", () => { Session.NewPalette(); Refresh(false); });
            copyButton = MakeButton("Palette Copy Button", "Copy", () => { Session.Duplicate(); Refresh(false); });

            nameLabel = MakeText("Palette Name Label", "Name", TextAlignmentOptions.MidlineLeft);
            nameField = MakeField("Palette Name Field", TMP_InputField.ContentType.Standard, PaletteGradient.MaxNameLength, "Palette name");
            nameField.onEndEdit.AddListener(text => { Session.SetName(text); Refresh(false); });
            WirePrompt(nameField, "Palette name", () => Session.Working.name, text => { Session.SetName(text); Refresh(false); });

            // Gradient bar and stop handles.
            var barRt = UIFactory.CreateRect("Palette Gradient Bar", content);
            gradientTex = NewTexture("YAFE palette editor gradient", PaletteGradient.LutSize, 1, TextureWrapMode.Repeat);
            gradientImage = barRt.gameObject.AddComponent<RawImage>();
            gradientImage.texture = gradientTex;
            gradientImage.raycastTarget = true;
            barRt.gameObject.AddComponent<PaletteBarInput>().editor = this;
            marker = UIFactory.CreateRect("Marker", barRt);
            UIFactory.AddImage(marker, Color.white, null, false);
            var markerEdge = UIFactory.CreateRect("Edge", marker);
            UIFactory.Stretch(markerEdge, 1f, 0f, 1f, 0f);
            UIFactory.AddImage(markerEdge, UIStyle.Ink, null, false);
            stopsRect = UIFactory.CreateRect("Palette Stops", content);

            prevButton = MakeButton("Palette Previous Stop Button", "<", () => { Session.SelectNext(-1); Refresh(false); });
            nextButton = MakeButton("Palette Next Stop Button", ">", () => { Session.SelectNext(1); Refresh(false); });
            stopLabel = MakeText("Palette Stop Label", "", TextAlignmentOptions.Center);
            positionField = MakeField("Palette Position Field", TMP_InputField.ContentType.Standard, 10, "0 .. 1");
            positionField.onEndEdit.AddListener(text => { ApplyPosition(text); });
            WirePrompt(positionField, "Position of the colour stop (0 to 1)",
                       () => PaletteCodec.PositionText(Session.SelectedStop.position), ApplyPosition);
            addStopButton = MakeButton("Palette Add Stop Button", "Add stop", () => { Session.AddStopInLargestGap(); Refresh(false); });
            deleteStopButton = MakeButton("Palette Delete Stop Button", "Delete stop", () => { Session.DeleteStop(); Refresh(false); });

            // Colour of the selected stop.
            colourLabel = MakeText("Palette Colour Label", "Colour", TextAlignmentOptions.MidlineLeft);
            var swatchRt = UIFactory.CreateRect("Palette Swatch", content);
            UIFactory.AddImage(swatchRt, Color.white, style.uiSprite, false);
            var swatchFill = UIFactory.CreateRect("Fill", swatchRt);
            UIFactory.Stretch(swatchFill, 3f, 3f, 3f, 3f);
            swatch = UIFactory.AddImage(swatchFill, Color.black, style.uiSprite, false);
            hexField = MakeField("Palette Hex Field", TMP_InputField.ContentType.Alphanumeric, 7, "#RRGGBB");
            hexField.contentType = TMP_InputField.ContentType.Custom;
            hexField.characterValidation = TMP_InputField.CharacterValidation.None;
            hexField.onValidateInput = (text, index, c) => (c == '#' || Uri.IsHexDigit(c)) ? char.ToUpperInvariant(c) : '\0';
            hexField.onEndEdit.AddListener(ApplyHex);
            WirePrompt(hexField, "Colour of the stop (#RRGGBB)", () => PaletteGradient.ToHex(Session.SelectedStop.Color), ApplyHex);
            hsv[0] = MakeHsvRow("Hue", 360);
            hsv[1] = MakeHsvRow("Saturation", 100);
            hsv[2] = MakeHsvRow("Brightness", 100);
            FillTrack(hsv[0].tex, k => Color.HSVToRGB(k, 1f, 1f));

            // Preview of a fractal with the palette.
            previewLabel = MakeText("Palette Preview Label", "Preview", TextAlignmentOptions.BottomLeft);
            var previewRt = UIFactory.CreateRect("Palette Preview", content);
            previewTex = NewTexture("YAFE palette editor preview", PreviewWidth, PreviewHeight, TextureWrapMode.Clamp);
            previewImage = previewRt.gameObject.AddComponent<RawImage>();
            previewImage.texture = previewTex;
            previewImage.raycastTarget = false;

            statusText = MakeText("Palette Status", "", TextAlignmentOptions.MidlineLeft);
            statusText.enableWordWrapping = true;

            saveButton = MakeButton("Palette Save Button", "Save", Save, true);
            revertButton = MakeButton("Palette Revert Button", "Revert", () => { Session.Revert(); Refresh(false); });
            deleteButton = MakeButton("Palette Delete Button", "Delete palette", () => { Session.DeletePalette(); Refresh(false); });
            importButton = MakeButton("Palette Import Button", "Import", Import);
            // A browser opens a file dialog only inside a user gesture: pointer-down arms it (YAFEPaletteFiles.jslib).
            importButton.gameObject.AddComponent<PointerRelay>().down =
                () => PaletteFiles.BeginImport(PaletteRuntime.HostName, "OnPaletteFile");
            exportButton = MakeButton("Palette Export Button", "Export", () => Export(false));
            exportAllButton = MakeButton("Palette Export All Button", "Export all", () => Export(true));
        }

        static Texture2D NewTexture(string name, int width, int height, TextureWrapMode wrap) {
            // sRGB texture: the texel bytes are the colours on the screen, as in PaletteLibrary.
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            tex.name = name;
            tex.wrapMode = wrap;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontSave;
            return tex;
        }

        TextMeshProUGUI MakeText(string name, string text, TextAlignmentOptions align) {
            var t = UIFactory.CreateText(name, content, text, style, font, PaletteEditorStyle.Text, align);
            t.enableAutoSizing = true;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        Button MakeButton(string name, string label, Action click, bool primary = false) {
            var rt = UIFactory.CreateRect(name, content);
            var img = UIFactory.AddImage(rt, Color.white, style.uiSprite);
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var c = b.colors;
            Color normal = primary ? PaletteEditorStyle.Primary : PaletteEditorStyle.Button;
            c.normalColor = normal;
            c.highlightedColor = Color.Lerp(normal, Color.white, 0.18f);
            c.pressedColor = PaletteEditorStyle.Pressed;
            c.selectedColor = normal;
            c.disabledColor = PaletteEditorStyle.Disabled;
            b.colors = c;
            var t = UIFactory.CreateText("Label", rt, label, style, font, Color.white, TextAlignmentOptions.Center);
            UIFactory.Stretch(t.rectTransform, 6f, 2f, 6f, 2f);
            t.enableAutoSizing = true;
            t.enableWordWrapping = false;
            buttonLabels.Add(t);
            b.onClick.AddListener(() => Guard(click));
            return b;
        }

        static void SetEnabled(Button b, bool on) {
            if (b.interactable != on) b.interactable = on;
            var label = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) label.alpha = on ? 1f : 0.55f;
        }

        void Guard(Action a) {
            try {
                a();
            } catch (Exception e) {
                Debug.LogWarning("[Palettes] " + e);
                Session.Say("Something went wrong: " + e.Message, true);
                Refresh(false);
            }
        }

        TMP_InputField MakeField(string name, TMP_InputField.ContentType type, int limit, string placeholder) {
            var res = new TMP_DefaultControls.Resources { inputField = style.uiSprite, standard = style.uiSprite, background = style.uiSprite };
            var go = TMP_DefaultControls.CreateInputField(res);
            go.name = name;
            go.transform.SetParent(content, false);
            SetLayer(go, content.gameObject.layer);
            var field = go.GetComponent<TMP_InputField>();
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.alignment = TextAlignmentOptions.MidlineLeft;
                t.color = PaletteEditorStyle.FieldText;
                t.enableWordWrapping = false;
            }
            var ph = field.placeholder as TextMeshProUGUI;
            if (ph != null) {
                ph.text = placeholder;
                ph.color = new Color(UIStyle.Ink.r, UIStyle.Ink.g, UIStyle.Ink.b, 0.45f);
            }
            field.contentType = type;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.characterLimit = limit;
            return field;
        }

        TMP_Dropdown MakeDropdown(string name) {
            var res = new TMP_DefaultControls.Resources {
                standard = style.uiSprite, background = style.uiSprite, inputField = style.uiSprite,
                knob = style.knobSprite, checkmark = style.checkmarkSprite, dropdown = style.dropdownArrow, mask = style.uiSprite
            };
            var go = TMP_DefaultControls.CreateDropdown(res);
            go.name = name;
            go.transform.SetParent(content, false);
            SetLayer(go, content.gameObject.layer);
            var d = go.GetComponent<TMP_Dropdown>();
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.color = PaletteEditorStyle.FieldText;
            }
            d.ClearOptions();
            return d;
        }

        static void SetLayer(GameObject go, int layer) {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        HsvRow MakeHsvRow(string caption, int max) {
            var r = new HsvRow();
            r.label = MakeText("Palette " + caption + " Label", caption, TextAlignmentOptions.MidlineLeft);
            r.sliderRt = UIFactory.CreateRect("Palette " + caption + " Slider", content);
            // Transparent hit area: the full row height takes the pointer (touch).
            UIFactory.AddImage(r.sliderRt, new Color(0f, 0f, 0f, 0f));
            r.track = UIFactory.CreateRect("Track", r.sliderRt);
            r.tex = NewTexture("YAFE palette editor " + caption, 64, 1, TextureWrapMode.Clamp);
            var trackImage = r.track.gameObject.AddComponent<RawImage>();
            trackImage.texture = r.tex;
            trackImage.raycastTarget = false;
            r.area = UIFactory.CreateRect("Handle Slide Area", r.sliderRt);
            r.handle = UIFactory.CreateRect("Handle", r.area);
            var outer = UIFactory.AddImage(r.handle, UIStyle.Ink, style.uiSprite, false);
            var inner = UIFactory.CreateRect("Inner", r.handle);
            UIFactory.Stretch(inner, 3f, 3f, 3f, 3f);
            var innerImage = UIFactory.AddImage(inner, Color.white, style.uiSprite, false);
            r.slider = r.sliderRt.gameObject.AddComponent<Slider>();
            r.slider.direction = Slider.Direction.LeftToRight;
            r.slider.minValue = 0f;
            r.slider.maxValue = max;
            r.slider.wholeNumbers = true;
            r.slider.handleRect = r.handle;
            r.slider.targetGraphic = innerImage;
            r.slider.transition = Selectable.Transition.None;
            r.slider.navigation = new Navigation { mode = Navigation.Mode.None };
            r.slider.onValueChanged.AddListener(_ => OnHsvChanged());
            outer.raycastTarget = false;
            return r;
        }

        StopHandle MakeHandle(int index) {
            var h = new StopHandle();
            h.root = UIFactory.CreateRect("Palette Stop " + index.ToString(CultureInfo.InvariantCulture), stopsRect);
            // The root is the hit area (at least the touch size), the border is the visible handle.
            UIFactory.AddImage(h.root, new Color(0f, 0f, 0f, 0f));
            h.border = UIFactory.CreateRect("Border", h.root);
            h.borderImage = UIFactory.AddImage(h.border, Color.white, style.uiSprite, false);
            var fillRt = UIFactory.CreateRect("Fill", h.border);
            UIFactory.Stretch(fillRt, 4f, 4f, 4f, 4f);
            h.fill = UIFactory.AddImage(fillRt, Color.black, style.uiSprite, false);
            var input = h.root.gameObject.AddComponent<PaletteStopInput>();
            input.editor = this;
            input.index = index;
            return h;
        }

        // In a mobile browser a text field asks with a browser dialog when it is selected (the next frame).
        void WirePrompt(TMP_InputField field, string message, Func<string> current, Action<string> apply) {
            field.onSelect.AddListener(_ => {
                if (!PaletteFiles.UsesPrompt) return;
                // The browser prompt blocks the page, so the end of the tap that opened it (pointer up, click) comes
                // after the prompt, and the field selects itself again. That is not a new tap: no second prompt. The
                // selection is dropped in the next Update (not here: the event system is still selecting).
                if (field == promptField && (Time.frameCount - promptClosedFrame <= 10
                                             || Time.realtimeSinceStartup - promptClosedTime < 0.5f)) {
                    dropPromptSelection = true;
                    return;
                }
                pendingPrompt = new PendingPrompt { field = field, message = message, current = current, apply = apply };
            });
        }

        void RunPrompt() {
            var p = pendingPrompt;
            pendingPrompt = null;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            string answer = PaletteFiles.Prompt(p.message, p.current());
            promptField = p.field;
            promptClosedFrame = Time.frameCount;
            promptClosedTime = Time.realtimeSinceStartup;
            if (answer != null) Guard(() => p.apply(answer));
            Refresh(true);
        }

        // ------------------------------------------------------------------ layout

        static void Put(RectTransform rt, float x, float y, float w, float h) {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
            rt.localScale = Vector3.one;
        }

        static void Put(Component c, float x, float y, float w, float h) {
            Put((RectTransform)c.transform, x, y, w, h);
        }

        void Layout() {
            var rc = ResponsiveCanvas.Instance;
            var layout = ResponsiveLayout.Instance;
            if (rc == null || layout == null) return;
            layoutVersion = rc.Version;
            var m = layout.Current;
            Vector2 safe = ((RectTransform)transform).rect.size;
            if (safe.x < 1f || safe.y < 1f) safe = SafeAreaFitter.SafeRectUnits(rc).size;
            font = Mathf.Max(20f, m.font);
            row = Mathf.Max(48f, m.rowHeight);
            float pad = Mathf.Max(12f, m.padding);
            float gap = Mathf.Max(6f, Mathf.Round(pad * 0.5f));
            float margin = Mathf.Max(8f, m.margin);
            bool wide = safe.x > safe.y * 1.15f;

            float cardW, cardH = Mathf.Max(row * 4f, safe.y - 2f * margin);
            if (wide) {
                // Right side of the page: the left view stays visible behind the dimmed background.
                cardW = Mathf.Min(safe.x - 2f * margin, Mathf.Clamp(safe.x * 0.58f, 760f, 1240f));
                card.anchorMin = card.anchorMax = new Vector2(1f, 0.5f);
                card.pivot = new Vector2(1f, 0.5f);
                card.anchoredPosition = new Vector2(-margin, 0f);
            } else {
                cardW = Mathf.Max(row * 4f, safe.x - 2f * margin);
                card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
                card.pivot = new Vector2(0.5f, 0.5f);
                card.anchoredPosition = Vector2.zero;
            }
            card.sizeDelta = new Vector2(cardW, cardH);

            float W = cardW - 2f * pad, x = pad, y = pad;
            float small = Mathf.Max(row, font * 2.4f);          // square buttons (<, >)
            float button = Mathf.Max(row * 1.6f, font * 4.6f);  // short text buttons
            handleWidth = Mathf.Max(26f, row * 0.5f);
            handleHeight = Mathf.Max(36f, row * 0.8f);
            float hit = Mathf.Max(handleWidth * 1.3f, rc.MinTouchUnits * 0.8f);

            // Title and Close.
            float closeW = Mathf.Max(button, font * 4.2f);
            Put(titleText, x, y, W - closeW - gap, row);
            Put(closeRt, x + W - closeW, y, closeW, row);
            y += row + gap;

            // Palette list, New, Copy (and the name in the wide layout).
            if (wide) {
                float nameLabelW = font * 3.2f;
                float listW = (W - 2f * button - nameLabelW - 4f * gap) * 0.5f;
                Put(listDropdown, x, y, listW, row);
                Put(newButton, x + listW + gap, y, button, row);
                Put(copyButton, x + listW + button + 2f * gap, y, button, row);
                float nx = x + listW + 2f * button + 3f * gap;
                Put(nameLabel, nx, y, nameLabelW, row);
                Put(nameField, nx + nameLabelW + gap, y, x + W - (nx + nameLabelW + gap), row);
                y += row + gap;
            } else {
                Put(listDropdown, x, y, W - 2f * button - 2f * gap, row);
                Put(newButton, x + W - 2f * button - gap, y, button, row);
                Put(copyButton, x + W - button, y, button, row);
                y += row + gap;
                float nameLabelW = font * 3.2f;
                Put(nameLabel, x, y, nameLabelW, row);
                Put(nameField, x + nameLabelW + gap, y, W - nameLabelW - gap, row);
                y += row + gap;
            }

            // Gradient bar and handles: the bar is inset by half a handle, so the handles at 0 and 1 stay inside.
            float inset = hit * 0.5f;
            Put(gradientImage, x + inset, y, W - 2f * inset, row);
            y += row;
            Put(stopsRect, x + inset, y, W - 2f * inset, handleHeight + 8f);
            y += handleHeight + 8f + gap;
            foreach (var h in handles) h.root.sizeDelta = new Vector2(hit, handleHeight + 8f);
            hitWidth = hit;

            // Stop row, colour row, hue, saturation, brightness: left column (wide) or full width.
            float colW = wide ? Mathf.Round((W - gap) * 0.56f) : W;
            float yCol = y;
            float posW = Mathf.Max(font * 4.2f, row * 1.6f);
            float labelW = Mathf.Max(font * 5.4f, row * 1.8f);
            float addW = Mathf.Max(font * 5.2f, row * 1.8f);
            float oneLine = 2f * small + labelW + posW + 2f * addW + 5f * gap;
            if (oneLine <= colW) {
                float sx = x;
                Put(prevButton, sx, yCol, small, row); sx += small + gap;
                Put(stopLabel, sx, yCol, labelW, row); sx += labelW + gap;
                Put(nextButton, sx, yCol, small, row); sx += small + gap;
                Put(positionField, sx, yCol, posW, row); sx += posW + gap;
                float rest = x + colW - sx;
                Put(addStopButton, sx, yCol, (rest - gap) * 0.5f, row);
                Put(deleteStopButton, sx + (rest + gap) * 0.5f, yCol, (rest - gap) * 0.5f, row);
                yCol += row + gap;
            } else {
                float lw = colW - 2f * small - posW - 3f * gap;
                Put(prevButton, x, yCol, small, row);
                Put(stopLabel, x + small + gap, yCol, lw, row);
                Put(nextButton, x + small + lw + 2f * gap, yCol, small, row);
                Put(positionField, x + colW - posW, yCol, posW, row);
                yCol += row + gap;
                Put(addStopButton, x, yCol, (colW - gap) * 0.5f, row);
                Put(deleteStopButton, x + (colW + gap) * 0.5f, yCol, (colW - gap) * 0.5f, row);
                yCol += row + gap;
            }

            float captionW = Mathf.Max(font * 6.4f, row * 2f);
            Put(colourLabel, x, yCol, captionW, row);
            Put(swatch.transform.parent, x + captionW + gap, yCol, Mathf.Max(row * 1.4f, font * 3f), row);
            float hexX = x + captionW + 2f * gap + Mathf.Max(row * 1.4f, font * 3f);
            Put(hexField, hexX, yCol, Mathf.Min(font * 6f, x + colW - hexX), row);
            yCol += row + gap;
            foreach (var r in hsv) {
                Put(r.label, x, yCol, captionW, row);
                Put(r.sliderRt, x + captionW + gap, yCol, colW - captionW - gap, row);
                float hw = Mathf.Max(18f, row * 0.36f);
                r.handle.anchorMin = new Vector2(0f, 0.08f);
                r.handle.anchorMax = new Vector2(0f, 0.92f);
                r.handle.sizeDelta = new Vector2(hw, 0f);
                r.area.anchorMin = Vector2.zero;
                r.area.anchorMax = Vector2.one;
                r.area.offsetMin = new Vector2(hw * 0.5f, 0f);
                r.area.offsetMax = new Vector2(-hw * 0.5f, 0f);
                r.track.anchorMin = new Vector2(0f, 0.3f);
                r.track.anchorMax = new Vector2(1f, 0.7f);
                r.track.offsetMin = new Vector2(hw * 0.5f, 0f);
                r.track.offsetMax = new Vector2(-hw * 0.5f, 0f);
                yCol += row + gap;
            }

            // Preview: right column (wide) or below the colour (narrow), aspect of the preview image.
            float aspect = PreviewWidth / (float)PreviewHeight;
            if (wide) {
                float px = x + colW + gap, pw = W - colW - gap;
                float labelH = font * 1.3f;
                Put(previewLabel, px, y, pw, labelH);
                float ph = Mathf.Min(yCol - y - gap - labelH, pw / aspect);
                float iw = ph * aspect;
                Put(previewImage, px + (pw - iw) * 0.5f, y + labelH, iw, ph);
                y = Mathf.Max(yCol, y + labelH + ph + gap);
            } else {
                y = yCol;
                float labelH = font * 1.3f;
                // What is left for the preview when the status and the two button rows fit too.
                float rest = cardH - y - pad - labelH - (row * 1.3f + gap) - 2f * (row + gap);
                float ph = Mathf.Clamp(rest, row * 1.6f, W / aspect);
                float iw = ph * aspect;
                Put(previewLabel, x, y, W, labelH);
                Put(previewImage, x + (W - iw) * 0.5f, y + labelH, iw, ph);
                y += labelH + ph + gap;
            }

            float statusH = wide ? row : row * 1.3f;
            Put(statusText, x, y, W, statusH);
            y += statusH + gap;

            var actions = new[] { saveButton, revertButton, deleteButton, importButton, exportButton, exportAllButton };
            int perRow = wide && (W - 5f * gap) / 6f >= font * 5.4f ? 6 : 3;
            float bw = (W - (perRow - 1) * gap) / perRow;
            for (int i = 0; i < actions.Length; i++) {
                int r = i / perRow, c = i % perRow;
                Put(actions[i], x + c * (bw + gap), y + r * (row + gap), bw, row);
            }
            y += (actions.Length / perRow) * (row + gap) - gap;
            content.sizeDelta = new Vector2(0f, y + pad);
            // The card is as high as its content (it scrolls when the screen is lower). In the narrow layout the
            // preview takes the free height first, up to the width of the card.
            if (y + pad < cardH) card.sizeDelta = new Vector2(cardW, y + pad);

            // Text sizes.
            foreach (var t in new[] { titleText }) { t.fontSizeMax = font * 1.25f; t.fontSizeMin = Mathf.Max(12f, font * 0.7f); }
            foreach (var t in new[] { nameLabel, stopLabel, colourLabel, previewLabel, hsv[0].label, hsv[1].label, hsv[2].label }) {
                t.fontSizeMax = font * 0.95f;
                t.fontSizeMin = Mathf.Max(11f, font * 0.6f);
            }
            statusText.enableAutoSizing = true;
            statusText.fontSizeMax = font * 0.85f;
            statusText.fontSizeMin = Mathf.Max(11f, font * 0.55f);
            foreach (var t in buttonLabels) {
                t.fontSizeMax = font * 0.9f;
                t.fontSizeMin = Mathf.Max(11f, font * 0.55f);
            }
            foreach (var f in new[] { nameField, positionField, hexField }) f.pointSize = font * 0.9f;
            LayoutDropdown(listDropdown);
        }

        float hitWidth = 40f;

        void LayoutDropdown(TMP_Dropdown d) {
            // As OptionsPanel.DropdownRow.ApplyMetrics.
            d.captionText.enableAutoSizing = true;
            d.captionText.fontSizeMax = font * 0.9f;
            d.captionText.fontSizeMin = Mathf.Max(11f, font * 0.55f);
            if (d.itemText != null) d.itemText.fontSize = font * 0.9f;
            float itemH = row * 0.9f;
            var item = d.template.Find("Viewport/Content/Item") as RectTransform;
            if (item != null) item.sizeDelta = new Vector2(item.sizeDelta.x, itemH);
            var list = d.template.Find("Viewport/Content") as RectTransform;
            if (list != null) list.sizeDelta = new Vector2(list.sizeDelta.x, itemH + 8f);
            int n = Mathf.Clamp(d.options.Count, 1, 7);
            d.template.sizeDelta = new Vector2(d.template.sizeDelta.x, n * itemH + 10f);
            var arrow = d.transform.Find("Arrow") as RectTransform;
            if (arrow != null) {
                float a = Mathf.Max(16f, font * 0.8f);
                arrow.sizeDelta = new Vector2(a, a);
                arrow.anchoredPosition = new Vector2(-a, 0f);
            }
            var cap = d.captionText.rectTransform;
            cap.offsetMax = new Vector2(-Mathf.Max(16f, font * 0.8f) * 1.8f, cap.offsetMax.y);
        }

        // ------------------------------------------------------------------ showing the session

        /// Shows the state of the session. force: also the text fields that have the focus.
        void Refresh(bool force) {
            if (Session == null) return;
            shownVersion = Session.Version;
            var w = Session.Working;
            // ASCII only: the font atlas of the UI (Ubuntu-Light SDF) is static and has only the ASCII characters.
            titleText.text = (Session.IsNew ? "New palette" : "Palettes") + (Session.HasUnsavedWork ? " (not saved)" : "");

            RefreshList();
            if (force || !nameField.isFocused) nameField.SetTextWithoutNotify(w.name);

            Color32[] lut = w.BuildLut();
            gradientTex.SetPixels32(lut);
            gradientTex.Apply(false);
            SyncHandles();

            int n = w.Count;
            stopLabel.text = n > 0 ? "Stop " + (Session.Selected + 1).ToString(CultureInfo.InvariantCulture) + " of "
                                     + n.ToString(CultureInfo.InvariantCulture) : "No stops";
            if (n > 0) {
                PaletteStop stop = Session.SelectedStop;
                if (force || !positionField.isFocused) positionField.SetTextWithoutNotify(PaletteCodec.PositionText(stop.position));
                swatch.color = stop.Color;
                if (force || !hexField.isFocused) hexField.SetTextWithoutNotify(PaletteGradient.ToHex(stop.Color));
                SyncHsv(stop.Color);
            }
            ShadePreview(lut);

            statusText.text = Session.Status;
            statusText.color = Session.StatusIsWarning ? PaletteEditorStyle.Warning : PaletteEditorStyle.SoftText;

            SetEnabled(saveButton, Session.Dirty);
            SetEnabled(revertButton, Session.HasUnsavedWork);
            SetEnabled(deleteStopButton, n > PaletteGradient.MinStops);
            SetEnabled(addStopButton, n < PaletteGradient.MaxStops);
            SetEnabled(prevButton, n > 1);
            SetEnabled(nextButton, n > 1);
            SetEnabled(exportAllButton, Session.Store.Count > 0);
        }

        void RefreshList() {
            var names = Session.Store.Names();
            int value = Session.StoreIndex;
            if (Session.IsNew) {
                names.Add((Session.Working.name.Length > 0 ? Session.Working.name : "Unnamed") + " (new)");
                value = names.Count - 1;
            }
            string key = string.Join("\u0001", names.ToArray());
            if (key != listKey) {
                listKey = key;
                listDropdown.ClearOptions();
                listDropdown.AddOptions(names);
                LayoutDropdown(listDropdown);
            }
            if (value >= 0 && value < names.Count) {
                listDropdown.SetValueWithoutNotify(value);
                listDropdown.RefreshShownValue();
            }
        }

        void SyncHandles() {
            var w = Session.Working;
            while (handles.Count < w.Count) {
                var h = MakeHandle(handles.Count);
                h.root.sizeDelta = new Vector2(hitWidth, handleHeight + 8f);
                handles.Add(h);
            }
            for (int i = 0; i < handles.Count; i++) {
                var h = handles[i];
                bool on = i < w.Count;
                if (h.root.gameObject.activeSelf != on) h.root.gameObject.SetActive(on);
                if (!on) continue;
                PaletteStop stop = w[i];
                bool selected = i == Session.Selected;
                float t = stop.position / (float)PaletteGradient.Scale;
                h.root.anchorMin = h.root.anchorMax = new Vector2(t, 0.5f);
                h.root.pivot = new Vector2(0.5f, 0.5f);
                h.root.anchoredPosition = Vector2.zero;
                h.border.anchorMin = h.border.anchorMax = new Vector2(0.5f, selected ? 0.5f : 0.55f);
                h.border.pivot = new Vector2(0.5f, 0.5f);
                h.border.anchoredPosition = Vector2.zero;
                h.border.sizeDelta = selected ? new Vector2(handleWidth * 1.2f, handleHeight)
                                              : new Vector2(handleWidth, handleHeight * 0.8f);
                h.borderImage.color = selected ? PaletteEditorStyle.Selected : Color.white;
                h.fill.color = stop.Color;
            }
            if (Session.Selected >= 0 && Session.Selected < w.Count) {
                handles[Session.Selected].root.SetAsLastSibling();
                float t = w[Session.Selected].position / (float)PaletteGradient.Scale;
                marker.anchorMin = new Vector2(t, 0f);
                marker.anchorMax = new Vector2(t, 1f);
                marker.pivot = new Vector2(0.5f, 0.5f);
                marker.sizeDelta = new Vector2(5f, 0f);
                marker.anchoredPosition = Vector2.zero;
                marker.gameObject.SetActive(true);
            } else {
                marker.gameObject.SetActive(false);
            }
        }

        // The sliders follow the colour of the stop; a colour the sliders made keeps their hue and saturation.
        void SyncHsv(Color32 c) {
            if (!hsvValid || c.r != hsvColor.r || c.g != hsvColor.g || c.b != hsvColor.b) {
                float h, s, v;
                Color.RGBToHSV(c, out h, out s, out v);
                if (s > 0f && v > 0f) hue = h;   // grey and black keep the hue
                if (v > 0f) sat = s;             // black keeps the saturation
                val = v;
                hsvColor = c;
                hsvValid = true;
            }
            hsv[0].slider.SetValueWithoutNotify(Mathf.Round(hue * 360f));
            hsv[1].slider.SetValueWithoutNotify(Mathf.Round(sat * 100f));
            hsv[2].slider.SetValueWithoutNotify(Mathf.Round(val * 100f));
            hsv[0].label.text = "Hue " + Mathf.RoundToInt(hue * 360f).ToString(CultureInfo.InvariantCulture);
            hsv[1].label.text = "Saturation " + Mathf.RoundToInt(sat * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            hsv[2].label.text = "Brightness " + Mathf.RoundToInt(val * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            if (!Mathf.Approximately(shownHue, hue) || !Mathf.Approximately(shownVal, val)) {
                float hh = hue, vv = val;
                FillTrack(hsv[1].tex, k => Color.HSVToRGB(hh, k, vv));
            }
            if (!Mathf.Approximately(shownHue, hue) || !Mathf.Approximately(shownSat, sat)) {
                float hh = hue, ss = sat;
                FillTrack(hsv[2].tex, k => Color.HSVToRGB(hh, ss, k));
            }
            shownHue = hue;
            shownSat = sat;
            shownVal = val;
        }

        static void FillTrack(Texture2D tex, Func<float, Color> f) {
            var px = new Color32[tex.width];
            for (int i = 0; i < px.Length; i++) px[i] = f(i / (float)(px.Length - 1));
            tex.SetPixels32(px);
            tex.Apply(false);
        }

        /// The Mandelbrot set with the continuous count of the renderers (FractalKernel.PaletteCount); NaN inside.
        /// Computed one time; a palette change only shades it again.
        static double[] PreviewCounts() {
            if (previewCounts != null) return previewCounts;
            var p = KernelParams.FromView(PreviewWidth, PreviewHeight, 1.25, 1.25, -0.75, 0.0, 250, 2.0, 2, 5000,
                                          FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0.0, 0.0,
                                          Colormaps.UltraFractal, true);
            var counts = new double[PreviewWidth * PreviewHeight];
            for (int py = 0; py < PreviewHeight; py++) {
                double y = p.PixelY(py);
                for (int px = 0; px < PreviewWidth; px++) {
                    PixelResult r = FractalKernel.Evaluate(in p, p.PixelX(px), y);
                    counts[py * PreviewWidth + px] = r.Kind == PixelKind.Escaped ? FractalKernel.PaletteCount(in p, r) : double.NaN;
                }
            }
            previewCounts = counts;
            return counts;
        }

        void ShadePreview(Color32[] lut) {
            double[] counts = PreviewCounts();
            if (previewPixels == null) previewPixels = new Color32[counts.Length];
            for (int k = 0; k < counts.Length; k++) {
                double c = counts[k];
                previewPixels[k] = double.IsNaN(c) ? Colormaps.Black : PaletteLut.ShadeTable(lut, c);
            }
            previewTex.SetPixels32(previewPixels);
            previewTex.Apply(false);
        }

        // ------------------------------------------------------------------ input

        void OnListChanged(int index) {
            Guard(() => {
                if (index >= 0 && index < Session.Store.Count) Session.SelectPalette(index);
                // Also puts the list back when the session asks for a second request first.
                Refresh(true);
            });
        }

        void ApplyPosition(string text) {
            double v;
            string s = (text ?? "").Trim();
            bool percent = s.EndsWith("%", StringComparison.Ordinal);
            if (percent) s = s.Substring(0, s.Length - 1).Trim();
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v)) {
                if (percent) v /= 100.0;
                Session.MoveSelected(PaletteGradient.ToPosition(Math.Min(1.0, Math.Max(0.0, v))));
            } else if (s.Length > 0) {
                Session.Say("Write the position as a number from 0 to 1 (for example 0.25).", true);
            }
            Refresh(true);
        }

        void ApplyHex(string text) {
            Color32 c;
            if (PaletteGradient.TryParseHex(text, out c)) {
                if (Session.Working.Count > 0) {
                    Color32 old = Session.SelectedStop.Color;
                    if (old.r != c.r || old.g != c.g || old.b != c.b) Session.SetSelectedColor(c);
                }
            } else if (!string.IsNullOrEmpty(text) && text.Trim().Length > 0) {
                Session.Say("Write the colour as #RRGGBB (for example #FF8800).", true);
            }
            Refresh(true);
        }

        void OnHsvChanged() {
            if (Session.Working.Count == 0) return;
            hue = hsv[0].slider.value / 360f;
            sat = hsv[1].slider.value / 100f;
            val = hsv[2].slider.value / 100f;
            Color32 c = Color.HSVToRGB(Mathf.Clamp01(hue >= 1f ? 0f : hue), sat, val);
            c.a = 255;
            hsvColor = c;
            hsvValid = true;
            Session.SetSelectedColor(c);
            Refresh(false);
        }

        /// Tap or click on the gradient bar: a new colour stop at that position, with the colour the gradient has there.
        internal void OnBarClick(PointerEventData e) {
            Guard(() => {
                float t;
                if (!PhaseAt(e, out t)) return;
                Session.AddStop(PaletteGradient.ToPosition(t));
                Refresh(false);
            });
        }

        internal void OnStopDown(int index, PointerEventData e) {
            Guard(() => {
                if (index < 0 || index >= Session.Working.Count) return;
                Session.SelectStop(index);
                float t;
                dragOffset = PhaseAt(e, out t) ? t - Session.SelectedStop.position / (float)PaletteGradient.Scale : 0f;
                Refresh(false);
            });
        }

        internal void OnStopDrag(PointerEventData e) {
            Guard(() => {
                float t;
                if (Session.Working.Count == 0 || !PhaseAt(e, out t)) return;
                Session.MoveSelected(PaletteGradient.ToPosition(Mathf.Clamp01(t - dragOffset)));
                Refresh(false);
            });
        }

        // Phase 0 .. 1 of a pointer position along the gradient bar.
        bool PhaseAt(PointerEventData e, out float t) {
            t = 0f;
            var bar = (RectTransform)gradientImage.transform;
            Vector2 local;
            Camera cam = e.pressEventCamera != null ? e.pressEventCamera : e.enterEventCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(bar, e.position, cam, out local)) return false;
            Rect r = bar.rect;
            if (r.width <= 0f) return false;
            t = Mathf.Clamp01((local.x - r.xMin) / r.width);
            return true;
        }

        // ------------------------------------------------------------------ actions

        void Save() {
            if (!Session.Save()) {
                Refresh(true);
                return;
            }
            string name = Session.Working.name;
            if (PaletteRuntime.UseOnPage(Page, name)) {
                Session.Say("Saved '" + name + "'. The page uses it now.", false);
            }
            Refresh(true);
        }

        void Import() {
            PaletteFiles.FinishImport(PaletteRuntime.HostName, "OnPaletteFile",
                (fileName, text) => { Session.Import(fileName, text); Refresh(true); },
                message => { Session.Say(message, true); Refresh(true); });
        }

        /// The browser file input sends the file here (PaletteHost.OnPaletteFile): "F&lt;name&gt;\n&lt;text&gt;" or
        /// "E&lt;message&gt;".
        public void OnBrowserFile(string payload) {
            Guard(() => {
                string fileName, text, error;
                if (PaletteFiles.TrySplitBrowserFile(payload, out fileName, out text, out error)) Session.Import(fileName, text);
                else Session.Say("Import: " + error, true);
                Refresh(true);
            });
        }

        void Export(bool all) {
            if (all && Session.Store.Count == 0) {
                Session.Say("There are no saved palettes to export.", true);
                Refresh(true);
                return;
            }
            bool failed;
            string message = PaletteFiles.Export(Session.ExportFileName(all), Session.ExportJson(all), out failed);
            if (message != null) Session.Say(message, failed);
            Refresh(true);
        }

        // ------------------------------------------------------------------ for the tests and the browser check

        /// Text of the status line as it is shown.
        public string StatusText { get { return statusText != null ? statusText.text : ""; } }

        /// Colours of the preview image as it is shown (row 0 = bottom).
        public Color32[] PreviewPixels() { return previewPixels != null ? (Color32[])previewPixels.Clone() : null; }
    }

    // Tap or click on the gradient bar of the palette editor.
    public sealed class PaletteBarInput : MonoBehaviour, IPointerClickHandler {
        public PaletteEditor editor;
        public void OnPointerClick(PointerEventData e) {
            if (editor != null && e.button == PointerEventData.InputButton.Left) editor.OnBarClick(e);
        }
    }

    // A colour stop handle of the palette editor: pointer-down selects the stop, a drag moves it along the bar.
    public sealed class PaletteStopInput : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler {
        public PaletteEditor editor;
        public int index;
        public void OnPointerDown(PointerEventData e) { if (editor != null) editor.OnStopDown(index, e); }
        public void OnBeginDrag(PointerEventData e) { if (editor != null) editor.OnStopDrag(e); }
        public void OnDrag(PointerEventData e) { if (editor != null) editor.OnStopDrag(e); }
        public void OnEndDrag(PointerEventData e) { }
    }
}
