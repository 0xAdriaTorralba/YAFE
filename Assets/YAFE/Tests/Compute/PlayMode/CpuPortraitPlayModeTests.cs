using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.Input;
using YAFE.UI;

namespace YAFE.Compute.Tests {

    /// <summary>
    /// 2D CPU page on a phone screen: the gesture preview layers over a progressive render (release by detail, coarse
    /// image under the old image, a second gesture, a change of the fractal), and the disabled Multi-thread row of the
    /// shell options. The uGUI portrait view switch and its collapsed cards are removed with the uGUI interface (task E
    /// of [43]). Scene scripts are in Assembly-CSharp, so they are read through reflection; touches and wheel steps go
    /// through GestureInputSource.
    /// </summary>
    public class CpuPortraitPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const string CpuPage = "Page 1 - 2D Fractals CPU";
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        sealed class FakeInput : GestureInputSource {
            public readonly List<Touch> touches = new List<Touch>();
            public Vector2 mouse = new Vector2(-1000f, -1000f);
            public Vector2 scroll;
            public override int TouchCount { get { return touches.Count; } }
            public override Touch GetTouch(int index) { return touches[index]; }
            public override bool MousePresent { get { return true; } }
            public override Vector2 MousePosition { get { return mouse; } }
            public override Vector2 MouseScrollDelta { get { return scroll; } }
            public override bool GetMouseButtonDown(int button) { return false; }
            public override bool GetMouseButton(int button) { return false; }
        }

        FakeInput input;
        RenderTexture target;
        Camera uiCamera;
        Type responsiveCanvas;

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            YAFE.GPU.TestShared.AppScene.SkipWelcome();
            input = new FakeInput();
            GestureInputSource.Current = input;
            responsiveCanvas = Type.GetType("YAFE.UI.ResponsiveCanvas, Assembly-CSharp");
            Assert.IsNotNull(responsiveCanvas, "ResponsiveCanvas");
        }

        [TearDown]
        public void TearDown() {
            GestureInputSource.Current = null;
            SetStatic("SimulatedTouch", null);
            SetStatic("SimulatedDpi", null);
            SetStatic("SimulatedSafeArea", null);
            if (uiCamera != null) uiCamera.targetTexture = null;
            if (target != null) { target.Release(); UnityEngine.Object.Destroy(target); }
            YafePrefs.DeleteAll();
        }

        void SetStatic(string name, object value) {
            responsiveCanvas.GetProperty(name, BindingFlags.Public | BindingFlags.Static).SetValue(null, value);
        }

        // ---- scene helpers ----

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

        static GameObject Canvas() { return GameObject.Find("Canvas"); }

        static Transform Page() {
            Transform page = FindDescendant(Canvas().transform, CpuPage);
            Assert.IsNotNull(page, CpuPage);
            return page;
        }

        static RectTransform Part(string name) {
            var t = Page().Find(name) as RectTransform;
            Assert.IsNotNull(t, name);
            return t;
        }

        static Component Layout() {
            Component c = Canvas().GetComponent("ResponsiveLayout");
            Assert.IsNotNull(c, "ResponsiveLayout");
            return c;
        }

        static object Get(object o, string name) {
            Type t = o.GetType();
            var f = t.GetField(name, All);
            if (f != null) return f.GetValue(o);
            var p = t.GetProperty(name, All);
            Assert.IsNotNull(p, t.Name + "." + name);
            return p.GetValue(o);
        }

        static object Call(object o, string name, params object[] args) {
            MethodInfo m = o.GetType().GetMethod(name, All);
            Assert.IsNotNull(m, o.GetType().Name + "." + name);
            return m.Invoke(o, args);
        }

        static object CpuPageEnum() {
            Type t = Layout().GetType().Assembly.GetType("YAFE.UI.YafePage");
            return Enum.Parse(t, "Cpu2D");
        }

        static Component Fractal(string view) {
            Component c = Part(view).GetComponent(view == "Fractal Mandelbrot" ? "MandelbrotCPU" : "JuliaCPU");
            Assert.IsNotNull(c, view);
            return c;
        }

        static double[] Window(Component fractal) {
            object rp = Get(fractal, "rp");
            return new[] { (double)Get(rp, "panX"), (double)Get(rp, "panY"), (double)Get(rp, "xmax"), (double)Get(rp, "ymax") };
        }

        static bool Finished(Component fractal) { return (bool)Get(Get(fractal, "rp"), "finished"); }

        static IEnumerator WaitFinished(Component fractal, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (!Finished(fractal)) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail(fractal.name + " did not finish in " + timeout + " s");
                yield return null;
            }
        }

        static bool IsCollapsed(RectTransform rt) {
            Vector3 s = rt.lossyScale;
            return Mathf.Abs(s.x) < 1e-6f || Mathf.Abs(s.y) < 1e-6f;
        }

        Vector2 ScreenCentre(RectTransform rt) {
            return RectTransformUtility.WorldToScreenPoint(uiCamera, rt.TransformPoint(rt.rect.center));
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        static Touch MakeTouch(int id, Vector2 position, TouchPhase phase) {
            return new Touch { fingerId = id, position = position, phase = phase, tapCount = 1 };
        }

        // One-finger drag: a pan that is committed when the finger lifts (in the last frame of this routine).
        // The finger rests before it lifts: a release while it moves would glide on (the shell's inertia), and these
        // tests check the preview layers of one pan.
        IEnumerator Drag(Vector2 from, Vector2 delta) {
            input.touches.Clear();
            input.touches.Add(MakeTouch(0, from, TouchPhase.Began));
            yield return null;
            input.touches[0] = MakeTouch(0, from + delta * 0.5f, TouchPhase.Moved);
            yield return null;
            input.touches[0] = MakeTouch(0, from + delta, TouchPhase.Moved);
            yield return null;
            input.touches[0] = MakeTouch(0, from + delta, TouchPhase.Stationary);
            float rest = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - rest < 0.12f) yield return null;
            input.touches[0] = MakeTouch(0, from + delta, TouchPhase.Ended);
            yield return null;
            input.touches.Clear();
        }

        // Makes the renders of a view slow (one thread, many iterations) and lets them show their coarse images
        // at once, then waits for a finished image with these settings.
        static IEnumerator SlowRender(Component fractal, int maxIters = 2000) {
            object rp = Get(fractal, "rp");
            rp.GetType().GetField("parallel").SetValue(rp, false);
            object fp = Get(fractal, "fp");
            fp.GetType().GetField("maxIters").SetValue(fp, maxIters);
            fractal.GetType().GetField("coarseMinRemainingMs").SetValue(fractal, 0f);
            Call(fractal, "StartDraw");
            yield return Frames(2);
            yield return WaitFinished(fractal, 120f);
            yield return Frames(2);
        }

        static int Int(object o, string name) { return (int)Get(o, name); }

        // Waits until the texture shows an image of the render that runs now (coarse or final).
        static IEnumerator WaitFirstImage(Component fractal, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (Int(fractal, "ImageSerial") != Int(fractal, "RenderSerial")) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail(fractal.name + " showed no image in " + timeout + " s");
                yield return null;
            }
        }

        static float ViewAlpha(RectTransform view) { return view.GetComponent<Graphic>().canvasRenderer.GetAlpha(); }

        static int DifferentPixels(Component fractal) {
            var p = (KernelParams)fractal.GetType().GetMethod("BuildParams").Invoke(fractal, null);
            Color32[] expected = FractalKernel.Render(in p);
            Color32[] actual = ((Texture2D)Get(Get(fractal, "rp"), "tex2D")).GetPixels32();
            Assert.AreEqual(expected.Length, actual.Length, "image size");
            int diff = 0;
            for (int k = 0; k < expected.Length; k++) if (!expected[k].Equals(actual[k])) diff++;
            return diff;
        }

        // Loads the scene in a 390 x 844 phone screen and opens the CPU page. The preview layers are engine behaviour:
        // the shell is removed after the start, and each view shows its whole square again (the shell crops a view to
        // its cell), so the layer sizes are those of the square.
        IEnumerator StartPortraitCpu() {
            YAFE.GPU.TestShared.AppScene.SkipWelcome();
            SceneManager.LoadScene(SceneName);
            yield return null;
            yield return null;
            Canvas canvas = Canvas().GetComponent<Canvas>();
            if (canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.worldCamera == null) {
                var go = new GameObject("YAFE test UI camera");
                uiCamera = go.AddComponent<Camera>();
                uiCamera.orthographic = true;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = uiCamera;
                canvas.planeDistance = 10f;
            }
            uiCamera = canvas.worldCamera;
            target = new RenderTexture(390, 844, 24, RenderTextureFormat.ARGB32);
            target.Create();
            uiCamera.targetTexture = target;
            SetStatic("SimulatedTouch", (bool?)true);
            SetStatic("SimulatedDpi", (float?)160f);
            SetStatic("SimulatedSafeArea", (Rect?)new Rect(0f, 0f, 390f, 844f));
            YAFE.GPU.TestShared.AppScene.SelectPage(YAFE.GPU.TestShared.AppScene.Cpu2D);

            float start = Time.realtimeSinceStartup;
            while (!(bool)Call(Layout(), "IsPageReady", CpuPageEnum())) {
                if (Time.realtimeSinceStartup - start > 20f) Assert.Fail("CPU page not ready");
                yield return null;
            }
            yield return Frames(5);
            var shell = GameObject.Find("YAFE Toolkit Shell");
            if (shell != null) UnityEngine.Object.Destroy(shell);
            yield return null;
            foreach (string name in new[] { "Fractal Mandelbrot", "Fractal Julia" }) {
                RectTransform view = Part(name);
                view.sizeDelta = new Vector2(750f, 750f);
                if (Mathf.Abs(view.localScale.x) < 1e-6f) view.localScale = new Vector3(0.5f, 0.5f, 1f);
                Call(Fractal(name), "SetDisplayCrop", new Rect(0f, 0f, 1f, 1f));
            }
            yield return WaitFinished(Fractal("Fractal Mandelbrot"), 60f);
            yield return WaitFinished(Fractal("Fractal Julia"), 60f);
            yield return Frames(3);
        }

        static void AssertFinite(double[] w, string what) {
            foreach (double v in w) Assert.IsFalse(double.IsNaN(v) || double.IsInfinity(v), what + " window is not finite");
        }

        static void AssertSameWindow(double[] a, double[] b, string what) {
            for (int i = 0; i < 4; i++) Assert.AreEqual(a[i], b[i], Math.Abs(a[2]) * 1e-9, what + " window changed (component " + i + ")");
        }

        // ---- tests ----

        // Preview release: once the render has started, the time limit does not release the preview. After a pan
        // only the end of the render releases it.
        [UnityTest]
        public IEnumerator Preview_IsReleasedOnlyWhenTheStartedRenderFinishes() {
            yield return StartPortraitCpu();
            RectTransform view = Part("Fractal Mandelbrot");
            Component gesture = view.GetComponent("FractalGestureInput");
            Component mandel = Fractal("Fractal Mandelbrot");
            yield return SlowRender(mandel);
            Vector2 c = ScreenCentre(view);
            yield return Drag(c, new Vector2(80f, 0f));
            yield return Frames(3);
            Assert.IsTrue((bool)Get(gesture, "sawRenderBusy"), "the render started");
            // Pretend the hold has lasted longer than any time limit: a running render still keeps the preview.
            gesture.GetType().GetField("holdStart", All).SetValue(gesture, Time.unscaledTime - 1000f);
            yield return Frames(2);
            Assert.IsFalse(Finished(mandel), "render still running");
            Assert.IsTrue((bool)Get(gesture, "IsPreviewing"), "preview kept while the started render runs");
            yield return WaitFinished(mandel, 120f);
            yield return Frames(2);
            Assert.IsFalse((bool)Get(gesture, "IsPreviewing"), "preview released at the end of the render");
        }

        // Progressive render after a pan: the texture is hidden until it shows the new window. Then it is drawn under
        // the old image, which stays in front (it has full detail) until the render has finished.
        [UnityTest]
        public IEnumerator Preview_PanShowsTheCoarseRenderUnderTheOldImage() {
            yield return StartPortraitCpu();
            RectTransform view = Part("Fractal Mandelbrot");
            Component gesture = view.GetComponent("FractalGestureInput");
            Component mandel = Fractal("Fractal Mandelbrot");
            yield return SlowRender(mandel);
            double[] before = Window(mandel);
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "the view shows its texture when no gesture runs");

            Vector2 c = ScreenCentre(view);
            input.touches.Add(MakeTouch(0, c, TouchPhase.Began));
            yield return null;
            input.touches[0] = MakeTouch(0, c + new Vector2(80f, 0f), TouchPhase.Moved);
            yield return null;
            Assert.IsTrue((bool)Get(gesture, "IsPreviewing"), "the drag shows a preview");
            Assert.AreEqual(0f, ViewAlpha(view), 1e-6f, "the texture is hidden while the gesture moves the old image");
            input.touches[0] = MakeTouch(0, c + new Vector2(80f, 0f), TouchPhase.Ended);
            yield return null;
            input.touches.Clear();
            double[] after = Window(mandel);
            Assert.Less(after[0], before[0], "a drag to the right moves the window to the left");

            yield return WaitFirstImage(mandel, 60f);
            yield return Frames(2);
            Assert.IsFalse(Finished(mandel), "the render must still run here, else this test proves little");
            Assert.Greater(Int(mandel, "ImageBlock"), 1, "the texture shows a coarse pass of the new window");
            Assert.IsTrue((bool)Get(gesture, "IsPreviewing"), "the old image stays: it shows more detail than the coarse pass");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "the coarse render is drawn under the old image");
            Assert.IsFalse((bool)Get(gesture, "viewHidden"), "view graphic visible");
            // The old image is in front, moved to the right by the drag, at its own size.
            var front = ((RawImage)Get(gesture, "previewImage")).rectTransform;
            float expected = (float)((before[0] - after[0]) / (2.0 * after[2])) * view.rect.width;
            Assert.Greater(expected, 1f, "the drag moved the window");
            Assert.AreEqual(expected, front.anchoredPosition.x, 0.01f * view.rect.width, "old image offset");
            Assert.AreEqual(view.rect.width, front.sizeDelta.x, 0.01f * view.rect.width, "old image size");
            Assert.IsFalse((bool)Get(gesture, "underlayActive"), "one layer: the old image");

            yield return WaitFinished(mandel, 120f);
            yield return Frames(2);
            Assert.IsFalse((bool)Get(gesture, "IsPreviewing"), "preview released when the render finished");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "view shows the finished texture");
            Assert.AreEqual(0, DifferentPixels(mandel), "finished image equals the kernel image of the new window");
        }

        // Progressive render after a double tap (zoom in 2x): the enlarged old image stays over the passes with blocks
        // of 8 and 4 pixels, and goes when the pass with blocks of 2 pixels shows its detail, before the render ends.
        [UnityTest]
        public IEnumerator Preview_ZoomIsReleasedByTheCoarsePassThatShowsItsDetail() {
            yield return StartPortraitCpu();
            RectTransform view = Part("Fractal Mandelbrot");
            Component gesture = view.GetComponent("FractalGestureInput");
            Component mandel = Fractal("Fractal Mandelbrot");
            yield return SlowRender(mandel);

            Vector2 c = ScreenCentre(view);
            Call(gesture, "OnTap", c);
            yield return null;
            Call(gesture, "OnTap", c);
            yield return null;
            Assert.IsTrue((bool)Get(gesture, "IsPreviewing"), "double tap holds a preview");
            Assert.AreEqual(1.0, Window(mandel)[2], 1e-9, "the double tap zoomed in 2x");

            int coarsestSeenUnder = 0;
            float start = Time.realtimeSinceStartup;
            while ((bool)Get(gesture, "IsPreviewing")) {
                Assert.Less(Time.realtimeSinceStartup - start, 120f, "preview never released");
                if (Int(mandel, "ImageSerial") == Int(mandel, "RenderSerial")) {
                    coarsestSeenUnder = Mathf.Max(coarsestSeenUnder, Int(mandel, "ImageBlock"));
                }
                yield return null;
            }
            Assert.IsFalse(Finished(mandel), "the preview must be released before the render ends, else this test proves little");
            Assert.AreEqual(2, Int(mandel, "ImageBlock"), "released by the pass with blocks of 2 pixels");
            Assert.Greater(coarsestSeenUnder, 2, "the coarser passes ran under the old image");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "the view shows the render");

            yield return WaitFinished(mandel, 120f);
            yield return Frames(2);
            Assert.IsFalse((bool)Get(gesture, "IsPreviewing"), "no preview after the render");
            Assert.AreEqual(0, DifferentPixels(mandel), "finished image equals the kernel image");
        }

        // A second gesture while the render of the first one still runs: the texture is hidden again (it cannot move),
        // and its coarse image stays on screen as the back layer, under the old full-detail image.
        [UnityTest]
        public IEnumerator Preview_SecondGestureKeepsTheCoarseImageAsALayer() {
            yield return StartPortraitCpu();
            RectTransform view = Part("Fractal Mandelbrot");
            Component gesture = view.GetComponent("FractalGestureInput");
            Component mandel = Fractal("Fractal Mandelbrot");
            yield return SlowRender(mandel);
            int oldSerial = Int(mandel, "ImageSerial");

            Vector2 c = ScreenCentre(view);
            yield return Drag(c, new Vector2(80f, 0f));
            yield return WaitFirstImage(mandel, 60f);
            yield return Frames(2);
            Assert.IsFalse(Finished(mandel), "the first render must still run here");
            int coarseSerial = Int(mandel, "ImageSerial");
            Assert.Greater(coarseSerial, oldSerial, "the texture shows the render of the first pan");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "coarse render visible under the old image");

            input.touches.Add(MakeTouch(0, c, TouchPhase.Began));
            yield return null;
            input.touches[0] = MakeTouch(0, c + new Vector2(0f, 60f), TouchPhase.Moved);
            yield return null;
            Assert.IsTrue((bool)Get(gesture, "gestureActive"), "second gesture runs");
            Assert.IsFalse(Finished(mandel), "the first render must still run here");
            Assert.AreEqual(0f, ViewAlpha(view), 1e-6f, "the texture is hidden during the gesture");
            Assert.IsTrue((bool)Get(gesture, "underlayActive"), "the coarse image is kept as the back layer");
            Assert.AreEqual(coarseSerial, Int(gesture, "underlaySerial"), "back layer: the render of the first pan");
            Assert.AreEqual(oldSerial, Int(gesture, "previewSerial"), "front layer: the old full-detail image");
            Assert.AreEqual(1, Int(gesture, "previewBlock"), "front layer has full detail");
            Assert.Greater(Int(gesture, "underlayBlock"), 1, "back layer is a coarse pass");
            var back = (RawImage)Get(gesture, "underlayImage");
            var front = (RawImage)Get(gesture, "previewImage");
            Assert.IsTrue(back.gameObject.activeInHierarchy && back.texture != null, "back layer drawn");
            Assert.Less(back.transform.GetSiblingIndex(), front.transform.GetSiblingIndex(), "back layer drawn first");
            // Both layers follow the finger: 60 px up.
            float moved = 60f / RectTransformUtility.PixelAdjustRect(view, view.GetComponentInParent<Canvas>()).height;
            Assert.Greater(back.rectTransform.anchoredPosition.y, 0f, "back layer moved up " + moved);
            Assert.Greater(front.rectTransform.anchoredPosition.y, 0f, "front layer moved up");

            input.touches[0] = MakeTouch(0, c + new Vector2(0f, 60f), TouchPhase.Ended);
            yield return null;
            input.touches.Clear();
            yield return WaitFinished(mandel, 120f);
            yield return Frames(2);
            Assert.IsFalse((bool)Get(gesture, "IsPreviewing"), "preview released when the last render finished");
            Assert.IsFalse((bool)Get(gesture, "underlayActive"), "no back layer left");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "view shows the finished texture");
            Assert.AreEqual(0, DifferentPixels(mandel), "finished image equals the kernel image of the last window");
        }

        // A touch that changes nothing (long press) during the hold: the layers stay until the render shows their detail.
        [UnityTest]
        public IEnumerator Preview_GestureWithoutChangeDuringTheHold_KeepsTheLayers() {
            yield return StartPortraitCpu();
            RectTransform view = Part("Fractal Mandelbrot");
            Component gesture = view.GetComponent("FractalGestureInput");
            Component mandel = Fractal("Fractal Mandelbrot");
            yield return SlowRender(mandel, 4000);

            Vector2 c = ScreenCentre(view);
            yield return Drag(c, new Vector2(80f, 0f));
            yield return WaitFirstImage(mandel, 60f);
            yield return Frames(2);
            double[] window = Window(mandel);
            int serial = Int(mandel, "RenderSerial");

            input.touches.Add(MakeTouch(0, c, TouchPhase.Began));
            yield return null;
            input.touches[0] = MakeTouch(0, c, TouchPhase.Stationary);
            yield return new WaitForSecondsRealtime(0.4f);   // longer than a tap
            Assert.IsTrue((bool)Get(gesture, "gestureActive"), "the press is a gesture");
            Assert.AreEqual(0f, ViewAlpha(view), 1e-6f, "texture hidden during the gesture");
            input.touches[0] = MakeTouch(0, c, TouchPhase.Ended);
            yield return null;
            input.touches.Clear();
            yield return Frames(2);

            Assert.IsFalse(Finished(mandel), "the render must still run here, else this test proves little");
            AssertSameWindow(window, Window(mandel), "Mandelbrot (long press)");
            Assert.AreEqual(serial, Int(mandel, "RenderSerial"), "the long press started no render");
            Assert.IsTrue((bool)Get(gesture, "IsPreviewing"), "layers kept while the render runs");
            Assert.IsTrue((bool)Get(gesture, "holdingPreview"), "waiting for the render again");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "coarse render visible under the old image again");

            yield return WaitFinished(mandel, 120f);
            yield return Frames(2);
            Assert.IsFalse((bool)Get(gesture, "IsPreviewing"), "preview released when the render finished");
            Assert.AreEqual(0, DifferentPixels(mandel), "finished image equals the kernel image");
        }

        // The fractal changes while the preview is held (here: another colormap). The old image is not a preview of
        // the new fractal, so it goes as soon as the new render shows an image.
        [UnityTest]
        public IEnumerator Preview_IsReleasedWhenTheFractalChanges() {
            yield return StartPortraitCpu();
            RectTransform view = Part("Fractal Mandelbrot");
            Component gesture = view.GetComponent("FractalGestureInput");
            Component mandel = Fractal("Fractal Mandelbrot");
            yield return SlowRender(mandel);
            int content = Int(mandel, "ImageContent");

            Vector2 c = ScreenCentre(view);
            yield return Drag(c, new Vector2(80f, 0f));
            yield return WaitFirstImage(mandel, 60f);
            yield return Frames(2);
            Assert.IsTrue((bool)Get(gesture, "IsPreviewing"), "the pan holds the old image");
            Assert.AreEqual(content, Int(mandel, "ImageContent"), "a pan does not change the fractal");

            object fp = Get(mandel, "fp");
            FieldInfo colorMap = fp.GetType().GetField("colorMap");
            string original = (string)colorMap.GetValue(fp);
            colorMap.SetValue(fp, original == "Fire" ? "Ocean" : "Fire");
            Call(mandel, "StartDraw");
            yield return null;
            yield return WaitFirstImage(mandel, 60f);
            yield return Frames(2);
            Assert.IsFalse(Finished(mandel), "the render must still run here, else this test proves little");
            Assert.AreNotEqual(content, Int(mandel, "ImageContent"), "the image is of another fractal");
            Assert.IsFalse((bool)Get(gesture, "IsPreviewing"), "the old image is gone");
            Assert.AreEqual(1f, ViewAlpha(view), 1e-6f, "the view shows the new render");
            colorMap.SetValue(fp, original);
        }

        // The Multi-thread row of the shell options cannot change a switch that is not available (no Web Workers).
        [UnityTest]
        public IEnumerator ShellOptions_DisabledMultiThreadCannotBeChanged() {
            yield return YAFE.GPU.TestShared.AppScene.Open(YAFE.GPU.TestShared.AppScene.Cpu2D, 5);
            object row = null;
            yield return YAFE.GPU.TestShared.AppScene.WaitShellRow(YAFE.GPU.TestShared.AppScene.Cpu2D, "Multi-thread processing", r => row = r);
            Component listener = Page().GetComponentInChildren(YAFE.GPU.TestShared.AppScene.AppType("FractalParametersListener"));
            SwitchParameter parallel = ((CpuOptions)listener.GetType().GetProperty("CpuOptions").GetValue(listener)).Parallel;
            var get = YAFE.GPU.TestShared.AppScene.RowField<Func<bool>>(row, "get");
            var set = YAFE.GPU.TestShared.AppScene.RowField<Action<bool>>(row, "set");
            var interactable = YAFE.GPU.TestShared.AppScene.RowField<Func<bool>>(row, "interactable");
            bool value = parallel.On;

            parallel.Reset(value, false);
            yield return null;
            Assert.IsFalse(interactable(), "row disabled with its switch");
            set(!value);
            yield return null;
            Assert.AreEqual(value, parallel.On, "a switch that is not available is not changed");
            Assert.AreEqual(value, get(), "the row shows the value of the switch");

            parallel.Reset(value, true);
            yield return null;
            Assert.IsTrue(interactable(), "row enabled again");
            set(!value);
            yield return null;
            Assert.AreEqual(!value, parallel.On, "an available switch follows the row");
            set(value);
        }
    }
}
