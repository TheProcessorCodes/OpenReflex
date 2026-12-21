// The MX vs ATV Untamed engine sets the player imported (GAME LIBRARY > MX vs ATV UNTAMED > ENGINE SOUNDS, UntamedImport/UntamedEngineSounds),
// as the race finds them: <install>/UntamedEngineSounds/<SET>/ holding every recording as <name>.mp3 (the disc's MPEG stream) and set.json
//   {"format":1, "set":"450F", "name":"450F", "kind":"bike"|"atv", "source", optional "trim",
//    "states":[{"state":"gear1fast", "sound", "level", "waves":[{"file":"x.mp3", "samples":N}]}]}
// A four-wheeler's engine (an rpm-layered loop mix, EngineAudioMix) is a set with "model": "mix", "minRpm", "maxRpm" and
//   "loops":[{"file":"x.mp3", "samples":N, "rate":44100, "baseRpm":N, "keys":[[rpm, volume, pitch], ...]}] instead of states: it plays
//   through the engine pack player (EngineSoundPacks.MixPack, OriginalWorld/EnginePackPlayer), on any vehicle.
// What plays when is UntamedEngineMachine's (the recordings by the rules of Alive's engine); OriginalWorld/UntamedEngineAudio plays them:
// one event per recording state (ReflexAudioSet.BuildUntamedSet), each with a short fade in and out, an "End" sync point 80 ms before
// every recording's end and a PITCH parameter (PitchLow .. PitchHigh).
// Thread-safe (the list is built under a lock and never changed afterwards).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Reflex.Port.Json;
using Reflex.Port.Content.UntamedImport;

namespace Reflex.Port.Content
{
    public sealed class UntamedEngineSet
    {
        public const string IdPrefix = "untamed:";
        public string id = "";              // "untamed:<SET>": the engine-sound choice (EngineSoundPacks)
        public string set = "", name = "", kind = "", folder = "", source = "";
        public float trim = 1f;             // the calibration trim (set.json "trim", default 1)
        public sealed class State { public string state = ""; public float level = 1f; public string[] files = new string[0]; public int[] samples = new int[0]; }
        public readonly Dictionary<string, State> states = new Dictionary<string, State>(StringComparer.Ordinal);
        /// A four-wheeler's loop mix (set.json "model": "mix"): no states; its loops and rpm range instead. Plays on any vehicle.
        public bool Mix;
        public int minRpm, maxRpm;
        public sealed class Loop { public string file = ""; public int samples, rate = 44100, baseRpm; public float[] rpm = new float[0], volume = new float[0], pitch = new float[0]; }
        public readonly List<Loop> loops = new List<Loop>();
        public string Title => "UNTAMED " + (string.IsNullOrEmpty(name) ? set : name).ToUpperInvariant();
        /// The ATV's engine (plays on ATVs only, as an Alive ATV set; every other set is a motocross bike's).
        public bool Atv => string.Equals(kind, "atv", StringComparison.OrdinalIgnoreCase);
        /// The FMOD-style project name its events live under in the sound player ("untamed_450f").
        public string Project => "untamed_" + set.ToLowerInvariant();
        public string EventOf(string state) => states.ContainsKey(state) ? Project + "/states/" + state : "";

        /// The sync point every recording carries EndLead seconds before its end: the player restarts it or moves on, crossfaded.
        public const string EndMarker = "End";
        public const float EndLead = 0.08f;
        /// Every event's fades (a state change is a crossfade, as an Alive set's events).
        public const int FadeInMs = 40, FadeOutMs = 90;
        /// The events' pitch parameter (0 .. 1: the engine's revs in the idle .. limiter range) and the pitch at its ends; PitchNeutral is
        /// the value at which a recording plays at its own pitch (the idle, the revs, the decels, the air).
        public const string PitchParam = "PITCH";
        public const float PitchLow = 0.92f, PitchHigh = 1.07f;
        public static readonly float PitchNeutral = (float)(-Math.Log(PitchLow) / (Math.Log(PitchHigh) - Math.Log(PitchLow)));
        /// The limiter, air and landing recordings are mastered 2 to 3 dB over the pulling ones (measured: -4.5 against -7 dB RMS): their trim.
        public static float StateTrim(string state) => state == "enterpanic" || state == "panicloop" || state == "enterair" || state == "landing" ? 0.75f : 1f;
    }

    public static class UntamedEngineSets
    {
        public const string FolderName = UntamedEngineSounds.Folder;
        static readonly object s_lock = new object();
        static List<UntamedEngineSet> s_sets;
        /// Bumped by Refresh (callers that cache what they derived from All compare it).
        public static int Version { get; private set; }

#if UNITY_5_3_OR_NEWER
        /// <install>/UntamedEngineSounds (the test hook's folder when set), or null without an install.
        public static string Folder
        {
            get
            {
                string env = Environment.GetEnvironmentVariable(UntamedEngineSounds.TestFolderEnv);
                if (!string.IsNullOrEmpty(env)) return env;
                string dir = ReflexInstall.Dir; return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FolderName);
            }
        }
        /// Every installed set (cached; Refresh rescans).
        public static IReadOnlyList<UntamedEngineSet> All
        {
            get
            {
                lock (s_lock)
                {
                    if (s_sets != null) return s_sets;
                    var problems = new List<string>();
                    try { s_sets = Scan(Folder, problems); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { s_sets = new List<UntamedEngineSet>(); problems.Add("scan: " + e.Message); }
                    foreach (var s in s_sets) UnityEngine.Debug.Log($"[UntamedEngineSets] {s.id}: {s.Title} ({s.states.Count} states) in {s.folder}");
                    foreach (var p in problems) UnityEngine.Debug.LogWarning("[UntamedEngineSets] " + p);
                    return s_sets;
                }
            }
        }
#else
        public static string Folder { get; set; }
        public static IReadOnlyList<UntamedEngineSet> All { get { lock (s_lock) return s_sets ?? (s_sets = Scan(Folder)); } }
#endif
        public static void Refresh() { lock (s_lock) { s_sets = null; Version++; } }

        /// The set of a choice id ("untamed:<SET>", case-insensitive); null when it is not installed.
        public static UntamedEngineSet Find(string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith(UntamedEngineSet.IdPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            var all = All;
            for (int i = 0; i < all.Count; i++) if (string.Equals(all[i].id, id, StringComparison.OrdinalIgnoreCase)) return all[i];
            return null;
        }

        /// The sets in folder (each sub-folder that reads as one), in the importer's order; staging folders (".ux-*") and links are skipped.
        public static List<UntamedEngineSet> Scan(string folder, List<string> problems = null)
        {
            var list = new List<UntamedEngineSet>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
            var dirs = Directory.GetDirectories(folder);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string leaf = Path.GetFileName(dir);
                if (leaf.StartsWith(".", StringComparison.Ordinal)) continue;
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) { problems?.Add(leaf + ": a link, not read"); continue; }
                    var s = Read(dir);
                    if (list.Exists(o => string.Equals(o.set, s.set, StringComparison.OrdinalIgnoreCase))) { problems?.Add(leaf + ": set " + s.set + " is there twice"); continue; }
                    list.Add(s);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is FormatException) { problems?.Add(leaf + ": " + e.Message); }
            }
            list.Sort((a, b) => UntamedEngineSounds.OrderOf(a.set).CompareTo(UntamedEngineSounds.OrderOf(b.set)));
            return list;
        }

        /// One set folder; InvalidDataException / FileNotFoundException when it is not a complete set.
        public static UntamedEngineSet Read(string dir)
        {
            string json = Path.Combine(dir, UntamedEngineSounds.SetFile);
            if (!File.Exists(json)) throw new FileNotFoundException("no " + UntamedEngineSounds.SetFile);
            var j = J.Parse(File.ReadAllText(json, Encoding.UTF8));
            if (!j.IsObject || !j["format"].IsInteger || j["format"].Int != UntamedEngineSounds.Format) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": \"format\" is not " + UntamedEngineSounds.Format);
            string set = (j["set"].String ?? "").Trim();
            if (set.Length == 0) set = Path.GetFileName(dir);
            if (set.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || set.Contains("..") || set.Contains("/")) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": bad set name " + set);
            var s = new UntamedEngineSet
            {
                id = UntamedEngineSet.IdPrefix + set, set = set, name = (j["name"].String ?? "").Trim(), kind = (j["kind"].String ?? "").Trim(), folder = dir,
                source = j["source"].String ?? "", trim = j["trim"].IsFinite && j["trim"].Number > 0 ? (float)j["trim"].Number : 1f,
            };
            if (string.Equals(j["model"].String, UntamedEngineSounds.MixModel, StringComparison.Ordinal)) return ReadMix(s, j, dir);
            foreach (var st in j["states"])
            {
                if (!st.IsObject) continue;
                string name = (st["state"].String ?? "").Trim();
                if (Array.IndexOf(UntamedEngineSounds.States, name) < 0 || s.states.ContainsKey(name)) continue;
                var files = new List<string>(); var samples = new List<int>();
                foreach (var w in st["waves"])
                {
                    string f = w.IsObject ? (w["file"].String ?? "") : "";
                    if (f.Length == 0 || f.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || f.Contains("..")) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": bad file name in " + name);
                    if (!File.Exists(Path.Combine(dir, f))) throw new FileNotFoundException(f + " is missing");
                    files.Add(f); samples.Add(w["samples"].IsInteger ? Math.Max(0, w["samples"].Int) : 0);
                }
                if (files.Count == 0) continue;
                s.states[name] = new UntamedEngineSet.State
                {
                    state = name, level = st["level"].IsFinite && st["level"].Number > 0 ? (float)Math.Min(2.0, st["level"].Number) : 1f,
                    files = files.ToArray(), samples = samples.ToArray(),
                };
            }
            if (!s.states.ContainsKey("idle")) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": no idle state");
            return s;
        }

        // a mix set's loops (see the header)
        static UntamedEngineSet ReadMix(UntamedEngineSet s, J j, string dir)
        {
            s.Mix = true;
            s.minRpm = j["minRpm"].IsInteger ? Math.Max(0, j["minRpm"].Int) : 0; s.maxRpm = j["maxRpm"].IsInteger ? j["maxRpm"].Int : 0;
            if (s.maxRpm <= s.minRpm || s.maxRpm > 100000) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": no rpm range");
            foreach (var w in j["loops"])
            {
                if (!w.IsObject) continue;
                string f = w["file"].String ?? "";
                if (f.Length == 0 || f.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || f.Contains("..")) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": bad file name in a loop");
                if (!File.Exists(Path.Combine(dir, f))) throw new FileNotFoundException(f + " is missing");
                var rpm = new List<float>(); var vol = new List<float>(); var pit = new List<float>();
                foreach (var k in w["keys"])
                {
                    if (!k.IsArray || k.Count < 3 || !k[0].IsFinite || !k[1].IsFinite || !k[2].IsFinite) continue;
                    if (rpm.Count > 0 && k[0].Number < rpm[rpm.Count - 1]) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": " + f + ": keys out of rpm order");
                    rpm.Add((float)k[0].Number); vol.Add((float)Math.Max(0, Math.Min(2, k[1].Number))); pit.Add((float)Math.Max(0.05, Math.Min(4, k[2].Number)));
                }
                if (rpm.Count == 0) continue;
                s.loops.Add(new UntamedEngineSet.Loop
                {
                    file = f, samples = w["samples"].IsInteger ? Math.Max(0, w["samples"].Int) : 0, rate = w["rate"].IsInteger && w["rate"].Int >= 8000 ? w["rate"].Int : 44100,
                    baseRpm = w["baseRpm"].IsInteger ? w["baseRpm"].Int : 0, rpm = rpm.ToArray(), volume = vol.ToArray(), pitch = pit.ToArray(),
                });
            }
            if (s.loops.Count == 0) throw new InvalidDataException(UntamedEngineSounds.SetFile + ": no loops");
            return s;
        }
    }
}
