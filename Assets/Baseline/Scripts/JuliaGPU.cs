using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using UnityEngine.UI;

// Julia plane of the selected 2D family (z0 = pixel, c = seed).
// For Newton the seed is the relaxation offset (a = 1 + seed); for Phoenix it is c.
public class JuliaGPU : FractalGPU
{

    private float reZ, imZ;

    protected override bool IsJulia { get { return true; } }

    void Start(){
        UpdateZoom(2.0);
        UpdatePosition(0.0, 0.0);
        UpdateColormap("Colormap 1 (Sin)");
        UpdateIterations(100);
        UpdateThreshold(2);
        UpdateSeed(0.0f, 0.0f);
        UpdateDegree(2);
        this.RedrawAll();
    }

    protected new void RedrawAll(){
        base.RedrawAll();
        RedrawSeed();
    }

    private void RedrawSeed(){
        settings.seedX = reZ;
        settings.seedY = imZ;
        Redraw();
    }

    public void UpdateSeed(float reZ, float imZ){
        UpdateZoom(2.0);
        UpdatePosition(0.0, 0.0);
        this.reZ = reZ;
        this.imZ = imZ;
        RedrawSeed();
    }

    public Vector2 GetSeed(){
        return new Vector2(reZ, imZ);
    }

}
