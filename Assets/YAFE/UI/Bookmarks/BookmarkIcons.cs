using System;
using UnityEngine;

namespace YAFE.UI {

    // White icons for the bookmark list, drawn at runtime (no image assets), like ProceduralIcons.
    public static class BookmarkIcons {
        const int N = 96;

        static Sprite close, pencil, trash, picture;

        public static Sprite Close() {
            if (close == null) {
                close = Make("yafe-icon-close", (x, y) => {
                    float u = Mathf.Abs(x - 0.5f), v = Mathf.Abs(y - 0.5f);
                    if (u > 0.27f || v > 0.27f) return 0f;
                    return Mathf.Abs(u - v) < 0.06f ? 1f : 0f;
                });
            }
            return close;
        }

        // A pencil along the diagonal, its tip at the bottom left.
        public static Sprite Pencil() {
            if (pencil == null) {
                pencil = Make("yafe-icon-rename", (x, y) => {
                    const float r = 0.7071068f;
                    float u = ((x - 0.5f) + (y - 0.5f)) * r; // along the pencil
                    float v = ((x - 0.5f) - (y - 0.5f)) * r; // across it
                    const float half = 0.085f;
                    if (u >= -0.22f && u <= 0.36f) {
                        if (u > 0.20f && u < 0.245f) return 0f; // ring between the body and the end
                        return Mathf.Abs(v) < half ? 1f : 0f;
                    }
                    if (u >= -0.37f && u < -0.22f) return Mathf.Abs(v) < half * (u + 0.37f) / 0.15f ? 1f : 0f;
                    return 0f;
                });
            }
            return pencil;
        }

        // A waste bin: lid with a handle, body with two slots.
        public static Sprite Trash() {
            if (trash == null) {
                trash = Make("yafe-icon-delete", (x, y) => {
                    bool lid = x > 0.22f && x < 0.78f && y > 0.70f && y < 0.77f;
                    bool handle = x > 0.41f && x < 0.59f && y >= 0.77f && y < 0.84f && !(x > 0.46f && x < 0.54f && y < 0.80f);
                    // The body is a little narrower at the bottom.
                    float inset = 0.30f + (0.66f - y) * 0.06f;
                    bool body = y > 0.18f && y < 0.66f && x > inset && x < 1f - inset;
                    bool slot = y > 0.27f && y < 0.58f && (Mathf.Abs(x - 0.42f) < 0.025f || Mathf.Abs(x - 0.58f) < 0.025f);
                    return lid || handle || (body && !slot) ? 1f : 0f;
                });
            }
            return trash;
        }

        // Placeholder for a bookmark without a thumbnail: a frame with a hill and a sun.
        public static Sprite Picture() {
            if (picture == null) {
                picture = Make("yafe-icon-picture", (x, y) => {
                    bool inside = x > 0.16f && x < 0.84f && y > 0.22f && y < 0.78f;
                    bool frame = inside && !(x > 0.21f && x < 0.79f && y > 0.27f && y < 0.73f);
                    if (frame) return 1f;
                    if (!inside) return 0f;
                    bool hill = y < 0.27f + 0.30f - Mathf.Abs(x - 0.42f) * 1.1f || y < 0.27f + 0.20f - Mathf.Abs(x - 0.64f) * 1.1f;
                    bool sun = Vector2.Distance(new Vector2(x, y), new Vector2(0.67f, 0.62f)) < 0.055f;
                    return hill || sun ? 1f : 0f;
                });
            }
            return picture;
        }

        static Sprite Make(string name, Func<float, float, float> f) {
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            tex.name = name;
            tex.wrapMode = TextureWrapMode.Clamp;
            var px = new Color32[N * N];
            const int ss = 3; // supersampling for smooth edges
            for (int j = 0; j < N; j++) {
                for (int i = 0; i < N; i++) {
                    float acc = 0f;
                    for (int sy = 0; sy < ss; sy++)
                        for (int sx = 0; sx < ss; sx++)
                            acc += f((i + (sx + 0.5f) / ss) / N, (j + (sy + 0.5f) / ss) / N);
                    px[j * N + i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * acc / (ss * ss)));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var s = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            s.name = name;
            return s;
        }
    }
}
