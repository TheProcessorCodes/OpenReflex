using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Reflex.Port.Editor
{
    // OpenGL texture budget: an OpenGL Core device (Linux, and any machine that falls back to it) binds at most 32 textures to a fragment
    // program (GL_MAX_TEXTURE_IMAGE_UNITS on Mesa and most drivers). A variant over that is refused when the player loads the shader
    // ("uses 40 texture parameters, more than the 32 supported") and whatever draws with it is left blank: the ground of every track on Linux
    // in 1.8.0. This compiles every forward variant of the ground and scenery shaders for GLCore and lists each one's textures.
    //
    //   Unity.exe -batchmode -nographics -quit -projectPath <proj> -executeMethod Reflex.Port.Editor.GlTextureCountTests.Verify -logFile <log>
    //   report: $GL_TEXTURE_REPORT (default Temp/gl-texture-report.txt); exit code 1 when a variant is over the budget.
    public static class GlTextureCountTests
    {
        public const int Budget = 32;

        static readonly string[][] Shared =
        {
            new[] { "", "_MAIN_LIGHT_SHADOWS", "_MAIN_LIGHT_SHADOWS_CASCADE", "_MAIN_LIGHT_SHADOWS_SCREEN" },
            new[] { "", "_SHADOWS_SOFT", "_SHADOWS_SOFT_LOW", "_SHADOWS_SOFT_MEDIUM", "_SHADOWS_SOFT_HIGH" },
            new[] { "", "_RFX_ENHANCED" },
            new[] { "", "INSTANCING_ON" },
        };

        static readonly (string shader, string[][] own)[] Shaders =
        {
            ("Reflex/Original HFTerrain", new[] { new[] { "", "_HFT_4D_CL_S", "_HFT_SX_FY", "_HFT_FMX_FF" }, new[] { "", "_UNLEASHED_DETAIL" } }),
            ("Reflex/Original Scenery",   new[] { new[] { "", "_ALIVE_VM", "_ALIVE_VM_GENERAL" }, new[] { "", "_RFX_GROUND_TRACKS" }, new[] { "", "_ALPHATEST_ON" } }),
        };

        public static void Verify()
        {
            var sb = new StringBuilder();
            int over = 0, worst = 0;
            try
            {
                foreach (var (name, own) in Shaders)
                {
                    var shader = Shader.Find(name);
                    if (shader == null) { sb.AppendLine("MISSING shader " + name); over++; continue; }
                    var pass = ForwardPass(shader);
                    if (pass == null) { sb.AppendLine("MISSING forward pass in " + name); over++; continue; }
                    int max = 0; string maxKeys = ""; var maxTex = new List<string>(); var maxVert = new List<string>();
                    var hist = new SortedDictionary<string, int>();
                    foreach (var keys in Combos(Shared.Concat(own).ToArray()))
                    {
                        string label = keys.Length == 0 ? "(no keywords)" : string.Join(" ", keys);
                        var frag = pass.CompileVariant(ShaderType.Fragment, keys, ShaderCompilerPlatform.OpenGLCore, BuildTarget.StandaloneLinux64, true);
                        var vert = pass.CompileVariant(ShaderType.Vertex, keys, ShaderCompilerPlatform.OpenGLCore, BuildTarget.StandaloneLinux64, true);
                        if (!frag.Success || !vert.Success)
                        {
                            sb.AppendLine($"FAIL compile {name} [{label}]: " + string.Join(" | ", frag.Messages.Concat(vert.Messages)
                                .Where(m => m.severity == ShaderCompilerMessageSeverity.Error).Select(m => m.message).Distinct()));
                            over++; continue;
                        }
                        // the player counts the program's textures, vertex and fragment together (one name once): the 1.8.0 Linux log's
                        // 35 / 37 / 38 / 40 for the ground are these sums
                        var vtex = Samplers(vert.ShaderData);
                        var tex = Samplers(frag.ShaderData).Union(vtex).ToList();
                        string key = $"{tex.Count:00} (vertex {vtex.Count})";
                        hist[key] = hist.TryGetValue(key, out int n) ? n + 1 : 1;
                        if (tex.Count > Budget) { over++; sb.AppendLine($"OVER {tex.Count} {name} [{label}]"); }
                        if (tex.Count > max) { max = tex.Count; maxKeys = label; maxTex = tex; maxVert = vtex; }
                    }
                    foreach (var kv in hist) sb.AppendLine($"  {name}: {kv.Key}: {kv.Value} variant(s)");
                    worst = Math.Max(worst, max);
                    sb.AppendLine($"{name}: most textures {max} of {Budget} in [{maxKeys}]");
                    sb.AppendLine("  " + string.Join(", ", maxTex));
                    sb.AppendLine("  vertex program: " + string.Join(", ", maxVert));
                }
                sb.AppendLine(over == 0 ? $"PASS (most {worst} of {Budget})" : $"FAIL: {over} variant(s) over {Budget} or not compiled");
            }
            catch (Exception e) { sb.AppendLine("EXCEPTION " + e); over++; }

            string path = Environment.GetEnvironmentVariable("GL_TEXTURE_REPORT");
            if (string.IsNullOrEmpty(path)) path = Path.Combine(Directory.GetCurrentDirectory(), "Temp", "gl-texture-report.txt");
            File.WriteAllText(path, sb.ToString());
            Debug.Log("[GlTextureCount]\n" + sb);
            if (Application.isBatchMode) EditorApplication.Exit(over == 0 ? 0 : 1);
        }

        // GLCore programs come back as GLSL text: every texture the fragment program reads is a "uniform <precision> sampler2D <name>;" line
        // (HLSLcc makes one combined sampler per texture and sampler state pair, and each of them takes a texture unit)
        static List<string> Samplers(byte[] glsl)
        {
            string text = Encoding.ASCII.GetString(glsl ?? Array.Empty<byte>());
            return System.Text.RegularExpressions.Regex.Matches(text, @"uniform\s+(?:\w+\s+)*?(?:sampler|isampler|usampler)\w*\s+(\w+)")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        }

        static ShaderData.Pass ForwardPass(Shader shader)
        {
            var data = ShaderUtil.GetShaderData(shader);
            var seen = new List<string>();
            for (int s = 0; s < data.SubshaderCount; s++)
            {
                var sub = data.GetSubshader(s);
                for (int i = 0; i < sub.PassCount; i++)
                {
                    var pass = sub.GetPass(i);
                    string mode = pass.FindTagValue(new ShaderTagId("LightMode")).name;
                    if (pass.Name == "ForwardLit" || mode == "UniversalForward") return pass;
                    seen.Add($"{s}:{pass.Name}/{mode}");
                }
            }
            Debug.Log($"[GlTextureCount] {shader.name}: passes {string.Join(", ", seen)}");
            return null;
        }

        static IEnumerable<string[]> Combos(string[][] sets, int at = 0)
        {
            if (at == sets.Length) { yield return Array.Empty<string>(); yield break; }
            foreach (var rest in Combos(sets, at + 1))
                foreach (var k in sets[at])
                    yield return k.Length == 0 ? rest : new[] { k }.Concat(rest).ToArray();
        }
    }
}
