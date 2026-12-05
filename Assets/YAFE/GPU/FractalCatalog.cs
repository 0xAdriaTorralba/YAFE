using System;
using System.Collections.Generic;
using UnityEngine;

namespace YAFE.GPU {

    public enum Formula2D {
        Polynomial,
        BurningShip,
        Tricorn,
        Celtic,
        Phoenix,
        Newton
    }

    public enum ColorModeKind {
        LegacySin = 0,
        LegacyCos = 1,
        LegacyTan = 2,
        SmoothCosine = 3,
        SmoothTexture = 4,
        OrbitTrapPoint = 5,
        OrbitTrapLine = 6
    }

    public enum DeepZoomMode {
        Auto,
        On,
        Off
    }

    public enum InsideMode {
        Black = 0,
        SolidColor = 1,
        Orbit = 2
    }

    /// One colour palette: iq cosine coefficients and gradient keys for the texture version.
    public sealed class PaletteDefinition {
        public string Name;
        public Vector4 CosA, CosB, CosC, CosD;
        public Color[] GradientColors;
        public float[] GradientPositions;
    }

    /// One 2D GPU fractal family. The left panel shows its parameter plane, the right one its Julia version.
    public sealed class Family2D {
        public string DisplayName;
        public Formula2D Formula;
        public string ShaderName;
        public string FormulaKeyword;      // only for YAFE/Escape2D
        public int MinDegree = 2;
        public int MaxDegree = 2;
        public int DefaultDegree = 2;
        public bool SupportsDeepZoom;
        public bool SupportsHenriksen;
        public bool SupportsOrbitTrap = true;
        public Vector2 DefaultJuliaSeed;
        public string Description;
        /// Burning Ship is drawn with the imaginary axis pointing down (ship upright); the
        /// coordinate read-out must flip it back to report the c that is drawn.
        public bool FlipsImaginaryAxis {
            get { return Formula == Formula2D.BurningShip; }
        }
    }

    public sealed class ColorMode2D {
        public string DisplayName;
        public ColorModeKind Kind;
        public string PaletteName;
        public bool NeedsOrbitTrap {
            get { return Kind == ColorModeKind.OrbitTrapPoint || Kind == ColorModeKind.OrbitTrapLine; }
        }
        public bool IsLegacy {
            get { return Kind <= ColorModeKind.LegacyTan; }
        }
    }

    /// One 3D raymarched fractal. Type index = position in FractalCatalog.Fractals3D (RaymarchController.type = index + 1).
    public sealed class Fractal3DDefinition {
        public string DisplayName;
        public string Keyword;
        public bool UsesIfsSlider;          // iterations come from the "IFS" slider
        public bool UsesPower;              // "Degree" slider drives the power
        public int DefaultIterations;
        public int DefaultPower = 8;
        public float BoundRadius;
        public string Description;

        /// Bounding sphere radius for a power. Low-power Mandelbulbs reach radius 2
        /// (power 2 extends like the Mandelbrot set to -2), so BoundRadius would clip them.
        public float BoundFor(int power) {
            return UsesPower && power < 4 ? Mathf.Max(BoundRadius, 2f) : BoundRadius;
        }
    }

    /// A GPU option. Options without a scene control are reachable through Shortcut.
    public sealed class GpuOption {
        public string Name;
        public string Label;
        public float Min, Max, Default;
        public bool IsInteger;
        public string Shortcut;
        public string Scope;                // "2D" or "3D"
    }

    /// Single registry of the GPU fractals, colour modes, palettes and options.
    /// FractalParametersListenerGPU and Fractal3D fill the scene dropdowns from it at runtime.
    public static class FractalCatalog {

        public const string AlgorithmEscape = "Escape Algorithm";
        public const string AlgorithmHenriksen = "Henriksen Algorithm";

        public const string ShaderEscape = "YAFE/Escape2D";
        public const string ShaderPhoenix = "YAFE/Phoenix2D";
        public const string ShaderNewton = "YAFE/Newton2D";
        public const string ShaderHenriksen = "YAFE/Henriksen2D";
        public const string Shader3D = "Fractals/3DScene";

        /// Below this view size the float path loses pixel precision; Auto mode switches to double-single.
        public const double DeepZoomThreshold = 1e-3;

        public static readonly string[] Algorithms = { AlgorithmEscape, AlgorithmHenriksen };

        public static readonly PaletteDefinition[] Palettes = {
            new PaletteDefinition {
                Name = "Rainbow",
                CosA = new Vector4(0.5f, 0.5f, 0.5f), CosB = new Vector4(0.5f, 0.5f, 0.5f),
                CosC = new Vector4(1.0f, 1.0f, 1.0f), CosD = new Vector4(0.0f, 0.33f, 0.67f),
                GradientColors = new[] { Color.red, Color.yellow, Color.green, Color.cyan, Color.blue, Color.magenta, Color.red },
                GradientPositions = new[] { 0f, 1f / 6f, 2f / 6f, 3f / 6f, 4f / 6f, 5f / 6f, 1f }
            },
            new PaletteDefinition {
                Name = "Fire",
                CosA = new Vector4(0.5f, 0.5f, 0.5f), CosB = new Vector4(0.5f, 0.5f, 0.5f),
                CosC = new Vector4(1.0f, 1.0f, 0.5f), CosD = new Vector4(0.8f, 0.9f, 0.3f),
                GradientColors = new[] { new Color(0.05f, 0f, 0f), new Color(0.7f, 0.05f, 0f), new Color(1f, 0.55f, 0f), new Color(1f, 1f, 0.6f), new Color(0.05f, 0f, 0f) },
                GradientPositions = new[] { 0f, 0.3f, 0.55f, 0.8f, 1f }
            },
            new PaletteDefinition {
                Name = "Ocean",
                CosA = new Vector4(0.2f, 0.4f, 0.6f), CosB = new Vector4(0.2f, 0.3f, 0.4f),
                CosC = new Vector4(1.0f, 1.0f, 1.0f), CosD = new Vector4(0.0f, 0.1f, 0.2f),
                GradientColors = new[] { new Color(0f, 0.02f, 0.1f), new Color(0f, 0.3f, 0.6f), new Color(0.6f, 0.9f, 1f), new Color(0f, 0.3f, 0.6f), new Color(0f, 0.02f, 0.1f) },
                GradientPositions = new[] { 0f, 0.35f, 0.5f, 0.65f, 1f }
            },
            new PaletteDefinition {
                // Classic "Ultra Fractal" default gradient.
                Name = "Ultra",
                CosA = new Vector4(0.5f, 0.5f, 0.5f), CosB = new Vector4(0.5f, 0.5f, 0.5f),
                CosC = new Vector4(1.0f, 1.0f, 1.0f), CosD = new Vector4(0.0f, 0.1f, 0.2f),
                GradientColors = new[] {
                    new Color32(0, 7, 100, 255), new Color32(32, 107, 203, 255), new Color32(237, 255, 255, 255),
                    new Color32(255, 170, 0, 255), new Color32(0, 2, 0, 255), new Color32(0, 7, 100, 255)
                }.ToColors(),
                GradientPositions = new[] { 0f, 0.16f, 0.42f, 0.6425f, 0.8575f, 1f }
            },
            new PaletteDefinition {
                Name = "Grayscale",
                CosA = new Vector4(0.5f, 0.5f, 0.5f), CosB = new Vector4(0.5f, 0.5f, 0.5f),
                CosC = new Vector4(1.0f, 1.0f, 1.0f), CosD = new Vector4(0.0f, 0.0f, 0.0f),
                GradientColors = new[] { Color.black, Color.white, Color.black },
                GradientPositions = new[] { 0f, 0.5f, 1f }
            },
            new PaletteDefinition {
                Name = "Sunset",
                CosA = new Vector4(0.5f, 0.5f, 0.5f), CosB = new Vector4(0.5f, 0.5f, 0.5f),
                CosC = new Vector4(2.0f, 1.0f, 0.0f), CosD = new Vector4(0.5f, 0.2f, 0.25f),
                GradientColors = new[] { new Color(0.15f, 0f, 0.25f), new Color(0.85f, 0.2f, 0.35f), new Color(1f, 0.65f, 0.2f), new Color(1f, 0.95f, 0.6f), new Color(0.15f, 0f, 0.25f) },
                GradientPositions = new[] { 0f, 0.35f, 0.6f, 0.8f, 1f }
            }
        };

        public static readonly Family2D[] Families2D = {
            new Family2D {
                DisplayName = "Polynomial", Formula = Formula2D.Polynomial,
                ShaderName = ShaderEscape, FormulaKeyword = "_FORMULA_MANDEL",
                MinDegree = 2, MaxDegree = 8, DefaultDegree = 2,
                SupportsDeepZoom = true, SupportsHenriksen = true,
                DefaultJuliaSeed = new Vector2(-0.8f, 0.156f),
                Description = "Mandelbrot / Multibrot z^d + c and its Julia sets (d = 2..8)."
            },
            new Family2D {
                DisplayName = "Burning Ship", Formula = Formula2D.BurningShip,
                ShaderName = ShaderEscape, FormulaKeyword = "_FORMULA_BURNINGSHIP",
                MinDegree = 2, MaxDegree = 8, DefaultDegree = 2,
                SupportsDeepZoom = true,
                DefaultJuliaSeed = new Vector2(-1.5f, 0f),
                Description = "(|Re z| + i|Im z|)^d + c. Imaginary axis drawn downwards so the ship is upright."
            },
            new Family2D {
                DisplayName = "Tricorn (Mandelbar)", Formula = Formula2D.Tricorn,
                ShaderName = ShaderEscape, FormulaKeyword = "_FORMULA_TRICORN",
                MinDegree = 2, MaxDegree = 8, DefaultDegree = 2,
                SupportsDeepZoom = true,
                DefaultJuliaSeed = new Vector2(-1.0f, 0.05f),
                Description = "conj(z)^d + c."
            },
            new Family2D {
                DisplayName = "Celtic", Formula = Formula2D.Celtic,
                ShaderName = ShaderEscape, FormulaKeyword = "_FORMULA_CELTIC",
                MinDegree = 2, MaxDegree = 8, DefaultDegree = 2,
                SupportsDeepZoom = true,
                DefaultJuliaSeed = new Vector2(-0.6f, 0.4f),
                Description = "|Re(z^d)| + i Im(z^d) + c."
            },
            new Family2D {
                DisplayName = "Phoenix", Formula = Formula2D.Phoenix,
                ShaderName = ShaderPhoenix,
                MinDegree = 2, MaxDegree = 2, DefaultDegree = 2,
                DefaultJuliaSeed = new Vector2(0.5667f, 0f),
                Description = "z(n+1) = z(n)^2 + c + p z(n-1), p = -0.5 (shortcuts change p)."
            },
            new Family2D {
                DisplayName = "Newton", Formula = Formula2D.Newton,
                ShaderName = ShaderNewton,
                MinDegree = 3, MaxDegree = 8, DefaultDegree = 3,
                SupportsOrbitTrap = false,
                DefaultJuliaSeed = Vector2.zero,
                Description = "Newton basins of z^d - 1. Right panel: relaxed Newton with a = 1 + seed."
            }
        };

        public static readonly ColorMode2D[] ColorModes2D = {
            new ColorMode2D { DisplayName = "Colormap 1 (Sin)", Kind = ColorModeKind.LegacySin, PaletteName = "Rainbow" },
            new ColorMode2D { DisplayName = "Colormap 2 (Cos)", Kind = ColorModeKind.LegacyCos, PaletteName = "Rainbow" },
            new ColorMode2D { DisplayName = "Colormap 3 (Tan)", Kind = ColorModeKind.LegacyTan, PaletteName = "Rainbow" },
            new ColorMode2D { DisplayName = "Smooth Rainbow", Kind = ColorModeKind.SmoothCosine, PaletteName = "Rainbow" },
            new ColorMode2D { DisplayName = "Smooth Fire", Kind = ColorModeKind.SmoothCosine, PaletteName = "Fire" },
            new ColorMode2D { DisplayName = "Smooth Ocean", Kind = ColorModeKind.SmoothCosine, PaletteName = "Ocean" },
            new ColorMode2D { DisplayName = "Smooth Ultra (gradient)", Kind = ColorModeKind.SmoothTexture, PaletteName = "Ultra" },
            new ColorMode2D { DisplayName = "Smooth Grayscale (gradient)", Kind = ColorModeKind.SmoothTexture, PaletteName = "Grayscale" },
            new ColorMode2D { DisplayName = "Orbit Trap (point)", Kind = ColorModeKind.OrbitTrapPoint, PaletteName = "Ultra" },
            new ColorMode2D { DisplayName = "Orbit Trap (line)", Kind = ColorModeKind.OrbitTrapLine, PaletteName = "Sunset" }
        };

        public static readonly Fractal3DDefinition[] Fractals3D = {
            new Fractal3DDefinition { DisplayName = "Mandelbulb", Keyword = "_FRACTAL_MANDELBULB", UsesPower = true, DefaultIterations = 10, BoundRadius = 1.3f, DefaultPower = 8,
                Description = "Power-N Mandelbulb (power = Degree slider)." },
            new Fractal3DDefinition { DisplayName = "Sierpinski", Keyword = "_FRACTAL_SIERPINSKI", UsesIfsSlider = true, DefaultIterations = 8, BoundRadius = 1.8f,
                Description = "Sierpinski tetrahedron (folding IFS)." },
            new Fractal3DDefinition { DisplayName = "Menger Sponge", Keyword = "_FRACTAL_MENGER", UsesIfsSlider = true, DefaultIterations = 4, BoundRadius = 1.8f,
                Description = "Menger sponge, side 2." },
            new Fractal3DDefinition { DisplayName = "Mandelbox", Keyword = "_FRACTAL_MANDELBOX", UsesIfsSlider = true, DefaultIterations = 12, BoundRadius = 1.8f,
                Description = "Mandelbox, scale -1.5 by default (shortcuts change it)." },
            new Fractal3DDefinition { DisplayName = "Quaternion Julia", Keyword = "_FRACTAL_QUATJULIA", DefaultIterations = 11, BoundRadius = 1.6f,
                Description = "Quaternion Julia set q^2 + c, slice w = 0." },
            new Fractal3DDefinition { DisplayName = "Kaleidoscopic IFS", Keyword = "_FRACTAL_KIFS", UsesIfsSlider = true, DefaultIterations = 5, BoundRadius = 1.8f,
                Description = "Menger-type kaleidoscopic IFS (Knighty) with a twist angle (shortcuts change it)." }
        };

        /// Options without a dedicated scene control. Listed for the UI work (Worker C) and reachable by shortcut now.
        public static readonly GpuOption[] Options = {
            new GpuOption { Scope = "2D", Name = "deepZoomMode", Label = "Deep zoom (Auto / On / Off)", Min = 0, Max = 2, Default = 0, IsInteger = true, Shortcut = "Z" },
            new GpuOption { Scope = "2D", Name = "paletteOffset", Label = "Palette offset", Min = 0, Max = 1, Default = 0, Shortcut = "[ / ]" },
            new GpuOption { Scope = "2D", Name = "paletteScale", Label = "Palette density", Min = 0.005f, Max = 0.5f, Default = 0.03f, Shortcut = ", / ." },
            new GpuOption { Scope = "2D", Name = "cycleSpeed", Label = "Palette cycle speed", Min = 0, Max = 0.5f, Default = 0, Shortcut = "C" },
            new GpuOption { Scope = "2D", Name = "insideMode", Label = "Inside colouring (Black / Solid / Orbit)", Min = 0, Max = 2, Default = 0, IsInteger = true, Shortcut = "I" },
            new GpuOption { Scope = "2D", Name = "trapAngle", Label = "Line trap angle", Min = 0, Max = 180, Default = 0, Shortcut = "T" },
            new GpuOption { Scope = "2D", Name = "phoenixP", Label = "Phoenix p (real part)", Min = -1, Max = 1, Default = -0.5f, Shortcut = "O / P" },
            new GpuOption { Scope = "3D", Name = "softShadows", Label = "Soft shadows", Min = 0, Max = 1, Default = 0, IsInteger = true, Shortcut = "H" },
            new GpuOption { Scope = "3D", Name = "ambientOcclusion", Label = "Ambient occlusion", Min = 0, Max = 1, Default = 1, IsInteger = true, Shortcut = "O" },
            new GpuOption { Scope = "3D", Name = "fog", Label = "Fog (Off / Light / Dense)", Min = 0, Max = 2, Default = 0, IsInteger = true, Shortcut = "F" },
            new GpuOption { Scope = "3D", Name = "palette3D", Label = "Colour (Classic / palettes)", Min = 0, Max = 6, Default = 1, IsInteger = true, Shortcut = "C" },
            new GpuOption { Scope = "3D", Name = "adaptiveQuality", Label = "Adaptive quality (half resolution while moving)", Min = 0, Max = 1, Default = 1, IsInteger = true, Shortcut = "V" },
            new GpuOption { Scope = "3D", Name = "epsilonScale", Label = "Surface detail (epsilon x0.5 / x2)", Min = 0.125f, Max = 8, Default = 1, Shortcut = "[ / ]" },
            new GpuOption { Scope = "3D", Name = "fractalParameter", Label = "Fractal parameter (Mandelbox scale, KIFS angle, Julia c, bulb power)", Min = -3, Max = 3, Default = 0, Shortcut = ", / ." }
        };

        // ---------------------------------------------------------------- lookups

        public static List<string> FamilyNames() {
            var names = new List<string>();
            foreach (var f in Families2D) names.Add(f.DisplayName);
            return names;
        }

        public static List<string> ColorModeNames() {
            var names = new List<string>();
            foreach (var c in ColorModes2D) names.Add(c.DisplayName);
            return names;
        }

        public static List<string> Fractal3DNames() {
            var names = new List<string>();
            foreach (var f in Fractals3D) names.Add(f.DisplayName);
            return names;
        }

        /// Unknown or null names fall back to the first entry (Polynomial), as the old switch statements did.
        public static Family2D FindFamily(string displayName) {
            foreach (var f in Families2D) {
                if (string.Equals(f.DisplayName, displayName, StringComparison.Ordinal)) return f;
            }
            return Families2D[0];
        }

        public static ColorMode2D FindColorMode(string displayName) {
            foreach (var c in ColorModes2D) {
                if (string.Equals(c.DisplayName, displayName, StringComparison.Ordinal)) return c;
            }
            return ColorModes2D[0];
        }

        public static PaletteDefinition FindPalette(string name) {
            foreach (var p in Palettes) {
                if (string.Equals(p.Name, name, StringComparison.Ordinal)) return p;
            }
            return Palettes[0];
        }

        /// type is 1-based (RaymarchController.type); out-of-range values clamp.
        public static Fractal3DDefinition Get3D(int type) {
            int index = Mathf.Clamp(type - 1, 0, Fractals3D.Length - 1);
            return Fractals3D[index];
        }

        public static int Find3DType(string displayName) {
            for (int i = 0; i < Fractals3D.Length; i++) {
                if (string.Equals(Fractals3D[i].DisplayName, displayName, StringComparison.Ordinal)) return i + 1;
            }
            return 1;
        }

        public static bool IsHenriksen(string algorithm) {
            return string.Equals(algorithm, AlgorithmHenriksen, StringComparison.Ordinal);
        }

        static Color[] ToColors(this Color32[] colors) {
            var result = new Color[colors.Length];
            for (int i = 0; i < colors.Length; i++) result[i] = colors[i];
            return result;
        }
    }
}
