using System;
using System.Linq;
using UnityEngine;
using YAFE.Compute;
using YAFE.UI;

/// The parameters of the 2D CPU page. A choice draws both views again at once; a slider does that on its release,
/// because a CPU render takes too long for every step of a drag.
public class FractalParametersListener : ParametersListener2D
{

    [SerializeField] private MandelbrotCPU fractalMandelbrot;
    [SerializeField] private JuliaCPU fractalJulia;
    [SerializeField] private InterfaceController interfaceController;

    // Colormap index (Colormaps.IndexOf) of the colormap the fractals show. The index of a custom palette changes
    // when its colours change.
    private int shownColormapIndex = -1;

    private bool ready;

    public CpuOptions CpuOptions { get; } = new CpuOptions();

    public override FractalOptions2D Options { get { return CpuOptions; } }

    void Awake(){
        // The lists come from the compute core, so new algorithms, colormaps and families show up by themselves.
        // The orbit images (Buddhabrot and its variants) are algorithms too. The current fp values stay selected.
        FractalParameters shown = fractalMandelbrot.fp;
        Options.Algorithm.SetNames(FractalKernel.AlgorithmNames.Concat(BuddhabrotModes.Names), shown.algorithm);
        // The colormap list has the built-in maps and the custom palettes of the user (colour palette editor).
        Options.Colormap.SetNames(Colormaps.AllNames(), shown.colorMap);
        shownColormapIndex = Colormaps.IndexOf(shown.colorMap);
        Options.Family.SetNames(FractalKernel.FamilyNames, shown.family);

        Options.Algorithm.Changed += () => { Apply(fp => fp.algorithm = Options.Algorithm.Selected); Draw(); };
        Options.Family.Changed += () => { Apply(fp => fp.family = Options.Family.Selected); Draw(); };
        Options.Colormap.Changed += () => { ApplyColormap(Options.Colormap.Selected); Draw(); };

        Options.Iterations.Changed += value => Apply(fp => fp.maxIters = value);
        Options.Threshold.Changed += value => Apply(fp => fp.threshold = value);
        Options.Degree.Changed += value => Apply(fp => fp.degree = value);
        Options.Detail.Changed += value => Apply(fp => fp.detail = value);

        Options.Iterations.Released += Draw;
        Options.Threshold.Released += Draw;
        Options.Degree.Released += Draw;
        Options.Detail.Released += Draw;
        ready = true;
    }

    private void Apply(Action<FractalParameters> change){
        change(fractalMandelbrot.fp);
        change(fractalJulia.fp);
    }

    private void ApplyColormap(string name){
        Apply(fp => fp.colorMap = name);
        shownColormapIndex = Colormaps.IndexOf(name);
    }

    private void Draw(){
        interfaceController.RefreshFractalMandelbrot();
        interfaceController.RefreshFractalJulia();
    }

    /// The fractals are drawn again when the selected colormap or its colours changed.
    public override void RefreshColormapOptions(string renamedFrom = null, string renamedTo = null){
        if (!ready){
            return;   // The page was never open; Awake fills the list.
        }
        string before = fractalMandelbrot.fp.colorMap;
        string selected = FillColormaps(Colormaps.AllNames(), before, renamedFrom, renamedTo);
        if (string.Equals(selected, before) && Colormaps.IndexOf(selected) == shownColormapIndex){
            return;   // the fractals show this colormap with these colours
        }
        if (isActiveAndEnabled){
            // As a choice of the user: the fractals, the options panel and the saved colormap name follow.
            Options.Colormap.Announce();
        }else{
            // The page is not open. It draws its fractals when it opens.
            ApplyColormap(selected);
        }
    }

}
