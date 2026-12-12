using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace YAFE.Verify {
    // Renders the UI of FractalsUIScene to PNG files for every main tab at a set of screen sizes.
    // Run WITHOUT -nographics:
    //   Unity -batchmode -projectPath <p> -executeMethod YAFE.Verify.UIScreenshotCapture.CaptureAll -logFile <log>
    // Env: YAFE_SHOT_DIR (output folder), YAFE_SHOT_LABEL (file prefix), YAFE_SHOT_SIZES ("390x844,1920x1080", optional),
    //      YAFE_SHOT_VIEW ("julia": portrait 2D pages show the Julia view).
    // The canvas camera renders into a RenderTexture of the target size. When the responsive components are present,
    // touch, DPI and safe-area insets are simulated for the phone and tablet sizes; otherwise the CanvasScaler formula
    // of master (reference 1920x1200, match height) is applied directly.
    [InitializeOnLoad]
    public static class UIScreenshotCapture {
        const string ActiveKey = "YAFE_UI_CAPTURE_ACTIVE";
        const string ScenePath = "Assets/Baseline/Scenes/FractalsUIScene.unity";

        class Shot {
            public int w, h; public bool touch; public Rect safe; public string name;
        }

        static readonly string[] TabNames = { "welcome", "cpu2d", "gpu2d", "gpu3d" };

        static List<Shot> shots;
        static string outDir, label;
        static int tabIndex, shotIndex, waitFrames;
        static double waitUntil;
        static int state;
        static bool ticking;
        static Camera cam;
        static RenderTexture rt;
        static readonly List<string> written = new List<string>();

        // Entering play mode reloads the domain, so the capture resumes from this static constructor.
        static UIScreenshotCapture() {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            ReadConfig();
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (EditorApplication.isPlaying) OnPlayModeChanged(PlayModeStateChange.EnteredPlayMode);
        }

        static void ReadConfig() {
            outDir = Environment.GetEnvironmentVariable("YAFE_SHOT_DIR");
            if (string.IsNullOrEmpty(outDir)) outDir = Path.GetFullPath("Temp/yafe-shots");
            label = Environment.GetEnvironmentVariable("YAFE_SHOT_LABEL");
            if (string.IsNullOrEmpty(label)) label = "after";
            Directory.CreateDirectory(outDir);
            shots = ParseSizes(Environment.GetEnvironmentVariable("YAFE_SHOT_SIZES"));
        }

        public static void CaptureAll() {
            ReadConfig();
            SessionState.SetBool(ActiveKey, true);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            PlayerPrefs.DeleteAll();
            // YAFE_SHOT_VIEW=julia: portrait 2D pages show the Julia view (default: Mandelbrot).
            if (string.Equals(Environment.GetEnvironmentVariable("YAFE_SHOT_VIEW"), "julia", StringComparison.OrdinalIgnoreCase)) {
                PlayerPrefs.SetInt("yafe.cpu2d.view", 1);
                PlayerPrefs.SetInt("yafe.gpu2d.view", 1);
            }
            PlayerPrefs.Save();
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.isPlaying = true;
        }

        static List<Shot> ParseSizes(string env) {
            var all = new List<Shot> {
                // Phone portrait with notch + home indicator (iPhone 14 class, values in points).
                new Shot { w = 390, h = 844, touch = true, safe = new Rect(0, 34, 390, 844 - 47 - 34), name = "390x844" },
                new Shot { w = 844, h = 390, touch = true, safe = new Rect(47, 21, 844 - 94, 390 - 21), name = "844x390" },
                new Shot { w = 820, h = 1180, touch = true, safe = new Rect(0, 20, 820, 1180 - 24 - 20), name = "820x1180" },
                new Shot { w = 1280, h = 720, touch = false, safe = new Rect(0, 0, 1280, 720), name = "1280x720" },
                new Shot { w = 1920, h = 1080, touch = false, safe = new Rect(0, 0, 1920, 1080), name = "1920x1080" },
                new Shot { w = 3440, h = 1440, touch = false, safe = new Rect(0, 0, 3440, 1440), name = "3440x1440" },
            };
            if (string.IsNullOrEmpty(env)) return all;
            var wanted = env.Split(',').Select(s => s.Trim()).ToList();
            return all.Where(s => wanted.Contains(s.name)).ToList();
        }

        static void OnPlayModeChanged(PlayModeStateChange change) {
            if (change == PlayModeStateChange.EnteredPlayMode && state == 0 && tabIndex == 0 && !ticking) {
                ticking = true;
                state = 0; tabIndex = 0; shotIndex = 0;
                waitUntil = EditorApplication.timeSinceStartup + 2.0;
                EditorApplication.update += Tick;
            }
        }

        static void Tick() {
            try {
                TickInner();
            } catch (Exception e) {
                Debug.LogError("[UIScreenshotCapture] " + e);
                Finish(1);
            }
        }

        static void TickInner() {
            if (!EditorApplication.isPlaying) return;
            if (EditorApplication.timeSinceStartup < waitUntil) return;
            if (waitFrames > 0) { waitFrames--; return; }

            switch (state) {
                case 0: // select the tab
                    if (tabIndex >= TabNames.Length) { Finish(0); return; }
                    SelectTab(tabIndex);
                    shotIndex = 0;
                    state = 1;
                    // CPU fractals need time to draw the first image.
                    waitUntil = EditorApplication.timeSinceStartup + (tabIndex == 1 ? 6.0 : 2.5);
                    break;
                case 1: // set the size
                    ApplySize(shots[shotIndex]);
                    waitFrames = 6;
                    waitUntil = EditorApplication.timeSinceStartup + 0.5;
                    state = 2;
                    break;
                case 2: // capture
                    Capture(shots[shotIndex]);
                    shotIndex++;
                    if (shotIndex >= shots.Count) { tabIndex++; state = 0; }
                    else state = 1;
                    break;
            }
        }

        static void SelectTab(int index) {
            var group = UnityEngine.Object.FindFirstObjectByType<TabGroupMain>();
            if (group == null) throw new Exception("TabGroupMain not found");
            if (index == 0) {
                if (group.selectedTab != null) group.OnTabSelected(group.selectedTab); // deselect -> welcome page
                return;
            }
            var button = group.tabButtons.OrderBy(b => b.transform.GetSiblingIndex()).ElementAt(index - 1);
            if (group.selectedTab != button) group.OnTabSelected(button);
        }

        static void ApplySize(Shot s) {
            var canvas = GameObject.Find("Canvas").GetComponent<Canvas>();
            cam = canvas.worldCamera;
            if (rt != null) { cam.targetTexture = null; rt.Release(); UnityEngine.Object.Destroy(rt); }
            rt = new RenderTexture(s.w, s.h, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            cam.targetTexture = rt;

            var responsive = Type.GetType("YAFE.UI.ResponsiveCanvas, Assembly-CSharp");
            if (responsive != null) {
                SetStatic(responsive, "SimulatedTouch", (bool?)s.touch);
                SetStatic(responsive, "SimulatedDpi", (float?)160f);
                SetStatic(responsive, "SimulatedSafeArea", (Rect?)s.safe);
            } else {
                // master: CanvasScaler ScaleWithScreenSize, reference 1920x1200, match = height.
                var scaler = canvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.scaleFactor = s.h / 1200f;
            }
        }

        static void SetStatic(Type t, string name, object value) {
            var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
            if (p != null) { p.SetValue(null, value); return; }
            var f = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
            if (f != null) f.SetValue(null, value);
        }

        static void Capture(Shot s) {
            Canvas.ForceUpdateCanvases();
            // Render any active cameras that draw into RenderTextures shown by the UI (3D page).
            foreach (var c in Camera.allCameras) {
                if (c != cam && c.targetTexture != null && c.isActiveAndEnabled) c.Render();
            }
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(s.w, s.h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, s.w, s.h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            string file = Path.Combine(outDir, label + "_" + TabNames[tabIndex] + "_" + s.name + ".png");
            File.WriteAllBytes(file, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
            written.Add(file);
            Debug.Log("[UIScreenshotCapture] wrote " + file);
        }

        static void Finish(int code) {
            EditorApplication.update -= Tick;
            SessionState.SetBool(ActiveKey, false);
            if (cam != null) cam.targetTexture = null;
            Debug.Log("[UIScreenshotCapture] done, " + written.Count + " files, exit " + code);
            EditorApplication.Exit(code);
        }
    }
}
