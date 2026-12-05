using System;

namespace YAFE.Compute {

    /// <summary>
    /// Rasterises a line segment into a width x height pixel grid. The segment is clipped to the grid
    /// first (Liang-Barsky) and then stepped with an integer count of max(|dx|, |dy|) steps, so the work is
    /// bounded by the grid size even for segments millions of pixels long (the old float-step loop in
    /// JuliaCPU.DrawLine never ended once the step became smaller than the float precision).
    /// </summary>
    public static class LineRaster {

        /// <summary>Calls plot(x, y) for each pixel of the segment inside [0, width) x [0, height). Returns the count.</summary>
        public static int Draw(double x0, double y0, double x1, double y1, int width, int height, Action<int, int> plot) {
            if (width <= 0 || height <= 0) return 0;
            if (!IsFinite(x0) || !IsFinite(y0) || !IsFinite(x1) || !IsFinite(y1)) return 0;
            // Clip against the box [0, width) x [0, height) using pixel-centre-safe bounds.
            double xmin = 0.0, ymin = 0.0, xmax = width - 1e-9, ymax = height - 1e-9;
            double dx = x1 - x0, dy = y1 - y0;
            double t0 = 0.0, t1 = 1.0;
            if (!ClipTest(-dx, x0 - xmin, ref t0, ref t1)) return 0;
            if (!ClipTest(dx, xmax - x0, ref t0, ref t1)) return 0;
            if (!ClipTest(-dy, y0 - ymin, ref t0, ref t1)) return 0;
            if (!ClipTest(dy, ymax - y0, ref t0, ref t1)) return 0;
            double ax = x0 + t0 * dx, ay = y0 + t0 * dy;
            double bx = x0 + t1 * dx, by = y0 + t1 * dy;

            double span = Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay));
            int steps = (int) Math.Ceiling(span);
            int count = 0;
            int lastX = int.MinValue, lastY = int.MinValue;
            for (int i = 0; i <= steps; i++) {
                double t = steps == 0 ? 0.0 : (double) i / steps;
                // The small epsilon keeps values like 2.9999999999 (rounding of i / steps) on pixel 3.
                int px = (int) Math.Floor(ax + (bx - ax) * t + 1e-9);
                int py = (int) Math.Floor(ay + (by - ay) * t + 1e-9);
                if (px < 0 || py < 0 || px >= width || py >= height) continue;
                if (px == lastX && py == lastY) continue;
                lastX = px;
                lastY = py;
                plot(px, py);
                count++;
            }
            return count;
        }

        private static bool IsFinite(double v) {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        private static bool ClipTest(double p, double q, ref double t0, ref double t1) {
            if (p == 0.0) return q >= 0.0;
            double r = q / p;
            if (p < 0.0) {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            } else {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }
    }
}
