using UnityEngine;

namespace YAFE.UI {

    public enum ViewChoice { Mandelbrot = 0, Julia = 1 }

    // Mode logic for the "Mandelbrot | Julia" segmented control of the 2D pages.
    // In Portrait the two views share the width instead of the height: one view is shown at a time.
    // Landscape and CompactLandscape keep both views side by side.
    public static class ViewSwitch {

        public const string PrefKeyCpu = "yafe.cpu2d.view";
        public const string PrefKeyGpu = "yafe.gpu2d.view";

        public static bool UsesSingleView(LayoutMode mode) {
            return mode == LayoutMode.Portrait;
        }

        // Which views are visible for a layout mode and a choice.
        public static void Visible(LayoutMode mode, ViewChoice choice, out bool mandelbrot, out bool julia) {
            if (!UsesSingleView(mode)) {
                mandelbrot = true;
                julia = true;
                return;
            }
            mandelbrot = choice == ViewChoice.Mandelbrot;
            julia = choice == ViewChoice.Julia;
        }

        public static string PrefKey(bool cpu) {
            return cpu ? PrefKeyCpu : PrefKeyGpu;
        }

        // Unknown stored values fall back to the Mandelbrot view (where the Julia seed is picked).
        public static ViewChoice FromPref(int value) {
            return value == (int)ViewChoice.Julia ? ViewChoice.Julia : ViewChoice.Mandelbrot;
        }

        public static int ToPref(ViewChoice choice) {
            return (int)choice;
        }

        public static ViewChoice Toggle(ViewChoice choice) {
            return choice == ViewChoice.Mandelbrot ? ViewChoice.Julia : ViewChoice.Mandelbrot;
        }

        // A seed tap on the Mandelbrot view keeps the current choice: the first tap of a double-tap zoom
        // also picks a seed, and switching would move the second tap to the Julia view. The Julia segment
        // is highlighted instead, so the user sees that the Julia set changed.
        public static ViewChoice AfterSeedPick(ViewChoice choice) {
            return choice;
        }

        public static bool HighlightJuliaAfterSeedPick(LayoutMode mode, ViewChoice choice) {
            return UsesSingleView(mode) && choice == ViewChoice.Mandelbrot;
        }

        // Splits the views area into the control strip at the top and the cell for the single view below.
        // The control is at most maxControlWidth wide and centred; its height is at least minTouch.
        public static void SplitSingle(Rect area, float controlHeight, float minTouch, float maxControlWidth, float gap,
                                       out Rect control, out Rect cell) {
            float h = Mathf.Min(Mathf.Max(controlHeight, minTouch), Mathf.Max(0f, area.height));
            float w = Mathf.Min(area.width, Mathf.Max(maxControlWidth, 2f * minTouch));
            control = new Rect(area.center.x - w * 0.5f, area.yMax - h, w, h);
            float cellH = Mathf.Max(0f, area.height - h - gap);
            cell = new Rect(area.xMin, area.yMin, area.width, cellH);
        }

        // Rect of one segment inside the control (equal widths, left to right).
        public static Rect Segment(Rect control, int index, int count) {
            if (count <= 0) return control;
            float w = control.width / count;
            return new Rect(control.xMin + w * index, control.yMin, w, control.height);
        }
    }
}
