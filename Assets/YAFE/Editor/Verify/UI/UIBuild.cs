using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace YAFE.Verify {
    // Player builds for verification of the adaptive UI.
    //   -executeMethod YAFE.Verify.UIBuild.MacOS   (env YAFE_BUILD_DIR, default Builds/macOS)
    //   -executeMethod YAFE.Verify.UIBuild.WebGL   (env YAFE_BUILD_DIR, default Builds/WebGL)
    public static class UIBuild {
        public static void MacOS() {
            Build(BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "Builds/macOS", "YAFE.app");
        }

        public static void WebGL() {
            Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, "Builds/WebGL", "");
        }

        static void Build(BuildTarget target, BuildTargetGroup group, string defaultDir, string file) {
            string dir = Environment.GetEnvironmentVariable("YAFE_BUILD_DIR");
            if (string.IsNullOrEmpty(dir)) dir = defaultDir;
            string path = string.IsNullOrEmpty(file) ? dir : System.IO.Path.Combine(dir, file);
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            var options = new BuildPlayerOptions {
                scenes = scenes, locationPathName = path, target = target, targetGroup = group, options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            Debug.Log("[UIBuild] " + target + " result=" + s.result + " errors=" + s.totalErrors + " warnings=" + s.totalWarnings
                      + " size=" + s.totalSize + " time=" + s.totalTime + " path=" + path);
            EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
