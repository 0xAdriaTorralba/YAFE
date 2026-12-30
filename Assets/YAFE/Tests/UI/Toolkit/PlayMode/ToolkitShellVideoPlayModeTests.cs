using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // The video half of the export panel (docs/design/VIDEO.md).
    public partial class ToolkitShellPlayModeTests {

        static Type VideoType() { return Type.GetType("YAFE.Export.VideoExport, YAFE.Export"); }

        static IEnumerator VideoEnd(float limit) {
            float start = Time.realtimeSinceStartup;
            while ((bool)GetStatic(VideoType(), "Running") && Time.realtimeSinceStartup - start < limit) yield return null;
            Assert.IsFalse((bool)GetStatic(VideoType(), "Running"), "the video did not end in " + limit + " s");
        }

        static bool ScreenKept() { return (bool)GetStatic(Type.GetType("YAFE.Platform.ScreenSleep, YAFE.Platform"), "KeepsOn"); }

        // Local issue 63: the screen stays on while a video is written, and in front while the colours move.
        [UnityTest, Timeout(300000)]
        public IEnumerator Screen_StaysOn_ForAVideo_AndInFrontForMovingColours() {
            string dir = Path.Combine(Application.temporaryCachePath, "video-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            SetStatic(ShellType(), "VideoFolder", dir);
            SetStatic(ShellType(), "SimulatedFocus", (bool?)true);
            Component[] views = null;
            Action<float> cycle = speed => {
                foreach (var v in views) v.GetType().GetMethod("SetPalette").Invoke(v, new object[] { 0f, 0.03f, speed });
            };
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Seconds(0.5f);
                views = UnityEngine.Object.FindObjectsByType(AppType("FractalGPU"), FindObjectsSortMode.None).Cast<Component>().ToArray();
                Assert.IsNotEmpty(views);
                foreach (var v in views) v.GetType().GetMethod("UpdateColormap").Invoke(v, new object[] { "Smooth Rainbow" });
                Assert.IsFalse(ScreenKept(), "a still picture");
                cycle(0.1f);
                yield return Seconds(0.5f);
                Assert.IsTrue(ScreenKept(), "the colours move");
                SetStatic(ShellType(), "SimulatedFocus", (bool?)false);
                yield return Seconds(0.5f);
                Assert.IsFalse(ScreenKept(), "the colours move in the background");
                SetStatic(ShellType(), "SimulatedFocus", (bool?)true);
                yield return Seconds(0.5f);
                Assert.IsTrue(ScreenKept(), "in front again");
                cycle(0f);
                yield return Seconds(0.5f);
                Assert.IsFalse(ScreenKept(), "the colours stand still");

                Command(shell, "video julia 20 720");
                yield return Seconds(0.5f);
                Assert.IsTrue((bool)GetStatic(VideoType(), "Running"), "the video runs");
                Assert.IsTrue(ScreenKept(), "a video");
                SetStatic(ShellType(), "SimulatedFocus", (bool?)false);
                yield return Seconds(0.5f);
                Assert.IsTrue((bool)GetStatic(VideoType(), "Running"), "the video still runs");
                Assert.IsTrue(ScreenKept(), "a video in the background");
                Command(shell, "video cancel");
                yield return VideoEnd(60f);
                yield return Seconds(0.5f);
                Assert.IsFalse(ScreenKept(), "after the video");
            } finally {
                VideoType().GetMethod("Cancel").Invoke(null, null);   // a failed check leaves no video running
                if (views != null) cycle(0f);
                SetStatic(ShellType(), "SimulatedFocus", null);
                SetStatic(ShellType(), "VideoFolder", null);
                Directory.Delete(dir, true);
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator VideoPanel_MakesAVideo_AndStopsOne() {
            string dir = Path.Combine(Application.temporaryCachePath, "video-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            SetStatic(ShellType(), "VideoFolder", dir);
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                Command(shell, "video julia 5 720");
                yield return Frames(3);
                Assert.IsTrue((bool)GetStatic(VideoType(), "Running"), "the Julia video runs");
                yield return Seconds(0.4f);
                StringAssert.IsMatch(@"^Stop \(\d+ %\)$", Shown(shell, "Tk Video Go").Q<Label>().text);
                yield return VideoEnd(300f);
                yield return Seconds(0.4f);   // the message comes in
                AssertVideo(shell, 150);

                Command(shell, "page Gpu3D");
                yield return Seconds(1f);
                Command(shell, "video power 5 720");
                yield return Frames(3);
                Assert.IsTrue((bool)GetStatic(VideoType(), "Running"), "the power video runs");
                // A page without a video of its own still has the button that stops this one.
                Command(shell, "page Cpu2D");
                yield return Seconds(1f);
                Command(shell, "panel export");
                yield return Seconds(0.4f);
                Assert.IsTrue((bool)GetStatic(VideoType(), "Running"), "the power video still runs");
                StringAssert.StartsWith("Stop (", Shown(shell, "Tk Video Go").Q<Label>().text);
                Command(shell, "video cancel");
                yield return VideoEnd(60f);
                Assert.IsTrue((bool)GetField(GetStatic(VideoType(), "Last"), "Cancelled"));
                Assert.AreEqual(1, Directory.GetFiles(dir).Length, "a stopped video leaves no file");
            } finally {
                SetStatic(ShellType(), "VideoFolder", null);
                Directory.Delete(dir, true);
            }
        }

        // Real files, for ffprobe and for a person to look at (docs/design/VIDEO.md). It runs only when it is selected.
        [UnityTest, Timeout(3600000), Explicit("Writes videos: set YAFE_VIDEO_OUT and select the test by name.")]
        public IEnumerator WriteVideos() {
            string dir = Environment.GetEnvironmentVariable("YAFE_VIDEO_OUT");
            if (string.IsNullOrEmpty(dir)) Assert.Ignore("YAFE_VIDEO_OUT is not set");
            Directory.CreateDirectory(dir);
            var hash = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("YAFE.UI.ViewLinkBridge")).First(t => t != null).GetMethod("SetStartupHash");
            SetStatic(ShellType(), "VideoFolder", dir);
            try {
                Component shell = null;
                // A spiral of the Mandelbrot set, 1e-30 wide.
                hash.Invoke(null, new object[] { "v=1&t=gpu2d&w=m&mx=-0.101096363845622161025785445738312565463805443"
                    + "&my=0.956286510809141500771096057730147435809833337&mz=1e-30&cm=Smooth%20Ultra%20(gradient)&it=1000" });
                yield return OpenShell(s => shell = s);
                yield return Seconds(1f);
                foreach (string c in new[] { "video zoom 10 1080", "video julia 5 1080", "video zoom 5 720 png" }) {
                    Command(shell, c);
                    yield return VideoEnd(1500f);
                    Assert.IsTrue((bool)GetField(GetStatic(VideoType(), "Last"), "Succeeded"), c + ": " + GetStatic(VideoType(), "Last"));
                }
                Command(shell, "page Gpu3D");
                yield return Seconds(1f);
                Command(shell, "video power 5 1080");
                yield return VideoEnd(1500f);
                Assert.IsTrue((bool)GetField(GetStatic(VideoType(), "Last"), "Succeeded"), GetStatic(VideoType(), "Last").ToString());
            } finally {
                SetStatic(ShellType(), "VideoFolder", null);
                hash.Invoke(null, new object[] { null });
            }
        }

        static object GetField(object o, string name) { return o.GetType().GetField(name).GetValue(o); }

        static void AssertVideo(Component shell, int frames) {
            object last = GetStatic(VideoType(), "Last");
            Assert.IsTrue((bool)GetField(last, "Succeeded"), last.ToString());
            Assert.AreEqual(frames, (int)GetField(last, "Frames"));
            Assert.Greater(new FileInfo((string)GetField(last, "Path")).Length, 100000L);
            StringAssert.StartsWith("Video saved: ", Shown(shell, "Tk Toast").Q<Label>().text);
            Assert.AreEqual("Make the video", Shown(shell, "Tk Video Go").Q<Label>().text);
        }

        // Where there is no video, the panel says why and has no dead button.
        [UnityTest]
        public IEnumerator VideoPanel_SaysWhyThereIsNoVideo() {
            var support = ShellType().GetProperty("SimulatedVideoSupport", AnyStatic);
            try {
                Component shell = null;
                yield return OpenShell(s => shell = s);
                yield return Resize(shell, 1280f, 800f, false);
                support.SetValue(null, (bool?)false);
                Command(shell, "video zoom");
                yield return Frames(4);
                Assert.IsNull(Shown(shell, "Tk Video Go"), "no button in the browser");
                Assert.IsTrue(Shown(shell, "Tk Video View").Query<Label>().ToList().Exists(l => l.text.StartsWith("Video is not available in the browser.")));
                support.SetValue(null, (bool?)true);
                Command(shell, "page Cpu2D");
                yield return Seconds(1f);
                Command(shell, "video zoom");
                yield return Frames(4);
                Assert.IsNull(Shown(shell, "Tk Video Go"));
                Assert.IsTrue(Shown(shell, "Tk Video View").Query<Label>().ToList().Exists(l => l.text == "Open the 2D GPU page to make a video."));
            } finally { support.SetValue(null, null); }
        }
    }
}
