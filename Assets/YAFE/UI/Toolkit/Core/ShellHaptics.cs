using System;
using UnityEngine;

namespace YAFE.UI.Toolkit {

    public enum HapticKind { Selection, ImpactLight, ImpactMedium, Success }

    // The haptic feedback of the shell ([43] phase 2b M4). Every call goes to YAFE.Platform.Haptics (iOS only; it does
    // nothing elsewhere) and adds one to a counter per kind. The counters let the tests and the browser checks see the
    // calls on platforms without haptics. A test can set Sink: then the calls go to the sink and not to the platform.
    //   Selection     a segmented control, tab, section or stepper changes;
    //   ImpactLight   a hold picks the Julia seed; a zoom reaches its limit;
    //   Success       an export or a bookmark save finishes.
    // The user can turn the feedback off (more menu, "Haptic feedback"; saved in PlayerPrefs, on by default, [43] M4.1).
    // When it is off, a call plays nothing and does not add to the counters; Dropped counts these calls.
    public static class ShellHaptics {

        public const string PrefKey = "yafe.haptics";

        static readonly int[] counts = new int[4];
        static int dropped;
        static bool? enabled;

        // The user setting. Set writes the key and saves the prefs at once.
        public static bool Enabled {
            get {
                if (!enabled.HasValue) enabled = PlayerPrefs.GetInt(PrefKey, 1) != 0;
                return enabled.Value;
            }
            set {
                enabled = value;
                PlayerPrefs.SetInt(PrefKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        // Reads the saved setting again at the next query (tests that change the key).
        public static void ReloadSetting() { enabled = null; }

        public static int Dropped { get { return dropped; } }

        public static Action<HapticKind> Sink { get; set; }

        public static int Count(HapticKind kind) { return counts[(int)kind]; }

        public static int Total { get { return counts[0] + counts[1] + counts[2] + counts[3]; } }

        public static void Reset() { Array.Clear(counts, 0, counts.Length); dropped = 0; }

        public static void Selection() { Play(HapticKind.Selection); }
        public static void ImpactLight() { Play(HapticKind.ImpactLight); }
        public static void ImpactMedium() { Play(HapticKind.ImpactMedium); }
        public static void Success() { Play(HapticKind.Success); }

        public static void Play(HapticKind kind) {
            if (!Enabled) { dropped++; return; }
            counts[(int)kind]++;
            if (Sink != null) { Sink(kind); return; }
            switch (kind) {
                case HapticKind.Selection: YAFE.Platform.Haptics.Selection(); break;
                case HapticKind.ImpactLight: YAFE.Platform.Haptics.ImpactLight(); break;
                case HapticKind.ImpactMedium: YAFE.Platform.Haptics.ImpactMedium(); break;
                case HapticKind.Success: YAFE.Platform.Haptics.Success(); break;
            }
        }
    }

    // An edge detector: true once when a condition turns on (a zoom reaches its limit), then false until the condition
    // turns off and on again. A gesture that stays at the limit plays one feedback, not one per frame.
    public struct LimitEdge {
        bool on;
        public bool Rises(bool now) {
            bool rise = now && !on;
            on = now;
            return rise;
        }
        public bool On { get { return on; } }
    }
}
