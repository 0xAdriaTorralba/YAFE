using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.GPU.TestShared;

namespace YAFE.GPU.PlayModeTests {

    /// The view cache on the GPU page of the real scene (docs/deep-zoom/DESIGN.md, section 14): the page shows
    /// the texture of the cache, a view at rest is not drawn again, a change draws it, and the picture on the
    /// screen is the picture of the direct drawing of before.
    public class ViewCachePlayModeTests {

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        double savedUnits;
        bool savedAdaptive;

        [SetUp]
        public void SetUp() {
            YAFE.UI.YafePrefs.DeleteAll();
            AppScene.SkipWelcome();
            savedUnits = ViewCacheBudget.PageUnits;
            savedAdaptive = ViewCacheBudget.PageLearns;
            // The frame times of a test run say nothing about the GPU: the tests set the budget.
            ViewCacheBudget.PageLearns = false;
            ViewCacheBudget.PageUnits = ViewCacheBudget.MaxUnits;
            UseViewCache(true);
        }

        [TearDown]
        public void TearDown() {
            ViewCacheBudget.PageUnits = savedUnits;
            ViewCacheBudget.PageLearns = savedAdaptive;
            UseViewCache(true);
            YAFE.UI.YafePrefs.DeleteAll();
        }

        // ---- reflection (the scene code is in Assembly-CSharp) ----

        static Type AppType(string name) {
            Type type = Type.GetType(name + ", Assembly-CSharp");
            Assert.IsNotNull(type, name + " type not found");
            return type;
        }

        static Component Find(string typeName) {
            var found = UnityEngine.Object.FindObjectsByType(AppType(typeName), FindObjectsInactive.Include);
            Assert.IsNotEmpty(found, typeName + " not found in the scene");
            return (Component)found[0];
        }

        static T Get<T>(object target, string name) {
            for (Type type = target.GetType(); type != null; type = type.BaseType) {
                PropertyInfo p = type.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null) return (T)p.GetValue(target);
                FieldInfo f = type.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return (T)f.GetValue(target);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return default(T);
        }

        static object Call(object target, string name, params object[] args) {
            var types = new Type[args.Length];
            for (int i = 0; i < args.Length; i++) types[i] = args[i].GetType();
            for (Type type = target.GetType(); type != null; type = type.BaseType) {
                MethodInfo m = type.GetMethod(name, Any | BindingFlags.DeclaredOnly, null, types, null);
                if (m != null) return m.Invoke(target, args);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        static void UseViewCache(bool use) {
            AppType("FractalGPU").GetField("UseViewCache", BindingFlags.Public | BindingFlags.Static).SetValue(null, use);
        }

        static ViewCache Cache(Component fractal) { return Get<ViewCache>(fractal, "Cache"); }
        static bool Complete(Component fractal) { return Get<bool>(fractal, "ImageComplete"); }
        static Component Camera(Component fractal) { return fractal.GetComponent("CameraMovementController"); }

        static bool AtTarget(Component camera) {
            return (double)Call(camera, "GetDisplayedZoom") == (double)Call(camera, "GetZoom")
                && (double)Call(camera, "GetDisplayedOffsetX") == (double)Call(camera, "GetOffsetX")
                && (double)Call(camera, "GetDisplayedOffsetY") == (double)Call(camera, "GetOffsetY");
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        // Waits until the view shows its target and the complete picture, and one more frame.
        static IEnumerator Rest(Component fractal, float timeout = 20f) {
            Component camera = Camera(fractal);
            float start = Time.realtimeSinceStartup;
            while (!(AtTarget(camera) && Cache(fractal) != null && Complete(fractal)) && Time.realtimeSinceStartup - start < timeout) {
                yield return null;
            }
            Assert.IsTrue(AtTarget(camera), "the view came to its target");
            Assert.IsNotNull(Cache(fractal), "the page shows the view cache");
            Assert.IsTrue(Complete(fractal), "the picture is complete");
            yield return null;
        }

        static Texture2D Read(RenderTexture texture) {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;
            var copy = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            copy.Apply();
            RenderTexture.active = previous;
            return copy;
        }

        static double MeanDifference(Texture2D a, Texture2D b) {
            Color32[] pa = a.GetPixels32(), pb = b.GetPixels32();
            Assert.AreEqual(pa.Length, pb.Length);
            double sum = 0.0;
            for (int i = 0; i < pa.Length; i++) {
                sum += Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b);
            }
            return sum / (3.0 * 255.0 * pa.Length);
        }

        // ---- tests ----

        [UnityTest]
        public IEnumerator Page_ShowsTheCache_AndAViewAtRestIsNotDrawnAgain() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            foreach (string name in new[] { "MandelbrotGPU", "JuliaGPU" }) {
                Component fractal = Find(name);
                if (!fractal.gameObject.activeInHierarchy) continue;
                yield return Rest(fractal);
                var image = fractal.GetComponent<RawImage>();
                Assert.AreEqual(ViewCache.ShaderName, image.material.shader.name, name + ": the image shows the cache");
                Assert.AreNotEqual(ViewCache.ShaderName, Get<Material>(fractal, "FractalMaterial").shader.name);
                ViewCache cache = Cache(fractal);
                Assert.AreEqual(cache.Shown, image.material.GetTexture("_CacheTex"));
                Assert.Greater(cache.Width, 16, name + ": width of the picture");
                Assert.Greater(cache.Height, 16, name + ": height of the picture");
                int draws = cache.Draws;
                Assert.Greater(draws, 0);
                yield return Frames(30);
                Assert.AreEqual(draws, cache.Draws, name + ": 30 frames at rest give no draw");
                Assert.IsTrue(Complete(fractal));
            }
        }

        [UnityTest]
        public IEnumerator AViewThatIsNotActive_KeepsNoTextures_AndDrawsAgainWhenActive() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component fractal = Find("MandelbrotGPU");
            yield return Rest(fractal);
            var image = fractal.GetComponent<RawImage>();
            ViewCache cache = Cache(fractal);
            var texture = (RenderTexture)cache.Shown;
            Assert.IsTrue(texture.IsCreated());

            fractal.gameObject.SetActive(false);
            Assert.IsNull(Cache(fractal), "a view that is not active has no cache");
            Assert.AreEqual(ViewCache.Phase.Empty, cache.State);
            Assert.IsNull(cache.Shown);
            Assert.IsFalse(texture.IsCreated(), "the texture of the picture is released");
            Assert.AreSame(Get<Material>(fractal, "FractalMaterial"), image.material, "the image has the fractal material again");
            yield return null;

            fractal.gameObject.SetActive(true);
            yield return Rest(fractal);
            Assert.AreEqual(ViewCache.ShaderName, image.material.shader.name, "the active view shows the cache again");
            Assert.Greater(Cache(fractal).Draws, 0);
        }

        [UnityTest]
        public IEnumerator SmoothMovement_ComesToRest_AndThenNothingIsDrawn() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component fractal = Find("MandelbrotGPU");
            Component camera = Camera(fractal);
            yield return Rest(fractal);
            ViewCache cache = Cache(fractal);
            int before = cache.Draws;

            Call(camera, "SetZoom", 1.0);           // the smooth movement goes there, 5 % of the rest for each frame
            int frames = 0;
            yield return null;
            Assert.AreNotEqual(1.0, (double)Call(camera, "GetDisplayedZoom"), "the movement is smooth");
            while ((double)Call(camera, "GetDisplayedZoom") != 1.0 && frames < 1000) {
                frames++;
                yield return null;
            }
            Assert.AreEqual(1.0, (double)Call(camera, "GetDisplayedZoom"), "the view shows its target exactly");
            // 0.95 ^ n < 1e-4: about 180 frames. Without the rule the view needs more than 700 frames.
            Assert.Less(frames, 300, "frames until the view is at rest");
            Assert.Greater(cache.Draws, before + 20, "the movement was drawn");
            yield return null;
            int draws = cache.Draws;
            yield return Frames(30);
            Assert.AreEqual(draws, cache.Draws, "at rest after the movement");
        }

        [UnityTest]
        public IEnumerator AChangeOfTheView_IsDrawnOneTime() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component fractal = Find("MandelbrotGPU");
            Component camera = Camera(fractal);
            yield return Rest(fractal);
            ViewCache cache = Cache(fractal);

            int draws = cache.Draws;
            Call(camera, "SetPosition", 0.3, 0.1);
            Call(camera, "SnapToTarget");
            yield return Frames(5);
            Assert.AreEqual(draws + 1, cache.Draws, "a new centre");

            draws = cache.Draws;
            Call(camera, "SetZoom", 0.5);
            Call(camera, "SnapToTarget");
            yield return Frames(5);
            Assert.AreEqual(draws + 1, cache.Draws, "a new size");

            draws = cache.Draws;
            Call(fractal, "UpdateIterations", 250);
            yield return Frames(5);
            Assert.AreEqual(draws + 1, cache.Draws, "new iterations");

            draws = cache.Draws;
            Call(fractal, "UpdateColormap", "Smooth Rainbow");
            yield return Frames(5);
            Assert.AreEqual(draws + 1, cache.Draws, "a new palette");

            // The visible part of the square view.
            var image = fractal.GetComponent<RawImage>();
            Rect crop = image.uvRect;
            draws = cache.Draws;
            image.uvRect = new Rect(crop.x + 0.01f, crop.y, crop.width - 0.02f, crop.height);
            yield return null;
            Assert.AreEqual(draws + 1, cache.Draws, "a new visible part");
            image.uvRect = crop;
            yield return null;
        }

        [UnityTest]
        public IEnumerator ANewSeed_DrawsTheJuliaView_AndNotTheMandelbrotView() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component mandel = Find("MandelbrotGPU"), julia = Find("JuliaGPU");
            if (!julia.gameObject.activeInHierarchy) Assert.Ignore("this layout has no Julia view");
            yield return Rest(mandel);
            yield return Rest(julia);
            int mandelDraws = Cache(mandel).Draws, juliaDraws = Cache(julia).Draws;
            Call(julia, "UpdateSeed", -0.4f, 0.6f);
            yield return Rest(julia);
            Assert.Greater(Cache(julia).Draws, juliaDraws, "the Julia view has a new picture");
            Assert.AreEqual(mandelDraws, Cache(mandel).Draws, "the Mandelbrot view did not change");
        }

        [UnityTest]
        public IEnumerator ACostlyView_ShowsAPreview_AndThenTheCompletePictureInStrips() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component fractal = Find("MandelbrotGPU");
            Component camera = Camera(fractal);
            yield return Rest(fractal);
            ViewCache cache = Cache(fractal);
            var settings = Get<Fractal2DSettings>(fractal, "Settings");
            // A budget of 1/8 of the picture for one frame: this view is costly now.
            cache.Budget.UnitsPerFrame = ViewCacheBudget.Units((double)cache.Width * cache.Height, settings) / 8.0;

            int previews = cache.PreviewDraws, strips = cache.StripDraws, full = cache.FullDraws;
            Call(camera, "SetPosition", 0.2, 0.05);
            Call(camera, "SnapToTarget");
            yield return Frames(2);
            Assert.AreEqual(previews + 1, cache.PreviewDraws, "the change gives one preview");
            Assert.AreEqual(full, cache.FullDraws);
            Assert.Less(cache.PreviewWidth, cache.Width / 2);

            float start = Time.realtimeSinceStartup;
            while (!Complete(fractal) && Time.realtimeSinceStartup - start < 10f) yield return null;
            Assert.IsTrue(Complete(fractal), "the complete picture comes after the preview");
            Assert.GreaterOrEqual(cache.StripDraws - strips, 8, "in strips, one for each frame");
            Assert.AreEqual(previews + 1, cache.PreviewDraws);
            Assert.AreEqual(full, cache.FullDraws);

            int draws = cache.Draws;
            yield return Frames(30);
            Assert.AreEqual(draws, cache.Draws, "at rest");
        }

        // The layout of the page places the views late in the frame. The cache must draw after it: a view that
        // appears or changes its size shows the cache with its new rectangle in the same frame.
        // A test goes on before the LateUpdate of a frame, so it sees the views as the frame before rendered them.
        [UnityTest]
        public IEnumerator AChangeOfTheLayout_IsInThePictureOfTheSameFrame() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component mandel = Find("MandelbrotGPU"), julia = Find("JuliaGPU");
            yield return Rest(mandel);
            Component shell = Find("YAFE.UI.Toolkit.ToolkitShell");
            ViewCacheBudget budget = Cache(mandel).Budget;
            foreach (string mode in new[] { "Julia", "Mandelbrot", "Julia", "Mandelbrot" }) {
                Vector2 before = ScreenSize(mandel) + 10000f * ScreenSize(julia);
                Call(shell, "Command", "mode " + mode);
                bool changed = false;
                for (int frame = 1; frame <= 12; frame++) {
                    yield return null;
                    changed |= (ScreenSize(mandel) + 10000f * ScreenSize(julia) - before).magnitude > 1f;
                    foreach (Component view in new[] { mandel, julia }) {
                        Vector2 size = ScreenSize(view);
                        if (size.x < 1f || size.y < 1f) continue;           // hidden
                        string where = "mode " + mode + ", frame " + frame + ", " + view.GetType().Name;
                        var image = view.GetComponent<RawImage>();
                        ViewCache cache = Cache(view);
                        Assert.IsNotNull(cache, where + ": the view shows its cache");
                        Assert.AreEqual(size.x, cache.Width, 2f, where + ": width of the picture");
                        Assert.AreEqual(size.y, cache.Height, 2f, where + ": height of the picture");
                        Vector4 st = image.material.GetVector("_CacheST");
                        float x0 = image.uvRect.xMin * st.x + st.z, x1 = image.uvRect.xMax * st.x + st.z;
                        float texel = 1.01f / cache.Shown.width;
                        Assert.GreaterOrEqual(x0, -texel, where + ": left edge in the picture");
                        Assert.LessOrEqual(x1, cache.ShownPart.x + texel, where + ": right edge in the picture");
                    }
                }
                Assert.IsTrue(changed, "mode " + mode + " changes the layout");
            }

            // A wide window hides the view that is not chosen with a scale of zero. (The screen of the tests is small:
            // there the other view gets small.) When the layout shows it again, it has its cache in that frame.
            Component layout = Find("YAFE.UI.ResponsiveLayout");
            mandel.transform.localScale = Vector3.zero;
            yield return Frames(3);
            Assert.IsNull(Cache(mandel), "a hidden view has no cache");
            Call(layout, "MarkDirty");
            yield return null;
            Assert.Greater(ScreenSize(mandel).x, 1f, "the layout shows the view again");
            Assert.IsNotNull(Cache(mandel), "the view shows its cache in the first frame");
            Assert.AreSame(budget, Cache(mandel).Budget, "a view that was hidden keeps what its budget learnt");
        }

        // The size of a view on the screen in pixels.
        static Vector2 ScreenSize(Component view) {
            var image = view.GetComponent<RawImage>();
            Canvas canvas = image.canvas.rootCanvas;
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Rect r = image.GetPixelAdjustedRect();
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, view.transform.TransformPoint(new Vector3(r.xMin, r.yMin, 0f)));
            Vector2 c = RectTransformUtility.WorldToScreenPoint(cam, view.transform.TransformPoint(new Vector3(r.xMax, r.yMax, 0f)));
            return c - a;
        }

        [UnityTest]
        public IEnumerator PaletteCycling_DrawsANewPictureForEachFrame() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component fractal = Find("MandelbrotGPU");
            yield return Rest(fractal);
            Call(fractal, "UpdateColormap", "Smooth Rainbow");
            Call(fractal, "SetPalette", 0f, 0.03f, 0.3f);
            yield return Frames(3);
            ViewCache cache = Cache(fractal);
            int draws = cache.Draws;
            Texture2D first = Read((RenderTexture)cache.Shown);
            yield return new WaitForSecondsRealtime(0.4f);
            yield return Frames(3);
            Assert.GreaterOrEqual(cache.Draws - draws, 3, "a draw for each frame");
            Texture2D second = Read((RenderTexture)cache.Shown);
            Assert.Greater(MeanDifference(first, second), 0.01, "the colours of the picture moved with the time");

            Call(fractal, "SetPalette", 0f, 0.03f, 0f);
            yield return Frames(3);
            draws = cache.Draws;
            yield return Frames(10);
            Assert.AreEqual(draws, cache.Draws, "no cycling: at rest");
        }

        // The picture on the screen with the cache against the direct drawing of before, through a camera of
        // 1280 x 800 pixels (the batch-mode editor does not present a Screen Space Overlay canvas).
        [UnityTest]
        public IEnumerator Screen_WithTheCache_IsTheScreenOfTheDirectDrawing() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return AppScene.Open(AppScene.Gpu2D);
            Component fractal = Find("MandelbrotGPU");
            Component camera = Camera(fractal);
            var image = fractal.GetComponent<RawImage>();
            Canvas canvas = image.canvas.rootCanvas;

            const int w = 1280, h = 800;
            var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.Create();
            var go = new GameObject("YAFE test UI camera");
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.magenta;
            cam.orthographic = true;
            cam.targetTexture = target;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 10f;
            try {
                // A view with detail that is not symmetric.
                Call(camera, "SetZoom", 0.6);
                Call(camera, "SetPosition", 0.7, -0.3);
                Call(camera, "SnapToTarget");
                yield return Frames(5);
                yield return Rest(fractal);
                // The Julia view can be over a part of the Mandelbrot view: it must be at rest too.
                Component julia = Find("JuliaGPU");
                if (julia.gameObject.activeInHierarchy) yield return Rest(julia);
                yield return Frames(3);
                ViewCache cache = Cache(fractal);
                Assert.AreEqual(ViewCache.ShaderName, image.material.shader.name);

                // The rectangle that the image draws (the canvas of the scene is "pixel perfect").
                Rect drawn = image.GetPixelAdjustedRect();
                Transform t = image.rectTransform;
                Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, t.TransformPoint(new Vector3(drawn.xMin, drawn.yMin, 0f)));
                Vector2 c = RectTransformUtility.WorldToScreenPoint(cam, t.TransformPoint(new Vector3(drawn.xMax, drawn.yMax, 0f)));
                // The whole pixels inside the view, one pixel away from its edges.
                int x0 = Mathf.Clamp(Mathf.CeilToInt(a.x) + 1, 0, w), x1 = Mathf.Clamp(Mathf.FloorToInt(c.x) - 1, 0, w);
                int y0 = Mathf.Clamp(Mathf.CeilToInt(a.y) + 1, 0, h), y1 = Mathf.Clamp(Mathf.FloorToInt(c.y) - 1, 0, h);
                Assert.Greater(x1 - x0, 100, "width of the view on the screen");
                Assert.Greater(y1 - y0, 100, "height of the view on the screen");
                // The cache has the pixels of this screen.
                Assert.AreEqual(Mathf.CeilToInt(c.x - 0.01f) - Mathf.FloorToInt(a.x + 0.01f), cache.Width, "width of the picture");
                Assert.AreEqual(Mathf.CeilToInt(c.y - 0.01f) - Mathf.FloorToInt(a.y + 0.01f), cache.Height, "height of the picture");

                Canvas.ForceUpdateCanvases();
                cam.Render();
                Texture2D cached = Read(target);

                UseViewCache(false);
                yield return Frames(3);
                Assert.IsNull(Cache(fractal), "no cache");
                Assert.AreEqual(Get<Material>(fractal, "FractalMaterial"), image.material, "the image shows the fractal material");
                Canvas.ForceUpdateCanvases();
                cam.Render();
                Texture2D direct = Read(target);

                Color32[] pc = cached.GetPixels32(), pd = direct.GetPixels32();
                int same = 0, total = 0;
                var colours = new HashSet<int>();
                for (int y = y0; y < y1; y++) {
                    for (int x = x0; x < x1; x++) {
                        Color32 p = pc[y * w + x], q = pd[y * w + x];
                        total++;
                        if (Math.Abs(p.r - q.r) <= 2 && Math.Abs(p.g - q.g) <= 2 && Math.Abs(p.b - q.b) <= 2) same++;
                        colours.Add((q.r >> 3) << 10 | (q.g >> 3) << 5 | (q.b >> 3));
                    }
                }
                double percent = 100.0 * same / total;
                Debug.Log("[ViewCachePlayModeTests] screen with the cache against the direct drawing: " + percent.ToString("F3") +
                          " % of " + total + " pixels are equal; " + colours.Count + " colours");
                string dir = Environment.GetEnvironmentVariable("YAFE_DEEPZOOM_OUT");
                if (!string.IsNullOrEmpty(dir)) {
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "screen_cache.png"), cached.EncodeToPNG());
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "screen_direct.png"), direct.EncodeToPNG());
                }
                Assert.Greater(colours.Count, 20, "the view has a picture");
                Assert.GreaterOrEqual(percent, 99.0, "bar 1 of section 14");

                // And back to the cache.
                UseViewCache(true);
                yield return Frames(3);
                Assert.IsNotNull(Cache(fractal));
                Assert.AreEqual(ViewCache.ShaderName, image.material.shader.name);
            } finally {
                UseViewCache(true);
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.worldCamera = null;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(target);
            }
        }
    }
}
