using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using YAFE.Export;
using YAFE.Localization;

/// Image export of the 3D page (on the object of the viewer). The export row of the shell starts it.
/// Export resolution "Screen": the camera's render texture (the on-screen image).
/// 1080p .. 8K: the current view raymarched again at that size, in tiles (YAFE.Export.RaymarchTiles). PNG.
[RequireComponent(typeof(RawImage))]
public class ExportListener3DScene : MonoBehaviour {

    private RawImage viewer;
    private int countMandelbulb = 0;

    void Awake() {
        viewer = GetComponent<RawImage>();
    }

    public void Export() {
        if (ExportPipeline.Busy){
            ExportListener.Log(Loc.T("An export is already running."), ExportPipeline.ColorWarn);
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

    private IEnumerator ExportScreen(){
        if (viewer.texture == null){
            ExportListener.Log(Loc.T("The image is still being drawn. Export when it is complete."), ExportPipeline.ColorWarn);
            yield break;
        }
        Texture2D texture = ExportListener.TextureToTexture2D(viewer.texture);
        byte[] data = texture.EncodeToPNG();
        Destroy(texture);
        string name = "Fractal3D_" + countMandelbulb + ".png";
        if (ExportPipeline.TestSink != null){
            ExportPipeline.TestSink(data, name);
            countMandelbulb++;
            ExportListener.ReportExported(name);
            yield break;
        }
        if (ExportListener.SaveScreenFile(data, name, ExportFormat.Png)){
            countMandelbulb++;
            ExportListener.Log(Loc.T("Image exported."), ExportPipeline.ColorOk);
            ExportListener.ReportExported(name);   // the shell's success feedback ([43] M4.2)
        }
    }

    // ---------------------------------------------------------------- 1080p, 4K, 8K, 16K: tiled raymarch

    // The export runs on the pipeline's runner (ExportPipeline.Start), not on this object: its page is
    // deactivated when another page opens, and that would stop a coroutine of this object half-way.
    private void ExportTiled(ExportPreset preset){
        string name = "Fractal3D_" + preset.Width + "x" + preset.Height + "_" + countMandelbulb + ".png";
        Func<byte[], string, bool> save;
        if (!ExportListener.ChooseTarget(ref name, ExportFormat.Png, out save)) return;
        ITiledRenderer renderer = CreateRenderer(preset.Width, preset.Height);
        if (renderer == null){
            ExportListener.Log(Loc.T("This view cannot be exported at {0}.", preset.Label), ExportPipeline.ColorWarn);
            return;
        }
        ExportPipeline.Start(new ExportRequest {
            Renderer = renderer, Format = ExportFormat.Png, FileName = name, Save = save, Log = ExportListener.Log,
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
