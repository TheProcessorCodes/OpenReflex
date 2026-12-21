// MX vs ATV Untamed converter, stage S1 "level": the port of the Python reference converter's ux_level.py (build_level).
// It merges the Untamed race scene (<L>Base + <L>Championship<Mode> by entityId, Base first), classifies every entity
// (keep | demote | replace | synth | drop: the DESIGN 5.8 policy table as data, the name rules, the per-kind overrides, the model check,
// the sky dome and underworld rules), computes the asset closure of the kept and demoted entities with the header facts of every
// closure asset, and writes work/<Level>/level.json (kind sx) and level_fr.json (kind fr: the builder writes both, ux_collision reads
// both). The Python stage reads extract/<Level>/ (uxpkg's S0 extract and its index.json); here the assets come straight from the disc
// (UxDiscLevel): one pass reads the package front to back and decodes every asset of the level once on worker threads (size and md5
// of each = the rows of index.json, whose md5 is source.extract_index_md5), keeping what the header facts need. So every asset the
// later stages read is known to hold the reference's bytes when extract_index_md5 is the reference's.
// A national (mode 'nat', DESIGN 24) adds: the scene moved by src_shift, POLICY_NAT, the crop rules ('+outside', outside_crop,
// crosses_hf_edge, --keep-far-scenery), models with LODs ('+lod' or --lod-models top), --rigid-models bake, --dress banners / fences, the
// free-ride start inside the crop (then a snake/tag start, then the DropGate pose), the other line's markers and the 'national' block.
// Numbers: the sky dome / underworld placement is float64 with the fused multiply-add chain of the reference's `P @ M` (UxNp.Fma);
// arctan2 is a double-double implementation (+, -, *, /, sqrt only), so the yaw of the free-ride start and the dome's elevation do not
// depend on the platform's C library; float texts are numpy's shortest float32 decimals, by integer arithmetic.
// System only, C# 9, .NET Standard 2.1.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// The options of the level stage. The per-track option is rigidModels (ux_build_track --rigid-models; every current build: static).
    public sealed class UxLevelOptions
    {
        /// The kinds to build: 'sx' writes level.json, 'fr' writes level_fr.json (ux_build_track runs both; ux_collision reads both).
        public string[] kinds = { "sx", "fr" };
        /// build_level(rigid_models=): 'static' keeps entities whose model is a rigid multi-node model with identity node matrices and
        /// an unskinned surface (drawn as a static model); 'drop' = the old rule (DESIGN 5.4).
        public string rigidModels = "static";
        /// Nationals (DESIGN 24.10, --lod-models): 'drop' leaves out a model with LODs (rule '+lod'), 'top' converts its top LOD.
        public string lodModels = "drop";
        /// Nationals (DESIGN 24.18, --keep-far-scenery, argv order): models kept although they lie outside the crop. null = none.
        public string[] keepFar;
        /// Nationals (DESIGN 24.54, --dress): 'banners' / 'fences', drawn as static, draw-only ModelRSData. null = none.
        public string[] dress;
        /// Nationals (M14 follow-up, --drop-model): models whose entities are left out (rule '+dropmodel'). null = none.
        public string[] dropModels;

        // ---- environment fields of level.json. Python writes absolute paths of the reference machine and the md5 of its own tool
        // files there; nothing reads them but the builder's freshness check. null = the neutral default named below.
        /// source.scene (Python: the absolute path of <Level>.xenon.scene). Default: the file's path inside the disc volume.
        public string scenePath;
        /// source.extract_index (Python: the absolute path of extract/<Level>/index.json). Default: 'extract/<Level>/index.json'.
        public string extractIndexPath;
        /// template.dir for kind sx / fr (Python: U.TEMPLATE_DIR[kind]). Default: 'templates/sx-sketch-slot1' / 'templates/huckit-freeride-slot1'.
        public string templateDirSx, templateDirFr;
        /// source.tool_md5 ('ux_level.py'), source.uxmesh_md5 and source.readers[name] by tool file name. Default: UxLevel.ReferenceToolMd5,
        /// the md5 of the Python tool files this port was made from and compared with.
        public IDictionary<string, string> toolMd5;
        /// The index.json whose md5 is source.extract_index_md5 has CRLF line ends (the reference wrote it through a text-mode file on
        /// Windows). Keep true: the value is then the same on every platform and equal to the reference's.
        public bool extractIndexCrlf = true;

        /// As ux_build_track: a level with problems (a closure miss, an unknown entity type, no free-ride start) is not written and
        /// the stage throws. false: the file is written and the problems are returned (the ux_level.py command line's behaviour).
        public bool failOnProblems = true;
        /// Worker threads of the asset pass (0 = the processor count). The output does not depend on it.
        public int threads;
    }

    /// What one kind of the level stage produced (the summary row of ux_level.run_one).
    public sealed class UxLevelSummary
    {
        public string kind, file;                    // 'sx' | 'fr'; the work-store path written (null when not written)
        public int entities, warnings;
        public JObj by_class, closure;               // {cls: n}, {asset type: n}
        public List<string> problems = new List<string>();
    }

    public sealed class UxLevelResult
    {
        public readonly List<UxLevelSummary> kinds = new List<UxLevelSummary>();
        public string extractIndexMd5, sceneMd5;
        /// Wall time: the whole stage; the scene (read, parse, merge); the asset pass (read, decode, md5); the kinds (classify, closure); writing.
        public double seconds, secondsScene, secondsAssets, secondsBuild, secondsWrite;
    }

    /// ux_level.py.
    public static class UxLevel
    {
        public const string SCHEMA = "ux_level/1";
        public const double SKY_MIN_RADIUS_FT = 4000.0, SKY_MIN_ELEV_DEG = 60.0;
        public const double UNDERWORLD_FT = 100.0;   // rule '+underworld': a render-only model wholly this far below the lowest trncol vertex
        public static readonly string[] CLASSES = { "keep", "demote", "replace", "synth", "drop" };
        public static readonly string[] CLOSURE_TYPES = { "model", "surface", "material", "texture", "collis", "terrain", "trncol" };
        public static readonly string[] RIGID_CHOICES = { "static", "drop", "bake" };     // bake (DESIGN 24.10): + node transforms baked into the vertices
        public static readonly string[] LOD_CHOICES = { "drop", "top" };                 // DESIGN 24.10: a national's LOD models: left out or the top LOD
        public const string TOOL = "ux_level.py";

        /// The md5 of the reference's tool files this port mirrors (the Python reference converter, 2026-11-10): the default of
        /// source.tool_md5, source.uxmesh_md5 and source.readers.
        public static readonly IDictionary<string, string> ReferenceToolMd5 = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ux_level.py", "986d0e84f3a1fcea4ce117053545ccd4" },
            { "uxscene.py", "8e6652f219ca2f5d9ef891ca78bb1285" },
            { "uxmesh.py", "146690511db2f48584732c12c5be876e" },
            { "uxmat.py", "5db0bfcc1c7b6eb597f353d1385fd8a5" },
            { "uxtex.py", "77b39dabdbc113f0ba5e53d518bc1a36" },
            { "ux_common.py", "90d40f0617d7c0eb2a90b22de7b66972" },
        };
        static readonly string[] READERS = { "uxscene.py", "uxmesh.py", "uxmat.py", "uxtex.py", "ux_common.py" };

        /// The work-store file of a kind (ux_level.out_path).
        public static string OutPath(string kind) => kind == "sx" ? "level.json" : "level_fr.json";
        /// U.TEMPLATE_DIR[kind] as a neutral relative name (the reference's templates folder).
        public static string DefaultTemplateDir(string kind) => kind == "sx" ? "templates/sx-sketch-slot1" : "templates/huckit-freeride-slot1";

        // ------------------------------------------------------------------------------------------- policy (DESIGN 5.8 table as data)
        sealed class Policy
        {
            public readonly string key, cls, reflex, note; public readonly bool design, compound;
            public Policy(string key, string cls, string reflex, string note, bool design = true, bool compound = false)
            { this.key = key; this.cls = cls; this.reflex = reflex; this.note = note; this.design = design; this.compound = compound; }
        }
        const string TEMPLATE_KEPT = "the template entity of this type is kept";
        const string DEMOTE_NOTE = "static CollisionRSData with the same model and collis (no runtime behaviour)";
        /// Untamed RSData type -> class for the race build (kind sx). design false = not named in the DESIGN 5.8 table. A key ending
        /// in '*' is a prefix rule.
        static readonly Policy[] POLICY =
        {
            new Policy("ModelRSData", "keep", "ModelRSData", "ModelRSData (+ _pN / cell parts); a sky dome model is dropped (rule +sky, the template SkyRSData draws the sky)"),
            new Policy("CollisionRSData", "keep", "CollisionRSData", "AudioCollisionMaterial->CollisionAudioMaterial by name table; DrivingZone/SoundZone/" +
                "AudioCollisionSubclass dropped; DriveOnMaterial ID 0, UseSoftCollision 0; PhysicsType/DriveOn by role (5.6). TO_StartingGate: see NAME_RULES"),
            new Policy("PhysicsRSData", "keep", "PhysicsRSData", "PhysicsType HaySolid(9) for every PhysicsAsset; CollisionAudioMaterial TuffBlock(33), " +
                "DriveOn 0, AIAvoid 1, AudioEmitter from the stock prototype"),
            new Policy("PopUpBaleRSData", "keep", "PopUpBaleRSData", "same mapping as PhysicsRSData + LinkedTriggerID, HaySolid"),
            new Policy("PopDownBaleRSData", "keep", "PopDownBaleRSData", "same mapping as PhysicsRSData + LinkedTriggerID, HaySolid"),
            new Policy("TriggerRSData", "keep", "TriggerRSData", "same props in both games"),
            new Policy("BillboardCrowdRSData", "keep", "BillboardCrowdRSData", "crowd decl + crowd materials"),
            new Policy("DistanceFogRSData", "replace", "template DistanceFogRSData", "values copied into the template DistanceFog"),
            new Policy("DropGateRSData", "replace", "template DropgateRSData TO_DropGate", "pose drives the template gate group (S8)"),
            new Policy("ThirtySecondBoardRSData", "replace", "template ThirtySecondBoardRSData", "pose drives the template board group (S8)"),
            new Policy("LeaderBoardRSData", "demote", "CollisionRSData", DEMOTE_NOTE),
            new Policy("ScoreTowerFlagHolderRSData", "demote", "CollisionRSData", DEMOTE_NOTE),
            new Policy("HoleShotLightRSData", "demote", "CollisionRSData", DEMOTE_NOTE),
            new Policy("TripleLightRSData", "demote", "CollisionRSData", DEMOTE_NOTE),
            new Policy("LeaderLightRSData", "demote", "CollisionRSData", DEMOTE_NOTE),
            new Policy("StartEntityFreeRideLineRSData", "synth", "StartEntityFreeRideRSData x12 in <L>FreeRide", "Index 1..12, same yaw, 3 ft apart along -right, Y = HF + 1 ft"),
            new Policy("TerrainRSData", "replace", "template HFTerrainRSData", "heightfield (S6); the template HFTerrainRSData stays; terrain assets are in the closure"),
            new Policy("ImageBasedLightRSData", "drop", null, "v1: template AmbientDirectionalLight/HDR/Overlay kept; IBL is the A/B variant --light ibl"),
            new Policy("MudManagerRSData", "drop", null, TEMPLATE_KEPT),
            new Policy("ParticleManagerRSData", "drop", null, TEMPLATE_KEPT),
            new Policy("MassiveAdEntityRSData", "drop", null, TEMPLATE_KEPT + " (its 18 MassiveAd sit under the HF)"),
            new Policy("AnimEntity*", "drop", null, "animated entity (crowd people, roaming, spline props): skinned or multi-node models and anim assets are not converted"),
            new Policy("SXSeatedCameraManRSData", "drop", null, "animated camera man (DESIGN 5.8: skinned row)"),
            new Policy("MXCameraPathRSData", "drop", null, "Untamed anim assets not converted; template cameras kept"),
            new Policy("MXReplayTowerCameraRSData", "drop", null, "Untamed replay cameras not converted; template cameras kept"),
            new Policy("CameraPanoramicRSData", "drop", null, "Untamed camera not converted; template cameras kept"),
            new Policy("JumbotronCameraRSData", "drop", null, "Untamed camera not converted; template cameras kept"),
            new Policy("AudioCrowdEmitterRSData", "drop", null, "Untamed audio not converted"),
            new Policy("TracksEntityRSData", "drop", null, "Untamed tyre-track system not converted"),
            new Policy("MudSplatterRSData", "drop", null, "Untamed effect not converted"),
            new Policy("ShadowPointEntityRSData", "drop", null, "Untamed effect not converted"),
            // Untamed free ride's pick-ups (the FreeRide sub-scene, a free ride world): Reflex has no such game
            new Policy("CollectibleBronzeRSData", "drop", null, "Untamed free ride collectible: no Reflex counterpart"),
            new Policy("CollectibleSilverRSData", "drop", null, "Untamed free ride collectible: no Reflex counterpart"),
            new Policy("CollectibleGoldRSData", "drop", null, "Untamed free ride collectible: no Reflex counterpart"),
            new Policy("LightFlareRSData", "drop", null, "Untamed effect not converted"),
            new Policy("TextureAnimControllerRSData", "drop", null, "texture animation not converted (surface 0 only)"),
            new Policy("AAARSData", "drop", null, "Untamed-only type"),
            new Policy("ScreenDustRSData", "drop", null, "Untamed effect not converted"),
            new Policy("WaterSystemRSData", "drop", null, "v1: water pits stay dry (A/B in WP13)"),
            new Policy("ForestSystemRSData", "drop", null, "v1: forests are backdrop (A/B in WP13)"),
            // not named in the DESIGN 5.8 table (WP1 survey of the 12 levels):
            new Policy("AudioZoneCubeRSData", "drop", null, "audio reverb zone; the template audio managers are kept", false),
            new Policy("OverlayLightRSData", "drop", null, "v1 uses the template lighting; " + TEMPLATE_KEPT, false),
            new Policy("ParticleSphereRSData", "drop", null, "particle emitter; Untamed particles not converted", false),
            new Policy("StartEntityFreeRideRSData", "drop", null, "the 12 free-ride starts are synthesised from the free-ride line pose (synth when it is the pose source)", false),
            new Policy("StartEntityFreestyleRSData", "drop", null, "freestyle start (not a target mode)", false),
            new Policy("StartEntitySnakeTagRSData", "drop", null, "mini-game start (not a target mode)", false),
            // Minimoto stadiums (DESIGN 25): Dyson's Base has one Untamed sound-zone entity (no other level has it)
            new Policy("SoundZonesRSData", "drop", null, "Untamed audio zones not converted; the template audio managers are kept", false),
            // Clearwater round (the reference's merged tools): Untamed breakable wooden fence pieces; no Reflex type converts them
            new Policy("BreakableFencePostRSData", "drop", null, "Untamed breakable fence post (no Reflex type)", false),
            new Policy("BreakableFenceSupportRSData", "drop", null, "Untamed breakable fence board (no Reflex type)", false),
            // the loading compound (UI_Indoor) only: the front end's garage spots, its screenshot camera and the spinning "Loading"
            // sprockets (no Reflex runtime for them in a free ride). Listed in level.json only for the compound, so the other levels'
            // records stay as they were.
            new Policy("CustomizeVehicleStartRSData", "drop", null, "front-end garage spot (rider / machine stand) of the loading compound", false, true),
            new Policy("CameraScreenshotRSData", "drop", null, "front-end screenshot camera of the loading compound", false, true),
            new Policy("TutorialPickupRSData", "drop", null, "the loading compound's spinning \"Loading\" sprockets (front-end markers)", false, true),
        };
        /// The loading compound's log-end terrain material (no texture of its own; drawn with the borrowed stumptop).
        public const string COMPOUND_LOG_ENDS = "UI_Indoor_LogEnds";
        const string FREERIDE_LINE_REFLEX = "StartEntityFreeRideRSData x12 in <L>FreeRide";       // POLICY['StartEntityFreeRideLineRSData']['reflex']

        /// Nationals (DESIGN 24): types the outdoor worlds add (none of them is in a stadium race merge). Consulted first for a level of
        /// mode 'nat' only, so the stadium policy and level.json bytes are unchanged. A national's level.json 'policy' is POLICY without
        /// these keys (the reference's POLICY has no fence rows) and 'policy_nat' is this table.
        static readonly Policy[] POLICY_NAT =
        {
            new Policy("AudioEmitterRSData", "drop", null, "Untamed audio not converted", false),
            new Policy("AudioLineEmitterRSData", "drop", null, "Untamed audio not converted", false),
            new Policy("BannerInstanceRSData", "drop", null, "cloth banner instance (Untamed banner asset type, no Reflex type)", false),
            new Policy("SingleBannerRSData", "drop", null, "cloth banner (Untamed banner asset type, no Reflex type)", false),
            new Policy("TrackSideFlagHolderRSData", "drop", null, "animated flag person (skinned model)", false),
            new Policy("OnFieldCrowdMapRSData", "drop", null, "Untamed on-field crowd map not converted", false),
            new Policy("GrassSystemRSData", "drop", null, "Untamed grass system not converted (bulk alpha cards: screen-band risk)", false),
            new Policy("LensFlareRSData", "drop", null, TEMPLATE_KEPT, false),
            new Policy("ShadowMapRSData", "drop", null, TEMPLATE_KEPT, false),
            // Clearwater: Untamed breakable wooden fence (post + board pieces held up by PostSupportRadius); no Reflex type converts it
            new Policy("BreakableFencePostRSData", "drop", null, "Untamed breakable fence post (no Reflex type)", false),
            new Policy("BreakableFenceSupportRSData", "drop", null, "Untamed breakable fence board (no Reflex type)", false),
            // Copper Valley: one far sky billboard 'Billboard' ~7,000 ft off the crop, no ModelAsset
            new Policy("BillboardRSData", "drop", null, "Untamed far sky billboard (outside every crop; no Reflex type)", false),
            // Kittery Point: 12 AI avoid volumes and 3 particle emitters (bare build: not converted)
            new Policy("AIAvoidRSData", "drop", null, "Untamed AI avoid volume (not converted in the bare national build)", false),
            new Policy("ParticleRSData", "drop", null, "particle emitter; Untamed particles not converted", false),
        };
        /// DESIGN 24 crop: a kept entity whose placed geometry lies wholly outside the national's HF square (inset by this much) is dropped
        /// (rule '+outside'); it would stand in the void past the HF edge.
        public const double OUTSIDE_INSET_FT = 2.0;
        /// A freestyle world (UNTAMED_FMX_OUTDOOR.md section 7): a CollisionRSData / ModelRSData entity wholly outside the HF square (the ridable
        /// area) but within this many ft of its centre in x and z is kept as scenery drawn without collision (rule '+farscenery'); beyond, or any
        /// other type (physics props), '+outside' as on a national. 2,048 = the 4,096 square the worlds had before the trim.
        public const double FMXW_SCENERY_HALF_FT = 2048.0;
        /// FMXW_DROP_TYPES: race-only types a freestyle world leaves out (rule '+fmxworld'; = the verifier's race-only types a world merge can hold).
        static readonly string[] FMXW_DROP_TYPES = { "TriggerRSData", "PopUpBaleRSData", "PopDownBaleRSData", "DropGateRSData", "ThirtySecondBoardRSData",
            "TDFEntityRSData", "SectionRaceTriggerRSData", "HoleShotLightRSData", "TimedSectionTriggerRSData" };
        /// A national's free-ride start lies at least this far inside the HF edge.
        const double NAT_FR_EDGE_FT = 64.0;
        /// gate_freeride_start: the DropGate pose moved this far back (no free-ride or snake/tag start inside the crop).
        public const double NAT_FR_GATE_BEHIND_FT = 40.0;

        // Visual round (DESIGN 24.54, opt-in --dress): track-side dressing drawn as static, draw-only ModelRSData.
        //  banners: a BannerInstanceRSData -> its two pole models (banner asset LeftPole / RightPole), each at its own matrix of the banner asset
        //    (BannerInstance04: x -/+ 10, y + 5 ft) times the entity matrix; MaterialList first half -> left pole, second half -> right pole. The
        //    right pole gets id + DRESS_ID_OFFSET. Each pole model carries its half of the sheet (front and back quads from pole-model y -0.5 to
        //    6.5 ft, out to the banner's middle): the rest shape of Untamed's banner cloth (the .banner's cloth mesh bannerMesh_penant: 20 x 7 ft,
        //    pinned along both poles from y -0.5 to 6.5), so the two halves meet as one upright sheet between the pole tops. The poles' uniform
        //    scale is not applied (BannerInstance04's right pole 1.01935: its half would stand 0.13 ft above the left half at the middle seam,
        //    where Untamed's simulated cloth runs on without one); it is kept in the dress record.
        //  fences: BreakableFencePost / BreakableFenceSupportRSData -> their own model. No collision on either; the crop rule applies.
        public static readonly string[] DRESS_KINDS = { "banners", "fences" };
        public const long DRESS_ID_OFFSET = 10_000_000;
        static readonly string[][] DRESS_PROP_TYPES =
        {
            new[] { "Name", "StringRSData" }, new[] { "Id", "UIntRSData" }, new[] { "Matrix", "MatrixRSData" }, new[] { "EnableTick", "BoolRSData" },
            new[] { "ExportName", "BoolRSData" }, new[] { "ModelAsset", "AssetRSData" }, new[] { "SurfaceAsset", "AssetRSData" },
            new[] { "MaterialList", "AssetListRSData" }, new[] { "AlwaysVisible", "BoolRSData" }, new[] { "CastsShadow", "BoolRSData" },
            new[] { "GroupNumber", "IntRSData" },
        };

        sealed class Rule
        {
            public readonly string name, kind, cls, reflex, why;
            public Rule(string name, string kind, string cls, string reflex, string why) { this.name = name; this.kind = kind; this.cls = cls; this.reflex = reflex; this.why = why; }
        }
        /// Entity-name rules, checked before the type policy (per kind): NAME_RULES[name][kind].
        static readonly Rule[] NAME_RULES =
        {
            new Rule("TO_StartingGate", "sx", "replace", "template CollisionRSData TO_StartingGate",
                "replaced by the template TO_StartingGate (GL_StartGate, 16 GateStart nodes); the Untamed gate base is a rigid multi-node model"),
            new Rule("TO_StartingGate", "fr", "drop", null, "no gate kit in the free-ride template (DESIGN 7); the Untamed gate base is a rigid multi-node model"),
            // Minimoto stadiums (DESIGN 25): Untamed's career activity-start trigger (TriggerID StartActivity, LevelConfig ExhibitionMinimoto = no
            // stock Reflex enum value; sits at the AAA start platform under the floor). No Reflex use.
            new Rule("Minimoto Trigger", "sx", "drop", null, "Untamed activity-start trigger (StartActivity / ExhibitionMinimoto); no Reflex role"),
            new Rule("Minimoto Trigger", "fr", "drop", null, "Untamed activity-start trigger (StartActivity / ExhibitionMinimoto); no Reflex role"),
        };
        /// Per-kind changes to the type policy: KIND_OVERRIDES[kind][type]. The free-ride template has no tdf, gate kit or 30 s board.
        static readonly Rule[] KIND_OVERRIDES =
        {
            new Rule("DropGateRSData", "fr", "drop", null, "no gate kit in the free-ride template (DESIGN 7)"),
            new Rule("ThirtySecondBoardRSData", "fr", "drop", null, "no race kit in the free-ride template (DESIGN 7)"),
        };
        static readonly string[] KINDS = { "sx", "fr" };

        /// policy_for(typ, mode): POLICY_NAT first for mode 'nat', then the exact entry, else the longest '*' prefix rule, else null.
        static Policy PolicyFor(string typ, string mode = null)
        {
            if (mode == "nat") foreach (var p in POLICY_NAT) if (p.key == typ) return p;
            foreach (var p in POLICY) if (p.key == typ) return p;
            Policy best = null;
            foreach (var p in POLICY)
                if (p.key.EndsWith("*", StringComparison.Ordinal) && typ.StartsWith(p.key.Substring(0, p.key.Length - 1), StringComparison.Ordinal) && (best == null || p.key.Length > best.key.Length)) best = p;
            return best;
        }

        /// classify(etype, name, kind): (cls, reflex, reason, rule) before the model check; cls null = the type is not in the table.
        static (string cls, string reflex, string reason, string rule) Classify(string etype, object name, string kind, string mode = null)
        {
            if (name is string nm)
                foreach (var r in NAME_RULES) if (r.name == nm && r.kind == kind) return (r.cls, r.reflex, r.why, "name:" + nm);
            foreach (var r in KIND_OVERRIDES) if (r.kind == kind && r.name == etype) return (r.cls, r.reflex, r.why, "kind:" + kind);
            var p = PolicyFor(etype, mode);
            if (p == null) return (null, null, "UNKNOWN type: not in the policy table", null);
            return (p.cls, p.reflex, p.note, "type:" + p.key);
        }

        // ------------------------------------------------------------------------------------------- Python text
        static string I(long v) => v.ToString(CultureInfo.InvariantCulture);

        /// '%s' % v.
        static string PyStr(object v)
        {
            switch (v)
            {
                case null: return "None";
                case string s: return s;
                case bool b: return b ? "True" : "False";
                case long l: return I(l);
                case int i: return I(i);
                case double d: return PyFloat(d);
                default: return PyRepr(v);
            }
        }
        static string PyFloat(double d) => double.IsNaN(d) ? "nan" : double.IsInfinity(d) ? (d > 0 ? "inf" : "-inf") : PyFormat.Repr(d);

        /// '%r' % v (str, None, numbers, lists, dicts, the ('raw', type, offset) tuple).
        static string PyRepr(object v)
        {
            switch (v)
            {
                case null: return "None";
                case string s: return StrRepr(s);
                case bool b: return b ? "True" : "False";
                case long l: return I(l);
                case int i: return I(i);
                case double d: return PyFloat(d);
                case UxRawRef raw: return "('raw', " + I(raw.type) + ", " + I(raw.offset) + ")";
                case JObj o:
                {
                    var sb = new StringBuilder("{");
                    for (int k = 0; k < o.items.Count; k++) { if (k > 0) sb.Append(", "); sb.Append(StrRepr(o.items[k].Key)).Append(": ").Append(PyRepr(o.items[k].Value)); }
                    return sb.Append('}').ToString();
                }
                case System.Collections.IEnumerable list:
                {
                    var sb = new StringBuilder("["); bool first = true;
                    foreach (var x in list) { if (!first) sb.Append(", "); first = false; sb.Append(PyRepr(x)); }
                    return sb.Append(']').ToString();
                }
                default: return System.Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }
        /// repr(str).
        static string StrRepr(string s)
        {
            char q = s.IndexOf('\'') >= 0 && s.IndexOf('"') < 0 ? '"' : '\'';
            var sb = new StringBuilder(s.Length + 2); sb.Append(q);
            foreach (char c in s)
            {
                if (c == q || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20 || c == 0x7F || (c >= 0x80 && c <= 0xA0) || c == 0xAD) sb.Append("\\x").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.Append(q).ToString();
        }

        /// '%.<digits>f' % x: the exact binary value rounded to the decimal place, ties to even (the same text on every runtime).
        internal static string Fixed(double x, int digits)
        {
            if (double.IsNaN(x)) return "nan";
            if (double.IsInfinity(x)) return x > 0 ? "inf" : "-inf";
            long bits = BitConverter.DoubleToInt64Bits(x);
            bool neg = bits < 0; int be = (int)((bits >> 52) & 0x7FF); long frac = bits & 0xFFFFFFFFFFFFFL;
            long m = be == 0 ? frac : frac | (1L << 52); int e = be == 0 ? -1074 : be - 1075;      // |x| = m * 2^e
            BigInteger num = m, den = BigInteger.One;
            if (e >= 0) num <<= e; else den <<= -e;
            num *= BigInteger.Pow(10, digits);
            var q = BigInteger.DivRem(num, den, out var r);
            int c = (2 * r).CompareTo(den);
            if (c > 0 || c == 0 && !q.IsEven) q += 1;
            string s = q.ToString(CultureInfo.InvariantCulture);
            if (digits > 0)
            {
                if (s.Length <= digits) s = new string('0', digits + 1 - s.Length) + s;
                s = s.Substring(0, s.Length - digits) + "." + s.Substring(s.Length - digits);
            }
            return (neg ? "-" : "") + s;
        }

        /// Python truth of a property value.
        static bool Truthy(object v)
        {
            switch (v)
            {
                case null: return false;
                case string s: return s.Length > 0;
                case bool b: return b;
                case long l: return l != 0;
                case int i: return i != 0;
                case double d: return d != 0;
                case JObj o: return o.items.Count > 0;
                case List<object> l: return l.Count > 0;
                default: return true;
            }
        }
        /// A dictionary key that is equal when the Python values are (5 == 5.0, a str only equals a str).
        static string KeyOf(object v)
        {
            switch (v)
            {
                case null: return "n";
                case string s: return "s" + s;
                case bool b: return "i" + (b ? "1" : "0");
                case long l: return "i" + I(l);
                case int i: return "i" + I(i);
                case double d: return d == Math.Floor(d) && Math.Abs(d) < 9e15 ? "i" + I((long)d) : "f" + PyFloat(d);
                default: return "r" + PyRepr(v);
            }
        }

        // ------------------------------------------------------------------------------------------- JSON helpers
        /// float(str(np.float32(v))): the double nearest to the shortest decimal that reads back as the same float32 (numpy's Dragon4
        /// in unique mode: the fewest digits inside the rounding interval, the closest of them, a tie to the even digit). Exact
        /// integer arithmetic.
        internal static double F32Shortest(float v) => F32Short(v, out _);

        /// F32Shortest, and the text json.dumps writes for the result (repr of that double: the same digits), or null for a NaN / infinity.
        internal static double F32Short(float v, out string text)
        {
            text = null;
            if (float.IsNaN(v) || float.IsInfinity(v)) return v;
            if (v == 0) { text = BitConverter.SingleToInt32Bits(v) < 0 ? "-0.0" : "0.0"; return v; }
            float av = Math.Abs(v);
            if (av < 16777216f && av == (float)Math.Floor(av)) { text = I((long)v) + ".0"; return v; }      // an integer below 2^24 is its own shortest decimal
            int bits = BitConverter.SingleToInt32Bits(av);
            int be = (bits >> 23) & 0xFF; int frac = bits & 0x7FFFFF;
            long m = be == 0 ? frac : frac | (1 << 23); int e = be == 0 ? -149 : be - 150;      // av = m * 2^e
            // av and its rounding interval as fractions over a common denominator: num / den, (num - halfLow, num + halfHigh) / den
            BigInteger num, den, halfLow, halfHigh;
            bool asym = frac == 0 && be > 1;            // a power of two: the gap below is half the gap above
            if (e >= 0) { num = new BigInteger(m) << (e + 2); den = 4; halfHigh = BigInteger.One << (e + 1); halfLow = asym ? BigInteger.One << e : halfHigh; }
            else { num = new BigInteger(m) << 2; den = BigInteger.One << (2 - e); halfHigh = 2; halfLow = asym ? 1 : 2; }
            bool inclusive = (m & 1) == 0;
            int k = (int)Math.Floor(Math.Log10(av));    // 10^k <= av < 10^(k+1), corrected exactly below
            while (Pow10Cmp(num, den, k) < 0) k--;
            while (Pow10Cmp(num, den, k + 1) >= 0) k++;
            for (int p = 1; p <= 9; p++)
            {
                int scale = p - 1 - k;                  // candidates: integers near av * 10^scale
                BigInteger n = num, d = den, lo = num - halfLow, hi = num + halfHigh;
                if (scale >= 0) { var t = BigInteger.Pow(10, scale); n *= t; lo *= t; hi *= t; } else d *= BigInteger.Pow(10, -scale);
                BigInteger q = BigInteger.DivRem(n, d, out BigInteger r);       // floor
                BigInteger best = BigInteger.MinusOne;
                bool down = q > 0 && Inside(q * d, lo, hi, inclusive), up = Inside((q + 1) * d, lo, hi, inclusive);
                if (down && up)
                {
                    int c = (2 * r).CompareTo(d);
                    best = c < 0 ? q : c > 0 ? q + 1 : (q.IsEven ? q : q + 1);
                }
                else if (down) best = q;
                else if (up) best = q + 1;
                if (best < 0) continue;
                string ds = best.ToString(CultureInfo.InvariantCulture);
                double val = UxJson.ParseDouble(ds + "e" + (-scale).ToString(CultureInfo.InvariantCulture));
                text = (v < 0 ? "-" : "") + ReprText(ds.TrimEnd('0'), ds.Length - scale);
                return v < 0 ? -val : val;
            }
            return v;       // nine digits always identify a float32; not reached
        }
        /// repr(float) of the value 0.<digits> * 10^point (PyFormat.Repr's layout: fixed notation for 1e-4 <= x < 1e16, else d.ddde+XX).
        static string ReprText(string digits, int point)
        {
            int sci = point - 1;
            if (sci >= -4 && sci < 16)
            {
                if (point <= 0) return "0." + new string('0', -point) + digits;
                if (point >= digits.Length) return digits + new string('0', point - digits.Length) + ".0";
                return digits.Substring(0, point) + "." + digits.Substring(point);
            }
            return (digits.Length > 1 ? digits[0] + "." + digits.Substring(1) : digits) + "e" + (sci < 0 ? "-" : "+") + Math.Abs(sci).ToString("00", CultureInfo.InvariantCulture);
        }
        static bool Inside(BigInteger x, BigInteger lo, BigInteger hi, bool inclusive)
        {
            int cl = x.CompareTo(lo), ch = x.CompareTo(hi);
            return inclusive ? cl >= 0 && ch <= 0 : cl > 0 && ch < 0;
        }
        static int Pow10Cmp(BigInteger num, BigInteger den, int k)
            => k >= 0 ? num.CompareTo(den * BigInteger.Pow(10, k)) : (num * BigInteger.Pow(10, -k)).CompareTo(den);

        sealed class Cleaner
        {
            readonly Dictionary<int, double> _cache = new Dictionary<int, double>();
            /// The JSON text of the doubles met so far, by their bits (a float32's is known from its shortest decimal).
            public readonly Dictionary<long, string> repr = new Dictionary<long, string>();
            /// _f32s(x): the shortest decimal that reads back to the same float32 when x is one; other floats unchanged.
            public double F32s(double x)
            {
                if (double.IsNaN(x) || double.IsInfinity(x)) throw new UxException("non-finite float " + PyFloat(x));
                float v = (float)x;
                if ((double)v != x) return x;
                int key = BitConverter.SingleToInt32Bits(v);
                if (!_cache.TryGetValue(key, out double r))
                {
                    r = F32Short(v, out string text); _cache[key] = r;
                    if (text != null) repr[BitConverter.DoubleToInt64Bits(r)] = text;
                }
                return r;
            }
            /// clean(o).
            public object Clean(object o)
            {
                switch (o)
                {
                    case null: return null;
                    case string _: case bool _: case long _: return o;
                    case int i: return (long)i;
                    case double d: return F32s(d);
                    case JObj j:
                    {
                        var r = new JObj();
                        foreach (var kv in j.items) r.items.Add(new KeyValuePair<string, object>(kv.Key, Clean(kv.Value)));
                        return r;
                    }
                    case UxRawRef raw: return new List<object> { "raw", raw.type, raw.offset };
                    case List<object> l:
                    {
                        var r = new List<object>(l.Count);
                        foreach (var x in l) r.Add(Clean(x));
                        return r;
                    }
                    case double[] a:
                    {
                        var r = new List<object>(a.Length);
                        foreach (double x in a) r.Add(F32s(x));
                        return r;
                    }
                    case System.Collections.IEnumerable en:
                    {
                        var r = new List<object>();
                        foreach (var x in en) r.Add(Clean(x));
                        return r;
                    }
                    default: return o;
                }
            }
        }

        /// ux_common.dumps_json(doc, 1) of a cleaned document (objects, lists, strings, integers, floats, booleans, null): sorted keys,
        /// indent 1, raw UTF-8, a final newline. The same bytes as UxJson.DumpsUx; the float texts are cached (a level.json holds
        /// tens of thousands of floats, most of them repeated or float32 values whose text the cleaner already knows).
        static string DumpsDocument(object doc, Dictionary<long, string> repr)
        {
            var sb = new StringBuilder(1 << 22);
            WriteJson(sb, doc, 0, repr);
            return sb.Append('\n').ToString();
        }
        static void WriteJson(StringBuilder sb, object v, int depth, Dictionary<long, string> repr)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case string s: WriteJsonString(sb, s); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case double d:
                {
                    long bits = BitConverter.DoubleToInt64Bits(d);
                    if (!repr.TryGetValue(bits, out string t))
                    {
                        if (double.IsNaN(d) || double.IsInfinity(d)) throw new UxException("Out of range float values are not JSON compliant: " + PyFloat(d));
                        t = PyFormat.Repr(d); repr[bits] = t;
                    }
                    sb.Append(t); return;
                }
                case JObj o:
                {
                    if (o.items.Count == 0) { sb.Append("{}"); return; }
                    var items = o.items.ToArray();
                    Array.Sort(items, (a, c) => string.CompareOrdinal(a.Key, c.Key));
                    sb.Append('{');
                    for (int k = 0; k < items.Length; k++)
                    {
                        if (k > 0) sb.Append(',');
                        sb.Append('\n').Append(' ', depth + 1);
                        WriteJsonString(sb, items[k].Key); sb.Append(": ");
                        WriteJson(sb, items[k].Value, depth + 1, repr);
                    }
                    sb.Append('\n').Append(' ', depth).Append('}');
                    return;
                }
                case List<object> list:
                {
                    if (list.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        sb.Append('\n').Append(' ', depth + 1);
                        WriteJson(sb, list[k], depth + 1, repr);
                    }
                    sb.Append('\n').Append(' ', depth).Append(']');
                    return;
                }
                default: throw new UxException("not JSON serialisable: " + v.GetType().Name);
            }
        }
        static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= 0x20 && c != '"' && c != '\\') continue;
                sb.Append(s, run, i - run); run = i + 1;
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default: sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                }
            }
            sb.Append(s, run, s.Length - run).Append('"');
        }

        /// json.dumps(clean(a)) == json.dumps(clean(b)) for two property values: the same structure, key order, types and float32 values.
        static bool SameProps(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is JObj ja)
            {
                if (!(b is JObj jb) || ja.items.Count != jb.items.Count) return false;
                for (int i = 0; i < ja.items.Count; i++) if (ja.items[i].Key != jb.items[i].Key || !SameProps(ja.items[i].Value, jb.items[i].Value)) return false;
                return true;
            }
            if (a is List<object> la)
            {
                if (!(b is List<object> lb) || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) if (!SameProps(la[i], lb[i])) return false;
                return true;
            }
            if (a is double da) return b is double db && BitConverter.DoubleToInt64Bits(da) == BitConverter.DoubleToInt64Bits(db);
            if (a is long xa) return b is long xb && xa == xb;
            if (a is string sa) return b is string sb && sa == sb;
            if (a is UxRawRef ra) return b is UxRawRef rb && ra.type == rb.type && ra.offset == rb.offset;
            return a.Equals(b);
        }

        // ------------------------------------------------------------------------------------------- arctan2, platform independent
        // Double-double arithmetic (Dekker / Knuth; no fused multiply-add), accurate to about 2^-100: the rounded result is the
        // correctly rounded arctan2 except in cases closer to a rounding boundary than that.
        static void TwoSum(double a, double b, out double s, out double e) { s = a + b; double bb = s - a; e = (a - (s - bb)) + (b - bb); }
        static void Quick(double a, double b, out double s, out double e) { s = a + b; e = b - (s - a); }
        static void TwoProd(double a, double b, out double p, out double e)
        {
            p = a * b;
            double t = 134217729.0 * a, ah = t - (t - a), al = a - ah;
            t = 134217729.0 * b; double bh = t - (t - b), bl = b - bh;
            e = ((ah * bh - p) + ah * bl + al * bh) + al * bl;
        }
        static void DdAdd(double ah, double al, double bh, double bl, out double h, out double l)
        {
            TwoSum(ah, bh, out double s, out double e); TwoSum(al, bl, out double t, out double f);
            e += t; Quick(s, e, out s, out e); e += f; Quick(s, e, out h, out l);
        }
        static void DdMul(double ah, double al, double bh, double bl, out double h, out double l)
        {
            TwoProd(ah, bh, out double p, out double e);
            e += ah * bl + al * bh;
            Quick(p, e, out h, out l);
        }
        static void DdDiv(double ah, double al, double bh, double bl, out double h, out double l)
        {
            double q1 = ah / bh;
            DdMul(bh, bl, q1, 0, out double ph, out double pl);
            DdAdd(ah, al, -ph, -pl, out double rh, out double rl);
            double q2 = rh / bh;
            DdMul(bh, bl, q2, 0, out ph, out pl);
            DdAdd(rh, rl, -ph, -pl, out rh, out rl);
            double q3 = rh / bh;
            Quick(q1, q2, out double s, out double e);
            DdAdd(s, e, q3, 0, out h, out l);
        }
        static void DdSqrt(double ah, double al, out double h, out double l)
        {
            double x = 1.0 / Math.Sqrt(ah), ax = ah * x;
            TwoProd(ax, ax, out double ph, out double pl);
            DdAdd(ah, al, -ph, -pl, out double dh, out double _);
            TwoSum(ax, dh * (x * 0.5), out h, out l);
        }
        const double PI_HI = 3.141592653589793, PI_LO = 1.2246467991473532e-16;
        const int ATAN_TERMS = 18;
        static readonly double[] s_invOddHi = new double[ATAN_TERMS + 1], s_invOddLo = new double[ATAN_TERMS + 1];
        static UxLevel()
        {
            for (int n = 0; n <= ATAN_TERMS; n++) DdDiv(1.0, 0, 2 * n + 1, 0, out s_invOddHi[n], out s_invOddLo[n]);
        }

        /// arctan2(y, x) as a double, by double-double arithmetic for finite non-zero arguments of ordinary size; the special cases
        /// (zeros, infinities, NaN, magnitudes outside 2^-400 .. 2^400) are Math.Atan2's.
        internal static double Atan2(double y, double x)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y);
            const double tiny = 3.87e-121, huge = 2.58e120;         // 2^-400, 2^400
            if (!(ax > tiny && ax < huge && ay > tiny && ay < huge)) return Math.Atan2(y, x);
            bool swap = ay > ax;
            DdDiv(swap ? ax : ay, 0, swap ? ay : ax, 0, out double th, out double tl);       // t in (0, 1]
            // atan(t) = 8 atan(u) after three halvings u = t / (1 + sqrt(1 + t^2)): u <= tan(pi / 32)
            for (int k = 0; k < 3; k++)
            {
                DdMul(th, tl, th, tl, out double sh, out double sl);
                DdAdd(sh, sl, 1.0, 0, out sh, out sl);
                DdSqrt(sh, sl, out double rh, out double rl);
                DdAdd(rh, rl, 1.0, 0, out rh, out rl);
                DdDiv(th, tl, rh, rl, out th, out tl);
            }
            DdMul(th, tl, th, tl, out double uh, out double ul);
            double ph = s_invOddHi[ATAN_TERMS], pl = s_invOddLo[ATAN_TERMS];
            for (int n = ATAN_TERMS - 1; n >= 0; n--)
            {
                DdMul(ph, pl, uh, ul, out ph, out pl);
                DdAdd(s_invOddHi[n], s_invOddLo[n], -ph, -pl, out ph, out pl);
            }
            DdMul(ph, pl, th, tl, out double ah, out double al);
            ah *= 8; al *= 8;
            if (swap) DdAdd(PI_HI * 0.5, PI_LO * 0.5, -ah, -al, out ah, out al);
            if (x < 0) DdAdd(PI_HI, PI_LO, -ah, -al, out ah, out al);
            double a = ah + al;
            return y < 0 ? -a : a;
        }
        const double RAD2DEG = 180.0 / Math.PI;

        // ------------------------------------------------------------------------------------------- extract index
        sealed class IxAsset
        {
            public int index; public UxDiscAsset asset;
            public string name, type, package, file, md5; public long size;
            public byte[] kept;             // the bytes the header facts need (whole for small types and surfaces, the head of a texture)
        }

        /// ExtractIndex: extract/<Level>/index.json looked up by (type, name) ignoring case; the first entry of a pair wins.
        sealed class Index
        {
            public readonly List<IxAsset> assets = new List<IxAsset>();
            public readonly Dictionary<int, List<string>> bakeProblems = new Dictionary<int, List<string>>();     // rigid_bake_problems by asset
            readonly Dictionary<string, IxAsset> _byKey = new Dictionary<string, IxAsset>(StringComparer.Ordinal);
            readonly Dictionary<string, IxAsset> _byFile = new Dictionary<string, IxAsset>(StringComparer.Ordinal);
            public void Add(IxAsset a)
            {
                assets.Add(a);
                string k = a.type + "\n" + UxCommon.PyLower(a.name);
                if (!_byKey.ContainsKey(k)) _byKey[k] = a;
                string f = UxCommon.PyLower(a.file);
                if (!_byFile.ContainsKey(f)) _byFile[f] = a;
            }
            /// get(name, typ).
            public IxAsset Get(object name, string typ)
            {
                if (!Truthy(name) || typ == null) return null;
                return _byKey.TryGetValue(typ + "\n" + UxCommon.PyLower(PyStr(name)), out var a) ? a : null;
            }
            /// The asset behind a path below extract/<Level> (the reference's file system ignores case), or null.
            public IxAsset File(string file) => _byFile.TryGetValue(UxCommon.PyLower(file), out var a) ? a : null;
        }

        // ------------------------------------------------------------------------------------------- header facts
        const int TEXTURE_HEAD = 0x28 + 16 * 64;

        /// model_facts.
        static JObj ModelFacts(Index ix, IxAsset a)
        {
            byte[] data = a.kept;
            var m = UxMesh.ReadModel(data);
            var r = new JObj().Set("boned", m.boned).Set("skinned", m.skinned && !m.boned).Set("static", !m.skinned).Set("nodes", (long)m.hdr[3]).Set("ngroups", (long)m.ngroups);
            if (!m.skinned) r.Set("draw_distance", (long)m.draw_distance).Set("default_materials", StrList(m.materials));
            else if (m.boned)
            {
                // a rigid multi-node model whose node matrices are the identity and whose surface has no skinning can be drawn as a
                // static model (uxmesh.read_model_rigid)
                string file = a.file.Substring(a.file.LastIndexOf('/') + 1);
                string stem = file.LastIndexOf('.') > 0 ? file.Substring(0, file.LastIndexOf('.')) : file;
                var sp = ix.File("surface/" + stem + ".surface");
                List<string> pr; UxModel mr = null;
                try
                {
                    mr = UxMesh.ReadModelRigid(data);
                    pr = sp != null ? UxMesh.RigidStaticProblems(mr, UxMesh.ReadSurface(sp.kept)) : new List<string> { "surface " + stem + ".surface not in extract" };
                }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { pr = new List<string> { "rigid layout: " + ex.Message }; }
                r.Set("rigid_static", pr.Count == 0);
                if (pr.Count != 0) r.Set("rigid_static_problems", StrList(pr));
                else r.Set("draw_distance", (long)mr.draw_distance).Set("default_materials", StrList(mr.materials)).Set("node_names", StrList(mr.node_names));
            }
            return r;
        }
        static List<object> StrList(IEnumerable<string> s) { var l = new List<object>(); foreach (var x in s) l.Add(x); return l; }

        /// rigid_bake_problems(path): [] when a rigid multi-node model can be drawn static with each group's node matrix baked into its
        /// vertices (DESIGN 24.10, --rigid-models bake): readable rigid layout, the surface has the model's group count, no skinned group,
        /// every group binds an existing node with an invertible matrix (|det| >= 1e-6).
        static List<string> RigidBakeProblems(Index ix, IxAsset a)
        {
            lock (ix.bakeProblems)
                if (ix.bakeProblems.TryGetValue(a.index, out var have)) return have;
            var o = new List<string>();
            UxModel mr; List<UxGroup> gs;
            try
            {
                mr = UxMesh.ReadModelRigid(a.kept);
                string file = a.file.Substring(a.file.LastIndexOf('/') + 1);
                string stem = file.LastIndexOf('.') > 0 ? file.Substring(0, file.LastIndexOf('.')) : file;
                var sp = ix.File("surface/" + stem + ".surface");
                if (sp == null) throw new UxException("[Errno 2] No such file or directory: '" + stem + ".surface'");
                gs = UxMesh.ReadSurface(sp.kept);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { o.Add("rigid layout: " + ex.Message); gs = null; mr = null; }
            if (mr != null)
            {
                if (gs.Count != mr.ngroups) o.Add("surface has " + gs.Count + " groups, model " + mr.ngroups);
                for (int gi = 0; gi < gs.Count; gi++)
                    if (gs[gi].flags != 0 || gs[gi].bidx != null || gs[gi].bwgt != null) o.Add("surface group " + gi + " is skinned");
                foreach (var r in mr.recs)
                {
                    int k = (int)r[2];
                    bool bad = k >= mr.node_matrices.Count;
                    if (!bad)
                    {
                        var nm = mr.node_matrices[k]; var R = new double[9];
                        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) R[3 * i + j] = nm[4 * i + j];
                        // abs(det) < 1e-6 as the reference writes it: a NaN determinant is not "singular" there either.
                        bad = Math.Abs(R[0] * (R[4] * R[8] - R[5] * R[7]) - R[1] * (R[3] * R[8] - R[5] * R[6]) + R[2] * (R[3] * R[7] - R[4] * R[6])) < 1e-6;
                    }
                    if (bad) o.Add("group binds node " + k + " (missing or singular)");
                }
            }
            lock (ix.bakeProblems) ix.bakeProblems[a.index] = o;
            return o;
        }

        /// surface_facts.
        static JObj SurfaceFacts(byte[] head)
        {
            UxBin.Require(head.Length >= 12, "unpack requires a buffer of 12 bytes");
            if (UxBin.U32BE(head, 0) != UxMesh.SURF_MAGIC) throw new UxException("not an Untamed surface");
            return new JObj().Set("ngroups", (long)UxBin.U32BE(head, 8)).Set("version", (long)UxBin.U32BE(head, 4));
        }
        /// collis_facts.
        static JObj CollisFacts(byte[] head)
        {
            UxBin.Require(head.Length >= 16, "unpack requires a buffer of 16 bytes");
            if (UxBin.U32BE(head, 0) != UxMesh.COLLIS_MAGIC || head[4] != 'c' || head[5] != 'o' || head[6] != 'l' || head[7] != 0) throw new UxException("not an Untamed collis");
            return new JObj().Set("kind", (long)UxBin.U32BE(head, 12)).Set("version", (long)UxBin.U32BE(head, 8));
        }
        /// texture_facts.
        static JObj TextureFacts(byte[] h)
        {
            UxBin.Require(h.Length >= 28, "unpack_from requires a buffer of at least 28 bytes");
            uint magic = UxBin.U32BE(h, 0), nsurf = UxBin.U32BE(h, 12), kind = UxBin.U32BE(h, 20), flags = UxBin.U32BE(h, 24);
            if (magic != UxTex.MAGIC) throw new UxException("not an Untamed texture");
            UxBin.Require(h.Length >= 0x28 + 16, "unpack_from requires a buffer of at least 56 bytes");
            uint mips = UxBin.U32BE(h, 0x28), w = UxBin.U32BE(h, 0x2C), hh = UxBin.U32BE(h, 0x30), fmt = UxBin.U32BE(h, 0x34);
            return new JObj().Set("width", (long)w).Set("height", (long)hh).Set("mips", (long)mips).Set("frames", (long)nsurf).Set("kind", (long)kind).Set("flags", (long)flags)
                .Set("format", UxTex.Xfmt(fmt).name).Set("d3dformat", fmt.ToString("x8", CultureInfo.InvariantCulture));
        }
        /// material_facts.
        static JObj MaterialFacts(byte[] data)
        {
            var m = UxMat.ReadMaterial(data, true);
            var tex = new List<object>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in m.passes)
                foreach (var t in p.textures)
                    if (!string.IsNullOrEmpty(t.Key) && seen.Add(UxCommon.PyLower(t.Key))) tex.Add(t.Key);
            var p0 = m.passes.Count > 0 ? m.passes[0] : null;
            return new JObj().Set("passes", (long)m.passes.Count).Set("shader", p0?.vs).Set("textures", tex).Set("ntextures", (long)tex.Count)
                .Set("blend", p0 != null ? UxMat.BlendClass(p0.states) : null);
        }

        /// file_facts(typ, path, size): the facts (JObj) or why not (string). A file read from the disc always exists with its index
        /// size, so only 'does not parse' remains of the reference's three failures.
        static object FileFacts(Index ix, IxAsset a)
        {
            try
            {
                switch (a.type)
                {
                    case "model": return ModelFacts(ix, a);
                    case "surface": return SurfaceFacts(a.kept);
                    case "collis": return CollisFacts(a.kept);
                    case "texture": return TextureFacts(a.kept);
                    case "material": return MaterialFacts(a.kept);
                    default: return new JObj();
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { return "does not parse: " + ex.Message; }
        }

        // ------------------------------------------------------------------------------------------- closure
        sealed class ClItem
        {
            public string name, file, package, md5; public long size; public IxAsset a;
            public readonly HashSet<string> ref_names = new HashSet<string>(StringComparer.Ordinal), materials = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<long> entities = new HashSet<long>();
            public bool terrain, facts;
            public readonly JObj x = new JObj();           // the header facts and the flags added later (as_female, with_collision ...)
        }
        sealed class Miss { public string type, material, why; public object name; public long? entity; }

        /// Closure: the asset closure keyed by (type, canonical extract name).
        sealed class Closure
        {
            readonly Run _run; readonly Index _ix;
            public readonly Dictionary<string, List<ClItem>> lists = new Dictionary<string, List<ClItem>>(StringComparer.Ordinal);
            readonly Dictionary<string, ClItem> _map = new Dictionary<string, ClItem>(StringComparer.Ordinal);
            public readonly List<Miss> misses = new List<Miss>();
            readonly Dictionary<string, string> _failed = new Dictionary<string, string>(StringComparer.Ordinal);

            public Closure(Run run) { _run = run; _ix = run.ix; foreach (string t in CLOSURE_TYPES) lists[t] = new List<ClItem>(); }
            public ClItem Item(string typ, string cn) => cn != null && _map.TryGetValue(typ + "\n" + cn, out var r) ? r : null;
            public bool Has(string typ, string cn) => Item(typ, cn) != null;

            /// add(typ, name, entity, terrain, material): one reference; the canonical name, or null (a miss is recorded).
            public string Add(string typ, object name, long? entity = null, bool terrain = false, string material = null)
            {
                var a = _ix.Get(name, typ);
                if (a == null) { misses.Add(new Miss { type = typ, name = name, entity = entity, material = material }); return null; }
                string cn = a.name, key = typ + "\n" + cn;
                if (_failed.TryGetValue(key, out string why))
                {
                    misses.Add(new Miss { type = typ, name = name, entity = entity, material = material, why = "file " + a.file + " " + why });
                    return null;
                }
                if (!_map.TryGetValue(key, out var r))
                {
                    r = new ClItem { name = cn, file = a.file, package = a.package, size = a.size, md5 = a.md5, a = a };
                    _map[key] = r; lists[typ].Add(r);
                }
                r.ref_names.Add(PyStr(name));
                if (entity != null) r.entities.Add(entity.Value);
                if (terrain) r.terrain = true;
                if (material != null) r.materials.Add(material);
                return cn;
            }

            /// fill(typ): the header facts of every item not yet filled; an unreadable file becomes a miss.
            public void Fill(string typ)
            {
                var todo = new List<ClItem>();
                foreach (var r in lists[typ]) if (!r.facts) todo.Add(r);
                if (todo.Count == 0) return;
                todo.Sort((p, q) => string.CompareOrdinal(p.name, q.name));       // facts_many: sorted(jobs, key=str)
                var jobs = new List<IxAsset>(todo.Count); foreach (var r in todo) jobs.Add(r.a);
                _run.FactsMany(jobs);
                foreach (var r in todo)
                {
                    object f = _run.facts[r.a.index];
                    if (f is JObj fo) { foreach (var kv in fo.items) r.x.Set(kv.Key, kv.Value); r.facts = true; continue; }
                    string why = (string)f, key = typ + "\n" + r.name;
                    _failed[key] = why;
                    long? first = null; foreach (long id in r.entities) if (first == null || id < first) first = id;
                    misses.Add(new Miss { type = typ, name = r.name, entity = first, why = "file " + r.file + " " + why });
                    _map.Remove(key); lists[typ].Remove(r);
                }
            }

            /// to_json().
            public JObj ToJson()
            {
                var o = new JObj();
                foreach (string t in CLOSURE_TYPES)
                {
                    var d = new JObj();
                    foreach (var r in lists[t])
                    {
                        var j = new JObj();
                        j.items.Add(new KeyValuePair<string, object>("name", r.name));
                        j.items.Add(new KeyValuePair<string, object>("ref_names", SortedStrings(r.ref_names)));
                        j.items.Add(new KeyValuePair<string, object>("file", r.file));
                        j.items.Add(new KeyValuePair<string, object>("package", r.package));
                        j.items.Add(new KeyValuePair<string, object>("size", r.size));
                        j.items.Add(new KeyValuePair<string, object>("md5", r.md5));
                        j.items.Add(new KeyValuePair<string, object>("entities", SortedLongs(r.entities)));
                        j.items.Add(new KeyValuePair<string, object>("terrain", r.terrain));
                        if (t == "texture") j.items.Add(new KeyValuePair<string, object>("materials", SortedStrings(r.materials)));
                        foreach (var kv in r.x.items) j.Set(kv.Key, kv.Value);
                        d.items.Add(new KeyValuePair<string, object>(r.name, j));
                    }
                    o.items.Add(new KeyValuePair<string, object>(t, d));
                }
                return o;
            }
        }
        static List<object> SortedStrings(IEnumerable<string> s)
        {
            var l = new List<string>(s); l.Sort(string.CompareOrdinal);
            var o = new List<object>(l.Count); foreach (var x in l) o.Add(x); return o;
        }
        static List<object> SortedLongs(IEnumerable<long> s)
        {
            var l = new List<long>(s); l.Sort();
            var o = new List<object>(l.Count); foreach (var x in l) o.Add(x); return o;
        }

        // ------------------------------------------------------------------------------------------- placed surfaces
        /// What sky_dome_facts and placed_top_y measure of a surface placed by an entity matrix (row vectors, Untamed frame).
        internal struct Placed { public double rad, el95, top; public bool hasElev; public bool hasXz; public double xmin, xmax, zmin, zmax; }

        /// W = P @ M[:3, :3] + M[3, :3] in float64 (the reference's dgemm rounds each element as the fused chain k = 0, 1, 2), then:
        /// rad = max horizontal radius, el95 = the 95th percentile of the elevation angle from the origin (degrees; computed when
        /// wanted), top = the highest y of the finite rows (-inf when there is none). No vertex: rad 0, el95 0, top -inf.
        internal static Placed PlaceSurface(double[] P, double[] M, bool elevation, bool libraryAtan2 = false)
        {
            int n = P.Length / 3;
            var r = new Placed { rad = 0.0, el95 = 0.0, top = double.NegativeInfinity, hasElev = true };
            if (n == 0) return r;
            double m00 = M[0], m01 = M[1], m02 = M[2], m10 = M[4], m11 = M[5], m12 = M[6], m20 = M[8], m21 = M[9], m22 = M[10], tx = M[12], ty = M[13], tz = M[14];
            var wy = new double[n]; var rr = new double[n];
            double rad = double.NegativeInfinity, top = double.NegativeInfinity; bool radNan = false;
            for (int i = 0; i < n; i++)
            {
                double p0 = P[3 * i], p1 = P[3 * i + 1], p2 = P[3 * i + 2];
                double x = UxNp.Fma(p2, m20, UxNp.Fma(p1, m10, p0 * m00)) + tx;
                double y = UxNp.Fma(p2, m21, UxNp.Fma(p1, m11, p0 * m01)) + ty;
                double z = UxNp.Fma(p2, m22, UxNp.Fma(p1, m12, p0 * m02)) + tz;
                double h = Math.Sqrt(x * x + z * z);
                wy[i] = y; rr[i] = h;
                if (double.IsNaN(h)) radNan = true; else if (h > rad) rad = h;
                if (UxNp.Finite(x) && UxNp.Finite(y) && UxNp.Finite(z))
                {
                    if (y > top) top = y;
                    // placed_xz_bounds: (xmin, xmax, zmin, zmax) of the finite rows
                    if (!r.hasXz) { r.xmin = r.xmax = x; r.zmin = r.zmax = z; r.hasXz = true; }
                    else { if (x < r.xmin) r.xmin = x; if (x > r.xmax) r.xmax = x; if (z < r.zmin) r.zmin = z; if (z > r.zmax) r.zmax = z; }
                }
            }
            r.rad = radNan ? UxNp.NaN : rad; r.top = top;
            if (!elevation) { r.hasElev = false; return r; }
            // elev = degrees(arctan2(W.y, max(r, 1e-6))); np.percentile(elev, 95), method 'linear'
            var elev = new double[n]; bool nan = false;
            for (int i = 0; i < n; i++)
            {
                double h = rr[i]; if (!(h >= 1e-6) && !double.IsNaN(h)) h = 1e-6;
                double v = (libraryAtan2 ? Math.Atan2(wy[i], h) : Atan2(wy[i], h)) * RAD2DEG;
                elev[i] = v; if (double.IsNaN(v)) nan = true;
            }
            if (nan) { r.el95 = UxNp.NaN; return r; }
            Array.Sort(elev);
            double virt = (n - 1) * (95.0 / 100.0);
            double prevIndex = Math.Floor(virt);
            double a, b, gamma;
            if (virt >= n - 1) { a = b = elev[n - 1]; gamma = virt - (-1.0); }
            else { a = elev[(int)prevIndex]; b = elev[(int)prevIndex + 1]; gamma = virt - prevIndex; }
            double diff = b - a;
            r.el95 = gamma >= 0.5 ? b - diff * (1 - gamma) : a + diff * gamma;
            return r;
        }

        // ------------------------------------------------------------------------------------------- one level, shared by its kinds
        sealed class Rec
        {
            public UxEntity e; public long id; public string type, sub; public object name;
            public string cls, reflex, reason, rule, policy_cls;
            public bool collision;
            public JObj model, sky_dome, underworld, dress;
            public List<object> refs, crosses_hf_edge;
            public bool outside_crop, far_scenery, in_reset;
        }

        sealed class Run
        {
            public UxDiscLevel disc; public UxLevelRow lv; public UxLevelOptions opt; public CancellationToken cancel; public ParallelOptions po;
            public List<UxXSubScene> subs; public List<KeyValuePair<string, UxXSubScene>> byShort; public string champ;
            public UxXSubScene baseSub, chSub;
            public List<(object id, string sub, UxEntity entity)> merged;
            public Dictionary<long, List<object>> present = new Dictionary<long, List<object>>();
            public List<string> sceneWarnings = new List<string>();
            public JObj frStart; public UxEntity frEnt;
            public string sceneMd5, indexMd5;
            // nationals (DESIGN 24): the level is a national; entities moved by src_shift; the other line's markers (Crawley A);
            // the --dress records of the dressing entities (DressEntity.dress) by entity
            public bool nat; public int shifted;
            public UxFmxBounds.Region bounds;      // a freestyle world's reset region (UxFmxBounds: Untamed's freestyle crowd map, UNTAMED_FMX_OUTDOOR.md section 8)
            public (string own, string other)? otherLine; public HashSet<long> otherIds = new HashSet<long>();
            public readonly Dictionary<UxEntity, JObj> dressOf = new Dictionary<UxEntity, JObj>();
            // an event course (UxEvent): the ids ChampionshipNational holds (the national race kit rule), the synthesised race poses and their record
            public HashSet<long> evNational; public JObj evPoses, evRec; public string evExhibition;
            // an authored oval (UxAuthored): the record of its synthesised race line (level.json event.oval), null for every other level
            public JObj ovRec;
            // an authored track: the Untamed entities dropped because they stand on its race surface (UxAuthored.Geo.dropOn), null elsewhere
            public Dictionary<long, string> ovDrop;
            readonly Dictionary<string, bool> _lods = new Dictionary<string, bool>(StringComparer.Ordinal);

            /// The nationals' LOD test of a model (ModelAsset name as written): a static model whose LOD table is not the single
            /// (ngroups, 0, 0). An unreadable or missing model is false.
            public bool HasLods(object mname)
            {
                string key = PyStr(mname);
                lock (_lods)
                {
                    if (_lods.TryGetValue(key, out bool v)) return v;
                    var a = ix.Get(mname, "model");
                    try
                    {
                        var m = a != null ? UxMesh.ReadModel(a.kept) : null;
                        v = m != null && !m.skinned && (m.lods.Length != 1 || m.lods[0][0] != (uint)m.ngroups || m.lods[0][1] != 0 || m.lods[0][2] != 0);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException)) { v = false; }
                    _lods[key] = v;
                    return v;
                }
            }
            public Index ix; public object[] facts;       // per asset index: JObj, or the reason it does not parse
            public double? floorY; bool _floorDone;
            readonly ConcurrentDictionary<int, double[]> _positions = new ConcurrentDictionary<int, double[]>();
            readonly ConcurrentDictionary<int, Placed> _placed = new ConcurrentDictionary<int, Placed>();
            public readonly Cleaner cleaner = new Cleaner();

            /// facts_many: the header facts of the jobs not read yet, in parallel (the result does not depend on the thread count).
            public void FactsMany(List<IxAsset> jobs)
            {
                var todo = new List<IxAsset>(); var seen = new HashSet<int>();
                foreach (var a in jobs) if (facts[a.index] == null && seen.Add(a.index)) todo.Add(a);
                if (todo.Count == 0) return;
                if (todo.Count == 1) { facts[todo[0].index] = FileFacts(ix, todo[0]); return; }
                Parallel.For(0, todo.Count, po, i => { facts[todo[i].index] = FileFacts(ix, todo[i]); });
            }

            /// The vertex positions of a surface as float64 (n, 3): the groups' positions concatenated.
            public double[] Positions(IxAsset a) => _positions.GetOrAdd(a.index, _ =>
            {
                var gs = UxMesh.ReadSurface(a.kept);
                int n = 0; foreach (var g in gs) if (g.pos != null && g.pos.Length > 0) n += g.pos.Length;
                var p = new double[n]; int at = 0;
                foreach (var g in gs) if (g.pos != null && g.pos.Length > 0) { for (int i = 0; i < g.pos.Length; i++) p[at + i] = g.pos[i]; at += g.pos.Length; }
                return p;
            });

            /// sky_dome_facts and placed_top_y of a merged entity's surface. The elevation percentile only decides anything beyond the
            /// sky radius, so it is computed there (and always when `always`: the numerics test).
            public Placed PlacedOf(int mergedIndex, IxAsset surface, bool always = false, bool libraryAtan2 = false)
            {
                if (!always && _placed.TryGetValue(mergedIndex, out var have)) return have;
                var e = merged[mergedIndex].entity;
                double[] m = e.Matrix;
                if (m == null) throw new UxException(disc.name + ": entity " + PyStr(e.id) + " " + PyStr(e.NameValue) + " has no 4 x 4 Matrix");
                double[] P = Positions(surface);
                var r = PlaceSurface(P, m, always, libraryAtan2);
                if (!always && r.rad > SKY_MIN_RADIUS_FT) r = PlaceSurface(P, m, true);
                if (!always) _placed[mergedIndex] = r;
                return r;
            }

            /// terrain_top(x, z): the highest trncol triangle over the point (x, z in the Untamed frame), y in the Untamed frame, or null
            /// (an event course's synthesised race poses: the tdf's start line carries no usable height).
            public double? TerrainTop(double x, double z)
            {
                foreach (var me in merged)
                {
                    var e = me.entity;
                    if (e.type != "TerrainRSData") continue;
                    var a = e.props.Get("TerrainCollisionAsset") is JObj tc ? ix.Get(tc.Get("asset"), "trncol") : null;
                    if (a == null) continue;
                    var c = UxTerrain.ReadTrncol(a.kept);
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
                return null;
            }

            /// terrain_floor: the lowest trncol vertex y (Untamed frame) of the level's TerrainRSData, or null.
            public double? TerrainFloor()
            {
                if (_floorDone) return floorY;
                _floorDone = true; floorY = null;
                foreach (var me in merged)
                {
                    var e = me.entity;
                    if (e.type != "TerrainRSData") continue;
                    var a = e.props.Get("TerrainCollisionAsset") is JObj tc ? ix.Get(tc.Get("asset"), "trncol") : null;
                    if (a == null) continue;
                    var c = UxTerrain.ReadTrncol(a.kept);
                    if (c.nverts == 0) return floorY;
                    double min = double.PositiveInfinity; bool nan = false;
                    for (int i = 0; i < c.nverts; i++) { double y = c.verts[3 * i + 1]; if (double.IsNaN(y)) nan = true; else if (y < min) min = y; }
                    floorY = nan ? UxNp.NaN : min;
                    return floorY;
                }
                return floorY;
            }
        }

        /// The scene part of build_level that does not depend on the kind: the sub-scenes, the merge, the free-ride start pose.
        static Run OpenScene(UxDiscLevel disc, UxLevelOptions opt, CancellationToken cancel)
        {
            var lv = disc.lv;
            var run = new Run { disc = disc, lv = lv, opt = opt, cancel = cancel };
            run.po = new ParallelOptions { MaxDegreeOfParallelism = opt.threads > 0 ? opt.threads : Math.Max(1, Environment.ProcessorCount), CancellationToken = cancel };
            byte[] scene = disc.ReadFile("scene", cancel);
            run.sceneMd5 = UxBin.Md5(scene);
            run.subs = UxXScene.Load(scene);
            run.nat = UxCommon.IsWorld(lv);                          // a freestyle world uses the national world rules
            run.shifted = UxCommon.ShiftScene(run.subs, lv);         // DESIGN 24: the national crop recentred on the Reflex origin (0 = stadium)
            run.byShort = new List<KeyValuePair<string, UxXSubScene>>();
            foreach (var s in run.subs)
            {
                string sh = s.Short(lv.disc);
                int at = run.byShort.FindIndex(kv => kv.Key == sh);
                if (at >= 0) run.byShort[at] = new KeyValuePair<string, UxXSubScene>(sh, s); else run.byShort.Add(new KeyValuePair<string, UxXSubScene>(sh, s));
            }
            run.champ = UxCommon.ChampionshipSubscene(lv);          // a second race line names its own (ChampionshipNational1)
            if (UxCommon.IsFrWorld(lv) && run.byShort.FindIndex(kv => kv.Key == run.champ) < 0)
                foreach (string more in UxCommon.FR_WORLD_SUBSCENES)  // a free ride world on a disc level without a freestyle area: the first of the others it has
                    if (run.byShort.FindIndex(kv => kv.Key == more) >= 0) { run.champ = more; break; }
            foreach (string need in new[] { "Base", run.champ })
                if (run.byShort.FindIndex(kv => kv.Key == need) < 0)
                {
                    var have = new List<object>(); foreach (var kv in run.byShort) have.Add(kv.Key);
                    throw new UxException(lv.disc + ": sub-scene " + lv.disc + need + " not found (have " + PyRepr(have) + ")");
                }
            run.baseSub = run.byShort.Find(kv => kv.Key == "Base").Value;
            run.chSub = run.byShort.Find(kv => kv.Key == run.champ).Value;

            // (a) merge: Base first, first occurrence wins
            var mergeSubs = new List<UxXSubScene> { run.baseSub, run.chSub };
            if (UxCommon.IsFrWorld(lv))      // a free ride world: the freestyle compound, the national course and Untamed free ride together
                foreach (string more in UxCommon.FR_WORLD_SUBSCENES)
                {
                    int at = run.byShort.FindIndex(kv => kv.Key == more);
                    if (at >= 0 && !mergeSubs.Contains(run.byShort[at].Value)) mergeSubs.Add(run.byShort[at].Value);
                }
            foreach (var kv in UxFrDress.Present(lv, run.byShort))      // (UxFrDress, plan-option3 part F: the supermoto dressing; free ride worlds only)
                if (!mergeSubs.Contains(kv.Value)) mergeSubs.Add(kv.Value);
            if (UxEvent.Enabled(lv))
            {   // an event course (UxEvent): + Exhibition<E> (Sutherlin's opencross barriers live only there); the national race kit by id; the
                // race poses on Untamed's own start line G8
                run.evExhibition = UxCommon.EventCourse(lv).exhibition;
                int ex = run.byShort.FindIndex(kv => kv.Key == run.evExhibition);
                if (ex >= 0 && !mergeSubs.Contains(run.byShort[ex].Value)) mergeSubs.Add(run.byShort[ex].Value);
                else if (ex < 0) run.sceneWarnings.Add("event course: no sub-scene " + lv.disc + run.evExhibition + " (Championship only)");
                run.evNational = new HashSet<long>();
                int na = run.byShort.FindIndex(kv => kv.Key == UxEvent.NATIONAL_SUBSCENE);
                if (na >= 0) foreach (var e in run.byShort[na].Value.Entities()) run.evNational.Add(IdOf(e, lv));
                run.evPoses = UxEvent.RacePoses(UxNational.ShiftTdf(disc.ReadTdf(cancel), lv), lv, out run.evRec);
            }
            run.merged = UxXScene.MergedEntities(mergeSubs, lv.disc);
            if (UxAuthored.Is(lv))
            {   // an authored oval (UxAuthored): its record; Untamed's finish arch moved onto the synthesised finish line (the scene is shifted already)
                var og = UxAuthored.Get(disc, cancel);
                run.ovRec = og.rec; run.ovDrop = og.dropOn;
                if (og.archMatrix != null)
                {
                    long aid = UxAuthored.Find(lv).archId; bool moved = false;
                    var (odx, odz) = UxCommon.SrcShift(lv);
                    foreach (var me in run.merged)
                        if (me.entity.Id == aid)
                        {
                            var nm = new List<object>(16); for (int i = 0; i < 16; i++) nm.Add(og.archMatrix[i] + (i == 12 ? odx : i == 14 ? odz : 0.0));
                            me.entity.props.Set("Matrix", nm); moved = true; break;
                        }
                    if (!moved) throw new UxException(lv.shortName + ": the finish arch " + aid + " is not in the merged sub-scenes");
                }
                foreach (var (nid, ndx, ndz) in og.nudges)
                    foreach (var me in run.merged)
                        if (me.entity.Id == nid && me.entity.props.Get("Matrix") is List<object> mm && mm.Count == 16)
                        {   // a kept prop standing on the pavement, moved off it (UxAuthored.Row.propOffEdgeFt; a delta, so the frame does not matter)
                            var nm = new List<object>(mm); nm[12] = UxJson.Num(mm[12]) + ndx; nm[14] = UxJson.Num(mm[14]) + ndz;
                            me.entity.props.Set("Matrix", nm); break;
                        }
                var extras = UxAuthored.ExtraEntities(lv);
                if (extras.Length > 0)
                {   // an authored track's extra entities (UxAuthored.Row.extraEntities): taken from whichever sub-scene holds them (a finish marking of
                    // another event), placed (Untamed x, z; y = the ground there + the height they stood over their own ground; yaw), merged
                    var (xdx, xdz) = UxCommon.SrcShift(lv); var xrec = new List<object>();
                    foreach (var xe in extras)
                    {
                        long xid = (long)xe[0]; UxEntity found = null; string fsub = null;
                        foreach (var kv in run.byShort) { foreach (var e in kv.Value.Entities()) if (e.id is long l && l == xid) { found = e; fsub = kv.Key; break; } if (found != null) break; }
                        if (found == null) throw new UxException(lv.shortName + ": the extra entity " + xid + " is in no sub-scene");
                        bool already = false; foreach (var me in run.merged) if (me.entity.Id == xid) { already = true; break; }
                        if (!(found.props.Get("Matrix") is List<object> fm) || fm.Count != 16) throw new UxException(lv.shortName + ": the extra entity " + xid + " has no matrix");
                        double ox = UxJson.Num(fm[12]) - xdx, oy = UxJson.Num(fm[13]), oz = UxJson.Num(fm[14]) - xdz;
                        double nx_ = double.IsNaN(xe[1]) ? ox : xe[1], nz_ = double.IsNaN(xe[2]) ? oz : xe[2];
                        double? g0 = og.GroundTop(ox, oz), g1 = og.GroundTop(nx_, nz_);
                        if (g0 == null || g1 == null) throw new UxException(lv.shortName + ": no terrain under the extra entity " + xid);
                        var nm = new List<object>(fm);
                        if (!double.IsNaN(xe[3]))
                        {   // rows: x axis (cos, 0, -sin), y up, z axis (sin, 0, cos): yaw about +y
                            double c = Math.Cos(xe[3] * Math.PI / 180), sn = Math.Sin(xe[3] * Math.PI / 180);
                            double[] r = { c, 0, -sn, 0, 0, 1, 0, 0, sn, 0, c, 0 };
                            for (int i = 0; i < 12; i++) nm[i] = r[i];
                        }
                        nm[12] = nx_ + xdx; nm[13] = oy - g0.Value + g1.Value; nm[14] = nz_ + xdz;
                        found.props.Set("Matrix", nm);
                        if (!already) { run.merged.Add((found.id, fsub, found)); run.present[xid] = new List<object> { fsub }; }
                        xrec.Add(new JObj().Set("id", xid).Set("name", found.Name).Set("type", found.type).Set("from_subscene", fsub)
                            .Set("untamed", new List<object> { Math.Round(nx_, 1), Math.Round(oy - g0.Value + g1.Value, 1), Math.Round(nz_, 1) }).Set("over_ground_ft", Math.Round(oy - g0.Value, 2)));
                    }
                    run.ovRec.Set("extra_entities", xrec);
                }
            }
            foreach (var s in mergeSubs)
            {
                var count = new Dictionary<long, int>(); var order = new List<long>();
                foreach (var e in s.Entities()) { long id = IdOf(e, lv); if (count.TryGetValue(id, out int c)) count[id] = c + 1; else { count[id] = 1; order.Add(id); } }
                var dupl = new List<object>(); foreach (long id in order) if (count[id] > 1) dupl.Add(id);
                if (dupl.Count > 0) run.sceneWarnings.Add(s.name + ": " + dupl.Count + " entity ids repeat inside the sub-scene: " + PyRepr(dupl.GetRange(0, Math.Min(10, dupl.Count))));
                string sh = s.Short(lv.disc);
                foreach (var e in s.Entities())
                {
                    long id = IdOf(e, lv);
                    if (!run.present.TryGetValue(id, out var l)) { l = new List<object>(); run.present[id] = l; }
                    if (!l.Contains(sh)) l.Add(sh);
                }
            }
            // first-wins conflicts (same id, different props)
            var baseById = new Dictionary<long, UxEntity>();
            foreach (var e in run.baseSub.Entities()) baseById[IdOf(e, lv)] = e;
            var conflicts = new List<object>();
            foreach (var e in run.chSub.Entities())
                if (baseById.TryGetValue(IdOf(e, lv), out var b) && (b.type != e.type || !SameProps(b.props, e.props))) conflicts.Add(IdOf(e, lv));
            if (conflicts.Count > 0)
                run.sceneWarnings.Add(conflicts.Count + " ids differ between Base and " + run.champ + " (Base copy kept): " + PyRepr(conflicts.GetRange(0, Math.Min(20, conflicts.Count))));

            // the other line's markers (Crawley A, UxCommon.OtherLineExhibition; no row = nothing changes): in the Championship sub-scene
            // and the other line's Exhibition sub-scene, not in this line's Exhibition sub-scene nor in Base
            run.otherLine = UxCommon.OtherLineExhibition(lv);
            if (run.otherLine != null)
            {
                var (own, oth) = run.otherLine.Value;
                foreach (string need in new[] { own, oth })
                    if (run.byShort.FindIndex(kv => kv.Key == need) < 0) throw new UxException(lv.disc + ": sub-scene " + lv.disc + need + " not found (other-line rule)");
                var ownEx = new HashSet<long>(); foreach (var e in run.byShort.Find(kv => kv.Key == own).Value.Entities()) ownEx.Add(IdOf(e, lv));
                var baseIds = new HashSet<long>(); foreach (var e in run.baseSub.Entities()) baseIds.Add(IdOf(e, lv));
                var chIds = new HashSet<long>(); foreach (var e in run.chSub.Entities()) chIds.Add(IdOf(e, lv));
                foreach (var e in run.byShort.Find(kv => kv.Key == oth).Value.Entities())
                {
                    long id = IdOf(e, lv);
                    if (chIds.Contains(id) && !ownEx.Contains(id) && !baseIds.Contains(id)) run.otherIds.Add(id);
                }
            }

            // free-ride start pose: the race merge, then FreeRide, then the other sub-scenes
            var search = new List<(string sh, UxXSubScene sub, bool inMerge)> { ("Base", run.baseSub, true), (run.champ, run.chSub, true) };
            foreach (var kv in run.byShort) if (kv.Key == "FreeRide") search.Add(("FreeRide", kv.Value, false));
            foreach (var kv in run.byShort) if (kv.Key != "Base" && kv.Key != run.champ && kv.Key != "FreeRide") search.Add((kv.Key, kv.Value, false));
            if (run.nat)
            {   // only starts inside the crop (64 ft from the HF edge) and not over a tunnel (the HF is the tunnel floor there), then the
                // snake/tag starts, then the DropGate pose 40 ft back
                double hh = UxCommon.HfExtent(lv) / 2.0 - NAT_FR_EDGE_FT;
                var tb = UxCommon.LowLayerBoxes(lv);
                bool Inside(double[] p)
                {
                    if (!(Math.Abs(p[0]) <= hh && Math.Abs(p[2]) <= hh)) return false;
                    foreach (var b in tb) if (b.x0 <= p[0] && p[0] <= b.x1 && b.z0 <= p[2] && p[2] <= b.z1) return false;
                    return true;
                }
                // a freestyle world's pose is pinned (UxCommon.FmxWorldStart: an Untamed freestyle start by Index)
                if (UxCommon.IsFmxWorld(lv)) FindPinnedStart(search, lv, out run.frStart, out run.frEnt);
                if (run.ovRec != null && run.evPoses != null) run.frStart = EventFreerideStart(run.evPoses, run.champ);      // an authored oval: free ride from its own gate (the world's starts are off the oval)
                if (run.frStart == null) FindFreerideStart(search, lv, out run.frStart, out run.frEnt, Inside, "StartEntitySnakeTagRSData");
                if (run.frStart == null && run.evPoses != null) run.frStart = EventFreerideStart(run.evPoses, run.champ);      // an event course: its own gate, not the national's
                if (run.frStart == null) run.frStart = GateFreerideStart(run.chSub, run.champ, lv);
            }
            else FindFreerideStart(search, lv, out run.frStart, out run.frEnt);
            if (run.frStart != null)
            {
                var synth = new JObj().Set("count", 12L).Set("spacing_ft", 3.0).Set("along", "-x_axis").Set("height", "HF + 1 ft").Set("index_from", 1L)
                    .Set("note", "DESIGN 5.8: 12 StartEntityFreeRideRSData in <L>FreeRide, same yaw");
                if (run.frStart.Get("pinned") is JObj pinned) synth.Set("layout_first", pinned.Get("layout") as string ?? "-x");     // the pinned pose's layout first
                run.frStart.Set("synth", synth);
            }
            // a free ride world has no freestyle reset region: its boundary is the world's own (UNTAMED_FREERIDE.md; the -cb band, to come)
            if (UxCommon.IsFmxWorld(lv) && !UxCommon.IsFrWorld(lv)) run.bounds = FmxBounds(run, cancel);
            return run;
        }

        /// A freestyle world's reset region (UxFmxBounds, UNTAMED_FMX_OUTDOOR.md section 8): the triangles of the crowd map of the
        /// ChampionshipFreestyle sub-scene's OnFieldCrowdMapRSData labelled "Freestyle" (Untamed's RuleInFreestyleCrowd region), moved by the
        /// crop's src_shift. Recorded with the banner fence line's distance to it (the fences of UxFmxBounds.IsFence within 300 ft). The
        /// pinned free-ride start must lie outside it.
        static UxFmxBounds.Region FmxBounds(Run run, CancellationToken cancel)
        {
            var lv = run.lv;
            UxEntity map = null;
            foreach (var e in run.chSub.Entities())
                if (e.type == "OnFieldCrowdMapRSData" && string.Equals(e.props.Get("CrowdMapLabel") as string, "Freestyle", StringComparison.OrdinalIgnoreCase)   // the engine: stricmp (007677e0)
                    && e.props.Get("CrowdMapAsset") is JObj) { map = e; break; }
            if (map == null) throw new UxException(lv.shortName + ": no OnFieldCrowdMapRSData labelled Freestyle in " + run.chSub.name + " (Untamed's freestyle reset region)");
            string asset = ((JObj)map.props.Get("CrowdMapAsset")).Get("asset") as string;
            var tris = UxFmxBounds.CrowdTriangles(run.disc.Read(asset, "bxml", cancel));
            if (tris.Count == 0) throw new UxException(lv.shortName + ": the crowd map " + asset + " has no triangles");
            var (dx, dz) = UxCommon.SrcShift(lv);
            var r = UxFmxBounds.Of(UxCommon.LevelKey(lv), asset, tris, dx, dz);
            // the banner fence line (the shifted scene): its distance to the region, for the fences within 300 ft of it
            var d = new List<double>(); var seen = new HashSet<long>(); long inside = 0;
            foreach (var e in run.chSub.Entities())
            {
                if (!UxFmxBounds.IsFence(e.NameValue as string) || e.Matrix == null || !seen.Add(IdOf(e, lv))) continue;
                double v = r.Distance(e.Matrix[12], e.Matrix[14]);
                if (v > 300) continue;
                d.Add(v); if (v == 0) inside++;
            }
            d.Sort();
            r.rec.Set("fence", new JObj().Set("names", "WhiteBannerFence*, BarricadeBannerMX*, TO_Sign* within 300 ft").Set("count", (long)d.Count).Set("inside", inside)
                .Set("min_ft", d.Count > 0 ? UxNp.PyRound(d[0], 1) : (object)null).Set("median_ft", d.Count > 0 ? UxNp.PyRound(d[d.Count / 2], 1) : (object)null)
                .Set("max_ft", d.Count > 0 ? UxNp.PyRound(d[d.Count - 1], 1) : (object)null));
            if (run.frEnt?.Matrix != null)
            {
                double sd = r.Distance(run.frEnt.Matrix[12], run.frEnt.Matrix[14]);
                if (sd == 0) throw new UxException(lv.shortName + ": the free-ride start lies inside the freestyle reset region");
                r.rec.Set("start_distance_ft", UxNp.PyRound(sd, 1));
            }
            r.rec.Set("perimeter", FmxPerimeter(run, r, d.Count > 0 ? d[d.Count / 2] : UxFmxPerimeter.FENCE_MIN_FT, cancel));
            return r;
        }

        static readonly System.Text.RegularExpressions.Regex FMXW_RAMP_RX = new System.Text.RegularExpressions.Regex(@"^(FS_|Freestyle|.*Fun[Bb]ox|.*Kicker|.*Ramp|.*_FMX)");

        /// The closed perimeter (UxFmxPerimeter, UNTAMED_FMX_OUTDOOR.md section 8): the freestyle content (the -fmx.tdf07 node points, the
        /// freestyle starts, the ramp entities by name or model, the freestyle-only venue entities with collision), the fence posts of the
        /// sub-scene, the terrain collision for the cliffs; fence offset: the median fence-to-crowd distance, clamped.
        static JObj FmxPerimeter(Run run, UxFmxBounds.Region r, double fenceMedian, CancellationToken cancel)
        {
            var lv = run.lv; double half = UxCommon.HfExtent(lv) / 2.0;
            var content = new List<double[]>(); var gate = new List<double[]>();
            bool In(double x, double z) => Math.Abs(x) <= half && Math.Abs(z) <= half;
            var sp = UxTdf07.Split(UxNational.ShiftTdf(run.disc.ReadTdf(cancel), lv));
            UxTdf07.Structure(sp.items, out _, out var secs);
            foreach (var sec in secs)
                foreach (var n in sec.nodes)
                    foreach (var it in n)
                        if (it.id == 21 || it.id == 22 || it.id == 23) { var v = UxTdf07.Vec3(it.raw); if (In(v[0], v[2])) { content.Add(new[] { v[0], v[2] }); if (it.id == 21) gate.Add(new[] { v[0], v[2] }); } }
            var inOther = new HashSet<long>(); var inFs = new Dictionary<long, UxEntity>();
            var fences = new List<(string, double, double)>(); var fenceSeen = new HashSet<long>();
            foreach (var sub in run.subs)
            {
                string sh = sub.Short(lv.disc); bool fs = sh.Contains("Freestyle");
                foreach (var e in sub.Entities())
                {
                    long id = IdOf(e, lv); var m = e.Matrix;
                    if (!fs) inOther.Add(id);
                    else if ((e.type == "CollisionRSData" || e.type == "PhysicsRSData") && m != null && !inFs.ContainsKey(id)) inFs[id] = e;
                    if (m == null || !In(m[12], m[14])) continue;
                    if (e.type == "StartEntityFreestyleRSData") { content.Add(new[] { m[12], m[14] }); gate.Add(new[] { m[12], m[14] }); }
                    if ((sh == "Base" || sh == run.champ) && (e.type == "CollisionRSData" || e.type == "ModelRSData" || e.type == "PhysicsRSData"))
                    {
                        string model = (e.props.Get("ModelAsset") as JObj)?.Get("asset") as string;
                        if (FMXW_RAMP_RX.IsMatch(e.NameValue as string ?? "") || model != null && FMXW_RAMP_RX.IsMatch(model)) { content.Add(new[] { m[12], m[14] }); gate.Add(new[] { m[12], m[14] }); }
                        string fam = UxFmxPerimeter.FenceFamily(e.NameValue as string);
                        if (fam != null && sh == run.champ && fenceSeen.Add(id)) fences.Add((fam, m[12], m[14]));
                    }
                }
            }
            var ids = new List<long>(inFs.Keys); ids.Sort();
            foreach (long id in ids) { var m = inFs[id].Matrix; if (!inOther.Contains(id) && In(m[12], m[14])) content.Add(new[] { m[12], m[14] }); }
            double[] start = run.frEnt?.Matrix != null ? new[] { run.frEnt.Matrix[12], run.frEnt.Matrix[14] } : null;
            if (start != null) { content.Add(start); gate.Add(start); }
            // the terrain collision, moved and cropped as the terrain stage does
            UxEntity terr = null; foreach (var e in run.baseSub.Entities()) if (e.type == "TerrainRSData") { terr = e; break; }
            string tc = (terr?.props.Get("TerrainCollisionAsset") as JObj)?.Get("asset") as string ?? throw new UxException(lv.shortName + ": no TerrainCollisionAsset");
            var C = UxTerrain.ReadTrncol(run.disc.Read(tc, "trncol", cancel));
            UxNational.ShiftCropTerrain(null, C, lv);
            double off = Math.Max(UxFmxPerimeter.FENCE_MIN_FT, Math.Min(UxFmxPerimeter.FENCE_MAX_FT, fenceMedian));
            var rec = UxFmxPerimeter.Build(r, C, half, content, gate, fences, off, start);
            if (!(UxJson.Get(rec, "gate", "closed") is bool cl && cl)) throw new UxException(lv.shortName + ": the freestyle perimeter is not closed");
            if (UxJson.Int(UxJson.Get(rec, "gate", "content_in_reset")) != 0) throw new UxException(lv.shortName + ": freestyle content lies inside the reset region");
            return rec;
        }

        /// find_pinned_start: a freestyle world's free-ride pose = the entity of the pinned type with the pinned Index (UxCommon.FmxWorldStart),
        /// lowest id, in the first sub-scene of the search order that has one; its pose_record + 'pinned'. Nothing when the level has no pin.
        static void FindPinnedStart(List<(string sh, UxXSubScene sub, bool inMerge)> order, UxLevelRow lv, out JObj record, out UxEntity entity)
        {
            record = null; entity = null;
            string key = UxCommon.LevelKey(lv);
            int at = Array.FindIndex(UxCommon.FmxWorldStart, p => p.key == key);
            if (at < 0) return;
            var pin = UxCommon.FmxWorldStart[at];
            foreach (var (sh, sub, inMerge) in order)
            {
                UxEntity best = null; long bestId = 0;
                foreach (var e in sub.Entities())
                {
                    if (e.type != pin.type || e.Matrix == null || !(e.props.Get("Index") is long ix && ix == pin.index)) continue;
                    long id = IdOf(e, lv);
                    if (best == null || id < bestId) { best = e; bestId = id; }
                }
                if (best == null) continue;
                record = PoseRecord(best, sh, inMerge);
                record.Set("pinned", new JObj().Set("type", pin.type).Set("index", pin.index).Set("layout", pin.layout));
                entity = best;
                return;
            }
        }

        static long IdOf(UxEntity e, UxLevelRow lv)
        {
            if (e.id is long l) return l;
            throw new UxException(lv.disc + ": an entity (" + e.type + ") without an entityId");
        }

        /// find_freeride_start: the line first, then a free-ride start (lowest Index, then lowest id); pose_record of it.
        static void FindFreerideStart(List<(string sh, UxXSubScene sub, bool inMerge)> order, UxLevelRow lv, out JObj record, out UxEntity entity,
            Func<double[], bool> inside = null, params string[] fallbackTypes)
        {
            var types = new List<string> { "StartEntityFreeRideLineRSData", "StartEntityFreeRideRSData" }; types.AddRange(fallbackTypes);
            foreach (string typ in types)
                foreach (var (sh, sub, inMerge) in order)
                {
                    UxEntity best = null; long bestIndex = 0, bestId = 0;
                    foreach (var e in sub.Entities())
                    {
                        if (e.type != typ || e.Matrix == null || inside != null && !inside(e.Position)) continue;
                        long idx = e.props.Get("Index") is long li ? li : 1L << 30, id = IdOf(e, lv);
                        if (best == null || idx < bestIndex || idx == bestIndex && id < bestId) { best = e; bestIndex = idx; bestId = id; }
                    }
                    if (best == null) continue;
                    record = PoseRecord(best, sh, inMerge); entity = best;
                    return;
                }
            record = null; entity = null;
        }

        /// pose_record(e, sub_short, in_merge).
        static JObj PoseRecord(UxEntity e, string sh, bool inMerge)
        {
            double[] m = e.Matrix;
            var rec = new JObj().Set("type", e.type).Set("id", e.id).Set("name", e.NameValue).Set("subscene", sh).Set("in_race_merge", inMerge)
                .Set("index", e.props.Get("Index")).Set("matrix", m);
            if (m != null)
                rec.Set("position", new[] { m[12], m[13], m[14] }).Set("x_axis", new[] { m[0], m[1], m[2] }).Set("y_axis", new[] { m[4], m[5], m[6] })
                    .Set("z_axis", new[] { m[8], m[9], m[10] }).Set("yaw_deg", Atan2(m[8], m[10]) * RAD2DEG);
            return rec;
        }

        /// gate_freeride_start(champ_sub, champ_short): nationals, last resort (no free-ride or snake/tag start inside the crop): the
        /// championship DropGate's pose (lowest id) moved NAT_FR_GATE_BEHIND_FT back along its horizontal forward (z) axis, same yaw; or null.
        static JObj GateFreerideStart(UxXSubScene champSub, string champShort, UxLevelRow lv, double behind = NAT_FR_GATE_BEHIND_FT)
        {
            UxEntity best = null;
            foreach (var e in champSub.Entities())
                if (e.type == "DropGateRSData" && e.Matrix != null && (best == null || IdOf(e, lv) < IdOf(best, lv))) best = e;
            if (best == null) return null;
            double[] m = best.Matrix;
            double fx = m[8], fz = m[10];
            double n = UxRaceNum.PyHypot(fx, fz);            // math.hypot
            if (n < 1e-6) return null;
            m[12] -= fx / n * behind;
            m[14] -= fz / n * behind;
            var rec = PoseRecord(best, champShort, true);
            rec.Set("matrix", m).Set("position", new[] { m[12], m[13], m[14] }).Set("note", "DropGate pose moved " + Fixed(behind, 0) + " ft back (no start inside the crop)");
            return rec;
        }

        /// An event course's last resort free-ride start (no free-ride or snake/tag start inside the crop): its synthesised drop gate pose
        /// (UxEvent.RacePoses, on Untamed's G8) moved NAT_FR_GATE_BEHIND_FT back along the travel direction.
        static JObj EventFreerideStart(JObj poses, string champShort, double behind = NAT_FR_GATE_BEHIND_FT)
        {
            var src = UxJson.Arr(((JObj)poses.Get("DropGate")).Get("matrix"));
            var m = new double[16]; for (int i = 0; i < 16; i++) m[i] = UxJson.Num(src[i]);
            m[12] -= m[8] * behind; m[14] -= m[10] * behind;
            return new JObj().Set("type", "DropGateRSData").Set("id", -1L).Set("name", "DropGate").Set("subscene", champShort).Set("in_race_merge", true).Set("index", null)
                .Set("matrix", m).Set("position", new[] { m[12], m[13], m[14] }).Set("x_axis", new[] { m[0], m[1], m[2] }).Set("y_axis", new[] { m[4], m[5], m[6] })
                .Set("z_axis", new[] { m[8], m[9], m[10] }).Set("yaw_deg", Atan2(m[8], m[10]) * RAD2DEG)
                .Set("note", "event course: the synthesised drop gate (Untamed's start line G8) moved " + Fixed(behind, 0) + " ft back (no start inside the crop)");
        }

        /// One pass over every asset of the level: size and md5 (the rows of extract/<Level>/index.json), and the bytes the header facts
        /// need. The package is read front to back by the calling thread (one sequential pass: a disc image or a hard disk does not
        /// seek), the resources are decoded and hashed by the workers.
        static void ReadAssets(Run run, Action<float, string> progress)
        {
            var disc = run.disc; int n = disc.assets.Count;
            var rows = new IxAsset[n];
            var order = new int[n]; for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (p, q) => { int c = disc.assets[p].AbsOffset.CompareTo(disc.assets[q].AbsOffset); return c != 0 ? c : p.CompareTo(q); });
            long total = 0; foreach (var a in disc.assets) total += a.size;
            long done = 0; int reported = -1; object gate = new object();
            int workers = Math.Max(1, run.po.MaxDegreeOfParallelism);
            Exception failure = null;
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(run.cancel))
            using (var queue = new BlockingCollection<KeyValuePair<int, byte[]>>(Math.Max(8, 4 * workers)))
            {
                var tasks = new Task[workers];
                for (int w = 0; w < workers; w++)
                    tasks[w] = Task.Run(() =>
                    {
                        try
                        {
                            foreach (var item in queue.GetConsumingEnumerable(stop.Token))
                            {
                                var a = disc.assets[item.Key];
                                byte[] d = a.compressed ? UxLzx.Decode(item.Value, stop.Token) : item.Value;
                                var row = new IxAsset { index = item.Key, asset = a, name = a.name, type = a.type, package = a.package, file = a.file, size = d.Length, md5 = UxBin.Md5(d) };
                                switch (a.type)
                                {
                                    case "model": case "material": case "collis": case "surface": case "trncol": case "banner": row.kept = d; break;
                                    case "texture": row.kept = UxBin.PySlice(d, 0, TEXTURE_HEAD); break;
                                }
                                rows[item.Key] = row;
                                if (progress != null)
                                {
                                    long now = Interlocked.Add(ref done, a.size);
                                    int pct = total > 0 ? (int)(now * 100 / total) : 100;
                                    lock (gate) if (pct > reported) { reported = pct; progress(0.05f + 0.8f * pct / 100f, "reading the level's assets"); }
                                }
                            }
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex) { Interlocked.CompareExchange(ref failure, ex, null); stop.Cancel(); }
                    });
                try
                {
                    foreach (int i in order) queue.Add(new KeyValuePair<int, byte[]>(i, disc.Blob(disc.assets[i], stop.Token)), stop.Token);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Interlocked.CompareExchange(ref failure, ex, null); stop.Cancel(); }
                finally { queue.CompleteAdding(); }
                Task.WaitAll(tasks);
            }
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            run.cancel.ThrowIfCancellationRequested();
            run.ix = new Index();
            var list = new List<object>(n);
            foreach (var row in rows)
            {
                run.ix.Add(row);
                var a = row.asset;
                list.Add(new JObj().Set("name", a.name).Set("type", a.type).Set("package", a.package).Set("offset", a.AbsOffset).Set("stored_size", a.size)
                    .Set("compressed", a.compressed).Set("file", a.file.Replace('/', '\\')).Set("size", row.size).Set("md5", row.md5));
            }
            // index.json as uxpkg.extract writes it: json.dumps(indent=1) through a text-mode file
            string text = UxJson.Dumps(new JObj().Set("level", disc.name).Set("packages", disc.packages).Set("assets", list), 1);
            if (run.opt.extractIndexCrlf) text = text.Replace("\n", "\r\n");
            run.indexMd5 = UxBin.Md5(new UTF8Encoding(false).GetBytes(text));
            run.facts = new object[n];
        }

        // ------------------------------------------------------------------------------------------- --dress (DESIGN 24.54)
        /// banner_poles(path): (LeftPole model, RightPole model) of an Untamed .banner asset (BXML BannerAsset), or null; matrices: each
        /// pole's matrix in the banner's frame (the element's MatrixRSData value, D3D row vectors), null when a pole has none.
        static object[] BannerPoles(byte[] data, out double[][] matrices)
        {
            matrices = null;
            try
            {
                var t = new UxBxml(data).ToTree();
                UxElem lp = t.Find("LeftPole"), rp = t.Find("RightPole");
                if (lp == null || rp == null) return null;
                double[] Mat(UxElem e)
                {
                    if (e.vtype != 8 || !(e.value is byte[] b) || b.Length != 64) return null;
                    var m = new double[16];
                    for (int i = 0; i < 16; i++) { m[i] = UxBin.F32LE(b, 4 * i); if (double.IsNaN(m[i]) || double.IsInfinity(m[i])) return null; }
                    for (int r = 0; r < 3; r++) if (!(m[4 * r] * m[4 * r] + m[4 * r + 1] * m[4 * r + 1] + m[4 * r + 2] * m[4 * r + 2] > 1e-12)) return null;   // a degenerate axis
                    return m;
                }
                double[] ml = Mat(lp), mr = Mat(rp);
                if (ml != null && mr != null) matrices = new[] { ml, mr };
                return new[] { lp.Attr("modelAsset"), rp.Attr("modelAsset") };
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { return null; }
        }

        /// A banner pole's world matrix: the pole's matrix in the banner's frame with its axes cut to unit length (the asset's uniform
        /// scale, returned in scale, is not applied: see DRESS_KINDS) times the entity matrix (D3D row vectors: rows 0..2 the axes, row 3
        /// the translation).
        static double[] BannerPoleMatrix(double[] pole, double[] entity, out double scale)
        {
            var o = new double[16];
            scale = 0.0;
            for (int r = 0; r < 3; r++)
            {
                double len = Math.Sqrt(pole[4 * r] * pole[4 * r] + pole[4 * r + 1] * pole[4 * r + 1] + pole[4 * r + 2] * pole[4 * r + 2]);   // > 1e-6 (BannerPoles)
                scale += len / 3.0;
                for (int c = 0; c < 3; c++)
                    o[4 * r + c] = pole[4 * r] / len * entity[c] + pole[4 * r + 1] / len * entity[4 + c] + pole[4 * r + 2] / len * entity[8 + c];
            }
            for (int c = 0; c < 3; c++) o[12 + c] = pole[12] * entity[c] + pole[13] * entity[4 + c] + pole[14] * entity[8 + c] + entity[12 + c];
            o[15] = 1.0;
            return o;
        }

        /// dress_merged(merged, dress, find): the merged entities with the dressing entities replaced by static ModelRSData records (in
        /// place of the source entity, a banner's right pole right after its left). Sets run.merged, run.dressOf and the right poles'
        /// 'present'; the warnings go after the scene's.
        static void ApplyDress(Run run, string[] dress)
        {
            var bad = new SortedSet<string>(dress, StringComparer.Ordinal); foreach (string k in DRESS_KINDS) bad.Remove(k);
            if (bad.Count > 0) throw new UxException("dress kinds " + PyRepr(new List<object>(bad)) + " (have ('banners', 'fences'))");
            bool banners = Array.IndexOf(dress, "banners") >= 0, fences = Array.IndexOf(dress, "fences") >= 0;
            var ix = run.ix; var lv = run.lv;
            bool Find(object name, string typ) => ix.Get(name, typ) != null;
            JObj PropTypes() { var o = new JObj(); foreach (var pt in DRESS_PROP_TYPES) o.Set(pt[0], pt[1]); return o; }
            var outList = new List<(object id, string sub, UxEntity entity)>(run.merged.Count + 64);
            foreach (var me in run.merged)
            {
                var e = me.entity; var p = e.props; long eid = IdOf(e, lv);
                JObj Base() => new JObj().Set("Name", null).Set("Id", null).Set("Matrix", null).Set("EnableTick", p.Has("EnableTick") ? p.Get("EnableTick") : 1L)
                    .Set("ExportName", p.Has("ExportName") ? p.Get("ExportName") : 0L);
                double[] em = e.Matrix;
                if (banners && e.type == "BannerInstanceRSData" && em != null)
                {
                    var ba = p.Get("BannerAsset") as JObj ?? new JObj();
                    object basset = ba.Get("asset");
                    var bp = Truthy(basset) ? ix.Get(basset, "banner") : null;
                    double[][] pms = null;
                    object[] poles = bp != null ? BannerPoles(bp.kept, out pms) : null;
                    var ml = new List<object>();
                    object mlv = p.Get("MaterialList");
                    if (mlv is List<object> mll) ml.AddRange(mll); else if (mlv is JObj mlj) foreach (var kv in mlj.items) ml.Add(kv.Key);
                    if (poles == null || pms == null || ml.Count % 2 != 0 || !(Find(poles[0], "model") && Find(poles[0], "surface") && Find(poles[1], "model") && Find(poles[1], "surface")))
                    {
                        run.sceneWarnings.Add("dress: banner " + I(eid) + " " + PyStr(e.NameValue) + " (" + PyStr(basset) + "): poles " +
                            (poles == null ? "None" : "(" + PyRepr(poles[0]) + ", " + PyRepr(poles[1]) + ")") + (poles != null && pms == null ? " without matrices" : "") +
                            " / MaterialList " + ml.Count + " not usable, left dropped");
                        outList.Add(me);
                        continue;
                    }
                    int h = ml.Count / 2;
                    for (int k = 0; k < 2; k++)
                    {
                        object pole = poles[k]; string side = k == 0 ? "L" : "R";
                        var mls = ml.GetRange(k == 0 ? 0 : h, k == 0 ? h : ml.Count - h);
                        var m = BannerPoleMatrix(pms[k], em, out double scale);
                        long nid = eid + k * DRESS_ID_OFFSET;
                        var mlist = new List<object>(16); foreach (double v in m) mlist.Add(v);
                        var pr = Base();
                        pr.Set("Name", PyStr(e.NameValue) + "_" + side).Set("Id", nid).Set("Matrix", mlist);
                        pr.Set("ModelAsset", new JObj().Set("asset", pole).Set("type", "model")).Set("SurfaceAsset", new JObj().Set("asset", pole).Set("type", "surface"))
                            .Set("MaterialList", mls).Set("AlwaysVisible", 0L).Set("CastsShadow", 1L).Set("GroupNumber", 0L);
                        var de = new UxEntity(nid, "ModelRSData", pr, PropTypes());
                        run.dressOf[de] = new JObj().Set("kind", "banner").Set("src_type", e.type).Set("src_id", eid).Set("pole", side).Set("banner", basset)
                            .Set("offset_ft", new List<object> { pms[k][12], pms[k][13], pms[k][14] }).Set("asset_scale", Math.Round(scale, 5));
                        outList.Add((nid, me.sub, de));
                        if (nid != eid) run.present[nid] = new List<object>(run.present[eid]);
                    }
                    continue;
                }
                if (fences && (e.type == "BreakableFencePostRSData" || e.type == "BreakableFenceSupportRSData") && em != null && p.Get("ModelAsset") is JObj && p.Get("SurfaceAsset") is JObj)
                {
                    var mlist = new List<object>(16); foreach (double v in em) mlist.Add(v);
                    var pr = Base();
                    pr.Set("Name", e.NameValue).Set("Id", eid).Set("Matrix", mlist);
                    foreach (string k in new[] { "ModelAsset", "SurfaceAsset", "MaterialList" }) pr.Set(k, p.Get(k));
                    pr.Set("AlwaysVisible", p.Has("AlwaysVisible") ? p.Get("AlwaysVisible") : 0L).Set("CastsShadow", p.Has("CastsShadow") ? p.Get("CastsShadow") : 1L)
                        .Set("GroupNumber", p.Has("GroupNumber") ? p.Get("GroupNumber") : 0L);
                    var de = new UxEntity(eid, "ModelRSData", pr, PropTypes());
                    run.dressOf[de] = new JObj().Set("kind", "fence").Set("src_type", e.type).Set("src_id", eid);
                    outList.Add((eid, me.sub, de));
                    continue;
                }
                outList.Add(me);
            }
            run.merged = outList;
        }

        /// The national rules of build_level's classification (DESIGN 24), after the sky dome / underworld rules: models with LODs
        /// (dropped, rule '+lod', or their top LOD with --lod-models top), outside_crop for a dropped-class entity off the square, and the
        /// crop of the kept and demoted ones (rule '+outside' unless --keep-far-scenery names the model; crosses_hf_edge).
        static void NationalRules(Run run, Rec rec, int mergedIndex, object mnameObj)
        {
            var lv = run.lv; var e = rec.e; string opt = run.opt.lodModels;
            bool kept = rec.cls == "keep" || rec.cls == "demote";
            if (kept && run.opt.dropModels != null && mnameObj is string dropName && Array.IndexOf(run.opt.dropModels, dropName) >= 0)
            {   // M14 follow-up, --drop-model: a model the converter cannot draw as Untamed does (Split Oak's SO_sky_fog_fadeoff: a blended ring fading the
                // horizon into Untamed's own sky, drawn by a textureless sky program; converted it is an opaque white wall the fog turns grey-blue)
                rec.policy_cls = rec.cls;
                rec.cls = "drop"; rec.reflex = null;
                rec.rule = (rec.rule ?? "") + "+dropmodel";
                rec.reason = "model " + dropName + " left out (--drop-model)";
                return;
            }
            if (kept && Truthy(mnameObj) && (rec.model == null || !(rec.model.Get("static") is bool st) || st))
            {   // models with LODs (WP3 converts single-LOD models only; Sutherlin's localBillboard)
                bool lods = run.HasLods(mnameObj);
                if (lods && opt == "top")
                {
                    UxBin.Require(rec.model != null, lv.disc + ": entity " + I(rec.id) + ": model " + PyStr(mnameObj) + " has LODs but no model facts");
                    rec.model.Set("lod_top", true);
                    rec.reason = (!string.IsNullOrEmpty(rec.reason) ? rec.reason + "; " : "") + "model " + PyStr(mnameObj) + " has LODs: its top LOD is converted (--lod-models top, DESIGN 24.10)";
                }
                else if (lods)
                {
                    rec.policy_cls = rec.cls;
                    rec.cls = "drop"; rec.reflex = null;
                    rec.rule = (rec.rule ?? "") + "+lod";
                    rec.reason = "model " + PyStr(mnameObj) + " has LODs (not converted by WP3): left out (DESIGN 24)";
                }
            }
            double[] m = e.Matrix;
            if (rec.cls != "keep" && rec.cls != "demote" && m != null)
            {   // dropped-class entities a later module may still convert (MassiveAd)
                double hh = UxCommon.HfExtent(lv) / 2.0 - OUTSIDE_INSET_FT;
                if (Math.Abs(m[12]) > hh || Math.Abs(m[14]) > hh) rec.outside_crop = true;
            }
            if (rec.cls == "keep" || rec.cls == "demote")
            {
                double half = UxCommon.HfExtent(lv) / 2.0 - OUTSIDE_INSET_FT;
                var a = e.props.Get("SurfaceAsset") is JObj sa ? run.ix.Get(sa.Get("asset"), "surface") : null;
                double[] bb = null;
                if (a != null && m != null)
                {
                    var pf = run.PlacedOf(mergedIndex, a);
                    if (pf.hasXz) bb = new[] { pf.xmin, pf.xmax, pf.zmin, pf.zmax };
                }
                if (bb == null && m != null) bb = new[] { m[12], m[12], m[14], m[14] };
                bool farKept = false;
                if (run.opt.keepFar != null && rec.model != null && rec.model.Get("name") is string mn) farKept = Array.IndexOf(run.opt.keepFar, mn) >= 0;
                bool outside = bb != null && (bb[1] < -half || bb[0] > half || bb[3] < -half || bb[2] > half);
                // a free ride world is ridable past the heightfield square (the Untamed terrain mesh, UxBackdrop): only what lies off the world is outside
                if (outside && UxCommon.IsFrWorld(lv)) outside = UxCommon.OutsideFrWorld(lv, bb[0], bb[1], bb[2], bb[3]);
                if (farKept && outside)
                {
                    rec.crosses_hf_edge = Rounded1(bb);
                    rec.reason = (!string.IsNullOrEmpty(rec.reason) ? rec.reason + "; " : "") + "far scenery kept outside the national crop (--keep-far-scenery, DESIGN 24.18)";
                }
                else if (outside && UxCommon.IsFmxWorld(lv) && (rec.cls == "demote" || rec.reflex == "CollisionRSData" || rec.reflex == "ModelRSData")
                         && bb[0] >= -FMXW_SCENERY_HALF_FT && bb[1] <= FMXW_SCENERY_HALF_FT && bb[2] >= -FMXW_SCENERY_HALF_FT && bb[3] <= FMXW_SCENERY_HALF_FT)
                {   // a freestyle world's far scenery: drawn, never ridable (no collision outside the ridable square)
                    rec.far_scenery = true;
                    if (rec.cls == "keep") rec.reflex = "ModelRSData";
                    rec.collision = false;
                    rec.rule = (rec.rule ?? "") + "+farscenery";
                    rec.reason = (!string.IsNullOrEmpty(rec.reason) ? rec.reason + "; " : "") + "freestyle world scenery outside the ridable square: drawn without collision (placed x " +
                        Fixed(bb[0], 0) + ".." + Fixed(bb[1], 0) + ", z " + Fixed(bb[2], 0) + ".." + Fixed(bb[3], 0) + " ft, HF square +-" + Fixed(half, 0) + " ft)";
                }
                else if (!outside && bb != null && run.bounds != null && (rec.cls == "demote" || rec.reflex == "CollisionRSData" || rec.reflex == "ModelRSData")
                         && run.bounds.BoxUnreachable(bb[0], bb[1], bb[2], bb[3]))
                {   // a freestyle world's scenery wholly inside its reset region (UxFmxBounds, Untamed's crowd areas): drawn, never reachable
                    rec.in_reset = true;
                    if (rec.cls == "keep") rec.reflex = "ModelRSData";
                    rec.collision = false;
                    rec.rule = (rec.rule ?? "") + "+inreset";
                    rec.reason = (!string.IsNullOrEmpty(rec.reason) ? rec.reason + "; " : "") + "freestyle world scenery " +
                        Fixed(UxFmxBounds.REACH_FT, 0) + " ft or more inside the freestyle reset region all round: drawn without collision (placed x " + Fixed(bb[0], 0) + ".." + Fixed(bb[1], 0) + ", z " + Fixed(bb[2], 0) + ".." + Fixed(bb[3], 0) + " ft)";
                }
                else if (outside)
                {
                    rec.policy_cls = rec.cls;
                    rec.cls = "drop"; rec.reflex = null;
                    rec.rule = (rec.rule ?? "") + "+outside";
                    rec.reason = "outside the national crop (DESIGN 24): placed x " + Fixed(bb[0], 0) + ".." + Fixed(bb[1], 0) + ", z " + Fixed(bb[2], 0) + ".." + Fixed(bb[3], 0) +
                        " ft, HF square +-" + Fixed(half, 0) + " ft";
                }
                else if (bb != null && !UxCommon.IsFrWorld(lv) && (bb[0] < -half || bb[1] > half || bb[2] < -half || bb[3] > half)) rec.crosses_hf_edge = Rounded1(bb);
            }
        }
        /// out.setdefault('options', OrderedDict()).
        static JObj Options(JObj doc)
        {
            if (!(doc.Get("options") is JObj o)) { o = new JObj(); doc.Set("options", o); }
            return o;
        }
        static List<object> Rounded1(double[] v) { var l = new List<object>(v.Length); foreach (double x in v) l.Add(UxNp.PyRound(x, 1)); return l; }

        // ------------------------------------------------------------------------------------------- main builder
        /// build_level(level, kind, rigid_models): the content of level.json / level_fr.json (JSON-ready, cleaned).
        static JObj BuildLevel(Run run, string kind)
        {
            var lv = run.lv; var ix = run.ix; string disc = lv.disc, rigid = run.opt.rigidModels;
            var problems = new List<object>(); var warnings = new List<object>();
            foreach (string w in run.sceneWarnings) warnings.Add(w);
            if (run.frStart == null) problems.Add("no StartEntityFreeRideLineRSData or StartEntityFreeRideRSData in any sub-scene");
            var merged = run.merged;
            var cl = new Closure(run);

            // model facts of every entity the policy would keep or demote (needed for the skinned check), and the placed surfaces of
            // the kept ModelRSData entities (sky dome and underworld rules), both in parallel
            var pre = new List<IxAsset>(); var placeJobs = new List<(int index, IxAsset surface)>();
            for (int i = 0; i < merged.Count; i++)
            {
                var e = merged[i].entity;
                string cls0 = UxFrDress.Skip(lv, run.present.TryGetValue(IdOf(e, lv), out var pr0) ? pr0 : null, UxEvent.Reclass(lv, e.type, UxFrDress.Reclass(lv, e.type, UxFrLife.Reclass(lv, e.type, Classify(e.type, e.NameValue, kind, UxCommon.PolicyMode(lv)))))).cls;   // (UxFrLife: plan-option3 part D, its worlds only; UxEvent: event courses only; UxFrDress.Skip: a free ride world holds only what Untamed's free ride does)
                if ((cls0 == "keep" || cls0 == "demote") && e.props.Get("ModelAsset") is JObj ma && Truthy(ma.Get("asset")))
                {
                    var a = ix.Get(ma.Get("asset"), "model");
                    if (a != null) pre.Add(a);
                }
                // the sky dome / underworld rules (kept ModelRSData) and, on a national, the crop rule (every kept or demoted entity)
                if ((cls0 == "keep" && e.type == "ModelRSData" || run.nat && (cls0 == "keep" || cls0 == "demote")) && e.Matrix != null && e.props.Get("SurfaceAsset") is JObj sa)
                {
                    var a = ix.Get(sa.Get("asset"), "surface");
                    if (a != null) placeJobs.Add((i, a));
                }
            }
            pre.Sort((p, q) => string.CompareOrdinal(p.name, q.name));
            run.FactsMany(pre);
            Parallel.For(0, placeJobs.Count, run.po, i => { run.PlacedOf(placeJobs[i].index, placeJobs[i].surface); });
            double? floorY = run.TerrainFloor();      // for the '+underworld' rule

            // (b) classify
            var entities = new List<Rec>(merged.Count);
            var unknown = new Dictionary<string, int>(StringComparer.Ordinal);
            var unconverted = new List<(string name, JObj facts, List<long> entities, HashSet<string> types)>();
            var replaced = new Dictionary<string, long>(StringComparer.Ordinal);      // rule -> first entity id
            long? frId = run.frEnt != null ? (long?)IdOf(run.frEnt, lv) : null;
            for (int mi = 0; mi < merged.Count; mi++)
            {
                run.cancel.ThrowIfCancellationRequested();
                var e = merged[mi].entity; long eid = IdOf(e, lv);
                var (cls, reflex, reason, rule) = UxFrDress.Skip(lv, run.present.TryGetValue(eid, out var pr1) ? pr1 : null, UxEvent.Reclass(lv, e.type, UxFrAnim.Reclass(lv, e.type, UxFrDress.Reclass(lv, e.type, UxFrLife.Reclass(lv, e.type, Classify(e.type, e.NameValue, kind, UxCommon.PolicyMode(lv)))))));   // (UxFrLife: plan-option3 part D, its worlds only; UxFrAnim: part G, free ride mesh worlds; UxEvent: event courses only; UxFrDress.Skip: a free ride world holds only what Untamed's free ride does)
                if (UxCommon.IsFmxWorld(lv) && Array.IndexOf(FMXW_DROP_TYPES, e.type) >= 0 && cls != null && cls != "drop")
                {   // the free-ride kit: no race-only entity on a freestyle world (Del Sol's pop bales and trigger on its national course)
                    cls = "drop"; reflex = null; rule = (rule ?? "") + "+fmxworld";
                    reason = "race-only type on a freestyle world (free-ride kit, ux_verify V8.25)";
                }
                if (UxCommon.IsFmxWorld(lv) && e.type == "ModelRSData" && cls != null && cls != "drop" && e.props.Get("SurfaceAsset") is JObj esa
                    && esa.Get("asset") as string == "Editor_Default" && (e.props.Get("ModelAsset") as JObj)?.Get("asset") is string emodel && emodel != "Editor_Default")
                {   // Copper Valley 5103721 Flatbed_Truck: Untamed pairs the model with the 1 ft Editor_Default cube surface, so no truck is drawn there;
                    // the part list would draw the model's own surface. Freestyle worlds only (no national or arena keeps such an entity).
                    cls = "drop"; reflex = null; rule = (rule ?? "") + "+editorsurf";
                    reason = "ModelRSData on the Editor_Default placeholder surface (Untamed draws no " + emodel + " model here; freestyle world rule)";
                }
                if (cls == null) { unknown[e.type] = (unknown.TryGetValue(e.type, out int u) ? u : 0) + 1; cls = "drop"; reflex = null; }
                if (cls == "replace")
                {
                    if (replaced.TryGetValue(rule, out long first))
                    {
                        cls = "drop"; reflex = null;
                        reason = "another " + e.type + " (" + PyStr(e.NameValue) + ") replaces the single template entity; first in merge order (id " + I(first) + ") used";
                        warnings.Add(I(eid) + " " + e.type + " " + PyStr(e.NameValue) + " dropped: " + reason);
                    }
                    else replaced[rule] = eid;
                }
                if (e.type == "StartEntityFreeRideLineRSData" || e.type == "StartEntityFreeRideRSData")
                {
                    if (frId != null && eid == frId)
                    {
                        cls = "synth"; reflex = FREERIDE_LINE_REFLEX;
                        reason = "pose source of the 12 synthesised free-ride starts";
                        rule = "freeride_start";
                    }
                    else if (e.type == "StartEntityFreeRideLineRSData") { cls = "drop"; reflex = null; reason = "a second free-ride line (not the pose source)"; rule = "freeride_start"; }
                    else { cls = "drop"; reflex = null; }
                }
                if (run.evNational != null && cls != "drop" && UxEvent.IsNationalKit(lv, e.type, e.NameValue, run.evNational.Contains(eid)))
                {   // an event course: the national's race kit shared into the event's sub-scene (UxEvent.NationalKit)
                    cls = "drop"; reflex = null; rule = UxEvent.RULE_NATIONAL; reason = UxEvent.NationalKitReason(e.type);
                }
                if (run.evNational != null && cls != "drop" && UxEvent.IsEventStartTrigger(lv, e.type, e.props.Get("LevelConfig")))
                {   // an event course: a free ride trigger that starts an Untamed event (LevelConfig Exhibition* / Championship*: no stock Reflex value)
                    cls = "drop"; reflex = null; rule = UxEvent.RULE; reason = UxEvent.EVENT_START_TRIGGER_REASON;
                }
                if (run.evNational != null && cls != "drop" && UxEvent.PropDropReason(lv, e.type, e.NameValue) is string pdr)
                {   // an event course: a physics prop dropped by name for a measured race fault (UxEvent.PropDrops, courses-b)
                    cls = "drop"; reflex = null; rule = UxEvent.RULE; reason = pdr;
                }
                if (run.ovRec != null && cls != "drop" && UxAuthored.DropReason(lv, eid) is string odr)
                {   // an authored oval: an Untamed entity on its pavement dropped by id (UxAuthored.Row.dropIds)
                    cls = "drop"; reflex = null; rule = UxEvent.RULE; reason = odr;
                }
                if (run.ovDrop != null && cls != "drop" && run.ovDrop.TryGetValue(eid, out string sdr))
                {   // an authored track: an Untamed entity standing on its race surface, dropped by the row's name rule (UxAuthored.Row.dropOnSurfaceRx)
                    cls = "drop"; reflex = null; rule = UxEvent.RULE; reason = sdr;
                }
                if (run.otherIds.Contains(eid) && cls != "drop")
                {
                    cls = "drop"; reflex = null; rule = "other_line";
                    reason = "other line's marker: in " + disc + run.champ + " and " + disc + run.otherLine.Value.other + ", not in " + disc + run.otherLine.Value.own +
                        " (ux_common.LEVEL_OTHER_LINE_EXHIBITION)";
                }
                object mnameObj = e.props.Get("ModelAsset") is JObj maj ? maj.Get("asset") : null;
                var refs = new List<object>();
                foreach (var (prop, name, type) in e.Assets()) refs.Add(new List<object> { prop, name, type });
                var rec = new Rec
                {
                    e = e, id = eid, type = e.type, name = e.NameValue, sub = merged[mi].sub, refs = refs,
                    cls = cls, reflex = reflex, reason = reason, rule = rule, collision = e.props.Get("FemaleCollisionAsset") is JObj,
                };
                if (run.dressOf.TryGetValue(e, out var dressRec))             // DESIGN 24.54 --dress
                {
                    rec.dress = dressRec;
                    if (rule != UxFrDress.SKIP_RULE) rec.rule = "dress:" + (string)dressRec.Get("kind");      // (a pole UxFrDress.Skip left out keeps that rule and reason)
                    if (rule != UxFrDress.SKIP_RULE) rec.reason = "--dress " + (string)dressRec.Get("kind") + ": Untamed " + (string)dressRec.Get("src_type") + " " + I((long)dressRec.Get("src_id")) +
                        " drawn as a static, draw-only ModelRSData (no collision)";
                }
                JObj info = null; IxAsset modelAsset = null;
                if (Truthy(mnameObj) && (cls == "keep" || cls == "demote"))
                {
                    modelAsset = ix.Get(mnameObj, "model");
                    if (modelAsset != null) info = run.facts[modelAsset.index] as JObj;       // null: not read or does not parse
                }
                if (info != null)
                {
                    string mname = PyStr(mnameObj);
                    bool isStatic = (bool)info.Get("static"), skinned = (bool)info.Get("skinned"), boned = (bool)info.Get("boned"); long nodes = (long)info.Get("nodes");
                    rec.model = new JObj().Set("name", mnameObj).Set("static", isStatic).Set("skinned", skinned).Set("boned", boned).Set("nodes", nodes);
                    if (info.Get("rigid_static") is bool rs && rs && (rigid == "static" || rigid == "bake"))
                    {
                        rec.model.Set("rigid_static", true);
                        rec.reason = (!string.IsNullOrEmpty(rec.reason) ? rec.reason + "; " : "") + "rigid multi-node model " + mname + " (" + I(nodes) + " nodes " +
                            PyStr(info.Get("node_names")) + ", identity node matrices, unskinned surface): drawn as a static model (--rigid-models static)";
                    }
                    else if (rigid == "bake" && boned && !skinned && RigidBakeProblems(ix, modelAsset).Count == 0)
                    {
                        rec.model.Set("rigid_bake", true);
                        rec.reason = (!string.IsNullOrEmpty(rec.reason) ? rec.reason + "; " : "") + "rigid multi-node model " + mname + " (" + I(nodes) + " nodes " +
                            PyStr(info.Get("node_names")) + "): drawn static with the node matrix of each group baked into its vertices (--rigid-models bake, DESIGN 24.10)";
                    }
                    else if (!isStatic)
                    {
                        string what = boned ? "rigid multi-node model " + mname + " (" + I(nodes) + " nodes)" : "skinned model " + mname;
                        rec.reason = what + ": not converted (DESIGN 5.4); policy was " + cls + " (" + PyStr(reason) + ")";
                        rec.rule = (rule ?? "") + "+model";
                        rec.policy_cls = cls;
                        rec.cls = "drop"; rec.reflex = null;
                        int at = unconverted.FindIndex(x => x.name == modelAsset.name);
                        if (at < 0) { unconverted.Add((modelAsset.name, new JObj().Set("skinned", skinned).Set("boned", boned).Set("nodes", nodes), new List<long>(), new HashSet<string>(StringComparer.Ordinal))); at = unconverted.Count - 1; }
                        unconverted[at].entities.Add(eid); unconverted[at].types.Add(e.type);
                    }
                }
                if (rec.cls == "keep" && e.type == "ModelRSData")
                {
                    var a = e.props.Get("SurfaceAsset") is JObj sa ? ix.Get(sa.Get("asset"), "surface") : null;
                    if (a != null)
                    {
                        var pf = run.PlacedOf(mi, a);
                        if (pf.rad > SKY_MIN_RADIUS_FT && pf.el95 > SKY_MIN_ELEV_DEG)
                        {
                            rec.policy_cls = rec.cls;
                            rec.cls = "drop"; rec.reflex = null;
                            rec.rule = (rec.rule ?? "") + "+sky";
                            rec.reason = "sky dome (surface " + a.name + " reaches " + Fixed(pf.rad, 0) + " ft, 95% of its vertices above " + Fixed(pf.el95, 0) +
                                " deg elevation): as a ModelRSData on Template_Diffuse it would be a lit, fogged prop beyond the fog end (stock domes <= 2,000 ft on " +
                                "sky shaders); the template SkyRSData draws the sky";
                            rec.sky_dome = new JObj().Set("radius_ft", UxNp.PyRound(pf.rad, 1)).Set("elevation_p95_deg", UxNp.PyRound(pf.el95, 2));
                        }
                    }
                }
                if (rec.cls == "keep" && e.type == "ModelRSData" && !rec.collision && floorY != null)
                {
                    var a = e.props.Get("SurfaceAsset") is JObj sa ? ix.Get(sa.Get("asset"), "surface") : null;
                    if (a != null)
                    {
                        double top = run.PlacedOf(mi, a).top, floor = floorY.Value;
                        if (top < floor - UNDERWORLD_FT)
                        {
                            rec.policy_cls = rec.cls;
                            rec.cls = "drop"; rec.reflex = null;
                            rec.rule = (rec.rule ?? "") + "+underworld";
                            rec.reason = "underworld staging model: every vertex of surface " + a.name + " lies below " + Fixed(top, 1) + " ft, more than " + Fixed(UNDERWORLD_FT, 0) +
                                " ft under the lowest terrain point (" + Fixed(floor, 2) + " ft); seen only by the Untamed jumbotron/intro cameras (dropped), it would sit " +
                                "under the HF floor (DESIGN 16 below-floor fix)";
                            rec.underworld = new JObj().Set("top_y_ft", UxNp.PyRound(top, 2)).Set("terrain_floor_ft", UxNp.PyRound(floor, 3));
                        }
                    }
                }
                if (run.nat) NationalRules(run, rec, mi, mnameObj);
                if (rec.cls == "demote" && !rec.collision)
                {
                    rec.reflex = "ModelRSData";
                    rec.reason += " (no collis on the entity: static ModelRSData)";
                }
                entities.Add(rec);
            }
            var unknownTypes = new List<string>(unknown.Keys); unknownTypes.Sort(string.CompareOrdinal);
            foreach (string t in unknownTypes) problems.Add("entity type " + t + " (" + unknown[t] + ") is not in the policy table");

            // (c) closure of keep/demote entities: register refs, then read the header facts in parallel
            var matNames = new Dictionary<long, List<string>>();
            var closureProps = new[] { ("ModelAsset", "model"), ("SurfaceAsset", "surface"), ("FemaleCollisionAsset", "collis"), ("MaleCollisionAsset", "collis") };
            foreach (var rec in entities)
            {
                if (rec.cls != "keep" && rec.cls != "demote") continue;
                var p = rec.e.props; long eid = rec.id;
                foreach (var (prop, typ) in closureProps)
                {
                    if ((rec.far_scenery || rec.in_reset) && typ == "collis") continue;        // drawn without collision: its collision is not converted
                    if (p.Get(prop) is JObj v && Truthy(v.Get("asset")))
                    {
                        if (!(v.Get("type") is string vt) || vt != typ)
                            problems.Add("entity " + I(eid) + " " + PyStr(rec.name) + ": " + prop + " has type " + PyRepr(v.Get("type")) + ", expected " + PyRepr(typ));
                        string cn = cl.Add(typ, v.Get("asset"), eid);
                        if (cn != null && typ == "collis") cl.Item("collis", cn).x.Set(prop.StartsWith("Female", StringComparison.Ordinal) ? "as_female" : "as_male", true);
                    }
                    else if (rec.type != "TriggerRSData" && (prop == "ModelAsset" || prop == "SurfaceAsset"))
                        warnings.Add("entity " + I(eid) + " " + PyStr(rec.name) + " (" + rec.type + "): no " + prop);
                }
                object ml = p.Get("MaterialList");
                if (ml != null)
                {
                    var names = new List<string>();
                    foreach (object it in ml is List<object> mll ? mll : new List<object> { ml })
                    {
                        if (it is JObj d && Truthy(d.Get("asset"))) names.Add(cl.Add("material", d.Get("asset"), eid) ?? PyStr(d.Get("asset")));
                        else
                        {
                            warnings.Add("entity " + I(eid) + " " + PyStr(rec.name) + ": empty MaterialList entry " + PyRepr(it));
                            names.Add(null);
                        }
                    }
                    matNames[eid] = names;
                }
            }
            // plan-option3 part G (UxFrAnim, free ride mesh worlds only): the materials of the animated entities whose models the track builder converts
            foreach (var rec in entities)
                if (UxFrAnim.WantsMaterials(lv, rec.type, rec.cls) && rec.e.props.Get("MaterialList") is List<object> aml)
                    foreach (object it in aml) if (it is JObj d && Truthy(d.Get("asset"))) cl.Add("material", d.Get("asset"), rec.id);

            // terrain (TerrainRSData is 'replace', but its assets feed S6)
            JObj terrain = null; var terrainMaterials = new List<object>();
            var trs = entities.FindAll(r => r.type == "TerrainRSData");
            if (trs.Count != 1) problems.Add(trs.Count + " TerrainRSData entities (expected 1)");
            if (trs.Count > 0)
            {
                var p = trs[0].e.props; long tid = trs[0].id;
                object Aname(string k) => p.Get(k) is JObj v ? v.Get("asset") : null;
                terrain = new JObj().Set("entity_id", tid).Set("terrain", null).Set("trncol", null).Set("materials", terrainMaterials).Set("static_shadow_map", null)
                    .Set("textures", new List<object>());
                if (Truthy(Aname("TerrainAsset"))) terrain.Set("terrain", cl.Add("terrain", Aname("TerrainAsset"), tid, true));
                if (Truthy(Aname("TerrainCollisionAsset"))) terrain.Set("trncol", cl.Add("trncol", Aname("TerrainCollisionAsset"), tid, true));
                if (p.Get("MaterialList") is List<object> tml)
                    foreach (object it in tml)
                        if (it is JObj d && Truthy(d.Get("asset"))) terrainMaterials.Add(cl.Add("material", d.Get("asset"), tid, true) ?? PyStr(d.Get("asset")));
                if (Truthy(Aname("StaticShadowMapAsset"))) terrain.Set("static_shadow_map", cl.Add("texture", Aname("StaticShadowMapAsset"), tid, true));
                foreach (string k in new[] { "terrain", "trncol" })
                    if (terrain.Get(k) == null) problems.Add("TerrainRSData " + I(tid) + ": no " + k + " asset");
            }

            foreach (string typ in new[] { "model", "surface", "collis", "material", "terrain", "trncol" }) cl.Fill(typ);

            // group-count checks (DESIGN 5.11 V4: model groups = surface groups = MaterialList length), instancing facts
            var matLists = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var rec in entities)
            {
                if (!matNames.TryGetValue(rec.id, out var names)) continue;
                foreach (var (prop, typ) in new[] { ("ModelAsset", "model"), ("SurfaceAsset", "surface") })
                {
                    var a = rec.e.props.Get(prop) is JObj v ? ix.Get(v.Get("asset"), typ) : null;
                    var it = a != null ? cl.Item(typ, a.name) : null;
                    if (it == null) continue;
                    if (typ == "model")
                    {
                        if (!matLists.TryGetValue(it.name, out var set)) { set = new HashSet<string>(StringComparer.Ordinal); matLists[it.name] = set; }
                        var key = new StringBuilder(); foreach (string nm in names) key.Append(nm ?? "").Append('\n');
                        set.Add(key.ToString());
                    }
                    if (it.x.Get("ngroups") is long ng && names.Count != ng)
                        warnings.Add("entity " + I(rec.id) + " " + PyStr(rec.name) + ": MaterialList " + names.Count + " entries, " + typ + " " + it.name + " has " + I(ng) + " groups");
                }
            }
            foreach (var rec in entities)
                if ((rec.cls == "keep" || rec.cls == "demote") && rec.collision)
                {
                    var a = rec.e.props.Get("ModelAsset") is JObj m ? ix.Get(m.Get("asset"), "model") : null;
                    if (a != null) cl.Item("model", a.name)?.x.Set("with_collision", true);
                }
            foreach (var r in cl.lists["model"])
            {
                r.x.Set("material_lists", (long)(matLists.TryGetValue(r.name, out var set) ? set.Count : 0));
                if (!r.x.Has("with_collision")) r.x.Set("with_collision", false);
            }
            foreach (var r in cl.lists["collis"])
            {
                if (!r.x.Has("as_female")) r.x.Set("as_female", false);
                if (!r.x.Has("as_male")) r.x.Set("as_male", false);
            }

            // textures of every closure material
            var terrainMats = new HashSet<string>(StringComparer.Ordinal);
            foreach (object m in terrainMaterials) if (m is string ms && ms.Length > 0) terrainMats.Add(ms);
            var mats = new List<ClItem>(cl.lists["material"]); mats.Sort((p, q) => string.CompareOrdinal(p.name, q.name));
            foreach (var mr in mats)
            {
                var resolved = new List<object>();
                if (UxCommon.IsCompoundWorld(lv) && mr.name == COMPOUND_LOG_ENDS && mr.x.Get("textures") is List<object> le && le.Count == 0)
                    le.Add("stumptop");                 // the compound's log ends have no texture: the arenas' stump top, borrowed (UxDisc.Level)
                if (mr.x.Get("textures") is List<object> tl)
                    foreach (object t in tl) resolved.Add(cl.Add("texture", t, null, terrainMats.Contains(mr.name), mr.name) ?? t);
                mr.x.Set("textures", resolved);
            }
            cl.Fill("texture");
            if (terrain != null)
            {
                var tt = new HashSet<string>(StringComparer.Ordinal);
                foreach (string mn in terrainMats)
                {
                    var it = cl.Item("material", mn);
                    if (it != null && it.x.Get("textures") is List<object> tl)
                        foreach (object t in tl) if (t is string ts && cl.Has("texture", ts)) tt.Add(ts);
                }
                if (terrain.Get("static_shadow_map") is string ssm && ssm.Length > 0 && cl.Has("texture", ssm)) tt.Add(ssm);
                terrain.Set("textures", SortedStrings(tt));
            }

            // refs of closure entities that are not converted (PhysicsAsset bxml ...)
            var other = new List<(string type, List<(string name, int[] count, bool[] resolved, HashSet<string> props)> names)>();
            foreach (var rec in entities)
            {
                if (rec.cls != "keep" && rec.cls != "demote") continue;
                foreach (List<object> rf in rec.refs)
                {
                    string prop = (string)rf[0]; object name = rf[1]; string typ = rf[2] as string;
                    string head = prop.IndexOf('.') >= 0 ? prop.Substring(0, prop.IndexOf('.')) : prop;
                    if (head == "ModelAsset" || head == "SurfaceAsset" || head == "FemaleCollisionAsset" || head == "MaleCollisionAsset" || head == "MaterialList") continue;
                    var a = ix.Get(name, typ);
                    string tkey = PyStr(rf[2]), nkey = a != null ? a.name : PyStr(name);
                    int ti = other.FindIndex(x => x.type == tkey);
                    if (ti < 0) { other.Add((tkey, new List<(string, int[], bool[], HashSet<string>)>())); ti = other.Count - 1; }
                    int ni = other[ti].names.FindIndex(x => x.name == nkey);
                    if (ni < 0) { other[ti].names.Add((nkey, new int[1], new bool[1], new HashSet<string>(StringComparer.Ordinal))); ni = other[ti].names.Count - 1; }
                    var o = other[ti].names[ni];
                    o.count[0]++; o.resolved[0] = a != null; o.props.Add(prop);
                }
            }
            var otherJson = new JObj();
            foreach (var (type, names) in other)
            {
                var d = new JObj();
                foreach (var (name, count, resolved, props) in names)
                    d.Set(name, new JObj().Set("count", (long)count[0]).Set("resolved", resolved[0]).Set("props", SortedStrings(props)));
                otherJson.Set(type, d);
            }
            foreach (var (type, names) in other)
                foreach (var (name, count, resolved, props) in names)
                    if (!resolved[0]) warnings.Add("unconverted ref " + type + " " + name + " (" + count[0] + ") not in extract");

            // trigger links (LinkedTriggerID of kept entities -> TriggerID of kept triggers)
            var trigIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rec in entities)
                if (rec.type == "TriggerRSData" && rec.cls == "keep") trigIds.Add(KeyOf(rec.e.props.Get("TriggerID")));
            foreach (var rec in entities)
                if (rec.cls == "keep" && Truthy(rec.e.props.Get("LinkedTriggerID")))
                {
                    object lt = rec.e.props.Get("LinkedTriggerID");
                    if (!trigIds.Contains(KeyOf(lt)))
                        warnings.Add("entity " + I(rec.id) + " " + PyStr(rec.name) + " (" + rec.type + "): LinkedTriggerID " + PyRepr(lt) + " has no kept TriggerRSData");
                }

            // misses (one line per missing (type, name), with the first referencing entity / material and the count)
            var missN = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var m in cl.misses) { string k = m.type + "\n" + UxCommon.PyLower(PyStr(m.name)); missN[k] = (missN.TryGetValue(k, out int c) ? c : 0) + 1; }
            var seenMiss = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in cl.misses)
            {
                string k = m.type + "\n" + UxCommon.PyLower(PyStr(m.name));
                if (!seenMiss.Add(k)) continue;
                problems.Add("closure miss: " + m.type + " " + PyRepr(m.name) + (m.entity != null ? " entity " + I(m.entity.Value) : "") +
                    (!string.IsNullOrEmpty(m.material) ? " material " + m.material : "") + (!string.IsNullOrEmpty(m.why) ? " (" + m.why + ")" : "") + " x" + missN[k]);
            }

            // race poses (gate group, board) for S8
            var racePoses = new JObj();
            foreach (var rec in entities)
            {
                string key = rec.type == "DropGateRSData" ? "DropGate" : rec.type == "ThirtySecondBoardRSData" ? "ThirtySecondBoard" : rec.name is string rn && rn == "TO_StartingGate" ? "TO_StartingGate" : null;
                if (key == null) continue;
                if (racePoses.Get(key) is JObj had)
                {
                    warnings.Add("more than one " + key + " (" + I((long)had.Get("id")) + " and " + I(rec.id) + "); first kept in race_poses");
                    continue;
                }
                racePoses.Set(key, new JObj().Set("id", rec.id).Set("type", rec.type).Set("name", rec.name).Set("matrix", rec.e.Matrix).Set("cls", rec.cls));
            }
            if (run.evPoses != null)
            {   // an event course: the poses synthesised on Untamed's G8 (UxEvent.RacePoses; the national's are dropped), each set on the ground
                // (the trncol's top under it: the tdf's start line carries no usable height)
                racePoses = run.evPoses;
                var (sdx, sdz) = UxCommon.SrcShift(lv);
                var grounds = new JObj();
                foreach (string key in new[] { "DropGate", "TO_StartingGate", "ThirtySecondBoard" })
                {
                    var pr = (JObj)racePoses.Get(key); var m = UxJson.Arr(pr.Get("matrix"));
                    double? top = run.TerrainTop(UxJson.Num(m[12]) - sdx, UxJson.Num(m[14]) - sdz);
                    if (top == null) { problems.Add("event course: no terrain under the synthesised " + key + " pose"); continue; }
                    var m2 = new List<object>(m); m2[13] = top.Value; pr.Set("matrix", m2);
                    if (pr.Get("show") is List<object> sh) pr.Set("show", new List<object> { sh[0], top.Value + UxEvent.BOARD_SHOW_UP_FT, sh[2] });
                    grounds.Set(key, top.Value);
                }
                run.evRec.Set("ground_y", grounds);
                if (run.frStart != null && run.frStart.Get("type") as string == "DropGateRSData" && run.frStart.Get("id") is long fid && fid == -1 && racePoses.Get("DropGate") is JObj dgp)
                {   // the free-ride start made from the synthesised gate (EventFreerideStart): the same ground
                    var fm = (double[])run.frStart.Get("matrix"); double gy = UxJson.Num(UxJson.Arr(dgp.Get("matrix"))[13]);
                    double? ft = run.TerrainTop(fm[12] - sdx, fm[14] - sdz); fm[13] = ft ?? gy;
                    run.frStart.Set("position", new[] { fm[12], fm[13], fm[14] });
                }
            }
            foreach (string key in new[] { "DropGate", "TO_StartingGate", "ThirtySecondBoard" })
                if (!racePoses.Has(key)) warnings.Add("no " + key + " entity in the race merge");

            // (d) counts
            var typeOrder = new List<string>(); var typeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var typeCount = new List<long>(); var typeClasses = new List<JObj>(); var typeProps = new List<JObj>();
            foreach (var rec in entities)
            {
                if (!typeIndex.TryGetValue(rec.type, out int ti))
                {
                    ti = typeOrder.Count; typeIndex[rec.type] = ti; typeOrder.Add(rec.type); typeCount.Add(0); typeClasses.Add(new JObj()); typeProps.Add(new JObj());
                }
                typeCount[ti]++;
                typeClasses[ti].Set(rec.cls, (long)(typeClasses[ti].Get(rec.cls) ?? 0L) + 1);
                foreach (var kv in rec.e.prop_types.items) if (!typeProps[ti].Has(kv.Key)) typeProps[ti].Set(kv.Key, kv.Value);
            }
            var typesJson = new JObj(); var byType = new JObj(); var typeCounts = new JObj();
            for (int ti = 0; ti < typeOrder.Count; ti++)
            {
                var pt = new List<object>(); foreach (var kv in typeProps[ti].items) pt.Add(new List<object> { kv.Key, kv.Value });
                typesJson.items.Add(new KeyValuePair<string, object>(typeOrder[ti], new JObj().Set("count", typeCount[ti]).Set("classes", typeClasses[ti]).Set("prop_types", pt)));
                byType.items.Add(new KeyValuePair<string, object>(typeOrder[ti], typeClasses[ti]));
                typeCounts.items.Add(new KeyValuePair<string, object>(typeOrder[ti], typeCount[ti]));
            }
            var byClass = new JObj(); foreach (string c in CLASSES) byClass.Set(c, 0L);
            long keptWithCollision = 0;
            foreach (var rec in entities)
            {
                byClass.Set(rec.cls, (long)(byClass.Get(rec.cls) ?? 0L) + 1);
                if ((rec.cls == "keep" || rec.cls == "demote") && rec.collision) keptWithCollision++;
            }
            var closureCounts = new JObj(); var closureBytes = new JObj();
            foreach (string t in CLOSURE_TYPES)
            {
                long bytes = 0; foreach (var r in cl.lists[t]) bytes += r.size;
                closureCounts.Set(t, (long)cl.lists[t].Count); closureBytes.Set(t, bytes);
            }
            long unconvertedEntities = 0; var unconvertedJson = new JObj();
            foreach (var (name, f, ents, types) in unconverted)
            {
                unconvertedEntities += ents.Count;
                unconvertedJson.Set(name, new JObj().Set("skinned", f.Get("skinned")).Set("boned", f.Get("boned")).Set("nodes", f.Get("nodes")).Set("entities", SortedLongs(ents)).Set("types", SortedStrings(types)));
            }
            var counts = new JObj().Set("entities", (long)entities.Count).Set("by_class", byClass).Set("by_type", byType).Set("type_counts", typeCounts).Set("closure", closureCounts)
                .Set("kept_with_collision", keptWithCollision).Set("unconverted_entities", unconvertedEntities).Set("closure_bytes", closureBytes);

            // the document
            var opt = run.opt; var md5 = opt.toolMd5 ?? ReferenceToolMd5;
            string Tool(string name) => md5.TryGetValue(name, out string v) ? v : null;
            var source = new JObj().Set("scene", opt.scenePath ?? (run.disc.directory.Length == 0 ? "" : run.disc.directory + "/") + UxCommon.DiscFileName(lv, "scene"))
                .Set("scene_md5", run.sceneMd5).Set("extract_index", opt.extractIndexPath ?? "extract/" + disc + "/index.json").Set("extract_index_md5", run.indexMd5)
                .Set("tool", TOOL).Set("tool_md5", Tool(TOOL));
            if (rigid != "drop") source.Set("uxmesh_md5", Tool("uxmesh.py"));
            var readers = new JObj(); foreach (string n in READERS) readers.Set(n, Tool(n));
            source.Set("readers", readers);

            var all = new List<object>(); foreach (var s in run.subs) all.Add(new List<object> { s.name, s.nent });
            var ignored = new List<object>(); foreach (var kv in run.byShort) if (kv.Key != "Base" && kv.Key != run.champ) ignored.Add(kv.Key);
            var policy = new JObj();
            foreach (var p in POLICY)
                if ((!p.compound || UxCommon.IsCompoundWorld(lv)) && (!run.nat || Array.FindIndex(POLICY_NAT, q => q.key == p.key) < 0)
                    && (!p.key.StartsWith("Collectible", StringComparison.Ordinal) || UxCommon.IsFrWorld(lv)))      // (a free ride world's rows: its record only)
                    policy.Set(p.key, new JObj().Set("cls", p.cls).Set("reflex", p.reflex).Set("note", p.note).Set("design", p.design));
            var nameRules = new JObj();
            foreach (var r in NAME_RULES)
            {
                if (!(nameRules.Get(r.name) is JObj d)) { d = new JObj(); nameRules.Set(r.name, d); }
                d.Set(r.kind, new List<object> { r.cls, r.reflex, r.why });
            }
            var kindOverrides = new JObj(); foreach (string k in KINDS) kindOverrides.Set(k, new JObj());
            foreach (var r in KIND_OVERRIDES) ((JObj)kindOverrides.Get(r.kind)).Set(r.name, new List<object> { r.cls, r.reflex, r.why });

            var entList = new List<object>(entities.Count); long idMin = long.MaxValue, idMax = long.MinValue;
            foreach (var rec in entities)
            {
                var j = new JObj().Set("id", rec.id).Set("type", rec.type).Set("name", rec.name).Set("subscene", rec.sub).Set("present", run.present[rec.id])
                    .Set("matrix", rec.e.Matrix).Set("props", rec.e.props).Set("refs", rec.refs).Set("cls", rec.cls).Set("reflex", rec.reflex).Set("reason", rec.reason)
                    .Set("rule", rec.rule).Set("collision", rec.collision);
                if (rec.model != null) j.Set("model", rec.model);
                if (rec.policy_cls != null) j.Set("policy_cls", rec.policy_cls);
                if (rec.sky_dome != null) j.Set("sky_dome", rec.sky_dome);
                if (rec.underworld != null) j.Set("underworld", rec.underworld);
                if (rec.dress != null) j.Set("dress", rec.dress);
                if (rec.outside_crop) j.Set("outside_crop", true);
                if (rec.far_scenery) j.Set("far_scenery", true);
                if (rec.in_reset) j.Set("in_reset", true);
                if (rec.crosses_hf_edge != null) j.Set("crosses_hf_edge", rec.crosses_hf_edge);
                entList.Add(j);
                if (rec.id < idMin) idMin = rec.id; if (rec.id > idMax) idMax = rec.id;
            }

            string tdir = kind == "sx" ? opt.templateDirSx : opt.templateDirFr;
            var doc = new JObj().Set("schema", SCHEMA).Set("level", disc).Set("short", lv.shortName).Set("mode", lv.mode).Set("kind", kind).Set("display", lv.display)
                .Set("freeride_display", lv.freeride)
                .Set("template", new JObj().Set("kind", kind).Set("dir", tdir ?? DefaultTemplateDir(kind)).Set("slot", UxCommon.SlotName(kind)))
                .Set("y_lift", UxCommon.YLift(lv))
                .Set("source", source)
                .Set("subscenes", new JObj().Set("all", all).Set("used", new List<object> { "Base", run.champ }).Set("ignored", ignored).Set("championship", run.champ))
                .Set("policy", policy).Set("name_rules", nameRules).Set("kind_overrides", kindOverrides)
                .Set("entities", entList)
                .Set("types", typesJson)
                .Set("freeride_start", run.frStart)
                .Set("race_poses", racePoses)
                .Set("terrain", terrain)
                .Set("closure", cl.ToJson())
                .Set("unconverted_models", unconvertedJson)
                .Set("other_refs", otherJson)
                .Set("counts", counts)
                .Set("id_range", entities.Count > 0 ? new List<object> { idMin, idMax } : null)
                .Set("problems", problems)
                .Set("warnings", warnings);
            if (run.nat)
            {
                ((JObj)doc.Get("template")).Set("slot", kind == "sx" ? UxCommon.RaceSlotName(lv) : UxCommon.SlotName(kind));
                var pn = new JObj();
                foreach (var p in POLICY_NAT) pn.Set(p.key, new JObj().Set("cls", p.cls).Set("reflex", p.reflex).Set("note", p.note).Set("design", p.design));
                doc.Set("policy_nat", pn);
                if (UxFrDress.Enabled(lv)) doc.Set("policy_fr", UxFrDress.PolicyJson());      // (UxFrDress: free ride worlds only)
                if (UxEvent.Enabled(lv))
                {   // (UxEvent: event courses only)
                    doc.Set("policy_event", UxEvent.PolicyJson());
                    long evKit = 0, evOther = 0; foreach (var rec in entities) { if (rec.rule == UxEvent.RULE_NATIONAL) evKit++; else if (rec.rule == UxEvent.RULE) evOther++; }
                    var ec = UxCommon.EventCourse(lv);
                    doc.Set("event", new JObj().Set("kind", ec.kind).Set("championship", ec.champ).Set("exhibition", run.evExhibition)
                        .Set("exhibition_merged", run.byShort.FindIndex(kv => kv.Key == run.evExhibition) >= 0).Set("national_kit_dropped", evKit).Set("other_event_dropped", evOther)
                        .Set("race_poses_synth", run.evRec));
                    if (run.ovRec != null) ((JObj)doc.Get("event")).Set("oval", run.ovRec);      // (an authored oval only: UxAuthored)
                }
                var crossing = new List<object>(); long outsideDropped = 0;
                foreach (var rec in entities)
                {
                    if ((rec.rule ?? "").Contains("+outside")) outsideDropped++;
                    if (rec.crosses_hf_edge != null) crossing.Add(new List<object> { rec.id, rec.name });
                }
                var (sdx, sdz) = UxCommon.SrcShift(lv);
                doc.Set("national", new JObj().Set("hf", UxCommon.LevelHfRow(lv).AsDict()).Set("src_shift", new List<object> { sdx, sdz }).Set("entities_shifted", (long)run.shifted)
                    .Set("outside_dropped", outsideDropped).Set("crossing_hf_edge", crossing));
            }
            if (run.bounds != null)
            {
                long inReset = 0; foreach (var rec in entities) if (rec.in_reset) inReset++;
                UxFmxBounds.Store(run.bounds);
                doc.Set("fmx_reset", run.bounds.rec.Set("entities_in_reset", inReset));
            }
            if (rigid != "drop") doc.Set("options", new JObj().Set("rigid_models", rigid));
            if (opt.lodModels != "drop") Options(doc).Set("lod_models", opt.lodModels);
            if (opt.keepFar != null && opt.keepFar.Length > 0) Options(doc).Set("keep_far", SortedStrings(opt.keepFar));
            if (opt.dress != null && opt.dress.Length > 0) Options(doc).Set("dress", SortedStrings(new HashSet<string>(opt.dress, StringComparer.Ordinal)));
            if (opt.dropModels != null && opt.dropModels.Length > 0) Options(doc).Set("drop_models", SortedStrings(new HashSet<string>(opt.dropModels, StringComparer.Ordinal)));
            if (run.otherLine != null)
            {
                var dropped = new List<object>();
                foreach (var rec in entities) if (rec.rule == "other_line") dropped.Add(new List<object> { rec.id, rec.name });
                doc.Set("other_line", new JObj().Set("own", run.otherLine.Value.own).Set("other", run.otherLine.Value.other).Set("dropped", dropped));
            }
            {   // DESIGN 24.10: mark the closure models for ux_meshes / verify (rigid_bake, lod_top); rigid_static_models is written
                // for every rigid_models choice, 'drop' included (an empty list there), as build_level does
                var cm = (JObj)((JObj)doc.Get("closure")).Get("model");
                foreach (string flag in new[] { "rigid_bake", "lod_top" })
                    foreach (var rec in entities)
                        if (rec.model != null && rec.model.Get(flag) is bool fb && fb && (rec.cls == "keep" || rec.cls == "demote"))
                        {
                            var a = ix.Get(rec.model.Get("name"), "model");
                            if (a != null && cm.Get(a.name) is JObj mrec) mrec.Set(flag, true);
                        }
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var rec in entities) if (rec.model != null && rec.model.Get("rigid_static") is bool b && b) names.Add(PyStr(rec.model.Get("name")));
                doc.Set("rigid_static_models", SortedStrings(names));
            }
            return (JObj)run.cleaner.Clean(doc);
        }

        // ------------------------------------------------------------------------------------------- entry points
        /// The stage: reads ctx.disc, writes level.json / level_fr.json into ctx.work (the stock library is not needed).
        public static UxLevelResult Convert(UxContext ctx, UxLevelOptions options = null, Action<float, string> progress = null)
            => Convert(ctx.disc, ctx.work, options, progress, ctx.cancel, ctx.log);

        /// The stage on its inputs: the disc level, the work store, the options, a progress callback (fraction 0..1, what is being
        /// done; called from worker threads during the asset pass, one call at a time), the cancel token and a log sink. Writes
        /// work/<Level>/level.json (kind sx) and level_fr.json (kind fr). Throws UxException when a kind has problems
        /// (options.failOnProblems), as the builder does.
        public static UxLevelResult Convert(UxDiscLevel disc, UxWork work, UxLevelOptions options = null, Action<float, string> progress = null,
            CancellationToken cancel = default, Action<string> log = null)
        {
            var opt = options ?? new UxLevelOptions();
            UxBin.Require(disc != null && work != null, "ux_level: the disc level and the work store are needed");
            UxBin.Require(opt.kinds != null && opt.kinds.Length > 0, "ux_level: no kind to build");
            foreach (string k in opt.kinds) UxBin.Require(k == "sx" || k == "fr", "kind must be sx or fr");
            UxBin.Require(Array.IndexOf(RIGID_CHOICES, opt.rigidModels) >= 0, "rigid_models must be one of ('static', 'drop', 'bake')");
            UxBin.Require(Array.IndexOf(LOD_CHOICES, opt.lodModels) >= 0, "lod_models must be one of ('drop', 'top')");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var result = new UxLevelResult();
            progress?.Invoke(0f, "reading the scene");
            var run = OpenScene(disc, opt, cancel);
            result.secondsScene = clock.Elapsed.TotalSeconds;
            progress?.Invoke(0.05f, "reading the level's assets");
            ReadAssets(run, progress);
            if (opt.dress != null && opt.dress.Length > 0) ApplyDress(run, opt.dress);       // DESIGN 24.54 --dress (opt-in)
            result.secondsAssets = clock.Elapsed.TotalSeconds - result.secondsScene;
            result.sceneMd5 = run.sceneMd5; result.extractIndexMd5 = run.indexMd5;
            for (int i = 0; i < opt.kinds.Length; i++)
            {
                cancel.ThrowIfCancellationRequested();
                string kind = opt.kinds[i];
                progress?.Invoke(0.85f + 0.15f * i / opt.kinds.Length, "classifying the entities (" + kind + ")");
                double t0 = clock.Elapsed.TotalSeconds;
                var d = BuildLevel(run, kind);
                result.secondsBuild += clock.Elapsed.TotalSeconds - t0;
                var counts = (JObj)d.Get("counts");
                var s = new UxLevelSummary { kind = kind, entities = (int)(long)counts.Get("entities"), by_class = (JObj)counts.Get("by_class"), closure = (JObj)counts.Get("closure"),
                    warnings = ((List<object>)d.Get("warnings")).Count };
                foreach (object p in (List<object>)d.Get("problems")) s.problems.Add((string)p);
                result.kinds.Add(s);
                if (s.problems.Count > 0 && opt.failOnProblems)
                    throw new UxException("ux_level " + kind + ": " + PyRepr(s.problems.GetRange(0, Math.Min(5, s.problems.Count))));
                t0 = clock.Elapsed.TotalSeconds;
                work.WriteText(OutPath(kind), DumpsDocument(d, run.cleaner.repr));       // U.write_json(out_path(level, kind), d)
                result.secondsWrite += clock.Elapsed.TotalSeconds - t0;
                s.file = OutPath(kind);
                log?.Invoke("[ux_level] " + disc.name + " " + kind + ": " + s.entities + " entities " + UxJson.Dumps(s.by_class) + " closure " + UxJson.Dumps(s.closure) + " -> " + s.file);
            }
            result.seconds = clock.Elapsed.TotalSeconds;
            progress?.Invoke(1f, "level model written");
            return result;
        }

        // ------------------------------------------------------------------------------------------- test access
        /// The numbers behind the sky dome and underworld rules and the free-ride yaw, unrounded (compared
        /// bit for bit with the reference's sky_dome_facts / placed_top_y / terrain_floor): {floor_y, yaw_deg, entities:
        /// [[id, rad, el95, top, el95 with Math.Atan2]]} for every merged ModelRSData the policy keeps and whose surface is in the level.
        /// The fifth column is el95 with the runtime's Math.Atan2 in place of UxLevel.Atan2 (on the reference's machine that is the C
        /// library Python and numpy call: it shows that only arctan2's last bit can differ).
        internal static JObj Numerics(UxDiscLevel disc, CancellationToken cancel = default)
        {
            var run = OpenScene(disc, new UxLevelOptions(), cancel);
            ReadAssets(run, null);
            var rows = new List<(int index, IxAsset surface)>();
            for (int i = 0; i < run.merged.Count; i++)
            {
                var e = run.merged[i].entity;
                if (e.type != "ModelRSData" || Classify(e.type, e.NameValue, "sx").cls != "keep" || e.Matrix == null) continue;
                var a = e.props.Get("SurfaceAsset") is JObj sa ? run.ix.Get(sa.Get("asset"), "surface") : null;
                if (a != null) rows.Add((i, a));
            }
            var placed = new Placed[rows.Count]; var library = new Placed[rows.Count];
            Parallel.For(0, rows.Count, run.po, i =>
            {
                placed[i] = run.PlacedOf(rows[i].index, rows[i].surface, true);
                library[i] = run.PlacedOf(rows[i].index, rows[i].surface, true, true);
            });
            var list = new List<object>();
            for (int i = 0; i < rows.Count; i++) list.Add(new List<object> { run.merged[rows[i].index].entity.id, placed[i].rad, placed[i].el95, placed[i].top, library[i].el95 });
            return new JObj().Set("floor_y", run.TerrainFloor()).Set("yaw_deg", run.frStart?.Get("yaw_deg")).Set("entities", list);
        }
    }
}
