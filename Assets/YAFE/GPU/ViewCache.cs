using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace YAFE.GPU {

    /// The picture of one 2D GPU view, kept in a texture (docs/deep-zoom/DESIGN.md, section 14).
    /// The page shows the texture for each frame (shader YAFE/ViewCache). The fractal shader draws into it only
    /// when the picture must change: Step compares the view with the view of the last draw.
    ///  - A change draws a preview in the same frame, with as many pixels as the budget allows. With a budget
    ///    for all the pixels, that preview is the complete picture.
    ///  - After SettleSeconds without a change, the complete picture replaces a smaller preview, in strips of
    ///    rows from the top, one strip for each frame. A strip is the draw of the complete picture, cut to its
    ///    rows (a scissor rectangle), so each pixel has the value that one draw of the picture gives.
    /// The complete picture has one texel for each pixel of the view on the screen, and the texture coordinates
    /// of the texel centres are those of the pixel centres. So it is the picture of a direct draw.
    public sealed class ViewCache {

        public enum Phase {
            Empty,      // no picture
            Preview,    // a picture with less resolution
            Strips,     // the preview, with the rows of the complete picture from the top
            Complete    // the complete picture
        }

        public const string ShaderName = "YAFE/ViewCache";

        /// The complete picture starts this long after the last change.
        public const double SettleSeconds = 0.15;

        /// The smallest preview: this part of the width and of the height.
        public const float SmallestScale = 1f / 16f;

        static readonly int CacheTex = Shader.PropertyToID("_CacheTex");
        static readonly int CacheST = Shader.PropertyToID("_CacheST");
        static readonly int CacheClamp = Shader.PropertyToID("_CacheClamp");
        static readonly int PaletteOffset = Shader.PropertyToID("_PaletteOffset");
        static readonly int CycleSpeed = Shader.PropertyToID("_CycleSpeed");

        /// The budget of the draws. All the views of the page share one.
        public ViewCacheBudget Budget = ViewCacheBudget.Shared;

        public Phase State { get; private set; }
        public bool Complete { get { return State == Phase.Complete; } }

        /// The texture to show, or null (Phase.Empty).
        public Texture Shown { get; private set; }

        /// The picture fills the texture from (0, 0) to this point, in texture coordinates.
        public Vector2 ShownPart { get; private set; }

        /// Size of the complete picture in pixels.
        public int Width { get; private set; }
        public int Height { get; private set; }

        /// Size of the last preview in pixels.
        public int PreviewWidth { get; private set; }
        public int PreviewHeight { get; private set; }

        /// Draws of the fractal shader so far: complete pictures in one draw, previews, strips.
        public int FullDraws { get; private set; }
        public int PreviewDraws { get; private set; }
        public int StripDraws { get; private set; }
        public int Draws { get { return FullDraws + PreviewDraws + StripDraws; } }

        RenderTexture full, preview;
        Material stretch;                   // draws the preview, stretched, into the complete picture
        CommandBuffer strip;                // the draw of one strip: the whole picture, cut by a scissor rectangle
        Mesh quad;                          // the rectangle of the whole picture, for the strips
        Rect quadUv;
        Fractal2DSettings drawn;            // the settings of the last change
        Rect drawnUv;
        PaletteDefinition drawnPalette;
        double changedAt;
        int rowsLeft;                       // rows of the complete picture that the strips did not draw yet (from row 0)

        /// One frame of the cache. fractal: the material of the view, with the settings applied.
        /// width, height: the view on the screen in whole pixels. uv: the texture coordinates of the fractal
        /// shader at the corners of that rectangle of pixels (the visible part of the square view).
        /// now: a clock in seconds. frame, lastFrameSeconds: for the budget (Time.frameCount,
        /// Time.unscaledDeltaTime). shaderTime: the time of the palette cycling (Time.timeSinceLevelLoad, the
        /// value of _Time.y on the screen).
        /// False: the cache cannot hold this picture (no shader, no texture of this size). The caller then
        /// draws the view directly.
        public bool Step(Material fractal, Fractal2DSettings settings, int width, int height, Rect uv,
                         double now, int frame, double lastFrameSeconds, float shaderTime = 0f) {
            Budget.BeginFrame(frame, lastFrameSeconds);
            if (fractal == null || settings == null || width < 1 || height < 1) return false;
            if (width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize) return false;
            if (StretchMaterial() == null) return false;

            bool changed = State == Phase.Empty || width != Width || height != Height || !Alive(full)
                           || (State == Phase.Preview && !Alive(preview))
                           || uv != drawnUv || !settings.SameImage(drawn)
                           || settings.cycleSpeed != 0f         // the palette moves with the shader time
                           || PaletteChanged(settings);
            if (changed) {
                if (!PrepareFull(width, height)) {
                    Release();
                    return false;
                }
                drawn = settings.Clone();
                drawnUv = uv;
                drawnPalette = FractalShaderSetup.Palette(settings);
                changedAt = now;
                // Palette cycling: the draw gets the phase of this frame as its palette offset, as the export does
                // (ExportGeometry.GpuExportSettings). The draws of the cache are not in the rendering of a
                // camera, and the shader time (_Time) did not move in them in the tests of the editor.
                bool cycles = settings.cycleSpeed != 0f;
                if (cycles) {
                    fractal.SetFloat(PaletteOffset, settings.paletteOffset + shaderTime * settings.cycleSpeed);
                    fractal.SetFloat(CycleSpeed, 0f);
                }
                DrawChange(fractal, settings);
                if (cycles) {
                    fractal.SetFloat(PaletteOffset, settings.paletteOffset);
                    fractal.SetFloat(CycleSpeed, settings.cycleSpeed);
                }
                return true;
            }
            if (State == Phase.Preview && now - changedAt >= SettleSeconds) StartStrips();
            if (State == Phase.Strips) DrawStrip(fractal, settings);
            return true;
        }

        /// Texture coordinates of the centres of the outer texels of the picture in Shown: xy = smallest,
        /// zw = largest (the value of _CacheClamp).
        public Vector4 ShownClamp {
            get {
                if (Shown == null) return new Vector4(0f, 0f, 1f, 1f);
                float hx = 0.5f / Shown.width, hy = 0.5f / Shown.height;
                return new Vector4(hx, hy, ShownPart.x - hx, ShownPart.y - hy);
            }
        }

        /// Sets the values of the shader YAFE/ViewCache on a material that shows the picture on a quad. The quad
        /// has the texture coordinates of the fractal shader (RawImage.uvRect); the vertex stage maps them to
        /// the picture.
        public void ApplyShown(Material show) {
            if (show == null) return;
            float sx = ShownPart.x / drawnUv.width, sy = ShownPart.y / drawnUv.height;
            show.SetTexture(CacheTex, Shown);
            show.SetVector(CacheST, new Vector4(sx, sy, -drawnUv.x * sx, -drawnUv.y * sy));
            show.SetVector(CacheClamp, ShownClamp);
        }

        /// Destroys the textures. The next Step draws the picture again.
        public void Release() {
            Destroy(ref full);
            Destroy(ref preview);
            if (stretch != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(stretch); else UnityEngine.Object.DestroyImmediate(stretch);
                stretch = null;
            }
            if (strip != null) {
                strip.Release();
                strip = null;
            }
            if (quad != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(quad); else UnityEngine.Object.DestroyImmediate(quad);
                quad = null;
            }
            State = Phase.Empty;
            Shown = null;
            drawn = null;
            drawnPalette = null;
            Width = Height = 0;
        }

        // ---- the draws ----

        void DrawChange(Material fractal, Fractal2DSettings settings) {
            double units = ViewCacheBudget.Units((double)Width * Height, settings);
            double share = Budget.Share();
            int w = Width, h = Height;
            if (share < units) {
                float s = Mathf.Max(SmallestScale, Mathf.Sqrt((float)(share / units)));
                w = Mathf.Clamp(Mathf.RoundToInt(Width * s), 1, Width);
                h = Mathf.Clamp(Mathf.RoundToInt(Height * s), 1, Height);
            }
            if ((w == Width && h == Height) || !PreparePreview()) {
                // The complete picture in one draw.
                Draw(fractal, full, 0f, 0f, 1f, 1f, drawnUv.xMin, drawnUv.yMin, drawnUv.xMax, drawnUv.yMax);
                FullDraws++;
                Budget.Drew(units, false);
                ShowComplete();
                return;
            }
            float px = (float)w / Width, py = (float)h / Height;
            Draw(fractal, preview, 0f, 0f, px, py, drawnUv.xMin, drawnUv.yMin, drawnUv.xMax, drawnUv.yMax);
            PreviewDraws++;
            Budget.Drew(ViewCacheBudget.Units((double)w * h, settings), true);
            PreviewWidth = w;
            PreviewHeight = h;
            State = Phase.Preview;
            Shown = preview;
            ShownPart = new Vector2(px, py);
        }

        // The preview, stretched, fills the complete picture. The strips then replace it from the top.
        void StartStrips() {
            stretch.SetTexture(CacheTex, preview);
            stretch.SetVector(CacheST, new Vector4(ShownPart.x, ShownPart.y, 0f, 0f));
            stretch.SetVector(CacheClamp, ShownClamp);
            Graphics.Blit(null, full, stretch);
            stretch.SetTexture(CacheTex, null);
            rowsLeft = Height;
            State = Phase.Strips;
            Shown = full;
            ShownPart = Vector2.one;
        }

        void DrawStrip(Material fractal, Fractal2DSettings settings) {
            double rowUnits = ViewCacheBudget.Units(Width, settings);
            int rows = (int)Math.Max(1.0, Math.Min(rowsLeft, Math.Floor(Budget.Share() / rowUnits)));
            int top = rowsLeft, bottom = rowsLeft - rows;
            // The rectangle and the texture coordinates of the draw of the whole picture, cut to the rows of
            // the strip. A smaller rectangle with its own texture coordinates gives values that differ in the
            // last bit of a float, and near the set that changes the colour of a pixel.
            // (The scissor rectangle of a command buffer does not cut a draw of GL.Begin after it, so the
            // strip is a mesh in the command buffer: the same four corners, in the same order.)
            if (strip == null) strip = new CommandBuffer { name = "YAFE view cache (strip)" };
            RenderTexture previous = RenderTexture.active;
            strip.Clear();
            strip.SetRenderTarget(full);
            strip.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(0f, 1f, 0f, 1f, -1f, 100f));
            strip.EnableScissorRect(new Rect(0f, bottom, Width, rows));
            strip.DrawMesh(QuadMesh(), Matrix4x4.identity, fractal, 0, 0);
            strip.DisableScissorRect();
            GL.PushMatrix();
            Graphics.ExecuteCommandBuffer(strip);
            GL.PopMatrix();
            RenderTexture.active = previous;
            StripDraws++;
            Budget.Drew(rows * rowUnits, true);
            rowsLeft = bottom;
            if (rowsLeft <= 0) ShowComplete();
        }

        void ShowComplete() {
            State = Phase.Complete;
            Shown = full;
            ShownPart = Vector2.one;
            // Only a change of a costly view needs the texture of the preview again.
            Destroy(ref preview);
        }

        // Draws a rectangle of the target (x and y from 0 to 1) with the fractal material. The texture
        // coordinates go from (u0, v0) at the lower left corner to (u1, v1) at the upper right corner.
        static void Draw(Material material, RenderTexture target, float x0, float y0, float x1, float y1,
                         float u0, float v0, float u1, float v1) {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            Quad(material, x0, y0, x1, y1, u0, v0, u1, v1);
            RenderTexture.active = previous;
        }

        // The rectangle of the whole picture as a mesh: the corners and the texture coordinates of Quad, in its order.
        Mesh QuadMesh() {
            if (quad == null) {
                quad = new Mesh { name = "YAFE view cache (quad)", hideFlags = HideFlags.HideAndDontSave };
                quad.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(1f, 0f, 0f) };
                quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                quadUv = new Rect(float.NaN, 0f, 0f, 0f);
            }
            if (quadUv != drawnUv) {
                quad.uv = new[] {
                    new Vector2(drawnUv.xMin, drawnUv.yMin), new Vector2(drawnUv.xMin, drawnUv.yMax),
                    new Vector2(drawnUv.xMax, drawnUv.yMax), new Vector2(drawnUv.xMax, drawnUv.yMin)
                };
                quadUv = drawnUv;
            }
            return quad;
        }

        // The rectangle, into the active render target.
        static void Quad(Material material, float x0, float y0, float x1, float y1,
                         float u0, float v0, float u1, float v1) {
            GL.PushMatrix();
            GL.LoadOrtho();
            material.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.TexCoord2(u0, v0); GL.Vertex3(x0, y0, 0f);
            GL.TexCoord2(u0, v1); GL.Vertex3(x0, y1, 0f);
            GL.TexCoord2(u1, v1); GL.Vertex3(x1, y1, 0f);
            GL.TexCoord2(u1, v0); GL.Vertex3(x1, y0, 0f);
            GL.End();
            GL.PopMatrix();
        }

        // ---- textures ----

        // A custom palette with new colours has a new definition (FractalCatalog.SetCustomPalettes); the settings
        // have only its name.
        bool PaletteChanged(Fractal2DSettings settings) {
            return !ReferenceEquals(FractalShaderSetup.Palette(settings), drawnPalette);
        }

        Material StretchMaterial() {
            if (stretch != null) return stretch;
            Shader shader = FractalShaderSetup.FindShader(ShaderName);
            if (shader == null) return null;
            stretch = new Material(shader);
            stretch.name = "YAFE view cache (stretch)";
            stretch.hideFlags = HideFlags.HideAndDontSave;
            return stretch;
        }

        static bool Alive(RenderTexture texture) {
            return texture != null && texture.IsCreated();
        }

        bool PrepareFull(int width, int height) {
            if (Alive(full) && full.width == width && full.height == height) return true;
            Destroy(ref full);
            Destroy(ref preview);
            // Point: on the page one texel is one pixel.
            full = Create(width, height, FilterMode.Point, "YAFE view cache");
            Width = width;
            Height = height;
            State = Phase.Empty;
            Shown = null;
            return full != null;
        }

        bool PreparePreview() {
            if (Alive(preview) && preview.width == Width && preview.height == Height) return true;
            Destroy(ref preview);
            preview = Create(Width, Height, FilterMode.Bilinear, "YAFE view cache (preview)");
            return preview != null;
        }

        // An sRGB target, as the export tiles have: the output of the shader is stored as the screen shows it,
        // and the shader that shows the texture gets the same value back.
        static RenderTexture Create(int width, int height, FilterMode filter, string name) {
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            texture.name = name;
            texture.filterMode = filter;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.useMipMap = false;
            texture.hideFlags = HideFlags.HideAndDontSave;
            if (!texture.Create()) {
                Destroy(ref texture);
                return null;
            }
            return texture;
        }

        static void Destroy(ref RenderTexture texture) {
            if (texture == null) return;
            if (RenderTexture.active == texture) RenderTexture.active = null;
            texture.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture); else UnityEngine.Object.DestroyImmediate(texture);
            texture = null;
        }
    }
}
