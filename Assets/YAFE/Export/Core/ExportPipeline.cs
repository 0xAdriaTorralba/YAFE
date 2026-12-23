using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using YAFE.Localization;

namespace YAFE.Export {

    /// What to export and where the file goes.
    public sealed class ExportRequest {
        public ITiledRenderer Renderer;
        public ExportFormat Format;
        /// File name with extension.
        public string FileName;
        /// Platform save (file, browser download, gallery). Returns false when the file was not saved.
        /// Not called while ExportPipeline.TestSink is set.
        public Func<byte[], string, bool> Save;
        /// On-screen log line (message, colour); may be null.
        public Action<string, string> Log;
        /// Called once with the result when the export ends, succeeded or failed (not when it is refused because
        /// another export runs); may be null.
        public Action<ExportResult> Done;
    }

    public sealed class ExportResult {
        public bool Succeeded;
        public string Message;
        public string FileName;
        public int Width;
        public int Height;
        public ExportFormat Format;
        public long EncodedBytes;
        public double RenderMs;
        public double EncodeMs;
        public double TotalMs;
        /// Wasm heap size before and after (WebGL only; -1 elsewhere).
        public long HeapBefore = -1;
        public long HeapAfter = -1;

        public override string ToString() {
            var inv = CultureInfo.InvariantCulture;
            return (Succeeded ? "ok" : "failed") + " " + Width + "x" + Height + " " + Format + " file=" + FileName +
                   " bytes=" + EncodedBytes + " renderMs=" + RenderMs.ToString("F0", inv) + " encodeMs=" + EncodeMs.ToString("F0", inv) +
                   " totalMs=" + TotalMs.ToString("F0", inv) + " heapBefore=" + HeapBefore + " heapAfter=" + HeapAfter +
                   (Message != null ? " message=" + Message : "");
        }
    }

    /// Runs one tiled export: image buffer, tiles, encoding, save. One export at a time.
    public static class ExportPipeline {

        public const string ColorInfo = "#ffffffff";
        public const string ColorOk = "#75FF00";
        public const string ColorWarn = "#FFA600";
        public const string ColorError = "#FF0000";

        static UnityEngine.Object owner;

        /// Runs the exports that Start begins. Unity stops the coroutines of a deactivated object, and the tab group
        /// deactivates the page of an export button when another page opens: an export that runs on the button stops
        /// half-way and keeps Busy set. This object is never deactivated and survives scene loads.
        sealed class Runner : MonoBehaviour { }

        static Runner sharedRunner;

        /// True while an export runs. A destroyed owner (scene reload) frees it.
        public static bool Busy { get { return owner != null; } }

        /// A video export takes the same place as an image export: one at a time. False when an export runs.
        internal static bool Claim(UnityEngine.Object by) {
            if (Busy) return false;
            owner = by;
            return true;
        }

        internal static void Release(UnityEngine.Object by) { if (owner == by) owner = null; }

        /// Starts the export on the pipeline's own runner object: it continues when the page of the export button
        /// closes. Play Mode only (Edit Mode code drives Run itself).
        public static Coroutine Start(ExportRequest request) {
            if (sharedRunner == null) {
                var go = new GameObject("YAFE Export Runner");
                UnityEngine.Object.DontDestroyOnLoad(go);
                sharedRunner = go.AddComponent<Runner>();
            }
            return sharedRunner.StartCoroutine(Run(sharedRunner, request));
        }

        /// Tests: receives the encoded file instead of the platform save (no file dialog, no download).
        public static Action<byte[], string> TestSink;

        /// The last finished export (also logged to the console as "[YAFE-Export] ...").
        public static ExportResult Last { get; private set; }

        /// Coroutine body. runner owns the export (Busy follows its lifetime).
        public static IEnumerator Run(MonoBehaviour runner, ExportRequest request) {
            if (Busy) {
                Say(request, Loc.T("An export is already running."), ColorWarn);
                if (request.Renderer != null) request.Renderer.Dispose();
                yield break;
            }
            owner = runner;
            var renderer = request.Renderer;
            var result = new ExportResult {
                FileName = request.FileName, Width = renderer.Width, Height = renderer.Height, Format = request.Format,
                HeapBefore = WebDownload.HeapBytes()
            };
            var total = Stopwatch.StartNew();
            try {
                string size = renderer.Width + "x" + renderer.Height;
                long bytes = ExportGeometry.RgbBytes(renderer.Width, renderer.Height);
                byte[] rgb = null;
                try {
                    rgb = new byte[bytes];
                } catch (OutOfMemoryException) {
                    rgb = null;
                }
                if (rgb == null) {
                    Finish(request, result, false, Loc.T("Not enough memory for a {0} image ({1} MB). Choose a smaller size.", size, Mb(bytes)));
                    yield break;
                }
                string note = renderer is OrbitScreenTiles screen ? screen.Notice : null;
                Say(request, Loc.T("Exporting {0} {1}…", size, Ext(request.Format)) + (note != null ? " " + note : ""), ColorInfo);
                UnityEngine.Debug.Log("[YAFE-Export] start " + size + " " + request.Format + " " + renderer.Description +
                                      " heap=" + result.HeapBefore);

                var render = Stopwatch.StartNew();
                float nextReport = 0.25f;
                IEnumerator steps = renderer.Render(rgb);
                while (true) {
                    bool more;
                    try {
                        more = steps.MoveNext();
                    } catch (Exception e) {
                        UnityEngine.Debug.LogException(e);
                        Finish(request, result, false, Loc.T("Export failed: {0}", e.Message));
                        yield break;
                    }
                    if (!more) break;
                    if (renderer.Progress >= nextReport && renderer.Progress < 1f) {
                        if (render.Elapsed.TotalSeconds > 1.0) {
                            Say(request, Loc.T("Exporting {0}: {1} %", size, Mathf.FloorToInt(renderer.Progress * 100f)), ColorInfo);
                        }
                        while (nextReport <= renderer.Progress) nextReport += 0.25f;
                    }
                    yield return steps.Current;
                }
                result.RenderMs = render.Elapsed.TotalMilliseconds;
                if (renderer.Error != null) {
                    Finish(request, result, false, Loc.T("Export failed: {0}", renderer.Error));
                    yield break;
                }

                if (result.RenderMs > 500.0) {
                    // One frame so the line is on screen before the encoder blocks the main thread.
                    Say(request, Loc.T("Encoding {0} {1}…", size, Ext(request.Format)), ColorInfo);
                    yield return null;
                    yield return null;
                }
                var encode = Stopwatch.StartNew();
                byte[] file;
                try {
                    file = ExportEncoder.Encode(rgb, renderer.Width, renderer.Height, request.Format);
                } catch (Exception e) {
                    UnityEngine.Debug.LogException(e);
                    Finish(request, result, false, Loc.T("Encoding failed: {0}", e.Message));
                    yield break;
                }
                rgb = null;
                result.EncodeMs = encode.Elapsed.TotalMilliseconds;
                if (file == null || file.Length == 0) {
                    Finish(request, result, false, Loc.T("Encoding failed."));
                    yield break;
                }
                result.EncodedBytes = file.LongLength;

                bool saved;
                try {
                    if (TestSink != null) {
                        TestSink(file, request.FileName);
                        saved = true;
                    } else {
                        saved = request.Save != null && request.Save(file, request.FileName);
                    }
                } catch (Exception e) {
                    UnityEngine.Debug.LogException(e);
                    Finish(request, result, false, Loc.T("Could not save {0}: {1}", request.FileName, e.Message));
                    yield break;
                }
                result.TotalMs = total.Elapsed.TotalMilliseconds;
                if (!saved) {
                    Finish(request, result, false, Loc.T("The image was not saved."));
                    yield break;
                }
                Finish(request, result, true, Loc.T("Image exported: {0} ({1}, {2} MB, {3} s)", request.FileName, size,
                       Mb(file.LongLength), (result.TotalMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture)));
            } finally {
                renderer.Dispose();
                if (owner == runner) owner = null;
            }
        }

        static void Finish(ExportRequest request, ExportResult result, bool ok, string message) {
            result.Succeeded = ok;
            result.Message = message;
            result.HeapAfter = WebDownload.HeapBytes();
            Last = result;
            Say(request, message, ok ? ColorOk : ColorError);
            UnityEngine.Debug.Log("[YAFE-Export] " + result);
            if (request.Done == null) return;
            try { request.Done(result); } catch (Exception e) { UnityEngine.Debug.LogException(e); }
        }

        static void Say(ExportRequest request, string message, string colour) {
            if (request.Log == null) return;
            try { request.Log(message, colour); } catch (Exception e) { UnityEngine.Debug.LogWarning("[YAFE-Export] log: " + e.Message); }
        }

        static string Ext(ExportFormat f) { return f == ExportFormat.Jpg ? "JPG" : "PNG"; }

        static string Mb(long bytes) {
            return (bytes / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
