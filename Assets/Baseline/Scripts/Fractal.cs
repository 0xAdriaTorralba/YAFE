using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;


[System.Serializable]
public class RenderingParameters{
    public Texture2D tex2D;
    public Image fractalImage;
    public int pwidth = 750;
    public int pheight = 750;
    public double xmin, xmax = 2.0, ymin, ymax = 2.0;
    public double panX, panY;
    public double viewPortX, viewPortY;
    public double viewPortWidth, viewPortHeight;
    public int count;
    public bool finished;
    public Coroutine drawingThread;
    // CPU renders use all cores by default: System.Threading on desktop/editor, JavaScript Web Workers
    // on WebGL (managed C# threads do not run there). See Assets/YAFE/Compute.
    public bool parallel = true;
}
[System.Serializable]
public class FractalParameters{
    public int maxIters = 100;

    public int threshold = 2;

    public int detail = 5000;
    public int degree = 2;
    public string algorithm;
    public string colorMap;

    public string family = "Polynomial";

}

public abstract class Fractal : MonoBehaviour
{

    public RenderingParameters rp;
    public FractalParameters fp;

    
    public bool GetFinished(){
        return rp.finished;
    }

    public double GetViewPortX(double x){
        return rp.xmin + ((double) x / rp.pwidth) * rp.viewPortWidth + rp.panX;
    }

    public double GetViewPortY(double y){
        return rp.ymin + ((double) y / rp.pheight) * rp.viewPortHeight + rp.panY;
    }

    /// <summary>
    /// Sets xmin, ymin and the viewport size from the half-extents xmax/ymax and the image aspect ratio.
    /// Uses floating-point division and does not change xmax/ymax (the old version used integer
    /// division and grew xmax on every redraw of a non-square image).
    /// </summary>
    protected void CorrectAspectRatio(){
        double ratio = (double) rp.pwidth / rp.pheight;
        double hx = rp.xmax, hy = rp.ymax;
        if (ratio > 1.0){
            hx *= ratio;
        }else{
            hy /= ratio;
        }
        rp.xmin = -hx;
        rp.ymin = -hy;
        rp.viewPortWidth = 2.0 * hx;
        rp.viewPortHeight = 2.0 * hy;
    }

}
