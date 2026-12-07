using System;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // Drives the CanvasScaler from the screen size, aspect ratio and DPI.
    // It picks a reference resolution and a width/height match per layout mode (see ResponsiveMath)
    // and applies the resulting scale factor. Other components read the current metrics from here.
    [RequireComponent(typeof(Canvas))]
    [DisallowMultipleComponent]
    public class ResponsiveCanvas : MonoBehaviour {

        // Test and capture overrides (null = use the real device values).
        public static bool? SimulatedTouch { get; set; }
        public static float? SimulatedDpi { get; set; }
        public static Rect? SimulatedSafeArea { get; set; }

        public static ResponsiveCanvas Instance { get; private set; }

        public event Action LayoutChanged;

        public LayoutMode Mode { get; private set; }
        public float Scale { get; private set; } = 1f;
        public float Match { get; private set; }
        public Vector2 Reference { get; private set; }
        public Vector2 PixelSize { get; private set; }
        public Vector2 CanvasSize { get { return PixelSize / Mathf.Max(0.0001f, Scale); } }
        public Rect SafeAreaPixels { get; private set; }
        public bool IsTouch { get; private set; }
        public float Dpi { get; private set; }
        public float MinTouchUnits { get; private set; }
        public int Version { get; private set; }

        private Canvas canvas;
        private CanvasScaler scaler;

        void Awake() {
            Instance = this;
            canvas = GetComponent<Canvas>();
            scaler = GetComponent<CanvasScaler>();
            Refresh(true);
        }

        void OnEnable() {
            Instance = this;
        }

        void Update() {
            Refresh(false);
        }

        public static bool DeviceHasTouch() {
            if (SimulatedTouch.HasValue) return SimulatedTouch.Value;
            return Application.isMobilePlatform || UnityEngine.Input.touchSupported;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern float YAFE_UI_PixelRatio();
#endif

        public static float DeviceDpi() {
            if (SimulatedDpi.HasValue) return SimulatedDpi.Value;
#if UNITY_WEBGL && !UNITY_EDITOR
            // In a browser a point is a CSS pixel. The canvas has 'ratio' pixels per CSS pixel (YAFEUI.jslib), so the
            // DPI that gives ResponsiveMath.Density == ratio is ratio x the baseline. Screen.dpi does not give it.
            try {
                float ratio = YAFE_UI_PixelRatio();
                if (ratio > 0f) return ratio * ResponsiveMath.BaselineDpi;
            } catch (Exception) { }
#endif
            return Screen.dpi;
        }

        // Pixel size the canvas renders to. For Screen Space - Camera this is the camera rect, which also covers
        // cameras that render into a RenderTexture (used by the screenshot verification).
        public Vector2 CurrentPixelSize() {
            if (canvas != null && canvas.renderMode == RenderMode.ScreenSpaceCamera && canvas.worldCamera != null) {
                Rect r = canvas.worldCamera.pixelRect;
                return new Vector2(r.width, r.height);
            }
            return new Vector2(Screen.width, Screen.height);
        }

        public Rect CurrentSafeArea(Vector2 pixelSize) {
            if (SimulatedSafeArea.HasValue) return SimulatedSafeArea.Value;
            // Screen.safeArea is relative to the screen; only use it when the canvas covers the screen.
            if (Mathf.Approximately(pixelSize.x, Screen.width) && Mathf.Approximately(pixelSize.y, Screen.height)) {
                return Screen.safeArea;
            }
            return new Rect(0f, 0f, pixelSize.x, pixelSize.y);
        }

        public void Refresh(bool force) {
            Vector2 px = CurrentPixelSize();
            if (px.x < 1f || px.y < 1f) return;
            float dpi = DeviceDpi();
            bool touch = DeviceHasTouch();
            Rect safe = CurrentSafeArea(px);
            if (!force && px == PixelSize && Mathf.Approximately(dpi, Dpi) && touch == IsTouch && safe == SafeAreaPixels) {
                return;
            }

            PixelSize = px;
            Dpi = dpi;
            IsTouch = touch;
            SafeAreaPixels = safe;
            Mode = ResponsiveMath.Classify(px.x, px.y, dpi);
            Reference = ResponsiveMath.ReferenceFor(Mode);
            Match = ResponsiveMath.MatchFor(px.x, px.y, Reference);
            Scale = ResponsiveMath.CanvasScalerFactor(px.x, px.y, Reference, Match);
            MinTouchUnits = ResponsiveMath.MinTouchUnits(Scale, dpi, touch);

            if (scaler != null) {
                // The factor is computed here with the CanvasScaler formula and applied as a constant factor,
                // because the scaler would otherwise read the screen size instead of the camera target size.
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.referenceResolution = Reference;
                scaler.matchWidthOrHeight = Match;
                scaler.scaleFactor = Scale;
            }
            Version++;
            LayoutChanged?.Invoke();
        }

        // Canvas units for a physical size in points on this device.
        public float Units(float points) {
            return ResponsiveMath.PointsToUnits(points, Scale, Dpi);
        }
    }
}
