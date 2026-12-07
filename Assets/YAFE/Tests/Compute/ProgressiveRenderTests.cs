using System;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Progressive render: the pass plan (ProgressivePlan), the pass rows of the kernel, the single-thread stepper
    /// (ProgressiveRender) and the desktop job (ParallelRenderJob with steps). The main property: every pixel is
    /// evaluated one time, so the finished image equals FractalKernel.Render byte for byte, and after each pass
    /// the image is a complete coarse image of the same view.
    /// </summary>
    public class ProgressiveRenderTests {

        private static KernelParams Make(int width = 64, int height = 64, FractalFamily family = FractalFamily.Polynomial,
                                         FractalAlgorithm algorithm = FractalAlgorithm.Escape, bool julia = false,
                                         double cRe = 0.0, double cIm = 0.0, int degree = 2, int maxIters = 200,
                                         int colormap = Colormaps.Sin, bool smooth = false, double panX = -0.5,
                                         double half = 2.0, double panY = 0.0) {
            return KernelParams.FromView(width, height, half, half, panX, panY, maxIters, 2.0, degree, 5000,
                                         family, algorithm, julia, cRe, cIm, colormap, smooth);
        }

        private static readonly KernelParams[] RenderCases = {
            Make(),
            Make(width: 65, height: 63, colormap: Colormaps.Gradient, maxIters: 150),
            Make(width: 100, height: 37, algorithm: FractalAlgorithm.Henriksen, colormap: Colormaps.Cos),
            Make(width: 37, height: 100, julia: true, cRe: -0.8, cIm: 0.156, panX: 0.0, colormap: Colormaps.Tan),
            Make(julia: true, cRe: -0.12, cIm: 0.75, panX: 0.0, algorithm: FractalAlgorithm.Henriksen),
            Make(width: 96, height: 80, family: FractalFamily.BurningShip, colormap: Colormaps.Fire, smooth: true),
            Make(width: 81, height: 81, family: FractalFamily.Tricorn, degree: 3, colormap: Colormaps.Ocean, smooth: true),
            Make(family: FractalFamily.Celtic, colormap: Colormaps.UltraFractal, smooth: true),
            // A deep view: neighbouring pixels differ only in the last bits of their coordinates.
            Make(width: 72, height: 72, panX: -0.743643887037151, panY: 0.13182590420533, half: 4e-13, maxIters: 400),
            Make(width: 1, height: 1),
            Make(width: 9, height: 2),
        };

        // Test parameters are indexes into RenderCases, so every test case has its own name.
        private static int[] CaseIndexes() {
            int[] indexes = new int[RenderCases.Length];
            for (int k = 0; k < indexes.Length; k++) indexes[k] = k;
            return indexes;
        }

        private static readonly int[][] Plans = {
            new[] { 1 },
            new[] { 2, 1 },
            new[] { 4, 2, 1 },
            new[] { 8, 4, 2, 1 },
            new[] { 16, 8, 4, 2, 1 },
            new[] { 8, 1 },
            new[] { 6, 3, 1 },
            new[] { 5, 1 },
        };

        private static void AssertSameImage(Color32[] expected, Color32[] actual, int width, string what) {
            Assert.AreEqual(expected.Length, actual.Length, what + ": size");
            for (int k = 0; k < expected.Length; k++) {
                if (!expected[k].Equals(actual[k])) {
                    Assert.Fail(what + ": pixel (" + (k % width) + ", " + (k / width) + ") differs: " + expected[k] + " vs " + actual[k]);
                }
            }
        }

        // The coarse image that a complete pass with this step leaves: every pixel shows the nearest sample.
        private static Color32[] Mosaic(Color32[] final, int width, int height, int step) {
            Color32[] m = new Color32[final.Length];
            for (int y = 0; y < height; y++) {
                int sy = ProgressivePlan.SampleIndexOf(y, step, height) * step;
                for (int x = 0; x < width; x++) {
                    int sx = ProgressivePlan.SampleIndexOf(x, step, width) * step;
                    m[y * width + x] = final[sy * width + sx];
                }
            }
            return m;
        }

        // ------------------------------------------------------------ plan

        [TestCase(750, 750, 100, new[] { 8, 4, 2, 1 })]
        [TestCase(750, 750, 5000, new[] { 8, 4, 2, 1 })]
        [TestCase(256, 256, 100, new[] { 8, 4, 2, 1 })]
        [TestCase(255, 255, 100, new[] { 4, 2, 1 })]
        [TestCase(200, 200, 100, new[] { 4, 2, 1 })]
        [TestCase(64, 64, 1000, new[] { 2, 1 })]
        [TestCase(63, 63, 1000, new[] { 1 })]
        [TestCase(750, 100, 100, new[] { 2, 1 })]
        [TestCase(100, 750, 100, new[] { 2, 1 })]
        public void Plan_Steps_KeepEnoughSamplesInTheFirstPass(int width, int height, int maxIters, int[] expected) {
            CollectionAssert.AreEqual(expected, ProgressivePlan.Steps(width, height, maxIters));
        }

        [Test]
        public void Plan_Steps_CheapRendersGetOnePass() {
            // 750 x 750 x 3 iterations is below ProgressivePlan.CheapWork; 4 iterations is not.
            CollectionAssert.AreEqual(new[] { 1 }, ProgressivePlan.Steps(750, 750, 3));
            CollectionAssert.AreEqual(new[] { 8, 4, 2, 1 }, ProgressivePlan.Steps(750, 750, 4));
            CollectionAssert.AreEqual(new[] { 1 }, ProgressivePlan.Steps(100, 100, 100));
            CollectionAssert.AreEqual(new[] { 1 }, ProgressivePlan.Steps(1, 1, 1000000));
            Assert.Less((long) 750 * 750 * 3, ProgressivePlan.CheapWork);
            Assert.GreaterOrEqual((long) 750 * 750 * 4, ProgressivePlan.CheapWork);
        }

        [Test]
        public void Plan_Steps_CoarsestStepIsALimit() {
            CollectionAssert.AreEqual(new[] { 1 }, ProgressivePlan.Steps(750, 750, 100, 1));
            CollectionAssert.AreEqual(new[] { 2, 1 }, ProgressivePlan.Steps(750, 750, 100, 2));
            CollectionAssert.AreEqual(new[] { 2, 1 }, ProgressivePlan.Steps(750, 750, 100, 3));
            CollectionAssert.AreEqual(new[] { 4, 2, 1 }, ProgressivePlan.Steps(750, 750, 100, 4));
            CollectionAssert.AreEqual(new[] { 16, 8, 4, 2, 1 }, ProgressivePlan.Steps(750, 750, 100, 16));
            // 750 / 32 = 23 samples: below MinCoarseSamples, so 16 stays the first step.
            CollectionAssert.AreEqual(new[] { 16, 8, 4, 2, 1 }, ProgressivePlan.Steps(750, 750, 100, 64));
            Assert.Throws<ArgumentOutOfRangeException>(() => ProgressivePlan.Steps(0, 10, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => ProgressivePlan.Steps(10, -1, 100));
        }

        [Test]
        public void Plan_Steps_AreAlwaysValid() {
            int[] sizes = { 1, 2, 31, 32, 63, 64, 65, 127, 128, 200, 255, 256, 257, 750, 1024, 4000 };
            foreach (int w in sizes) {
                foreach (int h in sizes) {
                    foreach (int iters in new[] { 1, 50, 100000 }) {
                        int[] steps = ProgressivePlan.Steps(w, h, iters);
                        Assert.IsTrue(ProgressivePlan.IsValid(steps), w + "x" + h + " iters " + iters);
                        Assert.LessOrEqual(steps[0], ProgressivePlan.DefaultCoarsestStep);
                        if (steps[0] > 1) {
                            Assert.GreaterOrEqual(Math.Min(w, h) / steps[0], ProgressivePlan.MinCoarseSamples, w + "x" + h);
                        }
                    }
                }
            }
        }

        [Test]
        public void Plan_IsValid() {
            foreach (int[] plan in Plans) Assert.IsTrue(ProgressivePlan.IsValid(plan), string.Join("/", plan));
            Assert.IsTrue(ProgressivePlan.IsValid(ProgressivePlan.SinglePass));
            Assert.IsFalse(ProgressivePlan.IsValid(null));
            Assert.IsFalse(ProgressivePlan.IsValid(new int[0]));
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { 2 }), "the last step must be 1");
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { 1, 1 }), "steps must get smaller");
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { 4, 8, 1 }));
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { 8, 3, 1 }), "a step must divide the step before it");
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { 0, 1 }));
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { -2, 1 }));
            Assert.IsFalse(ProgressivePlan.IsValid(new[] { 4, 2, 0 }));
        }

        [Test]
        public void Plan_EveryPixelIsANewSampleOfExactlyOnePass() {
            int[][] sizes = { new[] { 1, 1 }, new[] { 7, 5 }, new[] { 64, 64 }, new[] { 65, 63 }, new[] { 100, 37 }, new[] { 750, 750 } };
            foreach (int[] size in sizes) {
                int w = size[0], h = size[1];
                foreach (int[] plan in Plans) {
                    string what = w + "x" + h + " plan " + string.Join("/", plan);
                    int[] hits = new int[w * h];
                    long total = 0;
                    for (int pass = 0; pass < plan.Length; pass++) {
                        int step = plan[pass];
                        int prev = ProgressivePlan.PrevStep(plan, pass);
                        Assert.AreEqual(pass == 0 ? 0 : plan[pass - 1], prev);
                        long inPass = 0;
                        int rows = ProgressivePlan.SampleCount(h, step);
                        for (int row = 0; row < rows; row++) {
                            int inRow = 0;
                            for (int x = 0; x < w; x += step) {
                                if (!ProgressivePlan.IsNewSample(x, row * step, prev)) continue;
                                hits[row * step * w + x]++;
                                inRow++;
                            }
                            Assert.AreEqual(inRow, ProgressivePlan.NewSamplesInRow(w, step, prev, row), what + " row " + row);
                            inPass += inRow;
                        }
                        Assert.AreEqual(inPass, ProgressivePlan.NewSamples(w, h, step, prev), what + " pass " + pass);
                        total += inPass;
                    }
                    Assert.AreEqual((long) w * h, total, what);
                    for (int k = 0; k < hits.Length; k++) {
                        if (hits[k] != 1) Assert.Fail(what + ": pixel " + k + " is a sample of " + hits[k] + " passes");
                    }
                }
            }
        }

        [Test]
        public void Plan_BlocksTileTheAxisAroundTheirSamples() {
            foreach (int size in new[] { 1, 2, 3, 7, 8, 9, 15, 16, 17, 63, 64, 65, 750 }) {
                foreach (int step in new[] { 1, 2, 3, 4, 5, 6, 8, 16 }) {
                    string what = "size " + size + " step " + step;
                    int count = ProgressivePlan.SampleCount(size, step);
                    Assert.AreEqual((size + step - 1) / step, count, what);
                    Assert.Less((count - 1) * step, size, what + ": the last sample is inside the image");
                    Assert.GreaterOrEqual(count * step, size, what + ": no sample is missing");
                    int next = 0;
                    for (int i = 0; i < count; i++) {
                        int start = ProgressivePlan.BlockStart(i, step);
                        int end = ProgressivePlan.BlockEnd(i, step, size);
                        Assert.AreEqual(next, start, what + ": block " + i + " starts where the block before it ends");
                        Assert.Greater(end, start, what + ": block " + i + " is not empty");
                        Assert.IsTrue(start <= i * step && i * step < end, what + ": block " + i + " holds its sample");
                        for (int pixel = start; pixel < end; pixel++) {
                            Assert.AreEqual(i, ProgressivePlan.SampleIndexOf(pixel, step, size), what + " pixel " + pixel);
                        }
                        next = end;
                    }
                    Assert.AreEqual(size, next, what + ": the blocks end at the image edge");
                }
            }
        }

        [Test]
        public void Plan_RemainingMs_IsProportionalToThePixelsLeft() {
            Assert.AreEqual(double.PositiveInfinity, ProgressivePlan.RemainingMs(10.0, 0, 1000));
            Assert.AreEqual(double.PositiveInfinity, ProgressivePlan.RemainingMs(0.0, 10, 1000));
            Assert.AreEqual(0.0, ProgressivePlan.RemainingMs(10.0, 1000, 1000));
            Assert.AreEqual(0.0, ProgressivePlan.RemainingMs(10.0, 1200, 1000));
            Assert.AreEqual(30.0, ProgressivePlan.RemainingMs(10.0, 250, 1000), 1e-9);
            Assert.AreEqual(10.0, ProgressivePlan.RemainingMs(10.0, 500, 1000), 1e-9);
            // First pass of a 750 x 750 image done after 5 ms: about 63 times as much work is left.
            long firstPass = ProgressivePlan.NewSamples(750, 750, 8, 0);
            Assert.AreEqual(94L * 94L, firstPass);
            Assert.AreEqual(5.0 * (562500 - firstPass) / firstPass, ProgressivePlan.RemainingMs(5.0, firstPass, 562500), 1e-9);
        }

        // ------------------------------------------------------------ kernel passes

        [Test]
        public void RenderProgressive_EqualsOnePassRender_ByteForByte([ValueSource(nameof(CaseIndexes))] int renderCase) {
            KernelParams p = RenderCases[renderCase];
            Color32[] single = FractalKernel.Render(in p);
            foreach (int[] plan in Plans) {
                Color32[] progressive = FractalKernel.RenderProgressive(in p, plan);
                AssertSameImage(single, progressive, p.Width, "plan " + string.Join("/", plan));
            }
        }

        [Test]
        public void RenderPassRow_OnePass_IsRenderRow() {
            KernelParams p = Make(width: 65, height: 63);
            Color32[] single = FractalKernel.Render(in p);
            Color32[] rows = new Color32[p.Width * p.Height];
            for (int row = 0; row < p.Height; row++) {
                Assert.AreEqual(p.Width, FractalKernel.RenderPassRow(in p, 1, 0, row, rows));
            }
            AssertSameImage(single, rows, p.Width, "one pass");
        }

        [Test]
        public void RenderPassRow_ReturnsTheNumberOfNewSamples_AndKeepsEarlierSamples() {
            KernelParams p = Make(width: 65, height: 63, colormap: Colormaps.Gradient);
            int[] plan = { 8, 4, 2, 1 };
            Color32[] final = FractalKernel.Render(in p);
            Color32[] image = new Color32[p.Width * p.Height];
            for (int pass = 0; pass < plan.Length; pass++) {
                int step = plan[pass];
                int prev = ProgressivePlan.PrevStep(plan, pass);
                int rows = ProgressivePlan.SampleCount(p.Height, step);
                for (int row = 0; row < rows; row++) {
                    int evaluated = FractalKernel.RenderPassRow(in p, step, prev, row, image);
                    Assert.AreEqual(ProgressivePlan.NewSamplesInRow(p.Width, step, prev, row), evaluated, "pass " + pass + " row " + row);
                    // Samples of the passes so far already have their final value at their own pixel.
                    int py = row * step;
                    for (int px = 0; px < p.Width; px += step) {
                        Assert.IsTrue(final[py * p.Width + px].Equals(image[py * p.Width + px]), "sample (" + px + ", " + py + ") in pass " + pass);
                    }
                }
            }
            AssertSameImage(final, image, p.Width, "all passes");
        }

        [Test]
        public void AfterEachPass_TheImageIsACompleteCoarseImageOfTheView([ValueSource(nameof(CaseIndexes))] int renderCase) {
            KernelParams p = RenderCases[renderCase];
            int[] plan = { 8, 4, 2, 1 };
            Color32[] final = FractalKernel.Render(in p);
            // The buffer starts with another colour everywhere: a pixel that no pass paints would keep it.
            Color32[] buffer = new Color32[p.Width * p.Height];
            for (int k = 0; k < buffer.Length; k++) buffer[k] = new Color32(1, 2, 3, 4);
            ProgressiveRender render = new ProgressiveRender(p, plan, buffer);
            for (int pass = 0; pass < plan.Length; pass++) {
                while (render.PassesDone == pass) Assert.IsTrue(render.RenderNextRow());
                Assert.AreEqual(pass + 1, render.PassesDone);
                Assert.AreEqual(plan[pass], render.Block);
                AssertSameImage(Mosaic(final, p.Width, p.Height, plan[pass]), buffer, p.Width, "after the pass with step " + plan[pass]);
            }
            Assert.IsTrue(render.IsDone);
            AssertSameImage(final, buffer, p.Width, "final");
        }

        [Test]
        public void RenderProgressive_RejectsInvalidPlans() {
            KernelParams p = Make();
            Assert.Throws<ArgumentException>(() => FractalKernel.RenderProgressive(in p, new[] { 2 }));
            Assert.Throws<ArgumentException>(() => FractalKernel.RenderProgressive(in p, null));
            Assert.Throws<ArgumentException>(() => new ProgressiveRender(p, new[] { 4, 3, 1 }));
            Assert.Throws<ArgumentException>(() => new ProgressiveRender(p, new[] { 2, 1 }, new Color32[10]));
            Assert.Throws<ArgumentException>(() => new ParallelRenderJob(p, null, 8, new[] { 3, 2, 1 }));
            Assert.Throws<ArgumentException>(() => new ParallelRenderJob(p, new Color32[10]));
        }

        // ------------------------------------------------------------ single-thread stepper

        [Test]
        public void ProgressiveRender_StepsRowByRow() {
            KernelParams p = Make(width: 65, height: 63, colormap: Colormaps.Fire, smooth: true);
            int[] plan = { 4, 2, 1 };
            ProgressiveRender render = new ProgressiveRender(p, plan);
            Assert.AreEqual(0, render.PassesDone);
            Assert.AreEqual(0, render.Block);
            Assert.AreEqual(0, render.PixelsDone);
            Assert.AreEqual(0f, render.Progress);
            Assert.IsFalse(render.IsDone);

            int total = p.Width * p.Height;
            int expected = 0;
            int lastBlock = 0;
            for (int pass = 0; pass < plan.Length; pass++) {
                int rows = ProgressivePlan.SampleCount(p.Height, plan[pass]);
                for (int row = 0; row < rows; row++) {
                    Assert.AreEqual(pass, render.PassesDone, "pass before row " + row);
                    Assert.AreEqual(lastBlock, render.Block);
                    Assert.IsTrue(render.RenderNextRow());
                    expected += ProgressivePlan.NewSamplesInRow(p.Width, plan[pass], ProgressivePlan.PrevStep(plan, pass), row);
                    Assert.AreEqual(expected, render.PixelsDone);
                    Assert.AreEqual((float) expected / total, render.Progress, 1e-6f);
                }
                lastBlock = plan[pass];
                Assert.AreEqual(pass + 1, render.PassesDone);
            }
            Assert.IsTrue(render.IsDone);
            Assert.AreEqual(1, render.Block);
            Assert.AreEqual(total, render.PixelsDone);
            Assert.AreEqual(1f, render.Progress);
            Assert.IsFalse(render.RenderNextRow(), "a finished render has no next row");
            Assert.AreEqual(total, render.PixelsDone);
            AssertSameImage(FractalKernel.Render(in p), render.Pixels, p.Width, "stepper");
        }

        [Test]
        public void ProgressiveRender_RenderAll_EqualsOnePassRender([ValueSource(nameof(CaseIndexes))] int renderCase) {
            KernelParams p = RenderCases[renderCase];
            ProgressiveRender render = new ProgressiveRender(p, ProgressivePlan.Steps(p.Width, p.Height, 1000000));
            render.RenderAll();
            Assert.IsTrue(render.IsDone);
            Assert.AreEqual(p.Width * p.Height, render.PixelsDone);
            AssertSameImage(FractalKernel.Render(in p), render.Pixels, p.Width, "RenderAll");
        }

        // ------------------------------------------------------------ desktop job

        [Test]
        public void ParallelJob_WithPasses_EqualsOnePassRender_ByteForByte([ValueSource(nameof(CaseIndexes))] int renderCase,
                                                                           [Values(1, 8, 64)] int rowsPerBand) {
            KernelParams p = RenderCases[renderCase];
            Color32[] single = FractalKernel.Render(in p);
            foreach (int[] plan in Plans) {
                ParallelRenderJob job = new ParallelRenderJob(p, null, rowsPerBand, plan);
                Assert.AreEqual(0, job.PassesDone);
                Assert.AreEqual(0, job.Block);
                Assert.AreEqual(0, job.RowsDone);
                job.RunBlocking();
                string what = "plan " + string.Join("/", plan) + " rows per band " + rowsPerBand;
                Assert.IsTrue(job.Succeeded, what);
                Assert.IsTrue(job.IsCompleted, what);
                Assert.AreEqual(p.Width * p.Height, job.PixelsDone, what);
                Assert.AreEqual(p.Height, job.RowsDone, what);
                Assert.AreEqual(plan.Length, job.PassesDone, what);
                Assert.AreEqual(1, job.Block, what);
                Assert.AreEqual(1.0f, job.Progress, what);
                AssertSameImage(single, job.Pixels, p.Width, what);
            }
        }

        [Test]
        public void ParallelJob_WithoutSteps_IsOnePass() {
            KernelParams p = Make();
            ParallelRenderJob job = new ParallelRenderJob(p);
            CollectionAssert.AreEqual(new[] { 1 }, job.Steps);
            Assert.AreEqual(ParallelRenderJob.DefaultRowsPerBand, job.RowsPerBand);
            Assert.AreEqual(8, job.BandCount);
            job.RunBlocking();
            Assert.AreEqual(1, job.PassesDone);
            AssertSameImage(FractalKernel.Render(in p), job.Pixels, p.Width, "default job");
        }

        [Test]
        public void ParallelJob_OnePass_RowsDoneCountsCompleteRows() {
            // The tiled export renders one pass and shows this row count while the job runs.
            KernelParams p = Make(width: 300, height: 200, maxIters: 3000);
            ParallelRenderJob job = new ParallelRenderJob(p, null, 1).Start();
            int last = 0;
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            while (!job.IsCompleted && w.ElapsedMilliseconds < 120000) {
                int pixels = job.PixelsDone;
                int rows = job.RowsDone;
                Assert.AreEqual(0, pixels % p.Width, "a one-pass job counts complete rows only");
                Assert.GreaterOrEqual(rows, last, "the row count went down");
                Assert.GreaterOrEqual(rows, pixels / p.Width);
                Assert.LessOrEqual(rows, p.Height);
                last = rows;
                System.Threading.Thread.Sleep(0);
            }
            Assert.IsTrue(job.Succeeded);
            Assert.IsNull(job.Error);
            Assert.AreEqual(p.Height, job.RowsDone);
            Assert.AreEqual(p.Width * p.Height, job.PixelsDone);
        }

        [Test]
        public void ParallelJob_Started_ShowsACompleteCoarseImageWhileItRefines() {
            // Slow enough to be seen between the passes: the main cardioid at many iterations.
            KernelParams p = Make(width: 320, height: 320, maxIters: 6000);
            int[] plan = { 8, 4, 2, 1 };
            Color32[] buffer = new Color32[p.Width * p.Height];
            Color32 unset = new Color32(1, 2, 3, 4);
            for (int k = 0; k < buffer.Length; k++) buffer[k] = unset;
            ParallelRenderJob job = new ParallelRenderJob(p, buffer, ParallelRenderJob.DefaultRowsPerBand, plan).Start();
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            while (job.PassesDone == 0 && !job.IsCompleted && w.ElapsedMilliseconds < 60000) {
                System.Threading.Thread.Sleep(0);
            }
            Assert.GreaterOrEqual(job.PassesDone, 1, "the first pass did not end");
            // From the first pass on, no pixel of the buffer is unset, at any moment.
            Color32[] copy = (Color32[]) buffer.Clone();
            int block = job.Block;
            for (int k = 0; k < copy.Length; k++) {
                if (copy[k].Equals(unset)) Assert.Fail("pixel " + k + " has no colour after the first pass (block " + block + ")");
            }
            while (!job.IsCompleted && w.ElapsedMilliseconds < 120000) {
                System.Threading.Thread.Sleep(1);
            }
            Assert.IsTrue(job.Succeeded);
            Assert.IsNull(job.Error);
            AssertSameImage(FractalKernel.Render(in p), buffer, p.Width, "started job");
        }

        [Test]
        public void ParallelJob_CancelInTheMiddleOfAPass_StopsEarly() {
            // The main cardioid at many iterations: seconds of work, so the job is in a later pass at the cancel.
            KernelParams p = Make(width: 600, height: 600, maxIters: 20000);
            int[] plan = { 8, 4, 2, 1 };
            ParallelRenderJob job = new ParallelRenderJob(p, null, 1, plan).Start();
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            while (job.PassesDone == 0 && !job.IsCompleted && w.ElapsedMilliseconds < 60000) {
                System.Threading.Thread.Sleep(0);
            }
            Assert.GreaterOrEqual(job.PassesDone, 1, "the first pass did not end");
            Assert.IsFalse(job.IsCompleted, "the job ended before the cancel; this test needs a slower render");
            int doneAtCancel = job.PixelsDone;
            job.Cancel();
            w.Restart();
            while (!job.IsCompleted && w.ElapsedMilliseconds < 60000) {
                System.Threading.Thread.Sleep(1);
            }
            Assert.IsTrue(job.IsCompleted, "job did not stop after Cancel()");
            Assert.IsTrue(job.IsCancelled);
            Assert.IsFalse(job.Succeeded);
            Assert.IsNull(job.Error);
            Assert.Less(job.PixelsDone, p.Width * p.Height);
            Assert.Less(job.PassesDone, plan.Length);
            // The cancellation is checked before every row, so each thread ends only the row it has in work.
            // The limit is in rows and not in seconds: the time depends on the other work of the machine.
            int threads = 4 * Environment.ProcessorCount + 8;
            Assert.LessOrEqual(job.PixelsDone - doneAtCancel, threads * p.Width, "pixels rendered after the cancel");
        }

        [Test]
        public void ParallelJob_CancelBeforeTheFirstPass_StopsEarly() {
            KernelParams p = Make(width: 600, height: 600, maxIters: 20000);
            ParallelRenderJob job = new ParallelRenderJob(p, null, 1, new[] { 8, 4, 2, 1 }).Start();
            job.Cancel();
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            while (!job.IsCompleted && w.ElapsedMilliseconds < 20000) {
                System.Threading.Thread.Sleep(1);
            }
            Assert.IsTrue(job.IsCompleted, "job did not stop after Cancel()");
            Assert.IsFalse(job.Succeeded);
            Assert.Less(job.PixelsDone, p.Width * p.Height);
        }

        // ------------------------------------------------------------ same fractal

        private static KernelParams Other(int width, int height, int maxIters, double threshold, int degree, int detail,
                                          FractalFamily family, FractalAlgorithm algorithm, bool julia, double cRe, double cIm,
                                          int colormap, bool smooth) {
            return KernelParams.FromView(width, height, 2.0, 2.0, -0.5, 0.0, maxIters, threshold, degree, detail,
                                         family, algorithm, julia, cRe, cIm, colormap, smooth);
        }

        [Test]
        public void SameFractalAs_IgnoresTheViewOnly() {
            KernelParams a = KernelParams.FromView(64, 64, 2.0, 2.0, -0.5, 0.0, 200, 2.0, 2, 5000,
                                                   FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false);
            Assert.IsTrue(a.SameFractalAs(in a));
            KernelParams moved = KernelParams.FromView(64, 64, 0.25, 0.25, 0.3, -0.7, 200, 2.0, 2, 5000,
                                                       FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false);
            Assert.IsTrue(a.SameFractalAs(in moved), "another view of the same fractal");
            Assert.IsTrue(moved.SameFractalAs(in a));

            KernelParams[] others = {
                Other(65, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 65, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 201, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 4.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 3, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 4000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Tricorn, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Henriksen, true, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0.1, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.11, 0.2, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.21, Colormaps.Sin, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Fire, false),
                Other(64, 64, 200, 2.0, 2, 5000, FractalFamily.Polynomial, FractalAlgorithm.Escape, true, 0.1, 0.2, Colormaps.Sin, true),
            };
            for (int k = 0; k < others.Length; k++) {
                Assert.IsFalse(a.SameFractalAs(in others[k]), "parameter set " + k + " is another fractal");
                Assert.IsFalse(others[k].SameFractalAs(in a), "parameter set " + k + " (other direction)");
            }
        }
    }
}
