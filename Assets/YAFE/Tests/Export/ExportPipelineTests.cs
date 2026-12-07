using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace YAFE.Export.Tests {

    /// ExportPipeline with a fake renderer: one export at a time, error paths, the owner's lifetime, the test sink.
    public class ExportPipelineTests {

        sealed class FakeRenderer : ITiledRenderer {
            public int Width { get; set; }
            public int Height { get; set; }
            public string Description { get { return "fake"; } }
            public float Progress { get; private set; }
            public string Error { get; private set; }
            public int Steps = 3;
            public bool Throw;
            public string FailWith;
            public bool Disposed;

            public FakeRenderer() { Width = 4; Height = 3; }

            public IEnumerator Render(byte[] rgb) {
                for (int k = 0; k < Steps; k++) {
                    if (Throw && k == 1) throw new InvalidOperationException("boom");
                    Progress = (k + 1f) / Steps;
                    yield return null;
                }
                if (FailWith != null) {
                    Error = FailWith;
                    yield break;
                }
                for (int i = 0; i < Width * Height * 3; i++) rgb[i] = (byte)(i * 7);
            }

            public void Dispose() { Disposed = true; }
        }

        GameObject host;
        readonly List<string> lines = new List<string>();
        readonly List<KeyValuePair<string, byte[]>> files = new List<KeyValuePair<string, byte[]>>();

        [SetUp]
        public void SetUp() {
            host = new GameObject("YAFE export pipeline test");
            lines.Clear();
            files.Clear();
            ExportPipeline.TestSink = (data, name) => files.Add(new KeyValuePair<string, byte[]>(name, data));
        }

        [TearDown]
        public void TearDown() {
            ExportPipeline.TestSink = null;
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
        }

        // Any MonoBehaviour can own an export; the pipeline only watches its lifetime.
        MonoBehaviour NewOwner() { return host.AddComponent<EventTrigger>(); }

        ExportRequest Request(ITiledRenderer renderer, string name) {
            return new ExportRequest {
                Renderer = renderer, Format = ExportFormat.Png, FileName = name, Save = null,
                Log = (message, colour) => lines.Add(message)
            };
        }

        static void RunToEnd(IEnumerator e) {
            int guard = 0;
            while (e.MoveNext()) {
                if (++guard > 100000) Assert.Fail("the export did not finish");
            }
        }

        [Test]
        public void OneExportAtATime_TheSecondIsRefused() {
            var a = new FakeRenderer();
            IEnumerator runA = ExportPipeline.Run(NewOwner(), Request(a, "a.png"));
            Assert.IsTrue(runA.MoveNext(), "the first export yields while it renders");
            Assert.IsTrue(ExportPipeline.Busy);

            var b = new FakeRenderer();
            ExportRequest second = Request(b, "b.png");
            int secondDone = 0;
            second.Done = result => secondDone++;
            RunToEnd(ExportPipeline.Run(NewOwner(), second));
            Assert.IsTrue(b.Disposed, "a refused export releases its renderer");
            Assert.AreEqual(0, secondDone, "a refused export has no result");
            CollectionAssert.Contains(lines, "An export is already running.");
            Assert.IsTrue(ExportPipeline.Busy, "the refusal does not end the first export");

            RunToEnd(runA);
            Assert.IsFalse(ExportPipeline.Busy);
            Assert.IsTrue(a.Disposed);
            Assert.AreEqual(1, files.Count, "one file");
            Assert.AreEqual("a.png", files[0].Key);
            int w, h;
            Assert.IsTrue(ExportEncoder.TryReadPngSize(files[0].Value, out w, out h));
            Assert.AreEqual(4, w);
            Assert.AreEqual(3, h);
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
            Assert.AreEqual("a.png", ExportPipeline.Last.FileName);
            Assert.AreEqual(files[0].Value.Length, ExportPipeline.Last.EncodedBytes);
        }

        [Test]
        public void RendererError_FailsTheExport_AndFreesThePipeline() {
            var r = new FakeRenderer { FailWith = "no graphics device" };
            RunToEnd(ExportPipeline.Run(NewOwner(), Request(r, "e.png")));
            Assert.IsFalse(ExportPipeline.Last.Succeeded);
            StringAssert.Contains("no graphics device", ExportPipeline.Last.Message);
            Assert.IsFalse(ExportPipeline.Busy);
            Assert.IsTrue(r.Disposed);
            Assert.AreEqual(0, files.Count, "nothing is saved");
        }

        [Test]
        public void RendererException_FailsTheExport_AndFreesThePipeline() {
            LogAssert.Expect(LogType.Exception, new Regex("boom"));
            var r = new FakeRenderer { Throw = true };
            RunToEnd(ExportPipeline.Run(NewOwner(), Request(r, "x.png")));
            Assert.IsFalse(ExportPipeline.Last.Succeeded);
            StringAssert.Contains("boom", ExportPipeline.Last.Message);
            Assert.IsFalse(ExportPipeline.Busy);
            Assert.IsTrue(r.Disposed);
            Assert.AreEqual(0, files.Count);
        }

        // The export buttons count their files in Done: the export runs on the pipeline's runner, and the button's
        // coroutine can stop (page switch) before the export ends.
        [Test]
        public void Done_GetsTheResult_OnceForEachExport() {
            var results = new List<ExportResult>();
            ExportRequest ok = Request(new FakeRenderer(), "ok.png");
            ok.Done = results.Add;
            RunToEnd(ExportPipeline.Run(NewOwner(), ok));
            ExportRequest failed = Request(new FakeRenderer { FailWith = "no graphics device" }, "no.png");
            failed.Done = results.Add;
            RunToEnd(ExportPipeline.Run(NewOwner(), failed));

            Assert.AreEqual(2, results.Count, "once for each export");
            Assert.IsTrue(results[0].Succeeded, results[0].ToString());
            Assert.AreEqual("ok.png", results[0].FileName);
            Assert.IsFalse(results[1].Succeeded);
            StringAssert.Contains("no graphics device", results[1].Message);
            Assert.AreSame(results[1], ExportPipeline.Last);
        }

        [Test]
        public void DoneException_IsLogged_AndThePipelineStaysFree() {
            LogAssert.Expect(LogType.Exception, new Regex("counter"));
            ExportRequest request = Request(new FakeRenderer(), "c.png");
            request.Done = result => { throw new InvalidOperationException("counter"); };
            RunToEnd(ExportPipeline.Run(NewOwner(), request));
            Assert.IsTrue(ExportPipeline.Last.Succeeded, ExportPipeline.Last.ToString());
            Assert.IsFalse(ExportPipeline.Busy);
            Assert.AreEqual(1, files.Count);
        }

        [Test]
        public void DestroyedOwner_FreesThePipeline() {
            var owner = new GameObject("YAFE export owner").AddComponent<EventTrigger>();
            var r = new FakeRenderer { Steps = 5 };
            IEnumerator run = ExportPipeline.Run(owner, Request(r, "d.png"));
            Assert.IsTrue(run.MoveNext());
            Assert.IsTrue(ExportPipeline.Busy);
            UnityEngine.Object.DestroyImmediate(owner.gameObject);
            Assert.IsFalse(ExportPipeline.Busy, "a scene reload (destroyed owner) must not block exports for good");
            ((IDisposable)run).Dispose();
            Assert.IsTrue(r.Disposed, "the abandoned export still releases its renderer");
        }
    }
}
