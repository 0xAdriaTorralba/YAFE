using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.Export {

    /// The end of a video export (also logged as "[YAFE-Video] ...").
    public sealed class VideoResult {
        public bool Succeeded, Cancelled;
        public string Message, Path;
        public int Width, Height, Frames, Fps;
        public long Bytes;
        public double Seconds;

        public override string ToString() {
            return (Succeeded ? "ok" : Cancelled ? "cancelled" : "failed") + " " + Width + "x" + Height + " frames=" + Frames + " fps=" + Fps +
                   " bytes=" + Bytes + " seconds=" + Seconds.ToString("F1", CultureInfo.InvariantCulture) + " path=" + Path +
                   (Message != null ? " message=" + Message : "");
        }
    }

    /// Runs one video export: draws each frame, gives it to the writer, closes the file. Never at the same time as an image
    /// export. Play Mode only for Start (Edit Mode code drives Run).
    public static class VideoExport {

        sealed class Runner : MonoBehaviour { }
        static Runner runner;
        static bool cancel;
        static IVideoWriter active;

        /// A browser has no encoder that works in all of them and no file to write the frames to, so there is no video
        /// there (docs/design/VIDEO.md).
        public static bool Supported {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        public static bool Running { get; private set; }
        /// 0..1.
        public static float Progress { get; private set; }
        public static VideoResult Last { get; private set; }

        public static void Cancel() { if (Running) cancel = true; }

        public static void Start(VideoFrames frames, IVideoWriter writer, int fps, Action<VideoResult> done) {
            if (runner == null) {
                var go = new GameObject("YAFE Video Runner");
                UnityEngine.Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<Runner>();
                Application.quitting += () => Guard(() => active?.Cancel());   // no unfinished file stays
            }
            runner.StartCoroutine(Run(runner, frames, writer, fps, done));
        }

        public static IEnumerator Run(MonoBehaviour owner, VideoFrames frames, IVideoWriter writer, int fps, Action<VideoResult> done) {
            var result = new VideoResult { Path = writer.Path, Width = frames.Width, Height = frames.Height, Frames = frames.Count, Fps = fps };
            if (Running || !ExportPipeline.Claim(owner)) {
                frames.Dispose();
                writer.Dispose();
                result.Message = Loc.T("An export is already running.");
                done?.Invoke(result);
                yield break;
            }
            Running = true;
            active = writer;
            cancel = false;
            Progress = 0f;
            var watch = Stopwatch.StartNew();
            UnityEngine.Debug.Log("[YAFE-Video] start " + frames.Width + "x" + frames.Height + " frames=" + frames.Count + " tiles=" + frames.TileCount + " samples=" + frames.Samples);
            try {
                var app = Stopwatch.StartNew();
                for (int i = 0; i < frames.Count && !cancel; i++) {
                    IEnumerator steps = frames.Draw(i);
                    while (!cancel) {
                        bool more;
                        try { more = steps.MoveNext(); }
                        catch (Exception e) { UnityEngine.Debug.LogException(e); result.Message = e.Message; yield break; }
                        if (!more) break;
                        yield return steps.Current;
                        app.Restart();
                    }
                    if (cancel) break;
                    if (frames.Error != null) { result.Message = frames.Error; yield break; }
                    while (!writer.Ready && writer.Error == null && !cancel) { yield return null; app.Restart(); }
                    if (cancel) break;
                    try { writer.Add(frames.Frame); }
                    catch (Exception e) { UnityEngine.Debug.LogException(e); result.Message = e.Message; yield break; }
                    if (writer.Error != null) { result.Message = writer.Error; yield break; }
                    Progress = (i + 1f) / frames.Count;
                    // The app keeps drawing: quick frames share one frame of the app.
                    if (app.Elapsed.TotalMilliseconds >= frames.FrameBudgetMs) { yield return null; app.Restart(); }
                }
                if (cancel) { result.Cancelled = true; yield break; }
                try { writer.Finish(); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); result.Message = e.Message; yield break; }
                while (!writer.Finished && writer.Error == null && !cancel) yield return null;
                if (!writer.Finished && writer.Error == null) { result.Cancelled = true; yield break; }
                if (writer.Error != null) { result.Message = writer.Error; yield break; }
                result.Succeeded = true;
                result.Path = writer.Path;
                result.Bytes = System.IO.File.Exists(writer.Path) ? new System.IO.FileInfo(writer.Path).Length : 0;
            } finally {
                // Each step on its own: an error in one of them does not block the next export.
                if (!result.Succeeded) Guard(writer.Cancel);
                Guard(writer.Dispose);
                Guard(frames.Dispose);
                active = null;
                Running = false;
                ExportPipeline.Release(owner);
                result.Seconds = watch.Elapsed.TotalSeconds;
                Last = result;
                UnityEngine.Debug.Log("[YAFE-Video] " + result);
                Guard(() => done?.Invoke(result));
            }
        }

        static void Guard(Action step) {
            try { step(); } catch (Exception e) { UnityEngine.Debug.LogException(e); }
        }
    }
}
