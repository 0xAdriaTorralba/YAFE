using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The library in UI Toolkit ([43] phase 2b M3, mockup state f): saved views, the gallery of famous places and the
    // palettes. Regular screens show it in the sidebar (LIBRARY: Saved views, Gallery, Palettes, then the list of the
    // selected section); compact screens in the Saved sheet (Saved / Gallery, a grid of two cards per line).
    // The data and the flows stay in BookmarkController (store, save dialog, storage in IndexedDB); this file is its
    // surface (IBookmarkSurface) and draws its dialogs (IBookmarkDialogView) in the shell.
    public partial class ToolkitShell {

        public enum LibrarySection { Saved, Gallery, Palettes }

        public LibrarySection Section { get; private set; } = LibrarySection.Gallery;
        public bool DialogOpen { get { return dialog != null && dialog.IsOpen; } }

        LibrarySurface library;
        DialogView dialog;
        VisualElement sideList, gridHost, savedRow, galleryRow, palettesRow;
        ScrollView libraryGrid;
        TkSegmented libraryTabs;
        int librarySignature = -1;
        bool libraryCompactBuilt;
        static readonly Dictionary<string, Texture2D> placePictures = new Dictionary<string, Texture2D>();
        readonly Dictionary<string, KeyValuePair<string, Texture2D>> savedPictures = new Dictionary<string, KeyValuePair<string, Texture2D>>();

        // ---- build ----

        void BuildLibrary() {
            if (library == null) library = new LibrarySurface(this);   // one surface for the life of the shell (Rebuild)
            dialog = new DialogView(this);
            BookmarkController.ShellSurface = library;
            // The compact sheet: Saved / Gallery tabs in the head, the card grid in the body.
            libraryTabs = new TkSegmented("Tk Library Tabs", new[] { "Saved", "Gallery" }, null, "Tk Library Tab");
            libraryTabs.Changed += i => SelectSection(i == 0 ? LibrarySection.Saved : LibrarySection.Gallery);
            sheetHead.Insert(sheetHead.IndexOf(sheetTitle), libraryTabs);
            Tk.SetShown(libraryTabs, false);
            libraryGrid = new ScrollView(ScrollViewMode.Vertical) { name = "Tk Library Grid" };
            libraryGrid.AddToClassList("tk-scroll");
            libraryGrid.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            libraryGrid.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            libraryGrid.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            gridHost = Tk.Pass("Tk Library Cards", "tk-cards");
            gridHost.RegisterCallback<GeometryChangedEvent>(_ => SizeCards());
            libraryGrid.Add(gridHost);
        }

        void LibraryRows(ScrollView sv) {
            savedRow = LibraryRow("Tk Library Saved", "bookmark", "Saved views", out savedCount, () => SelectSection(LibrarySection.Saved));
            galleryRow = LibraryRow("Tk Library Gallery", "gallery", "Gallery", out var galleryCount, () => SelectSection(LibrarySection.Gallery));
            galleryCount.text = BookmarkGallery.Places.Count.ToString(CultureInfo.InvariantCulture);
            palettesRow = LibraryRow("Tk Library Palettes", "palette", "Palettes", out paletteCount, () => SelectSection(LibrarySection.Palettes));
            sv.Add(savedRow);
            sv.Add(galleryRow);
            sv.Add(palettesRow);
            var gap = Tk.Pass("Gap");
            gap.style.height = 8;
            sv.Add(gap);
            sideList = Tk.Pass("Tk Library List");
            sv.Add(sideList);
        }

        // ---- sections ----

        public void SelectSection(LibrarySection s) {
            Section = s;
            librarySignature = -1;
            layoutKey = "";
        }

        // Opens the library on a section: the sidebar on regular screens, the Saved sheet on compact screens.
        public void OpenLibrary(LibrarySection s) {
            if (s == LibrarySection.Palettes && ShellLayout.IsCompact(Class)) { OpenPaletteEditor(null); return; }
            Section = s;
            librarySignature = -1;
            Immersive = false;
            CloseMenu();
            if (ShellLayout.IsCompact(Class)) {
                Panel = ShellPanel.Library;
                SheetDetent = Detent.Large;
            } else {
                SidebarOpen = true;
            }
            layoutKey = "";
        }

        bool LibraryShown {
            get { return ShellLayout.IsCompact(Class) ? Panel == ShellPanel.Library : SidebarOpen; }
        }

        // The rows of the shown list, for the state of the bookmarks (BookmarkController.DumpState "rows").
        int LibraryRowCount {
            get {
                if (!LibraryShown) return 0;
                switch (Section) {
                    case LibrarySection.Saved: { var b = BookmarkController.Instance; return b != null ? b.Store.Count : 0; }
                    case LibrarySection.Gallery: return BookmarkGallery.Places.Count;
                    default: return PaletteCount(Page);
                }
            }
        }

        // A number that changes when the shown list must be built again.
        int LibrarySignature(bool compact) {
            unchecked {
                int h = (int)Section * 31 + (compact ? 7 : 3) + (Touch ? 11 : 0);
                if (Section == LibrarySection.Gallery) {
                    h = h * 31 + (CurrentPlaceId ?? "-").GetHashCode();
                } else if (Section == LibrarySection.Saved) {
                    var b = BookmarkController.Instance;
                    if (b != null) foreach (var x in b.Store.Items) h = h * 31 + (x.id + "|" + x.name + "|" + (x.thumb ?? "").Length).GetHashCode();
                } else if (Section == LibrarySection.Palettes) {
                    var p = PaletteStore.Instance;
                    if (p != null) for (int i = 0; i < p.Count; i++) h = h * 31 + (p.NameAt(i) + p.Get(i).Count).GetHashCode();
                    h = h * 31 + (int)Page;
                    h = h * 31 + (PaletteRuntime.ColormapOf(Page) ?? "").GetHashCode();   // the mark of the colormap in use
                }
                return h;
            }
        }

        void UpdateLibrary() {
            bool compact = ShellLayout.IsCompact(Class);
            if (!LibraryShown) return;
            if (Section == LibrarySection.Gallery) CurrentPlaceId = FindCurrentPlace();
            if (compact && Section == LibrarySection.Palettes) Section = LibrarySection.Saved;
            int sig = LibrarySignature(compact);
            if (sig == librarySignature && libraryCompactBuilt == compact) return;
            librarySignature = sig;
            libraryCompactBuilt = compact;
            if (compact) BuildGrid(); else BuildSideList();
        }

        // ---- regular: the sidebar list ----

        void BuildSideList() {
            sideList.Clear();
            Tk.SetOn(savedRow, false);
            savedRow.EnableInClassList("tk-sel", Section == LibrarySection.Saved);
            galleryRow.EnableInClassList("tk-sel", Section == LibrarySection.Gallery);
            palettesRow.EnableInClassList("tk-sel", Section == LibrarySection.Palettes);
            switch (Section) {
                case LibrarySection.Saved: {
                    var save = Tk.Button("Tk Library Save", "Save this view", SaveView);
                    save.Insert(0, ToolkitIcons.Icon("bookmarkplus", "tk-s20"));
                    save.AddToClassList("tk-btn-wide");
                    sideList.Add(save);
                    var b = BookmarkController.Instance;
                    if (b == null || b.Store.Count == 0) { sideList.Add(Tk.Text(Loc.T("No saved views yet. Save the view you see to come back to it later."), "tk-empty")); break; }
                    foreach (var x in b.Store.Items) sideList.Add(SavedRow(x));
                    break;
                }
                case LibrarySection.Gallery:
                    foreach (var place in BookmarkGallery.Places) sideList.Add(PlaceRow(place));
                    break;
                case LibrarySection.Palettes: {
                    var create = Tk.Button("Tk Library New Palette", "New palette", () => OpenPaletteEditor("", true));
                    create.Insert(0, ToolkitIcons.Icon("plus", "tk-s20"));
                    create.AddToClassList("tk-btn-wide");
                    sideList.Add(create);
                    // Decision 4 of M4: the built-in colour modes of the page, then the saved palettes. The row of the
                    // colormap in use is marked; a tap on a built-in row uses it on the page.
                    string inUse = PaletteRuntime.ColormapOf(Page);
                    var builtIn = BuiltInPalettes(Page);
                    if (builtIn.Count > 0) {
                        sideList.Add(Tk.Text(Loc.T("Built-in").ToUpperInvariant(), "tk-cap", "tk-libcap"));
                        for (int i = 0; i < builtIn.Count; i++) sideList.Add(BuiltInPaletteRow(builtIn[i], i, builtIn[i] == inUse));
                    }
                    sideList.Add(Tk.Text(Loc.T("Saved").ToUpperInvariant(), "tk-cap", "tk-libcap"));
                    var store = PaletteStore.Instance;
                    if (store == null || store.Count == 0) { sideList.Add(Tk.Text(Loc.T("No saved palettes yet. Make a new one, or import a file."), "tk-empty")); break; }
                    for (int i = 0; i < store.Count; i++) {
                        var row = PaletteRow(store, i);
                        row.EnableInClassList("tk-sel", store.NameAt(i) == inUse);
                        sideList.Add(row);
                    }
                    break;
                }
            }
        }

        VisualElement SavedRow(Bookmark x) {
            string id = x.id;
            var r = Tk.El("Tk Saved " + id, "tk-place");
            r.Add(Picture(SavedPicture(x), 56f));
            var texts = Tk.Pass("Texts", "tk-texts");
            texts.Add(Tk.Text(BookmarkText.ForDisplay(x.name), "tk-nm"));
            texts.Add(Tk.Text(BookmarkText.Subtitle(BookmarkStore.StateOf(x)), "tk-ds"));
            r.Add(texts);
            VisualElement more = null;
            more = Tk.IconButton("Tk Saved More " + id, "more", "More", () => SavedMenu(id, more));
            r.Add(more);
            Tk.OnClick(r, () => { var b = BookmarkController.Instance; if (b != null) b.OpenBookmark(id); });
            return r;
        }

        void SavedMenu(string id, VisualElement anchor) {
            OpenMenu(anchor, new[] { "Open", "Rename", "Delete" }, -1, i => {
                var b = BookmarkController.Instance;
                if (b == null) return;
                if (i == 0) b.OpenBookmark(id);
                else if (i == 1) b.RenameBookmark(id);
                else b.DeleteBookmark(id);
            });
        }

        VisualElement PlaceRow(GalleryPlace place) {
            var r = Tk.El("Tk Place " + place.id, "tk-place");
            r.Add(Picture(PlacePicture(place.id), 56f));
            var texts = Tk.Pass("Texts", "tk-texts");
            texts.Add(Tk.Text(Loc.T(place.name), "tk-nm"));
            MarkHere(r, texts, place.id);
            texts.Add(Tk.Text(Loc.T(place.description), "tk-ds"));
            r.Add(texts);
            string id = place.id;
            Tk.OnClick(r, () => { var b = BookmarkController.Instance; if (b != null) b.OpenGalleryPlace(id); });
            return r;
        }

        VisualElement PaletteRow(PaletteStore store, int index) {
            string name = store.NameAt(index);
            var r = Tk.El("Tk Palette Row " + index.ToString(CultureInfo.InvariantCulture), "tk-place", "tk-prow");
            var bar = Tk.Pass("Gradient", "tk-pbar");
            bar.style.backgroundImage = new StyleBackground(GradientTexture(store.Get(index).BuildLut(), "tk-prow-" + index));
            r.Add(bar);
            var texts = Tk.Pass("Texts", "tk-texts");
            texts.Add(Tk.Text(name, "tk-nm"));
            texts.Add(Tk.Text(Loc.T("{0} colour stops", store.Get(index).Count), "tk-ds"));
            r.Add(texts);
            Tk.OnClick(r, () => OpenPaletteEditor(name));
            return r;
        }

        // The built-in colour modes of a page (the GPU colour modes, the CPU colormaps); none on the 3D page.
        static List<string> BuiltInPalettes(YafePage page) {
            var list = new List<string>();
            if (page == YafePage.Gpu2D) foreach (var m in YAFE.GPU.FractalCatalog.ColorModes2D) list.Add(m.DisplayName);
            else if (page == YafePage.Cpu2D) list.AddRange(YAFE.Compute.Colormaps.Names);
            list.Sort((a, b) => { int r = Swatches.ColourModeRank(a).CompareTo(Swatches.ColourModeRank(b)); return r != 0 ? r : string.CompareOrdinal(a, b); });
            return list;
        }

        // The Palettes count of the sidebar: built-in colour modes of the page + saved palettes.
        static int PaletteCount(YafePage page) {
            var store = PaletteStore.Instance;
            return BuiltInPalettes(page).Count + (store != null ? store.Count : 0);
        }

        VisualElement BuiltInPaletteRow(string name, int index, bool inUse) {
            var r = Tk.El("Tk Builtin Palette " + index.ToString(CultureInfo.InvariantCulture), "tk-place", "tk-prow");
            var bar = Tk.Pass("Gradient", "tk-pbar");
            var tex = Swatches.ColourMode(name);
            if (tex != null) bar.style.backgroundImage = new StyleBackground(tex as Texture2D);
            r.Add(bar);
            var texts = Tk.Pass("Texts", "tk-texts");
            texts.Add(Tk.Text(Swatches.ShownName(name), "tk-nm"));
            texts.Add(Tk.Text(Loc.T(inUse ? "In use on this page" : "Built-in colour mode"), "tk-ds"));
            r.Add(texts);
            r.EnableInClassList("tk-sel", inUse);
            var page = Page;
            Tk.OnClick(r, () => {
                if (!PaletteRuntime.UseOnPage(page, name)) return;
                // No change event comes when the page shows this colormap already (a link selected it).
                RememberSettings.RememberColormap(page, name);
                ShellHaptics.Selection();
                librarySignature = -1;
            });
            return r;
        }

        static VisualElement Picture(Texture2D tex, float size) {
            var img = Tk.Pass("Picture", "tk-thumb");
            img.style.width = size;
            img.style.height = size;
            if (tex != null) img.style.backgroundImage = new StyleBackground(tex);
            return img;
        }

        // The picture of a place (Resources/YAFEBookmarks/<id>.bytes, a JPG file).
        static Texture2D PlacePicture(string id) {
            if (placePictures.TryGetValue(id, out var t) && t != null) return t;
            var asset = Resources.Load<TextAsset>(BookmarkResources.Gallery + id);
            t = asset != null ? BookmarkThumbnails.Decode(asset.bytes) : null;
            if (t != null) placePictures[id] = t;
            return t;
        }

        Texture2D SavedPicture(Bookmark b) {
            if (string.IsNullOrEmpty(b.thumb)) return null;
            if (savedPictures.TryGetValue(b.id, out var kv) && kv.Key == b.thumb && kv.Value != null) return kv.Value;
            if (savedPictures.TryGetValue(b.id, out kv) && kv.Value != null) Destroy(kv.Value);
            var t = BookmarkThumbnails.Decode(b.thumb);
            savedPictures[b.id] = new KeyValuePair<string, Texture2D>(b.thumb, t);
            return t;
        }

        // ---- the current place (M4) ----

        // The id of the gallery place the view shows now, or null (CurrentPlace). Updated while the gallery is shown.
        public string CurrentPlaceId { get; private set; }
        static List<PlaceWindow> placeWindows;

        void MarkHere(VisualElement item, VisualElement texts, string id) {
            if (id != CurrentPlaceId) return;
            item.AddToClassList("tk-sel");
            var here = Tk.Text(Loc.T("You are here"), "tk-here");
            here.name = "Tk Place Here";
            texts.Add(here);
        }

        string FindCurrentPlace() {
            var page = Page;
            if (page != YafePage.Cpu2D && page != YafePage.Gpu2D) return null;
            var s = ViewLinkController.Read();
            if (s == null) return null;
            if (placeWindows == null) {
                placeWindows = new List<PlaceWindow>();
                foreach (var p in BookmarkGallery.Places)
                    placeWindows.Add(new PlaceWindow { id = p.id, julia = p.julia, is3D = p.is3D, x = p.x, y = p.y, half = p.half, cr = p.cr, ci = p.ci });
            }
            // The zoom value of the GPU page is two times the half size of the window (BookmarkGallery.ZoomValue).
            double k = page == YafePage.Gpu2D ? 0.5 : 1.0;
            var m = new ViewWindow2D { shown = s.mx.HasValue && s.my.HasValue && s.mz.HasValue, x = s.mx ?? 0.0, y = s.my ?? 0.0, half = (s.mz ?? 0.0) * k };
            var j = new ViewWindow2D { shown = s.jx.HasValue && s.jy.HasValue && s.jz.HasValue, x = s.jx ?? 0.0, y = s.jy ?? 0.0, half = (s.jz ?? 0.0) * k };
            int i = CurrentPlace.Find(placeWindows, m, j, s.cr ?? double.NaN, s.ci ?? double.NaN);
            return i >= 0 ? placeWindows[i].id : null;
        }

        // ---- compact: the card grid of the Saved sheet ----

        void BuildGrid() {
            gridHost.Clear();
            libraryTabs.Select(Section == LibrarySection.Gallery ? 1 : 0, false);
            if (Section == LibrarySection.Saved) {
                var save = Tk.Button("Tk Library Save", "Save this view", SaveView, true);
                save.Insert(0, ToolkitIcons.Icon("bookmarkplus", "tk-s20"));
                save.AddToClassList("tk-btn-wide");
                save.style.marginBottom = 12;
                gridHost.Add(save);
                var b = BookmarkController.Instance;
                if (b == null || b.Store.Count == 0) {
                    gridHost.Add(Tk.Text(Loc.T("No saved views yet. Save the view you see to come back to it later."), "tk-empty"));
                } else {
                    foreach (var x in b.Store.Items) gridHost.Add(SavedCard(x));
                }
            } else {
                foreach (var place in BookmarkGallery.Places) gridHost.Add(PlaceCard(place));
            }
            SizeCards();
            libraryGrid.scrollOffset = Vector2.zero;
        }

        VisualElement SavedCard(Bookmark x) {
            string id = x.id;
            var c = Tk.El("Tk Saved " + id, "tk-card");
            var pic = Tk.Pass("Picture", "tk-thumb", "tk-cardpic");
            var tex = SavedPicture(x);
            if (tex != null) pic.style.backgroundImage = new StyleBackground(tex);
            c.Add(pic);
            var line = Tk.Pass("Line", "tk-cardline");
            var texts = Tk.Pass("Texts", "tk-texts");
            texts.Add(Tk.Text(BookmarkText.ForDisplay(x.name), "tk-nm"));
            texts.Add(Tk.Text(BookmarkText.Subtitle(BookmarkStore.StateOf(x)), "tk-ds"));
            line.Add(texts);
            VisualElement more = null;
            more = Tk.IconButton("Tk Saved More " + id, "more", "More", () => SavedMenu(id, more));
            line.Add(more);
            c.Add(line);
            Tk.OnClick(c, () => { var b = BookmarkController.Instance; if (b != null) b.OpenBookmark(id); });
            return c;
        }

        VisualElement PlaceCard(GalleryPlace place) {
            var c = Tk.El("Tk Place " + place.id, "tk-card");
            var pic = Tk.Pass("Picture", "tk-thumb", "tk-cardpic");
            var tex = PlacePicture(place.id);
            if (tex != null) pic.style.backgroundImage = new StyleBackground(tex);
            c.Add(pic);
            c.Add(Tk.Text(Loc.T(place.name), "tk-nm"));
            MarkHere(c, c, place.id);
            c.Add(Tk.Text(Loc.T(place.description), "tk-ds"));
            string id = place.id;
            Tk.OnClick(c, () => { var b = BookmarkController.Instance; if (b != null) b.OpenGalleryPlace(id); });
            return c;
        }

        // Two cards per line with a 12 pt gap; the pictures are square.
        void SizeCards() {
            float w = gridHost.resolvedStyle.width;
            if (float.IsNaN(w) || w < 40f) return;
            float cw = Mathf.Floor((w - 12f) * 0.5f);
            int k = 0;
            foreach (var c in gridHost.Children()) {
                if (!c.ClassListContains("tk-card")) continue;
                if (!Mathf.Approximately(c.style.width.value.value, cw)) c.style.width = cw;
                c.style.marginRight = k % 2 == 0 ? 12f : 0f;
                var pic = c.Q("Picture");
                if (pic != null && !Mathf.Approximately(pic.style.height.value.value, cw)) pic.style.height = cw;
                k++;
            }
        }

        void LayoutLibraryCompact(bool on, float sab) {
            Tk.SetShown(libraryTabs, on);
            if (!on) {
                if (libraryGrid.parent != null) libraryGrid.RemoveFromHierarchy();
                return;
            }
            if (libraryGrid.parent != sheetBody) sheetBody.Add(libraryGrid);
            libraryGrid.contentContainer.style.paddingBottom = sab + 8f;
            UpdateLibrary();
        }

        static Texture2D GradientTexture(Color32[] lut, string name) {
            var tex = new Texture2D(lut.Length, 1, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(lut);
            tex.Apply(false, true);
            return tex;
        }

        // ---- the bookmark surface (BookmarkController draws here while the shell is on) ----

        sealed class LibrarySurface : IBookmarkSurface {
            readonly ToolkitShell shell;
            public LibrarySurface(ToolkitShell shell) { this.shell = shell; }

            // Only a dialog holds the input: the library is a panel beside the fractal.
            public bool IsOpen { get { return shell != null && shell.dialog.IsOpen; } }
            public bool ListOpen { get { return shell != null && shell.LibraryShown && shell.Section != LibrarySection.Palettes; } }
            public bool ListIsModal { get { return false; } }
            public BookmarkTab CurrentTab { get { return shell != null && shell.Section == LibrarySection.Gallery ? BookmarkTab.Gallery : BookmarkTab.Mine; } }
            public int RowCount { get { return shell != null ? shell.LibraryRowCount : 0; } }
            public IBookmarkDialogView Dialog { get { return shell.dialog; } }
            public event Action Closed;

            public void ShowList(BookmarkTab tab, BookmarkStore store) {
                shell.OpenLibrary(tab == BookmarkTab.Gallery ? LibrarySection.Gallery : LibrarySection.Saved);
            }

            public void ShowDialog(BookmarkDialogRequest request) { shell.dialog.Show(request); }

            // Closes the dialog and the Saved sheet of a compact screen. The sidebar stays (it is a panel the user
            // opened; a place opens beside it).
            public void Close() {
                shell.dialog.Hide();
                if (shell.Panel == ShellPanel.Library) shell.ClosePanel();
                NotifyClosed();
            }

            public void Refresh(BookmarkStore store) { shell.librarySignature = -1; shell.layoutKey = ""; }
            public void Layout() { }
            public bool ShowToast(string text) { shell.ShowToast(text); return true; }
            public void NotifyClosed() { Closed?.Invoke(); }
        }

        // ---- dialogs: save (name, picture, Mandelbrot or Julia), rename, delete, messages ----

        sealed class DialogView : IBookmarkDialogView {
            readonly ToolkitShell shell;
            readonly VisualElement scrim, card, picture, fieldBox, promptCatcher, buttons;
            readonly Label title, message, cancelLabel, confirmLabel;
            readonly TextField field;
            readonly TkSegmented choice;
            readonly VisualElement cancel, confirm;
            BookmarkDialogRequest request;
            int shownFrame = -1;
            bool focusPending;

            public Func<string, string, string> Prompt { get; set; }
            public bool IsOpen { get { return request != null; } }
            public BookmarkDialogRequest Request { get { return request; } }
            public string Text { get { return field.text ?? ""; } }
            public bool FieldFocused { get { return IsOpen && field.focusController != null && field.focusController.focusedElement == field; } }
            public int ClosedFrame { get; private set; } = -1;

            public DialogView(ToolkitShell shell) {
                this.shell = shell;
                scrim = Tk.El("Tk Dialog Scrim", "tk-dscrim");
                // A press on the dim area does nothing (as the uGUI dialog): only the buttons close a dialog.
                scrim.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
                card = Tk.El("Tk Dialog", "tk-dialog");
                // With a keyboard the name field keeps the keys: a click on another part of the card (the view choice,
                // the picture) gives the focus back to the field, so typed letters never reach the page shortcuts.
                card.RegisterCallback<PointerUpEvent>(e => {
                    var target = e.target as VisualElement;
                    if (target != null && (target == field || field.Contains(target))) return;
                    Refocus();
                }, TrickleDown.TrickleDown);
                title = Tk.Text("", "tk-dtitle");
                card.Add(title);
                message = Tk.Text("", "tk-dmsg");
                card.Add(message);
                picture = Tk.Pass("Tk Dialog Picture", "tk-thumb", "tk-dpic");
                card.Add(picture);
                choice = new TkSegmented("Tk Dialog Choice", new[] { "Mandelbrot", "Julia" }, null, "Tk Dialog Choice");
                choice.AddToClassList("tk-dchoice");
                choice.Changed += i => Choose(i);
                card.Add(choice);
                fieldBox = Tk.Pass("Tk Dialog Field Box", "tk-field", "tk-dfield");
                field = new TextField { name = "Tk Dialog Field", maxLength = 64 };
                field.AddToClassList("tk-vfield");
                field.AddToClassList("tk-left");
                field.selectAllOnFocus = true;
                field.RegisterCallback<KeyDownEvent>(e => {
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { SubmitKey(); e.StopPropagation(); }
                    else if (e.keyCode == KeyCode.Escape) { Cancel(); e.StopPropagation(); }
                }, TrickleDown.TrickleDown);
                fieldBox.Add(field);
                // Prompt mode (phones in the browser): a tap asks with the browser dialog; the field never takes the focus.
                promptCatcher = Tk.El("Tk Dialog Prompt", "tk-catcher");
                Tk.OnClick(promptCatcher, AskText);
                fieldBox.Add(promptCatcher);
                card.Add(fieldBox);
                buttons = Tk.Pass("Buttons", "tk-dbuttons");
                cancel = Tk.Button("Tk Dialog Cancel", "Cancel", Cancel);
                cancelLabel = cancel.Q<Label>();
                confirm = Tk.Button("Tk Dialog Confirm", "OK", Confirm, true);
                confirmLabel = confirm.Q<Label>();
                cancel.style.flexGrow = 1; cancel.style.flexBasis = 0;
                confirm.style.flexGrow = 1; confirm.style.flexBasis = 0;
                confirm.style.marginLeft = 8;
                buttons.Add(cancel);
                buttons.Add(confirm);
                card.Add(buttons);
                scrim.Add(card);
                shell.overlayLayer.Add(scrim);
                Tk.SetShown(scrim, false);
                scrim.schedule.Execute(Tick).Every(50);
            }

            public void Show(BookmarkDialogRequest r) {
                if (r == null) return;
                shell.CloseMenu();
                request = r;
                shownFrame = Time.frameCount;
                title.text = r.title ?? "";
                bool hasMessage = !string.IsNullOrEmpty(r.message);
                Tk.SetShown(message, hasMessage);
                message.text = hasMessage ? r.message : "";
                bool hasChoice = r.choices != null && r.choices.Length == 2;
                Tk.SetShown(choice, hasChoice);
                if (hasChoice) {
                    choice.SetLabel(0, r.choices[0] ?? "");
                    choice.SetLabel(1, r.choices[1] ?? "");
                    choice.Select(r.choice, false);
                }
                Tk.SetShown(picture, r.showPicture);
                SetPicture(null);
                Tk.SetShown(fieldBox, r.input);
                bool prompt = Prompt != null;
                Tk.SetShown(promptCatcher, r.input && prompt);
                field.isReadOnly = prompt;
                field.focusable = !prompt;
                field.SetValueWithoutNotify(r.input ? BookmarkText.ForDisplay(r.text ?? "") : "");
                Tk.SetShown(cancel, r.cancelLabel != null);
                cancelLabel.text = r.cancelLabel ?? "";
                confirmLabel.text = string.IsNullOrEmpty(r.confirmLabel) ? Loc.T("OK") : r.confirmLabel;
                confirm.EnableInClassList("tk-danger", r.destructive);
                confirm.EnableInClassList("tk-primary", !r.destructive);
                Tk.SetShown(scrim, true);
                scrim.BringToFront();
                Place();
                // With a keyboard the name field takes the focus (the first key replaces the proposed name). A device with
                // a keyboard on the screen or the browser prompt does not.
                focusPending = r.input && !prompt && !BookmarkResources.DeviceHasScreenKeyboard();
                if (focusPending) field.schedule.Execute(FocusField);
                Debug.Log("[Toolkit] dialog " + title.text);
            }

            bool KeyboardMode { get { return request != null && request.input && Prompt == null && !BookmarkResources.DeviceHasScreenKeyboard(); } }

            void Refocus() {
                if (!KeyboardMode || shell.KeyboardFocus) return;
                focusPending = true;
                field.schedule.Execute(FocusField).StartingIn(30);
            }

            void FocusField() {
                if (!focusPending || request == null) return;
                focusPending = false;
                field.Focus();
                field.SelectAll();
            }

            // The card in the middle of the safe area (over the keyboard on phones: the upper third).
            void Place() {
                Rect s = shell.SafePt;
                float w = Mathf.Min(shell.Touch ? 360f : 380f, s.width - 32f);
                card.style.width = w;
                card.style.left = s.xMin + (s.width - w) * 0.5f;
                bool compact = ShellLayout.IsCompact(shell.Class);
                card.style.top = compact ? s.yMin + Mathf.Min(64f, s.height * 0.08f) : s.yMin + s.height * 0.18f;
                picture.style.width = picture.style.height = compact ? 96f : 120f;
            }

            void Tick() {
                if (request == null) return;
                Place();
            }

            // Closes without an action.
            public void Hide() {
                if (request == null) return;
                request = null;
                focusPending = false;
                ClosedFrame = Time.frameCount;
                if (field.focusController != null && field.focusController.focusedElement == field) field.Blur();
                SetPicture(null);
                Tk.SetShown(scrim, false);
            }

            public void Confirm() {
                var r = request;
                if (r == null) return;
                string text = r.input ? Text : "";
                Hide();
                try {
                    r.onConfirm?.Invoke(text);
                } finally {
                    Finished();
                }
            }

            public void Cancel() {
                var r = request;
                if (r == null) return;
                Hide();
                try {
                    r.onCancel?.Invoke();
                } finally {
                    Finished();
                }
            }

            // After the action: the surface no longer holds the input unless the action opened another dialog.
            void Finished() {
                if (!IsOpen) shell.library.NotifyClosed();
            }

            public void SubmitKey() {
                if (request == null || Time.frameCount == shownFrame) return;
                // Return on a button with the keyboard focus presses that button, also in a dialog that deletes.
                if (shell.focused != null && !(shell.focused is TextField) && card.Contains(shell.focused)) { shell.FocusPress(); return; }
                if (request.destructive) return;
                Confirm();
            }

            public void SetText(string text) {
                if (request == null || !request.input) return;
                field.SetValueWithoutNotify(BookmarkText.ForDisplay(BookmarkText.Sanitize(text)));
            }

            public void SetPicture(Texture texture) {
                var t = texture as Texture2D;
                picture.style.backgroundImage = t != null ? new StyleBackground(t) : new StyleBackground(StyleKeyword.None);
                picture.EnableInClassList("tk-pic-empty", t == null);
            }

            public void Choose(int index) {
                if (request == null || request.choices == null || index < 0 || index > 1) return;
                choice.Select(index, false);
                if (request.choice == index) return;
                request.choice = index;
                request.onChoice?.Invoke(index);
                Refocus();
            }

            void AskText() {
                if (request == null || !request.input || Prompt == null) return;
                string answer = null;
                try { answer = Prompt(request.title ?? "", Text); }
                catch (Exception e) { Debug.LogWarning("[Toolkit] text prompt failed: " + e.Message); }
                if (answer != null) SetText(answer);
            }
        }
    }
}
