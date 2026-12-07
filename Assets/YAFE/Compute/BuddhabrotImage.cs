using System;
using UnityEngine;

namespace YAFE.Compute {

    /// <summary>
    /// Tone curve of an orbit image: exposure in stops and display gamma (shown as t^(1/gamma); 2 = square root of
    /// the density, 1 = linear). The default gamma 0.75 keeps the halo of the escaping orbits dark and the figure
    /// bright: at the default view the band 1.7 &lt; |z| &lt; 2 of the Buddhabrot is about 12 of 255 and its 99th
    /// percentile about 230 (gamma 2: 80 and 245). Measured with the JS port of the sampler.
    /// </summary>
    public struct BuddhabrotTone : IEquatable<BuddhabrotTone> {
        public const float MinExposure = -6f, MaxExposure = 6f, MinGamma = 0.25f, MaxGamma = 6f;
        public const float DefaultExposure = 0f, DefaultGamma = 0.75f;

        public readonly float Exposure;
        public readonly float Gamma;

        public BuddhabrotTone(float exposure, float gamma) {
            Exposure = float.IsNaN(exposure) ? DefaultExposure : Mathf.Clamp(exposure, MinExposure, MaxExposure);
            Gamma = float.IsNaN(gamma) ? DefaultGamma : Mathf.Clamp(gamma, MinGamma, MaxGamma);
        }

        public static BuddhabrotTone Default { get { return new BuddhabrotTone(DefaultExposure, DefaultGamma); } }

        public bool Equals(BuddhabrotTone o) { return Exposure == o.Exposure && Gamma == o.Gamma; }
        public override bool Equals(object o) { return o is BuddhabrotTone t && Equals(t); }
        public override int GetHashCode() { return Exposure.GetHashCode() * 31 + Gamma.GetHashCode(); }
        public override string ToString() { return "exposure " + Exposure.ToString("0.##") + ", gamma " + Gamma.ToString("0.##"); }
    }

    /// <summary>
    /// Tone mapping of orbit histograms. A channel is scaled by its reference level, the
    /// <see cref="ReferenceQuantile"/> quantile of its nonzero counts (not the maximum: a few attracting points of the
    /// Anti-Buddhabrot are far brighter than the rest), then t = counts / reference * 2^exposure is clamped to 1 and
    /// shown as t^(1 / gamma). The curve is a table over t^(1/4), which keeps the faint counts exact enough for
    /// every gamma without a pow per pixel.
    /// </summary>
    public static class BuddhabrotToneMap {

        public const double ReferenceQuantile = 0.995;
        public const int LutSize = 4096;
        private const int Bins = 4096;

        /// <summary>
        /// Reference level of one channel of a + b (b may be null): the <paramref name="quantile"/> quantile of the
        /// nonzero counts, read from a histogram over (count / max)^(1/4). Every <paramref name="step"/>-th pixel is read.
        /// 0 when the channel has no count.
        /// </summary>
        public static double Reference(float[] a, float[] b, int channels, int channel, double quantile, int step = 1) {
            int stride = channels * Math.Max(1, step);
            int length = a.Length;
            double max = 0.0;
            int nonzero = 0;
            for (int i = channel; i < length; i += stride) {
                double v = b != null ? (double)a[i] + b[i] : a[i];
                if (v > 0.0) {
                    nonzero++;
                    if (v > max) max = v;
                }
            }
            if (nonzero == 0) return 0.0;
            int[] bins = new int[Bins];
            double inv = 1.0 / max;
            for (int i = channel; i < length; i += stride) {
                double v = b != null ? (double)a[i] + b[i] : a[i];
                if (v > 0.0) {
                    int k = (int)(Math.Sqrt(Math.Sqrt(v * inv)) * (Bins - 1));
                    bins[k < 0 ? 0 : k >= Bins ? Bins - 1 : k]++;
                }
            }
            long target = Math.Max(1L, (long)Math.Ceiling(Math.Min(1.0, Math.Max(0.0, quantile)) * nonzero));
            long sum = 0;
            int bin = Bins - 1;
            for (int k = 0; k < Bins; k++) {
                sum += bins[k];
                if (sum >= target) { bin = k; break; }
            }
            // Upper edge of the bin, as a level.
            double edge = Math.Min(1.0, (bin + 1.0) / (Bins - 1));
            double e2 = edge * edge;
            return max * e2 * e2;
        }

        /// <summary>Tone curve table: entry k is 255 * t^(1/gamma) for t = (k / (LutSize - 1))^4.</summary>
        public static byte[] BuildLut(float gamma) {
            byte[] lut = new byte[LutSize];
            double g = Math.Max(BuddhabrotTone.MinGamma, gamma);
            for (int k = 0; k < LutSize; k++) {
                double u = (double)k / (LutSize - 1);
                lut[k] = ToByte(Math.Pow(u, 4.0 / g));
            }
            return lut;
        }

        /// <summary>0..1 to 0..255, rounded; NaN and negative values give 0.</summary>
        public static byte ToByte(double v) {
            if (!(v > 0.0)) return 0;
            if (v >= 1.0) return 255;
            return (byte)Math.Floor(v * 255.0 + 0.5);
        }

        /// <summary>Display byte of a scaled count t (t &gt;= 1 is white).</summary>
        public static byte Map(double t, byte[] lut) {
            if (!(t > 0.0)) return 0;
            if (t >= 1.0) return 255;
            return lut[(int)(Math.Sqrt(Math.Sqrt(t)) * (LutSize - 1) + 0.5)];
        }

        /// <summary>Scale factor of every channel: 2^exposure / reference (0 for an empty channel).</summary>
        public static double[] Scales(double[] references, float exposure) {
            double[] s = new double[references.Length];
            double gain = Math.Pow(2.0, exposure);
            for (int c = 0; c < s.Length; c++) s[c] = references[c] > 0.0 ? gain / references[c] : 0.0;
            return s;
        }

        /// <summary>
        /// Writes the image of a + b (b may be null): one channel as grey, three channels as red, green and blue.
        /// </summary>
        public static void Apply(float[] a, float[] b, int channels, double[] scales, byte[] lut, Color32[] dst) {
            int pixels = dst.Length;
            if (a.Length < pixels * channels) throw new ArgumentException("Histogram too small.", nameof(a));
            if (channels == 1) {
                double s = scales[0];
                for (int i = 0; i < pixels; i++) {
                    double v = b != null ? (double)a[i] + b[i] : a[i];
                    byte g = Map(v * s, lut);
                    dst[i] = new Color32(g, g, g, 255);
                }
            } else {
                double s0 = scales[0], s1 = scales[1], s2 = scales[2];
                for (int i = 0, o = 0; i < pixels; i++, o += channels) {
                    double r = b != null ? (double)a[o] + b[o] : a[o];
                    double g = b != null ? (double)a[o + 1] + b[o + 1] : a[o + 1];
                    double bl = b != null ? (double)a[o + 2] + b[o + 2] : a[o + 2];
                    dst[i] = new Color32(Map(r * s0, lut), Map(g * s1, lut), Map(bl * s2, lut), 255);
                }
            }
        }

        /// <summary>
        /// Like <see cref="Apply"/>, into RGB24 bytes: 3 per pixel, in the pixel order of the histogram (row 0 at the
        /// bottom). The export writes its image this way.
        /// </summary>
        public static void ApplyRgb24(float[] a, float[] b, int channels, double[] scales, byte[] lut, byte[] rgb, int pixels) {
            if (a.Length < pixels * channels) throw new ArgumentException("Histogram too small.", nameof(a));
            if (rgb.LongLength < 3L * pixels) throw new ArgumentException("Image buffer too small.", nameof(rgb));
            if (channels == 1) {
                double s = scales[0];
                for (int i = 0, o = 0; i < pixels; i++, o += 3) {
                    double v = b != null ? (double)a[i] + b[i] : a[i];
                    byte g = Map(v * s, lut);
                    rgb[o] = g;
                    rgb[o + 1] = g;
                    rgb[o + 2] = g;
                }
            } else {
                double s0 = scales[0], s1 = scales[1], s2 = scales[2];
                for (int i = 0, h = 0, o = 0; i < pixels; i++, h += channels, o += 3) {
                    double r = b != null ? (double)a[h] + b[h] : a[h];
                    double g = b != null ? (double)a[h + 1] + b[h + 1] : a[h + 1];
                    double bl = b != null ? (double)a[h + 2] + b[h + 2] : a[h + 2];
                    rgb[o] = Map(r * s0, lut);
                    rgb[o + 1] = Map(g * s1, lut);
                    rgb[o + 2] = Map(bl * s2, lut);
                }
            }
        }

        /// <summary>
        /// Noise of the image of a + b, from the difference of its two independent halves a and b. Both halves are
        /// shown with the reference curve (exposure 0, gamma 2: square root of counts / reference); the result is
        /// the RMS display error of the sum, as a fraction of white, over the pixels that have counts. The halves
        /// may hold different numbers of samples (nA, nB). Infinity when a half is still empty.
        /// </summary>
        public static double Noise(float[] a, float[] b, long nA, long nB, int channels, int step = 3) {
            if (nA <= 0 || nB <= 0) return double.PositiveInfinity;
            int pixelStride = Math.Max(1, step);
            double[] refA = new double[channels], refB = new double[channels];
            for (int c = 0; c < channels; c++) {
                refA[c] = Reference(a, null, channels, c, ReferenceQuantile, pixelStride);
                refB[c] = Reference(b, null, channels, c, ReferenceQuantile, pixelStride);
                if (!(refA[c] > 0.0) || !(refB[c] > 0.0)) return double.PositiveInfinity;
            }
            double sum = 0.0;
            long count = 0;
            int stride = channels * pixelStride;
            for (int c = 0; c < channels; c++) {
                double ia = 1.0 / refA[c], ib = 1.0 / refB[c];
                for (int i = c; i < a.Length; i += stride) {
                    double va = a[i], vb = b[i];
                    if (va + vb > 0.0) {
                        double d = Math.Sqrt(Math.Min(1.0, va * ia)) - Math.Sqrt(Math.Min(1.0, vb * ib));
                        sum += d * d;
                        count++;
                    }
                }
            }
            if (count == 0) return double.PositiveInfinity;
            double rms = Math.Sqrt(sum / count);
            // RMS(a - b)^2 = k (1/nA + 1/nB) and the sum has k / (nA + nB).
            return rms / Math.Sqrt((1.0 / nA + 1.0 / nB) * ((double)nA + nB));
        }
    }

    /// <summary>
    /// State of one orbit accumulation as the view shows it: the two independent halves of the counts (A and B; the
    /// image is their sum and their difference measures the noise), the number of samples in each half, the cell
    /// statistics for the importance table, and the tone-mapped image. Not thread-safe: one thread at a time.
    /// </summary>
    public sealed class BuddhabrotImage {

        /// <summary>Accumulation of the counts (<see cref="TryReset"/> can change it to one of the same size).</summary>
        public BuddhabrotParams Params { get; private set; }
        public readonly float[] A;
        public readonly float[] B;
        /// <summary>Per cell of the sample domain: work of its samples (BuddhabrotKernel.SampleCost units) and their
        /// orbit points in the view. The input of the importance table (BuddhabrotCellTable.FromStats).</summary>
        public readonly double[] CellCost;
        public readonly double[] CellHits;
        /// <summary>The tone-mapped image (row 0 at the bottom); null for an image made without it (export).</summary>
        public readonly Color32[] Pixels;
        /// <summary>Reference level of every channel of A + B (see <see cref="BuddhabrotToneMap"/>).</summary>
        public readonly double[] References;

        public long SamplesA;
        public long SamplesB;
        /// <summary>Orbit points that fell into the view (unweighted).</summary>
        public long Hits;
        /// <summary>Display noise of the image (fraction of white), from the last <see cref="Update"/>.</summary>
        public double Noise = double.PositiveInfinity;
        /// <summary>Tone of <see cref="Pixels"/>.</summary>
        public BuddhabrotTone Tone { get; private set; }
        /// <summary>Changes every time <see cref="Pixels"/> changes.</summary>
        public int Version { get; private set; }

        private byte[] lut;
        private float lutGamma = float.NaN;

        /// <param name="withPixels">False: no <see cref="Pixels"/> (the export tone-maps into its own buffer with
        /// <see cref="ToneMapRgb24"/>).</param>
        public BuddhabrotImage(in BuddhabrotParams p, bool withPixels = true) {
            Params = p;
            A = new float[p.HistogramLength];
            B = new float[p.HistogramLength];
            CellCost = new double[p.Cells];
            CellHits = new double[p.Cells];
            Pixels = withPixels ? new Color32[p.Pixels] : null;
            References = new double[p.Channels];
            Tone = BuddhabrotTone.Default;
        }

        public long Samples { get { return SamplesA + SamplesB; } }

        /// <summary>
        /// New counts are in A and B: computes the reference levels and the noise, and tone-maps the image
        /// (<see cref="UpdateReferences"/>, <see cref="UpdateNoise"/> and <see cref="ToneMap"/>; a caller without
        /// threads can run the three steps in three frames).
        /// </summary>
        public void Update(BuddhabrotTone tone, int noiseStep = 3) {
            UpdateReferences();
            UpdateNoise(noiseStep);
            ToneMap(tone);
        }

        /// <summary>Reference level of every channel of A + B.</summary>
        public void UpdateReferences() {
            int channels = Params.Channels;
            for (int c = 0; c < channels; c++) {
                References[c] = BuddhabrotToneMap.Reference(A, B, channels, c, BuddhabrotToneMap.ReferenceQuantile);
            }
        }

        /// <summary>Display noise from the two halves (every <paramref name="noiseStep"/>-th pixel is read).</summary>
        public void UpdateNoise(int noiseStep = 3) {
            Noise = BuddhabrotToneMap.Noise(A, B, SamplesA, SamplesB, Params.Channels, noiseStep);
        }

        /// <summary>
        /// Starts a new accumulation <paramref name="p"/> in the same arrays: true (everything cleared) when its
        /// histogram, grid and image have the sizes of this one; false (nothing changed) otherwise.
        /// </summary>
        public bool TryReset(in BuddhabrotParams p) {
            if (p.HistogramLength != A.Length || p.Cells != CellCost.Length || (Pixels != null && p.Pixels != Pixels.Length)
                || p.Channels != References.Length) {
                return false;
            }
            Params = p;
            Clear();
            return true;
        }

        /// <summary>Tone-maps the image again (only the tone changed; the reference levels stay).</summary>
        public void ToneMap(BuddhabrotTone tone) {
            if (Pixels == null) throw new InvalidOperationException("This image has no pixels (ToneMapRgb24).");
            BuddhabrotToneMap.Apply(A, B, Params.Channels, BuddhabrotToneMap.Scales(References, tone.Exposure), Lut(tone), Pixels);
            Tone = tone;
            Version++;
        }

        /// <summary>
        /// Tone-maps A + B into <paramref name="rgb"/> (RGB24, row 0 at the bottom) with the current reference levels
        /// (<see cref="UpdateReferences"/>). <see cref="Pixels"/> does not change.
        /// </summary>
        public void ToneMapRgb24(BuddhabrotTone tone, byte[] rgb) {
            BuddhabrotToneMap.ApplyRgb24(A, B, Params.Channels, BuddhabrotToneMap.Scales(References, tone.Exposure), Lut(tone), rgb, Params.Pixels);
        }

        private byte[] Lut(BuddhabrotTone tone) {
            if (lut == null || lutGamma != tone.Gamma) {
                lut = BuddhabrotToneMap.BuildLut(tone.Gamma);
                lutGamma = tone.Gamma;
            }
            return lut;
        }

        /// <summary>Adds one batch of the main thread to half A (even batches) or B (odd batches).</summary>
        public long RunBatch(BuddhabrotCellTable table, uint batch, int samples, double[] orbitX, double[] orbitY) {
            bool even = (batch & 1u) == 0u;
            BuddhabrotParams p = Params;
            long hits = BuddhabrotKernel.RunBatch(in p, table, batch, samples, even ? A : B, orbitX, orbitY, CellCost, CellHits);
            if (even) SamplesA += samples; else SamplesB += samples;
            Hits += hits;
            return hits;
        }

        /// <summary>Clears the counts, the statistics and the image.</summary>
        public void Clear() {
            Array.Clear(A, 0, A.Length);
            Array.Clear(B, 0, B.Length);
            Array.Clear(CellCost, 0, CellCost.Length);
            Array.Clear(CellHits, 0, CellHits.Length);
            Array.Clear(References, 0, References.Length);
            SamplesA = SamplesB = Hits = 0;
            Noise = double.PositiveInfinity;
            if (Pixels != null) Array.Clear(Pixels, 0, Pixels.Length);
            Version++;
        }
    }
}
