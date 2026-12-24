using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using YAFE.Platform;
using YAFE.UI;

namespace YAFE.Platform.Tests {

    // URL handoff of the iOS app (yafe:// and universal links -> view hash -> ViewLink) and the platform wrappers
    // that do nothing outside the iOS player.
    public class DeepLinkTests {

        const string SimctlUrl = "yafe://open#v=1&t=gpu2d&mx=-0.5&my=0&mz=2";

        [TearDown]
        public void TearDown() {
            DeepLinks.Listen(null);
        }

        [Test]
        public void CustomSchemeUrlGivesTheViewHash() {
            Assert.AreEqual("v=1&t=gpu2d&mx=-0.5&my=0&mz=2", DeepLinks.HashFromUrl(SimctlUrl));
            Assert.AreEqual("v=1&t=cpu2d&it=200", DeepLinks.HashFromUrl("YAFE://anything/else#v=1&t=cpu2d&it=200"));
        }

        [Test]
        public void CustomSchemeUrlCanCarryTheViewInTheQuery() {
            Assert.AreEqual("v=1&t=gpu3d&it=50", DeepLinks.HashFromUrl("yafe://open?v=1&t=gpu3d&it=50"));
        }

        [Test]
        public void UniversalLinkOfThePublishedSiteGivesTheViewHash() {
            string hash = "v=1&t=cpu2d&mx=-0.75&my=0.1&mz=0.5";
            Assert.AreEqual(hash, DeepLinks.HashFromUrl(ViewLinkBridge.LinkUrl(hash)));
            Assert.AreEqual(hash, DeepLinks.HashFromUrl("https://0xadriatorralba.me/YAFE/#" + hash));
            Assert.AreEqual(hash, DeepLinks.HashFromUrl("https://WWW.0xAdriaTorralba.me:443/YAFE/index.html#" + hash));
        }

        [Test]
        public void OtherUrlsGiveNoHash() {
            Assert.IsNull(DeepLinks.HashFromUrl(null));
            Assert.IsNull(DeepLinks.HashFromUrl(""));
            Assert.IsNull(DeepLinks.HashFromUrl("yafe://open"));
            Assert.IsNull(DeepLinks.HashFromUrl("yafe://open#"));
            Assert.IsNull(DeepLinks.HashFromUrl("https://www.0xadriatorralba.me/YAFE/"));
            Assert.IsNull(DeepLinks.HashFromUrl("https://www.0xadriatorralba.me/YAFE/?v=1&t=cpu2d&it=200"));
            Assert.IsNull(DeepLinks.HashFromUrl("https://example.com/YAFE/#v=1&t=cpu2d&it=200"));
            Assert.IsNull(DeepLinks.HashFromUrl("https://www.0xadriatorralba.me.example.com/#v=1&t=cpu2d"));
            Assert.IsNull(DeepLinks.HashFromUrl("https://evil.example@example.com/#v=1&t=cpu2d"));
            Assert.IsNull(DeepLinks.HashFromUrl("mailto:someone#v=1&t=cpu2d"));
            Assert.IsNull(DeepLinks.HashFromUrl("not a url"));
        }

        [Test]
        public void SimctlUrlDecodesToTheGpu2DView() {
            Assert.IsTrue(ViewLink.TryDecode(DeepLinks.HashFromUrl(SimctlUrl), out var state));
            Assert.AreEqual(ViewLinkState.PageGpu2D, state.page);
            Assert.AreEqual(-0.5, state.mx.Value, 1e-12);
            Assert.AreEqual(0.0, state.my.Value, 1e-12);
            Assert.AreEqual(2.0, state.mz.Value, 1e-12);
        }

        [Test]
        public void SharedLinkRoundTripsThroughTheAppUrl() {
            var state = new ViewLinkState { page = ViewLinkState.PageCpu2D, mx = -0.743643887, my = 0.131825904, mz = 1e-5, cr = -0.8, ci = 0.156, iterations = 900 };
            string hash = ViewLink.Encode(state);
            Assert.IsTrue(ViewLink.TryDecode(DeepLinks.HashFromUrl(ViewLinkBridge.LinkUrl(hash)), out var back));
            Assert.AreEqual(hash, ViewLink.Encode(back));
        }

        [Test]
        public void ReceiveHandsTheHashToTheListener() {
            var got = new List<string>();
            DeepLinks.Listen(got.Add);
            LogAssert.Expect(LogType.Log, "[YAFE-Link] open " + SimctlUrl);
            Assert.IsTrue(DeepLinks.Receive(SimctlUrl));
            CollectionAssert.AreEqual(new[] { "v=1&t=gpu2d&mx=-0.5&my=0&mz=2" }, got);
        }

        [Test]
        public void ReceiveIgnoresOtherUrls() {
            var got = new List<string>();
            DeepLinks.Listen(got.Add);
            LogAssert.Expect(LogType.Log, "[YAFE-Link] ignored URL https://example.com/#v=1&t=cpu2d");
            Assert.IsFalse(DeepLinks.Receive("https://example.com/#v=1&t=cpu2d"));
            Assert.IsEmpty(got);
        }

        [Test]
        public void ListenReplacesThePreviousReceiver() {
            var first = new List<string>();
            var second = new List<string>();
            DeepLinks.Listen(first.Add);
            DeepLinks.Listen(second.Add);
            LogAssert.Expect(LogType.Log, "[YAFE-Link] open " + SimctlUrl);
            DeepLinks.Receive(SimctlUrl);
            Assert.IsEmpty(first);
            Assert.AreEqual(1, second.Count);
        }

        [Test]
        public void ReceiveWithoutReceiverReturnsFalse() {
            DeepLinks.Listen(null);
            LogAssert.Expect(LogType.Log, "[YAFE-Link] open " + SimctlUrl);
            Assert.IsFalse(DeepLinks.Receive(SimctlUrl));
        }

        [Test]
        public void EditorHasNoStartupLink() {
            // Application.absoluteURL is empty in the editor: no view to open at start.
            Assert.IsNull(DeepLinks.StartupHash());
        }

        [Test]
        public void ViewLinkBridgeOutsideTheIOSPlayerStillCopiesTheLink() {
            // The editor and desktop path of FinishShare: no share sheet, the link goes to the clipboard.
            string before = GUIUtility.systemCopyBuffer;
            try {
                ViewLinkBridge.FinishShare("v=1&t=cpu2d&it=200", "No Such Object", "OnShareResult");
                Assert.AreEqual(ViewLinkBridge.PublicUrl + "#v=1&t=cpu2d&it=200", GUIUtility.systemCopyBuffer);
            } finally {
                GUIUtility.systemCopyBuffer = before;
            }
        }
    }

    public class PlatformWrapperTests {

        [Test]
        public void HapticsDoNothingOutsideTheIOSPlayer() {
            Assert.IsFalse(Haptics.IsSupported);
            int before = Haptics.NativeCallCount;
            Assert.DoesNotThrow(() => {
                Haptics.Selection();
                Haptics.ImpactLight();
                Haptics.ImpactMedium();
                Haptics.Success();
            });
            Assert.AreEqual(before, Haptics.NativeCallCount);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void HapticsCanBeTurnedOff() {
            bool was = Haptics.Enabled;
            try {
                Haptics.Enabled = false;
                Assert.DoesNotThrow(Haptics.Success);
                Assert.AreEqual(0, Haptics.NativeCallCount);
            } finally {
                Haptics.Enabled = was;
            }
        }

        [Test]
        public void TheScreenStaysOnForAVideoAndInFrontForAnAnimation() {
            Assert.IsFalse(ScreenSleep.Wanted(true, false, false), "a still picture");
            Assert.IsTrue(ScreenSleep.Wanted(true, true, false), "an animation");
            Assert.IsTrue(ScreenSleep.Wanted(true, false, true), "a video");
            Assert.IsFalse(ScreenSleep.Wanted(false, false, false), "a still picture in the background");
            Assert.IsFalse(ScreenSleep.Wanted(false, true, false), "an animation in the background");
            Assert.IsTrue(ScreenSleep.Wanted(false, false, true), "a video in the background");
        }

        [Test]
        public void ShareSheetIsNotAvailableOutsideTheIOSPlayer() {
            Assert.IsFalse(ShareSheet.IsSupported);
            Assert.IsFalse(ShareSheet.ShareLink(ViewLinkBridge.PublicUrl, "x", "y"));
            Assert.IsFalse(ShareSheet.ShareImage("/tmp/none.png", null, "x", "y"));
            Assert.IsFalse(ShareSheet.Share(null, null, null, "x", "y"));
        }
    }
}
