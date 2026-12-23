using UnityEngine;
using UnityEngine.UI;
using YAFE.GPU;
using YAFE.UI;
using YAFE.Localization;

// The 3D GPU page: applies the parameters of the page to the raymarch camera.
// The list of types comes from YAFE.GPU.FractalCatalog.Fractals3D.
//
// Keyboard shortcuts (the camera keeps WASDQE, Shift, R):
//   H      soft shadows on/off
//   O      ambient occlusion on/off
//   G      fog: off / light / dense
//   C      colour: Classic / palettes (FractalCatalog.Palettes)
//   V      adaptive quality (half resolution while moving) on/off
//   [ ]    surface detail: epsilon x2 / x0.5
//   , .    fractal parameter -/+ (Mandelbox scale, KIFS twist, quaternion c.x, Mandelbulb power +-1)
public class Fractal3D : Fractal
{
    /// From the fastest to the best resolution.
    public RenderTexture[] textures;

    [SerializeField] private RawImage rawImage;

    private Camera rendererCamera;
    private RaymarchController raymarching;
    private SimpleCameraController cameraController;

    // For the choices of Options.Detail, in their order.
    private static readonly float[] drawDistances = { 10000f, 5000f, 2500f, 1000f };

    private static readonly float[] fogLevels = { 0f, 0.04f, 0.15f };
    private int fogIndex = 0;

    public FractalOptions3D Options { get; } = new FractalOptions3D();

    void Awake(){
        rendererCamera = GetComponent<Camera>();
        cameraController = GetComponent<SimpleCameraController>();
        raymarching = GetComponent<RaymarchController>();
    }

    void Start()
    {
        Options.Type.SetNames(FractalCatalog.Fractal3DNames(), FractalCatalog.Get3D(raymarching.type).DisplayName);

        rendererCamera.Render();
        Options.Type.Changed += () => {
            SelectType(Options.Type.Index + 1);
            Fractal3DDefinition type = FractalCatalog.Get3D(raymarching.type);
            Log(Loc.T(type.DisplayName) + ": " + Loc.T(type.Description));
        };
        Options.Iterations.Changed += value => raymarching.maxsteps = value;
        Options.Power.Changed += value => raymarching.power = value;
        Options.IfsIterations.Changed += value => raymarching.IFSIters = value;
        Options.Resolution.Changed += ResolutionChanged;
        Options.Detail.Changed += () => raymarching._RaymarchDrawDistance = drawDistances[Options.Detail.Index];
        Options.Rotation.Changed += cameraController.SetAutomaticRotation;

        SelectType(raymarching.type);
        // The scene stores power 2, which gives a shapeless bulb; start from the catalog default (8).
        if (raymarching.power < 3){
            Options.Power.Set(FractalCatalog.Get3D(raymarching.type).DefaultPower);
            raymarching.power = Options.Power.Value;
        }
        cameraController.SetAutomaticRotation(true);
        ResetCamera();
    }

    void Update(){
        if (Input.GetKeyDown(KeyCode.R)) ResetCamera();
        // Automatic rotation moves the camera every frame; adaptive quality must not treat it as movement.
        raymarching.continuousCameraMotion = Options.Rotation.On;
        HandleShortcuts();
    }

    private void ResetCamera(){
        cameraController.enabled = false;
        rendererCamera.transform.position = new Vector3(0f, 0f, -3f);
        rendererCamera.transform.localRotation = new Quaternion();
        cameraController.enabled = true;
    }

    /// type is 1-based, as RaymarchController.type.
    private void SelectType(int type){
        Fractal3DDefinition def = FractalCatalog.Get3D(type);
        raymarching.type = FractalCatalog.Find3DType(def.DisplayName);
        if (def.UsesIfsSlider){
            Options.IfsIterations.Set(def.DefaultIterations);
            raymarching.IFSIters = Options.IfsIterations.Value;
        }
    }

    private void ResolutionChanged(){
        // The choices go from the best resolution to the fastest one, the textures the other way.
        RenderTexture texture = textures[Options.Resolution.Names.Count - 1 - Options.Resolution.Index];
        rendererCamera.targetTexture = texture;
        rawImage.texture = texture;
    }

    // ---------------------------------------------------------------- shortcuts

    private void HandleShortcuts(){
        if (YAFE.UI.Toolkit.ToolkitShell.Typing) return;
        if (Input.GetKeyDown(KeyCode.H)){
            raymarching.softShadows = !raymarching.softShadows;
            LogSwitch("Soft shadows", raymarching.softShadows);
        }
        if (Input.GetKeyDown(KeyCode.O)){
            raymarching.ambientOcclusion = !raymarching.ambientOcclusion;
            LogSwitch("Ambient occlusion", raymarching.ambientOcclusion);
        }
        // G: fog ([43] M2; F hides the controls on every page of the UI Toolkit shell).
        if (Input.GetKeyDown(KeyCode.G)){
            fogIndex = (fogIndex + 1) % fogLevels.Length;
            raymarching.fogDensity = fogLevels[fogIndex];
            Log(Loc.T("Fog") + ": " + Loc.T(new[] { "Off|fog", "Light|fog", "Dense|fog" }[fogIndex]));
        }
        if (Input.GetKeyDown(KeyCode.C)){
            raymarching.colorMode = (raymarching.colorMode + 1) % (FractalCatalog.Palettes.Length + 1);
            Log(Loc.T("Colour") + ": " + Loc.T(raymarching.colorMode == 0 ? "Classic" : FractalCatalog.Palettes[raymarching.colorMode - 1].Name));
        }
        if (Input.GetKeyDown(KeyCode.V)){
            raymarching.adaptiveQuality = !raymarching.adaptiveQuality;
            LogSwitch("Adaptive quality", raymarching.adaptiveQuality);
        }
        if (Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.RightBracket)){
            float factor = Input.GetKeyDown(KeyCode.LeftBracket) ? 2f : 0.5f;
            raymarching.epsilonScale = Mathf.Clamp(raymarching.epsilonScale * factor, 0.125f, 8f);
            LogNumber("Surface epsilon", raymarching.epsilonScale, "0.###");
        }
        if (Input.GetKeyDown(KeyCode.Comma) || Input.GetKeyDown(KeyCode.Period)){
            float sign = Input.GetKeyDown(KeyCode.Comma) ? -1f : 1f;
            ChangeFractalParameter(sign);
        }
    }

    private void ChangeFractalParameter(float sign){
        Fractal3DDefinition def = FractalCatalog.Get3D(raymarching.type);
        switch (def.Keyword){
            case "_FRACTAL_MANDELBOX":
                raymarching.mandelboxScale = Mathf.Clamp(raymarching.mandelboxScale + 0.1f * sign, -3f, 3f);
                if (Mathf.Abs(raymarching.mandelboxScale) < 1.05f) raymarching.mandelboxScale = 1.05f * sign;
                LogNumber("Mandelbox scale", raymarching.mandelboxScale, "F2");
                break;
            case "_FRACTAL_KIFS":
                raymarching.kifsAngle += 0.05f * sign;
                LogNumber("KIFS angle", raymarching.kifsAngle, "F2");
                break;
            case "_FRACTAL_QUATJULIA":
                raymarching.quaternionC.x = Mathf.Clamp(raymarching.quaternionC.x + 0.02f * sign, -1f, 1f);
                LogNumber("Julia constant c (x)", raymarching.quaternionC.x, "F2");
                break;
            default:
                raymarching.power = Mathf.Clamp(raymarching.power + (int)sign, 2, 20);
                LogNumber("Power", raymarching.power, "0");
                break;
        }
    }

    private static void LogSwitch(string label, bool on){
        Log(Loc.T(label) + ": " + Loc.T(on ? "On" : "Off"));
    }

    private static void LogNumber(string label, float value, string format){
        Log(Loc.T(label) + ": " + value.ToString(format, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static void Log(string message){
        LogsController.UpdateLogs(new string[] {message}, "#ffffffff");
    }
}
