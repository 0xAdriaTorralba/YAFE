using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.EditorTools {
    // Writes a text dump of the scene hierarchy (rect transforms, components, tags) for layout work.
    public static class SceneHierarchyDump {
        public const string ScenePath = "Assets/Baseline/Scenes/FractalsUIScene.unity";

        [MenuItem("YAFE/Scene Tools/Dump Hierarchy")]
        public static void Dump() {
            string outPath = System.Environment.GetEnvironmentVariable("YAFE_DUMP_OUT");
            if (string.IsNullOrEmpty(outPath)) outPath = "Temp/scene-dump.txt";
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var sb = new StringBuilder();
            foreach (var root in scene.GetRootGameObjects()) {
                Walk(root.transform, 0, sb);
            }
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[YAFE] Hierarchy dump written to " + outPath);
        }

        static void Walk(Transform t, int depth, StringBuilder sb) {
            sb.Append(new string(' ', depth * 2));
            sb.Append(t.name);
            if (!t.gameObject.activeSelf) sb.Append(" [inactive]");
            if (t.tag != "Untagged") sb.Append(" #" + t.tag);
            var rt = t as RectTransform;
            if (rt != null) {
                sb.AppendFormat(" a=({0:0.##},{1:0.##})-({2:0.##},{3:0.##}) piv=({4:0.##},{5:0.##}) pos=({6:0.#},{7:0.#}) size=({8:0.#},{9:0.#})",
                    rt.anchorMin.x, rt.anchorMin.y, rt.anchorMax.x, rt.anchorMax.y, rt.pivot.x, rt.pivot.y,
                    rt.anchoredPosition.x, rt.anchoredPosition.y, rt.sizeDelta.x, rt.sizeDelta.y);
                if (rt.localScale != Vector3.one) sb.Append(" scale=" + rt.localScale);
            }
            var comps = t.GetComponents<Component>()
                .Where(c => c != null && !(c is Transform))
                .Select(c => c.GetType().Name);
            sb.Append(" {" + string.Join(",", comps) + "}");
            var canvas = t.GetComponent<Canvas>();
            if (canvas != null) sb.Append(" canvas:" + canvas.renderMode + " sort=" + canvas.sortingOrder);
            var scaler = t.GetComponent<CanvasScaler>();
            if (scaler != null) sb.Append(" scaler:" + scaler.uiScaleMode + " ref=" + scaler.referenceResolution + " match=" + scaler.matchWidthOrHeight);
            var tmp = t.GetComponent<TMPro.TextMeshProUGUI>();
            if (tmp != null) sb.AppendFormat(" txt[{0}pt auto={1}]=\"{2}\"", tmp.fontSize, tmp.enableAutoSizing, Trunc(tmp.text));
            var txt = t.GetComponent<Text>();
            if (txt != null) sb.AppendFormat(" utxt[{0}]=\"{1}\"", txt.fontSize, Trunc(txt.text));
            var lg = t.GetComponent<HorizontalOrVerticalLayoutGroup>();
            if (lg != null) sb.Append(" lg(sp=" + lg.spacing + ")");
            var cam = t.GetComponent<Camera>();
            if (cam != null) sb.Append(" cam(rect=" + cam.rect + " tex=" + (cam.targetTexture ? cam.targetTexture.name : "null") + ")");
            sb.AppendLine();
            for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1, sb);
        }

        static string Trunc(string s) {
            if (s == null) return "";
            s = s.Replace("\n", "\\n");
            return s.Length > 40 ? s.Substring(0, 40) + "..." : s;
        }
    }
}
