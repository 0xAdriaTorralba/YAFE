using System;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace YAFE.EditorTools {

    // Builds the static TextMeshPro font assets of the UI (Ubuntu Regular and Medium) from the TTF files.
    //   Unity -batchmode -nographics -quit -projectPath <p> -executeMethod YAFE.EditorTools.BuildUIFonts.Batch -logFile <log>
    // Output: Assets/YAFE/UI/Art/Resources/YAFEFonts/Ubuntu-Regular SDF.asset and Ubuntu-Medium SDF.asset (atlas and
    // material inside). The Regular asset sends the weights 500 and 700 to the Medium asset, so FontWeight.Medium and
    // <b> use the real Medium face, not a faux bold. With YAFE_DUMP_OUT set, Batch also writes the scene hierarchy.
    public static class BuildUIFonts {

        public const string OutDir = "Assets/YAFE/UI/Art/Resources/YAFEFonts";
        const int SamplingSize = 56;
        const int Padding = 6;

        // Latin-1 and the punctuation the UI uses (dashes, quotes, ellipsis, middle dot, multiplication sign, arrows).
        public static string Characters() {
            var sb = new StringBuilder();
            for (int c = 32; c < 127; c++) sb.Append((char)c);
            for (int c = 160; c < 256; c++) sb.Append((char)c);
            sb.Append("–—‘’“”…•←↑→↓−≈≤≥€Œœ⌘⇧");
            return sb.ToString();
        }

        [MenuItem("YAFE/Scene Tools/Build UI Fonts")]
        public static void Build() {
            Directory.CreateDirectory(OutDir);
            var medium = Make("Assets/Fonts/Ubuntu-Medium.ttf", "Ubuntu-Medium SDF");
            var regular = Make("Assets/Fonts/Ubuntu-Regular.ttf", "Ubuntu-Regular SDF");
            var table = regular.fontWeightTable;   // the array of the asset (the setter is internal)
            table[5].regularTypeface = medium;
            table[7].regularTypeface = medium;
            EditorUtility.SetDirty(regular);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[YAFE] UI fonts written to " + OutDir);
        }

        static TMP_FontAsset Make(string ttf, string name) {
            var font = AssetDatabase.LoadAssetAtPath<Font>(ttf);
            if (font == null) throw new Exception("font not found: " + ttf);
            string path = OutDir + "/" + name + ".asset";
            string chars = Characters();
            foreach (var size in new[] { new Vector2Int(1024, 1024), new Vector2Int(2048, 1024), new Vector2Int(2048, 2048) }) {
                var asset = TMP_FontAsset.CreateFontAsset(font, SamplingSize, Padding, GlyphRenderMode.SDFAA, size.x, size.y,
                                                          AtlasPopulationMode.Dynamic, false);
                asset.name = name;
                asset.TryAddCharacters(chars, out string missing);
                var lost = new StringBuilder();
                if (!string.IsNullOrEmpty(missing)) {
                    foreach (char c in missing) if (font.HasCharacter(c)) lost.Append(c);
                }
                // A few glyphs of the cmap cannot be rendered at all (the same few at every atlas size); only a long
                // list means that the atlas is full.
                if (lost.Length > 8 && size.x < 2048 * 2) {
                    Debug.Log("[YAFE] " + name + ": " + lost.Length + " glyphs do not fit a " + size.x + "x" + size.y + " atlas, trying a larger one");
                    UnityEngine.Object.DestroyImmediate(asset);
                    continue;
                }
                if (!string.IsNullOrEmpty(missing)) Debug.Log("[YAFE] " + name + ": not added: " + missing);
                asset.atlasPopulationMode = AtlasPopulationMode.Static;
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(asset, path);
                var tex = asset.atlasTextures[0];
                tex.name = name + " Atlas";
                AssetDatabase.AddObjectToAsset(tex, asset);
                var mat = asset.material;
                mat.name = name + " Material";
                AssetDatabase.AddObjectToAsset(mat, asset);
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssets();
                Debug.Log("[YAFE] " + name + ": " + asset.characterTable.Count + " characters, atlas " + size.x + "x" + size.y);
                return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            }
            throw new Exception(name + ": the glyphs do not fit a 2048x2048 atlas");
        }

        public static void Batch() {
            int code = 0;
            try {
                Build();
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("YAFE_DUMP_OUT"))) SceneHierarchyDump.Dump();
            } catch (Exception e) {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
