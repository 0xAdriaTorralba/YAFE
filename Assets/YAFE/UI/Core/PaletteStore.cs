using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.UI {

    /// <summary>
    /// The custom palettes of the user. The list is kept in PlayerPrefs (key <see cref="PrefKey"/>) as the JSON text
    /// of PaletteCodec, the same text as an export file.
    ///
    /// The browser build keeps that text in a file of its own (<see cref="FileName"/>). PlayerPrefs is one file with all
    /// settings, so a changed setting in one tab replaced the palettes that another tab had saved. YAFEStorage.jslib
    /// merges the lists of all tabs. The palettes that an earlier version left in PlayerPrefs are added to the file.
    ///
    /// The store has no knowledge of the renderers: PaletteRuntime listens to <see cref="Changed"/> and gives the
    /// tables to the CPU and GPU colour code.
    /// </summary>
    public sealed class PaletteStore {

        public const string PrefKey = "yafe.palettes";
        public const string FileName = "palettes.json";
        /// The scene object that gets the answer of the browser storage (PaletteHost.OnStorageFlushed).
        public const string HostName = "YAFE Palettes";
        /// Added to the key: the palettes in PlayerPrefs that are in the file already (Hash128 of their text).
        public const string MovedSuffix = ".moved";
        public const int MaxPalettes = 64;
        /// Limit for the stops of all palettes together (keeps the saved text small).
        public const int MaxTotalStops = 4096;

        static PaletteStore instance;

        /// The store of the app (loaded from PlayerPrefs at first use).
        public static PaletteStore Instance {
            get {
                if (instance == null) {
                    instance = new PaletteStore(PrefKey, BookmarkBridge.InBrowser ? Application.persistentDataPath : null);
                    instance.Load();
                }
                return instance;
            }
        }

        readonly string prefKey;
        readonly string directory;   // of the file; null = the palettes are in PlayerPrefs
        readonly List<PaletteGradient> palettes = new List<PaletteGradient>();

        /// Names a palette cannot have (the built-in colormaps); set by PaletteRuntime.
        public Func<string, bool> IsReservedName;

        /// Names of palettes that are not in the store but are in the colormap lists now (the palette of a link); set by
        /// PaletteRuntime.
        public Func<string, bool> IsNameInUse;

        /// After every change of the list. The arguments are the old and the new name of a renamed palette, or nulls.
        public event Action<string, string> Changed;

        public PaletteStore(string prefKey, string directory = null) {
            this.prefKey = prefKey;
            this.directory = directory;
        }

        public int Count { get { return palettes.Count; } }

        /// A copy of the palette (a change of the copy does not change the store).
        public PaletteGradient Get(int index) {
            return palettes[index].Clone();
        }

        public string NameAt(int index) {
            return palettes[index].name;
        }

        public List<string> Names() {
            var names = new List<string>(palettes.Count);
            foreach (var g in palettes) names.Add(g.name);
            return names;
        }

        /// Index of the palette with this name (upper and lower case are equal), or -1.
        public int IndexOf(string name) {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < palettes.Count; i++) {
                if (string.Equals(palettes[i].name, name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        public PaletteGradient Find(string name) {
            int i = IndexOf(name);
            return i >= 0 ? palettes[i].Clone() : null;
        }

        public int TotalStops {
            get {
                int n = 0;
                foreach (var g in palettes) n += g.Count;
                return n;
            }
        }

        bool Reserved(string name) {
            return IsReservedName != null && IsReservedName(name);
        }

        bool InUse(string name) {
            return IsNameInUse != null && IsNameInUse(name);
        }

        /// A free name made from the wanted name: "Name", "Name 2", "Name 3"...
        /// ignoreIndex is the palette that can keep its own name.
        public string UniqueName(string wanted, int ignoreIndex = -1) {
            string stem = PaletteGradient.CleanName(wanted);
            if (stem.Length == 0) stem = "Palette";
            string candidate = stem;
            for (int n = 2; n < 100000; n++) {
                int used = IndexOf(candidate);
                if ((used < 0 || used == ignoreIndex) && !Reserved(candidate) && !InUse(candidate)) return candidate;
                string suffix = " " + n.ToString(CultureInfo.InvariantCulture);
                int room = PaletteGradient.MaxNameLength - suffix.Length;
                candidate = (stem.Length > room ? stem.Substring(0, room).TrimEnd() : stem) + suffix;
            }
            return candidate;
        }

        /// Why the palette cannot be saved at this index (-1 = as a new palette), or null when it can.
        public string Problem(PaletteGradient g, int replaceIndex) {
            if (g == null) return Loc.T("There is no palette.");
            string name = PaletteGradient.CleanName(g.name);
            if (name.Length == 0) return Loc.T("Give the palette a name.");
            if (!string.Equals(name, g.name, StringComparison.Ordinal)) return Loc.T("The name has characters that cannot be used.");
            if (Reserved(name)) return Loc.T("'{0}' is the name of a built-in colormap. Use another name.", name);
            int used = IndexOf(name);
            if (used >= 0 && used != replaceIndex) return Loc.T("There is a palette with the name '{0}'. Use another name.", palettes[used].name);
            if (used < 0 && InUse(name)) return Loc.T("There is a palette with the name '{0}'. Use another name.", name);
            if (g.Count < PaletteGradient.MinStops) return Loc.T("A palette needs 2 or more colour stops.");
            if (g.Count > PaletteGradient.MaxStops) return Loc.T("A palette can have at most {0} colour stops.", PaletteGradient.MaxStops);
            bool replace = replaceIndex >= 0 && replaceIndex < palettes.Count;
            if (!replace && palettes.Count >= MaxPalettes) return Loc.T("The palette list is full ({0} palettes). Delete a palette first.", MaxPalettes);
            int total = TotalStops - (replace ? palettes[replaceIndex].Count : 0) + g.Count;
            if (total > MaxTotalStops) return Loc.T("The palettes have too many colour stops together (limit {0}).", MaxTotalStops);
            return null;
        }

        /// Saves a copy of the palette at the index, or as a new palette (index -1). Returns its index, or -1 with
        /// the reason in 'problem'.
        public int Save(PaletteGradient g, int replaceIndex, out string problem) {
            problem = Problem(g, replaceIndex);
            if (problem != null) return -1;
            bool replace = replaceIndex >= 0 && replaceIndex < palettes.Count;
            string oldName = null, newName = null;
            if (replace) {
                if (!string.Equals(palettes[replaceIndex].name, g.name, StringComparison.Ordinal)) {
                    oldName = palettes[replaceIndex].name;
                    newName = g.name;
                    BookmarkBridge.NoteDeleted(FileName, oldName);
                }
                palettes[replaceIndex] = g.Clone();
            } else {
                palettes.Add(g.Clone());
                replaceIndex = palettes.Count - 1;
            }
            BookmarkBridge.NoteSaved(FileName, g.name);
            Persist();
            Notify(oldName, newName);
            return replaceIndex;
        }

        public bool Delete(int index) {
            if (index < 0 || index >= palettes.Count) return false;
            BookmarkBridge.NoteDeleted(FileName, palettes[index].name);
            palettes.RemoveAt(index);
            Persist();
            Notify(null, null);
            return true;
        }

        /// Adds the palettes of a file. A palette that is in the list with the same stops and the same name (or the
        /// name with a number, "Name 2", that an earlier import of the same file gave it) is not added again. Another
        /// palette with a used name gets a new name. Returns the number of palettes added; 'firstAdded' is the index
        /// of the first one (or of the equal palette that was there), or -1.
        public int Import(IList<PaletteGradient> list, out int notAdded, out int firstAdded) {
            int added = Add(list, out notAdded, out firstAdded);
            if (added > 0) {
                Persist();
                Notify(null, null);
            }
            return added;
        }

        int Add(IList<PaletteGradient> list, out int notAdded, out int firstAdded) {
            notAdded = 0;
            firstAdded = -1;
            int added = 0;
            if (list == null) return 0;
            foreach (var source in list) {
                if (source == null || source.Count < PaletteGradient.MinStops) { notAdded++; continue; }
                var g = source.Clone();
                g.name = PaletteGradient.CleanName(g.name);
                int same = IndexOfImported(g);
                if (same >= 0) {
                    if (firstAdded < 0) firstAdded = same;
                    continue;
                }
                g.name = UniqueName(g.name);
                if (Problem(g, -1) != null) { notAdded++; continue; }
                palettes.Add(g);
                if (firstAdded < 0) firstAdded = palettes.Count - 1;
                added++;
            }
            return added;
        }

        // A palette with the stops of g whose name is the name of g, or that name with a number ("Name 2").
        int IndexOfImported(PaletteGradient g) {
            for (int i = 0; i < palettes.Count; i++) {
                if (palettes[i].SameStopsAs(g) && SameOrNumberedName(palettes[i].name, g.name)) return i;
            }
            return -1;
        }

        static bool SameOrNumberedName(string existing, string wanted) {
            if (string.Equals(existing, wanted, StringComparison.OrdinalIgnoreCase)) return true;
            int space = existing.LastIndexOf(' ');
            if (space <= 0 || space == existing.Length - 1) return false;
            for (int k = space + 1; k < existing.Length; k++) {
                if (existing[k] < '0' || existing[k] > '9') return false;
            }
            string stem = existing.Substring(0, space).TrimEnd();
            if (string.Equals(stem, wanted, StringComparison.OrdinalIgnoreCase)) return true;
            // UniqueName shortens a long name to make room for the number.
            return existing.Length >= PaletteGradient.MaxNameLength - 1 && stem.Length > 0 && wanted.Length > stem.Length
                && wanted.StartsWith(stem, StringComparison.OrdinalIgnoreCase);
        }

        /// The JSON text of one palette, or of all palettes (index -1).
        public string ExportJson(int index) {
            if (index >= 0 && index < palettes.Count) return PaletteCodec.ToJson(new List<PaletteGradient> { palettes[index] }, true);
            return PaletteCodec.ToJson(palettes, true);
        }

        // ---------------------------------------------------------------- persistence

        /// Reads the list again from PlayerPrefs or from the file. Palettes that cannot be used are left out.
        public void Load() {
            palettes.Clear();
            string old = PlayerPrefs.GetString(prefKey, "");
            if (directory == null) { Read(old); return; }

            string path = Path.Combine(directory, FileName);
            bool exists = File.Exists(path);
            if (exists) {
                try { Read(File.ReadAllText(path)); }
                catch (Exception e) { Debug.LogWarning("[Palettes] the palette file could not be read: " + e.Message); }
            }
            // The palettes of an earlier version. The text stays in PlayerPrefs, so that version can still show them. It is
            // read one time: a palette that is deleted later does not come back. It is read again only when that version
            // changed it, or when the file is not there (deleting the last palette leaves a file with an empty list).
            if (string.IsNullOrEmpty(old)) return;
            string moved = Hash128.Compute(old).ToString();
            if (exists && PlayerPrefs.GetString(prefKey + MovedSuffix, "") == moved) return;
            int added = Add(PaletteCodec.ParseJson(old).palettes, out int notAdded, out _);
            if (added > 0 && !WriteFile(null)) return;   // the scene object is not there yet
            // At the first start, another tab can have moved these palettes already, and changed or deleted some of them.
            if (added > 0 && !exists) BookmarkBridge.NoteMoved(path);
            Debug.Log("[Palettes] " + added + " palettes of an earlier version added, " + notAdded + " not added");
            if (notAdded > 0) return;   // the list is full: try again at the next start
            PlayerPrefs.SetString(prefKey + MovedSuffix, moved);
            PlayerPrefs.Save();
        }

        void Read(string text) {
            if (string.IsNullOrEmpty(text)) return;
            var result = PaletteCodec.ParseJson(text);
            if (result.emptyList) return;
            if (!result.Ok) {
                Debug.LogWarning("[Palettes] the saved palettes could not be read: " + result.error);
                return;
            }
            foreach (var g in result.palettes) {
                string name = g.name;
                g.name = PaletteGradient.CleanName(g.name);
                if (g.name.Length == 0 || IndexOf(g.name) >= 0 || Reserved(g.name) || InUse(g.name)) g.name = UniqueName(g.name);
                if (Problem(g, -1) != null) continue;
                palettes.Add(g);
                // The next save stores it with the new name only.
                if (g.name != name && !palettes.Exists(p => p.name == name)) BookmarkBridge.NoteDeleted(FileName, name);
            }
        }

        /// Reads the list again and tells the listeners (after a change of PlayerPrefs outside the store).
        public void Reload() {
            Load();
            Notify(null, null);
        }

        void Persist() {
            if (directory != null) { WriteFile(HostName); return; }
            if (palettes.Count == 0) PlayerPrefs.DeleteKey(prefKey);
            else PlayerPrefs.SetString(prefKey, PaletteCodec.ToJson(palettes, false));
            PlayerPrefs.Save();
        }

        bool WriteFile(string answerTo) {
            if (!BookmarkFile.Write(directory, FileName, PaletteCodec.ToJson(palettes, false), out string error)) {
                Debug.LogWarning("[Palettes] the palette file was not written: " + error);
                return false;
            }
            BookmarkBridge.Flush(answerTo, "OnStorageFlushed");
            return true;
        }

        void Notify(string oldName, string newName) {
            var handler = Changed;
            if (handler != null) handler(oldName, newName);
        }
    }
}
