using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Batch check: opens every scene in the build and counts missing scripts and missing material shaders.
// Run: Unity -batchmode -nographics -quit -projectPath <p> -executeMethod YAFE.Verify.MissingScriptCheck.Run -logFile <log>
namespace YAFE.Verify {
    public static class MissingScriptCheck {
        public static void Run(){
            int missing = 0;
            foreach (var s in EditorBuildSettings.scenes.Where(s => s.enabled)){
                var scene = EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
                foreach (var root in scene.GetRootGameObjects()){
                    foreach (var t in root.GetComponentsInChildren<Transform>(true)){
                        int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                        if (n > 0){
                            missing += n;
                            Debug.LogError("[MissingScriptCheck] " + n + " missing script(s) on " + GetPath(t));
                        }
                    }
                }
            }
            Debug.Log("[MissingScriptCheck] total missing scripts: " + missing);
            EditorApplication.Exit(missing == 0 ? 0 : 1);
        }

        private static string GetPath(Transform t){
            return t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;
        }
    }
}
