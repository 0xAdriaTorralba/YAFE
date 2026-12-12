#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using UnityEngine;

namespace YAFE.Platform {

    // The system share sheet (UIActivityViewController, Assets/Plugins/iOS/YAFEPlatform.mm) with a link, an image
    // file, or both. On iPad the sheet is a popover; it points at the last touch or click, which is the button
    // that opened it. Off iOS, IsSupported is false and the calls return false: the caller uses its own fallback
    // (the view-link bridge copies the link to the clipboard).
    //
    // The result goes to <gameObject>.<method>(string) by UnitySendMessage:
    //   "shared"     the user picked a destination;
    //   "copied"     the user picked Copy;
    //   "cancelled"  the user closed the sheet.
    public static class ShareSheet {

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern bool YAFE_Share(string text, string url, string imagePath, float anchorX, float anchorY,
                                              string gameObject, string method);
        public static bool IsSupported { get { return true; } }
#else
        public static bool IsSupported { get { return false; } }
#endif

        public static bool ShareLink(string url, string gameObject, string method) {
            return Share(null, url, null, gameObject, method);
        }

        // imagePath: a PNG or JPG file (for example in Application.temporaryCachePath); url may be null.
        public static bool ShareImage(string imagePath, string url, string gameObject, string method) {
            return Share(null, url, imagePath, gameObject, method);
        }

        // text, url and imagePath can each be null, but not all three.
        public static bool Share(string text, string url, string imagePath, string gameObject, string method) {
            if (!IsSupported) return false;
            if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(url) && string.IsNullOrEmpty(imagePath)) return false;
            Vector2 anchor = Anchor();
#if UNITY_IOS && !UNITY_EDITOR
            return YAFE_Share(text ?? "", url ?? "", imagePath ?? "", anchor.x, anchor.y, gameObject ?? "", method ?? "");
#else
            return false;
#endif
        }

        // The last touch or click, as a fraction of the screen from the top-left corner. The screen centre when
        // there was none.
        static Vector2 Anchor() {
            if (Screen.width <= 0 || Screen.height <= 0) return new Vector2(0.5f, 0.5f);
            Vector3 p;
            try {
                p = Input.touchCount > 0 ? (Vector3)Input.GetTouch(0).position : Input.mousePosition;
            } catch (System.InvalidOperationException) {
                return new Vector2(0.5f, 0.5f); // only the new Input System is active
            }
            float x = p.x / Screen.width, y = 1f - p.y / Screen.height;
            if (float.IsNaN(x) || float.IsNaN(y) || x < 0f || x > 1f || y < 0f || y > 1f) return new Vector2(0.5f, 0.5f);
            return new Vector2(x, y);
        }
    }
}
