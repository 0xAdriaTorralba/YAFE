using System;
using System.Collections.Generic;

namespace YAFE.UI.Toolkit {

    // A place of the gallery as a window of the complex plane (BookmarkGallery.Places, without the UI types).
    public struct PlaceWindow {
        public string id;
        public bool julia, is3D;
        public double x, y, half;   // centre and half size
        public double cr, ci;       // the Julia constant of a Julia place
    }

    // A 2D view on the screen: centre and half size of its window.
    public struct ViewWindow2D {
        public bool shown;
        public double x, y, half;
    }

    // Which gallery place the view shows now ([43] phase 2b M4: the mark in the sidebar and the gallery cards).
    // A Mandelbrot place matches the Mandelbrot view, a Julia place the Julia view with the same constant c. A view
    // matches a place when the centre of the view is inside the window of the place, and the view is not much larger
    // or much smaller than the place (half size ratio from 1/16 to 4). When more places match, the smallest one wins
    // (the most specific place: Seahorse spiral inside Seahorse Valley). 3D places never match (a 3D view has no
    // window to compare).
    public static class CurrentPlace {

        public const double MaxZoomOut = 4.0;      // view half / place half
        public const double MaxZoomIn = 1.0 / 16.0;
        public const double SeedTolerance = 1e-3;  // |c - c of the place|, per component

        public static int Find(IList<PlaceWindow> places, ViewWindow2D mandelbrot, ViewWindow2D julia, double cr, double ci) {
            if (places == null) return -1;
            int best = -1;
            double bestHalf = double.MaxValue;
            for (int i = 0; i < places.Count; i++) {
                var p = places[i];
                if (p.is3D || !(p.half > 0.0)) continue;
                bool match;
                if (p.julia) {
                    match = julia.shown && Math.Abs(cr - p.cr) <= SeedTolerance && Math.Abs(ci - p.ci) <= SeedTolerance && Inside(p, julia);
                } else {
                    match = mandelbrot.shown && Inside(p, mandelbrot);
                }
                if (match && p.half < bestHalf) { best = i; bestHalf = p.half; }
            }
            return best;
        }

        static bool Inside(PlaceWindow p, ViewWindow2D v) {
            if (!(v.half > 0.0) || double.IsNaN(v.x) || double.IsNaN(v.y)) return false;
            if (Math.Abs(v.x - p.x) > p.half || Math.Abs(v.y - p.y) > p.half) return false;
            double ratio = v.half / p.half;
            return ratio <= MaxZoomOut && ratio >= MaxZoomIn;
        }
    }
}
