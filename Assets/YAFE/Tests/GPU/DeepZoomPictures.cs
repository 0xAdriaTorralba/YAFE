using System;
using System.Collections;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using YAFE.Export;

namespace YAFE.GPU.Tests {

    /// Writes colour pictures of deep views as PNG files, for a person to look at. This is not a test: it runs only
    /// when it is selected by name, and it writes to the folder that the environment variable YAFE_DEEPZOOM_OUT names.
    public class DeepZoomPictures {

        const int Pixels = 768;

        static Fractal2DSettings Picture(string point, string width, int iterations, string colorMode) {
            DeepView view = Array.Find(DeepZoomViews.Bar, v => v.Name.StartsWith(point, StringComparison.Ordinal));
            Assert.IsNotNull(view, point);
            Fractal2DSettings s = DeepZoomViews.Settings(view, 2);
            s.zoom = double.Parse(width, CultureInfo.InvariantCulture);
            s.iterations = iterations;
            s.colorMode = colorMode;
            return s;
        }

        // The export code of the app (tiles, one reference orbit) draws the picture.
        static void Export(string path, Fractal2DSettings s, int width, int height) {
            var renderer = new GpuFractalTiles(s, width, height, 0f);
            try {
                Assert.IsTrue(FractalShaderSetup.UsesPerturbation(renderer.Settings), path + ": perturbation path");
                var rgb = new byte[ExportGeometry.RgbBytes(width, height)];
                IEnumerator steps = renderer.Render(rgb);
                while (steps.MoveNext()) { }
                Assert.IsNull(renderer.Error, renderer.Error);
                File.WriteAllBytes(path, ExportEncoder.Encode(rgb, width, height, ExportFormat.Png));
            } finally {
                renderer.Dispose();
            }
        }

        // One draw with the keywords of a path (the double-single path at a depth where the app now uses perturbation).
        static void Draw(string path, Fractal2DSettings s, string[] keywords) {
            Material material = FractalShaderSetup.CreateMaterial(s);
            Assert.IsNotNull(material, "material");
            var target = new RenderTexture(Pixels, Pixels, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var copy = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try {
                PlaneView whole = ExportGeometry.GpuExportView(s, Pixels, Pixels);
                ExportGeometry.ApplyGpuTileView(material, whole, whole, s, Pixels, Pixels);
                material.shaderKeywords = keywords;
                Graphics.Blit(null, target, material);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, Pixels, Pixels), 0, 0, false);
                copy.Apply(false);
                File.WriteAllBytes(path, copy.EncodeToPNG());
            } finally {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(copy);
                s.ReleaseOrbit();
            }
        }

        [Test, Explicit("Writes pictures: set YAFE_DEEPZOOM_OUT and select the test by name.")]
        public void WriteColourPictures() {
            string folder = Environment.GetEnvironmentVariable("YAFE_DEEPZOOM_OUT");
            if (string.IsNullOrEmpty(folder)) Assert.Ignore("YAFE_DEEPZOOM_OUT is not set");
            if (!DeepZoomViews.CanRun) Assert.Ignore("needs float textures");
            Directory.CreateDirectory(folder);

            // The same view (1e-13 wide: the smallest view of the page before this work) with the two deep paths.
            var s = new Fractal2DSettings {
                panX = 0.77661059259970186, panY = -0.13460896167502817,     // centre: the seahorse point as doubles
                zoom = 1e-13, iterations = 3000, colorMode = "Smooth Ultra (gradient)",
            };
            Draw(Path.Combine(folder, "seahorse_1e-13_double-single.png"), s, new[] { "_FORMULA_MANDEL", "_DEEP_ZOOM" });
            Draw(Path.Combine(folder, "seahorse_1e-13_perturbation.png"), s, new[] { "_FORMULA_MANDEL", "_PERTURB" });

            Export(Path.Combine(folder, "minibrot_1e-30.png"), Picture("minibrot", "1e-30", 2000, "Smooth Ultra (gradient)"), Pixels, Pixels);
            Export(Path.Combine(folder, "minibrot_3e-30_wide.png"), Picture("minibrot", "3e-30", 2000, "Smooth Fire"), 1280, 720);
            Export(Path.Combine(folder, "seahorse_1e-30.png"), Picture("seahorse", "1e-30", 5000, "Smooth Ultra (gradient)"), Pixels, Pixels);
            Export(Path.Combine(folder, "seahorse_1e-20_trap.png"), Picture("seahorse", "1e-20", 5000, "Orbit Trap (point)"), Pixels, Pixels);
            Export(Path.Combine(folder, "spiral_1e-20.png"), Picture("spiral", "1e-20", 500, "Colormap 1 (Sin)"), Pixels, Pixels);
        }
    }
}
