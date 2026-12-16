using System;
using System.Collections;
using System.Collections.Generic;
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

        /// The descriptors (YAFE.UI.OptionDescriptor) of the shell options of the page, in their order.
        public static IEnumerable<object> ShellRows(int page) {
            object options = ShellOptions(page);
            if (options == null) yield break;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (object row in (IEnumerable)options.GetType().GetField("rows", all).GetValue(options)) {
                yield return row.GetType().GetField("d").GetValue(row);
            }
        }

        /// The descriptor of a row of the shell options, by id or by label, or null.
        public static object ShellRow(int page, string idOrLabel) {
            object byLabel = null;
            foreach (object d in ShellRows(page)) {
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

        /// The row must exist: the shell builds the rows a few frames after the page opens (WaitShellRow).
        static object RequiredRow(int page, string id) {
            object row = ShellRow(page, id);
            Assert.IsNotNull(row, "shell options row '" + id + "' on page " + page);
            return row;
        }

        static IList<string> Choices(object row) {
            return RowField<Func<IList<string>>>(row, "options")();
        }

        /// The selected choice of a dropdown row.
        public static string Choice(int page, string id) {
            object row = RequiredRow(page, id);
            return Choices(row)[RowField<Func<int>>(row, "get")()];
        }

        /// Selects a choice of a dropdown row, as the user does.
        public static void Choose(int page, string id, string choice) {
            object row = RequiredRow(page, id);
            int index = Choices(row).IndexOf(choice);
            Assert.GreaterOrEqual(index, 0, choice + " is not a choice of " + id);
            RowField<Action<int>>(row, "set")(index);
        }

        /// The value of a slider row.
        public static float SliderValue(int page, string id) {
            return RowField<Func<float>>(RequiredRow(page, id), "get")();
        }

        /// Moves a slider row, as a drag does. The release of the slider is Release.
        public static void MoveSlider(int page, string id, float value) {
            RowField<Action<float>>(RequiredRow(page, id), "set")(value);
        }

        public static void Release(int page, string id) {
            RowField<Action>(RequiredRow(page, id), "commit")?.Invoke();
        }

        public static bool IsOn(int page, string id) {
            return RowField<Func<bool>>(RequiredRow(page, id), "get")();
        }

        public static void Switch(int page, string id, bool on) {
            RowField<Action<bool>>(RequiredRow(page, id), "set")(on);
        }

        public static void Click(int page, string id) {
            RowField<Action>(RequiredRow(page, id), "click")();
        }

        /// True when the shell shows the row.
        public static bool IsShown(int page, string id) {
            var visible = RowField<Func<bool>>(RequiredRow(page, id), "visible");
            return visible == null || visible();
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
