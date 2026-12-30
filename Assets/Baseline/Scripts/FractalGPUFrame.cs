using UnityEngine;

// Draws the picture of a 2D GPU view for each frame, after the layout has placed the view
// (docs/deep-zoom/DESIGN.md, section 14). FractalGPU adds it to its own GameObject.
// It is a component of its own because of the execution order: the picture needs the rectangle that
// ResponsiveLayout (100) gives to the view in the same frame, but an execution order on FractalGPU would also
// move its Start after the scripts that read its values.
[DefaultExecutionOrder(110)]
public class FractalGPUFrame : MonoBehaviour
{
    internal FractalGPU Fractal;

    void LateUpdate(){
        if (Fractal != null && Fractal.isActiveAndEnabled) Fractal.DrawFrame();
    }
}
