using System;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.UI {

    // One saved location: a name, the view (a ViewLink hash) and a small thumbnail.
    [Serializable]
    public sealed class Bookmark {
        public string id;        // unique in the list
        public string name;
        public string hash;      // ViewLink.Encode of the saved view
        public long created;     // Unix time in seconds (UTC)
        public string thumb;     // JPG or PNG as base64; empty when the bookmark has no thumbnail
    }

    // What BookmarkStore.FromJson did with a file.
    public sealed class BookmarkLoadReport {
        public bool missing;       // there was no file
        public bool unreadable;    // not JSON, or not this format version: the list starts empty
        public int dropped;        // entries without a usable view, or above the limit
        public int repaired;       // entries kept with a repaired id, name or thumbnail
        public string backupPath;  // copy of an unreadable file (set by BookmarkFile.Load)
    }

    // The list of bookmarks, newest first, with its JSON format:
    //   {"version":1,"bookmarks":[{"id":"...","name":"...","hash":"v=1&t=cpu2d&...","created":1796600000,"thumb":"..."}]}
    // Every entry that comes from a file is checked: the view must decode, the name is cleaned, ids are unique,
    // a thumbnail that is not a small JPG or PNG is dropped, and the list never has more than MaxCount entries.
    public sealed class BookmarkStore {
        public const int FormatVersion = 1;
        public const int MaxCount = 100;
        public const int MaxNameLength = 60;
        public const int MaxHashLength = 1024;
        public const int MaxIdLength = 40;
        // Base64 characters: 64 * 1024 characters hold 48 KB of image data. A 160 px JPG needs about 10 KB.
        public const int MaxThumbChars = 64 * 1024;
        public const int MaxThumbPixels = 512;

        [Serializable]
        sealed class FileData {
            public int version;
            public List<Bookmark> bookmarks;
        }

        readonly List<Bookmark> items = new List<Bookmark>();

        public IReadOnlyList<Bookmark> Items { get { return items; } }
        public int Count { get { return items.Count; } }
        public bool IsFull { get { return items.Count >= MaxCount; } }

        // Adds a bookmark at the top of the list. Returns null when the list is full or the hash is not a view.
        // An empty name gets the default name of the view.
        public Bookmark Add(string name, string hash, string thumb, long nowUnix) {
            if (IsFull) return null;
            if (!TryNormalize(hash, out string normal, out ViewLinkState state)) return null;
            string clean = BookmarkText.Sanitize(name);
            if (clean.Length == 0) clean = BookmarkText.DefaultName(state);
            var b = new Bookmark {
                id = NewId(),
                name = clean,
                hash = normal,
                created = Math.Max(0L, nowUnix),
                thumb = IsValidThumb(thumb) ? thumb : ""
            };
            items.Insert(0, b);
            return b;
        }

        public Bookmark Find(string id) {
            int i = IndexOf(id);
            return i >= 0 ? items[i] : null;
        }

        public int IndexOf(string id) {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < items.Count; i++) {
                if (items[i].id == id) return i;
            }
            return -1;
        }

        // Returns false when there is no such bookmark or the new name is empty (the old name stays).
        public bool Rename(string id, string name) {
            var b = Find(id);
            if (b == null) return false;
            string clean = BookmarkText.Sanitize(name);
            if (clean.Length == 0) return false;
            b.name = clean;
            return true;
        }

        public bool Delete(string id) {
            int i = IndexOf(id);
            if (i < 0) return false;
            items.RemoveAt(i);
            return true;
        }

        // Sets or removes (null or empty) the thumbnail. Returns false for an unknown id or an unusable image.
        public bool SetThumb(string id, string thumb) {
            var b = Find(id);
            if (b == null) return false;
            if (string.IsNullOrEmpty(thumb)) { b.thumb = ""; return true; }
            if (!IsValidThumb(thumb)) return false;
            b.thumb = thumb;
            return true;
        }

        // The view of a bookmark, or null when its hash does not decode (cannot happen for checked entries).
        public static ViewLinkState StateOf(Bookmark b) {
            return b != null && ViewLink.TryDecode(b.hash, out var state) ? state : null;
        }

        // ---- JSON ----

        public string ToJson() {
            var data = new FileData { version = FormatVersion, bookmarks = new List<Bookmark>(items) };
            return JsonUtility.ToJson(data);
        }

        // Never throws. Unreadable text gives an empty list and report.unreadable.
        public static BookmarkStore FromJson(string json, out BookmarkLoadReport report) {
            report = new BookmarkLoadReport();
            var store = new BookmarkStore();
            if (string.IsNullOrWhiteSpace(json)) return store;
            FileData data = null;
            try { data = JsonUtility.FromJson<FileData>(json); } catch (Exception) { data = null; }
            if (data == null || data.version != FormatVersion) {
                report.unreadable = true;
                return store;
            }
            if (data.bookmarks == null) return store;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in data.bookmarks) {
                if (entry == null || !TryNormalize(entry.hash, out string normal, out ViewLinkState state)) {
                    report.dropped++;
                    continue;
                }
                if (store.items.Count >= MaxCount) {
                    report.dropped++;
                    continue;
                }
                bool repaired = false;
                var b = new Bookmark { hash = normal, created = Math.Max(0L, entry.created) };

                b.name = BookmarkText.Sanitize(entry.name);
                if (b.name.Length == 0) b.name = BookmarkText.DefaultName(state);
                if (b.name != entry.name) repaired = true;

                b.id = entry.id;
                if (!IsValidId(b.id) || ids.Contains(b.id)) {
                    do { b.id = NewIdText(); } while (ids.Contains(b.id));
                    repaired = true;
                }
                ids.Add(b.id);

                b.thumb = entry.thumb ?? "";
                if (b.thumb.Length > 0 && !IsValidThumb(b.thumb)) {
                    b.thumb = "";
                    repaired = true;
                }

                if (repaired) report.repaired++;
                store.items.Add(b);
            }
            return store;
        }

        // ---- checks ----

        // True when the hash is a view. 'normal' is the same view in the canonical form (clamped values, known keys).
        public static bool TryNormalize(string hash, out string normal, out ViewLinkState state) {
            normal = null;
            state = null;
            if (string.IsNullOrEmpty(hash) || hash.Length > MaxHashLength) return false;
            if (!ViewLink.TryDecode(hash, out state)) return false;
            normal = ViewLink.Encode(state);
            if (string.IsNullOrEmpty(normal) || normal.Length > MaxHashLength) { state = null; return false; }
            return true;
        }

        public static bool IsValidId(string id) {
            if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength) return false;
            foreach (char c in id) {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        // A thumbnail is base64 of a JPG or PNG file: at most MaxThumbChars characters and MaxThumbPixels per side.
        public static bool IsValidThumb(string thumb) {
            if (string.IsNullOrEmpty(thumb) || thumb.Length > MaxThumbChars) return false;
            byte[] bytes;
            try { bytes = Convert.FromBase64String(thumb); } catch (FormatException) { return false; }
            return IsSmallImage(bytes);
        }

        // True for a JPG or PNG file whose header gives a size of at most MaxThumbPixels per side.
        // The size is read before the file is decoded, so a file cannot ask for a very large texture.
        public static bool IsSmallImage(byte[] bytes) {
            return TryReadImageSize(bytes, out int w, out int h) && w <= MaxThumbPixels && h <= MaxThumbPixels;
        }

        // Reads the pixel size from the header of a PNG (IHDR) or JPG (start-of-frame segment) file.
        public static bool TryReadImageSize(byte[] bytes, out int width, out int height) {
            width = 0;
            height = 0;
            if (bytes == null || bytes.Length < 4) return false;
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) {
                if (bytes.Length < 24 || bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R') return false;
                // A size with the top byte set is above 16 million pixels per side: not a picture for this app.
                if (bytes[16] != 0 || bytes[20] != 0) return false;
                width = (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
                height = (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
                return width > 0 && height > 0;
            }
            if (bytes[0] != 0xFF || bytes[1] != 0xD8) return false;
            int i = 2;
            while (i + 4 <= bytes.Length) {
                if (bytes[i] != 0xFF) return false;
                int marker = bytes[i + 1];
                if (marker == 0xFF) { i++; continue; }                          // fill byte
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { i += 2; continue; } // no data
                if (marker == 0xD9 || marker == 0xDA) return false;             // end of image, or image data before a frame
                int length = (bytes[i + 2] << 8) | bytes[i + 3];
                if (length < 2) return false;
                bool frame = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                if (frame) {
                    if (i + 9 > bytes.Length) return false;
                    height = (bytes[i + 5] << 8) | bytes[i + 6];
                    width = (bytes[i + 7] << 8) | bytes[i + 8];
                    return width > 0 && height > 0;
                }
                i += 2 + length;
            }
            return false;
        }

        string NewId() {
            string id;
            do { id = NewIdText(); } while (IndexOf(id) >= 0);
            return id;
        }

        static string NewIdText() {
            return Guid.NewGuid().ToString("N").Substring(0, 12);
        }
    }
}
