using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.UI {

    // Files and text entry of the colour palette editor on each platform.
    //  - Desktop builds and the editor: the native file dialogs of StandaloneFileBrowser.
    //  - WebGL build: a file input and a download (Assets/Plugins/WebGL/YAFEPaletteFiles.jslib).
    //  - Other platforms: the system clipboard (import reads it, export writes it).
    public static class PaletteFiles {

        public const int MaxFileBytes = PaletteCodec.MaxTextLength;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void YAFE_Palette_ArmPick(string gameObject, string method);
        [DllImport("__Internal")] private static extern void YAFE_Palette_PickIfPending();
        [DllImport("__Internal")] private static extern int YAFE_Palette_Download(string fileName, string text);
        [DllImport("__Internal")] private static extern string YAFE_Palette_Prompt(string message, string value);
        [DllImport("__Internal")] private static extern int YAFE_Palette_CoarsePointer();

        public static bool InBrowser { get { return true; } }

        // Text fields get no on-screen keyboard in a mobile browser: ask with a browser dialog there.
        public static bool UsesPrompt { get { return YAFE_Palette_CoarsePointer() == 1; } }

        public static string Prompt(string message, string value) {
            return YAFE_Palette_Prompt(message ?? "", value ?? "");
        }

        // Pointer-down of the Import button: the next DOM click or touchend opens the file dialog inside the gesture.
        public static void BeginImport(string gameObject, string method) { YAFE_Palette_ArmPick(gameObject, method); }

        // Click of the Import button: opens the dialog now if no DOM event has done it yet. The file text comes
        // later to gameObject.method ("F<name>\n<text>" or "E<message>").
        public static void FinishImport(string gameObject, string method, Action<string, string> onText, Action<string> onMessage) {
            YAFE_Palette_PickIfPending();
        }

        // Returns the message for the status line.
        public static string Export(string fileName, string text, out bool failed) {
            failed = YAFE_Palette_Download(fileName, text) != 1;
            return failed ? Loc.T("The browser did not start the download.") : Loc.T("Download started: {0}", fileName);
        }
#else
        public static bool InBrowser { get { return false; } }
        public static bool UsesPrompt { get { return false; } }
        public static string Prompt(string message, string value) { return null; }
        public static void BeginImport(string gameObject, string method) { }

#if UNITY_STANDALONE || UNITY_EDITOR
        public static void FinishImport(string gameObject, string method, Action<string, string> onText, Action<string> onMessage) {
            var filters = new[] {
                new SFB.ExtensionFilter(Loc.T("Palette files"), "json", "map", "ugr", "upr", "txt"),
                new SFB.ExtensionFilter(Loc.T("All files"), "*")
            };
            string[] paths = SFB.StandaloneFileBrowser.OpenFilePanel(Loc.T("Import palettes"), "", filters, false);
            if (paths == null || paths.Length == 0 || string.IsNullOrEmpty(paths[0])) return;   // cancelled
            string text;
            string error = ReadFile(paths[0], out text);
            if (error != null) onMessage(error); else onText(paths[0], text);
        }

        public static string Export(string fileName, string text, out bool failed) {
            failed = false;
            string stem = Path.GetFileNameWithoutExtension(fileName);
            string path = SFB.StandaloneFileBrowser.SaveFilePanel(Loc.T("Export palettes"), "", stem, "json");
            if (string.IsNullOrEmpty(path)) return null;   // cancelled
            try {
                File.WriteAllText(path, text);
                return Loc.T("Exported to {0}", path);
            } catch (Exception e) {
                failed = true;
                return Loc.T("The file could not be written: {0}", e.Message);
            }
        }
#else
        public static void FinishImport(string gameObject, string method, Action<string, string> onText, Action<string> onMessage) {
            string text = GUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(text)) onMessage(Loc.T("Copy the text of a palette file first: the import reads the clipboard."));
            else onText("clipboard", text);
        }

        public static string Export(string fileName, string text, out bool failed) {
            failed = false;
            GUIUtility.systemCopyBuffer = text;
            return Loc.T("The palette text is in the clipboard.");
        }
#endif
#endif

        // Reads a palette file from disk. Returns the error message, or null.
        public static string ReadFile(string path, out string text) {
            text = null;
            try {
                var info = new FileInfo(path);
                if (!info.Exists) return Loc.T("The file does not exist.");
                if (info.Length > MaxFileBytes) return Loc.T("The file is too large (limit 2 MB).");
                text = File.ReadAllText(path);
                return null;
            } catch (Exception e) {
                return Loc.T("The file could not be read: {0}", e.Message);
            }
        }

        // Splits the message of the browser file input ("F<name>\n<text>" or "E<message>"). The error is a key (LocTable):
        // YAFEPaletteFiles.jslib writes it in English.
        public static bool TrySplitBrowserFile(string payload, out string fileName, out string text, out string error) {
            fileName = null; text = null; error = null;
            if (string.IsNullOrEmpty(payload)) { error = "The browser sent no file."; return false; }
            if (payload[0] == 'E') { error = payload.Substring(1); return false; }
            int nl = payload.IndexOf('\n');
            if (payload[0] != 'F' || nl < 0) { error = "The browser sent no file."; return false; }
            fileName = payload.Substring(1, nl - 1);
            text = payload.Substring(nl + 1);
            return true;
        }
    }
}
