using UnityEngine;
using UnityEngine.SceneManagement;
using YAFE.Export;

namespace YAFE.UI {

    // "Export resolution" row (Screen / 1080p / 4K / 8K, 16K on desktop) in the options panel of the 2D CPU, 2D GPU and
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
    //   unityInstance.SendMessage('YAFE Export', 'ReportLayout')   -> console: screen rectangles of the export rows
    public class ExportBridge : MonoBehaviour {

        public const string ObjectName = "YAFE Export";

        static readonly string[] Rows = {
            "Dropdown " + ExportResolutionRows.RowLabel, "Button Export Mandelbrot image", "Button Export Julia image", "Button Save image"
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
            if (FindFirstObjectByType<ExportBridge>() != null) return;
            if (FindFirstObjectByType<TabGroupMain>(FindObjectsInactive.Include) == null) return; // only the app scene
            new GameObject(ObjectName).AddComponent<ExportBridge>();
        }

        public void SetResolution(string id) {
            bool ok = ExportSelection.Select(id);
            Debug.Log("[YAFE-Export] resolution " + (ok ? "= " + ExportSelection.Selected.Id : "'" + id + "' is not available here"));
        }

        // Screen rectangles in pixels, origin bottom left (Unity screen space), of the visible export rows.
        public void ReportLayout() {
            var corners = new Vector3[4];
            foreach (var t in FindObjectsByType<RectTransform>(FindObjectsSortMode.None)) {
                if (System.Array.IndexOf(Rows, t.name) < 0 || !t.gameObject.activeInHierarchy) continue;
                Canvas canvas = t.GetComponentInParent<Canvas>();
                Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                t.GetWorldCorners(corners);
                Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                Debug.Log("[YAFE-Export] layout '" + t.name + "' x=" + Mathf.RoundToInt(a.x) + " y=" + Mathf.RoundToInt(a.y) +
                          " w=" + Mathf.RoundToInt(b.x - a.x) + " h=" + Mathf.RoundToInt(b.y - a.y) +
                          " screen=" + Screen.width + "x" + Screen.height);
            }
        }
    }
}
