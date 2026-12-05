using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // On-screen help: keyboard shortcuts, mouse and touch gestures for the current page. Tap anywhere to close.
    public class HelpOverlay : MonoBehaviour {

        private RectTransform root, card;
        private TextMeshProUGUI text;
        private ScrollRect scroll;

        public bool IsOpen { get { return root != null && root.gameObject.activeSelf; } }

        public static HelpOverlay Create(Transform parent, UIStyle style) {
            var rt = UIFactory.CreateRect("YAFE Help Overlay", parent);
            UIFactory.Stretch(rt);
            var h = rt.gameObject.AddComponent<HelpOverlay>();
            h.root = rt;
            var bg = UIFactory.AddImage(rt, new Color(0.02f, 0.05f, 0.12f, 0.82f));
            var close = rt.gameObject.AddComponent<Button>();
            close.targetGraphic = bg;
            close.transition = Selectable.Transition.None;
            close.onClick.AddListener(h.Hide);

            h.card = UIFactory.CreateRect("Card", rt);
            UIFactory.AddImage(h.card, UIStyle.Navy, style.uiSprite);
            var sr = h.card.gameObject.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            var viewport = UIFactory.CreateRect("Viewport", h.card);
            UIFactory.Stretch(viewport, 24f, 24f, 24f, 24f);
            viewport.gameObject.AddComponent<RectMask2D>();
            UIFactory.AddImage(viewport, new Color(0f, 0f, 0f, 0f));
            var content = UIFactory.CreateRect("Content", viewport);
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
            h.text = UIFactory.CreateText("Text", content, "", style, 28f, Color.white, TextAlignmentOptions.TopLeft);
            h.text.overflowMode = TextOverflowModes.Overflow;
            h.text.richText = true;
            sr.viewport = viewport;
            sr.content = content;
            h.scroll = sr;
            rt.gameObject.SetActive(false);
            return h;
        }

        public void Show(YafePage page, bool touch, float fontSize, Vector2 area) {
            root.SetAsLastSibling();
            float w = Mathf.Min(1200f, area.x - 48f);
            float hgt = Mathf.Min(area.y - 48f, 1100f);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(w, hgt);
            card.anchoredPosition = Vector2.zero;
            text.fontSize = fontSize;
            text.text = Content(page, touch);
            root.gameObject.SetActive(true);
            scroll.verticalNormalizedPosition = 1f;
        }

        public void Hide() {
            root.gameObject.SetActive(false);
        }

        public static string Content(YafePage page, bool touch) {
            const string h = "<size=120%><b>{0}</b></size>\n";
            var sb = new System.Text.StringBuilder();
            sb.AppendFormat(h, "YAFE help");
            sb.Append("Toolbar: <b>sliders</b> show or hide the options panel, <b>eye</b> hides all controls so the fractal uses the full page, ");
            sb.Append("<b>circular arrow</b> resets the view, <b>corners</b> switch full screen, <b>?</b>, <b>F1</b> or (on the 2D pages) <b>H</b> shows this help.\n\n");
            switch (page) {
                case YafePage.Cpu2D:
                    sb.AppendFormat(h, "2D Fractals CPU");
                    sb.Append("Mouse: left click on the Mandelbrot set picks the Julia constant c. Right click zooms in, Left Shift + right click zooms out. ");
                    sb.Append("Mouse wheel / trackpad scroll zooms around the pointer. Middle button drag pans. Hold the left button or P on the Julia set to draw orbits.\n");
                    sb.Append("Keyboard: R resets the view under the pointer. Tab / Left Shift + Tab move between the input fields, Enter applies them.\n");
                    break;
                case YafePage.Gpu2D:
                    sb.AppendFormat(h, "2D Fractals GPU");
                    sb.Append("Mouse: hold the left button on the Mandelbrot set to move the Julia constant c. Mouse wheel zooms. Middle button drag pans.\n");
                    sb.Append("Keyboard (pointer over a view): W A S D or the arrow keys pan, + and - zoom, R resets.\n");
                    sb.Append("Rendering keys: Z deep zoom mode, [ and ] palette offset, , and . palette density, C colour cycling, ");
                    sb.Append("I inside colouring, T orbit trap angle, O and P Phoenix parameter p (when these options are available).\n");
                    break;
                case YafePage.Gpu3D:
                    sb.AppendFormat(h, "3D Fractals GPU");
                    sb.Append("Mouse: hold the right button and move to look around. The wheel changes the movement speed.\n");
                    sb.Append("Keyboard: W A S D move, Q E move down / up, Left Shift moves faster, R resets the camera. Escape quits the app.\n");
                    sb.Append("Rendering keys: H shadows, O ambient occlusion, F fog, C colouring, V adaptive quality, [ and ] surface precision (epsilon), ");
                    sb.Append(", and . fractal parameter (when these options are available). F1 shows this help.\n");
                    break;
                default:
                    sb.AppendFormat(h, "Welcome");
                    sb.Append("Pick a tab at the top: 2D Fractals CPU, 2D Fractals GPU or 3D Fractals GPU.\n");
                    break;
            }
            sb.Append("\n");
            sb.AppendFormat(h, touch ? "Touch gestures" : "Touch gestures (touch screens)");
            if (page == YafePage.Gpu3D) {
                sb.Append("One finger drag orbits the camera around the fractal. Pinch moves closer or further away. ");
                sb.Append("Two finger twist turns around the fractal, two finger drag moves the camera. Double tap resets the camera.\n");
            } else {
                sb.Append("One finger drag pans. Pinch zooms around the point between your fingers. Double tap zooms in at that point. ");
                sb.Append("Tap the Mandelbrot set to pick the Julia constant c. ");
                sb.Append("In portrait the <b>Mandelbrot | Julia</b> switch shows one view at a time; the Julia button flashes when c changes.\n");
            }
            sb.Append("\n<i>Tap or click anywhere to close.</i>");
            return sb.ToString();
        }
    }
}
