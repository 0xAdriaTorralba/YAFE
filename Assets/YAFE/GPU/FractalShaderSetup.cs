using System;
using System.Collections.Generic;
using UnityEngine;
using YAFE.Numerics;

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

        /// Origin of the view coordinates, with many digits (deep zoom): the view centre is origin - pan.
        /// Null is 0, so a view without an origin is the view of before. The perturbation path uses all the
        /// digits; the other paths use the centre rounded to a double (CentreX, CentreY).
        [NonSerialized] public DeepNumber originX, originY;

        /// A point given in view coordinates (as -pan is: an offset from the origin) as a double of the plane:
        /// origin + v, rounded one time. Without an origin it is v.
        public double PlaneX(double viewX) { return Plane(originX, viewX); }
        public double PlaneY(double viewY) { return Plane(originY, viewY); }

        static double Plane(DeepNumber origin, double v) {
            if (ReferenceEquals(origin, null)) return v;
            // The numbers hold |v| < 2^32. A larger value, or one that is not a number, has no use for the
            // digits of the origin (and the sum with many digits would be an error).
            if (!(Math.Abs(v) < 1e9)) return origin.ToDouble() + v;
            return origin.Add(v).ToDouble();
        }

        /// The view centre as a double: origin - pan. Without an origin it is -pan.
        /// The page draws its view each frame, so the value of the last (origin, pan) is kept: a view that does
        /// not move makes no arithmetic with many digits and no new objects.
        public double CentreX { get { return Centre(originX, panX, ref centreOriginX, ref centrePanX, ref centreX); } }
        public double CentreY { get { return Centre(originY, panY, ref centreOriginY, ref centrePanY, ref centreY); } }

        [NonSerialized] DeepNumber centreOriginX, centreOriginY;
        [NonSerialized] double centrePanX = double.NaN, centrePanY = double.NaN, centreX, centreY;

        static double Centre(DeepNumber origin, double pan, ref DeepNumber lastOrigin, ref double lastPan, ref double last) {
            if (ReferenceEquals(origin, null)) return Plane(null, -pan);
            // The numbers do not change, so the same object is the same origin. A pan that is not a number is
            // never equal to the last one: it is calculated each time.
            if (!ReferenceEquals(origin, lastOrigin) || pan != lastPan) {
                last = Plane(origin, -pan);
                lastOrigin = origin;
                lastPan = pan;
            }
            return last;
        }

        /// True when these settings and the other ones give the same picture: each value is equal. The view
        /// cache (ViewCache) draws a view again only when this is false. A new field must be in this
        /// comparison (a test changes each public field and expects false).
        /// The palette texture and the shader time are not settings: the view cache looks at them itself.
        public bool SameImage(Fractal2DSettings o) {
            if (o == null) return false;
            return family == o.family && julia == o.julia && henriksen == o.henriksen && degree == o.degree
                && colorMode == o.colorMode && deepZoom == o.deepZoom
                && zoom == o.zoom && panX == o.panX && panY == o.panY
                && SameNumber(originX, o.originX) && SameNumber(originY, o.originY)
                && seedX == o.seedX && seedY == o.seedY
                && iterations == o.iterations && threshold == o.threshold && detail == o.detail && aspect == o.aspect
                && paletteOffset == o.paletteOffset && paletteScale == o.paletteScale && cycleSpeed == o.cycleSpeed
                && inside == o.inside && insideColor.Equals(o.insideColor)
                && trapPoint.Equals(o.trapPoint) && trapAngleDegrees == o.trapAngleDegrees && trapScale == o.trapScale
                && phoenixP.Equals(o.phoenixP);
        }

        // The numbers do not change, so the same object is the same number.
        static bool SameNumber(DeepNumber a, DeepNumber b) {
            if (ReferenceEquals(a, b)) return true;
            return !ReferenceEquals(a, null) && !ReferenceEquals(b, null) && a.Equals(b);
        }

        // The reference orbit of the perturbation path. This object owns it: see ReleaseOrbit.
        [NonSerialized] internal ReferenceOrbit orbit;

        /// The reference orbit that the last FractalShaderSetup.Apply used for this view, or null.
        public ReferenceOrbit Orbit { get { return orbit; } }

        /// A copy with the same values. The copy has no reference orbit: it gets its own when it is drawn.
        public Fractal2DSettings Clone() {
            var copy = (Fractal2DSettings)MemberwiseClone();
            copy.orbit = null;
            return copy;
        }

        /// Destroys the texture of the reference orbit. The owner of the settings calls this when the view goes
        /// away (FractalGPU.OnDestroy, the end of an export). It does nothing for a view without an orbit.
        public void ReleaseOrbit() {
            if (orbit != null) {
                orbit.Release();
                orbit = null;
            }
        }
    }

    /// Maps Fractal2DSettings to shader, keywords and uniforms. Pure functions plus Apply().
    public static class FractalShaderSetup {

        /// Smooth and orbit-trap colouring need a large escape radius to be accurate.
        public const float SmoothBailout = 32f;

        /// Below this view size the perturbation path draws the Mandelbrot set and its Julia sets
        /// (docs/deep-zoom/DESIGN.md, sections 7 and 15). Double-single shows large pixels below about 1e-11.
        public const double PerturbationThreshold = 1e-9;

        /// The view centre must be inside this range for the perturbation path (the numbers hold |v| < 2^32).
        /// The seed of a Julia set has the same limit.
        const double PerturbationMaxCentre = 1e9;

        /// Each part of the centre of a Julia view must be below this for the perturbation path. The loop needs
        /// the second value of the orbit of the reference point, and an orbit that starts with a part of 256
        /// or more (DeepOrbit.EndRadius) has only its first value. The reference point can be 2 view sizes
        /// from the centre.
        public const double PerturbationMaxJuliaCentre = 128.0;

        /// Unit U of the deltas of a Julia view, for all view sizes: 2^-83, the unit of the Mandelbrot plane at
        /// its smallest view (docs/deep-zoom/DESIGN.md, section 15).
        public static readonly double JuliaPerturbationUnit = PowerOfTwo(-83);

        /// The smallest view size of a view that the perturbation path draws (docs/deep-zoom/DESIGN.md, section 5),
        /// and of every other view (the limit of double-single).
        public const double MinPerturbationSize = 1e-32;
        public const double MinDoubleSingleSize = 1e-13;

        /// The deep path of the Mandelbrot plane skips the first iterations with a series (docs/deep-zoom/DESIGN.md,
        /// section 16). False gives the loop from iteration 0, for comparisons.
        public static bool SkipIterations = true;

        static readonly Vector4[] seriesTerms = new Vector4[OrbitSeries.Terms];

        static int perturbationSupport;     // 0 = not asked yet, 1 = yes, -1 = no

        /// True when the device can sample a float texture: the reference orbit is one.
        public static bool PerturbationSupported {
            get {
                if (perturbationSupport == 0) {
                    perturbationSupport = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat) ? 1 : -1;
                }
                return perturbationSupport > 0;
            }
        }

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

        /// True when the perturbation path draws this view: the Mandelbrot set or one of its Julia sets (family
        /// Polynomial, degree 2, escape algorithm) at a view size below PerturbationThreshold, with deep zoom
        /// not Off. UsesDeepZoom is also true for such a view (a deep path is active).
        public static bool UsesPerturbation(Fractal2DSettings s) {
            double size = Math.Abs(s.zoom);
            if (!(size < PerturbationThreshold) || size == 0.0) return false;
            if (!(Math.Abs(s.panX) < PerturbationMaxCentre) || !(Math.Abs(s.panY) < PerturbationMaxCentre)) return false;
            if (s.julia) {
                if (!(Math.Abs(s.seedX) < PerturbationMaxCentre) || !(Math.Abs(s.seedY) < PerturbationMaxCentre)) return false;
                if (!(Math.Abs(s.CentreX) < PerturbationMaxJuliaCentre) || !(Math.Abs(s.CentreY) < PerturbationMaxJuliaCentre)) return false;
            }
            return PerturbationAvailable(s);
        }

        /// True when the perturbation path draws this fractal at a small view size: all the conditions of
        /// UsesPerturbation but the size and the centre of the view (and the seed of a Julia set).
        public static bool PerturbationAvailable(Fractal2DSettings s) {
            if (s.deepZoom == DeepZoomMode.Off) return false;
            var fam = FractalCatalog.FindFamily(s.family);
            if (fam.Formula != Formula2D.Polynomial || UsesHenriksen(s) || EffectiveDegree(s) != 2) return false;
            return PerturbationSupported;
        }

        /// The smallest view size that the page allows for this fractal.
        public static double MinViewSize(Fractal2DSettings s) {
            return PerturbationAvailable(s) ? MinPerturbationSize : MinDoubleSingleSize;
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

        /// The palette cycling changes the picture. The old colormaps do not use the palette (yafe_shade), but the
        /// Newton shader gives them its cosine palette, which moves.
        public static bool ColoursMove(Fractal2DSettings s) {
            return s.cycleSpeed != 0f && (!FractalCatalog.FindColorMode(s.colorMode).IsLegacy
                || FractalCatalog.FindFamily(s.family).Formula == Formula2D.Newton);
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
                    if (UsesPerturbation(s)) keywords.Add("_PERTURB");
                    else if (UsesDeepZoom(s)) keywords.Add("_DEEP_ZOOM");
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

        /// The palette of the colour mode of these settings: Apply gives its values and its texture to the
        /// material. A custom palette with new colours has a new definition (FractalCatalog.SetCustomPalettes).
        public static PaletteDefinition Palette(Fractal2DSettings s) {
            return FractalCatalog.FindPalette(FractalCatalog.FindColorMode(s.colorMode).PaletteName);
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
            // The view centre is origin - pan (without an origin: -pan). The float path gets it as a float, the
            // double-single path as double-single pairs.
            double centreX = s.CentreX, centreY = s.CentreY;
            m.SetVector("_Pan", new Vector4((float)(-centreX), (float)(-centreY), 0f, 0f));
            m.SetVector("_CenterDS", DoubleSingle.SplitPair(centreX, centreY));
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

            if (UsesPerturbation(s)) ApplyPerturbation(m, s, -s.panX, -s.panY, s.zoom, s.zoom * s.aspect, s.zoom, s.zoom * s.aspect);
        }

        /// Unit U of the deltas of the perturbation path for a view of the Mandelbrot plane of this size:
        /// 2^(floor(log2(size)) + 24), not below 2^-100 (docs/deep-zoom/DESIGN.md, section 5). An exact power of two.
        public static double PerturbationUnit(double size) {
            long bits = BitConverter.DoubleToInt64Bits(Math.Abs(size));
            int exponent = (int)((bits >> 52) & 0x7FF) - 1023;      // floor(log2(size)) of a normal double
            return PowerOfTwo(Math.Max(-100, Math.Min(0, exponent + 24)));
        }

        /// Unit U of the deltas for a view of these settings: that of the Mandelbrot plane, or JuliaPerturbationUnit.
        public static double PerturbationUnit(Fractal2DSettings s) {
            return s.julia ? JuliaPerturbationUnit : PerturbationUnit(Math.Abs(s.zoom));
        }

        // 2^exponent as a double (a normal one: exponent from -1022 to 1023).
        static double PowerOfTwo(int exponent) {
            return BitConverter.Int64BitsToDouble((long)(exponent + 1023) << 52);
        }

        /// Writes the uniforms of the perturbation path for a part of the view of s: its centre (in view
        /// coordinates, as -pan is) and its extents. Apply calls it for the whole view; the tiled export calls it
        /// for each tile. Calculates the reference orbit of s again when it does not cover the centre of the image.
        /// imageX, imageY: the extents of the whole image, whose centre is that of s. The tiles of an image have one
        /// reference orbit and one series, so they skip the same iterations. The escape radius and the iteration
        /// limit are those that the material has (Apply writes them before, and a video keeps its first ones).
        /// pixelsX, pixelsY: the size of the render target that this part fills, when it is known. The shader
        /// then calculates each pixel from its index, with the precision of a double. With 0 it uses the
        /// texture coordinate, which is a float (its last bit is 6e-8 of the view; the GPU interpolates it):
        /// a pixel can be about 1e-6 of the view away from its exact place.
        public static void ApplyPerturbation(Material m, Fractal2DSettings s, double centreX, double centreY,
                                             double extentX, double extentY, double imageX, double imageY,
                                             int pixelsX = 0, int pixelsY = 0) {
            if (m == null) return;
            double size = Math.Abs(s.zoom);
            int iterations = Mathf.Max(1, s.iterations);
            if (s.orbit == null) s.orbit = new ReferenceOrbit();
            s.orbit.Prepare(s.originX, s.originY, -s.panX, -s.panY, size, iterations, s.julia, s.seedX, s.seedY,
                            out double offsetX, out double offsetY);

            double unit = PerturbationUnit(s);
            ApplySeries(m, s, Math.Abs(offsetX) + 0.5 * Math.Abs(imageX), Math.Abs(offsetY) + 0.5 * Math.Abs(imageY), unit);
            if (centreX != -s.panX || centreY != -s.panY) {
                s.orbit.Offset(s.originX, s.originY, centreX, centreY, out offsetX, out offsetY);
            }
            m.SetTexture("_RefTex", s.orbit.Texture);
            m.SetVector("_RefInfo", new Vector4(1f / ReferenceOrbit.RowWidth, 1f / s.orbit.Rows, s.orbit.Count, 0f));
            m.SetVector("_RefStart", new Vector4(s.orbit.Start, s.orbit.Last, 0f, 0f));
            bool grid = pixelsX > 0 && pixelsY > 0;
            double stepX = grid ? extentX / unit / pixelsX : 0.0, stepY = grid ? extentY / unit / pixelsY : 0.0;
            offsetX /= unit;
            offsetY /= unit;
            m.SetVector("_PerturbView", new Vector4((float)(extentX / unit), (float)(extentY / unit), High(offsetX), High(offsetY)));
            m.SetVector("_PerturbGrid", new Vector4(grid ? pixelsX : 0f, grid ? pixelsY : 0f, Low(offsetX), Low(offsetY)));
            m.SetVector("_PerturbStep", new Vector4(High(stepX), High(stepY), Low(stepX), Low(stepY)));
            m.SetVector("_PerturbUnit", new Vector4((float)unit, (float)(1.0 / unit), 0f, 0f));
            m.SetFloat("_DSOne", 1f);
        }

        // Writes the uniforms of the skip of iterations, always: a material that drew another view before has the values
        // of that view. farX, farY: the largest distances of the image from the reference point.
        static void ApplySeries(Material m, Fractal2DSettings s, double farX, double farY, double unit) {
            // The orbit traps need the distance at each iteration, also at the skipped ones.
            OrbitSeries series = null;
            if (SkipIterations && !s.julia && !UsesOrbitTrap(s)) {
                series = s.orbit.Series(Math.Sqrt(farX * farX + farY * farY), Math.Sqrt(m.GetFloat("_BailoutSq")),
                                        (int)(m.GetFloat("_Iterations") + 0.5f));
            }
            if (series == null || series.Skip < 1) {
                m.SetVector("_SeriesInfo", Vector4.zero);
                return;
            }
            // The shader calculates with x = dc / P, where P is a power of two and not smaller than the radius: the
            // division is exact. So the term k gets the factor (P / radius)^k, and the sum is in units of U.
            int exponent = (int)((BitConverter.DoubleToInt64Bits(series.Radius) >> 52) & 0x7FF) - 1023 + 1;
            double p = PowerOfTwo(exponent), ratio = p / series.Radius, factor = 1.0 / unit;
            for (int k = 1; k <= OrbitSeries.Terms; k++) {
                factor *= ratio;
                double re = series.Re(k) * factor, im = series.Im(k) * factor;
                seriesTerms[k - 1] = new Vector4(High(re), High(im), Low(re), Low(im));
            }
            m.SetVectorArray("_SeriesTerms", seriesTerms);
            m.SetVector("_SeriesInfo", new Vector4(series.Skip, (float)(unit / p), (float)(1.0 / (ratio * ratio)), 0f));
        }

        // A double as two floats: the nearest float, and the rest.
        static float High(double v) { return (float)v; }
        static float Low(double v) { return (float)(v - (float)v); }
    }
}
