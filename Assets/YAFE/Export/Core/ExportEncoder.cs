using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace YAFE.Export {

    public enum ExportFormat { Png = 0, Jpg = 1 }

    /// Encodes the RGB24 export image (bottom row first) without a Texture2D: a texture that large would also need
    /// a GPU texture of that size, beyond the maximum texture size of many GPUs (and of WebGL).
    public static class ExportEncoder {

        public const int JpgQuality = 90;

        /// The format of the RGB24 image buffer. The bytes are the sRGB values the screen shows; the encoders
        /// copy them as they are.
        public const GraphicsFormat ImageFormat = GraphicsFormat.R8G8B8_UNorm;

        public static byte[] Encode(byte[] rgb, int width, int height, ExportFormat format) {
            if (rgb == null) throw new ArgumentNullException(nameof(rgb));
            if ((long)width * height * 3 > rgb.Length) throw new ArgumentException("Image buffer too small.", nameof(rgb));
            uint rowBytes = (uint)(width * 3);
            return format == ExportFormat.Jpg
                ? ImageConversion.EncodeArrayToJPG(rgb, ImageFormat, (uint)width, (uint)height, rowBytes, JpgQuality)
                : ImageConversion.EncodeArrayToPNG(rgb, ImageFormat, (uint)width, (uint)height, rowBytes);
        }

        /// "PNG", ".png", "jpg", "JPEG" ... (the captions of the format dropdowns). Anything else is PNG.
        public static ExportFormat FromName(string name) {
            if (string.IsNullOrEmpty(name)) return ExportFormat.Png;
            string n = name.Trim().TrimStart('.').ToLowerInvariant();
            return n == "jpg" || n == "jpeg" ? ExportFormat.Jpg : ExportFormat.Png;
        }

        public static string Extension(ExportFormat format) {
            return format == ExportFormat.Jpg ? ".jpg" : ".png";
        }

        public static string MimeType(ExportFormat format) {
            return format == ExportFormat.Jpg ? "image/jpeg" : "image/png";
        }

        /// Width and height from the IHDR chunk of a PNG file, or false (checks and tests).
        public static bool TryReadPngSize(byte[] png, out int width, out int height) {
            width = height = 0;
            if (png == null || png.Length < 24) return false;
            if (png[0] != 0x89 || png[1] != 'P' || png[2] != 'N' || png[3] != 'G') return false;
            width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
            return true;
        }
    }
}
