#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace YAFE.UI {

    // Browser functions for the saved work, bookmarks and palettes (Assets/Plugins/WebGL/YAFEStorage.jslib).
    public static class BookmarkBridge {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void YAFEStorageFlush(string target, string method);
        [DllImport("__Internal")] static extern void YAFEStorageNote(string file, string key, string note);
        [DllImport("__Internal")] static extern void YAFEStorageMoved(string path);
        [DllImport("__Internal")] static extern int YAFEStorageDeleted(string file, string key);
        [DllImport("__Internal")] static extern string YAFEStoragePrompt(string message, string value);
        [DllImport("__Internal")] static extern int YAFEStorageCoarsePointer();
#endif

        public static bool InBrowser {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        // True when the main pointer of the browser is a finger: a phone, or a tablet without a mouse.
        // False outside the browser build.
        public static bool CoarsePointer {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return YAFEStorageCoarsePointer() != 0;
#else
                return false;
#endif
            }
        }

        // Tests: a browser storage that the test answers (target, method; false = no browser storage).
        public static System.Func<string, string, bool> FlushOverride { get; set; }

        // Stores the files of Application.persistentDataPath in IndexedDB, so they are there after a reload.
        // The browser calls target.method("ok") or target.method("error: ...") when the data is stored (no target: no call).
        // Returns false outside the browser build: there the files are on disk already and no call comes.
        public static bool Flush(string target, string method) {
            if (FlushOverride != null) return FlushOverride(target, method);
#if UNITY_WEBGL && !UNITY_EDITOR
            YAFEStorageFlush(target, method);
            return true;
#else
            return false;
#endif
        }

        // The browser storage merges the list files of all open tabs. Three things are not in the list itself. Call these
        // in the same frame as the Flush (the copy starts after that frame). They do nothing outside the browser build.

        // The user deleted an entry of a list file (a bookmark by its id, a palette by its name). Without this call the
        // entry stays in the storage: a list that does not have it says nothing about it.
        public static void NoteDeleted(string file, string key) {
#if UNITY_WEBGL && !UNITY_EDITOR
            YAFEStorageNote(file, key, "deleted");
#endif
        }

        // The user saved an entry, perhaps without a change. It is stored also when another tab deleted it.
        public static void NoteSaved(string file, string key) {
#if UNITY_WEBGL && !UNITY_EDITOR
            YAFEStorageNote(file, key, "saved");
#endif
        }

        // The list file was made from old data and not by the user: what another tab stored or deleted wins.
        public static void NoteMoved(string path) {
#if UNITY_WEBGL && !UNITY_EDITOR
            YAFEStorageMoved(path);
#endif
        }

        // Ask after the answer "ok" of Flush: another tab had deleted this entry, so the change of it is not stored.
        public static bool DeletedInAnotherTab(string file, string key) {
#if UNITY_WEBGL && !UNITY_EDITOR
            return YAFEStorageDeleted(file, key) != 0;
#else
            return false;
#endif
        }

        // One line of text from the dialog of the browser. Null when the user cancels, and outside the browser build.
        public static string Prompt(string message, string value) {
#if UNITY_WEBGL && !UNITY_EDITOR
            return YAFEStoragePrompt(message ?? "", value ?? "");
#else
            return null;
#endif
        }
    }
}
