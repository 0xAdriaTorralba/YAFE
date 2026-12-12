using System;
using System.Globalization;
using UnityEngine;

namespace YAFE.UI.Toolkit {

    // The switch between the uGUI interface (the default until gate G2) and the UI Toolkit shell ([43] phase 2b).
    //  - Browser build: the address names it, as a query or hash value: "?ui=tk" or "#...&ui=tk". "ui=ugui" turns it
    //    off. The browser build ignores the saved key, so a visit with "ui=tk" never changes the next visit.
    //  - Editor and desktop or phone app: the PlayerPrefs key "yafe.ui.toolkit" = 1.
    // The value is read once per app start (the scene is built for one interface).
    public static class ToolkitSwitch {

        public const string PrefKey = "yafe.ui.toolkit";
        public const string UrlKey = "ui";
        public const string UrlOn = "tk";
        public const string UrlOff = "ugui";
        // Browser checks only: simulated safe-area insets in points, "tkinsets=top,bottom,left,right".
        public const string InsetsKey = "tkinsets";

        // Tests: forces the switch (null = the address or the saved key decides).
        public static bool? Override { get; set; }

        static bool? cached;

        public static bool On {
            get {
                if (Override.HasValue) return Override.Value;
                if (!cached.HasValue) cached = Resolve(CurrentUrl(), PlayerPrefs.GetInt(PrefKey, 0), Application.platform == RuntimePlatform.WebGLPlayer);
                return cached.Value;
            }
        }

        // Reads the switch again at the next query (tests that change the saved key).
        public static void Reset() { cached = null; }

        static string CurrentUrl() {
            try { return Application.absoluteURL ?? ""; } catch (Exception) { return ""; }
        }

        // browser: the address decides alone. Elsewhere the address can still turn it on (a deep link), then the key.
        public static bool Resolve(string url, int savedKey, bool browser) {
            if (TryGetValue(url, UrlKey, out string v)) {
                if (v == UrlOn) return true;
                if (v == UrlOff) return false;
            }
            return !browser && savedKey == 1;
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
