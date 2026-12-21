// MX vs ATV Untamed converter, the track builder: the port of the Python reference converter's ux_build_track.py (the Builder of the current
// stock-base sx builds, DESIGN 23) joined with ux_package.py (UxPackage.cs). One call converts one Untamed stadium into an OPEN REFLEX
// custom track folder: Beta_Sx_Track_Slot_1.dx9.{database,level,package,scene}, mod.ini, preview.png and sha256.txt (a freestyle arena:
// Beta_Fmx_Track_Slot_1, a free-ride track on the base's free-ride kit, without S8 and the race kit; its ramps: UxFreestyle; a national,
// DESIGN 24: Beta_Nat_Track_Slot_1 on the stock national NAT_Bedford, mod.ini kind 'national'; UxTrackOptions.PORTED_NATIONALS).
//   1. stages S1-S6 (UxLevel, UxTerrainStage, UxMeshes, UxCollision, UxMaterials, UxTextures) into the work store (the staging folder),
//      S7 UxEntities (+ a national's --reseat-on-ground / --prop-move) and S8 UxRace in memory, each with the build's options; a
//      national's race line tuned (RaceLineTuning: AI limits, window, no-respawn flags, finish pull, shortcut markers) for every later step
//   2. the stock level SX_FortDodge (a national: NAT_Bedford) from the player's Reflex library, reduced by UxBase.Prepare to the race /
//      free-ride kit
//   3. the combined-round parts: tuff blocks (UxTuff), EnduroCross water and its spray (UxWater; a national's river / lake: UxWater.BuildNat
//      with its clamped reflection cube), MassiveAd panels (UxAds), a national's backdrop (UxBackdrop), forest (UxForest) and flagger
//      (BaseFlagger), the jumbotron stills (UxScreens), the split gate (UxSplitGate), the freestyle ramp carriers (UxFreestyle)
//   4. the scene (GridResolution, DistanceFog values, the race kit moves, anchor moves, the 12 free-ride starts, a national's
//      --material-map and far tint, the dropped-material filter, a national's part look (UxPartLook hf / hf-blend), the template y offset),
//      the assets (clashes with the base, UX_ renames, terrain textures (UxDirtLook stock / nat; a national's DISP padded under the gate,
//      GatePad, and kept under the terrain parts, UxHfUnder; --hf-under-parts erase: + the bump eraser's assets and entities, UxHfEraser), the HF material, FrictionZones (fill / nat2), CameraFlash, the tdf), the prune of the base
//      package (UxBase.Closure), the slot rename and the four files
// Only the code path of the current builds is ported: kind sx, --base stock, the options of UxTrackOptions (the per-track values of the
// reference's commands files are UxTrackOptions.ForLevel), as of ux_build_track.py REFERENCE_TOOL_MD5 (the releases norton-v7 ...
// lincoln-v7: the water-glare round for the two arenas, ecWaterReflection, after the dirt-look rounds, DESIGN 23.10 / 23.11: the stock base's own dirt layers with generated DetailMask / ChromLum /
// TopDown maps, UxDirtLook, and the EnduroCross shore colour taken from that ground; dirtLook = "untamed" with ecWaterShore =
// "untamed" writes the releases before them, norton-v6 ... lincoln-v5). The Python records (build_info.json: assembly, rollout ...)
// are kept and written into the work store as build_info.json; nothing of them enters the four files.
// Package resources: the reference compresses with Microsoft's XMemCompress. Here a resource is written with UxLzxEncoder (LZX
// chunks the core and the client decode, the default), as stored chunks, or raw (no Compress element): UxTrackOptions.packing.
// The four files, mod.ini, preview.png and sha256.txt hold no time stamp, path or machine name; they depend on the disc, the library
// content and the options only (not on the thread count, nor on whether the library is an original install or the client's game files).
// System only, C# 9, .NET Standard 2.1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// The options of one track build: what the reference's command line gives ux_build_track.py (and ux_package.py).
    public sealed class UxTrackOptions
    {
        // ---- per track (the data table below)
        /// --type9 refuse | accept (S5: a type-9 frustum primitive written as the enclosing cylinder).
        public string type9 = "accept";
        /// --bale-trigger-move DX,DZ (S7), or null.
        public string baleTriggerMove;
        /// --bale-edge-clear FT (S8) and --bale-reseat FT (S7); 0 = off.
        public double baleEdgeClear, baleReseat;
        /// --split-gate template | untamed, --startgate-visual keep | hide.
        public string splitGate = "template", startgateVisual = "keep";
        /// --anchor-move NAME=dx,dy,dz, in command-line order.
        public string[] anchorMoves = new string[0];
        /// --reset-zone NAME=x,z;x,z;... (port addition, no reference counterpart), in command-line order: a polygon in world feet (x, z) whose
        /// FrictionZones cells (layer 0, 2 ft) are painted 7, the game's reset terrain (Player_CheckResetTerrain 0054f3e0): a rider whose bike
        /// is over it is reset onto the race line at the node he was last counted at, behind the cut. For the track cuts Untamed's own
        /// layout leaves open (UxResetZones).
        public string[] resetZones = new string[0];

        // ---- the same on every current build (the reference's defaults)
        public int slot = UxCommon.DefaultSlot;
        public string alpha = "eco_frond", blend = "keep", baleBase = "hay", staticPop = "all", gatePatch = "auto";
        public bool prelitOff, nrmOff, crowdOff, staticBales, dropGateTop, noCameraflash;
        public string crowdTier = "stock", groupNumber = "zero", hbFreeride = "drop", mipfilter = "linear", tdfPad = "zero", deckNorespawn = "engine";
        public string composite = "bake", literalAlbedo = "program", alphaSource = "program", diffusePick = "program", rigidModels = "static", popClip = "on";
        public string buried = "drop", frClearance = "strict", occMap = "contact", lappacing = "none", dropgateMaterials = "template";
        public string zones = "fill", baseScripts = "stock", baseCameraflash = "untamed", baseLayout = "neutral";
        /// --dirt-tint const | template and --hf-params today | base; null (the default) follows dirtLook as the reference does:
        /// 'stock' keeps the base HF material's own rut tint and detail tiling (template / base), 'untamed' writes the constants of
        /// the older builds (const / today). DirtTint / HfParams give the value a build uses.
        public string dirtTint, hfParams;
        public string DirtTint => dirtTint ?? (dirtLook == "stock" || dirtLook == "nat" ? "template" : "const");
        public string HfParams => hfParams ?? (dirtLook == "stock" || dirtLook == "nat" ? "base" : "today");
        public int[] zonesFill = { 2, 0, 0, 0 };
        public string bales = "tuff", tuffCollision = "stock", tuffWraps = "rule";
        public string ecWater = "on", ecWaterKitOrder = "first", ecWaterLook = "arena", ecWaterSplash = "on";
        /// --ec-water-shore (arena look only): 'ground' = the shore colour is a wet version of the built ground next to each pit
        /// (UxWater.GroundShore; the releases fairview-v6 / lincoln-v6), 'untamed' = the Untamed Color x 0.62 (fairview-v5 / lincoln-v5).
        public string ecWaterShore = "ground";
        /// --ec-water-reflection: 'dim' (the default; fairview-v7 / lincoln-v7) = the cube the water reflects is a copy of the level cube
        /// with the stadium lights capped (UxWater.ReflectionCube: no white bloom blobs on the water), 'nolights' = the lights
        /// in-painted, 'level' = the level cube itself (fairview-v6 / lincoln-v6).
        public string ecWaterReflection = "dim";
        /// --ec-water-depth: the cap in ft, or NaN for 'untamed'.
        public double ecWaterDepth = 1.25;
        public string screens = "stills", massiveAds = "keep";
        /// --dirt-look: 'stock' (the default; the releases norton-v7 ... lincoln-v6) = the base's own HF material and four detail
        /// textures with DetailMask / ChromLum / TopDown generated around our track (UxDirtLook); 'untamed' = the ground of every
        /// release up to norton-v6 / fairview-v5 / lincoln-v5 (Untamed's own tiling textures and masks, a neutral ChromLum).
        public string dirtLook = "stock";
        /// --ground-overlay: 'auto' (the default) = Untamed's painted ruts / jump-side dirt baked for the client's ground overlay on the
        /// levels UxGroundOverlay lists (every stadium; every national and freestyle world whose track material paints the dirt, by a
        /// multiply or by its own paint mode: all but Del Sol Freestyle), nothing elsewhere; 'none' = never.
        public string groundOverlay = "auto";
        public double screenLight = 0.9;
        public int texMax;

        // ---- nationals (DESIGN 24): the switches of the 12 finals. Parse(args, lv) sets the reference's implicit national defaults (base
        // NAT_Bedford, dirt look nat, backdrop terrain); every default below is the stadium value, so a stadium build is unchanged.
        /// A national's options (set by Parse(args, lv) / ForLevel); Record writes the national key set only then.
        public bool national;
        /// --base-level: the stock base (SX_FortDodge; NAT_Bedford for a national).
        public string baseLevel = UxBase.DEFAULT_STOCK_LEVEL;
        /// S1 --lod-models drop | top, --keep-far-scenery MODEL (argv order), --dress banners | fences (argv order).
        public string lodModels = "drop";
        public string[] keepFarScenery = new string[0], dress = new string[0];
        /// S1 --drop-model MODEL (argv order): every entity drawing that model is left out (rule '+dropmodel'). M14 follow-up: Split Oak's
        /// SO_sky_fog_fadeoff, Untamed's blended horizon fade ring (a textureless sky-shader program the converter draws opaque).
        public string[] dropModels = new string[0];
        /// S7 --render-only ID, --reseat-on-ground ID, --prop-move ID=dx,dy,dz (the raw arguments, argv order).
        public string[] renderOnly = new string[0], reseatOnGround = new string[0], propMove = new string[0];
        /// S8 --tdf-unlink-sections S (null = none), --intro-follow off | gate, --intro-yaw DEG, --intro-lift FT.
        public int[] tdfUnlinkSections;
        public string introFollow = "off";
        public double introYaw, introLift;
        /// race-line tuning (M6): --ai-limits off | auto and its rule / scale / a_lat / vn margin / overrides, --offtrack-window, --steep-norespawn
        /// (+ mode), --norespawn-nodes, --finish-respawn, --shortcut-markers (+ min gain), --tdf-edge-pull.
        public string aiLimits = "off", aiLimitsRule = "v4", steepNorespawnMode = "abs", finishRespawn = "off", shortcutMarkers = "off";
        public double aiLimitsScale = 1.0, shortcutMinGain = 100.0;
        /// --finish-respawn-runup FT (fix-pinelakes): FinishPull's anchor at least FT before the steep run (0 = off: the reference's anchor).
        public double finishRespawnRunup = 0.0;
        public double? aiLimitsAlat, aiLimitsVnMargin, offtrackWindow, steepNorespawn;
        public string[] aiLimitsOverride = new string[0], norespawnNodes = new string[0], tdfEdgePull = new string[0];
        /// combined round and scenery (M7, M8): --massive-ads-skip NAME (null = none), --ec-water nat and its --nat-water-*, --backdrop,
        /// --forest (+ species), --flagger, --far-tint (+ blend), --material-map, --glass-map, --level-env (+ hdr), --part-look,
        /// --hf-under-parts, --hf-gate-pad, --groove-auto, --ground-colour / -detail / -k, --lzx-core-safe (each LZX chunk re-checked by the reader, a failing one stored raw: UNTAMED_NATIONALS.md 3).
        public string[] massiveAdsSkip;
        public double? natWaterReach, hfGatePad, groundK;
        public string natWaterClip = "off", natWaterFar = "off";
        public bool natWaterDryCourse, grooveAuto, lzxCoreSafe;
        public string[] natWaterSeed = new string[0], natWaterSkip = new string[0], natWaterTilt = new string[0], materialMap = new string[0], farTintBlend = new string[0];
        /// --nat-water-mask ASSET (repeatable; issue #66): of the ground under this Untamed water asset's plane, only the cells its own
        /// description map marks as water are wet (UxWater.OwnValid): what lies under the plane behind a model (a dam) stays dry, as in Untamed.
        public string[] natWaterMask = new string[0];
        /// --nat-water-river ASSET (repeatable, with --ec-water nat; none by default, issue #65): an Untamed river (a water asset with a flow
        /// map and a description that holds heights, so its level follows its bed) converted as Untamed has it: its own plane, extents,
        /// flow map and description (UxWater.ReadUntamedRiver / WaterRiverPc), drawn by the engine's river programs, in place of one flat
        /// plane over a box and mask of ours.
        public string[] natWaterRiver = new string[0];
        /// --far-detail MATERIAL=TEXTURE@TILES (repeatable, with --far-tint auto; off by default): the far-scenery land material drawn with a
        /// tiled Untamed detail texture over its colour map (FarTint, FarDetailUv). Empty = the one FarGround texture, as before.
        public string[] farDetail = new string[0];
        /// --far-detail-centre (with --far-detail; off by default, issue #60): FarDetailUv shifts each far-scenery surface's tiled UV0 by the
        /// rounded middle of its far land range (one whole-tile shift per surface) instead of each group's floor: half the float16 value,
        /// half the rounding error, and the surface's groups meet exactly. Off = the floor of each group's minimum, byte for byte.
        public bool farDetailCentre;
        /// --far-detail-fade (with --far-detail; off by default, issue #67): Untamed's far land program lerps, by the vertex colour (R), from the
        /// ground's own look (weight 0) to the far land's (weight 1) over the far land's first row of triangles, which lies on the ground inside the
        /// world's edge (Clearwater: 0 from 100 ft inside the edge, 1 from 25 ft inside; the row's triangles reach from 200 ft inside to the edge).
        /// FarTint paints that fade into FarLight: every texel under a far land triangle of a detailed group whose vertices are not all at weight 1
        /// takes lerp(the part look's light map at the texel's place, its far light, the interpolated weight), and the uncovered texels beside them
        /// the same (two dilation passes, for the bilinear filter at the row's inner edge). Off = FarLight as before, byte for byte.
        public bool farDetailFade;
        /// --far-detail-planar MATERIAL (repeatable, with a --far-detail row for that material; off by default, issue #63): a far land material
        /// whose UV0 is a strip map of its own, not the land's planar map, drawn as the far land: FarDetailUv gives its groups the terrain's
        /// colour-map planar map of the drawn vertex (terrain.json, the 'base' texture's map; the model's own matrix, when it is not the identity, and
        /// the entity matrix: Copper Valley's far models have identity matrices of their own, Lakewood's a 1.07 scale) as their colour-map UV, and
        /// FarTint leaves them out of the land mean. Copper Valley's CR_RiverBedEOW
        /// fetches no UV: its vertex program maps every sampler through gWorldProjectionXZY (c39/c40; Reflex sets it to (1/E, 0, 0, .5),
        /// (0, 0, -1/E, .5), map0's form, and Untamed's ground program CR_Base fetches its colour map through it too), so the strip takes the
        /// colour map of the land around it. CR_Red_MesaInEOW draws CR_Red_Mesa at its UV0 (lerp 0.66) over CR_Base at a planar map of its own
        /// vertex program, (0.5 x + 0.5, 0.5 - 0.5 z) per ft: drawn as the land, an approximation (its red-only first texture drew it pure red).
        /// With every far land material planar (issue #64: Lakewood's Snow_edge fetches all its textures through gWorldProjectionXZY, its colour
        /// map LW_Base_wo_water at x 1 with WRAP, as the ground's LW_Base program fetches LW_Base) the land mean is taken at the planar map and
        /// the colour map may be another texture than the terrain's base (the planar map is the world's, not the texture's).
        /// Split Oak's SO_EoW (issue #65), the ground's own SO_Base program with a normal map, fetches no UV either: drawn the same way.
        /// Empty = every far land group on its own UV0, byte for byte.
        public string[] farDetailPlanar = new string[0];
        /// --part-own MATERIAL=TEXTURE[@W] | MATERIAL=none (repeatable, with --part-look hf / hf-blend on an all-mesh free ride world; off by default,
        /// issue #63): the texture of its own an Untamed terrain ground material is drawn with (UxPartLook.OwnTextures), instead of the terrain
        /// stage's pick (the first texture the world's main ground material does not use: on Copper Valley a ramp, Black2white_sharp /
        /// Black_2_white_sharp2, or the red-only detail CR_Base_Detail); none = no texture of its own (the dirt look). TEXTURE is drawn as its
        /// luminance at the grey mean (structure only: CR_Red_Mesa scaled per channel would clip 19 % of its texels and draw its bands from
        /// G/R 0.24 to 1.10, false colour on the light map's), W (0 < W <= 1, default 1) of its structure over the grey mean: the share of the
        /// texture's luminance spread Untamed's program carries to its output (CR_Red_Mesa: about 0.3, see the coyoteridge-fr row). Empty = the
        /// terrain stage's picks, byte for byte.
        /// MATERIAL=TEXTURE[@W]*R,G,B (issue #66): the texture's grey mean x (R, G, B), each in (0, 2]: the material's albedo over the ground's, per
        /// channel, where the light map does not carry the place's colour (Pine Lakes has no colour map: its light map is one ground colour, so its
        /// asphalt drew as the dirt around it; Untamed's programs draw it a neutral grey at 0.34 - 0.84 x the ground's luminance).
        public string[] partOwn = new string[0];
        /// --far-road MATERIAL=GAIN@VSCALE (one per build, with --far-tint auto; off by default, issue #60): a far-scenery road material drawn as
        /// Untamed's road shader draws its middle: the diffuse x GAIN (UXE_<short>_FarRoad = Template_Diffuse_AO [a GAIN grey, a copy of the diffuse])
        /// at UV0.v x VSCALE (FarTint, FarRoadUv). Empty = the road as the materials stage converted it.
        public string[] farRoad = new string[0];
        /// --far-mask MATERIAL=LOW/HIGH/BLUE@Y0:Y1 (one per build, with a --far-tint-blend row for MATERIAL; off by default, issue #66): the far
        /// land material's blend-row texture is an RGB mask, not a colour map, and FarTint composes the colour map from it as Untamed's far land
        /// program does (Pine Lakes' PL_LndMrk on PL_LndMrk_RGB): lerp(lerp(R, lerp(LOW, HIGH, h), G), BLUE, B) per texel, R a grey, LOW / HIGH /
        /// BLUE colours r,g,b in 0..255, h = sat((y - Y0) / (Y1 - Y0)) with y the far land's Untamed height at the texel (FarMask). The mask is
        /// read from the disc; the colour map is Untamed's albedo, so the far detail draws it at gain 1. Empty = the blend row's texture as the
        /// colour map, byte for byte.
        public string farMask;
        /// --uv-scale MATERIAL=SU,SV (repeatable, a free ride world; off by default, issue #64 finding 10): every scene group drawn with MATERIAL
        /// takes UV0 x (SU, SV), less the rounded middle of each surface's scaled range on an axis whose factor is not 1 (whole repeats: the
        /// float16 values stay small): Untamed's program fetches the texture at the mesh UV times a constant the stock templates do not carry
        /// (Lakewood's Railroad_Tracks_Ties: the ties' diffuse, alpha and normal map at (u, 2v), pc 8 add r6.z, r6.y, r6.y; drawn at (u, v)
        /// they lay half the ties along the railway). MaterialUvScale, after the dropped-material filter. Empty = every group's UV0 as converted.
        public string[] uvScale = new string[0];
        public string backdrop = "off", forest = "off", forestSpecies = "bedford", flagger = "off", farTint = "off", glassMap, levelEnv = "template", levelEnvHdr = "template";
        public string partLook = "source", hfUnderParts = "off", groundColour = "base", groundDetail = "bedford";
        /// --ruts off | bedford (the C# importer's own, UNTAMED_NATIONALS.md M14): Bedford's rut bump layers along the race line (UxRuts);
        /// Parse(args, lv) makes bedford every national's default (a row would turn it off with --ruts off; a freestyle world refuses it).
        public string ruts = "off";
        /// --lamp-glow off | untamed (UNTAMED_NATIONALS.md M14): Untamed's lamp programs (the floodlights' additive light beams and emissive
        /// bulbs) as Template_LightGlow materials the client draws with its light glow program 9 (UxMaterials.LampGlow); off: the beams are
        /// dropped, the bulbs lit white. Crawley Creek A / B (the night race).
        public string lampGlow = "off";

        // ---- how the port runs and writes (no Python counterpart)
        /// Package resources: 'lzx' (UxLzxEncoder: LZX chunks, the default), 'stored' (stored chunks, no padding) or 'raw' (no Compress
        /// element: the heap region is the resource).
        public string packing = "lzx";
        /// Worker threads of the stages and of the resource encoder (0 = one per processor). The outputs do not depend on it.
        public int threads;
        /// Stage outputs already in the work store are used when they were written for the same disc level, options and converter
        /// (build_stages.json); false runs every stage again.
        public bool reuseStages;
        /// The date in mod.ini's description (ux_package: time.strftime('%Y-%m-%d')); null leaves it out, so the file never depends on
        /// the clock.
        public string date;
        /// mod.ini author.
        public string author = UxPackage.AUTHOR;
        /// The path text of the records (build_info.json); never used to read a file.
        public UxPaths paths;
        /// Also write the release-form checks' re-read of the four files (UxPackage.Rules); a failure throws.
        public bool check = true;
        /// GC.Collect() at every step boundary (about 20 collections per track): bounds the peak memory of an import.
        public bool collect = true;

        /// The reference's build of each track (work/combined/commands.json 2026-11-11, the 12 stadiums): level -> the options that
        /// differ from the defaults above.
        public static readonly KeyValuePair<string, string[]>[] Table = UxCommon.WithFrRutVariantsOf(new[]       // (+ the dormant rut variants of the nine: their mesh row's options, as delsol-fr-ruts has delsol-fr-mesh's)
        {
            Row("Norton_STADIUM", "--anchor-move", "Anchor_30SecGirl_CameraHound10=1.182,0.148,-1.29", "--anchor-move", "Anchor_StartLine=0.0,7.5,0.0", "--anchor-move", "Anchor_WinFinish=0.0,20.5,0.0"),
            Row("Capital_City_STADIUM", "--bale-edge-clear", "4", "--anchor-move", "Anchor_LoseWalk_PlayerCC11=-0.428,-0.003,-1.175", "--anchor-move", "Anchor_StartLine=0.0,7.75,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,19.25,0.0"),
            Row("Columbus_STADIUM", "--bale-edge-clear", "4", "--anchor-move", "Anchor_LoseWalk_PlayerCC4=-1.028,-0.024,-4.637", "--anchor-move", "Anchor_StartLine=0.0,7.5,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,20.5,0.0"),
            Row("Denton_STADIUM", "--bale-trigger-move", "0,413.31", "--bale-edge-clear", "4", "--bale-reseat", "6", "--anchor-move", "Anchor_StartLine=0.0,3.25,0.0",
                "--anchor-move", "Anchor_LoseWalk=0.0,6.25,0.0", "--anchor-move", "Anchor_WinFinish=0.0,18.5,0.0"),
            Row("HarrisPark_STADIUM", "--anchor-move", "Anchor_Intro=0.0,31.25,0.0", "--anchor-move", "Anchor_StartLine=0.0,7.5,0.0", "--anchor-move", "Anchor_WinFinish=0.0,18.5,0.0"),
            Row("Foothills_STADIUM", "--split-gate", "untamed", "--startgate-visual", "hide", "--anchor-move", "Anchor_StartLine=0.0,7.25,0.0", "--anchor-move", "Anchor_WinFinish=0.0,21.0,0.0"),
            Row("WestStone_STADIUM", "--anchor-move", "Anchor_LoseWalk_PlayerCC8=1.0,-0.0,0.0", "--anchor-move", "Anchor_LoseWalk_PlayerCC9=3.0,-0.001,0.0",
                "--anchor-move", "Anchor_LoseWalk_PlayerFinished6=-0.482,0.0,0.575", "--anchor-move", "Anchor_LoseWalk_PlayerFinished8=-0.887,0.0,0.462",
                "--anchor-move", "Anchor_Intro=0.0,6.5,0.0", "--anchor-move", "Anchor_StartLine=0.0,7.25,0.0", "--anchor-move", "Anchor_WinFinish=0.0,20.5,0.0"),
            Row("Jefferson_STADIUM", "--anchor-move", "Anchor_LoseWalk_PlayerCC10=1.133,-0.0,0.528", "--anchor-move", "Anchor_LoseWalk_PlayerFinished10=5.312,-0.0,2.2",
                "--anchor-move", "Anchor_StartLine=0.0,7.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,10.25,0.0", "--anchor-move", "Anchor_WinFinish=0.0,21.75,0.0"),
            Row("Wilford_STADIUM", "--anchor-move", "Anchor_StartLine_CardGirl=0.196,-0.001,2.241", "--anchor-move", "Anchor_StartLine=0.0,7.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,7.25,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,21.0,0.0", "--bale-edge-clear", "4"),
            Row("BridgePort_STADIUM", "--anchor-move", "Anchor_LoseWalk_PlayerFinished8=-2.107,0.408,1.768", "--anchor-move", "Anchor_LoseWalk_PlayerFinished9=1.0,-0.14,0.0",
                "--anchor-move", "Anchor_Intro=0.0,49.5,0.0", "--anchor-move", "Anchor_StartLine=0.0,7.25,0.0", "--anchor-move", "Anchor_WinFinish=0.0,20.0,0.0"),
            Row("Fairview_STADIUM", "--anchor-move", "Anchor_30SecGirl_CameraHound07=0.75,0.003,0.0", "--anchor-move", "Anchor_LoseWalk_PlayerCC6=4.75,-0.042,0.0",
                "--anchor-move", "Anchor_LoseWalk_PlayerCC8=-1.644,-1.476,0.599", "--anchor-move", "Anchor_LoseWalk_PlayerFinished4=-1.998,-1.109,0.087",
                "--anchor-move", "Anchor_LoseWalk_PlayerFinished7=-1.192,0.013,0.376", "--anchor-move", "Anchor_LoseWalk_PlayerFinished8=0.259,-0.127,0.966",
                "--anchor-move", "Anchor_LoseWalk_PlayerFinished9=-1.848,-0.267,0.765", "--anchor-move", "Anchor_StartLine_CardGirl=2.0,0.144,0.0",
                "--anchor-move", "Anchor_StartLine=0.0,7.75,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,7.0,0.0", "--anchor-move", "Anchor_WinFinish=0.0,17.0,0.0",
                // two cuts Untamed's layout leaves open, ridden on the leaderboards (UxResetZones: how the polygons were placed)
                "--reset-zone", UxResetZones.FairviewTopStraight, "--reset-zone", UxResetZones.FairviewBowl),
            Row("Lincoln_STADIUM", "--anchor-move", "Anchor_30SecGirl_CameraHound05=3.289,-0.559,-1.197", "--anchor-move", "Anchor_30SecGirl_CameraHound09=-0.732,-0.006,0.162",
                "--anchor-move", "Anchor_StartLine=0.0,3.75,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,1.75,0.0", "--anchor-move", "Anchor_WinFinish=0.0,20.5,0.0",
                // the border log left of the log whoops, ridden on the leaderboards to skip them (UxResetZones)
                "--reset-zone", UxResetZones.LincolnLogWhoops),
            // the Minimoto stadiums (work/minimoto/commands.json 2026-11-12)
            Row("Dyson_STADIUM", "--anchor-move", "Anchor_Intro=0.0,6.5,0.0", "--anchor-move", "Anchor_StartLine=0.0,7.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,6.75,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,19.25,0.0"),
            Row("Edgewater_STADIUM", "--anchor-move", "Anchor_LoseWalk_PlayerCC10=2.182,0.0,1.674", "--anchor-move", "Anchor_StartLine=0.0,7.25,0.0",
                "--anchor-move", "Anchor_LoseWalk=0.0,11.25,0.0", "--anchor-move", "Anchor_WinFinish=0.0,19.75,0.0"),
            // the freestyle arenas (work/freestyle/commands-v3.json): the defaults only (no anchors in the free-ride kit)
            Row("RBWCenter_STADIUM"), Row("Southbend_STADIUM"), Row("THQSpectrum_STADIUM"), Row("WestLake_STADIUM"),
            // the nationals (DESIGN 24; UNTAMED_NATIONALS.md 3): the final builds' command lines (build/<release>/build_info.json argv), keyed
            // by LevelKey (the disc name; the B lines by short name). Parse(args, lv) adds the implicit national defaults.
            // sutherlin-v7
            Row("Sutherlin_Valley_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-clip", "lower", "--nat-water-far", "on",
                "--ec-water-reflection", "clamp", "--massive-ads-skip", "Sutherlin_AD_4", "--tdf-unlink-sections", "2", "--bale-edge-clear", "4", "--forest", "bedford3",
                "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--flagger", "base1", "--intro-follow", "gate", "--intro-yaw", "333",
                "--intro-lift", "-43", "--backdrop", "terrain3", "--keep-far-scenery", "SV_EoW_01", "--keep-far-scenery", "SV_EoW_04", "--far-tint", "auto",
                "--far-tint-blend", "SV_LndMrk03=sv_dirt02", "--render-only", "5059536", "--reseat-on-ground", "5059540", "--prop-move", "4774290=-0.33,0.0,-1.97",
                "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--ai-limits-alat", "75", "--ai-limits-override", "26:0-2=44", "--ai-limits-override", "3:50-58=40", "--ai-limits-override", "4:0-27=40",
                "--ai-limits-override", "4:172-183=50", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill",
                "--norespawn-nodes", "26:2-3", "--norespawn-nodes", "4:139", "--finish-respawn", "pull", "--shortcut-markers", "auto",
                "--anchor-move", "Anchor_LoseWalk=0.0,2.0,0.0", "--anchor-move", "Anchor_WinFinish=0.0,1.5,0.0", "--dress", "banners"),
            // clearwater-v6 + --hf-under-parts erase (the importer's own, M13)
            Row("Clearwater_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course",
                "--nat-water-seed", "CW_Lake=3326,-1006", "--nat-water-seed", "CW_Lake=1126,1154", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4",
                "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--flagger", "base1", "--intro-follow", "gate",
                "--intro-yaw", "150", "--backdrop", "terrain3", "--keep-far-scenery", "CW_EOW_1", "--keep-far-scenery", "CW_EOW_2", "--keep-far-scenery", "CW_EOW_3",
                "--keep-far-scenery", "CW_EOW_4", "--far-tint", "auto", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--render-only", "5059118", "--anchor-move", "Anchor_LoseWalk=0.0,2.0,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,1.5,0.0", "--anchor-move", "Anchor_30SecGirl_CameraHound11=0.0,0.69,-1.5", "--ai-limits", "auto",
                "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58",
                "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--tdf-edge-pull", "2:92-112:R=30",
                "--ai-limits-override", "2:212-228=50", "--ai-limits-override", "2:320-330=45", "--intro-lift", "-30", "--hf-gate-pad", "0.0", "--dress", "banners",
                "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase"),
            // coyoteridge-v6 + --hf-under-parts erase (the importer's own, M13)
            Row("CoyoteRidge_WORLD", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake",
                "--lod-models", "top", "--zones", "nat2", "--flagger", "base1", "--intro-follow", "gate", "--intro-yaw", "300", "--intro-lift", "-20",
                "--backdrop", "terrain3", "--keep-far-scenery", "CR_EoW_1", "--keep-far-scenery", "CR_EoW_2", "--keep-far-scenery", "CR_EoW_3",
                "--keep-far-scenery", "CR_EoW_4", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--anchor-move", "Anchor_LoseWalk=0.0,2.0,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,1.5,0.0", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60",
                "--tdf-edge-pull", "27:36-48:L=12", "--tdf-edge-pull", "27:131-137:R=12", "--ai-limits-override", "27:80-92=40", "--dress", "banners", "--dress", "fences",
                "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--ground-colour", "untamed", "--part-look", "hf", "--hf-under-parts", "erase"),
            // crawley-v6 + --hf-under-parts erase (the importer's own, M13) + --lamp-glow untamed (M14)
            Row("Crawley_Creek_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower",
                "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--intro-follow", "gate", "--intro-lift", "15", "--backdrop", "terrain3", "--keep-far-scenery", "CRAW_EoW_1", "--keep-far-scenery", "CRAW_EoW_2",
                "--keep-far-scenery", "CRAW_EoW_3", "--keep-far-scenery", "CRAW_EoW_4", "--far-tint", "auto",
                "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "CRAW_RV_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_01=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "Craw_Glass_02=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02a=Nat_Sw_DeckBuilding_Glass",
                "--anchor-move", "Anchor_WinFinish=0.0,2.5,0.0", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--ai-limits-override", "1:158-161=45", "--ai-limits-override", "2:26-29=40", "--ai-limits-override", "2:18-25=45", "--ai-limits-override", "1:207-219=55",
                "--ai-limits-override", "1:229-238=40", "--ai-limits-override", "2:8-12=45", "--offtrack-window", "150", "--steep-norespawn", "0.58",
                "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--norespawn-nodes", "2:27-29", "--dress", "banners",
                "--level-env", "untamed", "--level-env-hdr", "SX_FortDodge", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase",
                "--lamp-glow", "untamed"),
            // crawleyb-v5 + --hf-under-parts erase (the importer's own, M13) + --lamp-glow untamed (M14)
            Row("crawleyb", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower",
                "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--intro-follow", "gate", "--intro-lift", "15", "--backdrop", "terrain3", "--keep-far-scenery", "CRAW_EoW_1", "--keep-far-scenery", "CRAW_EoW_2",
                "--keep-far-scenery", "CRAW_EoW_3", "--keep-far-scenery", "CRAW_EoW_4", "--far-tint", "auto",
                "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "CRAW_RV_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_01=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "Craw_Glass_02=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02a=Nat_Sw_DeckBuilding_Glass",
                "--anchor-move", "Anchor_WinFinish=0.0,2.5,0.0", "--massive-ads-skip", "CrawleyCreek_AD_2", "--ai-limits", "auto", "--ai-limits-rule", "v5",
                "--ai-limits-vn-margin", "1.0", "--ai-limits-override", "1:214-219=45", "--ai-limits-override", "1:158-161=38", "--ai-limits-override", "10:240-247=38",
                "--ai-limits-override", "10:0-4=32", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill",
                "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--norespawn-nodes", "2:27-29", "--norespawn-nodes", "10:217-222",
                "--ai-limits-override", "2:18-25=45", "--ai-limits-override", "2:26-29=40", "--ai-limits-override", "2:8-12=45", "--ai-limits-override", "1:207-219=50",
                "--dress", "banners", "--level-env", "untamed", "--level-env-hdr", "SX_FortDodge", "--forest-species", "stock", "--groove-auto", "--lzx-core-safe",
                "--part-look", "hf", "--hf-under-parts", "erase", "--lamp-glow", "untamed"),
            // delsol-v8 with --hf-under-parts erase (the reference's delsol-v8 takes client; the C# importer's Del Sol is its own from here)
            Row("DelSol_World", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake",
                "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--anchor-move", "Anchor_LoseWalk=0.0,3.5,0.0",
                "--anchor-move", "Anchor_WinFinish=0.0,2.6,0.0", "--tdf-edge-pull", "1:0-0:L=10", "--ai-limits", "auto", "--ai-limits-rule", "v5",
                "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--ai-limits-override", "0:188-193=55", "--ai-limits-override", "0:258-265=65",
                "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60",
                "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4",
                "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--intro-yaw", "45", "--intro-lift", "-45", "--dress", "banners", "--level-env", "untamed",
                "--forest-species", "stock", "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "erase"),
            // greenfield-v5 + --hf-under-parts erase (the importer's own, M13)
            Row("Greenfield_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower",
                "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--anchor-move", "Anchor_WinFinish=0.0,1.5,0.0", "--ai-limits", "auto",
                "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-override", "1:168-182=50", "--ai-limits-override", "1:252-280=40",
                "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--norespawn-nodes", "1:310", "--finish-respawn", "pull",
                "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "GF_EoW_1", "--keep-far-scenery", "GF_EoW_2",
                "--keep-far-scenery", "GF_EoW_3", "--keep-far-scenery", "GF_EoW_4", "--far-tint", "auto", "--far-tint-blend", "GF_LndMrk01=gf_fieldcutdry",
                "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase"),
            // kittery-v5 + --hf-under-parts erase (the importer's own, M13)
            Row("Kittery_Point_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "7000", "--nat-water-dry-course", "--nat-water-clip", "lower",
                "--nat-water-far", "on", "--nat-water-tilt", "KP_OceanMain=10", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3",
                "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--flagger", "base1", "--intro-follow", "gate", "--backdrop", "terrain3",
                "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass",
                "--anchor-move", "Anchor_WinFinish=0.0,1.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,5.0,0.0", "--ai-limits", "auto", "--ai-limits-rule", "v5",
                "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--ai-limits-override", "2:172-183=60", "--ai-limits-override", "2:104-113=50",
                "--ai-limits-override", "2:422-429=55", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill",
                "--shortcut-markers", "auto", "--norespawn-nodes", "2:104-105", "--norespawn-nodes", "2:234-235", "--norespawn-nodes", "2:85-85",
                "--keep-far-scenery", "KP_EoW_1", "--keep-far-scenery", "KP_EoW_2", "--keep-far-scenery", "KP_EoW_3", "--keep-far-scenery", "KP_EoW_4",
                "--far-tint", "auto", "--far-tint-blend", "KP_Lndmrk01=kp_lndmrk01", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase"),
            // lakewood-v5 + --hf-under-parts erase (the importer's own, M13)
            Row("Lakewood_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower",
                "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--intro-follow", "gate", "--intro-yaw", "315", "--intro-lift", "-38", "--backdrop", "terrain3", "--keep-far-scenery", "LW_EoW_1",
                "--keep-far-scenery", "LW_EoW_2", "--keep-far-scenery", "LW_EoW_3", "--keep-far-scenery", "LW_EoW_4",
                "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass",
                "--anchor-move", "Anchor_WinFinish=0.0,1.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,4.5,0.0",
                "--anchor-move", "Anchor_LoseWalk_PlayerCC4=-3.7,-0.93,-7.1", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--ai-limits-override", "0:14-30=45", "--ai-limits-override", "0:39-44=55", "--ai-limits-override", "0:195-203=40", "--ai-limits-override", "0:340-358=40",
                "--ai-limits-override", "0:146-156=40", "--ai-limits-override", "0:404-411=45", "--offtrack-window", "150", "--steep-norespawn", "0.58",
                "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--finish-respawn", "pull", "--dress", "banners", "--level-env", "untamed",
                "--part-look", "hf", "--hf-under-parts", "erase"),
            // pinelakes-v6 + --hf-under-parts erase (the importer's own, M13)
            Row("PineLakes_WORLD", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower",
                "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--flagger", "base1", "--intro-follow", "gate", "--intro-yaw", "165", "--intro-lift", "-20", "--backdrop", "terrain3",
                "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass",
                "--anchor-move", "Anchor_WinFinish=0.0,3.0,0.0", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--ai-limits-override", "2:296-337=50", "--ai-limits-override", "2:426-450=45", "--ai-limits-override", "2:588-600=45", "--offtrack-window", "150",
                "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60",
                "--norespawn-nodes", "2:497-499", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3",
                "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed",
                "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase"),
            // splitoak-v6 + --hf-under-parts erase (the importer's own, M13) + --drop-model SO_sky_fog_fadeoff (M14 follow-up: the grey-blue horizon band)
            Row("Split_Oak_WORLD", "--type9", "accept", "--ec-water", "off", "--bale-reseat", "6", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top",
                "--zones", "nat2", "--flagger", "base1", "--intro-follow", "gate", "--backdrop", "terrain3", "--drop-model", "SO_sky_fog_fadeoff", "--keep-far-scenery", "SO_EoW_1",
                "--keep-far-scenery", "SO_EoW_2", "--keep-far-scenery", "SO_EoW_3", "--keep-far-scenery", "SO_EoW_4", "--far-tint", "auto",
                "--anchor-move", "Anchor_WinFinish=0.0,2.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,4.0,0.0",
                "--anchor-move", "Anchor_LoseWalk_PlayerFinished11=-6.7,0.0,-4.4", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto",
                "--finish-respawn", "pull-anchor", "--ai-limits-override", "6:5-12=55", "--ai-limits-override", "5:19-25=50", "--ai-limits-override", "5:33-38=45",
                "--ai-limits-override", "0:8-15=60", "--ai-limits-override", "6:3-13=45", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase"),
            // splitoakb-v7 + --hf-under-parts erase (the importer's own, M13) + --drop-model SO_sky_fog_fadeoff (M14 follow-up: the grey-blue horizon band)
            Row("splitoakb", "--type9", "accept", "--ec-water", "off", "--bale-reseat", "6", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top",
                "--zones", "nat2", "--flagger", "base1", "--intro-follow", "gate", "--backdrop", "terrain3", "--drop-model", "SO_sky_fog_fadeoff", "--keep-far-scenery", "SO_EoW_1",
                "--keep-far-scenery", "SO_EoW_2", "--keep-far-scenery", "SO_EoW_3", "--keep-far-scenery", "SO_EoW_4", "--far-tint", "auto",
                "--anchor-move", "Anchor_WinFinish=0.0,2.5,0.0", "--anchor-move", "Anchor_LoseWalk=0.0,4.0,0.0",
                "--anchor-move", "Anchor_LoseWalk_PlayerFinished11=-6.7,0.0,-4.4", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0",
                "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto",
                "--finish-respawn", "pull-anchor", "--ai-limits-override", "3:4-11=55", "--ai-limits-override", "2:19-25=50", "--ai-limits-override", "2:33-38=45",
                "--ai-limits-override", "2:139-149=50", "--ai-limits-override", "3:54-57=55", "--ai-limits-override", "0:8-15=60", "--ai-limits-override", "3:2-12=45",
                "--ai-limits-override", "3:48-58=40", "--ai-limits-override", "1:33-42=45", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase"),
            // the outdoor freestyle worlds (UNTAMED_FMX_OUTDOOR.md): each national's options without the race-only ones and the national-course
            // entity fixes, keyed by short name (the reference's build/<short>-fmx-v1 argv). Parse(args, lv) adds the implicit world defaults.
            // sutherlin-fmx-v1
            Row("sutherlin-fmx", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-clip", "lower", "--nat-water-far", "on",
                "--ec-water-reflection", "clamp", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3",
                "--keep-far-scenery", "SV_EoW_01", "--keep-far-scenery", "SV_EoW_04", "--far-tint", "auto", "--far-tint-blend", "SV_LndMrk03=sv_dirt02",
                "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--hf-under-parts", "erase"),
            // clearwater-fmx-v1 (the lake seeds moved into the world's frame: + FrameDelta (-2532, -1602); the national's seeds 3326,-1006 / 1126,1154)
            Row("clearwater-fmx", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course",
                "--nat-water-seed", "CW_Lake=794,-2608", "--nat-water-seed", "CW_Lake=-1406,-448", "--ec-water-reflection", "clamp", "--forest", "bedford3",
                "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--keep-far-scenery", "CW_EOW_1", "--keep-far-scenery", "CW_EOW_2",
                "--keep-far-scenery", "CW_EOW_3", "--keep-far-scenery", "CW_EOW_4", "--far-tint", "auto", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--render-only", "5059118", "--dress", "banners", "--level-env", "untamed",
                "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase"),
            // delsol-fmx-v1
            Row("delsol-fmx", "--type9", "accept", "--ec-water", "off", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass",
                "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4",
                "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "erase"),
            // Del Sol Free Ride (UNTAMED_FREERIDE.md): the whole world at 2 ft, Del Sol Freestyle's options
            // Del Sol Free Ride with the heightfield on the course material only (UxCommon.FrCourseWorlds, plan-option3 seam test): the hybrid's options
            // (the three Del Sol free ride rows had --render-only 4018458 / 5068534: the national sub-scene's two PicnicTable physics props at
            // (-2048, 1709) and (-2062, 1693), whose collision the collision stage refused (PicnicTableColf: a kind-0 mesh on a dynamic body,
            // not convex, so no box fit) and which were therefore drawn without it; the option only told the ridable check so. Since issue #58
            // UxCollision.STACK_FIT fits that mesh as two stacked boxes and the tables are physics props like the diner's three: no option.)
            Row("delsol-fr-course", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass",
                "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4",
                "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "erase", "--far-detail", "DS_EoW=ds_ntd01@33"),
            // Del Sol Free Ride, the rut world (UxCommon.FrRutWorlds): the mesh row's options; the course surface rides on the shipped ground grid
            Row("delsol-fr-ruts", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass",
                "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4",
                "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--far-detail", "DS_EoW=ds_ntd01@33", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "off"),
            // Del Sol Free Ride with its whole ground as mesh (UxCommon.FrMeshWorlds): delsol-fr's options; no heightfield under the parts
            Row("delsol-fr-mesh", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass",
                "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4",
                "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--far-detail", "DS_EoW=ds_ntd01@33", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock",
                "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "off"),
            // Sutherlin Valley Free Ride, all mesh (UxCommon.FrMeshWorlds): Sutherlin Valley Freestyle's options (+ the national's render-only and ad skip: its course is merged too; the canoes' dynamic collision does not convert), part look hf; no race options, no heightfield under the parts;
            // Untamed's own sky, light and water cube and the stock tree species, as on every other free ride world (issue #61: the row was copied from sutherlin-fmx's, which has neither,
            // so it drew the template's Bedford sky and light; Sutherlin is the light's calibration level, UxSkyEnv.CAL_LEVEL, so its rig keeps the template's brightness with Untamed's sun and colours)
            // every MassiveAd panel (2026-12-15, the owner: one to one with Untamed's free ride): no --massive-ads-skip Sutherlin_AD_4 as on the national, whose billboard localBillboard_4 (5059540, Base) stood without its ad
            // its ranch fences (Untamed's 168 BreakableFencePost and 233 BreakableFenceSupport pieces: no Reflex type) drawn as static, draw-only models, as Copper Valley's (--dress fences, issue #61)
            Row("sutherlin-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-clip", "lower", "--nat-water-far", "on", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--keep-far-scenery", "SV_EoW_01", "--keep-far-scenery", "SV_EoW_04", "--far-tint", "auto", "--far-tint-blend", "SV_LndMrk03=sv_dirt02", "--render-only", "5059536", "--render-only", "3683945", "--render-only", "3683946", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--material-map", "LogTruckAB_Windows=Nat_Sw_DeckBuilding_Glass", "--material-map", "LogTruckCWindows=Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--dress", "fences", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf",
                "--hf-under-parts", "off"),
            // Clearwater Free Ride, all mesh (UxCommon.FrMeshWorlds): Clearwater Freestyle's options; the lake seeds in the world frame (the national's 3326,-1006 / 1126,1154 + FrameDelta (-2106, 267)); (until UxBuildTrack/12 two event-only Portajohns were render only; they are not in Untamed's free ride: UxFrDress.Skip); Billboard03 (5059118) keeps its collision (issue #67: the national's --render-only 5059118 is an AI-race fix, an AI racer hit it in the reference's AI sweep, work/nationals/clearwater.md #48, its origin 48 ft beside the race line; a free ride world keeps Untamed's solid billboard, as Billboards 01, 02 and 04 keep theirs (02 and 04 stand 27 and 59 ft from riding lines): its localBillboard_comp matches its model); the alligator enclosure's fence (22 breakable posts + 20 boards of ChampionshipFreestyle, one 237 ft run at x 1806..1923, z 1326..1532, 337 ft from the nearest riding line) drawn as dressing without collision (--dress fences, issue #67); no race options, no heightfield under the parts
            // edge hills (issue #67): the far land CW_EOW_1..4 is drawn with CW_EOW and, on its first 1,000 ft past the north half of the edge, CW_EOW02;
            // both programs lerp by the vertex colour (R: 0 from 100 ft inside the edge, 1 from 25 ft inside) from the ground's look (CW_Base at UV1 = the
            // world's planar map, under SO_Dirt01 x 150 and CW_NtD_Base x 50) to the far land's: the colour map CW_EOW at UV0 (a planar map of its own,
            // 19,900 ft across) under the same grain at the world's planar map; they were CW_NtD_Base, the x 50 grain multiplier (grey 0.88), stretched
            // once over the far land and darkened to 0.12, and on CW_EOW02 as it is (0.86 grey, 8 x the ground's light at the north edge); the grain at
            // UV0 x 144 = Untamed's x 50 of the world (138 ft). The far land now meets the ground at the east, south and west edges within 2 - 6 % in
            // light; on the north 2.5 x (CW_EOW's chalk band, 1.9 x CW_Base there in Untamed too, which hides it by the vertex-colour fade); the fade
            // painted into FarLight (--far-detail-fade): the far land's inner row, which lies on the ground from 200 ft inside the edge, now starts
            // with the ground's light and reaches the far land's at 25 ft inside, as Untamed draws it
            // the ground (issue #67): the chalk-pit walls CW_Rock_Walls (a colour-map rock material with a vertex weight) whole on the light map with their
            // rock's structure (--part-look hf-blend; with hf 3,082 of their 13,718 triangles took the dirt look and the rest the raw CW_PitRock at 1.7 x
            // the light of the dirt around them, now 1.07 x); the dirt road CW_Dirt_Road on its own CW_DirtRoad (the terrain stage's pick, the 256 x 16 ramp
            // Black2white_sharp that Untamed reads by a computed coordinate, drew half of its 5,408 triangles near black)
            // water (issue #67): no dry course (the free ride line crosses the lake on the span bridge and fords its narrows, so the rule dropped the whole
            // lake: 0 of its 78,642 wet cells kept); the two seeds keep the lake's basin (69,725 wet cells, 74,455 with the shore ring; the national keeps
            // 75,165) and leave out the box's 16 other hollows under the plane (8,917 cells: the chalk pit, the low ground beside the swamp, the north-west
            // hollows); the swamp, the pond and the alligator pool keep every component (no seeds: Untamed's own swamp map marks them water)
            Row("clearwater-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-seed", "CW_Lake=1220,-739", "--nat-water-seed", "CW_Lake=-980,1421", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--keep-far-scenery", "CW_EOW_1", "--keep-far-scenery", "CW_EOW_2", "--keep-far-scenery", "CW_EOW_3", "--keep-far-scenery", "CW_EOW_4", "--far-tint", "auto", "--far-tint-blend", "CW_EOW=cw_eow", "--far-detail", "CW_EOW=cw_ntd_base@144", "--far-tint-blend", "CW_EOW02=cw_eow", "--far-detail", "CW_EOW02=cw_ntd_base@144", "--far-detail-centre", "--far-detail-fade", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--dress", "fences", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf-blend", "--part-own", "CW_Dirt_Road=cw_dirtroad",
                "--hf-under-parts", "off"),
            // Copper Valley Free Ride, all mesh (UxCommon.FrMeshWorlds): Copper Valley Freestyle's options; no race options, no heightfield under the parts;
            // edge hills (issue #63): the far land CR_EoW_1..4 is drawn with CR_BaseEOW, whose pixel shader samples the colour map CR_Base at UV0 x 1
            // (UV0 = the terrain's planar map) and the grey CR_AlpDirt at UV0 x 50 (faded in by 700 ft; x 200 fades out by 800 ft): it was CR_AlpDirt
            // stretched once over 5,760 ft (grey 0.57, 2.6 x the ground's luminance at the edge); the rim blend models CR_EoWBlender_1..4 stay dropped
            // (CR_BaseEOWAlpha's alpha is the vertex colour, which no stock template reads; the ground and the far land now draw the same colour map
            // x gain at the edge, within 1 %); the river and the red mesa strips leaving the world on the west (CR_RiverBedEOW, CR_Red_MesaInEOW) are
            // drawn as the far land on the world's planar colour map (--far-detail-planar: the river strip's program fetches every texture through
            // gWorldProjectionXZY, not at its UV0; the mesa strip's is mostly CR_Red_Mesa at its UV0, so the land is an approximation there): they were
            // a stretched rock texture at 1.9 x the land's luminance and a red-only face, G = B = 0; the river strip now meets the ground at the west
            // edge within 2 % in light; CR_RoadEOW keeps its asphalt (1.15 x the land's luminance);
            // the ground's textures of their own (issue #63): the red mesas and the arch on CR_Red_Mesa at 0.3 (the stage's pick CR_Base_Detail is red
            // only, G = B = 0: they drew pure red; Untamed's mesa programs lerp CR_Red_Mesa in at 0.66, multiply that by 0.5 + 0.6 (CR_Base_Detail.r - 0.5)
            // at UV0 x 4 and lerp it 50 % toward (0.208, 0.157, 0.118): their output's luminance spread is std/mean 0.24, which W 0.3 draws; 0.66 drew
            // 0.53; the far mesa strip past the west edge meets them within 3 % in light), the national's CR_Nat on the dirt look (its pick Black2white_sharp
            // is a 256 x 16 ramp: half its area drew black), the road on CR_RoadAsphalt (its pick, the ramp Black_2_white_sharp2, drew it near black)
            Row("coyoteridge-fr", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--keep-far-scenery", "CR_EoW_1", "--keep-far-scenery", "CR_EoW_2", "--keep-far-scenery", "CR_EoW_3", "--keep-far-scenery", "CR_EoW_4", "--far-tint", "auto", "--far-tint-blend", "CR_BaseEOW=cr_base", "--far-detail", "CR_BaseEOW=cr_alpdirt@50", "--far-detail-centre",
                "--far-tint-blend", "CR_RiverBedEOW=cr_base", "--far-detail", "CR_RiverBedEOW=cr_alpdirt@50", "--far-detail-planar", "CR_RiverBedEOW",
                "--far-tint-blend", "CR_Red_MesaInEOW=cr_base", "--far-detail", "CR_Red_MesaInEOW=cr_alpdirt@50", "--far-detail-planar", "CR_Red_MesaInEOW",
                "--part-own", "CR_Red_Mesa=cr_red_mesa@0.3", "--part-own", "CR_Red_MesaIn=cr_red_mesa@0.3", "--part-own", "CR_Arch=cr_red_mesa@0.3", "--part-own", "CR_Nat=none",
                "--part-own", "CR_RoadPavement=cr_roadasphalt", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--dress", "fences", "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--ground-colour", "untamed", "--part-look", "hf",
                "--hf-under-parts", "off"),
            // Crawley Creek Free Ride, all mesh (UxCommon.FrMeshWorlds): the national's scenery options (no freestyle world); no race options, no heightfield under the parts;
            // no dry course (issue #59: the free ride line fords the creek, so the national's rule dropped the whole creek); CRAW_Pond01 left out (Untamed describes 14 hatchery raceways at
            // 151 - 242 ft by their own texel heights, none at the plane's 196.5; one flat plane there floods the valley of free ride starts 3, 4, 5, 13, 15);
            // the two newspaper boxes outside the national's crop (5066543 / 5066544: their collis are kind 15 version 2, the only ones of any converted level, which UxMesh.ReadCollis
            // did not decode, so they were render only until issue #59) are physics props with Untamed's own boxes, stood on the ground (Untamed places them 1.96 / 2.18 ft over it);
            // edge hills (issue #59): the far land CRAW_EoW_1..4 is drawn with the terrain's own CRAW_Base, whose pixel shader (past 500 ft) multiplies craw_base at UV0 x 1 (the
            // colour map) by 0.25 + 0.75 craw_dirt01 at UV0 x 80; craw_dirt03 at UV0 x 300 fades out by 150 ft, the world mask's red only pulls the colour toward (0.149, 0.149, 0.102)
            Row("crawley-fr", "--type9", "accept", "--reseat-on-ground", "5066543", "--reseat-on-ground", "5066544", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-skip", "CRAW_Pond01", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--keep-far-scenery", "CRAW_EoW_1", "--keep-far-scenery", "CRAW_EoW_2", "--keep-far-scenery", "CRAW_EoW_3", "--keep-far-scenery", "CRAW_EoW_4", "--far-tint", "auto", "--far-tint-blend", "CRAW_Base=craw_base", "--far-detail", "CRAW_Base=craw_dirt01@80", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "CRAW_RV_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_01=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02a=Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--level-env", "untamed", "--level-env-hdr", "SX_FortDodge", "--forest-species", "stock", "--groove-auto", "--part-look", "hf",
                "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--material-map", "DriveIn_Building_Windows=Nat_Sw_DeckBuilding_Glass",   // OldtruckGlass, the phone booth,
                "--material-map", "LogTruckAB_Windows=Nat_Sw_DeckBuilding_Glass", "--material-map", "LogTruckCWindows=Nat_Sw_DeckBuilding_Glass",   // windows (dropped by WP4; worlds-b)
                "--hf-under-parts", "off"),
            // Greenfield Free Ride, all mesh (UxCommon.FrMeshWorlds): the national's scenery options (no freestyle world); no race options, no heightfield under the parts;
            // edge hills as Del Sol's: GF_LndMrk01's pixel shader samples gf_lndmrk01 at UV0 x 1 (the colour map) and the grey gf_dirt01 at UV0 x 100 (audit agent);
            // the x 100 grain shifted by each far surface's middle (issue #60: values 57 -> 29 tiles, float16 error 8 -> 4 px of the 512 px grain, the
            // three groups of GF_EoW_2 meet exactly); the far road strips as GF_Road_EoW01's pixel shader draws their middle: 0.65 x GF_Highway01 at
            // (u, 0.75 v) (issue #60: the converted road was 1.54 x Untamed's brightness, its lane marks 1.33 x too close);
            // water (issue #60): no dry course (the free ride line fords GF_RiverTrib01 at 2.2 ft, so the rule dropped the whole river); one seed each keeps
            // Untamed's river (a 9 ft pool 280 ft south of the highway bridge) and lake (its deepest point), so the creek bed's hollows under the 70.5 ft
            // planes stay dry, as Untamed has them where the national and free ride lines cross; GF_RiverStream (a heights map, 57.6 - 72.5 ft over a
            // 64.37 ft plane under all its ground) is skipped by the stage ("no ground under the plane")
            Row("greenfield-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-seed", "GF_RiverTrib01=-1151,-1723", "--nat-water-seed", "GF_RiverMain=-237,-2799", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--keep-far-scenery", "GF_EoW_1", "--keep-far-scenery", "GF_EoW_2", "--keep-far-scenery", "GF_EoW_3", "--keep-far-scenery", "GF_EoW_4", "--far-tint", "auto", "--far-tint-blend", "GF_LndMrk01=gf_lndmrk01", "--far-detail", "GF_LndMrk01=gf_dirt01@100", "--far-detail-centre", "--far-road", "GF_Road_EoW01=0.65@0.75", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf",
                "--glass-map", "Nat_Sw_DeckBuilding_Glass",   // Combine_Glass, OldtruckGlass (dropped by WP4 without a map; worlds-b)
                "--hf-under-parts", "off"),
            // leafy trails (2026-12-02, the owner: the off-road trails north of the drawbridge road drawn as garish orange-yellow bands):
            // KP_DirtRoad01 / 02 lerp their ground blend (KP_NtD_Base dust, the macro detail) toward KP_RoadLeafy by KP_Masks01.r (world map) x
            // KP_RoadMasks01.b x .g; KP_Masks01.r is 0 at over half the trail vertices and 0.17 at the 95th percentile, so Untamed draws them as
            // the dusty ground (its tyre lines are the normal map, not carried). The own texture drew KP_RoadLeafy (leaves on black soil) whole,
            // stretched to the grey mean: --part-own ...=none draws them with the ground's dirt as the terrain around (DESIGN 24.62)
            // Kittery Point Free Ride, all mesh (UxCommon.FrMeshWorlds): the national's scenery options (no freestyle world); no race options, no heightfield under the parts;
            // the free ride area's two dinghies and four canoes on the harbour beach (2162164, 2162171, 2162203 - 2162206) are physics props with
            // UxCollision.HULL_FIT's boxes (issue #62: they had --render-only, their dynamic collision is a closed hull, not convex, so no box fit)
            // water (issue #62): no dry course (the free ride and opencross lines touch the harbour strips 12 - 14 and every river, so the national's rule dropped the harbour ocean and the rivers,
            // as on Crawley Creek, #59, and Greenfield, #60); the tilted ocean as ONE surface on Untamed's own tilted plane (--nat-water-tilt KP_OceanMain=plane, 2026-12-01: the
            // 5 ft strips (290 ft bands) stepped 5 ft at each band edge, showed as terraces with dark seams on the harbour and stood up to 2.5 ft over
            // Untamed's level, flat sheets over the river banks at the drawbridge; at 10 ft they stood up to 5 ft off: buoys 3.4 ft under or 4.2 ft
            // over the water, beaches 2.6 - 4.5 ft deeper than Untamed's); the six rivers are converted as Untamed has them (--nat-water-river, as Split Oak's, #65, 2026-12-01; they were
            // left out with --nat-water-skip, the river by the drawbridge dry, and the ocean's strips stood as flat sheets in its mouth): their own description maps give them
            // sloping levels (KP_RiverMain 139 - 164 ft, KP_RiverTributary01 70 - 171, KP_RiverSwamp 152 - 186, KP_RiverStream01 142 - 156, KP_RiverStream02 141 - 148,
            // KP_RiverStream03 92 - 304), which one flat plane at the asset's base level cannot draw (StreamNorth's 194 ft plane flooded a valley up to 99 ft deep, also past the
            // world's north edge; the main river's 151 ft plane made free ride line crossings 3.9 - 7.8 ft deep where Untamed's are dry or under 1.7 ft); KP_Pond01 stays a plane
            // edge hills (issue #62): KP_Lndmrk01's pixel shader multiplies kp_lndmrk01 at UV0 x 1 (the colour map) by 0.25 + 0.75 kp_macrodetail (grey) at 8 x
            // gWorldProjectionXZY, the world projection (x / 6912 + 0.5, 0.5 - z / 6912: the one that places Untamed's static shadow map under the objects);
            // the far land's UV0 is the planar (x / 12724 + 0.5, 0.5 - z / 12724), so the grain is UV0 x 14.727 (8 x 12724 / 6912), centred as Greenfield's
            Row("kittery-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "7000", "--nat-water-river", "KP_RiverMain", "--nat-water-river", "KP_RiverTributary01", "--nat-water-river", "KP_RiverSwamp", "--nat-water-river", "KP_RiverStream01", "--nat-water-river", "KP_RiverStream03", "--nat-water-river", "KP_RiverStream02", "--nat-water-clip", "lower", "--nat-water-far", "on", "--nat-water-tilt", "KP_OceanMain=plane", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--keep-far-scenery", "KP_EoW_1", "--keep-far-scenery", "KP_EoW_2", "--keep-far-scenery", "KP_EoW_3", "--keep-far-scenery", "KP_EoW_4", "--far-tint", "auto", "--far-tint-blend", "KP_Lndmrk01=kp_lndmrk01", "--far-detail", "KP_Lndmrk01=kp_macrodetail@14.727", "--far-detail-centre", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--part-own", "KP_DirtRoad01=none", "--part-own", "KP_DirtRoad02=none",
                "--hf-under-parts", "off"),
            // Lakewood Free Ride, all mesh (UxCommon.FrMeshWorlds): the national's scenery options (no freestyle world); the train yard's and the south-east trestle's rails (Train_Yard_Rails, Railroad_Tracks_01) collide as Untamed has them (issue #64: they rendered only while their collision lay outside the 8,192 ft square; since issue #60's cell-origin fix, UxCollision.CellOriginVariants, it lies on the drawn rails to 0.00 ft, as every other rail model's, and the trestle's deck is these rails) (the opencross finish arch 5191513 - 5191524, once merged from ChampionshipOpencross and drawn without collision, is no longer in the world: UxFrDress.SubScenes, UxBuildTrack/12); no race options, no heightfield under the parts
            // water (issue #64): no dry course (on this world it reads the free ride and the national lines: the free ride line crosses LW_Lake03 on
            // LW_WoodBridge and two of the national's edge points reach into LW_Lake01's basin, so the rule dropped both lakes whole, and it kept the
            // hollows the opencross laps cross, which it does not read); one seed each keeps the lake's own basin (LW_Lake01's holds its lake sound,
            // LW_Lake05's main basin, LW_Lake07's pond in the middle of its box, up to 15 ft deep) and leaves out the box's other hollows under the
            // plane, which are dry in Untamed (its race dressing, trees or a collectible stand in them, up to 65 ft under the plane): LW_Lake01's two
            // on the national lap, LW_Lake05's four (one of them the hollow east of the lake that both opencross laps ride through at x 2330..2550,
            // up to 24 ft under the plane, which the rule kept: riders drowned there again and again, issue #64 finding 1), LW_Lake07's three (its
            // opencross course and the north-west corner); LW_River02 is left out: Untamed's river follows its own height map (its description map
            // holds heights, 105 - 246 ft down the valley from the pond above LW_streamDam_01 to LW_Lake02), so one flat plane at 175.8 ft would
            // fill the valley up to 75 ft deep
            // edge hills (issue #64): the far land LW_EoW_1..4 is drawn with Snow_edge, whose programs fetch no UV: every texture at the world's planar map
            // (gWorldProjectionXZY = map0, (x / 6912 + 0.5, 0.5 - z / 6912), WRAP), lerp(2 overlay(LW_Base_wo_water x 1, LW_Dirt01 x 150), 0.5 LW_Snow01
            // x 750, LW_Mask03.r x 40 x LW_Mask02.r) x the vertex colour (255 on every vertex), the ground's LW_Base program without its distance fades;
            // it was converted on LW_Snow01 stretched once over the far land's own 18,027 ft UV0: grey 0.87, 7.7 x the ground's light at the edge (per side
            // 8.3 / 5.4 / 8.2 / 5.9); now the colour map at map0 of the drawn position (the models carry a 1.07 pivot) with Untamed's x 150 grain (46 ft),
            // every far land group planar (--far-detail-planar on its one material); the far land meets the ground 5 ft either side of the edge at 1.02
            // in the median (north 1.16, east 0.75, south 1.16, west 0.75: our ground is brighter along the east and west edges), where Untamed's own
            // colour maps give 0.93 (0.96 / 0.87 / 0.93 / 0.93: the far land shows the world's opposite side, wrapped); its snow patches (12 % of its look
            // by mean weight) are left out, as on our ground
            // the ground (issue #64): the rut mesh LW_NatRuts01 (142,815 drawn triangles: the national course and both opencross trails) on the dirt look:
            // the terrain stage's pick LW_NatRuts01 is a mask (R 0.22, G 0.54, B 0; Untamed's program reads only its G, at (3u, 0.75v), as the weight of a
            // darker rut colour over the ground's look), drawn per channel it gave the course no blue (albedo 0.205 / 0.167 / 0.000, its hue G/R 0.06 - 7.7);
            // on the course at (-1474, -1730) the rut triangles now draw 0.222 / 0.175 / 0.138 (were 0.202 / 0.180 / 0.000), 1.33 x the dirt beside them
            // (1.19 x before), on an opencross trail at (-710, 1850) 1.92 x (1.76 x before): the TopDown's track layer under them, where Untamed draws its
            // ruts a little darker than its ground; --part-look hf-blend not taken (LW_Rock01's
            // light map holds the dirt look's bright rock layer: rock / dirt beside it 1.21 -> 1.61, 1.27 -> 2.27, 1.33 -> 1.13 at three rock faces)
            // trees (issue #64 finding 7): the stock species of UxForest.Species' Lakewood_WORLD row (the four red cedars as TRX_HA_RedCedar, the dead cedar
            // as FR_AL_WstrnRdCdr_Dead1), as the other free ride rows but Pine Lakes; they were all Bedford's WhiteFir (with Nat_BE_WhiteFur_Small near the lines)
            // the railway (issue #64 finding 10): the ties Railroad_Tracks_Ties at Untamed's (u, 2v) (--uv-scale; its program fetches the ties' diffuse, alpha
            // and normal map at twice the mesh v: drawn at (u, v) about 9 ties lay in 24 ft of track instead of 18); RailroadTrack's alpha (88 % cut) and
            // LW_IceEdge's (23 %) are read by neither Untamed program (opaque, RGB only): their 'alpha-cut on an opaque template' warnings change nothing
            Row("lakewood-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-skip", "LW_River02", "--nat-water-seed", "LW_Lake01=91,-2002", "--nat-water-seed", "LW_Lake05=1677,219", "--nat-water-seed", "LW_Lake07=37,-36", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--keep-far-scenery", "LW_EoW_1", "--keep-far-scenery", "LW_EoW_2", "--keep-far-scenery", "LW_EoW_3", "--keep-far-scenery", "LW_EoW_4", "--far-tint", "auto", "--far-tint-blend", "Snow_edge=lw_base_wo_water", "--far-detail", "Snow_edge=lw_dirt01@150", "--far-detail-centre", "--far-detail-planar", "Snow_edge", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--uv-scale", "Railroad_Tracks_Ties=1,2", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--part-own", "LW_NatRuts01=none",
                "--hf-under-parts", "off"),
            // Pine Lakes Free Ride, all mesh (UxCommon.FrMeshWorlds): the national's scenery options (no freestyle world); no race options, no heightfield under the parts
            // water (issue #66): no dry course (on this world the rule reads the free ride line, which fords the creek's pool and crosses the reservoir's north bays:
            // it dropped both water bodies whole, 0 of 6,439 and 0 of 16,252 wet cells kept); each surface keeps the ground under its plane that Untamed's own
            // description map marks as water (--nat-water-mask): PL_Water (the creek from the pool at the dam's foot to the south-east corner, plane 1,021.36 ft)
            // all of it but the last 180 ft before the world's edge (6,317 cells, 0.63 M ft2, up to 10.8 ft deep); PL_Water02 (the reservoir, 1,271.23 ft)
            // 14,246 cells (1.42 M ft2, a 3 - 4 ft deep flat bed and a channel 197 ft deep along the dam). The dam is a model, not terrain, so "ground under
            // the plane" alone also took the gorge, the power plant below it and the ground under the dam itself (1,651 cells, up to 259 ft under the reservoir's
            // plane) and two hollows the free ride and opencross lines cross (275 cells at x -84..-4, z 911..1511; 80 at x -1294..-1054, z 391..431): all dry
            // in Untamed's map, which ends 2 - 10 ft short of the dam's crest road; the 2-cell shore ring (109 cells over ground under the plane) reaches 2 - 16 ft
            // past the map's edge, over that strip and onto the crest road: core drops on its outer cells land on the road at 1,280 ft, none reaches the gorge side.
            // Drawn: 100.03 % / 100.70 % of Untamed's own water, none of it missing; Untamed's Lake, creek and frog sounds lie at it (the Lake line 2 - 7 ft from it)
            // the farm fences (issue #66): --dress fences draws Untamed's 75 BreakableFencePost and 135 BreakableFenceSupport pieces (SO_FarmFence_Post /
            // _Beam of the Base sub-scene, which Untamed's free ride loads; no Reflex type, so the level stage dropped them) as static, draw-only models,
            // as Sutherlin's, Clearwater's and Split Oak's rows do: two runs along the supermoto course, x 1,884 .. 2,402, z -312 .. -144 and x 1,836 ..
            // 1,867, z -98 .. -14, the posts 4.7 ft tall with their feet 0.4 - 0.7 ft in the ground, the boards 0.8 - 3.7 ft over it, 38 ft from the
            // supermoto line and 64 ft from the free ride line; no collision object is added (in Untamed a rider breaks through them)
            // edge hills (issue #66): the far land PL_EoW_1..4 is drawn with PL_LndMrk, whose colour fetch at UV0 x 1 is the RGB mask PL_LndMrk_RGB: its pixel shader
            // composes lerp(lerp(M.r, C, M.g), (28, 29, 16), M.b) with C = lerp((15, 13, 9), (63, 53, 33), sat((y - 950) / 150)) on Untamed's height y: a grey, a
            // ground colour that darkens under 1,100 ft (41.6 % of the far land's 314 M ft2 lies under it) and a forest colour; under two overlays of the grey
            // PL_Dirt01 at UV0 x 150 and x 5, and lerped in over the ground's look by the vertex colour (0 from about 75 ft inside the edge, rising to 1 within about
            // 10 ft of it). It was pl_grass01 stretched once over the mask's unwrap (--far-tint-blend PL_LndMrk=pl_grass01: the drawn light's correlation with
            // Untamed's over the land 0.013). --far-mask composes the colour map with the height factor baked per mask texel and, being Untamed's albedo, draws
            // it at gain 1: correlation 0.985, 1.00 - 1.02 x Untamed's brightness past the edge, B/G 0.80 (Untamed 0.81; scaled to the ground's mean it was 0.87 x
            // and 0.73); the grain is PL_Dirt01 x 150, centred; the fade is painted into FarLight (--far-detail-fade). The far light over the near light at the
            // same point 5 ft inside the edge, north / east / south / west: 1.91 / 0.91 / 1.11 / 1.27 (Untamed's own programs 1.35 / 0.97 / 1.12 / 1.28; it was
            // 1.09 / 0.73 / 1.14 / 0.78): the north is brighter than Untamed's because our ground there is darker than Untamed's (no colour map).
            // the far road (issue #66): PL_Road01 on PL_EoW_4, the 38 ft road leaving the world's south edge at x -20 (239 triangles, 0.16 M ft2), is Untamed's
            // 0.5 x PL_Road01 at UV0 where the texture's alpha is 1 (--far-road PL_Road01=0.5@1); converted to Template_Diffuse it counted as far land and took
            // the land's tint (the audit's finding 10)
            // the asphalt (issue #66): Pine Lakes has no colour map (its ground program composes the colour from PL_MasksHiRes02 and constants), so the light map
            // carries the dirt look's ground and track colours only, and the supermoto course's asphalt drew as dirt: the road PL_Road01 at (0.197, 0.161, 0.128)
            // (it lies on the course's track colour), 1.42 x the ground's luminance, the parking lot PL_ParkingLot and the skid marks PL_SkidTread at (0.122, 0.117,
            // 0.080) and (0.120, 0.115, 0.079), the ground's olive (area-uniform samples). Untamed's programs (run numerically, light 1, far view) draw a neutral grey:
            // the road 0.5 x PL_Road01 = (0.101, 0.100, 0.099) where its alpha is 1, 0.84 x its ground; the parking lot (0.075, 0.076, 0.078), 0.65 x; the skid marks
            // (0.038, 0.039, 0.041), 0.34 x. --part-own ...*R,G,B: each texture's grey mean x a colour over its light; now the road (0.100, 0.100, 0.099) where its
            // alpha is 1, the parking lot (0.076, 0.076, 0.078), the skid marks (0.037, 0.038, 0.040)
            // the power lines (issue #66): PL_PowerLine, the 9 spans from the power plant west over the reservoir (x -3,662..-67, 3,386 triangles, 51,473 ft2),
            // and their 8 marker balls PowerlineMarker (2,724 ft2) were converted on Editor_Default_White (each program adds a distance or a specular term to its
            // literal colour, which the literal albedo rule does not read): white tubes. Untamed draws the lines at 0.102 x the vertex colour (255) under the
            // light and the balls at (0.459, 0.251, 0.043) x the vertex colour (171 on average): drawn with those literal albedos (--material-map ...=rgb:R,G,B)
            // the windows (issue #66): PL_SkiLodge_Glass (210 triangles, 6,862 ft2), PL_PowerPlantWindow (1,207 ft2), PL_DamSpil_Windows (171 ft2) and the cabins'
            // PL_Cabin_01 / 02 / 03_Glass (1,578 ft2) have no colour texture (Untamed: a dark pane, albedo (20, 22, 24), (14, 31, 48) or (23, 29, 38) of 255, under
            // a fresnel reflection of the sky cube; the literal albedo rule gives a sum of a diffuse and a specular term up) and were converted to Template_Diffuse
            // [Editor_Default_White]: white panes, about 12 x Untamed's albedo; drawn with the stock glass, as the vehicles' and Crawley Creek's buildings'; the RV's and the
            // green trailer's SV_Trailer_01_Glass (2 entities, white the same way), as the Crawley Creek, Greenfield and Lakewood rows map it
            // the rock (issue #66): PL_Rock01 (36,492 triangles, 6.2 M ft2: a colour-map rock material with a vertex weight) whole on the light map with its rock's
            // structure (--part-look hf-blend): with hf 9,538 of its triangles took the dirt look and 26,954 the raw PL_Rock01 without the light map, at 2.69 x
            // the dirt's luminance; Untamed's program draws the rock at 1.6 (far) - 1.9 (near) x its ground and weight 0 as the ground; now 1.79 x
            Row("pinelakes-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-mask", "PL_Water", "--nat-water-mask", "PL_Water02", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "PL_PowerLine=rgb:26,26,26", "--material-map", "PowerlineMarker=rgb:79,43,7", "--material-map", "PL_SkiLodge_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "PL_PowerPlantWindow=Nat_Sw_DeckBuilding_Glass", "--material-map", "PL_DamSpil_Windows=Nat_Sw_DeckBuilding_Glass", "--material-map", "PL_Cabin_01_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "PL_Cabin_02_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "PL_Cabin_03_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_lndmrk_rgb", "--far-mask", "PL_LndMrk=15,13,9/63,53,33/28,29,16@950:1100", "--far-detail", "PL_LndMrk=pl_dirt01@150", "--far-detail-centre", "--far-detail-fade", "--far-road", "PL_Road01=0.5@1", "--dress", "banners", "--dress", "fences", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-own", "PL_ParkingLot=gf_asphaltcracks*0.62,0.65,0.97", "--part-own", "PL_SkidTread=gf_skidtread01*0.31,0.33,0.51", "--part-own", "PL_Road01=pl_road01*0.49,0.60,0.75", "--part-look", "hf-blend",
                "--hf-under-parts", "off"),
            // Split Oak Free Ride, all mesh (UxCommon.FrMeshWorlds): the national's scenery options (no freestyle world; the A row's); four FlagTowers render only (Untamed's Editor_Default placeholder collision; a fifth, 5069177 of the national only, is not in Untamed's free ride: UxFrDress.Skip); no race options, no heightfield under the parts
            // water (issue #65): Untamed's free ride has one brook down the west side, drawn by two river assets (SO_Water01, SO_Water02: a flow map and a description whose
            // texels hold heights), and its level follows the bed: 304.8 ft where it enters at the north-west corner, 234.9 under the large covered bridge, 231.0 in the pool
            // at the fork, 213.7 under the small bridge, 184.8 at z -1560, then two level pools, the south reach (183.4, out over the south edge) and the south-west pond
            // (176.9); 822,000 ft2 inside the world, 3.5 ft deep at the median (the south reach 10 - 19). The row had --ec-water off, copied from the national's (whose crop
            // holds none of it): the channels were dry under both covered bridges, the brook, pond and frog sounds played over dry ground (all 17 lie 0 - 86 ft from the
            // water), and the 35 underwater shadow planes Untamed keeps 1.3 - 4.4 ft under it at the small bridge (SO_Underwater_Plane / _Shadow) lay bare on the bed. One
            // flat plane per asset, the other worlds' way, cannot draw it: the assets' planes are 331.1 and 189.3 ft, so they would flood 6.1 M ft2 up to 137 ft deep (the
            // farm, both bridges) and 0.7 M ft2 up to 25 ft deep; level bands 2 ft apart would take 68 water surfaces and still miss 2 - 3 % of it. Both are converted as
            // Untamed has them (--nat-water-river): two surfaces with Untamed's own maps and levels, drawn by the engine's river programs (as stock TRX_LY_River), in the arena
            // look's open-water colour
            // edge hills (issue #65): the far land SO_EoW_1..4 is drawn with SO_EoW, the ground's own SO_Base program with a normal map: its vertex program fetches no UV, every
            // texture is read at the world's planar map (gWorldProjectionXZY = map1, (x / 5760 + 0.5, 0.5 - z / 5760), WRAP: past the edge the world's own colour map repeats,
            // its opposite edges agree in mean light within 1 % east - west and 7 % north - south): lerp(SO_Base, (0.247, 0.255, 0.161), SO_MasksHiRes.r) x (1 + 0.886 (SO_Dirt01 x 150 - 1)) x (1 + 0.255
            // (SO_NtD_Base x 80 - 1)) x (1 + 0.51 (SO_Base_detail x 5 - 1)), then SO_Grass01 x 30 / x 300 over it by the mask; the grains fade to their literal mean by 450 /
            // 650 ft from the camera. It was converted on SO_Grass01 stretched once over the far land's own 10,760 ft UV0 (a 512 px grass photo at 21 ft a texel; 0.69 x the
            // ground's light where it lies on the ground, R/G 0.80 and B/G 0.70 of the ground's hue), and the far tint acted on the two far road strips only (SO_Road01, a plain
            // Template_Diffuse material). Now SO_Base at map1 under the x 150 grain (38 ft), every far land group planar (--far-detail-planar on its one material; the land mean
            // taken at the planar map): where it lies on the ground (20 - 60 ft inside the edge) the far land draws 1.07 x the ground's light on the north, 1.05 south, 0.72
            // east, 0.76 west (was 0.80 / 0.84 / 0.58 / 0.59; the ground's own east and west edges are 1.47 / 1.58 x the ground 300 ft further in), R/G 0.89 and B/G 0.94 of its
            // hue; against Untamed's far-field look in 64 ft cells its light spreads std / mean 0.125 (Untamed 0.114, was 0.255) and follows it at r 0.44 (was 0.01); the mask's
            // grass colour is left out, as on our ground (so its hue does not follow Untamed's grass / bare-ground pattern: R/G r -0.13, was -0.02); the road strips stay on the far tint with their own asphalt (FarGround from so_road01, issue #65), so_road01 x 1.40 /
            // 1.48 / 1.18 as before: 1.04 x the land beside them
            // SO_sky_fog_fadeoff left out, as on the national rows (issue #65: the M14 follow-up reached the Split_Oak_WORLD and splitoakb rows only): Untamed's blended horizon
            // fade ring (128 triangles at 9,600 ft, up to 5.3 deg over the horizon) was drawn as an opaque white wall (Template_Diffuse_Alpha on Editor_Default_White, 143 M
            // ft2)
            // the far models by their model names (issue #65 finding 9): --keep-far-scenery SO_EoW_1..4 named the entities, the models are SO_EoW_1..4_Final, so UxFrRoad's far
            // surface (issue #58: a road vehicle outside the ground keeps the height of the surface seen there) stayed empty (0 triangles; now 18,586): ATVPickUP_1 on the east
            // road stood 1.42 ft in the far land .. 0.43 ft over it and SmallCar_1New_1 on the south road up to 3.19 ft over it (median + 0.9 ft from 100 ft past the edge); now
            // a median of 0.0 ft (- 0.99 .. + 0.41 and - 0.70 .. + 1.97 ft between the spline's keys)
            // the small car's, the Hiab trucks' and the apple barn's glass on the stock glass (issue #65): MedCar_1NewGlass (SmallCar_1New_1, the moving car of the south road,
            // and two SO_Hiab_Truck_tire: 216 triangles) and AppleBarnGlass (the barn at (-2371, 253, -933): 20 triangles, 210 ft2) are blended ramp programs without a texture,
            // converted to Template_Diffuse_Alpha on Editor_Default_White: opaque white panes; mapped as on the other rows
            // the farm's fences (issue #65): --dress fences draws the 329 breakable fence pieces Untamed's free ride shows (113 SO_FarmFence_Post,
            // 216 SO_FarmFence_Beam, in the FreeRide sub-scene: three runs of 61, 41 and 11 posts north and east of the main barn, x -2168..-1813,
            // z 598..953, the horse's paddock and the three pigs' pen, closed by the pig barn) as static, draw-only models, as Copper Valley's,
            // Clearwater's and Sutherlin's rows do; the level stage drops them (no Reflex type: in Untamed a rider at speed breaks through them),
            // which left the paddock and the pen open; the posts stand -0.96 .. +0.51 ft from the mesh ground (tops 3.8 - 5.2 ft over it), no
            // animal's walk between its homes crosses a rail, the static objects and physics props stay 12,109 / 1,370, and the nearest riders'
            // line, the waypoint route's way round the farm's west side to the large covered bridge, keeps 44 ft from them; drawn on the first
            // of the material's two diffuse textures, brushed (a fine light grey streak), not SO_FarmWood (the weathered wood the barn trims draw)
            Row("splitoak-fr", "--type9", "accept", "--ec-water", "nat", "--nat-water-river", "SO_Water01", "--nat-water-river", "SO_Water02", "--ec-water-reflection", "clamp", "--render-only", "3326290", "--render-only", "3326291", "--render-only", "3326293", "--render-only", "3326294", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--backdrop", "terrain3", "--drop-model", "SO_sky_fog_fadeoff", "--keep-far-scenery", "SO_EoW_1_Final", "--keep-far-scenery", "SO_EoW_2_Final", "--keep-far-scenery", "SO_EoW_3_Final", "--keep-far-scenery", "SO_EoW_4_Final", "--far-tint", "auto", "--far-tint-blend", "SO_EoW=so_base", "--far-detail", "SO_EoW=so_dirt01@150", "--far-detail-centre", "--far-detail-planar", "SO_EoW", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "AppleBarnGlass=Nat_Sw_DeckBuilding_Glass", "--dress", "banners", "--dress", "fences", "--level-env", "untamed", "--forest-species", "stock", "--groove-auto", "--part-look", "hf",
                "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--material-map", "SO_LogTruckAB_Windows=Nat_Sw_DeckBuilding_Glass",   // the trucks' windows (dropped by WP4 without a map; nine worlds' pilot)
                "--hf-under-parts", "off"),
            // coyoteridge-fmx-v1 (Copper Valley Freestyle)
            Row("coyoteridge-fmx", "--type9", "accept", "--ec-water", "off", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2",
                "--backdrop", "terrain3", "--keep-far-scenery", "CR_EoW_1", "--keep-far-scenery", "CR_EoW_2", "--keep-far-scenery", "CR_EoW_3", "--keep-far-scenery", "CR_EoW_4",
                "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass",
                "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--dress", "banners",
                "--dress", "fences", "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--ground-colour", "untamed",
                "--part-look", "hf", "--hf-under-parts", "erase"),
            // the event courses (UxCommon.EventLevels, plan-event-tracks.md step 2), keyed by short name: the world's national row without every
            // option that names the national's sections, entities or anchors, plus --startgate-visual hide (Untamed has no gate on its start
            // line: the gate frame is hidden, the drop bar stays); water seeds moved into the course's frame (FrameDelta)
            // delsol-sm: DelSol_World's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate
            Row("delsol-sm", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4", "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // coyoteridge-opx: CoyoteRidge_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate
            Row("coyoteridge-opx", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "CR_EoW_1", "--keep-far-scenery", "CR_EoW_2", "--keep-far-scenery", "CR_EoW_3", "--keep-far-scenery", "CR_EoW_4", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--dress", "banners", "--dress", "fences", "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--ground-colour", "untamed", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // clearwater-sm: Clearwater_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("clearwater-sm", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-seed", "CW_Lake=2814,1268", "--nat-water-seed", "CW_Lake=614,3428", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "CW_EOW_1", "--keep-far-scenery", "CW_EOW_2", "--keep-far-scenery", "CW_EOW_3", "--keep-far-scenery", "CW_EOW_4", "--far-tint", "auto", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // crawley-sm: Crawley_Creek_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("crawley-sm", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "CRAW_EoW_1", "--keep-far-scenery", "CRAW_EoW_2", "--keep-far-scenery", "CRAW_EoW_3", "--keep-far-scenery", "CRAW_EoW_4", "--far-tint", "auto", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "CRAW_RV_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_01=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02a=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--dress", "banners", "--level-env", "untamed", "--level-env-hdr", "SX_FortDodge", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // greenfield-sm: Greenfield_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("greenfield-sm", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "GF_EoW_1", "--keep-far-scenery", "GF_EoW_2", "--keep-far-scenery", "GF_EoW_3", "--keep-far-scenery", "GF_EoW_4", "--far-tint", "auto", "--far-tint-blend", "GF_LndMrk01=gf_fieldcutdry", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide",
                // the asphalt (UxEvent.PavementParts): Greenfield's colour map does not carry it either: the light under the pavement is the field's
                // brown (0.175, 0.143, 0.116), and the airfield's pavement was one blurred picture (its fetch is 'complex' to the reader: drawn on UV0,
                // the world map). Untamed fetches GF_AirportPavement at the world map x 300 (UV0 x 300) and the skid marks at UV0 x (2, 1) (ParsePartOwnUv); each
                // texture's grey mean x a colour over the light, to a neutral asphalt grey (0.170, 0.170, 0.170) (in the texture's own cool hue it drew blue under this sky); the skid
                // marks' clean texels (their mean is 0.89) at the pavement's mean
                "--part-own", "GF_AirportPavement=gf_airportpavement*0.97,1.19,1.46~300,300", "--part-own", "GF_SkidTread01=gf_skidtread01*0.86,1.06,1.30~2,1"),
            // pinelakes-sm: PineLakes_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("pinelakes-sm", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide",
                // the asphalt (UxEvent.PavementParts): Pine Lakes's colour map does not carry it (issue #66, the pinelakes-fr row), so its light, the TopDown
                // under the pavement, is the ground's olive (0.142, 0.131, 0.098). Drawn as on the free ride world, each texture's grey mean x a colour
                // over that light, to Untamed's own neutral greys: the parking lot (0.076, 0.076, 0.078), the skid marks (0.037, 0.038, 0.040), the
                // road (0.100, 0.100, 0.099)
                "--part-own", "PL_ParkingLot=gf_asphaltcracks*0.54,0.58,0.79", "--part-own", "PL_SkidTread=gf_skidtread01*0.26,0.29,0.41", "--part-own", "PL_Road01=pl_road01*0.71,0.77,1.01"),
            // splitoak-sm: Split_Oak_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("splitoak-sm", "--type9", "accept", "--ec-water", "off", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "SO_EoW_1", "--keep-far-scenery", "SO_EoW_2", "--keep-far-scenery", "SO_EoW_3", "--keep-far-scenery", "SO_EoW_4", "--far-tint", "auto", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide",
                // the asphalt (UxEvent.PavementParts): Split Oak's colour map does not carry it, so its light, the TopDown under the pavement, is the
                // ground's olive (0.123, 0.115, 0.081) and the course drew as dirt with fat blurred stripes (the owner, 2026-12-13). Each texture's
                // grey mean x a colour over that light, as Pine Lakes: a neutral asphalt grey (0.140, 0.140, 0.140),
                // 1.3 x the ground's luminance. The skid marks at Untamed's UV, UV0 x (2, 0.5) (ParsePartOwnUv)
                "--part-own", "SO_SMPavement=gf_asphaltcracks*1.14,1.22,1.73", "--part-own", "SM_RutsPavement01=gf_skidtread01*1.14,1.22,1.73~2,0.5"),
            // sutherlin-opx: Sutherlin_Valley_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("sutherlin-opx", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-clip", "lower", "--nat-water-far", "on", "--ec-water-reflection", "clamp", "--massive-ads-skip", "Sutherlin_AD_4", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "SV_EoW_01", "--keep-far-scenery", "SV_EoW_04", "--far-tint", "auto", "--far-tint-blend", "SV_LndMrk03=sv_dirt02", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--startgate-visual", "hide",
                "--prop-move", "5061993=4.1,0,-11.3", "--prop-move", "5063129=4.1,0,-11.3", "--prop-move", "5063127=4.1,0,-11.3"),      // courses-c: the crash cushion, barricade and mesh fence on the right edge of the S29 -> S10 junction (game (-890..-868, -1137..-1130)) moved 12 ft outward: AI wedged on them (100 % and 75 %), and the engine's stuck recovery (reverse) then looped wrong-way resets for the rest of the race
            // kittery-opx: Kittery_Point_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("kittery-opx", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "7000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--nat-water-far", "on", "--nat-water-tilt", "KP_OceanMain=10", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--keep-far-scenery", "KP_EoW_1", "--keep-far-scenery", "KP_EoW_2", "--keep-far-scenery", "KP_EoW_3", "--keep-far-scenery", "KP_EoW_4", "--far-tint", "auto", "--far-tint-blend", "KP_Lndmrk01=kp_lndmrk01", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide",
                "--norespawn-nodes", "24:0-4"),      // courses-c: a rider reset onto S24's first nodes after the streetlamp at its left edge looped wrong-way at MAP SCALE 75 %
            // lakewood-opx: Lakewood_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("lakewood-opx", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "LW_EoW_1", "--keep-far-scenery", "LW_EoW_2", "--keep-far-scenery", "LW_EoW_3", "--keep-far-scenery", "LW_EoW_4", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--level-env", "untamed", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // lakewood-opx1: Lakewood_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("lakewood-opx1", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "LW_EoW_1", "--keep-far-scenery", "LW_EoW_2", "--keep-far-scenery", "LW_EoW_3", "--keep-far-scenery", "LW_EoW_4", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--level-env", "untamed", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // pinelakes-opx: PineLakes_WORLD's national options without the national-only ones (sections, entities, anchors, intro, flagger) + the hidden start gate (draft, unbuilt)
            Row("pinelakes-opx", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide",
                "--finish-respawn", "pull-anchor", "--finish-respawn-runup", "300"),      // fix-pinelakes: the finish climb (S4 n7-n9, 31-36 degrees): a rider reset on it restarts 300 ft back, not on the ramp
            // kittery-wp (phase W, wp-pilot): kittery-opx's options without that course's own fixes (prop moves, no-respawn nodes, finish pull)
            Row("kittery-wp", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "7000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--nat-water-far", "on", "--nat-water-tilt", "KP_OceanMain=10", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--keep-far-scenery", "KP_EoW_1", "--keep-far-scenery", "KP_EoW_2", "--keep-far-scenery", "KP_EoW_3", "--keep-far-scenery", "KP_EoW_4", "--far-tint", "auto", "--far-tint-blend", "KP_Lndmrk01=kp_lndmrk01", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // delsol-wp (phase W, wp-pilot): delsol-sm's options without that course's own fixes (prop moves, no-respawn nodes, finish pull) (draft, unbuilt)
            Row("delsol-wp", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "DS_EoW_1", "--keep-far-scenery", "DS_EoW_2", "--keep-far-scenery", "DS_EoW_3", "--keep-far-scenery", "DS_EoW_4", "--far-tint", "auto", "--far-tint-blend", "DS_EoW=ds_eowbase", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--ground-colour", "untamed", "--ground-detail", "untamed", "--part-look", "hf-blend", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // sutherlin-wp (phase W, wp-pilot): sutherlin-opx's options without that course's own fixes (prop moves, no-respawn nodes, finish pull) (draft, unbuilt)
            Row("sutherlin-wp", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-clip", "lower", "--nat-water-far", "on", "--ec-water-reflection", "clamp", "--massive-ads-skip", "Sutherlin_AD_4", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "SV_EoW_01", "--keep-far-scenery", "SV_EoW_04", "--far-tint", "auto", "--far-tint-blend", "SV_LndMrk03=sv_dirt02", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--startgate-visual", "hide"),
            // greenfield-wp (phase W, wp-pilot): greenfield-sm's options without that course's own fixes (prop moves, no-respawn nodes, finish pull) (draft, unbuilt)
            Row("greenfield-wp", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "GF_EoW_1", "--keep-far-scenery", "GF_EoW_2", "--keep-far-scenery", "GF_EoW_3", "--keep-far-scenery", "GF_EoW_4", "--far-tint", "auto", "--far-tint-blend", "GF_LndMrk01=gf_fieldcutdry", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // splitoak-wp (phase W, wp-pilot): splitoak-sm's options without that course's own fixes (prop moves, no-respawn nodes, finish pull) (draft, unbuilt)
            Row("splitoak-wp", "--type9", "accept", "--ec-water", "off", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "SO_EoW_1", "--keep-far-scenery", "SO_EoW_2", "--keep-far-scenery", "SO_EoW_3", "--keep-far-scenery", "SO_EoW_4", "--far-tint", "auto", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--offtrack-window", "150", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // clearwater-oval (UxAuthored): clearwater-sm's row (the same world) with the lake seeds moved into the oval's frame (FrameDelta: + (834, -929))
            // and without --offtrack-window (the synthesised tdf carries the oval's own off-track window for every class, UxAuthored.Row.offtrackFt);
            // --ai-limits-alat 30 (not 75): the AI's bend speed sqrt(30 x 240 ft) = 85 ft/s; at 75 the bends got no limit, the AI took them at
            // 100 ft/s, slid onto the outer edge and was reset off the pavement (headless: 25 off-track resets in 33 rider-laps; at 30: 3)
            Row("clearwater-oval", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-seed", "CW_Lake=3648,339", "--nat-water-seed", "CW_Lake=1448,2499", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "CW_EOW_1", "--keep-far-scenery", "CW_EOW_2", "--keep-far-scenery", "CW_EOW_3", "--keep-far-scenery", "CW_EOW_4", "--far-tint", "auto", "--material-map", "OldtruckGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "ATVpickUPGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "30", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // crawley-oval (UxAuthored, agent crawley-oval): crawley-sm's row (the same world, its night environment) without --offtrack-window (the
            // synthesised tdf carries the ring's own off-track window for every class, UxAuthored.Row.offtrackFt) and with the Clearwater oval's
            // AI bend limit and shortcut gain (the bends here are banked ~11 deg: the limit measured in the headless races, notes-crawley-oval.md)
            Row("crawley-oval", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "CRAW_EoW_1", "--keep-far-scenery", "CRAW_EoW_2", "--keep-far-scenery", "CRAW_EoW_3", "--keep-far-scenery", "CRAW_EoW_4", "--far-tint", "auto", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "CRAW_RV_Glass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_01=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02=Nat_Sw_DeckBuilding_Glass", "--material-map", "Craw_Glass_02a=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "30", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--dress", "banners", "--level-env", "untamed", "--level-env-hdr", "SX_FortDodge", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // pinelakes-road(-down) (UxAuthored.Waypoint.cs, agent pinelakes-road): pinelakes-sm's row (the same world and square kind) without
            // --offtrack-window (a waypoint race has no off-track rule; the tdf carries the row's window) and --shortcut-min-gain (no shortcut
            // markers on a waypoint race)
            // pinelakes-road / -down water (splitoak-run-water): pinelakes-fr's mask (issue #66) and no dry course: the road crosses the dam, so with
            // "ground under the plane" the reservoir, the ground under the dam and the gorge were one component on the line and the dry course dropped
            // the reservoir whole (355 of 15,924 cells kept); masked, the road's crest edge points still touch its 2-cell shore ring (16 - 18 points)
            // and it dropped all 14,273 again. Now drawn as Untamed has it: reservoir 14,273 cells, creek 6,626
            Row("pinelakes-road", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-mask", "PL_Water", "--nat-water-mask", "PL_Water02", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "20", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            Row("pinelakes-road-down", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-mask", "PL_Water", "--nat-water-mask", "PL_Water02", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "20", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // pinelakes-lake (pinelakes-lake-road): the mountain road's row (the same world and square kind). Water: pinelakes-fr's mask (issue #66) on top of the dry
            // course: "ground under the plane" alone also flooded the gorge below the dam, the power plant, the ground under the dam (a model) and two
            // hollows, up to 259 ft under the reservoir's plane (16,174 reservoir cells drawn); with Untamed's own map 14,248 (pinelakes-fr 14,246), the creek 6,735
            Row("pinelakes-lake", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-mask", "PL_Water", "--nat-water-mask", "PL_Water02", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "20", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // pinelakes-lake-right (waypoint-roads): the same road the other way, the same row
            Row("pinelakes-lake-right", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-mask", "PL_Water", "--nat-water-mask", "PL_Water02", "--nat-water-dry-course", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass=Nat_Sw_DeckBuilding_Glass", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "darkTintGlass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "20", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--keep-far-scenery", "PL_EoW_1", "--keep-far-scenery", "PL_EoW_2", "--keep-far-scenery", "PL_EoW_3", "--keep-far-scenery", "PL_EoW_4", "--far-tint", "auto", "--far-tint-blend", "PL_LndMrk=pl_grass01", "--dress", "banners", "--level-env", "untamed", "--glass-map", "Nat_Sw_DeckBuilding_Glass", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // splitoak-road-right (waypoint-roads): splitoak-wp's options as pinelakes-lake took pinelakes-sm's (no tdf off-track window, the AI's 20 ft/s2 bends);
            // the two covered bridges the run crosses render-only (CoveredBridge_Smaller 4748154, CoveredBridge_larger 4748081): the heightfield carries
            // their decks (UxAuthored.Row.hfDecks); with their collision the AI swerved into their walls and fell through the small one's deck.
            // Water: splitoak-fr's (issue #65), Untamed's two rivers with their own levels (the brook under both covered bridges, the ponds): the row
            // first copied splitoak-wp's --ec-water off (the national crop holds none of the brook), so the run's world was dry
            Row("splitoak-road-right", "--type9", "accept", "--render-only", "4748154", "--render-only", "4748081", "--ec-water", "nat", "--nat-water-river", "SO_Water01", "--nat-water-river", "SO_Water02", "--ec-water-reflection", "clamp", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "SO_EoW_1", "--keep-far-scenery", "SO_EoW_2", "--keep-far-scenery", "SO_EoW_3", "--keep-far-scenery", "SO_EoW_4", "--far-tint", "auto", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "20", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // splitoak-road-left (waypoint-roads): the same road the other way, the same row
            Row("splitoak-road-left", "--type9", "accept", "--render-only", "4748154", "--render-only", "4748081", "--ec-water", "nat", "--nat-water-river", "SO_Water01", "--nat-water-river", "SO_Water02", "--ec-water-reflection", "clamp", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--keep-far-scenery", "SO_EoW_1", "--keep-far-scenery", "SO_EoW_2", "--keep-far-scenery", "SO_EoW_3", "--keep-far-scenery", "SO_EoW_4", "--far-tint", "auto", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "20", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--groove-auto", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // greenfield-trail-wp (greenfield-trail-waypoint): the former lap greenfield-trail's row (dropped 2026-12-02; its own 4,096 square: UxCommon). Water: greenfield-fr's
            // (issue #60), no dry course and one seed each (the river's pool 280 ft south of the highway bridge, the lake's deepest point; greenfield-fr's
            // points moved into this square's frame by its centre (748, -188)): with the lap's --nat-water-dry-course the run's line, which
            // crosses both waters' wet components, dropped them whole (GF_RiverTrib01 0 cells kept, GF_RiverMain 206)
            Row("greenfield-trail-wp", "--type9", "accept", "--ec-water", "nat", "--nat-water-reach", "6000", "--nat-water-seed", "GF_RiverTrib01=-1899,-1535", "--nat-water-seed", "GF_RiverMain=-985,-2611", "--nat-water-clip", "lower", "--ec-water-reflection", "clamp", "--bale-edge-clear", "4", "--forest", "bedford3", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--material-map", "Ambulance_NEWglass1=Nat_Sw_DeckBuilding_Glass", "--material-map", "MedCar_1NewGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "NewPickUpGlass=Nat_Sw_DeckBuilding_Glass", "--material-map", "SV_Trailer_01_Glass=Nat_Sw_DeckBuilding_Glass", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "30", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--keep-far-scenery", "GF_EoW_1", "--keep-far-scenery", "GF_EoW_2", "--keep-far-scenery", "GF_EoW_3", "--keep-far-scenery", "GF_EoW_4", "--far-tint", "auto", "--far-tint-blend", "GF_LndMrk01=gf_fieldcutdry", "--dress", "banners", "--level-env", "untamed", "--forest-species", "stock", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
            // the loading compound (UI_Indoor): the freestyle arenas' defaults
            Row("UI_Indoor"),
            // compound-race (UxAuthored.Path.cs): delsol-sm's national options without its world's (far scenery, glass, parts); no
            // forest or water in the compound; no --offtrack-window (the tdf carries the row's offtrackFt)
            Row("compound-race", "--type9", "accept", "--ec-water", "off", "--bale-edge-clear", "4", "--forest", "off", "--rigid-models", "bake", "--lod-models", "top", "--zones", "nat2", "--intro-follow", "gate", "--backdrop", "terrain3", "--ai-limits", "auto", "--ai-limits-rule", "v5", "--ai-limits-vn-margin", "1.0", "--ai-limits-alat", "75", "--steep-norespawn", "0.58", "--steep-norespawn-mode", "uphill", "--shortcut-markers", "auto", "--shortcut-min-gain", "60", "--dress", "banners", "--level-env", "untamed", "--part-look", "hf", "--hf-under-parts", "erase", "--startgate-visual", "hide"),
        }, kv => kv.Key, (kv, rut) => Row(rut, kv.Value));
        static KeyValuePair<string, string[]> Row(string level, params string[] args) => new KeyValuePair<string, string[]>(level, args);

        /// The options of a level's current build: '--type9 accept' and the level's row of Table.
        public static UxTrackOptions ForLevel(UxLevelRow lv)
        {
            foreach (var kv in Table) if (kv.Key == UxCommon.LevelKey(lv)) return Parse(kv.Value, lv);
            throw new UxException("no build options for " + UxCommon.LevelKey(lv) + " (every supported track has a row in UxTrackOptions.Table)");
        }
        public static UxTrackOptions ForLevel(string level) => ForLevel(UxCommon.Level(level));
        /// The other disc levels (disc names) a build of lv with these options reads from the same disc folder, for the importer to find and
        /// verify before it builds: --level-env untamed calibrates on Sutherlin_Valley_WORLD (UxSkyEnv.CAL_LEVEL: its scene and two cubes).
        /// (The stadiums' jumbotron still level is the importer's own rule.)
        public List<string> RequiredDiscLevels(UxLevelRow lv)
        {
            var r = new List<string>();
            if (levelEnv == "untamed" && lv.disc != UxSkyEnv.CAL_LEVEL) r.Add(UxSkyEnv.CAL_LEVEL);
            return r;
        }

        /// The options of a reference command line (the switches a current build uses; anything else throws).
        public static UxTrackOptions Parse(IList<string> args) => Parse(args, null);
        /// The same for a level: a national (lv mode nat) starts from the reference parse()'s implicit national defaults (base_level NAT_Bedford,
        /// dirt_look nat, backdrop terrain; dirt_tint template and hf_params base follow from dirt_look) and the importer's own --ruts bedford.
        public static UxTrackOptions Parse(IList<string> args, UxLevelRow lv)
        {
            var o = new UxTrackOptions(); var moves = new List<string>(); var resets = new List<string>();
            if (UxCommon.IsWorld(lv)) { o.national = true; o.baseLevel = UxBase.DEFAULT_NAT_LEVEL; o.dirtLook = "nat"; o.backdrop = "terrain"; }      // + a freestyle world
            if (UxCommon.IsNat(lv) && UxAuthored.Find(lv) == null && !UxCommon.IsChutelessEvent(lv) && !UxCommon.IsWaypointTrack(lv)) o.ruts = "bedford";        // the importer's own national default (M14: Bedford's ruts along the race line; not a freestyle world, not an authored track: their synthesised tdf has no chute nodes, so the ovals failed "0 chute and 0 lap nodes"; not a supermoto / opencross course: Untamed's -sm / -opx race line has no chute either, the same failure)
            List<string> Add(List<string> l, string v) { (l = l ?? new List<string>()).Add(v); return l; }
            List<string> keepFar = null, dress = null, renderOnly = null, reseat = null, propMove = null, aiOver = null, norespawn = null, edgePull = null, adsSkip = null,
                seed = null, wskip = null, wmask = null, tilt = null, mmap = null, ftBlend = null, ftDetail = null, dropM = null, ftRoad = null, ftPlanar = null, pOwn = null, uvs = null, wriver = null; List<int> unlink = null;
            double D(string v) => UxJson.ParseDouble(v);
            for (int i = 0; i < args.Count; i++)
            {
                string a = args[i];
                string Val() { if (i + 1 >= args.Count) throw new UxException(a + " needs a value"); return args[++i]; }
                switch (a)
                {
                    // ---- nationals (DESIGN 24)
                    case "--base-level": o.baseLevel = Val(); break;
                    case "--rigid-models": o.rigidModels = Val(); break;
                    case "--lod-models": o.lodModels = Val(); break;
                    case "--zones": o.zones = Val(); break;
                    case "--ec-water": o.ecWater = Val(); break;
                    case "--keep-far-scenery": keepFar = Add(keepFar, Val()); break;
                    case "--drop-model": dropM = Add(dropM, Val()); break;
                    case "--dress": dress = Add(dress, Val()); break;
                    case "--render-only": renderOnly = Add(renderOnly, Val()); break;
                    case "--reseat-on-ground": reseat = Add(reseat, Val()); break;
                    case "--prop-move": propMove = Add(propMove, Val()); break;
                    case "--tdf-unlink-sections": (unlink = unlink ?? new List<int>()).Add(int.Parse(Val(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)); break;
                    case "--intro-follow": o.introFollow = Val(); break;
                    case "--intro-yaw": o.introYaw = D(Val()); break;
                    case "--intro-lift": o.introLift = D(Val()); break;
                    case "--ai-limits": o.aiLimits = Val(); break;
                    case "--ai-limits-rule": o.aiLimitsRule = Val(); break;
                    case "--ai-limits-scale": o.aiLimitsScale = D(Val()); break;
                    case "--ai-limits-alat": o.aiLimitsAlat = D(Val()); break;
                    case "--ai-limits-vn-margin": o.aiLimitsVnMargin = D(Val()); break;
                    case "--ai-limits-override": aiOver = Add(aiOver, Val()); break;
                    case "--offtrack-window": o.offtrackWindow = D(Val()); break;
                    case "--steep-norespawn": o.steepNorespawn = D(Val()); break;
                    case "--steep-norespawn-mode": o.steepNorespawnMode = Val(); break;
                    case "--norespawn-nodes": norespawn = Add(norespawn, Val()); break;
                    case "--finish-respawn": o.finishRespawn = Val(); break;
                    case "--finish-respawn-runup": o.finishRespawnRunup = D(Val()); break;
                    case "--shortcut-markers": o.shortcutMarkers = Val(); break;
                    case "--shortcut-min-gain": o.shortcutMinGain = D(Val()); break;
                    case "--tdf-edge-pull": edgePull = Add(edgePull, Val()); break;
                    case "--massive-ads-skip": adsSkip = Add(adsSkip, Val()); break;
                    case "--nat-water-reach": o.natWaterReach = D(Val()); break;
                    case "--nat-water-dry-course": o.natWaterDryCourse = true; break;
                    case "--nat-water-seed": seed = Add(seed, Val()); break;
                    case "--nat-water-clip": o.natWaterClip = Val(); break;
                    case "--nat-water-skip": wskip = Add(wskip, Val()); break;
                    case "--nat-water-river": wriver = Add(wriver, Val()); break;
                    case "--nat-water-mask": wmask = Add(wmask, Val()); break;
                    case "--nat-water-tilt": tilt = Add(tilt, Val()); break;
                    case "--nat-water-far": o.natWaterFar = Val(); break;
                    case "--backdrop": o.backdrop = Val(); break;
                    case "--forest": o.forest = Val(); break;
                    case "--forest-species": o.forestSpecies = Val(); break;
                    case "--flagger": o.flagger = Val(); break;
                    case "--far-tint": o.farTint = Val(); break;
                    case "--far-tint-blend": ftBlend = Add(ftBlend, Val()); break;
                    case "--far-detail": ftDetail = Add(ftDetail, Val()); break;
                    case "--far-detail-centre": o.farDetailCentre = true; break;
                    case "--far-detail-fade": o.farDetailFade = true; break;
                    case "--far-detail-planar": ftPlanar = Add(ftPlanar, Val()); break;
                    case "--part-own": pOwn = Add(pOwn, Val()); break;
                    case "--far-road": ftRoad = Add(ftRoad, Val()); break;
                    case "--far-mask": o.farMask = Val(); break;
                    case "--uv-scale": uvs = Add(uvs, Val()); break;
                    case "--material-map": mmap = Add(mmap, Val()); break;
                    case "--glass-map": o.glassMap = Val(); break;
                    case "--level-env": o.levelEnv = Val(); break;
                    case "--level-env-hdr": o.levelEnvHdr = Val(); break;
                    case "--part-look": o.partLook = Val(); break;
                    case "--hf-under-parts": o.hfUnderParts = Val(); break;
                    case "--ruts": o.ruts = Val(); break;
                    case "--hf-gate-pad": o.hfGatePad = D(Val()); break;
                    case "--groove-auto": o.grooveAuto = true; break;
                    case "--ground-colour": o.groundColour = Val(); break;
                    case "--ground-detail": o.groundDetail = Val(); break;
                    case "--ground-k": o.groundK = D(Val()); break;
                    case "--lamp-glow": o.lampGlow = Val(); break;
                    case "--lzx-core-safe": o.lzxCoreSafe = true; break;        // UxLzxEncoder.CoreSafe over every chunk (UNTAMED_NATIONALS.md 3: UxLzxEncoder cannot hit the defect; the record is kept)
                    case "--type9": o.type9 = Val(); break;
                    case "--bale-trigger-move": o.baleTriggerMove = Val(); break;
                    case "--bale-edge-clear": o.baleEdgeClear = UxJson.ParseDouble(Val()); break;
                    case "--bale-reseat": o.baleReseat = UxJson.ParseDouble(Val()); break;
                    case "--split-gate": o.splitGate = Val(); break;
                    case "--startgate-visual": o.startgateVisual = Val(); break;
                    case "--anchor-move": moves.Add(Val()); break;
                    case "--reset-zone": resets.Add(Val()); break;
                    case "--ec-water-look": o.ecWaterLook = Val(); break;
                    case "--ec-water-shore": o.ecWaterShore = Val(); break;
                    case "--ec-water-reflection": o.ecWaterReflection = Val(); break;
                    case "--dirt-look": o.dirtLook = Val(); break;
                    case "--ground-overlay": o.groundOverlay = Val(); break;
                    case "--dirt-tint": o.dirtTint = Val(); break;
                    case "--hf-params": o.hfParams = Val(); break;
                    case "--ec-water-splash": o.ecWaterSplash = Val(); break;
                    case "--level": case "--kind": case "--slot": case "--out": case "--jobs": Val(); break;      // the command's own
                    case "--reuse": break;
                    default: throw new UxException("option " + a + " is not one the ported builder knows");
                }
            }
            o.anchorMoves = moves.ToArray();
            o.resetZones = resets.ToArray();
            string[] A(List<string> l) => l == null ? new string[0] : l.ToArray();
            o.keepFarScenery = A(keepFar); o.dress = A(dress); o.dropModels = A(dropM); o.renderOnly = A(renderOnly); o.reseatOnGround = A(reseat); o.propMove = A(propMove);
            o.aiLimitsOverride = A(aiOver); o.norespawnNodes = A(norespawn); o.tdfEdgePull = A(edgePull); o.natWaterSeed = A(seed); o.natWaterSkip = A(wskip); o.natWaterRiver = A(wriver); o.natWaterMask = A(wmask);
            o.natWaterTilt = A(tilt); o.materialMap = A(mmap); o.farTintBlend = A(ftBlend); o.farDetail = A(ftDetail); o.farRoad = A(ftRoad); o.farDetailPlanar = A(ftPlanar); o.partOwn = A(pOwn); o.uvScale = A(uvs);
            o.massiveAdsSkip = adsSkip?.ToArray(); o.tdfUnlinkSections = unlink?.ToArray();
            return o;
        }

        internal static long[] IdsOf(string[] v) => Ids(v);
        static long[] Ids(string[] v) { var r = new long[v.Length]; for (int i = 0; i < v.Length; i++) r[i] = long.Parse(v[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture); return r; }
        /// The S8 options of the build (ux_build_track: R.build_race's keyword arguments).
        public UxRaceOptions RaceOptions(string slot) => new UxRaceOptions
        {
            slotName = slot, gatePatch = gatePatch, tdfPad = tdfPad, lapPacing = lappacing, deckRespawn = deckNorespawn, baleEdgeClear = baleEdgeClear,
            dropgateMaterials = dropgateMaterials, startgateVisual = startgateVisual,
            tdfUnlink = tdfUnlinkSections ?? new int[0], introFollow = introFollow, introYaw = introYaw, introLift = introLift,
        };
        /// The S7 options of the build (ux_build_track: UE.build_entities' keyword arguments, write off). dirs: the stage folders.
        /// The --ec-water nat keywords of combined_entities (DESIGN 24.12): --nat-water-reach / -clip / -dry-course / -seed / -far (the kept
        /// far-scenery names) / -tilt / -skip (a surface left out, issue #59).
        public UxWater.NatOptions NatWaterOptions()
        {
            var w = new UxWater.NatOptions { clip = natWaterClip, dryCourse = natWaterDryCourse };
            if (natWaterReach.HasValue) w.reachFt = natWaterReach.Value;
            if (natWaterSkip.Length > 0) w.skip = natWaterSkip;
            if (natWaterRiver.Length > 0) w.river = natWaterRiver;
            if (natWaterMask.Length > 0) w.mask = natWaterMask;
            if (natWaterSeed.Length > 0)
            {   // _water_seeds: ASSET=X,Z (repeatable) -> {asset: [(x, z)]}
                w.seeds = new UxOrdered<string, List<(double, double)>>(StringComparer.Ordinal);
                foreach (string sp in natWaterSeed)
                {
                    string[] a = sp.Split('='), xz = a[1].Split(',');
                    if (!w.seeds.TryGet(a[0], out var l)) w.seeds[a[0]] = l = new List<(double, double)>();
                    l.Add((UxJson.ParseDouble(xz[0].Trim()), UxJson.ParseDouble(xz[1].Trim())));
                }
            }
            if (natWaterFar == "on") w.farNames = new List<string>(keepFarScenery);
            if (natWaterTilt.Length > 0)
            {
                w.tilt = new Dictionary<string, double>(StringComparer.Ordinal);
                // ASSET=STEP: flat strips STEP ft apart (TiltStrips); ASSET=plane: one tilted surface on Untamed's plane (NaN, UxWater.TiltSlope)
                foreach (string kv in natWaterTilt) { int i = kv.IndexOf('='); string v = kv.Substring(i + 1); w.tilt[kv.Substring(0, i)] = v == "plane" ? double.NaN : UxJson.ParseDouble(v); }
            }
            return w;
        }
        public UxEntitiesOptions EntitiesOptions(string collisionDir, string materialsDir) => new UxEntitiesOptions
        {
            kind = "sx", static_bales = staticBales, static_pop = staticPop, crowd_off = crowdOff, crowd_tier = crowdTier, group_number = groupNumber,
            hb_freeride = hbFreeride, buried = buried, fr_clearance = frClearance, bale_trigger_move = UxEntitiesOptions.ParseMove(baleTriggerMove),
            drop_gate_top = dropGateTop, bale_reseat = baleReseat, write = false, render_only = Ids(renderOnly),
            manifest_paths = new Dictionary<string, string> { { "collision", collisionDir + "/collision.json" }, { "materials", materialsDir + "/materials.json" } },
        };
        /// --reseat-on-ground as Untamed ids.
        public long[] ReseatIds => Ids(reseatOnGround);

        /// The S4 options of the build (Stages.mat_opts).
        public UxMaterialsOptions MaterialsOptions() => new UxMaterialsOptions
        {
            alpha = alpha, prelit_off = prelitOff, nrm_off = nrmOff, crowd_off = crowdOff, blend = blend, bale_base = baleBase, mipfilter = mipfilter,
            composite = composite, literal_albedo = literalAlbedo, alpha_source = alphaSource, diffuse_pick = diffusePick, jobs = threads, lamp_glow = lampGlow,
            banner_sheet = Array.IndexOf(dress, "banners") >= 0 ? "untamed" : "off",
        };

        /// The nationals (level keys) whose whole build is ported (UNTAMED_NATIONALS.md M7: Sutherlin; M8, the visual round: the nine finals
        /// that need no ground colour or rock blend; M9: Copper Valley, the ground colour; M11: Del Sol, the Untamed detail, the rock blend and the
        /// heightfield under the rock): all 12.
        public static readonly string[] PORTED_NATIONALS = UxCommon.WithFrRutVariantsOf(new[]       // (+ the dormant rut variants)
        {
            "Sutherlin_Valley_WORLD", "Clearwater_WORLD", "CoyoteRidge_WORLD", "Crawley_Creek_WORLD", "crawleyb", "Greenfield_WORLD", "Kittery_Point_WORLD", "Lakewood_WORLD",
            "PineLakes_WORLD", "Split_Oak_WORLD", "splitoakb", "DelSol_World",
            // the outdoor freestyle worlds (UNTAMED_FMX_OUTDOOR.md): free-ride builds on the national world pipeline
            "sutherlin-fmx", "clearwater-fmx", "delsol-fmx", "coyoteridge-fmx",
            // the free ride worlds (UNTAMED_FREERIDE.md): the whole terrain at 2 ft
            "delsol-fr-mesh", "delsol-fr-course", "delsol-fr-ruts",
            "sutherlin-fr", "clearwater-fr", "coyoteridge-fr", "crawley-fr", "greenfield-fr", "kittery-fr", "lakewood-fr", "pinelakes-fr", "splitoak-fr",
            // the event courses (UxCommon.EventLevels): national race builds of their own (the pilots delsol-sm, coyoteridge-opx; the others drafts)
            "delsol-sm", "coyoteridge-opx", "clearwater-sm", "crawley-sm", "greenfield-sm", "pinelakes-sm", "splitoak-sm", "sutherlin-opx", "kittery-opx",
            "lakewood-opx", "lakewood-opx1", "pinelakes-opx",
            // the waypoint races (phase W): national race builds raced as Reflex WaypointRace (UxCommon.IsWaypointTrack)
            "kittery-wp", "delsol-wp", "sutherlin-wp", "greenfield-wp", "splitoak-wp",
            // the authored tracks (UxAuthored)
            "clearwater-oval", "crawley-oval", "pinelakes-road", "pinelakes-road-down", "pinelakes-lake", "pinelakes-lake-right", "splitoak-road-right", "splitoak-road-left", "greenfield-trail-wp",
            "compound-race",
        });

        /// What this port does not carry of ux_build_track's switches: a value outside the current builds' code path throws. lv: the level
        /// of the build (a national is refused unless its whole build is ported, PORTED_NATIONALS; null = a national is refused).
        public void Validate(UxLevelRow lv = null)
        {
            void Only(string name, string value, params string[] ok) { if (Array.IndexOf(ok, value) < 0) throw new UxException("option " + name + " = '" + value + "' is not ported (" + string.Join(" | ", ok) + ")"); }
            if (lv != null && UxCommon.IsWorld(lv) != national)
                throw new UxException(UxCommon.LevelKey(lv) + (national ? " is not a national level (DESIGN 24 options)" : " is a national: build it with its national options (UxTrackOptions.ForLevel)"));
            if (national)
            {   // DESIGN 24: the whole national build is ported for the finals of PORTED_NATIONALS (all 12 since M11); another level would need
                // modules not ported, so its build is refused rather than written incomplete.
                string key = lv == null ? null : UxCommon.LevelKey(lv);
                if (key == null || Array.IndexOf(PORTED_NATIONALS, key) < 0)
                    throw new UxException("the national build of " + (key ?? "this level") + " (" + baseLevel + " base) is not complete in this port yet (UNTAMED_NATIONALS.md M8-M11)");
                Only("base-level", baseLevel, UxBase.DEFAULT_NAT_LEVEL); Only("dirt-look", dirtLook, "nat"); Only("zones", zones, "nat2");
                Only("ec-water", ecWater, "nat", "off"); Only("backdrop", backdrop, "terrain3"); Only("forest", forest, "bedford3", "off");
                Only("forest-species", forestSpecies, "bedford", "stock"); Only("flagger", flagger, "base1", "off"); Only("far-tint", farTint, "auto", "off");
                Only("level-env", levelEnv, "template", "untamed"); Only("level-env-hdr", levelEnvHdr, "template", "SX_FortDodge");
                // --hf-under-parts on alone (delsol-v7) has no final: its client form (delsol-v8) and its erase form (the C# importer's own Del
                // Sol: the 'on' heightfield + the bump eraser, UxHfEraser), which both run it first, are offered
                Only("part-look", partLook, "source", "hf", "hf-blend"); Only("hf-under-parts", hfUnderParts, "off", "client", "erase");
                Only("ground-colour", groundColour, "base", "untamed"); Only("ground-detail", groundDetail, "bedford", "untamed"); Only("lod-models", lodModels, "drop", "top");
                if (groundDetail != "bedford" && groundColour == "base") throw new UxException("--ground-detail needs --ground-colour untamed");
                if (farDetail.Length > 0 && farTint != "auto") throw new UxException("--far-detail needs --far-tint auto");
                foreach (string fd in farDetail) ParseFarDetail(fd);
                if (farDetailCentre && farDetail.Length == 0) throw new UxException("--far-detail-centre needs --far-detail");
                if (farDetailFade && farDetail.Length == 0) throw new UxException("--far-detail-fade needs --far-detail");
                foreach (string fp in farDetailPlanar)
                {
                    bool has = false; foreach (string fd in farDetail) if (ParseFarDetail(fd).material == fp) has = true;
                    if (!has) throw new UxException("--far-detail-planar " + fp + " needs a --far-detail row for it");
                }
                foreach (string po in partOwn) { ParsePartOwn(po); ParsePartOwnTint(po); ParsePartOwnUv(po); }
                if (partOwn.Length > 0 && partLook == "source") throw new UxException("--part-own needs --part-look hf or hf-blend");
                if (farRoad.Length > 0 && farTint != "auto") throw new UxException("--far-road needs --far-tint auto");
                foreach (string fr in farRoad) ParseFarRoad(fr);
                if (farMask != null)
                {
                    string fmm = ParseFarMask(farMask).material; bool fmb = false;
                    foreach (string kv in farTintBlend) if (kv.StartsWith(fmm + "=", StringComparison.Ordinal)) fmb = true;
                    if (farTint != "auto" || !fmb) throw new UxException("--far-mask " + fmm + " needs --far-tint auto and a --far-tint-blend row for it");
                }
                var uvMats = new HashSet<string>(StringComparer.Ordinal);
                foreach (string us in uvScale) if (!uvMats.Add(ParseUvScale(us).material)) throw new UxException("--uv-scale: one row per material (" + us + ")");
                if (uvScale.Length > 0 && !UxCommon.IsFrWorld(lv)) throw new UxException("--uv-scale: a free ride world only");
                Only("nat-water-clip", natWaterClip, "off", "lower"); Only("nat-water-far", natWaterFar, "off", "on");
                if (ecWater == "nat") Only("ec-water-reflection", ecWaterReflection, "clamp", "level");
                if (forestSpecies == "stock" && forest != "bedford3") throw new UxException("--forest-species stock needs --forest bedford3");
                foreach (string mm in materialMap) { int me = mm.IndexOf('='); if (me > 0 && mm.Substring(me + 1).StartsWith("rgb:", StringComparison.Ordinal)) UxBuildTrack.MapRgb(mm.Substring(me + 1)); }
                if (levelEnv == "template" && levelEnvHdr != "template") throw new UxException("--level-env-hdr needs --level-env untamed");
                if (hfGatePad != null && hfGatePad.Value != 0.0) throw new UxException("--hf-gate-pad " + hfGatePad.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " is not ported (0.0)");
                if (groundK != null)
                    throw new UxException("--ground-k is not ported (no final uses it)");
                foreach (string d in dress) Only("dress", d, "banners", "fences");
                Only("ruts", ruts, "off", "bedford");
                if (ruts != "off" && UxCommon.IsFmxWorld(lv)) throw new UxException("--ruts needs a race line: " + UxCommon.LevelKey(lv) + " is a freestyle world");
                Only("lamp-glow", lampGlow, "off", "untamed");
            }
            else if (backdrop != "off" || forest != "off" || flagger != "off" || lodModels != "drop" || keepFarScenery.Length > 0 || dress.Length > 0 || dropModels.Length > 0 || renderOnly.Length > 0 ||
                reseatOnGround.Length > 0 || propMove.Length > 0 || tdfUnlinkSections != null || introFollow != "off" || introYaw != 0 || introLift != 0 ||
                massiveAdsSkip != null || baseLevel != UxBase.DEFAULT_STOCK_LEVEL || aiLimits != "off" || aiLimitsOverride.Length > 0 || offtrackWindow != null ||
                steepNorespawn != null || norespawnNodes.Length > 0 || finishRespawn != "off" || shortcutMarkers != "off" || tdfEdgePull.Length > 0 ||
                ecWater == "nat" || dirtLook == "nat" || zones == "nat" || zones == "nat2" || farTint != "off" || farDetail.Length > 0 || farDetailCentre || farDetailFade || farRoad.Length > 0 || farMask != null || farDetailPlanar.Length > 0 || partOwn.Length > 0 || uvScale.Length > 0 || materialMap.Length > 0 || glassMap != null ||
                levelEnv != "template" || partLook != "source" || hfUnderParts != "off" || ruts != "off" || hfGatePad != null || grooveAuto || groundColour != "base" ||
                natWaterReach != null || natWaterDryCourse || natWaterSeed.Length > 0 || natWaterSkip.Length > 0 || natWaterRiver.Length > 0 || natWaterMask.Length > 0 || natWaterClip != "off" || natWaterFar != "off" || natWaterTilt.Length > 0 || lampGlow != "off")
                throw new UxException("the national options (DESIGN 24) are for a national level only");
            // race-line tuning (DESIGN 24.17 / 24.21): the values the 12 finals use; the others have no reference build (UNTAMED_NATIONALS.md 3)
            Only("ai-limits", aiLimits, "off", "auto"); Only("steep-norespawn-mode", steepNorespawnMode, "abs", "uphill");
            Only("finish-respawn", finishRespawn, "off", "pull", "pull-anchor"); Only("shortcut-markers", shortcutMarkers, "off", "auto");
            if (finishRespawnRunup < 0 || finishRespawnRunup > 0 && finishRespawn == "off") throw new UxException("--finish-respawn-runup needs --finish-respawn pull | pull-anchor and a length >= 0");
            if (aiLimits == "auto" || aiLimitsOverride.Length > 0)
            {
                Only("ai-limits-rule", aiLimitsRule, "v5");
                if (aiLimits != "auto") throw new UxException("--ai-limits-override without --ai-limits auto is not ported");
                if (aiLimitsScale != 1.0) throw new UxException("--ai-limits-scale other than 1 is not ported");
            }
            if (steepNorespawn != null) Only("steep-norespawn-mode", steepNorespawnMode, "uphill");
            Only("type9", type9, "refuse", "accept"); Only("split-gate", splitGate, "template", "untamed"); Only("startgate-visual", startgateVisual, "keep", "hide");
            Only("ground-overlay", groundOverlay, UxGroundOverlay.CHOICES);
            if (!national) { Only("dirt-look", dirtLook, "stock", "untamed"); Only("zones", zones, "fill", "template"); Only("ec-water", ecWater, "on", "off"); }
            Only("ec-water-shore", ecWaterShore, "ground", "untamed");
            if (!(national && ecWater == "nat")) Only("ec-water-reflection", ecWaterReflection, UxWater.REFLECTION_CHOICES);
            Only("dirt-tint", DirtTint, "const", "template"); Only("base-scripts", baseScripts, "stock", "all", "none");
            Only("base-cameraflash", baseCameraflash, "untamed", "stock"); Only("base-layout", baseLayout, "neutral", "keep"); Only("hf-params", HfParams, "today", "base");
            Only("bales", bales, "tuff", "untamed"); Only("ec-water-look", ecWaterLook, "arena", "untamed");
            Only("ec-water-splash", ecWaterSplash, "on", "off"); Only("screens", screens, "stills", "untamed"); Only("massive-ads", massiveAds, "keep", "model", "drop");
            Only("lappacing", lappacing, "none", "untamed"); Only("packing", packing, "lzx", "stored", "raw");
            if (slot < 1 || slot > 99) throw new UxException("slot " + slot + " out of range");
            if (zonesFill == null || zonesFill.Length != 4 || zonesFill[0] == 7) throw new UxException("zones-fill takes four integers >= 0 (layer 0 value 7 is reset terrain)");
            UxResetZones.Parse(resetZones);
            if (resetZones.Length > 0 && zones != "fill") throw new UxException("reset-zone needs --zones fill (the template's own reset paint is never kept)");
            if (!(screenLight > 0 && screenLight <= 1)) throw new UxException("screen-light takes a gain in (0, 1]");
            if (baleEdgeClear < 0 || baleReseat < 0) throw new UxException("bale-edge-clear / bale-reseat take ft >= 0");
            if ((baleEdgeClear != 0 || baleReseat != 0) && staticBales) throw new UxException("bale-edge-clear / bale-reseat need the PopDown bales as pop bales");
            if (prelitOff || nrmOff || crowdOff || staticBales || texMax != 0) throw new UxException("the safe-variant switches (prelit-off, nrm-off, crowd-off, static-bales, tex-max) are not ported");
        }

        /// One --part-own row 'MATERIAL=TEXTURE[@W]' or 'MATERIAL=none' (issue #63): the Untamed terrain material, its texture (asset name) and the
        /// share W of the texture's structure (default 1).
        internal static (string material, string texture, double weight) ParsePartOwn(string row)
        {
            if (row.IndexOf('~') > 0) row = row.Substring(0, row.IndexOf('~'));      // (the UV: ParsePartOwnUv)
            if (row.IndexOf('*') > 0) row = row.Substring(0, row.IndexOf('*'));      // (the tint: ParsePartOwnTint)
            int e = row.IndexOf('='), a = row.LastIndexOf('@'); double w = 1.0;
            bool bad = e <= 0 || e == row.Length - 1;
            if (!bad && a > e) bad = a == e + 1 || a == row.Length - 1 || !double.TryParse(row.Substring(a + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out w) || !(w > 0 && w <= 1);
            string t = bad ? null : a > e ? row.Substring(e + 1, a - e - 1) : row.Substring(e + 1);
            if (bad || (t == "none" && a > e)) throw new UxException("--part-own takes MATERIAL=TEXTURE[@W] (0 < W <= 1) or MATERIAL=none, not '" + row + "'");
            return (row.Substring(0, e), t, a > e ? w : 1.0);
        }

        /// The tint of a --part-own row 'MATERIAL=TEXTURE[@W]*R,G,B' (issue #66): the factors on the texture's grey mean, each in (0, 2]; null
        /// for a row without one.
        internal static double[] ParsePartOwnTint(string row)
        {
            if (row.IndexOf('~') > 0) row = row.Substring(0, row.IndexOf('~'));      // (the UV: ParsePartOwnUv)
            int s = row.IndexOf('*'); if (s < 0) return null;
            string[] c = row.Substring(s + 1).Split(','); var t = new double[3]; bool ok = c.Length == 3 && ParsePartOwn(row).texture != "none";
            for (int k = 0; ok && k < 3; k++) ok = double.TryParse(c[k], NumberStyles.Float, CultureInfo.InvariantCulture, out t[k]) && t[k] > 0 && t[k] <= 2;
            if (!ok) throw new UxException("--part-own takes MATERIAL=TEXTURE[@W]*R,G,B (each factor in (0, 2]), not '" + row + "'");
            return t;
        }

        /// The UV of a --part-own row 'MATERIAL=TEXTURE[@W][*R,G,B]~SU,SV' (2026-12-13, the supermoto pavement): UV0 x (SU, SV), where Untamed's
        /// program fetches the texture when the reader cannot follow it (a 'complex' fetch, which is drawn on UV0 as is). Read off the program's
        /// listing by hand: Split Oak's SM_RutsPavement01 fetches its skid marks at (2 u, 0.5 v) (adds / mulsc, scalar operations the reader
        /// does not track), Greenfield's GF_SkidTread01 at (2 u, v) and GF_AirportPavement its pavement at the world map x 300, which is its UV0
        /// (drawn on UV0 they were fat blurred stripes and one blurred picture over the whole airfield). null without one.
        internal static (double su, double sv)? ParsePartOwnUv(string row)
        {
            int s = row.IndexOf('~'); if (s < 0) return null;
            string[] c = row.Substring(s + 1).Split(','); double su = 0, sv = 0;
            bool ok = c.Length == 2 && double.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out su) && double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out sv) && su > 0 && sv > 0;
            if (!ok || ParsePartOwn(row).texture == "none") throw new UxException("--part-own takes MATERIAL=TEXTURE[@W][*R,G,B]~SU,SV (factors > 0), not '" + row + "'");
            return (su, sv);
        }

        /// One --far-detail row 'MATERIAL=TEXTURE@TILES': the far-scenery land material, the Untamed detail texture (asset name) and how many
        /// times it repeats over the material's UV0 unit square (Untamed's DS_EoW shader: DS_NtD01 at UV0 x 33).
        internal static (string material, string texture, double tiles) ParseFarDetail(string row)
        {
            int e = row.IndexOf('='), a = row.LastIndexOf('@');
            if (e <= 0 || a <= e + 1 || a == row.Length - 1 || !double.TryParse(row.Substring(a + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) || !(t > 0) || double.IsInfinity(t))
                throw new UxException("--far-detail takes MATERIAL=TEXTURE@TILES (tiles > 0), not '" + row + "'");
            return (row.Substring(0, e), row.Substring(e + 1, a - e - 1), t);
        }

        /// One --far-road row 'MATERIAL=GAIN@VSCALE': the far-scenery road material, the factor on its diffuse and on its UV0.v (Greenfield's
        /// GF_Road_EoW01 pixel shader: albedo = lerp(land, 0.65 x GF_Highway01 at (u, 0.75 v), GF_RoadMasks01.r at (u, 0.75 v))).
        internal static (string material, double gain, double vscale) ParseFarRoad(string row)
        {
            int e = row.IndexOf('='), a = row.LastIndexOf('@');
            if (e <= 0 || a <= e + 1 || a == row.Length - 1 ||
                !double.TryParse(row.Substring(e + 1, a - e - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double g) || !(g > 0 && g <= 1) ||
                !double.TryParse(row.Substring(a + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !(v > 0) || double.IsInfinity(v))
                throw new UxException("--far-road takes MATERIAL=GAIN@VSCALE (0 < gain <= 1, vscale > 0), not '" + row + "'");
            return (row.Substring(0, e), g, v);
        }
        /// One --uv-scale row 'MATERIAL=SU,SV': the material and the factors on its groups' UV0.u and UV0.v (both > 0, finite).
        internal static (string material, double su, double sv) ParseUvScale(string row)
        {
            int e = row.IndexOf('='), c = e < 0 ? -1 : row.IndexOf(',', e + 1);
            if (e <= 0 || c <= e + 1 || c == row.Length - 1 ||
                !double.TryParse(row.Substring(e + 1, c - e - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double su) || !(su > 0) || double.IsInfinity(su) ||
                !double.TryParse(row.Substring(c + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double sv) || !(sv > 0) || double.IsInfinity(sv))
                throw new UxException("--uv-scale takes MATERIAL=SU,SV (both > 0), not '" + row + "'");
            return (row.Substring(0, e), su, sv);
        }

        /// One --far-mask row 'MATERIAL=LOW/HIGH/BLUE@Y0:Y1': the far-scenery land material, the three colours (r,g,b in 0..255) and the Untamed
        /// heights of the height factor (Pine Lakes' PL_LndMrk pixel shader: lerp(lerp(M.r, lerp(LOW, HIGH, sat((y - 950) / 150)), M.g), BLUE, M.b)).
        internal static (string material, double[] low, double[] high, double[] blue, double y0, double y1) ParseFarMask(string row)
        {
            int e = row.IndexOf('='), a = row.LastIndexOf('@'); var col = new double[3][]; double y0 = 0, y1 = 0;
            bool ok = e > 0 && a > e + 1 && a < row.Length - 1;
            if (ok)
            {
                string[] cs = row.Substring(e + 1, a - e - 1).Split('/'), ys = row.Substring(a + 1).Split(':');
                ok = cs.Length == 3 && ys.Length == 2 && double.TryParse(ys[0], NumberStyles.Float, CultureInfo.InvariantCulture, out y0) &&
                    double.TryParse(ys[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y1) && y1 > y0;
                for (int k = 0; ok && k < 3; k++)
                {
                    string[] c = cs[k].Split(','); col[k] = new double[3]; ok = c.Length == 3;
                    for (int j = 0; ok && j < 3; j++)
                        ok = double.TryParse(c[j], NumberStyles.Float, CultureInfo.InvariantCulture, out col[k][j]) && col[k][j] >= 0 && col[k][j] <= 255;
                }
            }
            if (!ok) throw new UxException("--far-mask takes MATERIAL=LOW/HIGH/BLUE@Y0:Y1 (three colours r,g,b in 0..255, Y1 > Y0), not '" + row + "'");
            return (row.Substring(0, e), col[0], col[1], col[2], y0, y1);
        }

        /// vars(o) of the reference, for build_info.json (the switches this port has).
        public JObj Record(UxLevelRow lv)
        {
            var o = new JObj();
            void S(string k, object v) => o.items.Add(new KeyValuePair<string, object>(k, v));
            S("alpha", alpha); S("alpha_source", alphaSource); S("anchor_move", anchorMoves.Length == 0 ? null : (object)new List<object>(anchorMoves)); S("bale_base", baleBase);
            S("bale_edge_clear", baleEdgeClear); S("bale_reseat", baleReseat); S("bale_trigger_move", baleTriggerMove); S("bales", bales); S("base", "stock");
            S("base_cameraflash", baseCameraflash); S("base_layout", baseLayout); S("base_level", baseLevel); S("base_scripts", baseScripts); S("blend", blend);
            S("buried", buried); S("composite", composite); S("crowd_off", crowdOff); S("crowd_tier", crowdTier); S("deck_norespawn", deckNorespawn);
            S("diffuse_pick", diffusePick); S("dirt_look", dirtLook); S("dirt_tint", DirtTint); S("drop_gate_top", dropGateTop); S("dropgate_materials", dropgateMaterials); S("ec_water", ecWater);
            S("ec_water_depth", double.IsNaN(ecWaterDepth) ? (object)"untamed" : ecWaterDepth); S("ec_water_kit_order", ecWaterKitOrder); S("ec_water_look", ecWaterLook);
            S("ec_water_reflection", ecWaterReflection); S("ec_water_shore", ecWaterShore);
            S("ec_water_splash", ecWaterSplash); S("fr_clearance", frClearance); S("gate_patch", gatePatch); S("group_number", groupNumber); S("hb_freeride", hbFreeride);
            S("hf_params", HfParams); S("kind", "sx"); S("lappacing", lappacing); S("legacy_defaults", false); S("level", UxCommon.LevelKey(lv)); S("literal_albedo", literalAlbedo);
            S("massive_ads", massiveAds); S("mipfilter", mipfilter); S("no_cameraflash", noCameraflash); S("nrm_off", nrmOff); S("occ_map", occMap); S("pop_clip", popClip);
            S("prelit_off", prelitOff); S("prims_to_22", false);
            if (resetZones.Length > 0) S("reset_zones", new List<object>(resetZones));   // only when set: the other tracks' records stay as they were
            S("rigid_models", rigidModels); S("safe", false); S("screen_light", screenLight); S("screens", screens);
            S("slot", (long)slot); S("split_gate", splitGate); S("startgate_visual", startgateVisual); S("static_bales", staticBales); S("static_pop", staticPop);
            S("tdf_pad", tdfPad); S("tex_max", texMax == 0 ? null : (object)(long)texMax); S("tuff_collision", tuffCollision); S("tuff_wraps", tuffWraps); S("type9", type9);
            S("zones", zones); S("zones_fill", new List<object> { (long)zonesFill[0], (long)zonesFill[1], (long)zonesFill[2], (long)zonesFill[3] });
            if (national)
            {   // DESIGN 24: the reference writes vars(o), so a national's record also carries the national switches (a stadium's stays as it was)
                List<object> Ls(string[] v) { var l = new List<object>(); foreach (string s in v) l.Add(s); return l; }
                object N(double? v) => v == null ? null : (object)v.Value;
                S("ai_limits", aiLimits); S("ai_limits_alat", N(aiLimitsAlat)); S("ai_limits_override", Ls(aiLimitsOverride)); S("ai_limits_rule", aiLimitsRule);
                S("ai_limits_scale", aiLimitsScale); S("ai_limits_vn_margin", N(aiLimitsVnMargin)); S("backdrop", backdrop); S("dress", Ls(dress));
                if (dropModels.Length > 0) S("drop_models", Ls(dropModels));      // M14 follow-up (recorded only when set: the other builds' records are unchanged)
                if (farDetail.Length > 0) S("far_detail", Ls(farDetail));      // only when given: every other build's record stays as it was
                if (farDetailCentre) S("far_detail_centre", true);              // (the same)
                if (farDetailFade) S("far_detail_fade", true);                  // (the same)
                if (farRoad.Length > 0) S("far_road", Ls(farRoad));             // (the same)
                if (farMask != null) S("far_mask", farMask);                    // (the same)
                if (farDetailPlanar.Length > 0) S("far_detail_planar", Ls(farDetailPlanar));    // (the same)
                if (partOwn.Length > 0) S("part_own", Ls(partOwn));             // (the same)
                if (uvScale.Length > 0) S("uv_scale", Ls(uvScale));             // (the same)
                S("far_tint", farTint);
                S("far_tint_blend", Ls(farTintBlend)); S("finish_respawn", finishRespawn);
                if (finishRespawnRunup > 0) S("finish_respawn_runup", finishRespawnRunup);      // only when given: every other build's record stays as it was
                S("flagger", flagger); S("forest", forest); S("forest_species", forestSpecies);
                S("glass_map", glassMap); S("groove_auto", grooveAuto); S("ground_colour", groundColour); S("ground_detail", groundDetail); S("ground_k", N(groundK));
                S("hf_gate_pad", N(hfGatePad)); S("hf_under_parts", hfUnderParts); S("intro_follow", introFollow); S("intro_lift", introLift); S("intro_yaw", introYaw);
                S("keep_far_scenery", Ls(keepFarScenery)); if (lampGlow != "off") S("lamp_glow", lampGlow); S("level_env", levelEnv); S("level_env_hdr", levelEnvHdr); S("lod_models", lodModels); S("lzx_core_safe", lzxCoreSafe);
                S("massive_ads_skip", massiveAdsSkip == null ? null : Ls(massiveAdsSkip)); S("material_map", Ls(materialMap)); S("nat_water_clip", natWaterClip);
                S("nat_water_dry_course", natWaterDryCourse); S("nat_water_far", natWaterFar);
                if (natWaterMask.Length > 0) S("nat_water_mask", Ls(natWaterMask));     // (only when given: every other build's record stays as it was)
                S("nat_water_reach", N(natWaterReach)); S("nat_water_seed", Ls(natWaterSeed));
                if (natWaterRiver.Length > 0) S("nat_water_river", Ls(natWaterRiver));      // only when given: every other build's record stays as it was
                S("nat_water_skip", Ls(natWaterSkip)); S("nat_water_tilt", Ls(natWaterTilt)); S("norespawn_nodes", Ls(norespawnNodes)); S("offtrack_window", N(offtrackWindow));
                S("part_look", partLook); S("prop_move", Ls(propMove)); S("render_only", Ls(renderOnly)); S("reseat_on_ground", Ls(reseatOnGround));
                if (!UxCommon.IsFmxWorld(lv)) S("ruts", ruts);      // (M14; a freestyle world has no race line: refused there, its record unchanged)
                S("shortcut_markers", shortcutMarkers); S("shortcut_min_gain", shortcutMinGain); S("steep_norespawn", N(steepNorespawn)); S("steep_norespawn_mode", steepNorespawnMode);
                S("tdf_edge_pull", Ls(tdfEdgePull));
                if (tdfUnlinkSections == null) S("tdf_unlink_sections", null);
                else { var l = new List<object>(); foreach (int s in tdfUnlinkSections) l.Add((long)s); S("tdf_unlink_sections", l); }
                o.items.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));          // OrderedDict(sorted(vars(o).items())); no duplicate keys
            }
            S("packing", packing);
            return o;
        }
    }

    /// What a build returns.
    public sealed class UxBuildResult
    {
        /// The release-form folder and the slot name (Beta_Sx_Track_Slot_1).
        public string folder, slot;
        /// File name -> size / sha256 of every file of the folder but sha256.txt.
        public readonly List<(string name, long bytes, string sha256)> files = new List<(string, long, string)>();
        /// build_info.json (also in the work store): the reference's record of the build.
        public JObj info;
        /// Seconds: the whole build; per step ('level', 'terrain', ... 'entities', 'race', 'assemble', 'assets', 'write', 'package').
        public double seconds; public readonly List<KeyValuePair<string, double>> steps = new List<KeyValuePair<string, double>>();
        /// The package: logical bytes of its resources and the bytes written.
        public long logicalBytes, packageBytes; public int assets;
        public List<string> warnings = new List<string>();
    }

    /// What every build of one session shares: the stock bases' assets, the always-loaded databases, the animation sets and the race
    /// template of a Reflex library (read once; the builds only read them). The stock bases are keyed by level: SX_FortDodge (the stadiums
    /// and arenas, read when the session starts) and NAT_Bedford (the nationals, DESIGN 24: read on the first For("NAT_Bedford")).
    public sealed class UxBuildShared
    {
        public readonly UxStock stock; public readonly IUxLibrary library;
        /// The default base (UxBase.DEFAULT_STOCK_LEVEL, SX_FortDodge): For(DEFAULT_STOCK_LEVEL)'s fields.
        public readonly UxBase.Descriptor @base;
        public readonly UxTrackSet ts; public readonly UxTemplateAssets TA;
        /// One stock base of the session: its descriptor (race kit), its package's assets and their logical-bytes cache.
        public sealed class BaseShare
        {
            public readonly UxBase.Descriptor @base; public readonly UxTrackSet ts; public readonly UxTemplateAssets TA;
            internal BaseShare(UxStock stock, string level)
            {
                @base = UxBase.Resolve(level);
                ts = stock.BaseSet(@base.stem);
                TA = new UxTemplateAssets(ts);
            }
        }
        readonly Dictionary<string, BaseShare> _bases = new Dictionary<string, BaseShare>(StringComparer.Ordinal);
        Dictionary<(string name, string type), string> _globals; UxBase.AnimSetTable _animSets; Dictionary<string, string> _sessionAnims; UxRaceTemplate _raceTemplate;
        UxEntities.Prototypes _protos;
        readonly object _gate = new object();
        public UxBuildShared(UxStock stock)
        {
            this.stock = stock ?? throw new UxException("the builder needs the player's Reflex library");
            library = stock.library;
            var fd = new BaseShare(stock, UxBase.DEFAULT_STOCK_LEVEL);
            _bases[UxBase.DEFAULT_STOCK_LEVEL] = fd;
            @base = fd.@base; ts = fd.ts; TA = fd.TA;
        }
        /// The shared stock base of a level (SX_FortDodge, NAT_Bedford), read from the library on first use.
        public BaseShare For(string baseLevel)
        {
            lock (_gate)
            {
                if (!_bases.TryGetValue(baseLevel, out var b)) _bases[baseLevel] = b = new BaseShare(stock, baseLevel);
                return b;
            }
        }
        public Dictionary<(string name, string type), string> Globals { get { lock (_gate) return _globals ?? (_globals = UxBuildAssets.GlobalAssets(library)); } }
        public UxBase.AnimSetTable AnimSets(UxPaths paths) { lock (_gate) return _animSets ?? (_animSets = UxBase.AnimSets(library, paths)); }
        public Dictionary<string, string> SessionAnims { get { lock (_gate) return _sessionAnims ?? (_sessionAnims = UxBase.SessionAnims(library)); } }
        public UxRaceTemplate RaceTemplate { get { lock (_gate) return _raceTemplate ?? (_raceTemplate = new UxRaceTemplate(stock)); } }
        readonly Dictionary<string, UxRaceTemplate> _raceTemplates = new Dictionary<string, UxRaceTemplate>(StringComparer.Ordinal);
        /// The race template of a stock base level (SX_FortDodge = RaceTemplate; NAT_Bedford for the nationals), read on first use.
        public UxRaceTemplate RaceTemplateFor(string baseLevel)
        {
            if (baseLevel == UxBase.DEFAULT_STOCK_LEVEL) return RaceTemplate;
            lock (_gate)
            {
                if (!_raceTemplates.TryGetValue(baseLevel, out var t)) _raceTemplates[baseLevel] = t = new UxRaceTemplate(stock, baseLevel);
                return t;
            }
        }
        public UxEntities.Prototypes Prototypes { get { lock (_gate) return _protos ?? (_protos = new UxEntities.Prototypes(stock)); } }
    }

    /// ux_build_track.py: the Builder.
    public static class UxBuildTrack
    {
        public const string TOOL = "ux_build_track.py", SCHEMA = "ux_build_track/1";
        /// The reference this port mirrors: ux_build_track.py of 2026-11-11 13:41 (md5), with ux_water.py a51b3d57 and ux_dirtlook.py
        /// 566533af: the builder of capitalcity-v5, columbus-v6, denton-v5, harrispark-v6, foothills-v6, weststone-v5, jefferson-v5,
        /// wilford-v5, bridgeport-v5, fairview-v6 and lincoln-v6; norton-v7 was built by its predecessor 67ffbe75 (the dirt look
        /// without the shore colour, which Norton has no water for). With dirtLook = ecWaterShore = "untamed" it writes what
        /// 60ba557d wrote: norton-v6, capitalcity-v4, columbus-v5, denton-v4, harrispark-v5, foothills-v5, weststone-v4,
        /// jefferson-v4, wilford-v4, bridgeport-v4, fairview-v5, lincoln-v5.
        /// Since the water-glare round (2026-11-12) the reference is 15fa7970 with ux_water.py 1fc7f0da: fairview-v7 and lincoln-v7 (the
        /// water reflects a copy of the level cube with the stadium lights dimmed); ecWaterReflection = "level" writes fairview-v6 /
        /// lincoln-v6. The ten stadiums without water are unchanged.
        /// Since the freestyle round (2026-11-12) the reference is the merged tools' 1ef081f1 (tools-fmx2): the four freestyle arenas
        /// (westlake-v3 ... rbwcenter-v3, free-ride builds in a Beta_Fmx slot) and, unchanged, every stadium and the Minimoto arenas.
        public const string REFERENCE_TOOL_MD5 = "1ef081f19405e97c17b69da30f201ec0";
        /// The version of this port's outputs: part of the stage stamp (a change here makes every staged stage output stale).
        /// 2 = the dirt-look rounds (the default ground and shore colour changed); 3 = the water-glare round (the arenas' reflection cube);
        /// 4 = the freestyle round (the free-ride arenas; duplicate collision triangles dropped on every level); 5 = on one branch the nationals (the
        /// terrain stage writes terrain/nat_ground/ (UxNatGroundMaps) and the level stage's key carries the national options; every stadium's
        /// track files as /4), on the other the deformation round (the flat SoftnessMask is the base's own value, BaseSoftness: ruts as deep as
        /// a stock track's), so a manifest's /5 does not say which; 6 = on one branch the freestyle worlds' boundary (UNTAMED_FMX_OUTDOOR.md
        /// section 8), on the other the ground-overlay round (Untamed's painted ruts and jump-side dirt baked for the client, UxGroundOverlay);
        /// 7 = the two lines merged: every track's package carries its base's softness (stadiums, arenas, nationals, worlds, the compound) and
        /// every stadium's the ground overlay; a national's softness is a map (NatSoftness) and Sutherlin Valley and Greenfield carry the
        /// overlay too. A stadium's track files are the other branch's /6's (THQ Spectrum's are not: this branch's freestyle work); a
        /// national's, a world's and the compound's are no older version's (UntamedImporter.SameTrackFiles).
        /// 8 = that /7 merged with the visual review's /7 (another converter under the same number: the outdoor worlds' baked volume shadow, the
        /// stadiums' machinery paint, every race track's gate riders' start-line clips, the worn race line, Bedford's rut layers, the terrain
        /// items; UNTAMED_NATIONALS.md M14): every kind's track files are this version's alone, so no older number is the same
        /// (UntamedImporter.SameTrackFiles).
        /// 9 = the reset-zone round (Fairview's two track cuts painted as reset terrain, UxResetZones): only Fairview's track files change
        /// (UntamedImporter.SameTrackFiles).
        /// 10 = Lincoln Memorial Arena's reset zone (the border log left of its log whoops, UxResetZones): only Lincoln's track files change
        /// (UntamedImporter.SameTrackFiles).
        /// 11 = the Loading Compound Race's tuff block walls in place of its yellow stakes (2026-12-14, UxAuthored.Markers.cs BlockWalls):
        /// only compound-race's track files change (UntamedImporter.SameTrackFiles). The rebuild itself shipped under /10, so a /10 import
        /// of compound-race holds either build; the number is raised so that an import of the old one is offered again.
        /// 12 = the free ride maps one to one with Untamed's free ride (2026-12-15, UxFrDress: the players' report that opencross and
        /// waypoint props block the free ride lines, then the owner's rule): no opencross or waypoint race sub-scene in the merge, and
        /// nothing that is in neither the Base nor the FreeRide sub-scene. Only the ten free ride maps' track files change
        /// (UntamedImporter.SameTrackFiles).
        public const string PORT = "UxBuildTrack/12";
        public static readonly string[] SUFFIXES = { "", "Base", "FreeRide", "SectionRace", "-sx" };
        static readonly string[] STRIP = { "CollisionRSData", "ModelRSData" };
        static readonly string[] KEEP_NAMES = { "TO_StartingGate" };
        static readonly string[] TEMPLATE_Y_ENTITIES = { "VolumeFogRSData", "ShadowMapRSData", "ReflectionMapGenRSData", "LevelAmbientAudioZoneRSData", "SkyRSData" };
        /// TERRAIN_TEXTURES: role -> (WP6 file or null = the top-down, size, DXT5).
        static readonly (string role, string file, int size, bool dxt5)[] TERRAIN_TEXTURES =
        {
            ("Custom_TopDown", null, 2048, false), ("Custom_DetailMasks", "detailmask.png", 2048, true), ("Custom_Base", "base.png", 1024, true),
            ("Custom_Dirt_R", "dirt_r.png", 1024, true), ("Custom_Dirt_G", "dirt_g.png", 1024, true), ("Custom_Dirt_B", "dirt_b.png", 1024, true),
        };
        /// --dirt-tint const: the HuCkiT free-ride template's usr_dirt_tint_color as a constant.
        public static readonly float[] DIRT_TINT_CONST = { 0.329f, 0.290f, 0.239f, 1.0f };
        /// --hf-params today: the HF material's detail tiling and bump scale every earlier build shipped.
        public static readonly (string name, float[] value)[] HF_PARAMS_TODAY = { ("usr_detail_tile", new[] { 100.0f, 64.0f, 50.0f, 75.0f }), ("usr_bump_scalar", new[] { 0.2f, 0.2f, 0.2f, 0.2f }) };
        public static readonly int[] ZONES_FILL_DEFAULT = { 2, 0, 0, 0 };
        public static readonly int[] CHROMLUM_CONST_RGBA = { 0, 0, 0, 127 };
        /// A free ride world's SoftnessMask off its course: the 16, 16, 16 every free ride build shipped (Del Sol's approved rut world among them).
        /// Its ground is the mesh: the heightfield is a token far under it, or on a course-heightfield world the course (SOFTNESS_COURSE) with a
        /// ring 0.1 ft under the mesh, where the base's softness (BaseSoftness, about 8 x the depth cap) could lift a berm through the mesh.
        /// An authored open run (UxAuthored.IsOpenRun: the waypoint runs on a free ride world's 2 ft heightfield) takes it too, on its whole
        /// ground and with no national softness map: its ground is that heightfield, and with the base's 126, 126, 0 (about 8 x the depth
        /// cap of 16) riders dug into Split Oak's ford until they stalled in it (118 of 190 resets there in 12 riders, splitoak-road-right,
        /// 2026-12-02; the runs' own branches shipped 16, 16, 16: 3 of 83).
        public static readonly int[] SOFTNESS_FR_RGB = { 16, 16, 16 };
        /// The flat SoftnessMask a track gets (terrain deformation: R = dig rate, G = depth cap, B = berm brush): the most common texel of
        /// its base's own mask, so the dirt ruts as on the stock track it is built on (SX_FortDodgeA_DEF: 101, 102, 0; a national base
        /// gives its own, NAT_BE_DEF 126, 126, 0: 83.6 % of Bedford's texels, the rest within a few steps of it and none at 0). Builds up to
        /// UxBuildTrack/4 (and this branch's /5 and /6) wrote 16, 16, 16: about 1/6 of a stock stadium's ruts, 1/8 of a stock national's.
        /// A national's mask is not flat: NatSoftness.
        public static int[] BaseSoftness(byte[] stockMask)
        {
            var im = UxDirtLook.Decode(stockMask);
            var n = new Dictionary<int, int>(); int best = 0, bestN = 0;
            for (int i = 0; i + 2 < im.data.Length; i += im.c)
            {
                int k = im.data[i] << 16 | im.data[i + 1] << 8 | im.data[i + 2];
                n.TryGetValue(k, out int c); n[k] = ++c;
                if (c > bestN || (c == bestN && k < best)) { best = k; bestN = c; }
            }
            return new[] { best >> 16, best >> 8 & 255, best & 255 };
        }
        /// A national's SoftnessMask (not in the reference; UxBuildTrack/7): the base's own value (BaseSoftness) where the heightfield is dirt, grass
        /// or sand, and 0, 0, 0 (no dig, no berm: fx_deform's depth cap soft_g is 0) where the ground must not rut:
        ///   rock      the DetailMask's rock layer at the zones' rock weight or more (UxDirtLook.NatZones' own rock rule: Untamed's rock / cliff
        ///             materials off the track)
        ///   parts     every heightfield cell under a visible drawn terrain part (the rock the rider rides on its own collision, a deck over a
        ///             tunnel: the game stamps the heightfield under any wheel contact, whatever the wheel stands on), one texel wider
        ///   erased    the bump eraser's samples (--hf-under-parts erase: the heightfield hidden just under the rock; a berm stamp there would
        ///             lift it through the rock as the bump models did)
        /// mask8: the DetailMask (G x G x 4, the client grid); covered / erased: hfN x hfN (the DISP's order) or null. The texture is G x G on
        /// the client grid as the DetailMask (texel -> heightfield samples: UxDirtLook.ClientIndex).
        /// eventHard (G x G on the client grid, or null): an event course's hard ground on the heightfield (UxEvent.IsHard: the supermoto's
        /// asphalt, a paved road), 0, 0, 0 as well (UxEvent.SOFTNESS_HARD); counted as event_hard_texels, recorded only when given.
        public static (byte[] texture, JObj record) NatSoftness(int[] rgba, bool dxt5, byte[] mask8, int rockChannel, double rockW, bool[] erased, bool[] covered, int hfN, bool[] eventHard = null)
        {
            const int G = UxDirtLook.G; int c = dxt5 ? 4 : 3;
            UxBin.Require(mask8.Length == G * G * 4, "softness: the DetailMask is not G x G x 4");
            var kind = new byte[G * G];                       // 1 rock, 2 part, 4 erased, 8 an event course's hard ground
            for (int i = 0; i < G * G; i++) if (mask8[i * 4 + rockChannel] / 255.0 * UxDirtLook.MASK_SCALE >= rockW) kind[i] = 1;
            if (eventHard != null) { UxBin.Require(eventHard.Length == G * G, "softness: the event hard mask is not G x G"); for (int i = 0; i < G * G; i++) if (eventHard[i]) kind[i] |= 8; }
            if (erased != null || covered != null)
            {
                int[] ix = UxDirtLook.ClientIndex(hfN, hfN - 1);
                var part = new bool[G * G];
                for (int r = 0; r < G; r++)
                {
                    int r0 = ix[r], r1 = Math.Max(r0, r + 1 < G ? ix[r + 1] - 1 : hfN - 1);
                    for (int col = 0; col < G; col++)
                    {
                        int c0 = ix[col], c1 = Math.Max(c0, col + 1 < G ? ix[col + 1] - 1 : hfN - 1); bool e = false, p = false;
                        for (int rr = r0; rr <= r1; rr++)
                            for (int cc = c0; cc <= c1; cc++) { int j = rr * hfN + cc; if (erased != null && erased[j]) e = true; if (covered != null && covered[j]) p = true; }
                        if (e) kind[r * G + col] |= 4;
                        part[r * G + col] = p;
                    }
                }
                if (covered != null) { part = UxNd.BinaryDilation(part, G, G, 1); for (int i = 0; i < G * G; i++) if (part[i]) kind[i] |= 2; }
            }
            var px = new byte[G * G * c]; long nRock = 0, nPart = 0, nErased = 0, nHard = 0, nEvent = 0;
            for (int i = 0; i < G * G; i++)
            {
                int k = kind[i];
                if (k != 0) { nHard++; if ((k & 1) != 0) nRock++; if ((k & 2) != 0) nPart++; if ((k & 4) != 0) nErased++; if ((k & 8) != 0) nEvent++; if (dxt5) px[i * c + 3] = (byte)rgba[3]; continue; }
                for (int q = 0; q < c; q++) px[i * c + q] = (byte)rgba[q];
            }
            var rec = new JObj().Set("rule", "0, 0, 0 on rock (the DetailMask's rock layer >= " + rockW.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "), under the drawn terrain parts and on the eraser's samples").Set("hard_texels", nHard).Set("rock_texels", nRock).Set("part_texels", nPart).Set("erased_texels", nErased);
            if (eventHard != null) rec.Set("event_hard_texels", nEvent);
            return (nHard == 0 ? UxBase.ConstantTexture(rgba, G, G, dxt5) : UxBase.TexBc(new UxImage(px, G, G, c), dxt5), rec);
        }
        /// The SoftnessMask value on the course surface of a course-heightfield world (stock NAT_Concord's: the full rut depth and dig rate).
        public const int SOFTNESS_COURSE = 255;
        /// A rut world's shipped heights (UxCommon.FrRutWorlds) from the ground grid h (n x n, lifted): a course sample (px 1) keeps the
        /// ground; the FR_RUT_RING samples around the course lie FR_RUT_RING_DROP_FT under it (so the heightfield meets the mesh at the
        /// course's edge without a trench); every other sample lies FR_RUT_DIP_FT under the lowest ground of its 3 x 3 neighbours, rounded
        /// down to whole feet (it is never seen or ridden: the mesh ground lies over it; whole feet pack small), not under 0.
        /// low (UxTerrainStage.GROUND_LOW_FILE; null: none): the lowest ground triangle over each sample. Where the ground has layers the
        /// grid is an upper one (the rock roof over Del Sol's adobe ruins): off the course the 3 x 3 lowest counts those too, so the
        /// heightfield lies under the floor and not across the room (issue #58: it stood as a wall in the alcove's mouth and lifted a
        /// rider under the roof into the rock; the mesh map, whose heightfield is the flat token, never had it).
        public static double[] RutHeights(double[] h, int n, byte[] px, float[] low, out JObj rec)
        {
            long nLow = 0; double lowMax = 0;
            var keep = new bool[n * n]; long nKeep = 0;
            for (int i = 0; i < keep.Length; i++) if (px[i] != 0) { keep[i] = true; nKeep++; }
            bool[] near = UxNd.BinaryDilation(keep, n, n, UxCommon.FR_RUT_RING, false);
            var o = new double[n * n]; long nRing = 0;
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    int i = r * n + c;
                    if (keep[i]) { o[i] = h[i]; continue; }
                    if (near[i]) { o[i] = Math.Max(0.0, h[i] - UxCommon.FR_RUT_RING_DROP_FT); nRing++; continue; }
                    double m = h[i];
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || cc < 0 || rr >= n || cc >= n) continue;
                            double v = h[rr * n + cc]; if (v < m) m = v;
                        }
                    if (low != null)
                    {
                        double m0 = m;
                        for (int dr = -1; dr <= 1; dr++)
                            for (int dc = -1; dc <= 1; dc++)
                            {
                                int rr = r + dr, cc = c + dc;
                                if (rr < 0 || cc < 0 || rr >= n || cc >= n) continue;
                                double v = low[rr * n + cc]; if (v < m) m = v;      // (NaN: no ground triangle there, never lower)
                            }
                        if (Math.Floor(m - UxCommon.FR_RUT_DIP_FT) < Math.Floor(m0 - UxCommon.FR_RUT_DIP_FT)) { nLow++; if (m0 - m > lowMax) lowMax = m0 - m; }
                    }
                    o[i] = Math.Max(0.0, Math.Floor(m - UxCommon.FR_RUT_DIP_FT));
                }
            rec = new JObj().Set("course_samples", nKeep).Set("ring_samples", nRing).Set("ring", (long)UxCommon.FR_RUT_RING).Set("ring_drop_ft", UxCommon.FR_RUT_RING_DROP_FT)
                .Set("dip_ft", UxCommon.FR_RUT_DIP_FT).Set("samples_lowered_under_a_lower_ground_layer", nLow).Set("most_lowered_ft", Math.Round(lowMax, 2))
                .Set("rule", "CourseRuts: the ground grid on the course's samples, the ring just under the ground, the rest under the mesh ground (whole feet)");
            return o;
        }
        /// G_DL: the dirt-look stock map size (UxDirtLook.G).
        public const int G_DL = UxDirtLook.G;
        public static readonly (string name, string type) COLORREF_NEUTRAL = ("Editor_Default_White", "texture");
        static readonly (string name, string type)[] ORPHAN_CANDIDATES = { ("Custom_ShadowMap", "texture") };

        // ================================================================================================ entry points
        /// Converts one stadium. ctx: the disc level (ctx.disc), the stock library (ctx.stock) and the staging folder (ctx.work, the
        /// stage outputs and build_info.json); disc: the whole disc (the screen stills are made from two other levels' textures);
        /// outFolder: the release-form folder (created; an existing slot set of another name is refused). progress(fraction, text).
        public static UxBuildResult Build(UxContext ctx, UxDisc disc, UxTrackOptions options, string outFolder, Action<float, string> progress = null, CancellationToken cancel = default,
            UxBuildShared shared = null)
        {
            if (ctx == null || ctx.disc == null || ctx.stock == null || ctx.work == null) throw new UxException("the builder needs a disc level, the stock library and a work store");
            options = options ?? UxTrackOptions.ForLevel(ctx.disc.lv);
            options.Validate(ctx.disc.lv);
            if (cancel == default) cancel = ctx.cancel; else if (ctx.cancel == default) ctx.cancel = cancel;      // the stages take the context's token
            var b = new Builder(ctx, disc, options, shared ?? new UxBuildShared(ctx.stock), progress, cancel);
            return b.Run(outFolder);
        }

        /// The same with the whole disc taken from the level's own volume (ctx.disc was opened from it).
        public static UxBuildResult Build(UxContext ctx, UxTrackOptions options, string outFolder, Action<float, string> progress = null, CancellationToken cancel = default)
        {
            if (ctx == null || ctx.disc == null) throw new UxException("the builder needs a disc level");
            return Build(ctx, new UxDisc(ctx.disc.volume, ctx.disc.directory, ctx.disc.root), options, outFolder, progress, cancel, null);
        }

        // ================================================================================================ S7 hooks (DESIGN 24.18 / 24.22)
        /// The scene entities of `items` whose Id is the Untamed id + UxEntities.ID_OFFSET, with their Matrix prop.
        static List<UxElem> ItemsWithId(List<KeyValuePair<string, UxElem>> items, long uid, out List<UxElem> matrices)
        {
            var hits = new List<UxElem>(); matrices = new List<UxElem>();
            foreach (var kv in items)
            {
                var P = UxEntities.PropsOf(kv.Value);
                if (!P.Has("Id") || !P.Has("Matrix")) continue;
                if (UxJson.Int(UxEntities.GetValue(P["Id"])) != uid + UxEntities.ID_OFFSET) continue;
                hits.Add(kv.Value); matrices.Add(P["Matrix"]);
            }
            return hits;
        }
        static double[] MatrixValue(object v)
        {
            if (v is double[] d) return (double[])d.Clone();
            var l = (System.Collections.IList)v; var r = new double[l.Count];
            for (int i = 0; i < r.Length; i++) r[i] = UxJson.Num(l[i]);
            return r;
        }

        /// reseat_on_ground: --reseat-on-ground ID lifts (or lowers) every scene entity of these Untamed ids by one dy so the least-buried
        /// bottom point of its Untamed collision (the vertices within 0.5 ft of its lowest point, lifted) meets the heightfield: a prop the HF
        /// crop / lift left sunk stands on the ground again. The HF is terrain/hf.npy sampled as ux_ailimits._hf_sampler (clamped bilinear);
        /// dy = min(H(x, z) - y) over those points; M[13] = float32(M[13] + dy). Returns the rollout record {str(id): {dy, dy_exact,
        /// bottom_points, buried_before, entities}}.
        public static JObj ReseatOnGround(UxDiscLevel disc, UxWork work, string terrainDir, List<KeyValuePair<string, UxElem>> items, IList<long> uids,
            Action<string> log = null, CancellationToken cancel = default)
        {
            var rec = new JObj();
            if (uids == null || uids.Count == 0) return rec;
            double[] h = UxEntities.ReadNpy(work.ReadBytes(terrainDir + "/hf.npy"), out int[] shape);
            UxBin.Require(shape.Length == 2 && shape[0] == shape[1], "hf.npy is not a square 2-D array");
            int n = shape[0]; double hres = UxCommon.HfRes(disc.lv);
            double H(double x, double z)
            {
                double c = x / hres + n / 2.0 - 0.5, r = n / 2.0 - 0.5 - z / hres;
                int c0 = (int)UxNp.Clip(Math.Floor(c), 0, n - 2), r0 = (int)UxNp.Clip(Math.Floor(r), 0, n - 2);
                double fc = UxNp.Clip(c - c0, 0, 1), fr = UxNp.Clip(r - r0, 0, 1);
                return (h[r0 * n + c0] * (1 - fc) + h[r0 * n + c0 + 1] * fc) * (1 - fr) + (h[(r0 + 1) * n + c0] * (1 - fc) + h[(r0 + 1) * n + c0 + 1] * fc) * fr;
            }
            var cw = UxEntities.LevelCollisionWorld(disc, work.ReadJsonObj("level.json"), cancel);
            var parts = new List<string>();
            foreach (long uid in uids)
            {
                var P = new List<double>();        // the owner's triangles, reshape(-1, 3)
                for (int t = 0; t < cw.n; t++) if (cw.owner[t] == uid) for (int k = 0; k < 9; k++) P.Add(cw.tris[9 * t + k]);
                if (P.Count == 0) throw new UxException("--reseat-on-ground " + I(uid) + ": no collision for that Untamed id");
                double ymin = double.PositiveInfinity; for (int i = 1; i < P.Count; i += 3) if (P[i] < ymin) ymin = P[i];
                double lim = ymin + 0.5; long nlow = 0; double dy = double.PositiveInfinity, bmax = double.NegativeInfinity;
                for (int i = 0; i < P.Count; i += 3)
                {
                    if (!(P[i + 1] <= lim)) continue;
                    double b = H(P[i], P[i + 2]) - P[i + 1];
                    nlow++; if (b < dy) dy = b; if (b > bmax) bmax = b;
                }
                var hits = ItemsWithId(items, uid, out var mprops);
                if (hits.Count == 0) throw new UxException("--reseat-on-ground " + I(uid) + ": no scene entity with id " + I(uid + UxEntities.ID_OFFSET));
                foreach (var mp in mprops)
                {
                    var M = MatrixValue(UxEntities.GetValue(mp));
                    M[13] = (double)(float)(M[13] + dy);
                    UxEntities.SetValue(mp, M);
                }
                rec.Set(I(uid), new JObj().Set("dy", UxNp.PyRound(dy, 3)).Set("dy_exact", dy).Set("bottom_points", nlow)
                    .Set("buried_before", new List<object> { UxNp.PyRound(dy, 2), UxNp.PyRound(bmax, 2) }).Set("entities", (long)hits.Count));
                // '%+.2f' % round(dy, 3): the sign is dy's sign bit (round keeps it, -0.0 included), the digits the correctly rounded '%.2f'
                parts.Add(I(uid) + " dy " + (BitConverter.DoubleToInt64Bits(dy) < 0 ? "-" : "+") + UxRaceNum.PyFixed(UxNp.PyRound(dy, 3), 2).TrimStart('-') + " ft");
            }
            log?.Invoke("reseat on ground: " + string.Join(", ", parts));
            return rec;
        }

        /// prop_moves: --prop-move UNTAMED_ID=dx,dy,dz translates that entity (e.g. a trash barrel standing in a tree trunk) by the offset,
        /// M[12 + k] = float32(M[12 + k] + d[k]). Returns {id: (dx, dy, dz)} in argument order (the rollout and the forest's prop_moves).
        public static List<KeyValuePair<long, double[]>> PropMoves(List<KeyValuePair<string, UxElem>> items, IList<string> specs, Action<string> log = null)
        {
            var rec = new List<KeyValuePair<long, double[]>>();
            foreach (string sp in specs ?? new string[0])
            {
                int eq = sp.IndexOf('=');
                if (eq < 0) throw new UxException("--prop-move '" + sp + "': want ID=dx,dy,dz");
                string[] v = sp.Substring(eq + 1).Split(',');
                var d = new double[v.Length]; for (int i = 0; i < v.Length; i++) d[i] = UxJson.ParseDouble(v[i].Trim());
                UxBin.Require(d.Length >= 3, "--prop-move '" + sp + "': want ID=dx,dy,dz");
                long uid = long.Parse(sp.Substring(0, eq).Trim(), CultureInfo.InvariantCulture);
                var hits = ItemsWithId(items, uid, out var mprops);
                foreach (var mp in mprops)
                {
                    var M = MatrixValue(UxEntities.GetValue(mp));
                    for (int k = 0; k < 3; k++) M[12 + k] = (double)(float)(M[12 + k] + d[k]);
                    UxEntities.SetValue(mp, M);
                }
                if (hits.Count == 0) throw new UxException("--prop-move " + I(uid) + ": no scene entity with id " + I(uid + UxEntities.ID_OFFSET));
                int at = rec.FindIndex(kv => kv.Key == uid);
                if (at >= 0) rec[at] = new KeyValuePair<long, double[]>(uid, d); else rec.Add(new KeyValuePair<long, double[]>(uid, d));
            }
            if (rec.Count > 0)
            {
                var sb = new StringBuilder("{");
                for (int i = 0; i < rec.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(I(rec[i].Key)).Append(": (");
                    for (int k = 0; k < rec[i].Value.Length; k++) { if (k > 0) sb.Append(", "); sb.Append(UxRaceNum.PyRepr(rec[i].Value[k])); }
                    sb.Append(rec[i].Value.Length == 1 ? ",)" : ")");
                }
                log?.Invoke("prop moves: " + sb.Append('}'));
            }
            return rec;
        }

        /// race_line_tuning (DESIGN 24.17 / 24.21): the race line after S8, in the builder's fixed order: --tdf-edge-pull (UxNational.EdgePull,
        /// first: the limits see the pulled edges), --ai-limits auto (UxAiLimits.ComputeV5 + Apply; --ai-limits-alat / -vn-margin / -override),
        /// --offtrack-window, --steep-norespawn (+ mode), --norespawn-nodes, --finish-respawn pull | pull-anchor, --shortcut-markers auto
        /// (+ --shortcut-min-gain). The heightfield is terrain/hf.npy. Records race['ai_tuning'] {schema, md5_before, edge_pull, limits, window,
        /// steep_norespawn, norespawn_nodes, finish_respawn, shortcut_markers, md5_after} and replaces race['tdf']['facts'] with the tuned tdf's;
        /// returns the tuned bytes (every later step reads these). Every option off: the input, race untouched.
        public static byte[] RaceLineTuning(UxWork work, string terrainDir, UxTrackOptions o, JObj race, byte[] tdf, Action<string> log = null)
        {
            bool limOn = o.aiLimits == "auto" || o.aiLimitsOverride.Length > 0;
            bool marks = o.shortcutMarkers == "auto", fpull = o.finishRespawn == "pull" || o.finishRespawn == "pull-anchor";
            if (!limOn && o.offtrackWindow == null && o.steepNorespawn == null && o.norespawnNodes.Length == 0 && o.tdfEdgePull.Length == 0 && !marks && !fpull)
                return tdf;
            double[] h = UxEntities.ReadNpy(work.ReadBytes(terrainDir + "/hf.npy"), out int[] shape);
            UxBin.Require(shape.Length == 2 && shape[0] == shape[1], "hf.npy is not a square 2-D array");
            var H = new UxAiLimits.HfSampler(h, shape[0]);
            var rec = new JObj().Set("schema", UxAiLimits.SCHEMA).Set("md5_before", UxBin.Md5(tdf));
            if (o.tdfEdgePull.Length > 0)
            {   // Clearwater: corridor edges pulled in first (the limits see them)
                tdf = UxNational.EdgePull(tdf, o.tdfEdgePull, out var er);
                rec.Set("edge_pull", new JObj().Set("specs", Strs(o.tdfEdgePull)).Set("nodes", er));
            }
            // phase W: a waypoint race (race.json tdf.event.kind): its tdf is unlinked pieces round a chute, not a lap (UxEvent "phase W")
            bool wp = UxJson.Get(race, "tdf", "event", "kind") as string == UxCommon.WAYPOINT_KIND;
            if (limOn && wp)
            {   // a waypoint race: the v5 rule on every chain of pieces as an open path (UxAiLimits.ComputeV5Pieces): take-offs over the route's drops
                if (o.aiLimitsRule != "v5" || o.aiLimitsOverride.Length > 0) throw new UxException("a waypoint race takes --ai-limits auto --ai-limits-rule v5 without overrides");
                double? vnMargin = o.aiLimitsVnMargin != null && o.aiLimitsVnMargin.Value != 0 ? o.aiLimitsVnMargin : null;
                var lim = UxAiLimits.ComputeV5Pieces(tdf, H, o.aiLimitsScale, o.aiLimitsAlat, null, vnMargin, out JObj rep);
                tdf = UxAiLimits.Apply(tdf, lim, out var ch);
                var nodes = new List<object>();
                foreach (var c in ch)
                    nodes.Add("S" + I(UxJson.Int(c.Get("section"))) + " n" + I(UxJson.Int(c.Get("node"))) + " " + UxRaceNum.PyFixed(UxJson.Num(c.Get("after")), 1) + " (" + c.Get("why") + ")");
                rep.Set("changed", (long)ch.Count).Set("nodes", nodes);
                rec.Set("limits", rep);
            }
            else if (limOn)
            {
                if (o.aiLimitsRule != "v5") throw new UxException("--ai-limits-rule " + o.aiLimitsRule + " is not ported (v5)");
                double? vnMargin = o.aiLimitsVnMargin != null && o.aiLimitsVnMargin.Value != 0 ? o.aiLimitsVnMargin : null;     // passed only when truthy
                var lim = UxAiLimits.ComputeV5(tdf, H, o.aiLimitsScale, o.aiLimitsOverride, o.aiLimitsAlat, null, vnMargin, out JObj rep, UxJson.Get(race, "tdf", "event") != null);      // (an event course: the lap from G8, UxEvent)
                if (o.aiLimits != "auto")
                {
                    var only = new UxOrdered<(int s, int n), (double v, string why)>();
                    foreach (var kv in lim) if (kv.Value.why.StartsWith("override", StringComparison.Ordinal)) only[kv.Key] = kv.Value;
                    lim = only;
                }
                tdf = UxAiLimits.Apply(tdf, lim, out var ch);
                var nodes = new List<object>();
                foreach (var c in ch)
                    nodes.Add("S" + I(UxJson.Int(c.Get("section"))) + " n" + I(UxJson.Int(c.Get("node"))) + " " + UxRaceNum.PyFixed(UxJson.Num(c.Get("after")), 1) + " (" + c.Get("why") + ")");
                rep.Set("changed", (long)ch.Count).Set("nodes", nodes);
                rec.Set("limits", rep);
            }
            if (o.offtrackWindow != null)
            {
                tdf = UxAiLimits.Window(tdf, o.offtrackWindow.Value, out var before, out var after);
                rec.Set("window", new JObj().Set("before", before).Set("after", after));
            }
            if (o.steepNorespawn != null)
            {
                tdf = UxAiLimits.SteepNoRespawn(tdf, H, o.steepNorespawn.Value, o.steepNorespawnMode, out var recs, UxJson.Get(race, "tdf", "event") != null, wp);      // (an event course: every section when there is no chute; courses-b; a waypoint race: every piece)
                var nodes = new List<object>();
                foreach (var r in recs)
                    if (r.Get("changed") is bool b && b) nodes.Add("S" + I(UxJson.Int(r.Get("section"))) + " n" + I(UxJson.Int(r.Get("node"))) + " " + UxRaceNum.PyRepr(r.Get("grade")));
                rec.Set("steep_norespawn", new JObj().Set("grade", o.steepNorespawn.Value).Set("mode", o.steepNorespawnMode).Set("nodes", nodes));
            }
            if (o.norespawnNodes.Length > 0)
            {
                tdf = UxAiLimits.FlagNodes(tdf, o.norespawnNodes, out var recs);
                var nodes = new List<object>();
                foreach (var r in recs) if (r.Get("changed") is bool b && b) nodes.Add("S" + I(UxJson.Int(r.Get("section"))) + " n" + I(UxJson.Int(r.Get("node"))));
                rec.Set("norespawn_nodes", new JObj().Set("specs", Strs(o.norespawnNodes)).Set("nodes", nodes));
            }
            if (fpull)
            {
                tdf = UxAiLimits.FinishPull(tdf, H, o.steepNorespawn ?? UxAiLimits.STEEP_GRADE, o.finishRespawn == "pull-anchor" ? "anchor" : "own", out JObj fr, o.finishRespawnRunup);
                rec.Set("finish_respawn", fr);
            }
            if (marks && wp) rec.Set("shortcut_markers", new JObj().Set("skipped", "a waypoint race: the line between its gates is free (no lap to cut)"));
            else if (marks)
            {
                tdf = UxAiLimits.ShortcutMarkers(tdf, H, null, o.shortcutMinGain, UxAiLimits.MARK_GRADE_MAX, out var recs, out var cuts, UxJson.Get(race, "tdf", "event") != null);
                var nodes = new List<object>();
                foreach (var r in recs) nodes.Add("S" + I(UxJson.Int(r.Get("section"))) + " n" + I(UxJson.Int(r.Get("node"))) + " " + r.Get("sides"));
                rec.Set("shortcut_markers", new JObj().Set("min_gain_ft", o.shortcutMinGain).Set("cuts", (long)cuts.Count).Set("nodes", nodes));
            }
            rec.Set("md5_after", UxBin.Md5(tdf));
            ((JObj)race.Get("tdf")).Set("facts", UxRace.TdfFacts(tdf, out _, out _));
            race.Set("ai_tuning", rec);
            var parts = new List<string>();
            if (rec.Get("limits") is JObj lr && lr.Has("changed")) parts.Add(I(UxJson.Int(lr.Get("changed"))) + " AI limits");
            if (rec.Get("window") is JObj wr) { var a = (List<object>)wr.Get("after"); parts.Add("window " + UxRaceNum.PyRepr(a.GetRange(0, Math.Min(2, a.Count)))); }
            if (rec.Get("steep_norespawn") is JObj sr) parts.Add(((List<object>)sr.Get("nodes")).Count + " steep no-respawn nodes");
            if (rec.Get("edge_pull") is JObj ep) parts.Add("edge pull " + ((List<object>)ep.Get("specs")).Count + " spec(s)");
            log?.Invoke("race line tuning: " + string.Join("; ", parts));
            return tdf;
        }

        // ================================================================================================ small helpers
        static string I(long v) => v.ToString(CultureInfo.InvariantCulture);
        static string NameOf(UxElem e)
        {
            var p = UxPcScene.Prop(e, "Name");
            return p != null && p.children.Count > 0 ? p.children[0].value as string : null;
        }
        static long EntityId(UxElem e)
        {
            foreach (var a in e.attrs) if (a.name == "entityId" && a.raw != null && a.raw.Length >= 4) return UxBin.U32LE(a.raw, 0);
            return -1;
        }
        static string PyList(IEnumerable<string> items)
        {
            var sb = new StringBuilder("["); bool first = true;
            foreach (string s in items) { if (!first) sb.Append(", "); first = false; sb.Append('\'').Append(s).Append('\''); }
            return sb.Append(']').ToString();
        }
        static List<object> Strs(IEnumerable<string> s) { var l = new List<object>(); foreach (string x in s) l.Add(x); return l; }
        static List<object> Nums(IEnumerable<double> s) { var l = new List<object>(); foreach (double x in s) l.Add(x); return l; }
        static JObj Obj(object o) => o as JObj;
        static string K((string name, string type) k) => k.name + "." + k.type;

        /// ground_ft(h, grid, x, z): bilinear height of a heightfield (row 0 = +Z, col 0 = -X, pixel centres) at world (x, z).
        static double GroundFt(double[] h, int W, double grid, double x, double z)
        {
            double c = x / grid + W / 2.0 - 0.5, r = W / 2.0 - z / grid - 0.5;
            c = Math.Min(Math.Max(c, 0), W - 1); r = Math.Min(Math.Max(r, 0), W - 1);
            int c0 = (int)c, r0 = (int)r, c1 = Math.Min(c0 + 1, W - 1), r1 = Math.Min(r0 + 1, W - 1);
            double fc = c - c0, fr = r - r0;
            return (h[r0 * W + c0] * (1 - fc) + h[r0 * W + c1] * fc) * (1 - fr) + (h[r1 * W + c0] * (1 - fc) + h[r1 * W + c1] * fc) * fr;
        }

        /// tex_r32f(arr): a PC v4 R32F texture with a full point-sampled mip chain (the stock height map convention).
        public static byte[] TexR32F(float[] a, int h, int w)
        {
            int n = 0; for (int m = Math.Max(w, h); m > 0; m >>= 1) n++;          // int(math.log2(max(w, h))) + 1
            var mips = new List<byte[]>(n); var table = new List<(int size, int pitch)>(n);
            float[] cur = a; int ch = h, cw = w;
            for (int i = 0; i < n; i++)
            {
                var bytes = new byte[4 * cur.Length];
                for (int k = 0; k < cur.Length; k++) UxBin.PutF32(bytes, 4 * k, cur[k]);
                mips.Add(bytes); table.Add((bytes.Length, UxTex.PcPitch(UxTex.PC_R32F, Math.Max(1, w >> i))));
                if (i + 1 < n)
                {   // cur[::2, ::2]
                    int nh = (ch + 1) / 2, nw = (cw + 1) / 2; var nx = new float[nh * nw];
                    for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++) nx[y * nw + x] = cur[2 * y * cw + 2 * x];
                    cur = nx; ch = nh; cw = nw;
                }
            }
            return UxTex.BuildPc(new List<(int mips, int w, int h, byte[] fmt)> { (n, w, h, UxTex.PC_R32F) }, table, mips);
        }

        /// The volume shadow of a W x W heightfield (DISP units = ft / 2048; row 0 = north (+z), column 0 = west (-x), spacingFt per
        /// texel) for the sun direction (sx, sy, sz) (towards the sun, world axes): per texel the height of the shadow the terrain casts
        /// there, -1 where none. The client draws a texel lit when its height + 0.002 is above it (ReflexTerrainMaterial: visibility =
        /// 500 x (height + 0.002 - shadow)). One sweep from the sun's side along the sun's major grid axis: S(p) = max(H(q), S(q)) -
        /// L tan(elevation) / 2048, q the point one step (L ft) towards the sun, linear on the minor axis; nothing casts from outside.
        public static float[] VolumeShadow(float[] h, int W, double sx, double sy, double sz, double spacingFt)
        {
            var s = new float[h.Length];
            for (int i = 0; i < s.Length; i++) s[i] = -1f;
            double hl = Math.Sqrt(sx * sx + sz * sz);
            if (!(sy > 0) || hl < 1e-6) return s;                       // a sun at the zenith (or below the horizon) casts nothing
            double dc = sx / hl, dr = -sz / hl;                          // towards the sun in grid steps: columns grow with x, rows with -z
            bool colMajor = Math.Abs(dc) >= Math.Abs(dr);
            double major = colMajor ? dc : dr, minorStep = (colMajor ? dr : dc) / Math.Abs(major);
            double drop = spacingFt / Math.Abs(major) * (sy / hl) / UxCommon.HEIGHT_SCALE;   // the shadow's fall per step
            int step = major > 0 ? 1 : -1, first = step > 0 ? W - 1 : 0;
            var top = new float[h.Length];                               // max(height, shadow): what shadows the next texel away from the sun
            for (int k = 0; k < W; k++)
            {
                int a = first - k * step, an = a + step;                // this line (major index) and the one towards the sun
                for (int b = 0; b < W; b++)
                {
                    int i = colMajor ? b * W + a : a * W + b;
                    float sv = -1f;
                    double bm = b + minorStep;
                    if (an >= 0 && an < W && bm >= 0 && bm <= W - 1)
                    {
                        int b0 = Math.Min((int)bm, W - 1), b1 = Math.Min(b0 + 1, W - 1); double f = bm - b0;
                        int i0 = colMajor ? b0 * W + an : an * W + b0, i1 = colMajor ? b1 * W + an : an * W + b1;
                        double t = top[i0] * (1 - f) + top[i1] * f - drop;
                        if (t > -1) sv = (float)t;
                    }
                    top[i] = Math.Max(h[i], sv);
                    // stored only above the ground: at or below it the client's visibility is 1 either way, and the map stays mostly the
                    // constant -1 (compresses to almost nothing; a smooth shadow surface everywhere cost about 8 MB a track)
                    s[i] = sv > h[i] ? sv : -1f;
                }
            }
            return s;
        }

        /// The share of a heightfield's texels the client draws in static shadow (visibility < 0.5) against a volume shadow map of size
        /// sw x sw (resampled to the heightfield by nearest texel when the sizes differ).
        public static double StaticShadowShare(float[] h, int W, float[] s, int sw)
        {
            long n = 0;
            for (int r = 0; r < W; r++)
                for (int c = 0; c < W; c++)
                {
                    int sr = sw == W ? r : (int)((r + 0.5) * sw / W), sc = sw == W ? c : (int)((c + 0.5) * sw / W);
                    if (500.0 * ((double)h[r * W + c] + 0.002 - s[sr * sw + sc]) < 0.5) n++;
                }
            return (double)n / ((double)W * W);
        }

        // ---- FrictionZones
        internal sealed class ZoneLayer { public int W, H, nb, nw, off; public long[] vals; public byte[] words; }
        /// zones_layer(b, k): FrictionZones layer k (1-based Data<k>): NumBits<k>-bit fields LSB first in LE u32 words.
        internal static ZoneLayer ZonesLayer(UxBxml b, int k)
        {
            var nodes = new Dictionary<string, long[]>(StringComparer.Ordinal);
            foreach (var n in b.nodes) nodes[b.strings[(int)n[0]]] = n;
            int U(string t) => (int)UxBin.U32LE(b.pool, (int)nodes[t + I(k)][1]);
            var L = new ZoneLayer { W = U("Width"), H = U("Height"), nb = U("NumBits"), nw = U("NumWords") };
            var dn = nodes["Data" + I(k)];
            L.off = (int)dn[1];
            if (dn[3] != 4 || dn[2] != L.nw || (long)L.W * L.H * L.nb > (long)L.nw * 32)
                throw new UxException("zones Data" + I(k) + " is not a u32[" + I(L.nw) + "] field array for " + I(L.W) + "x" + I(L.H) + " x " + I(L.nb) + " bits");
            L.words = UxBin.Slice(b.pool, L.off, 4 * L.nw);
            L.vals = new long[L.W * L.H];
            for (int i = 0; i < L.vals.Length; i++)
            {
                long v = 0;
                for (int j = 0; j < L.nb; j++) { int bit = i * L.nb + j; if ((L.words[bit >> 3] >> (bit & 7) & 1) != 0) v |= 1L << j; }
                L.vals[i] = v;
            }
            return L;
        }
        static JObj Hist(long[] v)
        {
            var d = new SortedDictionary<long, long>();
            foreach (long x in v) d[x] = d.TryGetValue(x, out long c) ? c + 1 : 1;
            var j = new JObj(); foreach (var kv in d) j.items.Add(new KeyValuePair<string, object>(I(kv.Key), kv.Value));
            return j;
        }
        /// zones_patch(data, mode, fill, layers): 'fill' every cell of Data1..4 = fill[k-1]; 'nat' (DESIGN 24.11) the cells of Data1..4 =
        /// layers[k] (UxDirtLook.NatZones, the engine's cell order) -> (new bytes or null when nothing changes, report).
        /// Port addition: then the layer 0 cells inside the reset zones (UxResetZones.Cells) = 7, the game's reset terrain.
        internal static (byte[] data, JObj report) ZonesPatch(byte[] data, string mode, int[] fill, long[][] natLayers = null, string[] resetZones = null)
        {
            var resets = UxResetZones.Parse(resetZones ?? new string[0]);
            var b0 = new UxBxml(data);
            if (!UxBin.Same(b0.ToBytes(), data)) throw new UxException("zones packdata: BXML identity re-encode differs; refusing to patch");
            var b1 = new UxBxml(data);
            var rep = new JObj().Set("mode", mode); var layers = new JObj(); rep.Set("layers", layers);
            var ranges = new List<(int lo, int hi)>(); var want = new long[5][];
            long changed = 0;
            for (int k = 1; k <= 4; k++)
            {
                var L = ZonesLayer(b0, k);
                var nw = new long[L.vals.Length];
                if (mode == "fill") for (int i = 0; i < nw.Length; i++) nw[i] = fill[k - 1];
                else if (mode == "nat")
                {
                    if (natLayers[k].Length != L.vals.Length) throw new UxException("zones nat: layer " + I(k) + " has " + I(natLayers[k].Length) + " cells, the packdata " + I(L.vals.Length));
                    Array.Copy(natLayers[k], nw, nw.Length);
                }
                else throw new UxException("zones mode " + mode + " is not ported");
                if (k == 1 && resets.Length > 0)
                {
                    var painted = new List<object>();
                    foreach (var z in resets)
                    {
                        var cells = UxResetZones.Cells(z.poly, L.W, L.H);
                        foreach (int i in cells) nw[i] = UxResetZones.RESET;
                        painted.Add(new JObj().Set("name", z.name).Set("cells", (long)cells.Count));
                    }
                    rep.Set("reset_zones", painted);
                }
                long mx = 0; foreach (long x in nw) mx = Math.Max(mx, x);
                if (mx >= 1L << L.nb) throw new UxException("zones Data" + I(k) + ": value " + I(mx) + " does not fit " + I(L.nb) + " bits");
                long cc = 0; for (int i = 0; i < nw.Length; i++) if (nw[i] != L.vals[i]) cc++;
                layers.Set("L" + I(k - 1), new JObj().Set("size", new List<object> { (long)L.W, (long)L.H }).Set("bits", (long)L.nb).Set("before", Hist(L.vals)).Set("after", Hist(nw))
                    .Set("cells_changed", cc));
                want[k] = nw; changed += cc;
                if (cc > 0)
                {
                    var words = (byte[])L.words.Clone();
                    for (int i = 0; i < nw.Length; i++)
                        for (int j = 0; j < L.nb; j++)
                        {
                            int bit = i * L.nb + j; byte m = (byte)(1 << (bit & 7));
                            if ((nw[i] >> j & 1) != 0) words[bit >> 3] |= m; else words[bit >> 3] &= (byte)~m;
                        }
                    Buffer.BlockCopy(words, 0, b1.pool, L.off, words.Length);
                    ranges.Add((L.off, L.off + 4 * L.nw));
                }
            }
            rep.Set("cells_changed", changed);
            if (changed == 0) { rep.Set("replaced", false).Set("md5", UxBin.Md5(data)); return (null, rep); }
            byte[] o = b1.ToBytes();
            var b2 = new UxBxml(o);
            if (b2.version != b0.version || b2.unknown != b0.unknown || !SameTables(b0, b2) || b2.pool.Length != b0.pool.Length) throw new UxException("zones patch changed the BXML tables");
            long diff = 0;
            for (int i = 0; i < b0.pool.Length; i++)
                if (b0.pool[i] != b2.pool[i])
                {
                    diff++; bool inside = false;
                    foreach (var (lo, hi) in ranges) if (lo <= i && i < hi) { inside = true; break; }
                    if (!inside) throw new UxException("zones patch changed pool bytes outside the patched Data ranges");
                }
            for (int k = 1; k <= 4; k++)
            {
                var L2 = ZonesLayer(b2, k); var L0 = ZonesLayer(b0, k);
                for (int i = 0; i < L2.vals.Length; i++) if (L2.vals[i] != want[k][i]) throw new UxException("zones Data" + I(k) + " does not decode to the intended values");
                for (int bit = L2.W * L2.H * L2.nb; bit < 32 * L2.nw; bit++)
                    if ((L0.words[bit >> 3] >> (bit & 7) & 1) != (L2.words[bit >> 3] >> (bit & 7) & 1)) throw new UxException("zones Data" + I(k) + " padding bits changed");
            }
            rep.Set("replaced", true).Set("md5_before", UxBin.Md5(data)).Set("md5_after", UxBin.Md5(o)).Set("pool_bytes_changed", diff)
                .Set("proofs", "identity round trip; header/strings/attrs/nodes identical; only patched Data words changed; decoded layers as intended; padding bits kept");
            return (o, rep);
        }
        /// assemble_scene's --material-map / --glass-map block (DESIGN 24.18 / 24.54) + map_materials: the --material-map rows (argv order), then
        /// --glass-map's rows (every dropped material in use whose name matches /glass/i, sorted ordinally; the explicit rows win); an Untamed
        /// material the converter drops is drawn with a material of the base package, or else of the stock library (with the textures and the
        /// shader the base lacks, DESIGN 24.23: Nat_Sw_DeckBuilding_Glass of NAT_Stillwater): every MaterialList entry naming it is re-pointed
        /// in place before the dropped-material filter. Returns the glass record (null without --glass-map), the material-map record and the
        /// assets to register (null / empty when no row), and the dropped set without the mapped names.
        /// A row UNTAMED=rgb:R,G,B (issue #66; 0..255) draws the material with that literal albedo: UXK_<RRGGBB> = Template_Diffuse on a 4 x 4 of
        /// the colour, lossless (UxMaterials.GeneratedTexture's literal), as the materials stage draws a literal (UXL_), for a program whose
        /// literal the converter's rule cannot read (a colour and a specular or distance term added, UxShaderProg.AlbedoScale: such a material
        /// was converted on Editor_Default_White). The colour is the row's: the program's literal x what it multiplies (Pine Lakes' power
        /// lines: 0.102 x the vertex colour 255).
        internal static int[] MapRgb(string target)
        {
            string[] c = target.StartsWith("rgb:", StringComparison.Ordinal) ? target.Substring(4).Split(',') : new string[0]; var o = new int[3];
            bool ok = c.Length == 3;
            for (int k = 0; ok && k < 3; k++) ok = int.TryParse(c[k], NumberStyles.None, CultureInfo.InvariantCulture, out o[k]) && o[k] <= 255;
            if (!ok) throw new UxException("--material-map takes UNTAMED=rgb:R,G,B (three integers 0..255), not '" + target + "'");
            return o;
        }
        internal static (JObj glass, JObj record, UxAssetMap assets, ICollection<string> dropped) MaterialMap(UxTemplateAssets TA, UxStock stock, string[] materialMap,
            string glassMap, List<UxElem> convBase, List<UxElem> frX, ICollection<string> dropped, Action<string> log)
        {
            var mmap = new UxOrdered<string, string>(StringComparer.Ordinal);
            foreach (string sp in materialMap)
            {
                int eq = sp.IndexOf('=');
                if (eq < 0) throw new UxException("--material-map '" + sp + "': want UNTAMED=BASE");
                mmap[sp.Substring(0, eq)] = sp.Substring(eq + 1);
            }
            JObj glass = null;
            if (glassMap != null)
            {   // every dropped *glass* material in use (sorted), the explicit rows win
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in convBase) UsedMaterials(e, used);
                foreach (var e in frX) UsedMaterials(e, used);
                var auto = new List<string>();
                if (dropped != null) foreach (string n in dropped) if (used.Contains(n) && Regex.IsMatch(n, "glass", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) && !mmap.Has(n)) auto.Add(n);
                auto.Sort(string.CompareOrdinal);
                foreach (string n in auto) mmap[n] = glassMap;
                glass = new JObj().Set("base", glassMap).Set("materials", Strs(auto));
                log?.Invoke("glass map: " + auto.Count + " dropped glass materials -> " + glassMap + ": " + PyList(auto));
            }
            if (mmap.Count == 0) return (glass, null, new UxAssetMap(), dropped);
            var rec = new JObj(); var parts = new List<string>(); var assets = new UxAssetMap();
            foreach (var kv in mmap)
            {
                string un = kv.Key, bm = kv.Value; int[] lit = null;
                if (bm.StartsWith("rgb:", StringComparison.Ordinal))
                {   // a literal albedo (issue #66): generated, the base and the stock library are not read
                    lit = MapRgb(bm);
                    string gn = "UXK_" + lit[0].ToString("X2", CultureInfo.InvariantCulture) + lit[1].ToString("X2", CultureInfo.InvariantCulture) + lit[2].ToString("X2", CultureInfo.InvariantCulture);
                    var recipe = new JObj().Set("kind", "literal").Set("rgb", new List<object> { lit[0] / 255.0, lit[1] / 255.0, lit[2] / 255.0 });
                    if (!assets.Has(gn, "texture")) assets.Set(gn, "texture", UxMaterials.GeneratedTexture(null, recipe, out _), "ux_materials", "material-map: literal albedo " + bm.Substring(4) + " (A8R8G8B8 4 x 4, as UXL_)");
                    if (!assets.Has(gn, "material")) assets.Set(gn, "material", UxMaterials.BuildMaterial(stock, "Template_Diffuse", new[] { gn }), "ux_materials", "Template_Diffuse [" + gn + "]");
                    bm = gn;
                }
                else if (!TA.Has(bm, "material"))
                {
                    byte[] mb = stock.Get(bm, "material") ?? throw new UxException("--material-map " + un + "=" + bm + ": neither the base nor the stock-lib has material " + bm);
                    var (texs, shader) = UxStock.MatInfo(mb);
                    if (!assets.Has(bm, "material")) assets.Set(bm, "material", mb, "stock-lib", "stock " + UxStock.Record(bm, "material").source + " (--material-map)");
                    foreach (string t in texs)
                        if (!TA.Has(t, "texture"))
                        {
                            byte[] tb = stock.Get(t, "texture") ?? throw new UxException("--material-map " + bm + ": texture " + t + " in neither the base nor the stock-lib");
                            if (!assets.Has(t, "texture")) assets.Set(t, "texture", tb, "stock-lib", "stock texture of " + bm);
                        }
                    if (!string.IsNullOrEmpty(shader) && !TA.Has(shader, "shader"))
                    {
                        byte[] sb = stock.Get(shader, "shader") ?? throw new UxException("--material-map " + bm + ": shader " + shader + " in neither the base nor the stock-lib");
                        if (!assets.Has(shader, "shader")) assets.Set(shader, "shader", sb, "stock-lib", "stock shader of " + bm);
                    }
                }
                long n = 0;
                foreach (var list in new[] { convBase, frX })
                    foreach (var e in list)
                    {
                        var P = UxEntities.PropsOf(e);
                        if (!P.Has("MaterialList")) continue;
                        var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                        bool hit = false; foreach (object x in ml) if (x is JObj j && j.Get("asset") as string == un) { hit = true; break; }
                        if (!hit) continue;
                        var nl = new List<object>();
                        foreach (object x in ml)
                        {
                            if (x is JObj j && j.Get("asset") as string == un)
                            {
                                var c = new JObj(); foreach (var it in j.items) c.Set(it.Key, it.Key == "asset" ? (object)bm : it.Value);
                                nl.Add(c);
                            }
                            else nl.Add(x);
                        }
                        UxEntities.SetValue(P["MaterialList"], nl);
                        n++;
                    }
                rec.Set(un, new JObj().Set("base", bm).Set("entities", n));
                if (lit != null) ((JObj)rec.Get(un)).Set("rgb", new List<object> { (long)lit[0], (long)lit[1], (long)lit[2] });      // (rgb rows only)
                parts.Add(un + " -> " + bm + " on " + n + " entities");
            }
            log?.Invoke("material map: " + string.Join(", ", parts));
            var left = new HashSet<string>(StringComparer.Ordinal);
            if (dropped != null) foreach (string dd in dropped) if (!mmap.Has(dd)) left.Add(dd);
            return (glass, rec, assets, left);
        }
        static void UsedMaterials(UxElem e, HashSet<string> used)
        {
            var P = UxEntities.PropsOf(e);
            if (!P.Has("MaterialList")) return;
            foreach (object x in (List<object>)UxEntities.GetValue(P["MaterialList"])) if (x is JObj j) used.Add(j.Get("asset") as string);
        }

        public const long FLAGGER_ID = 18000003;
        /// base_flagger without the builder (see Builder.BaseFlagger): (the entity, the record).
        internal static (UxElem entity, JObj record) BaseFlaggerEntity(byte[] baseScene, JObj levelJson, UxLevelRow lv, string option)
        {
            UxElem proto = null;
            foreach (var s in UxPcScene.Load(baseScene))
                foreach (var e in s.Entities()) if (UxPcScene.Ns(e) == "ScoreTowerFlagHolderRSData") proto = e;
            if (proto == null) throw new UxException("--flagger base: the base has no ScoreTowerFlagHolderRSData");
            var src = new List<JObj>();
            foreach (object eo in (List<object>)levelJson.Get("entities"))
                if (eo is JObj e && e.Get("type") as string == "ScoreTowerFlagHolderRSData") src.Add(e);
            if (src.Count != 1) throw new UxException("--flagger base: " + src.Count + " Untamed ScoreTowerFlagHolderRSData");
            var el = proto.DeepCopy();
            foreach (var a in el.attrs) if (a.name == "entityId") { var b = new byte[4]; UxBin.PutU32(b, 0, (uint)FLAGGER_ID); a.raw = b; a.str = null; }
            var P = UxEntities.PropsOf(el);
            UxEntities.SetValue(P["Id"], FLAGGER_ID);
            var um = (List<object>)src[0].Get("matrix");
            var m = new double[um.Count]; for (int i = 0; i < m.Length; i++) m[i] = UxJson.Num(um[i]);
            m[13] += UxCommon.YLift(lv);
            string scaleNote = null;
            if (option == "base1")
            {   // the base character's own size (Bedford 1.0): the Untamed 1.5 was sized for Untamed's own flagger model
                var pm = MatrixValue(UxEntities.GetValue(P["Matrix"]));
                double Nrm(double[] v, int r) => UxRaceNum.Norm3(v[4 * r], v[4 * r + 1], v[4 * r + 2]);
                var nb = new List<object>(); var nu = new List<object>();
                var u0 = new double[m.Length]; for (int i = 0; i < m.Length; i++) u0[i] = UxJson.Num(um[i]);
                for (int r = 0; r < 3; r++)
                {
                    double n_u = Nrm(m, r), n_b = Nrm(pm, r);
                    if (n_u == 0) n_u = 1.0;
                    if (n_b == 0) n_b = 1.0;
                    for (int c = 0; c < 3; c++) m[4 * r + c] = m[4 * r + c] / n_u * n_b;
                }
                for (int r = 0; r < 3; r++) { nb.Add(UxNp.PyRound(Nrm(pm, r), 3)); nu.Add(UxNp.PyRound(Nrm(u0, r), 3)); }
                scaleNote = "axes scaled to the base entity (" + UxRaceNum.PyRepr(nb) + ") from Untamed (" + UxRaceNum.PyRepr(nu) + ")";
            }
            UxEntities.SetValue(P["Matrix"], m);
            var rec = new JObj().Set("option", option).Set("id", FLAGGER_ID).Set("untamed_id", src[0].Get("id"))
                .Set("model", (UxEntities.GetValue(P["ModelAsset"]) as JObj)?.Get("asset"))
                .Set("position", new List<object> { UxNp.PyRound(m[12], 3), UxNp.PyRound(m[13], 3), UxNp.PyRound(m[14], 3) });
            if (scaleNote != null) rec.Set("scale", scaleNote);
            return (el, rec);
        }

        public const double GATE_PAD_BASE_Y = -0.483, GATE_PAD_Z0 = -2.0, GATE_PAD_Z1 = 7.6, GATE_PAD_FEATHER = 2.0, GATE_PAD_MAX = 0.55;
        /// gate_pad(hf, bury) (--hf-gate-pad, DESIGN 24.51): the placed TO_StartingGate frame (race gate startgate_matrix, row vectors) and its
        /// GateStart nodes give a pad box (node x +- 4.5 ft, GATE_PAD_Z); inside it the heightfield rises to the gate base's bottom plane
        /// (GATE_PAD_BASE_Y + bury, gate-local y), outside it the raise fades linearly over GATE_PAD_FEATHER ft. Only raises, at most
        /// GATE_PAD_MAX. hf: the float32 heightfield (as doubles); returns a new array (float32 values) and the record.
        public const int CLIENT_PIN_PAD = 3;          // samples: the race corridor pin is dilated this much (bilinear support + corridor grid scale)
        /// erase (the C# importer's own, UNTAMED_NATIONALS.md M12): the 'on' solution (lift first, as client), then UxHfEraser's core, erased
        /// samples (given to eraseOut) and teeth scans in the record; the builder adds the eraser bump model (HfEraserAssets).
        /// hf_under_parts(hf) (--hf-under-parts on / client, DESIGN 24.64 / 24.65; UxHfUnder): the DISP lowered so the client's terrain triangles
        /// (both cell diagonals) stay MARGIN_FT under every visible drawn terrain part sample. client (hf_under_parts_client, DESIGN 24.65): the 'on'
        /// solution, then again with each visible part sample's margin raised by the client's RT_Bump vertex lift (UxHfUnder.BumpLift of draws()), the
        /// race corridor (the tdf's corridor mask, dilated CLIENT_PIN_PAD samples) pinned at its 'on' heights. Only lowers; returns a new array (the
        /// stage hf.npy unchanged) and the record. src: the level's trncol (UxTerrainStage.OpenTrnColView); ex: excluded_tris.npy; dropped: the
        /// assembled scene's dropped materials (a terrain part whose UXT_ material is dropped is not drawn). checkpoint(name, grid, record): the
        /// tests' view of 'on', 'lift' and 'client'. The input-only half of under_parts (UxHfUnder.Prepare: samples, cells, kept ground) is made
        /// once for both runs; client: the lift (which needs no 'on' result) comes first, so its garbage is gone before the samples are made
        /// (its log lines and checkpoint still follow 'on'). progress(f): f from 0 to 1 through the step (the lift, prepare, 'on', 'client').
        /// rutDraws (null: none): the rut layers (--ruts, UxRuts), drawn after the base bumps and before the eraser: their lift joins the base
        /// lift (the maximum) everywhere it is used, and the eraser's core takes reach MARGIN_FT + their lift nearby where that is more than the
        /// base reach (UxHfEraser.Core near), so away from the ruts the eraser is the same.
        public static (double[] h, JObj rec) HfUnderParts(string mode, double[] hd, int n, UxTerrainStage.TrnColView src, int[] ex, ICollection<string> dropped,
            Func<List<UxHfUnder.Draw>> draws, byte[] tdf, Action<string> log, int threads = 0, CancellationToken cancel = default, Action<string, double[], JObj> checkpoint = null,
            bool collect = false, Action<float> progress = null, Action<bool[]> eraseOut = null, Action<bool[]> coveredOut = null, Func<List<UxHfUnder.Draw>> rutDraws = null)
        {
            if (mode != "on" && mode != "client" && mode != "erase") throw new UxException("--hf-under-parts " + mode + " is not ported (on, client, erase)");
            dropped = dropped ?? new HashSet<string>(StringComparer.Ordinal);
            bool Drawn(int k) => !dropped.Contains("UXT_" + src.mats[k]);
            bool client = mode == "client", erase = mode == "erase";
            Action<float> Part(float f0, float f1) => progress == null ? (Action<float>)null : f => progress(f0 + (f1 - f0) * f);
            double[] lift = null, rutLift = null; JObj lrec = null, rrec = null; var liftLog = new List<string>();
            double baseMax = 0;
            if (client || erase)
            {
                var dr = draws();
                if (dr.Count == 0) throw new UxException("--hf-under-parts " + mode + ": the level has no HFBumpModelRSData (use on)");
                if (tdf == null) throw new UxException("--hf-under-parts " + mode + " needs the race tdf (" + (client ? "corridor pin" : "the scan's corridor share") + ")");
                (lift, lrec) = UxHfUnder.BumpLift(dr, n, src.x0, src.z1, src.res, liftLog.Add, threads, cancel);
                dr = null;
                foreach (double v in lift) if (v > baseMax) baseMax = v;
                var rd = rutDraws?.Invoke();
                if (rd != null && rd.Count > 0)
                {   // the ruts: their own lift grid, then the maximum
                    (rutLift, rrec) = UxHfUnder.BumpLift(rd, n, src.x0, src.z1, src.res, s => liftLog.Add(s.Replace("RT_Bump lift", "RT_Bump lift of the ruts")), threads, cancel);
                    rd = null;
                    for (int i = 0; i < lift.Length; i++) if (rutLift[i] > lift[i]) lift[i] = rutLift[i];
                }
                if (collect) GC.Collect();      // the draws' decoded textures and the blurred bump layers
                progress?.Invoke(0.05f);
            }
            var pp = UxHfUnder.Prepare(hd, n, src, ex, Drawn, src.lift, threads, cancel);
            if (collect) GC.Collect();          // the preparation's transient samples (about 0.2 GB on Del Sol) before the solve
            progress?.Invoke(0.2f);
            var (outp, rec) = UxHfUnder.Solve(pp, UxCommon.Limits.HfMinFt, log, null, null, null, threads, cancel, Part(0.2f, client ? 0.5f : erase ? 0.8f : 1f));
            checkpoint?.Invoke("on", outp, rec);
            if (collect) GC.Collect();          // the first run's work arrays before the second
            if (erase)
            {   // the 'on' heightfield stays; the eraser bump model zeroes the lift around the visible rock (UxHfEraser)
                if (log != null) foreach (string line in liftLog) log(line);
                liftLog = null;
                checkpoint?.Invoke("lift", lift, lrec);
                double lmax = baseMax;          // the base bumps' largest lift (the ruts': their own reach, near the line)
                double reach = UxHfUnder.MARGIN_FT + lmax;
                double[] near = rutLift != null ? UxHfEraser.NearMax(rutLift, n) : null;
                bool[] core = UxHfEraser.Core(pp, outp, reach, out long coreSamples, near);
                long coreBase = coreSamples;
                if (near != null) UxHfEraser.Core(pp, outp, reach, out coreBase);
                bool[] erased = UxHfEraser.Erased(core, n);
                progress?.Invoke(0.85f);
                bool[] corridor = UxDirtLook.CorridorMask(tdf, n - 1, n);
                var before = UxHfEraser.Scan(pp, outp, lift, hd, src.x0, src.z1, src.res, corridor);
                progress?.Invoke(0.9f);
                var after = UxHfEraser.Scan(pp, outp, UxHfEraser.EffectiveLift(lift, erased, n), hd, src.x0, src.z1, src.res, corridor);
                var alone = UxHfEraser.Scan(pp, outp, null, hd, src.x0, src.z1, src.res, corridor);       // the 'on' heightfield's own residual
                // the ridable heightfield against the stage's: in the race corridor, and on kept ground (the kept trncol footprint) outside it
                long cN = 0, cLow = 0, cLow1 = 0, kLow = 0, kLow1 = 0; double cMax = 0, kMax = 0;
                for (int i = 0; i < n * n; i++)
                {
                    double d = hd[i] - outp[i];
                    if (corridor[i]) { cN++; if (d > 1e-6) cLow++; if (d > 0.1) cLow1++; if (d > cMax) cMax = d; }
                    else if (pp.footKept[i]) { if (d > 1e-6) kLow++; if (d > 0.1) kLow1++; if (d > kMax) kMax = d; }
                }
                var ridable = new JObj().Set("corridor_samples", cN).Set("corridor_lowered", cLow).Set("corridor_lowered_over_0_1ft", cLow1).Set("corridor_max_lower_ft", UxNp.PyRound(cMax, 3))
                    .Set("kept_outside_lowered", kLow).Set("kept_outside_lowered_over_0_1ft", kLow1).Set("kept_outside_max_lower_ft", UxNp.PyRound(kMax, 3));
                long nCore = 0, nErased = 0; for (int i = 0; i < core.Length; i++) { if (core[i]) nCore++; if (erased[i]) nErased++; }
                rec.Set("mode", "erase").Set("bump_lift", lrec);
                if (rrec != null) rec.Set("rut_lift", rrec);
                var eraserRec = new JObj().Set("reach_ft", UxNp.PyRound(reach, 3)).Set("core_part_samples", coreSamples).Set("core_samples", nCore)
                        .Set("pad_samples", (long)UxHfEraser.PAD).Set("erased_samples", nErased);
                if (near != null) eraserRec.Set("core_part_samples_without_ruts", coreBase);
                rec.Set("eraser", eraserRec)
                    .Set("teeth_without_eraser", before.Record()).Set("teeth", after.Record()).Set("teeth_heightfield_alone", alone.Record()).Set("ridable_vs_stage", ridable);
                log?.Invoke("hf under parts erase: lift max " + UxImaging.PyFixed(lmax, 2) + " ft; visible part samples within " + UxImaging.PyFixed(reach, 2) + " ft of the terrain: " +
                    coreSamples + " -> " + nCore + " core samples, " + nErased + " erased (pad " + UxHfEraser.PAD + ")" +
                    (near != null ? "; the ruts' reach adds " + (coreSamples - coreBase) + " part samples" : ""));
                log?.Invoke("hf under parts erase: teeth without the eraser: " + before.Line());
                log?.Invoke("hf under parts erase: ridable heightfield vs the stage: race corridor " + cLow + " of " + cN + " samples lowered (" + cLow1 + " by > 0.1 ft, max " +
                    UxImaging.PyFixed(cMax, 2) + " ft); kept ground outside it " + kLow + " lowered (" + kLow1 + " by > 0.1 ft, max " + UxImaging.PyFixed(kMax, 2) + " ft)");
                log?.Invoke("hf under parts erase: teeth with the eraser: " + after.Line() + " (the heightfield alone, no lift: " + alone.Line() + ")");
                // every cell under a visible part sample, whatever its height above the heightfield (the rock, a deck): NatSoftness
                coveredOut?.Invoke(UxHfEraser.Core(pp, outp, double.PositiveInfinity, out _));
                pp = null;
                eraseOut?.Invoke(erased);
            }
            if (client)
            {
                var outOn = outp; var recOn = rec;
                if (log != null) foreach (string line in liftLog) log(line);
                liftLog = null;
                checkpoint?.Invoke("lift", lift, lrec);
                bool[] pin = UxNd.BinaryDilation(UxDirtLook.CorridorMask(tdf, n - 1, n), n, n, CLIENT_PIN_PAD);
                progress?.Invoke(0.55f);
                (outp, rec) = UxHfUnder.Solve(pp, UxCommon.Limits.HfMinFt, log, lift, pin, outOn, threads, cancel, Part(0.55f, 1f));
                pp = null;
                checkpoint?.Invoke("client", outp, rec);
                long pinned = 0, changedInside = 0, changed = 0, lowered = 0, raised = 0; double dmin = double.PositiveInfinity, dmax = double.NegativeInfinity;
                for (int i = 0; i < n * n; i++)
                {
                    double d = outp[i] - outOn[i];
                    if (pin[i]) { pinned++; if (Math.Abs(d) > 0) changedInside++; }
                    if (Math.Abs(d) > 1e-6) changed++;
                    if (d < -1e-6) lowered++;
                    if (d > 1e-6) raised++;
                    if (d < dmin) dmin = d; if (d > dmax) dmax = d;
                }
                var vs = new JObj().Set("samples_changed", changed).Set("lowered", lowered).Set("raised", raised).Set("max_lower_ft", UxNp.PyRound(-dmin, 3)).Set("max_raise_ft", UxNp.PyRound(dmax, 3));
                var cp = new JObj().Set("pad_samples", (long)CLIENT_PIN_PAD).Set("samples", pinned).Set("changed_inside", changedInside);
                var on = new JObj();
                foreach (string k in new[] { "after_violating", "after_max_excess_ft", "samples_lowered", "kept_samples_lowered", "kept_lower_p50_p95_max_ft" })
                    if (recOn.Has(k)) on.Set(k, recOn.Get(k));
                rec.Set("mode", "client").Set("bump_lift", lrec).Set("corridor_pin", cp).Set("vs_on", vs).Set("on", on);
                if (rrec != null) rec.Set("rut_lift", rrec);
                log?.Invoke("hf under parts client: vs on " + I(lowered) + " samples lowered further (max " + UxImaging.PyFixed(UxJson.Num(vs.Get("max_lower_ft")), 2) + " ft), " + I(raised) +
                    " raised (max " + UxImaging.PyFixed(UxJson.Num(vs.Get("max_raise_ft")), 2) + " ft); race corridor " + I(pinned) + " samples pinned, " + I(changedInside) + " changed");
            }
            rec.Set("tool_md5", UxHfUnder.TOOL_MD5);
            var nd = new List<string>(); foreach (string m in src.mats) if (dropped.Contains("UXT_" + m)) nd.Add(m);
            nd.Sort(string.CompareOrdinal);
            rec.Set("not_drawn_materials", Strs(nd));
            return (outp, rec);
        }
        /// bump_draws: the level's HFBumpModelRSData draws for UxHfUnder.BumpLift: world vertices (pos @ M[:3, :3] + M[3, :3], the entity's row
        /// matrix) / triangles / uv0 / vertex alpha of each surface group, its material's pixel program, textures (the DetailMask as this build
        /// writes it: mask, G_DL x G_DL RGBA) and usr_bump_map_tile_rate. include: the bump entities taken (null: all; the teeth scan leaves the
        /// eraser out).
        public static List<UxHfUnder.Draw> BumpDraws(IEnumerable<UxSubScene> subs, UxTrackSet ts, UxTemplateAssets TA, string maskName, byte[] mask, Func<UxElem, bool> include = null)
        {
            var ents = new List<UxElem>();
            foreach (var s_ in subs)
                foreach (var e in s_.Entities())
                    if (UxPcScene.Ns(e) == "HFBumpModelRSData" && (include == null || include(e))) ents.Add(e);
            return BumpDraws(ents, (n, t) => TA.Logical(ts.Get(n, t)), maskName, mask);
        }
        /// The same for bump entities whose assets read(name, type) gives (the rut layers before they are packed: UxRuts).
        public static List<UxHfUnder.Draw> BumpDraws(IEnumerable<UxElem> ents, Func<string, string, byte[]> read, string maskName, byte[] mask)
        {
            var outp = new List<UxHfUnder.Draw>();
            var decoded = new Dictionary<string, (byte[] rgba, int w, int h)>(StringComparer.Ordinal);      // a texture several groups use, decoded once
            foreach (var e in ents)
            {
                if (UxPcScene.Ns(e) != "HFBumpModelRSData") continue;
                var P = UxEntities.PropsOf(e);
                string sa = P.Has("SurfaceAsset") ? (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string : null;
                if (sa == null || UxPcScene.Prop(e, "Matrix") == null) throw new UxException("--hf-under-parts client: bump model without SurfaceAsset / Matrix");
                double[] M = UxPcScene.GetMatrix(e);
                var ml = P.Has("MaterialList") ? UxEntities.GetValue(P["MaterialList"]) as List<object> : null;
                var groups = UxRmesh.ReadSurface(read(sa, "surface"));
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    string mname = ml != null && gi < ml.Count ? (ml[gi] as JObj)?.Get("asset") as string : null;
                    if (string.IsNullOrEmpty(mname)) throw new UxException("--hf-under-parts client: bump " + sa + " group " + I(gi) + " has no material");
                    byte[] mb = read(mname, "material");
                    var (_, texs, prm) = UxDirtLook.MaterialTextures(mb);
                    // ux_verify_codec.material_info(mb)['shaders'][0]: the sorted asset names of its VertexShader / PixelShader / Shaders@asset
                    var shs = new SortedSet<string>(StringComparer.Ordinal);
                    foreach (var x in new UxBxml(mb).ToTree().Iter())
                        if (x.tag == "VertexShader" || x.tag == "PixelShader" || x.tag == "Shaders") { string a = x.AttrStr("asset"); if (!string.IsNullOrEmpty(a)) shs.Add(a); }
                    string shader = null; foreach (string a in shs) { shader = a; break; }
                    var g = groups[gi]; int nv = g.VertexCount;
                    var d = new UxHfUnder.Draw { name = sa + "/" + I(gi), shader = shader ?? "", P = new double[3 * nv], uv = new double[2 * nv], alpha = new double[nv], I = UxRmesh.StripToTris(g.strip) };
                    for (int i = 0; i < nv; i++)
                    {
                        int vo = i * UxRmesh.STRIDE;
                        double x = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo)), y = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 2)), z = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 4));
                        for (int c = 0; c < 3; c++)       // p @ M[:3, :3] + M[3, :3] (row vectors)
                            d.P[3 * i + c] = UxNp.Fma(z, M[8 + c], UxNp.Fma(y, M[4 + c], x * M[c])) + M[12 + c];
                        d.uv[2 * i] = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 20)); d.uv[2 * i + 1] = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 22));
                        d.alpha[i] = g.verts[vo + 31] / 255.0;      // D3DCOLOR (B, G, R, A bytes)
                    }
                    foreach (string t in texs)
                    {
                        if (t == maskName && mask != null) d.tex.Add((mask, G_DL, G_DL));
                        else
                        {
                            if (!decoded.TryGetValue(t, out var dt))
                            {
                                byte[] tb = read(t, "texture");
                                var t_ = new UxPcTexture(tb);
                                var f = t_.recs[0].fmt;
                                if (!(UxTex.Fmt(f, UxTex.PC_DXT1) || UxTex.Fmt(f, UxTex.PC_DXT5)))
                                    throw new UxException("--hf-under-parts client: bump texture " + t + " format " + UxBin.Hex(f) + " is not ported (DXT1 / DXT5)");
                                var im = UxDirtLook.Decode(tb);
                                decoded[t] = dt = (im.data, im.w, im.h);
                            }
                            d.tex.Add(dt);
                        }
                    }
                    foreach (var kv in prm) if (kv.Key == "usr_bump_map_tile_rate") d.tile = (double[])kv.Value.Clone();
                    outp.Add(d);
                }
            }
            return outp;
        }

        internal static (double[] hf, JObj record) GatePad(double[] hf, int n, JObj race, double bury)
        {
            var g = race?.Get("gate") as JObj;
            if (!(g?.Get("startgate_matrix") is List<object> ml) || !(g.Get("gatestart_nodes") is List<object> nodes) || nodes.Count == 0)
                throw new UxException("--hf-gate-pad: no placed start gate (startgate_matrix / gatestart_nodes)");
            var M = new double[16]; for (int i = 0; i < 16; i++) M[i] = UxJson.Num(ml[i]);
            double[] R = { M[0], M[1], M[2], M[4], M[5], M[6], M[8], M[9], M[10] };
            var A = UxMeshes.Inv3(R);
            double nxMin = double.PositiveInfinity, nxMax = double.NegativeInfinity;
            foreach (object no in nodes) { double v = UxJson.Num(((List<object>)((JObj)no).Get("local"))[0]); if (v < nxMin) nxMin = v; if (v > nxMax) nxMax = v; }
            double x0 = nxMin - 4.5, x1 = nxMax + 4.5, z0 = GATE_PAD_Z0, z1 = GATE_PAD_Z1, fe = GATE_PAD_FEATHER;
            var cl = new List<double>();
            foreach (double x in new[] { x0 - fe, x1 + fe }) foreach (double z in new[] { z0 - fe, z1 + fe }) { cl.Add(x); cl.Add(0.0); cl.Add(z); }
            var C = UxNp.MatMul(cl.ToArray(), 4, 3, R, 3);
            double cxMin = double.PositiveInfinity, cxMax = double.NegativeInfinity, czMin = double.PositiveInfinity, czMax = double.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                double cx = C[3 * i] + M[12], cz = C[3 * i + 2] + M[14];
                cxMin = Math.Min(cxMin, cx); cxMax = Math.Max(cxMax, cx); czMin = Math.Min(czMin, cz); czMax = Math.Max(czMax, cz);
            }
            double h2 = n / 2.0;
            int c0 = Math.Max((int)Math.Floor(cxMin + h2 - 0.5) - 1, 0), c1 = Math.Min((int)Math.Ceiling(cxMax + h2 - 0.5) + 2, n);
            int r0 = Math.Max((int)Math.Floor(h2 - 0.5 - czMax) - 1, 0), r1 = Math.Min((int)Math.Ceiling(h2 - 0.5 - czMin) + 2, n);
            double lyT = GATE_PAD_BASE_Y + bury;
            var o = (double[])hf.Clone();
            long moved = 0; double maxR = double.NegativeInfinity; var movedVals = new List<double>();
            for (int rr = r0; rr < r1; rr++)
                for (int cc = c0; cc < c1; cc++)
                {
                    double X = cc - h2 + 0.5, Z = h2 - 0.5 - rr;
                    double lx = (X - M[12]) * A[0] + (Z - M[14]) * A[6];
                    double lz = (X - M[12]) * A[2] + (Z - M[14]) * A[8];
                    double wy = lx * R[1] + lyT * R[4] + lz * R[7] + M[13];
                    double dx = Math.Max(Math.Max(x0 - lx, lx - x1), 0.0), dz = Math.Max(Math.Max(z0 - lz, lz - z1), 0.0);
                    double w = UxNp.Clip(1.0 - UxRaceNum.NpHypot(dx, dz) / fe, 0.0, 1.0);
                    double sub = hf[rr * n + cc];
                    double ra = Math.Min(Math.Max(wy - sub, 0.0), GATE_PAD_MAX) * w;
                    o[rr * n + cc] = (float)(sub + ra);
                    if (ra > maxR) maxR = ra;
                    if (ra > 1e-4) { moved++; movedVals.Add(ra); }
                }
            var rec = new JObj().Set("bury_ft", bury).Set("base_y_local", GATE_PAD_BASE_Y).Set("box_local_x", new List<object> { UxNp.PyRound(x0, 2), UxNp.PyRound(x1, 2) })
                .Set("box_local_z", new List<object> { z0, z1 }).Set("feather_ft", fe).Set("max_ft", GATE_PAD_MAX).Set("pixels_raised", moved)
                .Set("max_raise_ft", UxNp.PyRound(maxR, 3)).Set("mean_raise_ft", moved > 0 ? UxNp.PyRound(UxNp.Sum(movedVals.ToArray()) / moved, 3) : 0.0);
            return (o, rec);
        }

        /// water_reflection's copy: the base AmbientDirectionalLight's _ReflectionMap cube (or, with --level-env untamed, the level-env water
        /// cube) through UxWater.ReflectionCube as UXW_<cube> (a national: UXW_<cube minus ReflectionMap>WaterCube), the entity retargeted in
        /// place. Returns (the asset, the record, the asset name).
        internal static (UxAssetMap assets, JObj record, string name) WaterReflectionCopy(UxTemplateAssets TA, UxElem amb, string mode, bool nat, byte[] envCube, JObj envCubeRecord)
        {
            var (cube, typ) = UxWater.ReflectionMap(amb);
            var ta = cube == null ? null : TA.Clash(cube, "texture");
            if (typ != "texture" || ta == null || ta.name != cube) throw new UxException("--ec-water-reflection: the base has no texture " + cube);
            string name = UxWater.ReflectionAssetName(cube, nat);
            if (name.ToLowerInvariant().EndsWith("reflectionmap", StringComparison.Ordinal)) throw new UxException("--ec-water-reflection: " + name + " would be taken by the object shading (*ReflectionMap)");
            var (b, rrec) = UxWater.ReflectionCube(envCube ?? TA.Logical(ta), mode);
            if (envCube != null) rrec.Set("level_env_cube", envCubeRecord);
            var assets = new UxAssetMap();
            assets.Set(name, "texture", b, cube, "ux_water.reflection_cube (" + mode + ", base " + cube + ")");
            UxWater.ReflectionRetarget(amb, name);
            rrec.Set("option", mode).Set("source", cube).Set("asset", name).Set("entity", EntityId(amb)).Set("md5", UxBin.Md5(b));
            return (assets, rrec, name);
        }

        /// far_tint(conv_base) (--far-tint auto, DESIGN 24.23): the kept far-scenery models (level.json keep entities whose model matches
        /// /_EoW/i) draw their land with Template_Diffuse on one tiling texture about twice as bright as the backdrop beside them. One texture
        /// UXE_<short>_FarGround = the first (ordinal) of those land textures scaled per channel to the backdrop's TopDown ring mean (backdrop
        /// record colour.topdown_ring_mean; else 0.175, 0.149, 0.115) on one Template_Diffuse material; every far entity's MaterialList entry
        /// naming a land material (Template_Diffuse, not /lake|water/i, or a --far-tint-blend MAT=TEX row) is re-pointed to it, in place.
        /// Returns the far_tint record and the assets to register (texture, material; tag 'far-tint'), none when no land material is found.
        ///
        /// --far-detail MATERIAL=TEXTURE@TILES (detailRows; off = everything above, byte for byte): Untamed draws its end-of-world land with a
        /// colour map on UV0 and a grey detail texture on UV0 x TILES over it, so one stretched colour map alone reads smooth and flat. The named
        /// land materials go to UXE_<short>_FarLand = Template_Diffuse_AO [UXE_<short>_FarLight (UV1), UXE_<short>_FarDetail (UV0)] instead, the
        /// part look's pattern (UxPartLook): FarDetail = the Untamed texture scaled per channel to the grey mean M_GREY (structure only);
        /// FarLight = the colour map x gain / M_GREY. Here the gain is target / the mean of the colour map over the land the far models draw
        /// (each land triangle's centroid sample weighted by its area), not over the whole texture: the models use a small window of it, and on
        /// Del Sol that window is darker than the texture's mean. The cull mode follows the source material (Xenon CULLMODE 0 = two-sided -> 1).
        /// The meshes' UVs are rewritten after the dropped-material filter (FarDetailUv). FarGround is left out when no land material uses it;
        /// when the land materials without a row draw another texture than the rows' colour map, FarGround is made from theirs (issue #65).
        ///
        /// --far-road MATERIAL=GAIN@VSCALE (roadRows; off = everything above, byte for byte; issue #60): Untamed draws a far road strip (Greenfield's
        /// GF_Road_EoW01) as lerp(the land's look on UV1, GAIN x its road texture at (u, VSCALE v), a road mask at (u, VSCALE v)); the mask is 1
        /// over the strip but its outer ~6 % (GF_RoadMasks01.r), and the strip is cut into the land (no land under it, no vertex inside it), so the
        /// edge blend has no stock counterpart and is left out. The road material (a converted Template_Diffuse or _Nrm) goes to
        /// UXE_<short>_FarRoad = Template_Diffuse_AO [UXE_<short>_FarRoadShade (UV1: a 4 x 4 GAIN grey), UXE_<short>_FarRoadTex (UV0: its diffuse,
        /// the converted bytes)], the far land's own template, so the road keeps Untamed's brightness against the land; the strips' UV0.v is
        /// scaled after the filter (FarRoadUv). A road material the materials stage converted to Template_Diffuse is not far land (issue #66: Pine
        /// Lakes' PL_Road01, the strip leaving the world's south edge, took the land's tint).
        ///
        /// --far-mask MATERIAL=LOW/HIGH/BLUE@Y0:Y1 (maskRow; off = everything above, byte for byte; issue #66): the land material's colour map is
        /// composed from its RGB mask (FarMask) before any of the above reads it; it is Untamed's albedo, so FarLight takes gain 1 (no scaling
        /// to the ground's mean).
        internal static (JObj record, UxAssetMap assets) FarTint(UxWork work, UxStock stock, UxLevelRow lv, IList<UxElem> convBase, JObj backdropRec, string materialsDir,
            string texturesDir, IList<string> blendRows, Action<string> log = null, IList<string> detailRows = null, UxDiscLevel disc = null, Func<string, byte[]> readSurface = null,
            CancellationToken cancel = default, IList<string> roadRows = null, IList<string> planarRows = null, byte[] fadeLight = null, UxPartLook.LightFrame fadeFrame = null,
            Func<string, byte[]> readModel = null, string maskRow = null)
        {
            var planar = new HashSet<string>(StringComparer.Ordinal); foreach (string pm in planarRows ?? new string[0]) planar.Add(pm);
            var roadMats = new HashSet<string>(StringComparer.Ordinal); foreach (string rr in roadRows ?? new string[0]) roadMats.Add(UxTrackOptions.ParseFarRoad(rr).material);
            var L = work.ReadJsonObj("level.json");
            var far = new HashSet<long>();
            foreach (object eo in (List<object>)L.Get("entities"))
            {
                var e = (JObj)eo;
                string mn = (e.Get("model") as JObj)?.Get("name") as string ?? "";
                if (e.Get("cls") as string == "keep" && Regex.IsMatch(mn, "_EoW", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) far.Add(UxJson.Int(e.Get("id")) + UxEntities.ID_OFFSET);
            }
            double[] target = { 0.175, 0.149, 0.115 };
            if (UxJson.Get(backdropRec, "colour", "topdown_ring_mean") is List<object> tr && tr.Count == 3) target = new[] { UxJson.Num(tr[0]), UxJson.Num(tr[1]), UxJson.Num(tr[2]) };
            // M14 follow-up: the far scenery is lit as the backdrop is (Template_Diffuse): the backdrop's own target (its light correction applied)
            if (UxJson.Get(backdropRec, "colour", "scenery_ring_mean") is List<object> sr && sr.Count == 3) target = new[] { UxJson.Num(sr[0]), UxJson.Num(sr[1]), UxJson.Num(sr[2]) };
            var mats = work.ReadJsonObj(materialsDir + "/materials.json");
            var blend = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string kv in blendRows ?? new string[0]) { int i = kv.IndexOf('='); blend[kv.Substring(0, i)] = kv.Substring(i + 1); }
            // a Template_Diffuse land material with a --far-detail row and a --far-tint-blend row takes the blend row's texture as its colour map:
            // Untamed may draw its far land with the world's own terrain material (Crawley Creek: CRAW_Base, converted on its first texture,
            // the x 80 grain craw_dirt01, while its colour map craw_base is the UV0 x 1 fetch; issue #59). Without a --far-detail row nothing changes.
            var detailMats = new HashSet<string>(StringComparer.Ordinal);
            foreach (string row in detailRows ?? new string[0]) detailMats.Add(UxTrackOptions.ParseFarDetail(row).material);
            var land = new UxOrdered<string, string>(StringComparer.Ordinal);
            bool Far(UxElem e, out UxEntities.PropMap P)
            {
                P = UxEntities.PropsOf(e);
                return P.Has("Id") && P.Has("MaterialList") && far.Contains(UxJson.Int(UxEntities.GetValue(P["Id"])));
            }
            foreach (var e in convBase)
            {
                if (!Far(e, out var P)) continue;
                foreach (object xo in (List<object>)UxEntities.GetValue(P["MaterialList"]))
                {
                    var x = xo as JObj; string asset = x?.Get("asset") as string;
                    var m = asset != null ? mats.Get(asset) as JObj : null;
                    var mt = m?.Get("textures") as List<object>;
                    if (roadMats.Contains(asset)) continue;      // (--far-road: the road strip is not land, issue #66)
                    if (m != null && m.Get("template") as string == "Template_Diffuse" && mt != null && mt.Count > 0 && !Regex.IsMatch(asset, "lake|water", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        land[asset] = detailMats.Contains(asset) && blend.TryGetValue(asset, out string own) ? own : (string)mt[0];
                    else if (asset != null && blend.TryGetValue(asset, out string bt)) land[asset] = bt;
                }
            }
            if (land.Count == 0 && roadRows != null && roadRows.Count > 0) throw new UxException("--far-road: no far-scenery land material on this world");
            if (land.Count == 0) return (new JObj().Set("option", "auto").Set("reason", "no far-scenery land material"), new UxAssetMap());
            var srcs = new List<string>(); foreach (var kv in land) if (!srcs.Contains(kv.Value)) srcs.Add(kv.Value); srcs.Sort(string.CompareOrdinal);
            string srcTex = srcs[0], gndTex = srcTex;
            if (detailMats.Count > 0)
            {   // issue #65: the land materials with a --far-detail row and those without one (which stay on FarGround) may draw different textures:
                // the rows' colour map is then the first of the detailed materials' and FarGround is made from the first of the others'. Split Oak's
                // far land SO_EoW (a --far-tint-blend row: so_base) and its two far road strips, drawn with the terrain's own SO_Road01 (a plain
                // Template_Diffuse material, so a land material: so_road01): with one texture for both, the strips would draw the land's colour map.
                // With one texture on both sides (every other row) nothing changes.
                var ds = new List<string>(); var gs = new List<string>();
                foreach (var kv in land) { var l = detailMats.Contains(kv.Key) ? ds : gs; if (!l.Contains(kv.Value)) l.Add(kv.Value); }
                ds.Sort(string.CompareOrdinal); gs.Sort(string.CompareOrdinal);
                if (ds.Count > 0 && gs.Count > 0 && ds[0] != gs[0]) { srcTex = ds[0]; gndTex = gs[0]; }
            }
            UxImage im = UxTextures.PcRgba(work.ReadBytes(texturesDir + "/" + srcTex + ".texture"));
            JObj maskRec = null;
            if (maskRow != null)
            {   // --far-mask (issue #66): the colour map composed from the RGB mask, as Untamed's program composes it
                var fm = UxTrackOptions.ParseFarMask(maskRow);
                if (disc == null || readSurface == null) throw new UxException("--far-mask: no disc level / surface reader");
                if (!land.TryGet(fm.material, out string mtex) || mtex != srcTex) throw new UxException("--far-mask: " + fm.material + " is not the far land material drawn on " + srcTex);
                if (!disc.HasExtract(UxCommon.PyLower(srcTex), "texture")) throw new UxException("--far-mask: no Untamed texture " + srcTex);
                (im, maskRec) = FarMask(convBase, Far, fm, new UxTexture(disc.ReadExtract(UxCommon.PyLower(srcTex), "texture", cancel)).Rgba(), UxCommon.YLift(lv), readSurface, cancel);
                maskRec.Set("option", maskRow).Set("texture", srcTex);
            }
            int n = im.w * im.h;
            double s0 = 0, s1 = 0, s2 = 0;
            for (int i = 0; i < n; i++) { s0 += im.data[i * im.c] / 255.0; s1 += im.data[i * im.c + 1] / 255.0; s2 += im.data[i * im.c + 2] / 255.0; }
            double[] mean = { s0 / n, s1 / n, s2 / n };
            var gain = new double[3]; for (int k = 0; k < 3; k++) gain[k] = target[k] / Math.Max(mean[k], 1e-6);
            // FarGround: its texture scaled per channel to the target (the colour map's own image, mean and gain unless gndTex differs)
            UxImage img = im; double[] gmean = mean, ggain = gain;
            if (gndTex != srcTex)
            {
                img = UxTextures.PcRgba(work.ReadBytes(texturesDir + "/" + gndTex + ".texture"));
                int gn = img.w * img.h; double g0 = 0, g1 = 0, g2 = 0;
                for (int i = 0; i < gn; i++) { g0 += img.data[i * img.c] / 255.0; g1 += img.data[i * img.c + 1] / 255.0; g2 += img.data[i * img.c + 2] / 255.0; }
                gmean = new[] { g0 / gn, g1 / gn, g2 / gn };
                ggain = new double[3]; for (int k = 0; k < 3; k++) ggain[k] = target[k] / Math.Max(gmean[k], 1e-6);
            }
            var px = new byte[3 * img.w * img.h];
            for (int i = 0; i < img.w * img.h; i++) for (int k = 0; k < 3; k++) px[3 * i + k] = (byte)(UxNp.Clip(img.data[i * img.c + k] / 255.0 * ggain[k], 0, 1) * 255 + 0.5);
            string name = "UXE_" + lv.shortName + "_FarGround";
            byte[] tex = UxBase.TexBc(new UxImage(px, img.h, img.w, 3), false);
            byte[] mat = UxMaterials.BuildMaterial(stock, "Template_Diffuse", new[] { name });
            List<object> R(double[] a, int d) => new List<object> { UxNp.Round(a[0], d), UxNp.Round(a[1], d), UxNp.Round(a[2], d) };
            var assets = new UxAssetMap();
            // --far-detail: the named land materials on the colour map (UV1) x a tiled detail texture (UV0)
            var detailed = new HashSet<string>(StringComparer.Ordinal); string dMat = null; JObj detailRec = null;
            // --far-detail-planar: the colour map's planar map (the terrain stage's 'base' texture and its uv map); the far tint's colour map must be
            // that texture unless every far land material is planar (allPlanar, issue #64: its program samples another map at the world's projection)
            bool allPlanar = false;
            List<object> PlanarCoef(bool baseOnly, out string baseTex, out string mapId)
            {
                var tjp = work.ReadJsonObj("terrain/terrain.json");
                var tmp = UxJson.Get(tjp, "ground", "texture_maps") as JObj ?? new JObj();
                var bases = new List<string>(); foreach (var kv in tmp.items) if ((kv.Value as JObj)?.Get("role") as string == "base") bases.Add(kv.Key);
                bases.Sort(string.CompareOrdinal);
                if (bases.Count == 0 || baseOnly && UxCommon.PyLower(bases[0]) != UxCommon.PyLower(srcTex))
                    throw new UxException("--far-detail-planar: the far land's colour map " + srcTex + " is not the terrain's base colour map (" + (bases.Count > 0 ? bases[0] : "none") + ")");
                baseTex = bases[0]; mapId = (string)((JObj)tmp.Get(bases[0])).Get("map"); List<object> pcoef = null;
                if (UxJson.Get(tjp, "ground", "uv_maps") is List<object> uml)
                    foreach (object mo in uml)
                        if (mo is JObj mj && mj.Get("id") as string == mapId)
                        { pcoef = new List<object>(); foreach (object row in (List<object>)mj.Get("coef")) foreach (object c in (List<object>)row) pcoef.Add(UxJson.Num(c)); }
                if (pcoef == null || pcoef.Count != 6) throw new UxException("--far-detail-planar: terrain.json has no uv map " + mapId);
                return pcoef;
            }
            if (detailRows != null && detailRows.Count > 0)
            {
                if (disc == null || readSurface == null) throw new UxException("--far-detail: no disc level / surface reader");
                string dSrc = null; double tiles = 0; var optRows = new List<object>(); long cull = 3;
                foreach (string row in detailRows)
                {
                    var (m, t, n_) = UxTrackOptions.ParseFarDetail(row); optRows.Add(row);
                    if (!land.TryGet(m, out string cm)) throw new UxException("--far-detail: " + m + " is not a far-scenery land material (Template_Diffuse or a --far-tint-blend row)");
                    if (cm != srcTex) throw new UxException("--far-detail: " + m + " has the colour map " + cm + ", the far tint's is " + srcTex);
                    if (dSrc != null && (t != dSrc || n_ != tiles)) throw new UxException("--far-detail: one detail texture and tile count per build (" + dSrc + ", " + t + ")");
                    dSrc = t; tiles = n_; detailed.Add(m);
                    // the source's cull mode, as the materials stage translates it: Untamed draws a CULLMODE 0 material from both sides
                    if (UxJson.Get(mats.Get(m) as JObj, "source", "xenon_states", "CULLMODE") is long xc && xc == 0) cull = 1;
                }
                // the mean of the colour map over the land the far models draw: per land triangle the bilinear sample at its UV0 centroid x its area
                double Px(int x, int y, int k) => im.data[(((y % im.h) + im.h) % im.h * im.w + ((x % im.w) + im.w) % im.w) * im.c + k] / 255.0;
                var ws = new double[3]; double area = 0, uMin = double.PositiveInfinity, uMax = double.NegativeInfinity, vMin = double.PositiveInfinity, vMax = double.NegativeInfinity; long landTris = 0;
                foreach (var e in convBase)
                {
                    if (!Far(e, out var P) || !P.Has("SurfaceAsset")) continue;
                    var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                    bool any = false; foreach (object xo in ml) if (xo is JObj x && x.Get("asset") is string a && detailed.Contains(a)) any = true;
                    if (!any) continue;
                    string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string;
                    var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                    if (gs.Count != ml.Count) throw new UxException("--far-detail: " + sn + " has " + gs.Count + " groups, its MaterialList " + ml.Count);
                    for (int gi = 0; gi < gs.Count; gi++)
                    {
                        if (!(ml[gi] is JObj x && x.Get("asset") is string a && detailed.Contains(a)) || planar.Contains(a)) continue;      // (--far-detail-planar: not on UV0)
                        var g = gs[gi]; if (g.layout == "crowd") throw new UxException("--far-detail: " + sn + " group " + gi + " is a crowd group");
                        int[] tri = UxRmesh.StripToTris(g.strip); var v = g.verts;
                        double Hf(int at) => UxNp.HalfToFloat(UxBin.U16LE(v, at));
                        for (int t = 0; t + 2 < tri.Length; t += 3)
                        {
                            int o0 = tri[t] * UxMesh.VTX_STRIDE, o1 = tri[t + 1] * UxMesh.VTX_STRIDE, o2 = tri[t + 2] * UxMesh.VTX_STRIDE;
                            double ax = Hf(o1) - Hf(o0), ay = Hf(o1 + 2) - Hf(o0 + 2), az = Hf(o1 + 4) - Hf(o0 + 4), bx = Hf(o2) - Hf(o0), by = Hf(o2 + 2) - Hf(o0 + 2), bz = Hf(o2 + 4) - Hf(o0 + 4);
                            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx, ar = 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
                            if (!(ar > 0)) continue;
                            double u = 0, w = 0;
                            foreach (int o in new[] { o0, o1, o2 })
                            {
                                double uu = Hf(o + UxMesh.VTX_UV0), vv = Hf(o + UxMesh.VTX_UV0 + 2); u += uu / 3; w += vv / 3;
                                uMin = Math.Min(uMin, uu); uMax = Math.Max(uMax, uu); vMin = Math.Min(vMin, vv); vMax = Math.Max(vMax, vv);
                            }
                            double fx = u * im.w - 0.5, fy = w * im.h - 0.5; int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy); fx -= x0; fy -= y0;
                            for (int k = 0; k < 3; k++)
                                ws[k] += ar * ((Px(x0, y0, k) * (1 - fx) + Px(x0 + 1, y0, k) * fx) * (1 - fy) + (Px(x0, y0 + 1, k) * (1 - fx) + Px(x0 + 1, y0 + 1, k) * fx) * fy);
                            area += ar; landTris++;
                        }
                    }
                }
                if (!(area > 0) && planar.Count > 0 && planar.IsSupersetOf(detailed))
                {   // --far-detail-planar on every far land material (issue #64: Lakewood's Snow_edge fetches all its textures through gWorldProjectionXZY,
                    // as the ground's own LW_Base program does): no land triangle on UV0, so the mean is the colour map at the planar map of each land
                    // triangle's centroid (the entity matrix applied, as FarDetailUv does) x its area
                    allPlanar = true; var pcl = PlanarCoef(false, out _, out _); var pc = new double[6]; for (int i = 0; i < 6; i++) pc[i] = UxJson.Num(pcl[i]);
                    foreach (var e in convBase)
                    {
                        if (!Far(e, out var P) || !P.Has("SurfaceAsset")) continue;
                        var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                        bool any = false; foreach (object xo in ml) if (xo is JObj x && x.Get("asset") is string a && detailed.Contains(a)) any = true;
                        if (!any) continue;
                        if (UxPcScene.Prop(e, "Matrix") == null) throw new UxException("--far-detail-planar: a far entity has no matrix");
                        double[] M = UxPcScene.GetMatrix(e); float[] Mn = FarModelMatrix(P, readModel);
                        string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string;
                        var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                        if (gs.Count != ml.Count) throw new UxException("--far-detail: " + sn + " has " + gs.Count + " groups, its MaterialList " + ml.Count);
                        for (int gi = 0; gi < gs.Count; gi++)
                        {
                            if (!(ml[gi] is JObj x && x.Get("asset") is string a && detailed.Contains(a))) continue;
                            var g = gs[gi]; if (g.layout == "crowd") throw new UxException("--far-detail: " + sn + " group " + gi + " is a crowd group");
                            int[] tri = UxRmesh.StripToTris(g.strip); var v = g.verts;
                            double Hf(int at) => UxNp.HalfToFloat(UxBin.U16LE(v, at));
                            for (int t = 0; t + 2 < tri.Length; t += 3)
                            {
                                int o0 = tri[t] * UxMesh.VTX_STRIDE, o1 = tri[t + 1] * UxMesh.VTX_STRIDE, o2 = tri[t + 2] * UxMesh.VTX_STRIDE;
                                double ax = Hf(o1) - Hf(o0), ay = Hf(o1 + 2) - Hf(o0 + 2), az = Hf(o1 + 4) - Hf(o0 + 4), bx = Hf(o2) - Hf(o0), by = Hf(o2 + 2) - Hf(o0 + 2), bz = Hf(o2 + 4) - Hf(o0 + 4);
                                double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx, ar = 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
                                if (!(ar > 0)) continue;
                                double u = 0, w = 0;
                                foreach (int o in new[] { o0, o1, o2 })
                                {
                                    double lx = Hf(o), ly = Hf(o + 2), lz = Hf(o + 4);
                                    if (Mn != null) { double mx = lx * Mn[0] + ly * Mn[4] + lz * Mn[8] + Mn[12], my = lx * Mn[1] + ly * Mn[5] + lz * Mn[9] + Mn[13], mz = lx * Mn[2] + ly * Mn[6] + lz * Mn[10] + Mn[14]; lx = mx; ly = my; lz = mz; }
                                    UxTerrainStage.ApplyMap(pc, lx * M[0] + ly * M[4] + lz * M[8] + M[12], lx * M[2] + ly * M[6] + lz * M[10] + M[14], out double uu, out double vv);
                                    u += uu / 3; w += vv / 3;
                                    uMin = Math.Min(uMin, uu); uMax = Math.Max(uMax, uu); vMin = Math.Min(vMin, vv); vMax = Math.Max(vMax, vv);
                                }
                                double fx = u * im.w - 0.5, fy = w * im.h - 0.5; int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy); fx -= x0; fy -= y0;
                                for (int k = 0; k < 3; k++)
                                    ws[k] += ar * ((Px(x0, y0, k) * (1 - fx) + Px(x0 + 1, y0, k) * fx) * (1 - fy) + (Px(x0, y0 + 1, k) * (1 - fx) + Px(x0 + 1, y0 + 1, k) * fx) * fy);
                                area += ar; landTris++;
                            }
                        }
                    }
                }
                if (!(area > 0)) throw new UxException("--far-detail: no land triangle on " + PyStrs(new List<string>(detailed)));
                double[] wmean = { ws[0] / area, ws[1] / area, ws[2] / area };
                // --far-mask (issue #66): the composed colour map is Untamed's own albedo (the program's colour before its light), so it takes no
                // gain toward the ground's mean (scaled to it, Pine Lakes' far land drew at 0.875 x Untamed's and in the ground's hue)
                var dgain = new double[3]; for (int k = 0; k < 3; k++) dgain[k] = maskRec != null ? 1.0 : target[k] / Math.Max(wmean[k], 1e-6);
                // FarLight = the colour map x gain / M_GREY; the clipped texels are counted over the texture and over the UV0 window the land uses
                int wx0 = (int)UxNp.Clip(Math.Floor(uMin * im.w - 0.5), 0, im.w - 1), wx1 = (int)UxNp.Clip(Math.Ceiling(uMax * im.w - 0.5), 0, im.w - 1);
                int wy0 = (int)UxNp.Clip(Math.Floor(vMin * im.h - 0.5), 0, im.h - 1), wy1 = (int)UxNp.Clip(Math.Ceiling(vMax * im.h - 0.5), 0, im.h - 1);
                var lpx = new byte[3 * n]; long clip = 0, clipW = 0, nW = 0; var bmean = new double[3];
                for (int i = 0; i < n; i++)
                {
                    bool hot = false, inW = i % im.w >= wx0 && i % im.w <= wx1 && i / im.w >= wy0 && i / im.w <= wy1;
                    for (int k = 0; k < 3; k++)
                    {
                        double c = im.data[i * im.c + k] / 255.0, d = c * dgain[k] / UxPartLook.M_GREY;
                        if (d > 1.0) hot = true; if (inW) bmean[k] += c;
                        lpx[3 * i + k] = (byte)(UxNp.Clip(d, 0, 1) * 255 + 0.5);
                    }
                    if (hot) clip++; if (inW) { nW++; if (hot) clipW++; }
                }
                for (int k = 0; k < 3; k++) bmean[k] /= Math.Max(nW, 1);
                JObj fadeRec = fadeLight != null ? FarFade(convBase, Far, detailed, planar, readSurface, lpx, im.w, im.h, fadeLight, fadeFrame, cancel) : null;
                // FarDetail = the Untamed detail texture at the grey mean (UxPartLook.DetailTexture)
                string dl = UxCommon.PyLower(dSrc);
                if (!disc.HasExtract(dl, "texture")) throw new UxException("--far-detail: no Untamed texture " + dSrc);
                var da = new UxTexture(disc.ReadExtract(dl, "texture", cancel)).Rgba(); int dn = da.w * da.h;
                var drgb = new double[3 * dn]; for (int i = 0; i < dn; i++) for (int k = 0; k < 3; k++) drgb[3 * i + k] = da.data[da.c * i + k] / 255.0;
                var (d8, drec) = UxPartLook.DetailTexture(drgb, dn);
                string tl = "UXE_" + lv.shortName + "_FarLight", td = "UXE_" + lv.shortName + "_FarDetail"; dMat = "UXE_" + lv.shortName + "_FarLand";
                var sp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", cull);
                var smp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
                assets.Set(tl, "texture", UxBase.TexBc(new UxImage(lpx, im.h, im.w, 3), false), srcTex,
                    "far-detail: " + srcTex + " x gain " + UxJson.Dumps(R(dgain, 4), -1) + " / " + UxImaging.PyFixed(UxPartLook.M_GREY, 2));
                assets.Set(td, "texture", UxBase.TexBc(new UxImage(d8, da.h, da.w, 3), false), dl, "far-detail: Untamed " + dl + " at grey mean " + UxImaging.PyFixed(UxPartLook.M_GREY, 2));
                assets.Set(dMat, "material", UxMaterials.BuildMaterial(stock, "Template_Diffuse_AO", new[] { tl, td }, sp, new List<JObj> { smp, smp }), "ux_materials",
                    "Template_Diffuse_AO [" + tl + ", " + td + "]");
                var dm = new List<string>(detailed); dm.Sort(string.CompareOrdinal); var dml = new List<object>(); foreach (string s in dm) dml.Add(s);
                detailRec = new JObj().Set("option", optRows).Set("materials", dml).Set("material", dMat).Set("template", "Template_Diffuse_AO").Set("textures", new List<object> { tl, td })
                    .Set("colour_map", srcTex).Set("detail_source", dl).Set("detail_size", new List<object> { (long)da.w, (long)da.h }).Set("tiles", tiles).Set("grey_mean", UxPartLook.M_GREY)
                    .Set("texture_mean", R(mean, 4)).Set("land_mean", R(wmean, 4)).Set("land_mean_rule", allPlanar ? "land triangles: bilinear sample at the planar map of the centroid x triangle area" : "land triangles: bilinear sample at the UV0 centroid x triangle area")
                    .Set("land_tris", landTris).Set("land_area_ft2", UxNp.Round(area, 0))
                    .Set("uv_window", new List<object> { UxNp.Round(uMin, 4), UxNp.Round(vMin, 4), UxNp.Round(uMax, 4), UxNp.Round(vMax, 4) }).Set("uv_window_texel_mean", R(bmean, 4))
                    .Set("gain", R(dgain, 4)).Set("gain_whole_texture", R(gain, 4)).Set("clipped_frac", UxNp.Round((double)clip / n, 4))
                    .Set("clipped_frac_uv_window", UxNp.Round((double)clipW / Math.Max(nW, 1), 4)).Set("cullmode", cull).Set("detail", drec);
                if (fadeRec != null) detailRec.Set("fade", fadeRec);
                if (maskRec != null) detailRec.Set("gain_rule", "1: the --far-mask colour map is Untamed's albedo (the gain toward the ground's mean left out)");
            }
            bool ground = false; foreach (var kv in land) if (!detailed.Contains(kv.Key)) ground = true;
            if (ground)
            {
                assets.Set(name, "texture", tex, gndTex, "far-tint: " + gndTex + " x gain " + UxJson.Dumps(R(ggain, 4), -1));
                assets.Set(name, "material", mat, "ux_materials", "Template_Diffuse [" + name + "]");
            }
            detailRec?.Set("far_ground_shipped", ground);
            // --far-road: the road material on its diffuse x GAIN, on the far land's template
            var road = new Dictionary<string, string>(StringComparer.Ordinal); JObj roadRec = null;
            if (roadRows != null && roadRows.Count > 0)
            {
                if (roadRows.Count != 1) throw new UxException("--far-road: one road material per build");
                var (rm, rg, rv) = UxTrackOptions.ParseFarRoad(roadRows[0]);
                var mr = mats.Get(rm) as JObj; var rt = mr?.Get("textures") as List<object>; string tpl = mr?.Get("template") as string;
                if (mr == null || rt == null || rt.Count == 0 || !(rt[0] is string) || (tpl != "Template_Diffuse_Nrm" && tpl != "Template_Diffuse"))
                    throw new UxException("--far-road: " + rm + " is not a converted Template_Diffuse or Template_Diffuse_Nrm material");
                if (land.Has(rm)) throw new UxException("--far-road: " + rm + " is a far land material");
                long uses = 0;
                foreach (var e in convBase)
                    if (Far(e, out var P)) foreach (object xo in (List<object>)UxEntities.GetValue(P["MaterialList"])) if ((xo as JObj)?.Get("asset") as string == rm) uses++;
                if (uses == 0) throw new UxException("--far-road: no far-scenery entity draws " + rm);
                string diffuse = (string)rt[0], tg = "UXE_" + lv.shortName + "_FarRoadShade", rn = "UXE_" + lv.shortName + "_FarRoad", rd = "UXE_" + lv.shortName + "_FarRoadTex";
                long rcull = UxJson.Get(mr, "source", "xenon_states", "CULLMODE") is long rxc && rxc == 0 ? 1 : 3;
                byte g8 = (byte)(UxNp.Clip(rg, 0, 1) * 255 + 0.5);
                var rsp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", rcull);
                var rsmp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
                assets.Set(tg, "texture", UxBase.ConstantTexture(new int[] { g8, g8, g8 }, 4, 4, false), "ux_build_track", "far-road: " + rm + "'s albedo factor " + UxJson.Dumps(rg, -1) + " (4 x 4 grey " + g8 + ")");
                // the converted diffuse as it is, under a name of its own: the builder walks only the converted materials' textures, and the road
                // material it replaces (no longer referenced) takes its textures out of the package with it
                assets.Set(rd, "texture", work.ReadBytes(texturesDir + "/" + diffuse + ".texture"), diffuse, "far-road: the converted " + diffuse + " as it is");
                assets.Set(rn, "material", UxMaterials.BuildMaterial(stock, "Template_Diffuse_AO", new[] { tg, rd }, rsp, new List<JObj> { rsmp, rsmp }), "ux_materials",
                    "Template_Diffuse_AO [" + tg + ", " + rd + "]");
                road[rm] = rn;
                roadRec = new JObj().Set("option", new List<object> { roadRows[0] }).Set("material", rm).Set("source_template", tpl).Set("as", rn).Set("template", "Template_Diffuse_AO")
                    .Set("textures", new List<object> { tg, rd }).Set("diffuse_source", diffuse).Set("gain", rg).Set("shade_u8", (long)g8).Set("vscale", rv).Set("cullmode", rcull).Set("uses", uses)
                    .Set("left_out", "the road mask's edge blend into the land (the outer ~6 % of the strip), the mask-weighted specular and the normal map");
            }
            long changed = 0;
            var planarGroups = new JObj();      // --far-detail-planar: surface -> the groups re-pointed from a planar material
            foreach (var e in convBase)
            {
                if (!Far(e, out var P)) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                var nl = new List<object>(); bool diff = false;
                foreach (object xo in ml)
                {
                    if (xo is JObj x && x.Get("asset") is string a && land.Has(a))
                    {
                        if (planar.Contains(a))
                        {
                            if (!detailed.Contains(a)) throw new UxException("--far-detail-planar: " + a + " has no --far-detail row");
                            string psn = P.Has("SurfaceAsset") ? (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string : null;
                            if (psn == null) throw new UxException("--far-detail-planar: a far entity drawing " + a + " has no SurfaceAsset");
                            if (!(planarGroups.Get(psn) is List<object> pgl)) planarGroups.Set(psn, pgl = new List<object>());
                            if (!pgl.Contains((long)nl.Count)) pgl.Add((long)nl.Count);
                        }
                        var c = new JObj(); foreach (var kv in x.items) c.Set(kv.Key, kv.Key == "asset" ? (object)(detailed.Contains(a) ? dMat : name) : kv.Value);
                        nl.Add(c); diff = true;
                    }
                    else if (xo is JObj y && y.Get("asset") is string b && road.TryGetValue(b, out string rto))
                    {   // --far-road
                        var c = new JObj(); foreach (var kv in y.items) c.Set(kv.Key, kv.Key == "asset" ? (object)rto : kv.Value);
                        nl.Add(c); diff = true;
                    }
                    else nl.Add(xo);
                }
                if (diff) { UxEntities.SetValue(P["MaterialList"], nl); changed++; }
            }
            if (planar.Count > 0)
            {   // --far-detail-planar: the colour map's planar map (the terrain stage's 'base' texture and its uv map) for FarDetailUv
                var pcoef = PlanarCoef(!allPlanar, out string baseTex, out string mapId);
                if (detailRec == null) throw new UxException("--far-detail-planar needs --far-detail");
                var pms = new List<string>(planar); pms.Sort(string.CompareOrdinal); var pml = new List<object>(); foreach (string s in pms) pml.Add(s);
                var prec = new JObj().Set("materials", pml).Set("texture", baseTex).Set("map", mapId).Set("coef", pcoef).Set("groups", planarGroups);
                if (allPlanar) prec.Set("colour_map", srcTex).Set("rule", "every far land group planar: its colour-map UV = the planar map of the vertex position (u, v = x c0 + z c2 + c4, x c1 + z c3 + c5), the land mean taken at it");
                else prec.Set("rule", "these groups' colour-map UV = the planar map of the vertex position (u, v = x c0 + z c2 + c4, x c1 + z c3 + c5); left out of the land mean");
                detailRec.Set("planar", prec);
            }
            var landNames = new List<object>(); var ln = new List<string>(land.Keys); ln.Sort(string.CompareOrdinal); foreach (string s in ln) landNames.Add(s);
            var rec = new JObj().Set("option", "auto").Set("materials", landNames).Set("texture", srcTex).Set("target", R(target, 4)).Set("source_mean", R(mean, 4))
                .Set("gain", R(gain, 4)).Set("entities", changed).Set("asset", name);
            if (gndTex != srcTex) rec.Set("ground_texture", gndTex).Set("ground_source_mean", R(gmean, 4)).Set("ground_gain", R(ggain, 4));      // (only then: every other record stays)
            log?.Invoke("far tint: " + PyStrs(ln) + " -> " + name + " (gain " + UxJson.Dumps(R(gain, 3), -1) + ") on " + changed + " far-scenery entities");
            if (maskRec != null)
            {
                rec.Set("far_mask", maskRec);
                log?.Invoke("far mask: " + srcTex + " composed for " + maskRec.Get("material") + " (" + UxJson.Dumps(maskRec.Get("triangles"), -1) + " far land triangles, height factor mean " +
                    UxJson.Dumps(maskRec.Get("height_factor_mean"), -1) + ", colour mean " + UxJson.Dumps(maskRec.Get("colour_mean"), -1) + ")");
            }
            if (roadRec != null)
            {
                rec.Set("far_road", roadRec);
                log?.Invoke("far road: " + roadRec.Get("material") + " -> " + roadRec.Get("as") + " (" + UxJson.Dumps(roadRec.Get("textures"), -1) + ", albedo x " +
                    UxJson.Dumps(roadRec.Get("gain"), -1) + ", uv0.v x " + UxJson.Dumps(roadRec.Get("vscale"), -1) + ")");
            }
            if (detailRec != null)
            {
                rec.Set("far_detail", detailRec);
                log?.Invoke("far detail: " + UxJson.Dumps(detailRec.Get("materials"), -1) + " -> " + dMat + " (gain " + UxJson.Dumps(detailRec.Get("gain"), -1) + " over the land's mean " +
                    UxJson.Dumps(detailRec.Get("land_mean"), -1) + ", " + UxJson.Dumps(detailRec.Get("detail_source"), -1) + " x " + UxJson.Dumps(detailRec.Get("tiles"), -1) + ")");
            }
            return (rec, assets);
        }

        /// --far-mask (issue #66): the far land's colour map from its RGB mask (w x h, the disc texture), as Untamed's far land program composes it
        /// (Pine Lakes' PL_LndMrk: its colour texture fetch at UV0 x 1 is PL_LndMrk_RGB, and the colour is lerp(lerp(M.r, C, M.g), BLUE, M.b) with
        /// C = lerp(LOW, HIGH, sat((world y - Y0) / (Y1 - Y0))): a grey, a height-dependent ground colour and a forest colour; the program's two
        /// grain overlays are the far detail's part). The height factor is baked per texel: every far land triangle of the material (by its UV0)
        /// gives the texels whose centre lies in it its interpolated Untamed height (game y - lift); a texel under several triangles takes their
        /// mean factor, one under none the mean of its covered neighbours (four passes, for the filter at the charts' edges), else 1.
        static (UxImage im, JObj rec) FarMask(IList<UxElem> convBase, FarPred far, (string material, double[] low, double[] high, double[] blue, double y0, double y1) o,
            UxImage mask, double lift, Func<string, byte[]> readSurface, CancellationToken cancel)
        {
            int w = mask.w, h = mask.h; var hs = new double[w * h]; var hn = new int[w * h]; long tris = 0; double yMin = double.PositiveInfinity, yMax = double.NegativeInfinity;
            foreach (var e in convBase)
            {
                cancel.ThrowIfCancellationRequested();
                if (!far(e, out var P) || !P.Has("SurfaceAsset")) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string;
                double[] M = UxPcScene.GetMatrix(e);
                var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                for (int gi = 0; gi < gs.Count && gi < ml.Count; gi++)
                {
                    if (!(ml[gi] is JObj x && x.Get("asset") as string == o.material)) continue;
                    var g = gs[gi]; int[] tri = UxRmesh.StripToTris(g.strip); var v = g.verts;
                    double Hf(int at) => UxNp.HalfToFloat(UxBin.U16LE(v, at));
                    for (int t = 0; t + 2 < tri.Length; t += 3)
                    {
                        var U = new double[3]; var V = new double[3]; var F = new double[3];
                        for (int q = 0; q < 3; q++)
                        {
                            int at = tri[t + q] * UxMesh.VTX_STRIDE;
                            U[q] = Hf(at + UxMesh.VTX_UV0) * w - 0.5; V[q] = Hf(at + UxMesh.VTX_UV0 + 2) * h - 0.5;
                            double y = Hf(at) * M[1] + Hf(at + 2) * M[5] + Hf(at + 4) * M[9] + M[13] - lift;
                            yMin = Math.Min(yMin, y); yMax = Math.Max(yMax, y);
                            F[q] = UxNp.Clip((y - o.y0) / (o.y1 - o.y0), 0, 1);
                        }
                        double d0 = (V[1] - V[2]) * (U[0] - U[2]) + (U[2] - U[1]) * (V[0] - V[2]);
                        if (Math.Abs(d0) < 1e-12) continue;
                        tris++;
                        int x0 = (int)Math.Floor(Math.Min(U[0], Math.Min(U[1], U[2]))), x1 = (int)Math.Ceiling(Math.Max(U[0], Math.Max(U[1], U[2])));
                        int y0 = (int)Math.Floor(Math.Min(V[0], Math.Min(V[1], V[2]))), y1 = (int)Math.Ceiling(Math.Max(V[0], Math.Max(V[1], V[2])));
                        for (int ty = Math.Max(0, y0); ty <= Math.Min(h - 1, y1); ty++)
                            for (int tx = Math.Max(0, x0); tx <= Math.Min(w - 1, x1); tx++)
                            {
                                double l1 = ((V[1] - V[2]) * (tx - U[2]) + (U[2] - U[1]) * (ty - V[2])) / d0, l2 = ((V[2] - V[0]) * (tx - U[2]) + (U[0] - U[2]) * (ty - V[2])) / d0, l3 = 1 - l1 - l2;
                                if (l1 < -1e-9 || l2 < -1e-9 || l3 < -1e-9) continue;
                                hs[ty * w + tx] += l1 * F[0] + l2 * F[1] + l3 * F[2]; hn[ty * w + tx]++;
                            }
                    }
                }
            }
            if (tris == 0) throw new UxException("--far-mask: no far land triangle draws " + o.material);
            long covered = 0, dil = 0; double fsum = 0;
            for (int i = 0; i < w * h; i++) if (hn[i] > 0) { hs[i] /= hn[i]; hn[i] = 1; covered++; fsum += hs[i]; }
            for (int pass = 0; pass < 4; pass++)
            {
                var add = new List<(int i, double f)>();
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x; if (hn[i] > 0) continue;
                        double f = 0; int c = 0;
                        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= w || yy >= h || hn[yy * w + xx] == 0) continue;
                            f += hs[yy * w + xx]; c++;
                        }
                        if (c > 0) add.Add((i, f / c));
                    }
                foreach (var (i, f) in add) { hs[i] = f; hn[i] = 1; dil++; }
            }
            var px = new byte[3 * w * h]; var csum = new double[3];
            for (int i = 0; i < w * h; i++)
            {
                double f = hn[i] > 0 ? hs[i] : 1.0, r = mask.data[i * mask.c] / 255.0, gg = mask.data[i * mask.c + 1] / 255.0, b = mask.data[i * mask.c + 2] / 255.0;
                for (int k = 0; k < 3; k++)
                {
                    double c = r + ((o.low[k] + (o.high[k] - o.low[k]) * f) / 255.0 - r) * gg; c += (o.blue[k] / 255.0 - c) * b;
                    px[3 * i + k] = (byte)(UxNp.Clip(c, 0, 1) * 255 + 0.5); csum[k] += c;
                }
            }
            List<object> C3(double[] a) => new List<object> { a[0], a[1], a[2] };
            var rec = new JObj().Set("material", o.material).Set("rule", "lerp(lerp(R, lerp(low, high, h), G), blue, B) / 255, h = sat((Untamed y - y0) / (y1 - y0)) of the far land at the texel")
                .Set("low", C3(o.low)).Set("high", C3(o.high)).Set("blue", C3(o.blue)).Set("y0", o.y0).Set("y1", o.y1).Set("size", new List<object> { (long)w, (long)h }).Set("triangles", tris)
                .Set("texels_covered", covered).Set("texels_dilated", dil).Set("height_factor_mean", UxNp.Round(fsum / Math.Max(covered, 1), 4))
                .Set("untamed_y", new List<object> { UxNp.Round(yMin, 1), UxNp.Round(yMax, 1) })
                .Set("colour_mean", new List<object> { UxNp.Round(csum[0] / (w * h), 4), UxNp.Round(csum[1] / (w * h), 4), UxNp.Round(csum[2] / (w * h), 4) });
            return (new UxImage(px, h, w, 3), rec);
        }

        /// --far-detail-fade (issue #67): the far land's vertex-colour fade painted into the FarLight pixels lpx (w x h x 3, the colour map's grid):
        /// per far land triangle of a detailed, non-planar group with a vertex below weight 1 (vertex colour R, byte VTX_COL + 2 of the PC B G R A),
        /// every texel whose centre lies in it (by its UV0, the colour map's UV) takes lerp(ground, far, w): w and the place (x, z) interpolated, the
        /// ground the light map light (G x G x 3, the part look's world light, frame) at (x, z) / M_GREY, bilinear: the light the near ground draws
        /// there (its detail at the grey mean, as FarDetail). Then two passes: a texel under no far land triangle beside a painted one takes their mean.
        static JObj FarFade(IList<UxElem> convBase, FarPred far, HashSet<string> detailed, HashSet<string> planar, Func<string, byte[]> readSurface, byte[] lpx, int w, int h,
            byte[] light, UxPartLook.LightFrame frame, CancellationToken cancel)
        {
            int G = (int)Math.Round(Math.Sqrt(light.Length / 3));
            var painted = new bool[w * h]; var covered = new bool[w * h]; long tris = 0, texels = 0; double wsum = 0; var gsum = new double[3]; var fsum = new double[3];
            double Lt(int x, int y, int k) => light[(Math.Max(0, Math.Min(G - 1, y)) * G + Math.Max(0, Math.Min(G - 1, x))) * 3 + k] / 255.0;
            foreach (var e in convBase)
            {
                cancel.ThrowIfCancellationRequested();
                if (!far(e, out var P) || !P.Has("SurfaceAsset")) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string;
                double[] M = UxPcScene.GetMatrix(e);
                var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                for (int gi = 0; gi < gs.Count && gi < ml.Count; gi++)
                {
                    if (!(ml[gi] is JObj x && x.Get("asset") is string a && detailed.Contains(a)) || planar.Contains(a)) continue;
                    var g = gs[gi]; int[] tri = UxRmesh.StripToTris(g.strip); var v = g.verts;
                    double Hf(int at) => UxNp.HalfToFloat(UxBin.U16LE(v, at));
                    for (int t = 0; t + 2 < tri.Length; t += 3)
                    {
                        var o = new[] { tri[t] * UxMesh.VTX_STRIDE, tri[t + 1] * UxMesh.VTX_STRIDE, tri[t + 2] * UxMesh.VTX_STRIDE };
                        var wt = new double[3]; bool low = false;
                        for (int q = 0; q < 3; q++) { wt[q] = v[o[q] + UxMesh.VTX_COL + 2] / 255.0; if (v[o[q] + UxMesh.VTX_COL + 2] < 255) low = true; }
                        if (low) tris++;
                        var U = new double[3]; var V = new double[3]; var X = new double[3]; var Z = new double[3];
                        for (int q = 0; q < 3; q++)
                        {
                            U[q] = Hf(o[q] + UxMesh.VTX_UV0) * w - 0.5; V[q] = Hf(o[q] + UxMesh.VTX_UV0 + 2) * h - 0.5;
                            double px = Hf(o[q]), py = Hf(o[q] + 2), pz = Hf(o[q] + 4);
                            X[q] = px * M[0] + py * M[4] + pz * M[8] + M[12]; Z[q] = px * M[2] + py * M[6] + pz * M[10] + M[14];
                        }
                        double d0 = (V[1] - V[2]) * (U[0] - U[2]) + (U[2] - U[1]) * (V[0] - V[2]);
                        if (Math.Abs(d0) < 1e-12) continue;
                        int x0 = (int)Math.Floor(Math.Min(U[0], Math.Min(U[1], U[2]))), x1 = (int)Math.Ceiling(Math.Max(U[0], Math.Max(U[1], U[2])));
                        int y0 = (int)Math.Floor(Math.Min(V[0], Math.Min(V[1], V[2]))), y1 = (int)Math.Ceiling(Math.Max(V[0], Math.Max(V[1], V[2])));
                        for (int ty = Math.Max(0, y0); ty <= Math.Min(h - 1, y1); ty++)
                            for (int tx = Math.Max(0, x0); tx <= Math.Min(w - 1, x1); tx++)
                            {
                                double l1 = ((V[1] - V[2]) * (tx - U[2]) + (U[2] - U[1]) * (ty - V[2])) / d0, l2 = ((V[2] - V[0]) * (tx - U[2]) + (U[0] - U[2]) * (ty - V[2])) / d0, l3 = 1 - l1 - l2;
                                if (l1 < -1e-9 || l2 < -1e-9 || l3 < -1e-9) continue;
                                covered[ty * w + tx] = true;
                                if (!low || painted[ty * w + tx]) continue;
                                double ww = l1 * wt[0] + l2 * wt[1] + l3 * wt[2], wx = l1 * X[0] + l2 * X[1] + l3 * X[2], wz = l1 * Z[0] + l2 * Z[1] + l3 * Z[2];
                                double gu = (wx - frame.cx + frame.side / 2) / frame.side * G - 0.5, gv = (frame.side / 2 - (wz - frame.cz)) / frame.side * G - 0.5;
                                int gx = (int)Math.Floor(gu), gy = (int)Math.Floor(gv); double fx = gu - gx, fy = gv - gy;
                                int i = ty * w + tx;
                                for (int k = 0; k < 3; k++)
                                {
                                    double gl = ((Lt(gx, gy, k) * (1 - fx) + Lt(gx + 1, gy, k) * fx) * (1 - fy) + (Lt(gx, gy + 1, k) * (1 - fx) + Lt(gx + 1, gy + 1, k) * fx) * fy) / UxPartLook.M_GREY;
                                    double fl = lpx[3 * i + k] / 255.0, c = UxNp.Clip(gl * (1 - ww) + fl * ww, 0, 1);
                                    gsum[k] += gl; fsum[k] += fl;
                                    lpx[3 * i + k] = (byte)(c * 255 + 0.5);
                                }
                                texels++; painted[i] = true; wsum += ww;
                            }
                    }
                }
            }
            long dil = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                var add = new List<(int i, byte r, byte g, byte b)>();
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x; if (painted[i] || covered[i]) continue;
                        double r = 0, gg = 0, b = 0; int n = 0;
                        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= w || yy >= h || (dx == 0 && dy == 0)) continue;
                            int j = yy * w + xx; if (!painted[j]) continue;
                            r += lpx[3 * j]; gg += lpx[3 * j + 1]; b += lpx[3 * j + 2]; n++;
                        }
                        if (n > 0) add.Add((i, (byte)(r / n + 0.5), (byte)(gg / n + 0.5), (byte)(b / n + 0.5)));
                    }
                foreach (var (i, r, gg, b) in add) { lpx[3 * i] = r; lpx[3 * i + 1] = gg; lpx[3 * i + 2] = b; painted[i] = true; dil++; }
            }
            var R4 = new Func<double[], List<object>>(a => new List<object> { UxNp.Round(a[0] / Math.Max(texels, 1), 4), UxNp.Round(a[1] / Math.Max(texels, 1), 4), UxNp.Round(a[2] / Math.Max(texels, 1), 4) });
            return new JObj().Set("rule", "lerp(the light map at the texel's place / M_GREY, the far light, the vertex weight R / 255) under the far land triangles below weight 1")
                .Set("triangles", tris).Set("texels", texels).Set("texels_dilated", dil).Set("weight_mean", UxNp.Round(wsum / Math.Max(texels, 1), 4))
                .Set("ground_light_mean", R4(gsum)).Set("far_light_mean", R4(fsum)).Set("light_px", (long)G).Set("light_side_ft", frame.side);
        }
        delegate bool FarPred(UxElem e, out UxEntities.PropMap P);

        /// --far-detail-planar: the far entity's model matrix (its ModelAsset's pivot) when it is not exactly the identity, else null (no reader,
        /// no model asset or an identity matrix: the entity matrix alone, the arithmetic as before). Lakewood's LW_EoW_1..4 carry a 1.07 scale.
        static float[] FarModelMatrix(UxEntities.PropMap P, Func<string, byte[]> readModel)
        {
            if (readModel == null || !P.Has("ModelAsset")) return null;
            string mn = (UxEntities.GetValue(P["ModelAsset"]) as JObj)?.Get("asset") as string; if (mn == null) return null;
            float[] m = UxRmesh.ReadModel(readModel(mn)).matrix;
            for (int i = 0; i < 16; i++) if (m[i] != (i % 5 == 0 ? 1f : 0f)) return m;
            return null;
        }

        /// --far-detail, the meshes (after the dropped-material filter, which may have cut groups out): every group an entity's MaterialList
        /// puts on the far-land material (rec 'material') gets UV1 = its UV0 (the colour map's coordinates, the bytes as they are) and UV0 =
        /// UV0 x tiles, less the floor of the group's minimum so that the float16 values stay small (whole tiles: the tiling still meets the
        /// next group's). Every other group (roads) keeps its bytes. Returns the changed surfaces by name and adds the counts to rec.
        /// centre (--far-detail-centre, issue #60): less the rounded middle of the surface's far land range instead, one whole-tile shift for all
        /// its far land groups: the largest float16 value halves (Greenfield x 100: 57 -> 29 tiles; the rounding error 8 -> 4 px of the 512 px
        /// grain) and the groups of one surface (the meshes stage's 4,800-vertex splits) get the same shift, so their shared vertices meet exactly.
        internal static UxOrdered<(string name, string type), byte[]> FarDetailUv(IList<UxElem> convBase, JObj rec, Func<string, byte[]> readSurface, bool centre = false,
            Func<string, byte[]> readModel = null)
        {
            string mat = (string)rec.Get("material"); double tiles = UxJson.Num(rec.Get("tiles"));
            var plRec = rec.Get("planar") as JObj; double[] pcoef = null; JObj pgroups = null; long nPlanar = 0;
            if (plRec != null)
            {   // --far-detail-planar
                var cl = (List<object>)plRec.Get("coef"); pcoef = new double[6]; for (int i = 0; i < 6; i++) pcoef[i] = UxJson.Num(cl[i]);
                pgroups = (JObj)plRec.Get("groups");
            }
            var outp = new UxOrdered<(string name, string type), byte[]>(); var done = new Dictionary<string, string>(StringComparer.Ordinal);
            long nGroups = 0, nTris = 0, nVerts = 0, nEnt = 0; var per = new JObj();
            foreach (var e in convBase)
            {
                var P = UxEntities.PropsOf(e);
                if (!P.Has("MaterialList") || !P.Has("SurfaceAsset")) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                var idx = new List<int>(); for (int i = 0; i < ml.Count; i++) if ((ml[i] as JObj)?.Get("asset") as string == mat) idx.Add(i);
                if (idx.Count == 0) continue;
                nEnt++;
                string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string, key = string.Join(",", idx);
                if (done.TryGetValue(sn, out string k0))
                {
                    if (k0 != key) throw new UxException("--far-detail: " + sn + " is drawn with the far land on groups " + k0 + " and on groups " + key);
                    continue;
                }
                done[sn] = key;
                var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                if (gs.Count != ml.Count) throw new UxException("--far-detail: " + sn + " has " + gs.Count + " groups, its MaterialList " + ml.Count);
                long sTris = 0, sVerts = 0, sPlanar = 0; var spans = new List<object>();
                if (pgroups != null && pgroups.Get(sn) is List<object> pg && pg.Count > 0)
                {   // --far-detail-planar: these groups' colour-map UV is the planar map of the position (written over UV0 here, so the rule
                    // below takes it as the colour map's UV1 and tiles it into UV0 as for every other far land group)
                    if (UxPcScene.Prop(e, "Matrix") == null) throw new UxException("--far-detail-planar: " + sn + "'s entity has no matrix");
                    double[] M = UxPcScene.GetMatrix(e); float[] Mn = FarModelMatrix(P, readModel);
                    foreach (object po in pg)
                    {
                        int gi = (int)UxJson.Int(po);
                        if (!idx.Contains(gi)) throw new UxException("--far-detail-planar: " + sn + " group " + gi + " is not drawn with the far land");
                        var g = gs[gi]; var v = (byte[])g.verts.Clone(); int nv = v.Length / UxMesh.VTX_STRIDE;
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * UxMesh.VTX_STRIDE;
                            double x = UxNp.HalfToFloat(UxBin.U16LE(v, o)), y = UxNp.HalfToFloat(UxBin.U16LE(v, o + 2)), z = UxNp.HalfToFloat(UxBin.U16LE(v, o + 4));
                            if (Mn != null) { double mx = x * Mn[0] + y * Mn[4] + z * Mn[8] + Mn[12], my = x * Mn[1] + y * Mn[5] + z * Mn[9] + Mn[13], mz = x * Mn[2] + y * Mn[6] + z * Mn[10] + Mn[14]; x = mx; y = my; z = mz; }
                            double wx = x * M[0] + y * M[4] + z * M[8] + M[12], wz = x * M[2] + y * M[6] + z * M[10] + M[14];
                            UxTerrainStage.ApplyMap(pcoef, wx, wz, out double pu, out double pv);
                            UxBin.PutU16(v, o + UxMesh.VTX_UV0, UxNp.DoubleToHalf(pu)); UxBin.PutU16(v, o + UxMesh.VTX_UV0 + 2, UxNp.DoubleToHalf(pv));
                        }
                        gs[gi] = new UxMeshes.PcGroup { strip = g.strip, verts = v, layout = g.layout }; sPlanar++;
                    }
                    nPlanar += sPlanar;
                }
                double cu = 0, cv = 0;
                if (centre)
                {   // the surface's far land range, in tiles: its rounded middle is every group's shift
                    double a0 = double.PositiveInfinity, a1 = double.NegativeInfinity, b0 = double.PositiveInfinity, b1 = double.NegativeInfinity;
                    foreach (int gi in idx)
                    {
                        var g = gs[gi]; int nv = g.verts.Length / UxMesh.VTX_STRIDE;
                        if (g.layout == "crowd") throw new UxException("--far-detail: " + sn + " group " + gi + " is a crowd group");
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * UxMesh.VTX_STRIDE + UxMesh.VTX_UV0;
                            double tu = UxNp.HalfToFloat(UxBin.U16LE(g.verts, o)) * tiles, tv = UxNp.HalfToFloat(UxBin.U16LE(g.verts, o + 2)) * tiles;
                            a0 = Math.Min(a0, tu); a1 = Math.Max(a1, tu); b0 = Math.Min(b0, tv); b1 = Math.Max(b1, tv);
                        }
                    }
                    cu = Math.Round((a0 + a1) / 2, MidpointRounding.ToEven); cv = Math.Round((b0 + b1) / 2, MidpointRounding.ToEven);
                }
                foreach (int gi in idx)
                {
                    var g = gs[gi]; if (g.layout == "crowd") throw new UxException("--far-detail: " + sn + " group " + gi + " is a crowd group");
                    var v = (byte[])g.verts.Clone(); int nv = v.Length / UxMesh.VTX_STRIDE;
                    double u0 = double.PositiveInfinity, v0 = double.PositiveInfinity, u1 = double.NegativeInfinity, v1 = double.NegativeInfinity;
                    for (int i = 0; i < nv; i++)
                    {
                        int o = i * UxMesh.VTX_STRIDE + UxMesh.VTX_UV0;
                        double tu = UxNp.HalfToFloat(UxBin.U16LE(v, o)) * tiles, tv = UxNp.HalfToFloat(UxBin.U16LE(v, o + 2)) * tiles;
                        u0 = Math.Min(u0, tu); v0 = Math.Min(v0, tv); u1 = Math.Max(u1, tu); v1 = Math.Max(v1, tv);
                    }
                    if (centre)
                    {   // the largest |UV0| written
                        spans.Add(new List<object> { UxNp.Round(Math.Max(u1 - cu, cu - u0), 2), UxNp.Round(Math.Max(v1 - cv, cv - v0), 2) });
                        u0 = cu; v0 = cv;
                    }
                    else
                    {
                        u0 = Math.Floor(u0); v0 = Math.Floor(v0);
                        spans.Add(new List<object> { UxNp.Round(u1 - u0, 2), UxNp.Round(v1 - v0, 2) });      // the largest UV0 written (float16: 1 / 1024 of a tile below 2, 1 / 256 below 8)
                    }
                    for (int i = 0; i < nv; i++)
                    {
                        int o = i * UxMesh.VTX_STRIDE; ushort hu = UxBin.U16LE(v, o + UxMesh.VTX_UV0), hv = UxBin.U16LE(v, o + UxMesh.VTX_UV0 + 2);
                        UxBin.PutU16(v, o + UxMesh.VTX_UV1, hu); UxBin.PutU16(v, o + UxMesh.VTX_UV1 + 2, hv);
                        UxBin.PutU16(v, o + UxMesh.VTX_UV0, UxNp.DoubleToHalf(UxNp.HalfToFloat(hu) * tiles - u0)); UxBin.PutU16(v, o + UxMesh.VTX_UV0 + 2, UxNp.DoubleToHalf(UxNp.HalfToFloat(hv) * tiles - v0));
                    }
                    gs[gi] = new UxMeshes.PcGroup { strip = g.strip, verts = v, layout = g.layout };
                    sTris += UxRmesh.StripToTris(g.strip).Length / 3; sVerts += nv;
                }
                outp[(sn, "surface")] = UxMeshes.WriteSurfacePc(gs);
                var gl = new List<object>(); foreach (int gi in idx) gl.Add((long)gi);
                var srec = new JObj().Set("groups", gl).Set("of_groups", (long)gs.Count).Set("uv0_max", spans).Set("tris", sTris).Set("verts", sVerts);
                if (centre) srec.Set("uv0_shift", new List<object> { cu, cv });
                if (sPlanar > 0) srec.Set("planar_groups", sPlanar);
                per.Set(sn, srec);
                nGroups += idx.Count; nTris += sTris; nVerts += sVerts;
            }
            rec.Set("uv", centre ? "UV1 = UV0 (the colour map); UV0 = UV0 x tiles - round(the middle of the surface's far land range)"
                : "UV1 = UV0 (the colour map); UV0 = UV0 x tiles - floor(the group's minimum)").Set("entities", nEnt).Set("surfaces", per)
                .Set("groups", nGroups).Set("tris", nTris).Set("verts", nVerts);
            if (plRec != null)
            {   // every group FarTint re-pointed from a planar material is written (a surface the dropped-material filter cut is renamed)
                long want = 0; foreach (var kv in pgroups.items) want += ((List<object>)kv.Value).Count;
                if (nPlanar != want) throw new UxException("--far-detail-planar: " + nPlanar + " of " + want + " planar groups written (a far surface renamed by the dropped-material filter?)");
                plRec.Set("planar_groups_written", nPlanar);
            }
            return outp;
        }

        /// --uv-scale (issue #64 finding 10): every surface a scene entity (the converted level and the free ride extras) draws with a --uv-scale
        /// material on some groups: those groups' UV0 x (su, sv), less the rounded middle of the surface's scaled range on each axis whose factor
        /// is not 1 (an axis at 1 keeps its bytes; one shift per material and surface, so its groups' shared vertices meet). A surface drawn with
        /// two different material lists, or a material on no surface, throws. Returns the record and the changed surfaces by name.
        internal static (JObj record, UxOrdered<(string name, string type), byte[]> surfaces) MaterialUvScale(IList<UxElem> convBase, IList<UxElem> frX, IList<string> rows,
            Func<string, byte[]> readSurface)
        {
            var scale = new Dictionary<string, (double su, double sv)>(StringComparer.Ordinal);
            foreach (string row in rows) { var (m, su, sv) = UxTrackOptions.ParseUvScale(row); scale[m] = (su, sv); }
            var outp = new UxOrdered<(string name, string type), byte[]>(); var done = new Dictionary<string, string>(StringComparer.Ordinal);
            var per = new JObj(); long nGroups = 0, nVerts = 0, nEnt = 0; var used = new HashSet<string>(StringComparer.Ordinal);
            var all = new List<UxElem>(convBase); all.AddRange(frX);
            foreach (var e in all)
            {
                var P = UxEntities.PropsOf(e);
                if (!P.Has("MaterialList") || !P.Has("SurfaceAsset")) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                var idx = new List<int>(); var mats = new List<string>();
                for (int i = 0; i < ml.Count; i++) { string a = (ml[i] as JObj)?.Get("asset") as string; mats.Add(a); if (a != null && scale.ContainsKey(a)) idx.Add(i); }
                if (idx.Count == 0) continue;
                nEnt++;
                string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string, key = string.Join("|", mats);
                if (done.TryGetValue(sn, out string k0))
                {
                    if (k0 != key) throw new UxException("--uv-scale: " + sn + " is drawn with two material lists (" + k0 + " / " + key + ")");
                    continue;
                }
                done[sn] = key;
                var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                if (gs.Count != ml.Count) throw new UxException("--uv-scale: " + sn + " has " + gs.Count + " groups, its MaterialList " + ml.Count);
                var gl = new List<object>(); var shifts = new List<object>(); long sVerts = 0;
                var mset = new SortedSet<string>(StringComparer.Ordinal); foreach (int gi in idx) mset.Add(mats[gi]);
                foreach (string mg in mset)
                {   // per material: one shift for all its groups on the surface
                    var (su, sv) = scale[mg]; used.Add(mg);
                    double a0 = double.PositiveInfinity, a1 = double.NegativeInfinity, b0 = double.PositiveInfinity, b1 = double.NegativeInfinity;
                    foreach (int gi in idx)
                    {
                        if (mats[gi] != mg) continue;
                        var g = gs[gi]; if (g.layout == "crowd") throw new UxException("--uv-scale: " + sn + " group " + gi + " is a crowd group");
                        int nv = g.verts.Length / UxMesh.VTX_STRIDE;
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * UxMesh.VTX_STRIDE + UxMesh.VTX_UV0;
                            double tu = UxNp.HalfToFloat(UxBin.U16LE(g.verts, o)) * su, tv = UxNp.HalfToFloat(UxBin.U16LE(g.verts, o + 2)) * sv;
                            a0 = Math.Min(a0, tu); a1 = Math.Max(a1, tu); b0 = Math.Min(b0, tv); b1 = Math.Max(b1, tv);
                        }
                    }
                    double cu = su == 1 ? 0 : Math.Round((a0 + a1) / 2, MidpointRounding.ToEven), cv = sv == 1 ? 0 : Math.Round((b0 + b1) / 2, MidpointRounding.ToEven);
                    foreach (int gi in idx)
                    {
                        if (mats[gi] != mg) continue;
                        var g = gs[gi]; var v = (byte[])g.verts.Clone(); int nv = v.Length / UxMesh.VTX_STRIDE;
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * UxMesh.VTX_STRIDE + UxMesh.VTX_UV0;
                            if (su != 1) UxBin.PutU16(v, o, UxNp.DoubleToHalf(UxNp.HalfToFloat(UxBin.U16LE(v, o)) * su - cu));
                            if (sv != 1) UxBin.PutU16(v, o + 2, UxNp.DoubleToHalf(UxNp.HalfToFloat(UxBin.U16LE(v, o + 2)) * sv - cv));
                        }
                        gs[gi] = new UxMeshes.PcGroup { strip = g.strip, verts = v, layout = g.layout };
                        gl.Add((long)gi); sVerts += nv;
                    }
                    shifts.Add(new List<object> { mg, cu, cv, UxNp.Round(Math.Max(a1 - cu, cu - a0), 2), UxNp.Round(Math.Max(b1 - cv, cv - b0), 2) });
                }
                outp[(sn, "surface")] = UxMeshes.WriteSurfacePc(gs);
                per.Set(sn, new JObj().Set("groups", gl).Set("of_groups", (long)gs.Count).Set("shift", shifts).Set("verts", sVerts));
                nGroups += gl.Count; nVerts += sVerts;
            }
            foreach (var kv in scale) if (!used.Contains(kv.Key)) throw new UxException("--uv-scale: no scene surface is drawn with " + kv.Key);
            var opt = new List<object>(); foreach (string r in rows) opt.Add(r);
            var rec = new JObj().Set("option", opt).Set("uv", "UV0 = UV0 x (su, sv) - round(the middle of the surface's scaled range) on an axis whose factor is not 1")
                .Set("surfaces", per).Set("shift_row", "[material, u shift, v shift, largest |u|, largest |v|]").Set("entities", nEnt).Set("groups", nGroups).Set("verts", nVerts);
            return (rec, outp);
        }

        /// --far-road, the meshes (after the far detail's UVs: both rewrite the far surfaces): every group an entity's MaterialList puts on the
        /// far road material (rec 'as') gets UV0.v = UV0.v x vscale less the rounded middle of the surface's road range (whole repeats of the
        /// road texture: the look is the same, the float16 values stay small); UV0.u and UV1 keep their bytes. Returns the changed surfaces.
        internal static UxOrdered<(string name, string type), byte[]> FarRoadUv(IList<UxElem> convBase, JObj rec, Func<string, byte[]> readSurface)
        {
            string mat = (string)rec.Get("as"); double vs = UxJson.Num(rec.Get("vscale"));
            var outp = new UxOrdered<(string name, string type), byte[]>(); var done = new Dictionary<string, string>(StringComparer.Ordinal);
            long nGroups = 0, nVerts = 0; var per = new JObj();
            foreach (var e in convBase)
            {
                var P = UxEntities.PropsOf(e);
                if (!P.Has("MaterialList") || !P.Has("SurfaceAsset")) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                var idx = new List<int>(); for (int i = 0; i < ml.Count; i++) if ((ml[i] as JObj)?.Get("asset") as string == mat) idx.Add(i);
                if (idx.Count == 0) continue;
                string sn = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string, key = string.Join(",", idx);
                if (done.TryGetValue(sn, out string k0))
                {
                    if (k0 != key) throw new UxException("--far-road: " + sn + " is drawn with the far road on groups " + k0 + " and on groups " + key);
                    continue;
                }
                done[sn] = key;
                var gs = UxMeshes.ReadSurfacePc(readSurface(sn));
                if (gs.Count != ml.Count) throw new UxException("--far-road: " + sn + " has " + gs.Count + " groups, its MaterialList " + ml.Count);
                double b0 = double.PositiveInfinity, b1 = double.NegativeInfinity; long sVerts = 0;
                foreach (int gi in idx)
                {
                    var g = gs[gi]; if (g.layout == "crowd") throw new UxException("--far-road: " + sn + " group " + gi + " is a crowd group");
                    int nv = g.verts.Length / UxMesh.VTX_STRIDE;
                    for (int i = 0; i < nv; i++) { double tv = UxNp.HalfToFloat(UxBin.U16LE(g.verts, i * UxMesh.VTX_STRIDE + UxMesh.VTX_UV0 + 2)) * vs; b0 = Math.Min(b0, tv); b1 = Math.Max(b1, tv); }
                }
                double cv = Math.Round((b0 + b1) / 2, MidpointRounding.ToEven);
                foreach (int gi in idx)
                {
                    var g = gs[gi]; var v = (byte[])g.verts.Clone(); int nv = v.Length / UxMesh.VTX_STRIDE;
                    for (int i = 0; i < nv; i++)
                    {
                        int o = i * UxMesh.VTX_STRIDE + UxMesh.VTX_UV0 + 2;
                        UxBin.PutU16(v, o, UxNp.DoubleToHalf(UxNp.HalfToFloat(UxBin.U16LE(v, o)) * vs - cv));
                    }
                    gs[gi] = new UxMeshes.PcGroup { strip = g.strip, verts = v, layout = g.layout };
                    sVerts += nv;
                }
                outp[(sn, "surface")] = UxMeshes.WriteSurfacePc(gs);
                var gl = new List<object>(); foreach (int gi in idx) gl.Add((long)gi);
                per.Set(sn, new JObj().Set("groups", gl).Set("of_groups", (long)gs.Count).Set("v_shift", cv).Set("v_max", UxNp.Round(Math.Max(b1 - cv, cv - b0), 2)).Set("verts", sVerts));
                nGroups += idx.Count; nVerts += sVerts;
            }
            rec.Set("uv", "UV0.v = UV0.v x vscale - round(the middle of the surface's road range); UV0.u and UV1 as they are").Set("surfaces", per).Set("groups", nGroups).Set("verts", nVerts);
            return outp;
        }
        static string PyStrs(List<string> s) { var b = new StringBuilder("["); for (int i = 0; i < s.Count; i++) { if (i > 0) b.Append(", "); b.Append('\'').Append(s[i]).Append('\''); } return b.Append(']').ToString(); }

        static bool SameTables(UxBxml a, UxBxml b)
        {
            if (a.strings.Count != b.strings.Count || a.attrs.Count != b.attrs.Count || a.nodes.Count != b.nodes.Count) return false;
            for (int i = 0; i < a.strings.Count; i++) if (a.strings[i] != b.strings[i]) return false;
            for (int i = 0; i < a.attrs.Count; i++) for (int k = 0; k < 4; k++) if (a.attrs[i][k] != b.attrs[i][k]) return false;
            for (int i = 0; i < a.nodes.Count; i++) for (int k = 0; k < 8; k++) if (a.nodes[i][k] != b.nodes[i][k]) return false;
            return true;
        }

        /// rename_scene(subs, rename): sub-scene names and every string attribute / value.
        static int RenameScene(List<UxSubScene> subs, IDictionary<string, string> rename)
        {
            int n = 0;
            foreach (var s in subs)
            {
                if (rename.TryGetValue(s.name, out string nn) && nn != s.name) { s.name = nn; n++; }
                foreach (var c in s.chunks) n += RenameTree(c, rename);
            }
            return n;
        }
        static int RenameTree(UxElem root, IDictionary<string, string> rename)
        {
            int n = 0;
            foreach (var x in root.Iter())
            {
                foreach (var a in x.attrs)
                    if (a.type == 1 && a.str != null && rename.TryGetValue(a.str, out string na) && na != a.str) { a.str = na; n++; }
                if (x.vtype == 1 && x.value is string v && rename.TryGetValue(v, out string nv) && nv != v) { x.value = nv; n++; }
            }
            return n;
        }

        /// One resource of the package being written.
        sealed class Blob { public UxElem elem; public byte[] logical; public bool compress; public byte[] stored; }

        /// rebuild_database (pkg.rebuild_with_additions + the slot rename + removals): the database bytes; the package goes to `package`.
        /// replacements / additions carry LOGICAL bytes; `packing` decides the stored form of every resource that has a Compress
        /// element in the reference ('raw' also drops the element). Returns (database, renamed strings, logical bytes, assets).
        /// coreSafeRaw: --lzx-core-safe (null = off): every LZX chunk is checked by UxLzxEncoder.CoreSafe, the chunks stored raw are
        /// added as 'name.type#chunk' (package order; the reference checks its encode pool, replacements then additions).
        static (byte[] database, int renamed, long logical, int assets) RebuildDatabase(UxTrackSet ts, UxTemplateAssets TA, IDictionary<(string, string), byte[]> replacements,
            IList<(string name, string type, byte[] data)> additions, string targetPackage, IDictionary<string, string> rename, ICollection<(string, string)> removals, Stream package,
            string packing, int threads, CancellationToken cancel, List<string> coreSafeRaw = null)
        {
            var root = ts.db.ToTree();
            var handles = root.Find("Handles");
            var pkgs = root.Find("Packages").FindAll("Package");
            UxElem tp = null;
            foreach (var p in pkgs) if (p.AttrStr("name") == targetPackage) { tp = p; break; }
            UxBin.Require(tp != null, "no package " + targetPackage);
            UxElem tmplC = null;
            foreach (var p in pkgs) { foreach (var a in p.FindAll("Asset")) if (a.Find("Compress") != null) { tmplC = a; break; } if (tmplC != null) break; }
            UxBin.Require(tmplC != null && handles != null && handles.children.Count > 0, "database without a compressed asset / handle to copy");
            var tmplH = handles.children[0];
            var rem = new HashSet<(string, string)>(removals ?? new (string, string)[0]);
            if (rem.Count > 0)
            {
                int nEl = 0, nH = 0;
                foreach (var p in pkgs) foreach (var e in p.FindAll("Asset")) if (rem.Contains((e.AttrStr("name"), e.AttrStr("type")))) nEl++;
                foreach (var h in handles.children) if (rem.Contains((h.AttrStr("name"), h.AttrStr("type")))) nH++;
                if (nEl != rem.Count || nH != rem.Count) throw new UxException("removal of " + rem.Count + " assets: " + nEl + " package entries, " + nH + " handles (want one each)");
                foreach (var p in pkgs) p.children.RemoveAll(e => e.tag == "Asset" && rem.Contains((e.AttrStr("name"), e.AttrStr("type"))));
                handles.children.RemoveAll(h => rem.Contains((h.AttrStr("name"), h.AttrStr("type"))));
            }
            var have = new HashSet<(string, string)>(); var haveL = new HashSet<(string, string)>();
            foreach (var a in ts.assets) { have.Add((a.name, a.type)); haveL.Add((UxCommon.PyLower(a.name), a.type)); }
            var newElems = new Dictionary<UxElem, byte[]>(UxBxmlRef.Instance);
            foreach (var (name, typ, data) in additions)
            {
                if (have.Contains((name, typ)) || haveL.Contains((UxCommon.PyLower(name), typ))) throw new UxException("asset already exists (ignoring case): " + name + "." + typ);
                var e = tmplC.DeepCopy();
                e.attrs = new List<UxAttr> { new UxAttr("name", name), new UxAttr("type", typ) };
                tp.children.Add(e); newElems[e] = data;
                var h = tmplH.DeepCopy(); h.attrs = new List<UxAttr> { new UxAttr("name", name), new UxAttr("type", typ) };
                handles.children.Add(h);
            }
            var old = new Dictionary<(int, string, string), UxPcAsset>();
            foreach (var a in ts.assets) old[(a.pkg_node, a.name, a.type)] = a;
            // ---- the layout plan: per package the kept assets in their old order, then the additions
            var plan = new List<List<Blob>>();
            for (int pi = 0; pi < pkgs.Count; pi++)
            {
                var items = new List<(double order, Blob blob)>();
                foreach (var e in pkgs[pi].FindAll("Asset"))
                {
                    if (newElems.TryGetValue(e, out byte[] nb)) { items.Add((double.PositiveInfinity, new Blob { elem = e, logical = nb, compress = true })); continue; }
                    var a = old[(ts.packages[pi], e.AttrStr("name"), e.AttrStr("type"))];
                    byte[] logical = replacements != null && replacements.TryGetValue(a.Key, out var r) && r != null ? r : TA.Logical(a);
                    items.Add((a.Offset, new Blob { elem = e, logical = logical, compress = a.compressed }));
                }
                UxNp.StableSort(items, (x, y) => x.order.CompareTo(y.order));
                var list = new List<Blob>(); foreach (var it in items) list.Add(it.blob);
                plan.Add(list);
            }
            // ---- the stored form of every resource
            var all = new List<Blob>(); foreach (var l in plan) all.AddRange(l);
            long logicalBytes = 0; foreach (var bl in all) logicalBytes += bl.logical.Length;
            if (packing == "raw")
                foreach (var bl in all) { bl.stored = bl.logical; if (bl.compress) bl.elem.children.RemoveAll(c => c.tag == "Compress"); }
            else
            {
                var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Environment.ProcessorCount, CancellationToken = cancel };
                Parallel.For(0, all.Count, po, i =>
                {
                    var bl = all[i];
                    bl.stored = !bl.compress ? bl.logical : packing == "lzx" ? UxLzxEncoder.EncodeBlob(bl.logical) : UxLzxEncoder.StoredBlob(bl.logical);
                });
                if (coreSafeRaw != null && packing == "lzx")
                {   // ux_build_track.lzx_core_safe (DESIGN 24.60)
                    var raw = new List<int>[all.Count];
                    Parallel.For(0, all.Count, po, i =>
                    {
                        var bl = all[i]; if (!bl.compress) return;
                        var r = new List<int>(); bl.stored = UxLzxEncoder.CoreSafe(bl.stored, bl.logical, r);
                        if (r.Count > 0) raw[i] = r;
                    });
                    for (int i = 0; i < all.Count; i++)
                        if (raw[i] != null) foreach (int k in raw[i]) coreSafeRaw.Add(all[i].elem.AttrStr("name") + "." + all[i].elem.AttrStr("type") + "#" + k.ToString(CultureInfo.InvariantCulture));
                }
            }
            // ---- offsets, sizes and the package bytes
            void SetU(UxElem el, string key, long val)
            {
                foreach (var at in el.attrs)
                    if (at.name == key)
                    {
                        var b = new byte[4];
                        if (at.type == 4) UxBin.PutU32(b, 0, checked((uint)val)); else UxBin.PutI32(b, 0, checked((int)val));
                        at.raw = b; at.str = null;
                        return;
                    }
                throw new UxException("no attribute " + key);
            }
            long pos = 0;
            for (int pi = 0; pi < pkgs.Count; pi++)
            {
                long newPo = pos;
                foreach (var bl in plan[pi])
                {
                    var heap = bl.elem.Find("Heap");
                    SetU(heap, "offset", pos - newPo); SetU(heap, "size", bl.stored.Length);
                    package.Write(bl.stored, 0, bl.stored.Length); pos += bl.stored.Length;
                    bl.stored = null;
                }
                foreach (string k in new[] { "offset", "heapOffset" }) if (pkgs[pi].Attr(k) != null) SetU(pkgs[pi], k, newPo);
            }
            int n = RenameTree(root, rename);
            return (UxBxml.EncodeTree(root, ts.db.version, ts.db.unknown), n, logicalBytes, all.Count);
        }
        sealed class UxBxmlRef : IEqualityComparer<UxElem>
        {
            public static readonly UxBxmlRef Instance = new UxBxmlRef();
            public bool Equals(UxElem a, UxElem b) => ReferenceEquals(a, b);
            public int GetHashCode(UxElem e) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e);
        }

        // ================================================================================================ the build
        sealed class Item { public byte[] data; public (string name, string type) src; public Item(byte[] d, (string, string) s) { data = d; src = s; } }

        sealed class Builder
        {
            readonly UxContext ctx; readonly UxDisc disc; readonly UxTrackOptions o; readonly UxBuildShared sh; readonly Action<float, string> progress; readonly CancellationToken cancel;
            readonly UxLevelRow lv; readonly UxPaths paths; readonly Action<string> log;
            readonly string slot, tslot; readonly UxBase.Descriptor @base;
            /// FREESTYLE.md: a freestyle arena is a free-ride track (Beta_Fmx_Track_Slot_N) on the stock base's free-ride kit: no tdf, gate, board,
            /// scenario kit or SectionRace; S8 (ux_race) is not run.
            readonly bool fmx; JObj freestyle;
            readonly UxOrdered<string, string> rename = new UxOrdered<string, string>(StringComparer.Ordinal);
            readonly List<object> problems = new List<object>(), warnings = new List<object>();
            readonly JObj info = new JObj();
            readonly UxBuildResult result = new UxBuildResult();
            /// plan-option3 part E (UxFrSound): the bytes of the world's sound file, written beside the track's files (null: none).
            byte[] frSoundFile;
            UxTrackSet ts; UxTemplateAssets TA; List<UxSubScene> subs; UxBxml levelBxml; UxBase.HfRoleSet hfRoles;
            UxMaterialsOptions matOpts; Dictionary<string, string> dirs; JObj stageRecord = new JObj();
            UxEntitiesResult ents; JObj edoc; UxRaceResult raceRes; JObj race; byte[] tdfBytes;
            readonly UxOrdered<(string name, string type), UxAsset> extraAssets = new UxOrdered<(string, string), UxAsset>();
            readonly JObj combined = new JObj();
            /// --ec-water nat: the national water stage's result (its kept surfaces feed UxFrLines.FordDetours); null: none.
            UxWater.Result natWater;
            /// --forest bedford3: the forest stage's result (its written trees keep a ford detour clear, UxFrLines.FordDetours); null: none.
            UxForest.Result forestRes;
            JObj splitgate; UxAssetMap splitgateAssets;
            UxSources sources; UxOrdered<(string name, string type), byte[]> variantAssets = new UxOrdered<(string, string), byte[]>();
            List<UxElem> frExtra = new List<UxElem>(); double[] hf; int hfN;
            HashSet<string> finalDropped;
            UxOrdered<string, UxScreens.ScreenMaterial> screenMats = new UxOrdered<string, UxScreens.ScreenMaterial>(StringComparer.Ordinal);
            readonly UxOrdered<(string name, string type), (string source, string origin)> extraSources = new UxOrdered<(string, string), (string, string)>();
            UxOrdered<(string name, string type), string> renames = new UxOrdered<(string, string), string>();
            (string name, string type) zonesKey; ((string name, string type) key, byte[] data)? cameraflashReplacement;
            JObj assetRecord; UxOrdered<(string name, string type), string> scriptRen = new UxOrdered<(string, string), string>();

            public Builder(UxContext ctx, UxDisc disc, UxTrackOptions o, UxBuildShared sh, Action<float, string> progress, CancellationToken cancel)
            {
                this.ctx = ctx; this.disc = disc; this.o = o; this.sh = sh; this.progress = progress; this.cancel = cancel;
                lv = ctx.disc.lv; paths = o.paths ?? new UxPaths(); log = ctx.log ?? (s => { });
                fmx = UxCommon.IsFmx(lv);
                slot = UxCommon.RaceSlotName(lv, o.slot);
                // a freestyle arena: FortDodge's free-ride kit; a freestyle world: its national's base (NAT_Bedford) with the free-ride kit
                @base = fmx ? UxBase.Resolve(UxCommon.IsFmxWorld(lv) ? o.baseLevel : sh.@base.level, "sx", "freeride") : UxCommon.IsNat(lv) ? sh.For(o.baseLevel).@base : sh.@base;
                tslot = @base.stem;
                // the race line asset: tslot + tdf_suffix(tslot) -> slot + tdf_suffix(slot) (-sx -> -sx; a national NAT_Bedford-nat -> Beta_Nat_..._1-nat)
                foreach (string s in SUFFIXES) rename[tslot + (s == "-sx" ? UxCommon.TdfSuffix(tslot) : s)] = slot + (s == "-sx" ? UxCommon.RaceTdfSuffix(lv, slot) : s);
                if (UxEvent.Waypoint(lv)) rename[tslot + UxEvent.WP_SUBSCENE] = slot + UxEvent.WP_SUBSCENE;      // phase W: the base's emptied waypoint sub-scene
            }
            /// phase W (a waypoint race): the gates of "<slot>WaypointRace" (UxEvent.WaypointGates), null for every other build.
            List<UxElem> wpGates;
            JObj reseatRec; List<KeyValuePair<long, double[]>> propMoveRec;
            /// --level-env untamed (DESIGN 24.55): the level environment (its water cube is the reflection source), null = template.
            UxSkyEnv.LevelEnvResult levelEnv;

            /// A step boundary: cancellation, the garbage of the step before (the stages leave hundreds of MB of decoded assets behind:
            /// collecting here keeps the peak near the live data), the progress callback.
            void Step(float f, string text)
            {
                cancel.ThrowIfCancellationRequested();
                if (o.collect) GC.Collect();
                progress?.Invoke(f, text);
            }
            /// Progress inside a step (no collection): the national scenery between 0.72 and 0.78 takes 7-12 s.
            void Progress(float f, string text)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Invoke(f, text);
            }
            T Timed<T>(string name, Func<T> f)
            {
                var sw = Stopwatch.StartNew(); T r = f();
                result.steps.Add(new KeyValuePair<string, double>(name, sw.Elapsed.TotalSeconds));
                return r;
            }
            void Timed(string name, Action f) => Timed(name, () => { f(); return 0; });

            /// role(name): the base's asset name for a sketch terrain role name (Custom_DISP, Custom_TopDown ... Custom_Zones).
            string Role(string name)
            {
                string n = hfRoles.Role(name);
                if (string.IsNullOrEmpty(n)) throw new UxException("stock base " + tslot + " has no " + name + " role");
                return n;
            }
            UxSubScene Sub(string suffix)
            {
                foreach (var s in subs) if (s.name == tslot + suffix) return s;
                throw new UxException("template scene has no sub-scene " + tslot + suffix);
            }

            // ------------------------------------------------------------------ main
            public UxBuildResult Run(string outFolder)
            {
                var clock = Stopwatch.StartNew();
                Step(0.00f, "reading the stock base " + tslot);
                Timed("base", LoadTemplate);
                RunStages();
                // ---- S7 / S8 in memory
                Step(0.62f, "entities");
                var items = Timed("entities", () =>
                {
                    var eo = o.EntitiesOptions(dirs["collision"], dirs["materials"]);
                    ents = UxEntities.Convert(ctx.disc, ctx.stock, ctx.work, eo, null, cancel);
                    var its = new List<KeyValuePair<string, UxElem>>(ents.items);
                    if (o.reseatOnGround.Length > 0) reseatRec = ReseatOnGround(ctx.disc, ctx.work, dirs["terrain"], its, o.ReseatIds, log, cancel);      // DESIGN 24.18
                    if (o.propMove.Length > 0) propMoveRec = PropMoves(its, o.propMove, log);                                                          // DESIGN 24.22
                    ents.Require();
                    edoc = ents.doc;
                    return its;
                });
                Step(0.66f, "race line");
                if (!fmx) Timed("race", () =>
                {
                    var ro = o.RaceOptions(slot);
                    raceRes = UxRace.BuildRace(ctx.disc, ctx.stock, ctx.work, ro, slot, sh.RaceTemplateFor(@base.level), null, cancel);
                    race = raceRes.race; tdfBytes = raceRes.tdf;
                    var rp = race.Get("problems") as List<object>;
                    if (rp != null && rp.Count > 0) throw new UxException("ux_race: " + UxJson.Dumps(rp, -1));
                    var tdf = Obj(race.Get("tdf"));
                    if ((string)tdf.Get("asset") != slot + UxCommon.RaceTdfSuffix(lv, slot) || UxBin.Md5(tdfBytes) != (string)UxJson.Get(tdf, "facts", "md5")) throw new UxException("ux_race tdf asset " + tdf.Get("asset") + " / md5 mismatch");
                    if (o.lappacing == "none" && raceRes.lapPacing != null) throw new UxException("--lappacing none but ux_race returned lap pacing bytes");
                    if (o.lappacing == "untamed" && (raceRes.lapPacing == null || (string)UxJson.Get(race, "lappacing", "engine_check") != "PASS"))
                        throw new UxException("lap pacing missing or fails the engine-reader check");
                    var failed = new List<string>();
                    if (race.Get("checks") is JObj checks)
                        foreach (var kv in checks.items)
                            if (kv.Value is bool bv && !bv || kv.Value is JObj cj && cj.Get("ok") is bool ok && !ok) failed.Add(kv.Key);
                    if (failed.Count > 0) warnings.Add("ux_race checks not ok (reported, not gated here): " + PyList(failed));
                    tdfBytes = RaceLineTuning(ctx.work, dirs["terrain"], o, race, tdfBytes, log);       // DESIGN 24.17: AI limits, window, steep ...
                });
                if (UxEvent.Waypoint(lv)) Timed("waypoint", () =>
                {   // phase W: the gates of the waypoint sub-scene (written by Write), from the Untamed gates
                    var used = new HashSet<long>(); foreach (var it in items) used.Add(EntityId(it.Value));
                    foreach (var s in subs) foreach (var e in s.Entities()) used.Add(UxPcScene.EntityId(e));
                    var (g, grec) = UxEvent.WaypointGates(lv, ctx.disc.ReadFile("scene", cancel), ctx.stock, UxCommon.YLift(lv), used, ctx.disc);
                    wpGates = g; info.Set("waypoint", grec);
                    log("waypoint race: " + g.Count + " gates into " + slot + UxEvent.WP_SUBSCENE + " (" + grec.Get("untamed_gates") + " Untamed gates + the finish copy of gate 0)");
                });
                Step(0.72f, o.levelEnv != "template" ? "sky and light" : "tuff blocks, water, panels");
                Timed("assemble", () =>
                {
                    // ---- combined round (DESIGN 23): tuff blocks, EC water, MassiveAd panels (screens: collect_assets)
                    if (o.levelEnv != "template")
                    {
                        LevelEnv();         // visual round (DESIGN 24.55): Untamed sky + light, before the combined round
                        Progress(0.73f, "tuff blocks, water, panels");
                    }
                    items = CombinedEntities(items);
                    // ---- FREESTYLE.md: the ramp faces carried by the ramp entities
                    if (fmx) items = FreestyleRamps(items);
                    if (fmx && UxCommon.IsWorld(lv) && o.collect) GC.Collect();      // a world's whole trncol (the carried faces' crop) is garbage now
                    // ---- --split-gate untamed (the Untamed drop gate on the base drop gate + its base)
                    if (o.splitGate == "untamed") items.AddRange(SplitGate());
                });
                List<UxElem> conv = null;
                if (UxCommon.IsWorld(lv)) Progress(0.76f, "scene");
                Timed("scene", () => conv = AssembleScene(items));
                Step(0.78f, "assets");
                UxOrdered<(string name, string type), Item> data = null; UxOrdered<(string name, string type), byte[]> replacements = null;
                Timed("assets", () => (data, replacements) = CollectAssets(conv));
                Step(0.86f, "writing the track");
                Timed("write", () => Write(outFolder, conv, data, replacements));
                result.seconds = clock.Elapsed.TotalSeconds;
                info.Set("seconds", UxNp.PyRound(result.seconds, 1));
                result.info = BuildInfo();
                ctx.work.WriteJson("build_info.json", result.info);
                foreach (object w in warnings) result.warnings.Add(w as string);
                Step(1f, "done");
                return result;
            }

            // ------------------------------------------------------------------ template
            void LoadTemplate()
            {
                var share = sh.For(@base.level);
                ts = share.ts; TA = share.TA;
                var loaded = UxPcScene.Load(ctx.stock.BaseFile("scene", tslot));
                var lvb = new UxBxml(ctx.stock.BaseFile("level", tslot));
                var md5 = new JObj();
                foreach (string k in UxCommon.SlotFileKinds) md5.Set(k, UxStock.StockPin(tslot, k));
                info.Set("template", new JObj().Set("dir", @base.Folder(paths)).Set("slot", tslot).Set("md5", md5).Set("md5_txt", "ok"));
                var (ks, nl, prep) = UxBase.Prepare(@base, loaded, lvb, ctx.stock, log, UxEvent.Waypoint(lv) ? UxEvent.WP_EMPTY_KEEP : null);
                subs = ks; levelBxml = nl;
                hfRoles = UxBase.HfRoles(subs, tslot, ts);
                info.Set("base", @base.Record(paths).Set("preparation", prep).Set("hf_roles", hfRoles.Record()));
            }

            // ------------------------------------------------------------------ stages S1-S6
            /// Stages.ensure_all: level, terrain, meshes, collision, materials, textures, each into its variant folder. A stage is reused
            /// when build_stages.json says it was completed for the same disc level, options and port version (o.reuseStages).
            void RunStages()
            {
                matOpts = o.MaterialsOptions();
                var copt = new UxCollisionOptions { type9 = o.type9, popClip = o.popClip, threads = o.threads };
                dirs = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "level", "" }, { "meshes", "meshes" }, { "terrain", "terrain" }, { "collision", UxCollision.OutDirFor(false, o.type9) },
                    { "materials", "materials" + (matOpts.Tag().Length > 0 ? "-" + matOpts.Tag() : "") }, { "textures", UxTextures.OutDirFor(o.texMax) },
                };
                JObj stamp = o.reuseStages && ctx.work.Exists("build_stages.json") ? ctx.work.ReadJsonObj("build_stages.json") : new JObj();
                string identity = PORT + " " + UxCommon.LevelKey(lv) + " " + UxBin.Sha256(ctx.disc.ReadFile("database", cancel));
                if (stamp.Get("identity") as string != identity) stamp = new JObj().Set("identity", identity);
                // the level stage's options (Stages.stale 'level'): rigid_models, and on a national lod_models, keep_far (sorted) and dress (sorted set)
                var lopt = new UxLevelOptions { rigidModels = o.rigidModels };
                string levelKey = "rigid_models=" + o.rigidModels;
                if (o.national)
                {
                    var kf = new List<string>(o.keepFarScenery); kf.Sort(string.CompareOrdinal);
                    var ds = new SortedSet<string>(o.dress, StringComparer.Ordinal);
                    lopt.lodModels = o.lodModels;
                    lopt.keepFar = o.keepFarScenery.Length > 0 ? (string[])o.keepFarScenery.Clone() : null;     // argv order in (level.json records it sorted)
                    lopt.dress = ds.Count > 0 ? new List<string>(ds).ToArray() : null;
                    levelKey += " lod_models=" + o.lodModels + " keep_far=" + string.Join(",", kf) + " dress=" + string.Join(",", ds);
                    if (o.dropModels.Length > 0)
                    {   // M14 follow-up (in the key only when set: the other builds' stage records are unchanged)
                        var dm = new SortedSet<string>(o.dropModels, StringComparer.Ordinal);
                        lopt.dropModels = new List<string>(dm).ToArray();
                        levelKey += " drop_models=" + string.Join(",", dm);
                    }
                }
                var stages = new (string name, float at, string options, string manifest, Action run)[]
                {
                    ("level", 0.02f, levelKey, "level.json", () => UxLevel.Convert(ctx.disc, ctx.work, lopt, null, cancel)),
                    ("terrain", 0.10f, "occ_map=" + o.occMap, "terrain/terrain.json", () => UxTerrainStage.Convert(ctx.disc, ctx.work, new UxTerrainOptions { occ_map = o.occMap, jobs = o.threads, collect = o.collect },
                        (what, f) => progress?.Invoke(0.10f + 0.20f * (float)f, "converting: " + what), cancel, null)),         // the stage's steps, 0.10 .. 0.30
                    ("meshes", 0.30f, "", "meshes/meshes.json", () => UxMeshes.Convert(ctx.disc, ctx.work, new UxMeshesOptions { threads = o.threads }, null, cancel)),
                    ("collision", 0.38f, "type9=" + o.type9 + " pop_clip=" + o.popClip, dirs["collision"] + "/collision.json", () => UxCollision.Convert(ctx, copt)),
                    ("materials", 0.48f, UxJson.Dumps(matOpts.AsDict(), -1), dirs["materials"] + "/materials.json", () => UxMaterials.Convert(ctx, matOpts)),
                    ("textures", 0.56f, "tex_max=" + I(o.texMax), dirs["textures"] + "/textures.json", () => UxTextures.Convert(ctx, new UxTexturesOptions { texMax = o.texMax, threads = o.threads })),
                };
                bool upstreamRan = false;
                foreach (var st in stages)
                {
                    Step(st.at, "converting: " + st.name);
                    string dirText = paths.Work(lv, dirs[st.name].Length == 0 ? null : dirs[st.name]);
                    bool fresh = !upstreamRan && stamp.Get(st.name) as string == st.options && ctx.work.Exists(st.manifest);
                    if (fresh)
                    {
                        stageRecord.Set(st.name, new JObj().Set("action", "reused").Set("dir", dirText));
                        result.steps.Add(new KeyValuePair<string, double>(st.name, 0));
                        continue;
                    }
                    upstreamRan = true;
                    stamp.items.RemoveAll(kv => kv.Key == st.name);
                    if (o.reuseStages) ctx.work.WriteJson("build_stages.json", stamp);
                    var sw = Stopwatch.StartNew();
                    st.run();
                    double sec = sw.Elapsed.TotalSeconds;
                    result.steps.Add(new KeyValuePair<string, double>(st.name, sec));
                    stageRecord.Set(st.name, new JObj().Set("action", "ran").Set("reason", "run requested (no --reuse)").Set("seconds", UxNp.PyRound(sec, 1)).Set("dir", dirText));
                    stamp.Set(st.name, st.options);
                    ctx.work.WriteJson("build_stages.json", stamp);
                    ctx.disc.ClearCache();
                }
            }

            // ------------------------------------------------------------------ combined round (DESIGN 23)
            /// _extra(assets, tag): registers assets a combined-round module adds to <L>Base.
            void Extra(UxAssetMap assets, string tag)
            {
                foreach (var kv in assets)
                {
                    if (extraAssets.TryGet(kv.Key, out var old))
                    {
                        if (!UxBin.Same(old.data, kv.Value.data)) throw new UxException(tag + " asset " + K(kv.Key) + " offered by " + old.tag + " with other bytes");
                        continue;
                    }
                    extraAssets[kv.Key] = new UxAsset(kv.Value.data, kv.Value.source, kv.Value.origin, tag);
                }
            }

            UxSources NewSources()
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in dirs) if (kv.Key != "level") d[kv.Key] = kv.Value;
                return new UxSources(lv, ctx.work, d, paths);
            }

            /// combined_entities: --bales tuff, --ec-water on | nat (+ the reflection cube), --massive-ads keep | model (+ --massive-ads-skip), and on a
            /// national --backdrop terrain3, --forest bedford3 and --flagger base1, in that order.
            List<KeyValuePair<string, UxElem>> CombinedEntities(List<KeyValuePair<string, UxElem>> items)
            {
                if (o.bales == "tuff")
                {
                    var (rec, need) = UxTuff.Swap(items, lv, o.tuffCollision, o.tuffWraps, log);
                    Extra(UxTuff.Assets(ctx.stock, need, paths), "tuff");
                    combined.Set("tuff", rec);
                }
                else combined.Set("tuff", new JObj().Set("option", "untamed"));
                if (o.ecWater == "on")
                {
                    bool untamed = double.IsNaN(o.ecWaterDepth);
                    string shore = o.ecWaterLook == "arena" ? o.ecWaterShore : "untamed";
                    UxWater.Ground ground = shore == "ground" && UxWater.HasWater(ctx.work) ? WaterGround() : null;
                    var r = UxWater.Build(ctx, null, 0, untamed ? 1e9 : o.ecWaterDepth, o.ecWaterKitOrder, paths, log, o.ecWaterLook, shore, ground);
                    if (untamed) r.record.Set("cap_ft", "untamed");
                    Extra(r.assets, "water");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    if (r.elems.Count > 0 && o.ecWaterSplash == "on") WaterSplash(items, r.record);
                    if (r.elems.Count > 0 && o.ecWaterReflection != "level") WaterReflection(items, r.record, o.ecWaterReflection);
                    combined.Set("ec_water", r.record);
                }
                else if (o.ecWater == "nat")
                {   // DESIGN 24.12: a national's river / lake (the look 'arena', the kit first)
                    double[] hfa = UxEntities.ReadNpy(ctx.work.ReadBytes(dirs["terrain"] + "/hf.npy"), out int[] hsh);
                    UxBin.Require(hsh.Length == 2 && hsh[0] == hsh[1], "hf.npy is not a square 2-D array");
                    var r = UxWater.BuildNat(ctx, hfa, hsh[0], o.NatWaterOptions(), paths, log);
                    natWater = r;
                    Extra(r.assets, "water");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    if (r.elems.Count > 0 && o.ecWaterReflection != "level") WaterReflection(items, r.record, o.ecWaterReflection);
                    combined.Set("ec_water", r.record);
                }
                else combined.Set("ec_water", new JObj().Set("option", "off"));
                cancel.ThrowIfCancellationRequested();
                if (o.massiveAds != "drop")
                {
                    var src = NewSources();
                    if (src.problems.Count > 0) throw new UxException("stage outputs (MassiveAd panels): " + UxJson.Dumps(src.problems, -1));
                    var r = UxAds.Build(ctx, o.massiveAds, matOpts, src, TA, UxCommon.YLift(lv), o.groupNumber, paths, log, o.massiveAdsSkip);
                    Extra(r.assets, "ads");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    combined.Set("massive_ads", r.record);
                }
                else combined.Set("massive_ads", new JObj().Set("option", "drop"));
                cancel.ThrowIfCancellationRequested();
                if (o.backdrop == "terrain3" && UxCommon.IsFrWorld(lv))
                    combined.Set("backdrop", new JObj().Set("option", "off").Set("note", "a free ride world: the ground past the square is terrain parts (drawn and collided)"));
                else if (o.backdrop == "terrain3")
                {   // DESIGN 24.23: the world terrain outside a national's HF (the first DirtLookMaps() call: its TopDown)
                    Progress(0.74f, "backdrop");
                    var (light, lightRec) = BackdropLight();
                    var r = UxBackdrop.Build(ctx, ctx.stock, UxCommon.YLift(lv), DirtLookMaps().topdown, "clip", log, false, light);
                    Extra(r.assets, "backdrop");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    combined.Set("backdrop", r.record.Set("light", lightRec));
                }
                else if (o.backdrop != "off") throw new UxException("--backdrop " + o.backdrop + " is not ported (terrain3 | off)");
                cancel.ThrowIfCancellationRequested();
                if (o.forest == "bedford3")
                {   // DESIGN 24.9 / 24.22: Untamed's trees as the base's forest (after --prop-move)
                    Progress(0.75f, "trees");
                    double[] hfa = UxEntities.ReadNpy(ctx.work.ReadBytes(dirs["terrain"] + "/hf.npy"), out int[] hsh);
                    var share = sh.For(@base.level);
                    var r = UxForest.Build(ctx, share.ts, share.TA, ctx.stock.BaseFile("scene", tslot), tslot, hfa, hsh[0], UxCommon.YLift(lv), GuardTdf(), o.forest, propMoveRec, paths, log,
                        natGroundMaps, o.forestSpecies);      // the cached ground arrays when the backdrop's dirt look read them (else mat alone); --forest-species
                    forestRes = r;
                    Extra(r.assets, "forest");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    combined.Set("forest", r.record);
                }
                else if (o.forest != "off") throw new UxException("--forest " + o.forest + " is not ported (bedford3 | off)");
                cancel.ThrowIfCancellationRequested();
                if (o.flagger == "base1") items.Add(new KeyValuePair<string, UxElem>("Base", BaseFlagger()));      // DESIGN 24.14, last
                else if (o.flagger != "off") throw new UxException("--flagger " + o.flagger + " is not ported (base1 | off)");
                if (UxAuthored.HasEdgeMarkers(lv))
                {   // (agent greenfield-trail) an authored row's edge markers: stock knock-over stakes along both edges of the lap (UxAuthored.Markers.cs)
                    var used = new HashSet<long>(); foreach (var it in items) used.Add(EntityId(it.Value));
                    var r = UxAuthored.EdgeMarkerEntities(ctx.disc, ctx.stock, sh.Prototypes, UxCommon.YLift(lv), o.groupNumber, used, cancel);
                    Extra(r.assets, "edge markers");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    combined.Set("edge_markers", r.record);
                    log("edge markers: " + r.elems.Count + " " + r.record.Get("model") + " (stock, knock-over) along the lap's edges");
                }
                if (UxAuthored.HasGateFlags(lv))
                {   // (agent pinelakes-road, round 3) an authored run's gate flags: a stock flag pair at every gate (UxAuthored.Waypoint.cs)
                    var used = new HashSet<long>(); foreach (var it in items) used.Add(EntityId(it.Value));
                    var r = UxAuthored.GateFlagEntities(ctx.disc, ctx.stock, sh.Prototypes, UxCommon.YLift(lv), used, cancel);
                    Extra(r.assets, "gate flags");
                    foreach (var e in r.elems) items.Add(new KeyValuePair<string, UxElem>("Base", e));
                    combined.Set("gate_flags", r.record);
                    log("gate flags: " + r.elems.Count + " " + r.record.Get("model") + " (stock, render only) at the run's gates");
                }
                var ids = new HashSet<long>();
                foreach (var it in items) if (!ids.Add(EntityId(it.Value))) throw new UxException("combined round: duplicate entity id " + I(EntityId(it.Value)));
                return items;
            }

            /// base_flagger (--flagger base1, DESIGN 24.14 / 24.18): a copy of the base national's own ScoreTowerFlagHolderRSData (the last one of
            /// the stock scene, stripped with the rest of its content; Bedford: FlagPerson_Long and its flag clips) with entity id / Id 18,000,003,
            /// at the Untamed ScoreTowerFlagHolder pose (level.json, shifted) + the lift, each axis rescaled from its Untamed length to the base
            /// entity's (the client poses the skinned character at the core's own size). Its model, materials and clips come from the base
            /// package by the closure walk. Records combined['flagger'].
            UxElem BaseFlagger()
            {
                var (el, rec) = BaseFlaggerEntity(ctx.stock.BaseFile("scene", tslot), ctx.work.ReadJsonObj("level.json"), lv, o.flagger);
                combined.Set("flagger", rec);
                log?.Invoke("flagger: base " + rec.Get("model") + " at " + UxRaceNum.PyRepr(rec.Get("position")));
                return el;
            }

            /// water_ground: --ec-water-shore ground: the client's near albedo on the 2048 client grid of the ground this build draws:
            /// dirt-look stock = UxDirtLook's TopDown composite (the maps TerrainReplacements writes, computed once); dirt-look untamed
            /// = the terrain stage's TopDown on that grid.
            UxWater.Ground WaterGround()
            {
                double S = (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv);
                double[] alb;
                if (o.dirtLook == "stock" || o.dirtLook == "nat")
                {
                    byte[] td = DirtLookMaps().topdown;
                    alb = new double[td.Length];
                    for (int i = 0; i < td.Length; i++) alb[i] = td[i] / 255.0;
                }
                else
                {
                    var tj = ctx.work.ReadJsonObj(dirs["terrain"] + "/terrain.json");
                    string td = UxJson.Get(tj, "ground", "default_topdown") as string ?? "topdown_occ.png";
                    alb = UxDirtLook.OnClientRgb(UxImaging.ReadPngRgb(ctx.work.ReadBytes(dirs["terrain"] + "/" + td)), S);
                }
                return new UxWater.Ground { albedo = alb, n = UxDirtLook.G, S = S };
            }

            /// water_splash: the base ParticleManager's kit + the bike water spray as UXW_<kit>; the base entity is pointed at it.
            void WaterSplash(List<KeyValuePair<string, UxElem>> items, JObj rec)
            {
                foreach (var it in items) if (UxCommon.RsdataType(it.Value) == "ParticleManagerRSData") throw new UxException("--ec-water-splash on: a converted ParticleManagerRSData (the base one is expected)");
                var pms = new List<UxElem>();
                foreach (var e in Sub("Base").Entities()) if (UxCommon.RsdataType(e) == "ParticleManagerRSData") pms.Add(e);
                if (pms.Count != 1) throw new UxException("--ec-water-splash on: " + pms.Count + " ParticleManagerRSData entities in the template Base (want 1)");
                var pm = pms[0];
                var roles = UxWater.ParticleManagerAssets(pm);
                string kit = null;
                foreach (var (role, _) in UxWater.PM_ROLES)
                {
                    if (!roles.TryGetValue(role, out var v) || v.name == null || kit != null && kit != v.name) throw new UxException("--ec-water-splash on: ParticleManager kit names differ (want one name for all three)");
                    kit = v.name;
                }
                byte[] Kit(string t)
                {
                    var ta = TA.Clash(kit, t);
                    if (ta == null || ta.name != kit) throw new UxException("--ec-water-splash on: the base has no " + kit + "." + t);
                    return TA.Logical(ta);
                }
                var (srec, assets) = UxWater.Splash(ctx.stock, Kit("particle"), Kit("partattr"), Kit("texture"), kit, log);
                Extra(assets, "water");
                UxWater.RetargetParticles(pm, (string)srec.Get("assets"));
                srec.Set("entity", EntityId(pm));
                rec.Set("splash", srec);
            }

            /// level_env (--level-env untamed [+ --level-env-hdr SX_FortDodge], DESIGN 24.55): the Untamed sky on the base dome, the light from the
            /// Untamed ImageBasedLight (the base AmbientDirectionalLight edited in place + UXS_LightSLM), the HDR values, the water cube.
            void LevelEnv()
            {
                if (!UxCommon.IsWorld(lv) || o.levelEnv != "untamed") throw new UxException("--level-env " + o.levelEnv + ": untamed, on an outdoor world (national / freestyle world) only");
                byte[] hdrScene = o.levelEnvHdr != "template" ? ctx.stock.BaseFile("scene", o.levelEnvHdr) : null;
                levelEnv = UxSkyEnv.LevelEnv(ctx.disc, ctx.work.ReadJsonObj("level.json"), Sub("Base").Entities(), TA,
                    o.levelEnv, o.levelEnvHdr, hdrScene, paths, log, cancel);
                Extra(levelEnv.assets, "sky");
                info.Set("level_env", levelEnv.record);
                // the later steps read only the water cube (+ its record): drop the checkpoint arrays (the 2880 x 1440 sky lookup grid is 66 MB)
                levelEnv.sky = null; levelEnv.rig = null; levelEnv.slm = null; levelEnv.assets = null;
            }

            /// M14 follow-up: the backdrop's light correction (UxBackdrop.SceneryLightRatio) from the Base AmbientDirectionalLight as the build leaves it (after
            /// --level-env) and the spherical light map it hands the heightfield (AutoSphericalLightMap 1: its SphericalLightMap, UXS_LightSLM of
            /// --level-env untamed). Without its own map the heightfield takes its material's map: no correction (the stock base's light, Sutherlin).
            (double[] ratio, JObj rec) BackdropLight()
            {
                UxElem adl = null; int n = 0;
                foreach (var e in Sub("Base").Entities()) if (UxCommon.RsdataType(e) == "AmbientDirectionalLightRSData") { adl = e; n++; }
                if (n != 1) return (null, new JObj().Set("option", "none").Set("reason", n + " AmbientDirectionalLightRSData in the Base"));
                var P = UxEntities.PropsOf(adl);
                bool auto = P.Has("AutoSphericalLightMap") && UxJson.Num(UxEntities.GetValue(P["AutoSphericalLightMap"])) != 0;
                string slmName = P.Has("SphericalLightMap") ? UxEntities.GetValue(P["SphericalLightMap"]) as string : null;
                byte[] slm = auto && slmName != null && extraAssets.TryGet((slmName, "texture"), out var sa) ? sa.data : null;
                if (slm == null) return (null, new JObj().Set("option", "none").Set("reason", "the heightfield takes its material's light map (AutoSphericalLightMap " + (auto ? 1 : 0) + ")"));
                var bl = UxSkyEnv.MakeBaseLight(P);
                var (ratio, rec) = UxBackdrop.SceneryLightRatio(bl.sun, bl.sunColor, bl.fills, bl.offset, slm);
                var lr = new JObj().Set("option", "terrain").Set("slm", slmName);
                foreach (var kv in rec.items) lr.Set(kv.Key, kv.Value);
                return (ratio, lr);
            }

            /// water_reflection: --ec-water-reflection dim | nolights: the level cube the water reflects (the template Base's
            /// AmbientDirectionalLight _ReflectionMap; in Open Reflex only the water samples it) copied as UXW_<cube> with the stadium
            /// lights dimmed / removed (UxWater.ReflectionCube), and the base entity pointed at the copy in place.
            void WaterReflection(List<KeyValuePair<string, UxElem>> items, JObj rec, string mode)
            {
                foreach (var it in items) if (UxCommon.RsdataType(it.Value) == "AmbientDirectionalLightRSData") throw new UxException("--ec-water-reflection: a converted AmbientDirectionalLightRSData (the base one is expected)");
                var amb = new List<UxElem>();
                foreach (var e in Sub("Base").Entities()) if (UxCommon.RsdataType(e) == "AmbientDirectionalLightRSData") amb.Add(e);
                if (amb.Count != 1) throw new UxException("--ec-water-reflection: " + amb.Count + " AmbientDirectionalLightRSData entities in the template Base (want 1)");
                // --level-env untamed (DESIGN 24.55): the Untamed specular cube is the source; the base cube stays (the bikes' shading)
                var (assets, rrec, name) = WaterReflectionCopy(TA, amb[0], mode, UxCommon.IsWorld(lv), levelEnv?.waterCube, levelEnv?.waterCubeRecord);
                Extra(assets, "water");
                rec.Set("reflection", rrec);
                long n = 0; foreach (var x in (List<object>)rrec.Get("light_texels")) n += (long)((List<object>)x)[2];
                log?.Invoke("EC water reflection: " + name + " = " + rrec.Get("source") + " with " + n + " light texels " + (mode == "dim" ? "dimmed" : mode == "clamp" ? "clamped (hue kept, sun in-painted)" : "in-painted"));
            }

            /// screens(S): --screens stills -> material overrides + generated textures.
            void Screens(UxSources S)
            {
                screenMats = new UxOrdered<string, UxScreens.ScreenMaterial>(StringComparer.Ordinal);
                if (o.screens != "stills") { combined.Set("screens", new JObj().Set("option", "untamed")); return; }
                var r = UxScreens.Build(ctx, disc, n => S.material_entries.Get(n), o.screenLight, paths, log);
                screenMats = r.materials;
                Extra(r.textures, "screens");
                combined.Set("screens", r.record);
            }

            /// add_extra(data): the combined-round assets into <L>Base (see the Python doc for the clash rules).
            void AddExtra(UxOrdered<(string name, string type), Item> data)
            {
                var rec = new JObj();
                foreach (var kv in extraAssets)
                {
                    var key = kv.Key; var x = kv.Value; string name = K(key);
                    var ta = TA.Clash(key.name, key.type);
                    if (ta != null)
                    {
                        if (ta.name == key.name && UxBin.Same(TA.Logical(ta), x.data)) { rec.Set(name, x.tag + ": base copy (identical)"); continue; }
                        if (x.tag == "tuff" && UxCommon.IsWorld(lv) && key.type == "texture" && ta.name == key.name)
                        {   // Crawley Creek: NAT_Bedford holds its own SP_DuncanRacing (other bytes than the stock-lib copy); a national uses the base's print
                            rec.Set(name, x.tag + ": national base copy kept (other bytes)");
                            warnings.Add("tuff texture " + name + ": the national base holds other bytes; its copy is used");
                            continue;
                        }
                        throw new UxException(x.tag + " asset " + name + " clashes with the base asset " + ta.name + " (other bytes)");
                    }
                    if (data.TryGet(key, out var have))
                    {
                        if (!UxBin.Same(have.data, x.data)) throw new UxException(x.tag + " asset " + name + " differs from the converted asset of that name");
                        rec.Set(name, x.tag + ": = converted asset"); continue;
                    }
                    foreach (var k in data.Keys) if (k.type == key.type && UxCommon.PyLower(k.name) == UxCommon.PyLower(key.name)) throw new UxException(x.tag + " asset " + name + " clashes ignoring case");
                    data[key] = new Item(x.data, key);
                    extraSources[key] = (x.source, x.origin);
                    rec.Set(name, x.tag + ": added");
                }
                info.Set("combined_assets", rec);
            }

            /// add_boundary (UNTAMED_FMX_OUTDOOR.md section 8): a freestyle world ships its reset region (level.json fmx_reset, UxFmxBounds:
            /// Untamed's freestyle crowd areas) as its own tdf-typed asset "<slot>-fmxreset" (core/game/map_scale.h rx_ms_track_region_*).
            /// Recorded as assembly.boundary.
            void AddBoundary(UxOrdered<(string name, string type), Item> data)
            {
                if (!UxCommon.IsFmxWorld(lv)) return;
                UxFmxBounds.Region r;
                if (UxCommon.IsFrWorld(lv))
                {   // a free ride world: no crowd region; the perimeter grid alone puts a rider back FR_EDGE_FT before the Untamed world's edge
                    // (16 ft cells over 8,192 ft centred on the Untamed origin; off the grid counts as reset)
                    const double CELL = 16.0, FR_EDGE_FT = 40.0; const int GN = 512;
                    var (sx, sz) = UxCommon.SrcShift(lv); double worldHalf = UxCommon.FrWorldHalf(lv), lim = worldHalf - FR_EDGE_FT;   // (FrWideWorlds: 3,456 ft)
                    var g = new UxFmxBounds.Grid { n = GN, cell = CELL, x0 = sx - GN * CELL / 2, z0 = sz - GN * CELL / 2, reset = new bool[GN * GN] };
                    for (int j = 0; j < GN; j++)
                        for (int i = 0; i < GN; i++)
                        {
                            double ux = (i + 0.5) * CELL - GN * CELL / 2, uz = (j + 0.5) * CELL - GN * CELL / 2;      // the cell centre, Untamed x / z
                            g.reset[j * GN + i] = Math.Abs(ux) > lim || Math.Abs(uz) > lim;
                        }
                    // the asset form needs a triangle: one past the world's edge (inside the grid's reset band)
                    double tx = sx + worldHalf + 100, tz = sz;
                    r = UxFmxBounds.Of(UxCommon.LevelKey(lv), "none (free ride: the world edge)", new List<double[]> { new[] { tx, tz, tx + 50, tz, tx, tz + 50 } }, 0, 0);
                    r.grid = g;
                    r.rec.Set("source", "free ride world: reset " + FR_EDGE_FT + " ft before the Untamed world's edge (+-" + worldHalf + " ft), a " + GN + " x " + GN + " grid of " + CELL + " ft cells");
                }
                else
                {
                var ld = ctx.work.ReadJsonObj("level.json");
                r = UxFmxBounds.FromRecord(ld.Get("fmx_reset") as JObj) ?? throw new UxException("level.json has no fmx_reset (rerun the level stage)");
                }
                byte[] asset = UxFmxBounds.Asset(r);
                var key = (slot + "-fmxreset", "tdf");
                if (TA.Clash(key.Item1, key.Item2) != null) throw new UxException("the base already holds a tdf " + key.Item1);
                foreach (var k in data.Keys) if (k.type == "tdf" && UxCommon.PyLower(k.name) == UxCommon.PyLower(key.Item1)) throw new UxException("tdf " + key.Item1 + " added twice");
                data[key] = new Item(asset, key);
                extraSources[key] = ("ux_fmx_bounds", "UxFmxBounds: Untamed's freestyle reset region (" + (r.rec.Get("crowd_map") as string) + ") for the core");
                info.Set("boundary", new JObj().Set("asset", key.Item1).Set("type", "tdf").Set("triangles", (long)r.count).Set("bytes", (long)asset.Length)
                    .Set("md5", UxBin.Md5(asset)).Set("crowd_map", r.rec.Get("crowd_map")));
                if (UxCommon.IsFrMeshGround(lv))
                {   // an all-mesh world's marker for the core (core/game/map_scale.h MESH GROUND): tdf-typed "<slot>-meshground" = a size word,
                    // "RXMG", version 1, flags 1. With it a wheel on the mesh ground reads the zone maps (grip, drag) and keeps its dirt effects.
                    // Flags bit 1 (RESEAT, issue #60) only on the opt-in worlds of UxCommon.FrMeshGroundReseatWorlds: flags 3 (the roam line's
                    // raised runs on the floor under the roof); every other world keeps flags 1, byte for byte
                    bool reseat = UxCommon.IsFrMeshGroundReseat(lv);
                    var mw = new UxWriter(16); mw.U32(12).U32(0x474d5852u).U32(1).U32(reseat ? 3u : 1u);
                    byte[] marker = mw.ToArray();
                    var mkey = (slot + "-meshground", "tdf");
                    if (TA.Clash(mkey.Item1, mkey.Item2) != null) throw new UxException("the base already holds a tdf " + mkey.Item1);
                    data[mkey] = new Item(marker, mkey);
                    extraSources[mkey] = ("ux_build_track", "the all-mesh world's marker for the core (MESH GROUND" + (reseat ? ", RESEAT)" : ")"));
                    var mrec = new JObj().Set("asset", mkey.Item1).Set("type", "tdf").Set("bytes", (long)marker.Length).Set("md5", UxBin.Md5(marker));
                    if (reseat) mrec.Set("reseat", "flags 3: bit 1, the roam line's raised runs on the floor under the roof (core mg_reseat_runs)");
                    info.Set("mesh_ground_marker", mrec);
                }
            }

            /// add_race_watch (fix-lakewood): an event course's marker for the core's RACE STUCK WATCH (UxEvent.RaceWatchAsset, tdf-typed
            /// "<slot>-racewatch"). Event courses only (UxEvent.Enabled): every other track's package is unchanged.
            void AddRaceWatch(UxOrdered<(string name, string type), Item> data)
            {
                if (!UxEvent.Enabled(lv)) return;
                var (rwWindow, rwMin) = UxEvent.RaceWatch(lv);      // (the constants; an authored oval its own, UxAuthored)
                byte[] marker = UxEvent.RaceWatchAsset(rwWindow, rwMin);
                // (pinelakes-lake-road) an authored run with a strict boundary: version 2 carries its off-track corridor (only such rows)
                var (cdx, cdz) = UxCommon.SrcShift(lv);
                var corr = UxAuthored.Is(lv) ? UxAuthored.OfftrackCorridor(ctx.disc, cdx, cdz, cancel) : null;
                if (corr != null) marker = UxEvent.RaceWatchAsset(rwWindow, rwMin, (float)corr.Value.delayS, corr.Value.pts);
                var key = (slot + "-racewatch", "tdf");
                if (TA.Clash(key.Item1, key.Item2) != null) throw new UxException("the base already holds a tdf " + key.Item1);
                foreach (var k in data.Keys) if (k.type == "tdf" && UxCommon.PyLower(k.name) == UxCommon.PyLower(key.Item1)) throw new UxException("tdf " + key.Item1 + " added twice");
                data[key] = new Item(marker, key);
                extraSources[key] = ("ux_event", "the event course's marker for the core (RACE STUCK WATCH)");
                info.Set("race_watch_marker", new JObj().Set("asset", key.Item1).Set("type", "tdf").Set("bytes", (long)marker.Length).Set("md5", UxBin.Md5(marker))
                    .Set("window_s", (double)rwWindow).Set("min_ft", (double)rwMin));
                if (corr != null) info.Set("race_watch_offtrack", new JObj().Set("delay_s", corr.Value.delayS).Set("points", (long)corr.Value.pts.Count));
            }

            byte[] guardTdf;
            /// guard_tdf: the tdf whose corridor guards the trees (--forest) and pins the heightfield (--hf-under-parts client): the race tdf; on a
            /// freestyle world (no race line) the Untamed -fmx.tdf07 freestyle lines in the crop frame (the Reflex tdf form, gate off; never
            /// shipped; recorded as assembly.guard_tdf on first use). Null when neither exists.
            byte[] GuardTdf()
            {
                if (tdfBytes != null) return tdfBytes;
                if (!UxCommon.IsFmxWorld(lv)) return null;
                if (guardTdf == null)
                {
                    guardTdf = UxTdf07.Convert(UxNational.ShiftTdf(ctx.disc.ReadTdf(cancel), lv), out _, true, true, "off");
                    info.Set("guard_tdf", new JObj().Set("source", lv.tdf).Set("md5", UxBin.Md5(guardTdf)).Set("bytes", (long)guardTdf.Length)
                        .Set("use", "forest corridor / --hf-under-parts pin only (not shipped)"));
                }
                return guardTdf;
            }

            // ------------------------------------------------------------------ freestyle ramps (FREESTYLE.md)
            /// freestyle_ramps: UxFreestyle.Ramps: every collision-only ramp face the terrain stage left out of the HF goes into the collision of
            /// the ramp it lies on (a new kind-22 UXR_ asset, stock FMX ramp-top values); the assets go to <L>Base.
            List<KeyValuePair<string, UxElem>> FreestyleRamps(List<KeyValuePair<string, UxElem>> items)
            {
                var src = NewSources();
                if (src.problems.Count > 0) throw new UxException("stage outputs (freestyle ramps): " + UxJson.Dumps(src.problems, -1));
                var (rec, assets) = UxFreestyle.Ramps(items, ctx, src, UxCommon.YLift(lv), log, cancel);
                Extra(assets, "freestyle");
                freestyle = rec;
                info.Set("freestyle", rec);
                return items;
            }

            // ------------------------------------------------------------------ split gate
            List<KeyValuePair<string, UxElem>> SplitGate()
            {
                var src = NewSources();
                if (src.problems.Count > 0) throw new UxException("stage outputs (split gate): " + UxJson.Dumps(src.problems, -1));
                var r = UxSplitGate.Build(ctx, matOpts, src, TA, UxCommon.YLift(lv), o.groupNumber, paths, log);
                string dgn = @base.roles.dropgate ?? "TO_DropGate";
                var mv = Obj(Obj(race.Get("moves")).Get(dgn));
                if (mv == null) throw new UxException("--split-gate untamed: no " + dgn + " move");
                UxElem tdg = null;
                foreach (var e in Sub("Base").Entities()) if (NameOf(e) == dgn) { tdg = e; break; }
                if (tdg == null) throw new UxException("--split-gate untamed: the base has no " + dgn);
                var P = UxEntities.PropsOf(tdg);
                var props = new JObj(); foreach (var kv in r.dropgate_props.items) props.Set(kv.Key, kv.Value);
                var oldp = new JObj(); foreach (var kv in props.items) oldp.Set(kv.Key, UxEntities.GetValue(P[kv.Key]));
                mv.Set("props", props); mv.Set("old_props", oldp);
                if (UxJson.Get(race, "gate", "dropgate_materials") is JObj dm && UxEntities.Py.Truthy(dm.Get("written")))
                    dm.Set("superseded_by", "--split-gate untamed (the converted Untamed gate MaterialList)");
                splitgateAssets = r.assets;
                splitgate = r.record;
                var o2 = new List<KeyValuePair<string, UxElem>>();
                foreach (var e in r.elems) o2.Add(new KeyValuePair<string, UxElem>("Base", e));
                return o2;
            }

            // ------------------------------------------------------------------ scene
            List<UxElem> AssembleScene(List<KeyValuePair<string, UxElem>> items)
            {
                UxSubScene bs = Sub("Base"), fr = Sub("FreeRide");
                // strip placed template objects
                var removed = new JObj();
                foreach (var c in bs.chunks)
                {
                    var kept = new List<UxElem>();
                    foreach (var e in c.children)
                    {
                        string t = UxPcScene.Ns(e);
                        if (Array.IndexOf(STRIP, t) >= 0 && Array.IndexOf(KEEP_NAMES, NameOf(e)) < 0) removed.Set(t, (removed.Get(t) is long n ? n : 0) + 1);
                        else kept.Add(e);
                    }
                    c.children = kept;
                }
                info.Set("stripped", removed);
                var tents = new List<UxElem>(bs.Entities());
                var byName = new Dictionary<string, List<UxElem>>(StringComparer.Ordinal);
                foreach (var e in tents)
                {
                    string nm = NameOf(e) ?? "\0";
                    if (!byName.TryGetValue(nm, out var l)) byName[nm] = l = new List<UxElem>();
                    l.Add(e);
                }
                List<UxElem> Named(string nm, string type)
                {
                    var r = new List<UxElem>();
                    if (nm != null && byName.TryGetValue(nm, out var l)) foreach (var e in l) if (UxPcScene.Ns(e) == type) r.Add(e);
                    return r;
                }
                // heightfield entity: GridResolution 1 ft
                var hfe = tents.FindAll(e => UxPcScene.Ns(e) == "HFTerrainRSData");
                if (hfe.Count != 1) throw new UxException("template Base holds " + hfe.Count + " HFTerrainRSData");
                var P = UxEntities.PropsOf(hfe[0]);
                var fz = P.Has("FrictionZones") ? UxEntities.GetValue(P["FrictionZones"]) as JObj : null;
                if (fz == null || string.IsNullOrEmpty(fz.Get("asset") as string)) throw new UxException("template HFTerrainRSData has no FrictionZones asset (the core dereferences it unguarded)");
                zonesKey = ((string)fz.Get("asset"), (string)fz.Get("type"));
                var gr = Obj(UxEntities.GetValue(P["GridResolution"]));
                {   // 1 ft: Enum "1", EnumValue 0; a free ride world's 2 ft: Enum "2", EnumValue 1 (the core's spacing is 1 << EnumValue; stock FR_Alpine)
                    int gres = UxCommon.ShipHfRes(lv); long gev = 0; for (int q = gres; q > 1; q >>= 1) gev++;
                    string gen = gres.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (gr.Get("Enum") as string != gen || UxJson.Int(gr.Get("EnumValue")) != gev) UxEntities.SetValue(P["GridResolution"], new JObj().Set("Enum", gen).Set("EnumValue", gev));
                }
                if (UxCommon.IsFrMeshGround(lv))
                {   // an all-mesh world: the client plays a wheel on a collision entity with the level's drive-on MaterialList (id + 8), and
                    // the base fills only material 0, "Rock" (the asphalt drive-on sound): the whole dirt ground would sound like asphalt.
                    // Material FR_MESH_DRIVE_ON_DIRT becomes a copy of the terrain's own dirt zone (ZoneList id 0); the dirt parts carry that id
                    var az = tents.FindAll(e => UxPcScene.Ns(e) == "AudioTerrainZoneManagerRSData");
                    if (az.Count != 1) throw new UxException("template Base holds " + az.Count + " AudioTerrainZoneManagerRSData");
                    var AP = UxEntities.PropsOf(az[0]);
                    UxElem IdOf(UxElem item) { foreach (var c in item.children) if (c.Attr("name") as string == "ZoneID") return c; return null; }
                    UxElem ItemOf(string list, long id)
                    {
                        if (AP.Has(list)) foreach (var c in AP[list].children) { var ip = IdOf(c); if (ip != null && UxEntities.GetValue(ip) is long v && v == id) return c; }
                        throw new UxException("template AudioTerrainZoneManager has no " + list + " item with ZoneID " + id);
                    }
                    UxElem dirtZone = ItemOf("ZoneList", 0), slot = ItemOf("MaterialList", UxCommon.FR_MESH_DRIVE_ON_DIRT);
                    var kids = new List<UxElem>();
                    foreach (var c in dirtZone.children) kids.Add(c.Attr("name") as string == "ZoneID" ? IdOf(slot) : c.DeepCopy());
                    slot.children.Clear(); slot.children.AddRange(kids);
                    string ev = null; foreach (var c in kids) if (c.Attr("name") as string == "DriveOnEventName") ev = (UxEntities.GetValue(c) as JObj)?.Get("Enum") as string;
                    info.Set("mesh_drive_on", new JObj().Set("dirt_material_id", UxCommon.FR_MESH_DRIVE_ON_DIRT).Set("hard_material_id", UxCommon.FR_MESH_DRIVE_ON_HARD)
                        .Set("dirt_drive_on_event", ev).Set("rule", "AudioTerrainZoneManager MaterialList item " + UxCommon.FR_MESH_DRIVE_ON_DIRT + " = a copy of ZoneList item 0 (the terrain's dirt)"));
                }
                // distance fog values
                if (edoc.Get("distance_fog") is JObj fog)
                {
                    var te = Named(fog.Get("template_entity") as string, fog.Get("template_type") as string);
                    if (te.Count != 1) throw new UxException("template has " + te.Count + " " + fog.Get("template_type") + " " + fog.Get("template_entity") + " entities");
                    P = UxEntities.PropsOf(te[0]);
                    var values = Obj(fog.Get("values"));
                    foreach (var kv in values.items)
                    {
                        if (!P.Has(kv.Key)) throw new UxException("template DistanceFog has no prop " + kv.Key);
                        UxEntities.SetValue(P[kv.Key], kv.Value);
                    }
                    info.Set("distance_fog", new JObj().Set("source_id", fog.Get("source_id")).Set("values", values));
                }
                // WP8 moves
                var moved = new List<object>();
                if (race != null) foreach (var kv in Obj(race.Get("moves")).items)
                {
                    string nm = kv.Key; var mv = Obj(kv.Value);
                    var es = Named(nm, mv.Get("type") as string);
                    if (es.Count != 1) throw new UxException("move " + nm + ": " + es.Count + " template " + mv.Get("type") + " entities with that name");
                    var e = es[0];
                    if (mv.Get("old_matrix") is List<object> om && om.Count > 0)
                    {
                        var cur = UxPcScene.GetMatrix(e);
                        for (int i = 0; i < Math.Min(cur.Length, om.Count); i++)
                            if (Math.Abs(cur[i] - UxJson.Num(om[i])) > 1e-4) throw new UxException("move " + nm + ": template matrix differs from the one WP8 planned against");
                    }
                    UxPcScene.SetMatrix(e, MatrixOf(mv.Get("matrix")));
                    if (mv.Get("props") is JObj props)
                        foreach (var pv in props.items)
                        {
                            var Pe = UxEntities.PropsOf(e);
                            if (!Pe.Has(pv.Key)) throw new UxException("move " + nm + ": template entity has no prop " + pv.Key);
                            UxEntities.SetValue(Pe[pv.Key], pv.Value);
                        }
                    moved.Add(nm);
                }
                info.Set("moved", moved);
                AnchorMoves(Named);
                BaseLayoutScene(tents);
                if (UxEvent.Waypoint(lv))
                {   // phase W: a waypoint race has no drop gate (Reflex's own has none): the engine's gate-less start lines the riders up across the
                    // chute from the start line G8 backwards, where the base gate's bar (placed on G8 by the race kit) would stand
                    var gone = new List<object>();
                    foreach (var c in bs.chunks)
                        c.children.RemoveAll(e =>
                        {
                            string t = UxPcScene.Ns(e), nm = NameOf(e);
                            bool x = t == "DropGateRSData" || nm == "TO_StartingGate";
                            if (x) gone.Add(t + " " + nm);
                            return x;
                        });
                    info.Set("waypoint_no_gate", new JObj().Set("removed", gone).Set("rule", "the base's drop gate and its start gate frame left out (gate-less waypoint start)"));
                }
                // converted entities
                var convBase = new List<UxElem>(); var convFr = new List<UxElem>(); var frX = new List<UxElem>();
                foreach (var it in items)
                {
                    if (it.Key == "Base") convBase.Add(it.Value);
                    else if (it.Key == "FreeRide") { if (UxPcScene.Ns(it.Value) == "StartEntityFreeRideRSData") convFr.Add(it.Value); else frX.Add(it.Value); }
                }
                if (convFr.Count != 12) throw new UxException("WP7 gave " + convFr.Count + " FreeRide starts, not 12");
                // free-ride starts: the template's 12 StartEntityFreeRideRSData take the WP7 poses (by Index)
                var tstarts = new Dictionary<long, UxElem>();
                foreach (var e in fr.Entities()) if (UxPcScene.Ns(e) == "StartEntityFreeRideRSData") tstarts[UxJson.Int(UxEntities.GetValue(UxEntities.PropsOf(e)["Index"]))] = e;
                for (long i = 1; i <= 12; i++) if (tstarts.Count != 12 || !tstarts.ContainsKey(i)) throw new UxException("template FreeRide starts do not have Index 1..12");
                var starts = new List<(long idx, List<object> row)>();
                foreach (var e in convFr)
                {
                    var Pe = UxEntities.PropsOf(e);
                    long idx = UxJson.Int(UxEntities.GetValue(Pe["Index"])); var m = MatrixOf(UxEntities.GetValue(Pe["Matrix"]));
                    UxPcScene.SetMatrix(tstarts[idx], m);
                    starts.Add((idx, new List<object> { idx, UxNp.PyRound(m[12], 3), UxNp.PyRound(m[13], 3), UxNp.PyRound(m[14], 3) }));
                }
                UxNp.StableSort(starts, (a, b2) => a.idx.CompareTo(b2.idx));
                var rows = new List<object>(); foreach (var s in starts) rows.Add(s.row);
                info.Set("freeride_starts", new JObj().Set("source", "WP7 poses on the template entities").Set("layout", UxJson.Get(edoc, "freeride", "chosen")).Set("starts", rows));
                // dropped-material filter (--alpha drop, --crowd-off materials, --safe)
                sources = NewSources();
                if (sources.problems.Count > 0) throw new UxException("stage outputs: " + UxJson.Dumps(sources.problems, -1));
                ICollection<string> dropped = sources.dropped_materials;
                // DESIGN 24.18 / 24.54: --material-map UNTAMED=BASE (argv order), then --glass-map's rows, before the far tint and the filter
                // (matMapped: what they re-pointed, UNTAMED -> BASE, for the entities made after this from Untamed's own material lists)
                var matMapped = new Dictionary<string, string>(StringComparer.Ordinal);
                if (o.materialMap.Length > 0 || o.glassMap != null)
                {
                    var mm = MaterialMap(TA, ctx.stock, o.materialMap, o.glassMap, convBase, frX, dropped, log);
                    if (mm.glass != null) info.Set("glass_map", mm.glass);
                    if (mm.record != null)
                    {
                        Extra(mm.assets, "material-map"); info.Set("material_map", mm.record); dropped = mm.dropped;
                        foreach (var kv in mm.record.items) matMapped[kv.Key] = (string)((JObj)kv.Value).Get("base");
                    }
                }
                cancel.ThrowIfCancellationRequested();
                JObj farDetailRec = null, farRoadRec = null;
                if (o.farTint == "auto")
                {   // DESIGN 24.23: the far-scenery land materials re-pointed to UXE_<short>_FarGround
                    var ftBackdrop = combined.Get("backdrop") as JObj;
                    if (UxCommon.IsFrWorld(lv))
                    {   // a free ride world has no backdrop record: the far land takes the mean of the build's TopDown (else the 0.175 fallback: near black hills)
                        byte[] ftd = DirtLookMaps().topdown; double f0 = 0, f1 = 0, f2 = 0; int fn = ftd.Length / 3;
                        for (int i = 0; i < fn; i++) { f0 += ftd[3 * i]; f1 += ftd[3 * i + 1]; f2 += ftd[3 * i + 2]; }
                        ftBackdrop = new JObj().Set("colour", new JObj().Set("topdown_ring_mean", new List<object> { f0 / fn / 255.0, f1 / fn / 255.0, f2 / fn / 255.0 }));
                    }
                    byte[] fadeLight = null; UxPartLook.LightFrame fadeFrame = null;
                    if (o.farDetailFade)
                    {   // --far-detail-fade (issue #67): the part look's world light (UxBackdrop.WorldLight, before its steep smoothing) for the far land's fade
                        if (!UxCommon.IsFrWorld(lv)) throw new UxException("--far-detail-fade: a free ride world only (the part look's world light)");
                        var fwl = UxBackdrop.WorldLight(ctx, DirtLookMaps().topdown, UxDirtLook.G);
                        fadeLight = fwl.rgb; fadeFrame = fwl.frame;
                    }
                    var (ftRec, ftAssets) = FarTint(ctx.work, ctx.stock, lv, convBase, ftBackdrop, dirs["materials"], dirs["textures"], o.farTintBlend, log, o.farDetail, ctx.disc,
                        n => sources.Read((n, "surface")), cancel, o.farRoad, o.farDetailPlanar, fadeLight, fadeFrame, n => sources.Read((n, "model")), o.farMask);
                    farDetailRec = ftRec.Get("far_detail") as JObj; farRoadRec = ftRec.Get("far_road") as JObj;
                    // --far-detail / --far-road: their materials are Template_Diffuse_AO, whose shader the base may lack (as the part look adds it)
                    if ((farDetailRec != null || farRoadRec != null) && !TA.Has("Template_Diffuse_AO", "shader"))
                        ftAssets.Set("Template_Diffuse_AO", "shader", ctx.stock.LibShaderBytes("Template_Diffuse_AO"), "ux_materials lib", "stock Template_Diffuse_AO shader");
                    Extra(ftAssets, "far-tint");
                    info.Set("far_tint", ftRec);
                }
                object frep = null;
                if (dropped != null && dropped.Count > 0)
                {
                    string fb = TA.Has("Editor_Default", "material") ? "Editor_Default" : null;
                    var pairs = new List<KeyValuePair<string, UxElem>>();
                    foreach (var e in convBase) pairs.Add(new KeyValuePair<string, UxElem>("Base", e));
                    foreach (var e in frX) pairs.Add(new KeyValuePair<string, UxElem>("FreeRide", e));
                    var f = UxBuildAssets.FilterDropped(pairs, dropped, ReadPart, log, fb);
                    variantAssets = f.new_assets; frep = f.report;
                    convBase = new List<UxElem>(); frX = new List<UxElem>();
                    foreach (var kv in f.items) if (kv.Key == "Base") convBase.Add(kv.Value); else if (kv.Key == "FreeRide") frX.Add(kv.Value);
                    foreach (var e in convBase) foreach (var r in UxBuildAssets.EntityRefs(e)) if (r.type == "material" && dropped.Contains(r.name)) throw new UxException("dropped materials still referenced: " + r.name);
                    foreach (var e in frX) foreach (var r in UxBuildAssets.EntityRefs(e)) if (r.type == "material" && dropped.Contains(r.name)) throw new UxException("dropped materials still referenced: " + r.name);
                }
                info.Set("dropped_material_filter", frep);
                finalDropped = new HashSet<string>(dropped ?? (ICollection<string>)new string[0], StringComparer.Ordinal);      // (--hf-under-parts)
                if (farDetailRec != null)
                {   // --far-detail: the far land's groups take the colour map on UV1 and the tiled detail on UV0 (after the filter: its variants are final)
                    var fdv = FarDetailUv(convBase, farDetailRec, n => variantAssets.TryGet((n, "surface"), out var vb) ? vb : sources.Read((n, "surface")), o.farDetailCentre,
                        n => variantAssets.TryGet((n, "model"), out var vm) ? vm : sources.Read((n, "model")));
                    foreach (var kv in fdv) variantAssets[kv.Key] = kv.Value;
                    log?.Invoke("far detail: " + UxJson.Dumps(farDetailRec.Get("groups"), -1) + " groups, " + UxJson.Dumps(farDetailRec.Get("tris"), -1) + " triangles on " + fdv.Count + " far-scenery surfaces");
                }
                if (farRoadRec != null)
                {   // --far-road: the road strips' UV0.v x vscale (after the far detail's UVs: both rewrite the far surfaces)
                    var frv = FarRoadUv(convBase, farRoadRec, n => variantAssets.TryGet((n, "surface"), out var vb) ? vb : sources.Read((n, "surface")));
                    foreach (var kv in frv) variantAssets[kv.Key] = kv.Value;
                    log?.Invoke("far road: " + UxJson.Dumps(farRoadRec.Get("groups"), -1) + " groups on " + frv.Count + " far-scenery surfaces");
                }
                if (o.uvScale.Length > 0)
                {   // --uv-scale (issue #64): the named materials' groups take UV0 x (su, sv) (after the filter and the far land's UVs)
                    var (uvRec, uvv) = MaterialUvScale(convBase, frX, o.uvScale, n => variantAssets.TryGet((n, "surface"), out var vb) ? vb : sources.Read((n, "surface")));
                    foreach (var kv in uvv) variantAssets[kv.Key] = kv.Value;
                    info.Set("uv_scale", uvRec);
                    log?.Invoke("uv scale: " + UxJson.Dumps(uvRec.Get("groups"), -1) + " groups on " + uvv.Count + " surfaces");
                }
                if (o.partLook != "source")
                {   // DESIGN 24.62: the terrain mesh parts drawn like the heightfield around them (after the dropped filter)
                    if (o.dirtLook != "stock" && o.dirtLook != "nat") throw new UxException("--part-look hf needs --dirt-look nat (the TopDown and the base detail layer)");
                    Progress(0.77f, "part look");
                    var dl = DirtLookMaps();
                    var mrec = (JObj)dl.rec.Get("material");
                    string baseTex = (string)((List<object>)mrec.Get("detail_textures"))[0];
                    double tile = UxJson.Num(((List<object>)UxJson.Get(mrec, "params", "usr_detail_tile"))[0]);
                    byte[] light = dl.topdown; UxPartLook.LightFrame lframe = null;
                    if (UxCommon.IsFrWorld(lv))
                    {   // a free ride world: the parts are the whole ground past the square, so their light map covers the Untamed world
                        var wl = UxBackdrop.WorldLight(ctx, dl.topdown, UxDirtLook.G);
                        light = wl.rgb; lframe = wl.frame; info.Set("world_light", wl.rec);
                        {   // the ground program's large detail layers baked into the light map (UxPartLook.GroundMacro)
                            var gtj = ctx.work.ReadJsonObj(dirs["terrain"] + "/terrain.json"); string grq = dirs["terrain"] + "/material_requests.json";
                            var gmr = UxPartLook.GroundMacro(ctx.disc, gtj, ctx.work.Exists(grq) ? ctx.work.ReadJsonObj(grq).Get("requests") as JObj : null, light, UxDirtLook.G, lframe, cancel);
                            if (gmr != null) wl.rec.Set("ground_macro", gmr);
                        }
                        {   // the light under steep part faces, smoothed (UxBackdrop.SmoothSteep)
                            var steep = new List<double>(); var tjs = ctx.work.ReadJsonObj(dirs["terrain"] + "/terrain.json");
                            foreach (object po in (List<object>)tjs.Get("parts"))
                            {
                                var p = (JObj)po; var og = (List<object>)p.Get("origin"); double ox = UxJson.Num(og[0]), oy = UxJson.Num(og[1]), oz = UxJson.Num(og[2]);
                                foreach (var g in UxRmesh.ReadSurface(sources.Read(((string)p.Get("name"), "surface")), out _))
                                    foreach (int vi in UxRmesh.StripToTris(g.strip))
                                    {
                                        int q = vi * UxRmesh.STRIDE;
                                        steep.Add(UxNp.HalfToFloat(UxBin.U16LE(g.verts, q)) + ox); steep.Add(UxNp.HalfToFloat(UxBin.U16LE(g.verts, q + 2)) + oy); steep.Add(UxNp.HalfToFloat(UxBin.U16LE(g.verts, q + 4)) + oz);
                                    }
                            }
                            long npx = UxBackdrop.SmoothSteep(light, UxDirtLook.G, lframe, steep);
                            wl.rec.Set("steep_smoothed_px", npx).Set("steep_ny", UxBackdrop.STEEP_NY).Set("steep_blur_px", (long)UxBackdrop.STEEP_BLUR_PX);
                        }
                        string dbg = Environment.GetEnvironmentVariable("UX_FR_DEBUG_DIR");
                        if (!string.IsNullOrEmpty(dbg)) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dbg, "world_light_" + UxDirtLook.G + ".rgb"), light);
                    }
                    var pr = UxPartLook.Apply(ctx.disc, ctx.work, dirs["terrain"], sources, TA, ctx.stock, o.partLook, convBase, light, TA.Logical(ts.Get(baseTex, "texture")),
                        tile, UxCommon.HfSize(lv), log, cancel, dl.ground, o.threads, lframe, o.partOwn);
                    foreach (var kv in pr.variants)
                    {
                        if (variantAssets.Has(kv.Key)) throw new UxException("--part-look: " + K(kv.Key) + " is already a variant");
                        variantAssets[kv.Key] = kv.Value.data;
                    }
                    Extra(pr.extra, "part-look");
                    info.Set("part_look", pr.record);
                    string dbgParts = UxCommon.IsFrWorld(lv) ? Environment.GetEnvironmentVariable("UX_FR_DEBUG_DIR") : null;
                    if (!string.IsNullOrEmpty(dbgParts))
                    {   // debug: every drawn part triangle as 3 x 14 float32 (world x y z, normal, uv0, uv1, colour bytes 0..2, material index)
                        var tjd = ctx.work.ReadJsonObj(dirs["terrain"] + "/terrain.json"); var names = new List<string>();
                        using (var fs = System.IO.File.Create(System.IO.Path.Combine(dbgParts, "parts_tris.f32")))
                        using (var bw = new System.IO.BinaryWriter(fs))
                            foreach (object po in (List<object>)tjd.Get("parts"))
                            {
                                var p = (JObj)po; string pn = (string)p.Get("name");
                                byte[] sb = variantAssets.TryGet((pn, "surface"), out var vs) ? vs : sources.Read((pn, "surface"));
                                byte[] mb = variantAssets.TryGet((pn, "model"), out var vm) ? vm : sources.Read((pn, "model"));
                                var gs = UxRmesh.ReadSurface(sb, out _); var mm = UxRmesh.ReadModel(mb);
                                var og = (List<object>)p.Get("origin"); double ox = UxJson.Num(og[0]), oy = UxJson.Num(og[1]), oz = UxJson.Num(og[2]);
                                for (int gi = 0; gi < gs.Count; gi++)
                                {
                                    int mi = names.IndexOf(mm.materials[gi]); if (mi < 0) { mi = names.Count; names.Add(mm.materials[gi]); }
                                    var g = gs[gi];
                                    foreach (int vi in UxRmesh.StripToTris(g.strip))
                                    {
                                        int q = vi * UxRmesh.STRIDE;
                                        bw.Write((float)(UxNp.HalfToFloat(UxBin.U16LE(g.verts, q)) + ox)); bw.Write((float)(UxNp.HalfToFloat(UxBin.U16LE(g.verts, q + 2)) + oy)); bw.Write((float)(UxNp.HalfToFloat(UxBin.U16LE(g.verts, q + 4)) + oz));
                                        bw.Write(UxBin.F32LE(g.verts, q + 8)); bw.Write(UxBin.F32LE(g.verts, q + 12)); bw.Write(UxBin.F32LE(g.verts, q + 16));
                                        for (int k = 0; k < 4; k++) bw.Write((float)UxNp.HalfToFloat(UxBin.U16LE(g.verts, q + 20 + 2 * k)));
                                        bw.Write((float)g.verts[q + 28]); bw.Write((float)g.verts[q + 29]); bw.Write((float)g.verts[q + 30]); bw.Write((float)mi);
                                    }
                                }
                            }
                        System.IO.File.WriteAllLines(System.IO.Path.Combine(dbgParts, "parts_mats.txt"), names);
                    }
                }
                if (fmx && freestyle != null)       // FREESTYLE.md: carrier bounds after the filter (and after the part look, as the reference)
                {
                    byte[] ReadModel(string n) => variantAssets.TryGet((n, "model"), out var vb) ? vb : sources.Read((n, "model"));
                    byte[] ReadSurface(string n) => variantAssets.TryGet((n, "surface"), out var vb) ? vb : sources.Read((n, "surface"));
                    byte[] ReadCollis(string n) => extraAssets[(n, "collis")].data;
                    Extra(UxFreestyle.WidenCarriers(convBase, freestyle, ReadModel, ReadSurface, ReadCollis, log), "freestyle");
                }
                List<object> frSplines = null;
                if (UxFrLife.Enabled(lv))
                {   // plan-option3 part C (UxFrLife): Untamed's StartActivity triggers, the goals of the roaming riders
                    frX.AddRange(UxFrLife.AreaTriggers(ctx.disc, sh.Prototypes, lv, UxCommon.YLift(lv), out var areaRec, cancel));
                    info.Set("fr_life_areas", areaRec);
                    // part D: the kept Untamed spline entities (vehicles, aircraft) become AnimEntitySplineAnimLoop entities on their own splines
                    Func<double, double, double> parkGround = null;
                    if (UxFrLife.ParkOnGround(lv))
                    {   // worlds-a: the parked stop-logic vehicles stand on the ground grid (terrain/hf.npy, clamped bilinear as ReseatOnGround)
                        double[] ph = UxEntities.ReadNpy(ctx.work.ReadBytes(dirs["terrain"] + "/hf.npy"), out int[] psh);
                        UxBin.Require(psh.Length == 2 && psh[0] == psh[1], "hf.npy is not a square 2-D array");
                        int pn = psh[0]; double pres = UxCommon.HfRes(lv), pfill = double.MaxValue;
                        foreach (double v in ph) if (v < pfill) pfill = v;      // the grid's fill value (no ground): NaN there, the spline height is kept
                        parkGround = (x, z) =>
                        {
                            double c = x / pres + pn / 2.0 - 0.5, rr = pn / 2.0 - 0.5 - z / pres;
                            int c0 = (int)UxNp.Clip(Math.Floor(c), 0, pn - 2), r0 = (int)UxNp.Clip(Math.Floor(rr), 0, pn - 2);
                            double fc = UxNp.Clip(c - c0, 0, 1), fr = UxNp.Clip(rr - r0, 0, 1);
                            double a = ph[r0 * pn + c0], b = ph[r0 * pn + c0 + 1], cc = ph[(r0 + 1) * pn + c0], dd = ph[(r0 + 1) * pn + c0 + 1];
                            if (Math.Min(Math.Min(a, b), Math.Min(cc, dd)) <= pfill + 0.01) return double.NaN;
                            return (a * (1 - fc) + b * fc) * (1 - fr) + (cc * (1 - fc) + dd * fc) * fr;
                        };
                    }
                    // issue #58 finding 3 (UxFrRoad): the kept far models' surface, for the roads that run out of the world onto them
                    UxFrRoad.FarSurface farRoad = null;
                    if (parkGround != null && o.keepFarScenery.Length > 0)
                    {
                        farRoad = new UxFrRoad.FarSurface();
                        var (frsx, frsz) = UxCommon.SrcShift(lv);
                        foreach (object feo in UxJson.Arr(ctx.work.ReadJsonObj("level.json").Get("entities")))
                        {
                            var fe = (JObj)feo; var fm = fe.Get("model") as JObj;
                            if ((fe.Get("cls") as string) != "keep" || !(fm?.Get("name") is string fmn) || Array.IndexOf(o.keepFarScenery, fmn) < 0) continue;
                            if (!(fm.Get("nodes") is long fnodes) || fnodes != 1 || !(fe.Get("matrix") is List<object> fml) || fml.Count != 16) continue;
                            string fsn = ((fe.Get("props") as JObj)?.Get("SurfaceAsset") as JObj)?.Get("asset") as string ?? fmn;
                            if (!ctx.disc.HasExtract(fsn, "surface")) continue;
                            var fm16 = new double[16]; for (int fi = 0; fi < 16; fi++) fm16[fi] = UxJson.Num(fml[fi]);
                            try { farRoad.Add(fmn, ctx.disc.ReadExtract(fsn, "surface", cancel), UxEntities.Lifted(fm16, new[] { frsx, 0.0, frsz }, UxCommon.YLift(lv))); }
                            catch (UxException fex) { farRoad.models.Add(new JObj().Set("model", fmn).Set("not_read", fex.Message)); }
                        }
                        info.Set("fr_far_road_surface", new JObj().Set("triangles", (long)farRoad.Triangles).Set("models", farRoad.models));
                    }
                    var lifeAnims = UxFrLife.SplineEntities(ctx.disc, lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), edoc, new List<List<UxElem>> { convBase, frX },
                        n => TA.Has(n, "anim"), out var splineRec, cancel, parkGround, farRoad);
                    foreach (var a in lifeAnims) extraAssets[(a.name, "anim")] = new UxAsset(a.data, "ux_fr_life", a.origin, "fr_life");
                    info.Set("fr_life_splines", splineRec);
                    frSplines = splineRec;
                    if (UxFrLife.MovingCollision(lv))
                    {   // inv-train: the moving entities' own collision (Lakewood's train), moved with them by the core
                        var movCol = UxFrLife.MovingCollisions(ctx.disc, lv, ctx.work.ReadJsonObj("level.json"), new List<List<UxElem>> { convBase, frX }, splineRec,
                            n => TA.Has(n, "collis") || sources.assets.Has((n, "collis")) || extraAssets.Has((n, "collis")), out var movRec, cancel);
                        foreach (var c in movCol) extraAssets[(c.name, "collis")] = new UxAsset(c.data, "ux_fr_life", c.origin, "fr_life");
                        info.Set("fr_moving_collision", movRec);
                    }
                }
                if (UxFrAnim.Enabled(lv))
                {   // plan-option3 part G (UxFrAnim): the animated entities' models (nodes and skin kept) and anims; the props, flag people and
                    // camera men placed (the animals' entities are the behaviour work's, after this, reading UxFrAnim.Shipped)
                    var animAssets = UxFrAnim.Build(ctx.disc, lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), sh.Prototypes, convBase, frX,
                        (n, t) => TA.Clash(n, t) != null || sources.assets.Has((n, t)) || extraAssets.Has((n, t)), out var animRec, cancel);
                    foreach (var a in animAssets) extraAssets[(a.name, a.type)] = new UxAsset(a.data, "ux_fr_anim", a.origin, "fr_anim");
                    info.Set("fr_anim", animRec);
                    // issue #58 finding 2 (UxFrRoad): the moving cars drawn from their node-kept copies, so the core can turn their wheels
                    if (frSplines != null) UxFrRoad.WheelModels(ctx.disc, lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), sh.Prototypes, new List<List<UxElem>> { convBase, frX }, frSplines, UxFrAnim.Shipped, cancel, matMapped);
                    // issue #61 finding 8 (UxFrRoad): the moving spline-loop entities whose node animation moves (boats, propellers) on their node-kept copies, playing it
                    if (frSplines != null) UxFrRoad.LoopModels(lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), sh.Prototypes, new List<List<UxElem>> { convBase, frX }, frSplines, UxFrAnim.Shipped, cancel, matMapped);
                    // (after LoopModels: a loop it put on its copy has no "node_anim_not_played" left, so SplineNodeAnims passes it by)
                    // issue #67 finding 12 (UxFrAnim.NodeAnimWorlds): the spline loops that play a node animation (Clearwater's helicopter rotors)
                    // drawn from their node-kept copies
                    if (frSplines != null && UxFrAnim.NodeAnims(lv))
                        UxFrAnim.SplineNodeAnims(ctx.disc, lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), sh.Prototypes, new List<List<UxElem>> { convBase, frX }, frSplines, UxFrAnim.Shipped, cancel, matMapped);
                }
                if (UxFrBehave.Enabled(lv))
                {   // plan-option3 part H (UxFrBehave): the animals and birds as the Reflex classes that move them, on the models and anims UxFrAnim shipped
                    UxFrBehave.Build(lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), sh.Prototypes, convBase, frX, UxFrAnim.Shipped, out var behaveRec, cancel);
                    info.Set("fr_behave", behaveRec);
                }
                if (UxFrSound.Enabled(lv))
                {   // plan-option3 part E (UxFrSound): Untamed's ambient emitters and the moving entities' sounds, a file beside the track (Write)
                    frSoundFile = UxFrSound.Build(ctx.disc, lv, UxCommon.YLift(lv), ctx.work.ReadJsonObj("level.json"), frSplines, out JObj soundRec, cancel);
                    info.Set("fr_sound", soundRec);
                }
                // template y offset
                YOffset(bs, fr);
                frExtra = frX;
                // id uniqueness
                var ids = new HashSet<long>();
                foreach (var s in subs) foreach (var e in s.Entities()) if (!ids.Add(EntityId(e))) throw new UxException("duplicate entity ids: " + I(EntityId(e)));
                foreach (var e in convBase) if (!ids.Add(EntityId(e))) throw new UxException("duplicate entity ids: " + I(EntityId(e)));
                foreach (var e in frX) if (!ids.Add(EntityId(e))) throw new UxException("duplicate entity ids: " + I(EntityId(e)));
                return convBase;
            }

            static double[] MatrixOf(object v)
            {
                if (v is double[] d) return d;
                var l = (System.Collections.IList)v; var r = new double[l.Count];
                for (int i = 0; i < r.Length; i++) r[i] = UxJson.Num(l[i]);
                return r;
            }
            (byte[] model, byte[] surface) ReadPart(string name)
            {
                if (variantAssets.Has((name, "model"))) throw new UxException("nested variant " + name);
                return (sources.Read((name, "model")), sources.Read((name, "surface")));
            }

            static readonly Regex s_anchorMove = new Regex(@"^\s*([A-Za-z0-9_]+)\s*=\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*$", RegexOptions.CultureInvariant);
            /// anchor_moves: --anchor-move NAME=dx,dy,dz translates the named base AnchorEntityRSData after the race kit moves.
            void AnchorMoves(Func<string, string, List<UxElem>> named)
            {
                var rec = new List<object>();
                foreach (string sp in o.anchorMoves ?? new string[0])
                {
                    var m = s_anchorMove.Match(sp);
                    if (!m.Success) throw new UxException("--anchor-move '" + sp + "': want NAME=dx,dy,dz");
                    string nm = m.Groups[1].Value;
                    double[] d = { UxJson.ParseDouble(m.Groups[2].Value), UxJson.ParseDouble(m.Groups[3].Value), UxJson.ParseDouble(m.Groups[4].Value) };
                    var es = named(nm, "AnchorEntityRSData");
                    if (es.Count != 1) throw new UxException("--anchor-move " + nm + ": " + es.Count + " AnchorEntityRSData of that name in Base");
                    var mm = UxPcScene.GetMatrix(es[0]);
                    double[] old = { mm[12], mm[13], mm[14] };
                    mm[12] += d[0]; mm[13] += d[1]; mm[14] += d[2];
                    UxPcScene.SetMatrix(es[0], mm);
                    rec.Add(new JObj().Set("name", nm).Set("offset", Nums(d)).Set("old", new List<object> { UxNp.PyRound(old[0], 4), UxNp.PyRound(old[1], 4), UxNp.PyRound(old[2], 4) })
                        .Set("new", new List<object> { UxNp.PyRound(mm[12], 4), UxNp.PyRound(mm[13], 4), UxNp.PyRound(mm[14], 4) }));
                }
                info.Set("anchor_moves", rec);
            }

            void YOffset(UxSubScene bs, UxSubScene fr)
            {
                hf = UxEntities.ReadNpy(ctx.work.ReadBytes(dirs["terrain"] + "/hf.npy"), out int[] shape);
                UxBin.Require(shape.Length == 2 && shape[0] == shape[1], "hf.npy is not a square 2-D array");
                hfN = shape[0];
                UxElem First(IEnumerable<UxElem> es)
                {
                    UxElem best = null; long bi = long.MaxValue;
                    foreach (var e in es)
                        if (UxPcScene.Ns(e) == "StartEntityFreeRideRSData")
                        {
                            long ix = UxJson.Int(UxEntities.GetValue(UxEntities.PropsOf(e)["Index"]));
                            if (ix < bi) { bi = ix; best = e; }
                        }
                    return best;
                }
                var m = UxPcScene.GetMatrix(First(fr.Entities()));
                double ours = GroundFt(hf, hfN, UxCommon.HfRes(lv), m[12], m[14]);
                int tplGrid = 1;
                foreach (var e in bs.Entities())
                    if (UxPcScene.Ns(e) == "HFTerrainRSData") tplGrid = 1 << (int)UxJson.Int(Obj(UxEntities.GetValue(UxEntities.PropsOf(e)["GridResolution"])).Get("EnumValue"));
                var t = new UxPcTexture(TA.Logical(ts.Get(Role("Custom_DISP"), "texture")));
                var (_, tw, th, _) = t.recs[0];
                var tex = new double[th * tw];
                for (int i = 0; i < tex.Length; i++) tex[i] = (double)UxBin.F32LE(t.entries[0], 4 * i) * UxCommon.HEIGHT_SCALE;
                UxSubScene tfr = null;
                foreach (var s in UxPcScene.Load(ctx.stock.BaseFile("scene", tslot))) if (s.name == tslot + "FreeRide") { tfr = s; break; }
                var tm = UxPcScene.GetMatrix(First(tfr.Entities()));
                double tg = GroundFt(tex, th, tplGrid, tm[12], tm[14]);
                double yoff = ours - tg;
                string how = "auto: start ground " + UxImaging.PyFixed(ours, 2) + " ft - template start ground " + UxImaging.PyFixed(tg, 2) + " ft";
                var movedTypes = new List<object>();
                if (yoff != 0)
                    foreach (var e in bs.Entities())
                        if (Array.IndexOf(TEMPLATE_Y_ENTITIES, UxPcScene.Ns(e)) >= 0)
                        {
                            var mm = UxPcScene.GetMatrix(e); mm[13] += yoff; UxPcScene.SetMatrix(e, mm); movedTypes.Add(UxPcScene.Ns(e));
                        }
                info.Set("template_y_offset", new JObj().Set("offset_ft", UxNp.PyRound(yoff, 4)).Set("how", how).Set("moved", movedTypes));
            }

            /// base_layout_scene: AmbientDirectionalLight._ColorReferenceMap -> the flat Editor_Default_White (--base-layout neutral).
            void BaseLayoutScene(List<UxElem> tents)
            {
                var rec = new JObj().Set("option", o.baseLayout);
                var adl = tents.FindAll(e => UxPcScene.Ns(e) == "AmbientDirectionalLightRSData");
                if (adl.Count != 1) throw new UxException("stock base holds " + adl.Count + " AmbientDirectionalLightRSData");
                var P = UxEntities.PropsOf(adl[0]);
                object old = P.Has("_ColorReferenceMap") ? UxEntities.GetValue(P["_ColorReferenceMap"]) : null;
                rec.Set("colorref_before", old);
                if (o.baseLayout == "neutral" && old != null)
                {
                    if (!TA.Has(COLORREF_NEUTRAL.name, COLORREF_NEUTRAL.type)) throw new UxException("stock base has no " + K(COLORREF_NEUTRAL) + " for the neutral colour reference");
                    UxEntities.SetValue(P["_ColorReferenceMap"], new JObj().Set("asset", COLORREF_NEUTRAL.name).Set("type", COLORREF_NEUTRAL.type));
                    rec.Set("colorref_after", new JObj().Set("asset", COLORREF_NEUTRAL.name).Set("type", COLORREF_NEUTRAL.type));
                }
                info.Set("base_layout", rec);
            }

            // ------------------------------------------------------------------ assets
            (UxOrdered<(string name, string type), Item> data, UxOrdered<(string name, string type), byte[]> replacements) CollectAssets(List<UxElem> conv)
            {
                if (o.hfUnderParts == "erase")
                {   // the eraser bump model's assets and entities join the build before its references are collected
                    DispHeights();
                    if (eraserElems == null) throw new UxException("--hf-under-parts erase made no eraser");
                    var ids = new HashSet<long>();
                    foreach (var s_ in subs) foreach (var e in s_.Entities()) ids.Add(EntityId(e));
                    foreach (var e in conv) ids.Add(EntityId(e));
                    foreach (var e in frExtra) ids.Add(EntityId(e));
                    foreach (var e in eraserElems) if (!ids.Add(EntityId(e))) throw new UxException("--hf-under-parts erase: entity id " + I(EntityId(e)) + " is taken");
                    conv.AddRange(eraserElems);
                }
                if (o.ruts != "off")
                {   // the rut layers' assets and entities (--ruts, UxRuts): drawn before the eraser (SortBias), listed after it
                    var rr = Ruts();
                    var ids = new HashSet<long>();
                    foreach (var s_ in subs) foreach (var e in s_.Entities()) ids.Add(EntityId(e));
                    foreach (var e in conv) ids.Add(EntityId(e));
                    foreach (var e in frExtra) ids.Add(EntityId(e));
                    foreach (var e in rr.elems) if (!ids.Add(EntityId(e))) throw new UxException("--ruts: entity id " + I(EntityId(e)) + " is taken");
                    conv.AddRange(rr.elems);
                }
                var S = sources; var gl = sh.Globals;
                // 1. references of the converted entities
                var refs = new UxOrdered<(string name, string type), int>();
                foreach (var e in conv) foreach (var r in UxBuildAssets.EntityRefs(e)) refs[r] = refs.Get(r) + 1;
                foreach (var e in frExtra) foreach (var r in UxBuildAssets.EntityRefs(e)) refs[r] = refs.Get(r) + 1;
                var want = new UxOrdered<(string name, string type), string>();
                var unresolved = new List<string>(); var fromTemplate = new SortedDictionary<string, long>(StringComparer.Ordinal); var fromGlobal = new JObj();
                var variant = variantAssets;
                var sga = splitgateAssets;
                Screens(S);
                if (GroundOverlay() is UxGroundOverlay.Result go)
                {
                    string mask = Role("Custom_DetailMasks"); var ga = new UxAssetMap();
                    ga.Set(UxGroundOverlay.Result.NameU(mask), "texture", TexR32F(go.u, UxGroundOverlay.N, UxGroundOverlay.N), "ux_groundoverlay", "generated");
                    ga.Set(UxGroundOverlay.Result.NameV(mask), "texture", TexR32F(go.v, UxGroundOverlay.N, UxGroundOverlay.N), "ux_groundoverlay", "generated");
                    ga.Set(UxGroundOverlay.Result.NameW(mask), "texture", TexR32F(go.w, UxGroundOverlay.N, UxGroundOverlay.N), "ux_groundoverlay", "generated");
                    if (go.p == null)
                    {
                        ga.Set(UxGroundOverlay.Result.NameA(mask), "texture", go.texA, "ux_groundoverlay", "generated");
                        ga.Set(UxGroundOverlay.Result.NameB(mask), "texture", go.texB, "ux_groundoverlay", "generated");
                    }
                    else
                    {   // a paint world (UxGroundOverlay.Paint): the parameters and its textures instead of the two multiply textures
                        ga.Set(UxGroundOverlay.Result.NameP(mask), "texture", TexR32F(go.p, 4, 4), "ux_groundoverlay", "generated");
                        if (go.texC != null) ga.Set(UxGroundOverlay.Result.NameC(mask), "texture", go.texC, "ux_groundoverlay", "generated");
                        if (go.texM != null) ga.Set(UxGroundOverlay.Result.NameM(mask), "texture", go.texM, "ux_groundoverlay", "generated");
                        if (go.texL != null) ga.Set(UxGroundOverlay.Result.NameL(mask), "texture", go.texL, "ux_groundoverlay", "generated");
                    }
                    Extra(ga, "ground overlay");
                    go.rec.Set("mask", mask);
                    info.Set("ground_overlay", go.rec);
                }
                var xa = extraAssets;
                void Need((string name, string type) key, string why)
                {
                    if (want.Has(key) || sga != null && sga.Has(key.name, key.type) || xa.Has(key)) return;
                    if (variant.Has(key)) { want[key] = "variant"; return; }
                    if (S.assets.Has(key)) { want[key] = "source"; return; }
                    if (TA.Has(key)) { fromTemplate[key.type] = (fromTemplate.TryGetValue(key.type, out long n) ? n : 0) + 1; return; }
                    if (gl.ContainsKey(key)) { fromGlobal.Set(K(key), (fromGlobal.Get(K(key)) is long n ? n : 0) + 1); return; }
                    if (Array.IndexOf(UxStock.BASE_GAPS, key) >= 0)
                    {   // combined round: a template texture the stock base lacks
                        byte[] bb = ctx.stock.Get(key.name, key.type);
                        if (bb != null)
                        {
                            xa[key] = new UxAsset(bb, paths.StockLib(key.name, key.type), "stock " + UxStock.Record(key.name, key.type).source +
                                " (templates/stock-lib; the DE sketch carried it, SX_FortDodge does not)", "base-gap");
                            return;
                        }
                    }
                    unresolved.Add(K(key) + " (" + why + ")");
                }
                foreach (var key in refs.Keys) Need(key, "entity");
                // 2. materials -> textures and shaders
                foreach (var key in new List<(string name, string type)>(want.Keys))
                {
                    if (key.type != "material") continue;
                    if (screenMats.TryGet(key.name, out var ov))
                    {   // --screens stills: the still material's textures and shader
                        foreach (string t in ov.textures) Need((t, "texture"), "screen material " + key.name);
                        Need((ov.template, "shader"), "screen material " + key.name);
                        continue;
                    }
                    var ent = S.assets[key].entry;
                    foreach (object t in UxJson.Arr(ent.Get("textures"))) Need(((string)t, "texture"), "material " + key.name);
                    Need(((string)ent.Get("template"), "shader"), "material " + key.name);
                }
                if (unresolved.Count > 0) throw new UxException("unresolved asset references: " + unresolved.Count + ", e.g. " + PyList(unresolved.GetRange(0, Math.Min(8, unresolved.Count))));
                // 3. clashes with the template package (case-insensitive): identical bytes -> template wins; else UX_<name>
                var data = new UxOrdered<(string name, string type), Item>();
                var ren = new UxOrdered<(string name, string type), string>();
                var same = new List<object>();
                var order = new List<(string name, string type)>(want.Keys);
                UxNp.StableSort(order, (a, b2) => { int c = UxBuildAssets.TypeOrder(a.type).CompareTo(UxBuildAssets.TypeOrder(b2.type)); return c != 0 ? c : string.CompareOrdinal(a.name, b2.name); });
                foreach (var key in order)
                {
                    byte[] bb = want[key] == "variant" ? variant[key] : S.Read(key);
                    if (key.type == "material" && screenMats.TryGet(key.name, out var sm)) bb = sm.data;
                    var ta = TA.Clash(key.name, key.type);
                    if (ta != null)
                    {
                        if (UxBin.Same(TA.Logical(ta), bb))
                        {
                            same.Add(K(key));
                            if (ta.name != key.name) ren[key] = ta.name;
                            continue;
                        }
                        string nn = "UX_" + key.name;
                        if (TA.Clash(nn, key.type) != null || want.Has((nn, key.type))) throw new UxException("cannot rename " + K(key) + ": " + nn + " exists too");
                        ren[key] = nn;
                        data[(nn, key.type)] = new Item(bb, key);
                        continue;
                    }
                    data[key] = new Item(bb, key);
                }
                // WP13c start-gate patch assets (ux_race)
                var raceKeys = new HashSet<(string, string)>();
                if (raceRes != null) foreach (var (name, type, bytes) in raceRes.assets)
                {
                    if (TA.Clash(name, type) != null || data.Has((name, type))) throw new UxException("start-gate patch asset " + name + "." + type + " clashes with an existing asset");
                    data[(name, type)] = new Item(bytes, (name, type)); raceKeys.Add((name, type));
                }
                // DESIGN 18 additions: CameraFlash (crowd builds) and the lap pacing asset (sx)
                foreach (var k in new List<(string name, string type)>(data.Keys))
                    if (k.type == "material" && screenMats.TryGet(k.name, out var sm)) extraSources[k] = ("ux_screens", "ux_screens: Template_Prelit [" + string.Join(", ", sm.textures) + "]");
                AddSplitgate(data);
                AddExtra(data);
                AddBoundary(data);
                AddRaceWatch(data);     // (fix-lakewood: event courses only)
                if (UxFrLife.Enabled(lv))
                {   // plan-option3 part C (UxFrLife): Untamed's free ride line for the roaming riders, the tdf "<slot>-fr" (the core's track kind 7)
                    byte[] roam = UxFrLife.RoamTdf(ctx.disc, lv, out JObj roamRec, cancel);
                    {   // plan-option3 part I (UxFrLines): the events' own race lines as course sections of the free ride line
                        double[] lhf = UxEntities.ReadNpy(ctx.work.ReadBytes(dirs["terrain"] + "/hf.npy"), out int[] lsh);
                        UxBin.Require(lsh.Length == 2 && lsh[0] == lsh[1], "hf.npy is not a square 2-D array");
                        roam = UxFrLines.AddCourses(ctx.disc, lv, roam, lhf, lsh[0], UxCommon.HfRes(lv), ctx.work.ReadJsonObj("level.json"), out JObj linesRec, cancel,
                            UxFrLines.Fords(lv) ? UxWater.KeptSurfaces(natWater) : null, UxFrLines.Fords(lv) ? forestRes?.written : null);      // (the water and the trees: FordWorlds only, issue #59)
                        info.Set("fr_life_lines", linesRec);
                    }
                    var rkey = (slot + "-fr", "tdf");
                    if (TA.Clash(rkey.Item1, rkey.Item2) != null) throw new UxException("the base already holds a tdf " + rkey.Item1);
                    data[rkey] = new Item(roam, rkey);
                    extraSources[rkey] = ("ux_fr_life", "UxFrLife: Untamed's free ride line " + lv.tdf + " for the roaming riders");
                    info.Set("fr_life_roam", roamRec.Set("asset", rkey.Item1).Set("type", "tdf"));
                }
                AddCameraflash(want, S, data);
                AddLappacing(data);
                // own case-insensitive duplicates
                var lc = new HashSet<(string, string)>();
                foreach (var k in data.Keys) if (!lc.Add((UxCommon.PyLower(k.name), k.type))) throw new UxException("converted assets clash ignoring case: " + K(k));
                // 4. apply renames to references
                var matPatch = new JObj();
                if (ren.Count > 0)
                {
                    var texRen = new Dictionary<string, string>(StringComparer.Ordinal); var entRen = new Dictionary<(string, string), string>();
                    foreach (var kv in ren)
                    {
                        if (kv.Key.type == "shader") throw new UxException("a stock shader differs from the template copy with the same name: " + kv.Key.name);
                        if (kv.Key.type == "texture") texRen[kv.Key.name] = kv.Value; else entRen[kv.Key] = kv.Value;
                    }
                    if (texRen.Count > 0)
                        foreach (var key in new List<(string name, string type)>(data.Keys))
                        {
                            if (key.type != "material") continue;
                            var it = data[key];
                            if (!S.assets.Has(it.src)) continue;                       // combined-round materials (none name a renamed texture)
                            if (screenMats.TryGet(key.name, out var sm))
                            {
                                foreach (string t in sm.textures) if (texRen.ContainsKey(t)) throw new UxException("screen material " + key.name + " names a renamed texture " + t);
                                continue;
                            }
                            var ent = S.assets[it.src].entry;
                            var hit = new Dictionary<string, string>(StringComparer.Ordinal); var hitRec = new JObj();
                            foreach (object t in UxJson.Arr(ent.Get("textures"))) if (texRen.TryGetValue((string)t, out string nn)) { hit[(string)t] = nn; hitRec.Set((string)t, nn); }
                            if (hit.Count > 0) { data[key] = new Item(UxMaterials.RebuildEntry(ctx.stock, ent, hit), it.src); matPatch.Set(key.name, hitRec); }
                        }
                    if (entRen.Count > 0)
                    {
                        foreach (var e in conv) UxBuildAssets.RenameRefs(e, entRen);
                        foreach (var e in frExtra) UxBuildAssets.RenameRefs(e, entRen);
                    }
                }
                renames = ren;
                // 5. terrain replacements (+ tdf)
                var replacements = TerrainReplacements();
                byte[] hm = HfMaterialPatch();
                if (hm != null) replacements[(Role("Custom_HFTRN"), "material")] = hm;
                cancel.ThrowIfCancellationRequested();
                byte[] z = ZonesReplacement();
                if (z != null) replacements[zonesKey] = z;
                if (dirtLookCache != null) { dirtLookCache.mask = null; dirtLookCache.chromlum = null; dirtLookCache.topdown = null; }   // in the textures now (the record stays)
                natGroundMaps = null;
                if (cameraflashReplacement != null) replacements[cameraflashReplacement.Value.key] = cameraflashReplacement.Value.data;
                if (!fmx)
                {
                    string tdfName = tslot + UxCommon.TdfSuffix(tslot);      // -sx on a stadium / arena base, -nat on a national base
                    replacements[(tdfName, "tdf")] = tdfBytes;
                    if (!TA.Has(tdfName, "tdf")) throw new UxException("template has no tdf " + tdfName);
                }
                // ---- the record
                var added = new SortedDictionary<string, long>(StringComparer.Ordinal); long addedBytes = 0;
                var list = new List<object>();
                foreach (var kv in data)
                {
                    added[kv.Key.type] = (added.TryGetValue(kv.Key.type, out long n) ? n : 0) + 1; addedBytes += kv.Value.data.Length;
                    string src, origin;
                    if (extraSources.TryGet(kv.Key, out var xs)) { src = xs.source; origin = xs.origin; }
                    else if (S.assets.TryGet(kv.Value.src, out var sa)) { src = S.PyPath(sa.file); origin = sa.origin; }
                    else if (raceKeys.Contains(kv.Value.src)) { src = "race kit (start-gate patch)"; origin = "ux_race"; }
                    else { src = "variant (group filter)"; origin = "filter_dropped"; }
                    list.Add(new JObj().Set("name", kv.Key.name).Set("type", kv.Key.type).Set("bytes", (long)kv.Value.data.Length).Set("md5", UxBin.Md5(kv.Value.data)).Set("source", src).Set("origin", origin));
                }
                var addedJ = new JObj(); foreach (var kv in added) addedJ.Set(kv.Key, kv.Value);
                var tref = new JObj(); foreach (var kv in fromTemplate) tref.Set(kv.Key, kv.Value);
                var renJ = new JObj(); foreach (var kv in ren) renJ.Set(K(kv.Key), kv.Value);
                var variants = new List<string>(); foreach (var k in variant.Keys) if (k.type == "model") variants.Add(k.name);
                variants.Sort(string.CompareOrdinal);
                var kit = new List<object>(); if (raceRes != null) foreach (var (name, type, _) in raceRes.assets) kit.Add(name + "." + type);
                assetRecord = new JObj().Set("added", addedJ).Set("added_bytes", addedBytes).Set("template_refs", tref).Set("global_refs", fromGlobal).Set("identical_to_template", same)
                    .Set("renames", renJ).Set("materials_retextured", matPatch).Set("variants", Strs(variants)).Set("race_kit", kit).Set("list", list);
                return (data, replacements);
            }

            /// add_splitgate(data): the ux_splitgate assets into <L>Base.
            void AddSplitgate(UxOrdered<(string name, string type), Item> data)
            {
                if (splitgateAssets == null) return;
                var S = sources; var used = new List<object>();
                foreach (var kv in splitgateAssets)
                {
                    var key = kv.Key; byte[] bb = kv.Value.data; string name = K(key);
                    if (S.assets.Has(key) && !UxBin.Same(S.Read(key), bb)) throw new UxException("split-gate asset " + name + " differs from the stage output " + S.PyPath(S.assets[key].file));
                    var ta = TA.Clash(key.name, key.type);
                    if (ta != null)
                    {
                        if (ta.name == key.name && UxBin.Same(TA.Logical(ta), bb)) { used.Add(name + " (template)"); continue; }
                        throw new UxException("split-gate asset " + name + " clashes with the template asset " + ta.name);
                    }
                    if (data.TryGet(key, out var have))
                    {
                        if (!UxBin.Same(have.data, bb)) throw new UxException("split-gate asset " + name + " differs from the converted asset of that name");
                        used.Add(name + " (already in the build)"); continue;
                    }
                    foreach (var k in data.Keys) if (k.type == key.type && UxCommon.PyLower(k.name) == UxCommon.PyLower(key.name)) throw new UxException("split-gate asset " + name + " clashes ignoring case");
                    data[key] = new Item(bb, key);
                    extraSources[key] = (kv.Value.source, kv.Value.origin);
                    used.Add(name + (S.assets.Has(key) ? " (= stage output " + S.assets[key].origin + ")" : ""));
                }
                splitgate.Set("assets_in_package", used);
            }

            /// add_cameraflash: the base's 'CameraFlash' texture gets the converted Untamed bytes when the build has crowd materials.
            void AddCameraflash(UxOrdered<(string name, string type), string> want, UxSources S, UxOrdered<(string name, string type), Item> data)
            {
                long crowd = 0;
                foreach (var k in want.Keys) if (k.type == "material" && S.assets.Has(k) && S.assets[k].entry?.Get("template") as string == "crowd") crowd++;
                var rec = new JObj().Set("option", o.noCameraflash ? "off" : "on").Set("crowd_materials", crowd).Set("added", false);
                var key = ("CameraFlash", "texture");
                cameraflashReplacement = null;
                var ta = TA.Clash(key.Item1, key.Item2);
                if (o.noCameraflash || crowd == 0) rec.Set("reason", o.noCameraflash ? "--no-cameraflash" : "no crowd materials in this build");
                else if (ta != null && o.baseCameraflash == "untamed")
                {
                    if (ta.name != key.Item1) throw new UxException("base CameraFlash is named '" + ta.name + "' (the crowd looks up '" + key.Item1 + "' exactly)");
                    const string file = "texture/cameraflash.texture";
                    if (!ctx.disc.HasExtractFile(file)) throw new UxException("crowd build without " + paths.Extract(lv, file));
                    byte[] sb = ctx.disc.ReadExtractFile(file, cancel);
                    var conv = UxTextures.ConvertTexture(sb, "CameraFlash", 0, "nearest", null, ctx.stock.templateNames);
                    if (conv.pc == null) throw new UxException("cameraflash.texture not converted: " + conv.rec.Get("reason"));
                    var pr = UxTextures.CheckTexture(sb, conv.pc, conv.rec, conv.expect, out _);
                    pr.AddRange(UxTextures.PcLayoutProblems(conv.pc));
                    if (pr.Count > 0) throw new UxException("CameraFlash texture: " + string.Join("; ", pr));
                    cameraflashReplacement = ((ta.name, ta.type), conv.pc);
                    rec.Set("added", false).Set("replaced", ta.name + "." + ta.type + " (base " + tslot + " bytes, md5 " + UxBin.Md5(TA.Logical(ta)) + ")").Set("option_base", "untamed")
                        .Set("source", paths.Extract(lv, file)).Set("source_md5", UxBin.Md5(sb)).Set("bytes", (long)conv.pc.Length).Set("md5", UxBin.Md5(conv.pc))
                        .Set("format", conv.rec.Get("fmt_out")).Set("size", new List<object> { conv.rec.Get("w"), conv.rec.Get("h") }).Set("mips", conv.rec.Get("mips"))
                        .Set("action", conv.rec.Get("action")).Set("reason", conv.rec.Get("reason"));
                }
                else if (ta != null) rec.Set("reason", "the template already holds " + ta.name);
                else throw new UxException("a base without a CameraFlash texture is not ported (the stock base holds one)");
                info.Set("cameraflash", rec);
            }

            /// add_lappacing: ux_race's '<slot>-lappacing' bxml in <L>Base (only with --lappacing untamed).
            void AddLappacing(UxOrdered<(string name, string type), Item> data)
            {
                if (fmx) return;
                var lp = race.Get("lappacing") as JObj ?? new JObj();
                var rec = new JObj();
                foreach (string k in new[] { "asset", "type", "included", "source", "source_md5", "events_in", "renamed", "added", "bytes", "md5", "engine_check", "reason" }) rec.Set(k, lp.Get(k));
                if (raceRes.lapPacing != null)
                {
                    var key = ((string)lp.Get("asset"), "bxml");
                    if (TA.Clash(key.Item1, key.Item2) != null || data.Has(key)) throw new UxException("lap pacing asset " + key.Item1 + " clashes with an existing asset");
                    data[key] = new Item(raceRes.lapPacing, key);
                    extraSources[key] = (lp.Get("source") as string, "ux_race / lappacing_to_reflex.to_reflex (DESIGN 18)");
                }
                info.Set("lappacing", rec);
            }

            /// zones_replacement: the FrictionZones packdata for --zones fill (null = keep the template bytes).
            byte[] ZonesReplacement()
            {
                byte[] data = TA.Logical(ts.Get(zonesKey.name, zonesKey.type));
                var rec = new JObj().Set("mode", o.zones).Set("asset", K(zonesKey)).Set("template_md5", UxBin.Md5(data));
                byte[] outp = null;
                if (o.zones == "template") rec.Set("replaced", false).Set("reason", "--zones template: template bytes kept");
                else
                {
                    long[][] layers = null;
                    if (o.zones == "nat" || o.zones == "nat2")
                    {   // DESIGN 24.11 / 24.17: per-cell layers from the national ground look's DetailMask (+ Untamed's groove for nat2)
                        var L1 = ZonesLayer(new UxBxml(data), 1);
                        var (zl, zrec) = UxDirtLook.NatZones(DirtLookMaps().mask, tdfBytes, @base.level, L1.W, L1.H, (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv),
                            o.zones == "nat2" ? NatGroundMaps() : null, o.grooveAuto, UxCommon.FmxWorldGrooveRx(lv), UxCommon.IsFmxWorld(lv) || UxEvent.Waypoint(lv), UxEvent.Enabled(lv));
                        // (phase W: a waypoint race is ridden on a free line between its gates, like a freestyle world: the course's wheel drag everywhere)
                        layers = zl;
                        rec.Set("nat", zrec);
                        if (UxCommon.IsFrMeshGround(lv))      // an all-mesh world: its asphalt and paved roads get hard-ground zone values (grip, no drag, the stone zone)
                            rec.Set("mesh_hard_ground", UxDirtLook.HardGroundZones(layers, NatGroundMaps(), L1.W, (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv)));
                        if (UxEvent.Enabled(lv))              // an event course: its asphalt on the heightfield gets the rock dust and sound zones (UxEvent.HardZones)
                            rec.Set("event_hard_ground", UxEvent.HardZones(lv, layers, NatGroundMaps(), L1.W, (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv)));
                    }
                    var (nb, rep) = ZonesPatch(data, o.zones == "nat2" ? "nat" : o.zones, o.zonesFill, layers, o.resetZones);
                    outp = nb;
                    foreach (var kv in rep.items) rec.Set(kv.Key, kv.Value);
                    if (o.zones == "fill") rec.Set("fill", new List<object> { (long)o.zonesFill[0], (long)o.zonesFill[1], (long)o.zonesFill[2], (long)o.zonesFill[3] });
                    if (outp == null) rec.Set("reason", "no cell changes (template has no value to remap)");
                }
                if (outp != null)
                {
                    // layer 0 holds value 7 (reset terrain) exactly in the reset zones' cells: none of the template's own reset paint is left
                    var want = new HashSet<int>();
                    foreach (var z in UxResetZones.Parse(o.resetZones)) foreach (int i in UxResetZones.Cells(z.poly, 512, 512)) want.Add(i);
                    var l0 = ZonesLayer(new UxBxml(outp), 1);
                    if (want.Count > 0 && (l0.W != 512 || l0.H != 512)) throw new UxException("zones layer 0 is " + I(l0.W) + "x" + I(l0.H) + ", not the 512 x 512 the reset zones are drawn on");
                    for (int i = 0; i < l0.vals.Length; i++)
                        if ((l0.vals[i] == UxResetZones.RESET) != want.Contains(i)) throw new UxException("zones layer 0 cell " + I(i) + " holds " + I((int)l0.vals[i]) + ": reset terrain only in the reset zones");
                }
                info.Set("zones", rec);
                return outp;
            }

            /// hf_material_patch: the base's HF material with usr_dirt_tint_color = DIRT_TINT_CONST (--dirt-tint const) and (--hf-params
            /// today) usr_detail_tile / usr_bump_scalar = HF_PARAMS_TODAY, patched in the pool. null when nothing changes (the dirt-look
            /// stock defaults: --dirt-tint template, --hf-params base).
            byte[] HfMaterialPatch()
            {
                var key = (Role("Custom_HFTRN"), "material");
                byte[] data = TA.Logical(ts.Get(key.Item1, key.Item2));
                var b = new UxBxml(data);
                if (!UxBin.Same(b.ToBytes(), data)) throw new UxException(key.Item1 + " does not round-trip through bxml.Bxml");
                int Param(string name)
                {
                    long[] hit = null; int hits = 0;
                    foreach (var n in b.nodes)
                    {
                        if (b.strings[(int)n[0]] != "Parameter") continue;
                        string nm = null;
                        for (long ai = n[6]; ai < n[6] + n[7]; ai++) { var a = b.attrs[(int)ai]; if (b.strings[(int)a[0]] == "name") nm = a[3] == 1 ? b.strings[(int)a[1]] : null; }
                        if (nm == name) { hit = n; hits++; }
                    }
                    if (hits != 1 || hit[3] != 7 || hit[1] < 0 || hit[1] + 16 > b.pool.Length) throw new UxException(key.Item1 + ": " + hits + " " + name + " Parameters (want one 4-float value)");
                    return (int)hit[1];
                }
                var want = new List<(string name, float[] v)>();
                if (o.DirtTint == "const") want.Add(("usr_dirt_tint_color", DIRT_TINT_CONST));
                if (o.HfParams == "today") foreach (var (n, v) in HF_PARAMS_TODAY) want.Add((n, v));
                var values = new JObj();
                var rec = new JObj().Set("material", key.Item1).Set("dirt_tint", o.DirtTint).Set("hf_params", o.HfParams).Set("values", values);
                var ranges = new List<(int lo, int hi)>();
                foreach (var (name, v) in want)
                {
                    int off = Param(name);
                    var oldL = new List<object>(); var newL = new List<object>();
                    for (int i = 0; i < 4; i++) { oldL.Add(UxNp.PyRound(UxBin.F32LE(b.pool, off + 4 * i), 7)); newL.Add(UxNp.PyRound(v[i], 7)); }
                    values.Set(name, new JObj().Set("old", oldL).Set("new", newL));
                    for (int i = 0; i < 4; i++) UxBin.PutF32(b.pool, off + 4 * i, v[i]);
                    ranges.Add((off, off + 16));
                }
                byte[] outp = b.ToBytes();
                var b0 = new UxBxml(data); var b2 = new UxBxml(outp);
                bool bad = !SameTables(b0, b2) || b2.pool.Length != b0.pool.Length;
                for (int i = 0; !bad && i < b0.pool.Length; i++)
                    if (b0.pool[i] != b2.pool[i])
                    {
                        bool inside = false; foreach (var (lo, hi) in ranges) if (lo <= i && i < hi) { inside = true; break; }
                        if (!inside) bad = true;
                    }
                if (bad) throw new UxException(key.Item1 + " parameter patch changed more than the value bytes");
                info.Set("hf_material", rec);
                if (o.DirtTint == "const")
                {
                    var t = Obj(values.Get("usr_dirt_tint_color"));
                    info.Set("dirt_tint", new JObj().Set("source", "const DIRT_TINT_CONST (== HuCkiT bytes)").Set("old", t.Get("old")).Set("new", t.Get("new")));
                }
                return UxBin.Same(outp, data) ? null : outp;
            }

            /// dirt_look_maps: dirt-look stock (DESIGN 23.10): UxDirtLook.StockLook on the terrain stage outputs, the build's tdf and the
            /// base HF material's own four detail textures (their mean colours for the TopDown). Computed once (WaterGround may ask
            /// first). The reference also saves previews (assembly/dirtlook_*.png): not ported.
            UxDirtLook.Maps DirtLookMaps()
            {
                if (dirtLookCache != null) return dirtLookCache;
                var key = (Role("Custom_HFTRN"), "material");
                var (shader, texs, pars) = UxDirtLook.MaterialTextures(TA.Logical(ts.Get(key.Item1, key.Item2)));
                if (texs.Count < 7) throw new UxException(key.Item1 + " has " + I(texs.Count) + " samplers (dirt-look stock needs the 4 detail layers + mask + ChromLum)");
                foreach (var (i, r) in new[] { (1, "Custom_Base"), (2, "Custom_Dirt_R"), (3, "Custom_Dirt_G"), (4, "Custom_Dirt_B"), (5, "Custom_DetailMasks"), (6, "Custom_CHR_LUM") })
                    if (texs[i] != Role(r)) throw new UxException("HF material slot " + I(i) + " is " + texs[i] + ", role " + r + " is " + Role(r));
                var layers = new List<byte[]>();
                for (int i = 1; i < 5; i++) layers.Add(TA.Logical(ts.Get(texs[i], "texture")));
                double[] means = UxDirtLook.LayerMeans(layers);
                string tdir = dirs["terrain"];
                var tj = sources != null ? sources.terrain : ctx.work.ReadJsonObj(tdir + "/terrain.json");
                bool nat = o.dirtLook == "nat";
                bool ground = nat && o.groundColour == "untamed";
                var m = nat ? UxDirtLook.NatLook(NatGroundMaps(), tdfBytes, means, @base.level, (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv), log, o.threads, cancel, o.grooveAuto, ground,
                    UxCommon.FmxWorldGrooveRx(lv), UxCommon.IsFmxWorld(lv))       // DESIGN 24 (+ a freestyle world's own groove material; a world's square may hold no track)
                    : UxDirtLook.StockLook(ctx.work, tdir, tj, tdfBytes, means, (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv), log, o.threads, cancel);
                if (ground)
                {   // DESIGN 24.57 (the visual round): the four detail layers tinted to the level's Untamed ground colour; ChromLum alpha and TopDown follow
                    var gr = UxDirtLook.GroundColour(NatGroundMaps(), ctx.work.ReadBytes(tdir + "/footprint.npy"), m.track, m.sd, m.mask, m.chromlum, layers,
                        (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv), o.groundK ?? 1.0, o.groundDetail, log, o.threads, cancel, ctx.disc, UxCommon.IsFrWorld(lv));
                    m.chromlum = gr.chromlum; m.topdown = gr.topdown; m.ground = gr; m.track = null; m.sd = null;
                    m.rec.Set("ground_colour", gr.rec);
                    gr.lstsq.Clear();
                    if (o.collect) GC.Collect();          // its grids (about 0.3 GB) are garbage now; the step boundary is far (part look, 0.77)
                }
                // the far ground under the overlay (a stadium). A national's waits for TerrainReplacements: its weights need the eraser's samples,
                // which need these maps (the bump lift reads the DetailMask)
                if (!UxNational.Active(lv) && GroundOverlay() is UxGroundOverlay.Result go) UxGroundOverlay.ApplyTopDown(m.topdown, UxDirtLook.G, go);
                if (nat && UxAuthored.PartMaterials(lv).Length > 0)
                {   // an authored oval: the TopDown under its pavement parts (their light map) from Untamed's colour map (UxAuthored.PaveTopDown)
                    var pv = UxAuthored.PaveTopDown(lv, m.topdown, NatGroundMaps(), (UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv));
                    if (pv != null) m.rec.Set("oval_pavement", pv);
                }
                pars.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                var pj = new JObj(); foreach (var kv in pars) pj.Set(kv.Key, Nums(kv.Value));
                m.rec.Set("material", new JObj().Set("name", key.Item1).Set("shader", shader).Set("detail_textures", Strs(texs.GetRange(1, 4))).Set("params", pj));
                m.rec.Set("tool_md5", UxCommon.IsFmxWorld(lv) ? UxDirtLook.TOOL_MD5_FMXW : nat ? UxDirtLook.TOOL_MD5_NAT : UxDirtLook.TOOL_MD5);
                m.rec.Set("maps_md5", new JObj().Set("mask", UxBin.Md5(m.mask)).Set("chromlum", UxBin.Md5(m.chromlum)).Set("topdown", UxBin.Md5(m.topdown)));
                info.Set("dirt_look", m.rec);
                return dirtLookCache = m;
            }
            UxDirtLook.Maps dirtLookCache;
            /// The terrain stage's national ground arrays (UxNatGroundMaps, the work store: Python's nat_ground.npz), read once when asked.
            UxNatGroundMaps NatGroundMaps()
            {
                if (natGroundMaps != null) return natGroundMaps;
                string tdir = dirs["terrain"];
                var tj = sources != null ? sources.terrain : ctx.work.ReadJsonObj(tdir + "/terrain.json");
                var names = new List<string>(); foreach (object n in (List<object>)tj.Get("materials")) names.Add((string)n);
                return natGroundMaps = UxNatGroundMaps.Read(ctx.work, tdir, names.ToArray());
            }
            UxNatGroundMaps natGroundMaps;

            /// hf_under_parts(hf) (--hf-under-parts on / client, DESIGN 24.64 / 24.65; UxBuildTrack.HfUnderParts): the DISP lowered under the drawn
            /// terrain parts; record info['hf_under_parts'].
            double[] HfUnderPartsDisp(double[] hd)
            {
                Progress(0.79f, "heightfield under the rock");
                var sw = Stopwatch.StartNew();
                var src = UxTerrainStage.OpenTrnColView(ctx.disc, ctx.work, cancel);
                double[] exd = UxEntities.ReadNpy(ctx.work.ReadBytes(dirs["terrain"] + "/excluded_tris.npy"), out _);
                var ex = new int[exd.Length]; for (int i = 0; i < ex.Length; i++) ex[i] = (int)exd[i];
                var dl = o.dirtLook == "stock" || o.dirtLook == "nat" ? DirtLookMaps() : null;
                var (outp, rec) = HfUnderParts(o.hfUnderParts, hd, hfN, src, ex, finalDropped, () => BumpDraws(subs, ts, TA, Role("Custom_DetailMasks"), dl?.mask), GuardTdf(),
                    log, o.threads, cancel, null, o.collect, f => Progress(0.79f + 0.06f * f, "heightfield under the rock"), m => eraseMask = m, m => coveredMask = m,
                    o.ruts != "off" ? () => BumpDraws(Ruts().elems, ReadBuilt, null, null) : (Func<List<UxHfUnder.Draw>>)null);
                if (eraseMask != null) rec.Set("eraser_assets", HfEraserAssets(src).record);
                info.Set("hf_under_parts", rec);
                result.steps.Add(new KeyValuePair<string, double>("hf under parts", sw.Elapsed.TotalSeconds));
                src = null; exd = null; ex = null;
                if (o.collect) GC.Collect();        // the solves' work arrays (about 1.5 GB on a 4,096 world) before the rest of the assets
                Progress(0.85f, "assets");          // the rest of the assets step (the terrain textures, zones, tdf)
                return outp;
            }

            /// --hf-under-parts erase: the eraser bump model (UxHfEraser.Build) of eraseMask: its assets go to <L>Base (Extra, 'hf-eraser'), its
            /// entities after the converted Base entities (eraserElems, CollectAssets); the base bump entity with the largest SortBias is the copy.
            UxHfEraser.Result HfEraserAssets(UxTerrainStage.TrnColView src)
            {
                UxElem proto = null; double sb = double.NegativeInfinity;
                foreach (var s_ in subs)
                    foreach (var e in s_.Entities())
                    {
                        if (UxPcScene.Ns(e) != "HFBumpModelRSData") continue;
                        var P = UxEntities.PropsOf(e);
                        double v = P.Has("SortBias") ? UxJson.Num(UxEntities.GetValue(P["SortBias"])) : 0.0;
                        if (proto == null || v >= sb) { proto = e; sb = v; }
                    }
                if (proto == null) throw new UxException("--hf-under-parts erase: the level has no HFBumpModelRSData");
                var ml = UxEntities.GetValue(UxEntities.PropsOf(proto)["MaterialList"]) as List<object>;
                string mname = ml != null && ml.Count > 0 ? (ml[0] as JObj)?.Get("asset") as string : null;
                if (string.IsNullOrEmpty(mname)) throw new UxException("--hf-under-parts erase: the base bump entity has no material");
                var r = UxHfEraser.Build(eraseMask, hfN, src.x0, src.z1, src.res, lv.shortName, proto, sb, TA.Logical(ts.Get(mname, "material")), log);
                Extra(r.assets, "hf-eraser");
                eraserElems = r.elems;
                r.record.Set("copy_of", NameOf(proto)).Set("base_material", mname);
                return r;
            }
            bool[] eraseMask, coveredMask; List<UxElem> eraserElems;

            /// --ruts bedford (UNTAMED_NATIONALS.md M14): Bedford's rut layers along the race tdf's ride path (UxRuts), made once: the assets go to
            /// <L>Base (Extra, 'ruts'), the entities after the converted Base entities and the eraser's (CollectAssets); the copy is the base's
            /// own bump entity (the only HFBumpModelRSData the base keeps), the materials Bedford's from the base package.
            UxRuts.Result Ruts()
            {
                if (rutsRes != null) return rutsRes;
                UxElem proto = null; int nb = 0;
                foreach (var s_ in subs) foreach (var e in s_.Entities()) if (UxPcScene.Ns(e) == "HFBumpModelRSData") { proto = e; nb++; }
                if (nb != 1) throw new UxException("--ruts bedford: the base keeps " + nb + " HFBumpModelRSData (its whole-terrain bumps alone expected)");
                var r = UxRuts.Build(GuardTdf(), lv.shortName, proto, n => TA.Has(n, "material") ? TA.Logical(ts.Get(n, "material")) : null, log);
                Extra(r.assets, "ruts");
                r.record.Set("copy_of", NameOf(proto));
                info.Set("ruts", r.record);
                return rutsRes = r;
            }
            UxRuts.Result rutsRes;
            /// An asset of this build: the extra assets made here (the ruts, the eraser), else the base package's.
            byte[] ReadBuilt(string name, string type) => extraAssets.TryGet((name, type), out var a) ? a.data : TA.Logical(ts.Get(name, type));
            JObj ridableRec;       // a freestyle world's ridable-area check (UxNational.RidableCheck)

            /// The DISP heights (the stage hf.npy, --hf-gate-pad, --hf-under-parts) and their range, made once: in TerrainReplacements, or
            /// (--hf-under-parts erase, whose eraser adds assets and entities) at the start of CollectAssets.
            (double[] hd, double mn, double mx) DispHeights()
            {
                if (dispHeights != null) return dispHeights.Value;
                if (hfN != UxCommon.HfSize(lv)) throw new UxException("hf.npy shape (" + hfN + ", " + hfN + ")");
                double mn = double.PositiveInfinity, mx = double.NegativeInfinity;
                foreach (double v in hf) { if (!UxNp.Finite(v)) throw new UxException("hf.npy non-finite"); if (v < mn) mn = v; if (v > mx) mx = v; }
                if (mn < UxCommon.Limits.HfMinFt || mx > UxCommon.Limits.HfMaxFt) throw new UxException("HF heights " + UxImaging.PyFixed(mn, 2) + ".." + UxImaging.PyFixed(mx, 2) + " outside 0..2047 ft");
                double[] hd = hf;
                if (o.hfGatePad != null)
                {   // DESIGN 24.51 (Clearwater): the DISP raised under the start gate's base (hf.npy and the builder's hf unchanged)
                    var (padded, prec) = GatePad(hf, hfN, race, o.hfGatePad.Value);
                    hd = padded; info.Set("hf_gate_pad", prec);
                    log("hf gate pad: " + prec.Get("pixels_raised") + " px raised, max " + UxImaging.PyFixed(UxJson.Num(prec.Get("max_raise_ft")), 2) + " ft (DISP only)");
                    mn = double.PositiveInfinity; mx = double.NegativeInfinity;
                    foreach (double v in hd) { if (v < mn) mn = v; if (v > mx) mx = v; }
                }
                if (o.hfUnderParts == "on" || o.hfUnderParts == "client" || o.hfUnderParts == "erase")
                {   // DESIGN 24.64 / 24.65 (Del Sol): the DISP lowered under the drawn terrain parts (hf.npy and the builder's hf unchanged)
                    hd = HfUnderPartsDisp(hd);
                    mn = double.PositiveInfinity; mx = double.NegativeInfinity;
                    foreach (double v in hd) { if (v < mn) mn = v; if (v > mx) mx = v; }
                }
                if (UxAuthored.HasDecks(lv))
                {   // (waypoint-roads) an authored run's bridge decks raised again on the DISP (--hf-under-parts lowers them under the creek's parts)
                    var tg = (JObj)ctx.work.ReadJsonObj(dirs["terrain"] + "/terrain.json").Get("grid");
                    if (ReferenceEquals(hd, hf)) hd = (double[])hd.Clone();
                    info.Set("authored_decks_disp", UxAuthored.RaiseDecks(lv, hd, hfN, UxJson.Num(tg.Get("x0")), UxJson.Num(tg.Get("z1")), UxJson.Num(tg.Get("res_ft")), UxJson.Num(tg.Get("y_lift"))));
                    mn = double.PositiveInfinity; mx = double.NegativeInfinity;
                    foreach (double v in hd) { if (v < mn) mn = v; if (v > mx) mx = v; }
                }
                if (UxCommon.IsFrRutWorld(lv))
                {   // a rut world: the shipped heightfield is the ground grid on the course and dips under the mesh ground elsewhere; hf.npy
                    // stays the importer's ground grid
                    byte[] cpx = UxImaging.ReadNpyUint8(ctx.work.ReadBytes(dirs["terrain"] + "/" + UxTerrainStage.COURSE_HF_FILE), out int ch_, out int cw_);
                    if (ch_ != hfN || cw_ != hfN) throw new UxException(UxTerrainStage.COURSE_HF_FILE + " shape (" + ch_ + ", " + cw_ + ")");
                    string glf = dirs["terrain"] + "/" + UxTerrainStage.GROUND_LOW_FILE;
                    float[] glow = ctx.work.Exists(glf) ? UxImaging.ReadNpyFloat32(ctx.work.ReadBytes(glf), out int gh_, out int gw_) : null;
                    if (glow != null && glow.Length != hfN * hfN) throw new UxException(UxTerrainStage.GROUND_LOW_FILE + " shape");
                    hd = RutHeights(hd, hfN, cpx, glow, out JObj rrec);
                    mn = double.PositiveInfinity; mx = double.NegativeInfinity;
                    foreach (double v in hd) { if (v < mn) mn = v; if (v > mx) mx = v; }
                    info.Set("course_heightfield", rrec);
                }
                else if (UxCommon.IsFrMeshWorld(lv))
                {   // an all-mesh world: the shipped heightfield is the flat token (0 ft, FR_MESH_TOKEN_DROP_FT under the lowest ground); hf.npy
                    // stays the importer's ground grid
                    double low = mn;
                    hd = new double[UxCommon.ShipHfSize(lv) * UxCommon.ShipHfSize(lv)]; mn = mx = 0.0;
                    info.Set("token_heightfield", new JObj().Set("size", (long)UxCommon.ShipHfSize(lv)).Set("grid_ft", (long)UxCommon.ShipHfRes(lv)).Set("height_ft", 0.0)
                        .Set("lowest_ground_ft", low).Set("rule", "GroundAllMesh: every terrain triangle is a terrain part; the heightfield is flat, at least " +
                            UxImaging.PyFixed(UxCommon.FR_MESH_TOKEN_DROP_FT, 0) + " ft under the lowest ground"));
                    if (low < UxCommon.FR_MESH_TOKEN_DROP_FT) throw new UxException("all-mesh world: the lowest ground is " + UxImaging.PyFixed(low, 2) + " ft over the token heightfield (under " +
                        UxImaging.PyFixed(UxCommon.FR_MESH_TOKEN_DROP_FT, 0) + " ft: raise UxCommon.LevelYLift)");
                }
                dispHeights = (hd, mn, mx);
                return dispHeights.Value;
            }
            (double[] hd, double mn, double mx)? dispHeights;

            /// Untamed's painted ground overlays (UxGroundOverlay) of this level, or null: the option is 'none' or the level has none.
            /// Computed once (the dirt-look maps ask first: the far ground takes the overlays' mean colour).
            UxGroundOverlay.Result GroundOverlay()
            {
                if (groundOverlayDone) return groundOverlayCache;
                groundOverlayDone = true;
                var layers = o.groundOverlay == "auto" ? UxGroundOverlay.For(lv) : null;
                if (layers == null) return null;
                var lj = ctx.work.ReadJsonObj("level.json");
                var tinfo = UxJson.Obj(lj.Get("terrain"));
                var mats = new List<string>(); foreach (object m in UxJson.Arr(tinfo.Get("materials"))) mats.Add(UxJson.Str(m));
                var trec = UxJson.Obj(UxJson.Obj(UxJson.Obj(lj.Get("closure")).Get("terrain")).Get(UxJson.Str(tinfo.Get("terrain"))));
                var T = UxTerrain.ReadTerrain(ctx.disc.ReadExtractFile(UxJson.Str(trec.Get("file")), cancel));
                UxGroundOverlay.Ground ground = null;
                if (!UxNational.Active(lv) && UxCommon.HfSize(lv) != UxCommon.HF_SIZE)      // the loading compound: a 2,048 ft grid, no crop, no material grid
                    ground = new UxGroundOverlay.Ground { S = UxCommon.HfSize(lv) - 1, size = UxCommon.HfSize(lv) };
                if (UxNational.Active(lv))
                {   // a national / a freestyle world: the crop's frame, the terrain stage's material grid and the eraser's samples
                    UxNational.ShiftCropTerrain(T, null, lv);
                    string tdir = dirs["terrain"];
                    var tj = sources != null ? sources.terrain : ctx.work.ReadJsonObj(tdir + "/terrain.json");
                    var names = new List<string>(); foreach (object n in (List<object>)tj.Get("materials")) names.Add((string)n);
                    bool needMask = layers.paint != null && layers.paint.planar == "mask";
                    var ng = natGroundMaps ?? UxNatGroundMaps.Read(ctx.work, tdir, names.ToArray(), !needMask);
                    if (o.hfUnderParts == "erase") DispHeights();                 // the eraser's samples (made once; the DISP asks for them later anyway)
                    ground = new UxGroundOverlay.Ground { S = UxCommon.HfSize(lv) - 1, size = ng.size, mat = ng.mat, matNames = ng.matNames, erased = eraseMask };
                    if (needMask)
                    {
                        ground.maskClient = ng.maskClient ?? UxNatGroundMaps.Read(ctx.work, tdir, names.ToArray()).maskClient;
                        ground.maskTexture = UxJson.Get(tj, "national", "ground", "mask", "texture") as string;
                    }
                }
                byte[] Tex(string name)
                {
                    foreach (string n in new[] { name, UxCommon.PyLower(name) })
                    {
                        string rel = dirs["textures"] + "/" + n + ".texture";
                        if (ctx.work.Exists(rel)) return ctx.work.ReadBytes(rel);
                    }
                    throw new UxException("ground overlay: the textures stage has no " + name + ".texture");
                }
                return groundOverlayCache = UxGroundOverlay.Build(T, mats, layers, Tex, log, cancel, ground);
            }
            UxGroundOverlay.Result groundOverlayCache; bool groundOverlayDone, natTopDownOverlaid;

            /// The loading compound's SoftnessMask (n x n on the client's texel centres over its 2,048 ft square): the base's value, and
            /// 0, 0, 0 where the highest terrain surface is one of UxGroundOverlay.COMPOUND_HARD (one texel wider). Outside the terrain
            /// (the plain base ground past +-700 ft) it stays the base's.
            (byte[] texture, JObj record) CompoundSoftness(int[] rgba, bool dxt5, int n)
            {
                var lj = ctx.work.ReadJsonObj("level.json");
                var tinfo = UxJson.Obj(lj.Get("terrain"));
                var mats = new List<string>(); foreach (object m in UxJson.Arr(tinfo.Get("materials"))) mats.Add(UxJson.Str(m));
                var trec = UxJson.Obj(UxJson.Obj(UxJson.Obj(lj.Get("closure")).Get("terrain")).Get(UxJson.Str(tinfo.Get("terrain"))));
                var T = UxTerrain.ReadTerrain(ctx.disc.ReadExtractFile(UxJson.Str(trec.Get("file")), cancel));
                short[] top = UxGroundOverlay.TopMaterial(T, UxCommon.HfSize(lv) - 1, n, cancel);
                var hard = new bool[n * n]; var per = new JObj(); var counts = new long[mats.Count];
                for (int i = 0; i < hard.Length; i++)
                    if (top[i] >= 0 && Array.IndexOf(UxGroundOverlay.COMPOUND_HARD, mats[top[i]]) >= 0) { hard[i] = true; counts[top[i]]++; }
                for (int k = 0; k < mats.Count; k++) if (counts[k] > 0) per.Set(mats[k], counts[k]);
                hard = UxNd.BinaryDilation(hard, n, n, 1);
                int c = dxt5 ? 4 : 3; var px = new byte[n * n * c]; long nHard = 0;
                for (int i = 0; i < n * n; i++)
                {
                    if (hard[i]) { nHard++; if (dxt5) px[i * c + 3] = (byte)rgba[3]; continue; }
                    for (int q = 0; q < c; q++) px[i * c + q] = (byte)rgba[q];
                }
                var rec = new JObj().Set("rule", "0, 0, 0 where the highest terrain surface is " + string.Join(", ", UxGroundOverlay.COMPOUND_HARD) + " (one texel wider)")
                    .Set("hard_texels", nHard).Set("by_material", per);
                return (nHard == 0 ? UxBase.ConstantTexture(rgba, n, n, dxt5) : UxBase.TexBc(new UxImage(px, n, n, c), dxt5), rec);
            }

            /// An outdoor world's volume shadow map baked for its own heightfield and sun (2026-11-20). The national base keeps NAT_Bedford's
            /// ShadowMapRSData, whose VolumeShadowMapAsset was made for Bedford's terrain: the client's static terrain shadow then drew most
            /// of an Untamed world in shadow (the ground 1.5 - 4x darker than with it off; stock Bedford unchanged). Same asset name, size
            /// and format, so the scene is untouched; record build_info volume_shadow (both shadowed shares).
            /// A free ride world (2026-12-01, Copper Valley's dark rocks and plants): its shipped heightfield is a flat token (all-mesh) or dips
            /// under the mesh ground (rut worlds), so the map is baked from the importer's ground grid (hf.npy: the kept top surface on the
            /// hfN x hfN, HfRes ft grid, the same world square) instead; before, a free ride world kept Bedford's map, which put the rocks,
            /// the plants and half of the ground of Copper Valley's arch field in Bedford's hill shadows.
            void VolumeShadowReplacement(UxOrdered<(string name, string type), byte[]> rep, float[] disp, int dispN, double spacingFt)
            {
                UxElem sm = null, adl = null;
                foreach (var e in Sub("Base").Entities())
                {
                    string t = UxCommon.RsdataType(e);
                    if (t == "ShadowMapRSData" && sm == null) sm = e;
                    else if (t == "AmbientDirectionalLightRSData" && adl == null) adl = e;
                }
                var p = sm != null ? UxPcScene.Prop(sm, "VolumeShadowMapAsset") : null;
                string name = p != null && p.children.Count > 0 ? p.children[0].Attr("name") as string : null;
                var rec = new JObj().Set("asset", name);
                if (name == null || adl == null || !TA.Has(name, "texture"))
                {
                    info.Set("volume_shadow", rec.Set("baked", false).Set("why", name == null ? "no volume shadow map" : adl == null ? "no AmbientDirectionalLight" : "not in the base"));
                    return;
                }
                var stock = new UxRtex(TA.Logical(ts.Get(name, "texture")));
                if (!UxTex.Fmt(stock.fmt, UxTex.R32F) || stock.w != stock.h || stock.w < 2)
                {
                    info.Set("volume_shadow", rec.Set("baked", false).Set("why", "not a square R32F map"));
                    return;
                }
                int sw = stock.w;
                var m = UxPcScene.GetMatrix(adl);
                double sx = -m[8], sy = -m[9], sz = -m[10];
                float[] full = VolumeShadow(disp, dispN, sx, sy, sz, spacingFt), baked = full;
                if (sw != dispN)
                {   // the client resamples a map of another size to the heightfield (bilinear): the block maximum, so no shadow erodes
                    baked = new float[sw * sw];
                    for (int r = 0; r < sw; r++)
                        for (int c = 0; c < sw; c++)
                        {
                            int r0 = r * dispN / sw, r1 = Math.Max(r0 + 1, (r + 1) * dispN / sw), c0 = c * dispN / sw, c1 = Math.Max(c0 + 1, (c + 1) * dispN / sw);
                            float mx = -1f;
                            for (int y = r0; y < r1 && y < dispN; y++) for (int x = c0; x < c1 && x < dispN; x++) mx = Math.Max(mx, full[y * dispN + x]);
                            baked[r * sw + c] = mx;
                        }
                }
                // M14 follow-up: the border texels without shadow (-1). The client samples the map clamped (ReflexTerrainMaterial.BuildVolumeShadowMap), so
                // everything beyond the heightfield square (the backdrop, the far scenery) takes the border texel: a shadowed one drew a shadow
                // streak across the backdrop out to the horizon (Copper Valley: 950 such texels)
                long border = 0;
                for (int k = 0; k < sw; k++)
                    foreach (int i in new[] { k, (sw - 1) * sw + k, k * sw, k * sw + sw - 1 })
                        if (baked[i] != -1f) { baked[i] = -1f; border++; }
                rep[(name, "texture")] = TexR32F(baked, sw, sw);
                double before = StaticShadowShare(disp, dispN, stock.Mip0Float(), sw), after = StaticShadowShare(disp, dispN, baked, sw);
                double el = Math.Atan2(sy, Math.Sqrt(sx * sx + sz * sz)) * 180 / Math.PI;   // (the log only: the record stays free of libm)
                info.Set("volume_shadow", rec.Set("baked", true).Set("size", (long)sw).Set("sun", new List<object> { sx, sy, sz })
                    .Set("shadowed_share_stock", before).Set("shadowed_share_baked", after).Set("border_cleared", border));
                log?.Invoke("volume shadow: " + name + " baked at " + sw + " px for the sun at " + UxImaging.PyFixed(el, 1) + " deg: static shadow on "
                            + UxImaging.PyFixed(100 * before, 1) + " % of the terrain with the base's map, " + UxImaging.PyFixed(100 * after, 1) + " % baked");
            }

            UxOrdered<(string name, string type), byte[]> TerrainReplacements()
            {
                string tdir = dirs["terrain"]; var tj = sources.terrain;
                var (hd, mn, mx) = DispHeights();
                var rep = new UxOrdered<(string name, string type), byte[]>();
                var disp = new float[hd.Length];
                for (int i = 0; i < disp.Length; i++) disp[i] = (float)(hd[i] / UxCommon.HEIGHT_SCALE);
                if (UxCommon.IsFrWorld(lv))
                {   // UNTAMED_FREERIDE.md 3.4: a free ride world's heights snapped to 2^-18 of the height scale (0.0078 ft: at most 0.047 in off), so
                    // the float32's low mantissa bits are zero and the 85 MB texture packs to about 23 MB instead of 36 (measured on Del Sol)
                    const double STEP = 1.0 / 262144.0;
                    for (int i = 0; i < disp.Length; i++) disp[i] = (float)(Math.Round(hd[i] / UxCommon.HEIGHT_SCALE / STEP) * STEP);
                }
                int shipN = UxCommon.ShipHfSize(lv);
                UxBin.Require(disp.Length == shipN * shipN, "the shipped heightfield is not " + shipN + " x " + shipN);
                rep[(Role("Custom_DISP"), "texture")] = TexR32F(disp, shipN, shipN);
                // (M14: the volume shadow map baked for the world from the 1 ft DISP; a free ride world ships the 2,048 x 4 ft token (all-mesh) or
                // 2 ft samples that dip under the mesh ground (rut worlds): its map is baked from the importer's ground grid hf.npy)
                // (an authored run on a free ride world's 2 ft heightfield: baked at its own grid's step, HfRes; at 1.0 its map covered a quarter
                // of the square, every national is HfRes 1)
                if (UxCommon.IsWorld(lv) && !UxCommon.IsFrWorld(lv)) VolumeShadowReplacement(rep, disp, hfN, UxCommon.HfRes(lv));
                else if (UxCommon.IsFrWorld(lv))
                {
                    var g = new float[hf.Length];
                    for (int i = 0; i < g.Length; i++) g[i] = (float)(hf[i] / UxCommon.HEIGHT_SCALE);
                    VolumeShadowReplacement(rep, g, hfN, UxCommon.HfRes(lv));
                }
                string td = UxJson.Get(tj, "ground", "default_topdown") as string ?? "topdown_occ.png";
                var filesRec = new JObj();
                var tf = tj.Get("files") as JObj;
                var dl = o.dirtLook == "stock" || o.dirtLook == "nat" ? DirtLookMaps() : null;
                if (dl != null && UxNational.Active(lv) && !natTopDownOverlaid && GroundOverlay() is UxGroundOverlay.Result ngo)
                {   // a national's far ground under the overlay (the dirt_look record's maps_md5.topdown is the map before it)
                    if (ngo.paint != null) UxGroundOverlay.ApplyTopDownPaint(dl.topdown, UxDirtLook.G, ngo); else UxGroundOverlay.ApplyTopDown(dl.topdown, UxDirtLook.G, ngo);
                    natTopDownOverlaid = true;
                }
                foreach (var (role, file, size, dxt5) in TERRAIN_TEXTURES)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (dl != null)
                    {   // dirt-look stock (DESIGN 23.10): the base's own four detail textures stay (stock bytes); TopDown and DetailMasks
                        // are generated by UxDirtLook (the ChromLum below)
                        if (role == "Custom_Base" || role == "Custom_Dirt_R" || role == "Custom_Dirt_G" || role == "Custom_Dirt_B")
                        {
                            if (dl.ground != null)
                            {   // --ground-colour untamed (DESIGN 24.57): the tinted layer at the stock texture's size and format
                                string nm = Role(role);
                                var (_, tw, th, tf_) = new UxPcTexture(TA.Logical(ts.Get(nm, "texture"))).recs[0];
                                int li = Array.IndexOf(new[] { "Custom_Base", "Custom_Dirt_R", "Custom_Dirt_G", "Custom_Dirt_B" }, role);
                                double[] tarr = dl.ground.layers[li];
                                bool d5 = UxTex.Fmt(tf_, UxTex.PC_DXT5);
                                if (dl.ground.h[li] != th || dl.ground.w[li] != tw || !(d5 || UxTex.Fmt(tf_, UxTex.PC_DXT1)))
                                    throw new UxException("--ground-colour: " + nm + " is " + I(tw) + "x" + I(th) + " " + UxBin.Latin1(tf_, 0, tf_.Length) + ", tinted layer (" +
                                        I(dl.ground.h[li]) + ", " + I(dl.ground.w[li]) + ", 4)");
                                var a8 = new byte[tarr.Length];
                                for (int i = 0; i < tarr.Length; i++) { double v = tarr[i] * 255 + 0.5; a8[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
                                UxImage tim;
                                if (d5) tim = new UxImage(a8, th, tw, 4);
                                else
                                {
                                    var rgb = new byte[tw * th * 3];
                                    for (int i = 0, j = 0; j < rgb.Length; i += 4, j += 3) { rgb[j] = a8[i]; rgb[j + 1] = a8[i + 1]; rgb[j + 2] = a8[i + 2]; }
                                    tim = new UxImage(rgb, th, tw, 3);
                                }
                                rep[(nm, "texture")] = UxBase.TexBc(tim, d5, true);
                                filesRec.Set(role, new JObj().Set("asset", nm).Set("generated", "ux_dirtlook ground_colour (tinted base texture)").Set("md5", UxBin.Md5(a8))
                                    .Set("size", new List<object> { (long)tw, (long)th }).Set("format", d5 ? "DXT5" : "DXT1"));
                                continue;
                            }
                            filesRec.Set(role, new JObj().Set("asset", Role(role)).Set("kept", "base texture (dirt-look stock)"));
                            continue;
                        }
                        byte[] arr = role == "Custom_TopDown" ? dl.topdown : dl.mask;
                        rep[(Role(role), "texture")] = UxBase.TexBc(new UxImage(arr, G_DL, G_DL, role == "Custom_TopDown" ? 3 : 4), dxt5, true);
                        filesRec.Set(role, new JObj().Set("generated", "ux_dirtlook stock").Set("md5", UxBin.Md5(arr)).Set("size", (long)G_DL).Set("format", dxt5 ? "DXT5" : "DXT1")
                            .Set("asset", Role(role)));
                        continue;
                    }
                    string fn = file ?? td, rel = tdir + "/" + fn;
                    byte[] png = ctx.work.ReadBytes(rel); string md5 = UxBin.Md5(png);
                    if (tf?.Get(fn) is string wantMd5 && wantMd5.Length > 0 && md5 != wantMd5) throw new UxException(paths.Work(lv, rel) + " md5 differs from terrain.json (stale)");
                    var im = UxImaging.ReadPngRgb(png);
                    if (im.w != size || im.h != size) im = UxPil.Resize(im, size, size, UxPil.Filter.Lanczos);
                    if (dxt5)
                    {   // Custom_DetailMasks: alpha 0; the others: convert('RGBA')
                        byte alpha = role == "Custom_DetailMasks" ? (byte)0 : (byte)255;
                        var px = new byte[im.w * im.h * 4];
                        for (int i = 0, j = 0; i < im.data.Length; i += 3, j += 4) { px[j] = im.data[i]; px[j + 1] = im.data[i + 1]; px[j + 2] = im.data[i + 2]; px[j + 3] = alpha; }
                        im = new UxImage(px, im.h, im.w, 4);
                    }
                    rep[(Role(role), "texture")] = UxBase.TexBc(im, dxt5);
                    filesRec.Set(role, new JObj().Set("file", paths.Work(lv, rel)).Set("md5", md5).Set("size", (long)size).Set("format", dxt5 ? "DXT5" : "DXT1").Set("asset", Role(role)));
                }
                if (o.baseLayout == "neutral")
                    foreach (var (role, fixedRgba) in new[] { ("Custom_DEF", (int[])null), ("Custom_CHR_LUM", CHROMLUM_CONST_RGBA) })
                    {
                        string nm = Role(role);
                        if (role == "Custom_CHR_LUM" && dl != null) continue;                 // dirt-look stock: generated below
                        byte[] stock = TA.Logical(ts.Get(nm, "texture"));
                        int[] rgba = fixedRgba; if (rgba == null) { int[] sm = UxCommon.IsFrWorld(lv) || UxAuthored.IsOpenRun(lv) ? SOFTNESS_FR_RGB : BaseSoftness(stock); rgba = new[] { sm[0], sm[1], sm[2], 255 }; }
                        var old = new UxPcTexture(stock);
                        var (_, w, h, fmt) = old.recs[0];
                        bool d5 = UxTex.Fmt(fmt, UxTex.PC_DXT5);
                        if (!d5 && !UxTex.Fmt(fmt, UxTex.PC_DXT1)) throw new UxException(nm + " is not DXT1/DXT5");
                        var cst = new List<object>(); for (int i = 0; i < (d5 ? 4 : 3); i++) cst.Add((long)rgba[i]);
                        if (role == "Custom_DEF" && dl != null && dl.mask != null && o.dirtLook == "nat" && w == G_DL && h == G_DL && !UxCommon.IsFrWorld(lv) && !UxAuthored.IsOpenRun(lv))
                        {   // a national: the base's softness on the dirt, none where the ground does not rut (NatSoftness; a free ride world takes
                            // SOFTNESS_FR_RGB, and a course-heightfield world its course's too, below: its ground is the mesh, the heightfield a token or the course)
                            // an event course rides this branch too (its dirt look is a national's): its asphalt and paved road on the heightfield
                            // must not rut either (UxEvent.IsHard under the texel, the ground layout on the client grid), or the branch's
                            // continue would skip the event rule below and the supermoto's asphalt would rut like dirt
                            bool[] evHard = null;
                            if (UxEvent.Enabled(lv))
                            {
                                var ngs = NatGroundMaps(); short[] mg = ngs.MatOnClient((UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv));
                                var hardM = new bool[ngs.matNames.Length]; for (int k = 0; k < hardM.Length; k++) hardM[k] = UxEvent.IsHard(lv, ngs.matNames[k]);
                                evHard = new bool[G_DL * G_DL];
                                for (int i = 0; i < evHard.Length; i++) { int m = mg[i]; evHard[i] = m >= 0 && m < hardM.Length && hardM[m]; }
                            }
                            var (stex, srec) = NatSoftness(rgba, d5, dl.mask, UxDirtLook.NAT_PROFILES[@base.level].rock, UxDirtLook.NAT_ZONES_ROCK_W(@base.level), eraseMask, coveredMask, hfN, evHard);
                            rep[(nm, "texture")] = stex;
                            filesRec.Set(role, new JObj().Set("asset", nm).Set("constant", cst).Set("hard", srec).Set("size", new List<object> { (long)w, (long)h }).Set("format", d5 ? "DXT5" : "DXT1")
                                .Set("stock_md5", UxBin.Md5(stock)));
                            log("softness: " + rgba[0] + ", " + rgba[1] + ", " + rgba[2] + " (the base's), none on " + srec.Get("hard_texels") + " of " + (long)w * h + " texels (rock "
                                + srec.Get("rock_texels") + ", under the drawn parts " + srec.Get("part_texels") + ", erased " + srec.Get("erased_texels") + ")");
                            continue;
                        }
                        if (role == "Custom_DEF" && lv.disc == "UI_Indoor" && w == h)
                        {   // the loading compound: the base's softness on its dirt, none on the concrete, the supermoto strip, the rocks and the logs
                            var (stex, srec) = CompoundSoftness(rgba, d5, w);
                            rep[(nm, "texture")] = stex;
                            filesRec.Set(role, new JObj().Set("asset", nm).Set("constant", cst).Set("hard", srec).Set("size", new List<object> { (long)w, (long)h }).Set("format", d5 ? "DXT5" : "DXT1")
                                .Set("stock_md5", UxBin.Md5(stock)));
                            log("softness: " + rgba[0] + ", " + rgba[1] + ", " + rgba[2] + " (the base's), none on " + srec.Get("hard_texels") + " of " + (long)w * h + " texels (the compound's hard materials)");
                            continue;
                        }
                        rep[(nm, "texture")] = UxBase.ConstantTexture(rgba, w, h, d5);
                        filesRec.Set(role, new JObj().Set("asset", nm).Set("constant", cst).Set("size", new List<object> { (long)w, (long)h }).Set("format", d5 ? "DXT5" : "DXT1")
                            .Set("stock_md5", UxBin.Md5(stock)));
                        if (role == "Custom_DEF" && (UxCommon.IsFrCourseWorld(lv) || UxCommon.IsFrRutWorld(lv)))
                        {   // a course-heightfield world: the heightfield is there for ruts, the full depth and dig rate on its course (the
                            // deformation's offset and dig rate are bounded by the mask's green: stock NAT_Concord is 255 everywhere). The course
                            // surface (UxCommon.IsFrCourseMaterial under the pixel, the ground layout on the client grid, the TopDown's image grid)
                            // gets SOFTNESS_COURSE; everything else keeps the free ride constant (SOFTNESS_FR_RGB)
                            var ngs = NatGroundMaps(); short[] mg = ngs.MatOnClient((UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv)); int Gs = UxDirtLook.G;
                            var soft = new bool[ngs.matNames.Length]; for (int k = 0; k < soft.Length; k++) soft[k] = UxCommon.IsFrCourseMaterial(lv, ngs.matNames[k]);
                            int ch = d5 ? 4 : 3; var px = new byte[w * h * ch]; long nSoft = 0;
                            for (int r = 0; r < h; r++)
                                for (int c = 0; c < w; c++)
                                {
                                    int m = mg[(int)((long)r * Gs / h) * Gs + (int)((long)c * Gs / w)];
                                    bool on = m >= 0 && m < soft.Length && soft[m];
                                    if (on) nSoft++;
                                    for (int k = 0; k < ch; k++) px[(r * w + c) * ch + k] = (byte)(k == 3 ? rgba[3] : on ? SOFTNESS_COURSE : rgba[k]);
                                }
                            rep[(nm, "texture")] = UxBase.TexBc(new UxImage(px, h, w, ch), d5);
                            ((JObj)filesRec.Get(role)).Set("course", new JObj().Set("value", (long)SOFTNESS_COURSE).Set("pixels", nSoft)
                                .Set("rule", "UxCommon.IsFrCourseMaterial under the pixel: the course takes ruts; the constant elsewhere"));
                        }
                        if (role == "Custom_DEF" && UxEvent.Enabled(lv))
                        {   // an event course (UxEvent): its hard ground (asphalt, paved road) on the heightfield takes no ruts: UxEvent.SOFTNESS_HARD
                            // under the pixel (UxEvent.IsHard, the ground layout on the client grid); the constant elsewhere (the dirt as on a national)
                            var ngs = NatGroundMaps(); short[] mg = ngs.MatOnClient((UxCommon.HfSize(lv) - 1) * UxCommon.HfRes(lv)); int Gs = UxDirtLook.G;
                            var hardM = new bool[ngs.matNames.Length]; var hardNames = new List<object>();
                            for (int k = 0; k < hardM.Length; k++) if (UxEvent.IsHard(lv, ngs.matNames[k])) { hardM[k] = true; hardNames.Add(ngs.matNames[k]); }
                            int ch = d5 ? 4 : 3; var px = new byte[w * h * ch]; long nHard = 0;
                            for (int r = 0; r < h; r++)
                                for (int c = 0; c < w; c++)
                                {
                                    int m = mg[(int)((long)r * Gs / h) * Gs + (int)((long)c * Gs / w)];
                                    bool on = m >= 0 && m < hardM.Length && hardM[m];
                                    if (on) nHard++;
                                    for (int k = 0; k < ch; k++) px[(r * w + c) * ch + k] = (byte)(k == 3 ? rgba[3] : on ? UxEvent.SOFTNESS_HARD : rgba[k]);
                                }
                            rep[(nm, "texture")] = UxBase.TexBc(new UxImage(px, h, w, ch), d5);
                            ((JObj)filesRec.Get(role)).Set("event_hard", new JObj().Set("value", (long)UxEvent.SOFTNESS_HARD).Set("pixels", nHard).Set("of", (long)w * h)
                                .Set("materials", hardNames).Set("rule", "UxEvent.IsHard under the pixel: no ruts on the asphalt; the constant elsewhere"));
                        }
                    }
                if (dl != null)
                {
                    cancel.ThrowIfCancellationRequested();
                    string nm = Role("Custom_CHR_LUM");
                    rep[(nm, "texture")] = UxBase.TexBc(new UxImage(dl.chromlum, G_DL, G_DL, 4), true, true);
                    filesRec.Set("Custom_CHR_LUM", new JObj().Set("asset", nm).Set("generated", "ux_dirtlook stock").Set("md5", UxBin.Md5(dl.chromlum)).Set("size", (long)G_DL)
                        .Set("format", "DXT5").Set("stock_md5", UxBin.Md5(TA.Logical(ts.Get(nm, "texture")))));
                }
                foreach (var kv in rep)
                {
                    var pr = UxTextures.PcLayoutProblems(kv.Value);
                    if (pr.Count > 0) throw new UxException(kv.Key.name + ": layout " + string.Join("; ", pr));
                    if (!TA.Has(kv.Key.name, "texture")) throw new UxException("template has no " + kv.Key.name + " texture to replace");
                }
                if (dl != null) { dl.chromlum = null; dl.ground = null; }      // in their textures now; the mask (zones nat) and the TopDown stay until the zones have run
                var tt = new JObj().Set("Custom_DISP", new JObj().Set("file", paths.Work(lv, tdir + "/hf.npy")).Set("md5", UxBin.Md5(ctx.work.ReadBytes(tdir + "/hf.npy"))).Set("min_ft", mn)
                    .Set("max_ft", mx).Set("size", (long)UxCommon.ShipHfSize(lv)).Set("grid_ft", (long)UxCommon.ShipHfRes(lv)).Set("value", "ft / 2048").Set("mips", "point"));
                foreach (var kv in filesRec.items) tt.Set(kv.Key, kv.Value);
                info.Set("terrain_textures", tt);
                return rep;
            }

            /// base_prune: the base package assets nothing in the written scene needs -> the removal list (UxBase.Closure).
            List<(string name, string type)> BasePrune(UxOrdered<(string name, string type), Item> data, UxOrdered<(string name, string type), byte[]> replacements)
            {
                var sw = Stopwatch.StartNew();
                var by = new Dictionary<(string, string), UxPcAsset>(); var keys = new List<(string name, string type)>();
                foreach (var a in ts.assets) { if (!by.ContainsKey((a.name, a.type))) keys.Add((a.name, a.type)); by[(a.name, a.type)] = a; }
                var all = new List<(string name, string type)>(keys); all.AddRange(data.Keys);
                var index = UxBase.IndexOf(all);
                byte[] Read((string name, string type) k)
                {
                    if (data.TryGet(k, out var it)) return it.data;
                    if (replacements.TryGet(k, out var r)) return r;
                    return TA.Logical(by[k]);
                }
                var entsAll = new List<UxElem>(); foreach (var s in subs) entsAll.AddRange(s.Entities());
                var roots = new List<(string name, string type)>();
                if (!fmx) roots.Add((tslot + UxCommon.TdfSuffix(tslot), "tdf"));
                if (o.baseScripts != "none")
                {
                    foreach (var kv in scriptRen) roots.Add(kv.Key);
                    foreach (string n in @base.policy.implicit_sounds ?? new string[0]) roots.Add((n, "sound"));
                }
                foreach (var r in @base.policy.implicit_roots ?? new (string, string)[0]) if (!roots.Contains(r)) roots.Add(r);
                var types = new HashSet<string>(StringComparer.Ordinal); foreach (var e in entsAll) types.Add(UxPcScene.Ns(e));
                var lit = UxBase.LiteralRoots(types);
                foreach (var k in lit) if (!roots.Contains(k)) roots.Add(k);
                // DESIGN 24.12: a national water's clamped copy leaves the base cube unreferenced, but the object shading takes it by its
                // *ReflectionMap name (the bikes' reflection): keep it
                string wsrc = (Obj(combined.Get("ec_water"))?.Get("reflection") as JObj)?.Get("source") as string ?? "";
                if (UxCommon.PyLower(wsrc).EndsWith("reflectionmap", StringComparison.Ordinal) && !roots.Contains((wsrc, "texture"))) roots.Add((wsrc, "texture"));
                var AS = sh.AnimSets(paths);
                var setRoots = new List<string>(); if (!fmx) foreach (var (set, type) in UxBase.ENGINE_ANIM_SETS) if (type == null || types.Contains(type)) setRoots.Add(set);
                var c = UxBase.Closure(entsAll, roots, index, Read, sh.Globals.Keys, AS.sets, setRoots, sh.SessionAnims);
                var outp = new List<(string name, string type)>();
                var kc = new SortedDictionary<string, long[]>(StringComparer.Ordinal); var rc = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
                long kept = 0, keptStored = 0, removedStored = 0, animsKept = 0;
                foreach (var k in keys)
                {
                    var a = by[k]; string pt = a.PackageName + "/" + k.type;
                    bool gone = !c.kept.Has(k) && !replacements.Has(k);
                    var d = gone ? rc : kc;
                    if (!d.TryGetValue(pt, out var v)) d[pt] = v = new long[2];
                    v[0]++; v[1] += a.Size;
                    if (gone) { outp.Add(k); removedStored += a.Size; } else { kept++; keptStored += a.Size; }
                }
                foreach (var k in c.kept.Keys) if (k.type == "anim" && by.ContainsKey(k)) animsKept++;
                JObj PT(SortedDictionary<string, long[]> d) { var j = new JObj(); foreach (var kv in d) j.Set(kv.Key, new List<object> { kv.Value[0], kv.Value[1] }); return j; }
                var unres = new List<object>(); foreach (var u in c.unresolved) unres.Add(u.name + "." + u.type + " <- " + u.why);
                var globs = new List<string>(); foreach (var g in c.glob) globs.Add(K(g)); globs.Sort(string.CompareOrdinal);
                var expanded = new SortedDictionary<string, List<string>>(StringComparer.Ordinal); foreach (var kv in c.sets) expanded[kv.Key] = kv.Value;
                var expJ = new JObj(); foreach (var kv in expanded) expJ.Set(kv.Key, Strs(kv.Value));
                var nowhere = new List<object>(); foreach (var (member, set) in c.nowhere) nowhere.Add(member + " (set " + set + ")");
                var rootsJ = new List<object>(); foreach (var r in roots) rootsJ.Add(K(r));
                var litJ = new List<object>(); foreach (var r in lit) litJ.Add(K(r));
                info.Set("base_prune", new JObj().Set("rule", CLOSURE_RULE).Set("roots", rootsJ).Set("literal_roots", litJ).Set("base_assets", (long)keys.Count).Set("kept", kept)
                    .Set("removed", (long)outp.Count).Set("kept_stored", keptStored).Set("removed_stored", removedStored).Set("kept_by_package_type", PT(kc))
                    .Set("removed_by_package_type", PT(rc)).Set("unresolved", unres).Set("global_refs", Strs(globs))
                    .Set("animation_sets", new JObj().Set("file", AS.file).Set("md5", AS.md5).Set("engine_sets", Strs(setRoots)).Set("expanded", expJ).Set("members_nowhere", nowhere)
                        .Set("anims_kept", animsKept))
                    .Set("seconds", UxNp.PyRound(sw.Elapsed.TotalSeconds, 1)));
                if (c.unresolved.Count > 0)
                {
                    var six = new List<string>(); foreach (var u in c.unresolved) { if (six.Count == 6) break; six.Add(u.name + "." + u.type); }
                    warnings.Add("base closure: " + c.unresolved.Count + " references resolve nowhere (stock base own): " + PyList(six));
                }
                if (c.nowhere.Count > 0) warnings.Add("base closure: " + c.nowhere.Count + " animation set members in no package or global database");
                return outp;
            }
            const string CLOSURE_RULE = "the assets a set of entities needs, by a name walk (entity Asset elements and string props -> material ->\ntexture / shader, model -> material, bxml -> any type, " +
                "particle / partattr / adv, sound -> soundbnk of the same name\nor <name>_bank00 and the names inside the .sound, anim X -> X_BIKE / X_ATV ...); see ux_base.py";

            // ------------------------------------------------------------------ write
            void Write(string outFolder, List<UxElem> conv, UxOrdered<(string name, string type), Item> data, UxOrdered<(string name, string type), byte[]> replacements)
            {
                var bs = Sub("Base");
                var ver = UxEntities.ChunkVersion(sh.Prototypes);
                int max = UxCommon.Limits.MaxEntitiesPerChunk;
                for (int i = 0; i < conv.Count; i += max)
                {
                    bs.chunks.Add(new UxElem("SceneChunk", null, 0, 0, null, conv.GetRange(i, Math.Min(max, conv.Count - i))));
                    bs.versions.Add(ver);
                }
                if (frExtra.Count > 0)
                {
                    var fr = Sub("FreeRide");
                    for (int i = 0; i < frExtra.Count; i += max)
                    {
                        fr.chunks.Add(new UxElem("SceneChunk", null, 0, 0, null, frExtra.GetRange(i, Math.Min(max, frExtra.Count - i))));
                        fr.versions.Add(ver);
                    }
                }
                if (wpGates != null)
                {   // phase W: the waypoint race's gates, the only entities of <slot>WaypointRace
                    var ws = Sub(UxEvent.WP_SUBSCENE);
                    for (int i = 0; i < wpGates.Count; i += max)
                    {
                        ws.chunks.Add(new UxElem("SceneChunk", null, 0, 0, null, wpGates.GetRange(i, Math.Min(max, wpGates.Count - i))));
                        ws.versions.Add(ver);
                    }
                }
                // P0 (DESIGN 18): every RSData namespace in the core's exact spelling
                var chunks = new List<UxElem>(); foreach (var s in subs) chunks.AddRange(s.chunks);
                var nsc = UxCommon.CanonNamespaces(chunks);
                foreach (var c in chunks)
                    foreach (var x in c.Iter())
                        foreach (var a in x.attrs)
                            if (a.name == "namespace" && a.type == 1 && a.str != null && UxCommon.CanonNamespace(a.str) != a.str) throw new UxException("namespaces still off the core spelling: " + a.str);
                var changedNs = new SortedDictionary<string, long>(StringComparer.Ordinal); foreach (var (oldNs, canon, count) in nsc) changedNs[oldNs + " -> " + canon] = count;
                var changedJ = new JObj(); foreach (var kv in changedNs) changedJ.Set(kv.Key, kv.Value);
                var et = new SortedDictionary<string, long>(StringComparer.Ordinal);
                foreach (var s in subs) foreach (var e in s.Entities()) { string t = UxPcScene.Ns(e); et[t] = (et.TryGetValue(t, out long n) ? n : 0) + 1; }
                var etJ = new JObj(); foreach (var kv in et) etJ.Set(kv.Key, kv.Value);
                info.Set("namespaces", new JObj().Set("table", "ux_common.RSDATA_CORE_TYPES (Open Reflex core/game/build_scene.c g_types)").Set("changed", changedJ).Set("entity_types", etJ));
                // orphans (DESIGN 18): the stock base holds none of the candidates
                foreach (var k in ORPHAN_CANDIDATES) if (TA.Has(k)) throw new UxException("a base with " + K(k) + " is not ported (orphan drop)");
                info.Set("orphans", new JObj().Set("option", "drop").Set("removed", new List<object>()).Set("kept", new JObj()).Set("scanned", null));
                if (UxCommon.IsFmxWorld(lv))
                {   // UNTAMED_FMX_OUTDOOR.md section 7: no collision outside the ridable square, none lost inside it
                    byte[] ReadAny(string n, string t)
                    {
                        if (replacements != null && replacements.TryGet((n, t), out byte[] rb) && rb != null) return rb;
                        if (data.TryGet((n, t), out Item it)) return it.data;
                        var ta = TA.Clash(n, t);
                        return ta != null ? TA.Logical(ta) : null;
                    }
                    var rp = new List<string>();
                    var levelDoc = ctx.work.ReadJsonObj(UxJson.Get(edoc, "source", "level_json") as string ?? "level.json");
                    ridableRec = UxNational.RidableCheck(lv, subs, ReadAny, levelDoc, edoc, new HashSet<long>(UxTrackOptions.IdsOf(o.renderOnly)), rp, slot + "-fmxreset");
                    var rc = Obj(ridableRec.Get("collision")); var rf = Obj(ridableRec.Get("far_scenery")); var rk = Obj(ridableRec.Get("kept_collision"));
                    log("ridable check: " + rc.Get("entities") + " entities with collision (" + rc.Get("inside") + " inside, " + rc.Get("crossing_edge") + " crossing the edge, at most " +
                        rc.Get("max_past_edge_ft") + " ft past it), far scenery " + rf.Get("drawn") + " drawn without collision (at most " + rf.Get("max_reach_into_square_ft") +
                        " ft into the square), kept collision " + rk.Get("with_collision") + " of " + rk.Get("untamed_entities") + " (" + rk.Get("render_only") + " render-only, " +
                        rk.Get("left_out") + " left out)" + (ridableRec.Get("bounds") is JObj rbj ? ", reset region " + rbj.Get("triangles") + " triangles, " + rbj.Get("in_reset_render_only") +
                        " entities inside it drawn without collision" : ""));
                    if (rp.Count > 0) throw new UxException(rp.Count + " ridable-area problem(s): " + string.Join("; ", rp.GetRange(0, Math.Min(8, rp.Count))));
                }
                // tools-stockbase: scenario script names + package = what the scene needs
                scriptRen = o.baseScripts != "none" ? UxBase.ScriptRenames(@base, ts, slot, UxBase.ScriptKinds(@base, o.baseScripts), UxCommon.IsSupercrossCourse(lv) ? "SX" : null) : new UxOrdered<(string, string), string>();
                var removals = BasePrune(data, replacements);
                var dbRename = new Dictionary<string, string>(StringComparer.Ordinal);
                var renMap = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in rename) { dbRename[kv.Key] = kv.Value; renMap[kv.Key] = kv.Value; }
                var renamedJ = new JObj();
                foreach (var kv in scriptRen) { dbRename[kv.Key.name] = kv.Value; renamedJ.Set(K(kv.Key), kv.Value); }
                info.Set("base_scripts", new JObj().Set("option", o.baseScripts).Set("kinds", Strs(UxBase.ScriptKinds(@base, o.baseScripts))).Set("renamed", renamedJ)
                    .Set("track_part", UxBase.IntroTrackPart(slot)).Set("rule", "core anim_scenario_intro.c:854-938 (<series>_<track>_<kind>; unlisted level: 5 chars after the first _)"));
                int nrenScene = RenameScene(subs, renMap);
                // ---- the files (build form: attr flags 0), then the release form (UxPackage)
                Directory.CreateDirectory(outFolder);
                foreach (string f in Directory.GetFiles(outFolder, "*.dx9.*"))
                    if (!Path.GetFileName(f).StartsWith(slot + ".", StringComparison.Ordinal)) throw new UxException("output folder already holds another slot set: " + Path.GetFileName(f));
                if (UxFrSound.Enabled(lv))
                {   // plan-option3 part E: the world's sounds beside the four files (UxPackage lists it in sha256.txt); a stale one goes
                    string sp = Path.Combine(outFolder, UxFrSound.FILE);
                    if (frSoundFile != null) File.WriteAllBytes(sp, frSoundFile); else if (File.Exists(sp)) File.Delete(sp);
                }
                var adds = new List<(string name, string type, byte[] data)>(); foreach (var kv in data) adds.Add((kv.Key.name, kv.Key.type, kv.Value.data));
                var repl = new Dictionary<(string, string), byte[]>(); foreach (var kv in replacements) repl[kv.Key] = kv.Value;
                string pkgPath = Path.Combine(outFolder, UxCommon.SlotFileName(slot, "package")), tmp = pkgPath + ".tmp";
                byte[] dbBytes; int nrenDb; long logical; int nAssets;
                var coreRaw = o.lzxCoreSafe ? new List<string>() : null;
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                    (dbBytes, nrenDb, logical, nAssets) = RebuildDatabase(ts, TA, repl, adds, tslot + "Base", dbRename, removals, fs, o.packing, o.threads, cancel, coreRaw);
                if (coreRaw != null)
                {   // --lzx-core-safe (DESIGN 24.60): UxLzxEncoder's chunks all decode, so raw_chunks is empty here (the reference's XMem bytes: one)
                    info.Set("lzx_core_safe", new JObj().Set("raw_chunks", Strs(coreRaw)).Set("rule", "chunks uxlzx (= core fmt_lzx) cannot decode to the source bytes are stored raw (DESIGN 24.60)"));
                    log("LZX core-safe: " + coreRaw.Count + " chunk(s) stored raw " + PyList(coreRaw));
                }
                if (File.Exists(pkgPath)) File.Delete(pkgPath);
                File.Move(tmp, pkgPath);
                var before = new List<string>(levelBxml.strings);
                levelBxml.ReplaceStrings(renMap);
                int nrenLv = 0; for (int i = 0; i < before.Count; i++) if (before[i] != levelBxml.strings[i]) nrenLv++;
                byte[] lvBytes = levelBxml.ToBytes();
                byte[] sceneBytes = UxPcScene.Save(subs);
                var map = new JObj(); foreach (var kv in rename) map.Set(kv.Key, kv.Value);
                info.Set("rename", new JObj().Set("map", map).Set("changed", new JObj().Set("level", (long)nrenLv).Set("database", (long)nrenDb).Set("scene", (long)nrenScene)));
                result.logicalBytes = logical; result.assets = nAssets; result.packageBytes = new FileInfo(pkgPath).Length;
                // ---- ux_package: stock attr flags, mod.ini, preview.png, sha256.txt
                Step(0.97f, "packaging");
                var sw = Stopwatch.StartNew();
                // the picture: a free ride world's is Untamed's own free ride location picture (UxPackage.FreeRidePicture), every other
                // track's the top-down ground bake
                byte[] picture = UxPackage.FreeRidePicture(disc, lv, cancel);
                if (picture != null) log("preview: Untamed's " + UxPackage.FreeRideIcon(lv) + " (" + UxPackage.ICON_DATABASE + ")");
                else if (UxPackage.FreeRideIcon(lv) != null) log("preview: " + UxPackage.FreeRideIcon(lv) + " is not on the disc; the top-down ground bake instead");
                picture ??= ctx.work.ReadBytes(dirs["terrain"] + "/" + (UxJson.Get(sources.terrain, "ground", "default_topdown") as string ?? "topdown_occ.png"));
                var files = UxPackage.Write(outFolder, slot, lv, dbBytes, lvBytes, sceneBytes, picture, o.author, o.date, o.check, fmx ? "freeride" : UxEvent.Waypoint(lv) ? "waypoint" : UxCommon.IsSupercrossCourse(lv) ? "supercross" : UxCommon.IsNat(lv) ? "national" : "supercross");      // (phase W: mod.ini kind waypoint)
                result.steps.Add(new KeyValuePair<string, double>("package", sw.Elapsed.TotalSeconds));
                result.folder = outFolder; result.slot = slot;
                var md5 = new JObj(); var bytes = new JObj();
                foreach (var f in files) result.files.Add(f);
                foreach (string k in UxCommon.SlotFileKinds)
                {
                    string p = Path.Combine(outFolder, UxCommon.SlotFileName(slot, k));
                    md5.Set(k, UxBin.Md5File(p)); bytes.Set(k, new FileInfo(p).Length);
                }
                info.Set("output", new JObj().Set("slot", slot).Set("form", "release (stock attr flags)").Set("md5", md5).Set("bytes", bytes).Set("packing", o.packing)
                    .Set("logical_bytes", logical).Set("assets", (long)nAssets));
            }

            // ------------------------------------------------------------------ build_info
            JObj BuildInfo()
            {
                var bi = new JObj().Set("schema", SCHEMA).Set("tool", TOOL).Set("port", PORT);
                bi.Set("level", UxCommon.LevelKey(lv)).Set("short", lv.shortName).Set("kind", "sx").Set("slot", (long)o.slot).Set("slot_name", slot).Set("variant", "");
                bi.Set("template", @base.Folder(paths)).Set("base", @base.Record(paths)).Set("y_lift", UxCommon.YLift(lv));
                bi.Set("options", o.Record(lv));
                var rn = new JObj();
                var S = sources;
                if (S.texture_renames != null && S.texture_renames.Count > 0) { var t = new JObj(); foreach (var kv in S.texture_renames) t.Set(kv.Key, kv.Value); rn.Set("texture", t); }
                foreach (var kv in renames)
                {
                    if (!(rn.Get(kv.Key.type) is JObj t)) rn.Set(kv.Key.type, t = new JObj());
                    t.Set(kv.Key.name, kv.Value);
                }
                var matRen = new JObj();
                foreach (var kv in S.material_entries) if (kv.Value.Get("asset") is string a && a.Length > 0 && a != kv.Key) matRen.Set(kv.Key, a);
                if (matRen.items.Count > 0)
                {
                    if (!(rn.Get("material") is JObj t)) rn.Set("material", t = new JObj());
                    foreach (var kv in matRen.items) t.Set(kv.Key, kv.Value);
                }
                bi.Set("renames", rn);
                var sd = new JObj(); foreach (var kv in dirs) sd.Set(kv.Key, paths.Work(lv, kv.Value.Length == 0 ? null : kv.Value));
                bi.Set("stage_dirs", sd).Set("stages", stageRecord);
                var sm = new JObj();
                foreach (var (k, rel) in new[] { ("level", "level.json"), ("level_fr", "level_fr.json"), ("meshes", dirs["meshes"] + "/meshes.json"), ("terrain", dirs["terrain"] + "/terrain.json"),
                    ("hf", dirs["terrain"] + "/hf.npy"), ("collision", dirs["collision"] + "/collision.json"), ("materials", dirs["materials"] + "/materials.json"),
                    ("textures", dirs["textures"] + "/textures.json") })
                    sm.Set(k, new JObj().Set("path", paths.Work(lv, rel)).Set("md5", ctx.work.Exists(rel) ? UxBin.Md5(ctx.work.ReadBytes(rel)) : null));
                bi.Set("source_md5s", sm);
                var counts = Obj(edoc.Get("counts")) ?? new JObj();
                long nBase = 0; foreach (object s in UxJson.Arr(edoc.Get("entities"))) if (Obj(s)?.Get("subscene") as string == "Base") nBase++;
                bi.Set("counts", new JObj().Set("entities", new JObj().Set("converted", nBase).Set("by_type", counts.Get("by_type")).Set("by_role", counts.Get("by_role"))
                    .Set("removed_by_options", counts.Get("removed_by_options"))).Set("assets", assetRecord.Get("added")).Set("asset_bytes", assetRecord.Get("added_bytes")));
                if (edoc.Get("freeride_ridable_walls") is List<object> frw)
                {   // a mesh-ground free ride world: which standing objects the wheels ride without lying on the ground mesh, and which stayed walls
                    var rode = new List<object>();
                    object rco = edoc.Get("ridable_collision");
                    if (rco is JObj rc) { foreach (var kv in rc.items) if (Obj(kv.Value)?.Get("rule") != null) rode.Add(kv.Value); }
                    else if (rco is SortedDictionary<long, JObj> rd) { foreach (var kv in rd) if (kv.Value.Get("rule") != null) rode.Add(new JObj().Set("id", kv.Key).Set("name", kv.Value.Get("name")).Set("up_area_ft2", kv.Value.Get("up_area_ft2")).Set("up_share", kv.Value.Get("up_share"))); }
                    bi.Set("freeride_ridable", new JObj().Set("up_share_min", UxEntities.FR_RIDE_UP_SHARE).Set("ridden", rode).Set("walls", frw));
                }
                var warn = edoc.Get("warnings") as List<object> ?? new List<object>();
                bi.Set("entities", new JObj().Set("options", edoc.Get("options")).Set("distance_fog", edoc.Get("distance_fog")).Set("freeride", edoc.Get("freeride"))
                    .Set("warnings", warn.Count > 50 ? warn.GetRange(0, 50) : warn));
                var tdf = Obj(race?.Get("tdf")) ?? new JObj(); var gate = Obj(race?.Get("gate")) ?? new JObj();
                if (race != null)
                {
                    var tdfRec = new JObj(); foreach (string k in new[] { "asset", "mode", "sx_flags", "source", "source_md5" }) if (tdf.Has(k)) tdfRec.Set(k, tdf.Get(k));
                    var gateRec = new JObj();
                    foreach (string k in new[] { "gatestart_on_chute_dirt", "gatestart_in_corridor", "lap_crosses_gatestart_line", "template_gatestart_on_chute_dirt", "template_gatestart_in_corridor",
                        "node_patch", "startgate_collision", "startgate_collision_trim", "gate_patch_option", "dropgate_materials", "startgate_visual" }) gateRec.Set(k, gate.Get(k));
                    bi.Set("race", new JObj().Set("tdf", tdfRec).Set("tdf_facts", tdf.Get("facts")).Set("gate", gateRec).Set("y_lift", race.Get("y_lift")).Set("checks", race.Get("checks"))
                        .Set("warnings", race.Get("warnings")));
                }
                var assets = new JObj(); foreach (var kv in assetRecord.items) if (kv.Key != "list") assets.Set(kv.Key, kv.Value);
                bi.Set("assets", assets);
                bi.Set("assembly", info);
                bi.Set("zones", info.Get("zones"));
                // ---- DESIGN 18 rollout record
                var zr = new JObj(); foreach (string k in new[] { "mode", "replaced", "cells_changed" }) zr.Set(k, Obj(info.Get("zones"))?.Get(k));
                var lp = Obj(info.Get("lappacing"));
                var dn = Obj(tdf.Get("deck_norespawn"));
                JObj dnRec = null;
                if (dn != null)
                {
                    dnRec = new JObj();
                    foreach (var kv in dn.items) if (Array.IndexOf(new[] { "option", "threshold_ft", "changed", "md5_before", "md5_after", "mesh_tris", "engine" }, kv.Key) >= 0) dnRec.Set(kv.Key, kv.Value);
                    if (dnRec.items.Count == 0) dnRec = null;
                }
                var dnNodes = new List<object>();
                if (dn?.Get("nodes") is List<object> nl) foreach (object r in nl) if (r is JObj rj && UxEntities.Py.Truthy(rj.Get("changed"))) dnNodes.Add("S" + I(UxJson.Int(rj.Get("section"))) + " n" + I(UxJson.Int(rj.Get("node"))));
                var gen = new List<string>();
                if (S.materials?.Get("generated_textures") is JObj gt) foreach (var kv in gt.items) if (kv.Value is JObj gv && UxEntities.Py.Truthy(gv.Get("recipe"))) gen.Add(kv.Key);
                gen.Sort(string.CompareOrdinal);
                var orph = new List<object>();
                var ro = new JObj().Set("namespaces", Obj(info.Get("namespaces"))?.Get("changed")).Set("zones", zr).Set("cameraflash", Obj(info.Get("cameraflash"))?.Get("added"))
                    .Set("orphans_removed", orph).Set("lappacing", lp != null && UxEntities.Py.Truthy(lp.Get("included")) ? lp.Get("asset") : null).Set("lappacing_option", o.lappacing)
                    .Set("entities", counts.Get("rollout")).Set("entities_removed", counts.Get("removed_by_options"))
                    .Set("entities_not_in_base", edoc.Get("rollout_removed") ?? new List<object>()).Set("entities_moved", edoc.Get("rollout_moved") ?? new List<object>())
                    .Set("deck_norespawn", dnRec).Set("deck_norespawn_nodes", dnNodes).Set("fr_clearance", o.frClearance).Set("buried", o.buried).Set("occ_map", o.occMap)
                    .Set("mipfilter", o.mipfilter).Set("composite", o.composite).Set("literal_albedo", o.literalAlbedo).Set("alpha_source", o.alphaSource).Set("diffuse_pick", o.diffusePick)
                    .Set("pop_clip", o.popClip).Set("rigid_models", o.rigidModels).Set("generated_textures", Strs(gen)).Set("tdf_line_padding", tdf.Get("line_padding"))
                    .Set("legacy_defaults", false);
                var dgm = Obj(gate.Get("dropgate_materials"));
                ro.Set("dropgate_materials", new JObj().Set("option", o.dropgateMaterials).Set("written", dgm?.Get("written")).Set("superseded_by", dgm?.Get("superseded_by")));
                ro.Set("startgate_visual", o.startgateVisual);
                var sg = new JObj().Set("option", o.splitGate);
                if (splitgate != null)
                    foreach (string k in new[] { "entity_ids", "untamed_dropgate", "untamed_startinggate", "dropgate_model", "base_model", "dropgate_props", "base_entity", "materials",
                        "materials_manifest", "assets", "assets_in_package", "tool_md5", "level_json_md5" }) sg.Set(k, splitgate.Get(k));
                ro.Set("split_gate", sg);
                ro.Set("base_option", "stock");
                ro.Set("tuff", combined.Get("tuff") ?? new JObj().Set("option", o.bales));
                ro.Set("ec_water", combined.Get("ec_water") ?? new JObj().Set("option", o.ecWater));
                ro.Set("screens", combined.Get("screens") ?? new JObj().Set("option", o.screens));
                ro.Set("massive_ads", combined.Get("massive_ads") ?? new JObj().Set("option", o.massiveAds));
                ro.Set("combined_assets", info.Get("combined_assets"));
                // DESIGN 24 (nationals only): backdrop, forest (24.9), flagger (24.14), level env (24.55, M8), reseat (24.18), prop moves (24.22)
                if (combined.Get("backdrop") != null) ro.Set("backdrop", combined.Get("backdrop"));
                if (combined.Get("forest") != null) ro.Set("forest", combined.Get("forest"));
                if (combined.Get("flagger") != null) ro.Set("flagger", combined.Get("flagger"));
                if (info.Get("level_env") != null) ro.Set("level_env", info.Get("level_env"));
                if (reseatRec != null && reseatRec.items.Count > 0) ro.Set("reseat_on_ground", reseatRec);
                if (propMoveRec != null && propMoveRec.Count > 0)
                {
                    var pm = new JObj(); foreach (var kv in propMoveRec) pm.Set(I(kv.Key), Nums(kv.Value));
                    ro.Set("prop_move", pm);
                }
                if (o.renderOnly.Length > 0) { var l = new List<object>(); foreach (long id in UxTrackOptions.IdsOf(o.renderOnly)) l.Add(id); ro.Set("render_only", l); }
                if (race?.Get("ai_tuning") != null) ro.Set("ai_tuning", race.Get("ai_tuning"));             // DESIGN 24.17
                if (UxCommon.IsNat(lv))                                                     // DESIGN 24 record
                {
                    var (sdx, sdz) = UxCommon.SrcShift(lv);
                    var skip = new List<object>(); foreach (string s in o.massiveAdsSkip ?? new string[0]) skip.Add(s);
                    var unl = new List<object>(); foreach (int s in o.tdfUnlinkSections ?? new int[0]) unl.Add((long)s);
                    ro.Set("national", new JObj().Set("slot", slot).Set("tdf_suffix", UxCommon.RaceTdfSuffix(lv, slot)).Set("hf", UxCommon.LevelHfRow(lv).AsDict())
                        .Set("src_shift", new List<object> { sdx, sdz }).Set("base_level", o.baseLevel).Set("backdrop", o.backdrop).Set("massive_ads_skip", skip)
                        .Set("tdf_unlink_sections", unl));
                }
                if (fmx)                                                               // FREESTYLE.md record
                    ro.Set("freestyle", new JObj().Set("slot", slot).Set("kind", "freeride (Beta_Fmx: Open Reflex FREE RIDE only)").Set("base_kit", "freeride")
                        .Set("race_kit", null).Set("ramps", freestyle));
                if (UxCommon.IsFmxWorld(lv))                                           // the freestyle world record (UNTAMED_FMX_OUTDOOR.md)
                {
                    var (sdx, sdz) = UxCommon.SrcShift(lv); var (fdx, fdz) = UxCommon.FrameDelta(lv);
                    var skip = new List<object>(); foreach (string s in o.massiveAdsSkip ?? new string[0]) skip.Add(s);
                    ro.Set("freestyle_world", new JObj().Set("level_key", UxCommon.LevelKey(lv)).Set("national", UxCommon.Level(lv.disc).shortName)
                        .Set("hf", UxCommon.LevelHfRow(lv).AsDict()).Set("src_shift", new List<object> { sdx, sdz }).Set("frame_delta_from_national", new List<object> { fdx, fdz })
                        .Set("y_lift", UxCommon.YLift(lv)).Set("base_level", o.baseLevel).Set("backdrop", o.backdrop).Set("massive_ads_skip", skip)
                        .Set("scenery_half_ft", UxLevel.FMXW_SCENERY_HALF_FT).Set("ridable", ridableRec));
                }
                var dlr = new JObj().Set("option", o.dirtLook);                           // dirt-look round (DESIGN 23.10)
                if (info.Get("dirt_look") is JObj dlj) foreach (var kv in dlj.items) dlr.Set(kv.Key, kv.Value);
                ro.Set("dirt_look", dlr);
                if (o.baleEdgeClear != 0 || o.baleReseat != 0)
                {
                    var bec = Obj(tdf.Get("bale_edge_clear")) ?? new JObj();
                    var bales = new List<object>(); if (bec.Get("bales") is List<object> bl) foreach (object x in bl) bales.Add(Obj(x).Get("id"));
                    var nodes = new List<object>();
                    if (bec.Get("nodes") is List<object> nn)
                        foreach (object x in nn)
                        {
                            var n = Obj(x);
                            nodes.Add("S" + I(UxJson.Int(n.Get("section"))) + " n" + I(UxJson.Int(n.Get("node"))) + " e" + I(UxJson.Int(n.Get("side"))) + " -" + UxImaging.PyFixed(UxJson.Num(n.Get("trim_ft")), 2) + " ft");
                        }
                    ro.Set("bale_edge_clear", new JObj().Set("option", o.baleEdgeClear).Set("bales", bales).Set("nodes", nodes).Set("min_clearance_ft", bec.Get("min_clearance_ft"))
                        .Set("md5_before", bec.Get("md5_before")).Set("md5_after", bec.Get("md5_after")).Set("problems", bec.Get("problems") ?? new List<object>()));
                    var reseated = new List<object>();
                    if (edoc.Get("rollout_moved") is List<object> rm) foreach (object x in rm) if (Obj(x)?.Get("option") as string == "bale-reseat") reseated.Add(Obj(x).Get("untamed_id"));
                    ro.Set("bale_reseat", new JObj().Set("option", o.baleReseat).Set("bales", reseated));
                }
                bi.Set("rollout", ro);
                bi.Set("problems", problems).Set("warnings", warnings);
                return bi;
            }
        }
    }
}
