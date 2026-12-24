using NUnit.Framework;
using UnityEngine;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    // The pure logic of the UI Toolkit shell ([43] phase 2b): the address values, the size classes, the sheet detents, the
    // view cells, inertia and press-and-hold.
    public class ToolkitCoreTests {

        // ---- address values (ToolkitSwitch: the insets of the shell) ----

        [Test]
        public void QueryWinsOverHash() {
            Assert.IsTrue(ToolkitSwitch.TryGetValue("http://h/?ui=tk#ui=ugui", "ui", out string v));
            Assert.AreEqual("tk", v);
            Assert.IsTrue(ToolkitSwitch.TryGetValue("http://h/#a=1&ui=ugui", "ui", out v));
            Assert.AreEqual("ugui", v);
            Assert.IsTrue(ToolkitSwitch.TryGetValue("http://h/?x=1#ui=tk", "ui", out v), "a query without the key falls back to the hash");
            Assert.AreEqual("tk", v);
            Assert.IsFalse(ToolkitSwitch.TryGetValue("http://h/?uix=tk", "ui", out v));
            Assert.IsTrue(ToolkitSwitch.TryGetValue("http://h/?ui", "ui", out v));
            Assert.AreEqual("", v);
        }

        [Test]
        public void InsetsParse() {
            Assert.IsTrue(ToolkitSwitch.TryGetInsets("http://h/?ui=tk&tkinsets=59,34,0,0", out float t, out float b, out float l, out float r));
            Assert.AreEqual(59f, t); Assert.AreEqual(34f, b); Assert.AreEqual(0f, l); Assert.AreEqual(0f, r);
            Assert.IsTrue(ToolkitSwitch.TryGetInsets("http://h/?tkinsets=0%2C21%2C59%2C59", out t, out b, out l, out r), "encoded commas");
            Assert.AreEqual(21f, b); Assert.AreEqual(59f, l);
            Assert.IsFalse(ToolkitSwitch.TryGetInsets("http://h/?tkinsets=1,2,3", out t, out b, out l, out r));
            Assert.IsFalse(ToolkitSwitch.TryGetInsets("http://h/?tkinsets=1,2,3,x", out t, out b, out l, out r));
            Assert.IsFalse(ToolkitSwitch.TryGetInsets("http://h/?tkinsets=-1,2,3,4", out t, out b, out l, out r));
            Assert.IsFalse(ToolkitSwitch.TryGetInsets("http://h/", out t, out b, out l, out r));
        }

        // ---- size classes (the mockup devices) ----

        [TestCase(375f, 667f, SizeClass.Compact)]          // iPhone SE
        [TestCase(393f, 852f, SizeClass.Compact)]          // iPhone 15
        [TestCase(440f, 956f, SizeClass.Compact)]          // iPhone 15 Pro Max
        [TestCase(507f, 1376f, SizeClass.Compact)]         // iPad 13" Split View 1/2
        [TestCase(852f, 393f, SizeClass.CompactHeight)]    // iPhone 15 landscape
        [TestCase(956f, 440f, SizeClass.CompactHeight)]
        [TestCase(834f, 1194f, SizeClass.Regular)]         // iPad 11" portrait
        [TestCase(1194f, 834f, SizeClass.Regular)]         // iPad 11" landscape
        [TestCase(1032f, 1376f, SizeClass.Regular)]        // iPad 13"
        [TestCase(1280f, 800f, SizeClass.Regular)]
        [TestCase(1920f, 1080f, SizeClass.Regular)]
        public void ClassifiesTheMockupDevices(float w, float h, SizeClass expected) {
            Assert.AreEqual(expected, ShellLayout.Classify(w, h));
        }

        [Test]
        public void PushAndWidths() {
            Assert.IsFalse(ShellLayout.Pushes(1099f));
            Assert.IsTrue(ShellLayout.Pushes(1100f));
            Assert.AreEqual(320f, ShellLayout.InspectorWidth(true));
            Assert.AreEqual(340f, ShellLayout.InspectorWidth(false));
            Assert.AreEqual(44f, ShellLayout.MinTarget(true));
            Assert.AreEqual(17f, ShellLayout.Type(true).body);
            Assert.AreEqual(15f, ShellLayout.Type(false).body);
            Assert.AreEqual(22f, ShellLayout.Type(true).title);
            Assert.AreEqual(20f, ShellLayout.Type(false).title);
        }

        [Test]
        public void ViewModesPerClass() {
            Assert.AreEqual(ViewMode.Both, ShellLayout.DefaultMode(SizeClass.Regular));
            Assert.AreEqual(ViewMode.Mandelbrot, ShellLayout.DefaultMode(SizeClass.Compact));
            Assert.AreEqual(ViewMode.Mandelbrot, ShellLayout.ForClass(ViewMode.Both, SizeClass.CompactHeight));
            Assert.AreEqual(ViewMode.Julia, ShellLayout.ForClass(ViewMode.Julia, SizeClass.Compact));
            Assert.AreEqual(ViewMode.Julia, ShellLayout.Swap(ViewMode.Mandelbrot));
            Assert.AreEqual(ViewMode.Mandelbrot, ShellLayout.Swap(ViewMode.Julia));
        }

        // Local issue 58: the view under the PiP frame is drawn in front of the view that covers the stage.
        [Test]
        public void TheSmallCellThatOverlapsIsInFront() {
            var stage = new Rect(0f, 0f, 393f, 852f);
            var pip = new Rect(285f, 650f, 96f, 96f);
            Assert.IsTrue(ShellLayout.InFront(pip, stage), "the PiP cell is in front of the stage");
            Assert.IsFalse(ShellLayout.InFront(stage, pip), "the stage is not in front of the PiP cell");
            ShellLayout.ViewCells(new Rect(0f, 0f, 1280f, 800f), true, out Rect a, out Rect b);
            Assert.IsFalse(ShellLayout.InFront(a, b), "cells side by side: the order of the scene");
            Assert.IsFalse(ShellLayout.InFront(b, a), "cells side by side: the order of the scene");
            ShellLayout.ViewCells(new Rect(0f, 0f, 800f, 1280f), true, out a, out b);
            Assert.IsFalse(ShellLayout.InFront(a, b), "stacked cells: the order of the scene");
            Assert.IsFalse(ShellLayout.InFront(b, a), "stacked cells: the order of the scene");
            Assert.IsFalse(ShellLayout.InFront(Rect.zero, stage), "an empty cell (the PiP is hidden) is not in front");
            Assert.IsFalse(ShellLayout.InFront(stage, Rect.zero), "no view is in front of an empty cell");
            Assert.IsFalse(ShellLayout.InFront(pip, new Rect(0f, 0f, 200f, 600f)), "cells that do not overlap");
        }

        // ---- sheet detents ----

        [Test]
        public void DetentHeights() {
            Assert.AreEqual(Mathf.Round(852f * 0.52f), ShellLayout.MediumHeight(852f));
            Assert.AreEqual(Mathf.Round(1376f * 0.45f), ShellLayout.MediumHeight(1376f));
            Assert.AreEqual(852f - 59f - 10f, ShellLayout.LargeHeight(852f, 59f));
            Assert.AreEqual(0f, ShellLayout.DetentHeight(Detent.Closed, 852f, 59f));
            Assert.Greater(ShellLayout.DetentHeight(Detent.Large, 667f, 20f), ShellLayout.DetentHeight(Detent.Medium, 667f, 20f));
        }

        [Test]
        public void SnapPicksTheNearestDetent() {
            float H = 852f, top = 59f;
            float m = ShellLayout.MediumHeight(H), l = ShellLayout.LargeHeight(H, top);
            Assert.AreEqual(Detent.Medium, ShellLayout.Snap(m + 20f, 0f, H, top));
            Assert.AreEqual(Detent.Large, ShellLayout.Snap(l - 30f, 0f, H, top));
            Assert.AreEqual(Detent.Closed, ShellLayout.Snap(m * 0.3f, 0f, H, top));
            // A fast flick carries: up from medium goes to large, down from medium closes.
            Assert.AreEqual(Detent.Large, ShellLayout.Snap(m + 10f, 1500f, H, top));
            Assert.AreEqual(Detent.Closed, ShellLayout.Snap(m - 10f, -2000f, H, top));
        }

        // ---- views ----

        [Test]
        public void ViewCellsSplitTheStage() {
            ShellLayout.ViewCells(new Rect(0f, 0f, 1000f, 600f), true, out Rect a, out Rect b);
            Assert.AreEqual(new Rect(0f, 0f, 499.5f, 600f), a);
            Assert.AreEqual(500.5f, b.xMin, 1e-4f);
            Assert.AreEqual(1000f, b.xMax, 1e-4f);
            ShellLayout.ViewCells(new Rect(0f, 0f, 400f, 800f), true, out a, out b);
            Assert.AreEqual(400f, a.width);
            Assert.AreEqual(800f, b.yMax, 1e-4f);
            ShellLayout.ViewCells(new Rect(10f, 20f, 400f, 800f), false, out a, out b);
            Assert.AreEqual(new Rect(10f, 20f, 400f, 800f), a);
            Assert.AreEqual(Rect.zero, b);
        }

        [Test]
        public void CoverAndContain() {
            var cell = new Rect(0f, 0f, 400f, 800f);
            Assert.AreEqual(new Rect(-200f, 0f, 800f, 800f), ShellLayout.CoverSquare(cell));
            Assert.AreEqual(new Rect(0f, 200f, 400f, 400f), ShellLayout.ContainSquare(cell));
        }

        [Test]
        public void ToCanvasFlipsY() {
            var r = ShellLayout.ToCanvas(new Rect(10f, 20f, 100f, 50f), new Vector2(400f, 800f), new Vector2(800f, 1600f));
            Assert.AreEqual(new Rect(20f, (800f - 70f) * 2f, 200f, 100f), r);
        }

        [Test]
        public void InsideSafe() {
            var safe = Rect.MinMaxRect(0f, 59f, 393f, 818f);
            Assert.IsTrue(ShellLayout.InsideSafe(new Rect(16f, 59f, 44f, 44f), safe));
            Assert.IsFalse(ShellLayout.InsideSafe(new Rect(16f, 40f, 44f, 44f), safe));
            Assert.IsFalse(ShellLayout.InsideSafe(new Rect(16f, 800f, 44f, 44f), safe));
        }

        // ---- inertia and hold ----

        [Test]
        public void InertiaGlidesAndStops() {
            var i = new Inertia();
            i.Track(Vector2.zero, 0f);
            for (int k = 1; k <= 6; k++) i.Track(new Vector2(0.02f, 0f), k * 0.016f);
            var v = i.Release(6 * 0.016f + 0.01f, 10f);
            // 0.02 per 16 ms = 1.25 per s; the smoothing reaches about 90 % of it after six moves.
            Assert.That(v.x, Is.InRange(1.0f, 1.26f));
            float total = 0f;
            int steps = 0;
            while (i.Step(0.016f, out Vector2 d) && steps < 1000) { total += d.x; steps++; }
            Assert.Less(steps, 1000, "the glide did not stop");
            // The full glide of v * tau, less the part under the stop speed.
            Assert.AreEqual(v.x * Inertia.Tau, total, 0.02f);
        }

        [Test]
        public void InertiaIsZeroAfterARest() {
            var i = new Inertia();
            i.Track(Vector2.zero, 0f);
            i.Track(new Vector2(1f, 0f), 0.016f);
            Assert.AreEqual(Vector2.zero, i.Release(0.016f + Inertia.RestTime + 0.05f, 10f));
        }

        [Test]
        public void InertiaIsCapped() {
            var i = new Inertia();
            i.Track(Vector2.zero, 0f);
            i.Track(new Vector2(5f, 0f), 0.016f);
            Assert.AreEqual(2f, i.Release(0.02f, 2f).magnitude, 1e-4f);
        }

        [Test]
        public void HoldNeedsTimeAndStillness() {
            Assert.IsTrue(Hold.IsHold(0.4f, 3f, 10f));
            Assert.IsFalse(Hold.IsHold(0.2f, 3f, 10f));
            Assert.IsFalse(Hold.IsHold(0.5f, 12f, 10f));
        }

        // ---- full-bleed crop (M2) ----

        [Test]
        public void CoverCropOfAWideCellKeepsTheMiddleBand() {
            var cell = new Rect(100f, 0f, 400f, 200f);
            Rect crop = ShellLayout.CoverCrop(cell, out Rect square);
            Assert.AreEqual(400f, square.width, 1e-3f, "the square covers the cell");
            Assert.AreEqual(cell.center.y, square.center.y, 1e-3f);
            Assert.AreEqual(0f, crop.xMin, 1e-5f);
            Assert.AreEqual(1f, crop.width, 1e-5f);
            Assert.AreEqual(0.25f, crop.yMin, 1e-5f);
            Assert.AreEqual(0.5f, crop.height, 1e-5f);
        }

        [Test]
        public void CoverCropOfASquareCellIsTheWholeView() {
            Rect crop = ShellLayout.CoverCrop(new Rect(10f, 20f, 300f, 300f), out _);
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), crop);
        }

        [Test]
        public void PointsMapThroughTheCrop() {
            var crop = new Rect(0.2f, 0f, 0.6f, 1f);   // a tall cell: a vertical band of the square
            Vector2 centre = ShellLayout.CropToFull(crop, new Vector2(0.5f, 0.5f));
            Assert.AreEqual(0.5f, centre.x, 1e-5f, "the centre of the cell is the centre of the view");
            Vector2 left = ShellLayout.CropToFull(crop, new Vector2(0f, 0.25f));
            Assert.AreEqual(0.2f, left.x, 1e-5f, "the left edge of the cell is 20 % into the view");
            Assert.AreEqual(0.25f, left.y, 1e-5f);

            var visible = new Rect(-30f, -50f, 60f, 100f);
            Rect full = ShellLayout.CropFullRect(visible, crop);
            Assert.AreEqual(100f, full.width, 1e-3f, "the whole square is wider than the cell");
            Assert.AreEqual(100f, full.height, 1e-3f);
            Assert.AreEqual(-50f, full.xMin, 1e-3f);
            Assert.AreEqual(-50f, full.yMin, 1e-3f);
            Assert.AreEqual(visible, ShellLayout.CropFullRect(visible, new Rect(0f, 0f, 0f, 0f)), "an empty crop maps nothing");
        }
    }
}
