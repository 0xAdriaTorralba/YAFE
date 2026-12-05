using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace YAFE.GPU.PlayModeTests {

    /// Runs the real scene in Play Mode, opens a GPU tab like a user click, renders the canvas
    /// into a texture and checks that the fractal images show content. This covers the UI path
    /// (RawImage + runtime material) that the Editor render verification (Graphics.Blit) does not.
    /// Output: PNG + diagnostics in -yafeOut <dir> (default <project>/Temp/YAFE-PlayMode).
    public class GpuPageRenderTests {

        const string SceneName = "FractalsUIScene";

        static string OutDir() {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) {
                if (args[i] == "-yafeOut") return args[i + 1];
            }
            return Path.Combine(Application.dataPath, "../Temp/YAFE-PlayMode");
        }

        static GameObject FindPath(string path) {
            string[] parts = path.Split('/');
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects()) {
                if (root.name != parts[0]) continue;
                Transform t = root.transform;
                for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
                if (t != null) return t.gameObject;
            }
            return null;
        }

        static IEnumerator Frames(int n) {
            for (int i = 0; i < n; i++) yield return null;
        }

        static void ClickTab(string path) {
            GameObject tab = FindPath(path);
            Assert.IsNotNull(tab, path);
            ExecuteEvents.Execute(tab, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
        }

        /// Renders the whole canvas through a temporary camera (the scene canvas is Screen Space Overlay,
        /// which a batch-mode Editor never presents). Only the runtime copy changes; the scene asset does not.
        static Texture2D RenderCanvas(Canvas canvas, int w, int h, out Camera cam) {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            var go = new GameObject("YAFE test UI camera");
            cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.magenta;
            cam.orthographic = true;
            cam.targetTexture = rt;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 10f;
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            return tex;
        }

        static RectInt ScreenRect(RectTransform rt, Camera cam, int w, int h) {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            int x0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(a.x, b.x)), 0, w - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(a.y, b.y)), 0, h - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(a.x, b.x)), 0, w - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(a.y, b.y)), 0, h - 1);
            return new RectInt(x0, y0, Mathf.Max(1, x1 - x0), Mathf.Max(1, y1 - y0));
        }

        static int DistinctColours(Texture2D tex, RectInt r) {
            var set = new HashSet<int>();
            int step = Mathf.Max(1, Mathf.Min(r.width, r.height) / 64);
            for (int y = r.yMin; y < r.yMax; y += step) {
                for (int x = r.xMin; x < r.xMax; x += step) {
                    Color32 c = tex.GetPixel(x, y);
                    set.Add((c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3));
                }
            }
            return set.Count;
        }

        static void Describe(StringBuilder sb, string label, RawImage img) {
            sb.AppendLine(label + ": activeInHierarchy=" + img.gameObject.activeInHierarchy + " enabled=" + img.enabled +
                          " color=" + img.color + " rect=" + img.rectTransform.rect.size);
            Material m = img.material;
            Material r = img.materialForRendering;
            sb.AppendLine("  material=" + (m ? m.name + " / " + m.shader.name + " supported=" + m.shader.isSupported : "null"));
            sb.AppendLine("  materialForRendering=" + (r ? r.name + " / " + r.shader.name : "null"));
            if (m) {
                sb.AppendLine("  keywords=" + string.Join(" ", m.shaderKeywords));
                var local = new List<string>();
                foreach (var k in m.enabledKeywords) local.Add(k.name);
                sb.AppendLine("  enabledKeywords=" + string.Join(" ", local));
                // Same material straight into a texture: separates "material is wrong" from "UI draw is wrong".
                var rt = RenderTexture.GetTemporary(128, 128, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(null, rt, m);
                RenderTexture.active = rt;
                var t = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
                t.Apply();
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                sb.AppendLine("  direct Blit distinct colours=" + DistinctColours(t, new RectInt(0, 0, 128, 128)) +
                              " centre=" + t.GetPixel(64, 64));
                foreach (string p in new[] { "_Zoom", "_Pan", "_TrapParams" }) {
                    if (m.HasProperty(p)) sb.AppendLine("  " + p + "=" + m.GetVector(p));
                }
                foreach (string p in new[] { "_Iterations", "_BailoutSq", "_ColorMode", "_Aspect", "_DSOne", "_Degree" }) {
                    if (m.HasProperty(p)) sb.AppendLine("  " + p + "=" + m.GetFloat(p));
                }
            }
        }

        [UnityTest]
        public IEnumerator Page2D_GPU_ShowsMandelbrotAndJulia() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            ClickTab("Canvas/Tab Area/Tab 2 - Main");
            yield return Frames(30);

            GameObject mandel = FindPath("Canvas/Page Area/Page 2 - 2D Fractals GPU/Fractal Mandelbrot");
            GameObject julia = FindPath("Canvas/Page Area/Page 2 - 2D Fractals GPU/Fractal Julia");
            Assert.IsNotNull(mandel, "Fractal Mandelbrot");
            Assert.IsNotNull(julia, "Fractal Julia");
            var sb = new StringBuilder();
            Describe(sb, "Mandelbrot", mandel.GetComponent<RawImage>());
            Describe(sb, "Julia", julia.GetComponent<RawImage>());

            Canvas canvas = FindPath("Canvas").GetComponent<Canvas>();
            const int w = 1280, h = 800;
            Camera cam;
            Texture2D tex = RenderCanvas(canvas, w, h, out cam);
            RectInt rm = ScreenRect(mandel.GetComponent<RectTransform>(), cam, w, h);
            RectInt rj = ScreenRect(julia.GetComponent<RectTransform>(), cam, w, h);
            int dm = DistinctColours(tex, rm);
            int dj = DistinctColours(tex, rj);
            sb.AppendLine("screen rect Mandelbrot=" + rm + " distinct colours=" + dm);
            sb.AppendLine("screen rect Julia=" + rj + " distinct colours=" + dj);

            string dir = OutDir();
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "playmode_page2d_gpu.png"), tex.EncodeToPNG());
            File.WriteAllText(Path.Combine(dir, "playmode_page2d_gpu.txt"), sb.ToString());
            Debug.Log("[GpuPageRenderTests]\n" + sb);

            Assert.Greater(dm, 20, "Mandelbrot image looks empty:\n" + sb);
            // The scene starts with c = 0, whose Julia set is the unit disk: black inside, a few bands outside.
            Assert.Greater(dj, 3, "Julia image looks empty:\n" + sb);
            Color centre = tex.GetPixel(rj.xMin + rj.width / 2, rj.yMin + rj.height / 2);
            Color corner = tex.GetPixel(rj.xMin + 2, rj.yMin + 2);
            Assert.Less(centre.r + centre.g + centre.b, 0.05f, "Julia centre (inside the set) should be black:\n" + sb);
            Assert.Greater(corner.r + corner.g + corner.b, 0.5f, "Julia corner (outside) should be coloured:\n" + sb);
        }

        [UnityTest]
        public IEnumerator Page3D_GPU_ShowsFractal() {
            SceneManager.LoadScene(SceneName);
            yield return Frames(5);
            ClickTab("Canvas/Tab Area/Tab 3 - Main");
            yield return Frames(30);

            RawImage target = null;
            foreach (RawImage img in UnityEngine.Object.FindObjectsOfType<RawImage>()) {
                if (img.CompareTag("Mandelbulb")) target = img;
            }
            Assert.IsNotNull(target, "RawImage tagged Mandelbulb");
            Canvas canvas = FindPath("Canvas").GetComponent<Canvas>();
            const int w = 1280, h = 800;
            Camera cam;
            Texture2D tex = RenderCanvas(canvas, w, h, out cam);
            RectInt r = ScreenRect(target.rectTransform, cam, w, h);
            int d = DistinctColours(tex, r);
            string dir = OutDir();
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "playmode_page3d_gpu.png"), tex.EncodeToPNG());
            Assert.Greater(d, 20, "3D image looks empty (distinct colours " + d + ")");
        }
    }
}
