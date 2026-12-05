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

    // Short factory methods for descriptor lists.
    public static class Options {
        public static HeaderOption Header(string text) {
            return new HeaderOption { id = "header:" + text, label = text };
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
    public class OptionsPanel : MonoBehaviour {

        public UIStyle style;
        public float rowHeight = 56f;
        public float fontSize = 24f;
        public float padding = 16f;

        public RectTransform Content { get; private set; }
        public ScrollRect Scroll { get; private set; }
        public int RowCount { get { return rows.Count; } }

        private readonly List<Row> rows = new List<Row>();
        private float nextSync;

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

            Scroll.viewport = viewport;
            Scroll.content = Content;
        }

        public void Build(IEnumerable<OptionDescriptor> descriptors) {
            foreach (var r in rows) {
                if (r.root != null) Destroy(r.root.gameObject);
            }
            rows.Clear();
            foreach (var d in descriptors) {
                if (d == null) continue;
                var row = CreateRow(d);
                if (row != null) rows.Add(row);
            }
            ApplyMetrics();
            Sync(true);
        }

        public void SetMetrics(float rowHeight, float fontSize, float padding) {
            if (Mathf.Approximately(rowHeight, this.rowHeight) && Mathf.Approximately(fontSize, this.fontSize)
                && Mathf.Approximately(padding, this.padding)) return;
            this.rowHeight = rowHeight;
            this.fontSize = fontSize;
            this.padding = padding;
            ApplyMetrics();
        }

        void Update() {
            if (Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 0.15f;
            Sync(false);
        }

        public void Sync(bool force) {
            foreach (var r in rows) r.Sync(force);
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

        Row CreateRow(OptionDescriptor d) {
            if (d is HeaderOption) return CreateHeader((HeaderOption)d);
            if (d is SliderOption) return CreateSlider((SliderOption)d);
            if (d is ToggleOption) return CreateToggle((ToggleOption)d);
            if (d is DropdownOption) return CreateDropdown((DropdownOption)d);
            if (d is ButtonOption) return CreateButton((ButtonOption)d);
            return null;
        }

        RectTransform NewRowRoot(string name) {
            var rt = UIFactory.CreateRect(name, Content);
            return rt;
        }

        TextMeshProUGUI NewLabel(RectTransform row, string text) {
            var t = UIFactory.CreateText("Label", row, text, style, fontSize, Color.white);
            t.enableWordWrapping = true;
            t.enableAutoSizing = true;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        void ApplyMetrics() {
            var vlg = Content != null ? Content.GetComponent<VerticalLayoutGroup>() : null;
            if (vlg != null) {
                int p = Mathf.RoundToInt(padding);
                vlg.padding = new RectOffset(p, p, p, p);
                vlg.spacing = Mathf.Round(padding * 0.5f);
            }
            foreach (var r in rows) r.ApplyMetrics(this);
        }

        // Splits a row: label on the left, control area on the right.
        static void LayoutLabelAndControl(Row row, RectTransform control, OptionsPanel p, float labelFraction = 0.42f) {
            row.layout.preferredHeight = p.rowHeight;
            row.layout.minHeight = p.rowHeight;
            row.label.rectTransform.anchorMin = new Vector2(0f, 0f);
            row.label.rectTransform.anchorMax = new Vector2(labelFraction, 1f);
            row.label.rectTransform.offsetMin = Vector2.zero;
            row.label.rectTransform.offsetMax = new Vector2(-p.padding * 0.5f, 0f);
            row.label.fontSizeMax = p.fontSize;
            row.label.fontSizeMin = Mathf.Max(10f, p.fontSize * 0.7f);
            control.anchorMin = new Vector2(labelFraction, 0f);
            control.anchorMax = new Vector2(1f, 1f);
            control.offsetMin = Vector2.zero;
            control.offsetMax = Vector2.zero;
            control.pivot = new Vector2(0.5f, 0.5f);
        }

        // ---- header ----
        class HeaderRow : Row {
            public override void ApplyMetrics(OptionsPanel p) {
                layout.preferredHeight = p.rowHeight * 0.8f;
                layout.minHeight = layout.preferredHeight;
                UIFactory.Stretch(label.rectTransform);
                label.fontSizeMax = p.fontSize * 1.1f;
                label.fontSizeMin = Mathf.Max(10f, p.fontSize * 0.7f);
            }
        }

        Row CreateHeader(HeaderOption d) {
            var row = new HeaderRow { descriptor = d };
            row.root = NewRowRoot("Header " + d.label);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d.label);
            row.label.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            row.label.alignment = TextAlignmentOptions.BottomLeft;
            row.label.color = new Color(1f, 1f, 1f, 0.85f);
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
                LayoutLabelAndControl(this, control, p, 0.40f);
                float fieldW = Mathf.Max(p.fontSize * 3.4f, p.rowHeight * 1.3f);
                var srt = (RectTransform)slider.transform;
                srt.anchorMin = new Vector2(0f, 0f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.offsetMin = new Vector2(0f, 0f);
                srt.offsetMax = new Vector2(-fieldW - p.padding * 0.5f, 0f);
                // the handle stays round and large enough to grab
                var handle = slider.handleRect;
                if (handle != null) handle.sizeDelta = new Vector2(Mathf.Max(20f, p.rowHeight * 0.55f), 0f);
                var bg = slider.transform.Find("Background") as RectTransform;
                if (bg != null) { bg.anchorMin = new Vector2(0f, 0.4f); bg.anchorMax = new Vector2(1f, 0.6f); }
                var fillArea = slider.transform.Find("Fill Area") as RectTransform;
                if (fillArea != null) { fillArea.anchorMin = new Vector2(0f, 0.4f); fillArea.anchorMax = new Vector2(1f, 0.6f); }
                var handleArea = slider.transform.Find("Handle Slide Area") as RectTransform;
                if (handleArea != null) { handleArea.anchorMin = new Vector2(0f, 0.15f); handleArea.anchorMax = new Vector2(1f, 0.85f); }
                var frt = (RectTransform)field.transform;
                frt.anchorMin = new Vector2(1f, 0.12f);
                frt.anchorMax = new Vector2(1f, 0.88f);
                frt.pivot = new Vector2(1f, 0.5f);
                frt.sizeDelta = new Vector2(fieldW, 0f);
                frt.anchoredPosition = Vector2.zero;
                field.pointSize = p.fontSize;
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

        Row CreateSlider(SliderOption d) {
            var row = new SliderRow { descriptor = d, opt = d };
            row.root = NewRowRoot("Slider " + d.label);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d.label);
            row.control = UIFactory.CreateRect("Control", row.root);

            var res = new DefaultControls.Resources { standard = style.uiSprite, background = style.uiSprite, knob = style.knobSprite };
            var sgo = DefaultControls.CreateSlider(res);
            sgo.transform.SetParent(row.control, false);
            sgo.layer = row.root.gameObject.layer;
            row.slider = sgo.GetComponent<Slider>();
            row.slider.minValue = d.min;
            row.slider.maxValue = d.max;
            row.slider.wholeNumbers = d.wholeNumbers;
            var bgImg = sgo.transform.Find("Background").GetComponent<Image>();
            bgImg.color = new Color(1f, 1f, 1f, 0.85f);
            var fillImg = sgo.transform.Find("Fill Area/Fill").GetComponent<Image>();
            fillImg.color = UIStyle.Teal;
            var handleImg = row.slider.handleRect.GetComponent<Image>();
            handleImg.color = Color.white;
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
            var field = go.GetComponent<TMP_InputField>();
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.alignment = TextAlignmentOptions.Center;
                t.color = UIStyle.Ink;
            }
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
                float s = Mathf.Max(28f, p.rowHeight * 0.6f);
                box.anchorMin = box.anchorMax = new Vector2(1f, 0.5f);
                box.pivot = new Vector2(1f, 0.5f);
                box.sizeDelta = new Vector2(s, s);
                box.anchoredPosition = Vector2.zero;
            }

            public override void Sync(bool force) {
                base.Sync(force);
                if (!root.gameObject.activeSelf) return;
                bool enabled = SafeGet(opt.interactable, true);
                if (toggle.interactable != enabled) toggle.interactable = enabled;
                bool v = SafeGet(opt.get, toggle.isOn);
                if (force || v != toggle.isOn) toggle.SetIsOnWithoutNotify(v);
            }
        }

        Row CreateToggle(ToggleOption d) {
            var row = new ToggleRow { descriptor = d, opt = d };
            row.root = NewRowRoot("Toggle " + d.label);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d.label);
            row.control = UIFactory.CreateRect("Control", row.root);
            // The whole row is the hit area, so the touch target is the full row height.
            var hit = UIFactory.AddImage(row.root, new Color(0f, 0f, 0f, 0f));
            hit.raycastTarget = true;
            row.toggle = row.root.gameObject.AddComponent<Toggle>();
            row.box = UIFactory.CreateRect("Box", row.control);
            var boxImg = UIFactory.AddImage(row.box, Color.white, style.uiSprite);
            var check = UIFactory.CreateRect("Checkmark", row.box);
            UIFactory.Stretch(check, 4f, 4f, 4f, 4f);
            var checkImg = UIFactory.AddImage(check, UIStyle.Teal, style.checkmarkSprite, false);
            row.toggle.targetGraphic = boxImg;
            row.toggle.graphic = checkImg;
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
                LayoutLabelAndControl(this, control, p, 0.40f);
                var drt = (RectTransform)dropdown.transform;
                drt.anchorMin = new Vector2(0f, 0.1f);
                drt.anchorMax = new Vector2(1f, 0.9f);
                drt.offsetMin = Vector2.zero;
                drt.offsetMax = Vector2.zero;
                dropdown.captionText.fontSize = p.fontSize * 0.85f;
                dropdown.captionText.enableAutoSizing = true;
                dropdown.captionText.fontSizeMax = p.fontSize * 0.85f;
                dropdown.captionText.fontSizeMin = Mathf.Max(10f, p.fontSize * 0.55f);
                if (dropdown.itemText != null) dropdown.itemText.fontSize = p.fontSize * 0.85f;
                float itemH = p.rowHeight * 0.9f;
                var item = dropdown.template.Find("Viewport/Content/Item") as RectTransform;
                if (item != null) item.sizeDelta = new Vector2(item.sizeDelta.x, itemH);
                var content = dropdown.template.Find("Viewport/Content") as RectTransform;
                if (content != null) content.sizeDelta = new Vector2(content.sizeDelta.x, itemH + 8f);
                int n = Mathf.Clamp(dropdown.options.Count, 1, 6);
                dropdown.template.sizeDelta = new Vector2(dropdown.template.sizeDelta.x, n * itemH + 10f);
                var arrow = dropdown.transform.Find("Arrow") as RectTransform;
                if (arrow != null) {
                    float a = Mathf.Max(16f, p.fontSize * 0.8f);
                    arrow.sizeDelta = new Vector2(a, a);
                    arrow.anchoredPosition = new Vector2(-a, 0f);
                }
                var cap = dropdown.captionText.rectTransform;
                cap.offsetMax = new Vector2(-Mathf.Max(16f, p.fontSize * 0.8f) * 1.8f, cap.offsetMax.y);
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

        Row CreateDropdown(DropdownOption d) {
            var row = new DropdownRow { descriptor = d, opt = d };
            row.root = NewRowRoot("Dropdown " + d.label);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            row.label = NewLabel(row.root, d.label);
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
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.color = UIStyle.Ink;
            }
            row.dropdown.onValueChanged.AddListener(i => SafeCall(() => d.set?.Invoke(i)));
            return row;
        }

        // ---- button ----
        class ButtonRow : Row {
            public Button button;
            public override void ApplyMetrics(OptionsPanel p) {
                layout.preferredHeight = p.rowHeight;
                layout.minHeight = p.rowHeight;
                var brt = (RectTransform)button.transform;
                UIFactory.Stretch(brt, 0f, p.rowHeight * 0.08f, 0f, p.rowHeight * 0.08f);
                UIFactory.Stretch(label.rectTransform, p.padding * 0.5f, 0f, p.padding * 0.5f, 0f);
                label.fontSizeMax = p.fontSize;
                label.fontSizeMin = Mathf.Max(10f, p.fontSize * 0.7f);
            }
        }

        Row CreateButton(ButtonOption d) {
            var row = new ButtonRow { descriptor = d };
            row.root = NewRowRoot("Button " + d.label);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            var brt = UIFactory.CreateRect("Button", row.root);
            var img = UIFactory.AddImage(brt, Color.white, style.uiSprite);
            row.button = brt.gameObject.AddComponent<Button>();
            row.button.targetGraphic = img;
            var colors = row.button.colors;
            colors.normalColor = UIStyle.Navy;
            colors.highlightedColor = UIStyle.NavyHover;
            colors.pressedColor = UIStyle.Teal;
            colors.selectedColor = UIStyle.Navy;
            row.button.colors = colors;
            row.label = UIFactory.CreateText("Label", brt, d.label, style, fontSize, Color.white, TextAlignmentOptions.Center);
            row.label.enableAutoSizing = true;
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
}
