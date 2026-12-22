using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using YAFE.GPU.TestShared;
using YAFE.UI;

namespace YAFE.Tests.UI.PlayMode {

    // The page parameters as the shell shows them, and what a change does to the fractals:
    //  - the rows of each page: id, label, shown or not, value, range, choices;
    //  - the rules between the parameters (Henriksen, 3D type, degree range);
    //  - when the CPU page draws again (on the release of a slider, not during the drag).
    // The scene classes live in Assembly-CSharp, so they are reached by name and reflection.
    public class OptionRowsPlayModeTests {

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        const string Family = "dropdown:Family Dropdown";
        const string Algorithm = "dropdown:Rendering Algorithm Dropdown";
        const string Iterations = "slider:Max Iterations Slider";
        const string Threshold = "slider:Threshold Slider";
        const string Detail = "slider:Detail Slider";
        const string Degree = "slider:Degree Slider";
        const string Parallel = "toggle:Parallel Toggle";
        const string Type3D = "dropdown:Type Dropdown";
        const string Ifs = "slider:IFS Slider";
        const string Henriksen = "Henriksen Algorithm";
        const string Escape = "Escape Algorithm";

        [SetUp]
        public void SetUp() {
            YafePrefs.DeleteAll();
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void TearDown() {
            YafePrefs.DeleteAll();
        }

        // ---- helpers ----

        static IEnumerator Open(int page, string anyRow) {
            yield return AppScene.Open(page);
            yield return AppScene.WaitShellRow(page, anyRow, r => { });
        }

        static T Get<T>(object target, string name) {
            var type = target.GetType();
            var p = type.GetProperty(name, Any);
            if (p != null) return (T)p.GetValue(target);
            var f = type.GetField(name, Any);
            Assert.IsNotNull(f, type.Name + "." + name + " not found");
            return (T)f.GetValue(target);
        }

        static Component Find(string typeName) {
            var type = AppScene.AppType(typeName);
            Assert.IsNotNull(type, typeName + " type not found");
            return (Component)UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Exclude, FindObjectsSortMode.None).Single();
        }

        static int RenderSerial(Component fractal) { return Get<int>(fractal, "RenderSerial"); }

        static IEnumerator WaitCpuFinished() {
            var views = new[] { Find("MandelbrotCPU"), Find("JuliaCPU") };
            float start = Time.realtimeSinceStartup;
            while (views.Any(v => RenderSerial(v) == 0 || !Get<bool>(Get<object>(v, "rp"), "finished"))) {
                Assert.Less(Time.realtimeSinceStartup - start, 120f, "the CPU views did not finish");
                yield return null;
            }
        }

        static string Number(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        static T Field<T>(object row, string name) where T : class { return AppScene.RowField<T>(row, name); }

        // "id | label | shown | value | range or choices"
        static string Describe(object row) {
            var visible = Field<Func<bool>>(row, "visible");
            string text = Field<string>(row, "id") + " | " + Field<string>(row, "label") + " | "
                          + (visible == null || visible() ? "shown" : "hidden");
            switch (row.GetType().Name) {
                case "SliderOption": {
                    var getMin = Field<Func<float>>(row, "getMin");
                    var getMax = Field<Func<float>>(row, "getMax");
                    float min = getMin != null ? getMin() : AppScene.RowField<float>(row, "min");
                    float max = getMax != null ? getMax() : AppScene.RowField<float>(row, "max");
                    return text + " | " + Number(Field<Func<float>>(row, "get")()) + " | " + Number(min) + ".." + Number(max)
                           + (AppScene.RowField<bool>(row, "wholeNumbers") ? " whole" : "")
                           + (AppScene.RowField<bool>(row, "logarithmic") ? " log" : "") + " '" + Field<string>(row, "format") + "'";
                }
                case "DropdownOption": {
                    var choices = Field<Func<IList<string>>>(row, "options")();
                    return text + " | " + choices[Field<Func<int>>(row, "get")()] + " | " + string.Join(", ", choices);
                }
                case "ToggleOption": {
                    var interactable = Field<Func<bool>>(row, "interactable");
                    return text + " | " + (Field<Func<bool>>(row, "get")() ? "on" : "off")
                           + (interactable == null || interactable() ? "" : " | fixed");
                }
                default:
                    return text;
            }
        }

        // The rows of the page parameters. The rows that other features register ("gpu:", "orbit:", "export:", ...)
        // have their own tests.
        static readonly string[] ParameterRows = { "dropdown:", "slider:", "toggle:", "button:" };

        static string[] ParameterRowsOf(int page) {
            var lines = AppScene.ShellRows(page).Select(Describe).ToArray();
            Debug.Log("[OptionRows] page " + page + "\n" + string.Join("\n", lines));
            return lines.Where(l => ParameterRows.Any(p => l.StartsWith(p, StringComparison.Ordinal))).ToArray();
        }

        // ---- the rows ----

        [UnityTest]
        public IEnumerator CpuPage_HasItsParameterRows() {
            yield return Open(AppScene.Cpu2D, Family);
            CollectionAssert.AreEqual(new[] {
                "dropdown:Family Dropdown | Family | shown | Polynomial | Polynomial, Burning Ship, Tricorn (Mandelbar), Celtic",
                "dropdown:Colormap Dropdown | Colormap | shown | Colormap 1 (Sin) | Colormap 1 (Sin), Colormap 2 (Cos), Colormap 3 (Tan), Gradient, Black and White, Ultra Fractal, Fire, Ocean, Grayscale smooth",
                "dropdown:Rendering Algorithm Dropdown | Algorithm | shown | Escape Algorithm | Escape Algorithm, Henriksen Algorithm, Buddhabrot, Anti-Buddhabrot, Nebulabrot",
                "slider:Max Iterations Slider | Max iterations | shown | 100 | 10..1000 whole '0'",
                "slider:Degree Slider | Polynomial degree | shown | 2 | 2..5 whole '0'",
                "slider:Threshold Slider | Escape threshold | shown | 2 | 2..150 whole '0'",
                "slider:Detail Slider | Detail | hidden | 3000 | 3000..10000 whole '0'",
                "toggle:Parallel Toggle | Multi-thread processing | shown | on",
                "dropdown:Format Mandelbrot Dropdown | Mandelbrot format | shown | PNG | PNG, JPG",
                "button:Save Mandelbrot Button | Export Mandelbrot image | shown",
                "dropdown:Format Julia Dropdown | Julia format | shown | PNG | PNG, JPG",
                "button:Save Julia Button | Export Julia image | shown",
            }, ParameterRowsOf(AppScene.Cpu2D));
        }

        [UnityTest]
        public IEnumerator GpuPage_HasItsParameterRows() {
            yield return Open(AppScene.Gpu2D, Family);
            CollectionAssert.AreEqual(new[] {
                "dropdown:Family Dropdown | Family | shown | Polynomial | Polynomial, Burning Ship, Tricorn (Mandelbar), Celtic, Phoenix, Newton",
                "dropdown:Colormap Dropdown | Colormap | shown | Colormap 1 (Sin) | Colormap 1 (Sin), Colormap 2 (Cos), Colormap 3 (Tan), Smooth Rainbow, Smooth Fire, Smooth Ocean, Smooth Ultra (gradient), Smooth Grayscale (gradient), Orbit Trap (point), Orbit Trap (line)",
                "dropdown:Rendering Algorithm Dropdown | Algorithm | shown | Escape Algorithm | Escape Algorithm, Henriksen Algorithm",
                "slider:Max Iterations Slider | Max iterations | shown | 100 | 10..10000 whole log '0'",
                "slider:Degree Slider | Polynomial degree | shown | 2 | 2..8 whole '0'",
                "slider:Threshold Slider | Escape threshold | shown | 2 | 2..150 whole '0'",
                "toggle:Smooth Toggle | Smooth movement | shown | on",
                "slider:Detail Slider | Detail | hidden | 100 | 10..1000 whole '0'",
                "dropdown:Format Mandelbrot Dropdown | Mandelbrot format | shown | PNG | PNG, JPG",
                "button:Save Mandelbrot Button | Export Mandelbrot image | shown",
                "dropdown:Format Julia Dropdown | Julia format | shown | PNG | PNG, JPG",
                "button:Save Julia Button | Export Julia image | shown",
            }, ParameterRowsOf(AppScene.Gpu2D));
        }

        [UnityTest]
        public IEnumerator Page3D_HasItsParameterRows() {
            yield return Open(AppScene.Gpu3D, Type3D);
            CollectionAssert.AreEqual(new[] {
                "dropdown:Type Dropdown | Type | shown | Mandelbulb | Mandelbulb, Sierpinski, Menger Sponge, Mandelbox, Quaternion Julia, Kaleidoscopic IFS",
                "slider:Max Iters Slider | Max iterations | shown | 64 | 64..1000 whole '0'",
                "slider:IFS Slider | IFS iterations | hidden | 1 | 1..30 whole '0'",
                "slider:Degree Slider | Degree | shown | 8 | 2..10 whole '0'",
                "toggle:Automatic Cam Toggle | Automatic camera rotation | shown | on",
                "dropdown:Resolution Dropdown | Resolution | shown | Very Low (640x360) | High (1920x1080), Medium (1280x720), Low (960x540), Very Low (640x360)",
                "dropdown:Detail Dropdown | Detail | shown | Low | Ultra, High, Medium, Low",
                "button:Save Button | Save image | shown",
            }, ParameterRowsOf(AppScene.Gpu3D));
        }

        // ---- CPU page ----

        [UnityTest]
        public IEnumerator CpuSlider_ChangesBothViews_AndDrawsOnRelease() {
            const int page = AppScene.Cpu2D;
            yield return Open(page, Iterations);
            yield return WaitCpuFinished();
            var views = new[] { Find("MandelbrotCPU"), Find("JuliaCPU") };
            var serials = views.Select(RenderSerial).ToArray();

            AppScene.MoveSlider(page, Iterations, 250f);
            AppScene.MoveSlider(page, Iterations, 300f);
            AppScene.MoveSlider(page, Threshold, 7f);
            AppScene.MoveSlider(page, Degree, 3f);
            yield return null;
            foreach (var view in views) {
                var fp = Get<object>(view, "fp");
                Assert.AreEqual(300, Get<int>(fp, "maxIters"), view.name);
                Assert.AreEqual(7, Get<int>(fp, "threshold"), view.name);
                Assert.AreEqual(3, Get<int>(fp, "degree"), view.name);
            }
            CollectionAssert.AreEqual(serials, views.Select(RenderSerial).ToArray(), "a drag does not start a render");

            AppScene.Release(page, Degree);
            CollectionAssert.AreEqual(serials.Select(s => s + 1).ToArray(), views.Select(RenderSerial).ToArray(),
                                      "the release starts one render of each view");
        }

        [UnityTest]
        public IEnumerator CpuChoice_ChangesAndDrawsBothViewsAtOnce() {
            const int page = AppScene.Cpu2D;
            yield return Open(page, Family);
            yield return WaitCpuFinished();
            var views = new[] { Find("MandelbrotCPU"), Find("JuliaCPU") };
            var serials = views.Select(RenderSerial).ToArray();

            AppScene.Choose(page, Family, "Burning Ship");
            foreach (var view in views) Assert.AreEqual("Burning Ship", Get<string>(Get<object>(view, "fp"), "family"), view.name);
            CollectionAssert.AreEqual(serials.Select(s => s + 1).ToArray(), views.Select(RenderSerial).ToArray());

            AppScene.Choose(page, Family, "Burning Ship");
            CollectionAssert.AreEqual(serials.Select(s => s + 1).ToArray(), views.Select(RenderSerial).ToArray(),
                                      "the same choice again draws nothing");
        }

        [UnityTest]
        public IEnumerator CpuHenriksen_ShowsTheDetailInPlaceOfTheThreshold() {
            const int page = AppScene.Cpu2D;
            yield return Open(page, Algorithm);
            AppScene.Choose(page, Algorithm, Henriksen);
            Assert.IsFalse(AppScene.IsShown(page, Threshold), "threshold with Henriksen");
            Assert.IsTrue(AppScene.IsShown(page, Detail), "detail with Henriksen");
            Assert.IsTrue(AppScene.IsShown(page, Degree), "degree with Henriksen");

            AppScene.Choose(page, Algorithm, Escape);
            Assert.IsTrue(AppScene.IsShown(page, Threshold), "threshold with the escape algorithm");
            Assert.IsFalse(AppScene.IsShown(page, Detail), "detail with the escape algorithm");
        }

        [UnityTest]
        public IEnumerator CpuMultiThread_SetsBothViewsAndIsSaved() {
            const int page = AppScene.Cpu2D;
            yield return Open(page, Parallel);
            yield return WaitCpuFinished();
            var views = new[] { Find("MandelbrotCPU"), Find("JuliaCPU") };
            var serials = views.Select(RenderSerial).ToArray();
            Assert.IsTrue(AppScene.IsOn(page, Parallel), "on by default");

            AppScene.Switch(page, Parallel, false);
            foreach (var view in views) Assert.IsFalse(Get<bool>(Get<object>(view, "rp"), "parallel"), view.name);
            Assert.AreEqual(0, PlayerPrefs.GetInt("yafe.parallel", 1), "saved");
            CollectionAssert.AreEqual(serials.Select(s => s + 1).ToArray(), views.Select(RenderSerial).ToArray(), "both views draw again");
        }

        // The centre and the size of a CPU view have 14 decimals, and the height follows the width: the links, the
        // bookmarks and the images of the gallery depend on these exact values.
        [UnityTest]
        public IEnumerator CpuWindow_IsRoundedTo14Decimals() {
            yield return Open(AppScene.Cpu2D, Family);
            var view = Find("MandelbrotCPU");
            const double x = -0.743643887037158704, y = 0.131825904205311970, half = 0.000000123456789012345;
            Find("InterfaceController").GetType().GetMethod("SetViewWindow").Invoke(Find("InterfaceController"),
                new object[] { view, x, y, half, half * 2.0 });
            var rp = Get<object>(view, "rp");
            Assert.AreEqual(-0.74364388703716, Get<double>(rp, "panX"), 0.0);
            Assert.AreEqual(0.13182590420531, Get<double>(rp, "panY"), 0.0);
            Assert.AreEqual(0.00000012345679, Get<double>(rp, "xmax"), 0.0);
            Assert.AreEqual(0.00000012345679, Get<double>(rp, "ymax"), 0.0);
        }

        // ---- GPU page ----

        [UnityTest]
        public IEnumerator GpuHenriksen_ForcesDegreeTwo_AndGivesTheDegreeBack() {
            const int page = AppScene.Gpu2D;
            yield return Open(page, Algorithm);
            var views = new[] { Find("MandelbrotGPU"), Find("JuliaGPU") };
            AppScene.MoveSlider(page, Degree, 4f);
            foreach (var view in views) Assert.AreEqual(4, Get<int>(Get<object>(view, "fp"), "degree"), view.name);

            AppScene.Choose(page, Algorithm, Henriksen);
            foreach (var view in views) Assert.AreEqual(2, Get<int>(Get<object>(view, "fp"), "degree"), view.name + " with Henriksen");
            Assert.IsFalse(AppScene.IsShown(page, Threshold), "threshold with Henriksen");
            Assert.IsFalse(AppScene.IsShown(page, Degree), "degree with Henriksen");
            Assert.IsTrue(AppScene.IsShown(page, Detail), "detail with Henriksen");

            AppScene.Choose(page, Algorithm, Escape);
            foreach (var view in views) Assert.AreEqual(4, Get<int>(Get<object>(view, "fp"), "degree"), view.name + " after Henriksen");
            Assert.IsTrue(AppScene.IsShown(page, Degree), "degree with the escape algorithm");
        }

        [UnityTest]
        public IEnumerator GpuFamilyWithoutHenriksen_GoesBackToTheEscapeAlgorithm() {
            const int page = AppScene.Gpu2D;
            yield return Open(page, Algorithm);
            AppScene.Choose(page, Algorithm, Henriksen);
            AppScene.Choose(page, Family, "Newton");
            Assert.AreEqual(Escape, AppScene.Choice(page, Algorithm));
            Assert.IsTrue(AppScene.IsShown(page, Threshold));
            Assert.AreEqual(3f, AppScene.SliderValue(page, Degree), "Newton starts at degree 3");
        }

        // ---- 3D page ----

        [UnityTest]
        public IEnumerator Type3D_ChoosesItsSlidersAndIterations() {
            const int page = AppScene.Gpu3D;
            yield return Open(page, Type3D);
            var raymarch = Find("RaymarchController");
            Assert.AreEqual(8, Get<int>(raymarch, "power"), "the Mandelbulb starts with power 8");

            AppScene.Choose(page, Type3D, "Menger Sponge");
            Assert.AreEqual(3, Get<int>(raymarch, "type"));
            Assert.AreEqual(4, Get<int>(raymarch, "IFSIters"), "default iterations of the type");
            Assert.AreEqual(4f, AppScene.SliderValue(page, Ifs));
            Assert.IsTrue(AppScene.IsShown(page, Ifs));
            Assert.IsFalse(AppScene.IsShown(page, Degree));

            AppScene.Choose(page, Type3D, "Mandelbulb");
            Assert.IsFalse(AppScene.IsShown(page, Ifs));
            Assert.IsTrue(AppScene.IsShown(page, Degree));
            AppScene.MoveSlider(page, Degree, 5f);
            AppScene.MoveSlider(page, "slider:Max Iters Slider", 300f);
            Assert.AreEqual(5, Get<int>(raymarch, "power"));
            Assert.AreEqual(300, Get<int>(raymarch, "maxsteps"));
        }

        // The page has two cameras, and the one that never renders comes first. A shared link can arrive while the page
        // closes: its values must reach the camera that renders.
        [UnityTest]
        public IEnumerator Options3D_StayThoseOfTheRenderingCamera_WhileThePageIsClosed() {
            yield return Open(AppScene.Gpu3D, Type3D);
            var page = Find("Fractal3D").transform.parent;
            var for3D = AppScene.AppType("YAFE.UI.PageOptions").GetMethod("For3D");
            object open = for3D.Invoke(null, new object[] { page });
            Assert.IsNotNull(open);
            AppScene.SelectPage(AppScene.Cpu2D);
            yield return null;
            Assert.IsFalse(page.gameObject.activeInHierarchy, "the 3D page is closed");
            Assert.AreSame(open, for3D.Invoke(null, new object[] { page }));
        }

        [UnityTest]
        public IEnumerator Quality3D_SetsTheImageSizeAndTheDrawDistance() {
            const int page = AppScene.Gpu3D;
            yield return Open(page, Type3D);
            var raymarch = Find("RaymarchController");
            var camera = raymarch.GetComponent<Camera>();
            var widths = new Dictionary<string, int> {
                { "High (1920x1080)", 1920 }, { "Medium (1280x720)", 1280 }, { "Low (960x540)", 960 }, { "Very Low (640x360)", 640 },
            };
            foreach (var choice in widths) {
                AppScene.Choose(page, "dropdown:Resolution Dropdown", choice.Key);
                Assert.AreEqual(choice.Value, camera.targetTexture.width, choice.Key);
                var image = GameObject.FindGameObjectWithTag("Mandelbulb").GetComponent<UnityEngine.UI.RawImage>();
                Assert.AreSame(camera.targetTexture, image.texture, "the view shows the image of the camera");
            }
            var distances = new Dictionary<string, float> { { "Ultra", 10000f }, { "High", 5000f }, { "Medium", 2500f }, { "Low", 1000f } };
            foreach (var choice in distances) {
                AppScene.Choose(page, "dropdown:Detail Dropdown", choice.Key);
                Assert.AreEqual(choice.Value, Convert.ToSingle(Get<object>(raymarch, "_RaymarchDrawDistance")), choice.Key);
            }
        }

        [UnityTest]
        public IEnumerator Rotation3D_FollowsItsRow() {
            const int page = AppScene.Gpu3D;
            const string rotation = "toggle:Automatic Cam Toggle";
            yield return Open(page, rotation);
            var raymarch = Find("RaymarchController");
            Assert.IsTrue(AppScene.IsOn(page, rotation), "on at the start");
            Assert.IsTrue(Get<bool>(raymarch, "continuousCameraMotion"));
            AppScene.Switch(page, rotation, false);
            yield return null;
            yield return null;
            Assert.IsFalse(Get<bool>(raymarch, "continuousCameraMotion"));
        }
    }
}
