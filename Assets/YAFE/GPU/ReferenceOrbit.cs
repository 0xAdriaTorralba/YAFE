using System;
using System.Diagnostics;
using UnityEngine;
using YAFE.Numerics;

namespace YAFE.GPU {

    /// The reference orbit of a deep view, on the GPU (docs/deep-zoom/DESIGN.md, sections 4 to 6): the orbit of one
    /// point C of the Mandelbrot plane as a float texture. Texel m is Z(m): (Re, Im) in the red and green
    /// channels, and the low parts of Re and Im (the digits below a float) in blue and alpha. RowWidth texels in a row.
    /// A Fractal2DSettings object owns one and keeps it while the view stays near C.
    public sealed class ReferenceOrbit {

        public const int RowWidth = 2048;

        /// A view uses the orbit while its centre is less than this many view sizes from the reference point.
        public const double ReuseDistance = 2.0;

        float[] texels;         // RGBA floats of the texture

        /// The reference point C.
        public DeepNumber X { get; private set; }
        public DeepNumber Y { get; private set; }

        /// The iteration limit the orbit was calculated for.
        public int Iterations { get; private set; }

        /// Number of orbit values: Z(0) .. Z(Count - 1).
        public int Count { get; private set; }

        /// True when the orbit ended before the iteration limit: |Z(Count - 1)| > DeepOrbit.EndRadius.
        /// Such an orbit is complete for every iteration limit.
        public bool Escaped { get { return Count < Iterations + 1; } }

        public Texture2D Texture { get; private set; }

        /// Rows of the texture.
        public int Rows { get { return Texture != null ? Texture.height : 1; } }

        /// How many times the orbit was calculated, and the time of the last calculation with its upload.
        public int Builds { get; private set; }
        public double LastBuildMilliseconds { get; private set; }

        /// True when this orbit can draw a view with this centre, size and iteration limit.
        public bool Covers(DeepNumber centreX, DeepNumber centreY, double size, int iterations) {
            if (Texture == null || Count == 0) return false;
            if (!Escaped && Iterations < iterations) return false;
            double limit = ReuseDistance * Math.Abs(size);
            return Math.Abs(centreX.Subtract(X).ToDouble()) < limit && Math.Abs(centreY.Subtract(Y).ToDouble()) < limit;
        }

        /// Calculates the orbit of (cx, cy) for this iteration limit and uploads it.
        public void Build(DeepNumber cx, DeepNumber cy, int iterations) {
            var watch = Stopwatch.StartNew();
            iterations = Math.Max(1, iterations);
            int rows = (iterations + 1 + RowWidth - 1) / RowWidth;
            int length = RowWidth * rows * 4;
            if (texels == null || texels.Length != length) texels = new float[length];
            else Array.Clear(texels, 0, length);
            Count = DeepOrbit.Mandelbrot(cx, cy, iterations, texels);
            X = cx;
            Y = cy;
            Iterations = iterations;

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
            Count = 0;
        }
    }
}
