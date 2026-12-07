using System;
using System.IO;
using System.Text;

namespace YAFE.UI {

    // The bookmark list as a file: <directory>/bookmarks.json (the directory is Application.persistentDataPath).
    // In the browser build that directory is in memory; BookmarkBridge.Flush stores it in IndexedDB.
    public static class BookmarkFile {
        public const string FileName = "bookmarks.json";
        public const string TempName = "bookmarks.json.tmp";
        // Copy of a file that could not be read. It is made before the first save can replace the file.
        public const string BackupName = "bookmarks.unreadable.json";

        public static string PathIn(string directory) {
            return Path.Combine(directory ?? "", FileName);
        }

        // Never throws. A missing file gives an empty list.
        public static BookmarkStore Load(string directory, out BookmarkLoadReport report) {
            string path = PathIn(directory);
            string json;
            try {
                if (!File.Exists(path)) {
                    // A save that stopped between its two last steps left only the temporary file.
                    // That file is the complete new list.
                    string temp = Path.Combine(directory ?? "", TempName);
                    if (!File.Exists(temp)) {
                        report = new BookmarkLoadReport { missing = true };
                        return new BookmarkStore();
                    }
                    path = temp;
                }
                json = File.ReadAllText(path, Encoding.UTF8);
            } catch (Exception) {
                report = new BookmarkLoadReport { unreadable = true };
                return new BookmarkStore();
            }
            var store = BookmarkStore.FromJson(json, out report);
            if (report.unreadable) {
                try {
                    string backup = Path.Combine(directory ?? "", BackupName);
                    File.Copy(path, backup, true);
                    report.backupPath = backup;
                } catch (Exception) {
                    report.backupPath = null;
                }
            }
            return store;
        }

        // Writes a temporary file and then replaces the list file, so a failed write keeps the old list.
        // Load reads the temporary file when the list file is not there.
        public static bool Save(string directory, BookmarkStore store, out string error) {
            error = null;
            if (store == null) { error = "no bookmark list"; return false; }
            try {
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                string path = PathIn(directory);
                string temp = Path.Combine(directory ?? "", TempName);
                File.WriteAllText(temp, store.ToJson(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                return true;
            } catch (Exception e) {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }
    }
}
