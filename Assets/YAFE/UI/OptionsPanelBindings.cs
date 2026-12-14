using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YAFE.UI {

    // Extra options from other features. Register a factory and the panel of that page shows the row,
    // with no scene edit. The factory gets the page root and returns a descriptor (or null to skip).
    // Example:
    //   OptionsPanelRegistry.Register(YafePage.Gpu2D, root => Options.Toggle("gpu.smooth", "Smooth colouring",
    //       () => fractal.smooth, v => fractal.SetSmooth(v)));
    public static class OptionsPanelRegistry {
        static readonly Dictionary<YafePage, List<Func<Transform, OptionDescriptor>>> extra =
            new Dictionary<YafePage, List<Func<Transform, OptionDescriptor>>>();

        public static event Action<YafePage> Changed;

        public static void Register(YafePage page, Func<Transform, OptionDescriptor> factory) {
            if (!extra.TryGetValue(page, out var list)) {
                list = new List<Func<Transform, OptionDescriptor>>();
                extra[page] = list;
            }
            list.Add(factory);
            Changed?.Invoke(page);
        }

        public static IEnumerable<OptionDescriptor> Extra(YafePage page, Transform root) {
            if (!extra.TryGetValue(page, out var list)) yield break;
            foreach (var f in list) {
                OptionDescriptor d = null;
                try { d = f(root); } catch (Exception e) { Debug.LogWarning("[OptionsPanelRegistry] " + e.Message); }
                if (d != null) yield return d;
            }
        }
    }

    // Descriptor lists for the existing parameters of each page. Each row is bound to the original control
    // (found by name), so the existing listeners (FractalParametersListener, Fractal3D, ExportListener...)
    // keep doing the work. The original strips stay active but hidden.
    public static class OptionsPanelBindings {

        public const string OrbitShowId = "orbit:show";
        public const string OrbitImagesId = "orbit:images";

        // The rows of a page in task sections (OptionSections: View, Colour, Compute, Export, Share, More), frequent
        // rows first. Headers of the registered extras are left out: the sections are the headers.
        public static List<OptionDescriptor> Build(YafePage page, Transform root) {
            var flat = new List<OptionDescriptor>();
            switch (page) {
                case YafePage.Cpu2D:
                case YafePage.Gpu2D:
                    Build2D(flat, root, page == YafePage.Cpu2D);
                    break;
                case YafePage.Gpu3D:
                    Build3D(flat, root);
                    break;
            }
            flat.AddRange(OptionsPanelRegistry.Extra(page, root));
            var rows = flat.Where(d => !(d is HeaderOption) && !(d is SectionOption));
            var list = new List<OptionDescriptor>();
            foreach (var group in OptionSections.Group(rows, d => d.id)) {
                list.Add(Options.Section(group.Key));
                list.AddRange(group.Value);
            }
            ShellHints.Apply(page, list);
            return list;
        }

        // Transforms the bindings need to stay active (their listeners register in Awake/Start).
        public static IEnumerable<string> RequiredActive(YafePage page) {
            switch (page) {
                case YafePage.Cpu2D:
                case YafePage.Gpu2D:
                    return new[] { "Page Area/Preferences Area", "Page Area/Export Area", "Page Area/Dummy Area" };
                case YafePage.Gpu3D:
                    return new[] { "Preferences Area" };
                default:
                    return new string[0];
            }
        }

        // Original controls replaced by the shell options. They stay as hidden data holders of the engine scripts.
        public static IEnumerable<string> HiddenOriginals(YafePage page) {
            switch (page) {
                case YafePage.Cpu2D:
                case YafePage.Gpu2D:
                    return new[] { "Page Area" };
                case YafePage.Gpu3D:
                    return new[] { "Preferences Area" };
                default:
                    return new string[0];
            }
        }

        static void Build2D(List<OptionDescriptor> list, Transform root, bool cpu) {
            Add(list, Dropdown(root, "Rendering Algorithm Dropdown", "Algorithm"));
            Add(list, Dropdown(root, "Colormap Dropdown", "Colormap"));
            Add(list, Dropdown(root, "Family Dropdown", "Family"));
            Add(list, Slider(root, "Max Iterations Slider", "Max iterations"));
            Add(list, Slider(root, "Threshold Slider", "Escape threshold"));
            Add(list, Slider(root, "Detail Slider", "Detail"));
            Add(list, Slider(root, "Degree Slider", "Polynomial degree"));
            if (cpu) {
                Add(list, Toggle(root, "Parallel Toggle", "Multi-thread processing"));
            } else {
                Add(list, Toggle(root, "Smooth Toggle", "Smooth movement"));
            }
            // The orbit of a point of the Julia view (YAFE.UI.OrbitOverlay), on the CPU and the GPU page.
            Add(list, Options.Toggle(OrbitShowId, "Show orbit", () => OrbitTool.Enabled, v => OrbitTool.Enabled = v));
            Add(list, Options.Slider(OrbitImagesId, "Orbit images", YAFE.Input.OrbitMath.MinImages, YAFE.Input.OrbitMath.MaxImages,
                                     true, () => OrbitTool.Images, v => OrbitTool.Images = Mathf.RoundToInt(v),
                                     null, () => OrbitTool.Enabled));
            Add(list, Dropdown(root, "Format Mandelbrot Dropdown", "Mandelbrot format"));
            Add(list, Button(root, "Save Mandelbrot Button", "Export Mandelbrot image"));
            Add(list, Dropdown(root, "Format Julia Dropdown", "Julia format"));
            Add(list, Button(root, "Save Julia Button", "Export Julia image"));
        }

        static void Build3D(List<OptionDescriptor> list, Transform root) {
            Add(list, Dropdown(root, "Type Dropdown", "Type"));
            Add(list, Whole(Slider(root, "Max Iters Slider", "Max iterations")));
            Add(list, Slider(root, "Degree Slider", "Degree"));
            Add(list, Whole(Slider(root, "IFS Slider", "IFS iterations")));
            Add(list, Dropdown(root, "Resolution Dropdown", "Resolution"));
            Add(list, Dropdown(root, "Detail Dropdown", "Detail"));
            Add(list, Toggle(root, "Automatic Cam Toggle", "Automatic camera rotation"));
            Add(list, Button(root, "Save Button", "Save image"));
        }

        // Fractal3D uses these counts as (int) slider.value, as its own labels show: the rows show and set whole
        // numbers ("64", not "64.00"), so the value on screen is the value the renderer uses.
        static SliderOption Whole(SliderOption o) {
            if (o != null) { o.wholeNumbers = true; o.format = "0"; }
            return o;
        }

        static void Add(List<OptionDescriptor> list, OptionDescriptor d) {
            if (d != null) list.Add(d);
        }

        // Finds a descendant by name (first match, inactive included).
        public static Transform FindDeep(Transform root, string name) {
            if (root == null) return null;
            if (name.Contains("/")) {
                var direct = root.Find(name);
                if (direct != null) return direct;
                name = name.Substring(name.LastIndexOf('/') + 1);
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
                if (t.name == name) return t;
            }
            return null;
        }

        static Func<bool> VisibleIfActive(Component c) {
            return () => c != null && c.gameObject.activeInHierarchy;
        }

        public static SliderOption Slider(Transform root, string name, string label) {
            var t = FindDeep(root, name);
            var s = t != null ? t.GetComponent<Slider>() : null;
            if (s == null) { Debug.LogWarning("[OptionsPanelBindings] slider not found: " + name); return null; }
            var trigger = s.GetComponent<EventTrigger>();
            Action commit = null;
            if (trigger != null) {
                // The CPU listener redraws on pointer up (EventTrigger on the original slider).
                commit = () => {
                    var es = EventSystem.current;
                    if (es != null) trigger.OnPointerUp(new PointerEventData(es));
                };
            }
            var opt = Options.Slider("slider:" + name, label, s.minValue, s.maxValue, s.wholeNumbers,
                                     () => s.value, v => s.value = v, commit, VisibleIfActive(s));
            // The range is read live: FractalParametersListenerGPU changes the degree range per family.
            opt.getMin = () => s.minValue;
            opt.getMax = () => s.maxValue;
            return opt;
        }

        public static DropdownOption Dropdown(Transform root, string name, string label) {
            var t = FindDeep(root, name);
            var d = t != null ? t.GetComponent<TMP_Dropdown>() : null;
            if (d == null) { Debug.LogWarning("[OptionsPanelBindings] dropdown not found: " + name); return null; }
            return Options.Dropdown("dropdown:" + name, label, () => d.options.Select(o => o.text).ToList(),
                                    () => d.value, i => d.value = i, VisibleIfActive(d));
        }

        public static ToggleOption Toggle(Transform root, string name, string label) {
            var t = FindDeep(root, name);
            var tg = t != null ? t.GetComponent<Toggle>() : null;
            if (tg == null) { Debug.LogWarning("[OptionsPanelBindings] toggle not found: " + name); return null; }
            var opt = Options.Toggle("toggle:" + name, label, () => tg.isOn, v => { if (tg.interactable) tg.isOn = v; },
                                     VisibleIfActive(tg));
            // The toggle's own flag, not IsInteractable(): the hidden original strip has a non-interactable
            // CanvasGroup on purpose. A disabled source (Multi-thread without a parallel backend) stays unchangeable.
            opt.interactable = () => tg.interactable;
            return opt;
        }

        public static ButtonOption Button(Transform root, string name, string label) {
            var t = FindDeep(root, name);
            var b = t != null ? t.GetComponent<Button>() : null;
            if (b == null) { Debug.LogWarning("[OptionsPanelBindings] button not found: " + name); return null; }
            return Options.Button("button:" + name, label,
                () => { if (b.interactable) b.onClick.Invoke(); },
                () => {
                    // Browser downloads must start inside a pointer-down event (ExportListener on WebGL).
                    var es = EventSystem.current;
                    if (es != null && b.interactable) ExecuteEvents.Execute(b.gameObject, new PointerEventData(es), ExecuteEvents.pointerDownHandler);
                },
                VisibleIfActive(b));
        }
    }
}
