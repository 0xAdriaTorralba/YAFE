#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace YAFE.UI {

    // Browser storage for the files of Application.persistentDataPath (Assets/Plugins/WebGL/YAFEStorage.jslib).
    public static class BookmarkBridge {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void YAFEStorageFlush(string target, string method);
#endif

        // Stores the files in IndexedDB, so they are there after a reload. The browser calls
        // target.method("ok") or target.method("error: ...") when the data is stored.
        // Returns false outside the browser build: there the files are on disk already and no call comes.
        public static bool Flush(string target, string method) {
#if UNITY_WEBGL && !UNITY_EDITOR
            YAFEStorageFlush(target, method);
            return true;
#else
            return false;
#endif
        }
    }
}
