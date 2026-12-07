using System.Runtime.InteropServices;

namespace YAFE.Export {

    /// Browser side of the export (Assets/YAFE/Export/WebGL/YAFEExport.jslib). The tiled export ends frames after
    /// the click, so it cannot use the pointer-up download of StandaloneFileBrowser (that one waits for the NEXT
    /// mouse-up anywhere on the page). This starts the download at once from a Blob. In the Editor and on other
    /// platforms every method reports "unavailable".
    public static class WebDownload {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int YAFE_Export_Download(string fileName, string mimeType, byte[] data, int length);
        [DllImport("__Internal")] static extern double YAFE_Export_HeapBytes();

        public static bool Available { get { return true; } }

        /// Starts a download of data as fileName. False when the browser refused it (see the console).
        public static bool Download(string fileName, string mimeType, byte[] data) {
            return data != null && YAFE_Export_Download(fileName, mimeType, data, data.Length) == 1;
        }

        /// Size of the wasm heap in bytes (it only grows).
        public static long HeapBytes() { return (long)YAFE_Export_HeapBytes(); }
#else
        public static bool Available { get { return false; } }
        public static bool Download(string fileName, string mimeType, byte[] data) { return false; }
        public static long HeapBytes() { return -1; }
#endif
    }
}
