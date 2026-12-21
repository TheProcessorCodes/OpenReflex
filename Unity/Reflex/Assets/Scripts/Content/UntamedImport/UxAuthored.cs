// MX vs ATV Untamed converter: race tracks that Untamed never raced, authored from the free ride world's own ground (agent clearwater-oval,
// 2026-11-21, as UxOval; generalised into one table of authored tracks by agent crawley-oval, 2026-11-22).
// A free ride world holds layouts that no Untamed event races (Clearwater's paved oval, Crawley Creek's speedway, Pine Lakes' mountain road,
// trails): there is no race line, start, finish or grid on the disc. Each such track is one row of Rows below, and an event course
// (UxCommon.EventLevels / EventCourses, raced as an OPEN REFLEX National, or later a WaypointRace) whose race line is synthesised here instead
// of read from AI/<Level>-<mode>.tdf07:
//   surface    the race surface: the Untamed terrain materials of the row (Row.materials), rastered from the collision triangles; a shape rule
//              (Row.shapeOpenFt) keeps the row's layout when the same material also covers other ground (Crawley's supermoto infield loops)
//   line       how the race line is found on that surface (Row.line): "ring" = a closed ring round an off-surface centre (rays from the
//              centre, an oval); the other rules ("path" between two points, a "loop" along guide points) are for the next rows to add
//   Tdf        the Untamed-form tdf07 (UxDiscLevel.ReadTdf asks for it by the row's tdf name, which the disc does not have): the centre line and
//              both edges measured on the surface, one closed lap of two linked sections in the stock form (the template course's header,
//              path, world extents, grids and line padding), the start line G8, the finish line G9 (the middle of the front straight or the
//              row's own point), the checkpoints G10 / G35 after G9 (so the run-up from the gate to G9 is not a lap), the back of the grid G43,
//              and the off-track window (global 36) set for every class
//   race kit   the rest is the event courses' own path (UxEvent): the drop gate on G8 across the surface, the 16 lanes, the hard-ground
//              rule, the corridor drag, the race stuck watch (with the row's own window)
//   dressing   an Untamed finish arch moved onto G9 (UxLevel OpenScene); entities dropped by id or because they stand on the surface; props
//              on the surface's edge moved off it; the surface and other hard ground drawn as terrain parts with Untamed's own texture
// Every hook into a shared stage is guarded by UxAuthored.Is (a row of Rows that is also an event course): every other track is byte-identical.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxAuthored
    {
        /// One authored track. Every hand-set number is here, with why. A field left at its default does nothing.
        public sealed class Row
        {
            public string key;              // the EventLevels short name (the world: its disc)
            public string kind = KIND_NATIONAL;     // KIND_NATIONAL (a lap race, mod.ini kind national) or KIND_WAYPOINT (a point-to-point run:
                                                    // EventCourses kind UxCommon.WAYPOINT_KIND; its line rule is not written yet)
            public string line = LINE_RING;         // how the race line is found on the surface (LINE_RING only, so far)
            public string[] materials;      // the Untamed terrain materials of the race surface (exact names of the terrain's MaterialList)
            public double shapeOpenFt;      // shape rule: the surface opened by a disc of this radius (ft) and its largest piece kept (0 = the raw surface)
            public string template;         // a race line of the same disc whose stock forms (header, path, extents, grids, line padding) are copied
            public string turns;            // "left" (the infield on the riders' left) or "right"
            public string frontSide;        // the straight that carries the start and finish: "east" / "west" / "north" / "south" (largest mean x / ...)
            public double[] finishAt;       // the finish line G9 at the centre-line point nearest this Untamed (x, z); null = the middle of the front straight
            public double gateBehindFt;     // the drop gate (G8) this far behind the finish line (the run-up of the first lap; not a lap)
            public double gridBackFt;       // the back of the grid (G43) this far behind the gate
            public double stretchFt;        // the first section starts this far behind the gate (the start stretch the race kit uses as a chute)
            public double s0AfterFinishFt;  // the first section ends this far after the finish line
            public double offtrackFt;       // tdf global 36 for every vehicle class: the distance a rider may ride off the surface before the reset
            public double watchWindowS, watchMinFt;     // the race stuck watch's window and least progress (UxEvent.RaceWatch; 0 = the event courses')
            public long archId;             // the Untamed entity moved onto the finish line (0 = none)
            public double archPostMidX;     // the arch's local x of the midpoint of its two posts (centred on the course)
            public long[] dropIds;          // Untamed entities dropped (with dropReason)
            public string dropReason;
            // entities whose name matches this regex and whose centre stands on the race surface (after the shape rule) are dropped (null = none):
            // another course's dressing standing on this one (Crawley's supermoto cones, bales and fences across the speedway)
            public string dropOnSurfaceRx;
            public string dropOnSurfaceReason;
            public double dropOnSurfaceInsideFt;    // ... and only when the surface reaches this far round the centre (props against a wall at the edge stay)
            // (fix round, 2026-11-22) the Untamed terrain materials that leave the heightfield and are drawn and collided as terrain parts with
            // their own Untamed texture on Untamed's UV0 (UxTerrainStage.ExclusionMaterials / MaterialRequests, UxPartLook.Apply): the national
            // ground look has no pavement layer and painted the oval as grass
            public string[] partMaterials;
            // (fix round) kept physics props whose centre stands on the pavement (Untamed's own placement: six water barrels 1-2 ft onto the
            // edges of the south-west and south-east bends) are moved straight out across the nearest edge until their centre is this far off
            // the pavement (0 = none moved); only the props listed in propOffEdgeIds (the barrels round the footbridge's infield pier keep Untamed's place)
            public double propOffEdgeFt;
            public long[] propOffEdgeIds;
            // (agent crawley-oval, fix round 2026-11-22) the ring rule's centre line smoothed over this many 2 ft samples each way (0 = SMOOTH): a
            // bulge of the surface where another course joins (Crawley's east rectangle) bent the line and tilted the node edges until one track
            // segment ran backwards, which the core's segment test (race_track.c rx_track_segment_contains) never contains: a false off-track
            public int smoothSamples;
            // (crawley-oval fix round) Untamed textures of part materials drawn with a painted pattern instead (UxPartLook.OwnTextures): pairs
            // { texture, "checker:<columns>x<rows>" }; Crawley's start / finish strip craw_smstartline is a flat white that the own-texture grey
            // scaling turned into plain asphalt grey (the owner saw no finish line)
            public string[] paintTextures;
            // (crawley-oval fix round) Untamed entities of any sub-scene brought into the track and placed: { id, Untamed x, Untamed z, yaw deg }
            // (NaN x = Untamed's own place; yaw NaN = Untamed's own rotation); y = the terrain under the new place + the height the entity stood
            // over its own ground (UxLevel OpenScene, authored block)
            public double[][] extraEntities;
            // (agent greenfield-trail, 2026-11-22) the guide rule LINE_GUIDE (UxAuthored.Guide.cs): a trail or road whose layout a ring of rays
            // cannot follow (a loop with junctions, an open road). Untamed (x, z) guide points in travel order (the first = the start of an open
            // run); the centre line is the least-cost path down the middle of the surface through them
            public double[][] guide;
            public bool closed = true;      // LINE_GUIDE: a lap (the path returns from the last guide point to the first); false = an open run
            public double[] clipBox;        // only the surface inside Untamed (x0, x1, z0, z1) is rastered (null = all of it): other ground of the same material left out
            public double maxHalfFt;        // the edge march stops this far from the centre line (0 = 200 ft): at a junction it would run along the other branch
            public double closeFt;          // LINE_GUIDE: gaps in the surface material up to twice this wide are filled (a closing by a disc; 0 = none)
            // (agent pinelakes-road, 2026-11-22) a point-to-point run (KIND_WAYPOINT; LINE_GUIDE with closed = false): UxAuthored.Waypoint.cs
            public double[] startAt;        // the start line G8 at the centre-line node nearest this Untamed (x, z): the grid lines up behind it
            public double[][] gates;        // the waypoint gates, Untamed (x, z) in travel order, each at its nearest centre-line node; the last is the finish
            public double gateMarginFt;     // a gate's trigger box reaches this far past each edge of the road
            public double chuteAheadFt;     // the start chute (section kind 4) runs from the line's first node to this far past G8
            public double pieceAfterFt;     // a leg (the AI's route to a gate) runs on this far past its gate (the next leg starts after its end)
            public double pieceChunkFt;     // the legs are cut into pieces about this long, linked into one chain, each but the first with an unlinked twin (0 = one piece per leg)
            public double brakeFtS2, bendALat, bendFloorFtS;   // the run's own speed limits (grid 29): bend speed sqrt(bendALat x R) >= bendFloorFtS, braking ramps at brakeFtS2 (0 = none)
            public string runWhat;           // mod.ini: what the run is (UxAuthored.WaypointNote)
            public GateFlags gateFlags;      // (round 3) a visible flag pair at every gate of a run (UxAuthored.Waypoint.cs); null = triggers only
            // (agent greenfield-trail, 2026-11-22) the table's optional column "edge markers: model, spacing, offset": both edges of the lap lined
            // with a stock Reflex knock-over marker (UxAuthored.Markers.cs; null = none)
            public EdgeMarkers edgeMarkers;
            // (pinelakes-lake-road, 2026-12-01) a waypoint run with edge markers: the core's strict off-track rule (race_stuck_watch.c WAYPOINT OFF
            // TRACK) resets a rider whose centre stays outside the run's corridor (the marker line + edgeMarkers.boundaryOutsideFt each side) for
            // this long (s); 0 = none (a waypoint race has no off-track rule of its own). Written into the "-racewatch" marker (UxEvent.RaceWatchAsset v2)
            public double offtrackDelayS;
            // (waypoint-roads, 2026-12-01) LINE_GUIDE: strips where the run leaves its surface material for a few feet (a ford across another
            // material, a hole in the terrain's material, a dead end beside the next road): { Untamed x0, z0, x1, z1, half width ft }; the
            // off-surface cells within the half width of each segment become surface (the nearest surface cell's height) before the gaps are
            // closed (UxAuthored.Guide.cs FillPaths; null = none)
            public double[][] fillPaths;
            // (waypoint-roads) LINE_GUIDE: straight stretches the centre line must follow exactly, { Untamed x0, z0, x1, z1[, half width ft] }: a
            // covered bridge's axis (its walls stand at the road's edges; the road material under it runs off the axis); the samples within 40 ft
            // of the segment are moved onto it (40 ft fade past each end) after the re-centring (UxAuthored.Guide.cs PinLine), and the nodes on it
            // measure their edges no further than the half width (UxAuthored.Waypoint.cs; the AI keeps between the bridge's walls); null = none
            public double[][] pinPaths;
            // (waypoint-roads) the AI's own speed limit (Row.brakeFtS2 > 0) is at most speed within a radius: { Untamed x, z, radius ft, speed ft/s };
            // the braking ramps before them follow (UxAuthored.Waypoint.cs; null = none)
            public double[][] slowZones;
            // (waypoint-roads) bridge decks the heightfield carries: { Untamed x0, z0, x1, z1, half width ft, deck top Untamed y }: the samples
            // within the half width of the segment are raised to the deck's top (never lowered), so the bike rides the heightfield where the
            // converted deck (a thin collision box) let it fall through (UxTerrainStage via UxAuthored.RaiseDecks; null = none)
            public double[][] hfDecks;
            // (compound-race, 2026-12-08) the path rule LINE_PATH (UxAuthored.Path.cs): the lap and the start chute laid by hand as Untamed
            // polylines { x, z, corner radius ft } (pathLap closed, pathChute open, ending on the lap: the merge = lap node 0), a fixed corridor
            // pathHalfFt each side, G8 at the chute node nearest gateAt (finishAt: G9 on the lap)
            public double[][] pathLap, pathChute;
            public double[] gateAt;
            public double pathHalfFt;
            public double pathChuteHalfFt;  // the chute's own half width (0 = pathHalfFt)
            // the chute's half width round the gate (its start to 20 ft past G8; 0 = none), narrowing over pathGateTaperFt to pathChuteHalfFt:
            // the 16-lane gate's template lanes are 4.5 ft apart (~68 ft); squeezed to 3 ft the riders overlap and the countdown flings them aside
            public double pathGateHalfFt, pathGateTaperFt;
            // (compound-race) how far past G8 the chute keeps pathGateHalfFt before it narrows (ft; 0 = 20)
            public double pathGateHoldFt;
            // (compound-race) straight lines of edge markers { Untamed x0, z0, x1, z1 } at edgeMarkers.mouthSpacingFt across lanes the race leaves
            // alone (none inside the corridor; LINE_PATH only)
            public double[][] markerLines;
            // (compound-race) whoops added to the heightfield { Untamed x0, z0, x1, z1, half width, crest spacing, height ft } (UxAuthored.Path.cs
            // WhoopAt; the terrain stage via RaiseDecks; null = none)
            public double[][] hfWhoops;
            // (compound-race, the owner's first ride 2026-12-08) the lap's corridor widened or narrowed on one side or both: { Untamed xmin, zmin,
            // xmax, zmax, left half ft, right half ft } (0 = pathHalfFt; left / right as ridden) for the lap nodes whose centre lies in the box,
            // tapered back to pathHalfFt over pathWidenTaperFt (0 = 30) of lap on each side; the edge markers and the boundary follow (LINE_PATH only)
            public double[][] pathWiden;
            public double pathWidenTaperFt;
            // (compound-race) no edge marker in these boxes { Untamed xmin, zmin, xmax, zmax } (a berm's top the owner rides as the boundary)
            public double[][] pylonSkip;
            // (compound-race, the owner's drawing 2026-12-09) the race boundary drawn as lines: { side (+1 left, -1 right as ridden), Untamed x0,
            // z0, x1, z1, ... }: a lap node whose sideways ray (BOUND_RAY_FT) meets the line takes that side's half width from it (the boundary on
            // the line, the stakes 2 ft inside); after pathWiden, tapered the same way; side +2 / -2: not tapered; +3 / -3: the off-track boundary only (LINE_PATH only)
            public double[][] pathBounds;
            // (compound-race) per pathBounds line (or null): { Untamed xMin, zMin, xMax, zMax, 1 = lap / 2 = chute }: the line acts only on that
            // line's nodes in the box (without it: on the lap's nodes)
            public double[][] pathBoundsAt;
            // (compound-race) the stakes exactly: { Untamed x, z, ... } in place of the ones edgeMarkers lays (moving a boundary then moves no stake
            // and adds none; LINE_PATH only)
            public double[] pylonFixed;
            // (compound-race) turns filled as a fan: { Untamed x, z, box xMin, zMin, xMax, zMax, ... }: every lap node in the box has the
            // off-track boundary on the side facing the point exactly at the point (a turn whose drawn inside lies past its centre; LINE_PATH only)
            public double[] pathTurnFill;
        }
        public const string KIND_NATIONAL = "national", KIND_WAYPOINT = "waypoint";
        public const string LINE_RING = "ring", LINE_GUIDE = "guide";

        static readonly Row[] Rows =
        {
            new Row
            {
                key = "clearwater-oval", materials = new[] { "CW_Oval_Track" }, template = "Clearwater_WORLD-sm.tdf07",
                // left turns (counter-clockwise from above: north on the east straight), as oval racing runs
                turns = "left",
                // the east straight (x -2541): the side nearer the rest of the world and the crop's middle
                frontSide = "east",
                // 150 ft of run-up: the gate stands 31 ft into the 298 ft straight, the finish in its middle
                gateBehindFt = 150.0, gridBackFt = 30.0,
                // the start stretch (UxEvent.STRETCH_BEHIND_FT 150 ft) and 10 ft more lie in the first section; it ends 150 ft after the
                // finish (Clearwater supermoto's first section is 459 ft: the same form)
                stretchFt = 160.0, s0AfterFinishFt = 150.0,
                // strict boundary (the owner): the node edges are the pavement's edges (0 ft of lateral tolerance, as every event course's
                // edges are its own) and a rider who leaves the pavement is reset after 30 ft ridden off it (the Untamed courses allow 90 /
                // 150 ft); a shortcut over more than 77 ft of the lap resets at once (core rx_offtrack_shortcut_penalty)
                offtrackFt = 30.0,
                // the race stuck watch (core race_stuck_watch.c) measures progress from the node its window began at, walking forward: a
                // window longer than a lap wraps (headless at MAP SCALE 75 %: laps of 20.6-26.5 s, two riders at full speed reset after 45 s
                // "without progress"). 8 s (shorter than the fastest lap at MAP SCALE 50 %, ~11 s), the least progress at the event courses'
                // ratio (75 ft in 45 s): 13 ft (a wedged rider made 24 ft or less in 45 s, notes-fix-lakewood.md)
                watchWindowS = 8.0, watchMinFt = 13.0,
                // CW_Moto_Finish (Untamed's supermoto finish arch, FreeRide + ChampionshipSupermoto, outside the oval's square): its collision
                // CW_Moto_Finish_Comp holds two posts at local x -41.86 and +41.19 (radius 0.24 / 0.55 ft): 83 ft apart, the oval is 82 ft wide
                archId = 5136700, archPostMidX = -0.335,
                // nothing dropped (the owner, 2026-11-22, after riding it: "Add the bridge and barrels in. They aren't on the race line."):
                // Untamed's footbridge Footbridge_01 1577542 over the south-west bend (piers 2-9 ft inside each edge, Untamed (-2998, -1437) and
                // (-2940, -1396)) and the ten water barrels round its infield pier stand where Untamed places them, drawn and collided
                // the pavement (cw_dirttrack: the paved strip with its white edge lines on Untamed's UV0), and the square's other asphalt the
                // national look drew as dirt: the roads west and east of the oval (CW_Road, 237 triangles: cw_road with its centre and edge
                // lines) and the supermoto course's west end (CW_SuperMoto, 396 triangles: cw_smpavement); no race line or reset point on those
                partMaterials = new[] { "CW_Oval_Track", "CW_Road", "CW_SuperMoto" },
                // a water barrel (WaterBarrel: radius 1.4 ft): its centre 2 ft off the edge leaves the pavement clear by 0.6 ft
                propOffEdgeFt = 2.0,
                // the six bend-edge barrels (SW bend 1577576, 1577579, 1577580, 1577581; SE bend 1577615, 1577617)
                propOffEdgeIds = new long[] { 1577576, 1577579, 1577580, 1577581, 1577615, 1577617 },
            },
            new Row
            {
                // Crawley Creek's speedway (agent crawley-oval, 2026-11-22): the walled, banked
                // (~11 deg) paved ring round the supermoto venue, Untamed x 857..2211, z -2057..-1403. Its surface is the supermoto asphalt
                // CRAW_SMTrack01 + the painted start / finish strip CRAW_SMStartLine; the same asphalt also covers the supermoto's infield loops
                // (50-60 ft wide), its east rectangle and its south leg, all joined to the ring (100-125 ft wide): the opening by a 44 ft disc
                // (88 ft across) and the largest piece leave the ring alone
                key = "crawley-oval", materials = new[] { "CRAW_SMTrack01", "CRAW_SMStartLine" }, shapeOpenFt = 44.0,
                template = "Crawley_Creek_WORLD-sm.tdf07",
                // left turns (counter-clockwise from above, west on the north straight): oval racing's way, and Untamed's supermoto runs its
                // stretch of the north straight the same way
                turns = "left", frontSide = "north",
                // the finish on Untamed's own painted line (CRAW_SMStartLine, x 1435..1445 across the north straight; the supermoto's G9 is there)
                finishAt = new[] { 1440.0, -1464.0 },
                // as the Clearwater oval: 150 ft of run-up from the gate (east of the line), the grid's back 30 ft behind it
                gateBehindFt = 150.0, gridBackFt = 30.0, stretchFt = 160.0, s0AfterFinishFt = 150.0,
                // strict boundary as the Clearwater oval: the ring's edges, 30 ft off it (the outer wall stops riders on the outside; the
                // infield has openings where the supermoto's loops join)
                offtrackFt = 30.0,
                // a lap of ~3,080 ft (~36 s at 85 ft/s; ~27 s at MAP SCALE 75 %): the Clearwater oval's 8 s / 13 ft window fits inside it
                watchWindowS = 8.0, watchMinFt = 13.0,
                // the supermoto's dressing standing on the ring (in FreeRide too): cones, hay bales, tyres, fence panels and barriers that mark
                // the supermoto's way across the speedway; the walls (Craw_OuterWall_*, Craw_TrackBarrier_*) and everything off the ring stay
                dropOnSurfaceRx = "^(TrafficCone|HayBale_Single|Tire|SM_Fence_Barrier|LG_Fence_Barrier|Craw_SM_TrackFence_Half|FoldingMetalBarrier|CrashCushion)",
                dropOnSurfaceReason = "authored track: the supermoto's dressing standing on the speedway ring (crawley-oval)",
                // the fence panels standing against the outer wall have their centre 0.5-2 ft onto the asphalt (it runs under the wall): kept
                dropOnSurfaceInsideFt = 4.0,
                // the ring, the painted line, and the square's other asphalt (the parking lots CRAW_Asphalt01 north and east of the ring, the road
                // CRAW_Road01) drawn with Untamed's own textures (craw_smtrack02, craw_smstartline, craw_cracks01, sv_road01: crawley-fr's own
                // choice); the supermoto's infield loops are the same asphalt and are drawn the same way
                partMaterials = new[] { "CRAW_SMTrack01", "CRAW_SMStartLine", "CRAW_Asphalt01", "CRAW_Road01" },
                // (fix round, the owner: a false off-track message on the north straight before the gate) the east rectangle's junction bulge
                // (Untamed x ~1780-1850 on the outer edge) bent the 10 ft smoothed line by 5 ft and one segment's inner edge ran backwards:
                // smoothed over 50 ft each way (on the bends' 250 ft radius that moves the line 1.7 ft inward: harmless)
                smoothSamples = 25,
                // (fix round, the owner: "draw a finish line so it is clearly marked") the painted strip as a checkerboard (16 x 4 squares on
                // Untamed's UV0: ~6 x 3 ft squares across the 100 ft straight)
                paintTextures = new[] { "craw_smstartline", "checker:16x4" },
                // ... and the supermoto's two flag towers (ChampionshipSupermoto, FlagTower: 5.9 x 5.6 ft, 16 ft high) framing the line: 5211298
                // where Untamed stands it, on the infield 4 ft past the inner edge at the line; 5211297 (an infield one) moved behind the outer wall
                // at the line (the wall's back face z -1414.4; the tower's near face ~7 ft behind it), turned to face the track
                extraEntities = new[] { new[] { 5211298.0, double.NaN, double.NaN, double.NaN }, new[] { 5211297.0, 1440.0, -1405.0, 0.0 } },
            },
            new Row
            {
                // Pine Lakes' mountain road, uphill (agent pinelakes-road, 2026-11-22): the paved road
                // PL_Road01 (36-40 ft wide, lined with Untamed's barricade poles) from the opencross junction (-996, 31) over the dam crest, round the
                // double spiral and up the three hairpins to the supermoto car park: a point-to-point run (Reflex WaypointRace, UxAuthored.Waypoint.cs)
                key = "pinelakes-road", runWhat = "Pine Lakes' paved mountain road uphill, from the road below the dam up past the opencross junction, over the dam, round the double spiral and up the three hairpins to the supermoto car park", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "PL_Road01" }, template = "PineLakes_WORLD-sm.tdf07",
                // the road alone: its triangles inside this box (the ribbon runs on south of the start as a road of its own); the edge march
                // stops 30 ft out (the road is 36-40 ft wide, 60 ft at its widest joins). (round 3) z from -700: the road below the dam
                clipBox = new[] { -1080.0, 1830.0, -700.0, 800.0 }, maxHalfFt = 30.0,
                // guide points (Untamed x, z) in travel order, about one per bend: the first is the start chute's back (150 ft behind the start
                // line), the last the road's end at the car park. (round 3) from the owner's new start below the dam: north towards the dam,
                // west along the hillside, the two hairpins below the opencross junction, then the round-1 road from the junction on
                guide = new[]
                {
                    new[] { -262.0, -610.0 }, new[] { -274.0, -460.0 }, new[] { -262.0, -300.0 }, new[] { -275.0, -200.0 }, new[] { -400.0, -128.0 }, new[] { -600.0, -192.0 },
                    new[] { -800.0, -262.0 }, new[] { -920.0, -282.0 }, new[] { -985.0, -235.0 }, new[] { -960.0, -175.0 }, new[] { -850.0, -168.0 }, new[] { -735.0, -140.0 },
                    new[] { -718.0, -100.0 }, new[] { -800.0, -75.0 },
                    new[] { -880.0, -70.0 }, new[] { -996.0, 31.0 }, new[] { -1040.0, 130.0 }, new[] { -1000.0, 166.0 }, new[] { -844.0, 45.0 }, new[] { -660.0, 410.0 },
                    new[] { -473.0, 605.0 }, new[] { -160.0, 730.0 }, new[] { 0.0, 760.0 }, new[] { 500.0, 590.0 }, new[] { 540.0, 390.0 }, new[] { 600.0, 210.0 },
                    new[] { 800.0, 180.0 }, new[] { 1000.0, 250.0 }, new[] { 1060.0, 390.0 }, new[] { 1000.0, 445.0 }, new[] { 900.0, 350.0 }, new[] { 800.0, 310.0 },
                    new[] { 690.0, 370.0 }, new[] { 680.0, 510.0 }, new[] { 800.0, 665.0 }, new[] { 920.0, 690.0 }, new[] { 1160.0, 590.0 }, new[] { 1200.0, 350.0 },
                    new[] { 1120.0, -10.0 }, new[] { 1130.0, -170.0 }, new[] { 1220.0, -215.0 }, new[] { 1315.0, -100.0 }, new[] { 1315.0, 200.0 }, new[] { 1370.0, 330.0 },
                    new[] { 1427.0, 200.0 }, new[] { 1427.0, -60.0 }, new[] { 1500.0, -165.0 }, new[] { 1555.0, -60.0 }, new[] { 1555.0, 190.0 }, new[] { 1640.0, 350.0 },
                    new[] { 1795.0, 525.0 }
                },
                // (round 3, the owner: "move the start down to here facing the dam"; screenshot: GATES PASSED 0 / 20, REMAINING 3,177 ft, heading N)
                // the start line on the road below the dam, heading north at the dam (notes-pinelakes-road.md: the HUD's route metric and the
                // compass' next-gate bearing put the owner at Untamed (-274, -460) +- 30 ft along the road); the grid behind it (rows of 8)
                startAt = new[] { -274.0, -460.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // (no gate ON the dam crest: its nodes are deck no-respawn, a rider who falls into the gorge is put back past the dam's end, and a gate
                // on the crest would then lie behind him: the dam's gate is past the crest's east end, the downhill row's west of its west end)
                // 26 gates (the last is the finish, where the road reaches the car park): one at every hairpin and spiral apex and at most ~500 ft
                // apart, so that a cut across a bend or between hairpin legs always skips a gate (the waypoint rule counts a gate only after the
                // one before it). (round 3) the first six on the new road: 170 ft ahead of the start line (the grid lies behind it), the bend
                // below the junction, the hillside, the two hairpins' apexes
                gates = new[]
                {
                    new[] { -262.0, -290.0 }, new[] { -400.0, -128.0 }, new[] { -700.0, -225.0 }, new[] { -985.0, -230.0 }, new[] { -840.0, -168.0 }, new[] { -715.0, -115.0 },
                    new[] { -1003.0, 156.0 }, new[] { -822.0, 50.0 }, new[] { -92.0, 744.0 }, new[] { 253.0, 711.0 }, new[] { 524.0, 517.0 }, new[] { 615.0, 200.0 },
                    new[] { 916.0, 196.0 }, new[] { 1031.0, 422.0 }, new[] { 793.0, 309.0 }, new[] { 681.0, 495.0 }, new[] { 868.0, 667.0 }, new[] { 1160.0, 568.0 },
                    new[] { 1164.0, 232.0 }, new[] { 1223.0, -220.0 }, new[] { 1317.0, 55.0 }, new[] { 1380.0, 326.0 }, new[] { 1425.0, 64.0 }, new[] { 1502.0, -172.0 },
                    new[] { 1541.0, 110.0 }, new[] { 1760.0, 490.0 }
                },
                // (round 3, the owner: "the waypoint gates need some sort of UI ... it's too easy to miss a gate") a flag pair at every gate
                gateFlags = new GateFlags(),
                gateMarginFt = 8.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                // the AI's own braking ramps (UxAuthored.Waypoint.cs): bends at sqrt(20 x R) and >= 30 ft/s, braking at 12 ft/s2 before them
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0,
                // (a waypoint race has no off-track rule in the core; the tdf carries the strict 30 ft window anyway)
                offtrackFt = 30.0,
                // the road, the car park, its curbs and the supermoto asphalt in the square drawn with Untamed's own textures (the national look has
                // no pavement layer: clearwater-oval's lesson); the dam crest is a drive-on part either way (it stands over the gorge floor)
                partMaterials = new[] { "PL_Road01", "PL_ParkingLot", "PL_Curb", "PL_SkidTread" },
            },
            new Row
            {
                // the same road downhill (agent pinelakes-road): the uphill row reversed: the start on the road 100 ft below the car park, the
                // finish at the opencross junction; the same gates in reverse plus one 120 ft after the start
                key = "pinelakes-road-down", runWhat = "Pine Lakes' paved mountain road downhill, from the supermoto car park down the three hairpins, round the double spiral, over the dam and down past the opencross junction to the road below the dam", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "PL_Road01" }, template = "PineLakes_WORLD-sm.tdf07",
                // the road alone: its triangles inside this box (the ribbon runs on south of the finish as a road of its own); the edge march
                // stops 30 ft out (the road is 36-40 ft wide, 60 ft at its widest joins). (round 3) z from -700: the road below the dam
                clipBox = new[] { -1080.0, 1830.0, -700.0, 800.0 }, maxHalfFt = 30.0,
                guide = new[]
                {
                    new[] { 1795.0, 525.0 }, new[] { 1640.0, 350.0 }, new[] { 1555.0, 190.0 }, new[] { 1555.0, -60.0 }, new[] { 1500.0, -165.0 }, new[] { 1427.0, -60.0 },
                    new[] { 1427.0, 200.0 }, new[] { 1370.0, 330.0 }, new[] { 1315.0, 200.0 }, new[] { 1315.0, -100.0 }, new[] { 1220.0, -215.0 }, new[] { 1130.0, -170.0 },
                    new[] { 1120.0, -10.0 }, new[] { 1200.0, 350.0 }, new[] { 1160.0, 590.0 }, new[] { 920.0, 690.0 }, new[] { 800.0, 665.0 }, new[] { 680.0, 510.0 },
                    new[] { 690.0, 370.0 }, new[] { 800.0, 310.0 }, new[] { 900.0, 350.0 }, new[] { 1000.0, 445.0 }, new[] { 1060.0, 390.0 }, new[] { 1000.0, 250.0 },
                    new[] { 800.0, 180.0 }, new[] { 600.0, 210.0 }, new[] { 540.0, 390.0 }, new[] { 500.0, 590.0 }, new[] { 0.0, 760.0 }, new[] { -160.0, 730.0 },
                    new[] { -473.0, 605.0 }, new[] { -660.0, 410.0 }, new[] { -844.0, 45.0 }, new[] { -1000.0, 166.0 }, new[] { -1040.0, 130.0 }, new[] { -996.0, 31.0 },
                    new[] { -880.0, -70.0 },
                    new[] { -800.0, -75.0 }, new[] { -718.0, -100.0 }, new[] { -735.0, -140.0 }, new[] { -850.0, -168.0 }, new[] { -960.0, -175.0 }, new[] { -985.0, -235.0 },
                    new[] { -920.0, -282.0 }, new[] { -800.0, -262.0 }, new[] { -600.0, -192.0 }, new[] { -400.0, -128.0 }, new[] { -275.0, -200.0 }, new[] { -262.0, -300.0 },
                    new[] { -274.0, -460.0 }, new[] { -266.0, -560.0 }
                },
                startAt = new[] { 1720.0, 450.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // (round 3) the finish on the road below the dam, where the uphill run's start line is (the owner: "make this the finish line of the
                // downhill version too"); the round-1 finish at the junction is gone, the new road's gates in reverse lead down to it: 28 gates
                gates = new[]
                {
                    new[] { 1630.0, 340.0 }, new[] { 1541.0, 110.0 }, new[] { 1502.0, -172.0 }, new[] { 1425.0, 64.0 }, new[] { 1380.0, 326.0 }, new[] { 1317.0, 55.0 },
                    new[] { 1223.0, -220.0 }, new[] { 1164.0, 232.0 }, new[] { 1160.0, 568.0 }, new[] { 868.0, 667.0 }, new[] { 681.0, 495.0 }, new[] { 793.0, 309.0 },
                    new[] { 1031.0, 422.0 }, new[] { 916.0, 196.0 }, new[] { 615.0, 200.0 }, new[] { 524.0, 517.0 }, new[] { 253.0, 711.0 }, new[] { -720.0, 300.0 },
                    new[] { -822.0, 50.0 }, new[] { -1003.0, 156.0 }, new[] { -880.0, -70.0 }, new[] { -715.0, -115.0 }, new[] { -840.0, -168.0 }, new[] { -985.0, -230.0 },
                    new[] { -700.0, -225.0 }, new[] { -400.0, -128.0 }, new[] { -262.0, -300.0 }, new[] { -274.0, -460.0 }
                },
                gateFlags = new GateFlags(),
                gateMarginFt = 8.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                // the AI's own braking ramps (UxAuthored.Waypoint.cs): bends at sqrt(20 x R) and >= 30 ft/s, braking at 12 ft/s2 before them
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0, offtrackFt = 30.0,
                partMaterials = new[] { "PL_Road01", "PL_ParkingLot", "PL_Curb", "PL_SkidTread" },
            },
            new Row
            {
                // (pinelakes-lake-road, 2026-12-01; the owner's map: "a pine lakes, lake road race. The start is on the far right by the big house and
                // follows the road around the lake. The dirt road is the race boundaries ... yellow pylons around the entire stretch of road, giving
                // about 3m on either side ... The off track boundaries should be very strict. The finish line is on the left and should end with you
                // crashing into the back of that pickup truck at the end of the road") Pine Lakes' dirt road PL_DirtRoad01 from beside the ski lodge,
                // north, west along the top of the world (the outer loop: north of the rock field, through the crossing at (-1229, 2133)), down the
                // west side round its bulge and east to where the dirt meets the paved mountain road west of the dam
                key = "pinelakes-lake", runWhat = "Pine Lakes' dirt lake road, from beside the ski lodge north and west round the lake's far shores and down the west side to the end of the road west of the dam", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "PL_DirtRoad01" }, template = "PineLakes_WORLD-sm.tdf07",
                // the dirt road's northern half only (the same material runs south and east of the lodge too); the road is 17-28 ft wide: the edge
                // march stops 20 ft out (junctions: the inner loop's two ends, the opencross road, the west crossing); gaps up to 16 ft filled (the material breaks at the junctions)
                clipBox = new[] { -2150.0, 1960.0, 120.0, 2480.0 }, maxHalfFt = 20.0, closeFt = 8.0,
                // guide points (Untamed x, z) about 180 ft apart along the road, traced on the free ride world's ground map (the first is the chute's back
                // at the dirt road's east end by the lodge's car park ring, the last the road's west end at the paved road)
                guide = new[]
                {
                    new[] { 1902.0, 1408.0 }, new[] { 1798.0, 1540.0 }, new[] { 1782.0, 1709.0 }, new[] { 1841.0, 1861.0 }, new[] { 1814.0, 2018.0 }, new[] { 1665.0, 2080.0 },
                    new[] { 1492.0, 2062.0 }, new[] { 1325.0, 2046.0 }, new[] { 1178.0, 2126.0 }, new[] { 1074.0, 2263.0 }, new[] { 958.0, 2346.0 }, new[] { 810.0, 2268.0 },
                    new[] { 692.0, 2143.0 }, new[] { 554.0, 2052.0 }, new[] { 436.0, 2124.0 }, new[] { 283.0, 2190.0 }, new[] { 130.0, 2256.0 }, new[] { 3.0, 2369.0 },
                    new[] { -148.0, 2430.0 }, new[] { -294.0, 2348.0 }, new[] { -430.0, 2242.0 }, new[] { -582.0, 2176.0 }, new[] { -751.0, 2181.0 }, new[] { -895.0, 2265.0 },
                    new[] { -1048.0, 2254.0 }, new[] { -1149.0, 2115.0 }, new[] { -1298.0, 2180.0 }, new[] { -1464.0, 2212.0 }, new[] { -1627.0, 2183.0 }, new[] { -1776.0, 2106.0 },
                    new[] { -1914.0, 2004.0 }, new[] { -2040.0, 1880.0 }, new[] { -2080.0, 1730.0 }, new[] { -1938.0, 1642.0 }, new[] { -1858.0, 1501.0 }, new[] { -1826.0, 1394.0 },
                    new[] { -1719.0, 1270.0 }, new[] { -1598.0, 1150.0 }, new[] { -1634.0, 998.0 }, new[] { -1796.0, 954.0 }, new[] { -1916.0, 854.0 }, new[] { -1863.0, 709.0 },
                    new[] { -1719.0, 632.0 }, new[] { -1542.0, 624.0 }, new[] { -1366.0, 634.0 }, new[] { -1213.0, 579.0 }, new[] { -1242.0, 423.0 }, new[] { -1210.0, 270.0 },
                    new[] { -1072.0, 168.0 }, new[] { -1058.0, 164.0 }
                },
                // the start line 190 ft up the road from the lodge's car park ring, heading north; the grid behind it (rows of 4 on the narrow road)
                startAt = new[] { 1798.0, 1540.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // 19 gates about 470 ft apart (the HUD's progress; the strict corridor already stops every cut); the last is the finish line, 55 ft
                // before the road's end, where the pickup stands
                gates = new[]
                {
                    new[] { 1852.0, 1947.0 }, new[] { 1474.0, 2058.0 }, new[] { 1103.0, 2225.0 }, new[] { 769.0, 2225.0 }, new[] { 443.0, 2117.0 }, new[] { 52.0, 2310.0 },
                    new[] { -316.0, 2330.0 }, new[] { -714.0, 2172.0 }, new[] { -1091.0, 2201.0 }, new[] { -1464.0, 2212.0 }, new[] { -1861.0, 2046.0 }, new[] { -2053.0, 1702.0 },
                    new[] { -1858.0, 1501.0 }, new[] { -1657.0, 1225.0 }, new[] { -1805.0, 951.0 }, new[] { -1771.0, 650.0 }, new[] { -1317.0, 632.0 }, new[] { -1221.0, 285.0 },
                    new[] { -1100.0, 183.0 }
                },
                // (the owner, after riding v0: the gate flags should span the full width, out to the yellow pylons) at the stake line, 10 ft past the edge
                gateFlags = new GateFlags { outsideFt = 10.0 },
                // the gates' triggers reach past the pylons (10 ft) and the boundary (2 ft more)
                gateMarginFt = 12.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0, offtrackFt = 30.0,
                // the paved mountain road, the car park ring, its curbs and the supermoto asphalt in the square drawn with Untamed's own textures
                partMaterials = new[] { "PL_Road01", "PL_ParkingLot", "PL_Curb", "PL_SkidTread" },
                // the yellow stakes along both edges, 3 m (10 ft) outside the road's edge, 40 ft apart (10 ft across the junctions' mouths); none on the
                // grid or at the finish; the race boundary 2 ft outside the stake line
                edgeMarkers = new EdgeMarkers { model = "GL_Pillon", spacingFt = 40.0, offsetFt = 10.0, mouthSpacingFt = 10.0, boundaryOutsideFt = 2.0, gateBackFt = 100.0, gateAheadFt = 20.0, finishClearFt = 20.0 },
                // very strict: half a second outside the boundary and the rider is put back on the road where they left it (the core's WAYPOINT OFF TRACK)
                offtrackDelayS = 0.5,
                // "that pickup truck": Untamed's green pickup PickUp1_Green (5136515, the national's paddock, Untamed (-1116, 36)) parked across the road's
                // end, 25 ft past the finish line, its tailgate to the riders (Untamed vehicles face their local +z: yaw 111 deg = along the road)
                extraEntities = new[] { new[] { 5136515.0, -1068.0, 168.0, 111.0 } },
            },
            new Row
            {
                // (waypoint-roads, 2026-12-01; the owner: "reverse the Pine Lakes lake road": the row above is "(left)", it goes left round the lake;
                // this one goes right round it) the same dirt road the other way: from the road's west end by the paved mountain road west of the
                // dam, up the west side, east along the top of the world and down to beside the ski lodge. Every rule is the row above's.
                key = "pinelakes-lake-right", runWhat = "Pine Lakes' dirt lake road the other way, from the end of the road west of the dam up the west side and east round the lake's far shores to beside the ski lodge", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "PL_DirtRoad01" }, template = "PineLakes_WORLD-sm.tdf07",
                clipBox = new[] { -2150.0, 1960.0, 120.0, 2480.0 }, maxHalfFt = 20.0, closeFt = 8.0,
                // the row above's guide points reversed (the first is the chute's back at the dirt road's west end, the last the road's east end by
                // the lodge's car park ring)
                guide = new[]
                {
                    new[] { -1058.0, 164.0 }, new[] { -1072.0, 168.0 }, new[] { -1210.0, 270.0 }, new[] { -1242.0, 423.0 }, new[] { -1213.0, 579.0 }, new[] { -1366.0, 634.0 },
                    new[] { -1542.0, 624.0 }, new[] { -1719.0, 632.0 }, new[] { -1863.0, 709.0 }, new[] { -1916.0, 854.0 }, new[] { -1796.0, 954.0 }, new[] { -1634.0, 998.0 },
                    new[] { -1598.0, 1150.0 }, new[] { -1719.0, 1270.0 }, new[] { -1826.0, 1394.0 }, new[] { -1858.0, 1501.0 }, new[] { -1938.0, 1642.0 }, new[] { -2080.0, 1730.0 },
                    new[] { -2040.0, 1880.0 }, new[] { -1914.0, 2004.0 }, new[] { -1776.0, 2106.0 }, new[] { -1627.0, 2183.0 }, new[] { -1464.0, 2212.0 }, new[] { -1298.0, 2180.0 },
                    new[] { -1149.0, 2115.0 }, new[] { -1048.0, 2254.0 }, new[] { -895.0, 2265.0 }, new[] { -751.0, 2181.0 }, new[] { -582.0, 2176.0 }, new[] { -430.0, 2242.0 },
                    new[] { -294.0, 2348.0 }, new[] { -148.0, 2430.0 }, new[] { 3.0, 2369.0 }, new[] { 130.0, 2256.0 }, new[] { 283.0, 2190.0 }, new[] { 436.0, 2124.0 },
                    new[] { 554.0, 2052.0 }, new[] { 692.0, 2143.0 }, new[] { 810.0, 2268.0 }, new[] { 958.0, 2346.0 }, new[] { 1074.0, 2263.0 }, new[] { 1178.0, 2126.0 },
                    new[] { 1325.0, 2046.0 }, new[] { 1492.0, 2062.0 }, new[] { 1665.0, 2080.0 }, new[] { 1814.0, 2018.0 }, new[] { 1841.0, 1861.0 }, new[] { 1782.0, 1709.0 },
                    new[] { 1798.0, 1540.0 }, new[] { 1902.0, 1408.0 }
                },
                // the start line 180 ft up the dirt road from the paved road, heading north (where the row above's last gate but one is); the grid behind it
                startAt = new[] { -1210.0, 270.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // the row above's gates reversed without its last two (the start area): 18 gates about 470 ft apart; the finish line is where the row
                // above's start line is, 190 ft up the road from the lodge's car park ring
                gates = new[]
                {
                    new[] { -1317.0, 632.0 }, new[] { -1771.0, 650.0 }, new[] { -1805.0, 951.0 }, new[] { -1657.0, 1225.0 }, new[] { -1858.0, 1501.0 }, new[] { -2053.0, 1702.0 },
                    new[] { -1861.0, 2046.0 }, new[] { -1464.0, 2212.0 }, new[] { -1091.0, 2201.0 }, new[] { -714.0, 2172.0 }, new[] { -316.0, 2330.0 }, new[] { 52.0, 2310.0 },
                    new[] { 443.0, 2117.0 }, new[] { 769.0, 2225.0 }, new[] { 1103.0, 2225.0 }, new[] { 1474.0, 2058.0 }, new[] { 1852.0, 1947.0 }, new[] { 1798.0, 1540.0 }
                },
                gateFlags = new GateFlags { outsideFt = 10.0 },
                gateMarginFt = 12.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0, offtrackFt = 30.0,
                partMaterials = new[] { "PL_Road01", "PL_ParkingLot", "PL_Curb", "PL_SkidTread" },
                edgeMarkers = new EdgeMarkers { model = "GL_Pillon", spacingFt = 40.0, offsetFt = 10.0, mouthSpacingFt = 10.0, boundaryOutsideFt = 2.0, gateBackFt = 100.0, gateAheadFt = 20.0, finishClearFt = 20.0 },
                offtrackDelayS = 0.5,
            },
            new Row
            {
                // (waypoint-roads, 2026-12-01; the owner's screenshot of Split Oak with the route drawn in red: "Split Oak's outer map road ... At the
                // top of the photo there is a gap between the roads: connect that area with yellow pylons. Yellow pylons must line the whole route")
                // Split Oak's dirt road SO_DirtRoad01 round the outside of the world, clockwise ("(right)": it turns right round the world): from the
                // road beside the paved road north of the supermoto paddock west to the junction, south-west to the hairpin, down to the south-west
                // pond loop and round it, north up the west side (the bend round the west lobe), east along the north-west road and its S-bend,
                // across the gap at its dead end onto the north-east road (Untamed's road ends 8 ft short of the other: filled, pylons across it),
                // east along the top, down the east side and its double loop, and west along the road beside the paved road to the finish line
                key = "splitoak-road-right", runWhat = "Split Oak's dirt road round the outside of the world clockwise, from beside the paved road north of the supermoto paddock west and down round the south-west pond loop, up the west side, along the top and down the east side back to the paved road", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "SO_DirtRoad01" }, template = "Split_Oak_WORLD-sm.tdf07",
                // the road is 26 ft wide: the edge march stops 20 ft out (at the junctions); pinholes in the material up to 8 ft filled (the first build:
                // a centre node on one); the longer breaks are filled one by one (fillPaths)
                maxHalfFt = 20.0, closeFt = 4.0,
                // guide points (Untamed x, z) about 180 ft apart, the road's centre on the free ride world's ground map (found as
                // the least-cost path along SO_DirtRoad01 through the owner's route); the first is the chute's back, the last the run's end 40 ft past the finish
                guide = new[]
                {
                    new[] { 763.0, -1321.0 }, new[] { 601.0, -1275.0 }, new[] { 439.0, -1231.0 }, new[] { 279.0, -1185.0 }, new[] { 115.0, -1147.0 }, new[] { -51.0, -1113.0 },
                    new[] { -217.0, -1077.0 }, new[] { -381.0, -1113.0 }, new[] { -507.0, -1233.0 }, new[] { -631.0, -1359.0 }, new[] { -775.0, -1449.0 }, new[] { -925.0, -1521.0 },
                    new[] { -1089.0, -1481.0 }, new[] { -1263.0, -1485.0 }, new[] { -1327.0, -1351.0 }, new[] { -1299.0, -1183.0 }, new[] { -1421.0, -1139.0 }, new[] { -1447.0, -1307.0 },
                    new[] { -1475.0, -1475.0 }, new[] { -1539.0, -1629.0 }, new[] { -1633.0, -1769.0 }, new[] { -1737.0, -1907.0 }, new[] { -1813.0, -2051.0 }, new[] { -1887.0, -2201.0 },
                    new[] { -1945.0, -2351.0 }, new[] { -2007.0, -2507.0 }, new[] { -2149.0, -2595.0 }, new[] { -2307.0, -2543.0 }, new[] { -2425.0, -2413.0 }, new[] { -2463.0, -2255.0 },
                    new[] { -2357.0, -2125.0 }, new[] { -2199.0, -2075.0 }, new[] { -2049.0, -2007.0 }, new[] { -1949.0, -1879.0 }, new[] { -1891.0, -1723.0 }, new[] { -1791.0, -1585.0 },
                    new[] { -1671.0, -1471.0 }, new[] { -1733.0, -1325.0 }, new[] { -1881.0, -1245.0 }, new[] { -2025.0, -1159.0 }, new[] { -2073.0, -999.0 }, new[] { -1965.0, -925.0 },
                    new[] { -1789.0, -933.0 }, new[] { -1675.0, -839.0 }, new[] { -1657.0, -677.0 }, new[] { -1685.0, -509.0 }, new[] { -1687.0, -331.0 }, new[] { -1797.0, -217.0 },
                    new[] { -1967.0, -201.0 }, new[] { -2125.0, -155.0 }, new[] { -2189.0, -7.0 }, new[] { -2139.0, 143.0 }, new[] { -1973.0, 173.0 }, new[] { -1801.0, 191.0 },
                    new[] { -1675.0, 285.0 }, new[] { -1643.0, 447.0 }, new[] { -1741.0, 587.0 }, new[] { -1825.0, 733.0 }, new[] { -1883.0, 889.0 }, new[] { -1953.0, 1041.0 },
                    new[] { -2021.0, 1191.0 }, new[] { -2045.0, 1361.0 }, new[] { -1975.0, 1511.0 }, new[] { -1867.0, 1645.0 }, new[] { -1719.0, 1717.0 }, new[] { -1563.0, 1659.0 },
                    new[] { -1405.0, 1605.0 }, new[] { -1241.0, 1643.0 }, new[] { -1065.0, 1651.0 }, new[] { -945.0, 1763.0 }, new[] { -849.0, 1901.0 }, new[] { -681.0, 1903.0 },
                    new[] { -575.0, 2035.0 }, new[] { -441.0, 2137.0 }, new[] { -279.0, 2183.0 }, new[] { -239.0, 2061.0 }, new[] { -139.0, 2063.0 }, new[] { 7.0, 2109.0 },
                    new[] { 143.0, 2217.0 }, new[] { 285.0, 2307.0 }, new[] { 435.0, 2381.0 }, new[] { 601.0, 2415.0 }, new[] { 779.0, 2417.0 }, new[] { 957.0, 2415.0 },
                    new[] { 1135.0, 2419.0 }, new[] { 1309.0, 2405.0 }, new[] { 1475.0, 2387.0 }, new[] { 1649.0, 2377.0 }, new[] { 1809.0, 2427.0 }, new[] { 1965.0, 2485.0 },
                    new[] { 2131.0, 2519.0 }, new[] { 2287.0, 2457.0 }, new[] { 2277.0, 2309.0 }, new[] { 2195.0, 2163.0 }, new[] { 2261.0, 2013.0 }, new[] { 2237.0, 1853.0 },
                    new[] { 2299.0, 1699.0 }, new[] { 2357.0, 1541.0 }, new[] { 2469.0, 1433.0 }, new[] { 2439.0, 1271.0 }, new[] { 2333.0, 1137.0 }, new[] { 2317.0, 963.0 },
                    new[] { 2393.0, 821.0 }, new[] { 2369.0, 651.0 }, new[] { 2467.0, 519.0 }, new[] { 2401.0, 367.0 }, new[] { 2377.0, 201.0 }, new[] { 2375.0, 29.0 },
                    new[] { 2295.0, -117.0 }, new[] { 2141.0, -95.0 }, new[] { 2015.0, 11.0 }, new[] { 1951.0, 149.0 }, new[] { 2061.0, 285.0 }, new[] { 2095.0, 431.0 },
                    new[] { 1943.0, 391.0 }, new[] { 1771.0, 369.0 }, new[] { 1725.0, 233.0 }, new[] { 1697.0, 85.0 }, new[] { 1579.0, 7.0 }, new[] { 1547.0, -159.0 },
                    new[] { 1615.0, -309.0 }, new[] { 1771.0, -367.0 }, new[] { 1911.0, -461.0 }, new[] { 2087.0, -461.0 }, new[] { 2231.0, -519.0 }, new[] { 2213.0, -691.0 },
                    new[] { 2089.0, -793.0 }, new[] { 1959.0, -873.0 }, new[] { 2041.0, -1019.0 }, new[] { 2045.0, -1177.0 }, new[] { 1891.0, -1241.0 }, new[] { 1883.0, -1385.0 },
                    new[] { 1893.0, -1557.0 }, new[] { 1761.0, -1603.0 }, new[] { 1603.0, -1555.0 }, new[] { 1441.0, -1511.0 }, new[] { 1279.0, -1465.0 }, new[] { 1119.0, -1419.0 },
                    new[] { 957.0, -1373.0 }, new[] { 823.0, -1337.0 }
                },
                // the start line on the road beside the paved road, heading west (the owner's first mark); the grid behind it (rows of 4)
                startAt = new[] { 605.0, -1277.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // gates about 550 ft apart along the road from the start line; the last is the finish line (the owner's second mark), 260 ft east of the start
                gates = new[]
                {
                    new[] { 109.0, -1145.0 }, new[] { -397.0, -1115.0 }, new[] { -797.0, -1461.0 }, new[] { -1297.0, -1475.0 }, new[] { -1441.0, -1181.0 }, new[] { -1571.0, -1675.0 },
                    new[] { -1841.0, -2111.0 }, new[] { -2063.0, -2559.0 }, new[] { -2467.0, -2341.0 }, new[] { -2105.0, -2059.0 }, new[] { -1841.0, -1633.0 }, new[] { -1833.0, -1271.0 },
                    new[] { -2005.0, -931.0 }, new[] { -1643.0, -709.0 }, new[] { -1773.0, -223.0 }, new[] { -2189.0, -23.0 }, new[] { -1805.0, 189.0 }, new[] { -1745.0, 591.0 },
                    new[] { -1959.0, 1053.0 }, new[] { -1959.0, 1529.0 }, new[] { -1533.0, 1645.0 }, new[] { -1025.0, 1665.0 }, new[] { -643.0, 1941.0 }, new[] { -221.0, 2157.0 },
                    new[] { 67.0, 2153.0 }, new[] { 511.0, 2411.0 }, new[] { 1055.0, 2419.0 }, new[] { 1581.0, 2375.0 }, new[] { 2073.0, 2515.0 }, new[] { 2215.0, 2203.0 },
                    new[] { 2285.0, 1731.0 }, new[] { 2459.0, 1293.0 }, new[] { 2389.0, 837.0 }, new[] { 2405.0, 371.0 }, new[] { 2291.0, -121.0 }, new[] { 1959.0, 159.0 },
                    new[] { 1921.0, 381.0 }, new[] { 1663.0, 87.0 }, new[] { 1653.0, -325.0 }, new[] { 2141.0, -461.0 }, new[] { 2025.0, -799.0 }, new[] { 1983.0, -1213.0 },
                    new[] { 1849.0, -1619.0 }, new[] { 1353.0, -1487.0 }, new[] { 861.0, -1347.0 }
                },
                // the road's breaks: the junction west of the paved road's dirt road (two pieces), the ford across the south-west creek bed, two holes
                // in the west road's material, the gap at the north-west road's dead end, the hole on the top road; the bridges' decks
                fillPaths = new[]
                {
                    new[] { -291.0, -1079.0, -349.0, -1099.0, 14.0 }, new[] { -351.0, -1101.0, -393.0, -1113.0, 14.0 }, new[] { -1585.0, -1703.0, -1633.0, -1769.0, 14.0 },
                    new[] { -2011.0, -925.0, -1969.0, -927.0, 14.0 }, new[] { -1971.0, -197.0, -2005.0, -187.0, 14.0 }, new[] { -25.0, 2123.0, 5.0, 2109.0, 14.0 },
                    new[] { 1399.0, 2391.0, 1439.0, 2387.0, 14.0 },
                    // the two covered bridges' decks (their axes, 25.6 ft between the walls): the small one over the west lobe's creek, the large
                    // one at the north-west corner (Untamed CoveredBridge_Smaller 4748154 / CoveredBridge_larger 4748081, axes +- 68 ft)
                    new[] { -2180.4, -80.0, -2180.4, 56.0, 12.0 }, new[] { -1919.9, 1570.5, -2012.7, 1471.1, 12.0 }
                },
                // (the first build: under the small bridge the road material runs 9-19 ft off the bridge's axis, the line followed it and the AI rode
                // into the bridge's west wall: 51 crash resets there in 12 riders) the centre line runs down both bridges' axes and the edges stop 6 ft out (the walls' inner faces are 12.8 ft out; at 11 ft the AI still rode 10-11 ft off the axis into them)
                pinPaths = new[] { new[] { -2180.4, -80.0, -2180.4, 56.0, 6.0 }, new[] { -1919.9, 1570.5, -2012.7, 1471.1, 6.0 } },
                // (the first builds: riders reached the large bridge at ~47 ft/s out of the corner at its south-west portal, 25 ft off its axis, and hit
                // the portal post) the AI at most 28 ft/s within 110 / 90 ft of the small / large bridge's middle (their decks are 127 ft long), braking before them
                // (splitoak-run-water: with the brook drawn) the road fords it above the south-west pond, (-1600, -1715) - (-1655, -1800), through
                // 2 - 3 ft of water (level 123.3 - 123.7 ft over ground 120.2 - 121.5): riders reaching it at ~53 ft/s crashed (11 crash resets in
                // 12 riders), so the AI also takes it at 28 ft/s
                slowZones = new[] { new[] { -2180.4, -12.0, 110.0, 28.0 }, new[] { -1966.3, 1520.8, 90.0, 28.0 }, new[] { -1627.0, -1757.0, 100.0, 28.0 } },
                // (the first builds: riders fell through the small bridge's converted deck, a 2 ft collision box, into the creek bed and stalled on it)
                // both decks carried by the heightfield: raised to the deck's top (Untamed -27.0 / -0.6 ft) over the deck's length and 26 ft each side (at
                // 17 ft, the deck's own half width, riders who drifted wide on the render-only bridge dropped off the strip's edge into the creek)
                hfDecks = new[] { new[] { -2180.4, -75.5, -2180.4, 51.0, 26.0, -27.0 }, new[] { -1923.2, 1567.0, -2009.7, 1474.2, 26.0, -0.6 } },
                gateFlags = new GateFlags { outsideFt = 10.0 },
                gateMarginFt = 12.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0, offtrackFt = 30.0,
                // the paved road and the supermoto pavement drawn with Untamed's own textures (the national look has no pavement layer)
                partMaterials = new[] { "SO_Road01", "SO_SMPavement" },
                // the yellow stakes along both edges, 3 m (10 ft) outside the road's edge, 40 ft apart (10 ft across the junctions' mouths), as Pine Lakes' lake road
                edgeMarkers = new EdgeMarkers { model = "GL_Pillon", spacingFt = 40.0, offsetFt = 10.0, mouthSpacingFt = 10.0, boundaryOutsideFt = 2.0, gateBackFt = 100.0, gateAheadFt = 20.0, finishClearFt = 20.0 },
                offtrackDelayS = 0.5,
            },
            new Row
            {
                // (waypoint-roads, 2026-12-01) the row above the other way: counter-clockwise ("(left)": it turns left round the world): from the road
                // beside the paved road north of the supermoto paddock east, up the east side and its double loop, west along the top, across the gap
                // onto the north-west road's dead end (pylons across it), its S-bend, down the west side round the west lobe, round the south-west pond
                // loop, up to the hairpin and east past the junction to the finish line beside the paved road. Every rule is the row above's.
                key = "splitoak-road-left", runWhat = "Split Oak's dirt road round the outside of the world counter-clockwise, from beside the paved road north of the supermoto paddock east and up the east side, along the top, down the west side and round the south-west pond loop back to the paved road", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "SO_DirtRoad01" }, template = "Split_Oak_WORLD-sm.tdf07",
                // the road is 26 ft wide: the edge march stops 20 ft out (at the junctions); pinholes in the material up to 8 ft filled (the row above's first build:
                // a centre node on one); the longer breaks are filled one by one (fillPaths)
                maxHalfFt = 20.0, closeFt = 4.0,
                // guide points (Untamed x, z) about 180 ft apart, the road's centre on the free ride world's ground map (found as
                // the least-cost path along SO_DirtRoad01 through the owner's route); the first is the chute's back, the last the run's end 40 ft past the finish
                guide = new[]
                {
                    new[] { 705.0, -1305.0 }, new[] { 869.0, -1347.0 }, new[] { 1029.0, -1393.0 }, new[] { 1191.0, -1439.0 }, new[] { 1351.0, -1485.0 }, new[] { 1513.0, -1531.0 },
                    new[] { 1675.0, -1575.0 }, new[] { 1835.0, -1619.0 }, new[] { 1885.0, -1481.0 }, new[] { 1847.0, -1319.0 }, new[] { 1963.0, -1221.0 }, new[] { 2069.0, -1107.0 },
                    new[] { 2009.0, -951.0 }, new[] { 1995.0, -809.0 }, new[] { 2159.0, -767.0 }, new[] { 2231.0, -617.0 }, new[] { 2183.0, -467.0 }, new[] { 2009.0, -467.0 },
                    new[] { 1843.0, -429.0 }, new[] { 1703.0, -337.0 }, new[] { 1561.0, -253.0 }, new[] { 1557.0, -83.0 }, new[] { 1605.0, 77.0 }, new[] { 1743.0, 139.0 },
                    new[] { 1715.0, 309.0 }, new[] { 1851.0, 369.0 }, new[] { 2007.0, 429.0 }, new[] { 2115.0, 361.0 }, new[] { 2015.0, 221.0 }, new[] { 1949.0, 75.0 },
                    new[] { 2083.0, -21.0 }, new[] { 2207.0, -135.0 }, new[] { 2343.0, -57.0 }, new[] { 2385.0, 105.0 }, new[] { 2371.0, 279.0 }, new[] { 2443.0, 429.0 },
                    new[] { 2431.0, 585.0 }, new[] { 2385.0, 725.0 }, new[] { 2343.0, 875.0 }, new[] { 2319.0, 1043.0 }, new[] { 2375.0, 1201.0 }, new[] { 2477.0, 1337.0 },
                    new[] { 2429.0, 1493.0 }, new[] { 2331.0, 1613.0 }, new[] { 2271.0, 1767.0 }, new[] { 2227.0, 1927.0 }, new[] { 2237.0, 2085.0 }, new[] { 2231.0, 2229.0 },
                    new[] { 2311.0, 2377.0 }, new[] { 2217.0, 2487.0 }, new[] { 2055.0, 2511.0 }, new[] { 1893.0, 2463.0 }, new[] { 1739.0, 2401.0 }, new[] { 1571.0, 2377.0 },
                    new[] { 1403.0, 2387.0 }, new[] { 1233.0, 2413.0 }, new[] { 1055.0, 2419.0 }, new[] { 879.0, 2419.0 }, new[] { 701.0, 2415.0 }, new[] { 521.0, 2413.0 },
                    new[] { 367.0, 2349.0 }, new[] { 219.0, 2269.0 }, new[] { 83.0, 2165.0 }, new[] { -59.0, 2111.0 }, new[] { -203.0, 2021.0 }, new[] { -211.0, 2131.0 },
                    new[] { -353.0, 2169.0 }, new[] { -507.0, 2105.0 }, new[] { -621.0, 1973.0 }, new[] { -757.0, 1901.0 }, new[] { -899.0, 1843.0 }, new[] { -989.0, 1699.0 },
                    new[] { -1147.0, 1651.0 }, new[] { -1311.0, 1617.0 }, new[] { -1481.0, 1615.0 }, new[] { -1631.0, 1689.0 }, new[] { -1795.0, 1707.0 }, new[] { -1913.0, 1583.0 },
                    new[] { -2029.0, 1453.0 }, new[] { -2035.0, 1285.0 }, new[] { -1993.0, 1123.0 }, new[] { -1919.0, 973.0 }, new[] { -1857.0, 819.0 }, new[] { -1799.0, 663.0 },
                    new[] { -1693.0, 525.0 }, new[] { -1645.0, 371.0 }, new[] { -1713.0, 223.0 }, new[] { -1875.0, 179.0 }, new[] { -2051.0, 169.0 }, new[] { -2181.0, 79.0 },
                    new[] { -2183.0, -85.0 }, new[] { -2053.0, -177.0 }, new[] { -1895.0, -219.0 }, new[] { -1731.0, -251.0 }, new[] { -1683.0, -411.0 }, new[] { -1685.0, -589.0 },
                    new[] { -1647.0, -751.0 }, new[] { -1701.0, -909.0 }, new[] { -1867.0, -929.0 }, new[] { -2037.0, -923.0 }, new[] { -2061.0, -1075.0 }, new[] { -1961.0, -1201.0 },
                    new[] { -1815.0, -1281.0 }, new[] { -1677.0, -1379.0 }, new[] { -1715.0, -1535.0 }, new[] { -1847.0, -1643.0 }, new[] { -1917.0, -1793.0 }, new[] { -1979.0, -1949.0 },
                    new[] { -2107.0, -2061.0 }, new[] { -2277.0, -2077.0 }, new[] { -2417.0, -2173.0 }, new[] { -2469.0, -2331.0 }, new[] { -2371.0, -2473.0 }, new[] { -2243.0, -2587.0 },
                    new[] { -2079.0, -2569.0 }, new[] { -1963.0, -2443.0 }, new[] { -1935.0, -2281.0 }, new[] { -1859.0, -2133.0 }, new[] { -1765.0, -1991.0 }, new[] { -1697.0, -1841.0 },
                    new[] { -1585.0, -1709.0 }, new[] { -1503.0, -1563.0 }, new[] { -1461.0, -1401.0 }, new[] { -1449.0, -1227.0 }, new[] { -1349.0, -1117.0 }, new[] { -1309.0, -1259.0 },
                    new[] { -1331.0, -1429.0 }, new[] { -1183.0, -1483.0 }, new[] { -1017.0, -1505.0 }, new[] { -853.0, -1497.0 }, new[] { -707.0, -1417.0 }, new[] { -575.0, -1303.0 },
                    new[] { -455.0, -1173.0 }, new[] { -311.0, -1087.0 }, new[] { -141.0, -1089.0 }, new[] { 23.0, -1129.0 }, new[] { 189.0, -1161.0 }, new[] { 351.0, -1203.0 },
                    new[] { 513.0, -1249.0 }, new[] { 647.0, -1289.0 }
                },
                // the start line on the road beside the paved road, heading east (the owner's second mark); the grid behind it (rows of 4)
                startAt = new[] { 875.0, -1351.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // gates about 550 ft apart along the road from the start line; the last is the finish line (the owner's first mark), 270 ft west of the start
                gates = new[]
                {
                    new[] { 1369.0, -1489.0 }, new[] { 1863.0, -1615.0 }, new[] { 1997.0, -1207.0 }, new[] { 2041.0, -797.0 }, new[] { 2127.0, -461.0 }, new[] { 1639.0, -321.0 },
                    new[] { 1677.0, 85.0 }, new[] { 1935.0, 387.0 }, new[] { 1951.0, 147.0 }, new[] { 2303.0, -109.0 }, new[] { 2413.0, 383.0 }, new[] { 2381.0, 847.0 },
                    new[] { 2467.0, 1303.0 }, new[] { 2281.0, 1743.0 }, new[] { 2221.0, 2215.0 }, new[] { 2061.0, 2513.0 }, new[] { 1569.0, 2377.0 }, new[] { 1043.0, 2419.0 },
                    new[] { 501.0, 2409.0 }, new[] { 59.0, 2147.0 }, new[] { -229.0, 2165.0 }, new[] { -649.0, 1933.0 }, new[] { -1033.0, 1661.0 }, new[] { -1541.0, 1647.0 },
                    new[] { -1965.0, 1523.0 }, new[] { -1955.0, 1045.0 }, new[] { -1739.0, 583.0 }, new[] { -1813.0, 189.0 }, new[] { -2189.0, -31.0 }, new[] { -1765.0, -225.0 },
                    new[] { -1643.0, -715.0 }, new[] { -2011.0, -925.0 }, new[] { -1827.0, -1275.0 }, new[] { -1845.0, -1639.0 }, new[] { -2109.0, -2061.0 }, new[] { -2467.0, -2345.0 },
                    new[] { -2059.0, -2557.0 }, new[] { -1837.0, -2107.0 }, new[] { -1569.0, -1671.0 }, new[] { -1439.0, -1175.0 }, new[] { -1295.0, -1477.0 }, new[] { -793.0, -1459.0 },
                    new[] { -395.0, -1113.0 }, new[] { 111.0, -1145.0 }, new[] { 605.0, -1277.0 }
                },
                // the road's breaks: the junction west of the paved road's dirt road (two pieces), the ford across the south-west creek bed, two holes
                // in the west road's material, the gap at the north-west road's dead end, the hole on the top road; the bridges' decks
                fillPaths = new[]
                {
                    new[] { 1435.0, 2387.0, 1395.0, 2395.0, 14.0 }, new[] { -1.0, 2109.0, -31.0, 2125.0, 14.0 }, new[] { -2001.0, -185.0, -1967.0, -201.0, 14.0 },
                    new[] { -1971.0, -929.0, -2015.0, -923.0, 14.0 }, new[] { -1629.0, -1765.0, -1585.0, -1699.0, 14.0 }, new[] { -389.0, -1113.0, -347.0, -1097.0, 14.0 },
                    new[] { -345.0, -1095.0, -287.0, -1075.0, 14.0 },
                    // the two covered bridges' decks (their axes, 25.6 ft between the walls): the small one over the west lobe's creek, the large
                    // one at the north-west corner (Untamed CoveredBridge_Smaller 4748154 / CoveredBridge_larger 4748081, axes +- 68 ft)
                    new[] { -2180.4, -80.0, -2180.4, 56.0, 12.0 }, new[] { -1919.9, 1570.5, -2012.7, 1471.1, 12.0 }
                },
                // (the row above's first build: under the small bridge the road material runs 9-19 ft off the bridge's axis, the line followed it and the AI rode
                // into the bridge's west wall: 51 crash resets there in 12 riders) the centre line runs down both bridges' axes and the edges stop 6 ft out (the walls' inner faces are 12.8 ft out; at 11 ft the AI still rode 10-11 ft off the axis into them)
                pinPaths = new[] { new[] { -2180.4, -80.0, -2180.4, 56.0, 6.0 }, new[] { -1919.9, 1570.5, -2012.7, 1471.1, 6.0 } },
                // (the row above's first builds: riders reached the large bridge at ~47 ft/s out of the corner at its south-west portal, 25 ft off its axis, and hit
                // the portal post) the AI at most 28 ft/s within 110 / 90 ft of the small / large bridge's middle (their decks are 127 ft long), braking before them
                // (splitoak-run-water: with the brook drawn) the road fords it above the south-west pond, (-1600, -1715) - (-1655, -1800), through
                // 2 - 3 ft of water (level 123.3 - 123.7 ft over ground 120.2 - 121.5): riders reaching it at ~53 ft/s crashed (11 crash resets in
                // 12 riders on the right run); this way round the climb out of it (north-east, 1 - 2 ft of water) is where riders stalled: at
                // 28 ft/s one rider wrecked there 9 times, at 22 ft/s 74 crash resets; at 38 ft/s none (45 resets in all, 46 before the water)
                slowZones = new[] { new[] { -2180.4, -12.0, 110.0, 28.0 }, new[] { -1966.3, 1520.8, 90.0, 28.0 }, new[] { -1627.0, -1757.0, 100.0, 38.0 } },
                // (the row above's first builds: riders fell through the small bridge's converted deck, a 2 ft collision box, into the creek bed and stalled on it)
                // both decks carried by the heightfield: raised to the deck's top (Untamed -27.0 / -0.6 ft) over the deck's length and 26 ft each side (at
                // 17 ft, the deck's own half width, riders who drifted wide on the render-only bridge dropped off the strip's edge into the creek)
                hfDecks = new[] { new[] { -2180.4, -75.5, -2180.4, 51.0, 26.0, -27.0 }, new[] { -1923.2, 1567.0, -2009.7, 1474.2, 26.0, -0.6 } },
                gateFlags = new GateFlags { outsideFt = 10.0 },
                gateMarginFt = 12.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0, offtrackFt = 30.0,
                // the paved road and the supermoto pavement drawn with Untamed's own textures (the national look has no pavement layer)
                partMaterials = new[] { "SO_Road01", "SO_SMPavement" },
                // the yellow stakes along both edges, 3 m (10 ft) outside the road's edge, 40 ft apart (10 ft across the junctions' mouths), as Pine Lakes' lake road
                edgeMarkers = new EdgeMarkers { model = "GL_Pillon", spacingFt = 40.0, offsetFt = 10.0, mouthSpacingFt = 10.0, boundaryOutsideFt = 2.0, gateBackFt = 100.0, gateAheadFt = 20.0, finishClearFt = 20.0 },
                offtrackDelayS = 0.5,
            },
            new Row
            {
                // (greenfield-trail-waypoint, 2026-12-01) Greenfield Trail as a waypoint race, built as Pine Lakes Lake Road: Greenfield's off-road trail
                // (GF_Trail) end to end, from its south-west trailhead on the dirt road round the outside of the national track, along its long
                // north-west arm, round the north-east loops (the north loop, the north-east arm, the south lobe, back along the wavy arm) and down
                // its east side to its south-east trailhead on the same dirt road. No stretch of trail is ridden twice; the hook west of the
                // national, the inner arc, the north loop's chord and the short links between the arms are left out (pylons across their mouths)
                key = "greenfield-trail-wp", runWhat = "Greenfield's off-road trail end to end, from the south-west trailhead on the dirt road up round the national track, along the north-west arm, round the north-east loops and down the east side to the south-east trailhead", kind = KIND_WAYPOINT, line = LINE_GUIDE, closed = false, materials = new[] { "GF_Trail" }, template = "Greenfield_WORLD-sm.tdf07",
                // the trail is 18-40 ft wide: the edge march stops 34 ft out (junctions, as the national); gaps up to 16 ft filled (the trail
                // material breaks at three joins, filled one by one as well: fillPaths)
                clipBox = new[] { -880.0, 2660.0, -1860.0, 1470.0 }, maxHalfFt = 34.0, closeFt = 8.0,
                // guide points (Untamed x, z) about 180 ft apart along the trail, traced on the free ride world's ground map (the first is the chute's
                // back at the south-west trailhead, the last the south-east trailhead)
                guide = new[]
                {
                    new[] { 93.0, -1769.0 }, new[] { -33.0, -1639.0 }, new[] { -165.0, -1525.0 }, new[] { -309.0, -1441.0 }, new[] { -445.0, -1331.0 }, new[] { -547.0, -1193.0 },
                    new[] { -619.0, -1043.0 }, new[] { -697.0, -895.0 }, new[] { -777.0, -749.0 }, new[] { -793.0, -577.0 }, new[] { -699.0, -441.0 }, new[] { -583.0, -309.0 },
                    new[] { -451.0, -193.0 }, new[] { -315.0, -91.0 }, new[] { -171.0, -7.0 }, new[] { -17.0, 55.0 }, new[] { 131.0, 131.0 }, new[] { 285.0, 193.0 },
                    new[] { 447.0, 239.0 }, new[] { 613.0, 273.0 }, new[] { 765.0, 339.0 }, new[] { 899.0, 449.0 }, new[] { 1035.0, 559.0 }, new[] { 1177.0, 653.0 },
                    new[] { 1333.0, 709.0 }, new[] { 1509.0, 715.0 }, new[] { 1683.0, 725.0 }, new[] { 1767.0, 869.0 }, new[] { 1789.0, 1039.0 }, new[] { 1865.0, 1189.0 },
                    new[] { 1981.0, 1303.0 }, new[] { 2127.0, 1379.0 }, new[] { 2301.0, 1391.0 }, new[] { 2461.0, 1341.0 }, new[] { 2561.0, 1201.0 }, new[] { 2473.0, 1059.0 },
                    new[] { 2373.0, 921.0 }, new[] { 2459.0, 775.0 }, new[] { 2559.0, 637.0 }, new[] { 2559.0, 469.0 }, new[] { 2459.0, 335.0 }, new[] { 2339.0, 213.0 },
                    new[] { 2305.0, 47.0 }, new[] { 2187.0, -35.0 }, new[] { 2035.0, 33.0 }, new[] { 2033.0, 207.0 }, new[] { 2109.0, 357.0 }, new[] { 2185.0, 505.0 },
                    new[] { 2063.0, 471.0 }, new[] { 1911.0, 399.0 }, new[] { 1759.0, 449.0 }, new[] { 1627.0, 553.0 }, new[] { 1507.0, 453.0 }, new[] { 1559.0, 301.0 },
                    new[] { 1635.0, 151.0 }, new[] { 1727.0, 9.0 }, new[] { 1767.0, -153.0 }, new[] { 1693.0, -301.0 }, new[] { 1563.0, -423.0 }, new[] { 1497.0, -559.0 },
                    new[] { 1479.0, -731.0 }, new[] { 1451.0, -899.0 }, new[] { 1395.0, -1057.0 }, new[] { 1303.0, -1199.0 }, new[] { 1299.0, -1367.0 }, new[] { 1269.0, -1525.0 },
                    new[] { 1235.0, -1559.0 }
                },
                // the start line 125 ft up the trail from the south-west trailhead, heading north-west; the grid behind it (rows of 5)
                startAt = new[] { 5.0, -1677.0 }, gridBackFt = 40.0, chuteAheadFt = 30.0,
                // 25 gates about 450 ft apart, each 120 ft or more from a junction's centre; the last is the finish line, 170 ft before the south-east trailhead
                gates = new[]
                {
                    new[] { -343.0, -1415.0 }, new[] { -607.0, -1073.0 }, new[] { -795.0, -673.0 }, new[] { -587.0, -313.0 }, new[] { -257.0, -57.0 }, new[] { 163.0, 135.0 },
                    new[] { 543.0, 255.0 }, new[] { 873.0, 435.0 }, new[] { 1263.0, 709.0 }, new[] { 1703.0, 741.0 }, new[] { 1853.0, 1141.0 }, new[] { 2167.0, 1389.0 },
                    new[] { 2543.0, 1235.0 }, new[] { 2421.0, 985.0 }, new[] { 2565.0, 505.0 }, new[] { 2315.0, 155.0 }, new[] { 2053.0, 13.0 }, new[] { 2149.0, 413.0 },
                    new[] { 1917.0, 401.0 }, new[] { 1587.0, 551.0 }, new[] { 1645.0, 135.0 }, new[] { 1729.0, -265.0 }, new[] { 1491.0, -607.0 }, new[] { 1413.0, -1017.0 },
                    new[] { 1307.0, -1417.0 }
                },
                // the three breaks in the trail material (a hook's mouth, the east arm's top and its foot), 14 ft half width
                fillPaths = new[]
                {
                    new[] { -695.0, -437.0, -683.0, -409.0, 14.0 }, new[] { 1499.0, 409.0, 1517.0, 379.0, 14.0 }, new[] { 1539.0, -437.0, 1511.0, -445.0, 14.0 }
                },
                // the gate flags at the pylons (10 ft past the edge), the triggers out to the boundary (12 ft)
                gateFlags = new GateFlags { outsideFt = 10.0 },
                gateMarginFt = 12.0, pieceAfterFt = 20.0, pieceChunkFt = 120.0,
                brakeFtS2 = 12.0, bendALat = 20.0, bendFloorFtS = 30.0, offtrackFt = 30.0,
                // (the first builds, 12 riders: 15 resets, then 9) the AI at most 60 ft/s within 130 ft of the bend at the foot of the 30 % descent past the
                // first gate (it came down at ~95 ft/s and ran wide of the boundary: 8 off-track resets); 45 ft/s within 90 ft of the north-east arm's
                // sharp left bend (at ~70 ft/s it climbed the bank outside: 3 crashes); 50 ft/s within 110 ft of the crest on the south lobe's west
                // side (at ~76 ft/s it flew the drop after it: 3 resets); 55 ft/s within 100 ft of the east arm's bend south-west past its
                // 22nd gate (at 75 % map scale 5 of 15 off-track resets there); braking before each
                slowZones = new[] { new[] { -430.0, -1350.0, 130.0, 60.0 }, new[] { 2580.0, 610.0, 90.0, 45.0 }, new[] { 2090.0, 320.0, 110.0, 50.0 }, new[] { 1695.0, -310.0, 100.0, 55.0 } },
                // the highways in the square drawn with Untamed's own texture (the national's)
                partMaterials = new[] { "GF_Highway01" },
                // the yellow stakes as Pine Lakes Lake Road: 10 ft (3 m) outside both edges, 40 ft apart, 10 ft apart across the junctions' mouths, the
                // boundary 2 ft past them; none on the grid or within 20 ft of the finish
                edgeMarkers = new EdgeMarkers { model = "GL_Pillon", spacingFt = 40.0, offsetFt = 10.0, mouthSpacingFt = 10.0, boundaryOutsideFt = 2.0, gateBackFt = 100.0, gateAheadFt = 20.0, finishClearFt = 20.0 },
                // very strict: half a second outside the boundary and the rider is put back on the trail where they left it (the core's WAYPOINT OFF TRACK)
                offtrackDelayS = 0.5,
            },
            // (compound-race, 2026-12-08) the owner's race round Untamed's loading compound (UI_Indoor), drawn on its top-down map: the start in
            // the top lane facing west, left round the north-west berm and down the outer left lane, A eastbound over its small bumps, the hairpin
            // into B westbound over the big double (the finish), up the inner left lane, the rollers (C / D) eastbound, the hairpin into the
            // rhythm lane (E) westbound and round the north-west berm down the outer lane again (UxAuthored.Path.cs; 2026-12-08 the owner: the
            // first lay ran the other way, "simply reverse the track direction on both, the start is correct"). Lane centres measured on the
            // compound's ground grid: top lane z 236.5, E 166.5, C / D 77.5, B -155, A -213; outer left lane x -462, inner -392. Tuned on
            // headless AI races (12 riders, 3 laps):
            // - the gate stands on the flat apron east of the lanes (x 380): its 16 lanes need ~68 ft (pathGateHalfFt), and at x 320 the 30 s
            //   board (60 ft to the gate's left) stood in version 2's east turn;
            // - the B / A hairpin rides the east berm's face (apex x 185, 7 ft up; the crest is at x ~192), 21 ft further east than first laid;
            // - the AI takes the double's lip at most 50 ft/s (slowZones): its back side is a 25 ft landing, and at 65-80 ft/s the AI flew
            //   ~150 ft to flat ground and crashed in the hairpin; and the north-west turn at most 45 ft/s: with its outside boundary out on the
            //   berm's crest (x ~-508) the AI swung up the berm at ~60 ft/s and flew over it (26 resets there in one race);
            // - the E / C-D hairpin rides the berm round E's east end (apex x 250; the crest arcs from (230, 190) to (276, 140)): with the
            //   apex at x 236.5 the AI ran wide into it
            new Row
            {
                key = "compound-race", line = LINE_PATH, template = PATH_TEMPLATE,
                pathLap = new[]
                {
                    new[] { -462.0, 166.5, 75.0 }, new[] { -462.0, -213.0, 32.0 }, new[] { 185.0, -213.0, 29.0 }, new[] { 185.0, -155.0, 29.0 },
                    new[] { -392.0, -155.0, 30.0 }, new[] { -392.0, 77.5, 30.0 }, new[] { 250.0, 77.5, 44.5 }, new[] { 250.0, 166.5, 44.5 },
                },
                // the chute: west along the top lane from behind the gate, left round the north-west berm, down the outer left lane (the merge =
                // lap node 0, where E's westbound lap joins it). (2026-12-09) the north-west turn's radius 75 ft (was 30.5): the owner's boundary
                // cuts its inside ~85 ft in, and a lap segment stays convex only while the inner half width is below the radius
                pathChute = new[] { new[] { 440.0, 236.5, 0.0 }, new[] { -462.0, 236.5, 35.0 }, new[] { -462.0, 80.0, 0.0 } },
                gateAt = new[] { 380.0, 236.5 }, gridBackFt = 30.0,
                // the finish on the big double's take-off lip (B, x -2)
                finishAt = new[] { 0.0, -155.0 },
                // a 40 ft corridor: the lanes are 47-75 ft wide between their walls; the stakes 3 ft outside it stay on the lane's floor. The
                // chute 47 ft (the top lane is 49 ft), 76 ft round the gate on the flat apron east of the top lane
                pathHalfFt = 20.0, pathChuteHalfFt = 23.5, pathGateHalfFt = 38.0, pathGateTaperFt = 60.0, pathGateHoldFt = 120.0,
                // the AI over the double's lip (B, x -5) at most 50 ft/s: it lands ~x 85, 100 ft before the hairpin (at 65-80 it landed at it);
                // over A's middle hump (x 6, westbound) at most 40: at 50 it landed on the next hump's face (x -66) and the pack piled up there
                // (tuned on the first lay, the other way round; kept on the reversed lap: 11 / 11 finished, 0.18 / 0.55 crashes a rider)
                slowZones = new[] { new[] { -15.0, -155.0, 40.0, 50.0 }, new[] { 19.0, -213.0, 20.0, 40.0 }, new[] { -470.0, 140.0, 45.0, 45.0 }, new[] { 240.0, 100.0, 30.0, 44.0 }, new[] { 180.0, -190.0, 30.0, 40.0 } }, brakeFtS2 = 20.0,
                offtrackFt = 30.0, watchWindowS = 8.0, watchMinFt = 13.0,
                // (2026-12-14, the owner: "use tuff blocks instead of the yellow pylons", as the stock Reflex tracks place theirs) the stakes
                // below (pylonFixed) laid as walls of stock tuff blocks: stakes at most 40 ft apart are one wall (the rows are ~26 ft apart, 38 ft
                // round the A / B hairpin's outside; the 52 ft gaps at the finish and the gaps round the start stay open), a block every <= 11.5 ft along it (UxAuthored.Markers.cs BlockWalls)
                edgeMarkers = new EdgeMarkers { model = "GL_HayBale_Double", spacingFt = 25.0, offsetFt = 3.0, mouthSpacingFt = 6.0, boundaryOutsideFt = 2.0, gateBackFt = 40.0, gateAheadFt = 15.0, finishClearFt = 15.0, blockChainFt = 40.0, blockPitchFt = 11.5,
                    // the straight walls: their blocks stay on the line (no sideways slide): the bottom lane's south wall, E's south row, B's north row (2026-12-14)
                    blockStraight = new[] { new[] { -370.0, -250.0, 160.0, -241.0 }, new[] { -290.0, 141.0, 160.0, 146.0 }, new[] { -300.0, -119.0, 119.0, -115.0 } } },
                // (the owner's first ride, 2026-12-08) the corridor out to the obstacles' own edges: the rollers (C / D) eastbound between the
                // light strips at z ~28 and ~128 (left = north; from x -300, clear of the north-west turn's boundary); the inner left lane's jumps (x -412..-352) to their east edge (right)
                // the hairpin round E's east end out to the berm's top (crest ~72 ft from the turn's centre (205.5, 122); right = outside); E's
                // west end widened south (left) into the inside of the north-west turn; (2026-12-14, the owner: "adjust the race boundary so that
                // riders are not reset") E's south edge at the full 20 ft again (the 14 ft shave off the hairpin's exit is gone) out to its straight
                // row of blocks (z 143.5) and the rounded cap at the ridge's end
                pathWiden = new[]
                {
                    new[] { -300.0, 60.0, 205.0, 95.0, 48.0, 46.0 }, new[] { -410.0, -125.0, -375.0, 45.0, 0.0, 37.0 },
                    new[] { 205.0, 110.0, 262.0, 170.0, 0.0, 25.0 }, new[] { -440.0, 150.0, -330.0, 180.0, 32.0, 0.0 },
                },
                // (the owner's drawings on the top-down map, 2026-12-09) the race boundary drawn as lines:
                // - outside (right) along x ~-508 beyond the north-west berm's crest, down the west wall and round the south-west turn's outside
                //   to the bottom lane's south edge (x -360);
                // - inside (left) from E's south edge (-344, 132) across the bowl to the ridge's top (-415, 33), down the ridge (x -416) and
                //   across to the A / B ridge's west tip (-352, -190): the outer lane's east, the bottom lane's north and A / B's south-west turn's
                //   outside boundary;
                // - the start chute's west side (right) on the same outside line, below its turn;
                // - C / D's north edge west of x -300 at z ~125 (left, E's south side too: the two lanes open into each other there);
                // - the chamfers inside the inner lane's two turns (right, not tapered): (-300, 28)..(-354, 8) and (-352, -88)..(-313, -131);
                // - the hairpins' ridges end at x 188 (E / C-D: E's south side down to C-D's north edge) and x 118 (A / B: the bottom lane's
                //   north side up to A / B's south edge): the ridges' ends are the fans' points below (pathTurnFill; the owner's lines, 2026-12-09)
                pathBounds = new[]
                {
                    new[] { -1.0, -480.0, 238.0, -488.0, 226.0, -495.0, 211.0, -500.0, 195.0, -503.0, 180.0, -506.0, 166.0, -508.0, 150.0, -508.0, 120.0,
                            -507.0, 105.0, -506.0, 90.0, -507.0, 70.0, -508.0, 40.0, -510.0, 10.0, -511.0, -20.0, -511.0, -60.0, -513.0, -100.0, -513.0, -137.0,
                            -511.0, -161.0, -507.0, -185.0, -502.0, -199.0, -495.0, -214.0, -488.0, -228.0, -482.0, -233.0, -474.0, -237.0, -459.0, -241.0,
                            -444.0, -244.0, -395.0, -247.5, -300.0, -248.5, -170.0, -248.0, -140.0, -246.0, 60.0, -246.0, 75.0, -248.0,
                            145.0, -248.0 },
                    new[] { 1.0, -344.0, 132.0, -353.0, 126.0, -363.0, 119.0, -373.0, 112.0, -383.0, 106.0, -391.0, 97.0, -396.0, 88.0, -401.0, 81.0,
                            -406.0, 75.0, -410.0, 68.0, -413.0, 61.0, -415.0, 55.0, -416.0, 46.0, -416.0, 33.0, -416.0, -131.0, -405.0, -157.0, -394.0, -168.0,
                            -381.0, -176.0, -366.0, -181.0, -352.0, -190.0 },
                    new[] { -1.0, -488.0, 226.0, -495.0, 211.0, -500.0, 195.0, -503.0, 180.0, -506.0, 166.0, -508.0, 150.0, -508.0, 120.0, -507.0, 105.0,
                            -506.0, 90.0, -507.0, 70.0, -508.0, 40.0 },
                    new[] { 1.0, -358.0, 124.0, -339.0, 124.0, -324.0, 127.0, -308.0, 128.0, -296.0, 130.5 },
                    new[] { -2.0, -298.0, 28.5, -308.0, 28.0, -323.0, 25.0, -338.0, 20.0, -354.0, 8.0 },
                    new[] { -2.0, -352.0, -88.0, -344.0, -96.0, -334.0, -108.0, -325.0, -120.0, -312.0, -131.0 },
                    // (the owner's screenshot, 2026-12-09) a pocket off the track inside the south-west turn, before the whoops: the outer
                    // lane's inside bulges out from the berm's foot between the stakes at (-402, -160) and (-379, -175)
                    new[] { 2.0, -405.0, -157.0, -409.0, -167.0, -414.0, -173.0, -407.0, -178.0, -396.0, -181.0, -384.0, -180.0, -379.0, -176.0 },
                    // (2026-12-14, the owner: the final corner's blocks on the berm's top, "change the race boundary to match") round the A / B
                    // hairpin's outside (right, fixed) 2 ft behind its blocks: from the bottom lane's south edge up over the berm's top to the z -132 row
                    new[] { -2.0, 140.0, -248.0, 154.0, -247.8, 160.8, -242.9, 165.3, -238.7, 173.3, -233.6, 180.3, -228.3, 186.6, -222.4, 191.5, -215.8,
                            195.5, -208.8, 198.7, -201.5, 200.7, -193.9, 201.3, -186.0, 200.7, -178.1, 198.7, -170.5, 195.5, -163.1, 191.5, -156.2,
                            186.3, -149.8, 180.3, -144.0, 173.2, -138.8, 165.1, -133.9, 154.0, -130.0, 140.0, -130.0 },
                    // (2026-12-14) B's north edge (right, the off-track boundary only: the AI keeps its 20 ft lane) 2 ft beyond its blocks: off
                    // the hairpin's berm onto the straight at z -115, west to the chamfer inside the inner lane's lower turn
                    new[] { -3.0, 173.6, -139.0, 165.8, -134.2, 157.0, -129.3, 144.3, -121.9, 136.2, -118.1, 127.4, -115.8, 118.5, -115.0, -295.0, -115.0,
                            -322.0, -120.0 },
                },
                pathBoundsAt = new[]
                {
                    null, null,
                    new[] { -520.0, 60.0, -440.0, 205.0, 2.0 },
                    new[] { -400.0, 60.0, -290.0, 175.0, 1.0 },
                    null, null,
                    new[] { -470.0, -220.0, -378.0, -158.0, 1.0 },
                    new[] { 130.0, -260.0, 240.0, -120.0, 1.0 },
                    new[] { -330.0, -175.0, 200.0, -125.0, 1.0 },
                },
                // no stakes on the berm's top round E's east end (the owner: "remove these two pylons"; the berm is the boundary there); (the
                // owner's map, 2026-12-09) none on the ridge between the outer and the inner left lane (the outer lane's east edge, x -439, from
                // the north-west turn to the south-west one), on E's south edge at the north-west turn, at the tips of both hairpins (E / C-D at
                // x ~215, A / B at x ~150) and at the top of the inner lane (x -352, z 26); (2026-12-09) none on the chute's first ~75 ft past the gate (x 205-280) so the start funnels freely
                pylonSkip = new[]
                {
                    new[] { 225.0, 135.0, 285.0, 186.0 }, new[] { -445.0, -195.0, -430.0, 100.0 }, new[] { -428.0, 126.0, -392.0, 137.0 },
                    new[] { 205.0, 135.0, 222.0, 148.0 }, new[] { 140.0, -195.0, 165.0, -172.0 }, new[] { -357.0, 20.0, -347.0, 31.0 }, new[] { -495.0, 125.0, -482.0, 142.0 }, new[] { 205.0, 185.0, 400.0, 290.0 },
                },
                // (the owner's map, 2026-12-09) the stakes fixed: the ones laid until then (edgeMarkers, the skip boxes above) less the 19 no
                // longer on the boundary; the boundary lines drawn that day carry none; (later that day) the bottom lane's south row out
                // with its boundary (2 ft inside it), the one past the E / C-D ridge's end (195.5, 128.5) gone
                // the inside of five turns a fan to one point on the drawn boundary (the owner, 2026-12-09: no boundary sticking out): the
                // south-west and the inner lane's two turns (where the straights' corridors meet the line) and the hairpins' tips (on the
                // lines between the lanes, the ridges end at x 188 and x 118)
                pathTurnFill = new[]
                {
                    -414.0, -173.0, -470.0, -220.0, -414.0, -175.0,
                    -339.0, -102.0, -400.0, -160.0, -340.0, -102.0,
                    -351.0, 10.0, -400.0, 9.0, -352.0, 80.0,
                    188.0, 136.0, 178.0, 60.0, 260.0, 175.0,
                    117.0, -184.0, 112.0, -220.0, 200.0, -150.0,
                },
                pylonFixed = new[]
                {
                    -411.0, -166.5, -415.5, -174.0, -403.0, -180.5, -390.0, -182.5,
                    -417.6, 49.7, -418.0, 23.9, -418.0, -2.0, -418.0, -27.8, -418.0, -53.7, -418.0, -79.6, -418.0, -105.4, -418.0, -131.3,
                    -354.0, -190.0, -328.0, -190.0, -302.0, -190.0, -276.0, -190.0, -250.0, -190.0, -224.0, -190.0, -198.0, -190.0, -172.0, -190.0,
                    -146.0, -190.0, -120.0, -190.0, -94.0, -190.0, -68.0, -190.0, -42.0, -190.0, -16.0, -190.0, 10.0, -190.0, 36.0, -190.0,
                    62.0, -190.0, 88.0, -190.0, 114.0, -190.0, 114.0, -178.0, 88.0, -178.0, 62.0, -178.0, 36.0, -178.0, -16.0, -178.0,
                    -42.0, -178.0, -68.0, -178.0, -94.0, -178.0, -120.0, -178.0, -146.0, -178.0, -172.0, -178.0, -198.0, -178.0, -224.0, -178.0,
                    -250.0, -178.0, -276.0, -178.0, -302.0, -178.0, -328.0, -178.0, -354.0, -178.0, -379.0, -175.2, -401.7, -159.8,
                    -298.1, 128.5, -272.1, 128.5, -246.1, 128.5, -220.1, 128.5, -194.1, 128.5, -168.2, 128.5, -142.2, 128.5,
                    -116.2, 128.5, -90.2, 128.5, -64.3, 128.5, -38.3, 128.5, -12.3, 128.5, 13.7, 128.5, 39.6, 128.5, 65.6, 128.5,
                    // (2026-12-14, the owner: "more rounded", the second row "all in a straight line") the E / C-D ridge's end a half circle
                    // (centre (178, 136), radius 7.5) from C-D's row (z 128.5) round to E's row, straight at z 143.5 from there on
                    91.6, 128.5, 117.6, 128.5, 143.6, 128.5, 169.5, 128.5, 178.0, 128.5, 183.3, 130.7, 185.5, 136.0, 183.3, 141.3, 178.0, 143.5, 151.6, 143.5, 127.7, 143.5,
                    101.8, 143.5, 75.8, 143.5, 49.9, 143.5, 24.0, 143.5, -2.0, 143.5, -27.9, 143.5, -53.8, 143.5, -79.8, 143.5,
                    -105.7, 143.5, -131.6, 143.5, -157.6, 143.5, -183.5, 143.5, -209.4, 143.5, -235.4, 143.5, -261.3, 143.5, -287.3, 143.5,
                    // (2026-12-14, the owner: "connect these blue track blocks all the way to the white ones", the two lone stakes off the inner
                    // lane's turn at (-406.7, 69.6) and (-381.8, 105.9) gone) E's south row on round the bowl, 2 ft inside the drawn boundary (the
                    // track side, north-west), to the x -418 column's first stake (-417.6, 49.7: both walls end on it, so their blocks meet)
                    -311.2, 139.5, -333.1, 131.5, -355.1, 125.8, -364.1, 120.6, -374.1, 113.7, -384.3, 107.5, -392.6, 98.2, -397.7, 89.1,
                    -402.6, 82.2, -407.6, 76.1, -411.8, 68.9, -414.9, 61.7, -417.0, 55.4, -417.6, 49.7,
                    -505.0, 65.6, -506.0, 39.8, -508.0, 13.9, -508.7, -11.9, -509.0, -37.8,
                    -509.0, -63.6, -509.0, -89.5, -509.0, -115.4,
                    // (2026-12-14, the owner: the bottom lane's south wall straight, from its first block on to the corner) one line at z -245.8,
                    // x -366 .. 154; (later that day: "lining the top of the riding berm ... just like stock Reflex supercross tracks") then up
                    // onto the A / B hairpin's berm and round it 1 ft behind its crest (centre (156, -186), crest 42 ft out at the apex); (the
                    // owner, later: "move this line to the right, straight with the boundary that divides the two sections") off the berm's end
                    // in a 50 ft bend onto B's north edge, one straight line at z -117 where B's obstacles end and the infield's begin (their
                    // slopes meet at z -113 .. -121), in place of the row at z -132
                    -366.0, -245.8, -340.0, -245.8, -314.0, -245.8, -288.0, -245.8, -262.0, -245.8,
                    -236.0, -245.8, -210.0, -245.8, -184.0, -245.8, -158.0, -245.8, -132.0, -245.8, -106.0, -245.8, -80.0, -245.8, -54.0, -245.8,
                    -28.0, -245.8, -2.0, -245.8, 24.0, -245.8, 50.0, -245.8, 76.0, -245.8, 102.0, -245.8, 128.0, -245.8, 154.0, -245.8,
                    165.0, -236.8, 172.6, -231.7, 179.3, -226.5, 185.3, -220.8, 190.0, -214.6, 193.7, -207.8, 196.8, -200.8, 198.8, -193.5,
                    199.3, -186.0, 198.8, -178.5, 196.8, -171.2, 193.8, -164.1, 189.9, -157.5, 185.0, -151.3, 179.3, -145.8, 172.5, -140.7,
                    164.8, -135.9, 156.0, -131.0, 143.4, -123.7, 135.5, -120.0, 127.1, -117.8, 118.4, -117.0, 102.0, -117.0,
                    76.0, -117.0, 50.0, -117.0, 24.0, -117.0, -28.0, -117.0, -54.0, -117.0, -80.0, -117.0, -106.0, -117.0, -132.0, -117.0,
                    -158.0, -117.0, -184.0, -117.0, -210.0, -117.0, -236.0, -117.0, -262.0, -117.0, -288.0, -117.0, -352.0, -93.3, -352.0, -67.5,
                    -352.0, -41.7, -352.0, -15.9, -352.0, 9.8,
                    // (2026-12-14, the owner: "track blocks that connect here ... that outline the race boundary") the inner lane's top turn: the
                    // x -352 column on along its chamfer (pathBounds (-298, 28.5)..(-354, 8)), 2 ft inside it, to the z 28.5 row
                    -339.0, 21.8, -323.5, 26.9, -308.3, 29.5, -298.1, 28.5, -272.1, 28.5, -246.1, 28.5, -220.1, 28.5, -194.1, 28.5,
                    -168.2, 28.5, -142.2, 28.5, -116.2, 28.5, -90.2, 28.5, -64.3, 28.5, -38.3, 28.5, -12.3, 28.5, 13.7, 28.5,
                    39.6, 28.5, 65.6, 28.5, 91.6, 28.5, 117.6, 28.5, 143.6, 28.5, 169.5, 28.5, 195.5, 28.5, 216.9, 37.9,
                    254.3, 75.4, 270.6, 94.2, 277.9, 118.7, 193.5, 191.2, 167.6, 189.5, 141.7, 189.5, 115.7, 189.5, 89.8, 189.5,
                    63.9, 189.5, 37.9, 189.5, 12.0, 189.5, -13.9, 189.5, -39.9, 189.5, -65.8, 189.5, -91.7, 189.5, -117.7, 189.5,
                    -143.6, 189.5, -169.6, 189.5, -195.5, 189.5, -221.4, 189.5, -247.4, 189.5, -273.3, 189.5, -299.2, 189.5, -325.2, 189.5,
                    -351.1, 189.5, -377.0, 189.5, -402.6, 188.3, -427.8, 204.7, -481.9, 226.6, -503.9, 160.4, -506.5, 138.2, -507.7, 114.3,
                    -504.1, 89.5, 426.0, 195.5, 192.3, 210.0, 166.3, 210.0, 140.3, 210.0, 114.4, 210.0, 88.4, 210.0, 62.4, 210.0,
                    36.5, 210.0, 10.5, 210.0, -15.5, 210.0, -41.4, 210.0, -67.4, 210.0, -93.4, 210.0, -119.4, 210.0, -145.3, 210.0,
                    -171.3, 210.0, -197.3, 210.0, -223.2, 210.0, -249.2, 210.0, -275.2, 210.0, -301.1, 210.0, -327.1, 210.0, -353.1, 210.0,
                    -379.1, 210.0, -405.0, 210.0, 426.0, 277.5, 192.3, 263.0, 166.3, 263.0, 140.3, 263.0, 114.4, 263.0, 88.4, 263.0,
                    62.4, 263.0, 36.5, 263.0, 10.5, 263.0, -15.5, 263.0, -41.4, 263.0, -67.4, 263.0, -93.4, 263.0, -119.4, 263.0,
                    -145.3, 263.0, -171.3, 263.0, -197.3, 263.0, -223.2, 263.0, -249.2, 263.0, -275.2, 263.0, -301.1, 263.0, -327.1, 263.0,
                    -353.1, 263.0, -379.1, 263.0, -405.0, 263.0, -430.4, 262.9, -456.7, 255.3, -477.2, 237.1,
                },
            },
        };

        /// (waypoint-roads) Row.hfDecks on a heightfield h (S x S, row 0 = max z, values lifted by lift): the terrain stage's grid and again the
        /// shipped DISP after --hf-under-parts (which lowers it again under the creek's terrain parts). Returns the record, or null (every row
        /// without decks: h untouched).
        public static JObj RaiseDecks(UxLevelRow lv, float[] h, int S, double x0, double z1, double res, double lift)
            => RaiseDecks(lv, S, x0, z1, res, lift, i => h[i], (i, v) => h[i] = (float)v);
        public static JObj RaiseDecks(UxLevelRow lv, double[] h, int S, double x0, double z1, double res, double lift)
            => RaiseDecks(lv, S, x0, z1, res, lift, i => h[i], (i, v) => h[i] = v);
        /// (waypoint-roads) The row has bridge decks for the heightfield (Row.hfDecks).
        public static bool HasDecks(UxLevelRow lv) => Find(lv)?.hfDecks != null;
        static JObj RaiseDecks(UxLevelRow lv, int S, double x0, double z1, double res, double lift, Func<int, double> get, Action<int, double> set)
        {
            var whoops = Find(lv)?.hfWhoops;
            if (whoops != null)
            {   // (compound-race) the row's whoops added (the terrain stage only: HasDecks stays false, so the DISP does not add them again)
                var (nw, mw) = AddWhoops(lv, whoops, S, x0, z1, res, get, set);
                return new JObj().Set("whoop_strips", (long)whoops.Length).Set("samples_raised", nw).Set("most_raised_ft", Math.Round(mw, 2))
                    .Set("rule", "UxAuthored.Row.hfWhoops: cosine whoops added to the heightfield");
            }
            var decks = Find(lv)?.hfDecks;
            if (decks == null) return null;
            var (fdx, fdz) = UxCommon.SrcShift(lv); long raised = 0; double most = 0;     // SrcShift: Untamed -> the stage's shifted frame (as the corridor, UxBuildTrack)
            foreach (var d in decks)
            {
                double ax = d[0] + fdx, az = d[1] + fdz, bx = d[2] + fdx, bz = d[3] + fdz, hw = d[4], top = d[5] + lift;
                double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz), ux = dx / len, uz = dz / len;
                int c0 = Math.Max(0, (int)((Math.Min(ax, bx) - hw - x0) / res)), c1 = Math.Min(S - 1, (int)((Math.Max(ax, bx) + hw - x0) / res) + 1);
                int r0 = Math.Max(0, (int)((z1 - Math.Max(az, bz) - hw) / res)), r1 = Math.Min(S - 1, (int)((z1 - Math.Min(az, bz) + hw) / res) + 1);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        double px = x0 + c * res, pz = z1 - r * res, t = (px - ax) * ux + (pz - az) * uz, off = -(px - ax) * uz + (pz - az) * ux;
                        int i = r * S + c; double v = get(i);
                        if (t < 0 || t > len || Math.Abs(off) > hw || v >= top) continue;
                        most = Math.Max(most, top - v); set(i, top); raised++;
                    }
            }
            return new JObj().Set("decks", (long)decks.Length).Set("samples_raised", raised).Set("most_raised_ft", Math.Round(most, 2))
                .Set("rule", "UxAuthored.Row.hfDecks: heightfield samples within each deck's half width raised to the deck's top (never lowered)");
        }

        public static Row Find(UxLevelRow lv)
        {
            if (lv == null || !UxCommon.IsEventTrack(lv)) return null;
            foreach (var r in Rows) if (r.key == lv.shortName) return r;
            return null;
        }
        /// is(lv): an authored track (a Rows row that is also an event course). False for every other row.
        public static bool Is(UxLevelRow lv) => Find(lv) != null;
        /// An authored open run (Row.closed false: a point-to-point waypoint run): its ride path is one chute with no lap, so it takes no national
        /// --ruts bedford default (UxRuts needs a chute and a lap).
        public static bool IsOpenRun(UxLevelRow lv) => Find(lv) is Row r && !r.closed;
        /// The Untamed terrain materials an authored row draws as terrain parts with their own texture (Row.partMaterials); empty for every other row.
        /// A supermoto course (no authored row) names its pavement the same way: UxEvent.PavementParts.
        public static string[] PartMaterials(UxLevelRow lv) => Find(lv)?.partMaterials ?? UxEvent.PavementParts(lv);
        /// The painted pattern an authored row gives an own-texture Untamed texture (Row.paintTextures), else null (every other row and texture).
        public static string PaintTexture(UxLevelRow lv, string texture)
        {
            var p = Find(lv)?.paintTextures;
            if (p == null) return null;
            for (int i = 0; i + 1 < p.Length; i += 2) if (string.Equals(p[i], texture, StringComparison.OrdinalIgnoreCase)) return p[i + 1];
            return null;
        }
        /// The extra entities an authored row brings in (Row.extraEntities), else an empty array.
        public static double[][] ExtraEntities(UxLevelRow lv) => Find(lv)?.extraEntities ?? new double[0][];
        /// The disc has no race line of this name: UxDiscLevel.ReadTdf asks here first.
        public static bool Synthesised(UxLevelRow lv, string file) => Is(lv) && file == lv.tdf;

        // the measuring (ft)
        public const double RASTER_FT = 0.5, RAY_STEP_FT = 0.25, DENSE_FT = 2.0, NODE_FT = 10.0, STRAIGHT_CURV = 1.0 / 2000.0, LINE_PAD_FT = 2.0;
        public const int RAYS = 1440, SMOOTH = 5, CURV_SPAN = 5;
        /// a ray's runs over the surface closer than this are one run (an edge cell missed by the raster; the shape rule's ragged edge)
        public const double RUN_GAP_FT = 2.0;

        /// What the surface gave, in the Untamed frame (no shift, no lift).
        public sealed class Geo
        {
            public byte[] tdf;
            public JObj rec;
            public double[] archMatrix;     // Untamed frame (shifted later with the scene: UxLevel moves the entity in the shifted frame)
            public double g9x, g9y, g9z, g9fx, g9fz;
            public List<(long id, double dx, double dz)> nudges = new List<(long, double, double)>();      // props moved off the pavement (a frame-free delta)
            public Dictionary<long, string> dropOn = new Dictionary<long, string>();
            public UxTrnCol trncol;         // the level's terrain collision (Untamed frame): GroundTop
            public List<double[]> markers;  // (Row.edgeMarkers) the edge markers: Untamed x, ground y, z, yaw deg; null = none
            public List<double[]> corridor; // (Row.offtrackDelayS) a run's off-track corridor per node: Untamed x, z, left / right half width (ft); null = none
            /// The highest terrain collision triangle over Untamed (x, z), or null.
            public double? GroundTop(double x, double z) => trncol == null ? null : TrncolTop(trncol, x, z);                         // entities dropped for standing on the surface (Row.dropOnSurfaceRx)
        }
        static readonly ConditionalWeakTable<UxDiscLevel, Geo> _cache = new ConditionalWeakTable<UxDiscLevel, Geo>();

        public static byte[] Tdf(UxDiscLevel disc, CancellationToken cancel) => (byte[])Get(disc, cancel).tdf.Clone();
        public static Geo Get(UxDiscLevel disc, CancellationToken cancel = default)
        {
            lock (_cache)
            {
                if (_cache.TryGetValue(disc, out var g)) return g;
                g = Build(disc, Find(disc.lv) ?? throw new UxException(disc.lv.shortName + ": not an authored track"), cancel);
                _cache.Add(disc, g);
                return g;
            }
        }

        /// The drop reason of an Untamed entity on an authored row by id (Rows.dropIds), else null. (Entities on the surface: Geo.dropOn.)
        public static string DropReason(UxLevelRow lv, long eid)
        {
            var r = Find(lv);
            if (r == null || r.dropIds == null) return null;
            return Array.IndexOf(r.dropIds, eid) >= 0 ? r.dropReason : null;
        }

        // ================================================================================================ the surface
        sealed class Raster
        {
            public double x0, z1, res; public int W, H; public float[] y;      // NaN = not pavement; row 0 = max z
            public bool In(double x, double z) => !double.IsNaN(Y(x, z));
            public double Y(double x, double z)
            {
                int c = (int)Math.Floor((x - x0) / res), r = (int)Math.Floor((z1 - z) / res);
                return c < 0 || r < 0 || c >= W || r >= H ? double.NaN : y[r * W + c];
            }
        }

        static Geo Build(UxDiscLevel disc, Row row, CancellationToken cancel)
        {
            var lv = disc.lv;
            if (row.line == LINE_PATH) return BuildPath(disc, row, cancel);     // (compound-race) a hand-laid lap and chute (UxAuthored.Path.cs)
            // (a waypoint run, agent pinelakes-road: the open guide line and UxAuthored.Waypoint.cs's -wp writer)
            if (row.kind != KIND_NATIONAL && !(row.kind == KIND_WAYPOINT && row.line == LINE_GUIDE && !row.closed))
                throw new UxException(lv.shortName + ": authored kind '" + row.kind + "' has no line builder (UxAuthored: '" + KIND_NATIONAL + "' laps, '" + KIND_WAYPOINT + "' runs on an open '" + LINE_GUIDE + "' line)");
            if ((UxCommon.EventCourse(lv).kind == UxCommon.WAYPOINT_KIND) != (row.kind == KIND_WAYPOINT))
                throw new UxException(lv.shortName + ": the authored kind '" + row.kind + "' does not match the EventCourses kind " + UxCommon.EventCourse(lv).kind);
            if (row.line != LINE_RING && row.line != LINE_GUIDE)
                throw new UxException(lv.shortName + ": authored line rule '" + row.line + "' is not written yet (UxAuthored: '" + LINE_RING + "' / '" + LINE_GUIDE + "' only)");
            bool guided = row.line == LINE_GUIDE;
            if (guided && (row.guide == null || row.guide.Length < 2)) throw new UxException(lv.shortName + ": the guide rule needs two guide points or more");
            if (guided && row.closed && row.finishAt == null) throw new UxException(lv.shortName + ": a guided lap needs its finishAt (it has no front straight)");
            if (row.materials == null || row.materials.Length == 0) throw new UxException(lv.shortName + ": the authored row names no surface material");
            // the level's terrain (Base's TerrainRSData) and the surface materials' indices in its MaterialList
            UxEntity terr = null; UxEntity arch = null;
            var props = new List<(long id, string name, double x, double z)>(); var propSeen = new HashSet<long>();
            Regex dropRx = row.dropOnSurfaceRx == null ? null : new Regex(row.dropOnSurfaceRx, RegexOptions.CultureInvariant);
            var cands = new List<(long id, string name, string type, double x, double z)>(); var candSeen = new HashSet<long>();
            var ec = UxCommon.EventCourse(lv); var rowSubs = new[] { "Base", ec.champ, ec.exhibition };      // the sub-scenes the row merges (UxLevel)
            foreach (var s in UxXScene.Load(disc.ReadFile("scene", cancel)))
                foreach (var e in s.Entities())
                {
                    if (terr == null && e.type == "TerrainRSData" && s.Short(lv.disc) == "Base") terr = e;
                    if (arch == null && row.archId != 0 && e.Id == row.archId) arch = e;
                    if (row.propOffEdgeFt > 0 && e.type == "PhysicsRSData" && e.Position is double[] pp && propSeen.Add(e.Id) && (row.dropIds == null || Array.IndexOf(row.dropIds, e.Id) < 0)
                        && row.propOffEdgeIds != null && Array.IndexOf(row.propOffEdgeIds, e.Id) >= 0)
                        props.Add((e.Id, e.Name, pp[0], pp[2]));
                    if (dropRx != null && (e.type == "CollisionRSData" || e.type == "PhysicsRSData" || e.type == "ModelRSData") && e.Position is double[] cp
                        && Array.IndexOf(rowSubs, s.Short(lv.disc)) >= 0 && candSeen.Add(e.Id))
                        cands.Add((e.Id, e.Name ?? "", e.type, cp[0], cp[2]));
                }
            if (terr == null) throw new UxException(lv.shortName + ": no TerrainRSData in Base");
            string tAsset = (terr.props.Get("TerrainAsset") as JObj)?.Get("asset") as string ?? throw new UxException(lv.shortName + ": no TerrainAsset");
            string cAsset = (terr.props.Get("TerrainCollisionAsset") as JObj)?.Get("asset") as string ?? throw new UxException(lv.shortName + ": no TerrainCollisionAsset");
            var matIdx = new HashSet<int>(); int mi = 0;
            if (terr.props.Get("MaterialList") is List<object> ml)
                foreach (object mo in ml) { if (Array.IndexOf(row.materials, (mo as JObj)?.Get("asset") as string) >= 0) matIdx.Add(mi); mi++; }
            if (matIdx.Count == 0) throw new UxException(lv.shortName + ": the terrain has no material " + string.Join(" / ", row.materials));
            var T = UxTerrain.ReadTerrain(disc.Read(tAsset, "terrain", cancel));
            var C = UxTerrain.ReadTrncol(disc.Read(cAsset, "trncol", cancel));
            var tm = UxTerrain.CollisionMaterials(T, C);
            var tris = new List<int>();
            for (int t = 0; t < C.ntris; t++) if (matIdx.Contains(tm[t])) tris.Add(t);
            var V = C.verts; var I = C.tris;
            if (row.clipBox != null) tris = ClipTris(tris, V, I, row.clipBox);     // (the guide rule's rows) the surface inside the row's box only
            if (tris.Count == 0) throw new UxException(lv.shortName + ": no collision triangle of " + string.Join(" / ", row.materials));
            double bx0 = double.MaxValue, bx1 = double.MinValue, bz0 = double.MaxValue, bz1 = double.MinValue;
            foreach (int t in tris) for (int k = 0; k < 3; k++) { int v = 3 * I[3 * t + k]; bx0 = Math.Min(bx0, V[v]); bx1 = Math.Max(bx1, V[v]); bz0 = Math.Min(bz0, V[v + 2]); bz1 = Math.Max(bz1, V[v + 2]); }
            cancel.ThrowIfCancellationRequested();

            // the surface raster (RASTER_FT, the highest surface triangle's height under each cell centre)
            var R = new Raster { res = RASTER_FT, x0 = Math.Floor(bx0) - 8, z1 = Math.Ceiling(bz1) + 8 };
            R.W = (int)Math.Ceiling((Math.Ceiling(bx1) + 8 - R.x0) / RASTER_FT); R.H = (int)Math.Ceiling((R.z1 - (Math.Floor(bz0) - 8)) / RASTER_FT);
            R.y = new float[R.W * R.H]; for (int i = 0; i < R.y.Length; i++) R.y[i] = float.NaN;
            double area = 0;
            foreach (int t in tris)
            {
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double ax = V[a], az = V[a + 2], bxx = V[b], bzz = V[b + 2], cx = V[c], cz = V[c + 2];
                double d = (bzz - cz) * (ax - cx) + (cx - bxx) * (az - cz);
                if (Math.Abs(d) < 1e-12) continue;
                area += 0.5 * Math.Abs(d);
                int c0 = Math.Max(0, (int)Math.Floor((Math.Min(ax, Math.Min(bxx, cx)) - R.x0) / RASTER_FT)), c1 = Math.Min(R.W - 1, (int)Math.Floor((Math.Max(ax, Math.Max(bxx, cx)) - R.x0) / RASTER_FT));
                int r0 = Math.Max(0, (int)Math.Floor((R.z1 - Math.Max(az, Math.Max(bzz, cz))) / RASTER_FT)), r1 = Math.Min(R.H - 1, (int)Math.Floor((R.z1 - Math.Min(az, Math.Min(bzz, cz))) / RASTER_FT));
                for (int r = r0; r <= r1; r++)
                    for (int col = c0; col <= c1; col++)
                    {
                        double px = R.x0 + (col + 0.5) * RASTER_FT, pz = R.z1 - (r + 0.5) * RASTER_FT;
                        double w0 = ((bzz - cz) * (px - cx) + (cx - bxx) * (pz - cz)) / d, w1 = ((cz - az) * (px - cx) + (ax - cx) * (pz - cz)) / d, w2 = 1 - w0 - w1;
                        if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                        double y = w0 * V[a + 1] + w1 * V[b + 1] + w2 * V[c + 1];
                        int ix = r * R.W + col;
                        if (float.IsNaN(R.y[ix]) || y > R.y[ix]) R.y[ix] = (float)y;
                    }
            }
            cancel.ThrowIfCancellationRequested();
            if (row.clipBox != null) ClipRaster(R, row.clipBox, ref bx0, ref bx1, ref bz0, ref bz1);

            // the shape rule: the surface opened by a disc and its largest piece kept (other courses on the same material cut away); the box
            // is then the kept piece's
            JObj shapeRec = null;
            if (row.shapeOpenFt > 0)
            {
                shapeRec = OpenLargest(R, row.shapeOpenFt, cancel);
                bx0 = double.MaxValue; bx1 = double.MinValue; bz0 = double.MaxValue; bz1 = double.MinValue;
                for (int r = 0; r < R.H; r++)
                    for (int col = 0; col < R.W; col++)
                        if (!float.IsNaN(R.y[r * R.W + col]))
                        {
                            double px = R.x0 + (col + 0.5) * RASTER_FT, pz = R.z1 - (r + 0.5) * RASTER_FT;
                            bx0 = Math.Min(bx0, px); bx1 = Math.Max(bx1, px); bz0 = Math.Min(bz0, pz); bz1 = Math.Max(bz1, pz);
                        }
            }

            // the centre line: rays from the box centre; on each the surface must be one run (a ring round the centre); its midpoint
            double ocx = (bx0 + bx1) / 2, ocz = (bz0 + bz1) / 2;
            List<double[]> D; JObj guideRec = null;
            // (the guide rule) the least-cost path down the middle of the surface through the row's guide points, in their order (UxAuthored.Guide.cs)
            if (guided) D = GuideLine(R, row, lv.shortName, out guideRec, cancel);
            else
            {
            if (R.In(ocx, ocz)) throw new UxException(lv.shortName + ": the surface's box centre is on the surface (not a ring)");
            double tmax = Math.Sqrt((bx1 - bx0) * (bx1 - bx0) + (bz1 - bz0) * (bz1 - bz0)) / 2 + 8;
            var mid = new List<double[]>(RAYS);
            for (int k = 0; k < RAYS; k++)
            {
                double ang = 2 * Math.PI * k / RAYS, dx = Math.Cos(ang), dz = Math.Sin(ang);
                double first = -1, last = -1; int runs = 0; bool prev = false;
                for (double t = 0; t <= tmax; t += RAY_STEP_FT)
                {
                    bool on = R.In(ocx + t * dx, ocz + t * dz);
                    if (on) { if (!prev && (runs == 0 || t - last > RUN_GAP_FT)) runs++; if (first < 0) first = t; last = t; }
                    prev = on;
                }
                if (runs != 1) throw new UxException(lv.shortName + ": ray " + k + " from the ring's centre crosses the surface " + runs + " times (not a ring)");
                double tm2 = (first + last) / 2;
                mid.Add(new[] { ocx + tm2 * dx, ocz + tm2 * dz });
            }
            D = Resample(Smooth(Resample(mid, DENSE_FT), row.smoothSamples > 0 ? row.smoothSamples : SMOOTH), DENSE_FT);
            // the lap direction: the infield on the riders' left for "left" (the left normal (-tz, tx) points at the centre)
            double side = 0;
            for (int i = 0; i < D.Count; i++)
            {
                var p = D[i]; var q = D[(i + 1) % D.Count];
                double tx = q[0] - p[0], tz = q[1] - p[1];
                side += -tz * (ocx - p[0]) + tx * (ocz - p[1]);
            }
            if ((side > 0) != (row.turns == "left")) D.Reverse();
            }
            // (agent pinelakes-road) a point-to-point run: its own -wp writer and gates (UxAuthored.Waypoint.cs); the lap writer below is not run
            if (row.kind == KIND_WAYPOINT) return BuildWaypoint(disc, row, R, D, guideRec, tris.Count, area, new[] { bx0, bx1, bz0, bz1 }, cancel, C);
            int m = D.Count;
            var S = new double[m + 1];
            for (int i = 0; i < m; i++) S[i + 1] = S[i] + Hyp(D[(i + 1) % m][0] - D[i][0], D[(i + 1) % m][1] - D[i][1]);
            double L = S[m];
            double[] Tan(int i) { var a = D[(i - 1 + m) % m]; var b = D[(i + 1) % m]; double n = Hyp(b[0] - a[0], b[1] - a[1]); return new[] { (b[0] - a[0]) / n, (b[1] - a[1]) / n }; }

            // the straights (|curvature| under STRAIGHT_CURV over CURV_SPAN samples each way) and the front one: its middle is the finish
            var straight = new bool[m];
            for (int i = 0; i < m; i++)
            {
                var a = Tan((i - CURV_SPAN + m) % m); var b = Tan((i + CURV_SPAN) % m);
                double dth = Math.Atan2(a[0] * b[1] - a[1] * b[0], a[0] * b[0] + a[1] * b[1]);
                straight[i] = Math.Abs(dth / (2 * CURV_SPAN * DENSE_FT)) < STRAIGHT_CURV;
            }
            int startAt = Array.IndexOf(straight, false);
            if (startAt < 0) throw new UxException(lv.shortName + ": the surface has no bend");
            var runsL = new List<(int a, int n)>();
            for (int k = 0, i0 = -1; k <= m; k++)
            {
                int i = (startAt + k) % m; bool st = k < m && straight[i];
                if (st && i0 < 0) i0 = k;
                if (!st && i0 >= 0) { runsL.Add(((startAt + i0) % m, k - i0)); i0 = -1; }
            }
            (int a, int n) front = (-1, 0); double bestScore = double.NegativeInfinity;
            var straightsRec = new List<object>();
            foreach (var r in runsL)
            {
                double len = r.n * DENSE_FT; if (len < 100) continue;
                double mx = 0, mz = 0; for (int k = 0; k < r.n; k++) { mx += D[(r.a + k) % m][0]; mz += D[(r.a + k) % m][1]; }
                mx /= r.n; mz /= r.n;
                double score = row.frontSide == "east" ? mx : row.frontSide == "west" ? -mx : row.frontSide == "north" ? mz : -mz;
                straightsRec.Add(new JObj().Set("length_ft", len).Set("mean", new List<object> { R1(mx), R1(mz) }));
                if (score > bestScore) { bestScore = score; front = r; }
            }
            if (front.a < 0 && !guided) throw new UxException(lv.shortName + ": no straight of 100 ft or more");
            double s9 = front.a < 0 ? 0.0 : S[front.a] + (front.n - 1) * DENSE_FT / 2;     // (a guided lap: its finishAt below)
            JObj finishRec = null;
            if (row.finishAt != null)
            {   // the row's own finish point: the nearest centre-line sample
                int ib = 0; double db = double.MaxValue;
                for (int i = 0; i < m; i++) { double d2 = (D[i][0] - row.finishAt[0]) * (D[i][0] - row.finishAt[0]) + (D[i][1] - row.finishAt[1]) * (D[i][1] - row.finishAt[1]); if (d2 < db) { db = d2; ib = i; } }
                s9 = S[ib];
                finishRec = new JObj().Set("asked_untamed", new List<object> { row.finishAt[0], row.finishAt[1] }).Set("off_centre_line_ft", R1(Math.Sqrt(db)))
                    .Set("on_front_straight", (ib - front.a + m) % m < front.n);
            }
            if (s9 >= L) s9 -= L;

            // the nodes: n evenly spaced over the lap, one on the finish; the lap starts (section 0, node 0) stretch + run-up behind it
            int n = (int)Math.Round(L / NODE_FT); double h = L / n;
            int k8 = (int)Math.Round((row.stretchFt) / h), k9 = k8 + (int)Math.Round(row.gateBehindFt / h), k43 = k8 - (int)Math.Round(row.gridBackFt / h);
            int ka = k9 + (int)Math.Round(row.s0AfterFinishFt / h), k10 = k9 + (int)Math.Round(n / 3.0), k35 = k9 + (int)Math.Round(2 * n / 3.0);
            if (!(0 < k43 && k43 < k8 && k8 < k9 && k9 < ka && ka < k10 && k10 < k35 && k35 < n)) throw new UxException(lv.shortName + ": the lines do not fit the lap");
            double s0 = s9 - k9 * h;
            double marchCap = row.maxHalfFt > 0 ? row.maxHalfFt : 200;     // the edge march's reach (a junction: the other branch is not this course)
            var cx_ = new double[n]; var cz_ = new double[n]; var cy_ = new double[n]; var nl = new double[n]; var nr = new double[n];
            var lx = new double[n]; var lz = new double[n]; var rx = new double[n]; var rz = new double[n]; var ly = new double[n]; var ry = new double[n];
            var nxs = new double[n]; var nzs = new double[n];          // (the guide rule's convex-segment pass) each node's left normal
            for (int k = 0; k < n; k++)
            {
                double s = s0 + k * h; s = ((s % L) + L) % L;
                int i = Array.BinarySearch(S, s); if (i < 0) i = ~i - 1; if (i >= m) i = m - 1;
                double f = (s - S[i]) / Math.Max(1e-12, S[i + 1] - S[i]);
                var p = D[i]; var q = D[(i + 1) % m];
                cx_[k] = p[0] + f * (q[0] - p[0]); cz_[k] = p[1] + f * (q[1] - p[1]);
                var ta = Tan(i); var tb = Tan((i + 1) % m);
                double tx = ta[0] + f * (tb[0] - ta[0]), tz = ta[1] + f * (tb[1] - ta[1]), tl = Hyp(tx, tz); tx /= tl; tz /= tl;
                double nx = -tz, nz = tx;                      // left
                nxs[k] = nx; nzs[k] = nz;
                double March(double sg) { double t = 0; while (t < marchCap && R.In(cx_[k] + sg * (t + RAY_STEP_FT) * nx, cz_[k] + sg * (t + RAY_STEP_FT) * nz)) t += RAY_STEP_FT; return t; }
                if (!R.In(cx_[k], cz_[k])) throw new UxException(lv.shortName + ": centre node " + k + " is off the surface");
                nl[k] = March(1); nr[k] = March(-1);
                lx[k] = cx_[k] + nl[k] * nx; lz[k] = cz_[k] + nl[k] * nz; rx[k] = cx_[k] - nr[k] * nx; rz[k] = cz_[k] - nr[k] * nz;
                cy_[k] = R.Y(cx_[k], cz_[k]);
                ly[k] = R.Y(lx[k], lz[k]); if (double.IsNaN(ly[k])) ly[k] = cy_[k];
                ry[k] = R.Y(rx[k], rz[k]); if (double.IsNaN(ry[k])) ry[k] = cy_[k];
            }
            cancel.ThrowIfCancellationRequested();
            // (the guide rule) a trail's tight corners and junction mouths: the inner edge of a segment can run backwards, and the core then holds
            // a rider there off the track (rx_track_segment_contains needs every lap quad convex; crawley-oval fix round): the inner half widths
            // narrowed until every quad is convex (UxAuthored.Guide.cs ConvexEdges)
            JObj convexRec = guided ? ConvexEdges(lv.shortName, n, cx_, cz_, cy_, nxs, nzs, nl, nr, lx, lz, rx, rz, ly, ry, R) : null;
            // (agent greenfield-trail) the edge markers placed on this corridor (UxAuthored.Markers.cs); (round 3) the boundary moved out to them
            List<double[]> edgeMk = null; JObj edgeMkRec = null, widenRec = null;
            double[] nlo = null, nro = null, lxo = null, lzo = null, rxo = null, rzo = null, lyo = null, ryo = null;     // (round 3) the outer points
            if (row.edgeMarkers != null)
            {
                var dL = new double[n]; var dR = new double[n];
                (edgeMk, edgeMkRec) = PlaceEdgeMarkers(row, R, (x, z) => TrncolTop(C, x, z), dL, dR, n, h, cx_, cz_, nxs, nzs, nl, nr, k8, k9, lv.shortName, cancel);
                if (row.edgeMarkers.boundaryOutsideFt > 0)
                {   // the off-track boundary = the nodes' outer points (tdf fields 44 / 45; the core's off-track rule tests them, the AI and the lap
                    // position keep the edges 22 / 23 = this corridor): moved out to the stake line
                    nlo = (double[])nl.Clone(); nro = (double[])nr.Clone(); lxo = (double[])lx.Clone(); lzo = (double[])lz.Clone();
                    rxo = (double[])rx.Clone(); rzo = (double[])rz.Clone(); lyo = (double[])ly.Clone(); ryo = (double[])ry.Clone();
                    widenRec = WidenToMarkers(row, lv.shortName, n, h, cx_, cz_, cy_, nxs, nzs, nlo, nro, lxo, lzo, rxo, rzo, lyo, ryo, R, dL, dR);
                }
            }

            // kept physics props standing on the pavement: moved straight out across the nearest edge (along the nearest node's normal, away
            // from the centre line) until their centre is propOffEdgeFt off the pavement
            var nudges = new List<(long id, double dx, double dz)>(); var nudgeRec = new List<object>();
            foreach (var (pid, pname, px, pz) in props)
            {
                if (!R.In(px, pz)) continue;
                int kb = 0; double db = double.MaxValue;
                for (int k = 0; k < n; k++) { double d2 = (cx_[k] - px) * (cx_[k] - px) + (cz_[k] - pz) * (cz_[k] - pz); if (d2 < db) { db = d2; kb = k; } }
                int ka_ = (kb - 1 + n) % n, kc = (kb + 1) % n;
                double tx = cx_[kc] - cx_[ka_], tz = cz_[kc] - cz_[ka_], tl = Hyp(tx, tz); tx /= tl; tz /= tl;
                double nx = -tz, nz = tx, pside = (px - cx_[kb]) * nx + (pz - cz_[kb]) * nz, sg = pside >= 0 ? 1.0 : -1.0;
                double t = 0; while (t < 50 && R.In(px + sg * t * nx, pz + sg * t * nz)) t += RAY_STEP_FT;
                double mv = t + row.propOffEdgeFt;
                nudges.Add((pid, sg * mv * nx, sg * mv * nz));
                nudgeRec.Add(new JObj().Set("id", pid).Set("name", pname).Set("untamed", new List<object> { R1(px), R1(pz) }).Set("on_pavement_ft", t)
                    .Set("moved_ft", Math.Round(mv, 2)).Set("side", sg > 0 ? "infield" : "outside"));
            }

            // entities standing on the surface: dropped when their name matches the row's rule, else recorded (they stay)
            var dropOn = new Dictionary<long, string>(); JObj dropOnRec = null;
            if (dropRx != null)
            {
                var dropped = new List<object>(); var keptOn = new List<object>(); var byName = new SortedDictionary<string, long>(StringComparer.Ordinal);
                double ri = row.dropOnSurfaceInsideFt; long edgeKept = 0;
                bool Deep(double x, double z) { for (int a = 0; a < 16; a++) if (!R.In(x + ri * Math.Cos(a * Math.PI / 8), z + ri * Math.Sin(a * Math.PI / 8))) return false; return true; }
                foreach (var (cid, cname, ctype, cx, cz) in cands)
                {
                    if (!R.In(cx, cz)) continue;
                    var one = new JObj().Set("id", cid).Set("name", cname).Set("type", ctype).Set("untamed", new List<object> { R1(cx), R1(cz) });
                    bool match = dropRx.IsMatch(cname), deep = ri <= 0 || Deep(cx, cz);
                    if (match && !deep) { edgeKept++; one.Set("why_kept", "within " + ri + " ft of the surface's edge"); }
                    if (match && deep)
                    {
                        dropOn[cid] = row.dropOnSurfaceReason ?? "authored track: stands on the race surface";
                        dropped.Add(one);
                        string bn = Regex.Replace(cname, "[_0-9]+$", "", RegexOptions.CultureInvariant);
                        byName[bn] = byName.TryGetValue(bn, out long c0) ? c0 + 1 : 1;
                    }
                    else keptOn.Add(one);
                }
                var bnRec = new JObj(); foreach (var kv in byName) bnRec.Set(kv.Key, kv.Value);
                dropOnRec = new JObj().Set("rule", row.dropOnSurfaceRx).Set("inside_ft", ri).Set("reason", row.dropOnSurfaceReason).Set("dropped_count", (long)dropped.Count).Set("dropped_by_name", bnRec)
                    .Set("matching_kept_at_the_edge", edgeKept)
                    .Set("dropped", dropped).Set("kept_on_surface", keptOn);
            }

            // the template's stock forms
            var tsp = UxTdf07.Split(disc.ReadTdf(row.template, cancel));
            UxTdf07.Structure(tsp.items, out var tglob, out var tsecs);
            if (tsecs.Count == 0 || tsecs[0].nodes.Count == 0) throw new UxException(row.template + ": no section");
            byte[] tLine = UxTdf07.First(tglob, 9) ?? throw new UxException(row.template + ": no finish line");
            byte[] tSec18 = UxTdf07.First(tsecs[0].fields, 18), tSec19 = UxTdf07.First(tsecs[0].fields, 19);
            if (tSec18 == null || tSec19 == null) throw new UxException(row.template + ": section 0 has no field 18 / 19");

            // the lap's nodes in order; section 0 = lap nodes 0..ka, section 1 = ka..n (n = node 0 again): the joins repeat a node (the stock form)
            double Seg(int k) { int j = (k + 1) % n; return Hyp(cx_[j] - cx_[k], cz_[j] - cz_[k]); }
            double toFinish(int k) { double v = 0; for (int j = k; j % n != k9; j++) v += Seg(j % n); return v; }
            var f25 = new double[n]; for (int k = 0; k < n; k++) f25[k] = toFinish(k);
            double lapLen = 0; for (int k = 0; k < n; k++) lapLen += Seg(k);
            double len0 = 0; for (int k = 0; k < ka; k++) len0 += Seg(k);
            byte[] Vec(double x, double y, double z) { var b = new byte[12]; UxBin.PutF32(b, 0, (float)x, true); UxBin.PutF32(b, 4, (float)y, true); UxBin.PutF32(b, 8, (float)z, true); return b; }
            byte[] F(double v) { var b = new byte[4]; UxBin.PutF32(b, 0, (float)v, true); return b; }
            byte[] U(uint v) { var b = new byte[4]; UxBin.PutU32(b, 0, v, true); return b; }
            byte[] Link(uint a, uint b) { var o = new byte[8]; UxBin.PutU32(o, 0, a, true); UxBin.PutU32(o, 4, b, true); return o; }
            byte[] Grid(uint fill) { var g = new byte[136]; UxBin.PutU32(g, 0, 8, true); UxBin.PutU32(g, 4, 4, true); for (int i = 0; i < 32; i++) UxBin.PutU32(g, 8 + 4 * i, fill, true); return g; }
            const uint NEG1 = 0xBF800000u;                  // -1.0f: no speed limit (the AI limits stage fills grid 29)
            List<UxTdfItem> Node(int k, bool last)
            {
                int kk = k % n, j = (kk + 1) % n;
                double dx = cx_[j] - cx_[kk], dz = cz_[j] - cz_[kk], dl = Hyp(dx, dz);
                if (last) { int p = (kk - 1 + n) % n; dx = cx_[kk] - cx_[p]; dz = cz_[kk] - cz_[p]; dl = Hyp(dx, dz); }
                var items = new List<UxTdfItem>
                {
                    new UxTdfItem(20, 0, new byte[0]),
                    new UxTdfItem(21, UxTdf07.VEC3, Vec(cx_[kk], cy_[kk], cz_[kk])),
                    new UxTdfItem(22, UxTdf07.VEC3, Vec(lx[kk], ly[kk], lz[kk])),
                    new UxTdfItem(23, UxTdf07.VEC3, Vec(rx[kk], ry[kk], rz[kk])),
                    new UxTdfItem(26, UxTdf07.VEC3, Vec(dx / dl, 0, dz / dl)),
                    new UxTdfItem(24, 4, F(last ? 0.0 : Seg(kk))),
                    new UxTdfItem(25, 4, F(f25[kk])),
                    new UxTdfItem(27, 4, U(0)), new UxTdfItem(37, 4, U(0)),
                    new UxTdfItem(28, 136, Grid(0)), new UxTdfItem(29, 136, Grid(NEG1)),
                    new UxTdfItem(33, 136, Grid(0)), new UxTdfItem(34, 136, Grid(0)), new UxTdfItem(40, 136, Grid(0)),
                };
                // (round 3, Row.edgeMarkers.boundaryOutsideFt) a node whose off-track boundary lies out at the stake line carries its outer points
                // (the core reads fields 44 / 45 into the second edge pair, else copies 22 / 23)
                if (nlo != null && (nlo[kk] != nl[kk] || nro[kk] != nr[kk]))
                    items.InsertRange(4, new[] { new UxTdfItem(44, UxTdf07.VEC3, Vec(lxo[kk], lyo[kk], lzo[kk])), new UxTdfItem(45, UxTdf07.VEC3, Vec(rxo[kk], ryo[kk], rzo[kk])) });
                return items;
            }
            UxTdfSection Sec(int from, int to, double len, uint next, uint prev)
            {
                var s = new UxTdfSection { head = new UxTdfItem(11, 0, new byte[0]) };
                s.fields.Add(new UxTdfItem(13, 4, F(len))); s.fields.Add(new UxTdfItem(17, 4, U(0)));
                s.fields.Add(new UxTdfItem(18, 136, (byte[])tSec18.Clone())); s.fields.Add(new UxTdfItem(19, 136, (byte[])tSec19.Clone()));
                s.fields.Add(new UxTdfItem(42, 4, U(0)));
                s.fields.Add(new UxTdfItem(12, 4, U(1))); s.fields.Add(new UxTdfItem(14, 8, Link(0, next)));
                s.fields.Add(new UxTdfItem(15, 4, U(1))); s.fields.Add(new UxTdfItem(16, 8, Link(0, prev)));
                for (int k = from; k <= to; k++) s.nodes.Add(Node(k, k == to));
                return s;
            }
            var secs = new List<UxTdfSection> { Sec(0, ka, len0, 1, 1), Sec(ka, n, lapLen - len0, 0, 0) };
            (uint s, uint nn) At(int k) => k <= ka ? (0u, (uint)k) : (1u, (uint)(k - ka));
            byte[] Line(int k)
            {
                var raw = (byte[])tLine.Clone();
                int j = (k + 1) % n; double dx = cx_[j] - cx_[k], dz = cz_[j] - cz_[k], dl = Hyp(dx, dz);
                UxBin.PutF32(raw, 0, (float)cx_[k], true); UxBin.PutF32(raw, 4, (float)cy_[k], true); UxBin.PutF32(raw, 8, (float)cz_[k], true);
                UxBin.PutF32(raw, 16, (float)(dx / dl), true); UxBin.PutF32(raw, 20, 0f, true); UxBin.PutF32(raw, 24, (float)(dz / dl), true);
                UxBin.PutF32(raw, 32, (float)((nl[k] + nr[k]) / 2 + LINE_PAD_FT), true);
                raw[36] = 1;
                var (s, nn) = At(k); UxBin.PutU32(raw, 40, s, true); UxBin.PutU32(raw, 44, nn, true);
                return raw;
            }
            var w36 = new byte[36]; UxBin.PutU32(w36, 0, 8, true); for (int i = 0; i < 8; i++) UxBin.PutF32(w36, 4 + 4 * i, (float)row.offtrackFt, true);
            var glob = new List<UxTdfItem>();
            foreach (var g in tglob)
            {
                switch (g.id)
                {
                    case 31: glob.Add(new UxTdfItem(31, 4, U(UxEvent.NATIONAL_TRACK_TYPE))); break;
                    // global 7 bit 0: the riders start behind the finish line, so its first crossing is not a lap (core race_driver_reset.c:
                    // laps start at -1; Del Sol's and Crawley's supermoto lines carry 1, the courses whose start lies past their finish 0)
                    case 7: glob.Add(new UxTdfItem(7, 4, U(1))); break;
                    case 4: glob.Add(new UxTdfItem(4, 4, F(len0))); break;
                    case 5: glob.Add(new UxTdfItem(5, 4, F(lapLen))); break;
                    case 36: glob.Add(new UxTdfItem(36, 36, w36)); break;
                    case 8: case 9: case 10: case 35: case 43: break;      // the lines: below, in the stock order
                    default: glob.Add(g); break;
                }
            }
            glob.Add(new UxTdfItem(9, 48, Line(k9))); glob.Add(new UxTdfItem(8, 48, Line(k8))); glob.Add(new UxTdfItem(10, 48, Line(k10)));
            glob.Add(new UxTdfItem(35, 48, Line(k35))); glob.Add(new UxTdfItem(43, 48, Line(k43)));
            var hdr = new uint[] { (uint)(n + 2), 2, 2, 2, tsp.hdr[4], tsp.hdr[5] };
            byte[] tdf = UxTdf07.Join(hdr, tsp.path, UxTdf07.Flatten(glob, secs), false);
            var bad = UxTdf07.WalkCheck(hdr, UxTdf07.Split(tdf).items);
            if (bad.Count > 0) throw new UxException(lv.shortName + ": the synthesised tdf does not walk: " + string.Join("; ", bad));

            // the finish arch: Untamed's own, moved onto the finish line, centred on the course, as high over the pavement as it stands over its ground
            var geo = new Geo { tdf = tdf, nudges = nudges, dropOn = dropOn, trncol = C };
            {
                int j = (k9 + 1) % n; double dx = cx_[j] - cx_[k9], dz = cz_[j] - cz_[k9], dl = Hyp(dx, dz);
                geo.g9x = cx_[k9]; geo.g9y = cy_[k9]; geo.g9z = cz_[k9]; geo.g9fx = dx / dl; geo.g9fz = dz / dl;
            }
            JObj archRec = null;
            if (row.archId != 0)
            {
                var am = arch?.Matrix ?? throw new UxException(lv.shortName + ": no entity " + row.archId + " (the finish arch) with a matrix");
                double? ground = TrncolTop(C, am[12], am[14]);
                if (ground == null) throw new UxException(lv.shortName + ": no terrain under the finish arch " + row.archId);
                double up = am[13] - ground.Value, fx = geo.g9fx, fz = geo.g9fz;
                // rows: x axis = the travel direction's right (fz, -fx), y up, z = the travel direction (UxEvent.RacePoses' form)
                double ox = geo.g9x - row.archPostMidX * fz, oz = geo.g9z + row.archPostMidX * fx;
                geo.archMatrix = new[] { fz, 0.0, -fx, 0.0, 0.0, 1.0, 0.0, 0.0, fx, 0.0, fz, 0.0, ox, geo.g9y + up, oz, 1.0 };
                archRec = new JObj().Set("id", row.archId).Set("name", arch.Name).Set("from", new List<object> { R1(am[12]), R1(am[13]), R1(am[14]) })
                    .Set("over_ground_ft", R1(up)).Set("to_untamed", new List<object> { R1(ox), R1(geo.g9y + up), R1(oz) })
                    .Set("post_mid_x_ft", row.archPostMidX).Set("rule", "moved onto the finish line G9, across the course, centred on its posts");
            }

            // the record (level.json event.oval: the key the first authored row used, kept for every row)
            var widths = new double[n]; for (int k = 0; k < n; k++) widths[k] = nl[k] + nr[k];
            var ws = (double[])widths.Clone(); Array.Sort(ws);
            double maxOff = 0; for (int k = 0; k < n; k++) maxOff = Math.Max(maxOff, Math.Abs(nl[k] - nr[k]) / 2);
            JObj LineRec(string what, int k) { var (s, nn) = At(k); return new JObj().Set("what", what).Set("section", (long)s).Set("node", (long)nn).Set("lap_node", (long)k)
                .Set("untamed", new List<object> { R1(cx_[k]), R1(cy_[k]), R1(cz_[k]) }).Set("half_width_ft", R1((nl[k] + nr[k]) / 2)).Set("to_finish_ft", R1(f25[k])); }
            geo.rec = new JObj().Set("rule", "UxOval: the race line measured on the pavement (no Untamed course data)")
                .Set("material", string.Join("|", row.materials)).Set("triangles", (long)tris.Count).Set("area_ft2", Math.Round(area))
                .Set("box_untamed", new List<object> { R1(bx0), R1(bx1), R1(bz0), R1(bz1) })
                .Set("centre_untamed", new List<object> { R1(ocx), R1(ocz) }).Set("rays", (long)RAYS).Set("raster_ft", RASTER_FT)
                .Set("turns", row.turns).Set("front_side", row.frontSide).Set("straights", straightsRec)
                .Set("centre_line_ft", R1(L)).Set("lap_ft", R1(lapLen)).Set("nodes", (long)n).Set("node_spacing_ft", Math.Round(h, 3))
                .Set("width_ft_min_median_max", new List<object> { R1(ws[0]), R1(ws[n / 2]), R1(ws[n - 1]) }).Set("centre_off_middle_max_ft", R1(maxOff))
                .Set("sections", new List<object> { new JObj().Set("nodes", (long)(ka + 1)).Set("length_ft", R1(len0)), new JObj().Set("nodes", (long)(n - ka + 1)).Set("length_ft", R1(lapLen - len0)) })
                .Set("lines", new List<object> { LineRec("G9 finish", k9), LineRec("G8 start (drop gate)", k8), LineRec("G43 back of the grid", k43), LineRec("G10 checkpoint", k10), LineRec("G35 checkpoint", k35) })
                .Set("offtrack_window_ft", row.offtrackFt).Set("template", row.template).Set("finish_arch", archRec)
                .Set("dropped", row.dropIds == null ? new List<object>() : new List<object>(Array.ConvertAll(row.dropIds, x => (object)x)));
            if (row.propOffEdgeFt > 0) geo.rec.Set("props_moved_off_pavement", new JObj().Set("off_edge_ft", row.propOffEdgeFt).Set("props", nudgeRec));
            if (row.partMaterials != null && row.partMaterials.Length > 0) geo.rec.Set("part_materials", new List<object>(row.partMaterials));
            // (authored rows after the first: their extra rules' records; the first row's record keeps its keys)
            if (shapeRec != null) geo.rec.Set("shape", shapeRec);
            if (finishRec != null) geo.rec.Set("finish_at", finishRec);
            if (dropOnRec != null) geo.rec.Set("dropped_on_surface", dropOnRec);
            if (row.smoothSamples > 0 || row.paintTextures != null || row.extraEntities != null)
            {   // (crawley-oval fix round) every lap segment as the core tests it (race_track.c rx_track_segment_contains: the quad left a, left b,
                // right b, right a, each edge's inside on its right): a segment that is not convex in that orientation contains (almost) nothing,
                // and a rider on it reads as off the track
                var badSeg = new List<object>();
                double Side(double ax, double az, double bx, double bz, double px, double pz) => (pz - az) * (ax - bx) + (px - ax) * (bz - az);
                for (int k = 0; k < n; k++)
                {
                    int j = (k + 1) % n;
                    double[] qx = { lx[k], lx[j], rx[j], rx[k] }, qz = { lz[k], lz[j], rz[j], rz[k] };
                    bool ok = true;
                    for (int e = 0; e < 4 && ok; e++)
                        for (int v = 0; v < 4 && ok; v++)
                            if (Side(qx[e], qz[e], qx[(e + 1) % 4], qz[(e + 1) % 4], qx[v], qz[v]) < -1e-6) ok = false;
                    if (!ok) { var (bs, bn) = At(k); badSeg.Add(new JObj().Set("lap_node", (long)k).Set("section", (long)bs).Set("node", (long)bn).Set("untamed", new List<object> { R1(cx_[k]), R1(cz_[k]) })); }
                }
                geo.rec.Set("segments_not_convex", badSeg);
                if (badSeg.Count > 0) throw new UxException(lv.shortName + ": " + badSeg.Count + " lap segments are not convex as the core tests them (a rider there reads as off the track): " + UxJson.Dumps(badSeg, -1));
            }
            if (guideRec != null) geo.rec.Set("guide_line", guideRec.Set("edge_march_cap_ft", marchCap).Set("convex_segments", convexRec));
            if (row.key != "clearwater-oval") geo.rec.Set("authored", new JObj().Set("table", "UxAuthored.Rows").Set("kind", row.kind).Set("line", row.line));
            if (row.edgeMarkers != null)
            {   // (agent greenfield-trail) the boundary lined with knock-over markers (UxAuthored.Markers.cs; the entities: UxBuildTrack's combined round)
                geo.markers = edgeMk; geo.rec.Set("edge_markers", edgeMkRec);
                if (widenRec != null) geo.rec.Set("boundary_at_markers", widenRec);
            }
            return geo;
        }

        /// The shape rule: the raster's surface opened by a disc of radius openFt (eroded, then dilated: every part narrower than the disc is
        /// cut away, the wide course stays whole), then only its largest 4-connected piece kept. Cells cut become NaN. Exact Euclidean distances
        /// (Felzenszwalb and Huttenlocher's two-pass transform) on the raster's cell centres.
        static JObj OpenLargest(Raster R, double openFt, CancellationToken cancel)
        {
            int W = R.W, H = R.H, N = W * H;
            double rc = openFt / R.res, r2 = rc * rc;
            long before = 0; for (int i = 0; i < N; i++) if (!float.IsNaN(R.y[i])) before++;
            // erosion: the cells farther than the radius from every off-surface cell
            var off = new bool[N]; for (int i = 0; i < N; i++) off[i] = float.IsNaN(R.y[i]);
            double[] dOff = Edt(off, W, H);
            var core = new bool[N]; for (int i = 0; i < N; i++) core[i] = dOff[i] > r2;
            cancel.ThrowIfCancellationRequested();
            // dilation: the surface cells within the radius of the eroded core
            double[] dCore = Edt(core, W, H);
            var keep = new bool[N]; for (int i = 0; i < N; i++) keep[i] = !off[i] && dCore[i] <= r2;
            cancel.ThrowIfCancellationRequested();
            // the largest 4-connected piece
            var lab = new int[N]; var queue = new int[N]; int pieces = 0, bestLab = 0; long bestN = 0;
            for (int s = 0; s < N; s++)
            {
                if (!keep[s] || lab[s] != 0) continue;
                pieces++; int qh = 0, qt = 0; queue[qt++] = s; lab[s] = pieces; long cnt = 0;
                while (qh < qt)
                {
                    int p = queue[qh++]; cnt++; int pr = p / W, pc = p % W;
                    if (pc > 0 && keep[p - 1] && lab[p - 1] == 0) { lab[p - 1] = pieces; queue[qt++] = p - 1; }
                    if (pc < W - 1 && keep[p + 1] && lab[p + 1] == 0) { lab[p + 1] = pieces; queue[qt++] = p + 1; }
                    if (pr > 0 && keep[p - W] && lab[p - W] == 0) { lab[p - W] = pieces; queue[qt++] = p - W; }
                    if (pr < H - 1 && keep[p + W] && lab[p + W] == 0) { lab[p + W] = pieces; queue[qt++] = p + W; }
                }
                if (cnt > bestN) { bestN = cnt; bestLab = pieces; }
            }
            for (int i = 0; i < N; i++) if (lab[i] != bestLab || bestLab == 0) R.y[i] = float.NaN;
            double ca = R.res * R.res;
            return new JObj().Set("rule", "the surface opened by a disc (eroded, then dilated) and its largest piece kept").Set("open_radius_ft", openFt)
                .Set("surface_ft2", Math.Round(before * ca)).Set("kept_ft2", Math.Round(bestN * ca)).Set("cut_ft2", Math.Round((before - bestN) * ca)).Set("pieces", (long)pieces);
        }
        /// Squared Euclidean distance (in cells) from every cell to the nearest cell where src is true (1e20 when there is none).
        static double[] Edt(bool[] src, int W, int H)
        {
            const double INF = 1e20;
            var d = new double[W * H]; for (int i = 0; i < d.Length; i++) d[i] = src[i] ? 0 : INF;
            int M = Math.Max(W, H); var f = new double[M]; var o = new double[M]; var v = new int[M]; var z = new double[M + 1];
            for (int c = 0; c < W; c++) { for (int r = 0; r < H; r++) f[r] = d[r * W + c]; Edt1(f, H, o, v, z); for (int r = 0; r < H; r++) d[r * W + c] = o[r]; }
            for (int r = 0; r < H; r++) { for (int c = 0; c < W; c++) f[c] = d[r * W + c]; Edt1(f, W, o, v, z); for (int c = 0; c < W; c++) d[r * W + c] = o[c]; }
            return d;
        }
        static void Edt1(double[] f, int n, double[] o, int[] v, double[] z)
        {
            const double INF = 1e20;
            int k = 0; v[0] = 0; z[0] = -INF; z[1] = INF;
            for (int q = 1; q < n; q++)
            {
                double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k]) { k--; s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]); }
                k++; v[k] = q; z[k] = s; z[k + 1] = INF;
            }
            k = 0;
            for (int q = 0; q < n; q++) { while (z[k + 1] < q) k++; double dq = q - v[k]; o[q] = dq * dq + f[v[k]]; }
        }

        /// The far colour (TopDown) under the pavement parts, which is also their light map (UxPartLook.OwnTextures: light = TopDown / grey,
        /// the texture at grey mean): the national ground look paints the pavement as grass, so its TopDown there is the grass colour. Here
        /// it becomes Untamed's colour map x the gain that maps the colour map onto the TopDown over the ground round the pavement (the
        /// non-pavement texels of the pavement's box grown by GAIN_REACH_FT), as a free ride world lights its mesh ground past the square
        /// (UxBackdrop.WorldLight: colour map x the ring gain). topdown: G x G RGB, changed in place. Returns the record, or null when the row
        /// has no part materials (every other row: nothing is read or changed).
        public const double GAIN_REACH_FT = 60.0;
        public static JObj PaveTopDown(UxLevelRow lv, byte[] topdown, UxNatGroundMaps ng, double S)
        {
            string[] pm = PartMaterials(lv);
            if (pm.Length == 0) return null;
            int G = UxDirtLook.G, GG = G * G;
            var rec = new JObj().Set("rule", "UxOval.PaveTopDown: the TopDown (the HF far colour and the pavement parts' light map) under the part materials = Untamed's colour map x the gain " +
                "TopDown / colour map over the ground round them (their box + " + GAIN_REACH_FT + " ft)").Set("materials", new List<object>(pm));
            if (ng.macroClient == null || topdown == null || topdown.Length != 3 * GG) return rec.Set("skipped", "no colour map on the client grid");
            var ids = new HashSet<int>(); for (int k = 0; k < ng.matNames.Length; k++) if (Array.IndexOf(pm, ng.matNames[k]) >= 0) ids.Add(k);
            short[] mat = ng.MatOnClient(S);
            double cs = S / G; int r0 = G, r1 = -1, c0 = G, c1 = -1; long npave = 0;
            for (int i = 0; i < GG; i++)
                if (ids.Contains(mat[i])) { int r = i / G, c = i % G; r0 = Math.Min(r0, r); r1 = Math.Max(r1, r); c0 = Math.Min(c0, c); c1 = Math.Max(c1, c); npave++; }
            if (npave == 0) return rec.Set("skipped", "no texel of the part materials");
            int pad = (int)Math.Ceiling(GAIN_REACH_FT / cs);
            r0 = Math.Max(0, r0 - pad); r1 = Math.Min(G - 1, r1 + pad); c0 = Math.Max(0, c0 - pad); c1 = Math.Min(G - 1, c1 + pad);
            var st = new double[3]; var sm = new double[3]; long nref = 0;
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    int i = r * G + c; if (ids.Contains(mat[i])) continue;
                    for (int k = 0; k < 3; k++) { st[k] += topdown[3 * i + k] / 255.0; sm[k] += ng.macroClient[3 * i + k]; }
                    nref++;
                }
            var gain = new double[3]; for (int k = 0; k < 3; k++) gain[k] = nref == 0 ? 1.0 : st[k] / Math.Max(sm[k], 1e-6);
            var before = new double[3]; var after = new double[3];
            for (int i = 0; i < GG; i++)
            {
                if (!ids.Contains(mat[i])) continue;
                for (int k = 0; k < 3; k++)
                {
                    before[k] += topdown[3 * i + k] / 255.0;
                    double v = Math.Max(0.0, Math.Min(1.0, ng.macroClient[3 * i + k] * gain[k]));
                    topdown[3 * i + k] = (byte)Math.Round(v * 255.0);
                    after[k] += topdown[3 * i + k] / 255.0;
                }
            }
            List<object> R4(double[] a, double n) => new List<object> { Math.Round(a[0] / n, 4), Math.Round(a[1] / n, 4), Math.Round(a[2] / n, 4) };
            return rec.Set("texels", npave).Set("reference_texels", nref).Set("gain", R4(gain, 1)).Set("topdown_mean_before", R4(before, npave)).Set("topdown_mean_after", R4(after, npave))
                .Set("reference_topdown_mean", R4(st, Math.Max(1, nref))).Set("reference_colour_map_mean", R4(sm, Math.Max(1, nref)));
        }

        static double Hyp(double a, double b) => Math.Sqrt(a * a + b * b);
        static double R1(double v) => Math.Round(v, 1);

        static List<double[]> Resample(List<double[]> P, double step)
        {
            int n = P.Count; var s = new double[n + 1];
            for (int i = 0; i < n; i++) s[i + 1] = s[i] + Hyp(P[(i + 1) % n][0] - P[i][0], P[(i + 1) % n][1] - P[i][1]);
            double L = s[n]; int m = (int)Math.Round(L / step); var o = new List<double[]>(m);
            int j = 0;
            for (int k = 0; k < m; k++)
            {
                double t = L * k / m;
                while (j < n - 1 && s[j + 1] < t) j++;
                double f = (t - s[j]) / Math.Max(1e-12, s[j + 1] - s[j]);
                var a = P[j]; var b = P[(j + 1) % n];
                o.Add(new[] { a[0] + f * (b[0] - a[0]), a[1] + f * (b[1] - a[1]) });
            }
            return o;
        }
        static List<double[]> Smooth(List<double[]> P, int w)
        {
            int n = P.Count; var o = new List<double[]>(n);
            for (int i = 0; i < n; i++)
            {
                double x = 0, z = 0;
                for (int k = -w; k <= w; k++) { var p = P[((i + k) % n + n) % n]; x += p[0]; z += p[1]; }
                o.Add(new[] { x / (2 * w + 1), z / (2 * w + 1) });
            }
            return o;
        }
        /// The highest trncol triangle over (x, z) (Untamed frame), or null.
        static double? TrncolTop(UxTrnCol c, double x, double z)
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
                double y = w0 * V[i0 + 1] + w1 * V[i1 + 1] + w2 * V[i2 + 1];
                if (best == null || y > best.Value) best = y;
            }
            return best;
        }
    }
}
