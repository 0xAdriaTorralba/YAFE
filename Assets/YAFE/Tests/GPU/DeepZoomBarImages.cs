using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace YAFE.GPU.Tests {

    /// Writes the 22 GPU images of the acceptance bar (docs/deep-zoom/DESIGN.md, section 9) for
    /// Scripts/deepzoom/bar.py compare, and the 26 images of the bar of the Julia sets (section 15). This is not a
    /// test: it runs only when it is selected by name, and it writes to the folder that the environment variable
    /// YAFE_DEEPZOOM_OUT names.
    public class DeepZoomBarImages {

        const int Pixels = 512;

        [Test, Explicit("Writes the images of the acceptance bar: set YAFE_DEEPZOOM_OUT and select the test by name.")]
        public void WriteTheImagesOfTheBar() {
            Write(DeepZoomViews.Bar, "draws.txt");
        }

        /// The 2 images of the measurement for high iteration counts (section 13), for bar.py compare ... high.
        [Test, Explicit("Writes the images of the measurement for high counts: set YAFE_DEEPZOOM_OUT and select the test by name.")]
        public void WriteTheImagesWithHighCounts() {
            Write(DeepZoomViews.HighCounts, "draws-high.txt");
        }

        /// The 26 images of the bar of the Julia sets (section 15), for bar.py compare ... julia.
        [Test, Explicit("Writes the images of the bar of the Julia sets: set YAFE_DEEPZOOM_OUT and select the test by name.")]
        public void WriteTheImagesOfTheJuliaBar() {
            Write(DeepZoomViews.JuliaBar, "draws-julia.txt");
        }

        // The iterations that the draw skipped (section 16). YAFE_DEEPZOOM_SKIP=0 draws without the skip.
        static string SkipOf(Fractal2DSettings s) {
            if (!FractalShaderSetup.SkipIterations || s.julia) return "0";
            Material m = FractalShaderSetup.CreateMaterial(s);
            string skip = m.GetVector("_SeriesInfo").x.ToString(CultureInfo.InvariantCulture);
            UnityEngine.Object.DestroyImmediate(m);
            return skip;
        }

        static void Write(DeepView[] views, string report) {
            FractalShaderSetup.SkipIterations = Environment.GetEnvironmentVariable("YAFE_DEEPZOOM_SKIP") != "0";
            try {
                WriteImages(views, report);
            } finally {
                FractalShaderSetup.SkipIterations = true;
            }
        }

        static void WriteImages(DeepView[] views, string report) {
            string folder = Environment.GetEnvironmentVariable("YAFE_DEEPZOOM_OUT");
            if (string.IsNullOrEmpty(folder)) Assert.Ignore("YAFE_DEEPZOOM_OUT is not set");
            if (!DeepZoomViews.CanRun) Assert.Ignore("needs float textures");
            Directory.CreateDirectory(folder);
            var lines = new List<string>();
            foreach (DeepView view in views) {
                foreach (int radius in DeepZoomViews.Radii) {
                    Fractal2DSettings s = DeepZoomViews.Settings(view, radius);
                    Assert.IsTrue(FractalShaderSetup.UsesPerturbation(s), view.Name);
                    int size = view.Tiled ? 2 * Pixels : Pixels;
                    RawImage image = DeepZoomViews.Draw(s, size, size, view.Tiled ? Pixels : 0);
                    DeepZoomViews.WriteImage(Path.Combine(folder, view.Name + ".r" + radius + ".gpu"), image, view.Iterations);
                    lines.Add(string.Format(CultureInfo.InvariantCulture,
                        "{0,-24} radius {1,2}  {2}x{2}  draw {3,8:F1} ms  orbit {4} values in {5:F2} ms, calculated {6} time(s), skip {7}",
                        view.Name, radius, size, image.DrawMilliseconds, s.Orbit.Last + 1, s.Orbit.LastBuildMilliseconds, s.Orbit.Builds,
                        SkipOf(s)));
                    s.ReleaseOrbit();
                }
            }
            File.WriteAllLines(Path.Combine(folder, report), lines);
        }
    }
}
