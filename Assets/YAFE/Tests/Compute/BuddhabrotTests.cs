using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// Pure logic of the orbit images (Buddhabrot family): the seeded sampler, hit counting, importance sampling,
    /// tone mapping, the noise estimate and the desktop thread job. The last test writes the reference data of the
    /// JS port check (~/yafe-work/pages-check/buddhabrot-jslib-test.mjs).
    /// </summary>
    public class BuddhabrotTests {

        // ---- helpers ----

        /// <summary>The default CPU view (750 x 750, centre -0.5 + 0i, half size 2) at another size.</summary>
        private static KernelParams View(int width, int height, int iters = 100, double cx = -0.5, double cy = 0.0, double half = 2.0,
                                         FractalFamily family = FractalFamily.Polynomial, int degree = 2) {
            double ratio = (double)width / height;
            double hx = half, hy = half;
            if (ratio > 1.0) hx *= ratio; else hy /= ratio;
            return new KernelParams(width, height, -hx, -hy, 2.0 * hx, 2.0 * hy, cx, cy, iters, 2, degree, 3000,
                                    family, FractalAlgorithm.Escape, false, 0.0, 0.0, 0, false);
        }

        private static BuddhabrotParams Params(BuddhabrotMode mode, int width = 64, int height = 48, int iters = 100, uint seed = 7u,
                                               FractalFamily family = FractalFamily.Polynomial, int degree = 2) {
            KernelParams k = View(width, height, iters, family: family, degree: degree);
            return BuddhabrotParams.FromKernel(in k, mode, seed);
        }

        private static float[] Batch(in BuddhabrotParams p, BuddhabrotCellTable table, uint batch, int samples, out long hits,
                                     double[] cellCost = null, double[] cellHits = null) {
            var hist = new float[p.HistogramLength];
            var ox = new double[p.MaxIters];
            var oy = new double[p.MaxIters];
            hits = BuddhabrotKernel.RunBatch(in p, table, batch, samples, hist, ox, oy, cellCost, cellHits);
            return hist;
        }

        private static double Sum(float[] a) {
            double s = 0.0;
            foreach (float v in a) s += v;
            return s;
        }

        private static string OutDir() {
            string dir = Environment.GetEnvironmentVariable("YAFE_VERIFY_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.temporaryCachePath, "yafe-verify");
            dir = Path.Combine(dir, "buddhabrot");
            Directory.CreateDirectory(dir);
            return dir;
        }

        // ---- modes and parameters ----

        [Test]
        public void Modes_NamesRoundTrip_AndOtherNamesAreNone() {
            foreach (BuddhabrotMode m in new[] { BuddhabrotMode.Buddhabrot, BuddhabrotMode.AntiBuddhabrot, BuddhabrotMode.Nebulabrot }) {
                Assert.AreEqual(m, BuddhabrotModes.FromName(BuddhabrotModes.NameOf(m)));
            }
            Assert.AreEqual(BuddhabrotMode.None, BuddhabrotModes.FromName("Escape Algorithm"));
            Assert.AreEqual(BuddhabrotMode.None, BuddhabrotModes.FromName("Henriksen Algorithm"));
            Assert.AreEqual(BuddhabrotMode.None, BuddhabrotModes.FromName(null));
            Assert.AreEqual(BuddhabrotMode.None, BuddhabrotModes.FromName("buddhabrot"));
            // The orbit names are not escape-time algorithms: the Julia view and the kernel treat them as Escape.
            Assert.AreEqual(FractalAlgorithm.Escape, FractalKernel.AlgorithmFromName("Buddhabrot"));
            Assert.AreEqual(FractalAlgorithm.Escape, FractalKernel.AlgorithmFromName("Anti-Buddhabrot"));
            foreach (string name in BuddhabrotModes.Names) CollectionAssert.DoesNotContain(FractalKernel.AlgorithmNames, name);
        }

        [Test]
        public void Nebulabrot_Limits_ClassicRatiosWithABlueFloor_AndNeverIncrease() {
            // Classic 5000/500/50 where the bounds do not apply; blue at least 20 iterations and green at least the
            // geometric mean of red and blue below that (the default 100 iterations: 100/45/20).
            CollectionAssert.AreEqual(new[] { 5000, 500, 50 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 5000));
            CollectionAssert.AreEqual(new[] { 2000, 200, 20 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 2000));
            CollectionAssert.AreEqual(new[] { 1000, 141, 20 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 1000));
            CollectionAssert.AreEqual(new[] { 100, 45, 20 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 100));
            CollectionAssert.AreEqual(new[] { 50, 32, 20 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 50));
            CollectionAssert.AreEqual(new[] { 10, 10, 10 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 10));
            CollectionAssert.AreEqual(new[] { 3, 3, 3 }, BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, 3));
            CollectionAssert.AreEqual(new[] { 100 }, BuddhabrotModes.Limits(BuddhabrotMode.Buddhabrot, 100));
            for (int n = 1; n <= 20000; n += n < 200 ? 1 : 97) {
                int[] l = BuddhabrotModes.Limits(BuddhabrotMode.Nebulabrot, n);
                Assert.AreEqual(n, l[0]);
                Assert.IsTrue(l[1] <= l[0] && l[2] <= l[1] && l[2] >= Math.Min(n, BuddhabrotModes.MinNebulabrotLimit), "limits of " + n);
            }
            Assert.AreEqual(3, BuddhabrotModes.ChannelsOf(BuddhabrotMode.Nebulabrot));
            Assert.AreEqual(1, BuddhabrotModes.ChannelsOf(BuddhabrotMode.AntiBuddhabrot));
        }

        [Test]
        public void Params_UseThePixelMappingOfTheEscapeTimeRender() {
            KernelParams k = View(750, 500, 200, -0.7, 0.2, 1.3);
            BuddhabrotParams p = BuddhabrotParams.FromKernel(in k, BuddhabrotMode.Buddhabrot, 1u);
            Assert.AreEqual(750, p.Width);
            Assert.AreEqual(500, p.Height);
            Assert.AreEqual(200, p.MaxIters);
            Assert.AreEqual(4.0, p.Bailout2, 0.0);
            foreach (int px in new[] { 0, 1, 374, 749 }) {
                // The left edge of every pixel of the escape-time render maps to the same pixel here.
                double x = k.PixelX(px) + 0.25 / p.ScaleX;
                Assert.AreEqual(px, (int)((x - p.X0) * p.ScaleX), "column " + px);
            }
            foreach (int py in new[] { 0, 1, 250, 499 }) {
                double y = k.PixelY(py) + 0.25 / p.ScaleY;
                Assert.AreEqual(py, (int)((y - p.Y0) * p.ScaleY), "row " + py);
            }
            Assert.AreEqual(BuddhabrotParams.PackedLength, p.ToArray().Length);
            Assert.IsTrue(p.Mirror);
            Assert.IsTrue(p.SkipCardioid);
            Assert.AreEqual(0.0, p.DomainY);
            Assert.AreEqual(BuddhabrotParams.GridColumns, p.CellsX);
            Assert.AreEqual(64, p.CellsY);
        }

        [Test]
        public void Params_DomainAndSymmetry_PerModeAndFamily() {
            BuddhabrotParams anti = Params(BuddhabrotMode.AntiBuddhabrot);
            Assert.IsFalse(anti.SkipCardioid, "the Anti-Buddhabrot needs the cardioid");
            Assert.AreEqual(-2.0, anti.DomainX);
            Assert.AreEqual(2.5, anti.DomainWidth);
            BuddhabrotParams ship = Params(BuddhabrotMode.Buddhabrot, family: FractalFamily.BurningShip);
            Assert.IsFalse(ship.Mirror, "the Burning Ship is not symmetric");
            Assert.AreEqual(-2.0, ship.DomainY);
            BuddhabrotParams cubic = Params(BuddhabrotMode.Buddhabrot, degree: 3);
            Assert.IsFalse(cubic.SkipCardioid, "the cardioid test is for z^2 + c only");
            Assert.IsTrue(cubic.Mirror);
            Assert.IsTrue(Params(BuddhabrotMode.Buddhabrot, family: FractalFamily.Tricorn).Mirror);
            Assert.IsTrue(Params(BuddhabrotMode.Buddhabrot, family: FractalFamily.Celtic).Mirror);
        }

        // ---- random numbers ----

        [Test]
        public void Random_StreamsAreDeterministic_AndDifferPerBatch() {
            var a = BuddhabrotRandom.ForBatch(42u, 3u);
            var b = BuddhabrotRandom.ForBatch(42u, 3u);
            var c = BuddhabrotRandom.ForBatch(42u, 4u);
            var d = BuddhabrotRandom.ForBatch(43u, 3u);
            int sameC = 0, sameD = 0;
            for (int i = 0; i < 64; i++) {
                uint va = a.NextUInt();
                Assert.AreEqual(va, b.NextUInt());
                if (va == c.NextUInt()) sameC++;
                if (va == d.NextUInt()) sameD++;
            }
            Assert.Less(sameC, 2);
            Assert.Less(sameD, 2);
        }

        [Test]
        public void Random_KnownValues() {
            // Values from a separate Python implementation of the same generator (MurmurHash3 finaliser seeding,
            // xoshiro128**), computed when this test was written.
            Assert.AreEqual(0u, BuddhabrotRandom.Mix(0u));
            Assert.AreEqual(0x514E28B7u, BuddhabrotRandom.Mix(1u));
            Assert.AreEqual(0xE37CD1BCu, BuddhabrotRandom.Mix(0x12345678u));
            CollectionAssert.AreEqual(new[] { 0x73D0B521u, 0xF61B8D94u, 0x20D8E2ADu, 0xF84C48EFu }, First(1u, 0u));
            CollectionAssert.AreEqual(new[] { 0xE50DF01Bu, 0x5263A491u, 0x0DA5D5ECu, 0x870BBD9Fu }, First(42u, 7u));
        }

        private static uint[] First(uint seed, uint batch) {
            var rng = BuddhabrotRandom.ForBatch(seed, batch);
            var r = new uint[4];
            for (int i = 0; i < r.Length; i++) r[i] = rng.NextUInt();
            return r;
        }

        [Test]
        public void Random_DoublesAreUniformInZeroOne() {
            var rng = BuddhabrotRandom.ForBatch(9u, 1u);
            const int N = 200000;
            double sum = 0.0;
            int[] bins = new int[10];
            for (int i = 0; i < N; i++) {
                double v = rng.NextDouble();
                Assert.GreaterOrEqual(v, 0.0);
                Assert.Less(v, 1.0);
                sum += v;
                bins[(int)(v * 10)]++;
            }
            Assert.AreEqual(0.5, sum / N, 0.005);
            foreach (int b in bins) Assert.AreEqual(N / 10, b, N / 10 * 0.05);
        }

        // ---- kernel ----

        [Test]
        public void CardioidAndBulb_PointsInsideNeverEscape() {
            Assert.IsTrue(BuddhabrotKernel.InCardioidOrBulb(0.0, 0.0));
            Assert.IsTrue(BuddhabrotKernel.InCardioidOrBulb(-1.0, 0.0));
            Assert.IsTrue(BuddhabrotKernel.InCardioidOrBulb(0.2, 0.0));
            Assert.IsFalse(BuddhabrotKernel.InCardioidOrBulb(0.26, 0.0));
            Assert.IsFalse(BuddhabrotKernel.InCardioidOrBulb(-1.3, 0.0));
            Assert.IsFalse(BuddhabrotKernel.InCardioidOrBulb(-0.75, 0.2));
            var rng = BuddhabrotRandom.ForBatch(5u, 0u);
            int inside = 0;
            for (int i = 0; i < 20000; i++) {
                double x = -2.0 + 2.5 * rng.NextDouble(), y = -1.2 + 2.4 * rng.NextDouble();
                if (!BuddhabrotKernel.InCardioidOrBulb(x, y)) continue;
                inside++;
                double zx = 0.0, zy = 0.0;
                for (int n = 0; n < 5000; n++) {
                    double t = zx * zx - zy * zy + x;
                    zy = 2.0 * zx * zy + y;
                    zx = t;
                    // A plain check: an assert with its message in this loop costs minutes.
                    if (zx * zx + zy * zy >= 4.0) Assert.Fail("point (" + x + ", " + y + ") escapes after " + (n + 1) + " iterations");
                }
            }
            Assert.Greater(inside, 3000, "the test saw too few points inside");
        }

        [Test]
        public void Orbit_EscapingAndBoundedPoints() {
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, iters: 50);
            var ox = new double[p.MaxIters];
            var oy = new double[p.MaxIters];
            // c = 1: z1 = 1, z2 = 2 (|z|^2 = 4 reaches the bailout).
            Assert.AreEqual(1, BuddhabrotKernel.Orbit(in p, 1.0, 0.0, ox, oy, out int escape));
            Assert.AreEqual(2, escape);
            Assert.AreEqual(1.0, ox[0]);
            Assert.AreEqual(0.0, oy[0]);
            // c = -1: the cycle 0, -1, 0, -1, ... stays bounded; every point is stored.
            Assert.AreEqual(50, BuddhabrotKernel.Orbit(in p, -1.0, 0.0, ox, oy, out escape));
            Assert.AreEqual(0, escape);
            Assert.AreEqual(-1.0, ox[0]);
            Assert.AreEqual(0.0, ox[1]);
            // c = 0.5i: z1 = 0.5i, z2 = -0.25 + 0.5i, ...
            BuddhabrotKernel.Orbit(in p, 0.0, 0.5, ox, oy, out escape);
            Assert.AreEqual(0.0, ox[0]);
            Assert.AreEqual(0.5, oy[0]);
            Assert.AreEqual(-0.25, ox[1]);
            Assert.AreEqual(0.5, oy[1]);
        }

        [Test]
        public void Orbit_OtherFamilies_FollowFractalKernelStep() {
            foreach (FractalFamily family in new[] { FractalFamily.Polynomial, FractalFamily.BurningShip, FractalFamily.Tricorn, FractalFamily.Celtic }) {
                foreach (int degree in new[] { 2, 3, 5 }) {
                    BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, iters: 40, family: family, degree: degree);
                    var ox = new double[p.MaxIters];
                    var oy = new double[p.MaxIters];
                    double cx = -0.41, cy = 0.59;
                    int count = BuddhabrotKernel.Orbit(in p, cx, cy, ox, oy, out int escape);
                    double x = 0.0, y = 0.0;
                    int n = 0;
                    for (; n < p.MaxIters; n++) {
                        FractalKernel.Step(family, degree, ref x, ref y, cx, cy);
                        if (x * x + y * y >= p.Bailout2) break;
                        Assert.AreEqual(x, ox[n], 1e-12, family + " d=" + degree + " point " + n);
                        Assert.AreEqual(y, oy[n], 1e-12, family + " d=" + degree + " point " + n);
                    }
                    Assert.AreEqual(n, count, family + " d=" + degree);
                    Assert.AreEqual(n < p.MaxIters ? n + 1 : 0, escape, family + " d=" + degree);
                }
            }
        }

        [Test]
        public void ChannelsTaking_PerMode() {
            BuddhabrotParams b = Params(BuddhabrotMode.Buddhabrot);
            BuddhabrotParams a = Params(BuddhabrotMode.AntiBuddhabrot);
            BuddhabrotParams n = Params(BuddhabrotMode.Nebulabrot, iters: 100);   // limits 100, 45, 20
            Assert.AreEqual(1, BuddhabrotKernel.ChannelsTaking(in b, true, 37));
            Assert.AreEqual(0, BuddhabrotKernel.ChannelsTaking(in b, false, 0));
            Assert.AreEqual(0, BuddhabrotKernel.ChannelsTaking(in a, true, 37));
            Assert.AreEqual(1, BuddhabrotKernel.ChannelsTaking(in a, false, 0));
            Assert.AreEqual(3, BuddhabrotKernel.ChannelsTaking(in n, true, 5));
            Assert.AreEqual(3, BuddhabrotKernel.ChannelsTaking(in n, true, 20));
            Assert.AreEqual(2, BuddhabrotKernel.ChannelsTaking(in n, true, 21));
            Assert.AreEqual(2, BuddhabrotKernel.ChannelsTaking(in n, true, 45));
            Assert.AreEqual(1, BuddhabrotKernel.ChannelsTaking(in n, true, 46));
            Assert.AreEqual(1, BuddhabrotKernel.ChannelsTaking(in n, true, 100));
            Assert.AreEqual(0, BuddhabrotKernel.ChannelsTaking(in n, false, 0));
        }

        [Test]
        public void Plot_CountsPointsInTheView_AndTheirMirrorImages() {
            // 4 x 4 pixels over [-2, 2]^2 (view centre 0): pixel size 1.
            KernelParams k = new KernelParams(4, 4, -2.0, -2.0, 4.0, 4.0, 0.0, 0.0, 10, 2, 2, 3000,
                                              FractalFamily.Polynomial, FractalAlgorithm.Escape, false, 0.0, 0.0, 0, false);
            BuddhabrotParams p = BuddhabrotParams.FromKernel(in k, BuddhabrotMode.Buddhabrot, 1u);
            var hist = new float[p.HistogramLength];
            double[] ox = { 1.5, 0.5, -1.5, 3.0, 0.5 };
            double[] oy = { 0.5, 1.5, -0.5, 0.0, 2.5 };
            int hits = BuddhabrotKernel.Plot(in p, ox, oy, 1, 5, 1, 2f, hist);
            // Point 0 is before the first counted point. (0.5, 1.5) -> pixel (2, 3), mirror (0.5, -1.5) -> (2, 0);
            // (-1.5, -0.5) -> (0, 1), mirror -> (0, 2); (3, 0) is outside; (0.5, 2.5) is outside, its mirror too.
            Assert.AreEqual(4, hits);
            Assert.AreEqual(2f, hist[3 * 4 + 2]);
            Assert.AreEqual(2f, hist[0 * 4 + 2]);
            Assert.AreEqual(2f, hist[1 * 4 + 0]);
            Assert.AreEqual(2f, hist[2 * 4 + 0]);
            Assert.AreEqual(8.0, Sum(hist), 0.0);
            // From point 0: (1.5, 0.5) -> pixel (3, 2), mirror -> (3, 1).
            Assert.AreEqual(6, BuddhabrotKernel.Plot(in p, ox, oy, 0, 5, 1, 2f, hist));
            Assert.AreEqual(2f, hist[2 * 4 + 3]);
            Assert.AreEqual(2f, hist[1 * 4 + 3]);
        }

        [Test]
        public void RunBatch_CountsTheOrbitFromZ2_NotTheSamplePoint() {
            // z_1 = c is the sample point itself. Within 2 iterations, an escaping orbit stores only z_1, so the
            // Buddhabrot of 2 iterations counts nothing; within 1 iteration, a bounded orbit stores only z_1, so the
            // Anti-Buddhabrot of 1 iteration counts nothing. (Counting z_1 would give a flat disk of the escape radius.)
            BuddhabrotParams b2 = Params(BuddhabrotMode.Buddhabrot, iters: 2);
            float[] h = Batch(in b2, null, 5u, 20000, out long hits);
            Assert.AreEqual(0L, hits, "Buddhabrot, 2 iterations");
            Assert.AreEqual(0.0, Sum(h), 0.0);
            BuddhabrotParams a1 = Params(BuddhabrotMode.AntiBuddhabrot, iters: 1);
            h = Batch(in a1, null, 5u, 20000, out hits);
            Assert.AreEqual(0L, hits, "Anti-Buddhabrot, 1 iteration");
            Assert.AreEqual(0.0, Sum(h), 0.0);
            // Within 3 iterations, z_2 of the orbits that escape at step 3 counts. Every z_2 lies inside the escape
            // radius, so it and its mirror image are in this view: 2 hits per such sample (replayed stream).
            BuddhabrotParams b3 = Params(BuddhabrotMode.Buddhabrot, iters: 3);
            Batch(in b3, null, 5u, 20000, out hits);
            var ox = new double[b3.MaxIters];
            var oy = new double[b3.MaxIters];
            BuddhabrotRandom rng = BuddhabrotRandom.ForBatch(b3.Seed, 5u);
            long expected = 0;
            for (int s = 0; s < 20000; s++) {
                double u = rng.NextDouble(), v = rng.NextDouble();
                double cx = b3.DomainX + u * b3.DomainWidth, cy = b3.DomainY + v * b3.DomainHeight;
                BuddhabrotKernel.Orbit(in b3, cx, cy, ox, oy, out int escape);
                if (escape == 3) expected += 2;
            }
            Assert.Greater(expected, 0L);
            Assert.AreEqual(expected, hits, "Buddhabrot, 3 iterations");
        }

        [Test]
        public void RunBatch_IsDeterministic_AndCountsAgreeWithTheHistogram() {
            foreach (BuddhabrotMode mode in new[] { BuddhabrotMode.Buddhabrot, BuddhabrotMode.AntiBuddhabrot, BuddhabrotMode.Nebulabrot }) {
                BuddhabrotParams p = Params(mode);
                var cs = new double[p.Cells];
                var ch = new double[p.Cells];
                float[] h1 = Batch(in p, null, 11u, 3000, out long hits1, cs, ch);
                float[] h2 = Batch(in p, null, 11u, 3000, out long hits2);
                float[] h3 = Batch(in p, null, 12u, 3000, out long hits3);
                CollectionAssert.AreEqual(h1, h2, mode + ": same batch, same counts");
                Assert.AreEqual(hits1, hits2);
                CollectionAssert.AreNotEqual(h1, h3, mode + ": another batch, other samples");
                Assert.Greater(hits1, 0L, mode.ToString());
                double cellCost = 0.0, cellHits = 0.0;
                for (int i = 0; i < p.Cells; i++) { cellCost += cs[i]; cellHits += ch[i]; }
                // Every sample adds its work to one cell: at least SampleCost, at most SampleCost + iterations + points.
                Assert.GreaterOrEqual(cellCost, 3000.0 * BuddhabrotKernel.SampleCost, mode + ": work of the samples");
                Assert.LessOrEqual(cellCost, 3000.0 * (BuddhabrotKernel.SampleCost + 2 * p.MaxIters), mode + ": work of the samples");
                Assert.AreEqual(hits1, (long)cellHits, mode + ": the cells hold every hit");
                if (mode == BuddhabrotMode.Nebulabrot) {
                    // Red counts every escaping orbit, green and blue the short ones only.
                    double r = 0, g = 0, b = 0;
                    for (int i = 0; i < h1.Length; i += 3) { r += h1[i]; g += h1[i + 1]; b += h1[i + 2]; }
                    Assert.AreEqual(hits1, (long)r, mode + ": red channel");
                    Assert.LessOrEqual(g, r);
                    Assert.LessOrEqual(b, g);
                    Assert.Greater(b, 0.0);
                } else {
                    Assert.AreEqual(hits1, (long)Sum(h1), mode + ": weight 1 per hit without a table");
                }
            }
        }

        [Test]
        public void RunBatch_MirroredImage_IsSymmetric() {
            // The default view is symmetric about the real axis: with the mirror, row r and row H-1-r get the same
            // counts in the same order.
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, 60, 40);
            float[] h = Batch(in p, null, 3u, 20000, out long hits);
            Assert.Greater(hits, 1000);
            for (int y = 0; y < p.Height / 2; y++) {
                for (int x = 0; x < p.Width; x++) {
                    Assert.AreEqual(h[y * p.Width + x], h[(p.Height - 1 - y) * p.Width + x], "pixel " + x + "," + y);
                }
            }
        }

        [Test]
        public void RunBatch_SkipsTheCardioid_AndTheAntiBuddhabrotFillsIt() {
            // A view inside the main cardioid: escaping orbits rarely pass there, bounded orbits stay there.
            KernelParams k = View(32, 32, 200, -0.1, 0.0, 0.15);
            BuddhabrotParams bp = BuddhabrotParams.FromKernel(in k, BuddhabrotMode.Buddhabrot, 1u);
            BuddhabrotParams ap = BuddhabrotParams.FromKernel(in k, BuddhabrotMode.AntiBuddhabrot, 1u);
            Batch(in bp, null, 1u, 20000, out long buddha);
            Batch(in ap, null, 1u, 20000, out long anti);
            Assert.Greater(anti, 20 * Math.Max(1L, buddha), "anti " + anti + ", buddha " + buddha);
        }

        // ---- importance sampling ----

        [Test]
        public void CellTable_ProbabilitiesFollowTheWeights_AndWeightsUndoThem() {
            double[] w = { 1.0, 2.0, 3.0, 4.0, 0.5, 0.25, 8.0, 1.25 };
            var t = BuddhabrotCellTable.FromWeights(w, 3);
            Assert.AreEqual(3, t.Version);
            double sum = 0.0;
            foreach (double v in w) sum += v;
            double[] prob = t.Probabilities();
            for (int i = 0; i < w.Length; i++) {
                Assert.AreEqual(w[i] / sum, prob[i], 1e-6, "probability of cell " + i);
                // Unbiased: probability * weight = 1 / cells for every cell.
                Assert.AreEqual(1.0 / w.Length, prob[i] * t.Weight[i], 1e-6, "weight of cell " + i);
            }
            // Drawn frequencies.
            var rng = BuddhabrotRandom.ForBatch(1u, 2u);
            var counts = new int[w.Length];
            const int N = 400000;
            for (int s = 0; s < N; s++) counts[t.Sample(ref rng)]++;
            for (int i = 0; i < w.Length; i++) {
                double expected = N * w[i] / sum;
                Assert.AreEqual(expected, counts[i], 5.0 * Math.Sqrt(expected) + 1.0, "draws of cell " + i);
            }
        }

        [Test]
        public void CellTable_FromStats_KeepsAChanceForEveryCell_AndFavoursNoCell() {
            // 800 samples of work 10 in four cells; hits per unit of work 0, 0, 0.5 and 2 (mean 0.625).
            var cost = new double[] { 2000, 2000, 2000, 2000, 0 };
            var hits = new double[] { 0, 0, 1000, 4000, 0 };
            var t = BuddhabrotCellTable.FromStats(cost, hits, 800, 1, 0.1, 4.0);
            double[] prob = t.Probabilities();
            // Full density from half the mean rate (0.3125): cells 2 and 3 alike, however many hits; cell 4 has no
            // samples and counts as the mean (prior); cells 0 and 1 have no hits and keep the floor (0.1).
            Assert.AreEqual(prob[3], prob[2], 1e-6, "no cell gets more than the full density");
            Assert.AreEqual(prob[3], prob[4], 1e-6, "a cell without samples counts as the mean");
            Assert.AreEqual(0.1, prob[0] / prob[3], 1e-4, "a cell without hits keeps the floor");
            Assert.AreEqual(prob[0], prob[1], 1e-6);
            Assert.AreEqual(0.3125, prob[3], 1e-6);
            for (int i = 0; i < prob.Length; i++) Assert.Greater(prob[i], 0.0, "cell " + i);
            // Between the floor and the full density: in proportion to the rate.
            var t2 = BuddhabrotCellTable.FromStats(new double[] { 1e6, 1e6 }, new double[] { 1e5, 1e6 }, 1e5, 1, 0.1, 0.0);
            double[] p2 = t2.Probabilities();
            // mean rate 0.55, full from 0.275: cell 0 (0.1) gets 0.1 / 0.275 of the full density.
            Assert.AreEqual(0.1 / 0.275, p2[0] / p2[1], 1e-4);
            Assert.IsNull(BuddhabrotCellTable.FromStats(cost, new double[5], 800, 2), "no hits: no table");
            Assert.IsNull(BuddhabrotCellTable.FromStats(cost, hits, 0, 2), "no samples: no table");
            Assert.Throws<ArgumentException>(() => BuddhabrotCellTable.FromStats(new double[3], new double[4], 1, 1));
        }

        [Test]
        public void ImportanceSampling_EstimatesTheSameDensity_WithLessWork() {
            // Weighted counts with a table estimate the uniform counts: totals and coarse regions agree.
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, 48, 48, 200);
            var cs = new double[p.Cells];
            var ch = new double[p.Cells];
            double uniform = 0.0;
            long uniformHits = 0;
            var uniformHist = new float[p.HistogramLength];
            for (uint b = 0; b < 20; b++) {
                float[] h = Batch(in p, null, b, 10000, out long hits, cs, ch);
                uniformHits += hits;
                for (int i = 0; i < h.Length; i++) uniformHist[i] += h[i];
            }
            uniform = Sum(uniformHist);
            double uniformCost = 0.0;
            foreach (double c in cs) uniformCost += c;
            BuddhabrotCellTable table = BuddhabrotCellTable.FromStats(cs, ch, 200000, 1);
            Assert.IsNotNull(table);
            var tableHist = new float[p.HistogramLength];
            var tcs = new double[p.Cells];
            var tch = new double[p.Cells];
            long tableHits = 0;
            for (uint b = 100; b < 120; b++) {
                float[] h = Batch(in p, table, b, 10000, out long hits, tcs, tch);
                tableHits += hits;
                for (int i = 0; i < h.Length; i++) tableHist[i] += h[i];
            }
            double tableCost = 0.0;
            foreach (double c in tcs) tableCost += c;
            double weighted = Sum(tableHist);
            Assert.AreEqual(1.0, weighted / uniform, 0.05, "total of the weighted counts / uniform counts");
            // The table takes samples away from cells without orbit points in the view (outside the disk |c| < 2, inside
            // the set): more orbit points per unit of work.
            double gain = (tableHits / tableCost) / (uniformHits / uniformCost);
            Debug.Log("[YAFE-TEST] importance table: " + gain.ToString("F2", CultureInfo.InvariantCulture) + "x the orbit points per unit of work");
            Assert.Greater(gain, 1.15, "orbit points per unit of work with the table / uniform");
            // Four quadrants agree as well.
            for (int q = 0; q < 4; q++) {
                double u = 0.0, w = 0.0;
                for (int y = (q / 2) * 24; y < (q / 2) * 24 + 24; y++) {
                    for (int x = (q % 2) * 24; x < (q % 2) * 24 + 24; x++) {
                        u += uniformHist[y * 48 + x];
                        w += tableHist[y * 48 + x];
                    }
                }
                Assert.AreEqual(1.0, w / u, 0.1, "quadrant " + q);
            }
        }

        // ---- tone mapping and noise ----

        [Test]
        public void Reference_IsTheQuantileOfTheNonzeroCounts() {
            var a = new float[2000];
            for (int i = 0; i < 1000; i++) a[i] = i + 1;   // 1 .. 1000, then zeros
            double r = BuddhabrotToneMap.Reference(a, null, 1, 0, 0.995);
            Assert.AreEqual(995.0, r, 995.0 * 0.01);
            var b = new float[2000];
            Assert.AreEqual(0.0, BuddhabrotToneMap.Reference(b, null, 1, 0, 0.995));
            // a + b with b = a: twice the level.
            Assert.AreEqual(2.0 * r, BuddhabrotToneMap.Reference(a, a, 1, 0, 0.995), 1e-9);
            // One very bright point does not set the level.
            a[1500] = 1e7f;
            Assert.AreEqual(995.0, BuddhabrotToneMap.Reference(a, null, 1, 0, 0.995), 995.0 * 0.05);
        }

        [Test]
        public void ToneCurve_ExposureAndGamma() {
            byte[] lut2 = BuddhabrotToneMap.BuildLut(2f);
            Assert.AreEqual(0, lut2[0]);
            Assert.AreEqual(255, lut2[BuddhabrotToneMap.LutSize - 1]);
            for (int k = 1; k < lut2.Length; k++) Assert.GreaterOrEqual(lut2[k], lut2[k - 1]);
            Assert.AreEqual(0, BuddhabrotToneMap.Map(0.0, lut2));
            Assert.AreEqual(255, BuddhabrotToneMap.Map(1.0, lut2));
            Assert.AreEqual(255, BuddhabrotToneMap.Map(7.0, lut2));
            Assert.AreEqual(128, BuddhabrotToneMap.Map(0.25, lut2), 1);    // sqrt(0.25) = 0.5
            Assert.AreEqual(64, BuddhabrotToneMap.Map(0.25, BuddhabrotToneMap.BuildLut(1f)), 1);
            // One stop more exposure doubles the scaled count.
            double[] s0 = BuddhabrotToneMap.Scales(new[] { 100.0 }, 0f);
            double[] s1 = BuddhabrotToneMap.Scales(new[] { 100.0 }, 1f);
            Assert.AreEqual(2.0 * s0[0], s1[0], 1e-12);
            Assert.AreEqual(0.0, BuddhabrotToneMap.Scales(new[] { 0.0 }, 0f)[0]);
            var tone = new BuddhabrotTone(99f, float.NaN);
            Assert.AreEqual(BuddhabrotTone.MaxExposure, tone.Exposure);
            Assert.AreEqual(BuddhabrotTone.DefaultGamma, tone.Gamma);
        }

        [Test]
        public void Noise_FallsAsOneOverTheSquareRootOfTheSamples() {
            var rng = new System.Random(17);
            double[] lambda = new double[4000];
            for (int i = 0; i < lambda.Length; i++) lambda[i] = 5.0 + 40.0 * Math.Pow(rng.NextDouble(), 3.0);
            double Noise(double scale) {
                var a = new float[lambda.Length];
                var b = new float[lambda.Length];
                for (int i = 0; i < lambda.Length; i++) {
                    a[i] = Poisson(rng, lambda[i] * scale);
                    b[i] = Poisson(rng, lambda[i] * scale);
                }
                return BuddhabrotToneMap.Noise(a, b, (long)(1000 * scale), (long)(1000 * scale), 1, 1);
            }
            double n1 = Noise(1.0), n4 = Noise(4.0), n16 = Noise(16.0);
            Assert.AreEqual(2.0, n1 / n4, 0.2, "noise " + n1 + " -> " + n4);
            Assert.AreEqual(2.0, n4 / n16, 0.2, "noise " + n4 + " -> " + n16);
            // Equal halves: no noise. An empty half: unknown.
            var c = new float[] { 1, 2, 3, 4 };
            Assert.AreEqual(0.0, BuddhabrotToneMap.Noise(c, c, 10, 10, 1, 1));
            Assert.AreEqual(double.PositiveInfinity, BuddhabrotToneMap.Noise(c, c, 10, 0, 1, 1));
        }

        private static float Poisson(System.Random rng, double mean) {
            if (mean > 30.0) {
                // Normal approximation.
                double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
                double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                return (float)Math.Max(0.0, Math.Round(mean + Math.Sqrt(mean) * z));
            }
            double l = Math.Exp(-mean), p = 1.0;
            int k = 0;
            do { k++; p *= rng.NextDouble(); } while (p > l);
            return k - 1;
        }

        [Test]
        public void Image_ToneChangesThePixels_NotTheCounts() {
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot);
            var image = new BuddhabrotImage(in p);
            var ox = new double[p.MaxIters];
            var oy = new double[p.MaxIters];
            for (uint b = 0; b < 8; b++) image.RunBatch(null, b, 4000, ox, oy);
            Assert.AreEqual(16000, image.SamplesA);
            Assert.AreEqual(16000, image.SamplesB);
            image.Update(BuddhabrotTone.Default);
            Assert.Greater(image.References[0], 0.0);
            Assert.IsFalse(double.IsInfinity(image.Noise));
            float[] countsA = (float[])image.A.Clone(), countsB = (float[])image.B.Clone();
            Color32[] before = (Color32[])image.Pixels.Clone();
            int version = image.Version;
            image.ToneMap(new BuddhabrotTone(1.5f, 2f));
            CollectionAssert.AreEqual(countsA, image.A, "exposure changed the counts");
            CollectionAssert.AreEqual(countsB, image.B, "exposure changed the counts");
            Assert.AreNotEqual(version, image.Version);
            long brighter = 0, darker = 0;
            for (int i = 0; i < before.Length; i++) {
                if (image.Pixels[i].r > before[i].r) brighter++;
                if (image.Pixels[i].r < before[i].r) darker++;
            }
            Assert.Greater(brighter, 0);
            Assert.AreEqual(0, darker, "more exposure darkened pixels");
            image.ToneMap(new BuddhabrotTone(0f, 3f));
            long gammaBrighter = 0;
            for (int i = 0; i < before.Length; i++) if (image.Pixels[i].r > before[i].r) gammaBrighter++;
            Assert.Greater(gammaBrighter, 0, "a higher gamma brightens the faint pixels");
            // Same sizes: the arrays are reused and cleared; another size: no.
            BuddhabrotParams q = Params(BuddhabrotMode.Buddhabrot, seed: 99u);
            Assert.IsTrue(image.TryReset(in q));
            Assert.AreEqual(0, image.Samples);
            Assert.AreEqual(0.0, Sum(image.A));
            Assert.AreEqual(99u, image.Params.Seed);
            Assert.IsFalse(image.TryReset(Params(BuddhabrotMode.Nebulabrot)));
            Assert.IsFalse(image.TryReset(Params(BuddhabrotMode.Buddhabrot, 32, 32)));
        }

        [Test]
        public void Image_Nebulabrot_IsColoured() {
            BuddhabrotParams p = Params(BuddhabrotMode.Nebulabrot, 64, 48, 200);
            var image = new BuddhabrotImage(in p);
            var ox = new double[p.MaxIters];
            var oy = new double[p.MaxIters];
            for (uint b = 0; b < 8; b++) image.RunBatch(null, b, 5000, ox, oy);
            image.Update(BuddhabrotTone.Default);
            Assert.AreEqual(3, image.References.Length);
            foreach (double r in image.References) Assert.Greater(r, 0.0);
            int coloured = 0;
            foreach (Color32 c in image.Pixels) if (c.r != c.g || c.g != c.b) coloured++;
            Assert.Greater(coloured, image.Pixels.Length / 20);
        }

        [Test]
        public void Image_ToneMapRgb24_GivesThePixelsOfToneMap() {
            // The export writes RGB24 (3 bytes per pixel, row 0 at the bottom) from an image without Pixels.
            foreach (BuddhabrotMode mode in new[] { BuddhabrotMode.Buddhabrot, BuddhabrotMode.Nebulabrot }) {
                BuddhabrotParams p = Params(mode, 64, 48, 200);
                var shown = new BuddhabrotImage(in p);
                var export = new BuddhabrotImage(in p, false);
                Assert.IsNull(export.Pixels);
                var ox = new double[p.MaxIters];
                var oy = new double[p.MaxIters];
                for (uint b = 0; b < 6; b++) {
                    shown.RunBatch(null, b, 3000, ox, oy);
                    export.RunBatch(null, b, 3000, ox, oy);
                }
                var tone = new BuddhabrotTone(0.5f, 0.75f);
                shown.Update(tone);
                export.UpdateReferences();
                var rgb = new byte[3 * p.Pixels];
                export.ToneMapRgb24(tone, rgb);
                int lit = 0;
                for (int i = 0; i < p.Pixels; i++) {
                    Color32 c = shown.Pixels[i];
                    if (rgb[3 * i] != c.r || rgb[3 * i + 1] != c.g || rgb[3 * i + 2] != c.b) {
                        Assert.Fail(mode + ": pixel " + i + " is " + rgb[3 * i] + "," + rgb[3 * i + 1] + "," + rgb[3 * i + 2] + ", ToneMap gives " + c);
                    }
                    if (c.r > 0) lit++;
                }
                Assert.Greater(lit, p.Pixels / 10, mode + ": the image has counts");
                Assert.Throws<InvalidOperationException>(() => export.ToneMap(tone));
                Assert.IsTrue(export.TryReset(Params(mode, 64, 48, 200, 3u)), "an image without Pixels resets");
                Assert.Throws<ArgumentException>(() => export.ToneMapRgb24(tone, new byte[3 * p.Pixels - 1]));
            }
        }

        // ---- desktop threads ----

        // The sampler threads have a low priority: on a busy machine they can wait for seconds for a core (local issue
        // 56). The tests of the job wait for a state and count batches; this time only ends a test that hangs.
        const double HangSeconds = 120.0;

        static void WaitFor(Func<bool> done, string what) {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!done()) {
                if (watch.Elapsed.TotalSeconds > HangSeconds) Assert.Fail(what + " (waited " + HangSeconds + " s)");
                Thread.Sleep(1);
            }
        }

        // Waits until both halves have samples, and the job at least so many.
        static void WaitForSamples(BuddhabrotJob job, BuddhabrotImage image, long samples) {
            WaitFor(() => {
                Assert.IsNull(job.Error);
                if (job.Samples < samples) return false;
                job.Collect(image);
                return image.SamplesA > 0 && image.SamplesB > 0;
            }, "the job did not count " + samples + " samples in both halves");
        }

        // The time of a cancel is the time of the batches in progress. The size of a batch follows the time of the batch
        // before it, so the batches of a slow machine get smaller.
        [Test]
        public void Job_BatchSizeFollowsTheTimeOfABatch() {
            const double target = BuddhabrotJob.TargetBatchMs;
            const int min = BuddhabrotJob.MinBatch, max = BuddhabrotJob.MaxBatch;
            Assert.LessOrEqual(target, 10.0, "a cancel must not take long");
            Assert.AreEqual(256, BuddhabrotJob.NextBatchSamples(128, target * 0.4), "a short batch doubles");
            Assert.AreEqual(128, BuddhabrotJob.NextBatchSamples(128, target), "a batch of the right time stays");
            Assert.AreEqual(100, BuddhabrotJob.NextBatchSamples(1000, target * 10.0), "a long batch shrinks at once to the target");
            Assert.AreEqual(max, BuddhabrotJob.NextBatchSamples(max, 0.0), "largest batch");
            Assert.AreEqual(max, BuddhabrotJob.NextBatchSamples(max - 1, 0.0), "largest batch");
            Assert.AreEqual(min, BuddhabrotJob.NextBatchSamples(min, 1000.0), "smallest batch");
            Assert.AreEqual(min, BuddhabrotJob.NextBatchSamples(1000, 1e6), "smallest batch");
            Assert.AreEqual(1000, BuddhabrotJob.BatchSamplesAfterTable(16000), "a new table starts with small batches");
            Assert.AreEqual(min, BuddhabrotJob.BatchSamplesAfterTable(min));
        }

        [Test]
        public void Job_AccumulatesInBothHalves_AndCancelStopsEveryThread() {
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, 96, 64, 200);
            WaitFor(() => BuddhabrotJob.LiveThreads == 0, "threads of another test still run");
            var job = new BuddhabrotJob(in p, 3);
            Assert.AreEqual(3, job.ThreadCount);
            // Each thread writes only its own list, and the test reads them after the end of the threads.
            var ended = new[] { new List<(int samples, double ms, bool newTable)>(), new List<(int samples, double ms, bool newTable)>(), new List<(int samples, double ms, bool newTable)>() };
            job.BatchEnded = (thread, samples, ms, newTable) => ended[thread].Add((samples, ms, newTable));
            job.Start();
            try {
                CheckTheJob(job, p);
            } finally {
                job.Cancel();
            }
            int batches = 0, tables = 0;
            foreach (var thread in ended) {
                for (int i = 0; i < thread.Count; i++) {
                    batches++;
                    if (thread[i].newTable) tables++;
                    if (i == 0) continue;
                    int size = BuddhabrotJob.NextBatchSamples(thread[i - 1].samples, thread[i - 1].ms);
                    if (thread[i].newTable) size = BuddhabrotJob.BatchSamplesAfterTable(size);
                    Assert.AreEqual(size, thread[i].samples, "the size of batch " + i + " follows the time of the batch before it");
                }
            }
            Assert.AreEqual(job.BatchesStarted, batches, "each batch that started has ended");
            Assert.Greater(tables, 0, "batches with a new table");
        }

        static void CheckTheJob(BuddhabrotJob job, BuddhabrotParams p) {
            // Threads 0 and 2 fill half A, thread 1 fills half B.
            var image = new BuddhabrotImage(in p);
            WaitForSamples(job, image, 50000);
            long samplesAfter = job.Samples;
            Assert.Greater(Sum(image.A), 0.0);
            Assert.Greater(Sum(image.B), 0.0);
            // Collect reads the sample numbers first: the statistics hold those samples at least. At most they hold the
            // samples of the batches that ended before the end of Collect and the batch that every thread is working on.
            double cost = 0.0;
            foreach (double c in image.CellCost) cost += c;
            int perSampleMax = BuddhabrotKernel.SampleCost + 2 * p.MaxIters;
            Assert.GreaterOrEqual(cost, (double)BuddhabrotKernel.SampleCost * image.Samples, "cell statistics");
            Assert.LessOrEqual(cost, (double)perSampleMax * (samplesAfter + 3 * BuddhabrotJob.MaxBatch), "cell statistics");
            // An importance table on the fly.
            var table = BuddhabrotCellTable.FromStats(image.CellCost, image.CellHits, image.Samples, 1);
            job.SetTable(table);
            Assert.AreSame(table, job.Table);
            // The batches that start from here on use the table.
            int batches = job.BatchesStarted;
            WaitFor(() => {
                Assert.IsNull(job.Error);
                return job.BatchesStarted >= batches + 2 * job.ThreadCount;
            }, "no batch with the table");
            Assert.IsFalse(job.IsCompleted);
            // Each thread ends its batch, and starts one more at most: it can be between the check and the start.
            job.Cancel();
            int atCancel = job.BatchesStarted;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            WaitFor(() => job.IsCompleted, "threads still run after the cancel");
            int more = job.BatchesStarted - atCancel;
            Debug.Log("[YAFE-TEST] Buddhabrot job: cancel took " + watch.ElapsedMilliseconds + " ms and " + more + " more batches");
            Assert.LessOrEqual(more, job.ThreadCount, "batches that started after the cancel");
            Assert.IsNull(job.Error);
            Assert.AreEqual(0, BuddhabrotJob.LiveThreads);
            Assert.Throws<ArgumentException>(() => job.SetTable(BuddhabrotCellTable.FromWeights(new[] { 1.0, 2.0 }, 1)));
        }

        [Test]
        public void Job_Unpooled_KeepsItsExactTotalsAfterTheEnd() {
            // An export cancels its job, waits for the threads and collects once more: whole batches only, nothing
            // written during the copy, so every count has its mirror image.
            BuddhabrotParams p = Params(BuddhabrotMode.Buddhabrot, 96, 64, 200);
            var job = new BuddhabrotJob(in p, 2, false).Start();
            var image = new BuddhabrotImage(in p);
            try {
                WaitForSamples(job, image, 50000);
            } finally {
                job.Cancel();
            }
            WaitFor(() => job.IsCompleted, "threads still run after the cancel");
            Assert.IsNull(job.Error);
            job.Collect(image);
            Assert.AreEqual(job.Samples, image.Samples, "the totals of every finished batch");
            Assert.Greater(Sum(image.A), 0.0);
            Assert.Greater(Sum(image.B), 0.0);
            var again = new BuddhabrotImage(in p);
            job.Collect(again);
            CollectionAssert.AreEqual(image.A, again.A, "no thread writes after the end");
            CollectionAssert.AreEqual(image.B, again.B);
            Assert.IsTrue(p.Mirror);
            for (int y = 0; y < p.Height; y++) {
                for (int x = 0; x < p.Width; x++) {
                    int i = y * p.Width + x, m = (p.Height - 1 - y) * p.Width + x;
                    Assert.AreEqual(image.A[i], image.A[m], "half A at " + x + "," + y);
                    Assert.AreEqual(image.B[i], image.B[m], "half B at " + x + "," + y);
                }
            }
        }

        // ---- reference data of the JS port check ----

        // Writes js-parity.json: random numbers and full histograms of small batches for every mode, a family without
        // the mirror and a batch with an importance table. ~/yafe-work/pages-check/buddhabrot-jslib-test.mjs runs the
        // worker code of YAFEBuddhabrotWorkers.jslib on the same input and compares every count.
        [Test]
        public void WritesTheReferenceDataOfTheJsPortCheck() {
            var sb = new StringBuilder();
            sb.Append("{\n\"rng\": [");
            uint[][] streams = { new[] { 1u, 0u }, new[] { 42u, 7u }, new[] { 0xFFFFFFFFu, 0xFFFFFFFEu } };
            for (int s = 0; s < streams.Length; s++) {
                var rng = BuddhabrotRandom.ForBatch(streams[s][0], streams[s][1]);
                sb.Append(s > 0 ? ",\n" : "\n").Append("{\"seed\": ").Append(streams[s][0]).Append(", \"batch\": ").Append(streams[s][1]).Append(", \"values\": [");
                for (int i = 0; i < 8; i++) sb.Append(i > 0 ? ", " : "").Append(rng.NextUInt());
                sb.Append("], \"double\": ").Append(R(BuddhabrotRandom.ForBatch(streams[s][0], streams[s][1]).NextDouble())).Append("}");
            }
            sb.Append("],\n\"cases\": [");
            var cases = new List<KeyValuePair<string, BuddhabrotParams>> {
                new KeyValuePair<string, BuddhabrotParams>("buddhabrot", Params(BuddhabrotMode.Buddhabrot, 40, 30, 120, 3u)),
                new KeyValuePair<string, BuddhabrotParams>("anti", Params(BuddhabrotMode.AntiBuddhabrot, 40, 30, 120, 4u)),
                new KeyValuePair<string, BuddhabrotParams>("nebulabrot", Params(BuddhabrotMode.Nebulabrot, 40, 30, 120, 5u)),
                new KeyValuePair<string, BuddhabrotParams>("burningship-d3", Params(BuddhabrotMode.Buddhabrot, 40, 30, 60, 6u, FractalFamily.BurningShip, 3)),
                new KeyValuePair<string, BuddhabrotParams>("celtic", Params(BuddhabrotMode.Buddhabrot, 40, 30, 60, 8u, FractalFamily.Celtic)),
                new KeyValuePair<string, BuddhabrotParams>("tricorn-d4", Params(BuddhabrotMode.Buddhabrot, 40, 30, 60, 9u, FractalFamily.Tricorn, 4)),
            };
            for (int c = 0; c < cases.Count; c++) {
                BuddhabrotParams p = cases[c].Value;
                AppendCase(sb, c > 0, cases[c].Key, p, null, 5u, 1500);
            }
            // With an importance table from the statistics of a first batch.
            BuddhabrotParams tp = Params(BuddhabrotMode.Buddhabrot, 40, 30, 120, 10u);
            var cs = new double[tp.Cells];
            var ch = new double[tp.Cells];
            Batch(in tp, null, 0u, 4000, out _, cs, ch);
            AppendCase(sb, true, "table", tp, BuddhabrotCellTable.FromStats(cs, ch, 4000, 1), 9u, 1500);
            sb.Append("\n]\n}\n");
            string path = Path.Combine(OutDir(), "js-parity.json");
            File.WriteAllText(path, sb.ToString());
            Debug.Log("[YAFE-TEST] Buddhabrot JS parity reference: " + path);
            Assert.IsTrue(File.Exists(path));
        }

        private static void AppendCase(StringBuilder sb, bool comma, string name, BuddhabrotParams p, BuddhabrotCellTable table, uint batch, int samples) {
            var cs = new double[p.Cells];
            var ch = new double[p.Cells];
            float[] hist = Batch(in p, table, batch, samples, out long hits, cs, ch);
            sb.Append(comma ? ",\n" : "\n").Append("{\"name\": \"").Append(name).Append("\", \"batch\": ").Append(batch)
              .Append(", \"samples\": ").Append(samples).Append(", \"hits\": ").Append(hits).Append(",\n \"packed\": [");
            double[] packed = p.ToArray();
            for (int i = 0; i < packed.Length; i++) sb.Append(i > 0 ? ", " : "").Append(R(packed[i]));
            sb.Append("],\n \"hist\": [");
            for (int i = 0; i < hist.Length; i++) sb.Append(i > 0 ? "," : "").Append(hist[i].ToString("R", CultureInfo.InvariantCulture));
            sb.Append("],\n \"cellCost\": [");
            AppendNonzero(sb, cs);
            sb.Append("],\n \"cellHits\": [");
            AppendNonzero(sb, ch);
            sb.Append("]");
            if (table != null) {
                sb.Append(",\n \"table\": {\"cells\": ").Append(table.Cells).Append(", \"prob\": [");
                for (int i = 0; i < table.Cells; i++) sb.Append(i > 0 ? "," : "").Append(table.Prob[i].ToString("R", CultureInfo.InvariantCulture));
                sb.Append("], \"alias\": [");
                for (int i = 0; i < table.Cells; i++) sb.Append(i > 0 ? "," : "").Append(table.Alias[i]);
                sb.Append("], \"weight\": [");
                for (int i = 0; i < table.Cells; i++) sb.Append(i > 0 ? "," : "").Append(table.Weight[i].ToString("R", CultureInfo.InvariantCulture));
                sb.Append("]}");
            }
            sb.Append("}");
        }

        // Sparse list [index, value, index, value, ...] of the nonzero entries.
        private static void AppendNonzero(StringBuilder sb, double[] a) {
            bool first = true;
            for (int i = 0; i < a.Length; i++) {
                if (a[i] == 0.0) continue;
                sb.Append(first ? "" : ",").Append(i).Append(',').Append(R(a[i]));
                first = false;
            }
        }

        private static string R(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
    }
}
