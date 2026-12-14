using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace YAFE.GPU.TestShared {

    /// Opens a page of FractalsUIScene for the PlayMode tests of the engine. The UI Toolkit shell is the only
    /// interface since task E of [43]: the uGUI tab buttons are gone, and the page switcher (YAFE.UI.PageSwitcher)
    /// shows a page. The scene lives in Assembly-CSharp, so it is reached by reflection.
    public static class AppScene {

        public const string SceneName = "FractalsUIScene";
        // Page numbers of YAFE.UI.YafePage.
        public const int Cpu2D = 1, Gpu2D = 2, Gpu3D = 3;
        const string WelcomeKey = "yafe.welcome.seen";

        public static Type AppType(string name) {
            return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
        }

        /// Marks the welcome of the shell as seen: the first start shows the welcome and opens the Seahorse view
        /// on the GPU page, which would change the view under a test.
        public static void SkipWelcome() {
            PlayerPrefs.SetInt(WelcomeKey, 1);
        }

        /// Shows a page (1 CPU 2D, 2 GPU 2D, 3 GPU 3D).
        public static void SelectPage(int page) {
            Type switcher = AppType("YAFE.UI.PageSwitcher");
            Type pageType = AppType("YAFE.UI.YafePage");
            Assert.IsNotNull(switcher, "YAFE.UI.PageSwitcher type");
            Assert.IsNotNull(pageType, "YAFE.UI.YafePage type");
            switcher.GetMethod("SelectPage", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { Enum.ToObject(pageType, page) });
        }

        /// Loads the scene without the welcome, shows the page and waits the given number of frames.
        public static IEnumerator Open(int page, int frames = 20) {
            SkipWelcome();
            SceneManager.LoadScene(SceneName);
            for (int i = 0; i < 5; i++) yield return null;
            SelectPage(page);
            for (int i = 0; i < frames; i++) yield return null;
        }

        /// The options the shell built for the page (YAFE.UI.Toolkit.OptionsView), or null while they are not built.
        public static object ShellOptions(int page) {
            GameObject go = GameObject.Find("YAFE Toolkit Shell");
            if (go == null) return null;
            Component shell = go.GetComponent(AppType("YAFE.UI.Toolkit.ToolkitShell"));
            if (shell == null) return null;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            object options = shell.GetType().GetField("options", all).GetValue(shell);
            if (options == null || !(bool)options.GetType().GetProperty("Built").GetValue(options)) return null;
            if (Convert.ToInt32(options.GetType().GetProperty("Page").GetValue(options)) != page) return null;
            return options;
        }

        /// The descriptor (YAFE.UI.OptionDescriptor) of a row of the shell options, by id or by label, or null.
        public static object ShellRow(int page, string idOrLabel) {
            object options = ShellOptions(page);
            if (options == null) return null;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var rows = (IEnumerable)options.GetType().GetField("rows", all).GetValue(options);
            object byLabel = null;
            foreach (object row in rows) {
                object d = row.GetType().GetField("d").GetValue(row);
                if ((string)d.GetType().GetField("id").GetValue(d) == idOrLabel) return d;
                if (byLabel == null && (string)d.GetType().GetField("label").GetValue(d) == idOrLabel) byLabel = d;
            }
            return byLabel;
        }

        /// Waits until the shell options of the page have the row, and returns it.
        public static IEnumerator WaitShellRow(int page, string idOrLabel, Action<object> done, float timeout = 30f) {
            float start = Time.realtimeSinceStartup;
            object row = ShellRow(page, idOrLabel);
            while (row == null && Time.realtimeSinceStartup - start < timeout) {
                yield return null;
                row = ShellRow(page, idOrLabel);
            }
            Assert.IsNotNull(row, "shell options row '" + idOrLabel + "' on page " + page);
            done(row);
        }

        /// A field of a row descriptor (get, set, min, getMin, visible, click, ...).
        public static T RowField<T>(object row, string name) {
            FieldInfo f = row.GetType().GetField(name);
            Assert.IsNotNull(f, row.GetType().Name + "." + name);
            return (T)f.GetValue(row);
        }

        /// The root of a page ("Page 1 - 2D Fractals CPU", ...), active or not.
        public static Transform PageRoot(int page) {
            var layout = AppType("YAFE.UI.ResponsiveLayout");
            var instance = layout.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            Assert.IsNotNull(instance, "ResponsiveLayout.Instance");
            Type pageType = AppType("YAFE.UI.YafePage");
            return (Transform)layout.GetMethod("GetPage").Invoke(instance, new object[] { Enum.ToObject(pageType, page) });
        }
    }
}
