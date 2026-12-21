// MX vs ATV Untamed converter: the sounds of a free ride world (plan-option3 part E, 2026-11-20). Opt-in per level row
// (UxFrSound.Worlds); every other build never reaches this file's work and stays byte-identical.
//
// What Untamed has (read from the disc):
//   sounddat   one recording: a 72-byte big-endian header (u32 version 1, 1, sample rate, channels, bits 16, stream bytes, 0, 1, 0,
//              0xffffffff, 1; f32 length in seconds, volume, 0, pitch, pitch random, 0.5, 0) and a plain MPEG-1 Layer III stream
//              (96 kbps, 44.1 kHz, mono but for one joint stereo wave; no Xing / ID3 tag; the encoder dropped the last partial frame, so
//              the stream is up to one frame shorter than the header's length).
//   sound      a "project" (the *_Prj assets): a BXML list of sounddat names (Asset > Track > Item assetName), one of which is played.
//   entities   AudioEmitterRSData / AudioLineEmitterRSData (SoundAsset = a sound or a sounddat, MinAttenuation = the distance of full
//              volume, MaxAttenuation = the distance of silence, ReplayDelay + ReplayDelayRandom seconds between plays; 0 + 0 = a loop;
//              a line emitter's PointList = a polyline in the entity's frame), and the same four properties on the animated entities
//              (a vehicle's engine, an aircraft), "Editor_Default" meaning none. AudioCrowdEmitterRSData (event crowds) is not taken.
// What Reflex has: FMOD events (FEV projects + FSB4 banks) addressed by AudioEmitterRSData's SoundAsset / DesignerEventName; a custom
// track cannot bring a project of its own through the core, and the spline entities' SoundActions are not built in the core. So the
// sounds travel beside the track, not in it:
//   FILE       <track folder>/untamed-sounds.bin: "UXSND1\0\0", u32 the manifest's bytes, the manifest (JSON, UTF-8), then the MPEG
//              streams back to back exactly as the disc has them (Unity decodes MPEG itself: nothing is transcoded). The manifest lists
//              the waves (offset and bytes in the stream block, frames, the header's length / volume / pitch), the emitters (position in
//              the track's frame: lifted and shifted with the world; distances and delays as Untamed has them) and the movers (the
//              Reflex entity id of the spline entity UxFrLife made, which the client follows).
// The client plays the file (OriginalWorld/UntamedWorldSound.cs) when the bound track's folder holds it. It is listed in sha256.txt like
// every other file of the folder (UxPackage.Sha256List takes whatever the folder holds).
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrSound
    {
        /// The level rows (short names) that take this file's work.
        public static readonly string[] Worlds = UxCommon.WithFrRutVariantsOf(new[] { "delsol-fr-mesh", "delsol-fr-ruts", "sutherlin-fr", "clearwater-fr", "coyoteridge-fr", "crawley-fr", "greenfield-fr",
            "kittery-fr", "lakewood-fr", "pinelakes-fr", "splitoak-fr" });      // (+ the dormant rut variants of the nine: UxCommon.FrRutMeshOf)
        public static bool Enabled(UxLevelRow lv) => lv != null && (Array.IndexOf(Worlds, lv.shortName) >= 0 || UxAuthored.Is(lv));
        // (+ an authored oval, UxAuthored: its world's ambience (Base + FreeRide: the sub-scenes the row reads), emitters only: no mover, as the
        // row ships no world life; its level.json is already in the track's frame, and only emitters that can be heard inside the square)

        /// The file beside the track's four files, and its first eight bytes.
        public const string FILE = "untamed-sounds.bin";
        public static readonly byte[] MAGIC = { (byte)'U', (byte)'X', (byte)'S', (byte)'N', (byte)'D', (byte)'1', 0, 0 };
        public const int VERSION = 1;
        /// The Untamed sub-scenes a free ride loads: the emitters of the others (an event's crowd and ambience) are left out.
        public static readonly string[] SubScenes = { "Base", "FreeRide" };
        /// Worlds that keep their whole ambience in an event sub-scene (sound census: every
        /// AudioEmitter / AudioLineEmitter of Sutherlin Valley is in ChampionshipWaypointRace, every one of Kittery Point in
        /// ChampionshipNational; those sub-scenes hold no other emitter but the crowds, which are never taken). Their emitters are taken
        /// from that sub-scene as well; every other world keeps SubScenes.
        /// Since UxBuildTrack/12 a free ride world no longer merges ChampionshipWaypointRace (UxFrDress.SubScenes), and level.json's
        /// `present` names merged sub-scenes only. Every Sutherlin emitter is also in the freestyle or the national sub-scene (none left
        /// the merge), so its row names those two instead: the same emitters, untamed-sounds.bin byte for byte as before.
        /// Audit of the disc's sub-scenes (2026-12-15): the census above read the first sub-scene only. 17 of
        /// Sutherlin's 18 emitters and all 25 of Kittery's are in Base as well, so Kittery's row adds nothing and Sutherlin's adds one
        /// emitter, Emitter_SawMill (2018062: in every event and mini-game sub-scene, in neither Base nor FreeRide). The owner keeps it
        /// (2026-12-15): the one thing of a free ride map that Untamed's free ride does not hold.
        public static readonly Dictionary<string, string[]> WorldSubScenes = UxCommon.WithFrRutVariantsOf(new Dictionary<string, string[]>
        {
            { "sutherlin-fr", new[] { "Base", "FreeRide", "ChampionshipFreestyle", "ChampionshipNational" } },      // (UxBuildTrack/12: see below)
            { "kittery-fr", new[] { "Base", "FreeRide", "ChampionshipNational" } },
        });      // (+ the dormant rut variants)
        public static string[] SubScenesOf(UxLevelRow lv) => lv != null && WorldSubScenes.TryGetValue(lv.shortName, out var s) ? s : SubScenes;
        /// A world with a WorldSubScenes row: an emitter whose first sub-scene (level.json `subscene`, the merge order's first) is not taken
        /// but which is also present in one that is (level.json `present`) is taken (worlds-a, 2026-11-21: Sutherlin's Emitter_SawMill is in
        /// ChampionshipFreestyle and ChampionshipWaypointRace and was left out). Every other world (Del Sol) keeps the first-sub-scene rule.
        static bool PresentInWorldSubScene(UxLevelRow lv, JObj e, string[] subScenes)
        {
            if (lv == null || !WorldSubScenes.ContainsKey(lv.shortName) || !(e.Get("present") is List<object> pr)) return false;
            foreach (object p in pr) if (p is string ps && Array.IndexOf(subScenes, ps) >= 0) return true;
            return false;
        }
        public static readonly string[] EmitterTypes = { "AudioEmitterRSData", "AudioLineEmitterRSData" };
        public const string NONE = "Editor_Default";
        const int HEADER = 72;

        /// One recording.
        public sealed class Wave
        {
            public string name; public byte[] data; public int rate, channels, frames, kbps;
            public double seconds, volume, pitch, pitchRandom;
            /// The MPEG stream: data[HEADER ..].
            public int StreamBytes => data.Length - HEADER;
        }

        static readonly int[] KBPS = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        static readonly int[] RATES = { 44100, 48000, 32000 };

        /// A sounddat asset: its header checked field by field and its stream walked frame by frame to its last byte (MPEG-1 Layer
        /// III only: what Unity's decoder is given as it is).
        public static Wave ReadWave(byte[] d, string name)
        {
            UxBin.Require(d != null && d.Length > HEADER + 4, name + ".sounddat: too short");
            uint version = UxBin.U32BE(d, 0), one = UxBin.U32BE(d, 4), rate = UxBin.U32BE(d, 8), channels = UxBin.U32BE(d, 12), bits = UxBin.U32BE(d, 16), bytes = UxBin.U32BE(d, 20);
            UxBin.Require(version == 1 && one == 1 && bits == 16, name + ".sounddat: header " + version + ", " + one + ", " + bits + " bits (1, 1, 16 expected)");
            UxBin.Require(channels == 1 || channels == 2, name + ".sounddat: " + channels + " channels");
            UxBin.Require(bytes == d.Length - HEADER, name + ".sounddat: the header says " + bytes + " stream bytes, the asset holds " + (d.Length - HEADER));
            var w = new Wave
            {
                name = name, data = d, rate = (int)rate, channels = (int)channels,
                seconds = UxBin.F32BE(d, 44), volume = UxBin.F32BE(d, 48), pitch = UxBin.F32BE(d, 56), pitchRandom = UxBin.F32BE(d, 60)
            };
            UxBin.Require(w.seconds > 0 && w.seconds < 3600 && w.volume >= 0 && w.volume <= 4 && w.pitch > 0.05 && w.pitch < 8 && w.pitchRandom >= 0 && w.pitchRandom < 8,
                name + ".sounddat: length " + w.seconds + " s, volume " + w.volume + ", pitch " + w.pitch + " + " + w.pitchRandom);
            int p = HEADER;
            while (p < d.Length)
            {
                UxBin.Require(p + 4 <= d.Length, name + ".sounddat: the MPEG stream ends inside a frame header");
                uint h = UxBin.U32BE(d, p);
                UxBin.Require(h >> 21 == 0x7ff && ((h >> 19) & 3) == 3 && ((h >> 17) & 3) == 1, name + ".sounddat: no MPEG-1 Layer III frame at byte " + p);
                int bi = (int)((h >> 12) & 15), si = (int)((h >> 10) & 3), pad = (int)((h >> 9) & 1), mode = (int)((h >> 6) & 3);
                UxBin.Require(bi > 0 && bi < 15 && si < 3, name + ".sounddat: a frame without a bit rate or a sample rate at byte " + p);
                UxBin.Require(RATES[si] == w.rate, name + ".sounddat: a " + RATES[si] + " Hz frame in a " + w.rate + " Hz recording");
                UxBin.Require((mode == 3 ? 1 : 2) == w.channels, name + ".sounddat: a frame of " + (mode == 3 ? 1 : 2) + " channel(s) in a recording of " + w.channels);
                if (w.frames == 0) w.kbps = KBPS[bi];
                p += 144000 * KBPS[bi] / RATES[si] + pad;
                UxBin.Require(p <= d.Length, name + ".sounddat: the MPEG stream ends inside a frame");
                w.frames++;
            }
            // the encoder kept whole frames only: the stream is the header's length cut to a frame, never longer than it plus the codec's delay
            double coded = w.frames * 1152.0 / w.rate;
            UxBin.Require(coded > w.seconds - 2 * 1152.0 / w.rate && coded < w.seconds + 3 * 1152.0 / w.rate, name + ".sounddat: " + w.frames + " frames (" + coded + " s) against the header's " + w.seconds + " s");
            return w;
        }

        /// The sounddat names a sound asset (a project) lists, in file order (a name may repeat: it is then picked more often).
        public static List<string> ProjectWaves(byte[] sound)
        {
            var l = new List<string>();
            var x = new UxBxml(sound);
            for (int i = 0; i < x.nodes.Count; i++)
                if (x.Name(i) == "Item" && x.AttrStr(i, "assetName") is string s && s.Length > 0) l.Add(s);
            return l;
        }

        static double R(double v, int digits = 3) => Math.Round(v, digits);
        static double NumOr(JObj props, string key, double missing) { object v = props.Get(key); return v == null ? missing : UxJson.Num(v); }

        /// Builds FILE for the level: levelDoc = level.json (the Untamed entities with their props), splineRec = the record of
        /// UxFrLife.SplineEntities (the Reflex entities made of the Untamed spline entities; null: no movers). Returns the file's bytes,
        /// or null when the world has nothing to play; rec: what was taken and what was left out, with the reasons.
        public static byte[] Build(UxDiscLevel disc, UxLevelRow lv, double lift, JObj levelDoc, List<object> splineRec, out JObj rec, CancellationToken cancel = default)
        {
            var (sx, sz) = UxCommon.SrcShift(lv);
            bool oval = UxAuthored.Is(lv);
            if (oval) { sx = 0; sz = 0; }          // the national crop's level.json holds the shifted (track frame) matrices already
            double earHalf = UxCommon.HfExtent(lv) / 2.0;
            var waves = new List<Wave>(); var waveIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var left = new List<object>(); var emitters = new List<object>(); var movers = new List<object>();
            var projects = new JObj();
            string[] subScenes = SubScenesOf(lv);

            // the wave indices of a SoundAsset property (a project or one recording); null + why when it cannot be played
            List<object> WavesOf(JObj asset, out string why)
            {
                why = null;
                string name = asset?.Get("asset") as string, type = asset?.Get("type") as string;
                if (string.IsNullOrEmpty(name) || string.Equals(name, NONE, StringComparison.OrdinalIgnoreCase)) { why = "no sound (" + (string.IsNullOrEmpty(name) ? "empty" : name) + ")"; return null; }
                var names = new List<string>();
                if (type == "sounddat") names.Add(name);
                else if (type == "sound")
                {
                    if (!disc.HasExtract(name, "sound")) { why = "the sound asset " + name + " is not in the level"; return null; }
                    names = ProjectWaves(disc.ReadExtract(name, "sound", cancel));
                    if (!projects.Has(name)) { var pl = new List<object>(); foreach (string n in names) pl.Add(n); projects.Set(name, pl); }
                    if (names.Count == 0) { why = "the sound asset " + name + " lists no recording"; return null; }
                }
                else { why = "a SoundAsset of type " + type; return null; }
                var idx = new List<object>();
                foreach (string n in names)
                {
                    if (!waveIndex.TryGetValue(n, out int wi))
                    {
                        if (!disc.HasExtract(n, "sounddat")) { why = "the recording " + n + " is not in the level"; return null; }
                        var w = ReadWave(disc.ReadExtract(n, "sounddat", cancel), disc.ExtractAsset(n, "sounddat").name);
                        wi = waves.Count; waves.Add(w); waveIndex[n] = wi;
                    }
                    idx.Add((long)wi);
                }
                return idx;
            }
            JObj Common(JObj e, JObj props, List<object> idx)
            {
                double min = NumOr(props, "MinAttenuation", 0), max = NumOr(props, "MaxAttenuation", 0);
                return new JObj().Set("name", e.Get("name") as string ?? "").Set("id", UxJson.Int(e.Get("id"))).Set("asset", (props.Get("SoundAsset") as JObj)?.Get("asset"))
                    .Set("min", R(min)).Set("max", R(Math.Max(max, min))).Set("delay", R(Math.Max(0, NumOr(props, "ReplayDelay", 0)))).Set("delayRandom", R(Math.Max(0, NumOr(props, "ReplayDelayRandom", 0))))
                    .Set("waves", idx);
            }
            JObj Left(JObj e, string why) => new JObj().Set("id", e.Get("id")).Set("name", e.Get("name")).Set("type", e.Get("type")).Set("subscene", e.Get("subscene")).Set("why", why);

            // ---- the Untamed entities by id; the emitters
            var byId = new Dictionary<long, JObj>();
            long crowd = 0;
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                cancel.ThrowIfCancellationRequested();
                var e = (JObj)eo; string type = e.Get("type") as string ?? "";
                if (e.Get("id") is long id0) byId[id0] = e;
                if (type == "AudioCrowdEmitterRSData") { crowd++; continue; }
                if (Array.IndexOf(EmitterTypes, type) < 0) continue;
                var props = e.Get("props") as JObj;
                if (props == null) { left.Add(Left(e, "no props")); continue; }
                if (Array.IndexOf(subScenes, e.Get("subscene") as string ?? "") < 0 && !PresentInWorldSubScene(lv, e, subScenes)) { left.Add(Left(e, "its sub-scene is not one a free ride loads")); continue; }
                if (!(props.Get("Matrix") is List<object> ml) || ml.Count != 16) { left.Add(Left(e, "no matrix")); continue; }
                if (oval)
                {   // out of earshot: farther from the square than its silence distance (the line emitter: its origin, its reach counted from the farthest point below)
                    double ex = UxJson.Num(ml[12]), ez = UxJson.Num(ml[14]);
                    double reach = NumOr(props, "MaxAttenuation", 0);
                    if (type == "AudioLineEmitterRSData" && (props.Get("PointList") as JObj)?.Get("ListV3") is List<object> lpl)
                        foreach (object po in lpl) if (po is List<object> pv && pv.Count >= 3) reach = Math.Max(reach, NumOr(props, "MaxAttenuation", 0) + Math.Sqrt(UxJson.Num(pv[0]) * UxJson.Num(pv[0]) + UxJson.Num(pv[2]) * UxJson.Num(pv[2])));
                    double ddx = Math.Max(Math.Abs(ex) - earHalf, 0), ddz = Math.Max(Math.Abs(ez) - earHalf, 0);
                    if (Math.Sqrt(ddx * ddx + ddz * ddz) > reach) { left.Add(Left(e, "out of earshot of the track's square (" + Math.Round(Math.Sqrt(ddx * ddx + ddz * ddz)) + " ft away, silent beyond " + Math.Round(reach) + " ft)")); continue; }
                }
                var idx = WavesOf(props.Get("SoundAsset") as JObj, out string why);
                if (idx == null) { left.Add(Left(e, why)); continue; }
                var m = new double[16]; for (int i = 0; i < 16; i++) m[i] = UxJson.Num(ml[i]);
                m = UxEntities.Lifted(m, new[] { sx, 0.0, sz }, lift);
                var j = Common(e, props, idx).Set("x", R(m[12])).Set("y", R(m[13])).Set("z", R(m[14]));
                var pts = new List<object>();
                if (type == "AudioLineEmitterRSData" && (props.Get("PointList") as JObj)?.Get("ListV3") is List<object> pl)
                {   // the polyline in the track's frame: each point through the matrix's normalised axes plus its translation (as Reflex's 006803a0)
                    var ax = new double[3][];
                    for (int r = 0; r < 3; r++)
                    {
                        double n = Math.Sqrt(m[4 * r] * m[4 * r] + m[4 * r + 1] * m[4 * r + 1] + m[4 * r + 2] * m[4 * r + 2]); if (!(n > 0)) n = 1;
                        ax[r] = new[] { m[4 * r] / n, m[4 * r + 1] / n, m[4 * r + 2] / n };
                    }
                    foreach (object po in pl)
                    {
                        if (!(po is List<object> pv) || pv.Count < 3) continue;
                        double a = UxJson.Num(pv[0]), b = UxJson.Num(pv[1]), c = UxJson.Num(pv[2]);
                        for (int k = 0; k < 3; k++) pts.Add(R(m[12 + k] + ax[0][k] * a + ax[1][k] * b + ax[2][k] * c));
                    }
                }
                j.Set("points", pts);
                emitters.Add(j);
            }

            // ---- the movers: the Untamed spline entities UxFrLife turned into Reflex spline entities (or parked as static models)
            if (splineRec != null)
                foreach (object so in splineRec)
                {
                    var s = so as JObj; if (s == null || !(s.Get("untamed_id") is long uid) || !byId.TryGetValue(uid, out var e)) continue;
                    var props = e.Get("props") as JObj; if (props == null) continue;
                    string made = s.Get("made") as string;
                    var idx = WavesOf(props.Get("SoundAsset") as JObj, out string why);
                    if (idx == null) { left.Add(Left(e, why)); continue; }
                    if (made == "spline" && s.Get("ids") is List<object> ids && ids.Count > 0)
                        movers.Add(Common(e, props, idx).Set("entity", UxJson.Int(ids[0])).Set("model", s.Get("model")).Set("spline", s.Get("spline_asset")));
                    else if (made == "static" && s.Get("xyz") is List<object> at && at.Count == 3)
                        emitters.Add(Common(e, props, idx).Set("x", UxJson.Num(at[0])).Set("y", UxJson.Num(at[1])).Set("z", UxJson.Num(at[2])).Set("points", new List<object>()));
                    else left.Add(Left(e, "UxFrLife made no entity of it (" + (s.Get("why") as string ?? made) + ")"));
                }

            rec = new JObj().Set("file", FILE).Set("version", (long)VERSION).Set("subscenes", new List<object>(subScenes)).Set("crowd_emitters_not_taken", crowd)
                .Set("left_out", left).Set("projects", projects);
            if (emitters.Count == 0 && movers.Count == 0) { rec.Set("written", false).Set("why", "no emitter and no mover with a sound"); return null; }

            // ---- the file
            var wl = new List<object>(); long offset = 0;
            foreach (var w in waves)
            {
                wl.Add(new JObj().Set("name", w.name).Set("offset", offset).Set("bytes", (long)w.StreamBytes).Set("rate", (long)w.rate).Set("channels", (long)w.channels)
                    .Set("frames", (long)w.frames).Set("kbps", (long)w.kbps).Set("seconds", R(w.seconds, 4)).Set("volume", R(w.volume, 4)).Set("pitch", R(w.pitch, 4)).Set("pitchRandom", R(w.pitchRandom, 4))
                    .Set("md5", UxBin.Md5(w.data, HEADER, w.StreamBytes)));
                offset += w.StreamBytes;
            }
            var manifest = new JObj().Set("version", (long)VERSION).Set("world", lv.disc).Set("level", lv.shortName).Set("lift", R(lift)).Set("codec", "MPEG-1 Layer III, as on the disc")
                .Set("waves", wl).Set("emitters", emitters).Set("movers", movers);
            byte[] json = new UTF8Encoding(false).GetBytes(UxJson.Dumps(manifest, -1));
            var o = new UxWriter(MAGIC.Length + 4 + json.Length + (int)offset);
            o.Bytes(MAGIC).U32((uint)json.Length).Bytes(json);
            foreach (var w in waves) o.Bytes(w.data, HEADER, w.StreamBytes);
            byte[] file = o.ToArray();
            rec.Set("written", true).Set("bytes", (long)file.Length).Set("md5", UxBin.Md5(file)).Set("stream_bytes", offset)
                .Set("waves", wl).Set("emitters", emitters).Set("movers", movers);
            return file;
        }
    }
}
