using UnityEngine;

namespace YAFE.Platform {

    // Frame rate of the iOS app. Unity on iOS draws at 30 fps when Application.targetFrameRate is not set; the
    // gestures and the 3D page need 60. 60 also on ProMotion screens (120 Hz), to save battery and heat: the
    // fractal shaders are heavy. Other platforms keep their own setting (the browser uses requestAnimationFrame).
    public static class FrameRate {

        public const int IOSTarget = 60;

#if UNITY_IOS && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Apply() {
            if (Application.targetFrameRate <= 0) Application.targetFrameRate = IOSTarget;
            Debug.Log("[YAFE-Perf] targetFrameRate=" + Application.targetFrameRate +
                      " display=" + Screen.currentResolution.refreshRateRatio.value.ToString("F0") + "Hz");
        }
#endif
    }
}
