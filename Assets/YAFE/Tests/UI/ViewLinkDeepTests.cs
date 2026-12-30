using System;
using System.Globalization;
using System.Threading;
using NUnit.Framework;
using YAFE.Numerics;
using YAFE.UI;

namespace YAFE.Tests.UI {

    // Links and bookmarks of a deep view (docs/deep-zoom/DESIGN.md, section 8): the centre of the Mandelbrot view
    // of the GPU page keeps all its digits, and a link of before decodes exactly as before. The centre of the
    // Julia view has the same rules (section 15).
    public class ViewLinkDeepTests {

        // The Seahorse point of the deep zoom bar: 45 digits.
        const string X = "-0.776610592599701856564039502552994749328170321";
        const string Y = "0.134608961675028166056737270233057809541187496";

        static DeepNumber D(string text) {
            Assert.IsTrue(DeepNumber.TryParse(text, out DeepNumber d), text);
            return d;
        }

        static double Diff(DeepNumber a, DeepNumber b) { return a.Subtract(b).ToDouble(); }

        static ViewLinkState Deep(double size) {
            return new ViewLinkState {
                page = ViewLinkState.PageGpu2D,
                mx = D(X).ToDouble(), my = D(Y).ToDouble(), mz = size, mxDeep = D(X), myDeep = D(Y),
                jx = 0.1, jy = -0.2, jz = 0.5, cr = -0.8, ci = 0.156,
                family = "Polynomial", algorithm = "Escape Algorithm", colormap = "Colormap 1 (Sin)",
                iterations = 5000, threshold = 4, degree = 2
            };
        }

        [TestCase(1e-10)]
        [TestCase(1e-15)]
        [TestCase(1e-20)]
        [TestCase(1e-30)]
        [TestCase(1e-32)]
        public void DeepCentre_RoundTrips_ToASmallFractionOfTheView(double size) {
            var a = Deep(size);
            string hash = ViewLink.Encode(a);
            Assert.IsTrue(ViewLink.TryDecode(hash, out var b), hash);
            Assert.IsNotNull(b.mxDeep, hash);
            Assert.IsNotNull(b.myDeep, hash);
            // The text has the digits that the size needs: the view moves by 1e-7 of its size or less.
            Assert.LessOrEqual(Math.Abs(Diff(b.mxDeep, D(X))), 1e-7 * size, hash);
            Assert.LessOrEqual(Math.Abs(Diff(b.myDeep, D(Y))), 1e-7 * size, hash);
            Assert.AreEqual(a.mx.Value, b.mx.Value, 5e-16, "the double is the same number, rounded");
            Assert.AreEqual(a.my.Value, b.my.Value, 5e-16);
            Assert.AreEqual(size, b.mz);
            Assert.AreEqual(5000, b.iterations);
            // The second link is the same text: a bookmark does not change when it is read and written again.
            Assert.AreEqual(hash, ViewLink.Encode(b));
        }

        // A part of the centre near zero (a view near an axis) has zeros at the start of its text. The link writes
        // more digits then, so the decoder does not read the text as a double.
        [Test]
        public void SmallPartOfTheCentre_GetsMoreDigits_AndRoundTrips([Values(1e-10, 1e-20, 1e-30, 1e-32)] double size) {
            for (int zeros = 0; zeros <= 38; zeros++) {
                string text = ("0." + new string('0', zeros) + "12345678901234567890123456789012345678901234567890123456").Substring(0, 58);
                foreach (string sign in new[] { "", "-" }) {
                    var a = Deep(size);
                    a.myDeep = D(sign + text);
                    a.my = a.myDeep.ToDouble();
                    string hash = ViewLink.Encode(a);
                    Assert.IsTrue(ViewLink.TryDecode(hash, out var b), hash);
                    Assert.IsNotNull(b.myDeep, "the text has more digits than a double: " + hash);
                    Assert.LessOrEqual(Math.Abs(Diff(b.myDeep, a.myDeep)), 1e-7 * size, hash);
                    Assert.AreEqual(hash, ViewLink.Encode(b), "the second link is the same text");
                }
            }
        }

        // Nines in the digits: the text at the digits of the size rounds up to a power of ten, and the text with
        // more digits does not. The number of digits comes from the number, so the second link is the same text.
        [TestCase("0.00999999999999999946", 1e-12)]
        [TestCase("0.00999999999999999995", 1e-12)]
        [TestCase("-0.0000000000000000000099999999999999999460000000000000", 1e-30)]
        [TestCase("0.099999999999999999499999", 1e-10)]
        [TestCase("0.99999999999999999949", 1e-10)]
        [TestCase("-0.000000999999999999999999999999999999999999", 1e-20)]
        [TestCase("1.99999999999999999999999999999999999999999999", 1e-25)]
        public void PartOfTheCentreWithNines_HasAStableText(string part, double size) {
            var a = Deep(size);
            a.myDeep = D(part);
            a.my = a.myDeep.ToDouble();
            string hash = ViewLink.Encode(a);
            Assert.IsTrue(ViewLink.TryDecode(hash, out var b), hash);
            Assert.IsNotNull(b.myDeep, "the text has more digits than a double: " + hash);
            Assert.LessOrEqual(Math.Abs(Diff(b.myDeep, a.myDeep)), 1e-7 * size, hash);
            Assert.AreEqual(hash, ViewLink.Encode(b), "the second link is the same text");
            Assert.AreEqual(ViewLink.CentreText(b.myDeep, size), ViewLink.CentreText(D(ViewLink.CentreText(b.myDeep, size)), size));
        }

        [Test]
        public void CentreText_HasTheDigitsOfTheSize_AndMoreForASmallValue() {
            // Not small: the digits of the size (width 1e-30: 37).
            int digits = ViewLink.CentreDigits(1e-30);
            Assert.AreEqual(ViewLink.DeepText(D(X), digits), ViewLink.CentreText(D(X), 1e-30));
            Assert.AreEqual("0.75" + new string('0', digits - 2), ViewLink.CentreText(D("0.75"), 1e-30));
            Assert.AreEqual("0." + new string('0', digits), ViewLink.CentreText(DeepNumber.Zero, 1e-30));
            Assert.AreEqual("-2." + new string('0', 18), ViewLink.CentreText(D("-2"), 1e-9));
            // 1.2e-21 at a width of 1e-30: 17 digits at 37 fraction digits, so one digit more.
            string small = ViewLink.CentreText(D("0.0000000000000000000012345678901234567890123"), 1e-30);
            Assert.AreEqual("0.00000000000000000000123456789012345679", small);
            Assert.AreEqual(18, ViewLink.SignificantDigits(small));
            // A value that 37 digits round to zero.
            string tiny = ViewLink.CentreText(D("-0.000000000000000000000000000000000000004"), 1e-30);
            Assert.AreEqual("-0." + new string('0', 38) + "4" + new string('0', 17), tiny);
            Assert.AreEqual(DeepNumber.MaxFractionDigits, tiny.Length - 3);
            // A value that rounds up to the next power of ten: the text of the rounded value is the same text.
            string carry = ViewLink.CentreText(D("0.000999999999999999999999999999"), 1e-10);
            Assert.AreEqual("0.001" + new string('0', 17), carry);
            Assert.AreEqual(carry, ViewLink.CentreText(D(carry), 1e-10));
            Assert.AreEqual(18, ViewLink.SignificantDigits(carry));
        }

        // Below 1e-39 the 56 digits of a number are not more than a double holds: the decoder reads the text as a
        // double. The view moves by less than 1e-50, and the text of the link changes one time at most.
        [Test]
        public void PartOfTheCentreBelow1e39_IsReadAsADouble() {
            foreach (string text in new[] { "0.00000000000000000000000000000000000000000012345678901234",
                                            "-0.00000000000000000000000000000000000000012345678901234567",
                                            "0.00000000000000000000000000000000000000000000000000000007" }) {
                var a = Deep(1e-32);
                a.myDeep = D(text);
                a.my = a.myDeep.ToDouble();
                string hash = ViewLink.Encode(a);
                Assert.IsTrue(ViewLink.TryDecode(hash, out var b), hash);
                Assert.IsNull(b.myDeep, hash);
                Assert.IsNotNull(b.mxDeep, "the other part keeps its digits: " + hash);
                Assert.AreEqual(a.myDeep.ToDouble(), b.my.Value, 1e-50, hash);
                // The page gives the double to the camera as a number with many digits.
                b.myDeep = DeepNumber.FromDouble(b.my.Value);
                string second = ViewLink.Encode(b);
                Assert.IsTrue(ViewLink.TryDecode(second, out var c), second);
                c.myDeep = ReferenceEquals(c.myDeep, null) ? DeepNumber.FromDouble(c.my.Value) : c.myDeep;
                Assert.AreEqual(second, ViewLink.Encode(c), "the third link is the same text as the second");
            }
        }

        [Test]
        public void DeepLink_AtTheSizeOf1e30_HasTheDigitsOfTheBarPoint() {
            string hash = ViewLink.Encode(Deep(1e-30));
            // 37 digits (or 38: the logarithm of the size is not exact) of the 45.
            StringAssert.Contains("mx=-0.7766105925997018565640395025529947493", hash);
            StringAssert.Contains("my=0.134608961675028166056737270233057809", hash);
            StringAssert.Contains("mz=1E-30", hash);
            StringAssert.Contains("t=gpu2d", hash);
            StringAssert.StartsWith("v=1&", hash);
        }

        [Test]
        public void CentreDigits_FollowTheSizeOfTheView() {
            Assert.AreEqual(18, ViewLink.CentreDigits(1.0));
            Assert.AreEqual(18, ViewLink.CentreDigits(1e-9), "not fewer than 18");
            Assert.AreEqual(27, ViewLink.CentreDigits(3e-20));
            Assert.That(ViewLink.CentreDigits(1e-30), Is.InRange(37, 38));
            Assert.AreEqual(DeepNumber.MaxFractionDigits, ViewLink.CentreDigits(1e-60));
            Assert.AreEqual(18, ViewLink.CentreDigits(null));
            Assert.AreEqual(18, ViewLink.CentreDigits(0.0));
            Assert.AreEqual(18, ViewLink.CentreDigits(-1e-30));
            Assert.AreEqual(18, ViewLink.CentreDigits(double.NaN));
            Assert.AreEqual(18, ViewLink.CentreDigits(double.PositiveInfinity));
        }

        [Test]
        public void DeepText_WritesTheZerosAtTheEnd() {
            Assert.AreEqual("-0.750000000000000000", ViewLink.DeepText(D("-0.75"), 18));
            Assert.AreEqual("2.000000000000000000", ViewLink.DeepText(D("2"), 18));
            Assert.AreEqual("0.000000000000000000", ViewLink.DeepText(DeepNumber.Zero, 18));
            Assert.AreEqual("0.1250000000000000000000000", ViewLink.DeepText(D("0.125"), 25));
        }

        [Test]
        public void SignificantDigits_AreTheDigitsWithoutTheZerosAtTheStartAndTheExponent() {
            Assert.AreEqual(3, ViewLink.SignificantDigits("0.00120"));
            Assert.AreEqual(15, ViewLink.SignificantDigits("-0.743643887037151"));
            Assert.AreEqual(13, ViewLink.SignificantDigits("1.234567890123e-9"));
            Assert.AreEqual(13, ViewLink.SignificantDigits("1.234567890123E-19"));
            Assert.AreEqual(18, ViewLink.SignificantDigits("-0.750000000000000000"));
            Assert.AreEqual(1, ViewLink.SignificantDigits("1e-30"));
            Assert.AreEqual(3, ViewLink.SignificantDigits("100"));
            Assert.AreEqual(0, ViewLink.SignificantDigits("0"));
            Assert.AreEqual(0, ViewLink.SignificantDigits("-0.000"));
            Assert.AreEqual(0, ViewLink.SignificantDigits(""));
            Assert.AreEqual(0, ViewLink.SignificantDigits(null));
        }

        // A link of before: the app wrote each double in the round-trip format, 17 significant digits at most.
        [Test]
        public void LinkWithTheDigitsOfADouble_DecodesAsBefore() {
            var random = new Random(20261222);
            var values = new System.Collections.Generic.List<double> {
                -0.743643887037151, 0.13182590420533, -2.0, 2.0, 0.0, 1.0 / 3.0, -Math.PI / 4.0, 5e-324, -1.2345678901234567e-5,
                0.1 + 0.2, -0.77661059259970186, 0.13460896167502817
            };
            for (int i = 0; i < 2000; i++) values.Add((random.NextDouble() - 0.5) * 4.0);
            for (int i = 0; i < 500; i++) values.Add((random.NextDouble() - 0.5) * Math.Pow(10.0, -random.Next(1, 18)));
            foreach (double v in values) {
                string text = v.ToString("R", CultureInfo.InvariantCulture);
                Assert.LessOrEqual(ViewLink.SignificantDigits(text), ViewLink.DoubleDigits, text);
                Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mx=" + text + "&my=" + text + "&mz=1e-12", out var s), text);
                Assert.IsNull(s.mxDeep, text);
                Assert.IsNull(s.myDeep, text);
                Assert.AreEqual(v, s.mx, text);
                Assert.AreEqual(v, s.my, text);
            }
        }

        [Test]
        public void StateWithoutDeepNumbers_EncodesAsBefore() {
            var a = Deep(1.234567890123e-9);
            a.mxDeep = null;
            a.myDeep = null;
            a.mx = -0.743643887037151;
            a.my = 0.13182590420533;
            string hash = ViewLink.Encode(a);
            StringAssert.StartsWith("v=1&t=gpu2d&w=m&mx=-0.743643887037151&my=0.13182590420533&mz=1.234567890123E-09&", hash);
            Assert.IsTrue(ViewLink.TryDecode(hash, out var b));
            Assert.IsNull(b.mxDeep);
            Assert.IsNull(b.myDeep);
            Assert.AreEqual(a.mx, b.mx);
            Assert.AreEqual(a.my, b.my);
            Assert.AreEqual(a.mz, b.mz);
        }

        [Test]
        public void CpuPage_ReadsTheDouble_AndIgnoresTheOtherDigits() {
            string hash = "v=1&t=cpu2d&mx=" + X + "&my=" + Y + "&mz=1e-12";
            Assert.IsTrue(ViewLink.TryDecode(hash, out var s));
            Assert.IsNull(s.mxDeep);
            Assert.IsNull(s.myDeep);
            Assert.AreEqual(D(X).ToDouble(), s.mx.Value, 1e-16);
            Assert.AreEqual(D(Y).ToDouble(), s.my.Value, 1e-16);
            // The Julia view of the CPU page too.
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&jx=" + X + "&jy=" + Y + "&jz=1e-30", out s));
            Assert.IsNull(s.jxDeep);
            Assert.IsNull(s.jyDeep);
            Assert.AreEqual(D(X).ToDouble(), s.jx.Value, 1e-16);
            Assert.AreEqual(D(Y).ToDouble(), s.jy.Value, 1e-16);
            Assert.AreEqual(ViewLink.MinHalfSize, s.jz);
        }

        // ---- the Julia view of the GPU page (docs/deep-zoom/DESIGN.md, section 15) ----

        // The dust point of the bar of the Julia sets: 45 digits.
        const string JX = "-0.527503124528051084621402242574265630187838625";
        const string JY = "0.075912179483787049024250523609901044905564183";

        static ViewLinkState DeepJulia(double size) {
            return new ViewLinkState {
                page = ViewLinkState.PageGpu2D, juliaView = true,
                mx = -0.75, my = 0.1, mz = 0.5,
                jx = D(JX).ToDouble(), jy = D(JY).ToDouble(), jz = size, jxDeep = D(JX), jyDeep = D(JY),
                cr = (double)-0.8f, ci = (double)0.156f,
                family = "Polynomial", algorithm = "Escape Algorithm", colormap = "Colormap 1 (Sin)",
                iterations = 5000, threshold = 4, degree = 2
            };
        }

        [TestCase(1e-10)]
        [TestCase(1e-15)]
        [TestCase(1e-20)]
        [TestCase(1e-30)]
        [TestCase(1e-32)]
        public void DeepCentreOfTheJuliaView_RoundTrips_ToASmallFractionOfTheView(double size) {
            var a = DeepJulia(size);
            string hash = ViewLink.Encode(a);
            Assert.IsTrue(ViewLink.TryDecode(hash, out var b), hash);
            Assert.IsNotNull(b.jxDeep, hash);
            Assert.IsNotNull(b.jyDeep, hash);
            Assert.LessOrEqual(Math.Abs(Diff(b.jxDeep, D(JX))), 1e-7 * size, hash);
            Assert.LessOrEqual(Math.Abs(Diff(b.jyDeep, D(JY))), 1e-7 * size, hash);
            Assert.AreEqual(a.jx.Value, b.jx.Value, 5e-16, "the double is the same number, rounded");
            Assert.AreEqual(a.jy.Value, b.jy.Value, 5e-16);
            Assert.AreEqual(size, b.jz);
            Assert.IsTrue(b.juliaView);
            // The Mandelbrot view of the same link has the doubles of before.
            Assert.IsNull(b.mxDeep, hash);
            Assert.AreEqual(-0.75, b.mx);
            Assert.AreEqual(0.5, b.mz);
            // The seed is a pair of floats: its text gives the same floats.
            Assert.AreEqual(-0.8f, (float)b.cr.Value);
            Assert.AreEqual(0.156f, (float)b.ci.Value);
            // The second link is the same text: a bookmark does not change when it is read and written again.
            Assert.AreEqual(hash, ViewLink.Encode(b));
        }

        [Test]
        public void JuliaViewOfTheGpuPage_ReadsEachPartOfTheCentreOnItsOwn() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jx=" + JX + "&jy=0.0759&jz=1e-20", out var s));
            Assert.IsTrue(s.jxDeep == D(JX));
            Assert.IsNull(s.jyDeep, "0.0759 is a double");
            Assert.AreEqual(0.0759, s.jy);
            Assert.AreEqual(1e-20, s.jz);
            Assert.IsNull(s.mxDeep);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jy=" + JY, out s));
            Assert.IsNull(s.jx);
            Assert.IsNull(s.jxDeep);
            Assert.IsTrue(s.jyDeep == D(JY));
            // Outside the limits or unreadable: not deep, and the double has the limit of before.
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jx=9.000000000000000000000001&jy=0.1234567890123456789abc", out s));
            Assert.AreEqual(ViewLink.MaxCentre, s.jx);
            Assert.IsNull(s.jxDeep);
            Assert.IsNull(s.jy);
            Assert.IsNull(s.jyDeep);
        }

        // A link that the page wrote before the deep zoom of the Julia sets: 17 significant digits at most in jx
        // and jy, and a jz of 1e-13 or more. With a jz of 4e-13 or more it decodes to the same values as before
        // (for a smaller jz see the next test). sameText: the numbers of the link are in the form that the page
        // writes, so the page writes the same text for the view.
        [TestCase("v=1&t=gpu2d&w=j&mx=-0.743644&my=0.131826&mz=0.0035&cr=-0.8&ci=0.156&jx=0&jy=0&jz=1.6&it=800", true)]
        [TestCase("v=1&t=gpu2d&w=j&mx=0.3&my=-0.2&mz=0.01&cr=0.285&ci=0.01&jx=-0.527503124528&jy=0.0759121794838&jz=1E-12&it=300", true)]
        [TestCase("v=1&t=gpu2d&w=m&mx=-0.5&my=0&mz=2&cr=-0.123&ci=0.745&jx=0.25&jy=-1.5&jz=4E-13&it=100", true)]
        [TestCase("v=1&t=gpu2d&w=j&cr=-0.12300000339746475&ci=0.74500000476837158&jx=-0.52750312452805108&jy=0.075912179483787049&jz=5E-13", false)]
        public void LinkOfBefore_WithAJuliaView_DecodesAsBefore(string hash, bool sameText) {
            Assert.IsTrue(ViewLink.TryDecode(hash, out var s), hash);
            Assert.IsNull(s.jxDeep, "17 digits or fewer: a double");
            Assert.IsNull(s.jyDeep);
            Assert.IsNull(s.mxDeep);
            var parts = new System.Collections.Generic.Dictionary<string, string>();
            foreach (string pair in hash.Split('&')) parts[pair.Split('=')[0]] = pair.Split('=')[1];
            foreach (var value in new[] { ("jx", s.jx), ("jy", s.jy), ("jz", s.jz), ("cr", s.cr), ("ci", s.ci), ("mz", s.mz) }) {
                if (!parts.ContainsKey(value.Item1)) continue;
                Assert.AreEqual(double.Parse(parts[value.Item1], CultureInfo.InvariantCulture), value.Item2, value.Item1);
            }
            string again = ViewLink.Encode(s);
            if (sameText) Assert.AreEqual(hash, again, "the page writes the same text for the same view");
            Assert.IsTrue(ViewLink.TryDecode(again, out var b), again);
            Assert.IsNull(b.jxDeep);
            Assert.AreEqual(s.jx, b.jx);
            Assert.AreEqual(s.jy, b.jy);
            Assert.AreEqual(s.jz, b.jz);
        }

        // The one difference for a link of before: the Julia view of the GPU page went to a width of 1e-13, and
        // the decoder made a jz below 4e-13 (the limit of the CPU page) into 4e-13. Now such a link opens the
        // view that it was made from. The decoder did the same for mz until the deep zoom of the Mandelbrot set.
        [Test]
        public void LinkOfBefore_WithAJuliaViewBelowTheLimitOfTheCpuPage_OpensItsOwnSize() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&w=j&cr=-0.8&ci=0.156&jx=0.25&jy=-0.5&jz=2.5E-13", out var s));
            Assert.AreEqual(2.5e-13, s.jz);
            Assert.IsNull(s.jxDeep);
            Assert.AreEqual(0.25, s.jx);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jz=1E-13", out s));
            Assert.AreEqual(1e-13, s.jz);
        }

        [Test]
        public void SizeLimits_OfTheJuliaViewOfTheGpuPage_GoToTheDepthOfThePerturbationPath() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jz=1e-30", out var s));
            Assert.AreEqual(1e-30, s.jz);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jz=1e-40", out s));
            Assert.AreEqual(ViewLink.MinGpuZoom, s.jz);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&jz=50", out s));
            Assert.AreEqual(ViewLink.MaxZoom, s.jz);
            // The CPU page has the limit of before.
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&jz=1e-30", out s));
            Assert.AreEqual(ViewLink.MinHalfSize, s.jz);
        }

        [Test]
        public void GpuPage_ReadsEachPartOfTheCentreOnItsOwn() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mx=" + X + "&my=0.1346&mz=1e-20", out var s));
            Assert.IsNotNull(s.mxDeep);
            Assert.IsTrue(s.mxDeep == D(X));
            Assert.IsNull(s.myDeep, "0.1346 is a double");
            Assert.AreEqual(0.1346, s.my);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&my=" + Y, out s));
            Assert.IsNull(s.mx);
            Assert.IsNull(s.mxDeep);
            Assert.IsTrue(s.myDeep == D(Y));
        }

        [Test]
        public void GpuPage_ReadsOtherFormsOfADeepNumber() {
            // With an exponent, and with spaces around it (a link that a person typed).
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mx=-7.76610592599701856564039502552994749328170321e-1", out var s));
            Assert.IsNotNull(s.mxDeep);
            Assert.AreEqual(0.0, Diff(s.mxDeep, D(X)), 1e-44);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mx=%20" + X + "+", out s));
            Assert.IsNotNull(s.mxDeep);
            Assert.IsTrue(s.mxDeep == D(X));
        }

        [Test]
        public void DeepCentre_OutsideTheLimitsOrUnreadable_IsNotDeep() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mx=9.000000000000000000000001&my=-2.000000000000000000000001", out var s));
            Assert.AreEqual(ViewLink.MaxCentre, s.mx);
            Assert.IsNull(s.mxDeep);
            Assert.AreEqual(-ViewLink.MaxCentre, s.my);
            Assert.IsNull(s.myDeep);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mx=0.1234567890123456789abc&my=1.2.3456789012345678901&it=300", out s));
            Assert.IsNull(s.mx);
            Assert.IsNull(s.mxDeep);
            Assert.IsNull(s.my);
            Assert.IsNull(s.myDeep);
            Assert.AreEqual(300, s.iterations);
        }

        [Test]
        public void SizeLimits_OfTheGpuPage_GoToTheDepthOfThePerturbationPath() {
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mz=1e-30", out var s));
            Assert.AreEqual(1e-30, s.mz);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mz=1e-40", out s));
            Assert.AreEqual(ViewLink.MinGpuZoom, s.mz);
            Assert.AreEqual(1e-32, ViewLink.MinGpuZoom);
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=gpu2d&mz=50", out s));
            Assert.AreEqual(ViewLink.MaxZoom, s.mz);
            // The CPU page has the limit of before.
            Assert.IsTrue(ViewLink.TryDecode("v=1&t=cpu2d&mz=1e-30", out s));
            Assert.AreEqual(ViewLink.MinHalfSize, s.mz);
        }

        [Test]
        public void DeepLink_IgnoresTheCurrentCulture() {
            var saved = Thread.CurrentThread.CurrentCulture;
            try {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("es-ES");
                string hash = ViewLink.Encode(Deep(1e-30));
                StringAssert.Contains("mx=-0.7766105925997018565640395025529947493", hash);
                Assert.IsTrue(ViewLink.TryDecode(hash, out var b));
                Assert.LessOrEqual(Math.Abs(Diff(b.mxDeep, D(X))), 1e-37);
            } finally {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // A bookmark keeps the link text of its view. The store reads and writes each one again (TryNormalize).
        [Test]
        public void Bookmark_OfADeepView_KeepsItsDigits() {
            string hash = ViewLink.Encode(Deep(1e-30));
            Assert.IsTrue(BookmarkStore.TryNormalize(hash, out string normal, out ViewLinkState state));
            Assert.AreEqual(hash, normal);
            Assert.IsNotNull(state.mxDeep);

            var store = new BookmarkStore();
            Bookmark b = store.Add("Deep place", hash, "", 1798000000);
            Assert.IsNotNull(b);
            Assert.AreEqual(hash, b.hash);
            ViewLinkState read = BookmarkStore.StateOf(b);
            Assert.IsNotNull(read);
            Assert.LessOrEqual(Math.Abs(Diff(read.mxDeep, D(X))), 1e-37);
            Assert.LessOrEqual(Math.Abs(Diff(read.myDeep, D(Y))), 1e-37);
            Assert.AreEqual(1e-30, read.mz);
        }

        // A bookmark of before: its text does not change.
        [Test]
        public void Bookmark_OfBefore_IsTheSameText() {
            string hash = "v=1&t=gpu2d&w=m&mx=-0.743643887037151&my=0.13182590420533&mz=1.234567890123E-09&cr=-0.8&ci=0.156"
                          + "&jx=0.1&jy=-0.2&jz=0.5&fam=Polynomial&alg=Escape%20Algorithm&cm=Gradient&th=4&it=500&deg=2";
            Assert.IsTrue(BookmarkStore.TryNormalize(hash, out string normal, out ViewLinkState state));
            Assert.AreEqual(hash, normal);
            Assert.IsNull(state.mxDeep);
            Assert.IsNull(state.myDeep);
        }
    }
}
