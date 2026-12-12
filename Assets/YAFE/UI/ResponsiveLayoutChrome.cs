using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    // The chrome of the redesigned interface (DESIGN.md): wordmark, status bars and readouts, the "show controls"
    // button of focus mode, the token skin of the scene pages, the app shortcuts, and the rail actions.
    public partial class ResponsiveLayout {

        // Status strip under the 2D views (the "Logs" strip of the scene): newest message left, readout right.
        class StatusBar {
            public RectTransform root;
            public TextMeshProUGUI message, readout;
            public int messageVersion = -1;
            public Slider iterations;
            public Toggle parallel;
            public TMP_InputField zoomFieldM, zoomFieldJ;
            public TextMeshProUGUI zoomTextM, zoomTextJ, percentM, percentJ, fps;
            public TextMeshProUGUI pointerM, pointerJ;   // "c = ..." and "z = ...": the point under the pointer
        }

        private RectTransform wordmark;
        private TextMeshProUGUI wordmarkText;
        private string notice = "";
        private float noticeUntil = -1f;
        private YafeButton showControls;
        private readonly Dictionary<RectTransform, StatusBar> statusBars = new Dictionary<RectTransform, StatusBar>();
        private RectTransform chip3D;
        private TextMeshProUGUI chip3DText, fps3D;
        private float nextReadout;
        private OptionSection? pendingReveal;
        private bool skinned;

        // Canvas units per point on this screen (ResponsiveCanvas.Units(1)).
        public float PointUnits { get; private set; } = 1f;

        // Text of the readout of the active page (status bar of the 2D pages, corner chip of the 3D page).
        public string ReadoutText {
            get {
                var root = PageRect(ActivePage);
                if (ActivePage == YafePage.Gpu3D) return chip3DText != null ? chip3DText.text : "";
                return root != null && statusBars.TryGetValue(root, out var bar) && bar.readout != null ? bar.readout.text : "";
            }
        }

        // ---- build ----

        void BuildChrome(Transform parent) {
            // The wordmark is also the way home: it shows the welcome page (the original way stays: the tab of the
            // page shown, clicked again).
            var home = YafeButton.CreateText("Wordmark", parent, "YAFE", style, YafeButton.Kind.Quiet, 18f, GoHome);
            wordmark = (RectTransform)home.transform;
            wordmarkText = home.transform.Find("Label").GetComponent<TextMeshProUGUI>();
            UIFactory.Stretch(wordmarkText.rectTransform, 0f, 0f, 0f, 0f);
            wordmarkText.alignment = TextAlignmentOptions.Center;
            Tooltip.Attach(wordmark.gameObject, "Yet Another Fractal Explorer: home");

            showControls = YafeButton.CreateText("Show Controls Button", parent, "", style, YafeButton.Kind.Secondary, 16f, () => SetFocus(false));
            var label = showControls.transform.Find("Label");
            if (label != null) label.gameObject.SetActive(false);
            var icon = UIFactory.AddIcon((RectTransform)showControls.transform, "eye", UIStyle.TextPrimary, 24f);
            showControls.foreground = icon;
            var edge = UIFactory.CreateRect("Edge", showControls.transform);
            UIFactory.Stretch(edge);
            UIFactory.AddImage(edge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusSmall, 1f), false);
            Tooltip.Attach(showControls.gameObject, "Show the controls", Shortcuts.LabelFor(UiAction.ToggleControls));
            showControls.gameObject.SetActive(false);
        }

        // Token colours, fonts and line icons for the scene pages (their layout code is unchanged).
        void SkinPages() {
            if (skinned) return;
            skinned = true;
            if (pageArea != null) Recolour(pageArea, UIStyle.Ground);
            if (tabBar != null) {
                // Flat Surface: the scene's sprites of the bar and the tabs are partly transparent (a darker strip).
                // The tabs get TabGroupMain's idle colour (Surface) now: it sets it only on the first hover or
                // selection, so the welcome page (no tab selected yet) kept the scene colour.
                Flat(tabBar);
                foreach (Transform tab in tabBar) { Flat(tab); Recolour(tab, UIStyle.Surface); }
                Recolour(tabBar, UIStyle.Surface);
            }
            foreach (var page in new[] { cpuPage, gpuPage }) {
                if (page == null) continue;
                Recolour(page, UIStyle.Ground);
                SkinCards(page);
                statusBars[page] = BuildStatusBar(page);
            }
            if (page3D != null) {
                Recolour(page3D, UIStyle.Ground);
                var fps = page3D.Find("FPS") as RectTransform;
                fps3D = fps != null ? fps.GetComponent<TextMeshProUGUI>() : null;
                if (fps != null) UIFactory.SetHidden(fps.gameObject, true);
                chip3D = UIFactory.CreateRect("Status Readout", page3D);
                UIFactory.AddImage(chip3D, UIStyle.Scrim, style.uiSprite, false);
                chip3DText = UIFactory.CreateText("Text", chip3D, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
                UIFactory.Stretch(chip3DText.rectTransform);
                chip3DText.textWrappingMode = TextWrappingModes.NoWrap;
            }
            if (welcomePage != null) SkinWelcome(welcomePage);
        }

        static void Flat(Transform t) {
            var img = t != null ? t.GetComponent<Image>() : null;
            if (img == null) return;
            img.sprite = null;
            img.type = Image.Type.Simple;
        }

        static void Recolour(Transform t, Color c) {
            var img = t != null ? t.GetComponent<Image>() : null;
            if (img != null) img.color = c;
        }

        void SkinCards(RectTransform page) {
            foreach (var header in new[] { "Complex Number Mandelbrot", "Complex Number Julia" }) {
                var h = page.Find(header);
                if (h == null) continue;
                Recolour(h, UIStyle.Clear);
                SkinTexts(h, UIStyle.TextSecondary);
            }
            foreach (var footer in new[] { "Utilities Mandelbrot", "Utilities Julia" }) {
                var f = page.Find(footer);
                if (f == null) continue;
                SkinTexts(f, UIStyle.TextSecondary);
                foreach (var v in new[] { "Text Inputs/Zoom Value", "Text Inputs/Pan X Value", "Text Inputs/Pan Y Value" }) {
                    var t = f.Find(v);
                    var tmp = t != null ? t.GetComponent<TextMeshProUGUI>() : null;
                    if (tmp != null) tmp.color = UIStyle.TextPrimary;
                }
                IconButton(f.Find("Zoom In"), "zoom-in");
                IconButton(f.Find("Zoom Out"), "zoom-out");
                IconButton(f.Find("Refresh"), "redraw");
                var arrows = f.Find("Movement Arrows");
                if (arrows != null) {
                    DPad(arrows.Find("Up"), "chevron-up");
                    DPad(arrows.Find("Down"), "chevron-down");
                    DPad(arrows.Find("Left"), "chevron-left");
                    DPad(arrows.Find("Right"), "chevron-right");
                }
                // The progress ring repeats the status readout ("Rendering 64 %", "Ready"): hidden, not removed,
                // because the readout reads its percentage.
                foreach (Transform bar in f) {
                    if (!bar.name.StartsWith("Progress Bar")) continue;
                    Recolour(bar.Find("Background"), UIStyle.Raised);
                    Recolour(bar.Find("Bar"), UIStyle.Accent);
                    var pc = bar.Find("Percentage");
                    var tmp = pc != null ? pc.GetComponent<TextMeshProUGUI>() : null;
                    if (tmp != null) { tmp.font = style.bodyFont; tmp.color = UIStyle.TextSecondary; }
                    UIFactory.SetHidden(bar.gameObject, true);
                }
            }
            var fps = page.Find("FPS");
            if (fps != null) UIFactory.SetHidden(fps.gameObject, true);
        }

        // Body font and a colour for the labels, token fields for the text inputs.
        void SkinTexts(Transform root, Color labels) {
            foreach (var field in root.GetComponentsInChildren<TMP_InputField>(true)) SkinInput(field);
            foreach (var t in root.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (t.GetComponentInParent<TMP_InputField>() != null) continue;
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.fontStyle &= ~FontStyles.Bold;
                t.color = labels;
            }
        }

        void SkinInput(TMP_InputField f) {
            UIFactory.SkinInputField(f, style);
        }

        static ColorBlock IconColours() {
            var c = ColorBlock.defaultColorBlock;
            c.normalColor = Color.white;
            c.highlightedColor = new Color(1.3f, 1.3f, 1.3f, 1f);
            c.pressedColor = new Color(0.6f, 1.2f, 1.15f, 1f);
            c.selectedColor = Color.white;
            c.disabledColor = new Color(1f, 1f, 1f, 0.4f);
            c.fadeDuration = 0.08f;
            return c;
        }

        void IconButton(Transform t, string icon) {
            if (t == null) return;
            var img = t.GetComponent<Image>();
            if (img == null) return;
            img.sprite = ProceduralIcons.Get(icon);
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.color = UIStyle.TextSecondary;
            var b = t.GetComponent<Button>();
            if (b != null) {
                b.transition = Selectable.Transition.ColorTint;
                b.colors = IconColours();
                if (b.GetComponent<FocusRing>() == null) b.gameObject.AddComponent<FocusRing>();
            }
        }

        // An arrow of the pan pad: a chevron line icon; the hit area stays the original one.
        void DPad(Transform t, string icon) {
            if (t == null) return;
            IconButton(t, icon);
            foreach (var text in t.GetComponentsInChildren<Text>(true)) text.enabled = false;
        }

        StatusBar BuildStatusBar(RectTransform page) {
            var bar = new StatusBar();
            var logs = page.Find("Logs") as RectTransform;
            if (logs == null) return bar;
            bar.root = logs;
            Recolour(logs, UIStyle.Surface);
            var img = logs.Find("Image Logs");
            if (img != null) UIFactory.SetHidden(img.gameObject, true);
            var text = logs.Find("Text Logs");
            if (text != null) UIFactory.SetHidden(text.gameObject, true);
            bar.message = UIFactory.CreateText("Status Message", logs, "", style, 16f, UIStyle.TextSecondary, TextAlignmentOptions.MidlineLeft);
            bar.message.textWrappingMode = TextWrappingModes.NoWrap;
            bar.message.overflowMode = TextOverflowModes.Ellipsis;
            bar.readout = UIFactory.CreateText("Status Readout", logs, "", style, 16f, UIStyle.TextSecondary, TextAlignmentOptions.MidlineRight);
            bar.readout.textWrappingMode = TextWrappingModes.NoWrap;
            bar.readout.overflowMode = TextOverflowModes.Overflow;
            bar.iterations = Find<Slider>(page, "Max Iterations Slider");
            bar.parallel = Find<Toggle>(page, "Parallel Toggle");
            bar.zoomFieldM = Find<TMP_InputField>(page, "Utilities Mandelbrot/Text Inputs/Zoom Input Field");
            bar.zoomFieldJ = Find<TMP_InputField>(page, "Utilities Julia/Text Inputs/Zoom Input Field");
            bar.zoomTextM = Find<TextMeshProUGUI>(page, "Utilities Mandelbrot/Text Inputs/Zoom Value");
            bar.zoomTextJ = Find<TextMeshProUGUI>(page, "Utilities Julia/Text Inputs/Zoom Value");
            bar.percentM = Find<TextMeshProUGUI>(page, "Utilities Mandelbrot/Progress Bar Mandelbrot/Percentage");
            bar.percentJ = Find<TextMeshProUGUI>(page, "Utilities Julia/Progress Bar Mandelbrot/Percentage");
            bar.fps = Find<TextMeshProUGUI>(page, "FPS");
            bar.pointerM = Find<TextMeshProUGUI>(page, "Complex Number Mandelbrot/Mandelbrot Text");
            bar.pointerJ = Find<TextMeshProUGUI>(page, "Complex Number Julia/Julia Text");
            return bar;
        }

        static T Find<T>(Transform root, string path) where T : Component {
            var t = root.Find(path);
            if (t == null) t = OptionsPanelBindings.FindDeep(root, path);
            return t != null ? t.GetComponent<T>() : null;
        }

        void SkinWelcome(RectTransform page) {
            Recolour(page, UIStyle.Ground);
            foreach (var t in page.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.fontStyle &= ~FontStyles.Bold;
                t.color = UIStyle.TextPrimary;
            }
            var title = page.Find("Welcome Text");
            var titleText = title != null ? title.GetComponent<TextMeshProUGUI>() : null;
            if (titleText != null) {
                if (style.titleFont != null) titleText.font = style.titleFont;
                titleText.characterSpacing = 4f;
            }
            var info = page.Find("Info about App/Info Text");
            var infoText = info != null ? info.GetComponent<TextMeshProUGUI>() : null;
            if (infoText != null) {
                infoText.color = UIStyle.TextSecondary;
                // One line in the scene's composition: the body font is a little wider than the scene's font,
                // and the last word wrapped alone. Phone layouts set their own size and wrap (LayoutWelcome).
                infoText.textWrappingMode = TextWrappingModes.NoWrap;
                infoText.enableAutoSizing = true;
                infoText.fontSizeMax = infoText.fontSize;
                infoText.fontSizeMin = Mathf.Round(infoText.fontSize * 0.75f);
            }
            var infoImg = page.Find("Info about App/Info Image");
            if (infoImg != null) {
                var img = infoImg.GetComponent<Image>();
                img.sprite = ProceduralIcons.Get("info");
                img.preserveAspect = true;
                img.color = UIStyle.Accent;
            }
            // The author and contact links: a person, so it differs from the info mark of the intro line.
            IconButton(page.Find("About Button"), "user");
            var aboutButton = page.Find("About Button");
            if (aboutButton != null) Tooltip.Attach(aboutButton.gameObject, "About YAFE and contact");
            var dialog = page.Find("Dialog Box");
            if (dialog != null) {
                var img = dialog.GetComponent<Image>();
                img.sprite = style.cardSprite;
                img.type = Image.Type.Sliced;
                img.color = UIStyle.Surface;
                foreach (var name in new[] { "About Title", "Contact Title" }) {
                    var t = dialog.Find(name);
                    if (t != null && style.titleFont != null) t.GetComponent<TextMeshProUGUI>().font = style.titleFont;
                }
                var about = dialog.Find("About Text");
                if (about != null) about.GetComponent<TextMeshProUGUI>().color = UIStyle.TextSecondary;
                foreach (var name in new[] { "Github", "LinkedIn" }) {
                    var b = dialog.Find(name);
                    if (b == null) continue;
                    var bImg = b.GetComponent<Image>();
                    if (bImg != null) { bImg.sprite = style.uiSprite; bImg.type = Image.Type.Sliced; bImg.color = UIStyle.Control; }
                    var btn = b.GetComponent<Button>();
                    if (btn != null) btn.colors = IconColours();
                }
            }
            foreach (Transform child in page) {
                if (!child.name.EndsWith("Information")) continue;
                foreach (var part in new[] { "Background", "Connector" }) {
                    var p = child.Find(part);
                    if (p == null) continue;
                    var img = p.GetComponent<Image>();
                    if (img == null) continue;
                    img.color = UIStyle.Surface;
                }
            }
            var tabs = page.Find("Tab Area");
            if (tabs != null) {
                Recolour(tabs, UIStyle.Clear);
                foreach (Transform tab in tabs) {
                    Recolour(tab, UIStyle.Surface);
                    foreach (Transform part in tab) {
                        var tmp = part.GetComponent<TextMeshProUGUI>();
                        if (tmp != null) {
                            if (style.titleFont != null) tmp.font = style.titleFont;
                            tmp.color = UIStyle.TextPrimary;
                            tmp.alignment = TextAlignmentOptions.Center;
                            var rt = tmp.rectTransform;
                            rt.anchorMin = Vector2.zero;
                            rt.anchorMax = Vector2.one;
                            rt.offsetMin = new Vector2(12f, 8f);
                            rt.offsetMax = new Vector2(-12f, -8f);
                            rt.localScale = Vector3.one;
                        } else if (part.GetComponent<Image>() != null) {
                            UIFactory.SetHidden(part.gameObject, true);   // pixel-art icons
                        }
                    }
                }
            }
        }

        // ---- per-frame chrome ----

        // Wordmark (wide screens), and the floating "show controls" button of focus mode.
        void LayoutChrome(Rect safe, Metrics m, ResponsiveCanvas rc) {
            bool fractalPage = ActivePage != YafePage.Welcome;
            float pt = PointUnits;
            bool showWordmark = !(Focus && fractalPage) && WordmarkShown(safe.width);
            if (wordmark != null) {
                wordmark.gameObject.SetActive(showWordmark);
                float w = WordmarkWidth(m);
                float inset = Mathf.Round(UIStyle.Space2 * pt);
                wordmark.anchorMin = new Vector2(0f, 1f);
                wordmark.anchorMax = new Vector2(0f, 1f);
                wordmark.pivot = new Vector2(0f, 1f);
                wordmark.sizeDelta = new Vector2(w - 2f * inset, m.bar - 2f * inset);
                wordmark.anchoredPosition = new Vector2(inset, -inset);
                wordmark.localScale = Vector3.one;
                UIStyle.Type(wordmarkText, style, Mathf.Round(18f * pt), UIStyle.TextPrimary, true);
                wordmarkText.characterSpacing = 12f;
                wordmark.SetAsLastSibling();
            }
            if (showControls != null) {
                bool show = Focus && fractalPage;
                showControls.gameObject.SetActive(show);
                if (show) {
                    float s = Mathf.Max(m.touch, Mathf.Round(40f * pt));
                    float margin = Mathf.Round(UIStyle.Space4 * pt);
                    var rt = (RectTransform)showControls.transform;
                    rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
                    rt.pivot = new Vector2(1f, 0f);
                    rt.sizeDelta = new Vector2(s, s);
                    rt.anchoredPosition = new Vector2(-margin, margin);
                    rt.localScale = Vector3.one;
                    var icon = rt.Find("Icon") as RectTransform;
                    if (icon != null) icon.sizeDelta = new Vector2(s * 0.5f, s * 0.5f);
                    rt.SetAsLastSibling();
                }
            }
        }

        float WordmarkWidth(Metrics m) {
            return Mathf.Round(96f * PointUnits);
        }

        bool WordmarkShown(float width) {
            return width >= 600f * PointUnits;
        }

        // Shows the welcome page (the tab of the page shown, clicked again, does the same).
        public void GoHome() {
            var group = tabBar != null ? tabBar.GetComponent<TabGroupMain>() : null;
            if (group != null && group.selectedTab != null) group.OnTabSelected(group.selectedTab);
        }

        // A short message on pages without a status bar (the 3D page), in the readout chip for a few seconds.
        // Returns false when the page has a status bar (LogsController shows the message there).
        public bool Notify(string message, string legacyColour) {
            if (ActivePage != YafePage.Gpu3D || chip3DText == null) return false;
            notice = message ?? "";
            noticeUntil = Time.unscaledTime + 4f;
            nextReadout = 0f;
            return true;
        }

        void PlaceChip3D(Rect views, Metrics m) {
            if (chip3D == null) return;
            bool show = !Focus;
            chip3D.gameObject.SetActive(show);
            if (!show) return;
            float pt = PointUnits;
            float h = Mathf.Round(28f * pt);
            chip3D.anchorMin = chip3D.anchorMax = Vector2.zero;
            chip3D.pivot = Vector2.zero;
            chip3D.anchoredPosition = new Vector2(views.xMin + m.margin, views.yMin + m.margin);
            chip3D.sizeDelta = new Vector2(Mathf.Max(chip3D.sizeDelta.x, h * 3f), h);
            chip3D.localScale = Vector3.one;
            UIStyle.Type(chip3DText, style, m.logFont, UIStyle.TextPrimary);
            chip3DText.textWrappingMode = TextWrappingModes.NoWrap;
            chip3DText.overflowMode = TextOverflowModes.Overflow;
            nextReadout = 0f;
        }

        void PlaceStatusBar(RectTransform page, Rect r, Metrics m) {
            if (!statusBars.TryGetValue(page, out var bar) || bar.root == null) return;
            float pt = PointUnits;
            float pad = Mathf.Round(UIStyle.Space4 * pt);
            float readoutW = Mathf.Min(r.width * 0.62f, Mathf.Round(420f * pt));
            foreach (var t in new[] { bar.message, bar.readout }) {
                UIStyle.Type(t, style, m.logFont, t.color);
            }
            var mr = bar.message.rectTransform;
            mr.anchorMin = new Vector2(0f, 0f);
            mr.anchorMax = new Vector2(1f, 1f);
            mr.offsetMin = new Vector2(pad, 0f);
            mr.offsetMax = new Vector2(-(readoutW + pad * 1.5f), 0f);
            var rr = bar.readout.rectTransform;
            rr.anchorMin = new Vector2(1f, 0f);
            rr.anchorMax = new Vector2(1f, 1f);
            rr.pivot = new Vector2(1f, 0.5f);
            rr.sizeDelta = new Vector2(readoutW, 0f);
            rr.anchoredPosition = new Vector2(-pad, 0f);
            nextReadout = 0f;
        }

        void UpdateReadouts() {
            if (Time.unscaledTime < nextReadout) return;
            nextReadout = Time.unscaledTime + 0.25f;
            var page = ActivePage;
            if (page == YafePage.Welcome) return;
            if (page == YafePage.Gpu3D) {
                if (chip3DText == null) return;
                if (Time.unscaledTime < noticeUntil) {
                    chip3DText.text = notice;
                } else {
                    float fps3 = StatusText.ParseFps(fps3D != null ? fps3D.text : "");
                    chip3DText.text = StatusText.Fit(new[] { "GPU", fps3 > 0f ? FpsText(fps3) : "" }, new[] { 2, 1 }, null, 0f);
                }
                float pad = Mathf.Round(UIStyle.Space3 * PointUnits);
                float w = Mathf.Ceil(chip3DText.GetPreferredValues(chip3DText.text).x) + 2f * pad;
                chip3D.sizeDelta = new Vector2(Mathf.Max(w, chip3D.sizeDelta.y * 3f), chip3D.sizeDelta.y);
                return;
            }
            var root = PageRect(page);
            if (root == null || !statusBars.TryGetValue(root, out var bar) || bar.readout == null) return;
            if (bar.messageVersion != LogsController.Count) {
                bar.messageVersion = LogsController.Count;
                bar.message.text = StatusText.Message(LogsController.LastMessage);
                var c = UIStyle.LogColour(LogsController.LastColour);
                bar.message.color = c == UIStyle.Accent ? UIStyle.TextSecondary : c;
            }

            bool cpu = page == YafePage.Cpu2D;
            bool julia = false;
            var sw = ViewSwitchFor(page);
            if (sw != null && ViewSwitch.UsesSingleView(Mode)) julia = sw.Choice == ViewChoice.Julia;
            string zoomRaw = cpu ? FieldText(julia ? bar.zoomFieldJ : bar.zoomFieldM) : TextOf(julia ? bar.zoomTextJ : bar.zoomTextM);
            string zoom = StatusText.Zoom(zoomRaw);
            int iterations = bar.iterations != null ? Mathf.RoundToInt(bar.iterations.value) : 0;
            string iters = iterations > 0 ? iterations.ToString(CultureInfo.InvariantCulture) + " iterations" : "";
            string[] parts;
            int[] priority;
            if (cpu) {
                bool parallel = bar.parallel == null || bar.parallel.isOn;
                string backend = StatusText.CpuBackend(parallel, YAFE.Compute.WebWorkerRenderer.IsAvailable ? YAFE.Compute.WebWorkerRenderer.WorkerCount : 0);
                int pm = StatusText.ParsePercent(TextOf(bar.percentM)), pj = StatusText.ParsePercent(TextOf(bar.percentJ));
                int progress = ViewSwitch.UsesSingleView(Mode) ? (julia ? pj : pm) : (pm < 0 ? pj : pj < 0 ? pm : Mathf.Min(pm, pj));
                string state = progress < 0 ? "" : progress >= 100 ? "Ready" : "Rendering " + progress.ToString(CultureInfo.InvariantCulture) + " %";
                parts = new[] { zoom.Length > 0 ? "Zoom " + zoom : "", iters, backend, state };
                priority = new[] { 3, 2, 4, 1 };
            } else {
                float f = StatusText.ParseFps(TextOf(bar.fps));
                parts = new[] { zoom.Length > 0 ? "Zoom " + zoom : "", iters, "GPU", f > 0f ? FpsText(f) : "" };
                priority = new[] { 2, 1, 4, 3 };
            }
            var readout = bar.readout;
            float max = readout.rectTransform.rect.width;
            readout.text = StatusText.Fit(parts, priority, s => readout.GetPreferredValues(s).x, max);

            // The message takes the width the readout leaves. On a narrow bar (a phone) an information message
            // shows only when it has room for a few words; warnings and errors always show.
            float pt = PointUnits, side = Mathf.Round(UIStyle.Space4 * pt);
            float used = Mathf.Ceil(readout.GetPreferredValues(readout.text).x);
            bar.message.rectTransform.offsetMax = new Vector2(-(used + side * 2.5f), 0f);
            float room = bar.root.rect.width - used - side * 3.5f;
            bool important = bar.message.color != UIStyle.TextSecondary;
            bool show = important || room >= Mathf.Round(160f * pt);
            if (bar.message.enabled != show) bar.message.enabled = show;
            HideEmpty(bar.pointerM);
            HideEmpty(bar.pointerJ);
        }

        // A pointer readout ("c = ", "z = ") without a value (no pointer over the view yet) is hidden.
        static void HideEmpty(TextMeshProUGUI t) {
            if (t == null) return;
            bool empty = string.IsNullOrEmpty(t.text) || t.text.TrimEnd().EndsWith("=");
            if (t.enabled == empty) t.enabled = !empty;
        }

        static string FpsText(float fps) {
            return fps.ToString(fps >= 10f ? "0" : "0.0", CultureInfo.InvariantCulture) + " fps";
        }

        static string TextOf(TextMeshProUGUI t) { return t != null ? t.text : ""; }
        static string FieldText(TMP_InputField f) { return f != null ? f.text : ""; }

        // ---- rail actions and shortcuts ----

        // Opens the panel at a section (unfolded, scrolled to the top). Runs after the next layout pass.
        public void RevealSection(OptionSection section) {
            if (ActivePage == YafePage.Welcome) return;
            if (Focus) SetFocus(false);
            if (!DockOpen) SetDockOpen(true);
            pendingReveal = section;
            dirty = true;
        }

        void ApplyPendingReveal() {
            if (!pendingReveal.HasValue || dirty || dock == null) return;
            if (!dock.TryGetPanel(ActivePage, out var panel) || !builtPanels.Contains(ActivePage)) return;
            var s = pendingReveal.Value;
            pendingReveal = null;
            panel.Reveal(s);
        }

        public void OpenBookmarks() {
            var b = BookmarkController.Instance;
            if (b != null) b.OpenList();
        }

        public void CopyLink() {
            var v = ViewLinkController.Instance;
            if (v == null) return;
            // The key press is the user gesture: arm the share and run it at once.
            v.BeginShare();
            v.FinishShare();
        }

        // True while a dialog, overlay or text field has the keyboard: the app shortcuts are off then.
        bool ShortcutsBlocked() {
            if (InputFieldFocused()) return true;
            var b = BookmarkController.Instance;
            if (b != null && (b.OverlayOpen || b.DialogOpen)) return true;
            var p = PaletteEditor.Instance;
            if (p != null && p.IsOpen) return true;
            return false;
        }

        void HandleShortcuts() {
            if (!UnityEngine.Input.anyKeyDown) return;
            bool fractalPage = ActivePage != YafePage.Welcome;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) {
                if (help != null && help.IsOpen) { help.Hide(); return; }
                if (Focus && !ShortcutsBlocked()) { SetFocus(false); return; }
                return;
            }
            if (ShortcutsBlocked()) return;
            // H is the shadow toggle on the 3D page (GPU branch), so there only F1 opens the help.
            bool hKey = ActivePage != YafePage.Gpu3D && UnityEngine.Input.GetKeyDown(KeyCode.H);
            if (hKey || UnityEngine.Input.GetKeyDown(KeyCode.F1)) { ToggleHelp(); return; }
            if (!fractalPage) return;
            foreach (var e in Shortcuts.Table) {
                if (e.handledByViews || !UnityEngine.Input.GetKeyDown(e.key)) continue;
                switch (e.action) {
                    case UiAction.TogglePanel: SetDockOpen(!DockOpen); return;
                    case UiAction.ToggleControls: SetFocus(!Focus); return;
                    case UiAction.CopyLink: CopyLink(); return;
                    case UiAction.Export: RevealSection(OptionSection.Export); return;
                    case UiAction.Colour: RevealSection(OptionSection.Colour); return;
                    case UiAction.Bookmarks: OpenBookmarks(); return;
                }
            }
        }
    }
}
