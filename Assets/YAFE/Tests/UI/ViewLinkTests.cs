using System.Globalization;
using System.Threading;
using NUnit.Framework;
using YAFE.UI;

namespace YAFE.Tests.UI {
    public class ViewLinkTests {

        static ViewLinkState Cpu() {
            return new ViewLinkState {
                page = ViewLinkState.PageCpu2D, juliaView = true,
                mx = -0.743643887037151, my = 0.13182590420533, mz = 1.234567890123e-9,
                jx = 0.1, jy = -0.2, jz = 0.5, cr = -0.8, ci = 0.156,
                family = "Polynomial", algorithm = "Escape Algorithm", colormap = "Colormap 1 (Sin)",
                iterations = 500, threshold = 4, degree = 3
            };
        }

        [Test]
        public void TwoDimensionalStateRoundTripsExactly() {
            var a = Cpu();
            string hash = ViewLink.Encode(a);
            Assert.IsTrue(ViewLink.TryDecode(hash, out var b), hash);
            Assert.AreEqual(a.page, b.page);
            Assert.AreEqual(a.juliaView, b.juliaView);
            Assert.AreEqual(a.mx, b.mx);
            Assert.AreEqual(a.my, b.my);
            Assert.AreEqual(a.mz, b.mz);
            Assert.AreEqual(a.jx, b.jx);
            Assert.AreEqual(a.jy, b.jy);
            Assert.AreEqual(a.jz, b.jz);
            Assert.AreEqual(a.cr, b.cr);
            Assert.AreEqual(a.ci, b.ci);
            Assert.AreEqual(a.family, b.family);
            Assert.AreEqual(a.algorithm, b.algorithm);
            Assert.AreEqual(a.colormap, b.colormap);
            Assert.AreEqual(a.iterations, b.iterations);
            Assert.AreEqual(a.threshold, b.threshold);
            Assert.AreEqual(a.degree, b.degree);
            Assert.AreEqual(hash, ViewLink.Encode(b));
        }

        [Test]
        public void GpuPageUsesItsOwnCode() {
            var a = Cpu();
            a.page = ViewLinkState.PageGpu2D;
            string hash = ViewLink.Encode(a);
            StringAssert.Contains("t=gpu2d", hash);
            Assert.IsTrue(ViewLink.TryDecode("#" + hash, out var b));
            Assert.AreEqual(ViewLinkState.PageGpu2D, b.page);
        }

        [Test]
        public void ThreeDimensionalStateRoundTrips() {
            var a = new ViewLinkState {
                page = ViewLinkState.PageGpu3D, type3D = "Mandelbulb", iterations = 12, degree = 8,
                position = new[] { 0.5f, -1.25f, -3f }, rotation = new[] { 0f, 0.38268343f, 0f, 0.9238795f }
            };
            Assert.IsTrue(ViewLink.TryDecode(ViewLink.Encode(a), out var b));
            Assert.AreEqual(ViewLinkState.PageGpu3D, b.page);
            Assert.AreEqual("Mandelbulb", b.type3D);
            Assert.AreEqual(12, b.iterations);
            Assert.AreEqual(8, b.degree);
            CollectionAssert.AreEqual(a.position, b.position);
            for (int i = 0; i < 4; i++) Assert.AreEqual(a.rotation[i], b.rotation[i], 1e-6f);
        }

        [Test]
        public void TextWithSpacesAndSymbolsIsEscaped() {
            var a = Cpu();
            a.colormap = "Orbit trap & cross (x+y)";
            string hash = ViewLink.Encode(a);
            StringAssert.DoesNotContain(" ", hash);
            Assert.IsTrue(ViewLink.TryDecode(hash, out var b));
            Assert.AreEqual(a.colormap, b.colormap);
        }

        [Test]
        public void PlusInAHandTypedLinkIsASpace() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&cm=Colormap+1+(Sin)", out var s));
            Assert.AreEqual("Colormap 1 (Sin)", s.colormap);
        }

        [Test]
        public void EncodingIgnoresTheCurrentCulture() {
            var saved = Thread.CurrentThread.CurrentCulture;
            try {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("es-ES");
                string hash = ViewLink.Encode(Cpu());
                StringAssert.Contains("mx=-0.743643887037151", hash);
                Assert.IsTrue(ViewLink.TryDecode(hash, out var b));
                Assert.AreEqual(-0.743643887037151, b.mx);
            } finally {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("#")]
        [TestCase("t=cpu2d&mx=0")]            // no version
        [TestCase("v=2&t=cpu2d&mx=0")]        // other version
        [TestCase("v=1&t=moon&mx=0")]         // unknown page
        [TestCase("v=1")]                     // no page
        [TestCase("v=1&t=welcome")]
        public void RejectsLinksThatAreNotViews(string hash) {
            Assert.IsFalse(ViewLink.TryDecode(hash, out var s));
            Assert.IsNull(s);
        }

        [Test]
        public void ClampsValuesOutsideTheRanges() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&mx=9&my=-9&mz=0&jz=50&cr=-100&it=5&th=1000&deg=99", out var s));
            Assert.AreEqual(ViewLink.MaxCentre, s.mx);
            Assert.AreEqual(-ViewLink.MaxCentre, s.my);
            Assert.AreEqual(ViewLink.MinHalfSize, s.mz);
            Assert.AreEqual(ViewLink.MaxHalfSize, s.jz);
            Assert.AreEqual(-ViewLink.MaxSeed, s.cr);
            Assert.AreEqual(ViewLink.MinIterations, s.iterations);
            Assert.AreEqual(ViewLink.MaxThreshold, s.threshold);
            Assert.AreEqual(ViewLink.MaxDegree, s.degree);
        }

        [Test]
        public void DropsUnreadableValuesAndKeepsTheRest() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&mx=abc&my=NaN&mz=Infinity&it=200&cm=&x=1&&=&pos=1,2", out var s));
            Assert.IsNull(s.mx);
            Assert.IsNull(s.my);
            Assert.IsNull(s.mz);
            Assert.IsNull(s.colormap);
            Assert.AreEqual(200, s.iterations);
        }

        [Test]
        public void DropsBadCameraValues() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu3d&pos=1,2&rot=0,0,0,0", out var s));
            Assert.IsNull(s.position);
            Assert.IsNull(s.rotation);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu3d&pos=500,0,-1&rot=0,0,0,2", out s));
            CollectionAssert.AreEqual(new[] { ViewLink.MaxCameraDistance, 0f, -1f }, s.position);
            CollectionAssert.AreEqual(new[] { 0f, 0f, 0f, 1f }, s.rotation);
        }

        [Test]
        public void LongTextIsCut() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&cm=" + new string('a', 500), out var s));
            Assert.AreEqual(ViewLink.MaxTextLength, s.colormap.Length);
        }

        [Test]
        public void MissingValuesStayNull() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&it=300", out var s));
            Assert.IsNull(s.mx);
            Assert.IsNull(s.cr);
            Assert.IsNull(s.colormap);
            Assert.AreEqual(300, s.iterations);
            Assert.IsFalse(s.juliaView);
        }

        [Test]
        public void LinkUrlUsesThePublicSite() {
            Assert.AreEqual(ViewLinkBridge.PublicUrl, ViewLinkBridge.LinkUrl(""));
            Assert.AreEqual(ViewLinkBridge.PublicUrl + "#v=1&t=cpu2d", ViewLinkBridge.LinkUrl("v=1&t=cpu2d"));
        }
    }
}
