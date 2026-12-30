using NUnit.Framework;
using UnityEngine;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    public class ToolkitTextSizeTests {

        [SetUp] public void SetUp() { ShellTextSize.SimulatedSystem = 1f; ShellTextSize.Choice = null; }
        [TearDown] public void TearDown() { ShellTextSize.Choice = null; ShellTextSize.SimulatedSystem = null; }

        [Test]
        public void ThePhoneKeeps320Points() {
            Assert.AreEqual(120, ShellTextSize.Limit(393f, 852f));
            Assert.AreEqual(120, ShellTextSize.Limit(852f, 393f));
            Assert.AreEqual(100, ShellTextSize.Limit(320f, 568f));
            Assert.AreEqual(100, ShellTextSize.Limit(280f, 500f));
            Assert.AreEqual(200, ShellTextSize.Limit(1280f, 800f));
            Assert.AreEqual(200, ShellTextSize.Limit(744f, 1133f));
        }

        [Test]
        public void NoChoiceFollowsTheDevice() {
            ShellTextSize.SimulatedSystem = 1.3529f;   // a large Dynamic Type size
            Assert.AreEqual(135, ShellTextSize.Effective(1180f, 820f));
            Assert.AreEqual(120, ShellTextSize.Effective(393f, 852f), "limited on a phone");
            ShellTextSize.SimulatedSystem = 0.82f;
            Assert.AreEqual(100, ShellTextSize.Effective(1180f, 820f), "never smaller than the design");
            ShellTextSize.SimulatedSystem = 0f;
            Assert.AreEqual(100, ShellTextSize.Effective(1180f, 820f), "a platform without the setting");
        }

        [Test]
        public void AStepIsSavedAndTheSizeOfTheDeviceRemovesIt() {
            ShellTextSize.Step(1, 1280f, 800f);
            Assert.AreEqual(110, PlayerPrefs.GetInt(ShellTextSize.PrefKey));
            ShellTextSize.Reload();
            Assert.AreEqual(110, ShellTextSize.Effective(1280f, 800f), "read again");
            ShellTextSize.Step(-1, 1280f, 800f);
            Assert.IsFalse(PlayerPrefs.HasKey(ShellTextSize.PrefKey));
            for (int i = 0; i < 20; i++) ShellTextSize.Step(1, 1280f, 800f);
            Assert.AreEqual(200, ShellTextSize.Effective(1280f, 800f));
            ShellTextSize.Step(-1, 393f, 852f);
            Assert.AreEqual(110, ShellTextSize.Effective(393f, 852f), "one step from the size in use, not from 200");
        }
    }
}
