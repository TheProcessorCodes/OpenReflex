using System;
using System.Collections.Generic;
using UnityEngine;

namespace Reflex.Port.OriginalWorld
{
    // OPEN REFLEX: CRASH DUST (issue 105). Dirt and dust where a fallen rider and a fallen bike hit and slide over the ground. Not in the
    // original game; drawing only (nothing goes back to the simulation, so races, ghosts and online stay as they are).
    //
    //   what hits     every rider's body parts (helmet, chest, hips, shoulders, elbows, hands, knees, boots: the game's own bones) and
    //                 every bike's parts (bar ends, pegs, fenders, seat, frame: its model nodes), each on its own, against the core's
    //                 collision height grid (OriginalTerrain.CoreHeightAt). A rider on the bike raises nothing: the rider's parts count
    //                 once the rider has left the seat or the bike is down, the bike's low parts (pegs, frame) once it lies over.
    //   how           a part that lands throws a burst sized by how hard it came down (its own speed into the ground) and by the part
    //                 (hips and chest raise more than a hand); a part that slides trails dirt for as long and as fast as it slides. The
    //                 dirt goes where the part was going: flung ahead and up from the ground's own slope, the dust left behind to
    //                 spread, rise a little and thin out. Nothing is timed or scripted: a tumble puffs at every landing.
    //   the look      the tyres' own particles. The game's wheel emitters pick the sprites and the colour by the ground under the wheel;
    //                 this reads them from the live particles around the wheels (the dirt clumps, the roost sprays, the dust puffs) and
    //                 draws its own with the same atlas frames and colours, through the same renderer (OriginalParticles): same
    //                 lighting, soft edges, replays (the replay records the drawn particle list).
    //
    // Units: feet and seconds, like the game. OPTIONS > VIDEO > CRASH DUST (default ON) turns it off for this player; REFLEX_CRASH_DUST=0
    // (developers, tests) forces it off whatever the option says.
    public sealed class ReflexCrashDust
    {
        static readonly bool EnvOff = Environment.GetEnvironmentVariable("REFLEX_CRASH_DUST") == "0";
        /// OPTIONS > VIDEO > CRASH DUST: 0 OFF, 1 ON (default). Applies at once (a crash already raising dirt stops drawing it).
        public static int Setting { get => Mathf.Clamp(Reflex.Port.Options.ReflexSave.GetInt("Options.CrashDust", 1), 0, 1); set => Reflex.Port.Options.ReflexSave.SetInt("Options.CrashDust", Mathf.Clamp(value, 0, 1)); }
        public static bool Enabled => !EnvOff && Setting == 1;
        public const int MaxOwn = 2500;

        /// The list to draw this frame (the game's particles with the crash dust merged in), valid after Step returned true.
        public ReflexParticle[] Output { get; private set; }
        public int OutputCount { get; private set; }
        public ReflexParticleInfo OutputInfo { get; private set; }
        /// Live crash particles, and the totals since the world started (tests / probes).
        public int Count => count;
        public int Impacts { get; private set; }
        public int Emitted { get; private set; }
        /// Landings and slide particles by source (tests): [0] riders, [1] bikes.
        public readonly int[] Landings = new int[2], Slides = new int[2];
        public string LookSummary => $"dust {looks[Dust].Count} spray {looks[Spray].Count} clump {looks[Clump].Count}";

        // ---------------------------------------------------------------------------------------------------- the parts
        struct Probe { public int index; public float radius, weight; public bool low; }
        static Probe P(int index, float radius, float weight, bool low = false) => new Probe { index = index, radius = radius, weight = weight, low = low };
        // MXRider_Hierarchy bones (69): the height of the joint over the ground when that part lies on it (measured on a wrecked rider)
        const int BoneRoot = 0, BoneCount = 69;
        static readonly int[] Wrists = { 12, 41 }; const float GripFeet = 1.2f;
        static readonly Probe[] RiderProbes =
        {
            P(31, 0.75f, 1.0f),                      // head (helmet)
            P(6, 0.95f, 1.6f), P(BoneRoot, 1.05f, 1.7f),   // chest, hips
            P(10, 0.60f, 0.8f), P(39, 0.60f, 0.8f),  // shoulders
            P(11, 0.50f, 0.5f), P(40, 0.50f, 0.5f),  // elbows
            P(12, 0.45f, 0.4f), P(41, 0.45f, 0.4f),  // hands
            P(61, 0.60f, 0.7f), P(64, 0.60f, 0.7f),  // knees
            P(62, 0.60f, 0.6f), P(65, 0.60f, 0.6f),  // boots
        };
        sealed class BikeProbes { public Probe[] probes; public int[] wheels, hands; public int seat = -1; }
        readonly Dictionary<string[], BikeProbes> bikeProbes = new Dictionary<string[], BikeProbes>();
        static bool Has(string s, string part) => s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        BikeProbes ProbesFor(string[] nodes)
        {
            if (nodes == null) return null;
            if (bikeProbes.TryGetValue(nodes, out var b)) return b;
            var list = new List<Probe>(); var wheels = new List<int>(); var hands = new List<int>(); b = new BikeProbes();
            // (the height of each node over the ground with the bike lying on its side, measured: bar end 0.75..1.0, peg 0.65, front fender
            // tip 0.2..0.65, rear fender tip 1.3, frame 1.25..1.45, swing arm 1.1, hubs 0.75..0.9)
            for (int i = 0; i < nodes.Length; i++)
            {
                string n = nodes[i] ?? "";
                if (Has(n, "Tire")) { wheels.Add(i); list.Add(P(i, 1.0f, 0.8f, true)); }   // a wheel on its side (upright, the tyres raise the game's own)
                else if (Has(n, "Wheel")) continue;
                else if (Has(n, "RiderLocator")) b.seat = i;
                else if (Has(n, "_Hand")) { hands.Add(i); list.Add(P(i, 0.95f, 0.8f)); }   // the bar ends
                else if (Has(n, "_Foot")) list.Add(P(i, 0.85f, 0.8f, true));        // the pegs
                else if (Has(n, "FenderVIB")) list.Add(P(i, Has(n, "BCK") ? 1.2f : 0.8f, 0.7f));   // the fender tips
                else if (Has(n, "Swingarm")) list.Add(P(i, 1.3f, 1.0f, true));
                else if (i == 0) list.Add(P(i, 1.5f, 1.6f, true));                  // the frame (engine cases, tank, seat)
            }
            b.probes = list.ToArray(); b.wheels = wheels.ToArray(); b.hands = hands.ToArray();
            bikeProbes[nodes] = b;
            return b;
        }

        // one rider + bike (key 0: the local rider, 1 + slot: the others)
        sealed class Body
        {
            public Vector3[] riderPrev = new Vector3[RiderProbes.Length], bikePrev;
            public bool[] riderTouch = new bool[RiderProbes.Length], bikeTouch;
            public float[] riderCarry = new float[RiderProbes.Length], bikeCarry;
            public bool riderValid, bikeValid; public double seen;
        }
        readonly Dictionary<int, Body> bodies = new Dictionary<int, Body>();

        // ---------------------------------------------------------------------------------------------------- the look
        const int Dust = 0, Spray = 1, Clump = 2;
        struct Look { public float u, v, uo, vo, pivotX, pivotY; public uint rgb; public float alpha, size; public double seen; public Vector3 at; }
        readonly List<Look>[] looks = { new List<Look>(), new List<Look>(), new List<Look>() };
        string lookAtlas;
        ReflexParticleInfo lit; bool haveLit;   // the game's last particle frame with an atlas and brightness
        readonly List<Vector3> wheelHubs = new List<Vector3>();

        // ---------------------------------------------------------------------------------------------------- the particles
        struct Mote
        {
            public Vector3 p, v;
            public float age, life, size0, size1, rot, spin, alpha, drag, gravity, lift;
            public int kind; public Look look;
        }
        readonly Mote[] motes = new Mote[MaxOwn];
        int count;
        readonly ReflexParticle[] own = new ReflexParticle[MaxOwn];
        readonly float[] ownDepth = new float[MaxOwn];
        readonly int[] ownOrder = new int[MaxOwn];
        double lastTime = double.NaN;
        uint rng = 0x9e3779b9u;
        OriginalTerrain ground;

        float Rand() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng & 0xffffff) / 16777216f; }
        float Rand(float a, float b) => a + (b - a) * Rand();
        Vector3 RandUnit() { float a = Rand(0f, Mathf.PI * 2f), y = Rand(-1f, 1f), r = Mathf.Sqrt(1f - y * y); return new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a)); }

        public void Reset() { bodies.Clear(); count = 0; lastTime = double.NaN; for (int k = 0; k < 3; k++) looks[k].Clear(); lookAtlas = null; haveLit = false; Impacts = Emitted = 0; Landings[0] = Landings[1] = Slides[0] = Slides[1] = 0; }

        /// One presented moment. time: the presentation clock; v: the frame as drawn; nodeNames: a slot's bike model node names (-1: the local
        /// bike). Returns true when Output holds the list to draw (crash particles are alive); false: draw the game's own list as before.
        public bool Step(double time, OriginalSimulation.Results v, OriginalTerrain terrain, Camera cam, Func<int, string[]> nodeNames, bool coreFrameNew)
        {
            if (!Enabled || v == null || !terrain) { count = 0; return false; }
            ground = terrain; now = time;
            if (!string.IsNullOrEmpty(v.particleInfo.texture)) { lit = v.particleInfo; haveLit = true; }
            float dt = double.IsNaN(lastTime) ? 0f : (float)(time - lastTime);
            bool jump = double.IsNaN(lastTime) || dt < 0f || dt > 0.25f;   // a restart, a reset, a long hitch: nothing can be said about speeds
            lastTime = time;
            if (jump) { foreach (var b in bodies.Values) b.riderValid = b.bikeValid = false; dt = 0f; }

            wheelHubs.Clear();
            Track(0, time, dt, v.riderPose, v.riderBones, v.bikePose, v.bikeNodes, nodeNames?.Invoke(-1), cam);
            for (int i = 0; i < v.slotCount; i++)
            {
                if (i >= v.slotBikeNodes.Length || i >= v.slotRiderBones.Length) break;
                Track(1 + v.slots[i], time, dt, v.slotRiderPose[i], v.slotRiderBones[i], v.slotBikePose[i], v.slotBikeNodes[i], nodeNames?.Invoke(v.slots[i]), cam);
            }
            if (coreFrameNew) Learn(v, time);
            if (dt > 0f) Simulate(dt);
            if (count == 0) return false;
            Build(v, cam);
            return true;
        }

        // ---------------------------------------------------------------------------------------------------- contact
        static Vector3 At(float[] m, int index) => new Vector3(m[index * 16 + 12], m[index * 16 + 13], m[index * 16 + 14]);
        bool Height(Vector3 p, out float h) { h = ground.CoreHeightAt(p.x, p.z, out bool have); return have; }
        Vector3 Normal(Vector3 p)
        {
            const float e = 1.5f;
            if (!Height(p + new Vector3(e, 0, 0), out float xr) || !Height(p - new Vector3(e, 0, 0), out float xl) || !Height(p + new Vector3(0, 0, e), out float zf) || !Height(p - new Vector3(0, 0, e), out float zb)) return Vector3.up;
            return new Vector3(xl - xr, 2f * e, zb - zf).normalized;
        }

        void Track(int key, double time, float dt, float[] riderPose, int riderBones, float[] bikePose, int bikeNodes, string[] names, Camera cam)
        {
            bool haveBike = bikePose != null && bikeNodes > 0 && bikePose.Length >= bikeNodes * 16;
            bool haveRider = riderPose != null && riderBones == BoneCount && riderPose.Length >= BoneCount * 16;
            if (!haveBike && !haveRider) return;
            if (!bodies.TryGetValue(key, out var b)) bodies[key] = b = new Body();
            if (time - b.seen > 0.25) b.riderValid = b.bikeValid = false;   // not seen for a while (a far rider, a hidden one)
            b.seen = time;
            Vector3 origin = haveBike ? At(bikePose, 0) : At(riderPose, BoneRoot);
            // far from the viewer: nothing to see (and a far rider's skeleton is not evaluated every frame)
            if (cam && (cam.transform.position - origin).sqrMagnitude > 500f * 500f) { b.riderValid = b.bikeValid = false; return; }

            var set = haveBike ? ProbesFor(names) : null;
            if (set != null && bikeNodes < names.Length) set = null;
            bool bikeDown = false; Vector3 seat = origin;
            if (set != null)
            {
                Vector3 hubs = Vector3.zero;
                foreach (int w in set.wheels) { var hub = At(bikePose, w); hubs += hub; wheelHubs.Add(hub); }
                if (set.seat >= 0) seat = At(bikePose, set.seat);
                if (set.wheels.Length > 0)
                {
                    // down: over on its side (the bars stand on end) or on its back (the bars under the axles), measured from the ground's
                    // own slope, so a bike leant into a berm is up. Without bar nodes: the seat no longer over the axles.
                    Vector3 n = Normal(origin), axles = hubs / set.wheels.Length;
                    if (set.hands.Length == 2)
                    {
                        Vector3 a = At(bikePose, set.hands[0]), c = At(bikePose, set.hands[1]), across = a - c, up = (a + c) * 0.5f - axles;
                        bikeDown = across.sqrMagnitude > 0.01f && Mathf.Abs(Vector3.Dot(across.normalized, n)) > 0.8f || up.sqrMagnitude > 0.01f && Vector3.Dot(up.normalized, n) < 0.25f;
                    }
                    else { Vector3 up = seat - axles; bikeDown = up.sqrMagnitude > 0.25f && Vector3.Dot(up.normalized, n) < 0.3f; }
                }
                if (b.bikePrev == null || b.bikePrev.Length != set.probes.Length) { b.bikePrev = new Vector3[set.probes.Length]; b.bikeTouch = new bool[set.probes.Length]; b.bikeCarry = new float[set.probes.Length]; b.bikeValid = false; }
                for (int i = 0; i < set.probes.Length; i++)
                {
                    var pr = set.probes[i]; Vector3 p = At(bikePose, pr.index);
                    if (b.bikeValid && dt > 0f && (!pr.low || bikeDown)) Contact(pr, p, b.bikePrev[i], dt, ref b.bikeTouch[i], ref b.bikeCarry[i], true);
                    else b.bikeTouch[i] = false;
                    b.bikePrev[i] = p;
                }
                b.bikeValid = true;
            }
            else b.bikeValid = false;

            if (haveRider)
            {
                // off the bike (thrown, or lying beside it) or down with it; a rider in the seat raises nothing
                bool off = set == null || bikeDown;
                if (!off && set.hands.Length == 2)
                {   // both hands off the grips: thrown (a rider standing, or hanging off in a stunt, still holds on)
                    off = true;
                    Vector3 a = At(bikePose, set.hands[0]), c = At(bikePose, set.hands[1]);
                    foreach (int wrist in Wrists) { Vector3 h = At(riderPose, wrist); if ((h - a).sqrMagnitude < GripFeet * GripFeet || (h - c).sqrMagnitude < GripFeet * GripFeet) { off = false; break; } }
                }
                else if (!off) off = (At(riderPose, BoneRoot) - seat).sqrMagnitude > 4f * 4f;
                for (int i = 0; i < RiderProbes.Length; i++)
                {
                    var pr = RiderProbes[i]; Vector3 p = At(riderPose, pr.index);
                    if (b.riderValid && dt > 0f && off) Contact(pr, p, b.riderPrev[i], dt, ref b.riderTouch[i], ref b.riderCarry[i], false);
                    else b.riderTouch[i] = false;
                    b.riderPrev[i] = p;
                }
                b.riderValid = true;
            }
            else b.riderValid = false;
        }

        void Contact(Probe pr, Vector3 p, Vector3 prev, float dt, ref bool touching, ref float carry, bool metal)
        {
            Vector3 vel = (p - prev) / dt;
            float speed = vel.magnitude;
            if (speed > 400f) { touching = false; return; }             // put somewhere else (a reset), not moved there
            if (!Height(p, out float h)) { touching = false; return; }
            float gap = p.y - h;
            if (gap < -4f) { touching = false; return; }                // under the grid: on something else (a bridge deck's underside, a model)
            bool was = touching;
            touching = gap < pr.radius + (was ? 0.25f : 0f);
            if (!touching) { carry = 0f; return; }
            Vector3 n = Normal(p);
            float into = -Vector3.Dot(vel, n);
            Vector3 along = vel + n * into; float slide = along.magnitude;
            Vector3 at = new Vector3(p.x, h + 0.1f, p.z);
            if (!was)
            {
                // landed: by how hard it came down, and a share of how fast it was going
                float hit = Mathf.Max(into, 0f) + slide * 0.3f;
                if (hit < 4f) return;
                float s = Mathf.Clamp01((hit - 4f) / 36f);              // 4 ft/s: a touch; 40 ft/s and up: everything
                Impacts++; Landings[metal ? 1 : 0]++;
                Burst(at, n, along, s, pr.weight, metal);
            }
            else if (slide > 5f)
            {
                // sliding: so much dirt a foot of ground
                float rate = Mathf.Min(slide, 90f) * 1.1f * pr.weight;
                carry += rate * dt;
                int nNow = (int)carry; carry -= nNow; Slides[metal ? 1 : 0] += nNow;
                float s = Mathf.Clamp01(slide / 70f);
                for (int i = 0; i < nNow; i++) Trail(Vector3.Lerp(at, at - along * dt, Rand()), n, along, s, pr.weight, i);
            }
        }

        // ---------------------------------------------------------------------------------------------------- emission
        bool Pick(int kind, Vector3 at, out Look look)
        {
            // the kind's own sprites; without any, the nearest kind's (a dust cloud of roost sprays, a clump of sprays). What tyres raised
            // near here a moment ago comes first (the ground here), then whatever the level's tyres raise
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < 3; k++)
                {
                    int c = kind == Dust ? (k == 0 ? Dust : k == 1 ? Spray : Clump) : kind == Spray ? (k == 0 ? Spray : k == 1 ? Clump : Dust) : (k == 0 ? Clump : k == 1 ? Spray : Dust);
                    var list = looks[c]; if (list.Count == 0) continue;
                    int start = (int)(Rand() * list.Count) % list.Count;
                    for (int i = 0; i < list.Count; i++)
                    {
                        var l = list[(start + i) % list.Count];
                        if (pass == 0 && ((l.at - at).sqrMagnitude > HereFeet * HereFeet || now - l.seen > HereSeconds)) continue;
                        look = l; return true;
                    }
                }
            look = default; return false;
        }
        const float HereFeet = 60f; const double HereSeconds = 8.0;
        double now;

        // the dirt's colour for a dust cloud: thin dust is paler than the clods it came from
        static uint Pale(uint rgb, float t)
        {
            float r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255;
            float top = Mathf.Max(r, 1f), k = Mathf.Lerp(1f, 205f / top, t);
            return ((uint)Mathf.Min(255f, r * k) << 16) | ((uint)Mathf.Min(255f, g * k) << 8) | (uint)Mathf.Min(255f, b * k);
        }

        void Add(int kind, Vector3 p, Vector3 v, float life, float size0, float size1, float alpha, float drag, float gravity, float lift)
        {
            if (!Pick(kind, p, out var look)) return;
            int i;
            if (count < MaxOwn) i = count++;
            else
            {   // full: the oldest share of its life goes (a long pile-up)
                i = 0; float worst = -1f;
                for (int k = 0; k < 16; k++) { int c = (int)(Rand() * MaxOwn) % MaxOwn; float a = motes[c].age / motes[c].life; if (a > worst) { worst = a; i = c; } }
            }
            // drawn as its own kind whatever sprite stood in: a cloud is pale and thin, a clod is the ground's colour
            if (kind == Dust) look.rgb = Pale(look.rgb, look.alpha > 0.55f ? 0.9f : 0.5f);
            else { float k = Mathf.Clamp(look.size, 0.03f, 1.6f); size0 *= k; size1 *= k; }   // clods and sprays at the size the tyres throw that sprite
            motes[i] = new Mote { p = p, v = v, age = 0f, life = life, size0 = size0, size1 = size1, rot = Rand(0f, Mathf.PI * 2f), spin = Rand(-0.5f, 0.5f), alpha = alpha, drag = drag, gravity = gravity, lift = lift, kind = kind, look = look };
            Emitted++;
        }

        Vector3 Sideways(Vector3 n) { Vector3 r = RandUnit(); r -= n * Vector3.Dot(r, n); return r.sqrMagnitude > 1e-4f ? r.normalized : Vector3.Cross(n, Vector3.right).normalized; }

        const float DustLinger = 1f;   // seconds every dust cloud hangs on top of its own life
        // a part landed: s 0..1 how hard, weight the part
        void Burst(Vector3 at, Vector3 n, Vector3 along, float s, float weight, bool metal)
        {
            float w = Mathf.Sqrt(weight);
            // the cloud: pushed out along the ground from under the part, more of it ahead; it spreads and hangs
            int dust = Mathf.RoundToInt(Mathf.Lerp(4f, 22f, s) * weight);
            for (int i = 0; i < dust; i++)
            {
                Vector3 side = Sideways(n);
                Vector3 vel = side * Rand(1.5f, 7f) * (0.4f + s) + along * Rand(0.15f, 0.55f) + n * Rand(0.5f, 4.5f) * (0.5f + s);
                Add(Dust, at + side * Rand(0f, 0.8f) * w, vel, Rand(2.4f, 5.0f) * (0.8f + 0.4f * s) + DustLinger, Rand(0.8f, 1.5f) * w, Rand(4.5f, 9.5f) * (0.7f + 0.6f * s) * w, Rand(0.7f, 1f) * (0.6f + 0.4f * s), 2.2f, 0f, Rand(0.4f, 1.3f));
            }
            // the roost: dirt thrown up and on, the way the part was going
            int spray = Mathf.RoundToInt(Mathf.Lerp(1f, 5f, s) * weight);
            for (int i = 0; i < spray; i++)
            {
                Vector3 vel = along * Rand(0.25f, 0.6f) + n * Rand(4f, 13f) * (0.4f + s) + Sideways(n) * Rand(0f, 4f);
                Add(Spray, at, vel, Rand(0.5f, 1.0f), Rand(0.5f, 0.8f) * w, Rand(1.3f, 2.2f) * w, Rand(0.7f, 1f), 1.2f, 18f, 0f);
            }
            // clods: thrown clear, they fall back
            int clumps = Mathf.RoundToInt(Mathf.Lerp(2f, 12f, s) * weight * (metal ? 1.2f : 1f));
            for (int i = 0; i < clumps; i++)
            {
                Vector3 vel = along * Rand(0.3f, 0.9f) + n * Rand(5f, 18f) * (0.35f + s) + Sideways(n) * Rand(0f, 7f) * (0.5f + s);
                Add(Clump, at + n * 0.2f, vel, Rand(0.6f, 1.4f), Rand(0.6f, 1.15f), 0f, 1f, 0.3f, 32f, 0f);
            }
        }

        // a part slides: s 0..1 how fast
        void Trail(Vector3 at, Vector3 n, Vector3 along, float s, float weight, int i)
        {
            float w = Mathf.Sqrt(weight), pick = Rand();
            if (pick < 0.55f)
            {
                Vector3 vel = along * Rand(0.08f, 0.35f) + n * Rand(0.4f, 2.6f) + Sideways(n) * Rand(0f, 2.0f);
                Add(Dust, at + Sideways(n) * Rand(0f, 0.5f), vel, Rand(2.2f, 4.4f) * (0.7f + 0.5f * s) + DustLinger, Rand(0.6f, 1.2f) * w, Rand(4.0f, 8.0f) * (0.6f + 0.6f * s) * w, Rand(0.65f, 1f) * (0.55f + 0.45f * s), 2.4f, 0f, Rand(0.4f, 1.2f));
            }
            else if (pick < 0.75f)
            {
                Vector3 vel = along * Rand(0.2f, 0.5f) + n * Rand(2f, 7f) * (0.4f + s) + Sideways(n) * Rand(0f, 2f);
                Add(Spray, at, vel, Rand(0.4f, 0.8f), Rand(0.4f, 0.7f) * w, Rand(1.1f, 1.8f) * w, Rand(0.6f, 0.95f), 1.4f, 16f, 0f);
            }
            else
            {
                Vector3 vel = along * Rand(0.3f, 0.8f) + n * Rand(2f, 9f) * (0.4f + s) + Sideways(n) * Rand(0f, 4f);
                Add(Clump, at + n * 0.15f, vel, Rand(0.5f, 1.1f), Rand(0.5f, 1.1f), 0f, 1f, 0.3f, 32f, 0f);
            }
        }

        // ---------------------------------------------------------------------------------------------------- simulate
        void Simulate(float dt)
        {
            for (int i = 0; i < count; i++)
            {
                ref var m = ref motes[i];
                m.age += dt;
                bool dead = m.age >= m.life;
                if (!dead)
                {
                    m.v *= Mathf.Exp(-m.drag * dt);
                    m.v.y += (m.lift * (1f - m.age / m.life) - m.gravity) * dt;
                    m.p += m.v * dt; m.rot += m.spin * dt;
                    if (m.kind != Dust && m.v.y < 0f && Height(m.p, out float h) && m.p.y < h) dead = true;   // back in the dirt
                    else if (m.kind == Dust && Height(m.p, out float hd) && m.p.y < hd + 0.2f) { m.p.y = hd + 0.2f; if (m.v.y < 0f) m.v.y = 0f; }   // a cloud rolls over the ground, not into it
                }
                if (dead) { motes[i] = motes[--count]; i--; }
            }
        }

        // ---------------------------------------------------------------------------------------------------- the tyres' look
        void Learn(OriginalSimulation.Results v, double time)
        {
            if (v.particles == null || v.particleCount <= 0) return;
            string atlas = v.particleInfo.texture ?? "";
            if (atlas != lookAtlas) { for (int k = 0; k < 3; k++) looks[k].Clear(); lookAtlas = atlas; }
            if (wheelHubs.Count == 0) return;
            int normal = Math.Min(v.particleInfo.normal, v.particleCount);
            for (int i = 0; i < normal; i++)
            {
                ref var p = ref v.particles[i];
                uint c = p.color; int a = (int)(c >> 24), r = (int)((c >> 16) & 255), g = (int)((c >> 8) & 255), b = (int)(c & 255);
                if (a < 8 || r - b < 14 || g < b || p.color1 != 0xffffffffu) continue;   // dirt is brown; exhaust and mist are grey or blue
                // the tyres' dirt is found at the wheels (clods and sprays are born there); the dust they leave is found near the bikes
                int kind = p.scale < 0.75f ? Clump : p.scale < 1.8f ? Spray : Dust;
                if (kind == Dust && a > 150) continue;
                float reach = kind == Dust ? 60f : 5f, best = float.MaxValue;
                for (int w = 0; w < wheelHubs.Count; w++) { var d = wheelHubs[w]; float dx = d.x - p.px, dy = d.y - p.py, dz = d.z - p.pz, q = dx * dx + dy * dy + dz * dz; if (q < best) best = q; }
                if (best > reach * reach) continue;
                var list = looks[kind]; int at = -1;
                for (int k = 0; k < list.Count; k++) if (list[k].uo == p.uOffset && list[k].vo == p.vOffset && list[k].u == p.uScale && list[k].v == p.vScale) { at = k; break; }
                var look = new Look { u = p.uScale, v = p.vScale, uo = p.uOffset, vo = p.vOffset, pivotX = p.pivotX, pivotY = p.pivotY, rgb = c & 0xffffffu, alpha = a / 255f, size = Mathf.Max(p.sizeX, p.sizeY) * p.scale, seen = time, at = new Vector3(p.px, p.py, p.pz) };
                if (at >= 0) { look.alpha = Mathf.Max(look.alpha, list[at].alpha); look.size = Mathf.Lerp(list[at].size, look.size, 0.05f); list[at] = look; }   // (the sprite's usual size: a clod, or grit a fraction of an inch across)
                else if (list.Count < 12) list.Add(look);
                else { int old = 0; for (int k = 1; k < list.Count; k++) if (list[k].seen < list[old].seen) old = k; list[old] = look; }
            }
        }

        // ---------------------------------------------------------------------------------------------------- the drawn list
        void Build(OriginalSimulation.Results v, Camera cam)
        {
            Vector3 eye = cam ? cam.transform.position : Vector3.zero, fwd = cam ? cam.transform.forward : Vector3.forward;
            for (int i = 0; i < count; i++)
            {
                ref var m = ref motes[i];
                float t = m.age / m.life;
                float size, alpha;
                if (m.kind == Clump) { size = m.size0; alpha = m.alpha * Mathf.Clamp01((1f - t) * 5f); }
                else
                {
                    size = Mathf.Lerp(m.size0, m.size1, 1f - Mathf.Exp(-3.2f * t));   // quick at first, then it only drifts wider
                    float fadeIn = Mathf.Clamp01(t * (m.kind == Dust ? 14f : 30f)), fadeOut = m.kind == Dust ? Mathf.Pow(1f - t, 1.6f) : Mathf.Clamp01((1f - t) * 2.5f);
                    // a cloud's own peak: what the game's dust shows at most, and never a solid blob
                    float peak = m.kind == Dust ? Mathf.Clamp(m.look.alpha * 2f, 0.5f, 0.78f) : Mathf.Max(m.look.alpha, 0.6f);
                    alpha = m.alpha * peak * fadeIn * fadeOut;
                }
                uint a8 = (uint)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                own[i] = new ReflexParticle
                {
                    px = m.p.x, py = m.p.y, pz = m.p.z, sizeX = size, sizeY = size, pivotX = m.look.pivotX, pivotY = m.look.pivotY, scale = 1f, rotation = m.rot,
                    color = (a8 << 24) | m.look.rgb, color1 = 0xffffffffu, uScale = m.look.u, vScale = m.look.v, uOffset = m.look.uo, vOffset = m.look.vo, flags = 0,
                };
                ownDepth[i] = Vector3.Dot(m.p - eye, fwd); ownOrder[i] = i;
            }
            Array.Sort(ownDepth, ownOrder, 0, count);   // near to far; read from the end

            // the game's list: its normal manager far to near, then the additive one; the crash dust goes into the first by depth
            var core = v.particles; int coreCount = core != null ? Math.Max(0, v.particleCount) : 0;
            var info = v.particleInfo;
            // the game hands over its particles' atlas and brightness only while it has live particles of its own (a lone rider in the air
            // or lying still has none: all zero, and the crash dust was drawn black); the last ones it gave stand until it has some again
            if (string.IsNullOrEmpty(info.texture) && haveLit)
            {
                info.texture = lit.texture; info.soft = lit.soft;
                info.lum0 = lit.lum0; info.lum1 = lit.lum1; info.lum2 = lit.lum2; info.lum3 = lit.lum3;
                info.delta0 = lit.delta0; info.delta1 = lit.delta1; info.delta2 = lit.delta2; info.delta3 = lit.delta3;
            }
            int normal = Math.Min(Math.Max(info.normal, 0), coreCount), additive = Math.Max(0, Math.Min(info.additive, coreCount - normal));
            int total = Math.Min(normal + count + additive, OriginalParticles.MaxParticles);
            int room = Math.Max(0, total - normal - additive);          // crash particles that fit: the nearest ones (ownOrder[0 .. room-1])
            if (Output == null || Output.Length < total) Output = new ReflexParticle[Math.Max(total, 8192)];
            int o = 0, j = room - 1;
            for (int i = 0; i < normal; i++)
            {
                ref var c = ref core[i];
                float d = (c.px - eye.x) * fwd.x + (c.py - eye.y) * fwd.y + (c.pz - eye.z) * fwd.z;
                while (j >= 0 && ownDepth[j] >= d) Output[o++] = own[ownOrder[j--]];
                Output[o++] = c;
            }
            while (j >= 0) Output[o++] = own[ownOrder[j--]];
            int normalOut = o;
            if (additive > 0) { Array.Copy(core, normal, Output, o, additive); o += additive; }
            info.normal = normalOut; info.additive = additive; info.live += count;
            OutputCount = o; OutputInfo = info;
        }
    }
}
