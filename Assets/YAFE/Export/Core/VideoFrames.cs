using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using YAFE.GPU;

namespace YAFE.Export {

    /// Draws the frames of a video, one after the other, into one texture. Each frame is drawn from the values of its
    /// moment, not recorded from the screen: a slow view gives a slow export, never a video that jerks.
    public abstract class VideoFrames : IDisposable {

        public int Width { get; }
        public int Height { get; }
        public int Count { get; }
        /// The last frame that Draw finished (RGBA32, first row at the bottom).
        public Texture2D Frame { get; private set; }
        public string Error { get; protected set; }

        /// Time spent on tiles before the next frame of the app.
        public float FrameBudgetMs = 30f;

        /// Points per pixel side: 2 draws four points for each pixel and takes their mean. It removes the flicker of the
        /// fine detail, which moves from frame to frame.
        public int Samples { get; }

        readonly List<PixelRect> tiles;
        protected Material Material;
        Texture kept;

        protected VideoFrames(int width, int height, int count, int samples, int tileSize) {
            if (width <= 0 || height <= 0 || count <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width;
            Height = height;
            Count = count;
            Samples = Mathf.Clamp(samples, 1, 2);
            int tile = Mathf.Max(16, Mathf.Min(tileSize, SystemInfo.maxTextureSize) / Samples);
            tiles = ExportGeometry.Tiles(width, height, tile, tile);
        }

        public int TileCount { get { return tiles.Count; } }

        /// Sets the moving value of a frame.
        protected abstract void Prepare(int frame);
        /// Draws a tile (in pixels of the video) into a target of its size times Samples.
        protected abstract void DrawTile(PixelRect tile, RenderTexture target);

        /// Coroutine body: draws the frame; yields between tiles when they take longer than the budget.
        public IEnumerator Draw(int frame) {
            if (Error != null) yield break;
            if (Frame == null) Frame = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            Prepare(frame);
            var watch = Stopwatch.StartNew();
            for (int k = 0; k < tiles.Count; k++) {
                if (Error != null) yield break;
                Tile(tiles[k]);
                if (k + 1 < tiles.Count && watch.Elapsed.TotalMilliseconds >= FrameBudgetMs) {
                    yield return null;
                    watch.Restart();
                }
            }
        }

        void Tile(PixelRect tile) {
            RenderTexture previous = RenderTexture.active;
            RenderTexture large = Target(tile.Width * Samples, tile.Height * Samples), small = null;
            try {
                DrawTile(tile, large);
                if (Samples > 1) {
                    // Each pixel is in the middle of its 2 x 2 points, so the bilinear filter gives their mean.
                    large.filterMode = FilterMode.Bilinear;
                    small = Target(tile.Width, tile.Height);
                    Graphics.Blit(large, small);
                }
                RenderTexture.active = small != null ? small : large;
                Frame.ReadPixels(new Rect(0, 0, tile.Width, tile.Height), tile.X, tile.Y, false);
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(large);
                if (small != null) RenderTexture.ReleaseTemporary(small);
            }
        }

        static RenderTexture Target(int w, int h) {
            return RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        }

        public virtual void Dispose() {
            Kill(Frame);
            Kill(Material);
            Kill(kept);
            kept = null;
            Frame = null;
            Material = null;
        }

        /// A copy of a palette texture, for the whole video: the palette editor changes the pixels of the shared one.
        protected Texture KeepTexture(Texture t) {
            if (!(t is Texture2D)) return t;
            if (kept == null) { kept = UnityEngine.Object.Instantiate(t); kept.hideFlags = HideFlags.HideAndDontSave; }
            return kept;
        }

        static void Kill(UnityEngine.Object o) {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
    }

    /// The 2D views: a zoom to the view on the screen, or a loop of the Julia constant.
    public sealed class PlaneVideoFrames : VideoFrames {

        readonly Fractal2DSettings screen, settings;
        readonly VideoMotion motion;
        readonly double radius, from;
        PlaneView view;

        // The colours of the first frame. Apply looks for the palette by its name each time, and the user can change or
        // delete a palette while the video runs.
        static readonly string[] ColourVectors = { "_CosA", "_CosB", "_CosC", "_CosD" }, ColourFloats = { "_ColorMode", "_BailoutSq" };
        readonly Vector4[] vectors = new Vector4[ColourVectors.Length];
        readonly float[] floats = new float[ColourFloats.Length];
        Texture palette;

        void KeepColours() {
            bool first = palette == null;
            if (first) palette = KeepTexture(Material.GetTexture("_PaletteTex"));
            for (int i = 0; i < vectors.Length; i++) if (first) vectors[i] = Material.GetVector(ColourVectors[i]); else Material.SetVector(ColourVectors[i], vectors[i]);
            for (int i = 0; i < floats.Length; i++) if (first) floats[i] = Material.GetFloat(ColourFloats[i]); else Material.SetFloat(ColourFloats[i], floats[i]);
            Material.SetTexture("_PaletteTex", palette);
        }

        /// screen: the settings on the screen (copied). timeSeconds: the shader time, for the colour cycling (frozen).
        /// radius: of the circle of the Julia constant.
        public PlaneVideoFrames(Fractal2DSettings screen, VideoMotion motion, int width, int height, int count, float timeSeconds,
                                double radius = 0.04, int samples = 1)
            : base(width, height, count, samples, ExportGeometry.GpuTileSize(DeepestSettings(screen, width, height), SystemInfo.maxTextureSize)) {
            this.motion = motion;
            this.radius = radius;
            this.screen = screen.Clone();
            settings = ExportGeometry.GpuExportSettings(screen, width, height, timeSeconds);
            bool mandelbrot = !screen.julia && !screen.henriksen && screen.family == "Polynomial" && screen.degree == 2;
            from = Math.Max(VideoPath.WideSize(screen.CentreX, screen.CentreY, (double)width / height, mandelbrot), Math.Abs(screen.zoom));
        }

        // The tile size follows the dearest frame: the last one of a zoom.
        static Fractal2DSettings DeepestSettings(Fractal2DSettings s, int width, int height) {
            var d = s.Clone();
            d.deepZoom = ExportGeometry.GpuExportUsesDeepZoom(s, width, height) ? DeepZoomMode.On : DeepZoomMode.Off;
            return d;
        }

        /// False when the view on the screen is not smaller than the first frame of a zoom.
        public static bool CanZoom(Fractal2DSettings s) { return Math.Abs(s.zoom) * VideoPath.MinZoomFactor <= VideoPath.WideView; }

        /// The view size (the shown height or width, the shorter one) of a frame.
        public double SizeAt(int frame) {
            return motion == VideoMotion.Zoom ? VideoPath.ZoomSize(from, Math.Abs(screen.zoom), VideoPath.Time(frame, Count)) : screen.zoom;
        }

        protected override void Prepare(int frame) {
            if (motion == VideoMotion.Zoom) {
                // A view can be flipped (a negative size): the sign stays.
                settings.zoom = screen.zoom < 0.0 ? -SizeAt(frame) : SizeAt(frame);
                // The path of each frame on its own: a wide frame does not need the deep one.
                var probe = screen.Clone();
                probe.zoom = settings.zoom;
                settings.deepZoom = ExportGeometry.GpuExportUsesDeepZoom(probe, Width * Samples, Height * Samples) ? DeepZoomMode.On : DeepZoomMode.Off;
            } else {
                VideoPath.JuliaLoop(screen.seedX, screen.seedY, radius, frame, Count, out double x, out double y);
                settings.seedX = (float)x;
                settings.seedY = (float)y;
            }
            if (Material == null) Material = FractalShaderSetup.CreateMaterial(settings);
            else FractalShaderSetup.Apply(Material, settings);
            if (Material == null) { Error = "shader " + FractalShaderSetup.ShaderName(settings) + " not found"; return; }
            KeepColours();
            view = ExportGeometry.GpuExportView(settings, Width, Height);
        }

        protected override void DrawTile(PixelRect tile, RenderTexture target) {
            ExportGeometry.ApplyGpuTileView(Material, ExportGeometry.TileView(view, Width, Height, tile), view, settings, target.width, target.height);
            Graphics.Blit(null, target, Material);
        }

        public override void Dispose() {
            settings.ReleaseOrbit();
            base.Dispose();
        }
    }

    /// The Mandelbulb while its power changes: the camera, the light and the colours are those of the screen.
    public sealed class PowerVideoFrames : VideoFrames {

        readonly Matrix4x4 corners;
        readonly double from, to;
        readonly Func<float, float> bound;

        /// material: a material of the 3D shader with all its values (this object destroys it). bound: the radius of the
        /// sphere around the fractal for a power.
        public PowerVideoFrames(Material material, Matrix4x4 corners, double from, double to, Func<float, float> bound,
                                int width, int height, int count, int samples = 1)
            : base(width, height, count, samples, ExportGeometry.DefaultRaymarchTile) {
            if (material == null) throw new ArgumentNullException(nameof(material));
            Material = material;
            this.corners = corners;
            this.from = from;
            this.to = to;
            this.bound = bound;
        }

        public double PowerAt(int frame) { return VideoPath.PowerLoop(from, to, frame, Count); }

        protected override void Prepare(int frame) {
            float p = (float)PowerAt(frame);
            Material.SetFloat("_Power", p);
            if (bound != null) Material.SetFloat("_BoundRadius", bound(p));
        }

        protected override void DrawTile(PixelRect tile, RenderTexture target) {
            Material.SetMatrix("_FrustumCornersES", ExportGeometry.TileCorners(corners, Width, Height, tile));
            RaymarchTiles.CornerBlit(target, Material);
        }
    }
}
