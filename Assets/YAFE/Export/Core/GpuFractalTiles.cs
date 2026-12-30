using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Collections;
using UnityEngine;
using YAFE.GPU;

namespace YAFE.Export {

    /// 2D GPU export: draws each tile of the image with its own view (ExportGeometry.TileView) into a render texture,
    /// reads it back and copies it into the image. Same shaders and settings as the screen (YAFE.GPU.FractalShaderSetup).
    public sealed class GpuFractalTiles : ITiledRenderer {

        public int Width { get; }
        public int Height { get; }
        public float Progress { get; private set; }
        public string Error { get; private set; }

        /// Settings of the export (on-screen settings, deep-zoom path fixed, palette cycling frozen).
        public Fractal2DSettings Settings { get; }
        /// Whole-image view.
        public PlaneView View { get; }
        public IReadOnlyList<PixelRect> Tiles { get { return tiles; } }
        public int TileSize { get; }

        /// Time spent on tiles before the next frame (ReadPixels waits for the GPU, so this includes GPU time).
        public float FrameBudgetMs = 30f;

        readonly List<PixelRect> tiles;
        Material material;
        Texture2D readback;
        byte[] scratch;

        /// screen: the on-screen settings (FractalGPU.Settings; copied here). timeSeconds: shader time of the
        /// on-screen frame (Time.timeSinceLevelLoad), for the palette cycling. tileSize 0 = automatic.
        public GpuFractalTiles(Fractal2DSettings screen, int width, int height, float timeSeconds, int tileSize = 0) {
            if (screen == null) throw new ArgumentNullException(nameof(screen));
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width;
            Height = height;
            Settings = ExportGeometry.GpuExportSettings(screen, width, height, timeSeconds);
            View = ExportGeometry.GpuExportView(screen, width, height);
            TileSize = tileSize > 0 ? Math.Min(tileSize, SystemInfo.maxTextureSize)
                                    : ExportGeometry.GpuTileSize(Settings, SystemInfo.maxTextureSize);
            tiles = ExportGeometry.Tiles(width, height, TileSize, TileSize);
        }

        public string Description {
            get {
                return "GPU, " + tiles.Count + (tiles.Count == 1 ? " tile" : " tiles") + " of up to " + TileSize + "x" + TileSize +
                       (Settings.deepZoom == DeepZoomMode.On ? ", deep zoom" : "");
            }
        }

        public IEnumerator Render(byte[] rgb) {
            if (rgb == null || rgb.LongLength < ExportGeometry.RgbBytes(Width, Height)) {
                Error = "image buffer too small";
                yield break;
            }
            material = FractalShaderSetup.CreateMaterial(Settings);
            if (material == null) {
                Error = "shader " + FractalShaderSetup.ShaderName(Settings) + " not found";
                yield break;
            }
            int maxW = 0, maxH = 0;
            foreach (var t in tiles) {
                maxW = Math.Max(maxW, t.Width);
                maxH = Math.Max(maxH, t.Height);
            }
            readback = new Texture2D(maxW, maxH, TextureFormat.RGBA32, false);
            readback.hideFlags = HideFlags.HideAndDontSave;
            scratch = new byte[maxW * maxH * 4];

            var watch = Stopwatch.StartNew();
            for (int k = 0; k < tiles.Count; k++) {
                RenderTile(tiles[k], rgb);
                Progress = (float)(k + 1) / tiles.Count;
                if (k + 1 < tiles.Count && watch.Elapsed.TotalMilliseconds >= FrameBudgetMs) {
                    yield return null;
                    watch.Reset();
                    watch.Start();
                }
            }
            Release();
        }

        void RenderTile(PixelRect tile, byte[] rgb) {
            ExportGeometry.ApplyGpuTileView(material, ExportGeometry.TileView(View, Width, Height, tile), View, Settings, tile.Width, tile.Height);
            // sRGB target: the shader output is stored as the screen shows it (the canvas writes to an sRGB buffer).
            RenderTexture rt = RenderTexture.GetTemporary(tile.Width, tile.Height, 0, RenderTextureFormat.ARGB32,
                                                          RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try {
                Graphics.Blit(null, rt, material);
                RenderTexture.active = rt;
                readback.ReadPixels(new Rect(0, 0, tile.Width, tile.Height), 0, 0, false);
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
            CopyReadback(readback, scratch, tile, rgb, Width);
        }

        /// Copies the lower-left tile.Width x tile.Height pixels of an RGBA32 texture into the image.
        internal static void CopyReadback(Texture2D tex, byte[] scratch, PixelRect tile, byte[] rgb, int imageWidth) {
            NativeArray<byte> data = tex.GetRawTextureData<byte>();
            int stride = tex.width * 4;
            int length = stride * (tile.Height - 1) + tile.Width * 4;
            NativeArray<byte>.Copy(data, 0, scratch, 0, length);
            TileStitcher.CopyRgba(scratch, stride, tile, rgb, imageWidth);
        }

        void Release() {
            if (material != null) { DestroyObject(material); material = null; }
            if (readback != null) { DestroyObject(readback); readback = null; }
            Settings.ReleaseOrbit();
            scratch = null;
        }

        static void DestroyObject(UnityEngine.Object o) {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        public void Dispose() { Release(); }
    }
}
