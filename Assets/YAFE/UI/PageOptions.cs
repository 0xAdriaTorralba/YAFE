using UnityEngine;

namespace YAFE.UI {

    /// <summary>
    /// The option models of the pages. Everything outside the page (option rows, shared links, saved settings,
    /// palettes) reads and changes the parameters of a page here.
    /// </summary>
    public static class PageOptions {

        /// The options of a 2D page, or null. Only the CPU page has CpuOptions, only the GPU page GpuOptions.
        public static FractalOptions2D For2D(Transform page) {
            var listener = page != null ? page.GetComponentInChildren<ParametersListener2D>(true) : null;
            return listener != null ? listener.Options : null;
        }

        /// The options of the camera that renders the 3D page, or null.
        public static FractalOptions3D For3D(Transform page) {
            var raymarch = page != null ? GpuCatalogOptions.ActiveRaymarch(page) : null;
            var fractal = raymarch != null ? raymarch.GetComponent<Fractal3D>() : null;
            return fractal != null ? fractal.Options : null;
        }
    }
}
