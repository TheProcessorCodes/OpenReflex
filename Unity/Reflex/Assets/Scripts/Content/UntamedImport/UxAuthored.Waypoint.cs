// MX vs ATV Untamed converter: the authored point-to-point runs (UxAuthored.KIND_WAYPOINT; agent pinelakes-road, 2026-11-22).
// A free ride road that no Untamed event raced (Pine Lakes'
// mountain road) becomes a Reflex WaypointRace (activity 6, the five `-wp` tracks' path, UxEvent "phase W"): the race line `<level>-wp` and the
// WaypointGate entities of `<level>WaypointRace` are authored here from the road's own surface instead of read from Untamed's -wp tdf and gates:
//   line       the open centre line D of the guide rule (UxAuthored.Guide.cs, Row.closed = false: the guide order is the travel direction)
//   tdf        the -wp form of Untamed's waypoint races (Kittery_Point_WORLD-wp: wpsec-kittery.txt): a start chute (section kind 4, field 42 0)
//              from the line's first sample to Row.chuteAheadFt past the start line G8, then the road in pieces of about Row.pieceChunkFt, one leg
//              per gate (from the previous leg's end to Row.pieceAfterFt past its gate, field 42 = the gate's slot), linked into one chain, plus
//              an unlinked twin of every piece but the first (see BuildWaypoint); the row's own bend limits and braking ramps in grid 29
//              (Row.brakeFtS2); no finish line (global 9), no lap (global 5 = 0), the track type (global 31) 4; G8 / G10 / G43 in the chute,
//              G35 on the second section (Kittery's places)
//   gates      one gate per Row.gates point (Untamed x, z: its nearest centre-line node), slot = its index (GateIndex = slot + 1), the last is
//              the finish: a box across the road (the stock WaypointGate's trigger is the matrix scale: half depth WP_GATE_HALF_DEPTH_FT
//              along the travel, half height WP_GATE_HALF_HEIGHT_FT (Untamed's gates: 4 / 125.5), half width = the road's half width at
//              the node + Row.gateMarginFt), centred between the road's edges; UxEvent.WaypointGates makes the entities from WaypointGatePoses
//   finish     the last gate as a tdf line record (UxEvent.WaypointFinishLine: the race kit's Anchor_WinFinish)
// Called from UxAuthored.Build for KIND_WAYPOINT rows only: every other row is unchanged.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxAuthored
    {
        public const double WP_GATE_HALF_DEPTH_FT = 4.0, WP_GATE_HALF_HEIGHT_FT = 125.5, WP_GATE_UP_FT = 20.0;
        /// A piece's field 19 entry (per vehicle type): bit 0 = the type may ride it (the navigation's candidate filter); 0x20 = the fork choice
        /// (core race_choose_section 0050a360) always takes it. Kittery's -wp pieces carry 3 (bit 1: taken only on a coin toss, else none is
        /// taken and the rider steers straight at the gate: half the piece ends of the first races dropped the AI off the road)
        public const uint WP_SECTION_FLAGS = 0x21;
        /// The row's own bend limits (Row.brakeFtS2): the curvature over +-WP_BEND_WIN_FT (UxAiLimits' CURVE_WIN) and no limit at or over WP_V_CEIL_FTS (V_CEIL).
        public const double WP_BEND_WIN_FT = 20.0, WP_V_CEIL_FTS = 110.0;
        /// The authored gates' entity ids (WP_GATE_ID0 + slot): next to UxEvent.WP_FINISH_ID (18100011), below UxEntities.ID_OFFSET.
        public const long WP_GATE_ID0 = 18100100;

        /// What a waypoint row's Build found besides the tdf: the gates (Untamed frame, no shift, no lift).
        public sealed class WpGate
        {
            public int slot; public double x, y, z, fx, fz, halfWidth; public double s;
        }
        static readonly ConditionalWeakTable<Geo, List<WpGate>> _wpGates = new ConditionalWeakTable<Geo, List<WpGate>>();

        // ---- (round 3) visible gates: a flag pair at every gate of a run (the owner: "the waypoint gates need some sort of UI added like in the
        // base game ... it's too easy to miss a gate"). Stock Reflex marks a waypoint gate with four road flares GL_RoadFlare and their Road_Flare /
        // Road_Flare_Smoke particles, named WPTnn_... (FR_AlpineWaypointRace), which the core lights only for the next gate
        // (waypoint_activity.c rx_waypoint_collect_markers / rx_waypoint_select_marker): a 1.5 ft stick and a particle effect (the particle and
        // its atlas are the level's own; a converted track's atlas is its base's). Untamed's waypoint sub-scenes hold no gate models (only the
        // WaypointGate triggers; the five -wp tracks show none). So a stock static model any track can carry: FR_Alpine's PositionMarker_Flag
        // (a steel pole with a small flag, 4.8 ft; the minigames' position marker), scaled up, standing just outside both edges of the road at
        // every gate; the finish: a row of taller flags on both sides. Render-only ModelRSData (no collision: nobody crashes on one, the AI
        // ignores them), names not WPT-prefixed (the core's marker collector leaves them alone: always shown).

        /// The authored runs' optional column "gate flags".
        public sealed class GateFlags
        {
            public double scale = 3.0;          // 4.8 ft x 3 = 14.4 ft
            public double outsideFt = 3.0;      // past the road's edge (the barricade poles stand 7-8 ft out)
            public double finishScale = 4.0;    // 19 ft
            public int finishPerSide = 3;       // the finish: this many flags a side, finishSpacingFt apart along the road, centred on the gate
            public double finishSpacingFt = 8.0;
        }
        /// The stock flag: FR_Alpine's PositionMarker_Flag and the assets it reaches (md5 pinned; the closure read from the player's library).
        const string GATE_FLAG_LEVEL = "FR_Alpine", GATE_FLAG_MODEL = "PositionMarker_Flag";
        static readonly string[] GATE_FLAG_MATERIALS = { "MG_WP_Pole", "MG_SmallFlag" };       // the model's material order
        static readonly (string name, string type, string md5)[] GATE_FLAG_ASSETS =
        {
            ("PositionMarker_Flag", "model", "257718d7106b50da45cad1e96bfbc4a0"), ("PositionMarker_Flag", "surface", "7451d6dcc806e19747752c68d2e6d17d"),
            ("MG_WP_Pole", "material", "164b7e4e12425d52827587bb703e09ce"), ("MG_SmallFlag", "material", "e5afc21208eaad6373db7e9ab8a9660e"),
            ("MG_SmallFlag", "texture", "8315fb8246c453870092beebec939810"), ("SX_Steel", "texture", "384f85cc0f8ddb0740004f16f3b03124"),
            ("Template_Diffuse", "shader", "68fe1a23287c72fbfbde3abddbec2f4a"),
        };
        /// Reflex entity ids of the gate flags (below SYNTH_ID_BASE 40,000,000; the edge markers use 39,000,000 + n).
        public const long GATE_FLAG_ID_BASE = 39_100_000;
        /// A flag: Untamed x, ground y, z, yaw (deg, its z axis along the travel), scale, gate slot, 1 = finish.
        static readonly ConditionalWeakTable<Geo, List<double[]>> _wpFlags = new ConditionalWeakTable<Geo, List<double[]>>();
        /// True for an authored run with gate flags. False for every other row.
        public static bool HasGateFlags(UxLevelRow lv) { var r = Find(lv); return r != null && r.kind == KIND_WAYPOINT && r.gateFlags != null; }

        /// UxBuildTrack's combined round: the flag entities of an authored run (game frame + lift), the stock assets and the record.
        public static (List<UxElem> elems, UxAssetMap assets, JObj record) GateFlagEntities(UxDiscLevel disc, UxStock stock, UxEntities.Prototypes protos, double lift,
            HashSet<long> usedIds, CancellationToken cancel)
        {
            if (!HasGateFlags(disc.lv)) throw new UxException(disc.lv.shortName + ": not an authored run with gate flags");
            if (!_wpFlags.TryGetValue(Get(disc, cancel), out var flags)) throw new UxException(disc.lv.shortName + ": the authored run has no gate flags");
            var assets = new UxAssetMap(); var arows = new List<object>();
            foreach (var (name, type, md5) in GATE_FLAG_ASSETS)
            {
                byte[] b = stock.ReadStock(GATE_FLAG_LEVEL, name, type);
                if (b == null) throw new UxException("gate flags: " + name + "." + type + " is not in the Reflex library's " + GATE_FLAG_LEVEL);
                string got = UxBin.Md5(b);
                if (got != md5) throw new UxException("gate flags: " + GATE_FLAG_LEVEL + " " + name + "." + type + " does not match its pinned md5 " + md5 + " (got " + got + ")");
                assets.Set(name, type, b, "stock " + GATE_FLAG_LEVEL, "stock " + GATE_FLAG_LEVEL + " (UxAuthored.GATE_FLAG_ASSETS, md5 pinned)");
                arows.Add(new List<object> { name, type, md5, (long)b.Length });
            }
            JObj A(string a, string t) => new JObj().Set("asset", a).Set("type", t);
            var mats = new List<object>(); foreach (var m in GATE_FLAG_MATERIALS) mats.Add(A(m, "material"));
            var (dx, dz) = UxCommon.SrcShift(disc.lv);
            var elems = new List<UxElem>(); var rows = new List<object>();
            long finish = 0;
            for (int i = 0; i < flags.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                long id = GATE_FLAG_ID_BASE + i;
                if (usedIds.Contains(id)) throw new UxException("gate flags: entity id " + id + " is taken");
                var f = flags[i];
                double c = Math.Cos(f[3] * Math.PI / 180), sn = Math.Sin(f[3] * Math.PI / 180), k = f[4];
                // rows: x axis (cos, 0, -sin), y up, z axis (sin, 0, cos), each scaled (UxLevel's extra entities' form): upright, its z along the travel
                var mtx = new[] { c * k, 0, -sn * k, 0, 0, k, 0, 0, sn * k, 0, c * k, 0, f[0] + dx, f[1] + lift, f[2] + dz, 1.0 };
                var props = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", A(GATE_FLAG_MODEL, "model")).Set("SurfaceAsset", A(GATE_FLAG_MODEL, "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                bool fin = f[6] > 0; if (fin) finish++;
                var spec = new UxEntities.Spec { id = id, name = fin ? "Authored_FinishFlag" : "Authored_GateFlag", type = "ModelRSData", subscene = "Base", matrix = mtx, props = props };
                elems.Add(UxEntities.SpecToElem(spec, protos));
                rows.Add(new List<object> { id, (long)f[5], fin, R1(f[0] + dx), R1(f[1] + lift), R1(f[2] + dz), R1(f[3]), f[4] });
            }
            var rec = new JObj().Set("rule", "UxAuthored.Row.gateFlags: stock " + GATE_FLAG_MODEL + " (" + GATE_FLAG_LEVEL + ") render-only ModelRSData, a pair at every gate just outside the road's edges, a taller row at the finish")
                .Set("model", GATE_FLAG_MODEL).Set("count", (long)elems.Count).Set("finish_flags", finish).Set("ids", new List<object> { GATE_FLAG_ID_BASE, GATE_FLAG_ID_BASE + Math.Max(0, elems.Count - 1) })
                .Set("lift_ft", lift).Set("assets", arows).Set("flags_id_slot_finish_game_xyz_yaw_scale", rows);
            return (elems, assets, rec);
        }

        /// The terrain collision surface over Untamed (x, z) nearest the height y (within reach), else null: a flag's ground (the highest
        /// triangle would be a rock overhang over a hairpin, the dam crest over the gorge).
        static double? TrncolNear(UxTrnCol c, double x, double z, double y, double reach)
        {
            double? best = null; var V = c.verts; var T = c.tris;
            for (int t = 0; t < c.ntris; t++)
            {
                int i0 = 3 * T[3 * t], i1 = 3 * T[3 * t + 1], i2 = 3 * T[3 * t + 2];
                double x0 = V[i0], z0 = V[i0 + 2], x1 = V[i1], z1 = V[i1 + 2], x2 = V[i2], z2 = V[i2 + 2];
                if (x < Math.Min(x0, Math.Min(x1, x2)) || x > Math.Max(x0, Math.Max(x1, x2)) || z < Math.Min(z0, Math.Min(z1, z2)) || z > Math.Max(z0, Math.Max(z1, z2))) continue;
                double d = (z1 - z2) * (x0 - x2) + (x2 - x1) * (z0 - z2);
                if (Math.Abs(d) < 1e-12) continue;
                double w0 = ((z1 - z2) * (x - x2) + (x2 - x1) * (z - z2)) / d, w1 = ((z2 - z0) * (x - x2) + (x0 - x2) * (z - z2)) / d, w2 = 1 - w0 - w1;
                if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                double yy = w0 * V[i0 + 1] + w1 * V[i1 + 1] + w2 * V[i2 + 1];
                if (Math.Abs(yy - y) <= reach && (best == null || Math.Abs(yy - y) < Math.Abs(best.Value - y))) best = yy;
            }
            return best;
        }

        /// The gate poses of an authored waypoint row (null for every other row): (name, row-vector matrix shifted by (dx, dz) and lifted, slot).
        public static List<(string name, double[] m, int slot)> WaypointGatePoses(UxDiscLevel disc, double dx, double dz, double lift, CancellationToken cancel = default)
        {
            var r = Find(disc.lv);
            if (r == null || r.kind != KIND_WAYPOINT) return null;
            if (!_wpGates.TryGetValue(Get(disc, cancel), out var gates)) throw new UxException(disc.lv.shortName + ": the authored run has no gates");
            var o = new List<(string, double[], int)>();
            foreach (var g in gates)
            {
                // rows: x = the travel direction x the half depth (the trigger's thin axis, as Untamed's gates), y = up x the half height, z = x cross y
                double a = WP_GATE_HALF_DEPTH_FT, h = WP_GATE_HALF_HEIGHT_FT, w = g.halfWidth;
                var m = new[] { g.fx * a, 0.0, g.fz * a, 0.0, 0.0, h, 0.0, 0.0, -g.fz * w, 0.0, g.fx * w, 0.0, g.x + dx, g.y + WP_GATE_UP_FT + lift, g.z + dz, 1.0 };
                bool last = g.slot == gates.Count - 1;
                o.Add(((last ? "Authored_Finish" : "Authored_Wpt" + (g.slot + 1).ToString("00")) + "_Trigger", m, g.slot));
            }
            return o;
        }
        /// mod.ini's description note of an authored run (UxPackage.ModIni), null for every other row.
        /// (pinelakes-lake-road) A run's off-track corridor in the game frame (x + dx, z + dz, left / right half width) and its delay, else null.
        public static (List<double[]> pts, double delayS)? OfftrackCorridor(UxDiscLevel disc, double dx, double dz, CancellationToken cancel = default)
        {
            var r = Find(disc.lv);
            if (r == null || r.kind != KIND_WAYPOINT || r.offtrackDelayS <= 0) return null;
            var c = Get(disc, cancel).corridor ?? throw new UxException(disc.lv.shortName + ": the run has no off-track corridor (edge markers needed)");
            var o = new List<double[]>(c.Count); foreach (var p in c) o.Add(new[] { p[0] + dx, p[1] + dz, p[2], p[3] });
            return (o, r.offtrackDelayS);
        }
        public static string WaypointNote(UxLevelRow lv)
        {
            var r = Find(lv);
            if (r == null || r.kind != KIND_WAYPOINT || r.gates == null) return null;
            return "; " + (r.runWhat ?? "a road of " + lv.location) + ", which no Untamed event raced, run point to point as a Waypoint Race: " + r.gates.Length + " gates in order, the last is the finish";
        }
        /// The finish of an authored run as a tdf line record (shifted by (dx, dz)): the last gate, its travel direction; null for every other row.
        public static UxTdfLine WaypointFinishLine(UxDiscLevel disc, double dx, double dz, CancellationToken cancel = default)
        {
            var r = Find(disc.lv);
            if (r == null || r.kind != KIND_WAYPOINT) return null;
            if (!_wpGates.TryGetValue(Get(disc, cancel), out var gates) || gates.Count == 0) throw new UxException(disc.lv.shortName + ": the authored run has no gates");
            var g = gates[gates.Count - 1];
            return new UxTdfLine { pos = new[] { g.x + dx, g.y, g.z + dz }, dir = new[] { g.fx, 0.0, g.fz }, width = g.halfWidth, present = 1 };
        }

        /// The -wp tdf and the gates of a waypoint row from its open dense centre line D (Untamed frame, travel order).
        static Geo BuildWaypoint(UxDiscLevel disc, Row row, Raster R, List<double[]> D, JObj guideRec, long triCount, double area, double[] box, CancellationToken cancel, UxTrnCol C = null)
        {
            var lv = disc.lv;
            if (row.gates == null || row.gates.Length < 2) throw new UxException(lv.shortName + ": an authored run needs two gates or more");
            if (row.startAt == null) throw new UxException(lv.shortName + ": an authored run needs its start line (startAt)");
            if (row.archId != 0 || row.dropIds != null || row.dropOnSurfaceRx != null || row.propOffEdgeFt > 0)
                throw new UxException(lv.shortName + ": an authored run does not move an arch or drop / move entities (not written for KIND_WAYPOINT)");
            int m = D.Count;
            var S = new double[m]; for (int i = 1; i < m; i++) S[i] = S[i - 1] + Hyp(D[i][0] - D[i - 1][0], D[i][1] - D[i - 1][1]);
            double L = S[m - 1];
            // the nodes: n + 1 evenly spaced from the line's first sample to its last (open)
            int n = (int)Math.Round(L / NODE_FT); double hh = L / n;
            double cap = row.maxHalfFt > 0 ? row.maxHalfFt : 200;
            var cx = new double[n + 1]; var cz = new double[n + 1]; var cy = new double[n + 1]; var tx = new double[n + 1]; var tz = new double[n + 1];
            var nl = new double[n + 1]; var nr = new double[n + 1];
            var lx = new double[n + 1]; var lz = new double[n + 1]; var rx = new double[n + 1]; var rz = new double[n + 1]; var ly = new double[n + 1]; var ry = new double[n + 1];
            for (int k = 0; k <= n; k++)
            {
                double s = Math.Min(L, k * hh);
                int i = Array.BinarySearch(S, s); if (i < 0) i = ~i - 1; if (i >= m - 1) i = m - 2; if (i < 0) i = 0;
                double f = (s - S[i]) / Math.Max(1e-12, S[i + 1] - S[i]);
                cx[k] = D[i][0] + f * (D[i + 1][0] - D[i][0]); cz[k] = D[i][1] + f * (D[i + 1][1] - D[i][1]);
                int ia = Math.Max(0, i - 1), ib = Math.Min(m - 1, i + 2);
                double ux = D[ib][0] - D[ia][0], uz = D[ib][1] - D[ia][1], ul = Hyp(ux, uz); tx[k] = ux / ul; tz[k] = uz / ul;
                double nx = -tz[k], nz = tx[k];        // left
                double capK = row.pinPaths != null ? PinHalfWidth(row.pinPaths, cx[k], cz[k], cap) : cap;     // (waypoint-roads) a bridge's own width
                double March(double sg) { double t = 0; while (t < capK && R.In(cx[k] + sg * (t + RAY_STEP_FT) * nx, cz[k] + sg * (t + RAY_STEP_FT) * nz)) t += RAY_STEP_FT; return t; }
                if (!R.In(cx[k], cz[k])) throw new UxException(lv.shortName + ": centre node " + k + " (" + R1(cx[k]) + ", " + R1(cz[k]) + ") is off the surface");
                nl[k] = March(1); nr[k] = March(-1);
                lx[k] = cx[k] + nl[k] * nx; lz[k] = cz[k] + nl[k] * nz; rx[k] = cx[k] - nr[k] * nx; rz[k] = cz[k] - nr[k] * nz;
                cy[k] = R.Y(cx[k], cz[k]);
                ly[k] = R.Y(lx[k], lz[k]); if (double.IsNaN(ly[k])) ly[k] = cy[k];
                ry[k] = R.Y(rx[k], rz[k]); if (double.IsNaN(ry[k])) ry[k] = cy[k];
            }
            cancel.ThrowIfCancellationRequested();
            int Nearest(double x, double z, int from)
            {
                int kb = -1; double db = double.MaxValue;
                for (int k = from; k <= n; k++) { double d2 = (cx[k] - x) * (cx[k] - x) + (cz[k] - z) * (cz[k] - z); if (d2 < db) { db = d2; kb = k; } }
                if (Math.Sqrt(db) > 60) throw new UxException(lv.shortName + ": (" + x + ", " + z + ") is " + R1(Math.Sqrt(db)) + " ft from the centre line (after node " + from + ")");
                return kb;
            }
            // the start line, the grid's back, the chute, the gates (each after the one before, in travel order)
            int k8 = Nearest(row.startAt[0], row.startAt[1], 0);
            int k43 = k8 - (int)Math.Round(row.gridBackFt / hh), k10 = k8 - 1, kc = Math.Min(n, k8 + Math.Max(1, (int)Math.Round(row.chuteAheadFt / hh)));
            if (!(0 <= k43 && k43 < k10 && k10 < k8 && k8 < kc)) throw new UxException(lv.shortName + ": the start does not fit the line (G43 " + k43 + ", G8 " + k8 + ", chute end " + kc + ")");
            int G = row.gates.Length; var kg = new int[G];
            for (int j = 0; j < G; j++)
            {
                kg[j] = Nearest(row.gates[j][0], row.gates[j][1], j == 0 ? k8 + 1 : kg[j - 1] + 1);
                if (kg[j] <= (j == 0 ? kc : kg[j - 1] + 2)) throw new UxException(lv.shortName + ": gate " + j + " (node " + kg[j] + ") is not past the start / the gate before");
            }
            int after = Math.Max(0, (int)Math.Round(row.pieceAfterFt / hh));
            // (pinelakes-lake-road) edge markers along both edges of the run (UxAuthored.Markers.cs, open line) and the strict off-track corridor
            List<double[]> edgeMk = null; JObj edgeMkRec = null; List<double[]> corridor = null; JObj corrRec = null;
            if (row.edgeMarkers != null)
            {
                if (C == null) throw new UxException(lv.shortName + ": edge markers need the terrain collision");
                var nxs = new double[n + 1]; var nzs = new double[n + 1];
                for (int k = 0; k <= n; k++) { nxs[k] = -tz[k]; nzs[k] = tx[k]; }
                var dL = new double[n + 1]; var dR = new double[n + 1];
                (edgeMk, edgeMkRec) = PlaceEdgeMarkers(row, R, (x, z) => TrncolTop(C, x, z), dL, dR, n + 1, hh, cx, cz, nxs, nzs, nl, nr, k8, kg[G - 1], lv.shortName, cancel, open: true);
                if (row.offtrackDelayS > 0)
                {   // per node: the marker line's distance from the centre (or, where it has none - a junction's mouth, the grid, the finish - the
                    // road's edge + the marker offset) + boundaryOutsideFt
                    var em = row.edgeMarkers; corridor = new List<double[]>(); double wmin = double.MaxValue, wmax = 0; long fallback = 0;
                    for (int k = 0; k <= n; k++)
                    {
                        double hl = double.IsNaN(dL[k]) ? nl[k] + em.offsetFt : dL[k], hr = double.IsNaN(dR[k]) ? nr[k] + em.offsetFt : dR[k];
                        if (double.IsNaN(dL[k]) || double.IsNaN(dR[k])) fallback++;
                        hl += em.boundaryOutsideFt; hr += em.boundaryOutsideFt;
                        corridor.Add(new[] { cx[k], cz[k], hl, hr });
                        wmin = Math.Min(wmin, hl + hr); wmax = Math.Max(wmax, hl + hr);
                    }
                    corrRec = new JObj().Set("rule", "race_stuck_watch.c WAYPOINT OFF TRACK: a rider whose centre lies outside the corridor (the marker line + boundary_outside_ft) for delay_s is reset onto the race line where they left it")
                        .Set("delay_s", row.offtrackDelayS).Set("boundary_outside_ft", em.boundaryOutsideFt).Set("points", (long)corridor.Count)
                        .Set("width_ft_min_max", new List<object> { R1(wmin), R1(wmax) }).Set("nodes_without_marker_line", fallback);
                }
            }

            // the template's stock forms (header, path, world extents, grids); the sections' field 18 zero and field 19 WP_SECTION_FLAGS for every
            // vehicle type (see there)
            var tsp = UxTdf07.Split(disc.ReadTdf(row.template, cancel));
            UxTdf07.Structure(tsp.items, out var tglob, out var tsecs);
            byte[] tLine = UxTdf07.First(tglob, 8) ?? throw new UxException(row.template + ": no start line");
            byte[] Vec(double x, double y, double z) { var b = new byte[12]; UxBin.PutF32(b, 0, (float)x, true); UxBin.PutF32(b, 4, (float)y, true); UxBin.PutF32(b, 8, (float)z, true); return b; }
            byte[] F(double v) { var b = new byte[4]; UxBin.PutF32(b, 0, (float)v, true); return b; }
            byte[] U(uint v) { var b = new byte[4]; UxBin.PutU32(b, 0, v, true); return b; }
            byte[] Grid(uint fill) { var g = new byte[136]; UxBin.PutU32(g, 0, 8, true); UxBin.PutU32(g, 4, 4, true); for (int i = 0; i < 32; i++) UxBin.PutU32(g, 8 + 4 * i, fill, true); return g; }
            const uint NEG1 = 0xBF800000u;
            byte[] GridF(double v) { var g = new byte[136]; UxBin.PutU32(g, 0, 8, true); UxBin.PutU32(g, 4, 4, true); for (int i = 0; i < 32; i++) UxBin.PutF32(g, 8 + 4 * i, (float)v, true); return g; }
            // the row's own speed limits (grid 29; Row.brakeFtS2 > 0): the bend speed sqrt(bendALat x R) (R over +-WP_BEND_WIN_FT, floored at
            // bendFloorFtS) and a braking ramp before every bend at brakeFtS2 along the whole road. The AI limits stage (UxAiLimits.Apply) keeps the
            // lower of these and its own v5 values: its approach holds a bend's speed only 40-160 ft before the bend's first node, and on this road
            // the waypoint AI, braking late from 80-100 ft/s, ran wide off the hairpins and down the mountainside (the first races)
            var vmax = new double[n + 1]; JObj rampRec = null;
            if (row.brakeFtS2 > 0)
            {
                var hd = new double[n + 1]; for (int k = 0; k <= n; k++) hd[k] = Math.Atan2(tz[k], tx[k]);
                int w = Math.Max(1, (int)Math.Round(WP_BEND_WIN_FT / hh)); long slow = 0; double vmin = double.MaxValue;
                for (int k = 0; k <= n; k++)
                {
                    int lo = Math.Max(0, k - w), hi = Math.Min(n, k + w);
                    double dh = hd[hi] - hd[lo]; while (dh > Math.PI) dh -= 2 * Math.PI; while (dh < -Math.PI) dh += 2 * Math.PI;
                    double kap = Math.Abs(dh) / Math.Max(1e-6, (hi - lo) * hh);
                    vmax[k] = kap < 1e-5 ? WP_V_CEIL_FTS : Math.Max(row.bendFloorFtS, Math.Min(WP_V_CEIL_FTS, Math.Sqrt(row.bendALat / kap)));
                }
                long zoned = 0;
                if (row.slowZones != null)      // (waypoint-roads) the row's own slow zones (a covered bridge and its approach); null on every other row
                    for (int k = 0; k <= n; k++)
                        foreach (var zn in row.slowZones)
                            if (Hyp(cx[k] - zn[0], cz[k] - zn[1]) <= zn[2] && zn[3] < vmax[k]) { vmax[k] = zn[3]; zoned++; }
                for (int k = n - 1; k >= 0; k--) vmax[k] = Math.Min(vmax[k], Math.Sqrt(vmax[k + 1] * vmax[k + 1] + 2 * row.brakeFtS2 * Seg(k)));
                for (int k = 0; k <= n; k++) { if (vmax[k] >= WP_V_CEIL_FTS) vmax[k] = 0; else { slow++; vmin = Math.Min(vmin, vmax[k]); } }
                rampRec = new JObj().Set("rule", "grid 29 = min(sqrt(bendALat x R), the braking ramp at brakeFtS2 before every bend), floored at bendFloorFtS; none at or over " + WP_V_CEIL_FTS + " ft/s")
                    .Set("bend_a_lat", row.bendALat).Set("brake_ft_s2", row.brakeFtS2).Set("floor_ft_s", row.bendFloorFtS).Set("window_ft", WP_BEND_WIN_FT)
                    .Set("nodes_limited", slow).Set("slowest_ft_s", slow > 0 ? R1(vmin) : 0.0);
                if (row.slowZones != null) rampRec.Set("slow_zones", (long)row.slowZones.Length).Set("slow_zone_nodes", zoned);
            }
            double Seg(int k) => Hyp(cx[k + 1] - cx[k], cz[k + 1] - cz[k]);
            List<UxTdfItem> Node(int k, bool last)
            {
                double dx = tx[k], dz = tz[k];
                return new List<UxTdfItem>
                {
                    new UxTdfItem(20, 0, new byte[0]),
                    new UxTdfItem(21, UxTdf07.VEC3, Vec(cx[k], cy[k], cz[k])),
                    new UxTdfItem(22, UxTdf07.VEC3, Vec(lx[k], ly[k], lz[k])),
                    new UxTdfItem(23, UxTdf07.VEC3, Vec(rx[k], ry[k], rz[k])),
                    new UxTdfItem(26, UxTdf07.VEC3, Vec(dx, 0, dz)),
                    new UxTdfItem(24, 4, F(last ? 0.0 : Seg(k))),
                    new UxTdfItem(25, 4, F(0.0)),
                    new UxTdfItem(27, 4, U(0)), new UxTdfItem(37, 4, U(0)),
                    new UxTdfItem(28, 136, Grid(0)), new UxTdfItem(29, 136, vmax[k] > 0 ? GridF(vmax[k]) : Grid(NEG1)),
                    new UxTdfItem(33, 136, Grid(0)), new UxTdfItem(34, 136, Grid(0)), new UxTdfItem(40, 136, Grid(0)),
                };
            }
            // the sections: the chute, then the route in short pieces (Row.pieceChunkFt; a leg = the road from the previous leg's end to `after`
            // past its gate, field 42 = its gate's slot) linked into ONE chain (next / prev), then a twin of every piece but the first: the same
            // nodes, no previous link, its next link into the chain. The navigation follows the chain through the gates (at a piece's end it takes
            // the next piece whose field 42 is the slot it heads for) and the AI limits see the whole road (UxAiLimits.ComputeV5Pieces walks the
            // chain); a rider who lost the chain (a reset, a wide exit) finds a twin whose start lies less than a piece ahead (only pieces without
            // a previous link are candidates, core section +0x14) and rides it back into the chain
            var plan = new List<(int a, int b, uint target, string what)>();
            for (int j = 0, prevEnd = k8; j < G; j++)
            {
                int a = prevEnd + 1, b = Math.Min(n, kg[j] + after);
                if (b - a < 2) throw new UxException(lv.shortName + ": the leg to gate " + j + " is too short");
                prevEnd = b;
                int chunk = row.pieceChunkFt > 0 ? Math.Max(3, (int)Math.Round(row.pieceChunkFt / hh)) : b - a + 1;
                int parts = Math.Max(1, (int)Math.Round((b - a + 1) / (double)chunk));
                for (int q = 0; q < parts; q++)
                {
                    int qa = a + (b - a + 1) * q / parts, qb = a + (b - a + 1) * (q + 1) / parts - 1;
                    plan.Add((qa, qb, (uint)j, (j == G - 1 ? "to the finish gate" : "to gate slot " + j) + " (" + (q + 1) + " of " + parts + ")"));
                }
            }
            int P = plan.Count;
            var secs = new List<UxTdfSection>(); var secRange = new List<(int a, int b)>(); var secRec = new List<object>();
            uint links = 0;
            byte[] Link(uint i, uint s) { var o = new byte[8]; UxBin.PutU32(o, 0, i, true); UxBin.PutU32(o, 4, s, true); return o; }
            void Sec(int from, int to, uint kind, uint target, string what, List<uint> next, List<uint> prev)
            {
                var s = new UxTdfSection { head = new UxTdfItem(11, 0, new byte[0]) };
                double len = 0; for (int k = from; k < to; k++) len += Seg(k);
                s.fields.Add(new UxTdfItem(13, 4, F(len))); s.fields.Add(new UxTdfItem(17, 4, U(kind)));
                s.fields.Add(new UxTdfItem(18, 136, Grid(0))); s.fields.Add(new UxTdfItem(19, 136, Grid(WP_SECTION_FLAGS)));
                s.fields.Add(new UxTdfItem(42, 4, U(target)));
                s.fields.Add(new UxTdfItem(12, 4, U((uint)next.Count))); for (int i = 0; i < next.Count; i++) s.fields.Add(new UxTdfItem(14, 8, Link((uint)i, next[i])));
                s.fields.Add(new UxTdfItem(15, 4, U((uint)prev.Count))); for (int i = 0; i < prev.Count; i++) s.fields.Add(new UxTdfItem(16, 8, Link((uint)i, prev[i])));
                links += (uint)next.Count;
                for (int k = from; k <= to; k++) s.nodes.Add(Node(k, k == to));
                secRec.Add(new JObj().Set("section", (long)secs.Count).Set("what", what).Set("kind", (long)kind).Set("field42_slot", (long)target)
                    .Set("nodes", (long)(to - from + 1)).Set("length_ft", R1(len)).Set("next", new List<object>(next.ConvertAll(v => (object)(long)v)))
                    .Set("prev", new List<object>(prev.ConvertAll(v => (object)(long)v))));
                secs.Add(s); secRange.Add((from, to));
            }
            Sec(0, kc, 4, 0, "start chute", new List<uint>(), new List<uint>());
            uint M(int i) => (uint)(1 + i);                 // the chain's pieces: sections 1 .. P
            uint T(int i) => (uint)(P + i);                 // the twin of piece i (1 .. P - 1): section P + i
            for (int i = 0; i < P; i++)
            {
                var nx = i + 1 < P ? new List<uint> { M(i + 1) } : new List<uint>();
                var pv = i == 0 ? new List<uint>() : i == 1 ? new List<uint> { M(0) } : new List<uint> { M(i - 1), T(i - 1) };     // (piece 0 has no twin)
                Sec(plan[i].a, plan[i].b, 0, plan[i].target, "piece " + plan[i].what, nx, pv);
            }
            for (int i = 1; i < P; i++)
            {
                var nx = i + 1 < P ? new List<uint> { M(i + 1) } : new List<uint>();
                Sec(plan[i].a, plan[i].b, 0, plan[i].target, "twin of piece " + i + " " + plan[i].what, nx, new List<uint>());
            }
            double chuteLen = 0; for (int k = 0; k < kc; k++) chuteLen += Seg(k);
            byte[] Line(int k, int sec)
            {
                var raw = (byte[])tLine.Clone();
                UxBin.PutF32(raw, 0, (float)cx[k], true); UxBin.PutF32(raw, 4, (float)cy[k], true); UxBin.PutF32(raw, 8, (float)cz[k], true);
                UxBin.PutF32(raw, 16, (float)tx[k], true); UxBin.PutF32(raw, 20, 0f, true); UxBin.PutF32(raw, 24, (float)tz[k], true);
                UxBin.PutF32(raw, 32, (float)((nl[k] + nr[k]) / 2 + LINE_PAD_FT), true);
                raw[36] = 1;
                UxBin.PutU32(raw, 40, (uint)sec, true); UxBin.PutU32(raw, 44, (uint)(k - secRange[sec].a), true);
                return raw;
            }
            var w36 = new byte[36]; UxBin.PutU32(w36, 0, 8, true); for (int i = 0; i < 8; i++) UxBin.PutF32(w36, 4 + 4 * i, (float)row.offtrackFt, true);
            var glob = new List<UxTdfItem>();
            foreach (var g in tglob)
            {
                switch (g.id)
                {
                    case 31: glob.Add(new UxTdfItem(31, 4, U(UxEvent.WAYPOINT_TRACK_TYPE))); break;
                    case 7: glob.Add(new UxTdfItem(7, 4, U(0))); break;          // Untamed's -wp: 0
                    case 4: glob.Add(new UxTdfItem(4, 4, F(chuteLen))); break;   // Untamed's -wp: the chute's length
                    case 5: glob.Add(new UxTdfItem(5, 4, F(0.0))); break;        // no lap
                    case 36: glob.Add(new UxTdfItem(36, 36, w36)); break;
                    case 8: case 9: case 10: case 35: case 43: break;            // the lines: below (no finish line 9)
                    default: glob.Add(g); break;
                }
            }
            int k35 = secRange[2].a + 2 <= secRange[2].b ? secRange[2].a + 2 : secRange[2].a;
            glob.Add(new UxTdfItem(8, 48, Line(k8, 0))); glob.Add(new UxTdfItem(10, 48, Line(k10, 0)));
            glob.Add(new UxTdfItem(35, 48, Line(k35, 2))); glob.Add(new UxTdfItem(43, 48, Line(k43, 0)));
            uint total = 0; foreach (var s in secs) total += (uint)s.nodes.Count;
            var hdr = new uint[] { total, (uint)secs.Count, links, links, tsp.hdr[4], tsp.hdr[5] };
            byte[] tdf = UxTdf07.Join(hdr, tsp.path, UxTdf07.Flatten(glob, secs), false);
            var bad = UxTdf07.WalkCheck(hdr, UxTdf07.Split(tdf).items);
            if (bad.Count > 0) throw new UxException(lv.shortName + ": the synthesised -wp tdf does not walk: " + string.Join("; ", bad));

            // the gates
            var gates = new List<WpGate>(); var gateRec = new List<object>();
            for (int j = 0; j < G; j++)
            {
                int k = kg[j];
                double hw = (nl[k] + nr[k]) / 2, lat = (nl[k] - nr[k]) / 2;      // the road's middle: lat ft to the left of the centre line
                var g = new WpGate { slot = j, x = cx[k] - lat * tz[k], z = cz[k] + lat * tx[k], y = cy[k], fx = tx[k], fz = tz[k], halfWidth = hw + row.gateMarginFt, s = k * hh };
                gates.Add(g);
                gateRec.Add(new JObj().Set("slot", (long)j).Set("gate_index", (long)(j + 1)).Set("finish", j == G - 1).Set("node", (long)k).Set("along_ft", R1(k * hh))
                    .Set("asked_untamed", new List<object> { row.gates[j][0], row.gates[j][1] }).Set("untamed", new List<object> { R1(g.x), R1(g.y), R1(g.z) })
                    .Set("road_width_ft", R1(2 * hw)).Set("trigger_half_width_ft", R1(g.halfWidth)).Set("to_previous_ft", R1((k - (j == 0 ? k8 : kg[j - 1])) * hh)));
            }
            // (round 3) the gate flags: one each side just outside the road's edge at every gate (a finishPerSide row at the last), on the ground there
            List<double[]> flags = null; JObj flagRec = null;
            if (row.gateFlags != null)
            {
                var gf = row.gateFlags; flags = new List<double[]>(); long onGround = 0;
                for (int j = 0; j < G; j++)
                {
                    int k = kg[j]; bool isFin = j == G - 1;
                    double yaw = Math.Atan2(tx[k], tz[k]) * 180 / Math.PI;
                    int per = isFin ? Math.Max(1, gf.finishPerSide) : 1;
                    for (int q = 0; q < per; q++)
                    {
                        double along = isFin ? (q - (per - 1) / 2.0) * gf.finishSpacingFt : 0;
                        foreach (int sg in new[] { 1, -1 })        // 1 = left of the travel (the left normal (-tz, tx)), -1 = right
                        {
                            double off = (sg == 1 ? nl[k] : nr[k]) + gf.outsideFt;
                            double x = cx[k] - sg * off * tz[k] + along * tx[k], z = cz[k] + sg * off * tx[k] + along * tz[k];
                            double? gy = C != null ? TrncolNear(C, x, z, cy[k], 25.0) : null;
                            if (gy != null) onGround++;
                            flags.Add(new[] { x, gy ?? cy[k], z, yaw, isFin ? gf.finishScale : gf.scale, j, isFin ? 1.0 : 0.0 });
                        }
                    }
                }
                flagRec = new JObj().Set("model", GATE_FLAG_MODEL).Set("count", (long)flags.Count).Set("gates", (long)G).Set("on_terrain_collision", onGround)
                    .Set("scale", gf.scale).Set("finish_scale", gf.finishScale).Set("finish_per_side", (long)gf.finishPerSide).Set("outside_edge_ft", gf.outsideFt);
            }
            var widths = new double[n + 1]; for (int k = 0; k <= n; k++) widths[k] = nl[k] + nr[k];
            var ws = (double[])widths.Clone(); Array.Sort(ws);
            double climb = cy[kg[G - 1]] - cy[k8];
            JObj LineRec(string what, int k, int sec) => new JObj().Set("what", what).Set("section", (long)sec).Set("node", (long)(k - secRange[sec].a)).Set("line_node", (long)k)
                .Set("untamed", new List<object> { R1(cx[k]), R1(cy[k]), R1(cz[k]) }).Set("half_width_ft", R1((nl[k] + nr[k]) / 2));
            var geo = new Geo { tdf = tdf, trncol = C };     // (pinelakes-lake-road) trncol: Geo.GroundTop for the run's extra entities
            var fin = gates[G - 1];
            geo.g9x = fin.x; geo.g9y = fin.y; geo.g9z = fin.z; geo.g9fx = fin.fx; geo.g9fz = fin.fz;
            geo.rec = new JObj().Set("rule", "UxAuthored.BuildWaypoint: a point-to-point run (Reflex WaypointRace) measured on the road surface (no Untamed course data)")
                .Set("material", string.Join("|", row.materials)).Set("triangles", triCount).Set("area_ft2", Math.Round(area))
                .Set("box_untamed", new List<object> { R1(box[0]), R1(box[1]), R1(box[2]), R1(box[3]) }).Set("raster_ft", RASTER_FT)
                .Set("centre_line_ft", R1(L)).Set("nodes", (long)(n + 1)).Set("node_spacing_ft", Math.Round(hh, 3))
                .Set("run_ft", R1((kg[G - 1] - k8) * hh)).Set("climb_ft", R1(climb))
                .Set("width_ft_min_median_max", new List<object> { R1(ws[0]), R1(ws[n / 2]), R1(ws[n]) })
                .Set("lines", new List<object> { LineRec("G8 start line (the grid behind it)", k8, 0), LineRec("G10", k10, 0), LineRec("G43 back of the grid", k43, 0), LineRec("G35", k35, 2) })
                .Set("pieces", (long)P).Set("piece_chunk_ft", row.pieceChunkFt).Set("sections", secRec).Set("gates", gateRec).Set("gate_margin_ft", row.gateMarginFt).Set("piece_after_ft", row.pieceAfterFt).Set("chute_ahead_ft", row.chuteAheadFt)
                .Set("offtrack_window_ft", row.offtrackFt).Set("template", row.template).Set("own_speed_limits", rampRec)
                .Set("authored", new JObj().Set("table", "UxAuthored.Rows").Set("kind", row.kind).Set("line", row.line));
            if (row.partMaterials != null && row.partMaterials.Length > 0) geo.rec.Set("part_materials", new List<object>(row.partMaterials));
            if (guideRec != null) geo.rec.Set("guide_line", guideRec.Set("edge_march_cap_ft", cap));
            _wpGates.Add(geo, gates);
            if (flags != null) { _wpFlags.Add(geo, flags); geo.rec.Set("gate_flags", flagRec); }
            if (edgeMk != null) { geo.markers = edgeMk; geo.rec.Set("edge_markers", edgeMkRec); }
            if (corridor != null) { geo.corridor = corridor; geo.rec.Set("offtrack_corridor", corrRec); }
            return geo;
        }
    }
}
