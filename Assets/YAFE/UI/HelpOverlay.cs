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

        // The help of the page as rich text (HelpTopics, the texts of the uGUI interface).
        public static string Content(YafePage page, bool touch) {
            var sb = new System.Text.StringBuilder();
            var sections = HelpTopics.Sections(page, touch, false);
            for (int i = 0; i < sections.Count; i++) {
                if (i > 0) sb.Append("\n");
                var s = sections[i];
                sb.Append(Heading(s.title));
                foreach (var r in s.rows) sb.Append(Row(r.keys, r.text));
                foreach (var l in s.lines) sb.Append(l).Append("\n");
                foreach (var n in s.notes) sb.Append(Note(n));
            }
            sb.Append("\n");
            sb.Append(Note(HelpTopics.CloseNote));
            return sb.ToString();
        }
    }
}
