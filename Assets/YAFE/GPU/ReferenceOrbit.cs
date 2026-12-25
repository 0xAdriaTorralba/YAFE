using System;
using System.Diagnostics;
using UnityEngine;
using YAFE.Numerics;

namespace YAFE.GPU {

    /// The reference orbit of a deep view, on the GPU (docs/deep-zoom/DESIGN.md, sections 4 to 6): the orbit of one
    /// point C of the Mandelbrot plane as a float texture. Texel m is Z(m): (Re, Im) in the red and green
    /// channels, and the low parts of Re and Im (the digits below a float) in blue and alpha. RowWidth texels in a row.
    /// A Fractal2DSettings object owns one and keeps it while the view stays near C.
    /// A view of a Julia set has two orbits in the texture (section 15): the orbit of 0 for the seed from texel 0,
    /// and after it the orbit of the reference point (texels Start .. Last).
    public sealed class ReferenceOrbit {

        public const int RowWidth = 2048;

        /// A view uses the orbit while its centre is less than this many view sizes from the reference point.
        public const double ReuseDistance = 2.0;

        /// The disc of the series is larger than the image by this factor: a view that is rounded out to whole pixels
        /// has pixel centres a little outside its extents (FractalGPU).
        public const double SeriesMargin = 1.02;

        /// A disc that became too small by this factor or less gets this much more, for the next frames of the drag or
        /// the pinch.
        public const double SeriesGrowth = 1.25;

        /// The series is calculated again when its disc is more than this many times larger than a new one.
        public const double SeriesLargestDisc = 2.0;

        float[] texels;         // RGBA floats of the texture
        double[] values;        // the orbit of the Mandelbrot plane as doubles, for the series

        readonly OrbitSeries series = new OrbitSeries();
        int seriesBuild;        // the value of Builds when the series was calculated: the orbit that it belongs to

        /// The reference point: C of the Mandelbrot plane, or the start value of the second orbit of a Julia set.
        public DeepNumber X { get; private set; }
        public DeepNumber Y { get; private set; }

        /// True when the orbits are those of a Julia set, with this seed.
        public bool Julia { get; private set; }
        public float SeedX { get; private set; }
        public float SeedY { get; private set; }

        /// The iteration limit the orbit was calculated for.
        public int Iterations { get; private set; }

        /// Number of values of the orbit that starts at 0: Z(0) .. Z(Count - 1). On the Mandelbrot plane that
        /// is the orbit of the reference point; for a Julia set it is the orbit of 0 for the seed.
        public int Count { get; private set; }

        /// The texels of the orbit of the reference point: Start .. Last. On the Mandelbrot plane 0 .. Count - 1.
        public int Start { get; private set; }
        public int Last { get; private set; }

        /// True when each orbit ended before the iteration limit: its last |Z| is above DeepOrbit.EndRadius.
        /// Such orbits are complete for every iteration limit.
        public bool Escaped { get { return Count < Iterations + 1 && Last - Start < Iterations; } }

        public Texture2D Texture { get; private set; }

        /// Rows of the texture.
        public int Rows { get { return Texture != null ? Texture.height : 1; } }

        /// How many times the orbit was calculated, and the time of the last calculation with its upload.
        public int Builds { get; private set; }
        public double LastBuildMilliseconds { get; private set; }

        /// True when this orbit can draw a view of the Mandelbrot plane with this centre, size and iteration limit.
        public bool Covers(DeepNumber centreX, DeepNumber centreY, double size, int iterations) {
            return Covers(centreX, centreY, size, iterations, false, 0f, 0f);
        }

        /// The same for a view of the Mandelbrot plane (julia false) or of the Julia set of a seed.
        public bool Covers(DeepNumber centreX, DeepNumber centreY, double size, int iterations, bool julia, float seedX, float seedY) {
            if (Texture == null || Count == 0) return false;
            if (julia != Julia) return false;
            if (julia && !(seedX == SeedX && seedY == SeedY)) return false;
            if (!Escaped && Iterations < iterations) return false;
            double limit = ReuseDistance * Math.Abs(size);
            return Math.Abs(centreX.Subtract(X).ToDouble()) < limit && Math.Abs(centreY.Subtract(Y).ToDouble()) < limit;
        }

        // The last view that Prepare got, and its offset. The page applies its settings each frame: a view that
        // did not change needs no arithmetic with many digits (and no new objects).
        bool prepared;
        DeepNumber preparedOriginX, preparedOriginY;
        double preparedCentreX, preparedCentreY, preparedSize, preparedOffsetX, preparedOffsetY;
        int preparedIterations;
        bool preparedJulia;
        float preparedSeedX, preparedSeedY;

        /// How many times the series was calculated, and the time of the last calculation.
        public int SeriesBuilds { get; private set; }
        public double LastSeriesMilliseconds { get; private set; }

        /// The series that skips iterations of an image of the Mandelbrot plane (docs/deep-zoom/DESIGN.md, section 16),
        /// for this orbit. radius: of the smallest disc around the reference point that has the whole image. The series
        /// is calculated again when the orbit is another one, when its disc does not have the image with the margin or
        /// is more than 2 times too large, and for another escape radius or iteration limit. While a drag or a pinch out
        /// makes the radius larger from frame to frame, one series is for many frames (SeriesGrowth). Null for the
        /// orbits of a Julia set.
        public OrbitSeries Series(double radius, double escapeRadius, int iterations) {
            if (Texture == null || Count == 0 || Julia || !(radius > 0.0) || double.IsInfinity(radius)) return null;
            radius *= SeriesMargin;
            bool same = seriesBuild == Builds && escapeRadius == series.EscapeRadius && iterations == series.Iterations;
            // A small step: a drag or a pinch out. The step from the view to an image that is wider is a large one.
            bool grows = same && radius > series.Radius && radius <= SeriesGrowth * series.Radius;
            if (!same || radius > series.Radius || series.Radius > SeriesLargestDisc * radius) {
                var watch = Stopwatch.StartNew();
                series.Calculate(values, Count, grows ? SeriesGrowth * radius : radius, escapeRadius, iterations);
                seriesBuild = Builds;
                SeriesBuilds++;
                LastSeriesMilliseconds = watch.Elapsed.TotalMilliseconds;
            }
            return series;
        }

        /// The offset of a point origin + (x, y) from the reference point, rounded to a double.
        public void Offset(DeepNumber originX, DeepNumber originY, double x, double y, out double offsetX, out double offsetY) {
            offsetX = (ReferenceEquals(originX, null) ? DeepNumber.Zero : originX).Add(x).Subtract(X).ToDouble();
            offsetY = (ReferenceEquals(originY, null) ? DeepNumber.Zero : originY).Add(y).Subtract(Y).ToDouble();
        }

        /// Makes the orbit ready for a view: centre = origin + (centreX, centreY), with this size and iteration
        /// limit. Calculates the orbit again when it does not cover the view. Gives the offset of the view centre
        /// from the reference point (centre - reference point, rounded to a double).
        public void Prepare(DeepNumber originX, DeepNumber originY, double centreX, double centreY, double size,
                            int iterations, out double offsetX, out double offsetY) {
            Prepare(originX, originY, centreX, centreY, size, iterations, false, 0f, 0f, out offsetX, out offsetY);
        }

        /// The same for a view of the Mandelbrot plane (julia false) or of the Julia set of a seed.
        public void Prepare(DeepNumber originX, DeepNumber originY, double centreX, double centreY, double size,
                            int iterations, bool julia, float seedX, float seedY, out double offsetX, out double offsetY) {
            bool same = prepared && Texture != null
                && ReferenceEquals(originX, preparedOriginX) && ReferenceEquals(originY, preparedOriginY)
                && centreX == preparedCentreX && centreY == preparedCentreY && size == preparedSize
                && iterations == preparedIterations
                && julia == preparedJulia && (!julia || (seedX == preparedSeedX && seedY == preparedSeedY));
            if (!same) {
                DeepNumber cx = (ReferenceEquals(originX, null) ? DeepNumber.Zero : originX).Add(centreX);
                DeepNumber cy = (ReferenceEquals(originY, null) ? DeepNumber.Zero : originY).Add(centreY);
                if (!Covers(cx, cy, size, iterations, julia, seedX, seedY)) {
                    if (julia) BuildJulia(cx, cy, seedX, seedY, iterations);
                    else Build(cx, cy, iterations);
                }
                preparedOffsetX = cx.Subtract(X).ToDouble();
                preparedOffsetY = cy.Subtract(Y).ToDouble();
                preparedOriginX = originX;
                preparedOriginY = originY;
                preparedCentreX = centreX;
                preparedCentreY = centreY;
                preparedSize = size;
                preparedIterations = iterations;
                preparedJulia = julia;
                preparedSeedX = seedX;
                preparedSeedY = seedY;
                prepared = true;
            }
            offsetX = preparedOffsetX;
            offsetY = preparedOffsetY;
        }

        /// Calculates the orbit of (cx, cy) for this iteration limit and uploads it.
        public void Build(DeepNumber cx, DeepNumber cy, int iterations) {
            prepared = false;
            var watch = Stopwatch.StartNew();
            iterations = Math.Max(1, iterations);
            int rows = (iterations + 1 + RowWidth - 1) / RowWidth;
            int length = RowWidth * rows * 4;
            if (texels == null || texels.Length != length) texels = new float[length];
            else Array.Clear(texels, 0, length);
            if (values == null || values.Length != 2 * (iterations + 1)) values = new double[2 * (iterations + 1)];
            Count = DeepOrbit.Mandelbrot(cx, cy, iterations, texels, values);
            X = cx;
            Y = cy;
            Julia = false;
            SeedX = SeedY = 0f;
            Start = 0;
            Last = Count - 1;
            Iterations = iterations;
            Upload(rows, watch);
        }

        /// Calculates the two orbits of a view of a Julia set and uploads them: the orbit of 0 for the seed, and
        /// the orbit of the reference point (px, py). The seed is the exact value of the two floats.
        /// The orbit of 0 depends on the seed and the iteration limit only: it is not calculated again when
        /// those did not change.
        public void BuildJulia(DeepNumber px, DeepNumber py, float seedX, float seedY, int iterations) {
            prepared = false;
            var watch = Stopwatch.StartNew();
            iterations = Math.Max(1, iterations);
            int rows = (2 * (iterations + 1) + RowWidth - 1) / RowWidth;
            int length = RowWidth * rows * 4;
            DeepNumber cx = DeepNumber.FromDouble(seedX), cy = DeepNumber.FromDouble(seedY);
            bool keep = Julia && Count > 0 && texels != null && texels.Length == length
                && seedX == SeedX && seedY == SeedY && iterations == Iterations;
            if (keep) {
                Array.Clear(texels, DeepOrbit.Stride * Count, length - DeepOrbit.Stride * Count);
            } else {
                if (texels == null || texels.Length != length) texels = new float[length];
                else Array.Clear(texels, 0, length);
                Count = DeepOrbit.Mandelbrot(cx, cy, iterations, texels);
            }
            Start = Count;
            Last = Start + DeepOrbit.Julia(px, py, cx, cy, iterations, texels, DeepOrbit.Stride * Start) - 1;
            X = px;
            Y = py;
            Julia = true;
            SeedX = seedX;
            SeedY = seedY;
            Iterations = iterations;
            Upload(rows, watch);
        }

        void Upload(int rows, Stopwatch watch) {
            if (Texture == null) {
                Texture = new Texture2D(RowWidth, rows, TextureFormat.RGBAFloat, false, true);
                Texture.name = "YAFE reference orbit";
                Texture.hideFlags = HideFlags.HideAndDontSave;
                Texture.filterMode = FilterMode.Point;
                Texture.wrapMode = TextureWrapMode.Clamp;
            } else if (Texture.height != rows) {
                Texture.Reinitialize(RowWidth, rows);
            }
            Texture.SetPixelData(texels, 0);
            Texture.Apply(false, false);
            Builds++;
            watch.Stop();
            LastBuildMilliseconds = watch.Elapsed.TotalMilliseconds;
        }

        /// Destroys the texture.
        public void Release() {
            if (Texture != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(Texture);
                else UnityEngine.Object.DestroyImmediate(Texture);
                Texture = null;
            }
            texels = null;
            values = null;
            Count = 0;
            Start = Last = 0;
            Julia = false;
            prepared = false;
        }
    }
}
