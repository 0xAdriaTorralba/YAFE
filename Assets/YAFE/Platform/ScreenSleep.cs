using UnityEngine;

namespace YAFE.Platform {

    // When the app keeps the screen on. The desktop players of Unity start with SleepTimeout.NeverSleep: on macOS an open
    // app then holds the display on and also reports user activity again and again (HIDIdleTime goes back to zero), in
    // the background too. The app starts with the setting of the system, and ToolkitShell asks for the screen only while
    // something moves in front or a video is written. In a browser Unity ignores the value.
    public static class ScreenSleep {

        public static bool KeepsOn { get; private set; }

        // A video also counts in the background: sleep would stop a long one.
        public static bool Wanted(bool focused, bool animation, bool video) { return video || (focused && animation); }

        public static void Keep(bool on) {
            if (on != KeepsOn) Apply(on);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Begin() { Apply(false); }

        // Only these two values: on macOS a number of seconds does not end a hold that is already there.
        static void Apply(bool on) {
            KeepsOn = on;
            Screen.sleepTimeout = on ? SleepTimeout.NeverSleep : SleepTimeout.SystemSetting;
        }
    }
}
