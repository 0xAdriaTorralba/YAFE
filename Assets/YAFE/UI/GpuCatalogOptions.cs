using System;
using System.Collections.Generic;
using UnityEngine;
using YAFE.GPU;
using YAFE.Localization;

namespace YAFE.UI {

    // Adapter from the GPU option catalog (FractalCatalog.Options) to the options panel: every 2D option is shown on
    // the 2D GPU page and every 3D option on the 3D page, so they are reachable by touch as well as by shortcut.
    // Each row reads and writes the live fractal objects of the page (FractalGPU setters, RaymarchController fields).
    public static class GpuCatalogOptions {

        static bool registered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RegisterAll() {
            if (registered) return;
            registered = true;
            foreach (var option in FractalCatalog.Options) {
                var o = option;
                if (o.Scope == "2D") OptionsPanelRegistry.Register(YafePage.Gpu2D, root => Make2D(o, root));
                else if (o.Scope == "3D") OptionsPanelRegistry.Register(YafePage.Gpu3D, root => Make3D(o, root));
            }
        }

        // "Deep zoom (Auto / On / Off)" -> "Deep zoom": the choices are in the control itself.
        public static string ShortLabel(string label) {
            if (string.IsNullOrEmpty(label)) return label;
            int i = label.IndexOf(" (", StringComparison.Ordinal);
            return i > 0 ? label.Substring(0, i) : label;
        }

        static string Id(GpuOption o) { return "gpu:" + o.Scope + ":" + o.Name; }

        // ---- 2D ----

        static OptionDescriptor Make2D(GpuOption o, Transform root) {
            var m = root != null ? root.GetComponentInChildren<MandelbrotGPU>(true) : null;
            var j = root != null ? root.GetComponentInChildren<JuliaGPU>(true) : null;
            if (m == null || j == null) return null;
            Func<Fractal2DSettings> s = () => m.Settings;
            string label = ShortLabel(o.Label);
            switch (o.Name) {
                case "deepZoomMode":
                    return Options.Dropdown(Id(o), label, () => Enum.GetNames(typeof(DeepZoomMode)),
                        () => (int)s().deepZoom,
                        i => { m.SetDeepZoomMode((DeepZoomMode)i); j.SetDeepZoomMode((DeepZoomMode)i); },
                        () => FractalCatalog.FindFamily(s().family).SupportsDeepZoom);
                case "paletteOffset":
                    return Options.Slider(Id(o), label, o.Min, o.Max, false, () => s().paletteOffset,
                        v => SetPalette(m, j, v, s().paletteScale, s().cycleSpeed), null, () => !Legacy(s()));
                case "paletteScale": {
                    var opt = Options.Slider(Id(o), label, o.Min, o.Max, false, () => s().paletteScale,
                        v => SetPalette(m, j, s().paletteOffset, v, s().cycleSpeed), null, () => !Legacy(s()));
                    opt.format = "0.000";
                    return opt;
                }
                case "cycleSpeed":
                    return Options.Slider(Id(o), label, o.Min, o.Max, false, () => s().cycleSpeed,
                        v => SetPalette(m, j, s().paletteOffset, s().paletteScale, v), null, () => !Legacy(s()));
                case "insideMode": {
                    var opt = Options.Dropdown(Id(o), label, () => new[] { "Black", "Solid colour", "Orbit" },
                        () => (int)s().inside,
                        i => { m.SetInsideMode((InsideMode)i); j.SetInsideMode((InsideMode)i); });
                    opt.display = mode => Loc.T(mode == "Solid colour" ? "Solid|inside" : mode);
                    return opt;
                }
                case "trapAngle":
                    return Options.Slider(Id(o), label, o.Min, o.Max, true, () => s().trapAngleDegrees,
                        v => { m.SetTrapAngle(v); j.SetTrapAngle(v); }, null,
                        () => FractalCatalog.FindColorMode(s().colorMode).Kind == ColorModeKind.OrbitTrapLine);
                case "phoenixP":
                    return Options.Slider(Id(o), label, o.Min, o.Max, false, () => s().phoenixP.x,
                        v => { var p = new Vector2(v, s().phoenixP.y); m.SetPhoenixP(p); j.SetPhoenixP(p); }, null,
                        () => FractalCatalog.FindFamily(s().family).Formula == Formula2D.Phoenix);
                default:
                    Debug.LogWarning("[GpuCatalogOptions] no panel row for 2D option " + o.Name);
                    return null;
            }
        }

        static bool Legacy(Fractal2DSettings s) {
            return FractalCatalog.FindColorMode(s.colorMode).IsLegacy;
        }

        static void SetPalette(FractalGPU m, FractalGPU j, float offset, float scale, float speed) {
            m.SetPalette(offset, scale, speed);
            j.SetPalette(offset, scale, speed);
        }

        // ---- 3D ----

        // Same levels as the F shortcut in Fractal3D.
        static readonly float[] FogLevels = { 0f, 0.04f, 0.15f };

        // The 3D page has one RaymarchController per camera ("Mandelbulb Camera" and the inactive
        // "Mandelbulb Camera iOS"). The rows act on the one that renders now, the same one whose Fractal3D
        // handles the H/O/F/C/V/[ ]/, . shortcuts, so they are resolved at every read and write. While the page is closed
        // it is the one that renders when the page opens.
        public static RaymarchController ActiveRaymarch(Transform root) {
            RaymarchController fallback = null;
            var all = root != null ? root.GetComponentsInChildren<RaymarchController>(true)
                                   : UnityEngine.Object.FindObjectsByType<RaymarchController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var c in all) {
                if (c == null) continue;
                if (c.isActiveAndEnabled) return c;
                if (fallback == null || (c.gameObject.activeSelf && !fallback.gameObject.activeSelf)) fallback = c;
            }
            return fallback;
        }

        static OptionDescriptor Make3D(GpuOption o, Transform root) {
            if (ActiveRaymarch(root) == null) return null;
            Func<RaymarchController> R = () => ActiveRaymarch(root);
            string label = ShortLabel(o.Label);
            switch (o.Name) {
                case "softShadows":
                    return Options.Toggle(Id(o), label, () => R().softShadows, v => R().softShadows = v);
                case "ambientOcclusion":
                    return Options.Toggle(Id(o), label, () => R().ambientOcclusion, v => R().ambientOcclusion = v);
                case "adaptiveQuality":
                    return Options.Toggle(Id(o), "Adaptive quality", () => R().adaptiveQuality, v => R().adaptiveQuality = v);
                case "fog": {
                    var opt = Options.Dropdown(Id(o), label, () => new[] { "Off", "Light", "Dense" },
                        () => NearestFog(R().fogDensity), i => R().fogDensity = FogLevels[Mathf.Clamp(i, 0, FogLevels.Length - 1)]);
                    opt.display = level => Loc.T(level + "|fog");
                    return opt;
                }
                case "palette3D":
                    return Options.Dropdown(Id(o), "Colour", Palette3DNames,
                        () => Mathf.Clamp(R().colorMode, 0, FractalCatalog.Palettes.Length), i => R().colorMode = i);
                case "epsilonScale": {
                    var opt = Options.Slider(Id(o), "Surface epsilon", o.Min, o.Max, false, () => R().epsilonScale,
                        v => R().epsilonScale = Mathf.Clamp(v, o.Min, o.Max));
                    opt.format = "0.000";
                    return opt;
                }
                case "fractalParameter":
                    return Options.Slider(Id(o), "Fractal parameter", o.Min, o.Max, false,
                        () => GetFractalParameter(R()), v => SetFractalParameter(R(), v),
                        null, () => HasFractalParameter(R()));
                default:
                    Debug.LogWarning("[GpuCatalogOptions] no panel row for 3D option " + o.Name);
                    return null;
            }
        }

        static IList<string> Palette3DNames() {
            var names = new List<string> { "Classic" };
            foreach (var p in FractalCatalog.Palettes) names.Add(p.Name);
            return names;
        }

        static int NearestFog(float density) {
            int best = 0;
            for (int i = 1; i < FogLevels.Length; i++) {
                if (Mathf.Abs(FogLevels[i] - density) < Mathf.Abs(FogLevels[best] - density)) best = i;
            }
            return best;
        }

        // The power of the Mandelbulb types is the Degree slider; the other types have one shape parameter.
        static bool HasFractalParameter(RaymarchController r) {
            string k = FractalCatalog.Get3D(r.type).Keyword;
            return k == "_FRACTAL_MANDELBOX" || k == "_FRACTAL_KIFS" || k == "_FRACTAL_QUATJULIA";
        }

        static float GetFractalParameter(RaymarchController r) {
            switch (FractalCatalog.Get3D(r.type).Keyword) {
                case "_FRACTAL_MANDELBOX": return r.mandelboxScale;
                case "_FRACTAL_KIFS": return r.kifsAngle;
                case "_FRACTAL_QUATJULIA": return r.quaternionC.x;
                default: return 0f;
            }
        }

        // Same limits as the , / . shortcut in Fractal3D.
        static void SetFractalParameter(RaymarchController r, float v) {
            switch (FractalCatalog.Get3D(r.type).Keyword) {
                case "_FRACTAL_MANDELBOX":
                    v = Mathf.Clamp(v, -3f, 3f);
                    if (Mathf.Abs(v) < 1.05f) v = v < 0f ? -1.05f : 1.05f;
                    r.mandelboxScale = v;
                    break;
                case "_FRACTAL_KIFS":
                    r.kifsAngle = v;
                    break;
                case "_FRACTAL_QUATJULIA":
                    r.quaternionC.x = Mathf.Clamp(v, -1f, 1f);
                    break;
            }
        }
    }
}
