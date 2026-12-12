using UnityEngine;
using UnityEngine.UI;

namespace YAFE.UI {

    // The part of a square fractal view that is on screen ([43] phase 2b M2, full-bleed views).
    // The UI Toolkit shell fills each view cell edge to edge. A 2D view draws a square window of the complex plane,
    // so the cell shows a crop of it: the view RectTransform covers the cell only, and the crop (normalized, origin
    // bottom-left) says which part of the square that is. GPU views crop with RawImage.uvRect (the shaders take the
    // vertex UVs), CPU views with a sprite rect on their texture (FractalCPU.DisplayCrop).
    // Code that maps a screen point to the view (gestures, seed picking, the coordinate read-out) maps the point to
    // 0..1 of the visible rect first, then through the crop to 0..1 of the whole square.
    public static class ViewCrop {

        public static readonly Rect Full = new Rect(0f, 0f, 1f, 1f);

        public static Rect Get(Component view) {
            if (view == null) return Full;
            var cpu = view.GetComponent<FractalCPU>();
            if (cpu != null) return cpu.DisplayCrop;
            var raw = view.GetComponent<RawImage>();
            if (raw != null) return Valid(raw.uvRect) ? raw.uvRect : Full;
            return Full;
        }

        public static void Set(Component view, Rect crop) {
            if (view == null) return;
            if (!Valid(crop)) crop = Full;
            var cpu = view.GetComponent<FractalCPU>();
            if (cpu != null) { cpu.SetDisplayCrop(crop); return; }
            var raw = view.GetComponent<RawImage>();
            if (raw != null && raw.uvRect != crop) raw.uvRect = crop;
        }

        public static bool Valid(Rect crop) {
            return crop.width > 1e-5f && crop.height > 1e-5f;
        }

        // 0..1 of the visible rect -> 0..1 of the whole square view.
        public static Vector2 ToFull(Rect crop, Vector2 visible01) {
            return YAFE.UI.Toolkit.ShellLayout.CropToFull(crop, visible01);
        }

        // The whole square in the local space of the visible rect.
        public static Rect FullRect(Rect visible, Rect crop) {
            return YAFE.UI.Toolkit.ShellLayout.CropFullRect(visible, crop);
        }
    }
}
