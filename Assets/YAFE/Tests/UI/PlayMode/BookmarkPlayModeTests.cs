using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using YAFE.GPU.TestShared;
using YAFE.UI;

namespace YAFE.Tests.UI.PlayMode {

    // Drives the bookmark feature in the app scene through BookmarkController and the shell's library: the rows of
    // the shell options, save, rename, open and delete, the dialogs, the list file, the pictures and the gallery of
    // famous places. The layout of the library is tested in ToolkitShellM3PlayModeTests.
    // The scene classes live in Assembly-CSharp, so they are reached by name and reflection.
    // The list file goes to a temporary directory (BookmarkController.DirectoryOverride), never to the real one.
    //
    // Optional output for a look at the result (both need a graphics device):
    //   YAFE_BAKE_GALLERY=<dir>    the pictures of the gallery places as <id>.jpg
    public class BookmarkPlayModeTests {

        const string SceneName = "FractalsUIScene";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        string directory;
        Type controllerType;
        Component bookmarks, viewLink;

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            AppScene.SkipWelcome();
            ViewLinkBridge.SetStartupHash(null);
            LogAssert.ignoreFailingMessages = true;
            controllerType = SceneType("YAFE.UI.BookmarkController");
            directory = Path.Combine(Application.temporaryCachePath, "yafe-bookmark-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            SetStatic(controllerType, "DirectoryOverride", directory);
            SetStatic(controllerType, "TextPrompt", null);
        }

        [TearDown]
        public void TearDown() {
            BookmarkBridge.FlushOverride = null;
            SetStatic(controllerType, "DirectoryOverride", null);
            SetStatic(controllerType, "TextPrompt", null);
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


        // ---- the bookmark surface of the shell ----

        object Surface() {
            var overlay = Get<object>(bookmarks, "Overlay");
            Assert.IsNotNull(overlay, "the bookmark surface (the shell library) is not there");
            return overlay;
        }

        int RowCount() { return Get<int>(Surface(), "RowCount"); }

        // A field of the request of the open dialog (BookmarkDialogRequest lives in Assembly-CSharp).
        string DialogField(string name) {
            Assert.IsTrue(Flag("DialogOpen"), "no dialog is open");
            return Get<string>(Get<object>(Get<object>(Surface(), "Dialog"), "Request"), name);
        }

        static int PageNumber(string page) {
            switch (page) {
                case "Cpu2D": return AppScene.Cpu2D;
                case "Gpu2D": return AppScene.Gpu2D;
                case "Gpu3D": return AppScene.Gpu3D;
            }
            Assert.Fail("no options on the page " + page);
            return 0;
        }

        // Clicks a button row of the shell options of the open page ("bookmarks:save", "bookmarks:open", ...).
        IEnumerator ClickOption(string id) {
            object row = null;
            yield return AppScene.WaitShellRow(PageNumber(ActivePage()), id, r => row = r);
            AppScene.RowField<Action>(row, "click")();
        }

        bool Flag(string name) { return Get<bool>(bookmarks, name); }
        string Text(string name) { return Get<string>(bookmarks, name); }

        // Saves the current view under a name, through the dialog.
        void SaveAs(string name, int choice = -1) {
            Call(bookmarks, "SaveCurrentView");
            Assert.IsTrue(Flag("DialogOpen"), "the save dialog did not open");
            if (choice >= 0) Call(bookmarks, "DialogChoose", choice);
            if (name != null) Call(bookmarks, "DialogSetText", name);
            Call(bookmarks, "DialogConfirm");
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


        // ---- tests ----

        [UnityTest]
        public IEnumerator TheShellOptionsHaveTheBookmarkRows() {
            yield return Open("v=1&t=cpu2d&it=60");
            foreach (string id in new[] { "bookmarks:save", "bookmarks:open", "bookmarks:gallery" }) {
                object row = null;
                yield return AppScene.WaitShellRow(AppScene.Cpu2D, id, r => row = r);
                Assert.IsNotNull(AppScene.RowField<Action>(row, "click"), id + " has no action");
            }

            yield return ClickOption("bookmarks:open");
            yield return Frames(2);
            Assert.IsTrue(Flag("ListOpen"), "the list did not open");
            Assert.AreEqual("Mine", Text("CurrentTab"));
            Assert.AreEqual(0, RowCount(), "a new profile has no bookmarks");

            yield return ClickOption("bookmarks:gallery");
            yield return Frames(2);
            Assert.AreEqual("Gallery", Text("CurrentTab"));
            Assert.AreEqual(BookmarkGallery.Places.Count, RowCount());
            Call(bookmarks, "OpenList");
            yield return Frames(2);
            Assert.AreEqual("Mine", Text("CurrentTab"));
            Call(bookmarks, "CloseOverlay");
            Assert.IsFalse(Flag("OverlayOpen"));
        }

        [UnityTest]
        public IEnumerator SaveRenameOpenDeleteAndPersist() {
            yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&cr=-0.8&ci=0.156&it=120");
            Assert.AreEqual(0, Store().Count);

            // Save, from the row of the shell options.
            yield return ClickOption("bookmarks:save");
            Assert.IsTrue(Flag("DialogOpen"), "the save dialog did not open");
            Assert.AreEqual("Save bookmark", Text("DialogTitle"));
            Assert.AreEqual("Mandelbrot -0.75 + 0.1i", Text("DialogText"), "the proposed name");
            Call(bookmarks, "DialogSetText", "  My   place\n");
            Assert.AreEqual("My place", Text("DialogText"), "the name is one clean line");
            Call(bookmarks, "DialogConfirm");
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
            Assert.AreEqual("CPU 2D, Mandelbrot view, zoom 40x", BookmarkText.Subtitle(state));
            Assert.AreEqual("Saved bookmark 'My place'.", Text("LastMessage"));
            Assert.AreEqual("file", Text("LastStorageResult"));
            Assert.IsTrue(File.Exists(BookmarkFile.PathIn(directory)), "the list file");
            Assert.AreEqual(1, BookmarkFile.Load(directory, out var report).Count);
            Assert.IsFalse(report.unreadable);
            yield return WaitNoPendingPicture(60f);

            // Rename.
            Call(bookmarks, "OpenList");
            yield return Frames(2);
            Assert.AreEqual(1, RowCount());
            Call(bookmarks, "RenameBookmarkAt", 0);
            Assert.AreEqual("Rename bookmark", Text("DialogTitle"));
            Assert.AreEqual("My place", Text("DialogText"));
            Call(bookmarks, "DialogSetText", "Seahorses");
            Call(bookmarks, "DialogConfirm");
            Assert.IsFalse(Flag("DialogOpen"));
            Assert.AreEqual("Seahorses", Store().Items[0].name);

            // An empty name keeps the old name.
            Call(bookmarks, "RenameBookmarkAt", 0);
            Call(bookmarks, "DialogSetText", "   ");
            Call(bookmarks, "DialogConfirm");
            Assert.AreEqual("Seahorses", Store().Items[0].name);
            Call(bookmarks, "CloseOverlay");

            // A new session with another view: the bookmark is there.
            string id = Store().Items[0].id, hash = Store().Items[0].hash;
            yield return Open("v=1&t=cpu2d&mx=0.3&my=0&mz=1&it=50");
            Assert.AreEqual(1, Store().Count, "the bookmark persists between sessions");
            Assert.AreEqual("Seahorses", Store().Items[0].name);
            Assert.AreEqual(id, Store().Items[0].id);
            Assert.AreEqual(hash, Store().Items[0].hash);
            yield return WaitCpuFinished(60f);

            // Open the bookmark.
            Call(bookmarks, "OpenList");
            yield return ApplyAndWait(() => Call(bookmarks, "OpenBookmarkAt", 0));
            Assert.IsFalse(Flag("OverlayOpen"), "no dialog after a bookmark opens");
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
            Call(bookmarks, "DeleteBookmarkAt", 0);
            Assert.AreEqual("Delete bookmark?", Text("DialogTitle"));
            StringAssert.Contains("Seahorses", DialogField("message"));
            Call(bookmarks, "DialogCancel");
            Assert.AreEqual(1, Store().Count, "Cancel keeps the bookmark");
            Call(bookmarks, "DeleteBookmarkAt", 0);
            Call(bookmarks, "DialogConfirm");
            Assert.AreEqual(0, Store().Count);
            yield return Frames(3);
            Assert.AreEqual(0, RowCount());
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

            SaveAs("Orbit");
            Assert.AreEqual(1, Store().Count);
            StringAssert.Contains("alg=Buddhabrot", Store().Items[0].hash);
            Assert.IsEmpty(Store().Items[0].thumb, "no picture while the accumulation runs");
            Assert.IsTrue(Flag("ThumbnailPending"), "the picture is to come");

            // The bookmark waits while the accumulation runs ...
            yield return new WaitForSecondsRealtime(1f);
            Assert.IsTrue(Get<bool>(m, "BuddhabrotRunning"), "the accumulation ended before the test stopped it");
            Assert.IsTrue(Flag("ThumbnailPending"), "the bookmark stopped to wait for its picture");
            // ... and gets the picture when it ends (as with the stop row of the shell options).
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
            Call(bookmarks, "DialogChoose", 1);
            Assert.AreEqual("Julia c = -0.8 + 0.156i", Text("DialogText"), "the proposed name follows the choice");
            Call(bookmarks, "DialogConfirm");
            Assert.AreEqual(1, Store().Count);
            Assert.AreEqual("Julia c = -0.8 + 0.156i", Store().Items[0].name);
            Assert.IsTrue(BookmarkStore.StateOf(Store().Items[0]).juliaView);
            StringAssert.Contains("w=j", Store().Items[0].hash);

            // A name the user typed stays when the choice changes; the same view gets another proposed name.
            Call(bookmarks, "SaveCurrentView");
            Assert.AreEqual("Mandelbrot -0.75 + 0.1i", Text("DialogText"));
            Call(bookmarks, "DialogChoose", 1);
            Assert.AreEqual("Julia c = -0.8 + 0.156i (2)", Text("DialogText"), "a second bookmark of a view gets a number");
            Call(bookmarks, "DialogSetText", "Mine");
            Call(bookmarks, "DialogChoose", 0);
            Assert.AreEqual("Mine", Text("DialogText"));
            Call(bookmarks, "DialogCancel");
            Assert.AreEqual(1, Store().Count, "Cancel saves nothing");
            Assert.IsFalse(Flag("OverlayOpen"));

            // The newest bookmark is the first row.
            SaveAs("Second");
            Assert.AreEqual("Second", Store().Items[0].name);
            Assert.IsFalse(BookmarkStore.StateOf(Store().Items[0]).juliaView);

            // Save with the list open: the list shows the new row.
            Call(bookmarks, "OpenList");
            SaveAs("Third");
            yield return Frames(3);
            Assert.AreEqual("Third", Store().Items[0].name);
            Assert.AreEqual(3, RowCount());
        }

        [UnityTest]
        public IEnumerator ANameCanComeFromThePrompt() {
            string asked = null;
            string answer = "Vallée des hippocampes";
            Func<string, string, string> prompt = (title, current) => { asked = title + "|" + current; return answer; };
            SetStatic(controllerType, "TextPrompt", prompt);
            yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&it=60");
            Call(bookmarks, "SaveCurrentView");
            var dialog = Get<object>(Surface(), "Dialog");
            Assert.IsNotNull(Get<Func<string, string, string>>(dialog, "Prompt"), "the field asks through the prompt");
            Call(dialog, "AskText");
            Assert.AreEqual("Save bookmark|Mandelbrot -0.75 + 0.1i", asked);
            Assert.AreEqual("Vallée des hippocampes", Text("DialogText"), "the accents stay");
            answer = null; // the user cancels the prompt: the text stays
            Call(dialog, "AskText");
            Assert.AreEqual("Vallée des hippocampes", Text("DialogText"));
            Call(bookmarks, "DialogConfirm");
            Assert.AreEqual("Vallée des hippocampes", Store().Items[0].name);
        }

        // The browser build: the list is saved when the browser says so (local issue 68).
        [UnityTest]
        public IEnumerator TheMessageSavedComesAfterTheAnswerOfTheBrowser() {
            int asked = 0, saved = 0;
            BookmarkBridge.FlushOverride = (target, method) => { asked++; return true; };
            Action<string> onSaved = id => saved++;
            controllerType.GetEvent("Saved").AddEventHandler(null, onSaved);
            try {
                yield return Open("v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.05&it=60");
                yield return WaitCpuFinished(60f);   // the picture is part of the save
                Call(bookmarks, "SaveCurrentView");
                Call(bookmarks, "DialogSetText", "Not stored");
                Call(bookmarks, "DialogConfirm");
                Assert.IsFalse(Flag("ThumbnailPending"), "the picture would be another write");
                Assert.AreEqual(1, asked);
                Assert.AreEqual("", Text("LastStorageResult"));
                StringAssert.DoesNotContain("Saved", Text("LastMessage"), "no answer yet");
                Call(bookmarks, "OnStorageFlushed", "error: QuotaExceededError");
                Assert.AreEqual("The browser did not store the bookmark list.", Text("LastMessage"));
                Assert.AreEqual(0, saved, "no success feedback");

                Call(bookmarks, "RenameBookmarkAt", 0);
                Call(bookmarks, "DialogSetText", "Other name");
                Call(bookmarks, "DialogConfirm");
                Call(bookmarks, "OnStorageFlushed", "error: QuotaExceededError");
                Assert.AreEqual("The browser did not store the bookmark list.", Text("LastMessage"));

                Call(bookmarks, "SaveCurrentView");
                Call(bookmarks, "DialogSetText", "Stored");
                Call(bookmarks, "DialogConfirm");
                Call(bookmarks, "OnStorageFlushed", "ok");
                Assert.AreEqual("Saved bookmark 'Stored'.", Text("LastMessage"));
                Assert.AreEqual(1, saved);

                Call(bookmarks, "DeleteBookmarkAt", 0);
                Call(bookmarks, "DialogConfirm");
                Assert.AreEqual("Saved bookmark 'Stored'.", Text("LastMessage"), "no answer yet");
                Call(bookmarks, "OnStorageFlushed", "ok");
                Assert.AreEqual("Deleted bookmark 'Stored'.", Text("LastMessage"));
            } finally {
                controllerType.GetEvent("Saved").RemoveEventHandler(null, onSaved);
            }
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
            StringAssert.Contains("full", DialogField("message"));
            Assert.IsNull(DialogField("cancelLabel"), "a message has one button");
            Call(bookmarks, "DialogConfirm");
            Assert.IsFalse(Flag("OverlayOpen"));
            Assert.AreEqual(BookmarkStore.MaxCount, Store().Count);

            Call(bookmarks, "OpenList");
            yield return Frames(3);
            Assert.AreEqual(BookmarkStore.MaxCount, RowCount());
            Assert.AreEqual("Place 99", Store().Items[0].name, "the newest bookmark is first");
            Call(bookmarks, "DeleteBookmarkAt", 0);
            Call(bookmarks, "DialogConfirm");
            Assert.AreEqual(BookmarkStore.MaxCount - 1, Store().Count);
            Call(bookmarks, "SaveCurrentView");
            Assert.AreEqual("Save bookmark", Text("DialogTitle"), "a list with room takes a new bookmark");
        }

        [UnityTest]
        public IEnumerator GalleryPlacesOpenOnTheCpuPage() {
            yield return Open("v=1&t=cpu2d&it=60");
            foreach (var place in BookmarkGallery.Places) {
                if (place.is3D) continue;
                yield return WaitCpuFinished(120f);
                Call(bookmarks, "OpenGallery");
                yield return ApplyAndWait(() => Call(bookmarks, "OpenGalleryPlace", place.id));
                Assert.IsFalse(Flag("OverlayOpen"), "no dialog after a place opens");
                Assert.AreEqual("Cpu2D", ActivePage(), place.id + " stays on the CPU page");
                const int page = AppScene.Cpu2D;
                yield return AppScene.WaitShellRow(page, "dropdown:Family Dropdown", r => { });
                Assert.AreEqual(BookmarkGallery.Family, AppScene.Choice(page, "dropdown:Family Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.Algorithm, AppScene.Choice(page, "dropdown:Rendering Algorithm Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.CpuColormap, AppScene.Choice(page, "dropdown:Colormap Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.Degree2D, AppScene.SliderValue(page, "slider:Degree Slider"), 1e-6, place.id);
                Assert.AreEqual(place.iterations, AppScene.SliderValue(page, "slider:Max Iterations Slider"), 1e-6, place.id + " iterations");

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
                yield return ApplyAndWait(() => Call(bookmarks, "OpenGalleryPlace", place.id));
                Assert.AreEqual("Gpu2D", ActivePage(), place.id + " stays on the GPU page");

                const int page = AppScene.Gpu2D;
                yield return AppScene.WaitShellRow(page, "dropdown:Family Dropdown", r => { });
                Assert.AreEqual(BookmarkGallery.Family, AppScene.Choice(page, "dropdown:Family Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.Algorithm, AppScene.Choice(page, "dropdown:Rendering Algorithm Dropdown"), place.id);
                Assert.AreEqual(BookmarkGallery.GpuColormap, AppScene.Choice(page, "dropdown:Colormap Dropdown"), place.id);
                Assert.AreEqual(place.iterations, AppScene.SliderValue(page, "slider:Max Iterations Slider"), 1e-6, place.id + " iterations");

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
            yield return ApplyAndWait(() => Call(bookmarks, "OpenGalleryPlace", rabbit.id));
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
            yield return ApplyAndWait(() => Call(bookmarks, "OpenGalleryPlace", place.id));
            Assert.AreEqual("Gpu3D", ActivePage());
            const int page = AppScene.Gpu3D;
            yield return AppScene.WaitShellRow(page, "dropdown:Type Dropdown", r => { });
            Assert.AreEqual(place.type3D, AppScene.Choice(page, "dropdown:Type Dropdown"));
            Assert.AreEqual(place.degree, AppScene.SliderValue(page, "slider:Degree Slider"), 1e-6);
            var raymarch = (Component)SceneType("YAFE.UI.GpuCatalogOptions").GetMethod("ActiveRaymarch", AnyStatic)
                .Invoke(null, new object[] { PageRoot(page) });
            var p = raymarch.transform.position;
            Assert.AreEqual(place.position[0], p.x, 1e-3f);
            Assert.AreEqual(place.position[1], p.y, 1e-3f);
            Assert.AreEqual(place.position[2], p.z, 1e-3f);
            // The camera looks at the fractal: the origin is on its forward axis.
            Vector3 toOrigin = (-p).normalized;
            Assert.Greater(Vector3.Dot(raymarch.transform.forward, toOrigin), 0.999f, "the camera looks at the origin");

            // While a dialog is open the 3D page does not read the keyboard (W A S D, R, Escape). The shell's list
            // is a panel beside the fractal, so the page keeps its input while the list is open.
            var camera = raymarch.GetComponent("SimpleCameraController") as Behaviour;
            var fractal = raymarch.GetComponent("Fractal3D") as Behaviour;
            Assert.IsNotNull(camera, "SimpleCameraController");
            Assert.IsNotNull(fractal, "Fractal3D");
            Assert.IsTrue(camera.enabled && fractal.enabled);
            Call(bookmarks, "SaveCurrentView");
            Assert.IsTrue(Flag("DialogOpen"));
            Assert.IsFalse(camera.enabled, "the camera input rests while the dialog is open");
            Assert.IsFalse(fractal.enabled, "the reset key rests while the dialog is open");
            Call(bookmarks, "DialogCancel");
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
            yield return ApplyAndWait(() => Call(bookmarks, "OpenBookmarkAt", 0));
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
