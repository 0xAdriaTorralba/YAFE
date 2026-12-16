using System;
using UnityEngine;

[DefaultExecutionOrder(-50)]
public class JuliaCPU : FractalCPU
{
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
}
