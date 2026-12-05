using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Batch build entry points for YAFE.
//   Unity -batchmode -quit -projectPath <p> -buildTarget OSXUniversal -executeMethod YAFE.Build.YAFEBuild.BuildMacOS -yafeOut <dir> -logFile <log>
//   Unity -batchmode -quit -projectPath <p> -buildTarget WebGL -executeMethod YAFE.Build.YAFEBuild.BuildWebGL -yafeOut <dir> -logFile <log>
// Optional: -yafeDevelopment (development build). Exit code 0 on success, 1 on failure.
// The scenes come from the enabled entries in EditorBuildSettings.
namespace YAFE.Build {

    public static class YAFEBuild {

        public static void BuildMacOS() {
            Build(BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "macos", "YAFE.app");
        }

        public static void BuildWebGL() {
            Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, "webgl", "");
        }

        private static string Arg(string name, string fallback) {
            string[] args = Environment.GetCommandLineArgs();
            for (int k = 0; k < args.Length - 1; k++) {
                if (args[k] == name) return args[k + 1];
            }
            return fallback;
        }

        private static bool Flag(string name) {
            return Environment.GetCommandLineArgs().Contains(name);
        }

        private static void Build(BuildTarget target, BuildTargetGroup group, string sub, string product) {
            int code = 1;
            try {
                string root = Arg("-yafeOut", Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds")));
                string dir = Path.Combine(root, sub);
                Directory.CreateDirectory(dir);
                string location = string.IsNullOrEmpty(product) ? dir : Path.Combine(dir, product);

                string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                if (scenes.Length == 0) throw new Exception("No enabled scenes in EditorBuildSettings.");

                if (EditorUserBuildSettings.activeBuildTarget != target) {
                    EditorUserBuildSettings.SwitchActiveBuildTarget(group, target);
                }

                BuildPlayerOptions options = new BuildPlayerOptions {
                    scenes = scenes,
                    locationPathName = location,
                    target = target,
                    targetGroup = group,
                    options = Flag("-yafeDevelopment") ? BuildOptions.Development : BuildOptions.None
                };
                Debug.Log("[YAFEBuild] building " + target + " -> " + location + " scenes=" + string.Join(",", scenes));
                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;
                Debug.Log("[YAFEBuild] result=" + summary.result + " errors=" + summary.totalErrors + " warnings=" + summary.totalWarnings +
                          " size=" + summary.totalSize + " time=" + summary.totalTime + " output=" + summary.outputPath);
                code = summary.result == BuildResult.Succeeded ? 0 : 1;
            } catch (Exception e) {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }
}
