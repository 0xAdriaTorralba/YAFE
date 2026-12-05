using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    public enum YafePage { Welcome = 0, Cpu2D = 1, Gpu2D = 2, Gpu3D = 3 }

    // Parameter panel with a toolbar. Side panel in landscape, bottom sheet in portrait.
    // Collapsed, only the toolbar stays visible, so the fractal views get the space.
    public class ControlDock : MonoBehaviour {

        public event Action PanelToggled, FocusToggled, ResetRequested, HelpRequested, FullscreenRequested;

        public RectTransform Root { get; private set; }
        public Button PanelButton { get; private set; }
        public Button FocusButton { get; private set; }
        public Button ResetButton { get; private set; }
        public Button HelpButton { get; private set; }
        public Button FullscreenButton { get; private set; }

        private UIStyle style;
        private RectTransform toolbar, body;
        private TextMeshProUGUI title;
        private Button titleButton;
        private readonly Dictionary<YafePage, OptionsPanel> panels = new Dictionary<YafePage, OptionsPanel>();

        public static ControlDock Create(Transform parent, UIStyle style) {
            var rt = UIFactory.CreateRect("YAFE Dock", parent);
            var dock = rt.gameObject.AddComponent<ControlDock>();
            dock.style = style;
            dock.Root = rt;
            dock.Build();
            return dock;
        }

        void Build() {
            UIFactory.AddImage(Root, UIStyle.StripBlue);
            toolbar = UIFactory.CreateRect("Toolbar", Root);
            var titleRt = UIFactory.CreateRect("Title", toolbar);
            var titleBg = UIFactory.AddImage(titleRt, new Color(1f, 1f, 1f, 0f));
            titleButton = titleRt.gameObject.AddComponent<Button>();
            titleButton.targetGraphic = titleBg;
            titleButton.onClick.AddListener(() => PanelToggled?.Invoke());
            title = UIFactory.CreateText("Text", titleRt, "Options", style, 28f, Color.white);
            UIFactory.Stretch(title.rectTransform, 16f, 0f, 8f, 0f);
            title.enableAutoSizing = true;
            title.fontStyle = FontStyles.Bold;

            PanelButton = UIFactory.CreateIconButton("Panel Button", toolbar, style.panelIcon, style.panelIcon == null ? "O" : null, style, () => PanelToggled?.Invoke());
            FocusButton = UIFactory.CreateIconButton("Focus Button", toolbar, ProceduralIcons.Eye(), null, style, () => FocusToggled?.Invoke());
            ResetButton = UIFactory.CreateIconButton("Reset View Button", toolbar, ProceduralIcons.Reset(), null, style, () => ResetRequested?.Invoke());
            HelpButton = UIFactory.CreateIconButton("Help Button", toolbar, null, "?", style, () => HelpRequested?.Invoke());
            // Fullscreen toggles on pointer down: the WebGL player applies the request in the next input event
            // handler (the pointer up of the same press), which the browser accepts as a user gesture.
            FullscreenButton = UIFactory.CreateIconButton("Fullscreen Button", toolbar, ProceduralIcons.Fullscreen(), null, style, null);
            FullscreenButton.gameObject.AddComponent<PressTrigger>().pressed = () => FullscreenRequested?.Invoke();

            body = UIFactory.CreateRect("Body", Root);
        }

        public OptionsPanel PanelFor(YafePage page) {
            if (!panels.TryGetValue(page, out var p) || p == null) {
                p = OptionsPanel.Create("Options " + page, body, style);
                panels[page] = p;
            }
            return p;
        }

        public void Show(YafePage page) {
            foreach (var kv in panels) {
                if (kv.Value != null) kv.Value.gameObject.SetActive(kv.Key == page);
            }
        }

        // rect: dock area in the parent's space (origin bottom-left). size: toolbar button size.
        public void Layout(Rect rect, LayoutMode mode, bool open, bool focus, float size, float fontSize,
                           float rowHeight, float padding, bool showReset, bool showFullscreen) {
            UIFactory.Place(Root, rect);
            var buttons = new List<Button> { PanelButton, FocusButton };
            if (showReset) buttons.Add(ResetButton);
            buttons.Add(HelpButton);
            if (showFullscreen) buttons.Add(FullscreenButton);
            ResetButton.gameObject.SetActive(showReset);
            FullscreenButton.gameObject.SetActive(showFullscreen);

            bool horizontal = open || mode == LayoutMode.Portrait;
            if (horizontal) {
                toolbar.anchorMin = new Vector2(0f, 1f);
                toolbar.anchorMax = new Vector2(1f, 1f);
                toolbar.pivot = new Vector2(0.5f, 1f);
                toolbar.sizeDelta = new Vector2(0f, size);
                toolbar.anchoredPosition = Vector2.zero;
                float x = rect.width;
                // Panel toggle on the far right, then the others towards the left.
                for (int i = 0; i < buttons.Count; i++) {
                    var b = (RectTransform)buttons[i].transform;
                    b.anchorMin = b.anchorMax = new Vector2(0f, 0.5f);
                    b.pivot = new Vector2(0.5f, 0.5f);
                    b.sizeDelta = new Vector2(size, size);
                    b.localScale = Vector3.one;
                    x -= size;
                    b.anchoredPosition = new Vector2(x + size * 0.5f, 0f);
                }
                var trt = (RectTransform)titleButton.transform;
                trt.anchorMin = new Vector2(0f, 0f);
                trt.anchorMax = new Vector2(0f, 1f);
                trt.pivot = new Vector2(0f, 0.5f);
                trt.anchoredPosition = Vector2.zero;
                trt.sizeDelta = new Vector2(Mathf.Max(0f, x), 0f);
                titleButton.gameObject.SetActive(x > size * 1.5f);
                title.text = "Options";
                title.fontSizeMax = fontSize * 1.1f;
                title.fontSizeMin = Mathf.Max(10f, fontSize * 0.6f);
            } else {
                // Collapsed side panel: vertical strip of buttons.
                toolbar.anchorMin = new Vector2(0f, 0f);
                toolbar.anchorMax = new Vector2(1f, 1f);
                toolbar.pivot = new Vector2(0.5f, 0.5f);
                toolbar.offsetMin = Vector2.zero;
                toolbar.offsetMax = Vector2.zero;
                float y = 0f;
                foreach (var button in buttons) {
                    var b = (RectTransform)button.transform;
                    b.anchorMin = b.anchorMax = new Vector2(0.5f, 1f);
                    b.pivot = new Vector2(0.5f, 0.5f);
                    b.sizeDelta = new Vector2(size, size);
                    b.localScale = Vector3.one;
                    b.anchoredPosition = new Vector2(0f, -y - size * 0.5f);
                    y += size;
                }
                titleButton.gameObject.SetActive(false);
            }

            SetActiveColour(PanelButton, open);
            SetActiveColour(FocusButton, focus);

            body.gameObject.SetActive(open);
            body.anchorMin = Vector2.zero;
            body.anchorMax = Vector2.one;
            body.offsetMin = Vector2.zero;
            body.offsetMax = new Vector2(0f, -size);
            foreach (var p in panels.Values) {
                if (p != null) p.SetMetrics(rowHeight, fontSize, padding);
            }
        }

        static void SetActiveColour(Button b, bool on) {
            var c = b.colors;
            c.normalColor = on ? UIStyle.Teal : new Color(1f, 1f, 1f, 0f);
            c.selectedColor = c.normalColor;
            c.highlightedColor = on ? UIStyle.Teal : new Color(1f, 1f, 1f, 0.18f);
            b.colors = c;
        }
    }

    // Runs an action on pointer down (primary button) or on keyboard / gamepad Submit.
    public class PressTrigger : MonoBehaviour, IPointerDownHandler, ISubmitHandler {
        public Action pressed;
        public void OnPointerDown(PointerEventData eventData) {
            if (eventData.button == PointerEventData.InputButton.Left) pressed?.Invoke();
        }
        public void OnSubmit(BaseEventData eventData) { pressed?.Invoke(); }
    }
}
