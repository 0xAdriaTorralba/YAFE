using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using YAFE.GPU.TestShared;
using YAFE.Numerics;

namespace YAFE.GPU.Tests {

    /// The view cache of the 2D GPU views (docs/deep-zoom/DESIGN.md, section 14): the picture in the texture is
    /// the picture of a direct draw, and the fractal shader draws only when the view changes.
    public class ViewCacheTests {

        const int W = 320, H = 200;
        static readonly Rect WholeView = new Rect(0f, 0f, 1f, 1f);

        /// Bar 1 of section 14: at least this many percent of the pixels are equal within 2/255 in each channel.
        const double SamePictureBar = 99.0;

        ViewCache cache;
        Material material;
        int frame;
        double now;
        float shaderTime;

        [SetUp]
        public void SetUp() {
            GpuTestGuard.RequireGraphicsDevice();
            cache = new ViewCache();
            frame = 1;
            now = 100.0;
            shaderTime = 0f;
        }

        [TearDown]
        public void TearDown() {
            if (cache != null) cache.Release();
            if (material != null) UnityEngine.Object.DestroyImmediate(material);
            material = null;
        }

        // ---- views ----

        // A view that is not symmetric: a flipped picture is another picture.
        static Fractal2DSettings Whole() {
            return FrameTimeBench.View(-0.6, 0.45, 1.6, 300);
        }

        static Fractal2DSettings View(string name) {
            switch (name) {
                case "whole": return Whole();
                case "double-single": return FrameTimeBench.View(-0.743643887037151, 0.131825904205330, 1e-6, 1000);
                case "valley_1e-30":
                    if (!FractalShaderSetup.PerturbationSupported) Assert.Ignore("no float textures: no perturbation path");
                    return DeepZoomViews.Settings(DeepZoomViews.HighCounts[0], 2);
            }
            throw new ArgumentException(name);
        }

        // ---- helpers ----

        ViewCacheBudget Budget(double unitsPerFrame) {
            cache.Budget = new ViewCacheBudget { Adaptive = false, UnitsPerFrame = unitsPerFrame };
            return cache.Budget;
        }

        // The budget of 1 / parts of the picture for one frame.
        ViewCacheBudget SmallBudget(Fractal2DSettings s, int parts, int width = W, int height = H) {
            return Budget(ViewCacheBudget.Units((double)width * height, s) / parts);
        }

        bool Step(Fractal2DSettings s, int width = W, int height = H, Rect? uv = null, double seconds = 0.016) {
            if (material == null) material = FractalShaderSetup.CreateMaterial(s);
            else FractalShaderSetup.Apply(material, s);
            now += seconds;
            return cache.Step(material, s, width, height, uv ?? WholeView, now, frame++, seconds, shaderTime);
        }

        void StepUntilComplete(Fractal2DSettings s, int width = W, int height = H, Rect? uv = null) {
            for (int i = 0; i < 2000 && !cache.Complete; i++) Step(s, width, height, uv, 0.2);
            Assert.IsTrue(cache.Complete, "the picture is complete");
        }

        static Texture2D Read(Texture texture, int width, int height) {
            var previous = RenderTexture.active;
            RenderTexture.active = (RenderTexture)texture;
            var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            copy.Apply();
            RenderTexture.active = previous;
            return copy;
        }

        // One direct draw of the view, as the page drew it before the cache (the square view on the whole target).
        static Texture2D Direct(Fractal2DSettings s, int width, int height) {
            Material m = FractalShaderSetup.CreateMaterial(s);
            var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try {
                Graphics.Blit(null, target, m);
                return Read(target, width, height);
            } finally {
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(m);
            }
        }

        // Percent of the pixels that are equal within 2/255 in each channel. (x0, y0): where a starts in b.
        static double Same(Texture2D a, Texture2D b, int x0 = 0, int y0 = 0, bool flipB = false) {
            Color32[] pa = a.GetPixels32(), pb = b.GetPixels32();
            int same = 0;
            for (int y = 0; y < a.height; y++) {
                int yb = flipB ? b.height - 1 - (y + y0) : y + y0;
                for (int x = 0; x < a.width; x++) {
                    Color32 ca = pa[y * a.width + x], cb = pb[yb * b.width + x + x0];
                    if (Math.Abs(ca.r - cb.r) <= 2 && Math.Abs(ca.g - cb.g) <= 2 && Math.Abs(ca.b - cb.b) <= 2) same++;
                }
            }
            return 100.0 * same / (a.width * a.height);
        }

        static int Colours(Texture2D t) {
            var set = new System.Collections.Generic.HashSet<int>();
            foreach (Color32 c in t.GetPixels32()) set.Add((c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3));
            return set.Count;
        }

        // ---- the picture ----

        [Test]
        public void CompletePicture_InOneDraw_IsThePictureOfADirectDraw(
                [Values("whole", "double-single", "valley_1e-30")] string name) {
            Fractal2DSettings s = View(name);
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            Assert.IsTrue(Step(s));
            Assert.IsTrue(cache.Complete, "a budget for the whole picture gives it in the first frame");
            Assert.AreEqual(1, cache.FullDraws);
            Assert.AreEqual(1, cache.Draws);
            Texture2D direct = Direct(s, W, H);
            Assert.Greater(Colours(direct), 8, "the view has a picture");
            double same = Same(Read(cache.Shown, W, H), direct);
            Debug.Log("[ViewCacheTests] " + name + ", one draw: " + same.ToString("F3") + " % of the pixels are equal");
            Assert.GreaterOrEqual(same, SamePictureBar);
        }

        [Test]
        public void CompletePicture_InStrips_IsThePictureOfADirectDraw(
                [Values("whole", "double-single", "valley_1e-30")] string name) {
            Fractal2DSettings s = View(name);
            SmallBudget(s, 20);
            Assert.IsTrue(Step(s));
            Assert.AreEqual(ViewCache.Phase.Preview, cache.State, "a small budget gives a preview first");
            Assert.AreEqual(1, cache.PreviewDraws);
            Assert.Less(cache.PreviewWidth * cache.PreviewHeight, W * H / 15);
            Assert.Greater(cache.PreviewWidth * cache.PreviewHeight, W * H / 25);

            Step(s, seconds: 0.05);
            Assert.AreEqual(ViewCache.Phase.Preview, cache.State, "the preview stays for the settle time");
            Assert.AreEqual(1, cache.Draws);

            Step(s, seconds: ViewCache.SettleSeconds);
            Assert.AreEqual(ViewCache.Phase.Strips, cache.State);
            Assert.AreEqual(1, cache.StripDraws, "the first strip comes in the frame that starts the strips");
            StepUntilComplete(s);
            Assert.AreEqual(20, cache.StripDraws, "one strip of the budget for each frame");
            Assert.AreEqual(0, cache.FullDraws);

            double same = Same(Read(cache.Shown, W, H), Direct(s, W, H));
            Debug.Log("[ViewCacheTests] " + name + ", strips: " + same.ToString("F3") + " % of the pixels are equal");
            Assert.GreaterOrEqual(same, SamePictureBar);
        }

        [Test]
        public void Preview_IsTheDirectDrawOfItsSize() {
            Fractal2DSettings s = Whole();
            SmallBudget(s, 16);
            Step(s);
            Assert.AreEqual(ViewCache.Phase.Preview, cache.State);
            int w = cache.PreviewWidth, h = cache.PreviewHeight;
            Assert.AreEqual(W / 4, w);
            Assert.AreEqual(H / 4, h);
            Assert.AreEqual((float)w / W, cache.ShownPart.x, 1e-6f);
            Assert.AreEqual((float)h / H, cache.ShownPart.y, 1e-6f);
            // The preview is in the lower left part of its texture.
            Texture2D preview = Read(cache.Shown, w, h);
            Texture2D direct = Direct(s, w, h);
            Assert.GreaterOrEqual(Same(preview, direct), SamePictureBar);
            Assert.Less(Same(preview, direct, 0, 0, true), 95.0, "the flipped picture is another picture");
        }

        [Test]
        public void SmallestPreview_HasOneSixteenthOfTheWidthAndTheHeight() {
            Fractal2DSettings s = Whole();
            SmallBudget(s, 100000);
            Step(s);
            Assert.AreEqual(W / 16, cache.PreviewWidth);
            Assert.AreEqual(Mathf.RoundToInt(H / 16f), cache.PreviewHeight);
        }

        [Test]
        public void Strips_ReplaceTheStretchedPreviewFromTheTop() {
            Fractal2DSettings s = Whole();
            SmallBudget(s, 4);
            Step(s);
            Step(s, seconds: ViewCache.SettleSeconds);
            Assert.AreEqual(ViewCache.Phase.Strips, cache.State);
            Assert.AreEqual(1, cache.StripDraws);
            Texture2D mixed = Read(cache.Shown, W, H);
            Texture2D direct = Direct(s, W, H);
            // The top quarter is the complete picture; the rest is the preview, stretched and upright.
            var top = new Texture2D(W, H / 4, TextureFormat.RGBA32, false);
            top.SetPixels(0, 0, W, H / 4, mixed.GetPixels(0, H - H / 4, W, H / 4));
            top.Apply();
            Assert.GreaterOrEqual(Same(top, direct, 0, H - H / 4), SamePictureBar, "the rows of the first strip");
            double upright = MeanDifference(mixed, direct, false), flipped = MeanDifference(mixed, direct, true);
            Assert.Less(upright, 0.5 * flipped, "the stretched preview is upright (" + upright + " against " + flipped + ")");
            Assert.Less(Same(mixed, direct), 99.9, "the rest is not the complete picture yet");
        }

        static double MeanDifference(Texture2D a, Texture2D b, bool flipB) {
            Color32[] pa = a.GetPixels32(), pb = b.GetPixels32();
            double sum = 0.0;
            for (int y = 0; y < a.height; y++) {
                int yb = flipB ? a.height - 1 - y : y;
                for (int x = 0; x < a.width; x++) {
                    Color32 ca = pa[y * a.width + x], cb = pb[yb * a.width + x];
                    sum += Math.Abs(ca.r - cb.r) + Math.Abs(ca.g - cb.g) + Math.Abs(ca.b - cb.b);
                }
            }
            return sum / (3.0 * 255.0 * a.width * a.height);
        }

        [Test]
        public void VisiblePart_IsThatPartOfTheWholePicture() {
            Fractal2DSettings s = Whole();
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            // The pixels 40..360 x 100..300 of a square view of 400 x 400 pixels.
            var part = new Rect(0.1f, 0.25f, 0.8f, 0.5f);
            Assert.IsTrue(Step(s, W, H, part));
            Assert.IsTrue(cache.Complete);
            double same = Same(Read(cache.Shown, W, H), Direct(s, 400, 400), 40, 100);
            Debug.Log("[ViewCacheTests] visible part: " + same.ToString("F3") + " % of the pixels are equal");
            Assert.GreaterOrEqual(same, SamePictureBar);
        }

        [Test]
        public void VisiblePart_InStrips_IsThatPartOfTheWholePicture() {
            Fractal2DSettings s = Whole();
            SmallBudget(s, 7);
            var part = new Rect(0.1f, 0.25f, 0.8f, 0.5f);
            Step(s, W, H, part);
            StepUntilComplete(s, W, H, part);
            Assert.Greater(cache.StripDraws, 6);
            Assert.GreaterOrEqual(Same(Read(cache.Shown, W, H), Direct(s, 400, 400), 40, 100), SamePictureBar);
        }

        // ---- when the fractal shader draws ----

        [Test]
        public void AViewThatDoesNotChange_IsNotDrawnAgain() {
            Fractal2DSettings s = Whole();
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            Step(s);
            Assert.AreEqual(1, cache.Draws);
            for (int i = 0; i < 30; i++) Assert.IsTrue(Step(s));
            Assert.AreEqual(1, cache.Draws, "30 frames at rest");
            Assert.IsTrue(cache.Complete);
        }

        [Test]
        public void AChangeOfTheView_DrawsOneTime() {
            Fractal2DSettings s = Whole();
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            Step(s);
            int draws = cache.Draws;
            Action<string, Action> change = (what, apply) => {
                apply();
                Step(s);
                Assert.AreEqual(draws + 1, cache.Draws, what);
                Step(s);
                Step(s);
                Assert.AreEqual(draws + 1, cache.Draws, what + ", then at rest");
                draws = cache.Draws;
            };
            change("centre", () => s.panX += 0.01);
            change("size", () => s.zoom *= 0.9);
            change("iterations", () => s.iterations = 400);
            change("palette offset", () => s.paletteOffset = 0.25f);
            change("colour mode", () => s.colorMode = "Smooth Ultra (gradient)");
            change("origin", () => s.originX = DeepNumber.FromDouble(0.001));
            change("seed of a Julia view", () => { s.julia = true; s.seedX = 0.3f; });
        }

        [Test]
        public void AChangeOfTheSizeOrOfTheVisiblePart_DrawsOneTime() {
            Fractal2DSettings s = Whole();
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            Step(s);
            Step(s, W, H, new Rect(0.1f, 0f, 0.8f, 1f));
            Assert.AreEqual(2, cache.Draws, "visible part");
            Step(s, W, H, new Rect(0.1f, 0f, 0.8f, 1f));
            Assert.AreEqual(2, cache.Draws);
            Step(s, W + 10, H, new Rect(0.1f, 0f, 0.8f, 1f));
            Assert.AreEqual(3, cache.Draws, "size");
            Assert.AreEqual(W + 10, cache.Shown.width);
            Assert.AreEqual(W + 10, cache.Width);
        }

        [Test]
        public void PaletteCycling_DrawsForEachFrame() {
            Fractal2DSettings s = Whole();
            s.cycleSpeed = 0.1f;
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            for (int i = 0; i < 5; i++) Step(s);
            Assert.AreEqual(5, cache.Draws);
        }

        [Test]
        public void PaletteCycling_HasThePhaseOfTheShaderTime() {
            Fractal2DSettings s = Whole();
            s.colorMode = "Smooth Rainbow";
            s.paletteOffset = 0.1f;
            s.cycleSpeed = 0.2f;
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            shaderTime = 3f;
            Step(s);
            Texture2D atThree = Read(cache.Shown, W, H);
            // The picture of the view with the phase as a fixed offset (the export does the same).
            Fractal2DSettings still = s.Clone();
            still.paletteOffset = 0.1f + 3f * 0.2f;
            still.cycleSpeed = 0f;
            Assert.GreaterOrEqual(Same(atThree, Direct(still, W, H)), SamePictureBar, "the phase at 3 s");
            shaderTime = 4.3f;
            Step(s);
            Assert.Less(Same(Read(cache.Shown, W, H), atThree), 90.0, "another time gives other colours");
            // The material keeps the values of the settings after the draw.
            Assert.AreEqual(0.1f, material.GetFloat("_PaletteOffset"), 1e-6f);
            Assert.AreEqual(0.2f, material.GetFloat("_CycleSpeed"), 1e-6f);
        }

        [Test]
        public void NewColoursInACustomPalette_DrawAgain() {
            var names = new[] { "View cache test" };
            try {
                FractalCatalog.SetCustomPalettes(names, new[] { Table(new Color32(200, 40, 40, 255)) });
                Fractal2DSettings s = Whole();
                s.colorMode = names[0];
                Budget(ViewCacheBudget.MaxUnits * 1e3);
                Step(s);
                Step(s);
                Assert.AreEqual(1, cache.Draws);
                Texture2D red = Read(cache.Shown, W, H);

                // The palette editor gives new colours to the palette of the page: the settings do not change.
                FractalCatalog.SetCustomPalettes(names, new[] { Table(new Color32(40, 40, 200, 255)) });
                Step(s);
                Assert.AreEqual(2, cache.Draws, "new colours");
                Assert.Less(Same(Read(cache.Shown, W, H), red), 90.0, "the picture has the new colours");

                // The same colours again: the palette keeps its definition.
                FractalCatalog.SetCustomPalettes(names, new[] { Table(new Color32(40, 40, 200, 255)) });
                Step(s);
                Assert.AreEqual(2, cache.Draws, "the same colours");
            } finally {
                FractalCatalog.SetCustomPalettes(new string[0], new Color32[0][]);
            }
        }

        // A colour table from black to the colour.
        static Color32[] Table(Color32 colour) {
            var table = new Color32[PaletteLibrary.Width];
            for (int k = 0; k < table.Length; k++) {
                float t = k / (float)(table.Length - 1);
                table[k] = new Color32((byte)(colour.r * t), (byte)(colour.g * t), (byte)(colour.b * t), 255);
            }
            return table;
        }

        [Test]
        public void AChangeDuringTheStrips_GivesANewPreview() {
            Fractal2DSettings s = Whole();
            SmallBudget(s, 10);
            Step(s);
            Step(s, seconds: ViewCache.SettleSeconds);
            Step(s);
            Assert.AreEqual(ViewCache.Phase.Strips, cache.State);
            s.panX += 0.02;
            Step(s);
            Assert.AreEqual(ViewCache.Phase.Preview, cache.State);
            Assert.AreEqual(2, cache.PreviewDraws);
            StepUntilComplete(s);
            Assert.GreaterOrEqual(Same(Read(cache.Shown, W, H), Direct(s, W, H)), SamePictureBar);
        }

        [Test]
        public void Release_ThenAStep_DrawsThePictureAgain() {
            Fractal2DSettings s = Whole();
            Budget(ViewCacheBudget.MaxUnits * 1e3);
            Step(s);
            cache.Release();
            Assert.AreEqual(ViewCache.Phase.Empty, cache.State);
            Assert.IsNull(cache.Shown);
            Assert.IsTrue(Step(s));
            Assert.IsTrue(cache.Complete);
            Assert.AreEqual(2, cache.Draws);
        }

        [Test]
        public void APictureThatIsTooLarge_IsNotCached() {
            Fractal2DSettings s = Whole();
            Assert.IsFalse(Step(s, SystemInfo.maxTextureSize + 1, 16));
            Assert.IsFalse(Step(s, 0, 16));
            Assert.AreEqual(0, cache.Draws);
        }

        [Test]
        public void ShownMaterial_MapsTheVisiblePartToThePicture() {
            Fractal2DSettings s = Whole();
            SmallBudget(s, 16);
            var part = new Rect(0.25f, 0.5f, 0.5f, 0.25f);
            Step(s, W, H, part);
            var show = new Material(FractalShaderSetup.FindShader(ViewCache.ShaderName));
            try {
                cache.ApplyShown(show);
                Assert.AreEqual(cache.Shown, show.GetTexture("_CacheTex"));
                Vector4 st = show.GetVector("_CacheST");
                // The corners of the visible part map to the corners of the picture in the texture.
                Assert.AreEqual(0f, part.xMin * st.x + st.z, 1e-6f);
                Assert.AreEqual(0f, part.yMin * st.y + st.w, 1e-6f);
                Assert.AreEqual(cache.ShownPart.x, part.xMax * st.x + st.z, 1e-6f);
                Assert.AreEqual(cache.ShownPart.y, part.yMax * st.y + st.w, 1e-6f);
                Vector4 clamp = show.GetVector("_CacheClamp");
                Assert.AreEqual(0.5f / W, clamp.x, 1e-7f);
                Assert.AreEqual(cache.ShownPart.x - 0.5f / W, clamp.z, 1e-7f);
                Assert.AreEqual(cache.ShownPart.y - 0.5f / H, clamp.w, 1e-7f);
            } finally {
                UnityEngine.Object.DestroyImmediate(show);
            }
        }

        // ---- the comparison of the settings ----

        [Test]
        public void SameImage_IsTrueForACopy_AndForEqualOrigins() {
            Fractal2DSettings a = DeepZoomViews.Settings(DeepZoomViews.Bar[0], 2);
            Assert.IsTrue(a.SameImage(a.Clone()));
            Fractal2DSettings b = DeepZoomViews.Settings(DeepZoomViews.Bar[0], 2);
            Assert.AreNotSame(a.originX, b.originX);
            Assert.IsTrue(a.SameImage(b), "other objects with the same numbers");
            Assert.IsFalse(a.SameImage(null));
        }

        [Test]
        public void SameImage_IsFalseForAChangeOfEachPublicField() {
            FieldInfo[] fields = typeof(Fractal2DSettings).GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.GreaterOrEqual(fields.Length, 26, "the public fields of the settings");
            foreach (FieldInfo field in fields) {
                var a = new Fractal2DSettings();
                Fractal2DSettings b = a.Clone();
                field.SetValue(b, Other(field.FieldType, field.GetValue(a)));
                Assert.IsFalse(a.SameImage(b), "a change of '" + field.Name + "' must give a new picture");
                Assert.IsFalse(b.SameImage(a), "'" + field.Name + "', the other way");
            }
        }

        // A value of the type that is not 'value'.
        static object Other(Type type, object value) {
            if (type == typeof(string)) return (string)value + " (other)";
            if (type == typeof(bool)) return !(bool)value;
            if (type == typeof(int)) return (int)value + 1;
            if (type == typeof(float)) return (float)value + 0.125f;
            if (type == typeof(double)) return (double)value + 0.125;
            if (type == typeof(Vector2)) return (Vector2)value + new Vector2(0f, 0.125f);
            if (type == typeof(Color)) { Color c = (Color)value; c.b += 0.125f; return c; }
            if (type == typeof(DeepNumber)) return DeepNumber.FromDouble(0.125);
            if (type.IsEnum) {
                foreach (object v in Enum.GetValues(type)) if (!v.Equals(value)) return v;
            }
            Assert.Fail("no other value for the type " + type.Name + ": add it to this test and to SameImage");
            return null;
        }
    }
}
