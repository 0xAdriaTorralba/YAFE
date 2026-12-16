using System.Collections.Generic;
using UnityEngine;
using YAFE.UI;

/// The parameters of a 2D page: owns the option model of the page and applies its changes to the two views.
/// The shell rows, the shared links and the saved settings change the model, not the views.
public abstract class ParametersListener2D : MonoBehaviour
{

    public abstract FractalOptions2D Options { get; }

    /// The list of custom palettes changed (colour palette editor, YAFE.UI.PaletteRuntime). Fills the colormap list
    /// again and keeps the selected colormap by its name. A renamed palette stays selected; a deleted palette gives
    /// the first colormap.
    public abstract void RefreshColormapOptions(string renamedFrom = null, string renamedTo = null);

    /// Puts the names in the colormap list, without a change event, and returns the selected one.
    protected string FillColormaps(List<string> names, string shown, string renamedFrom, string renamedTo){
        bool renamed = renamedFrom != null && string.Equals(shown, renamedFrom);
        Options.Colormap.SetNames(names, renamed ? renamedTo : shown);
        return Options.Colormap.Selected;
    }
}
