using System.Globalization;
using System.Linq;
using NUnit.Framework;
using YAFE.UI;

namespace YAFE.Tests.UI {

    /// The option models of the pages (Parameters, FractalOptions) and the precision of the CPU views.
    public class FractalOptionsTests {

        // ---- ChoiceParameter ----

        [Test]
        public void Choice_AnnouncesOnlyANewChoice() {
            var p = new ChoiceParameter("A", "B", "C");
            int changes = 0;
            p.Changed += () => changes++;
            p.Select(0);
            Assert.AreEqual(0, changes, "the same choice");
            p.Select(2);
            Assert.AreEqual("C", p.Selected);
            Assert.IsTrue(p.Select("B"));
            Assert.AreEqual(1, p.Index);
            Assert.AreEqual(2, changes);
        }

        [Test]
        public void Choice_KeepsItsValueForAnUnknownName_AndLimitsTheIndex() {
            var p = new ChoiceParameter("A", "B", "C");
            p.Select(1);
            Assert.IsFalse(p.Select("D"));
            Assert.IsFalse(p.Select(""));
            Assert.AreEqual("B", p.Selected);
            p.Select(7);
            Assert.AreEqual("C", p.Selected);
            p.Select(-1);
            Assert.AreEqual("A", p.Selected);
        }

        [Test]
        public void Choice_NewNamesComeWithoutAChange() {
            var p = new ChoiceParameter();
            Assert.IsNull(p.Selected, "an empty list has no choice");
            int changes = 0;
            p.Changed += () => changes++;
            p.SetNames(new[] { "A", "B" }, "B");
            Assert.AreEqual("B", p.Selected);
            p.SetNames(new[] { "B", "C" }, "B");
            Assert.AreEqual(0, p.Index, "found again by its name");
            p.SetNames(new[] { "C", "D" }, "B");
            Assert.AreEqual("C", p.Selected, "the first name when the old one is gone");
            p.SelectSilently("D");
            Assert.AreEqual("D", p.Selected);
            Assert.AreEqual(0, changes);
            p.Announce();
            Assert.AreEqual(1, changes);
        }

        [Test]
        public void Choice_CanTakeItsOwnNamesAgain() {
            var p = new ChoiceParameter("A", "B");
            p.SetNames(p.Names.Concat(new[] { "C" }), "C");
            CollectionAssert.AreEqual(new[] { "A", "B", "C" }, p.Names);
            Assert.AreEqual("C", p.Selected);
        }

        // ---- NumberParameter ----

        [Test]
        public void Number_StaysInItsRange_AndAnnouncesOnlyANewValue() {
            var p = new NumberParameter(10, 1000, 100);
            int changes = 0, last = 0;
            p.Changed += v => { changes++; last = v; };
            Assert.IsFalse(p.Set(100));
            Assert.IsTrue(p.Set(5000));
            Assert.AreEqual(1000, p.Value);
            Assert.IsFalse(p.Set(2000), "already at the limit");
            Assert.IsTrue(p.Set(-3));
            Assert.AreEqual(10, last);
            Assert.AreEqual(2, changes);
        }

        [Test]
        public void Pages_HaveTheirIterationRange() {
            var cpu = new CpuOptions();
            var gpu = new GpuOptions();
            Assert.AreEqual(10, cpu.Iterations.Min);
            Assert.AreEqual(1000, cpu.Iterations.Max, "the CPU page keeps its range");
            Assert.AreEqual(100, cpu.Iterations.Value);
            Assert.AreEqual(10, gpu.Iterations.Min);
            Assert.AreEqual(10000, gpu.Iterations.Max, "a deep view needs more iterations");
            Assert.AreEqual(100, gpu.Iterations.Value, "the start value does not change");
            // A link can carry every value of the two pages, and a page limits a larger value of a link.
            Assert.AreEqual(ViewLink.MinIterations, IterationLimits.Min);
            Assert.GreaterOrEqual(ViewLink.MaxIterations, IterationLimits.MaxGpu);
            Assert.IsTrue(cpu.Iterations.Set(5000));
            Assert.AreEqual(1000, cpu.Iterations.Value);
            Assert.IsTrue(gpu.Iterations.Set(5000));
            Assert.AreEqual(5000, gpu.Iterations.Value);
            // The other ranges are those of before.
            Assert.AreEqual(3000, cpu.Detail.Min);
            Assert.AreEqual(10000, cpu.Detail.Max);
            Assert.AreEqual(10, gpu.Detail.Min);
            Assert.AreEqual(1000, gpu.Detail.Max);
            Assert.AreEqual(100, gpu.Detail.Value);
        }

        [Test]
        public void Number_ANewRangeLimitsTheValueWithoutAChange() {
            var p = new NumberParameter(2, 5, 2);
            int changes = 0;
            p.Changed += v => changes++;
            p.SetRange(3, 8, 2);
            Assert.AreEqual(3, p.Value);
            Assert.AreEqual(3, p.Min);
            Assert.AreEqual(8, p.Max);
            Assert.AreEqual(0, changes);
        }

        [Test]
        public void Number_ReleaseIsApartFromTheChange() {
            var p = new NumberParameter(0, 10, 1);
            int releases = 0;
            p.Released += () => releases++;
            p.Set(4);
            Assert.AreEqual(0, releases);
            p.Release();
            Assert.AreEqual(1, releases);
        }

        // ---- SwitchParameter ----

        [Test]
        public void Switch_ThatIsNotAvailableKeepsItsValue() {
            var p = new SwitchParameter(true);
            int changes = 0;
            p.Changed += v => changes++;
            p.Reset(false, false);
            p.Set(true);
            Assert.IsFalse(p.On);
            Assert.AreEqual(0, changes);
            p.Reset(false, true);
            p.Set(false);
            Assert.AreEqual(0, changes, "the same value");
            p.Set(true);
            Assert.IsTrue(p.On);
            Assert.AreEqual(1, changes);
        }

        // ---- the window of a CPU view ----

        [Test]
        public void CpuWindow_RoundsToFourteenDecimals() {
            Assert.AreEqual(0.1, CpuViewWindow.Round(0.1));
            Assert.AreEqual(-0.12345678901235, CpuViewWindow.Round(-0.123456789012346));
            Assert.AreEqual(4e-13, CpuViewWindow.Round(4e-13), 1e-20, "the smallest window stays");
            foreach (double v in new[] { -0.743643887037151, 1.0 / 3.0, 2.0, -2.0, 5e-15 }) {
                double once = CpuViewWindow.Round(v);
                Assert.AreEqual(once, CpuViewWindow.Round(once), "a rounded value stays the same");
            }
        }

        [Test]
        public void CpuWindow_DoesNotDependOnTheLanguageOfTheDevice() {
            var culture = CultureInfo.CurrentCulture;
            try {
                CultureInfo.CurrentCulture = new CultureInfo("es-ES");
                Assert.AreEqual(-0.75, CpuViewWindow.Round(-0.75));
            } finally {
                CultureInfo.CurrentCulture = culture;
            }
        }

        [Test]
        public void CpuWindow_Limits() {
            Assert.AreEqual(2.0, CpuViewWindow.ClampHalfSize(3.0));
            Assert.AreEqual(4e-13, CpuViewWindow.ClampHalfSize(0.0));
            Assert.AreEqual(-2.0, CpuViewWindow.ClampCentre(-7.0));
            Assert.AreEqual(0.5, CpuViewWindow.ClampCentre(0.5));
        }
    }
}
