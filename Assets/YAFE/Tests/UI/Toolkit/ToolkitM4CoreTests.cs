using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    // Milestone 4 of the UI Toolkit shell ([43] phase 2b): the haptics wrapper, the edge of the zoom limit, the probe of
    // the shell pointer and the current place of the gallery.
    public class ToolkitM4CoreTests {

        [SetUp]
        public void SetUp() { ShellHaptics.Reset(); ShellHaptics.Sink = null; ShellPointer.Probe = null; }

        [TearDown]
        public void TearDown() { ShellHaptics.Reset(); ShellHaptics.Sink = null; ShellPointer.Probe = null; }

        // ---- haptics ----

        [Test]
        public void HapticsCountEveryKind() {
            ShellHaptics.Selection();
            ShellHaptics.Selection();
            ShellHaptics.ImpactLight();
            ShellHaptics.Success();
            Assert.AreEqual(2, ShellHaptics.Count(HapticKind.Selection));
            Assert.AreEqual(1, ShellHaptics.Count(HapticKind.ImpactLight));
            Assert.AreEqual(0, ShellHaptics.Count(HapticKind.ImpactMedium));
            Assert.AreEqual(1, ShellHaptics.Count(HapticKind.Success));
            Assert.AreEqual(4, ShellHaptics.Total);
            ShellHaptics.Reset();
            Assert.AreEqual(0, ShellHaptics.Total);
        }

        [Test]
        public void HapticsGoToTheSinkWhenSet() {
            var heard = new List<HapticKind>();
            ShellHaptics.Sink = heard.Add;
            ShellHaptics.ImpactMedium();
            ShellHaptics.Success();
            CollectionAssert.AreEqual(new[] { HapticKind.ImpactMedium, HapticKind.Success }, heard);
            Assert.AreEqual(2, ShellHaptics.Total, "the sink does not stop the count");
        }

        [Test]
        public void HapticsDoNothingOffIos() {
            // The editor is not iOS: the platform call is a no-op and reaches no native generator.
            int before = YAFE.Platform.Haptics.NativeCallCount;
            ShellHaptics.Selection();
            ShellHaptics.ImpactLight();
            Assert.AreEqual(before, YAFE.Platform.Haptics.NativeCallCount);
            Assert.IsFalse(YAFE.Platform.Haptics.IsSupported);
        }

        [Test]
        public void LimitEdgeRisesOncePerReach() {
            var e = new LimitEdge();
            Assert.IsFalse(e.Rises(false));
            Assert.IsTrue(e.Rises(true), "the zoom reaches the limit");
            Assert.IsFalse(e.Rises(true), "it stays there: no second feedback");
            Assert.IsFalse(e.Rises(true));
            Assert.IsFalse(e.Rises(false), "back inside the limits");
            Assert.IsTrue(e.Rises(true), "a new reach");
        }

        // ---- pointer probe ----

        [Test]
        public void PointerProbeIsFalseWithoutTheShell() {
            Assert.IsFalse(ShellPointer.IsOver(new Vector2(10f, 10f)));
            ShellPointer.Probe = p => p.x < 100f;
            Assert.IsTrue(ShellPointer.IsOver(new Vector2(10f, 10f)));
            Assert.IsFalse(ShellPointer.IsOver(new Vector2(200f, 10f)));
            ShellPointer.Probe = p => { throw new System.InvalidOperationException("no panel"); };
            Assert.IsFalse(ShellPointer.IsOver(new Vector2(10f, 10f)), "a failing probe means: not over the shell");
        }

        // ---- current place ----

        static readonly PlaceWindow[] Places = {
            new PlaceWindow { id = "valley", x = -0.7453, y = 0.1127, half = 0.0325 },
            new PlaceWindow { id = "spiral", x = -0.7436439, y = 0.1318259, half = 0.0015 },
            new PlaceWindow { id = "rabbit", julia = true, x = 0.0, y = 0.0, half = 1.5, cr = -0.122561, ci = 0.744862 },
            new PlaceWindow { id = "bulb", is3D = true, half = 1.0 },
        };

        static ViewWindow2D V(double x, double y, double half) { return new ViewWindow2D { shown = true, x = x, y = y, half = half }; }
        static readonly ViewWindow2D None = new ViewWindow2D();

        [Test]
        public void CurrentPlaceIsThePlaceWhoseWindowHoldsTheView() {
            Assert.AreEqual(0, CurrentPlace.Find(Places, V(-0.7453, 0.1127, 0.0325), None, double.NaN, double.NaN), "the place itself");
            Assert.AreEqual(0, CurrentPlace.Find(Places, V(-0.74, 0.12, 0.01), None, double.NaN, double.NaN), "a bit closer, inside the valley");
            Assert.AreEqual(-1, CurrentPlace.Find(Places, V(-0.5, 0.0, 1.5), None, double.NaN, double.NaN), "the whole set is not the valley");
            Assert.AreEqual(-1, CurrentPlace.Find(Places, V(-0.7453, 0.1127, 0.001), None, double.NaN, double.NaN), "far deeper than the valley");
        }

        [Test]
        public void TheSmallestMatchingPlaceWins() {
            Assert.AreEqual(1, CurrentPlace.Find(Places, V(-0.7436439, 0.1318259, 0.0015), None, double.NaN, double.NaN), "the spiral, not the valley");
            // At the zoom of the valley the spiral does not match (the view is 20 times larger than the spiral).
            Assert.AreEqual(0, CurrentPlace.Find(Places, V(-0.7440, 0.1300, 0.0300), None, double.NaN, double.NaN));
        }

        [Test]
        public void JuliaPlacesNeedTheirConstant() {
            Assert.AreEqual(2, CurrentPlace.Find(Places, None, V(0.0, 0.0, 1.5), -0.122561, 0.744862));
            Assert.AreEqual(2, CurrentPlace.Find(Places, None, V(0.1, 0.0, 1.0), -0.1222, 0.7451), "inside the tolerance of c");
            Assert.AreEqual(-1, CurrentPlace.Find(Places, None, V(0.0, 0.0, 1.5), -0.8, 0.156), "another constant");
            Assert.AreEqual(-1, CurrentPlace.Find(Places, V(0.0, 0.0, 1.5), None, -0.122561, 0.744862), "a Mandelbrot view is not a Julia place");
        }

        [Test]
        public void ThreeDPlacesAndEmptyInputsNeverMatch() {
            Assert.AreEqual(-1, CurrentPlace.Find(Places, V(0.0, 0.0, 1.0), V(0.0, 0.0, 1.0), 0.0, 0.0));
            Assert.AreEqual(-1, CurrentPlace.Find(null, V(0.0, 0.0, 1.0), None, 0.0, 0.0));
            Assert.AreEqual(-1, CurrentPlace.Find(Places, None, None, double.NaN, double.NaN));
        }
    }
}
