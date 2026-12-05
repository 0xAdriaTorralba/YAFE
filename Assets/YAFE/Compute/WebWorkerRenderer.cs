using System;
using System.Runtime.InteropServices;

namespace YAFE.Compute {

    /// <summary>
    /// WebGL backend. Unity 2021.3 WebGL does not run managed (C#) threads, so the render runs in
    /// JavaScript Web Workers created by Assets/Plugins/WebGL/YAFEFractalWorkers.jslib.
    /// C# posts a job (packed KernelParams), polls the progress each frame and, when the job is done,
    /// copies the RGBA32 buffer (bottom row first, as Texture2D.LoadRawTextureData expects) into a byte[].
    /// No SharedArrayBuffer is needed. In the Editor and on desktop every method reports "unavailable".
    /// </summary>
    public static class WebWorkerRenderer {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int YAFE_Workers_Available();
        [DllImport("__Internal")] private static extern int YAFE_Workers_Count();
        [DllImport("__Internal")] private static extern int YAFE_Workers_Activity();
        [DllImport("__Internal")] private static extern int YAFE_Workers_Start(double[] packed, int length);
        [DllImport("__Internal")] private static extern float YAFE_Workers_Progress(int job);
        [DllImport("__Internal")] private static extern int YAFE_Workers_State(int job);
        [DllImport("__Internal")] private static extern int YAFE_Workers_CopyResult(int job, byte[] dst, int length);
        [DllImport("__Internal")] private static extern double YAFE_Workers_ElapsedMs(int job);
        [DllImport("__Internal")] private static extern void YAFE_Workers_Cancel(int job);
        [DllImport("__Internal")] private static extern string YAFE_GetQueryParam(string name);

        /// <summary>Queried every time: it drops to false when every worker failed to load or crashed.</summary>
        public static bool IsAvailable {
            get { return YAFE_Workers_Available() == 1; }
        }

        public static int WorkerCount { get { return IsAvailable ? YAFE_Workers_Count() : 0; } }

        /// <summary>Returns the job id, or 0 when no worker is available.</summary>
        public static int Start(KernelParams p) {
            double[] packed = p.ToArray();
            return YAFE_Workers_Start(packed, packed.Length);
        }

        public static float Progress(int job) { return YAFE_Workers_Progress(job); }

        /// <summary>Band results returned by the pool so far, for any job. Watchdog signal.</summary>
        public static int PoolActivity() { return YAFE_Workers_Activity(); }

        public static JobState State(int job) { return (JobState) YAFE_Workers_State(job); }

        public static bool CopyResult(int job, byte[] dst) { return YAFE_Workers_CopyResult(job, dst, dst.Length) == 1; }

        public static double ElapsedMs(int job) { return YAFE_Workers_ElapsedMs(job); }

        public static void Cancel(int job) { if (job > 0) YAFE_Workers_Cancel(job); }

        public static string GetQueryParam(string name) { return YAFE_GetQueryParam(name); }
#else
        public static bool IsAvailable { get { return false; } }
        public static int WorkerCount { get { return 0; } }
        public static int Start(KernelParams p) { return 0; }
        public static float Progress(int job) { return 0f; }
        public static int PoolActivity() { return 0; }
        public static JobState State(int job) { return JobState.Unknown; }
        public static bool CopyResult(int job, byte[] dst) { return false; }
        public static double ElapsedMs(int job) { return 0.0; }
        public static void Cancel(int job) { }
        public static string GetQueryParam(string name) { return null; }
#endif

        /// <summary>Unknown also covers jobs that were cancelled or copied (the JS side releases them).</summary>
        public enum JobState {
            Unknown = 0,
            Running = 1,
            Done = 2,
            Cancelled = 3,
            Failed = 4
        }
    }
}
