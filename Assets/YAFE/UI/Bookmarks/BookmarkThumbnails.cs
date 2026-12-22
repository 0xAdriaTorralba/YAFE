using System;
using UnityEngine;
using UnityEngine.UI;
using YAFE.GPU;

namespace YAFE.UI {

    // Small square pictures of the fractal views, for the bookmark list.
    //  - CPU 2D: the finished image of the view (a Texture2D).
    //  - GPU 2D: the settings of the view drawn again into a small texture.
    //  - 3D: the centre square of the camera picture.
    public static class BookmarkThumbnails {
        public const int Size = 160;         // stored with a bookmark
        const int JpgQuality = 80;

        // True when the view shows its final image: the CPU render is finished, the GPU view rests at its target.
        public static bool SourceReady(YafePage page, bool juliaView) {
            switch (page) {
                case YafePage.Cpu2D: {
                    var f = CpuView(juliaView);
                    return f != null && f.rp != null && f.rp.tex2D != null && f.GetFinished();
                }
                case YafePage.Gpu2D: {
                    var f = GpuView(juliaView);
                    if (f == null) return false;
                    var cam = f.GetComponent<CameraMovementController>();
                    if (cam == null) return true;
                    // Smooth movement: the drawn window trails the target. A fifth of a percent of the window
                    // is less than a pixel of the thumbnail.
                    double tolerance = Math.Max(Math.Abs(cam.GetZoom()) * 0.002, 1e-15);
                    return Math.Abs(cam.GetDisplayedZoom() - cam.GetZoom()) <= tolerance
                        && Math.Abs(cam.GetDisplayedPositionX() - cam.GetPositionX()) <= tolerance
                        && Math.Abs(cam.GetDisplayedPositionY() - cam.GetPositionY()) <= tolerance;
                }
                case YafePage.Gpu3D:
                    return Texture3D() != null;
                default:
                    return false;
            }
        }

        // Picture of a view of the open page (size x size pixels), or null when the page has no such view.
        // The caller owns the texture and destroys it.
        public static Texture2D Capture(YafePage page, bool juliaView, int size) {
            size = Mathf.Clamp(size, 16, BookmarkStore.MaxThumbPixels);
            var active = RenderTexture.active;
            try {
                switch (page) {
                    case YafePage.Cpu2D: {
                        var f = CpuView(juliaView);
                        if (f == null || f.rp == null || f.rp.tex2D == null) return null;
                        return FromTexture(f.rp.tex2D, size, new Rect(0f, 0f, 1f, 1f));
                    }
                    case YafePage.Gpu2D: {
                        var f = GpuView(juliaView);
                        return f != null ? FromSettings(f.Settings, size) : null;
                    }
                    case YafePage.Gpu3D: {
                        var tex = Texture3D();
                        if (tex == null || tex.width < 1 || tex.height < 1) return null;
                        float w = tex.width, h = tex.height;
                        Rect square = w >= h
                            ? new Rect((1f - h / w) * 0.5f, 0f, h / w, 1f)
                            : new Rect(0f, (1f - w / h) * 0.5f, 1f, w / h);
                        return FromTexture(tex, size, square);
                    }
                    default:
                        return null;
                }
            } catch (Exception e) {
                Debug.LogWarning("[Bookmarks] no thumbnail: " + e.Message);
                return null;
            } finally {
                RenderTexture.active = active;
            }
        }

        // JPG as base64 for Bookmark.thumb, or "" when the picture cannot be stored.
        public static string Encode(Texture2D picture) {
            if (picture == null) return "";
            foreach (int quality in new[] { JpgQuality, 60, 40 }) {
                byte[] jpg = picture.EncodeToJPG(quality);
                if (jpg == null) return "";
                string text = Convert.ToBase64String(jpg);
                if (text.Length <= BookmarkStore.MaxThumbChars) return text;
            }
            return "";
        }

        public static Texture2D Decode(string base64) {
            if (string.IsNullOrEmpty(base64) || base64.Length > BookmarkStore.MaxThumbChars) return null;
            byte[] bytes;
            try { bytes = Convert.FromBase64String(base64); } catch (FormatException) { return null; }
            return Decode(bytes);
        }

        // A texture from a small JPG or PNG file, or null. The caller owns the texture and destroys it.
        public static Texture2D Decode(byte[] bytes) {
            if (!BookmarkStore.IsSmallImage(bytes)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            tex.name = "YAFE bookmark thumbnail";
            tex.wrapMode = TextureWrapMode.Clamp;
            if (!tex.LoadImage(bytes, true)) {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            return tex;
        }

        // ---- sources ----

        static FractalCPU CpuView(bool juliaView) {
            return juliaView ? (FractalCPU)UnityEngine.Object.FindFirstObjectByType<JuliaCPU>()
                             : UnityEngine.Object.FindFirstObjectByType<MandelbrotCPU>();
        }

        static FractalGPU GpuView(bool juliaView) {
            return juliaView ? (FractalGPU)UnityEngine.Object.FindFirstObjectByType<JuliaGPU>()
                             : UnityEngine.Object.FindFirstObjectByType<MandelbrotGPU>();
        }

        // The camera picture of the 3D page (the RawImage with the tag "Mandelbulb").
        static Texture Texture3D() {
            GameObject go = null;
            try { go = GameObject.FindGameObjectWithTag("Mandelbulb"); } catch (UnityException) { go = null; }
            var image = go != null ? go.GetComponent<RawImage>() : null;
            return image != null ? image.texture : null;
        }

        // ---- drawing ----

        // The part 'uv' of a texture (0..1, origin bottom left).
        static Texture2D FromTexture(Texture source, int size, Rect uv) {
            var big = Temporary(size * 2);
            Graphics.Blit(source, big, new Vector2(uv.width, uv.height), new Vector2(uv.x, uv.y));
            return Shrink(big, size);
        }

        // A 2D fractal shader draws its window from the texture coordinates, so one blit gives the view.
        // The material is a new one with the settings of the view. A copy of the material on the screen is
        // not used: in the tests such a copy drew a black picture (the shaders declare only their textures
        // as properties; FractalShaderSetup.Apply sets all other values).
        static Texture2D FromSettings(Fractal2DSettings settings, int size) {
            var material = settings != null ? FractalShaderSetup.CreateMaterial(settings) : null;
            if (material == null) return null;
            try {
                // A square picture of the square window. (The perturbation path does not read _Aspect: its
                // extents are in _PerturbView, from settings.aspect, which is 1 on the page.)
                material.SetFloat("_Aspect", 1f);
                var big = Temporary(size * 2);
                Graphics.Blit(null, big, material);
                return Shrink(big, size);
            } finally {
                UnityEngine.Object.Destroy(material);
            }
        }

        static RenderTexture Temporary(int size) {
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            return rt;
        }

        // Halves the picture (each pixel is the mean of four) and reads it back. Releases 'big'.
        static Texture2D Shrink(RenderTexture big, int size) {
            var small = Temporary(size);
            Graphics.Blit(big, small);
            RenderTexture.active = small;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
            tex.name = "YAFE bookmark thumbnail";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
            tex.Apply(false, false);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(small);
            RenderTexture.ReleaseTemporary(big);
            return tex;
        }
    }
}
