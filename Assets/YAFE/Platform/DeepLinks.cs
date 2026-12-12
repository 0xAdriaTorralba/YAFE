using System;
using UnityEngine;

namespace YAFE.Platform {

    // Incoming app links. The iOS app opens two kinds of URL:
    //   universal links   https://www.0xadriatorralba.me/YAFE/#v=1&t=gpu2d&...  (Associated Domains entitlement)
    //   custom scheme     yafe://open#v=1&t=gpu2d&...                           (for tests: xcrun simctl openurl)
    // Both carry a shared view in the fragment, in the format of YAFE.UI.ViewLink. HashFromUrl returns that fragment;
    // the view-link bridge hands it to ViewLinkController, the same way the browser hands it a changed URL hash.
    //   cold start   Application.absoluteURL holds the URL the app was opened with (StartupHash).
    //   running app  Application.deepLinkActivated reports each new URL (Listen).
    public static class DeepLinks {

        public const string Scheme = "yafe";
        // Hosts of the published site; the app accepts universal links to these hosts only.
        public static readonly string[] Hosts = { "www.0xadriatorralba.me", "0xadriatorralba.me" };

        static Action<string> listener;
        static bool hooked;

        // The view hash of a YAFE URL without the leading '#', or null for another URL or a URL without a view.
        // A yafe:// URL can also carry the view in the query (yafe://open?v=1&t=cpu2d...), because some tools drop
        // the fragment.
        public static string HashFromUrl(string url) {
            if (string.IsNullOrEmpty(url)) return null;
            url = url.Trim();
            int colon = url.IndexOf(':');
            if (colon <= 0) return null;
            string scheme = url.Substring(0, colon).ToLowerInvariant();
            bool custom = scheme == Scheme;
            if (!custom) {
                if (scheme != "https" && scheme != "http") return null;
                if (!IsSiteHost(HostOf(url, colon))) return null;
            }
            int hash = url.IndexOf('#');
            if (hash >= 0) return NonEmpty(url.Substring(hash + 1));
            if (!custom) return null;
            int query = url.IndexOf('?');
            return query >= 0 ? NonEmpty(url.Substring(query + 1)) : null;
        }

        // The view hash of the URL that started the app, or null.
        public static string StartupHash() {
            return HashFromUrl(Application.absoluteURL);
        }

        // Sets the one receiver of view hashes from URLs that arrive while the app runs. A new call replaces the
        // receiver of the previous call (the view-link controller of the previous scene). Null removes it.
        public static void Listen(Action<string> onHash) {
            listener = onHash;
            if (hooked || onHash == null) return;
            hooked = true;
            Application.deepLinkActivated += url => Receive(url);
        }

        // Hands the view of a URL to the receiver. Returns false when the URL holds no YAFE view or no receiver is set.
        public static bool Receive(string url) {
            string hash = HashFromUrl(url);
            if (hash == null) {
                Debug.Log("[YAFE-Link] ignored URL " + url);
                return false;
            }
            Debug.Log("[YAFE-Link] open " + url);
            if (listener == null) return false;
            listener(hash);
            return true;
        }

        static string HostOf(string url, int colon) {
            int start = colon + 1;
            while (start < url.Length && url[start] == '/') start++;
            int end = start;
            while (end < url.Length && url[end] != '/' && url[end] != '?' && url[end] != '#') end++;
            string host = url.Substring(start, end - start);
            int at = host.LastIndexOf('@');
            if (at >= 0) host = host.Substring(at + 1);
            int port = host.IndexOf(':');
            if (port >= 0) host = host.Substring(0, port);
            return host.ToLowerInvariant();
        }

        static bool IsSiteHost(string host) {
            return Array.IndexOf(Hosts, host) >= 0;
        }

        static string NonEmpty(string s) {
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }
}
