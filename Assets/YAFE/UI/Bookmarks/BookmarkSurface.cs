using System;
using UnityEngine;

namespace YAFE.UI {

    // Where the bookmark list and its dialogs show ([43] phase 2b M3): the uGUI overlay (BookmarkOverlay, the old
    // interface) or the UI Toolkit shell (ToolkitShell, ui=tk). BookmarkController keeps the data, the save flow and
    // the storage; a surface only shows them.

    // A dialog of the bookmarks: save (name, picture, Mandelbrot or Julia), rename, delete, messages.
    public interface IBookmarkDialogView {
        bool IsOpen { get; }
        BookmarkDialogRequest Request { get; }
        string Text { get; }
        // The name field takes the keys now.
        bool FieldFocused { get; }
        // The frame in which the dialog closed (the Escape key of that frame is used up).
        int ClosedFrame { get; }
        // Text entry through a function (the browser prompt on phones): (title, current text) -> new text or null.
        Func<string, string, string> Prompt { get; set; }
        void SetText(string text);
        void SetPicture(Texture texture);
        void Confirm();
        void Cancel();
        void Choose(int index);
        // The Enter key outside the text field.
        void SubmitKey();
    }

    public interface IBookmarkSurface {
        // The surface holds the input: a modal list (uGUI) or a dialog.
        bool IsOpen { get; }
        bool ListOpen { get; }
        // True when the list itself is modal (the uGUI overlay pauses the page while it is open).
        bool ListIsModal { get; }
        BookmarkOverlay.Tab CurrentTab { get; }
        int RowCount { get; }
        IBookmarkDialogView Dialog { get; }
        // The surface no longer holds the input (the list closed, or the last dialog closed).
        event Action Closed;
        void ShowList(BookmarkOverlay.Tab tab, BookmarkStore store);
        void ShowDialog(BookmarkDialogRequest request);
        void Close();
        void Refresh(BookmarkStore store);
        void Layout();
        // Shows a short message; false when the surface has no message of its own (the controller shows one).
        bool ShowToast(string text);
    }
}
