// MX vs ATV Untamed converter, assembly parts: the port of the Python reference converter's ux_forest.py (DESIGN 24.9, 24.18, 24.22): a
// national's Untamed trees as the base national's stock forest (ForestSystemRSData + 'forest'; ux_build_track --forest bedford3).
//   the base forest asset (NAT_Bedford: NAT_ST_A_Eco, its 6 SpeedTree types, all stock bytes the base package holds) with its Clusters
//   rebuilt from Untamed's trees (the level's one .forest): every Untamed type maps onto a base type (TYPE_MAP: conifers -> the firs,
//   bushes -> the snakeweed), scaled so the height matches Untamed's (Untamed LOD-2 surface height / the base billboard height x Untamed's
//   per-tree scale), the rotation kept; positions in the level frame, y = our HF inside the square, the Untamed y + lift - the backdrop drop
//   outside; placement v2 rev 3 (PlaceV2): near-course conifers -> NEAR_TYPE, the trunk scale capped to Untamed's near the course, the guard
//   from the trunk collision surface (15 ft on the outside of bends below OUTSIDE_RADIUS3_FT), no trunk through a dynamic prop (after
//   --prop-move), no tree beyond the square without drawn ground under it, bases sunk to the lowest HF point of their root ring;
//   20 x 20 clusters; the BXML forest encoding with numeric attribute counts 1 (UXF_<short>_Eco); the base's ForestSystemRSData copied
//   with id FOREST_ENTITY_ID.
//   UxForest.Build(ctx, stock, baseShare, baseStem, hf, n, lift, tdf, mode, propMoves, paths, log, ground)   build(...): (record, assets, [entity])
//   UxForest.TypeGeometry / ParseCollis / ParseTree / BushWidths / UntamedTrees / CoveredXz   the pieces
// Only --forest bedford3 is ported, with the Bedford species or the stock species (--forest-species stock, UxForest.Species.cs), and
// Clearwater's CLEAR_LEVEL rule (trees left out on the painted groove / chalk pit and near any kept collision). FAR_SCENERY_PREFIXES
// deliberately omits KP_EoW and PL_EoW, as the reference does.
// Numbers: cKDTree queries are exact Euclidean distances (sqrt(dx^2 + dz^2), ties to the lowest index: a grid search here); the HF bilinear
// is ux_ailimits._hf_sampler (UxAiLimits.HfSampler); the heights of Untamed surfaces and the bush widths are float32 arithmetic, as numpy
// does it on float32 arrays; the cluster boxes are float64, written as float32.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_forest.py.
    public static partial class UxForest
    {
        public const string SCHEMA = "ux_forest/1";
        public static readonly string[] CHOICES = { "bedford", "bedford2", "bedford3", "off" };
        public const long FOREST_ENTITY_ID = 18_000_002;
        public const double CLEAR_FT = 6.0;
        public const int GRID = 20;
        /// Untamed type -> (base TreeAsset, Untamed LOD-2 surface for its height), per base.
        static readonly Dictionary<string, (string un, string bt, string surf)[]> TYPE_MAP = new Dictionary<string, (string, string, string)[]>(StringComparer.Ordinal)
        {
            { "NAT_Bedford", new[] { ("douglasFir_Skinned", "WhiteFir", "Douglas_FIR_02"), ("engelmanSpruceSkinned", "WhiteFir", "engelmanSpruce_02"),
                ("redCedarSkinned", "Nat_BE_WhiteFur_Small", "redCedar_02"), ("norwaySpruceSkinned", "WhiteFir", "norwaySpruce_02"), ("distributionBush", "BrmSnakeWeed_Big", (string)null) } },
        };
        /// Per (base, Untamed level) maps that take precedence over TYPE_MAP[base] (key "base|disc"; Sutherlin keeps TYPE_MAP's). Row order is
        /// the reference's (the record's per_type follows it).
        static readonly Dictionary<string, (string un, string bt, string surf)[]> TYPE_MAP_LEVEL = new Dictionary<string, (string, string, string)[]>(StringComparer.Ordinal)
        {
            { "NAT_Bedford|Clearwater_WORLD", new[] { ("cordGrass", "BroomSnakeWeed_RT_Med", "cordgrass_02"), ("riverBirch_Skinned", "WhiteFir", "riverbirch_02"),
                ("B_baldCypressSkinned", "WhiteFir", "b_baldcypress_02"), ("sugarMapleSkinned", "WhiteFir", "sugarmaple_02"), ("palmBentSkinned", "WhiteFir", "palmbent_02"),
                ("palmTallSkinned", "WhiteFir", "palmtall_02"), ("Mangrove_tall_skinned", "WhiteFir", "mangrove_tall_skinned"),
                ("pampasGrass_01", "BroomSnakeWeed_RT_Med", "pampasgrass_02"), ("soaptreeYucca_Skinned", "Nat_BE_B_SnakeWeed_Blue", "soaptreeyucca_02"),
                ("baldCypress_01", "WhiteFir", "baldcypress_02"), ("distributionBush", "BroomSnakeWeed_RT_Med", (string)null) } },
            { "NAT_Bedford|DelSol_World", new[] { ("saguaroA_01", "WhiteFir", "saguaroa_02"), ("saguaroB_01", "WhiteFir", "saguarob_02"), ("saguaroC_01", "WhiteFir", "saguaroc_02"),
                ("saguaroBare_01", "WhiteFir", "saguarobare_02"), ("joshuaTree_01", "WhiteFir", "joshuatree_02"), ("organPipeCactus_01", "BroomSnakeWeed_RT_Med", "organpipecactus_02"),
                ("pricklyPearCactus_Skinned", "BroomSnakeWeed_RT_Med", "pricklypearcactus_02"), ("soaptree_yucca_01", "Nat_BE_B_SnakeWeed_Blue", "soaptree_yucca_02"),
                ("soaptree_yuccaB", "Nat_BE_B_SnakeWeed_Blue", "soaptree_yuccab_02"), ("yucca_Skinned", "Nat_BE_B_SnakeWeed_Blue", "yucca_02") } },
            { "NAT_Bedford|Greenfield_WORLD", new[] { ("blackWillowSkinned", "WhiteFir", "blackwillow_02"), ("blackWillowBSkinned", "WhiteFir", "blackwillowb_02"),
                ("cottonwoodSkinned", "WhiteFir", "cottonwood_02"), ("cottonwoodBSkinned", "WhiteFir", "cottonwoodb_02"), ("hackberrySkinned", "WhiteFir", "hackberry_02"),
                ("smallerHackberrySkinned", "WhiteFir", "smallerhackberry_02"), ("distributionBush", "BrmSnakeWeed_Big", (string)null) } },
            { "NAT_Bedford|Lakewood_WORLD", new[] { ("lakewoodCedarSkinned", "WhiteFir", "lakewoodcedar_02"), ("dead_RedCedarSkinned", "WhiteFir", "dead_redcedar_02"),
                ("smaller_RedCedarSkinned", "WhiteFir", "smaller_redcedar_02"), ("thinnerRedCedarSkinned", "WhiteFir", "thinnerredcedar_02"),
                ("smallRedCedar_Skinned", "WhiteFir", "small_redcedar_03") } },
            { "NAT_Bedford|Kittery_Point_WORLD", new[] { ("redMapleSkinned", "WhiteFir", "redmaple_02"), ("oakSkinned", "WhiteFir", "oak_02"), ("tallOakSkinned", "WhiteFir", "talloak_02"),
                ("beechSkinnedJoe", "WhiteFir", "beech_02"), ("douglasFir_Skinned", "WhiteFir", "Douglas_FIR_02"), ("distributionBush", "BrmSnakeWeed_Big", (string)null) } },
            { "NAT_Bedford|Crawley_Creek_WORLD", new[] { ("liveOakSkinned", "WhiteFir", "liveoak_02"), ("elmSkinned", "WhiteFir", "elm_02"), ("hickorySkinned", "WhiteFir", "hickory_02"),
                ("distributionBush", "BrmSnakeWeed_Big", (string)null) } },
            { "NAT_Bedford|CoyoteRidge_WORLD", new[] { ("paloverdeSkinned", "WhiteFir", "paloverdeskinned"), ("paloverdeLarge_Skinned", "WhiteFir", "paloverdelarge_skinned"),
                ("deadDesertTree_Skinned", "WhiteFir", "deaddeserttree_02"), ("ocotillo_Skinned", "BroomSnakeWeed_RT_Med", "ocotillo_02"),
                ("soaptreeYucca_Skinned", "Nat_BE_B_SnakeWeed_Blue", "soaptreeyucca_02"), ("CR_pricklyPearCactus_Skinned", "BroomSnakeWeed_RT_Med", "cr_pricklypearcactus_02"),
                ("distributionBush", "BroomSnakeWeed_RT_Med", (string)null) } },
            { "NAT_Bedford|PineLakes_WORLD", new[] { ("lodgepolePineSkinned", "WhiteFir", "lodgepolepine_02"), ("lodgepolePineLargeSkinned", "WhiteFir", "lodgepolepinelarge_02"),
                ("subalpineFir_Skinned", "WhiteFir", "subalpinefir_02"), ("PL_small_redCedar_Skinned", "Nat_BE_WhiteFur_Small", "pl_small_redcedar_03"),
                ("youngPineSkinned", "Nat_BE_WhiteFur_Small", "youngpineskinned"), ("mountainBush_01", "BrmSnakeWeed_Big", "mountainbush_01") } },
            { "NAT_Bedford|Split_Oak_WORLD", new[] { ("whiteBirch_Skinned", "WhiteFir", "whitebirch_02"), ("oakSkinned", "WhiteFir", "oak_02"), ("blackMapleSkinned", "WhiteFir", "blackmaple_02"),
                ("appleTreeSkinned", "WhiteFir", "appletree_02"), ("splitOak_01", "WhiteFir", "splitoak_01"), ("fern_01", "BroomSnakeWeed_RT_Med", "fern_01"),
                ("distributionBush", "BrmSnakeWeed_Big", (string)null) } },
        };
        /// The Untamed types placed as bushes, per level: {type: (base type, Untamed width ft when the type has no leaf cloud, or NaN)}.
        static readonly Dictionary<string, (string un, string bt, double w)[]> BUSH_LEVEL = new Dictionary<string, (string, string, double)[]>(StringComparer.Ordinal)
        {
            { "Clearwater_WORLD", new[] { ("cordGrass", "BroomSnakeWeed_RT_Med", 12.0), ("pampasGrass_01", "BroomSnakeWeed_RT_Med", 8.3), ("soaptreeYucca_Skinned", "Nat_BE_B_SnakeWeed_Blue", 15.6),
                ("distributionBush", "BroomSnakeWeed_RT_Med", double.NaN) } },
            { "DelSol_World", new[] { ("organPipeCactus_01", "BroomSnakeWeed_RT_Med", 10.2), ("pricklyPearCactus_Skinned", "BroomSnakeWeed_RT_Med", 7.6), ("soaptree_yucca_01", "Nat_BE_B_SnakeWeed_Blue", 10.7),
                ("soaptree_yuccaB", "Nat_BE_B_SnakeWeed_Blue", 6.9), ("yucca_Skinned", "Nat_BE_B_SnakeWeed_Blue", 6.9) } },
            { "CoyoteRidge_WORLD", new[] { ("ocotillo_Skinned", "BroomSnakeWeed_RT_Med", 10.1), ("soaptreeYucca_Skinned", "Nat_BE_B_SnakeWeed_Blue", 15.6), ("CR_pricklyPearCactus_Skinned", "BroomSnakeWeed_RT_Med", 7.6),
                ("distributionBush", "BroomSnakeWeed_RT_Med", double.NaN) } },
            { "PineLakes_WORLD", new[] { ("mountainBush_01", "BrmSnakeWeed_Big", 9.0) } },
            { "Split_Oak_WORLD", new[] { ("fern_01", "BroomSnakeWeed_RT_Med", 8.9), ("distributionBush", "BrmSnakeWeed_Big", double.NaN) } },
        };
        /// CLEAR_LEVEL: Clearwater's trees / bushes left out inside the square on these Untamed ground materials (the painted groove, the dry
        /// chalk pit), within the pit box where our lifted HF is below `below`, or when their footprint (bush radius / trunk radius + prop_ft)
        /// reaches any kept collision triangle point (vertices and centroid). Levels not listed: unchanged.
        sealed class ClearRule { public string[] materials; public double propFt; public double[] box; public double below; }
        static readonly Dictionary<string, ClearRule> CLEAR_LEVEL = new Dictionary<string, ClearRule>(StringComparer.Ordinal)
        {
            { "Clearwater_WORLD", new ClearRule { materials = new[] { "CW_National", "CW_ChalkPit" }, propFt = 2.0, box = new[] { -30.0, 380.0, -330.0, 380.0 }, below = 60.0 } },
        };
        static readonly Dictionary<string, (string un, double r)[]> UNTAMED_TRUNK_R_LEVEL = new Dictionary<string, (string, double)[]>(StringComparer.Ordinal)
        {
            { "Clearwater_WORLD", new[] { ("riverBirch_Skinned", 1.097), ("B_baldCypressSkinned", 1.721), ("sugarMapleSkinned", 1.812), ("palmBentSkinned", 1.332), ("palmTallSkinned", 1.371),
                ("Mangrove_tall_skinned", 1.312), ("baldCypress_01", 3.095) } },
            { "DelSol_World", new[] { ("saguaroA_01", 1.51), ("saguaroB_01", 1.59), ("saguaroC_01", 1.65), ("saguaroBare_01", 1.81), ("joshuaTree_01", 0.95) } },
            { "CoyoteRidge_WORLD", new[] { ("paloverdeSkinned", 1.2), ("paloverdeLarge_Skinned", 0.67), ("deadDesertTree_Skinned", 0.96) } },
            { "PineLakes_WORLD", new[] { ("lodgepolePineSkinned", 0.93), ("lodgepolePineLargeSkinned", 0.97), ("subalpineFir_Skinned", 1.78) } },
            { "Split_Oak_WORLD", new[] { ("whiteBirch_Skinned", 1.1), ("oakSkinned", 2.73), ("blackMapleSkinned", 1.67), ("appleTreeSkinned", 0.84), ("splitOak_01", 7.38) } },
        };
        public static readonly string[] FAR_SCENERY_PREFIXES = { "SV_EoW", "CW_EOW", "CR_EoW", "DS_EoW", "GF_EoW", "LW_EoW", "CRAW_EoW", "SO_EoW" };
        static readonly (string k, double v)[] TRUNK_R = { ("WhiteFir", 3.2573), ("Nat_BE_WhiteFur_Small", 2.8032) };
        static readonly (string k, double v)[] LOW_FOLIAGE_R = { ("WhiteFir", 23.84), ("Nat_BE_WhiteFur_Small", 0.0) };
        static readonly (string k, double v)[] UNTAMED_TRUNK_R = { ("douglasFir_Skinned", 2.281), ("engelmanSpruceSkinned", 2.5), ("norwaySpruceSkinned", 3.36), ("redCedarSkinned", 2.062) };
        public const string NEAR_TYPE = "Nat_BE_WhiteFur_Small", BUSH_TYPE = "BroomSnakeWeed_RT_Med";
        public const double NEAR_FT = 60.0, SURF_CLEAR_FT = 7.0, OUTSIDE_FAST_SURF_FT = 15.0, OUTSIDE_RADIUS_FT = 200.0, SINK_FT = 0.2, RING_R = 2.2,
            BEND_ARC_FT = 40.0, OUTSIDE_RADIUS3_FT = 300.0, PROP_CLEAR_FT = 0.5, LOW_FOLIAGE_H = 10.0;
        /// The all-mesh rows whose trees buried under the ground grid are seated or dropped (issue #67 finding 6): a tree whose base lies more
        /// than BURIED_FT under the grid inside the square is seated on it when its top reaches over the grid (its crown showed out of the
        /// ground), else left out (wholly under the ground: never seen). Clearwater has three: a sugar maple 36.8 ft under at (-2547, -416)
        /// whose crown stood 32 ft out of the ground, a pampas grass 215 ft and a mangrove 515 ft under; none floats (the sink of PlaceV2 puts
        /// a tree over the grid on it). On these rows a tree whose base stands more than BURIED_FT over the grid keeps Untamed's height (the
        /// sink of PlaceV2 leaves it): on an all-mesh world the grid can lie on a lower layer than the ground drawn under the tree (issue #64
        /// finding 8: Lakewood's one such tree, a small red cedar at (3177, -2490), stands on the hill over the LakeWoodTunnelEnd tunnel 78 ft
        /// over the grid, which lies on the tunnel's floor; the sink put it inside the tunnel; Lakewood has no tree buried deeper than 3.8 ft;
        /// Clearwater none over the grid by more than 2 ft). Every other row keeps Untamed's heights, byte for byte (Greenfield, Kittery, Pine
        /// Lakes and Sutherlin have buried trees too, not looked at; Del Sol, Crawley and Copper Valley none deeper than 3 ft).
        public static readonly string[] BuriedTreeWorlds = UxCommon.WithFrRutVariantsOf(new[] { "clearwater-fr", "lakewood-fr" });
        public const double BURIED_FT = 5.0;
        /// The all-mesh rows whose trees over a hole of the ground grid keep Untamed's height (issue #66): the grid of a free ride world (8,192 ft)
        /// is wider than its terrain (Pine Lakes 5,760 ft), and between them it holds no ground, only the fill under the lowest ground; the far
        /// land Untamed stands its outer trees on is not in the grid. PlaceV2's sink put every tree there on the fill: Pine Lakes' 147 trees past
        /// the south and east edges (9 - 567 ft out) were written at y 1,008.8, 143 of them 5 - 472 ft under Untamed's height, 57 with their
        /// whole height under it. Every other row keeps the sink as it is, byte for byte (not looked at there).
        public static readonly string[] GridHoleTreeWorlds = UxCommon.WithFrRutVariantsOf(new[] { "pinelakes-fr" });

        static JObj Tab((string k, double v)[] t) { var o = new JObj(); foreach (var (k, v) in t) o.Set(k, v); return o; }
        static uint U32(byte[] b) => UxBin.U32LE(b, 0);
        static float F(UxElem e, string name) { var a = e?.AttrObj(name); return a != null ? UxBin.F32LE(a.raw, 0) : float.NaN; }
        static byte[] I32(long v) { var b = new byte[4]; UxBin.PutU32(b, 0, (uint)v); return b; }
        static byte[] F3(double a, double b, double c) { var o = new byte[12]; UxBin.PutF32(o, 0, (float)a); UxBin.PutF32(o, 4, (float)b); UxBin.PutF32(o, 8, (float)c); return o; }
        static double Hyp(double x, double z) => UxRaceNum.NpHypot(x, z);

        // ------------------------------------------------------------------------------------------------ 2-D nearest neighbours
        /// cKDTree over 2-D points: Nearest (the exact Euclidean distance sqrt(dx^2 + dz^2) and its index; ties to the lowest index) and Ball
        /// (the indices within r, ascending). A static k-d tree (median splits on the wider axis, leaves of up to 16 points).
        sealed class Near2
        {
            readonly double[] p; readonly int n; readonly int[] idx;
            // node k: [lo, hi) of idx; leaf when the axis is -1; children 2k + 1, 2k + 2 (an implicit tree over a list)
            readonly List<(int lo, int hi, int axis, double split, int left, int right)> nodes = new List<(int, int, int, double, int, int)>();
            public Near2(double[] xz)
            {
                p = xz; n = xz.Length / 2; idx = new int[n];
                for (int i = 0; i < n; i++) idx[i] = i;
                if (n > 0) Build(0, n);
            }
            int Build(int lo, int hi)
            {
                int me = nodes.Count; nodes.Add((lo, hi, -1, 0, -1, -1));
                if (hi - lo <= 16) return me;
                double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, z0 = double.PositiveInfinity, z1 = double.NegativeInfinity;
                for (int k = lo; k < hi; k++) { int i = idx[k]; x0 = Math.Min(x0, p[2 * i]); x1 = Math.Max(x1, p[2 * i]); z0 = Math.Min(z0, p[2 * i + 1]); z1 = Math.Max(z1, p[2 * i + 1]); }
                int ax = x1 - x0 >= z1 - z0 ? 0 : 1;
                if ((ax == 0 ? x1 - x0 : z1 - z0) <= 0) return me;
                Array.Sort(idx, lo, hi - lo, Comparer<int>.Create((a, b) => { int c = p[2 * a + ax].CompareTo(p[2 * b + ax]); return c != 0 ? c : a.CompareTo(b); }));
                int mid = (lo + hi) / 2; double split = p[2 * idx[mid] + ax];
                int l = Build(lo, mid), r = Build(mid, hi);
                nodes[me] = (lo, hi, ax, split, l, r);
                return me;
            }
            public int Count => n;
            public (double d, int i) Nearest(double x, double z)
            {
                double best = double.PositiveInfinity; int bi = -1;
                if (n > 0) Search(0, x, z, ref best, ref bi);
                return (best, bi);
            }
            void Search(int k, double x, double z, ref double best, ref int bi)
            {
                var nd = nodes[k];
                if (nd.axis < 0)
                {
                    for (int q = nd.lo; q < nd.hi; q++)
                    {
                        int i = idx[q]; double dx = x - p[2 * i], dz = z - p[2 * i + 1];
                        double d = Math.Sqrt(dx * dx + dz * dz);
                        if (d < best || d == best && i < bi) { best = d; bi = i; }
                    }
                    return;
                }
                double v = nd.axis == 0 ? x : z, diff = v - nd.split;
                // left: values <= split (sorted), right: values >= split
                int first = diff < 0 ? nd.left : nd.right, second = diff < 0 ? nd.right : nd.left;
                Search(first, x, z, ref best, ref bi);
                if (Math.Abs(diff) <= best) Search(second, x, z, ref best, ref bi);
            }
            public List<int> Ball(double x, double z, double rad)
            {
                var o = new List<int>();
                if (n > 0) BallSearch(0, x, z, rad, o);
                o.Sort();
                return o;
            }
            void BallSearch(int k, double x, double z, double rad, List<int> o)
            {
                var nd = nodes[k];
                if (nd.axis < 0)
                {
                    for (int q = nd.lo; q < nd.hi; q++) { int i = idx[q]; double dx = x - p[2 * i], dz = z - p[2 * i + 1]; if (Math.Sqrt(dx * dx + dz * dz) <= rad) o.Add(i); }
                    return;
                }
                double diff = (nd.axis == 0 ? x : z) - nd.split;
                if (diff <= rad) BallSearch(nd.left, x, z, rad, o);
                if (-diff <= rad) BallSearch(nd.right, x, z, rad, o);
            }
        }

        /// The order in which scipy's cKDTree.query_ball_point (one point, unsorted) returns its hits: the order of the points in the tree's
        /// index array (the traversal visits the leaves less-then-greater, a leaf's points and a fully covered subtree's points in array
        /// order). The array is scipy's build (scipy 1.18 build.cxx: leafsize 16, balanced_tree = median splits by std::nth_element on the
        /// dimension of largest spread, compact_nodes = the bounds recomputed per node, partition_pivot by std::partition), with libstdc++, the
        /// standard library of the GCC (mingw-w64) build of the reference's scipy wheel (std::partition swapping the out-of-place pair from both
        /// ends). Rank[i] = the position of point i.
        internal sealed class KdOrder
        {
            readonly double[] p; public readonly int[] idx, rank;
            public KdOrder(double[] xz)
            {
                p = xz; int n = xz.Length / 2; idx = new int[n];
                for (int i = 0; i < n; i++) idx[i] = i;
                if (n > 0) Build(0, n);
                rank = new int[n]; for (int k = 0; k < n; k++) rank[idx[k]] = k;
            }
            double V(int i, int d) => p[2 * i + d];
            void Build(int start, int end)
            {
                if (end - start <= 16) return;
                double[] mx = { V(idx[start], 0), V(idx[start], 1) }, mn = { mx[0], mx[1] };
                for (int j = start + 1; j < end; j++) for (int c = 0; c < 2; c++) { double t = V(idx[j], c); mx[c] = mx[c] > t ? mx[c] : t; mn[c] = mn[c] < t ? mn[c] : t; }
                int d = 0; double size = 0;
                for (int c = 0; c < 2; c++) if (mx[c] - mn[c] > size) { d = c; size = mx[c] - mn[c]; }
                if (mx[d] == mn[d]) return;
                int n = end - start, mid = start + n / 2;
                NthElement(start, mid, end, d);
                double split = V(idx[mid], d);
                int q = Partition(start, mid, d, split);
                if (q == start)
                {
                    int mi = idx[start]; for (int j = start + 1; j < end; j++) if (V(idx[j], d) < V(mi, d)) mi = idx[j];
                    split = BitConverter.Int64BitsToDouble(NextUp(V(mi, d)));
                    q = Partition(start, end, d, split);
                }
                else if (q == end)
                {
                    int ma = idx[start]; for (int j = start + 1; j < end; j++) if (V(ma, d) < V(idx[j], d)) ma = idx[j];
                    split = V(ma, d);
                    q = Partition(start, end, d, split);
                }
                if (q == start || q == end) return;          // (compact nodes: not reached)
                Build(start, q); Build(q, end);
            }
            static long NextUp(double v)
            {
                long b = BitConverter.DoubleToInt64Bits(v);
                if (v == 0) return 1;
                return v > 0 ? b + 1 : b - 1;
            }
            void Swap(int a, int b) { int t = idx[a]; idx[a] = idx[b]; idx[b] = t; }
            bool Lt(int a, int b, int d) => V(a, d) < V(b, d);
            /// std::partition(first, last, value < pivot) (MSVC, bidirectional): returns the absolute position of the first false element.
            int Partition(int first, int last, int d, double pivot)
            {
                for (; ; )
                {
                    for (; ; ) { if (first == last) return first; if (!(V(idx[first], d) < pivot)) break; ++first; }
                    do { --last; if (first == last) return first; } while (!(V(idx[last], d) < pivot));
                    Swap(first, last); ++first;
                }
            }
            /// std::nth_element (libstdc++ __introselect: depth limit 2 floor(log2 n); median of (first + 1, mid, last - 1) moved to first, the
            /// unguarded partition; __heap_select at the depth limit; insertion sort below 4 elements).
            void NthElement(int first, int nth, int last, int d)
            {
                if (first == last || nth == last) return;
                int depth = 2 * Lg(last - first);
                while (last - first > 3)
                {
                    if (depth == 0) { HeapSelect(first, nth + 1, last, d); Swap(first, nth); return; }
                    --depth;
                    int cut = PartitionPivot(first, last, d);
                    if (cut <= nth) first = cut; else last = cut;
                }
                InsertionSort(first, last, d);
            }
            static int Lg(int n) { int k = 0; while ((n >>= 1) != 0) k++; return k; }
            int PartitionPivot(int first, int last, int d)
            {
                int mid = first + (last - first) / 2;
                MoveMedianToFirst(first, first + 1, mid, last - 1, d);
                return UnguardedPartition(first + 1, last, first, d);
            }
            void MoveMedianToFirst(int r, int a, int b, int c, int d)
            {
                if (Lt(idx[a], idx[b], d))
                {
                    if (Lt(idx[b], idx[c], d)) Swap(r, b);
                    else if (Lt(idx[a], idx[c], d)) Swap(r, c);
                    else Swap(r, a);
                }
                else if (Lt(idx[a], idx[c], d)) Swap(r, a);
                else if (Lt(idx[b], idx[c], d)) Swap(r, c);
                else Swap(r, b);
            }
            int UnguardedPartition(int first, int last, int pivot, int d)
            {
                while (true)
                {
                    while (Lt(idx[first], idx[pivot], d)) ++first;
                    --last;
                    while (Lt(idx[pivot], idx[last], d)) --last;
                    if (!(first < last)) return first;
                    Swap(first, last);
                    ++first;
                }
            }
            void InsertionSort(int first, int last, int d)
            {
                if (first == last) return;
                for (int i = first + 1; i != last; ++i)
                {
                    int val = idx[i];
                    if (Lt(val, idx[first], d)) { for (int k = i; k > first; k--) idx[k] = idx[k - 1]; idx[first] = val; }
                    else { int l = i, nx = i - 1; while (Lt(val, idx[nx], d)) { idx[l] = idx[nx]; l = nx; --nx; } idx[l] = val; }
                }
            }
            void HeapSelect(int first, int middle, int last, int d)
            {
                MakeHeap(first, middle, d);
                for (int i = middle; i < last; ++i) if (Lt(idx[i], idx[first], d)) PopHeap(first, middle, i, d);
            }
            void MakeHeap(int first, int last, int d)
            {
                int len = last - first; if (len < 2) return;
                int parent = (len - 2) / 2;
                while (true) { int v = idx[first + parent]; AdjustHeap(first, parent, len, v, d); if (parent == 0) return; parent--; }
            }
            void AdjustHeap(int first, int hole, int len, int value, int d)
            {
                int top = hole, second = hole;
                while (second < (len - 1) / 2)
                {
                    second = 2 * (second + 1);
                    if (Lt(idx[first + second], idx[first + second - 1], d)) second--;
                    idx[first + hole] = idx[first + second]; hole = second;
                }
                if ((len & 1) == 0 && second == (len - 2) / 2) { second = 2 * (second + 1); idx[first + hole] = idx[first + second - 1]; hole = second - 1; }
                int parent = (hole - 1) / 2;
                while (hole > top && Lt(idx[first + parent], value, d)) { idx[first + hole] = idx[first + parent]; hole = parent; parent = (hole - 1) / 2; }
                idx[first + hole] = value;
            }
            void PopHeap(int first, int last, int result, int d)
            {
                int v = idx[result]; idx[result] = idx[first];
                AdjustHeap(first, 0, last - first, v, d);
            }
        }

        // ------------------------------------------------------------------------------------------------ package geometry (DESIGN 24.22)
        public sealed class Shape { public uint type; public double[] M; public double[] par; }
        /// parse_collis(d): a kind-15 composite collis -> [(type, M 4 x 4, par)] (8 cylinder: radius, length; 7 sphere; 5 box).
        public static List<Shape> ParseCollis(byte[] d)
        {
            var o = new List<Shape>();
            uint kind = UxBin.U32LE(d, 12), count = UxBin.U32LE(d, 20);
            if (kind != 15) return o;
            int p = 0x1c + (int)UxBin.U32LE(d, 0x18);
            for (uint s = 0; s < count; s++)
            {
                uint ty = UxBin.U32LE(d, p);
                var M = new double[16]; for (int i = 0; i < 16; i++) M[i] = UxBin.F32LE(d, p + 4 + 4 * i);
                int np_; double[] par;
                if (ty == 7) { par = new double[] { UxBin.F32LE(d, p + 72) }; np_ = 76; }
                else if (ty == 8) { par = new double[] { UxBin.F32LE(d, p + 72), UxBin.F32LE(d, p + 76) }; np_ = 80; }
                else if (ty == 5) { par = new double[] { UxBin.F32LE(d, p + 72), UxBin.F32LE(d, p + 76), UxBin.F32LE(d, p + 80), UxBin.U32LE(d, p + 84) }; np_ = 88; }
                else { o.Add(new Shape { type = ty, M = M }); break; }
                o.Add(new Shape { type = ty, M = M, par = par });
                p += np_;
            }
            return o;
        }
        public sealed class TreeBlock { public int k, n; public double[] pos; public int posC; public double[] corner; public int cornerC; }
        /// parse_tree(b): an EERT SpeedTree asset -> blocks[4] (0 branches, 1 fronds, 2 leaf cards, 3 3-D leaves): positions and the corner.
        public static TreeBlock[] ParseTree(byte[] b)
        {
            if (b.Length < 4 || b[0] != (byte)'E' || b[1] != (byte)'E' || b[2] != (byte)'R' || b[3] != (byte)'T') throw new UxException("not a tree asset");
            int xmlsize = UxBin.I32LE(b, 8);
            int p = 0x2ec + xmlsize;
            var o = new TreeBlock[4];
            for (int k = 0; k < 4; k++)
            {
                int h = 0xc + k * 0xb8;
                int ib = UxBin.I32LE(b, h), vb = UxBin.I32LE(b, h + 4);
                int stride = UxBin.U16LE(b, h + 0xc), nl = UxBin.U16LE(b, h + 0xe);
                if (nl == 0 || vb == 0) continue;
                int vbat = p; p += vb;
                if (k == 1 || k == 3 || k == 0 && ib != 0) p += ib;
                int n = vb / stride;
                var elems = new List<(int off, int ty, int usage, int uidx)>();
                for (int e = 0; e < 16; e++)
                {
                    int d = h + 0x38 + e * 8;
                    int st = UxBin.U16LE(b, d), off = UxBin.U16LE(b, d + 2);
                    if (st == 0xff) break;
                    elems.Add((off, b[d + 4], b[d + 6], b[d + 7]));
                }
                double[] Get(int usage, int uidx, out int comps)
                {
                    comps = 0;
                    foreach (var (off, ty, us, ui) in elems)
                    {
                        if (us != usage || ui != uidx) continue;
                        bool half = ty == 15 || ty == 16; int c = ty == 15 ? 2 : ty == 16 ? 4 : ty + 1;
                        var r = new double[n * c];
                        for (int i = 0; i < n; i++)
                            for (int j = 0; j < c; j++)
                            {
                                int q = vbat + i * stride + off + (half ? 2 : 4) * j;
                                r[i * c + j] = half ? UxNp.HalfToFloat(UxBin.U16LE(b, q)) : UxBin.F32LE(b, q);
                            }
                        comps = c; return r;
                    }
                    return null;
                }
                var tb = new TreeBlock { k = k, n = n };
                tb.pos = Get(0, 0, out tb.posC); tb.corner = Get(5, 4, out tb.cornerC);
                o[k] = tb;
            }
            return o;
        }
        public sealed class Geometry { public double? trunk_r, trunk_off, low_foliage_r, root_r, root_y; }
        /// type_geometry(read, ttype): from the package for one forest Type: the trunk cylinder radius and its axis offset (CollisionFAsset),
        /// the low-foliage radius (fronds / 3-D leaves below LOW_FOLIAGE_H, leaf cards by their corner height), the root flare radius and the
        /// lowest root height (branch vertices within 0.5 ft of the lowest). Missing pieces are null.
        public static Geometry TypeGeometry(Func<string, string, byte[]> read, UxElem ttype)
        {
            var o = new Geometry();
            string cf = ttype.AttrStr("CollisionFAsset");
            if (!string.IsNullOrEmpty(cf))
            {
                try
                {
                    var cyl = ParseCollis(read(cf, "collis")).FindAll(s => s.type == 8 && s.par != null);
                    if (cyl.Count > 0)
                    {
                        double r = double.NegativeInfinity, off = double.NegativeInfinity;
                        foreach (var c in cyl) { r = Math.Max(r, c.par[0]); off = Math.Max(off, Hyp(c.M[12], c.M[14])); }
                        o.trunk_r = r; o.trunk_off = off;
                    }
                }
                catch (Exception) { }
            }
            TreeBlock[] bl;
            try { bl = ParseTree(read(ttype.AttrStr("TreeAsset"), "tree")); }
            catch (Exception) { return o; }
            double low = 0.0;
            foreach (int k in new[] { 1, 3 })
            {
                var t = bl[k]; if (t == null || t.pos == null) continue;
                double m = double.NegativeInfinity; bool any = false;
                for (int i = 0; i < t.n; i++) if (t.pos[i * t.posC + 1] < LOW_FOLIAGE_H) { any = true; m = Math.Max(m, Hyp(t.pos[i * t.posC], t.pos[i * t.posC + 2])); }
                if (any) low = Math.Max(low, m);
            }
            if (bl[2] != null && bl[2].pos != null)
            {
                var t = bl[2]; double m = double.NegativeInfinity; bool any = false;
                for (int i = 0; i < t.n; i++)
                {
                    double cy = t.corner != null ? t.corner[i * t.cornerC + 1] : 0.0;
                    if (t.pos[i * t.posC + 1] + cy < LOW_FOLIAGE_H) { any = true; m = Math.Max(m, Hyp(t.pos[i * t.posC], t.pos[i * t.posC + 2])); }
                }
                if (any) low = Math.Max(low, m);
            }
            o.low_foliage_r = low;
            if (bl[0] != null && bl[0].pos != null)
            {
                var t = bl[0]; double mn = double.PositiveInfinity;
                for (int i = 0; i < t.n; i++) { double v = t.pos[i * t.posC + 1]; mn = mn < v || double.IsNaN(mn) ? mn : v; }      // np.minimum's scalar loop (a tie takes the later value: -0.0 / 0.0)
                double r = double.NegativeInfinity;
                for (int i = 0; i < t.n; i++) if (t.pos[i * t.posC + 1] <= mn + 0.5) r = Math.Max(r, Hyp(t.pos[i * t.posC], t.pos[i * t.posC + 2]));
                o.root_y = mn; o.root_r = r;
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------------ Untamed trees
        public sealed class UTree { public string type; public double x, y, z, rot, s0, s1; public int ty; }
        /// The level's one Untamed .forest asset (its extract file name and bytes).
        static (string file, byte[] data) ForestSource(UxContext ctx)
        {
            var fs = new List<UxDiscAsset>();
            foreach (var a in ctx.disc.assets) if (a.type == "forest" && a.file != null) fs.Add(a);
            if (fs.Count != 1) throw new UxException(fs.Count + " Untamed forest assets in " + ctx.disc.name);
            return (fs[0].file, ctx.disc.ReadExtractFile(fs[0].file, ctx.cancel));
        }
        /// untamed_trees(lv): [(Untamed type name, x, y, z, rot, s0, s1, type index)] in the Untamed frame.
        public static List<UTree> UntamedTrees(byte[] forest, out List<string> types)
        {
            var root = new UxBxml(forest).ToTree();
            types = new List<string>(); foreach (var t in root.Find("TreeTypes").FindAll("Type")) types.Add(t.AttrStr("SkinnedTreeAsset"));
            var o = new List<UTree>();
            foreach (var c in root.Find("Clusters").FindAll("Cluster"))
            {
                var tos = c.FindAll("TreesOfType");
                for (int k = 0; k < tos.Count; k++)
                {
                    var to = tos[k];
                    int n = (int)U32(to.AttrObj("numTrees").raw);
                    if (n == 0) continue;
                    int ty = to.AttrObj("type") != null ? (int)U32(to.AttrObj("type").raw) : k;
                    byte[] P = to.Find("Positions").Bytes, R = to.Find("Rotations").Bytes, S = to.Find("Scales").Bytes;
                    for (int i = 0; i < n; i++)
                        o.Add(new UTree { type = types[ty], x = UxBin.F32LE(P, 12 * i), y = UxBin.F32LE(P, 12 * i + 4), z = UxBin.F32LE(P, 12 * i + 8), rot = UxBin.F32LE(R, 4 * i),
                            s0 = UxBin.F32LE(S, 8 * i), s1 = UxBin.F32LE(S, 8 * i + 4), ty = ty });
                }
            }
            return o;
        }
        /// surface_height(lv, name): the Untamed surface's max y - min(0, min y), in float32 (numpy on the float32 positions).
        static double? SurfaceHeight(UxContext ctx, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            float mx = float.NegativeInfinity, mn = float.PositiveInfinity;
            foreach (var g in UxMesh.ReadSurface(ctx.disc.ReadExtract(name, "surface", ctx.cancel)))
            {
                if (g.pos == null || g.pos.Length == 0) continue;
                for (int i = 1; i < g.pos.Length; i += 3) { mx = Math.Max(mx, g.pos[i]); mn = Math.Min(mn, g.pos[i]); }
            }
            return mn < 0f ? (double)(float)(mx - mn) : (double)mx;
        }
        /// bush_widths(src): {Untamed type index: footprint width ft} of the types with leaf cards: the LOD-0 leaf positions' x / z extent
        /// + the mean card size (float32: np.ptp, abs(S).max(1).mean()).
        public static Dictionary<int, double> BushWidths(byte[] forest)
        {
            var root = new UxBxml(forest).ToTree();
            var o = new Dictionary<int, double>();
            var types = root.Find("TreeTypes").FindAll("Type");
            for (int i = 0; i < types.Count; i++)
            {
                var lods = types[i].FindAll("LOD");
                var ld = lods.Count > 0 ? lods[0].Find("LeafDistribution") : null;
                if (ld == null) continue;
                var pe = ld.Find("Positions"); int n = (int)pe.vcount;
                byte[] P = pe.Bytes, S = ld.Find("Scales").Bytes;
                float x0 = float.PositiveInfinity, x1 = float.NegativeInfinity, z0 = float.PositiveInfinity, z1 = float.NegativeInfinity;
                var am = new float[n];
                for (int j = 0; j < n; j++)
                {
                    float x = UxBin.F32LE(P, 12 * j), z = UxBin.F32LE(P, 12 * j + 8);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); z0 = Math.Min(z0, z); z1 = Math.Max(z1, z);
                    am[j] = Math.Max(Math.Abs(UxBin.F32LE(S, 8 * j)), Math.Abs(UxBin.F32LE(S, 8 * j + 4)));
                }
                float ptp = Math.Max((float)(x1 - x0), (float)(z1 - z0));
                float mean = (float)(UxNp.Sum(am, 0, n) / (float)n);
                o[i] = (double)(float)(ptp + mean);
            }
            return o;
        }
        /// covered_2d(P, tris2): per point (x / z) whether it lies inside any triangle of tris2 (x / z, 6 values per triangle).
        public static bool[] CoveredXz(double[] P, double[] tris2)
        {
            int np_ = P.Length / 2, nt = tris2.Length / 6;
            var cov = new bool[np_];
            if (nt == 0 || np_ == 0) return cov;
            const double cell = 32.0;
            var bk = new Dictionary<(long, long), List<int>>();
            for (int i = 0; i < np_; i++)
            {
                var k = ((long)Math.Floor(P[2 * i] / cell), (long)Math.Floor(P[2 * i + 1] / cell));
                if (!bk.TryGetValue(k, out var l)) bk[k] = l = new List<int>();
                l.Add(i);
            }
            var ids = new List<int>();
            for (int t = 0; t < nt; t++)
            {
                int q = 6 * t;
                double ax = tris2[q], az = tris2[q + 1], bx = tris2[q + 2], bz = tris2[q + 3], cx = tris2[q + 4], cz = tris2[q + 5];
                long lx = (long)Math.Floor(Math.Min(Math.Min(ax, bx), cx) / cell), hx = (long)Math.Floor(Math.Max(Math.Max(ax, bx), cx) / cell);
                long lz = (long)Math.Floor(Math.Min(Math.Min(az, bz), cz) / cell), hz = (long)Math.Floor(Math.Max(Math.Max(az, bz), cz) / cell);
                ids.Clear();
                for (long a = lx; a <= hx; a++) for (long b = lz; b <= hz; b++) if (bk.TryGetValue((a, b), out var l)) foreach (int i in l) if (!cov[i]) ids.Add(i);
                if (ids.Count == 0) continue;
                double v0x = cx - ax, v0z = cz - az, v1x = bx - ax, v1z = bz - az;
                double d00 = UxNp.Fma(v0z, v0z, v0x * v0x), d01 = UxNp.Fma(v0z, v1z, v0x * v1x), d11 = UxNp.Fma(v1z, v1z, v1x * v1x);
                double den = d00 * d11 - d01 * d01;
                if (Math.Abs(den) < 1e-12) continue;
                foreach (int i in ids)
                {
                    double v2x = P[2 * i] - ax, v2z = P[2 * i + 1] - az;
                    double d20 = UxNp.Fma(v2z, v0z, v2x * v0x), d21 = UxNp.Fma(v2z, v1z, v2x * v1x);
                    double u = (d11 * d20 - d01 * d21) / den, v = (d00 * d21 - d01 * d20) / den;
                    if (u >= -1e-6 && v >= -1e-6 && u + v <= 1 + 1e-6) cov[i] = true;
                }
            }
            return cov;
        }
        /// world_ground_tris2(lv): x / z triangles of the drawn ground beyond the square: the Untamed terrain render triangles (shifted) and
        /// the kept far-scenery models (FAR_SCENERY_PREFIXES).
        static double[] WorldGroundTris2(UxContext ctx, JObj L)
        {
            var t = UxJson.Obj(L.Get("terrain")); var cl = UxJson.Obj(L.Get("closure"));
            var rec = UxJson.Obj(UxJson.Obj(cl.Get("terrain")).Get(UxJson.Str(t.Get("terrain"))));
            var T = UxTerrain.ReadTerrain(ctx.disc.ReadExtractFile(UxJson.Str(rec.Get("file")), ctx.cancel));
            UxNational.ShiftCropTerrain(T, null, ctx.lv);
            var o = new List<double>();
            foreach (var m in T.materials)
                foreach (int v in m.tris) { o.Add(m.pos[3 * v]); o.Add(m.pos[3 * v + 2]); }
            double[] far = UxWater.FarSceneryTris(ctx, L, null, FAR_SCENERY_PREFIXES, false);
            for (int i = 0; i < far.Length; i += 3) { o.Add(far[i]); o.Add(far[i + 2]); }
            return o.ToArray();
        }

        // ------------------------------------------------------------------------------------------------ build
        public sealed class Result
        {
            public JObj record; public UxAssetMap assets = new UxAssetMap(); public List<UxElem> elems = new List<UxElem>();
            /// Tests: place_v2's input (T rows of 8, y) and output (T, y, keep, inside).
            public double[] tIn, yIn, tOut, yOut; public bool[] keep, insideOut;
            /// The written trees that collide (their type has a CollisionFAsset cylinder): x, z and the trunk radius at that tree's scale
            /// (the type's widest cylinder x scale; UxFrLines.FordDetours keeps a moved free ride line clear of them, issue #59).
            public List<(double x, double z, double r)> written = new List<(double x, double z, double r)>();
        }

        /// build(level, base_folder, base_stem, hf, lift, tdf_bytes, mode='bedford3', prop_moves). baseTs / baseTA: the base level's package
        /// (UxBuildShared.For(base)), baseScene: its scene file; hf: the N x N HF (float64 values); propMoves: the --prop-move record
        /// ({Untamed id: (dx, dy, dz)}, argv order).
        public static Result Build(UxContext ctx, UxTrackSet baseTs, UxTemplateAssets baseTA, byte[] baseScene, string baseStem, double[] hf, int n, double lift, byte[] tdf,
            string mode, IList<KeyValuePair<long, double[]>> propMoves, UxPaths paths = null, Action<string> log = null, UxNatGroundMaps ground = null, string species = "bedford")
        {
            if (mode != "bedford3") throw new UxException("--forest " + mode + " is not ported (bedford3 only)");
            if (species != "bedford" && species != "stock") throw new UxException("--forest-species " + species + " is not a choice (bedford | stock)");
            paths = paths ?? new UxPaths();
            var lv = ctx.lv;
            var tmap = TYPE_MAP_LEVEL.TryGetValue(baseStem + "|" + lv.disc, out var tl) ? tl : TYPE_MAP.TryGetValue(baseStem, out var t0) ? t0 : throw new UxException("no tree type map for base " + baseStem);
            UxPcAsset fa = null; int nf = 0;
            foreach (var a in baseTs.assets) if (a.type == "forest") { fa = fa ?? a; nf++; }
            if (nf != 1) throw new UxException("base " + baseStem + " holds " + nf + " forest assets");
            byte[] fb = baseTA.Logical(fa);
            var B = new UxBxml(fb);
            var root = B.ToTree();
            var btypes = root.Find("TreeTypes").FindAll("Type");
            var bnames = new List<string>(); var bh = new List<double>(); var bw = new List<double>();
            TypeLists(btypes, bnames, bh, bw);
            // --forest-species stock (visual round): the level's stock types appended to the base types
            JObj spRec = null; Dictionary<string, BushRule> blOver = null; int retypeOk = -1;
            Func<string, string, byte[]> read = (nm, ty) => baseTA.Logical(baseTs.Get(nm, ty));
            if (species == "stock")
            {
                (tmap, spRec, blOver, retypeOk) = SpeciesTypes(ctx.stock, lv, root, tmap, bnames, paths);
                btypes = root.Find("TreeTypes").FindAll("Type");
                TypeLists(btypes, bnames, bh, bw);
                read = StockReader(baseTs, baseTA, ctx.stock);
            }
            UxElem proto = null;
            foreach (var s in UxPcScene.Load(baseScene)) foreach (var e in s.Entities()) if (UxCommon.RsdataType(e) == "ForestSystemRSData") proto = e;
            if (proto == null) throw new UxException("base " + baseStem + " has no ForestSystemRSData");
            var (srcFile, forest) = ForestSource(ctx);
            var trees = UntamedTrees(forest, out _);
            var uh = new Dictionary<string, double?>(StringComparer.Ordinal); var tmapD = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (un, bt, sname) in tmap)
            {
                if (!bnames.Contains(bt)) throw new UxException("base type " + bt + " not in the base types");
                uh[un] = SurfaceHeight(ctx, sname); tmapD[un] = bt;
            }
            var miss = new SortedSet<string>(StringComparer.Ordinal); foreach (var t in trees) if (!tmapD.ContainsKey(t.type)) miss.Add(t.type);
            if (miss.Count > 0) throw new UxException("Untamed tree types without a base type: " + string.Join(", ", miss));
            var (dx, dz) = UxCommon.SrcShift(lv);
            double half = UxCommon.HfExtent(lv) / 2.0, drop = UxCommon.IsFrWorld(lv) ? 0.0 : 0.5;      // (a free ride world: the ground parts are not lowered)
            int n0 = trees.Count;
            var T = new double[8 * n0]; var utype = new string[n0];
            for (int i = 0; i < n0; i++)
            {
                var t = trees[i]; int bi = bnames.IndexOf(tmapD[t.type]); double? h = uh[t.type];
                T[8 * i] = bi; T[8 * i + 1] = t.x + dx; T[8 * i + 2] = t.y; T[8 * i + 3] = t.z + dz; T[8 * i + 4] = t.rot; T[8 * i + 5] = t.s0; T[8 * i + 6] = t.s1;
                T[8 * i + 7] = h.HasValue && h.Value != 0 ? h.Value / bh[bi] : 1.0;
                utype[i] = t.type;
            }
            // heights: our HF inside the square, Untamed terrain + lift - backdrop drop outside
            var inside = new bool[n0]; var y = new double[n0]; var dyIn = new List<double>();
            bool buriedRule = UxCommon.IsFrMeshGround(lv) && Array.IndexOf(BuriedTreeWorlds, lv.shortName) >= 0;
            bool[] buried = buriedRule ? new bool[n0] : null, over = buriedRule ? new bool[n0] : null; List<object> seatedRec = null, droppedRec = null, overRec = null;
            if (buriedRule) { seatedRec = new List<object>(); droppedRec = new List<object>(); overRec = new List<object>(); }
            for (int i = 0; i < n0; i++)
            {
                double x = T[8 * i + 1], z = T[8 * i + 3];
                inside[i] = Math.Abs(x) <= half - 1 && Math.Abs(z) <= half - 1;
                double c = x / UxCommon.HfRes(ctx.lv) + n / 2.0 - 0.5, r = n / 2.0 - 0.5 - z / UxCommon.HfRes(ctx.lv);
                int c0 = (int)UxNp.Clip(Math.Floor(c), 0, n - 2), r0 = (int)UxNp.Clip(Math.Floor(r), 0, n - 2);
                double fc = UxNp.Clip(c - c0, 0, 1), fr = UxNp.Clip(r - r0, 0, 1);
                double g = (hf[r0 * n + c0] * (1 - fc) + hf[r0 * n + c0 + 1] * fc) * (1 - fr) + (hf[(r0 + 1) * n + c0] * (1 - fc) + hf[(r0 + 1) * n + c0 + 1] * fc) * fr;
                // (an all-mesh world: the ground is Untamed's own terrain everywhere, so every tree keeps Untamed's own height; g is only compared)
                y[i] = inside[i] && !UxCommon.IsFrMeshGround(lv) ? g : T[8 * i + 2] + lift - drop;
                if (inside[i]) dyIn.Add(g - (T[8 * i + 2] + lift));
                if (buriedRule && inside[i] && g - y[i] > BURIED_FT)
                {   // issue #67 finding 6 (BuriedTreeWorlds): a tree buried under the ground grid; its top at the drawn height (base billboard height
                    // x the height ratio x Untamed's scale): over the grid it is seated on the grid, else left out
                    double top = y[i] + bh[(int)T[8 * i]] * T[8 * i + 7] * T[8 * i + 6];
                    var br = new List<object> { utype[i], UxNp.PyRound(T[8 * i + 1], 1), UxNp.PyRound(y[i], 2), UxNp.PyRound(T[8 * i + 3], 1), UxNp.PyRound(g, 2), UxNp.PyRound(top - g, 1) };
                    if (top > g) { y[i] = g; seatedRec.Add(br); }
                    else { buried[i] = true; droppedRec.Add(br); }
                }
                else if (buriedRule && inside[i] && y[i] - g > BURIED_FT)
                {   // issue #64 finding 8: a tree standing more than BURIED_FT over the grid, on a drawn layer above it: Untamed's height, not sunk
                    over[i] = true; overRec.Add(new List<object> { utype[i], UxNp.PyRound(T[8 * i + 1], 1), UxNp.PyRound(y[i], 2), UxNp.PyRound(T[8 * i + 3], 1), UxNp.PyRound(g, 2), UxNp.PyRound(y[i] - g, 1) });
                }
            }
            var res = new Result { tIn = (double[])T.Clone(), yIn = (double[])y.Clone() };
            var geom = new List<Geometry>(); foreach (var t in btypes) geom.Add(TypeGeometry(read, t));
            ctx.cancel.ThrowIfCancellationRequested();
            var place = PlaceV2(ctx, T, y, utype, inside, trees, bnames, bh, bw, hf, n, tdf, geom, propMoves, forest, ground, log, blOver, retypeOk, buried, over);
            T = place.T; y = place.y; utype = place.utype; inside = place.inside;
            res.tOut = (double[])T.Clone(); res.yOut = y; res.keep = place.keep; res.insideOut = inside;
            int nt = utype.Length;
            for (int i = 0; i < nt; i++) T[8 * i + 2] = y[i];
            var trunkR = new double[nt];      // each written tree's type trunk radius (geom by the type index before SpeciesFinish renumbers it)
            for (int i = 0; i < nt; i++) trunkR[i] = geom[(int)T[8 * i]].trunk_r ?? double.NaN;
            var bnamesAll = new List<string>(bnames); var bhAll = new List<double>(bh);
            UxAssetMap extra = null;
            // a free ride world: Untamed's mesh-only plants with their own geometry (UxForest.Own; placement, scales and collision unchanged)
            // (a world without the stock species, Pine Lakes, takes the repacked atlas of SpeciesFinish with no stock type added)
            var own = OwnPlants(ctx, ctx.stock, StockReader(baseTs, baseTA, ctx.stock), root, T, utype, forest, log);
            if (own != null && spRec == null) spRec = new JObj().Set("choice", "bedford").Set("added_types", new JObj()).Set("collision_borrowed", new JObj());
            if (own != null) spRec.Set("own", own.rec);
            if (spRec != null)
            {   // only the used types, one repacked billboard atlas
                var f = SpeciesFinish(ctx.stock, baseTs, baseTA, lv, root, T, nt, spRec, log, own);
                T = f.T; btypes = f.kept; extra = f.extra;
                TypeLists(btypes, bnames, bh, bw);
            }
            var scale = new double[nt]; for (int i = 0; i < nt; i++) scale[i] = T[8 * i + 6] * T[8 * i + 7];
            for (int i = 0; i < nt; i++) if (!double.IsNaN(trunkR[i])) res.written.Add((T[8 * i + 1], T[8 * i + 3], trunkR[i] * scale[i]));
            // clusters: a 20 x 20 grid over the trees' extent (index = ix * 20 + iz)
            double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, z0 = double.PositiveInfinity, z1 = double.NegativeInfinity;
            for (int i = 0; i < nt; i++) { x0 = Math.Min(x0, T[8 * i + 1]); x1 = Math.Max(x1, T[8 * i + 1]); z0 = Math.Min(z0, T[8 * i + 3]); z1 = Math.Max(z1, T[8 * i + 3]); }
            x0 -= 1; x1 += 1; z0 -= 1; z1 += 1;
            var ci = new int[nt]; var cset = new HashSet<int>();
            for (int i = 0; i < nt; i++)
            {
                int ix = (int)UxNp.Clip((long)((T[8 * i + 1] - x0) / (x1 - x0) * GRID), 0, GRID - 1), iz = (int)UxNp.Clip((long)((T[8 * i + 3] - z0) / (z1 - z0) * GRID), 0, GRID - 1);
                ci[i] = ix * GRID + iz; cset.Add(ci[i]);
            }
            var clusters = new List<UxElem>();
            double[] loAll = null, hiAll = null;
            for (int k = 0; k < GRID * GRID; k++)
            {
                if ((k & 31) == 0) ctx.cancel.ThrowIfCancellationRequested();
                var m = new List<int>(); for (int i = 0; i < nt; i++) if (ci[i] == k) m.Add(i);
                if (m.Count == 0) { clusters.Add(new UxElem("Cluster", new List<UxAttr> { new UxAttr("numTrees", 3, I32(0)) })); continue; }
                double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
                foreach (int i in m)
                {
                    int ty = (int)T[8 * i];
                    double top = T[8 * i + 2] + bh[ty] * scale[i], rad = bw[ty] / 2 * scale[i];
                    lo[0] = Math.Min(lo[0], T[8 * i + 1] - rad); lo[1] = Math.Min(lo[1], T[8 * i + 2]); lo[2] = Math.Min(lo[2], T[8 * i + 3] - rad);
                    hi[0] = Math.Max(hi[0], T[8 * i + 1] + rad); hi[1] = Math.Max(hi[1], top); hi[2] = Math.Max(hi[2], T[8 * i + 3] + rad);
                }
                if (loAll == null) { loAll = (double[])lo.Clone(); hiAll = (double[])hi.Clone(); }
                else for (int c = 0; c < 3; c++) { loAll[c] = Math.Min(loAll[c], lo[c]); hiAll[c] = Math.Max(hiAll[c], hi[c]); }
                var tos = new List<UxElem>();
                for (int t = 0; t < btypes.Count; t++)
                {
                    var mm = m.FindAll(i => (int)T[8 * i] == t);
                    var P = new byte[12 * mm.Count]; var R = new byte[4 * mm.Count]; var S = new byte[8 * mm.Count];
                    for (int j = 0; j < mm.Count; j++)
                    {
                        int i = mm[j];
                        UxBin.PutF32(P, 12 * j, (float)T[8 * i + 1]); UxBin.PutF32(P, 12 * j + 4, (float)T[8 * i + 2]); UxBin.PutF32(P, 12 * j + 8, (float)T[8 * i + 3]);
                        UxBin.PutF32(R, 4 * j, (float)T[8 * i + 4]);
                        UxBin.PutF32(S, 8 * j, (float)T[8 * i + 5]); UxBin.PutF32(S, 8 * j + 4, (float)scale[i]);
                    }
                    tos.Add(new UxElem("TreesOfType", new List<UxAttr> { new UxAttr("type", 3, I32(t)), new UxAttr("numTrees", 3, I32(mm.Count)) }, 0, 0, null,
                        new List<UxElem> { new UxElem("Positions", null, 10, mm.Count, P), new UxElem("Rotations", null, 5, mm.Count, R), new UxElem("Scales", null, 9, mm.Count, S) }));
                }
                clusters.Add(new UxElem("Cluster", new List<UxAttr> { new UxAttr("numTrees", 3, I32(m.Count)), new UxAttr("boundingBoxCenter", 10, F3((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2)),
                    new UxAttr("boundingBoxHalf", 10, F3((hi[0] - lo[0]) / 2, (hi[1] - lo[1]) / 2, (hi[2] - lo[2]) / 2)) }, 0, 0, null, tos));
            }
            var cl = root.Find("Clusters");
            var newCl = new UxElem("Clusters", new List<UxAttr> { new UxAttr("numClusters", 3, I32(GRID * GRID)), new UxAttr("numClustersWide", 3, I32(GRID)), new UxAttr("numClustersHigh", 3, I32(GRID)),
                new UxAttr("totalBBCenter", 10, F3((loAll[0] + hiAll[0]) / 2, (loAll[1] + hiAll[1]) / 2, (loAll[2] + hiAll[2]) / 2)),
                new UxAttr("totalBBHalf", 10, F3((hiAll[0] - loAll[0]) / 2, (hiAll[1] - loAll[1]) / 2, (hiAll[2] - loAll[2]) / 2)), new UxAttr("totalNumTrees", 3, I32(nt)) },
                cl.vtype, cl.vcount, cl.value, clusters);
            for (int i = 0; i < root.children.Count; i++) if (ReferenceEquals(root.children[i], cl)) root.children[i] = newCl;
            string name = "UXF_" + lv.shortName + "_Eco";
            byte[] data = UxBxml.EncodeTree(root, B.version, B.unknown, out _, false, true);
            var back = new UxBxml(data).ToTree(); long nback = 0;
            foreach (var c in back.Find("Clusters").FindAll("Cluster")) nback += U32(c.AttrObj("numTrees").raw);
            if (nback != nt) throw new UxException("forest read-back: " + nback + " trees, wrote " + nt);
            var el = proto.DeepCopy();
            foreach (var a in el.attrs) if (a.name == "entityId") { a.raw = I32(FOREST_ENTITY_ID); a.str = null; }
            var Pp = UxEntities.PropsOf(el);
            UxEntities.SetValue(Pp["Id"], FOREST_ENTITY_ID);
            UxEntities.SetValue(Pp["ForestAsset"], new JObj().Set("asset", name).Set("type", "forest"));
            res.elems.Add(el);
            // the record
            var per = new JObj();
            foreach (var (un, bt, _) in tmap)
            {
                long cnt = 0, ins = 0; for (int i = 0; i < nt; i++) if (utype[i] == un) { cnt++; if (inside[i]) ins++; }
                double? h = uh[un]; double bhh = bhAll[bnamesAll.IndexOf(bt)];
                bool has = h.HasValue && h.Value != 0;
                per.Set(un, new JObj().Set("base_type", bt).Set("trees", cnt).Set("inside", ins).Set("height_ratio", has ? UxNp.PyRound(h.Value / bhh, 4) : 1.0)
                    .Set("untamed_height_ft", has ? (object)UxNp.PyRound(h.Value, 1) : null).Set("base_billboard_height_ft", UxNp.PyRound(bhh, 1)));
            }
            object dyRec = null;
            if (dyIn.Count > 0)
            {
                var a = dyIn.ToArray(); double mx = 0; foreach (double v in a) mx = Math.Max(mx, Math.Abs(v));
                dyRec = new JObj().Set("p50", UxNp.PyRound(UxImaging.MedianInPlace(a), 3)).Set("max_abs", UxNp.PyRound(mx, 3));
            }
            long dropped = 0; foreach (bool k in place.keep) if (!k) dropped++;
            long insideN = 0; foreach (bool b in inside) if (b) insideN++;
            var bn = new List<object>(); foreach (string s in bnames) bn.Add(s);
            var rec = new JObj().Set("schema", SCHEMA).Set("option", mode).Set("asset", name).Set("base_forest", fa.name).Set("source", paths.Extract(lv, srcFile))
                .Set("source_md5", UxBin.Md5(forest)).Set("untamed_trees", (long)n0).Set("written", (long)nt).Set("inside_hf", insideN).Set("corridor_clear_ft", CLEAR_FT)
                .Set("dropped_near_corridor", dropped).Set("per_type", per).Set("base_types", bn).Set("hf_vs_untamed_y_inside", dyRec)
                .Set("clusters_nonempty", (long)cset.Count).Set("bytes", (long)data.Length).Set("md5", UxBin.Md5(data)).Set("entity_id", FOREST_ENTITY_ID)
                .Set("placement_v2", place.rec);
            var pbt = new JObj(); for (int k = 0; k < bnames.Count; k++) { long c = 0; for (int i = 0; i < nt; i++) if ((int)T[8 * i] == k) c++; pbt.Set(bnames[k], c); }
            rec.Set("per_base_type", pbt);
            if (spRec != null) rec.Set("species", spRec);
            if (buriedRule)
                rec.Set("buried_trees", new JObj().Set("rule", "inside the square, base more than " + UxImaging.PyFixed(BURIED_FT, 1) + " ft under the ground grid: seated on it when its top is over it, else left out")
                    .Set("row", "[type, x, Untamed y + lift, z, ground grid, top - ground]").Set("seated", seatedRec).Set("dropped", droppedRec));
            if (buriedRule && overRec.Count > 0)      // (only when there is one: Clearwater's record stays as it was)
                ((JObj)rec.Get("buried_trees")).Set("over_grid_rule", "inside the square, base more than " + UxImaging.PyFixed(BURIED_FT, 1) + " ft over the ground grid: Untamed's height (not sunk)")
                    .Set("over_grid_row", "[type, x, Untamed y + lift, z, ground grid, y - ground]").Set("kept_over_grid", overRec);
            res.record = rec;
            if (extra != null) foreach (var kv in extra) res.assets[kv.Key] = kv.Value;           // the stock species' assets before the forest (V4.14)
            res.assets.Set(name, "forest", data, paths.Extract(lv, srcFile), "ux_forest (base " + fa.name + " types at the Untamed tree positions)");
            log?.Invoke("forest: " + nt + " of " + n0 + " Untamed trees as " + baseStem + " types (" + insideN + " inside the HF, " + dropped + " left out near the course), " +
                cset.Count + " clusters, " + data.Length + " B");
            return res;
        }

        /// The type names, billboard heights (NaN without a billboard) and widths (10 without) of the forest's Type nodes.
        static void TypeLists(List<UxElem> btypes, List<string> bnames, List<double> bh, List<double> bw)
        {
            bnames.Clear(); bh.Clear(); bw.Clear();
            foreach (var t in btypes)
            {
                bnames.Add(t.AttrStr("TreeAsset"));
                var bb = t.Find("Billboard");
                bh.Add(bb != null ? F(bb, "height") : double.NaN);
                bw.Add(bb != null ? F(bb, "width") : 10.0);
            }
        }

        sealed class Placed { public double[] T, y; public string[] utype; public bool[] inside, keep; public JObj rec; }
        /// place_v2(..., rev=3) (--forest bedford3, DESIGN 24.18 / 24.22). T rows: base type, x, Untamed y, z, rotation, s0, s1, height ratio.
        static Placed PlaceV2(UxContext ctx, double[] T, double[] y, string[] utype, bool[] inside, List<UTree> trees, List<string> bnames, List<double> bh, List<double> bwid,
            double[] hf, int nhf, byte[] tdf, List<Geometry> geom, IList<KeyValuePair<long, double[]>> propMoves, byte[] forest, UxNatGroundMaps ground, Action<string> log,
            Dictionary<string, BushRule> bushLevel = null, int retypeOk = -1, bool[] buried = null, bool[] overGrid = null)
        {
            var lv = ctx.lv;
            int n0 = utype.Length;
            foreach (string k in new[] { NEAR_TYPE, BUSH_TYPE }) if (!bnames.Contains(k)) throw new UxException("base has no " + k + " type");
            double hres = UxCommon.HfRes(lv);      // ft per HF sample (1; a free ride world 2)
            var H = new UxAiLimits.HfSampler(hf, nhf, hres);
            double half = UxCommon.HfExtent(lv) / 2.0;
            // near: the corridor, the painted groove, the paddock props
            var cpN = new Near2(UxDirtLook.CorridorPoints(tdf, 1.0, 21));
            var dcor = new double[n0]; for (int i = 0; i < n0; i++) dcor[i] = cpN.Nearest(T[8 * i + 1], T[8 * i + 3]).d;
            var ng = ground;        // the builder's copy when it holds one; else mat alone from the work store
            if (ng == null)
            {
                var tj = ctx.work.ReadJsonObj("terrain/terrain.json");
                var tn = new List<string>(); foreach (object o in (List<object>)tj.Get("materials")) tn.Add((string)o);
                ng = UxNatGroundMaps.Read(ctx.work, "terrain", tn.ToArray(), true);
            }
            var names = ng.matNames;
            var gid = new HashSet<int>(); for (int k = 0; k < names.Length; k++) if (Regex.IsMatch(names[k], UxDirtLook.NAT_TRACK_RX, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) gid.Add(k);
            var gl = new List<double>(); int gi = 0;
            for (int r = 0; r < ng.size; r++)
                for (int c = 0; c < ng.size; c++)
                    if (gid.Contains(ng.mat[r * ng.size + c])) { if (gi % 4 == 0) { gl.Add((c - nhf / 2.0 + 0.5) * hres); gl.Add((nhf / 2.0 - 0.5 - r) * hres); } gi++; }
            short[] gmat = ng.mat;           // (CLEAR_LEVEL)
            ng = null;
            var gN = new Near2(gl.ToArray());
            var L = ctx.work.ReadJsonObj("level.json");
            var props = new List<double>();
            foreach (object eo in (List<object>)L.Get("entities"))
            {
                var e = (JObj)eo; string cls = e.Get("cls") as string, typ = e.Get("type") as string;
                if (cls != "keep" && cls != "demote" || typ != "PhysicsRSData" && typ != "CollisionRSData" && typ != "ModelRSData") continue;
                string mn = (e.Get("model") as JObj)?.Get("name") as string;
                string nm = !string.IsNullOrEmpty(mn) ? mn : e.Get("name") as string ?? "";
                if (Regex.IsMatch(nm, "rock|EoW|terrain|cliff|mountain", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) || !(e.Get("matrix") is List<object> ml) || ml.Count == 0) continue;
                double x = UxJson.Num(ml[12]), zz = UxJson.Num(ml[14]);
                if (Math.Abs(x) <= half && Math.Abs(zz) <= half) { props.Add(x); props.Add(zz); }
            }
            var pN = new Near2(props.ToArray());
            var near = new bool[n0];
            for (int i = 0; i < n0; i++)
            {
                double dgr = gN.Nearest(T[8 * i + 1], T[8 * i + 3]).d, dpr = pN.Nearest(T[8 * i + 1], T[8 * i + 3]).d;
                near[i] = Math.Min(Math.Min(dcor[i], dgr), dpr) <= NEAR_FT && inside[i];
            }
            var rec = new JObj().Set("near_ft", NEAR_FT).Set("surf_clear_ft", SURF_CLEAR_FT).Set("outside_fast_surf_ft", OUTSIDE_FAST_SURF_FT).Set("outside_radius_ft", OUTSIDE_RADIUS_FT)
                .Set("sink_ft", SINK_FT).Set("ring_r", RING_R).Set("bush_type", BUSH_TYPE).Set("near_type", NEAR_TYPE).Set("trunk_r", Tab(TRUNK_R)).Set("untamed_trunk_r", Tab(UNTAMED_TRUNK_R))
                .Set("low_foliage_r", Tab(LOW_FOLIAGE_R));
            // types and scales
            Dictionary<string, BushRule> bl = bushLevel;               // --forest-species stock: its bush rules; else BUSH_LEVEL
            if (bl == null && BUSH_LEVEL.TryGetValue(lv.disc, out var blt)) { bl = new Dictionary<string, BushRule>(StringComparer.Ordinal); foreach (var (un, bt, w) in blt) bl[un] = new BushRule { bt = bt, w = w }; }
            if (bl != null && bl.Count == 0) bl = null;
            var isBush = new bool[n0]; for (int i = 0; i < n0; i++) isBush[i] = bl != null ? bl.ContainsKey(utype[i]) : utype[i] == "distributionBush";
            var utr = new Dictionary<string, double>(StringComparer.Ordinal); foreach (var (k, v) in UNTAMED_TRUNK_R) utr[k] = v;
            if (UNTAMED_TRUNK_R_LEVEL.TryGetValue(lv.disc, out var utl))
            {
                foreach (var (k, v) in utl) utr[k] = v;
                var uj = new JObj(); foreach (var (k, v) in UNTAMED_TRUNK_R) uj.Set(k, v); foreach (var (k, v) in utl) uj.Set(k, v);
                rec.Set("untamed_trunk_r", uj);
            }
            var uhFt = new double[n0]; for (int i = 0; i < n0; i++) uhFt[i] = T[8 * i + 7] * bh[(int)T[8 * i]];
            int nidx = bnames.IndexOf(NEAR_TYPE);
            long retyped = 0;
            for (int i = 0; i < n0; i++)          // --forest-species stock: only base (fir) stand-ins are retyped
                if (!isBush[i] && near[i] && (int)T[8 * i] != nidx && (retypeOk < 0 || (int)T[8 * i] < retypeOk)) { T[8 * i] = nidx; retyped++; }
            for (int i = 0; i < n0; i++) if (!isBush[i]) T[8 * i + 7] = uhFt[i] / bh[(int)T[8 * i]];
            long capped = 0;
            var trunkTab = new UxOrdered<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < geom.Count; i++) if (geom[i].trunk_r.HasValue && geom[i].trunk_r.Value != 0) trunkTab[bnames[i]] = geom[i].trunk_r.Value + (geom[i].trunk_off ?? 0.0);
            var used = new SortedSet<string>(StringComparer.Ordinal); for (int i = 0; i < n0; i++) if (!isBush[i]) used.Add(bnames[(int)T[8 * i]]);
            var missT = new List<string>(); foreach (string b in used) if (!trunkTab.Has(b)) missT.Add(b);
            if (missT.Count > 0) throw new UxException("conifer stand-in type(s) " + string.Join(", ", missT) + " have no trunk collision cylinder in the base package");
            for (int i = 0; i < n0; i++)
            {
                if (isBush[i] || !inside[i] || !near[i]) continue;
                double? rb = geom[(int)T[8 * i]].trunk_r;
                if (rb.HasValue && rb.Value != 0 && utr.TryGetValue(utype[i], out double ru) && ru != 0 && T[8 * i + 7] > ru / rb.Value) { T[8 * i + 7] = ru / rb.Value; capped++; }
            }
            var widths = BushWidths(forest);
            int bi = bnames.IndexOf(BUSH_TYPE);
            if (bl != null)
            {
                for (int i = 0; i < n0; i++)
                {
                    if (!isBush[i]) continue;
                    var br = bl[utype[i]]; double wu = br.w; int ti = bnames.IndexOf(br.bt);
                    T[8 * i] = ti;
                    if (br.byHeight) { T[8 * i + 7] = uhFt[i] / bh[ti]; continue; }        // --forest-species stock: the Untamed LOD-2 height
                    T[8 * i + 7] = (widths.TryGetValue(trees[i].ty, out double wd) ? wd : !double.IsNaN(wu) && wu != 0 ? wu : bwid[ti]) / bwid[ti];
                }
            }
            else
                for (int i = 0; i < n0; i++) if (isBush[i]) { T[8 * i] = bi; T[8 * i + 7] = (widths.TryGetValue(trees[i].ty, out double wd) ? wd : bwid[bi]) / bwid[bi]; }
            var scale = new double[n0]; for (int i = 0; i < n0; i++) scale[i] = T[8 * i + 6] * T[8 * i + 7];
            // the guard from the trunk surface / low foliage / bush foliage
            var rtr = new double[n0]; var rlow = new double[n0];
            for (int i = 0; i < n0; i++)
            {
                int k = (int)T[8 * i];
                rtr[i] = trunkTab.Get(bnames[k], 0.0) * scale[i];
                rlow[i] = (isBush[i] ? 0.0 : geom[k].low_foliage_r ?? 0.0) * scale[i];
            }
            var sp = UxTdf07.Split(tdf); UxTdf07.Structure(sp.items, out var fglob, out var secs);
            var A = new UxAiLimits.PathArrays(UxAiLimits.RidePath(secs, out _, UxCommon.IsEventTrack(ctx.lv) ? UxAiLimits.EventLapStart(fglob) : null));     // (an event course: its lap from G8, UxEvent)
            int NC = A.cx.Length;
            var cxz = new double[2 * NC]; for (int i = 0; i < NC; i++) { cxz[2 * i] = A.cx[i]; cxz[2 * i + 1] = A.cz[i]; }
            var cN = new Near2(cxz);
            ctx.cancel.ThrowIfCancellationRequested();
            var req = new double[n0]; for (int i = 0; i < n0; i++) req[i] = SURF_CLEAR_FT;
            long outsideN = 0;
            int Search(double v) { int lo = 0, hi = NC; while (lo < hi) { int mid = (lo + hi) >> 1; if (A.s[mid] < v) lo = mid + 1; else hi = mid; } return lo; }
            for (int k = 0; k < n0; k++)
            {
                if (isBush[k] || !(dcor[k] < 60.0)) continue;
                int i = cN.Nearest(T[8 * k + 1], T[8 * k + 3]).i;
                int a = Search(A.s[i] - BEND_ARC_FT), b = Math.Min(Search(A.s[i] + BEND_ARC_FT), NC - 1);
                a = Math.Max(Math.Min(a, i - 1), 0); b = Math.Max(b, Math.Min(i + 1, NC - 1));
                if (A.s[b] - A.s[a] < 1.0) continue;
                double dh = FloorMod(A.hd[b] - A.hd[a] + Math.PI, 2 * Math.PI) - Math.PI;
                double R = (A.s[b] - A.s[a]) / Math.Max(Math.Abs(dh), 1e-6);
                if (R >= OUTSIDE_RADIUS3_FT) continue;
                double ux = A.cx[b] - A.cx[a], uz = A.cz[b] - A.cz[a], vx = T[8 * k + 1] - A.cx[i], vz = T[8 * k + 3] - A.cz[i];
                double side = Math.Sign(ux * vz - uz * vx), turn = Math.Sign(dh);
                if (side != 0 && side != turn) { req[k] = OUTSIDE_FAST_SURF_FT; outsideN++; }
            }
            var bushR = new double[n0];
            for (int i = 0; i < n0; i++) bushR[i] = isBush[i] ? (bl != null ? bwid[(int)T[8 * i]] / 2.0 * scale[i] : bwid[bi] / 2.0 * scale[i]) : 0.0;
            var keepG = new bool[n0];
            for (int i = 0; i < n0; i++) keepG[i] = !isBush[i] ? dcor[i] - rtr[i] >= req[i] && dcor[i] >= rlow[i] : dcor[i] >= Math.Max(CLEAR_FT, bushR[i]);
            // dynamic props inside a trunk (the props where --prop-move puts them)
            var cw = UxEntities.LevelCollisionWorld(ctx.disc, L, ctx.cancel);
            var ownerType = new Dictionary<long, string>(); foreach (object eo in (List<object>)L.Get("entities")) { var e = (JObj)eo; ownerType[UxJson.Int(e.Get("id"))] = e.Get("type") as string; }
            var ctri = (double[])cw.tris.Clone();
            if (propMoves != null)
                foreach (var kv in propMoves)
                    for (int t = 0; t < cw.n; t++) if (cw.owner[t] == kv.Key) for (int v = 0; v < 3; v++) for (int c = 0; c < 3; c++) ctri[9 * t + 3 * v + c] = ctri[9 * t + 3 * v + c] + kv.Value[c];
            ctx.cancel.ThrowIfCancellationRequested();
            var keepP = new bool[n0]; for (int i = 0; i < n0; i++) keepP[i] = true;
            var hitProps = new List<object>();
            var pts = new List<double>(); var ptsY = new List<double>(); var own = new List<long>();
            for (int t = 0; t < cw.n; t++)
            {
                if (!(ownerType.TryGetValue(cw.owner[t], out string ot) && ot == "PhysicsRSData")) continue;
                int q = 9 * t;
                var P7 = new double[21];
                for (int v = 0; v < 3; v++) for (int c = 0; c < 3; c++) P7[3 * v + c] = ctri[q + 3 * v + c];
                for (int c = 0; c < 3; c++) P7[9 + c] = ((ctri[q + c] + ctri[q + 3 + c]) + ctri[q + 6 + c]) / 3;
                for (int c = 0; c < 3; c++) { P7[12 + c] = (ctri[q + c] + ctri[q + 3 + c]) / 2; P7[15 + c] = (ctri[q + 3 + c] + ctri[q + 6 + c]) / 2; P7[18 + c] = (ctri[q + 6 + c] + ctri[q + c]) / 2; }
                for (int j = 0; j < 7; j++) { pts.Add(P7[3 * j]); pts.Add(P7[3 * j + 2]); ptsY.Add(P7[3 * j + 1]); own.Add(cw.owner[t]); }
            }
            if (ptsY.Count > 0)
            {
                var tr2 = new Near2(pts.ToArray()); KdOrder ord = null;
                for (int k = 0; k < n0; k++)
                {
                    if (isBush[k] || !inside[k] || !keepG[k]) continue;
                    var ids = tr2.Ball(T[8 * k + 1], T[8 * k + 3], rtr[k] + PROP_CLEAR_FT);
                    if (ids.Count == 0) continue;
                    bool hit = false; foreach (int id in ids) if (ptsY[id] >= y[k] - 1.0 && ptsY[id] <= y[k] + 40.0) { hit = true; break; }
                    if (hit)
                    {   // ids[0]: the first hit in scipy's cKDTree order (query_ball_point of one point does not sort)
                        keepP[k] = false;
                        if (hitProps.Count < 20)
                        {
                            ord = ord ?? new KdOrder(pts.ToArray());
                            int first = ids[0]; foreach (int id in ids) if (ord.rank[id] < ord.rank[first]) first = id;
                            hitProps.Add(new List<object> { UxNp.PyRound(T[8 * k + 1], 1), UxNp.PyRound(T[8 * k + 3], 1), own[first] });
                        }
                    }
                }
            }
            // trees beyond the square with no drawn ground under them
            ctx.cancel.ThrowIfCancellationRequested();
            var keepW = new bool[n0]; for (int i = 0; i < n0; i++) keepW[i] = true;
            var outIdx = new List<int>(); for (int i = 0; i < n0; i++) if (!inside[i]) outIdx.Add(i);
            if (outIdx.Count > 0)
            {
                var P = new double[2 * outIdx.Count]; for (int j = 0; j < outIdx.Count; j++) { P[2 * j] = T[8 * outIdx[j] + 1]; P[2 * j + 1] = T[8 * outIdx[j] + 3]; }
                var cov = CoveredXz(P, WorldGroundTris2(ctx, L));
                for (int j = 0; j < outIdx.Count; j++) keepW[outIdx[j]] = cov[j];
            }
            var keepC = new bool[n0]; for (int i = 0; i < n0; i++) keepC[i] = true;
            if (CLEAR_LEVEL.TryGetValue(lv.disc, out var clr))
            {   // Clearwater: the groove, the chalk pit and the paddock clear
                var badM = new HashSet<int>(); for (int k = 0; k < names.Length; k++) if (Array.IndexOf(clr.materials, names[k]) >= 0) badM.Add(k);
                long onM = 0;
                var ins = new List<int>(); for (int i = 0; i < n0; i++) if (inside[i]) ins.Add(i);
                double[] bx = clr.box;
                var (fdx, fdz) = UxCommon.FrameDelta(lv);                 // a freestyle world: the box is in the national's crop frame (the record keeps it)
                if (bx != null && (fdx != 0.0 || fdz != 0.0)) bx = new[] { bx[0] + fdx, bx[1] + fdx, bx[2] + fdz, bx[3] + fdz };
                foreach (int k in ins)
                {
                    int cc = (int)UxNp.Clip(Math.Floor(T[8 * k + 1] / hres + nhf / 2.0), 0, nhf - 1), rr = (int)UxNp.Clip(Math.Floor(nhf / 2.0 - T[8 * k + 3] / hres), 0, nhf - 1);
                    bool on = badM.Contains(gmat[rr * nhf + cc]);
                    double x = T[8 * k + 1], z = T[8 * k + 3];
                    if (bx != null && x >= bx[0] && x <= bx[1] && z >= bx[2] && z <= bx[3] && hf[rr * nhf + cc] < clr.below) on = true;
                    if (on) { keepC[k] = false; onM++; }
                }
                if (cw.n > 0)
                {
                    var cp = new double[8 * cw.n];
                    for (int t = 0; t < cw.n; t++)
                    {
                        int q = 9 * t;
                        for (int v = 0; v < 3; v++) { cp[8 * t + 2 * v] = ctri[q + 3 * v]; cp[8 * t + 2 * v + 1] = ctri[q + 3 * v + 2]; }
                        cp[8 * t + 6] = ((ctri[q] + ctri[q + 3]) + ctri[q + 6]) / 3; cp[8 * t + 7] = ((ctri[q + 2] + ctri[q + 5]) + ctri[q + 8]) / 3;
                    }
                    var ptr = new Near2(cp);
                    foreach (int k in ins)
                    {
                        double foot = (isBush[k] ? bushR[k] : rtr[k]) + clr.propFt;
                        if (keepC[k] && ptr.Ball(T[8 * k + 1], T[8 * k + 3], foot).Count > 0) keepC[k] = false;
                    }
                }
                long notKept = 0; foreach (bool b in keepC) if (!b) notKept++;
                var mats = new List<object>(); foreach (string m in clr.materials) mats.Add(m);
                rec.Set("clear_level", new JObj().Set("materials", mats).Set("prop_ft", clr.propFt)
                    .Set("pit", new JObj().Set("box", new List<object> { clr.box[0], clr.box[1], clr.box[2], clr.box[3] }).Set("below", clr.below))
                    .Set("dropped_material", onM).Set("dropped_props", notKept - onM));
            }
            var keep = new bool[n0]; for (int i = 0; i < n0; i++) keep[i] = keepG[i] && keepP[i] && keepW[i] && keepC[i] && !(buried != null && buried[i]);
            if (buried != null) rec.Set("dropped_buried", Cnt(buried, true));      // (BuriedTreeWorlds only: every other record stays as it was)
            // sink: the lowest HF point of the base ring (inside the square), 16 points
            long sunk = 0, onHole = 0;
            bool holeRule = UxCommon.IsFrMeshGround(lv) && Array.IndexOf(GridHoleTreeWorlds, lv.shortName) >= 0;
            double fill = double.PositiveInfinity; if (holeRule) foreach (double hv in hf) fill = Math.Min(fill, hv);
            double astep = 2 * Math.PI / 16;
            for (int k = 0; k < n0; k++)
            {
                if (!inside[k] || overGrid != null && overGrid[k]) continue;      // (BuriedTreeWorlds: a tree on a layer over the grid keeps its height)
                double r = !isBush[k] ? (geom[(int)T[8 * k]].root_r.HasValue && geom[(int)T[8 * k]].root_r.Value != 0 ? geom[(int)T[8 * k]].root_r.Value : RING_R) * scale[k] : 1.0;
                double gmin = double.PositiveInfinity;
                for (int j = 0; j < 16; j++) { double ang = j * astep + 0.0; gmin = Math.Min(gmin, H[T[8 * k + 1] + r * Math.Cos(ang), T[8 * k + 3] + r * Math.Sin(ang)]); }
                // issue #66 (GridHoleTreeWorlds): the ring reaches the grid's fill: no ground of the grid under the tree, Untamed's height kept
                if (holeRule && gmin <= fill + 0.01 && y[k] > gmin) { onHole++; continue; }
                y[k] = Math.Min(y[k], gmin) - SINK_FT;
                sunk++;
            }
            long Cnt(bool[] a, bool v) { long c = 0; foreach (bool b in a) if (b == v) c++; return c; }
            if (holeRule) rec.Set("on_grid_hole", onHole);      // (GridHoleTreeWorlds only: every other record stays as it was)
            var bwj = new JObj(); var wk = new List<int>(widths.Keys); wk.Sort(); foreach (int k in wk) bwj.Set(k.ToString(System.Globalization.CultureInfo.InvariantCulture), UxNp.PyRound(widths[k], 2));
            rec.Set("trees_in", (long)n0).Set("near", Cnt(near, true)).Set("retyped_near", retyped).Set("scale_capped", capped).Set("outside_bend", outsideN)
                .Set("dropped_guard", Cnt(keepG, false)).Set("dropped_props", Cnt(keepP, false)).Set("props_hit", hitProps).Set("dropped_no_ground", Cnt(keepW, false)).Set("sunk", sunk)
                .Set("bush_widths", bwj).Set("bush_base_width", UxNp.PyRound(bwid[bi], 2));
            var tru = new JObj(); foreach (var kv in trunkTab) tru.Set(kv.Key, UxNp.PyRound(kv.Value, 3));
            var gj = new JObj();
            for (int i = 0; i < geom.Count; i++)
            {
                var g = geom[i];
                object R3(double? v) => v.HasValue ? (object)UxNp.PyRound(v.Value, 3) : null;
                gj.Set(bnames[i], new JObj().Set("trunk_r", R3(g.trunk_r)).Set("trunk_off", R3(g.trunk_off)).Set("low_foliage_r", R3(g.low_foliage_r)).Set("root_r", R3(g.root_r)).Set("root_y", R3(g.root_y)));
            }
            var pmj = new JObj(); if (propMoves != null) foreach (var kv in propMoves) pmj.Set(kv.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), new List<object> { kv.Value[0], kv.Value[1], kv.Value[2] });
            rec.Set("rev", 3L).Set("trunk_r_used", tru).Set("geometry", gj).Set("cap", "near only").Set("bend_arc_ft", BEND_ARC_FT).Set("outside_radius_ft", OUTSIDE_RADIUS3_FT).Set("prop_moves", pmj);
            log?.Invoke("forest v2: " + Cnt(near, true) + " near the course -> " + NEAR_TYPE + " (" + retyped + " retyped), " + capped + " trunk scales capped to Untamed, " + outsideN +
                " on the outside of bends, dropped " + Cnt(keepG, false) + " by the surface guard, " + Cnt(keepP, false) + " inside a dynamic prop; " + sunk + " bases sunk");
            int nk = (int)Cnt(keep, true);
            var o2 = new Placed { T = new double[8 * nk], y = new double[nk], utype = new string[nk], inside = new bool[nk], keep = keep, rec = rec };
            for (int i = 0, j = 0; i < n0; i++)
            {
                if (!keep[i]) continue;
                Array.Copy(T, 8 * i, o2.T, 8 * j, 8); o2.y[j] = y[i]; o2.utype[j] = utype[i]; o2.inside[j] = inside[i]; j++;
            }
            return o2;
        }
        static double FloorMod(double a, double b)
        {
            double m = a % b;
            if (m != 0) { if ((b < 0) != (m < 0)) m += b; }
            else m = b < 0 ? -0.0 : 0.0;
            return m;
        }
    }
}
