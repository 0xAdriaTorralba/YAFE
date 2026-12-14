using System;
using System.Globalization;
using UnityEngine;

namespace YAFE.UI.Toolkit {

    // The UI Toolkit shell is the only interface since task E of [43] (2026-12-14): the uGUI interface is removed.
    // An address with "ui=ugui" or "ui=tk" and the old saved key "yafe.ui.toolkit" are accepted and ignored.
    // What stays here: reading values from the address of the page (the browser checks simulate safe-area insets).
    public static class ToolkitSwitch {

        // Browser checks only: simulated safe-area insets in points, "tkinsets=top,bottom,left,right".
        public const string InsetsKey = "tkinsets";

        static string CurrentUrl() {
            try { return Application.absoluteURL ?? ""; } catch (Exception) { return ""; }
        }

        // A value of the query ("?a=1&b=2") or the hash ("#a=1&b=2") of an address. The query wins.
        public static bool TryGetValue(string url, string key, out string value) {
            value = null;
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key)) return false;
            int hash = url.IndexOf('#');
            int query = url.IndexOf('?');
            if (query >= 0 && (hash < 0 || query < hash)) {
                string q = hash > query ? url.Substring(query + 1, hash - query - 1) : url.Substring(query + 1);
                if (Find(q, key, out value)) return true;
            }
            if (hash >= 0 && Find(url.Substring(hash + 1), key, out value)) return true;
            return false;
        }

        static bool Find(string pairs, string key, out string value) {
            value = null;
            foreach (string part in pairs.Split('&')) {
                int eq = part.IndexOf('=');
                string k = eq >= 0 ? part.Substring(0, eq) : part;
                if (!string.Equals(Uri.UnescapeDataString(k), key, StringComparison.Ordinal)) continue;
                value = eq >= 0 ? Uri.UnescapeDataString(part.Substring(eq + 1)) : "";
                return true;
            }
            return false;
        }

        // Simulated safe-area insets (points) from "tkinsets=top,bottom,left,right"; false without a valid value.
        public static bool TryGetInsets(string url, out float top, out float bottom, out float left, out float right) {
            top = bottom = left = right = 0f;
            if (!TryGetValue(url, InsetsKey, out string v) || string.IsNullOrEmpty(v)) return false;
            string[] p = v.Split(',');
            if (p.Length != 4) return false;
            var f = new float[4];
            for (int i = 0; i < 4; i++) {
                if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]) || f[i] < 0f || f[i] > 200f) return false;
            }
            top = f[0]; bottom = f[1]; left = f[2]; right = f[3];
            return true;
        }

        public static bool TryGetInsets(out float top, out float bottom, out float left, out float right) {
            return TryGetInsets(CurrentUrl(), out top, out bottom, out left, out right);
        }
    }
}
