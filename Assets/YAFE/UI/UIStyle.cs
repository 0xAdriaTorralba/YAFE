using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // Colours, fonts and sprites of the existing YAFE UI, so runtime-built controls look the same.
    [Serializable]
    public class UIStyle {
        public static readonly Color Navy = new Color(0.1076451f, 0.2006943f, 0.3867925f);      // TabGroup idle
        public static readonly Color NavyHover = new Color(0.1529412f, 0.2862745f, 0.427451f);  // TabGroup hover
        public static readonly Color Teal = new Color(0f, 0.5647059f, 0.6196079f);              // TabGroup selected
        public static readonly Color StripBlue = new Color(0.2352941f, 0.4784314f, 0.7686275f); // logs / settings strip
        public static readonly Color PageGrey = new Color(0.8392157f, 0.8392157f, 0.8392157f);
        public static readonly Color Ink = new Color(0.1960784f, 0.1960784f, 0.1960784f);

        public TMP_FontAsset bodyFont;
        public TMP_FontAsset titleFont;
        public Sprite uiSprite;        // rounded rectangle (Unity built-in UISprite or the input field sprite)
        public Sprite knobSprite;
        public Sprite checkmarkSprite;
        public Sprite dropdownArrow;
        public Sprite panelIcon;       // white "settings" icon (config.png)
        public Sprite exportIcon;

        // Takes fonts and sprites from controls that exist in the scene.
        public void CaptureFrom(Transform root) {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (bodyFont == null && t.font != null && t.font.name.StartsWith("Ubuntu")) bodyFont = t.font;
                if (titleFont == null && t.font != null && t.font.name.StartsWith("Potra")) titleFont = t.font;
            }
            foreach (var s in root.GetComponentsInChildren<Slider>(true)) {
                if (knobSprite == null && s.handleRect != null) {
                    var img = s.handleRect.GetComponent<Image>();
                    if (img != null) knobSprite = img.sprite;
                }
                if (uiSprite == null) {
                    var bg = s.transform.Find("Background");
                    if (bg != null && bg.GetComponent<Image>() != null) uiSprite = bg.GetComponent<Image>().sprite;
                }
            }
            foreach (var tg in root.GetComponentsInChildren<Toggle>(true)) {
                if (checkmarkSprite == null && tg.graphic is Image) checkmarkSprite = ((Image)tg.graphic).sprite;
            }
            foreach (var dd in root.GetComponentsInChildren<TMP_Dropdown>(true)) {
                var arrow = dd.transform.Find("Arrow");
                if (dropdownArrow == null && arrow != null && arrow.GetComponent<Image>() != null) dropdownArrow = arrow.GetComponent<Image>().sprite;
            }
            if (bodyFont == null) bodyFont = TMP_Settings.defaultFontAsset;
            if (titleFont == null) titleFont = bodyFont;
        }
    }

    // Small factory for runtime UI elements.
    public static class UIFactory {

        public static RectTransform CreateRect(string name, Transform parent) {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent != null ? parent.gameObject.layer : 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        public static void Stretch(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f) {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            rt.localScale = Vector3.one;
        }

        // Places a RectTransform at a rect given in its parent's space (origin bottom-left of the parent).
        // With designSize the element keeps that size and is scaled uniformly to fit the rect width.
        public static void Place(RectTransform rt, Rect r, Vector2? designSize = null) {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = r.center;
            if (designSize.HasValue) {
                Vector2 d = designSize.Value;
                rt.sizeDelta = d;
                float k = d.x > 0f ? r.width / d.x : 1f;
                rt.localScale = new Vector3(k, k, 1f);
            } else {
                rt.sizeDelta = r.size;
                rt.localScale = Vector3.one;
            }
        }

        public static Image AddImage(RectTransform rt, Color color, Sprite sprite = null, bool raycast = true) {
            var img = rt.gameObject.GetComponent<Image>();
            if (img == null) img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            img.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            img.raycastTarget = raycast;
            return img;
        }

        public static TextMeshProUGUI CreateText(string name, Transform parent, string text, UIStyle style, float size,
                                                 Color color, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft) {
            var rt = CreateRect(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (style != null && style.bodyFont != null) t.font = style.bodyFont;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        public static Button CreateIconButton(string name, Transform parent, Sprite icon, string glyph, UIStyle style, Action onClick) {
            var rt = CreateRect(name, parent);
            var bg = AddImage(rt, Color.white, style != null ? style.uiSprite : null);
            var button = rt.gameObject.AddComponent<Button>();
            var colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.18f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.32f);
            colors.selectedColor = new Color(1f, 1f, 1f, 0f);
            colors.disabledColor = new Color(1f, 1f, 1f, 0f);
            button.colors = colors;
            button.targetGraphic = bg;
            if (icon != null) {
                var iconRt = CreateRect("Icon", rt);
                Stretch(iconRt, 0f, 0f, 0f, 0f);
                iconRt.anchorMin = new Vector2(0.2f, 0.2f);
                iconRt.anchorMax = new Vector2(0.8f, 0.8f);
                var img = AddImage(iconRt, Color.white, icon, false);
                img.preserveAspect = true;
            }
            if (!string.IsNullOrEmpty(glyph)) {
                var t = CreateText("Glyph", rt, glyph, style, 36f, Color.white, TextAlignmentOptions.Center);
                Stretch(t.rectTransform);
                t.enableAutoSizing = true;
                t.fontSizeMin = 12f;
                t.fontSizeMax = 72f;
                t.fontStyle = FontStyles.Bold;
            }
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        public static void SetHidden(GameObject go, bool hidden) {
            if (go == null) return;
            var cg = go.GetComponent<CanvasGroup>();
            if (cg == null) {
                if (!hidden) return;
                cg = go.AddComponent<CanvasGroup>();
            }
            cg.alpha = hidden ? 0f : 1f;
            cg.blocksRaycasts = !hidden;
            // Hidden controls must not be reachable with keyboard navigation (Move / Submit) either.
            cg.interactable = !hidden;
        }
    }

    // White icons drawn at runtime, so no new image assets are needed.
    public static class ProceduralIcons {
        const int N = 96;

        public static Sprite Fullscreen() {
            return Make("yafe-icon-fullscreen", (x, y) => {
                float t = 0.09f, l = 0.30f, m = 0.12f;
                float ax = Mathf.Abs(x - 0.5f), ay = Mathf.Abs(y - 0.5f);
                float ex = 0.5f - m, inner = ex - l;
                bool cornerH = ay >= ex - t && ay <= ex && ax >= inner && ax <= ex;
                bool cornerV = ax >= ex - t && ax <= ex && ay >= inner && ay <= ex;
                return cornerH || cornerV ? 1f : 0f;
            });
        }

        public static Sprite Eye() {
            return Make("yafe-icon-focus", (x, y) => {
                float dx = (x - 0.5f) / 0.40f, dy = (y - 0.5f) / 0.24f;
                float e = Mathf.Sqrt(dx * dx + dy * dy);
                float ring = Mathf.Abs(e - 1f) < 0.14f ? 1f : 0f;
                float r = Vector2.Distance(new Vector2(x, y), new Vector2(0.5f, 0.5f));
                float pupil = r < 0.12f ? 1f : 0f;
                return Mathf.Max(ring, pupil);
            });
        }

        public static Sprite Reset() {
            return Make("yafe-icon-reset", (x, y) => {
                Vector2 p = new Vector2(x - 0.5f, y - 0.5f);
                float r = p.magnitude;
                float a = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg; // -180..180
                bool ring = Mathf.Abs(r - 0.30f) < 0.055f && !(a > 50f && a < 100f);
                // arrow head at the end of the arc (angle 50 deg), pointing clockwise
                Vector2 tip = new Vector2(Mathf.Cos(50f * Mathf.Deg2Rad), Mathf.Sin(50f * Mathf.Deg2Rad)) * 0.30f;
                Vector2 q = p - tip;
                bool head = q.magnitude < 0.16f && Vector2.Dot(q.normalized, new Vector2(Mathf.Cos(-40f * Mathf.Deg2Rad), Mathf.Sin(-40f * Mathf.Deg2Rad))) > 0.2f
                            && q.magnitude < 0.16f * (1f - 0.0f);
                return ring || head ? 1f : 0f;
            });
        }

        public static Sprite Circle() {
            return Make("yafe-circle", (x, y) => Vector2.Distance(new Vector2(x, y), new Vector2(0.5f, 0.5f)) < 0.48f ? 1f : 0f);
        }

        static Sprite Make(string name, Func<float, float, float> f) {
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            tex.name = name;
            tex.wrapMode = TextureWrapMode.Clamp;
            var px = new Color32[N * N];
            const int ss = 3; // supersampling for smooth edges
            for (int j = 0; j < N; j++) {
                for (int i = 0; i < N; i++) {
                    float acc = 0f;
                    for (int sy = 0; sy < ss; sy++)
                        for (int sx = 0; sx < ss; sx++)
                            acc += f((i + (sx + 0.5f) / ss) / N, (j + (sy + 0.5f) / ss) / N);
                    byte a = (byte)Mathf.RoundToInt(255f * acc / (ss * ss));
                    px[j * N + i] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var s = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            s.name = name;
            return s;
        }
    }
}
