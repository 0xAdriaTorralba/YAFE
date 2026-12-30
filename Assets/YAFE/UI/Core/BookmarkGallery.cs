using System.Collections.Generic;

namespace YAFE.UI {

    // One built-in place of the gallery.
    public sealed class GalleryPlace {
        public string id;            // also the name of the thumbnail asset (Resources/YAFEBookmarks/<id>)
        public string name;
        public string description;   // one short line for the list

        public bool is3D;            // opens the 3D page
        public bool julia;           // a Julia set: the place is the Julia view with the constant (cr, ci)

        // 2D: the visible window in the complex plane, as centre and half size.
        public double x, y, half;
        public double cr, ci;        // Julia constant. For a Mandelbrot place: a point of the place, for the Julia view.
        public int iterations;

        // 3D
        public string type3D;
        public int degree;
        public float[] position;     // x, y, z
        public float[] rotation;     // quaternion x, y, z, w
    }

    // Gallery of famous places. Each place becomes a ViewLinkState, so it opens the same way as a shared link.
    //
    // The two 2D pages do not use the same zoom value:
    //   CPU 2D: the zoom value is the half size of the window (window = centre +- zoom).
    //   GPU 2D: the shader draws centre +- zoom / 2, so the zoom value is two times the half size. The page
    //           limits the zoom value to 2, thus it cannot show a window with a half size above 1.
    // A place whose window does not fit the GPU page (the full Julia sets) opens on the CPU page.
    public static class BookmarkGallery {

        public const string Family = "Polynomial";
        public const string Algorithm = "Escape Algorithm";
        public const string CpuColormap = "Ultra Fractal";
        public const string GpuColormap = "Smooth Ultra (gradient)";
        public const int Degree2D = 2;
        public const double GpuMaxHalfSize = 1.0;

        static readonly GalleryPlace[] places = {
            new GalleryPlace {
                id = "seahorse-valley", name = "Seahorse Valley",
                description = "Mandelbrot set: the valley between the main cardioid and the period-2 disc.",
                x = -0.7453, y = 0.1127, half = 0.0325, cr = -0.7453, ci = 0.1127, iterations = 600
            },
            new GalleryPlace {
                id = "elephant-valley", name = "Elephant Valley",
                description = "Mandelbrot set: the elephant trunks near the cusp of the cardioid at 0.25.",
                x = 0.2925, y = 0.0149, half = 0.02, cr = 0.2925, ci = 0.0149, iterations = 600
            },
            new GalleryPlace {
                id = "mini-mandelbrot", name = "Mini-Mandelbrot",
                description = "Mandelbrot set: the period-3 copy on the real axis, near −1.75.",
                x = -1.7625, y = 0.0, half = 0.04, cr = -1.7549, ci = 0.0, iterations = 400
            },
            new GalleryPlace {
                id = "seahorse-spiral", name = "Seahorse spiral",
                description = "Mandelbrot set: a spiral tail deep in Seahorse Valley.",
                x = -0.7436439, y = 0.1318259, half = 0.0015, cr = -0.7436439, ci = 0.1318259, iterations = 1000
            },
            new GalleryPlace {
                id = "douady-rabbit", name = "Douady rabbit", julia = true,
                description = "Julia set of c = −0.1226 + 0.7449i: three regions meet at each point.",
                x = 0.0, y = 0.0, half = 1.5, cr = -0.122561, ci = 0.744862, iterations = 400
            },
            new GalleryPlace {
                id = "dendrite", name = "Dendrite", julia = true,
                description = "Julia set of c = i: a tree with no inside.",
                x = 0.0, y = 0.0, half = 1.5, cr = 0.0, ci = 1.0, iterations = 400
            },
            new GalleryPlace {
                id = "siegel-disk", name = "Siegel disk", julia = true,
                description = "Julia set of c = −0.3905 − 0.5868i: rotation by the golden mean.",
                x = 0.0, y = 0.0, half = 1.5, cr = -0.390541, ci = -0.586788, iterations = 1000
            },
            new GalleryPlace {
                id = "basilica", name = "Basilica", julia = true,
                description = "Julia set of c = −1: the centre of the period-2 disc.",
                x = 0.0, y = 0.0, half = 1.7, cr = -1.0, ci = 0.0, iterations = 300
            },
            new GalleryPlace {
                id = "mandelbulb", name = "Mandelbulb", is3D = true,
                description = "3D: the power-8 Mandelbulb, seen from above its side.",
                type3D = "Mandelbulb", degree = 8,
                // The camera looks at the origin from a distance of 3.1: the whole bulb is in a 16:9 view.
                position = new[] { 1.7415f, 1.29f, -2.2188f },
                rotation = new[] { 0.20116f, -0.31914f, 0.06952f, 0.9235f }
            }
        };

        public static IReadOnlyList<GalleryPlace> Places { get { return places; } }

        public static GalleryPlace Find(string id) {
            foreach (var p in places) {
                if (p.id == id) return p;
            }
            return null;
        }

        // True when the place opens on the GPU 2D page. Since [43] G2 the GPU page zooms out to half size 2, but wider
        // places (the whole Julia sets) still open on the CPU page, as before (GpuMaxHalfSize stays 1).
        public static bool FitsGpu(GalleryPlace place) {
            return place != null && !place.is3D && place.half <= GpuMaxHalfSize;
        }

        // The page that opens the place for a user on currentPage (a ViewLinkState page, or 0 for the welcome page).
        // A 2D place stays on the current 2D page when that page can show it; from other pages it opens on the GPU page.
        public static int PageFor(GalleryPlace place, int currentPage) {
            if (place == null) return 0;
            if (place.is3D) return ViewLinkState.PageGpu3D;
            if (!FitsGpu(place)) return ViewLinkState.PageCpu2D;
            return currentPage == ViewLinkState.PageCpu2D ? ViewLinkState.PageCpu2D : ViewLinkState.PageGpu2D;
        }

        // The zoom value of a page for a window with this half size (see the note at the top).
        public static double ZoomValue(int page, double half) {
            return page == ViewLinkState.PageGpu2D ? 2.0 * half : half;
        }

        // The view of the place on a page from PageFor, or null when the page cannot show it.
        public static ViewLinkState StateFor(GalleryPlace place, int page) {
            if (place == null) return null;
            if (place.is3D) {
                if (page != ViewLinkState.PageGpu3D) return null;
                return new ViewLinkState {
                    page = page, type3D = place.type3D, degree = place.degree,
                    position = (float[])place.position.Clone(), rotation = (float[])place.rotation.Clone()
                };
            }
            if (page != ViewLinkState.PageCpu2D && !(page == ViewLinkState.PageGpu2D && FitsGpu(place))) return null;
            var s = new ViewLinkState {
                page = page,
                juliaView = place.julia,
                family = Family,
                algorithm = Algorithm,
                colormap = page == ViewLinkState.PageCpu2D ? CpuColormap : GpuColormap,
                iterations = place.iterations,
                degree = Degree2D,
                cr = place.cr,
                ci = place.ci
            };
            double zoom = ZoomValue(page, place.half);
            if (place.julia) {
                s.jx = place.x; s.jy = place.y; s.jz = zoom;
            } else {
                s.mx = place.x; s.my = place.y; s.mz = zoom;
            }
            return s;
        }
    }
}
