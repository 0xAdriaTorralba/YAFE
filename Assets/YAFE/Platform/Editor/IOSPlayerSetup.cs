using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace YAFE.Platform.Editor {

    // iOS player settings of the YAFE app. The values are saved in ProjectSettings/ProjectSettings.asset; run this
    // again after a change here:
    //   Unity -batchmode -quit -projectPath <p> -executeMethod YAFE.Platform.Editor.IOSPlayerSetup.Apply -logFile <log>
    // or the menu YAFE > iOS > Apply player settings. It changes iOS settings only.
    // IOSPostProcess adds what Player Settings cannot hold (export compliance, Associated Domains, usage texts).
    public static class IOSPlayerSetup {

        public const string BundleId = "me.0xadriatorralba.yafe"; // provisional, to confirm before the App Store
        public const string MinimumIOS = "16.0";
        public const string UrlScheme = "yafe";
        public const string IconPath = "Assets/YAFE/Platform/iOS/AppIcon.png";
        public const string LaunchStoryboardPath = "Assets/YAFE/Platform/iOS/LaunchScreen.storyboard";

        [MenuItem("YAFE/iOS/Apply player settings")]
        public static void Apply() {
            var ios = NamedBuildTarget.iOS;
            PlayerSettings.SetApplicationIdentifier(ios, BundleId);
            PlayerSettings.iOS.targetOSVersionString = MinimumIOS;
            PlayerSettings.SetScriptingBackend(ios, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetArchitecture(ios, 1); // ARM64
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.iOS, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.iOS, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK; // build-ios.sh picks the simulator for one build
            PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64;
            PlayerSettings.iOS.requiresFullScreen = false; // iPad multitasking: Split View, Slide Over, windows
            PlayerSettings.iOS.iOSUrlSchemes = new[] { UrlScheme };
            if (string.IsNullOrEmpty(PlayerSettings.iOS.buildNumber) || PlayerSettings.iOS.buildNumber == "0") PlayerSettings.iOS.buildNumber = "1";

            // All orientations.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = true;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            ApplyIcons(ios);
            ApplyLaunchScreen();
            AssetDatabase.SaveAssets();
            Debug.Log("[YAFE-iOS] player settings: id=" + PlayerSettings.GetApplicationIdentifier(ios) +
                      " min=" + PlayerSettings.iOS.targetOSVersionString +
                      " backend=" + PlayerSettings.GetScriptingBackend(ios) +
                      " gfx=" + string.Join(",", PlayerSettings.GetGraphicsAPIs(BuildTarget.iOS)) +
                      " fullScreen=" + PlayerSettings.iOS.requiresFullScreen +
                      " schemes=" + string.Join(",", PlayerSettings.iOS.iOSUrlSchemes));
        }

        // Every iOS icon slot gets the 1024 px icon; Unity scales it to each size.
        static void ApplyIcons(NamedBuildTarget ios) {
            var importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
            if (importer != null) {
                bool changed = importer.textureType != TextureImporterType.Default || importer.mipmapEnabled ||
                               importer.textureCompression != TextureImporterCompression.Uncompressed ||
                               importer.npotScale != TextureImporterNPOTScale.None || importer.alphaSource != TextureImporterAlphaSource.None;
                if (changed) {
                    importer.textureType = TextureImporterType.Default;
                    importer.mipmapEnabled = false;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.alphaSource = TextureImporterAlphaSource.None;
                    importer.maxTextureSize = 2048;
                    importer.SaveAndReimport();
                }
            }
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (icon == null) {
                Debug.LogError("[YAFE-iOS] icon not found: " + IconPath);
                return;
            }
            int slots = 0;
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(ios)) {
                PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(ios, kind);
                foreach (var slot in icons) {
                    for (int layer = 0; layer < slot.maxLayerCount; layer++) slot.SetTexture(icon, layer);
                    slots++;
                }
                PlayerSettings.SetPlatformIcons(ios, kind, icons);
            }
            Debug.Log("[YAFE-iOS] icon " + IconPath + " in " + slots + " iOS icon slots");
        }

        // A custom launch storyboard on iPhone and iPad (Unity copies it into the Xcode project).
        static void ApplyLaunchScreen() {
            string full = System.IO.Path.GetFullPath(LaunchStoryboardPath);
            PlayerSettings.iOS.SetiPhoneLaunchScreenType(iOSLaunchScreenType.CustomStoryboard);
            PlayerSettings.iOS.SetiPadLaunchScreenType(iOSLaunchScreenType.CustomStoryboard);
            var settings = Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings");
            var so = new SerializedObject(settings);
            SetString(so, "iOSLaunchScreenCustomStoryboardPath", LaunchStoryboardPath);
            SetString(so, "iOSLaunchScreeniPadCustomStoryboardPath", LaunchStoryboardPath);
            so.ApplyModifiedPropertiesWithoutUndo();
            if (!System.IO.File.Exists(full)) Debug.LogError("[YAFE-iOS] launch storyboard not found: " + full);
        }

        static void SetString(SerializedObject so, string name, string value) {
            var p = so.FindProperty(name);
            if (p == null) Debug.LogWarning("[YAFE-iOS] PlayerSettings has no field " + name);
            else p.stringValue = value;
        }
    }
}
