using UnityEngine;
using YAFE.GPU;
using YAFE.UI;
using YAFE.Localization;

// Parameters of the 2D GPU page. The lists of names come from YAFE.GPU.FractalCatalog. Every change shows at once.
//
// Keyboard shortcuts (ignored while the user types):
//   Z       deep zoom mode: Auto / On / Off
//   [ ]     palette offset -/+
//   , .     palette density -/+
//   C       palette cycle speed: 0 / slow / fast
//   I       inside colouring: Black / Solid / Orbit
//   T       line orbit trap angle +15 degrees
//   O P     Phoenix p (real part) -/+ 0.05
public class FractalParametersListenerGPU : ParametersListener2D
{

    [SerializeField] private MandelbrotGPU fractalMandelbrot;
    [SerializeField] private JuliaGPU fractalJulia;
    [SerializeField] private InterfaceControllerGPU interfaceController;

    // The degree from before the Henriksen algorithm, which has degree 2 only.
    private int degreeBeforeHenriksen = 2;

    private static readonly float[] cycleSpeeds = { 0f, 0.05f, 0.25f };
    private int cycleSpeedIndex = 0;

    private bool ready;

    public GpuOptions GpuOptions { get; } = new GpuOptions();

    public override FractalOptions2D Options { get { return GpuOptions; } }

    void Start()
    {
        Fractal2DSettings shown = fractalMandelbrot.Settings;
        Options.Family.SetNames(FractalCatalog.FamilyNames(), shown.family);
        Options.Algorithm.SetNames(FractalCatalog.Algorithms, FractalCatalog.AlgorithmEscape);
        Options.Colormap.SetNames(FractalCatalog.ColorModeNames(), shown.colorMode);
        ApplyDegreeRange(FractalCatalog.FindFamily(shown.family));

        Options.Algorithm.Changed += AlgorithmChanged;
        Options.Colormap.Changed += () => UpdateColormap(Options.Colormap.Selected);
        Options.Family.Changed += FamilyChanged;

        Options.Iterations.Changed += value => { fractalMandelbrot.UpdateIterations(value); fractalJulia.UpdateIterations(value); };
        Options.Threshold.Changed += value => { fractalMandelbrot.UpdateThreshold(value); fractalJulia.UpdateThreshold(value); };
        Options.Detail.Changed += value => { fractalMandelbrot.UpdateDetail(value); fractalJulia.UpdateDetail(value); };
        Options.Degree.Changed += UpdateDegree;
        ready = true;
    }

    private void ApplyDegreeRange(Family2D family){
        Options.Degree.SetRange(family.MinDegree, family.MaxDegree, fractalMandelbrot.Settings.degree);
    }

    private void UpdateDegree(int degree){
        fractalMandelbrot.UpdateDegree(degree);
        fractalJulia.UpdateDegree(degree);
    }

    private void UpdateColormap(string colormap){
        fractalMandelbrot.UpdateColormap(colormap);
        fractalJulia.UpdateColormap(colormap);
    }

    /// The fractals get the palette again, so changed colours show at once.
    public override void RefreshColormapOptions(string renamedFrom = null, string renamedTo = null){
        if (!ready){
            return;   // The page was never open; Start fills the list.
        }
        string before = fractalMandelbrot.Settings.colorMode;
        string selected = FillColormaps(FractalCatalog.ColorModeNames(), before, renamedFrom, renamedTo);
        if (string.Equals(selected, before)){
            UpdateColormap(before);
        }else{
            // As a choice of the user: the fractals, the options panel and the saved colormap name follow.
            Options.Colormap.Announce();
        }
    }

    private void AlgorithmChanged(){
        string algorithm = Options.Algorithm.Selected;
        bool henriksen = FractalCatalog.IsHenriksen(algorithm);
        if (henriksen && !FractalCatalog.FindFamily(fractalMandelbrot.Settings.family).SupportsHenriksen){
            LogsController.UpdateLogs(new string[] {Loc.T("The Henriksen algorithm is only for the Polynomial family.")}, "#FFA600");
            // The fractals already use the escape algorithm (this family has no Henriksen):
            // nothing changes, so keep the current degree instead of the Henriksen restore below.
            Options.Algorithm.SelectSilently(FractalCatalog.AlgorithmEscape);
            return;
        }
        fractalMandelbrot.UpdateAlgorithm(algorithm);
        fractalJulia.UpdateAlgorithm(algorithm);
        if (henriksen){
            degreeBeforeHenriksen = fractalMandelbrot.fp.degree;
            UpdateDegree(2);
        }else{
            UpdateDegree(degreeBeforeHenriksen);
        }
    }

    private void FamilyChanged(){
        Family2D family = FractalCatalog.FindFamily(Options.Family.Selected);
        if (!family.SupportsHenriksen && FractalCatalog.IsHenriksen(fractalMandelbrot.fp.algorithm)){
            Options.Algorithm.Select(FractalCatalog.AlgorithmEscape);
        }
        fractalMandelbrot.UpdateFamily(family.DisplayName);
        fractalJulia.UpdateFamily(family.DisplayName);
        ApplyDegreeRange(family);
        UpdateDegree(Options.Degree.Value);
        interfaceController.RestartFractalMandelbrot();
        interfaceController.RestartFractalJulia();
        if (family.Formula != Formula2D.Polynomial){
            fractalJulia.UpdateSeed(family.DefaultJuliaSeed.x, family.DefaultJuliaSeed.y);
        }
        Log(Loc.T(family.DisplayName) + ": " + Loc.T(family.Description));
    }

    void Update(){
        HandleShortcuts();
    }

    // ---------------------------------------------------------------- shortcuts

    private void HandleShortcuts(){
        // The page keys do nothing while the user types in a text field of the shell (a bookmark name, a value).
        if (YAFE.UI.Toolkit.ToolkitShell.Typing) return;
        Fractal2DSettings s = fractalMandelbrot.Settings;

        if (Input.GetKeyDown(KeyCode.Z)){
            DeepZoomMode mode = fractalMandelbrot.CycleDeepZoomMode();
            fractalJulia.SetDeepZoomMode(mode);
            // The text is for the two views: the Julia view can be the deep one.
            bool perturbation = fractalMandelbrot.PerturbationActive || fractalJulia.PerturbationActive;
            bool deep = fractalMandelbrot.DeepZoomActive || fractalJulia.DeepZoomActive;
            Log(Loc.T(perturbation ? "Deep zoom: {0} (perturbation in use)"
                : deep ? "Deep zoom: {0} (double precision in use)" : "Deep zoom: {0} (not in use now)", Loc.T(mode.ToString())));
        }
        if (Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.RightBracket)){
            float delta = Input.GetKeyDown(KeyCode.LeftBracket) ? -0.05f : 0.05f;
            SetPaletteBoth(s.paletteOffset + delta, s.paletteScale, s.cycleSpeed);
            Log(Loc.T("Palette offset") + ": " + Num(fractalMandelbrot.Settings.paletteOffset, "F2"));
        }
        if (Input.GetKeyDown(KeyCode.Comma) || Input.GetKeyDown(KeyCode.Period)){
            float factor = Input.GetKeyDown(KeyCode.Comma) ? 1f / 1.25f : 1.25f;
            SetPaletteBoth(s.paletteOffset, s.paletteScale * factor, s.cycleSpeed);
            Log(Loc.T("Palette density") + ": " + Num(fractalMandelbrot.Settings.paletteScale, "F3"));
        }
        if (Input.GetKeyDown(KeyCode.C)){
            cycleSpeedIndex = (cycleSpeedIndex + 1) % cycleSpeeds.Length;
            SetPaletteBoth(s.paletteOffset, s.paletteScale, cycleSpeeds[cycleSpeedIndex]);
            Log(Loc.T("Colour cycling") + ": " + Num(cycleSpeeds[cycleSpeedIndex], "0.##"));
        }
        if (Input.GetKeyDown(KeyCode.I)){
            InsideMode inside = (InsideMode)(((int)s.inside + 1) % 3);
            fractalMandelbrot.SetInsideMode(inside);
            fractalJulia.SetInsideMode(inside);
            Log(Loc.T("Inside colour") + ": " + Loc.T(inside == InsideMode.SolidColor ? "Solid colour" : inside.ToString()));
        }
        if (Input.GetKeyDown(KeyCode.T)){
            float angle = s.trapAngleDegrees + 15f;
            fractalMandelbrot.SetTrapAngle(angle);
            fractalJulia.SetTrapAngle(angle);
            Log(Loc.T("Line trap angle") + ": " + Num(fractalMandelbrot.Settings.trapAngleDegrees, "0") + "°");
        }
        if (Input.GetKeyDown(KeyCode.O) || Input.GetKeyDown(KeyCode.P)){
            float delta = Input.GetKeyDown(KeyCode.O) ? -0.05f : 0.05f;
            Vector2 p = new Vector2(Mathf.Clamp(s.phoenixP.x + delta, -1f, 1f), s.phoenixP.y);
            fractalMandelbrot.SetPhoenixP(p);
            fractalJulia.SetPhoenixP(p);
            Log("Phoenix p: " + Num(p.x, "F2"));
        }
    }

    private void SetPaletteBoth(float offset, float scale, float speed){
        fractalMandelbrot.SetPalette(offset, scale, speed);
        fractalJulia.SetPalette(offset, scale, speed);
    }

    private static string Num(float v, string format){
        return v.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void Log(string message){
        LogsController.UpdateLogs(new string[] {message}, "#ffffffff");
    }

}
