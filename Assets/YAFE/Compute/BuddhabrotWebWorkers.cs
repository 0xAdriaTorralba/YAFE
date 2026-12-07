using System;
using System.Runtime.InteropServices;

namespace YAFE.Compute {

    /// <summary>
    /// WebGL backend of the orbit accumulation. Unity 2021.3 WebGL does not run managed (C#) threads, so the batches
    /// run in JavaScript Web Workers (Assets/Plugins/WebGL/YAFEBuddhabrotWorkers.jslib, its own pool). The JS side
    /// keeps the totals of the two halves; <see cref="Collect"/> copies them into a <see cref="BuddhabrotImage"/>,
    /// which C# tone-maps. <see cref="SetTable"/> sends the importance table of the next batches.
    /// No SharedArrayBuffer is needed. In the Editor and on desktop every method reports "unavailable".
    /// </summary>
    public static class BuddhabrotWebWorkers {

        /// <summary>Unknown also covers jobs that were cancelled (the JS side releases them).</summary>
        public enum JobState {
            Unknown = 0,
            Running = 1,
            Failed = 4
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int YAFE_Buddha_Available();
        [DllImport("__Internal")] private static extern int YAFE_Buddha_Count();
        [DllImport("__Internal")] private static extern int YAFE_Buddha_Activity();
        [DllImport("__Internal")] private static extern int YAFE_Buddha_Start(double[] packed, int length);
        [DllImport("__Internal")] private static extern int YAFE_Buddha_State(int job);
        [DllImport("__Internal")] private static extern double YAFE_Buddha_Samples(int job);
        [DllImport("__Internal")] private static extern int YAFE_Buddha_Results(int job);
        [DllImport("__Internal")] private static extern int YAFE_Buddha_Collect(int job, float[] a, float[] b, int length,
                                                                                double[] cellCost, double[] cellHits, int cells,
                                                                                double[] totals);
        [DllImport("__Internal")] private static extern void YAFE_Buddha_SetTable(int job, int version, float[] prob, int[] alias,
                                                                                  float[] weight, int cells);
        [DllImport("__Internal")] private static extern double YAFE_Buddha_WorkerMs(int job);
        [DllImport("__Internal")] private static extern void YAFE_Buddha_Cancel(int job);

        private static readonly double[] totals = new double[4];

        /// <summary>Queried every time: creates the pool on the first call; false when every worker failed.</summary>
        public static bool IsAvailable { get { return YAFE_Buddha_Available() == 1; } }

        public static int WorkerCount { get { return IsAvailable ? YAFE_Buddha_Count() : 0; } }

        /// <summary>Batch results returned by the pool so far, for any job. Watchdog signal.</summary>
        public static int PoolActivity() { return YAFE_Buddha_Activity(); }

        /// <summary>Starts the accumulation; returns the job id, or 0 when no worker is available.</summary>
        public static int Start(in BuddhabrotParams p) {
            double[] packed = p.ToArray();
            return YAFE_Buddha_Start(packed, packed.Length);
        }

        public static JobState State(int job) { return (JobState)YAFE_Buddha_State(job); }

        public static long Samples(int job) { return (long)YAFE_Buddha_Samples(job); }

        /// <summary>Batch results merged so far; changes when <see cref="Collect"/> would give new counts.</summary>
        public static int Results(int job) { return YAFE_Buddha_Results(job); }

        /// <summary>Copies the totals of a running job into the image (counts, samples, cell statistics).</summary>
        public static bool Collect(int job, BuddhabrotImage image) {
            BuddhabrotParams p = image.Params;
            if (YAFE_Buddha_Collect(job, image.A, image.B, p.HistogramLength, image.CellCost, image.CellHits, p.Cells, totals) != 1) {
                return false;
            }
            image.SamplesA = (long)totals[0];
            image.SamplesB = (long)totals[1];
            image.Hits = (long)totals[2];
            return true;
        }

        public static void SetTable(int job, BuddhabrotCellTable table) {
            if (job > 0 && table != null) YAFE_Buddha_SetTable(job, table.Version, table.Prob, table.Alias, table.Weight, table.Cells);
        }

        /// <summary>Worker milliseconds of the merged batches, all workers together.</summary>
        public static double WorkerMs(int job) { return YAFE_Buddha_WorkerMs(job); }

        public static void Cancel(int job) { if (job > 0) YAFE_Buddha_Cancel(job); }
#else
        public static bool IsAvailable { get { return false; } }
        public static int WorkerCount { get { return 0; } }
        public static int PoolActivity() { return 0; }
        public static int Start(in BuddhabrotParams p) { return 0; }
        public static JobState State(int job) { return JobState.Unknown; }
        public static long Samples(int job) { return 0; }
        public static int Results(int job) { return 0; }
        public static bool Collect(int job, BuddhabrotImage image) { return false; }
        public static void SetTable(int job, BuddhabrotCellTable table) { }
        public static double WorkerMs(int job) { return 0.0; }
        public static void Cancel(int job) { }
#endif
    }
}
