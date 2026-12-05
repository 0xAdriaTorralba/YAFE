using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine.UI;
using YAFE.GPU;

// 3D GPU page. The "Type Dropdown" options come from YAFE.GPU.FractalCatalog.Fractals3D (filled at runtime).
//
// Keyboard shortcuts for options without a scene control yet (the camera keeps WASDQE, Shift, R):
//   H      soft shadows on/off
//   O      ambient occlusion on/off
//   F      fog: off / light / dense
//   C      colour: Classic / palettes (FractalCatalog.Palettes)
//   V      adaptive quality (half resolution while moving) on/off
//   [ ]    surface detail: epsilon x2 / x0.5
//   , .    fractal parameter -/+ (Mandelbox scale, KIFS twist, quaternion c.x, Mandelbulb power +-1)
public class Fractal3D : Fractal
{
    private Camera rendererCamera;
    private Slider sliderDegree, sliderMaxIters, sliderIFSIters;

    private GameObject ifs, degree;

    public RenderTexture[] textures;

    private TextMeshProUGUI textDegree, textIters, textIFS;

    private RaymarchController raymarching;
    private RawImage rawImage;

    private TMP_Dropdown dropdownType, dropdownResolution, dropdownDetail;

    private SimpleCameraController cameraController;
    private Toggle automaticRotationToggle;

    private static readonly float[] fogLevels = { 0f, 0.04f, 0.15f };
    private int fogIndex = 0;


    void Awake(){
        rendererCamera = GetComponent<Camera>();
        cameraController = GetComponent<SimpleCameraController>();
        automaticRotationToggle = GameObject.Find("Automatic Cam Toggle").GetComponent<Toggle>();

        sliderDegree = GameObject.FindGameObjectWithTag("SliderDegree").GetComponent<Slider>();
        sliderMaxIters = GameObject.Find("Max Iters Slider").GetComponent<Slider>();
        sliderIFSIters = GameObject.Find("IFS Slider").GetComponent<Slider>();

        dropdownType = GameObject.Find("Type Dropdown").GetComponent<TMP_Dropdown>();
        dropdownResolution = GameObject.Find("Resolution Dropdown").GetComponent<TMP_Dropdown>();
        dropdownDetail = GameObject.Find("Detail Dropdown").GetComponent<TMP_Dropdown>();


        textDegree = GameObject.Find("Degree Label Text").GetComponent<TextMeshProUGUI>();
        textIters = GameObject.Find("Max Iters Label Text").GetComponent<TextMeshProUGUI>();
        textIFS = GameObject.Find("IFS Label Text").GetComponent<TextMeshProUGUI>();

        raymarching = GetComponent<RaymarchController>();
        rawImage = GameObject.FindGameObjectWithTag("Mandelbulb").GetComponent<RawImage>();

        ifs = GameObject.Find("IFS");
        degree = GameObject.Find("Degree");
    }

    void Start()
    {
        // Fill the type dropdown from the catalog before listening to it.
        dropdownType.ClearOptions();
        dropdownType.AddOptions(FractalCatalog.Fractal3DNames());
        dropdownType.SetValueWithoutNotify(Mathf.Clamp(raymarching.type - 1, 0, FractalCatalog.Fractals3D.Length - 1));
        dropdownType.RefreshShownValue();

        rendererCamera.Render();
        sliderDegree.onValueChanged.AddListener( delegate { SliderValueChanged(sliderDegree); });
        sliderMaxIters.onValueChanged.AddListener( delegate { SliderValueChanged(sliderMaxIters); });
        sliderIFSIters.onValueChanged.AddListener( delegate { SliderValueChanged(sliderIFSIters); });


        dropdownType.onValueChanged.AddListener( delegate { DropdownValueChanged(dropdownType); });
        dropdownDetail.onValueChanged.AddListener( delegate { DropdownValueChanged(dropdownDetail); });
        dropdownResolution.onValueChanged.AddListener( delegate { DropdownValueChanged(dropdownResolution); });

        SelectType(raymarching.type);
        // The scene stores power 2, which gives a shapeless bulb; start from the catalog default (8).
        if (raymarching.power < 3){
            int defaultPower = FractalCatalog.Get3D(raymarching.type).DefaultPower;
            sliderDegree.value = Mathf.Clamp(defaultPower, (int)sliderDegree.minValue, (int)sliderDegree.maxValue);
            raymarching.power = (int)sliderDegree.value;
            textDegree.text = raymarching.power + "";
        }
        cameraController.SetAutomaticRotation(true);
        automaticRotationToggle.onValueChanged.AddListener((value) => ToggleParallel(value));

        cameraController.enabled = false;
        rendererCamera.transform.position = new Vector3(0f, 0f, -3f);
        rendererCamera.transform.localRotation = new Quaternion();
        cameraController.enabled = true;

    }

    void Update(){
        if (Input.GetKeyDown(KeyCode.R)){
            cameraController.enabled = false;
            rendererCamera.transform.position = new Vector3(0f, 0f, -3f);
            rendererCamera.transform.localRotation = new Quaternion();
            cameraController.enabled = true;
        }
        // Automatic rotation moves the camera every frame; adaptive quality must not treat it as movement.
        raymarching.continuousCameraMotion = automaticRotationToggle.isOn;
        HandleShortcuts();
    }

    private void ToggleParallel(bool value){
        automaticRotationToggle.isOn = value;
        cameraController.SetAutomaticRotation(automaticRotationToggle.isOn);

    }

    /// type is 1-based, as RaymarchController.type.
    private void SelectType(int type){
        Fractal3DDefinition def = FractalCatalog.Get3D(type);
        raymarching.type = FractalCatalog.Find3DType(def.DisplayName);
        TogleControls(def.UsesIfsSlider, def.UsesPower);
        if (def.UsesIfsSlider){
            int iters = Mathf.Clamp(def.DefaultIterations, (int)sliderIFSIters.minValue, (int)sliderIFSIters.maxValue);
            sliderIFSIters.value = iters;   // fires SliderValueChanged -> raymarching.IFSIters
            raymarching.IFSIters = iters;
            textIFS.text = iters + "";
        }
    }

    private void DropdownValueChanged(TMP_Dropdown dropdown){
        string caption = dropdown.options[dropdown.value].text;
        if (dropdown == dropdownType){
            SelectType(dropdown.value + 1);
            Log(FractalCatalog.Get3D(raymarching.type).DisplayName + ": " + FractalCatalog.Get3D(raymarching.type).Description);
        }
        if (dropdown == dropdownResolution){
            switch(caption){
                case "High (1920x1080)":
                    rendererCamera.targetTexture = textures[3];
                    rawImage.texture = textures[3];
                    break;
                case "Medium (1280x720)":
                    rendererCamera.targetTexture = textures[2];
                    rawImage.texture = textures[2];
                    break;
                case "Low (960x540)":
                    rendererCamera.targetTexture = textures[1];
                    rawImage.texture = textures[1];
                    break;
                case "Very Low (640x360)":
                    rendererCamera.targetTexture = textures[0];
                    rawImage.texture = textures[0];
                    break;
                default:
                    rendererCamera.targetTexture = textures[0];
                    rawImage.texture = textures[0];
                    break;
            }
        }
        if (dropdown == dropdownDetail){
            switch(caption){
                case "Ultra":
                    raymarching._RaymarchDrawDistance = 10000;
                    break;
                case "High":
                    raymarching._RaymarchDrawDistance = 5000;
                    break;
                case "Medium":
                    raymarching._RaymarchDrawDistance = 2500;
                    break;
                case "Low":
                    raymarching._RaymarchDrawDistance = 1000;
                    break;
                default:
                    raymarching._RaymarchDrawDistance = 1000;
                    break;
            }
        }

    }

    private void SliderValueChanged(Slider slider){
        if (slider == sliderDegree){
            raymarching.power = (int) slider.value;
            textDegree.text = (int) slider.value + "";
        }

        if (slider == sliderMaxIters){
            raymarching.maxsteps = (int) slider.value;
            textIters.text = (int) slider.value + "";
        }
        if (slider == sliderIFSIters){
            raymarching.IFSIters = (int) slider.value;
            textIFS.text = (int) slider.value + "";
        }
    }

    private void TogleControls(bool bIFS, bool bDegree){
        ifs.SetActive(bIFS);
        degree.SetActive(bDegree);
    }

    // ---------------------------------------------------------------- shortcuts

    private static bool TextInputFocused(){
        EventSystem es = EventSystem.current;
        if (es == null || es.currentSelectedGameObject == null) return false;
        return es.currentSelectedGameObject.GetComponent<TMP_InputField>() != null
            || es.currentSelectedGameObject.GetComponent<InputField>() != null;
    }

    private void HandleShortcuts(){
        if (TextInputFocused()) return;
        if (Input.GetKeyDown(KeyCode.H)){
            raymarching.softShadows = !raymarching.softShadows;
            Log("Soft shadows: " + (raymarching.softShadows ? "on" : "off"));
        }
        if (Input.GetKeyDown(KeyCode.O)){
            raymarching.ambientOcclusion = !raymarching.ambientOcclusion;
            Log("Ambient occlusion: " + (raymarching.ambientOcclusion ? "on" : "off"));
        }
        if (Input.GetKeyDown(KeyCode.F)){
            fogIndex = (fogIndex + 1) % fogLevels.Length;
            raymarching.fogDensity = fogLevels[fogIndex];
            Log("Fog density: " + fogLevels[fogIndex]);
        }
        if (Input.GetKeyDown(KeyCode.C)){
            raymarching.colorMode = (raymarching.colorMode + 1) % (FractalCatalog.Palettes.Length + 1);
            Log("Colour: " + (raymarching.colorMode == 0 ? "Classic" : FractalCatalog.Palettes[raymarching.colorMode - 1].Name));
        }
        if (Input.GetKeyDown(KeyCode.V)){
            raymarching.adaptiveQuality = !raymarching.adaptiveQuality;
            Log("Adaptive quality: " + (raymarching.adaptiveQuality ? "on" : "off"));
        }
        if (Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.RightBracket)){
            float factor = Input.GetKeyDown(KeyCode.LeftBracket) ? 2f : 0.5f;
            raymarching.epsilonScale = Mathf.Clamp(raymarching.epsilonScale * factor, 0.125f, 8f);
            Log("Surface epsilon x" + raymarching.epsilonScale);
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
                Log("Mandelbox scale: " + raymarching.mandelboxScale.ToString("F2"));
                break;
            case "_FRACTAL_KIFS":
                raymarching.kifsAngle += 0.05f * sign;
                Log("KIFS twist: " + raymarching.kifsAngle.ToString("F2") + " rad");
                break;
            case "_FRACTAL_QUATJULIA":
                raymarching.quaternionC.x = Mathf.Clamp(raymarching.quaternionC.x + 0.02f * sign, -1f, 1f);
                Log("Quaternion c.x: " + raymarching.quaternionC.x.ToString("F2"));
                break;
            default:
                raymarching.power = Mathf.Clamp(raymarching.power + (int)sign, 2, 20);
                textDegree.text = raymarching.power + "";
                Log("Power: " + raymarching.power);
                break;
        }
    }

    private static void Log(string message){
        LogsController.UpdateLogs(new string[] {message}, "#ffffffff");
    }
}
