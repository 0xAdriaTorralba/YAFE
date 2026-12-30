namespace YAFE.UI {

    /// <summary>
    /// The parameters of a 2D page. The page script (ParametersListener2D) fills the lists of names and applies every
    /// change to the Mandelbrot and the Julia view.
    /// </summary>
    public abstract class FractalOptions2D {

        public readonly ChoiceParameter Family = new ChoiceParameter();
        public readonly ChoiceParameter Algorithm = new ChoiceParameter();
        public readonly ChoiceParameter Colormap = new ChoiceParameter();

        /// Its range is not the same on the two pages (IterationLimits).
        public readonly NumberParameter Iterations;
        public readonly NumberParameter Threshold = new NumberParameter(2, 150, 2);
        public readonly NumberParameter Degree = new NumberParameter(2, 5, 2);
        /// Only the Henriksen algorithm uses it. Its range is not the same on the two pages.
        public readonly NumberParameter Detail;

        public readonly ChoiceParameter MandelbrotFormat = new ChoiceParameter("PNG", "JPG");
        public readonly ChoiceParameter JuliaFormat = new ChoiceParameter("PNG", "JPG");

        protected FractalOptions2D(NumberParameter iterations, NumberParameter detail) {
            Iterations = iterations;
            Detail = detail;
        }
    }

    /// <summary>
    /// The iteration range of the 2D pages. A deep view of the GPU page needs more iterations to show its details
    /// (docs/deep-zoom/DESIGN.md section 13), and the GPU calculates them in one frame. The CPU page keeps its range:
    /// its calculation time grows with the iterations, and it has no deep views.
    /// </summary>
    public static class IterationLimits {
        public const int Min = 10, Default = 100, MaxCpu = 1000, MaxGpu = 10000;
    }

    public sealed class CpuOptions : FractalOptions2D {

        public readonly SwitchParameter Parallel = new SwitchParameter(true);

        public CpuOptions() : base(new NumberParameter(IterationLimits.Min, IterationLimits.MaxCpu, IterationLimits.Default),
                                   new NumberParameter(3000, 10000, 3000)) { }
    }

    public sealed class GpuOptions : FractalOptions2D {

        public readonly SwitchParameter SmoothMovement = new SwitchParameter(true);

        public GpuOptions() : base(new NumberParameter(IterationLimits.Min, IterationLimits.MaxGpu, IterationLimits.Default),
                                   new NumberParameter(10, 1000, 100)) { }
    }

    /// <summary>The parameters of the 3D page. Fractal3D fills the list of types and applies every change.</summary>
    public sealed class FractalOptions3D {

        public readonly ChoiceParameter Type = new ChoiceParameter();
        public readonly NumberParameter Iterations = new NumberParameter(64, 1000, 64);
        public readonly NumberParameter Power = new NumberParameter(2, 10, 2);
        public readonly NumberParameter IfsIterations = new NumberParameter(1, 30, 1);

        // Both lists go from the best quality to the fastest one; the page starts with the fastest.
        public readonly ChoiceParameter Resolution = new ChoiceParameter(3,
            new[] { "High (1920x1080)", "Medium (1280x720)", "Low (960x540)", "Very Low (640x360)" });
        public readonly ChoiceParameter Detail = new ChoiceParameter(3, new[] { "Ultra", "High", "Medium", "Low" });

        public readonly SwitchParameter Rotation = new SwitchParameter(true);
    }
}
