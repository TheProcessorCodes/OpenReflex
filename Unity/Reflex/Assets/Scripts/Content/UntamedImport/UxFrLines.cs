// MX vs ATV Untamed converter: the events' race lines for the roaming riders of a free ride world (plan-option3 part I, 2026-11-20). Runs
// only where UxFrLife ships the free ride line (UxFrLife.Enabled); every other build never reaches this file.
//
// Untamed's free ride line (AI/<World>-fr.tdf07) leads across the open land to each event's start and stops there; the roaming riders then
// steered straight at the event's centre, into the course's walls. Untamed also ships a race line per event (AI/<World>-<mode>.tdf07:
// nat / nat1 national, sm supermoto, opx / opx1 opencross, wp waypoint race; which of them a world has is the disc's). AddCourses
// appends each one the disc holds to the free ride line as course sections, so the ported roaming (core/game/race_beh2_roam_world.c)
// drives them as it drives the free ride sections:
//   kind      the event's bit (the bit the roaming matches against its target area's activity: National 0x800, Supermoto 0x20, Opencross
//             0x400, WaypointRace 0x100), plus COURSE (and LOOP for a closed lap): the core's port addition core/game/roam_course.c
//             sends a rider on to another area at a course's end and rides a lap joined past its start round to where he joined
//   chute     a line with a start chute (a kind-4 section) ships it as a section of its own whose next link is the lap
//   lap       a closed line (national, supermoto, opencross): one lap from the chute's end, else from the start gate line (G8) or the
//             finish line (G9), following the first next link of each section (UxTdf07.LapWalk's rule)
//   route     the waypoint race (no lap in its line: separate pieces between the gates): the shortest way from gate to gate in GateIndex
//             order (the ChampionshipWaypointRace sub-scene's WaypointGateRSData, back to gate 0) over the line's own pieces, straight hops
//             between pieces and to the gate centres (up to 500 ft: Untamed's pieces leave gaps of 100 - 400 ft that its waypoint AI rides
//             straight at the next gate) costing three times their length, so a piece is taken where it goes the right way; a leg no
//             piece helps is one straight run, recorded; a point closer than 6 ft to the one before it (a gate centre beside the line's
//             node at the gate, a hop between two pieces side by side) is left out: its node pointed sideways or back; on a RouteFixWorlds
//             row (issue #60) a point where the route doubles back beside a gate is left out too, and a hop that passes the event
//             dressing goes round it (over the corners of the dressing's plan hulls)
//   rims      a route node closer than 60 ft to a drop on one side moves across the line, away from it (ClearDrops; on a RouteFixWorlds
//             row the ground is the ride surface: the grid and the static collision a rider following the route rides on, a bridge deck)
//   speeds    the nationals' AI limits (UxAiLimits.ComputeV5, rule v5: take-off and corner limits, braking approaches) computed against
//             the importer's ground grid terrain/hf.npy (on an all-mesh world it follows the mesh top) and written into grid 29; the
//             waypoint route's corners get limits of their own (RouteCorners: that rule's corner window misses nodes 16 - 30 ft apart); on
//             a RouteFixWorlds row also the deck nodes (DeckLimits), a gate whose own point the route does not keep and the detours'
//             turns; on a RouteLeadIns row a listed limited stretch of the route begins LEAD_FT earlier (LeadIns; issue #60)
//   vehicles  each course section's vehicle grid (19) is the one of the first free ride section that leads to the event
//   respawn   a course node on steep ground is no respawn point (grid 28 bit 0x2; SteepNoRespawn)
//   joins     a free ride section no next link leads into loses its vehicle grid's speed and side rules, which kept a rider who starts
//             slow beside it from ever joining it (PlainForkRules)
//   dressing  the free ride sections and the waypoint route are moved round the events' static dressing (ClearDressing); on a
//             ClearBothSidesWorlds row a free ride node the first side cannot clear tries the other, and the nodes left are recorded
//             (a ClearBestEffortWorlds row moves a node neither side clears part of the way; a ClearCanopyWorlds row leaves out the
//             tents a rider rides under; issue #63)
//   fords   on a FordWorlds row the free ride sections are moved off water deeper than a bike can ford, onto the shallowest way
//             beside it (FordDetours; issue #59, Crawley Creek's creek)
//   junctions on a JunctionNodes row the listed free ride nodes, where riders off a section's end ran on into deep water, are slowed
//             (JunctionLimits; issue #60, Greenfield's river, lake and highway bridge)
//   steep     on a FreeRideSteepWorlds row the free ride sections' nodes on steep ground are no respawn points either (SteepNoRespawn),
//             but for a trailing run of a section no next link leaves (issue #63, Copper Valley's mesa faces)
//   trims     on a FreeRideTrims row the listed free ride sections end where they pass their event's area instead of running on past it
//             (TrimSections; issue #67, Clearwater's section 14 into the freestyle event's parking)
// Node heights stay the line's constant y: the core seats every node on the mesh ground (core/game/mesh_ground_height.c). A line the
// converter cannot use is skipped and recorded; it never stops the build (a JunctionNodes row that names a node the free ride line does
// not have does: that table is written against Untamed's own numbering).
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrLines
    {
        /// The section kind bits of a course line (core/game/roam_course.h RX_RC_COURSE / RX_RC_LOOP).
        public const uint COURSE = 0x40000000u, LOOP = 0x20000000u;
        /// The event lines, in the order they are added: the disc file's mode, the Reflex activity, its bit in a section kind
        /// (core/game/race_beh2_roam_world.c 0052efa0: types 0 National 0x800, 2 Opencross 0x400, 3 Supermoto 0x20, 6 WaypointRace 0x100).
        public static readonly (string mode, string activity, uint bit)[] Events =
        {
            ("nat", "National", 0x800), ("nat1", "National", 0x800), ("sm", "Supermoto", 0x20), ("opx", "Opencross", 0x400), ("opx1", "Opencross", 0x400),
            ("wp", "WaypointRace", 0x100),
        };
        const double HOP_FT = 500.0, GATE_FT = 500.0, OFF_LINE_COST = 3.0, MAX_STEP_FT = 30.0, MIN_STEP_FT = 6.0;

        sealed class Course
        {
            public string mode, activity; public uint bit; public bool closed;
            public List<List<UxTdfItem>> chute = new List<List<UxTdfItem>>(), lap = new List<List<UxTdfItem>>();
            public JObj rec;
            /// (RouteFixWorlds) the nodes where a detour round the event dressing turns: its hop's start and its corners (RouteCorners
            /// lets their corner limits go under V_FLOOR, down to DETOUR_FLOOR_FT_S); null: none.
            public HashSet<List<UxTdfItem>> slow;
            /// (RouteFixWorlds) the lap's node nearest a gate whose own point the route does not keep: Unspike left it out (Greenfield's
            /// gate 9, whose spike's corner limit had held its hilltop) or Nodes merged it into the line node beside it (gates 2, 5 and 8,
            /// 1.5 - 5.5 ft off their line nodes). RouteCorners keeps them no faster than GATE_FT_S (measured on Greenfield against a version
            /// that limits gate 9 alone: no difference at gates 2, 5 and 8); a gate that keeps its point keeps its own limits; null: none.
            public HashSet<List<UxTdfItem>> gateNodes;
        }

        static double[] C(List<UxTdfItem> n) => UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(n), 21));
        static List<UxTdfItem> Copy(List<UxTdfItem> n) => new List<UxTdfItem>(n);
        static void Put(List<UxTdfItem> n, uint id, byte[] raw)
        {
            for (int k = 0; k < n.Count; k++) if (n[k].id == id) { n[k] = new UxTdfItem(id, n[k].size, raw); return; }
            throw new UxException("UxFrLines: a node has no field " + id);
        }
        static byte[] V3(double x, double y, double z)
        {
            var b = new byte[12]; UxBin.PutF32(b, 0, (float)x, true); UxBin.PutF32(b, 4, (float)y, true); UxBin.PutF32(b, 8, (float)z, true); return b;
        }
        static byte[] W(uint v) { var b = new byte[4]; UxBin.PutU32(b, 0, v, true); return b; }
        static byte[] Fw(double v) { var b = new byte[4]; UxBin.PutF32(b, 0, (float)v, true); return b; }
        static byte[] Link(uint index, uint section) { var b = new byte[8]; UxBin.PutU32(b, 0, index, true); UxBin.PutU32(b, 4, section, true); return b; }
        static bool HasFile(UxDiscLevel disc, string file) => disc.root != null && disc.volume.Find((disc.root.Length == 0 ? "" : disc.root + "/") + "AI/" + file) != null;

        /// Each node's centre moved to `c` (y kept), its edges 22 / 23 (and their copies 44 / 45) `hw` either side of the direction to
        /// the next point, direction 26 that way.
        static void Place(List<UxTdfItem> n, double x, double z, double dx, double dz, double hw)
        {
            double y = C(n)[1], l = Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-6) { var d = UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(n), 26)); dx = d[0]; dz = d[2]; l = Math.Sqrt(dx * dx + dz * dz); if (l < 1e-6) { dx = 1; dz = 0; l = 1; } }
            dx /= l; dz /= l;
            // edge 22 on the side the template node has it (the sign of the cross product of its direction and its edge 22 offset)
            var f = UxTdf07.NodeDict(n); var tc = UxTdf07.Vec3(UxTdf07.Field(f, 21)); var t22 = UxTdf07.Vec3(UxTdf07.Field(f, 22)); var td = UxTdf07.Vec3(UxTdf07.Field(f, 26));
            double side = td[0] * (t22[2] - tc[2]) - td[2] * (t22[0] - tc[0]) >= 0 ? 1.0 : -1.0;
            Put(n, 21, V3(x, y, z));
            byte[] left = V3(x - side * dz * hw, y, z + side * dx * hw), right = V3(x + side * dz * hw, y, z - side * dx * hw);
            Put(n, 22, left); Put(n, 23, right);
            for (int k = 0; k < n.Count; k++) { if (n[k].id == 44) n[k] = new UxTdfItem(44, n[k].size, left); else if (n[k].id == 45) n[k] = new UxTdfItem(45, n[k].size, right); }
            Put(n, 26, V3(dx, 0, dz));
        }
        static double HalfWidth(List<UxTdfItem> n)
        {
            var f = UxTdf07.NodeDict(n); var a = UxTdf07.Vec3(UxTdf07.Field(f, 22)); var b = UxTdf07.Vec3(UxTdf07.Field(f, 23));
            return 0.5 * Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[2] - b[2]) * (a[2] - b[2]));
        }
        /// Grid 28 cleared and grid 29 "no limit" (a node made between the line's own nodes carries none of their flags).
        static void Plain(List<UxTdfItem> n)
        {
            for (int k = 0; k < n.Count; k++)
            {
                var it = n[k];
                if (it.id != 28 && it.id != 29) continue;
                var raw = (byte[])it.raw.Clone();
                int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                for (int q = 0; q < m; q++) { if (it.id == 28) UxBin.PutU32(raw, 8 + 4 * q, 0, true); else UxBin.PutF32(raw, 8 + 4 * q, -1f, true); }
                n[k] = new UxTdfItem(it.id, it.size, raw);
            }
        }

        // ------------------------------------------------------------------------------------------------ a closed lap
        static Course Lap(string mode, string activity, uint bit, List<UxTdfItem> glob, List<UxTdfSection> secs)
        {
            var c = new Course { mode = mode, activity = activity, bit = bit };
            int chute = -1;
            for (int k = 0; k < secs.Count; k++) if ((UxTdf07.SectionKind(secs[k]) & 4) != 0) { chute = k; break; }
            int si, ni; string from;
            if (chute >= 0)
            {
                foreach (var n in secs[chute].nodes) c.chute.Add(Copy(n));
                var nx = UxTdf07.Links(secs[chute], 14);
                if (nx.Count == 0) throw new UxException("the start chute (section " + chute + ") leads nowhere");
                si = checked((int)nx[0]); ni = 0; from = "the end of the start chute (section " + chute + ")";
            }
            else
            {
                byte[] g = UxTdf07.First(glob, 8) ?? UxTdf07.First(glob, 9);
                if (g == null) throw new UxException("no start chute, start gate line (G8) or finish line (G9)");
                var L = UxTdf07.LineRec(g);
                si = checked((int)L.a); ni = checked((int)L.b); from = (UxTdf07.First(glob, 8) != null ? "the start gate line G8" : "the finish line G9") + " (section " + si + " node " + ni + ")";
            }
            if (si < 0 || si >= secs.Count || ni >= secs[si].nodes.Count) throw new UxException("the lap's first node is not in the line");
            int s0 = si, n0 = ni; long total = 2; foreach (var s in secs) total += s.nodes.Count;
            var used = new SortedSet<int>();
            for (long g = 0; g < total; g++)
            {
                c.lap.Add(Copy(secs[si].nodes[ni])); used.Add(si);
                ni++;
                if (ni >= secs[si].nodes.Count)
                {
                    var nx = UxTdf07.Links(secs[si], 14);
                    if (nx.Count == 0) break;
                    si = checked((int)nx[0]); ni = 0;
                }
                if (si == s0 && ni == n0) { c.closed = true; break; }
            }
            if (!c.closed) throw new UxException("the lap walk from " + from + " does not come back to its first node");
            var ul = new List<object>(); foreach (int s in used) ul.Add((long)s);
            c.rec = new JObj().Set("lap_from", from).Set("lap_sections", ul);
            return c;
        }

        // ------------------------------------------------------------------------------------------------ the waypoint route
        /// The gates of the world's waypoint race (ChampionshipWaypointRace sub-scene, WaypointGateRSData, by GateIndex), moved by the
        /// level's source shift: (index, x, z).
        static List<(long index, double x, double z)> Gates(UxDiscLevel disc, UxLevelRow lv, CancellationToken cancel)
        {
            var (sx, sz) = UxCommon.SrcShift(lv);
            var o = new List<(long, double, double)>();
            foreach (var sub in UxXScene.Load(disc.ReadFile("scene", cancel)))
            {
                if (sub.Short(lv.disc) != "ChampionshipWaypointRace") continue;
                foreach (var e in sub.Entities())
                {
                    if (e.type != "WaypointGateRSData") continue;
                    var m = e.Matrix; object gi = e.props.Get("GateIndex");
                    if (m == null || gi == null) continue;
                    o.Add((UxJson.Int(gi), m[12] + sx, m[14] + sz));
                }
            }
            o.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return o;
        }

        /// SPIKE_DEG: a route point where the route turns back by more than this next to a leg under MAX_STEP_FT is an out-and-back
        /// spike (RouteFixWorlds); DETOUR_FT: how far a detour corner stands off the event dressing's plan hull (CLEAR_FT and a foot);
        /// DETOUR_REACH_FT: the dressing a detour may go round lies within this of the hop's box; DETOUR_MAX: a detour longer than this
        /// times the hop is not taken.
        const double SPIKE_DEG = 150.0, DETOUR_FT = CLEAR_FT + 1.0, DETOUR_REACH_FT = 60.0, DETOUR_MAX = 1.5, DETOUR_FLOOR_FT_S = 25.0, DETOUR_TURN_DEG = 10.0,
            GATE_FT_S = UxAiLimits.V_FLOOR;
        /// With `unspike` (a RouteFixWorlds row, issue #60 problem 4): Route's points where the route doubles back are left out, the
        /// sharpest first, until none is left (a turn over SPIKE_DEG next to a leg under MAX_STEP_FT; never the first point). The way to a
        /// gate's centre is the shortest, so it ran on along the line to the line's node past the gate and back to the centre (Greenfield's
        /// gate 3: 169 and 157 degrees over 6.7 and 10 ft; gate 4: 172 and 171 over 11 ft), or to the centre and back to the node it came
        /// from (gate 9: 180 degrees over 7.7 ft); RouteCorners' 25 ft window does not see such a spike, and a rider put down at its node
        /// faces back. With `dress` (also a RouteFixWorlds row): a straight hop of the route (not one of the line's own pieces) that passes
        /// closer than CLEAR_FT to the event dressing (DressPlan) goes round it instead, over the corners of the dressing's plan hulls
        /// grown by DETOUR_FT (the shortest way between the hop's ends that keeps CLEAR_FT, DressPlan.Around); a hop no detour clears, or
        /// only one longer than DETOUR_MAX times the hop, stays and is recorded (ClearDressing then moves its nodes as before). Greenfield's
        /// gate 4: the hop from the gate to the line 357 ft on ran 1.6 ft past the parked event car MedCar_1ParkedLightBlue 21 ft past the
        /// gate and through the PartyTent 100 x 63 ft (three of its nodes inside).
        /// With `vias` (a RouteVias row, issue #65): a leg whose gate has via points runs straight from the gate through them to the
        /// next gate; a via of a gate the route does not have stops the build. The via points are corners as a detour's are: RouteCorners
        /// may limit their turns down to DETOUR_FLOOR_FT_S (under V_FLOOR).
        static Course Route(string mode, string activity, uint bit, List<UxTdfSection> secs, List<(long index, double x, double z)> gates, bool unspike = false, DressPlan dress = null,
            (long gate, double x, double z)[] vias = null)
        {
            if (gates.Count < 2) throw new UxException("the world has " + gates.Count + " waypoint gate(s) (WaypointGateRSData of ChampionshipWaypointRace)");
            var c = new Course { mode = mode, activity = activity, bit = bit, closed = true };
            // the vertices: every node of the line, then one per gate
            var vx = new List<double>(); var vz = new List<double>(); var tmpl = new List<List<UxTdfItem>>(); var first = new List<int>();
            for (int s = 0; s < secs.Count; s++)
            {
                first.Add(vx.Count);
                foreach (var n in secs[s].nodes) { var p = C(n); vx.Add(p[0]); vz.Add(p[2]); tmpl.Add(n); }
            }
            int nn = vx.Count, g0 = nn;
            foreach (var g in gates) { vx.Add(g.x); vz.Add(g.z); }
            int nv = vx.Count;
            var adj = new List<(int to, double cost, bool own)>[nv];
            for (int i = 0; i < nv; i++) adj[i] = new List<(int, double, bool)>();
            double D(int a, int b) => Math.Sqrt((vx[a] - vx[b]) * (vx[a] - vx[b]) + (vz[a] - vz[b]) * (vz[a] - vz[b]));
            for (int s = 0; s < secs.Count; s++)
            {
                int a = first[s], m = secs[s].nodes.Count;
                for (int k = 0; k + 1 < m; k++) adj[a + k].Add((a + k + 1, D(a + k, a + k + 1), true));
                foreach (uint t in UxTdf07.Links(secs[s], 14)) if (t < secs.Count && secs[(int)t].nodes.Count > 0) adj[a + m - 1].Add((first[(int)t], D(a + m - 1, first[(int)t]), true));
            }
            for (int i = 0; i < nn; i++)
                for (int j = 0; j < nn; j++)
                    if (i != j) { double d = D(i, j); if (d <= HOP_FT) adj[i].Add((j, OFF_LINE_COST * d, false)); }
            for (int gi = g0; gi < nv; gi++)
                for (int j = 0; j < nn; j++) { double d = D(gi, j); if (d <= GATE_FT) { adj[gi].Add((j, OFF_LINE_COST * d, false)); adj[j].Add((gi, OFF_LINE_COST * d, false)); } }
            for (int k = 0; k < gates.Count; k++) { int a = g0 + k, b = g0 + (k + 1) % gates.Count; adj[a].Add((b, OFF_LINE_COST * D(a, b), false)); }   // straight to the next gate
            List<int> Path(int from, int to)
            {
                var dist = new double[nv]; var prev = new int[nv]; var done = new bool[nv];
                for (int i = 0; i < nv; i++) { dist[i] = double.PositiveInfinity; prev[i] = -1; }
                dist[from] = 0;
                for (;;)
                {
                    int u = -1; double best = double.PositiveInfinity;
                    for (int i = 0; i < nv; i++) if (!done[i] && dist[i] < best) { best = dist[i]; u = i; }
                    if (u < 0 || u == to) break;
                    done[u] = true;
                    foreach (var e in adj[u]) if (dist[u] + e.cost < dist[e.to]) { dist[e.to] = dist[u] + e.cost; prev[e.to] = u; }
                }
                if (double.IsInfinity(dist[to])) return null;
                var p = new List<int>(); for (int v = to; v >= 0; v = prev[v]) p.Add(v);
                p.Reverse(); return p;
            }
            // the points of the route: the chute (when the line has one) to gate 0, then gate to gate and back to gate 0
            var pts = new List<int>(); var legs = new List<object>(); int straight = 0; HashSet<int> viaV = null;
            int chute = -1;
            for (int k = 0; k < secs.Count; k++) if ((UxTdf07.SectionKind(secs[k]) & 4) != 0) { chute = k; break; }
            var lead = new List<int>();
            if (chute >= 0)
            {
                for (int k = 0; k < secs[chute].nodes.Count; k++) lead.Add(first[chute] + k);
                var p = Path(lead[lead.Count - 1], g0);
                if (p == null) { lead.Add(g0); straight++; } else lead.AddRange(p.GetRange(1, p.Count - 1));
            }
            for (int k = 0; k < gates.Count; k++)
            {
                int a = g0 + k, b = g0 + (k + 1) % gates.Count;
                List<int> p = null; long nvia = 0;      // (viaV: every via point, a corner as a detour's, c.slow)
                if (vias != null)
                    foreach (var v in vias)
                    {   // the leg's via points (RouteVias): vertices past the gates, as a detour's corners are
                        if (v.gate != gates[k].index) continue;
                        if (p == null) p = new List<int> { a };
                        vx.Add(v.x); vz.Add(v.z); p.Add(vx.Count - 1); nvia++; (viaV = viaV ?? new HashSet<int>()).Add(vx.Count - 1);
                    }
                if (p != null) p.Add(b); else p = Path(a, b);
                if (p == null) { p = new List<int> { a, b }; straight++; }
                double own = 0, off = 0;
                for (int q = 0; q + 1 < p.Count; q++) { bool o = p[q] < nn && p[q + 1] < nn && adj[p[q]].Exists(e => e.to == p[q + 1] && e.own); if (o) own += D(p[q], p[q + 1]); else off += D(p[q], p[q + 1]); }
                legs.Add(new JObj().Set("from_gate", gates[k].index).Set("to_gate", gates[(k + 1) % gates.Count].index).Set("points", (long)p.Count)
                    .Set("on_line_ft", Math.Round(own, 1)).Set("off_line_ft", Math.Round(off, 1)).Set("straight", p.Count == 2 && p[0] >= nn && p[1] >= nn));
                if (nvia > 0) ((JObj)legs[legs.Count - 1]).Set("via_points", nvia);
                pts.AddRange(k == 0 ? p : p.GetRange(1, p.Count - 1));
            }
            pts.RemoveAt(pts.Count - 1);                                      // back at gate 0: the lap closes on its first point
            if (vias != null)
                foreach (var v in vias)
                    if (!gates.Exists(g => g.index == v.gate)) throw new UxException("UxFrLines: a via point's gate " + v.gate + " is not on the waypoint route (" + gates.Count + " gates)");
            JObj fix = null; HashSet<int> turnV = viaV; var gateSeen = new HashSet<int>();
            if (unspike)
            {   // the out-and-back spikes (RouteFixWorlds)
                List<int> Unspike(List<int> ids, bool closed, List<object> where)
                {
                    var o = new List<int>(ids);
                    for (;;)
                    {
                        // the points Nodes keeps (one within MIN_STEP_FT of the kept one before it is merged there)
                        var kept = new List<int>();
                        for (int q = 0; q < o.Count; q++) if (kept.Count == 0 || D(o[kept[kept.Count - 1]], o[q]) >= MIN_STEP_FT) kept.Add(q);
                        int worst = -1; double turnMax = SPIKE_DEG;
                        for (int i = 1; i < kept.Count; i++)
                        {
                            int a = o[kept[i - 1]], b = o[kept[i]], cc = i + 1 < kept.Count ? o[kept[i + 1]] : closed ? o[kept[0]] : -1;
                            if (cc < 0) continue;
                            double l1 = D(a, b), l2 = D(b, cc);
                            if (Math.Min(l1, l2) >= MAX_STEP_FT || l2 < 1e-9) continue;
                            double ux = vx[b] - vx[a], uz = vz[b] - vz[a], wx = vx[cc] - vx[b], wz = vz[cc] - vz[b];
                            double turn = Math.Abs(Math.Atan2(ux * wz - uz * wx, ux * wx + uz * wz)) * 180 / Math.PI;
                            if (turn > turnMax) { turnMax = turn; worst = kept[i]; }
                        }
                        if (worst < 0) return o;
                        int v = o[worst];
                        where.Add(new List<object> { v < nn ? "line node" : v < nv ? "gate " + gates[v - g0].index : "point", Math.Round(vx[v], 1), Math.Round(vz[v], 1), Math.Round(turnMax, 1) });
                        o.RemoveAt(worst);
                    }
                }
                var sp = new List<object>();
                if (lead.Count > 0) lead = Unspike(lead, false, sp);
                pts = Unspike(pts, true, sp);
                fix = new JObj().Set("spike_deg", SPIKE_DEG).Set("spikes_left_out", sp).Set("spikes_fields", "point, x, z, turn (deg)");
            }
            if (dress != null)
            {   // round the event dressing (RouteFixWorlds): the route's straight hops that pass closer than CLEAR_FT to it
                var done = new List<object>(); var left = new List<object>(); turnV = turnV ?? new HashSet<int>();
                List<int> Round(List<int> ids, bool closed)
                {
                    var o = new List<int>();
                    for (int i = 0; i < ids.Count; i++)
                    {
                        int a = ids[i]; o.Add(a);
                        if (!closed && i + 1 == ids.Count) break;
                        int b = ids[(i + 1) % ids.Count];
                        if (a < nn && b < nn && adj[a].Exists(e => e.to == b && e.own)) continue;          // the line's own piece
                        double clr = dress.Clear(vx[a], vz[a], vx[b], vz[b]);
                        if (!(clr < CLEAR_FT)) continue;
                        var way = dress.Around(vx[a], vz[a], vx[b], vz[b], out double len, out string who);
                        double hop = D(a, b);
                        if (way == null || len > DETOUR_MAX * hop)
                        {
                            left.Add(new List<object> { Math.Round(vx[a], 1), Math.Round(vz[a], 1), Math.Round(vx[b], 1), Math.Round(vz[b], 1), Math.Round(clr, 2), who, way == null ? "no way round" : "detour " + Math.Round(len, 0) + " ft" });
                            continue;
                        }
                        if (way.Count > 0)
                        {   // the hop's start turns with the detour when its first leg leaves the hop's way by more than DETOUR_TURN_DEG
                            double hx = vx[b] - vx[a], hz = vz[b] - vz[a], fx = way[0].x - vx[a], fz = way[0].z - vz[a];
                            if (Math.Abs(Math.Atan2(hx * fz - hz * fx, hx * fx + hz * fz)) * 180 / Math.PI > DETOUR_TURN_DEG) turnV.Add(a);
                        }
                        foreach (var w in way) { vx.Add(w.x); vz.Add(w.z); o.Add(vx.Count - 1); turnV.Add(vx.Count - 1); }
                        done.Add(new List<object> { Math.Round(vx[a], 1), Math.Round(vz[a], 1), Math.Round(vx[b], 1), Math.Round(vz[b], 1), Math.Round(clr, 2), who, (long)way.Count, Math.Round(hop, 1), Math.Round(len, 1) });
                    }
                    return o;
                }
                if (lead.Count > 0) lead = Round(lead, false);
                pts = Round(pts, true);
                fix = (fix ?? new JObj()).Set("detour_ft", DETOUR_FT).Set("detours", done).Set("detours_fields", "from x, z, to x, z, the hop's least clearance (ft), the dressing, corners, hop ft, detour ft")
                    .Set("hops_left", left).Set("hops_left_fields", "from x, z, to x, z, the hop's least clearance (ft), the dressing, why");
            }
            // the nodes: the line's own (copied) and, for a gate or a long hop, made from the nearest node of the line, every MAX_STEP_FT
            long merged = 0;
            int Nearest(double x, double z) { int b = 0; double bd = double.PositiveInfinity; for (int i = 0; i < nn; i++) { double d = (vx[i] - x) * (vx[i] - x) + (vz[i] - z) * (vz[i] - z); if (d < bd) { bd = d; b = i; } } return b; }
            List<List<UxTdfItem>> Nodes(List<int> ids, bool closed)
            {
                var px = new List<double>(); var pz = new List<double>(); var src = new List<int>(); var own = new List<bool>(); var vid = new List<int>();
                for (int q = 0; q < ids.Count; q++)
                {
                    int a = ids[q];
                    // a point within MIN_STEP_FT of the one before it is left out (the node made there would point at a neighbour a few
                    // inches or feet away: sideways, or back along the route)
                    if (px.Count > 0 && Math.Sqrt((px[px.Count - 1] - vx[a]) * (px[px.Count - 1] - vx[a]) + (pz[pz.Count - 1] - vz[a]) * (pz[pz.Count - 1] - vz[a])) < MIN_STEP_FT) { merged++; continue; }
                    if (px.Count > 0)
                    {
                        double lx = px[px.Count - 1], lz = pz[pz.Count - 1], d = Math.Sqrt((vx[a] - lx) * (vx[a] - lx) + (vz[a] - lz) * (vz[a] - lz));
                        int extra = (int)Math.Ceiling(d / MAX_STEP_FT) - 1;
                        for (int e = 1; e <= extra; e++)
                        {
                            double t = (double)e / (extra + 1), x = lx + t * (vx[a] - lx), z = lz + t * (vz[a] - lz);
                            px.Add(x); pz.Add(z); src.Add(Nearest(x, z)); own.Add(false); vid.Add(-1);
                        }
                    }
                    px.Add(vx[a]); pz.Add(vz[a]); src.Add(a < nn ? a : Nearest(vx[a], vz[a])); own.Add(a < nn); vid.Add(a);
                }
                // a closed route ends on the node before its first: a last point within MIN_STEP_FT of the first is left out too
                while (closed && px.Count > 3 && Math.Sqrt((px[px.Count - 1] - px[0]) * (px[px.Count - 1] - px[0]) + (pz[px.Count - 1] - pz[0]) * (pz[px.Count - 1] - pz[0])) < MIN_STEP_FT)
                { px.RemoveAt(px.Count - 1); pz.RemoveAt(pz.Count - 1); src.RemoveAt(src.Count - 1); own.RemoveAt(own.Count - 1); vid.RemoveAt(vid.Count - 1); merged++; }
                var o = new List<List<UxTdfItem>>();
                for (int q = 0; q < px.Count; q++)
                {
                    int nq = q + 1 < px.Count ? q + 1 : closed ? 0 : q;
                    double dx = px[nq] - px[q], dz = pz[nq] - pz[q];
                    if (nq == q && q > 0) { dx = px[q] - px[q - 1]; dz = pz[q] - pz[q - 1]; }
                    var n = Copy(tmpl[src[q]]);
                    if (!own[q]) Plain(n);
                    Place(n, px[q], pz[q], dx, dz, HalfWidth(tmpl[src[q]]));
                    o.Add(n);
                    if (turnV != null && vid[q] >= 0 && turnV.Contains(vid[q])) (c.slow = c.slow ?? new HashSet<List<UxTdfItem>>()).Add(n);
                    if (unspike && vid[q] >= g0 && vid[q] < nv) gateSeen.Add(vid[q]);   // a gate that keeps its own point keeps its limits
                }
                return o;
            }
            if (lead.Count > 0) c.chute = Nodes(lead, false);
            c.lap = Nodes(pts, true);
            if (unspike)
                for (int k = 0; k < gates.Count; k++)
                {   // a gate whose own point was left out (an out-and-back spike, or merged): the lap's node nearest it
                    if (gateSeen.Contains(g0 + k)) continue;
                    int best = -1; double bd = double.PositiveInfinity;
                    for (int q = 0; q < c.lap.Count; q++) { var p = C(c.lap[q]); double d = (p[0] - gates[k].x) * (p[0] - gates[k].x) + (p[2] - gates[k].z) * (p[2] - gates[k].z); if (d < bd) { bd = d; best = q; } }
                    if (best >= 0 && bd <= MAX_STEP_FT * MAX_STEP_FT) (c.gateNodes = c.gateNodes ?? new HashSet<List<UxTdfItem>>()).Add(c.lap[best]);
                }
            var gl = new List<object>(); foreach (var g in gates) gl.Add(new List<object> { g.index, Math.Round(g.x, 1), Math.Round(g.z, 1) });
            c.rec = new JObj().Set("gates", gl).Set("legs", legs).Set("straight_legs", (long)straight).Set("points_merged", merged).Set("lead_in_from", chute >= 0 ? "the start chute (section " + chute + ")" : null);
            if (fix != null) c.rec.Set("route_fix", fix);
            return c;
        }

        /// The event dressing's ground plan for Route's detours (issue #60, RouteFixWorlds): the kept CollisionRSData entities only the
        /// event sub-scenes hold, as ClearDressing reads them (its triangles in a plan grid; a triangle over 400 ft across is left out, as
        /// there), and per entity the convex hull of its triangles' plan points. Near(x, z): the plan distance to the nearest triangle when
        /// one lies within CLEAR_FT (+inf: none that near); Clear(a, b): the least Near over the segment, every 2 ft; Around(a, b): the
        /// shortest way from a to b over the corners of the hulls within DETOUR_REACH_FT of the segment's box, each grown by DETOUR_FT (a
        /// corner nearer than CLEAR_FT to any dressing is left out), whose legs keep CLEAR_FT (or what their ends keep, when an end is
        /// nearer): the corners in order (none: the hop itself is clear), its length, the dressing that was in the way; null: none.
        sealed class DressPlan
        {
            const double CELL = 16;
            readonly UxRace.CollisionWorld cw; readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
            readonly List<(long id, string name, double x0, double x1, double z0, double z1, List<(double x, double z)> hull)> ents = new List<(long, string, double, double, double, double, List<(double, double)>)>();
            readonly Dictionary<long, string> names = new Dictionary<long, string>();
            static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
            public DressPlan(UxDiscLevel disc, UxLevelRow lv, JObj levelDoc, CancellationToken cancel)
            {
                var dress = new List<UxRace.LevelEntity>();
                foreach (var e in UxRace.Entities(levelDoc))
                {
                    if (!e.Kept || !e.collision || e.type != "CollisionRSData") continue;
                    bool own = false;
                    foreach (object p in (e.raw.Get("present") as List<object>) ?? new List<object>()) if (p as string == "Base" || p as string == "FreeRide") own = true;
                    if (!own) { dress.Add(e); names[e.id] = e.name; }
                }
                cw = new UxRace.CollisionWorld(lv, disc, levelDoc, dress, new UxRace.ExtractIndex(levelDoc), new Dictionary<string, double[]>(StringComparer.Ordinal), null, cancel);
                var pts = new Dictionary<long, List<(double x, double z)>>(); var order = new List<long>();
                for (int t = 0; t < cw.Count; t++)
                {
                    double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
                    for (int v = 0; v < 3; v++) { double x = cw.tris[9 * t + 3 * v], z = cw.tris[9 * t + 3 * v + 2]; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); z0 = Math.Min(z0, z); z1 = Math.Max(z1, z); }
                    if (x1 - x0 > 400 || z1 - z0 > 400) continue;
                    for (int cx = (int)Math.Floor((x0 - CLEAR_FT) / CELL); cx <= (int)Math.Floor((x1 + CLEAR_FT) / CELL); cx++)
                        for (int cz = (int)Math.Floor((z0 - CLEAR_FT) / CELL); cz <= (int)Math.Floor((z1 + CLEAR_FT) / CELL); cz++)
                        { long k = Key(cx, cz); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(); l.Add(t); }
                    long o = cw.owner[t];
                    if (!pts.TryGetValue(o, out var pl)) { pts[o] = pl = new List<(double, double)>(); order.Add(o); }
                    for (int v = 0; v < 3; v++) pl.Add((cw.tris[9 * t + 3 * v], cw.tris[9 * t + 3 * v + 2]));
                }
                foreach (long o in order)
                {   // the convex hull (monotone chain, counter-clockwise)
                    var l = pts[o]; l.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
                    var h = new List<(double x, double z)>();
                    double Cr((double x, double z) q, (double x, double z) a, (double x, double z) b) => (a.x - q.x) * (b.z - q.z) - (a.z - q.z) * (b.x - q.x);
                    foreach (var p in l) { while (h.Count >= 2 && Cr(h[h.Count - 2], h[h.Count - 1], p) <= 1e-9) h.RemoveAt(h.Count - 1); h.Add(p); }
                    int lo = h.Count + 1;
                    for (int i = l.Count - 2; i >= 0; i--) { var p = l[i]; while (h.Count >= lo && Cr(h[h.Count - 2], h[h.Count - 1], p) <= 1e-9) h.RemoveAt(h.Count - 1); h.Add(p); }
                    if (h.Count > 1) h.RemoveAt(h.Count - 1);
                    double bx0 = double.MaxValue, bx1 = double.MinValue, bz0 = double.MaxValue, bz1 = double.MinValue;
                    foreach (var p in h) { bx0 = Math.Min(bx0, p.x); bx1 = Math.Max(bx1, p.x); bz0 = Math.Min(bz0, p.z); bz1 = Math.Max(bz1, p.z); }
                    ents.Add((o, names.TryGetValue(o, out var nm) ? nm : o.ToString(), bx0, bx1, bz0, bz1, h));
                }
            }
            public double Near(double x, double z) => Near(x, z, out _);
            double Near(double x, double z, out long who)
            {
                double best = double.PositiveInfinity; who = -1;
                if (!grid.TryGetValue(Key((int)Math.Floor(x / CELL), (int)Math.Floor(z / CELL)), out var l)) return best;
                foreach (int t in l)
                {
                    double ax = cw.tris[9 * t], az = cw.tris[9 * t + 2], bx = cw.tris[9 * t + 3], bz = cw.tris[9 * t + 5], cx = cw.tris[9 * t + 6], cz = cw.tris[9 * t + 8];
                    double d0 = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                    if (Math.Abs(d0) > 1e-9)
                    {
                        double l1 = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / d0, l2 = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / d0;
                        if (l1 >= 0 && l2 >= 0 && l1 + l2 <= 1) { if (0 < best) { best = 0; who = cw.owner[t]; } continue; }
                    }
                    for (int e = 0; e < 3; e++)
                    {
                        double px = cw.tris[9 * t + 3 * e], pz = cw.tris[9 * t + 3 * e + 2], rx = cw.tris[9 * t + 3 * ((e + 1) % 3)], rz = cw.tris[9 * t + 3 * ((e + 1) % 3) + 2];
                        double vx = rx - px, vz = rz - pz, L = vx * vx + vz * vz;
                        double s = L > 0 ? Math.Max(0, Math.Min(1, ((x - px) * vx + (z - pz) * vz) / L)) : 0;
                        double ex = px + s * vx, ez = pz + s * vz, d = Math.Sqrt((ex - x) * (ex - x) + (ez - z) * (ez - z));
                        if (d < best) { best = d; who = cw.owner[t]; }
                    }
                }
                return best;
            }
            public double Clear(double ax, double az, double bx, double bz) => Clear(ax, az, bx, bz, out _);
            double Clear(double ax, double az, double bx, double bz, out long who)
            {
                double L = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)), best = double.PositiveInfinity; who = -1;
                int m = Math.Max(1, (int)Math.Ceiling(L / 2.0));
                for (int q = 0; q <= m; q++) { double d = Near(ax + (bx - ax) * q / m, az + (bz - az) * q / m, out long w); if (d < best) { best = d; who = w; } }
                return best;
            }
            public List<(double x, double z)> Around(double ax, double az, double bx, double bz, out double len, out string who)
            {
                Clear(ax, az, bx, bz, out long wid); who = wid >= 0 && names.TryGetValue(wid, out var wn) ? wn : wid.ToString();
                var V = new List<(double x, double z)> { (ax, az), (bx, bz) };
                double rx0 = Math.Min(ax, bx) - DETOUR_REACH_FT, rx1 = Math.Max(ax, bx) + DETOUR_REACH_FT, rz0 = Math.Min(az, bz) - DETOUR_REACH_FT, rz1 = Math.Max(az, bz) + DETOUR_REACH_FT;
                foreach (var e in ents)
                {
                    if (e.x1 + DETOUR_FT < rx0 || e.x0 - DETOUR_FT > rx1 || e.z1 + DETOUR_FT < rz0 || e.z0 - DETOUR_FT > rz1) continue;
                    var h = e.hull; int m = h.Count;
                    for (int i = 0; i < m; i++)
                    {   // the hull's corner pushed out along its two edges' outward normals (the miter point, at most twice DETOUR_FT out)
                        var p0 = h[(i + m - 1) % m]; var p = h[i]; var p1 = h[(i + 1) % m];
                        double e0x = p.x - p0.x, e0z = p.z - p0.z, e1x = p1.x - p.x, e1z = p1.z - p.z;
                        double l0 = Math.Sqrt(e0x * e0x + e0z * e0z), l1 = Math.Sqrt(e1x * e1x + e1z * e1z);
                        double n0x = 0, n0z = 0, n1x = 0, n1z = 0;
                        if (l0 > 1e-9) { n0x = e0z / l0; n0z = -e0x / l0; }                                 // outward of a counter-clockwise hull
                        if (l1 > 1e-9) { n1x = e1z / l1; n1z = -e1x / l1; }
                        if (m == 1) { n0x = 1; n0z = 0; n1x = 1; n1z = 0; }
                        double sx = n0x + n1x, sz = n0z + n1z, sl = Math.Sqrt(sx * sx + sz * sz);
                        if (sl < 1e-9) { sx = n1x; sz = n1z; sl = 1; }
                        sx /= sl; sz /= sl;
                        double cosh = sx * n1x + sz * n1z, k = cosh > 0.5 ? DETOUR_FT / cosh : 2 * DETOUR_FT;
                        double qx = p.x + sx * k, qz = p.z + sz * k;
                        if (Near(qx, qz) < CLEAR_FT) continue;
                        V.Add((qx, qz));
                    }
                }
                int nV = V.Count;
                var need = new double[nV]; for (int i = 0; i < nV; i++) need[i] = Math.Min(CLEAR_FT, Near(V[i].x, V[i].z));
                var dist = new double[nV]; var prev = new int[nV]; var doneV = new bool[nV];
                for (int i = 0; i < nV; i++) { dist[i] = double.PositiveInfinity; prev[i] = -1; }
                dist[0] = 0;
                for (;;)
                {
                    int u = -1; double best = double.PositiveInfinity;
                    for (int i = 0; i < nV; i++) if (!doneV[i] && dist[i] < best) { best = dist[i]; u = i; }
                    if (u < 0 || u == 1) break;
                    doneV[u] = true;
                    for (int v = 0; v < nV; v++)
                    {
                        if (doneV[v] || v == u) continue;
                        double d = Math.Sqrt((V[u].x - V[v].x) * (V[u].x - V[v].x) + (V[u].z - V[v].z) * (V[u].z - V[v].z));
                        if (!(dist[u] + d < dist[v])) continue;
                        if (Clear(V[u].x, V[u].z, V[v].x, V[v].z) < Math.Min(need[u], need[v]) - 1e-9) continue;
                        dist[v] = dist[u] + d; prev[v] = u;
                    }
                }
                len = dist[1];
                if (double.IsInfinity(len)) return null;
                var way = new List<(double x, double z)>();
                for (int v = prev[1]; v > 0; v = prev[v]) way.Add(V[v]);
                way.Reverse();
                return way;
            }
        }

        // ------------------------------------------------------------------------------------------------ lengths and speeds
        /// Field 24 (the length to the next node) of every node; returns the sum (the section's length 13).
        static double Lengths(List<List<UxTdfItem>> ns, bool closed)
        {
            double sum = 0;
            for (int k = 0; k < ns.Count; k++)
            {
                double d = 0;
                if (k + 1 < ns.Count || closed && ns.Count > 1)
                {
                    var a = C(ns[k]); var b = C(ns[(k + 1) % ns.Count]);
                    d = Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[2] - b[2]) * (a[2] - b[2]));
                }
                if (k + 1 == ns.Count && !closed) d = 0;
                Put(ns[k], 24, Fw(d)); sum += d;
            }
            return sum;
        }

        /// A section of the course (fields copied from `tmpl`, a section of the line, the link lists replaced).
        static UxTdfSection Section(UxTdfSection tmpl, uint kind, double length, byte[] veh19, int next, int prev, List<List<UxTdfItem>> nodes)
        {
            var s = new UxTdfSection { head = new UxTdfItem(11, 0, new byte[0]) };
            bool linksDone = false;
            foreach (var f in tmpl.fields)
            {
                switch (f.id)
                {
                    case 12: case 14: case 15: case 16:
                        if (linksDone) continue;
                        linksDone = true;
                        s.fields.Add(new UxTdfItem(12, 4, W(next >= 0 ? 1u : 0u)));
                        if (next >= 0) s.fields.Add(new UxTdfItem(14, 8, Link(0, (uint)next)));
                        s.fields.Add(new UxTdfItem(15, 4, W(prev >= 0 ? 1u : 0u)));
                        if (prev >= 0) s.fields.Add(new UxTdfItem(16, 8, Link(0, (uint)prev)));
                        continue;
                    case 13: s.fields.Add(new UxTdfItem(13, 4, Fw(length))); continue;
                    case 17: s.fields.Add(new UxTdfItem(17, 4, W(kind))); continue;
                    case 19: s.fields.Add(new UxTdfItem(19, f.size, veh19 ?? f.raw)); continue;
                    default: s.fields.Add(f); continue;
                }
            }
            if (!linksDone) throw new UxException("UxFrLines: the template section has no link lists");
            s.nodes.AddRange(nodes);
            return s;
        }

        /// The take-off and corner limits (UxAiLimits rule v5) of the course: computed on a scratch line of the chute (or the lap's first
        /// node) and the closed lap, written into grid 29 of the course's nodes (only lowering). Returns the record.
        static JObj Speeds(Course c, uint[] hdr, byte[] path, UxTdfSection tmpl, UxAiLimits.HfSampler H)
        {
            var chute = c.chute.Count > 0 ? c.chute : c.lap.GetRange(0, 1);
            var lap = c.chute.Count > 0 ? c.lap : c.lap.GetRange(1, c.lap.Count - 1);
            if (lap.Count < 3) return new JObj().Set("skipped", "the lap has fewer than 3 nodes");
            var s0 = Section(tmpl, 4, 0, null, 1, -1, chute);
            var s1 = Section(tmpl, 0, 0, null, 1, 0, lap);
            var h = new uint[] { (uint)(chute.Count + lap.Count), 2, 2, 2, hdr[4], hdr[5] };
            byte[] scratch = UxTdf07.Join(h, path, UxTdf07.Flatten(new List<UxTdfItem>(), new List<UxTdfSection> { s0, s1 }), true);
            var lim = UxAiLimits.ComputeV5(scratch, H, 1.0, null, null, null, null, out JObj rep);
            long lowered = 0; double vmin = double.PositiveInfinity;
            foreach (var kv in lim)
            {
                var n = kv.Key.s == 0 ? chute[kv.Key.n] : lap[kv.Key.n];
                double v = kv.Value.v; if (v < vmin) vmin = v;
                for (int k = 0; k < n.Count; k++)
                {
                    if (n[k].id != 29) continue;
                    var raw = (byte[])n[k].raw.Clone();
                    int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                    for (int q = 0; q < m; q++) { double x = UxBin.F32BE(raw, 8 + 4 * q); UxBin.PutF32(raw, 8 + 4 * q, (float)(x >= 0 ? Math.Min(v, x) : v), true); }
                    n[k] = new UxTdfItem(29, n[k].size, raw);
                    lowered++;
                }
            }
            var tk = rep.Get("takeoffs") as List<object>;
            return new JObj().Set("rule", "v5").Set("ground", "terrain/hf.npy").Set("nodes_limited", lowered).Set("slowest_ft_s", lim.Count > 0 ? (object)vmin : null)
                .Set("takeoffs", (long)(tk?.Count ?? 0)).Set("corners", rep.Get("corners")).Set("lap_ft", rep.Get("lap_ft"));
        }

        // ------------------------------------------------------------------------------------------------ the route off the rims
        const double DROP_FT = 12.0, DROP_RUN_FT = 20.0, DROP_UNDER_FT = 12.0, BANK_FT = 8.0, DROP_CLEAR_FT = 60.0, DROP_MAX_SHIFT_FT = 35.0, DROP_TAPER = 0.25,
            DROP_STEP_FT = 3.0;
        /// Untamed's waypoint pieces run along the rims of the high ground (Del Sol: 12 to 30 ft from a 35 ft fall along (-285, -260 ..
        /// -530)), and a roaming rider keeps within 15 to 30 ft of its line at best. One that goes over a rim ends more than 15 ft under
        /// the line, the original drops its target (0052f4a0), and under that rim it finds the route's earlier pass and loses its lap
        /// (issue 58 finding 8). A node with a drop (the ground grid falls DROP_FT or more over DROP_RUN_FT, to more than DROP_UNDER_FT
        /// under the node's ground) closer than DROP_CLEAR_FT on one side moves across the line to the other side until it is that clear:
        /// at most DROP_MAX_SHIFT_FT, and no nearer to what stands on the other side (a drop, or a bank: the ground rising BANK_FT or more
        /// over DROP_RUN_FT) than to this drop, so a node on a ledge between a bank and a drop stays. The shift tapers off along the line
        /// (DROP_TAPER ft per ft) so it makes no corner; a node's edges move with it. With `R` (a RouteFixWorlds row, issue #60) the
        /// ground is the ride surface instead of the bare grid: each node's height is the one a rider following the route rides at (RideWalk:
        /// on a bridge deck the deck, which the grid, holding only the terrain, has as the valley under it), and the ground across the line
        /// is the highest of the grid and the static collision no more than RIDE_CLIMB_FT over that height (R.Top), so a deck's own edges
        /// are its drops and the road beyond its end is no longer judged by the valley under the deck. Returns the record.
        static JObj ClearDrops(List<List<UxTdfItem>> ns, bool closed, UxAiLimits.HfSampler H, RideSurface R = null)
        {
            int n = ns.Count;
            var rec = new JObj().Set("clear_ft", DROP_CLEAR_FT).Set("drop_ft", DROP_FT).Set("run_ft", DROP_RUN_FT).Set("bank_ft", BANK_FT);
            if (n < 3) return rec.Set("nodes_moved", 0L);
            var x = new double[n]; var z = new double[n]; var ux = new double[n]; var uz = new double[n]; var sAt = new double[n];
            for (int k = 0; k < n; k++) { var c = C(ns[k]); x[k] = c[0]; z[k] = c[2]; }
            for (int k = 0; k < n; k++)
            {
                int a = k > 0 ? k - 1 : closed ? n - 1 : 0, b = k + 1 < n ? k + 1 : closed ? 0 : n - 1;
                double tx = x[b] - x[a], tz = z[b] - z[a], tl = Math.Sqrt(tx * tx + tz * tz);
                if (tl > 1e-6) { ux[k] = -tz / tl; uz[k] = tx / tl; }               // across the line
                if (k > 0) sAt[k] = sAt[k - 1] + Math.Sqrt((x[k] - x[k - 1]) * (x[k] - x[k - 1]) + (z[k] - z[k - 1]) * (z[k] - z[k - 1]));
            }
            double total = sAt[n - 1] + (closed ? Math.Sqrt((x[0] - x[n - 1]) * (x[0] - x[n - 1]) + (z[0] - z[n - 1]) * (z[0] - z[n - 1])) : 0);
            var yr = R != null ? RideWalk(x, z, closed, H, R) : null;
            // the ground at (px, pz) for node k: the grid, or (R) the ride surface at most RIDE_CLIMB_FT over the node's ride height
            double G(int k, double px, double pz) => R == null ? H[px, pz] : Math.Max(H[px, pz], R.Top(px, pz, yr[k] + RIDE_CLIMB_FT));
            // how far across the line (side +1 / -1) the nearest drop (bank: the nearest rise) begins
            double Edge(int k, double side, bool bank)
            {
                if (ux[k] == 0 && uz[k] == 0) return double.PositiveInfinity;
                double g = R == null ? H[x[k], z[k]] : yr[k];
                for (double d = 0; d <= DROP_CLEAR_FT + DROP_MAX_SHIFT_FT; d += DROP_STEP_FT)
                {
                    double h0 = G(k, x[k] + side * ux[k] * d, z[k] + side * uz[k] * d), h1 = G(k, x[k] + side * ux[k] * (d + DROP_RUN_FT), z[k] + side * uz[k] * (d + DROP_RUN_FT));
                    if (bank ? h1 - h0 >= BANK_FT : h0 - h1 >= DROP_FT && h1 < g - DROP_UNDER_FT) return d;
                }
                return double.PositiveInfinity;
            }
            var eP = new double[n]; var eM = new double[n]; var oP = new double[n]; var oM = new double[n]; var raw = new double[n];
            long rims = 0, held = 0;
            for (int k = 0; k < n; k++)
            {
                eP[k] = Edge(k, 1, false); eM[k] = Edge(k, -1, false);
                oP[k] = Math.Min(eP[k], Edge(k, 1, true)); oM[k] = Math.Min(eM[k], Edge(k, -1, true));
                if (eP[k] < DROP_CLEAR_FT && oM[k] > eP[k]) raw[k] = -Math.Min(Math.Min(DROP_CLEAR_FT - eP[k], DROP_MAX_SHIFT_FT), (oM[k] - eP[k]) / 2);
                else if (eM[k] < DROP_CLEAR_FT && oP[k] > eM[k]) raw[k] = Math.Min(Math.Min(DROP_CLEAR_FT - eM[k], DROP_MAX_SHIFT_FT), (oP[k] - eM[k]) / 2);
                if (raw[k] != 0) rims++; else if (eP[k] < DROP_CLEAR_FT || eM[k] < DROP_CLEAR_FT) held++;
            }
            long moved = 0; double most = 0; var where = new List<object>();
            var sh = new double[n];
            for (int k = 0; k < n; k++)
            {
                double pos = 0, neg = 0;
                for (int j = 0; j < n; j++)
                {
                    if (raw[j] == 0) continue;
                    double d = Math.Abs(sAt[j] - sAt[k]); if (closed && total - d < d) d = total - d;
                    double v = Math.Abs(raw[j]) - DROP_TAPER * d;
                    if (v <= 0) continue;
                    if (raw[j] > 0) { if (v > pos) pos = v; } else if (v > neg) neg = v;
                }
                double m = pos - neg;
                // never nearer to what stands on the side it moves to than to what stands on the side it leaves
                if (m > 0 && !double.IsInfinity(oP[k])) m = Math.Min(m, double.IsInfinity(oM[k]) ? 0 : Math.Max(0, (oP[k] - oM[k]) / 2));
                if (m < 0 && !double.IsInfinity(oM[k])) m = -Math.Min(-m, double.IsInfinity(oP[k]) ? 0 : Math.Max(0, (oM[k] - oP[k]) / 2));
                sh[k] = m;
            }
            // a node held back there holds its neighbours back too: no shift differs from the next node's by more than the taper (else
            // the route would step sideways where a rim ends at a bank)
            for (int pass = 0; pass < 4; pass++)
                for (int q = 0; q < n; q++)
                {
                    int k = pass % 2 == 0 ? q : n - 1 - q, j = pass % 2 == 0 ? k - 1 : k + 1;
                    if (j < 0) j = closed ? n - 1 : -1;
                    if (j >= n) j = closed ? 0 : -1;
                    if (j < 0 || sh[k] == 0) continue;
                    double bound = (sh[j] * sh[k] > 0 ? Math.Abs(sh[j]) : 0) + DROP_TAPER * Math.Sqrt((x[k] - x[j]) * (x[k] - x[j]) + (z[k] - z[j]) * (z[k] - z[j]));
                    if (Math.Abs(sh[k]) > bound) sh[k] = Math.Sign(sh[k]) * bound;
                }
            for (int k = 0; k < n; k++) if (Math.Abs(sh[k]) < 0.5) sh[k] = 0;
            for (int k = 0; k < n; k++)
            {
                if (raw[k] != 0 && where.Count < 40 && (k == 0 || raw[k - 1] == 0)) where.Add(new List<object> { (long)k, Math.Round(x[k], 0), Math.Round(z[k], 0) });
                if (sh[k] == 0) continue;
                for (int q = 0; q < ns[k].Count; q++)
                {
                    var it = ns[k][q];
                    if (it.id != 21 && it.id != 22 && it.id != 23 && it.id != 44 && it.id != 45) continue;
                    var v = UxTdf07.Vec3(it.raw);
                    ns[k][q] = new UxTdfItem(it.id, it.size, V3(v[0] + ux[k] * sh[k], v[1], v[2] + uz[k] * sh[k]));
                }
                moved++;
                if (Math.Abs(sh[k]) > most) most = Math.Abs(sh[k]);
            }
            if (moved > 0)
                for (int k = 0; k < n; k++)
                {   // the directions (26) to the next node again
                    int b = k + 1 < n ? k + 1 : closed ? 0 : -1;
                    if (b < 0 || sh[k] == 0 && sh[b] == 0) continue;
                    var p0 = C(ns[k]); var p1 = C(ns[b]);
                    double dx = p1[0] - p0[0], dz = p1[2] - p0[2], l = Math.Sqrt(dx * dx + dz * dz);
                    if (l > 1e-6) Put(ns[k], 26, V3(dx / l, 0, dz / l));
                }
            if (R != null)
            {   // the nodes the walk put on static collision (over the grid by more than a foot): where they begin, and the highest
                long on = 0; double over = 0; var on_at = new List<object>();
                for (int k = 0; k < n; k++)
                {
                    double o = yr[k] - H[x[k], z[k]];
                    if (o <= 1.0) continue;
                    on++; if (o > over) over = o;
                    int p = k > 0 ? k - 1 : closed ? n - 1 : -1;
                    if (on_at.Count < 40 && (p < 0 || yr[p] - H[x[p], z[p]] <= 1.0)) on_at.Add(new List<object> { (long)k, Math.Round(x[k], 0), Math.Round(z[k], 0), Math.Round(yr[k], 1) });
                }
                rec.Set("ground", "ride surface").Set("climb_ft", RIDE_CLIMB_FT).Set("nodes_on_collision", on).Set("most_over_grid_ft", Math.Round(over, 1)).Set("on_collision_from", on_at);
            }
            return rec.Set("rim_nodes", rims).Set("rim_nodes_left", held).Set("nodes_moved", moved).Set("most_ft", Math.Round(most, 1)).Set("rims_begin_at", where);
        }

        /// RIDE_CLIMB_FT: how far over a rider's height a static face still counts as the ground he rides on (a bridge's 4.9 ft barrier
        /// top: yes; a sign gantry, a roof or a tent: no); RIDE_STEP_FT: how often the walk along the route samples its segments; RIDE_NY:
        /// a face whose normal's y is under that (a wall, or a face that looks down: an underside) is never ground.
        const double RIDE_CLIMB_FT = 6.0, RIDE_STEP_FT = 3.0, RIDE_NY = 0.5;
        /// The height a rider following the line x / z rides at, per node: from the first node's ground, along every segment every
        /// RIDE_STEP_FT, the highest of the ground grid and the static faces no more than RIDE_CLIMB_FT over the height before (so the
        /// route that runs from its road onto a bridge deck rides the deck, and one that runs under a deck, a roof or a tent stays on the
        /// ground); a closed line is walked round twice, so its first nodes follow its last.
        static double[] RideWalk(double[] x, double[] z, bool closed, UxAiLimits.HfSampler H, RideSurface R)
        {
            int n = x.Length; var yr = new double[n];
            double y = Math.Max(H[x[0], z[0]], R.Top(x[0], z[0], H[x[0], z[0]] + RIDE_CLIMB_FT));
            yr[0] = y;
            for (int round = 0; round < (closed ? 2 : 1); round++)
                for (int k = round == 0 ? 1 : 0; k < n; k++)
                {
                    int a = k > 0 ? k - 1 : n - 1;
                    double L = Math.Sqrt((x[k] - x[a]) * (x[k] - x[a]) + (z[k] - z[a]) * (z[k] - z[a]));
                    int m = Math.Max(1, (int)Math.Ceiling(L / RIDE_STEP_FT));
                    for (int q = 1; q <= m; q++)
                    {
                        double px = x[a] + (x[k] - x[a]) * q / m, pz = z[a] + (z[k] - z[a]) * q / m;
                        y = Math.Max(H[px, pz], R.Top(px, pz, y + RIDE_CLIMB_FT));
                    }
                    yr[k] = y;
                }
            return yr;
        }

        /// The static collision a rider rides on beside the ground grid (issue #60, RouteFixWorlds): the faces of every kept CollisionRSData
        /// entity of level.json (UxRace.CollisionWorld: Untamed's collision at the entities' matrices and the world lift, as ClearDressing
        /// reads the event dressing) whose normal points up (y over RIDE_NY), in a plan grid. The terrain itself is the grid's (on an all-mesh
        /// world the grid is the terrain mesh's top); a bridge deck is not in it (Greenfield's highway bridge: GF_Highway_Bridge_ColF's deck
        /// 107.5 ft over a valley floor at 62 - 90). Top(x, z, cap): the highest face over (x, z) at or under cap (-inf: none).
        sealed class RideSurface
        {
            const double CELL = 8.0;
            readonly double[] t; readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
            public readonly long entities, faces;
            static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
            public RideSurface(UxDiscLevel disc, UxLevelRow lv, JObj levelDoc, CancellationToken cancel)
            {
                var ents = new List<UxRace.LevelEntity>();
                foreach (var e in UxRace.Entities(levelDoc)) if (e.Kept && e.collision && e.type == "CollisionRSData") ents.Add(e);
                var cw = new UxRace.CollisionWorld(lv, disc, levelDoc, ents, new UxRace.ExtractIndex(levelDoc), new Dictionary<string, double[]>(StringComparer.Ordinal), null, cancel);
                t = cw.tris; entities = ents.Count;
                for (int i = 0; i < cw.Count; i++)
                {
                    int o = 9 * i;
                    double ux = t[o + 3] - t[o], uy = t[o + 4] - t[o + 1], uz = t[o + 5] - t[o + 2], vx = t[o + 6] - t[o], vy = t[o + 7] - t[o + 1], vz = t[o + 8] - t[o + 2];
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, ln = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (!(ln > 1e-9) || ny / ln < RIDE_NY) continue;
                    double x0 = Math.Min(Math.Min(t[o], t[o + 3]), t[o + 6]), x1 = Math.Max(Math.Max(t[o], t[o + 3]), t[o + 6]);
                    double z0 = Math.Min(Math.Min(t[o + 2], t[o + 5]), t[o + 8]), z1 = Math.Max(Math.Max(t[o + 2], t[o + 5]), t[o + 8]);
                    if (x1 - x0 > 2000 || z1 - z0 > 2000) continue;
                    faces++;
                    for (int cx = (int)Math.Floor(x0 / CELL); cx <= (int)Math.Floor(x1 / CELL); cx++)
                        for (int cz = (int)Math.Floor(z0 / CELL); cz <= (int)Math.Floor(z1 / CELL); cz++)
                        { long k = Key(cx, cz); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(); l.Add(i); }
                }
            }
            public double Top(double x, double z, double cap)
            {
                double best = double.NegativeInfinity;
                if (!grid.TryGetValue(Key((int)Math.Floor(x / CELL), (int)Math.Floor(z / CELL)), out var l)) return best;
                foreach (int i in l)
                {
                    int o = 9 * i;
                    double ax = t[o], az = t[o + 2], bx = t[o + 3], bz = t[o + 5], cx = t[o + 6], cz = t[o + 8];
                    double d0 = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                    if (Math.Abs(d0) < 1e-12) continue;
                    double l1 = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / d0, l2 = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / d0, l3 = 1 - l1 - l2;
                    if (l1 < 0 || l2 < 0 || l3 < 0) continue;
                    double y = l1 * t[o + 1] + l2 * t[o + 4] + l3 * t[o + 7];
                    if (y <= cap && y > best) best = y;
                }
                return best;
            }
        }

        // ------------------------------------------------------------------------------------------------ the route's corners
        const double ROUTE_WIN_FT = 25.0, ROUTE_A_LAT = 32.0;
        /// The corner limits of the waypoint route (issue 58 finding 8). UxAiLimits' corner rule measures a node's turn over the nodes within
        /// CURVE_WIN (20 ft) either side of it and skips a node that has fewer than two of them. The route's nodes stand 16 to 30 ft apart
        /// (Untamed's waypoint pieces, and the hops made every MAX_STEP_FT), so nearly every corner of the route went without a limit (Del
        /// Sol: 17 corners on 11,055 ft) and the roaming riders took its 45 to 95 degree turns at 90 to 100 ft/s, ran wide off the high
        /// ground the route follows, ended more than 15 ft under the line and lost it (the original drops such a target, 0052f4a0). Here
        /// the turn at a node is the angle between the chord from the point ROUTE_WIN_FT back along the route and the chord to the point
        /// ROUTE_WIN_FT on, whatever the spacing; the limit is sqrt(ROUTE_A_LAT / (turn / ROUTE_WIN_FT)) (open ground without berms: 1 g,
        /// against the nationals' 60 ft/s^2; 32 gave more whole laps than 60 in the roaming runs), and its braking approach is that rule's
        /// (V_CEIL, V_FLOOR, FREE_FT_S, BRAKE_FT_S2, MIN / MAX_APPROACH_FT). The lap is circular; the chute runs on into the lap, and a
        /// limit near the lap's start reaches back into the chute. Written into grid 29, only lowering. Returns the record.
        static JObj RouteCorners(Course c)
        {
            int nc = c.chute.Count, nl = c.lap.Count, N = nc + nl;
            if (nl < 3) return new JObj().Set("skipped", "the lap has fewer than 3 nodes");
            var x = new double[N]; var z = new double[N];
            for (int k = 0; k < N; k++) { var p = C(k < nc ? c.chute[k] : c.lap[k - nc]); x[k] = p[0]; z[k] = p[2]; }
            int Next(int i) => i + 1 < N ? i + 1 : nc;
            int Prev(int i) => i == nc ? N - 1 : i - 1;                        // -1 before the chute's first node
            double Seg(int a, int b) => Math.Sqrt((x[a] - x[b]) * (x[a] - x[b]) + (z[a] - z[b]) * (z[a] - z[b]));
            // the point `d` ft from node i along the route (back: fwd false); the route's end when it is shorter
            (double x, double z) Along(int i, double d, bool fwd)
            {
                double px = x[i], pz = z[i]; int k = i;
                for (int guard = 0; guard < N; guard++)
                {
                    int m = fwd ? Next(k) : Prev(k);
                    if (m < 0) break;
                    double seg = Math.Sqrt((x[m] - px) * (x[m] - px) + (z[m] - pz) * (z[m] - pz));
                    if (seg >= d && seg > 0) { double t = d / seg; return (px + t * (x[m] - px), pz + t * (z[m] - pz)); }
                    d -= seg; px = x[m]; pz = z[m]; k = m;
                }
                return (px, pz);
            }
            var want = new double[N]; for (int k = 0; k < N; k++) want[k] = double.PositiveInfinity;
            long corners = 0; double sharpest = 0;
            // v at node i and on its braking approach `app` back along the route (from the lap's first node into the chute too)
            void Want(int i, double v, double app)
            {
                double dist = 0;
                for (int j = i, guard = 0; guard < N && dist <= app; guard++)
                {
                    if (v < want[j]) want[j] = v;
                    if (j == nc)
                    {   // the lap's first node: the chute before it too
                        double dd = dist;
                        for (int q = nc - 1; q >= 0; q--) { dd += Seg(q, q + 1); if (dd > app) break; if (v < want[q]) want[q] = v; }
                    }
                    int m = Prev(j);
                    if (m < 0) break;
                    dist += Seg(j, m); j = m;
                }
            }
            for (int i = 0; i < N; i++)
            {
                var a = Along(i, ROUTE_WIN_FT, false); var b = Along(i, ROUTE_WIN_FT, true);
                double ax = x[i] - a.x, az = z[i] - a.z, bx = b.x - x[i], bz = b.z - z[i];
                if (ax * ax + az * az < 1.0 || bx * bx + bz * bz < 1.0) continue;
                double turn = Math.Abs(Math.Atan2(ax * bz - az * bx, ax * bx + az * bz));
                double kappa = turn / ROUTE_WIN_FT;
                if (kappa < 1e-4) continue;
                double v = Math.Sqrt(ROUTE_A_LAT / kappa);
                if (v >= UxAiLimits.V_CEIL) continue;
                corners++; if (turn > sharpest) sharpest = turn;
                double app = Math.Min(Math.Max((UxAiLimits.FREE_FT_S * UxAiLimits.FREE_FT_S - v * v) / (2 * UxAiLimits.BRAKE_FT_S2), UxAiLimits.MIN_APPROACH_FT), UxAiLimits.MAX_APPROACH_FT);
                double floor = c.slow != null && c.slow.Contains(i < nc ? c.chute[i] : c.lap[i - nc]) ? DETOUR_FLOOR_FT_S : UxAiLimits.V_FLOOR;
                if (v < floor) v = floor;
                Want(i, v, app);
            }
            long gated = 0;
            if (c.gateNodes != null)
                for (int i = 0; i < N; i++)
                {   // a gate (RouteFixWorlds): no faster than GATE_FT_S between its posts, with the corner rule's braking approach
                    if (!c.gateNodes.Contains(i < nc ? c.chute[i] : c.lap[i - nc])) continue;
                    double app = Math.Min(Math.Max((UxAiLimits.FREE_FT_S * UxAiLimits.FREE_FT_S - GATE_FT_S * GATE_FT_S) / (2 * UxAiLimits.BRAKE_FT_S2), UxAiLimits.MIN_APPROACH_FT), UxAiLimits.MAX_APPROACH_FT);
                    Want(i, GATE_FT_S, app); gated++;
                }
            long lowered = 0; double vmin = double.PositiveInfinity;
            for (int k = 0; k < N; k++)
            {
                double v = want[k];
                if (double.IsInfinity(v)) continue;
                v = Math.Round(v, 1);
                var n = k < nc ? c.chute[k] : c.lap[k - nc];
                bool any = false;
                for (int f = 0; f < n.Count; f++)
                {
                    if (n[f].id != 29) continue;
                    var raw = (byte[])n[f].raw.Clone();
                    int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                    for (int q = 0; q < m; q++) { double o = UxBin.F32BE(raw, 8 + 4 * q); if (o < 0 || v < o) { UxBin.PutF32(raw, 8 + 4 * q, (float)v, true); any = true; } }
                    n[f] = new UxTdfItem(29, n[f].size, raw);
                }
                if (any) { lowered++; if (v < vmin) vmin = v; }
            }
            var rc = new JObj().Set("window_ft", ROUTE_WIN_FT).Set("a_lat", ROUTE_A_LAT).Set("corners", corners).Set("sharpest_turn_deg", Math.Round(sharpest * 180 / Math.PI, 1))
                .Set("nodes_limited", lowered).Set("slowest_ft_s", lowered > 0 ? (object)vmin : null);
            if (c.gateNodes != null) rc.Set("gates_limited", gated).Set("gate_ft_s", GATE_FT_S);
            if (c.slow != null) rc.Set("detour_nodes", (long)c.slow.Count).Set("detour_floor_ft_s", DETOUR_FLOOR_FT_S);
            return rc;
        }

        /// DECK_OVER_FT: a route node the ride walk (RideWalk) puts this far over the ground grid rides a deck over a drop (a bridge);
        /// DECK_FT_S: the limit written on such nodes and on the route's braking approach before them (UxAiLimits.FREE_FT_S down to it at
        /// BRAKE_FT_S2). RouteFixWorlds (issue #60): Greenfield's highway bridge deck, 50 ft between 4.9 ft barriers 18 - 45 ft over the
        /// valley; on the straightened line the roaming riders crossed it at 75 - 90 ft/s and hit its barriers at the west end, where
        /// the road beyond bends north (8 wrecks there in four 6-minute runs; 2 with this limit).
        const double DECK_OVER_FT = 12.0, DECK_FT_S = 60.0;
        /// The route's deck nodes slowed (RouteFixWorlds): grid 29 lowered to DECK_FT_S on them and on their braking approach (only
        /// lowering). Returns the record.
        static JObj DeckLimits(Course c, UxAiLimits.HfSampler H, RideSurface R)
        {
            long nodes = 0, lowered = 0;
            foreach (var (ns, closed) in new[] { (c.chute, false), (c.lap, true) })
            {
                int n = ns.Count; if (n < 2) continue;
                var x = new double[n]; var z = new double[n];
                for (int k = 0; k < n; k++) { var p = C(ns[k]); x[k] = p[0]; z[k] = p[2]; }
                var yr = RideWalk(x, z, closed, H, R);
                double app = Math.Min(Math.Max((UxAiLimits.FREE_FT_S * UxAiLimits.FREE_FT_S - DECK_FT_S * DECK_FT_S) / (2 * UxAiLimits.BRAKE_FT_S2), UxAiLimits.MIN_APPROACH_FT), UxAiLimits.MAX_APPROACH_FT);
                var lim = new bool[n];
                for (int k = 0; k < n; k++)
                {
                    if (yr[k] - H[x[k], z[k]] <= DECK_OVER_FT) continue;
                    nodes++; lim[k] = true; double back = 0;
                    for (int j = k, guard = 0; guard < n; guard++)
                    {
                        int m = j > 0 ? j - 1 : closed ? n - 1 : -1;
                        if (m < 0) break;
                        back += Math.Sqrt((x[j] - x[m]) * (x[j] - x[m]) + (z[j] - z[m]) * (z[j] - z[m]));
                        if (back > app) break;
                        lim[m] = true; j = m;
                    }
                }
                for (int k = 0; k < n; k++)
                {
                    if (!lim[k]) continue;
                    var nd = ns[k]; bool any = false;
                    for (int f = 0; f < nd.Count; f++)
                    {
                        if (nd[f].id != 29) continue;
                        var raw = (byte[])nd[f].raw.Clone();
                        int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                        for (int q = 0; q < m; q++) { double o = UxBin.F32BE(raw, 8 + 4 * q); if (o < 0 || DECK_FT_S < o) { UxBin.PutF32(raw, 8 + 4 * q, (float)DECK_FT_S, true); any = true; } }
                        nd[f] = new UxTdfItem(29, nd[f].size, raw);
                    }
                    if (any) lowered++;
                }
            }
            return new JObj().Set("over_ft", DECK_OVER_FT).Set("speed_ft_s", DECK_FT_S).Set("deck_nodes", nodes).Set("nodes_limited", lowered);
        }

        /// LEAD_FT: how far before a limited stretch of the waypoint route that RouteLeadIns lists its limit begins (issue #60, RouteFixWorlds
        /// rows). The steering (rx_free_ride_steer, 0050c500) reads the limit of its target's previous node: under it the rider opens the
        /// throttle, over it he shuts it and brakes by his distance from the line over the segment's length (Greenfield's riders lost 9 ft/s
        /// per second when up to 10 ft/s over, 21 - 28 when 10 - 40 over), and the corner rule writes a corner's speed over its whole braking
        /// approach, so a stretch entered fast is braked inside it, on its own curves. Greenfield's highway bridge, east approach: the corner
        /// before gate 5 (route node 256, 28 degrees) holds nodes 249 - 256 at 40 ft/s, and the gentle corners before them leave 245 - 248 at
        /// 64 - 70; riders reached 250 - 251 at 64 - 69 ft/s, braked through the curves at 250, 252 and 253 (9, 8 and 15 degrees), ended
        /// 13 - 25 ft off the line and slid north off the embankment into the river valley: 24 of 82 passes in thirty 6-minute runs (riders
        /// asked 6 - 16, 5 - 11 AI riders logged; AI 90 / 95 / 110 / 120). With the stretch's 40 ft/s from node 245, 100 ft earlier, riders
        /// brake on the straighter road before it (the 10 and 11 degree bends at 245 - 246) and 3 of 79 left the road (valley entries from
        /// the east 7 against 25, drownings under the bridge 3 against 18, riders more than 25 ft north of the line at the curve 15 of 80
        /// against 35 of 82); gate 5's south side got slightly worse, not significantly (1 -> 3 riders into the south valley, box wrecks 1 of
        /// 66 -> 5 of 82, one 4 s stop under the deck's east end); a braking ramp of 15 ft/s^2 before the stretch instead gave 12 of 79 and
        /// left as many riders north of the line (35 of 80).
        const double LEAD_FT = 100.0;
        /// The limited stretches of the waypoint route whose limit begins LEAD_FT earlier (LeadIns), per world (opt-in, RouteFixWorlds rows,
        /// after that world's own runs): a point (x, z) at the stretch's first node, found by position (Route numbers the route afresh when
        /// its rules change).
        public static readonly Dictionary<string, (double x, double z)[]> RouteLeadIns = UxCommon.WithFrRutVariantsOf(new Dictionary<string, (double x, double z)[]>
        {
            ["greenfield-fr"] = new[] { (-730.9, -1330.5) },     // the highway bridge's east approach: the 40 ft/s stretch from route node 249
        });
        /// RouteLeadIns' lead-ins written into the lap's grid 29 (per cell, only lowering): the lap nodes less than LEAD_FT (along the route)
        /// before the lap node nearest a listed point get that node's own limit; a listed point no lap node lies within MAX_STEP_FT of is
        /// left out and recorded (points_missed). Returns the record.
        static JObj LeadIns(Course c, (double x, double z)[] at)
        {
            int n = c.lap.Count;
            var x = new double[n]; var z = new double[n];
            for (int k = 0; k < n; k++) { var p = C(c.lap[k]); x[k] = p[0]; z[k] = p[2]; }
            float[] Cells(List<UxTdfItem> nd)
            {
                foreach (var it in nd)
                    if (it.id == 29)
                    {
                        int m = checked((int)(UxBin.U32BE(it.raw, 0) * UxBin.U32BE(it.raw, 4)));
                        var v = new float[m]; for (int q = 0; q < m; q++) v[q] = UxBin.F32BE(it.raw, 8 + 4 * q);
                        return v;
                    }
                return new float[0];
            }
            var low = new HashSet<int>(); var stretches = new List<object>(); var missed = new List<object>();
            foreach (var (px, pz) in at)
            {
                int s = -1; double bd = double.PositiveInfinity;
                for (int k = 0; k < n; k++) { double d = (x[k] - px) * (x[k] - px) + (z[k] - pz) * (z[k] - pz); if (d < bd) { bd = d; s = k; } }
                if (s < 0 || bd > MAX_STEP_FT * MAX_STEP_FT) { missed.Add(new List<object> { px, pz }); continue; }
                var vs = Cells(c.lap[s]);
                double back = 0;
                for (int j = s, guard = 0; guard < n; guard++)
                {
                    int m = j > 0 ? j - 1 : n - 1;
                    back += Math.Sqrt((x[j] - x[m]) * (x[j] - x[m]) + (z[j] - z[m]) * (z[j] - z[m]));
                    if (back >= LEAD_FT) break;
                    var nd = c.lap[m];
                    for (int f = 0; f < nd.Count; f++)
                    {
                        if (nd[f].id != 29) continue;
                        var raw = (byte[])nd[f].raw.Clone(); bool any = false;
                        int cells = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                        for (int q = 0; q < cells && q < vs.Length; q++)
                        {
                            if (vs[q] < 0) continue;
                            double o = UxBin.F32BE(raw, 8 + 4 * q);
                            if (o < 0 || vs[q] < o) { UxBin.PutF32(raw, 8 + 4 * q, vs[q], true); any = true; }
                        }
                        if (any) { nd[f] = new UxTdfItem(29, nd[f].size, raw); low.Add(m); }
                    }
                    j = m;
                }
                stretches.Add(new List<object> { (long)s, Math.Round(x[s], 1), Math.Round(z[s], 1), vs.Length > 0 ? (object)Math.Round(vs[0], 1) : null });
            }
            var rec = new JObj().Set("lead_ft", LEAD_FT).Set("stretches", stretches).Set("stretches_fields", "lap node, x, z, its limit (ft/s, cell 0)")
                .Set("nodes_limited", (long)low.Count);
            if (missed.Count > 0) rec.Set("points_missed", missed);
            return rec;
        }

        // ------------------------------------------------------------------------------------------------ no respawn on steep ground
        const double STEEP_ALONG = 0.58, STEEP_ACROSS = 0.45, STEEP_HALF_FT = 4.0;
        /// The free ride worlds whose free ride sections take the course lines' steep-ground rule too (issue #63). Copper Valley's line
        /// climbs mesa faces (section 0 nodes 14 - 16 at x 170 - 181, z 1187 - 1200: 0.85 - 1.56 along), and an AI rider who wrecks there is
        /// put back on the same node, on the face, and wrecks again (9 times in 22 s in one run). Opt-in per world, after its own look: the
        /// other worlds keep their lines' bytes.
        public static readonly string[] FreeRideSteepWorlds = UxCommon.WithFrRutVariantsOf(new[] { "coyoteridge-fr" });
        /// The Free Ride respawn (core 00561650) puts a rider down at a node's centre facing its direction (26) and skips nodes whose
        /// grid 28 carries 0x2. A course node whose centre stands on ground steeper than the nationals' respawn rule along the line
        /// (UxAiLimits --steep-norespawn 0.58) or STEEP_ACROSS across it (a rider put down there falls over at once, again and again) gets
        /// 0x2 in every cell. Returns how many nodes were marked.
        static long SteepNoRespawn(List<List<UxTdfItem>> ns, UxAiLimits.HfSampler H) => SteepNoRespawn(ns, H, false, out _);
        /// keepEnd (a free ride section no next link leaves, FreeRideSteepWorlds): the section's trailing run of steep nodes is not marked.
        /// The respawn walks forward from a marked node to the next unmarked one and, past the end of a section with no next link, finds no
        /// point at all: the rider is then reset where his vehicle was last safe (race_player.c respawn_at_point), as on the mesa starts
        /// (issue #63: Copper Valley's sections 6 and 23 end on two steep nodes each). keptAtEnd: the steep nodes left for that.
        static long SteepNoRespawn(List<List<UxTdfItem>> ns, UxAiLimits.HfSampler H, bool keepEnd, out long keptAtEnd)
        {
            long marked = 0; keptAtEnd = 0;
            int end = ns.Count;
            if (keepEnd) while (end > 0 && Steep(ns[end - 1], H)) { end--; keptAtEnd++; }
            for (int i = 0; i < end; i++)
            {
                var n = ns[i];
                if (!Steep(n, H)) continue;
                for (int k = 0; k < n.Count; k++)
                {
                    if (n[k].id != 28) continue;
                    var raw = (byte[])n[k].raw.Clone();
                    int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                    for (int q = 0; q < m; q++) UxBin.PutU32(raw, 8 + 4 * q, UxBin.U32BE(raw, 8 + 4 * q) | 0x2u, true);
                    n[k] = new UxTdfItem(28, n[k].size, raw);
                }
                marked++;
            }
            return marked;
        }
        // ------------------------------------------------------------------------------------------------ no respawn in deep water
        /// The free ride nodes that stand in water deeper than the line may run through (FORD_MAX_FT), or between two such fords with no dry
        /// way off, and are no respawn points (issue #66):
        /// per world (opt-in, after that world's own runs) the free ride nodes (section, first node, last node; Untamed's own numbering of
        /// AI/<World>-fr.tdf07, which no rule renumbers) that get 0x2 in every cell of grid 28, SteepNoRespawn's mark: the Free Ride respawn
        /// (core 00561650) puts a rider down on his target node and walks forward past a marked one to the next unmarked node.
        /// Pine Lakes: Untamed's own line wades water no detour clears (FordDetours forced on for it: "no shift clears it" on all four
        /// stretches, and it would move the dam crest road's nodes, whose deck is not in the ground grid). Section 8 crosses two bays of the
        /// reservoir either side of an island reached only through 3 ft or more of water (121 and 88 ft of line, up to 3.4 / 3.6 ft; nodes
        /// 9 - 11 in 3.02 / 2.95 / 2.05 ft, nodes 19 - 20 in 2.74 / 2.37 ft), sections 28 and 29 the creek's pool (45 ft, up to 4.4 ft; their
        /// nodes 5 in 2.09 and 3.58 ft); no other node off the dam's crest road stands in more than 1.1 ft. The core moves a drowned AI
        /// rider's target on along his line to the first node not under water (rx_rc_drowned_node, issue #64), and in section 8's first bay
        /// that is the island (node 12, at the waterline): the rider is put down there and drowns again in the second bay 9 - 10 s later.
        /// So the island (nodes 12 - 18) is marked with the wet nodes, and he comes back past the second bay (node 21); a wrecked rider, whom
        /// the core's drowned-node rule does not move, is kept off the wet nodes too. Eight 6-minute runs of 8 - 15 AI riders on that core,
        /// the water without marks -> with them: drowned again within 10 s 9 -> 0 (all 9 put back on the island), drownings in section 8's
        /// bays 23 -> 13, AI resets 1,022 -> 991, distance 1,457,704 -> 1,468,260 ft; nobody is put down in water deeper than 2 ft either
        /// way (14 were in the same runs on a core without the drowned-node rule).
        public static readonly Dictionary<string, (int s, int a, int b)[]> WetNodes = UxCommon.WithFrRutVariantsOf(new Dictionary<string, (int s, int a, int b)[]>
        {
            ["pinelakes-fr"] = new[] { (8, 9, 20), (28, 5, 5), (29, 5, 5) },
        });
        /// WetNodes' marks written into `secs` (the free ride sections); a listed node the line does not have stops the build. Returns the record.
        static JObj WetNoRespawn(List<UxTdfSection> secs, (int s, int a, int b)[] list)
        {
            long marked = 0; var ranges = new List<object>();
            foreach (var (s, a, b) in list)
            {
                if (s < 0 || s >= secs.Count || a < 0 || b < a || b >= secs[s].nodes.Count)
                    throw new UxException("UxFrLines: wet nodes " + s + "/" + a + "-" + b + " are not in the free ride line (" + secs.Count + " sections)");
                for (int n = a; n <= b; n++)
                {
                    var node = secs[s].nodes[n];
                    for (int k = 0; k < node.Count; k++)
                    {
                        if (node[k].id != 28) continue;
                        var raw = (byte[])node[k].raw.Clone();
                        int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                        for (int q = 0; q < m; q++) UxBin.PutU32(raw, 8 + 4 * q, UxBin.U32BE(raw, 8 + 4 * q) | 0x2u, true);
                        node[k] = new UxTdfItem(28, node[k].size, raw);
                    }
                    marked++;
                }
                ranges.Add(new List<object> { (long)s, (long)a, (long)b });
            }
            return new JObj().Set("nodes_marked", marked).Set("ranges", ranges).Set("ranges_fields", "section, first node, last node");
        }
        /// Does node `n` stand on ground steeper than STEEP_ALONG along its direction (26) or STEEP_ACROSS across it (SteepNoRespawn's test)?
        static bool Steep(List<UxTdfItem> n, UxAiLimits.HfSampler H)
        {
            var f = UxTdf07.NodeDict(n); var c = UxTdf07.Vec3(UxTdf07.Field(f, 21)); var d = UxTdf07.Vec3(UxTdf07.Field(f, 26));
            double l = Math.Sqrt(d[0] * d[0] + d[2] * d[2]); if (l < 1e-6) return false;
            double dx = d[0] / l, dz = d[2] / l, h = STEEP_HALF_FT;
            double along = Math.Abs(H[c[0] + h * dx, c[2] + h * dz] - H[c[0] - h * dx, c[2] - h * dz]) / (2 * h);
            double across = Math.Abs(H[c[0] - h * dz, c[2] + h * dx] - H[c[0] + h * dz, c[2] - h * dx]) / (2 * h);
            return !(along <= STEEP_ALONG && across <= STEEP_ACROSS);
        }

        // ------------------------------------------------------------------------------------------------ the sections a rider may join
        /// The vehicle-grid rules that can keep a slow rider off a section: only above the section's speed (0x8, 0x10) or on one side
        /// (0x200, 0x400). 0x4 (only below the speed) never refuses a rider starting slow, so it stays.
        const uint FORK_RULES = 0x8 | 0x10 | 0x200 | 0x400;
        /// A section's vehicle grid (field 19, core +0x18 + 4 * (kind + 4 * class)) holds per vehicle bit 0 (the vehicle may ride it) and
        /// the rule the section chooser (core 0050a360) takes the section by: 0x20 preferred, 0x2 at random, else only above or below
        /// the section's own speed (0x4 / 0x8 / 0x10, against grid 18) or on one side (0x200 / 0x400). The roaming's choice of a section
        /// (0052f0e0) runs every candidate near a rider through that chooser, every frame. A section no next link (14) leads into is only
        /// ever joined that way, so a speed rule there keeps a rider who starts beside it, slow, off it for good: Crawley Creek's section
        /// 10 (0x91 at 88 ft/s: only when faster) lies 45 ft from free ride start 9 and was that rider's only candidate in every frame of
        /// the first 8 s; it never took it and rode 68 s across the world instead (issue #59 finding 6). In every cell of such a section
        /// that allows the vehicle and carries one of FORK_RULES (and neither 0x2 nor 0x20) the rule becomes 0x2. Untamed's own forks
        /// between unlinked sections are picked by this same choice (Crawley's 10 / 22 after section 9): there a fast rider still takes
        /// 10 (section 22's 0x4 refuses him), a slow one may now take either. Returns the record (sections changed, cells).
        static JObj PlainForkRules(List<UxTdfSection> secs)
        {
            var linked = new HashSet<long>();
            foreach (var s in secs) foreach (uint t in UxTdf07.Links(s, 14)) linked.Add(t);
            var changed = new List<object>(); long cells = 0;
            for (int k = 0; k < secs.Count; k++)
            {
                if (linked.Contains(k)) continue;
                var f = secs[k].fields;
                for (int i = 0; i < f.Count; i++)
                {
                    if (f[i].id != 19) continue;
                    var raw = (byte[])f[i].raw.Clone();
                    int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4))); long n = 0;
                    for (int q = 0; q < m; q++)
                    {
                        uint v = UxBin.U32BE(raw, 8 + 4 * q);
                        if ((v & 1) == 0 || (v & 0x22) != 0 || (v & FORK_RULES) == 0) continue;
                        UxBin.PutU32(raw, 8 + 4 * q, (v & ~FORK_RULES) | 0x2, true); n++;
                    }
                    if (n == 0) continue;
                    f[i] = new UxTdfItem(19, f[i].size, raw); cells += n; changed.Add(new List<object> { (long)k, n });
                }
            }
            return new JObj().Set("cells", cells).Set("sections", changed);
        }

        // ------------------------------------------------------------------------------------------------ round the event dressing
        const double CLEAR_FT = 8.0, MAX_SHIFT_FT = 30.0;
        /// The free ride worlds whose free ride nodes ClearDressing also tries on the other side, with the final line's uncleared nodes
        /// recorded (issue #59 finding 7; opt-in per world, after its own look: other worlds keep their lines' bytes until then).
        public static readonly string[] ClearBothSidesWorlds = UxCommon.WithFrRutVariantsOf(new[] { "crawley-fr", "greenfield-fr", "coyoteridge-fr" });
        /// The ClearBothSidesWorlds rows whose free ride nodes that neither side clears still move part of the way: to the shift (either side, up
        /// to MAX_SHIFT_FT) whose moved line stands farthest from the dressing, when that is BEST_GAIN_FT or more farther than the line as it is
        /// (issue #63: on Copper Valley the rigid test, which judged a shift as if the neighbours moved too, had moved three such nodes 2 - 7 ft
        /// off parked cars; judged on the real move, both sides fail and the nodes stayed inside the cars).
        public static readonly string[] ClearBestEffortWorlds = UxCommon.WithFrRutVariantsOf(new[] { "coyoteridge-fr" });
        const double BEST_GAIN_FT = 1.0;
        /// The rows whose ClearDressing leaves out the canopies a rider rides under (CanopyDressing: tents whose collision is their roof)
        /// (issue #63: on Copper Valley the line runs under the national pits' PartyTent and RainbowTent roofs, where riders pass at ground
        /// level; moving it out from under them bent section 30 node 13's half segment into Box_Truck 5136368, on the stretch the stuck
        /// watchdog puts riders on).
        public static readonly string[] ClearCanopyWorlds = UxCommon.WithFrRutVariantsOf(new[] { "coyoteridge-fr" });
        static readonly string[] CanopyDressing = { "PartyTent", "RainbowTent" };
        /// Untamed's free ride world carries none of the events' dressing, and its free ride line runs where that dressing now stands (an
        /// old truck, a waypoint post). Each node of `secs` (the free ride sections and the waypoint route) closer than CLEAR_FT on the
        /// ground plan to the collision of a static entity (CollisionRSData) that only the event sub-scenes hold (level.json 'present'
        /// without Base and FreeRide) moves sideways, away from it, until it is CLEAR_FT clear (at most MAX_SHIFT_FT; its edges with it);
        /// the moved nodes' and their neighbours' lengths (24) and directions (26) follow. Physics props (bales, signs, cones) are pushed
        /// aside by a rider and stay as they are. With `bothSides` (the free ride sections of a ClearBothSidesWorlds row, issue #59) a node
        /// that shift cannot clear tries the other side: for a node inside a piece of dressing the side "away" was arbitrary (the nearest
        /// point is a triangle's centroid); both sides are then judged on how the line really moves, each half segment by its share of the
        /// node's move (the rigid test passed nodes left 5 - 6 ft from the dressing); and a last pass lists every node of the cleared line still closer than CLEAR_FT, with where it is (not_cleared_at: a
        /// later move can bend a cleared node's half segment back in; FordDetours, on a FordWorlds row, runs after it). Returns the record.
        static JObj ClearDressing(List<UxTdfSection> secs, UxDiscLevel disc, UxLevelRow lv, JObj levelDoc, CancellationToken cancel, bool bothSides = false,
            bool bestEffort = false, bool passCanopies = false)
        {
            var dress = new List<UxRace.LevelEntity>(); long canopies = 0;
            foreach (var e in UxRace.Entities(levelDoc))
            {
                if (!e.Kept || !e.collision || e.type != "CollisionRSData") continue;
                bool own = false;
                foreach (object p in (e.raw.Get("present") as List<object>) ?? new List<object>()) if (p as string == "Base" || p as string == "FreeRide") own = true;
                if (own) continue;
                if (passCanopies && Array.IndexOf(CanopyDressing, e.name) >= 0) { canopies++; continue; }
                dress.Add(e);
            }
            var rec = new JObj().Set("clear_ft", CLEAR_FT).Set("dressing_entities", (long)dress.Count);
            if (passCanopies) rec.Set("canopies_left_out", canopies);
            if (dress.Count == 0) return rec;
            var cw = new UxRace.CollisionWorld(lv, disc, levelDoc, dress, new UxRace.ExtractIndex(levelDoc), new Dictionary<string, double[]>(StringComparer.Ordinal), null, cancel);
            var byId = new Dictionary<long, string>(); foreach (var e in dress) byId[e.id] = e.name;
            int nt = cw.Count; const double CELL = 16;
            var grid = new Dictionary<long, List<int>>();
            long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
            for (int t = 0; t < nt; t++)
            {
                double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
                for (int v = 0; v < 3; v++) { double x = cw.tris[9 * t + 3 * v], z = cw.tris[9 * t + 3 * v + 2]; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); z0 = Math.Min(z0, z); z1 = Math.Max(z1, z); }
                if (x1 - x0 > 400 || z1 - z0 > 400) continue;
                for (int cx = (int)Math.Floor((x0 - CLEAR_FT) / CELL); cx <= (int)Math.Floor((x1 + CLEAR_FT) / CELL); cx++)
                    for (int cz = (int)Math.Floor((z0 - CLEAR_FT) / CELL); cz <= (int)Math.Floor((z1 + CLEAR_FT) / CELL); cz++)
                    { long k = Key(cx, cz); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(); l.Add(t); }
            }
            // the nearest point of the dressing's ground plan to (x, z): its distance (0 inside a triangle), the point, the owner
            double Near(double x, double z, out double qx, out double qz, out long who)
            {
                qx = x; qz = z; who = -1; double best = double.PositiveInfinity;
                if (!grid.TryGetValue(Key((int)Math.Floor(x / CELL), (int)Math.Floor(z / CELL)), out var l)) return best;
                foreach (int t in l)
                {
                    double ax = cw.tris[9 * t], az = cw.tris[9 * t + 2], bx = cw.tris[9 * t + 3], bz = cw.tris[9 * t + 5], cx = cw.tris[9 * t + 6], cz = cw.tris[9 * t + 8];
                    double d0 = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                    if (Math.Abs(d0) > 1e-9)
                    {
                        double l1 = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / d0, l2 = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / d0;
                        if (l1 >= 0 && l2 >= 0 && l1 + l2 <= 1) { if (0 < best) { best = 0; qx = (ax + bx + cx) / 3; qz = (az + bz + cz) / 3; who = cw.owner[t]; } continue; }
                    }
                    for (int e = 0; e < 3; e++)
                    {
                        double px = cw.tris[9 * t + 3 * e], pz = cw.tris[9 * t + 3 * e + 2], rx = cw.tris[9 * t + 3 * ((e + 1) % 3)], rz = cw.tris[9 * t + 3 * ((e + 1) % 3) + 2];
                        double vx = rx - px, vz = rz - pz, L = vx * vx + vz * vz;
                        double s = L > 0 ? Math.Max(0, Math.Min(1, ((x - px) * vx + (z - pz) * vz) / L)) : 0;
                        double ex = px + s * vx, ez = pz + s * vz, d = Math.Sqrt((ex - x) * (ex - x) + (ez - z) * (ez - z));
                        if (d < best) { best = d; qx = ex; qz = ez; who = cw.owner[t]; }
                    }
                }
                return best;
            }
            // the node and the points every 2 ft of the half segments either side of it (to the midpoints with its neighbours)
            // (w: the share of the node's own move a sample takes: 1 at the node, 1 - 0.5 q / m along a half segment, whose far end is the
            // midpoint with a neighbour that stays)
            List<(double x, double z, double w)> Samples(List<List<UxTdfItem>> ns, int k)
            {
                var c = C(ns[k]); var a = C(ns[Math.Max(k - 1, 0)]); var b = C(ns[Math.Min(k + 1, ns.Count - 1)]);
                var o = new List<(double x, double z, double w)> { (c[0], c[2], 1.0) };
                foreach (var e in new[] { a, b })
                {
                    double hx = 0.5 * (e[0] - c[0]), hz = 0.5 * (e[2] - c[2]); int m = (int)Math.Ceiling(Math.Sqrt(hx * hx + hz * hz) / 2.0);
                    for (int q = 1; q <= m; q++) o.Add((c[0] + hx * q / m, c[2] + hz * q / m, 1.0 - 0.5 * q / m));
                }
                return o;
            }
            long moved = 0, left = 0, otherSide = 0, partly = 0; var what = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var s in secs)
            {
                var ns = s.nodes;
                var touched = new HashSet<int>();
                for (int k = 0; k < ns.Count; k++)
                {
                    var a = C(ns[Math.Max(k - 1, 0)]); var b = C(ns[Math.Min(k + 1, ns.Count - 1)]);
                    var samples = Samples(ns, k);
                    double d = double.PositiveInfinity, qx = 0, qz = 0, px = 0, pz = 0; long who = -1;
                    foreach (var sm in samples) { double dd = Near(sm.x, sm.z, out double ax_, out double az_, out long w_); if (dd < d) { d = dd; qx = ax_; qz = az_; who = w_; px = sm.x; pz = sm.z; } }
                    if (!(d < CLEAR_FT)) continue;
                    // sideways: across the line's direction at this node, on the side away from the dressing
                    double tx = b[0] - a[0], tz = b[2] - a[2], tl = Math.Sqrt(tx * tx + tz * tz);
                    if (tl < 1e-6) continue;
                    double sx = -tz / tl, sz = tx / tl;
                    if ((px - qx) * sx + (pz - qz) * sz < 0) { sx = -sx; sz = -sz; }
                    double Worst(double off) { double best = double.PositiveInfinity; foreach (var sm in samples) best = Math.Min(best, Near(sm.x + sx * off, sm.z + sz * off, out _, out _, out _)); return best; }
                    // (bothSides: either side judged on how the line really moves, each sample by its share w; Worst / Moved read sx / sz)
                    double Moved(double off) { double best = double.PositiveInfinity; foreach (var sm in samples) best = Math.Min(best, Near(sm.x + sx * off * sm.w, sm.z + sz * off * sm.w, out _, out _, out _)); return best; }
                    double shift = 0, nd = d;
                    while (nd < CLEAR_FT && shift < MAX_SHIFT_FT) { shift += 1.0; nd = bothSides ? Moved(shift) : Worst(shift); }
                    if (nd < CLEAR_FT && bothSides)
                    {   // the other side
                        sx = -sx; sz = -sz; double s2 = 0, n2 = d;
                        while (n2 < CLEAR_FT && s2 < MAX_SHIFT_FT) { s2 += 1.0; n2 = Moved(s2); }
                        if (!(n2 < CLEAR_FT)) { shift = s2; nd = n2; otherSide++; }
                        else { sx = -sx; sz = -sz; }
                    }
                    bool part = false;
                    if (nd < CLEAR_FT && bothSides && bestEffort)
                    {   // neither side clears: the farthest the moved line gets from the dressing, either side (sx / sz are as they were after both)
                        double bd = d, bs = 0, bsx = sx, bsz = sz;
                        for (int side = 0; side < 2; side++)
                        {
                            for (double off = 1.0; off <= MAX_SHIFT_FT; off += 1.0) { double m = Moved(off); if (m > bd) { bd = m; bs = off; bsx = sx; bsz = sz; } }
                            sx = -sx; sz = -sz;
                        }
                        if (bd >= d + BEST_GAIN_FT) { sx = bsx; sz = bsz; shift = bs; nd = bd; part = true; partly++; }
                    }
                    string nm = byId.TryGetValue(who, out var w) ? w : who.ToString();
                    what[nm] = (what.TryGetValue(nm, out long cnt) ? cnt : 0) + 1;
                    if (nd < CLEAR_FT) left++;
                    if (nd < CLEAR_FT && !part) continue;
                    for (int q = 0; q < ns[k].Count; q++)
                    {
                        var it = ns[k][q];
                        if (it.id != 21 && it.id != 22 && it.id != 23 && it.id != 44 && it.id != 45) continue;
                        var v = UxTdf07.Vec3(it.raw);
                        ns[k][q] = new UxTdfItem(it.id, it.size, V3(v[0] + sx * shift, v[1], v[2] + sz * shift));
                    }
                    moved++; touched.Add(k);
                }
                foreach (int k in touched)
                    for (int j = Math.Max(k - 1, 0); j <= k && j + 1 < ns.Count; j++)
                    {
                        var p = C(ns[j]); var q = C(ns[j + 1]);
                        double dx = q[0] - p[0], dz = q[2] - p[2], l = Math.Sqrt(dx * dx + dz * dz);
                        Put(ns[j], 24, Fw(l));
                        if (l > 1e-6) Put(ns[j], 26, V3(dx / l, 0, dz / l));
                    }
            }
            var wl = new JObj(); foreach (var kv in what) wl.Set(kv.Key, kv.Value);
            rec.Set("nodes_moved", moved).Set("nodes_not_cleared", left).Set("by_entity", wl);
            if (bestEffort) rec.Set("nodes_moved_part_way", partly);
            if (!bothSides) return rec;
            // the cleared line (before any ford detour): every node still closer than CLEAR_FT (section, node, x, z, ft, the dressing)
            var at = new List<object>();
            for (int si = 0; si < secs.Count; si++)
            {
                var ns = secs[si].nodes;
                for (int k = 0; k < ns.Count; k++)
                {
                    double d = double.PositiveInfinity; long who = -1;
                    foreach (var sm in Samples(ns, k)) { double dd = Near(sm.x, sm.z, out _, out _, out long w_); if (dd < d) { d = dd; who = w_; } }
                    if (!(d < CLEAR_FT)) continue;
                    var c = C(ns[k]);
                    at.Add(new List<object> { (long)si, (long)k, Math.Round(c[0], 1), Math.Round(c[2], 1), Math.Round(d, 2), byId.TryGetValue(who, out var w) ? w : who.ToString() });
                }
            }
            return rec.Set("other_side", otherSide).Set("not_cleared_at", at).Set("not_cleared_fields", "section, node, x, z, ft from the dressing, the dressing");
        }

        // ------------------------------------------------------------------------------------------------ off deep water (fords)
        /// The free ride worlds whose free ride line is moved off deep water and slowed beside it (issue #59): opt-in per world, after
        /// that world's own look. Crawley Creek: Untamed's line fords the creek through a 4.3 ft pool 50 - 60 ft beside a riffle under 2 ft
        /// (ford A, sections 6 and 18), and a Reflex bike drowns in the pool on every crossing.
        public static readonly string[] FordWorlds = UxCommon.WithFrRutVariantsOf(new[] { "crawley-fr" });
        public static bool Fords(UxLevelRow lv) => lv != null && Array.IndexOf(FordWorlds, lv.shortName) >= 0;
        /// The free ride nodes put at a place of their own where Untamed's line fords water deeper than a bike can ride and no ford detour
        /// (FordDetours: the stretch shifted sideways as a whole, up to FORD_MAX_SHIFT_FT) clears it (issue #67): per world (opt-in, after that
        /// world's own runs) the free ride nodes (section, node: Untamed's own numbering of AI/<World>-fr.tdf07, which no rule renumbers) and
        /// the x, z each is moved to; its edge and lead points move with it, its and its previous node's lengths (24) and directions (26)
        /// follow, and the section's length (13) grows by what its nodes' lengths grew (MoveNodes, after the dressing clearance).
        /// Clearwater: section 12 fords the lake's narrows at (696, -166) through 3 - 5.5 ft of water (its 8 ft corridor; a bike ridden along
        /// the line drowns at (719, -163)), and its node 11 (723, -160), a respawn point (00561650 puts a rider whose target it is down on
        /// it), stands in 3.1 ft of it: a bike put down there is under water at once and drowns within a second riding on to node 12. 30 - 40
        /// ft north the narrows have a bar under 2 ft, but nodes 10 - 13 are 110 - 160 ft apart and no shift of the whole stretch follows it:
        /// nodes 11 and 12 moved onto the bar keep the corridor within 2.1 ft (the bike's underwater depth is about 2.35 ft), put node 11 in
        /// 0.35 ft of water and turn the line by at most 17 deg (it turned 11). Their edges move with them, so the band between the edges
        /// still crosses the channel (up to 4.5 ft) and fast AI riders still cut through it (three 6-minute runs of 10 - 12 riders: all 5
        /// crossings over 2.5 - 4.9 ft of water at 22 - 64 ft/s, none drowned).
        /// Pine Lakes (issue #66; not fords, the same remedy): two nodes of Untamed's free ride line stand inside a car of the national's car
        /// park, where no sideways shift of ClearDressing clears the row: section 46 node 3 (-420.2, -771.6) in SUV_Tan 5123640 and section 5
        /// node 10 (-897.9, -1108.3) in SUV_Black 5100800. The core seats a node on the highest collision over it, so both stood on the
        /// car's roof (8.1 and 7.8 ft over the ground), and the Free Ride respawn put a wrecked rider whose target the node was back on the
        /// roof, where he fell off, wrecked and was put back, up to 8 times in a row: section 46's node 3 took 25 of the 255 wreck respawns
        /// of five 3-minute runs of 9 - 13 riders (section 5's node none). Each is moved to the nearest place 8 ft clear of every static
        /// collision for the node and its half segments (15.8 ft, between SUV_Tan and SmallCar_DarkBlule; 34.2 ft, round the east end of
        /// its row): both stand on the ground, and section 46's node 3 took 2 of 219 wreck respawns in the same runs.
        public static readonly Dictionary<string, (int s, int n, double x, double z)[]> NodeMoves = UxCommon.WithFrRutVariantsOf(new Dictionary<string, (int s, int n, double x, double z)[]>
        {
            ["clearwater-fr"] = new[] { (12, 11, 700.0, -130.0), (12, 12, 610.0, -175.0) },
            ["pinelakes-fr"] = new[] { (5, 10, -870.0, -1128.0), (46, 3, -434.0, -764.0) },
        });
        /// NodeMoves' moves written into `secs` (the free ride sections); a listed node the line does not have stops the build. Returns the record.
        static JObj MoveNodes(List<UxTdfSection> secs, (int s, int n, double x, double z)[] list)
        {
            double Length(List<List<UxTdfItem>> ns) { double l = 0; foreach (var nd in ns) { var f = UxTdf07.First(nd, 24); if (f != null && f.Length >= 4) l += UxBin.F32BE(f, 0); } return l; }
            var moved = new List<object>(); var bySection = new SortedDictionary<int, SortedSet<int>>();
            var len0 = new Dictionary<int, double>();
            foreach (var (s, n, x, z) in list)
            {
                if (s < 0 || s >= secs.Count || n < 0 || n >= secs[s].nodes.Count)
                    throw new UxException("UxFrLines: node move " + s + "/" + n + " is not in the free ride line (" + secs.Count + " sections)");
                var ns = secs[s].nodes;
                if (!len0.ContainsKey(s)) len0[s] = Length(ns);
                var c = C(ns[n]); double ox = x - c[0], oz = z - c[2];
                for (int q = 0; q < ns[n].Count; q++)
                {
                    var it = ns[n][q];
                    if (it.id != 21 && it.id != 22 && it.id != 23 && it.id != 44 && it.id != 45) continue;
                    var v = UxTdf07.Vec3(it.raw);
                    ns[n][q] = new UxTdfItem(it.id, it.size, V3(v[0] + ox, v[1], v[2] + oz));
                }
                if (!bySection.TryGetValue(s, out var set)) bySection[s] = set = new SortedSet<int>();
                set.Add(n);
                moved.Add(new List<object> { (long)s, (long)n, Math.Round(c[0], 1), Math.Round(c[2], 1), Math.Round(x, 1), Math.Round(z, 1), Math.Round(Math.Sqrt(ox * ox + oz * oz), 1) });
            }
            foreach (var kv in bySection)
            {
                var ns = secs[kv.Key].nodes; var redo = new SortedSet<int>();
                foreach (int n in kv.Value) { if (n > 0) redo.Add(n - 1); if (n + 1 < ns.Count) redo.Add(n); }
                foreach (int j in redo)
                {
                    var p = C(ns[j]); var q = C(ns[j + 1]);
                    double dx = q[0] - p[0], dz = q[2] - p[2], l = Math.Sqrt(dx * dx + dz * dz);
                    Put(ns[j], 24, Fw(l));
                    if (l > 1e-6) Put(ns[j], 26, V3(dx / l, 0, dz / l));
                }
                var fs = secs[kv.Key].fields;
                for (int i = 0; i < fs.Count; i++)
                    if (fs[i].id == 13 && fs[i].raw.Length >= 4) { fs[i] = new UxTdfItem(13, fs[i].size, Fw(UxBin.F32BE(fs[i].raw, 0) + (Length(ns) - len0[kv.Key]))); break; }
            }
            return new JObj().Set("moved", moved).Set("moved_fields", "section, node, x, z before, x, z after, ft moved");
        }
        /// The waypoint route's ways across water (issue #65): per world (opt-in, after that world's own runs) the points a leg of the route
        /// is led through, straight from one to the next, between its gate (GateIndex) and the next gate, in table order; such a leg takes
        /// none of the line's own pieces. Split Oak: the waypoint race crosses the brook between gates 2 and 3 and both its channels between
        /// gates 5 and 6. Untamed's own line fords the west channel with nodes in 2.1 - 3.7 ft of water and leaves gaps at the other two
        /// crossings, which Route spans with straight hops: the route ran through 4.2 ft (from gate 2), 4.1 ft (the west channel) and 5.3 ft
        /// (the east channel), 54 - 124 ft of water each (the core's reading of Untamed's levels; a bike is under water from 2.35 ft and
        /// drowns at 3.6 or after 3 s under), and riders on it drowned at all three (six 3-minute runs of 9 - 14 riders: 18 drownings;
        /// none with the bed dry, none with these ways). The leg from gate 2 now crosses 330 ft downstream, at the shallowest place near it
        /// (2.3 ft deep on the line, 2.5 at its edges: the riders cross it without drowning); the leg from gate 5 goes back
        /// round the farm's west side (44 ft or more from its fences, 39 from its barns) and over the large covered bridge (deck y 246.5,
        /// 12 ft over the brook) to gate 6: the shallowest way across between the two gates is 3.1 - 3.3 ft deep with 360 - 450 ft of it
        /// over 2.35 ft, and the bridge is the only dry one. Past the bridge the route turns east 25 ft beyond the deck's north-east end, at
        /// (-1908, 1583), so that the turn's limit (33 ft/s over the 150 ft before it, RouteCorners) reaches back over the deck and its
        /// south-west mouth: with the turn 23 ft further on, the nodes between the turn onto the bridge's axis (60 ft before the deck) and the
        /// deck carried 73 ft/s, and the riders sped up there to 40 - 48 ft/s and ran off the axis into the bridge's walls or the brook beside
        /// it. Over 18 six-minute runs (9 - 14 riders, AI 90 / 95 / 110) clean crossings 4 of 23 -> 8 of 21 and resets at the bridge 19 -> 13
        /// (the same riders' passes paired: 5 better, 1 worse); 13 of the 21 still end against the walls or in the brook (open, issue #65).
        public static readonly Dictionary<string, (long gate, double x, double z)[]> RouteVias = UxCommon.WithFrRutVariantsOf(new Dictionary<string, (long gate, double x, double z)[]>
        {
            ["splitoak-fr"] = new[]
            {
                (2L, -1440.0, -1235.0), (2L, -1481.0, -1380.0), (2L, -1485.0, -1515.0), (2L, -1553.0, -1588.0), (2L, -1613.0, -1584.0), (2L, -1668.0, -1530.0), (2L, -1688.0, -1400.0),
                (5L, -1765.0, 196.0), (5L, -1742.0, 250.0), (5L, -1765.0, 310.0), (5L, -1840.0, 345.0), (5L, -1950.0, 360.0), (5L, -2110.0, 420.0), (5L, -2200.0, 560.0), (5L, -2215.0, 900.0), (5L, -2110.0, 1010.0), (5L, -2048.0, 1150.0), (5L, -2048.0, 1433.0), (5L, -2007.0, 1477.0), (5L, -1908.3, 1582.9), (5L, -1855.0, 1586.6), (5L, -1790.0, 1570.0), (5L, -1730.0, 1525.0), (5L, -1654.0, 1505.0), (5L, -1418.0, 1285.0), (5L, -1398.0, 1229.0), (5L, -1215.0, 1100.0), (5L, -1078.0, 921.0), (5L, -986.0, 897.0), (5L, -878.0, 789.0), (5L, -822.0, 750.0),
            },
        });
        /// The free ride worlds whose waypoint route gets issue #60's fixes (problems 3 and 4): Route without its out-and-back spikes at
        /// the gates and round the event dressing (DressPlan detours), ClearDrops judged on the ride surface (RideSurface) instead of the
        /// bare ground grid, and the limits that come with them: DeckLimits (DECK_FT_S on the deck nodes the ride walk finds, with their
        /// braking approach), RouteCorners' GATE_FT_S at a gate whose own point the route does not keep (Unspike left it out, or Nodes merged
        /// it into the line node beside it) and DETOUR_FLOOR_FT_S at the detours' turns. Opt-in per world, after its own look: Del Sol's
        /// route, whose rim moves the owner rode, keeps its bytes; Crawley Creek has no waypoint route.
        public static readonly string[] RouteFixWorlds = UxCommon.WithFrRutVariantsOf(new[] { "greenfield-fr" });
        public static bool RouteFix(UxLevelRow lv) => lv != null && Array.IndexOf(RouteFixWorlds, lv.shortName) >= 0;
        /// FORD_MAX_FT: the deepest water the line itself may run through. The core (world_veh_wheels.c) probes a bike's water about 1.1 ft
        /// over the ground, c = the depth over the probe / 2.5: c > 0.5 is underwater (from about 2.35 ft), c >= 1 or 3 s underwater drowns
        /// it (about 3.6 ft, measured on Crawley). Checked FORD_CORRIDOR_FT either side of the line: the line's own band (its nodes, a
        /// respawn on it, a rider who keeps to it). An AI rider at 60 - 90 ft/s runs 25 - 110 ft beside it (Crawley, measured): FordLimits
        /// slows the riders there. FORD_TREE_FT: a moved line keeps that clear of a written tree's trunk (UxForest.Result.written).
        const double FORD_MAX_FT = 2.0, FORD_CORRIDOR_FT = 8.0, FORD_STEP_FT = 5.0, FORD_MAX_SHIFT_FT = 100.0, FORD_REACH_FT = 100.0, FORD_TURN_DEG = 45.0, FORD_GRADE = 0.58,
            FORD_TREE_FT = 6.0;
        static readonly double[] FORD_ACROSS = { -FORD_CORRIDOR_FT, -FORD_CORRIDOR_FT / 2, 0.0, FORD_CORRIDOR_FT / 2, FORD_CORRIDOR_FT };
        /// The depth of the kept water at (x, z) over the ground H: the deepest of the surfaces whose valid cell holds it; -inf: no water.
        static double WaterDepth(IList<UxWater.Kept> water, UxAiLimits.HfSampler H, double x, double z)
        {
            double d = double.NegativeInfinity;
            foreach (var k in water)
            {
                double fc = Math.Floor((x - k.x0) / k.cell), fr = Math.Floor((z - k.z0) / k.cell);
                if (fc < 0 || fc >= k.w || fr < 0 || fr >= k.h || !k.valid[(int)fr * k.w + (int)fc]) continue;
                d = Math.Max(d, k.plane - H[x, z]);
            }
            return d;
        }
        static double Dist2(double ax, double az, double bx, double bz) => (ax - bx) * (ax - bx) + (az - bz) * (az - bz);
        /// Each free ride section of `secs` is kept within FORD_MAX_FT of water (the kept surfaces `water` over the ground H) for
        /// FORD_CORRIDOR_FT either side: a stretch deeper than that (sampled every foot; stretches less than FORD_REACH_FT apart count as
        /// one) moves sideways, across the line at the stretch's middle, by the smallest shift (FORD_STEP_FT steps, both sides, up to
        /// FORD_MAX_SHIFT_FT; of two sides the shallower) whose moved line keeps its corridor within FORD_MAX_FT, keeps FORD_TREE_FT clear
        /// of every tree trunk in `trees` (x, z, radius), turns no more than FORD_TURN_DEG at a moved node (or than it did) and climbs no
        /// steeper than FORD_GRADE (or than it did). A node d ft along the line from the middle moves by the shift times
        /// 0.5 (1 + cos(pi d / reach)), reach = max(FORD_REACH_FT, half the stretch + 2 |shift|); a section's first two and last two nodes
        /// stay (its links meet at its ends, and their corners stay as they were). The moved nodes' and their neighbours' lengths (24) and
        /// directions (26) follow, and the section's length (13) grows by what its nodes' lengths grew. A stretch no shift clears stays,
        /// recorded (also one on a section of fewer than 5 nodes, and one past the 16th pass). `movedNodes` gets (section, node) of every
        /// moved node. Returns the record.
        static JObj FordDetours(List<UxTdfSection> secs, UxAiLimits.HfSampler H, IList<UxWater.Kept> water, IList<(double x, double z, double r)> trees,
            HashSet<(int s, int n)> movedNodes)
        {
            // the samples every foot along nodes i0..i1 of P: (along, x, z, the deepest water across the corridor there)
            List<(double at, double x, double z, double d)> Samples(List<(double x, double z)> P, int i0, int i1)
            {
                var o = new List<(double, double, double, double)>(); double acc = 0;
                for (int i = i0; i < i1; i++)
                {
                    double dx = P[i + 1].x - P[i].x, dz = P[i + 1].z - P[i].z, L = Math.Sqrt(dx * dx + dz * dz);
                    if (L < 1e-9) continue;
                    double nx = -dz / L, nz = dx / L; int m = Math.Max(1, (int)Math.Ceiling(L));
                    for (int q = i == i0 ? 0 : 1; q <= m; q++)
                    {
                        double x = P[i].x + dx * q / m, z = P[i].z + dz * q / m, d = double.NegativeInfinity;
                        foreach (double a in FORD_ACROSS) d = Math.Max(d, WaterDepth(water, H, x + nx * a, z + nz * a));
                        o.Add((acc + L * q / m, x, z, d));
                    }
                    acc += L;
                }
                return o;
            }
            double Turn(List<(double x, double z)> P, int i)
            {
                double ux = P[i].x - P[i - 1].x, uz = P[i].z - P[i - 1].z, vx = P[i + 1].x - P[i].x, vz = P[i + 1].z - P[i].z;
                double lu = Math.Sqrt(ux * ux + uz * uz), lw = Math.Sqrt(vx * vx + vz * vz);
                if (lu < 1e-9 || lw < 1e-9) return 0;
                return Math.Acos(Math.Max(-1, Math.Min(1, (ux * vx + uz * vz) / (lu * lw)))) * 180 / Math.PI;
            }
            double Grade(List<(double x, double z)> P, int i0, int i1)
            {   // the steepest rise along nodes i0..i1, over 4 ft every 2 ft
                double g = 0;
                for (int i = i0; i < i1; i++)
                {
                    double dx = P[i + 1].x - P[i].x, dz = P[i + 1].z - P[i].z, L = Math.Sqrt(dx * dx + dz * dz);
                    if (L < 4) continue;
                    double ux = dx / L, uz = dz / L;
                    for (double s = 0; s + 4 <= L; s += 2)
                        g = Math.Max(g, Math.Abs(H[P[i].x + ux * (s + 4), P[i].z + uz * (s + 4)] - H[P[i].x + ux * s, P[i].z + uz * s]) / 4);
                }
                return g;
            }
            // the trunks near a stretch (cheap filter: within the reach of the line's bounding box) and the moved line's least clearance
            double TreeClear(List<(double x, double z)> P, int i0, int i1)
            {
                double best = double.PositiveInfinity;
                if (trees == null) return best;
                double bx0 = double.PositiveInfinity, bx1 = double.NegativeInfinity, bz0 = double.PositiveInfinity, bz1 = double.NegativeInfinity;
                for (int i = i0; i <= i1; i++) { bx0 = Math.Min(bx0, P[i].x); bx1 = Math.Max(bx1, P[i].x); bz0 = Math.Min(bz0, P[i].z); bz1 = Math.Max(bz1, P[i].z); }
                foreach (var t in trees)
                {
                    if (t.x < bx0 - 50 || t.x > bx1 + 50 || t.z < bz0 - 50 || t.z > bz1 + 50) continue;
                    for (int i = i0; i < i1; i++)
                    {
                        double dx = P[i + 1].x - P[i].x, dz = P[i + 1].z - P[i].z, L2 = dx * dx + dz * dz;
                        double s = L2 > 0 ? Math.Max(0, Math.Min(1, ((t.x - P[i].x) * dx + (t.z - P[i].z) * dz) / L2)) : 0;
                        best = Math.Min(best, Math.Sqrt(Dist2(P[i].x + s * dx, P[i].z + s * dz, t.x, t.z)) - t.r);
                    }
                }
                return best;
            }
            double Length(List<List<UxTdfItem>> ns) { double l = 0; foreach (var n in ns) { var f = UxTdf07.First(n, 24); if (f != null && f.Length >= 4) l += UxBin.F32BE(f, 0); } return l; }
            var moved = new List<object>(); var left = new List<object>();
            for (int si = 0; si < secs.Count; si++)
            {
                var ns = secs[si].nodes; int nn = ns.Count;
                if (nn < 2) continue;
                var P = new List<(double x, double z)>(); foreach (var nd in ns) { var c = C(nd); P.Add((c[0], c[2])); }
                if (nn < 5)
                {   // too short to move: its deep stretches are only recorded
                    double dd = double.NegativeInfinity, wx = 0, wz = 0;
                    foreach (var smp in Samples(P, 0, nn - 1)) if (smp.d > dd) { dd = smp.d; wx = smp.x; wz = smp.z; }
                    if (dd > FORD_MAX_FT) left.Add(new List<object> { (long)si, Math.Round(wx, 1), Math.Round(wz, 1), Math.Round(dd, 2), "a section of " + nn + " nodes" });
                    continue;
                }
                double len0 = Length(ns); bool sectionMoved = false;
                var handled = new List<(double a, double b)>();
                for (int pass = 0; ; pass++)
                {
                    // the first stretch deeper than FORD_MAX_FT not handled yet
                    var S = Samples(P, 0, nn - 1);
                    double a = -1, b = -1, deep = 0, ax = 0, az = 0;
                    foreach (var smp in S)
                    {
                        if (!(smp.d > FORD_MAX_FT)) continue;
                        bool done = false; foreach (var hd in handled) if (smp.at >= hd.a && smp.at <= hd.b) done = true;
                        if (done) continue;
                        if (a < 0) { a = b = smp.at; deep = smp.d; ax = smp.x; az = smp.z; }
                        else if (smp.at - b <= FORD_REACH_FT) { b = smp.at; deep = Math.Max(deep, smp.d); }
                        else break;
                    }
                    if (a < 0) break;
                    if (pass >= 16) { left.Add(new List<object> { (long)si, Math.Round(ax, 1), Math.Round(az, 1), Math.Round(deep, 2), "past the 16th pass" }); break; }
                    double mid = (a + b) / 2;
                    var dist = new double[nn];
                    for (int i = 1; i < nn; i++) dist[i] = dist[i - 1] + Math.Sqrt(Dist2(P[i].x, P[i].z, P[i - 1].x, P[i - 1].z));
                    int seg = 0; while (seg + 2 < nn && dist[seg + 1] < mid) seg++;
                    double tx = P[seg + 1].x - P[seg].x, tz = P[seg + 1].z - P[seg].z, tl = Math.Sqrt(tx * tx + tz * tz);
                    double f = tl > 1e-9 ? (mid - dist[seg]) / tl : 0, mx = P[seg].x + tx * f, mz = P[seg].z + tz * f;
                    double sx = tl > 1e-9 ? -tz / tl : 0, sz = tl > 1e-9 ? tx / tl : 0;
                    // the segments that hold the stretch: always in a candidate's depth window (a section's end segments never move)
                    int sa = 0; while (sa + 2 < nn && dist[sa + 1] < a) sa++;
                    int sb = sa; while (sb + 2 < nn && dist[sb + 1] < b) sb++;
                    List<(double x, double z)> best = null; double bestShift = 0, bestReach = 0, bestDeep = 0, bestTree = 0; int bi0 = 0, bi1 = 0;
                    for (double mag = FORD_STEP_FT; mag <= FORD_MAX_SHIFT_FT + 1e-9 && best == null; mag += FORD_STEP_FT)
                        foreach (double s in new[] { mag, -mag })
                        {
                            double reach = Math.Max(FORD_REACH_FT, (b - a) / 2 + 2 * mag);
                            var Q = new List<(double x, double z)>(P); int i0 = -1, i1 = -1;
                            for (int i = 2; i + 2 < nn; i++)
                            {
                                double d = Math.Abs(dist[i] - mid); if (d >= reach) continue;
                                double w = 0.5 * (1 + Math.Cos(Math.PI * d / reach));
                                Q[i] = (P[i].x + sx * s * w, P[i].z + sz * s * w);
                                if (i0 < 0) i0 = i;
                                i1 = i;
                            }
                            if (i0 < 0) continue;
                            int e0 = Math.Max(0, i0 - 1), e1 = Math.Min(nn - 1, i1 + 1);
                            double dd = double.NegativeInfinity; foreach (var smp in Samples(Q, Math.Min(e0, sa), Math.Max(e1, sb + 1))) dd = Math.Max(dd, smp.d);
                            if (dd > FORD_MAX_FT) continue;
                            double tc = TreeClear(Q, e0, e1);
                            if (tc < FORD_TREE_FT) continue;
                            bool ok = true;
                            for (int i = Math.Max(1, i0 - 1); i <= Math.Min(nn - 2, i1 + 1) && ok; i++) if (Turn(Q, i) > Math.Max(FORD_TURN_DEG, Turn(P, i)) + 1e-9) ok = false;
                            if (!ok || Grade(Q, e0, e1) > Math.Max(FORD_GRADE, Grade(P, e0, e1)) + 1e-9) continue;
                            if (best == null || dd < bestDeep) { best = Q; bestShift = s; bestReach = reach; bestDeep = dd; bestTree = tc; bi0 = i0; bi1 = i1; }
                        }
                    if (best == null)
                    {
                        handled.Add((a, b));
                        left.Add(new List<object> { (long)si, Math.Round(mx, 1), Math.Round(mz, 1), Math.Round(deep, 2), "no shift clears it" });
                        continue;
                    }
                    for (int i = bi0; i <= bi1; i++)
                    {
                        double ox = best[i].x - P[i].x, oz = best[i].z - P[i].z;
                        for (int q = 0; q < ns[i].Count; q++)
                        {
                            var it = ns[i][q];
                            if (it.id != 21 && it.id != 22 && it.id != 23 && it.id != 44 && it.id != 45) continue;
                            var v = UxTdf07.Vec3(it.raw);
                            ns[i][q] = new UxTdfItem(it.id, it.size, V3(v[0] + ox, v[1], v[2] + oz));
                        }
                        movedNodes?.Add((si, i));
                    }
                    for (int j = Math.Max(bi0 - 1, 0); j <= bi1 && j + 1 < nn; j++)
                    {
                        var p = C(ns[j]); var q2 = C(ns[j + 1]);
                        double dx = q2[0] - p[0], dz = q2[2] - p[2], l = Math.Sqrt(dx * dx + dz * dz);
                        Put(ns[j], 24, Fw(l));
                        if (l > 1e-6) Put(ns[j], 26, V3(dx / l, 0, dz / l));
                    }
                    sectionMoved = true;
                    moved.Add(new List<object> { (long)si, (long)bi0, (long)bi1, Math.Round(mx, 1), Math.Round(mz, 1), Math.Round(deep, 2), bestShift, Math.Round(bestReach, 1),
                        double.IsNegativeInfinity(bestDeep) ? null : (object)Math.Round(bestDeep, 2), double.IsPositiveInfinity(bestTree) ? null : (object)Math.Round(bestTree, 1) });
                    P = new List<(double x, double z)>(); foreach (var nd in ns) { var c = C(nd); P.Add((c[0], c[2])); }
                }
                if (sectionMoved)
                {   // the section's length (13: the roaming's walk budget over the node lengths 24) grows by what the lengths grew
                    var fs = secs[si].fields;
                    for (int i = 0; i < fs.Count; i++)
                        if (fs[i].id == 13 && fs[i].raw.Length >= 4) { fs[i] = new UxTdfItem(13, fs[i].size, Fw(UxBin.F32BE(fs[i].raw, 0) + (Length(ns) - len0))); break; }
                }
            }
            return new JObj().Set("max_ft", FORD_MAX_FT).Set("corridor_ft", FORD_CORRIDOR_FT).Set("tree_ft", FORD_TREE_FT).Set("trees", (long)(trees?.Count ?? 0))
                .Set("moved", moved).Set("moved_fields", "section, first node, last node, x, z, depth before, shift (ft, + = left of the line), reach, depth after, least trunk clearance")
                .Set("left", left).Set("left_fields", "section, x, z, depth, why");
        }

        /// FORD_SPREAD_FT: how far beside its line a roaming rider runs at speed (Crawley: 25 - 110 ft at 60 - 90 ft/s); FORD_DANGER_FT:
        /// kept water deeper than that within the spread is recorded as a place a rider may end up in (under the 3.6 ft that drowns a bike);
        /// FORD_SPEED_FT_S: the limit written on the nodes a ford detour moved (grid 29, every cell, only lowering) and on the line's
        /// FORD_APPROACH_FT before them (UxAiLimits' braking window). Measured on Crawley: it keeps the riders on ford A's moved line (no
        /// node skipped; no drowning in 18 crossings over four 6-minute runs; a fast rider had cut the bump through the pool before). The
        /// same limit at the narrow necks of fords B and C did not help (8 of 12 crossings drowned with it, 7 of 19 without), so deep water
        /// beside the line elsewhere is only recorded. FORD_JOIN_FT: the reach from a section's unlinked end to the sections a rider joins
        /// from it (the roaming's pick radius, 0052f0e0).
        const double FORD_SPREAD_FT = 30.0, FORD_SPREAD_STEP_FT = 5.0, FORD_DANGER_FT = 3.0, FORD_SPEED_FT_S = 50.0, FORD_APPROACH_FT = 160.0, FORD_JOIN_FT = 200.0;
        /// The free ride sections slowed where a ford detour moved them (FordWorlds, after FordDetours): every moved node and every node up
        /// to FORD_APPROACH_FT before it on its section get FORD_SPEED_FT_S in every cell of grid 29 (only lowering: a lower limit stays),
        /// so a fast rider takes the moved nodes in turn instead of cutting the bump through the water it avoids. Recorded, not limited:
        /// where a section's line within the spread (FORD_SPREAD_FT either side, every FORD_SPREAD_STEP_FT, sampled every 2 ft) meets kept
        /// water deeper than FORD_DANGER_FT (places), and where the straight way from a section's unlinked end to node 0 or 1 of a section
        /// starting within FORD_JOIN_FT does (joins): the places an AI rider may still end up in the water. Returns the record.
        static JObj FordLimits(List<UxTdfSection> secs, UxAiLimits.HfSampler H, IList<UxWater.Kept> water, HashSet<(int s, int n)> movedNodes)
        {
            // the deepest kept water within the spread of the straight way a -> b (sampled every 2 ft), and where
            (double d, double x, double z) Way(double ax, double az, double bx, double bz)
            {
                double dx = bx - ax, dz = bz - az, L = Math.Sqrt(dx * dx + dz * dz);
                var best = (double.NegativeInfinity, ax, az);
                if (L < 1e-9) return best;
                double nx = -dz / L, nz = dx / L; int m = Math.Max(1, (int)Math.Ceiling(L / 2.0));
                for (int q = 0; q <= m; q++)
                {
                    double x = ax + dx * q / m, z = az + dz * q / m;
                    for (double o = -FORD_SPREAD_FT; o <= FORD_SPREAD_FT + 1e-9; o += FORD_SPREAD_STEP_FT)
                    {
                        double d = WaterDepth(water, H, x + nx * o, z + nz * o);
                        if (d > best.Item1) best = (d, x + nx * o, z + nz * o);
                    }
                }
                return best;
            }
            var danger = new HashSet<(int s, int n)>(); var places = new List<object>(); var joins = new List<object>();
            for (int si = 0; si < secs.Count; si++)
            {
                var ns = secs[si].nodes; bool inStretch = false;
                for (int k = 0; k + 1 < ns.Count; k++)
                {
                    var a = C(ns[k]); var b = C(ns[k + 1]);
                    var w = Way(a[0], a[2], b[0], b[2]);
                    if (w.d > FORD_DANGER_FT)
                    {
                        if (!inStretch) places.Add(new List<object> { (long)si, (long)k, Math.Round(w.x, 1), Math.Round(w.z, 1), Math.Round(w.d, 2) });
                        else
                        {   // the run's deepest point
                            var pl = (List<object>)places[places.Count - 1];
                            if (Math.Round(w.d, 2) > (double)pl[4]) { pl[2] = Math.Round(w.x, 1); pl[3] = Math.Round(w.z, 1); pl[4] = Math.Round(w.d, 2); }
                        }
                        inStretch = true;
                    }
                    else inStretch = false;
                }
            }
            if (movedNodes != null) foreach (var mn in movedNodes) danger.Add(mn);
            for (int si = 0; si < secs.Count; si++)
            {
                var ns = secs[si].nodes;
                if (ns.Count == 0 || UxTdf07.Links(secs[si], 14).Count > 0) continue;
                var e = C(ns[ns.Count - 1]);
                for (int ti = 0; ti < secs.Count; ti++)
                {
                    if (ti == si || secs[ti].nodes.Count == 0) continue;
                    var t0 = C(secs[ti].nodes[0]);
                    if (Dist2(e[0], e[2], t0[0], t0[2]) > FORD_JOIN_FT * FORD_JOIN_FT) continue;
                    for (int k = 0; k < Math.Min(2, secs[ti].nodes.Count); k++)
                    {
                        var t = C(secs[ti].nodes[k]);
                        var w = Way(e[0], e[2], t[0], t[2]);
                        if (!(w.d > FORD_DANGER_FT)) continue;
                        joins.Add(new List<object> { (long)si, (long)ti, (long)k, Math.Round(w.x, 1), Math.Round(w.z, 1), Math.Round(w.d, 2) });
                    }
                }
            }
            // the approach: every node up to FORD_APPROACH_FT before a danger point on its section
            var limit = new HashSet<(int s, int n)>(danger);
            foreach (var (s, n) in danger)
            {
                var ns = secs[s].nodes; double back = 0;
                for (int k = n - 1; k >= 0; k--)
                {
                    var p = C(ns[k]); var q = C(ns[k + 1]);
                    back += Math.Sqrt(Dist2(p[0], p[2], q[0], q[2]));
                    if (back > FORD_APPROACH_FT) break;
                    limit.Add((s, k));
                }
            }
            long lowered = 0; var bySection = new SortedDictionary<int, List<int>>();
            foreach (var (s, n) in limit)
            {
                var node = secs[s].nodes[n];
                for (int k = 0; k < node.Count; k++)
                {
                    if (node[k].id != 29) continue;
                    var raw = (byte[])node[k].raw.Clone();
                    int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                    for (int q = 0; q < m; q++) { double x = UxBin.F32BE(raw, 8 + 4 * q); UxBin.PutF32(raw, 8 + 4 * q, (float)(x >= 0 ? Math.Min(FORD_SPEED_FT_S, x) : FORD_SPEED_FT_S), true); }
                    node[k] = new UxTdfItem(29, node[k].size, raw);
                    lowered++;
                }
                if (!bySection.TryGetValue(s, out var l)) bySection[s] = l = new List<int>();
                l.Add(n);
            }
            var ranges = new List<object>();
            foreach (var kv in bySection)
            {
                kv.Value.Sort();
                int r0 = kv.Value[0], r1 = r0;
                for (int i = 1; i <= kv.Value.Count; i++)
                {
                    if (i < kv.Value.Count && kv.Value[i] == r1 + 1) { r1 = kv.Value[i]; continue; }
                    ranges.Add(new List<object> { (long)kv.Key, (long)r0, (long)r1 });
                    if (i < kv.Value.Count) { r0 = r1 = kv.Value[i]; }
                }
            }
            return new JObj().Set("speed_ft_s", FORD_SPEED_FT_S).Set("spread_ft", FORD_SPREAD_FT).Set("danger_ft", FORD_DANGER_FT).Set("approach_ft", FORD_APPROACH_FT)
                .Set("nodes_limited", lowered).Set("ranges", ranges).Set("ranges_fields", "section, first node, last node")
                .Set("places", places).Set("places_fields", "section, node, x, z, depth within the spread (recorded only)")
                .Set("joins", joins).Set("joins_fields", "section, joined section, its node, x, z, depth within the spread (recorded only)");
        }

        // ------------------------------------------------------------------------------------------------ section ends at the area
        /// The free ride sections cut short where they pass their event's area and run on past it (issue #67), per world (opt-in, after that
        /// world's own runs): the section (Untamed's own numbering of AI/<World>-fr.tdf07) and how many of its last nodes are left out. A
        /// Freestyle area has no course line: a rider bound for it follows the line to its end and, past the end, steers for the area's
        /// centre (the journey's end, core 00530740), where within 100 ft he has arrived (an imported world has none of the activities: he
        /// picks another area and rides on, rx_ms_roam_wander). Clearwater's section 14 passes 80 ft from the Freestyle area's centre
        /// (-284, 140, 2095) at node 95 and ends at node 96 (-189.6, 1926.5), 193 ft past it among the freestyle event's parked cars (6.5 ft
        /// from MediumCar_LightBlue 5068371): a rider at its end rode back through the cars and the banner fence toward the centre and
        /// wrecked at them, over and over, and the stuck watchdog, which puts a rider on the nearest node of a section that leads to his area
        /// and then RC_SKIP (4) nodes on, at most to the section's end (core roam_course.c rx_rc_watchdog), put him back on node 96 (7 of the
        /// baseline's 23 watchdog resets in five 3-minute runs, 9 - 13 riders). Without node 96 the section ends at node 95, inside the 100 ft:
        /// in the same five runs resets onto the end 7 -> 4, three of them off to another area within a second, the fourth in the run's
        /// last frame (slow seconds near the parking in the next minute 52 -> 0, resets from the parking again within a minute 3 -> 0). Not
        /// a whole cure: node 95 still points at the old node 96, and in five other runs one rider put on node 95 rode on along it into the
        /// parking and was put back on it four more times.
        /// Lakewood's section 10 (issue #64), a National-bound spur from the junction by the river at (871, -332) up onto the east plateau,
        /// ends with a climb of 89 ft over 100 ft (up to 54 degrees) to a free ride collectible on a 451 ft peak (nodes 29 - 33, (978, -1501)
        /// to (924, -1513)). Riders who start on the plateau bound for the National join it at nodes 25 - 27, crawled on that face for the rest
        /// of the run, and the watchdog put them back on node 33 every 15 s (59 of the baseline's 78 watchdog resets in three 3-minute runs,
        /// 10 - 12 riders). Without nodes 29 - 33 the section ends at the foot of the climb (node 28, (1022, -1491)): the same runs give 9
        /// watchdog resets onto section 10 and 286 rider-seconds around the peak against 1,001. Not a whole cure: past the end the peak still
        /// stands between a rider and the National; some cross it, one crawled 92 s at its foot, and the stuck recovery backed a rider put
        /// back on node 28 east of it in state 0 (five 3.5 - 5.3 s stuck stretches at the foot in one of the three runs, none in the base
        /// runs, whose riders crawled on the face instead). The stuck watchdog's no-line branch puts a lineless rider bound for the National
        /// on the nearest National-bound node, now node 28 (core roam_course.c rx_rc_watchdog -> rc_nearest_line_node).
        public static readonly Dictionary<string, (int s, int drop)[]> FreeRideTrims = UxCommon.WithFrRutVariantsOf(new Dictionary<string, (int s, int drop)[]>
        {
            ["clearwater-fr"] = new[] { (14, 1) },
            ["lakewood-fr"] = new[] { (10, 5) },
        });
        /// FreeRideTrims' sections written into `secs` (the free ride sections): the last `drop` nodes left out, the new last node's length
        /// (24) 0 as an open line's last node has it, the section's length (13) less the lengths taken away. A listed section the line does not
        /// have, or a cut that would leave fewer than two nodes, stops the build. `removed`: the nodes left out. Returns the record.
        static JObj TrimSections(List<UxTdfSection> secs, (int s, int drop)[] list, out long removed)
        {
            removed = 0; var cut = new List<object>();
            foreach (var (s, drop) in list)
            {
                if (s < 0 || s >= secs.Count || drop < 1 || secs[s].nodes.Count - drop < 2)
                    throw new UxException("UxFrLines: free ride trim " + s + " (" + drop + " nodes) is not in the free ride line (" + secs.Count + " sections)");
                var ns = secs[s].nodes;
                var gone = C(ns[ns.Count - 1]);
                double less = 0;
                for (int k = ns.Count - drop - 1; k < ns.Count - 1; k++) { var a = C(ns[k]); var b = C(ns[k + 1]); less += Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[2] - b[2]) * (a[2] - b[2])); }
                ns.RemoveRange(ns.Count - drop, drop);
                Put(ns[ns.Count - 1], 24, Fw(0));
                var f = secs[s].fields;
                for (int i = 0; i < f.Count; i++)
                    if (f[i].id == 13) f[i] = new UxTdfItem(13, f[i].size, Fw(Math.Max(0, UxBin.F32BE(f[i].raw, 0) - less)));
                var end = C(ns[ns.Count - 1]);
                removed += drop;
                cut.Add(new List<object> { (long)s, (long)drop, Math.Round(gone[0], 1), Math.Round(gone[2], 1), Math.Round(end[0], 1), Math.Round(end[2], 1), Math.Round(less, 1) });
            }
            return new JObj().Set("nodes_removed", removed).Set("sections", cut).Set("sections_fields", "section, nodes left out, old end x, z, new end x, z, ft taken off");
        }

        // ------------------------------------------------------------------------------------------------ junctions above water
        /// The free ride junctions where a roaming rider runs on into deep water, slowed (issue #60): per world (opt-in, after that world's
        /// own runs) the free ride nodes (section, first node, last node; Untamed's own numbering of AI/<World>-fr.tdf07, which no rule
        /// renumbers) that get JUNCTION_FT_S in every cell of grid 29 (only lowering: a lower limit stays; FordLimits' write).
        /// Why there: at a free ride section's end the roaming follows a next link only when the section chooser takes it (a cell with 0x2
        /// is taken half the time, core 0050a360), and most of Untamed's free ride sections have none; otherwise it picks a new target
        /// (0052fca0) and for the next 6 s (the settle interval, BehaviorRoamWorld +0x68) steers with the share t / 6 of its demand
        /// (rw_steer_toward), so a rider at 90 - 100 ft/s runs on nearly straight for 150 - 300 ft. The limits brake him before the end and
        /// through the joined section's first nodes: the steering (rx_free_ride_steer, 0050c500) reads the limit of its target's previous
        /// node (over it: half throttle, and a brake by the rider's distance from the segment over its length), and only a section's first
        /// node its own cell (over it on the ground: throttle 0 and full brake); so a range acts from its second node, and a range's last
        /// node that ends its section is never read (7/8, 8/34, 31/18, 6/20 here: kept, they do no harm). The free ride sections carry Untamed's own limits only in vehicle cells no Reflex bike reads (3 of Greenfield's 608 free ride nodes
        /// have one in cell 0, the MX bike's), so bike riders reach every junction at full speed.
        /// Greenfield (round-2 base, 18 six-minute runs of 7 - 11 AI riders, AI 95 / 90 / 110): riders off section 7's end ran past section 8's
        /// first nodes into the river west of its bend (4 of 16 who reached the end), off section 8's end into the river north of section
        /// 11 (6 of 55), off section 31's end past section 22's hairpin into the lake (6 of 16), and 2 riders of the national route's 6 -> 3
        /// (a link taken half the time) ran off the highway bridge's head at 80 - 90 ft/s (9 drownings); with these limits 0 of 16, 61, 15
        /// and 59. Fords are left out: a slower rider wades longer (Greenfield's join 24 -> 13 at 40 ft/s: 4 - 10 s in its 2.2 ft water,
        /// against 1 - 6 s without), and a 40 ft/s limit on section 11's end and 24's tail traded the join's drownings for new ones. Making
        /// 6 -> 3 always taken (0x20 in section 3's vehicle cells) was tried and left out: a rider picking a new target 190 ft north of the
        /// bridge head then took section 3 and ran onto the deck from the side.
        /// Sutherlin Valley (issue #61; not junctions, the same remedy): section 3 runs along the river's east bank at nodes 6 - 14 with no bike
        /// limit before Untamed's own 88 -> 44 ft/s from node 12, and riders at 100 ft/s slid 30 - 40 ft off it into the river; section 22's
        /// plateau above the river by the wooden bridge (nodes 26 - 31) threw riders at 70 - 85 ft/s down its edge. With these two ranges, over
        /// three 6-minute runs of 9 - 11 AI riders: drownings 25 -> 19, on section 3's bank 11 -> 4, by the bridge 6 -> 4.
        /// Split Oak (issue #65; not junctions, the same remedy): section 0 runs along a ledge at y 337 - 340 whose west side falls 60 - 80
        /// ft within 100 ft (nodes 60 - 66 and 77 - 82). In the bike riders' cell Untamed's own limits hold 51.3 ft/s on nodes 53 - 56 and
        /// 44 on 60 - 66 and 78 - 79 but none on 57 - 59 and 68 - 76, and riders at 70 - 90 ft/s ran wide off the two bends (nodes 57 - 67
        /// at x 1556 - 1637, z -234 .. 75, and 74 - 84 at x 1712 - 1768, z 158 - 369) and down the slope, where they wrecked or rode on with
        /// no target. With these two ranges, in five 3-minute runs of 8 - 11 AI riders (identical to the runs without them until the first
        /// rider is given node 58): riders more than 40 ft west of the line 22 of 26 -> 14 of 25 passes at the first bend and 15 of 17 -> 3
        /// of 22 at the second, passes that lost the section there 15 -> 5 and 14 -> 3, wreck resets on the ledge 7 -> 4; over fifteen runs
        /// at AI 90 / 95 / 110, wrecks on the ledge 17 -> 12 and rider-seconds with no target there 95 -> 32.
        /// Pine Lakes (issue #66; not a junction, the same remedy): section 0, the supermoto access road, climbs out of a hairpin (nodes
        /// 26 - 31) along a ledge whose south side falls 80 - 200 ft (nodes 33 - 44 at x 2,005 - 2,380: a 20 ft drop begins 44 - 65 ft south
        /// of the line) and bends left over its crest (nodes 44 - 54). It carries no bike limit, and riders came along it at 55 - 70 ft/s and
        /// ran wide off the ledge (the audit's 120 ft cliff at (2256, 1369, -725)). Passes of nodes 22 - 54 that fell, in five 3-minute runs
        /// of 9 - 13 riders on the line with the gantry and car park fixes: 14 of 24, with these limits 0 of 17 (the same runs at 10 - 12
        /// riders continued to 6 minutes: 6 of 14 and 1 of 23; three runs at AI skill 85: 3 of 6 and 1 of 6). The riders it keeps on the
        /// ledge reach the road's top, where the national's guardrails stand in Base's barricade gate: resets from there 7 -> 16 in the five
        /// runs, AI resets in all 257 -> 248. Section 3, the same road downhill, stays as it is: every pass of its nodes 30 - 55 fell in every
        /// set of runs, most of them the rider of free ride start 6 (2413, -666), who starts on the ledge 45 ft south of it and falls in his
        /// first 15 s; a limit on its nodes 36 - 52 did not change that (7 of 7 passes fell in three 3-minute runs with it, 4 of 4 without),
        /// and in 6-minute runs other riders fall from it too (5 falls in nine runs), not measured with a limit.
        public static readonly Dictionary<string, (int s, int a, int b)[]> JunctionNodes = UxCommon.WithFrRutVariantsOf(new Dictionary<string, (int s, int a, int b)[]>
        {
            ["greenfield-fr"] = new[] { (7, 4, 8), (8, 0, 8), (8, 27, 34), (11, 0, 1), (31, 12, 18), (22, 0, 7), (23, 0, 1), (6, 17, 20), (3, 0, 4) },
            ["sutherlin-fr"] = new[] { (3, 6, 14), (22, 26, 31) },
            ["splitoak-fr"] = new[] { (0, 57, 67), (0, 74, 84) },
            ["pinelakes-fr"] = new[] { (0, 22, 54) },
        });
        const double JUNCTION_FT_S = 40.0;
        /// JunctionNodes' limits written into `secs` (the free ride sections); a listed node the line does not have stops the build.
        /// Returns the record.
        static JObj JunctionLimits(List<UxTdfSection> secs, (int s, int a, int b)[] list)
        {
            long lowered = 0; var ranges = new List<object>(); var at = new List<object>();
            foreach (var (s, a, b) in list)
            {
                if (s < 0 || s >= secs.Count || a < 0 || b < a || b >= secs[s].nodes.Count)
                    throw new UxException("UxFrLines: junction limit nodes " + s + "/" + a + "-" + b + " are not in the free ride line (" + secs.Count + " sections)");
                for (int n = a; n <= b; n++)
                {
                    var node = secs[s].nodes[n];
                    for (int k = 0; k < node.Count; k++)
                    {
                        if (node[k].id != 29) continue;
                        var raw = (byte[])node[k].raw.Clone();
                        int m = checked((int)(UxBin.U32BE(raw, 0) * UxBin.U32BE(raw, 4)));
                        for (int q = 0; q < m; q++) { double x = UxBin.F32BE(raw, 8 + 4 * q); UxBin.PutF32(raw, 8 + 4 * q, (float)(x >= 0 ? Math.Min(JUNCTION_FT_S, x) : JUNCTION_FT_S), true); }
                        node[k] = new UxTdfItem(29, node[k].size, raw);
                        lowered++;
                    }
                }
                var c0 = C(secs[s].nodes[a]); var c1 = C(secs[s].nodes[b]);
                ranges.Add(new List<object> { (long)s, (long)a, (long)b });
                at.Add(new List<object> { Math.Round(c0[0], 1), Math.Round(c0[2], 1), Math.Round(c1[0], 1), Math.Round(c1[2], 1) });
            }
            return new JObj().Set("speed_ft_s", JUNCTION_FT_S).Set("nodes_limited", lowered).Set("ranges", ranges).Set("ranges_fields", "section, first node, last node")
                .Set("ranges_at", at).Set("ranges_at_fields", "first node x, z, last node x, z");
        }

        // ------------------------------------------------------------------------------------------------ the entry point
        /// The free ride line `roam` (UxFrLife.RoamTdf's Reflex tdf) with the course sections of every event line the disc holds. hf / hfN /
        /// hfRes: the importer's ground grid (terrain/hf.npy). rec: one record per line (added, or skipped and why). water: the world's
        /// kept water surfaces (UxWater.KeptSurfaces) and trees: the written trees (UxForest.Result.written), read only on a FordWorlds row; null: none.
        public static byte[] AddCourses(UxDiscLevel disc, UxLevelRow lv, byte[] roam, double[] hf, int hfN, double hfRes, JObj levelDoc, out JObj rec, CancellationToken cancel = default,
            IList<UxWater.Kept> water = null, IList<(double x, double z, double r)> trees = null)
        {
            var lines = new List<object>();
            rec = new JObj().Set("schema", "ux_frlines/1").Set("lines", lines);
            var sp = UxTdf07.Split(roam);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            if (secs.Count == 0) { rec.Set("skipped", "the free ride line has no section"); return roam; }
            var H = new UxAiLimits.HfSampler(hf, hfN, hfRes);
            List<(long, double, double)> gates = null;
            // the free ride sections a rider may join wherever he starts (issue #59 finding 6; recorded only where a cell changed)
            var joins = PlainForkRules(secs);
            if (UxJson.Int(joins.Get("cells")) > 0) rec.Set("free_ride_line_joins", joins);
            // the free ride sections that run on past their event's area, cut short (FreeRideTrims' worlds only, issue #67)
            long trimmed = 0;
            if (FreeRideTrims.TryGetValue(lv.shortName, out var trims)) rec.Set("free_ride_line_trims", TrimSections(secs, trims, out trimmed));
            // the free ride sections round the event dressing (levelDoc: level.json; null: not done)
            if (levelDoc != null) rec.Set("free_ride_line_clear", ClearDressing(secs, disc, lv, levelDoc, cancel, Array.IndexOf(ClearBothSidesWorlds, lv.shortName) >= 0,
                Array.IndexOf(ClearBestEffortWorlds, lv.shortName) >= 0, Array.IndexOf(ClearCanopyWorlds, lv.shortName) >= 0));
            // the free ride nodes put on a ford's shallows (NodeMoves' worlds only, issue #67)
            if (NodeMoves.TryGetValue(lv.shortName, out var nodeMoves)) rec.Set("free_ride_line_node_moves", MoveNodes(secs, nodeMoves));
            // the free ride sections off deep water (FordWorlds only)
            if (water != null && water.Count > 0 && Fords(lv))
            {
                var movedNodes = new HashSet<(int s, int n)>();
                rec.Set("free_ride_line_fords", FordDetours(secs, H, water, trees, movedNodes));
                rec.Set("free_ride_line_ford_limits", FordLimits(secs, H, water, movedNodes));      // and slowed beside it
            }
            // the free ride junctions above deep water, slowed (JunctionNodes' worlds only, issue #60)
            if (JunctionNodes.TryGetValue(lv.shortName, out var junctions)) rec.Set("free_ride_line_junction_limits", JunctionLimits(secs, junctions));
            // the free ride nodes standing in deep water are no respawn points (WetNodes' worlds only, issue #66)
            if (WetNodes.TryGetValue(lv.shortName, out var wetNodes)) rec.Set("free_ride_wet_no_respawn", WetNoRespawn(secs, wetNodes));
            // the free ride sections' nodes on steep ground are no respawn points (FreeRideSteepWorlds only)
            if (Array.IndexOf(FreeRideSteepWorlds, lv.shortName) >= 0)
            {
                long steepFr = 0, steepEnds = 0;
                foreach (var frSec in secs) { steepFr += SteepNoRespawn(frSec.nodes, H, UxTdf07.Links(frSec, 14).Count == 0, out long kept); steepEnds += kept; }
                rec.Set("free_ride_steep_no_respawn_nodes", steepFr).Set("free_ride_steep_kept_at_section_ends", steepEnds);
            }
            var added = new List<UxTdfSection>(); long addedNodes = 0, links = 0;
            foreach (var ev in Events)
            {
                cancel.ThrowIfCancellationRequested();
                string file = lv.disc + "-" + ev.mode + ".tdf07";
                if (!HasFile(disc, file)) continue;
                var r = new JObj().Set("file", "AI/" + file).Set("activity", ev.activity).Set("bit", "0x" + ev.bit.ToString("x"));
                lines.Add(r);
                try
                {
                    byte[] conv = UxTdf07.Convert(UxNational.ShiftTdf(disc.ReadTdf(file, cancel), lv), out JObj _, true, true, "off");
                    var lsp = UxTdf07.Split(conv);
                    UxTdf07.Structure(lsp.items, out var lglob, out var lsecs);
                    Course c; RideSurface ride = null;
                    if (ev.mode == "wp")
                    {
                        // RouteFixWorlds (issue #60): the route without its spikes and round the event dressing, its rims judged on the ride surface
                        bool fix = RouteFix(lv), plan = fix && levelDoc != null;
                        gates = gates ?? Gates(disc, lv, cancel);
                        c = Route(ev.mode, ev.activity, ev.bit, lsecs, gates, fix, plan ? new DressPlan(disc, lv, levelDoc, cancel) : null,
                            lv != null && RouteVias.TryGetValue(lv.shortName, out var rv) ? rv : null);
                        ride = plan ? new RideSurface(disc, lv, levelDoc, cancel) : null;
                        c.rec.Set("off_the_rims", new JObj().Set("chute", ClearDrops(c.chute, false, H, ride)).Set("lap", ClearDrops(c.lap, true, H, ride)));
                        if (levelDoc != null)
                        {   // the route's straight runs between the line's pieces, round the event dressing too
                            var wrap = new List<UxTdfSection>();
                            foreach (var ns in new[] { c.chute, c.lap }) { var ws = new UxTdfSection(); ws.nodes.AddRange(ns); wrap.Add(ws); }
                            c.rec.Set("clear", ClearDressing(wrap, disc, lv, levelDoc, cancel));
                            c.chute = wrap[0].nodes; c.lap = wrap[1].nodes;
                        }
                    }
                    else c = Lap(ev.mode, ev.activity, ev.bit, lglob, lsecs);
                    byte[] veh = null; string vehFrom = "the line's own";
                    for (int k = 0; k < secs.Count && veh == null; k++) if ((UxTdf07.SectionKind(secs[k]) & ev.bit) != 0) { veh = UxTdf07.First(secs[k].fields, 19); vehFrom = "free ride section " + k; }
                    var spd = Speeds(c, sp.hdr, sp.path, secs[0], H);
                    if (ev.mode == "wp") spd.Set("route_corners", RouteCorners(c));
                    if (ride != null) spd.Set("deck_limits", DeckLimits(c, H, ride));      // RouteFixWorlds
                    if (ride != null && RouteLeadIns.TryGetValue(lv.shortName, out var leads)) spd.Set("lead_ins", LeadIns(c, leads));   // and listed, issue #60
                    long steep = SteepNoRespawn(c.chute, H) + SteepNoRespawn(c.lap, H);
                    double chuteLen = c.chute.Count > 0 ? Lengths(c.chute, false) : 0, lapLen = Lengths(c.lap, false);
                    int at = secs.Count + added.Count;
                    if (c.chute.Count > 0)
                    {
                        added.Add(Section(secs[0], ev.bit | COURSE, chuteLen, veh, at + 1, -1, c.chute));
                        added.Add(Section(secs[0], ev.bit | COURSE | (c.closed ? LOOP : 0), lapLen, veh, -1, at, c.lap));
                        links++;
                    }
                    else added.Add(Section(secs[0], ev.bit | COURSE | (c.closed ? LOOP : 0), lapLen, veh, -1, -1, c.lap));
                    addedNodes += c.chute.Count + c.lap.Count;
                    var sl = new List<object>(); if (c.chute.Count > 0) sl.Add((long)at); sl.Add((long)(at + (c.chute.Count > 0 ? 1 : 0)));
                    r.Set("added", true).Set("sections", sl).Set("chute_nodes", (long)c.chute.Count).Set("chute_ft", Math.Round(chuteLen, 1)).Set("lap_nodes", (long)c.lap.Count)
                        .Set("lap_ft", Math.Round(lapLen, 1)).Set("closed", c.closed).Set("kind", "0x" + (ev.bit | COURSE | (c.closed ? LOOP : 0)).ToString("x")).Set("vehicles", vehFrom)
                        .Set("speeds", spd).Set("steep_no_respawn_nodes", steep).Set("line", c.rec);
                }
                catch (UxException ex) { r.Set("added", false).Set("why", ex.Message); }
            }
            if (added.Count == 0) { rec.Set("courses", 0L); return roam; }
            secs.AddRange(added);
            var hdr = (uint[])sp.hdr.Clone();
            hdr[0] = checked((uint)(hdr[0] + addedNodes - trimmed)); hdr[1] = checked(hdr[1] + (uint)added.Count);
            hdr[2] = checked(hdr[2] + (uint)links); hdr[3] = checked(hdr[3] + (uint)links);     // one next and one previous list of one entry per chute
            byte[] o = UxTdf07.Join(hdr, sp.path, UxTdf07.Flatten(glob, secs), true);
            var probs = UxTdf07.WalkCheck(UxTdf07.Split(o).hdr, UxTdf07.Split(o).items);
            if (probs.Count > 0) throw new UxException("UxFrLines: the free ride line with its courses fails the walk check: " + string.Join("; ", probs));
            rec.Set("courses", (long)added.Count).Set("nodes_added", addedNodes).Set("sections_before", (long)(secs.Count - added.Count)).Set("bytes", (long)o.Length).Set("md5", UxBin.Md5(o));
            return o;
        }
    }
}
