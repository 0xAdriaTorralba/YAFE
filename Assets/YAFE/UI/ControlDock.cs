using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    public enum YafePage { Welcome = 0, Cpu2D = 1, Gpu2D = 2, Gpu3D = 3 }

    // The app controls next to the fractal: a rail of icon buttons (right edge in landscape, bottom bar in portrait)
    // and the options panel beside it (left of the rail, or a sheet above the bar). Closed, only the rail stays.
    // Rail order: frequent tasks first (options, colour, export, share, bookmarks), then view tools (reset, hide
    // controls, help, full screen). Colour and Export open the panel at their section. Each button has a tooltip
    // with its shortcut key.
    public class ControlDock : MonoBehaviour {

        public event Action PanelToggled, FocusToggled, ResetRequested, HelpRequested, FullscreenRequested;
        // Share: ShareArmed on pointer down (prepares the browser gesture), ShareRequested on click.
        public event Action ShareArmed, ShareRequested, ExportRequested, BookmarksRequested, ColourRequested;

        public RectTransform Root { get; private set; }
        public Button PanelButton { get; private set; }
        public Button FocusButton { get; private set; }
        public Button ResetButton { get; private set; }
        public Button HelpButton { get; private set; }
        public Button FullscreenButton { get; private set; }
        public Button ShareButton { get; private set; }
        public Button ExportButton { get; private set; }
        public Button BookmarksButton { get; private set; }
        public Button ColourButton { get; private set; }
        public RectTransform Rail { get { return toolbar; } }
        public RectTransform Body { get { return body; } }
        public bool Vertical { get; private set; } = true;   // a vertical rail (landscape) or a bottom bar (portrait)

        // Canvas units per point; the layout sets it before Layout.
        public float PointUnits { get; set; } = 1f;
        public float TouchUnits { get; set; } = 0f;
        public float SmallFont { get; set; } = 0f;

        private UIStyle style;
        private RectTransform toolbar, body, divider;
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
            body = UIFactory.CreateRect("Body", Root);
            UIFactory.AddImage(body, UIStyle.Surface);
            toolbar = UIFactory.CreateRect("Toolbar", Root);
            UIFactory.AddImage(toolbar, UIStyle.Surface);
            divider = UIFactory.CreateRect("Divider", Root);
            UIFactory.AddImage(divider, UIStyle.Line, null, false);

            PanelButton = RailButton("Panel Button", "options", "Options", UiAction.TogglePanel, () => PanelToggled?.Invoke());
            ColourButton = RailButton("Colour Button", "palette", "Colour options", UiAction.Colour, () => ColourRequested?.Invoke());
            ExportButton = RailButton("Export Button", "export", "Export an image", UiAction.Export, () => ExportRequested?.Invoke());
            ShareButton = RailButton("Share Button", "link", "Copy a link to this view", UiAction.CopyLink, () => ShareRequested?.Invoke());
            var relay = ShareButton.gameObject.AddComponent<PointerRelay>();
            relay.down = () => ShareArmed?.Invoke();
            // A long press would also release the armed share; the share button has no long-press tooltip.
            ShareButton.GetComponent<Tooltip>().longPressEnabled = false;
            BookmarksButton = RailButton("Bookmarks Button", "bookmark", "Bookmarks", UiAction.Bookmarks, () => BookmarksRequested?.Invoke());
            ResetButton = RailButton("Reset View Button", "reset", "Reset the view", UiAction.ResetView, () => ResetRequested?.Invoke());
            FocusButton = RailButton("Focus Button", "eye-off", "Hide the controls", UiAction.ToggleControls, () => FocusToggled?.Invoke());
            HelpButton = RailButton("Help Button", "help", "Help and shortcuts", UiAction.Help, () => HelpRequested?.Invoke());
            // Fullscreen toggles on pointer down: the WebGL player applies the request in the next input event
            // handler (the pointer up of the same press), which the browser accepts as a user gesture.
            FullscreenButton = RailButton("Fullscreen Button", "fullscreen", "Full screen", null, null);
            FullscreenButton.gameObject.AddComponent<PressTrigger>().pressed = () => FullscreenRequested?.Invoke();
        }

        Button RailButton(string name, string icon, string tip, UiAction? action, Action click) {
            var b = UIFactory.CreateIconButton(name, toolbar, ProceduralIcons.Get(icon), null, style, click);
            Tooltip.Attach(b.gameObject, tip, action.HasValue ? Shortcuts.LabelFor(action.Value) : null);
            return b;
        }

        public OptionsPanel PanelFor(YafePage page) {
            if (!panels.TryGetValue(page, out var p) || p == null) {
                p = OptionsPanel.Create("Options " + page, body, style);
                panels[page] = p;
            }
            return p;
        }

        public bool TryGetPanel(YafePage page, out OptionsPanel panel) {
            return panels.TryGetValue(page, out panel) && panel != null;
        }

        public void Show(YafePage page) {
            foreach (var kv in panels) {
                if (kv.Value != null) kv.Value.gameObject.SetActive(kv.Key == page);
            }
        }

        // Shows the full-screen state on the full-screen button (icon and tooltip).
        public void SetFullscreenShown(bool fullscreen) {
            var img = FullscreenButton.transform.Find("Icon");
            if (img != null) img.GetComponent<Image>().sprite = ProceduralIcons.Get(fullscreen ? "fullscreen-exit" : "fullscreen");
            var tip = FullscreenButton.GetComponent<Tooltip>();
            if (tip != null) tip.text = fullscreen ? "Leave full screen" : "Full screen";
        }

        // rect: dock area in the parent's space (origin bottom-left), the rail included. size: rail thickness.
        public void Layout(Rect rect, LayoutMode mode, bool open, bool focus, float size, float fontSize,
                           float rowHeight, float padding, bool showReset, bool showFullscreen) {
            UIFactory.Place(Root, rect);
            var primary = new List<Button> { PanelButton, ColourButton, ExportButton, ShareButton, BookmarksButton };
            var secondary = new List<Button>();
            if (showReset) secondary.Add(ResetButton);
            secondary.Add(FocusButton);
            secondary.Add(HelpButton);
            if (showFullscreen) secondary.Add(FullscreenButton);
            ResetButton.gameObject.SetActive(showReset);
            FullscreenButton.gameObject.SetActive(showFullscreen);
            HelpButton.gameObject.SetActive(true);

            float pt = Mathf.Max(0.01f, PointUnits);
            float inset = Mathf.Round(UIStyle.Space2 * pt);
            float button = Mathf.Max(TouchUnits, Mathf.Min(size - 2f * inset, Mathf.Round(40f * pt)));
            Vertical = mode != LayoutMode.Portrait;
            // Touch screens: every button keeps the touch size. When the bar is too short for all of them (a phone in
            // landscape, a narrow phone with full screen), the least needed ones leave it: Full screen, then Help,
            // then Reset. The options, colour, export, share, bookmarks and hide-controls buttons always stay.
            float length = Vertical ? rect.height - 2f * inset : rect.width;
            foreach (var spare in new[] { FullscreenButton, HelpButton, ResetButton }) {
                if (TouchUnits <= 0f || (primary.Count + secondary.Count) * TouchUnits <= length) break;
                if (secondary.Remove(spare)) spare.gameObject.SetActive(false);
            }

            if (Vertical) {
                // Rail on the right edge, full height; the panel to its left.
                toolbar.anchorMin = new Vector2(1f, 0f);
                toolbar.anchorMax = new Vector2(1f, 1f);
                toolbar.pivot = new Vector2(1f, 0.5f);
                toolbar.sizeDelta = new Vector2(size, 0f);
                toolbar.anchoredPosition = Vector2.zero;
                float h = rect.height;
                int n = primary.Count + secondary.Count;
                float gap = Mathf.Round(UIStyle.Space1 * pt);
                float need = n * button + (n - 2) * gap + 2f * inset;
                float b = button;
                if (need > h) {
                    // Short screens (a phone in landscape): no gaps, and the buttons share the height.
                    gap = 0f;
                    b = Mathf.Min(button, Mathf.Floor((h - 2f * inset) / n));
                }
                float y = inset;
                foreach (var btn in primary) { PlaceButton(btn, new Vector2(size * 0.5f, -(y + b * 0.5f)), b, true); y += b + gap; }
                float yb = inset;
                for (int i = secondary.Count - 1; i >= 0; i--) {
                    PlaceButton(secondary[i], new Vector2(size * 0.5f, yb + b * 0.5f), b, false);
                    yb += b + gap;
                }
                body.anchorMin = Vector2.zero;
                body.anchorMax = Vector2.one;
                body.offsetMin = Vector2.zero;
                body.offsetMax = new Vector2(-size, 0f);
                divider.anchorMin = new Vector2(1f, 0f);
                divider.anchorMax = new Vector2(1f, 1f);
                divider.pivot = new Vector2(1f, 0.5f);
                divider.sizeDelta = new Vector2(Mathf.Max(1f, pt), 0f);
                divider.anchoredPosition = new Vector2(-size, 0f);
            } else {
                // Bottom bar, full width; the panel as a sheet above it.
                toolbar.anchorMin = new Vector2(0f, 0f);
                toolbar.anchorMax = new Vector2(1f, 0f);
                toolbar.pivot = new Vector2(0.5f, 0f);
                toolbar.sizeDelta = new Vector2(0f, size);
                toolbar.anchoredPosition = Vector2.zero;
                var all = new List<Button>(primary);
                all.AddRange(secondary);
                // Narrow phones: no side inset, so each slot keeps the touch size where the width allows it.
                float side = (rect.width - 2f * inset) / all.Count >= button ? inset : 0f;
                float slot = (rect.width - 2f * side) / all.Count;
                float b = Mathf.Min(button, slot);
                for (int i = 0; i < all.Count; i++) {
                    var rt = (RectTransform)all[i].transform;
                    rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(b, b);
                    rt.localScale = Vector3.one;
                    rt.anchoredPosition = new Vector2(side + slot * (i + 0.5f), 0f);
                }
                body.anchorMin = Vector2.zero;
                body.anchorMax = Vector2.one;
                body.offsetMin = new Vector2(0f, size);
                body.offsetMax = Vector2.zero;
                divider.anchorMin = new Vector2(0f, 0f);
                divider.anchorMax = new Vector2(1f, 0f);
                divider.pivot = new Vector2(0.5f, 0f);
                divider.sizeDelta = new Vector2(0f, Mathf.Max(1f, pt));
                divider.anchoredPosition = new Vector2(0f, size);
            }

            SetOn(PanelButton, open);
            SetOn(FocusButton, focus);
            body.gameObject.SetActive(open);
            divider.gameObject.SetActive(open);
            float small = SmallFont > 0f ? SmallFont : fontSize * UIStyle.TypeSmall;
            foreach (var p in panels.Values) {
                if (p != null) p.SetMetrics(rowHeight, fontSize, padding, small, pt, TouchUnits);
            }
        }

        static void PlaceButton(Button b, Vector2 pos, float size, bool fromTop) {
            var rt = (RectTransform)b.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, fromTop ? 1f : 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            rt.localScale = Vector3.one;
            rt.anchoredPosition = pos;
        }

        static void SetOn(Button b, bool on) {
            var y = b as YafeButton;
            if (y != null) y.On = on;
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
