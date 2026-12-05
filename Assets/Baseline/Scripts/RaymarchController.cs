using UnityEngine;
using YAFE.GPU;

// Image effect that raymarches the 3D fractal (shader "Fractals/3DScene").
// type (1-based) indexes YAFE.GPU.FractalCatalog.Fractals3D; each type is a shader keyword variant.
// Adaptive quality: while the camera moves, the fractal is marched at movingResolutionScale of the
// target size and upscaled; once the camera is still for stillFramesForFull frames, full resolution.
[ExecuteInEditMode]
[RequireComponent(typeof(Camera))]
public class RaymarchController : SceneViewFilter
{
    public Transform SunLight;

    [SerializeField]
    private Shader _EffectShader;

    // "Detail": the hit threshold is 1 / _RaymarchDrawDistance, relative to the ray length.
    [SerializeField]
    [Range (500, 10000)]
    public float _RaymarchDrawDistance = 40;
    [SerializeField]

    private RenderTexture source, destination;

    [Range (2, 20)]
    public int power = 2;

    [Range (1, 6)]
    public int type = 1;

    [Range(20, 300)]
    public int maxsteps = 20;

    [Range(1, 50)]
    public int IFSIters = 1;

    [Header("Rendering options")]
    public bool softShadows = false;
    public bool ambientOcclusion = true;
    [Range(0f, 0.5f)]
    public float fogDensity = 0f;
    public Color fogColor = new Color(0.02f, 0.02f, 0.04f, 1f);
    public Color backgroundColor = Color.black;
    [Range(2f, 64f)]
    public float shadowSoftness = 16f;
    // 0 = classic (master look), 1..N = lit, palette FractalCatalog.Palettes[colorMode - 1]
    public int colorMode = 1;
    public float paletteOffset = 0f;
    // Multiplies the hit threshold: < 1 = finer surface, > 1 = coarser and faster.
    [Range(0.125f, 8f)]
    public float epsilonScale = 1f;
    public float maxDistance = 20f;

    [Header("Fractal parameters")]
    public Vector4 quaternionC = new Vector4(-0.2f, 0.8f, 0f, 0f);
    public float mandelboxScale = -1.5f;
    public float mandelboxMinRadius = 0.5f;
    public float kifsAngle = 0.2f;
    public float kifsScale = 3f;

    [Header("Adaptive quality")]
    public bool adaptiveQuality = true;
    [Range(0.25f, 1f)]
    public float movingResolutionScale = 0.5f;
    public int stillFramesForFull = 3;
    // Set by Fractal3D while the automatic camera rotation runs. That motion never stops, so it
    // does not count as movement: otherwise the view would stay at reduced resolution forever.
    public bool continuousCameraMotion = false;

    private Vector3 lastPosition;
    private Quaternion lastRotation;
    private int stillFrames = 1000;

    /// True when the last frame was rendered at reduced resolution.
    public bool LastFrameReduced { get; private set; }

    public Material EffectMaterial
    {
        get
        {
            if (!_EffectMaterial)
            {
                Shader shader = _EffectShader ? _EffectShader : Shader.Find(FractalCatalog.Shader3D);
                if (shader)
                {
                    _EffectMaterial = new Material(shader);
                    _EffectMaterial.hideFlags = HideFlags.HideAndDontSave;
                }
            }

            return _EffectMaterial;
        }
    }
    private Material _EffectMaterial;

    public Camera CurrentCamera
    {
        get
        {
            if (!_CurrentCamera)
                _CurrentCamera = GetComponent<Camera>();
            return _CurrentCamera;
        }
    }
    private Camera _CurrentCamera;

    /// Iterations used by the distance estimator of the current fractal.
    public int FractalIterations
    {
        get
        {
            Fractal3DDefinition def = FractalCatalog.Get3D(type);
            return def.UsesIfsSlider ? Mathf.Max(0, IFSIters) : def.DefaultIterations;
        }
    }

    /// Writes keywords and every uniform the 3D shader reads. Public so the verification scripts can use it.
    public void ApplyMaterial(Material material, Camera cam)
    {
        Fractal3DDefinition def = FractalCatalog.Get3D(type);
        var keywords = new System.Collections.Generic.List<string>();
        keywords.Add(def.Keyword);
        if (softShadows) keywords.Add("_SOFT_SHADOWS");
        if (ambientOcclusion) keywords.Add("_AMBIENT_OCCLUSION");
        material.shaderKeywords = keywords.ToArray();

        material.SetVector("_LightDir", SunLight ? SunLight.forward : new Vector3(-0.4f, -0.7f, 0.6f).normalized);
        material.SetFloat("_Power", power);
        material.SetFloat("_FractalIters", FractalIterations);
        material.SetFloat("_MaxSteps", maxsteps);
        material.SetFloat("_HitEpsilon", epsilonScale / Mathf.Max(1f, _RaymarchDrawDistance));
        material.SetFloat("_MaxDistance", maxDistance);
        material.SetFloat("_BoundRadius", def.BoundFor(power));
        material.SetFloat("_ShadowSoftness", shadowSoftness);
        material.SetFloat("_FogDensity", fogDensity);
        material.SetColor("_FogColor", fogColor);
        material.SetColor("_BackgroundColor", fogDensity > 0f ? fogColor : backgroundColor);

        PaletteDefinition palette = FractalCatalog.Palettes[Mathf.Clamp(colorMode - 1, 0, FractalCatalog.Palettes.Length - 1)];
        material.SetFloat("_ColorMode3D", colorMode <= 0 ? 0f : 1f);
        material.SetVector("_CosA", palette.CosA);
        material.SetVector("_CosB", palette.CosB);
        material.SetVector("_CosC", palette.CosC);
        material.SetVector("_CosD", palette.CosD);
        material.SetFloat("_PaletteOffset", paletteOffset);

        material.SetVector("_QuatC", quaternionC);
        material.SetFloat("_MandelboxScale", mandelboxScale);
        material.SetFloat("_MandelboxMinRadius", mandelboxMinRadius);
        material.SetFloat("_KifsAngle", kifsAngle);
        material.SetFloat("_KifsScale", kifsScale);

        material.SetMatrix("_FrustumCornersES", GetFrustumCorners(cam));
        material.SetMatrix("_CameraInvViewMatrix", cam.cameraToWorldMatrix);
        material.SetVector("_CameraWS", cam.transform.position);
    }

    private bool CameraMoved()
    {
        Transform t = CurrentCamera.transform;
        bool moved = (t.position - lastPosition).sqrMagnitude > 1e-10f
            || Quaternion.Angle(t.rotation, lastRotation) > 1e-3f;
        lastPosition = t.position;
        lastRotation = t.rotation;
        return moved;
    }

    [ImageEffectOpaque]
    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        this.source = source;
        this.destination = destination;
        if (!EffectMaterial)
        {
            Graphics.Blit(source, destination); // do nothing
            return;
        }

        ApplyMaterial(EffectMaterial, CurrentCamera);

        stillFrames = CameraMoved() ? 0 : stillFrames + 1;
        bool reduce = ShouldReduce(adaptiveQuality && Application.isPlaying, continuousCameraMotion,
            movingResolutionScale, stillFrames, stillFramesForFull);
        LastFrameReduced = reduce;

        if (reduce)
        {
            int w = Mathf.Max(1, Mathf.RoundToInt(source.width * movingResolutionScale));
            int h = Mathf.Max(1, Mathf.RoundToInt(source.height * movingResolutionScale));
            RenderTexture low = RenderTexture.GetTemporary(w, h, 0, source.format);
            low.filterMode = FilterMode.Bilinear;
            CustomGraphicsBlit(source, low, EffectMaterial, 0);
            Graphics.Blit(low, destination);
            RenderTexture.ReleaseTemporary(low);
        }
        else
        {
            CustomGraphicsBlit(source, destination, EffectMaterial, 0);
        }
        // Note: the master version also raymarched a second time in OnPostRender into the
        // previous frame's destination. That doubled the GPU cost and is removed.
    }

    /// Adaptive quality rule: reduced resolution only for user-driven movement in the last frames.
    public static bool ShouldReduce(bool enabled, bool continuousMotion, float scale, int stillFrames, int stillFramesForFull)
    {
        return enabled && !continuousMotion && scale < 0.999f && stillFrames < stillFramesForFull;
    }

    /// \brief Stores the normalized rays representing the camera frustum in a 4x4 matrix.  Each row is a vector.
    ///
    /// The following rays are stored in each row (in eyespace, not worldspace):
    /// Top Left corner:     row=0
    /// Top Right corner:    row=1
    /// Bottom Right corner: row=2
    /// Bottom Left corner:  row=3
    public static Matrix4x4 GetFrustumCorners(Camera cam)
    {
        float camFov = cam.fieldOfView;
        float camAspect = cam.aspect;

        Matrix4x4 frustumCorners = Matrix4x4.identity;

        float fovWHalf = camFov * 0.5f;

        float tan_fov = Mathf.Tan(fovWHalf * Mathf.Deg2Rad);

        Vector3 toRight = Vector3.right * tan_fov * camAspect;
        Vector3 toTop = Vector3.up * tan_fov;

        Vector3 topLeft = (-Vector3.forward - toRight + toTop);
        Vector3 topRight = (-Vector3.forward + toRight + toTop);
        Vector3 bottomRight = (-Vector3.forward + toRight - toTop);
        Vector3 bottomLeft = (-Vector3.forward - toRight - toTop);

        frustumCorners.SetRow(0, topLeft);
        frustumCorners.SetRow(1, topRight);
        frustumCorners.SetRow(2, bottomRight);
        frustumCorners.SetRow(3, bottomLeft);

        return frustumCorners;
    }

    /// \brief Custom version of Graphics.Blit that encodes frustum corner indices into the input vertices.
    ///
    /// In a shader you can expect the following frustum cornder index information to get passed to the z coordinate:
    /// Top Left vertex:     z=0, u=0, v=0
    /// Top Right vertex:    z=1, u=1, v=0
    /// Bottom Right vertex: z=2, u=1, v=1
    /// Bottom Left vertex:  z=3, u=1, v=0
    ///
    /// \warning You may need to account for flipped UVs on DirectX machines due to differing UV semantics
    ///          between OpenGL and DirectX.  Use the shader define UNITY_UV_STARTS_AT_TOP to account for this.
    public static void CustomGraphicsBlit(RenderTexture source, RenderTexture dest, Material fxMaterial, int passNr)
    {
        RenderTexture.active = dest;

        fxMaterial.SetTexture("_MainTex", source);

        GL.PushMatrix();
        GL.LoadOrtho(); // Note: z value of vertices don't make a difference because we are using ortho projection

        fxMaterial.SetPass(passNr);

        GL.Begin(GL.QUADS);

        // Here, GL.MultitexCoord2(0, x, y) assigns the value (x, y) to the TEXCOORD0 slot in the shader.
        // GL.Vertex3(x,y,z) queues up a vertex at position (x, y, z) to be drawn.  Note that we are storing
        // our own custom frustum information in the z coordinate.
        GL.MultiTexCoord2(0, 0.0f, 0.0f);
        GL.Vertex3(0.0f, 0.0f, 3.0f); // BL

        GL.MultiTexCoord2(0, 1.0f, 0.0f);
        GL.Vertex3(1.0f, 0.0f, 2.0f); // BR

        GL.MultiTexCoord2(0, 1.0f, 1.0f);
        GL.Vertex3(1.0f, 1.0f, 1.0f); // TR

        GL.MultiTexCoord2(0, 0.0f, 1.0f);
        GL.Vertex3(0.0f, 1.0f, 0.0f); // TL

        GL.End();
        GL.PopMatrix();
    }

}
