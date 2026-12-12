using UnityEngine;

namespace YAFE.Platform {

    // Frame rate of the iOS app. Unity on iOS draws at 30 fps when Application.targetFrameRate is not set. The app asks
    // for 120: ProMotion iPhones and iPads (120 Hz) then draw gestures at up to 120 fps, and 60 Hz screens stay at 60
    // (iOS limits the rate to the screen). iPhones also need CADisableMinimumFrameDurationOnPhone in Info.plist
    // (IOSPostProcess). Adrià chose 120 over a fixed 60 (Phase 4 decision): more heat and battery use on heavy views.
    // Other platforms keep their own setting (the browser uses requestAnimationFrame).
    public static class FrameRate {

        public const int IOSTarget = 120;

#if UNITY_IOS && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Apply() {
            // Unity 6 on iOS starts with 60 already set (seen on the iOS 27.2 simulator), so this sets the value always.
            Application.targetFrameRate = IOSTarget;
            Debug.Log("[YAFE-Perf] targetFrameRate=" + Application.targetFrameRate +
                      " display=" + Screen.currentResolution.refreshRateRatio.value.ToString("F0") + "Hz");
        }
#endif
    }
}
