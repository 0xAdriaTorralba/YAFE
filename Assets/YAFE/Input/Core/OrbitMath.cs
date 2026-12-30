using System;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.Input {

    // The map of a 2D family, for the orbit drawing of the Julia views.
    public enum OrbitFormula { Polynomial, BurningShip, Tricorn, Celtic, Phoenix, Newton }

    // Orbit of a point of a Julia view: z0 and its images f(z0), f(f(z0)), ... under the map of the view (the
    // "orbit images" of the old 2D CPU page, now on the CPU and the GPU page). Pure math, covered by EditMode tests.
    public static class OrbitMath {

        public const int MinImages = 1;
        public const int MaxImages = 100;
        public const int DefaultImages = 10;

        // Escape-time maps: the drawing stops after the first image outside |z| <= 2 (that image is drawn; the
        // orbit escapes from there on).
        public const double EscapeRadiusSquared = 4.0;

        // Newton: the drawing stops when z is on a root (|z^d - 1|^2 below this value, as the shader).
        public const double NewtonRootSquared = 1e-10;

        // Family names of the CPU kernel and the GPU catalog.
        public static OrbitFormula FormulaFromName(string family) {
            if (string.IsNullOrEmpty(family)) return OrbitFormula.Polynomial;
            if (family == "Burning Ship") return OrbitFormula.BurningShip;
            if (family.StartsWith("Tricorn", StringComparison.Ordinal)) return OrbitFormula.Tricorn;
            if (family == "Celtic") return OrbitFormula.Celtic;
            if (family == "Phoenix") return OrbitFormula.Phoenix;
            if (family == "Newton") return OrbitFormula.Newton;
            return OrbitFormula.Polynomial;
        }

        public static int ClampImages(int images) {
            return images < MinImages ? MinImages : (images > MaxImages ? MaxImages : images);
        }

        // Writes z0 and up to 'images' images of z0 into xs, ys and returns the number of points written (1 + the
        // images). c: the constant of the Julia view (Newton: the relaxation a = 1 + c, as the shader). p: the
        // Phoenix parameter. A non-finite image is not written; it ends the orbit. xs and ys need 1 + images places.
        public static int Orbit(OrbitFormula formula, int degree, double zx, double zy, double cx, double cy,
                                double px, double py, int images, double[] xs, double[] ys) {
            if (xs == null || ys == null || xs.Length == 0 || ys.Length == 0) return 0;
            int max = Math.Min(Math.Min(xs.Length, ys.Length) - 1, Math.Max(0, images));
            xs[0] = zx; ys[0] = zy;
            int n = 1;
            double prevX = 0.0, prevY = 0.0;
            int d = Math.Max(2, degree);
            int newtonDegree = Math.Max(3, degree);
            for (int k = 0; k < max; k++) {
                double rx, ry;
                switch (formula) {
                    case OrbitFormula.BurningShip:
                        Pow(Math.Abs(zx), Math.Abs(zy), d, out rx, out ry);
                        rx += cx; ry += cy;
                        break;
                    case OrbitFormula.Tricorn:
                        Pow(zx, -zy, d, out rx, out ry);
                        rx += cx; ry += cy;
                        break;
                    case OrbitFormula.Celtic:
                        Pow(zx, zy, d, out rx, out ry);
                        rx = Math.Abs(rx) + cx; ry += cy;
                        break;
                    case OrbitFormula.Phoenix:
                        // z' = z^2 + c + p * z(-1), with z(-1) = 0 (Phoenix2D.shader).
                        rx = zx * zx - zy * zy + cx + (px * prevX - py * prevY);
                        ry = 2.0 * zx * zy + cy + (px * prevY + py * prevX);
                        break;
                    case OrbitFormula.Newton: {
                        // z' = z - a (z^d - 1) / (d z^(d-1)), a = 1 + c (Newton2D.shader).
                        Pow(zx, zy, newtonDegree - 1, out double ux, out double uy);
                        double fx = ux * zx - uy * zy - 1.0, fy = ux * zy + uy * zx;
                        if (fx * fx + fy * fy < NewtonRootSquared) return n;
                        double dx = newtonDegree * ux, dy = newtonDegree * uy;
                        double den = dx * dx + dy * dy;
                        if (den == 0.0) return n;
                        double qx = (fx * dx + fy * dy) / den, qy = (fy * dx - fx * dy) / den;
                        double ax = 1.0 + cx, ay = cy;
                        rx = zx - (ax * qx - ay * qy);
                        ry = zy - (ax * qy + ay * qx);
                        break;
                    }
                    default:
                        Pow(zx, zy, d, out rx, out ry);
                        rx += cx; ry += cy;
                        break;
                }
                if (double.IsNaN(rx) || double.IsNaN(ry) || double.IsInfinity(rx) || double.IsInfinity(ry)) return n;
                prevX = zx; prevY = zy;
                zx = rx; zy = ry;
                xs[n] = zx; ys[n] = zy;
                n++;
                if (formula != OrbitFormula.Newton && zx * zx + zy * zy > EscapeRadiusSquared) return n;
            }
            return n;
        }

        // z^n for n >= 0, by binary exponentiation.
        public static void Pow(double x, double y, int n, out double rx, out double ry) {
            if (n == 2) { rx = x * x - y * y; ry = 2.0 * x * y; return; }
            double ax = 1.0, ay = 0.0, bx = x, by = y;
            while (n > 0) {
                if ((n & 1) != 0) {
                    double t = ax * bx - ay * by;
                    ay = ax * by + ay * bx;
                    ax = t;
                }
                double s = bx * bx - by * by;
                by = 2.0 * bx * by;
                bx = s;
                n >>= 1;
            }
            rx = ax; ry = ay;
        }

        // View fractions (0..1 of the whole square view, origin bottom-left) of a point of the view plane.
        public static void ToView(ViewWindow w, double x, double y, out double u, out double v) {
            u = w.hx != 0.0 ? (x - w.CentreX) / (2.0 * w.hx) + 0.5 : 0.5;
            v = w.hy != 0.0 ? (y - w.CentreY) / (2.0 * w.hy) + 0.5 : 0.5;
        }

        // ---- order of the images: colours and numbers ----

        // Colours of the images: the first image is yellow, the last is blue (through orange and magenta).
        static readonly Color[] Stops = {
            new Color(1.00f, 0.86f, 0.20f),   // yellow
            new Color(1.00f, 0.55f, 0.15f),   // orange
            new Color(0.93f, 0.25f, 0.62f),   // magenta
            new Color(0.35f, 0.50f, 1.00f),   // blue
        };

        // Colour of point k of an orbit whose last point is 'last' (k = 0 is z0: white). One image only: yellow.
        public static Color StepColour(int k, int last) {
            if (k <= 0) return Color.white;
            float t = last > 1 ? (float)(k - 1) / (last - 1) : 0f;
            t = Mathf.Clamp01(t) * (Stops.Length - 1);
            int i = Mathf.Min((int)t, Stops.Length - 2);
            return Color.Lerp(Stops[i], Stops[i + 1], t - i);
        }

        // The points that get a number: in orbit order (z0 first), inside 'area', at least 'minDistance' from every
        // point that already has one, 'max' at most. A dense orbit (near an attracting cycle) keeps its first numbers.
        public static void PickLabels(IList<Vector2> points, Rect area, float minDistance, int max, List<int> picked) {
            picked.Clear();
            if (points == null) return;
            float d2 = minDistance * minDistance;
            for (int i = 0; i < points.Count && picked.Count < max; i++) {
                Vector2 p = points[i];
                if (!area.Contains(p)) continue;
                bool free = true;
                foreach (int j in picked) {
                    if ((points[j] - p).sqrMagnitude < d2) { free = false; break; }
                }
                if (free) picked.Add(i);
            }
        }

        // Clips the segment a-b to the rectangle (Liang-Barsky). False when no part of it is inside.
        public static bool ClipSegment(ref double ax, ref double ay, ref double bx, ref double by,
                                       double xMin, double yMin, double xMax, double yMax) {
            double dx = bx - ax, dy = by - ay;
            double t0 = 0.0, t1 = 1.0;
            if (!Clip(-dx, ax - xMin, ref t0, ref t1)) return false;
            if (!Clip(dx, xMax - ax, ref t0, ref t1)) return false;
            if (!Clip(-dy, ay - yMin, ref t0, ref t1)) return false;
            if (!Clip(dy, yMax - ay, ref t0, ref t1)) return false;
            double x0 = ax + t0 * dx, y0 = ay + t0 * dy;
            double x1 = ax + t1 * dx, y1 = ay + t1 * dy;
            ax = x0; ay = y0; bx = x1; by = y1;
            return true;
        }

        static bool Clip(double p, double q, ref double t0, ref double t1) {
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
