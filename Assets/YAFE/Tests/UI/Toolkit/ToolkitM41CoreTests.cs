using NUnit.Framework;
using UnityEngine;
using YAFE.UI.Toolkit;

namespace YAFE.Tests.UI.Toolkit {

    // Milestone 4.1 of the UI Toolkit shell ([43] phase 2b): the default switch for gate G2, the haptics setting and the
    // shell flag that keeps Esc from quitting the app.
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

        // ---- default switch (gate G2) ----

        [Test]
        public void DefaultSwitchIsOnSinceG2() {
            Assert.IsTrue(ToolkitSwitch.DefaultOn, "gate G2: the shell is the default");
            Assert.IsNull(ToolkitSwitch.DefaultOverride);
            Assert.IsTrue(ToolkitSwitch.Default);
            Assert.IsTrue(ToolkitSwitch.Resolve("https://example.org/yafe/", -1, true, ToolkitSwitch.DefaultOn), "the browser without ui= gets the shell");
            Assert.IsFalse(ToolkitSwitch.Resolve("https://example.org/yafe/?ui=ugui", -1, true, ToolkitSwitch.DefaultOn), "ui=ugui is the way back");
        }

        [Test]
        public void DefaultOnMakesTheShellTheDefault() {
            // Browser: no "ui" in the address -> the default.
            Assert.IsTrue(ToolkitSwitch.Resolve("https://example.org/yafe/", -1, true, true));
            Assert.IsTrue(ToolkitSwitch.Resolve("https://example.org/yafe/#v=1&t=gpu2d", 0, true, true), "the saved key does not count in the browser");
            Assert.IsTrue(ToolkitSwitch.Resolve("", -1, false, true));
            Assert.IsTrue(ToolkitSwitch.Resolve("", 2, false, true), "an unknown saved value is the default");
        }

        [Test]
        public void UguiForcesTheOldInterfaceWithEitherDefault() {
            foreach (bool def in new[] { false, true }) {
                Assert.IsFalse(ToolkitSwitch.Resolve("https://example.org/yafe/?ui=ugui", -1, true, def), "query, default " + def);
                Assert.IsFalse(ToolkitSwitch.Resolve("https://example.org/yafe/#v=1&t=gpu2d&ui=ugui", -1, true, def), "hash, default " + def);
                Assert.IsFalse(ToolkitSwitch.Resolve("https://example.org/yafe/?ui=ugui#v=1", -1, true, def), "query with a hash, default " + def);
                Assert.IsFalse(ToolkitSwitch.Resolve("yafe://open?ui=ugui", 1, false, def), "app deep link, default " + def);
                Assert.IsFalse(ToolkitSwitch.Resolve("", 0, false, def), "app saved key 0, default " + def);
                Assert.IsTrue(ToolkitSwitch.Resolve("https://example.org/yafe/?ui=tk", -1, true, def), "ui=tk, default " + def);
            }
        }

        [Test]
        public void SwitchPropertyFollowsTheDefaultOverride() {
            bool hadKey = PlayerPrefs.HasKey(ToolkitSwitch.PrefKey);
            int saved = PlayerPrefs.GetInt(ToolkitSwitch.PrefKey, -1);
            try {
                ToolkitSwitch.Override = null;
                PlayerPrefs.DeleteKey(ToolkitSwitch.PrefKey);
                foreach (bool def in new[] { false, true }) {
                    ToolkitSwitch.DefaultOverride = def;
                    ToolkitSwitch.Reset();
                    Assert.AreEqual(def, ToolkitSwitch.On, "no saved key, default " + def);
                }
                ToolkitSwitch.DefaultOverride = true;
                PlayerPrefs.SetInt(ToolkitSwitch.PrefKey, 0);
                ToolkitSwitch.Reset();
                Assert.IsFalse(ToolkitSwitch.On, "a saved 0 keeps uGUI after the default changes");
            } finally {
                ToolkitSwitch.DefaultOverride = null;
                if (hadKey) PlayerPrefs.SetInt(ToolkitSwitch.PrefKey, saved); else PlayerPrefs.DeleteKey(ToolkitSwitch.PrefKey);
                ToolkitSwitch.Reset();
            }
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
