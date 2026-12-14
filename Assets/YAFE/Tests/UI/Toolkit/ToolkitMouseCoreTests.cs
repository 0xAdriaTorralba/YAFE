using System;
using NUnit.Framework;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    // [43] task D: the wheel and trackpad zoom of the 2D views in the shell (PointerWheel).
    public class ToolkitMouseCoreTests {

        [Test]
        public void OneNotchOf120PixelsIsX1Point2() {
            Assert.AreEqual(1.0 / 1.2, PointerWheel.Factor(PointerWheel.LogFactorScroll(120)), 1e-6, "scroll down: zoom out");
            Assert.AreEqual(1.2, PointerWheel.Factor(PointerWheel.LogFactorScroll(-120)), 1e-6, "scroll up: zoom in");
            double three = PointerWheel.LogFactorScroll(120) * 3;
            Assert.AreEqual(Math.Pow(1.2, -3), PointerWheel.Factor(three), 1e-6, "three notches add up");
            Assert.AreEqual(1.2, PointerWheel.Factor(PointerWheel.LogFactorNotches(1)), 1e-6, "a Unity notch is the same step");
        }

        [Test]
        public void TrackpadScrollIsProportional() {
            double small = PointerWheel.LogFactorScroll(-12);
            Assert.AreEqual(PointerWheel.LogFactorScroll(-120) / 10, small, 1e-12);
            Assert.Greater(PointerWheel.Factor(small), 1f);
            Assert.Less(PointerWheel.Factor(small), 1.02f);
        }

        [Test]
        public void LinesAndPagesBecomePixels() {
            Assert.AreEqual(120, PointerWheel.ToPixels(3, 1), 1e-9, "Firefox: 3 lines per notch");
            Assert.AreEqual(800, PointerWheel.ToPixels(1, 2), 1e-9);
            Assert.AreEqual(57, PointerWheel.ToPixels(57, 0), 1e-9);
        }

        [Test]
        public void PinchIsSmoothAndLimited() {
            Assert.AreEqual(Math.Exp(0.05), PointerWheel.Factor(PointerWheel.LogFactorPinch(-5)), 1e-6, "pinch out a little: zoom in a little");
            Assert.AreEqual(Math.Exp(-0.05), PointerWheel.Factor(PointerWheel.LogFactorPinch(5)), 1e-6);
            Assert.AreEqual(PointerWheel.LogFactorPinch(-50), PointerWheel.LogFactorPinch(-500), 1e-12, "one event is limited to 50 px");
        }

        [Test]
        public void BadValuesDoNothing() {
            Assert.AreEqual(0.0, PointerWheel.LogFactorScroll(double.NaN));
            Assert.AreEqual(0.0, PointerWheel.LogFactorPinch(double.PositiveInfinity));
            Assert.AreEqual(1f, PointerWheel.Factor(0));
            Assert.AreEqual(10f, PointerWheel.Factor(100), 1e-4, "at most x10 per frame");
            Assert.AreEqual(0.1f, PointerWheel.Factor(-100), 1e-6);
        }
    }
}
