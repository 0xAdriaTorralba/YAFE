using NUnit.Framework.Interfaces;
using UnityEngine.TestRunner;
using YAFE.UI.Toolkit;

[assembly: TestRunCallback(typeof(YAFE.Tests.UI.Toolkit.PlayMode.OldTestsUseUgui))]

namespace YAFE.Tests.UI.Toolkit.PlayMode {

    // [43] G2: the UI Toolkit shell is the default (ToolkitSwitch.DefaultOn). The PlayMode tests of the uGUI interface
    // (every test outside YAFE.Tests.UI.Toolkit) keep the uGUI interface: the switch is forced off before each of them
    // starts (before its SetUp) and released after it, like the old browser checks that add ui=ugui. The shell tests
    // set the switch themselves. Remove this with the uGUI interface.
    public class OldTestsUseUgui : ITestRunCallback {

        const string ShellTests = "YAFE.Tests.UI.Toolkit.";

        public void RunStarted(ITest testsToRun) { }

        public void RunFinished(ITestResult testResults) { ToolkitSwitch.Override = null; }

        public void TestStarted(ITest test) {
            if (test.IsSuite) return;
            ToolkitSwitch.Override = test.FullName.StartsWith(ShellTests) ? (bool?)null : false;
        }

        public void TestFinished(ITestResult result) {
            if (result.Test.IsSuite) return;
            if (!result.Test.FullName.StartsWith(ShellTests)) ToolkitSwitch.Override = null;
        }
    }
}
