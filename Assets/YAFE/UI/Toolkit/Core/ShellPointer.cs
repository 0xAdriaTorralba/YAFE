using System;
using UnityEngine;

namespace YAFE.UI.Toolkit {

    // Is a screen point over a control of the shell? Scripts outside the shell (the 3D camera) ask here before they
    // take a press. The shell sets Probe while it runs; without the shell the answer is always false, so these scripts
    // keep their old behaviour.
    public static class ShellPointer {

        // Screen pixels with the origin at the bottom left (Input.mousePosition).
        public static Func<Vector2, bool> Probe { get; set; }

        // True while a shell runs (it has set Probe). The shell then owns Esc (close a panel, show the controls), so the
        // 3D camera does not quit the app on Esc ([43] M4.1).
        public static bool ShellActive { get { return Probe != null; } }

        public static bool IsOver(Vector2 screenPixels) {
            var p = Probe;
            if (p == null) return false;
            try { return p(screenPixels); } catch (Exception) { return false; }
        }
    }
}
