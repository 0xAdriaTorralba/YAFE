using System;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.Export {

    /// Where the export runs. It decides the largest export the "Export resolution" row offers.
    public enum ExportPlatform { Desktop = 0, Web = 1, Mobile = 2 }

    /// One "Export resolution" choice. Width and height 0 is "Screen": the export of the on-screen image
    /// (the export that existed before the tiled export).
    public sealed class ExportPreset {
        public readonly string Id;
        public readonly string Label;
        public readonly int Width;
        public readonly int Height;

        public ExportPreset(string id, string label, int width, int height) {
            Id = id;
            Label = label;
            Width = width;
            Height = height;
        }

        public bool IsScreen { get { return Width <= 0 || Height <= 0; } }

        public long Pixels { get { return IsScreen ? 0L : (long)Width * Height; } }

        public override string ToString() { return Label; }
    }

    public static class ExportPresets {

        public static readonly ExportPreset Screen = new ExportPreset("screen", "Screen", 0, 0);
        public static readonly ExportPreset FullHD = new ExportPreset("1080p", "1080p (1920x1080)", 1920, 1080);
        public static readonly ExportPreset UHD4K = new ExportPreset("4k", "4K (3840x2160)", 3840, 2160);
        public static readonly ExportPreset UHD8K = new ExportPreset("8k", "8K (7680x4320)", 7680, 4320);
        public static readonly ExportPreset UHD16K = new ExportPreset("16k", "16K (15360x8640)", 15360, 8640);

        public static readonly ExportPreset[] All = { Screen, FullHD, UHD4K, UHD8K, UHD16K };

        /// Largest export per platform, in pixels. The export keeps the whole image as RGB (3 bytes per pixel)
        /// plus its encoded file in memory. In a browser that memory is the wasm heap (it grows, never shrinks):
        /// 8K = 100 MB of RGB plus the PNG. Phones and mobile browsers stop at 4K (25 MB of RGB).
        public static long MaxPixels(ExportPlatform platform) {
            switch (platform) {
                case ExportPlatform.Desktop: return UHD16K.Pixels;
                case ExportPlatform.Web: return UHD8K.Pixels;
                default: return UHD4K.Pixels;
            }
        }

        public static ExportPlatform CurrentPlatform {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return Application.isMobilePlatform ? ExportPlatform.Mobile : ExportPlatform.Web;
#elif (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                return ExportPlatform.Mobile;
#else
                return ExportPlatform.Desktop;
#endif
            }
        }

        /// The presets offered on a platform, in order (Screen first).
        public static List<ExportPreset> Available(ExportPlatform platform) {
            var list = new List<ExportPreset>();
            long max = MaxPixels(platform);
            foreach (var p in All) {
                if (p.IsScreen || p.Pixels <= max) list.Add(p);
            }
            return list;
        }

        public static ExportPreset Find(string id) {
            foreach (var p in All) {
                if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
        }
    }

    /// The current "Export resolution" choice. One choice for the 2D CPU, 2D GPU and 3D pages; each page shows
    /// it as a row of its options panel. It starts at Screen in every session (not saved).
    public static class ExportSelection {

        static ExportPreset selected = ExportPresets.Screen;

        public static ExportPlatform Platform = ExportPresets.CurrentPlatform;

        public static List<ExportPreset> Available { get { return ExportPresets.Available(Platform); } }

        public static ExportPreset Selected {
            get { return Available.Contains(selected) ? selected : ExportPresets.Screen; }
            set { selected = value != null && Available.Contains(value) ? value : ExportPresets.Screen; }
        }

        public static IList<string> Labels() {
            var labels = new List<string>();
            foreach (var p in Available) labels.Add(p.Label);
            return labels;
        }

        public static int SelectedIndex {
            get { return Mathf.Max(0, Available.IndexOf(selected)); }
            set {
                var list = Available;
                selected = list[Mathf.Clamp(value, 0, list.Count - 1)];
            }
        }

        /// Selects a preset by id ("screen", "1080p", "4k", "8k", "16k"). False when the id is unknown or the
        /// preset is too large for this platform; the choice does not change then.
        public static bool Select(string id) {
            var p = ExportPresets.Find(id);
            if (p == null || !Available.Contains(p)) return false;
            selected = p;
            return true;
        }
    }
}
