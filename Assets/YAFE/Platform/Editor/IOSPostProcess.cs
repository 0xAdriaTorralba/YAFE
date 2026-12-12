#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;
#endif

namespace YAFE.Platform.Editor {

    // Changes to the Xcode project of an iOS build that Player Settings cannot hold:
    //   - Info.plist: ITSAppUsesNonExemptEncryption = NO (the app uses no encryption beyond the system's HTTPS),
    //     and the Photos usage texts in the words of the app (NativeGallery writes generic ones first);
    //   - Info.plist: CADisableMinimumFrameDurationOnPhone = YES, so iPhones with ProMotion can draw at 120 Hz
    //     (FrameRate asks for 120; without this key an iPhone stays at 60);
    //   - Associated Domains entitlement applinks:<host> for universal links to the published site.
    // Runs after NativeGallery's post-process step (order 0).
    public static class IOSPostProcess {

        public const string AssociatedDomain = "applinks:www.0xadriatorralba.me";
        public const string EntitlementsFile = "YAFE.entitlements";
        public const string PhotosAddUsage = "YAFE saves the fractal images you export to Photos.";
        // NativeGallery 1.9 saves with the "add photos" access only (iOS 14 and later). The read text stays because the
        // plugin also holds a media picker, which YAFE does not use.
        public const string PhotosUsage = "YAFE uses Photos only to save the fractal images you export.";

#if UNITY_IOS
        [PostProcessBuild(100)]
        public static void OnPostprocessBuild(BuildTarget target, string buildPath) {
            if (target != BuildTarget.iOS) return;

            string plistPath = Path.Combine(buildPath, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            PlistElementDict root = plist.root;
            root.SetBoolean("ITSAppUsesNonExemptEncryption", false);
            root.SetString("NSPhotoLibraryAddUsageDescription", PhotosAddUsage);
            root.SetString("NSPhotoLibraryUsageDescription", PhotosUsage);
            root.SetBoolean("UIRequiresFullScreen", false);
            root.SetBoolean("CADisableMinimumFrameDurationOnPhone", true);
            plist.WriteToFile(plistPath);

            string projectPath = PBXProject.GetPBXProjectPath(buildPath);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string mainTarget = project.GetUnityMainTargetGuid();

            var capabilities = new ProjectCapabilityManager(projectPath, EntitlementsFile, null, mainTarget);
            capabilities.AddAssociatedDomains(new[] { AssociatedDomain });
            capabilities.WriteToFile();

            Debug.Log("[YAFE-iOS] post-process: " + plistPath + " (export compliance, Photos texts, 120 Hz), entitlements " +
                      EntitlementsFile + " (" + AssociatedDomain + ")");
        }
#endif
    }
}
