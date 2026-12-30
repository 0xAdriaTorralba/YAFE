using System;
using System.Collections.Generic;
using UnityEngine;
using YAFE.GPU;
using YAFE.Localization;

namespace YAFE.UI {

    // Presentation hints of the built-in option rows for the UI Toolkit shell ([43] phase 2b M2): the layout of the
    // approved mockups (docs/design).
    //  2D View:   FRACTAL (Family, Algorithm), ORBIT IMAGE block (Exposure, Gamma, Stop accumulation; orbit modes only),
    //             Iterations, Degree (stepper), Escape threshold.
    //  2D Colour: COLOUR MODE swatch strip, Save palette (only for the palette of a link), Palette offset, Palette density, Colour cycling (play / pause),
    //             Inside (segmented), Edit palettes (row with a chevron).
    //  3D Shape:  TYPE picture grid, Iterations, Power (stepper), Rotate the camera.
    //  3D Light:  Soft shadows, Ambient occlusion, Fog (segmented), Colour.
    public static class ShellHints {

        public static void Apply(YafePage page, IList<OptionDescriptor> list) {
            if (list == null) return;
            bool d3 = page == YafePage.Gpu3D;
            foreach (var d in list) {
                if (d == null || d.hints != null || d.id == null) continue;
                d.hints = d3 ? For3D(d) : For2D(d);
            }
        }

        static OptionHints H(int order, string group = null, OptionStyle style = OptionStyle.Default, string label = null,
                             OptionSection? tab = null, bool inset = false) {
            return new OptionHints { order = order, group = group, style = style, label = label, tab = tab, inset = inset };
        }

        static OptionHints For2D(OptionDescriptor d) {
            switch (d.id) {
                case "dropdown:Family Dropdown": return H(10, "Fractal");
                case "dropdown:Rendering Algorithm Dropdown": return H(20, "Fractal", label: "Algorithm");
                case "buddhabrot:exposure": return H(30, "Orbit image", tab: OptionSection.View, inset: true);
                case "buddhabrot:gamma": return H(31, "Orbit image", tab: OptionSection.View, inset: true);
                case "buddhabrot:stop": return H(32, "Orbit image", tab: OptionSection.View, inset: true);
                case "slider:Max Iterations Slider": return H(40, label: "Iterations");
                case "slider:Degree Slider": return H(50, style: OptionStyle.Stepper, label: "Degree");
                case "slider:Threshold Slider": { var h = H(60, tab: OptionSection.View); h.format = "0.0"; return h; }
                case "dropdown:Colormap Dropdown": {
                    var h = H(10, "Colour mode", OptionStyle.Swatches);
                    h.noLabel = true;
                    h.thumbnail = (i, name) => Swatches.ColourMode(name);
                    h.shortName = Swatches.ShortName;
                    // Gradients first, then the saved palettes, the orbit traps and the legacy Sin / Cos / Tan.
                    h.rank = Swatches.ColourModeRank;
                    h.note = "Swipe for orbit traps and Sin / Cos / Tan.";
                    h.noteTouchOnly = true;
                    return h;
                }
                case PaletteRuntime.SaveRowId: return H(15);
                case "gpu:2D:paletteOffset": { var h = H(20); h.format = "0.00"; return h; }
                case "gpu:2D:paletteScale": { var h = H(30); h.format = "0.000"; return h; }
                case "gpu:2D:cycleSpeed": return H(40, style: OptionStyle.PlayPause, label: "Colour cycling");
                case "gpu:2D:insideMode": return H(50, style: OptionStyle.Segmented, label: "Inside");
                case "gpu:2D:trapAngle": return H(55);
                case "palettes:edit": return H(90, style: OptionStyle.Nav, label: "Edit palettes");
                case "orbit:show": return H(70, "Orbit");
                case "orbit:mode": return H(71, "Orbit", OptionStyle.Segmented, inset: true);
                case "orbit:images": return H(72, "Orbit", inset: true);
                default: return null;
            }
        }

        static OptionHints For3D(OptionDescriptor d) {
            switch (d.id) {
                case "dropdown:Type Dropdown": {
                    var h = H(10, "Type", OptionStyle.Grid);
                    h.noLabel = true;
                    h.thumbnail = (i, name) => Swatches.Type3D(name);
                    return h;
                }
                case "slider:Max Iters Slider": return H(20, label: "Iterations");
                case "slider:IFS Slider": return H(25);
                case "slider:Degree Slider": return H(30, style: OptionStyle.Stepper, label: "Power");
                case "gpu:3D:fractalParameter": return H(35);
                case "toggle:Automatic Cam Toggle": return H(40, label: "Rotate the camera");
                case "gpu:3D:softShadows": return H(10);
                case "gpu:3D:ambientOcclusion": return H(20);
                case "gpu:3D:fog": return H(30, style: OptionStyle.Segmented, label: "Fog");
                case "gpu:3D:palette3D": return H(40, label: "Colour");
                default: return null;
            }
        }
    }

    // Pictures of the choices: colour-mode gradients (from the palettes the GPU uses) and 3D type thumbnails.
    public static class Swatches {

        const int Width = 96;
        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        // Another number when the picture of a name is not valid any more (Forget).
        public static int Version { get; private set; }

        // Drops the picture of a colour mode. A row can still show it until its next update.
        public static void Forget(string name) {
            if (!cache.TryGetValue(name, out var tex)) return;
            cache.Remove(name);
            Version++;
            if (tex != null) UnityEngine.Object.Destroy(tex, 1f);
        }

        // "Smooth Ultra (gradient)" -> "Ultra", "Colormap 1 (Sin)" -> "Sin", "Orbit Trap (point)" -> "Trap point".
        public static string ShortName(string name) {
            if (string.IsNullOrEmpty(name)) return name;
            string n = name;
            if (n.StartsWith("Colormap ", StringComparison.Ordinal) && n.EndsWith(")", StringComparison.Ordinal)) {
                int open = n.IndexOf('(');
                if (open > 0) return n.Substring(open + 1, n.Length - open - 2);
            }
            if (n.StartsWith("Orbit Trap (", StringComparison.Ordinal)) return "Trap " + n.Substring(12).TrimEnd(')');
            if (n.StartsWith(FractalCatalog.CustomPalettePrefix, StringComparison.Ordinal)) n = n.Substring(FractalCatalog.CustomPalettePrefix.Length);
            if (n.StartsWith("Smooth ", StringComparison.Ordinal)) n = n.Substring(7);
            n = n.Replace(" (gradient)", "");
            return n;
        }

        // The short name in the language in use. A saved palette keeps the name that the user gave it.
        public static string ShownName(string name) {
            string n = ShortName(name);
            bool own = name != null && (name.StartsWith(FractalCatalog.CustomPalettePrefix, StringComparison.Ordinal) || !PaletteRuntime.IsBuiltInName(name));
            return own ? n : Loc.T(n);
        }

        // Display rank of a colour mode (GPU colour modes and CPU colormaps): gradients first (Fire, Ultra, Ocean, Rainbow,
        // Grayscale, then the others), the saved palettes, the orbit traps, then the legacy Sin / Cos / Tan (mockup d).
        public static int ColourModeRank(string name) {
            if (string.IsNullOrEmpty(name)) return 999;
            if (name.StartsWith("Colormap ", StringComparison.Ordinal)) {
                if (name.EndsWith("(Sin)", StringComparison.Ordinal)) return 400;
                if (name.EndsWith("(Cos)", StringComparison.Ordinal)) return 401;
                if (name.EndsWith("(Tan)", StringComparison.Ordinal)) return 402;
                return 403;
            }
            if (name.StartsWith("Orbit Trap", StringComparison.Ordinal)) return name.Contains("line") ? 301 : 300;
            if (name.StartsWith(FractalCatalog.CustomPalettePrefix, StringComparison.Ordinal)) return 200;
            if (!PaletteRuntime.IsBuiltInName(name)) {
                var store = PaletteStore.Instance;
                if (store != null && store.IndexOf(name) >= 0) return 200;
                if (PaletteRuntime.IsTemporary(name)) return 200;
            }
            string[] preferred = { "Fire", "Ultra", "Ocean", "Rainbow", "Gray" };
            for (int i = 0; i < preferred.Length; i++) if (name.IndexOf(preferred[i], StringComparison.OrdinalIgnoreCase) >= 0) return 100 + i;
            return 150;
        }

        // A horizontal gradient of the colour mode: its palette, or the repeating rainbow of the legacy Sin / Cos / Tan.
        public static Texture ColourMode(string name) {
            if (string.IsNullOrEmpty(name)) return null;
            if (cache.TryGetValue(name, out var tex) && tex != null) return tex;
            ColorMode2D mode = null;
            try { mode = FractalCatalog.FindColorMode(name); } catch (Exception) { }
            var px = new Color32[Width * 2];
            for (int x = 0; x < Width; x++) {
                float t = x / (Width - 1f);
                Color c;
                if (mode != null && (mode.Kind == ColorModeKind.LegacySin || mode.Kind == ColorModeKind.LegacyCos || mode.Kind == ColorModeKind.LegacyTan)) {
                    float cycles = mode.Kind == ColorModeKind.LegacySin ? 4f : mode.Kind == ColorModeKind.LegacyCos ? 6f : 9f;
                    c = Color.HSVToRGB(Mathf.Repeat(t * cycles * 0.5f, 1f), 0.75f, 1f);
                } else {
                    var palette = FractalCatalog.FindPalette(mode != null ? mode.PaletteName : name);
                    c = PaletteLibrary.Evaluate(palette, t);
                }
                px[x] = px[x + Width] = c;
            }
            tex = new Texture2D(Width, 2, TextureFormat.RGBA32, false) { name = "tk-swatch-" + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            cache[name] = tex;
            return tex;
        }

        // The thumbnail of a 3D type (renders of the app, Resources/YafeToolkit/Types/<key>).
        public static Texture Type3D(string name) {
            string key = TypeKey(name);
            return key != null ? Resources.Load<Texture2D>("YafeToolkit/Types/" + key) : null;
        }

        public static string TypeKey(string name) {
            switch (name) {
                case "Mandelbulb": return "mandelbulb";
                case "Sierpinski": return "sierpinski";
                case "Menger Sponge": return "menger";
                case "Mandelbox": return "mandelbox";
                case "Quaternion Julia": return "quatjulia";
                case "Kaleidoscopic IFS": return "kifs";
                default: return null;
            }
        }
    }
}
