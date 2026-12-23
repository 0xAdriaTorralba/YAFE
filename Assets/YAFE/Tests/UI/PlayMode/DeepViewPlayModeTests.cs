using System;
using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using YAFE.GPU.TestShared;
using YAFE.Input;
using YAFE.Numerics;
using YAFE.UI;

namespace YAFE.Tests.UI.PlayMode {

    // A deep view on the GPU page (docs/deep-zoom/DESIGN.md, section 8): a link with a centre of 45 digits opens
    // the view with all its digits, the link of the page gives them back, a gesture moves the view exactly, and
    // the zoom stops at the depth that the fractal can draw.
    // The scene classes live in Assembly-CSharp, so they are reached by name and reflection.
    public class DeepViewPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // The branch point of the top spiral (point 3 of the deep zoom bar).
        const string X = "-0.101096363845622161025785445738312565463805443";
        const string Y = "0.956286510809141500771096057730147435809833337";
        const string DeepLink = "v=1&t=gpu2d&mx=" + X + "&my=" + Y + "&mz=1e-30&it=500";

        // A point in the seahorse valley (point 2 of the deep zoom bar). In a view of 1e-30 each pixel leaves between
        // iteration 2980 and iteration 3698 (the reference calculation of the bar, radius 2).
        const string SeahorseX = "-0.776610592599701856564039502552994749328170321";
        const string SeahorseY = "0.134608961675028166056737270233057809541187496";
        const string ManyIterationsLink = "v=1&t=gpu2d&mx=" + SeahorseX + "&my=" + SeahorseY + "&mz=1e-30&it=5000";

        // The dust point of the bar of the Julia sets (docs/deep-zoom/DESIGN.md, section 15), for the seed
        // (-0.8, 0.156). In a view of 1e-20 the pixels leave between iteration 718 and iteration 2774.
        const string JuliaX = "-0.527503124528051084621402242574265630187838625";
        const string JuliaY = "0.075912179483787049024250523609901044905564183";
        const string JuliaLink = "v=1&t=gpu2d&w=j&cr=-0.8&ci=0.156&jx=" + JuliaX + "&jy=" + JuliaY + "&jz=1e-20&it=5000";

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void TearDown() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
        }

        // ---- helpers ----

        static DeepNumber D(string text) {
            Assert.IsTrue(DeepNumber.TryParse(text, out DeepNumber d), text);
            return d;
        }

        static double Diff(DeepNumber a, DeepNumber b) { return a.Subtract(b).ToDouble(); }

        static IEnumerator OpenWithLink(string hash, Action<Component> done) {
            ViewLinkBridge.SetStartupHash(hash);
            SceneManager.LoadScene(SceneName);
            yield return null;
            Component controller = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 30f) {
                var go = GameObject.Find("YAFE View Link");
                controller = go != null ? go.GetComponent("ViewLinkController") : null;
                if (controller != null && Get<int>(controller, "AppliedCount") >= 1) break;
                yield return null;
            }
            Assert.IsNotNull(controller, "ViewLinkController was not created");
            Assert.GreaterOrEqual(Get<int>(controller, "AppliedCount"), 1, "the link was not applied within 30 s");
            done(controller);
        }

        static IEnumerator ApplyLink(Component controller, string hash) {
            int before = Get<int>(controller, "AppliedCount");
            Call(controller, "OnHashChanged", hash);
            float start = Time.realtimeSinceStartup;
            while (Get<int>(controller, "AppliedCount") == before && Time.realtimeSinceStartup - start < 10f) yield return null;
            Assert.Greater(Get<int>(controller, "AppliedCount"), before, "the link was not applied: " + hash);
            for (int i = 0; i < 3; i++) yield return null;
        }

        static T Get<T>(object target, string name) {
            var type = target.GetType();
            var p = type.GetProperty(name, Any);
            if (p != null) return (T)p.GetValue(target);
            var f = type.GetField(name, Any);
            Assert.IsNotNull(f, type.Name + "." + name + " not found");
            return (T)f.GetValue(target);
        }

        static object Call(object target, string name, params object[] args) {
            foreach (var m in target.GetType().GetMethods(Any)) {
                if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(target, args);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        static Component Find(string typeName) {
            var type = Type.GetType(typeName + ", Assembly-CSharp");
            Assert.IsNotNull(type, typeName + " type not found");
            var found = UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include);
            Assert.IsNotEmpty(found, typeName + " not found in the scene");
            return (Component)found[0];
        }

        static string ActivePage() {
            return Get<object>(Find("YAFE.UI.ResponsiveLayout"), "ActivePage").ToString();
        }

        static IEnumerator WaitForHash(Func<string, bool> condition, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (!condition(ViewLinkBridge.GetHash()) && Time.realtimeSinceStartup - start < timeout) yield return null;
        }

        static DeepNumber CentreX(Component camera) { return (DeepNumber)Call(camera, "GetCentreX"); }
        static DeepNumber CentreY(Component camera) { return (DeepNumber)Call(camera, "GetCentreY"); }

        // The Mandelbrot view of the GPU page and its camera, when the device has the perturbation path.
        static void DeepPage(out Component fractal, out Component camera) {
            Assert.AreEqual("Gpu2D", ActivePage());
            fractal = Find("MandelbrotGPU");
            camera = fractal.GetComponent("CameraMovementController");
            Assert.IsNotNull(camera, "camera of the Mandelbrot view");
            if (Get<double>(fractal, "MinZoom") > 1e-20) Assert.Ignore("this device has no float textures: no perturbation path");
        }

        // The gesture code talks to the view through this object.
        static object GestureTarget(Component fractal, Component camera) {
            var type = Type.GetType("YAFE.Input.GpuViewTarget, Assembly-CSharp");
            Assert.IsNotNull(type, "GpuViewTarget");
            return Activator.CreateInstance(type, camera, Find("InterfaceControllerGPU"), fractal);
        }

        // The picture that the material of the page draws now, and how many colours it has.
        static Texture2D Picture(Component fractal, int size, out int colours) {
            var material = Get<Material>(fractal, "material");
            Assert.IsNotNull(material, "material of the page");
            var target = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var picture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try {
                Graphics.Blit(null, target, material);
                RenderTexture.active = target;
                picture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                picture.Apply();
            } finally {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(target);
            }
            var seen = new System.Collections.Generic.HashSet<int>();
            foreach (Color32 c in picture.GetPixels32()) seen.Add((c.r >> 2) << 12 | (c.g >> 2) << 6 | (c.b >> 2));
            colours = seen.Count;
            return picture;
        }

        static void Save(Texture2D picture, string name) {
            string dir = Environment.GetEnvironmentVariable("YAFE_DEEPZOOM_OUT");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name), picture.EncodeToPNG());
        }

        // ---- tests ----

        [UnityTest]
        public IEnumerator DeepLink_OpensTheViewWithAllItsDigits_AndThePageGivesThemBack() {
            GpuTestGuard.RequireGraphicsDevice();
            Component controller = null;
            yield return OpenWithLink(DeepLink, c => controller = c);
            for (int i = 0; i < 5; i++) yield return null;
            DeepPage(out Component fractal, out Component camera);

            Assert.AreEqual(1e-30, (double)Call(camera, "GetZoom"), "the view is 1e-30 wide");
            Assert.AreEqual(1e-30, (double)Call(camera, "GetDisplayedZoom"), "a link shows its view at once");
            Assert.AreEqual(1e-32, Get<double>(camera, "MinZoomNow"));
            Assert.AreEqual(ViewLink.MinGpuZoom, Get<double>(camera, "MinZoomNow"), "the limit of the link is the limit of the page");
            Assert.IsTrue(CentreX(camera) == D(X), "the centre has the 45 digits of the link: " + CentreX(camera));
            Assert.IsTrue(CentreY(camera) == D(Y), "the centre has the 45 digits of the link: " + CentreY(camera));
            Assert.IsNotNull(Get<DeepNumber>(camera, "OriginX"), "a deep view has an origin");
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"), "the perturbation path draws the view");
            Assert.AreEqual(500, Get<int>(Get<object>(fractal, "Settings"), "iterations"));
            // As doubles the values are the rounded centre, as before.
            Assert.AreEqual(-D(X).ToDouble(), (double)Call(camera, "GetPositionX"), 1e-15);
            Assert.AreEqual(-D(Y).ToDouble(), (double)Call(camera, "GetPositionY"), 1e-15);

            // The link of the page: the same view, with the digits that a view of this size needs.
            yield return WaitForHash(h => h.Contains("mz=1E-30"), 5f);
            string hash = ViewLinkBridge.GetHash();
            StringAssert.StartsWith("v=1&t=gpu2d", hash);
            Assert.IsTrue(ViewLink.TryDecode(hash, out ViewLinkState state), hash);
            Assert.AreEqual(1e-30, state.mz, hash);
            Assert.IsNotNull(state.mxDeep, hash);
            Assert.IsNotNull(state.myDeep, hash);
            Assert.LessOrEqual(Math.Abs(Diff(state.mxDeep, D(X))), 1e-37, hash);
            Assert.LessOrEqual(Math.Abs(Diff(state.myDeep, D(Y))), 1e-37, hash);

            // The picture of the page is a picture of the spiral, not one colour and not blocks.
            Texture2D picture = Picture(fractal, 512, out int colours);
            Save(picture, "page_spiral_1e-30.png");
            Assert.Greater(colours, 40, "the deep view looks empty");

            // The page link opens the same view again (a pasted link, a bookmark).
            Call(camera, "SetPosition", 0.0, 0.0);
            Call(camera, "SetZoom", 2.0);
            yield return null;
            Assert.IsNull(Get<DeepNumber>(camera, "OriginX"), "the start view has no origin");
            // The controller does not apply the link that it wrote itself: wait until the link is that of the start view.
            yield return WaitForHash(h => h.Contains("mz=2&"), 5f);
            StringAssert.Contains("mx=0&my=0&mz=2&", ViewLinkBridge.GetHash());
            yield return ApplyLink(controller, hash);
            Assert.AreEqual(1e-30, (double)Call(camera, "GetZoom"));
            Assert.LessOrEqual(Math.Abs(Diff(CentreX(camera), D(X))), 1e-37);
            Assert.LessOrEqual(Math.Abs(Diff(CentreY(camera), D(Y))), 1e-37);
            yield return WaitForHash(h => h == hash, 5f);
            Assert.AreEqual(hash, ViewLinkBridge.GetHash(), "the link of a view that came from a link is the same text");
        }

        [UnityTest]
        public IEnumerator Gesture_MovesADeepViewExactly_AndTheZoomHasItsLimits() {
            GpuTestGuard.RequireGraphicsDevice();
            Component controller = null;
            yield return OpenWithLink(DeepLink, c => controller = c);
            for (int i = 0; i < 5; i++) yield return null;
            DeepPage(out Component fractal, out Component camera);
            object target = GestureTarget(fractal, camera);

            // A drag by a quarter of the view to the right and an eighth down.
            var w = (ViewWindow)Call(target, "GetWindow");
            Assert.IsTrue(w.HasOrigin);
            Assert.AreEqual(0.5e-30, w.hx, 1e-44);
            DeepNumber x0 = CentreX(camera), y0 = CentreY(camera);
            var moved = (ViewWindow)Call(target, "ClampWindow", GestureMath.PanBy(w, 0.25, -0.125));
            Call(target, "SetWindow", moved, false);
            yield return null;
            Assert.AreEqual(-0.25e-30, Diff(CentreX(camera), x0), 1e-42, "a quarter of 1e-30");
            Assert.AreEqual(0.125e-30, Diff(CentreY(camera), y0), 1e-42);
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"));

            // Values that are not numbers do not change the view.
            DeepNumber x1 = CentreX(camera), y1 = CentreY(camera);
            Call(camera, "SetZoom", double.NaN);
            Call(camera, "SetPosition", double.NaN, 0.0);
            Call(camera, "SetPosition", 0.0, double.PositiveInfinity);
            yield return null;
            Assert.AreEqual(1e-30, (double)Call(camera, "GetZoom"));
            Assert.IsTrue(CentreX(camera) == x1);
            Assert.IsTrue(CentreY(camera) == y1);
            Assert.AreSame(CentreX(camera), CentreX(camera), "a view that does not move gives the same number object");

            // A zoom about a point that is not the centre: that point stays.
            w = (ViewWindow)Call(target, "GetWindow");
            DeepNumber pivot = w.DeepCentreX.Add(w.hx * (2.0 * 0.8 - 1.0));
            var zoomed = (ViewWindow)Call(target, "ClampWindow", GestureMath.ZoomAbout(w, 8.0, 0.8, 0.3));
            Call(target, "SetWindow", zoomed, false);
            yield return null;
            w = (ViewWindow)Call(target, "GetWindow");
            Assert.AreEqual(0.0625e-30, w.hx, 1e-44);
            Assert.AreEqual(0.0, Diff(w.DeepCentreX.Add(w.hx * (2.0 * 0.8 - 1.0)), pivot), 1e-42);

            // The smallest view of this fractal is 1e-32 wide.
            Call(target, "SetWindow", (ViewWindow)Call(target, "ClampWindow", GestureMath.ZoomAbout(w, 1e6, 0.5, 0.5)), false);
            yield return null;
            Assert.AreEqual(1e-32, (double)Call(camera, "GetZoom"), 1e-44);
            Call(camera, "SetZoom", 1e-40);
            yield return null;
            yield return null;
            Assert.AreEqual(1e-32, (double)Call(camera, "GetZoom"), 1e-44, "the camera stops at 1e-32");

            // A long zoom out: above a width of 1e-9 a double holds the centre, and the view has no origin.
            w = (ViewWindow)Call(target, "GetWindow");
            Call(target, "SetWindow", (ViewWindow)Call(target, "ClampWindow", GestureMath.ZoomAbout(w, 1e-27, 0.5, 0.5)), false);
            yield return null;
            Assert.AreEqual(1e-5, (double)Call(camera, "GetZoom"), 1e-17);
            Assert.IsNull(Get<DeepNumber>(camera, "OriginX"));
            Assert.IsNull(Get<DeepNumber>(camera, "OriginY"));
            Assert.IsFalse(Get<bool>(fractal, "PerturbationActive"));
            Assert.AreEqual(-D(X).ToDouble(), (double)Call(camera, "GetPositionX"), 1e-15, "the same place");
            Assert.AreEqual(-D(Y).ToDouble(), (double)Call(camera, "GetPositionY"), 1e-15);
            yield return WaitForHash(h => h.Contains("mz=1E-05"), 5f);
            Assert.IsTrue(ViewLink.TryDecode(ViewLinkBridge.GetHash(), out ViewLinkState state), ViewLinkBridge.GetHash());
            Assert.IsNull(state.mxDeep, "a view that a double holds has the link of before: " + ViewLinkBridge.GetHash());
            Assert.AreEqual(D(X).ToDouble(), state.mx.Value, 1e-15);

            // A fractal that the perturbation path does not draw stops at 1e-13, also when a link asks for more.
            yield return ApplyLink(controller, "v=1&t=gpu2d&fam=Burning%20Ship&mx=" + X + "&my=" + Y + "&mz=1e-30");
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual("Burning Ship", Get<string>(Get<object>(fractal, "Settings"), "family"));
            Assert.AreEqual(1e-13, Get<double>(camera, "MinZoomNow"));
            Assert.AreEqual(1e-13, (double)Call(camera, "GetZoom"), 1e-25);
            Assert.IsFalse(Get<bool>(fractal, "PerturbationActive"));
            Assert.IsTrue(Get<bool>(fractal, "DeepZoomActive"), "double-single draws it");
        }

        // A link without a part of the centre (typed by hand: the page writes mx, my and mz together) keeps the
        // digits of that part of a deep view.
        [UnityTest]
        public IEnumerator LinkWithoutAPartOfTheCentre_KeepsTheDigitsOfADeepView() {
            GpuTestGuard.RequireGraphicsDevice();
            Component controller = null;
            yield return OpenWithLink(DeepLink, c => controller = c);
            for (int i = 0; i < 5; i++) yield return null;
            DeepPage(out Component fractal, out Component camera);

            yield return ApplyLink(controller, "v=1&t=gpu2d&mz=1e-31");
            Assert.AreEqual(1e-31, (double)Call(camera, "GetZoom"));
            Assert.IsTrue(CentreX(camera) == D(X), "only the size changed: " + CentreX(camera));
            Assert.IsTrue(CentreY(camera) == D(Y), "only the size changed: " + CentreY(camera));

            // One part with the digits of a double, the other part not in the link.
            yield return ApplyLink(controller, "v=1&t=gpu2d&mx=-0.101096363845622");
            Assert.AreEqual(1e-31, (double)Call(camera, "GetZoom"));
            Assert.IsTrue(CentreX(camera) == DeepNumber.FromDouble(-0.101096363845622),
                          "a part with the digits of a double is that double: " + CentreX(camera));
            Assert.IsTrue(CentreY(camera) == D(Y), "the part that is not in the link stays: " + CentreY(camera));

            // A link that makes the view wide again: a view that a double holds, as before.
            yield return ApplyLink(controller, "v=1&t=gpu2d&mz=0.5");
            Assert.AreEqual(0.5, (double)Call(camera, "GetZoom"));
            Assert.IsNull(Get<DeepNumber>(camera, "OriginX"));
            Assert.AreEqual(0.101096363845622, (double)Call(camera, "GetPositionX"), 1e-15);
            Assert.AreEqual(-D(Y).ToDouble(), (double)Call(camera, "GetPositionY"), 1e-15);
        }

        // The view that the page draws now: its centre with all the digits and its size.
        static void Drawn(Component fractal, out DeepNumber x, out DeepNumber y, out double size) {
            object s = Get<object>(fractal, "Settings");
            DeepNumber ox = Get<DeepNumber>(s, "originX"), oy = Get<DeepNumber>(s, "originY");
            x = (ReferenceEquals(ox, null) ? DeepNumber.Zero : ox).Add(-Get<double>(s, "panX"));
            y = (ReferenceEquals(oy, null) ? DeepNumber.Zero : oy).Add(-Get<double>(s, "panY"));
            size = Get<double>(s, "zoom");
        }

        // Smooth movement: the drawn view goes to the target view by 5 % of the rest in each frame. The origin of
        // the camera changes, disappears and appears during that movement, and the drawn view does not jump.
        // The last step puts the view on its target, from 1e-4 of the view size at most
        // (CameraMovementController.RestFraction; docs/deep-zoom/DESIGN.md, section 14).
        [UnityTest]
        public IEnumerator SmoothMovement_ADeepViewDoesNotJump_WhenTheOriginChanges() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return OpenWithLink(DeepLink, c => { });
            for (int i = 0; i < 5; i++) yield return null;
            DeepPage(out Component fractal, out Component camera);
            object target = GestureTarget(fractal, camera);
            Assert.IsTrue(Get<bool>(camera, "smoothMovement"), "smooth movement is on at the start");

            // 1. A pan of 1600 view widths: the target is more than 2048 half sizes from the origin, so the camera
            //    takes a new origin.
            var w = (ViewWindow)Call(target, "GetWindow");
            DeepNumber originBefore = Get<DeepNumber>(camera, "OriginX");
            Drawn(fractal, out DeepNumber x0, out DeepNumber y0, out double size0);
            Assert.AreEqual(1e-30, size0);
            Call(target, "SetWindow", (ViewWindow)Call(target, "ClampWindow", GestureMath.PanBy(w, 1600.0, 0.0)), true);
            Assert.AreNotSame(originBefore, Get<DeepNumber>(camera, "OriginX"), "the camera has a new origin");
            DeepNumber goalX = CentreX(camera);
            double all = Math.Abs(Diff(goalX, x0));
            Assert.AreEqual(1600e-30, all, 1e-36);
            double rest = all;
            double restFraction = (double)camera.GetType().GetField("RestFraction").GetRawConstantValue();
            Assert.AreEqual(1e-4, restFraction);
            int lastStep = 0;
            for (int frame = 1; frame <= 760; frame++) {
                yield return null;
                Drawn(fractal, out DeepNumber x, out DeepNumber y, out double size);
                double now = Math.Abs(Diff(goalX, x));
                Assert.AreEqual(1e-30, size, "frame " + frame);
                Assert.AreEqual(0.0, Diff(y, y0), 1e-42, "frame " + frame + ": the view moves along x only");
                if (rest > 0.0) {
                    Assert.Less(now, rest, "frame " + frame + ": the view goes to the target");
                    if (now == 0.0) {
                        // The last step: the step of 5 % brought the view within the rest fraction of the size.
                        Assert.LessOrEqual(0.949 * rest, restFraction * size, "frame " + frame + ": the last step is small");
                        lastStep = frame;
                    } else {
                        Assert.GreaterOrEqual(now, 0.949 * rest - 1e-42, "frame " + frame + ": 5 % of the rest, not a jump");
                    }
                }
                rest = now;
            }
            Assert.AreEqual(0.0, rest, "the view is at the target");
            Assert.Greater(lastStep, 300, "the movement was smooth up to its last step");
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"));

            // 2. A zoom out to a width of 1e-3: the origin goes away. The drawn centre stays at the deep centre,
            //    to 1e-6 of the drawn size.
            w = (ViewWindow)Call(target, "GetWindow");
            Call(target, "SetWindow", (ViewWindow)Call(target, "ClampWindow", GestureMath.ZoomAbout(w, 1e-27, 0.5, 0.5)), true);
            Assert.IsNull(Get<DeepNumber>(camera, "OriginX"), "a view of 1e-3 has no origin");
            double last = 1e-30;
            for (int frame = 1; frame <= 300; frame++) {
                yield return null;
                Drawn(fractal, out DeepNumber x, out DeepNumber y, out double size);
                Assert.GreaterOrEqual(size, last, "frame " + frame + ": the view gets wider");
                Assert.LessOrEqual(Math.Abs(Diff(x, goalX)), 1e-6 * size, "frame " + frame + ", size " + size);
                Assert.LessOrEqual(Math.Abs(Diff(y, y0)), 1e-6 * size, "frame " + frame + ", size " + size);
                last = size;
            }
            Assert.AreEqual(1e-3, last, 1e-9);
            Assert.IsNull(Get<DeepNumber>(Get<object>(fractal, "Settings"), "originX"));
            Assert.IsFalse(Get<bool>(fractal, "PerturbationActive"));

            // 3. A zoom in to a width of 1e-12: the origin appears. The drawn centre does not move.
            //    (The view is first put on its target: the last step of a smooth movement can stay one bit away.)
            Call(camera, "SnapToTarget");
            yield return null;
            Drawn(fractal, out DeepNumber x1, out DeepNumber y1, out double size1);
            w = (ViewWindow)Call(target, "GetWindow");
            Call(target, "SetWindow", (ViewWindow)Call(target, "ClampWindow", GestureMath.ZoomAbout(w, 1e9, 0.5, 0.5)), true);
            Assert.IsNotNull(Get<DeepNumber>(camera, "OriginX"), "a view of 1e-12 has an origin");
            last = size1;
            int frames = 0;
            while (last > 1.0001e-12 && frames < 800) {
                yield return null;
                frames++;
                Drawn(fractal, out DeepNumber x, out DeepNumber y, out double size);
                Assert.LessOrEqual(size, last, "frame " + frames + ": the view gets smaller");
                Assert.LessOrEqual(Math.Abs(Diff(x, x1)), 1e-6 * size, "frame " + frames + ", size " + size);
                Assert.LessOrEqual(Math.Abs(Diff(y, y1)), 1e-6 * size, "frame " + frames + ", size " + size);
                last = size;
            }
            Assert.LessOrEqual(last, 1.0001e-12, "the view did not get to its size in 800 frames");
            Assert.Greater(frames, 100, "the movement was smooth, not one step");
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"));
        }

        // The GPU page accepts 10000 iterations (docs/deep-zoom/DESIGN.md, section 13). With the 1000 of before, this
        // view is one colour: no pixel leaves before iteration 2980.
        [UnityTest]
        public IEnumerator DeepLink_WithManyIterations_KeepsThem_AndTheViewShowsItsDetails() {
            GpuTestGuard.RequireGraphicsDevice();
            Component controller = null;
            yield return OpenWithLink(ManyIterationsLink, c => controller = c);
            for (int i = 0; i < 5; i++) yield return null;
            DeepPage(out Component fractal, out Component camera);
            object iterations = Get<object>(Get<object>(Find("FractalParametersListenerGPU"), "Options"), "Iterations");

            Assert.AreEqual(10000, Get<int>(iterations, "Max"));
            Assert.AreEqual(5000, Get<int>(iterations, "Value"), "the page keeps the iterations of the link");
            Assert.AreEqual(5000, Get<int>(Get<object>(fractal, "Settings"), "iterations"));
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"));
            Assert.IsTrue(CentreX(camera) == D(SeahorseX));
            yield return WaitForHash(h => h.Contains("mz=1E-30"), 5f);
            StringAssert.Contains("&it=5000", ViewLinkBridge.GetHash(), "the link of the page has the iterations");

            Texture2D picture = Picture(fractal, 512, out int colours);
            Save(picture, "page_seahorse_1e-30_it5000.png");
            Assert.Greater(colours, 40, "5000 iterations show the details of the view");

            // The limit of before.
            Call(iterations, "Set", 1000);
            yield return null;
            Assert.AreEqual(1000, Get<int>(Get<object>(fractal, "Settings"), "iterations"));
            Picture(fractal, 512, out colours);
            Assert.LessOrEqual(colours, 2, "with 1000 iterations no pixel of this view leaves");

            // A link cannot ask for more than the page has.
            yield return ApplyLink(controller, "v=1&t=gpu2d&mx=" + SeahorseX + "&my=" + SeahorseY + "&mz=1e-30&it=99999");
            Assert.AreEqual(10000, Get<int>(iterations, "Value"));
            Assert.AreEqual(10000, Get<int>(Get<object>(fractal, "Settings"), "iterations"));
        }

        // A deep view of a Julia set (docs/deep-zoom/DESIGN.md, section 15): the link opens the Julia view with all
        // the digits of its centre, the page gives them back, and a new seed puts the view back to its start.
        [UnityTest]
        public IEnumerator DeepLink_OfAJuliaView_OpensTheViewWithAllItsDigits_AndThePageGivesThemBack() {
            GpuTestGuard.RequireGraphicsDevice();
            Component controller = null;
            yield return OpenWithLink(JuliaLink, c => controller = c);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual("Gpu2D", ActivePage());
            Component fractal = Find("JuliaGPU");
            Component camera = fractal.GetComponent("CameraMovementController");
            Assert.IsNotNull(camera, "camera of the Julia view");
            if (Get<double>(fractal, "MinZoom") > 1e-20) Assert.Ignore("this device has no float textures: no perturbation path");

            Assert.AreEqual(1e-20, (double)Call(camera, "GetZoom"), "the view is 1e-20 wide");
            Assert.AreEqual(1e-32, Get<double>(camera, "MinZoomNow"));
            Assert.IsTrue(CentreX(camera) == D(JuliaX), "the centre has the 45 digits of the link: " + CentreX(camera));
            Assert.IsTrue(CentreY(camera) == D(JuliaY), "the centre has the 45 digits of the link: " + CentreY(camera));
            Assert.IsNotNull(Get<DeepNumber>(camera, "OriginX"), "a deep view has an origin");
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"), "the perturbation path draws the view");
            object settings = Get<object>(fractal, "Settings");
            Assert.AreEqual(5000, Get<int>(settings, "iterations"));
            Assert.AreEqual(-0.8f, Get<float>(settings, "seedX"));
            Assert.AreEqual(0.156f, Get<float>(settings, "seedY"));
            object orbit = Get<object>(settings, "Orbit");
            Assert.IsNotNull(orbit, "the deep view has its reference orbits");
            Assert.IsTrue(Get<bool>(orbit, "Julia"));

            // The Mandelbrot view of the page is not a deep view.
            Component mandelbrot = Find("MandelbrotGPU");
            Assert.IsFalse(Get<bool>(mandelbrot, "PerturbationActive"));

            // The link of the page: the same view, with the digits that a view of this size needs.
            yield return WaitForHash(h => h.Contains("jz=1E-20"), 5f);
            string hash = ViewLinkBridge.GetHash();
            StringAssert.StartsWith("v=1&t=gpu2d", hash);
            Assert.IsTrue(ViewLink.TryDecode(hash, out ViewLinkState state), hash);
            Assert.AreEqual(1e-20, state.jz, hash);
            Assert.IsNotNull(state.jxDeep, hash);
            Assert.IsNotNull(state.jyDeep, hash);
            Assert.LessOrEqual(Math.Abs(Diff(state.jxDeep, D(JuliaX))), 1e-27, hash);
            Assert.LessOrEqual(Math.Abs(Diff(state.jyDeep, D(JuliaY))), 1e-27, hash);
            Assert.IsNull(state.mxDeep, hash);
            Assert.AreEqual(-0.8f, (float)state.cr.Value, hash);
            Assert.AreEqual(0.156f, (float)state.ci.Value, hash);

            // The picture of the page is a picture of the set, not one colour and not blocks.
            Texture2D picture = Picture(fractal, 512, out int colours);
            Save(picture, "page_julia_dust_1e-20.png");
            Assert.Greater(colours, 40, "the deep Julia view looks empty");

            // The page link opens the same view again (a pasted link, a bookmark).
            Call(camera, "SetPosition", 0.0, 0.0);
            Call(camera, "SetZoom", 2.0);
            yield return null;
            Assert.IsNull(Get<DeepNumber>(camera, "OriginX"), "the start view has no origin");
            yield return WaitForHash(h => h.Contains("jz=2&"), 5f);
            StringAssert.Contains("jx=0&jy=0&jz=2&", ViewLinkBridge.GetHash());
            yield return ApplyLink(controller, hash);
            Assert.AreEqual(1e-20, (double)Call(camera, "GetZoom"));
            Assert.LessOrEqual(Math.Abs(Diff(CentreX(camera), D(JuliaX))), 1e-27);
            Assert.LessOrEqual(Math.Abs(Diff(CentreY(camera), D(JuliaY))), 1e-27);
            Assert.IsTrue(Get<bool>(fractal, "PerturbationActive"));
            yield return WaitForHash(h => h == hash, 5f);
            Assert.AreEqual(hash, ViewLinkBridge.GetHash(), "the link of a view that came from a link is the same text");

            // The smallest view of the Julia view is 1e-32 wide.
            Call(camera, "SetZoom", 1e-40);
            yield return null;
            yield return null;
            Assert.AreEqual(1e-32, (double)Call(camera, "GetZoom"), 1e-44, "the camera stops at 1e-32");

            // A new seed: the Julia view goes back to its start view, without an origin.
            Call(Find("InterfaceControllerGPU"), "SelectJuliaSeed", 0.0, 1.0);
            yield return null;
            yield return null;
            Assert.AreEqual(2.0, (double)Call(camera, "GetZoom"));
            Assert.IsNull(Get<DeepNumber>(camera, "OriginX"));
            Assert.IsNull(Get<DeepNumber>(camera, "OriginY"));
            Assert.IsFalse(Get<bool>(fractal, "PerturbationActive"));
            Assert.AreEqual(1f, Get<float>(Get<object>(fractal, "Settings"), "seedY"));

            // A fractal that the perturbation path does not draw stops at 1e-13, also when a link asks for more.
            yield return ApplyLink(controller, "v=1&t=gpu2d&fam=Burning%20Ship&cr=-0.8&ci=0.156&jx=" + JuliaX + "&jy=" + JuliaY + "&jz=1e-20");
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(1e-13, Get<double>(camera, "MinZoomNow"));
            Assert.AreEqual(1e-13, (double)Call(camera, "GetZoom"), 1e-25);
            Assert.IsFalse(Get<bool>(fractal, "PerturbationActive"));
            Assert.IsTrue(Get<bool>(fractal, "DeepZoomActive"), "double-single draws it");
        }

        // The page owns the texture of the reference orbit and destroys it with the view.
        [UnityTest]
        public IEnumerator Page_DestroysTheOrbitTexture_WhenTheSceneCloses() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return OpenWithLink(DeepLink, c => { });
            for (int i = 0; i < 5; i++) yield return null;
            DeepPage(out Component fractal, out Component camera);
            object orbit = Get<object>(Get<object>(fractal, "Settings"), "Orbit");
            Assert.IsNotNull(orbit, "the deep view has a reference orbit");
            var texture = Get<Texture2D>(orbit, "Texture");
            Assert.IsTrue(texture != null, "texture of the orbit");
            int builds = Get<int>(orbit, "Builds");
            for (int i = 0; i < 20; i++) yield return null;
            Assert.AreEqual(builds, Get<int>(orbit, "Builds"), "a view that does not move keeps its orbit");

            ViewLinkBridge.SetStartupHash(null);
            SceneManager.LoadScene(SceneName);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.IsTrue(texture == null, "the texture is destroyed with the page");
        }
    }
}
