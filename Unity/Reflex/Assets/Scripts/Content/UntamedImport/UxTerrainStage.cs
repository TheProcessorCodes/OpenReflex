// MX vs ATV Untamed converter, stage S6 "terrain": the port of untamed/tools/ux_terrain.py (the reference; its doc comment describes the
// rules). Untamed .terrain / .trncol -> the Reflex heightfield (+ the level's lift), the excluded terrain as mesh parts, the ground
// textures. Reads level.json from the work store and the level's assets from the disc; writes below terrain/ what Python writes below
// work/<Level>/terrain/:
//   hf.npy, footprint.npy, excluded_tris.npy, hf_preview.png, topdown_base.png, topdown_occ.png, topdown_shadow.png, detailmask.png,
//   base.png, dirt_r.png, dirt_g.png, dirt_b.png, textures/UXT_<short>_Dirt*.texture, parts/UXT_<short>_<ix>_<iz>.{surface,model,collis},
//   material_requests.json, terrain.json
// Not ported: contact_sheet.png (Norton and Fairview: a review sheet built from a research picture that is not on the disc, with
// FreeType text; terrain.json 'files' therefore has no contact_sheet.png entry), --lift / --check / --selftest (command line
// reports), the log file. The folder is not emptied first (as in Python): readers take the file list from terrain.json.
// Arithmetic follows numpy's dtypes operation by operation (core/plan/UNTAMED_CONVERT.md, "numpy rules"); every output was compared
// with the reference: all files are byte-identical on the 12 levels, terrain.json is equal as a document
// except for source.tool_md5 / source.uxterrain_md5 (the md5 of Python's own sources) and one in-principle deviation:
// np.linalg.lstsq goes through LAPACK (dgelsd), whose rounding noise (about 1e-18 where the exact coefficient is 0) cannot be
// reproduced; it is solved here by a Householder QR + Jacobi SVD least squares. The fits feed the choice of planar maps (2e-5
// tolerances), thresholds and values rounded to 8 decimals: the only visible effect is the sign of such a zero (0.0 / -0.0) in
// ground.uv_sets_per_material.*.coef (17 values on 4 levels, in UV sets that are constant).
// Nationals (DESIGN 24, core/plan/UNTAMED_NATIONALS.md M3): the grid is per run (Grid: HF 2048 / 4096 px at 1 ft centred on the origin,
// the 2048 px TopDown at size / 2048 ft per px; every stadium keeps 1024 / -512 / 512 / 0.5), the level is moved and its trncol cropped
// (UxNational.ShiftCropTerrain) and the checks sample only triangles inside the square (UxNational.InnerMask); the nat rows of EXCLUDE,
// NAT_ROCK_PARTS, EDGE_ANYWHERE, the low-layer boxes (UxCommon.LowLayerBoxes), the national lift term (LIFT_RULE_NAT), the 'national'
// block and the Untamed ground layout (NatGround: what Python saves as nat_ground.npz; no npz is written: terrain/nat_ground/ holds mat and
// the mask / macro on the client grid for the build, UxNatGroundMaps, and keepNatGround returns the full arrays). The lap of the
// ruts test is read from the unshifted tdf, as Python does (on a national it misses the grid: scipy's phantom-feature distances).
// The eight 2048 nationals (Sutherlin, Clearwater, Kittery, Lakewood, Crawley A / B, Greenfield, Del Sol): every file byte-identical to
// the nationals reference and the nat ground arrays bit-identical (Clearwater's mask derived from the colour map included); terrain.json
// differs only by the lstsq deviation above (0 to 10 zero coefficients of the other sign per level). The same holds for the four 4096
// nationals (Copper Valley, Pine Lakes, Split Oak A / B; core/plan/UNTAMED_NATIONALS.md M4), with every 2048 px TopDown and detail mask
// at 2 ft per px.
// Memory (M4): a 4096 float64 grid is 134 MB. The heightfield works in a few reused grids (BuildHeightfield), the map test keeps one
// reference whole, rebuilds the others band by band and takes every mean and std node by node, with no full-size sample array
// (MapReferences, ChooseMaps), the national ground arrays are made in row bands (NatGround), and with UxTerrainOptions.collect each
// step starts from a collected heap: as the importer runs it (keepNatGround false) the peak working set of a 4096 level is 0.86 to
// 0.92 GB on Unity's 64-bit Boehm Mono (0.89 to 1.05 GB on .NET 8); keeping the national ground arrays adds 0.23 to 0.58 GB
// (Python: 5.8 to 7.5 GB).
// "System only": no UnityEngine, no unsafe code.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// The options of ux_terrain.build (ux_build_track passes occ_map; every current build uses the defaults).
    public sealed class UxTerrainOptions
    {
        /// --occ-map: "contact" (default: the object-contact test picks the planar map of occ / shadow textures) or "layout".
        public string occ_map = "contact";
        /// --dirt-tint R G B: null = the level's shader literal, else the default (111, 87, 66).
        public int[] dirt_tint;
        /// --no-write: build the heightfield and the manifest's first half only, write nothing.
        public bool write = true;
        /// terrain.json source.tool_md5 / source.uxterrain_md5: Python writes the md5 of its own source files there; the port names itself.
        public string tool_md5 = "port:UxTerrainStage.cs/1", uxterrain_md5 = "port:UxTerrain.cs/1";
        /// Worker threads for the row-parallel loops (0 = Environment.ProcessorCount). The output does not depend on it.
        public int jobs = 0;
        /// GC.Collect() at each step of the stage (the track builder passes its own collect option): the steps leave their full-size
        /// working grids behind (134 MB each at 4096 px), so collecting there keeps the peak near the live data. The output does not depend on it.
        public bool collect;
    }

    /// A national's Untamed ground layout on the HF pixel grid (ux_terrain.nat_ground, DESIGN 24): what Python saves as
    /// terrain/nat_ground.npz, kept in memory for the national ground look. Row 0 = +Z, column 0 = -X, as hf.npy.
    public sealed class UxNatGround
    {
        public int size;
        /// (size, size) int16: the render material index of the top kept trncol triangle, -1 none.
        public short[] mat;
        /// (size, size, 3) float32, or null when the level has no such texture: mask = the 'mask' role texture (R = grass; Clearwater:
        /// derived from the macro's luminance), macro = the 'base' role colour map.
        public float[] mask, macro;
        /// The terrain MaterialList (mat_names).
        public string[] matNames;
    }

    /// The national ground arrays the build reads after the stages (M7 of UNTAMED_NATIONALS.md): the national ground look and zones
    /// (UxDirtLook.NatLook / NatZones, through on_client) and the forest's groove points (UxForest, the whole mat grid). The terrain
    /// stage writes them to the work store (terrain/nat_ground/, deterministic .npy files; Python's nat_ground.npz carries zip time
    /// stamps), so a reused terrain stage or another process can read them and nothing is held in memory across the stages:
    ///   mat.npy           int16 (size, size): nat_ground.npz 'mat' (np.save bytes of the same array)
    ///   mask_client.npy   float32 (2048, 2048, 3): on_client(nat_ground.npz 'mask', size - 1), when the level has the mask
    ///   macro_client.npy  float32 (2048, 2048, 3): on_client(nat_ground.npz 'macro', size - 1), when the level has the colour map
    /// Every reader of the npz takes mask / macro through on_client with S = size - 1, so the client grid is all it needs (2048 x 2048
    /// x 3 at 4096 px instead of 4096 x 4096 x 3: 100 MB less to keep and read).
    public sealed class UxNatGroundMaps
    {
        public const string DIR = "nat_ground";
        public int size;
        /// (size, size) int16, -1 none. Row 0 = +Z, column 0 = -X.
        public short[] mat;
        /// (2048, 2048, 3) float32 on the client grid, or null.
        public float[] maskClient, macroClient;
        public string[] matNames;

        /// Writes the arrays into outdir (the terrain stage folder) / nat_ground/.
        public static void Write(UxWork outdir, int size, short[] mat, float[] maskClient, float[] macroClient)
        {
            UxWork d = outdir.Sub(DIR);
            d.WriteBytes("mat.npy", UxImaging.NpyInt16(mat, size, size));
            int g = UxDirtLook.G;
            if (maskClient != null) d.WriteBytes("mask_client.npy", UxImaging.NpyFloat32(maskClient, g, g, 3));
            if (macroClient != null) d.WriteBytes("macro_client.npy", UxImaging.NpyFloat32(macroClient, g, g, 3));
        }
        /// Reads them from work tdir / nat_ground/ (tdir: the terrain stage folder); matNames: terrain.json 'materials'. matOnly: mat alone
        /// (maskClient / macroClient stay null; the forest's groove points need nothing else: 100 MB less at 4096 px).
        public static UxNatGroundMaps Read(UxWork work, string tdir, string[] matNames, bool matOnly = false)
        {
            string d = tdir + "/" + DIR + "/";
            if (!work.Exists(d + "mat.npy")) throw new UxException(d + "mat.npy is missing: run the terrain stage again (the national ground arrays)");
            var o = new UxNatGroundMaps { matNames = matNames };
            o.mat = UxImaging.ReadNpyInt16(work.ReadBytes(d + "mat.npy"), out int h, out int w);
            UxBin.Require(h == w, "nat_ground/mat.npy is not square");
            o.size = h;
            if (matOnly) return o;
            int g = UxDirtLook.G;
            if (work.Exists(d + "mask_client.npy")) o.maskClient = UxImaging.ReadNpyFloat32(work.ReadBytes(d + "mask_client.npy"), g, g, 3);
            if (work.Exists(d + "macro_client.npy")) o.macroClient = UxImaging.ReadNpyFloat32(work.ReadBytes(d + "macro_client.npy"), g, g, 3);
            return o;
        }
        /// on_client(mat, S): the material index per client texel (G x G).
        public short[] MatOnClient(double S)
        {
            int g = UxDirtLook.G; int[] ix = UxDirtLook.ClientIndex(size, S);
            var o = new short[g * g];
            for (int r = 0; r < g; r++) for (int c = 0; c < g; c++) o[r * g + c] = mat[ix[r] * size + ix[c]];
            return o;
        }
    }

    public static class UxTerrainStage
    {
        public const string TOOL = "ux_terrain", SCHEMA = "ux_terrain/1";
        const int TD_SIZE = 2048;
        const int DETAIL_SIZE = 1024;
        const double CELL_FT = 128.0;

        /// configure(lv): the grid of one run (DESIGN 24). A stadium or arena keeps the 1024 px HF at 1 ft (x0 -512, z1 512) and the
        /// 2048 px TopDown at 0.5 ft; a national (UxCommon.LevelHf) gets its HF size (2048 or 4096 px at 1 ft) and the 2048 px TopDown at
        /// size / 2048 ft per px. Python keeps these as module globals (HF_SIZE, X0, Z1, TD_RES); the functions below take them as locals
        /// of the same names from Source.g, so concurrent runs of different levels do not share them.
        sealed class Grid
        {
            public readonly int size; public readonly double x0, z1, tdRes;
            /// ft per heightfield sample (HF_RES): 1 on every level but a free ride world (UxCommon.HfRes).
            public readonly double res;
            public Grid(UxLevelRow lv)
            {
                size = UxCommon.HfSize(lv); res = UxCommon.HfRes(lv);
                x0 = -size * res / 2; z1 = size * res / 2;
                tdRes = size * res / TD_SIZE;
            }
        }
        const string COLLISION_ONLY = "collision-only";
        /// FREESTYLE.md: the collision-only ramp faces the ramp entities carry (UxFreestyle reads terrain/carried_tris.npy).
        public const string CARRIED_FILE = "carried_tris.npy";
        const double EDGE_NEAR_FT = 12.0, EDGE_ERR_FT = 0.45; const int EDGE_ROUNDS = 6;
        const double FMX_EDGE_CENTROID_FT = 0.6;              // FREESTYLE.md: = check_coverage's centroid limit
        const double EDGE_BORDER_FT = 3.0, HOLE_MARGIN_FT = 0.10, FILL_BORDER_FT = 8.0, FILL_DROP_FT = 1.0, CLAMP_MARGIN_FT = 0.25, CLAMP_SAFETY_FT = 0.07;
        const int FOOT_RING = 1;
        const double FR_HOLE_FLAT_PX = 2.0, FR_HOLE_SLOPE = 0.5, FR_HOLE_DEEP_FT = 4.0;
        const double UNCLAMP_DARK = 0.08, CLAMP_REACH_FT = 0.1, RUTS_NEAR_FT = 15.0, RUTS_MIN_ENRICH = 1.2, MACRO_K = 0.35;
        const int TINT_MIN_LUM = 70;
        static readonly int[] DEFAULT_TINT = { 111, 87, 66 };
        const double SLIVER_WIDTH_FT = 1.0 / 16, UP_NY = 0.05;
        const int KIND22_MAX_TRIS = 48; const double KIND22_MAX_HALF = 32.0, KIND22_SPLIT_EDGE = 64.0;
        const string RUTS_TEX = "ui_indoor_ruts01";
        /// The loading compound's terrain has textures of its own: its ruts are COMPOUND_RUTS_TEX, its base helper ui_basehelper.
        const string COMPOUND_RUTS_TEX = "ui_ruts";
        /// The ruts texture of a level's terrain (the stadiums' and arenas' ui_indoor_ruts01, the compound's ui_ruts).
        static string RutsTex(UxLevelRow lv) => UxCommon.IsCompoundWorld(lv) ? COMPOUND_RUTS_TEX : RUTS_TEX;
        static readonly string[] BASE_TEX_PREF = { "hp_base_helper", "stadium_side_dirt", RUTS_TEX, "ui_basehelper" };
        static readonly HashSet<string> TILING_SHARED = new HashSet<string>(StringComparer.Ordinal) { "so_grass01", "hp_trdirt1", "ui_indoor_ruts01", "stadium_side_dirt", "hp_base_helper", "bridgeport_tsand", "ec_watertarp", "cottonwoodbark", "lincoln_rock", "stumptop", "ui_indoor_512mask",
            COMPOUND_RUTS_TEX, "ui_basehelper" };
        static readonly Dictionary<string, string[]> EXCLUDE = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "BridgePort_STADIUM", new[] { "Bridgeport_Track_Over" } },
            { "Jefferson_STADIUM", new[] { "Jefferson_SXOver" } },
            { "Wilford_STADIUM", new[] { "Wilford_Track_InOVER" } },
            { "Dyson_STADIUM", new[] { "DysonMM_Tover" } },          // DESIGN 25: Minimoto overpass deck (DysonMM_Under stays HF)
            { "Fairview_STADIUM", new[] { "Fairview_Rocks", "Fairview_Logs", "endurocross_Log_Ends", COLLISION_ONLY } },
            { "Lincoln_STADIUM", new[] { "Lincoln_Rocks", "Lincoln_Logs", "endurocross_Log_Ends", COLLISION_ONLY } },
            // the loading compound's EnduroCross section: its rocks and logs leave the HF as the arenas' do (drawn and collided as terrain
            // parts); its collision-only faces stay the freestyle carriers' (the ramps, the tyre wall), so no COLLISION_ONLY here
            { "UI_Indoor", new[] { "UI_Indoor_Rocks", "UI_Indoor_Logs", "UI_Indoor_LogEnds" } },
            // Clearwater national: the chalk-pit walls (near-vertical, overhangs) miss the 1 ft HF by up to 40 ft; drawn as mesh parts
            { "Clearwater_WORLD", new[] { "CW_Rock_Walls" } },
            // Del Sol national: the DS_Rock01 outcrops / arches miss the 1 ft HF by up to 55 ft; drawn as mesh parts
            { "DelSol_World", new[] { "DS_Rock01" } },
            // Copper Valley national: the inner mesa faces CR_Smooth_MesaIn (overhangs) miss the 1 ft HF by up to 28 ft; drawn as mesh parts
            { "CoyoteRidge_WORLD", new[] { "CR_Smooth_MesaIn" } },
        };
        /// NAT_ROCK_PARTS: national rock materials (not named *rock_wall*) that the DESIGN regex rule also takes as parts.
        static readonly Dictionary<string, string[]> NAT_ROCK_PARTS = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "DelSol_World", new[] { "DS_Rock01" } }, { "CoyoteRidge_WORLD", new[] { "CR_Smooth_MesaIn" } },
        };
        /// EDGE_ANYWHERE: the nationals whose edge test covers every kept up-facing triangle inside the HF square, not only those near an
        /// excluded triangle or the footprint border (steep faces, buried lower lap passes and rock overhangs far from both). Not Sutherlin
        /// or Del Sol; never a stadium.
        static readonly HashSet<string> EDGE_ANYWHERE = new HashSet<string>(StringComparer.Ordinal)
        {
            "Clearwater_WORLD", "CoyoteRidge_WORLD", "Greenfield_WORLD", "Kittery_Point_WORLD", "Lakewood_WORLD", "PineLakes_WORLD", "Crawley_Creek_WORLD", "Split_Oak_WORLD",
        };
        const string LIFT_RULE = "max(10, ceil(1 - lowest drawn kept geometry over an outside pixel, +-0.1 ft reach))";
        /// LIFT_RULE_NAT = LIFT_RULE[:-1] + the national term (the lowest HF terrain height in the square).
        const string LIFT_RULE_NAT = "max(10, ceil(1 - lowest drawn kept geometry over an outside pixel, +-0.1 ft reach), ceil(1 - lowest HF terrain height in the national square))";
        const string NATIONAL_RULE = "DESIGN 24: level moved by src_shift, trncol cropped to triangles reaching the HF square + margin; checks sample triangles centred inside it";
        const string REACH_ONLY = "reach +-0.1 ft only";
        const double OCC_HALF_LO = 2.5, OCC_HALF_HI = 40.0, OCC_REACH_FT = 430.0, OCC_RING_FT = 6.0, OCC_SWITCH_A = 0.95, OCC_SWITCH_B = 0.95, OCC_SWITCH_C = 0.05;
        const RegexOptions RX = RegexOptions.CultureInvariant;

        static readonly double[] BS =
        {
            1, 0, 0, 0, 1, 0, 0, 0, 1, .5, .5, 0, 0, .5, .5, .5, 0, .5, 1.0 / 3, 1.0 / 3, 1.0 / 3,
            .75, .25, 0, .25, .75, 0, 0, .75, .25, 0, .25, .75, .25, 0, .75, .75, 0, .25,
            2.0 / 3, 1.0 / 6, 1.0 / 6, 1.0 / 6, 2.0 / 3, 1.0 / 6, 1.0 / 6, 1.0 / 6, 2.0 / 3,
        };

        static List<object> L(params object[] xs) => new List<object>(xs);
        static string Lower(string s) => UxCommon.PyLower(s);
        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        static string Inv(long v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        /// '%g' for the numbers the messages print (lifts, margins).
        static string G(double v) => v == Math.Floor(v) && Math.Abs(v) < 1e15 ? Inv((long)v) : PyFormat.Repr(v);

        // ===================================================================================================== rasteriser
        /// raster(V, F, x0, z1, res, H, W, mode): the pixel-centre rasteriser on an XZ grid (row 0 = +Z edge). max = the highest surface
        /// (ties: the lowest triangle index), else the lowest. F null = a triangle soup (V holds 9 values per triangle).
        /// val: NaN = empty; tri: -1 = empty.
        internal static void Raster(double[] V, int[] F, int nt, double x0, double z1, double res, int H, int W, bool max, out double[] val, out int[] tri)
            => Raster(V, F, nt, x0, z1, res, 0, H, W, max, out val, out tri);
        /// The rows row0 .. row0 + nrows - 1 of that raster only (val / tri hold those rows; every pixel as the whole raster has it).
        static void Raster(double[] V, int[] F, int nt, double x0, double z1, double res, int row0, int nrows, int W, bool max, out double[] val, out int[] tri)
        {
            val = new double[nrows * W]; tri = new int[nrows * W];
            RasterInto(V, F, nt, x0, z1, res, row0, nrows, W, max, val, tri);
        }
        /// The same into the caller's arrays (the first nrows * W values are overwritten); tr null: the triangle per pixel is not wanted.
        static void RasterInto(double[] V, int[] F, int nt, double x0, double z1, double res, int row0, int nrows, int W, bool max, double[] v, int[] tr, int at = 0)
        {
            int n = nrows * W;
            double init = max ? double.NegativeInfinity : double.PositiveInfinity;
            for (int i = at; i < at + n; i++) v[i] = init;
            if (tr != null) for (int i = at; i < at + n; i++) tr[i] = -1;
            for (int t = 0; t < nt; t++)
            {
                int ia, ib, ic;
                if (F == null) { ia = 9 * t; ib = ia + 3; ic = ia + 6; } else { ia = 3 * F[3 * t]; ib = 3 * F[3 * t + 1]; ic = 3 * F[3 * t + 2]; }
                double ax = V[ia], ay = V[ia + 1], az = V[ia + 2], bx = V[ib], by = V[ib + 1], bz = V[ib + 2], cx = V[ic], cy = V[ic + 1], cz = V[ic + 2];
                double xmin = Math.Min(Math.Min(ax, bx), cx), xmax = Math.Max(Math.Max(ax, bx), cx), zmin = Math.Min(Math.Min(az, bz), cz), zmax = Math.Max(Math.Max(az, bz), cz);
                double fc0 = Math.Max(Math.Ceiling((xmin - x0) / res - 0.5), 0), fc1 = Math.Min(Math.Floor((xmax - x0) / res - 0.5), W - 1);
                double fr0 = Math.Max(Math.Ceiling((z1 - zmax) / res - 0.5), row0), fr1 = Math.Min(Math.Floor((z1 - zmin) / res - 0.5), row0 + nrows - 1);
                if (!(fc1 >= fc0 && fr1 >= fr0)) continue;
                double det = (bx - ax) * (cz - az) - (cx - ax) * (bz - az);
                if (!(Math.Abs(det) >= 1e-12)) continue;
                int c0 = (int)fc0, c1 = (int)fc1, r0 = (int)fr0, r1 = (int)fr1;
                for (int r = r0; r <= r1; r++)
                {
                    double pz = z1 - (r + 0.5) * res; int row = (r - row0) * W + at;
                    for (int c = c0; c <= c1; c++)
                    {
                        double px = x0 + (c + 0.5) * res;
                        double l1 = ((px - ax) * (cz - az) - (cx - ax) * (pz - az)) / det;
                        double l2 = ((bx - ax) * (pz - az) - (px - ax) * (bz - az)) / det;
                        double l0 = 1 - l1 - l2;
                        if (!(l0 >= -1e-9 && l1 >= -1e-9 && l2 >= -1e-9)) continue;
                        double y = l0 * ay + l1 * by + l2 * cy;
                        int k = row + c;
                        if (max ? y > v[k] : y < v[k]) { v[k] = y; if (tr != null) tr[k] = t; }
                    }
                }
            }
            for (int i = at; i < at + n; i++) if (double.IsInfinity(v[i]) || double.IsNaN(v[i])) v[i] = UxNp.NaN;
        }
        /// RasterInto over the whole (H, W) grid with the rows in bands over at most jobs threads (each band rasters every triangle that
        /// reaches it, in triangle order, so every pixel is the serial raster's); cancel is checked between bands.
        static void RasterInto(double[] V, int[] F, int nt, double x0, double z1, double res, int H, int W, bool max, double[] v, int[] tr, int jobs, CancellationToken cancel)
        {
            int band = Math.Max(16, H / Math.Max(1, 4 * jobs)), nb = (H + band - 1) / band;
            Parallel.For(0, nb, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = cancel }, b =>
                RasterInto(V, F, nt, x0, z1, res, b * band, Math.Min(band, H - b * band), W, max, v, tr, b * band * W));
        }
        static int[] Subset(int[] F, bool[] pick, bool want)
        {
            int m = 0; for (int i = 0; i < pick.Length; i++) if (pick[i] == want) m++;
            var o = new int[3 * m]; int at = 0;
            for (int i = 0; i < pick.Length; i++) if (pick[i] == want) { o[at++] = F[3 * i]; o[at++] = F[3 * i + 1]; o[at++] = F[3 * i + 2]; }
            return o;
        }

        /// bilinear(g, X0, Z1, HF_RES, x, z) on a (size, size) grid.
        static double Bilinear(double[] g, int size, double x0, double z1, double res, double x, double z)
        {
            double c = (x - x0) / res - 0.5, r = (z1 - z) / res - 0.5;
            double fc0 = Math.Floor(c), fr0 = Math.Floor(r);
            int c0 = fc0 < 0 ? 0 : fc0 > size - 2 ? size - 2 : (int)fc0, r0 = fr0 < 0 ? 0 : fr0 > size - 2 ? size - 2 : (int)fr0;
            double fc = c - c0, fr = r - r0;
            fc = fc < 0 ? 0 : fc > 1 ? 1 : fc; fr = fr < 0 ? 0 : fr > 1 ? 1 : fr;
            double a = g[r0 * size + c0], b = g[r0 * size + c0 + 1], cc = g[(r0 + 1) * size + c0], d = g[(r0 + 1) * size + c0 + 1];
            return (a * (1 - fc) + b * fc) * (1 - fr) + (cc * (1 - fc) + d * fc) * fr;
        }
        /// The same on a float32 grid read as float64 (hf.astype(np.float64): the same values without the float64 copy).
        static double Bilinear(float[] g, int size, double x0, double z1, double res, double x, double z)
        {
            double c = (x - x0) / res - 0.5, r = (z1 - z) / res - 0.5;
            double fc0 = Math.Floor(c), fr0 = Math.Floor(r);
            int c0 = fc0 < 0 ? 0 : fc0 > size - 2 ? size - 2 : (int)fc0, r0 = fr0 < 0 ? 0 : fr0 > size - 2 ? size - 2 : (int)fr0;
            double fc = c - c0, fr = r - r0;
            fc = fc < 0 ? 0 : fc > 1 ? 1 : fc; fr = fr < 0 ? 0 : fr > 1 ? 1 : fr;
            double a = g[r0 * size + c0], b = g[r0 * size + c0 + 1], cc = g[(r0 + 1) * size + c0], d = g[(r0 + 1) * size + c0 + 1];
            return (a * (1 - fc) + b * fc) * (1 - fr) + (cc * (1 - fc) + d * fc) * fr;
        }

        /// nearest_fill(values, have): values at the nearest `have` pixel (scipy's choice) and the distance in pixels.
        static double[] NearestFill(double[] values, bool[] have, int size, out double[] dist)
        {
            var not = new bool[have.Length]; for (int i = 0; i < not.Length; i++) not[i] = !have[i];
            UxNd.DistanceTransformEdt(not, size, size, out int[] row, out int[] col);
            var o = new double[values.Length]; var d = new double[values.Length];
            for (int r = 0; r < size; r++)
                for (int c = 0; c < size; c++)
                {
                    int k = r * size + c;
                    o[k] = values[row[k] * size + col[k]];
                    double dr = row[k] - r, dc = col[k] - c;
                    d[k] = Math.Sqrt(dr * dr + dc * dc);
                }
            dist = d;
            return o;
        }

        // ===================================================================================================== sources
        struct Key3 : IComparable<Key3>
        {
            public long a, b, c;
            public int CompareTo(Key3 o) => a != o.a ? a.CompareTo(o.a) : b != o.b ? b.CompareTo(o.b) : c.CompareTo(o.c);
        }
        static Key3[] Keys(double[] V, int[] F)
        {
            int n = F.Length / 3; var o = new Key3[n];
            for (int i = 0; i < n; i++)
            {
                long k0 = 0, k1 = 0, k2 = 0;
                for (int j = 0; j < 3; j++)
                {
                    int v = 3 * F[3 * i + j];
                    long x = (long)UxNp.Round(V[v] * 64), y = (long)UxNp.Round(V[v + 1] * 64), z = (long)UxNp.Round(V[v + 2] * 64);
                    long k = unchecked(x * (1000003L * 1000003L) + y * 1000003L + z);
                    if (j == 0) k0 = k; else if (j == 1) k1 = k; else k2 = k;
                }
                if (k0 > k1) { long t = k0; k0 = k1; k1 = t; }
                if (k1 > k2) { long t = k1; k1 = k2; k2 = t; }
                if (k0 > k1) { long t = k0; k0 = k1; k1 = t; }
                o[i] = new Key3 { a = k0, b = k1, c = k2 };
            }
            return o;
        }

        /// ux_terrain.Source's trncol for ux_hfunder (--hf-under-parts, DESIGN 24.64): the moved and cropped trncol (P, I), each triangle's render
        /// match (rtri, -1: none) and terrain material (cm), its normal's y (ny), the terrain material names, the level's lift and the HF grid.
        public sealed class TrnColView { public double[] P; public int[] I; public int[] rtri, cm; public double[] ny; public string[] mats; public double lift, x0, z1, res; public int size; }
        /// TrnColView of Source(lv) (work: the level's work store, its level.json).
        public static TrnColView OpenTrnColView(UxDiscLevel disc, UxWork work, CancellationToken cancel = default)
        {
            var s = new Source(disc, work, cancel);
            return new TrnColView { P = s.P, I = s.I, rtri = s.rtri, cm = s.cm, ny = s.ny, mats = s.mats.ToArray(), lift = s.lift, x0 = s.g.x0, z1 = s.g.z1, res = s.g.res, size = s.g.size };
        }
        /// np.isfinite(raster(V, F, x0, z1, res, H, W, 'max')): the pixels some triangle covers (bands over at most jobs threads).
        public static bool[] RasterCovered(double[] V, int[] F, int nt, double x0, double z1, double res, int H, int W, int jobs = -1, CancellationToken cancel = default)
        {
            var v = new double[H * W];
            RasterInto(V, F, nt, x0, z1, res, H, W, true, v, null, jobs < 1 ? Environment.ProcessorCount : jobs, cancel);
            var o = new bool[H * W];
            for (int i = 0; i < o.Length; i++) o[i] = !double.IsNaN(v[i]);
            return o;
        }

        /// ux_terrain.Source: one level's terrain inputs.
        sealed class Source
        {
            public UxLevelRow lv; public UxDiscLevel disc; public JObj lj, closure; public double lift; public JObj tinfo; public List<string> mats = new List<string>();
            public JObj terrain_rec, trncol_rec; public UxTerrainMesh T; public UxTrnCol C;
            public double[] P; public int[] I; public int nt; public double[] n, ar, ny;
            public double[] rV; public int[] rF, rM, mat_first, rtri, cm; public double orient_agree;
            /// The run's grid (configure); inner: per trncol triangle, inside the national's HF square minus 1 ft (all true on a stadium);
            /// crop: the national's crop record (null on a stadium).
            public Grid g; public bool[] inner; public JObj crop;
            public CancellationToken cancel;
            readonly Dictionary<string, Dictionary<string, JObj>> _lower = new Dictionary<string, Dictionary<string, JObj>>(StringComparer.Ordinal);
            readonly Dictionary<string, Dictionary<string, JObj>> _exact = new Dictionary<string, Dictionary<string, JObj>>(StringComparer.Ordinal);

            public Source(UxDiscLevel disc, UxWork work, CancellationToken cancel)
            {
                this.disc = disc; lv = disc.lv; this.cancel = cancel;
                g = new Grid(lv);
                lj = work.ReadJsonObj("level.json");
                lift = UxCommon.YLift(lv);
                object ljLift = lj.Get("y_lift");
                if (ljLift != null && UxJson.Num(ljLift) != lift) throw new UxException(lv.disc + ": level.json y_lift " + G(UxJson.Num(ljLift)) + " != ux_common.y_lift " + G(lift) + " (rerun ux_level)");
                tinfo = UxJson.Obj(lj.Get("terrain")); closure = UxJson.Obj(lj.Get("closure"));
                foreach (object m in UxJson.Arr(tinfo.Get("materials"))) mats.Add(UxJson.Str(m));
                terrain_rec = UxJson.Obj(UxJson.Obj(closure.Get("terrain")).Get(UxJson.Str(tinfo.Get("terrain"))) ?? throw new UxException("level.json: no closure record of the terrain"));
                trncol_rec = UxJson.Obj(UxJson.Obj(closure.Get("trncol")).Get(UxJson.Str(tinfo.Get("trncol"))) ?? throw new UxException("level.json: no closure record of the trncol"));
                T = UxTerrain.ReadTerrain(disc.ReadExtractFile(UxJson.Str(terrain_rec.Get("file")), cancel));
                C = UxTerrain.ReadTrncol(disc.ReadExtractFile(UxJson.Str(trncol_rec.Get("file")), cancel));
                crop = UxNational.ShiftCropTerrain(T, C, lv);                  // DESIGN 24: the national crop (nothing on a stadium)
                UxBin.Require(T.nmat == mats.Count, "terrain has " + T.nmat + " materials, MaterialList " + mats.Count);
                if (UxCommon.IsCompoundWorld(lv))
                    for (int k = 0; k < mats.Count; k++) if (mats[k] == UxLevel.COMPOUND_LOG_ENDS) LogEndDiscUv(T.materials[k]);
                P = C.verts; I = C.tris; nt = I.Length / 3;
                TriGeometry(P, I, out n, out ar, out ny);
                inner = UxNational.InnerMask(P, I, lv);
                T.Mesh(out rV, out rF, out rM);
                mat_first = new int[T.materials.Count]; { int s = 0; for (int k = 0; k < mat_first.Length; k++) { mat_first[k] = s; s += T.materials[k].TriCount; } }
                // the trncol <-> render match: np.argsort(vr, kind='stable'), np.searchsorted(vr[o], vc)
                var vr = Keys(rV, rF); var vc = Keys(P, I);
                var o = new int[vr.Length]; for (int i = 0; i < o.Length; i++) o[i] = i;
                Array.Sort(o, (x, y) => { int c = vr[x].CompareTo(vr[y]); return c != 0 ? c : x.CompareTo(y); });
                rtri = new int[nt]; cm = new int[nt];
                for (int i = 0; i < nt; i++)
                {
                    int lo = 0, hi = vr.Length;
                    while (lo < hi) { int mid = (lo + hi) >> 1; if (vr[o[mid]].CompareTo(vc[i]) < 0) lo = mid + 1; else hi = mid; }
                    int p = Math.Min(Math.Max(lo, 0), vr.Length - 1);
                    bool hit = vr.Length > 0 && vr[o[p]].CompareTo(vc[i]) == 0;
                    rtri[i] = hit ? o[p] : -1; cm[i] = hit ? rM[o[p]] : -1;
                }
                if (T.renderOffset != null && UxCommon.IsFrMeshGround(lv)) SnapTwins(vr, o);
                // orientation agreement (trncol order vs render front face) on matched triangles: np.einsum('ij,ij->i', ...) > 0
                long agree = 0, matched = 0;
                for (int i = 0; i < nt; i++)
                {
                    if (rtri[i] < 0) continue;
                    matched++;
                    Cross(rV, rF, rtri[i], out double rx, out double ry, out double rz);
                    if (EinsumDot(n[3 * i], n[3 * i + 1], n[3 * i + 2], rx, ry, rz) > 0) agree++;
                }
                orient_agree = matched > 0 ? (double)agree / matched : 1.0;
            }

            /// snapped: trncol triangles paired by SnapTwins (-1: it did not run).
            public long snapped = -1;
            /// Lakewood's mesh world only (an aligned render mesh, UxNational.AlignRender, on a mesh-ground free ride world): after the render
            /// mesh is moved back by its median offset, a vertex near a 1/128 ft rounding boundary can round the other way in one of the two
            /// meshes, and then every triangle of its fan loses its twin: the trncol ones would be collision-only (left out on a free ride
            /// world) and their render twins never drawn, a hole in the drawn and the ridden ground (66 places, 375 triangles, up to 15,000
            /// ft2). A trncol triangle still without a twin is matched again with each vertex replaced by the nearest render vertex within
            /// SNAP_FT. Every other level keeps the exact match (no render offset), so nothing changes there.
            void SnapTwins(Key3[] vr, int[] o)
            {
                const double SNAP_FT = 0.01;
                UxImaging.PointGrid grid = null; var idx = new int[1]; var d2 = new double[1];
                var tv = new double[9]; var tf = new[] { 0, 1, 2 };
                snapped = 0;
                for (int i = 0; i < nt; i++)
                {
                    if (rtri[i] >= 0) continue;
                    if (grid == null) grid = new UxImaging.PointGrid(rV);
                    bool near = true;
                    for (int v = 0; v < 3 && near; v++)
                    {
                        int q = 3 * I[3 * i + v];
                        near = grid.Query(P[q], P[q + 1], P[q + 2], 1, idx, d2) == 1 && d2[0] <= SNAP_FT * SNAP_FT;
                        if (near) for (int c = 0; c < 3; c++) tv[3 * v + c] = rV[3 * idx[0] + c];
                    }
                    if (!near) continue;
                    Key3 k = Keys(tv, tf)[0];
                    int lo = 0, hi = vr.Length;
                    while (lo < hi) { int mid = (lo + hi) >> 1; if (vr[o[mid]].CompareTo(k) < 0) lo = mid + 1; else hi = mid; }
                    if (lo < vr.Length && vr[o[lo]].CompareTo(k) == 0) { rtri[i] = o[lo]; cm[i] = rM[o[lo]]; snapped++; }
                }
            }

            Dictionary<string, JObj> Table(string typ, bool lower)
            {
                var tab = lower ? _lower : _exact;
                if (tab.TryGetValue(typ, out var d)) return d;
                d = new Dictionary<string, JObj>(StringComparer.Ordinal);
                if (closure.Get(typ) is JObj c)
                    foreach (var kv in c.items)
                    {
                        string key = lower ? Lower(kv.Key) : kv.Key;
                        if (!d.ContainsKey(key)) d[key] = UxJson.Obj(kv.Value);
                    }
                tab[typ] = d;
                return d;
            }
            /// rec(name, typ): the closure record, by name, then ignoring case (the first in the closure's order).
            public JObj Rec(string name, string typ)
            {
                if (Table(typ, false).TryGetValue(name, out var r)) return r;
                return Table(typ, true).TryGetValue(Lower(name), out r) ? r : null;
            }
            public byte[] Data(string name, string typ, out JObj rec)
            {
                rec = Rec(name, typ);
                return rec == null ? null : disc.ReadExtractFile(UxJson.Str(rec.Get("file")), cancel);
            }
            /// material_textures(k): the Untamed textures of terrain material k in sampler order.
            public List<string> MaterialTextures(int k)
            {
                var rec = UxJson.Obj(UxJson.Obj(closure.Get("material")).Get(mats[k]) ?? throw new UxException("level.json: no closure record of material " + mats[k]));
                var o = new List<string>(); foreach (object t in UxJson.Arr(rec.Get("textures"))) o.Add(UxJson.Str(t));
                return o;
            }
            public List<string> MaterialTexturesLower(int k) { var o = MaterialTextures(k); for (int i = 0; i < o.Count; i++) o[i] = Lower(o[i]); return o; }
            public JObj MaterialStates(int k)
            {
                byte[] d = Data(mats[k], "material", out _) ?? throw new UxException("no material " + mats[k]);
                var m = UxMat.ReadMaterial(d);
                return m.passes.Count > 0 ? UxMat.NamedStates(m.passes[0].states) : new JObj();
            }
            public int MatCount(string name) { int c = 0; foreach (string m in mats) if (m == name) c++; return c; }
            public string MatKey(int k) => mats[k] + (MatCount(mats[k]) == 1 ? "" : "#" + Inv(k));
        }

        static void Cross(double[] V, int[] F, int t, out double x, out double y, out double z)
        {
            int a = 3 * F[3 * t], b = 3 * F[3 * t + 1], c = 3 * F[3 * t + 2];
            double ux = V[b] - V[a], uy = V[b + 1] - V[a + 1], uz = V[b + 2] - V[a + 2], vx = V[c] - V[a], vy = V[c + 1] - V[a + 1], vz = V[c + 2] - V[a + 2];
            x = uy * vz - uz * vy; y = uz * vx - ux * vz; z = ux * vy - uy * vx;
        }
        /// np.einsum('ij,ij->i', a, b) of 3-vectors on the reference machine: (a0 b0 + a2 b2) + a1 b1 (two SSE lanes).
        static double EinsumDot(double a0, double a1, double a2, double b0, double b1, double b2) => (a0 * b0 + a2 * b2) + a1 * b1;
        /// tri_geometry: n = cross, ar = |n| / 2, ny = n.y / max(2 ar, 1e-30).
        static void TriGeometry(double[] P, int[] I, out double[] n, out double[] ar, out double[] ny)
        {
            int nt = I.Length / 3; n = new double[3 * nt]; ar = new double[nt]; ny = new double[nt];
            for (int t = 0; t < nt; t++)
            {
                Cross(P, I, t, out double x, out double y, out double z);
                n[3 * t] = x; n[3 * t + 1] = y; n[3 * t + 2] = z;
                ar[t] = Math.Sqrt(x * x + y * y + z * z) / 2;
                ny[t] = y / Math.Max(2 * ar[t], 1e-30);
            }
        }

        // ===================================================================================================== exclusions
        static List<int> ExclusionMaterials(Source src, List<object> problems)
        {
            EXCLUDE.TryGetValue(src.lv.disc, out string[] names); names = names ?? new string[0];
            var idx = new List<int>();
            foreach (string n in names)
            {
                if (n == COLLISION_ONLY) { idx.Add(-1); continue; }
                int before = idx.Count;
                for (int k = 0; k < src.mats.Count; k++) if (src.mats[k] == n) idx.Add(k);
                if (idx.Count == before) problems.Add("excluded material " + n + " not in the MaterialList " + PyList(src.mats));
            }
            bool ec = src.lv.mode == "ec";
            bool nat = UxCommon.IsWorld(src.lv);                 // a world's (national, freestyle world) rock walls (near-vertical) and NAT_ROCK_PARTS are parts
            NAT_ROCK_PARTS.TryGetValue(src.lv.disc, out string[] natRock); natRock = natRock ?? new string[0];
            var rule = new List<int>();
            for (int k = 0; k < src.mats.Count; k++)
                if (Regex.IsMatch(src.mats[k], "over", RegexOptions.IgnoreCase | RX) || ((ec || UxCommon.IsCompoundWorld(src.lv)) && Regex.IsMatch(src.mats[k], "rock|log", RegexOptions.IgnoreCase | RX))
                    || (nat && (Regex.IsMatch(src.mats[k], "rock_?walls?", RegexOptions.IgnoreCase | RX) || Array.IndexOf(natRock, src.mats[k]) >= 0))) rule.Add(k);
            if (ec) rule.Add(-1);
            // an authored oval (UxAuthored.PartMaterials, empty for every other row): its pavement leaves the heightfield as terrain parts drawn
            // with its own Untamed texture (the national ground look has no pavement layer); in both lists, so the table check stays quiet
            foreach (string pm in UxAuthored.PartMaterials(src.lv))
            {
                int before = idx.Count;
                for (int k = 0; k < src.mats.Count; k++) if (src.mats[k] == pm) { idx.Add(k); rule.Add(k); }
                if (idx.Count == before) problems.Add("oval part material " + pm + " not in the MaterialList " + PyList(src.mats));
            }
            var a = SortedSet(idx); var b = SortedSet(rule);
            bool same = a.Count == b.Count; for (int i = 0; same && i < a.Count; i++) same = a[i] == b[i];
            if (!same) problems.Add("EXCLUDE table " + PyList(a) + " differs from the DESIGN regex rule " + PyList(b));
            return a;
        }
        static List<int> SortedSet(IEnumerable<int> xs) { var s = new SortedSet<int>(xs); return new List<int>(s); }
        static string PyList(IEnumerable<int> xs) { var sb = new StringBuilder("["); bool first = true; foreach (int x in xs) { if (!first) sb.Append(", "); sb.Append(Inv(x)); first = false; } return sb.Append(']').ToString(); }
        static string PyList(IEnumerable<string> xs) { var sb = new StringBuilder("["); bool first = true; foreach (string x in xs) { if (!first) sb.Append(", "); sb.Append(x == null ? "None" : "'" + x + "'"); first = false; } return sb.Append(']').ToString(); }

        internal static string MaterialRole(string name)
        {
            if (Regex.IsMatch(name, "rock", RegexOptions.IgnoreCase | RX)) return "rock";
            if (Regex.IsMatch(name, "log_?ends?$", RegexOptions.IgnoreCase | RX)) return "logend";
            if (Regex.IsMatch(name, "logs?$", RegexOptions.IgnoreCase | RX)) return "log";
            return "dirt";
        }

        // ===================================================================================================== heightfield
        sealed class Drawn
        {
            public double[] low, low_c; public int[] low_owner; public List<string> names = new List<string>();
            public int entities, triangles; public JObj skipped = new JObj();
        }

        /// drawn_low: the lowest drawn kept geometry per 1 ft HF pixel (Untamed frame), over every kept / demoted entity with a static
        /// model except BillboardCrowd and sky models; low_c also samples +-CLAMP_REACH_FT around each pixel centre.
        /// raster false (no pixel outside the terrain footprint, as on every national: the grids are read only there): only the counts
        /// (entities, triangles, skipped); low, low_c and low_owner stay null (= all NaN / -1).
        static Drawn DrawnLow(Source src, int jobs, bool raster)
        {
            int HF_SIZE = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            var d = new Drawn();
            var tris = new List<double>(raster ? 1 << 20 : 0); var owner = new List<int>(raster ? 1 << 17 : 0); int counted = 0;
            var surfCache = new Dictionary<string, List<UxGroup>>(StringComparer.Ordinal);
            foreach (object eo in UxJson.Arr(src.lj.Get("entities")))
            {
                src.cancel.ThrowIfCancellationRequested();
                var e = UxJson.Obj(eo);
                string cls = e.Get("cls") as string, type = e.Get("type") as string;
                if ((cls != "keep" && cls != "demote") || type == "BillboardCrowdRSData") continue;
                var pr = e.Get("props") as JObj;
                var ma = pr?.Get("ModelAsset") as JObj; var sa = pr?.Get("SurfaceAsset") as JObj;
                if (ma == null || sa == null) continue;
                string maName = UxJson.Str(ma.Get("asset")), saName = UxJson.Str(sa.Get("asset"));
                string ename = e.Get("name") as string;
                if (Regex.IsMatch((ename ?? "") + " " + maName, "sky", RegexOptions.IgnoreCase | RX)) continue;
                var mrec = src.Rec(maName, "model");
                if (mrec == null || Truthy(mrec.Get("skinned")) || Truthy(mrec.Get("boned"))) { d.skipped.Set(maName, "no static model"); continue; }
                string key = Lower(saName);
                if (!surfCache.TryGetValue(key, out var gs))
                {
                    byte[] sdat = src.Data(saName, "surface", out _);
                    gs = sdat != null ? UxMesh.ReadSurface(sdat) : null;
                    surfCache[key] = gs;
                }
                if (gs == null) { d.skipped.Set(saName, "no surface"); continue; }
                var M = Matrix(e);
                d.entities++;
                foreach (var g in gs)
                {
                    if (g.flags != 0 || g.tris.Length == 0) continue;
                    double[] W = Transform(g.pos, M);
                    for (int t = 0; t < g.tris.Length; t += 3)
                    {
                        int a = 3 * g.tris[t], b = 3 * g.tris[t + 1], c = 3 * g.tris[t + 2];
                        double ax = W[a], ay = W[a + 1], az = W[a + 2], bx = W[b], by = W[b + 1], bz = W[b + 2], cx = W[c], cy = W[c + 1], cz = W[c + 2];
                        if (!(Finite(ax) && Finite(ay) && Finite(az) && Finite(bx) && Finite(by) && Finite(bz) && Finite(cx) && Finite(cy) && Finite(cz))) continue;
                        double lox = Math.Min(Math.Min(ax, bx), cx), hix = Math.Max(Math.Max(ax, bx), cx), loz = Math.Min(Math.Min(az, bz), cz), hiz = Math.Max(Math.Max(az, bz), cz);
                        if (!(hix >= X0 && lox <= -X0 && hiz >= -Z1 && loz <= Z1)) continue;
                        counted++;
                        if (!raster) continue;
                        tris.Add(ax); tris.Add(ay); tris.Add(az); tris.Add(bx); tris.Add(by); tris.Add(bz); tris.Add(cx); tris.Add(cy); tris.Add(cz);
                        owner.Add(d.names.Count);
                    }
                }
                d.names.Add((type ?? "None") + " " + (ename ?? "None") + " (" + maName + ")");
            }
            d.triangles = counted;
            if (!raster) return d;
            double[] T = tris.ToArray(); int nt = owner.Count; tris = null;
            src.cancel.ThrowIfCancellationRequested();
            var vals = new double[5][]; var tr = new int[5][];
            double[] dx = { 0, CLAMP_REACH_FT, -CLAMP_REACH_FT, 0, 0 }, dz = { 0, 0, 0, CLAMP_REACH_FT, -CLAMP_REACH_FT };
            Parallel.For(0, 5, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = src.cancel }, i =>
                Raster(T, null, nt, X0 + dx[i], Z1 + dz[i], HF_RES, HF_SIZE, HF_SIZE, false, out vals[i], out tr[i]));
            d.low = vals[0];
            d.low_owner = new int[HF_SIZE * HF_SIZE];
            for (int i = 0; i < d.low_owner.Length; i++) d.low_owner[i] = tr[0][i] >= 0 ? owner[tr[0][i]] : -1;
            d.low_c = (double[])vals[0].Clone();
            for (int k = 1; k < 5; k++)
                for (int i = 0; i < d.low_c.Length; i++)
                {   // np.fmin: the smaller, ignoring a NaN
                    double a = d.low_c[i], b = vals[k][i];
                    d.low_c[i] = double.IsNaN(a) ? b : double.IsNaN(b) ? a : (b < a ? b : a);
                }
            return d;
        }
        static bool Truthy(object v) => v is bool b ? b : v is long l ? l != 0 : v is double dd ? dd != 0 : v is string s ? s.Length > 0 : v != null;
        static double[] Matrix(JObj e)
        {
            var m = UxJson.Arr(e.Get("matrix")); UxBin.Require(m.Count == 16, "entity matrix");
            var o = new double[16]; for (int i = 0; i < 16; i++) o[i] = UxJson.Num(m[i]);
            return o;
        }
        /// g.pos @ M[:3, :3] + M[3, :3] (float32 positions, float64 matrix; the product is a BLAS dgemm: UxNp.MatMul's chain).
        static double[] Transform(float[] pos, double[] M)
        {
            int n = pos.Length / 3; var o = new double[3 * n];
            for (int i = 0; i < n; i++)
            {
                double x = pos[3 * i], y = pos[3 * i + 1], z = pos[3 * i + 2];
                for (int j = 0; j < 3; j++)
                {
                    double s = x * M[j]; s = UxNp.Fma(y, M[4 + j], s); s = UxNp.Fma(z, M[8 + j], s);
                    o[3 * i + j] = s + M[12 + j];
                }
            }
            return o;
        }

        sealed class Hf
        {
            public float[] h; public bool[] foot, foot_ext, cov, excl, excl_mat, edge, unclampable; public double lift;
            /// A course-heightfield world: the triangles the ground maps leave out (excl without the course rule's parts); null elsewhere.
            public bool[] excl_look;
            public double[] low, low_c; public JObj stats;
        }

        /// required_lift(low_c, out, terrain_min): DESIGN 16 max(10, ceil(1 - min low_c over the outside pixels)); a national (terrainMin
        /// given: the lowest HF footprint height, Untamed frame) also needs its own ground >= 1 ft lifted: max(rule, ceil(1 - terrain_min)).
        static JObj RequiredLift(double[] low_c, bool[] outside, double? terrainMin = null)
        {
            double m = double.PositiveInfinity; bool any = false;      // low_c null: none drawn (no pixel outside)
            if (low_c != null) for (int i = 0; i < low_c.Length; i++) if (outside[i] && Finite(low_c[i])) { any = true; if (low_c[i] < m) m = low_c[i]; }
            double lift = !any ? UxCommon.Y_LIFT : Math.Max(UxCommon.Y_LIFT, Math.Ceiling(1.0 - m));
            if (terrainMin.HasValue)
            {
                lift = Math.Max(lift, Math.Ceiling(1.0 - terrainMin.Value));
                return new JObj().Set("lift_ft", lift).Set("low_c_min_outside_ft", any ? (object)UxNp.PyRound(m, 3) : null).Set("rule", LIFT_RULE_NAT)
                    .Set("terrain_min_ft", UxNp.PyRound(terrainMin.Value, 3));
            }
            return new JObj().Set("lift_ft", lift).Set("low_c_min_outside_ft", any ? (object)UxNp.PyRound(m, 3) : null).Set("rule", LIFT_RULE);
        }

        /// build_heightfield: the exclusion set (materials + edge triangles), the lifted heightfield, masks and stats.
        static Hf BuildHeightfield(Source src, List<int> exMat, Action<string> log, int jobs)
        {
            double[] P = src.P; int[] I = src.I; int nt = src.nt; int S = src.g.size, N = S * S;
            double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            CancellationToken cancel = src.cancel;
            var excl = new bool[nt];
            if (exMat.Count > 0) { var set = new HashSet<int>(exMat); for (int i = 0; i < nt; i++) excl[i] = set.Contains(src.cm[i]); }
            var exclMat = (bool[])excl.Clone();
            // a free ride world (UNTAMED_FREERIDE.md): every triangle with a vertex off the square (less 1 ft) is a terrain part, drawn and
            // collided as mesh; where only such triangles cover a pixel the heightfield goes just under them (the hole rule below)
            // an all-mesh world (UxCommon.IsFrMeshWorld): the square holds the whole world and every triangle becomes a part in Convert; this
            // heightfield is then only the importer's ground grid (the kept top surface, the plain hole rule), never shipped
            bool[] frOuter = null, courseOut = null;       // courseOut: inside the square, a part only because it is not course surface
            // a course-heightfield world (UxCommon.IsFrCourseWorld): inside the square too, every triangle that is not course surface
            if (UxCommon.IsFrWorld(src.lv) && !UxCommon.IsFrMeshWorld(src.lv))
            {
                bool course = UxCommon.IsFrCourseWorld(src.lv);
                frOuter = new bool[nt];
                if (course) courseOut = new bool[nt];
                for (int i = 0; i < nt; i++)
                {
                    bool off = course && src.inner[i] && !exclMat[i] && !(src.cm[i] >= 0 && UxCommon.IsFrCourseMaterial(src.lv, src.mats[src.cm[i]]));
                    if (off) courseOut[i] = true;
                    if (!src.inner[i] || off) { frOuter[i] = true; excl[i] = true; }
                }
            }
            bool anyExcl = false; foreach (bool b in excl) anyExcl |= b;
            // Memory (a national's grid is 2048^2 or 4096^2): the full-size grids are a few working arrays allocated once and overwritten in
            // full by each use (h: the kept top surface of a round; aux: the other rasters; row / col: the nearest-feature transforms), and
            // every grid is dropped (= null) after its last use, so that a runtime that keeps locals alive to the end of the method (Mono, a
            // Debug build) holds no more than the optimised one. The rasters and the transforms run in row / line bands over jobs threads.
            double[] h = new double[N], aux = new double[N];
            int[] erow = null, ecol = null;
            void Edt(bool[] mask)
            {   // distance_transform_edt(mask, return_indices=True) into erow / ecol
                if (erow == null) { erow = new int[N]; ecol = new int[N]; }
                UxNd.DistanceTransformEdt(mask, S, S, erow, ecol, jobs, cancel);
            }
            // the distance (distance_transform_edt's float64 value) of pixel i to its feature in erow / ecol
            double EdtDist(int i) { int r = i / S, c = i % S; double dr = erow[i] - r, dc = ecol[i] - c; return Math.Sqrt(dr * dr + dc * dc); }
            RasterInto(P, I, nt, X0, Z1, HF_RES, S, S, true, h, null, jobs, cancel);
            var foot = new bool[N]; for (int i = 0; i < N; i++) foot[i] = Finite(h[i]);
            bool allFoot = Array.IndexOf(foot, false) < 0;          // a national: the footprint is the whole square (no ring, no outside)
            bool[] footExt = UxNd.BinaryDilation(foot, S, S, FOOT_RING, false);
            var outside = new bool[N]; var notFoot = new bool[N];
            for (int i = 0; i < N; i++) { outside[i] = !footExt[i]; notFoot[i] = !foot[i]; }
            cancel.ThrowIfCancellationRequested();
            // near = (edt(foot) <= EDGE_BORDER_FT) & (edt(~foot) <= EDGE_BORDER_FT + HF_RES), one transform at a time
            var near = new bool[N];
            Edt(foot);
            for (int i = 0; i < N; i++) near[i] = EdtDist(i) * HF_RES <= EDGE_BORDER_FT;
            Edt(notFoot);
            for (int i = 0; i < N; i++) near[i] = near[i] && EdtDist(i) * HF_RES <= EDGE_BORDER_FT + HF_RES;
            notFoot = null;
            if (anyExcl)
            {
                cancel.ThrowIfCancellationRequested();
                int[] fe = Subset(I, exclMat, true);
                RasterInto(P, fe, fe.Length / 3, X0, Z1, HF_RES, S, S, true, aux, null, jobs, cancel);
                var noEx = new bool[N]; for (int i = 0; i < N; i++) noEx[i] = !Finite(aux[i]);
                Edt(noEx);
                noEx = null;
                for (int i = 0; i < N; i++) near[i] |= EdtDist(i) * HF_RES <= EDGE_NEAR_FT;
            }
            bool fmxWide = UxCommon.IsFmx(src.lv);
            cancel.ThrowIfCancellationRequested();
            // low / low_c / low_owner / cap are read only on pixels outside the footprint: none on a national (allFoot), so no grids there
            // an all-mesh world: its grid is wider than the world, so it has outside pixels, but the heightfield made here is never drawn or
            // ridden: nothing is clamped under drawn geometry (no drawn-geometry grids, 0.5 GB on its 4,096 grid)
            bool meshGrid = UxCommon.IsFrMeshWorld(src.lv);
            Drawn dr = DrawnLow(src, jobs, !allFoot && !meshGrid);
            log("  drawn geometry: " + dr.entities + " entities, " + dr.triangles + " triangles over the HF extent");
            double[] cap = null;
            if (!allFoot && !meshGrid) { cap = new double[N]; for (int i = 0; i < N; i++) cap[i] = dr.low_c[i] - CLAMP_MARGIN_FT - CLAMP_SAFETY_FT; }
            var edge = new bool[nt];
            if (frOuter != null) for (int i = 0; i < nt; i++) if (frOuter[i] && !exclMat[i]) edge[i] = true;
            var boxes = UxCommon.LowLayerBoxes(src.lv);
            if (boxes.Count > 0)
            {   // a national's tunnel boxes (UxCommon.LowLayerBoxes): inside a box, kept triangles that stand more than `gap` ft above the lowest
                // kept up-facing surface under them (a deck over a buried lower lap pass) become parts before the edge rounds
                var upk = new bool[nt]; for (int t = 0; t < nt; t++) upk[t] = !excl[t] && src.ny[t] > UP_NY;
                int[] fu = Subset(I, upk, true);
                double[] lowest = aux;
                RasterInto(P, fu, fu.Length / 3, X0, Z1, HF_RES, S, S, false, lowest, null, jobs, cancel);
                var cenAll = new double[3 * nt];
                for (int t = 0; t < nt; t++)
                {
                    int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                    for (int k = 0; k < 3; k++) cenAll[3 * t + k] = ((P[a + k] + P[b + k]) + P[c + k]) / 3;        // P[I].mean(1)
                }
                foreach (var (bx0, bx1, bz0, bz1, gap) in boxes)
                {
                    var ids = new List<int>();
                    for (int t = 0; t < nt; t++)
                        if (!excl[t] && cenAll[3 * t] >= bx0 && cenAll[3 * t] <= bx1 && cenAll[3 * t + 2] >= bz0 && cenAll[3 * t + 2] <= bz1) ids.Add(t);
                    var deck = new List<int>();
                    foreach (int t in ids)
                    {   // above = max over the 3 vertices and the centroid of (y - lowest HF-pixel surface there), 0 where none
                        double above = double.NegativeInfinity;
                        for (int v = 0; v < 4; v++)
                        {
                            double x, y, z;
                            if (v < 3) { int q = 3 * I[3 * t + v]; x = P[q]; y = P[q + 1]; z = P[q + 2]; }
                            else { x = cenAll[3 * t]; y = cenAll[3 * t + 1]; z = cenAll[3 * t + 2]; }
                            double fcc = Math.Floor((x - X0) / HF_RES), frr = Math.Floor((Z1 - z) / HF_RES);
                            int cc = fcc < 0 ? 0 : fcc > S - 1 ? S - 1 : (int)fcc, rr = frr < 0 ? 0 : frr > S - 1 ? S - 1 : (int)frr;
                            double lo = lowest[rr * S + cc];
                            double ab = Finite(lo) ? y - lo : 0.0;
                            if (ab > above || double.IsNaN(ab)) above = ab;
                        }
                        if (above > gap) deck.Add(t);
                    }
                    foreach (int t in deck) { edge[t] = true; excl[t] = true; }
                    log("  low-layer box (" + G(bx0) + ", " + G(bx1) + ", " + G(bz0) + ", " + G(bz1) + ", " + G(gap) + "): " + deck.Count + " of " + ids.Count + " triangles above the lower pass -> parts");
                }
                lowest = null; cenAll = null;
            }
            var rounds = new List<object>();
            // the per-round grids are overwritten in full by every round (the last round's are the result). hFinal: h itself on a national
            // (allFoot: every pixel keeps its own height, nothing is filled or clamped), else its own grid
            double[] hFinal = allFoot ? h : new double[N], hf0 = allFoot ? null : new double[N];
            bool[] cov = new bool[N], clampPx = new bool[N], nearB = new bool[N], farB = new bool[N], noCov = null; double terrainMin = 0;
            for (int it = 0; it <= EDGE_ROUNDS; it++)
            {
                cancel.ThrowIfCancellationRequested();
                int[] fk = Subset(I, excl, false);
                RasterInto(P, fk, fk.Length / 3, X0, Z1, HF_RES, S, S, true, h, null, jobs, cancel);
                fk = null;
                for (int i = 0; i < N; i++) cov[i] = Finite(h[i]);
                bool anyHole = false; for (int i = 0; i < N; i++) if (foot[i] && !cov[i]) { anyHole = true; break; }
                if (anyHole)
                {   // pixels only excluded triangles cover: just under the lowest excluded surface there; anything else: the nearest kept height
                    // (nearest_fill of the kept top surface: the height at the nearest covered pixel, which this loop does not change)
                    if (noCov == null) noCov = new bool[N];
                    for (int i = 0; i < N; i++) noCov[i] = !cov[i];
                    Edt(noCov);
                    int[] fx = Subset(I, excl, true);
                    RasterInto(P, fx, fx.Length / 3, X0, Z1, HF_RES, S, S, false, aux, null, jobs, cancel);
                    fx = null;
                    // a free ride world: the mesh ground is wide, so past FR_HOLE_FLAT_PX pixels from the kept ground the heightfield dives
                    // FR_HOLE_SLOPE ft per ft further under it (at most FR_HOLE_DEEP_FT, never under the lowest hole of the plain rule): two
                    // surfaces 0.1 ft apart show through each other from a distance
                    double frFloor = double.PositiveInfinity;
                    if (frOuter != null) for (int i = 0; i < N; i++) if (foot[i] && !cov[i] && Finite(aux[i]) && aux[i] - HOLE_MARGIN_FT < frFloor) frFloor = aux[i] - HOLE_MARGIN_FT;
                    for (int i = 0; i < N; i++)
                        if (foot[i] && !cov[i])
                        {
                            if (!Finite(aux[i])) { h[i] = h[erow[i] * S + ecol[i]]; continue; }
                            double mg = HOLE_MARGIN_FT;
                            if (frOuter != null) mg += Math.Min(FR_HOLE_DEEP_FT, FR_HOLE_SLOPE * Math.Max(0.0, EdtDist(i) - FR_HOLE_FLAT_PX) * HF_RES);
                            h[i] = frOuter != null ? Math.Max(aux[i] - mg, frFloor) : aux[i] - mg;
                        }
                }
                terrainMin = double.PositiveInfinity;
                for (int i = 0; i < N; i++) if (foot[i] && !double.IsNaN(h[i]) && h[i] < terrainMin) terrainMin = h[i];
                // the fill outside the footprint (nearest footprint height and its distance): nothing to fill on a national (allFoot)
                double[] hv = null, dist = null;
                if (!allFoot)
                {
                    for (int i = 0; i < N; i++) hf0[i] = foot[i] ? h[i] : 0.0;
                    hv = NearestFill(hf0, foot, S, out dist);
                }
                double drop = terrainMin - FILL_DROP_FT;
                for (int i = 0; i < N; i++)
                {
                    if (foot[i])
                    {   // a footprint pixel is never outside: its own height, never clamped
                        nearB[i] = false; farB[i] = false; clampPx[i] = false; hFinal[i] = h[i];
                        continue;
                    }
                    nearB[i] = outside[i] && dist[i] * HF_RES <= FILL_BORDER_FT;
                    farB[i] = outside[i] && !nearB[i];
                    double hOut = footExt[i] ? hv[i] : nearB[i] ? hv[i] : drop;
                    clampPx[i] = cap != null && outside[i] && Finite(cap[i]) && hOut > cap[i];
                    hFinal[i] = clampPx[i] ? cap[i] : hOut;
                }
                hv = dist = null;
                if (meshGrid) GC.Collect();      // each round's fill grids (0.4 GB on the 4,096 grid) are garbage now; without this they pile up over the rounds
                if (it == EDGE_ROUNDS) break;
                var cand = new List<int>();
                // FREESTYLE.md: on a freestyle arena a kept up-facing triangle anywhere in the footprint (away from 'near') whose CENTROID
                // the final HF misses by more than FMX_EDGE_CENTROID_FT also becomes mesh ('wide'); moved after the EDGE_ERR_FT ones
                var wide = new List<int>();
                bool anywhere = EDGE_ANYWHERE.Contains(src.lv.disc) || UxCommon.IsFmxWorld(src.lv);     // every freestyle world: its square leaves the national's checked area
                for (int t = 0; t < nt; t++)
                {
                    if (excl[t] || !(src.ny[t] > UP_NY) || !src.inner[t]) continue;          // inner: DESIGN 24 crop (all true on a stadium)
                    int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                    double cx = ((P[a] + P[b]) + P[c]) / 3, cz = ((P[a + 2] + P[b + 2]) + P[c + 2]) / 3;        // P[I[cand]].mean(1)
                    double fcc = Math.Floor((cx - X0) / HF_RES), frr = Math.Floor((Z1 - cz) / HF_RES);
                    int cc = fcc < 0 ? 0 : fcc > S - 1 ? S - 1 : (int)fcc, rr = frr < 0 ? 0 : frr > S - 1 ? S - 1 : (int)frr;
                    bool isNear = near[rr * S + cc];
                    if (anywhere || isNear) cand.Add(t);
                    // the far ones (not near) are also tested for 'wide', whether or not the rule runs anywhere (a freestyle world: both; the record's
                    // 'moved' then counts such a triangle twice, as the reference's concatenation does)
                    if (!isNear && fmxWide)
                    {
                        double cy = ((P[a + 1] + P[b + 1]) + P[c + 1]) / 3;
                        if (Math.Abs(Bilinear(hFinal, S, X0, Z1, HF_RES, cx, cz) - cy) > FMX_EDGE_CENTROID_FT) wide.Add(t);
                    }
                }
                if (cand.Count == 0 && wide.Count == 0) break;
                var err = new double[cand.Count];
                double[] hfin = hFinal;
                Parallel.For(0, cand.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = cancel }, i => err[i] = TriMaxError(src.g, hfin, P, I, cand[i]));
                double maxErr = double.NegativeInfinity; int moved = wide.Count;
                for (int i = 0; i < err.Length; i++) { if (err[i] > maxErr) maxErr = err[i]; if (err[i] > EDGE_ERR_FT) moved++; }
                rounds.Add(new JObj().Set("round", (long)it).Set("candidates", (long)cand.Count).Set("moved", (long)moved).Set("max_err", err.Length > 0 ? UxNp.PyRound(maxErr, 3) : 0.0));
                if (moved == 0) break;
                for (int i = 0; i < err.Length; i++) if (err[i] > EDGE_ERR_FT) { edge[cand[i]] = true; excl[cand[i]] = true; }
                foreach (int t in wide) { edge[t] = true; excl[t] = true; }
            }
            h = null; aux = null; erow = ecol = null; noCov = null; hf0 = null; cap = null; near = null;
            long nExMat = Count(exclMat), nEdge = Count(edge);
            log("  exclusions: " + nExMat + " material triangles, " + nEdge + " edge triangles (" + rounds.Count + " rounds)");
            double lift = src.lift;
            var hOutF = new float[N]; var unclampable = new bool[N];
            long loClip = 0, hiClip = 0, nUnc = 0;
            var uncBy = new JObj();
            for (int i = 0; i < N; i++)
            {
                double lifted = hFinal[i] + lift;
                bool lo = lifted < UxCommon.Limits.HfMinFt, hi = lifted > UxCommon.Limits.HfMaxFt;
                if (lo) loClip++; if (hi) hiClip++;
                unclampable[i] = clampPx[i] && lo;
                if (unclampable[i])
                {
                    nUnc++;
                    string who = dr.low_owner[i] >= 0 ? dr.names[dr.low_owner[i]] : REACH_ONLY;
                    uncBy.Set(who, (long)(uncBy.Get(who) is long c ? c + 1 : 1));
                }
                hOutF[i] = (float)(lo ? UxCommon.Limits.HfMinFt : hi ? UxCommon.Limits.HfMaxFt : lifted);
            }
            double loOut = double.PositiveInfinity; bool anyLo = false;
            if (dr.low != null) for (int i = 0; i < N; i++) if (outside[i] && Finite(dr.low[i])) { anyLo = true; if (dr.low[i] < loOut) loOut = dr.low[i]; }
            JObj req = RequiredLift(dr.low_c, outside, UxCommon.IsWorld(src.lv) ? terrainMin : (double?)null);      // + a world's own lowest ground
            if (UxCommon.IsFrMeshWorld(src.lv))     // + the drop of the token heightfield under the lowest ground
                req.Set("lift_ft", UxJson.Num(req.Get("lift_ft")) + UxCommon.FR_MESH_TOKEN_DROP_FT).Set("rule", LIFT_RULE_NAT + " + " + G(UxCommon.FR_MESH_TOKEN_DROP_FT) + " (all-mesh world: the token heightfield's drop)");
            long nFoot = Count(foot), nRing = 0, nKeptCov = 0, nHoles = 0;
            for (int i = 0; i < N; i++) { if (footExt[i] && !foot[i]) nRing++; if (foot[i] && cov[i]) nKeptCov++; if (foot[i] && !cov[i]) nHoles++; }
            var stats = new JObj()
                .Set("lift_ft", lift).Set("lift_required_ft", req.Get("lift_ft")).Set("lift_rule", req.Get("rule"))
                .Set("drawn_low_c_min_outside_ft", req.Get("low_c_min_outside_ft"))
                .Set("footprint_px", nFoot).Set("footprint_ring_px", nRing).Set("kept_covered_px", nKeptCov).Set("interior_holes_px", nHoles)
                .Set("outside_px", Count(outside)).Set("outside_border_fill_px", Count(nearB)).Set("outside_drop_px", Count(farB))
                .Set("terrain_min_ft", UxNp.PyRound(terrainMin, 4)).Set("drop_to_ft", UxNp.PyRound(terrainMin - FILL_DROP_FT, 4))
                .Set("clamped_px", Count(clampPx)).Set("clipped_low_px", loClip).Set("clipped_high_px", hiClip)
                .Set("unclampable_px", nUnc).Set("unclampable_by_entity", uncBy)
                .Set("drawn", new JObj().Set("entities", (long)dr.entities).Set("triangles", (long)dr.triangles).Set("skipped", dr.skipped))
                .Set("drawn_low_min_outside_ft", anyLo ? (object)UxNp.PyRound(loOut, 3) : null)
                .Set("edge_rounds", rounds);
            // a course-heightfield world: the ground maps (TopDown, masks, the material layout) describe the square's whole ground, as on the
            // hybrid, not the course alone: they also light the mesh ground around it. excl_look = excl without the course rule's parts
            bool[] exclLook = null;
            if (courseOut != null) { exclLook = (bool[])excl.Clone(); for (int i = 0; i < nt; i++) if (courseOut[i]) exclLook[i] = false; }
            // an authored oval (UxAuthored.PartMaterials, empty elsewhere): its pavement is a part, but the ground maps (the material layout the
            // hard-ground zones, the softness mask and the dirt look read, the colour maps) keep describing it as before
            string[] ovalParts = UxAuthored.PartMaterials(src.lv);
            if (ovalParts.Length > 0)
            {
                if (exclLook == null) exclLook = (bool[])excl.Clone();
                for (int i = 0; i < nt; i++) if (exclMat[i] && src.cm[i] >= 0 && Array.IndexOf(ovalParts, src.mats[src.cm[i]]) >= 0) exclLook[i] = false;
            }
            return new Hf { h = hOutF, foot = foot, foot_ext = footExt, cov = cov, excl = excl, excl_look = exclLook, excl_mat = exclMat, edge = edge, unclampable = unclampable, lift = lift, low = dr.low, low_c = dr.low_c, stats = stats };
        }
        static long Count(bool[] a) { long n = 0; foreach (bool b in a) if (b) n++; return n; }

        /// tri_max_error: the largest |bilinear HF - surface| over the 16 barycentric sample points of one triangle
        /// (np.einsum('sk,tkd->tsd'): (b0 p0 + b1 p1) + b2 p2).
        static double TriMaxError(Grid g, double[] h, double[] P, int[] I, int t)
        {
            int HF_SIZE = g.size; double X0 = g.x0, Z1 = g.z1, HF_RES = g.res;
            int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
            double e = double.NegativeInfinity;
            for (int s = 0; s < 16; s++)
            {
                double b0 = BS[3 * s], b1 = BS[3 * s + 1], b2 = BS[3 * s + 2];
                double x = (b0 * P[a] + b1 * P[b]) + b2 * P[c], y = (b0 * P[a + 1] + b1 * P[b + 1]) + b2 * P[c + 1], z = (b0 * P[a + 2] + b1 * P[b + 2]) + b2 * P[c + 2];
                double d = Math.Abs(Bilinear(h, HF_SIZE, X0, Z1, HF_RES, x, z) - y);
                if (d > e) e = d;
            }
            return e;
        }

        /// fidelity (V7.1 method): 200k area-weighted samples on kept up-facing trncol triangles, bilinear HF - lift vs the surface.
        /// A rut world's file of the terrain stage: uint8 (size, size), 1 = a sample under a course triangle that rides on the heightfield.
        public const string COURSE_HF_FILE = "course_hf.npy";
        /// A rut world's file of the terrain stage: float32 (size, size), the LOWEST ground triangle over each sample (lifted; NaN: none).
        /// Where the ground has layers (the rock roof over Del Sol's adobe ruins, x 180..310 z 1650..1860) the ground grid is an upper one;
        /// the shipped heightfield must lie under the lowest (UxBuildTrack.RutHeights), or it fills the room between them (issue #58).
        public const string GROUND_LOW_FILE = "ground_low.npy";
        /// A rut world (UxCommon.IsFrRutWorld): the course triangles (UxCommon.IsFrCourseMaterial, up-facing, not carried) the ground grid
        /// follows within UxCommon.FR_RUT_FIT_FT at 15 points each (a barycentric lattice of 4 steps): they are ridden on the heightfield
        /// and are no terrain part. px: the grid samples one of them covers. The rest of the course (a steep face the 2 ft grid misses, a
        /// face under a bridge) stays a mesh part.
        static bool[] CourseOnHeightfield(Source src, float[] h, bool[] carried, int jobs, CancellationToken cancel, out byte[] px, out JObj rec, out float[] low)
        {
            double[] P = src.P; int[] I = src.I;
            int S = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, RES = src.g.res;
            var mat = new bool[src.mats.Count]; for (int k = 0; k < mat.Length; k++) mat[k] = UxCommon.IsFrCourseMaterial(src.lv, src.mats[k]);
            var on = new bool[src.nt];
            double[] lim = { 0.1, 0.25, 0.45, 0.75, 1.0, 1.5 }; var areaBy = new double[lim.Length + 1];
            long nCourse = 0, nOn = 0, nDown = 0; double aCourse = 0, aOn = 0;
            // a dormant rut variant of the nine (UxCommon.FrRutVariantPairs; agent ruts 2026-11-21): course triangles whose centroid lies in its
            // keep-mesh box (the freestyle compound) stay mesh, and the record gets the per-material split (Del Sol's record is unchanged)
            bool own = UxCommon.FrRutCourseRule(src.lv) != null; double[] keepBox = UxCommon.FrRutKeepMeshBox(src.lv);
            long nBox = 0; double aBox = 0; var mTris = new long[src.mats.Count]; var mOn = new long[src.mats.Count]; var mArea = new double[src.mats.Count]; var mAreaOn = new double[src.mats.Count];
            const int STEPS = 4;
            for (int t = 0; t < src.nt; t++)
            {
                if (carried[t] || src.cm[t] < 0 || !mat[src.cm[t]]) continue;
                if (keepBox != null)
                {
                    int a0 = 3 * I[3 * t], b0 = 3 * I[3 * t + 1], c0 = 3 * I[3 * t + 2];
                    double cx = (P[a0] + P[b0] + P[c0]) / 3.0, cz = (P[a0 + 2] + P[b0 + 2] + P[c0 + 2]) / 3.0;
                    if (cx >= keepBox[0] && cx <= keepBox[1] && cz >= keepBox[2] && cz <= keepBox[3]) { nBox++; aBox += src.ar[t]; continue; }
                }
                nCourse++; aCourse += src.ar[t];
                if (own) { mTris[src.cm[t]]++; mArea[src.cm[t]] += src.ar[t]; }
                if (!(src.ny[t] > UP_NY)) { nDown++; continue; }
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double worst = 0;
                for (int i = 0; i <= STEPS; i++)
                    for (int j = 0; j <= STEPS - i; j++)
                    {
                        double u0 = (double)i / STEPS, u1 = (double)j / STEPS;
                        double x = P[a] + (P[b] - P[a]) * u0 + (P[c] - P[a]) * u1, y = P[a + 1] + (P[b + 1] - P[a + 1]) * u0 + (P[c + 1] - P[a + 1]) * u1, z = P[a + 2] + (P[b + 2] - P[a + 2]) * u0 + (P[c + 2] - P[a + 2]) * u1;
                        double e = Math.Abs(Bilinear(h, S, X0, Z1, RES, x, z) - src.lift - y);
                        if (!(e <= worst)) worst = e;
                    }
                int bin = 0; while (bin < lim.Length && worst > lim[bin]) bin++;
                areaBy[bin] += src.ar[t];
                if (worst <= UxCommon.FR_RUT_FIT_FT) { on[t] = true; nOn++; aOn += src.ar[t]; if (own) { mOn[src.cm[t]]++; mAreaOn[src.cm[t]] += src.ar[t]; } }
            }
            var cov = new double[S * S];
            int[] f = Subset(I, on, true);
            RasterInto(P, f, f.Length / 3, X0, Z1, RES, S, S, true, cov, null, jobs, cancel);
            px = new byte[S * S]; long nPx = 0;
            for (int i = 0; i < px.Length; i++) if (Finite(cov[i])) { px[i] = 1; nPx++; }
            // GROUND_LOW_FILE: the lowest ground triangle (any facing, carried or not) over each sample, lifted
            RasterInto(P, I, src.nt, X0, Z1, RES, S, S, false, cov, null, jobs, cancel);
            low = new float[S * S]; long nLayer = 0, nLayerCourse = 0;
            for (int i = 0; i < low.Length; i++)
            {
                low[i] = Finite(cov[i]) ? (float)(cov[i] + src.lift) : float.NaN;
                if (low[i] < h[i] - UxCommon.FR_RUT_DIP_FT) { nLayer++; if (px[i] != 0) nLayerCourse++; }
            }
            var hist = new JObj();
            for (int k = 0; k <= lim.Length; k++) hist.Set(k < lim.Length ? "<=" + G(lim[k]) : ">" + G(lim[lim.Length - 1]), Math.Round(areaBy[k]));
            rec = new JObj().Set("tris_course", nCourse).Set("tris_on", nOn).Set("tris_not_up", nDown).Set("area_course_ft2", Math.Round(aCourse)).Set("area_on_ft2", Math.Round(aOn))
                .Set("pixels", nPx).Set("fit_ft", UxCommon.FR_RUT_FIT_FT).Set("area_ft2_by_worst_miss_ft", hist).Set("file", COURSE_HF_FILE)
                .Set("rule", "UxCommon.FrRutWorlds: a course triangle (UxCommon.IsFrCourseMaterial) the ground grid follows within the fit at 15 points rides on the heightfield and is no terrain part");
            rec.Set("ground_low", new JObj().Set("file", GROUND_LOW_FILE).Set("samples_with_ground_over_" + G(UxCommon.FR_RUT_DIP_FT) + "_ft_under_the_grid", nLayer).Set("of_them_course_samples", nLayerCourse)
                .Set("rule", "the lowest ground triangle over each sample: UxBuildTrack.RutHeights keeps the heightfield under it off the course"));
            if (own)
            {
                var bm = new JObj();
                for (int k = 0; k < src.mats.Count; k++)
                    if (mTris[k] > 0) bm.Set(src.mats[k], new JObj().Set("tris", mTris[k]).Set("tris_on", mOn[k]).Set("area_ft2", Math.Round(mArea[k])).Set("area_on_ft2", Math.Round(mAreaOn[k])));
                rec.Set("course_rule", UxCommon.FrRutCourseRule(src.lv)).Set("by_material", bm);
                if (keepBox != null)
                    rec.Set("keep_mesh_box", new JObj().Set("box_x0_x1_z0_z1", new List<object> { keepBox[0], keepBox[1], keepBox[2], keepBox[3] }).Set("tris", nBox).Set("area_ft2", Math.Round(aBox))
                        .Set("why", "the freestyle compound stays mesh, as on Del Sol (the owner, 2026-11-20)"));
            }
            return on;
        }
        static JObj Fidelity(Source src, float[] hf, bool[] excl, int n = 200000, uint seed = 2)
        {
            double[] P = src.P; int[] I = src.I;
            int HF_SIZE = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            var up = new List<int>();
            for (int t = 0; t < src.nt; t++) if (!excl[t] && src.ny[t] > UP_NY && src.ar[t] > 0 && src.inner[t]) up.Add(t);      // DESIGN 24: inside the square
            var w = new double[up.Count]; for (int i = 0; i < w.Length; i++) w[i] = src.ar[up[i]];
            double total = UxNp.Sum(w);
            var cdf = new double[w.Length]; double acc = 0;
            for (int i = 0; i < w.Length; i++) { double p = w[i] / total; acc = i == 0 ? p : acc + p; cdf[i] = acc; }
            double last = cdf[cdf.Length - 1]; for (int i = 0; i < cdf.Length; i++) cdf[i] /= last;
            var rng = new UxImaging.Pcg64(seed);
            var pick = new int[n];
            for (int i = 0; i < n; i++)
            {
                double u = rng.NextDouble();
                int lo = 0, hi = cdf.Length;                      // searchsorted(side='right'): the first cdf > u
                while (lo < hi) { int mid = (lo + hi) >> 1; if (cdf[mid] <= u) lo = mid + 1; else hi = mid; }
                pick[i] = up[lo];
            }
            float[] h = hf;                                   // read as float64 (Bilinear)
            var err = new double[n];
            for (int i = 0; i < n; i++)
            {
                double u0 = rng.NextDouble(), u1 = rng.NextDouble();
                if (u0 + u1 > 1) { u0 = 1 - u0; u1 = 1 - u1; }
                int a = 3 * I[3 * pick[i]], b = 3 * I[3 * pick[i] + 1], c = 3 * I[3 * pick[i] + 2];
                double x = P[a] + (P[b] - P[a]) * u0 + (P[c] - P[a]) * u1, y = P[a + 1] + (P[b + 1] - P[a + 1]) * u0 + (P[c + 1] - P[a + 1]) * u1, z = P[a + 2] + (P[b + 2] - P[a + 2]) * u0 + (P[c + 2] - P[a + 2]) * u1;
                err[i] = Math.Abs(Bilinear(h, HF_SIZE, X0, Z1, HF_RES, x, z) - src.lift - y);
            }
            var sq = new double[n]; double mx = double.NegativeInfinity; long o5 = 0, o6 = 0;
            for (int i = 0; i < n; i++) { sq[i] = err[i] * err[i]; if (err[i] > mx) mx = err[i]; if (err[i] > 0.5) o5++; if (err[i] > 0.6) o6++; }
            double rms = Math.Sqrt(UxNp.Sum(sq) / n);
            Array.Sort(err);
            return new JObj().Set("n", (long)n).Set("rms", rms).Set("p99", UxImaging.PercentileSorted(err, 99)).Set("max", mx).Set("over_0_5ft", o5).Set("over_0_6ft", o6);
        }

        // ===================================================================================================== least squares
        /// np.linalg.lstsq(X, Y, rcond=None)[0] for X (n, 3), Y (n, m): Householder QR, then a Jacobi SVD of R with numpy's cut-off
        /// (singular values below eps * max(n, 3) * the largest are dropped: the minimum-norm solution). LAPACK's dgelsd rounds
        /// differently: the result agrees with numpy's to about 1e-13 relative, not bit for bit.
        static double[] Lstsq(double[] X, double[] Y, int n, int m)
        {
            var coef = new double[3 * m];
            if (n == 0) return coef;
            var A = (double[])X.Clone(); var B = (double[])Y.Clone();
            int rank = Math.Min(n, 3);
            for (int k = 0; k < rank; k++)
            {
                double norm = 0; for (int i = k; i < n; i++) norm += A[3 * i + k] * A[3 * i + k];
                norm = Math.Sqrt(norm);
                if (norm == 0) continue;
                double alpha = A[3 * k + k] > 0 ? -norm : norm;
                double v0 = A[3 * k + k] - alpha;
                double vnorm2 = v0 * v0; for (int i = k + 1; i < n; i++) vnorm2 += A[3 * i + k] * A[3 * i + k];
                if (vnorm2 == 0) continue;
                for (int j = k + 1; j < 3; j++)
                {
                    double s = v0 * A[3 * k + j]; for (int i = k + 1; i < n; i++) s += A[3 * i + k] * A[3 * i + j];
                    s = 2 * s / vnorm2;
                    A[3 * k + j] -= s * v0; for (int i = k + 1; i < n; i++) A[3 * i + j] -= s * A[3 * i + k];
                }
                for (int j = 0; j < m; j++)
                {
                    double s = v0 * B[m * k + j]; for (int i = k + 1; i < n; i++) s += A[3 * i + k] * B[m * i + j];
                    s = 2 * s / vnorm2;
                    B[m * k + j] -= s * v0; for (int i = k + 1; i < n; i++) B[m * i + j] -= s * A[3 * i + k];
                }
                A[3 * k + k] = alpha; for (int i = k + 1; i < n; i++) A[3 * i + k] = 0;
            }
            // R (3 x 3, zero rows when n < 3) = U S V^T by one-sided Jacobi on R's columns
            var R = new double[9]; for (int i = 0; i < Math.Min(n, 3); i++) for (int j = i; j < 3; j++) R[3 * i + j] = A[3 * i + j];
            var V = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            for (int sweep = 0; sweep < 60; sweep++)
            {
                bool rotated = false;
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        double app = 0, aqq = 0, apq = 0;
                        for (int i = 0; i < 3; i++) { app += R[3 * i + p] * R[3 * i + p]; aqq += R[3 * i + q] * R[3 * i + q]; apq += R[3 * i + p] * R[3 * i + q]; }
                        if (apq == 0 || Math.Abs(apq) <= 1e-17 * Math.Sqrt(app * aqq)) continue;
                        rotated = true;
                        double zeta = (aqq - app) / (2 * apq);
                        double t = (zeta >= 0 ? 1.0 : -1.0) / (Math.Abs(zeta) + Math.Sqrt(1 + zeta * zeta));
                        double cs = 1 / Math.Sqrt(1 + t * t), sn = cs * t;
                        for (int i = 0; i < 3; i++)
                        {
                            double rp = R[3 * i + p], rq = R[3 * i + q];
                            R[3 * i + p] = cs * rp - sn * rq; R[3 * i + q] = sn * rp + cs * rq;
                            double vp = V[3 * i + p], vq = V[3 * i + q];
                            V[3 * i + p] = cs * vp - sn * vq; V[3 * i + q] = sn * vp + cs * vq;
                        }
                    }
                if (!rotated) break;
            }
            var sv = new double[3]; double smax = 0;
            for (int j = 0; j < 3; j++) { double s = 0; for (int i = 0; i < 3; i++) s += R[3 * i + j] * R[3 * i + j]; sv[j] = Math.Sqrt(s); if (sv[j] > smax) smax = sv[j]; }
            double cut = 2.220446049250313e-16 * Math.Max(n, 3) * smax;
            for (int c = 0; c < m; c++)
                for (int j = 0; j < 3; j++)
                {
                    if (!(sv[j] > cut) || sv[j] == 0) continue;
                    double ub = 0; for (int i = 0; i < Math.Min(n, 3); i++) ub += R[3 * i + j] * B[m * i + c];      // (U^T b)_j * s_j
                    double f = ub / (sv[j] * sv[j]);
                    for (int i = 0; i < 3; i++) coef[m * i + c] += V[3 * i + j] * f;
                }
            return coef;
        }
        /// sqrt(((X @ coef - uv) ** 2).mean()) for X (n, 3), coef (3, m), uv (n, m).
        static double Residual(double[] X, double[] coef, double[] uv, int n, int m)
        {
            if (n == 0) return UxNp.NaN;
            var sq = new double[n * m];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                {
                    double s = X[3 * i] * coef[j]; s = UxNp.Fma(X[3 * i + 1], coef[m + j], s); s = UxNp.Fma(X[3 * i + 2], coef[2 * m + j], s);
                    double d = s - uv[m * i + j];
                    sq[m * i + j] = d * d;
                }
            return Math.Sqrt(UxNp.Sum(sq) / (n * m));
        }
        static int[] UniqueVerts(int[] tris)
        {
            var seen = new SortedSet<int>(tris);
            var o = new int[seen.Count]; seen.CopyTo(o);
            return o;
        }

        // ===================================================================================================== requests
        /// material_requests: one request per terrain material that has excluded render triangles (named UXT_<material>).
        static JObj MaterialRequests(Source src, Hf hfr, out List<KeyValuePair<string, string>> gen)
        {
            var reqs = new JObj(); gen = new List<KeyValuePair<string, string>>();
            var roles = TextureRoles(src);
            var ks = new SortedSet<int>();
            for (int i = 0; i < src.nt; i++) if (hfr.excl[i] && src.rtri[i] >= 0) ks.Add(src.rM[src.rtri[i]]);
            EXCLUDE.TryGetValue(src.lv.disc, out string[] exNames); exNames = exNames ?? new string[0];
            // an all-mesh world: a ground material with a diffuse texture of its own (a road, the national's ruts, a gravel pit: the first
            // texture that the world's main ground material, the one with the most triangles, does not use; not a normal map, a parallax
            // map or a near-detail overlay "..ntd..") names it as 'own_texture' and keeps Untamed's UV0, so UxPartLook can draw it with it
            int refK = -1; List<string> refTex = null;
            // (+ an authored oval: only its part materials, UxAuthored.PartMaterials, take an own texture)
            string[] ovalOwn = UxAuthored.PartMaterials(src.lv);
            if (UxCommon.IsFrMeshGround(src.lv) || ovalOwn.Length > 0)
            {
                var cnt = new long[src.mats.Count]; foreach (int c in src.cm) if (c >= 0) cnt[c]++;
                for (int k = 0; k < cnt.Length; k++) if (refK < 0 || cnt[k] > cnt[refK]) refK = k;
                if (refK >= 0) refTex = src.MaterialTexturesLower(refK);
            }
            foreach (int k in ks)
            {
                string name = src.mats[k], role = MaterialRole(name);
                List<string> texs = src.MaterialTexturesLower(k);
                if (texs.Count == 0 && UxCommon.IsCompoundWorld(src.lv))
                {   // the loading compound's UI_Indoor_LogEnds has no texture (a vertex-colour shader): drawn with its logs' bark
                    for (int k2 = 0; k2 < src.mats.Count && texs.Count == 0; k2++)
                        if (MaterialRole(src.mats[k2]) == "log") texs = new List<string>(src.MaterialTexturesLower(k2));
                }
                JObj st = src.MaterialStates(k);
                bool fitsUv0 = false;
                var m = src.T.materials[k];
                if (m.tris.Length > 0)
                {
                    int[] used = UniqueVerts(m.tris); int n = used.Length;
                    var X = new double[3 * n]; var uv = new double[2 * n];
                    for (int i = 0; i < n; i++) { X[3 * i] = m.pos[3 * used[i]]; X[3 * i + 1] = m.pos[3 * used[i] + 2]; X[3 * i + 2] = 1; uv[2 * i] = m.uv0[2 * used[i]]; uv[2 * i + 1] = m.uv0[2 * used[i] + 1]; }
                    double[] coef = Lstsq(X, uv, n, 2);
                    double res = Residual(X, coef, uv, n, 2);
                    double s0 = Math.Max(Math.Abs(coef[0]), Math.Abs(coef[2])) * 1024, s1 = Math.Max(Math.Abs(coef[1]), Math.Abs(coef[3])) * 1024;
                    fitsUv0 = res < 0.05 && s0 < 4.0 && s1 < 4.0;
                }
                bool isExclMat = Array.IndexOf(exNames, name) >= 0;
                string template, uv0, note; var textures = new List<string>(); string ownTex = null;
                if (role == "dirt" && refTex != null && k != refK && (ovalOwn.Length == 0 || Array.IndexOf(ovalOwn, name) >= 0))
                    foreach (string t in texs)
                        if (!refTex.Contains(t) && (roles.Get(t) as string ?? "other") == "other" && !t.Contains("norm") && !t.Contains("parallax") && !t.Contains("ntd") && !t.EndsWith("_n", StringComparison.Ordinal)) { ownTex = t; break; }
                if (role == "dirt")
                {
                    bool hasRuts = texs.Contains(RutsTex(src.lv));
                    string gname = "UXT_" + src.lv.shortName + "_Dirt" + (hasRuts ? "Ruts" : "Base");
                    SetPair(gen, gname, hasRuts ? "ruts" : "base");
                    if (hasRuts && texs.Contains("ui_indoor_ruts01_norm")) { template = "Template_Diffuse_Nrm"; textures.Add(gname); textures.Add("ui_indoor_ruts01_norm"); }
                    else { template = "Template_Diffuse"; textures.Add(gname); }
                    uv0 = hasRuts || !fitsUv0 || ownTex != null ? "source_uv0" : "world_tiling_16ft";
                    note = (isExclMat ? "bridge deck" : "edge triangles of a kept material") + ": drawn with the generated tinted dirt texture (same look as the HF near the camera)";
                }
                else
                {
                    string diffuse = role == "rock" ? texs.Find(t => t.Contains("rock") && !t.Contains("norm")) : role == "log" ? texs.Find(t => t.Contains("bark")) : texs.Find(t => !t.Contains("norm"));
                    string normal = texs.Find(t => t.Contains("norm"));
                    if (diffuse == null) diffuse = texs.Find(t => !(roles.Get(t) as string == "normal")) ?? texs[0];
                    if (normal != null && role != "logend") { template = "Template_Diffuse_Nrm"; textures.Add(diffuse); textures.Add(normal); }
                    else { template = "Template_Diffuse"; textures.Add(diffuse); }
                    uv0 = "source_uv0";
                    note = "EC " + role + ": diffuse + normal from the Untamed material, UV0 = Untamed UV0";
                }
                var generated = new List<object>(); foreach (string t in textures) if (t.StartsWith("UXT_", StringComparison.Ordinal)) generated.Add(t);
                reqs.Set("UXT_" + name, new JObj().Set("template", template).Set("textures", new List<object>(textures)).Set("source_material", name)
                    .Set("source_textures", new List<object>(texs)).Set("role", role).Set("uv0", uv0)
                    .Set("uv1", role == "dirt" ? "hf_planar (TopDown coordinates)" : "source_uv1")
                    .Set("states", new JObj().Set("CULLMODE", st.Get("CULLMODE")).Set("ALPHATESTENABLE", st.Has("ALPHATESTENABLE") ? st.Get("ALPHATESTENABLE") : 0L).Set("ALPHABLENDENABLE", st.Has("ALPHABLENDENABLE") ? st.Get("ALPHABLENDENABLE") : 0L))
                    .Set("generated_textures", generated).Set("note", note));
                if (ownTex != null) ((JObj)reqs.Get("UXT_" + name)).Set("own_texture", ownTex);
            }
            return reqs;
        }
        static void SetPair(List<KeyValuePair<string, string>> d, string key, string value)
        {
            for (int i = 0; i < d.Count; i++) if (d[i].Key == key) { d[i] = new KeyValuePair<string, string>(key, value); return; }
            d.Add(new KeyValuePair<string, string>(key, value));
        }

        // ===================================================================================================== ground: roles, maps
        /// texture_roles: {texture (lower case): role} in first-seen order.
        static JObj TextureRoles(Source src)
        {
            var roles = new JObj();
            for (int k = 0; k < src.mats.Count; k++)
                foreach (string t in src.MaterialTextures(k))
                {
                    string n = Lower(t);
                    if (roles.Has(n)) continue;
                    string role;
                    if (n.Contains("norm")) role = "normal";
                    else if (TILING_SHARED.Contains(n)) role = "tiling";
                    else if (Regex.IsMatch(n, "specmask|trackmask|undershadow|loglines|logmarks", RX)) role = "other";
                    else if (Regex.IsMatch(n, "occ|_ao$", RX)) role = "occ";
                    else if (Regex.IsMatch(n, "tbase|_base$|_tex$", RX)) role = "base";
                    else if (Regex.IsMatch(n, "peaks|jumplips", RX)) role = "peaks";
                    else if (Regex.IsMatch(n, "mask|msk|masque", RX)) role = "mask";
                    else if (Regex.IsMatch(n, "light|shadow", RX)) role = "shadow";
                    else if (n == "editor_default_white") role = "white";
                    else role = "other";
                    roles.Set(n, role);
                }
            return roles;
        }
        /// The loading compound's log ends carry the logs' bark UVs; drawn with the arenas' stump top (a picture of a whole cut end) each
        /// end (a connected piece of the material) gets a planar UV across its own plane: its centre at (0.5, 0.5), its farthest vertex at
        /// 0.49 from it, so the cut face fills the picture as on the EnduroCross arenas' log ends.
        static void LogEndDiscUv(UxTerrainMaterial m)
        {
            int nv = m.pos.Length / 3, ntri = m.tris.Length / 3;
            var parent = new int[nv]; for (int i = 0; i < nv; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int t = 0; t < ntri; t++)
                for (int e = 1; e < 3; e++) { int a = Find(m.tris[3 * t]), b = Find(m.tris[3 * t + e]); if (a != b) parent[a] = b; }
            var groups = new Dictionary<int, List<int>>();
            for (int t = 0; t < ntri; t++) { int r = Find(m.tris[3 * t]); if (!groups.TryGetValue(r, out var l)) groups[r] = l = new List<int>(); l.Add(t); }
            foreach (var tl in groups.Values)
            {
                double nx = 0, ny = 0, nz = 0, cx = 0, cy = 0, cz = 0, area = 0;
                var verts = new HashSet<int>();
                foreach (int t in tl)
                {
                    int a = m.tris[3 * t], b = m.tris[3 * t + 1], c = m.tris[3 * t + 2];
                    double ux = m.pos[3 * b] - m.pos[3 * a], uy = m.pos[3 * b + 1] - m.pos[3 * a + 1], uz = m.pos[3 * b + 2] - m.pos[3 * a + 2];
                    double vx = m.pos[3 * c] - m.pos[3 * a], vy = m.pos[3 * c + 1] - m.pos[3 * a + 1], vz = m.pos[3 * c + 2] - m.pos[3 * a + 2];
                    double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx, A = Math.Sqrt(x * x + y * y + z * z) / 2;
                    // the faces of one end may wind either way: add each normal on the side of the first one
                    if (nx * x + ny * y + nz * z < 0) { x = -x; y = -y; z = -z; }
                    nx += x; ny += y; nz += z; area += A;
                    for (int q = 0; q < 3; q++) { int w = m.tris[3 * t + q]; cx += m.pos[3 * w] * A / 3; cy += m.pos[3 * w + 1] * A / 3; cz += m.pos[3 * w + 2] * A / 3; verts.Add(w); }
                }
                double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-12 || area < 1e-12) continue;
                nx /= nl; ny /= nl; nz /= nl; cx /= area; cy /= area; cz /= area;
                // the plane's axes: u across the world up (or x when the end faces up), v = n x u
                double ax = Math.Abs(ny) < 0.9 ? 0 : 1, ay = Math.Abs(ny) < 0.9 ? 1 : 0;
                double uX = ay * nz, uY = -ax * nz, uZ = ax * ny - ay * nx;                  // a x n
                double ul = Math.Sqrt(uX * uX + uY * uY + uZ * uZ); uX /= ul; uY /= ul; uZ /= ul;
                double vX = ny * uZ - nz * uY, vY = nz * uX - nx * uZ, vZ = nx * uY - ny * uX;
                double r = 0;
                foreach (int w in verts)
                {
                    double dx = m.pos[3 * w] - cx, dy = m.pos[3 * w + 1] - cy, dz = m.pos[3 * w + 2] - cz;
                    double pu = dx * uX + dy * uY + dz * uZ, pv = dx * vX + dy * vY + dz * vZ;
                    r = Math.Max(r, Math.Sqrt(pu * pu + pv * pv));
                }
                if (r < 1e-6) continue;
                foreach (int w in verts)
                {
                    double dx = m.pos[3 * w] - cx, dy = m.pos[3 * w + 1] - cy, dz = m.pos[3 * w + 2] - cz;
                    m.uv0[2 * w] = (float)(0.5 + 0.49 * (dx * uX + dy * uY + dz * uZ) / r);
                    m.uv0[2 * w + 1] = (float)(0.5 + 0.49 * (dx * vX + dy * vY + dz * vZ) / r);
                }
            }
        }

        /// ruts_material: the kept terrain material that carries the ruts texture with the most triangles (-1 = none).
        static int RutsMaterial(Source src)
        {
            EXCLUDE.TryGetValue(src.lv.disc, out string[] ex); ex = ex ?? new string[0];
            int best = -1;
            for (int k = 0; k < src.mats.Count; k++)
            {
                if (Array.IndexOf(ex, src.mats[k]) >= 0) continue;
                if (src.MaterialTexturesLower(k).Contains(RutsTex(src.lv)) && (best < 0 || src.T.materials[k].TriCount > src.T.materials[best].TriCount)) best = k;
            }
            return best;
        }

        sealed class Fit { public double[] coef; public double residual; public double[] span; public bool planar; public int nverts; }
        sealed class UvMap { public string id; public double[] coef; public List<string> sources = new List<string>(); public int nverts; }

        /// planar_fits: per terrain material and UV set the least-squares planar fit uv = [x, z, 1] @ coef (3, 2).
        static List<Dictionary<string, Fit>> PlanarFits(Source src)
        {
            int HF_SIZE = src.g.size; double HF_RES = src.g.res;
            var o = new List<Dictionary<string, Fit>>();
            foreach (var m in src.T.materials)
            {
                var r = new Dictionary<string, Fit>(StringComparer.Ordinal);
                o.Add(r);
                if (m.tris.Length == 0) continue;
                int[] used = UniqueVerts(m.tris);
                foreach (string nm in new[] { "uv0", "uv1" })
                {
                    float[] uvs = nm == "uv0" ? m.uv0 : m.uv1;
                    var X = new List<double>(3 * used.Length); var uv = new List<double>(2 * used.Length);
                    foreach (int v in used)
                    {
                        double a = uvs[2 * v], b = uvs[2 * v + 1];
                        if (!Finite(a) || !Finite(b)) continue;
                        X.Add(m.pos[3 * v]); X.Add(m.pos[3 * v + 2]); X.Add(1.0); uv.Add(a); uv.Add(b);
                    }
                    int n = uv.Count / 2; double[] Xa = X.ToArray(), ua = uv.ToArray();
                    double[] coef = Lstsq(Xa, ua, n, 2);
                    double res = Residual(Xa, coef, ua, n, 2);
                    double[] span = { Math.Max(Math.Abs(coef[0]), Math.Abs(coef[2])) * (HF_SIZE * HF_RES), Math.Max(Math.Abs(coef[1]), Math.Abs(coef[3])) * (HF_SIZE * HF_RES) };
                    bool planar = res < 1e-3 && 0.5 < span[0] && 0.5 < span[1] && span[0] < 2.0 && span[1] < 2.0;
                    r[nm] = new Fit { coef = coef, residual = res, span = span, planar = planar, nverts = n };
                }
            }
            return o;
        }
        static bool SameMap(double[] a, double[] b)
        {
            double d0 = 0, d1 = 0;
            for (int i = 0; i < 4; i++) d0 = Math.Max(d0, Math.Abs(a[i] - b[i]));
            for (int i = 4; i < 6; i++) d1 = Math.Max(d1, Math.Abs(a[i] - b[i]));
            return d0 < 2e-5 && d1 < 2e-3;
        }
        /// candidate_maps: the distinct planar maps among the material UV sets + the terrain bbox map.
        static List<UvMap> CandidateMaps(Source src, List<Dictionary<string, Fit>> fits)
        {
            var maps = new List<UvMap>();
            for (int k = 0; k < fits.Count; k++)
                foreach (string nm in new[] { "uv0", "uv1" })
                {
                    if (!fits[k].TryGetValue(nm, out Fit f) || !f.planar) continue;
                    UvMap hit = maps.Find(mp => SameMap(mp.coef, f.coef));
                    if (hit == null) { var mp = new UvMap { id = "map" + Inv(maps.Count), coef = f.coef, nverts = f.nverts }; mp.sources.Add(src.mats[k] + ":" + nm); maps.Add(mp); }
                    else hit.sources.Add(src.mats[k] + ":" + nm);
                }
            double[] b0 = src.C.bmin, b1 = src.C.bmax;
            double sx = b1[0] - b0[0], sz = b1[2] - b0[2];
            double[] bbox = { 1 / sx, 0, 0, -1 / sz, -b0[0] / sx, b1[2] / sz };
            if (!maps.Exists(mp => SameMap(mp.coef, bbox))) { var mp = new UvMap { id = "map" + Inv(maps.Count), coef = bbox, nverts = 0 }; mp.sources.Add("trncol bbox"); maps.Add(mp); }
            return maps;
        }

        /// An image for sample_tex: (h, w, c) uint8 texels read as float32 / 255 (texture_rgba) or float64 values (c = 1).
        internal sealed class FImg
        {
            public int h, w, c; public byte[] b; public double[] d;
            /// The texel as texture_rgba gives it: uint8 / 255.0 in float32 (a table of the 256 values).
            public float F(long index) => s_u8[b[index]];
            static readonly float[] s_u8 = MakeTable();
            static float[] MakeTable() { var t = new float[256]; for (int i = 0; i < 256; i++) t[i] = i / 255f; return t; }
        }

        static FImg TextureRgba(Source src, string name)
        {
            byte[] dat = src.Data(name, "texture", out _);
            if (dat == null) return null;
            UxImage im = new UxTexture(dat).Rgba();
            return new FImg { h = im.h, w = im.w, c = im.c, b = im.data };
        }

        /// sample_tex(img, u, v)[..., ch]: bilinear, wrap; float32 texels are widened, the blend is float64.
        internal static double Sample(FImg img, int ch, double u, double v)
        {
            int H = img.h, W = img.w, C = img.c;
            double x = u * W - 0.5, y = v * H - 0.5;
            double xf = Math.Floor(x), yf = Math.Floor(y);
            double fx = x - xf, fy = y - yf;
            long x0 = (long)xf % W, y0 = (long)yf % H; if (x0 < 0) x0 += W; if (y0 < 0) y0 += H;
            long x1 = (x0 + 1) % W, y1 = (y0 + 1) % H;
            double a, b, c, d;
            if (img.b != null) { a = img.F((y0 * W + x0) * C + ch); b = img.F((y0 * W + x1) * C + ch); c = img.F((y1 * W + x0) * C + ch); d = img.F((y1 * W + x1) * C + ch); }
            else { a = img.d[(y0 * W + x0) * C + ch]; b = img.d[(y0 * W + x1) * C + ch]; c = img.d[(y1 * W + x0) * C + ch]; d = img.d[(y1 * W + x1) * C + ch]; }
            return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy;
        }
        /// apply_map(coef, x, z).
        internal static void ApplyMap(double[] coef, double x, double z, out double u, out double v)
        {
            u = x * coef[0] + z * coef[2] + coef[4];
            v = x * coef[1] + z * coef[3] + coef[5];
        }
        /// sampled(n)[..., ch] on the (size, size) grid of resolution res.
        static double[] SampleGrid(Grid g, FImg img, double[] coef, int ch, int size, double res, int jobs, CancellationToken cancel)
        {
            double X0 = g.x0, Z1 = g.z1, HF_RES = g.res;
            var o = new double[size * size];
            Parallel.For(0, size, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = cancel }, r =>
            {
                double z = Z1 - (r + 0.5) * res;
                for (int c = 0; c < size; c++)
                {
                    double x = X0 + (c + 0.5) * res;
                    ApplyMap(coef, x, z, out double u, out double v);
                    o[r * size + c] = Sample(img, ch, u, v);
                }
            });
            return o;
        }

        /// sampled(n)[..., :3].mean(-1) at one grid point: (r + g + b) / 3 of the three sampled channels.
        static double SampleRgbMean(FImg img, double[] coef, double x, double z)
        {
            ApplyMap(coef, x, z, out double u, out double v);
            return ((Sample(img, 0, u, v) + Sample(img, 1, u, v)) + Sample(img, 2, u, v)) / 3;
        }

        /// map_references: the reference images of the map test, 1 ft, inside the render footprint: the height, the ruts material's coverage
        /// and every material's coverage (Gaussian 2 px), each z-scored over the footprint ((v - mean) / std; kept only when std > 1e-9), in
        /// the dict-then-loop order of Python. Python holds every z-scored reference whole (2 + materials x 134 MB at 4096 px); here only the
        /// height reference, the material per pixel and each coverage reference's mean and std are kept: ChooseMaps rebuilds a coverage
        /// reference band by band (UxImaging.GaussianFilterRows), each value as the whole filter gives it.
        sealed class MapRefs
        {
            public int S, nf; public bool[] foot;
            /// The render material per pixel (-1: none), int16 as the national ground's material grid.
            public short[] mat;
            /// rowFoot[r]: the footprint pixels before row r (rowFoot[S] = nf); footprint pixel j is the j-th in raster order.
            public int[] rowFoot;
            /// The z-scored height reference (its first nf values), null when the height has no spread.
            public double[] heightZ;
            /// The coverage references in order: the material, the mean and the std of its values over the footprint.
            public readonly List<(int k, double mean, double std)> cover = new List<(int, double, double)>();
            /// The buffers of the banded coverage filter, shared by MapReferences and ChooseMaps (at most COVER_JOBS of them).
            public readonly ConcurrentBag<CoverScratch> pool = new ConcurrentBag<CoverScratch>();
            public int Count => (heightZ != null ? 1 : 0) + cover.Count;
            /// Rows per band of a coverage reference: about MAP_NODE values, so that a pairwise node is about one band.
            public int Band => MAP_NODE / S + 2;
            /// The row of footprint pixel j (0 <= j < nf).
            public int FootRow(int j)
            {
                int lo = 0, hi = S;
                while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (rowFoot[mid] <= j) lo = mid; else hi = mid; }
                return lo;
            }
        }
        /// The pairwise nodes the map test sums one at a time (UxNp.PairwiseNodes): 2 MB of float64 values per reference.
        const int MAP_NODE = 1 << 18;
        /// The most workers of the banded coverage filter: one worker's buffers are about 9 MB at 4096 px (the band of 82 rows, two of 66
        /// filtered rows and one node), so the shared pool stays near 72 MB whatever the thread count.
        const int COVER_JOBS = 8;

        /// Buffers of one worker of the banded coverage filter, reused through a pool (at most one per concurrent worker).
        sealed class CoverScratch
        {
            public readonly UxImaging.GaussianRowsScratch g = new UxImaging.GaussianRowsScratch(); public double[] rows = new double[0];
            double[] node;
            /// A buffer of one pairwise node (MAP_NODE values).
            public double[] Node() => node ?? (node = new double[MAP_NODE]);
        }
        static CoverScratch Take(ConcurrentBag<CoverScratch> pool) => pool.TryTake(out CoverScratch s) ? s : new CoverScratch();

        /// Coverage reference k (gaussian_filter((mat == k) as float64, 2)) on the rows rs .. rs + nrs - 1: the values of the footprint
        /// pixels with index at .. at + n - 1 among them go to dst[j - at].
        static void CoverageRows(MapRefs m, int k, int rs, int nrs, int at, int n, double[] dst, CoverScratch s)
        {
            int S = m.S; short[] mat = m.mat;
            if (s.rows.Length < nrs * S) s.rows = new double[nrs * S];
            double[] rows = s.rows;
            UxImaging.GaussianFilterRows((r, d, o) => { int b = r * S; for (int c = 0; c < S; c++) d[o + c] = mat[b + c] == k ? 1.0 : 0.0; }, S, S, 2.0, rs, nrs, rows, s.g);
            for (int r = rs; r < rs + nrs; r++)
            {
                int j = m.rowFoot[r], b = r * S, q = (r - rs) * S;
                if (m.rowFoot[r + 1] <= at || j >= at + n) continue;
                for (int c = 0; c < S; c++)
                {
                    if (!m.foot[b + c]) continue;
                    if (j >= at && j < at + n) dst[j - at] = rows[q + c];
                    j++;
                }
            }
        }

        /// Coverage reference k of the footprint pixels at .. at + n - 1 (one pairwise node) into dst[0 .. n), from the bands of their rows.
        static void CoverNode(MapRefs m, int k, int at, int n, double[] dst, CoverScratch s)
        {
            int ra = m.FootRow(at), rb = m.FootRow(at + n - 1), band = m.Band;
            for (int rs = ra; rs <= rb; rs += band) CoverageRows(m, k, rs, Math.Min(band, rb - rs + 1), at, n, dst, s);
        }

        static MapRefs MapReferences(Source src, int jobs)
        {
            int S = src.g.size, N = S * S; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            var m = new MapRefs { S = S, foot = new bool[N], rowFoot = new int[S + 1] };
            {
                // the raster's arrays become the references in place: the triangle per pixel -> its material, the top surface -> the
                // footprint's heights (compacted to the front), then z-scored
                var top = new double[N]; var tri = new int[N];
                RasterInto(src.rV, src.rF, src.rF.Length / 3, X0, Z1, HF_RES, S, S, true, top, tri, jobs, src.cancel);
                var mat = new short[N];
                for (int i = 0; i < N; i++) { m.foot[i] = Finite(top[i]); mat[i] = (short)(tri[i] >= 0 ? src.rM[tri[i]] : -1); }
                tri = null; m.mat = mat;
                for (int r = 0; r < S; r++) { int n = 0; for (int c = 0; c < S; c++) if (m.foot[r * S + c]) n++; m.rowFoot[r + 1] = m.rowFoot[r] + n; }
                int nf = m.nf = m.rowFoot[S];
                if (nf == 0) return m;                      // no footprint: no reference (Python: the std of nothing is NaN)
                int at = 0;
                for (int i = 0; i < N; i++) if (m.foot[i]) top[at++] = top[i];
                double mean = UxNp.Sum(top, 0, nf) / nf, std = Math.Sqrt(UxNp.SumSquaredDeviations(top, mean, 0, nf) / nf);      // v.mean(), v.std()
                if (std > 1e-9) { for (int i = 0; i < nf; i++) top[i] = (top[i] - mean) / std; m.heightZ = top; }
            }
            // each coverage reference's mean and std over the footprint, node by node (the node sums folded as numpy's pairwise sum folds
            // them: bit for bit the whole array's v.mean() and v.std()): the reference is filtered band by band twice (the values, then
            // their squared deviations from the mean) and never held whole
            var nodes = UxNp.PairwiseNodes(m.nf, MAP_NODE); var sums = new double[nodes.Count];
            var copts = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(jobs, COVER_JOBS), CancellationToken = src.cancel };
            double Fold(int k, double mean, bool dev)
            {
                Parallel.For(0, nodes.Count, copts, () => Take(m.pool), (ni, _, s) =>
                {
                    var (at, n) = nodes[ni]; double[] buf = s.Node();
                    CoverNode(m, k, at, n, buf, s);
                    sums[ni] = dev ? UxNp.SumSquaredDeviations(buf, mean, 0, n) : UxNp.Sum(buf, 0, n);
                    return s;
                }, s => m.pool.Add(s));
                return UxNp.PairwiseFold(m.nf, MAP_NODE, sums);
            }
            void Cover(int k)
            {
                src.cancel.ThrowIfCancellationRequested();
                if (Array.IndexOf(m.mat, (short)k) < 0) return;      // no pixel of k: a zero grid, std 0, never a reference
                double mean = Fold(k, 0, false) / m.nf, std = Math.Sqrt(Fold(k, mean, true) / m.nf);
                if (std > 1e-9) m.cover.Add((k, mean, std));
            }
            int rk = RutsMaterial(src);
            if (rk >= 0) Cover(rk);
            for (int k = 0; k < src.mats.Count; k++) Cover(k);
            return m;
        }

        /// choose_map for several textures at once: per texture, the planar map under which it correlates best (max |Pearson r| over RGB and
        /// the references). The correlation (a * r).mean() of every (texture, map, channel) with every reference is a pairwise sum over the
        /// footprint: it is taken node by node (UxNp.PairwiseNodes), so that each coverage reference is rebuilt once per node instead of being
        /// held whole, and folded as numpy's tree folds it. Each score is bit for bit Python's.
        static string[] ChooseMaps(Grid g, List<FImg> imgs, List<UvMap> maps, MapRefs m, int jobs, CancellationToken cancel, Action<double> done, out JObj[] scores)
        {
            int S = g.size, nf = m.nf; double X0 = g.x0, Z1 = g.z1, HF_RES = g.res;
            int T = imgs.Count, M = maps.Count, nc = 3 * M * T, R = m.Count, h0 = m.heightZ != null ? 1 : 0;
            var opts = new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = cancel };
            var copts = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(jobs, COVER_JOBS), CancellationToken = cancel };
            // the samples of combination ci (texture ci / 3M, map ci / 3 % M, channel ci % 3) of the footprint pixels at .. at + n - 1
            void Samples(int ci, int r, int at, int n, double[] dst)
            {
                FImg img = imgs[ci / (3 * M)]; double[] coef = maps[ci / 3 % M].coef; int ch = ci % 3;
                int j = m.rowFoot[r], b = r * S; double z = Z1 - (r + 0.5) * HF_RES;
                if (m.rowFoot[r + 1] <= at || j >= at + n) return;
                for (int c = 0; c < S; c++)
                {
                    if (!m.foot[b + c]) continue;
                    if (j >= at && j < at + n) { ApplyMap(coef, X0 + (c + 0.5) * HF_RES, z, out double u, out double v); dst[j - at] = Sample(img, ch, u, v); }
                    j++;
                }
            }
            var mean = new double[nc]; var std = new double[nc]; var live = new bool[nc];
            var nodes = nf > 0 ? UxNp.PairwiseNodes(nf, MAP_NODE) : new List<(int start, int n)>();
            int NN = nodes.Count;
            var part = new double[nc * R * NN];               // [(ci * R + k) * NN + node]: (a * r).sum() of one node
            if (nf > 0)
            {
                // the mean and std of every combination's samples (std < 1e-6: the channel is skipped), node by node as MapReferences
                // takes a coverage reference's: the node sums, then the squared deviations from the mean, folded per combination
                var bufs = new ConcurrentBag<double[]>(); var stat = new double[nc * NN]; var ns = new double[NN];
                void Stat(bool dev)
                {
                    Parallel.For(0, nc * NN, opts, () => bufs.TryTake(out double[] b) ? b : new double[MAP_NODE], (q, _, buf) =>
                    {
                        int ci = q / NN; var (at, n) = nodes[q % NN];
                        for (int r = m.FootRow(at), rb = m.FootRow(at + n - 1); r <= rb; r++) Samples(ci, r, at, n, buf);
                        stat[q] = dev ? UxNp.SumSquaredDeviations(buf, mean[ci], 0, n) : UxNp.Sum(buf, 0, n);
                        return buf;
                    }, b => bufs.Add(b));
                }
                Stat(false);
                for (int ci = 0; ci < nc; ci++) { Array.Copy(stat, ci * NN, ns, 0, NN); mean[ci] = UxNp.PairwiseFold(nf, MAP_NODE, ns) / nf; }
                Stat(true);
                for (int ci = 0; ci < nc; ci++)
                {
                    Array.Copy(stat, ci * NN, ns, 0, NN); std[ci] = Math.Sqrt(UxNp.PairwiseFold(nf, MAP_NODE, ns) / nf);
                    live[ci] = !(std[ci] < 1e-6);
                }
                var refNode = new double[R][]; for (int k = 0; k < R; k++) refNode[k] = new double[MAP_NODE];
                for (int ni = 0; ni < NN; ni++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var (at, n) = nodes[ni];
                    int ra = m.FootRow(at), rb = m.FootRow(at + n - 1);
                    if (h0 == 1) Array.Copy(m.heightZ, at, refNode[0], 0, n);
                    Parallel.For(0, m.cover.Count, copts, () => Take(m.pool), (kk, _, s) =>
                    {
                        var (k, mu, sd) = m.cover[kk]; double[] dst = refNode[h0 + kk];
                        CoverNode(m, k, at, n, dst, s);
                        for (int i = 0; i < n; i++) dst[i] = (dst[i] - mu) / sd;
                        return s;
                    }, s => m.pool.Add(s));
                    Parallel.For(0, nc, opts, () => bufs.TryTake(out double[] b) ? b : new double[MAP_NODE], (ci, _, buf) =>
                    {
                        if (!live[ci]) return buf;
                        for (int r = ra; r <= rb; r++) Samples(ci, r, at, n, buf);
                        double mu = mean[ci], sd = std[ci];
                        for (int i = 0; i < n; i++) buf[i] = (buf[i] - mu) / sd;
                        for (int k = 0; k < R; k++) part[(ci * R + k) * NN + ni] = UxNp.SumProduct(buf, refNode[k], 0, n);
                        return buf;
                    }, b => bufs.Add(b));
                    done?.Invoke((ni + 1.0) / NN);
                }
            }
            scores = new JObj[T]; var best = new string[T];
            var sums = new double[NN];
            for (int t = 0; t < T; t++)
            {
                scores[t] = new JObj();
                var raw = new List<KeyValuePair<string, double>>();
                for (int mp = 0; mp < M; mp++)
                {
                    double bs = 0.0;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int ci = (t * M + mp) * 3 + ch;
                        if (nf == 0 || !live[ci]) continue;
                        for (int k = 0; k < R; k++)
                        {
                            Array.Copy(part, (ci * R + k) * NN, sums, 0, NN);
                            double cv = Math.Abs(UxNp.PairwiseFold(nf, MAP_NODE, sums) / nf);
                            if (cv > bs) bs = cv;
                        }
                    }
                    raw.Add(new KeyValuePair<string, double>(maps[mp].id, bs));
                    scores[t].Set(maps[mp].id, UxNp.PyRound(bs, 4));
                }
                // max(sorted(scores), key=...): the first of the largest in name order
                raw.Sort((x, y) => string.CompareOrdinal(x.Key, y.Key));
                string bestId = raw[0].Key; double bv = raw[0].Value;
                foreach (var kv in raw) if (kv.Value > bv) { bv = kv.Value; bestId = kv.Key; }
                best[t] = bestId;
            }
            return best;
        }

        // ===================================================================================================== shader palette
        static int PyFind(byte[] hay, byte[] needle, int start)
        {
            if (start < 0) start = Math.Max(0, hay.Length + start);
            for (int i = start; i + needle.Length <= hay.Length; i++)
            {
                bool ok = true; for (int k = 0; k < needle.Length && ok; k++) ok = hay[i + k] == needle[k];
                if (ok) return i;
            }
            return -1;
        }
        /// shader_palette: the literal colour constants (multiples of 1/255) of terrain material k's Untamed pixel shader.
        static List<int[]> ShaderPalette(Source src, int k)
        {
            var o = new List<int[]>();
            string file = "shader/" + Lower(src.mats[k]) + ".shader";
            if (!src.disc.HasExtractFile(file)) return o;
            byte[] d = src.disc.ReadExtractFile(file, src.cancel);
            try
            {
                if (d.Length < 8) return o;
                uint cnt = UxBin.U32BE(d, 4); long q = 8; byte[] ps = null;
                for (uint i = 0; i < cnt; i++)
                {
                    if (q + 8 > d.Length) return o;
                    long nl = UxBin.U32BE(d, (int)q + 4); q += 8;
                    long end = Math.Min(q + nl, d.Length); int z = (int)q; while (z < end && d[z] != 0) z++;
                    string nm = UxBin.Latin1(d, (int)q, z - (int)q); q += nl;
                    if (q + 4 > d.Length) return o;
                    long sz = UxBin.U32BE(d, (int)q); q += 4;
                    if (nm == "SharedPixelShader") ps = UxBin.PySlice(d, (int)Math.Min(q, d.Length), (int)Math.Min(q + sz, d.Length));
                    q += sz;
                }
                if (ps == null) return o;
                int ia = PyFind(ps, Encoding.ASCII.GetBytes("ps_3_0"), 0);
                int j = PyFind(ps, new byte[] { 0, 0, 1, 0 }, ia);
                if (j + 8 > ps.Length || j + 4 < 0) return o;
                long mcs = UxBin.U32BE(ps, j + 4);
                long start = ps.Length - mcs;
                if (!(j + 8 <= start && start <= ps.Length)) return o;
                long nvec = (start - (j + 8)) / 16;
                for (long r = 0; r < nvec; r++)
                {
                    int at = (int)(start - 16 * nvec + 16 * r);
                    float c0 = UxBin.F32BE(ps, at), c1 = UxBin.F32BE(ps, at + 4), c2 = UxBin.F32BE(ps, at + 8);
                    float[] c = { c0, c1, c2 }; bool ok = true; var rgb = new int[3];
                    float mn = Math.Min(c0, Math.Min(c1, c2)), mx = Math.Max(c0, Math.Max(c1, c2));
                    for (int i = 0; i < 3 && ok; i++)
                    {
                        float s = c[i] * 255f; float rr = (float)Math.Round(s, MidpointRounding.ToEven);
                        ok = c[i] > 0.03f && c[i] < 1.0f && Math.Abs(s - rr) < 0.02f;
                        rgb[i] = (int)rr;
                    }
                    if (ok && (float)(mx - mn) > 0) o.Add(rgb);
                }
            }
            catch (IndexOutOfRangeException) { return new List<int[]>(); }
            catch (ArgumentException) { return new List<int[]>(); }
            return o;
        }
        static string PyTuples(List<int[]> pal)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < pal.Count; i++) { if (i > 0) sb.Append(", "); sb.Append('(').Append(Inv(pal[i][0])).Append(", ").Append(Inv(pal[i][1])).Append(", ").Append(Inv(pal[i][2])).Append(')'); }
            return sb.Append(']').ToString();
        }
        static int[] DirtTint(Source src, int rutsK, int[] over, out string source)
        {
            if (over != null && over.Length > 0) { source = "override"; return new[] { over[0], over[1], over[2] }; }
            var pal = new List<int[]>();
            var order = new List<int>(); if (rutsK >= 0) order.Add(rutsK);
            for (int k = 0; k < src.mats.Count; k++) if (k != rutsK) order.Add(k);
            foreach (int k in order)
                foreach (int[] c in ShaderPalette(src, k))
                    if (!pal.Exists(p => p[0] == c[0] && p[1] == c[1] && p[2] == c[2])) pal.Add(c);
            foreach (int[] c in pal)
            {
                double lum = 0.299 * c[0] + 0.587 * c[1] + 0.114 * c[2];
                if (c[0] >= c[1] && c[1] >= c[2] && (double)(c[0] - c[2]) / Math.Max(c[0], 1) > 0.15 && TINT_MIN_LUM <= lum && lum <= 200)
                {
                    source = "shader literal of " + (rutsK >= 0 ? "the ruts material" : "a terrain material") + " (palette " + PyTuples(pal) + ")";
                    return c;
                }
            }
            source = "default (shader palette " + PyTuples(pal) + " has no dirt colour)";
            return (int[])DEFAULT_TINT.Clone();
        }

        // ===================================================================================================== ground: lap, ruts
        /// lap_polyline: the lap's node positions (tdf07_to_reflex split / structure / lap_walk), closed?, global 5 (the lap length).
        static double[] LapPolyline(Source src, out bool closed, out double g5)
        {
            var (data, glob, secFields, secNodes) = ParseTdf(src);
            int First(List<(uint id, int at, int n)> items, uint id) { foreach (var it in items) if (it.id == id) return it.at; return -1; }
            int g9 = First(glob, 9); UxBin.Require(g9 >= 0, "tdf: no finish line (global 9)");
            int a = (int)UxBin.U32BE(data, g9 + 40), b = (int)UxBin.U32BE(data, g9 + 44);
            var lap = new List<(int s, int n)>(); closed = false;
            int total = 0; foreach (var s in secNodes) total += s.Count;
            int si = a, ni = b;
            for (int step = 0; step < total + 2; step++)
            {
                lap.Add((si, ni));
                ni++;
                if (ni >= secNodes[si].Count)
                {
                    int nx = -1; foreach (var f in secFields[si]) if (f.id == 14) { nx = (int)UxBin.U32BE(data, f.at + 4); break; }
                    if (nx < 0) break;
                    si = nx; ni = 0;
                }
                if (si == a && ni == b) { closed = true; break; }
            }
            var pts = new double[3 * lap.Count];
            for (int i = 0; i < lap.Count; i++)
            {
                int at = -1; foreach (var it in secNodes[lap[i].s][lap[i].n]) if (it.id == 21) at = it.at;        // node_dict: the last one
                UxBin.Require(at >= 0, "tdf: a lap node without a position (item 21)");
                for (int c = 0; c < 3; c++) pts[3 * i + c] = UxBin.F32BE(data, at + 4 * c);
            }
            int g5at = First(glob, 5); UxBin.Require(g5at >= 0, "tdf: no global 5");
            g5 = UxBin.F32BE(data, g5at);
            return pts;
        }

        /// fmx_lines (FREESTYLE.md): the Untamed AI freestyle lines (every section of AI/<Level>-fmx.tdf07 with at least 2 node positions) as
        /// open polylines, and their total length (per line the pairwise sum of the x / z segment lengths, the lines added in order).
        static List<double[]> FmxLines(Source src, out double total)
        {
            var lines = new List<double[]>(); total = 0.0;
            if (UxCommon.IsCompound(src.lv)) return lines;                                  // the loading compound has no AI line
            var (data, _, _, secNodes) = ParseTdf(src);
            foreach (var sec in secNodes)
            {
                var p = new List<double>();
                foreach (var node in sec)
                {
                    int at = -1; foreach (var it in node) if (it.id == 21) at = it.at;        // node_dict: the last one
                    if (at < 0) continue;
                    for (int c = 0; c < 3; c++) p.Add(UxBin.F32BE(data, at + 4 * c));
                }
                if (p.Count >= 6) lines.Add(UxCommon.ShiftPoints(p.ToArray(), src.lv));      // the crop frame (a freestyle world; the arenas: no shift)
            }
            foreach (var p in lines)
            {
                int n = p.Length / 3; var L = new double[n - 1];
                for (int i = 0; i < n - 1; i++)
                {
                    double dx = p[3 * (i + 1)] - p[3 * i], dz = p[3 * (i + 1) + 2] - p[3 * i + 2];
                    L[i] = Math.Sqrt(dx * dx + dz * dz);
                }
                total += UxNp.Sum(L, 0, L.Length);
            }
            return lines;
        }

        /// tdf07_to_reflex split + structure: the stream, the global items, and per section its fields and its nodes (each node = its
        /// items, item 20 first).
        static (byte[] data, List<(uint id, int at, int n)> glob, List<List<(uint id, int at, int n)>> secFields, List<List<List<(uint id, int at, int n)>>> secNodes) ParseTdf(Source src)
        {
            byte[] data = src.disc.ReadTdf(src.cancel);
            int bas;
            if (data.Length >= 0x20 && UxBin.U32LE(data, 0) == (uint)(data.Length - 4) && UxBin.U32BE(data, 0x18) == 260) bas = 4;
            else if (data.Length >= 0x1c && UxBin.U32BE(data, 0x14) == 260) bas = 0;
            else throw new UxException("not a TDF: no 260-byte path field at 0x14 (tdf07) or 0x18 (Reflex)");
            int p = bas + 24 + (int)UxBin.U32BE(data, bas + 20);
            // structure(items): globals, then sections (item 11) of fields and nodes (item 20)
            var glob = new List<(uint id, int at, int n)>();
            var secFields = new List<List<(uint id, int at, int n)>>(); var secNodes = new List<List<List<(uint id, int at, int n)>>>();
            List<(uint id, int at, int n)> curNode = null; int curSec = -1;
            while (p + 8 <= data.Length)
            {
                uint id = UxBin.U32BE(data, p), s = UxBin.U32BE(data, p + 4);
                int n = s == 0x10 ? 12 : (int)s;
                if (n < 0 || p + 8 + (long)n > data.Length) throw new UxException("truncated item " + id + " at 0x" + p.ToString("x"));
                var it = (id, p + 8, n);
                if (id == 11) { secFields.Add(new List<(uint, int, int)>()); secNodes.Add(new List<List<(uint, int, int)>>()); curSec = secFields.Count - 1; curNode = null; }
                else if (id == 20) { UxBin.Require(curSec >= 0, "tdf: a node before any section"); curNode = new List<(uint, int, int)> { it }; secNodes[curSec].Add(curNode); }
                else if (curNode != null) curNode.Add(it);
                else if (curSec >= 0) secFields[curSec].Add(it);
                else glob.Add(it);
                p += 8 + n;
            }
            if (p != data.Length) throw new UxException("stream does not end on an item (" + (data.Length - p) + " trailing bytes)");
            return (data, glob, secFields, secNodes);
        }

        /// lap_distance: the distance (ft) from every grid pixel centre to the closed lap polyline.
        static double[] LapDistance(Grid g, double[] pts, int size, double res) => LapDistance(g, new List<double[]> { pts }, true, size, res);
        /// lap_distance over polylines: one closed lap, or (FREESTYLE.md) several open polylines. A lap that misses the grid (a national's
        /// unshifted tdf) leaves no feature: scipy's distances to the phantom feature at (-1, 0) (UxNd.DistanceTransformEdt).
        static double[] LapDistance(Grid g, List<double[]> lines, bool closed, int size, double res)
        {
            double X0 = g.x0, Z1 = g.z1, HF_RES = g.res;
            var m = new bool[size * size];
            foreach (double[] pts in lines)
            for (int i = 0, np = pts.Length / 3, nseg = closed ? pts.Length / 3 : pts.Length / 3 - 1; i < nseg; i++)
            {
                int j = (i + 1) % np;
                double px = pts[3 * i], pz = pts[3 * i + 2], qx = pts[3 * j], qz = pts[3 * j + 2];
                double Lh = Math.Sqrt((qx - px) * (qx - px) + (qz - pz) * (qz - pz));
                int n = Math.Max(2, (int)(Lh / (res / 2)) + 1);
                double step = 1.0 / (n - 1);
                for (int k = 0; k < n; k++)
                {
                    double t = k == n - 1 ? 1.0 : k * step;         // np.linspace(0, 1, n)
                    double sx = px + (qx - px) * t, sz = pz + (qz - pz) * t;
                    double c = Math.Floor((sx - X0) / res), r = Math.Floor((Z1 - sz) / res);
                    if (c >= 0 && c < size && r >= 0 && r < size) m[(int)r * size + (int)c] = true;
                }
            }
            var not = new bool[m.Length]; for (int i = 0; i < not.Length; i++) not[i] = !m[i];
            double[] d = UxNd.DistanceTransformEdtDistances(not, size, size);
            for (int i = 0; i < d.Length; i++) d[i] *= res;
            return d;
        }

        /// ruts_test of one mask channel: sums over the footprint and over the pixels within RUTS_NEAR_FT of the lap. The channel is
        /// float64 (the sampled TMask) or float32 (the final mask).
        static JObj RutsChannel(char name, double[] d64, float[] f32, bool[] foot, bool[] near, long nFoot, long nNear)
        {
            double tot, nearSum;
            if (d64 != null)
            {
                var a = new double[nFoot]; var b = new double[nNear]; int ia = 0, ib = 0;
                for (int i = 0; i < foot.Length; i++) { if (foot[i]) a[ia++] = d64[i]; if (near[i]) b[ib++] = d64[i]; }
                tot = UxNp.Sum(a); nearSum = UxNp.Sum(b);
            }
            else
            {
                var a = new float[nFoot]; var b = new float[nNear]; int ia = 0, ib = 0;
                for (int i = 0; i < foot.Length; i++) { if (foot[i]) a[ia++] = f32[i]; if (near[i]) b[ib++] = f32[i]; }
                tot = UxNp.Sum(a); nearSum = UxNp.Sum(b);
            }
            double area = (double)nNear / Math.Max(nFoot, 1);
            double frac = tot > 0 ? nearSum / tot : 0.0;
            return new JObj().Set("channel", name.ToString()).Set("mass_fraction_near", UxNp.PyRound(frac, 4)).Set("area_fraction_near", UxNp.PyRound(area, 4))
                .Set("enrichment", area > 0 && tot > 0 ? UxNp.Round(frac / area, 3) : 0.0)             // round(np.float64, 3): numpy's rounding
                .Set("coverage", UxNp.Round(tot / Math.Max(nFoot, 1), 4));
        }

        // ===================================================================================================== tiling textures
        /// is_grey: the channel means (float32, summed row by row) differ by less than 0.05.
        static bool IsGrey(FImg img)
        {
            long n = (long)img.h * img.w; float mn = float.PositiveInfinity, mx = float.NegativeInfinity;
            for (int ch = 0; ch < 3; ch++)
            {
                float s = 0; for (long i = 0; i < n; i++) s = (float)(s + img.F(i * img.c + ch));
                float mean = (float)((double)s / n);
                if (mean < mn) mn = mean; if (mean > mx) mx = mean;
            }
            return (double)(float)(mx - mn) < 0.05;
        }
        /// tint_texture + the uint8 conversion of to_tile: a grey tiling texture tinted by luminance (lum / mean(lum) * tint, clipped),
        /// or the texture's own RGB.
        static UxImage TileRgb(FImg img, int[] tint, bool grey)
        {
            int H = img.h, W = img.w, C = img.c; var o = new byte[H * W * 3];
            if (!grey)
            {
                for (int i = 0; i < H * W; i++) for (int ch = 0; ch < 3; ch++) o[3 * i + ch] = U8(img.F(i * C + ch));
                return new UxImage(o, H, W, 3);
            }
            // lum = img[..., :3] @ float32(0.299, 0.587, 0.114): cblas_sgemv on the reference machine, per row of W pixels
            float w0 = 0.299f, w1 = 0.587f, w2 = 0.114f;
            var lum = new float[H * W];
            for (int i = 0; i < H * W; i++)
            {
                float r = img.F(i * C), g = img.F(i * C + 1), b = img.F(i * C + 2);
                lum[i] = W == 1 ? UxNp.Fma(b, w2, UxNp.Fma(g, w1, (float)(r * w0))) : UxNp.Fma(b, w2, UxNp.Fma(r, w0, (float)(g * w1)));
            }
            float mean = (float)((double)UxNp.Sum(lum) / lum.Length);
            float div = (float)Math.Max((double)mean, 1e-6);
            var t = new float[3]; for (int ch = 0; ch < 3; ch++) t[ch] = (float)((float)tint[ch] / 255f);
            for (int i = 0; i < H * W; i++)
            {
                float k = (float)(lum[i] / div);
                for (int ch = 0; ch < 3; ch++) o[3 * i + ch] = U8((float)(k * t[ch]));
            }
            return new UxImage(o, H, W, 3);
        }
        /// (np.clip(v, 0, 1) * 255 + 0.5).astype(np.uint8) of a float32.
        static byte U8(float v)
        {
            v = v < 0f ? 0f : v > 1f ? 1f : v;
            return (byte)(int)(float)((float)(v * 255f) + 0.5f);
        }
        static byte U8(double v)
        {
            v = v < 0 ? 0 : v > 1 ? 1 : v;
            return (byte)(int)(v * 255 + 0.5);
        }
        /// to_tile: a non-square texture is first tiled along its short axis, then resized to size x size (LANCZOS).
        static UxImage ToTile(UxImage im, int size)
        {
            int H = im.h, W = im.w;
            if (H != W)
            {
                if (H > W && H % W == 0)
                {
                    int rep = H / W; var d = new byte[H * W * rep * 3];
                    for (int y = 0; y < H; y++) for (int k = 0; k < rep; k++) Buffer.BlockCopy(im.data, y * W * 3, d, (y * W * rep + k * W) * 3, W * 3);
                    im = new UxImage(d, H, W * rep, 3);
                }
                else if (W > H && W % H == 0)
                {
                    int rep = W / H; var d = new byte[H * rep * W * 3];
                    for (int k = 0; k < rep; k++) Buffer.BlockCopy(im.data, 0, d, k * H * W * 3, H * W * 3);
                    im = new UxImage(d, H * rep, W, 3);
                }
            }
            if (im.w != size || im.h != size) im = UxPil.Resize(im, size, size, UxPil.Filter.Lanczos);
            return im;
        }
        /// np.asarray(im, np.float32).reshape(-1, 3).mean(0) / 255.0 (float32).
        static float[] TileMean(UxImage im)
        {
            long n = (long)im.w * im.h; var o = new float[3];
            for (int ch = 0; ch < 3; ch++)
            {
                float s = 0; for (long i = 0; i < n; i++) s = (float)(s + im.data[i * 3 + ch]);
                o[ch] = (float)((float)((double)s / n) / 255f);
            }
            return o;
        }

        /// write_pc_dxt1: an RGB image as a Reflex PC v4 DXT1 .texture with a full mip chain (each mip resized from the full image).
        static byte[] PcDxt1(UxImage im)
        {
            int w = im.w, h = im.h; int n = 1; while ((1 << n) <= Math.Max(w, h)) n++;         // int(np.log2(max(w, h))) + 1
            var payload = new List<byte[]>(); var table = new List<(int size, int pitch)>();
            for (int i = 0; i < n; i++)
            {
                int mw = Math.Max(1, w >> i), mh = Math.Max(1, h >> i);
                UxImage cur = i == 0 ? im : UxPil.Resize(im, mw, mh, UxPil.Filter.Lanczos);
                byte[] b = UxPil.BcEncode(cur, false);
                payload.Add(b); table.Add((b.Length, UxTex.PcPitch(UxTex.PC_DXT1, mw)));
            }
            byte[] data = UxTex.BuildPc(new List<(int mips, int w, int h, byte[] fmt)> { (n, w, h, UxTex.PC_DXT1) }, table, payload);
            var t = new UxPcTexture(data);
            UxBin.Require(t.end == data.Length && t.recs[0].mips == n && t.recs[0].w == w && t.recs[0].h == h, "generated texture does not re-read");
            return data;
        }

        // ===================================================================================================== contact test
        sealed class Prop { public double[] M, cen, ex; }
        /// contact_props: the large static placed models (keep / demote CollisionRSData / ModelRSData) for the object-contact test.
        static List<Prop> ContactProps(Source src)
        {
            var surf = new Dictionary<string, JObj>(StringComparer.Ordinal);
            if (src.closure.Get("surface") is JObj sc)
                foreach (var kv in sc.items)
                {
                    var rec = UxJson.Obj(kv.Value);
                    var names = new List<string> { kv.Key };
                    if (rec.Get("ref_names") is List<object> rn) foreach (object x in rn) names.Add(System.Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture));
                    foreach (string nm in names) { string k = Lower(nm); if (!surf.ContainsKey(k)) surf[k] = rec; }
                }
            var cache = new Dictionary<string, double[]>(StringComparer.Ordinal); var o = new List<Prop>();
            foreach (object eo in UxJson.Arr(src.lj.Get("entities")))
            {
                var e = UxJson.Obj(eo);
                string cls = e.Get("cls") as string, type = e.Get("type") as string;
                if ((cls != "keep" && cls != "demote") || (type != "CollisionRSData" && type != "ModelRSData")) continue;
                var props = UxJson.Obj(e.Get("props") ?? throw new UxException("entity without props"));
                string sa = (props.Get("SurfaceAsset") as JObj)?.Get("asset") as string;
                if (string.IsNullOrEmpty(sa) || !surf.TryGetValue(Lower(sa), out JObj rec)) continue;
                string file = UxJson.Str(rec.Get("file"));
                if (!cache.TryGetValue(file, out double[] b))
                {
                    b = null;
                    try
                    {
                        var gs = UxMesh.ReadSurface(src.disc.ReadExtractFile(file, src.cancel));
                        double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
                        bool any = false;
                        foreach (var g in gs)
                        {
                            if (g.pos == null) continue;
                            for (int i = 0; i + 2 < g.pos.Length; i += 3)
                            {
                                double x = g.pos[i], y = g.pos[i + 1], z = g.pos[i + 2];
                                if (!Finite(x) || !Finite(y) || !Finite(z)) continue;
                                any = true;
                                if (x < lo[0]) lo[0] = x; if (x > hi[0]) hi[0] = x; if (y < lo[1]) lo[1] = y; if (y > hi[1]) hi[1] = y; if (z < lo[2]) lo[2] = z; if (z > hi[2]) hi[2] = z;
                            }
                        }
                        if (any) b = new[] { (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2, (hi[0] - lo[0]) / 2, (hi[1] - lo[1]) / 2, (hi[2] - lo[2]) / 2 };
                    }
                    catch (UxException) { b = null; }
                    cache[file] = b;
                }
                if (b == null) continue;
                double mxz = Math.Max(b[3], b[5]);
                if (!(OCC_HALF_LO <= mxz && mxz <= OCC_HALF_HI)) continue;
                double[] M = Matrix(e); for (int i = 0; i < 16; i++) M[i] = (float)M[i];
                var c = new double[3];
                for (int j = 0; j < 3; j++) c[j] = UxNp.Fma(b[2], M[8 + j], UxNp.Fma(b[1], M[4 + j], b[0] * M[j])) + M[12 + j];        // cen @ M[:3, :3] + M[3, :3]
                if (Math.Abs(c[0]) > OCC_REACH_FT || Math.Abs(c[2]) > OCC_REACH_FT) continue;
                o.Add(new Prop { M = M, cen = new[] { b[0], b[1], b[2] }, ex = new[] { b[3], b[4], b[5] } });
            }
            return o;
        }
        static double[] Linspace9(double a, double b)
        {
            double step = (b - a) / 8; var o = new double[9];
            for (int i = 0; i < 8; i++) o[i] = i * step + a;
            o[8] = b;
            return o;
        }
        /// contact_medians: {map id: median over the props of mean(grey inside the footprint) / mean(grey in the ring around it)}.
        static JObj ContactMedians(FImg img, List<UvMap> maps, List<Prop> props)
        {
            var g = new double[img.h * img.w];
            for (int i = 0; i < g.Length; i++) g[i] = (((double)img.F(i * img.c) + img.F(i * img.c + 1)) + img.F(i * img.c + 2)) / 3;
            var grey = new FImg { h = img.h, w = img.w, c = 1, d = g };
            var pts = new List<(double[] x, double[] z, bool[] ins)>();
            foreach (var pr in props)
            {
                double[] xs = Linspace9(-pr.ex[0] - OCC_RING_FT, pr.ex[0] + OCC_RING_FT), zs = Linspace9(-pr.ex[2] - OCC_RING_FT, pr.ex[2] + OCC_RING_FT);
                var x = new double[81]; var z = new double[81]; var ins = new bool[81];
                for (int i = 0; i < 9; i++)
                    for (int j = 0; j < 9; j++)
                    {
                        double lx = xs[j] + pr.cen[0], ly = pr.cen[1], lz = zs[i] + pr.cen[2]; int k = i * 9 + j;
                        // W = L @ M[:3, :3] + M[3, :3] (dgemm chain)
                        x[k] = UxNp.Fma(lz, pr.M[8], UxNp.Fma(ly, pr.M[4], lx * pr.M[0])) + pr.M[12];
                        z[k] = UxNp.Fma(lz, pr.M[10], UxNp.Fma(ly, pr.M[6], lx * pr.M[2])) + pr.M[14];
                        ins[k] = Math.Abs(xs[j]) <= pr.ex[0] && Math.Abs(zs[i]) <= pr.ex[2];
                    }
                pts.Add((x, z, ins));
            }
            var o = new JObj();
            foreach (var mp in maps)
            {
                var rs = new double[pts.Count];
                for (int p = 0; p < pts.Count; p++)
                {
                    var (x, z, ins) = pts[p];
                    var a = new List<double>(); var b = new List<double>();
                    for (int k = 0; k < 81; k++)
                    {
                        ApplyMap(mp.coef, x[k], z[k], out double u, out double v);
                        double sv = Sample(grey, 0, u, v);
                        if (ins[k]) a.Add(sv); else b.Add(sv);
                    }
                    double ma = a.Count > 0 ? UxNp.Sum(a.ToArray()) / a.Count : UxNp.NaN, mb = b.Count > 0 ? UxNp.Sum(b.ToArray()) / b.Count : UxNp.NaN;
                    rs[p] = ma / Math.Max(mb, 1e-3);
                }
                o.Set(mp.id, rs.Length > 0 ? UxNp.PyRound(UxImaging.MedianInPlace(rs), 4) : 1.0);
            }
            return o;
        }
        /// contact_choice: records the medians on a texture_maps record and switches the map when the test is decisive.
        static void ContactChoice(JObj rec, FImg img, List<UvMap> maps, List<Prop> props)
        {
            if (maps.Count < 2 || props.Count == 0) return;
            JObj med = ContactMedians(img, maps, props);
            rec.Set("contact", med); rec.Set("contact_props", (long)props.Count);
            var keys = new List<string>(); foreach (var kv in med.items) keys.Add(kv.Key);
            keys.Sort(string.CompareOrdinal);
            string best = keys[0]; foreach (string k in keys) if (UxJson.Num(med.Get(k)) < UxJson.Num(med.Get(best))) best = k;
            string cur = UxJson.Str(rec.Get("map"));
            double lay = med.Has(cur) ? UxJson.Num(med.Get(cur)) : 1.0, mb = UxJson.Num(med.Get(best));
            if (best != cur && mb < OCC_SWITCH_A && lay > OCC_SWITCH_B && lay - mb >= OCC_SWITCH_C)
            {
                rec.Set("map_layout", cur); rec.Set("map", best);
                rec.Set("map_rule", "contact (median " + UxImaging.PyFixed(mb, 3) + " under " + best + " vs " + UxImaging.PyFixed(UxJson.Num(med.Get(cur)), 3) + " under the layout choice " + cur + ")");
            }
        }

        // ===================================================================================================== ground
        sealed class Ground { public JObj json; public JObj files = new JObj(); public Dictionary<string, UxImage> tiles = new Dictionary<string, UxImage>(StringComparer.Ordinal); }

        static List<object> CoefJson(double[] coef)
        {
            var rows = new List<object>();
            for (int i = 0; i < 3; i++) rows.Add(L(UxNp.PyRound(coef[2 * i], 8), UxNp.PyRound(coef[2 * i + 1], 8)));
            return rows;
        }

        /// build_ground: the TopDown candidates, the DetailMasks and the tiling textures; the terrain.json ground section.
        static Ground BuildGround(Source src, Hf hfr, UxWork outdir, Action<string> log, UxTerrainOptions opt, int jobs, Action<string> writePng, Action<string, double> progress)
        {
            if (opt.occ_map != "contact" && opt.occ_map != "layout") throw new UxException("occ_map must be contact or layout, not '" + opt.occ_map + "'");
            int HF_SIZE = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res, TD_RES = src.g.tdRes;
            var gr = new Ground();
            JObj roles = TextureRoles(src);
            var fits = PlanarFits(src);
            var maps = CandidateMaps(src, fits);
            MapRefs refs = MapReferences(src, jobs);
            if (opt.collect) GC.Collect();             // the raster's triangle grid
            progress?.Invoke("terrain: ground maps", 0.5);
            var imgs = new Dictionary<string, FImg>(StringComparer.Ordinal); var chosen = new JObj();
            var roleNames = new List<string>(); foreach (var kv in roles.items) roleNames.Add(kv.Key);
            roleNames.Sort(string.CompareOrdinal);
            // the textures whose map is chosen, in Python's order (the role textures by name, then the static shadow map); the maps are
            // chosen for all of them in one pass over the references (ChooseMaps)
            var pick = new List<(string name, string role, bool ssm)>();
            foreach (string n in roleNames)
            {
                string role = (string)roles.Get(n);
                if (role != "base" && role != "occ" && role != "mask" && role != "peaks" && role != "shadow" && role != "other") continue;
                FImg img = TextureRgba(src, n);
                if (img == null || img.h < 4) continue;
                imgs[n] = img; pick.Add((n, role, false));
            }
            string ssm = src.tinfo.Get("static_shadow_map") as string;
            if (!string.IsNullOrEmpty(ssm) && !imgs.ContainsKey(Lower(ssm)) && Lower(ssm) != "editor_default_white")
            {
                FImg img = TextureRgba(src, ssm);
                if (img != null && img.h >= 4) { imgs[Lower(ssm)] = img; pick.Add((Lower(ssm), "shadow", true)); }
            }
            {
                var pimgs = new List<FImg>(); foreach (var p in pick) pimgs.Add(imgs[p.name]);
                string[] best = ChooseMaps(src.g, pimgs, maps, refs, jobs, src.cancel, f => progress?.Invoke("terrain: ground maps", 0.5 + 0.2 * f), out JObj[] scores);
                for (int i = 0; i < pick.Count; i++)
                {
                    FImg img = pimgs[i];
                    var rec = new JObj().Set("role", pick[i].role).Set("map", best[i]).Set("scores", scores[i]).Set("size", L((long)img.w, (long)img.h));
                    if (pick[i].ssm) rec.Set("static_shadow_map", true);
                    chosen.Set(pick[i].name, rec);
                }
            }
            refs = null;                               // the map references are needed only to choose the maps
            if (opt.collect) GC.Collect();
            progress?.Invoke("terrain: ground layers", 0.7);
            var chosenSorted = new List<string>(); foreach (var kv in chosen.items) chosenSorted.Add(kv.Key);
            chosenSorted.Sort(string.CompareOrdinal);
            if (opt.occ_map == "contact" && maps.Count > 1)
            {
                List<Prop> props = null;
                foreach (string n in chosenSorted)
                {
                    var rec = (JObj)chosen.Get(n); string role = (string)rec.Get("role");
                    if (role != "occ" && role != "shadow") continue;
                    if (props == null) props = ContactProps(src);
                    ContactChoice(rec, imgs[n], maps, props);
                }
            }
            double[] CoefOf(string n) { string id = (string)((JObj)chosen.Get(n)).Get("map"); return maps.Find(mp => mp.id == id).coef; }
            int TS = TD_SIZE, TN = TS * TS;
            // the footprint at 2048 (the kept top surface) + the material per pixel
            var rkSet = new SortedSet<int>();
            for (int i = 0; i < src.nt; i++) if (!(hfr.excl_look ?? hfr.excl)[i] && src.rtri[i] >= 0) rkSet.Add(src.rtri[i]);
            var rk = new int[rkSet.Count]; rkSet.CopyTo(rk);
            var frk = new int[3 * rk.Length]; for (int i = 0; i < rk.Length; i++) { frk[3 * i] = src.rF[3 * rk[i]]; frk[3 * i + 1] = src.rF[3 * rk[i] + 1]; frk[3 * i + 2] = src.rF[3 * rk[i] + 2]; }
            Raster(src.rV, frk, rk.Length, X0, Z1, TD_RES, TS, TS, true, out double[] top2, out int[] ttri);
            var foot2 = new bool[TN]; var mat2 = new int[TN]; long nFoot2 = 0;
            for (int i = 0; i < TN; i++) { foot2[i] = Finite(top2[i]); if (foot2[i]) nFoot2++; mat2[i] = ttri[i] >= 0 ? src.rM[rk[ttri[i]]] : -1; }
            top2 = null; ttri = null;
            // ---- layers
            int rutsK = RutsMaterial(src);
            var maskOrder = new List<string>(); string maskTex = null;
            int refK = rutsK >= 0 ? rutsK : 0;
            List<string> texs = src.MaterialTexturesLower(refK);
            var mi = new List<int>(); for (int i = 0; i < texs.Count; i++) if (roles.Get(texs[i]) as string == "mask") mi.Add(i);
            if (mi.Count > 0)
            {
                foreach (int i in mi)
                {
                    var after = new List<string>();
                    for (int j = i + 1; j < texs.Count; j++) if (roles.Get(texs[j]) as string == "tiling" && texs[j] != "hp_base_helper") after.Add(texs[j]);
                    if (after.Count > 0) { maskTex = texs[i]; maskOrder = after.GetRange(0, Math.Min(3, after.Count)); break; }
                }
                if (maskTex == null) maskTex = texs[mi[mi.Count - 1]];
            }
            string baseName = null;
            foreach (string t in BASE_TEX_PREF)
            {
                bool found = false;
                for (int k = 0; k < src.mats.Count && !found; k++) foreach (string x in src.MaterialTextures(k)) if (t == Lower(x)) { found = true; break; }
                if (found) { baseName = t; break; }
            }
            int[] tint = DirtTint(src, rutsK, opt.dirt_tint, out string tintSrc);
            // lap distance + ruts test
            double[] pts, dist; bool closed; double g5;
            if (UxCommon.IsFmx(src.lv) || UxCommon.IsWaypointTrack(src.lv))
            {   // FREESTYLE.md: no lap; the AI freestyle lines stand in for it (phase W: a waypoint race has no lap either: its -wp pieces)
                var lines = FmxLines(src, out g5); closed = false;
                int tot = 0; foreach (var l in lines) tot += l.Length;
                pts = new double[tot]; int at = 0; foreach (var l in lines) { Array.Copy(l, 0, pts, at, l.Length); at += l.Length; }
                if (lines.Count > 0) dist = LapDistance(src.g, lines, false, TS, TD_RES);
                else { dist = new double[TS * TS]; for (int i = 0; i < dist.Length; i++) dist[i] = double.PositiveInfinity; }   // no line: nothing near it
            }
            else
            {
                pts = LapPolyline(src, out closed, out g5);
                dist = LapDistance(src.g, pts, TS, TD_RES);
            }
            var nearLap = new bool[TN]; long nNear = 0;
            for (int i = 0; i < TN; i++) { nearLap[i] = foot2[i] && dist[i] <= RUTS_NEAR_FT; if (nearLap[i]) nNear++; }
            dist = null;
            List<object> testTmask = null; var mappingNote = new List<object>();
            bool haveTm = maskTex != null && imgs.ContainsKey(maskTex);
            var tmF = new float[3][];
            if (haveTm)
            {
                testTmask = new List<object>();
                for (int ch = 0; ch < 3; ch++)
                {
                    double[] tm = SampleGrid(src.g, imgs[maskTex], CoefOf(maskTex), ch, TS, TD_RES, jobs, src.cancel);
                    testTmask.Add(RutsChannel("RGB"[ch], tm, null, foot2, nearLap, nFoot2, nNear));
                    tmF[ch] = new float[TN]; for (int i = 0; i < TN; i++) tmF[ch][i] = (float)tm[i];
                }
            }
            else maskOrder = new List<string>();
            src.cancel.ThrowIfCancellationRequested();
            // three channel slots: slot i = (the layer texture or null, the mask source)
            var slots = new string[3]; var srcs = new[] { "unused", "unused", "unused" };
            var mask = new float[3][];
            string rutsOn = null;
            for (int ci = 0; ci < maskOrder.Count; ci++)
            {
                slots[ci] = maskOrder[ci]; srcs[ci] = "TMask " + maskTex + "." + "RGB"[ci];
                mask[ci] = tmF[ci];
            }
            if (haveTm && Array.IndexOf(slots, RutsTex(src.lv)) >= 0)
            {
                var enr = new double[3]; for (int i = 0; i < 3; i++) enr[i] = UxJson.Num(((JObj)testTmask[i]).Get("enrichment"));
                int ci = Array.IndexOf(slots, RutsTex(src.lv));
                int bestCh = 0; for (int i = 1; i < 3; i++) if (enr[i] > enr[bestCh]) bestCh = i;
                if (enr[ci] >= RUTS_MIN_ENRICH && ci == bestCh) rutsOn = "TMask channel " + "RGB"[ci] + " (enrichment " + UxImaging.PyFixed(enr[ci], 2) + ", highest)";
                else if (enr[bestCh] >= RUTS_MIN_ENRICH)
                {   // reorder: the ruts layer moves to the concentrated channel, the layer there takes the ruts' old channel
                    string t = slots[ci]; slots[ci] = slots[bestCh]; slots[bestCh] = t;
                    foreach (int i in new[] { ci, bestCh })
                    {
                        srcs[i] = slots[i] != null ? "TMask " + maskTex + "." + "RGB"[i] : "unused";
                        mask[i] = slots[i] != null ? tmF[i] : new float[TN];
                    }
                    mappingNote.Add("ruts layer moved from channel " + "RGB"[ci] + " to " + "RGB"[bestCh] + " (enrichment " + UxImaging.PyFixed(enr[ci], 2) + " vs " + UxImaging.PyFixed(enr[bestCh], 2) + ")");
                    rutsOn = "TMask channel " + "RGB"[bestCh] + " (reordered, enrichment " + UxImaging.PyFixed(enr[bestCh], 2) + ")";
                }
                else mappingNote.Add("no TMask channel concentrates on the lap (enrichments " + PyList(new[] { UxImaging.PyFixed(enr[0], 2), UxImaging.PyFixed(enr[1], 2), UxImaging.PyFixed(enr[2], 2) }) + ")");
            }
            tmF = null;
            for (int ch = 0; ch < 3; ch++) if (mask[ch] == null) mask[ch] = new float[TN];
            float[] Footprint(Predicate<int> pick)
            {
                var a = new float[TN]; for (int i = 0; i < TN; i++) if (pick(mat2[i])) a[i] = 1f;
                return UxImaging.GaussianFilter(a, TS, TS, 1.0, jobs, src.cancel);
            }
            if (rutsOn == null && rutsK >= 0)
            {   // synthesise the ruts channel from the ruts-material footprint (where Untamed draws the ruts texture)
                int ci;
                if (Array.IndexOf(slots, RutsTex(src.lv)) >= 0) ci = Array.IndexOf(slots, RutsTex(src.lv));
                else if (Array.IndexOf(slots, null) >= 0) ci = Array.IndexOf(slots, null);
                else { ci = 2; mappingNote.Add("layer " + slots[2] + " dropped for the ruts layer"); }
                slots[ci] = RutsTex(src.lv);
                mask[ci] = Footprint(m => m == rutsK);
                srcs[ci] = "ruts-material footprint (" + src.mats[rutsK] + "), Gaussian 0.5 ft";
                rutsOn = "synthesised channel " + "RGB"[ci] + " from the " + src.mats[rutsK] + " footprint";
            }
            var avail = new JObj();
            for (int i = 0; i < 3; i++)
            {
                if (slots[i] == null) { Array.Clear(mask[i], 0, TN); continue; }
                var ks = new List<int>(); for (int k = 0; k < src.mats.Count; k++) if (src.MaterialTexturesLower(k).Contains(slots[i])) ks.Add(k);
                if (ks.Count < src.mats.Count)
                {
                    var set = new HashSet<int>(ks);
                    float[] a = Footprint(m => set.Contains(m));
                    float[] mc = mask[i];
                    for (int p = 0; p < TN; p++) mc[p] = (float)(mc[p] * a[p]);
                    var names = new List<object>(); foreach (int k in ks) names.Add(src.mats[k]);
                    avail.Set("RGB"[i].ToString(), names);
                }
            }
            // the loading compound sits in a grid wider than its terrain (2,048 ft over 1,400): past the terrain the planar-mapped Untamed
            // masks and maps would repeat the hall, so there the ground is the plain base (no layer, no occlusion, no shadow, no macro)
            bool plainOutside = UxCommon.IsCompoundWorld(src.lv);
            if (plainOutside) for (int ci = 0; ci < 3; ci++) for (int p = 0; p < TN; p++) if (!foot2[p]) mask[ci][p] = 0f;
            var finalTest = new List<object>();
            for (int ch = 0; ch < 3; ch++) finalTest.Add(RutsChannel("RGB"[ch], null, mask[ch], foot2, nearLap, nFoot2, nNear));
            src.cancel.ThrowIfCancellationRequested();
            // ---- tiling textures (the Reflex near look)
            var tileSrc = new JObj(); var tileOrder = new List<string>(); var means = new Dictionary<string, float[]>(StringComparer.Ordinal);
            var tileCache = new Dictionary<string, (UxImage im, bool grey)>(StringComparer.Ordinal);
            (UxImage im, bool grey) TileOf(string n)
            {
                if (tileCache.TryGetValue(n, out var hit)) return hit;
                FImg img = TextureRgba(src, n) ?? throw new UxException("no texture " + n + " for a tiling layer");
                bool grey = IsGrey(img);
                var r = (ToTile(TileRgb(img, tint, grey), DETAIL_SIZE), grey);
                tileCache[n] = r;
                return r;
            }
            UxImage baseImg; bool baseGrey;
            if (baseName != null) { var t = TileOf(baseName); baseImg = t.im; baseGrey = t.grey; }
            else
            {
                var d = new byte[DETAIL_SIZE * DETAIL_SIZE * 3]; for (int i = 0; i < d.Length; i += 3) { d[i] = (byte)tint[0]; d[i + 1] = (byte)tint[1]; d[i + 2] = (byte)tint[2]; }
                baseImg = new UxImage(d, DETAIL_SIZE, DETAIL_SIZE, 3); baseGrey = true;
            }
            gr.tiles["base"] = baseImg; tileOrder.Add("base");
            tileSrc.Set("base", new JObj().Set("texture", baseName).Set("tinted", baseGrey).Set("mask", "mask black"));
            for (int ci = 0; ci < 3; ci++)
            {
                string key = "dirt_" + "rgb"[ci];
                if (slots[ci] != null)
                {
                    var t = TileOf(slots[ci]);
                    gr.tiles[key] = t.im; tileSrc.Set(key, new JObj().Set("texture", slots[ci]).Set("tinted", t.grey).Set("mask", srcs[ci]));
                }
                else { gr.tiles[key] = baseImg; tileSrc.Set(key, new JObj().Set("texture", baseName).Set("tinted", baseGrey).Set("mask", "unused (0)")); }
                tileOrder.Add(key);
            }
            foreach (string k in tileOrder) means[k] = TileMean(gr.tiles[k]);
            if (opt.collect) GC.Collect();             // the layer test's grids (the raster, the lap distance, the mask samples)
            // ---- TopDown candidates. col is float32 until the float64 macro term multiplies it.
            string baseT = chosenSorted.Find(n => (string)((JObj)chosen.Get(n)).Get("role") == "base");
            string occT = chosenSorted.Find(n => (string)((JObj)chosen.Get(n)).Get("role") == "occ");
            string shT = !string.IsNullOrEmpty(ssm) && chosen.Has(Lower(ssm)) ? Lower(ssm) : null;
            double[] macroR = baseT != null ? SampleGrid(src.g, imgs[baseT], CoefOf(baseT), 0, TS, TD_RES, jobs, src.cancel) : null;
            JObj macroInfo = null; double med = 0;
            if (baseT != null)
            {
                double[] sel;
                if (nFoot2 > 0) { sel = new double[nFoot2]; int at = 0; for (int i = 0; i < TN; i++) if (foot2[i]) sel[at++] = macroR[i]; }
                else sel = (double[])macroR.Clone();
                med = UxImaging.MedianInPlace(sel);
                macroInfo = new JObj().Set("texture", baseT).Set("channel", "R").Set("median", UxNp.PyRound(med, 4)).Set("k", MACRO_K);
            }
            // sampled(n)[..., :3].mean(-1) of the occlusion and the shadow texture: sampled per pixel in the loop below
            FImg occCh = occT != null ? imgs[occT] : null, shCh = shT != null ? imgs[shT] : null;
            double[] occCoef = occT != null ? CoefOf(occT) : null, shCoef = shT != null ? CoefOf(shT) : null;
            bool anyUnc = false; foreach (bool b in hfr.unclampable) anyUnc |= b;
            var pngBase = new byte[TN * 3]; var pngOcc = new byte[TN * 3]; var pngSh = new byte[TN * 3]; var pngMask = new byte[TN * 3];
            float[] mBase = means["base"]; float[][] mDirt = { means["dirt_r"], means["dirt_g"], means["dirt_b"] };
            double medDiv = Math.Max(med, 1e-3);
            // the HF pixel under each TopDown row / column: np.kron(unclampable, ones((2, 2))) when TD = 2 HF, else (a national of another
            // size) min(int((k + 0.5) TD_RES / HF_RES), HF size - 1)
            var tdHf = new int[TS];
            for (int k = 0; k < TS; k++) tdHf[k] = HF_SIZE * 2 == TS ? k / 2 : Math.Min((int)((k + 0.5) * TD_RES / HF_RES), HF_SIZE - 1);
            Parallel.For(0, TS, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = src.cancel }, r =>
            {
                for (int c = 0; c < TS; c++)
                {
                    int p = r * TS + c;
                    bool unc = anyUnc && hfr.unclampable[tdHf[r] * HF_SIZE + tdHf[c]];
                    double gx = X0 + (c + 0.5) * TD_RES, gz = Z1 - (r + 0.5) * TD_RES;
                    bool plain = plainOutside && !foot2[p];
                    double occ = occCh != null && !plain ? SampleRgbMean(occCh, occCoef, gx, gz) : 1.0;
                    double sh = shCh != null && !plain ? SampleRgbMean(shCh, shCoef, gx, gz) : 1.0;
                    double macro = 0;
                    if (macroR != null) { macro = plain ? 1.0 : 1 + MACRO_K * (macroR[p] / medDiv - 1); macro = macro < 0.6 ? 0.6 : macro > 1.4 ? 1.4 : macro; }
                    for (int ch = 0; ch < 3; ch++)
                    {
                        float col = mBase[ch];
                        for (int ci = 0; ci < 3; ci++)
                        {
                            float a = mask[ci][p];
                            col = (float)((float)(col * (float)(1f - a)) + (float)(mDirt[ci][ch] * a));
                        }
                        pngMask[3 * p + ch] = U8(mask[ch][p]);
                        if (macroR != null)
                        {   // float64 from here on
                            double v = col * macro;
                            if (unc) v *= UNCLAMP_DARK;
                            double tb = v < 0 ? 0 : v > 1 ? 1 : v;
                            pngBase[3 * p + ch] = U8(tb);
                            double to = tb * occ; to = to < 0 ? 0 : to > 1 ? 1 : to;
                            pngOcc[3 * p + ch] = U8(to);
                            double ts = to * sh; ts = ts < 0 ? 0 : ts > 1 ? 1 : ts;
                            pngSh[3 * p + ch] = U8(ts);
                        }
                        else
                        {   // no base texture: float32 until a float64 factor (occ / shadow sample) comes in
                            float v = col;
                            if (unc) v = (float)(v * (float)UNCLAMP_DARK);
                            float tb = v < 0f ? 0f : v > 1f ? 1f : v;
                            pngBase[3 * p + ch] = U8(tb);
                            if (occCh != null)
                            {
                                double to = tb * occ; to = to < 0 ? 0 : to > 1 ? 1 : to;
                                pngOcc[3 * p + ch] = U8(to);
                                double ts = to * sh; ts = ts < 0 ? 0 : ts > 1 ? 1 : ts;
                                pngSh[3 * p + ch] = U8(ts);
                            }
                            else
                            {
                                float to = tb;                                                       // x float32 ones
                                pngOcc[3 * p + ch] = U8(to);
                                if (shCh != null) { double ts = to * sh; ts = ts < 0 ? 0 : ts > 1 ? 1 : ts; pngSh[3 * p + ch] = U8(ts); }
                                else pngSh[3 * p + ch] = U8(to);
                            }
                        }
                    }
                }
            });
            macroR = null;
            src.cancel.ThrowIfCancellationRequested();
            // the PNG files (encoded in parallel, recorded in Python's order)
            var jobsList = new List<(string name, byte[] rgb, int size)>
            {
                ("topdown_base.png", pngBase, TS), ("topdown_occ.png", pngOcc, TS), ("topdown_shadow.png", pngSh, TS), ("detailmask.png", pngMask, TS),
            };
            foreach (string k in tileOrder) jobsList.Add((k + ".png", gr.tiles[k].data, DETAIL_SIZE));
            var pngs = new byte[jobsList.Count][];
            Parallel.For(0, jobsList.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = src.cancel }, i => pngs[i] = UxImaging.PngRgb(jobsList[i].rgb, jobsList[i].size, jobsList[i].size));
            for (int i = 0; i < jobsList.Count; i++)
            {
                outdir.WriteBytes(jobsList[i].name, pngs[i]);
                gr.files.Set(jobsList[i].name, UxBin.Md5(pngs[i]));
                writePng?.Invoke(jobsList[i].name);
            }
            log("  ground: tint (" + tint[0] + ", " + tint[1] + ", " + tint[2] + "); layers " + PyList(slots) + "; ruts " + rutsOn);
            var perMat = new JObj();
            for (int k = 0; k < fits.Count; k++)
            {
                string ch = null;
                foreach (string nm in new[] { "uv0", "uv1" }) if (fits[k].TryGetValue(nm, out Fit f) && f.planar) { ch = nm; break; }
                var d = new JObj().Set("chosen", ch);
                foreach (string nm in new[] { "uv0", "uv1" })
                    if (fits[k].TryGetValue(nm, out Fit f))
                        d.Set(nm, new JObj().Set("planar", f.planar).Set("residual", UxNp.PyRound(f.residual, 6))
                            .Set("span_per_1024ft", L(UxNp.PyRound(f.span[0], 4), UxNp.PyRound(f.span[1], 4))).Set("coef", CoefJson(f.coef)));
                perMat.Set(src.MatKey(k), d);
            }
            var uvMaps = new List<object>();
            foreach (var mp in maps) uvMaps.Add(new JObj().Set("id", mp.id).Set("coef", CoefJson(mp.coef)).Set("sources", new List<object>(mp.sources)));
            var layerMeans = new JObj();
            foreach (string k in tileOrder) layerMeans.Set(k, L(UxNp.PyRound((double)means[k][0], 4), UxNp.PyRound((double)means[k][1], 4), UxNp.PyRound((double)means[k][2], 4)));
            gr.json = new JObj()
                .Set("default_topdown", "topdown_occ.png")
                .Set("candidates", new JObj().Set("topdown_base.png", "layer far-field colour x TBase.R macro")
                    .Set("topdown_occ.png", "base x " + (occT ?? "no occlusion texture") + " (default)")
                    .Set("topdown_shadow.png", "occ x " + (shT ?? "no static shadow map (Editor_Default_White)")))
                .Set("tint", L((long)tint[0], (long)tint[1], (long)tint[2])).Set("tint_source", tintSrc).Set("texture_roles", roles)
                .Set("uv_maps", uvMaps).Set("uv_sets_per_material", perMat).Set("texture_maps", chosen)
                .Set("tmask", new JObj().Set("texture", maskTex).Set("layers_after_mask", new List<object>(maskOrder)).Set("reference_material", src.mats[refK])
                    .Set("channel_layers", new JObj().Set("R", slots[0]).Set("G", slots[1]).Set("B", slots[2]))
                    .Set("channel_source", new JObj().Set("R", srcs[0]).Set("G", srcs[1]).Set("B", srcs[2]))
                    .Set("notes", mappingNote).Set("ruts", rutsOn).Set("restricted_to_materials", avail))
                .Set("ruts_test", new JObj().Set("lap_points", (long)(pts.Length / 3)).Set("lap_closed", closed).Set("lap_G5_ft", UxNp.PyRound(g5, 1))
                    .Set("near_ft", RUTS_NEAR_FT).Set("tmask_channels", testTmask).Set("final_mask", finalTest)
                    .Set("ruts_material", rutsK >= 0 ? src.mats[rutsK] : null))
                .Set("tiling", tileSrc).Set("layer_means", layerMeans)
                .Set("macro", macroInfo).Set("occlusion", occT).Set("shadow", shT)
                .Set("footprint_px_2048", nFoot2);
            return gr;
        }

        // ===================================================================================================== parts
        /// split_long_edges: triangles (n, 3, 3) subdivided until no edge is longer than max_edge (midpoint 4-split, winding kept).
        static double[] SplitLongEdges(double[] T, double maxEdge)
        {
            var done = new List<double>(T.Length); double[] todo = T;
            while (todo.Length > 0)
            {
                var next = new List<double>(); var blocks = new List<double>[4]; for (int i = 0; i < 4; i++) blocks[i] = new List<double>();
                for (int t = 0; t < todo.Length; t += 9)
                {
                    double e0 = Len(todo, t + 3, t), e1 = Len(todo, t + 6, t + 3), e2 = Len(todo, t, t + 6);
                    double e = Math.Max(Math.Max(e0, e1), e2);
                    if (e <= maxEdge) { for (int k = 0; k < 9; k++) done.Add(todo[t + k]); continue; }
                    var a = new double[3]; var b = new double[3]; var c = new double[3]; var ab = new double[3]; var bc = new double[3]; var ca = new double[3];
                    for (int k = 0; k < 3; k++) { a[k] = todo[t + k]; b[k] = todo[t + 3 + k]; c[k] = todo[t + 6 + k]; ab[k] = (a[k] + b[k]) / 2; bc[k] = (b[k] + c[k]) / 2; ca[k] = (c[k] + a[k]) / 2; }
                    blocks[0].AddRange(a); blocks[0].AddRange(ab); blocks[0].AddRange(ca);
                    blocks[1].AddRange(ab); blocks[1].AddRange(b); blocks[1].AddRange(bc);
                    blocks[2].AddRange(ca); blocks[2].AddRange(bc); blocks[2].AddRange(c);
                    blocks[3].AddRange(ab); blocks[3].AddRange(bc); blocks[3].AddRange(ca);
                }
                foreach (var bl in blocks) next.AddRange(bl);
                todo = next.ToArray();
            }
            return done.ToArray();
        }
        static double Len(double[] T, int p, int q)
        {
            double x = T[p] - T[q], y = T[p + 1] - T[q + 1], z = T[p + 2] - T[q + 2];
            return Math.Sqrt(x * x + y * y + z * z);
        }
        /// cluster_mesh: kind-22 clusters (edges over 64 ft split, then the median split: <= 48 triangles, <= 32 ft half size).
        /// maxHalf: a free ride world's parts are its whole outer ground (triangles about 30 ft across): at 32 ft a cluster holds about 5 of
        /// them and the world has over 20,000 clusters, the client's static object capacity (core build_world.c, 0x4e20); 64 ft packs them.
        internal const double KIND22_MAX_HALF_FR = 64.0;
        /// maxHalfXz > 0: the wide flat clusters of UxCommon.FrWideClusters (UxRmesh.ClusterTriangles max_half_xz); 0 everywhere else.
        internal static List<UxRmesh.Cluster> ClusterMesh(double[] tris, out int nTris, double maxHalf = KIND22_MAX_HALF, double maxHalfXz = 0)
        {
            double[] T = SplitLongEdges(tris, KIND22_SPLIT_EDGE);
            var keep = new List<double>(T.Length);
            for (int t = 0; t < T.Length; t += 9)
            {
                double ux = T[t + 3] - T[t], uy = T[t + 4] - T[t + 1], uz = T[t + 5] - T[t + 2], vx = T[t + 6] - T[t], vy = T[t + 7] - T[t + 1], vz = T[t + 8] - T[t + 2];
                double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
                if (Math.Sqrt(x * x + y * y + z * z) > 1e-9) for (int k = 0; k < 9; k++) keep.Add(T[t + k]);
            }
            double[] K = keep.ToArray(); nTris = K.Length / 9;
            return UxRmesh.ClusterTriangles(K, KIND22_MAX_TRIS, maxHalf, maxHalfXz);
        }

        internal sealed class GroupPart { public int[] used; public int[] loc; public int[] strip; }
        /// split_group: a triangle list (indices into one material's vertex arrays) partitioned so that every part stays inside the
        /// group limits (vertices, strip indices).
        internal static List<GroupPart> SplitGroup(int[] trisSrc, double[] pos, bool centresF32 = false)
        {
            var o = new List<GroupPart>(); var stack = new List<int[]> { trisSrc };
            while (stack.Count > 0)
            {
                int[] t = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1);
                int[] used = UniqueVerts(t);
                var index = new Dictionary<int, int>(used.Length); for (int i = 0; i < used.Length; i++) index[used[i]] = i;
                var loc = new int[t.Length]; for (int i = 0; i < t.Length; i++) loc[i] = index[t[i]];
                if (used.Length <= UxCommon.Limits.MaxGroupVerts)
                {
                    int[] strip = UxRmesh.Stripify(loc);
                    if (strip.Length <= UxCommon.Limits.MaxGroupStripIndices)
                    {
                        int[] back = UxRmesh.Canon(UxRmesh.StripToTris(strip)), want = UxRmesh.Canon(loc);
                        bool same = back.Length == want.Length; for (int i = 0; same && i < back.Length; i++) same = back[i] == want[i];
                        UxBin.Require(same, "stripify changed tris");
                        o.Add(new GroupPart { used = used, loc = loc, strip = strip });
                        continue;
                    }
                }
                int n = t.Length / 3; var cen = new double[3 * n];
                double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
                for (int i = 0; i < n; i++)
                    for (int k = 0; k < 3; k++)
                    {
                        // centresF32 (ux_backdrop: float32 positions, .mean(1) in float32): ((a + b) + c) / 3 rounded to float32 at each step
                        double v = centresF32 ? (double)((float)((float)((float)pos[3 * t[3 * i] + k] + (float)pos[3 * t[3 * i + 1] + k]) + (float)pos[3 * t[3 * i + 2] + k]) / 3f)
                            : ((pos[3 * t[3 * i] + k] + pos[3 * t[3 * i + 1] + k]) + pos[3 * t[3 * i + 2] + k]) / 3;
                        cen[3 * i + k] = v; if (v < lo[k]) lo[k] = v; if (v > hi[k]) hi[k] = v;
                    }
                double Span(int k) => centresF32 ? (double)(float)(hi[k] - lo[k]) : hi[k] - lo[k];
                int ax = 0; for (int k = 1; k < 3; k++) if (Span(k) > Span(ax)) ax = k;
                var ord = new int[n]; for (int i = 0; i < n; i++) ord[i] = i;
                Array.Sort(ord, (x, y) => { int c = cen[3 * x + ax].CompareTo(cen[3 * y + ax]); return c != 0 ? c : x.CompareTo(y); });
                int half = n / 2;
                var upper = new int[3 * (n - half)]; var lower = new int[3 * half];
                for (int i = 0; i < half; i++) for (int k = 0; k < 3; k++) lower[3 * i + k] = t[3 * ord[i] + k];
                for (int i = half; i < n; i++) for (int k = 0; k < 3; k++) upper[3 * (i - half) + k] = t[3 * ord[i] + k];
                stack.Add(upper); stack.Add(lower);
            }
            return o;
        }
        static double NanToNum(double v) => double.IsNaN(v) ? 0.0 : double.IsPositiveInfinity(v) ? double.MaxValue : double.IsNegativeInfinity(v) ? -double.MaxValue : v;

        /// build_parts: the excluded trncol triangles as 128 ft cell parts (surface + model + collis). Returns the parts list and the
        /// summary counts.
        static List<object> BuildParts(Source src, Hf hfr, UxWork outdir, JObj matRequests, Action<string> log, out JObj pstats, out HashSet<int> beyondIds)
        {
            var beyond = new HashSet<int>(); beyondIds = beyond;      // (the local: the per-cell local function cannot capture an out parameter)
            double[] P = src.P; int[] I = src.I; int[] rt = src.rtri; var T = src.T;
            int HF_SIZE = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            var exIds = new List<int>(); for (int i = 0; i < src.nt; i++) if (hfr.excl[i]) exIds.Add(i);
            var parts = new List<object>();
            if (exIds.Count == 0) { pstats = new JObj().Set("render_tris", 0L).Set("collision_only", 0L).Set("merged_collision_only", 0L); return parts; }
            int ne = exIds.Count; var cenX = new double[ne]; var cenZ = new double[ne]; var ix = new long[ne]; var iz = new long[ne]; var hasR = new bool[ne];
            var cellSet = new SortedSet<(long a, long b)>();
            long nHasR = 0;
            for (int j = 0; j < ne; j++)
            {
                int t = exIds[j]; int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                cenX[j] = ((P[a] + P[b]) + P[c]) / 3; cenZ[j] = ((P[a + 2] + P[b + 2]) + P[c + 2]) / 3;
                ix[j] = (long)Math.Floor((cenX[j] - X0) / CELL_FT); iz[j] = (long)Math.Floor((Z1 - cenZ[j]) / CELL_FT);
                hasR[j] = rt[t] >= 0;
                if (hasR[j]) { cellSet.Add((ix[j], iz[j])); nHasR++; }
            }
            var cells = new List<(long a, long b)>(cellSet);
            if (cells.Count == 0) throw new UxException("excluded triangles without any render triangle");
            var cellOf = new Dictionary<(long, long), List<int>>();
            for (int j = 0; j < ne; j++)
            {
                var key = (ix[j], iz[j]);
                if (!hasR[j] && !cellSet.Contains(key))
                {   // a collision-only triangle goes into the nearest cell that has render triangles (np.argmin of np.hypot)
                    int best = 0; double bd = double.PositiveInfinity;
                    for (int k = 0; k < cells.Count; k++)
                    {
                        double dx = X0 + CELL_FT * (cells[k].a + 0.5) - cenX[j], dz = Z1 - CELL_FT * (cells[k].b + 0.5) - cenZ[j];
                        double d = Math.Sqrt(dx * dx + dz * dz);
                        if (d < bd) { bd = d; best = k; }
                    }
                    key = cells[best];
                }
                if (!cellOf.TryGetValue(key, out var l)) cellOf[key] = l = new List<int>();
                l.Add(exIds[j]);
            }
            long mergedCo = 0; foreach (var kv in cellOf) foreach (int t in kv.Value) if (rt[t] < 0) mergedCo++;
            long totalClusters = 0, beyondParts = 0, beyondTris = 0;
            // a freestyle world's reset region (level.json fmx_reset, UxFmxBounds): a cell whose triangles all lie REACH_FT or more inside it
            // all round is drawn without collision (no collis, a ModelRSData part)
            var bounds = UxFmxBounds.FromRecord(src.lj.Get("fmx_reset") as JObj);
            // an all-mesh world (UxCommon.IsFrMeshWorld): a cell's hard ground (asphalt, paved road: UxCommon.IsHardGround by the triangle's
            // render material) is a part of its own ("..._h"), so its collision entity can carry its own drive-on material; the rest
            // (dirt, gravel, rock) is the cell's plain part. Every other level: one part a cell, as before.
            bool splitHard = UxCommon.IsFrMeshGround(src.lv);
            foreach (var (ca, cb) in cells)
            {
                src.cancel.ThrowIfCancellationRequested();
                var cellIds = new List<int>(cellOf[(ca, cb)]); cellIds.Sort();
                if (!splitHard) { Part(ca, cb, cellIds, "", null); continue; }
                var soft = new List<int>(); var hard = new List<int>(); bool softDrawn = false;
                foreach (int t in cellIds)
                    if (src.cm[t] >= 0 && UxCommon.IsHardGround(src.mats[src.cm[t]])) hard.Add(t); else { soft.Add(t); softDrawn |= rt[t] >= 0; }
                if (soft.Count > 0 && !softDrawn && hard.Count > 0) { hard.AddRange(soft); hard.Sort(); soft.Clear(); }      // (a part needs a render triangle)
                if (soft.Count > 0) Part(ca, cb, soft, "", "soft");
                if (hard.Count > 0) Part(ca, cb, hard, "_h", "hard");
            }
            void Part(long ca, long cb, List<int> ids, string suffix, string surfaceClass)
            {
                // 'UXT_%s_%02d_%02d': Python's %02d counts the sign in the width (-1 -> "-1", not "-01"; a national has cells below 0)
                string name = "UXT_" + src.lv.shortName + "_" + Pct02d(ca) + "_" + Pct02d(cb) + suffix;
                var W = new double[9 * ids.Count]; double ylo = double.PositiveInfinity, yhi = double.NegativeInfinity;
                for (int i = 0; i < ids.Count; i++)
                    for (int v = 0; v < 3; v++)
                    {
                        int q = 3 * I[3 * ids[i] + v];
                        W[9 * i + 3 * v] = P[q]; W[9 * i + 3 * v + 1] = P[q + 1]; W[9 * i + 3 * v + 2] = P[q + 2];
                        if (P[q + 1] < ylo) ylo = P[q + 1]; if (P[q + 1] > yhi) yhi = P[q + 1];
                    }
                double[] origin = { X0 + CELL_FT * (ca + 0.5), UxNp.Round((ylo + yhi) / 2), Z1 - CELL_FT * (cb + 0.5) };
                // render groups per material
                var rids = new List<int>(); foreach (int t in ids) if (rt[t] >= 0) rids.Add(rt[t]);
                var matSet = new SortedSet<int>(); foreach (int r in rids) matSet.Add(src.rM[r]);
                var groups = new List<UxSurfaceGroup>(); var gmats = new List<string>(); var ginfo = new List<object>(); var rp = new List<double>();
                foreach (int k in matSet)
                {
                    var m = T.materials[k];
                    var lt = new List<int>(); foreach (int r in rids) if (src.rM[r] == k) lt.Add(r - src.mat_first[k]);
                    lt.Sort();
                    var tl = new int[3 * lt.Count]; for (int i = 0; i < lt.Count; i++) { tl[3 * i] = m.tris[3 * lt[i]]; tl[3 * i + 1] = m.tris[3 * lt[i] + 1]; tl[3 * i + 2] = m.tris[3 * lt[i] + 2]; }
                    string mname = "UXT_" + src.mats[k];
                    var req = UxJson.Obj(matRequests.Get(mname) ?? throw new UxException("no material request " + mname));
                    foreach (var gp in SplitGroup(tl, m.pos))
                    {
                        int nv = gp.used.Length; var vb = new byte[nv * UxRmesh.STRIDE];
                        // part_uvs
                        bool dirt = (string)req.Get("role") == "dirt", srcUv0 = (string)req.Get("uv0") == "source_uv0";
                        var uv0 = new double[2 * nv]; var uv1 = new double[2 * nv];
                        for (int i = 0; i < nv; i++)
                        {
                            int v = gp.used[i]; double px = m.pos[3 * v], pz = m.pos[3 * v + 2];
                            if (dirt)
                            {
                                if (srcUv0) { uv0[2 * i] = m.uv0[2 * v]; uv0[2 * i + 1] = m.uv0[2 * v + 1]; }
                                else { uv0[2 * i] = px / 16.0; uv0[2 * i + 1] = -pz / 16.0; }
                                uv1[2 * i] = (px - X0) / (HF_SIZE * HF_RES); uv1[2 * i + 1] = (Z1 - pz) / (HF_SIZE * HF_RES);
                            }
                            else { uv0[2 * i] = m.uv0[2 * v]; uv0[2 * i + 1] = m.uv0[2 * v + 1]; uv1[2 * i] = m.uv1[2 * v]; uv1[2 * i + 1] = m.uv1[2 * v + 1]; }
                            for (int c = 0; c < 2; c++) { uv0[2 * i + c] = NanToNum(uv0[2 * i + c]); uv1[2 * i + c] = NanToNum(uv1[2 * i + c]); }
                        }
                        double[] shift = { 0, 0 };
                        if (nv > 0)
                        {
                            double m0 = double.PositiveInfinity, m1 = double.PositiveInfinity;
                            for (int i = 0; i < nv; i++) { if (uv0[2 * i] < m0) m0 = uv0[2 * i]; if (uv0[2 * i + 1] < m1) m1 = uv0[2 * i + 1]; }
                            shift[0] = Math.Floor(m0); shift[1] = Math.Floor(m1);
                        }
                        for (int i = 0; i < nv; i++)
                        {
                            int v = gp.used[i], o = i * UxRmesh.STRIDE;
                            for (int c = 0; c < 3; c++)
                            {
                                ushort hbits = UxNp.DoubleToHalf(m.pos[3 * v + c] - origin[c]);
                                UxBin.PutU16(vb, o + 2 * c, hbits);
                                rp.Add(UxNp.HalfToFloat(hbits));
                            }
                            UxBin.PutU16(vb, o + 6, 0x3C00);
                            double nx = m.normal[3 * v], nyv = m.normal[3 * v + 1], nz = m.normal[3 * v + 2];
                            double ln = Math.Sqrt(nx * nx + nyv * nyv + nz * nz);
                            if (ln > 1e-6) { double dv = Math.Max(ln, 1e-12); nx /= dv; nyv /= dv; nz /= dv; } else { nx = 0; nyv = 1; nz = 0; }
                            UxBin.PutF32(vb, o + 8, (float)nx); UxBin.PutF32(vb, o + 12, (float)nyv); UxBin.PutF32(vb, o + 16, (float)nz);
                            UxBin.PutU16(vb, o + 20, UxNp.DoubleToHalf(uv0[2 * i] - shift[0])); UxBin.PutU16(vb, o + 22, UxNp.DoubleToHalf(uv0[2 * i + 1] - shift[1]));
                            UxBin.PutU16(vb, o + 24, UxNp.DoubleToHalf(uv1[2 * i])); UxBin.PutU16(vb, o + 26, UxNp.DoubleToHalf(uv1[2 * i + 1]));
                            UxBin.PutU32(vb, o + 28, m.color[v]);
                            for (int c = 0; c < 3; c++) UxBin.PutF32(vb, o + 32 + 4 * c, (float)NanToNum(m.tangent[3 * v + c]));
                        }
                        groups.Add(new UxSurfaceGroup(gp.strip, vb)); gmats.Add(mname);
                        ginfo.Add(new JObj().Set("material", mname).Set("source_material", src.mats[k]).Set("verts", (long)nv).Set("strip_indices", (long)gp.strip.Length)
                            .Set("tris", (long)(gp.loc.Length / 3)).Set("uv0_shift", L(shift[0], shift[1])));
                    }
                }
                UxBin.Require(groups.Count <= UxCommon.Limits.MaxGroupsPerModel, name + ": " + groups.Count + " groups");
                byte[] surf = UxRmesh.WriteSurface(groups);
                bool reach = true;
                if (bounds != null)
                {
                    double wx0 = double.MaxValue, wx1 = double.MinValue, wz0 = double.MaxValue, wz1 = double.MinValue;
                    for (int i = 0; i < W.Length; i += 3) { wx0 = Math.Min(wx0, W[i]); wx1 = Math.Max(wx1, W[i]); wz0 = Math.Min(wz0, W[i + 2]); wz1 = Math.Max(wz1, W[i + 2]); }
                    reach = !bounds.BoxUnreachable(wx0, wx1, wz0, wz1);
                }
                // collision (all triangles of the cell, incl. merged collision-only ones), local frame
                var Wl = new double[W.Length]; for (int i = 0; i < W.Length; i++) Wl[i] = W[i] - origin[i % 3];
                int nSplit = 0;
                var clusters = reach ? ClusterMesh(Wl, out nSplit, UxCommon.IsFrWorld(src.lv) ? KIND22_MAX_HALF_FR : KIND22_MAX_HALF, UxCommon.FrWideClusterHalf(src.lv)) : null;
                byte[] col = reach ? UxRmesh.WriteCollis(clusters) : null;
                if (!reach) { beyondParts++; beyondTris += ids.Count; foreach (int t in ids) beyond.Add(t); }
                // bounds: union of render and collision (local)
                var allp = new double[rp.Count + Wl.Length]; rp.CopyTo(allp); Array.Copy(Wl, 0, allp, rp.Count, Wl.Length);
                var (radius, bc, be) = UxRmesh.Bounds(allp);
                var model = new UxPcModel(name, gmats, (float)radius, new[] { (float)bc[0], (float)bc[1], (float)bc[2] }, new[] { (float)be[0], (float)be[1], (float)be[2] }, null, 0);
                byte[] mdl = UxRmesh.WriteModel(model);
                var files = new JObj();
                foreach (var (ext, data) in new[] { ("surface", surf), ("model", mdl), ("collis", col) })
                {
                    if (data == null) continue;
                    string rel = "parts/" + name + "." + ext;
                    outdir.WriteBytes(rel, data);
                    files.Set(ext, new JObj().Set("file", rel).Set("md5", UxBin.Md5(data)).Set("size", (long)data.Length));
                }
                long nCo = 0; foreach (int t in ids) if (rt[t] < 0) nCo++;
                var srcMats = new SortedSet<string>(StringComparer.Ordinal); foreach (int k in matSet) srcMats.Add(src.mats[k]);
                if (nCo > 0) srcMats.Add(COLLISION_ONLY);
                if (!reach)
                {   // inside the freestyle reset region: drawn only (UxEntities.terrain_part: no collis -> ModelRSData)
                    parts.Add(new JObj().Set("name", name).Set("cell", L(ca, cb)).Set("type", "ModelRSData").Set("role", "render").Set("in_reset", true).Set("clusters", 0L).Set("collision_tris", 0L)
                        .Set("model", name).Set("surface", name)
                        .Set("material_list", new List<object>(gmats)).Set("origin", L(origin[0], origin[1], origin[2]))
                        .Set("matrix", L(1.0, 0L, 0L, 0L, 0L, 1.0, 0L, 0L, 0L, 0L, 1.0, 0L, origin[0], origin[1], origin[2], 1.0))
                        .Set("trncol_tris", (long)ids.Count).Set("render_tris", (long)rids.Count).Set("collision_only_tris", nCo)
                        .Set("bounds", new JObj().Set("center", L(bc[0], bc[1], bc[2])).Set("extents", L(be[0], be[1], be[2])).Set("radius", radius))
                        .Set("groups", ginfo).Set("files", files).Set("draw_distance", 0L)
                        .Set("source_materials", new List<object>(srcMats)));
                    if (surfaceClass != null) ((JObj)parts[parts.Count - 1]).Set("surface_class", surfaceClass);
                    return;
                }
                totalClusters += clusters.Count;
                parts.Add(new JObj().Set("name", name).Set("cell", L(ca, cb)).Set("type", "CollisionRSData").Set("role", "ridable").Set("drive_on", 1L)
                    .Set("physics_type", "MXBike").Set("physics_type_value", 0L).Set("model", name).Set("surface", name).Set("collis", name)
                    .Set("material_list", new List<object>(gmats)).Set("origin", L(origin[0], origin[1], origin[2]))
                    .Set("matrix", L(1.0, 0L, 0L, 0L, 0L, 1.0, 0L, 0L, 0L, 0L, 1.0, 0L, origin[0], origin[1], origin[2], 1.0))
                    .Set("trncol_tris", (long)ids.Count).Set("render_tris", (long)rids.Count).Set("collision_only_tris", nCo)
                    .Set("clusters", (long)clusters.Count).Set("collision_tris", (long)nSplit)
                    .Set("bounds", new JObj().Set("center", L(bc[0], bc[1], bc[2])).Set("extents", L(be[0], be[1], be[2])).Set("radius", radius))
                    .Set("groups", ginfo).Set("files", files).Set("draw_distance", 0L)
                    .Set("source_materials", new List<object>(srcMats)));
                if (surfaceClass != null) ((JObj)parts[parts.Count - 1]).Set("surface_class", surfaceClass);
            }
            log("  parts: " + parts.Count + " cells, " + ne + " trncol triangles (" + mergedCo + " collision-only merged), " + totalClusters + " clusters");
            pstats = new JObj().Set("render_tris", nHasR).Set("collision_only", ne - nHasR).Set("merged_collision_only", mergedCo);
            if (bounds != null) pstats.Set("in_reset", new JObj().Set("parts", beyondParts).Set("trncol_tris", beyondTris));
            return parts;
        }

        // ===================================================================================================== checks
        static void Centroids(double[] T, out double[] c)
        {
            int n = T.Length / 9; c = new double[3 * n];
            for (int i = 0; i < n; i++) for (int k = 0; k < 3; k++) c[3 * i + k] = ((T[9 * i + k] + T[9 * i + 3 + k]) + T[9 * i + 6 + k]) / 3;
        }
        /// match(A, B): for every triangle of A its best rotation-invariant max-vertex error against the 8 triangles of B whose
        /// centroids are nearest; (err, index into B). po: the stage's threads and cancel token.
        static void Match(double[] A, double[] B, ParallelOptions po, out double[] err, out int[] idx)
        {
            int na = A.Length / 9, nb = B.Length / 9;
            var e = new double[na]; var bj = new int[na];
            if (na == 0 || nb == 0) { for (int i = 0; i < na; i++) e[i] = double.PositiveInfinity; err = e; idx = bj; return; }
            Centroids(B, out double[] cb); Centroids(A, out double[] ca);
            var grid = new UxImaging.PointGrid(cb);
            int k = Math.Min(8, nb);
            Parallel.For(0, na, po, () => (new int[k], new double[k]), (i, _, buf) =>
            {
                int found = grid.Query(ca[3 * i], ca[3 * i + 1], ca[3 * i + 2], k, buf.Item1, buf.Item2);
                double best = double.PositiveInfinity; int bi = 0;
                for (int c = 0; c < found; c++)
                {
                    int j = buf.Item1[c]; double em = double.PositiveInfinity;
                    for (int s = 0; s < 3; s++)
                    {   // np.roll(Bc, s, axis=1): vertex v of the rolled triangle is vertex (v - s) mod 3
                        double mx = 0;
                        for (int v = 0; v < 3; v++)
                        {
                            int bv = (v - s + 3) % 3;
                            for (int d = 0; d < 3; d++) { double df = Math.Abs(B[9 * j + 3 * bv + d] - A[9 * i + 3 * v + d]); if (df > mx || double.IsNaN(df)) mx = df; }
                        }
                        if (mx < em) em = mx;
                    }
                    if (em < best) { best = em; bi = j; }
                }
                e[i] = best; bj[i] = bi;
                return buf;
            }, _ => { });
            err = e; idx = bj;
        }

        /// check_parts: every part read back with the Reflex mesh readers and compared with the source triangles (Untamed frame).
        static JObj CheckParts(Source src, Hf hfr, List<object> parts, UxWork outdir, int jobs, HashSet<int> beyondIds = null)
        {
            var opts = new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = src.cancel };
            double[] P = src.P; int[] I = src.I; int[] rt = src.rtri;
            var res = new JObj().Set("parts", (long)parts.Count); var problems = new List<object>(); res.Set("problems", problems);
            if (parts.Count == 0) { res.Set("collis_match", true).Set("render_match", true).Set("missing_collision", 0L).Set("missing_render", 0L); return res; }
            var exIds = new List<int>(); for (int i = 0; i < src.nt; i++) if (hfr.excl[i]) exIds.Add(i);
            var CT = new List<double>(); var RT = new List<double>(); long groupsBad = 0, nclusters = 0;
            foreach (object po in parts)
            {
                var p = (JObj)po; string pname = (string)p.Get("name");
                var ol = (List<object>)p.Get("origin"); double[] o = { (double)ol[0], (double)ol[1], (double)ol[2] };
                var files = (JObj)p.Get("files");
                int ctStart = CT.Count;
                if (files.Get("collis") is JObj cf)      // a part beyond a freestyle world's boundary has none (drawn only)
                {
                    var cl = UxRmesh.ReadCollis(outdir.ReadBytes((string)cf.Get("file")), out uint kind);
                    UxBin.Require(kind == 22, pname + ": collis kind " + kind);
                    nclusters += cl.Count;
                    foreach (var c in cl) for (int i = 0; i < c.t.Length; i++) CT.Add((double)(float)(c.c[i % 3] + c.t[i]) + o[i % 3]);
                }
                else if (!(p.Get("in_reset") is bool bb && bb)) problems.Add(pname + ": no collis");
                var gs = UxRmesh.ReadSurface(outdir.ReadBytes((string)((JObj)files.Get("surface")).Get("file")));
                var m = UxRmesh.ReadModel(outdir.ReadBytes((string)((JObj)files.Get("model")).Get("file")));
                var ml = (List<object>)p.Get("material_list");
                bool sameMats = m.materials.Count == ml.Count; for (int i = 0; sameMats && i < ml.Count; i++) sameMats = m.materials[i] == (string)ml[i];
                if (m.materials.Count != gs.Count || !sameMats || m.draw_distance != 0) problems.Add(pname + ": model/surface mismatch");
                int rtLast = RT.Count;
                foreach (var g in gs)
                {
                    if (g.VertexCount > UxCommon.Limits.MaxGroupVerts || g.strip.Length > UxCommon.Limits.MaxGroupStripIndices) groupsBad++;
                    int[] t = UxRmesh.StripToTris(g.strip);
                    rtLast = RT.Count;
                    foreach (int vi in t) for (int c = 0; c < 3; c++) RT.Add((double)UxNp.HalfToFloat(UxBin.U16LE(g.verts, vi * UxRmesh.STRIDE + 2 * c)) + o[c]);
                }
                if (gs.Count > UxCommon.Limits.MaxGroupsPerModel) problems.Add(pname + ": " + gs.Count + " groups");
                // bounds cover render + collision (the part's collision triangles and its last group's render triangles, as Python)
                var bnd = (JObj)p.Get("bounds"); var bcl = (List<object>)bnd.Get("center"); var bel = (List<object>)bnd.Get("extents");
                bool outsideB = false;
                void Test(List<double> a, int from) { for (int i = from; i < a.Count && !outsideB; i++) { int c = i % 3; if (Math.Abs((a[i] - o[c]) - (double)bcl[c]) > (double)bel[c] + 1e-3) outsideB = true; } }
                Test(CT, ctStart); Test(RT, rtLast);
                if (outsideB) problems.Add(pname + ": bounds do not cover the geometry");
            }
            double[] CTa = CT.ToArray(), RTa = RT.ToArray();
            int ne = exIds.Count; var srcC = new double[9 * ne];
            for (int i = 0; i < ne; i++) for (int v = 0; v < 3; v++) for (int c = 0; c < 3; c++) srcC[9 * i + 3 * v + c] = P[3 * I[3 * exIds[i] + v] + c];
            var degen = new bool[ne]; long nDegen = 0;
            var srcAll = srcC; int neAll = ne;
            if (beyondIds != null && beyondIds.Count > 0)
            {   // the collision is compared with the triangles of the parts that keep it (the render check below takes them all)
                var keep = new List<double>();
                for (int i = 0; i < ne; i++) if (!beyondIds.Contains(exIds[i])) for (int k = 0; k < 9; k++) keep.Add(srcC[9 * i + k]);
                srcC = keep.ToArray(); ne = srcC.Length / 9; degen = new bool[ne];
            }
            for (int i = 0; i < ne; i++)
            {
                int t = 9 * i;
                double ux = srcC[t + 3] - srcC[t], uy = srcC[t + 4] - srcC[t + 1], uz = srcC[t + 5] - srcC[t + 2], vx = srcC[t + 6] - srcC[t], vy = srcC[t + 7] - srcC[t + 1], vz = srcC[t + 8] - srcC[t + 2];
                double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
                degen[i] = Math.Sqrt(x * x + y * y + z * z) <= 1e-9; if (degen[i]) nDegen++;
            }
            long missC = 0, strayC = 0;
            bool splitNeeded = CTa.Length / 9 != ne - nDegen;
            if (splitNeeded)
            {
                // (Clearwater round) a split triangle's new vertices are edge midpoints, never source vertices: each collision triangle must
                // lie ON a source triangle (its 3 vertices within 2e-3 ft of the plane and inside the triangle) of one of the 16 source
                // triangles whose centroids are nearest its centroid
                Centroids(srcC, out double[] cs); Centroids(CTa, out double[] cct);
                var grid = new UxImaging.PointGrid(cs);
                int nct = CTa.Length / 9; var far = new bool[nct];
                int kk = Math.Min(16, ne);
                Parallel.For(0, nct, opts, () => (new int[kk], new double[kk]), (i, _, buf) =>
                {
                    int found = grid.Query(cct[3 * i], cct[3 * i + 1], cct[3 * i + 2], kk, buf.Item1, buf.Item2);
                    double best = double.PositiveInfinity;
                    for (int c = 0; c < found; c++)
                    {
                        int j = 9 * buf.Item1[c];
                        double ax = srcC[j], ay = srcC[j + 1], az = srcC[j + 2], bx = srcC[j + 3], by = srcC[j + 4], bz = srcC[j + 5], cx = srcC[j + 6], cy = srcC[j + 7], cz = srcC[j + 8];
                        double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
                        double nx = uy * vz - uz * vy, ny_ = uz * vx - ux * vz, nz = ux * vy - uy * vx;          // np.cross
                        double nn = Math.Sqrt((nx * nx + ny_ * ny_) + nz * nz), nm = Math.Max(nn, 1e-12);
                        double n1x = nx / nm, n1y = ny_ / nm, n1z = nz / nm;
                        double worst = 0;
                        for (int v = 0; v < 3; v++)
                        {
                            double px = CTa[9 * i + 3 * v], py = CTa[9 * i + 3 * v + 1], pz = CTa[9 * i + 3 * v + 2];
                            double dpl = Math.Abs(EinsumDot(px - ax, py - ay, pz - az, n1x, n1y, n1z));
                            // cross(c3 - b, p - b) . n1 / nn and cross(a - c3, p - c3) . n1 / nn
                            double e0x = cx - bx, e0y = cy - by, e0z = cz - bz, q0x = px - bx, q0y = py - by, q0z = pz - bz;
                            double w0 = EinsumDot(e0y * q0z - e0z * q0y, e0z * q0x - e0x * q0z, e0x * q0y - e0y * q0x, n1x, n1y, n1z) / nm;
                            double e1x = ax - cx, e1y = ay - cy, e1z = az - cz, q1x = px - cx, q1y = py - cy, q1z = pz - cz;
                            double w1 = EinsumDot(e1y * q1z - e1z * q1y, e1z * q1x - e1x * q1z, e1x * q1y - e1y * q1x, n1x, n1y, n1z) / nm;
                            double w2 = 1.0 - w0 - w1;
                            double outv = Math.Max(0.0, -Math.Min(Math.Min(w0, w1), w2)) * Math.Sqrt(Math.Max(nn, 0));
                            worst = Math.Max(worst, Math.Max(dpl, outv));
                        }
                        best = Math.Min(best, worst);
                    }
                    far[i] = best > 2e-3;
                    return buf;
                }, _ => { });
                strayC = Count(far);
                res.Set("collision_note", "long-edge split: " + nct + " collision triangles for " + ne + " source triangles");
            }
            else
            {
                var nd = new double[9 * (ne - nDegen)]; int at = 0;
                for (int i = 0; i < ne; i++) if (!degen[i]) { Array.Copy(srcC, 9 * i, nd, at, 9); at += 9; }
                Match(nd, CTa, opts, out double[] e1, out _); Match(CTa, srcC, opts, out double[] e2, out _);
                foreach (double e in e1) if (e > 2e-3) missC++;
                foreach (double e in e2) if (e > 2e-3) strayC++;
            }
            // render: every excluded triangle with a render twin is drawn once, same winding, positions within the FLOAT16 error
            long neColl = ne; srcC = srcAll; ne = neAll;
            var srcRl = new List<double>();
            for (int i = 0; i < ne; i++) if (rt[exIds[i]] >= 0) for (int k = 0; k < 9; k++) srcRl.Add(srcC[9 * i + k]);
            double[] srcR = srcRl.ToArray(); int nr = srcR.Length / 9;
            Match(srcR, RTa, opts, out double[] err, out int[] jj);
            long flips = 0, sliver = 0, sliverFlips = 0; double maxErr = 0;
            for (int i = 0; i < nr; i++)
            {
                int j = 9 * jj[i], t = 9 * i;
                double ax = 0, ay = 0, az = 0;
                if (RTa.Length > 0)
                {
                    double ux = RTa[j + 3] - RTa[j], uy = RTa[j + 4] - RTa[j + 1], uz = RTa[j + 5] - RTa[j + 2], vx = RTa[j + 6] - RTa[j], vy = RTa[j + 7] - RTa[j + 1], vz = RTa[j + 8] - RTa[j + 2];
                    ax = uy * vz - uz * vy; ay = uz * vx - ux * vz; az = ux * vy - uy * vx;
                }
                double sx, sy, sz;
                {
                    double ux = srcR[t + 3] - srcR[t], uy = srcR[t + 4] - srcR[t + 1], uz = srcR[t + 5] - srcR[t + 2], vx = srcR[t + 6] - srcR[t], vy = srcR[t + 7] - srcR[t + 1], vz = srcR[t + 8] - srcR[t + 2];
                    sx = uy * vz - uz * vy; sy = uz * vx - ux * vz; sz = ux * vy - uy * vx;
                }
                double longest = Math.Max(Math.Max(Len(srcR, t + 3, t), Len(srcR, t + 6, t + 3)), Len(srcR, t, t + 6));
                bool big = Math.Sqrt(sx * sx + sy * sy + sz * sz) / Math.Max(longest, 1e-12) >= SLIVER_WIDTH_FT;
                bool flipped = EinsumDot(ax, ay, az, sx, sy, sz) <= 0;
                if (flipped && big) flips++;
                if (!big) { sliver++; if (flipped) sliverFlips++; }
                if (i == 0 || err[i] > maxErr) maxErr = err[i];
            }
            int nRT = RTa.Length / 9;
            res.Set("sliver_tris", sliver).Set("sliver_flips", sliverFlips)
                .Set("collision_tris", (long)(CTa.Length / 9)).Set("source_tris", (long)ne).Set("degenerate_source_tris", nDegen)
                .Set("collis_missing", missC).Set("collis_stray", strayC).Set("clusters", nclusters)
                .Set("render_tris", (long)nRT).Set("render_source_tris", (long)nr).Set("render_count_equal", nRT == nr)
                .Set("render_max_err_ft", nr > 0 ? maxErr : 0.0).Set("render_winding_flips", flips).Set("groups_over_limit", groupsBad);
            if (beyondIds != null && beyondIds.Count > 0) res.Set("collision_source_tris", neColl).Set("in_reset_tris", (long)beyondIds.Count);
            res.Set("ok", problems.Count == 0 && missC == 0 && strayC == 0 && nRT == nr && (nr == 0 || maxErr <= 1.0 / 16) && flips == 0 && groupsBad == 0);
            return res;
        }

        /// check_coverage: every trncol triangle is in the HF (kept) or in the excluded set (written as parts).
        static JObj CheckCoverage(Source src, Hf hfr)
        {
            double[] P = src.P; int[] I = src.I; int S = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            float[] h = hfr.h;                                // read as float64
            long nUp = 0, over = 0, nSteep = 0, steepBad = 0, nEx = 0, nKept = 0; double emax = 0; bool anyUp = false;
            for (int t = 0; t < src.nt; t++)
            {
                if (hfr.excl[t]) { nEx++; continue; }
                nKept++;
                if (!src.inner[t]) continue;                         // DESIGN 24: only triangles inside the national's square
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double cx = ((P[a] + P[b]) + P[c]) / 3, cy = ((P[a + 1] + P[b + 1]) + P[c + 1]) / 3, cz = ((P[a + 2] + P[b + 2]) + P[c + 2]) / 3;
                bool upf = src.ny[t] > UP_NY;
                if (upf && src.ar[t] > 0)
                {
                    double e = Math.Abs(Bilinear(h, S, X0, Z1, HF_RES, cx, cz) - src.lift - cy);
                    nUp++; if (e > 0.6) over++; if (!anyUp || e > emax) emax = e; anyUp = true;
                }
                if (!upf)
                {   // steep kept: the triangle's own y range against the HF range of its centroid's 2 x 2 bilinear support (+-0.6 ft)
                    nSteep++;
                    double cc = (cx - X0) / HF_RES - 0.5, rr = (Z1 - cz) / HF_RES - 0.5;
                    double fc0 = Math.Floor(cc), fr0 = Math.Floor(rr);
                    int c0 = fc0 < 0 ? 0 : fc0 > S - 2 ? S - 2 : (int)fc0, r0 = fr0 < 0 ? 0 : fr0 > S - 2 ? S - 2 : (int)fr0;
                    double q0 = h[r0 * S + c0] - src.lift, q1 = h[r0 * S + c0 + 1] - src.lift, q2 = h[(r0 + 1) * S + c0] - src.lift, q3 = h[(r0 + 1) * S + c0 + 1] - src.lift;
                    double qmin = Math.Min(Math.Min(q0, q1), Math.Min(q2, q3)), qmax = Math.Max(Math.Max(q0, q1), Math.Max(q2, q3));
                    double ymin = Math.Min(Math.Min(P[a + 1], P[b + 1]), P[c + 1]), ymax = Math.Max(Math.Max(P[a + 1], P[b + 1]), P[c + 1]);
                    if (!(qmin <= ymax + 0.6 && qmax >= ymin - 0.6)) steepBad++;
                }
            }
            return new JObj().Set("kept_up", nUp).Set("kept_up_centroid_over_0_6ft", over).Set("kept_up_centroid_max_err", anyUp ? emax : 0.0)
                .Set("kept_steep", nSteep).Set("kept_steep_outside_hf_range", steepBad).Set("excluded", nEx).Set("total", (long)src.nt)
                .Set("accounted", nKept + nEx == src.nt);
        }

        static JObj CheckOutside(Hf hfr)
        {
            int N = hfr.h.Length; double Lf = hfr.lift;
            long have = 0, viol = 0, viol3 = 0, violStrict = 0, strict = 0, unc = 0; double maxExcess = double.NegativeInfinity;
            for (int i = 0; i < N; i++)
            {
                double h = hfr.h[i]; bool outside = !hfr.foot_ext[i];
                double low = hfr.low != null ? hfr.low[i] : double.NaN, lowc = hfr.low_c != null ? hfr.low_c[i] : double.NaN;      // null: none drawn
                bool hv = outside && Finite(low); bool u = hfr.unclampable[i];
                if (hv) have++; if (u) unc++;
                bool above = Finite(low) && h > low + Lf - CLAMP_MARGIN_FT + 1e-6;
                if (hv && !u && above) { viol++; double ex = h - low - Lf + CLAMP_MARGIN_FT; if (ex > maxExcess) maxExcess = ex; }
                if (outside && !u && Finite(lowc) && h > lowc + Lf - CLAMP_MARGIN_FT + 1e-6) viol3++;
                if (hv && above) violStrict++;
                if (!hfr.foot[i] && above) strict++;
            }
            return new JObj().Set("footprint", "trncol pixel-centre coverage + " + FOOT_RING + " px ring (footprint.npy code 1)")
                .Set("outside_px_with_geometry", have).Set("violations", viol).Set("below_hf_floor_px", unc).Set("violations_strict", violStrict)
                .Set("ring_px_above_geometry", strict).Set("violations_3x3", viol3).Set("max_excess_ft", viol > 0 ? maxExcess : 0.0);
        }

        /// hf_preview: the heights through matplotlib's 'terrain' colour map (0.5 .. 99.9 percentile), the outside darkened.
        static byte[] HfPreview(Hf hfr)
        {
            int N = hfr.h.Length; float[] h = hfr.h;          // read as float64
            var sorted = new double[N]; for (int i = 0; i < N; i++) sorted[i] = h[i];
            Array.Sort(sorted);
            double lo = UxImaging.PercentileSorted(sorted, 0.5), hi = UxImaging.PercentileSorted(sorted, 99.9);
            double span = Math.Max(hi - lo, 1e-6);
            double[] lut = UxImaging.TerrainLut(); var o = new byte[3 * N];
            for (int i = 0; i < N; i++)
            {
                double x = (h[i] - lo) / span; x = x < 0 ? 0 : x > 1 ? 1 : x;
                double xa = x * 256; if (xa == 256) xa = 255;
                int k = (int)xa; if (k < 0) k = 0; if (k > 255) k = 255;
                for (int c = 0; c < 3; c++)
                {
                    double v = lut[3 * k + c]; if (!hfr.foot[i]) v *= 0.55;
                    o[3 * i + c] = U8(v);
                }
            }
            return o;
        }

        /// Python '%02d' % v: zero-padded to two characters, the sign included in the width.
        static string Pct02d(long v) => v >= 0 ? v.ToString("00", System.Globalization.CultureInfo.InvariantCulture) : v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // ===================================================================================================== national ground
        /// NAT_MASK_FROM_MACRO (Clearwater): a national whose whole-terrain colour map carries the grass / dirt layout but which has no
        /// whole-terrain mask. Grass weight (mask R) = 1 between the luminance ramps lum_hi (hi0, hi1) and lum_lo (lo0, lo1).
        static readonly Dictionary<string, (double hi0, double hi1, double lo0, double lo1)> NAT_MASK_FROM_MACRO =
            new Dictionary<string, (double, double, double, double)>(StringComparer.Ordinal) { { "Clearwater_WORLD", (0.48, 0.56, 0.12, 0.22) } };
        const int NAT_GROUND_BAND = 64;          // rows per band: the means run in row order, the arrays are kept only when asked for

        /// nat_ground(src, hfr, ground) (DESIGN 24, nationals only): the Untamed ground layout on the HF pixel grid for the national ground
        /// look. mat: the render material of the top kept trncol triangle (-1 none); mask: the whole-terrain 'mask' role texture (Untamed's
        /// grass / dirt layout, R = grass), macro: the 'base' role colour map, each through the planar map the ground section chose (its
        /// coefficients as terrain.json holds them, rounded to 8 decimals), float32 (size, size, 3); mat_names. rec = national.ground:
        /// {mask, macro: {texture, map, mean (float32 .mean(0) of the (n, 3) values, rounded to 4)} or null}. The arrays are returned only
        /// when keep; the record is computed either way, band by band.
        static UxNatGround NatGround(Source src, Hf hfr, Ground ground, bool keep, UxWork persist, int jobs, out JObj rec)
        {
            int S = src.g.size, N = S * S; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            // persist (M7): the arrays the national ground look, the zones and the forest read later (UxNatGroundMaps), written to the work
            // store: mat whole, mask / macro only on the 2048 client grid (what on_client gives them), so nothing is held across stages
            // mat: the top kept triangle per pixel, rastered band by band (NAT_GROUND_BAND rows); each band rasters, in ascending order, the
            // kept triangles whose row range (the rasteriser's own bounds, +-1 row) reaches it, so every pixel is the whole raster's
            short[] mat = null;
            int nb = (S + NAT_GROUND_BAND - 1) / NAT_GROUND_BAND;
            int[] bandStart = null, bandTris = null;
            if (keep || persist != null)
            {
                mat = new short[N];
                var lo = new int[src.nt]; var hi = new int[src.nt]; var count = new int[nb + 1];
                double[] P = src.P; int[] I = src.I;
                for (int t = 0; t < src.nt; t++)
                {
                    lo[t] = 0; hi[t] = -1;
                    if ((hfr.excl_look ?? hfr.excl)[t]) continue;
                    double za = P[3 * I[3 * t] + 2], zb = P[3 * I[3 * t + 1] + 2], zc = P[3 * I[3 * t + 2] + 2];
                    double zmin = Math.Min(Math.Min(za, zb), zc), zmax = Math.Max(Math.Max(za, zb), zc);
                    double fr0 = Math.Max(Math.Ceiling((Z1 - zmax) / HF_RES - 0.5) - 1, 0), fr1 = Math.Min(Math.Floor((Z1 - zmin) / HF_RES - 0.5) + 1, S - 1);
                    if (!(fr1 >= fr0)) continue;                       // off the grid, or NaN: the rasteriser skips it too
                    lo[t] = (int)fr0 / NAT_GROUND_BAND; hi[t] = (int)fr1 / NAT_GROUND_BAND;
                    for (int b = lo[t]; b <= hi[t]; b++) count[b + 1]++;
                }
                bandStart = new int[nb + 1];
                for (int b = 0; b < nb; b++) bandStart[b + 1] = bandStart[b] + count[b + 1];
                bandTris = new int[bandStart[nb]];
                var fill = (int[])bandStart.Clone();
                for (int t = 0; t < src.nt; t++) for (int b = lo[t]; b <= hi[t]; b++) bandTris[fill[b]++] = t;       // ascending t per band
            }
            JObj roles = TextureRoles(src);
            var tmaps = ground.json.Get("texture_maps") as JObj ?? new JObj();
            var maps = new Dictionary<string, double[]>(StringComparer.Ordinal);
            if (ground.json.Get("uv_maps") is List<object> ul)
                foreach (object mo in ul)
                {
                    var m = (JObj)mo; var rows = (List<object>)m.Get("coef"); var c = new double[6];
                    for (int i = 0; i < 3; i++) for (int j = 0; j < 2; j++) c[2 * i + j] = UxJson.Num(((List<object>)rows[i])[j]);
                    maps[(string)m.Get("id")] = c;
                }
            rec = new JObj().Set("mask", null).Set("macro", null);
            var srcImg = new FImg[2]; var srcCoef = new double[2][]; var srcName = new string[2]; var srcMap = new string[2];
            string[] roleOf = { "mask", "base" };
            for (int k = 0; k < 2; k++)
            {
                var names = new List<string>();
                foreach (var kv in roles.items) if (kv.Value as string == roleOf[k] && tmaps.Has(kv.Key)) names.Add(kv.Key);
                if (names.Count == 0) continue;
                names.Sort(string.CompareOrdinal);
                srcName[k] = names[0];
                srcImg[k] = TextureRgba(src, names[0]) ?? throw new UxException("nat_ground: no texture " + names[0]);
                srcMap[k] = (string)((JObj)tmaps.Get(names[0])).Get("map");
                srcCoef[k] = maps[srcMap[k]];
            }
            bool fromMacro = NAT_MASK_FROM_MACRO.TryGetValue(src.lv.disc, out var mm) && srcImg[1] != null;
            float[] mask = keep && (srcImg[0] != null || fromMacro) ? new float[3 * N] : null, macro = keep && srcImg[1] != null ? new float[3 * N] : null;
            int GC = UxDirtLook.G; int[] cix = persist != null ? UxDirtLook.ClientIndex(S, S - 1) : null;
            float[] maskC = persist != null && (srcImg[0] != null || fromMacro) ? new float[3 * GC * GC] : null, macroC = persist != null && srcImg[1] != null ? new float[3 * GC * GC] : null;
            int ci0 = 0;                                                     // the first client row not filled yet (cix is ascending)
            // float32 sums in row order: [0] the mask texture, [1] the macro texture, [2] the mask derived from the macro (Clearwater)
            var sums = new float[3][] { new float[3], new float[3], new float[3] };
            var band = new float[3][]; for (int k = 0; k < 3; k++) band[k] = new float[3 * NAT_GROUND_BAND * S];
            float w0 = 0.2126f, w1 = 0.7152f, w2 = 0.0722f;
            float hi1 = (float)mm.hi1, hiDiv = (float)(mm.hi1 - mm.hi0), lo0 = (float)mm.lo0, loDiv = (float)(mm.lo1 - mm.lo0);
            for (int r0 = 0; r0 < S; r0 += NAT_GROUND_BAND)
            {
                src.cancel.ThrowIfCancellationRequested();
                int nr = Math.Min(NAT_GROUND_BAND, S - r0);
                if (mat != null)
                {
                    int b = r0 / NAT_GROUND_BAND, m = bandStart[b + 1] - bandStart[b];
                    var bf = new int[3 * m];
                    for (int j = 0; j < m; j++) Array.Copy(src.I, 3 * bandTris[bandStart[b] + j], bf, 3 * j, 3);
                    Raster(src.P, bf, m, X0, Z1, HF_RES, r0, nr, S, true, out _, out int[] tri);
                    for (int i = 0; i < nr * S; i++) mat[r0 * S + i] = (short)(tri[i] >= 0 ? src.cm[bandTris[bandStart[b] + tri[i]]] : -1);
                }
                Parallel.For(0, nr, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = src.cancel }, dr =>
                {
                    int r = r0 + dr; double z = Z1 - (r + 0.5) * HF_RES;
                    for (int c = 0; c < S; c++)
                    {
                        double x = X0 + (c + 0.5) * HF_RES; int q = 3 * (dr * S + c);
                        for (int k = 0; k < 2; k++)
                        {
                            if (srcImg[k] == null) continue;
                            ApplyMap(srcCoef[k], x, z, out double u, out double v);
                            for (int ch = 0; ch < 3; ch++) band[k][q + ch] = (float)Sample(srcImg[k], ch, u, v);       // .astype(np.float32)
                        }
                        if (fromMacro)
                        {   // lum = macro @ float32 (0.2126, 0.7152, 0.0722): cblas_sgemv on the reference machine over a contiguous (S, 3) block
                            // (lda 3), whose kernel line a0 x0 + a1 x1 + a2 x2 is contracted to fma(b, w2, fma(g, w1, r * w0)); measured bit for bit
                            // on Clearwater's 4.2M pixels (TileRgb's strided RGBA slice takes the kernel's other branch, another order).
                            // g = clip((hi1 - lum) / (hi1 - hi0), 0, 1) * clip((lum - lo0) / (lo1 - lo0), 0, 1), all float32 (the Python scalars are weak)
                            float mr = band[1][q], mg = band[1][q + 1], mb = band[1][q + 2];
                            float lum = UxNp.Fma(mb, w2, UxNp.Fma(mg, w1, (float)(mr * w0)));
                            float a = (float)((float)(hi1 - lum) / hiDiv), b = (float)((float)(lum - lo0) / loDiv);
                            a = a < 0f ? 0f : a > 1f ? 1f : a; b = b < 0f ? 0f : b > 1f ? 1f : b;
                            band[2][q] = (float)(a * b); band[2][q + 1] = 0f; band[2][q + 2] = 0f;
                        }
                    }
                });
                int nq = 3 * nr * S;
                for (int k = 0; k < 3; k++)
                {
                    if (k < 2 ? srcImg[k] == null : !fromMacro) continue;
                    float[] s = sums[k], bk = band[k];
                    for (int q = 0; q < nq; q += 3) { s[0] = (float)(s[0] + bk[q]); s[1] = (float)(s[1] + bk[q + 1]); s[2] = (float)(s[2] + bk[q + 2]); }
                }
                if (macro != null) Array.Copy(band[1], 0, macro, 3 * r0 * S, nq);
                if (mask != null) Array.Copy(fromMacro ? band[2] : band[0], 0, mask, 3 * r0 * S, nq);
                for (; cix != null && ci0 < GC && cix[ci0] < r0 + nr; ci0++)
                {   // on_client(arr, S - 1): arr[cix][:, cix]
                    int sr = cix[ci0] - r0;
                    for (int cj = 0; cj < GC; cj++)
                    {
                        int q = 3 * (sr * S + cix[cj]), d = 3 * (ci0 * GC + cj);
                        if (macroC != null) { macroC[d] = band[1][q]; macroC[d + 1] = band[1][q + 1]; macroC[d + 2] = band[1][q + 2]; }
                        if (maskC != null) { float[] bm = fromMacro ? band[2] : band[0]; maskC[d] = bm[q]; maskC[d + 1] = bm[q + 1]; maskC[d + 2] = bm[q + 2]; }
                    }
                }
            }
            if (persist != null) UxNatGroundMaps.Write(persist, S, mat, maskC, macroC);
            List<object> Mean(float[] s) { var o = new List<object>(); for (int ch = 0; ch < 3; ch++) o.Add(UxNp.PyRound((double)(float)(s[ch] / (float)N), 4)); return o; }
            for (int k = 0; k < 2; k++)
                if (srcImg[k] != null)
                    rec.Set(k == 0 ? "mask" : "macro", new JObj().Set("texture", srcName[k]).Set("map", srcMap[k]).Set("mean", Mean(sums[k])));
            if (fromMacro)
                rec.Set("mask", new JObj().Set("texture", "derived from macro " + srcName[1] + " luminance")
                    .Set("rule", new JObj().Set("lum_hi", L(mm.hi0, mm.hi1)).Set("lum_lo", L(mm.lo0, mm.lo1)))
                    .Set("replaced", rec.Get("mask")).Set("mean", Mean(sums[2])));
            if (!keep) return null;
            return new UxNatGround { size = S, mat = mat, mask = mask, macro = macro, matNames = src.mats.ToArray() };
        }

        // ===================================================================================================== main build
        /// The stage: ux_terrain.build(level, write, tint, occ_map). Reads ctx.work "level.json" and the level's disc assets; writes
        /// ctx.work "terrain/...". Returns the terrain.json document. progress(step, fraction) is optional.
        public static JObj Convert(UxContext ctx, UxTerrainOptions options = null, Action<string, double> progress = null)
            => Convert(ctx.disc, ctx.work, options, progress, ctx.cancel, ctx.log);

        public static JObj Convert(UxDiscLevel disc, UxWork work, UxTerrainOptions options = null, Action<string, double> progress = null, CancellationToken cancel = default, Action<string> log = null)
            => Convert(disc, work, false, out _, options, progress, cancel, log);

        /// The stage, and on a national (when keepNatGround) the Untamed ground layout on the HF grid that Python saves as
        /// terrain/nat_ground.npz: here it stays in memory (natGround; null on a stadium or without keepNatGround) and no npz is written
        /// (the npz carries zip time stamps; terrain.json 'files' therefore has no nat_ground.npz entry). Its record
        /// (national.ground) is in terrain.json either way.
        public static JObj Convert(UxDiscLevel disc, UxWork work, bool keepNatGround, out UxNatGround natGround, UxTerrainOptions options = null, Action<string, double> progress = null,
            CancellationToken cancel = default, Action<string> log = null)
        {
            natGround = null;
            var opt = options ?? new UxTerrainOptions();
            int jobs = opt.jobs > 0 ? opt.jobs : Math.Max(1, Environment.ProcessorCount);
            Action<string> lg = UxCommon.Logger(TOOL + " " + disc.lv.shortName, log ?? (s => { }));
            void Step(string what, double f) { cancel.ThrowIfCancellationRequested(); if (opt.collect) GC.Collect(); progress?.Invoke(what, f); }
            Step("terrain: reading", 0.0);
            var src = new Source(disc, work, cancel);
            var lv = src.lv;
            int HF_SIZE = src.g.size; double X0 = src.g.x0, Z1 = src.g.z1, HF_RES = src.g.res;
            UxWork outdir = work.Sub("terrain");
            lg(lv.disc + ": " + src.nt + " trncol tris, " + src.rF.Length / 3 + " render tris, " + src.mats.Count + " materials " + PyList(src.mats));
            var problems = new List<object>(); var warnings = new List<object>();
            List<int> exMat = ExclusionMaterials(src, problems);
            bool fmx = UxCommon.IsFmx(lv);
            if (fmx && !exMat.Contains(-1))
            {   // FREESTYLE.md: the freestyle ramps' riding faces are collision-only trncol triangles (the steel ramp model draws them). They
                // leave the HF and are carried by their ramp CollisionRSData (UxFreestyle), not built as terrain parts.
                exMat.Add(-1); exMat = SortedSet(exMat);
            }
            Step("terrain: heightfield", 0.05);
            Hf hfr = BuildHeightfield(src, exMat, lg, jobs);
            // checks.outside reads only the heightfield's grids: computed now so the two drawn-geometry grids (low, low_c) are not kept
            // through the ground and the parts (the JSON key order does not depend on when a value is computed)
            JObj checkOutside = CheckOutside(hfr);
            hfr.low = null; hfr.low_c = null;
            var carried = new bool[src.nt]; long nCarried = 0;
            if (fmx) for (int i = 0; i < src.nt; i++) if (hfr.excl_mat[i] && src.cm[i] < 0) { carried[i] = true; nCarried++; }
            // hfp: the parts' triangle set (= hfr when nothing is carried)
            Hf hfp = hfr;
            if (nCarried > 0)
            {
                hfp = new Hf { h = hfr.h, foot = hfr.foot, foot_ext = hfr.foot_ext, cov = hfr.cov, excl = new bool[src.nt], excl_mat = hfr.excl_mat, edge = hfr.edge,
                    unclampable = hfr.unclampable, lift = hfr.lift, stats = hfr.stats };
                for (int i = 0; i < src.nt; i++) hfp.excl[i] = hfr.excl[i] && !carried[i];
            }
            bool allMesh = UxCommon.IsFrMeshWorld(lv);
            if (allMesh)
            {   // GroundAllMesh: every terrain triangle is a terrain part (but the ramp faces their ramps carry); hfr stays the ground grid's set
                hfp = new Hf { h = hfr.h, foot = hfr.foot, foot_ext = hfr.foot_ext, cov = hfr.cov, excl = new bool[src.nt], excl_mat = hfr.excl_mat, edge = hfr.edge,
                    unclampable = hfr.unclampable, lift = hfr.lift, stats = hfr.stats };
                for (int i = 0; i < src.nt; i++) hfp.excl[i] = !carried[i];
            }
            // a rut world (UxCommon.IsFrRutWorld): the course surface the ground grid follows leaves the parts: it is ridden on the heightfield
            byte[] coursePx = null; JObj courseRec = null; float[] groundLow = null;
            if (allMesh && UxCommon.IsFrRutWorld(lv))
            {
                bool[] on = CourseOnHeightfield(src, hfr.h, carried, jobs, cancel, out coursePx, out courseRec, out groundLow);
                for (int i = 0; i < src.nt; i++) if (on[i]) hfp.excl[i] = false;
                lg("  course on the heightfield: " + courseRec.Get("tris_on") + " of " + courseRec.Get("tris_course") + " course triangles, " + courseRec.Get("pixels") + " samples");
            }
            JObj st = hfr.stats;
            if (UxJson.Int(st.Get("unclampable_px")) != 0)
                problems.Add(Inv(UxJson.Int(st.Get("unclampable_px"))) + " outside pixels need the HF below 0 ft (lifted) to clear drawn geometry at the " + G(src.lift) + " ft lift; caused by " +
                    UxJson.Dumps(st.Get("unclampable_by_entity")) + ". DESIGN 16 rule " + LIFT_RULE + " gives " + G(UxJson.Num(st.Get("lift_required_ft"))) + " ft: set ux_common.LEVEL_Y_LIFT['" + lv.disc + "'] and rerun from ux_level");
            if (UxJson.Num(st.Get("lift_required_ft")) != src.lift)
                problems.Add("lift " + G(src.lift) + " ft != the DESIGN 16 rule " + LIFT_RULE + " = " + G(UxJson.Num(st.Get("lift_required_ft"))) + " ft (lowest drawn geometry outside " +
                    (st.Get("drawn_low_c_min_outside_ft") == null ? "None" : PyFormat.Repr(UxJson.Num(st.Get("drawn_low_c_min_outside_ft")))) + " ft): update ux_common.LEVEL_Y_LIFT['" + lv.disc + "']");
            // (waypoint-roads) an authored run's bridge decks carried by the heightfield (UxAuthored.Row.hfDecks; nothing on every other row)
            JObj decksRec = UxAuthored.RaiseDecks(lv, hfr.h, HF_SIZE, X0, Z1, HF_RES, src.lift);
            if (decksRec != null) lg("  bridge decks on the heightfield: " + decksRec.Get("samples_raised") + " samples raised");
            Step("terrain: fidelity", 0.35);
            JObj fid = Fidelity(src, hfr.h, hfr.excl);
            lg("  fidelity: rms " + UxImaging.PyFixed(UxJson.Num(fid.Get("rms")), 4) + " max " + UxImaging.PyFixed(UxJson.Num(fid.Get("max")), 3) + " (>0.6: " + fid.Get("over_0_6ft") + ")");
            JObj reqs = MaterialRequests(src, hfp, out var gen);
            float hmin = float.PositiveInfinity, hmax = float.NegativeInfinity; foreach (float v in hfr.h) { if (v < hmin) hmin = v; if (v > hmax) hmax = v; }
            var perMat = new JObj(); long collisionOnly = 0;
            { var counts = new long[src.mats.Count]; foreach (int c in src.cm) { if (c < 0) collisionOnly++; else counts[c]++; } for (int k = 0; k < src.mats.Count; k++) perMat.Set(src.MatKey(k), counts[k]); }
            string NameOf(int k) => k >= 0 ? src.mats[k] : COLLISION_ONLY;
            JObj PerMaterial(bool[] pick)
            {
                var counts = new SortedDictionary<int, long>();
                for (int i = 0; i < src.nt; i++) if (pick[i]) { counts.TryGetValue(src.cm[i], out long c); counts[src.cm[i]] = c + 1; }
                var o = new JObj(); foreach (var kv in counts) o.Set(NameOf(kv.Key), kv.Value);
                return o;
            }
            var exNames = new List<object>(); var exIdx = new List<object>(); foreach (int k in exMat) { exNames.Add(NameOf(k)); exIdx.Add((long)k); }
            var hfJson = new JObj().Set("file", "hf.npy")
                .Set("footprint_file", "footprint.npy (uint8 1024x1024: 1 = terrain footprint incl. a " + FOOT_RING + " px ring; 0 = outside, clamped under drawn geometry; 2 = outside but the drawn geometry lies below the HF floor (0 ft), HF = 0 there)")
                .Set("min_ft", (double)hmin).Set("max_ft", (double)hmax)
                .Set("rules", new JObj().Set("hole_margin_ft", HOLE_MARGIN_FT).Set("fill_border_ft", FILL_BORDER_FT).Set("fill_drop_ft", FILL_DROP_FT)
                    .Set("clamp_margin_ft", CLAMP_MARGIN_FT).Set("clamp_safety_ft", CLAMP_SAFETY_FT).Set("clamp_reach_ft", CLAMP_REACH_FT));
            foreach (var kv in st.items) hfJson.Set(kv.Key, kv.Value);
            byte[] levelJson = work.ReadBytes("level.json");
            var result = new JObj().Set("schema", SCHEMA).Set("tool", TOOL).Set("level", lv.disc).Set("short", lv.shortName).Set("mode", lv.mode)
                .Set("terrain", src.tinfo.Get("terrain")).Set("trncol", src.tinfo.Get("trncol")).Set("materials", new List<object>(src.mats))
                .Set("source", new JObj().Set("terrain_md5", src.terrain_rec.Get("md5")).Set("trncol_md5", src.trncol_rec.Get("md5"))
                    .Set("level_json_md5", UxBin.Md5(levelJson)).Set("tool_md5", opt.tool_md5).Set("uxterrain_md5", opt.uxterrain_md5))
                .Set("grid", new JObj().Set("size", (long)HF_SIZE).Set("res_ft", HF_RES).Set("x0", X0).Set("z1", Z1).Set("orientation", "row 0 = +Z, col 0 = -X")
                    .Set("y_lift", src.lift).Set("disp_value", "hf / " + G(UxCommon.HEIGHT_SCALE)).Set("grid_resolution", "1 (enum 0)"))
                .Set("counts", new JObj().Set("trncol_tris", (long)src.nt).Set("render_tris", (long)(src.rF.Length / 3)).Set("collision_only_tris", collisionOnly)
                    .Set("per_material", perMat).Set("orientation_agreement", UxNp.PyRound(src.orient_agree, 6)))
                .Set("excluded_materials", exNames).Set("excluded_material_indices", exIdx)
                .Set("excluded", new JObj().Set("material_tris", Count(hfr.excl_mat)).Set("edge_tris", Count(hfr.edge)).Set("total", Count(hfr.excl))
                    .Set("per_material", PerMaterial(hfr.excl)).Set("edge_per_material", PerMaterial(hfr.edge)).Set("file", "excluded_tris.npy")
                    .Set("rule", "EXCLUDE table (DESIGN 5.7) + edge triangles: kept up-facing triangles within " + G(EDGE_NEAR_FT) + " ft of an excluded triangle or " + G(EDGE_BORDER_FT) +
                        " ft of the footprint border whose surface the final HF misses by > " + G(EDGE_ERR_FT) + " ft (16 sample points)"))
                .Set("heightfield", hfJson).Set("fidelity", fid).Set("problems", problems).Set("warnings", warnings);
            if (nCarried > 0)
                result.Set("carried", new JObj().Set("material", COLLISION_ONLY).Set("tris", nCarried).Set("file", CARRIED_FILE)
                    .Set("rule", "FREESTYLE.md: freestyle ramp riding faces (collision-only trncol triangles) are not in the HF and not terrain parts; each ramp " +
                        "CollisionRSData carries the ones inside its placed collision box (ux_freestyle); excluded_tris.npy = the parts only"));
            if (allMesh)
                result.Set("ground_all_mesh", new JObj().Set("part_tris", Count(hfp.excl)).Set("ground_grid_excluded_tris", Count(hfr.excl))
                    .Set("rule", "UxCommon.FrMeshWorlds: every trncol triangle is a terrain part (drawn and collided); hf.npy is the importer's ground grid only " +
                        "(the kept top surface on the " + Inv(HF_SIZE) + " x " + G(HF_RES) + " ft grid), the track ships a flat token heightfield; excluded_tris.npy = the parts"));
            if (courseRec != null) result.Set("course_heightfield", courseRec);
            if (decksRec != null) result.Set("authored_decks", decksRec);
            if (src.snapped >= 0)
                result.Set("render_twins_snapped", new JObj().Set("tris", src.snapped).Set("render_offset", L(src.T.renderOffset[0], src.T.renderOffset[1], src.T.renderOffset[2]))
                    .Set("rule", "Source.SnapTwins (aligned render mesh on a mesh-ground free ride world): trncol triangles without an exact render twin paired again " +
                        "with each vertex on the nearest render vertex within 0.01 ft (a vertex on a 1/128 ft rounding boundary had left its whole fan undrawn and uncollided)"));
            if (src.crop != null)
            {   // DESIGN 24: the national's crop record
                var nat = new JObj(); foreach (var kv in src.crop.items) nat.Set(kv.Key, kv.Value);
                result.Set("national", nat.Set("rule", NATIONAL_RULE));
            }
            if (!opt.write) return result;

            var filesOut = new JObj();
            byte[] npy = UxImaging.NpyFloat32(hfr.h, HF_SIZE, HF_SIZE);
            outdir.WriteBytes("hf.npy", npy); filesOut.Set("hf.npy", UxBin.Md5(npy));
            var exList = new List<int>(); for (int i = 0; i < src.nt; i++) if (hfp.excl[i]) exList.Add(i);
            npy = UxImaging.NpyInt32(exList.ToArray());
            outdir.WriteBytes("excluded_tris.npy", npy); filesOut.Set("excluded_tris.npy", UxBin.Md5(npy));
            if (nCarried > 0)
            {   // FREESTYLE.md: the ramp faces the ramp entities carry
                var cList = new List<int>(); for (int i = 0; i < src.nt; i++) if (carried[i]) cList.Add(i);
                npy = UxImaging.NpyInt32(cList.ToArray());
                outdir.WriteBytes(CARRIED_FILE, npy); filesOut.Set(CARRIED_FILE, UxBin.Md5(npy));
            }
            var code = new byte[hfr.h.Length]; for (int i = 0; i < code.Length; i++) code[i] = (byte)(hfr.foot_ext[i] ? 1 : hfr.unclampable[i] ? 2 : 0);
            npy = UxImaging.NpyUint8(code, HF_SIZE, HF_SIZE);
            outdir.WriteBytes("footprint.npy", npy); filesOut.Set("footprint.npy", UxBin.Md5(npy));
            if (coursePx != null)
            {   // a rut world: the samples the course is ridden on (UxBuildTrack.RutHeights keeps the ground there)
                npy = UxImaging.NpyUint8(coursePx, HF_SIZE, HF_SIZE);
                outdir.WriteBytes(COURSE_HF_FILE, npy); filesOut.Set(COURSE_HF_FILE, UxBin.Md5(npy));
                npy = UxImaging.NpyFloat32(groundLow, HF_SIZE, HF_SIZE); groundLow = null;
                outdir.WriteBytes(GROUND_LOW_FILE, npy); filesOut.Set(GROUND_LOW_FILE, UxBin.Md5(npy));
            }
            byte[] prev = UxImaging.PngRgb(HfPreview(hfr), HF_SIZE, HF_SIZE);
            outdir.WriteBytes("hf_preview.png", prev); filesOut.Set("hf_preview.png", UxBin.Md5(prev));
            Step("terrain: ground textures", 0.45);
            Ground ground = BuildGround(src, hfr, outdir, lg, opt, jobs, null, (what, f) => { cancel.ThrowIfCancellationRequested(); progress?.Invoke(what, f); });
            if (UxCommon.IsWorld(lv))
            {   // DESIGN 24: the Untamed ground layout for the national ground look (kept in memory, no npz)
                Step("terrain: national ground", 0.75);
                UxNatGround ng = NatGround(src, hfr, ground, keepNatGround, outdir, jobs, out JObj nrec);
                ((JObj)result.Get("national")).Set("ground", nrec);
                natGround = ng;
            }
            if (opt.occ_map != "layout") result.Set("options", new JObj().Set("occ_map", opt.occ_map));
            foreach (var kv in ground.files.items) filesOut.Set(kv.Key, kv.Value);
            // generated dirt textures for the part materials
            Step("terrain: part textures", 0.8);
            var gfiles = new JObj();
            var chl = (JObj)((JObj)ground.json.Get("tmask")).Get("channel_layers");
            string rutsPng = null;
            foreach (string c in new[] { "B", "G", "R" }) if (chl.Get(c) as string == RutsTex(src.lv)) { rutsPng = "dirt_" + c.ToLowerInvariant() + ".png"; break; }       // sorted(chl.items())
            var genNames = new List<string>(); foreach (var kv in gen) genNames.Add(kv.Key);
            genNames.Sort(string.CompareOrdinal);
            string SrcOf(string g) { string w = gen.Find(kv => kv.Key == g).Value; return w == "ruts" && rutsPng != null ? rutsPng : "base.png"; }
            var alias = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string g in genNames)
            {   // the same image -> one texture (the first name); the requests are renamed
                string first = genNames.Find(h => (string)filesOut.Get(SrcOf(h)) == (string)filesOut.Get(SrcOf(g)));
                if (first != g) alias[g] = first;
            }
            foreach (var kv in reqs.items)
            {
                var r = (JObj)kv.Value;
                foreach (string key in new[] { "textures", "generated_textures" })
                {
                    var l = (List<object>)r.Get(key);
                    for (int i = 0; i < l.Count; i++) if (alias.TryGetValue((string)l[i], out string to)) l[i] = to;
                }
            }
            foreach (string gname in genNames)
            {
                if (alias.ContainsKey(gname)) continue;
                string which = gen.Find(kv => kv.Key == gname).Value, srcpng = SrcOf(gname);
                UxImage im = ground.tiles[srcpng.Substring(0, srcpng.Length - 4)];
                byte[] tex = PcDxt1(im);
                string rel = "textures/" + gname + ".texture";
                outdir.WriteBytes(rel, tex);
                int mips = 1; while ((1 << mips) <= im.w) mips++;
                gfiles.Set(gname, new JObj().Set("file", rel).Set("md5", UxBin.Md5(tex)).Set("size", (long)tex.Length).Set("format", "DXT1")
                    .Set("width", (long)im.w).Set("height", (long)im.h).Set("mips", (long)mips)
                    .Set("source", "copy of " + srcpng + " (the " + which + " layer tiling texture)"));
                filesOut.Set(rel, UxBin.Md5(tex));
            }
            Step("terrain: mesh parts", 0.85);
            List<object> parts = BuildParts(src, hfp, outdir, reqs, lg, out JObj pstats, out HashSet<int> beyondIds);
            foreach (object po in parts)
                foreach (var kv in ((JObj)((JObj)po).Get("files")).items) filesOut.Set((string)((JObj)kv.Value).Get("file"), ((JObj)kv.Value).Get("md5"));
            var mreq = new JObj().Set("schema", "ux_terrain_material_requests/1").Set("level", lv.disc).Set("requests", reqs).Set("generated_textures", gfiles)
                .Set("note", "Materials for the excluded terrain parts (models list these names). Textures are in the template sampler order (WP0 index). UXT_* textures are generated by WP6 as PC .texture files (work/<Level>/terrain/textures/) and are not in extract/.");
            outdir.WriteJson("material_requests.json", mreq);
            filesOut.Set("material_requests.json", UxBin.Md5(outdir.ReadBytes("material_requests.json")));
            result.Set("ground", ground.json);
            result.Set("parts", parts);
            long sumClusters = 0, sumCol = 0, sumRender = 0, sumSurf = 0;
            foreach (object po in parts)
            {
                var p = (JObj)po;
                sumClusters += (long)p.Get("clusters"); sumCol += (long)p.Get("collision_tris"); sumRender += (long)p.Get("render_tris");
                sumSurf += (long)((JObj)((JObj)p.Get("files")).Get("surface")).Get("size");
            }
            var summary = new JObj().Set("cells", (long)parts.Count).Set("clusters", sumClusters).Set("collision_tris", sumCol).Set("render_tris_total", sumRender);
            foreach (var kv in pstats.items) summary.Set(kv.Key, kv.Value);
            summary.Set("surface_bytes", sumSurf).Set("entity_type", "CollisionRSData").Set("drive_on", 1L).Set("physics_type", "MXBike (0)");
            result.Set("parts_summary", summary);
            result.Set("material_requests", "material_requests.json");
            Step("terrain: checks", 0.92);
            result.Set("checks", new JObj().Set("parts", CheckParts(src, hfp, parts, outdir, jobs, beyondIds)).Set("coverage", CheckCoverage(src, hfr)).Set("outside", checkOutside)
                .Set("heights", new JObj().Set("min", (double)hmin).Set("max", (double)hmax).Set("ok", hmin >= 0 && hmax <= 2047)));
            result.Set("files", filesOut);
            outdir.WriteJson("terrain.json", result);
            lg("  wrote terrain/terrain.json");
            Step("terrain: done", 1.0);
            return result;
        }
    }
}
