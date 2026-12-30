using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using SFB;
using YAFE.Export;
using YAFE.Localization;

/// Image export of a view of the 2D pages (on the object of the view). The export rows of the shell start it.
/// The "Export resolution" row (YAFE.Export.ExportSelection) decides what is exported:
///   Screen      the on-screen image (GPU: the auxiliary camera's render texture; CPU: the sprite texture);
///   1080p .. 8K the current view rendered again at that size, in tiles (YAFE.Export), independent of the screen.
[RequireComponent(typeof(Fractal))]
public class ExportListener : MonoBehaviour {

    /// Browsers only allow downloads from a user gesture, so on WebGL the export starts on pointer-down.
#if UNITY_WEBGL && !UNITY_EDITOR
    public const bool StartsOnPointerDown = true;
#else
    public const bool StartsOnPointerDown = false;
#endif

    // GPU views: the camera and the quad that render the image of the Screen export. They are on only for that.
    [SerializeField] private GameObject auxiliaryRenderer;

    private Fractal fractal;
    private int countMandelbrot = 0;
    private int countJulia = 0;

    /// An export of a 2D page finished and the file was saved (Screen and tiled sizes; also with ExportPipeline.TestSink).
    /// The argument is the file name. The UI Toolkit shell plays its success feedback here ([43] M4.1). The 3D page
    /// tells it with ReportExported.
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

    /// The view is complete and no export runs.
    public bool Ready { get { return fractal.GetFinished() && !ExportPipeline.Busy; } }

    void Awake() {
        fractal = GetComponent<Fractal>();
        if (auxiliaryRenderer != null) auxiliaryRenderer.SetActive(false);
    }

    // The log line of the page. An export can end on a page without a log line (3D page, home page): then the
    // message goes to the console only.
    public static void Log(string message, string colour){
        try { LogsController.UpdateLogs(new string[] {message}, colour); }
        catch (Exception) { Debug.Log("[YAFE-Export] " + message + " (this page has no log line)"); }
    }

    private void CountExport(){
        if (IsMandelbrot) countMandelbrot++; else countJulia++;
    }

    public void Export(ExportFormat format) {
        if (ExportPipeline.Busy){
            Log(Loc.T("An export is already running."), ExportPipeline.ColorWarn);
            return;
        }
        ExportPreset preset = ExportSelection.Selected;
        if (preset.IsScreen){
            StartCoroutine(ExportScreen(format));
        }else{
            ExportTiled(preset, format);
        }
    }

    // ---------------------------------------------------------------- Screen: the on-screen image

    public static Texture2D TextureToTexture2D(Texture texture)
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

    private IEnumerator ExportScreen(ExportFormat format){
        Texture2D texture = null;
        bool temporary = false;
        if (fractal is FractalGPU){
            // The auxiliary camera renders the fractal quad into the RawImage's render texture.
            if (auxiliaryRenderer != null) auxiliaryRenderer.SetActive(true);
            yield return new WaitForSeconds(0.1f);
            Texture source = fractal.GetComponent<RawImage>().texture;
            if (source != null){
                texture = TextureToTexture2D(source);
                temporary = true;
            }
            if (auxiliaryRenderer != null) auxiliaryRenderer.SetActive(false);
        }
        if (fractal is FractalCPU){
            Image image = fractal.GetComponent<Image>();
            if (image != null && image.sprite != null) texture = image.sprite.texture;
        }
        if (texture == null){
            Log(Loc.T("The image is still being drawn. Export when it is complete."), ExportPipeline.ColorWarn);
            yield break;
        }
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
            Log(Loc.T("Image exported."), ExportPipeline.ColorOk);
            ReportExported(name);
        }else{
            Log(Loc.T("The image was not saved."), ExportPipeline.ColorWarn);
        }
    }

    public static bool SaveScreenFile(byte[] data, string name, ExportFormat format){
#if UNITY_WEBGL && !UNITY_EDITOR
        return WebDownload.Download(name, ExportEncoder.MimeType(format), data);
#elif UNITY_ANDROID || UNITY_IOS
        return SaveToPhotos(data, name);
#else
        string path = StandaloneFileBrowser.SaveFilePanel(Loc.T("Save image"), "", name, ExportEncoder.Extension(format).Substring(1));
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
            Log(Loc.T("The image was not saved to Photos. Allow YAFE to add photos in the device settings."), ExportPipeline.ColorWarn);
        });
        return true;
    }
#endif

    // ---------------------------------------------------------------- 1080p, 4K, 8K, 16K: tiled render

    // The export runs on the pipeline's runner (ExportPipeline.Start), not on this object: its page is
    // deactivated when another page opens, and that would stop a coroutine of this object half-way.
    private void ExportTiled(ExportPreset preset, ExportFormat format){
        // Create the renderer first: its size can differ from the preset (an orbit image above its size limit
        // exports the screen image), and the file name must give the real size.
        ITiledRenderer renderer = CreateRenderer(preset.Width, preset.Height);
        if (renderer == null){
            Log(Loc.T("This view cannot be exported at {0}.", preset.Label), ExportPipeline.ColorWarn);
            return;
        }
        string name = Prefix + renderer.Width + "x" + renderer.Height + "_" + Count + ExportEncoder.Extension(format);
        Func<byte[], string, bool> save;
        if (!ChooseTarget(ref name, format, out save)){
            renderer.Dispose();
            return;
        }
        ExportPipeline.Start(new ExportRequest {
            Renderer = renderer, Format = format, FileName = name, Save = save, Log = Log,
            Done = result => { if (result.Succeeded){ CountExport(); ReportExported(result.FileName ?? name); } }
        });
    }

    /// Where a tiled export goes: a browser download, Photos, or a file of the save dialog, which can change the name.
    /// The dialog comes before the render: the render can take a while, and a closed dialog then costs nothing.
    /// False when the user closed the dialog. save is null when a test takes the image (ExportPipeline.TestSink).
    public static bool ChooseTarget(ref string name, ExportFormat format, out Func<byte[], string, bool> save){
        save = null;
#if UNITY_WEBGL && !UNITY_EDITOR
        save = (data, n) => WebDownload.Download(n, ExportEncoder.MimeType(format), data);
#elif UNITY_ANDROID || UNITY_IOS
        save = SaveToPhotos;
#else
        if (ExportPipeline.TestSink == null){
            string path = StandaloneFileBrowser.SaveFilePanel(Loc.T("Save image"), "", name, ExportEncoder.Extension(format).Substring(1));
            if (string.IsNullOrEmpty(path)){
                Log(Loc.T("The image was not saved."), ExportPipeline.ColorWarn);
                return false;
            }
            name = Path.GetFileName(path);
            save = (data, n) => { File.WriteAllBytes(path, data); return true; };
        }
#endif
        return true;
    }

    /// The tiled renderer of this view, from its current (on-screen) state. tileSize: GPU tile edge or
    /// CPU band rows; 0 = automatic (tests pass small sizes to force many tiles).
    public ITiledRenderer CreateRenderer(int width, int height, int tileSize = 0){
        FractalGPU gpu = fractal as FractalGPU;
        if (gpu != null) return new GpuFractalTiles(gpu.Settings, width, height, Time.timeSinceLevelLoad, tileSize);
        FractalCPU cpu = fractal as FractalCPU;
        if (cpu != null) return new CpuFractalTiles(cpu.BuildParams(), width, height, tileSize);
        return null;
    }
}
