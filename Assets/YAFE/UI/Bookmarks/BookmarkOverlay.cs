using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // The bookmark list: a card over the page with the tabs "My bookmarks" and "Gallery", and the dialog layer.
    // A row opens its view with one tap or click. Rows of "My bookmarks" also have a rename and a delete button.
    // The controls are at least as high as the touch target of the device; the list scrolls by drag and by wheel.
    public class BookmarkOverlay : MonoBehaviour, IBookmarkSurface {
        public const string RootName = "YAFE Bookmarks Overlay";
        // The pictures of the gallery: Resources/YAFEBookmarks/<place id>.bytes (a JPG file).
        public const string GalleryResources = "YAFEBookmarks/";
        const float TabInset = 3f;

        public enum Tab { Mine = 0, Gallery = 1 }

        public event Action Closed;
        public event Action SaveRequested;
        public event Action<string> OpenRequested, RenameRequested, DeleteRequested, PlaceRequested;

        public RectTransform Root { get { return root; } }
        public BookmarkDialog Dialog { get; private set; }
        public bool IsOpen { get { return root != null && root.gameObject.activeSelf; } }
        // The card with the list is visible (false while only a dialog is open).
        public bool ListOpen { get; private set; }
        public Tab CurrentTab { get; private set; }
        public int RowCount { get { return rows.Count; } }
        // IBookmarkSurface: the list is modal (the page rests while it is open); the controller shows the messages.
        public bool ListIsModal { get { return true; } }
        IBookmarkDialogView IBookmarkSurface.Dialog { get { return Dialog; } }
        public bool ShowToast(string text) { return false; }

        class Row {
            public RectTransform root, frame, rename, delete;
            public LayoutElement layout;
            public RawImage picture;
            public Image placeholder;
            public TextMeshProUGUI name, subtitle;
        }

        class Thumb {
            public string source;
            public Texture2D texture;
        }

        UIStyle style;
        RectTransform root, card, header, tabsRoot, listRoot, content, footer, closeButton;
        GameObject scrim;
        TextMeshProUGUI titleText, emptyText, saveLabel;
        ScrollRect scroll;
        VerticalLayoutGroup contentLayout;
        readonly Image[] tabImages = new Image[2];
        readonly TextMeshProUGUI[] tabLabels = new TextMeshProUGUI[2];
        readonly List<Row> rows = new List<Row>();
        readonly Dictionary<string, Thumb> thumbs = new Dictionary<string, Thumb>();
        readonly Dictionary<string, Texture2D> galleryThumbs = new Dictionary<string, Texture2D>();
        BookmarkStore store;

        public static BookmarkOverlay Create(Transform parent, UIStyle style) {
            var rt = UIFactory.CreateRect(RootName, parent);
            UIFactory.Stretch(rt);
            var o = rt.gameObject.AddComponent<BookmarkOverlay>();
            o.style = style;
            o.root = rt;
            o.Build();
            rt.gameObject.SetActive(false);
            return o;
        }

        void Build() {
            // The dim layer is a child, not the root: a tap on the card must not reach its button.
            var scrimRt = UIFactory.CreateRect("Scrim", root);
            UIFactory.Stretch(scrimRt);
            var scrimImage = UIFactory.AddImage(scrimRt, UIStyle.Scrim);
            var scrimButton = scrimRt.gameObject.AddComponent<Button>();
            scrimButton.targetGraphic = scrimImage;
            scrimButton.transition = Selectable.Transition.None;
            BookmarkDialog.NoNavigation(scrimButton);
            scrimButton.onClick.AddListener(Close);
            scrim = scrimRt.gameObject;

            card = UIFactory.CreateRect("Card", root);
            UIFactory.AddImage(card, UIStyle.Surface, style.cardSprite);
            var edge = UIFactory.CreateRect("Edge", card);
            UIFactory.Stretch(edge);
            UIFactory.AddImage(edge, UIStyle.Line, Sprites.Outline(UIStyle.RadiusMedium, 1f), false);

            header = UIFactory.CreateRect("Header", card);
            titleText = UIFactory.CreateText("Title", header, "Bookmarks", style, 20f, UIStyle.TextPrimary);
            UIStyle.Type(titleText, style, 20f, UIStyle.TextPrimary, true);
            titleText.textWrappingMode = TextWrappingModes.NoWrap;
            var close = UIFactory.CreateIconButton("Close", header, BookmarkIcons.Close(), null, style, Close);
            BookmarkDialog.NoNavigation(close);
            BookmarkDialog.Settle(close);
            Tooltip.Attach(close.gameObject, "Close", Shortcuts.LabelFor(UiAction.Close));
            closeButton = (RectTransform)close.transform;

            tabsRoot = UIFactory.CreateRect("Tabs", card);
            UIFactory.AddImage(tabsRoot, BookmarkDialog.Well, style.uiSprite, false);
            string[] names = { "Mine Tab", "Gallery Tab" };
            for (int i = 0; i < 2; i++) {
                var tab = (Tab)i;
                var seg = UIFactory.CreateRect(names[i], tabsRoot);
                var bg = UIFactory.AddImage(seg, UIStyle.Clear, style.uiSprite);
                var button = seg.gameObject.AddComponent<YafeButton>();
                var label = UIFactory.CreateText("Label", seg, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
                UIFactory.Stretch(label.rectTransform, 6f, 0f, 6f, 0f);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                button.Setup(bg, label, YafeButton.Kind.Quiet, style);
                BookmarkDialog.NoNavigation(button);
                button.onClick.AddListener(() => SelectTab(tab));
                tabImages[i] = bg;
                tabLabels[i] = label;
            }

            listRoot = UIFactory.CreateRect("List", card);
            scroll = listRoot.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;
            var viewport = UIFactory.CreateRect("Viewport", listRoot);
            UIFactory.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            UIFactory.AddImage(viewport, UIStyle.Clear); // a drag between the rows scrolls too
            content = UIFactory.CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            contentLayout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            contentLayout.childControlHeight = true;
            contentLayout.childControlWidth = true;
            contentLayout.childForceExpandHeight = false;
            contentLayout.childForceExpandWidth = true;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;

            emptyText = UIFactory.CreateText("Empty", card, "", style, 16f, UIStyle.TextSecondary, TextAlignmentOptions.Center);

            footer = UIFactory.CreateRect("Footer", card);
            var saveRt = UIFactory.CreateRect("Save This View", footer);
            UIFactory.Stretch(saveRt);
            var saveBg = UIFactory.AddImage(saveRt, Color.white, style.uiSprite);
            var save = saveRt.gameObject.AddComponent<Button>();
            save.targetGraphic = saveBg;
            BookmarkDialog.NoNavigation(save);
            BookmarkDialog.SetColors(save, UIStyle.AccentStrong, BookmarkDialog.TealHover, BookmarkDialog.TealPressed);
            save.onClick.AddListener(() => { if (SaveRequested != null) SaveRequested(); });
            saveLabel = UIFactory.CreateText("Label", saveRt, "Save this view", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.Center);
            UIFactory.Stretch(saveLabel.rectTransform, 8f, 0f, 8f, 0f);
            UIStyle.Type(saveLabel, style, 16f, UIStyle.TextPrimary, true);
            saveLabel.textWrappingMode = TextWrappingModes.NoWrap;

            Dialog = BookmarkDialog.Create(root, style);
            Dialog.Finished += OnDialogFinished;
        }

        void OnDestroy() {
            foreach (var t in thumbs.Values) {
                if (t.texture != null) Destroy(t.texture);
            }
            thumbs.Clear();
            foreach (var t in galleryThumbs.Values) {
                if (t != null) Destroy(t);
            }
            galleryThumbs.Clear();
        }

        // ---- show and hide ----

        public void ShowList(Tab tab, BookmarkStore bookmarks) {
            store = bookmarks;
            root.gameObject.SetActive(true);
            root.SetAsLastSibling();
            ListOpen = true;
            scrim.SetActive(true);
            card.gameObject.SetActive(true);
            CurrentTab = tab;
            Rebuild();
            Layout();
            content.anchoredPosition = Vector2.zero;
        }

        // A dialog over the list, or alone over the page when the list is not open.
        public void ShowDialog(BookmarkDialogRequest request) {
            if (!IsOpen) {
                root.gameObject.SetActive(true);
                root.SetAsLastSibling();
                ListOpen = false;
                scrim.SetActive(false);
                card.gameObject.SetActive(false);
            }
            Layout();
            Dialog.Show(request);
        }

        public void Close() {
            if (!IsOpen) return;
            Dialog.Hide();
            ListOpen = false;
            root.gameObject.SetActive(false);
            if (Closed != null) Closed();
        }

        void OnDialogFinished() {
            if (IsOpen && !ListOpen && !Dialog.IsOpen) Close();
        }

        public void SelectTab(Tab tab) {
            if (!ListOpen) return;
            CurrentTab = tab;
            Rebuild();
            Layout();
            content.anchoredPosition = Vector2.zero;
        }

        // Call after the list of bookmarks changed.
        public void Refresh(BookmarkStore bookmarks) {
            store = bookmarks;
            if (!ListOpen) return;
            Rebuild();
            Layout();
        }

        // ---- rows ----

        void Rebuild() {
            foreach (var r in rows) {
                if (r.root == null) continue;
                // The object stays until the end of the frame: it must not be found or laid out any more.
                r.root.gameObject.name = "(removed row)";
                r.root.gameObject.SetActive(false);
                Destroy(r.root.gameObject);
            }
            rows.Clear();

            int count = store != null ? store.Count : 0;
            tabLabels[(int)Tab.Mine].text = "My bookmarks (" + count + ")";
            tabLabels[(int)Tab.Gallery].text = "Gallery";
            for (int i = 0; i < 2; i++) {
                bool selected = (int)CurrentTab == i;
                UIStyle.Type(tabLabels[i], style, tabLabels[i].fontSize, tabLabels[i].color, selected);
                var b = tabImages[i].GetComponent<YafeButton>();
                if (b != null) {
                    b.kind = selected ? YafeButton.Kind.Primary : YafeButton.Kind.Quiet;
                    b.Repaint();
                }
            }

            if (CurrentTab == Tab.Mine) {
                var keep = new HashSet<string>();
                if (store != null) {
                    for (int i = 0; i < store.Items.Count; i++) {
                        var b = store.Items[i];
                        string id = b.id;
                        keep.Add(id);
                        var row = AddRow("Bookmark Row " + i, true);
                        row.name.text = BookmarkText.ForDisplay(b.name);
                        row.subtitle.text = BookmarkText.Subtitle(BookmarkStore.StateOf(b));
                        SetPicture(row, ThumbFor(b));
                        row.root.GetComponent<Button>().onClick.AddListener(() => { if (OpenRequested != null) OpenRequested(id); });
                        row.rename.GetComponent<Button>().onClick.AddListener(() => { if (RenameRequested != null) RenameRequested(id); });
                        row.delete.GetComponent<Button>().onClick.AddListener(() => { if (DeleteRequested != null) DeleteRequested(id); });
                    }
                }
                DropThumbsExcept(keep);
                emptyText.text = "No bookmarks yet.\nOpen a view you like and save it with the button below.";
                emptyText.gameObject.SetActive(count == 0);
            } else {
                foreach (var place in BookmarkGallery.Places) {
                    string id = place.id;
                    var row = AddRow("Place Row " + id, false);
                    row.name.text = place.name;
                    row.subtitle.text = place.description;
                    SetPicture(row, GalleryThumb(id));
                    row.root.GetComponent<Button>().onClick.AddListener(() => { if (PlaceRequested != null) PlaceRequested(id); });
                }
                emptyText.gameObject.SetActive(false);
            }
        }

        Row AddRow(string name, bool actions) {
            var row = new Row();
            row.root = UIFactory.CreateRect(name, content);
            row.layout = row.root.gameObject.AddComponent<LayoutElement>();
            var bg = UIFactory.AddImage(row.root, Color.white, style.uiSprite);
            var button = row.root.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            BookmarkDialog.NoNavigation(button);
            BookmarkDialog.SetColors(button, UIStyle.Raised, UIStyle.HoverFill, UIStyle.PressFill);

            row.frame = UIFactory.CreateRect("Thumbnail", row.root);
            UIFactory.AddImage(row.frame, BookmarkDialog.Well, style.uiSprite, false);
            var pic = UIFactory.CreateRect("Picture", row.frame);
            UIFactory.Stretch(pic, 2f, 2f, 2f, 2f);
            row.picture = pic.gameObject.AddComponent<RawImage>();
            row.picture.raycastTarget = false;
            var icon = UIFactory.CreateRect("Placeholder", row.frame);
            icon.anchorMin = new Vector2(0.22f, 0.22f);
            icon.anchorMax = new Vector2(0.78f, 0.78f);
            icon.offsetMin = icon.offsetMax = Vector2.zero;
            row.placeholder = UIFactory.AddImage(icon, UIStyle.TextDisabled, BookmarkIcons.Picture(), false);
            row.placeholder.preserveAspect = true;

            row.name = UIFactory.CreateText("Name", row.root, "", style, 16f, UIStyle.TextPrimary, TextAlignmentOptions.BottomLeft);
            row.name.richText = false; // a name is plain text, never tags
            UIStyle.Type(row.name, style, 16f, UIStyle.TextPrimary, true);
            row.subtitle = UIFactory.CreateText("Subtitle", row.root, "", style, 13f, UIStyle.TextSecondary, TextAlignmentOptions.TopLeft);
            row.subtitle.richText = false;

            if (actions) {
                var rename = UIFactory.CreateIconButton("Rename", row.root, BookmarkIcons.Pencil(), null, style, null);
                var delete = UIFactory.CreateIconButton("Delete", row.root, BookmarkIcons.Trash(), null, style, null);
                BookmarkDialog.NoNavigation(rename);
                BookmarkDialog.NoNavigation(delete);
                BookmarkDialog.Settle(rename);
                BookmarkDialog.Settle(delete);
                Tooltip.Attach(rename.gameObject, "Rename");
                Tooltip.Attach(delete.gameObject, "Delete");
                row.rename = (RectTransform)rename.transform;
                row.delete = (RectTransform)delete.transform;
            }
            rows.Add(row);
            return row;
        }

        static void SetPicture(Row row, Texture texture) {
            row.picture.texture = texture;
            row.picture.enabled = texture != null;
            row.placeholder.enabled = texture == null;
        }

        Texture2D ThumbFor(Bookmark b) {
            if (string.IsNullOrEmpty(b.thumb)) return null;
            if (thumbs.TryGetValue(b.id, out var t)) {
                if (t.source == b.thumb) return t.texture;
                if (t.texture != null) Destroy(t.texture);
            }
            t = new Thumb { source = b.thumb, texture = BookmarkThumbnails.Decode(b.thumb) };
            thumbs[b.id] = t;
            return t.texture;
        }

        void DropThumbsExcept(HashSet<string> keep) {
            List<string> gone = null;
            foreach (var kv in thumbs) {
                if (keep.Contains(kv.Key)) continue;
                if (kv.Value.texture != null) Destroy(kv.Value.texture);
                if (gone == null) gone = new List<string>();
                gone.Add(kv.Key);
            }
            if (gone != null) {
                foreach (var id in gone) thumbs.Remove(id);
            }
        }

        Texture2D GalleryThumb(string id) {
            if (galleryThumbs.TryGetValue(id, out var texture)) return texture;
            var asset = Resources.Load<TextAsset>(GalleryResources + id);
            if (asset != null) {
                texture = BookmarkThumbnails.Decode(asset.bytes);
                Resources.UnloadAsset(asset);
            }
            galleryThumbs[id] = texture;
            return texture;
        }

        // ---- layout ----

        static void Top(RectTransform rt, float x, float y, float w, float h) {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
            rt.localScale = Vector3.one;
        }

        // Sizes for the current screen (canvas units). Call when the canvas or the page metrics change.
        public void Layout() {
            var rc = ResponsiveCanvas.Instance;
            if (rc == null || root == null) return;
            var layout = ResponsiveLayout.Instance;
            Vector2 area = SafeAreaFitter.SafeRectUnits(rc).size;
            float font = layout != null && layout.Current.font > 0f ? layout.Current.font : 24f;
            float touch = layout != null && layout.Current.font > 0f ? layout.Current.touch : rc.MinTouchUnits;
            Dialog.SetMetrics(area, font, touch);
            if (!ListOpen) return;

            bool wide = rc.Mode == LayoutMode.Landscape;
            bool tall = rc.Mode == LayoutMode.Portrait;
            float margin = wide ? 32f : 16f;
            float w = Mathf.Max(240f, Mathf.Min(area.x - 2f * margin, 980f));
            float h = Mathf.Max(240f, Mathf.Min(area.y - 2f * margin, 1100f));
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(w, h);
            card.anchoredPosition = Vector2.zero;
            card.localScale = Vector3.one;

            float pad = Mathf.Max(12f, font * 0.6f);
            float inner = w - 2f * pad;
            float headerH = Mathf.Max(touch, font * 2.2f);
            float tabH = Mathf.Max(touch + 2f * TabInset, font * 2.1f);
            float footerH = Mathf.Max(touch, font * 2.2f);
            bool hasFooter = CurrentTab == Tab.Mine;

            float y = pad * 0.5f;
            Top(header, pad, y, inner, headerH);
            y += headerH + pad * 0.5f;
            Top(tabsRoot, pad, y, inner, tabH);
            y += tabH + pad;
            float listH = h - y - pad - (hasFooter ? footerH + pad : 0f);
            Top(listRoot, pad, y, inner, listH);
            Top(emptyText.rectTransform, pad * 2f, y, w - 4f * pad, listH);
            emptyText.fontSize = font;
            footer.gameObject.SetActive(hasFooter);
            if (hasFooter) Top(footer, pad, h - pad - footerH, inner, footerH);
            saveLabel.fontSize = font;

            UIFactory.Stretch(titleText.rectTransform, pad * 0.5f, 0f, headerH + pad, 0f);
            titleText.fontSize = Mathf.Round(font * UIStyle.TypeTitle);
            closeButton.anchorMin = closeButton.anchorMax = new Vector2(1f, 0.5f);
            closeButton.pivot = new Vector2(1f, 0.5f);
            closeButton.sizeDelta = new Vector2(headerH, headerH);
            closeButton.anchoredPosition = Vector2.zero;

            float segW = (inner - 2f * TabInset) * 0.5f;
            for (int i = 0; i < 2; i++) {
                Top((RectTransform)tabImages[i].transform, TabInset + i * segW, TabInset, segW, tabH - 2f * TabInset);
                tabLabels[i].fontSize = font;
                tabLabels[i].overflowMode = TextOverflowModes.Ellipsis;
            }

            int p = Mathf.RoundToInt(pad * 0.25f);
            contentLayout.padding = new RectOffset(0, 0, p, p);
            contentLayout.spacing = Mathf.Round(pad * 0.5f);

            // A row: picture, name (two lines at most) over a smaller line, and the two buttons.
            float nameLine = font * 1.2f;
            float subFont = Mathf.Round(font * UIStyle.TypeSmall);
            float subLine = subFont * 1.25f;
            // The descriptions of the gallery need two lines on a narrow screen.
            int subLines = CurrentTab == Tab.Gallery && tall ? 2 : 1;
            float rowH = Mathf.Max(touch * 1.5f, font * 5f, 100f) + (subLines - 1) * subLine;
            float actionW = Mathf.Max(touch, rowH * 0.5f, 56f);
            foreach (var row in rows) {
                row.layout.minHeight = rowH;
                row.layout.preferredHeight = rowH;
                float side = rowH - pad;
                row.frame.anchorMin = row.frame.anchorMax = new Vector2(0f, 0.5f);
                row.frame.pivot = new Vector2(0f, 0.5f);
                row.frame.sizeDelta = new Vector2(side, side);
                row.frame.anchoredPosition = new Vector2(pad * 0.5f, 0f);

                float right = pad * 0.75f;
                if (row.delete != null) {
                    PlaceAction(row.delete, pad * 0.25f, actionW);
                    PlaceAction(row.rename, pad * 0.25f + actionW, actionW);
                    right = pad * 0.25f + 2f * actionW + pad * 0.5f;
                }
                float left = pad * 0.5f + side + pad * 0.75f;
                // The two texts meet at 'split', so a name of one line and its second line sit at the middle.
                float subBlock = subLines * subLine;
                float split = Mathf.Round(rowH * 0.5f + (subBlock - nameLine) * 0.5f);
                var n = row.name.rectTransform;
                n.anchorMin = Vector2.zero;
                n.anchorMax = Vector2.one;
                n.pivot = new Vector2(0.5f, 0.5f);
                n.offsetMin = new Vector2(left, split);
                n.offsetMax = new Vector2(-right, 0f);
                row.name.fontSize = font;
                var s = row.subtitle.rectTransform;
                s.anchorMin = Vector2.zero;
                s.anchorMax = Vector2.one;
                s.pivot = new Vector2(0.5f, 0.5f);
                s.offsetMin = new Vector2(left, 0f);
                s.offsetMax = new Vector2(-right, -(rowH - split) - 2f);
                row.subtitle.fontSize = subFont;
            }
        }

        static void PlaceAction(RectTransform rt, float fromRight, float width) {
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.sizeDelta = new Vector2(width, 0f);
            rt.anchoredPosition = new Vector2(-fromRight, 0f);
            rt.localScale = Vector3.one;
        }
    }
}
