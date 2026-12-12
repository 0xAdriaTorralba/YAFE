using System.Runtime.InteropServices;
using UnityEngine;

namespace YAFE.UI {

    // Browser side of shared-view links (Assets/Plugins/WebGL/YAFEShare.jslib). Outside the WebGL player the
    // hash lives in memory and a share copies the public link to the system clipboard, so the editor, tests and
    // desktop builds run the same code paths.
    public static class ViewLinkBridge {

        // Published site; used for links made outside the browser (desktop builds, editor).
        public const string PublicUrl = "https://www.0xadriatorralba.me/YAFE/";

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern string YAFE_Link_GetHash();
        [DllImport("__Internal")] private static extern void YAFE_Link_ReplaceHash(string hash);
        [DllImport("__Internal")] private static extern void YAFE_Link_ListenHashChange(string gameObject, string method);
        [DllImport("__Internal")] private static extern void YAFE_Link_ArmShare(string hash, string gameObject, string method);
        [DllImport("__Internal")] private static extern void YAFE_Link_ShareIfPending();

        public static bool InBrowser { get { return true; } }
        public static string GetHash() { return YAFE_Link_GetHash() ?? ""; }
        // The hash the page was opened with.
        public static string TakeStartupHash() { return GetHash(); }
        public static void ReplaceHash(string hash) { YAFE_Link_ReplaceHash(hash ?? ""); }
        public static void ListenHashChange(string gameObject, string method) { YAFE_Link_ListenHashChange(gameObject, method); }

        // Pointer-down of the Share button: the next DOM click or touchend shares the link inside the gesture.
        public static void BeginShare(string hash, string gameObject, string method) { YAFE_Link_ArmShare(hash ?? "", gameObject, method); }
        // Click of the Share button: shares now if no DOM event has done it yet.
        public static void FinishShare(string hash, string gameObject, string method) { YAFE_Link_ShareIfPending(); }
#else
        static string hash = "";
        static string startupHash;
#if UNITY_IOS && !UNITY_EDITOR
        static bool startupUrlTaken;
#endif

        public static bool InBrowser { get { return false; } }
        public static string GetHash() { return hash; }

        // Outside the browser there is no URL: a start link exists only when a test or tool sets one, and it is
        // used once, so the hash tracked in one scene does not become the start link of the next scene.
        public static void SetStartupHash(string value) { startupHash = value; hash = value ?? ""; }
        public static string TakeStartupHash() {
            string value = startupHash;
            startupHash = null;
#if UNITY_IOS && !UNITY_EDITOR
            // The iOS app: the yafe:// or universal link that started the app (once).
            if (value == null && !startupUrlTaken) {
                startupUrlTaken = true;
                value = YAFE.Platform.DeepLinks.StartupHash();
                if (value != null) hash = value;
            }
#endif
            return value;
        }
        public static void ReplaceHash(string value) { hash = value ?? ""; }
        public static void ListenHashChange(string gameObject, string method) {
#if UNITY_IOS && !UNITY_EDITOR
            // The iOS app: a link opened while the app runs reaches the receiver like a changed browser hash.
            YAFE.Platform.DeepLinks.Listen(value => {
                var target = GameObject.Find(gameObject);
                if (target != null) target.SendMessage(method, value, SendMessageOptions.DontRequireReceiver);
            });
#endif
        }
        public static void BeginShare(string value, string gameObject, string method) { }

        // Copies the full link to the system clipboard and reports "copied".
        public static void FinishShare(string value, string gameObject, string method) {
#if UNITY_IOS && !UNITY_EDITOR
            // The iOS app opens the system share sheet; it reports "shared", "copied" or "cancelled".
            if (YAFE.Platform.ShareSheet.ShareLink(LinkUrl(value), gameObject, method)) return;
#endif
            GUIUtility.systemCopyBuffer = LinkUrl(value);
            var target = GameObject.Find(gameObject);
            if (target != null) target.SendMessage(method, "copied", SendMessageOptions.DontRequireReceiver);
        }
#endif

        public static string LinkUrl(string hash) {
            return string.IsNullOrEmpty(hash) ? PublicUrl : PublicUrl + "#" + hash;
        }
    }
}
