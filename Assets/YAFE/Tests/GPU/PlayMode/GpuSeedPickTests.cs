using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace YAFE.GPU.PlayModeTests {

    /// The 2D GPU shaders draw c = (uv - 0.5) * zoom - pan (YAFE2DCommon.cginc): the camera zoom is the view width.
    /// A click must pick the c that is drawn under the pointer, both through the mouse read-out
    /// (FractalGPU.GetViewPortX/Y) and through the gesture layer (GpuViewTarget windows: tap, pan, pinch).
    /// Regression: both used half size = zoom, so the picked Julia seed was twice as far from the centre.
    public class GpuSeedPickTests {

        const string SceneName = "FractalsUIScene";
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [SetUp]
        public void ClearSavedUiState() { YAFE.UI.YafePrefs.DeleteAll(); }

        [TearDown]
        public void ClearSavedUiStateAfter() { YAFE.UI.YafePrefs.DeleteAll(); }

        static Type AppType(string name) {
            return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
        }

        static Transform Find(Transform parent, string name) {
            foreach (Transform child in parent) {
                if (child.name == name) return child;
                Transform deeper = Find(child, name);
                if (deeper != null) return deeper;
            }
            return null;
        }

        static IEnumerator OpenGpuPage() {
            SceneManager.LoadScene(SceneName);
            for (int i = 0; i < 5; i++) yield return null;
            GameObject canvas = SceneManager.GetActiveScene().GetRootGameObjects().First(r => r.name == "Canvas");
            Transform tab = Find(canvas.transform, "Tab 2 - Main");
            Assert.IsNotNull(tab, "GPU tab button");
            ExecuteEvents.Execute(tab.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            for (int i = 0; i < 20; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator Click_PicksTheDrawnPoint_NotTwiceAsFarFromTheCentre() {
            yield return OpenGpuPage();

            Type gestureType = AppType("YAFE.Input.FractalGestureInput");
            Type mandelbrotType = AppType("MandelbrotGPU");
            Assert.IsNotNull(gestureType, "FractalGestureInput type");
            Assert.IsNotNull(mandelbrotType, "MandelbrotGPU type");

            // The gesture input of the Mandelbrot GPU view and its view target.
            object target = null;
            foreach (UnityEngine.Object g in UnityEngine.Object.FindObjectsByType(gestureType, FindObjectsSortMode.None)) {
                object t = gestureType.GetField("target", Any).GetValue(g);
                if (t != null && t.GetType().Name == "GpuViewTarget" && (bool)t.GetType().GetProperty("IsMandelbrot").GetValue(t)) {
                    target = t;
                    break;
                }
            }
            Assert.IsNotNull(target, "GPU Mandelbrot gesture target");
            var camera = (Component)target.GetType().GetField("camera", Any).GetValue(target);
            var fractal = (Component)target.GetType().GetField("fractal", Any).GetValue(target);
            Assert.IsTrue(mandelbrotType.IsInstanceOfType(fractal));

            // View: width 1 (zoom 1), centre -0.5 + 0i (position = -centre).
            Type camType = camera.GetType();
            camType.GetMethod("SetZoom").Invoke(camera, new object[] { 1.0 });
            camType.GetMethod("SetPosition").Invoke(camera, new object[] { 0.5, 0.0 });
            camType.GetMethod("SnapToTarget").Invoke(camera, null);
            for (int i = 0; i < 10; i++) yield return null;

            // The shader draws uv (0.75, 0.25) at c = (0.25, -0.25) * 1 - (0.5, 0) = -0.25 - 0.25i.
            const double expectedRe = -0.25, expectedIm = -0.25;

            // 1. Gesture layer (tap, pan, pinch use this window).
            object window = target.GetType().GetMethod("GetWindow").Invoke(target, null);
            double re = (double)window.GetType().GetMethod("ToComplexX").Invoke(window, new object[] { 0.75 });
            double im = (double)window.GetType().GetMethod("ToComplexY").Invoke(window, new object[] { 0.25 });
            Assert.AreEqual(expectedRe, re, 1e-9, "gesture window, real part");
            Assert.AreEqual(expectedIm, im, 1e-9, "gesture window, imaginary part");

            // A window set through the gesture layer comes back unchanged (zoom = 2 * half size).
            target.GetType().GetMethod("SetWindow").Invoke(target, new object[] { window, true });
            Assert.AreEqual(1.0, (double)camType.GetMethod("GetZoom").Invoke(camera, null), 1e-12, "SetWindow keeps the zoom");

            // 2. Mouse read-out (pixel coordinates of the view image).
            object rp = fractal.GetType().GetField("rp", Any).GetValue(fractal);
            int pw = Convert.ToInt32(rp.GetType().GetField("pwidth").GetValue(rp));
            int ph = Convert.ToInt32(rp.GetType().GetField("pheight").GetValue(rp));
            Type gpuType = AppType("FractalGPU");
            MethodInfo getX = gpuType.GetMethod("GetViewPortX", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            MethodInfo getY = gpuType.GetMethod("GetViewPortY", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            Assert.AreEqual(expectedRe, (double)getX.Invoke(fractal, new object[] { 0.75 * pw }), 1e-9, "mouse read-out, real part");
            Assert.AreEqual(expectedIm, (double)getY.Invoke(fractal, new object[] { 0.25 * ph }), 1e-9, "mouse read-out, imaginary part");
        }
    }
}
