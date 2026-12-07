using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace YAFE.Export {

    /// 3D export: raymarches each tile with the tile's corner rays (ExportGeometry.TileCorners) and the material of
    /// the 3D page ("Fractals/3DScene", set up once by RaymarchController.ApplyMaterial, so the camera, light and
    /// fractal are frozen at the moment of the export even while the camera rotates).
    public sealed class RaymarchTiles : ITiledRenderer {

        public int Width { get; }
        public int Height { get; }
        public float Progress { get; private set; }
        public string Error { get; private set; }

        public Matrix4x4 Corners { get; }
        public IReadOnlyList<PixelRect> Tiles { get { return tiles; } }
        public int TileSize { get; }

        public float FrameBudgetMs = 30f;

        readonly List<PixelRect> tiles;
        Material material;
        readonly bool ownsMaterial;
        Texture2D readback;
        byte[] scratch;

        /// material: a material of the 3D shader with every uniform set (it becomes the renderer's and is destroyed
        /// at the end when ownsMaterial). corners: the whole-image corner rays (ExportGeometry.RaymarchExportCorners).
        public RaymarchTiles(Material material, Matrix4x4 corners, int width, int height, int tileSize = 0, bool ownsMaterial = true) {
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            this.material = material;
            this.ownsMaterial = ownsMaterial;
            Corners = corners;
            Width = width;
            Height = height;
            TileSize = Math.Max(16, Math.Min(tileSize > 0 ? tileSize : ExportGeometry.DefaultRaymarchTile, SystemInfo.maxTextureSize));
            tiles = ExportGeometry.Tiles(width, height, TileSize, TileSize);
        }

        public string Description {
            get { return "3D raymarch, " + tiles.Count + (tiles.Count == 1 ? " tile" : " tiles") + " of up to " + TileSize + "x" + TileSize; }
        }

        public IEnumerator Render(byte[] rgb) {
            if (rgb == null || rgb.LongLength < ExportGeometry.RgbBytes(Width, Height)) {
                Error = "image buffer too small";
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
            material.SetMatrix("_FrustumCornersES", ExportGeometry.TileCorners(Corners, Width, Height, tile));
            RenderTexture rt = RenderTexture.GetTemporary(tile.Width, tile.Height, 0, RenderTextureFormat.ARGB32,
                                                          RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try {
                CornerBlit(rt, material);
                RenderTexture.active = rt;
                readback.ReadPixels(new Rect(0, 0, tile.Width, tile.Height), 0, 0, false);
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
            GpuFractalTiles.CopyReadback(readback, scratch, tile, rgb, Width);
        }

        /// Full-target quad with the frustum-corner index in the vertex z, as RaymarchController.CustomGraphicsBlit
        /// draws it: bottom left z = 3, bottom right 2, top right 1, top left 0.
        public static void CornerBlit(RenderTexture dest, Material mat, int pass = 0) {
            RenderTexture.active = dest;
            GL.PushMatrix();
            GL.LoadOrtho();
            mat.SetPass(pass);
            GL.Begin(GL.QUADS);
            GL.MultiTexCoord2(0, 0f, 0f);
            GL.Vertex3(0f, 0f, 3f);
            GL.MultiTexCoord2(0, 1f, 0f);
            GL.Vertex3(1f, 0f, 2f);
            GL.MultiTexCoord2(0, 1f, 1f);
            GL.Vertex3(1f, 1f, 1f);
            GL.MultiTexCoord2(0, 0f, 1f);
            GL.Vertex3(0f, 1f, 0f);
            GL.End();
            GL.PopMatrix();
        }

        void Release() {
            if (readback != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(readback); else UnityEngine.Object.DestroyImmediate(readback);
                readback = null;
            }
            if (ownsMaterial && material != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(material); else UnityEngine.Object.DestroyImmediate(material);
            }
            material = null;
            scratch = null;
        }

        public void Dispose() { Release(); }
    }
}
