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
    //   - Associated Domains entitlement applinks:<host> for universal links to the published site;
    //   - two casts in the Xcode copy of the NativeGallery plugin, so it builds with recent Xcode versions.
    // Runs after NativeGallery's post-process step (order 0).
    public static class IOSPostProcess {

        public const string AssociatedDomain = "applinks:www.0xadriatorralba.me";
        public const string EntitlementsFile = "YAFE.entitlements";
        public const string PhotosAddUsage = "YAFE saves the fractal images you export to Photos.";
        // NativeGallery saves into the "Fractals Album" album, which needs read and write access on iOS 14 and later.
        public const string PhotosUsage = "YAFE saves the fractal images you export to the Fractals Album in Photos.";
        const string NativeGalleryFile = "Libraries/Plugins/NativeGallery/iOS/NativeGallery.mm";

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
            plist.WriteToFile(plistPath);

            string projectPath = PBXProject.GetPBXProjectPath(buildPath);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string mainTarget = project.GetUnityMainTargetGuid();
            PatchNativeGallery(buildPath);

            var capabilities = new ProjectCapabilityManager(projectPath, EntitlementsFile, null, mainTarget);
            capabilities.AddAssociatedDomains(new[] { AssociatedDomain });
            capabilities.WriteToFile();

            Debug.Log("[YAFE-iOS] post-process: " + plistPath + " (export compliance, Photos texts), entitlements " +
                      EntitlementsFile + " (" + AssociatedDomain + ")");
        }

        // NativeGallery 1.x assigns its class object to two UIKit delegate properties. Recent Xcode versions reject
        // this in Objective-C++ (a hard error, no warning flag turns it off). At run time it works: the class
        // methods are the delegate methods. The copy in the Xcode project gets an (id) cast; the plugin source in
        // Assets is not changed. Remove this when NativeGallery is updated.
        static void PatchNativeGallery(string buildPath) {
            string path = Path.Combine(buildPath, NativeGalleryFile);
            if (!File.Exists(path)) {
                Debug.LogWarning("[YAFE-iOS] post-process: no " + NativeGalleryFile);
                return;
            }
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) {
                // A symlink into Assets (symlinked plugin sources): replace it with a real copy before the change.
                string text = File.ReadAllText(path);
                File.Delete(path);
                File.WriteAllText(path, text);
            }
            string source = File.ReadAllText(path);
            string patched = source
                .Replace("imagePicker.delegate = self;", "imagePicker.delegate = (id)self;")
                .Replace("popup.delegate = self;", "popup.delegate = (id)self;");
            int casts = (patched.Length - source.Length) / "(id)".Length;
            if (casts > 0) File.WriteAllText(path, patched);
            Debug.Log("[YAFE-iOS] post-process: NativeGallery.mm delegate casts added: " + casts);
        }
#endif
    }
}
