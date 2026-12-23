using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using YAFE.Export;
using YAFE.GPU;
using YAFE.Localization;

namespace YAFE.UI.Toolkit {

    // The video export (issue 27; docs/design/VIDEO.md): the second half of the export panel.
    //  - 2D GPU page: a zoom from the whole set to the view on the screen, or a loop of the Julia constant.
    //  - 3D page: a loop of the power of the Mandelbulb.
    // Each frame is drawn for the video (YAFE.Export.VideoFrames); the page can be used, or changed, while it runs.
    // iOS: an H.264 file for Photos. Mac, Windows, Linux: a Motion JPEG movie or a folder of PNG images. Browser: none.
    public partial class ToolkitShell {

        static readonly int[] VideoSeconds = { 5, 10, 20 };
        static readonly int[] VideoHeights = { 720, 1080, 2160 };
        static readonly double[] VideoRadii = { 0.01, 0.04, 0.12 };
        const int VideoFps = 30;

        // Tests and checks: the folder for the videos, instead of the dialog or Photos.
        public static string VideoFolder { get; set; }
        // Tests: act as a browser (null = this platform).
        public static bool? SimulatedVideoSupport { get; set; }

        TkSegmented exportKind, videoMotion, videoRadius, videoLength, videoSize, videoFormat;
        VisualElement imageView, videoView, videoMotionCap, videoRadiusCap, videoFormatCap, videoSettings, videoGo, videoKeep;
        Label videoGoLabel, videoNote;
        bool exportVideo;
        int videoCount;
        int sleepBefore;
        // iOS: a complete video that is not in Photos (yet). The panel has a button to try again, but not while Photos
        // saves it: videoSaving is the end of that time when no answer comes (the disk is full).
        string videoWaiting;
        float videoSaving = -1f;

        static bool VideoSupported { get { return SimulatedVideoSupport ?? VideoExport.Supported; } }
        static bool VideoOnPhone { get { return Application.platform == RuntimePlatform.IPhonePlayer; } }

        void BuildVideo() {
            videoView = Tk.Pass("Tk Video View", "tk-export");
            videoSettings = Tk.Pass("Tk Video Settings", "tk-export");
            videoView.Add(videoSettings);
            videoMotionCap = VideoCap("What moves");
            videoMotion = VideoChoice("Tk Video Motion", new[] { "Zoom", "Julia constant" }, 0);
            videoRadiusCap = VideoCap("Movement");
            videoRadius = VideoChoice("Tk Video Movement", new[] { "Small", "Medium", "Large" }, 1);
            VideoCap("Length");
            videoLength = VideoChoice("Tk Video Length", new[] { "5 s", "10 s", "20 s" }, 1);
            VideoCap("Size");
            videoSize = VideoChoice("Tk Video Size", VideoOnPhone ? new[] { "720p", "1080p" } : new[] { "720p", "1080p", "4K" }, 1);
            videoFormatCap = VideoCap("Format");
            videoFormat = VideoChoice("Tk Video Format", new[] { "Video (MOV)", "PNG images" }, 0);
            videoGo = Tk.Button("Tk Video Go", "Make the video", VideoPress, true);
            videoGo.Insert(0, ToolkitIcons.Icon("export", "tk-s20"));
            videoGo.AddToClassList("tk-btn-wide");
            videoGo.AddToClassList("tk-btn-go");
            videoGoLabel = videoGo.Q<Label>();
            videoView.Add(videoGo);
            videoKeep = Tk.Button("Tk Video Keep", "Save the last video to Photos", () => VideoToPhotos(videoWaiting));
            videoKeep.AddToClassList("tk-btn-wide");
            videoView.Add(videoKeep);
            videoNote = Tk.Text("", "tk-enote");
            videoView.Add(videoNote);
        }

        Label VideoCap(string text) {
            var l = Tk.Text(Loc.T(text), "tk-elab", "tk-elab-gap");
            videoSettings.Add(l);
            return l;
        }

        TkSegmented VideoChoice(string name, string[] labels, int start) {
            var s = new TkSegmented(name, labels);
            s.Select(start, false);
            s.Changed += _ => SyncVideo();
            videoSettings.Add(s);
            return s;
        }

        VideoMotion Motion { get { return Page == YafePage.Gpu3D ? VideoMotion.Power : videoMotion.Selected == 1 ? VideoMotion.JuliaSeed : VideoMotion.Zoom; } }

        // Why there is no video now, in English (a key of LocTable), or null.
        string VideoObstacle() {
            if (!VideoSupported) return "Video is not available in the browser. The iPhone app and the desktop app make videos.";
            if (Page == YafePage.Cpu2D) return "Open the 2D GPU page to make a video.";
            if (Page == YafePage.Gpu3D) {
                var c = GpuCatalogOptions.ActiveRaymarch(null);
                if (c == null || !Power3D(c)) return "Choose the Mandelbulb to make a video of its power.";
                return null;
            }
            if (Page != YafePage.Gpu2D) return "Open the 2D GPU page to make a video.";
            var view = VideoViewSettings();
            if (view == null) return "The image is still being drawn. Export when it is complete.";
            if (Motion == VideoMotion.Zoom && !PlaneVideoFrames.CanZoom(view)) return "Zoom in first. The video goes from the whole set to the view on the screen.";
            return null;
        }

        static bool Power3D(RaymarchController c) { return FractalCatalog.Get3D(c.type).UsesPower; }

        // The power of the screen; from the lowest power the video goes to the usual one.
        static int TopPower(RaymarchController c) { return c.power > 2 ? (int)c.power : FractalCatalog.Get3D(c.type).DefaultPower; }

        // The settings of the 2D view that the video starts from.
        Fractal2DSettings VideoViewSettings() {
            var l = ResponsiveLayout.Instance;
            var page = l != null ? l.GetPage(YafePage.Gpu2D) : null;
            if (page == null) return null;
            bool julia = Motion == VideoMotion.JuliaSeed || exportJulia;
            foreach (var f in page.GetComponentsInChildren<FractalGPU>(false)) if ((f is JuliaGPU) == julia) return f.Settings;
            return null;
        }

        void SyncVideo() {
            exportKind.Select(exportVideo ? 1 : 0, false);
            Tk.SetShown(imageView, !exportVideo);
            Tk.SetShown(videoView, exportVideo);
            if (!exportVideo) return;
            bool d2 = Page == YafePage.Gpu2D, running = VideoExport.Running;
            string obstacle = VideoObstacle();
            bool possible = VideoSupported && (d2 || (Page == YafePage.Gpu3D && obstacle == null));
            // The View choice above (Mandelbrot, Julia) is for a zoom; the constant moves the Julia view.
            bool chooseView = d2 && possible && Motion == VideoMotion.Zoom;
            Tk.SetShown(exportViewCap, chooseView);
            Tk.SetShown(exportViews, chooseView);
            Tk.SetShown(videoSettings, possible);
            Tk.SetShown(videoMotionCap, d2);
            Tk.SetShown(videoMotion, d2);
            Tk.SetShown(videoRadiusCap, d2 && Motion == VideoMotion.JuliaSeed);
            Tk.SetShown(videoRadius, d2 && Motion == VideoMotion.JuliaSeed);
            Tk.SetShown(videoFormatCap, !VideoOnPhone);
            Tk.SetShown(videoFormat, !VideoOnPhone);
            Tk.SetShown(videoGo, possible || running);   // "Stop" stays on every page
            Tk.SetShown(videoKeep, videoWaiting != null && !running && Time.unscaledTime > videoSaving);
            videoGo.EnableInClassList("tk-disabled", !running && (obstacle != null || ExportPipeline.Busy));
            string go = running ? Loc.T("Stop ({0} %)", Mathf.FloorToInt(VideoExport.Progress * 100f)) : Loc.T("Make the video");
            if (videoGoLabel.text != go) videoGoLabel.text = go;
            string note = running ? Loc.T("The video is being drawn. You can keep exploring. Keep the app open on the screen.")
                : obstacle != null ? Loc.T(obstacle)
                : Motion == VideoMotion.Zoom ? Loc.T("From the whole set to the view on the screen.")
                : Motion == VideoMotion.JuliaSeed ? Loc.T("The constant goes around a circle and comes back: the video is a loop.")
                : Loc.T("The power goes from 2 to {0} and back: the video is a loop.", TopPower(GpuCatalogOptions.ActiveRaymarch(null)));
            if (videoNote.text != note) videoNote.text = note;
        }

        void VideoPress() {
            if (VideoExport.Running) { VideoExport.Cancel(); return; }
            if (videoGo.ClassListContains("tk-disabled")) return;
#if UNITY_IOS && !UNITY_EDITOR
            // The question comes before the work, not after it.
            if (VideoFolder == null) {
                NativeGallery.RequestPermissionAsync(p => {
                    if (this == null) return;
                    if (p == NativeGallery.Permission.Granted) StartVideo();
                    else ShowToast(Loc.T("To save a video, allow YAFE to add photos in the device settings."), true);
                }, NativeGallery.PermissionType.Write, NativeGallery.MediaType.Video);
                return;
            }
#endif
            StartVideo();
        }

        // iOS: videos of a run that the system stopped. The one that waits for Photos stays until the new one is complete.
        void ClearOldVideos() {
#if UNITY_IOS && !UNITY_EDITOR
            try {
                foreach (string f in Directory.GetFiles(Application.temporaryCachePath, "*p_????????-??????.mp4"))
                    if (videoWaiting == null || Path.GetFileName(f) != Path.GetFileName(videoWaiting)) File.Delete(f);
            } catch (Exception) { }
#endif
        }

        public void StartVideo() {
            string obstacle = VideoObstacle();
            if (obstacle != null) { ShowToast(Loc.T(obstacle)); return; }
            if (ExportPipeline.Busy) { ShowToast(Loc.T("An export is already running.")); return; }
            int h = VideoHeights[Mathf.Clamp(videoSize.Selected, 0, VideoHeights.Length - 1)], w = h * 16 / 9;
            int count = VideoSeconds[Mathf.Clamp(videoLength.Selected, 0, VideoSeconds.Length - 1)] * VideoFps;
            bool images = !VideoOnPhone && videoFormat.Selected == 1;
            string name = (Motion == VideoMotion.Power ? "Mandelbulb" : exportJulia || Motion == VideoMotion.JuliaSeed ? "Julia" : "Mandelbrot")
                + "_" + Motion + "_" + h.ToString(CultureInfo.InvariantCulture) + "p_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string path = VideoTarget(name, images);
            if (path == null) return;   // the dialog was closed
            ClearOldVideos();
            VideoFrames frames = null;
            IVideoWriter writer = null;
            try {
                frames = MakeFrames(w, h, count);
                writer = MakeWriter(path, images, w, h);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) {
                Debug.LogWarning("[YAFE-Video] " + e.Message);
                frames?.Dispose();
                ShowToast(Loc.T("The video was not saved: {0}", e.Message), true);
                return;
            }
            Debug.Log("[Toolkit] video " + Motion + " " + w + "x" + h + " " + count + " frames, " + (images ? "png" : VideoOnPhone ? "mp4" : "mov"));
            sleepBefore = Screen.sleepTimeout;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            VideoExport.Start(frames, writer, VideoFps, VideoDone);
            SyncVideo();
        }

        VideoFrames MakeFrames(int w, int h, int count) {
            // Four points per pixel remove the flicker of the fine detail; a phone does it only for a cheap 2D view.
            if (Motion == VideoMotion.Power) {
                var c = GpuCatalogOptions.ActiveRaymarch(null);
                Camera cam = c.CurrentCamera;
                var material = new Material(c.EffectMaterial.shader) { hideFlags = HideFlags.HideAndDontSave };
                c.ApplyMaterial(material, cam);
                var def = FractalCatalog.Get3D(c.type);
                return new PowerVideoFrames(material, ExportGeometry.RaymarchExportCorners(cam.fieldOfView, cam.aspect, w, h),
                    2.0, TopPower(c), p => p < 4f ? Mathf.Max(def.BoundRadius, 2f) : def.BoundRadius, w, h, count, VideoOnPhone ? 1 : 2);
            }
            var s = VideoViewSettings();
            long cost = Math.Max(1, s.iterations) * (FractalShaderSetup.UsesDeepZoom(s) ? 4L : 1L);
            return new PlaneVideoFrames(s, Motion, w, h, count, Time.timeSinceLevelLoad, VideoRadii[Mathf.Clamp(videoRadius.Selected, 0, 2)],
                !VideoOnPhone || cost <= 1000 ? 2 : 1);
        }

        static IVideoWriter MakeWriter(string path, bool images, int w, int h) {
#if UNITY_IOS && !UNITY_EDITOR
            return new IosVideoWriter(path, w, h, VideoFps);
#else
            if (images) return new PngSequenceWriter(path);
            return new MjpegMovWriter(path, w, h, VideoFps);
#endif
        }

        // The file, or the new folder of the images. Null when the user closed the dialog.
        static string VideoTarget(string name, bool images) {
            string file = images ? name : name + (VideoOnPhone ? ".mp4" : ".mov");
            if (VideoFolder != null) return Path.Combine(VideoFolder, file);
#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            return Path.Combine(Application.temporaryCachePath, file);
#else
            if (!images) {
                string path = SFB.StandaloneFileBrowser.SaveFilePanel(Loc.T("Save video"), "", name, "mov");
                return string.IsNullOrEmpty(path) ? null : path;
            }
            string[] folders = SFB.StandaloneFileBrowser.OpenFolderPanel(Loc.T("Save images"), "", false);
            return folders == null || folders.Length == 0 || string.IsNullOrEmpty(folders[0]) ? null : Path.Combine(folders[0], name);
#endif
        }

        void VideoDone(VideoResult r) {
            Screen.sleepTimeout = sleepBefore;
            if (this == null) return;
            if (r.Cancelled) ShowToast(Loc.T("The video was stopped."));
            else if (!r.Succeeded) ShowToast(Loc.T("The video was not saved: {0}", r.Message ?? ""), true);
            else {
                videoCount++;
#if UNITY_IOS && !UNITY_EDITOR
                if (VideoFolder == null) { VideoToPhotos(r.Path); return; }
#endif
                ShowToast(Loc.T("Video saved: {0}", Path.GetFileName(r.Path)));
                ShellHaptics.Success();
            }
            if (exportScroll != null && exportScroll.parent != null) SyncExport();
        }

        // Photos copies the file; the app then deletes its own one. When Photos does not take it, the file stays.
        void VideoToPhotos(string path) {
#if UNITY_IOS && !UNITY_EDITOR
            if (videoWaiting != null && videoWaiting != path) try { File.Delete(videoWaiting); } catch (Exception) { }
            // Before the call: when the copy for Photos fails, no answer comes, and the button must be there.
            videoWaiting = path;
            videoSaving = Time.unscaledTime + 60f;
            NativeGallery.SaveVideoToGallery(path, "Fractals Album", Path.GetFileName(path), (success, _) => {
                Debug.Log("[YAFE-Video] Photos: " + (success ? "saved " : "not saved ") + Path.GetFileName(path));
                if (success) try { File.Delete(path); } catch (Exception) { }
                if (this == null) return;
                videoSaving = -1f;
                if (success) videoWaiting = null;
                if (success) { ShowToast(Loc.T("The video is in Photos.")); ShellHaptics.Success(); }
                else ShowToast(Loc.T("The video was not saved to Photos. Allow YAFE to add photos in the device settings."), true);
                if (exportScroll != null && exportScroll.parent != null) SyncExport();
            });
#endif
        }

        // "video zoom|julia|power 5|10|20 720|1080|2160 [png]": sets the choices and starts (tests, checks).
        void VideoCommand(string[] p) {
            string a = p.Length > 1 ? p[1] : "";
            if (a == "cancel") { VideoExport.Cancel(); return; }
            exportVideo = true;
            OpenExport();
            videoMotion.Select(a == "julia" ? 1 : 0, false);
            if (p.Length > 2) videoLength.Select(Mathf.Max(0, Array.IndexOf(VideoSeconds, int.Parse(p[2], CultureInfo.InvariantCulture))), false);
            if (p.Length > 3) videoSize.Select(Mathf.Max(0, Array.IndexOf(VideoHeights, int.Parse(p[3], CultureInfo.InvariantCulture))), false);
            videoFormat.Select(p.Length > 4 && p[4] == "png" ? 1 : 0, false);
            if (p.Length > 2) StartVideo();
        }
    }
}
