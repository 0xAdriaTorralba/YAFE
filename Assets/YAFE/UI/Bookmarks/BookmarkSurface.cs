using System;
using UnityEngine;

namespace YAFE.UI {

    // Where the bookmark list and its dialogs show ([43] phase 2b M3): the library and the dialogs of the UI Toolkit
    // shell (ToolkitShellLibrary). BookmarkController keeps the data, the save flow and the storage; a surface only
    // shows them.

    // The tabs of the library: the saved views of the user, and the gallery of famous places.
    public enum BookmarkTab { Mine = 0, Gallery = 1 }

    public static class BookmarkResources {
        // Resources folder of the gallery pictures.
        public const string Gallery = "YAFEBookmarks/";

        // A device that types with a keyboard on the screen (phones, tablets; a simulated touch screen in tests).
        public static bool DeviceHasScreenKeyboard() {
            if (ResponsiveCanvas.SimulatedTouch.HasValue) return ResponsiveCanvas.SimulatedTouch.Value;
            return Application.isMobilePlatform || BookmarkBridge.CoarsePointer;
        }
    }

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
        // The surface holds the input: a modal list or a dialog.
        bool IsOpen { get; }
        bool ListOpen { get; }
        // True when the list itself is modal (it pauses the page while it is open).
        bool ListIsModal { get; }
        BookmarkTab CurrentTab { get; }
        int RowCount { get; }
        IBookmarkDialogView Dialog { get; }
        // The surface no longer holds the input (the list closed, or the last dialog closed).
        event Action Closed;
        void ShowList(BookmarkTab tab, BookmarkStore store);
        void ShowDialog(BookmarkDialogRequest request);
        void Close();
        void Refresh(BookmarkStore store);
        void Layout();
        // Shows a short message; false when the surface has no message of its own (the controller shows one).
        bool ShowToast(string text);
    }
}
