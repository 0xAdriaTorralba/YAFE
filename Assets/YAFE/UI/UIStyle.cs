using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // Design tokens of the YAFE interface (DESIGN.md in this folder explains them), and the fonts and sprites built
    // from them. Every colour, type size, spacing step, radius and icon size of the runtime UI comes from here.
    [Serializable]
    public class UIStyle {

        // ---- colour: one navy family (from #1C2B5A) and one teal accent ----------------------------------------
        public static readonly Color Ground = ColorMath.Hex(0x0E1631);        // behind the fractal views, welcome page
        public static readonly Color Surface = ColorMath.Hex(0x1C2B5A);       // bars, rail, panel, cards
        public static readonly Color Raised = ColorMath.Hex(0x26386F);        // fields, tracks, rows on Surface
        public static readonly Color Control = ColorMath.Hex(0x2E4280);       // secondary buttons
        public static readonly Color HoverFill = ColorMath.Hex(0x364B8E);     // hover state of fills
        public static readonly Color PressFill = ColorMath.Hex(0x3F5598);     // pressed state of fills
        public static readonly Color Line = ColorMath.Hex(0x33467F);          // dividers (decoration only)
        public static readonly Color Border = ColorMath.Hex(0x7183BF);        // control edges: >= 3:1 on Surface and Raised
        public static readonly Color TextPrimary = ColorMath.Hex(0xF3F5FC);
        public static readonly Color TextSecondary = ColorMath.Hex(0xAEB9DD);
        public static readonly Color TextDisabled = ColorMath.Hex(0x7A86AE);  // disabled controls only
        public static readonly Color Accent = ColorMath.Hex(0x5ED6CA);        // indicators, focus ring, selection, success
        public static readonly Color AccentStrong = ColorMath.Hex(0x00757F);  // fills under light text
        public static readonly Color AccentStrongHover = ColorMath.Hex(0x00656F);
        public static readonly Color AccentStrongPress = ColorMath.Hex(0x005C65);
        public static readonly Color Warning = ColorMath.Hex(0xF5BD62);       // status text only
        public static readonly Color Error = ColorMath.Hex(0xFF968C);         // status text only
        public static readonly Color Danger = ColorMath.Hex(0xB3261E);        // fill of a destructive confirm button only
        public static readonly Color DangerHover = ColorMath.Hex(0x9C2019);
        public static readonly Color DangerPress = ColorMath.Hex(0x861B15);
        public static readonly Color InkOnLight = ColorMath.Hex(0x16204A);    // text on light fields (colour values)
        public static readonly Color Scrim = new Color(0.055f, 0.086f, 0.192f, 0.80f); // Ground at 80 %, behind dialogs
        public static readonly Color ScrimLight = new Color(0.055f, 0.086f, 0.192f, 0.55f); // Ground at 55 %: the view stays visible
        public static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

        // ---- legacy names (public API of other features); they now point at the tokens above --------------------
        public static readonly Color Navy = Surface;
        public static readonly Color NavyHover = HoverFill;
        public static readonly Color Teal = AccentStrong;
        public static readonly Color StripBlue = Control;
        public static readonly Color PageGrey = Ground;
        public static readonly Color Ink = InkOnLight;

        // ---- type: Ubuntu in two weights (Regular, Medium), three sizes relative to the body size ---------------
        public const float TypeSmall = 0.8125f;   // 13 at a 16 body: status, captions, section titles, key labels
        public const float TypeBody = 1f;         // 16: labels, values, buttons
        public const float TypeTitle = 1.25f;     // 20: panel, dialog and page titles
        public const float SectionTracking = 6f;  // letter spacing of section titles (TMP em/100 units)

        // ---- space: a 4-unit grid (canvas units); rows and bars are whole multiples of 8 ------------------------
        public const float Space1 = 4f, Space2 = 8f, Space3 = 12f, Space4 = 16f, Space6 = 24f, Space8 = 32f;

        public static float Grid8(float v) { return Mathf.Ceil(v / 8f - 0.001f) * 8f; }
        public static float Grid4(float v) { return Mathf.Round(v / 4f) * 4f; }

        // ---- shape ----
        public const float RadiusSmall = 4f;      // fields, buttons, chips
        public const float RadiusMedium = 8f;     // cards, dialogs, tooltips
        public const float BorderWidth = 2f;      // control edges and the focus ring

        // ---- icons (LineIconShapes: one 24-grid, one stroke) ----
        public const float IconInBar = 0.42f;     // icon size as a share of a rail or bar button
        public const float IconInline = 1.0f;     // icon size as a share of the body text size (chevrons, checks)
        public const float IconInField = 0.9f;    // dropdown chevrons

        // Text and graphic pairs the interface uses, with their WCAG AA minimum. The PlayMode test checks each one,
        // and DESIGN.md lists the measured ratios.
        public struct ContrastPair {
            public string name;
            public Color foreground, background;
            public float minimum;
            public ContrastPair(string name, Color fg, Color bg, float min) { this.name = name; foreground = fg; background = bg; minimum = min; }
        }

        public static readonly ContrastPair[] ContrastPairs = {
            new ContrastPair("TextPrimary on Ground", TextPrimary, Ground, ColorMath.AaText),
            new ContrastPair("TextPrimary on Surface", TextPrimary, Surface, ColorMath.AaText),
            new ContrastPair("TextPrimary on Raised", TextPrimary, Raised, ColorMath.AaText),
            new ContrastPair("TextPrimary on Control", TextPrimary, Control, ColorMath.AaText),
            new ContrastPair("TextPrimary on HoverFill", TextPrimary, HoverFill, ColorMath.AaText),
            new ContrastPair("TextPrimary on PressFill", TextPrimary, PressFill, ColorMath.AaText),
            new ContrastPair("TextPrimary on AccentStrong", TextPrimary, AccentStrong, ColorMath.AaText),
            new ContrastPair("White on AccentStrong", Color.white, AccentStrong, ColorMath.AaText),
            new ContrastPair("TextPrimary on AccentStrongHover", TextPrimary, AccentStrongHover, ColorMath.AaText),
            new ContrastPair("TextPrimary on AccentStrongPress", TextPrimary, AccentStrongPress, ColorMath.AaText),
            new ContrastPair("TextPrimary on Danger", TextPrimary, Danger, ColorMath.AaText),
            new ContrastPair("TextPrimary on DangerPress", TextPrimary, DangerPress, ColorMath.AaText),
            new ContrastPair("TextSecondary on Ground", TextSecondary, Ground, ColorMath.AaText),
            new ContrastPair("TextSecondary on Surface", TextSecondary, Surface, ColorMath.AaText),
            new ContrastPair("TextSecondary on Raised", TextSecondary, Raised, ColorMath.AaText),
            new ContrastPair("TextSecondary on Control", TextSecondary, Control, ColorMath.AaText),
            new ContrastPair("Accent on Ground", Accent, Ground, ColorMath.AaText),
            new ContrastPair("Accent on Surface", Accent, Surface, ColorMath.AaText),
            new ContrastPair("Accent on Raised", Accent, Raised, ColorMath.AaText),
            new ContrastPair("Warning on Ground", Warning, Ground, ColorMath.AaText),
            new ContrastPair("Warning on Surface", Warning, Surface, ColorMath.AaText),
            new ContrastPair("Error on Ground", Error, Ground, ColorMath.AaText),
            new ContrastPair("Error on Surface", Error, Surface, ColorMath.AaText),
            new ContrastPair("InkOnLight on White", InkOnLight, Color.white, ColorMath.AaText),
            new ContrastPair("Accent (focus ring, fills) on Surface", Accent, Surface, ColorMath.AaNonText),
            new ContrastPair("Accent (focus ring, fills) on Raised", Accent, Raised, ColorMath.AaNonText),
            new ContrastPair("Border on Surface", Border, Surface, ColorMath.AaNonText),
            new ContrastPair("Border on Raised", Border, Raised, ColorMath.AaNonText),
            new ContrastPair("TextSecondary (icons) on Surface", TextSecondary, Surface, ColorMath.AaNonText),
        };

        // ---- instance: fonts and sprites of the running app ----------------------------------------------------
        public TMP_FontAsset bodyFont;      // Ubuntu Regular (Medium through its weight table)
        public TMP_FontAsset titleFont;     // Ubuntu Medium
        public Sprite uiSprite;             // rounded rectangle, RadiusSmall
        public Sprite knobSprite;           // circle
        public Sprite checkmarkSprite;      // check line icon
        public Sprite dropdownArrow;        // chevron-down line icon
        public Sprite panelIcon;            // options line icon
        public Sprite exportIcon;           // export line icon
        public Sprite cardSprite;           // rounded rectangle, RadiusMedium
        public Sprite outlineSprite;        // rounded outline, RadiusSmall, BorderWidth
        public Sprite pillSprite;           // fully rounded ends

        public const string FontFolder = "YAFEFonts/";

        // Fonts from Resources (YAFEFonts) and the procedural sprites. Fonts of the scene are the fallback.
        public void CaptureFrom(Transform root) {
            var regular = Resources.Load<TMP_FontAsset>(FontFolder + "Ubuntu-Regular SDF");
            var medium = Resources.Load<TMP_FontAsset>(FontFolder + "Ubuntu-Medium SDF");
            if (regular != null) bodyFont = regular;
            if (medium != null) titleFont = medium;
            if (root != null && (bodyFont == null || titleFont == null)) {
                foreach (var t in root.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                    if (bodyFont == null && t.font != null && t.font.name.StartsWith("Ubuntu")) bodyFont = t.font;
                }
            }
            if (bodyFont == null) bodyFont = TMP_Settings.defaultFontAsset;
            if (titleFont == null) titleFont = bodyFont;
            if (uiSprite == null) uiSprite = Sprites.Rounded(RadiusSmall);
            if (cardSprite == null) cardSprite = Sprites.Rounded(RadiusMedium);
            if (outlineSprite == null) outlineSprite = Sprites.Outline(RadiusSmall, BorderWidth);
            if (pillSprite == null) pillSprite = Sprites.Rounded(16f);
            if (knobSprite == null) knobSprite = ProceduralIcons.Circle();
            if (checkmarkSprite == null) checkmarkSprite = ProceduralIcons.Get("check");
            if (dropdownArrow == null) dropdownArrow = ProceduralIcons.Get("chevron-down");
            if (panelIcon == null) panelIcon = ProceduralIcons.Get("options");
            if (exportIcon == null) exportIcon = ProceduralIcons.Get("export");
        }

        static UIStyle shared;

        // A style for code that has none at hand (tests, late overlays). Same fonts and sprites as the layout's.
        public static UIStyle Shared {
            get {
                if (shared == null) {
                    shared = new UIStyle();
                    shared.CaptureFrom(null);
                }
                return shared;
            }
            set { shared = value; }
        }

        // Applies the type tokens: Regular or Medium, the colour, and no faux bold.
        public static void Type(TMP_Text t, UIStyle style, float size, Color colour, bool medium = false) {
            if (t == null) return;
            if (style != null) {
                var f = medium && style.titleFont != null ? style.titleFont : style.bodyFont;
                if (f != null && t.font != f) t.font = f;
            }
            t.fontStyle &= ~FontStyles.Bold;
            t.fontWeight = FontWeight.Regular;
            t.enableAutoSizing = false;
            t.fontSize = size;
            t.color = colour;
        }

        // Rich-text colour tag for a token ("<color=#AEB9DD>").
        public static string Tag(Color c) {
            return "<color=" + ColorMath.ToHex(c) + ">";
        }

        // The status colour for a log colour of the original code ("#75FF00" ok, "#FFA600" warning, "#FF0000" error).
        public static Color LogColour(string legacy) {
            if (string.IsNullOrEmpty(legacy)) return TextSecondary;
            string c = legacy.Trim().TrimStart('#').ToUpperInvariant();
            if (c.StartsWith("75FF00") || c.StartsWith("00FF00") || c == "GREEN") return Accent;
            if (c.StartsWith("FFA600") || c.StartsWith("FFA500") || c == "ORANGE" || c == "YELLOW") return Warning;
            if (c.StartsWith("FF0000") || c == "RED") return Error;
            return TextSecondary;
        }
    }

    // Sprites drawn at runtime: rounded rectangles (9-sliced) and outlines, at 4 texels per canvas unit.
    public static class Sprites {
        const float Texels = 4f;
        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        public static Sprite Rounded(float radius) { return Make("rounded-" + radius, radius, 0f); }
        public static Sprite Outline(float radius, float width) { return Make("outline-" + radius + "-" + width, radius, width); }

        static Sprite Make(string key, float radius, float width) {
            if (cache.TryGetValue(key, out var s) && s != null) return s;
            int r = Mathf.CeilToInt(radius * Texels);
            int n = 2 * r + 4;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "yafe-" + key, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            float rr = radius * Texels, w = width * Texels;
            for (int j = 0; j < n; j++) {
                for (int i = 0; i < n; i++) {
                    float x = i + 0.5f, y = j + 0.5f;
                    float qx = Mathf.Abs(x - n * 0.5f) - (n * 0.5f - rr);
                    float qy = Mathf.Abs(y - n * 0.5f) - (n * 0.5f - rr);
                    float d = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f))
                              + Mathf.Min(Mathf.Max(qx, qy), 0f) - rr;      // signed distance, < 0 inside
                    float a = Mathf.Clamp01(0.5f - d);
                    if (w > 0f) a *= Mathf.Clamp01(0.5f + (d + w));             // keep a band of width w inside the edge
                    px[j * n + i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * a));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            float b = r + 1;
            s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f * Texels, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            s.name = "yafe-" + key;
            cache[key] = s;
            return s;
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

        // A line icon (LineIconShapes name) as a child image of a given size, centred.
        public static Image AddIcon(RectTransform parent, string icon, Color colour, float size, string name = "Icon") {
            var rt = CreateRect(name, parent);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            var img = AddImage(rt, colour, ProceduralIcons.Get(icon), false);
            img.preserveAspect = true;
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
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        // Icon button of the chrome: transparent at rest, a fill on hover and press, a focus ring for the keyboard.
        public static Button CreateIconButton(string name, Transform parent, Sprite icon, string glyph, UIStyle style, Action onClick) {
            var rt = CreateRect(name, parent);
            var bg = AddImage(rt, Color.white, style != null ? style.uiSprite : null);
            var button = rt.gameObject.AddComponent<YafeButton>();
            button.targetGraphic = bg;
            Graphic fg = null;
            if (icon != null) {
                var iconRt = CreateRect("Icon", rt);
                Stretch(iconRt, 0f, 0f, 0f, 0f);
                float inset = (1f - UIStyle.IconInBar) * 0.5f;
                iconRt.anchorMin = new Vector2(inset, inset);
                iconRt.anchorMax = new Vector2(1f - inset, 1f - inset);
                var img = AddImage(iconRt, UIStyle.TextSecondary, icon, false);
                img.preserveAspect = true;
                fg = img;
            }
            if (!string.IsNullOrEmpty(glyph)) {
                var t = CreateText("Glyph", rt, glyph, style, 36f, UIStyle.TextSecondary, TextAlignmentOptions.Center);
                Stretch(t.rectTransform);
                t.enableAutoSizing = true;
                t.fontSizeMin = 12f;
                t.fontSizeMax = 72f;
                if (fg == null) fg = t;
            }
            button.Setup(bg, fg, YafeButton.Kind.Chrome, style);
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        // A text field in the token style: Raised fill, a Border edge (3:1), TextPrimary text, TextSecondary
        // placeholder, an Accent selection and the keyboard focus ring. Hover and focus lighten the fill a little.
        public static void SkinInputField(TMP_InputField f, UIStyle style) {
            if (f == null) return;
            var img = f.GetComponent<Image>();
            if (img != null) {
                if (style != null && style.uiSprite != null) img.sprite = style.uiSprite;
                img.type = Image.Type.Sliced;
                img.color = UIStyle.Raised;
            }
            if (f.transform.Find("Edge") == null) {
                var edge = CreateRect("Edge", f.transform);
                edge.SetAsFirstSibling();
                Stretch(edge);
                AddImage(edge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusSmall, 1f), false);
            }
            var c = ColorBlock.defaultColorBlock;
            c.normalColor = Color.white;
            c.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            c.pressedColor = new Color(1.3f, 1.3f, 1.3f, 1f);
            c.selectedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            c.disabledColor = new Color(1f, 1f, 1f, 0.45f);
            c.fadeDuration = 0.08f;
            f.colors = c;
            f.customCaretColor = true;
            f.caretColor = UIStyle.TextPrimary;
            f.caretWidth = 2;
            f.selectionColor = new Color(UIStyle.Accent.r, UIStyle.Accent.g, UIStyle.Accent.b, 0.35f);
            foreach (var t in f.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style != null && style.bodyFont != null) t.font = style.bodyFont;
                t.fontStyle = FontStyles.Normal;
                t.color = t == f.placeholder ? UIStyle.TextSecondary : UIStyle.TextPrimary;
            }
            if (f.GetComponent<FocusRing>() == null) f.gameObject.AddComponent<FocusRing>();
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

    // Line icons (LineIconShapes) as white sprites, tinted by the Image colour. Built once per name and size.
    public static class ProceduralIcons {
        const int N = 96;
        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        public static Sprite Fullscreen() { return Get("fullscreen"); }
        public static Sprite Eye() { return Get("eye"); }
        public static Sprite Reset() { return Get("reset"); }

        public static Sprite Circle() {
            return Make("yafe-circle", (x, y) => Mathf.Clamp01(0.5f + (0.48f - Vector2.Distance(new Vector2(x, y), new Vector2(0.5f, 0.5f))) * N));
        }

        // A line icon by name ("options", "link", "export", ...). Unknown names give an empty sprite.
        public static Sprite Get(string icon) {
            string key = "yafe-icon-" + icon;
            if (cache.TryGetValue(key, out var s) && s != null) return s;
            LineIconShapes.Icons.TryGetValue(icon ?? "", out string spec);
            float[] alpha = spec != null ? LineIconShapes.Rasterise(spec, N) : new float[N * N];
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = key, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha[i]));
            tex.SetPixels32(px);
            tex.Apply(true, true);
            s = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            s.name = key;
            cache[key] = s;
            return s;
        }

        static Sprite Make(string name, Func<float, float, float> f) {
            if (cache.TryGetValue(name, out var cached) && cached != null) return cached;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            for (int j = 0; j < N; j++) {
                for (int i = 0; i < N; i++) {
                    byte a = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(f((i + 0.5f) / N, (j + 0.5f) / N)));
                    px[j * N + i] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var s = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            s.name = name;
            cache[name] = s;
            return s;
        }
    }
}
