using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YAFE.GPU;
using YAFE.Numerics;

// Base class of the 2D GPU fractals (MandelbrotGPU = parameter plane, JuliaGPU = Julia plane).
// The view state is kept in doubles (rp.xmax / rp.panX and settings.zoom / pan); the shader
// receives it as floats, plus a double-single copy of the centre for the deep zoom path.
// A deep view (docs/deep-zoom/DESIGN.md) also has an origin with many digits: the centre is origin - pan.
// Shader, keywords and uniforms come from YAFE.GPU.FractalShaderSetup / FractalCatalog.
// The page does not draw the fractal for each frame: the view keeps its picture in a texture (YAFE.GPU.ViewCache)
// and draws it again only when the view changes (docs/deep-zoom/DESIGN.md, section 14).
public abstract class FractalGPU : Fractal
{
    /// False: each 2D GPU view draws its fractal directly for each frame, as before the view cache.
    public static bool UseViewCache = true;

    protected RawImage image;
    protected Material material;

    // The picture of the view in a texture, and the material that shows it on the RawImage.
    private ViewCache cache;
    private ViewCacheBudget budget;         // it stays while the view is hidden
    private Material showMaterial;
    private bool showsCache;
    private readonly Vector3[] corners = new Vector3[4];

    /// The material with the fractal shader and the settings of this view. The RawImage shows the picture that
    /// the view cache drew with it, or this material directly (UseViewCache false, or no cache).
    public Material FractalMaterial { get { return material; } }

    /// The view cache, or null while the RawImage shows the fractal material directly.
    public ViewCache Cache { get { return showsCache ? cache : null; } }

    /// True when the page shows the complete picture of the view (not a preview with less resolution).
    public bool ImageComplete { get { return !showsCache || cache.Complete; } }

    // Renderers whose scene material was replaced by the runtime material (export quads).
    private readonly List<Renderer> sharedRenderers = new List<Renderer>();
    private Material sceneMaterial;

    [SerializeField]
    protected Fractal2DSettings settings = new Fractal2DSettings();

    public Fractal2DSettings Settings { get { return settings; } }

    /// True when a deep zoom path (double-single or perturbation) renders the current view.
    public bool DeepZoomActive { get { return FractalShaderSetup.UsesDeepZoom(settings); } }

    /// True when the perturbation path renders the current view.
    public bool PerturbationActive { get { return FractalShaderSetup.UsesPerturbation(settings); } }

    /// The smallest view size (zoom value) of this fractal: 1e-32 where the perturbation path draws it, else 1e-13.
    public double MinZoom { get { return FractalShaderSetup.MinViewSize(settings); } }

    protected abstract bool IsJulia { get; }

    void Awake(){
        // This script should be ALWAYS attached to a GO with a RawImage.
        image = GetComponent<RawImage>();
        settings.julia = IsJulia;
        // Own material instance: never modify the shared material asset of the scene.
        Material shared = image.material;
        material = FractalShaderSetup.CreateMaterial(settings);
        if (material != null){
            image.material = material;
            ShareWithRenderers(shared, material);
        }else{
            material = image.materialForRendering;
        }
        rp.tex2D = new Texture2D(rp.pwidth, rp.pheight);
        this.rp.finished = true;
        budget = ViewCacheBudget.ForAView();
        gameObject.AddComponent<FractalGPUFrame>().Fractal = this;
    }

    /// The export (ExportListener) reads the RenderTexture of an "Auxiliar Renderer" camera, which
    /// draws a quad with the same scene material asset as this RawImage. Give every renderer that
    /// uses that asset (inactive ones included) the runtime material, so the export matches the screen.
    private void ShareWithRenderers(Material shared, Material runtime){
        if (shared == null || shared == image.defaultMaterial) return;
        sceneMaterial = shared;
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)){
            Material[] mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++){
                if (mats[i] == shared){
                    mats[i] = runtime;
                    changed = true;
                }
            }
            if (changed){
                r.sharedMaterials = mats;
                sharedRenderers.Add(r);
            }
        }
    }

    /// The runtime material is HideFlags.DontSave, so it is not unloaded with the scene: destroy it.
    /// Renderers that still exist get their scene material back.
    void OnDestroy(){
        foreach (Renderer r in sharedRenderers){
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++){
                if (mats[i] == material) mats[i] = sceneMaterial;
            }
            r.sharedMaterials = mats;
        }
        sharedRenderers.Clear();
        if (image != null && (image.material == material || (showMaterial != null && image.material == showMaterial))){
            image.material = sceneMaterial;
        }
        if (material != null){
            if (Application.isPlaying) Destroy(material); else DestroyImmediate(material);
            material = null;
        }
        if (showMaterial != null){
            if (Application.isPlaying) Destroy(showMaterial); else DestroyImmediate(showMaterial);
            showMaterial = null;
        }
        if (cache != null){
            cache.Release();
            cache = null;
        }
        showsCache = false;
        settings.ReleaseOrbit();
    }

    void Update(){
        this.rp.viewPortWidth = this.rp.xmax - this.rp.xmin;
        this.rp.viewPortHeight = this.rp.ymax - this.rp.ymin;
    }

    // The picture of the view for this frame. FractalGPUFrame calls it after every Update (camera, gestures,
    // options) and after the layout of the page, so the view has the rectangle that the canvas renders.
    internal void DrawFrame(){
        if (UseViewCache && material != null && image != null && image.isActiveAndEnabled
            && PixelBox(out int width, out int height, out Rect uv)){
            if (cache == null) cache = new ViewCache { Budget = budget };
            if (cache.Step(material, settings, width, height, uv, Time.unscaledTimeAsDouble, Time.frameCount,
                           Time.unscaledDeltaTime, Time.timeSinceLevelLoad)
                && ShowCache()) return;
        }
        ShowDirect();
    }

    // A view that is not active keeps no textures: its RawImage has the fractal material again. The first frame
    // of the active view makes the cache again.
    void OnDisable(){
        ShowDirect();
    }

    // The RawImage shows the texture of the view cache.
    private bool ShowCache(){
        if (showMaterial == null){
            Shader shader = FractalShaderSetup.FindShader(ViewCache.ShaderName);
            if (shader == null) return false;
            showMaterial = new Material(shader);
            showMaterial.name = "YAFE view cache";
            showMaterial.hideFlags = HideFlags.DontSave;
        }
        cache.ApplyShown(showMaterial);
        if (!showsCache){
            showsCache = true;
            image.material = showMaterial;
        }
        // The UI can render with a copy of the material (a mask): the copy needs the values too.
        Material rendering = image.materialForRendering;
        if (rendering != null && rendering != showMaterial) cache.ApplyShown(rendering);
        return true;
    }

    // The RawImage shows the fractal material: the fractal shader runs for each frame, as before the view cache.
    private void ShowDirect(){
        if (cache != null){
            cache.Release();
            cache = null;
        }
        if (!showsCache) return;
        showsCache = false;
        if (image != null && material != null){
            image.material = material;
            Redraw();
        }
    }

    // The view on the screen in whole pixels, and the texture coordinates of the fractal shader at the corners of
    // that rectangle of pixels (RawImage.uvRect, the visible part of the square view, at the edges of the
    // RawImage). False when the view has no size or is not a rectangle parallel to the screen.
    private bool PixelBox(out int width, out int height, out Rect uv){
        width = height = 0;
        uv = default(Rect);
        Canvas canvas = image.canvas;
        if (canvas == null) return false;
        canvas = canvas.rootCanvas;
        if (canvas.renderMode == RenderMode.WorldSpace) return false;
        Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        // The rectangle that the RawImage draws: a canvas with "pixel perfect" moves its edges to pixel edges
        // (Graphic.GetPixelAdjustedRect), so it is not always the rectangle of the RectTransform.
        Rect drawn = image.GetPixelAdjustedRect();
        Transform t = image.rectTransform;
        corners[0] = t.TransformPoint(new Vector3(drawn.xMin, drawn.yMin, 0f));     // lower left
        corners[1] = t.TransformPoint(new Vector3(drawn.xMin, drawn.yMax, 0f));     // upper left
        corners[2] = t.TransformPoint(new Vector3(drawn.xMax, drawn.yMax, 0f));     // upper right
        corners[3] = t.TransformPoint(new Vector3(drawn.xMax, drawn.yMin, 0f));     // lower right
        Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
        Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[1]);
        Vector2 c = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        Vector2 d = RectTransformUtility.WorldToScreenPoint(cam, corners[3]);
        const float slack = 0.01f;
        if (Mathf.Abs(b.x - a.x) > slack || Mathf.Abs(b.y - c.y) > slack
            || Mathf.Abs(d.x - c.x) > slack || Mathf.Abs(d.y - a.y) > slack) return false;
        float w = c.x - a.x, h = c.y - a.y;
        if (!(w >= 1f) || !(h >= 1f)) return false;
        // The pixels that the rectangle touches. An edge that is on a pixel edge (within the slack) stays there.
        float x0 = Mathf.Floor(a.x + slack), x1 = Mathf.Ceil(c.x - slack);
        float y0 = Mathf.Floor(a.y + slack), y1 = Mathf.Ceil(c.y - slack);
        width = (int)(x1 - x0);
        height = (int)(y1 - y0);
        if (width < 1 || height < 1) return false;
        Rect crop = image.uvRect;
        float u0 = crop.x + (x0 - a.x) / w * crop.width, u1 = crop.x + (x1 - a.x) / w * crop.width;
        float v0 = crop.y + (y0 - a.y) / h * crop.height, v1 = crop.y + (y1 - a.y) / h * crop.height;
        uv = new Rect(u0, v0, u1 - u0, v1 - v0);
        return uv.width > 0f && uv.height > 0f;
    }

    // BEGIN OF PROTECTED METHODS

    /// Pushes the full settings to the material (and to the stencil copy the UI may render with).
    protected void Redraw(){
        settings.julia = IsJulia;
        if (material == null) return;
        Shader previous = material.shader;
        FractalShaderSetup.Apply(material, settings);
        // With the view cache the RawImage has the material that shows the cache, not the fractal material.
        if (image != null && !showsCache){
            Material rendering = image.materialForRendering;
            if (rendering != null && rendering != material){
                FractalShaderSetup.Apply(rendering, settings);
            }
            if (previous != material.shader){
                image.SetMaterialDirty();
            }
        }
    }

    protected void RedrawZoom(){ Redraw(); }

    protected void RedrawPosition(){ Redraw(); }

    protected void RedrawColormap(){ Redraw(); }

    protected void RedrawAlgorithm(){ Redraw(); }

    protected void RedrawThreshold(){ Redraw(); }

    protected void RedrawIterations(){ Redraw(); }

    protected void RedrawDegree(){ Redraw(); }

    protected void RedrawDetail(){ Redraw(); }

    protected void RedrawAll(){ Redraw(); }

    // END OF PROTECTED METHODS

    public void UpdateIterations(int maxIterations){
        this.fp.maxIters = maxIterations;
        settings.iterations = maxIterations;
        RedrawIterations();
    }

    public void UpdateColormap(string colormap){
        this.fp.colorMap = colormap;
        settings.colorMode = FractalCatalog.FindColorMode(colormap).DisplayName;
        RedrawColormap();
    }

    public void UpdateAlgorithm(string algorithm){
        this.fp.algorithm = algorithm;
        settings.henriksen = FractalCatalog.IsHenriksen(algorithm);
        RedrawAlgorithm();
    }

    /// Selects a 2D family from FractalCatalog.Families2D by display name.
    public void UpdateFamily(string family){
        Family2D def = FractalCatalog.FindFamily(family);
        this.fp.family = def.DisplayName;
        settings.family = def.DisplayName;
        settings.degree = Mathf.Clamp(settings.degree, def.MinDegree, def.MaxDegree);
        this.fp.degree = settings.degree;
        Redraw();
    }

    public void UpdateDegree(int degree){
        Family2D def = FractalCatalog.FindFamily(settings.family);
        degree = Mathf.Clamp(degree, def.MinDegree, def.MaxDegree);
        this.fp.degree = degree;
        settings.degree = degree;
        RedrawDegree();
    }

    public void UpdateDetail(int detail){
        this.fp.detail = detail;
        settings.detail = detail;
        RedrawDetail();
    }

    public void UpdateZoom(double zoom){
        this.rp.xmax = zoom;
        this.rp.xmin = -zoom;
        this.rp.ymax = zoom;
        this.rp.ymin = -zoom;
        this.rp.viewPortWidth = this.rp.xmax - this.rp.xmin;
        this.rp.viewPortHeight = this.rp.ymax - this.rp.ymin;
        settings.zoom = zoom;
        RedrawZoom();
    }

    public void UpdateThreshold(int threshold){
        this.fp.threshold = threshold;
        settings.threshold = threshold;
        RedrawThreshold();
    }

    /// The view centre is -pan (a view without an origin).
    public void UpdatePosition(double panX, double panY){
        UpdateView(null, null, panX, panY);
    }

    /// The view centre is origin - pan. The origin has many digits (deep zoom); null is 0.
    public void UpdateView(DeepNumber originX, DeepNumber originY, double panX, double panY){
        this.rp.panX = panX;
        this.rp.panY = panY;
        settings.originX = originX;
        settings.originY = originY;
        settings.panX = panX;
        settings.panY = panY;
        RedrawPosition();
    }

    public void SetDeepZoomMode(DeepZoomMode mode){
        settings.deepZoom = mode;
        Redraw();
    }

    public DeepZoomMode CycleDeepZoomMode(){
        SetDeepZoomMode((DeepZoomMode)(((int)settings.deepZoom + 1) % 3));
        return settings.deepZoom;
    }

    public void SetPalette(float offset, float scale, float cycleSpeed){
        settings.paletteOffset = Mathf.Repeat(offset, 1f);
        settings.paletteScale = Mathf.Clamp(scale, 0.005f, 0.5f);
        settings.cycleSpeed = Mathf.Clamp(cycleSpeed, 0f, 0.5f);
        Redraw();
    }

    public void SetInsideMode(InsideMode mode){
        settings.inside = mode;
        Redraw();
    }

    public void SetTrapAngle(float degrees){
        settings.trapAngleDegrees = Mathf.Repeat(degrees, 180f);
        Redraw();
    }

    public void SetPhoenixP(Vector2 p){
        settings.phoenixP = p;
        Redraw();
    }

    // The shaders draw c = (uv - 0.5) * zoom - pan (YAFE2DCommon.cginc): the view is zoom wide, so its
    // half-width is zoom / 2, not rp.xmax (= zoom). The read-out must use the same scale, or a click picks a
    // point twice as far from the centre as the point under the pointer.
    public new double GetViewPortX(double x){
        return settings.PlaneX(0.5 * (rp.xmin + ((double) x / rp.pwidth) * rp.viewPortWidth) - rp.panX);
    }

    /// Imaginary part of the drawn point. Burning Ship is drawn with the imaginary axis flipped
    /// (ship upright), so the read-out flips it back and reports the c that is drawn.
    public new double GetViewPortY(double y){
        double viewY = settings.PlaneY(0.5 * (rp.ymin + ((double) y / rp.pheight) * rp.viewPortHeight) - rp.panY);
        return FractalShaderSetup.ImaginaryFromView(settings, viewY);
    }

}
