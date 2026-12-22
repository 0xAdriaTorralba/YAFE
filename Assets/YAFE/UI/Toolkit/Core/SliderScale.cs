using System;

namespace YAFE.UI.Toolkit {

    /// <summary>
    /// The scale of a slider track: the position of the knob (0 at the start of the track, 1 at its end) for a value,
    /// and the value for a position. A logarithmic scale gives each factor of the value the same length. It applies only
    /// to a range above zero; another range uses the linear scale.
    /// </summary>
    public static class SliderScale {

        public static bool IsLogarithmic(float min, float max, bool logarithmic) {
            return logarithmic && min > 0f && max > min && !float.IsInfinity(max);
        }

        public static float Position(float value, float min, float max, bool logarithmic) {
            if (!(max > min) || float.IsNaN(value)) return 0f;
            double t = IsLogarithmic(min, max, logarithmic)
                ? Math.Log(Math.Max(value, min) / (double)min) / Math.Log(max / (double)min)
                : (value - (double)min) / (max - (double)min);
            return (float)Math.Max(0.0, Math.Min(1.0, t));
        }

        public static float Value(float position, float min, float max, bool logarithmic) {
            double t = float.IsNaN(position) ? 0.0 : Math.Max(0.0, Math.Min(1.0, position));
            // The two ends are exact.
            if (t <= 0.0) return min;
            if (t >= 1.0) return max;
            if (!IsLogarithmic(min, max, logarithmic)) return (float)(min + (max - (double)min) * t);
            return (float)Math.Max(min, Math.Min(max, min * Math.Pow(max / (double)min, t)));
        }
    }
}
