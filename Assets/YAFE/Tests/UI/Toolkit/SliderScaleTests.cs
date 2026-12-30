using NUnit.Framework;
using UnityEngine;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    // The scale of a slider track (SliderScale): the linear scale of before, and the logarithmic scale of the
    // iterations of the GPU page (10 to 10000).
    public class SliderScaleTests {

        const float Min = 10f, Max = 10000f;

        [Test]
        public void Linear_IsTheScaleOfBefore() {
            Assert.AreEqual(0f, SliderScale.Position(10f, 10f, 1000f, false));
            Assert.AreEqual(1f, SliderScale.Position(1000f, 10f, 1000f, false));
            Assert.AreEqual(0.5f, SliderScale.Position(505f, 10f, 1000f, false), 1e-6f);
            Assert.AreEqual(505f, SliderScale.Value(0.5f, 10f, 1000f, false), 1e-3f);
            // The formulas that the slider had: Clamp01((v - min) / (max - min)) and Lerp(min, max, Clamp01(t)).
            foreach (float v in new[] { -3f, 0f, 0.37f, 2f, 99.5f, 360f, 1e4f }) {
                Assert.AreEqual(Mathf.Clamp01((v - 0f) / (360f - 0f)), SliderScale.Position(v, 0f, 360f, false), 1e-6f, "value " + v);
            }
            foreach (float t in new[] { -1f, 0f, 0.001f, 0.25f, 0.5f, 0.999f, 1f, 2f }) {
                Assert.AreEqual(Mathf.Lerp(-2f, 2f, Mathf.Clamp01(t)), SliderScale.Value(t, -2f, 2f, false), 1e-6f, "position " + t);
            }
        }

        [Test]
        public void Logarithmic_GivesEachFactorOfTenTheSameLength() {
            Assert.AreEqual(0f, SliderScale.Position(10f, Min, Max, true));
            Assert.AreEqual(1f / 3f, SliderScale.Position(100f, Min, Max, true), 1e-6f);
            Assert.AreEqual(2f / 3f, SliderScale.Position(1000f, Min, Max, true), 1e-6f);
            Assert.AreEqual(1f, SliderScale.Position(10000f, Min, Max, true));
            Assert.AreEqual(100f, SliderScale.Value(1f / 3f, Min, Max, true), 1e-2f);
            Assert.AreEqual(1000f, SliderScale.Value(2f / 3f, Min, Max, true), 1e-1f);
            // The two ends are exact, also after the rounding of a whole number.
            Assert.AreEqual(10f, SliderScale.Value(0f, Min, Max, true));
            Assert.AreEqual(10000f, SliderScale.Value(1f, Min, Max, true));
        }

        [Test]
        public void Logarithmic_EveryWholeValueHasItsPosition() {
            // The knob of a value that came from a link or from the field is at the position that gives that value.
            float last = -1f;
            for (int v = (int)Min; v <= (int)Max; v++) {
                float t = SliderScale.Position(v, Min, Max, true);
                Assert.Greater(t, last, "the positions grow with the value: " + v);
                last = t;
                Assert.AreEqual(v, Mathf.Round(SliderScale.Value(t, Min, Max, true)), "value " + v);
            }
        }

        [Test]
        public void Logarithmic_ATrackOf200PointsReachesTheUsualValues() {
            // One point of a track of 200 points is a step of 3.5 %: about 4 iterations at 100 and about 350 at 10000.
            // On the linear scale of this range, one point is 50 iterations.
            const int points = 200;
            float previous = SliderScale.Value(0f, Min, Max, true);
            for (int i = 1; i <= points; i++) {
                float v = SliderScale.Value(i / (float)points, Min, Max, true);
                Assert.Greater(v, previous);
                Assert.LessOrEqual(v / previous, 1.036f, "point " + i);
                previous = v;
            }
            Assert.Greater(SliderScale.Value(1f / points, Min, Max, false) - Min, 49f, "the linear scale: 50 iterations for one point");
        }

        [Test]
        public void ValuesOutsideTheTrackOrTheRange_StayAtTheEnds() {
            foreach (bool log in new[] { false, true }) {
                Assert.AreEqual(Min, SliderScale.Value(-0.5f, Min, Max, log));
                Assert.AreEqual(Max, SliderScale.Value(1.5f, Min, Max, log));
                Assert.AreEqual(Min, SliderScale.Value(float.NaN, Min, Max, log));
                Assert.AreEqual(0f, SliderScale.Position(1f, Min, Max, log));
                Assert.AreEqual(0f, SliderScale.Position(-5f, Min, Max, log));
                Assert.AreEqual(1f, SliderScale.Position(1e9f, Min, Max, log));
                Assert.AreEqual(0f, SliderScale.Position(float.NaN, Min, Max, log));
                // A range without a length.
                Assert.AreEqual(0f, SliderScale.Position(5f, 5f, 5f, log));
                Assert.AreEqual(5f, SliderScale.Value(0.7f, 5f, 5f, log));
                Assert.AreEqual(0f, SliderScale.Position(5f, 8f, 2f, log));
            }
        }

        [Test]
        public void ARangeThatIsNotAboveZero_UsesTheLinearScale() {
            Assert.IsTrue(SliderScale.IsLogarithmic(10f, 10000f, true));
            Assert.IsFalse(SliderScale.IsLogarithmic(10f, 10000f, false));
            Assert.IsFalse(SliderScale.IsLogarithmic(0f, 100f, true));
            Assert.IsFalse(SliderScale.IsLogarithmic(-1f, 1f, true));
            Assert.IsFalse(SliderScale.IsLogarithmic(5f, 5f, true));
            Assert.AreEqual(0.5f, SliderScale.Position(50f, 0f, 100f, true), 1e-6f);
            Assert.AreEqual(0f, SliderScale.Value(0.5f, -1f, 1f, true), 1e-6f);
        }
    }
}
