using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using YAFE.Localization;

namespace YAFE.UI {

    // Bookmarks ([20]): saved views with a name and a small picture, and a gallery of famous places.
    //  - The options panel of each fractal page gets the rows "Save this view", "Open bookmarks..." and
    //    "Gallery of famous places...".
    //  - The list is one file in Application.persistentDataPath (BookmarkFile). The browser build keeps that
    //    directory in memory, so each change is also stored in IndexedDB (BookmarkBridge.Flush).
    //  - A bookmark holds the text of a shared link (ViewLink). To open a bookmark or a place is to apply that
    //    link: ViewLinkController.ApplyLink.
    [DefaultExecutionOrder(200)] // after ResponsiveLayout (100)
    public class BookmarkController : MonoBehaviour {

        public const string ObjectName = "YAFE Bookmarks";
        const string Ok = "#75FF00", Warn = "#FFA600";
        // A view that was still being drawn at the save gets its picture when it is complete. The wait is longer
        // than the longest render of a view: an orbit accumulation of the CPU page (Buddhabrot) ends at the latest
        // after FractalCPU.buddhabrotMaxSeconds (60 s), and a loaded or slow device needs more than 30 s for one.
        public const float PictureWaitSeconds = 90f;

        public static BookmarkController Instance { get; private set; }

        // Tests: another directory for the list file (null = Application.persistentDataPath).
        public static string DirectoryOverride { get; set; }
        // Tests: text entry through a function (null = the platform decides, see TextPromptForPlatform).
        public static Func<string, string, string> TextPrompt { get; set; }

        public BookmarkStore Store { get; private set; }
        // Where the list and the dialogs show: the library of the UI Toolkit shell (ShellSurface).
        public IBookmarkSurface Overlay { get; private set; }
        // The UI Toolkit shell ([43] M3) sets its surface here; the uGUI overlay is removed (task E).
        public static IBookmarkSurface ShellSurface { get; set; }
        // Number of times the list file was written.
        public int SavedCount { get; private set; }
        // "file" (written to disk), "ok" or "error: ..." (answer of the browser storage), "" before the first save.
        public string LastStorageResult { get; private set; } = "";
        public string LastMessage { get; private set; } = "";
        // A bookmark waits for the picture of its view (the view was not drawn completely at the save).
        public bool ThumbnailPending { get { return pendingId != null; } }

        // The surface for state questions: the shell's as soon as the shell exists (it can show the library before
        // the controller has switched to it).
        IBookmarkSurface Surface { get { return ShellSurface ?? (Alive(Overlay) ? Overlay : null); } }

        // A surface or dialog that is a Unity object is gone after its Destroy (the scene ends), even though the
        // interface reference is not null.
        static bool Alive(object x) { return x is UnityEngine.Object u ? u != null : x != null; }

        public bool OverlayOpen { get { return Surface != null && Surface.IsOpen; } }
        public bool ListOpen { get { return Surface != null && Surface.ListOpen; } }
        public bool DialogOpen { get { return Surface != null && Surface.Dialog.IsOpen; } }
        public string DialogTitle { get { return DialogOpen ? Surface.Dialog.Request.title : ""; } }
        public string DialogText { get { return DialogOpen ? Surface.Dialog.Text : ""; } }
        // The name field of the open dialog takes the keys.
        public bool DialogFieldFocused { get { return DialogOpen && Surface.Dialog.FieldFocused; } }
        public string CurrentTab { get { return Surface != null ? Surface.CurrentTab.ToString() : ""; } }

        // The directory of the list file. It is fixed when the controller starts, so a later change of
        // DirectoryOverride (the end of a test) cannot send a late write to another place.
        public string Directory { get; private set; }

        static bool rowsRegistered;

        YafePage openedOnPage;
        readonly List<Behaviour> paused = new List<Behaviour>();
        bool resumeAfterEscape;

        // Save dialog.
        ViewLinkState saveState;
        bool saveJulia, returnToList, previewReady;
        string saveDefault;
        Texture2D preview;
        float nextPreviewCheck;

        // Picture that is still to come.
        string pendingId, pendingHash;
        YafePage pendingPage;
        bool pendingJulia;
        float pendingUntil, nextPendingCheck;

        // The 2D view the user changed last (false = Mandelbrot, true = Julia).
        bool lastTouchedJulia;
        ViewLinkState tracked;
        string trackedHash = "";
        float nextTrack;

        int layoutVersion = -1;

        // ---- creation ----

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
            if (Instance != null) return;
            if (PageSwitcher.Find() == null) return; // only the app scene
            RegisterRows();
            new GameObject(ObjectName).AddComponent<BookmarkController>();
        }

        static void RegisterRows() {
            if (rowsRegistered) return;
            rowsRegistered = true;
            foreach (var page in new[] { YafePage.Cpu2D, YafePage.Gpu2D, YafePage.Gpu3D }) {
                OptionsPanelRegistry.Register(page, root => Options.Header("Bookmarks"));
                OptionsPanelRegistry.Register(page, root => Options.Button("bookmarks:save", "Save this view",
                    () => { if (Instance != null) Instance.SaveCurrentView(); }));
                OptionsPanelRegistry.Register(page, root => Options.Button("bookmarks:open", "Open bookmarks\u2026",
                    () => { if (Instance != null) Instance.OpenList(); }));
                OptionsPanelRegistry.Register(page, root => Options.Button("bookmarks:gallery", "Gallery of famous places\u2026",
                    () => { if (Instance != null) Instance.OpenGallery(); }));
            }
        }

        void Awake() {
            Instance = this;
            Directory = DirectoryOverride ?? Application.persistentDataPath;
            Store = BookmarkFile.Load(Directory, out var report);
            string note = "";
            if (report.unreadable) {
                note = " (the list file was not readable" + (report.backupPath != null ? "; a copy is kept as " + BookmarkFile.BackupName : "") + ")";
            } else if (report.dropped > 0 || report.repaired > 0) {
                note = " (" + report.dropped + " entries dropped, " + report.repaired + " repaired)";
            }
            if (report.unreadable) Debug.LogWarning("[Bookmarks] loaded 0 bookmarks" + note);
            else Debug.Log("[Bookmarks] loaded " + Store.Count + " bookmarks" + note);
        }

        void OnDestroy() {
            ResumePage();
            DropPreview();
            if (Instance == this) Instance = null;
        }

        // False while the shell has no surface yet (the first frames of the scene).
        bool EnsureOverlay() {
            var shell = ShellSurface;
            if (shell == null) return false;
            UseSurface(shell);
            return true;
        }

        // Switches to another surface (a new shell): the old one closes.
        void UseSurface(IBookmarkSurface surface) {
            if (ReferenceEquals(Overlay, surface)) return;
            if (Alive(Overlay)) {
                Overlay.Closed -= OnOverlayClosed;
                if (Overlay.IsOpen || Overlay.ListOpen) Overlay.Close();
            }
            Overlay = surface;
            Overlay.Closed += OnOverlayClosed;
        }

        // On phones and tablets in the browser the name comes from the dialog of the browser. The app does not
        // depend on an on-screen keyboard for its own text fields there (see YAFEStorage.jslib).
        static Func<string, string, string> TextPromptForPlatform() {
            if (TextPrompt != null) return TextPrompt;
            if (BookmarkBridge.InBrowser && (Application.isMobilePlatform || BookmarkBridge.CoarsePointer)) return BookmarkBridge.Prompt;
            return null;
        }

        // ---- the list ----

        public void OpenList() { Open(BookmarkTab.Mine); }

        public void OpenGallery() { Open(BookmarkTab.Gallery); }

        void Open(BookmarkTab tab) {
            if (!EnsureOverlay()) return;
            // The shell's library is a panel beside the fractal, not a modal list: the page keeps its input.
            if (Overlay.ListIsModal) BeginModal();
            Overlay.ShowList(tab, Store);
            RememberLayout();
        }

        public void CloseOverlay() {
            if (Alive(Overlay)) Overlay.Close();
        }

        void ShowDialog(BookmarkDialogRequest request) {
            if (!EnsureOverlay()) return;
            BeginModal();
            Overlay.Dialog.Prompt = TextPromptForPlatform();
            Overlay.ShowDialog(request);
            RememberLayout();
        }

        void ShowMessage(string title, string text) {
            ShowDialog(new BookmarkDialogRequest { title = title, message = text, confirmLabel = Loc.T("OK"), cancelLabel = null });
        }

        void BeginModal() {
            var layout = ResponsiveLayout.Instance;
            if (!OverlayOpen) openedOnPage = layout != null ? layout.ActivePage : YafePage.Welcome;
            resumeAfterEscape = false;
            PausePage();
            var es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
        }

        void OnOverlayClosed() {
            // The camera of the 3D page quits the app while Escape is down. When that key closed the list,
            // the page gets its input back after the key is up.
            if (paused.Count > 0 && UnityEngine.Input.GetKey(KeyCode.Escape)) resumeAfterEscape = true;
            else ResumePage();
            saveState = null;
            returnToList = false;
            DropPreview();
        }

        // The 3D page reads the keyboard and the mouse without a check for a text field (W A S D Q E move the
        // camera, R resets it, Escape quits the app), so its two input components rest while the list or a
        // dialog is open. The camera does not turn in that time: the saved view is the view of the picture.
        void PausePage() {
            var layout = ResponsiveLayout.Instance;
            if (layout == null || layout.ActivePage != YafePage.Gpu3D || paused.Count > 0) return;
            var raymarch = GpuCatalogOptions.ActiveRaymarch(layout.GetPage(YafePage.Gpu3D));
            if (raymarch == null) return;
            var camera = raymarch.GetComponent<SimpleCameraController>();
            if (camera == null) camera = raymarch.GetComponentInParent<SimpleCameraController>();
            foreach (var b in new Behaviour[] { camera, raymarch.GetComponent<Fractal3D>() }) {
                if (b == null || !b.enabled) continue;
                b.enabled = false;
                paused.Add(b);
            }
        }

        void ResumePage() {
            resumeAfterEscape = false;
            foreach (var b in paused) {
                if (b != null) b.enabled = true;
            }
            paused.Clear();
        }

        // ---- save ----

        public void SaveCurrentView() {
            if (!EnsureOverlay()) return;
            var layout = ResponsiveLayout.Instance;
            var state = ViewLinkController.Read();
            if (state == null || layout == null) {
                Notify(Loc.T("Open a fractal page to save a bookmark."), false, true);
                return;
            }
            if (Store.IsFull) {
                ShowMessage(Loc.T("Bookmarks"), Loc.T("The list is full ({0} bookmarks). Delete a bookmark to save a new one.", BookmarkStore.MaxCount));
                return;
            }
            returnToList = ListOpen;
            // The pause comes first: the camera of the 3D page must rest before its view is read.
            BeginModal();
            state = ViewLinkController.Read() ?? state;
            saveState = state;
            // A layout with one 2D view: that one. With two views on screen: the one the user changed last.
            var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
            saveJulia = state.Is2D && (shell != null && shell.ShowsOneView ? state.juliaView : lastTouchedJulia);
            saveDefault = DefaultNameFor(saveJulia);
            var request = new BookmarkDialogRequest {
                title = Loc.T("Save bookmark"),
                input = true,
                text = saveDefault,
                confirmLabel = Loc.T("Save"),
                cancelLabel = Loc.T("Cancel"),
                showPicture = true,
                choices = state.Is2D ? new[] { "Mandelbrot", "Julia" } : null,
                choice = saveJulia ? 1 : 0,
                onChoice = OnSaveChoice,
                onConfirm = FinishSave,
                onCancel = CancelSave
            };
            ShowDialog(request);
            RefreshPreview();
        }

        string DefaultNameFor(bool julia) {
            if (saveState == null) return "";
            saveState.juliaView = saveState.Is2D && julia;
            var names = new List<string>();
            foreach (var b in Store.Items) names.Add(b.name);
            return BookmarkText.UniqueName(BookmarkText.ForDisplay(BookmarkText.DefaultName(saveState)), names);
        }

        void OnSaveChoice(int choice) {
            if (saveState == null || !DialogOpen) return;
            saveJulia = choice == 1;
            string old = saveDefault;
            saveDefault = DefaultNameFor(saveJulia);
            // A name the user typed stays; the name the app proposed follows the choice.
            string typed = Overlay.Dialog.Text;
            if (string.IsNullOrEmpty(typed) || typed == old) Overlay.Dialog.SetText(saveDefault);
            RefreshPreview();
        }

        void RefreshPreview() {
            DropPreview();
            if (saveState == null || !DialogOpen) return;
            var page = (YafePage)saveState.page;
            previewReady = BookmarkThumbnails.SourceReady(page, saveJulia);
            preview = BookmarkThumbnails.Capture(page, saveJulia, BookmarkThumbnails.Size);
            Overlay.Dialog.SetPicture(preview);
            nextPreviewCheck = Time.unscaledTime + 0.3f;
        }

        void DropPreview() {
            if (preview == null) return;
            var dialog = Alive(Overlay) ? Overlay.Dialog : null;
            if (Alive(dialog) && dialog.IsOpen) dialog.SetPicture(null);
            Destroy(preview);
            preview = null;
        }

        void CancelSave() {
            saveState = null;
            DropPreview();
            if (returnToList && Alive(Overlay)) Overlay.Refresh(Store);
            returnToList = false;
        }

        // A new bookmark is saved and stored (its id). The UI Toolkit shell plays the success feedback ([43] M4).
        public static event Action<string> Saved;

        void FinishSave(string text) {
            var state = saveState;
            saveState = null;
            DropPreview();
            if (state == null) return;
            state.juliaView = state.Is2D && saveJulia;
            var page = (YafePage)state.page;
            string hash = ViewLink.Encode(state);

            string thumb = "";
            bool ready = BookmarkThumbnails.SourceReady(page, state.juliaView);
            if (ready) thumb = CaptureThumb(page, state.juliaView);

            var b = Store.Add(text, hash, thumb, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (b == null) {
                ShowMessage(Loc.T("Bookmarks"), Loc.T("This view could not be saved."));
                return;
            }
            Debug.Log("[Bookmarks] added " + b.id + " " + b.hash + (thumb.Length > 0 ? " with a picture" : " (picture to come)"));
            if (thumb.Length == 0) {
                // The view is still being drawn: take the picture when it is complete.
                pendingId = b.id;
                pendingHash = b.hash;
                pendingPage = page;
                pendingJulia = state.juliaView;
                pendingUntil = Time.unscaledTime + PictureWaitSeconds;
                nextPendingCheck = 0f;
            }
            bool toast = !returnToList;
            Persist(() => {
                Notify(Loc.T("Saved bookmark '{0}'.", BookmarkText.ForDisplay(b.name)), true, toast);
                Saved?.Invoke(b.id);
            });
            if (returnToList && Alive(Overlay)) {
                Overlay.ShowList(BookmarkTab.Mine, Store);
            }
            returnToList = false;
        }

        static string CaptureThumb(YafePage page, bool julia) {
            var picture = BookmarkThumbnails.Capture(page, julia, BookmarkThumbnails.Size);
            if (picture == null) return "";
            string text = BookmarkThumbnails.Encode(picture);
            Destroy(picture);
            return text;
        }

        // The hash a bookmark of the current view would have, or null.
        static string CurrentHash(bool julia) {
            var s = ViewLinkController.Read();
            if (s == null) return null;
            s.juliaView = s.Is2D && julia;
            return BookmarkStore.TryNormalize(ViewLink.Encode(s), out string normal, out _) ? normal : null;
        }

        void UpdatePending() {
            if (pendingId == null || Time.unscaledTime < nextPendingCheck) return;
            nextPendingCheck = Time.unscaledTime + 0.25f;
            var link = ViewLinkController.Instance;
            bool applying = link != null && link.Applying;
            // The picture belongs to the saved view only: a view that changed gets no picture.
            if (Store.Find(pendingId) == null || Time.unscaledTime > pendingUntil
                || (!applying && CurrentHash(pendingJulia) != pendingHash)) {
                Debug.Log("[Bookmarks] no picture for " + pendingId + " (the view changed or was not complete in time)");
                pendingId = null;
                return;
            }
            if (applying || !BookmarkThumbnails.SourceReady(pendingPage, pendingJulia)) return;
            string thumb = CaptureThumb(pendingPage, pendingJulia);
            string id = pendingId;
            pendingId = null;
            if (thumb.Length == 0 || !Store.SetThumb(id, thumb)) return;
            Debug.Log("[Bookmarks] picture added to " + id);
            Persist();
            if (Alive(Overlay)) Overlay.Refresh(Store);
        }

        // ---- open, rename, delete ----

        public void OpenBookmark(string id) {
            var b = Store.Find(id);
            var state = BookmarkStore.StateOf(b);
            var link = ViewLinkController.Instance;
            if (state == null || link == null) return;
            CloseOverlay();
            Debug.Log("[Bookmarks] open " + b.id + " " + b.hash);
            link.ApplyLink(state, Loc.T("Opened bookmark '{0}'.", BookmarkText.ForLog(BookmarkText.ForDisplay(b.name))));
        }

        public void OpenGalleryPlace(string id) {
            var place = BookmarkGallery.Find(id);
            var layout = ResponsiveLayout.Instance;
            var link = ViewLinkController.Instance;
            if (place == null || layout == null || link == null) return;
            int page = BookmarkGallery.PageFor(place, (int)layout.ActivePage);
            var state = BookmarkGallery.StateFor(place, page);
            if (state == null) return;
            CloseOverlay();
            Debug.Log("[Bookmarks] open place " + place.id + " on " + (YafePage)page + " " + ViewLink.Encode(state));
            link.ApplyLink(state, Loc.T("Opened '{0}' from the gallery.", Loc.T(place.name)));
        }

        public void RenameBookmark(string id) {
            var b = Store.Find(id);
            if (b == null) return;
            string old = BookmarkText.ForDisplay(b.name);
            ShowDialog(new BookmarkDialogRequest {
                title = Loc.T("Rename bookmark"),
                input = true,
                text = old,
                confirmLabel = Loc.T("Rename"),
                cancelLabel = Loc.T("Cancel"),
                onConfirm = text => {
                    if (!Store.Rename(id, text)) return; // an empty name: the old name stays
                    string name = BookmarkText.ForDisplay(Store.Find(id).name);
                    Persist(() => {
                        if (!BookmarkBridge.DeletedInAnotherTab(BookmarkFile.FileName, id)) {
                            Notify(Loc.T("Renamed the bookmark to '{0}'.", name), true, false);
                            return;
                        }
                        Store.Delete(id);   // the stored list does not have it, so there is nothing to write
                        if (pendingId == id) pendingId = null;
                        Notify(Loc.T("The bookmark '{0}' was deleted in another tab.", old), false, true);
                        if (Alive(Overlay)) Overlay.Refresh(Store);
                    });
                    if (Alive(Overlay)) Overlay.Refresh(Store);
                }
            });
        }

        public void DeleteBookmark(string id) {
            var b = Store.Find(id);
            if (b == null) return;
            string name = BookmarkText.ForDisplay(b.name);
            ShowDialog(new BookmarkDialogRequest {
                title = Loc.T("Delete bookmark?"),
                message = Loc.T("'{0}' will be removed from the list. You cannot undo this.", name),
                confirmLabel = Loc.T("Delete"),
                cancelLabel = Loc.T("Cancel"),
                destructive = true,
                onConfirm = _ => {
                    if (!Store.Delete(id)) return;
                    BookmarkBridge.NoteDeleted(BookmarkFile.FileName, id);
                    if (pendingId == id) pendingId = null;
                    Persist(() => Notify(Loc.T("Deleted bookmark '{0}'.", name), true, false));
                    if (Alive(Overlay)) Overlay.Refresh(Store);
                }
            });
        }

        // ---- storage ----

        // One entry for each write that has no answer yet: what follows when the list is stored (null = nothing).
        readonly Queue<Action> waiting = new Queue<Action>();

        // Writes the list. 'stored' runs when the list is stored: at once on a device, after the answer of the browser in
        // the browser build. A message that says "saved" goes there. With an error, the message of the error comes instead.
        void Persist(Action stored = null) {
            if (!BookmarkFile.Save(Directory, Store, out string error)) {
                LastStorageResult = "error: " + error;
                Debug.LogWarning("[Bookmarks] the list file was not written: " + error);
                Notify(Loc.T("The bookmark list could not be stored on this device."), false, true);
                return;
            }
            SavedCount++;
            Debug.Log("[Bookmarks] wrote the list file with " + Store.Count + " bookmarks");
            LastStorageResult = "";
            if (BookmarkBridge.Flush(ObjectName, nameof(OnStorageFlushed))) {
                waiting.Enqueue(stored);
            } else {
                LastStorageResult = "file";
                stored?.Invoke();
            }
        }

        // Answer of the browser: "ok" or "error: ...". The answers come in the order of the writes, never inside Flush.
        public void OnStorageFlushed(string result) {
            LastStorageResult = result ?? "";
            Debug.Log("[Bookmarks] browser storage: " + LastStorageResult);
            var stored = waiting.Count > 0 ? waiting.Dequeue() : null;
            if (LastStorageResult == "ok") stored?.Invoke();
            else Notify(Loc.T("The browser did not store the bookmark list."), false, true);
        }

        // ---- messages ----

        void Notify(string message, bool ok, bool showToast) {
            LastMessage = message;
            Debug.Log("[Bookmarks] " + message);
            // The log line of the 2D pages; the 3D page has none.
            try { LogsController.UpdateLogs(new[] { BookmarkText.ForLog(message) }, ok ? Ok : Warn); }
            catch (Exception) { }
            if (showToast) ShowToast(message);
        }

        void ShowToast(string text) {
            if (!EnsureOverlay()) return;
            Overlay.ShowToast(text);   // the shell shows the message
        }

        // ---- every frame ----

        void Update() {
            TrackTouchedView();
            UpdatePending();
            if (resumeAfterEscape && !UnityEngine.Input.GetKey(KeyCode.Escape)) ResumePage();
            if (!OverlayOpen) return;

            var layout = ResponsiveLayout.Instance;
            if (layout == null || layout.ActivePage != openedOnPage) {
                // A link from the address bar changed the page under the list.
                CloseOverlay();
                return;
            }
            var dialog = Surface.Dialog;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) {
                // The Escape key that closed a dialog in this frame does not close the list too.
                if (dialog.IsOpen) dialog.Cancel();
                else if (dialog.ClosedFrame != Time.frameCount) CloseOverlay();
                return;
            }
            if (dialog.IsOpen && (UnityEngine.Input.GetKeyDown(KeyCode.Return) || UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter))) {
                dialog.SubmitKey();
                return;
            }
            // The save dialog shows the picture of a view that was still being drawn as soon as it is complete.
            if (saveState != null && dialog.IsOpen && !previewReady && Time.unscaledTime >= nextPreviewCheck) {
                nextPreviewCheck = Time.unscaledTime + 0.3f;
                if (BookmarkThumbnails.SourceReady((YafePage)saveState.page, saveJulia)) RefreshPreview();
            }
        }

        void LateUpdate() {
            if (!OverlayOpen) return;
            var rc = ResponsiveCanvas.Instance;
            if (rc == null || rc.Version == layoutVersion) return;
            Surface.Layout();
            RememberLayout();
        }

        void RememberLayout() {
            var rc = ResponsiveCanvas.Instance;
            if (rc != null) layoutVersion = rc.Version;
        }

        // Finds the 2D view the user changed last, from the link that follows the view (ViewLinkController).
        void TrackTouchedView() {
            if (Time.unscaledTime < nextTrack) return;
            nextTrack = Time.unscaledTime + 0.25f;
            var link = ViewLinkController.Instance;
            if (link == null || link.LastHash == trackedHash) return;
            trackedHash = link.LastHash;
            ViewLink.TryDecode(trackedHash, out var now);
            var before = tracked;
            tracked = now;
            if (now == null || !now.Is2D) return;
            if (link.Applying || before == null || before.page != now.page) {
                // A page that just opened, or an applied link: the view the link names.
                if (before == null || before.page != now.page) lastTouchedJulia = false;
                return;
            }
            // A deep view changes in digits that the doubles do not have.
            bool m = !Same(before.mx, now.mx) || !Same(before.my, now.my) || !Same(before.mz, now.mz)
                     || !Equals(before.mxDeep, now.mxDeep) || !Equals(before.myDeep, now.myDeep);
            bool j = !Same(before.jx, now.jx) || !Same(before.jy, now.jy) || !Same(before.jz, now.jz)
                     || !Equals(before.jxDeep, now.jxDeep) || !Equals(before.jyDeep, now.jyDeep);
            if (j && !m) lastTouchedJulia = true;
            else if (m && !j) lastTouchedJulia = false;
        }

        static bool Same(double? a, double? b) {
            return a.HasValue == b.HasValue && (!a.HasValue || a.Value == b.Value);
        }

        // ---- remote control (browser check and tests; SendMessage takes one argument at most) ----

        public void DialogSetText(string text) { if (DialogOpen) Surface.Dialog.SetText(text); }
        public void DialogConfirm() { if (DialogOpen) Surface.Dialog.Confirm(); }
        public void DialogCancel() { if (DialogOpen) Surface.Dialog.Cancel(); }
        public void DialogChoose(int choice) { if (DialogOpen) Surface.Dialog.Choose(choice); }

        string IdAt(int index) {
            return index >= 0 && index < Store.Count ? Store.Items[index].id : null;
        }

        public void OpenBookmarkAt(int index) { OpenBookmark(IdAt(index)); }
        public void RenameBookmarkAt(int index) { RenameBookmark(IdAt(index)); }
        public void DeleteBookmarkAt(int index) { DeleteBookmark(IdAt(index)); }

        [Serializable]
        class StateDump {
            public int count, saved, rows;
            public bool overlay, list, dialog, pending, focused, prompt, touch, mobile, screenKeyboard;
            public string page, tab, dialogTitle, dialogText, storage, message, directory, ui;
            public string[] ids, names, subtitles, hashes;
            public bool[] pictures;
        }

        // One line of JSON in the log: "[Bookmarks] state {...}".
        public void DumpState() {
            var layout = ResponsiveLayout.Instance;
            var d = new StateDump {
                count = Store.Count, saved = SavedCount, rows = Surface != null ? Surface.RowCount : 0,
                overlay = OverlayOpen, list = ListOpen, dialog = DialogOpen, pending = ThumbnailPending,
                focused = DialogFieldFocused, prompt = TextPromptForPlatform() != null,
                touch = ResponsiveCanvas.Instance != null && ResponsiveCanvas.Instance.IsTouch,
                mobile = Application.isMobilePlatform, screenKeyboard = BookmarkResources.DeviceHasScreenKeyboard(),
                page = layout != null ? layout.ActivePage.ToString() : "", tab = CurrentTab,
                dialogTitle = DialogTitle, dialogText = DialogText, storage = LastStorageResult, message = LastMessage,
                directory = Directory == Application.persistentDataPath ? "persistent" : "other",
                ui = YAFE.UI.Toolkit.ToolkitShell.Instance != null ? "tk" : "ugui",
                ids = new string[Store.Count], names = new string[Store.Count], subtitles = new string[Store.Count],
                hashes = new string[Store.Count], pictures = new bool[Store.Count]
            };
            for (int i = 0; i < Store.Count; i++) {
                var b = Store.Items[i];
                d.ids[i] = b.id;
                d.names[i] = b.name;
                d.subtitles[i] = BookmarkText.Subtitle(BookmarkStore.StateOf(b));
                d.hashes[i] = b.hash;
                d.pictures[i] = !string.IsNullOrEmpty(b.thumb);
            }
            Debug.Log("[Bookmarks] state " + JsonUtility.ToJson(d));
        }

        // The place of a UI object on the screen, as fractions of the screen with the origin at the top left:
        // "[Bookmarks] ui <name> = x y width height", or "missing". The name is an object name, or
        // "Parent/Child" for a child (at any depth) of the first active object with the parent name.
        public void DescribeUi(string name) {
            // The UI Toolkit shell ([43]) is asked first; its controls use the same format (screen fractions, y from the top).
            var shell = YAFE.UI.Toolkit.ToolkitShell.Instance;
            if (shell != null && shell.TryDescribe(name, out string tk)) {
                Debug.Log("[Bookmarks] ui " + name + " = " + tk);
                return;
            }
            string line = "missing";
            var rc = ResponsiveCanvas.Instance;
            var canvas = rc != null ? rc.GetComponent<Canvas>() : null;
            var target = canvas != null ? FindUi(canvas.transform, name) : null;
            if (target != null) {
                Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                float w = cam != null ? cam.pixelWidth : Screen.width;
                float h = cam != null ? cam.pixelHeight : Screen.height;
                var corners = new Vector3[4];
                target.GetWorldCorners(corners);
                float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
                foreach (var c in corners) {
                    Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, c);
                    xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                    yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
                }
                if (w > 0f && h > 0f) {
                    line = F(xMin / w) + " " + F(1f - yMax / h) + " " + F((xMax - xMin) / w) + " " + F((yMax - yMin) / h);
                }
            }
            Debug.Log("[Bookmarks] ui " + name + " = " + line);
        }

        static string F(float v) {
            return v.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
        }

        static RectTransform FindUi(Transform root, string path) {
            if (string.IsNullOrEmpty(path)) return null;
            string[] parts = path.Split('/');
            Transform current = root;
            foreach (string part in parts) {
                Transform found = null;
                foreach (var t in current.GetComponentsInChildren<RectTransform>(false)) {
                    if (t != current && t.name == part) { found = t; break; }
                }
                if (found == null) return null;
                current = found;
            }
            return current as RectTransform;
        }
    }
}
