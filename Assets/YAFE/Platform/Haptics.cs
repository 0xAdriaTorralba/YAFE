#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace YAFE.Platform {

    // Haptic feedback (Assets/Plugins/iOS/YAFEPlatform.mm). On iOS it uses the system feedback generators
    // (UISelectionFeedbackGenerator, UIImpactFeedbackGenerator, UINotificationFeedbackGenerator). On other
    // platforms, in the editor and in tests every call does nothing.
    //   Selection     a value changes in steps (picker, segmented control, Julia seed);
    //   ImpactLight   a small physical event (zoom reaches a limit);
    //   ImpactMedium  a stronger physical event;
    //   Success       a task ends well (export saved).
    public static class Haptics {

        // Sets whether calls play feedback (for a user setting). The system setting "System Haptics" still applies.
        public static bool Enabled { get; set; } = true;

        // Number of calls that reached the native generators (diagnostics and tests; stays 0 off iOS).
        public static int NativeCallCount { get; private set; }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void YAFE_Haptics_Play(int kind);
        public static bool IsSupported { get { return true; } }
#else
        public static bool IsSupported { get { return false; } }
#endif

        public static void Selection() { Play(0); }
        public static void ImpactLight() { Play(1); }
        public static void ImpactMedium() { Play(2); }
        public static void Success() { Play(3); }

        static void Play(int kind) {
            if (!Enabled || !IsSupported) return;
#if UNITY_IOS && !UNITY_EDITOR
            NativeCallCount++;
            YAFE_Haptics_Play(kind);
#endif
        }
    }
}
