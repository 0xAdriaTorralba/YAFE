using UnityEngine;

namespace YAFE.UI {

    public enum LayoutMode {
        // Wide screens: views side by side, parameter panel on the right side.
        Landscape,
        // Short landscape screens (phones turned sideways, small browser windows): same structure, compact sizes.
        CompactLandscape,
        // Tall screens: views stacked, parameter panel as a bottom sheet.
        Portrait
    }

    // Pure layout math. No scene access, so it is covered by EditMode tests.
    public static class ResponsiveMath {

        public static readonly Vector2 LandscapeReference = new Vector2(1920f, 1200f);
        public static readonly Vector2 CompactReference = new Vector2(1100f, 720f);
        public static readonly Vector2 PortraitReference = new Vector2(720f, 1280f);

        // Below this height in points a landscape screen uses the compact layout.
        public const float CompactMaxHeightPoints = 500f;
        // Apple HIG / Material minimum touch target.
        public const float MinTouchPoints = 44f;
        // Minimum body text size in points.
        public const float MinTextPoints = 13f;
        // Points per inch used as density 1 (Android mdpi / iOS @1x baseline).
        public const float BaselineDpi = 160f;

        // Pixels per point. Unknown DPI (0) and desktop DPI below the baseline count as 1.
        public static float Density(float dpi) {
            if (dpi <= 0f) return 1f;
            return Mathf.Clamp(dpi / BaselineDpi, 1f, 4f);
        }

        public static LayoutMode Classify(float widthPx, float heightPx, float dpi) {
            if (widthPx <= 0f || heightPx <= 0f) return LayoutMode.Landscape;
            if (widthPx < heightPx) return LayoutMode.Portrait;
            float heightPoints = heightPx / Density(dpi);
            return heightPoints < CompactMaxHeightPoints ? LayoutMode.CompactLandscape : LayoutMode.Landscape;
        }

        public static Vector2 ReferenceFor(LayoutMode mode) {
            switch (mode) {
                case LayoutMode.Portrait: return PortraitReference;
                case LayoutMode.CompactLandscape: return CompactReference;
                default: return LandscapeReference;
            }
        }

        // CanvasScaler "match width or height": 0 = match width, 1 = match height.
        // The side that would overflow decides: a screen wider than the reference aspect matches height,
        // a narrower one matches width, so the reference area always fits on screen.
        public static float MatchFor(float widthPx, float heightPx, Vector2 reference) {
            float screenAspect = widthPx / Mathf.Max(1f, heightPx);
            float refAspect = reference.x / reference.y;
            return screenAspect >= refAspect ? 1f : 0f;
        }

        // Same formula as CanvasScaler.HandleScaleWithScreenSize (log-space lerp between width and height scale).
        public static float CanvasScalerFactor(float widthPx, float heightPx, Vector2 reference, float match) {
            float logW = Mathf.Log(widthPx / reference.x, 2f);
            float logH = Mathf.Log(heightPx / reference.y, 2f);
            return Mathf.Pow(2f, Mathf.Lerp(logW, logH, match));
        }

        // Canvas scale factor (screen pixels per canvas unit) for a screen size.
        public static float ComputeScale(float widthPx, float heightPx, LayoutMode mode) {
            if (widthPx <= 0f || heightPx <= 0f) return 1f;
            Vector2 reference = ReferenceFor(mode);
            float match = MatchFor(widthPx, heightPx, reference);
            return CanvasScalerFactor(widthPx, heightPx, reference, match);
        }

        // Canvas units needed for a physical size in points.
        public static float PointsToUnits(float points, float scale, float dpi) {
            return points * Density(dpi) / Mathf.Max(0.0001f, scale);
        }

        // Minimum control height in canvas units. Zero when the device has no touch input.
        public static float MinTouchUnits(float scale, float dpi, bool touch) {
            return touch ? PointsToUnits(MinTouchPoints, scale, dpi) : 0f;
        }

        // Normalised anchors for a safe area given in pixels (origin bottom-left, like Screen.safeArea).
        public static void SafeAreaAnchors(Rect safeAreaPx, float screenW, float screenH, out Vector2 anchorMin, out Vector2 anchorMax) {
            if (screenW <= 0f || screenH <= 0f) {
                anchorMin = Vector2.zero;
                anchorMax = Vector2.one;
                return;
            }
            Rect clipped = Rect.MinMaxRect(
                Mathf.Clamp(safeAreaPx.xMin, 0f, screenW), Mathf.Clamp(safeAreaPx.yMin, 0f, screenH),
                Mathf.Clamp(safeAreaPx.xMax, 0f, screenW), Mathf.Clamp(safeAreaPx.yMax, 0f, screenH));
            if (clipped.width <= 0f || clipped.height <= 0f) {
                anchorMin = Vector2.zero;
                anchorMax = Vector2.one;
                return;
            }
            anchorMin = new Vector2(clipped.xMin / screenW, clipped.yMin / screenH);
            anchorMax = new Vector2(clipped.xMax / screenW, clipped.yMax / screenH);
        }

        // Splits an area into two cells: side by side (landscape) or stacked, first cell on top (portrait).
        public static void SplitViews(Rect area, bool sideBySide, float gap, out Rect first, out Rect second) {
            if (sideBySide) {
                float w = Mathf.Max(0f, (area.width - gap) * 0.5f);
                first = new Rect(area.xMin, area.yMin, w, area.height);
                second = new Rect(area.xMin + w + gap, area.yMin, w, area.height);
            } else {
                float h = Mathf.Max(0f, (area.height - gap) * 0.5f);
                first = new Rect(area.xMin, area.yMin + h + gap, area.width, h);
                second = new Rect(area.xMin, area.yMin, area.width, h);
            }
        }

        public struct CardFit {
            public float chromeScale;   // scale of header and footer
            public float viewScale;     // scale of the square fractal view
            public Rect header, view, footer;
        }

        // Fits a "card" (header strip, square view, footer strip, all designed at designWidth) into a cell.
        // Header and footer keep their internal layout and are scaled uniformly; the view takes the rest.
        // maxChromeShare limits header + footer to that fraction of the cell height (short cells keep a usable view).
        public static CardFit FitCard(Rect cell, float designWidth, float headerH, float viewDesign, float footerH,
                                      float gap, float minChrome, float maxChrome, bool showChrome, float maxChromeShare = 1f) {
            var fit = new CardFit();
            float byWidth = cell.width / designWidth;
            float byHeight = (headerH + footerH) > 0f ? cell.height * maxChromeShare / (headerH + footerH) : byWidth;
            float k = Mathf.Clamp(Mathf.Min(byWidth, byHeight), minChrome, maxChrome);
            float hh = showChrome ? headerH * k : 0f;
            float fh = showChrome ? footerH * k : 0f;
            float gaps = showChrome ? 2f * gap : 0f;
            float side = Mathf.Max(0f, Mathf.Min(cell.width, cell.height - hh - fh - gaps));
            float total = hh + fh + gaps + side;
            float top = cell.yMax - Mathf.Max(0f, (cell.height - total) * 0.5f);
            float cx = cell.center.x;
            float chromeW = designWidth * k;
            fit.chromeScale = k;
            fit.viewScale = viewDesign > 0f ? side / viewDesign : 0f;
            fit.header = new Rect(cx - chromeW * 0.5f, top - hh, chromeW, hh);
            float viewTop = top - hh - (showChrome ? gap : 0f);
            fit.view = new Rect(cx - side * 0.5f, viewTop - side, side, side);
            fit.footer = new Rect(cx - chromeW * 0.5f, fit.view.yMin - (showChrome ? gap : 0f) - fh, chromeW, fh);
            return fit;
        }

        // Uniform scale that fits a design size into an area, clamped.
        public static float FitScale(Vector2 area, Vector2 design, float min, float max) {
            if (design.x <= 0f || design.y <= 0f) return 1f;
            return Mathf.Clamp(Mathf.Min(area.x / design.x, area.y / design.y), min, max);
        }

        // Size that covers an area while keeping an aspect ratio (crop, no letterbox).
        public static Vector2 CoverSize(Vector2 area, float aspect) {
            if (aspect <= 0f) return area;
            float w = area.x, h = area.x / aspect;
            if (h < area.y) { h = area.y; w = h * aspect; }
            return new Vector2(w, h);
        }

        public struct PageRegions {
            public Rect views;   // fractal views
            public Rect logs;    // log strip under the views (height 0 when hidden)
            public Rect dock;    // parameter panel (side panel or bottom sheet), including its toolbar handle
        }

        // Splits a page (origin bottom-left, size in canvas units) into views, logs and dock.
        // handle: size of the collapsed dock (toolbar strip). panelWidth: open side panel. sheetFraction: open bottom sheet.
        public static PageRegions SplitPage(Vector2 page, LayoutMode mode, bool dockOpen, bool hasDock,
                                            float handle, float panelWidth, float sheetFraction, float logsHeight) {
            var r = new PageRegions();
            Rect rest = new Rect(0f, 0f, page.x, page.y);
            if (hasDock) {
                if (mode == LayoutMode.Portrait) {
                    float h = dockOpen ? Mathf.Max(handle, page.y * sheetFraction) : handle;
                    h = Mathf.Min(h, page.y);
                    r.dock = new Rect(0f, 0f, page.x, h);
                    rest = new Rect(0f, h, page.x, page.y - h);
                } else {
                    float w = dockOpen ? Mathf.Max(handle, Mathf.Min(panelWidth, page.x * 0.45f)) : handle;
                    w = Mathf.Min(w, page.x);
                    r.dock = new Rect(page.x - w, 0f, w, page.y);
                    rest = new Rect(0f, 0f, page.x - w, page.y);
                }
            }
            float lh = Mathf.Clamp(logsHeight, 0f, rest.height * 0.3f);
            r.logs = new Rect(rest.xMin, rest.yMin, rest.width, lh);
            r.views = new Rect(rest.xMin, rest.yMin + lh, rest.width, rest.height - lh);
            return r;
        }
    }
}
