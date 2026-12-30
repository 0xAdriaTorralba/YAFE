using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.UI {

    /// <summary>
    /// The state of the colour palette editor, without its controls: the palette that is edited (a copy; the store
    /// changes only at Save), the selected colour stop and the status line. The shell editor (ToolkitShellPalette) shows this state and calls
    /// these methods.
    ///
    /// An action that would lose changes that are not saved (another palette, a new palette, close) and the delete of
    /// a saved palette need two requests: the first one only writes a warning to <see cref="Status"/>.
    /// </summary>
    public sealed class PaletteEditSession {

        public readonly PaletteStore Store;

        /// The palette that is edited. Change it only with the methods of the session.
        public PaletteGradient Working { get; private set; }
        /// Index of the edited palette in the store; -1 for a new palette that is not saved.
        public int StoreIndex { get; private set; }
        /// Index of the selected colour stop.
        public int Selected { get; private set; }
        public string Status { get; private set; }
        public bool StatusIsWarning { get; private set; }
        /// Another number after every change that the controls must show.
        public int Version { get; private set; }

        /// After a successful Save: the name of the saved palette.
        public event Action<string> Saved;

        PaletteGradient saved;   // the stored state of the edited palette; null for a new palette
        string armed;            // the action that got its warning and waits for the second request

        public PaletteEditSession(PaletteStore store) {
            Store = store;
            Status = "";
            Open(null);
        }

        /// True when the edited palette is not in the store as it is shown.
        public bool Dirty {
            get { return saved == null || !Working.SameAs(saved); }
        }

        public bool IsNew { get { return StoreIndex < 0; } }

        /// True when an action that leaves the palette would lose work: changes of a saved palette, or a new
        /// palette whose colours are not the first colours any more.
        public bool HasUnsavedWork {
            get { return IsNew ? !Working.SameStopsAs(PaletteGradient.Default("")) : Dirty; }
        }

        public PaletteStop SelectedStop { get { return Working[Selected]; } }

        // ---------------------------------------------------------------- palettes

        /// Starts with the palette of this name. Without it: the first palette of the store, or a new palette when
        /// the store is empty. Changes that are not saved are dropped.
        public void Open(string preferredName) {
            armed = null;
            int index = Store.IndexOf(preferredName);
            if (index < 0 && Store.Count > 0) index = 0;
            if (index >= 0) Load(index); else StartNew(PaletteGradient.Default(Store.UniqueName(Loc.T("Palette {0}", 1))));
            Say(IsNew ? Loc.T("New palette. Change the colours, then press Save.") : "", false);
        }

        void Load(int index) {
            StoreIndex = index;
            saved = Store.Get(index);
            Working = saved.Clone();
            Selected = 0;
            Version++;
        }

        void StartNew(PaletteGradient g) {
            StoreIndex = -1;
            saved = null;
            Working = g;
            Selected = 0;
            Version++;
        }

        // First request of an action that loses something: writes the warning and returns false.
        bool Confirmed(string action, bool needed, string warning) {
            bool again = armed == action;
            armed = null;
            if (!needed || again) return true;
            armed = action;
            Say(warning, true);
            return false;
        }

        // text: "The changes of '{0}' are not saved. ...".
        string NotSaved(string text) { return Loc.T(text, Working.name); }

        public bool SelectPalette(int index) {
            if (index < 0 || index >= Store.Count) return false;
            if (index == StoreIndex) { armed = null; return true; }
            if (!Confirmed("select:" + index.ToString(CultureInfo.InvariantCulture), HasUnsavedWork, NotSaved("The changes of '{0}' are not saved. Select the palette again to drop them, or press Save."))) return false;
            Load(index);
            Say("", false);
            return true;
        }

        public bool NewPalette() {
            if (!Confirmed("new", HasUnsavedWork, NotSaved("The changes of '{0}' are not saved. Press New palette again to drop them, or press Save."))) return false;
            StartNew(PaletteGradient.Default(Store.UniqueName(Loc.T("Palette {0}", Store.Count + 1))));
            Say(Loc.T("New palette. Change the colours, then press Save."), false);
            return true;
        }

        /// A new palette with the colours that are shown. The palette it comes from keeps its saved colours.
        public bool Duplicate() {
            armed = null;
            var copy = Working.Clone();
            copy.name = Store.UniqueName(Working.name.Length > 0 ? Loc.T("{0} copy", Working.name) : Loc.T("Palette"));
            int keep = Selected;
            StartNew(copy);
            Selected = Mathf.Clamp(keep, 0, Working.Count - 1);
            Say(Loc.T("Copy made. Press Save to keep '{0}'.", copy.name), false);
            return true;
        }

        public bool Revert() {
            armed = null;
            if (StoreIndex >= 0) {
                Load(StoreIndex);
                Say(Loc.T("The saved colours of '{0}' are back.", Working.name), false);
            } else {
                StartNew(PaletteGradient.Default(Working.name));
                Say(Loc.T("The new palette has its first colours again."), false);
            }
            return true;
        }

        public bool Save() {
            armed = null;
            Working.name = PaletteGradient.CleanName(Working.name);
            string problem;
            int index = Store.Save(Working, StoreIndex, out problem);
            if (index < 0) {
                Version++;
                Say(problem, true);
                return false;
            }
            StoreIndex = index;
            saved = Store.Get(index);
            Version++;
            Say(Loc.T("Saved '{0}'.", Working.name), false);
            var handler = Saved;
            if (handler != null) handler(Working.name);
            return true;
        }

        /// Deletes the saved palette (second request), or drops a new palette that is not saved.
        public bool DeletePalette() {
            if (StoreIndex < 0) {
                if (!Confirmed("delete", HasUnsavedWork, Loc.T("'{0}' is not saved. Press Delete palette again to drop it.", Working.name))) return false;
                string dropped = Working.name;
                if (Store.Count > 0) Load(0); else StartNew(PaletteGradient.Default(Store.UniqueName(Loc.T("Palette {0}", 1))));
                Say(Loc.T("'{0}' was not saved; it is gone.", dropped), false);
                return true;
            }
            string name = Store.NameAt(StoreIndex);
            if (!Confirmed("delete", true, Loc.T("Press Delete palette again to delete '{0}'. This cannot be undone.", name))) return false;
            int index = StoreIndex;
            Store.Delete(index);
            if (Store.Count > 0) Load(Mathf.Min(index, Store.Count - 1));
            else StartNew(PaletteGradient.Default(Store.UniqueName(Loc.T("Palette {0}", 1))));
            Say(Loc.T("Deleted '{0}'.", name), false);
            return true;
        }

        /// True when the editor can close. With changes that are not saved, the first request only warns.
        public bool RequestClose() {
            return Confirmed("close", HasUnsavedWork, NotSaved("The changes of '{0}' are not saved. Close again to drop them, or press Save."));
        }

        // ---------------------------------------------------------------- editing

        public void SetName(string raw) {
            armed = null;
            string name = PaletteGradient.CleanName(raw);
            if (string.Equals(name, Working.name, StringComparison.Ordinal)) { Version++; return; }
            Working.name = name;
            Version++;
            Say(name.Length == 0 ? Loc.T("Give the palette a name.") : "", name.Length == 0);
        }

        public void SelectStop(int index) {
            if (Working.Count == 0) return;
            Selected = Mathf.Clamp(index, 0, Working.Count - 1);
            Version++;
        }

        /// Selects the next (+1) or the previous (-1) stop; after the last stop comes the first one.
        public void SelectNext(int delta) {
            int n = Working.Count;
            if (n == 0) return;
            Selected = ((Selected + delta) % n + n) % n;
            Version++;
        }

        /// Adds a stop with the colour the gradient has at that position, and selects it. Returns its index, or -1
        /// when the palette is full.
        public int AddStop(int position) {
            armed = null;
            position = PaletteGradient.ClampPosition(position);
            int index = Working.Add(position, Working.ColorAt(Mathf.Min(position, PaletteGradient.Scale - 1)));
            if (index < 0) {
                Say(Loc.T("A palette can have at most {0} colour stops.", PaletteGradient.MaxStops), true);
                return -1;
            }
            Selected = index;
            Version++;
            Say("", false);
            return index;
        }

        /// Adds a stop in the middle of the largest gap between two stops (the gap over the end of the cycle counts).
        public int AddStopInLargestGap() {
            int n = Working.Count;
            if (n == 0) return AddStop(0);
            int best = 0;
            long bestGap = -1;
            for (int i = 0; i < n; i++) {
                long from = Working[i].position;
                long to = i + 1 < n ? Working[i + 1].position : (long)Working[0].position + PaletteGradient.Scale;
                if (to - from > bestGap) { bestGap = to - from; best = i; }
            }
            long middle = Working[best].position + bestGap / 2;
            if (middle >= PaletteGradient.Scale) middle -= PaletteGradient.Scale;
            return AddStop((int)middle);
        }

        public bool DeleteStop() {
            armed = null;
            if (Working.Count <= PaletteGradient.MinStops) {
                Say(Loc.T("A palette needs 2 or more colour stops."), true);
                return false;
            }
            Working.RemoveAt(Selected);
            Selected = Mathf.Clamp(Selected, 0, Working.Count - 1);
            Version++;
            Say("", false);
            return true;
        }

        public void MoveSelected(int position) {
            armed = null;
            if (Working.Count == 0) return;
            Selected = Working.Move(Selected, position);
            Version++;
        }

        public void SetSelectedColor(Color32 color) {
            armed = null;
            if (Working.Count == 0) return;
            Working.SetColor(Selected, color);
            Version++;
        }

        // ---------------------------------------------------------------- files

        /// Adds the palettes of a file to the store. Without changes that are not saved, the first palette of the
        /// file is then the edited palette. Returns the number of palettes added.
        public int Import(string fileName, string text) {
            armed = null;
            var result = PaletteCodec.Parse(text, fileName);
            if (!result.Ok) {
                Say(Loc.T("Import: {0}", result.error), true);
                return 0;
            }
            int notAdded, first;
            bool wasDirty = HasUnsavedWork;
            int added = Store.Import(result.palettes, out notAdded, out first);
            int left = notAdded + result.skipped;
            string message;
            if (added == 0 && first >= 0) message = Loc.T("These palettes are in the list already.");
            else if (added == 0) message = Loc.T(Store.Count >= PaletteStore.MaxPalettes ? "No palette was added (the palette list is full)." : "No palette was added.");
            else message = Loc.Count(added, "Imported {0} palette.", "Imported {0} palettes.");
            if (left > 0) message += " " + Loc.T("{0} not added (not usable, or over the limits).", left);
            if (result.format == "ugr" && added > 0) message += " " + Loc.T("Ultra Fractal curves are read as straight segments.");
            if (first >= 0 && !wasDirty) Load(first);
            else if (StoreIndex >= 0) saved = Store.Get(StoreIndex);
            Version++;
            Say(message, added == 0 && first < 0);
            return added;
        }

        /// The text of an export file: the palette as it is shown, or every saved palette.
        public string ExportJson(bool all) {
            if (all) return Store.ExportJson(-1);
            return PaletteCodec.ToJson(new List<PaletteGradient> { Working }, true);
        }

        public string ExportFileName(bool all) {
            if (all) return "yafe-palettes.json";
            var sb = new System.Text.StringBuilder();
            foreach (char c in Working.name) {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            string stem = sb.ToString().Trim('-');
            return "yafe-palette-" + (stem.Length > 0 ? stem : "export") + ".json";
        }

        public void Say(string message, bool warning) {
            Status = message ?? "";
            StatusIsWarning = warning;
            Version++;
        }
    }
}
