using System;
using UnityEngine;
using UnityEngine.Accessibility;

namespace YAFE.UI.Toolkit {

    // The text size of the shell in percent (issue 25; docs/design/ACCESSIBILITY.md). The whole interface grows with it,
    // so the texts keep their room and the targets get larger too. The layout then has fewer points: a 1280 x 800 window
    // at 200 % is laid out as 640 x 400.
    //  - No choice: the text size of the device (iOS Dynamic Type through Unity's AccessibilitySettings), never below 100.
    //  - The choice of the user is in PlayerPrefs. A choice equal to the size of the device removes it.
    //  - Limit() is the largest size that leaves 320 points on the short side, the smallest screen that the layout supports.
    public static class ShellTextSize {

        public const string PrefKey = "yafe.textsize";
        public const float MinShortSide = 320f;

        public static readonly int[] Steps = { 100, 110, 120, 135, 150, 175, 200 };

        static int? choice;
        static bool loaded;

        // Tests: the text size of the device (null = the real one).
        public static float? SimulatedSystem { get; set; }

        public static int? Choice {
            get {
                if (!loaded) {
                    loaded = true;
                    int v = PlayerPrefs.GetInt(PrefKey, 0);
                    choice = v > 0 ? Nearest(v) : (int?)null;
                }
                return choice;
            }
            set {
                loaded = true;
                choice = value.HasValue ? Nearest(value.Value) : (int?)null;
                if (choice.HasValue) PlayerPrefs.SetInt(PrefKey, choice.Value); else PlayerPrefs.DeleteKey(PrefKey);
                PlayerPrefs.Save();
            }
        }

        // Reads the saved choice again at the next query (tests that change the key).
        public static void Reload() { loaded = false; }

        // The size of the device as the nearest step.
        public static int System {
            get {
                float s = SimulatedSystem ?? AccessibilitySettings.fontScale;
                return float.IsNaN(s) || s <= 0f ? 100 : Nearest(Mathf.RoundToInt(s * 100f));
            }
        }

        public static int Wanted { get { return Choice ?? System; } }

        public static int Nearest(int percent) {
            int best = Steps[0];
            foreach (int s in Steps) if (Math.Abs(s - percent) < Math.Abs(best - percent)) best = s;
            return best;
        }

        // The largest step for a screen, in points at 100 %.
        public static int Limit(float widthPt, float heightPt) {
            float side = Mathf.Min(widthPt, heightPt);
            int best = Steps[0];
            foreach (int s in Steps) if (side * 100f / s >= MinShortSide) best = s;
            return best;
        }

        // The size in use on a screen, in percent.
        public static int Effective(float widthPt, float heightPt) { return Mathf.Min(Wanted, Limit(widthPt, heightPt)); }

        // One step up or down from the size in use. The size of the device removes the choice.
        public static void Step(int dir, float widthPt, float heightPt) {
            int at = Array.IndexOf(Steps, Effective(widthPt, heightPt));
            int next = Steps[Mathf.Clamp(at + dir, 0, Array.IndexOf(Steps, Limit(widthPt, heightPt)))];
            Choice = next == System ? (int?)null : next;
        }
    }
}
