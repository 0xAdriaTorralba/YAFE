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

        public static string Key(YafePage page, string what) {
            return "yafe." + page.ToString().ToLowerInvariant() + "." + what;
        }

        IEnumerator Start() {
            // TabGroupMain shows the welcome page in its Start; select the saved tab after that.
            yield return null;
            yield return null;
            int tab = PlayerPrefs.GetInt(PrefTab, 0);
            var group = FindObjectOfType<TabGroupMain>();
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
                PlayerPrefs.Save();
            }
            if (page != YafePage.Welcome && !restored.Contains(page) && layout.IsPageReady(page)) {
                restored.Add(page);
                RestoreAndTrack(page, layout.GetPage(page));
            }
        }

        void RestoreAndTrack(YafePage page, Transform root) {
            bool is3D = page == YafePage.Gpu3D;
            var colormap = Find<TMP_Dropdown>(root, is3D ? null : "Colormap Dropdown");
            var iterations = Find<Slider>(root, is3D ? "Max Iters Slider" : "Max Iterations Slider");

            if (colormap != null) {
                string key = Key(page, "colormap");
                if (PlayerPrefs.HasKey(key)) {
                    int v = Mathf.Clamp(PlayerPrefs.GetInt(key), 0, Mathf.Max(0, colormap.options.Count - 1));
                    if (v != colormap.value) colormap.value = v;
                }
                colormap.onValueChanged.AddListener(v => { PlayerPrefs.SetInt(key, v); PlayerPrefs.Save(); });
            }
            if (iterations != null) {
                string key = Key(page, "iterations");
                if (PlayerPrefs.HasKey(key)) {
                    float v = Mathf.Clamp(PlayerPrefs.GetFloat(key), iterations.minValue, iterations.maxValue);
                    if (!Mathf.Approximately(v, iterations.value)) {
                        iterations.value = v;
                        // The CPU page redraws when the slider is released (EventTrigger on the original slider).
                        var trigger = iterations.GetComponent<EventTrigger>();
                        if (trigger != null && EventSystem.current != null) trigger.OnPointerUp(new PointerEventData(EventSystem.current));
                    }
                }
                iterations.onValueChanged.AddListener(v => { PlayerPrefs.SetFloat(key, v); PlayerPrefs.Save(); });
            }
        }

        static T Find<T>(Transform root, string name) where T : Component {
            if (string.IsNullOrEmpty(name)) return null;
            var t = OptionsPanelBindings.FindDeep(root, name);
            return t != null ? t.GetComponent<T>() : null;
        }
    }
}
