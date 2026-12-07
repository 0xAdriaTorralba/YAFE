using System;

namespace YAFE.Compute {

    /// <summary>
    /// Pure orbit sampler of the Buddhabrot family. A batch draws its sample points c from its own random stream
    /// (<see cref="BuddhabrotRandom.ForBatch"/>), iterates z -> f(z) + c from z = 0 and adds the orbit points
    /// z_2, z_3, ... that lie inside the escape radius to a histogram of the view (not z_1 = c, the sample point
    /// itself: see <see cref="FirstCountedPoint"/>):
    ///  - Buddhabrot: orbits of the points that escape within the iteration limit;
    ///  - Anti-Buddhabrot: orbits of the points that do not escape (all limit points);
    ///  - Nebulabrot: Buddhabrot orbits, counted in every channel whose iteration limit the escape time does not pass.
    /// Thread-safe: it writes only the arrays it is given. Port for Web Workers:
    /// Assets/Plugins/WebGL/YAFEBuddhabrotWorkers.jslib (same random numbers, same arithmetic, same counts).
    /// </summary>
    public static class BuddhabrotKernel {

        /// <summary>
        /// True inside the main cardioid or the period-2 bulb of z^2 + c. These points never escape, so the escaping
        /// modes skip them without iterating.
        /// </summary>
        public static bool InCardioidOrBulb(double x, double y) {
            double xm = x - 0.25;
            double y2 = y * y;
            double q = xm * xm + y2;
            if (q * (q + xm) <= 0.25 * y2) return true;
            double xp = x + 1.0;
            return xp * xp + y2 <= 0.0625;
        }

        /// <summary>Number of channels (a prefix of 0..Channels-1) that count the orbit of one sample.</summary>
        public static int ChannelsTaking(in BuddhabrotParams p, bool escaped, int escapeIter) {
            if (p.Mode == BuddhabrotMode.AntiBuddhabrot) return escaped ? 0 : 1;
            if (!escaped) return 0;
            int m = 0;
            while (m < p.Channels && escapeIter <= p.Limit(m)) m++;
            return m;
        }

        /// <summary>
        /// Iterates the sample c and stores the orbit points inside the escape radius in orbitX/orbitY (length at
        /// least MaxIters). Returns the number of stored points; <paramref name="escapeIter"/> is the iteration at
        /// which |z| reached the escape radius (0 when it did not within MaxIters).
        /// </summary>
        public static int Orbit(in BuddhabrotParams p, double cx, double cy, double[] orbitX, double[] orbitY, out int escapeIter) {
            int maxIters = p.MaxIters;
            double bail2 = p.Bailout2;
            double x = 0.0, y = 0.0;
            int n = 0;
            if (p.Family == FractalFamily.Polynomial && p.Degree == 2) {
                double x2 = 0.0, y2 = 0.0;
                while (n < maxIters) {
                    y = 2.0 * x * y + cy;
                    x = x2 - y2 + cx;
                    x2 = x * x;
                    y2 = y * y;
                    n++;
                    if (x2 + y2 >= bail2) {
                        escapeIter = n;
                        return n - 1;
                    }
                    orbitX[n - 1] = x;
                    orbitY[n - 1] = y;
                }
            } else {
                FractalFamily family = p.Family;
                int degree = p.Degree;
                while (n < maxIters) {
                    FractalKernel.Step(family, degree, ref x, ref y, cx, cy);
                    n++;
                    if (x * x + y * y >= bail2) {
                        escapeIter = n;
                        return n - 1;
                    }
                    orbitX[n - 1] = x;
                    orbitY[n - 1] = y;
                }
            }
            escapeIter = 0;
            return n;
        }

        /// <summary>
        /// Index of the first stored orbit point that a sample counts: 1 is z_2 = f(c) + c. Index 0 holds z_1 = c (the
        /// first step from z = 0 gives c in every family), the sample point itself. Counting it would add the density
        /// of the samples, a flat disk of the escape radius under the figure, and no orbit structure.
        /// </summary>
        public const int FirstCountedPoint = 1;

        /// <summary>
        /// Adds weight <paramref name="w"/> to channels 0..channels-1 of the pixels of the stored orbit points
        /// first..count-1 (and of their mirror images when the accumulation mirrors). Returns the number of points that
        /// fell into the view.
        /// </summary>
        public static int Plot(in BuddhabrotParams p, double[] orbitX, double[] orbitY, int first, int count, int channels, float w, float[] hist) {
            int width = p.Width, height = p.Height, stride = p.Channels;
            double x0 = p.X0, y0 = p.Y0, sx = p.ScaleX, sy = p.ScaleY;
            bool mirror = p.Mirror;
            int hits = 0;
            for (int k = first; k < count; k++) {
                double fx = (orbitX[k] - x0) * sx;
                if (!(fx >= 0.0 && fx < width)) continue;
                int px = (int)fx;
                double fy = (orbitY[k] - y0) * sy;
                if (fy >= 0.0 && fy < height) {
                    int o = ((int)fy * width + px) * stride;
                    for (int c = 0; c < channels; c++) hist[o + c] += w;
                    hits++;
                }
                if (mirror) {
                    double gy = (-orbitY[k] - y0) * sy;
                    if (gy >= 0.0 && gy < height) {
                        int o = ((int)gy * width + px) * stride;
                        for (int c = 0; c < channels; c++) hist[o + c] += w;
                        hits++;
                    }
                }
            }
            return hits;
        }

        /// <summary>
        /// Work of one sample apart from its iterations and plotted points (random numbers, cell, cardioid test), in
        /// the units of the cell statistics: one unit is about one iteration or one plotted point.
        /// </summary>
        public const int SampleCost = 4;

        /// <summary>
        /// Runs one batch of <paramref name="samples"/> samples (stream <paramref name="batch"/> of the job seed) and adds
        /// its counts to <paramref name="hist"/> (length <see cref="BuddhabrotParams.HistogramLength"/>). With a table,
        /// sample points come from its cells and every count has the weight of its cell; without one they are uniform
        /// in the domain with weight 1. When <paramref name="cellCost"/> and <paramref name="cellHits"/> are given
        /// (length Cells), the batch adds per cell the work of its samples (<see cref="SampleCost"/> + iterations +
        /// counted points) and their orbit points in the view (the input of <see cref="BuddhabrotCellTable.FromStats"/>).
        /// orbitX/orbitY: scratch of at least MaxIters doubles. Returns the number of orbit points that fell into the view.
        /// </summary>
        public static long RunBatch(in BuddhabrotParams p, BuddhabrotCellTable table, uint batch, int samples, float[] hist,
                                    double[] orbitX, double[] orbitY, double[] cellCost = null, double[] cellHits = null) {
            if (hist == null || hist.Length < p.HistogramLength) throw new ArgumentException("Histogram too small.", nameof(hist));
            if (orbitX == null || orbitY == null || orbitX.Length < p.MaxIters || orbitY.Length < p.MaxIters) {
                throw new ArgumentException("Orbit scratch too small.", nameof(orbitX));
            }
            if (table != null && table.Cells != p.Cells) throw new ArgumentException("Table of another grid.", nameof(table));
            BuddhabrotRandom rng = BuddhabrotRandom.ForBatch(p.Seed, batch);
            int cellsX = p.CellsX, cellsY = p.CellsY;
            double cellW = p.DomainWidth / cellsX, cellH = p.DomainHeight / cellsY;
            bool stats = cellCost != null && cellHits != null;
            long total = 0;
            for (int s = 0; s < samples; s++) {
                double cx, cy;
                int cell;
                float w;
                if (table != null) {
                    cell = table.Sample(ref rng);
                    w = table.Weight[cell];
                    double u = rng.NextDouble(), v = rng.NextDouble();
                    cx = p.DomainX + (cell % cellsX + u) * cellW;
                    cy = p.DomainY + (cell / cellsX + v) * cellH;
                } else {
                    w = 1f;
                    double u = rng.NextDouble(), v = rng.NextDouble();
                    cx = p.DomainX + u * p.DomainWidth;
                    cy = p.DomainY + v * p.DomainHeight;
                    cell = (int)(v * cellsY) * cellsX + (int)(u * cellsX);
                }
                int hits = 0, cost = SampleCost;
                if (!(p.SkipCardioid && InCardioidOrBulb(cx, cy))) {
                    int count = Orbit(in p, cx, cy, orbitX, orbitY, out int escapeIter);
                    cost += escapeIter > 0 ? escapeIter : p.MaxIters;
                    int channels = ChannelsTaking(in p, escapeIter > 0, escapeIter);
                    if (channels > 0 && count > FirstCountedPoint) {
                        hits = Plot(in p, orbitX, orbitY, FirstCountedPoint, count, channels, w, hist);
                        cost += count - FirstCountedPoint;
                    }
                }
                if (stats) {
                    cellCost[cell] += cost;
                    cellHits[cell] += hits;
                }
                total += hits;
            }
            return total;
        }
    }
}
