// MX vs ATV Untamed converter: the event courses (2026-11-21). Untamed's
// supermoto and opencross lap races run inside their world on a race line of their own (AI/<World>-sm|-opx|-opx1.tdf07) with their own
// start line G8 and finish line G9 and no drop gate. Each becomes a national race slot of its own (UxCommon.EventLevels, mode "nat",
// raced as an OPEN REFLEX National), cut out of the world as the nationals are. What differs from a national lives here, and every hook
// into the shared stages is guarded by UxCommon.IsEventTrack, so the stadiums, nationals, freestyle and free ride worlds stay byte-identical:
//   UxLevel   the merge Base + Championship<E> + Exhibition<E>; the race-logic types of other events dropped (Drops); the national's own
//             race kit dropped by id (NationalKit: Untamed shares it into the event's sub-scene); the race poses synthesised on Untamed's
//             own G8 (RacePoses: the drop gate, its start gate and a 30 s board); the record block 'event' of level.json
//   UxRace    the start stretch of the lap round G8 standing in for the start chute the course does not have (StartStretch); the tdf's
//             track type (global 31) set to the national's (0); a board without an Untamed entity (ShowSignPosition from the pose record)
//   terrain   hard ground (IsHard: UxCommon.IsHardGround + the course's own rule) gets no ruts (SoftnessMask 0) and the rock zone values
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxEvent
    {
        public static bool Enabled(UxLevelRow lv) => UxCommon.IsEventTrack(lv);
        public const string RULE = "event:other", RULE_NATIONAL = "event:national";

        /// The race- or mini-game-logic types of the other events that the national policy table does not name: dropped on an event course
        /// (recorded with the reason; not an unknown type).
        static readonly (string type, string reason)[] Drops =
        {
            ("WaypointGateRSData", "waypoint race gate (the waypoint race's logic; not this event's)"),
            ("SectionRaceTriggerRSData", "section race start / end trigger (race logic of another event)"),
            ("GraffitiCapturePointRSData", "graffiti mini-game capture point (mini-game logic)"),
            ("GraffitiStartRSData", "graffiti mini-game start (mini-game logic)"),
            ("CollectibleRSData", "free ride collectible (free ride logic)"),
            ("CollectibleHitDiscoveryRSData", "free ride collectible (free ride logic)"),
            ("CollectibleTargetPracticeRSData", "free ride collectible (free ride logic)"),
            ("AAARSData", "Untamed AAA entity (no Reflex role)"),
            ("AnimEntitySoaringRSData", "animated soaring bird (an animated entity; the nationals carry none)"),
        };
        /// The national's own race kit: Untamed shares it into the event's championship sub-scene (Del Sol's ChampionshipSupermoto holds the
        /// national's DropGate, 30 s board, hole shot lights), but it stands at the national's start and the event has its own (synthesised)
        /// gate and board. Dropped when the entity is also in ChampionshipNational. The national's pop bales and their triggers are kept:
        /// Untamed loads them in the event too (world dressing; the crop drops those outside the square).
        static readonly string[] NationalKit =
        {
            "DropGateRSData", "HoleShotLightRSData", "LeaderLightRSData", "TripleLightRSData", "LeaderBoardRSData", "ThirtySecondBoardRSData",
            "TrackSideFlagHolderRSData", "ScoreTowerFlagHolderRSData", "CrewChiefRSData",
        };
        public const string NATIONAL_SUBSCENE = "ChampionshipNational";

        /// GRID_ROWS (courses-b): an event course too narrow for the 16-lane row at a sound spacing starts the way Untamed starts it: the
        /// engine's gate-less grid (gateless_race_start.c 0055a7e0 with race_start_rows.c 0055ab60) lines the riders up across the whole
        /// course width at the start node, at most 5 a row for supermoto / opencross (12 for kind 0x13), the gaps shared evenly, the next
        /// row a vehicle length behind. Here: the gate gets that many GateStart nodes spread evenly over the course width at G8 (pitch
        /// width / (n + 1)), the other template nodes renamed (GateStart_ -> GateSpare_, the same length) so the core's grid pass reads a
        /// gate of n slots and lines the other riders up in rows behind it (grid_rows.c: rows of n - 1 and n, staggered). Keyed by short
        /// name; 0 (every other row) = the 16-lane row as before.
        static readonly (string key, int slots)[] GridRows =
        {
            ("splitoak-sm", 5),
            // (agent pinelakes-road) the 40 ft mountain road: 16 lanes do not fit at 3 ft; a waypoint race removes the gate anyway (the engine's
            // gate-less grid starts it), so this only keeps the race stage's gate patch inside the road
            ("pinelakes-road", 8), ("pinelakes-road-down", 8), ("pinelakes-lake", 4), ("pinelakes-lake-right", 4), ("splitoak-road-right", 4), ("splitoak-road-left", 4),
            // the authored trails (UxAuthored guide rule, agent greenfield-trail): 42-48 ft at the gate (Greenfield), ~37 ft (Kittery): the 16-lane
            // row does not fit at 3 ft (the first Greenfield build: GateStart_16 off the trail)
            ("greenfield-trail-wp", 5),
        };
        public static int GridRowSlots(UxLevelRow lv)
        {
            if (!Enabled(lv)) return 0;
            foreach (var r in GridRows) if (r.key == lv.shortName) return r.slots;
            return 0;
        }

        /// The level stage's class of an entity on an event course: a type of Drops the policy table left unknown is dropped here.
        public static (string cls, string reflex, string reason, string rule) Reclass(UxLevelRow lv, string etype, (string cls, string reflex, string reason, string rule) c)
        {
            if (c.cls != null || !Enabled(lv)) return c;
            foreach (var d in Drops) if (d.type == etype) return ("drop", null, "event course (" + UxCommon.EventCourse(lv).kind + "): " + (Waypoint(lv) && etype == "WaypointGateRSData" ? WP_GATE_REASON : d.reason), RULE);
            return c;
        }
        /// The national race kit rule: (drop, reason) for an entity of the national's kit that ChampionshipNational also holds.
        /// PROP_DROPS (courses-b): physics props of one course dropped by name, with the reason (a measured race fault; the headless races
        /// in notes-courses-b.md). Null for every other row / prop.
        static readonly (string key, string type, string name, string reason)[] PropDrops =
        {
            ("pinelakes-opx", "PhysicsRSData", "HayBale_Single", "Pine Lakes opencross: a knocked single hay bale catches under the 4-wheel machines (headless: riders stuck "
                + "40-90 s without a reset beside these bales in every race); the course stays marked by its 474 banner stands"),
        };
        public static string PropDropReason(UxLevelRow lv, string etype, object name)
        {
            if (!Enabled(lv) || !(name is string n)) return null;
            foreach (var r in PropDrops) if (r.key == lv.shortName && r.type == etype && n.StartsWith(r.name, StringComparison.Ordinal)) return r.reason;
            return null;
        }
        public static bool IsNationalKit(UxLevelRow lv, string etype, object name, bool inNational)
        {
            if (!Enabled(lv) || !inNational) return false;
            if (Array.IndexOf(NationalKit, etype) >= 0) return true;
            return etype == "TriggerRSData" && name is string n && n == "HoleShotLight_Trigger";     // the national's hole shot lights' trigger
        }
        /// courses-c: a free ride trigger that starts an Untamed event from the open world (Lakewood's ChampionshipOpencross1 holds
        /// 'National Trigger', 'Opencross 1 Trigger', 'Opencross 2 Trigger': TriggerRSData whose LevelConfig is ExhibitionNational 3 /
        /// ExhibitionOpencross 5 / ExhibitionOpencross1 6, values Reflex's LevelConfig table does not have). Event logic of the free ride:
        /// dropped on an event course (the plan's "every StartActivity trigger").
        public static bool IsEventStartTrigger(UxLevelRow lv, string etype, object levelConfig)
        {
            if (!Enabled(lv) || etype != "TriggerRSData" || !(levelConfig is JObj j) || !(j.Get("Enum") is string n)) return false;
            return n.StartsWith("Exhibition", StringComparison.Ordinal) || n.StartsWith("Championship", StringComparison.Ordinal);
        }
        public const string EVENT_START_TRIGGER_REASON = "free ride trigger that starts an Untamed event (LevelConfig Exhibition* / Championship*): free ride logic, no stock Reflex LevelConfig";
        public static string NationalKitReason(string etype) => "the national's race kit (" + etype + ", also in " + NATIONAL_SUBSCENE +
            "): stands at the national's start; the event course gets its own gate and board on Untamed's start line G8";

        /// level.json's 'policy_event' (an event course only): the Drops rows in the policy table's form, and the national kit rule.
        public static JObj PolicyJson()
        {
            var o = new JObj();
            foreach (var d in Drops) o.Set(d.type, new JObj().Set("cls", "drop").Set("reflex", null).Set("note", d.reason).Set("design", false));
            var kit = new List<object>(); foreach (string t in NationalKit) kit.Add(t);
            kit.Add("TriggerRSData HoleShotLight_Trigger");
            o.Set("national_kit", new JObj().Set("types", kit).Set("rule", RULE_NATIONAL).Set("when", "the entity is also in " + NATIONAL_SUBSCENE));
            return o;
        }

        // ================================================================================================ the race poses
        /// The 30 s board: this far ahead of G8 along the course, the course's half width + BOARD_SIDE_FT to the left, facing back along the
        /// course; its ShowSignPosition BOARD_SHOW_UP_FT above it.
        public const double BOARD_AHEAD_FT = 30.0, BOARD_SIDE_FT = 20.0, BOARD_SHOW_UP_FT = 10.0;

        /// Untamed's start line G8 of the course's tdf (shifted into the crop's frame): position, travel direction (unit, x / z), half width,
        /// section and node; null when the tdf has none.
        public static UxTdfLine StartLine(byte[] shiftedTdf)
        {
            var sp = UxTdf07.Split(shiftedTdf);
            UxTdf07.Structure(sp.items, out var glob, out _);
            var g8 = UxTdf07.First(glob, 8);
            return g8 == null ? null : UxTdf07.LineRec(g8);
        }

        /// race_poses for an event course: DropGate and TO_StartingGate on G8 (z = the travel direction, x = up x z), centred on the course:
        /// G8's line moved sideways onto the midpoint of its node's edges (22 / 23; G8 itself lies on the racing line, 21), y = that node's
        /// centre (21; the line record's y is not a height: Del Sol's reads 4,613 ft); the ThirtySecondBoard (BOARD_*); ids -1 (no Untamed
        /// entity). rec: what was synthesised and from what.
        public static JObj RacePoses(byte[] shiftedTdf, UxLevelRow lv, out JObj rec)
        {
            var L = StartLine(shiftedTdf) ?? throw new UxException(UxCommon.LevelKey(lv) + ": the course's tdf has no start line (global 8)");
            double n = UxRaceNum.PyHypot(L.dir[0], L.dir[2]);
            if (!(n > 1e-6)) throw new UxException(UxCommon.LevelKey(lv) + ": the start line G8 has no direction");
            double fx = L.dir[0] / n, fz = L.dir[2] / n;
            var sp = UxTdf07.Split(shiftedTdf);
            UxTdf07.Structure(sp.items, out _, out var secs);
            if (L.a >= secs.Count || L.b >= secs[(int)L.a].nodes.Count) throw new UxException(UxCommon.LevelKey(lv) + ": the start line G8 points at a missing node");
            var nd = UxTdf07.NodeDict(secs[(int)L.a].nodes[(int)L.b]);
            var c21 = UxTdf07.Vec3(UxTdf07.Field(nd, 21)); var e22 = UxTdf07.Vec3(UxTdf07.Field(nd, 22)); var e23 = UxTdf07.Vec3(UxTdf07.Field(nd, 23));
            double mx = (e22[0] + e23[0]) / 2, mz = (e22[2] + e23[2]) / 2;
            double lat = (mx - L.pos[0]) * fz + (mz - L.pos[2]) * -fx;        // along the x axis (fz, -fx)
            double gx = L.pos[0] + lat * fz, gz = L.pos[2] - lat * fx, gy = c21[1];
            double hw = 0.5 * UxRaceNum.PyHypot(e22[0] - e23[0], e22[2] - e23[2]);
            double[] Pose(double x, double y, double z, double zx, double zz)
            {   // rows: x axis = up x z, y axis = up, z axis, translation (the row-vector form of every level.json matrix)
                return new[] { zz, 0.0, -zx, 0.0, 0.0, 1.0, 0.0, 0.0, zx, 0.0, zz, 0.0, x, y, z, 1.0 };
            }
            var gate = Pose(gx, gy, gz, fx, fz);
            // left of the travel direction = -(x axis) = (-fz, fx)
            double side = hw + BOARD_SIDE_FT;
            double bx = gx + BOARD_AHEAD_FT * fx - side * fz, bz = gz + BOARD_AHEAD_FT * fz + side * fx;
            var board = Pose(bx, gy, bz, -fx, -fz);
            List<object> Lst(double[] m) { var l = new List<object>(m.Length); foreach (double v in m) l.Add(v); return l; }
            JObj P(string type, string name, double[] m) => new JObj().Set("id", -1L).Set("type", type).Set("name", name).Set("matrix", Lst(m)).Set("cls", "synth");
            var poses = new JObj().Set("DropGate", P("DropGateRSData", "DropGate", gate)).Set("TO_StartingGate", P("CollisionRSData", "TO_StartingGate", gate))
                .Set("ThirtySecondBoard", P("ThirtySecondBoardRSData", "ThirtySecondBoard", board)
                    .Set("show", new List<object> { bx, gy + BOARD_SHOW_UP_FT, bz }));
            rec = new JObj().Set("source", "tdf global 8 (Untamed's start line; shifted)").Set("g8_section", (long)L.a).Set("g8_node", (long)L.b)
                .Set("g8_pos", new List<object> { L.pos[0], L.pos[1], L.pos[2] }).Set("g8_dir", new List<object> { fx, fz }).Set("g8_half_width_ft", L.width)
                .Set("gate_pos", new List<object> { gx, gy, gz }).Set("gate_lateral_from_g8_ft", lat).Set("node_half_width_ft", hw)
                .Set("dropgate", "on G8's line at its node's edge midpoint, facing the travel direction, y = the node's centre (the race stage adds the lift)")
                .Set("board", BOARD_AHEAD_FT + " ft ahead, half width + " + BOARD_SIDE_FT + " ft to the left, facing back; show sign " + BOARD_SHOW_UP_FT + " ft up");
            return poses;
        }

        // ================================================================================================ the race line
        /// The start stretch (the course has no kind-4 start chute): the lap nodes from `behind` ft before G8 to `ahead` ft after it, in
        /// travel order, as (section, node). The race stage uses it wherever a national uses its chutes (the gate's line, the GateStart
        /// node checks and patch, the start-gate collision).
        public const double STRETCH_BEHIND_FT = 150.0, STRETCH_AHEAD_FT = 60.0;
        public static List<(int s, int n)> StartStretch(IList<UxTdfItem> glob, IList<UxTdfSection> secs, double behind = STRETCH_BEHIND_FT, double ahead = STRETCH_AHEAD_FT)
        {
            var g8 = UxTdf07.First(glob, 8);
            if (g8 == null) return new List<(int, int)>();
            var L = UxTdf07.LineRec(g8);
            var lap = UxTdf07.LapWalk(glob, secs, out bool closed);
            if (lap.Count < 2) return new List<(int, int)>();
            double[] C(int k) { var (s, n) = lap[((k % lap.Count) + lap.Count) % lap.Count]; return UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(secs[s].nodes[n]), 21)); }
            int at = lap.FindIndex(p => p.s == (int)L.a && p.n == (int)L.b);
            if (at < 0)
            {   // G8 off the lap walk: its nearest lap node
                double bd = double.PositiveInfinity;
                for (int k = 0; k < lap.Count; k++) { var c = C(k); double d = UxRaceNum.PyHypot(c[0] - L.pos[0], c[2] - L.pos[2]); if (d < bd) { bd = d; at = k; } }
            }
            int lo = at, hi = at; double acc = 0;
            int lim = closed ? lap.Count - 1 : at;
            for (int k = 0; k < lim && acc < behind; k++) { var a = C(lo); var b = C(lo - 1); acc += UxRaceNum.PyHypot(a[0] - b[0], a[2] - b[2]); lo--; }
            acc = 0; lim = closed ? lap.Count - 1 - (at - lo) : lap.Count - 1 - at;
            for (int k = 0; k < lim && acc < ahead; k++) { var a = C(hi); var b = C(hi + 1); acc += UxRaceNum.PyHypot(a[0] - b[0], a[2] - b[2]); hi++; }
            var o = new List<(int, int)>();
            for (int k = lo; k <= hi; k++) o.Add(lap[((k % lap.Count) + lap.Count) % lap.Count]);
            return o;
        }

        /// A global word of a tdf (Reflex or tdf07 form) set to value: the new bytes (the input when it already holds it) and the old value.
        public static byte[] SetGlobalWord(byte[] tdf, uint id, uint value, out uint? before)
        {
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            before = null;
            for (int i = 0; i < glob.Count; i++)
                if (glob[i].id == id && glob[i].raw.Length == 4)
                {
                    before = UxTdf07.U32(glob[i].raw);
                    if (before.Value == value) return tdf;
                    var raw = new byte[4]; UxBin.PutU32(raw, 0, value, true);
                    glob[i] = new UxTdfItem(id, glob[i].size, raw);
                    return UxTdf07.Join(sp.hdr, sp.path, UxTdf07.Flatten(glob, secs), sp.Reflex);
                }
            return tdf;
        }
        /// The national's track type (tdf global 31 = the engine's suffix index: nat 0, sm 2, opx 3, wp 4).
        public const uint NATIONAL_TRACK_TYPE = 0;
        /// A course raced as a Supercross (UxCommon.IsSupercrossCourse): the engine's sx suffix index.
        public const uint SUPERCROSS_TRACK_TYPE = 1;

        /// split_start_section (courses-b): the start grid's track search (005385f0 rx_track_nearest_in_radius, from the grid pass with the
        /// radius lap + run-up) walks every section from its FIRST node and spends radius^2 by the squared distance of each node from that
        /// first node, so on a long section it gives up after the first hundred-odd nodes. A national's gate stands in its chute, near a
        /// section start; a chute-less event course's G8 can lie deep in a long lap section (Split Oak supermoto: S0 n384 of 389, the whole
        /// lap one self-linked section): no gate slot finds a node, every driver has no track node, no lap is ever counted. When that search
        /// (at half the lap, MAP SCALE 50 %) would not reach the node SPLIT_BEHIND_FT behind G8, the section is split there: the nodes from
        /// that node on become a new last section (the old one's fields, its next links; prev = the old section), the old section links to
        /// it alone, its next sections' prev links name the new one, the section lengths (field 13 = the sum of node field 24) follow, the
        /// global lines on the moved nodes are re-pointed and the header counts grow by one section, one next and one prev link. Nodes are
        /// unchanged (their distance-to-finish field 25 too), and the old section gains one: a copy of the new section's first node, so the
        /// two sections share that node as every join does. Null = no split needed (the input is returned).
        public const double SPLIT_BEHIND_FT = 60.0;
        public static byte[] SplitStartSection(byte[] tdf, out JObj rec)
        {
            rec = null;
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            if (sp.hdr.Length < 4) return tdf;
            for (int k = 0; k < secs.Count; k++) if ((UxTdf07.SectionKind(secs[k]) & 4) != 0) return tdf;     // a chute: the national path
            var g8 = UxTdf07.First(glob, 8); var g5 = UxTdf07.First(glob, 5);
            if (g8 == null || g5 == null) return tdf;
            var L = UxTdf07.LineRec(g8);
            int X = (int)L.a, n8 = (int)L.b;
            if (X >= secs.Count || n8 >= secs[X].nodes.Count) return tdf;
            var sec = secs[X];
            double[] C(int i) => UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(sec.nodes[i]), 21));
            double D(int i) => UxTdf07.F32(UxTdf07.Field(UxTdf07.NodeDict(sec.nodes[i]), 24));
            int kb = n8; double back = 0;
            while (kb > 0 && back < SPLIT_BEHIND_FT) { kb--; back += D(kb); }
            if (kb <= 0) return tdf;
            double r = 0.5 * UxTdf07.F32(g5), r2 = r * r; var c0 = C(0); bool reached = false;
            for (int i = 0; i < sec.nodes.Count && r2 > 0; i++)
            {
                if (i >= kb) { reached = true; break; }
                var c = C(i); r2 -= (c[0] - c0[0]) * (c[0] - c0[0]) + (c[1] - c0[1]) * (c[1] - c0[1]) + (c[2] - c0[2]) * (c[2] - c0[2]);
            }
            if (reached) return tdf;
            int Y = secs.Count;
            double lenX = 0, lenY = 0; for (int i = 0; i < sec.nodes.Count; i++) { if (i < kb) lenX += D(i); else lenY += D(i); }
            byte[] F32raw(double v) { var b = new byte[4]; UxBin.PutF32(b, 0, (float)v, true); return b; }
            byte[] U32raw(uint v) { var b = new byte[4]; UxBin.PutU32(b, 0, v, true); return b; }
            byte[] Link(uint a, uint b) { var o = new byte[8]; UxBin.PutU32(o, 0, a, true); UxBin.PutU32(o, 4, b, true); return o; }
            var targets = UxTdf07.Links(sec, 14);
            var ys = new UxTdfSection { head = sec.head };
            bool yPrev = false;
            foreach (var f in sec.fields)
            {
                if (f.id == 13) ys.fields.Add(new UxTdfItem(13, f.size, F32raw(lenY)));
                else if (f.id == 15) ys.fields.Add(new UxTdfItem(15, f.size, U32raw(1)));
                else if (f.id == 16) { if (!yPrev) { ys.fields.Add(new UxTdfItem(16, 8, Link(0, (uint)X))); yPrev = true; } }
                else ys.fields.Add(f);
            }
            for (int i = kb; i < sec.nodes.Count; i++) ys.nodes.Add(sec.nodes[i]);
            var xf = new List<UxTdfItem>(); bool xNext = false;
            foreach (var f in sec.fields)
            {
                if (f.id == 13) xf.Add(new UxTdfItem(13, f.size, F32raw(lenX)));
                else if (f.id == 12) xf.Add(new UxTdfItem(12, f.size, U32raw(1)));
                else if (f.id == 14) { if (!xNext) { xf.Add(new UxTdfItem(14, 8, Link(0, (uint)Y))); xNext = true; } }
                else xf.Add(f);
            }
            if (!xNext || !yPrev) return tdf;      // (not a linked lap section)
            sec.fields.Clear(); sec.fields.AddRange(xf);
            // the old section ends on a copy of the new one's first node, as every section join of a race tdf does (its segment length,
            // field 24, 0; its direction, field 26, the node's before it): the track has quads only between two nodes of one section
            // (core race_track_find), so without the copy the segment kb-1 -> kb was a hole across the whole track and a rider crossing it
            // was OFF TRACK for a moment just before the start gate (Crawley Creek 52 ft, Greenfield 12 ft, Split Oak 17 ft)
            var dirPrev = UxTdf07.Field(UxTdf07.NodeDict(sec.nodes[kb - 1]), 26);
            var joint = new List<UxTdfItem>();
            foreach (var f in sec.nodes[kb])
                joint.Add(f.id == 24 ? new UxTdfItem(24, f.size, F32raw(0)) : f.id == 26 ? new UxTdfItem(26, f.size, (byte[])dirPrev.Clone()) : f);
            sec.nodes.RemoveRange(kb, sec.nodes.Count - kb);
            sec.nodes.Add(joint);
            secs.Add(ys);
            var repointed = new List<object>();
            foreach (uint t in targets)
            {
                var ts = secs[(int)t];
                for (int i = 0; i < ts.fields.Count; i++)
                    if (ts.fields[i].id == 16 && UxBin.U32BE(ts.fields[i].raw, 4) == (uint)X)
                    { ts.fields[i] = new UxTdfItem(16, 8, Link(UxBin.U32BE(ts.fields[i].raw, 0), (uint)Y)); repointed.Add((long)t); }
            }
            var lines = new List<object>();
            for (int i = 0; i < glob.Count; i++)
            {
                uint id = glob[i].id;
                if (!(id == 8 || id == 9 || id == 10 || id == 35 || id == 43) || glob[i].raw.Length != 48) continue;
                var ln = UxTdf07.LineRec(glob[i].raw);
                if (ln.a != (uint)X || ln.b < (uint)kb) continue;
                var raw = (byte[])glob[i].raw.Clone(); UxBin.PutU32(raw, 40, (uint)Y, true); UxBin.PutU32(raw, 44, ln.b - (uint)kb, true);
                glob[i] = new UxTdfItem(id, glob[i].size, raw);
                lines.Add("G" + id + " S" + X + "/n" + ln.b + " -> S" + Y + "/n" + (ln.b - kb));
            }
            var hdr = (uint[])sp.hdr.Clone(); hdr[0]++; hdr[1]++; hdr[2]++; hdr[3]++;
            var o2 = UxTdf07.Join(hdr, sp.path, UxTdf07.Flatten(glob, secs), sp.Reflex);
            var bad = UxTdf07.WalkCheck(hdr, UxTdf07.Split(o2).items);
            if (bad.Count > 0) throw new UxException("split start section: the tdf does not walk: " + string.Join("; ", bad));
            rec = new JObj().Set("rule", "UxEvent.SplitStartSection (the grid's track search spends radius^2 from each section's first node)")
                .Set("section", (long)X).Set("g8_node", (long)n8).Set("split_at_node", (long)kb).Set("behind_g8_ft", UxNp.PyRound(back, 1))
                .Set("new_section", (long)Y).Set("length_ft", new List<object> { UxNp.PyRound(lenX, 1), UxNp.PyRound(lenY, 1) })
                .Set("prev_links_repointed", repointed).Set("lines", lines).Set("joint_node", "the old section ends on a copy of the new section's first node");
            return o2;
        }

        /// GRID_ISLANDS (courses-a): per event course (short name) the unlinked kind-2 side sections ("islands": no next, no prev, ~112 ft half
        /// width) that lie over the start grid. The grid's track search (core 005385f0) takes, per gate slot, the nearest node whose quad holds
        /// the slot, over every section, islands included: on Crawley Creek the outermost lane was nearer an island's node (S5) than the lap's,
        /// so that rider got the dead-end island as its track (no lap ever counted, a crash / reset loop at the start). CollapseIslands sets
        /// the listed islands' edge points (fields 22 / 23, and 44 / 45 when present) onto their centres: a zero-width quad holds no point, so
        /// the search passes them by; sections, links, lines and node counts stay. Null rec = nothing listed (the input is returned).
        static readonly (string key, int[] sections)[] GridIslands =
        {
            ("crawley-sm", new[] { 5, 6 }),
        };
        public static byte[] CollapseIslands(UxLevelRow lv, byte[] tdf, out JObj rec)
        {
            rec = null;
            int[] ids = null;
            foreach (var r in GridIslands) if (r.key == lv.shortName) ids = r.sections;
            if (ids == null || !Enabled(lv)) return tdf;
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            var done = new List<object>();
            foreach (int s in ids)
            {
                if (s < 0 || s >= secs.Count) throw new UxException("collapse islands: no section " + s);
                var sec = secs[s];
                if ((UxTdf07.SectionKind(sec) & 2) == 0 || UxTdf07.Links(sec, 14).Count > 0 || UxTdf07.Links(sec, 16).Count > 0)
                    throw new UxException("collapse islands: section " + s + " is not an unlinked kind-2 island");
                foreach (var nd in sec.nodes)
                {
                    byte[] c = null;
                    foreach (var it in nd) if (it.id == 21) c = it.raw;
                    if (c == null) throw new UxException("collapse islands: a node of section " + s + " has no centre");
                    for (int i = 0; i < nd.Count; i++)
                        if (nd[i].id == 22 || nd[i].id == 23 || nd[i].id == 44 || nd[i].id == 45)
                        {
                            if (nd[i].raw.Length != c.Length) throw new UxException("collapse islands: field " + nd[i].id + " is not a point like the centre");
                            nd[i] = new UxTdfItem(nd[i].id, nd[i].size, (byte[])c.Clone());
                        }
                }
                done.Add((long)s);
            }
            var o2 = UxTdf07.Join(sp.hdr, sp.path, UxTdf07.Flatten(glob, secs), sp.Reflex);
            var bad = UxTdf07.WalkCheck(sp.hdr, UxTdf07.Split(o2).items);
            if (bad.Count > 0) throw new UxException("collapse islands: the tdf does not walk: " + string.Join("; ", bad));
            rec = new JObj().Set("rule", "UxEvent.CollapseIslands (islands over the start grid: edge points onto the centre, so the grid's track search passes them by)")
                .Set("sections", done);
            return o2;
        }

        // ================================================================================================ hard ground
        /// is_hard(lv, material): hard ground of an event course: UxCommon.IsHardGround, or the course's own rule (EventCourses.extraHard).
        public static bool IsHard(UxLevelRow lv, string material)
        {
            if (material == null) return false;
            if (UxCommon.IsHardGround(material)) return true;
            string rx = UxCommon.EventCourse(lv).extraHard;
            return rx != null && System.Text.RegularExpressions.Regex.IsMatch(material, rx, System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }
        /// A supermoto course's pavement (keyed by short name): the Untamed terrain materials that leave the heightfield as terrain parts
        /// drawn with their own Untamed texture on its UV0 (the asphalt with its painted lines, kerbs and skid marks), by the mechanism of
        /// an authored oval (UxAuthored.PartMaterials: the terrain stage's exclude rule, own_texture, UxPartLook's OwnTextures and
        /// UxAuthored.PaveTopDown). The national ground look has no pavement layer: before 2026-12-13 it drew the asphalt as dirt (Split
        /// Oak, Crawley Creek, Clearwater, Pine Lakes), grass (Greenfield) or sand (Del Sol). Every hard material of the square (UxEvent.IsHard)
        /// but Greenfield's GF_SuperMotoBase, which carries GF_Base's dirt textures.
        static readonly Dictionary<string, string[]> PAVEMENT = new Dictionary<string, string[]>
        {
            { "delsol-sm", new[] { "DS_Asphalt01", "DS_Asphalt02", "DS_SMWedge01", "DS_Road01" } },
            { "clearwater-sm", new[] { "CW_SuperMoto", "CW_Carnival_Parking", "CW_Road" } },
            { "crawley-sm", new[] { "CRAW_SMTrack01", "CRAW_SMStartLine", "CRAW_Asphalt01", "CRAW_Road01" } },
            { "greenfield-sm", new[] { "GF_SkidTread01", "GF_AirportPavement", "GF_Highway01" } },
            { "pinelakes-sm", new[] { "PL_SkidTread", "PL_ParkingLot", "PL_Curb", "PL_Road01" } },
            { "splitoak-sm", new[] { "SM_RutsPavement01", "SO_SMPavement", "SO_Road01" } },
        };
        public static string[] PavementParts(UxLevelRow lv) => lv != null && PAVEMENT.TryGetValue(lv.shortName, out var m) ? m : new string[0];
        /// The SoftnessMask value on an event course's hard ground: 0 (the deformation scales its stamp by the mask: no ruts).
        public const int SOFTNESS_HARD = 0;
        /// The zone values of an event course's hard ground on the heightfield: grip (layer 0) and wheel drag (layer 1) stay the course's
        /// (the AI's speed limits are measured on them); dust (layer 2) and the terrain audio zone (layer 3) take the profile's rock values
        /// (UxDirtLook.NAT_ZONES NAT_Bedford: L2 rock 5, L3 rock 5 = the rock / asphalt sound and no dirt dust).
        public static JObj HardZones(UxLevelRow lv, long[][] layers, UxNatGroundMaps ng, int W, double S)
        {
            short[] mg = ng.MatOnClient(S);
            var hard = new bool[ng.matNames.Length]; var names = new List<object>();
            for (int k = 0; k < hard.Length; k++) if (IsHard(lv, ng.matNames[k])) { hard[k] = true; names.Add(ng.matNames[k]); }
            const long L2 = 5, L3 = 5;
            long cells = 0;
            for (int r = 0; r < W; r++)
                for (int c = 0; c < W; c++)
                {
                    int m = mg[(int)((long)r * UxDirtLook.G / W) * UxDirtLook.G + (int)((long)c * UxDirtLook.G / W)];
                    if (m < 0 || m >= hard.Length || !hard[m]) continue;
                    int e = c * W + r;                                  // image [row -z, col x] -> engine (the transpose, flattened)
                    layers[3][e] = L2; layers[4][e] = L3;
                    cells++;
                }
            return new JObj().Set("materials", names).Set("cells", cells).Set("cell_ft", UxNp.PyRound(S / W, 3))
                .Set("values", new JObj().Set("L0", "course (unchanged)").Set("L1", "course (unchanged)").Set("L2", L2).Set("L3", L3))
                .Set("rule", "UxEvent.IsHard under the cell's centre (the ground layout on the client grid)");
        }

        // ================================================================================================ the race stuck watch (fix-lakewood)
        /// RACE STUCK WATCH (core/game/race_stuck_watch.c): the original engine resets a racing AI only when it is wrecked (the crash timer),
        /// off the course, riding the wrong way or over a reset material; an AI wedged on a prop or on debris in the middle of the course, not
        /// wrecked, sits there for the rest of the race (lakewood-opx1: 587 s). An event course tells the core to watch for that with its own
        /// tdf-typed asset "<slot>-racewatch": a size word, then "RXRW", u32 version 1, float window (s), float least progress along the course
        /// (ft). An AI that makes less than that along the course in the window is reset to the course. Values from the slowest legitimate
        /// progress in the twelve courses' headless races (notes-fix-lakewood.md): 162 ft in 45 s; wedged riders 24 ft or less.
        public const float RACE_WATCH_WINDOW_S = 45.0f, RACE_WATCH_MIN_FT = 75.0f;
        public static byte[] RaceWatchAsset() => RaceWatchAsset(RACE_WATCH_WINDOW_S, RACE_WATCH_MIN_FT);
        public static byte[] RaceWatchAsset(float window, float min)
        {
            var w = new UxWriter(20); w.U32(16).U32(0x57525852u /* "RXRW" */).U32(1).F32(window).F32(min);
            return w.ToArray();
        }
        /// (pinelakes-lake-road) Version 2: version 1's fields, then the WAYPOINT OFF TRACK corridor (race_stuck_watch.c): float delay (s), u32 count,
        /// count x (x, z, left half width, right half width) in the track's frame, along the run in travel order (UxAuthored.OfftrackCorridor)
        public static byte[] RaceWatchAsset(float window, float min, float delay, List<double[]> corridor)
        {
            var w = new UxWriter(28 + 16 * corridor.Count);
            w.U32((uint)(24 + 16 * corridor.Count)).U32(0x57525852u /* "RXRW" */).U32(2).F32(window).F32(min).F32(delay).U32((uint)corridor.Count);
            foreach (var p in corridor) w.F32((float)p[0]).F32((float)p[1]).F32((float)p[2]).F32((float)p[3]);
            return w.ToArray();
        }
        /// The watch's window and least progress of a course: the constants above, or an authored oval's own (UxAuthored.Row.watchWindowS /
        /// watchMinFt): the core measures the progress along the course from the node the window began at, which wraps round a lap, so the
        /// window must be shorter than the fastest lap (the oval's: 20 s at MAP SCALE 75 %, about 11 s at 50 %).
        public static (float window, float min) RaceWatch(UxLevelRow lv)
        {
            var r = UxAuthored.Find(lv);
            return r != null && r.watchWindowS > 0 ? ((float)r.watchWindowS, (float)r.watchMinFt) : (RACE_WATCH_WINDOW_S, RACE_WATCH_MIN_FT);
        }

        // ================================================================================================ phase W: the waypoint races (wp-pilot)
        // Untamed's waypoint race (EventType 14) is Reflex's WaypointRace (activity 6) almost one to one: the client hands the core activity 6
        // at the track's level name (TrackMods kind "WaypointRace"), the core loads the sub-scene "<level>WaypointRace" (rx_activity_area_name)
        // and the race line "<level>-wp" (build_activity_track.c k_suffix[4]), collects the sub-scene's WaypointGateRSData (0x1043), slot =
        // GateIndex - 1 (waypoint_gate.c), sorted; one lap (waypoint_activity.c, types 6 / 0x21 / 0x30 / 0x31); the grid is the engine's gate-less
        // start from the tdf's start line G8 (in the kind-4 chute) backwards (gateless_race_start.c); a gate counts only when it is the next
        // one (waypoint_rule.c: index == last + 1, or index 0 after the last); with one lap the race ends at the last slot (waypoint_driver_advance.c:
        // finish = count - 1). The AI picks the tdf piece whose section field 42 (+0x11c) equals the slot it heads for (waypoint_navigation_select /
        // _candidates) and steers straight at the gate between pieces.
        // Untamed's data: 10 gates, GateIndex 0 = StrtFinishWpt (the start / finish gate next to the chute),
        // 1..9 the course; the -wp pieces' field 42 names the gate they lead to in that numbering, 0 for the start leg (chute -> gate 0) and for
        // the finish leg (gate 9 -> gate 0); Kittery even marks its finish leg 10. So Untamed's race is start -> 0 -> 1 ... 9 -> 0, eleven gate
        // passes. Mapping (decision, wp-pilot): Reflex GateIndex = Untamed + 1 (slots 0..9 = Untamed 0..9, so field 42 needs no change) plus a
        // copy of gate 0 as the finish (GateIndex 11, slot 10): the race keeps Untamed's start pass through gate 0 and ends back at gate 0. (The
        // plan's 0 -> 10 would skip the start pass and shift every piece's target.)
        public static bool Waypoint(UxLevelRow lv) => UxCommon.IsWaypointTrack(lv);
        /// The waypoint track type (tdf global 31 = the engine's suffix index 4, "wp"): kept.
        public const uint WAYPOINT_TRACK_TYPE = 4;
        /// The base sub-scene that becomes "<slot>WaypointRace" (NAT_Bedford has one: emptied by UxBase.Prepare, filled with the gates).
        public const string WP_SUBSCENE = "WaypointRace";
        public static readonly string[] WP_EMPTY_KEEP = { WP_SUBSCENE };
        /// The stock gate the gates are copied from: FR_Alpine's own waypoint race (FR_AlpineWaypointRace, WaypointGate1).
        public const string WP_PROTO_LEVEL = "FR_Alpine", WP_PROTO_SUB = "FR_AlpineWaypointRace";
        /// The finish copy of gate 0 (entity id; the other gates take Untamed id + UxEntities.ID_OFFSET as every converted entity).
        public const long WP_FINISH_ID = 18100011;
        public const string WP_GATE_REASON = "waypoint race gate: rebuilt from the Untamed gate into the <slot>WaypointRace sub-scene (UxEvent.WaypointGates)";

        /// The finish of a waypoint race as a tdf line record stands in for the missing finish line (global 9) where the race kit wants one
        /// (Anchor_WinFinish): Untamed's gate 0 (the start / finish gate) shifted into the crop's frame, its direction the gate's thin axis
        /// (local x: the trigger box is a few ft deep there) signed to point from the last gate towards it.
        public static UxTdfLine WaypointFinishLine(UxLevelRow lv, byte[] discScene, UxDiscLevel authoredDisc = null)
        {
            // (agent pinelakes-road) an authored run (UxAuthored.Waypoint.cs): its last authored gate; Untamed has no gate there
            if (authoredDisc != null && UxAuthored.Is(lv))
            {
                var (adx, adz) = UxCommon.SrcShift(lv);
                return UxAuthored.WaypointFinishLine(authoredDisc, adx, adz) ?? throw new UxException(lv.shortName + ": an authored row that is not a run");
            }
            var c = UxCommon.EventCourse(lv);
            UxEntity g0 = null, gl = null; long best = -1;
            foreach (var s in UxXScene.Load(discScene))
            {
                string sh = s.Short(lv.disc);
                if (sh != c.champ && sh != c.exhibition) continue;
                foreach (var e in s.Entities())
                {
                    if (e.type != "WaypointGateRSData" || !(e.props.Get("GateIndex") is long gi)) continue;
                    if (gi == 0 && g0 == null) g0 = e;
                    if (gi > best) { best = gi; gl = e; }
                }
            }
            if (g0 == null || gl == null || gl == g0) throw new UxException(lv.shortName + ": no Untamed start / finish gate (GateIndex 0)");
            var (dx, dz) = UxCommon.SrcShift(lv);
            var m = g0.Matrix; var p = gl.Position;
            double ax = m[0], az = m[2], n = UxRaceNum.PyHypot(ax, az);
            if (!(n > 1e-6)) throw new UxException(lv.shortName + ": the start / finish gate has no x axis");
            ax /= n; az /= n;
            if ((m[12] - p[0]) * ax + (m[14] - p[2]) * az < 0) { ax = -ax; az = -az; }
            return new UxTdfLine { pos = new[] { m[12] + dx, m[13], m[14] + dz }, dir = new[] { ax, 0.0, az }, width = 0.5 * UxRaceNum.PyHypot(m[8], m[10]), present = 1 };
        }

        /// The gates of a waypoint race: every WaypointGateRSData of the world's Championship / Exhibition WaypointRace (first id wins),
        /// GateIndex 0..N-1 each once, as stock WaypointGate entities (FR_Alpine's, copied) at the Untamed pose (shifted into the crop's frame,
        /// lifted; Untamed's trigger box scale kept), GateIndex = Untamed + 1, plus gate 0 again as the finish (GateIndex N + 1).
        public static (List<UxElem> gates, JObj rec) WaypointGates(UxLevelRow lv, byte[] discScene, UxStock stock, double lift, ICollection<long> usedIds, UxDiscLevel authoredDisc = null)
        {
            // (agent pinelakes-road) an authored run (UxAuthored.Waypoint.cs): the gates measured on its road, not Untamed's
            var (sdx, sdz) = UxCommon.SrcShift(lv);
            var authored = authoredDisc != null && UxAuthored.Is(lv) ? UxAuthored.WaypointGatePoses(authoredDisc, sdx, sdz, lift) : null;
            var c = UxCommon.EventCourse(lv);
            var seen = new HashSet<long>(); var src = new List<UxEntity>();
            foreach (var s in UxXScene.Load(discScene))
            {
                string sh = s.Short(lv.disc);
                if (sh != c.champ && sh != c.exhibition) continue;
                foreach (var e in s.Entities()) if (e.type == "WaypointGateRSData" && seen.Add(e.Id)) src.Add(e);
            }
            long Gi(UxEntity e) => e.props.Get("GateIndex") is long l ? l : -1;
            src.Sort((a, b) => Gi(a).CompareTo(Gi(b)));
            if (authored == null)
            {
            for (int i = 0; i < src.Count; i++) if (Gi(src[i]) != i) throw new UxException(lv.shortName + ": the Untamed gates' GateIndex are not 0.." + (src.Count - 1) + " each once");
            if (src.Count < 2) throw new UxException(lv.shortName + ": " + src.Count + " Untamed waypoint gates");
            }
            UxElem proto = null;
            foreach (var s in UxPcScene.Load(stock.library.ReadLevelFile(WP_PROTO_LEVEL, "scene")))
                if (s.name == WP_PROTO_SUB) foreach (var e in s.Entities()) if (proto == null && UxPcScene.Ns(e) == "WaypointGateRSData") proto = e;
            if (proto == null) throw new UxException("stock " + WP_PROTO_SUB + " has no WaypointGate");
            var (dx, dz) = UxCommon.SrcShift(lv);
            var gates = new List<UxElem>(); var list = new List<object>();
            UxElem Make(long id, string name, double[] m, long index)
            {
                if (usedIds.Contains(id)) throw new UxException(lv.shortName + ": waypoint gate id " + id + " is already used");
                var e = proto.DeepCopy();
                foreach (var a in e.attrs) if (a.name == "entityId") { var b = new byte[4]; UxBin.PutU32(b, 0, (uint)id); a.raw = b; a.str = null; }
                var P = UxEntities.PropsOf(e);
                UxEntities.SetValue(P["Name"], name); UxEntities.SetValue(P["Id"], id); UxEntities.SetValue(P["GateIndex"], index);
                UxPcScene.SetMatrix(e, m);
                list.Add(new JObj().Set("id", id).Set("name", name).Set("gate_index", index).Set("slot", index - 1)
                    .Set("position", new List<object> { UxNp.PyRound(m[12], 2), UxNp.PyRound(m[13], 2), UxNp.PyRound(m[14], 2) }));
                return e;
            }
            double[] Pose(UxEntity e)
            {
                var m = e.Matrix ?? throw new UxException(lv.shortName + ": gate " + e.Name + " has no matrix");
                m[12] += dx; m[13] += lift; m[14] += dz;
                return m;
            }
            if (authored != null)
            {   // (agent pinelakes-road) the authored gates: GateIndex = slot + 1, the last is the finish; FR_Alpine's stock gate, the authored box
                if (authored.Count < 2) throw new UxException(lv.shortName + ": " + authored.Count + " authored waypoint gates");
                foreach (var (an, am, aslot) in authored) gates.Add(Make(UxAuthored.WP_GATE_ID0 + aslot, an, am, aslot + 1));
                return (gates, new JObj().Set("subscene", WP_SUBSCENE).Set("prototype", WP_PROTO_LEVEL + " " + WP_PROTO_SUB + " WaypointGate")
                    .Set("untamed_gates", 0L).Set("authored_gates", (long)authored.Count).Set("gates", list)
                    .Set("rule", "an authored run (UxAuthored.WaypointGatePoses): one gate per Row.gates point across the road, GateIndex = slot + 1, the last is the finish; "
                        + "the box: half depth " + UxAuthored.WP_GATE_HALF_DEPTH_FT + " ft, half height " + UxAuthored.WP_GATE_HALF_HEIGHT_FT + " ft, half width = the road's + the row's margin; shifted into the crop + the lift"));
            }
            foreach (var e in src) gates.Add(Make(e.Id + UxEntities.ID_OFFSET, e.Name, Pose(e), Gi(e) + 1));
            gates.Add(Make(WP_FINISH_ID, src[0].Name + "_Finish", Pose(src[0]), src.Count + 1));
            var rec = new JObj().Set("subscene", WP_SUBSCENE).Set("prototype", WP_PROTO_LEVEL + " " + WP_PROTO_SUB + " WaypointGate")
                .Set("untamed_gates", (long)src.Count).Set("gates", list)
                .Set("rule", "GateIndex = Untamed + 1 (slot = Untamed GateIndex: the -wp pieces' field 42 unchanged) + gate 0 again as the finish (the last slot); "
                    + "Untamed pose shifted into the crop + the lift, its trigger box scale kept");
            return (gates, rec);
        }
    }
}
