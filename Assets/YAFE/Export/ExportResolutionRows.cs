using UnityEngine;
using UnityEngine.SceneManagement;
using YAFE.Export;

namespace YAFE.UI {

    // "Export resolution" row (Screen / 1080p / 4K / 8K, 16K on desktop) in the shell options of the 2D CPU, 2D GPU and
    // 3D pages, through OptionsPanelRegistry (no scene edit). Registered before the BeforeSceneLoad rows of the other
    // features, so it is the first row under "More", right below the page's Export rows. One choice for all pages
    // (ExportSelection); the export buttons read it.
    public static class ExportResolutionRows {

        public const string RowId = "export:resolution";
        public const string RowLabel = "Export resolution";

        static bool registered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void Register() {
            if (registered) return;
            registered = true;
            foreach (var page in new[] { YafePage.Cpu2D, YafePage.Gpu2D, YafePage.Gpu3D }) {
                OptionsPanelRegistry.Register(page, root => Options.Dropdown(RowId, RowLabel, ExportSelection.Labels,
                    () => ExportSelection.SelectedIndex, i => ExportSelection.SelectedIndex = i));
            }
        }
    }

    // SendMessage target for automation (the browser check of the WebGL build):
    //   unityInstance.SendMessage('YAFE Export', 'SetResolution', '8k')
    public class ExportBridge : MonoBehaviour {

        public const string ObjectName = "YAFE Export";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
            if (FindFirstObjectByType<ExportBridge>() != null) return;
            if (PageSwitcher.Find() == null) return; // only the app scene
            new GameObject(ObjectName).AddComponent<ExportBridge>();
        }

        public void SetResolution(string id) {
            bool ok = ExportSelection.Select(id);
            Debug.Log("[YAFE-Export] resolution " + (ok ? "= " + ExportSelection.Selected.Id : "'" + id + "' is not available here"));
        }
    }
}
