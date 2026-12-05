using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using UnityEngine.UI;

// Parameter plane of the selected 2D family (z0 = 0, c = pixel).
public class MandelbrotGPU : FractalGPU
{
    protected override bool IsJulia { get { return false; } }

    void Start(){
        UpdateZoom(2.0);
        UpdatePosition(0.0, 0.0);
        UpdateColormap("Colormap 1 (Sin)");
        UpdateIterations(100);
        UpdateThreshold(2);
        UpdateDegree(2);
        RedrawAll();
    }

}
