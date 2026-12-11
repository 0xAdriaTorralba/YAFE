using System;
using System.Runtime.InteropServices;

namespace YAFE.Compute {

    /// <summary>
    /// WebGL backend. Unity 2021.3 WebGL does not run managed (C#) threads, so the render runs in
    /// JavaScript Web Workers created by Assets/Plugins/WebGL/YAFEFractalWorkers.jslib.
    /// C# posts a job (packed KernelParams and the pass steps of a ProgressivePlan; for a custom palette also its
    /// colour table, one time for each table), polls it each frame and
    /// copies the RGBA32 buffer (bottom row first, as Texture2D.LoadRawTextureData expects) into a byte[]:
    /// the coarse image with <see cref="CopyImage"/> once the first pass is complete, the final image with
    /// <see cref="CopyResult"/> when the job is done.
    /// No SharedArrayBuffer is needed. In the Editor and on desktop every method reports "unavailable".
    /// </summary>
    public static class WebWorkerRenderer {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int YAFE_Workers_Available();
        [DllImport("__Internal")] private static extern int YAFE_Workers_Count();
        [DllImport("__Internal")] private static extern int YAFE_Workers_Activity();
        [DllImport("__Internal")] private static extern int YAFE_Workers_Start(double[] packed, int length, int[] steps, int stepCount);
        [DllImport("__Internal")] private static extern float YAFE_Workers_Progress(int job);
        [DllImport("__Internal")] private static extern int YAFE_Workers_State(int job);
        [DllImport("__Internal")] private static extern int YAFE_Workers_PassesDone(int job);
        [DllImport("__Internal")] private static extern int YAFE_Workers_ImageVersion(int job);
        [DllImport("__Internal")] private static extern int YAFE_Workers_CopyImage(int job, byte[] dst, int length);
        [DllImport("__Internal")] private static extern int YAFE_Workers_CopyResult(int job, byte[] dst, int length);
        [DllImport("__Internal")] private static extern double YAFE_Workers_ElapsedMs(int job);
        [DllImport("__Internal")] private static extern void YAFE_Workers_Cancel(int job);
        [DllImport("__Internal")] private static extern string YAFE_GetQueryParam(string name);
        [DllImport("__Internal")] private static extern int YAFE_Workers_HasPalette(int index);
        [DllImport("__Internal")] private static extern void YAFE_Workers_SetPalette(int index, byte[] rgba, int length);

        /// <summary>Queried every time: it drops to false when every worker failed to load or crashed.</summary>
        public static bool IsAvailable {
            get { return YAFE_Workers_Available() == 1; }
        }

        public static int WorkerCount { get { return IsAvailable ? YAFE_Workers_Count() : 0; } }

        /// <summary>
        /// Returns the job id, or 0 when no worker is available. <paramref name="steps"/> are the pass block
        /// sizes of a ProgressivePlan; null means one full-resolution pass.
        /// </summary>
        public static int Start(KernelParams p, int[] steps = null) {
            double[] packed = p.ToArray();
            if (steps == null || !ProgressivePlan.IsValid(steps)) steps = ProgressivePlan.SinglePass;
            // Custom palette: the JS side gets the colour table one time for each table (a changed palette is a
            // new table with a new index). The job finds it by the colormap index of the packed parameters.
            if (p.Lut != null && YAFE_Workers_HasPalette(p.Lut.Index) == 0) {
                YAFE_Workers_SetPalette(p.Lut.Index, p.Lut.Rgba, p.Lut.Rgba.Length);
            }
            return YAFE_Workers_Start(packed, packed.Length, steps, steps.Length);
        }

        /// <summary>Fraction of the pixels evaluated so far; negative for an unknown job.</summary>
        public static float Progress(int job) { return YAFE_Workers_Progress(job); }

        /// <summary>Band results returned by the pool so far, for any job. Watchdog signal.</summary>
        public static int PoolActivity() { return YAFE_Workers_Activity(); }

        public static JobState State(int job) { return (JobState) YAFE_Workers_State(job); }

        /// <summary>Passes of the job that are complete. From 1 on, the job has a complete (coarse) image.</summary>
        public static int PassesDone(int job) { return YAFE_Workers_PassesDone(job); }

        /// <summary>Changes every time the image of the job changes.</summary>
        public static int ImageVersion(int job) { return YAFE_Workers_ImageVersion(job); }

        /// <summary>
        /// Copies the current image of a running job; the job goes on. Returns the block size of its last
        /// complete pass, or 0 when the first pass is not complete yet (nothing is copied).
        /// </summary>
        public static int CopyImage(int job, byte[] dst) { return YAFE_Workers_CopyImage(job, dst, dst.Length); }

        /// <summary>Copies the final image of a finished job and releases the job.</summary>
        public static bool CopyResult(int job, byte[] dst) { return YAFE_Workers_CopyResult(job, dst, dst.Length) == 1; }

        public static double ElapsedMs(int job) { return YAFE_Workers_ElapsedMs(job); }

        public static void Cancel(int job) { if (job > 0) YAFE_Workers_Cancel(job); }

        public static string GetQueryParam(string name) { return YAFE_GetQueryParam(name); }
#else
        public static bool IsAvailable { get { return false; } }
        public static int WorkerCount { get { return 0; } }
        public static int Start(KernelParams p, int[] steps = null) { return 0; }
        public static float Progress(int job) { return 0f; }
        public static int PoolActivity() { return 0; }
        public static JobState State(int job) { return JobState.Unknown; }
        public static int PassesDone(int job) { return 0; }
        public static int ImageVersion(int job) { return 0; }
        public static int CopyImage(int job, byte[] dst) { return 0; }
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
