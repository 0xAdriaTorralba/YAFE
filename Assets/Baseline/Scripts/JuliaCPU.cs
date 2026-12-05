using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using YAFE.Compute;


[DefaultExecutionOrder(-50)]
public class JuliaCPU : FractalCPU
{
    private Color32[] originalImage;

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
        originalImage = (Color32[]) pixels.Clone();
    }

    private void DrawLine(Texture2D tex, Vector2 p1, Vector2 p2, Color col)
    {
        Vector2 t = p1;
        float frac = 1/Mathf.Sqrt (Mathf.Pow (p2.x - p1.x, 2) + Mathf.Pow (p2.y - p1.y, 2));
        float ctr = 0;

        while ((int)t.x != (int)p2.x || (int)t.y != (int)p2.y) {
            t = Vector2.Lerp(p1, p2, ctr);
            ctr += frac;
            if ((int)t.x > tex.width || (int) t.x < 0 || (int) t.y > tex.height || (int) t.y < 0){
                continue;
            }
            tex.SetPixel((int)t.x, (int)t.y, col);
        }
    }

    /// <summary>Draws the orbit of the point (reZ, imZ) under the current family, starting at pixel (x, y).</summary>
    public void CalculateImageAndDrawImage(double reZ, double imZ, int x, int y){
        if (originalImage != null && originalImage.Length == rp.tex2D.width * rp.tex2D.height){
            rp.tex2D.SetPixels32(originalImage);
        }
        FractalFamily family = FractalKernel.FamilyFromName(fp.family);
        double zx = reZ, zy = imZ;
        int oldX = x, oldY = y;
        for (int k = 0; k < numImages; k++){
            FractalKernel.Step(family, fp.degree, ref zx, ref zy, this.reZ, this.imZ);
            int cImageReZ = (int)((zx - rp.panX - rp.xmin) * (rp.pwidth / rp.viewPortWidth));
            int cImageImZ = (int)((zy - rp.panY - rp.ymin) * (rp.pheight / rp.viewPortHeight));
            DrawLine(rp.tex2D, new Vector2(oldX, oldY), new Vector2(cImageReZ, cImageImZ), Color.white);
            oldX = cImageReZ;
            oldY = cImageImZ;
            if (zx * zx + zy * zy > 4.0){
                break;
            }
        }
        rp.tex2D.Apply(false);
    }

    public void RestoreImage(){
        if (originalImage != null && originalImage.Length == rp.tex2D.width * rp.tex2D.height){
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
