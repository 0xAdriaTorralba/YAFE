using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.UI;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// 3D page, adaptive quality of RaymarchController (the 3D part of progressive rendering): while the user moves
    /// the camera the fractal is rendered at reduced resolution, and a few frames after the camera stops it is
    /// rendered at full resolution again. Scene scripts are in Assembly-CSharp, so they are read through reflection.
    /// </summary>
    public class RaymarchAdaptiveQualityPlayModeTests {

        const string SceneName = "FractalsUIScene";

        [SetUp]
        public void SetUp() { YafePrefs.DeleteAll(); }

        [TearDown]
        public void TearDown() { YafePrefs.DeleteAll(); }

        static Transform FindDescendant(Transform parent, string name) {
            var queue = new Queue<Transform>();
            queue.Enqueue(parent);
            while (queue.Count > 0) {
                Transform t = queue.Dequeue();
                foreach (Transform child in t) {
                    if (child.name == name) return child;
                    queue.Enqueue(child);
                }
            }
            return null;
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator UserCameraMovement_RendersAtReducedResolution_ThenFullWhenStill() {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("This test needs a graphics device.");
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            Transform tab = FindDescendant(FindDescendant(GameObject.Find("Canvas").transform, "Tab Area"), "Tab 3 - Main");
            Assert.IsNotNull(tab, "Tab 3 - Main");
            ExecuteEvents.Execute(tab.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            yield return Frames(60);

            Component raymarch = null;
            foreach (Camera c in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) {
                Component r = c.GetComponent("RaymarchController");
                if (r != null && c.isActiveAndEnabled) raymarch = r;
            }
            Assert.IsNotNull(raymarch, "active RaymarchController");
            var type = raymarch.GetType();
            PropertyInfo reduced = type.GetProperty("LastFrameReduced");
            Assert.IsTrue((bool)type.GetField("adaptiveQuality").GetValue(raymarch), "adaptive quality is on by default");
            Assert.AreEqual(0.5f, (float)type.GetField("movingResolutionScale").GetValue(raymarch), 1e-6f, "half resolution while moving");
            int stillFramesForFull = (int)type.GetField("stillFramesForFull").GetValue(raymarch);
            Assert.AreEqual(3, stillFramesForFull, "frames without movement before full resolution");

            // The automatic rotation never stops, so adaptive quality does not count it. Switch it off: from here
            // on only the user moves the camera.
            Toggle automatic = GameObject.Find("Automatic Cam Toggle").GetComponent<Toggle>();
            automatic.isOn = false;
            float start = Time.realtimeSinceStartup;
            int fullFrames = 0;
            while (fullFrames < 10 && Time.realtimeSinceStartup - start < 30f) {
                yield return null;
                fullFrames = (bool)reduced.GetValue(raymarch) ? 0 : fullFrames + 1;
            }
            Assert.GreaterOrEqual(fullFrames, 10, "a camera that is still renders at full resolution");
            Assert.IsFalse((bool)type.GetField("continuousCameraMotion").GetValue(raymarch), "automatic rotation is off");

            // The user turns the camera around the fractal (the call that a one-finger drag makes).
            Component controller = raymarch.GetComponent("SimpleCameraController");
            Assert.IsNotNull(controller, "SimpleCameraController");
            MethodInfo orbit = controller.GetType().GetMethod("Orbit");
            Assert.IsNotNull(orbit, "SimpleCameraController.Orbit");
            const int moveFrames = 30;
            int reducedFrames = 0;
            for (int k = 0; k < moveFrames; k++) {
                orbit.Invoke(controller, new object[] { Vector3.zero, 2f, 0.5f });
                yield return null;
                if ((bool)reduced.GetValue(raymarch)) reducedFrames++;
            }
            Assert.Greater(reducedFrames, moveFrames / 2, "a moving camera renders at reduced resolution");

            // The user stops. The camera glides to its target (SimpleCameraController), then the fractal is at full
            // resolution again. RaymarchController checks the movement per frame. A batch-mode run has no frame
            // rate limit, so near the end of the glide a short frame can be below the movement limit and a long
            // frame above it again. The test waits for a run of full-resolution frames and counts those returns.
            const int stableFrames = 60;
            start = Time.realtimeSinceStartup;
            int frames = 0, framesToFirstFull = -1, returns = 0, run = 0;
            float secondsToFirstFull = -1f;
            bool was = true;
            while (run < stableFrames && Time.realtimeSinceStartup - start < 30f) {
                yield return null;
                frames++;
                bool now = (bool)reduced.GetValue(raymarch);
                if (!now && framesToFirstFull < 0) {
                    framesToFirstFull = frames;
                    secondsToFirstFull = Time.realtimeSinceStartup - start;
                }
                if (now && !was) returns++;
                was = now;
                run = now ? 0 : run + 1;
            }
            Debug.Log("[YAFE-TEST] 3D adaptive quality: " + reducedFrames + " of " + moveFrames + " moving frames at reduced resolution; first full-resolution frame "
                      + framesToFirstFull + " frames (" + secondsToFirstFull.ToString("F2") + " s) after the last input; " + returns
                      + " returns to reduced resolution before " + stableFrames + " full-resolution frames in a row ("
                      + (Time.realtimeSinceStartup - start).ToString("F2") + " s, " + frames + " frames)");
            Assert.GreaterOrEqual(run, stableFrames, "full resolution after the camera stopped");
        }
    }
}
