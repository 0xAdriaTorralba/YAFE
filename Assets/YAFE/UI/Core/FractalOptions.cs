namespace YAFE.UI {

    /// <summary>
    /// The parameters of a 2D page. The page script (ParametersListener2D) fills the lists of names and applies every
    /// change to the Mandelbrot and the Julia view.
    /// </summary>
    public abstract class FractalOptions2D {

        public readonly ChoiceParameter Family = new ChoiceParameter();
        public readonly ChoiceParameter Algorithm = new ChoiceParameter();
        public readonly ChoiceParameter Colormap = new ChoiceParameter();

        public readonly NumberParameter Iterations = new NumberParameter(10, 1000, 100);
        public readonly NumberParameter Threshold = new NumberParameter(2, 150, 2);
        public readonly NumberParameter Degree = new NumberParameter(2, 5, 2);
        /// Only the Henriksen algorithm uses it. Its range is not the same on the two pages.
        public readonly NumberParameter Detail;

        public readonly ChoiceParameter MandelbrotFormat = new ChoiceParameter("PNG", "JPG");
        public readonly ChoiceParameter JuliaFormat = new ChoiceParameter("PNG", "JPG");

        protected FractalOptions2D(NumberParameter detail) {
            Detail = detail;
        }
    }

    public sealed class CpuOptions : FractalOptions2D {

        public readonly SwitchParameter Parallel = new SwitchParameter(true);

        public CpuOptions() : base(new NumberParameter(3000, 10000, 3000)) { }
    }

    public sealed class GpuOptions : FractalOptions2D {

        public readonly SwitchParameter SmoothMovement = new SwitchParameter(true);

        public GpuOptions() : base(new NumberParameter(10, 1000, 100)) { }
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
