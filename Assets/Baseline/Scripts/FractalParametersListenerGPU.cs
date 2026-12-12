using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine.UI;
using YAFE.GPU;

// Preferences panel of the 2D GPU page. The dropdown options come from YAFE.GPU.FractalCatalog
// (filled at runtime with ClearOptions + AddOptions, the scene is not edited).
// Controls are looked up inside this panel first, because the CPU page uses the same tags.
//
// Keyboard shortcuts for options that have no scene control yet (ignored while an input field has focus):
//   Z       deep zoom mode: Auto / On / Off
//   [ ]     palette offset -/+
//   , .     palette density -/+
//   C       palette cycle speed: 0 / slow / fast
//   I       inside colouring: Black / Solid / Orbit
//   T       line orbit trap angle +15 degrees
//   O P     Phoenix p (real part) -/+ 0.05
public class FractalParametersListenerGPU : MonoBehaviour
{

    private MandelbrotGPU fractalMandelbrot;
    private JuliaGPU fractalJulia;

    private GameObject detail, threshold, degree;

    private int prevDeg = 2;


    private InterfaceControllerGPU interfaceController;

    private TMP_Dropdown dropdownAlgorithm, dropdownColormap, dropdownFamily;
    private Slider sliderMaxIters, sliderThreshold, sliderDegree, sliderDetail;

    private int previousMaxIters = 100, previousThreshold = 2, previousDegree = 2, previousDetail = 10;

    private TMP_InputField inputFieldMaxIters, inputFieldThreshold, inputFieldDegree, inputFieldDetail;

    private bool allowEnterMaxIters = false, allowEnterThreshold = false, allowEnterDegree = false, allowEnterDetail = false;

    private static readonly float[] cycleSpeeds = { 0f, 0.05f, 0.25f };
    private int cycleSpeedIndex = 0;

    // Start is called before the first frame update
    void Start()
    {
        threshold = FindChild("Threshold");
        detail = FindChild("Detail");
        degree = FindChild("Degree");
        dropdownAlgorithm = FindScoped<TMP_Dropdown>("DropdownAlgorithm");
        dropdownColormap = FindScoped<TMP_Dropdown>("DropdownColormap");
        dropdownFamily = FindScoped<TMP_Dropdown>("DropdownFamily");

        sliderMaxIters = FindScoped<Slider>("SliderMaxIters");
        sliderThreshold = FindScoped<Slider>("SliderThreshold");
        sliderDegree = FindScoped<Slider>("SliderDegree");
        sliderDetail = FindScoped<Slider>("SliderDetail");

        inputFieldMaxIters = FindScoped<TMP_InputField>("InputFieldMaxIters");
        inputFieldThreshold = FindScoped<TMP_InputField>("InputFieldThreshold");
        inputFieldDegree = FindScoped<TMP_InputField>("InputFieldDegree");
        inputFieldDetail = FindScoped<TMP_InputField>("InputFieldDetail");

        fractalMandelbrot = FindFirstObjectByType<MandelbrotGPU>(FindObjectsInactive.Include);
        fractalJulia = FindFirstObjectByType<JuliaGPU>(FindObjectsInactive.Include);

        interfaceController = FindFirstObjectByType<InterfaceControllerGPU>(FindObjectsInactive.Include);

        // Fill the existing dropdowns from the catalog before listening to them.
        PopulateDropdown(dropdownFamily, FractalCatalog.FamilyNames(), fractalMandelbrot.Settings.family);
        PopulateDropdown(dropdownAlgorithm, new List<string>(FractalCatalog.Algorithms), FractalCatalog.AlgorithmEscape);
        PopulateDropdown(dropdownColormap, FractalCatalog.ColorModeNames(), fractalMandelbrot.Settings.colorMode);
        ApplyDegreeRange(FractalCatalog.FindFamily(fractalMandelbrot.Settings.family));

        dropdownAlgorithm.onValueChanged.AddListener( delegate { DropdownValueChanged(dropdownAlgorithm); });
        dropdownColormap.onValueChanged.AddListener( delegate { DropdownValueChanged(dropdownColormap); });
        dropdownFamily.onValueChanged.AddListener(delegate { DropdownValueChanged(dropdownFamily); });
        sliderMaxIters.onValueChanged.AddListener( delegate { SliderValueChanged(sliderMaxIters); });
        sliderThreshold.onValueChanged.AddListener( delegate { SliderValueChanged(sliderThreshold); });
        sliderDegree.onValueChanged.AddListener( delegate { SliderValueChanged(sliderDegree); });
        sliderDetail.onValueChanged.AddListener( delegate { SliderValueChanged(sliderDetail); });

        ToggleParameters(true, false);

    }

    // ---------------------------------------------------------------- lookups

    private T FindScoped<T>(string tag) where T : Component {
        foreach (T component in GetComponentsInChildren<T>(true)){
            if (component.CompareTag(tag)) return component;
        }
        GameObject go = GameObject.FindGameObjectWithTag(tag);
        return go != null ? go.GetComponent<T>() : null;
    }

    private GameObject FindChild(string name){
        foreach (Transform t in GetComponentsInChildren<Transform>(true)){
            if (t.name == name) return t.gameObject;
        }
        return GameObject.Find(name);
    }

    private static void PopulateDropdown(TMP_Dropdown dropdown, List<string> options, string selected){
        if (dropdown == null) return;
        dropdown.ClearOptions();
        dropdown.AddOptions(options);
        int index = Mathf.Max(0, options.IndexOf(selected));
        dropdown.SetValueWithoutNotify(index);
        dropdown.RefreshShownValue();
    }

    private void ApplyDegreeRange(Family2D family){
        if (sliderDegree == null) return;
        sliderDegree.minValue = family.MinDegree;
        sliderDegree.maxValue = family.MaxDegree;
        int value = Mathf.Clamp(fractalMandelbrot.Settings.degree, family.MinDegree, family.MaxDegree);
        sliderDegree.SetValueWithoutNotify(value);
        if (inputFieldDegree != null) inputFieldDegree.text = value + "";
        previousDegree = value;
    }

    public void OnSliderEnd(){
    }

    /// The list of custom palettes changed (colour palette editor, YAFE.UI.PaletteRuntime). Fills the colormap list
    /// again and keeps the selected colour mode by its name. A renamed palette stays selected; a deleted palette
    /// gives the first colour mode. The fractals get the palette again, so changed colours show at once.
    public void RefreshColormapOptions(string renamedFrom = null, string renamedTo = null){
        if (dropdownColormap == null || fractalMandelbrot == null || fractalJulia == null){
            return;   // Start did not run yet (the page was never open); Start fills the list.
        }
        string before = fractalMandelbrot.Settings.colorMode;
        string wanted = before;
        if (renamedFrom != null && string.Equals(before, renamedFrom)){
            wanted = renamedTo;
        }
        List<string> names = FractalCatalog.ColorModeNames();
        int index = Mathf.Max(0, names.IndexOf(wanted));
        PopulateDropdown(dropdownColormap, names, names[index]);
        if (!string.Equals(names[index], before)){
            // As a choice of the user: the fractals, the options panel and the saved colormap name follow.
            dropdownColormap.onValueChanged.Invoke(index);
        }else{
            fractalMandelbrot.UpdateColormap(before);
            fractalJulia.UpdateColormap(before);
        }
    }

    private void DropdownValueChanged(TMP_Dropdown dropdown){
        string caption = dropdown.options[dropdown.value].text;
        if (dropdown == dropdownAlgorithm){
            Family2D family = FractalCatalog.FindFamily(fractalMandelbrot.Settings.family);
            if (FractalCatalog.IsHenriksen(caption) && !family.SupportsHenriksen){
                LogsController.UpdateLogs(new string[] {"Henriksen algorithm is only available for the Polynomial family."}, "#FFA600");
                dropdown.SetValueWithoutNotify(0);
                dropdown.RefreshShownValue();
                // The fractals already use the escape algorithm (this family has no Henriksen):
                // nothing changes, so keep the current degree instead of the Henriksen restore below.
                return;
            }
            fractalMandelbrot.UpdateAlgorithm(caption);
            fractalJulia.UpdateAlgorithm(caption);
            if (FractalCatalog.IsHenriksen(caption)){
                prevDeg = fractalMandelbrot.fp.degree;
                fractalMandelbrot.UpdateDegree(2);
                fractalJulia.UpdateDegree(2);
                ToggleParameters(false, true);
            }else{
                fractalMandelbrot.UpdateDegree(prevDeg);
                fractalJulia.UpdateDegree(prevDeg);
                ToggleParameters(true, false);
            }
        }
        if (dropdown == dropdownColormap){
            fractalMandelbrot.UpdateColormap(caption);
            fractalJulia.UpdateColormap(caption);
        }
        if (dropdown == dropdownFamily){
            Family2D family = FractalCatalog.FindFamily(caption);
            if (!family.SupportsHenriksen && FractalCatalog.IsHenriksen(fractalMandelbrot.fp.algorithm)){
                dropdownAlgorithm.value = 0;   // fires DropdownValueChanged -> Escape Algorithm
            }
            fractalMandelbrot.UpdateFamily(family.DisplayName);
            fractalJulia.UpdateFamily(family.DisplayName);
            ApplyDegreeRange(family);
            fractalMandelbrot.UpdateDegree((int)sliderDegree.value);
            fractalJulia.UpdateDegree((int)sliderDegree.value);
            if (interfaceController != null){
                interfaceController.RestartFractalMandelbrot();
                interfaceController.RestartFractalJulia();
            }
            if (family.Formula != Formula2D.Polynomial){
                fractalJulia.UpdateSeed(family.DefaultJuliaSeed.x, family.DefaultJuliaSeed.y);
            }
            LogsController.UpdateLogs(new string[] {family.DisplayName + ": " + family.Description}, "#ffffffff");
        }
    }

    private void SliderValueChanged(Slider slider){
        if (slider == sliderMaxIters){
            fractalMandelbrot.UpdateIterations((int) slider.value);
            fractalJulia.UpdateIterations((int) slider.value);
            inputFieldMaxIters.text = slider.value + "";
        }
        if (slider == sliderThreshold){
            fractalMandelbrot.UpdateThreshold((int) slider.value);
            fractalJulia.UpdateThreshold((int) slider.value);
            inputFieldThreshold.text = slider.value + "";
        }
        if (slider == sliderDegree){
            fractalMandelbrot.UpdateDegree((int) slider.value);
            fractalJulia.UpdateDegree((int) slider.value);
            inputFieldDegree.text = slider.value + "";
        }
        if (slider == sliderDetail){
            fractalMandelbrot.UpdateDetail((int) slider.value);
            fractalJulia.UpdateDetail((int) slider.value);
            inputFieldDetail.text = slider.value + "";
        }
    }

    void Update(){

        if (allowEnterMaxIters && (Input.GetKey (KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter))){
            StartCoroutine(OnSubmit(inputFieldMaxIters, previousMaxIters, 10, 1000));
            allowEnterMaxIters = false;
        }else{
            allowEnterMaxIters = inputFieldMaxIters.isFocused;
        }

        if (allowEnterThreshold && (Input.GetKey (KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter))){
            StartCoroutine(OnSubmit(inputFieldThreshold, previousThreshold, 2, 100));
            allowEnterThreshold = false;
        }else{
            allowEnterThreshold = inputFieldThreshold.isFocused;
        }

        if (allowEnterDegree && (Input.GetKey (KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter))){
            Family2D family = FractalCatalog.FindFamily(fractalMandelbrot.Settings.family);
            StartCoroutine(OnSubmit(inputFieldDegree, previousDegree, family.MinDegree, family.MaxDegree));
            allowEnterDegree = false;
        }else{
            allowEnterDegree = inputFieldDegree.isFocused;
        }

        if (allowEnterDetail && (Input.GetKey (KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter))){
            StartCoroutine(OnSubmit(inputFieldDetail, previousDetail, 10, 1000));
            allowEnterDetail = false;
        }else{
            allowEnterDetail = inputFieldDetail.isFocused;
        }

        HandleShortcuts();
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
        Fractal2DSettings s = fractalMandelbrot.Settings;

        if (Input.GetKeyDown(KeyCode.Z)){
            DeepZoomMode mode = fractalMandelbrot.CycleDeepZoomMode();
            fractalJulia.SetDeepZoomMode(mode);
            Log("Deep zoom: " + mode + (fractalMandelbrot.DeepZoomActive ? " (double-single active)" : " (float)"));
        }
        if (Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.RightBracket)){
            float delta = Input.GetKeyDown(KeyCode.LeftBracket) ? -0.05f : 0.05f;
            SetPaletteBoth(s.paletteOffset + delta, s.paletteScale, s.cycleSpeed);
            Log("Palette offset: " + fractalMandelbrot.Settings.paletteOffset.ToString("F2"));
        }
        if (Input.GetKeyDown(KeyCode.Comma) || Input.GetKeyDown(KeyCode.Period)){
            float factor = Input.GetKeyDown(KeyCode.Comma) ? 1f / 1.25f : 1.25f;
            SetPaletteBoth(s.paletteOffset, s.paletteScale * factor, s.cycleSpeed);
            Log("Palette density: " + fractalMandelbrot.Settings.paletteScale.ToString("F3"));
        }
        if (Input.GetKeyDown(KeyCode.C)){
            cycleSpeedIndex = (cycleSpeedIndex + 1) % cycleSpeeds.Length;
            SetPaletteBoth(s.paletteOffset, s.paletteScale, cycleSpeeds[cycleSpeedIndex]);
            Log("Palette cycle speed: " + cycleSpeeds[cycleSpeedIndex]);
        }
        if (Input.GetKeyDown(KeyCode.I)){
            InsideMode inside = (InsideMode)(((int)s.inside + 1) % 3);
            fractalMandelbrot.SetInsideMode(inside);
            fractalJulia.SetInsideMode(inside);
            Log("Inside colouring: " + inside);
        }
        if (Input.GetKeyDown(KeyCode.T)){
            float angle = s.trapAngleDegrees + 15f;
            fractalMandelbrot.SetTrapAngle(angle);
            fractalJulia.SetTrapAngle(angle);
            Log("Line trap angle: " + fractalMandelbrot.Settings.trapAngleDegrees + " deg");
        }
        if (Input.GetKeyDown(KeyCode.O) || Input.GetKeyDown(KeyCode.P)){
            float delta = Input.GetKeyDown(KeyCode.O) ? -0.05f : 0.05f;
            Vector2 p = new Vector2(Mathf.Clamp(s.phoenixP.x + delta, -1f, 1f), s.phoenixP.y);
            fractalMandelbrot.SetPhoenixP(p);
            fractalJulia.SetPhoenixP(p);
            Log("Phoenix p: " + p.x.ToString("F2"));
        }
    }

    private void SetPaletteBoth(float offset, float scale, float speed){
        fractalMandelbrot.SetPalette(offset, scale, speed);
        fractalJulia.SetPalette(offset, scale, speed);
    }

    private static void Log(string message){
        LogsController.UpdateLogs(new string[] {message}, "#ffffffff");
    }

    // ---------------------------------------------------------------- input fields

     private IEnumerator OnSubmit(TMP_InputField inputField, int previousValue, int min, int max){
        int result;
        if (inputField.text.Length == 0){
            LogsController.UpdateLogs(new string[] {inputField.name + " is empty!"}, "#FFA600");
            yield return new WaitForSeconds(0.5f);
            inputField.text = previousValue + "";
            yield break;
        }
        if (int.TryParse(inputField.text, out result)){
            if (result >= min && result <= max){
                if (inputField == inputFieldMaxIters){
                    fractalMandelbrot.UpdateIterations(result);
                    fractalJulia.UpdateIterations(result);
                    sliderMaxIters.value = result;
                    previousMaxIters = result;
                }
                if (inputField == inputFieldThreshold){
                    fractalMandelbrot.UpdateThreshold(result);
                    fractalJulia.UpdateThreshold(result);
                    sliderThreshold.value = result;
                    previousThreshold = result;
                }
                if (inputField == inputFieldDegree){
                    fractalMandelbrot.UpdateDegree(result);
                    fractalJulia.UpdateDegree(result);
                    sliderDegree.value = result;
                    previousDegree = result;
                }
                if (inputField == inputFieldDetail){
                    fractalMandelbrot.UpdateDetail(result);
                    fractalJulia.UpdateDetail(result);
                    sliderDetail.value = result;
                    previousDetail = result;
                }
            }else{
                LogsController.UpdateLogs(new string[] {"You must input a value between " + min + " and " + max +"."}, "#FFA600");
                yield return new WaitForSeconds(0.5f);
                inputField.text = previousValue.ToString("D");
            }
        }else{
            LogsController.UpdateLogs(new string[] {"Error parsing " + inputField.name + ". Cannot parse '" + inputField.text + "' to int."}, "#FFA600");
            yield return new WaitForSeconds(0.5f);
            inputField.text = previousValue.ToString("D");
        }
    }

    private void ToggleParameters(bool thr, bool det){
        threshold.SetActive(thr);
        detail.SetActive(det);
        degree.SetActive(thr);
    }

}
