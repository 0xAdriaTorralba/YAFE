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
    //   - the languages of the app (CFBundleLocalizations) and the Photos texts in each of them, in the folders
    //     <language>.lproj, so the system shows them in the language of the device.
    // Runs after NativeGallery's post-process step (order 0).
    public static class IOSPostProcess {

        public const string AssociatedDomain = "applinks:www.0xadriatorralba.me";
        public const string EntitlementsFile = "YAFE.entitlements";
        public const string PhotosAddUsage = "YAFE saves the fractal images and videos you export to Photos.";
        // NativeGallery 1.9 saves with the "add photos" access only (iOS 14 and later). The read text stays because the
        // plugin also holds a media picker, which YAFE does not use.
        public const string PhotosUsage = "YAFE uses Photos only to save the fractal images and videos you export.";

        // Language code, "add photos" text, read text. The first one is the development language.
        public static readonly string[][] PhotosTexts = {
            new[] { "en", PhotosAddUsage, PhotosUsage },
            new[] { "ca", "YAFE desa a Fotos les imatges i els vídeos de fractals que exportes.",
                    "YAFE només fa servir Fotos per desar les imatges i els vídeos de fractals que exportes." },
            new[] { "es", "YAFE guarda en Fotos las imágenes y los vídeos de fractales que exportas.",
                    "YAFE solo usa Fotos para guardar las imágenes y los vídeos de fractales que exportas." },
        };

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
            root.SetString("CFBundleDevelopmentRegion", "en");
            var languages = root.CreateArray("CFBundleLocalizations");
            foreach (string[] t in PhotosTexts) languages.AddString(t[0]);
            root.SetBoolean("CADisableMinimumFrameDurationOnPhone", true);
            plist.WriteToFile(plistPath);

            string projectPath = PBXProject.GetPBXProjectPath(buildPath);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string mainTarget = project.GetUnityMainTargetGuid();

            foreach (string[] t in PhotosTexts) {
                string folder = t[0] + ".lproj";
                Directory.CreateDirectory(Path.Combine(buildPath, folder));
                File.WriteAllText(Path.Combine(buildPath, folder, "InfoPlist.strings"),
                    "NSPhotoLibraryAddUsageDescription = \"" + t[1] + "\";\nNSPhotoLibraryUsageDescription = \"" + t[2] + "\";\n");
                // A folder reference: Xcode copies the folder to the app as it is, and iOS reads <language>.lproj there.
                project.AddFileToBuild(mainTarget, project.AddFolderReference(folder, folder));
            }
            project.WriteToFile(projectPath);

            var capabilities = new ProjectCapabilityManager(projectPath, EntitlementsFile, null, mainTarget);
            capabilities.AddAssociatedDomains(new[] { AssociatedDomain });
            capabilities.WriteToFile();

            Debug.Log("[YAFE-iOS] post-process: " + plistPath + " (export compliance, languages, Photos texts, 120 Hz), entitlements " +
                      EntitlementsFile + " (" + AssociatedDomain + ")");
        }
#endif
    }
}
