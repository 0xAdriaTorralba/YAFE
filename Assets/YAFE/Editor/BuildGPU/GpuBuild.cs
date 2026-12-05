using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace YAFE.BuildGPU {

    /// Batch builds for the GPU verification. Output folder: -yafeOut <dir>
    /// (default <project>/Builds/<target>, ignored by .gitignore).
    ///   -executeMethod YAFE.BuildGPU.GpuBuild.BuildMacOS
    ///   -executeMethod YAFE.BuildGPU.GpuBuild.BuildWebGL
    public static class GpuBuild {

        static string ProjectBuilds(string target) {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", target));
        }

        static string OutDir(string fallback) {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) {
                if (args[i] == "-yafeOut") return args[i + 1];
            }
            return fallback;
        }

        static string[] Scenes() {
            return EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        }

        public static void BuildMacOS() {
            string dir = OutDir(ProjectBuilds("macOS"));
            Finish(Build(BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, Path.Combine(dir, "YAFE.app")));
        }

        /// The project uses Linear colour space, which WebGL 1 does not support. ProjectSettings has
        /// WebGL graphics APIs on "Automatic" (WebGL 2 + WebGL 1 fallback), so the build fails with
        /// "Incompatible color space with graphics API". ProjectSettings.asset is not owned by this
        /// branch: the build sets WebGL 2 only for its duration and restores the previous values.
        public static void BuildWebGL() {
            string dir = OutDir(ProjectBuilds("WebGL"));
            ReimportWebGLPlugins();
            bool useDefault = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            var webgl2Only = new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 };
            bool ok;
            try {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, webgl2Only);
                ok = Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, dir);
            } finally {
                // With "Automatic" on, GetGraphicsAPIs returns the expanded default list (WebGL 2 + 1);
                // writing it back would change the stored list. The stored list is WebGL 2 only, so
                // keep that and only switch "Automatic" back.
                if (!useDefault) PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, useDefault);
            }
            Finish(ok);
        }

        /// After the .meta restore, the Library can hold importer settings from before it
        /// (seen here: the StandaloneFileBrowser .jslib was not linked, "undefined symbol: DownloadFile").
        /// A forced reimport refreshes only the Library cache; no asset file changes.
        static void ReimportWebGLPlugins() {
            foreach (string guid in AssetDatabase.FindAssets("t:DefaultAsset", new[] { "Assets" })) {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".jslib") && !path.EndsWith(".jspre")) continue;
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var importer = AssetImporter.GetAtPath(path) as PluginImporter;
                Debug.Log("YAFE build: reimported " + path + ", WebGL compatible: " +
                          (importer != null && importer.GetCompatibleWithPlatform(BuildTarget.WebGL)));
            }
        }

        static void Finish(bool ok) {
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(BuildTarget target, BuildTargetGroup group, string location) {
            Directory.CreateDirectory(Path.GetDirectoryName(location.TrimEnd('/')));
            var options = new BuildPlayerOptions {
                scenes = Scenes(),
                locationPathName = location,
                target = target,
                targetGroup = group,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log("YAFE build " + target + ": " + summary.result + ", " + summary.totalErrors + " errors, " +
                      summary.totalWarnings + " warnings, " + summary.totalSize + " bytes, " + summary.totalTime + " -> " + location);
            return summary.result == BuildResult.Succeeded;
        }
    }
}
