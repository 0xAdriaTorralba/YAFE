using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using YAFE.Input;
using YAFE.UI;

namespace YAFE.EditorTools {

    // Adds the responsive UI components to FractalsUIScene. Safe to run more than once.
    //   Unity -batchmode -nographics -quit -projectPath <p> -executeMethod YAFE.EditorTools.ApplyResponsiveUI.Run -logFile <log>
    // Changes: Canvas gets ResponsiveCanvas, ResponsiveLayout and RememberSettings; a "Safe Area" RectTransform
    // (SafeAreaFitter) becomes the parent of the top "Tab Area" and the "Page Area"; the 2D fractal views get
    // FractalGestureInput and the 3D viewer gets OrbitGestureInput. Everything else is built at runtime.
    public static class ApplyResponsiveUI {

        [MenuItem("YAFE/Scene Tools/Apply Responsive UI")]
        public static void Run() {
            var scene = EditorSceneManager.OpenScene(SceneHierarchyDump.ScenePath, OpenSceneMode.Single);
            var canvasGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Canvas" && g.GetComponent<Canvas>() != null);
            if (canvasGo == null) { Fail("Canvas not found"); return; }
            var canvas = (RectTransform)canvasGo.transform;

            GetOrAdd<ResponsiveCanvas>(canvasGo);

            // Safe area container.
            var safe = canvas.Find("Safe Area") as RectTransform;
            if (safe == null) {
                var go = new GameObject("Safe Area", typeof(RectTransform));
                go.layer = canvasGo.layer;
                safe = (RectTransform)go.transform;
                safe.SetParent(canvas, false);
                safe.anchorMin = Vector2.zero;
                safe.anchorMax = Vector2.one;
                safe.offsetMin = Vector2.zero;
                safe.offsetMax = Vector2.zero;
                safe.SetSiblingIndex(0);
            }
            GetOrAdd<SafeAreaFitter>(safe.gameObject);

            var tabBar = Child(canvas, safe, "Tab Area");
            var pageArea = Child(canvas, safe, "Page Area");
            if (tabBar == null || pageArea == null) { Fail("Tab Area / Page Area not found"); return; }
            if (tabBar.parent != safe) tabBar.SetParent(safe, true);
            if (pageArea.parent != safe) pageArea.SetParent(safe, true);
            // Reparenting under the canvas scale leaves float noise (0.99999994); both areas are unscaled.
            tabBar.localScale = Vector3.one;
            pageArea.localScale = Vector3.one;
            pageArea.SetSiblingIndex(0);
            tabBar.SetSiblingIndex(1);

            var layout = GetOrAdd<ResponsiveLayout>(canvasGo);
            layout.safeArea = safe;
            layout.tabBar = tabBar;
            layout.pageArea = pageArea;
            layout.welcomePage = pageArea.Find("Page 0 - Welcome Page") as RectTransform;
            layout.cpuPage = pageArea.Find("Page 1 - 2D Fractals CPU") as RectTransform;
            layout.gpuPage = pageArea.Find("Page 2 - 2D Fractals GPU") as RectTransform;
            layout.page3D = pageArea.Find("Page 3 - 3D Fractals GPU") as RectTransform;
            layout.panelIcon = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Baseline/Images/config.png");
            if (layout.welcomePage == null || layout.cpuPage == null || layout.gpuPage == null || layout.page3D == null) {
                Fail("a page was not found under Page Area");
                return;
            }
            EditorUtility.SetDirty(layout);

            GetOrAdd<RememberSettings>(canvasGo);

            int views = 0;
            foreach (var page in new[] { layout.cpuPage, layout.gpuPage }) {
                foreach (var name in new[] { "Fractal Mandelbrot", "Fractal Julia" }) {
                    var v = page.Find(name);
                    if (v == null) { Fail(name + " not found in " + page.name); return; }
                    GetOrAdd<FractalGestureInput>(v.gameObject);
                    views++;
                }
            }
            var viewer = layout.page3D.Find("Mandelbulb Scene Viewer");
            if (viewer == null) { Fail("Mandelbulb Scene Viewer not found"); return; }
            GetOrAdd<OrbitGestureInput>(viewer.gameObject);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) { Fail("SaveScene failed"); return; }
            Debug.Log("[ApplyResponsiveUI] done: safe area, ResponsiveCanvas, ResponsiveLayout, RememberSettings, "
                      + views + " FractalGestureInput, 1 OrbitGestureInput");
        }

        static RectTransform Child(RectTransform canvas, RectTransform safe, string name) {
            var t = safe.Find(name) as RectTransform;
            if (t == null) t = canvas.Find(name) as RectTransform;
            return t;
        }

        static T GetOrAdd<T>(GameObject go) where T : Component {
            var c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }

        static void Fail(string message) {
            Debug.LogError("[ApplyResponsiveUI] " + message);
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
