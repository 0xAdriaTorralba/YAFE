using System;
using System.Collections.Generic;
using System.Globalization;
#if (UNITY_WEBGL || UNITY_IOS) && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using UnityEngine;

namespace YAFE.Localization {

    public enum Language { English = 0, Catalan = 1, Spanish = 2 }

    // The language of the interface (docs/design/LANGUAGES.md).
    //  - The key of a text is its English text: Loc.T("Export image"). LocTable has one row per key with the Catalan and
    //    the Spanish text beside it.
    //  - A key can end with a context, "Light|fog": the part from '|' on is never shown. It separates two texts that are
    //    the same word in English and not in the other languages.
    //  - The language is the one of the system until the user picks one in the settings (saved in PlayerPrefs).
    //  - Row ids, element names, saved values and shared links stay in English: only what a person reads goes through T.
    public static class Loc {

        // The saved choice: "en", "ca" or "es". No key: the language of the system.
        public const string PrefKey = "yafe.language";

        public static readonly Language[] All = { Language.English, Language.Catalan, Language.Spanish };

        // After a change of the language. The shell builds its controls again.
        public static event Action Changed;

        static Language? current;

        // Tests: a language for the system (null: the real one). Reload reads the choice again.
        public static Language? SimulatedSystem { get; set; }

        // Tests: every text gets the mark ‹...›, so a text that did not come from here is easy to find.
        public static bool Pseudo { get; set; }

        static readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);

        // The keys that T was asked for and the table does not have. The tests need it to be empty.
        public static ICollection<string> Missing { get { return missing; } }

        public static void ClearMissing() { missing.Clear(); }

        public static Language Current {
            get {
                if (!current.HasValue) current = Choice ?? System;
                return current.Value;
            }
        }

        // The choice of the user, or null for the language of the system. Set saves it at once.
        public static Language? Choice {
            get { return FromCode(PlayerPrefs.GetString(PrefKey, "")); }
            set {
                Language before = Current;
                if (value.HasValue) PlayerPrefs.SetString(PrefKey, Code(value.Value));
                else PlayerPrefs.DeleteKey(PrefKey);
                PlayerPrefs.Save();
                current = null;
                TellBrowser();
                Debug.Log("[Language] " + Code(Current) + (value.HasValue ? " (picked)" : " (system)"));
                if (Current != before) Changed?.Invoke();
            }
        }

        // Reads the choice again (tests that change the key).
        public static void Reload() {
            Language? before = current;
            current = null;
            if (before.HasValue && before.Value != Current) Changed?.Invoke();
        }

        public static string Code(Language l) {
            switch (l) {
                case Language.Catalan: return "ca";
                case Language.Spanish: return "es";
                default: return "en";
            }
        }

        // The language of a tag ("ca", "ca-ES", "es_MX"), or null when the app does not have it.
        public static Language? FromCode(string tag) {
            if (string.IsNullOrEmpty(tag)) return null;
            int end = tag.IndexOfAny(new[] { '-', '_' });
            switch ((end > 0 ? tag.Substring(0, end) : tag).ToLowerInvariant()) {
                case "ca": return Language.Catalan;
                case "es": return Language.Spanish;
                case "en": return Language.English;
                default: return null;
            }
        }

        // The name of a language in that language.
        public static string NameOf(Language l) {
            switch (l) {
                case Language.Catalan: return "Català";
                case Language.Spanish: return "Español";
                default: return "English";
            }
        }

        // The language of the system: the first one of the browser or of the device that the app has. English
        // when the app does not have it.
        public static Language System {
            get {
                if (SimulatedSystem.HasValue) return SimulatedSystem.Value;
#if UNITY_WEBGL && !UNITY_EDITOR
                try {
                    foreach (string tag in (YAFE_Lang_Browser() ?? "").Split(',')) {
                        Language? l = FromCode(tag.Trim());
                        if (l.HasValue) return l.Value;
                    }
                } catch (Exception e) { Debug.LogWarning("[Language] browser: " + e.Message); }
                return Language.English;
#elif UNITY_IOS && !UNITY_EDITOR
                // The language that iOS itself selects for the app: the first one of the list of the device that the app
                // has, or the one of the settings page of the app. The Photos permission is in the same language.
                try { return FromCode(YAFE_AppLanguage() ?? "") ?? Language.English; }
                catch (Exception e) { Debug.LogWarning("[Language] device: " + e.Message); return Language.English; }
#else
                switch (Application.systemLanguage) {
                    case SystemLanguage.Catalan: return Language.Catalan;
                    case SystemLanguage.Spanish: return Language.Spanish;
                    default: return Language.English;
                }
#endif
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern string YAFE_Lang_Browser();
        [DllImport("__Internal")] static extern void YAFE_Lang_Set(string code, string choice);
#endif

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern string YAFE_AppLanguage();
#endif

        // The page gets the language too: its "lang" for screen readers, and the choice for the loading screen of the
        // next visit (index.html).
        public static void TellBrowser() {
#if UNITY_WEBGL && !UNITY_EDITOR
            try { YAFE_Lang_Set(Code(Current), Choice.HasValue ? Code(Choice.Value) : ""); }
            catch (Exception e) { Debug.LogWarning("[Language] page: " + e.Message); }
#endif
        }

        // ---- texts ----

        public static string T(string key) {
            if (string.IsNullOrEmpty(key)) return key ?? "";
            if (!LocTable.Has(key)) missing.Add(key);
            string text = In(Current, key);
            return Pseudo ? "‹" + text + "›" : text;
        }

        // With values: "Saved '{0}'.". Numbers have the invariant format; the caller formats the others.
        public static string T(string key, params object[] args) {
            return string.Format(CultureInfo.InvariantCulture, T(key), args);
        }

        // One or many: Count(1, "{0} palette", "{0} palettes").
        public static string Count(int n, string one, string many) {
            return T(n == 1 ? one : many, n);
        }

        // The text of a key in one language. A key that the table does not have gives its English text.
        public static string In(Language l, string key) {
            string text = l == Language.English ? null : LocTable.Find(l, key);
            return text ?? English(key);
        }

        // The English text of a key: without its context. A context is one word in small letters at the end, so the bars
        // of a formula ("|Re(z^d)| + i Im(z^d) + c.") stay.
        public static string English(string key) {
            int bar = key.LastIndexOf('|');
            if (bar <= 0 || bar == key.Length - 1) return key;
            for (int i = bar + 1; i < key.Length; i++) if (key[i] < 'a' || key[i] > 'z') return key;
            return key.Substring(0, bar);
        }

        // The mark between groups of three digits. Decimals have a point in every language, as the value fields.
        public static string ThousandsSeparator { get { return Current == Language.English ? "," : "\u00A0"; } }
    }
}
