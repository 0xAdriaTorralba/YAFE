using System;
using System.Collections.Generic;

namespace YAFE.UI {

    // Task groups of the options panel, in the order the panel shows them (frequent tasks first).
    public enum OptionSection { View = 0, Colour = 1, Compute = 2, Export = 3, Share = 4, More = 5 }

    // Puts each options-panel row (by its descriptor id) into a task group. Rows of other features register with
    // OptionsPanelRegistry under their own ids; a row this table does not know goes to "More".
    public static class OptionSections {

        public static readonly OptionSection[] Order = {
            OptionSection.View, OptionSection.Colour, OptionSection.Compute, OptionSection.Export, OptionSection.Share, OptionSection.More
        };

        public static string Title(OptionSection s) {
            switch (s) {
                case OptionSection.View: return "View";
                case OptionSection.Colour: return "Colour";
                case OptionSection.Compute: return "Compute";
                case OptionSection.Export: return "Export";
                case OptionSection.Share: return "Share & bookmarks";
                default: return "More";
            }
        }

        // Advanced groups start folded; the panel remembers a change for the rest of the session.
        public static bool FoldedByDefault(OptionSection s) {
            return s == OptionSection.Compute || s == OptionSection.More;
        }

        static readonly Dictionary<string, OptionSection> exact = new Dictionary<string, OptionSection>(StringComparer.Ordinal) {
            // 2D pages (OptionsPanelBindings.Build2D)
            { "dropdown:Family Dropdown", OptionSection.View },
            { "dropdown:Rendering Algorithm Dropdown", OptionSection.View },
            { "slider:Max Iterations Slider", OptionSection.View },
            { "slider:Degree Slider", OptionSection.View },
            { "orbit:show", OptionSection.View },
            { "orbit:images", OptionSection.View },
            { "orbit:mode", OptionSection.View },
            { "toggle:Smooth Toggle", OptionSection.View },
            { "dropdown:Colormap Dropdown", OptionSection.Colour },
            { "slider:Threshold Slider", OptionSection.Compute },
            { "slider:Detail Slider", OptionSection.Compute },
            { "toggle:Parallel Toggle", OptionSection.Compute },
            { "dropdown:Format Mandelbrot Dropdown", OptionSection.Export },
            { "button:Save Mandelbrot Button", OptionSection.Export },
            { "dropdown:Format Julia Dropdown", OptionSection.Export },
            { "button:Save Julia Button", OptionSection.Export },
            // 3D page (OptionsPanelBindings.Build3D)
            { "dropdown:Type Dropdown", OptionSection.View },
            { "slider:Max Iters Slider", OptionSection.View },
            { "slider:IFS Slider", OptionSection.View },
            { "toggle:Automatic Cam Toggle", OptionSection.View },
            { "dropdown:Resolution Dropdown", OptionSection.Compute },
            { "dropdown:Detail Dropdown", OptionSection.Compute },
            { "button:Save Button", OptionSection.Export },
            // GPU catalog (GpuCatalogOptions, ids "gpu:<scope>:<name>")
            { "gpu:2D:phoenixP", OptionSection.View },
            { "gpu:2D:paletteOffset", OptionSection.Colour },
            { "gpu:2D:paletteScale", OptionSection.Colour },
            { "gpu:2D:cycleSpeed", OptionSection.Colour },
            { "gpu:2D:insideMode", OptionSection.Colour },
            { "gpu:2D:trapAngle", OptionSection.Colour },
            { "gpu:2D:deepZoomMode", OptionSection.Compute },
            { "gpu:3D:fractalParameter", OptionSection.View },
            { "gpu:3D:palette3D", OptionSection.Colour },
            { "gpu:3D:softShadows", OptionSection.Colour },
            { "gpu:3D:ambientOcclusion", OptionSection.Colour },
            { "gpu:3D:fog", OptionSection.Colour },
            { "gpu:3D:adaptiveQuality", OptionSection.Compute },
            { "gpu:3D:epsilonScale", OptionSection.Compute },
            // Buddhabrot (orbit images): the tone of the image is colour; stopping the accumulation is compute.
            { "buddhabrot:exposure", OptionSection.Colour },
            { "buddhabrot:gamma", OptionSection.Colour },
            { "buddhabrot:stop", OptionSection.Compute },
        };

        static readonly KeyValuePair<string, OptionSection>[] prefixes = {
            new KeyValuePair<string, OptionSection>("export:", OptionSection.Export),
            new KeyValuePair<string, OptionSection>("share:", OptionSection.Share),
            new KeyValuePair<string, OptionSection>("bookmarks:", OptionSection.Share),
            new KeyValuePair<string, OptionSection>("palettes:", OptionSection.Colour),
            new KeyValuePair<string, OptionSection>("buddhabrot:", OptionSection.Compute),
        };

        // The group of a row. Headers ("header:...") belong to no group: the panel draws its own group headers.
        public static OptionSection? SectionFor(string id) {
            if (string.IsNullOrEmpty(id)) return OptionSection.More;
            if (id.StartsWith("header:", StringComparison.Ordinal)) return null;
            if (exact.TryGetValue(id, out var s)) return s;
            foreach (var p in prefixes) {
                if (id.StartsWith(p.Key, StringComparison.Ordinal)) return p.Value;
            }
            return OptionSection.More;
        }

        // Order inside a group: lower first; equal ranks keep the order of registration.
        public static int Rank(string id) {
            switch (id) {
                case "dropdown:Family Dropdown": return -40;
                case "dropdown:Type Dropdown": return -40;
                case "dropdown:Rendering Algorithm Dropdown": return -30;
                case "dropdown:Colormap Dropdown": return -20;
                case "gpu:3D:palette3D": return -20;
                case "palettes:save": return -15;   // under the colormaps, over "Edit palettes"
                case "palettes:edit": return -10;
                case "share:view": return -10;
                case "export:resolution": return -10;   // first: it applies to every export button below it
                default: return 0;
            }
        }

        // Shorter text for long labels; the group title gives the context. The row object keeps its full name.
        public static string DisplayLabel(string id, string label) {
            switch (id) {
                case "gpu:2D:cycleSpeed": return "Cycle speed";
                case "slider:Max Iterations Slider": return "Iterations";
                case "slider:Max Iters Slider": return "Iterations";
                case "slider:Degree Slider": return "Degree";
                case "dropdown:Format Mandelbrot Dropdown": return "Mandelbrot";
                case "dropdown:Format Julia Dropdown": return "Julia";
                case "export:resolution": return "Resolution";
                case "gpu:2D:insideMode": return "Inside colour";
                case "gpu:3D:fractalParameter": return "Parameter";
                default: return label;
            }
        }

        // Sorts rows into groups: (group, rows) in panel order, empty groups left out.
        public static List<KeyValuePair<OptionSection, List<T>>> Group<T>(IEnumerable<T> rows, Func<T, string> idOf) {
            var buckets = new Dictionary<OptionSection, List<KeyValuePair<int, T>>>();
            int index = 0;
            foreach (var row in rows) {
                var s = SectionFor(idOf(row));
                index++;
                if (s == null) continue;
                if (!buckets.TryGetValue(s.Value, out var list)) {
                    list = new List<KeyValuePair<int, T>>();
                    buckets[s.Value] = list;
                }
                list.Add(new KeyValuePair<int, T>(index, row));
            }
            var result = new List<KeyValuePair<OptionSection, List<T>>>();
            foreach (var s in Order) {
                if (!buckets.TryGetValue(s, out var list) || list.Count == 0) continue;
                list.Sort((a, b) => {
                    int ra = Rank(idOf(a.Value)), rb = Rank(idOf(b.Value));
                    return ra != rb ? ra.CompareTo(rb) : a.Key.CompareTo(b.Key);
                });
                var rowsOut = new List<T>(list.Count);
                foreach (var kv in list) rowsOut.Add(kv.Value);
                result.Add(new KeyValuePair<OptionSection, List<T>>(s, rowsOut));
            }
            return result;
        }
    }
}
