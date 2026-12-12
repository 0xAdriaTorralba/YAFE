using System;
using System.Collections;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SFB;
using YAFE.Export;

/// Export button of the 2D pages ("Save Mandelbrot Button" / "Save Julia Button", on the CPU and the GPU page).
/// The "Export resolution" row (YAFE.Export.ExportSelection) decides what is exported:
///   Screen      the on-screen image (GPU: the auxiliary camera's render texture; CPU: the sprite texture);
///   1080p .. 8K the current view rendered again at that size, in tiles (YAFE.Export), independent of the screen.
/// The file format comes from the format dropdown of the same page (PNG or JPG).
/// Browsers only allow downloads from a user gesture, so on WebGL the export starts on pointer-down.
[RequireComponent(typeof(Button))]
public class ExportListener : MonoBehaviour, IPointerDownHandler {

    public GameObject mandelbrotGPU, juliaGPU;

    public GameObject GOfractal;

    private Button button;
    private Fractal fractal;
    private TMP_Dropdown formatDropdown;
    private int countMandelbrot = 0;
    private int countJulia = 0;

    /// An export of a 2D page finished and the file was saved (Screen and tiled sizes; also with ExportPipeline.TestSink).
    /// The argument is the file name. The UI Toolkit shell plays its success feedback here ([43] M4.1). Other export
    /// buttons (the 3D page) can tell it with ReportExported.
    public static event Action<string> Exported;

    public static void ReportExported(string fileName){
        Action<string> handler = Exported;
        if (handler == null) return;
        try { handler(fileName); }
        catch (Exception e) { Debug.LogException(e); }
    }

    private bool IsMandelbrot { get { return fractal is MandelbrotCPU || fractal is MandelbrotGPU; } }
    private string Prefix { get { return IsMandelbrot ? "MandelbrotImage_" : "JuliaImage_"; } }
    private int Count { get { return IsMandelbrot ? countMandelbrot : countJulia; } }

    void Awake() {
        button = GetComponent<Button>();
        fractal = GOfractal.GetComponent<Fractal>();
        formatDropdown = FindNearestDropdown(IsMandelbrot ? "Format Mandelbrot Dropdown" : "Format Julia Dropdown");
    }

    void Update(){
        button.interactable = fractal.GetFinished() && !ExportPipeline.Busy;
    }

    /// The format dropdown of this button's page. Both 2D pages have dropdowns with the same names, so the search
    /// starts at the button and goes up: the first ancestor that holds one is the page of the button.
    private TMP_Dropdown FindNearestDropdown(string name){
        for (Transform t = transform.parent; t != null; t = t.parent){
            foreach (TMP_Dropdown d in t.GetComponentsInChildren<TMP_Dropdown>(true)){
                if (d.name == name) return d;
            }
        }
        GameObject go = GameObject.Find(name);
        return go != null ? go.GetComponent<TMP_Dropdown>() : null;
    }

    private ExportFormat CurrentFormat(){
        if (formatDropdown == null || formatDropdown.options.Count == 0) return ExportFormat.Png;
        int i = Mathf.Clamp(formatDropdown.value, 0, formatDropdown.options.Count - 1);
        return ExportEncoder.FromName(formatDropdown.options[i].text);
    }

    // The log line of the page. An export can end on a page without a log line (3D page, home page): then the
    // message goes to the console only.
    private static void Log(string message, string colour){
        try { LogsController.UpdateLogs(new string[] {message}, colour); }
        catch (Exception) { Debug.Log("[YAFE-Export] " + message + " (this page has no log line)"); }
    }

    private void CountExport(){
        if (IsMandelbrot) countMandelbrot++; else countJulia++;
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    // Browser downloads need a user gesture: the export starts on pointer-down.
    public void OnPointerDown(PointerEventData eventData) {
        OnClick();
    }
#else
    public void OnPointerDown(PointerEventData eventData) { }

    void Start() {
        button.onClick.AddListener(OnClick);
    }
#endif

    public void OnClick() {
        if (ExportPipeline.Busy){
            Log("An export is already running.", ExportPipeline.ColorWarn);
            return;
        }
        ExportPreset preset = ExportSelection.Selected;
        if (preset.IsScreen){
            StartCoroutine(ExportScreen());
        }else{
            ExportTiled(preset);
        }
    }

    // ---------------------------------------------------------------- Screen: the on-screen image

    private static Texture2D TextureToTexture2D(Texture texture)
    {
        Texture2D texture2D = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
        RenderTexture currentRT = RenderTexture.active;
        RenderTexture renderTexture = RenderTexture.GetTemporary(texture.width, texture.height, 32);
        Graphics.Blit(texture, renderTexture);

        RenderTexture.active = renderTexture;
        texture2D.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
        texture2D.Apply();

        RenderTexture.active = currentRT;
        RenderTexture.ReleaseTemporary(renderTexture);
        return texture2D;
    }

    private IEnumerator ExportScreen(){
        Texture2D texture = null;
        bool temporary = false;
        if (fractal is FractalGPU){
            // The auxiliary camera renders the fractal quad into the RawImage's render texture.
            GameObject aux = fractal is MandelbrotGPU ? mandelbrotGPU : juliaGPU;
            if (aux != null) aux.SetActive(true);
            yield return new WaitForSeconds(0.1f);
            Texture source = fractal.GetComponent<RawImage>().texture;
            if (source != null){
                texture = TextureToTexture2D(source);
                temporary = true;
            }
            if (aux != null) aux.SetActive(false);
        }
        if (fractal is FractalCPU){
            Image image = fractal.GetComponent<Image>();
            if (image != null && image.sprite != null) texture = image.sprite.texture;
        }
        if (texture == null){
            Log("Cannot save! The image is not completed (yet).", ExportPipeline.ColorWarn);
            yield break;
        }
        ExportFormat format = CurrentFormat();
        byte[] data = format == ExportFormat.Jpg ? texture.EncodeToJPG() : texture.EncodeToPNG();
        if (temporary) Destroy(texture);
        string name = Prefix + Count + ExportEncoder.Extension(format);
        if (ExportPipeline.TestSink != null){
            ExportPipeline.TestSink(data, name);
            CountExport();
            ReportExported(name);
            yield break;
        }
        if (SaveScreenFile(data, name, format)){
            CountExport();
            Log("Image exported successfully!", ExportPipeline.ColorOk);
            ReportExported(name);
        }else{
            Log("The image was not saved. (probably you closed the File Chooser).", ExportPipeline.ColorWarn);
        }
    }

    private static bool SaveScreenFile(byte[] data, string name, ExportFormat format){
#if UNITY_WEBGL && !UNITY_EDITOR
        return WebDownload.Download(name, ExportEncoder.MimeType(format), data);
#elif UNITY_ANDROID || UNITY_IOS
        return SaveToPhotos(data, name);
#else
        string path = StandaloneFileBrowser.SaveFilePanel("Save Image", "", name, ExportEncoder.Extension(format).Substring(1));
        if (string.IsNullOrEmpty(path)) return false;
        File.WriteAllBytes(path, data);
        return true;
#endif
    }

#if UNITY_ANDROID || UNITY_IOS
    // The phone apps save into Photos (the gallery on Android); the 3D page uses this too. NativeGallery 1.9 asks for
    // the access itself and saves in the background: the result comes later, in the callback. On iOS 14 and later it
    // needs only the "add photos" access, and the image goes to the library (the album name is for Android and older
    // iOS). The return value is true when the save started. A failure comes later: a warning in the page log line and
    // in the console ("[YAFE-Export] Photos: <name> not saved").
    public static bool SaveToPhotos(byte[] data, string name){
        Debug.Log("[YAFE-Export] Photos: saving " + name + " (" + data.Length + " bytes)");
        NativeGallery.SaveImageToGallery(data, "Fractals Album", name, (success, path) => {
            if (success){
                Debug.Log("[YAFE-Export] Photos: saved " + name);
                return;
            }
            Debug.LogWarning("[YAFE-Export] Photos: " + name + " not saved");
            Log("The image was not saved to Photos. Allow YAFE to add photos in Settings.", ExportPipeline.ColorWarn);
        });
        return true;
    }
#endif

    // ---------------------------------------------------------------- 1080p, 4K, 8K, 16K: tiled render

    // The export runs on the pipeline's runner (ExportPipeline.Start), not on this button: the tab group deactivates
    // this page when another page opens, and that would stop a coroutine of this button half-way.
    private void ExportTiled(ExportPreset preset){
        ExportFormat format = CurrentFormat();
        // Create the renderer first: its size can differ from the preset (an orbit image above its size limit
        // exports the screen image), and the file name must give the real size.
        ITiledRenderer renderer = CreateRenderer(preset.Width, preset.Height);
        if (renderer == null){
            Log("This view cannot be exported at " + preset.Label + ".", ExportPipeline.ColorWarn);
            return;
        }
        string name = Prefix + renderer.Width + "x" + renderer.Height + "_" + Count + ExportEncoder.Extension(format);
        Func<byte[], string, bool> save = null;
#if UNITY_WEBGL && !UNITY_EDITOR
        save = (data, n) => WebDownload.Download(n, ExportEncoder.MimeType(format), data);
#elif UNITY_ANDROID || UNITY_IOS
        save = SaveToPhotos;
#else
        if (ExportPipeline.TestSink == null){
            // Ask for the file first: the render can take a while, and a closed dialog then costs nothing.
            string path = StandaloneFileBrowser.SaveFilePanel("Save Image", "", name, ExportEncoder.Extension(format).Substring(1));
            if (string.IsNullOrEmpty(path)){
                renderer.Dispose();
                Log("The image was not saved. (probably you closed the File Chooser).", ExportPipeline.ColorWarn);
                return;
            }
            name = Path.GetFileName(path);
            save = (data, n) => { File.WriteAllBytes(path, data); return true; };
        }
#endif
        ExportPipeline.Start(new ExportRequest {
            Renderer = renderer, Format = format, FileName = name, Save = save, Log = Log,
            Done = result => { if (result.Succeeded){ CountExport(); ReportExported(result.FileName ?? name); } }
        });
    }

    /// The tiled renderer of this button's fractal, from its current (on-screen) state. tileSize: GPU tile edge or
    /// CPU band rows; 0 = automatic (tests pass small sizes to force many tiles).
    public ITiledRenderer CreateRenderer(int width, int height, int tileSize = 0){
        FractalGPU gpu = fractal as FractalGPU;
        if (gpu != null) return new GpuFractalTiles(gpu.Settings, width, height, Time.timeSinceLevelLoad, tileSize);
        FractalCPU cpu = fractal as FractalCPU;
        if (cpu != null) return new CpuFractalTiles(cpu.BuildParams(), width, height, tileSize);
        return null;
    }
}
