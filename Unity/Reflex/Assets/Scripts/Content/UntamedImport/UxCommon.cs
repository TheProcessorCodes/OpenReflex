// MX vs ATV Untamed converter, foundation: the port of the Python reference converter's ux_common.py (constants, the level table, slot names,
// the RSData namespace spellings) and the stage "work store" (the Python stages talk through files in work/<Level>/: JSON manifests and
// binary outputs; the C# stages keep that shape in the import's staging folder so each stage can be compared with its Python output).
// The Python module's paths into its own folder become inputs: the disc (UxDisc), the stock library (UxStock), the work store (UxWork).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_common.Level: one row of the level table.
    public sealed class UxLevelRow
    {
        public readonly string disc, shortName, mode, tdf, display, freeride, location, condition;
        public UxLevelRow(string disc, string shortName, string mode, string tdf, string display, string freeride, string location, string condition)
        {
            this.disc = disc; this.shortName = shortName; this.mode = mode; this.tdf = tdf; this.display = display; this.freeride = freeride;
            this.location = location; this.condition = condition;
        }
        /// The row as json.dumps writes the namedtuple (a list of its 8 fields).
        public object[] AsList() => new object[] { disc, shortName, mode, tdf, display, freeride, location, condition };
        /// Level._asdict() (ux_common._json_default never sees it: a namedtuple is a tuple).
        public JObj AsDict() => new JObj().Set("disc", disc).Set("short", shortName).Set("mode", mode).Set("tdf", tdf).Set("display", display)
            .Set("freeride", freeride).Set("location", location).Set("condition", condition);
        public override string ToString() => disc;
    }

    /// ux_common.py (U.*).
    public static class UxCommon
    {
        // ---------------------------------------------------------------------------------------- slot names
        public const int DefaultSlot = 1;                       // DEFAULT_SLOT
        /// SLOT_PREFIX[kind] ('sx' or 'fr').
        public static string SlotPrefix(string kind)
        {
            switch (kind) { case "sx": return "Beta_Sx_Track_Slot_"; case "fr": return "Beta_Track_Slot_"; }
            throw new UxException("unknown slot kind " + kind);
        }
        /// slot_name(kind, n): 'Beta_Sx_Track_Slot_1' (sx) or 'Beta_Track_Slot_1' (fr).
        public static string SlotName(string kind = "sx", int n = DefaultSlot) => SlotPrefix(kind) + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public static readonly string[] SlotFileKinds = { "database", "level", "package", "scene" };
        /// slot_files(folder, name)[kind]: '<name>.dx9.<kind>'.
        public static string SlotFileName(string name, string kind) => name + ".dx9." + kind;
        /// disc_files(lv)[kind]: '<Level>.xenon.<kind>' (in the disc's Database folder).
        public static string DiscFileName(UxLevelRow lv, string kind) => lv.disc + ".xenon." + kind;

        // ---------------------------------------------------------------------------------------- design constants
        public const double Y_LIFT = 10.0;                      // DESIGN 5.7
        /// LEVEL_Y_LIFT (DESIGN 16).
        public static readonly KeyValuePair<string, double>[] LevelYLift = WithFrRutVariants(new[]       // (+ the dormant rut variants: their mesh row's lift)
        {
            new KeyValuePair<string, double>("HarrisPark_STADIUM", 25.0),
            new KeyValuePair<string, double>("WestStone_STADIUM", 23.0),
            new KeyValuePair<string, double>("BridgePort_STADIUM", 66.0),
            // The nationals (DESIGN 24): the lowest HF footprint ground (or far scenery) of each world, by ux_terrain --lift. Keyed by disc,
            // so a B line shares its A row's lift.
            new KeyValuePair<string, double>("Clearwater_WORLD", 103.0),        // its own terrain is low: trncol min -101.99 ft
            new KeyValuePair<string, double>("DelSol_World", 174.0),
            new KeyValuePair<string, double>("CoyoteRidge_WORLD", 297.0),       // CR_EoW_3 far scenery down to -287.57 ft
            new KeyValuePair<string, double>("Greenfield_WORLD", 145.0),
            new KeyValuePair<string, double>("Kittery_Point_WORLD", 195.0),
            new KeyValuePair<string, double>("Lakewood_WORLD", 373.0),          // the lake bed, -371.2 ft
            new KeyValuePair<string, double>("Crawley_Creek_WORLD", 83.0),
            new KeyValuePair<string, double>("Split_Oak_WORLD", 187.0),
            // The outdoor freestyle worlds (keyed by short name: a world row has its own crop, so its own lift): Del Sol Freestyle's square (its bowl, trncol min -237.65 ft)
            // reaches lower ground than its national square; the other three keep their national's value.
            new KeyValuePair<string, double>("delsol-fmx", 239.0),
            // the event courses (EventLevels, keyed by short name): the national row's lift (by disc) unless the course's square needs more;
            // measured on the -fr ground grids (plan-event-tracks.md 4.2; the terrain stage's RequiredLift decides): Crawley's supermoto 171
            new KeyValuePair<string, double>("crawley-sm", 171.0),
            new KeyValuePair<string, double>("crawley-oval", 171.0),        // its square: crawley-sm's moved 49 ft east, 120 ft north (the terrain stage's RequiredLift checks it)
            // the waypoint races (phase W): measured on the -fr ground grids by events-research (plan census): Kittery 220, Del Sol 239, Greenfield 150
            new KeyValuePair<string, double>("kittery-wp", 220.0),
            new KeyValuePair<string, double>("delsol-wp", 239.0),
            new KeyValuePair<string, double>("greenfield-wp", 150.0),
            // greenfield-trail-wp (greenfield-trail-waypoint): its 4,096 square reaches the highway bridge's valley in the south-west (the world's
            // lowest ground, -149 ft): at the national's 145 the heightfield sat flat 3 ft over the valley floor
            new KeyValuePair<string, double>("greenfield-trail-wp", 150.0),
            // The free ride worlds (UNTAMED_FREERIDE.md): the whole terrain, so the world's lowest ground (Del Sol: the bowl, -237.65 ft)
            // An all-mesh free ride world (IsFrMeshWorld): the same rule + FR_MESH_TOKEN_DROP_FT, so its flat token heightfield (0 ft) lies that
            // far under the lowest ground
            new KeyValuePair<string, double>("delsol-fr-mesh", 239.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("delsol-fr-ruts", 239.0 + FR_MESH_TOKEN_DROP_FT),   // the rut variant: the mesh row's lift (the same game coordinates)
            // the other nine all-mesh worlds: the same rule (max(10, ceil(1 - the world's lowest ground))) + the token's drop
            new KeyValuePair<string, double>("sutherlin-fr", 10.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("clearwater-fr", 103.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("coyoteridge-fr", 297.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("crawley-fr", 187.0 + FR_MESH_TOKEN_DROP_FT),   // the world terrain reaches -185.27 ft (terrain.json terrain_min_ft; the ground grid's fill is 1 ft lower): ceil(1 + 185.27) = 187 (the terrain stage's rule: 247)
            new KeyValuePair<string, double>("greenfield-fr", 150.0 + FR_MESH_TOKEN_DROP_FT),   // the world terrain reaches -149 ft (the terrain stage's rule: 210)
            new KeyValuePair<string, double>("kittery-fr", 223.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("lakewood-fr", 373.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("pinelakes-fr", 10.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("splitoak-fr", 187.0 + FR_MESH_TOKEN_DROP_FT),
            new KeyValuePair<string, double>("delsol-fr-course", 239.0),       // the course-heightfield variant: the hybrid's square and lift
        }, kv => kv.Key, (kv, rut) => new KeyValuePair<string, double>(rut, kv.Value));
        /// y_lift(lv): LEVEL_Y_LIFT by LevelKey first (a freestyle world row), then by disc, or Y_LIFT.
        public static double YLift(UxLevelRow lv)
        {
            string key = LevelKey(lv);
            foreach (var kv in LevelYLift) if (kv.Key == key) return kv.Value;
            foreach (var kv in LevelYLift) if (kv.Key == lv.disc) return kv.Value;
            return Y_LIFT;
        }
        public static double YLift(string name) => YLift(Level(name));
        public const double HEIGHT_SCALE = 2048.0;              // R32F DISP value = height_ft / 2048
        public const int HF_SIZE = 1024;                        // px, 1 ft per px, centred at 0

        /// LIMITS (DESIGN 5.11 V5).
        public static class Limits
        {
            public const int MaxGroupVerts = 4800, MaxGroupStripIndices = 9600, MaxGroupsPerModel = 24, MaxPlacedClusters = 10000;
            public const int MaxSurfaceBytes = 61 * 1024 * 1024, MaxEntitiesPerChunk = 30, WarnPackageBytes = 150 * 1024 * 1024;
            public const double HfMinFt = 0.0, HfMaxFt = 2047.0;
        }
        /// LIMITS as the dict the Python stages write into manifests (key order = the Python literal's).
        public static JObj LimitsDict() => new JObj().Set("max_group_verts", Limits.MaxGroupVerts).Set("max_group_strip_indices", Limits.MaxGroupStripIndices)
            .Set("max_groups_per_model", Limits.MaxGroupsPerModel).Set("max_placed_clusters", Limits.MaxPlacedClusters)
            .Set("max_surface_bytes", Limits.MaxSurfaceBytes).Set("max_entities_per_chunk", Limits.MaxEntitiesPerChunk)
            .Set("hf_min_ft", Limits.HfMinFt).Set("hf_max_ft", Limits.HfMaxFt).Set("warn_package_bytes", Limits.WarnPackageBytes);

        // ---------------------------------------------------------------------------------------- levels
        public static readonly UxLevelRow[] Levels =
        {
            new UxLevelRow("Norton_STADIUM", "norton", "sx", "Norton_STADIUM-sx.tdf07", "Norton Coliseum Supercross", "Norton Coliseum", "Norton", "Morning, Sunny"),
            new UxLevelRow("Capital_City_STADIUM", "capitalcity", "sx", "Capital_City_STADIUM-sx.tdf07", "Capital City Supercross", "Capital City Stadium", "Capital City", "Night, Clear"),
            new UxLevelRow("Columbus_STADIUM", "columbus", "sx", "Columbus_STADIUM-sx.tdf07", "Columbus Stadium Supercross", "Columbus Stadium", "Columbus", "Night, Clear"),
            new UxLevelRow("Denton_STADIUM", "denton", "sx", "Denton_STADIUM-sx.tdf07", "Denton Stadium Supercross", "Denton Stadium", "Denton", "Night, Clear"),
            new UxLevelRow("HarrisPark_STADIUM", "harrispark", "sx", "HarrisPark_STADIUM-sx.tdf07", "Harris Park Supercross", "Harris Park Stadium", "Harris Park", "Afternoon, Clear & Sunny"),
            new UxLevelRow("Foothills_STADIUM", "foothills", "sx", "Foothills_STADIUM-sx.tdf07", "Foothills Stadium Supercross", "Foothills Stadium", "Foothills", "Afternoon, Cloudy"),
            new UxLevelRow("WestStone_STADIUM", "weststone", "sx", "WestStone_STADIUM-sx.tdf07", "West Stone Gardens Supercross", "West Stone Gardens Stadium", "West Stone Gardens", "Evening, Clear"),
            new UxLevelRow("Jefferson_STADIUM", "jefferson", "sx", "Jefferson_STADIUM-sx.tdf07", "Jefferson Stadium Supercross", "Jefferson Stadium", "Jefferson", "Afternoon, Clear"),
            new UxLevelRow("Wilford_STADIUM", "wilford", "sx", "Wilford_STADIUM-sx.tdf07", "Wilford Stadium Supercross", "Wilford Stadium", "Wilford", "Evening, Cloudy"),
            new UxLevelRow("BridgePort_STADIUM", "bridgeport", "sx", "BridgePort_STADIUM-sx.tdf07", "Bridgeport Supercross", "Bridgeport Stadium", "Bridgeport", "Evening, Clear"),
            new UxLevelRow("Fairview_STADIUM", "fairview", "ec", "Fairview_STADIUM-ec.tdf07", "Fairview Arena, Maxxis EnduroCross", "Fairview Arena", "Fairview Arena",
                "Challenge: Boulders, Log Piles, Tire Climbs, Water Crossings"),
            new UxLevelRow("Lincoln_STADIUM", "lincoln", "ec", "Lincoln_STADIUM-ec.tdf07", "Lincoln Memorial Arena, Maxxis EnduroCross", "Lincoln Memorial Arena", "Lincoln Memorial",
                "Challenge: Boulders, Log Piles, Mud Pit, Water Crossings"),
            // The two Minimoto stadiums (MM_LEVELS): mode "mm" races with the -mm.tdf07 as its line and behaves as "sx" everywhere except
            // the championship sub-scene. Names: MX07Tables' Minimoto events.
            new UxLevelRow("Dyson_STADIUM", "dyson", "mm", "Dyson_STADIUM-mm.tdf07", "Specter Arena Minimoto", "Specter Arena", "Specter Arena", ""),
            new UxLevelRow("Edgewater_STADIUM", "edgewater", "mm", "Edgewater_STADIUM-mm.tdf07", "Edgewater Arena Minimoto", "Edgewater Arena", "Edgewater", ""),
            // The four freestyle arenas (FMX_LEVELS): mode "fmx" has no race. Each is built as a free-ride track in a Beta_Fmx_Track_Slot_N
            // slot on the stock base's free-ride kit (Open Reflex lists it under FREE RIDE only). The tdf column names Untamed's AI freestyle
            // lines (AI/<Level>-fmx.tdf07): the terrain stage reads them, nothing ships them. Names: MX07Tables' Freestyle / Free Ride events.
            new UxLevelRow("RBWCenter_STADIUM", "rbwcenter", "fmx", "RBWCenter_STADIUM-fmx.tdf07", "RBW Center Freestyle", "RBW Center Arena", "RBW Center", ""),
            new UxLevelRow("Southbend_STADIUM", "southbend", "fmx", "Southbend_STADIUM-fmx.tdf07", "Southbend Arena Freestyle", "Southbend Arena", "Southbend Arena", ""),
            new UxLevelRow("THQSpectrum_STADIUM", "thqspectrum", "fmx", "THQSpectrum_STADIUM-fmx.tdf07", "THQ Spectrum Freestyle", "THQ Spectrum Arena", "THQ Spectrum", ""),
            new UxLevelRow("WestLake_STADIUM", "westlake", "fmx", "WestLake_STADIUM-fmx.tdf07", "West Lake Arena Freestyle", "West Lake Arena", "West Lake Arena", ""),
            // Untamed's loading compound (UI_Indoor, the front end's world, ridden while an event loads; its sub-scenes are Base and FreeRide
            // with 12 free-ride starts): mode "ui" builds as a freestyle arena does (IsFmx: a free-ride track in a Beta_Fmx_Track_Slot_N on the
            // stock base's free-ride kit, FREE RIDE only), with FreeRide as its second sub-scene and no AI line (tdf ""). Names: the importer's.
            new UxLevelRow("UI_Indoor", "compound", "ui", "", "Loading Compound", "Loading Compound", "Loading Compound", ""),
        };
        // Nationals (NAT_LEVELS, DESIGN 24): the outdoor *_WORLD levels whose national race line (AI/<Level>-nat.tdf07) becomes a Beta_Nat_Track_Slot_N
        // race slot. Kept out of Levels so every loop over the stadiums and arenas (the check run, the importer's tables) is unchanged; Level()
        // finds them. Built with the race build and mode "nat". Display = the MX07Tables EventLocation name (EventTypeId 10 = National).
        public static readonly UxLevelRow[] NatLevels =
        {
            new UxLevelRow("Sutherlin_Valley_WORLD", "sutherlin", "nat", "Sutherlin_Valley_WORLD-nat.tdf07", "Sutherlin Valley", "Sutherlin Valley", "Sutherlin Valley", "Morning, Sunny"),
            new UxLevelRow("Clearwater_WORLD", "clearwater", "nat", "Clearwater_WORLD-nat.tdf07", "Clearwater", "Clearwater", "Clearwater", "Evening, Clear"),
            new UxLevelRow("DelSol_World", "delsol", "nat", "DelSol_World-nat.tdf07", "Del Sol", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
            new UxLevelRow("CoyoteRidge_WORLD", "coyoteridge", "nat", "CoyoteRidge_WORLD-nat.tdf07", "Copper Valley", "Copper Valley", "Copper Valley", "Evening, Cloudy"),
            new UxLevelRow("Greenfield_WORLD", "greenfield", "nat", "Greenfield_WORLD-nat.tdf07", "Greenfield", "Greenfield", "Greenfield", "Afternoon, Cloudy"),
            new UxLevelRow("Kittery_Point_WORLD", "kittery", "nat", "Kittery_Point_WORLD-nat.tdf07", "Kittery Point", "Kittery Point", "Kittery Point", "Morning, Clear & Sunny"),
            new UxLevelRow("Lakewood_WORLD", "lakewood", "nat", "Lakewood_WORLD-nat.tdf07", "Lakewood", "Lakewood", "Lakewood", "Afternoon, Cloudy"),
            new UxLevelRow("PineLakes_WORLD", "pinelakes", "nat", "PineLakes_WORLD-nat.tdf07", "Pine Lakes", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            // Crawley Creek and Split Oak: the A Track (-nat); their B Track is a row of NatLineLevels
            new UxLevelRow("Crawley_Creek_WORLD", "crawley", "nat", "Crawley_Creek_WORLD-nat.tdf07", "Crawley Creek", "Crawley Creek", "Crawley Creek", "Night, Cloudy"),
            new UxLevelRow("Split_Oak_WORLD", "splitoak", "nat", "Split_Oak_WORLD-nat.tdf07", "Split Oak", "Split Oak", "Split Oak", "Afternoon, Clear & Sunny"),
        };
        // Second national race lines (NAT_LINE_LEVELS): a level with two race lines (-nat A Track, -nat1 B Track) builds the second as its own row
        // with the same disc name, its own short name and tdf. A disc name always means the A row (BY_DISC / SHORT leave these out); Level()
        // finds a B row by its short name only, WorkName keeps its stages in <Level>-nat1 and LevelKey (the build_info 'level') is the short
        // name. Crop, lift, tunnel boxes, edge rules and stock rows are keyed by disc and shared with the A row. Display = location + " B".
        public static readonly UxLevelRow[] NatLineLevels =
        {
            // MX07Tables National "Crawley Creek Nationals, B Track" (-nat1)
            new UxLevelRow("Crawley_Creek_WORLD", "crawleyb", "nat", "Crawley_Creek_WORLD-nat1.tdf07", "Crawley Creek B", "Crawley Creek B", "Crawley Creek", "Night, Cloudy"),
            // MX07Tables National "Split Oak Nationals, B Track" (-nat1)
            new UxLevelRow("Split_Oak_WORLD", "splitoakb", "nat", "Split_Oak_WORLD-nat1.tdf07", "Split Oak B", "Split Oak B", "Split Oak", "Afternoon, Clear & Sunny"),
        };
        // Outdoor freestyle worlds (FMXW_LEVELS, UNTAMED_FMX_OUTDOOR.md): Untamed's freestyle area of an outdoor *_WORLD level, built as a free-ride
        // track (Beta_Fmx_Track_Slot_N, mod.ini kind freeride) on its national's world pipeline (the same crop machinery, ground look, trees,
        // scenery, sky and water). Mode "fmx" (Base + ChampionshipFreestyle, the -fmx.tdf07 freestyle lines, the freestyle ramps, the Beta_Fmx
        // slot); the world machinery follows IsWorld. Like NatLineLevels the rows are not disc rows (the disc name still means the national):
        // Level() finds them by short name, LevelKey is the short name, WorkName <Level>-fmx, and the crop and lift rows are keyed by the short
        // name. Display = "<location> Freestyle" (mod.ini name "<display> (Untamed)"); freeride = the national's free-ride name.
        public static readonly UxLevelRow[] FmxWorldLevels =
        {
            new UxLevelRow("Sutherlin_Valley_WORLD", "sutherlin-fmx", "fmx", "Sutherlin_Valley_WORLD-fmx.tdf07", "Sutherlin Valley Freestyle", "Sutherlin Valley", "Sutherlin Valley", "Morning, Sunny"),
            new UxLevelRow("Clearwater_WORLD", "clearwater-fmx", "fmx", "Clearwater_WORLD-fmx.tdf07", "Clearwater Freestyle", "Clearwater", "Clearwater", "Evening, Clear"),
            new UxLevelRow("DelSol_World", "delsol-fmx", "fmx", "DelSol_World-fmx.tdf07", "Del Sol Freestyle", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
            new UxLevelRow("CoyoteRidge_WORLD", "coyoteridge-fmx", "fmx", "CoyoteRidge_WORLD-fmx.tdf07", "Copper Valley Freestyle", "Copper Valley", "Copper Valley", "Evening, Cloudy"),
        };
        // Free ride worlds (UNTAMED_FREERIDE.md): the whole Untamed *_WORLD terrain (5,760 ft square) as one free-ride track, on the freestyle
        // world machinery (IsFmxWorld holds for them), in a frame of its own: no crop and no shift (centre 0, 0), the heightfield 4,096
        // samples at 2 ft (UxLevelHf.res; the client reads the spacing from the terrain entity's GridResolution, as stock FR_Alpine's 2 ft).
        // Rows of their own like FmxWorldLevels: found by short name, LevelKey the short name, the work store <Level>-fr.
        public static readonly UxLevelRow[] FrWorldLevels = WithFrRutVariants(new[]       // (+ the dormant rut variants, "<display> Ruts": FrRutVariantPairs)
        {
            // (the first build, the hybrid delsol-fr: a 1 ft heightfield square inside the mesh, was removed 2026-11-20 on the owner's word)
            // the same world with its whole ground as mesh (FrMeshWorlds): a variant beside delsol-fr, not a replacement
            new UxLevelRow("DelSol_World", "delsol-fr-mesh", "fmx", "DelSol_World-fr.tdf07", "Del Sol Free Ride Mesh", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
            // the mesh world with Untamed's course surface on the heightfield for ruts, ridden at 100 % (FrRutWorlds; plan-option3 part B). The final Del Sol free ride: the only one installed (the owner, 2026-11-21)
            new UxLevelRow("DelSol_World", "delsol-fr-ruts", "fmx", "DelSol_World-fr.tdf07", "Del Sol Free Ride", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
            // the other worlds are all-mesh from the start (the owner's verdict on Del Sol, 2026-11-20): no hybrid row beside them
            new UxLevelRow("Sutherlin_Valley_WORLD", "sutherlin-fr", "fmx", "Sutherlin_Valley_WORLD-fr.tdf07", "Sutherlin Valley Free Ride", "Sutherlin Valley", "Sutherlin Valley", "Morning, Sunny"),
            new UxLevelRow("Clearwater_WORLD", "clearwater-fr", "fmx", "Clearwater_WORLD-fr.tdf07", "Clearwater Free Ride", "Clearwater", "Clearwater", "Evening, Clear"),
            new UxLevelRow("CoyoteRidge_WORLD", "coyoteridge-fr", "fmx", "CoyoteRidge_WORLD-fr.tdf07", "Copper Valley Free Ride", "Copper Valley", "Copper Valley", "Evening, Cloudy"),
            new UxLevelRow("Crawley_Creek_WORLD", "crawley-fr", "fmx", "Crawley_Creek_WORLD-fr.tdf07", "Crawley Creek Free Ride", "Crawley Creek", "Crawley Creek", "Night, Cloudy"),
            new UxLevelRow("Greenfield_WORLD", "greenfield-fr", "fmx", "Greenfield_WORLD-fr.tdf07", "Greenfield Free Ride", "Greenfield", "Greenfield", "Afternoon, Cloudy"),
            new UxLevelRow("Kittery_Point_WORLD", "kittery-fr", "fmx", "Kittery_Point_WORLD-fr.tdf07", "Kittery Point Free Ride", "Kittery Point", "Kittery Point", "Morning, Clear & Sunny"),
            new UxLevelRow("Lakewood_WORLD", "lakewood-fr", "fmx", "Lakewood_WORLD-fr.tdf07", "Lakewood Free Ride", "Lakewood", "Lakewood", "Afternoon, Cloudy"),
            new UxLevelRow("PineLakes_WORLD", "pinelakes-fr", "fmx", "PineLakes_WORLD-fr.tdf07", "Pine Lakes Free Ride", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            new UxLevelRow("Split_Oak_WORLD", "splitoak-fr", "fmx", "Split_Oak_WORLD-fr.tdf07", "Split Oak Free Ride", "Split Oak", "Split Oak", "Afternoon, Clear & Sunny"),
            // the seam test of plan-option3 (FrCourseWorlds): mesh ground with the heightfield ridden on the course material only
            new UxLevelRow("DelSol_World", "delsol-fr-course", "fmx", "DelSol_World-fr.tdf07", "Del Sol Free Ride Course", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
        }, r => r.shortName, (r, rut) => new UxLevelRow(r.disc, rut, r.mode, r.tdf, r.display + " Ruts", r.freeride, r.location, r.condition));
        // Event courses (plan-event-tracks.md, 2026-11-21; UxEvent.cs): Untamed's supermoto and opencross lap races inside a world, each its
        // own national race slot (mode "nat", Beta_Nat_Track_Slot_N, mod.ini kind national) cut out of the world like a national: a
        // LevelHf square keyed by the short name round the course, Base + Championship<E> + Exhibition<E> merged, Untamed's own start line
        // G8 carrying a synthesised drop gate (Untamed has no gate there). Rows like NatLineLevels (IsLineLevel holds for them): found by
        // short name only, LevelKey = the short name, WorkName = the tdf stem (<Level>-sm). Display = location + " Supermoto" / " Opencross";
        // condition = the national row's. Built and raced headless so far: delsol-sm, coyoteridge-opx (the pilots); the other rows are first
        // drafts from the plan's census (crop, sub-scenes), unbuilt.
        public static readonly UxLevelRow[] EventLevels =
        {
            new UxLevelRow("DelSol_World", "delsol-sm", "nat", "DelSol_World-sm.tdf07", "Del Sol Supermoto", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
            new UxLevelRow("CoyoteRidge_WORLD", "coyoteridge-opx", "nat", "CoyoteRidge_WORLD-opx.tdf07", "Copper Valley Opencross", "Copper Valley", "Copper Valley", "Evening, Cloudy"),
            // drafts (unbuilt)
            new UxLevelRow("Clearwater_WORLD", "clearwater-sm", "nat", "Clearwater_WORLD-sm.tdf07", "Clearwater Supermoto", "Clearwater", "Clearwater", "Evening, Clear"),
            new UxLevelRow("Crawley_Creek_WORLD", "crawley-sm", "nat", "Crawley_Creek_WORLD-sm.tdf07", "Crawley Creek Supermoto", "Crawley Creek", "Crawley Creek", "Night, Cloudy"),
            new UxLevelRow("Greenfield_WORLD", "greenfield-sm", "nat", "Greenfield_WORLD-sm.tdf07", "Greenfield Supermoto", "Greenfield", "Greenfield", "Afternoon, Cloudy"),
            new UxLevelRow("PineLakes_WORLD", "pinelakes-sm", "nat", "PineLakes_WORLD-sm.tdf07", "Pine Lakes Supermoto", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            new UxLevelRow("Split_Oak_WORLD", "splitoak-sm", "nat", "Split_Oak_WORLD-sm.tdf07", "Split Oak Supermoto", "Split Oak", "Split Oak", "Afternoon, Clear & Sunny"),
            new UxLevelRow("Sutherlin_Valley_WORLD", "sutherlin-opx", "nat", "Sutherlin_Valley_WORLD-opx.tdf07", "Sutherlin Valley Opencross", "Sutherlin Valley", "Sutherlin Valley", "Morning, Sunny"),
            new UxLevelRow("Kittery_Point_WORLD", "kittery-opx", "nat", "Kittery_Point_WORLD-opx.tdf07", "Kittery Point Opencross", "Kittery Point", "Kittery Point", "Morning, Clear & Sunny"),
            new UxLevelRow("Lakewood_WORLD", "lakewood-opx", "nat", "Lakewood_WORLD-opx.tdf07", "Lakewood Opencross", "Lakewood", "Lakewood", "Afternoon, Cloudy"),
            new UxLevelRow("Lakewood_WORLD", "lakewood-opx1", "nat", "Lakewood_WORLD-opx1.tdf07", "Lakewood Opencross B", "Lakewood", "Lakewood", "Afternoon, Cloudy"),
            new UxLevelRow("PineLakes_WORLD", "pinelakes-opx", "nat", "PineLakes_WORLD-opx.tdf07", "Pine Lakes Opencross", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            // phase W (wp-pilot, 2026-11-21): the five waypoint races, raced as Reflex's own WaypointRace (IsWaypointTrack): the same national race
            // build, but the -wp tdf ships as "<slot>-wp", the gates go into a "<slot>WaypointRace" sub-scene and there is no drop gate (the
            // engine's gate-less start in the -wp tdf's kind-4 chute). The pilot is kittery-wp; the other four are drafts (unbuilt)
            new UxLevelRow("Kittery_Point_WORLD", "kittery-wp", "nat", "Kittery_Point_WORLD-wp.tdf07", "Kittery Point Waypoint Race", "Kittery Point", "Kittery Point", "Morning, Clear & Sunny"),
            new UxLevelRow("DelSol_World", "delsol-wp", "nat", "DelSol_World-wp.tdf07", "Del Sol Waypoint Race", "Del Sol", "Del Sol", "Afternoon, Clear & Sunny"),
            new UxLevelRow("Sutherlin_Valley_WORLD", "sutherlin-wp", "nat", "Sutherlin_Valley_WORLD-wp.tdf07", "Sutherlin Valley Waypoint Race", "Sutherlin Valley", "Sutherlin Valley", "Morning, Sunny"),
            new UxLevelRow("Greenfield_WORLD", "greenfield-wp", "nat", "Greenfield_WORLD-wp.tdf07", "Greenfield Waypoint Race", "Greenfield", "Greenfield", "Afternoon, Cloudy"),
            new UxLevelRow("Split_Oak_WORLD", "splitoak-wp", "nat", "Split_Oak_WORLD-wp.tdf07", "Split Oak Waypoint Race", "Split Oak", "Split Oak", "Afternoon, Clear & Sunny"),
            // clearwater-oval (agent clearwater-oval, 2026-11-21): the paved oval of Clearwater's free ride world, which Untamed never raced.
            // The disc has no race line for it: the tdf name is the row's own and UxAuthored synthesises the line from the pavement (UxDiscLevel.ReadTdf)
            new UxLevelRow("Clearwater_WORLD", "clearwater-oval", "nat", "Clearwater_WORLD-oval.tdf07", "Clearwater Oval", "Clearwater", "Clearwater", "Evening, Clear"),
            // the authored tracks after it (UxAuthored.Rows): free ride layouts no Untamed event raced, their race
            // line synthesised from the ground by UxAuthored (the tdf name is the row's own). crawley-oval (agent crawley-oval, 2026-11-22): the
            // speedway ring round Crawley Creek's supermoto venue; the national's night as crawley-sm
            new UxLevelRow("Crawley_Creek_WORLD", "crawley-oval", "nat", "Crawley_Creek_WORLD-oval.tdf07", "Crawley Creek Speedway", "Crawley Creek", "Crawley Creek", "Night, Cloudy"),
            // pinelakes-road / pinelakes-road-down (agent pinelakes-road, 2026-11-22; UxAuthored.Waypoint.cs): Pine Lakes' paved mountain road from the
            // opencross junction to the supermoto car park, raced point to point as a WaypointRace, uphill and downhill (tdf names their own)
            new UxLevelRow("PineLakes_WORLD", "pinelakes-road", "nat", "PineLakes_WORLD-road.tdf07", "Pine Lakes Mountain Road", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            new UxLevelRow("PineLakes_WORLD", "pinelakes-road-down", "nat", "PineLakes_WORLD-roaddown.tdf07", "Pine Lakes Mountain Road Downhill", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            // pinelakes-lake (pinelakes-lake-road, 2026-12-01): the dirt lake road from the ski lodge round the lake to the dam, a waypoint run
            // (waypoint-roads, 2026-12-01) it goes left round the lake: "(left)"; the same road the other way is pinelakes-lake-right "(right)"
            new UxLevelRow("PineLakes_WORLD", "pinelakes-lake", "nat", "PineLakes_WORLD-lake.tdf07", "Pine Lakes Lake Road (left)", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            new UxLevelRow("PineLakes_WORLD", "pinelakes-lake-right", "nat", "PineLakes_WORLD-lakeright.tdf07", "Pine Lakes Lake Road (right)", "Pine Lakes", "Pine Lakes", "Afternoon, Sunny"),
            // splitoak-road-right (waypoint-roads, 2026-12-01): Split Oak's dirt road round the outside of the world clockwise, a waypoint run
            new UxLevelRow("Split_Oak_WORLD", "splitoak-road-right", "nat", "Split_Oak_WORLD-roadright.tdf07", "Split Oak Outer Road (right)", "Split Oak", "Split Oak", "Afternoon, Clear & Sunny"),
            new UxLevelRow("Split_Oak_WORLD", "splitoak-road-left", "nat", "Split_Oak_WORLD-roadleft.tdf07", "Split Oak Outer Road (left)", "Split Oak", "Split Oak", "Afternoon, Clear & Sunny"),
            // greenfield-trail-wp (greenfield-trail-waypoint, 2026-12-01): Greenfield's off-road trail end to end, a waypoint run (the lap greenfield-trail, raced as a National, was dropped 2026-12-02)
            new UxLevelRow("Greenfield_WORLD", "greenfield-trail-wp", "nat", "Greenfield_WORLD-trailwp.tdf07", "Greenfield Trail Run", "Greenfield", "Greenfield", "Afternoon, Cloudy"),
            // compound-race (2026-12-08): the owner's race round the loading compound's dirt lanes (UxAuthored.Path.cs); the compound's own
            // (empty) condition
            new UxLevelRow("UI_Indoor", "compound-race", "nat", "UI_Indoor-race.tdf07", "Loading Compound Race", "Loading Compound", "Loading Compound", ""),
        };
        /// Per event course (keyed by short name): Untamed's event (UxEvent.Kind), its championship and exhibition sub-scenes (both merged after
        /// Base), and the course's own hard-ground rule besides IsHardGround (a regex over the Untamed terrain material names, or null): the
        /// asphalt the plan's census found that IsHardGround misses (Greenfield's skid marks, Kittery's cobblestones). IsHardGround itself is
        /// not changed (the free ride worlds would change).
        public static readonly (string key, string kind, string champ, string exhibition, string extraHard)[] EventCourses =
        {
            ("delsol-sm", "Supermoto", "ChampionshipSupermoto", "ExhibitionSupermoto", null),
            ("coyoteridge-opx", "Opencross", "ChampionshipOpencross", "ExhibitionOpencross", null),
            ("clearwater-sm", "Supermoto", "ChampionshipSupermoto", "ExhibitionSupermoto", null),
            ("crawley-sm", "Supermoto", "ChampionshipSupermoto", "ExhibitionSupermoto", null),
            ("greenfield-sm", "Supermoto", "ChampionshipSupermoto", "ExhibitionSupermoto", "^GF_SkidTread\\d*$"),
            ("pinelakes-sm", "Supermoto", "ChampionshipSupermoto", "ExhibitionSupermoto", null),
            ("splitoak-sm", "Supermoto", "ChampionshipSupermoto", "ExhibitionSupermoto", null),
            ("sutherlin-opx", "Opencross", "ChampionshipOpencross", "ExhibitionOpencross", null),
            ("kittery-opx", "Opencross", "ChampionshipOpencross", "ExhibitionOpencross", "^Cobblestone_Test\\d*$"),
            ("lakewood-opx", "Opencross", "ChampionshipOpencross", "ExhibitionOpencross", null),
            ("lakewood-opx1", "Opencross1", "ChampionshipOpencross1", "ExhibitionOpencross1", null),
            ("pinelakes-opx", "Opencross", "ChampionshipOpencross", "ExhibitionOpencross", null),
            ("kittery-wp", WAYPOINT_KIND, "ChampionshipWaypointRace", "ExhibitionWaypointRace", null),
            ("delsol-wp", WAYPOINT_KIND, "ChampionshipWaypointRace", "ExhibitionWaypointRace", null),
            ("sutherlin-wp", WAYPOINT_KIND, "ChampionshipWaypointRace", "ExhibitionWaypointRace", null),
            ("greenfield-wp", WAYPOINT_KIND, "ChampionshipWaypointRace", "ExhibitionWaypointRace", null),
            ("splitoak-wp", WAYPOINT_KIND, "ChampionshipWaypointRace", "ExhibitionWaypointRace", null),
            // the oval (UxAuthored): no Untamed event; its dressing (floodlights, barrels) lives in the FreeRide sub-scene, merged as the championship;
            // its pavement CW_Oval_Track is hard ground (IsHardGround does not name it)
            ("clearwater-oval", "Oval", "FreeRide", "FreeRide", "^CW_Oval_Track$"),
            // the authored tracks after it (UxAuthored): Base + FreeRide, as the free ride world shows them. crawley-oval: its walls and the
            // supermoto's dressing are in FreeRide (the dressing standing on the ring is dropped by UxAuthored); the ring's asphalt named hard
            ("crawley-oval", "Speedway", "FreeRide", "FreeRide", "^CRAW_SM(Track01|StartLine)$"),
            // pinelakes-road(-down): the mountain road, a waypoint run (Base + FreeRide; its barricade poles are in Base); PL_Road01 is hard already
            ("pinelakes-road", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            ("pinelakes-road-down", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            // pinelakes-lake: the dirt lake road (Base + FreeRide; dirt deforms: no hard rule)
            ("pinelakes-lake", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            ("pinelakes-lake-right", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            // splitoak-road-right: the outer dirt road (Base + FreeRide; dirt deforms: no hard rule)
            ("splitoak-road-right", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            ("splitoak-road-left", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            // greenfield-trail-wp: the trail end to end (Base + FreeRide; dirt deforms: no hard rule)
            ("greenfield-trail-wp", WAYPOINT_KIND, "FreeRide", "FreeRide", null),
            // compound-race: Base + FreeRide, as the compound's free ride build shows them; the floor is dirt (no hard rule). Raced as a
            // Supercross (SX_KIND, the owner 2026-12-09: an indoor hall), still listed under the browser's EXTRAS
            ("compound-race", SX_KIND, "FreeRide", "FreeRide", null),
        };
        /// The EventCourses kind of a waypoint race (Untamed's EventType 14, Reflex's activity 6 WaypointRace).
        public const string WAYPOINT_KIND = "WaypointRace";
        /// is_waypoint_track(lv): an event course that races as Reflex's WaypointRace (phase W). False for every other row.
        public static bool IsWaypointTrack(UxLevelRow lv) => IsEventTrack(lv) && EventCourse(lv).kind == WAYPOINT_KIND;
        /// The EventCourses kind of a course raced as Reflex's Supercross (activity 1) on its national build: the race line ships as
        /// "<slot>-sx" (track type 1), mod.ini says kind supercross. The Loading Compound Race only.
        public const string SX_KIND = "Supercross";
        /// is_supercross_course(lv): an event course raced as a Supercross (SX_KIND). False for every other row.
        public static bool IsSupercrossCourse(UxLevelRow lv) => IsEventTrack(lv) && EventCourse(lv).kind == SX_KIND;
        /// An event course that gets no --ruts bedford by default (UxRuts lays Bedford's ruts along a start chute + one lap):
        /// every supermoto course (paved: a national's dirt ruts do not belong on it, and five of the six -sm race lines have no start
        /// chute, so all six are built the same way) and the opencross courses whose race line has no chute (started on their line G8:
        /// UxEvent). The other opencross courses keep the default; the waypoint races (no lap) and the authored tracks have their own rule.
        public static bool IsChutelessEvent(UxLevelRow lv) => IsEventTrack(lv) && !IsWaypointTrack(lv) && EventCourse(lv).kind != null &&
            (EventCourse(lv).kind == "Supermoto" || lv.shortName == "coyoteridge-opx" || lv.shortName == "pinelakes-opx");
        /// The suffix of the race line asset a level ships: "-wp" for a waypoint race (the core loads "<level>-wp", build_activity_track.c
        /// k_suffix[4]), else TdfSuffix(stem) as before.
        public static string RaceTdfSuffix(UxLevelRow lv, string stem) => IsWaypointTrack(lv) ? "-wp" : IsSupercrossCourse(lv) ? "-sx" : TdfSuffix(stem);
        /// is_event_track(lv): an event course row (EventLevels). False for every other row, so every rule guarded by it leaves them unchanged.
        public static bool IsEventTrack(UxLevelRow lv)
        {
            if (lv == null) return false;
            foreach (var r in EventLevels) if (r == lv || r.shortName == lv.shortName) return true;
            return false;
        }
        /// The EventCourses row of an event course (default when lv is not one: key null).
        public static (string key, string kind, string champ, string exhibition, string extraHard) EventCourse(UxLevelRow lv)
        {
            if (IsEventTrack(lv)) foreach (var c in EventCourses) if (c.key == lv.shortName) return c;
            return default;
        }

        /// GroundAllMesh: the free ride worlds (short names) whose whole ground is Untamed's terrain mesh, drawn and collided as terrain parts
        /// (no heightfield riding, no ruts). The importer's ground grid (LevelHf: 4,096 x 2 ft over the whole world) stays what every
        /// stage samples for a ground height; the heightfield the track ships is a flat token under the world (ShipHfSize / ShipHfRes).
        public static readonly string[] FrMeshWorlds = WithFrRutVariants(new[] { "delsol-fr-mesh", "delsol-fr-ruts", "sutherlin-fr", "clearwater-fr", "coyoteridge-fr", "crawley-fr", "greenfield-fr", "kittery-fr", "lakewood-fr", "pinelakes-fr", "splitoak-fr" });
        /// WideClusters (2026-11-20, the nine worlds' pilot): all-mesh worlds whose ground clusters may be this wide (half size in x and z,
        /// ft) while their height stays within the free ride limit (64 ft half): flat ground packs into fewer clusters. The core holds
        /// 20,000 static collision objects (ground clusters + every object's clusters, core build_world.c); past that the world aborts on
        /// load ("the static object vector is full"). Only worlds that need it: every other world keeps the cubic 64 ft limit and its bytes.
        public static readonly Dictionary<string, double> FrWideClusters = WithFrRutVariants(new Dictionary<string, double> { { "lakewood-fr", 128.0 } });
        public static double FrWideClusterHalf(UxLevelRow lv) => lv != null && IsFrMeshWorld(lv) && FrWideClusters.TryGetValue(lv.shortName, out double h) ? h : 0;
        /// CourseRuts (plan-option3 part B, 2026-11-20): all-mesh worlds (also in FrMeshWorlds: every stage works as on the mesh world, on the
        /// same ground grid) that ship the ground grid as their heightfield instead of the flat token: Untamed's course surface
        /// (IsFrCourseMaterial) that the grid follows within FR_RUT_FIT_FT leaves the mesh parts and is ridden on the heightfield, with a
        /// soft softness mask, so ruts form; everywhere else the heightfield dips under the mesh (UxBuildTrack.RutHeights). The world is
        /// ridden at Untamed's size (FrMapScalePercent 100: the owner, 2026-11-20, after riding it at 75 %).
        public static readonly string[] FrRutWorlds = WithFrRutVariantNames(new[] { "delsol-fr-ruts" });
        public static bool IsFrRutWorld(UxLevelRow lv) => lv != null && Array.IndexOf(FrRutWorlds, lv.shortName) >= 0;
        /// RutVariants (agent ruts, 2026-11-21; the owner's word of 2026-11-20: "build the nine as mesh worlds, with the rut variant ready
        /// behind the row list"): the rut variant of each of the nine all-mesh worlds, made as delsol-fr-ruts is made from delsol-fr-mesh.
        /// DORMANT: a variant is buildable by name (the check harness, --levels <rut>) and nothing else lists or installs it (the client's
        /// Untamed import screen has no free ride row at all; a free ride world reaches the game only when its build is copied into
        /// Mods/Tracks/Untamed by hand). Every per-world table keyed by the mesh row's short name gets the variant's row by
        /// WithFrRutVariants (the mesh row's lift, crop, start pin, options, life, sounds, sound sub-scenes, wide clusters, world size,
        /// ramp and groove rows), so a fix made later to the mesh row carries over. Columns: (variant, its mesh world, the course material
        /// rule (IsFrCourseMaterial: Untamed's own course surface on that world, measured per world:
        /// the general Del Sol rule ^[A-Za-z]+_Nat[0-9]+$ selects only Sutherlin's SV_Nat01), a box (x0, x1, z0, z1, Untamed = world ft)
        /// whose course triangles stay mesh, or null: the freestyle compound, which stays mesh as on Del Sol (the owner, 2026-11-20)).
        /// Del Sol's own rows are not in this table and are unchanged.
        static (string rut, string mesh, string course, double[] keepMesh)[] FrRutVariantPairs() => new (string, string, string, double[])[]
        {
            ("sutherlin-fr-ruts", "sutherlin-fr", "^SV_(Nat01|OPX_Ruts)$", new[] { -1154.0, 286.0, 1329.0, 2668.0 }),       // national, opencross ruts; freestyle box
            ("clearwater-fr-ruts", "clearwater-fr", "^CW_National$", new[] { -208.0, 1059.0, 1199.0, 2539.0 }),              // national (the freestyle compound is CW_National too: its box stays mesh)
            ("coyoteridge-fr-ruts", "coyoteridge-fr", "^CR_(Nat|OpenCross_Base|OpenCross_River)$", null),                    // national, opencross (CR_Freestyle and CR_Nat_Pits stay mesh)
            ("crawley-fr-ruts", "crawley-fr", "^CRAW_SMDirt01(_Shadow)?$", null),                                           // A and B national and the supermoto's dirt
            ("greenfield-fr-ruts", "greenfield-fr", "^GF_(NatRuts|Ruts01)$", null),                                         // national, the supermoto's dirt
            ("kittery-fr-ruts", "kittery-fr", "^KP_(Ruts01|OPXRuts01)$", null),                                             // national, opencross (KP_Ruts02 / KP_RutsFreestyle: the freestyle areas)
            ("lakewood-fr-ruts", "lakewood-fr", "^LW_NatRuts01$", null),                                                    // national and the two opencross lines
            ("pinelakes-fr-ruts", "pinelakes-fr", "^PL_Ruts0[12]$", null),                                                  // national + supermoto dirt (01), opencross (02)
            ("splitoak-fr-ruts", "splitoak-fr", "^SO_Ruts01$", null),                                                       // A and B national, the supermoto's dirt
        };
        /// The mesh world of a dormant rut variant (FrRutVariantPairs), or null.
        public static string FrRutMeshOf(string shortName)
        {
            foreach (var v in FrRutVariantPairs()) if (v.rut == shortName) return v.mesh;
            return null;
        }
        /// A dormant rut variant's own course material rule and keep-mesh box (null, null for every other row).
        public static string FrRutCourseRule(UxLevelRow lv) { if (lv != null) foreach (var v in FrRutVariantPairs()) if (v.rut == lv.shortName) return v.course; return null; }
        public static double[] FrRutKeepMeshBox(UxLevelRow lv) { if (lv != null) foreach (var v in FrRutVariantPairs()) if (v.rut == lv.shortName) return v.keepMesh; return null; }
        /// rows + a copy of each row whose key is a mesh world of FrRutVariantPairs, keyed by its variant (after the rows, table order).
        static T[] WithFrRutVariants<T>(T[] rows, Func<T, string> key, Func<T, string, T> asVariant)
        {
            var o = new List<T>(rows);
            foreach (var v in FrRutVariantPairs())
                foreach (var r in rows) if (key(r) == v.mesh) o.Add(asVariant(r, v.rut));
            return o.ToArray();
        }
        static string[] WithFrRutVariants(string[] names) => WithFrRutVariants(names, s => s, (s, rut) => rut);
        static Dictionary<string, V> WithFrRutVariants<V>(Dictionary<string, V> d)
        {
            foreach (var v in FrRutVariantPairs()) if (d.TryGetValue(v.mesh, out V x)) d[v.rut] = x;
            return d;
        }
        static string[] WithFrRutVariantNames(string[] names)
        {
            var o = new List<string>(names);
            foreach (var v in FrRutVariantPairs()) o.Add(v.rut);
            return o.ToArray();
        }
        /// For the other files' per-world tables (UxFrLife, UxFrSound, UxTrackOptions): the same rule.
        public static string[] WithFrRutVariantsOf(string[] names) => WithFrRutVariants(names);
        public static Dictionary<string, V> WithFrRutVariantsOf<V>(Dictionary<string, V> d) => WithFrRutVariants(d);
        public static T[] WithFrRutVariantsOf<T>(T[] rows, Func<T, string> key, Func<T, string, T> asVariant) => WithFrRutVariants(rows, key, asVariant);
        /// The track's default MAP SCALE in percent (mod.ini map_scale; the client's BASE SCALE, TrackMod.mapScaleBase): 100 for every
        /// world, so no key is written. A world meant to be ridden smaller or larger by default returns its percent here (50 .. 200).
        /// The FREE RIDE worlds stay at 100 on purpose (the owner, 2026-12-10, after the players' poll that put the nationals at 85 %: see
        /// NationalMapScalePercent): they stay large, so the national lap inside a free ride world is bigger than the official national
        /// track of the same place. That difference is intended, not a bug: do not "fix" one to match the other.
        public static int FrMapScalePercent(UxLevelRow lv) => 100;

        /// THE NATIONALS' SCALE (2026-12-10, the players' poll; the owner: "all untamed national tracks should be default at 85% scale. Make
        /// that the new 100%"): the 12 national tracks (NatLevels + NatLineLevels: the A and B lines) ride at 85 % of Untamed's size by
        /// default; the MAP SCALE row's 100 % is that 85 % (a BASE SCALE, as an Alive race level's 110 %). The client applies it by the
        /// track's folder (TrackMods.ApplyUntamedNationalBase: Mods/Tracks/Untamed/<short>[-v<n>], kind National), not by mod.ini, so every
        /// copy imported before this (no map_scale key, the same track files and hashes) gets it with no re-import.
        /// The free ride worlds do not follow it (FrMapScalePercent).
        public const int NationalMapScalePercent = 85;
        /// Whether a short name ("clearwater", "crawleyb") is one of the 12 national tracks (A or B line).
        public static bool IsNationalShortName(string shortName)
        {
            if (string.IsNullOrEmpty(shortName)) return false;
            foreach (var lv in NatLevels) if (lv.shortName == shortName) return true;
            foreach (var lv in NatLineLevels) if (lv.shortName == shortName) return true;
            return false;
        }
        /// Whether a short name ("kittery-opx", "lakewood-opx1") is one of Untamed's 6 opencross courses (EventCourses kind Opencross*).
        public static bool IsOpencrossShortName(string shortName)
        {
            if (string.IsNullOrEmpty(shortName)) return false;
            foreach (var c in EventCourses) if (c.key == shortName) return c.kind != null && c.kind.StartsWith("Opencross", StringComparison.Ordinal);
            return false;
        }
        /// A rut world's course triangle rides on the heightfield when the ground grid is within this of it at every sample point (ft).
        public const double FR_RUT_FIT_FT = 0.45;
        /// A rut world's heightfield off the course: FR_RUT_RING samples around the course FR_RUT_RING_DROP_FT under the ground, the rest
        /// FR_RUT_DIP_FT (or up to 1 ft more: whole feet) under the lowest ground of its 3 x 3 neighbours.
        public const int FR_RUT_RING = 1;
        public const double FR_RUT_RING_DROP_FT = 0.10, FR_RUT_DIP_FT = 3.0;
        /// CourseHeightfield (plan-option3, 2026-11-20): free ride worlds whose heightfield is ridden only on Untamed's own course surface
        /// (the terrain materials of FrCourseMaterial: the national's and the supermoto's dirt, for ruts); every other triangle of the
        /// world is a terrain part, as on an all-mesh world, and the heightfield lies under it. Square, lift and build as the hybrid's.
        public static readonly string[] FrCourseWorlds = { "delsol-fr-course" };
        public static bool IsFrCourseWorld(UxLevelRow lv) => lv != null && Array.IndexOf(FrCourseWorlds, lv.shortName) >= 0;
        /// A free ride world whose ground is (mostly) mesh: the mesh ground's own rules apply (hard ground parts, drive-on materials,
        /// own-texture materials, zone values, the core's MESH GROUND marker, Untamed's own tree heights).
        public static bool IsFrMeshGround(UxLevelRow lv) => IsFrMeshWorld(lv) || IsFrCourseWorld(lv);
        /// MESH GROUND RESEAT (issue #60; core/game/map_scale.h RESEAT): the mesh-ground worlds whose marker also carries flags bit 1. The core
        /// then seats the roam line's raised runs (a lap through a hangar, a tunnel or a tent, under an arch: the highest-ground cast puts
        /// those nodes on the roof) on the floor under them, and a bike respawned at such a node lands on that floor (mesh_ground_height.c
        /// mg_reseat_runs, rx_ms_mesh_ground_respawn_y). Opt-in per world, after its own look: Del Sol (delsol-fr-mesh, delsol-fr-ruts),
        /// Crawley and the others keep the plain marker (flags 1) and their riders' behaviour; a core without the rule ignores the bit.
        /// Kittery Point (issue #62): the national lap runs through KP_NationalTunnel (-1,141, 151, 393), and its nodes 169 - 170 in the
        /// tunnel sat on the tunnel's roof, 29 ft over the floor, so every rider riding the lap through it lost its target there (13 of 13
        /// passes in three 6-minute runs). RESEAT moves 12 nodes, in runs that rose 28 - 64 ft over the line either side of them: those
        /// two, the national's node 69 under Kittery_Footbridge_01, the opencross lap's nodes 10 - 14 under KP_SpanBridge and 411 - 412
        /// under KP_Bridge_Overpass, and free ride section 2's nodes 26 - 27 off KP_Wooden_Bridge's roof onto its deck.
        /// Lakewood (issue #64): its free ride line passes under the railway trestles, and three nodes were seated on them, 101 - 231 ft over
        /// the ground under them (section 5 node 53 at (2691, -2604), section 12 nodes 4 and 23 at (1486, 1166) and (1737, 572)): a rider
        /// targeting one lost it (the target test, 15 ft) and one put down there by a respawn would stand on the trestle. RESEAT puts the three
        /// on the ground under them (one rider of three 3-minute runs passed section 12's and kept the line where the baseline's lost it).
        /// Left on the trestles: section 12's nodes 5 - 6 (the raised run there, nodes 4 - 15, also holds the hill beyond, so the height the
        /// rule interpolates lies 30 ft under the ground under them) and the opencross laps' node 8 (2017, -263) over the lap (the lap runs on
        /// downhill and never comes back within the step of node 7).
        /// Split Oak (issue #65): the core seated 17 nodes of two lines on roofs. The supermoto lap runs through the factory (-461, 245,
        /// -1754 .. -1669) and its nodes 229 - 235 sat on the factory's roof, 45.8 ft over the floor; its node 76 sat on the finish arch
        /// (SuperMotoFinishSign), 41 ft over Supermoto_Steel_Bridge under it; the waypoint route runs through both covered bridges over the
        /// brook, CoveredBridge_Smaller (-2180, 220, -12) on Untamed's own line and SO_CoveredBridge_02 (-1966, 246, 1521) on the route's dry
        /// way from gate 5 to gate 6 (UxFrLines.RouteVias), and its nodes on the two decks sat on their roofs, 23 - 27 ft over the decks.
        /// RESEAT moves those 17 nodes and no other, onto the floor and the decks under the roofs. In three 6-minute runs of 9 - 11 AI riders,
        /// without -> with it: factory passes on which nodes 230 - 236 were a rider's target 0 of 19 -> 14 of 16, wreck resets in the factory
        /// 6 -> 3; waypoint route drops at the two bridges 22 -> 0 (14 of them one rider picking the route up and dropping it again on the small
        /// bridge's roof); course runs given up within a second 60 -> 46; AI resets 260 -> 251; drownings 1 -> 0 (a rider who lost the route
        /// on the large bridge's roof fell into the brook beside it). Riders still crash at both bridges (UxFrLines.RouteVias): on the small
        /// one, Untamed's own line, riders come over the crest before it at 80 - 90 ft/s.
        /// Pine Lakes (issue #66): the opencross lap's nodes 367 - 368 at (-670, -582) sat on the beam of the supermoto finish gantry over
        /// the start straight (SuperMotoFinishStraight 5216436, ChampionshipNational), 54.5 ft over nodes 366 and 369, so a rider reaching
        /// them lost the lap and the lost-lap reset put him on the beam: in five 3-minute runs of 9 - 13 riders 9 course runs from node
        /// 366 ended at once (0 s) and 3 resets put a rider on nodes 365 - 369. RESEAT moves those two nodes and no other (0 and 0 in the
        /// same runs). The decks stay, as their nodes start no run: the dam's crest road (free ride sections 2 and 50, the opencross lap's
        /// nodes 79 - 95, level with its banks at 1,279.3 ft), the national's upper lap over PL_NationalTunnel (node 498, level with 497
        /// and 499; the lower lap has no node in the tunnel), the supermoto's two steel bridges and its wedge ramp (3 - 5 ft up). On the
        /// dormant rut variant the start straight is the shipped course heightfield, which RESEAT's floor cast does not see: the two nodes
        /// stay on the beam there.
        public static readonly string[] FrMeshGroundReseatWorlds = WithFrRutVariants(new[] { "greenfield-fr", "kittery-fr", "lakewood-fr", "splitoak-fr", "pinelakes-fr" });
        public static bool IsFrMeshGroundReseat(UxLevelRow lv) => IsFrMeshGround(lv) && Array.IndexOf(FrMeshGroundReseatWorlds, lv.shortName) >= 0;
        /// LAMP LIGHT MAPS (issue #65; UxMaterials): the free ride worlds on which a material's light map / AO slot keeps its 'ao' role texture
        /// when the stage's pick for that slot is a lamp-light map (black on most of its texels). Split Oak's covered bridges: the program of
        /// SO_CoveredBridge_Cement / _Cement_03 draws 0.5 ramp x lerp(Cement x SO_CoveredBridge02_AO, Cement3, 0.3) + 0.1 x SO_CoveredBridge02_Lt
        /// (the pools of the bridge's lamps, black on 81 % / 94 % of its texels, ADDED at 0.1); the stage multiplied the cement by it, so the
        /// small bridge's piers drew black on 62 % of their 10,902 ft2 and the large bridge's deck on 80 % of its 8,490 ft2. Opt-in per world:
        /// every other track keeps its materials, byte for byte.
        public static readonly string[] FrLampLightMapWorlds = WithFrRutVariants(new[] { "splitoak-fr" });
        /// is_course_material(lv, material): an Untamed terrain material that is course surface on a course-heightfield world (Del Sol:
        /// DS_Nat01, the national's and the supermoto's dirt; measured 3.5 % of the world).
        /// A dormant rut variant of the nine (FrRutVariantPairs) has its own rule, read from its world's data.
        public static bool IsFrCourseMaterial(UxLevelRow lv, string material) => (IsFrCourseWorld(lv) || IsFrRutWorld(lv)) && material != null &&
            System.Text.RegularExpressions.Regex.IsMatch(material, FrRutCourseRule(lv) ?? "^[A-Za-z]+_Nat[0-9]+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        /// is_fr_mesh_world(lv): a free ride world with the GroundAllMesh flag.
        public static bool IsFrMeshWorld(UxLevelRow lv) => lv != null && Array.IndexOf(FrMeshWorlds, lv.shortName) >= 0;
        /// FETCH-LANE COMPOSITES (issue #65; UxShaderProg.AnalyseComposite fetchLanes, UxMaterials' --composite bake): the free ride worlds
        /// whose composite programs are read through the texture fetch's destination swizzle. 14 of Split Oak's 15 sponsor tent materials
        /// (Big_Tent_*, Tent_*: 38 entities, 131,470 ft2 of cloth) fetch their logo as r0.xwyz and draw lerp(the cloth's literal colour, logo.rgb,
        /// logo.a) (Tent_ECC_Blue over (0.122, 0.145, 0.380), Tent_N-Style_Red over (0.455, 0.129, 0.129), Big_Tent_HydroDynamics over a 0.510
        /// grey); the rule wanted an xyz fetch, so they drew the raw logo, 46 - 85 % of the canopy under 0.03 (0 % now). THQTentConstant_Red
        /// (xyzw, another code shape) is not one of them. The same read bakes the flag towers' FlagTowerBanner and the camera towers'
        /// TO_STower_Sponsor_01 (their Default sponsor texture over a 0.549 / 0.847 grey: 12 entities, 365 ft2). Opt-in per world: every other
        /// track keeps its materials, byte for byte (the same tents stand on the other worlds and the nationals, not looked at here).
        public static readonly string[] FrFetchLaneCompositeWorlds = WithFrRutVariants(new[] { "splitoak-fr" });
        /// is_hard_ground(material): an Untamed terrain material that is hard ground (asphalt, a paved road, the supermoto kerbs: DS_Asphalt01,
        /// DS_Road01, DS_SMWedge01), by name; a dirt road (DS_DirtRoad01) is not. An all-mesh world gives this ground its own parts, drive-on
        /// material and zone values. Also (2026-11-20, the other worlds): supermoto pavement and paved roads or lots named without a digit
        /// (CW_SuperMoto, CW_Road, CW_Carnival_Parking, CR_RoadPavement); a dirt road (CW_Dirt_Road) still is not. Crawley Creek's supermoto
        /// pavement by its exact names (CRAW_SMTrack01, CRAW_SMStartLine; its CRAW_SMDirt01 is the supermoto's dirt). Kittery Point's KP_Sidewalk01. Greenfield's lane-marked highway (GF_Highway01).
        /// Pine Lakes' kerbs and the skid marks on its paved supermoto (PL_Curb, PL_SkidTread: worlds-a 2026-11-21; its PL_Rubble stays dirt).
        public static bool IsHardGround(string material) => material != null &&
            System.Text.RegularExpressions.Regex.IsMatch(material, @"asphalt|smwedge|supermoto|pavement|parking|(?<!dirt_?)road(\d|$)|^CRAW_SM(Track|StartLine)\d*$|^KP_Sidewalk\d*$|^GF_Highway\d*$|^PL_(Curb|SkidTread)\d*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        /// The client's rule for tyre marks on a terrain part (Content/ReflexScenery.cs, the scenery shader's _RFX_GROUND_TRACKS): a part
        /// material "UXT_<Untamed terrain material>" shows them only when that material is dirt: not rock, logs or log ends
        /// (UxTerrainStage.MaterialRole: an EnduroCross course's rock piles, a free ride world's rock faces) and not hard ground
        /// (IsHardGround, or any event course's own rule, EventCourses.extraHard: those are exact names). By name alone, so tracks
        /// that are already installed need no new import.
        /// A world built with --part-look hf / hf-blend (every free ride world) re-cuts its parts onto UxPartLook's own materials, which
        /// take the same rule: UXP_<short>_Dirt (every dirt group) and UXP_<short>_Trk_<material> (track paint) take marks;
        /// UXP_<short>_Own_<texture> (a ground texture of its own: ruts, gravel, but also asphalt and roads) goes by its texture's name
        /// (without the _Shade<C> / _Flat / _D<a>x<b> suffixes UxPartLook.OwnTextures adds);
        /// UXP_<short>_Rock* (hf-blend's rock) and every other UXP_ material (tinted copies of scenery) do not.
        public static bool PartTakesTyreMarks(string partMaterial)
        {
            if (partMaterial == null) return false;
            string m;
            if (partMaterial.StartsWith("UXT_", StringComparison.Ordinal)) m = partMaterial.Substring(4);
            else if (partMaterial.StartsWith("UXP_", StringComparison.Ordinal))
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(partMaterial, "^UXP_.+_Dirt$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return true;
                var pm = System.Text.RegularExpressions.Regex.Match(partMaterial, "^UXP_.+?_(?:Trk|Own)_(.+?)(?:_Shade[A-Z]|_Flat)?(?:_D\\d+x\\d+)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (!pm.Success) return false;
                m = pm.Groups[1].Value;
            }
            else return false;
            if (UxTerrainStage.MaterialRole(m) != "dirt" || IsHardGround(m)) return false;
            // logs under any spelling (the role's rule wants the name to END in log(s) / log end(s); "Logs01" or "Log_Bark" would pass as dirt)
            if (System.Text.RegularExpressions.Regex.IsMatch(m, "log(?!o|ic)|bark", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return false;
            foreach (var c in EventCourses)
                // (any case: an Own_ material carries the lower-case texture name, gf_skidtread01 for GF_SkidTread01)
                if (c.extraHard != null && System.Text.RegularExpressions.Regex.IsMatch(m, c.extraHard, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return false;
            return true;
        }
        /// The DriveOnMaterial ids an all-mesh world's terrain parts carry (the level's AudioTerrainZoneManager MaterialList: the client plays
        /// material id + 8 for a wheel on a collision entity): 0 is the base's own "Rock" (the asphalt drive-on sound); FR_MESH_DRIVE_ON_DIRT
        /// is filled with a copy of the terrain's dirt zone (UxBuildTrack), so dirt as mesh sounds like dirt.
        public const long FR_MESH_DRIVE_ON_HARD = 0, FR_MESH_DRIVE_ON_DIRT = 1;
        /// The token heightfield of an all-mesh world: FR_MESH_TOKEN_SIZE samples over the ground grid's square (Del Sol: 2,048 x 4 ft =
        /// 8,192 ft, so the terrain's x / z box, which the core uses as the world's bounds, still holds the whole world), flat at 0 ft,
        /// FR_MESH_TOKEN_DROP_FT under the lowest ground (the level's lift carries the drop).
        public const int FR_MESH_TOKEN_SIZE = 2048;
        public const double FR_MESH_TOKEN_DROP_FT = 60.0;
        /// The samples a side of the heightfield the track ships: HfSize, or the token's on an all-mesh world.
        public static int ShipHfSize(UxLevelRow lv = null) => IsFrMeshWorld(lv) && !IsFrRutWorld(lv) ? FR_MESH_TOKEN_SIZE : HfSize(lv);
        /// ft per sample of the heightfield the track ships (the terrain entity's GridResolution): HfRes, or the token's.
        public static int ShipHfRes(UxLevelRow lv = null) => IsFrMeshWorld(lv) && !IsFrRutWorld(lv) ? (int)(HfExtent(lv) / FR_MESH_TOKEN_SIZE) : HfRes(lv);
        /// is_fr_world(lv): a free ride world row (FrWorldLevels).
        public static bool IsFrWorld(UxLevelRow lv)
        {
            if (lv == null) return false;
            foreach (var r in FrWorldLevels) if (r == lv || r.shortName == lv.shortName) return true;
            return false;
        }
        /// FMXW_START: the free-ride pose of each freestyle world, pinned: the Untamed start entity (type, Index); the 12 synthesised starts are
        /// laid out on its +x axis first (ux_entities tries that layout first).
        public static readonly (string key, string type, long index, string layout)[] FmxWorldStart = WithFrRutVariants(new (string key, string type, long index, string layout)[]       // (+ the dormant rut variants)
        {
            ("sutherlin-fmx", "StartEntityFreestyleRSData", 1, "+x"), ("clearwater-fmx", "StartEntityFreestyleRSData", 1, "+x"),
            ("delsol-fmx", "StartEntityFreestyleRSData", 4, "+x"), ("coyoteridge-fmx", "StartEntityFreestyleRSData", 3, "+x"),
            // the mesh-ground worlds start where Untamed's own Free Ride does: its first free ride start (Del Sol: x -401, z 737, the middle of
            // the world), not the freestyle compound
            ("delsol-fr-mesh", "StartEntityFreeRideRSData", 1, "+x"), ("delsol-fr-course", "StartEntityFreeRideRSData", 1, "+x"), ("delsol-fr-ruts", "StartEntityFreeRideRSData", 1, "+x"),
            ("sutherlin-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("clearwater-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("coyoteridge-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("crawley-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("greenfield-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("kittery-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("lakewood-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("pinelakes-fr", "StartEntityFreeRideRSData", 1, "+x"),
            ("splitoak-fr", "StartEntityFreeRideRSData", 1, "+x"),
        }, p => p.key, (p, rut) => (rut, p.type, p.index, p.layout));
        /// FMXW_RIDE_OWN: freestyle-world ramps that ride on their own Untamed collision (UxFreestyle, by entity name).
        public static readonly (string key, string name)[] FmxWorldRideOwn = WithFrRutVariants(new (string key, string name)[] { ("clearwater-fmx", "Clearwater_Freestyle_VertWall"), ("clearwater-fr", "Clearwater_Freestyle_VertWall") },
            p => p.key, (p, rut) => (rut, p.name));
        /// FMXW_GROOVE_RX: a freestyle world's own groove material besides NAT_TRACK_RX (UxDirtLook's extra groove; Del Sol none), or null.
        /// Also an event course's own groove (EventGrooveRx): a course without a kind-4 chute has no race corridor for the dirt look, so its
        /// dirt section's material is named (null for every other row: nothing changes for them).
        public static string FmxWorldGrooveRx(UxLevelRow lv) => IsFmxWorld(lv) && (lv.shortName == "coyoteridge-fmx" || lv.shortName == "coyoteridge-fr" || FrRutMeshOf(lv.shortName) == "coyoteridge-fr") ? "^CR_Freestyle$" : EventGrooveRx(lv);
        /// EVENT_GROOVE_RX: per event course (short name) the Untamed terrain material(s) of its dirt section, the dirt look's groove when the
        /// tdf has no kind-4 chute and the square holds no national groove (NAT_TRACK_RX) material ("dirt look nat: the track region is
        /// empty"). Del Sol's DS_Nat01 matches NAT_TRACK_RX by itself.
        public static readonly (string key, string rx)[] EventGrooveRxs =
        {
            ("splitoak-sm", "^SO_Ruts01$"),
            ("clearwater-sm", "^CW_Dirt_Road$"),          // courses-a: its dirt section (CW_SuperMoto is the asphalt, CW_Base the verge)
            ("crawley-sm", "^CRAW_SMDirt\\d*$"),          // courses-a: its dirt section (CRAW_SMTrack01 is the asphalt)
            ("crawley-oval", "^CRAW_SMDirt\\d*$"),        // crawley-oval: the supermoto's dirt sections in its square, drawn as track dirt as on crawley-sm
            ("greenfield-trail-wp", "^GF_Trail$"),       // greenfield-trail-wp: the trail drawn as track dirt
            ("greenfield-sm", "^GF_Ruts01$"),             // courses-a: its dirt section (GF_SkidTread01 / GF_AirportPavement the asphalt)
            ("pinelakes-opx", "^PL_Ruts0[12]$"),          // courses-b: the opencross ruts (PL_Ruts02) and the supermoto / national ruts in the square (PL_Ruts01)
        };
        public static string EventGrooveRx(UxLevelRow lv)
        {
            if (!IsEventTrack(lv)) return null;
            foreach (var r in EventGrooveRxs) if (r.key == lv.shortName) return r.rx;
            return null;
        }

        /// CHAMPIONSHIP_SUBSCENE[mode] (DESIGN 5.2, 24, 25; FREESTYLE.md).
        public static string ChampionshipSubscene(string mode)
        {
            switch (mode)
            {
                case "sx": return "ChampionshipSupercross"; case "ec": return "ChampionshipEndurocross"; case "mm": return "ChampionshipMinimoto";
                case "nat": return "ChampionshipNational"; case "fmx": return "ChampionshipFreestyle";
                case "ui": return "FreeRide";             // the loading compound: Base + FreeRide (it has no championship sub-scene)
            }
            throw new UxException("unknown race mode " + mode);
        }
        /// LEVEL_CHAMPIONSHIP_SUBSCENE: a second race line keeps its own fences / bales / pillons in <L>ChampionshipNational1 (keyed by LevelKey).
        static readonly KeyValuePair<string, string>[] LevelChampionshipSubscene =
        {
            new KeyValuePair<string, string>("crawleyb", "ChampionshipNational1"), new KeyValuePair<string, string>("splitoakb", "ChampionshipNational1"),
        };
        /// championship_subscene(lv): the Untamed championship sub-scene (short name) a level's race build merges with <L>Base.
        public static string ChampionshipSubscene(UxLevelRow lv)
        {
            if (IsEventTrack(lv)) return EventCourse(lv).champ;      // an event course: Championship<E> (EventCourses)
            string key = LevelKey(lv);
            foreach (var kv in LevelChampionshipSubscene) if (kv.Key == key) return kv.Value;
            return ChampionshipSubscene(lv.mode);
        }
        /// LEVEL_OTHER_LINE_EXHIBITION: level_key -> (this line's Exhibition sub-scene, the other line's). Crawley A's Championship sub-scene also
        /// holds 4 YellowPillon markers of the B line; the race build drops the championship entities the other line's Exhibition has and
        /// this line's lacks (ux_level rule 'other_line').
        /// fix-lakewood: Lakewood's two opencross layouts cross each other twice, and each layout's Championship sub-scene also holds the
        /// other's course markers, among them the barrier rows that close the other layout's edge where it crosses (ChampionshipOpencross1
        /// holds layout A's closers standing ACROSS layout B's course at S10 n3-n8 and S7 n53-n56; Untamed's race area ExhibitionOpencross1
        /// has none of them). Keyed by the event short name (LevelKey of an event row): new keys, nothing else changes.
        static readonly (string key, string own, string other)[] LevelOtherLineExhibition = { ("Crawley_Creek_WORLD", "ExhibitionNational", "ExhibitionNational1"),
            ("lakewood-opx1", "ExhibitionOpencross1", "ExhibitionOpencross"), ("lakewood-opx", "ExhibitionOpencross", "ExhibitionOpencross1") };
        /// other_line_exhibition(lv): (own, other) Exhibition sub-scene short names, or null (no row).
        public static (string own, string other)? OtherLineExhibition(UxLevelRow lv)
        {
            string key = LevelKey(lv);
            foreach (var r in LevelOtherLineExhibition) if (r.key == key) return (r.own, r.other);
            return null;
        }

        public const string SLOT_PREFIX_FMX = "Beta_Fmx_Track_Slot_";
        public const string SLOT_PREFIX_NAT = "Beta_Nat_Track_Slot_";
        /// is_fmx(lv): a freestyle arena (mode 'fmx'): a free-ride track with no race kit.
        /// The loading compound (UI_Indoor) is built as one too (mode 'ui').
        public static bool IsFmx(UxLevelRow lv) => lv != null && (lv.mode == "fmx" || lv.mode == "ui");
        /// is_compound(lv): Untamed's loading compound (mode 'ui'): no AI line, Base + FreeRide.
        public static bool IsCompound(UxLevelRow lv) => lv != null && lv.mode == "ui";
        /// (compound-race) the loading compound's world (its disc UI_Indoor): the free ride build and the race row built on it (compound-race,
        /// mode "nat"); its ground, textures and front-end entities are handled the same in both.
        public static bool IsCompoundWorld(UxLevelRow lv) => lv != null && lv.disc == "UI_Indoor";
        /// The EnduroCross arena whose rock, bark and stump-top textures the loading compound's rocks and logs are drawn with.
        public const string COMPOUND_EC_LEVEL = "Fairview_STADIUM";
        /// (the arena's texture, the compound's name for it): the two replace the compound's own low-resolution copies; stumptop is new
        /// (the compound's log ends have no texture; UxTerrainStage maps it across each log end).
        public static readonly (string from, string asName)[] CompoundEcTextures =
        {
            ("Lincoln_Rock", "UI_Rock"), ("cottonwoodBark", "UI_Bark"), ("stumptop", "stumptop"),
        };
        /// is_fmx_slot(stem): a Beta_Fmx_Track_Slot_N stem.
        public static bool IsFmxSlot(string stem) => stem != null && stem.StartsWith(SLOT_PREFIX_FMX, StringComparison.Ordinal);
        /// is_nat(lv): a national (mode 'nat').
        public static bool IsNat(UxLevelRow lv) => lv != null && lv.mode == "nat";
        /// is_fmx_world(lv): an outdoor freestyle world row (FmxWorldLevels).
        public static bool IsFmxWorld(UxLevelRow lv)
        {
            if (lv == null) return false;
            foreach (var r in FmxWorldLevels) if (r == lv || r.shortName == lv.shortName) return true;
            return IsFrWorld(lv);
        }
        /// is_world(lv): an outdoor *_WORLD build, a national (or second line) or a freestyle world: the world machinery (crop, forest, backdrop,
        /// national ground, scenery water) follows it; the race-only switches stay on IsNat. Equal to IsNat for every row but FmxWorldLevels.
        public static bool IsWorld(UxLevelRow lv) => IsNat(lv) || IsFmxWorld(lv);
        /// policy_mode(lv): the ux_level policy mode: "nat" for every outdoor world (POLICY_NAT holds the world entity types), else the mode.
        public static string PolicyMode(UxLevelRow lv) => IsWorld(lv) ? "nat" : lv.mode;
        /// is_line_level(lv): a second-race-line row (NatLineLevels, e.g. crawleyb).
        public static bool IsLineLevel(UxLevelRow lv)
        {
            if (lv == null) return false;
            foreach (var r in NatLineLevels) if (r == lv || r.shortName == lv.shortName) return true;
            return IsEventTrack(lv);       // an event course is a race line of its world of its own (EventLevels)
        }
        /// level_key(lv): the name that resolves the row again with Level(): the disc name, or the short name of a NatLineLevels or
        /// FmxWorldLevels row.
        public static string LevelKey(UxLevelRow lv) => IsLineLevel(lv) || IsFmxWorld(lv) ? lv.shortName : lv.disc;
        /// work_dir(lv)'s folder name: the disc name, or the race line's file stem for a NatLineLevels row (Crawley_Creek_WORLD-nat1), so a B
        /// row's stages never share the A row's outputs.
        public static string WorkName(UxLevelRow lv)
        {
            if (!IsLineLevel(lv) && !IsFmxWorld(lv)) return lv.disc;           // a freestyle world: <Level>-fmx
            int dot = lv.tdf.IndexOf('.');
            string stem = dot >= 0 ? lv.tdf.Substring(0, dot) : lv.tdf;
            return lv.shortName.EndsWith("-mesh", StringComparison.Ordinal) ? stem + "-mesh" : IsFrRutWorld(lv) ? stem + "-ruts" : IsFrCourseWorld(lv) ? stem + "-course" : stem;      // Del Sol's all-mesh row (beside its old hybrid): <Level>-fr-mesh; the other all-mesh worlds <Level>-fr                  // an all-mesh world: <Level>-fr-mesh (the same tdf as its hybrid row)
        }
        /// race_slot_name(lv, n): Beta_Nat_Track_Slot_N for a national, Beta_Fmx_Track_Slot_N for a freestyle arena, else Beta_Sx_Track_Slot_N.
        public static string RaceSlotName(UxLevelRow lv, int n = DefaultSlot)
        {
            string k = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (IsFmx(lv)) return SLOT_PREFIX_FMX + k;
            return IsNat(lv) ? SLOT_PREFIX_NAT + k : SlotName("sx", n);
        }
        /// tdf_suffix(stem): '-nat' for a national slot / stock national stem (Beta_Nat_*, NAT_*), else '-sx' (DESIGN 6, 24).
        public static string TdfSuffix(string stem)
        {
            string s = stem ?? "";
            return s.StartsWith(SLOT_PREFIX_NAT, StringComparison.Ordinal) || s.StartsWith("NAT_", StringComparison.OrdinalIgnoreCase) ? "-nat" : "-sx";
        }

        // ---------------------------------------------------------------------------------------- the national frame (DESIGN 24)
        /// One LEVEL_HF row: a world level is cropped to a size x size ft square centred on `centre` (Untamed x, z; integer ft) and the whole
        /// level is moved by -centre (src_shift), so the crop sits on the Reflex origin like a stock national (core build_terrain.c 007c4890 has
        /// no HF offset). The note is the reference's text, recorded verbatim in level.json 'national.hf'.
        public sealed class UxLevelHf
        {
            public readonly string disc, note; public readonly int size; public readonly double cx, cz;
            /// ft per heightfield sample: 1 on every row but the free ride worlds (2: the client's GridResolution, a power of two).
            public readonly int res;
            public UxLevelHf(string disc, int size, double cx, double cz, string note, int res = 1) { this.disc = disc; this.size = size; this.cx = cx; this.cz = cz; this.note = note; this.res = res; }
            /// The row as the Python dict (size, centre, note), for the records that copy it (res_ft only when it is not 1).
            public JObj AsDict()
            {
                var o = new JObj().Set("size", (long)size).Set("centre", new List<object> { cx, cz }).Set("note", note);
                if (res != 1) o.Set("res_ft", (long)res);
                return o;
            }
        }
        /// LEVEL_HF: heightfield geometry per level. A level without a row (every stadium and arena) is HF_SIZE px x 1 ft centred on the Untamed
        /// origin. The HF is 2,048 px, or 4,096 when the race line does not fit (the client takes only 2^k or 2^k + 1 samples).
        public static readonly UxLevelHf[] LevelHf = WithFrRutVariants(new[]       // (+ the dormant rut variants: their mesh row's grid, shipped as the heightfield)
        {
            new UxLevelHf("Sutherlin_Valley_WORLD", 2048, 2046.0, -1667.0,
                "national race line x 1481..2612, z -2360..-975 (all TDF edge points) + 330..460 ft margin; Untamed world 6,912 ft square"),
            new UxLevelHf("Clearwater_WORLD", 2048, -2106.0, 267.0,
                "national race line x -2722..-1490, z -458..992 (all TDF edge points) + 408 ft (x) / 299 ft (z) margin, centred on the line box; Untamed world 6,912 ft square"),
            new UxLevelHf("DelSol_World", 2048, -1618.0, 906.0,
                "national race line x -2516..-721, z -82..1894 (all TDF edge points, chute top z 1894) + 127 ft (x) / 36 ft (z) margin, centred on the line box; Untamed world 6,912 ft square"),
            new UxLevelHf("CoyoteRidge_WORLD", 4096, -698.0, -828.0,
                "national race line x -1908..511, z -2518..-1073 (all TDF edge points; 2,418 ft in x does not fit 2,048 at any rotation) -> 4,096 px x 1 ft (v4 2026-11-14: the Open Reflex client takes only 2^k or 2^k + 1 samples, 3,072 was refused; ux_verify V5.16); x centred (838 ft margin), z moved north so the south edge (z -2876) stays on the Untamed terrain (world -2880..2880): margins 358 ft south / 2,293 ft north (v1-v3: 3,072 at (-698, -1340))"),
            new UxLevelHf("Greenfield_WORLD", 2048, 552.0, -775.0,
                "national race line x -276..1380, z -1681..130 (all TDF edge points) + 196 ft (x) / 118 ft (z) margin, centred on the line box; Untamed world 5,760 ft square"),
            new UxLevelHf("Kittery_Point_WORLD", 2048, -1473.0, 843.0,
                "national race line x -2344..-602, z -83..1769 (lap + chute edge points) + 153 ft (x) / 98 ft (z) margin, centred on the line box; side lines S7 / S17 reach z -148 / 1870 (V8.16 info only); Untamed world 6,912 ft square"),
            new UxLevelHf("Lakewood_WORLD", 2048, -966.0, -1417.0,
                "national race line x -1704..-229, z -2201..-632 (all TDF edge points) + 286 ft (x) / 240 ft (z) margin, centred on the line box; Untamed world 6,912 ft square"),
            new UxLevelHf("PineLakes_WORLD", 4096, -512.0, -828.0,
                "national race line x -2201..424, z -2501..-79 (all TDF edge points; lap + chute alone 2,625 x 2,422 ft: does not fit 2,048) -> 4,096 px x 1 ft as CoyoteRidge (v4 2026-11-14, client size rule); south edge at -2876 (4 ft inside the Untamed world -2880..2880), west edge -2560 (west of it overlapping rock/ground shells near the world edge fail V7.1 by 45 ft): margins 359 W / 1,112 E / 375 S / 1,299 N ft (v1-v3: 3,072 at (-888, -1290))"),
            new UxLevelHf("Crawley_Creek_WORLD", 2048, -948.0, 1732.0,
                "A track (-nat) x -1903..-726, z 1222..2325 (all TDF edge points); the crop is centred on the B track (-nat1, x -1903..7, z 1139..2325) box so both lines fit: margins 70 ft (x, both lines) / 431 ft (z); Untamed world 5,760 ft square"),
            new UxLevelHf("UI_Indoor", 2048, 0.0, 0.0,
                "the loading compound: its riding area x -510..630, z -300..375 does not fit 1,024 ft (the east dirt oval ends at x 630); Untamed's terrain is 1,400 ft square (-700..700), all inside, centred on the Untamed origin (no shift)"),
            new UxLevelHf("Split_Oak_WORLD", 4096, 828.0, 828.0,
                "A track (-nat) x 160..2183, z -213..1900 (all TDF edge points, 2,023 x 2,112 ft: does not fit 2,048) -> 4,096 px x 1 ft as CoyoteRidge (v4 2026-11-14, client size rule); both lines (B -nat1 x 177..2183, z -211..2126) inside; east and north edges at 2876 (4 ft inside the Untamed world -2880..2880): margins 1,380 W / 693 E / 1,007 S / 750 N ft (v1-v3: 3,072 at (1172, 956))"),
            // the event courses (EventLevels, keyed by short name; plan-event-tracks.md 4.2): the smallest square
            // at 1 ft (2,048, else 4,096) holding the course box (lap + side sections, centre and edge points) with 150 ft of ground on every
            // side, else 4,096 at 2 ft; centred on the box, moved (never shrunk) to stay 4 ft inside the Untamed world
            new UxLevelHf("delsol-sm", 2048, 994.0, 152.0,
                "supermoto course box x 192..1796, z -645..948 (all TDF centre and edge points), centred: x -30..2018, z -872..1176 (margins W 222 / E 222 / S 227 / N 228 ft); the national line (x -2516..-721) outside; Untamed world 5,760 ft square"),
            new UxLevelHf("coyoteridge-opx", 4096, -828.0, 609.0,
                "opencross course box x -2667..735, z -647..1865 (all TDF centre and edge points; 3,402 ft in x does not fit 2,048): x -2876..1220 (west edge 4 ft inside the world), z -1439..2657, centred in z (margins W 209 / E 485 / S 792 / N 792 ft); the national line (z -2518..-1073) starts south of the box; Untamed world 5,760 ft square"),
            // drafts (unbuilt): evcrop.json's values
            new UxLevelHf("clearwater-sm", 2048, -1594.0, -2007.0, "supermoto course box x -2353..-836, z -2726..-1288, centred (margins W 265 / E 266 / S 305 / N 305 ft) (draft)"),
            new UxLevelHf("crawley-sm", 2048, 1485.0, -1850.0, "supermoto course box x 647..2323, z -2373..-1328, centred (margins W 186 / E 186 / S 501 / N 502 ft) (draft)"),
            new UxLevelHf("greenfield-sm", 2048, -1372.0, 1181.0, "supermoto course box x -2198..-545, z 611..1751, centred (margins W 198 / E 197 / S 454 / N 454 ft) (draft)"),
            new UxLevelHf("pinelakes-sm", 2048, 1852.0, 490.0, "supermoto course box x 1680..2641, z -287..1266, moved in from the world's east edge (margins W 852 / E 235 / S 247 / N 248 ft) (draft)"),
            new UxLevelHf("splitoak-sm", 4096, 358.0, -828.0, "supermoto course box x -660..1376, z -2341..-1297 (2,036 ft wide: does not fit 2,048 with margins) -> 4,096 x 1 ft, south edge 4 ft inside the world (margins W 1030 / E 1030 / S 535 / N 2517 ft) (draft)"),
            new UxLevelHf("sutherlin-opx", 4096, 391.0, 212.0, "opencross course box x -1187..1969, z -1110..1535, centred (margins W 470 / E 470 / S 726 / N 725 ft) (draft)"),
            new UxLevelHf("kittery-opx", 4096, 518.0, -1268.0, "opencross course box x -863..1900, z -2484..-52, centred (margins W 667 / E 666 / S 832 / N 832 ft) (draft)"),
            new UxLevelHf("lakewood-opx", 4096, 907.0, 1078.0, "opencross course box x -790..2604, z -602..2758, centred (margins W 351 / E 351 / S 368 / N 368 ft) (draft)"),
            new UxLevelHf("lakewood-opx1", 4096, 0.0, 0.0, "opencross B course box x -3180..2604, z -602..3281 (5,784 ft: does not fit 4,096 at 1 ft) -> the whole world at 4,096 x 2 ft (draft; the first 2 ft race row)", 2),
            new UxLevelHf("crawley-oval", 2048, 1534.0, -1730.0, "speedway ring box x 857..2211, z -2057..-1403 (CRAW_SMTrack01 + CRAW_SMStartLine opened by a 44 ft disc, UxAuthored), centred: x 510..2558, z -2754..-706 (margins W 347 / E 347 / S 697 / N 697 ft); most of the supermoto course lies in the square, its dressing on the ring is dropped"),
            new UxLevelHf("pinelakes-road", 4096, 375.0, 280.0, "mountain road box x -1080..1830, z -240..800 (PL_Road01 inside the guide rule's clip box, UxAuthored): 2,910 ft in x does not fit 2,048 with margins -> 4,096 x 1 ft, centred: x -1673..2423, z -1768..2328 (margins W 593 / E 593 / S 1,528 / N 1,528 ft)"),
            new UxLevelHf("pinelakes-road-down", 4096, 375.0, 280.0, "the uphill run's square (the same road)"),
            new UxLevelHf("greenfield-trail-wp", 4096, 748.0, -188.0, "trail run box x -795..2571, z -1769..1393 (the guide line on the free ride ground map) + the stakes: 3,366 ft in x -> 4,096 x 1 ft; in x the west edge past the highway bridge's valley (the highway breaks at x -1225..-905, z -1400: a square edge through the valley left it buried, 49,000 ft2 of teeth): x -1300..2796, z centred: z -2236..1860 (margins W 505 / E 225 / S 467 / N 467 ft)"),
            new UxLevelHf("pinelakes-lake", 4096, -89.0, 828.0, "dirt lake road box x -2090..1912, z 164..2434 (the guide line on the free ride ground map): 4,002 ft in x -> 4,096 x 1 ft centred in x: x -2137..1959 (margins W 47 / E 47 ft; the road's stakes 22 ft out at most); z moved south so the north edge stays 4 ft inside the Untamed world (2,880): z -1220..2876 (margins S 1,384 / N 442 ft)"),
            new UxLevelHf("pinelakes-lake-right", 4096, -89.0, 828.0, "pinelakes-lake's square (the same road the other way)"),
            new UxLevelHf("splitoak-road-right", 4096, 0.0, 0.0, "outer dirt road box x -2500..2470, z -2600..2470 (4,970 ft in x) -> the whole world at 4,096 x 2 ft (as splitoak-wp)", 2),
            new UxLevelHf("splitoak-road-left", 4096, 0.0, 0.0, "splitoak-road-right's square (the same road the other way)", 2),
            new UxLevelHf("clearwater-oval", 2048, -2428.0, -1078.0, "oval pavement box x -3061..-2500, z -1551..-605 (CW_Oval_Track), centred in z; the box centre (-2780) moved east so the west edge stays 4 ft inside the Untamed world (-3456..3456): x -3452..-1404, z -2102..-54 (margins W 391 / E 1,096 / S 551 / N 551 ft); the supermoto course's west end lies in the square, its dressing is not merged"),
            new UxLevelHf("pinelakes-opx", 4096, 130.0, 326.0, "opencross course box x -1483..1742, z -1121..1774, centred (margins W 435 / E 436 / S 601 / N 600 ft) (draft)"),
            // the waypoint races (phase W; evcrop.json: every -wp tdf piece, centre and edge points, + every gate +- 70 ft, + 150 ft): Kittery's
            // fits 4,096 at 1 ft, the other four only the whole world at 4,096 x 2 ft
            new UxLevelHf("kittery-wp", 4096, -1404.0, 1404.0, "waypoint route box x -3230..-2095, z 426..2656 (every -wp tdf centre and edge point and every gate +- 70 ft; 2,230 ft in z does not fit 2,048 with margins) -> 4,096 x 1 ft, moved inside the Untamed world (6,912 ft square: west edge 4 ft in, north edge 4 ft in): margins W 222 / E 2,739 / S 1,070 / N 796 ft"),
            new UxLevelHf("delsol-wp", 4096, 0.0, 0.0, "waypoint route box x -1079..801, z -1991..2354 (4,345 ft in z: does not fit 4,096 at 1 ft) -> the whole world at 4,096 x 2 ft (draft)", 2),
            new UxLevelHf("sutherlin-wp", 4096, 0.0, 0.0, "waypoint route box x -3092..1420, z -2525..1787 (4,512 ft in x) -> the whole world at 4,096 x 2 ft (draft)", 2),
            new UxLevelHf("greenfield-wp", 4096, 0.0, 0.0, "waypoint route box x -2148..2532, z -1483..2545 (4,680 ft in x) -> the whole world at 4,096 x 2 ft (draft)", 2),
            new UxLevelHf("splitoak-wp", 4096, 0.0, 0.0, "waypoint route box x -2308..2047, z -2073..794 (4,355 ft in x) -> the whole world at 4,096 x 2 ft (draft)", 2),
            // the outdoor freestyle worlds (keyed by short name): every square 2,048 px x 1 ft centred on the freestyle box (freestyle-only
            // entities + ramps + every -fmx.tdf07 centre / edge point + the 6 freestyle starts), inside the Untamed world: the ridable area
            // (UNTAMED_FMX_OUTDOOR.md section 7; until 2026-11-17 4,096 squares, Clearwater's and Del Sol's holding the national course)
            new UxLevelHf("sutherlin-fmx", 2048, -434.0, 1998.0,
                "freestyle box x -1154..286, z 1329..2668, centred: x -1458..590, z 974..3022 (margins W 304 / E 304 / S 355 / N 354 ft; world edge 434 ft north); the national line (x 1481..2612, z -2360..-975) outside (2026-11-17 trim; v1-r3: 4,096 at (-434, 1120))"),
            new UxLevelHf("clearwater-fmx", 2048, 426.0, 1869.0,
                "freestyle box x -208..1059, z 1199..2539, centred: x -598..1450, z 845..2893 (margins W 390 / E 391 / S 354 / N 354 ft); the national line (x -2722..-1490, z -458..992) outside (2026-11-17 trim; v1-r3: 4,096 at (-774, 1040) holding both)"),
            new UxLevelHf("delsol-fmx", 2048, -1614.0, -1606.0,
                "freestyle box x -2174..-1054, z -2154..-1058, centred: x -2638..-590, z -2630..-582 (margins W 464 / E 464 / S 476 / N 476 ft); the national line (x -2516..-721, z -82..1894) outside (2026-11-17 trim; v1-r3: 4,096 at (-828, -130) holding both)"),
            new UxLevelHf("coyoteridge-fmx", 2048, 1357.0, 1852.0,
                "freestyle box x 430..2284, z 1656..2661 (kept-class entities; tdf edges x 684..2248, z 1661..2633): x 333..2381 (box centred), z 828..2876 (4 ft inside the world north, -2880..2880): margins W 97 / E 97 / S 828 / N 215 ft (tdf W 351 / E 133 / S 833 / N 243) (2026-11-17 trim; v1-r3: 4,096 at (828, 828))"),
            // the free ride worlds (keyed by short name): one 4,096 px x 1 ft square over the national course and the freestyle compound (the
            // same 1 ft samples as the two tracks alone); the rest of the Untamed world (x, z -2880..2880) is its own terrain mesh, drawn and
            // collided (UxBackdrop). Until 2026-11-18 the whole world at 4,096 x 2 ft: jump faces lost up to half a foot (owner ride)
            // an all-mesh free ride world: the importer's ground grid over the whole Untamed world (4,096 x 2 ft, centre 0, 0: no shift);
            // the track ships a flat token instead (UxCommon.ShipHfSize)
            new UxLevelHf("delsol-fr-course", 4096, -828.0, -109.0,
                "the hybrid delsol-fr's square (national line x -2516..-721, z -82..1894 inside); the heightfield is ridden on the course material only, the rest of the world is terrain parts"),
            new UxLevelHf("sutherlin-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("clearwater-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("coyoteridge-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("crawley-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("greenfield-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("kittery-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("lakewood-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("pinelakes-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("splitoak-fr", 4096, 0.0, 0.0,
                "the whole Untamed world on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
            new UxLevelHf("delsol-fr-ruts", 4096, 0.0, 0.0,
                "the mesh world's ground grid (the whole Untamed world, 4,096 x 2 ft), shipped as the heightfield: the course surface is ridden on it, the rest dips under the mesh", 2),
            new UxLevelHf("delsol-fr-mesh", 4096, 0.0, 0.0,
                "the whole Untamed world (x, z -2880..2880) on the importer's ground grid, 4,096 x 2 ft; every terrain triangle is a terrain part and the shipped heightfield is a flat token (2,048 x 4 ft)", 2),
        }, r => r.disc, (r, rut) => new UxLevelHf(rut, r.size, r.cx, r.cz,
            "the mesh world's ground grid (the whole Untamed world, " + r.size.ToString(System.Globalization.CultureInfo.InvariantCulture) + " x " + r.res.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            " ft), shipped as the heightfield: the course surface is ridden on it, the rest dips under the mesh", r.res));
        /// hf_row(lv): the LEVEL_HF row of a level by LevelKey first (a freestyle world row has its own crop), then by disc (a second race line
        /// shares its A row's crop), or null (the stadiums and arenas). The row's `disc` field is its key.
        public static UxLevelHf LevelHfRow(UxLevelRow lv)
        {
            if (lv == null) return null;
            string key = LevelKey(lv);
            foreach (var r in LevelHf) if (r.disc == key) return r;
            foreach (var r in LevelHf) if (r.disc == lv.disc) return r;
            return null;
        }
        /// frame_delta(lv): (dx, dz) that moves a point given in the national's crop frame (a disc-keyed table such as UxForest's CLEAR_LEVEL
        /// or LEVEL_LOW_LAYER_BOXES, written for LEVEL_HF[disc]) into this row's frame; (0, 0) for every row whose crop is its disc's.
        public static (double dx, double dz) FrameDelta(UxLevelRow lv)
        {
            if (lv == null) return (0.0, 0.0);
            string key = LevelKey(lv);
            UxLevelHf a = null, b = null;
            foreach (var r in LevelHf) { if (r.disc == lv.disc) a = r; if (r.disc == key) b = r; }
            if (key == lv.disc || a == null || b == null) return (0.0, 0.0);
            return (a.cx - b.cx, a.cz - b.cz);
        }
        /// hf_size(lv): HF pixels (1 ft each) of a level: its LEVEL_HF size, or HF_SIZE (1024) for every stadium and arena (and lv null).
        public static int HfSize(UxLevelRow lv = null) => LevelHfRow(lv)?.size ?? HF_SIZE;
        /// hf_res(lv): ft per heightfield sample (1; a free ride world 2).
        public static int HfRes(UxLevelRow lv = null) => LevelHfRow(lv)?.res ?? 1;
        /// The sub-scenes a free ride world merges after Base and ChampionshipFreestyle (first occurrence of an id wins).
        public static readonly string[] FR_WORLD_SUBSCENES = { "ChampionshipNational", "FreeRide" };
        /// The Untamed world's half side, ft (every outdoor world's terrain is x, z -2880..2880 or larger; Del Sol 5,760 ft square).
        public const double FR_WORLD_HALF_FT = 2880.0;
        /// The free ride worlds whose Untamed world is larger than FR_WORLD_HALF_FT: 6,912 ft square, x, z -3456..3456 (measured 2026-11-21
        /// on the importer's ground grid: ground to -3464..3462 where the 5,760 ft worlds reach -2888..2886; the core's static broadphase
        /// grid starts at -3456 on Sutherlin). With 2,880 their free ride reset band began at +-2,840 ft, inside the world: Sutherlin's own
        /// free ride start 1 (x -3000) lay in it and the player was reset to the origin on the first racing frame.
        public static readonly string[] FrWideWorlds = WithFrRutVariants(new[] { "sutherlin-fr", "clearwater-fr", "kittery-fr", "lakewood-fr" });
        public const double FR_WIDE_WORLD_HALF_FT = 3456.0;
        /// fr_world_half(lv): the Untamed world's half side of a level, ft (FR_WIDE_WORLD_HALF_FT for FrWideWorlds, else FR_WORLD_HALF_FT).
        public static double FrWorldHalf(UxLevelRow lv) => lv != null && Array.IndexOf(FrWideWorlds, lv.shortName) >= 0 ? FR_WIDE_WORLD_HALF_FT : FR_WORLD_HALF_FT;
        /// A free ride world: the box (x0, x1, z0, z1) in shifted ft lies wholly outside the Untamed world's ground.
        public static bool OutsideFrWorld(UxLevelRow lv, double x0, double x1, double z0, double z1)
        {
            var (dx, dz) = SrcShift(lv); double H = FrWorldHalf(lv);
            return x1 < -H + dx || x0 > H + dx || z1 < -H + dz || z0 > H + dz;
        }
        /// hf_extent(lv): the heightfield square's side in ft (HfSize x HfRes): what every "half the square" test means.
        public static double HfExtent(UxLevelRow lv = null) => (double)HfSize(lv) * HfRes(lv);
        /// src_shift(lv): (dx, dz) added to every Untamed x / z of the level (-centre); (0, 0) for the stadiums.
        public static (double dx, double dz) SrcShift(UxLevelRow lv)
        {
            var r = LevelHfRow(lv);
            return r == null ? (0.0, 0.0) : (-r.cx, -r.cz);
        }
        /// LEVEL_LOW_LAYER_BOXES: tunnels in a national, (x0, x1, z0, z1, gap) in shifted ft. Inside a box every triangle with a point more than
        /// `gap` ft above the lowest kept up-facing surface there is taken out of the HF as an edge triangle (the deck over the tunnel and the
        /// portal walls), so the HF follows the tunnel floor; ux_level also skips a free-ride start inside a box. Keyed by disc.
        static readonly (string disc, double x0, double x1, double z0, double z1, double gap)[] LevelLowLayerBoxes =
        {
            ("Kittery_Point_WORLD", 255.0, 410.0, -515.0, -385.0, 6.0),      // KP_NationalTunnel (lap under lap)
            ("Kittery_Point_WORLD", 145.0, 315.0, -265.0, -163.0, 6.0),      // Kittery_NAT_Tunnel_01 (lap on top)
            ("Kittery_Point_WORLD", -675.0, -590.0, -665.0, -508.0, 6.0),    // Kittery_NAT_Tunnel_02 (lap on top)
            ("PineLakes_WORLD", -1338.0, -1171.0, -240.0, -77.0, 6.0),       // PL_NationalTunnel (lap under lap)
            ("Crawley_Creek_WORLD", -466.0, -349.0, 228.0, 334.0, 6.0),      // CC_NatTunnel (lap under lap)
            // the event courses (keyed by short name, in the course's own frame; EventLevels): Copper Valley's opencross runs S4 under a
            // terrain arch that S3 crosses on top (trncol floor ~142-157 ft, the arch's underside ~176-221, its top 239-249, lifted):
            // the heightfield follows the floor, the arch stays a terrain part (ridden on its top)
            ("coyoteridge-opx", -1320.0, -1105.0, 975.0, 1160.0, 6.0),      // (every course point with two up-facing surfaces > 6 ft apart inside: trnstack --course)
            // Sutherlin's opencross (courses-c): no box. S14 passes a rock overhang at its right edge (ground ~23-46 ft, the overhang's
            // underside 70-86, top 106-124, lifted): a box there buried 318 ft2 of the rock part under the heightfield (teeth), so the
            // heightfield keeps the overhang's top (a vertical face 10-15 ft into the course's right edge at S14 n22-23 only). The wooden
            // bridge deck over the creek (game (-1090..-990, -1100..-970), deck 50 ft over a 13 ft bed) is ridden on top (S11, S34-S43)
            // Kittery's opencross S43 (the lap after the chute) and its side sections run under KP_SpanBridge (Untamed (911, -809)): its
            // deck rises from ~87 ft at game (175, 75) to ~137 at (400, 480) and falls to ~87 at (625, 825) over ground at ~60-80 (the
            // heightfield had taken the deck: a 30-65 ft ridge along the course). Three boxes hug the diagonal deck; the deck stays a
            // terrain part (courses-c). S12's bridge deck (game (-955..-820, -228..-195), 146 ft over a 105 ft valley) is ridden on top: no box
            ("kittery-opx", 160.0, 330.0, 60.0, 330.0, 6.0),
            ("kittery-opx", 300.0, 465.0, 300.0, 590.0, 6.0),
            ("kittery-opx", 460.0, 645.0, 580.0, 845.0, 6.0),
        };
        /// low_layer_boxes(lv): LEVEL_LOW_LAYER_BOXES.get(level.disc, []) in table order, moved into the row's frame (FrameDelta: a freestyle
        /// world; the same tuples for every other row).
        public static List<(double x0, double x1, double z0, double z1, double gap)> LowLayerBoxes(UxLevelRow lv)
        {
            var o = new List<(double, double, double, double, double)>();
            if (lv == null) return o;
            var (dx, dz) = FrameDelta(lv);
            foreach (var b in LevelLowLayerBoxes)
                if (b.disc == lv.disc) o.Add(dx == 0.0 && dz == 0.0 ? (b.x0, b.x1, b.z0, b.z1, b.gap) : (b.x0 + dx, b.x1 + dx, b.z0 + dz, b.z1 + dz, b.gap));
                else if (IsEventTrack(lv) && b.disc == lv.shortName) o.Add((b.x0, b.x1, b.z0, b.z1, b.gap));      // an event course: + its own boxes (in its own frame; the disc's are moved by FrameDelta above)
            return o;
        }

        /// shift_matrix(m, lv): a 16-float row-major matrix with the level's src_shift added to its translation (the same array when no shift).
        public static double[] ShiftMatrix(double[] m, UxLevelRow lv)
        {
            var (dx, dz) = SrcShift(lv);
            if (dx == 0.0 && dz == 0.0 || m == null) return m;
            var r = (double[])m.Clone();
            r[12] = m[12] + dx; r[14] = m[14] + dz;
            return r;
        }
        /// WORLD_VECTOR_PROPS: the world-space Vector3 props (ThirtySecondBoard / AnimEntityRoamingProximity; census of the Sutherlin scene).
        public static readonly string[] WORLD_VECTOR_PROPS = { "ShowSignPosition", "Home2", "Home3" };
        /// shift_scene(subs, lv): src_shift added to the Matrix (and the world Vector3 props) of every entity of Untamed sub-scenes, in place; a
        /// no-op for the stadiums. An entity is moved once (UxEntity.shifted). Returns the number of matrices moved.
        public static int ShiftScene(IEnumerable<UxXSubScene> subs, UxLevelRow lv)
        {
            var (dx, dz) = SrcShift(lv);
            if (dx == 0.0 && dz == 0.0) return 0;
            int n = 0;
            foreach (var s in subs)
                foreach (var e in s.Entities())
                {
                    if (e.shifted) continue;
                    if (e.props.Get("Matrix") is List<object> m && m.Count == 16)
                    {
                        var c = new List<object>(m);
                        c[12] = UxJson.Num(m[12]) + dx; c[14] = UxJson.Num(m[14]) + dz;
                        e.props.Set("Matrix", c);
                        n++;
                    }
                    foreach (string k in WORLD_VECTOR_PROPS)
                        if (e.props.Get(k) is List<object> v && v.Count == 3)
                            e.props.Set(k, new List<object> { UxJson.Num(v[0]) + dx, UxJson.Num(v[1]), UxJson.Num(v[2]) + dz });
                    e.shifted = true;
                }
            return n;
        }
        /// shift_points(P, lv): (n, 3) positions (flat) + src_shift on x / z: a new array, or the input when no shift.
        public static double[] ShiftPoints(double[] P, UxLevelRow lv)
        {
            var (dx, dz) = SrcShift(lv);
            if (dx == 0.0 && dz == 0.0) return P;
            var Q = (double[])P.Clone();
            for (int i = 0; i + 2 < Q.Length; i += 3) { Q[i] += dx; Q[i + 2] += dz; }
            return Q;
        }

        /// level(name): by disc name ('Norton_STADIUM'), short name ('norton') or a path / stem containing the disc name; case-insensitive.
        /// A disc name means the A row of a national with two lines; a B row (NatLineLevels) or a freestyle world (FmxWorldLevels) is found by its
        /// short name only.
        public static UxLevelRow Level(string name)
        {
            string s = (name ?? "").Trim();
            string file = s.Replace('\\', '/'); file = file.Substring(file.LastIndexOf('/') + 1);
            int dot = file.IndexOf('.'); string stem = dot >= 0 ? file.Substring(0, dot) : file;
            foreach (string k in new[] { s, stem })
            {
                foreach (var lv in DiscRows()) if (lv.disc == k) return lv;
                string lower = k.ToLowerInvariant();
                foreach (var lv in DiscRows()) if (lv.shortName == lower) return lv;
                foreach (var lv in NatLineLevels) if (lv.shortName == lower) return lv;
                foreach (var lv in FmxWorldLevels) if (lv.shortName == lower) return lv;
                foreach (var lv in FrWorldLevels) if (lv.shortName == lower) return lv;
                foreach (var lv in EventLevels) if (lv.shortName == lower) return lv;
                foreach (var lv in DiscRows()) if (string.Equals(lv.disc, k, StringComparison.OrdinalIgnoreCase)) return lv;
            }
            throw new UxException("unknown level '" + name + "'");
        }
        /// BY_DISC's rows: Levels, then NatLevels (never NatLineLevels).
        static IEnumerable<UxLevelRow> DiscRows()
        {
            foreach (var lv in Levels) yield return lv;
            foreach (var lv in NatLevels) yield return lv;
        }

        // ---------------------------------------------------------------------------------------- RSData namespace spelling (DESIGN 18)
        public const string NS_PREFIX = "RSToolsNS_RSDataNS_";
        /// The RSToolsNS_RSDataNS_<Type> names of the core's g_types (core/game/build_scene.c), in table order.
        public static readonly string[] RSDATA_CORE_TYPES =
        {
            "LWModelRSData", "ModelRSData", "CollisionRSData", "AmbientLightRSData", "PointLightRSData", "SpotLightRSData",
            "DirectionalLightRSData", "ImageBasedLightRSData", "AmbientDirectionalLightRSData", "SkyRSData",
            "PVSEntityRSData", "DistanceFogRSData", "WaterSystemRSData", "HFTerrainRSData", "HFBumpModelRSData",
            "TextureAnimControllerRSData", "LevelAmbientAudioZoneRSData", "GeneralStorageEntityRSData",
            "ReflectionMapGenRSData", "GrassSystemRSData", "ForestSystemRSData", "CustomizeVehicleStartRSData",
            "StartEntityFreestyleRSData", "StartEntitySupermotoRSData", "StartEntityOpencrossRSData",
            "StartEntityFreeRideRSData", "StartEntityFreeRideStarRSData", "StartEntityFreeRideLineRSData",
            "StartEntitySnakeTagRSData", "TagBallStartRSData", "ChallengeSpecsRSData", "AnchorEntityRSData",
            "BigAirStartRSData", "HillClimbStartRSData", "JumperStartRSData", "PathfinderStartRSData", "StoppieStartRSData",
            "TargetPracticeStartRSData", "TrailBlazerStartRSData", "WheelieStartRSData", "StepUpStartRSData",
            "StepUpBronzeStartRSData", "StepUpSilverStartRSData", "StepUpGoldStartRSData", "TerrainRSData", "TriggerRSData",
            "PhysicsRSData", "ParticleRSData", "ParticleSphereRSData", "ParticleYRingRSData", "BermParticleRSData",
            "FireworksParticleRSData", "TriggeredPlaceableParticleRSData", "ParticleManagerRSData", "PopUpBaleRSData",
            "PopDownBaleRSData", "DropGateRSData", "HoleShotLightRSData", "LeaderLightRSData", "TripleLightRSData",
            "LeaderBoardRSData", "TrackSideFlagHolderRSData", "ScoreTowerFlagHolderRSData", "ThirtySecondBoardRSData",
            "CrewChiefRSData", "GraffitiStartRSData", "HockeyStartRSData", "CaptureStartRSData", "CaptureBaseRSData",
            "GraffitiCapturePointRSData", "BillboardCrowdRSData", "SectionRaceTriggerRSData", "WaypointGateRSData",
            "EggHuntEggEntityRSData", "MXFixedCameraRSData", "MXReplayTowerCameraRSData", "MXReplayZipLineCameraRSData",
            "MXReplaySplineCameraRSData", "MXReplayAnimatedCameraRSData", "MassiveAdEntityRSData", "MXCameraPathRSData",
            "OnFieldCrowdMapRSData", "MudManagerRSData", "BillboardRSData", "ScenarioAnimEntityRSData",
            "AnimEntitySingleAnimLoopRSData", "AnimEntitySingleAnimLoopInstancedRSData", "AnimEntitySplineAnimLoopRSData",
            "AnimEntitySplineWithStopLogicRSData", "AnimEntityProximityRSData", "AnimEntityTriggerRSData",
            "AnimEntitySoaringRSData", "AnimEntityRoamingProximityRSData", "AnimEntitySingleAnimLoopWithParticlesRSData",
            "AnimEntitySplineAnimLoopWithParticlesRSData", "AnimEntitySplineWithStopLogicWithParticlesRSData",
            "JumbotronCameraRSData", "AudioTerrainZoneManagerRSData", "AudioCollisionManagerRSData",
            "AudioVolumeLevelMixEntityRSData", "VolumeFogRSData", "LightFlareRSData", "LensFlareRSData",
            "TracksEntityRSData", "OverlayLightRSData", "HDRSettingsRSData", "ShadowMapRSData", "ScreenDustRSData",
            "MudSplatterRSData", "ScreenWaterDropsRSData", "CameraScreenshotRSData", "CameraPanoramicRSData",
            "SXSeatedCameraManRSData", "CollectibleRSData", "CollectibleHitDiscoveryRSData",
            "CollectibleTargetPracticeRSData", "StepUpBarRSData", "StepUpUprightRSData", "TutorialTriggerRSData",
            "AAARSData", "AIAvoidRSData", "MXRaceLine", "RaceLineArrowRSData", "TDFEntityRSData", "VideoEntityRSData",
            "ScrollingTextureRSData", "CameraFacingEntityRSData", "LevelInfoRSData", "TimedSectionTriggerRSData",
            "MusicTrackListRSData", "MusicScoreListRSData", "StatusBoardRSData", "UIGateSelectionRSData",
            "UIGateSelectionCameraRSData", "AudioEmitterRSData", "AudioLineEmitterRSData", "AudioCrowdEmitterRSData",
            "AudioZoneSphereRSData", "AudioLineZoneSphereRSData", "AudioVolumeLevelMixRSData",
            "FreeRideActivityAudioManagerRSData", "FreestyleActivityAudioManagerRSData", "RaceActivityAudioManagerRSData",
            "SectionRaceActivityAudioManagerRSData", "WaypointRaceActivityAudioManagerRSData",
            "PokerRaceActivityAudioManagerRSData", "InfectionActivityAudioManagerRSData",
            "EggHuntActivityAudioManagerRSData", "SnakeActivityAudioManagerRSData", "TagActivityAudioManagerRSData",
            "ChallengeActivityAudioManagerRSData", "LocalizedPackageReferenceEntityRSData",
        };
        static Dictionary<string, string> s_canon;

        /// canon_namespace(ns): the core's exact spelling of an RSData namespace that matches a g_types entry ignoring case, else ns unchanged.
        public static string CanonNamespace(string ns)
        {
            if (ns == null) return null;
            var map = s_canon;
            if (map == null)
            {
                map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string t in RSDATA_CORE_TYPES) map[PyLower(NS_PREFIX + t)] = NS_PREFIX + t;
                s_canon = map;
            }
            return map.TryGetValue(PyLower(ns), out string c) && c.Length == ns.Length ? c : ns;
        }

        /// canon_namespaces(elems): rewrites, in place, every string 'namespace' attribute under the trees to the core's spelling.
        /// Returns the changes as (old, new, count) in first-seen order (the Python Counter's insertion order).
        public static List<(string old, string canon, int count)> CanonNamespaces(IEnumerable<UxElem> elems)
        {
            var n = new List<(string, string, int)>();
            foreach (var root in elems)
                foreach (var x in root.Iter())
                    foreach (var a in x.attrs)
                        if (a.name == "namespace" && a.type == 1 && a.str != null)
                        {
                            string c = CanonNamespace(a.str);
                            if (c == a.str) continue;
                            int at = n.FindIndex(r => r.Item1 == a.str && r.Item2 == c);
                            if (at < 0) n.Add((a.str, c, 1)); else n[at] = (a.str, c, n[at].Item3 + 1);
                            a.str = c;
                        }
            return n;
        }

        /// rsdata_type(entity): 'PhysicsRSData' from an Entity Elem.
        public static string RsdataType(UxElem entity) => ((string)entity.children[0].Attr("namespace")).Replace(NS_PREFIX, "");

        /// str.lower() for the ASCII range (asset and namespace names are ASCII; non-ASCII characters are left as they are).
        public static string PyLower(string s)
        {
            int i = 0; while (i < s.Length && !(s[i] >= 'A' && s[i] <= 'Z')) i++;
            if (i == s.Length) return s;
            var c = s.ToCharArray();
            for (; i < c.Length; i++) if (c[i] >= 'A' && c[i] <= 'Z') c[i] = (char)(c[i] + 32);
            return new string(c);
        }

        /// logger(tag): '[tag] a b c' lines to the sink (the Python log files' time stamps are not reproduced).
        public static Action<string> Logger(string tag, Action<string> sink) => line => sink?.Invoke("[" + tag + "] " + line);
    }

    /// The stage work store: Python's work/<Level>/ folder (level.json, textures/, meshes/, materials/, collision/, terrain/, entities.json,
    /// entities/, race.json, race/ ...), a plain folder of the import's staging area. Paths are '/'-separated and relative to the store.
    /// Writes are atomic (a temporary file, then a rename: ux_common.write_bytes) and carry no time stamps of their own.
    public sealed class UxWork
    {
        public readonly string Root;
        public UxWork(string root) { Root = Path.GetFullPath(root); }
        /// work_dir(lv, *sub): the store of one level below a common root (work/<WorkName>: the disc name, or <Level>-nat1 for a B line).
        public static UxWork ForLevel(string workRoot, UxLevelRow lv) => new UxWork(Path.Combine(workRoot, UxCommon.WorkName(lv)));
        public UxWork Sub(string relative) => new UxWork(PathOf(relative));

        public string PathOf(string relative)
        {
            UxBin.Require(!string.IsNullOrEmpty(relative), "work store: empty path");
            string r = relative.Replace('\\', '/');
            UxBin.Require(!r.StartsWith("/", StringComparison.Ordinal) && r.IndexOf(':') < 0, "work store: absolute path " + relative);
            foreach (string part in r.Split('/')) UxBin.Require(part != ".." && part.Length > 0 && part != ".", "work store: unsafe path " + relative);
            return Path.Combine(Root, r.Replace('/', Path.DirectorySeparatorChar));
        }
        public bool Exists(string relative) => File.Exists(PathOf(relative));
        public bool DirExists(string relative) => Directory.Exists(PathOf(relative));
        public long Length(string relative) => new FileInfo(PathOf(relative)).Length;
        public byte[] ReadBytes(string relative)
        {
            string p = PathOf(relative);
            if (!File.Exists(p)) throw new UxException("work store: " + relative + " is missing (" + Root + ")");
            return File.ReadAllBytes(p);
        }
        public string ReadText(string relative) => Encoding.UTF8.GetString(ReadBytes(relative));
        /// read_json(path): JObj / List<object> / ...
        public object ReadJson(string relative) => UxJson.ParseUtf8(ReadBytes(relative));
        public JObj ReadJsonObj(string relative) => UxJson.Obj(ReadJson(relative));
        /// read_json(path, default): null when the file is missing.
        public object ReadJsonOrNull(string relative) => Exists(relative) ? ReadJson(relative) : null;

        static int s_tmp;
        /// write_bytes(path, data): parent folders created, a temporary file replaced into place.
        public string WriteBytes(string relative, byte[] data)
        {
            string p = PathOf(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            string tmp = p + ".tmp" + Interlocked.Increment(ref s_tmp).ToString(System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllBytes(tmp, data);
            if (File.Exists(p)) File.Delete(p);
            File.Move(tmp, p);
            return p;
        }
        public string WriteText(string relative, string text) => WriteBytes(relative, new UTF8Encoding(false).GetBytes(text));
        /// write_json(path, obj, indent): ux_common.dumps_json (sorted keys, indent 1, raw UTF-8, a final newline).
        public string WriteJson(string relative, object obj, int indent = 1) => WriteText(relative, UxJson.DumpsUx(obj, indent));
        /// Path(...).write_text(json.dumps(obj, indent=indent)): insertion order, ASCII escapes, no final newline (uxpkg's index.json).
        public string WriteJsonPlain(string relative, object obj, int indent = 1) => WriteText(relative, UxJson.Dumps(obj, indent));

        public void Delete(string relative) { string p = PathOf(relative); if (File.Exists(p)) File.Delete(p); }
        /// sorted(folder.glob(pattern)) as store-relative paths (ordinal order, as Python sorts paths on Windows by their lower... see note).
        /// Python's Path sort on Windows compares case-insensitively (the folded parts); this lists in that order.
        public List<string> List(string relativeDir, string pattern = "*", bool recursive = false)
        {
            var result = new List<string>();
            string dir = string.IsNullOrEmpty(relativeDir) ? Root : PathOf(relativeDir);
            if (!Directory.Exists(dir)) return result;
            foreach (string f in Directory.GetFiles(dir, pattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                result.Add(f.Substring(Root.Length + 1).Replace('\\', '/'));
            result.Sort((a, b) => string.CompareOrdinal(UxCommon.PyLower(a), UxCommon.PyLower(b)));
            return result;
        }
    }

    /// What a stage gets: the level, its disc data, the player's stock library, the work store, a log sink and the cancel token.
    public sealed class UxContext
    {
        public UxLevelRow lv;
        public UxDiscLevel disc;
        public IUxLibrary library;
        public UxStock stock;
        public UxWork work;
        public Action<string> log = s => { };
        public CancellationToken cancel;
    }
}
