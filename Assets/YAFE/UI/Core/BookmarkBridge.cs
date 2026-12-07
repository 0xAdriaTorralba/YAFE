#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace YAFE.UI {

    // Browser functions for the bookmarks (Assets/Plugins/WebGL/YAFEStorage.jslib).
    public static class BookmarkBridge {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void YAFEStorageFlush(string target, string method);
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

        // Stores the files of Application.persistentDataPath in IndexedDB, so they are there after a reload.
        // The browser calls target.method("ok") or target.method("error: ...") when the data is stored.
        // Returns false outside the browser build: there the files are on disk already and no call comes.
        public static bool Flush(string target, string method) {
#if UNITY_WEBGL && !UNITY_EDITOR
            YAFEStorageFlush(target, method);
            return true;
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
