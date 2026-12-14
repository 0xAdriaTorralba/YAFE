using UnityEngine;

namespace YAFE.UI {

    // Every PlayerPrefs key the YAFE UI writes. Tests clear them so a saved tab, view or option from an earlier
    // run cannot change the scene they drive (RememberSettings restores the saved tab two frames after start).
    public static class YafePrefs {

        static readonly string[] Pages = { "cpu2d", "gpu2d", "gpu3d" };

        public static string[] AllKeys() {
            var keys = new System.Collections.Generic.List<string> {
                "yafe.tab", "yafe.parallel", "yafe.welcome.seen",
                "yafe.cpu2d.view", "yafe.gpu2d.view"   // the uGUI portrait view switch (removed in task E): old saved keys
            };
            foreach (var m in System.Enum.GetNames(typeof(LayoutMode))) keys.Add("yafe.dock.open." + m);
            foreach (var p in Pages) {
                keys.Add("yafe." + p + ".colormap");
                keys.Add("yafe." + p + ".colormap.name");
                keys.Add("yafe." + p + ".iterations");
            }
            return keys.ToArray();
        }

        public static void DeleteAll() {
            foreach (var k in AllKeys()) PlayerPrefs.DeleteKey(k);
            PlayerPrefs.Save();
        }
    }
}
