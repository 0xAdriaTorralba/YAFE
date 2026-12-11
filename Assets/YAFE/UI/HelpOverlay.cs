using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // On-screen help: the app shortcuts (Shortcuts.Table), then the mouse, keyboard and touch controls of the page.
    // The close button, Esc, F1, or a click or tap anywhere closes it.
    public class HelpOverlay : MonoBehaviour {

        private RectTransform root, card, header;
        private TextMeshProUGUI title, text;
        private ScrollRect scroll;
        private RectTransform viewport;
        private YafeButton closeButton;
        private UIStyle style;

        public bool IsOpen { get { return root != null && root.gameObject.activeSelf; } }

        public static HelpOverlay Create(Transform parent, UIStyle style) {
            var rt = UIFactory.CreateRect("YAFE Help Overlay", parent);
            UIFactory.Stretch(rt);
            var h = rt.gameObject.AddComponent<HelpOverlay>();
            h.root = rt;
            h.style = style;
            var bg = UIFactory.AddImage(rt, UIStyle.Scrim);
            var close = rt.gameObject.AddComponent<Button>();
            close.targetGraphic = bg;
            close.transition = Selectable.Transition.None;
            close.navigation = new Navigation { mode = Navigation.Mode.None };
            close.onClick.AddListener(h.Hide);

            h.card = UIFactory.CreateRect("Card", rt);
            UIFactory.AddImage(h.card, UIStyle.Surface, style.cardSprite);
            var edge = UIFactory.CreateRect("Edge", h.card);
            UIFactory.Stretch(edge);
            UIFactory.AddImage(edge, UIStyle.Line, Sprites.Outline(UIStyle.RadiusMedium, 1f), false);

            h.header = UIFactory.CreateRect("Header", h.card);
            h.title = UIFactory.CreateText("Title", h.header, "Help", style, 20f, UIStyle.TextPrimary, TextAlignmentOptions.MidlineLeft);
            h.title.textWrappingMode = TextWrappingModes.NoWrap;
            h.closeButton = (YafeButton)UIFactory.CreateIconButton("Help Close Button", h.header, ProceduralIcons.Get("close"), null, style, h.Hide);
            Tooltip.Attach(h.closeButton.gameObject, "Close", Shortcuts.LabelFor(UiAction.Close));

            var sr = h.card.gameObject.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 24f;
            h.viewport = UIFactory.CreateRect("Viewport", h.card);
            h.viewport.gameObject.AddComponent<RectMask2D>();
            UIFactory.AddImage(h.viewport, UIStyle.Clear);
            var content = UIFactory.CreateRect("Content", h.viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.childControlHeight = true;
            vlg.childControlWidth = true;
            vlg.childForceExpandHeight = false;
            h.text = UIFactory.CreateText("Text", content, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.TopLeft);
            h.text.overflowMode = TextOverflowModes.Overflow;
            h.text.richText = true;
            sr.viewport = h.viewport;
            sr.content = content;
            h.scroll = sr;
            rt.gameObject.SetActive(false);
            return h;
        }

        // fontSize: body text in canvas units; area: the safe area in canvas units.
        public void Show(YafePage page, bool touch, float fontSize, Vector2 area) {
            root.SetAsLastSibling();
            var rc = ResponsiveCanvas.Instance;
            float pt = rc != null ? rc.Units(1f) : 1f;
            float margin = Mathf.Round(UIStyle.Space4 * pt);
            float pad = Mathf.Round(UIStyle.Space6 * pt);
            float w = Mathf.Min(Mathf.Round(640f * pt), area.x - 2f * margin);
            float headerH = Mathf.Round(56f * pt);

            UIStyle.Type(text, style, fontSize, UIStyle.TextPrimary);
            text.lineSpacing = 8f;
            text.text = Content(page, touch);
            float contentW = w - 2f * pad;
            float textH = text.GetPreferredValues(text.text, contentW, 0f).y;
            float hgt = Mathf.Min(area.y - 2f * margin, headerH + textH + pad + Mathf.Round(UIStyle.Space2 * pt));

            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(w, hgt);
            card.anchoredPosition = Vector2.zero;

            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(0f, headerH);
            header.anchoredPosition = Vector2.zero;
            UIStyle.Type(title, style, Mathf.Round(20f * pt), UIStyle.TextPrimary, true);
            UIFactory.Stretch(title.rectTransform, pad, 0f, headerH, 0f);
            float b = Mathf.Max(rc != null ? rc.MinTouchUnits : 0f, Mathf.Round(40f * pt));
            var crt = (RectTransform)closeButton.transform;
            crt.anchorMin = crt.anchorMax = new Vector2(1f, 0.5f);
            crt.pivot = new Vector2(1f, 0.5f);
            crt.sizeDelta = new Vector2(b, b);
            crt.anchoredPosition = new Vector2(-Mathf.Round(UIStyle.Space2 * pt), 0f);

            UIFactory.Stretch(viewport, pad, Mathf.Round(UIStyle.Space2 * pt), pad, headerH);
            root.gameObject.SetActive(true);
            scroll.verticalNormalizedPosition = 1f;
        }

        public void Hide() {
            root.gameObject.SetActive(false);
            TooltipView.Hide();
        }

        // Start of the description column, in em of the body text: wider than the widest key ("2-finger drag").
        public const string KeyColumnEm = "7";

        static string Heading(string s) {
            return "<b>" + s + "</b>\n";
        }

        static string Row(string keys, string what) {
            // <indent> also starts the wrapped lines of the description at the column (a hanging indent).
            return UIStyle.Tag(UIStyle.Accent) + keys + "</color><indent=" + KeyColumnEm + "em>" + what + "</indent>\n";
        }

        static string Note(string s) {
            return UIStyle.Tag(UIStyle.TextSecondary) + s + "</color>\n";
        }

        // Touch screens show the touch gestures first; keyboard and mouse follow (a touch laptop has both).
        public static string Content(YafePage page, bool touch) {
            var sb = new System.Text.StringBuilder();
            if (touch) {
                AppendTouch(sb, page, true);
                sb.Append("\n");
            }
            if (page != YafePage.Welcome) {
                sb.Append(Heading("Shortcuts"));
                foreach (var e in Shortcuts.Table) {
                    if (e.action == UiAction.ResetView && page == YafePage.Gpu3D) { sb.Append(Row("R", "Reset the camera")); continue; }
                    string keys = e.action == UiAction.Help && page != YafePage.Gpu3D ? e.label + " or H" : e.label;
                    sb.Append(Row(keys, e.description));
                }
                sb.Append(Note("The buttons at the edge of the screen do the same. Point at a button to see its name and key."));
                sb.Append("\n");
            }
            switch (page) {
                case YafePage.Cpu2D:
                    sb.Append(Heading("Mouse"));
                    sb.Append(Row("Left click", "On the Mandelbrot set: pick the Julia constant c"));
                    sb.Append(Row("Wheel", "Zoom around the pointer (trackpad scroll too)"));
                    sb.Append(Row("Right click", "Zoom in; with Left Shift, zoom out"));
                    sb.Append(Row("Middle drag", "Pan"));
                    sb.Append(Row("Hold left", "On the Julia set (or P): draw orbits"));
                    sb.Append("\n");
                    sb.Append(Heading("Keyboard"));
                    sb.Append(Row("R", "Reset the view under the pointer"));
                    sb.Append(Row("Tab", "Next input field (Left Shift + Tab: previous); Enter applies"));
                    break;
                case YafePage.Gpu2D:
                    sb.Append(Heading("Mouse"));
                    sb.Append(Row("Hold left", "On the Mandelbrot set: move the Julia constant c"));
                    sb.Append(Row("Wheel", "Zoom"));
                    sb.Append(Row("Middle drag", "Pan"));
                    sb.Append("\n");
                    sb.Append(Heading("Keyboard (pointer over a view)"));
                    sb.Append(Row("W A S D", "Pan (the arrow keys too)"));
                    sb.Append(Row("+  −", "Zoom"));
                    sb.Append(Row("R", "Reset the view"));
                    sb.Append(Row("Z", "Deep zoom mode"));
                    sb.Append(Row("[  ]", "Palette offset"));
                    sb.Append(Row(",  .", "Palette density"));
                    sb.Append(Row("C", "Colour cycling"));
                    sb.Append(Row("I", "Inside colouring"));
                    sb.Append(Row("T", "Orbit trap angle"));
                    sb.Append(Row("O  P", "Phoenix parameter p"));
                    sb.Append(Note("The rendering keys work when the fractal has these options."));
                    break;
                case YafePage.Gpu3D:
                    sb.Append(Heading("Mouse"));
                    sb.Append(Row("Right drag", "Look around"));
                    sb.Append(Row("Wheel", "Movement speed"));
                    sb.Append("\n");
                    sb.Append(Heading("Keyboard"));
                    sb.Append(Row("W A S D", "Move"));
                    sb.Append(Row("Q  E", "Move down, up"));
                    sb.Append(Row("Left Shift", "Move faster"));
                    sb.Append(Row("H", "Shadows"));
                    sb.Append(Row("O", "Ambient occlusion"));
                    sb.Append(Row("F", "Fog"));
                    sb.Append(Row("C", "Colouring"));
                    sb.Append(Row("V", "Adaptive quality"));
                    sb.Append(Row("[  ]", "Surface precision (epsilon)"));
                    sb.Append(Row(",  .", "Fractal parameter"));
                    sb.Append(Note("The rendering keys work when the fractal has these options. F1 shows this help."));
                    break;
                default:
                    sb.Append(Heading("Welcome"));
                    sb.Append("Pick a tab at the top: 2D Fractals CPU, 2D Fractals GPU or 3D Fractals GPU.\n");
                    break;
            }
            if (!touch) {
                sb.Append("\n");
                AppendTouch(sb, page, false);
            }
            sb.Append("\n");
            sb.Append(Note("Tap or click anywhere to close."));
            return sb.ToString();
        }

        static void AppendTouch(System.Text.StringBuilder sb, YafePage page, bool touch) {
            sb.Append(Heading(touch ? "Touch" : "Touch (touch screens)"));
            if (page == YafePage.Gpu3D) {
                sb.Append(Row("Drag", "Orbit the camera around the fractal"));
                sb.Append(Row("Pinch", "Move closer or further away"));
                sb.Append(Row("Twist", "Turn around the fractal (two fingers)"));
                sb.Append(Row("2-finger drag", "Move the camera"));
                sb.Append(Row("Double tap", "Reset the camera"));
            } else {
                sb.Append(Row("Drag", "Pan"));
                sb.Append(Row("Pinch", "Zoom around the point between your fingers"));
                sb.Append(Row("Double tap", "Zoom in at that point"));
                sb.Append(Row("Tap", "On the Mandelbrot set: pick the Julia constant c"));
                sb.Append(Note("In portrait the Mandelbrot | Julia switch shows one view at a time; the Julia button flashes when c changes."));
            }
            sb.Append(Note("Long-press a button to see its name."));
        }
    }
}
