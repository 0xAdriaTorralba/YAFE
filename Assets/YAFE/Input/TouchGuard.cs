using UnityEngine;

namespace YAFE.Input {
    // Tells the original mouse code paths that a touch is (or just was) in progress.
    // On WebGL and mobile the player also reports touches as mouse button 0, so without this
    // a pinch or one-finger pan on the Mandelbrot view would also move the Julia seed.
    // Touch taps pick the seed through FractalGestureInput instead.
    // A held mouse button that overlaps a touch counts as touch until it is released: the WebGL
    // player can keep the emulated button down after touchCount has dropped to 0 (seen in headless
    // Chrome, where the final touchend of a sequence did not release it).
    public static class TouchGuard {
        const float Hold = 0.35f;
        static float lastTouch = -10f;
        static int lastFrame = -1;
        static bool pressFromTouch;

        public static bool Active {
            get {
                if (lastFrame != Time.frameCount) {
                    lastFrame = Time.frameCount;
                    float now = Time.unscaledTime;
                    if (UnityEngine.Input.touchCount > 0) lastTouch = now;
                    bool recent = now - lastTouch < Hold;
                    bool held = UnityEngine.Input.GetMouseButton(0);
                    if (held && recent) pressFromTouch = true;
                    if (!held) pressFromTouch = false;
                }
                return pressFromTouch || Time.unscaledTime - lastTouch < Hold;
            }
        }
    }
}
