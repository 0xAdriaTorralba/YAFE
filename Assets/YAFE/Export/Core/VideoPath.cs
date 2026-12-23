using System;

namespace YAFE.Export {

    /// What moves in a video.
    public enum VideoMotion { Zoom, JuliaSeed, Power }

    /// The size and the length of a video.
    public readonly struct VideoFormat {
        public readonly int Width, Height, Fps, Seconds;

        public VideoFormat(int width, int height, int fps, int seconds) {
            // H.264 (4:2:0) needs even sides.
            if (width < 16 || height < 16 || (width & 1) != 0 || (height & 1) != 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (fps < 1 || seconds < 1) throw new ArgumentOutOfRangeException(nameof(fps));
            Width = width; Height = height; Fps = fps; Seconds = seconds;
        }

        public int Frames { get { return Fps * Seconds; } }
    }

    /// The values of the moving parameter, as pure functions of the frame.
    public static class VideoPath {

        /// The height of the first frame of a zoom, or more (WideSize).
        public const double WideView = 4.0;

        /// The height of the first frame of a zoom around this centre: the whole set is in it. mandelbrot: the set of
        /// z^2 + c, from -2 to 0.5 and 1.12 up and down. Else a set inside the square from -2 to 2.
        public static double WideSize(double cx, double cy, double aspect, bool mandelbrot) {
            double up = Math.Abs(cy) + (mandelbrot ? 1.2 : 2.0);
            double side = mandelbrot ? Math.Max(cx + 2.05, 0.55 - cx) : Math.Abs(cx) + 2.0;
            return Math.Max(WideView, 2.0 * Math.Max(up, side / aspect));
        }

        /// A zoom needs a view that is at least this much smaller than the first frame.
        public const double MinZoomFactor = 1.5;

        /// 0 in the first frame, 1 in the last one.
        public static double Time(int frame, int frames) {
            return frames <= 1 ? 1.0 : Math.Min(1.0, Math.Max(0.0, (double)frame / (frames - 1)));
        }

        /// 0..1 to 0..1 with a constant speed, and a soft start and end over a part 'ramp' of the time at each side.
        public static double Ease(double t, double ramp = 0.12) {
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            double v = 1.0 / (1.0 - ramp);
            if (t < ramp) return 0.5 * v * t * t / ramp;
            if (t > 1.0 - ramp) return 1.0 - 0.5 * v * (1.0 - t) * (1.0 - t) / ramp;
            return v * (t - 0.5 * ramp);
        }

        /// The view size of a zoom from 'from' to 'to'. The factor from one frame to the next is constant (but for the soft
        /// start and end), so the eye sees one speed. The last frame has exactly the size 'to'.
        public static double ZoomSize(double from, double to, double t) {
            double e = Ease(t);
            if (e <= 0.0) return from;
            if (e >= 1.0) return to;
            return Math.Exp(Math.Log(from) + (Math.Log(to) - Math.Log(from)) * e);
        }

        /// The Julia constant goes once around a circle and comes back to its first value: the video is a loop.
        /// frame n of the loop is frame 0 of the next one, so the time here is frame / frames.
        public static void JuliaLoop(double cx, double cy, double radius, int frame, int frames, out double x, out double y) {
            double a = 2.0 * Math.PI * frame / Math.Max(1, frames);
            // The centre of the circle is on the side of 0, so the constant goes to the inside of the Mandelbrot set first.
            double len = Math.Sqrt(cx * cx + cy * cy);
            double ux = len > 1e-12 ? -cx / len : 1.0, uy = len > 1e-12 ? -cy / len : 0.0;
            double ox = cx + radius * ux, oy = cy + radius * uy;
            double c = Math.Cos(a), s = Math.Sin(a);
            x = ox - radius * (ux * c - uy * s);
            y = oy - radius * (ux * s + uy * c);
        }

        /// The power of the Mandelbulb goes from 'from' to 'to' and back: also a loop.
        public static double PowerLoop(double from, double to, int frame, int frames) {
            double a = 2.0 * Math.PI * frame / Math.Max(1, frames);
            return from + (to - from) * 0.5 * (1.0 - Math.Cos(a));
        }
    }
}
