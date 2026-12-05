using UnityEngine;

namespace YAFE.UI {

    // Keeps a full-screen RectTransform inside the device safe area (notch, rounded corners, home indicator).
    [RequireComponent(typeof(RectTransform))]
    [DisallowMultipleComponent]
    public class SafeAreaFitter : MonoBehaviour {

        private RectTransform rectTransform;
        private int appliedVersion = -1;

        void Awake() {
            rectTransform = GetComponent<RectTransform>();
        }

        void LateUpdate() {
            Apply(false);
        }

        public void Apply(bool force) {
            var rc = ResponsiveCanvas.Instance;
            if (rc == null) return;
            if (!force && appliedVersion == rc.Version) return;
            appliedVersion = rc.Version;
            ResponsiveMath.SafeAreaAnchors(rc.SafeAreaPixels, rc.PixelSize.x, rc.PixelSize.y, out Vector2 min, out Vector2 max);
            rectTransform.anchorMin = min;
            rectTransform.anchorMax = max;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
            rectTransform.localScale = Vector3.one;
        }

        // Safe area in canvas units (origin bottom-left of the canvas).
        public static Rect SafeRectUnits(ResponsiveCanvas rc) {
            ResponsiveMath.SafeAreaAnchors(rc.SafeAreaPixels, rc.PixelSize.x, rc.PixelSize.y, out Vector2 min, out Vector2 max);
            Vector2 size = rc.CanvasSize;
            return Rect.MinMaxRect(min.x * size.x, min.y * size.y, max.x * size.x, max.y * size.y);
        }
    }
}
