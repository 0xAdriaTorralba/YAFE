using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YAFE.GPU.TestShared;
using YAFE.UI;

namespace YAFE.Tests.UI.PlayMode {

    // Drives the bookmark feature in the app scene: the rows of the options panel, the list with its rename and
    // delete buttons, the dialogs, the list file, the pictures and the gallery of famous places.
    // The scene classes live in Assembly-CSharp, so they are reached by name and reflection.
    // The list file goes to a temporary directory (BookmarkController.DirectoryOverride), never to the real one.
    //
    // Optional output for a look at the result (both need a graphics device):
    //   YAFE_BOOKMARK_SHOTS=<dir>  PNG files of the list and the dialogs at phone and desktop sizes
    //   YAFE_BAKE_GALLERY=<dir>    the pictures of the gallery places as <id>.jpg
    public class BookmarkPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        string directory;
        Type controllerType, canvasType;
        Component bookmarks, viewLink;
        RenderTexture target;
        Camera uiCamera;

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            LogAssert.ignoreFailingMessages = true;
            controllerType = SceneType("YAFE.UI.BookmarkController");
            canvasType = SceneType("YAFE.UI.ResponsiveCanvas");
            directory = Path.Combine(Application.temporaryCachePath, "yafe-bookmark-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            SetStatic(controllerType, "DirectoryOverride", directory);
            SetStatic(controllerType, "TextPrompt", null);
        }

        [TearDown]
        public void TearDown() {
            SetStatic(controllerType, "DirectoryOverride", null);
            SetStatic(controllerType, "TextPrompt", null);
            SetStatic(canvasType, "SimulatedTouch", null);
            SetStatic(canvasType, "SimulatedDpi", null);
            SetStatic(canvasType, "SimulatedSafeArea", null);
            if (uiCamera != null) uiCamera.targetTexture = null;
            if (target != null) { target.Release(); UnityEngine.Object.Destroy(target); target = null; }
            YafePrefs.DeleteAll();
            ViewLinkBridge.SetStartupHash(null);
            try { Directory.Delete(directory, true); } catch (Exception) { }
        }

        // ---- reflection ----

        static Type SceneType(string name) {
            var type = Type.GetType(name + ", Assembly-CSharp");
            Assert.IsNotNull(type, name + " type not found");
            return type;
        }

        static void SetStatic(Type type, string name, object value) {
            var p = type.GetProperty(name, AnyStatic);
            Assert.IsNotNull(p, type.Name + "." + name + " not found");
            p.SetValue(null, value);
        }

        static T Get<T>(object target, string name) {
            var type = target.GetType();
            var p = type.GetProperty(name, Any);
            if (p != null) return (T)p.GetValue(target);
            var f = type.GetField(name, Any);
            Assert.IsNotNull(f, type.Name + "." + name + " not found");
            return (T)f.GetValue(target);
        }

        static void SetField(object target, string name, object value) {
            var f = target.GetType().GetField(name, Any);
            Assert.IsNotNull(f, target.GetType().Name + "." + name + " not found");
            f.SetValue(target, value);
        }

        static object Call(object target, string name, params object[] args) {
            foreach (var m in target.GetType().GetMethods(Any)) {
                if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(target, args);
            }
            Assert.Fail(target.GetType().Name + "." + name + " not found");
            return null;
        }

        static Component Find(string typeName) {
            var found = UnityEngine.Object.FindObjectsByType(SceneType(typeName), FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.IsNotEmpty(found, typeName + " not found in the scene");
            return (Component)found[0];
        }

        // ---- scene ----

        // Loads the scene. With a link, waits until the link is applied (its page is open and ready).
        IEnumerator Open(string hash) {
            ViewLinkBridge.SetStartupHash(hash);
            SceneManager.LoadScene(SceneName);
            yield return null;
            Component link = null;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 40f) {
                var go = GameObject.Find("YAFE View Link");
                link = go != null ? go.GetComponent("ViewLinkController") : null;
                if (link != null && (hash == null || Get<int>(link, "AppliedCount") >= 1)) break;
                yield return null;
            }
            Assert.IsNotNull(link, "ViewLinkController was not created");
            if (hash != null) Assert.GreaterOrEqual(Get<int>(link, "AppliedCount"), 1, "the start link was not applied within 40 s");
            viewLink = link;
            var holder = GameObject.Find("YAFE Bookmarks");
            Assert.IsNotNull(holder, "the bookmark controller was not created");
            bookmarks = holder.GetComponent("BookmarkController");
            Assert.IsNotNull(bookmarks, "BookmarkController");
            Assert.AreEqual(directory, Get<string>(bookmarks, "Directory"), "the list file must be in the test directory");
            yield return Frames(3);
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        // Runs an action that applies a link (open a bookmark or a place) and waits until the view is set.
        IEnumerator ApplyAndWait(Action action) {
            int before = Get<int>(viewLink, "AppliedCount");
            action();
            float start = Time.realtimeSinceStartup;
            while (Get<int>(viewLink, "AppliedCount") == before && Time.realtimeSinceStartup - start < 40f) yield return null;
            Assert.Greater(Get<int>(viewLink, "AppliedCount"), before, "the view was not applied within 40 s");
            yield return Frames(3);
        }

        IEnumerator ApplyLink(string hash) {
            yield return ApplyAndWait(() => Call(viewLink, "OnHashChanged", hash));
        }

        static IEnumerator WaitCpuFinished(float timeout) {
            var m = Find("MandelbrotCPU");
            var j = Find("JuliaCPU");
            float start = Time.realtimeSinceStartup;
            yield return null;
            while (!((bool)Call(m, "GetFinished") && (bool)Call(j, "GetFinished"))) {
                if (Time.realtimeSinceStartup - start > timeout) Assert.Fail("the CPU views were not drawn within " + timeout + " s");
                yield return null;
            }
            yield return Frames(2);
        }

        IEnumerator WaitNoPendingPicture(float timeout) {
            float start = Time.realtimeSinceStartup;
            while (Get<bool>(bookmarks, "ThumbnailPending") && Time.realtimeSinceStartup - start < timeout) yield return null;
            Assert.IsFalse(Get<bool>(bookmarks, "ThumbnailPending"), "the picture of the bookmark did not come within " + timeout + " s");
        }

        BookmarkStore Store() {
            return Get<BookmarkStore>(bookmarks, "Store");
        }

        string ActivePage() {
            return Get<object>(Find("YAFE.UI.ResponsiveLayout"), "ActivePage").ToString();
        }

        Transform PageRoot(int page) {
            var layout = Find("YAFE.UI.ResponsiveLayout");
            return (Transform)Call(layout, "GetPage", Enum.ToObject(SceneType("YAFE.UI.YafePage"), page));
        }

        static Transform Descendant(Transform root, string name) {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
                if (t.name == name) return t;
            }
            return null;
        }

        static string Caption(Transform page, string dropdownName) {
            var t = Descendant(page, dropdownName);
            Assert.IsNotNull(t, dropdownName);
            var d = t.GetComponent<TMP_Dropdown>();
            return d.options[d.value].text;
        }

        static float SliderValue(Transform page, string name) {
            var t = Descendant(page, name);
            Assert.IsNotNull(t, name);
            return t.GetComponent<Slider>().value;
        }

        // ---- the bookmark UI ----

        Transform OverlayRoot() {
            var overlay = Get<Component>(bookmarks, "Overlay");
            Assert.IsNotNull(overlay, "the bookmark list was not built");
            return overlay.transform;
        }

        // "Card/Header/Close": each part is the first active descendant with that name.
        Transform Ui(string path) {
            Transform current = OverlayRoot();
            foreach (string part in path.Split('/')) {
                Transform found = null;
                foreach (var t in current.GetComponentsInChildren<Transform>(false)) {
                    if (t != current && t.name == part) { found = t; break; }
                }
                if (found == null) return null;
                current = found;
            }
            return current;
        }

        void ClickUi(string path) {
            var t = Ui(path);
            Assert.IsNotNull(t, "no active UI object '" + path + "'");
            var button = t.GetComponent<Button>();
            Assert.IsNotNull(button, "'" + path + "' is not a button");
            Assert.IsTrue(button.IsInteractable(), "'" + path + "' is not interactable");
            button.onClick.Invoke();
        }

        string TextOf(string path) {
            var t = Ui(path);
            Assert.IsNotNull(t, "no active UI object '" + path + "'");
            return t.GetComponent<TextMeshProUGUI>().text;
        }

        // A button row of the options panel of the open page (the panel object is "Options <page>").
        // The row is found also when the panel is closed, as on a phone at the start.
        Button OptionButton(string label) {
            string panel = "Options " + ActivePage();
            foreach (var t in UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                if (t.name != "Button " + label) continue;
                bool inPanel = false;
                for (Transform a = t.parent; a != null && !inPanel; a = a.parent) inPanel = a.name == panel;
                var child = inPanel ? t.Find("Button") : null;
                if (child != null) return child.GetComponent<Button>();
            }
            return null;
        }

        void ClickOption(string label) {
            var button = OptionButton(label);
            Assert.IsNotNull(button, "the options panel has no row '" + label + "'");
            button.onClick.Invoke();
        }

        bool Flag(string name) { return Get<bool>(bookmarks, name); }
        string Text(string name) { return Get<string>(bookmarks, name); }

        // Saves the current view under a name, through the dialog.
        void SaveAs(string name, int choice = -1) {
            Call(bookmarks, "SaveCurrentView");
            Assert.IsTrue(Flag("DialogOpen"), "the save dialog did not open");
            if (choice >= 0) Call(bookmarks, "DialogChoose", choice);
            if (name != null) Call(bookmarks, "DialogSetText", name);
            ClickUi("Dialog/Card/Confirm");
        }

        // ---- pictures ----

        static Texture2D Decode(string base64) {
            Assert.IsTrue(BookmarkStore.IsValidThumb(base64), "the bookmark has no usable picture");
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            Assert.IsTrue(tex.LoadImage(Convert.FromBase64String(base64)), "the picture does not decode");
            return tex;
        }

        static bool InMandelbrot(double re, double im) {
            double x = 0, y = 0;
            for (int i = 0; i < 200; i++) {
                double t = x * x - y * y + re;
                y = 2 * x * y + im;
                x = t;
                if (x * x + y * y > 4.0) return false;
            }
            return true;
        }

        static double Correlation(double[] a, double[] b) {
            double ma = 0, mb = 0;
            for (int i = 0; i < a.Length; i++) { ma += a[i]; mb += b[i]; }
            ma /= a.Length; mb /= b.Length;
            double sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < a.Length; i++) {
                sab += (a[i] - ma) * (b[i] - mb);
                saa += (a[i] - ma) * (a[i] - ma);
                sbb += (b[i] - mb) * (b[i] - mb);
            }
            return saa > 0 && sbb > 0 ? sab / Math.Sqrt(saa * sbb) : 0.0;
        }

        // The picture must show the Mandelbrot window (centre, half size) with the imaginary axis up.
        // The colour of a point inside the set marks the "inside" pixels; they must be where the set is,
        // and not where the set is in a picture that is upside down.
        static void AssertUpright(Texture2D picture, double cx, double cy, double half, double insideRe, double insideIm, string what) {
            const int n = 40;
            Color inside = picture.GetPixelBilinear((float)((insideRe - (cx - half)) / (2 * half)), (float)((insideIm - (cy - half)) / (2 * half)));
            var mask = new double[n * n];
            var flipped = new double[n * n];
            var seen = new double[n * n];
            for (int j = 0; j < n; j++) {
                for (int i = 0; i < n; i++) {
                    double u = (i + 0.5) / n, v = (j + 0.5) / n;
                    mask[j * n + i] = InMandelbrot(cx + (2 * u - 1) * half, cy + (2 * v - 1) * half) ? 1 : 0;
                    flipped[j * n + i] = InMandelbrot(cx + (2 * u - 1) * half, cy - (2 * v - 1) * half) ? 1 : 0;
                    Color c = picture.GetPixelBilinear((float)u, (float)v);
                    float d = Mathf.Abs(c.r - inside.r) + Mathf.Abs(c.g - inside.g) + Mathf.Abs(c.b - inside.b);
                    seen[j * n + i] = d < 0.18f ? 1 : 0;
                }
            }
            double up = Correlation(mask, seen), down = Correlation(flipped, seen);
            Assert.Greater(up, 0.6, what + ": the picture does not show the view (correlation " + up.ToString("F2") + ")");
            Assert.Greater(up, down + 0.3, what + ": the picture is upside down (" + up.ToString("F2") + " against " + down.ToString("F2") + ")");
        }

        // Number of different colours on a grid: a picture of one colour gives 1.
        static int DistinctColours(Texture2D picture) {
            var seen = new HashSet<int>();
            const int n = 24;
            for (int j = 0; j < n; j++) {
                for (int i = 0; i < n; i++) {
                    Color32 c = picture.GetPixelBilinear((i + 0.5f) / n, (j + 0.5f) / n);
                    seen.Add((c.r >> 4) << 8 | (c.g >> 4) << 4 | (c.b >> 4));
                }
            }
            return seen.Count;
        }

        // The 3D camera draws into a texture. In batch mode no window asks for that, so the test asks.
        void Render3D() {
            var raymarch = (Component)SceneType("YAFE.UI.GpuCatalogOptions").GetMethod("ActiveRaymarch", AnyStatic)
                .Invoke(null, new object[] { PageRoot(3) });
            Assert.IsNotNull(raymarch, "no 3D camera");
            var cam = raymarch.GetComponent<Camera>();
            if (cam != null) cam.Render();
        }

        // ---- screen sizes ----

        // Renders the canvas into a texture of the given size, with the touch flag and density of a phone.
        IEnumerator Simulate(int width, int height, bool touch) {
            var canvas = GameObject.Find("Canvas").GetComponent<Canvas>();
            if (canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.worldCamera == null) {
                var go = new GameObject("YAFE test UI camera");
                var cam = go.AddComponent<Camera>();
                cam.orthographic = true;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 10f;
            }
            uiCamera = canvas.worldCamera;
            if (target != null) { uiCamera.targetTexture = null; target.Release(); UnityEngine.Object.Destroy(target); }
            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            target.Create();
            uiCamera.targetTexture = target;
            SetStatic(canvasType, "SimulatedTouch", (bool?)touch);
            SetStatic(canvasType, "SimulatedDpi", (float?)160f);
            SetStatic(canvasType, "SimulatedSafeArea", (Rect?)new Rect(0f, 0f, width, height));
            yield return Frames(6);
        }

        void Shot(string name) {
            string dir = Environment.GetEnvironmentVariable("YAFE_BOOKMARK_SHOTS");
            if (string.IsNullOrEmpty(dir) || uiCamera == null || target == null) return;
            Canvas.ForceUpdateCanvases();
            foreach (var c in Camera.allCameras) {
                if (c != uiCamera && c.targetTexture != null && c.isActiveAndEnabled) c.Render();
            }
            uiCamera.Render();
            var before = RenderTexture.active;
            RenderTexture.active = target;
            var tex = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            tex.Apply();
            RenderTexture.active = before;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }

        // The rect of a UI object in canvas units (origin at the bottom left of the canvas).
        static Rect CanvasRect(Transform t) {
            var canvas = (RectTransform)GameObject.Find("Canvas").transform;
            var corners = new Vector3[4];
            ((RectTransform)t).GetWorldCorners(corners);
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            foreach (var c in corners) {
                Vector3 p = canvas.InverseTransformPoint(c);
                xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
            }
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        float TouchUnits() {
            object rc = canvasType.GetProperty("Instance", AnyStatic).GetValue(null);
            return Get<float>(rc, "MinTouchUnits");
        }

        Vector2 CanvasSize() {
            object rc = canvasType.GetProperty("Instance", AnyStatic).GetValue(null);
            return Get<Vector2>(rc, "CanvasSize");
        }

        void AssertTouchSize(string path) {
            var t = Ui(path);
            Assert.IsNotNull(t, "no active UI object '" + path + "'");
            Rect r = CanvasRect(t);
            float touch = TouchUnits();
            Assert.GreaterOrEqual(r.width, touch - 0.5f, path + " is narrower than the touch target");
            Assert.GreaterOrEqual(r.height, touch - 0.5f, path + " is lower than the touch target");
        }

        void AssertInsideCanvas(string path) {
            var t = Ui(path);
            Assert.IsNotNull(t, "no active UI object '" + path + "'");
            Rect r = CanvasRect(t);
            Vector2 size = CanvasSize();
            // Canvas space has its origin at the centre.
            Assert.GreaterOrEqual(r.xMin, -size.x * 0.5f - 0.5f, path + " leaves the screen on the left");
            Assert.LessOrEqual(r.xMax, size.x * 0.5f + 0.5f, path + " leaves the screen on the right");
            Assert.GreaterOrEqual(r.yMin, -size.y * 0.5f - 0.5f, path + " leaves the screen at the bottom");
            Assert.LessOrEqual(r.yMax, size.y * 0.5f + 0.5f, path + " leaves the screen at the top");
        }

        // ---- tests ----

        [UnityTest]
        public IEnumerator TheOptionsPanelHasTheBookmarkRows() {
            yield return Open("v=1&t=cpu2d&it=60");
            // With the options panel open, the three rows are on screen.
            Call(Find("YAFE.UI.ResponsiveLayout"), "SetDockOpen", true);
            yield return Frames(4);
            foreach (string label in new[] { "Save this view", "Open bookmarks\u2026", "Gallery of famous places\u2026" }) {
                var button = OptionButton(label);
                Assert.IsNotNull(button, "the options panel has no row '" + label + "'");
                Assert.IsTrue(button.gameObject.activeInHierarchy, "the row '" + label + "' is not on screen");
            }

            ClickOption("Open bookmarks\u2026");
            Assert.IsTrue(Flag("ListOpen"), "the list did not open");
            Assert.AreEqual("Mine", Text("CurrentTab"));
            Assert.AreEqual("My bookmarks (0)", TextOf("Card/Tabs/Mine Tab/Label"));
            Assert.IsNotNull(Ui("Card/Empty"), "an empty list says so");
            ClickUi("Card/Header/Close");
            Assert.IsFalse(Flag("OverlayOpen"), "the close button closes the list");

            ClickOption("Gallery of famous places\u2026");
            Assert.AreEqual("Gallery", Text("CurrentTab"));
            Assert.AreEqual(BookmarkGallery.Places.Count, Get<int>(Get<object>(bookmarks, "Overlay"), "RowCount"));
            Assert.IsNull(Ui("Card/Footer"), "the gallery has no save button");
            ClickUi("Card/Tabs/Mine Tab");
            Assert.AreEqual("Mine", Text("CurrentTab"));
            Assert.IsNotNull(Ui("Card/Footer/Save This View"), "the list has a save button");
            ClickUi("Scrim");
            Assert.IsFalse(Flag("OverlayOpen"), "a tap outside the card closes the list");
        }

        [UnityTest]
        public IEnumerator SaveRenameOpenDeleteAndPersist() {
            yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&cr=-0.8&ci=0.156&it=120");
            Assert.AreEqual(0, Store().Count);

            // Save, from the row of the options panel.
            ClickOption("Save this view");
            Assert.IsTrue(Flag("DialogOpen"), "the save dialog did not open");
            Assert.IsFalse(Flag("ListOpen"), "the save dialog comes without the list");
            Assert.AreEqual("Save bookmark", Text("DialogTitle"));
            Assert.AreEqual("Mandelbrot -0.75 + 0.1i", Text("DialogText"), "the proposed name");
            Call(bookmarks, "DialogSetText", "  My   place\n");
            Assert.AreEqual("My place", Text("DialogText"), "the name is one clean line");
            ClickUi("Dialog/Card/Confirm");
            Assert.IsFalse(Flag("OverlayOpen"), "the dialog closes after the save");

            Assert.AreEqual(1, Store().Count);
            var saved = Store().Items[0];
            Assert.AreEqual("My place", saved.name);
            var state = BookmarkStore.StateOf(saved);
            Assert.AreEqual(ViewLinkState.PageCpu2D, state.page);
            Assert.IsFalse(state.juliaView);
            Assert.AreEqual(-0.75, state.mx.Value, 1e-12);
            Assert.AreEqual(0.1, state.my.Value, 1e-12);
            Assert.AreEqual(0.05, state.mz.Value, 1e-12);
            Assert.AreEqual(-0.8, state.cr.Value, 1e-12);
            Assert.AreEqual(120, state.iterations.Value);
            Assert.AreEqual("Saved bookmark 'My place'.", Text("LastMessage"));
            Assert.AreEqual("file", Text("LastStorageResult"));
            Assert.IsTrue(File.Exists(BookmarkFile.PathIn(directory)), "the list file");
            Assert.AreEqual(1, BookmarkFile.Load(directory, out var report).Count);
            Assert.IsFalse(report.unreadable);
            yield return WaitNoPendingPicture(60f);

            // Rename, with the button of the row.
            Call(bookmarks, "OpenList");
            Assert.AreEqual("My bookmarks (1)", TextOf("Card/Tabs/Mine Tab/Label"));
            Assert.AreEqual("My place", TextOf("Bookmark Row 0/Name"));
            Assert.AreEqual("CPU 2D, Mandelbrot view, zoom 40x", TextOf("Bookmark Row 0/Subtitle"));
            Assert.IsNull(Ui("Card/Empty"), "a list with a bookmark has no empty text");
            ClickUi("Bookmark Row 0/Rename");
            Assert.AreEqual("Rename bookmark", Text("DialogTitle"));
            Assert.AreEqual("My place", Text("DialogText"));
            Call(bookmarks, "DialogSetText", "Seahorses");
            ClickUi("Dialog/Card/Confirm");
            Assert.IsFalse(Flag("DialogOpen"));
            Assert.IsTrue(Flag("ListOpen"), "the list stays open after a rename");
            Assert.AreEqual("Seahorses", Store().Items[0].name);
            Assert.AreEqual("Seahorses", TextOf("Bookmark Row 0/Name"));

            // An empty name keeps the old name.
            ClickUi("Bookmark Row 0/Rename");
            Call(bookmarks, "DialogSetText", "   ");
            ClickUi("Dialog/Card/Confirm");
            Assert.AreEqual("Seahorses", Store().Items[0].name);
            ClickUi("Card/Header/Close");

            // A new session with another view: the bookmark is there.
            string id = Store().Items[0].id, hash = Store().Items[0].hash;
            yield return Open("v=1&t=cpu2d&mx=0.3&my=0&mz=1&it=50");
            Assert.AreEqual(1, Store().Count, "the bookmark persists between sessions");
            Assert.AreEqual("Seahorses", Store().Items[0].name);
            Assert.AreEqual(id, Store().Items[0].id);
            Assert.AreEqual(hash, Store().Items[0].hash);
            yield return WaitCpuFinished(60f);

            // Open, with a tap on the row.
            Call(bookmarks, "OpenList");
            yield return ApplyAndWait(() => ClickUi("Bookmark Row 0"));
            Assert.IsFalse(Flag("OverlayOpen"), "the list closes when a bookmark opens");
            Assert.AreEqual("Cpu2D", ActivePage());
            var m = Find("MandelbrotCPU");
            var mrp = Get<object>(m, "rp");
            Assert.AreEqual(-0.75, Get<double>(mrp, "panX"), 1e-12);
            Assert.AreEqual(0.1, Get<double>(mrp, "panY"), 1e-12);
            Assert.AreEqual(0.05, Get<double>(mrp, "xmax"), 1e-12);
            Assert.AreEqual(120, Get<int>(Get<object>(m, "fp"), "maxIters"));
            Assert.AreEqual(-0.8, Get<double>(Find("JuliaCPU"), "reZ"), 1e-12);

            // Delete asks first.
            Call(bookmarks, "OpenList");
            ClickUi("Bookmark Row 0/Delete");
            Assert.AreEqual("Delete bookmark?", Text("DialogTitle"));
            StringAssert.Contains("Seahorses", TextOf("Dialog/Card/Message"));
            ClickUi("Dialog/Card/Cancel");
            Assert.AreEqual(1, Store().Count, "Cancel keeps the bookmark");
            Assert.IsTrue(Flag("ListOpen"));
            ClickUi("Bookmark Row 0/Delete");
            ClickUi("Dialog/Card/Confirm");
            Assert.AreEqual(0, Store().Count);
            Assert.AreEqual(0, Get<int>(Get<object>(bookmarks, "Overlay"), "RowCount"));
            Assert.IsNotNull(Ui("Card/Empty"));
            Assert.AreEqual(0, BookmarkFile.Load(directory, out report).Count, "the list file has no bookmark");

            yield return Open("v=1&t=cpu2d&it=60");
            Assert.AreEqual(0, Store().Count, "a deleted bookmark stays deleted");
        }

        // A bookmark of a view that is still being drawn gets its picture when the view is complete. An orbit
        // accumulation (Buddhabrot) runs until its noise target or its time limit, so the picture waits longer than
        // that limit.
        [UnityTest]
        public IEnumerator AnOrbitViewGetsItsPictureWhenTheAccumulationEnds() {
            yield return Open("v=1&t=cpu2d&mx=-0.5&my=0&mz=1.5&it=100");
            yield return WaitCpuFinished(60f);
            var m = Find("MandelbrotCPU");
            float wait = (float)controllerType.GetField("PictureWaitSeconds", AnyStatic).GetValue(null);
            foreach (var view in new[] { m, Find("JuliaCPU") }) {
                Assert.Greater(wait, Get<float>(view, "buddhabrotMaxSeconds"),
                    "a bookmark must wait longer for its picture than an orbit accumulation of " + view.GetType().Name + " can run");
            }

            // An accumulation that does not end on its own: a noise target it never reaches.
            SetField(m, "buddhabrotTargetNoise", 0.0005f);
            yield return ApplyLink("v=1&t=cpu2d&mx=-0.5&my=0&mz=1.5&it=100&alg=Buddhabrot");
            float start = Time.realtimeSinceStartup;
            while (!Get<bool>(m, "BuddhabrotRunning") && Time.realtimeSinceStartup - start < 30f) yield return null;
            Assert.IsTrue(Get<bool>(m, "BuddhabrotRunning"), "the Buddhabrot accumulation did not start");

            Call(bookmarks, "SaveCurrentView");
            Assert.IsTrue(Flag("DialogOpen"), "the save dialog did not open");
            Call(bookmarks, "DialogSetText", "Orbit");
            ClickUi("Dialog/Card/Confirm");
            Assert.AreEqual(1, Store().Count);
            StringAssert.Contains("alg=Buddhabrot", Store().Items[0].hash);
            Assert.IsEmpty(Store().Items[0].thumb, "no picture while the accumulation runs");
            Assert.IsTrue(Flag("ThumbnailPending"), "the picture is to come");

            // The bookmark waits while the accumulation runs ...
            yield return new WaitForSecondsRealtime(1f);
            Assert.IsTrue(Get<bool>(m, "BuddhabrotRunning"), "the accumulation ended before the test stopped it");
            Assert.IsTrue(Flag("ThumbnailPending"), "the bookmark stopped to wait for its picture");
            // ... and gets the picture when it ends (as with the stop row of the options panel).
            Call(m, "StopBuddhabrot");
            yield return WaitNoPendingPicture(60f);
            Assert.IsNotEmpty(Store().Items[0].thumb, "the bookmark has the picture of the finished accumulation");
            Assert.IsTrue(BookmarkStore.IsValidThumb(Store().Items[0].thumb));
        }

        [UnityTest]
        public IEnumerator TheSaveDialogChoosesTheView() {
            yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&cr=-0.8&ci=0.156&it=60");
            Call(bookmarks, "SaveCurrentView");
            Assert.AreEqual("Mandelbrot -0.75 + 0.1i", Text("DialogText"));
            ClickUi("Dialog/Card/Choice/Choice 1");
            Assert.AreEqual("Julia c = -0.8 + 0.156i", Text("DialogText"), "the proposed name follows the choice");
            ClickUi("Dialog/Card/Confirm");
            Assert.AreEqual(1, Store().Count);
            Assert.AreEqual("Julia c = -0.8 + 0.156i", Store().Items[0].name);
            Assert.IsTrue(BookmarkStore.StateOf(Store().Items[0]).juliaView);
            StringAssert.Contains("w=j", Store().Items[0].hash);

            // A name the user typed stays when the choice changes; the same view gets another proposed name.
            Call(bookmarks, "SaveCurrentView");
            Assert.AreEqual("Mandelbrot -0.75 + 0.1i", Text("DialogText"));
            ClickUi("Dialog/Card/Choice/Choice 1");
            Assert.AreEqual("Julia c = -0.8 + 0.156i (2)", Text("DialogText"), "a second bookmark of a view gets a number");
            Call(bookmarks, "DialogSetText", "Mine");
            ClickUi("Dialog/Card/Choice/Choice 0");
            Assert.AreEqual("Mine", Text("DialogText"));
            ClickUi("Dialog/Card/Cancel");
            Assert.AreEqual(1, Store().Count, "Cancel saves nothing");
            Assert.IsFalse(Flag("OverlayOpen"));

            // The newest bookmark is the first row.
            SaveAs("Second");
            Assert.AreEqual("Second", Store().Items[0].name);
            Assert.IsFalse(BookmarkStore.StateOf(Store().Items[0]).juliaView);

            // Save from the list: the list comes back with the new row.
            Call(bookmarks, "OpenList");
            ClickUi("Card/Footer/Save This View");
            Assert.AreEqual("Save bookmark", Text("DialogTitle"));
            Call(bookmarks, "DialogSetText", "Third");
            ClickUi("Dialog/Card/Confirm");
            Assert.IsTrue(Flag("ListOpen"), "the list is open again after a save from the list");
            Assert.AreEqual("Third", TextOf("Bookmark Row 0/Name"));
            Assert.AreEqual("My bookmarks (3)", TextOf("Card/Tabs/Mine Tab/Label"));
        }

        [UnityTest]
        public IEnumerator TheNameFieldHasTheKeyboardFocus() {
            yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&it=60");

            // With a keyboard: the field takes the keys when the dialog opens. Keys that go to no text field
            // are shortcuts of the page (H opens the help).
            Call(bookmarks, "SaveCurrentView");
            yield return Frames(3);
            Assert.IsTrue(Flag("DialogFieldFocused"), "the name field has the focus when the save dialog opens");

            // A click on another part of the dialog takes the focus away. The field takes it back.
            EventSystem.current.SetSelectedGameObject(null);
            Assert.IsFalse(Flag("DialogFieldFocused"), "the test took the focus away");
            yield return Frames(3);
            Assert.IsTrue(Flag("DialogFieldFocused"), "the name field takes the focus back");
            ClickUi("Dialog/Card/Cancel");
            yield return Frames(2);

            // A dialog without a text field has no focus to give.
            SaveAs("Quick");
            Call(bookmarks, "DeleteBookmarkAt", 0);
            yield return Frames(3);
            Assert.AreEqual("Delete bookmark?", Text("DialogTitle"));
            Assert.IsFalse(Flag("DialogFieldFocused"));
            ClickUi("Dialog/Card/Cancel");

            // A device with a keyboard on the screen (a phone): no focus until the user taps the field.
            // The save and close in one frame (SaveAs above) left no request for the focus.
            SetStatic(canvasType, "SimulatedTouch", (bool?)true);
            yield return Frames(3);
            Call(bookmarks, "SaveCurrentView");
            yield return Frames(4);
            Assert.IsTrue(Flag("DialogOpen"));
            Assert.IsFalse(Flag("DialogFieldFocused"), "a phone does not open its keyboard when the dialog opens");
            ClickUi("Dialog/Card/Cancel");
        }

        [UnityTest]
        public IEnumerator ANameCanComeFromThePrompt() {
            string asked = null;
            string answer = "Vall\u00E9e des hippocampes";
            Func<string, string, string> prompt = (title, current) => { asked = title + "|" + current; return answer; };
            SetStatic(controllerType, "TextPrompt", prompt);
            yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&it=60");
            Call(bookmarks, "SaveCurrentView");
            Assert.IsNotNull(Ui("Dialog/Card/Name Field/Prompt Catcher"), "the field asks through the prompt");
            ClickUi("Dialog/Card/Name Field/Prompt Catcher");
            Assert.AreEqual("Save bookmark|Mandelbrot -0.75 + 0.1i", asked);
            Assert.AreEqual("Vallee des hippocampes", Text("DialogText"), "the name uses the characters of the UI font");
            answer = null; // the user cancels the prompt: the text stays
            ClickUi("Dialog/Card/Name Field/Prompt Catcher");
            Assert.AreEqual("Vallee des hippocampes", Text("DialogText"));
            ClickUi("Dialog/Card/Confirm");
            Assert.AreEqual("Vallee des hippocampes", Store().Items[0].name);
        }

        [UnityTest]
        public IEnumerator AFullListShowsAMessage() {
            var full = new BookmarkStore();
            for (int i = 0; i < BookmarkStore.MaxCount; i++) {
                Assert.IsNotNull(full.Add("Place " + i, "v=1&t=cpu2d&mx=-0.5&my=0&mz=" + (1.0 + i * 0.001).ToString("R", System.Globalization.CultureInfo.InvariantCulture), "", 1796600000L + i));
            }
            Assert.IsTrue(BookmarkFile.Save(directory, full, out string error), error);
            yield return Open("v=1&t=cpu2d&it=60");
            Assert.AreEqual(BookmarkStore.MaxCount, Store().Count);

            Call(bookmarks, "SaveCurrentView");
            Assert.IsTrue(Flag("DialogOpen"));
            Assert.AreEqual("Bookmarks", Text("DialogTitle"));
            StringAssert.Contains("full", TextOf("Dialog/Card/Message"));
            Assert.IsNull(Ui("Dialog/Card/Cancel"), "a message has one button");
            ClickUi("Dialog/Card/Confirm");
            Assert.IsFalse(Flag("OverlayOpen"));
            Assert.AreEqual(BookmarkStore.MaxCount, Store().Count);

            Call(bookmarks, "OpenList");
            Assert.AreEqual(BookmarkStore.MaxCount, Get<int>(Get<object>(bookmarks, "Overlay"), "RowCount"));
            Assert.AreEqual("Place 99", TextOf("Bookmark Row 0/Name"), "the newest bookmark is first");
            yield return Frames(2);
            ClickUi("Bookmark Row 0/Delete");
            ClickUi("Dialog/Card/Confirm");
            Assert.AreEqual(BookmarkStore.MaxCount - 1, Store().Count);
            ClickUi("Card/Footer/Save This View");
            Assert.AreEqual("Save bookmark", Text("DialogTitle"), "a list with room takes a new bookmark");
        }

        [UnityTest]
        public IEnumerator GalleryPlacesOpenOnTheCpuPage() {
            yield return Open("v=1&t=cpu2d&it=60");
            foreach (var place in BookmarkGallery.Places) {
                if (place.is3D) continue;
                yield return WaitCpuFinished(120f);
                Call(bookmarks, "OpenGallery");
                Assert.IsNotNull(Ui("Place Row " + place.id), "the gallery has no row for " + place.id);
                Assert.AreEqual(place.name, TextOf("Place Row " + place.id + "/Name"));
                yield return ApplyAndWait(() => ClickUi("Place Row " + place.id));
                Assert.IsFalse(Flag("OverlayOpen"), "the gallery closes when a place opens");
                Assert.AreEqual("Cpu2D", ActivePage(), place.id + " stays on the CPU page");

                var page = PageRoot(1);
                Assert.AreEqual(BookmarkGallery.Family, Caption(page, "Family Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.Algorithm, Caption(page, "Rendering Algorithm Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.CpuColormap, Caption(page, "Colormap Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.Degree2D, SliderValue(page, "Degree Slider"), 1e-6, place.id);
                Assert.AreEqual(place.iterations, SliderValue(page, "Max Iterations Slider"), 1e-6, place.id + " iterations");

                var view = Find(place.julia ? "JuliaCPU" : "MandelbrotCPU");
                var rp = Get<object>(view, "rp");
                Assert.AreEqual(place.x, Get<double>(rp, "panX"), 1e-12, place.id + " centre");
                Assert.AreEqual(place.y, Get<double>(rp, "panY"), 1e-12, place.id + " centre");
                Assert.AreEqual(place.half, Get<double>(rp, "xmax"), 1e-12, place.id + " half size");
                var julia = Find("JuliaCPU");
                Assert.AreEqual(place.cr, Get<double>(julia, "reZ"), 1e-12, place.id + " Julia constant");
                Assert.AreEqual(place.ci, Get<double>(julia, "imZ"), 1e-12, place.id + " Julia constant");
            }
        }

        [UnityTest]
        public IEnumerator GalleryPlacesOpenOnTheGpuPage() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return Open("v=1&t=gpu2d&it=60");
            foreach (var place in BookmarkGallery.Places) {
                if (place.is3D || place.julia) continue;
                Assert.IsTrue(BookmarkGallery.FitsGpu(place), place.id);
                Call(bookmarks, "OpenGallery");
                yield return ApplyAndWait(() => ClickUi("Place Row " + place.id));
                Assert.AreEqual("Gpu2D", ActivePage(), place.id + " stays on the GPU page");

                var page = PageRoot(2);
                Assert.AreEqual(BookmarkGallery.Family, Caption(page, "Family Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.Algorithm, Caption(page, "Rendering Algorithm Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.GpuColormap, Caption(page, "Colormap Dropdown"), place.id);
                Assert.AreEqual(place.iterations, SliderValue(page, "Max Iterations Slider"), 1e-6, place.id + " iterations");

                var cam = Find("MandelbrotGPU").GetComponent("CameraMovementController");
                // The shader subtracts the position, and the window is the centre +- zoom / 2.
                Assert.AreEqual(-place.x, (double)Call(cam, "GetPositionX"), 1e-12, place.id + " centre");
                Assert.AreEqual(-place.y, (double)Call(cam, "GetPositionY"), 1e-12, place.id + " centre");
                Assert.AreEqual(2.0 * place.half, (double)Call(cam, "GetZoom"), 1e-12, place.id + " zoom value");
                var seed = (Vector2)Call(Find("JuliaGPU"), "GetSeed");
                Assert.AreEqual((float)place.cr, seed.x, 1e-6f, place.id);
                Assert.AreEqual((float)place.ci, seed.y, 1e-6f, place.id);
            }

            // A full Julia set does not fit the GPU page: it opens on the CPU page.
            var rabbit = BookmarkGallery.Find("douady-rabbit");
            Call(bookmarks, "OpenGallery");
            yield return ApplyAndWait(() => ClickUi("Place Row " + rabbit.id));
            Assert.AreEqual("Cpu2D", ActivePage());
            Assert.AreEqual(rabbit.half, Get<double>(Get<object>(Find("JuliaCPU"), "rp"), "xmax"), 1e-12);
            Assert.AreEqual(rabbit.cr, Get<double>(Find("JuliaCPU"), "reZ"), 1e-12);
        }

        [UnityTest]
        public IEnumerator TheMandelbulbPlaceOpensThe3DPage() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return Open("v=1&t=cpu2d&it=60");
            var place = BookmarkGallery.Find("mandelbulb");
            Call(bookmarks, "OpenGallery");
            yield return ApplyAndWait(() => ClickUi("Place Row " + place.id));
            Assert.AreEqual("Gpu3D", ActivePage());
            var page = PageRoot(3);
            Assert.AreEqual(place.type3D, Caption(page, "Type Dropdown"));
            Assert.AreEqual(place.degree, SliderValue(page, "Degree Slider"), 1e-6);
            var raymarch = (Component)SceneType("YAFE.UI.GpuCatalogOptions").GetMethod("ActiveRaymarch", AnyStatic)
                .Invoke(null, new object[] { page });
            var p = raymarch.transform.position;
            Assert.AreEqual(place.position[0], p.x, 1e-3f);
            Assert.AreEqual(place.position[1], p.y, 1e-3f);
            Assert.AreEqual(place.position[2], p.z, 1e-3f);
            // The camera looks at the fractal: the origin is on its forward axis.
            Vector3 toOrigin = (-p).normalized;
            Assert.Greater(Vector3.Dot(raymarch.transform.forward, toOrigin), 0.999f, "the camera looks at the origin");

            // While the list is open the 3D page does not read the keyboard (W A S D, R, Escape).
            var camera = raymarch.GetComponent("SimpleCameraController") as Behaviour;
            var fractal = raymarch.GetComponent("Fractal3D") as Behaviour;
            Assert.IsNotNull(camera, "SimpleCameraController");
            Assert.IsNotNull(fractal, "Fractal3D");
            Assert.IsTrue(camera.enabled && fractal.enabled);
            Call(bookmarks, "OpenList");
            Assert.IsFalse(camera.enabled, "the camera input rests while the list is open");
            Assert.IsFalse(fractal.enabled, "the reset key rests while the list is open");
            Call(bookmarks, "CloseOverlay");
            Assert.IsTrue(camera.enabled && fractal.enabled, "the page gets its input back");

            // A 3D bookmark keeps the camera.
            Render3D();
            SaveAs("Bulb");
            Assert.IsTrue(camera.enabled && fractal.enabled, "the page gets its input back after the save dialog");
            var state = BookmarkStore.StateOf(Store().Items[0]);
            Assert.AreEqual(ViewLinkState.PageGpu3D, state.page);
            Assert.AreEqual(place.position[0], state.position[0], 1e-3f);
            Assert.AreEqual("GPU 3D, Mandelbulb", BookmarkText.Subtitle(state));
            yield return ApplyLink("v=1&t=gpu3d&pos=0,0,-3&rot=0,0,0,1");
            Assert.AreEqual(-3f, raymarch.transform.position.z, 1e-3f);
            Call(bookmarks, "OpenList");
            yield return ApplyAndWait(() => ClickUi("Bookmark Row 0"));
            Assert.AreEqual(place.position[0], raymarch.transform.position.x, 1e-3f, "the bookmark restores the camera");
            Assert.AreEqual(place.position[2], raymarch.transform.position.z, 1e-3f);
        }

        [UnityTest]
        public IEnumerator PicturesShowTheViewTheRightWayUp() {
            GpuTestGuard.RequireGraphicsDevice();
            // A window above the real axis: the set is in the lower part of the picture.
            const double cx = -0.5, cy = 0.6, half = 0.6;

            yield return Open("v=1&t=cpu2d&mx=-0.5&my=0.6&mz=0.6&it=100");
            yield return WaitCpuFinished(120f);
            SaveAs("CPU picture", 0);
            yield return WaitNoPendingPicture(60f);
            var cpu = Decode(Store().Items[0].thumb);
            Assert.AreEqual(160, cpu.width);
            Assert.AreEqual(160, cpu.height);
            AssertUpright(cpu, cx, cy, half, -0.2, 0.3, "CPU 2D");

            // The list shows the picture.
            Call(bookmarks, "OpenList");
            var picture = Ui("Bookmark Row 0/Thumbnail/Picture").GetComponent<RawImage>();
            Assert.IsTrue(picture.enabled && picture.texture != null, "the row shows the picture");
            Assert.IsFalse(Ui("Bookmark Row 0/Thumbnail/Placeholder").GetComponent<Image>().enabled, "a row with a picture has no placeholder");
            Call(bookmarks, "CloseOverlay");

            // GPU 2D: the zoom value is two times the half size.
            yield return ApplyLink("v=1&t=gpu2d&mx=-0.5&my=0.6&mz=1.2&it=100");
            Assert.AreEqual("Gpu2D", ActivePage());
            yield return Frames(5);
            SaveAs("GPU picture", 0);
            yield return WaitNoPendingPicture(60f);
            Assert.AreEqual("GPU picture", Store().Items[0].name);
            var gpu = Decode(Store().Items[0].thumb);
            AssertUpright(gpu, cx, cy, half, -0.2, 0.3, "GPU 2D");

            // 3D: a picture with a fractal in it.
            yield return ApplyLink("v=1&t=gpu3d&pos=1.35,1,-1.72&rot=0.20116,-0.31914,0.06952,0.9235");
            yield return Frames(5);
            Render3D();
            SaveAs("3D picture");
            yield return WaitNoPendingPicture(60f);
            var bulb = Decode(Store().Items[0].thumb);
            Assert.Greater(DistinctColours(bulb), 8, "the 3D picture is not one colour");

            UnityEngine.Object.Destroy(cpu);
            UnityEngine.Object.Destroy(gpu);
            UnityEngine.Object.Destroy(bulb);
        }

        [UnityTest]
        public IEnumerator TheListFitsAPhoneAndADesktopScreen() {
            GpuTestGuard.RequireGraphicsDevice();
            yield return Open("v=1&t=cpu2d&mx=-0.7453&my=0.1127&mz=0.0325&cr=-0.122561&ci=0.744862&jz=1.5&it=200");
            yield return WaitCpuFinished(120f);
            SaveAs(null, 0);
            yield return WaitNoPendingPicture(60f);
            SaveAs(null, 1);
            yield return WaitNoPendingPicture(60f);
            SaveAs("A bookmark with a very long name that needs more than one line", 0);
            yield return WaitNoPendingPicture(60f);
            Assert.AreEqual(3, Store().Count);

            foreach (var size in new[] { new[] { 390, 844, 1 }, new[] { 844, 390, 1 }, new[] { 1920, 1080, 0 } }) {
                string label = size[0] + "x" + size[1];
                yield return Simulate(size[0], size[1], size[2] == 1);

                Call(bookmarks, "OpenList");
                yield return Frames(3);
                Shot(label + "-list");
                AssertInsideCanvas("Card");
                AssertTouchSize("Card/Header/Close");
                AssertTouchSize("Card/Tabs/Mine Tab");
                AssertTouchSize("Card/Tabs/Gallery Tab");
                AssertTouchSize("Card/Footer/Save This View");
                AssertTouchSize("Bookmark Row 0");
                AssertTouchSize("Bookmark Row 0/Rename");
                AssertTouchSize("Bookmark Row 0/Delete");
                Rect list = CanvasRect(Ui("Card/List"));
                Rect row = CanvasRect(Ui("Bookmark Row 0"));
                Assert.GreaterOrEqual(row.xMin, list.xMin - 0.5f, label + ": the row starts inside the list");
                Assert.LessOrEqual(row.xMax, list.xMax + 0.5f, label + ": the row ends inside the list");
                Rect delete = CanvasRect(Ui("Bookmark Row 0/Delete"));
                Rect rename = CanvasRect(Ui("Bookmark Row 0/Rename"));
                Rect name = CanvasRect(Ui("Bookmark Row 0/Name"));
                Assert.LessOrEqual(rename.xMax, delete.xMin + 0.5f, label + ": the two buttons do not overlap");
                Assert.LessOrEqual(name.xMax, rename.xMin + 0.5f, label + ": the name ends before the buttons");
                Assert.Greater(name.width, 120f, label + ": the name has room");

                ClickUi("Bookmark Row 0/Delete");
                yield return Frames(2);
                Shot(label + "-delete");
                AssertInsideCanvas("Dialog/Card");
                AssertTouchSize("Dialog/Card/Confirm");
                AssertTouchSize("Dialog/Card/Cancel");
                ClickUi("Dialog/Card/Cancel");

                ClickUi("Card/Tabs/Gallery Tab");
                yield return Frames(3);
                Shot(label + "-gallery");
                AssertTouchSize("Place Row seahorse-valley");

                Call(bookmarks, "CloseOverlay");
                Call(bookmarks, "SaveCurrentView");
                yield return Frames(3);
                Shot(label + "-save");
                AssertInsideCanvas("Dialog/Card");
                AssertTouchSize("Dialog/Card/Confirm");
                AssertTouchSize("Dialog/Card/Cancel");
                AssertTouchSize("Dialog/Card/Name Field");
                AssertTouchSize("Dialog/Card/Choice/Choice 0");

                // The short message after a save stays inside the screen, also with a long name.
                Call(bookmarks, "DialogSetText", "A name that is long enough to need two lines on a phone");
                ClickUi("Dialog/Card/Confirm");
                Assert.IsFalse(Flag("OverlayOpen"));
                yield return Frames(2);
                var toast = GameObject.Find("YAFE Bookmarks Toast");
                Assert.IsNotNull(toast, label + ": a save shows a short message");
                Rect message = CanvasRect(toast.transform);
                Vector2 canvasSize = CanvasSize();
                Assert.GreaterOrEqual(message.xMin, -canvasSize.x * 0.5f - 0.5f, label + ": the message leaves the screen on the left");
                Assert.LessOrEqual(message.xMax, canvasSize.x * 0.5f + 0.5f, label + ": the message leaves the screen on the right");
                var messageText = toast.GetComponentInChildren<TextMeshProUGUI>();
                messageText.ForceMeshUpdate();
                Assert.LessOrEqual(messageText.textBounds.size.x, message.width + 0.5f, label + ": the text of the message is wider than its box");
                Shot(label + "-saved");
            }
        }

        [UnityTest]
        public IEnumerator EveryGalleryPlaceDrawsAPicture() {
            GpuTestGuard.RequireGraphicsDevice();
            string bake = Environment.GetEnvironmentVariable("YAFE_BAKE_GALLERY");
            var capture = SceneType("YAFE.UI.BookmarkThumbnails").GetMethod("Capture", AnyStatic);
            var pageType = SceneType("YAFE.UI.YafePage");
            Assert.IsNotNull(capture, "BookmarkThumbnails.Capture");
            if (!string.IsNullOrEmpty(bake)) Directory.CreateDirectory(bake);

            yield return Open("v=1&t=cpu2d&it=60");
            foreach (var place in BookmarkGallery.Places) {
                int page = place.is3D ? 3 : 1;
                yield return ApplyAndWait(() => Call(bookmarks, "OpenGalleryPlace", place.id));
                if (place.is3D) {
                    yield return Frames(10);
                    Render3D();
                } else {
                    yield return WaitCpuFinished(180f);
                }
                var picture = (Texture2D)capture.Invoke(null, new object[] { Enum.ToObject(pageType, page), place.julia, 256 });
                Assert.IsNotNull(picture, place.id + ": no picture");
                Assert.Greater(DistinctColours(picture), 8, place.id + ": the picture is one colour");
                if (!string.IsNullOrEmpty(bake)) File.WriteAllBytes(Path.Combine(bake, place.id + ".jpg"), picture.EncodeToJPG(88));
                UnityEngine.Object.Destroy(picture);
            }

            // The same Mandelbrot places as the GPU page draws them (for a look at both).
            if (!string.IsNullOrEmpty(bake)) {
                yield return ApplyLink("v=1&t=gpu2d&it=60");
                foreach (var place in BookmarkGallery.Places) {
                    if (place.is3D || !BookmarkGallery.FitsGpu(place)) continue;
                    yield return ApplyAndWait(() => Call(bookmarks, "OpenGalleryPlace", place.id));
                    Assert.AreEqual("Gpu2D", ActivePage());
                    yield return Frames(3);
                    var picture = (Texture2D)capture.Invoke(null, new object[] { Enum.ToObject(pageType, 2), place.julia, 256 });
                    Assert.IsNotNull(picture, place.id + ": no GPU picture");
                    File.WriteAllBytes(Path.Combine(bake, place.id + ".gpu.jpg"), picture.EncodeToJPG(88));
                    UnityEngine.Object.Destroy(picture);
                }
            }
        }
    }
}
