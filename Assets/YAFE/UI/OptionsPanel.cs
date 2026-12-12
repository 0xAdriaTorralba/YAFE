using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    // ---- Descriptors -------------------------------------------------------------------------------------------
    // A descriptor says what a row shows and how it reads and writes its value. The panel builds the controls,
    // keeps them in sync with the getters and hides rows whose 'visible' returns false.

    public abstract class OptionDescriptor {
        public string id;
        public string label;
        public Func<bool> visible;
        // Presentation hints for the UI Toolkit shell ([43] phase 2b). The uGUI panel ignores them. ShellHints sets
        // them for the built-in rows; a registered extra can set its own.
        public OptionHints hints;
    }

    // How the UI Toolkit shell draws a row. Default: slider, switch, menu row or button by descriptor type.
    public enum OptionStyle {
        Default,
        Swatches,   // DropdownOption: a horizontal strip of colour swatches (thumbnail per choice)
        Grid,       // DropdownOption: a grid of pictures, three per line (thumbnail per choice)
        Stepper,    // SliderOption: the value and minus / plus buttons
        Segmented,  // DropdownOption: a segmented control under the label
        PlayPause,  // SliderOption: a slider with a play / pause button (0 = paused; play restores the last value)
        Nav,        // ButtonOption: a plain row with a chevron (opens another screen)
    }

    public sealed class OptionHints {
        public OptionStyle style;
        // Subhead over the first row of a run of rows with the same group ("Fractal", "Orbit image").
        public string group;
        // The group is a sub-block: indented, with an accent line on the left.
        public bool inset;
        // The tab of the shell, when it is not the OptionSections group of the row.
        public OptionSection? tab;
        // Order in the tab (lower first); rows without an order keep theirs after the ordered rows.
        public int order;
        // A shorter label for the shell; null keeps the label.
        public string label;
        // Hide the label (a swatch strip under its subhead).
        public bool noLabel;
        // Swatches and Grid: the picture and the short name of choice i (null: the choice text).
        public Func<int, string, Texture> thumbnail;
        public Func<string, string> shortName;
        // Stepper: the step.
        public float step = 1f;
        // Number format of the shown value (null keeps the descriptor's format): "0.0" shows 2 as "2.0".
        public string format;
        // Swatches and Grid: the display rank of a choice (lower first; equal ranks keep the list order). Null keeps
        // the list order. The choice indices stay those of the descriptor.
        public Func<string, int> rank;
        // A short note under the row (the swipe hint of the colour-mode strip); with noteTouchOnly only on touch screens.
        public string note;
        public bool noteTouchOnly;
    }

    public sealed class SliderOption : OptionDescriptor {
        public float min, max;
        // Optional live range (a family change can change the degree range); null keeps min/max.
        public Func<float> getMin, getMax;
        public bool wholeNumbers = true;
        public Func<float> get;
        public Action<float> set;
        public Action commit;      // called when the user releases the slider or submits the value field
        public string format = "0";
    }

    public sealed class ToggleOption : OptionDescriptor {
        public Func<bool> get;
        public Action<bool> set;
        // Optional: false greys the row out and ignores input (the original toggle is disabled).
        public Func<bool> interactable;
    }

    public sealed class DropdownOption : OptionDescriptor {
        public Func<IList<string>> options;
        public Func<int> get;
        public Action<int> set;
    }

    public sealed class ButtonOption : OptionDescriptor {
        public Action click;
        public Action pointerDown; // browsers only allow downloads from a pointer-down handler (WebGL export)
    }

    public sealed class HeaderOption : OptionDescriptor { }

    // Starts a task group of the panel (OptionSections); the rows after it, up to the next group, belong to it.
    public sealed class SectionOption : OptionDescriptor {
        public OptionSection section;
    }

    // Short factory methods for descriptor lists.
    public static class Options {
        public static HeaderOption Header(string text) {
            return new HeaderOption { id = "header:" + text, label = text };
        }

        public static SectionOption Section(OptionSection section) {
            return new SectionOption { id = "section:" + section, label = OptionSections.Title(section), section = section };
        }

        public static SliderOption Slider(string id, string label, float min, float max, bool whole,
                                          Func<float> get, Action<float> set, Action commit = null, Func<bool> visible = null) {
            return new SliderOption { id = id, label = label, min = min, max = max, wholeNumbers = whole,
                                      get = get, set = set, commit = commit, visible = visible, format = whole ? "0" : "0.00" };
        }

        public static ToggleOption Toggle(string id, string label, Func<bool> get, Action<bool> set, Func<bool> visible = null) {
            return new ToggleOption { id = id, label = label, get = get, set = set, visible = visible };
        }

        public static DropdownOption Dropdown(string id, string label, Func<IList<string>> options, Func<int> get,
                                              Action<int> set, Func<bool> visible = null) {
            return new DropdownOption { id = id, label = label, options = options, get = get, set = set, visible = visible };
        }

        public static ButtonOption Button(string id, string label, Action click, Action pointerDown = null, Func<bool> visible = null) {
            return new ButtonOption { id = id, label = label, click = click, pointerDown = pointerDown, visible = visible };
        }
    }

    // ---- Panel ---------------------------------------------------------------------------------------------------

    // Scrollable, data-driven options panel. Build it from a descriptor list; no scene edits are needed for new options.
    // Rows are grouped in task sections (SectionOption). A section header folds and unfolds its rows; the panel keeps
    // the folded state of each page and section for the rest of the session.
    public class OptionsPanel : MonoBehaviour {

        public UIStyle style;
        public float rowHeight = 56f;
        public float fontSize = 24f;
        public float padding = 16f;
        public float smallFont = 19.5f;     // section titles, value fields
        public float pointUnits = 1.5f;     // canvas units per point
        public float touchUnits = 0f;       // minimum touch target (0 without touch input)

        public RectTransform Content { get; private set; }
        public ScrollRect Scroll { get; private set; }
        public int RowCount { get { return rows.Count; } }

        private readonly List<Row> rows = new List<Row>();
        private readonly List<Section> sections = new List<Section>();
        private float nextSync;

        // Folded state per "<panel name>/<section>", kept for the session (not saved).
        static readonly Dictionary<string, bool> foldMemory = new Dictionary<string, bool>();

        public static OptionsPanel Create(string name, Transform parent, UIStyle style) {
            var root = UIFactory.CreateRect(name, parent);
            UIFactory.Stretch(root);
            var panel = root.gameObject.AddComponent<OptionsPanel>();
            panel.style = style;
            panel.BuildScaffold();
            return panel;
        }

        void BuildScaffold() {
            var root = (RectTransform)transform;
            Scroll = gameObject.AddComponent<ScrollRect>();
            Scroll.horizontal = false;
            Scroll.vertical = true;
            Scroll.movementType = ScrollRect.MovementType.Clamped;
            Scroll.scrollSensitivity = 40f;

            var viewport = UIFactory.CreateRect("Viewport", root);
            UIFactory.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            var vpImage = UIFactory.AddImage(viewport, new Color(0f, 0f, 0f, 0f));
            vpImage.raycastTarget = true; // lets touch drags scroll between rows

            Content = UIFactory.CreateRect("Content", viewport);
            Content.anchorMin = new Vector2(0f, 1f);
            Content.anchorMax = new Vector2(1f, 1f);
            Content.pivot = new Vector2(0.5f, 1f);
            Content.anchoredPosition = Vector2.zero;
            Content.sizeDelta = Vector2.zero;
            var layout = Content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            var fitter = Content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Slim scroll indicator, only while the rows are longer than the panel.
            var bar = UIFactory.CreateRect("Scrollbar", root);
            bar.anchorMin = new Vector2(1f, 0f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(1f, 0.5f);
            bar.sizeDelta = new Vector2(6f, 0f);
            var barBg = UIFactory.AddImage(bar, UIStyle.Clear);
            barBg.raycastTarget = false;
            var area = UIFactory.CreateRect("Sliding Area", bar);
            UIFactory.Stretch(area);
            var handle = UIFactory.CreateRect("Handle", area);
            UIFactory.Stretch(handle);
            var handleImg = UIFactory.AddImage(handle, UIStyle.Border, style != null ? style.pillSprite : null, false);
            var sb = bar.gameObject.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handle;
            sb.targetGraphic = handleImg;
            sb.interactable = false;
            sb.transition = Selectable.Transition.None;

            Scroll.viewport = viewport;
            Scroll.content = Content;
            Scroll.verticalScrollbar = sb;
            Scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            Scroll.verticalScrollbarSpacing = 0f;
        }

        public void Build(IEnumerable<OptionDescriptor> descriptors) {
            foreach (var r in rows) {
                if (r.root != null) Destroy(r.root.gameObject);
            }
            foreach (var s in sections) {
                if (s.root != null) Destroy(s.root.gameObject);
            }
            rows.Clear();
            sections.Clear();
            Section current = null;
            foreach (var d in descriptors) {
                if (d == null) continue;
                if (d is SectionOption) {
                    current = CreateSection((SectionOption)d);
                    sections.Add(current);
                    rows.Add(current.header);
                    continue;
                }
                var row = CreateRow(d, current != null ? current.rows : Content);
                if (row == null) continue;
                rows.Add(row);
                if (current != null) current.members.Add(row);
            }
            ApplyMetrics();
            Sync(true);
        }

        public void SetMetrics(float rowHeight, float fontSize, float padding) {
            SetMetrics(rowHeight, fontSize, padding, Mathf.Max(10f, fontSize * UIStyle.TypeSmall), pointUnits);
        }

        public void SetMetrics(float rowHeight, float fontSize, float padding, float smallFont, float pointUnits, float touchUnits = 0f) {
            if (Mathf.Approximately(rowHeight, this.rowHeight) && Mathf.Approximately(fontSize, this.fontSize)
                && Mathf.Approximately(padding, this.padding) && Mathf.Approximately(smallFont, this.smallFont)
                && Mathf.Approximately(pointUnits, this.pointUnits) && Mathf.Approximately(touchUnits, this.touchUnits)) return;
            this.touchUnits = touchUnits;
            this.rowHeight = rowHeight;
            this.fontSize = fontSize;
            this.padding = padding;
            this.smallFont = smallFont;
            this.pointUnits = Mathf.Max(0.01f, pointUnits);
            ApplyMetrics();
        }

        void Update() {
            if (Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 0.15f;
            Sync(false);
        }

        public void Sync(bool force) {
            foreach (var r in rows) r.Sync(force);
            // A section with no visible row (all its options are off for the current mode) is hidden as a whole.
            foreach (var s in sections) {
                bool any = false;
                foreach (var m in s.members) {
                    if (m.root != null && m.root.gameObject.activeSelf) { any = true; break; }
                }
                if (s.root.gameObject.activeSelf != any) s.root.gameObject.SetActive(any);
            }
        }

        // ---- sections ----

        class Section {
            public OptionSection id;
            public RectTransform root, rows;
            public SectionRow header;
            public readonly List<Row> members = new List<Row>();
            public bool folded;
        }

        string FoldKey(OptionSection s) { return name + "/" + s; }

        public IEnumerable<OptionSection> SectionIds {
            get { foreach (var s in sections) yield return s.id; }
        }

        public bool HasSection(OptionSection id) { return FindSection(id) != null; }

        public bool IsFolded(OptionSection id) {
            var s = FindSection(id);
            return s != null && s.folded;
        }

        public void SetFolded(OptionSection id, bool folded) {
            var s = FindSection(id);
            if (s == null) return;
            s.folded = folded;
            foldMemory[FoldKey(id)] = folded;
            s.rows.gameObject.SetActive(!folded);
            s.header.ShowFolded(folded);
        }

        // Unfolds a section and scrolls it to the top of the panel (the Export button of the dock uses it).
        public bool Reveal(OptionSection id) {
            var s = FindSection(id);
            if (s == null) return false;
            if (!s.root.gameObject.activeSelf) return false;
            SetFolded(id, false);
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(Content);
            var viewport = Scroll.viewport;
            float contentH = Content.rect.height, viewH = viewport.rect.height;
            float top = -s.root.anchoredPosition.y - s.root.rect.height * (1f - s.root.pivot.y);
            float y = Mathf.Clamp(top, 0f, Mathf.Max(0f, contentH - viewH));
            Scroll.StopMovement();
            Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, y);
            return true;
        }

        // Header of the section of a row, by row id; null when the row is not in this panel.
        public OptionSection? SectionOf(string rowId) {
            foreach (var s in sections) {
                foreach (var m in s.members) if (m.descriptor != null && m.descriptor.id == rowId) return s.id;
            }
            return null;
        }

        Section FindSection(OptionSection id) {
            foreach (var s in sections) if (s.id == id) return s;
            return null;
        }

        Section CreateSection(SectionOption d) {
            var s = new Section { id = d.section };
            s.root = UIFactory.CreateRect("Section " + d.label, Content);
            var vlg = s.root.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.childControlHeight = true;
            vlg.childControlWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childForceExpandWidth = true;

            var header = new SectionRow { descriptor = d, owner = this, section = d.section };
            header.root = UIFactory.CreateRect("Section Header " + d.label, s.root);
            header.layout = header.root.gameObject.AddComponent<LayoutElement>();
            header.Build(style, d.label);
            s.header = header;

            s.rows = UIFactory.CreateRect("Rows", s.root);
            var rvlg = s.rows.gameObject.AddComponent<VerticalLayoutGroup>();
            rvlg.childControlHeight = true;
            rvlg.childControlWidth = true;
            rvlg.childForceExpandHeight = false;
            rvlg.childForceExpandWidth = true;

            s.folded = foldMemory.TryGetValue(FoldKey(d.section), out bool f) ? f : OptionSections.FoldedByDefault(d.section);
            s.rows.gameObject.SetActive(!s.folded);
            header.ShowFolded(s.folded);
            header.button.onClick.AddListener(() => SetFolded(s.id, !s.folded));
            return s;
        }

        // ---- rows ----

        abstract class Row {
            public RectTransform root;
            public LayoutElement layout;
            public TextMeshProUGUI label;
            public OptionDescriptor descriptor;
            public bool interacting;

            public virtual void Sync(bool force) {
                bool show = descriptor.visible == null || SafeGet(descriptor.visible, true);
                if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            }

            public abstract void ApplyMetrics(OptionsPanel p);
        }

        static T SafeGet<T>(Func<T> f, T fallback) {
            if (f == null) return fallback;
            try { return f(); } catch (Exception e) { Debug.LogWarning("[OptionsPanel] getter failed: " + e.Message); return fallback; }
        }

        static void SafeCall(Action a) {
            if (a == null) return;
            try { a(); } catch (Exception e) { Debug.LogWarning("[OptionsPanel] action failed: " + e.Message); }
        }

        Row CreateRow(OptionDescriptor d, RectTransform parent) {
            if (d is HeaderOption) return CreateHeader((HeaderOption)d, parent);
            if (d is SliderOption) return CreateSlider((SliderOption)d, parent);
            if (d is ToggleOption) return CreateToggle((ToggleOption)d, parent);
            if (d is DropdownOption) return CreateDropdown((DropdownOption)d, parent);
            if (d is ButtonOption) return CreateButton((ButtonOption)d, parent);
            return null;
        }

        TextMeshProUGUI NewLabel(RectTransform row, OptionDescriptor d) {
            var t = UIFactory.CreateText("Label", row, OptionSections.DisplayLabel(d.id, d.label), style, fontSize, UIStyle.TextPrimary);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        void ApplyMetrics() {
            var vlg = Content != null ? Content.GetComponent<VerticalLayoutGroup>() : null;
            if (vlg != null) {
                int side = Mathf.RoundToInt(padding);
                vlg.padding = new RectOffset(side, side, Mathf.RoundToInt(UIStyle.Space2 * pointUnits), Mathf.RoundToInt(UIStyle.Space6 * pointUnits));
                vlg.spacing = 0f;
            }
            if (Scroll != null && Scroll.verticalScrollbar != null) {
                ((RectTransform)Scroll.verticalScrollbar.transform).sizeDelta = new Vector2(Mathf.Round(4f * pointUnits), 0f);
            }
            foreach (var r in rows) r.ApplyMetrics(this);
        }

        float Pt(float points) { return points * pointUnits; }

        // Height of the controls inside a row (fields, dropdowns, buttons): 32 pt with a mouse; on a touch screen at
        // least the touch target (44 pt).
        float ControlHeight() {
            float h = Mathf.Min(rowHeight - Pt(8f), Mathf.Max(Pt(32f), rowHeight - Pt(12f)));
            return Mathf.Min(rowHeight, Mathf.Max(h, touchUnits));
        }

        // Share of a row for the label of a slider or dropdown row (one label column for both kinds). 38 %: the
        // dropdowns of the 320 pt side panel show their values whole ("Escape Algorithm", "Colormap 1 (Sin)"); a
        // longer label takes a second line.
        public const float LabelColumn = 0.38f;

        // Splits a row: label on the left, control area on the right.
        static void LayoutLabelAndControl(Row row, RectTransform control, OptionsPanel p, float labelFraction = 0.42f) {
            row.layout.preferredHeight = p.rowHeight;
            row.layout.minHeight = p.rowHeight;
            row.label.rectTransform.anchorMin = new Vector2(0f, 0f);
            row.label.rectTransform.anchorMax = new Vector2(labelFraction, 1f);
            row.label.rectTransform.offsetMin = Vector2.zero;
            row.label.rectTransform.offsetMax = new Vector2(-p.Pt(UIStyle.Space3), 0f);
            UIStyle.Type(row.label, p.style, p.fontSize, row.label.color);
            row.label.enableAutoSizing = false;
            // Label column rows: a long label takes a second line instead of an ellipsis (two lines fit a row).
            row.label.textWrappingMode = (labelFraction < 0.5f) ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            control.anchorMin = new Vector2(labelFraction, 0f);
            control.anchorMax = new Vector2(1f, 1f);
            control.offsetMin = Vector2.zero;
            control.offsetMax = Vector2.zero;
            control.pivot = new Vector2(0.5f, 0.5f);
        }

        // A field background: Raised fill with a Border edge (the edge has 3:1 contrast on the panel).
        static Image Field(RectTransform rt, UIStyle style) {
            var img = UIFactory.AddImage(rt, UIStyle.Raised, style.uiSprite);
            var edge = rt.Find("Edge") as RectTransform;
            if (edge == null) {
                edge = UIFactory.CreateRect("Edge", rt);
                edge.SetAsFirstSibling();
                UIFactory.Stretch(edge);
                UIFactory.AddImage(edge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusSmall, 1f), false);
                edge.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }
            return img;
        }

        static ColorBlock FieldColours() {
            var c = ColorBlock.defaultColorBlock;
            c.normalColor = Color.white;
            c.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            c.pressedColor = new Color(1.4f, 1.4f, 1.4f, 1f);
            c.selectedColor = Color.white;
            c.disabledColor = new Color(1f, 1f, 1f, 0.45f);
            c.colorMultiplier = 1f;
            c.fadeDuration = 0.08f;
            return c;
        }

        // ---- section header ----
        class SectionRow : Row {
            public OptionsPanel owner;
            public OptionSection section;
            public YafeButton button;
            public Image chevron;
            public RectTransform divider;

            public void Build(UIStyle style, string title) {
                var bg = UIFactory.AddImage(root, Color.white, style.uiSprite);
                button = root.gameObject.AddComponent<YafeButton>();
                label = UIFactory.CreateText("Title", root, title.ToUpperInvariant(), style, 16f, UIStyle.TextSecondary);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                chevron = UIFactory.AddIcon(root, "chevron-down", UIStyle.TextSecondary, 16f, "Chevron");
                // Chrome colours: secondary text at rest, primary text and a fill on hover.
                button.secondForeground = chevron;
                button.Setup(bg, label, YafeButton.Kind.Chrome, style);
                divider = UIFactory.CreateRect("Divider", root);
                UIFactory.AddImage(divider, UIStyle.Line, null, false);
                divider.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }

            public void ShowFolded(bool folded) {
                chevron.sprite = ProceduralIcons.Get(folded ? "chevron-right" : "chevron-down");
                Tooltip.Attach(root.gameObject, folded ? "Show " + descriptor.label : "Hide " + descriptor.label);
            }

            public override void Sync(bool force) { }

            public override void ApplyMetrics(OptionsPanel p) {
                float h = Mathf.Max(p.Pt(40f), Mathf.Min(p.rowHeight, p.Pt(44f)));
                layout.preferredHeight = h;
                layout.minHeight = h;
                UIStyle.Type(label, p.style, p.smallFont, label.color, true);
                label.characterSpacing = UIStyle.SectionTracking;
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = new Vector2(0f, 0f);
                label.rectTransform.offsetMax = new Vector2(-h, 0f);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                var c = (RectTransform)chevron.transform;
                float s = p.Pt(18f);
                c.anchorMin = c.anchorMax = new Vector2(1f, 0.5f);
                c.pivot = new Vector2(1f, 0.5f);
                c.sizeDelta = new Vector2(s, s);
                c.anchoredPosition = new Vector2(-p.Pt(4f), 0f);
                divider.anchorMin = new Vector2(0f, 1f);
                divider.anchorMax = new Vector2(1f, 1f);
                divider.pivot = new Vector2(0.5f, 1f);
                divider.sizeDelta = new Vector2(0f, Mathf.Max(1f, p.Pt(1f)));
                divider.anchoredPosition = Vector2.zero;
                // No line above the first section.
                divider.gameObject.SetActive(root.parent != null && root.parent.GetSiblingIndex() > 0);
            }
        }

        // ---- header (descriptor lists without sections) ----
        class HeaderRow : Row {
            public override void ApplyMetrics(OptionsPanel p) {
                layout.preferredHeight = Mathf.Max(p.Pt(36f), p.rowHeight * 0.75f);
                layout.minHeight = layout.preferredHeight;
                UIFactory.Stretch(label.rectTransform);
                UIStyle.Type(label, p.style, p.smallFont, UIStyle.TextSecondary, true);
                label.characterSpacing = UIStyle.SectionTracking;
            }
        }

        Row CreateHeader(HeaderOption d, RectTransform parent) {
            var row = new HeaderRow { descriptor = d };
            row.root = UIFactory.CreateRect("Header " + d.label, parent);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d);
            row.label.text = d.label.ToUpperInvariant();
            row.label.alignment = TextAlignmentOptions.BottomLeft;
            row.label.color = UIStyle.TextSecondary;
            return row;
        }

        // ---- slider ----
        class SliderRow : Row {
            public SliderOption opt;
            public Slider slider;
            public TMP_InputField field;
            public RectTransform control;
            float lastShown = float.NaN;

            public override void ApplyMetrics(OptionsPanel p) {
                LayoutLabelAndControl(this, control, p, LabelColumn);
                float fieldW = Mathf.Max(p.Pt(56f), p.fontSize * 3.2f);
                float fieldH = p.ControlHeight();
                var srt = (RectTransform)slider.transform;
                srt.anchorMin = new Vector2(0f, 0f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.offsetMin = new Vector2(p.Pt(4f), 0f);
                srt.offsetMax = new Vector2(-fieldW - p.Pt(UIStyle.Space4), 0f);
                float track = Mathf.Max(2f, p.Pt(4f));
                float knob = p.Pt(18f);
                var handle = slider.handleRect;
                if (handle != null) {
                    handle.anchorMin = new Vector2(handle.anchorMin.x, 0.5f);
                    handle.anchorMax = new Vector2(handle.anchorMax.x, 0.5f);
                    handle.sizeDelta = new Vector2(knob, knob);
                }
                var bg = slider.transform.Find("Background") as RectTransform;
                if (bg != null) { bg.anchorMin = new Vector2(0f, 0.5f); bg.anchorMax = new Vector2(1f, 0.5f); bg.sizeDelta = new Vector2(0f, track); }
                var fillArea = slider.transform.Find("Fill Area") as RectTransform;
                if (fillArea != null) {
                    // The fill runs from the start of the track to the centre of the knob (the knob moves inside an
                    // area inset by half its size): area inset knob/4 and 3 knob/4, fill wider by knob/2.
                    fillArea.anchorMin = new Vector2(0f, 0.5f);
                    fillArea.anchorMax = new Vector2(1f, 0.5f);
                    fillArea.pivot = new Vector2(0.5f, 0.5f);
                    fillArea.offsetMin = new Vector2(knob * 0.25f, -track * 0.5f);
                    fillArea.offsetMax = new Vector2(-knob * 0.75f, track * 0.5f);
                    var fill = fillArea.Find("Fill") as RectTransform;
                    if (fill != null) fill.sizeDelta = new Vector2(knob * 0.5f, 0f);
                }
                var handleArea = slider.transform.Find("Handle Slide Area") as RectTransform;
                if (handleArea != null) {
                    handleArea.anchorMin = new Vector2(0f, 0f);
                    handleArea.anchorMax = new Vector2(1f, 1f);
                    handleArea.offsetMin = new Vector2(knob * 0.5f, 0f);
                    handleArea.offsetMax = new Vector2(-knob * 0.5f, 0f);
                }
                var frt = (RectTransform)field.transform;
                frt.anchorMin = frt.anchorMax = new Vector2(1f, 0.5f);
                frt.pivot = new Vector2(1f, 0.5f);
                frt.sizeDelta = new Vector2(fieldW, fieldH);
                frt.anchoredPosition = Vector2.zero;
                field.pointSize = p.fontSize;
                foreach (var t in field.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                    UIStyle.Type(t, p.style, p.fontSize, t == field.placeholder ? UIStyle.TextSecondary : UIStyle.TextPrimary);
                    t.alignment = TextAlignmentOptions.Center;
                }
            }

            public override void Sync(bool force) {
                base.Sync(force);
                if (!root.gameObject.activeSelf) return;
                if (interacting || field.isFocused) return;
                SyncRange();
                float v = SafeGet(opt.get, slider.value);
                if (force || !Mathf.Approximately(v, slider.value)) slider.SetValueWithoutNotify(v);
                if (force || !Mathf.Approximately(v, lastShown)) {
                    field.SetTextWithoutNotify(v.ToString(opt.format, CultureInfo.InvariantCulture));
                    lastShown = v;
                }
            }

            public float Min { get { return opt.getMin != null ? SafeGet(opt.getMin, opt.min) : opt.min; } }
            public float Max { get { return opt.getMax != null ? SafeGet(opt.getMax, opt.max) : opt.max; } }

            void SyncRange() {
                float lo = Min, hi = Max;
                if (hi < lo) return;
                if (!Mathf.Approximately(slider.minValue, lo) || !Mathf.Approximately(slider.maxValue, hi)) {
                    // Changing the range can clamp the value; keep the bound control unchanged (no notify).
                    float keep = slider.value;
                    var listener = slider.onValueChanged;
                    slider.onValueChanged = new Slider.SliderEvent();
                    slider.minValue = lo;
                    slider.maxValue = hi;
                    slider.SetValueWithoutNotify(Mathf.Clamp(keep, lo, hi));
                    slider.onValueChanged = listener;
                }
            }
        }

        Row CreateSlider(SliderOption d, RectTransform parent) {
            var row = new SliderRow { descriptor = d, opt = d };
            row.root = UIFactory.CreateRect("Slider " + d.label, parent);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d);
            row.control = UIFactory.CreateRect("Control", row.root);

            var res = new DefaultControls.Resources { standard = style.pillSprite, background = style.pillSprite, knob = style.knobSprite };
            var sgo = DefaultControls.CreateSlider(res);
            sgo.transform.SetParent(row.control, false);
            sgo.layer = row.root.gameObject.layer;
            foreach (var t in sgo.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = sgo.layer;
            row.slider = sgo.GetComponent<Slider>();
            // The track is thin: a clear image over the whole slider rect is the hit area (full row height).
            UIFactory.AddImage((RectTransform)sgo.transform, UIStyle.Clear).raycastTarget = true;
            row.slider.minValue = d.min;
            row.slider.maxValue = d.max;
            row.slider.wholeNumbers = d.wholeNumbers;
            var bgImg = sgo.transform.Find("Background").GetComponent<Image>();
            bgImg.color = UIStyle.HoverFill;
            bgImg.type = Image.Type.Sliced;
            var fillImg = sgo.transform.Find("Fill Area/Fill").GetComponent<Image>();
            fillImg.color = UIStyle.Accent;
            fillImg.type = Image.Type.Sliced;
            var handleImg = row.slider.handleRect.GetComponent<Image>();
            handleImg.color = UIStyle.TextPrimary;
            handleImg.type = Image.Type.Simple;
            handleImg.preserveAspect = true;
            var colours = ColorBlock.defaultColorBlock;
            colours.normalColor = Color.white;
            colours.highlightedColor = new Color(0.72f, 0.95f, 0.92f, 1f);
            colours.pressedColor = UIStyle.Accent;
            colours.selectedColor = Color.white;
            colours.disabledColor = new Color(1f, 1f, 1f, 0.45f);
            colours.fadeDuration = 0.08f;
            row.slider.colors = colours;
            sgo.AddComponent<FocusRing>();
            row.slider.onValueChanged.AddListener(v => {
                SafeCall(() => d.set?.Invoke(v));
                row.field.SetTextWithoutNotify(v.ToString(d.format, CultureInfo.InvariantCulture));
            });
            var relay = sgo.AddComponent<PointerRelay>();
            relay.down = () => row.interacting = true;
            relay.up = () => { row.interacting = false; SafeCall(d.commit); };

            row.field = CreateField(row.control, d, row);
            return row;
        }

        TMP_InputField CreateField(RectTransform parent, SliderOption d, SliderRow row) {
            var res = new TMP_DefaultControls.Resources { inputField = style.uiSprite, standard = style.uiSprite, background = style.uiSprite };
            var go = TMP_DefaultControls.CreateInputField(res);
            go.name = "Value";
            go.transform.SetParent(parent, false);
            go.layer = parent.gameObject.layer;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = go.layer;
            var field = go.GetComponent<TMP_InputField>();
            Field((RectTransform)go.transform, style);
            field.colors = FieldColours();
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.alignment = TextAlignmentOptions.Center;
                t.color = t == field.placeholder ? UIStyle.TextSecondary : UIStyle.TextPrimary;
            }
            field.customCaretColor = true;
            field.caretColor = UIStyle.TextPrimary;
            field.selectionColor = new Color(UIStyle.Accent.r, UIStyle.Accent.g, UIStyle.Accent.b, 0.35f);
            go.AddComponent<FocusRing>();
            field.contentType = d.wholeNumbers ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.DecimalNumber;
            field.onEndEdit.AddListener(text => {
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) {
                    v = Mathf.Clamp(v, row.Min, row.Max);
                    if (d.wholeNumbers) v = Mathf.Round(v);
                    SafeCall(() => d.set?.Invoke(v));
                    SafeCall(d.commit);
                }
                nextSync = 0f;
            });
            return field;
        }

        // ---- toggle ----
        class ToggleRow : Row {
            public ToggleOption opt;
            public Toggle toggle;
            public RectTransform control, box;

            public override void ApplyMetrics(OptionsPanel p) {
                LayoutLabelAndControl(this, control, p, 0.78f);
                float s = p.Pt(22f);
                box.anchorMin = box.anchorMax = new Vector2(1f, 0.5f);
                box.pivot = new Vector2(1f, 0.5f);
                box.sizeDelta = new Vector2(s, s);
                box.anchoredPosition = new Vector2(-p.Pt(4f), 0f);
            }

            public override void Sync(bool force) {
                base.Sync(force);
                if (!root.gameObject.activeSelf) return;
                bool enabled = SafeGet(opt.interactable, true);
                if (toggle.interactable != enabled) toggle.interactable = enabled;
                bool v = SafeGet(opt.get, toggle.isOn);
                if (force || v != toggle.isOn) toggle.SetIsOnWithoutNotify(v);
                label.color = enabled ? UIStyle.TextPrimary : UIStyle.TextDisabled;
            }
        }

        Row CreateToggle(ToggleOption d, RectTransform parent) {
            var row = new ToggleRow { descriptor = d, opt = d };
            row.root = UIFactory.CreateRect("Toggle " + d.label, parent);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            // The whole row is the hit area, so the touch target is the full row height. Its fill shows on hover.
            var hit = UIFactory.AddImage(row.root, UIStyle.HoverFill, style.uiSprite);
            hit.raycastTarget = true;
            row.label = NewLabel(row.root, d);
            row.control = UIFactory.CreateRect("Control", row.root);
            row.toggle = row.root.gameObject.AddComponent<Toggle>();
            var c = ColorBlock.defaultColorBlock;
            c.normalColor = new Color(1f, 1f, 1f, 0f);
            c.highlightedColor = new Color(1f, 1f, 1f, 0.6f);
            c.pressedColor = Color.white;
            c.selectedColor = new Color(1f, 1f, 1f, 0f);
            c.disabledColor = new Color(1f, 1f, 1f, 0f);
            c.fadeDuration = 0.08f;
            row.toggle.colors = c;
            row.toggle.targetGraphic = hit;
            row.box = UIFactory.CreateRect("Box", row.control);
            var boxImg = UIFactory.AddImage(row.box, UIStyle.Raised, style.uiSprite, false);
            var edge = UIFactory.CreateRect("Edge", row.box);
            UIFactory.Stretch(edge);
            var edgeImg = UIFactory.AddImage(edge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusSmall, 1.5f), false);
            var check = UIFactory.CreateRect("Checkmark", row.box);
            UIFactory.Stretch(check);
            var fillImg = UIFactory.AddImage(check, UIStyle.AccentStrong, style.uiSprite, false);
            var mark = UIFactory.CreateRect("Check", check);
            UIFactory.Stretch(mark, 2f, 2f, 2f, 2f);
            var markImg = UIFactory.AddImage(mark, UIStyle.TextPrimary, style.checkmarkSprite, false);
            markImg.preserveAspect = true;
            var skin = row.root.gameObject.AddComponent<CheckboxSkin>();
            skin.Bind(row.toggle, boxImg, edgeImg, fillImg, markImg);
            row.root.gameObject.AddComponent<FocusRing>();
            row.toggle.onValueChanged.AddListener(v => {
                if (!SafeGet(d.interactable, true)) {
                    // Disabled at the source: keep the shown value of the source.
                    row.toggle.SetIsOnWithoutNotify(SafeGet(d.get, !v));
                    return;
                }
                SafeCall(() => d.set?.Invoke(v));
            });
            return row;
        }

        // ---- dropdown ----
        class DropdownRow : Row {
            public DropdownOption opt;
            public TMP_Dropdown dropdown;
            public RectTransform control;
            string optionsKey = "";

            public override void ApplyMetrics(OptionsPanel p) {
                LayoutLabelAndControl(this, control, p, LabelColumn);
                float h = p.ControlHeight();
                var drt = (RectTransform)dropdown.transform;
                drt.anchorMin = new Vector2(0f, 0.5f);
                drt.anchorMax = new Vector2(1f, 0.5f);
                drt.pivot = new Vector2(0.5f, 0.5f);
                drt.sizeDelta = new Vector2(0f, h);
                drt.anchoredPosition = Vector2.zero;
                UIStyle.Type(dropdown.captionText, p.style, p.fontSize, UIStyle.TextPrimary);
                dropdown.captionText.textWrappingMode = TextWrappingModes.NoWrap;
                dropdown.captionText.overflowMode = TextOverflowModes.Ellipsis;
                if (dropdown.itemText != null) UIStyle.Type(dropdown.itemText, p.style, p.fontSize, UIStyle.TextPrimary);
                float itemH = Mathf.Max(h, p.rowHeight * 0.8f);
                var item = dropdown.template.Find("Viewport/Content/Item") as RectTransform;
                if (item != null) item.sizeDelta = new Vector2(item.sizeDelta.x, itemH);
                var content = dropdown.template.Find("Viewport/Content") as RectTransform;
                if (content != null) content.sizeDelta = new Vector2(content.sizeDelta.x, itemH + p.Pt(8f));
                int n = Mathf.Clamp(dropdown.options.Count, 1, 7);
                dropdown.template.sizeDelta = new Vector2(dropdown.template.sizeDelta.x, n * itemH + p.Pt(8f));
                var check = dropdown.template.Find("Viewport/Content/Item/Item Checkmark") as RectTransform;
                float a = p.Pt(16f);
                if (check != null) {
                    check.anchorMin = check.anchorMax = new Vector2(0f, 0.5f);
                    check.pivot = new Vector2(0f, 0.5f);
                    check.sizeDelta = new Vector2(a, a);
                    check.anchoredPosition = new Vector2(p.Pt(10f), 0f);
                }
                var itemLabel = dropdown.template.Find("Viewport/Content/Item/Item Label") as RectTransform;
                if (itemLabel != null) {
                    itemLabel.offsetMin = new Vector2(a + p.Pt(18f), itemLabel.offsetMin.y);
                    itemLabel.offsetMax = new Vector2(-p.Pt(10f), itemLabel.offsetMax.y);
                }
                var arrow = dropdown.transform.Find("Arrow") as RectTransform;
                if (arrow != null) {
                    arrow.anchorMin = arrow.anchorMax = new Vector2(1f, 0.5f);
                    arrow.pivot = new Vector2(1f, 0.5f);
                    arrow.sizeDelta = new Vector2(a, a);
                    arrow.anchoredPosition = new Vector2(-p.Pt(10f), 0f);
                }
                var cap = dropdown.captionText.rectTransform;
                cap.offsetMin = new Vector2(p.Pt(10f), cap.offsetMin.y);
                cap.offsetMax = new Vector2(-(a + p.Pt(16f)), cap.offsetMax.y);
                var bar = dropdown.template.Find("Scrollbar") as RectTransform;
                if (bar != null) bar.sizeDelta = new Vector2(p.Pt(4f), bar.sizeDelta.y);
            }

            public override void Sync(bool force) {
                base.Sync(force);
                if (!root.gameObject.activeSelf) return;
                var list = SafeGet(opt.options, null);
                if (list != null) {
                    string key = string.Join("\u0001", list);
                    if (force || key != optionsKey) {
                        optionsKey = key;
                        dropdown.ClearOptions();
                        dropdown.AddOptions(new List<string>(list));
                    }
                }
                if (dropdown.IsExpanded) return;
                int v = SafeGet(opt.get, dropdown.value);
                if (force || v != dropdown.value) {
                    dropdown.SetValueWithoutNotify(v);
                    dropdown.RefreshShownValue();
                }
            }
        }

        Row CreateDropdown(DropdownOption d, RectTransform parent) {
            var row = new DropdownRow { descriptor = d, opt = d };
            row.root = UIFactory.CreateRect("Dropdown " + d.label, parent);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d);
            row.control = UIFactory.CreateRect("Control", row.root);
            var res = new TMP_DefaultControls.Resources {
                standard = style.uiSprite, background = style.uiSprite, inputField = style.uiSprite,
                knob = style.knobSprite, checkmark = style.checkmarkSprite, dropdown = style.dropdownArrow, mask = style.uiSprite
            };
            var go = TMP_DefaultControls.CreateDropdown(res);
            go.transform.SetParent(row.control, false);
            go.layer = row.root.gameObject.layer;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = go.layer;
            row.dropdown = go.GetComponent<TMP_Dropdown>();
            SkinDropdown(row.dropdown, style);
            row.dropdown.onValueChanged.AddListener(i => SafeCall(() => d.set?.Invoke(i)));
            return row;
        }

        // Token colours for a TMP dropdown built by TMP_DefaultControls (field, list, items, scrollbar).
        public static void SkinDropdown(TMP_Dropdown dropdown, UIStyle style) {
            Field((RectTransform)dropdown.transform, style);
            dropdown.colors = FieldColours();
            if (dropdown.GetComponent<FocusRing>() == null) dropdown.gameObject.AddComponent<FocusRing>();
            foreach (var t in dropdown.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.color = UIStyle.TextPrimary;
            }
            var arrow = dropdown.transform.Find("Arrow");
            if (arrow != null) {
                var img = arrow.GetComponent<Image>();
                img.sprite = style.dropdownArrow;
                img.color = UIStyle.TextSecondary;
                img.preserveAspect = true;
            }
            var template = dropdown.template;
            if (template == null) return;
            var tImg = template.GetComponent<Image>();
            if (tImg != null) {
                tImg.sprite = style.cardSprite;
                tImg.type = Image.Type.Sliced;
                tImg.color = UIStyle.Raised;
            }
            if (template.Find("Edge") == null) {
                var edge = UIFactory.CreateRect("Edge", template);
                UIFactory.Stretch(edge);
                UIFactory.AddImage(edge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusMedium, 1f), false);
                edge.SetAsLastSibling();
            }
            var item = template.Find("Viewport/Content/Item");
            if (item != null) {
                var toggle = item.GetComponent<Toggle>();
                var itemBg = item.Find("Item Background");
                if (itemBg != null) {
                    var bg = itemBg.GetComponent<Image>();
                    bg.color = Color.white;
                    bg.sprite = style.uiSprite;
                    bg.type = Image.Type.Sliced;
                }
                if (toggle != null) {
                    var c = ColorBlock.defaultColorBlock;
                    c.normalColor = UIStyle.Raised;
                    c.highlightedColor = UIStyle.HoverFill;
                    c.pressedColor = UIStyle.PressFill;
                    c.selectedColor = UIStyle.HoverFill;
                    c.disabledColor = UIStyle.Raised;
                    c.fadeDuration = 0.05f;
                    toggle.colors = c;
                }
                var check = item.Find("Item Checkmark");
                if (check != null) {
                    var img = check.GetComponent<Image>();
                    img.sprite = style.checkmarkSprite;
                    img.color = UIStyle.Accent;
                    img.preserveAspect = true;
                }
            }
            var bar = template.Find("Scrollbar");
            if (bar != null) {
                var barImg = bar.GetComponent<Image>();
                if (barImg != null) barImg.color = UIStyle.Clear;
                var sb = bar.GetComponent<Scrollbar>();
                if (sb != null && sb.handleRect != null) {
                    var h = sb.handleRect.GetComponent<Image>();
                    if (h != null) { h.color = UIStyle.Border; h.sprite = style.pillSprite; h.type = Image.Type.Sliced; }
                    sb.transition = Selectable.Transition.None;
                }
            }
        }

        // ---- button ----
        class ButtonRow : Row {
            public YafeButton button;
            public Image icon;
            public override void ApplyMetrics(OptionsPanel p) {
                layout.preferredHeight = p.rowHeight;
                layout.minHeight = p.rowHeight;
                var brt = (RectTransform)button.transform;
                float h = p.ControlHeight();
                brt.anchorMin = new Vector2(0f, 0.5f);
                brt.anchorMax = new Vector2(1f, 0.5f);
                brt.pivot = new Vector2(0.5f, 0.5f);
                brt.sizeDelta = new Vector2(0f, h);
                brt.anchoredPosition = Vector2.zero;
                float inset = p.Pt(UIStyle.Space3);
                float iconSize = p.Pt(18f);
                if (icon != null) {
                    var irt = (RectTransform)icon.transform;
                    irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f);
                    irt.pivot = new Vector2(0f, 0.5f);
                    irt.sizeDelta = new Vector2(iconSize, iconSize);
                    irt.anchoredPosition = new Vector2(inset, 0f);
                }
                UIFactory.Stretch(label.rectTransform, icon != null ? inset + iconSize + p.Pt(UIStyle.Space2) : inset, 0f, inset, 0f);
                UIStyle.Type(label, p.style, p.fontSize, label.color, true);
                label.alignment = icon != null ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center;
            }
        }

        // Line icon of a row button, by its id.
        static string IconFor(string id) {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith("button:Save", StringComparison.Ordinal) || id.StartsWith("export:", StringComparison.Ordinal)) return "export";
            if (id.StartsWith("share:", StringComparison.Ordinal)) return "link";
            if (id.StartsWith("palettes:", StringComparison.Ordinal)) return "palette";
            if (id.Contains("gallery")) return "picture";
            if (id.StartsWith("bookmarks:", StringComparison.Ordinal)) return "bookmark";
            if (id.StartsWith("buddhabrot:stop", StringComparison.Ordinal)) return "close";
            return null;
        }

        Row CreateButton(ButtonOption d, RectTransform parent) {
            var row = new ButtonRow { descriptor = d };
            row.root = UIFactory.CreateRect("Button " + d.label, parent);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            var brt = UIFactory.CreateRect("Button", row.root);
            var img = UIFactory.AddImage(brt, Color.white, style.uiSprite);
            row.button = brt.gameObject.AddComponent<YafeButton>();
            row.label = UIFactory.CreateText("Label", brt, OptionSections.DisplayLabel(d.id, d.label), style, fontSize, UIStyle.TextPrimary, TextAlignmentOptions.Center);
            row.label.textWrappingMode = TextWrappingModes.NoWrap;
            string icon = IconFor(d.id);
            if (icon != null) row.icon = UIFactory.AddIcon(brt, icon, UIStyle.TextPrimary, 18f);
            row.button.secondForeground = row.icon;
            row.button.Setup(img, row.label, YafeButton.Kind.Secondary, style);
            row.button.onClick.AddListener(() => SafeCall(d.click));
            if (d.pointerDown != null) {
                var relay = brt.gameObject.AddComponent<PointerRelay>();
                relay.down = () => SafeCall(d.pointerDown);
            }
            return row;
        }
    }

    // Forwards pointer down/up events to delegates.
    public class PointerRelay : MonoBehaviour, IPointerDownHandler, IPointerUpHandler {
        public Action down, up;
        public void OnPointerDown(PointerEventData eventData) { down?.Invoke(); }
        public void OnPointerUp(PointerEventData eventData) { up?.Invoke(); }
    }

    // Draws a checkbox from the toggle value: an outlined empty box, or an AccentStrong box with a check.
    public class CheckboxSkin : MonoBehaviour {
        Toggle toggle;
        Image box, edge, fill, mark;
        bool shown, interactable = true, first = true;

        public void Bind(Toggle t, Image box, Image edge, Image fill, Image mark) {
            toggle = t;
            this.box = box;
            this.edge = edge;
            this.fill = fill;
            this.mark = mark;
            Paint();
        }

        void LateUpdate() {
            if (toggle == null) return;
            bool on = toggle.isOn, can = toggle.IsInteractable();
            if (first || on != shown || can != interactable) Paint();
        }

        void Paint() {
            if (toggle == null) return;
            first = false;
            shown = toggle.isOn;
            interactable = toggle.IsInteractable();
            fill.enabled = shown;
            mark.enabled = shown;
            edge.enabled = !shown;
            fill.color = interactable ? UIStyle.AccentStrong : UIStyle.Control;
            mark.color = interactable ? UIStyle.TextPrimary : UIStyle.TextDisabled;
            edge.color = interactable ? UIStyle.Border : UIStyle.TextDisabled;
            box.color = UIStyle.Raised;
        }
    }
}
