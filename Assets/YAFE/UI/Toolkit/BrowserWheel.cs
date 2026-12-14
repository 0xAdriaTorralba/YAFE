using System;
using UnityEngine;

namespace YAFE.UI.Toolkit {

    // The wheel zoom of this frame for the 2D views of the shell ([43] task D), as ln(zoom factor) (positive = zoom in;
    // PointerWheel). Every view reads the same value in a frame; each view zooms only when the pointer is over it.
    //  - Browser: the wheel events on the canvas (YAFE_TK_WheelTake): wheel and trackpad scroll in pixels, and the
    //    trackpad pinch (ctrlKey) on its own scale. Unity's scroll delta has neither the pixels nor ctrlKey.
    //  - Editor and apps: the Unity scroll delta (GestureInputSource, so tests can give one), one step per notch.
    public static class BrowserWheel {

        static int frame = -1;
        static double value;

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern float YAFE_TK_WheelTake(int kind);
#endif

        public static double LogFactorThisFrame {
            get {
                if (frame != Time.frameCount) { frame = Time.frameCount; value = Take(); }
                return value;
            }
        }

        static double Take() {
#if UNITY_WEBGL && !UNITY_EDITOR
            try {
                return PointerWheel.LogFactorScroll(YAFE_TK_WheelTake(0)) + PointerWheel.LogFactorPinch(YAFE_TK_WheelTake(1));
            } catch (Exception) { return 0.0; }
#else
            return PointerWheel.LogFactorNotches(YAFE.Input.GestureInputSource.Current.MouseScrollDelta.y);
#endif
        }
    }
}
