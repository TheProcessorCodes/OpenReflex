// tools/unleashed/racing.py: the course's section graph as one closed Reflex lap, a start chute and the lap's forks (race.rxrace, RXRA v3).
//   'RXRA', u32 3, u32 kind (1 supercross, 0 other), u32 lap points, u32 lead points, 2 x gate (f32 position[3], forward[3], right[3],
//   width), then the lap's and the lead's points (f32 x, y, z, left edge x, z, right edge x, z, 45), and when the lap forks: u32
//   branches, each u32 lap point it leaves at, u32 lap point it rejoins at, u32 points, its points (as the lap's).
// A point carries its two authored edge points and the line runs midway between them (the source's centre line sits up to 40 ft off
// it and zig-zags in places). The edge points are written as they are, not as widths: an edge rebuilt from the line's direction and a
// half width left the authored edge at every corner (a spike into the track at a square corner's inside, a bulge past the bales).
// A section's other links than its lowest are the branches (followed to where they rejoin the lap).
// A course that cannot be raced is not an error: Assets returns no file and the reason (level.json's race_note), exactly the messages
// the Python tool gives. Arithmetic as in Python: doubles, math.hypot as CPython 3.9 computes it (scaled, compensated sum).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Reflex.Port.Content.UnleashedImport
{
    public static class UnRace
    {
        /// The RXRA version this converter writes; an imported level whose race.rxrace is older is offered again (UnleashedImporter.Outdated).
        public const uint Version = 3;
        const int MaxBranches = 8;
        /// racing.MARGIN / CAPPED / SEPARATION: ft each edge point is moved out along its cross-section (supercross none: its lanes are tight), at most half the
        /// clearance to the nearest part of the lap more than Separation ft of lap away, so two parts of the track never grow into each other.
        const double SupercrossMargin = 0.0, OtherMargin = 8.0, Separation = 450.0;
        const bool Capped = true;
        /// racing.CHUTE_IN / CHUTE_BACK: a course whose start trigger is its finish line gets the whole lap from the line as its start
        /// chute. Riders stand behind the start gate's bar (the gate kit's slots, ~7 ft back), so where the bar is less than ChuteIn ft
        /// past the line they stood behind the chute's first point, outside every segment of the route: OFF TRACK from the gate on, no
        /// race line, the race never under way (MX Unleashed Rattlesnake Pass, Manassas Park, Sliderock). There the chute starts
        /// ChuteBack ft behind the bar instead and runs to the line.
        const double ChuteIn = 20.0, ChuteBack = 50.0;

        /// racing.assets(): (race.rxrace bytes or null, the reason when null). bar: where the start gate's bar stands (level x, z:
        /// UnStartGate.Bar), or null.
        public static byte[] Assets(UnPak pak, string track, UnTerrain terrain, out string note, double[] bar = null)
        {
            note = null;
            string name = "Data/Env/" + track + "/" + track + ".tdf";
            if (!pak.Has(name)) { note = "No authored race route"; return null; }
            try
            {
                var course = UnTdf.Parse(pak.Read(name));
                bool mxu = UnTrackId.IsMxu(track);
                return Payload(course, terrain.centerX, terrain.centerZ, terrain.Sample, UnTrackId.IsSupercross(track) ? 1 : 0, mxu, mxu ? UnConvert.Find(track)?.edge_moves : null, bar);
            }
            catch (UnValueError e) { note = e.Message; return null; }
        }

        static InvalidDataException Bad(string what) => new InvalidDataException("Unleashed race route: " + what);

        static double[] Need(double[] v, string what) => v ?? throw Bad("a course point has no " + what);

        static double Dist3(double[] a, double[] b) => UnTerrain.Norm(a[0] - b[0], a[1] - b[1], a[2] - b[2]);

        static List<UnTdfPoint> Concat(UnTdf course, List<int> ids, int from, int to)
        {
            var points = new List<UnTdfPoint>();
            for (int n = from; n < to; n++)
            {
                var part = course.byIndex[ids[n]].points;
                if (points.Count > 0)
                {
                    if (part.Count == 0) throw Bad("a section has no points");
                    if (Dist3(Need(points[points.Count - 1].centre, "centre"), Need(part[0].centre, "centre")) > 2) throw new UnValueError("Disconnected source sections");
                    for (int i = 1; i < part.Count; i++) points.Add(part[i]);
                }
                else points.AddRange(part);
            }
            return points;
        }

        /// math.hypot(a, b) of CPython 3.8 / 3.9 (vector_norm).
        public static double Hypot(double a, double b)
        {
            a = Math.Abs(a); b = Math.Abs(b);
            if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            double max = a > b ? a : b;
            if (max == 0.0) return max;
            double csum = 1.0, frac = 0.0;
            for (int i = 0; i < 2; i++)
            {
                double x = i == 0 ? a : b;
                x = x / max;
                x = x * x;
                double old = csum;
                csum = csum + x;
                double d = old - csum;
                d = d + x;
                frac = frac + d;
            }
            double s = csum - 1.0;
            s = s + frac;
            return max * Math.Sqrt(s);
        }

        static List<double[]> Dense(List<double[]> points) => Dense(points, null, out _);

        /// racing.dense(points, where): marks = the dense index of each point of where (a dropped point's is the next one's).
        static List<double[]> Dense(List<double[]> points, List<int> where, out List<int> marks)
        {
            var o = new List<double[]>();
            var index = new int[points.Count];
            for (int k = 0; k + 1 < points.Count; k++)
            {
                index[k] = o.Count;
                double[] a = points[k], b = points[k + 1];
                double d = Hypot(b[0] - a[0], b[2] - a[2]);
                if (d < .01) continue;
                int n = Math.Max(1, (int)Math.Ceiling(d / 10));
                for (int i = 0; i < n; i++)
                {
                    var p = new double[a.Length];
                    for (int c = 0; c < a.Length; c++)
                    {
                        double step = (b[c] - a[c]) * i;
                        step = step / n;
                        p[c] = a[c] + step;
                    }
                    o.Add(p);
                }
            }
            if (points.Count == 0) throw Bad("empty route");
            index[points.Count - 1] = o.Count;
            o.Add(points[points.Count - 1]);
            marks = new List<int>();
            if (where != null) foreach (int i in where) marks.Add(index[i]);
            return o;
        }

        static int Nearest(List<double[]> loop, double tx, double tz)
        {
            int best = -1; double bd = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                double d = UnTerrain.Norm(loop[i][0] - tx, loop[i][2] - tz);
                if (best < 0 || d < bd) { best = i; bd = d; }
            }
            if (best < 0) throw new UnValueError("min() arg is an empty sequence");
            return best;
        }

        /// racing.payload(course, center, sample, kind).
        public static byte[] Payload(UnTdf course, UnTerrain terrain, int kind) => Payload(course, terrain.centerX, terrain.centerZ, terrain.Sample, kind);

        /// racing.CLIP_NEAR / CLIP_FAR / CLIP_MOST / CLIP_GAP.
        const double ClipNear = 40.0, ClipFar = 500.0, ClipMost = 0.6, ClipGap = 0.5;

        /// racing.clip_lanes(): MX Unleashed's authored edges reach into the neighbouring lane around hairpin islands and where two parts of
        /// the lap run side by side (the original game did not mind; Reflex's tracker seats the rider on the other lane and resets him for
        /// riding the wrong way). An edge point inside another part of the lap (between ClipNear and ClipFar ft of lap away: what the tracker can reach) is pulled back along its
        /// cross-section by half its depth there, so both lanes end on the line midway between them. Not at a crossover (the point's own
        /// line is inside the other part too), and never by more than ClipMost of the half width.
        static void ClipLanes(List<double[]> loop, double[] along, double total)
        {
            int n = loop.Count;
            bool Inside(int j, double x, double z)
            {
                double[] a = loop[j], b = loop[(j + 1) % n];
                double[] qx = { a[3], b[3], b[5], a[5] }, qz = { a[4], b[4], b[6], a[6] };
                int sign = 0;
                for (int e = 0; e < 4; e++)
                {
                    double px = qx[e], pz = qz[e], ex = qx[(e + 1) % 4], ez = qz[(e + 1) % 4];
                    double t1 = (ex - px) * (z - pz), t2 = (ez - pz) * (x - px);
                    double c = t1 - t2;
                    if (Math.Abs(c) < 1e-9) continue;
                    if (sign != 0 && (c > 0) != (sign > 0)) return false;
                    sign = c > 0 ? 1 : -1;
                }
                return sign != 0;
            }
            double Seg(double px, double pz, double qx, double qz, double x, double z)
            {
                double dx = qx - px, dz = qz - pz;
                double l1 = dx * dx, l2 = dz * dz; double l = l1 + l2;
                double t = 0.0;
                if (!(l < 1e-12))
                {
                    double u1 = (x - px) * dx, u2 = (z - pz) * dz;
                    t = (u1 + u2) / l;
                    if (1.0 < t) t = 1.0;
                    if (t < 0.0) t = 0.0;
                }
                double m1 = dx * t, m2 = dz * t;
                return Hypot(x - px - m1, z - pz - m2);
            }
            bool Far(int i, int j)
            {
                double gap = Math.Abs(along[i] - along[j]); if (total - gap < gap) gap = total - gap;
                int k = (j + 1) % n;
                double end = Math.Abs(along[i] - along[k]); if (total - end < end) end = total - end;   // the nearer end: a straight can be one 700 ft piece (Nat14)
                if (end < gap) gap = end;
                return ClipFar > gap && gap > ClipNear && j != i && k != i;
            }
            var box = new double[n][];
            for (int j = 0; j < n; j++)
            {
                double[] a = loop[j], b = loop[(j + 1) % n];
                box[j] = new[] { Math.Min(Math.Min(a[3], a[5]), Math.Min(b[3], b[5])), Math.Max(Math.Max(a[3], a[5]), Math.Max(b[3], b[5])),
                                 Math.Min(Math.Min(a[4], a[6]), Math.Min(b[4], b[6])), Math.Max(Math.Max(a[4], a[6]), Math.Max(b[4], b[6])) };
            }
            bool Hit(int i, int j, double x, double z) => box[j][0] <= x && x <= box[j][1] && box[j][2] <= z && z <= box[j][3] && Far(i, j) && Inside(j, x, z);
            var own = new bool[n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n && !own[i]; j++) own[i] = Hit(i, j, loop[i][0], loop[i][2]);
            var moves = new List<(int i, int o, double k)>();
            for (int i = 0; i < n; i++)
            {
                if (own[i] || own[(i + n - 1) % n] || own[(i + 1) % n] || own[(i + n - 2) % n] || own[(i + 2) % n]) continue;   // a crossover
                double[] q = loop[i];
                for (int o = 3; o <= 5; o += 2)
                {
                    double x = q[o], z = q[o + 1], h = Hypot(x - q[0], z - q[2]), deep = 0.0;
                    if (!(h > .001)) continue;
                    for (int j = 0; j < n; j++)
                    {
                        if (!Hit(i, j, x, z)) continue;
                        double[] a = loop[j], b = loop[(j + 1) % n];
                        double dl = Seg(a[3], a[4], b[3], b[4], x, z), dr = Seg(a[5], a[6], b[5], b[6], x, z);
                        double d = dr < dl ? dr : dl;
                        if (deep < d) deep = d;
                    }
                    if (deep > 0)
                    {
                        double m = deep / 2 + ClipGap, most = h * ClipMost;
                        moves.Add((i, o, (most < m ? most : m) / h));
                    }
                }
            }
            foreach (var (i, o, k) in moves)
            {
                double[] q = loop[i];
                double mx = (q[0] - q[o]) * k, mz = (q[2] - q[o + 1]) * k;
                q[o] = q[o] + mx; q[o + 1] = q[o + 1] + mz;
            }
        }

        /// racing.MOVE_NEAR / move_edges(): per track (mxu_tracks.json "edge_moves"), an authored edge point that does not sit where the track's
        /// tuff blocks do (a hairpin island that ends short of its cap of blocks) is put there: every edge point within MoveNear ft of a row's
        /// first point moves to its second.
        const double MoveNear = 2.0;
        static void MoveEdges(List<double[]> loop, double[][] moves)
        {
            foreach (var q in loop)
                for (int o = 3; o <= 5; o += 2)
                    foreach (var m in moves)
                        if (Hypot(q[o] - m[0], q[o + 1] - m[1]) <= MoveNear) { q[o] = m[2]; q[o + 1] = m[3]; break; }
        }

        public static byte[] Payload(UnTdf course, double cx, double cz, Func<double, double, double> sample, int kind, bool clip = false, double[][] moves = null, double[] bar = null)
        {
            var order = new List<int>(); var seen = new Dictionary<int, int>();
            int current = 0;
            while (!seen.ContainsKey(current))
            {
                if (!course.byIndex.TryGetValue(current, out var sec)) throw new UnValueError("Broken source section link");
                seen[current] = order.Count; order.Add(current);
                if (sec.links.Count == 0) throw new UnValueError("Source route is point-to-point");
                current = sec.links[Lowest(sec)];
            }
            int split = seen[current];
            var raw = Concat(course, order, split, order.Count);
            if (raw.Count < 4 || Dist3(Need(raw[0].centre, "centre"), Need(raw[raw.Count - 1].centre, "centre")) > 2) throw new UnValueError("Source route has no closed circuit");
            // which authored edge is Reflex's left (-forward.z, forward.x): one answer for the whole course, from the lap
            double side = 0.0;
            for (int i = 0; i + 1 < raw.Count; i++)
            {
                double[] ac = Need(raw[i].centre, "centre"), bc = Need(raw[i + 1].centre, "centre"), al = Need(raw[i].left, "left edge"), ar = Need(raw[i].right, "right edge");
                double fx = bc[0] - ac[0], fz = bc[2] - ac[2], dx = al[0] - ar[0], dz = al[2] - ar[2];
                double t1 = fx * dz, t2 = fz * dx;
                side = side + (t1 - t2);
            }
            bool flip = side < 0;
            double Half(double[] q) => Hypot(q[5] - q[3], q[6] - q[4]) / 2;
            double[] Point(UnTdfPoint p)
            {
                var l = Need(flip ? p.right : p.left, "left edge"); var r = Need(flip ? p.left : p.right, "right edge");
                double x = (l[0] + r[0]) / 2, z = (l[2] + r[2]) / 2;
                double h = Hypot(r[0] - l[0], r[2] - l[2]) / 2, k = 1.0;
                if (h > .001) k = (h < 5 ? 5.0 : h > 150 ? 150.0 : h) / h;
                double lx = (l[0] - x) * k, lz = (l[2] - z) * k, rx = (r[0] - x) * k, rz = (r[2] - z) * k;
                return new[] { x - cx, sample(x, z), z - cz, x + lx - cx, z + lz - cz, x + rx - cx, z + rz - cz, 45.0 };
            }
            var loop = new List<double[]>();
            for (int i = 0; i + 1 < raw.Count; i++) loop.Add(Point(raw[i]));
            // the margin: each point's lap distance (of its nearest lap point when it is not on the lap) and the clearance to the lap's far parts
            var along = new double[loop.Count]; double total = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                along[i] = total; double[] a = loop[i], b = loop[(i + 1) % loop.Count];
                total = total + Hypot(b[0] - a[0], b[2] - a[2]);
            }
            var bare = new double[loop.Count][];
            for (int i = 0; i < loop.Count; i++) bare[i] = new[] { loop[i][0], loop[i][2], Half(loop[i]) };
            double margin = kind == 1 ? SupercrossMargin : OtherMargin;
            double[] Widen(double[] q, double at, bool onLap)
            {
                if (margin == 0) return q;
                if (!onLap)
                {
                    int best = 0; double bd = 0;
                    for (int i = 0; i < bare.Length; i++) { double d = Hypot(bare[i][0] - q[0], bare[i][1] - q[2]); if (i == 0 || d < bd) { best = i; bd = d; } }
                    at = along[best];
                }
                double m = margin;
                if (Capped)
                    for (int i = 0; i < bare.Length; i++)
                    {
                        double gap = Math.Abs(along[i] - at); if (total - gap < gap) gap = total - gap;
                        if (gap > Separation)
                        {
                            double c = (Hypot(bare[i][0] - q[0], bare[i][1] - q[2]) - bare[i][2] - Half(q)) / 2;
                            if (!(c > 0.0)) c = 0.0;
                            if (c < m) m = c;
                        }
                    }
                double h = Half(q);
                if (!(h > .001)) return q;
                double w = h + m; if (150.0 < w) w = 150.0;
                double k = w / h;
                double lx = (q[3] - q[0]) * k, lz = (q[4] - q[2]) * k, rx = (q[5] - q[0]) * k, rz = (q[6] - q[2]) * k;
                q[3] = q[0] + lx; q[4] = q[2] + lz; q[5] = q[0] + rx; q[6] = q[2] + rz; return q;
            }
            for (int i = 0; i < loop.Count; i++) Widen(loop[i], along[i], true);
            if (clip) ClipLanes(loop, along, total);
            if (moves != null) MoveEdges(loop, moves);
            var finish = course.Gate("finish_gate") ?? throw Bad("the course has no finish gate");
            int k = Nearest(loop, finish.pos[0] - cx, finish.pos[2] - cz);
            var lap = new List<double[]>();
            for (int i = k; i < loop.Count; i++) lap.Add(loop[i]);
            for (int i = 0; i < k; i++) lap.Add(loop[i]);
            lap.Add(loop[k]);
            var lead = new List<double[]>();
            if (split != 0)
            {
                foreach (var p in Concat(course, order, 0, split)) lead.Add(Widen(Point(p), 0, false));
                for (int i = 1; i < k + 1 && i < loop.Count; i++) lead.Add(loop[i]);
            }
            else
            {
                var start = course.Gate("start_gate") ?? throw Bad("the course has no start gate");
                int j = Nearest(loop, start.pos[0] - cx, start.pos[2] - cz);
                if (j < k) for (int i = j; i < k + 1; i++) lead.Add(loop[i]);
                else
                {
                    for (int i = j; i < loop.Count; i++) lead.Add(loop[i]);
                    for (int i = 0; i < k + 1; i++) lead.Add(loop[i]);
                }
                if (lead.Count < 2) { lead.Clear(); lead.Add(loop[((k - 1) % loop.Count + loop.Count) % loop.Count]); lead.Add(loop[k]); }
                if (j == k && bar != null)
                {
                    // where the bar stands along the lap, from the line (+ past it, - before it)
                    int nb = Nearest(loop, bar[0], bar[1]); double[] p0 = loop[nb], p1 = loop[(nb + 1) % loop.Count];
                    double sx = p1[0] - p0[0], sz = p1[2] - p0[2], sl = Hypot(sx, sz);
                    double s = along[nb] + (sl > 0 ? ((bar[0] - p0[0]) * sx + (bar[1] - p0[2]) * sz) / sl : 0) - along[k];
                    s -= total * Math.Floor(s / total + 0.5);
                    if (s < ChuteIn)
                    {
                        // from a point ChuteBack ft behind the bar (between two lap points: they stand up to ~120 ft apart, and the scenery
                        // trusts a gate model only within 120 ft of the chute's start) on to the line, round the lap again when the bar is past it
                        double Rel(int i) { double r = along[i] - along[k]; return r - total * Math.Floor(r / total + 0.5); }
                        double Step(int i) => i + 1 == loop.Count ? total - along[i] : along[i + 1] - along[i];
                        int back = k;
                        for (int n = 0; n < loop.Count && Rel(back) > s - ChuteBack; n++) back = (back - 1 + loop.Count) % loop.Count;
                        int at = (back + 1) % loop.Count; double step = Step(back), t = step > 0 ? (s - ChuteBack - Rel(back)) / step : 0;
                        var head = new double[8];
                        for (int c = 0; c < 8; c++) head[c] = loop[back][c] + (loop[at][c] - loop[back][c]) * t;
                        head[1] = sample(head[0] + cx, head[2] + cz);
                        lead.Clear(); lead.Add(head); lead.Add(loop[at]);
                        double walked = step * (1 - t);
                        while (!(at == k && walked >= ChuteBack)) { walked += Step(at); at = (at + 1) % loop.Count; lead.Add(loop[at]); }
                    }
                }
            }
            // The forks: every link of a lap section but the lowest, followed (by lowest links from there) until it reaches a lap section again.
            // A branch leaves the lap where the next lap section begins (the fork section's end) and joins it where that section begins.
            var begins = new Dictionary<int, int>(); int first = 0;
            for (int n = split; n < order.Count; n++) { begins[order[n]] = first % loop.Count; first += course.byIndex[order[n]].points.Count - 1; }
            var branches = new List<(int leave, int join, List<int> path)>();
            int sections = order.Count - split;
            for (int n = 0; n < sections; n++)
            {
                var sec = course.byIndex[order[split + n]]; int after = order[split + (n + 1) % sections];
                var keys = new List<int>(sec.links.Keys); keys.Sort();
                for (int key = 1; key < keys.Count; key++)
                {
                    var path = new List<int>(); int at = sec.links[keys[key]];
                    while (course.byIndex.TryGetValue(at, out var s) && !begins.ContainsKey(at) && !path.Contains(at) && s.links.Count > 0) { path.Add(at); at = s.links[Lowest(s)]; }
                    if (path.Count == 0 || !begins.ContainsKey(at)) continue;
                    List<UnTdfPoint> points;
                    try { points = Concat(course, path, 0, path.Count); }
                    catch (UnValueError) { continue; }
                    if (Dist3(Need(points[0].centre, "centre"), Need(raw[begins[after]].centre, "centre")) > 2
                        || Dist3(Need(points[points.Count - 1].centre, "centre"), Need(raw[begins[at]].centre, "centre")) > 2) continue;
                    int leave = ((begins[after] - k) % loop.Count + loop.Count) % loop.Count, join = ((begins[at] - k) % loop.Count + loop.Count) % loop.Count;
                    if (join == 0) join = loop.Count;
                    bool known = false;
                    foreach (var b in branches) if (b.leave == leave && b.join == join && b.path.Count == path.Count && b.path.SequenceEqual(path)) known = true;
                    if (!known) branches.Add((leave, join, path));
                }
            }
            if (branches.Count > MaxBranches) branches.RemoveRange(MaxBranches, branches.Count - MaxBranches);
            var forks = new List<List<double[]>>(); var where = new List<int>();
            foreach (var b in branches)
            {
                var points = Concat(course, b.path, 0, b.path.Count);
                var f = new List<double[]> { lap[b.leave] };
                for (int i = 1; i + 1 < points.Count; i++) f.Add(Widen(Point(points[i]), 0, false));
                f.Add(lap[b.join]);
                forks.Add(f); where.Add(b.leave); where.Add(b.join);
            }
            lap = Dense(lap, where, out var marks); lead = Dense(lead);
            var kept = new List<(int leave, int join, List<double[]> points)>();
            for (int i = 0; i < forks.Count; i++) { var f = Dense(forks[i]); if (f.Count >= 2) kept.Add((marks[2 * i], marks[2 * i + 1], f)); }
            int most = Math.Max(lap.Count, lead.Count);
            foreach (var f in kept) most = Math.Max(most, f.points.Count);
            int bytes = 104 + 32 * (lap.Count + lead.Count);
            foreach (var f in kept) bytes += 12 + 32 * f.points.Count;
            if (most > 4096 || bytes > 164000) throw new UnValueError("Race route too long");
            int size = 20 + 80 + 32 * (lap.Count + lead.Count);
            if (kept.Count > 0) { size += 4; foreach (var f in kept) size += 12 + 32 * f.points.Count; }
            var o = new byte[size];
            o[0] = (byte)'R'; o[1] = (byte)'X'; o[2] = (byte)'R'; o[3] = (byte)'A';
            UnTerrain.PutU32(o, 4, Version); UnTerrain.PutU32(o, 8, (uint)kind); UnTerrain.PutU32(o, 12, (uint)lap.Count); UnTerrain.PutU32(o, 16, (uint)lead.Count);
            int pos = 20;
            foreach (var points in new[] { lead, lap })
            {
                if (points.Count < 2) throw Bad("a route of one point");
                double[] a = points[0], b = points[1];
                double d0 = b[0] - a[0], d2 = b[2] - a[2];
                double n = UnTerrain.Norm(d0, 0, d2);
                d0 = d0 / n; double d1 = 0 / n; d2 = d2 / n;
                foreach (double v in new[] { a[0], a[1], a[2], d0, d1, d2, -d2, 0, d0, 2 * Half(a) }) { UnTerrain.PutF32(o, pos, (float)v); pos += 4; }
            }
            void Points(List<double[]> points) { foreach (var p in points) for (int c = 0; c < 8; c++) { UnTerrain.PutF32(o, pos, (float)p[c]); pos += 4; } }
            Points(lap); Points(lead);
            if (kept.Count > 0)
            {
                UnTerrain.PutU32(o, pos, (uint)kept.Count); pos += 4;
                foreach (var f in kept)
                {
                    UnTerrain.PutU32(o, pos, (uint)f.leave); UnTerrain.PutU32(o, pos + 4, (uint)f.join); UnTerrain.PutU32(o, pos + 8, (uint)f.points.Count); pos += 12;
                    Points(f.points);
                }
            }
            return o;
        }

        static int Lowest(UnTdfSection sec)
        {
            int low = int.MaxValue;
            foreach (int key in sec.links.Keys) if (key < low) low = key;
            return low;
        }
    }
}
