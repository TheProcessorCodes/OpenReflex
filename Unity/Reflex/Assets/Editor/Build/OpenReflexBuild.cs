using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Reflex.Port.EditorTools
{
    // Dedicated macOS / Windows x64 / Linux x64 open-core builds. Legacy build entries remain available for their supported features.
    public static class OpenReflexBuild
    {
        // Supply REFLEX_RXCORE_PATH=<Windows x64 rxcore.dll> and REFLEX_OPEN_PLAYER=<directory/name.exe>.
        public static void BuildWindowsBatch()
        {
            int code = 1;
            var arch = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEditor.WindowsStandalone.UserBuildSettings", false))
                .FirstOrDefault(t => t != null)?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            object previousArch = arch?.GetValue(null);
            var changed = new List<(PluginImporter importer, bool any, bool windows)>();
            try
            {
                string core = Environment.GetEnvironmentVariable("REFLEX_RXCORE_PATH") ?? Path.Combine(ReflexBuild.RepoRoot, "core/build-windows/rxcore.dll");
                string output = Path.GetFullPath(Environment.GetEnvironmentVariable("REFLEX_OPEN_PLAYER") ?? Path.Combine(ReflexBuild.RepoRoot, "builds/OpenReflexWindows/OpenReflex.exe"));
                if (!File.Exists(core)) throw new FileNotFoundException("Build the Windows x64 open core first.", core);
                ValidateWindowsCore(core);
                if (!string.Equals(Path.GetExtension(output), ".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Windows player output must end in .exe.");
                foreach (string path in AssetDatabase.GetAllAssetPaths())
                {
                    string name = Path.GetFileName(path);
                    if (name.IndexOf("reflexworld", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("capstone", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!(AssetImporter.GetAtPath(path) is PluginImporter importer)) continue;
                    changed.Add((importer, importer.GetCompatibleWithAnyPlatform(), importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64)));
                    importer.SetCompatibleWithAnyPlatform(false);
                    importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, false);
                    importer.SaveAndReimport();
                }
                if (arch == null) throw new InvalidOperationException("The Windows build architecture setting is unavailable.");
                arch.SetValue(null, Enum.Parse(arch.PropertyType, "x64"));
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                // CPU / GPU frame times in players' perf logs (ReflexPerfLog: "cpu main / render, gpu" need Frame Timing Stats)
                PlayerSettings.enableFrameTimingStats = true;
                var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = ReflexBuild.Scenes, locationPathName = output, target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone, options = BuildOptions.None
                });
                if (r.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Open Windows player build failed: " + r.summary.totalErrors + " errors.");
                string data = Path.Combine(Path.GetDirectoryName(output), Path.GetFileNameWithoutExtension(output) + "_Data");
                string plugins = Path.Combine(data, "Plugins", "x86_64");
                Directory.CreateDirectory(plugins);
                foreach (string path in Directory.GetFiles(Path.GetDirectoryName(output), "*", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(path);
                    if (name.IndexOf("reflexworld", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("capstone", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidOperationException("Legacy library unexpectedly packaged: " + path);
                }
                string dest = Path.Combine(plugins, "rxcore.dll");
                File.Copy(core, dest + ".tmp", true);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(dest + ".tmp", dest);
                Directory.CreateDirectory(Path.Combine(data, "Resources"));
                File.WriteAllText(Path.Combine(data, "Resources", "reflex-open-core.txt"), "open\n");
                Debug.Log($"[open-build] Succeeded Windows x64: {output}, rxcore.dll bundled, open backend marker, no legacy plugin, {r.summary.totalErrors} errors.");
                code = 0;
            }
            catch (Exception e) { Debug.LogError("[open-build] " + e); }
            finally
            {
                if (previousArch != null) arch.SetValue(null, previousArch);
                foreach (var entry in changed)
                {
                    entry.importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, entry.windows);
                    entry.importer.SetCompatibleWithAnyPlatform(entry.any);
                    entry.importer.SaveAndReimport();
                }
            }
            EditorApplication.Exit(code);
        }

        static void ValidateWindowsCore(string path)
        {
            using var input = File.OpenRead(path);
            using var reader = new BinaryReader(input);
            if (input.Length < 0x40 || reader.ReadUInt16() != 0x5a4d) throw new InvalidDataException("Open Windows core must be a PE DLL: " + path);
            input.Position = 0x3c; uint pe = reader.ReadUInt32();
            if (pe > input.Length - 26) throw new InvalidDataException("Truncated Windows core PE header.");
            input.Position = pe;
            if (reader.ReadUInt32() != 0x00004550 || reader.ReadUInt16() != 0x8664) throw new InvalidDataException("Open Windows core must target AMD64.");
            input.Position = pe + 22;
            if ((reader.ReadUInt16() & 0x2000) == 0 || reader.ReadUInt16() != 0x20b) throw new InvalidDataException("Open Windows core must be a PE32+ DLL.");
        }

        // Linux x86-64 (Mono). Supply REFLEX_RXCORE_PATH=<librxcore.so of core/tools/build_linux.sh> and REFLEX_OPEN_PLAYER=<directory/name.x86_64>.
        // Needs the editor's Linux Build Support (Mono) module; core/tools/build_linux_player.sh runs it and packages the folder.
        public static void BuildLinuxBatch()
        {
            int code = 1;
            var arch = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEditor.LinuxStandalone.UserBuildSettings", false))
                .FirstOrDefault(t => t != null)?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            object previousArch = null;
            try { previousArch = arch?.GetValue(null); } catch (Exception) { arch = null; }
            var changed = new List<(PluginImporter importer, bool any, bool linux)>();
            try
            {
                string core = Environment.GetEnvironmentVariable("REFLEX_RXCORE_PATH") ?? Path.Combine(ReflexBuild.RepoRoot, "builds/linux-core/librxcore.so");
                string output = Path.GetFullPath(Environment.GetEnvironmentVariable("REFLEX_OPEN_PLAYER") ?? Path.Combine(ReflexBuild.RepoRoot, "builds/OpenReflexLinux/OpenReflex.x86_64"));
                if (!File.Exists(core)) throw new FileNotFoundException("Build the Linux x64 open core first (core/tools/build_linux.sh).", core);
                ValidateLinuxCore(core);
                if (!string.Equals(Path.GetExtension(output), ".x86_64", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Linux player output must end in .x86_64.");
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64))
                    throw new InvalidOperationException("This editor has no Linux Build Support (Mono) module: add it in Unity Hub (Installs > Add modules).");
                foreach (string path in AssetDatabase.GetAllAssetPaths())
                {
                    string name = Path.GetFileName(path);
                    if (name.IndexOf("reflexworld", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("capstone", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!(AssetImporter.GetAtPath(path) is PluginImporter importer)) continue;
                    if (!importer.GetCompatibleWithAnyPlatform() && !importer.GetCompatibleWithPlatform(BuildTarget.StandaloneLinux64)) continue;
                    changed.Add((importer, importer.GetCompatibleWithAnyPlatform(), importer.GetCompatibleWithPlatform(BuildTarget.StandaloneLinux64)));
                    importer.SetCompatibleWithAnyPlatform(false);
                    importer.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, false);
                    importer.SaveAndReimport();
                }
                // (editors whose Linux module also builds ARM64 have the setting; older ones build x64 only)
                if (arch != null) arch.SetValue(null, Enum.Parse(arch.PropertyType, "x64"));
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                // CPU / GPU frame times in players' perf logs (ReflexPerfLog: "cpu main / render, gpu" need Frame Timing Stats)
                PlayerSettings.enableFrameTimingStats = true;
                var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = ReflexBuild.Scenes, locationPathName = output, target = BuildTarget.StandaloneLinux64,
                    targetGroup = BuildTargetGroup.Standalone, subtarget = (int)StandaloneBuildSubtarget.Player, options = BuildOptions.None
                });
                if (r.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Open Linux player build failed: " + r.summary.totalErrors + " errors.");
                string data = Path.Combine(Path.GetDirectoryName(output), Path.GetFileNameWithoutExtension(output) + "_Data");
                string plugins = Path.Combine(data, "Plugins");   // RxNativeLoader.PluginDirectory (Linux players)
                Directory.CreateDirectory(plugins);
                foreach (string path in Directory.GetFiles(Path.GetDirectoryName(output), "*", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(path);
                    if (name.IndexOf("reflexworld", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("capstone", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidOperationException("Legacy library unexpectedly packaged: " + path);
                }
                string dest = Path.Combine(plugins, "librxcore.so");
                File.Copy(core, dest + ".tmp", true);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(dest + ".tmp", dest);
                Directory.CreateDirectory(Path.Combine(data, "Resources"));
                File.WriteAllText(Path.Combine(data, "Resources", "reflex-open-core.txt"), "open\n");
                Debug.Log($"[open-build] Succeeded Linux x64: {output}, librxcore.so bundled, open backend marker, no legacy plugin, {r.summary.totalErrors} errors.");
                code = 0;
            }
            catch (Exception e) { Debug.LogError("[open-build] " + e); }
            finally
            {
                if (arch != null && previousArch != null) try { arch.SetValue(null, previousArch); } catch (Exception) { }
                foreach (var entry in changed)
                {
                    entry.importer.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, entry.linux);
                    entry.importer.SetCompatibleWithAnyPlatform(entry.any);
                    entry.importer.SaveAndReimport();
                }
            }
            EditorApplication.Exit(code);
        }

        static void ValidateLinuxCore(string path)
        {
            using var input = File.OpenRead(path);
            using var reader = new BinaryReader(input);
            if (input.Length < 0x40 || reader.ReadUInt32() != 0x464c457f) throw new InvalidDataException("Open Linux core must be an ELF library: " + path);
            if (reader.ReadByte() != 2 || reader.ReadByte() != 1) throw new InvalidDataException("Open Linux core must be 64-bit little-endian ELF.");
            input.Position = 0x10;
            if (reader.ReadUInt16() != 3 || reader.ReadUInt16() != 62) throw new InvalidDataException("Open Linux core must be an x86-64 shared object.");
        }

        public static void BuildMacBatch()
        {
            int code = 1;
            var arch = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEditor.OSXStandalone.UserBuildSettings", false))
                .FirstOrDefault(t => t != null)?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            object previousArch = arch?.GetValue(null);
            var changed = new List<(PluginImporter importer, bool any, bool mac)>();
            try
            {
                string core = Environment.GetEnvironmentVariable("REFLEX_RXCORE_PATH") ?? Path.Combine(ReflexBuild.RepoRoot, "core/build/librxcore.dylib");
                string output = Environment.GetEnvironmentVariable("REFLEX_OPEN_PLAYER") ?? Path.Combine(ReflexBuild.RepoRoot, "builds/OpenReflex.app");
                if (!File.Exists(core)) throw new FileNotFoundException("Build the open core first.", core);
                foreach (string path in ReflexBuild.Plugins)
                {
                    if (!(AssetImporter.GetAtPath(path) is PluginImporter importer)) continue;
                    changed.Add((importer, importer.GetCompatibleWithAnyPlatform(), importer.GetCompatibleWithPlatform(BuildTarget.StandaloneOSX)));
                    importer.SetCompatibleWithAnyPlatform(false);
                    importer.SetCompatibleWithPlatform(BuildTarget.StandaloneOSX, false);
                    importer.SaveAndReimport();
                }
                if (arch == null) throw new InvalidOperationException("The macOS build architecture setting is unavailable.");
                // REFLEX_MAC_ARCH=x64: an Intel Mac player (with an x86_64 librxcore.dylib as REFLEX_RXCORE_PATH); the default is Apple silicon
                string macArch = string.Equals(Environment.GetEnvironmentVariable("REFLEX_MAC_ARCH"), "x64", StringComparison.OrdinalIgnoreCase) ? "x64" : "ARM64";
                arch.SetValue(null, Enum.Parse(arch.PropertyType, macArch));
                // CPU / GPU frame times in players' perf logs (ReflexPerfLog: "cpu main / render, gpu" need Frame Timing Stats)
                PlayerSettings.enableFrameTimingStats = true;
                var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = ReflexBuild.Scenes, locationPathName = output, target = BuildTarget.StandaloneOSX, options = BuildOptions.None
                });
                if (r.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Open player build failed: " + r.summary.totalErrors + " errors.");
                string plugins = Path.Combine(output, "Contents/PlugIns");
                Directory.CreateDirectory(plugins);
                foreach (string path in Directory.GetFiles(plugins, "*", SearchOption.AllDirectories))
                    if (Path.GetFileName(path).Contains("reflexworld") || Path.GetFileName(path).Contains("capstone"))
                        throw new InvalidOperationException("Legacy library unexpectedly packaged: " + path);
                string dest = Path.Combine(plugins, "librxcore.dylib");
                File.Copy(core, dest + ".tmp", true);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(dest + ".tmp", dest);
                File.WriteAllText(Path.Combine(output, "Contents/Resources/reflex-open-core.txt"), "open\n");
                Debug.Log($"[open-build] Succeeded: {output}, core bundled, no legacy plugin, {r.summary.totalErrors} errors.");
                code = 0;
            }
            catch (Exception e) { Debug.LogError("[open-build] " + e); }
            finally
            {
                if (previousArch != null) arch.SetValue(null, previousArch);
                foreach (var entry in changed)
                {
                    entry.importer.SetCompatibleWithPlatform(BuildTarget.StandaloneOSX, entry.mac);
                    entry.importer.SetCompatibleWithAnyPlatform(entry.any);
                    entry.importer.SaveAndReimport();
                }
            }
            EditorApplication.Exit(code);
        }
    }
}
