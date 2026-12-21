// MX vs ATV Untamed (Xbox 360): the bikes', the ATV's and the four-wheelers' engine sounds, imported as GARAGE > ENGINE SOUND choices
// ("UNTAMED 450F", "UNTAMED TROPHY TRUCK").
//   the disc   Database/EngineAudioState.xenon.{database,package} (beside the stadium levels):
//              EngineAudioState (bxml)   <vehicles> with one child per engine (ATV_450_4s, MX_BIKE_125_2s, MX_BIKE_250_2s, MX_BIKE_250_4s,
//                                        MX_BIKE_450_4s; MX_BIKE_50_4s, RHINO and "bike" repeat the 450's or the ATV's and are not offered),
//                                        each with one child per engine state naming a sound: idle, rev, gear1fast .. gear5slow, decel,
//                                        lowdecel, sustain0, sustain1, enterpanic, panicloop, enterair, landing, flooding, choke, accel_half,
//                                        sustain_half (attribute level: the state's volume)
//              <name> (sound)            a BXML <Asset><Sound><Track type><Item type="sounddat" assetName>: the recordings one is picked from
//              <name> (sounddat)         a 72-byte big-endian header (1, 1, sample rate 44100, channels 1, bits 16, the stream's bytes, ...,
//                                        at 0x2c the length in seconds as a float) and a plain MPEG-1 Layer III stream, as the soundtrack's
//   a set      <content>/UntamedEngineSounds/<SET>/ with every recording as <name>.mp3 (the disc's stream, unchanged: the game's sound player
//              decodes MP3 as it does Reflex's own engine banks) and set.json (the states, their recordings and lengths), and beside it
//              <SET>.import.json (the files' SHA-256). Untamed's engine is the forerunner of Reflex's: the same states under other names, so
//              a set plays through Reflex's own engine emitter (OriginalWorld/OriginalEngineAudio, UntamedEngineSets).
//   the four-wheelers  Database/EngineAudioMix.xenon.{database,package}: the trucks', buggies', sand rail's, golf cart's and Rhino's engines
//              are not states but an rpm-layered loop mix:
//              EngineSoundEmitter (bxml) one child per engine (MonsterTruck, ATV, MX, TrophyTruck, OffroadBuggy, OffroadGolfCart, SandRail,
//                                        Rhino; ATV has no loops and MX repeats Rhino's: not offered), each with a Header (MinRPM, MaxRPM,
//                                        NumberEngineLoops, OriginalSampleRate 32000, ...) and Loop1 .. LoopN (FileName: a sounddat;
//                                        BaseRPM; NumberOfKeys; then that many RPM, Volume, Rate triples: the loop's volume and its playback
//                                        rate offset (Hz from OriginalSampleRate: 0 = its own pitch) at that rpm, linear between keys;
//                                        children past NumberEngineLoops / NumberOfKeys are editor leftovers and not used)
//              <name> (sounddat)         as above (MT_1000_02 is 32 kHz)
//              a mix set is written as the bike sets are, with "model": "mix" and its loops in set.json instead of states; it plays
//              through the engine pack player (OriginalWorld/EnginePackPlayer) as an MX Bikes pack does, on any vehicle.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// One recording of a state: the sounddat's name, its file in the set's folder and its length in samples (44.1 kHz).
    public sealed class UntamedEngineWave { public string asset = "", file = ""; public int samples; }

    /// One engine state of a set: Untamed's state name ("gear2fast"), the sound it names, its volume and its recordings.
    public sealed class UntamedEngineState
    {
        public string state = "", sound = ""; public float level = 1f;
        public readonly List<UntamedEngineWave> waves = new List<UntamedEngineWave>();
    }

    /// One loop of a mix engine (EngineAudioMix): its recording and the keys over the engine's rpm.
    public sealed class UntamedEngineLoop
    {
        public string asset = "", file = ""; public int samples, rate = 44100, baseRpm;
        public float[] rpm = new float[0], volume = new float[0], pitch = new float[0];   // pitch: a playback rate ratio (1 = its own pitch)
    }

    /// An engine set found on the disc.
    public sealed class UntamedEngineSoundSource
    {
        public string set = "";                      // "450F": the folder's name and the choice id's tail
        public string name = "";                     // "450F": the menus' "UNTAMED 450F"
        public string kind = "";                     // "bike" | "atv" | "truck" | "buggy" | "utv" | "cart"
        public string vehicle = "";                  // the disc's engine name (MX_BIKE_450_4s, TrophyTruck)
        public string level = UntamedEngineSounds.Level;   // the database it is read from (EngineAudioState, or EngineAudioMix for a mix)
        public bool Mix => level == UntamedEngineSounds.MixLevel;
        public int minRpm, maxRpm;                   // a mix engine's rpm range (its Header)
        public readonly List<UntamedEngineLoop> loops = new List<UntamedEngineLoop>();
        public readonly List<UntamedEngineState> states = new List<UntamedEngineState>();
        public readonly List<string> missing = new List<string>();   // sounds / recordings the package does not hold
        public int recordings; public double seconds; public long bytes;
        public bool installed;                       // imported before (set by the caller: Installed)
        public string problem;                       // why it cannot be imported (null: it can)
        public bool Importable => problem == null;
        public string Label => ("UNTAMED " + name + " ENGINE  ·  " + (Mix ? kind : kind == "atv" ? "ATV" : name.EndsWith("F", StringComparison.Ordinal) ? "four-stroke" : "two-stroke")).ToUpperInvariant();
    }

    public sealed class UntamedEngineSoundResult
    {
        public UntamedEngineSoundSource set; public bool ok; public string error, folder;
        public int recordings; public long bytes; public double seconds;
    }

    /// The engine sounds of the scan's sources.
    public sealed class UntamedEngineSoundsFound
    {
        public Volume volume; public string directory = "";
        public string problem;                       // why nothing can be imported (null: the sets below)
        public readonly List<UntamedEngineSoundSource> sets = new List<UntamedEngineSoundSource>();
    }

    public static class UntamedEngineSounds
    {
        public const string Folder = "UntamedEngineSounds", Level = "EngineAudioState", MixLevel = "EngineAudioMix", MixTable = "EngineSoundEmitter", SetFile = "set.json";
        public const string MixModel = "mix";
        public const int Format = 1, Header = 72, Rate = 44100;
        /// Test hook: the folder the sets are read from and written to instead of <install>/UntamedEngineSounds.
        public const string TestFolderEnv = "REFLEX_UNTAMED_SOUNDS_DIR";

        /// The disc's engines that are offered: (the disc's name, the set, the menu name, the kind).
        public static readonly (string vehicle, string set, string name, string kind)[] Sets =
        {
            ("MX_BIKE_125_2s", "125", "125", "bike"),
            ("MX_BIKE_250_2s", "250", "250", "bike"),
            ("MX_BIKE_250_4s", "250F", "250F", "bike"),
            ("MX_BIKE_450_4s", "450F", "450F", "bike"),
            ("ATV_450_4s", "ATV450", "ATV 450", "atv"),
        };
        /// The disc's mix engines that are offered (EngineAudioMix's EngineSoundEmitter): (the emitter, the set, the menu name, the kind).
        public static readonly (string vehicle, string set, string name, string kind)[] MixSets =
        {
            ("TrophyTruck", "TROPHYTRUCK", "Trophy Truck", "truck"),
            ("OffroadBuggy", "BUGGY", "Buggy", "buggy"),
            ("SandRail", "SANDRAIL", "Sand Rail", "buggy"),
            ("MonsterTruck", "MONSTERTRUCK", "Monster Truck", "truck"),
            ("Rhino", "RHINO", "Rhino", "utv"),
            ("OffroadGolfCart", "GOLFCART", "Golf Cart", "cart"),
        };
        /// Every set in menu order (the bikes', then the mix engines').
        public static int OrderOf(string set)
        {
            int i = Array.FindIndex(Sets, x => string.Equals(x.set, set, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return i;
            i = Array.FindIndex(MixSets, x => string.Equals(x.set, set, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? 99 : Sets.Length + i;
        }
        /// Untamed's state names (the children of an engine in EngineAudioState).
        public static readonly string[] States =
        {
            "idle", "rev", "gear1fast", "gear1slow", "gear2fast", "gear2slow", "gear3fast", "gear3slow", "gear4fast", "gear4slow", "gear5fast", "gear5slow",
            "decel", "lowdecel", "sustain0", "sustain1", "enterpanic", "panicloop", "enterair", "landing", "flooding", "choke", "accel_half", "sustain_half",
        };

        // ------------------------------------------------------------------------------------------------ the scan

        static string PathOf(string dir, string suffix, string level = Level) => (dir.Length == 0 ? "" : dir + "/") + level + ".xenon." + suffix;
        static bool Has(Volume v, string dir, string level) => v.Find(PathOf(dir, "database", level)) != null && v.Find(PathOf(dir, "package", level)) != null;

        /// The sets in one Database folder; null when it has neither the EngineAudioState nor the EngineAudioMix files.
        public static UntamedEngineSoundsFound Find(Volume v, string dir, CancellationToken cancel = default)
        {
            bool states = Has(v, dir, Level), mix = Has(v, dir, MixLevel);
            if (!states && !mix) return null;
            var r = new UntamedEngineSoundsFound { volume = v, directory = dir };
            try
            {
                if (states) FindStates(r, v, dir, cancel);
                if (mix) FindMix(r, v, dir, cancel);
                r.sets.Sort((a, b) => OrderOf(a.set).CompareTo(OrderOf(b.set)));
                if (r.sets.Count == 0) r.problem = "no engine is in the disc's engine tables";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (e is UxException || e is AliveImportException || e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is ArgumentException || e is IndexOutOfRangeException)
            {
                r.sets.Clear(); r.problem = "the engine sounds can't be read: " + e.Message;
            }
            return r;
        }

        // the bikes' and the ATV's state engines (EngineAudioState)
        static void FindStates(UntamedEngineSoundsFound r, Volume v, string dir, CancellationToken cancel)
        {
            {
                var disc = Open(v, dir, Level, cancel);
                var byName = new Dictionary<(string, string), UxDiscAsset>();
                foreach (var a in disc.assets) byName[(a.type, a.name)] = a;
                UxBin.Require(byName.TryGetValue(("bxml", Level), out var table), "the engine table (" + Level + ") is not in the package");
                var t = new UxBxml(disc.Read(table, cancel));
                var sounds = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // a sound's recordings, read once
                foreach (int n in t.Children(0))
                {
                    string vehicle = t.Name(n);
                    int k = Array.FindIndex(Sets, x => x.vehicle == vehicle);
                    if (k < 0 || r.sets.Any(x => x.vehicle == vehicle)) continue;
                    var s = new UntamedEngineSoundSource { set = Sets[k].set, name = Sets[k].name, kind = Sets[k].kind, vehicle = vehicle };
                    var counted = new HashSet<string>(StringComparer.Ordinal);
                    foreach (int c in t.Children(n))
                    {
                        string state = t.Name(c);
                        if (Array.IndexOf(States, state) < 0 || s.states.Any(x => x.state == state)) continue;
                        string sound = (t.NodeValue(c) as string ?? "").Trim();
                        if (sound.Length == 0) continue;
                        var st = new UntamedEngineState { state = state, sound = sound, level = Level01(t.Attr(c, "level")) };
                        if (!sounds.TryGetValue(sound, out var items))
                        {
                            items = new List<string>();
                            if (byName.TryGetValue(("sound", sound), out var sa))
                            {
                                var sb = new UxBxml(disc.Read(sa, cancel));
                                Collect(sb, 0, items);
                            }
                            sounds[sound] = items;
                        }
                        if (items.Count == 0) { s.missing.Add(sound); continue; }
                        foreach (string asset in items)
                        {
                            if (!byName.TryGetValue(("sounddat", asset), out var da)) { s.missing.Add(asset); continue; }
                            if (st.waves.Any(w => w.asset == asset)) continue;
                            st.waves.Add(new UntamedEngineWave { asset = asset, file = FileOf(asset) });
                            if (counted.Add(asset)) { s.recordings++; s.bytes += Math.Max(0, da.size - Header); }
                        }
                        if (st.waves.Count > 0) s.states.Add(st);
                    }
                    if (!s.states.Any(x => x.state == "idle")) s.problem = "the disc's " + vehicle + " engine has no idle recording";
                    r.sets.Add(s);
                }
            }
        }

        // the four-wheelers' loop mixes (EngineAudioMix's EngineSoundEmitter)
        static void FindMix(UntamedEngineSoundsFound r, Volume v, string dir, CancellationToken cancel)
        {
            var disc = Open(v, dir, MixLevel, cancel);
            var byName = new Dictionary<(string, string), UxDiscAsset>();
            foreach (var a in disc.assets) byName[(a.type, a.name)] = a;
            UxBin.Require(byName.TryGetValue(("bxml", MixTable), out var table), "the engine mix table (" + MixTable + ") is not in the package");
            var t = new UxBxml(disc.Read(table, cancel));
            foreach (int e in t.Children(0))
            {
                string vehicle = t.Name(e);
                int k = Array.FindIndex(MixSets, x => x.vehicle == vehicle);
                if (k < 0 || r.sets.Any(x => x.vehicle == vehicle)) continue;
                var s = new UntamedEngineSoundSource { set = MixSets[k].set, name = MixSets[k].name, kind = MixSets[k].kind, vehicle = vehicle, level = MixLevel };
                int h = t.Find(e, "Header");
                if (h < 0) { s.problem = "the disc's " + vehicle + " engine has no header"; r.sets.Add(s); continue; }
                s.minRpm = (int)Num(t, t.Find(h, "MinRPM"), 0); s.maxRpm = (int)Num(t, t.Find(h, "MaxRPM"), 0);
                double baseRate = Num(t, t.Find(h, "OriginalSampleRate"), 32000);
                int count = (int)Num(t, t.Find(h, "NumberEngineLoops"), 0);
                if (baseRate < 8000) baseRate = 32000;
                var counted = new HashSet<string>(StringComparer.Ordinal);
                for (int n = 1; n <= count; n++)
                {
                    int l = t.Find(e, "Loop" + n);
                    if (l < 0) { s.missing.Add("Loop" + n); continue; }
                    int f = t.Find(l, "FileName");
                    string asset = f < 0 ? "" : (t.NodeValue(f) as string ?? "").Trim();
                    if (asset.Length == 0 || !byName.TryGetValue(("sounddat", asset), out var da)) { s.missing.Add(asset.Length == 0 ? "Loop" + n : asset); continue; }
                    var loop = new UntamedEngineLoop { asset = asset, file = FileOf(asset), baseRpm = (int)Num(t, t.Find(l, "BaseRPM"), 0) };
                    // the keys: the first NumberOfKeys (RPM, Volume, Rate) triples in order
                    int keys = (int)Num(t, t.Find(l, "NumberOfKeys"), 0);
                    var rpm = new List<float>(); var vol = new List<float>(); var pit = new List<float>();
                    double cr = double.NaN, cv = double.NaN;
                    foreach (int c in t.Children(l))
                    {
                        if (rpm.Count >= keys) break;
                        string nm = t.Name(c);
                        if (nm == "RPM") cr = Num(t, c, double.NaN);
                        else if (nm == "Volume") cv = Num(t, c, double.NaN);
                        else if (nm == "Rate")
                        {
                            double rate = Num(t, c, 0);
                            if (!double.IsNaN(cr) && !double.IsNaN(cv))
                            {
                                rpm.Add((float)cr); vol.Add((float)Math.Max(0, Math.Min(2, cv)));
                                pit.Add((float)Math.Max(0.05, Math.Min(4, (baseRate + rate) / baseRate)));
                            }
                            cr = cv = double.NaN;
                        }
                    }
                    if (rpm.Count == 0) { s.missing.Add(asset + " (no keys)"); continue; }
                    // keys in rpm order (the editor keeps them so; a stray one out of order would break the interpolation)
                    var order = Enumerable.Range(0, rpm.Count).OrderBy(i => rpm[i]).ToArray();
                    loop.rpm = order.Select(i => rpm[i]).ToArray(); loop.volume = order.Select(i => vol[i]).ToArray(); loop.pitch = order.Select(i => pit[i]).ToArray();
                    s.loops.Add(loop);
                    if (counted.Add(asset)) { s.recordings++; s.bytes += Math.Max(0, da.size - Header); }
                }
                if (s.loops.Count == 0) s.problem = "the disc's " + vehicle + " engine has no loops";
                else if (s.maxRpm <= s.minRpm) s.problem = "the disc's " + vehicle + " engine has no rpm range";
                r.sets.Add(s);
            }
        }

        static double Num(UxBxml t, int n, double missing)
        {
            if (n < 0) return missing;
            var o = t.NodeValue(n);
            if (o is long l) return l;
            if (o is double d) return double.IsNaN(d) || double.IsInfinity(d) ? missing : d;
            if (o is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
            return missing;
        }

        static UxDiscLevel Open(Volume v, string dir, string level, CancellationToken cancel) =>
            new UxDiscLevel(v, dir, null, new UxLevelRow(level, "engine", "", "", "MX vs ATV Untamed engine sounds", "", "", ""), cancel) { CacheBytes = 0 };

        static float Level01(object o)
        {
            if (o is string s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return Math.Max(0f, Math.Min(2f, f));
            if (o is long l) return Math.Max(0f, Math.Min(2f, l));
            if (o is double d) return (float)Math.Max(0, Math.Min(2, d));
            return 1f;
        }

        // every <Item type="sounddat" assetName> below a node
        static void Collect(UxBxml b, int n, List<string> into)
        {
            if (b.Name(n) == "Item" && string.Equals(b.AttrStr(n, "type"), "sounddat", StringComparison.OrdinalIgnoreCase))
            {
                string a = b.AttrStr(n, "assetName");
                if (!string.IsNullOrEmpty(a) && !into.Contains(a)) into.Add(a);
            }
            foreach (int c in b.Children(n)) Collect(b, c, into);
        }

        /// A recording's file name in the set's folder: the asset's name, lower case, with only [a-z0-9_-] kept.
        public static string FileOf(string asset)
        {
            var sb = new StringBuilder();
            foreach (char ch in asset.ToLowerInvariant()) sb.Append(ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '_' || ch == '-' ? ch : '_');
            return sb.ToString() + ".mp3";
        }

        // ------------------------------------------------------------------------------------------------ a recording

        /// A sounddat as the disc has it -> the MP3 stream in it, its length in samples and its sample rate (the header checked: 44.1 or
        /// 32 kHz mono 16 bit, the stream's length; an MPEG-1 Layer III stream of whole frames to its last byte, all at the first frame's
        /// rate: that is the recording's rate, the header's may differ -- MT_1000_02 says 32 kHz and is a 44.1 kHz stream).
        public static ArraySegment<byte> Stream(byte[] d, string name, out int samples) => Stream(d, name, out samples, out _);
        public static ArraySegment<byte> Stream(byte[] d, string name, out int samples, out int rate)
        {
            UxBin.Require(d != null && d.Length > Header + 4, name + ": too short to be a recording");
            uint U(int p) => (uint)(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
            UxBin.Require(U(0) == 1 && (U(8) == 44100 || U(8) == 32000) && U(12) == 1 && U(16) == 16, name + ": not an engine recording of the supported disc (its header)");
            int srBits = d[Header + 2] & 0x0C;
            rate = srBits == 0x00 ? 44100 : srBits == 0x08 ? 32000 : srBits == 0x04 ? 48000 : 0;
            UxBin.Require(rate > 0, name + ": not an MP3 stream at byte " + Header);
            UxBin.Require(U(20) == d.Length - Header, name + ": the stream's length does not match");
            int frames = 0;
            int[] kbps = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
            for (int p = Header; p < d.Length;)
            {
                UxBin.Require(p + 4 <= d.Length && d[p] == 0xFF && (d[p + 1] & 0xFE) == 0xFA && (d[p + 2] & 0x0C) == srBits, name + ": not an MP3 stream at byte " + p);
                int br = d[p + 2] >> 4; UxBin.Require(br > 0 && br < 15, name + ": an MP3 frame without a bit rate at byte " + p);
                p += 144000 * kbps[br] / rate + (d[p + 2] >> 1 & 1);
                UxBin.Require(p <= d.Length, name + ": the MP3 stream ends inside a frame");
                frames++;
            }
            UxBin.Require(frames > 0, name + ": an empty stream");
            // the header's length (seconds, a float) is the recording's before it was encoded; the stream holds whole frames of 1152 samples
            float seconds = BitConverter.ToSingle(new[] { d[0x2f], d[0x2e], d[0x2d], d[0x2c] }, 0);
            int coded = frames * 1152, stated = seconds > 0f && seconds < 600f ? (int)Math.Round(seconds * rate) : coded;
            samples = Math.Min(coded, stated);
            return new ArraySegment<byte>(d, Header, d.Length - Header);
        }

        // ------------------------------------------------------------------------------------------------ the install

        public static string Root(string content) => Path.Combine(content, Folder);
        static string ManifestOf(string content, string set) => Path.Combine(Root(content), set + ".import.json");

        /// Whether the set is installed by this importer at the current format.
        public static bool Installed(string content, UntamedEngineSoundSource s)
        {
            try
            {
                string m = ManifestOf(content, s.set), dir = Path.Combine(Root(content), s.set);
                if (!File.Exists(m) || !Directory.Exists(dir)) return false;
                return File.ReadAllText(m).Contains("\"format\": " + Format + ",") && File.Exists(Path.Combine(dir, SetFile));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        /// Why the set cannot be installed into content (a folder of its name that is not an import's, a link), null: it can.
        public static string InstallProblem(string content, UntamedEngineSoundSource s)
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

        static string F(float f) => f.ToString("0.####", CultureInfo.InvariantCulture);
        /// A mix set's part of set.json: "model": "mix", its rpm range and its loops with their keys ([rpm, volume, pitch] each).
        static void WriteLoops(StringBuilder json, UntamedEngineSoundSource s)
        {
            json.Append(",\n  \"model\": ").Append(Q(MixModel)).Append(",\n  \"minRpm\": ").Append(s.minRpm.ToString(CultureInfo.InvariantCulture))
                .Append(",\n  \"maxRpm\": ").Append(s.maxRpm.ToString(CultureInfo.InvariantCulture)).Append(",\n  \"loops\": [");
            for (int k = 0; k < s.loops.Count; k++)
            {
                var l = s.loops[k];
                json.Append(k == 0 ? "\n" : ",\n").Append("    { \"file\": ").Append(Q(l.file)).Append(", \"samples\": ").Append(l.samples.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"rate\": ").Append(l.rate.ToString(CultureInfo.InvariantCulture)).Append(", \"baseRpm\": ").Append(l.baseRpm.ToString(CultureInfo.InvariantCulture)).Append(", \"keys\": [");
                for (int m = 0; m < l.rpm.Length; m++) json.Append(m == 0 ? "" : ", ").Append('[').Append(F(l.rpm[m])).Append(", ").Append(F(l.volume[m])).Append(", ").Append(F(l.pitch[m])).Append(']');
                json.Append("] }");
            }
            json.Append("\n  ]");
        }

        static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        /// Installs every set (worker thread). A cancel ends the set in progress with a "Cancelled" result, the rest are not tried.
        public static List<UntamedEngineSoundResult> Import(UntamedEngineSoundsFound found, List<UntamedEngineSoundSource> sets, string content, Action<Progress> progress, CancellationToken token)
        {
            var results = new List<UntamedEngineSoundResult>();
            var discs = new Dictionary<string, (UxDiscLevel disc, Dictionary<string, UxDiscAsset> dats)>(StringComparer.Ordinal);   // by database
            foreach (var s in sets)
            {
                var r = new UntamedEngineSoundResult { set = s };
                results.Add(r);
                if (token.IsCancellationRequested) { r.error = "Cancelled"; break; }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string stage = null;
                try
                {
                    string why = InstallProblem(content, s);
                    if (why != null) throw new InvalidOperationException(why);
                    if (!discs.TryGetValue(s.level, out var opened))
                    {
                        var dl = Open(found.volume, found.directory, s.level, token);
                        var dd = new Dictionary<string, UxDiscAsset>(StringComparer.Ordinal);
                        foreach (var a in dl.assets) if (a.type == "sounddat") dd[a.name] = a;
                        discs[s.level] = opened = (dl, dd);
                    }
                    var (disc, dats) = opened;
                    Directory.CreateDirectory(Root(content));
                    stage = Path.Combine(Root(content), ".ux-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(stage);
                    var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
                    var length = new Dictionary<string, int>(StringComparer.Ordinal);
                    var rates = new Dictionary<string, int>(StringComparer.Ordinal);
                    int i = 0;
                    foreach (var lp in s.loops)
                    {
                        if (token.IsCancellationRequested) throw new OperationCanceledException();
                        if (length.TryGetValue(lp.file, out int known)) { lp.samples = known; lp.rate = rates[lp.file]; continue; }
                        progress?.Invoke(new Progress { set = s.set, done = i++, total = s.recordings });
                        if (!dats.TryGetValue(lp.asset, out var da)) throw new InvalidDataException(lp.asset + " is not in the disc's engine sounds");
                        var seg = Stream(disc.Read(da, token), lp.asset, out int samples, out int rate);
                        var mp3 = new byte[seg.Count]; Buffer.BlockCopy(seg.Array, seg.Offset, mp3, 0, seg.Count);
                        files[lp.file] = mp3; length[lp.file] = lp.samples = samples; rates[lp.file] = lp.rate = rate;
                        r.recordings++; r.seconds += samples / (double)rate;
                    }
                    foreach (var st in s.states)
                        foreach (var w in st.waves)
                        {
                            if (token.IsCancellationRequested) throw new OperationCanceledException();
                            if (length.TryGetValue(w.file, out int known)) { w.samples = known; continue; }
                            progress?.Invoke(new Progress { set = s.set, done = i++, total = s.recordings });
                            if (!dats.TryGetValue(w.asset, out var da)) throw new InvalidDataException(w.asset + " is not in the disc's engine sounds");
                            var seg = Stream(disc.Read(da, token), w.asset, out int samples);
                            var mp3 = new byte[seg.Count]; Buffer.BlockCopy(seg.Array, seg.Offset, mp3, 0, seg.Count);
                            files[w.file] = mp3; length[w.file] = w.samples = samples;
                            r.recordings++; r.seconds += samples / (double)Rate;
                        }
                    var json = new StringBuilder("{\n  \"format\": " + Format + ",\n  \"set\": " + Q(s.set) + ",\n  \"name\": " + Q(s.name) + ",\n  \"kind\": " + Q(s.kind) +
                                                 ",\n  \"source\": " + Q("MX vs ATV Untamed (Xbox 360) " + s.level + " " + s.vehicle));
                    if (s.Mix) WriteLoops(json, s); else json.Append(",\n  \"states\": [");
                    for (int k = 0; k < s.states.Count && !s.Mix; k++)
                    {
                        var st = s.states[k];
                        json.Append(k == 0 ? "\n" : ",\n").Append("    { \"state\": ").Append(Q(st.state)).Append(", \"sound\": ").Append(Q(st.sound)).Append(", \"level\": ")
                            .Append(st.level.ToString("0.###", CultureInfo.InvariantCulture)).Append(", \"waves\": [");
                        for (int m = 0; m < st.waves.Count; m++)
                            json.Append(m == 0 ? "" : ", ").Append("{ \"file\": ").Append(Q(st.waves[m].file)).Append(", \"samples\": ").Append(st.waves[m].samples.ToString(CultureInfo.InvariantCulture)).Append(" }");
                        json.Append("] }");
                    }
                    json.Append(s.Mix ? "\n}\n" : "\n  ]\n}\n");
                    files[SetFile] = Encoding.UTF8.GetBytes(json.ToString());
                    var manifest = new StringBuilder("{\n  \"format\": " + Format + ",\n  \"set\": " + Q(s.set) + ",\n  \"files\": {");
                    bool first = true;
                    using (var sha = SHA256.Create())
                        foreach (var kv in files)
                        {
                            File.WriteAllBytes(Path.Combine(stage, kv.Key), kv.Value);
                            r.bytes += kv.Value.Length;
                            manifest.Append(first ? "\n" : ",\n").Append("    ").Append(Q(kv.Key)).Append(": \"")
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
                    progress?.Invoke(new Progress { set = s.set, done = s.recordings, total = s.recordings });
                }
                catch (OperationCanceledException) { r.error = "Cancelled"; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is InvalidOperationException || e is UxException || e is AliveImportException)
                { r.error = e.Message; }
                finally
                {
                    if (stage != null) try { Directory.Delete(stage, true); } catch (Exception) { }
                    r.seconds = r.ok ? r.seconds : clock.Elapsed.TotalSeconds;
                }
                if (r.error == "Cancelled") break;
            }
            return results;
        }
    }
}
