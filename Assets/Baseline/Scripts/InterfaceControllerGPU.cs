using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System;
using UnityEngine.EventSystems;
using TMPro;

public class InterfaceControllerGPU : MonoBehaviour
{

    private TextMeshProUGUI mandelbrotNumber, juliaNumber;

    private GameObject mandelbrotGPU, juliaGPU;

    private MandelbrotGPU fractalMandelbrot;
    private JuliaGPU fractalJulia;

    private CoordinatesListener clMandelbrot, clJulia;
    private GameObject eventSystem;

    private CameraMovementController cameraMandelbrot, cameraJulia;

    private TextMeshProUGUI textZoomM, textPanXM, textPanYM;
    private TextMeshProUGUI textZoomJ, textPanXJ, textPanYJ;

    private TMP_InputField realPartJulia, imaginaryPartJulia;
    
    private Toggle smoothToggle;

    private Button refreshMandelbrot, refreshJulia;

    private const string format = "F7";

    private double rezM, imzM, rezJ, imzJ;

    private List<TextMeshProUGUI> inputFields;
    private List<TMP_InputField>  inputFieldsJulia;

    private List<string> previousValues, previousValuesJulia;
    
    private bool allowEnter, allowEnterJulia, reverse = false;


    private double defaultZoom, defaultMovement;
    void Awake()
    {
        
        // Finds
        mandelbrotNumber = GameObject.Find("Complex Number Mandelbrot/Mandelbrot Text").GetComponent<TextMeshProUGUI>();
        juliaNumber = GameObject.Find("Complex Number Julia/Julia Text").GetComponent<TextMeshProUGUI>();

        mandelbrotGPU = GameObject.Find("Mandelbrot Auxiliar Renderer");
        mandelbrotGPU.SetActive(false);

        juliaGPU = GameObject.Find("Julia Auxiliar Renderer");
        juliaGPU.SetActive(false);

        fractalMandelbrot = GameObject.FindGameObjectWithTag("Mandelbrot").GetComponent<MandelbrotGPU>();
        fractalJulia = GameObject.FindGameObjectWithTag("Julia").GetComponent<JuliaGPU>();

        cameraMandelbrot = GameObject.FindGameObjectWithTag("Mandelbrot").GetComponent<CameraMovementController>();
        cameraJulia = GameObject.FindGameObjectWithTag("Julia").GetComponent<CameraMovementController>();
        juliaSeed = YAFE.UI.FractalGpuBridge.SeedGetter(fractalJulia);
        if (juliaSeed != null) lastSeenSeed = juliaSeed();


        clMandelbrot = GameObject.FindGameObjectWithTag("Mandelbrot").GetComponent<CoordinatesListener>();
        clJulia = GameObject.FindGameObjectWithTag("Julia").GetComponent<CoordinatesListener>();


        textZoomM = GameObject.Find("Utilities Mandelbrot/Text Inputs/Zoom Value").GetComponent<TextMeshProUGUI>();
        textPanXM = GameObject.Find("Utilities Mandelbrot/Text Inputs/Pan X Value").GetComponent<TextMeshProUGUI>();
        textPanYM = GameObject.Find("Utilities Mandelbrot/Text Inputs/Pan Y Value").GetComponent<TextMeshProUGUI>();

        textZoomJ = GameObject.Find("Utilities Julia/Text Inputs/Zoom Value").GetComponent<TextMeshProUGUI>();
        textPanXJ = GameObject.Find("Utilities Julia/Text Inputs/Pan X Value").GetComponent<TextMeshProUGUI>();
        textPanYJ = GameObject.Find("Utilities Julia/Text Inputs/Pan Y Value").GetComponent<TextMeshProUGUI>();

        realPartJulia = GameObject.Find("Complex Number Julia/Input Real Julia").GetComponent<TMP_InputField>();
        imaginaryPartJulia = GameObject.Find("Complex Number Julia/Input Imaginary Julia").GetComponent<TMP_InputField>();

        smoothToggle = GameObject.FindGameObjectWithTag("SmoothToggle").GetComponent<Toggle>();

        refreshMandelbrot = GameObject.Find("Utilities Mandelbrot/Refresh").GetComponent<Button>();
        refreshJulia = GameObject.Find("Utilities Julia/Refresh").GetComponent<Button>();


        inputFields = new List<TextMeshProUGUI>();
        inputFieldsJulia = new List<TMP_InputField>();
        previousValues = new List<string>();
        previousValuesJulia = new List<string>();

        inputFields.Add(textZoomM);
        inputFields.Add(textPanXM);
        inputFields.Add(textPanYM);
        
        inputFields.Add(textZoomJ);
        inputFields.Add(textPanXJ);
        inputFields.Add(textPanYJ);

        inputFieldsJulia.Add(realPartJulia);
        inputFieldsJulia.Add(imaginaryPartJulia);

        eventSystem = GameObject.FindGameObjectWithTag("EventSystem");

        defaultZoom = 0.5;
        defaultMovement = 0.1;
        

    }

    void Start(){
 
        textZoomM.text = fractalMandelbrot.rp.xmax.ToString(format);
        textZoomJ.text = fractalJulia.rp.xmax.ToString(format);

        textPanXM.text = fractalMandelbrot.rp.panX.ToString(format);
        textPanXJ.text = fractalJulia.rp.panX.ToString(format);

        textPanYM.text = fractalMandelbrot.rp.panY.ToString(format);
        textPanYJ.text = fractalJulia.rp.panY.ToString(format);

        previousValues.Add(textZoomM.text);
        previousValues.Add(textPanXM.text);
        previousValues.Add(textPanYM.text);

        previousValues.Add(textZoomJ.text);
        previousValues.Add(textPanXJ.text);
        previousValues.Add(textPanYJ.text);

        previousValuesJulia.Add("0.0");
        previousValuesJulia.Add("0.0");

        refreshMandelbrot.onClick.AddListener(() => RestartFractalMandelbrot());
        refreshJulia.onClick.AddListener(() => RestartFractalJulia());
        smoothToggle.onValueChanged.AddListener((value) => OnValueChangedToggle(value));
        
        allowEnter = false;
        allowEnterJulia = false;

        

    }

    void OnEnable(){
        StartCoroutine(ListenerFractal(fractalMandelbrot, clMandelbrot, mandelbrotNumber));
        StartCoroutine(ListenerFractal(fractalJulia, clJulia, juliaNumber));
    }

    private void OnValueChangedToggle(bool value){
        cameraMandelbrot.ToggleSmoothMovement();
        cameraJulia.ToggleSmoothMovement();
    }


    public void RestartFractalMandelbrot(){
        cameraMandelbrot.SetZoom(2.0f);
        cameraMandelbrot.SetPosition(0.0f, 0.0f);

    }

   

    public void RestartFractalJulia(){
        cameraJulia.SetZoom(2.0f);
        cameraJulia.SetPosition(0.0f, 0.0f);
    }

    // Sets the Julia constant c (mouse on the Mandelbrot view, or a tap on touch screens).
    public void SelectJuliaSeed(double re, double im){
        rezM = re;
        imzM = im;
        fractalJulia.UpdateSeed((float)re, (float)im);
        RestartFractalJulia();
        realPartJulia.text = re.ToString(format);
        imaginaryPartJulia.text = im.ToString(format);
    }

    // Reset view button (touch screens); same as the R key over each view.
    public void ResetViews(){
        RestartFractalMandelbrot();
        RestartFractalJulia();
    }

    private void RefreshFractalJulia(double rez, double imz){
        inputFields[3].text = "2.0";
        inputFields[4].text = inputFields[5].text = "0.0";
        UpdateJuliaRenderingValues();
        fractalJulia.UpdateSeed((float)rez, (float) imz);
    }


    // Update is called once per frame
    void Update()
    {
        if (clMandelbrot.getIsPointerIn() && Input.GetKey(KeyCode.R)){
            RestartFractalMandelbrot();
        }

        if (clJulia.getIsPointerIn() && Input.GetKey(KeyCode.R)){
            RestartFractalJulia();
        }

        bool touchActive = YAFE.Input.TouchGuard.Active;
        // With the UI Toolkit shell the left button pans and a click or a hold picks c in FractalGestureInput ([43] task D).
        if(!touchActive && !YAFE.UI.Toolkit.ToolkitSwitch.On && Input.GetMouseButton(0) && clMandelbrot.getIsPointerIn()){
            SelectJuliaSeed(rezM, imzM);
        }


        if (allowEnterJulia && (Input.GetKey (KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter))){
            StartCoroutine(OnSubmitJulia());
            allowEnterJulia = false;
        }else{
            allowEnterJulia = realPartJulia.isFocused || imaginaryPartJulia.isFocused;
        }

        SyncJuliaSeedFields();

        textPanXM.text = FormatValue(fractalMandelbrot.rp.panX, fractalMandelbrot.rp.xmax);
        textPanYM.text = FormatValue(fractalMandelbrot.rp.panY, fractalMandelbrot.rp.xmax);
        textZoomM.text = FormatZoom(fractalMandelbrot.rp.xmax);
        textPanXJ.text = FormatValue(fractalJulia.rp.panX, fractalJulia.rp.xmax);
        textPanYJ.text = FormatValue(fractalJulia.rp.panY, fractalJulia.rp.xmax);
        textZoomJ.text = FormatZoom(fractalJulia.rp.xmax);


         // Input Fields management through Tab and LShifh + Tabs :)
        if (Input.GetKey(KeyCode.LeftShift)){
            reverse = true;
        }else{
            reverse = false;
        }

        if (Input.GetKeyDown(KeyCode.Tab)) {
            if (reverse){
                if (allowEnterJulia){
                    for (int i = 1; i >= 0; i--){
                        if (inputFieldsJulia[i].isFocused){
                            inputFieldsJulia[i].text = previousValuesJulia[i];
                            inputFieldsJulia[(i-1) % 2].Select();
                        }else{
                            inputFieldsJulia[0].text = previousValuesJulia[0];
                            inputFieldsJulia[1].Select();
                        }
                        break;
                    }
                }
            }else{
                if (allowEnterJulia){
                    for (int i = 0; i < 2; i++){
                        if (inputFieldsJulia[i].isFocused){
                            inputFieldsJulia[(i+1) % 2].Select();
                            break;
                        }
                    }
                }
            }

        }

        
    }

    private IEnumerator OnSubmitJulia(){
        yield return new WaitForEndOfFrame();
        double result;
        bool error = false;
        bool changed = false;
        for (int i = 0; i < 2; i++){
            if (!string.Equals(inputFieldsJulia[i].text, previousValuesJulia[i])){
                changed = true;
            }
            if (inputFieldsJulia[i].text.Length == 0){
                LogsController.UpdateLogs(new string[] {inputFieldsJulia[i].name + " is empty!"}, "#FFA600");
                yield return new WaitForSeconds(0.5f);
                inputFieldsJulia[i].text = previousValuesJulia[i];
                error = true;
            }
            if (double.TryParse(inputFieldsJulia[i].text, out result)){
                inputFieldsJulia[i].text = result.ToString(format);
                continue;
            }else{
                LogsController.UpdateLogs(new string[] {"Error parsing " + inputFieldsJulia[i].name + ". Cannot parse '" + inputFieldsJulia[i].text + "' to double."}, "#FFA600");
                yield return new WaitForSeconds(0.5f);
                inputFieldsJulia[i].text = previousValuesJulia[i];
                error = true;
            }
        }
        if (!error && changed){
            rezM = double.Parse(inputFieldsJulia[0].text);
            imzM = double.Parse(inputFieldsJulia[1].text);
            RefreshFractalJulia(rezM, imzM);
        }

        for (int i = 0; i < previousValuesJulia.Count - 1; i++){
            previousValuesJulia[i] = inputFieldsJulia[i].text;
        }
    }


    // Values are parsed as double; the camera controllers keep double precision and pass it on to the
    // fractal (double API on the GPU branch, float on master). The camera pushes the view every frame.
    private void UpdateMandelbrotRenderingValues(){
        cameraMandelbrot.SetZoom(Double.Parse(inputFields[0].text));
        cameraMandelbrot.SetPosition(Double.Parse(inputFields[1].text), Double.Parse(inputFields[2].text));
    }

    private void UpdateJuliaRenderingValues(){
        cameraJulia.SetZoom(Double.Parse(inputFields[3].text));
        cameraJulia.SetPosition(Double.Parse(inputFields[4].text), Double.Parse(inputFields[5].text));
    }

    // Enough decimals to show the position at the current zoom (F7 hides everything below 1e-7).
    private static string FormatValue(double value, double zoom){
        double z = Math.Abs(zoom);
        if (z <= 0.0 || z >= 1e-4) return value.ToString(format);
        int decimals = Math.Min(16, (int)Math.Ceiling(-Math.Log10(z)) + 4);
        return value.ToString("F" + decimals);
    }

    private static string FormatZoom(double zoom){
        double z = Math.Abs(zoom);
        return z > 0.0 && z < 1e-4 ? zoom.ToString("E6") : zoom.ToString(format);
    }

    // The Julia constant can also change outside this controller (the GPU branch sets a default seed
    // per fractal family). Keep c, Re(c) and Im(c) in step with the fractal.
    private Func<Vector2> juliaSeed;
    private Vector2 lastSeenSeed;

    private void SyncJuliaSeedFields(){
        if (juliaSeed == null) return;
        Vector2 seed = juliaSeed();
        if (seed == lastSeenSeed) return;
        lastSeenSeed = seed;
        if (Math.Abs(seed.x - rezM) < 1e-6 && Math.Abs(seed.y - imzM) < 1e-6) return;
        rezM = seed.x;
        imzM = seed.y;
        realPartJulia.text = rezM.ToString(format);
        imaginaryPartJulia.text = imzM.ToString(format);
    }

    IEnumerator ListenerFractal(FractalGPU fractal, CoordinatesListener coordinatesListener, TextMeshProUGUI text){
        while (true){
            if (coordinatesListener.getIsPointerIn()){
                if (fractal is MandelbrotGPU){
                    rezM = fractal.GetViewPortX(coordinatesListener.getX());
                    imzM = fractal.GetViewPortY(coordinatesListener.getY());
                    if (imzM < 0) text.text = "c = "+ rezM.ToString(format) + " - i "+ Math.Abs(imzM).ToString(format);
                    else text.text = "c = "+ rezM.ToString(format) + " + i "+ imzM.ToString(format);
                }else if (fractal is JuliaGPU){
                    rezJ = fractal.GetViewPortX(coordinatesListener.getX());
                    imzJ = fractal.GetViewPortY(coordinatesListener.getY());
                    if (imzJ < 0) text.text = "z = "+ rezJ.ToString(format) + " - i "+ Math.Abs(imzJ).ToString(format);
                    else text.text = "z = "+ rezJ.ToString(format) + " + i "+ imzJ.ToString(format);
                }
                
            }
            yield return new WaitForEndOfFrame();

        }
    }


}
