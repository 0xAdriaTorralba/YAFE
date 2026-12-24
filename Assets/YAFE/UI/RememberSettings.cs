using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.UI {

    // Remembers the last tab, colormap and iteration count (PlayerPrefs) and restores them at start.
    // The multi-thread choice is stored by InterfaceController, the panel state by ResponsiveLayout.
    // The tab and the options that a shared link sets are not saved: they are not a choice of the user. A change that the
    // user makes after the link is saved as always, one option at a time. A bookmark or a place of the gallery that the
    // user opens is a choice of the user: ViewLinkController saves its page, colormap and iterations also when the page
    // shows them already (RememberPage, RememberColormap, RememberIterations).
    public class RememberSettings : MonoBehaviour {

        public const string PrefTab = "yafe.tab";

        private readonly HashSet<YafePage> restored = new HashSet<YafePage>();
        private YafePage lastSaved = (YafePage)(-1);
        private bool tabRestored;
        // Slider ticks only mark the prefs dirty; they are written once the value rests (on WebGL every
        // PlayerPrefs.Save is an IndexedDB sync).
        private bool prefsDirty;
        private float lastChange;
        const float SaveDelay = 0.5f;

        public static string Key(YafePage page, string what) {
            return "yafe." + page.ToString().ToLowerInvariant() + "." + what;
        }

        IEnumerator Start() {
            // Select the saved page after the first frames (the shell and a link may choose first).
            yield return null;
            yield return null;
            // A shared link in the URL selects its own tab (ViewLinkController).
            int tab = ViewLinkController.StartupLink != null ? 0 : PlayerPrefs.GetInt(PrefTab, 0);
            if (tab >= 1 && tab <= 3) PageSwitcher.SelectPage((YafePage)tab);
            tabRestored = true;
        }

        void LateUpdate() {
            var layout = ResponsiveLayout.Instance;
            if (layout == null || !tabRestored) return;
            var page = layout.ActivePage;
            if (page != lastSaved) {
                lastSaved = page;
                // RememberPage saves the page of an opened bookmark before the page change shows here: one save is enough.
                if (!ViewLinkController.IsLinkTab(page) && PlayerPrefs.GetInt(PrefTab, 0) != (int)page) {
                    PlayerPrefs.SetInt(PrefTab, (int)page);
                    SaveNow();
                }
            }
            if (prefsDirty && Time.unscaledTime - lastChange >= SaveDelay) SaveNow();
            if (page != YafePage.Welcome && !restored.Contains(page) && layout.IsPageReady(page)) {
                restored.Add(page);
                RestoreAndTrack(page, layout.GetPage(page));
            }
        }

        void RestoreAndTrack(YafePage page, Transform root) {
            // The options of a shared link win over the saved ones; the changes of the user are still tracked and saved.
            bool restoreSaved = !ViewLinkController.OverridesSavedOptions(page);
            if (page == YafePage.Gpu3D) {
                var options = PageOptions.For3D(root);
                if (options != null) TrackIterations(page, options.Iterations, restoreSaved);
            } else {
                var options = PageOptions.For2D(root);
                if (options == null) return;
                TrackColormap(page, options.Colormap, restoreSaved);
                TrackIterations(page, options.Iterations, restoreSaved);
            }
        }

        // Stored by name, so a reordered or extended colormap list restores the same colormap.
        void TrackColormap(YafePage page, ChoiceParameter colormap, bool restoreSaved) {
            string key = Key(page, "colormap.name");
            if (restoreSaved) colormap.Select(PlayerPrefs.GetString(key, ""));
            colormap.Changed += () => {
                // Not a choice of the user: a link, or the end of a preview, which gives the page its colormap back.
                if (ViewLinkController.SettingFromLink || PaletteRuntime.RestoringColormap) return;
                // The live preview of the palette editor is a temporary colormap: it is never saved, so a reload
                // during a preview starts with the colormap from before it ([43] M4.1).
                if (colormap.Selected == null || IsUnsaved(colormap.Selected)) return;
                PlayerPrefs.SetString(key, colormap.Selected);
                SaveNow();
            };
        }

        // Stored as a float, the type of the values that are already saved on the devices.
        void TrackIterations(YafePage page, NumberParameter iterations, bool restoreSaved) {
            string key = Key(page, "iterations");
            // The CPU page draws its views again on a release.
            if (restoreSaved && PlayerPrefs.HasKey(key) && iterations.Set(Mathf.RoundToInt(PlayerPrefs.GetFloat(key)))) iterations.Release();
            iterations.Changed += value => {
                if (ViewLinkController.SettingFromLink) return;
                PlayerPrefs.SetFloat(key, value);
                prefsDirty = true;
                lastChange = Time.unscaledTime;
            };
        }

        // The temporary colormaps: the preview of the palette editor and the palette of a link. The next start of the app
        // does not have them.
        public static bool IsUnsaved(string colormapName) {
            return PaletteRuntime.IsTemporary(colormapName) || string.Equals(colormapName, PaletteRuntime.PreviewName, System.StringComparison.OrdinalIgnoreCase);
        }

        /// Saves the colormap as the choice of the user for the page. This is for a choice that gives no change event:
        /// the page shows the colormap already (a link selected it) and the user keeps it: Save in the palette editor,
        /// "Save palette", a pick of that colormap in the options or in the library, a bookmark or a place of the
        /// gallery that has it. A temporary colormap is not saved.
        /// Only for an action of the user: there is no check here for a link that is being applied or for the end of
        /// a preview (ViewLinkController.SettingFromLink, PaletteRuntime.RestoringColormap), as the change event has.
        public static void RememberColormap(YafePage page, string colormapName) {
            if (string.IsNullOrEmpty(colormapName) || IsUnsaved(colormapName)) return;
            string key = Key(page, "colormap.name");
            if (PlayerPrefs.GetString(key, "") == colormapName) return;
            PlayerPrefs.SetString(key, colormapName);
            PlayerPrefs.Save();
        }

        /// Saves the iteration count as the choice of the user for the page, as RememberColormap does for the
        /// colormap: the page shows the count already (a link set it), and the user opens a bookmark or a place of the
        /// gallery that has it. That gives no change event. Only for an action of the user.
        public static void RememberIterations(YafePage page, int iterations) {
            string key = Key(page, "iterations");
            if (PlayerPrefs.HasKey(key) && PlayerPrefs.GetFloat(key) == iterations) return;
            PlayerPrefs.SetFloat(key, iterations);
            PlayerPrefs.Save();
        }

        /// Saves the page as the page of the next start: a link shows the page already, and the user opens a bookmark
        /// or a place of the gallery of that page. That gives no page change. Only for an action of the user.
        public static void RememberPage(YafePage page) {
            int tab = (int)page;
            if (tab < 1 || tab > 3 || PlayerPrefs.GetInt(PrefTab, 0) == tab) return;
            PlayerPrefs.SetInt(PrefTab, tab);
            PlayerPrefs.Save();
        }

        void SaveNow() {
            prefsDirty = false;
            PlayerPrefs.Save();
        }

        void OnApplicationPause(bool paused) { if (paused && prefsDirty) SaveNow(); }
        void OnApplicationFocus(bool focused) { if (!focused && prefsDirty) SaveNow(); }
        void OnDisable() { if (prefsDirty) SaveNow(); }
    }
}
