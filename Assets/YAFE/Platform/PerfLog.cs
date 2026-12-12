using System.Globalization;
using UnityEngine;

namespace YAFE.Platform {

    // Frame-rate log of the iOS app, for the performance numbers of a device or simulator run:
    //   [YAFE-Perf] first frame t=1.84s screen=1179x2556 ...
    //   [YAFE-Perf] t=12.0s fps=59.8 frames=299 worst=21.4ms screen=1179x2556
    // One line every Interval seconds of real time. The time stamps let a reader match each window to the
    // page that was open (the [ViewLink] and [YAFE] lines of the same log). The CPU pages log their own time
    // to the first image ("[YAFE] Mandelbrot first image ... ms=").
    // Only in the iOS player; elsewhere the component is never created.
    public sealed class PerfLog : MonoBehaviour {

        public const float Interval = 5f;

        float windowStart;
        int frames;
        float worst;
        bool firstFrameLogged;

#if UNITY_IOS && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create() {
            var go = new GameObject("YAFE Perf Log");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            go.AddComponent<PerfLog>();
        }
#endif

        void Start() {
            windowStart = Time.realtimeSinceStartup;
        }

        void Update() {
            float now = Time.realtimeSinceStartup;
            if (!firstFrameLogged) {
                firstFrameLogged = true;
                Debug.Log("[YAFE-Perf] first frame t=" + F(now, 2) + "s screen=" + Screen.width + "x" + Screen.height +
                          " dpi=" + F(Screen.dpi, 0) + " targetFrameRate=" + Application.targetFrameRate +
                          " gpu=" + SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceName +
                          " cpus=" + SystemInfo.processorCount);
                windowStart = now;
                return;
            }
            frames++;
            float dt = Time.unscaledDeltaTime;
            if (dt > worst) worst = dt;
            float window = now - windowStart;
            if (window < Interval) return;
            Debug.Log("[YAFE-Perf] t=" + F(now, 1) + "s fps=" + F(frames / window, 1) + " frames=" + frames +
                      " worst=" + F(worst * 1000f, 1) + "ms screen=" + Screen.width + "x" + Screen.height);
            windowStart = now;
            frames = 0;
            worst = 0f;
        }

        static string F(float v, int digits) {
            return v.ToString("F" + digits, CultureInfo.InvariantCulture);
        }
    }
}
