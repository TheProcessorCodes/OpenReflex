// The funnel blockers of an Unleashed race level (the bales / barrels that shape the start): port of tools/unleashed/funnel.py.
// Source: the track's .aty [FunnelBlockDown] / [FunnelBlockUp]. The two sets leave the static scenery: their meshes go into the RXSC
// groups UnleashedFunnel:down / :up, and funnel.rxfunnel carries the gate, the moves and each set's collision triangles:
//   'RXFN' u32 version (1), f32 gate position x, y, z, f32 gate look x, y, z, f32 width, height, f32 rate (ft/s)
//   2 x { f32 direction x, y, z, f32 distance, u32 vertices (3 per triangle), vertices x f32 x, y, z }   (0 = down, 1 = up)
using System;
using System.Collections.Generic;
using System.IO;

namespace Reflex.Port.Content.UnleashedImport
{
    public sealed class UnFunnelSet
    {
        public string name;
        /// MX Unleashed: the set's collections (lower-case name prefixes, the .toy's [PhysicsCollections] with down_ / up_); null on the PC.
        public string[] names;
        public double[] direction, position, look;
        public double distance, rate, width, height;
        /// MX Unleashed: the move's time (s): the rate follows from the distance the scenery shows (MxuDistance).
        public double moveTime;
    }

    public static class UnFunnel
    {
        public static readonly string[] Names = { "down", "up" };

        /// number(text, default).
        static double Number(string text, double fallback = 0.0) => UnSceneryConverter.Number(text, fallback);

        /// sections(track, files, read): [down, up], or null.
        public static UnFunnelSet[] Sections(string track, UnSceneryPaks files)
        {
            string path = "data/env/" + track + "/" + track + ".aty";
            if (!files.Has(path)) return null;
            var aty = UnToys.Ini(UnNum.Latin1(files.Read(path)));
            var o = new UnFunnelSet[2];
            string[] keys = { "funnelblockdown", "funnelblockup" };
            for (int k = 0; k < 2; k++)
            {
                if (!aty.TryGetValue(keys[k], out var s) || s.Count == 0) return null;
                if (!s.TryGetValue("collectionname", out string collection) || collection.Length == 0) return null;
                string Get(string key) => s.TryGetValue(key, out var v) ? v : null;
                var direction = UnToys.Vec(Get("movedirection"), 0, 0, 0); double distance = Number(Get("movedistance")), rate = Number(Get("moverate"));
                var look = UnToys.Vec(Get("triggerlook"), 0, 0, 1); look[1] = 0;
                double dn = UnNum.Norm3(direction[0], direction[1], direction[2]), ln = UnNum.Norm3(look[0], look[1], look[2]);
                if (dn < .5 || !(0 < distance && distance <= 200) || !(0 < rate && rate <= 1000) || ln < .01) return null;
                o[k] = new UnFunnelSet
                {
                    name = UnIni.Lower(UnNum.StripChars(UnIni.Strip(collection), '"')),
                    direction = new[] { direction[0] / dn, direction[1] / dn, direction[2] / dn }, distance = distance, rate = rate,
                    position = UnToys.Vec(Get("triggerposition"), 0, 0, 0), look = new[] { look[0] / ln, look[1] / ln, look[2] / ln },
                    width = Number(Get("triggerwidth"), 100), height = Number(Get("triggerheight"), 200),
                };
            }
            return o;
        }

        /// which(config, model): 0 (down) / 1 (up) for a model of one of the two collections, else -1.
        public static int Which(UnFunnelSet[] config, string model)
        {
            if (config == null) return -1;
            string low = UnIni.Lower(UnIni.Strip(model));
            for (int k = 0; k < config.Length; k++)
            {
                if (config[k].names == null) { if (low.StartsWith(config[k].name, StringComparison.Ordinal)) return k; continue; }
                foreach (string n in config[k].names) if (low.StartsWith(n, StringComparison.Ordinal)) return k;
            }
            return -1;
        }

        // ---- MX Unleashed (PS2)
        // The disc has no per-track .aty. Its .toy carries [Funnel_Down] / [Funnel_up] with the trigger only (TriggerPosition, TriggerLook,
        // TriggerWidth, TriggerHeight, MoveTime 1), and its [PhysicsCollections] name the sets: <track>_down_bale_hay / down_bale_triple* /
        // down_bale_single* stand at the start, the up_ ones wait under the ground (about 50 ft: SX floors at y ~92 hold the up bales at
        // ~42). Without this the start's bales stood across the race line for good (the owner, 2026-12-15) and the up set never rose.
        // The sets move straight down / up; the distance is measured from the scene (MxuDistance), the rate is distance / MoveTime.
        public const double MxuDefaultDistance = 50.0;

        /// The .toy's physics collections: lower-case name prefixes (a trailing * dropped), in their order. Empty without a .toy.
        public static List<string> MxuCollections(string track, UnSceneryPaks files)
        {
            var o = new List<string>();
            string path = "data/env/" + track + "/" + track + ".toy";
            if (!files.Has(path)) return o;
            var toy = UnToys.Ini(UnNum.Latin1(files.Read(path)));
            int n = 0;
            if (toy.TryGetValue("physicscollections", out var pc) && pc.TryGetValue("numberofphysicscollections", out string text) && UnNum.TryFloat(text, out double f)) n = UnNum.Int(f);
            for (int i = 1; i <= n && i < 1000; i++)
            {
                if (!toy.TryGetValue("collection" + i, out var c) || !c.TryGetValue("name", out string name)) continue;
                name = UnIni.Lower(UnNum.StripChars(UnIni.Strip(name), '"')).TrimEnd('*');
                if (name.Length > 0) o.Add(name);
            }
            return o;
        }

        static bool MxuIsSet(string collection, string word) => collection.StartsWith(word + "_", StringComparison.Ordinal) || collection.Contains("_" + word + "_");

        /// The two sets of an MX Unleashed race level: [down, up] with distance 0 (MxuDistance fills it in), or null (no funnel).
        public static UnFunnelSet[] MxuSections(string track, UnSceneryPaks files)
        {
            string path = "data/env/" + track + "/" + track + ".toy";
            if (!files.Has(path)) return null;
            var toy = UnToys.Ini(UnNum.Latin1(files.Read(path)));
            var collections = MxuCollections(track, files);
            var o = new UnFunnelSet[2];
            string[] keys = { "funnel_down", "funnel_up" }, words = { "down", "up" };
            for (int k = 0; k < 2; k++)
            {
                if (!toy.TryGetValue(keys[k], out var s) || s.Count == 0) return null;
                string Get(string key) => s.TryGetValue(key, out var v) ? v : null;
                var names = new List<string>();
                foreach (string c in collections) if (MxuIsSet(c, words[k])) names.Add(c);
                var look = UnToys.Vec(Get("triggerlook"), 0, 0, 1); look[1] = 0;
                double ln = UnNum.Norm3(look[0], look[1], look[2]), time = Number(Get("movetime"), 1);
                if (ln < .01 || !(time > 0.01 && time <= 60)) return null;
                o[k] = new UnFunnelSet
                {
                    name = words[k], names = names.ToArray(),
                    direction = new double[] { 0, k == 0 ? -1 : 1, 0 }, moveTime = time,
                    position = UnToys.Vec(Get("triggerposition"), 0, 0, 0), look = new[] { look[0] / ln, look[1] / ln, look[2] / ln },
                    width = Number(Get("triggerwidth"), 100), height = Number(Get("triggerheight"), 200),
                };
            }
            if (o[0].names.Length == 0) return null;   // (nothing stands at the start)
            return o;
        }

        /// The gate of an MX Unleashed funnel. The disc's trigger is a box whose look need not face the riders (on 13 of the supercross
        /// tracks the race line runs along it, so the core's gate, a line square to the look, was never crossed and the start's bales stood
        /// for good); it sits on or beside the race line past the start's funnel (5 to 40 ft off, SX16 136 ft). The gate goes to the
        /// race.rxrace point (lap or lead; terrain-centred) nearest the trigger, square to the line there, as wide as the lane plus 10 ft
        /// (at most the source's width: a lane beside it must not fire it). Returns how far the gate moved (ft), or -1 (left as it is: no
        /// race file).
        public static double MxuGate(UnFunnelSet[] config, byte[] race, double cx, double cz)
        {
            if (race == null || race.Length < 100 || race[0] != 'R' || race[1] != 'X' || race[2] != 'R' || race[3] != 'A') return -1;
            uint version = BitConverter.ToUInt32(race, 4); int lap = (int)BitConverter.ToUInt32(race, 12), lead = (int)BitConverter.ToUInt32(race, 16);
            int k = version >= 3 ? 8 : version == 2 ? 6 : 5;
            if (version != 3 || lap < 2 || lead < 0 || 100 + (long)(lap + lead) * k * 4 > race.Length) return -1;   // (edge points: v3)
            float F(int point, int value) => BitConverter.ToSingle(race, 100 + (point * k + value) * 4);
            var gate = config[1]; double tx = gate.position[0] - cx, tz = gate.position[2] - cz;
            int best = -1; double bestD = double.MaxValue;
            for (int i = 0; i < lap + lead; i++)
            {
                double d = Math.Sqrt((F(i, 0) - tx) * (F(i, 0) - tx) + (F(i, 2) - tz) * (F(i, 2) - tz));
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best < 0) return -1;
            // the line's direction there: its neighbours in the same run (the lap closes on itself)
            int first = best < lap ? 0 : lap, count = best < lap ? lap : lead;
            if (count < 2) return -1;
            int at = best - first, prev = at > 0 ? at - 1 : best < lap ? count - 1 : 0, next = at < count - 1 ? at + 1 : best < lap ? 0 : count - 1;
            double dx = F(first + next, 0) - F(first + prev, 0), dz = F(first + next, 2) - F(first + prev, 2), len = Math.Sqrt(dx * dx + dz * dz);
            if (len < .01) return -1;
            double lane = Math.Sqrt((F(best, 3) - F(best, 5)) * (F(best, 3) - F(best, 5)) + (F(best, 4) - F(best, 6)) * (F(best, 4) - F(best, 6)));
            double width = Math.Min(gate.width, Math.Max(20, lane + 10));
            foreach (var s in config)
            {
                s.position = new[] { F(best, 0) + cx, s.position[1], F(best, 2) + cz };
                s.look = new[] { dx / len, 0, dz / len }; s.width = width;
            }
            return Math.Round(bestD, 1);
        }

        /// The distance both sets move: how much deeper under the ground the up set's models sit than the down set's (the medians of
        /// ground - y over each set's placements), MxuDefaultDistance where a set has none or the scene says something odd. Sets the
        /// rate (distance / MoveTime) of both.
        public static double MxuDistance(UnFunnelSet[] config, List<double> downDepth, List<double> upDepth)
        {
            double Median(List<double> l) { var a = l.ToArray(); Array.Sort(a); return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2; }
            double d = MxuDefaultDistance;
            if (downDepth.Count > 0 && upDepth.Count > 0)
            {
                double m = Median(upDepth) - Median(downDepth);
                if (m >= 10 && m <= 150) d = Math.Round(m, 1);
            }
            foreach (var s in config) { s.distance = d; s.rate = d / s.moveTime; }
            return d;
        }

        /// triangles(collider, model, pos, rotation): the model's collision mesh (<model>f.col) at its scene pose, 3 values per corner
        /// (as the singles funnel.pack stores; empty without the file).
        public static double[] Triangles(UnSceneryConverter c, string model, double[] pos, double[] rotation)
        {
            var shape = c.Collider(model + "f");
            if (shape == null) return new double[0];
            var o = new List<double>();
            foreach (var part in shape.Parts)
            {
                if (!part.hasVerts) continue;
                foreach (float f in UnSceneryConverter.CollisionPoints(part, rotation, pos, false)) o.Add(f);
            }
            return o.ToArray();
        }

        /// pack(config, center, tris): funnel.rxfunnel.
        public static byte[] Pack(UnFunnelSet[] config, double cx, double cz, List<double[]>[] tris)
        {
            var gate = config[1];
            using (var o = new MemoryStream())
            {
                var h = new byte[44]; h[0] = (byte)'R'; h[1] = (byte)'X'; h[2] = (byte)'F'; h[3] = (byte)'N'; UnNum.PutI32(h, 4, 1);
                UnNum.PutF32(h, 8, gate.position[0] - cx); UnNum.PutF32(h, 12, gate.position[1]); UnNum.PutF32(h, 16, gate.position[2] - cz);
                UnNum.PutF32(h, 20, gate.look[0]); UnNum.PutF32(h, 24, gate.look[1]); UnNum.PutF32(h, 28, gate.look[2]);
                UnNum.PutF32(h, 32, gate.width); UnNum.PutF32(h, 36, gate.height); UnNum.PutF32(h, 40, Math.Min(config[0].rate, config[1].rate));
                o.Write(h, 0, h.Length);
                for (int k = 0; k < 2; k++)
                {
                    int values = 0; foreach (var t in tris[k]) values += t.Length;
                    int points = values / 3;
                    foreach (var t in tris[k]) foreach (double v in t) if (!UnNum.Finite(v)) throw new UnValueError("Invalid funnel collision");
                    if (points > 60000) throw new UnValueError("Invalid funnel collision");
                    var b = new byte[20 + values * 4];
                    UnNum.PutF32(b, 0, config[k].direction[0]); UnNum.PutF32(b, 4, config[k].direction[1]); UnNum.PutF32(b, 8, config[k].direction[2]);
                    UnNum.PutF32(b, 12, config[k].distance); UnNum.PutI32(b, 16, points);
                    int at = 20;
                    foreach (var t in tris[k]) foreach (double v in t) { UnNum.PutF32Raw(b, at, (float)v); at += 4; }
                    o.Write(b, 0, b.Length);
                }
                return o.ToArray();
            }
        }
    }
}
