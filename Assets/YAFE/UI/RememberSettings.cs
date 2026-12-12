using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    // Remembers the last tab, colormap and iteration count (PlayerPrefs) and restores them at start.
    // The multi-thread choice is stored by InterfaceController, the panel state by ResponsiveLayout.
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
            // TabGroupMain shows the welcome page in its Start; select the saved tab after that.
            yield return null;
            yield return null;
            // A shared link in the URL selects its own tab (ViewLinkController).
            int tab = ViewLinkController.StartupLink != null ? 0 : PlayerPrefs.GetInt(PrefTab, 0);
            var group = FindFirstObjectByType<TabGroupMain>();
            if (group != null && tab >= 1 && tab <= 3 && group.tabButtons != null) {
                var buttons = group.tabButtons.OrderBy(b => b.transform.GetSiblingIndex()).ToList();
                if (tab - 1 < buttons.Count && group.selectedTab != buttons[tab - 1]) group.OnTabSelected(buttons[tab - 1]);
            }
            tabRestored = true;
        }

        void LateUpdate() {
            var layout = ResponsiveLayout.Instance;
            if (layout == null || !tabRestored) return;
            var page = layout.ActivePage;
            if (page != lastSaved) {
                lastSaved = page;
                PlayerPrefs.SetInt(PrefTab, (int)page);
                SaveNow();
            }
            if (prefsDirty && Time.unscaledTime - lastChange >= SaveDelay) SaveNow();
            if (page != YafePage.Welcome && !restored.Contains(page) && layout.IsPageReady(page)) {
                restored.Add(page);
                RestoreAndTrack(page, layout.GetPage(page));
            }
        }

        void RestoreAndTrack(YafePage page, Transform root) {
            bool is3D = page == YafePage.Gpu3D;
            // The options of a shared link win over the saved ones; the controls are still tracked and saved.
            bool restoreSaved = !ViewLinkController.OverridesSavedOptions(page);
            var colormap = Find<TMP_Dropdown>(root, is3D ? null : "Colormap Dropdown");
            var iterations = Find<Slider>(root, is3D ? "Max Iters Slider" : "Max Iterations Slider");

            if (colormap != null) {
                // Stored by name, so a reordered or extended colormap list restores the same colormap.
                string key = Key(page, "colormap.name");
                string saved = PlayerPrefs.GetString(key, "");
                int v = string.IsNullOrEmpty(saved) ? -1 : colormap.options.FindIndex(o => o.text == saved);
                if (restoreSaved && v >= 0 && v != colormap.value) colormap.value = v;
                colormap.onValueChanged.AddListener(i => {
                    if (i < 0 || i >= colormap.options.Count) return;
                    // The live preview of the palette editor is a temporary colormap: it is never saved, so a reload
                    // during a preview starts with the colormap from before it ([43] M4.1).
                    if (IsUnsaved(colormap.options[i].text)) return;
                    PlayerPrefs.SetString(key, colormap.options[i].text);
                    SaveNow();
                });
            }
            if (iterations != null) {
                string key = Key(page, "iterations");
                if (restoreSaved && PlayerPrefs.HasKey(key)) {
                    float v = Mathf.Clamp(PlayerPrefs.GetFloat(key), iterations.minValue, iterations.maxValue);
                    if (!Mathf.Approximately(v, iterations.value)) {
                        iterations.value = v;
                        // The CPU page redraws when the slider is released (EventTrigger on the original slider).
                        var trigger = iterations.GetComponent<EventTrigger>();
                        if (trigger != null && EventSystem.current != null) trigger.OnPointerUp(new PointerEventData(EventSystem.current));
                    }
                }
                iterations.onValueChanged.AddListener(v => {
                    PlayerPrefs.SetFloat(key, v);
                    prefsDirty = true;
                    lastChange = Time.unscaledTime;
                });
            }
        }

        public static bool IsUnsaved(string colormapName) {
            return string.Equals(colormapName, PaletteRuntime.PreviewName, System.StringComparison.OrdinalIgnoreCase);
        }

        void SaveNow() {
            prefsDirty = false;
            PlayerPrefs.Save();
        }

        void OnApplicationPause(bool paused) { if (paused && prefsDirty) SaveNow(); }
        void OnApplicationFocus(bool focused) { if (!focused && prefsDirty) SaveNow(); }
        void OnDisable() { if (prefsDirty) SaveNow(); }

        static T Find<T>(Transform root, string name) where T : Component {
            if (string.IsNullOrEmpty(name)) return null;
            var t = OptionsPanelBindings.FindDeep(root, name);
            return t != null ? t.GetComponent<T>() : null;
        }
    }
}
