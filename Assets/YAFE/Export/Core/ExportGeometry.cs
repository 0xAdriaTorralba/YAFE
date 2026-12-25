using System;
using System.Collections.Generic;
using UnityEngine;
using YAFE.Compute;
using YAFE.GPU;

namespace YAFE.Export {

    /// A rectangle of the export image, in pixels. Y counts from the bottom row (Texture2D order).
    public readonly struct PixelRect {
        public readonly int X;
        public readonly int Y;
        public readonly int Width;
        public readonly int Height;

        public PixelRect(int x, int y, int width, int height) {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public override string ToString() { return "(" + X + "," + Y + " " + Width + "x" + Height + ")"; }
    }

    /// View of a 2D GPU render: the centre in view space (= -pan) and the extents that the whole render covers
    /// (x across the width, y across the height). The 2D shaders draw the pixel at uv at centre + (uv - 0.5) * extent.
    public readonly struct PlaneView {
        public readonly double CenterX;
        public readonly double CenterY;
        public readonly double ExtentX;
        public readonly double ExtentY;

        public PlaneView(double centerX, double centerY, double extentX, double extentY) {
            CenterX = centerX;
            CenterY = centerY;
            ExtentX = extentX;
            ExtentY = extentY;
        }
    }

    /// Pure geometry of the tiled export: how the export frames the on-screen view, how the image is split into
    /// tiles, and the view of every tile, for the 2D GPU shaders, the 2D CPU kernel and the 3D raymarcher.
    ///
    /// Framing ("contain"): the export has the same centre as the screen and shows the whole on-screen view without
    /// stretching it. The side that is relatively shorter keeps the on-screen extent; the other side grows. The 2D
    /// views are square on screen, so a 16:9 export shows the on-screen square in its middle plus more on the sides.
    public static class ExportGeometry {

        /// Short side, in pixels, of the on-screen 2D GPU views (800 x 800 render textures). The automatic
        /// deep-zoom threshold (FractalCatalog.DeepZoomThreshold) was tuned at that size.
        public const int ReferenceViewPixels = 800;

        /// Default size of the GPU tiles; a tile renders in one draw call.
        public const int DefaultGpuTile = 1024;

        /// Default size of the 3D tiles (the raymarcher costs much more per pixel than the 2D shaders).
        public const int DefaultRaymarchTile = 512;

        /// Pixels per band of the CPU export (about 1 M pixels: 4 MB of RGBA per band).
        public const int CpuBandPixels = 1 << 20;

        // ---------------------------------------------------------------- framing

        /// Relative tolerance under which a view and an export count as having the same aspect ratio. The CPU view
        /// is built as xmax * (width / height), which can miss width / height by an ulp; such a view is kept as is,
        /// so a screen-size export uses the screen's own numbers.
        public const double SameAspectTolerance = 1e-12;

        /// Extents of a width x height export that shows the on-screen view (viewX x viewY) whole, same centre, no
        /// stretch. A negative extent (flipped view) keeps its sign.
        public static void Contain(double viewX, double viewY, int width, int height, out double extentX, out double extentY) {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Export size must be positive.");
            double ax = Math.Abs(viewX), ay = Math.Abs(viewY);
            double lhs = ax * height, rhs = ay * width;
            if (Math.Abs(lhs - rhs) <= SameAspectTolerance * Math.Max(lhs, rhs)) {
                extentX = viewX;
                extentY = viewY;
            } else if (lhs > rhs) {
                extentX = viewX;
                extentY = WithSign(ax * height / width, viewY);
            } else {
                extentY = viewY;
                extentX = WithSign(ay * width / height, viewX);
            }
        }

        static double WithSign(double magnitude, double sign) {
            return sign < 0.0 ? -magnitude : magnitude;
        }

        // ---------------------------------------------------------------- tiles

        /// Splits [0, total) into ceil(total / maxPart) parts whose sizes differ by at most one. Returns the n + 1
        /// boundaries: part i is [bounds[i], bounds[i + 1]).
        public static int[] Split(int total, int maxPart) {
            if (total <= 0) throw new ArgumentOutOfRangeException(nameof(total));
            if (maxPart <= 0) throw new ArgumentOutOfRangeException(nameof(maxPart));
            int n = (int)(((long)total + maxPart - 1) / maxPart);
            var bounds = new int[n + 1];
            for (int i = 0; i <= n; i++) bounds[i] = (int)((long)total * i / n);
            return bounds;
        }

        /// Tiles of at most maxWidth x maxHeight that cover width x height exactly once: bottom row of tiles first,
        /// left to right. Tile sizes differ by at most one pixel per axis (no thin slivers at the edges).
        public static List<PixelRect> Tiles(int width, int height, int maxWidth, int maxHeight) {
            int[] xs = Split(width, maxWidth);
            int[] ys = Split(height, maxHeight);
            var list = new List<PixelRect>((xs.Length - 1) * (ys.Length - 1));
            for (int j = 0; j + 1 < ys.Length; j++) {
                for (int i = 0; i + 1 < xs.Length; i++) {
                    list.Add(new PixelRect(xs[i], ys[j], xs[i + 1] - xs[i], ys[j + 1] - ys[j]));
                }
            }
            return list;
        }

        /// Full-width bands of at most maxRows rows (CPU export), bottom band first.
        public static List<PixelRect> Bands(int width, int height, int maxRows) {
            return Tiles(width, height, width, maxRows);
        }

        /// Rows per CPU band for an image of this width: about CpuBandPixels pixels, at least one row.
        public static int CpuBandRows(int width, int height) {
            return Mathf.Clamp(CpuBandPixels / Math.Max(1, width), 1, Math.Max(1, height));
        }

        // ---------------------------------------------------------------- 2D GPU

        /// Whole-image view of a width x height export of the on-screen view s (extents zoom x zoom * aspect).
        /// The centre is in the view coordinates of s (-pan): an offset from the origin of s when s has one.
        public static PlaneView GpuExportView(Fractal2DSettings s, int width, int height) {
            double ex, ey;
            Contain(s.zoom, s.zoom * s.aspect, width, height, out ex, out ey);
            return new PlaneView(-s.panX, -s.panY, ex, ey);
        }

        /// The part of the whole-image view that one tile covers. Pixel (X, Y) of the image is drawn at the same
        /// point of the plane whether it is rendered in one pass or in the tile: uv ((X + 0.5) / W, (Y + 0.5) / H).
        public static PlaneView TileView(PlaneView full, int width, int height, PixelRect tile) {
            double fx = (tile.X + 0.5 * tile.Width) / width - 0.5;
            double fy = (tile.Y + 0.5 * tile.Height) / height - 0.5;
            return new PlaneView(full.CenterX + fx * full.ExtentX, full.CenterY + fy * full.ExtentY,
                                 full.ExtentX * tile.Width / width, full.ExtentY * tile.Height / height);
        }

        /// Point of the plane (view space) at the centre of pixel (px, py) of a width x height render of view, in
        /// double precision. Same mapping as the shaders (yafe_pixelOffset - _Pan, or _CenterDS + offset).
        public static void PixelCentre(PlaneView view, int width, int height, int px, int py, out double x, out double y) {
            x = view.CenterX + ((px + 0.5) / width - 0.5) * view.ExtentX;
            y = view.CenterY + ((py + 0.5) / height - 0.5) * view.ExtentY;
        }

        /// True when the export renders with the double-single (deep zoom) shader path. Always when the screen does.
        /// In Auto mode also when the export pixel is smaller than an on-screen pixel at the automatic threshold:
        /// an 8K export has about 5x smaller pixels than the 800 px view, and plain floats would show blocks there.
        public static bool GpuExportUsesDeepZoom(Fractal2DSettings s, int width, int height) {
            if (FractalShaderSetup.UsesDeepZoom(s)) return true;
            if (s.deepZoom != DeepZoomMode.Auto) return false;
            var probe = s.Clone();
            probe.deepZoom = DeepZoomMode.On;
            if (!FractalShaderSetup.UsesDeepZoom(probe)) return false;   // family, degree or Henriksen: no deep path
            PlaneView v = GpuExportView(s, width, height);
            double pixel = Math.Max(Math.Abs(v.ExtentX) / width, Math.Abs(v.ExtentY) / height);
            return pixel < FractalCatalog.DeepZoomThreshold / ReferenceViewPixels;
        }

        /// Settings the export renders with: a copy of the on-screen settings with the deep-zoom path fixed for the
        /// whole export (On or Off, never Auto) and the palette cycling frozen at its phase at timeSeconds (the
        /// shader time, Time.timeSinceLevelLoad), so every tile has the colours the screen shows at that moment.
        /// zoom and pan stay the on-screen values: the Henriksen tolerance (zoom / detail) is the on-screen one.
        public static Fractal2DSettings GpuExportSettings(Fractal2DSettings screen, int width, int height, float timeSeconds) {
            var s = screen.Clone();
            s.deepZoom = GpuExportUsesDeepZoom(screen, width, height) ? DeepZoomMode.On : DeepZoomMode.Off;
            if (s.cycleSpeed != 0f) {
                // Not wrapped: the cosine palettes are not periodic with period 1 in every channel.
                s.paletteOffset = s.paletteOffset + timeSeconds * s.cycleSpeed;
                s.cycleSpeed = 0f;
            }
            return s;
        }

        /// Writes the view uniforms of one tile; the other uniforms come from FractalShaderSetup.Apply with the
        /// export settings. _Zoom carries both extents, so _Aspect is 1.
        /// s: the export settings. When they use the perturbation path, the tile gets its offset from the
        /// reference point of s (one reference orbit for all tiles).
        /// image: the view of the whole image (GpuExportView), which is the same for all its tiles.
        /// pixelsX, pixelsY: the size of the render target of the tile.
        public static void ApplyGpuTileView(Material m, PlaneView tile, PlaneView image, Fractal2DSettings s, int pixelsX, int pixelsY) {
            m.SetVector("_Zoom", new Vector4((float)tile.ExtentX, (float)tile.ExtentY, 0f, 0f));
            m.SetFloat("_Aspect", 1f);
            // The tile centre is in the view coordinates of s (as -pan is): the origin of s is added for the
            // float and double-single paths. The perturbation path takes the origin with all its digits.
            double centreX = s != null ? s.PlaneX(tile.CenterX) : tile.CenterX;
            double centreY = s != null ? s.PlaneY(tile.CenterY) : tile.CenterY;
            m.SetVector("_Pan", new Vector4((float)(-centreX), (float)(-centreY), 0f, 0f));
            m.SetVector("_CenterDS", DoubleSingle.SplitPair(centreX, centreY));
            if (s != null && FractalShaderSetup.UsesPerturbation(s)) {
                FractalShaderSetup.ApplyPerturbation(m, s, tile.CenterX, tile.CenterY, tile.ExtentX, tile.ExtentY,
                                                     image.ExtentX, image.ExtentY, pixelsX, pixelsY);
            }
        }

        /// GPU tile size: smaller tiles for costly views, so no single draw call runs long (a long draw call can
        /// reset the GPU driver or lose the WebGL context). Each step keeps pixels x cost of one draw call at or
        /// below that of a full tile with 1000 iterations (1024 x 1024 x 1000), up to the largest cost of the GPU
        /// page: 10 000 iterations of a deep view.
        public static int GpuTileSize(Fractal2DSettings s, int maxTextureSize) {
            long cost = Math.Max(1, s.iterations) * (FractalShaderSetup.UsesDeepZoom(s) ? 4L : 1L);
            int t = DefaultGpuTile;
            if (cost > 1000) t = 512;
            if (cost > 4000) t = 256;
            if (cost > 16000) t = 128;
            if (maxTextureSize > 0) t = Math.Min(t, maxTextureSize);
            return Math.Max(16, t);
        }

        // ---------------------------------------------------------------- 2D CPU

        /// Kernel parameters of a width x height export of the on-screen render 'screen'. The kernel maps pixel px
        /// to XMin + (px / Width) * ViewWidth + PanX, so the view rectangle is [XMin, XMin + ViewWidth] (+ pan).
        /// Detail is scaled with the view width so the Henriksen tolerance (ViewWidth / Detail) stays the on-screen one.
        public static KernelParams CpuExportParams(KernelParams screen, int width, int height) {
            double vw, vh;
            Contain(screen.ViewWidth, screen.ViewHeight, width, height, out vw, out vh);
            double cx = screen.XMin + 0.5 * screen.ViewWidth;
            double cy = screen.YMin + 0.5 * screen.ViewHeight;
            double xmin = vw == screen.ViewWidth ? screen.XMin : cx - 0.5 * vw;
            double ymin = vh == screen.ViewHeight ? screen.YMin : cy - 0.5 * vh;
            return new KernelParams(width, height, xmin, ymin, vw, vh, screen.PanX, screen.PanY,
                                    screen.MaxIters, screen.Threshold, screen.Degree, ScaledDetail(screen.Detail, vw, screen.ViewWidth),
                                    screen.Family, screen.Algorithm, screen.Julia, screen.CRe, screen.CIm,
                                    screen.Colormap, screen.Smooth);
        }

        /// Detail for a view width of exportViewWidth that keeps the tolerance ViewWidth / Detail of the screen.
        public static int ScaledDetail(int detail, double exportViewWidth, double screenViewWidth) {
            if (screenViewWidth == 0.0 || exportViewWidth == screenViewWidth) return detail;
            double d = detail * Math.Abs(exportViewWidth / screenViewWidth);
            if (double.IsNaN(d) || d < 1.0) return 1;
            if (d >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(d);
        }

        /// Kernel parameters of the rows [rowStart, rowStart + rowCount) of the export 'full'. Same width, XMin,
        /// ViewWidth and Detail: x of every pixel is the same double as in one pass, and so is the Henriksen tolerance.
        /// y differs from the one-pass value by rounding only (the public kernel API has no row offset).
        public static KernelParams CpuBandParams(KernelParams full, int rowStart, int rowCount) {
            double ymin = full.YMin + ((double)rowStart / full.Height) * full.ViewHeight;
            double vh = full.ViewHeight * ((double)rowCount / full.Height);
            return new KernelParams(full.Width, rowCount, full.XMin, ymin, full.ViewWidth, vh, full.PanX, full.PanY,
                                    full.MaxIters, full.Threshold, full.Degree, full.Detail, full.Family, full.Algorithm,
                                    full.Julia, full.CRe, full.CIm, full.Colormap, full.Smooth);
        }

        // ---------------------------------------------------------------- 3D

        /// Eye-space corner rays of a width x height export (rows: top left, top right, bottom right, bottom left;
        /// z = -1), the layout of RaymarchController.GetFrustumCorners. Same vertical field of view as the camera
        /// when the export is at least as wide as the screen (screenAspect = camera aspect); "contain" otherwise.
        public static Matrix4x4 RaymarchExportCorners(float fovDegrees, float screenAspect, int width, int height) {
            double tanV = Math.Tan(fovDegrees * 0.5 * Math.PI / 180.0);
            double ex, ey;
            Contain(2.0 * tanV * screenAspect, 2.0 * tanV, width, height, out ex, out ey);
            float hx = (float)(0.5 * ex), hy = (float)(0.5 * ey);
            var m = Matrix4x4.identity;
            m.SetRow(0, new Vector4(-hx, hy, -1f, 0f));
            m.SetRow(1, new Vector4(hx, hy, -1f, 0f));
            m.SetRow(2, new Vector4(hx, -hy, -1f, 0f));
            m.SetRow(3, new Vector4(-hx, -hy, -1f, 0f));
            return m;
        }

        /// Corner rays of one tile. The rays of an image are linear across it (the corners form a rectangle at
        /// z = -1), so the tile corners are the image rays at the tile corners, and every pixel centre gets the
        /// ray it has in a one-pass render.
        public static Matrix4x4 TileCorners(Matrix4x4 full, int width, int height, PixelRect tile) {
            Vector4 tl = full.GetRow(0), br = full.GetRow(2), bl = full.GetRow(3);
            double u0 = (double)tile.X / width, u1 = (double)(tile.X + tile.Width) / width;
            double v0 = (double)tile.Y / height, v1 = (double)(tile.Y + tile.Height) / height;
            var m = Matrix4x4.identity;
            m.SetRow(0, RayAt(bl, br, tl, u0, v1));
            m.SetRow(1, RayAt(bl, br, tl, u1, v1));
            m.SetRow(2, RayAt(bl, br, tl, u1, v0));
            m.SetRow(3, RayAt(bl, br, tl, u0, v0));
            return m;
        }

        /// Ray at (u, v) of the image (0..1, v up): bl + u (br - bl) + v (tl - bl).
        public static Vector4 RayAt(Vector4 bl, Vector4 br, Vector4 tl, double u, double v) {
            return new Vector4(
                (float)(bl.x + u * ((double)br.x - bl.x) + v * ((double)tl.x - bl.x)),
                (float)(bl.y + u * ((double)br.y - bl.y) + v * ((double)tl.y - bl.y)),
                (float)(bl.z + u * ((double)br.z - bl.z) + v * ((double)tl.z - bl.z)),
                (float)(bl.w + u * ((double)br.w - bl.w) + v * ((double)tl.w - bl.w)));
        }

        // ---------------------------------------------------------------- memory

        /// Bytes of the RGB image the export keeps while it renders (3 bytes per pixel).
        public static long RgbBytes(int width, int height) {
            return (long)width * height * 3L;
        }
    }
}
