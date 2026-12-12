using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using SFB;
using YAFE.Export;

/// "Save image" button of the 3D page. Export resolution "Screen": the camera's render texture (the on-screen image).
/// 1080p .. 8K: the current view raymarched again at that size, in tiles (YAFE.Export.RaymarchTiles). PNG.
/// Browsers only allow downloads from a user gesture, so on WebGL the export starts on pointer-down.
[RequireComponent(typeof(Button))]
public class ExportListener3DScene : MonoBehaviour, IPointerDownHandler {

    private Button button;

    private GameObject fractal;
    private int countMandelbulb = 0;

    void Awake() {
        button = GetComponent<Button>();
        fractal = GameObject.FindGameObjectWithTag("Mandelbulb");
    }

    void Update(){
        button.interactable = !ExportPipeline.Busy;
    }

    // The 3D page has no log line of its own: when no page log line is active, the message goes to the console only.
    private static void Log(string message, string colour){
        try { LogsController.UpdateLogs(new string[] {message}, colour); }
        catch (Exception) { Debug.Log("[YAFE-Export] " + message + " (this page has no log line)"); }
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    // Browser downloads need a user gesture: the export starts on pointer-down.
    public void OnPointerDown(PointerEventData eventData) {
        OnClick();
    }
#else
    public void OnPointerDown(PointerEventData eventData) { }

    void Start(){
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

    // ---------------------------------------------------------------- Screen: the camera's render texture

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
        RawImage image = fractal != null ? fractal.GetComponent<RawImage>() : null;
        if (image == null || image.texture == null){
            Log("Cannot save! The image is not ready (yet).", ExportPipeline.ColorWarn);
            yield break;
        }
        Texture2D texture = TextureToTexture2D(image.texture);
        byte[] data = texture.EncodeToPNG();
        Destroy(texture);
        string name = "Fractal3D_" + countMandelbulb + ".png";
        if (ExportPipeline.TestSink != null){
            ExportPipeline.TestSink(data, name);
            countMandelbulb++;
            ExportListener.ReportExported(name);
            yield break;
        }
        if (SaveScreenFile(data, name)){
            countMandelbulb++;
            Log("Image exported successfully!", ExportPipeline.ColorOk);
            ExportListener.ReportExported(name);   // the shell's success feedback ([43] M4.2)
        }
    }

    private static bool SaveScreenFile(byte[] data, string name){
#if UNITY_WEBGL && !UNITY_EDITOR
        return WebDownload.Download(name, "image/png", data);
#elif UNITY_ANDROID || UNITY_IOS
        return NativeGallery.SaveImageToGallery(data, "Fractals Album", name) == NativeGallery.Permission.Granted;
#else
        string path = StandaloneFileBrowser.SaveFilePanel("Save Image", "", name, "png");
        if (string.IsNullOrEmpty(path)) return false;
        File.WriteAllBytes(path, data);
        return true;
#endif
    }

    // ---------------------------------------------------------------- 1080p, 4K, 8K, 16K: tiled raymarch

    // The export runs on the pipeline's runner (ExportPipeline.Start), not on this button: the tab group deactivates
    // this page when another page opens, and that would stop a coroutine of this button half-way.
    private void ExportTiled(ExportPreset preset){
        string name = "Fractal3D_" + preset.Width + "x" + preset.Height + "_" + countMandelbulb + ".png";
        Func<byte[], string, bool> save = null;
#if UNITY_WEBGL && !UNITY_EDITOR
        save = (data, n) => WebDownload.Download(n, "image/png", data);
#elif UNITY_ANDROID || UNITY_IOS
        save = (data, n) => NativeGallery.SaveImageToGallery(data, "Fractals Album", n) == NativeGallery.Permission.Granted;
#else
        if (ExportPipeline.TestSink == null){
            // Ask for the file first: the render can take a while, and a closed dialog then costs nothing.
            string path = StandaloneFileBrowser.SaveFilePanel("Save Image", "", name, "png");
            if (string.IsNullOrEmpty(path)){
                Log("The image was not saved. (probably you closed the File Chooser).", ExportPipeline.ColorWarn);
                return;
            }
            name = Path.GetFileName(path);
            save = (data, n) => { File.WriteAllBytes(path, data); return true; };
        }
#endif
        ITiledRenderer renderer = CreateRenderer(preset.Width, preset.Height);
        if (renderer == null){
            Log("The 3D view cannot be exported at " + preset.Label + " (no raymarch camera or shader).", ExportPipeline.ColorWarn);
            return;
        }
        ExportPipeline.Start(new ExportRequest {
            Renderer = renderer, Format = ExportFormat.Png, FileName = name, Save = save, Log = Log,
            Done = result => { if (result.Succeeded){ countMandelbulb++; ExportListener.ReportExported(result.FileName ?? name); } }
        });
    }

    /// Tiled renderer of the camera that draws the 3D view now, with its current state (camera pose, light,
    /// fractal and rendering options) frozen in a material of its own. tileSize 0 = automatic.
    public static ITiledRenderer CreateRenderer(int width, int height, int tileSize = 0){
        RaymarchController controller = YAFE.UI.GpuCatalogOptions.ActiveRaymarch(null);
        if (controller == null || controller.EffectMaterial == null) return null;
        Camera cam = controller.CurrentCamera;
        if (cam == null) return null;
        Material material = new Material(controller.EffectMaterial.shader);
        material.hideFlags = HideFlags.HideAndDontSave;
        controller.ApplyMaterial(material, cam);
        Matrix4x4 corners = ExportGeometry.RaymarchExportCorners(cam.fieldOfView, cam.aspect, width, height);
        return new RaymarchTiles(material, corners, width, height, tileSize);
    }
}
