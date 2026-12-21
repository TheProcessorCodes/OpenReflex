// The animation of a stunt (a trick) for the front end's trick preview (OpenFrontEnd/OpenStuntPreview): read from the player's install at run time,
// nothing of it is kept in the project.
//
// What the game has: the StuntTable names each trick (Stunt name="BarHop_Air"); the trick's "performance" is the perfdat asset
// "<MX|ATV>Rider_<name>" of the Animations database (fx_stunt.c 006cd050 builds the name with "%sRider_%s"): a BXML <Performance> with <AnimBlocks>,
// each <AnimBlock name start duration looping> a rider clip (an "anim" asset of the same database, e.g. MXRider_ST_Barhop_In / _Hold / _Out) placed on
// the performance's timeline (start, duration in frames of 1/30 s; the Hold block loops). The rider clips run on the MXRider skeleton (ReflexRiderAnim)
// in the space of the vehicle's model at rest.
//
// The vehicle moves with it: every rider clip of most performances has a vehicle clip of the same name with "Vehicle" for "Rider"
// (MXVehicle_ST_Barhop_In: version 11, not the packed layout: AnimAsset loader 0082bf10, core/game/build_anim.c), the local tracks of OBJ_Frame (the
// hierarchy's root: the vehicle as one piece) and OBJ_UPR_Forks (the steering assembly). A track's translation keys are (time, x, y, z); its
// rotation keys are (time, packed quaternion): a u16 angle in units of pi / 4096, the half angle, and the axis as 3 x int16 / 32767 (phys_quat.c
// 0042ce40). The frame starts at no turn and no shift and the forks at the steering head's rake (29 degrees about -x), and both go on from there
// without a step: a nac nac lays the vehicle over by 59 degrees with the bars turned, a tsunami lifts it 1.9 ft. The rider's clips are written for
// the vehicle so moved: the hands the performance holds on the grips are on them through the trick.
//
// (Issue 93: these keys were first read as four int16 quaternion components. The angle word then read as a small x and the axis as y, z, w: a
// frame that jumped by up to 150 degrees after its first key and threw the vehicle about under the rider.)
//
// The hands and feet on the vehicle: the game does not leave them where the clips put them. The rider's IK animator (RiderPhy's four solvers:
// left hand, right hand, left foot, right foot) holds each on its locator of the vehicle (NDE_LFT_Hand, NDE_RHT_Hand, NDE_LFT_Foot, NDE_RHT_Foot),
// and the performance's <HashMarks> let go and take hold again: <HashMark tick type duration>, tick and duration in frames of 1/30 s, type 0..3 the
// solver taken hold of, 4..7 the solver (type - 4) let go, blended over the duration (world_rider_61.c 00621030 RiderAnim_ChainEvent; types 10..12
// are the scorer's times). A hart attack lets go of the left hand and both feet and keeps the right hand on its grip. <Attributes Mirrored> marks
// the right-hand twin of a trick (UpCan_R_Air): the left one's clips with the pose mirrored (0083c2f0), its marks written for the mirrored pose.
// The preview plays the clips as they are, so it reads such marks back to the left side.
//
// Not read: the vehicle clip of the same name with "Vehicle" for "Rider" (MXVehicle_ST_Barhop_In: version 11, the tracks of OBJ_Frame and
// OBJ_UPR_Forks). Its OBJ_Frame track is not the vehicle's motion against the rider: its first one or two rotation keys are a placeholder (the
// model's own 180 degree turn), the keys after them start at an orientation of the clip's own (18 degrees off in the barhop, 149 in the up can,
// 131 in the hart attack) while the rider's clip runs on without a step, and its translation takes the grips away from hands that hold them
// (1.9 ft in the tsunami). Moving the vehicle by it threw the vehicle about under the rider (issue 93); at rest every one of the 28 performances
// that have such a clip puts the rider where the trick has him.
//
// A trick without a perfdat asset (Wheelie, Stoppie, Backflip, ThreeSixty, Whip: the StuntTable's Physics ones) has no animation: the bike's own
// physics does it in a ride, so Load returns null for them.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Reflex.Port.Content
{
    internal sealed class ReflexStuntAnim
    {
        /// A vehicle clip: the local tracks of the vehicle's hierarchy nodes it moves.
        public sealed class VehicleClip
        {
            sealed class Track { public float[] posT, rotT; public Vector3[] posK; public Quaternion[] rotK; }
            public readonly string name;
            readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>(StringComparer.Ordinal);
            public IEnumerable<string> Nodes => tracks.Keys;
            VehicleClip(string name) { this.name = name; }

            public static VehicleClip Load(string name)
            {
                try
                {
                    var install = VehicleCatalog.Shared.install;
                    var asset = install.Find("Animations", "Animations", name, "anim");
                    return asset == null ? null : Parse(name, install.Read(asset));
                }
                catch (Exception e) { Debug.LogWarning("[StuntAnim] vehicle clip " + name + ": " + e.Message); return null; }
            }

            static VehicleClip Parse(string name, byte[] b)
            {
                var c = new VehicleClip(name);
                Rfx.Check(b.Length > 64 && BitConverter.ToInt32(b, 0) == -11 && BitConverter.ToUInt32(b, 4) != 0x12345678u, "vehicle clip version");
                int names = BitConverter.ToInt32(b, 12), p = 16;
                Rfx.Check(names > 0 && names < 64, "vehicle clip nodes");
                var nodes = new string[names];
                for (int i = 0; i < names; i++)
                {
                    Rfx.Check(p + 4 <= b.Length, "vehicle clip node name");
                    int n = BitConverter.ToInt32(b, p); p += 4;
                    Rfx.Check(n > 0 && p + n <= b.Length, "vehicle clip node name");
                    nodes[i] = System.Text.Encoding.ASCII.GetString(b, p, n - 1); p += n;
                }
                p += 4 + 8;
                Rfx.Check(p + 32 <= b.Length, "vehicle clip header");
                int nt = BitConverter.ToInt32(b, p), nr = BitConverter.ToInt32(b, p + 4); p += 8;
                int floatTracks = BitConverter.ToInt32(b, p), keyBones = BitConverter.ToInt32(b, p + 4), pairs = BitConverter.ToInt32(b, p + 8); p += 12;
                Rfx.Check(floatTracks == 0 && keyBones == 0 && pairs == 0, "vehicle clip extra tracks");
                p += 12;
                Track Of(int node)
                {
                    Rfx.Check(node >= 0 && node < names, "vehicle clip track node");
                    if (!c.tracks.TryGetValue(nodes[node], out var t)) c.tracks[nodes[node]] = t = new Track();
                    return t;
                }
                for (int k = 0; k < nt; k++)
                {
                    Rfx.Check(p + 8 <= b.Length, "vehicle clip translation track");
                    int count = BitConverter.ToInt32(b, p), node = BitConverter.ToInt32(b, p + 4); p += 8;
                    Rfx.Check(count > 0 && count <= (b.Length - p) / 16, "vehicle clip translation keys");
                    var t = Of(node); t.posT = new float[count]; t.posK = new Vector3[count];
                    for (int i = 0; i < count; i++) { int o = p + 16 * i; t.posT[i] = BitConverter.ToSingle(b, o); t.posK[i] = new Vector3(BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12)); }
                    p += 16 * count;
                }
                for (int k = 0; k < nr; k++)
                {
                    Rfx.Check(p + 8 <= b.Length, "vehicle clip rotation track");
                    int count = BitConverter.ToInt32(b, p), node = BitConverter.ToInt32(b, p + 4); p += 8;
                    Rfx.Check(count > 0 && count <= (b.Length - p) / 12, "vehicle clip rotation keys");
                    var t = Of(node); t.rotT = new float[count]; t.rotK = new Quaternion[count];
                    for (int i = 0; i < count; i++) { int o = p + 12 * i; t.rotT[i] = BitConverter.ToSingle(b, o); t.rotK[i] = Unpack(b, o + 4); }
                    p += 12 * count;
                }
                return c;
            }

            // phys_quat.c unpack: the half angle = the u16 * pi / 4096, the axis = 3 x int16 / 32767; (axis * sin, cos) with w made positive
            static Quaternion Unpack(byte[] b, int o)
            {
                float half = BitConverter.ToUInt16(b, o) * (Mathf.PI / 4096f), s = Mathf.Sin(half) * 3.0518509e-05f, w = Mathf.Cos(half);
                if (w < 0f) { s = -s; w = -w; }
                var q = new Quaternion(BitConverter.ToInt16(b, o + 2) * s, BitConverter.ToInt16(b, o + 4) * s, BitConverter.ToInt16(b, o + 6) * s, w);
                float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                return m > 1e-6f ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
            }

            static int Locate(float[] times, float t, out float frac)
            {
                frac = 0f;
                if (t <= times[0]) return 0;
                int last = times.Length - 1;
                if (t >= times[last]) return last;
                int lo = 0, hi = last;
                while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (times[mid] <= t) lo = mid; else hi = mid; }
                float span = times[lo + 1] - times[lo];
                frac = span > 1e-6f ? (t - times[lo]) / span : 0f;
                return lo;
            }

            /// The node's local placement in its parent at the time (translation, then rotation: the game's local matrix); false without a track.
            public bool Local(string node, float t, out Matrix4x4 local)
            {
                local = Matrix4x4.identity;
                if (!tracks.TryGetValue(node, out var k)) return false;
                Vector3 pos = Vector3.zero; Quaternion rot = Quaternion.identity;
                if (k.posT != null) { int i = Locate(k.posT, t, out float f); pos = i + 1 < k.posK.Length ? Vector3.Lerp(k.posK[i], k.posK[i + 1], f) : k.posK[i]; }
                if (k.rotT != null)
                {
                    int j = Locate(k.rotT, t, out float g);
                    if (j + 1 < k.rotK.Length)
                    {
                        var a = k.rotK[j]; var c = k.rotK[j + 1];
                        if (Quaternion.Dot(a, c) < 0f) c = new Quaternion(-c.x, -c.y, -c.z, -c.w);
                        rot = Quaternion.Slerp(a, c, g);
                    }
                    else rot = k.rotK[j];
                }
                local = Matrix4x4.TRS(pos, rot, Vector3.one);
                return true;
            }
        }

        /// One clip of the performance with the vehicle's clip (null: the vehicle keeps its rest).
        public sealed class Block
        {
            public string name; public float start, duration; public bool looping;
            /// An additive block (the ATV performances' ATVRider_AD_* clips: PelvisDown, PelvisBackward, StuntStart): not a step of the timeline but a clip laid
            /// over the pose for the whole span [start, start + timeScale * duration] (build_perf.c: the block's end), its own clip run once over that span
            /// (PerformanceAnimator sets the clip's AnimationPercent to the fraction of the span), the weight addMax ramped by addIn / addOut.
            public bool additive; public float timeScale = 1f, addMax = 1f, addIn, addOut = 1f;
            public float Span => timeScale * duration;
            public ReflexRiderAnim rider; public VehicleClip vehicle;
            /// The clip's own length (seconds): the rider's (the performance's duration is the same in frames of 1/30 s).
            public float Length => rider != null ? rider.length : duration;
        }

        /// A hash mark of the IK: at `time` (seconds on the performance's timeline) the solver `pin` (0 left hand, 1 right hand, 2 left foot, 3 right
        /// foot) takes hold of its locator (hold) or lets go, blended over `duration` seconds.
        public struct Mark { public float time, duration; public int pin; public bool hold; }
        /// The marks in time order.
        public readonly List<Mark> marks = new List<Mark>();
        /// The performance is the mirrored twin of another (its clips are the left one's).
        public bool mirrored;

        public readonly string name;      // the StuntTable name ("BarHop_Air")
        public readonly bool atv;
        /// The blocks in timeline order (at one start the plain steps come before the additive blocks).
        public readonly List<Block> blocks = new List<Block>();
        /// The seconds the Hold block plays (the loop repeated whole times; 0: the performance as authored, one pass).
        public const float DefaultHoldSeconds = 1.6f;

        ReflexStuntAnim(string name, bool atv) { this.name = name; this.atv = atv; }

        static readonly Dictionary<string, ReflexStuntAnim> cache = new Dictionary<string, ReflexStuntAnim>(StringComparer.Ordinal);
        /// The last Load's problem (null: none; "no performance" for the physics tricks).
        public static string Problem { get; private set; }

        /// The trick's clips, or null when the install has no performance for it (Problem says why). Cached.
        public static ReflexStuntAnim Load(string stunt, bool atv)
        {
            string key = (atv ? "ATV|" : "MX|") + stunt;
            lock (cache) if (cache.TryGetValue(key, out var hit)) { if (hit == null) Problem = "no performance"; return hit; }
            ReflexStuntAnim result = null; Problem = null;
            try
            {
                string prefix = atv ? "ATV" : "MX";
                var install = VehicleCatalog.Shared.install;
                var asset = install.Find("Animations", "Animations", prefix + "Rider_" + stunt, "perfdat");
                if (asset == null) Problem = "no performance";
                else
                {
                    var root = BxmlData.Xml(install.Read(asset));
                    BxmlData.Check(root.tag == "Performance", "Performance root");
                    var list = root.Child("AnimBlocks");
                    var a = new ReflexStuntAnim(stunt, atv);
                    if (list != null)
                        foreach (var n in list.children.Where(x => x.tag == "AnimBlock"))
                        {
                            float Num(string key, float def) => n.attributes.TryGetValue(key, out var o) && o != null ? Convert.ToSingle(o, System.Globalization.CultureInfo.InvariantCulture) : def;
                            var b = new Block
                            {
                                name = n.S("name"), start = Convert.ToSingle(n.attributes.TryGetValue("start", out var s) ? s : 0) / 30f,
                                duration = Convert.ToSingle(n.attributes.TryGetValue("duration", out var d) ? d : 0) / 30f,
                                looping = n.attributes.TryGetValue("looping", out var l) && Convert.ToBoolean(l),
                                additive = n.attributes.TryGetValue("additive", out var ad) && Convert.ToBoolean(ad),
                                timeScale = Num("timeScale", 1f), addMax = Num("addMax", 1f), addIn = Num("addIn", 0f), addOut = Num("addOut", 1f),
                            };
                            b.rider = ReflexRiderAnim.Load("Animations", "Animations", b.name);
                            if (b.rider == null) throw new InvalidOperationException("the install lacks the rider clip " + b.name);
                            // the vehicle's clip: the same name with Vehicle for Rider (MXVehicle_ST_Barhop_In); a block without one leaves the vehicle at rest
                            // (an additive block moves only the rider's bones)
                            int at = b.name.IndexOf("Rider_", StringComparison.Ordinal);
                            if (at >= 0 && !b.additive) b.vehicle = VehicleClip.Load(b.name.Substring(0, at) + "Vehicle_" + b.name.Substring(at + 6));
                            a.blocks.Add(b);
                        }
                    var attrs = root.Child("Attributes");
                    a.mirrored = attrs != null && attrs.attributes.TryGetValue("Mirrored", out var mir) && mir != null && Convert.ToBoolean(mir);
                    var hash = root.Child("HashMarks");
                    if (hash != null)
                        foreach (var n in hash.children.Where(x => x.tag == "HashMark"))
                        {
                            int type = n.I("type"); if (type < 0 || type > 7) continue;
                            // (build_perf.c: the duration in frames, a quarter second without one)
                            float d = n.attributes.TryGetValue("duration", out var dv) && dv != null ? Convert.ToSingle(dv, System.Globalization.CultureInfo.InvariantCulture) / 30f : 0.25f;
                            a.marks.Add(new Mark { time = n.I("tick") / 30f, duration = d, pin = (type & 3) ^ (a.mirrored ? 1 : 0), hold = type < 4 });
                        }
                    a.marks.Sort((x, y) => x.time.CompareTo(y.time));
                    a.blocks.Sort((x, y) => { int c = x.start.CompareTo(y.start); return c != 0 ? c : x.additive.CompareTo(y.additive); });   // the plain steps first at one start
                    // the vehicle's rest: its nodes where the first step's clip starts
                    var first = a.blocks.FirstOrDefault(x => !x.additive)?.vehicle;
                    if (first != null) foreach (var node in first.Nodes) if (first.Local(node, 0f, out var rest)) a.vehicleRest[node] = rest.inverse;
                    if (a.blocks.Count == 0) Problem = "no clips"; else result = a;
                }
            }
            catch (Exception e) { Problem = e.Message; Debug.LogWarning("[StuntAnim] " + stunt + ": " + e.Message); result = null; }
            lock (cache) cache[key] = result;
            return result;
        }

        /// The length of the preview (seconds): the clips in order, the looping one for holdSeconds (rounded to whole loops, at least one).
        public float Length(float holdSeconds = DefaultHoldSeconds)
        {
            float t = 0;
            foreach (var b in blocks) if (!b.additive) t += b.looping ? Mathf.Max(1, Mathf.Round(holdSeconds / Mathf.Max(0.1f, b.Length))) * b.Length : b.Length;
            return t;
        }

        /// The clip and the time inside it at the preview's time t (past the end: the last frame of the last clip).
        public Block At(float t, out float local, float holdSeconds = DefaultHoldSeconds)
        {
            Block last = null;
            foreach (var b in blocks)
            {
                if (b.additive) continue;
                float len = b.looping ? Mathf.Max(1, Mathf.Round(holdSeconds / Mathf.Max(0.1f, b.Length))) * b.Length : b.Length;
                last = b;
                if (t < len) { local = b.looping ? t % Mathf.Max(0.01f, b.Length) : t; return b; }
                t -= len;
            }
            local = last != null ? last.Length : 0f; return last;
        }

        readonly Dictionary<string, Matrix4x4> vehicleRest = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);   // per node: inverse(rest local)
        /// The vehicle's nodes the block's clip moves at the time inside it, each as its placement against its rest (inverse(rest local) * local:
        /// laid over the node's own rest placement, FeGarage.SetBikeNodes). `into` is cleared first; empty: the vehicle at rest.
        public void Vehicle(Block b, float local, Dictionary<string, Matrix4x4> into)
        {
            into.Clear();
            if (b?.vehicle == null) return;
            foreach (var kv in vehicleRest) if (b.vehicle.Local(kv.Key, local, out var m)) into[kv.Key] = kv.Value * m;
        }

        /// How firmly each solver holds its locator at the performance time (the base block's start plus the time inside it): into[0..3] for the left
        /// hand, right hand, left foot, right foot; 1 on the locator, 0 where the clip has the limb. All four hold until a mark lets go.
        public void Pins(float performanceTime, float[] into)
        {
            for (int k = 0; k < 4; k++)
            {
                float from = 1f, to = 1f, at = 0f, over = 0f;
                foreach (var m in marks)
                {
                    if (m.time > performanceTime) break;
                    if (m.pin != k) continue;
                    from = Blend(from, to, at, over, m.time); to = m.hold ? 1f : 0f; at = m.time; over = m.duration;
                }
                into[k] = Blend(from, to, at, over, performanceTime);
            }
        }
        static float Blend(float from, float to, float at, float over, float time) => over > 1e-5f ? Mathf.Lerp(from, to, Mathf.Clamp01((time - at) / over)) : to;

        /// The additive blocks active at the performance time (the base block's start plus the time inside it): each clip at its fraction of the block's span,
        /// weighted as the performer does (performance_clip_weight: addMax, ramped in over addIn and out after addOut). `into` is cleared first.
        public void Additives(float performanceTime, List<ReflexRiderAnim.Additive> into)
        {
            into.Clear();
            foreach (var b in blocks)
            {
                if (!b.additive || b.rider == null) continue;
                float span = Mathf.Max(1e-4f, b.Span);
                if (performanceTime < b.start || performanceTime > b.start + span) continue;
                float f = (performanceTime - b.start) / span, w = b.addMax;
                if (b.addIn > f) w = f / b.addIn * w;
                if (f > b.addOut) w = (1f - (f - b.addOut) / Mathf.Max(1e-4f, 1f - b.addOut)) * w;
                into.Add(new ReflexRiderAnim.Additive { anim = b.rider, time = Mathf.Min(f, 0.9999f) * b.rider.length, weight = w });
            }
        }
    }
}
