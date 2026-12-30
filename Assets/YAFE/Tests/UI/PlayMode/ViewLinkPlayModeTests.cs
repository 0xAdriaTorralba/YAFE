using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using YAFE.Compute;
using YAFE.GPU;
using YAFE.GPU.TestShared;
using YAFE.UI;

namespace YAFE.Tests.UI.PlayMode {

    // Opens the app scene with a shared-view link in the (in-memory) URL hash and checks that the link selects its
    // tab and sets the options and views; then checks that the hash follows the view and that a pasted link applies.
    // The scene classes live in Assembly-CSharp, so they are reached by name and reflection.
    public class ViewLinkPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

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
            var found = UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.IsNotEmpty(found, typeName + " not found in the scene");
            return (Component)found[0];
        }

        static string ActivePage() {
            var layout = Find("YAFE.UI.ResponsiveLayout");
            return Get<object>(layout, "ActivePage").ToString();
        }

        static IEnumerator WaitForHash(Func<string, bool> condition, float timeout) {
            float start = Time.realtimeSinceStartup;
            while (!condition(ViewLinkBridge.GetHash()) && Time.realtimeSinceStartup - start < timeout) yield return null;
        }

        // ---- tests ----

        [UnityTest]
        public IEnumerator CpuLinkSelectsTheTabAndSetsOptionsAndViews() {
            string colormap = Colormaps.Names[2];
            string hash = "v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&cr=-0.8&ci=0.156&jx=0.25&jz=1.5&it=250&cm="
                          + Uri.EscapeDataString(colormap);
            Component controller = null;
            yield return OpenWithLink(hash, c => controller = c);

            Assert.AreEqual("Cpu2D", ActivePage());
            var m = Find("MandelbrotCPU");
            var j = Find("JuliaCPU");
            var mrp = Get<object>(m, "rp");
            var jrp = Get<object>(j, "rp");
            var fp = Get<object>(m, "fp");
            Assert.AreEqual(-0.75, Get<double>(mrp, "panX"), 1e-12);
            Assert.AreEqual(0.1, Get<double>(mrp, "panY"), 1e-12);
            Assert.AreEqual(0.05, Get<double>(mrp, "xmax"), 1e-12);
            Assert.AreEqual(-0.8, Get<double>(j, "reZ"), 1e-12);
            Assert.AreEqual(0.156, Get<double>(j, "imZ"), 1e-12);
            Assert.AreEqual(0.25, Get<double>(jrp, "panX"), 1e-12);
            Assert.AreEqual(1.5, Get<double>(jrp, "xmax"), 1e-12);
            Assert.AreEqual(250, Get<int>(fp, "maxIters"));
            Assert.AreEqual(colormap, Get<string>(fp, "colorMap"));
            Assert.AreEqual(colormap, Get<string>(Get<object>(j, "fp"), "colorMap"));

            // The hash now holds the normalised link of the visible view.
            string applied = ViewLinkBridge.GetHash();
            StringAssert.StartsWith("v=1&t=cpu2d", applied);
            StringAssert.Contains("mx=-0.75", applied);
            StringAssert.Contains("it=250", applied);

            // The hash follows the view.
            var ic = Find("InterfaceController");
            Call(ic, "SetViewWindow", m, 0.3, -0.4, 0.125, 0.125);
            yield return WaitForHash(h => h.Contains("mx=0.3&"), 3f);
            StringAssert.Contains("mx=0.3&my=-0.4&mz=0.125", ViewLinkBridge.GetHash());

            // A pasted link is applied at once.
            Call(controller, "OnHashChanged", "v=1&t=cpu2d&mx=-1.25&my=0&mz=0.5&it=120");
            int before = Get<int>(controller, "AppliedCount");
            float start = Time.realtimeSinceStartup;
            while (Get<int>(controller, "AppliedCount") == before && Time.realtimeSinceStartup - start < 10f) yield return null;
            Assert.AreEqual(-1.25, Get<double>(mrp, "panX"), 1e-12);
            Assert.AreEqual(0.5, Get<double>(mrp, "xmax"), 1e-12);
            Assert.AreEqual(120, Get<int>(fp, "maxIters"));
        }

        [UnityTest]
        public IEnumerator LinkWinsOverTheSavedTabAndColormap() {
            PlayerPrefs.SetInt("yafe.tab", 2);
            PlayerPrefs.SetString("yafe.cpu2d.colormap.name", Colormaps.Names[1]);
            PlayerPrefs.Save();
            string colormap = Colormaps.Names[3];
            yield return OpenWithLink("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(colormap), c => { });
            // RememberSettings restores the saved options once the page is ready; give it time to interfere.
            for (int k = 0; k < 30; k++) yield return null;
            Assert.AreEqual("Cpu2D", ActivePage());
            Assert.AreEqual(colormap, Get<string>(Get<object>(Find("MandelbrotCPU"), "fp"), "colorMap"));
        }

        // Audit YF-1: the tab, the colormap and the iterations of a link are not the settings of the user.
        [UnityTest]
        public IEnumerator TheOptionsOfALinkAreNotSavedUntilTheUserChangesThem() {
            GpuTestGuard.RequireGraphicsDevice();
            const string iterationsKey = "yafe.gpu2d.iterations", colormapKey = "yafe.gpu2d.colormap.name", tabKey = "yafe.tab";
            string mine = FractalCatalog.ColorModes2D[1].DisplayName, ofLink = FractalCatalog.ColorModes2D[2].DisplayName;
            PlayerPrefs.SetInt(tabKey, 3);
            PlayerPrefs.SetFloat(iterationsKey, 150f);
            PlayerPrefs.SetString(colormapKey, mine);
            PlayerPrefs.Save();
            Action<string> settingsAreMine = when => {
                Assert.AreEqual(3, PlayerPrefs.GetInt(tabKey), when + ": the tab");
                Assert.AreEqual(150f, PlayerPrefs.GetFloat(iterationsKey), when + ": the iterations");
                Assert.AreEqual(mine, PlayerPrefs.GetString(colormapKey), when + ": the colormap");
            };

            // The link the app opens with.
            Component controller = null;
            yield return OpenWithLink("v=1&t=gpu2d&it=10000&cm=" + Uri.EscapeDataString(ofLink), c => controller = c);
            yield return AppScene.WaitShellRow(AppScene.Gpu2D, "slider:Max Iterations Slider", r => { });
            Assert.AreEqual("Gpu2D", ActivePage());
            Assert.AreEqual(10000f, AppScene.SliderValue(AppScene.Gpu2D, "slider:Max Iterations Slider"), "the view of the link has its iterations");
            Assert.AreEqual(ofLink, AppScene.Choice(AppScene.Gpu2D, "dropdown:Colormap Dropdown"));
            yield return new WaitForSecondsRealtime(0.8f);   // RememberSettings writes a slider value after 0.5 s
            settingsAreMine("after the first link");

            // A link in the open app.
            int before = Get<int>(controller, "AppliedCount");
            Call(controller, "OnHashChanged", "v=1&t=gpu2d&it=9000&cm=" + Uri.EscapeDataString(FractalCatalog.ColorModes2D[3].DisplayName));
            float start = Time.realtimeSinceStartup;
            while (Get<int>(controller, "AppliedCount") == before && Time.realtimeSinceStartup - start < 10f) yield return null;
            Assert.AreEqual(9000f, AppScene.SliderValue(AppScene.Gpu2D, "slider:Max Iterations Slider"));
            yield return new WaitForSecondsRealtime(0.8f);
            settingsAreMine("after the second link");

            // The user changes the iterations: only that is saved.
            AppScene.MoveSlider(AppScene.Gpu2D, "slider:Max Iterations Slider", 700f);
            AppScene.Release(AppScene.Gpu2D, "slider:Max Iterations Slider");
            Assert.AreEqual(700f, PlayerPrefs.GetFloat(iterationsKey));
            Assert.AreEqual(mine, PlayerPrefs.GetString(colormapKey));
            AppScene.Choose(AppScene.Gpu2D, "dropdown:Colormap Dropdown", ofLink);
            Assert.AreEqual(ofLink, PlayerPrefs.GetString(colormapKey), "a colormap that the user chooses is saved");
            AppScene.SelectPage(AppScene.Cpu2D);
            for (int k = 0; k < 5; k++) yield return null;
            Assert.AreEqual(1, PlayerPrefs.GetInt(tabKey), "a tab that the user opens is saved");
        }

        // A link that the open app gets, a bookmark that the user opens: waits until it is applied.
        static IEnumerator Applied(Component controller, Action act, string what) {
            int before = Get<int>(controller, "AppliedCount");
            act();
            float start = Time.realtimeSinceStartup;
            while (Get<int>(controller, "AppliedCount") == before && Time.realtimeSinceStartup - start < 30f) yield return null;
            Assert.Greater(Get<int>(controller, "AppliedCount"), before, what + " was not applied");
        }

        // A bookmark in the list of this scene only: the test does not save the list.
        static IEnumerator OpenABookmark(Component controller, string hash) {
            var type = Type.GetType("YAFE.UI.BookmarkController, Assembly-CSharp");
            Assert.IsNotNull(type, "BookmarkController type not found");
            var bookmarks = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            Assert.IsNotNull(bookmarks, "BookmarkController");
            var bookmark = Get<BookmarkStore>(bookmarks, "Store").Add("A test bookmark", hash, "", 0L);
            Assert.IsNotNull(bookmark, "the bookmark");
            yield return Applied(controller, () => Call(bookmarks, "OpenBookmark", bookmark.id), "the bookmark");
        }

        // Local issue 60. A bookmark is a choice of the user: its iterations and its page become the settings through
        // the change events. With the iterations and the page of a link on the screen, a bookmark with the same
        // iterations on the same page gives no change event.
        [UnityTest]
        public IEnumerator ABookmarkWithTheIterationsAndThePageOfALinkMakesThemTheSettings() {
            const string iterationsKey = "yafe.cpu2d.iterations", tabKey = "yafe.tab";
            PlayerPrefs.SetInt(tabKey, 3);
            PlayerPrefs.SetFloat(iterationsKey, 150f);
            PlayerPrefs.Save();
            Component controller = null;
            yield return OpenWithLink("v=1&t=cpu2d&it=500", c => controller = c);
            Assert.AreEqual("Cpu2D", ActivePage());
            var fp = Get<object>(Find("MandelbrotCPU"), "fp");
            Assert.AreEqual(500, Get<int>(fp, "maxIters"), "the view of the link has its iterations");
            yield return new WaitForSecondsRealtime(0.8f);   // RememberSettings writes a slider value after 0.5 s
            Assert.AreEqual(3, PlayerPrefs.GetInt(tabKey), "the link does not change the saved page");
            Assert.AreEqual(150f, PlayerPrefs.GetFloat(iterationsKey), "the link does not change the saved iterations");

            yield return OpenABookmark(controller, "v=1&t=cpu2d&it=500");
            Assert.AreEqual("Cpu2D", ActivePage());
            Assert.AreEqual(500, Get<int>(fp, "maxIters"), "the page keeps the iterations");
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.AreEqual(500f, PlayerPrefs.GetFloat(iterationsKey), "the bookmark makes its iterations the setting of the user");
            Assert.AreEqual(1, PlayerPrefs.GetInt(tabKey), "the bookmark makes its page the page of the next start");
        }

        // The same on the 3D page, which has its own saved iterations.
        [UnityTest]
        public IEnumerator ABookmarkOfThe3DPageWithTheIterationsOfALinkMakesThemTheSetting() {
            GpuTestGuard.RequireGraphicsDevice();
            const string iterationsKey = "yafe.gpu3d.iterations", tabKey = "yafe.tab";
            PlayerPrefs.SetInt(tabKey, 1);
            PlayerPrefs.SetFloat(iterationsKey, 100f);
            PlayerPrefs.Save();
            Component controller = null;
            yield return OpenWithLink("v=1&t=gpu3d&it=300", c => controller = c);
            Assert.AreEqual("Gpu3D", ActivePage());
            yield return new WaitForSecondsRealtime(0.8f);
            StringAssert.Contains("it=300", ViewLinkBridge.GetHash(), "the view of the link has its iterations");
            Assert.AreEqual(1, PlayerPrefs.GetInt(tabKey), "the link does not change the saved page");
            Assert.AreEqual(100f, PlayerPrefs.GetFloat(iterationsKey), "the link does not change the saved iterations");

            yield return OpenABookmark(controller, "v=1&t=gpu3d&it=300");
            yield return new WaitForSecondsRealtime(0.8f);
            StringAssert.Contains("it=300", ViewLinkBridge.GetHash(), "the page keeps the iterations");
            Assert.AreEqual(300f, PlayerPrefs.GetFloat(iterationsKey), "the bookmark makes its iterations the setting of the user");
            Assert.AreEqual(3, PlayerPrefs.GetInt(tabKey), "the bookmark makes its page the page of the next start");
        }

        // A shared link stays temporary also when it comes after a bookmark: the settings are those of the bookmark.
        // The link is for another page and has other iterations, so a link that saves its page or its iterations
        // changes a value that this test reads.
        [UnityTest]
        public IEnumerator ALinkAfterABookmarkDoesNotChangeTheSettings() {
            GpuTestGuard.RequireGraphicsDevice();
            const string iterationsKey = "yafe.cpu2d.iterations", linkIterationsKey = "yafe.gpu2d.iterations", tabKey = "yafe.tab";
            Component controller = null;
            yield return OpenWithLink("v=1&t=cpu2d&it=500", c => controller = c);
            yield return OpenABookmark(controller, "v=1&t=cpu2d&it=300");
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.AreEqual(300f, PlayerPrefs.GetFloat(iterationsKey), "the iterations of the bookmark");
            Assert.AreEqual(1, PlayerPrefs.GetInt(tabKey), "the page of the bookmark");
            Assert.IsFalse(PlayerPrefs.HasKey(linkIterationsKey), "the page of the link has no saved iterations before the link");
            yield return Applied(controller, () => Call(controller, "OnHashChanged", "v=1&t=gpu2d&it=700"), "the link");
            Assert.AreEqual("Gpu2D", ActivePage(), "the link shows its page");
            yield return new WaitForSecondsRealtime(0.8f);
            StringAssert.Contains("it=700", ViewLinkBridge.GetHash(), "the view of the link has its iterations");
            Assert.AreEqual(1, PlayerPrefs.GetInt(tabKey), "the link does not change the saved page");
            Assert.IsFalse(PlayerPrefs.HasKey(linkIterationsKey), "the link does not save its iterations");
            Assert.AreEqual(300f, PlayerPrefs.GetFloat(iterationsKey), "the saved iterations of the page of the bookmark stay");
        }

        // Local issue 59. A link without a colormap keeps the colormap of the page (ViewLinkState: a field that the link
        // does not have keeps its value), also when an earlier link selected that colormap. A link that the app writes
        // for a 2D page names the colormap of the page.
        [UnityTest]
        public IEnumerator ALinkWithoutAColormapKeepsTheColormapOfThePage() {
            string mine = Colormaps.Names[0], linked = Colormaps.Names[2];
            PlayerPrefs.SetString("yafe.cpu2d.colormap.name", mine);
            PlayerPrefs.Save();
            Component controller = null;
            yield return OpenWithLink("v=1&t=cpu2d&cm=" + Uri.EscapeDataString(linked), c => controller = c);
            var fp = Get<object>(Find("MandelbrotCPU"), "fp");
            Assert.AreEqual(linked, Get<string>(fp, "colorMap"), "the colormap of the first link");
            yield return Applied(controller, () => Call(controller, "OnHashChanged", "v=1&t=cpu2d&mx=-0.5&my=0&mz=1.5"), "the link");
            Assert.AreEqual(1.5, Get<double>(Get<object>(Find("MandelbrotCPU"), "rp"), "xmax"), 1e-12, "the view of the second link");
            Assert.AreEqual(linked, Get<string>(fp, "colorMap"), "a link without a colormap keeps the colormap of the page");
            Assert.AreEqual(mine, PlayerPrefs.GetString("yafe.cpu2d.colormap.name"), "the setting of the user does not change");
            StringAssert.Contains("cm=" + Uri.EscapeDataString(linked), ViewLinkBridge.GetHash(), "the link that the app writes names the colormap");
        }

        // Audit YF-2: a link must not put text with a format in a message of the app.
        [UnityTest]
        public IEnumerator TheNameInALinkHasNoFormatInTheMessage() {
            Component controller = null;
            yield return OpenWithLink("v=1&t=cpu2d", c => controller = c);
            var shell = Find("YAFE.UI.Toolkit.ToolkitShell");
            shell.GetType().GetField("quietUntil", Any).SetValue(shell, 0f);   // no message in the first seconds of the app
            int before = Get<int>(controller, "AppliedCount");
            Call(controller, "OnHashChanged", "v=1&t=cpu2d&cm=" + Uri.EscapeDataString("<size=60><color=red>CALL 555-0100</color></size>"));
            float start = Time.realtimeSinceStartup;
            while (Get<int>(controller, "AppliedCount") == before && Time.realtimeSinceStartup - start < 10f) yield return null;
            var toast = Get<UnityEngine.UIElements.Label>(shell, "toastLabel");
            start = Time.realtimeSinceStartup;
            while (!toast.text.Contains("555") && Time.realtimeSinceStartup - start < 3f) yield return null;
            StringAssert.Contains("CALL 555-0100", toast.text, "the message has the name");
            StringAssert.DoesNotContain("<", toast.text);
            StringAssert.DoesNotContain(">", toast.text);
            Assert.IsFalse(toast.enableRichText, "a message never reads tags");
        }

        [UnityTest]
        public IEnumerator GpuLinkSetsCamerasAndSeed() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return OpenWithLink("v=1&t=gpu2d&mx=0.3&my=-0.2&mz=0.01&cr=0.285&ci=0.01&jz=0.75&it=300", c => { });

            Assert.AreEqual("Gpu2D", ActivePage());
            var m = Find("MandelbrotGPU");
            var j = Find("JuliaGPU");
            var camM = m.GetComponent("CameraMovementController");
            var camJ = j.GetComponent("CameraMovementController");
            Assert.AreEqual(-0.3, (double)Call(camM, "GetPositionX"), 1e-12, "the shader subtracts the position");
            Assert.AreEqual(0.2, (double)Call(camM, "GetPositionY"), 1e-12);
            Assert.AreEqual(0.01, (double)Call(camM, "GetZoom"), 1e-12);
            Assert.AreEqual(0.75, (double)Call(camJ, "GetZoom"), 1e-12);
            var seed = (Vector2)Call(j, "GetSeed");
            Assert.AreEqual(0.285f, seed.x, 1e-6f);
            Assert.AreEqual(0.01f, seed.y, 1e-6f);
            StringAssert.Contains("mx=0.3&my=-0.2&mz=0.01", ViewLinkBridge.GetHash());
        }

        [UnityTest]
        public IEnumerator ThreeDimensionalLinkSetsTheCamera() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return OpenWithLink("v=1&t=gpu3d&pos=0.5,0.25,-2.5&rot=0,0.258819,0,0.9659258", c => { });

            Assert.AreEqual("Gpu3D", ActivePage());
            // The camera that renders: the one whose RaymarchController is active and enabled (as in the app).
            Component cam = null;
            string cameras = "";
            foreach (var c in UnityEngine.Object.FindObjectsByType(Type.GetType("SimpleCameraController, Assembly-CSharp"), FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                var comp = (Component)c;
                var rm = comp.GetComponent("RaymarchController") as Behaviour;
                bool renders = rm != null && rm.isActiveAndEnabled;
                cameras += comp.name + "(active=" + comp.gameObject.activeInHierarchy + " renders=" + renders
                           + " auto=" + Call(comp, "GetAutomaticRotation") + " pos=" + comp.transform.position + ") ";
                if (renders && cam == null) cam = comp;
            }
            Assert.IsNotNull(cam, "no rendering 3D camera: " + cameras);
            var raymarch = cam.GetComponent("RaymarchController");
            Assert.IsFalse((bool)Call(cam, "GetAutomaticRotation"), "automatic rotation must stop for a shared camera: " + cameras);
            var p = cam.transform.position;
            Assert.AreEqual(0.5f, p.x, 1e-3f);
            Assert.AreEqual(0.25f, p.y, 1e-3f);
            Assert.AreEqual(-2.5f, p.z, 1e-3f);
            Assert.AreEqual(30f, cam.transform.eulerAngles.y, 0.1f);
            Assert.IsNotNull(raymarch);
            StringAssert.StartsWith("v=1&t=gpu3d", ViewLinkBridge.GetHash());
        }
    }
}
