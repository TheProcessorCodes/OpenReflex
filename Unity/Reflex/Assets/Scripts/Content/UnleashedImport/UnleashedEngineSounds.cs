// MX vs ATV Unleashed's (PC, 2006) bike engine sounds, imported from the player's own install (data\Aud.pak): each engine class becomes a
// folder <content>/UnleashedEngineSounds/<SET>/ that UnleashedEngineSets lists, GARAGE > ENGINE SOUND offers for any bike or ATV, and
// EnginePackPlayer plays with Unleashed's own state machine (OriginalWorld/UnleashedEngineAudio.cs). Nothing of Unleashed ships with the game.
// Reverse engineering: open-unleashed _re/notes/audio.md ("Files", "The engine"); this file is Unity-free (tests build it alone).
//
//   which sets     the motocross engine files the game picks by bike class (FUN_00566600): vehicle_50A.aud (50), vehicle_125A.aud (125),
//                  vehicle_250A.aud (250, two-strokes), vehicle.aud (the 450A recordings with RevMidpoint 0.311: what every 250F / 450F
//                  plays). vehicle_450A.aud / vehicle_500A.aud are the same recordings again (the 500 class), not offered twice.
//   the .aud       INI: [Params] LowTorqueSpeed (mph), AirborneTimeToDecel, OverlapTime, RevMidpoint, ...; one section per sample list
//                  ([Idle] [LowAccel] [HighAccel] [Decel] [Power] [Sputter] [Panic] [Clutch]) with Looping / NumSounds / Sound%d /
//                  Sound%dLooping. A name resolves as the game does: "Data\Aud\" + name with its extension replaced by ".wav" (the .aud
//                  says .vag, the PS2's; a name without one gets ".wav"), matched case-insensitively.
//   the samples    RIFF/WAVE whose 20-byte fmt says WAVE_FORMAT_ADPCM (2) with PCM16 rates, cbSize 0 and a word 64; the data is one
//                  headerless 4-bit IMA / DVI ADPCM stream (predictor 0, step index 0 at the start, standard tables, low nibble first;
//                  stereo: one frame per byte, low nibble left). Decoded to PCM16 (mono: a stereo file is averaged) at the file's rate.
//   the output     engine.aud (the .aud's text, unchanged), one <stem>.wav per sample the engine lists name (PCM16 mono, the file's rate,
//                  the stem lower-cased: "Engine\250A\Idle02.vag" -> idle02.wav), set.json {"format", "set", "name", "source"} and
//                  <SET>.import.json beside the folder (the files with their sha256). Same install: same bytes.
//   installing     staged in <content>/UnleashedEngineSounds/.ue-<8hex>, moved in; a <SET> folder without its manifest is the player's
//                  and is never replaced; links are refused.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Reflex.Port.Content.UnleashedImport
{
    /// One Unleashed engine class found in the player's Aud.pak.
    public sealed class UnleashedEngineSoundSource
    {
        public string set = "";                      // "250A": the folder's name and the choice id's tail
        public string name = "";                     // "250": the menus' "UNLEASHED 250"
        public string aud = "";                      // the .aud's pak entry
        public string text = "";                     // the .aud's text (Latin-1)
        public byte[] audBytes = new byte[0];        // the .aud as stored
        public readonly List<string> sounds = new List<string>();   // the pak entries of every sample the engine lists name, in list order
        public readonly List<string> missing = new List<string>();  // names that are not in the pak
        public double seconds;                       // the decoded length of all of them
        public bool installed;                       // imported before (set by the caller: Installed)
        public string problem;                       // why it cannot be imported (null: it can)
        public long Bytes => (long)(seconds * 22050) * 2 + 4096;
        public bool Importable => problem == null;
        public string Label => ("UNLEASHED " + name + " ENGINE  ·  " + UnleashedEngineSounds.KindOf(set)).ToUpperInvariant();
    }

    public sealed class UnleashedEngineSoundResult
    {
        public UnleashedEngineSoundSource set; public bool ok; public string error, folder;
        public int samples; public long bytes; public double seconds;
    }

    public static class UnleashedEngineSounds
    {
        public const string Folder = "UnleashedEngineSounds", PakName = "Aud.pak", AudFile = "engine.aud", SetFile = "set.json";
        public const int Format = 1;
        /// Tests: names another folder called UnleashedEngineSounds to read the sets from and import them into (instead of the game files').
        public const string TestFolderEnv = "REFLEX_UNLEASHED_SOUNDS_DIR";
        /// The engine's sample lists (the .aud sections MotocrossEngineSoundEmitter loads, FUN_00472b40).
        public static readonly string[] Lists = { "Idle", "LowAccel", "HighAccel", "Decel", "Power", "Sputter", "Panic", "Clutch" };
        /// The sets offered: (folder, the menus' name, the .aud in Aud.pak).
        public static readonly (string set, string name, string aud)[] Sets =
        {
            ("50A", "50", @"Data\Aud\vehicle_50A.aud"),
            ("125A", "125", @"Data\Aud\vehicle_125A.aud"),
            ("250A", "250", @"Data\Aud\vehicle_250A.aud"),
            ("450F", "450F", @"Data\Aud\vehicle.aud"),
        };
        public static string KindOf(string set) => set == "450F" ? "four-stroke" : "two-stroke";

        /// data: the Unleashed data folder (or the install folder holding "data").
        public static UnPak OpenAud(string data)
        {
            string p = Path.Combine(data, PakName);
            if (!File.Exists(p)) p = Path.Combine(data, "data", PakName);
            if (!File.Exists(p)) throw new FileNotFoundException("No " + PakName + " in " + data + " (the MX vs ATV Unleashed data folder)");
            return UnPak.Open(p);
        }

        /// Every set of Sets that the pak holds (a set whose .aud is missing is left out; one with missing samples carries a problem).
        public static List<UnleashedEngineSoundSource> Find(UnPak pak, string source = null)
        {
            var list = new List<UnleashedEngineSoundSource>();
            foreach (var (set, name, aud) in Sets)
            {
                if (!pak.Has(aud)) continue;
                var s = new UnleashedEngineSoundSource { set = set, name = name, aud = aud };
                try
                {
                    s.audBytes = pak.Read(aud); s.text = new string(s.audBytes.Select(x => (char)x).ToArray());
                    var ini = Ini.Parse(s.text);
                    foreach (var (_, file, _) in SoundsOf(ini))
                    {
                        string e = Resolve(file);
                        if (!pak.Has(e)) { if (!s.missing.Contains(file)) s.missing.Add(file); continue; }
                        if (s.sounds.Contains(e, StringComparer.OrdinalIgnoreCase)) continue;
                        s.sounds.Add(e);
                        var b = pak.Read(e);
                        var (rate, channels, bytes) = Header(b);
                        if (rate > 0) s.seconds += bytes * 2.0 / Math.Max(1, channels) / rate;
                    }
                    if (s.sounds.Count == 0) s.problem = "Its .aud names no recordings that are in " + PakName;
                    else if (!SoundsOf(ini).Any(t => string.Equals(t.list, "Idle", StringComparison.OrdinalIgnoreCase))) s.problem = "Its .aud has no idle recording";
                }
                catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentException) { s.problem = e.Message; }
                list.Add(s);
            }
            return list;
        }

        /// Every (list, file, looping) the engine reads from an .aud, in list order (Sound1 .. NumSounds; Looping / Sound%dLooping).
        public static IEnumerable<(string list, string file, bool loop)> SoundsOf(Ini ini)
        {
            foreach (string l in Lists)
            {
                if (!ini.Has(l)) continue;
                int n = ini.Int(l, "NumSounds", 0);
                bool loop = ini.Bool(l, "Looping", false);
                for (int i = 1; i <= n; i++)
                {
                    string f = ini.Get(l, "Sound" + i);
                    if (string.IsNullOrWhiteSpace(f)) continue;
                    yield return (l, f.Trim(), ini.Bool(l, "Sound" + i + "Looping", loop));
                }
            }
        }

        /// A .aud sample name as the game opens it: "Data\Aud\" + the name with its extension replaced by ".wav".
        public static string Resolve(string name)
        {
            name = name.Trim().Replace('/', '\\');
            int slash = name.LastIndexOf('\\'), dot = name.LastIndexOf('.');
            if (dot > slash) name = name.Substring(0, dot);
            return @"Data\Aud\" + name + ".wav";
        }

        /// The file a sample name is installed as: its stem, lower-cased, + ".wav".
        public static string StemFile(string name)
        {
            name = name.Trim().Replace('/', '\\');
            int slash = name.LastIndexOf('\\'); if (slash >= 0) name = name.Substring(slash + 1);
            int dot = name.LastIndexOf('.'); if (dot > 0) name = name.Substring(0, dot);
            return name.ToLowerInvariant() + ".wav";
        }

        // ------------------------------------------------------------------------------------------------ the samples

        /// The header of an Unleashed .wav: its rate, channels and data bytes (rate 0: not a RIFF/WAVE file).
        public static (int rate, int channels, int bytes) Header(byte[] b)
        {
            if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") return (0, 0, 0);
            int rate = 0, ch = 0, at = 12;
            while (at + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, at, 4); int size = BitConverter.ToInt32(b, at + 4);
                if (size < 0) break;
                if (id == "fmt " && size >= 16) { ch = BitConverter.ToUInt16(b, at + 10); rate = BitConverter.ToInt32(b, at + 12); }
                else if (id == "data") return (rate, ch, Math.Min(size, b.Length - at - 8));
                at += 8 + size + (size & 1);
            }
            return (rate, ch, 0);
        }

        static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        static readonly int[] StepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
            1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487,
            12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
        };

        struct Ima { public int pred, index; }
        static short Step(ref Ima s, int nib)
        {
            int step = StepTable[s.index], diff = step >> 3;
            if ((nib & 4) != 0) diff += step;
            if ((nib & 2) != 0) diff += step >> 1;
            if ((nib & 1) != 0) diff += step >> 2;
            s.pred += (nib & 8) != 0 ? -diff : diff;
            if (s.pred > 32767) s.pred = 32767; else if (s.pred < -32768) s.pred = -32768;
            s.index += IndexTable[nib]; if (s.index < 0) s.index = 0; else if (s.index > 88) s.index = 88;
            return (short)s.pred;
        }

        /// Decodes an Unleashed .wav (headerless IMA ADPCM, low nibble first) to mono PCM16; rate: the file's.
        public static short[] Decode(byte[] wav, out int rate)
        {
            var (r, ch, bytes) = Header(wav);
            rate = r;
            if (r <= 0) throw new InvalidDataException("not a RIFF/WAVE file");
            int at = DataOffset(wav);
            if (ch == 2)
            {
                var o = new short[bytes]; Ima a = default, c = default;
                for (int i = 0; i < bytes; i++) { int v = wav[at + i]; o[i] = (short)((Step(ref a, v & 15) + Step(ref c, v >> 4)) / 2); }
                return o;
            }
            if (ch != 1) throw new InvalidDataException(ch + " channels");
            var m = new short[bytes * 2]; Ima s = default;
            for (int i = 0; i < bytes; i++) { int v = wav[at + i]; m[2 * i] = Step(ref s, v & 15); m[2 * i + 1] = Step(ref s, v >> 4); }
            return m;
        }

        static int DataOffset(byte[] b)
        {
            int at = 12;
            while (at + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, at, 4); int size = BitConverter.ToInt32(b, at + 4);
                if (id == "data") return at + 8;
                if (size < 0) break;
                at += 8 + size + (size & 1);
            }
            throw new InvalidDataException("no data chunk");
        }

        /// A PCM16 mono RIFF/WAVE file.
        public static byte[] WavBytes(short[] pcm, int rate)
        {
            var ms = new MemoryStream(44 + pcm.Length * 2);
            using (var w = new BinaryWriter(ms, Encoding.ASCII, true))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((ushort)1); w.Write((ushort)1); w.Write(rate); w.Write(rate * 2); w.Write((ushort)2); w.Write((ushort)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length * 2);
                foreach (short v in pcm) w.Write(v);
            }
            return ms.ToArray();
        }

        // ------------------------------------------------------------------------------------------------ installing

        public static string Root(string content) => Path.Combine(content, Folder);
        static string ManifestOf(string content, string set) => Path.Combine(Root(content), set + ".import.json");

        /// Whether the set is installed by this importer at the current format.
        public static bool Installed(string content, UnleashedEngineSoundSource s)
        {
            try
            {
                string m = ManifestOf(content, s.set), dir = Path.Combine(Root(content), s.set);
                if (!File.Exists(m) || !Directory.Exists(dir)) return false;
                string t = File.ReadAllText(m);
                return t.Contains("\"format\": " + Format + ",") && File.Exists(Path.Combine(dir, SetFile));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        /// Why the set cannot be installed into content (a folder of its name that is not an import's, a link), null: it can.
        public static string InstallProblem(string content, UnleashedEngineSoundSource s)
        {
            if (s.problem != null) return s.problem;
            string dir = Path.Combine(Root(content), s.set);
            try
            {
                if (Directory.Exists(Root(content)) && (File.GetAttributes(Root(content)) & FileAttributes.ReparsePoint) != 0) return Root(content) + " is a link: not written into";
                if (!Directory.Exists(dir)) return null;
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return dir + " is a link: not replaced";
                if (!File.Exists(ManifestOf(content, s.set))) return "A folder " + dir + " that this importer did not make is in the way (move it away to import)";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return e.Message; }
            return null;
        }

        public struct Progress { public string set; public int done, total; }

        /// Decodes and installs every set (worker thread). A cancel ends the set in progress with a "Cancelled" result, the rest are not tried.
        public static List<UnleashedEngineSoundResult> Import(List<UnleashedEngineSoundSource> sets, UnPak pak, string content, Action<Progress> progress, CancellationToken token)
        {
            var results = new List<UnleashedEngineSoundResult>();
            foreach (var s in sets)
            {
                var r = new UnleashedEngineSoundResult { set = s };
                results.Add(r);
                if (token.IsCancellationRequested) { r.error = "Cancelled"; break; }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string stage = null;
                try
                {
                    string why = InstallProblem(content, s);
                    if (why != null) throw new InvalidOperationException(why);
                    Directory.CreateDirectory(Root(content));
                    stage = Path.Combine(Root(content), ".ue-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(stage);
                    var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
                    files[AudFile] = s.audBytes;
                    int i = 0;
                    foreach (string e in s.sounds)
                    {
                        if (token.IsCancellationRequested) throw new OperationCanceledException();
                        progress?.Invoke(new Progress { set = s.set, done = i++, total = s.sounds.Count });
                        var pcm = Decode(pak.Read(e), out int rate);
                        string f = StemFile(e);
                        if (files.ContainsKey(f)) continue;
                        files[f] = WavBytes(pcm, rate);
                        r.samples++; r.seconds += pcm.Length / (double)rate;
                    }
                    files[SetFile] = Encoding.UTF8.GetBytes("{\n  \"format\": " + Format + ",\n  \"set\": \"" + s.set + "\",\n  \"name\": \"" + s.name + "\",\n  \"kind\": \"" + KindOf(s.set) +
                                                            "\",\n  \"source\": \"MX vs ATV Unleashed " + PakName + " " + s.aud.Replace("\\", "\\\\") + "\"\n}\n");
                    var manifest = new StringBuilder("{\n  \"format\": " + Format + ",\n  \"set\": \"" + s.set + "\",\n  \"files\": {");
                    bool first = true;
                    using (var sha = SHA256.Create())
                        foreach (var kv in files)
                        {
                            File.WriteAllBytes(Path.Combine(stage, kv.Key), kv.Value);
                            r.bytes += kv.Value.Length;
                            manifest.Append(first ? "\n" : ",\n").Append("    \"").Append(kv.Key).Append("\": \"")
                                    .Append(string.Concat(sha.ComputeHash(kv.Value).Select(x => x.ToString("x2", CultureInfo.InvariantCulture)))).Append('"');
                            first = false;
                        }
                    manifest.Append("\n  }\n}\n");
                    string dir = Path.Combine(Root(content), s.set), mf = ManifestOf(content, s.set);
                    // the manifest first (written beside, then moved over the old one): a set folder is never left without one
                    File.WriteAllText(mf + ".new", manifest.ToString());
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);   // (an import's own folder: InstallProblem refused any other, and links)
                    if (File.Exists(mf)) File.Delete(mf);
                    File.Move(mf + ".new", mf);
                    Directory.Move(stage, dir); stage = null;
                    r.ok = true; r.folder = dir;
                    progress?.Invoke(new Progress { set = s.set, done = s.sounds.Count, total = s.sounds.Count });
                }
                catch (OperationCanceledException) { r.error = "Cancelled"; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is InvalidOperationException) { r.error = e.Message; }
                finally
                {
                    if (stage != null) try { Directory.Delete(stage, true); } catch (Exception) { }
                    r.seconds = r.ok ? r.seconds : clock.Elapsed.TotalSeconds;
                }
                if (r.error == "Cancelled") break;
            }
            return results;
        }

        // ------------------------------------------------------------------------------------------------ the .aud

        /// The game's INI (ini.c): [section], key = value, ';' comments; sections and keys case-insensitive, the first of a repeated key wins.
        public sealed class Ini
        {
            readonly Dictionary<string, Dictionary<string, string>> s = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            public static Ini Parse(string text)
            {
                var ini = new Ini(); Dictionary<string, string> cur = null;
                foreach (string raw in text.Split('\n'))
                {
                    string line = raw.Trim();
                    int c = line.IndexOf(';'); if (c >= 0) line = line.Substring(0, c).Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == '[') { int e = line.IndexOf(']'); string n = (e > 0 ? line.Substring(1, e - 1) : line.Substring(1)).Trim(); if (!ini.s.TryGetValue(n, out cur)) ini.s[n] = cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); continue; }
                    int eq = line.IndexOf('='); if (eq <= 0 || cur == null) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (!cur.ContainsKey(k)) cur[k] = v;
                }
                return ini;
            }
            public bool Has(string section) => s.ContainsKey(section);
            public string Get(string section, string key) => s.TryGetValue(section, out var d) && d.TryGetValue(key, out var v) ? v : null;
            public int Int(string section, string key, int def) => int.TryParse(Get(section, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
            public float Float(string section, string key, float def) => float.TryParse(Get(section, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
            public bool Bool(string section, string key, bool def)
            {
                string v = Get(section, key); if (v == null) return def;
                if (string.Equals(v, "TRUE", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(v, "FALSE", StringComparison.OrdinalIgnoreCase)) return false;
                return int.TryParse(v, out int n) ? n != 0 : def;
            }
        }
    }
}
