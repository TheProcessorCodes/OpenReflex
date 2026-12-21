// The MX vs ATV Unleashed engine sets the player imported (GAME LIBRARY > MX VS ATV UNLEASHED > ENGINE SOUNDS, UnleashedImport/UnleashedEngineSounds)
// as the race finds them: <game files>/UnleashedEngineSounds/<SET>/ holding engine.aud (the game's .aud, unchanged), one PCM16 <stem>.wav per
// recording it names and set.json {"format":1, "set", "name", "kind", "source", optional "trim"}. A set is listed when set.json, engine.aud
// and its idle recording are there. EngineSoundPacks offers each as the choice "unleashed:<SET>" (GARAGE > ENGINE SOUND), and
// EnginePackPlayer plays it with UnleashedEngineMachine below: Unleashed's own engine sound (open-unleashed _re/notes/audio.md "The engine").
//
// UnleashedEngineMachine is MotocrossEngineSoundEmitter (MXvsATV.exe 00472710 .. 004737b0) as open-unleashed's _re/poc/physics/src/sound_engine.c
// transliterates it: not synthesised from the rpm but a state machine that chains one-shot recordings (idle loop, low / high accel, power and
// sputter in turn, decel, clutch blips, a free rev paused at RevMidpoint with a looping panic tail while the gas is held), picked at random
// from the .aud's lists, driven by five inputs (a tyre on the ground, drive enabled, gas, speed, clutch), played at the recordings' own
// pitch. A new recording starts when the current one's NOMINAL length (a quarter of its real one: the game's headers describe PCM16, the
// data is 4-bit ADPCM) minus OverlapTime has passed, so the recordings overlap as they did in Unleashed; the previous ones play to their end
// unless a transition stops them. The machine only decides; the voices (play / stop / pause / resume per recording) are its host's.
// Thread-safe lists (built under a lock, never changed afterwards). Unity-free but for the install folder (tests build it alone).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Reflex.Port.Content.UnleashedImport;

namespace Reflex.Port.Content
{
    public sealed class UnleashedEngineSet
    {
        public const string IdPrefix = "unleashed:";
        public string id, set, name, kind, folder, source;
        public float trim = 1f;
        /// [Params]: LowTorqueSpeed (ft/s, from the .aud's mph x 1.46666), AirborneTimeToDecel (s), OverlapTime (s), RevMidpoint (s),
        /// MinAttenuationDistance (ft). Defaults as the emitter's constructor (FUN_004727e0).
        public float lowTorqueSpeed = 15f, airborneTimeToDecel = 1f, overlapTime = 0.15f, revMidpoint = 0f, minDistance = 20f;
        /// Every recording the lists name, once (file: its full path; loop: the .aud's Looping / Sound%dLooping of its first use).
        public readonly List<(string file, bool loop)> sounds = new List<(string, bool)>();
        /// Per list (UnleashedEngineSounds.Lists order: Idle, LowAccel, HighAccel, Decel, Power, Sputter, Panic, Clutch): indices into sounds.
        /// The game makes one sound object per list entry; a recording named twice shares one voice here (no list of the four sets does).
        public readonly int[][] lists = new int[UnleashedEngineSounds.Lists.Length][];
        public string Title => "UNLEASHED " + (string.IsNullOrEmpty(name) ? set : name).ToUpperInvariant();
        public bool FourStroke => string.Equals(kind, "four-stroke", StringComparison.OrdinalIgnoreCase);
    }

    public static class UnleashedEngineSets
    {
        public const string FolderName = UnleashedEngineSounds.Folder;
        static readonly object s_lock = new object();
        static List<UnleashedEngineSet> s_sets;
        /// Bumped by Refresh (callers that cache what they derived from All compare it).
        public static int Version { get; private set; }

#if UNITY_5_3_OR_NEWER
        /// <game files>/UnleashedEngineSounds (REFLEX_UNLEASHED_SOUNDS_DIR: that folder instead, tests), or null without an install.
        public static string Folder
        {
            get
            {
                string env = Environment.GetEnvironmentVariable(UnleashedEngineSounds.TestFolderEnv);
                if (!string.IsNullOrEmpty(env)) return env;
                string dir = ReflexInstall.Dir; return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FolderName);
            }
        }

        /// Every installed set, by set name (cached; Refresh rescans).
        public static IReadOnlyList<UnleashedEngineSet> All
        {
            get
            {
                lock (s_lock)
                {
                    if (s_sets != null) return s_sets;
                    var problems = new List<string>();
                    try { s_sets = Scan(Folder, problems); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { s_sets = new List<UnleashedEngineSet>(); problems.Add("scan: " + e.Message); }
                    foreach (var s in s_sets) UnityEngine.Debug.Log($"[UnleashedEngineSets] {s.id}: {s.Title} ({s.sounds.Count} recordings) in {s.folder}");
                    foreach (var p in problems) UnityEngine.Debug.LogWarning("[UnleashedEngineSets] " + p);
                    return s_sets;
                }
            }
        }
#else
        public static string Folder { get; set; }
        public static IReadOnlyList<UnleashedEngineSet> All { get { lock (s_lock) return s_sets ?? (s_sets = Scan(Folder)); } }
#endif
        public static void Refresh() { lock (s_lock) { s_sets = null; Version++; } }

        /// The set of a choice id ("unleashed:<SET>", case-insensitive); null when it is not installed.
        public static UnleashedEngineSet Find(string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith(UnleashedEngineSet.IdPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            var all = All;
            for (int i = 0; i < all.Count; i++) if (string.Equals(all[i].id, id, StringComparison.OrdinalIgnoreCase)) return all[i];
            return null;
        }

        /// The sets in folder (each sub-folder that reads as one), sorted by set name; staging folders (".ue-*") and links are skipped.
        public static List<UnleashedEngineSet> Scan(string folder, List<string> problems = null)
        {
            var list = new List<UnleashedEngineSet>();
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
            list.Sort((a, b) => Order(a.set).CompareTo(Order(b.set)));
            return list;
        }
        static int Order(string set) { int i = Array.FindIndex(UnleashedEngineSounds.Sets, s => string.Equals(s.set, set, StringComparison.OrdinalIgnoreCase)); return i < 0 ? 99 : i; }

        /// One set folder; InvalidDataException / FileNotFoundException when it is not a complete set.
        public static UnleashedEngineSet Read(string dir)
        {
            string json = Path.Combine(dir, UnleashedEngineSounds.SetFile), aud = Path.Combine(dir, UnleashedEngineSounds.AudFile);
            if (!File.Exists(json)) throw new FileNotFoundException("no " + UnleashedEngineSounds.SetFile);
            if (!File.Exists(aud)) throw new FileNotFoundException("no " + UnleashedEngineSounds.AudFile);
            var j = Reflex.Port.Json.J.Parse(File.ReadAllText(json, Encoding.UTF8));
            if (!j.IsObject || !j["format"].IsInteger || j["format"].Int != UnleashedEngineSounds.Format) throw new InvalidDataException(UnleashedEngineSounds.SetFile + ": \"format\" is not " + UnleashedEngineSounds.Format);
            string set = (j["set"].String ?? "").Trim();
            if (set.Length == 0) set = Path.GetFileName(dir);
            if (set.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || set.Contains("..")) throw new InvalidDataException(UnleashedEngineSounds.SetFile + ": bad set name " + set);
            var s = new UnleashedEngineSet
            {
                id = UnleashedEngineSet.IdPrefix + set, set = set, name = (j["name"].String ?? "").Trim(), kind = (j["kind"].String ?? "").Trim(), folder = dir,
                source = j["source"].String ?? "", trim = j["trim"].IsFinite && j["trim"].Number > 0 ? (float)j["trim"].Number : 1f,
            };
            var bytes = File.ReadAllBytes(aud); var chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) chars[i] = (char)bytes[i];
            var ini = UnleashedEngineSounds.Ini.Parse(new string(chars));
            const string P = "Params";
            s.lowTorqueSpeed = ini.Has(P) ? ini.Float(P, "LowTorqueSpeed", 15f) * 1.46666f : 15f;   // (the game: 15 ft/s without [Params], else the key's mph, default 15)
            s.airborneTimeToDecel = ini.Float(P, "AirborneTimeToDecel", s.airborneTimeToDecel);
            s.overlapTime = ini.Float(P, "OverlapTime", s.overlapTime);
            s.revMidpoint = ini.Float(P, "RevMidpoint", s.revMidpoint);
            s.minDistance = Math.Max(1f, ini.Float(P, "MinAttenuationDistance", s.minDistance));
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(dir, "*.wav")) files[Path.GetFileName(f)] = f;
            var lists = new List<int>[UnleashedEngineSounds.Lists.Length];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<int>();
            foreach (var (list, name, loop) in UnleashedEngineSounds.SoundsOf(ini))
            {
                if (!files.TryGetValue(UnleashedEngineSounds.StemFile(name), out string path)) continue;   // (the game keeps a missing file's sound, which never plays)
                int k = s.sounds.FindIndex(x => string.Equals(x.file, path, StringComparison.OrdinalIgnoreCase));
                if (k < 0) { k = s.sounds.Count; s.sounds.Add((path, loop)); }
                lists[Array.FindIndex(UnleashedEngineSounds.Lists, l => string.Equals(l, list, StringComparison.OrdinalIgnoreCase))].Add(k);
            }
            for (int i = 0; i < lists.Length; i++) s.lists[i] = lists[i].ToArray();
            if (s.lists[UnleashedEngineMachine.Idle].Length == 0) throw new InvalidDataException("the idle recording is missing");
            return s;
        }
    }

    /// Unleashed's MotocrossEngineSoundEmitter (see the header): call Update every game frame with the five inputs; it calls the host's
    /// Play / Stop / Pause / Resume for the set's recordings (indices into UnleashedEngineSet.sounds). The host plays a recording from its
    /// start at its own rate, stops it at its end unless it loops, and pauses / resumes it keeping its position.
    public sealed class UnleashedEngineMachine
    {
        // list indices (UnleashedEngineSounds.Lists)
        public const int Idle = 0, LowAccel = 1, HighAccel = 2, Decel = 3, Power = 4, Sputter = 5, Panic = 6, Clutch = 7;
        // states (sound.h SND_ENG_*)
        public const int SNone = 0, SIdle = 1, SLow = 2, SHigh = 3, SPower = 4, SSputter = 5, SDecel = 6, SClutch = 7, SRev = 8, SPanic = 9, SRevDown = 10;
        public static readonly string[] StateNames = { "none", "idle", "low", "high", "power", "sputter", "decel", "clutch", "rev", "panic", "revdown" };

        public Action<int> Play, Stop, Pause, Resume;

        // nominal: the length the chain hands over at. Reflex addition: the recording's real length. The PC game reads it from the .wav
        // headers, which claim PCM16 for 4-bit ADPCM data, so it got a quarter of the real length and started the next recording while
        // the last still had 3/4 to play: two to four engine recordings at once (heard as doubled engines, worst at full gas and over
        // whoops). With the real length the chain plays one recording after the other, overlapping by the set's OverlapTime (8 ms).
        sealed class Snd { public bool loop, playing, paused; public float pos, real, duration, nominal; }
        readonly UnleashedEngineSet set;
        readonly Snd[] snd;
        readonly List<int> current = new List<int>(4), finishing = new List<int>(8);
        readonly int[] last = { -1, -1, -1, -1, -1 };   // +0x2d4 .. +0x2e4: LowAccel, HighAccel, Power, Sputter, Clutch
        /// A computer rider: no free rev in the air, a released gas keeps the state for 0.25 s (+0x2fc / +0x300).
        public bool Ai { get; set; }
        int state = SIdle, next;
        float aiHold = 0.25f, airTimer;                   // +0x2f0, +0x2f8
        bool gasDown, panicTail;                          // +0x304, +0x308
        bool limiter; float airFor, lastAir;              // (Reflex additions: the held rev limiter in the air, the time off the ground, the last hop's)
        int held = -1, heldState, heldNext;               // (the recording a hop interrupted, paused under the limiter; its state and queued state)
        /// Reflex addition, as Alive's action lists (their statetime > 0.05 before the air tests): off the ground this long is a flight.
        public const float AirGrace = 0.05f;
        /// A flight shorter than this is a whoop hop (Alive's numwhoops, AliveEngineMachine.WhoopMaxAir): landing carries on with the
        /// recording the hop interrupted, where it stopped, instead of a new accel recording from its low start. So whoops sound as in
        /// Alive and Reflex: the engine revs out as the rear wheel leaves the ground and falls back onto its note as it bites again.
        public const float WhoopMaxAir = 0.4f;
        uint rand;
        float gas, speed, clutch; bool ground, drive;

        public int State => state;
        public string StateName => StateNames[state];
        public UnleashedEngineSet Set => set;

        /// durations: each recording's real length in seconds (UnleashedEngineSet.sounds order). ai: a computer rider (no free rev in the
        /// air; a released gas keeps the state for 0.25 s). seed: the CRT rand's start (the game shares one generator; any seed will do).
        public UnleashedEngineMachine(UnleashedEngineSet set, float[] durations, bool ai, uint seed)
        {
            this.set = set; Ai = ai; rand = seed;
            snd = new Snd[set.sounds.Count];
            for (int i = 0; i < snd.Length; i++)
            {
                float d = durations != null && i < durations.Length ? Math.Max(0f, durations[i]) : 0f;
                snd[i] = new Snd { loop = set.sounds[i].loop, duration = d, nominal = d };
            }
            int idle = Item(Idle, 0);
            if (idle >= 0) current.Add(idle);
        }

        int Item(int list, int i) { var l = set.lists[list]; return i >= 0 && i < l.Length ? l[i] : -1; }
        int Count(int list) => set.lists[list].Length;
        bool IsPlaying(int s) => s >= 0 && snd[s].playing && !snd[s].paused;

        int CrtRand() { rand = rand * 0x343fdu + 0x269ec3u; return (int)((rand >> 16) & 0x7fff); }
        int Pick(int list, int slot)
        {
            int count = Count(list);
            if (count > 1)
            {
                int i = (int)((float)CrtRand() * 3.0517578e-05f * count);
                if (i == last[slot]) i = (i + 1) % count;
                last[slot] = i; return i;
            }
            last[slot] = 0; return 0;
        }

        // ---- the sound objects (PCSound): play restarts a stopped one from its start, a playing one goes on; stop; pause keeps the cursor
        void SPlay(int s)
        {
            if (s < 0 || IsPlaying(s)) return;
            var x = snd[s]; x.playing = true; x.paused = false; x.pos = 0f; x.real = 0f;
            Play?.Invoke(s);
        }
        void SStop(int s)
        {
            if (s < 0 || !IsPlaying(s)) return;
            snd[s].playing = false; snd[s].pos = 0f;
            Stop?.Invoke(s);
        }
        void SPause(int s, bool pause)
        {
            if (s < 0) return;
            var x = snd[s];
            if (!pause) { if (x.paused) { x.paused = false; x.playing = true; Resume?.Invoke(s); } }
            else if (!x.paused && IsPlaying(s)) { x.pos = 0f; x.paused = true; Pause?.Invoke(s); }
        }
        void StopList(int list) { foreach (int s in set.lists[list]) SStop(s); }
        // SoundEmitter vf33 (004beb70): stop -> every current sound stops; the current ones move to the finishing list; current = {s}
        void SetCurrent(int s, bool stop)
        {
            if (stop) foreach (int c in current) SStop(c);
            for (int i = current.Count - 1; i >= 0; i--) if (!finishing.Contains(current[i])) finishing.Add(current[i]);
            current.Clear();
            if (s >= 0) { finishing.Remove(s); current.Add(s); }
        }
        void PlayAdd(int s) { if (s < 0) return; SPlay(s); current.Add(s); }

        // ---- the emitter (sound_engine.c)
        void Enter(int st, int s, bool force)
        {
            state = st; limiter = false; DropHeld();
            if (panicTail)
            {
                panicTail = false;
                SPause(Item(Panic, 0), false);
                SStop(Item(Panic, 1));
            }
            if (st == SPower) { StopList(HighAccel); StopList(Power); }
            else if (st == SSputter) StopList(Sputter);
            else if (force) { StopList(Power); StopList(Sputter); StopList(LowAccel); StopList(HighAccel); }
            SetCurrent(s, force);
            if (s >= 0 && (force || !IsPlaying(s)))
            {
                if (s != Item(Idle, 0)) CrtRand();   // (the pitch variance's draw: never applied by the game)
                SPlay(s);
            }
        }
        void GoIdle() { if (state != SIdle) { Enter(SIdle, Item(Idle, 0), false); next = SIdle; } }
        void GoAccel()
        {
            if (state > 7 && state < 11) { Enter(SHigh, Item(HighAccel, Pick(HighAccel, 1)), true); next = SPower; return; }
            bool force = state == SDecel || state == SIdle;
            if (speed <= set.lowTorqueSpeed) Enter(SLow, Item(LowAccel, Pick(LowAccel, 0)), force);
            else Enter(SHigh, Item(HighAccel, Pick(HighAccel, 1)), force);
            next = SPower;
        }
        void GoDecel() { Enter(SDecel, Item(Decel, 0), true); next = SIdle; }
        void GoPower() { Enter(SPower, Item(Power, Pick(Power, 2)), false); next = SSputter; }
        void GoSputter() { Enter(SSputter, Item(Sputter, Pick(Sputter, 3)), false); next = SPower; }
        void GoPanic(int which)
        {
            if (limiter) { GoDecel(); return; }   // the held limiter (GoLimiter): the gas let go or the state moved on: the decel falls from the top
            if (which == SClutch) { Enter(SClutch, Item(Clutch, Pick(Clutch, 4)), true); next = SRev; return; }
            if (which == SPanic)
            {
                if (gas > 0.1f)
                {
                    if (!panicTail) { panicTail = true; SPause(Item(Panic, 0), true); PlayAdd(Item(Panic, 1)); }
                    state = SPanic; next = SRevDown; return;
                }
            }
            else if (which != SRevDown) { Enter(SRev, Item(Panic, 0), true); next = SPanic; return; }
            if (panicTail) { panicTail = false; SPause(Item(Panic, 0), false); SStop(Item(Panic, 1)); }
            state = SRevDown; next = SIdle;
        }

        // Reflex addition (as AliveEngineAudio.InAir): the gas held through a flight plays the rev limiter loop (Panic Sound2, panic01)
        // for as long as it is held. Unleashed's emitter instead let the engine fall to decel and idle 0.3 s after take-off, which in
        // Reflex's long flights with the gas pinned sounded like the engine going silent. Let go: the decel recording, from the top.
        void GoLimiter()
        {
            int tail = Item(Panic, 1);
            if (tail < 0) { GoDecel(); return; }
            // the recording under way is paused where it is (a whoop hop's landing resumes it: Land); anything else that still sounds stops
            int cur = current.Count > 0 ? current[0] : -1; int st = state, nx = next;
            if (cur >= 0 && IsPlaying(cur) && !snd[cur].loop)
            {
                for (int i = 1; i < current.Count; i++) SStop(current[i]);
                current.Clear(); current.Add(cur);
                StopOthers(cur);
                SPause(cur, true);
                held = -1;                                 // (Enter below would drop it)
                state = SPanic; SetCurrent(tail, false); finishing.Remove(cur); SPlay(tail);
                held = cur; heldState = st; heldNext = nx;
            }
            else Enter(SPanic, tail, true);
            limiter = true; next = SRevDown;
        }
        void StopOthers(int keep)
        {
            foreach (int l in new[] { LowAccel, HighAccel, Power, Sputter }) foreach (int x in set.lists[l]) if (x != keep) SStop(x);
        }
        // the paused recording of a hop is given up (the state moved on)
        void DropHeld()
        {
            if (held < 0) return;
            var x = snd[held]; held = -1;
            if (x.paused) { x.paused = false; x.playing = false; x.pos = 0f; Stop?.Invoke(Array.IndexOf(snd, x)); }
        }
        // back on the ground with the gas held, out of the limiter: a whoop hop resumes its recording, a real flight accelerates anew
        bool Land()
        {
            if (!limiter || held < 0 || lastAir >= WhoopMaxAir || !snd[held].paused) return false;
            int h = held; held = -1; limiter = false;
            SStop(Item(Panic, 1));
            SPause(h, false);
            snd[h].pos = snd[h].real;                      // (the pause zeroed the position the handover is measured from)
            current.Clear(); current.Add(h); finishing.Remove(h);
            state = heldState; next = heldNext;
            return true;
        }

        void Advance()
        {
            if (current.Count == 0) return;
            // Reflex addition: the panic tail loops while the gas is held (in Unleashed it ended the next frame: the paused rev counts as done)
            if (state == SPanic && (limiter || panicTail) && gas > 0.1f) return;
            int cur = current[0]; var c = snd[cur];
            bool done = (state == SRev && set.revMidpoint < c.pos) || (!c.loop && (!IsPlaying(cur) || c.nominal <= c.pos + set.overlapTime));
            if (!done) return;
            switch (next)
            {
                case SNone: state = SNone; break;
                case SIdle: GoIdle(); break;
                case SPower: GoPower(); break;
                case SSputter: GoSputter(); break;
                case SRev: case SPanic: GoPanic(next); break;
            }
        }

        bool Inputs(float dt)
        {
            bool ret = false;
            if (!ground)
            {
                float t = airTimer - dt; airTimer = t;
                if (gas > 0.1f && !Ai)
                {
                    if (!gasDown) { airTimer = 0f; Enter(SRev, Item(Panic, 0), true); next = SPanic; gasDown = true; return true; }
                    if (1 < state && state < 6) { airTimer = 0f; GoLimiter(); ret = true; }   // (Unleashed: decel once airTimer ran out; AirGrace has passed already)
                    gasDown = true; return ret;
                }
                if (1 < state)
                {
                    if (state < 6) { GoDecel(); ret = true; }
                    else if (state == SPanic) { GoPanic(next); gasDown = false; return true; }
                }
                gasDown = false; return ret;
            }
            if (clutch <= 0.1f && drive)
            {
                if (gas > 0.1f)
                {
                    aiHold = 0.25f;
                    switch (state)
                    {
                        case 9: if (!Land()) GoAccel(); ret = true; break;
                        case 0: case 1: case 6: case 8: case 10: GoAccel(); ret = true; break;
                        case 7: GoPower(); gasDown = true; airTimer = set.airborneTimeToDecel; return true;
                    }
                    gasDown = true; airTimer = set.airborneTimeToDecel; return ret;
                }
                aiHold -= dt;
                if (!((Ai && aiHold > 0f) || state < 2))
                {
                    if (state < 6) { GoDecel(); ret = true; }
                    else if (state == SPanic) { GoPanic(next); ret = true; }
                }
                gasDown = false; airTimer = set.airborneTimeToDecel; return ret;
            }
            // clutch in or drive disabled (behind the start gate): free revs
            if (gas > 0.1f)
            {
                if (!gasDown) { Enter(SRev, Item(Panic, 0), true); next = SPanic; gasDown = true; airTimer = set.airborneTimeToDecel; return true; }
                if (speed > 1f && state < 7) { GoPanic(SClutch); ret = true; }
                gasDown = true; airTimer = set.airborneTimeToDecel; return ret;
            }
            switch (state)
            {
                case 2: case 3: case 4: case 5: GoDecel(); ret = true; break;
                case 7: next = SIdle; break;
                case 9: GoPanic(next); ret = true; break;
            }
            gasDown = false; airTimer = set.airborneTimeToDecel; return ret;
        }

        /// One game frame: ground (a tyre touches the ground), drive (drive enabled: false behind the start gate), gas (0..1), speed (ft/s),
        /// clutch (0..1). Then every recording's clock moves dt on (a one-shot ends at its real end, a loop wraps).
        public void Update(float dt, bool ground, bool drive, float gas, float speed, float clutch)
        {
            if (ground) { if (airFor > 0f) lastAir = airFor; airFor = 0f; } else airFor += dt;
            this.ground = ground || airFor < AirGrace;   // (a landing counts at once)
            this.drive = drive; this.gas = gas; this.speed = speed; this.clutch = clutch;
            if (!Inputs(dt)) Advance();
            // the AuralScape: the idle loop starts again whenever the emitter idles and it is not playing (00472c50)
            if (state == SIdle) { int idle = Item(Idle, 0); if (idle >= 0 && !IsPlaying(idle)) SPlay(idle); }
            for (int i = 0; i < snd.Length; i++)
            {
                var x = snd[i];
                if (!x.playing || x.paused) continue;
                x.pos += dt; x.real += dt;
                if (x.loop) { if (x.duration > 0f && x.real >= x.duration) x.real %= x.duration; }
                else if (x.real >= x.duration) { x.playing = false; x.pos = 0f; }   // (the host's voice ends by itself at the same point)
            }
            for (int i = finishing.Count - 1; i >= 0; i--) if (!IsPlaying(finishing[i])) finishing.RemoveAt(i);
        }

        /// Every recording that plays now (diagnostics).
        public IEnumerable<int> Playing() { for (int i = 0; i < snd.Length; i++) if (IsPlaying(i)) yield return i; }
    }
}
