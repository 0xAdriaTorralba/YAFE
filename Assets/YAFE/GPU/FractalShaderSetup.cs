using System;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.GPU {

    /// Complete state of one 2D GPU fractal view. FractalGPU keeps one; the editor
    /// verification and benchmark scripts build their own.
    [Serializable]
    public class Fractal2DSettings {
        public string family = "Polynomial";
        public bool julia;
        public bool henriksen;
        public int degree = 2;
        public string colorMode = "Colormap 1 (Sin)";
        public DeepZoomMode deepZoom = DeepZoomMode.Auto;
        public double zoom = 2.0;
        public double panX, panY;
        public float seedX, seedY;
        public int iterations = 100;
        public int threshold = 2;
        public int detail = 5000;
        public float aspect = 1f;
        public float paletteOffset;
        public float paletteScale = 0.03f;
        public float cycleSpeed;
        public InsideMode inside = InsideMode.Black;
        public Color insideColor = new Color(0.04f, 0.04f, 0.08f, 1f);
        public Vector2 trapPoint = Vector2.zero;
        public float trapAngleDegrees;
        public float trapScale = 1.5f;
        public Vector2 phoenixP = new Vector2(-0.5f, 0f);

        public Fractal2DSettings Clone() {
            return (Fractal2DSettings)MemberwiseClone();
        }
    }

    /// Maps Fractal2DSettings to shader, keywords and uniforms. Pure functions plus Apply().
    public static class FractalShaderSetup {

        /// Smooth and orbit-trap colouring need a large escape radius to be accurate.
        public const float SmoothBailout = 32f;
        public const float HenriksenEscape = 500f;

        static readonly Dictionary<string, Shader> shaderCache = new Dictionary<string, Shader>();
        static readonly HashSet<string> reportedMissing = new HashSet<string>();

        public static int EffectiveDegree(Fractal2DSettings s) {
            var fam = FractalCatalog.FindFamily(s.family);
            return Mathf.Clamp(s.degree, fam.MinDegree, fam.MaxDegree);
        }

        public static bool UsesHenriksen(Fractal2DSettings s) {
            return s.henriksen && FractalCatalog.FindFamily(s.family).SupportsHenriksen;
        }

        public static bool UsesDeepZoom(Fractal2DSettings s) {
            var fam = FractalCatalog.FindFamily(s.family);
            if (!fam.SupportsDeepZoom || UsesHenriksen(s) || EffectiveDegree(s) != 2) return false;
            switch (s.deepZoom) {
                case DeepZoomMode.On: return true;
                case DeepZoomMode.Off: return false;
                default: return Math.Abs(s.zoom) < FractalCatalog.DeepZoomThreshold;
            }
        }

        /// Orbit-trap colouring only where the shader computes a trap: not for Henriksen
        /// (no orbit, trap would be 0 and the exterior flat) nor for families without trap support.
        public static bool UsesOrbitTrap(Fractal2DSettings s) {
            return FractalCatalog.FindColorMode(s.colorMode).NeedsOrbitTrap
                && FractalCatalog.FindFamily(s.family).SupportsOrbitTrap
                && !UsesHenriksen(s);
        }

        /// Colouring the shader really uses: trap modes fall back to the smooth texture palette
        /// (same palette) when UsesOrbitTrap is false.
        public static ColorModeKind EffectiveColorKind(Fractal2DSettings s) {
            var mode = FractalCatalog.FindColorMode(s.colorMode);
            if (mode.NeedsOrbitTrap && !UsesOrbitTrap(s)) return ColorModeKind.SmoothTexture;
            return mode.Kind;
        }

        /// Imaginary part of the drawn c (or z) for a view-space y. Burning Ship is drawn flipped.
        public static double ImaginaryFromView(Fractal2DSettings s, double viewY) {
            return FractalCatalog.FindFamily(s.family).FlipsImaginaryAxis && !UsesHenriksen(s) ? -viewY : viewY;
        }

        public static string ShaderName(Fractal2DSettings s) {
            if (UsesHenriksen(s)) return FractalCatalog.ShaderHenriksen;
            return FractalCatalog.FindFamily(s.family).ShaderName;
        }

        /// The exact keyword set the material must have (all others off).
        public static List<string> Keywords(Fractal2DSettings s) {
            var fam = FractalCatalog.FindFamily(s.family);
            var keywords = new List<string>();
            if (s.julia) keywords.Add("_JULIA");
            if (UsesHenriksen(s)) return keywords;
            switch (fam.Formula) {
                case Formula2D.Newton:
                    break;
                case Formula2D.Phoenix:
                    if (UsesOrbitTrap(s)) keywords.Add("_ORBIT_TRAP");
                    break;
                default:
                    keywords.Add(fam.FormulaKeyword);
                    if (UsesDeepZoom(s)) keywords.Add("_DEEP_ZOOM");
                    else if (EffectiveDegree(s) != 2) keywords.Add("_GENERAL_DEGREE");
                    if (UsesOrbitTrap(s)) keywords.Add("_ORBIT_TRAP");
                    break;
            }
            return keywords;
        }

        public static float BailoutSquared(Fractal2DSettings s) {
            var mode = FractalCatalog.FindColorMode(s.colorMode);
            float r = Mathf.Max(2f, s.threshold);
            if (!mode.IsLegacy) r = Mathf.Max(r, SmoothBailout);
            return r * r;
        }

        /// Henriksen tolerance: view size / detail (same rule as the CPU version).
        public static float HenriksenTolerance(Fractal2DSettings s) {
            return (float)(Math.Abs(s.zoom) / Math.Max(1, s.detail));
        }

        public static Shader FindShader(string name) {
            Shader shader;
            if (shaderCache.TryGetValue(name, out shader) && shader != null) return shader;
            shader = Shader.Find(name);
            if (shader != null) {
                shaderCache[name] = shader;
            } else if (reportedMissing.Add(name)) {
                Debug.LogError("YAFE: shader '" + name + "' not found. It must be in Graphics Settings > Always Included Shaders.");
            }
            return shader;
        }

        public static Material CreateMaterial(Fractal2DSettings s) {
            var shader = FindShader(ShaderName(s));
            if (shader == null) return null;
            var m = new Material(shader);
            m.name = "YAFE 2D (" + s.family + (s.julia ? " Julia" : "") + ")";
            m.hideFlags = HideFlags.DontSave;
            Apply(m, s);
            return m;
        }

        /// Writes shader, keywords and every uniform the 2D shaders read.
        public static void Apply(Material m, Fractal2DSettings s) {
            if (m == null) return;
            var shader = FindShader(ShaderName(s));
            if (shader != null && m.shader != shader) m.shader = shader;

            m.shaderKeywords = Keywords(s).ToArray();

            var mode = FractalCatalog.FindColorMode(s.colorMode);
            var palette = FractalCatalog.FindPalette(mode.PaletteName);
            int degree = EffectiveDegree(s);
            float zoom = (float)s.zoom;

            m.SetVector("_Zoom", new Vector4(zoom, zoom, 0f, 0f));
            m.SetVector("_Pan", new Vector4((float)s.panX, (float)s.panY, 0f, 0f));
            // The view centre is -pan; split it into double-single pairs for the deep zoom path.
            m.SetVector("_CenterDS", DoubleSingle.SplitPair(-s.panX, -s.panY));
            m.SetFloat("_DSOne", 1f);
            m.SetFloat("_Aspect", s.aspect);
            m.SetFloat("_Iterations", Mathf.Max(1, s.iterations));
            m.SetFloat("_BailoutSq", BailoutSquared(s));
            m.SetFloat("_Degree", degree);
            m.SetFloat("_LogDegree", Mathf.Log(Mathf.Max(2, degree)));
            m.SetVector("_Seed", new Vector4(s.seedX, s.seedY, 0f, 0f));
            m.SetFloat("_HenriksenTol", HenriksenTolerance(s));
            m.SetVector("_PhoenixP", new Vector4(s.phoenixP.x, s.phoenixP.y, 0f, 0f));

            m.SetFloat("_ColorMode", (float)EffectiveColorKind(s));
            m.SetFloat("_PaletteOffset", s.paletteOffset);
            m.SetFloat("_PaletteScale", s.paletteScale);
            m.SetFloat("_CycleSpeed", s.cycleSpeed);
            m.SetVector("_CosA", palette.CosA);
            m.SetVector("_CosB", palette.CosB);
            m.SetVector("_CosC", palette.CosC);
            m.SetVector("_CosD", palette.CosD);
            m.SetTexture("_PaletteTex", PaletteLibrary.GetTexture(palette));
            m.SetFloat("_InsideMode", (float)s.inside);
            m.SetColor("_InsideColor", s.insideColor);
            m.SetVector("_TrapParams", new Vector4(s.trapPoint.x, s.trapPoint.y, s.trapAngleDegrees * Mathf.Deg2Rad, s.trapScale));
        }
    }
}
