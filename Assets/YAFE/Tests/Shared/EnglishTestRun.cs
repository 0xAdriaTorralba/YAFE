using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.TestRunner;
using YAFE.Localization;

[assembly: TestRunCallback(typeof(YAFE.Tests.EnglishTestRun))]

namespace YAFE.Tests {

    // Every test run is in English, whatever the language of the computer and the choice saved in this Editor are. The
    // saved choice comes back at the end. Tests of the other languages set Loc.Choice themselves.
    public sealed class EnglishTestRun : ITestRunCallback {

        const string Kept = "yafe.tests.language";

        public void RunStarted(ITest testsToRun) {
            if (PlayerPrefs.HasKey(Loc.PrefKey)) PlayerPrefs.SetString(Kept, PlayerPrefs.GetString(Loc.PrefKey));
            PlayerPrefs.DeleteKey(Loc.PrefKey);
            Loc.SimulatedSystem = Language.English;
            Loc.Reload();
        }

        public void RunFinished(ITestResult testResults) {
            if (PlayerPrefs.HasKey(Kept)) PlayerPrefs.SetString(Loc.PrefKey, PlayerPrefs.GetString(Kept));
            PlayerPrefs.DeleteKey(Kept);
            PlayerPrefs.Save();
            Loc.SimulatedSystem = null;
            Loc.Reload();
        }

        public void TestStarted(ITest test) { }
        public void TestFinished(ITestResult result) { }
    }
}
