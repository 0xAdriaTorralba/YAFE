using System;

namespace YAFE.Compute {

    /// <summary>
    /// Detects a stalled Web Worker pool. The signal is pool activity (band results for ANY job), not the
    /// progress of one job: free workers serve the oldest job first, so a second job can show no progress
    /// for a long time while the pool is busy and healthy. Time is the sum of frame deltas, each capped at
    /// <see cref="MaxFrameStep"/>, so a page freeze, a background tab or a device sleep does not count.
    /// </summary>
    public sealed class WorkerStallWatchdog {

        public const float MaxFrameStep = 0.5f;

        private readonly float limitSeconds;
        private bool hasActivity;
        private long lastActivity;
        private float stalledSeconds;

        public WorkerStallWatchdog(float limitSeconds) {
            this.limitSeconds = limitSeconds;
        }

        public float StalledSeconds { get { return stalledSeconds; } }

        /// <summary>Call once per frame. Returns true when the pool returned no band for the limit.</summary>
        public bool Tick(long activity, float deltaSeconds) {
            if (!hasActivity || activity != lastActivity) {
                hasActivity = true;
                lastActivity = activity;
                stalledSeconds = 0f;
                return false;
            }
            if (deltaSeconds > 0f && !float.IsNaN(deltaSeconds)) {
                stalledSeconds += Math.Min(deltaSeconds, MaxFrameStep);
            }
            return stalledSeconds > limitSeconds;
        }
    }
}
