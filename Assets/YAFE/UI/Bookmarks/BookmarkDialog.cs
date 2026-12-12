using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    // What a bookmark dialog shows and what its buttons do.
    public sealed class BookmarkDialogRequest {
        public string title;
        public string message;                 // optional text under the title
        public bool input;                     // a text field of one line
        public string text;                    // the start text of the field
        public string confirmLabel = "OK";
        public string cancelLabel = "Cancel";  // null: the dialog has one button
        public bool destructive;               // red confirm button; the Enter key does not confirm
        public bool showPicture;               // a square picture above the field (set it with SetPicture)
        public string[] choices;               // optional choice between two texts
        public int choice;
        public Action<int> onChoice;
        public Action<string> onConfirm;       // gets the text of the field ("" without a field)
        public Action onCancel;
    }

    // One dialog for the bookmark list: save (name, picture, view choice), rename, delete and messages.
    // It is a layer over the list; a tap outside the dialog cancels it.
    public class BookmarkDialog : MonoBehaviour, IBookmarkDialogView {
        // Token colours (UIStyle); the names stay for the code that uses them.
        public static readonly Color Danger = UIStyle.Danger;
        static readonly Color DangerHover = UIStyle.DangerHover;
        static readonly Color DangerPressed = UIStyle.DangerPress;
        public static readonly Color TealHover = UIStyle.AccentStrongHover;
        public static readonly Color TealPressed = UIStyle.AccentStrongPress;
        public static readonly Color Well = UIStyle.Ground;
        const float SegmentInset = 3f;

        // After the confirm or cancel action of a dialog ran.
        public event Action Finished;

        // Text entry through a function: (title, current text) gives the new text, or null for "no change".
        // Used on phones in the browser: there the function is the dialog of the browser (window.prompt).
        public Func<string, string, string> Prompt { get; set; }

        public bool IsOpen { get { return request != null; } }
        public BookmarkDialogRequest Request { get { return request; } }
        public string Text { get { return field != null ? field.text : ""; } }
        // The name field takes the keys now.
        public bool FieldFocused { get { return field != null && field.isActiveAndEnabled && field.isFocused; } }
        // The frame in which the dialog closed (the Escape key of that frame is used up).
        public int ClosedFrame { get; private set; } = -1;
        public RectTransform Card { get { return card; } }

        UIStyle style;
        RectTransform root, card, pictureFrame, choiceRoot, promptCatcher;
        TextMeshProUGUI title, message, cancelLabel, confirmLabel;
        RawImage picture;
        Image placeholder;
        readonly Image[] segments = new Image[2];
        readonly TextMeshProUGUI[] segmentLabels = new TextMeshProUGUI[2];
        TMP_InputField field;
        Button cancel, confirm;
        BookmarkDialogRequest request;
        int shownFrame = -1;
        bool focusPending;
        bool proposed;      // the field shows a text of the app, not one the user typed
        bool settingText;
        Vector2 area = new Vector2(1920f, 1200f);
        float font = 24f, touch;
        bool screenKeyboard;

        public static BookmarkDialog Create(Transform parent, UIStyle style) {
            var rt = UIFactory.CreateRect("Dialog", parent);
            UIFactory.Stretch(rt);
            var d = rt.gameObject.AddComponent<BookmarkDialog>();
            d.style = style;
            d.root = rt;
            d.Build();
            rt.gameObject.SetActive(false);
            return d;
        }

        void Build() {
            // The dim layer is a child, not the root: a tap on the card must not reach its button.
            var scrim = UIFactory.CreateRect("Scrim", root);
            UIFactory.Stretch(scrim);
            var scrimImage = UIFactory.AddImage(scrim, UIStyle.Scrim);
            var scrimButton = scrim.gameObject.AddComponent<Button>();
            scrimButton.targetGraphic = scrimImage;
            scrimButton.transition = Selectable.Transition.None;
            NoNavigation(scrimButton);
            scrimButton.onClick.AddListener(Cancel);

            card = UIFactory.CreateRect("Card", root);
            UIFactory.AddImage(card, UIStyle.Surface, style.cardSprite);
            Edge(card, UIStyle.Line, UIStyle.RadiusMedium);

            title = UIFactory.CreateText("Title", card, "", style, 20f, UIStyle.TextPrimary);
            UIStyle.Type(title, style, 20f, UIStyle.TextPrimary, true);
            title.textWrappingMode = TextWrappingModes.NoWrap;

            pictureFrame = UIFactory.CreateRect("Picture Frame", card);
            UIFactory.AddImage(pictureFrame, Well, style.uiSprite, false);
            Edge(pictureFrame, UIStyle.Line, UIStyle.RadiusSmall);
            var pic = UIFactory.CreateRect("Picture", pictureFrame);
            UIFactory.Stretch(pic, 3f, 3f, 3f, 3f);
            picture = pic.gameObject.AddComponent<RawImage>();
            picture.raycastTarget = false;
            var icon = UIFactory.CreateRect("Placeholder", pictureFrame);
            icon.anchorMin = new Vector2(0.25f, 0.25f);
            icon.anchorMax = new Vector2(0.75f, 0.75f);
            icon.offsetMin = icon.offsetMax = Vector2.zero;
            placeholder = UIFactory.AddImage(icon, UIStyle.TextDisabled, BookmarkIcons.Picture(), false);
            placeholder.preserveAspect = true;

            // The view choice: a segmented control like the portrait view switch (selected: AccentStrong).
            choiceRoot = UIFactory.CreateRect("Choice", card);
            UIFactory.AddImage(choiceRoot, Well, style.uiSprite, false);
            for (int i = 0; i < 2; i++) {
                int index = i;
                var seg = UIFactory.CreateRect("Choice " + i, choiceRoot);
                var bg = UIFactory.AddImage(seg, UIStyle.Clear, style.uiSprite);
                var button = seg.gameObject.AddComponent<YafeButton>();
                var label = UIFactory.CreateText("Label", seg, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
                UIFactory.Stretch(label.rectTransform, 6f, 0f, 6f, 0f);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                button.Setup(bg, label, YafeButton.Kind.Quiet, style);
                NoNavigation(button);
                button.onClick.AddListener(() => Choose(index));
                segments[i] = bg;
                segmentLabels[i] = label;
            }

            message = UIFactory.CreateText("Message", card, "", style, 16f, UIStyle.TextSecondary, TextAlignmentOptions.TopLeft);
            message.richText = false;
            message.overflowMode = TextOverflowModes.Truncate;

            BuildField();

            cancel = MakeButton("Cancel", out cancelLabel);
            cancel.onClick.AddListener(Cancel);
            SetColors(cancel, UIStyle.Control, UIStyle.HoverFill, UIStyle.PressFill);
            confirm = MakeButton("Confirm", out confirmLabel);
            confirm.onClick.AddListener(Confirm);
        }

        // A 1-unit outline inside a card or a frame (no shadow).
        static void Edge(RectTransform parent, Color colour, float radius) {
            var edge = UIFactory.CreateRect("Edge", parent);
            UIFactory.Stretch(edge);
            UIFactory.AddImage(edge, colour, Sprites.Outline(radius, 1f), false);
            edge.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        }

        void BuildField() {
            var res = new TMP_DefaultControls.Resources { inputField = style.uiSprite, standard = style.uiSprite, background = style.uiSprite };
            var go = TMP_DefaultControls.CreateInputField(res);
            go.name = "Name Field";
            go.transform.SetParent(card, false);
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = card.gameObject.layer;
            field = go.GetComponent<TMP_InputField>();
            if (style.bodyFont != null) field.fontAsset = style.bodyFont;
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (style.bodyFont != null) t.font = style.bodyFont;
                t.alignment = TextAlignmentOptions.MidlineLeft;
                t.color = UIStyle.TextPrimary;
            }
            var hint = field.placeholder as TextMeshProUGUI;
            if (hint != null) {
                hint.text = "Name";
                hint.color = UIStyle.TextSecondary;
                hint.fontStyle = FontStyles.Normal;
            }
            // A dark field with a Border edge (3:1 on the card), like the fields of the options panel.
            var fieldImage = go.GetComponent<Image>();
            if (fieldImage != null) { fieldImage.sprite = style.uiSprite; fieldImage.type = Image.Type.Sliced; fieldImage.color = UIStyle.Raised; }
            var fieldEdge = UIFactory.CreateRect("Edge", go.transform);
            fieldEdge.SetAsFirstSibling();
            UIFactory.Stretch(fieldEdge);
            UIFactory.AddImage(fieldEdge, UIStyle.Border, Sprites.Outline(UIStyle.RadiusSmall, 1f), false);
            var fc = ColorBlock.defaultColorBlock;
            fc.normalColor = Color.white;
            fc.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            fc.pressedColor = new Color(1.3f, 1.3f, 1.3f, 1f);
            fc.selectedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            fc.disabledColor = new Color(1f, 1f, 1f, 0.45f);
            fc.fadeDuration = 0.08f;
            field.colors = fc;
            field.customCaretColor = true;
            field.caretColor = UIStyle.TextPrimary;
            field.caretWidth = 2;
            field.selectionColor = new Color(UIStyle.Accent.r, UIStyle.Accent.g, UIStyle.Accent.b, 0.35f);
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.characterLimit = BookmarkStore.MaxNameLength;
            field.richText = false;
            // The UI font has ASCII only: each typed character becomes the one the list can show.
            // A control character (a line break in pasted text) is not added.
            field.onValidateInput = (text, index, added) => char.IsControl(added) ? '\0' : BookmarkText.DisplayChar(added);
            field.onSubmit.AddListener(_ => OnFieldSubmit());
            field.onValueChanged.AddListener(_ => { if (!settingText) proposed = false; });
            var nav = field.navigation;
            nav.mode = Navigation.Mode.None;
            field.navigation = nav;

            // Prompt mode: this layer takes the tap, so the field does not get the focus.
            promptCatcher = UIFactory.CreateRect("Prompt Catcher", go.transform);
            UIFactory.Stretch(promptCatcher);
            var catcherImage = UIFactory.AddImage(promptCatcher, new Color(0f, 0f, 0f, 0f));
            var catcher = promptCatcher.gameObject.AddComponent<Button>();
            catcher.targetGraphic = catcherImage;
            catcher.transition = Selectable.Transition.None;
            NoNavigation(catcher);
            catcher.onClick.AddListener(AskText);
        }

        Button MakeButton(string name, out TextMeshProUGUI label) {
            var rt = UIFactory.CreateRect(name, card);
            var bg = UIFactory.AddImage(rt, Color.white, style.uiSprite);
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            NoNavigation(button);
            label = UIFactory.CreateText("Label", rt, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
            UIFactory.Stretch(label.rectTransform, 8f, 0f, 8f, 0f);
            UIStyle.Type(label, style, 16f, UIStyle.TextPrimary, true);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            return button;
        }

        public static void SetColors(Button button, Color normal, Color hover, Color pressed) {
            var c = button.colors;
            c.normalColor = normal;
            c.highlightedColor = hover;
            c.pressedColor = pressed;
            c.selectedColor = normal;
            c.disabledColor = new Color(normal.r, normal.g, normal.b, normal.a * 0.4f);
            c.colorMultiplier = 1f;
            c.fadeDuration = 0.08f;
            button.colors = c;
            Settle(button);
        }

        // Shows the colour of the current state at once. Without this a button with new colours fades to them
        // from the colour it had before (white for a new button): a short flash each time the rows are made.
        public static void Settle(Button button) {
            var c = button.colors;
            float fade = c.fadeDuration;
            c.fadeDuration = 0f;
            button.colors = c;
            c.fadeDuration = fade;
            button.colors = c;
        }

        public static void NoNavigation(Selectable s) {
            var nav = s.navigation;
            nav.mode = Navigation.Mode.None;
            s.navigation = nav;
        }

        // ---- show and hide ----

        // A device that shows its keyboard on the screen: a phone, or a tablet without a mouse.
        // The touch flag of the page (ResponsiveCanvas.IsTouch) is not used for this: in the browser check
        // of the browser build it was also on in headless desktop Chromium, which reports no touch screen.
        // Tests set ResponsiveCanvas.SimulatedTouch for such a device.
        public static bool DeviceHasScreenKeyboard() {
            if (ResponsiveCanvas.SimulatedTouch.HasValue) return ResponsiveCanvas.SimulatedTouch.Value;
            return Application.isMobilePlatform || BookmarkBridge.CoarsePointer;
        }

        public void SetMetrics(Vector2 area, float font, float touch) {
            this.area = area;
            this.font = font;
            this.touch = touch;
            if (IsOpen) Relayout();
        }

        public void Show(BookmarkDialogRequest r) {
            if (r == null) return;
            request = r;
            shownFrame = Time.frameCount;
            root.gameObject.SetActive(true);
            root.SetAsLastSibling();

            title.text = r.title ?? "";
            bool hasMessage = !string.IsNullOrEmpty(r.message);
            message.gameObject.SetActive(hasMessage);
            message.text = hasMessage ? r.message : "";

            bool hasChoice = r.choices != null && r.choices.Length == 2;
            choiceRoot.gameObject.SetActive(hasChoice);
            if (hasChoice) {
                for (int i = 0; i < 2; i++) segmentLabels[i].text = r.choices[i] ?? "";
                RefreshChoice();
            }

            pictureFrame.gameObject.SetActive(r.showPicture);
            SetPicture(null);

            field.gameObject.SetActive(r.input);
            if (r.input) {
                bool prompt = Prompt != null;
                promptCatcher.gameObject.SetActive(prompt);
                field.readOnly = prompt;
                field.SetTextWithoutNotify(r.text ?? "");
                field.onFocusSelectAll = true;
                proposed = true;
            }

            bool hasCancel = r.cancelLabel != null;
            cancel.gameObject.SetActive(hasCancel);
            cancelLabel.text = r.cancelLabel ?? "";
            confirmLabel.text = string.IsNullOrEmpty(r.confirmLabel) ? "OK" : r.confirmLabel;
            if (r.destructive) SetColors(confirm, Danger, DangerHover, DangerPressed);
            else SetColors(confirm, UIStyle.AccentStrong, TealHover, TealPressed);

            Relayout();

            // The button that opened the dialog must not get the Enter or Space key.
            var es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
            // With a keyboard the name field gets the focus (see LateUpdate). A device with a keyboard on
            // the screen shows that keyboard only after a tap on the field.
            screenKeyboard = DeviceHasScreenKeyboard();
            focusPending = r.input && Prompt == null && !screenKeyboard;
        }

        // With a keyboard, the name field has the focus while its dialog is open: at the start, and again
        // after a click on another part of the dialog took the focus away. Keys that go to no text field are
        // shortcuts of the page (H opens the help), so a name must never be typed without the focus.
        // The focus is given at the end of the frame, and only to a dialog that is still open: the field
        // keeps a request for the focus while it is not active, and would take it in a later dialog.
        void LateUpdate() {
            bool first = focusPending;
            focusPending = false;
            if (request == null || !request.input || Prompt != null || screenKeyboard || !field.isActiveAndEnabled) return;
            if (!first) {
                var es = EventSystem.current;
                bool pressing = UnityEngine.Input.GetMouseButton(0) || UnityEngine.Input.GetMouseButton(1)
                                || UnityEngine.Input.GetMouseButton(2) || UnityEngine.Input.touchCount > 0;
                if (es == null || es.currentSelectedGameObject != null || pressing || field.isFocused) return;
            }
            // A text of the app is selected, so the first key replaces it. A text the user typed keeps its
            // caret at the end.
            field.onFocusSelectAll = proposed;
            field.Select();
            field.ActivateInputField();
            if (!proposed) field.MoveTextEnd(false);
        }

        // Closes the dialog without an action.
        public void Hide() {
            if (request == null && !root.gameObject.activeSelf) return;
            request = null;
            focusPending = false;
            ClosedFrame = Time.frameCount;
            if (field != null && field.gameObject.activeInHierarchy && field.isFocused) field.DeactivateInputField();
            picture.texture = null;
            root.gameObject.SetActive(false);
        }

        public void Confirm() {
            var r = request;
            if (r == null) return;
            string text = r.input ? field.text : "";
            Hide();
            try {
                if (r.onConfirm != null) r.onConfirm(text);
            } finally {
                if (Finished != null) Finished();
            }
        }

        public void Cancel() {
            var r = request;
            if (r == null) return;
            Hide();
            try {
                if (r.onCancel != null) r.onCancel();
            } finally {
                if (Finished != null) Finished();
            }
        }

        // The Enter key outside the text field: confirms a dialog that deletes nothing.
        public void SubmitKey() {
            if (request == null || request.destructive || Time.frameCount == shownFrame) return;
            if (request.input && field.isFocused) return; // the field sends its own submit
            Confirm();
        }

        void OnFieldSubmit() {
            // A submit that belongs to the dialog before this one (same frame) is not for this dialog.
            if (request == null || !request.input || Time.frameCount == shownFrame) return;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) { Cancel(); return; }
            Confirm();
        }

        public void SetText(string text) {
            if (request == null || !request.input) return;
            // One line first (a line break is a space), then the characters of the UI font.
            settingText = true;
            try { field.text = BookmarkText.ForDisplay(BookmarkText.Sanitize(text)); }
            finally { settingText = false; }
            proposed = true;
        }

        public void SetPicture(Texture texture) {
            picture.texture = texture;
            picture.enabled = texture != null;
            placeholder.enabled = texture == null;
        }

        public void Choose(int index) {
            if (request == null || request.choices == null || index < 0 || index > 1) return;
            if (request.choice == index) return;
            request.choice = index;
            RefreshChoice();
            if (request.onChoice != null) request.onChoice(index);
        }

        void RefreshChoice() {
            for (int i = 0; i < 2; i++) {
                bool selected = request != null && request.choice == i;
                UIStyle.Type(segmentLabels[i], style, font, segmentLabels[i].color, selected);
                var b = segments[i].GetComponent<YafeButton>();
                if (b != null) {
                    b.kind = selected ? YafeButton.Kind.Primary : YafeButton.Kind.Quiet;
                    b.Repaint();
                }
            }
        }

        void AskText() {
            if (request == null || !request.input || Prompt == null) return;
            string answer = null;
            try { answer = Prompt(request.title ?? "", field.text); }
            catch (Exception e) { Debug.LogWarning("[Bookmarks] text prompt failed: " + e.Message); }
            if (answer != null) SetText(answer);
        }

        // ---- layout ----

        static void Top(RectTransform rt, float x, float y, float w, float h) {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
            rt.localScale = Vector3.one;
        }

        void Relayout() {
            var r = request;
            if (r == null) return;
            const float margin = 16f;
            float pad = Mathf.Max(20f, font * 0.8f);
            float gap = Mathf.Max(12f, font * 0.5f);
            float w = Mathf.Max(240f, Mathf.Min(area.x - 2f * margin, 760f));
            float inner = w - 2f * pad;
            float control = Mathf.Max(touch, font * 2.2f);
            float titleFont = Mathf.Round(font * UIStyle.TypeTitle);
            float titleH = titleFont * 1.5f;
            bool hasMessage = message.gameObject.activeSelf;
            bool hasChoice = choiceRoot.gameObject.activeSelf;

            float messageH = 0f;
            if (hasMessage) {
                message.fontSize = font;
                messageH = Mathf.Ceil(message.GetPreferredValues(message.text, inner, 0f).y) + 2f;
            }
            // The two segments are as high as the other controls; their frame is a little higher.
            float choiceH = control + 2f * SegmentInset;
            float rest = pad + titleH
                         + (hasMessage ? gap + messageH : 0f)
                         + (hasChoice ? gap + choiceH : 0f)
                         + (r.input ? gap + control : 0f)
                         + gap * 1.5f + control + pad;
            float maxH = Mathf.Max(200f, area.y - 2f * margin);
            float side = 0f;
            if (r.showPicture) {
                side = Mathf.Min(Mathf.Clamp(inner * 0.5f, 140f, 320f), maxH - rest - gap);
                if (side < 96f) side = 0f; // no room (a phone on its side): the dialog has no picture
            }
            pictureFrame.gameObject.SetActive(side > 0f);
            float h = Mathf.Min(rest + (side > 0f ? gap + side : 0f), maxH);

            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(w, h);
            // A little above the centre, inside the page.
            float lift = Mathf.Clamp(area.y * 0.06f, 0f, Mathf.Max(0f, (area.y - h) * 0.5f - margin));
            card.anchoredPosition = new Vector2(0f, lift);
            card.localScale = Vector3.one;

            float y = pad;
            Top(title.rectTransform, pad, y, inner, titleH);
            title.fontSize = titleFont;
            y += titleH;
            if (side > 0f) {
                y += gap;
                Top(pictureFrame, (w - side) * 0.5f, y, side, side);
                y += side;
            }
            if (hasChoice) {
                y += gap;
                Top(choiceRoot, pad, y, inner, choiceH);
                float segW = (inner - 2f * SegmentInset) * 0.5f;
                for (int i = 0; i < 2; i++) {
                    Top((RectTransform)segments[i].transform, SegmentInset + i * segW, SegmentInset, segW, control);
                }
                RefreshChoice();
                y += choiceH;
            }
            if (hasMessage) {
                y += gap;
                // The room that is left when the card is at its maximum height.
                float room = h - y - (r.input ? gap + control : 0f) - gap * 1.5f - control - pad;
                Top(message.rectTransform, pad, y, inner, Mathf.Min(messageH, Mathf.Max(font * 1.3f, room)));
                y += Mathf.Min(messageH, Mathf.Max(font * 1.3f, room));
            }
            if (r.input) {
                y += gap;
                Top((RectTransform)field.transform, pad, y, inner, control);
                field.pointSize = font;
                y += control;
            }
            float buttonY = h - pad - control;
            if (cancel.gameObject.activeSelf) {
                float bw = (inner - gap) * 0.5f;
                Top((RectTransform)cancel.transform, pad, buttonY, bw, control);
                Top((RectTransform)confirm.transform, pad + bw + gap, buttonY, bw, control);
            } else {
                float bw = Mathf.Min(inner, Mathf.Max(260f, inner * 0.5f));
                Top((RectTransform)confirm.transform, (w - bw) * 0.5f, buttonY, bw, control);
            }
            foreach (var label in new[] { cancelLabel, confirmLabel }) {
                UIStyle.Type(label, style, font, UIStyle.TextPrimary, true);
                label.overflowMode = TextOverflowModes.Ellipsis;
            }
        }
    }
}
