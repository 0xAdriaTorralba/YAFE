using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using YAFE.UI;

namespace YAFE.Tests.UI {

    // The built-in gallery: every place must give a view that the pages accept without a change.
    public class BookmarkGalleryTests {

        const int Cpu = ViewLinkState.PageCpu2D, Gpu = ViewLinkState.PageGpu2D, ThreeD = ViewLinkState.PageGpu3D;
        // Ranges of the page options (FractalOptions3D.Power, and the iterations that the two 2D pages accept: a place
        // opens on the CPU page too).
        const int MinPageIterations = IterationLimits.Min, MaxPageIterations = IterationLimits.MaxCpu, Min3DDegree = 2, Max3DDegree = 10;

        static IEnumerable<GalleryPlace> Places2D() { return BookmarkGallery.Places.Where(p => !p.is3D); }

        [Test]
        public void TheGalleryHasTheFamousPlaces() {
            var ids = BookmarkGallery.Places.Select(p => p.id).ToList();
            foreach (string id in new[] { "seahorse-valley", "elephant-valley", "mini-mandelbrot", "douady-rabbit",
                                          "dendrite", "siegel-disk", "mandelbulb" }) {
                CollectionAssert.Contains(ids, id);
            }
            Assert.IsTrue(BookmarkGallery.Find("mandelbulb").is3D);
            Assert.IsTrue(BookmarkGallery.Find("douady-rabbit").julia);
            Assert.IsFalse(BookmarkGallery.Find("seahorse-valley").julia);
            Assert.IsNull(BookmarkGallery.Find("no-such-place"));
            Assert.IsNull(BookmarkGallery.Find(null));
        }

        [Test]
        public void IdsAndNamesAreUniqueAndPlainText() {
            var places = BookmarkGallery.Places;
            Assert.AreEqual(places.Count, places.Select(p => p.id).Distinct().Count(), "ids");
            Assert.AreEqual(places.Count, places.Select(p => p.name).Distinct().Count(), "names");
            foreach (var p in places) {
                Assert.IsTrue(BookmarkStore.IsValidId(p.id), p.id);
                Assert.AreEqual(p.id.ToLowerInvariant(), p.id, "the id is a file name: lower case");
                Assert.AreEqual(p.name, BookmarkText.Sanitize(p.name), p.id);
                Assert.IsFalse(string.IsNullOrEmpty(p.description), p.id);
                Assert.LessOrEqual(p.description.Length, 90, p.id + ": one short line");
                foreach (char c in p.name) Assert.IsTrue(c >= ' ' && c <= '~', p.id + ": '" + c + "'");
                // The font has every character: the minus sign of a number is not a hyphen (a line can break after that one).
                foreach (char c in p.description) Assert.AreEqual(c, BookmarkText.DisplayChar(c), p.id + ": '" + c + "'");
            }
        }

        [Test]
        public void EachPlaceOpensOnAPageThatCanShowIt() {
            foreach (var p in BookmarkGallery.Places) {
                foreach (int current in new[] { 0, Cpu, Gpu, ThreeD }) {
                    int page = BookmarkGallery.PageFor(p, current);
                    Assert.IsNotNull(BookmarkGallery.StateFor(p, page), p.id + " from page " + current);
                    if (p.is3D) Assert.AreEqual(ThreeD, page, p.id);
                    else Assert.IsTrue(page == Cpu || page == Gpu, p.id);
                }
            }
            var valley = BookmarkGallery.Find("seahorse-valley");
            Assert.AreEqual(Cpu, BookmarkGallery.PageFor(valley, Cpu), "stays on the CPU page");
            Assert.AreEqual(Gpu, BookmarkGallery.PageFor(valley, Gpu), "stays on the GPU page");
            Assert.AreEqual(Gpu, BookmarkGallery.PageFor(valley, ThreeD));
            Assert.AreEqual(Gpu, BookmarkGallery.PageFor(valley, 0));
            Assert.AreEqual(0, BookmarkGallery.PageFor(null, Cpu));
        }

        [Test]
        public void AWindowThatDoesNotFitTheGpuPageOpensOnTheCpuPage() {
            // The GPU page draws centre +- zoom / 2; places wider than GpuMaxHalfSize open on the CPU page.
            var rabbit = BookmarkGallery.Find("douady-rabbit");
            Assert.Greater(rabbit.half, BookmarkGallery.GpuMaxHalfSize);
            Assert.IsFalse(BookmarkGallery.FitsGpu(rabbit));
            foreach (int current in new[] { 0, Cpu, Gpu, ThreeD }) Assert.AreEqual(Cpu, BookmarkGallery.PageFor(rabbit, current));
            Assert.IsNull(BookmarkGallery.StateFor(rabbit, Gpu));
            Assert.IsNull(BookmarkGallery.StateFor(rabbit, ThreeD));
            Assert.IsNull(BookmarkGallery.StateFor(BookmarkGallery.Find("mandelbulb"), Cpu));
            Assert.IsNull(BookmarkGallery.StateFor(null, Cpu));
        }

        [Test]
        public void TheZoomValueOfEachPageGivesTheSameWindow() {
            Assert.AreEqual(0.5, BookmarkGallery.ZoomValue(Cpu, 0.5), "CPU: the zoom value is the half size");
            Assert.AreEqual(1.0, BookmarkGallery.ZoomValue(Gpu, 0.5), "GPU: the zoom value is two times the half size");
            foreach (var p in Places2D().Where(BookmarkGallery.FitsGpu)) {
                var cpu = BookmarkGallery.StateFor(p, Cpu);
                var gpu = BookmarkGallery.StateFor(p, Gpu);
                double? zc = p.julia ? cpu.jz : cpu.mz, zg = p.julia ? gpu.jz : gpu.mz;
                Assert.AreEqual(p.half, zc.Value, 0.0, p.id);
                Assert.AreEqual(2.0 * p.half, zg.Value, 0.0, p.id);
                Assert.AreEqual(BookmarkGallery.CpuColormap, cpu.colormap, p.id);
                Assert.AreEqual(BookmarkGallery.GpuColormap, gpu.colormap, p.id);
            }
        }

        [Test]
        public void TwoDimensionalViewsAreInsideTheRangesOfThePages() {
            foreach (var p in Places2D()) {
                foreach (int page in new[] { Cpu, Gpu }) {
                    var s = BookmarkGallery.StateFor(p, page);
                    if (s == null) continue;
                    string what = p.id + " on page " + page;
                    Assert.AreEqual(page, s.page, what);
                    Assert.AreEqual(p.julia, s.juliaView, what);
                    Assert.AreEqual(BookmarkGallery.Family, s.family, what);
                    Assert.AreEqual(BookmarkGallery.Algorithm, s.algorithm, what);
                    Assert.AreEqual(2, s.degree, what);
                    Assert.That(s.iterations.Value, Is.InRange(MinPageIterations, MaxPageIterations), what);
                    Assert.IsTrue(s.cr.HasValue && s.ci.HasValue, what + ": Julia constant");

                    // The link format does not change one value (nothing is clamped).
                    string hash = ViewLink.Encode(s);
                    Assert.IsTrue(ViewLink.TryDecode(hash, out var back), what);
                    Assert.AreEqual(hash, ViewLink.Encode(back), what);
                    Assert.AreEqual(s.mx, back.mx, what); Assert.AreEqual(s.my, back.my, what); Assert.AreEqual(s.mz, back.mz, what);
                    Assert.AreEqual(s.jx, back.jx, what); Assert.AreEqual(s.jy, back.jy, what); Assert.AreEqual(s.jz, back.jz, what);
                    Assert.AreEqual(s.cr, back.cr, what); Assert.AreEqual(s.ci, back.ci, what);
                    Assert.AreEqual(s.iterations, back.iterations, what);
                    Assert.AreEqual(s.colormap, back.colormap, what);

                    // A Mandelbrot place sets the Mandelbrot window only, a Julia place the Julia window only.
                    if (p.julia) {
                        Assert.IsTrue(s.jx.HasValue && s.jy.HasValue && s.jz.HasValue, what);
                        Assert.IsFalse(s.mx.HasValue || s.my.HasValue || s.mz.HasValue, what);
                    } else {
                        Assert.IsTrue(s.mx.HasValue && s.my.HasValue && s.mz.HasValue, what);
                        Assert.IsFalse(s.jx.HasValue || s.jy.HasValue || s.jz.HasValue, what);
                    }
                    // As a bookmark, the place has a name and a subtitle.
                    Assert.IsTrue(BookmarkStore.TryNormalize(hash, out string normal, out _), what);
                    Assert.AreEqual(hash, normal, what);
                    StringAssert.Contains(p.julia ? "Julia view" : "Mandelbrot view", BookmarkText.Subtitle(s), what);
                }
            }
        }

        [Test]
        public void TheThreeDimensionalViewLooksAtTheFractal() {
            foreach (var p in BookmarkGallery.Places.Where(p => p.is3D)) {
                var s = BookmarkGallery.StateFor(p, ThreeD);
                Assert.IsFalse(string.IsNullOrEmpty(s.type3D), p.id);
                Assert.That(s.degree.Value, Is.InRange(Min3DDegree, Max3DDegree), p.id);
                // The link format keeps the pose (it only makes the quaternion a unit quaternion again).
                Assert.IsTrue(ViewLink.TryDecode(ViewLink.Encode(s), out var back), p.id);
                Assert.AreEqual(s.type3D, back.type3D, p.id);
                Assert.AreEqual(s.degree, back.degree, p.id);
                for (int i = 0; i < 3; i++) Assert.AreEqual(s.position[i], back.position[i], 0f, p.id + ": position " + i);
                for (int i = 0; i < 4; i++) Assert.AreEqual(s.rotation[i], back.rotation[i], 1e-4f, p.id + ": rotation " + i);

                var position = new Vector3(s.position[0], s.position[1], s.position[2]);
                var rotation = new Quaternion(s.rotation[0], s.rotation[1], s.rotation[2], s.rotation[3]);
                float norm = Mathf.Sqrt(Quaternion.Dot(rotation, rotation));
                Assert.AreEqual(1f, norm, 1e-3f, p.id + ": unit quaternion");
                Assert.That(position.magnitude, Is.InRange(1.6f, 5f), p.id + ": outside the fractal, not far away");
                // The camera looks along +Z: the origin must be at the centre of the image, and the image upright.
                Vector3 forward = rotation * Vector3.forward;
                Assert.Greater(Vector3.Dot(forward, (-position).normalized), 0.999f, p.id + ": looks at the origin");
                Vector3 right = rotation * Vector3.right;
                Assert.AreEqual(0f, right.y, 1e-3f, p.id + ": no roll");
                Assert.Greater((rotation * Vector3.up).y, 0f, p.id + ": not upside down");
                // StateFor gives copies: a caller cannot change the gallery.
                s.position[0] = 99f;
                Assert.AreNotEqual(99f, BookmarkGallery.StateFor(p, ThreeD).position[0]);
            }
        }

        // A place is worth a visit when its window has detail: many different escape times.
        [Test]
        public void EveryTwoDimensionalWindowHasDetail() {
            const int n = 48;
            foreach (var p in Places2D()) {
                var counts = new HashSet<int>();
                int inside = 0;
                for (int j = 0; j < n; j++) {
                    for (int i = 0; i < n; i++) {
                        double px = p.x + ((i + 0.5) / n * 2.0 - 1.0) * p.half;
                        double py = p.y + ((j + 0.5) / n * 2.0 - 1.0) * p.half;
                        int k = p.julia ? Escape(px, py, p.cr, p.ci, p.iterations) : Escape(0.0, 0.0, px, py, p.iterations);
                        if (k >= p.iterations) inside++; else counts.Add(k);
                    }
                }
                Assert.GreaterOrEqual(counts.Count, 16, p.id + ": different escape times in the window");
                Assert.Less(inside, n * n * 9 / 10, p.id + ": not only the inside of the set");
            }
        }

        // The Julia constants are the known ones (4 decimals).
        [Test]
        public void TheJuliaConstantsAreTheKnownOnes() {
            AssertSeed("douady-rabbit", -0.1226, 0.7449);
            AssertSeed("dendrite", 0.0, 1.0);
            AssertSeed("siegel-disk", -0.3905, -0.5868);
            AssertSeed("basilica", -1.0, 0.0);
            // The rabbit constant is the centre of the period-3 bulb: 0 comes back to 0 after 3 steps.
            var rabbit = BookmarkGallery.Find("douady-rabbit");
            double zr = 0.0, zi = 0.0;
            for (int k = 0; k < 3; k++) {
                double t = zr * zr - zi * zi + rabbit.cr;
                zi = 2.0 * zr * zi + rabbit.ci;
                zr = t;
            }
            Assert.AreEqual(0.0, zr, 1e-4);
            Assert.AreEqual(0.0, zi, 1e-4);
        }

        static void AssertSeed(string id, double re, double im) {
            var p = BookmarkGallery.Find(id);
            Assert.IsNotNull(p, id);
            Assert.IsTrue(p.julia, id);
            Assert.AreEqual(re, p.cr, 5e-5, id);
            Assert.AreEqual(im, p.ci, 5e-5, id);
        }

        static int Escape(double zr, double zi, double cr, double ci, int max) {
            int k = 0;
            for (; k < max; k++) {
                double r2 = zr * zr, i2 = zi * zi;
                if (r2 + i2 > 4.0) break;
                zi = 2.0 * zr * zi + ci;
                zr = r2 - i2 + cr;
            }
            return k;
        }

        // The thumbnails are files made from the real pages (BookmarkPlayModeTests bakes them).
        [Test]
        public void EveryPlaceHasAThumbnailFile() {
            string folder = Path.Combine(Application.dataPath, "YAFE/UI/Bookmarks/Resources/YAFEBookmarks");
            foreach (var p in BookmarkGallery.Places) {
                string path = Path.Combine(folder, p.id + ".bytes");
                Assert.IsTrue(File.Exists(path), "no thumbnail file for " + p.id + ": " + path);
                byte[] bytes = File.ReadAllBytes(path);
                Assert.IsTrue(BookmarkStore.TryReadImageSize(bytes, out int w, out int h), p.id + ": not a JPG or PNG");
                Assert.AreEqual(w, h, p.id + ": square");
                Assert.That(w, Is.InRange(128, BookmarkStore.MaxThumbPixels), p.id);
                Assert.Less(bytes.Length, 60 * 1024, p.id + ": a thumbnail is small");
                var asset = Resources.Load<TextAsset>("YAFEBookmarks/" + p.id);
                Assert.IsNotNull(asset, p.id + ": not loadable from Resources");
                Assert.AreEqual(bytes.Length, asset.bytes.Length, p.id);
            }
            // No file without a place.
            var files = Directory.GetFiles(folder, "*.bytes").Select(Path.GetFileNameWithoutExtension).ToList();
            CollectionAssert.AreEquivalent(BookmarkGallery.Places.Select(p => p.id).ToList(), files);
        }
    }
}
