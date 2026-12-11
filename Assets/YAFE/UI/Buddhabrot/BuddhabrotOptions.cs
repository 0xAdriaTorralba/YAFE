using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YAFE.Compute;

namespace YAFE.UI {

    /// <summary>
    /// Options rows of the orbit images on the CPU 2D page, registered with <see cref="OptionsPanelRegistry"/>: exposure,
    /// gamma, and a button that ends the running accumulation. They show (under "More") only while the Mandelbrot
    /// view is in an orbit mode. When the panel is built, the first row also adds the orbit modes ("Buddhabrot",
    /// "Anti-Buddhabrot", "Nebulabrot") to the "Rendering Algorithm" dropdown: FractalParametersListener fills it from
    /// FractalKernel.AlgorithmNames in its Awake, before the panel is built, and the scene is not changed. Shared view
    /// links store the dropdown text (key "alg"), so a link restores the orbit mode.
    /// </summary>
    public static class BuddhabrotOptions {

        public const string AlgorithmDropdown = "Rendering Algorithm Dropdown";
        public const float MinExposure = -4f, MaxExposure = 4f, MinGamma = 0.5f, MaxGamma = 4f;

        static bool registered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RegisterAll() {
            if (registered) return;
            registered = true;
            OptionsPanelRegistry.Register(YafePage.Cpu2D, Exposure);
            OptionsPanelRegistry.Register(YafePage.Cpu2D, Gamma);
            OptionsPanelRegistry.Register(YafePage.Cpu2D, Stop);
        }

        /// <summary>The Mandelbrot view of the CPU page.</summary>
        public static MandelbrotCPU View(Transform root) {
            var view = root != null ? root.GetComponentInChildren<MandelbrotCPU>(true) : null;
            return view != null ? view : Object.FindFirstObjectByType<MandelbrotCPU>(FindObjectsInactive.Include);
        }

        /// <summary>True while the view renders orbit images (the rows show).</summary>
        public static bool InOrbitMode(MandelbrotCPU view) {
            return view != null && view.OrbitModeOf(view.fp.algorithm) != BuddhabrotMode.None;
        }

        static OptionDescriptor Exposure(Transform root) {
            var view = View(root);
            if (view == null) return null;
            EnsureAlgorithmEntries(root, view);
            var opt = Options.Slider("buddhabrot:exposure", "Exposure", MinExposure, MaxExposure, false,
                                     () => view.OrbitTone.Exposure,
                                     v => view.SetBuddhabrotTone(v, view.OrbitTone.Gamma),
                                     null, () => InOrbitMode(view));
            opt.format = "+0.0;-0.0;0.0";
            return opt;
        }

        static OptionDescriptor Gamma(Transform root) {
            var view = View(root);
            if (view == null) return null;
            var opt = Options.Slider("buddhabrot:gamma", "Gamma", MinGamma, MaxGamma, false,
                                     () => view.OrbitTone.Gamma,
                                     v => view.SetBuddhabrotTone(view.OrbitTone.Exposure, v),
                                     null, () => InOrbitMode(view));
            opt.format = "0.00";
            return opt;
        }

        static OptionDescriptor Stop(Transform root) {
            var view = View(root);
            if (view == null) return null;
            return Options.Button("buddhabrot:stop", "Stop accumulation", () => view.StopBuddhabrot(), null,
                                  () => InOrbitMode(view) && view.BuddhabrotRunning);
        }

        /// <summary>
        /// Adds the orbit modes to the algorithm dropdown under <paramref name="root"/> (once) and selects the
        /// algorithm of the view. False when the page has no such dropdown.
        /// </summary>
        public static bool EnsureAlgorithmEntries(Transform root, Fractal view) {
            var t = OptionsPanelBindings.FindDeep(root, AlgorithmDropdown);
            var d = t != null ? t.GetComponent<TMP_Dropdown>() : null;
            return EnsureAlgorithmEntries(d, view != null ? view.fp.algorithm : null);
        }

        public static bool EnsureAlgorithmEntries(TMP_Dropdown dropdown, string current) {
            if (dropdown == null) return false;
            var missing = new List<string>();
            foreach (var name in BuddhabrotModes.Names) {
                if (dropdown.options.FindIndex(o => o.text == name) < 0) missing.Add(name);
            }
            if (missing.Count > 0) dropdown.AddOptions(missing);
            // FractalParametersListener shows the first entry when the algorithm of the view is not in its list.
            int index = string.IsNullOrEmpty(current) ? -1 : dropdown.options.FindIndex(o => o.text == current);
            if (index >= 0 && index != dropdown.value) {
                dropdown.SetValueWithoutNotify(index);
                dropdown.RefreshShownValue();
            }
            return true;
        }
    }
}
