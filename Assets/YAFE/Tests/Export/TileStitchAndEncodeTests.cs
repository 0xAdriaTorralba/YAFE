using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace YAFE.Export.Tests {

    /// Stitching (every tile lands at its exact place, no seams, no gaps, no overlaps), the encoders (orientation and
    /// channel order of EncodeArrayToPNG / JPG on the RGB24 buffer), and the "Export resolution" presets.
    public class TileStitchAndEncodeTests {

        // A colour that only the pixel (x, y) of the whole image has (for images up to 4096 x 4096).
        static Color32 Signature(int x, int y) {
            return new Color32((byte)(x & 0xFF), (byte)(y & 0xFF), (byte)(((x >> 8) & 0x0F) | ((y >> 8) & 0x0F) << 4), 255);
        }

        [TestCase(1000, 700, 256, 256)]
        [TestCase(997, 613, 97, 61)]
        [TestCase(300, 200, 300, 200)]
        [TestCase(64, 48, 1, 7)]
        public void StitchedTiles_GiveEveryPixelItsOwnColour(int width, int height, int tileW, int tileH) {
            var image = new byte[width * height * 3];
            for (int i = 0; i < image.Length; i++) image[i] = 0xAB;
            int stride = (tileW + 3) * 4;   // readback textures are wider than the tile
            var buffer = new byte[stride * tileH];
            foreach (var tile in ExportGeometry.Tiles(width, height, tileW, tileH)) {
                // What a renderer does: fill the tile from its own origin (local pixel i, j = image pixel X + i, Y + j).
                for (int j = 0; j < tile.Height; j++) {
                    for (int i = 0; i < tile.Width; i++) {
                        Color32 c = Signature(tile.X + i, tile.Y + j);
                        int o = j * stride + i * 4;
                        buffer[o] = c.r; buffer[o + 1] = c.g; buffer[o + 2] = c.b; buffer[o + 3] = 255;
                    }
                }
                TileStitcher.CopyRgba(buffer, stride, tile, image, width);
            }
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    Color32 got = TileStitcher.GetPixel(image, width, x, y);
                    Color32 want = Signature(x, y);
                    if (got.r != want.r || got.g != want.g || got.b != want.b) {
                        Assert.Fail("pixel " + x + "," + y + " holds " + got + ", expected " + want);
                    }
                }
            }
        }

        [Test]
        public void StitchedBands_FromColor32() {
            const int width = 333, height = 250;
            var image = new byte[width * height * 3];
            var bands = ExportGeometry.Bands(width, height, 17);
            foreach (var band in bands) {
                var src = new Color32[band.Width * band.Height];
                for (int j = 0; j < band.Height; j++) {
                    for (int i = 0; i < band.Width; i++) src[j * band.Width + i] = Signature(i, band.Y + j);
                }
                TileStitcher.CopyColor32(src, band, image, width);
            }
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    Color32 got = TileStitcher.GetPixel(image, width, x, y), want = Signature(x, y);
                    Assert.IsTrue(got.r == want.r && got.g == want.g && got.b == want.b, "pixel " + x + "," + y);
                }
            }
        }

        [Test]
        public void Stitch_RejectsTilesOutsideTheImage() {
            var image = new byte[10 * 10 * 3];
            var src = new byte[4 * 4 * 4];
            Assert.Throws<ArgumentOutOfRangeException>(() => TileStitcher.CopyRgba(src, 16, new PixelRect(8, 0, 4, 4), image, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => TileStitcher.CopyRgba(src, 16, new PixelRect(0, 8, 4, 4), image, 10));
            Assert.Throws<ArgumentException>(() => TileStitcher.CopyRgba(src, 8, new PixelRect(0, 0, 4, 4), image, 10));
        }

        // ---------------------------------------------------------------- encoders

        static byte[] TestImage(int width, int height) {
            var rgb = new byte[width * height * 3];
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    Color32 c = Signature(x * 37, y * 11);
                    int i = (y * width + x) * 3;
                    rgb[i] = c.r; rgb[i + 1] = c.g; rgb[i + 2] = (byte)(x * 255 / Math.Max(1, width - 1));
                }
            }
            return rgb;
        }

        [Test]
        public void Png_RoundTripKeepsEveryPixel_BottomRowFirst() {
            const int width = 13, height = 7;
            byte[] rgb = TestImage(width, height);
            byte[] png = ExportEncoder.Encode(rgb, width, height, ExportFormat.Png);
            int w, h;
            Assert.IsTrue(ExportEncoder.TryReadPngSize(png, out w, out h), "PNG header");
            Assert.AreEqual(width, w);
            Assert.AreEqual(height, h);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try {
                Assert.IsTrue(tex.LoadImage(png), "Unity decodes the PNG");
                Assert.AreEqual(width, tex.width);
                Assert.AreEqual(height, tex.height);
                Color32[] px = tex.GetPixels32();   // bottom row first, like the export buffer
                for (int y = 0; y < height; y++) {
                    for (int x = 0; x < width; x++) {
                        Color32 got = px[y * width + x], want = TileStitcher.GetPixel(rgb, width, x, y);
                        Assert.IsTrue(got.r == want.r && got.g == want.g && got.b == want.b,
                            "pixel " + x + "," + y + " " + got + " != " + want + " (row order or channel order)");
                    }
                }
            } finally {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void Jpg_DecodesWithTheRightSizeAndColours() {
            const int width = 64, height = 32;
            var rgb = new byte[width * height * 3];
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    int i = (y * width + x) * 3;
                    bool top = y >= height / 2;   // top half red, bottom half blue
                    rgb[i] = (byte)(top ? 220 : 20); rgb[i + 1] = 30; rgb[i + 2] = (byte)(top ? 20 : 220);
                }
            }
            byte[] jpg = ExportEncoder.Encode(rgb, width, height, ExportFormat.Jpg);
            Assert.AreEqual(0xFF, jpg[0]);
            Assert.AreEqual(0xD8, jpg[1], "JPEG SOI marker");
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try {
                Assert.IsTrue(tex.LoadImage(jpg));
                Assert.AreEqual(width, tex.width);
                Assert.AreEqual(height, tex.height);
                Color32 bottom = tex.GetPixel(width / 2, 4), top = tex.GetPixel(width / 2, height - 5);
                Assert.Greater(top.r, 180, "top is red: " + top);
                Assert.Greater(bottom.b, 180, "bottom is blue: " + bottom);
            } finally {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void FormatNames() {
            Assert.AreEqual(ExportFormat.Png, ExportEncoder.FromName("PNG"));
            Assert.AreEqual(ExportFormat.Jpg, ExportEncoder.FromName("JPG"));
            Assert.AreEqual(ExportFormat.Jpg, ExportEncoder.FromName(".jpg"));
            Assert.AreEqual(ExportFormat.Jpg, ExportEncoder.FromName("jpeg"));
            Assert.AreEqual(ExportFormat.Png, ExportEncoder.FromName(null));
            Assert.AreEqual(".jpg", ExportEncoder.Extension(ExportFormat.Jpg));
            Assert.AreEqual("image/png", ExportEncoder.MimeType(ExportFormat.Png));
        }

        // ---------------------------------------------------------------- presets

        [Test]
        public void Presets_PerPlatform() {
            var desktop = ExportPresets.Available(ExportPlatform.Desktop);
            var web = ExportPresets.Available(ExportPlatform.Web);
            var mobile = ExportPresets.Available(ExportPlatform.Mobile);
            Assert.AreSame(ExportPresets.Screen, desktop[0], "Screen first");
            CollectionAssert.Contains(desktop, ExportPresets.UHD16K);
            CollectionAssert.Contains(web, ExportPresets.UHD8K);
            CollectionAssert.DoesNotContain(web, ExportPresets.UHD16K);
            CollectionAssert.Contains(mobile, ExportPresets.UHD4K);
            CollectionAssert.DoesNotContain(mobile, ExportPresets.UHD8K);
            Assert.AreEqual(7680, ExportPresets.UHD8K.Width);
            Assert.AreEqual(4320, ExportPresets.UHD8K.Height);
            Assert.IsTrue(ExportPresets.Screen.IsScreen);
        }

        [Test]
        public void Selection_IsLimitedToThePlatform() {
            ExportPlatform saved = ExportSelection.Platform;
            ExportPreset savedPreset = ExportSelection.Selected;
            try {
                ExportSelection.Platform = ExportPlatform.Web;
                Assert.IsTrue(ExportSelection.Select("8k"));
                Assert.AreSame(ExportPresets.UHD8K, ExportSelection.Selected);
                Assert.AreEqual(ExportSelection.Labels().IndexOf(ExportPresets.UHD8K.Label), ExportSelection.SelectedIndex);
                Assert.IsFalse(ExportSelection.Select("16k"), "16K is desktop only");
                Assert.AreSame(ExportPresets.UHD8K, ExportSelection.Selected, "a refused choice changes nothing");
                ExportSelection.SelectedIndex = 0;
                Assert.AreSame(ExportPresets.Screen, ExportSelection.Selected);
                ExportSelection.Platform = ExportPlatform.Mobile;
                Assert.IsFalse(ExportSelection.Select("8k"));
                ExportSelection.Selected = ExportPresets.UHD8K;
                Assert.AreSame(ExportPresets.Screen, ExportSelection.Selected, "too large for a phone: Screen");
                Assert.IsFalse(ExportSelection.Select("nonsense"));
            } finally {
                ExportSelection.Platform = saved;
                ExportSelection.Selected = savedPreset;
            }
        }
    }
}
