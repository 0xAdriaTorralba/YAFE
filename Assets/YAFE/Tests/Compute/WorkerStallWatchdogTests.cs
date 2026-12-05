using NUnit.Framework;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    public class WorkerStallWatchdogTests {

        [Test]
        public void BusyPoolServingAnotherJob_NeverStalls() {
            // Regression (X1): Mandelbrot takes every worker for 60 s; Julia's own progress stays 0, but the
            // pool keeps returning Mandelbrot bands, so Julia must not be failed.
            WorkerStallWatchdog w = new WorkerStallWatchdog(10f);
            long activity = 0;
            for (int frame = 0; frame < 60 * 60; frame++) {
                if (frame % 30 == 0) activity++;   // one band every 0.5 s
                Assert.IsFalse(w.Tick(activity, 1f / 60f), "stalled at frame " + frame);
            }
        }

        [Test]
        public void IdlePool_StallsAfterLimit() {
            WorkerStallWatchdog w = new WorkerStallWatchdog(10f);
            Assert.IsFalse(w.Tick(5, 0.1f));
            int frames = 0;
            while (!w.Tick(5, 0.1f)) {
                frames++;
                Assert.Less(frames, 200, "never stalled");
            }
            Assert.AreEqual(100, frames, 1);   // 10 s of 0.1 s frames
        }

        [Test]
        public void PageFreeze_CountsAtMostHalfASecond() {
            // A frozen or sleeping page gives one huge frame delta; it must not fail the job on its own.
            WorkerStallWatchdog w = new WorkerStallWatchdog(10f);
            w.Tick(3, 0.016f);
            Assert.IsFalse(w.Tick(3, 120f));
            Assert.AreEqual(WorkerStallWatchdog.MaxFrameStep, w.StalledSeconds, 1e-6f);
            Assert.IsFalse(w.Tick(3, float.NaN));
            Assert.IsFalse(w.Tick(3, -1f));
        }

        [Test]
        public void ActivityResetsTheTimer() {
            WorkerStallWatchdog w = new WorkerStallWatchdog(1f);
            w.Tick(1, 0f);
            Assert.IsFalse(w.Tick(1, 0.5f));
            Assert.IsFalse(w.Tick(1, 0.4f));
            Assert.IsFalse(w.Tick(2, 0.5f));
            Assert.AreEqual(0f, w.StalledSeconds);
            Assert.IsFalse(w.Tick(2, 0.5f));
            Assert.IsFalse(w.Tick(2, 0.5f));
            Assert.IsTrue(w.Tick(2, 0.5f));
        }
    }
}
