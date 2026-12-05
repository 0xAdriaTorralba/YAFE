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
            Build(BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "Builds/macOS", "YAFE.app", true);
        }

        // Linear colour space needs WebGL 2. The override applies only for this build and is
        // restored afterwards, so ProjectSettings stays unchanged (the integrator owns it).
        public static void WebGL() {
            bool useDefault = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            bool forced = PlayerSettings.colorSpace == ColorSpace.Linear;
            if (forced) {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });
                Debug.Log("[UIBuild] WebGL: temporary override to WebGL 2 only (linear colour space)");
            }
            try {
                Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, "Builds/WebGL", "", false);
            } finally {
                if (forced) {
                    // With automatic APIs on, GetGraphicsAPIs returns the default list, not the
                    // stored one; writing it back would change the asset. Reset only the flag then.
                    if (!useDefault) PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, apis);
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, useDefault);
                }
            }
            EditorApplication.Exit(lastSucceeded ? 0 : 1);
        }

        static bool lastSucceeded;

        static void Build(BuildTarget target, BuildTargetGroup group, string defaultDir, string file, bool exit) {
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
            lastSucceeded = s.result == BuildResult.Succeeded;
            if (exit) EditorApplication.Exit(lastSucceeded ? 0 : 1);
        }
    }
}
