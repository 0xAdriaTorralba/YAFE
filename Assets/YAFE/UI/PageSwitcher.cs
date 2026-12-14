using System.Collections.Generic;
using UnityEngine;

namespace YAFE.UI {

    // The pages of the app. Welcome is the state before the first page is chosen (the scene starts with no page open).
    public enum YafePage { Welcome = 0, Cpu2D = 1, Gpu2D = 2, Gpu3D = 3 }

    // Shows one page of FractalsUIScene and hides the others ([43] task E; it replaces the uGUI tab bar, TabGroupMain).
    // The pages are the children of the page area: the 2D CPU page, the 2D GPU page and the 3D page. A page runs its
    // renderers only while it is active.
    [DisallowMultipleComponent]
    public class PageSwitcher : MonoBehaviour {

        // In YafePage order: Cpu2D, Gpu2D, Gpu3D.
        public List<GameObject> pages = new List<GameObject>();

        public static PageSwitcher Instance { get; private set; }

        public YafePage Current { get; private set; } = YafePage.Welcome;

        void Awake() {
            Instance = this;
        }

        void OnDestroy() {
            if (Instance == this) Instance = null;
        }

        // Opens the page (no change when it is open already). Welcome closes every page.
        // The other pages close first: the scripts of the page find their views by tag in Awake (for example
        // "Julia"), and both 2D pages use the same tags, so only the new page may be active when it wakes.
        public void Select(YafePage page) {
            if (page == Current) return;
            Current = page;
            int open = (int)page - 1;
            for (int i = 0; i < pages.Count; i++) {
                if (i != open && pages[i] != null) pages[i].SetActive(false);
            }
            if (open >= 0 && open < pages.Count && pages[open] != null) pages[open].SetActive(true);
        }

        // The switcher of the app scene (also before its Awake ran), or null in other scenes.
        public static PageSwitcher Find() {
            if (Instance != null) return Instance;
            return FindFirstObjectByType<PageSwitcher>(FindObjectsInactive.Include);
        }

        public static void SelectPage(YafePage page) {
            var s = Find();
            if (s != null) s.Select(page);
        }
    }
}
