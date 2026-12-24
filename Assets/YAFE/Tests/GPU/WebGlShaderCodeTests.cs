using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace YAFE.GPU.Tests {

    /// The GLSL that Unity generates for WebGL from the shaders of the project (local issue 55).
    ///
    /// The generator keeps a truth value of the HLSL code in a float variable when the value lives across a loop:
    /// the variable gets the bits 0xFFFFFFFF for true. As a float that is a NaN, and a graphics backend can change the
    /// bits of a NaN. Measured: the Metal backend of Chromium and of WebKit keeps 0x7FC00000 (SwiftShader keeps all
    /// the bits). A bit AND or OR of a value with such a variable, or its bit NOT, is then wrong. The legacy colormaps
    /// had an AND of the colour with it, and the web drew them with only the exponent and the first bit of each
    /// channel ("Colormap 1 (Sin)": 8 colours and black).
    ///
    /// The uses that are right for each NaN are a comparison of the bits with zero, and an AND with a constant whose
    /// bits are all in 0x7FC00000, the bits that the Metal backend keeps: 1.0, 0.5, 2.0 (`escaped ? 1.0 : 0.0` is an AND
    /// with the bits of 1.0). An AND with another constant is wrong there: 0.6 gives 0.5, and -1.0 gives 1.0. An XOR is
    /// not a use of a truth value (the double-single arithmetic has an XOR with the bits of _DSOne, which are those
    /// of zero while the page runs).
    ///
    /// The limits of the check. It reads one line at a time: it does not see a truth value that the code copies to
    /// an integer variable before the operation, and it does not see a comparison of the bits with a value that is
    /// not zero. It calls an AND or OR of two truth values wrong, also when the code only compares the result with
    /// zero, which is right for each NaN. In a vector of constants with a part that is not a number, it reads the
    /// numbers before that part when the vector is on the right of the AND, and only the number next to the AND when
    /// the vector is on the left. A negative decimal number counts as wrong (it has the sign bit); the check does not
    /// read a negative number in another form.
    public class WebGlShaderCodeTests {

        // The bits of a float variable: floatBitsToUint(v) or floatBitsToInt(v), with the casts around it.
        const string Cast = @"(?:(?:u?int|[ui]vec[234])\()*";
        const string FloatBits = Cast + @"floatBitsTo(?:Uint|Int)\([A-Za-z_][A-Za-z_0-9]*(?:\.[xyzw]+)?\)\)*";
        // An integer number, with its sign when it is a negative decimal. It does not start in a name or after a
        // point (u_xlati39 has no constant 39).
        const string Number = @"(?<![A-Za-z_0-9.])(?<constant>0[xX][0-9A-Fa-f]+|-?[0-9]+)[uU]?";
        // A part of a vector: a number with its casts, and the parenthesis that closes each of them ("open" counts them):
        // uint(0u). The part ends there: 7u * u_xlatu3 is not a number.
        const string Part = @"(?:u?int\(\s*(?<open>))*" + Number + @"(?:\s*\)(?<-open>))*(?(open)(?!))(?=\s*[,)])";
        // The numbers at the start of a vector: uvec3(1065353216u, uint(0u), 0u). On the left of an AND the vector must
        // be complete: in uvec2(1058642330u, 1065353216u & ...) the AND reads only the last number.
        const string VectorStart = @"[ui]vec[234]\(\s*" + Part + @"(?:\s*,\s*" + Part + ")+";
        const string Vector = VectorStart + @"\s*\)";
        // An integer constant or a vector of them, with the casts around it. Each number is a capture of "constant".
        // The vector comes first: the casts of the other pattern can take the name of the vector.
        const string ConstantOnTheRight = "(?:" + Cast + VectorStart + "|" + Cast + Number + ")";
        const string ConstantOnTheLeft = "(?:" + Cast + Vector + "|" + Cast + Number + @")\)*";

        static readonly Regex[] Hazards = {
            new Regex(FloatBits + @"\s*[&|]\s*" + FloatBits),     // AND or OR of the bits of two float variables
            new Regex(@"(?:~\s*|\bop_not\(\s*)" + FloatBits),      // NOT of the bits of a float variable
        };

        // AND of the bits of a float variable with a constant.
        static readonly Regex[] AndWithConstant = {
            new Regex(FloatBits + @"\s*&\s*" + ConstantOnTheRight),
            new Regex(ConstantOnTheLeft + @"\s*&\s*" + FloatBits),
        };

        /// The bits of a NaN that the Metal backend of the browsers keeps (measured in Chromium and in WebKit).
        public const uint BitsThatStay = 0x7FC00000u;

        /// The lines of the GLSL text with a bit operation that needs the exact bits of a float variable.
        public static List<string> HazardLines(string glsl) {
            var found = new List<string>();
            foreach (string line in glsl.Split('\n')) {
                if (IsHazard(line)) found.Add(line.Trim());
            }
            return found;
        }

        static bool IsHazard(string line) {
            foreach (Regex hazard in Hazards) {
                if (hazard.IsMatch(line)) return true;
            }
            foreach (Regex and in AndWithConstant) {
                foreach (Match match in and.Matches(line)) {
                    // One capture for a number, one for each part of a vector of numbers.
                    foreach (Capture part in match.Groups["constant"].Captures) {
                        string text = part.Value;
                        // A negative number has the sign bit, which is not one of the bits that stay.
                        if (text.StartsWith("-", StringComparison.Ordinal)) return true;
                        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                        // A constant that does not fit in 32 bits is not one that the generator writes: it counts as wrong.
                        if (!ulong.TryParse(hex ? text.Substring(2) : text, hex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.None,
                                            System.Globalization.CultureInfo.InvariantCulture, out ulong constant)) return true;
                        if (constant > uint.MaxValue || ((uint)constant & ~BitsThatStay) != 0u) return true;
                    }
                }
            }
            return false;
        }

        [Test]
        public void TheCheck_FindsTheLineOfIssue55_AndNotTheRightUses() {
            // The legacy colour of the web of December 2026 (the GLSL that the page gave to WebGL).
            const string issue55 = "        u_xlat0.xyz = uintBitsToFloat(uvec3(uint(floatBitsToUint(u_xlat0.x)) & uint(floatBitsToUint(u_xlat1.x)), "
                + "uint(floatBitsToUint(u_xlat0.y)) & uint(floatBitsToUint(u_xlat1.x)), uint(floatBitsToUint(u_xlat0.z)) & uint(floatBitsToUint(u_xlat1.x))));";
            Assert.AreEqual(1, HazardLines(issue55).Count, "the AND of the colour with the truth value");
            Assert.AreEqual(1, HazardLines("u_xlat3.x = uintBitsToFloat(uint(floatBitsToUint(u_xlat3.x)) & ~uint(floatBitsToUint(u_xlat1.w)));").Count, "NOT");
            Assert.AreEqual(1, HazardLines("u_xlat3.x = uintBitsToFloat(floatBitsToUint(u_xlat3.x) | floatBitsToUint(u_xlat1.w));").Count, "OR");
            Assert.AreEqual(1, HazardLines("u_xlat0.xyz = uintBitsToFloat(uvec3(floatBitsToUint(u_xlat0.xyz)) & uvec3(floatBitsToUint(u_xlat1.xxx)));").Count, "AND of vectors");
            Assert.AreEqual(1, HazardLines("u_xlati2.xy = op_not(floatBitsToInt(u_xlat1.xy));").Count, "NOT with the helper of the generator");
            // A truth value that selects a constant: the generator writes an AND with the bits of the constant. The bits
            // 0x7FC00000 that the Metal backend keeps hold 1.0, and not 0.6 (the result is 0.5) or -1.0 (the result is 1.0).
            Assert.AreEqual(1, HazardLines("u_xlat2.y = uintBitsToFloat(uint(uint(floatBitsToUint(u_xlat1.x)) & 1058642330u));").Count, "AND with the bits of 0.6");
            Assert.AreEqual(1, HazardLines("u_xlat2.y = uintBitsToFloat(uint(3212836864u & uint(floatBitsToUint(u_xlat1.x))));").Count, "AND with the bits of -1.0");
            Assert.AreEqual(1, HazardLines("u_xlat2.y = uintBitsToFloat(uint(floatBitsToUint(u_xlat1.x)) & uint(0xBF800000u));").Count, "AND with a constant in hexadecimal");

            string right = string.Join("\n", new[] {
                "    u_xlat2.y = uintBitsToFloat(uint(uint(floatBitsToUint(u_xlat1.x)) & 1065353216u));",
                "    u_xlat2.z = uintBitsToFloat(uint(uint(floatBitsToUint(u_xlat1.x)) & 1056964608u));",
                "                u_xlat2.x = (floatBitsToInt(u_xlat1.x) != 0) ? 1.0 : 0.75;",
                "                if(uint(floatBitsToUint(u_xlat1.x)) == uint(0)) {",
                "        u_xlati36 = int(uint(uint(floatBitsToUint(_DSOne)) ^ 1065353216u));",
                "        u_xlat2.xy = uintBitsToFloat(uvec2(uint(u_xlati36) ^ uint(floatBitsToUint(u_xlat2.x)), uint(u_xlati36) ^ uint(floatBitsToUint(u_xlat2.y))));",
                "    u_xlat1.w = float(intBitsToFloat(int(0xFFFFFFFFu)));",
            });
            CollectionAssert.IsEmpty(HazardLines(right));
        }

        /// Local issue 57, points 1 and 2: a number at the end of a name is not a constant, and each part of a vector of
        /// constants counts.
        [Test]
        public void TheCheck_ReadsAConstantAsAWhole_AndEachPartOfAVectorOfConstants() {
            // An AND of an integer variable with the bits of a float variable is outside the check (see the limits). The
            // number at the end of the name of the variable must not change that.
            Assert.AreEqual(0, HazardLines("u_xlat0.x = uintBitsToFloat(uint(u_xlati0) & uint(floatBitsToUint(u_xlat0.x)));").Count, "u_xlati0");
            Assert.AreEqual(0, HazardLines("u_xlat0.x = uintBitsToFloat(uint(u_xlati39) & uint(floatBitsToUint(u_xlat0.x)));").Count, "u_xlati39");
            Assert.AreEqual(0, HazardLines("u_xlat0.x = uintBitsToFloat(uint(floatBitsToUint(u_xlat0.x)) & uint(u_xlati39));").Count, "u_xlati39 on the right");
            // A vector of constants: 1.0, 0.6 and 0.0. The part with the bits of 0.6 is wrong, at each place.
            Assert.AreEqual(1, HazardLines("u_xlat2.xyz = uintBitsToFloat(floatBitsToUint(u_xlat1.xxx) & uvec3(1065353216u, 1058642330u, 0u));").Count, "0.6 in the middle");
            Assert.AreEqual(1, HazardLines("u_xlat2.xyz = uintBitsToFloat(uvec3(1058642330u, 1065353216u, 0u) & floatBitsToUint(u_xlat1.xxx));").Count, "0.6 at the start, the vector on the left");
            Assert.AreEqual(1, HazardLines("u_xlat2.xy = uintBitsToFloat(floatBitsToUint(u_xlat1.xx) & uvec2(uint(1065353216u), uint(0xBF800000u)));").Count, "-1.0 at the end, with casts");
            // Local issue 61: a part that is not a number does not hide the numbers before it.
            Assert.AreEqual(1, HazardLines("u_xlat2.xyz = uintBitsToFloat(floatBitsToUint(u_xlat1.xxx) & uvec3(1065353216u, 1058642330u, uint(u_xlati3)));").Count, "0.6 before a part that is not a number");
            // A negative decimal number has the sign bit: the bits of -1.0 as an int.
            Assert.AreEqual(1, HazardLines("u_xlati2 = floatBitsToInt(u_xlat1.x) & -1082130432;").Count, "-1.0 as a negative number");
            Assert.AreEqual(1, HazardLines("u_xlati2 = -1082130432 & floatBitsToInt(u_xlat1.x);").Count, "-1.0 as a negative number, on the left");
            Assert.AreEqual(1, HazardLines("u_xlati2.xy = floatBitsToInt(u_xlat1.xx) & ivec2(1065353216, -1082130432);").Count, "-1.0 as a negative number in a vector");
            string right = string.Join("\n", new[] {
                "    u_xlat2.xyz = uintBitsToFloat(floatBitsToUint(u_xlat1.xxx) & uvec3(1065353216u, 1056964608u, 0u));",
                "    u_xlat2.xyz = uintBitsToFloat(uvec3(1065353216u, 1056964608u, 0u) & floatBitsToUint(u_xlat1.xxx));",
                // The second part of this vector is a value on its own: no AND reads it.
                "    u_xlat2.xy = uintBitsToFloat(uvec2(uint(floatBitsToUint(u_xlat1.x)) & 1065353216u, 1058642330u));",
                "    u_xlat2.x = 1.5 * float(uint(floatBitsToUint(u_xlat1.x)) & 1065353216u);",
                // The same with the constant on the left: the AND reads only the second part, and the first part
                // (the bits of 0.6) is a value on its own.
                "    u_xlat2.xy = uintBitsToFloat(uvec2(1058642330u, 1065353216u & uint(floatBitsToUint(u_xlat1.x))));",
                // The second part of this vector is not a number.
                "    u_xlat2.xy = uintBitsToFloat(floatBitsToUint(u_xlat1.xy) & uvec2(1065353216u, 7u * u_xlatu3));",
                // Local issue 61: the same with a cast around the second part.
                "    u_xlat2.xy = uintBitsToFloat(uvec2(1058642330u, uint(1065353216u) & uint(floatBitsToUint(u_xlat1.x))));",
            });
            CollectionAssert.IsEmpty(HazardLines(right));
        }

        /// Each shader of the app with each combination of its local keywords, compiled as the WebGL build compiles
        /// it (GLSL ES 3.0).
        [Test]
        public void GlslForWebGl_HasNoBitOperationThatNeedsTheBitsOfATruthValue() {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL)) {
                Assert.Ignore("needs the WebGL module of the editor");
            }
            var problems = new List<string>();
            int shaders = 0, variants = 0, withBitOperations = 0;
            long characters = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", ShaderFolders)) {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                Assert.IsNotNull(shader, path);
                shaders++;
                foreach (string[] keywords in KeywordSets(File.ReadAllText(path))) {
                    string name = shader.name + " [" + string.Join(" ", keywords) + "]";
                    string glsl = Glsl(shader, keywords, name);
                    StringAssert.Contains("#version 300 es", glsl, name + ": GLSL ES 3.0 text");
                    StringAssert.Contains("void main()", glsl, name);
                    StringAssert.Contains("SV_Target0", glsl, name + ": the fragment stage");
                    variants++;
                    characters += glsl.Length;
                    if (glsl.Contains("floatBitsTo")) withBitOperations++;
                    foreach (string line in HazardLines(glsl)) problems.Add(name + ": " + line);
                }
            }
            Debug.Log("WebGL shader code: " + shaders + " shaders, " + variants + " variants, " + characters + " characters, "
                      + withBitOperations + " variants with bit operations, " + problems.Count + " lines with a problem");
            Assert.GreaterOrEqual(shaders, 8, "shaders");
            // The escape shader has 64 variants (4 formulas, 2 planes, 4 paths, with and without the orbit trap).
            Assert.GreaterOrEqual(variants, 90, "variants");
            // The check reads code of the kind it is for: each variant of the escape shader has bit operations (the
            // truth value `escaped`). A later version of the generator can keep the truth values in another way. Then
            // this number goes down with right code: read the new GLSL and write the check again for it.
            Assert.GreaterOrEqual(withBitOperations, 64, "variants with bit operations (the form of the generated code changed?)");
            Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
        }

        // The shaders that the app draws with. The shaders of the tests are not in a build.
        static readonly string[] ShaderFolders = { "Assets/YAFE/Shaders", "Assets/Baseline/Shaders" };

        /// Each combination of the local keywords of a shader: one keyword (or none, for a name of underscores only)
        /// from each line "#pragma multi_compile_local" or "#pragma shader_feature_local" of its text.
        public static List<string[]> KeywordSets(string shaderText) {
            var sets = new List<List<string>> { new List<string>() };
            foreach (Match line in Regex.Matches(shaderText, @"^[ \t]*#pragma[ \t]+(?:multi_compile_local|shader_feature_local)[ \t]+(.+?)[ \t\r]*$", RegexOptions.Multiline)) {
                string[] choices = line.Groups[1].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var next = new List<List<string>>();
                foreach (List<string> set in sets) {
                    foreach (string choice in choices) {
                        var with = new List<string>(set);
                        if (choice.Trim('_').Length > 0) with.Add(choice);
                        next.Add(with);
                    }
                }
                sets = next;
            }
            var result = new List<string[]>();
            foreach (List<string> set in sets) result.Add(set.ToArray());
            return result;
        }

        [Test]
        public void KeywordSets_AreEachCombinationOfTheLocalKeywords() {
            const string text = "// multi_compile_local in a comment\n"
                + "            #pragma multi_compile_local _A _B\r\n"
                + "            #pragma multi_compile_local __ _C\n"
                + "            #pragma multi_compile_fog\n";
            var sets = new List<string>();
            foreach (string[] set in KeywordSets(text)) sets.Add(string.Join("+", set));
            CollectionAssert.AreEqual(new[] { "_A", "_A+_C", "_B", "_B+_C" }, sets);
            CollectionAssert.AreEqual(new[] { "" }, KeywordSets("no keywords").ConvertAll(set => string.Join("+", set)));
        }

        // The GLSL of the vertex stage and of the fragment stage of all the passes of the shader, for one keyword set.
        static string Glsl(Shader shader, string[] keywords, string name) {
            ShaderData data = ShaderUtil.GetShaderData(shader);
            var text = new StringBuilder();
            for (int sub = 0; sub < data.SubshaderCount; sub++) {
                ShaderData.Subshader subshader = data.GetSubshader(sub);
                for (int pass = 0; pass < subshader.PassCount; pass++) {
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment }) {
                        ShaderData.VariantCompileInfo compiled = subshader.GetPass(pass).CompileVariant(
                            stage, keywords, ShaderCompilerPlatform.GLES3x, BuildTarget.WebGL, true);
                        var messages = new List<string>();
                        foreach (ShaderMessage message in compiled.Messages) messages.Add(message.severity + ": " + message.message);
                        Assert.IsTrue(compiled.Success, name + ", pass " + pass + ", " + stage + ": " + string.Join("; ", messages));
                        text.Append(Encoding.UTF8.GetString(compiled.ShaderData)).Append('\n');
                    }
                }
            }
            return text.ToString();
        }
    }
}
