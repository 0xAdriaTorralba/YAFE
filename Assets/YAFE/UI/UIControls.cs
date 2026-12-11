using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    public enum ButtonState { Rest, Hover, Pressed, Disabled }

    // A Button whose fill and foreground (icon or label) take the UIStyle colours of each state. There is no colour
    // tint: every state colour is a token, so its contrast is measured (UIStyle.ContrastPairs). 'On' marks a toggled
    // chrome button, for example the options button while the panel is open.
    public class YafeButton : Button {

        public enum Kind { Chrome, Primary, Secondary, Quiet, Danger }

        public Graphic background;
        public Graphic foreground;
        public Graphic secondForeground;   // a label next to an icon, painted like the icon
        public Kind kind = Kind.Secondary;
        [SerializeField] private bool on;
        private ButtonState shown = ButtonState.Rest;

        public bool On {
            get { return on; }
            set { if (on == value) return; on = value; Paint(); }
        }

        public ButtonState State { get { return shown; } }

        public void Setup(Graphic bg, Graphic fg, Kind k, UIStyle style) {
            background = bg;
            foreground = fg;
            kind = k;
            transition = Transition.None;
            targetGraphic = bg;
            if (GetComponent<FocusRing>() == null) gameObject.AddComponent<FocusRing>();
            Paint();
        }

        protected override void DoStateTransition(SelectionState state, bool instant) {
            base.DoStateTransition(state, instant);
            switch (state) {
                // After a tap the browser's mouse pointer rests on the tapped place: no hover from it, so no button
                // stays lit on a phone (as Tooltip).
                case SelectionState.Highlighted: shown = Tooltip.RecentTouch ? ButtonState.Rest : ButtonState.Hover; break;
                case SelectionState.Pressed: shown = ButtonState.Pressed; break;
                case SelectionState.Disabled: shown = ButtonState.Disabled; break;
                default: shown = ButtonState.Rest; break;   // Selected looks like Rest; FocusRing shows keyboard focus
            }
            Paint();
        }

        // Paints the colours again (after a change of kind).
        public void Repaint() { Paint(); }

        void Paint() {
            Colours(kind, shown, on, out Color bg, out Color fg);
            if (background != null) background.color = bg;
            if (foreground != null) foreground.color = fg;
            if (secondForeground != null) secondForeground.color = fg;
        }

        // Fill and foreground of a button kind in a state (DESIGN.md, "States").
        public static void Colours(Kind kind, ButtonState s, bool on, out Color bg, out Color fg) {
            switch (kind) {
                case Kind.Primary:
                    bg = s == ButtonState.Hover ? UIStyle.AccentStrongHover
                       : s == ButtonState.Pressed ? UIStyle.AccentStrongPress
                       : s == ButtonState.Disabled ? UIStyle.Raised : UIStyle.AccentStrong;
                    fg = s == ButtonState.Disabled ? UIStyle.TextDisabled : UIStyle.TextPrimary;
                    return;
                case Kind.Secondary:
                    bg = s == ButtonState.Hover ? UIStyle.HoverFill
                       : s == ButtonState.Pressed ? UIStyle.PressFill
                       : s == ButtonState.Disabled ? UIStyle.Raised : UIStyle.Control;
                    fg = s == ButtonState.Disabled ? UIStyle.TextDisabled : UIStyle.TextPrimary;
                    return;
                case Kind.Danger:
                    bg = s == ButtonState.Hover ? UIStyle.DangerHover
                       : s == ButtonState.Pressed ? UIStyle.DangerPress
                       : s == ButtonState.Disabled ? UIStyle.Raised : UIStyle.Danger;
                    fg = s == ButtonState.Disabled ? UIStyle.TextDisabled : UIStyle.TextPrimary;
                    return;
                case Kind.Quiet:
                    bg = s == ButtonState.Hover ? UIStyle.HoverFill : s == ButtonState.Pressed ? UIStyle.PressFill : UIStyle.Clear;
                    fg = s == ButtonState.Disabled ? UIStyle.TextDisabled : UIStyle.TextPrimary;
                    return;
                default:
                    bg = s == ButtonState.Hover ? UIStyle.HoverFill
                       : s == ButtonState.Pressed ? UIStyle.PressFill
                       : on && s != ButtonState.Disabled ? UIStyle.Raised : UIStyle.Clear;
                    fg = s == ButtonState.Disabled ? UIStyle.TextDisabled
                       : on ? UIStyle.Accent
                       : s == ButtonState.Rest ? UIStyle.TextSecondary : UIStyle.TextPrimary;
                    return;
            }
        }

        // A text button (Primary, Secondary or Quiet) with a centred label.
        public static YafeButton CreateText(string name, Transform parent, string text, UIStyle style, Kind kind, float fontSize,
                                            Action onClick) {
            var rt = UIFactory.CreateRect(name, parent);
            var bg = UIFactory.AddImage(rt, Color.white, style != null ? style.uiSprite : null);
            var b = rt.gameObject.AddComponent<YafeButton>();
            var label = UIFactory.CreateText("Label", rt, text, style, fontSize, UIStyle.TextPrimary, TextAlignmentOptions.Center);
            UIFactory.Stretch(label.rectTransform, 8f, 0f, 8f, 0f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            UIStyle.Type(label, style, fontSize, UIStyle.TextPrimary, true);
            b.Setup(bg, label, kind, style);
            if (onClick != null) b.onClick.AddListener(() => onClick());
            return b;
        }
    }

    // Keyboard focus ring: an Accent outline around a control that has the keyboard focus (arrow keys, Tab, or a
    // selection by code). A click or tap also selects a control in uGUI; that selection shows no ring.
    [DisallowMultipleComponent]
    public class FocusRing : MonoBehaviour, ISelectHandler, IDeselectHandler {
        public float outset = 3f;
        private Image ring;

        public bool Showing { get { return ring != null && ring.enabled; } }

        public void OnSelect(BaseEventData eventData) { Show(!(eventData is PointerEventData)); }
        public void OnDeselect(BaseEventData eventData) { Show(false); }
        void OnDisable() { Show(false); }

        public void Show(bool visible) {
            if (visible && ring == null) {
                var rt = UIFactory.CreateRect("Focus Ring", transform);
                UIFactory.Stretch(rt, -outset, -outset, -outset, -outset);
                ring = UIFactory.AddImage(rt, UIStyle.Accent, UIStyle.Shared.outlineSprite, false);
                rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }
            if (ring == null) return;
            ring.enabled = visible;
            if (visible) ring.transform.SetAsLastSibling();
        }
    }

    // Tooltip of a control: after a short hover with a mouse, or after a long press on a touch screen. A long press
    // shows the tooltip instead of a click. The text names the action; the shortcut key (Shortcuts table) follows it.
    public class Tooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler {
        public string text;
        public string shortcut;
        public Action longPressed;   // called when a long press replaces the click (to cancel a prepared action)
        public bool longPressEnabled = true;

        public const float HoverDelay = 0.45f;
        public const float LongPress = 0.5f;
        public const float TouchLinger = 1.6f;

        private float showAt = -1f, hideAt = -1f;
        private PointerEventData press;
        // A touch screen also sends mouse events after a tap (the pointer then rests on the tapped control): no hover
        // tooltip comes from those.
        static float lastTouch = -10f;
        const float TouchMouseWindow = 1.2f;

        public static Tooltip Attach(GameObject go, string text, string shortcut = null) {
            var t = go.GetComponent<Tooltip>();
            if (t == null) t = go.AddComponent<Tooltip>();
            t.text = text;
            t.shortcut = shortcut;
            return t;
        }

        public string Display {
            get {
                if (string.IsNullOrEmpty(shortcut)) return text;
                return text + "<space=0.8em>" + UIStyle.Tag(UIStyle.TextSecondary) + shortcut + "</color>";
            }
        }

        static bool IsTouch(PointerEventData e) { return e != null && e.pointerId >= 0; }

        // True during a touch and a moment after it: mouse events then come from the tap, not from a mouse.
        public static bool RecentTouch {
            get { return UnityEngine.Input.touchCount > 0 || Time.unscaledTime - lastTouch < TouchMouseWindow; }
        }

        public void OnPointerEnter(PointerEventData e) {
            if (IsTouch(e) || Time.unscaledTime - lastTouch < TouchMouseWindow) return;
            press = null;
            showAt = Time.unscaledTime + HoverDelay;
        }

        public void OnPointerExit(PointerEventData e) {
            if (IsTouch(e)) return;
            Hide();
        }

        public void OnPointerDown(PointerEventData e) {
            if (IsTouch(e)) {
                if (!longPressEnabled) return;
                press = e;
                hideAt = -1f;
                showAt = Time.unscaledTime + LongPress;
            } else {
                Hide();
            }
        }

        public void OnPointerUp(PointerEventData e) {
            if (!IsTouch(e)) return;
            showAt = -1f;
            press = null;
            if (TooltipView.Owner == this) hideAt = Time.unscaledTime + TouchLinger;
        }

        void Update() {
            float now = Time.unscaledTime;
            if (UnityEngine.Input.touchCount > 0) lastTouch = now;
            if (showAt > 0f && now >= showAt) {
                showAt = -1f;
                if (press != null) {
                    if (press.dragging) { press = null; return; }   // a drag (scroll), not a long press
                    press.eligibleForClick = false;
                    longPressed?.Invoke();
                }
                TooltipView.Show(this);
            }
            if (hideAt > 0f && now >= hideAt) {
                hideAt = -1f;
                Hide();
            }
        }

        void OnDisable() {
            Hide();
            hideAt = -1f;
            press = null;
        }

        public void Hide() {
            showAt = -1f;
            if (TooltipView.Owner == this) TooltipView.Hide();
        }
    }

    // The one tooltip box on screen. It sits in its own canvas layer above the UI and takes no input.
    public static class TooltipView {
        static RectTransform box;
        static TextMeshProUGUI label;
        public static Tooltip Owner { get; private set; }
        public static bool Visible { get { return box != null && box.gameObject.activeSelf; } }
        public static string Text { get { return label != null ? label.text : ""; } }

        public static void Show(Tooltip t) {
            if (t == null || string.IsNullOrEmpty(t.text)) return;
            var target = t.transform as RectTransform;
            var canvas = t.GetComponentInParent<Canvas>();
            if (target == null || canvas == null) return;
            canvas = canvas.rootCanvas;
            Ensure(canvas);
            Owner = t;

            var rc = ResponsiveCanvas.Instance;
            float pt = rc != null ? rc.Units(1f) : 1f;
            float font = Mathf.Max(14f, 13f * pt);
            var style = UIStyle.Shared;
            UIStyle.Type(label, style, font, UIStyle.TextPrimary);
            label.text = t.Display;
            Vector2 pref = label.GetPreferredValues(label.text, 10000f, 10000f);
            float padX = 10f * pt, padY = 6f * pt;
            Vector2 size = new Vector2(Mathf.Ceil(pref.x + 2f * padX), Mathf.Ceil(Mathf.Max(pref.y, font * 1.2f) + 2f * padY));
            box.sizeDelta = size;

            // Target rect in the canvas space (origin at the centre of the canvas).
            var canvasRt = (RectTransform)canvas.transform;
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (var c in corners) {
                Vector2 p = canvasRt.InverseTransformPoint(c);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            Rect r = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            Vector2 half = canvasRt.rect.size * 0.5f;
            float gap = 6f * pt;
            Vector2 centre;
            if (r.center.x > half.x * 0.5f && r.height >= r.width * 0.8f && r.yMin > -half.y * 0.6f) {
                centre = new Vector2(r.xMin - gap - size.x * 0.5f, r.center.y);            // left of a rail button
            } else if (r.center.y < -half.y * 0.4f) {
                centre = new Vector2(r.center.x, r.yMax + gap + size.y * 0.5f);            // above a bottom-bar button
            } else {
                centre = new Vector2(r.center.x, r.yMin - gap - size.y * 0.5f);            // below
            }
            float m = 4f * pt;
            centre.x = Mathf.Clamp(centre.x, -half.x + m + size.x * 0.5f, half.x - m - size.x * 0.5f);
            centre.y = Mathf.Clamp(centre.y, -half.y + m + size.y * 0.5f, half.y - m - size.y * 0.5f);
            box.anchoredPosition = centre;
            box.gameObject.SetActive(true);
            box.SetAsLastSibling();
        }

        public static void Hide() {
            Owner = null;
            if (box != null) box.gameObject.SetActive(false);
        }

        static void Ensure(Canvas canvas) {
            if (box != null && box.parent == canvas.transform) return;
            if (box != null) UnityEngine.Object.Destroy(box.gameObject);
            var style = UIStyle.Shared;
            box = UIFactory.CreateRect("YAFE Tooltip", canvas.transform);
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
            box.pivot = new Vector2(0.5f, 0.5f);
            var layer = box.gameObject.AddComponent<Canvas>();
            layer.overrideSorting = true;
            layer.sortingOrder = 32000;
            UIFactory.AddImage(box, UIStyle.Ground, style.uiSprite, false);
            var edge = UIFactory.CreateRect("Edge", box);
            UIFactory.Stretch(edge);
            UIFactory.AddImage(edge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusSmall, 1f), false);
            label = UIFactory.CreateText("Text", box, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
            UIFactory.Stretch(label.rectTransform);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            box.gameObject.SetActive(false);
        }
    }
}
