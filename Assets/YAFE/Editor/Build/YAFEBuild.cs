using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Batch build entry points for YAFE.
//   Unity -batchmode -quit -projectPath <p> -buildTarget OSXUniversal -executeMethod YAFE.Build.YAFEBuild.BuildMacOS -yafeOut <dir> -logFile <log>
//   Unity -batchmode -quit -projectPath <p> -buildTarget WebGL -executeMethod YAFE.Build.YAFEBuild.BuildWebGL -yafeOut <dir> -logFile <log>
//   Unity -batchmode -quit -projectPath <p> -buildTarget iOS -executeMethod YAFE.Build.YAFEBuild.BuildIOS -yafeOut <dir> -yafeIosSdk simulator|device -logFile <log>
// Optional: -yafeDevelopment (development build). Exit code 0 on success, 1 on failure.
// BuildIOS writes the Xcode project to <dir>/xcode (Scripts/build-ios.sh then runs xcodebuild). -yafeIosSdk picks the
// SDK of this build only (default device); the project setting stays the device SDK.
// The scenes come from the enabled entries in EditorBuildSettings.
namespace YAFE.Build {

    public static class YAFEBuild {

        public static void BuildMacOS() {
            Build(BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "macos", "YAFE.app");
        }

        public static void BuildWebGL() {
            Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, "webgl", "");
        }

        public static void BuildIOS() {
            Build(BuildTarget.iOS, BuildTargetGroup.iOS, "xcode", "");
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

                previousTarget = EditorUserBuildSettings.activeBuildTarget;
                previousGroup = BuildPipeline.GetBuildTargetGroup(previousTarget);
                if (previousTarget != target) {
                    EditorUserBuildSettings.SwitchActiveBuildTarget(group, target);
                    switchedTarget = true;
                }

                if (target == BuildTarget.WebGL) {
                    // A Library copied from another checkout can hold stale plugin imports (for example after
                    // .meta GUIDs changed), which drops .jslib files from the link. Re-import them all.
                    foreach (string guid in AssetDatabase.FindAssets("", new[] { "Assets" })) {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        if (path.EndsWith(".jslib", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jspre", StringComparison.OrdinalIgnoreCase)) {
                            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                            PluginImporter plugin = AssetImporter.GetAtPath(path) as PluginImporter;
                            Debug.Log("[YAFEBuild] re-imported " + path + " webgl=" + (plugin != null && plugin.GetCompatibleWithPlatform(BuildTarget.WebGL)));
                        }
                    }
                }

                if (target == BuildTarget.WebGL) ApplyWasmCodeOptimization(Arg("-yafeWasmOpt", "RuntimeSpeed"));
                if (target == BuildTarget.iOS) ApplyIosSdk(Arg("-yafeIosSdk", "device"));

                BuildPlayerOptions options = new BuildPlayerOptions {
                    scenes = scenes,
                    locationPathName = location,
                    target = target,
                    targetGroup = group,
                    options = Flag("-yafeDevelopment") ? BuildOptions.Development : BuildOptions.None
                };
                Debug.Log("[YAFEBuild] building " + target + " -> " + location + " scenes=" + string.Join(",", scenes));

                // Linear colour space needs WebGL 2 only; "Auto Graphics API" adds WebGL 1 and the build fails
                // with "Incompatible color space with graphics API". Force WebGL 2 for this build only and
                // restore the project setting afterwards.
                bool restoreWebGLApis = false;
                if (target == BuildTarget.WebGL && PlayerSettings.colorSpace == ColorSpace.Linear &&
                    PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL)) {
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });
                    restoreWebGLApis = true;
                    Debug.Log("[YAFEBuild] Linear colour space: building WebGL 2 only (Auto Graphics API restored after the build).");
                }
                BuildReport report;
                try {
                    report = BuildPipeline.BuildPlayer(options);
                } finally {
                    if (restoreWebGLApis) {
                        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, true);
                    }
                    RestoreIosSdk();
                }
                BuildSummary summary = report.summary;
                Debug.Log("[YAFEBuild] result=" + summary.result + " errors=" + summary.totalErrors + " warnings=" + summary.totalWarnings +
                          " size=" + summary.totalSize + " time=" + summary.totalTime + " output=" + summary.outputPath);
                code = summary.result == BuildResult.Succeeded ? 0 : 1;
            } catch (Exception e) {
                Debug.LogException(e);
                code = 1;
            } finally {
                if (switchedTarget) {
                    // Leave the project on the target it had before the build.
                    EditorUserBuildSettings.SwitchActiveBuildTarget(previousGroup, previousTarget);
                    Debug.Log("[YAFEBuild] restored active build target " + previousTarget);
                    switchedTarget = false;
                }
            }
            EditorApplication.Exit(code);
        }

        // WebGL "Code Optimization" (UnityEditor.WebGL.UserBuildSettings.codeOptimization) lives in the Library, not
        // in ProjectSettings, so each build sets it: RuntimeSpeed (-O3) by default, or -yafeWasmOpt <name> (for
        // example DiskSizeLTO). Reflection keeps this file compiling where the WebGL module is not installed.
        private static void ApplyWasmCodeOptimization(string wanted) {
            Type settings = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.WebGL.UserBuildSettings", false))
                .FirstOrDefault(t => t != null);
            var prop = settings == null ? null : settings.GetProperty("codeOptimization", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (prop == null) { Debug.Log("[YAFEBuild] WebGL code optimization: setting not found"); return; }
            if (!string.IsNullOrEmpty(wanted)) prop.SetValue(null, Enum.Parse(prop.PropertyType, wanted));
            Debug.Log("[YAFEBuild] WebGL code optimization: " + prop.GetValue(null) + " (values: " + string.Join(", ", Enum.GetNames(prop.PropertyType)) + ")");
        }

        // The iOS SDK of this build: "simulator" (xcodebuild -sdk iphonesimulator) or "device" (iphoneos).
        // RestoreIosSdk puts the project setting back after the build.
        private static void ApplyIosSdk(string wanted) {
            iOSSdkVersion sdk;
            switch ((wanted ?? "").ToLowerInvariant()) {
                case "simulator": sdk = iOSSdkVersion.SimulatorSDK; break;
                case "device": sdk = iOSSdkVersion.DeviceSDK; break;
                default: throw new ArgumentException("-yafeIosSdk must be simulator or device, not '" + wanted + "'");
            }
            previousIosSdk = PlayerSettings.iOS.sdkVersion;
            PlayerSettings.iOS.sdkVersion = sdk;
            Debug.Log("[YAFEBuild] iOS SDK: " + sdk + " (simulator architecture " + PlayerSettings.iOS.simulatorSdkArchitecture + ")");
        }

        private static void RestoreIosSdk() {
            if (!previousIosSdk.HasValue) return;
            PlayerSettings.iOS.sdkVersion = previousIosSdk.Value;
            previousIosSdk = null;
        }

        private static iOSSdkVersion? previousIosSdk;
        private static BuildTarget previousTarget;
        private static BuildTargetGroup previousGroup;
        private static bool switchedTarget;
    }
}
