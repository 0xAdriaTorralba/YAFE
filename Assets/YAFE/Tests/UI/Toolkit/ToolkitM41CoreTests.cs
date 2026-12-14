using NUnit.Framework;
using UnityEngine;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    // Milestone 4.1 of the UI Toolkit shell ([43] phase 2b): the haptics setting and the shell flag that keeps Esc from
    // quitting the app.
    public class ToolkitM41CoreTests {

        bool hadHapticsKey;
        int savedHaptics;

        [SetUp]
        public void SetUp() {
            hadHapticsKey = PlayerPrefs.HasKey(ShellHaptics.PrefKey);
            savedHaptics = PlayerPrefs.GetInt(ShellHaptics.PrefKey, 1);
            ShellHaptics.Reset();
            ShellHaptics.Sink = null;
            ShellPointer.Probe = null;
        }

        [TearDown]
        public void TearDown() {
            if (hadHapticsKey) PlayerPrefs.SetInt(ShellHaptics.PrefKey, savedHaptics);
            else PlayerPrefs.DeleteKey(ShellHaptics.PrefKey);
            ShellHaptics.ReloadSetting();
            ShellHaptics.Reset();
            ShellHaptics.Sink = null;
            ShellPointer.Probe = null;
        }

        // ---- haptics setting ----

        [Test]
        public void HapticsAreOnByDefault() {
            PlayerPrefs.DeleteKey(ShellHaptics.PrefKey);
            ShellHaptics.ReloadSetting();
            Assert.IsTrue(ShellHaptics.Enabled);
        }

        [Test]
        public void HapticsOffPlaysNothingAndIsSaved() {
            int heard = 0;
            ShellHaptics.Sink = k => heard++;
            ShellHaptics.Enabled = false;
            Assert.AreEqual(0, PlayerPrefs.GetInt(ShellHaptics.PrefKey, 1), "the setting is saved");
            ShellHaptics.Selection();
            ShellHaptics.Success();
            Assert.AreEqual(0, heard, "nothing reaches the platform");
            Assert.AreEqual(0, ShellHaptics.Total, "nothing is counted as played");
            Assert.AreEqual(2, ShellHaptics.Dropped);
            ShellHaptics.ReloadSetting();
            Assert.IsFalse(ShellHaptics.Enabled, "the saved setting is read again");
            ShellHaptics.Enabled = true;
            ShellHaptics.ImpactLight();
            Assert.AreEqual(1, heard);
            Assert.AreEqual(1, ShellHaptics.Count(HapticKind.ImpactLight));
        }

        // ---- Esc ----

        [Test]
        public void ShellActiveFollowsTheProbe() {
            Assert.IsFalse(ShellPointer.ShellActive, "no shell: the 3D camera keeps Esc = quit");
            ShellPointer.Probe = p => false;
            Assert.IsTrue(ShellPointer.ShellActive, "a shell runs: Esc is the shell's");
            ShellPointer.Probe = null;
            Assert.IsFalse(ShellPointer.ShellActive);
        }
    }
}
