using System;
using UnityEngine;

namespace YAFE.Export {

    /// Copies rendered tiles into the export image. The image is RGB24 (3 bytes per pixel), bottom row first,
    /// width * 3 bytes per row: the layout ImageConversion.EncodeArrayToPNG / EncodeArrayToJPG read.
    public static class TileStitcher {

        /// Copies an RGBA32 tile (bottom row first, srcStride bytes per row, the tile in its lower-left corner) into
        /// the image at tile.X, tile.Y. Alpha is dropped (the fractals are opaque).
        public static void CopyRgba(byte[] src, int srcStride, PixelRect tile, byte[] dst, int dstWidth) {
            Check(tile, dst, dstWidth);
            if (srcStride < tile.Width * 4) throw new ArgumentException("Source rows are shorter than the tile.", nameof(srcStride));
            if (src.Length < (long)srcStride * (tile.Height - 1) + tile.Width * 4) throw new ArgumentException("Source buffer too small.", nameof(src));
            for (int r = 0; r < tile.Height; r++) {
                int s = r * srcStride;
                int d = ((tile.Y + r) * dstWidth + tile.X) * 3;
                for (int c = 0; c < tile.Width; c++) {
                    dst[d] = src[s];
                    dst[d + 1] = src[s + 1];
                    dst[d + 2] = src[s + 2];
                    s += 4;
                    d += 3;
                }
            }
        }

        /// Copies a Color32 tile (tile.Width x tile.Height, bottom row first, as the CPU kernel writes it) into the image.
        public static void CopyColor32(Color32[] src, PixelRect tile, byte[] dst, int dstWidth) {
            Check(tile, dst, dstWidth);
            if (src.Length < tile.Width * tile.Height) throw new ArgumentException("Source buffer too small.", nameof(src));
            for (int r = 0; r < tile.Height; r++) {
                int s = r * tile.Width;
                int d = ((tile.Y + r) * dstWidth + tile.X) * 3;
                for (int c = 0; c < tile.Width; c++) {
                    Color32 p = src[s++];
                    dst[d] = p.r;
                    dst[d + 1] = p.g;
                    dst[d + 2] = p.b;
                    d += 3;
                }
            }
        }

        static void Check(PixelRect tile, byte[] dst, int dstWidth) {
            if (dst == null) throw new ArgumentNullException(nameof(dst));
            if (tile.X < 0 || tile.Y < 0 || tile.Width <= 0 || tile.Height <= 0 || tile.X + tile.Width > dstWidth)
                throw new ArgumentOutOfRangeException(nameof(tile), "Tile " + tile + " is outside the image width " + dstWidth + ".");
            if ((long)(tile.Y + tile.Height) * dstWidth * 3 > dst.Length)
                throw new ArgumentOutOfRangeException(nameof(tile), "Tile " + tile + " is outside the image.");
        }

        /// Pixel (x, y) of an RGB24 image (tests and checks).
        public static Color32 GetPixel(byte[] rgb, int width, int x, int y) {
            int i = (y * width + x) * 3;
            return new Color32(rgb[i], rgb[i + 1], rgb[i + 2], 255);
        }
    }
}
