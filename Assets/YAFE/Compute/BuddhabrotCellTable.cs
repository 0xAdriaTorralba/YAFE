using System;
using System.Collections.Generic;

namespace YAFE.Compute {

    /// <summary>
    /// Importance sampling for the orbit sampler. The sample domain is a grid of cells; a cell is chosen with the
    /// probability of the table (alias method, one random number), and the point is uniform inside the cell. Every
    /// count of such a sample is multiplied by <see cref="Weight"/> = (1 / Cells) / P(cell), so the histogram
    /// estimates the same density as uniform sampling. The weights are computed from the probabilities that the float
    /// table really gives, so the estimate stays unbiased. The JS port (YAFEBuddhabrotWorkers.jslib) samples from the
    /// same three arrays. <see cref="FromStats"/> takes samples away from cells that put few orbit points into the
    /// view for their work (orbits that miss a zoomed view, bounded orbits of the Buddhabrot) and never favours a
    /// cell over the uniform density.
    /// </summary>
    public sealed class BuddhabrotCellTable {

        public readonly int Cells;
        /// <summary>Alias method: probability of keeping column i (else the cell is Alias[i]).</summary>
        public readonly float[] Prob;
        public readonly int[] Alias;
        /// <summary>Factor of every count of a sample from cell i.</summary>
        public readonly float[] Weight;
        /// <summary>Changes with every table of a job (the Web Workers cache the table by version).</summary>
        public readonly int Version;

        /// <summary>Default lower limit of the density of a cell, as a fraction of the full (uniform) density.</summary>
        public const double DefaultFloor = 0.1;
        /// <summary>Default prior: a cell counts as this many mean samples with the mean hits per unit of work.</summary>
        public const double DefaultPrior = 4.0;
        /// <summary>A cell with at least this fraction of the mean hits per unit of work keeps the full density.</summary>
        public const double FullDensityShare = 0.5;

        private BuddhabrotCellTable(int cells, int version) {
            Cells = cells;
            Prob = new float[cells];
            Alias = new int[cells];
            Weight = new float[cells];
            Version = version;
        }

        /// <summary>Table for positive relative cell weights (Vose's alias method).</summary>
        public static BuddhabrotCellTable FromWeights(double[] weights, int version) {
            if (weights == null || weights.Length == 0) throw new ArgumentException("No cells.", nameof(weights));
            int n = weights.Length;
            double sum = 0.0;
            for (int i = 0; i < n; i++) {
                if (!(weights[i] > 0.0) || double.IsInfinity(weights[i])) throw new ArgumentException("Cell weights must be positive and finite.", nameof(weights));
                sum += weights[i];
            }
            var t = new BuddhabrotCellTable(n, version);
            var scaled = new double[n];
            var small = new Stack<int>();
            var large = new Stack<int>();
            for (int i = 0; i < n; i++) {
                scaled[i] = weights[i] * n / sum;
                if (scaled[i] < 1.0) small.Push(i); else large.Push(i);
            }
            while (small.Count > 0 && large.Count > 0) {
                int s = small.Pop(), l = large.Pop();
                t.Prob[s] = (float)scaled[s];
                t.Alias[s] = l;
                scaled[l] = (scaled[l] + scaled[s]) - 1.0;
                if (scaled[l] < 1.0) small.Push(l); else large.Push(l);
            }
            while (large.Count > 0) { int l = large.Pop(); t.Prob[l] = 1f; t.Alias[l] = l; }
            while (small.Count > 0) { int s = small.Pop(); t.Prob[s] = 1f; t.Alias[s] = s; }   // rounding leftovers

            // Probability of every cell as the float table gives it: column i keeps cell i with Prob[i] and gives
            // its alias the rest; every column has probability 1 / n.
            var share = new double[n];
            for (int i = 0; i < n; i++) {
                double keep = t.Prob[i];
                share[i] += keep;
                share[t.Alias[i]] += 1.0 - keep;
            }
            for (int i = 0; i < n; i++) {
                // (1 / n) / (share / n): the uniform density over the density of this table.
                t.Weight[i] = share[i] > 0.0 ? (float)(1.0 / share[i]) : 0f;
            }
            return t;
        }

        /// <summary>
        /// Table from the statistics of earlier samples: per cell their work (<paramref name="cost"/>, units of
        /// <see cref="BuddhabrotKernel.SampleCost"/>) and the orbit points they put into the view
        /// (<paramref name="hits"/>); <paramref name="samples"/> is the number of samples of these statistics. A cell
        /// that gives at least <see cref="FullDensityShare"/> of the mean hits per unit of work keeps the full
        /// (uniform) density; a cell that gives less gets less density in proportion, but not less than
        /// <paramref name="floor"/> (every cell keeps a chance, so the estimate stays unbiased and the weights stay
        /// bounded). The rate of a cell is pulled towards the mean by <paramref name="prior"/> mean samples. No cell
        /// gets more than the full density: a long orbit gives more points but costs as many iterations, and favouring
        /// such cells only adds weight variance (measured with the JS port at the default view: twice the work for the
        /// same noise; a 0.3 zoom needs half the work of uniform samples with this rule). Null when no sample has hit
        /// the view yet.
        /// </summary>
        public static BuddhabrotCellTable FromStats(double[] cost, double[] hits, double samples, int version,
                                                    double floor = DefaultFloor, double prior = DefaultPrior) {
            if (cost == null || hits == null || cost.Length != hits.Length || cost.Length == 0) {
                throw new ArgumentException("Cell statistics of different sizes.");
            }
            double totalCost = 0.0, totalHits = 0.0;
            for (int i = 0; i < cost.Length; i++) {
                totalCost += cost[i];
                totalHits += hits[i];
            }
            if (!(totalHits > 0.0) || !(totalCost > 0.0) || !(samples > 0.0)) return null;
            double rate = totalHits / totalCost;           // hits per unit of work, all cells
            double priorCost = prior * totalCost / samples;  // work of `prior` mean samples
            double full = FullDensityShare * rate;
            double min = Math.Min(1.0, Math.Max(floor, 1e-6));
            var w = new double[cost.Length];
            for (int i = 0; i < w.Length; i++) {
                double work = cost[i] + priorCost;
                double cellRate = work > 0.0 ? (hits[i] + priorCost * rate) / work : rate;
                w[i] = Math.Min(1.0, Math.Max(min, cellRate / full));
            }
            return FromWeights(w, version);
        }

        /// <summary>Picks a cell with one random number: column from its integer part, coin from its fraction.</summary>
        public int Sample(ref BuddhabrotRandom rng) {
            double r = rng.NextDouble() * Cells;
            int i = (int)r;
            double coin = r - i;
            return coin < Prob[i] ? i : Alias[i];
        }

        /// <summary>Probability of every cell (tests).</summary>
        public double[] Probabilities() {
            var p = new double[Cells];
            for (int i = 0; i < Cells; i++) {
                p[i] += Prob[i] / (double)Cells;
                p[Alias[i]] += (1.0 - Prob[i]) / Cells;
            }
            return p;
        }
    }
}
