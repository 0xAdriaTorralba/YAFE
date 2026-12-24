using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YAFE.Export;
using YAFE.GPU;
using YAFE.Localization;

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

    // Descriptor lists for the parameters of each page. The rows read and change the option model of the page
    // (PageOptions); the page scripts (ParametersListener2D, Fractal3D) follow the model and apply the changes.
    // The row ids are fixed: the hints (ShellHints), the sections (OptionSections) and the browser checks use them.
    public static class OptionsPanelBindings {

        public const string OrbitShowId = "orbit:show";
        public const string OrbitImagesId = "orbit:images";
        public const string OrbitModeId = "orbit:mode";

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

        static void Build2D(List<OptionDescriptor> list, Transform root, bool cpu) {
            var o = PageOptions.For2D(root);
            if (o == null) return;
            Func<bool> henriksen = () => FractalCatalog.IsHenriksen(o.Algorithm.Selected);
            Func<bool> notHenriksen = () => !henriksen();
            list.Add(Choice("Rendering Algorithm Dropdown", "Algorithm", o.Algorithm));
            var colormap = Choice("Colormap Dropdown", "Colormap", o.Colormap);
            colormap.display = Swatches.ShownName;
            // A pick of the colormap that the page shows already (a link selected it) gives no change event. It is a
            // choice of the user all the same.
            YafePage page = cpu ? YafePage.Cpu2D : YafePage.Gpu2D;
            colormap.set = index => { o.Colormap.Select(index); RememberSettings.RememberColormap(page, o.Colormap.Selected); };
            list.Add(colormap);
            list.Add(Choice("Family Dropdown", "Family", o.Family));
            var iterations = Number("Max Iterations Slider", "Max iterations", o.Iterations);
            // The range of the GPU page has three factors of 10: on a linear track, 10 to 1000 are one tenth of it.
            iterations.logarithmic = o.Iterations.Max > IterationLimits.MaxCpu;
            list.Add(iterations);
            list.Add(Number("Threshold Slider", "Escape threshold", o.Threshold, notHenriksen));
            list.Add(Number("Detail Slider", "Detail", o.Detail, henriksen));
            // The GPU page has the Henriksen algorithm for degree 2 only.
            list.Add(Number("Degree Slider", "Polynomial degree", o.Degree, cpu ? null : notHenriksen));
            if (o is CpuOptions cpuOptions) list.Add(Switch("Parallel Toggle", "Multi-thread processing", cpuOptions.Parallel));
            if (o is GpuOptions gpuOptions) list.Add(Switch("Smooth Toggle", "Smooth movement", gpuOptions.SmoothMovement));
            // The orbit of a point of the Julia view (YAFE.UI.OrbitOverlay), on the CPU and the GPU page.
            list.Add(Options.Toggle(OrbitShowId, "Show orbit", () => OrbitTool.Enabled, v => OrbitTool.Enabled = v));
            list.Add(Options.Dropdown(OrbitModeId, "Show", () => OrbitTool.ModeNames, () => (int)OrbitTool.Mode,
                                      i => OrbitTool.Mode = i == 1 ? OrbitShowMode.WhileTouching : OrbitShowMode.Always,
                                      () => OrbitTool.Enabled));
            list.Add(Options.Slider(OrbitImagesId, "Orbit images", YAFE.Input.OrbitMath.MinImages, YAFE.Input.OrbitMath.MaxImages,
                                    true, () => OrbitTool.Images, v => OrbitTool.Images = Mathf.RoundToInt(v),
                                    null, () => OrbitTool.Enabled));
            AddExport(list, root, "Mandelbrot", o.MandelbrotFormat, f => f is MandelbrotCPU || f is MandelbrotGPU);
            AddExport(list, root, "Julia", o.JuliaFormat, f => f is JuliaCPU || f is JuliaGPU);
        }

        static void AddExport(List<OptionDescriptor> list, Transform root, string view, ChoiceParameter format, Func<Fractal, bool> isView) {
            list.Add(Choice("Format " + view + " Dropdown", view + " format", format));
            var export = root.GetComponentsInChildren<ExportListener>(true).FirstOrDefault(e => isView(e.GetComponent<Fractal>()));
            if (export == null) return;
            list.Add(Export("Save " + view + " Button", "Export " + view + " image",
                            () => export.Export(ExportEncoder.FromName(format.Selected)), () => export.Ready));
        }

        static void Build3D(List<OptionDescriptor> list, Transform root) {
            var o = PageOptions.For3D(root);
            if (o == null) return;
            Func<Fractal3DDefinition> type = () => FractalCatalog.Get3D(o.Type.Index + 1);
            list.Add(Choice("Type Dropdown", "Type", o.Type));
            list.Add(Number("Max Iters Slider", "Max iterations", o.Iterations));
            list.Add(Number("Degree Slider", "Degree", o.Power, () => type().UsesPower));
            list.Add(Number("IFS Slider", "IFS iterations", o.IfsIterations, () => type().UsesIfsSlider));
            list.Add(Choice("Resolution Dropdown", "Resolution", o.Resolution));
            var detail = Choice("Detail Dropdown", "Detail", o.Detail);
            detail.display = d => Loc.T(d + "|detail");
            list.Add(detail);
            list.Add(Switch("Automatic Cam Toggle", "Automatic camera rotation", o.Rotation));
            var export = root.GetComponentInChildren<ExportListener3DScene>(true);
            if (export != null) list.Add(Export("Save Button", "Save image", export.Export, () => !ExportPipeline.Busy));
        }

        // ---- one row of a parameter ----

        static SliderOption Number(string name, string label, NumberParameter p, Func<bool> visible = null) {
            var row = Options.Slider("slider:" + name, label, p.Min, p.Max, true,
                                     () => p.Value, v => p.Set(Mathf.RoundToInt(v)), p.Release, visible);
            // The range is read live: the degree range depends on the family.
            row.getMin = () => p.Min;
            row.getMax = () => p.Max;
            return row;
        }

        static DropdownOption Choice(string name, string label, ChoiceParameter p) {
            return Options.Dropdown("dropdown:" + name, label, () => p.Names.ToList(), () => p.Index, p.Select);
        }

        static ToggleOption Switch(string name, string label, SwitchParameter p) {
            var row = Options.Toggle("toggle:" + name, label, () => p.On, p.Set);
            row.interactable = () => p.Available;
            return row;
        }

        static ButtonOption Export(string name, string label, Action export, Func<bool> ready) {
            Action start = () => { if (ready()) export(); };
            var row = Options.Button("button:" + name, label, ExportListener.StartsOnPointerDown ? null : start,
                                     ExportListener.StartsOnPointerDown ? start : null);
            row.interactable = ready;
            return row;
        }
    }
}
