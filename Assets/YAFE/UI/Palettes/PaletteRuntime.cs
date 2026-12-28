using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using YAFE.Compute;
using YAFE.GPU;
using YAFE.Localization;

namespace YAFE.UI {

    // Custom palettes at runtime: connects the palette store (PaletteStore, saved in PlayerPrefs) with the colour
    // code of the pages.
    //  - Each palette becomes a table of 256 colours (PaletteGradient.BuildLut). The CPU page gets the tables through
    //    Colormaps.SetCustomPalettes (C# kernel and Web Workers), the GPU page through
    //    FractalCatalog.SetCustomPalettes (palette texture). Both pages show a palette with the same colours when the
    //    GPU palette options have their first values (offset 0, density 0.03, no cycling).
    //  - The palettes are in the colormap choice of both 2D pages, after the built-in maps.
    //  - The row "Edit palettes..." in the options panel of both 2D pages opens the editor of the shell (ShellEditor).
    //  - Shared-view links: see PrepareLink. The palette of a link is temporary: it is not in the store until the user
    //    presses "Save palette" (the row under the colormaps, SaveRowId).
    public static class PaletteRuntime {

        public const string HostName = PaletteStore.HostName;
        public const string EditRowLabel = "Edit palettes...";
        public const string SaveRowId = "palettes:save";

        // The palette editor of the UI Toolkit shell ([43] M3), set while the shell is on: the options row opens it
        // instead of the uGUI editor, and the browser file and the browser check go to it while it is open.
        public static IPaletteEditorView ShellEditor { get; set; }

        static bool initialised, rowsRegistered;
        static readonly Dictionary<string, string> linkCodes = new Dictionary<string, string>(StringComparer.Ordinal);

        public static PaletteStore Store {
            get {
                Ensure();
                return PaletteStore.Instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init() {
            // Before the first scene: the pages fill their colormap lists in Awake / Start.
            Ensure();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            if (!rowsRegistered) {
                rowsRegistered = true;
                foreach (var page in new[] { YafePage.Cpu2D, YafePage.Gpu2D }) {
                    var p = page;
                    OptionsPanelRegistry.Register(p, root => Options.Button(SaveRowId, "Save palette", () => SaveLinkPalette(p),
                                                                            visible: () => IsTemporary(ColormapOf(p))));
                    OptionsPanelRegistry.Register(p, root => Options.Button("palettes:edit", EditRowLabel, () => {
                        var shell = ShellEditor;
                        if (shell != null) shell.Open(p);
                    }));
                }
            }
        }

        static void Ensure() {
            if (initialised) return;
            initialised = true;
            var store = PaletteStore.Instance;
            store.IsReservedName = IsBuiltInName;
            store.IsNameInUse = name => TemporaryIndex(name, StringComparison.OrdinalIgnoreCase) >= 0;
            store.Load();   // again, now that the store knows the names of the built-in colormaps
            store.Changed += OnStoreChanged;
            Push(null, null);
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
            if (PageSwitcher.Find() == null) return;   // only the app scene
            linkPalettes.Clear();
            // The saved palettes decide (a test, or another tab of the browser, can have changed them).
            PaletteStore.Instance.Load();
            Push(null, null);
            if (GameObject.Find(HostName) == null) new GameObject(HostName).AddComponent<PaletteHost>();
        }

        static void OnStoreChanged(string oldName, string newName) {
            if (oldName != null && newName != null) {
                // A renamed palette stays the saved colormap of a page (RememberSettings saves the name).
                foreach (var page in new[] { YafePage.Cpu2D, YafePage.Gpu2D }) {
                    string key = RememberSettings.Key(page, "colormap.name");
                    if (PlayerPrefs.GetString(key, "") == oldName) PlayerPrefs.SetString(key, newName);
                }
                PlayerPrefs.Save();
            }
            Push(oldName, newName);
        }

        /// True for the name of a built-in colormap of the CPU page or a built-in colour mode of the GPU page.
        public static bool IsBuiltInName(string name) {
            if (string.IsNullOrEmpty(name)) return false;
            if (string.Equals(name, PreviewName, StringComparison.OrdinalIgnoreCase)) return true;   // reserved too
            foreach (string n in Colormaps.Names) {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            foreach (var mode in FractalCatalog.ColorModes2D) {
                if (string.Equals(mode.DisplayName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Gives the tables of all palettes to the CPU and GPU colour code and tells the open pages.
        static void Push(string renamedFrom, string renamedTo) {
            var store = PaletteStore.Instance;
            var names = store.Names();
            var tables = new List<Color32[]>(names.Count);
            for (int i = 0; i < names.Count; i++) tables.Add(store.Get(i).BuildLut());
            foreach (var g in linkPalettes) { names.Add(g.name); tables.Add(g.BuildLut()); }
            if (previewTable != null) { names.Add(PreviewName); tables.Add(previewTable); }
            Colormaps.SetCustomPalettes(names, tables);
            var before = new Dictionary<string, PaletteDefinition>(StringComparer.Ordinal);
            foreach (string name in FractalCatalog.CustomPaletteNames()) before[name] = Definition(name);
            FractalCatalog.SetCustomPalettes(names, tables);
            // A palette with the same name and colours keeps its definition. The picture of another one is old.
            foreach (var old in before) if (!ReferenceEquals(Definition(old.Key), old.Value)) Swatches.Forget(old.Key);
            linkCodes.Clear();
            foreach (var listener in UnityEngine.Object.FindObjectsByType<ParametersListener2D>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                try { listener.RefreshColormapOptions(renamedFrom, renamedTo); }
                catch (Exception e) { Debug.LogWarning("[Palettes] " + listener.GetType().Name + " colormap list: " + e); }
            }
        }

        static PaletteDefinition Definition(string name) {
            return FractalCatalog.FindPalette(FractalCatalog.CustomPalettePrefix + name);
        }

        // ---------------------------------------------------------------- pages

        static ChoiceParameter Colormap(YafePage page) {
            var layout = ResponsiveLayout.Instance;
            return layout != null ? PageOptions.For2D(layout.GetPage(page))?.Colormap : null;
        }

        /// The colormap the page shows, or null.
        public static string ColormapOf(YafePage page) {
            return Colormap(page)?.Selected;
        }

        /// Makes the palette the colormap of the page, as a choice in the colormap list. False when the page has
        /// no such colormap.
        public static bool UseOnPage(YafePage page, string name) {
            var colormap = Colormap(page);
            return colormap != null && colormap.Select(name);
        }

        // ---------------------------------------------------------------- live preview ([43] M4)

        // While the shell's palette editor has changes that are not saved, the page shows them: the working gradient is
        // a temporary colormap (PreviewName, after the saved palettes) and the page uses it. PreviewOff goes back to
        // the colormap the page had before (Back, discard, Revert) or to the saved palette (Save). The preview is not
        // in the store: it is never saved, and a reload of the app starts without it.
        public const string PreviewName = "Editing (preview)";

        static Color32[] previewTable;
        static string previewBefore;
        static YafePage previewPage;

        public static bool Previewing { get { return previewTable != null; } }

        /// True while PreviewOff gives the page the colormap from before the preview. The user did not choose it now.
        public static bool RestoringColormap { get; private set; }

        /// Shows the gradient on the 2D page as the temporary colormap. False when the page has no colormap list.
        public static bool PreviewOn(YafePage page, PaletteGradient gradient) {
            if (gradient == null || (page != YafePage.Cpu2D && page != YafePage.Gpu2D)) return false;
            if (previewTable != null && previewPage != page) PreviewOff();
            bool first = previewTable == null;
            if (first) {
                string current = ColormapOf(page);
                if (current == null) return false;
                previewBefore = current;
                previewPage = page;
            }
            previewTable = gradient.BuildLut();
            Push(null, null);
            if (!UseOnPage(page, PreviewName)) {
                previewTable = null;
                Push(null, null);
                return false;
            }
            return true;
        }

        /// Ends the preview. use: the colormap the page shows after it (null: the colormap from before the preview).
        public static void PreviewOff(string use = null) {
            if (previewTable == null) return;
            // First the real colormap (the preview is still in the list), then the list without the preview: the page
            // keeps its colormap and is not drawn with the first colormap in between.
            if (string.IsNullOrEmpty(use) || !UseOnPage(previewPage, use)) {
                RestoringColormap = true;
                try { UseOnPage(previewPage, previewBefore); }
                finally { RestoringColormap = false; }
            }
            previewTable = null;
            previewBefore = null;
            Push(null, null);
        }

        // ---------------------------------------------------------------- shared-view links

        // The palettes that came with a link, after the saved palettes in the colormap lists. They are not in the store:
        // a link cannot fill the list of the user, and a reload of the app starts without them. A new link palette
        // replaces the ones that no page shows, so there are never more than one for each 2D page and the new one.
        static readonly List<PaletteGradient> linkPalettes = new List<PaletteGradient>();

        static int TemporaryIndex(string name, StringComparison comparison) {
            return string.IsNullOrEmpty(name) ? -1 : linkPalettes.FindIndex(g => string.Equals(g.name, name, comparison));
        }

        /// True for the palette of a link that the user did not save.
        public static bool IsTemporary(string colormap) {
            return linkPalettes.Count > 0 && TemporaryIndex(colormap, StringComparison.Ordinal) >= 0;
        }

        /// Puts the link palette that the page shows in the saved palettes. The page keeps it as its colormap, and it
        /// is the saved colormap of the page from then on.
        /// False when the page shows no link palette, or when the store cannot keep it (the page log says why).
        public static bool SaveLinkPalette(YafePage page) {
            int index = TemporaryIndex(ColormapOf(page), StringComparison.Ordinal);
            if (index < 0) return false;
            var palette = linkPalettes[index];
            linkPalettes.RemoveAt(index);   // the store can use the name now
            bool saved = Store.Save(palette, -1, out string problem) >= 0;
            if (saved) {
                // The user keeps the palette that the page shows: it is the choice of the user now. A change event
                // comes only when the place of the palette in the list changes.
                RememberSettings.RememberColormap(page, palette.name);
            } else {
                linkPalettes.Insert(index, palette);
            }
            LogsController.UpdateLogs(new[] { saved ? Loc.T("Saved '{0}'.", palette.name) : problem }, saved ? "#75FF00" : "#FFA600");
            return saved;
        }

        // Drops the link palettes that no page shows.
        static void DropUnusedLinkPalettes() {
            string cpu = ColormapOf(YafePage.Cpu2D), gpu = ColormapOf(YafePage.Gpu2D);
            string behindPreview = previewTable != null ? previewBefore : null;
            for (int i = linkPalettes.Count - 1; i >= 0; i--) {
                string name = linkPalettes[i].name;
                if (name != cpu && name != gpu && name != behindPreview) linkPalettes.RemoveAt(i);
            }
        }

        /// The colour stops of a custom palette for a link (ViewLinkState.palette), or null for another colormap.
        public static string LinkCodeFor(string colormap) {
            if (string.IsNullOrEmpty(colormap)) return null;
            string code;
            if (linkCodes.TryGetValue(colormap, out code)) return code;
            var store = Store;
            int index = store.IndexOf(colormap);
            int temporary = TemporaryIndex(colormap, StringComparison.Ordinal);
            code = index >= 0 && string.Equals(store.NameAt(index), colormap, StringComparison.Ordinal)
                ? PaletteCodec.ToLinkCode(store.Get(index))
                : temporary >= 0 ? PaletteCodec.ToLinkCode(linkPalettes[temporary]) : null;
            linkCodes[colormap] = code;
            return code;
        }

        /// <summary>
        /// A shared-view link is about to be applied. The decision for custom palettes:
        ///  - A link to a view with a custom palette has the colour stops of the palette (key "pal"). When this
        ///    device has no palette with those stops, the palette becomes a temporary colormap with the name of the
        ///    link (or "Name 2" when that name is used for other colours). The link then selects it. It is saved only
        ///    when the user presses "Save palette" (SaveLinkPalette).
        ///  - A link that names a colormap this device does not have, without usable stops (a cut link): the colormap
        ///    of the page does not change, and the page log says so.
        ///  - Built-in colormaps: nothing changes here.
        /// Returns a note for the page log (also written to the console), or null.
        /// </summary>
        public static string PrepareLink(ViewLinkState link) {
            string note = PrepareLinkPalette(link);
            if (note != null) Debug.Log("[Palettes] " + note);
            return note;
        }

        static string PrepareLinkPalette(ViewLinkState link) {
            if (link == null || !link.Is2D || string.IsNullOrEmpty(link.colormap)) return null;
            if (IsBuiltInName(link.colormap)) return null;
            var store = Store;
            string wanted = PaletteGradient.CleanName(link.colormap);
            PaletteGradient fromLink = wanted.Length > 0 ? PaletteCodec.FromLinkCode(wanted, link.palette) : null;
            int existing = store.IndexOf(wanted);
            if (fromLink == null) {
                if (existing >= 0) {
                    link.colormap = store.NameAt(existing);
                    return null;
                }
                int temporary = TemporaryIndex(wanted, StringComparison.OrdinalIgnoreCase);
                if (temporary >= 0) {
                    link.colormap = linkPalettes[temporary].name;
                    return null;
                }
                link.colormap = null;   // the colormap of the page stays
                // The cleaned name: the text of a link must not put tags in a message of the app.
                return Loc.T("The palette '{0}' of the link is not on this device; the colormap did not change.", wanted);
            }
            if (existing >= 0 && store.Get(existing).SameStopsAs(fromLink)) {
                link.colormap = store.NameAt(existing);
                return null;
            }
            for (int i = 0; i < store.Count; i++) {
                if (store.Get(i).SameStopsAs(fromLink)) {
                    link.colormap = store.NameAt(i);   // the same colours under another name
                    return null;
                }
            }
            var known = linkPalettes.Find(g => g.SameStopsAs(fromLink));
            if (known != null) {
                link.colormap = known.name;
                return null;
            }
            DropUnusedLinkPalettes();
            fromLink.name = store.UniqueName(wanted);
            linkPalettes.Add(fromLink);
            Push(null, null);
            link.colormap = fromLink.name;
            return Loc.T("The palette '{0}' comes from the link. To keep it, use 'Save palette' in the colour options.", fromLink.name);
        }
    }

    // The palette editor of the UI Toolkit shell: PaletteRuntime.ShellEditor.
    public interface IPaletteEditorView {
        bool IsOpen { get; }
        PaletteEditSession Session { get; }
        // Opens the editor for the page; false when it cannot.
        bool Open(YafePage page);
        // The browser file input: "F<name>\n<text>" or "E<message>".
        void OnBrowserFile(string payload);
    }

    // Scene object of the custom palettes: receives the file of the browser file input, and has the hooks of the
    // browser check (~/yafe-work/pages-check/palettes-check.mjs: unityInstance.SendMessage("YAFE Palettes", ...)).
    public class PaletteHost : MonoBehaviour {

        // Browser file input (YAFEPaletteFiles.jslib): "F<name>\n<text>" or "E<message>".
        public void OnPaletteFile(string payload) {
            var shell = PaletteRuntime.ShellEditor;
            if (shell != null && shell.Session != null) shell.OnBrowserFile(payload);
        }

        // Answer of the browser after a change of the saved palettes: "ok" or "error: ...". The editor said "Saved" before
        // the answer, so an error replaces that message.
        public void OnStorageFlushed(string result) {
            Debug.Log("[Palettes] browser storage: " + result);
            if (result == "ok") return;
            string message = Loc.T("The browser did not store the palette list.");
            var shell = PaletteRuntime.ShellEditor;
            if (shell != null && shell.IsOpen && shell.Session != null) shell.Session.Say(message, true);
            LogsController.UpdateLogs(new[] { message }, "#FFA600");
            BookmarkController.ShellSurface?.ShowToast(message);
        }

        // ---- hooks of the browser check ----

        // Logs the palette state in one line.
        public void DebugState(string unused) {
            var store = PaletteRuntime.Store;
            var layout = ResponsiveLayout.Instance;
            var page = layout != null ? layout.ActivePage : YafePage.Welcome;
            var sb = new StringBuilder("[Palettes] state");
            sb.Append(" palettes=").Append(string.Join("|", store.Names().ToArray()));
            sb.Append(" page=").Append(page);
            sb.Append(" colormap=").Append(PaletteRuntime.ColormapOf(page) ?? "-");
            var shell = PaletteRuntime.ShellEditor;
            bool open = shell != null && shell.IsOpen && shell.Session != null;
            sb.Append(" editor=").Append(open ? "open" : "closed");
            if (open) {
                var s = shell.Session;
                sb.Append(" working=").Append(s.Working.name).Append(" stops=").Append(s.Working.Count)
                  .Append(" selected=").Append(s.Selected)
                  .Append(" position=").Append(PaletteCodec.PositionText(s.SelectedStop.position))
                  .Append(" color=").Append(PaletteGradient.ToHex(s.SelectedStop.Color))
                  .Append(" dirty=").Append(s.Dirty ? "yes" : "no")
                  .Append(" status=").Append(s.Status);
            }
            Debug.Log(sb.ToString());
        }

        // Logs the place of named, active scene objects as parts (0..1) of the canvas, origin top-left, so the
        // check can click them at any device pixel ratio: "name,name,...".
        public void DebugRects(string names) {
            float sw = Mathf.Max(1f, Screen.width), sh = Mathf.Max(1f, Screen.height);
            foreach (string raw in (names ?? "").Split(',')) {
                string name = raw.Trim();
                if (name.Length == 0) continue;
                var go = GameObject.Find(name);
                var rt = go != null ? go.transform as RectTransform : null;
                if (rt == null) { Debug.Log("[Palettes] rect " + name + " missing"); continue; }
                var canvas = rt.GetComponentInParent<Canvas>();
                Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                var corners = new Vector3[4];
                rt.GetWorldCorners(corners);
                Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                float x = Mathf.Min(a.x, b.x) / sw, w = Mathf.Abs(b.x - a.x) / sw;
                float y = (sh - Mathf.Max(a.y, b.y)) / sh, h = Mathf.Abs(b.y - a.y) / sh;
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "[Palettes] rect {0} x={1:F5} y={2:F5} w={3:F5} h={4:F5}", name, x, y, w, h));
            }
        }

        // Renders small images with the palette two times, with the C# kernel and with the Web Workers, and logs the
        // number of pixels that are different. In the WebGL build this compares the two kernels the CPU page uses.
        public void DebugCompareWorkers(string paletteName) {
            StartCoroutine(CompareWorkers(paletteName));
        }

        IEnumerator CompareWorkers(string paletteName) {
            int colormap = Colormaps.IndexOf(paletteName);
            if (!Colormaps.IsCustom(colormap)) {
                Debug.Log("[Palettes] workers-vs-csharp palette=" + paletteName + " result=no-such-palette");
                yield break;
            }
            if (!WebWorkerRenderer.IsAvailable) {
                Debug.Log("[Palettes] workers-vs-csharp palette=" + paletteName + " result=no-workers");
                yield break;
            }
            const int w = 160, h = 120;
            var cases = new[] {
                KernelParams.FromView(w, h, 2.0, 2.0, -0.5, 0.0, 150, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0.0, 0.0, colormap, true),
                KernelParams.FromView(w, h, 2.0, 2.0, 0.0, 0.0, 150, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Henriksen, true, -0.8, 0.156, colormap, true),
                KernelParams.FromView(w, h, 0.6, 0.6, -1.76, -0.03, 200, 2.0, 2, 5000, FractalFamily.BurningShip, FractalAlgorithm.Escape, false, 0.0, 0.0, colormap, true),
                KernelParams.FromView(w, h, 1.5, 1.5, 0.0, 0.0, 120, 2.0, 3, 5000, FractalFamily.Tricorn, FractalAlgorithm.Escape, true, 0.3, 0.5, colormap, true),
            };
            int pixels = 0, different = 0, maxDiff = 0, escaped = 0;
            for (int c = 0; c < cases.Length; c++) {
                KernelParams p = cases[c];
                Color32[] expected = FractalKernel.Render(in p);
                int job = WebWorkerRenderer.Start(p, c % 2 == 0 ? null : new[] { 4, 2, 1 });
                float start = Time.realtimeSinceStartup;
                while (job != 0 && WebWorkerRenderer.State(job) == WebWorkerRenderer.JobState.Running
                       && Time.realtimeSinceStartup - start < 30f) yield return null;
                var raw = new byte[w * h * 4];
                if (job == 0 || WebWorkerRenderer.State(job) != WebWorkerRenderer.JobState.Done || !WebWorkerRenderer.CopyResult(job, raw)) {
                    Debug.Log("[Palettes] workers-vs-csharp palette=" + paletteName + " result=job-failed case=" + c);
                    yield break;
                }
                for (int k = 0; k < expected.Length; k++) {
                    int d = Mathf.Max(Mathf.Abs(expected[k].r - raw[4 * k]), Mathf.Abs(expected[k].g - raw[4 * k + 1]),
                                      Mathf.Abs(expected[k].b - raw[4 * k + 2]));
                    if (d > 0) different++;
                    if (d > maxDiff) maxDiff = d;
                    if (expected[k].r + expected[k].g + expected[k].b > 0) escaped++;
                }
                pixels += expected.Length;
            }
            Debug.Log("[Palettes] workers-vs-csharp palette=" + paletteName + " result=compared cases=" + cases.Length
                      + " pixels=" + pixels + " coloured=" + escaped + " different=" + different + " maxdiff=" + maxDiff);
        }
    }
}
