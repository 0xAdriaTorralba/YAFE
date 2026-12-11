using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using YAFE.Compute;


[DefaultExecutionOrder(-50)]
public class JuliaCPU : FractalCPU
{
    // Clean copy of the finished image, for the orbit overlay. Valid from the end of a render until the texture
    // gets the first image of the next render.
    private Color32[] originalImage;
    private bool originalValid;

    private int numImages = 1;

    public double reZ;
    public double imZ;

    protected override string FractalName { get { return "Julia"; } }
    protected override bool IsJulia { get { return true; } }
    protected override double JuliaRe { get { return reZ; } }
    protected override double JuliaIm { get { return imZ; } }

    public override void StartDraw(){
        throw new Exception("(!) You should call StartDraw(double reZ, double imZ) instead.");
    }

    public void StartDraw(double rez, double imz){
        this.reZ = rez;
        this.imZ = imz;
        BeginRender();
    }

    public void RedrawCurrent(){
        BeginRender();
    }

    protected override void OnRenderComplete(){
        // Clean copy of the image; the orbit overlay is drawn on top of it and removed with RestoreImage().
        if (originalImage == null || originalImage.Length != pixels.Length){
            originalImage = new Color32[pixels.Length];
        }
        Array.Copy(pixels, originalImage, pixels.Length);
        originalValid = true;
    }

    protected override void OnImageReplaced(){
        // The texture shows a newer render now (maybe a coarse pass): the clean copy is of the image before it
        // and must not come back.
        originalValid = false;
    }

    private bool HasOriginal {
        get { return originalValid && originalImage != null && originalImage.Length == rp.tex2D.width * rp.tex2D.height; }
    }

    /// <summary>Draws a segment clipped to the texture (bounded work for any length; see LineRaster).</summary>
    private static void DrawLine(Texture2D tex, double x0, double y0, double x1, double y1, Color col)
    {
        LineRaster.Draw(x0, y0, x1, y1, tex.width, tex.height, (x, y) => tex.SetPixel(x, y, col));
    }

    /// <summary>Draws the orbit of the point (reZ, imZ) under the current family, starting at pixel (x, y).</summary>
    public void CalculateImageAndDrawImage(double reZ, double imZ, int x, int y){
        if (HasOriginal){
            rp.tex2D.SetPixels32(originalImage);
        }
        FractalFamily family = FractalKernel.FamilyFromName(fp.family);
        double zx = reZ, zy = imZ;
        double oldX = x, oldY = y;
        for (int k = 0; k < numImages; k++){
            FractalKernel.Step(family, fp.degree, ref zx, ref zy, this.reZ, this.imZ);
            if (double.IsNaN(zx) || double.IsNaN(zy) || double.IsInfinity(zx) || double.IsInfinity(zy)){
                break;
            }
            double cImageReZ = (zx - rp.panX - rp.xmin) * (rp.pwidth / rp.viewPortWidth);
            double cImageImZ = (zy - rp.panY - rp.ymin) * (rp.pheight / rp.viewPortHeight);
            DrawLine(rp.tex2D, oldX, oldY, cImageReZ, cImageImZ, Color.white);
            oldX = cImageReZ;
            oldY = cImageImZ;
            if (zx * zx + zy * zy > 4.0){
                break;
            }
        }
        rp.tex2D.Apply(false);
    }

    public void RestoreImage(){
        if (HasOriginal){
            rp.tex2D.SetPixels32(originalImage);
            rp.tex2D.Apply(false);
        }
    }

    public void SetNumImages(int numImages){
        this.numImages = numImages;
    }

    public int GetNumImages(){
        return this.numImages;
    }
}
