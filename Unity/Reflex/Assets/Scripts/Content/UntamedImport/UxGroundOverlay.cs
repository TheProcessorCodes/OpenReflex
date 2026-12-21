// MX vs ATV Untamed converter, assembly parts: Untamed's painted ground overlays (not in the Python reference converter; every stadium,
// the first test was Harris Park). Untamed's stadium terrain is a mesh with several materials. Some of them carry a texture of their own
// that the pixel program multiplies onto the dirt, by a weight painted per vertex (the vertex colour's red byte, 0 .. 1) and through
// the material's own texture coordinates (uv0, not the planar ones of the other layers):
//   the lanes (HP_TrackRutsA ...)       UI_Indoor_Ruts01, one strip along the whole lap fetched at (1.5 u, v) (2 u or 3 u on some levels),
//                                       colour x lerp(1, tex, weight): the fake ruts in the corners and between the jumps
//   the jump sides (HP_DirtSidesA ...)  Stadium_Side_Dirt, colour x lerp(1, tex^3, weight): the clumpy dirt on the sides of the jumps
// (read from the SharedPixelShader programs of the disc, see LEVELS: the last instructions are  mad r1, (variant x tex) - base, weight, base.)
// The Reflex height-field terrain has neither vertex colours nor per-material texture coordinates, so the converter bakes both onto the
// height grid (1024 x 1024 nodes, 1 ft) and the Open Reflex client multiplies the overlay onto the terrain's detail (ReflexTerrain.shader,
// "UNTAMED GROUND OVERLAY"). The track package gets five more textures, named after the terrain's detail mask <M>:
//   <M>_UxOvU, <M>_UxOvV   R32F: the overlay texture coordinate at every grid node (Untamed's uv0, D3D v down), filled outward from the
//                          nearest painted node
//   <M>_UxOvW              R32F: the weight; > 0 = layer A (the ruts), < 0 = layer B (the sides); 0 where the coordinates jump (the lap's
//                          seam, a chart border)
//   <M>_UxOvA, <M>_UxOvB   DXT1: the two overlay textures as the client multiplies them (gain and power applied)
// A client without the overlay ignores them. The far ground (the TopDown map) takes the overlays' mean colour by the same weight.
//
// The nationals and the outdoor freestyle worlds (UxBuildTrack/7; core/plan/UNTAMED_NATIONALS.md "Softness and the ground overlay"). Every
// world's terrain has its own pixel programs. Each track material's program was reduced to its final colour (light x albedo + specular)
// and the part its own textures and the vertex colour play in it:
//   a multiply (WORLDS, as a stadium's)   Sutherlin Valley, Greenfield, Kittery Point (the ruts' strip darkening the lit dirt), Split
//                                         Oak (its jump-side dirt; the lap's ruts are a normal map only), Copper Valley Freestyle
//   a paint mode (Paint, "THE PAINT MODES") Del Sol, Pine Lakes, Clearwater, Crawley Creek, Copper Valley, Lakewood: the albedo lerped toward a
//                                         colour of the material's own; the client has one case per world
//   nothing                               Del Sol Freestyle (WORLDS_WITHOUT: the painted material does not reach its square)
// A paint world's package carries <M>_UxOvU / V / W (the coordinates unscaled) and <M>_UxOvP (R32F 4 x 4: the mode, a colour), with
// <M>_UxOvC / _UxOvM (the material's own textures as converted) and <M>_UxOvL (a planar texture on the client grid, DXT5) where its
// mode samples them, instead of <M>_UxOvA / B. For every world:
//   the grid     N x N nodes over the heightfield square whatever its size (2 ft a node at 2,048 px, 4 ft at 4,096): texel j's centre is the
//                client's x = -S / 2 + (j + 0.5) S / N, S = the heightfield size - 1 (UxDirtLook.ClientIndex's mapping of the other maps)
//   the frame    the render terrain shifted by the level's crop (UxNational.ShiftCropTerrain), as every other stage reads it
//   the ground   a node keeps its weight only where the terrain stage's own material grid (nat_ground/mat.npy: the material the
//                heightfield shows) names the layer's material at the node's heightfield sample: no ruts under a rock part or a deck, on
//                the backdrop, or where another material lies on top; and none on the bump eraser's samples (--hf-under-parts erase)
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxGroundOverlay
    {
        public const string TOOL = "ux_groundoverlay/1";
        /// The grid: the height field's own nodes (node (r, c): x = c - 511.5, z = 511.5 - r).
        public const int N = UxCommon.HF_SIZE;
        /// A coordinate step above this between two neighbouring nodes is a seam (a painted lane moves 0.02 .. 0.15 per ft).
        public const double SEAM_STEP = 0.35;
        public static readonly string[] CHOICES = { "auto", "none" };

        /// One terrain material that carries an overlay: slot 0 = A (the ruts), 1 = B (the sides); uScale: the factor its pixel program
        /// puts on the u coordinate before the fetch.
        public sealed class Layer
        {
            public readonly string material; public readonly int slot; public readonly double uScale, vScale;
            /// The vertex colour lane that is the weight: 0 red (every stadium), 1 green, 2 blue, 3 none (the weight is 1 on the material).
            public readonly int lane;
            public Layer(string material, int slot, double uScale, double vScale = 1.0, int lane = 0) { this.material = material; this.slot = slot; this.uScale = uScale; this.vScale = vScale; this.lane = lane; }
        }
        /// One overlay texture of a level: colour x lerp(1, gain x tex ^ power, weight). A null Tex = the level has no such layer.
        /// dark > 0 (a national's parallax ruts): the multiplier is the grey 1 - dark x the texture's green lane instead (Untamed:
        /// colour x (1 - dark x green x weight), or the lerp of the colour to a near-black constant by that amount).
        public sealed class Tex
        {
            public readonly string texture; public readonly int power; public readonly double gain, dark;
            /// With dark: the multiplier is 1 - dark x (1 - green) (Copper Valley Freestyle's CR_Masks).
            public readonly bool invert;
            public Tex(string texture, int power = 1, double gain = 1.0, double dark = 0.0, bool invert = false) { this.texture = texture; this.power = power; this.gain = gain; this.dark = dark; this.invert = invert; }
        }
        public sealed class Level
        {
            public readonly Tex a, b; public readonly Layer[] layers;
            /// A world whose track material paints by another form than the multiply (PAINT below), or null.
            public readonly Paint paint;
            public Level(Tex a, Tex b, params Layer[] layers) { this.a = a; this.b = b; this.layers = layers; }
            public Level(Paint paint, Layer layer) { this.paint = paint; layers = new[] { layer }; }
        }
        const string RUTS = "UI_Indoor_Ruts01", SIDE = "Stadium_Side_Dirt";
        static Layer A(string material, double uScale = 1.5) => new Layer(material, 0, uScale);
        static Layer B(string material, double uScale = 1.0) => new Layer(material, 1, uScale);
        static readonly Tex RutsTex = new Tex(RUTS), SideTex = new Tex(SIDE, 3);
        /// The levels, as their terrain materials' SharedPixelShader programs were read (each ends  mad r, (variant x tex ^ p) - base,
        /// weight, base  or the same with the lit colour on both sides; the weight is the raw vertex colour lane; the ruts are fetched at
        /// (uScale x u, v), the side dirt at uv0 unless noted). Not carried: the EnduroCross arenas' rocks / logs (ordinary textured
        /// surfaces tinted by the vertex colour) and Lincoln's tarp (a colour replacement, not a multiply).
        static readonly Dictionary<string, Level> LEVELS = new Dictionary<string, Level>(StringComparer.Ordinal)
        {
            { "BridgePort_STADIUM", new Level(RutsTex, SideTex, A("Bridgeport_Track_In"), A("Bridgeport_Track_Funnel"), A("Bridgeport_Track_Over"), B("Bridgeport_Track_Sides")) },
            { "Capital_City_STADIUM", new Level(RutsTex, SideTex, A("CC_TrackRutsA", 2), B("CC_DirtSidesB")) },
            { "Columbus_STADIUM", new Level(RutsTex, SideTex, A("Columbus_Track_In"), B("Columbus_Track_Side")) },
            { "Denton_STADIUM", new Level(RutsTex, SideTex, A("Denton_SXIn", 2), B("Denton_SXSide")) },
            { "Dyson_STADIUM", new Level(RutsTex, new Tex(SIDE, 2), A("DysonMM_TIn", 3), A("DysonMM_Tover", 3), A("DysonMM_Under", 3), B("DysonMM_TSide", 1.5)) },
            { "Edgewater_STADIUM", new Level(RutsTex, SideTex, A("Edgewater_TRuts"), B("Edgewater_TSides", 2)) },
            { "Fairview_STADIUM", new Level(new Tex(RUTS, 1, 1.788236), null, A("Fairview_Ruts")) },
            { "Foothills_STADIUM", new Level(RutsTex, SideTex, A("Foothills_SXIn"), B("Foothills_SXSide")) },
            { "HarrisPark_STADIUM", new Level(RutsTex, SideTex, A("HP_TrackRutsA"), B("HP_DirtSidesA")) },
            { "Jefferson_STADIUM", new Level(RutsTex, null, A("Jefferson_SXIn", 2), A("Jefferson_SXOver", 2)) },
            { "Lincoln_STADIUM", new Level(new Tex(RUTS, 1, 1.788236), null, A("Lincoln_Ruts")) },
            { "Norton_STADIUM", new Level(RutsTex, SideTex, A("Norton_SXIn"), B("Norton_SXSides")) },
            { "RBWCenter_STADIUM", new Level(RutsTex, SideTex, A("RBW_Ruts"), B("RBW_DirtSide")) },
            { "Southbend_STADIUM", new Level(RutsTex, SideTex, A("SouthbendFMX_TIn"), B("SouthbendFMX_TSide")) },
            { "THQSpectrum_STADIUM", new Level(RutsTex, SideTex, A("THQSpectrumFMX_TIn"), B("THQSpectrumFMX_TSide")) },
            { "WestLake_STADIUM", new Level(RutsTex, SideTex, A("WestLArena_Ruts"), B("Westlake_Dirt_Sides")) },
            { "WestStone_STADIUM", new Level(RutsTex, SideTex, A("Weststone_SXIn"), B("Weststone_SXSide")) },
            { "Wilford_STADIUM", new Level(RutsTex, SideTex, A("Wilford_Track_In", 2), A("Wilford_Track_InOVER", 2), B("Wilford_Track_Sides")) },
        };
        /// THE PAINT MODES (UxBuildTrack/7, round 2). A national's track material mostly does not multiply a texture onto the dirt: it lerps the
        /// albedo toward a colour of its own. The client draws these on the terrain's near albedo (ReflexTerrain.shader "UNTAMED GROUND PAINT"),
        /// one case per world, written from that world's SharedPixelShader as tests' sym.py reduced it (the final colour before the fog, as
        /// light x albedo + specular; a = the albedo below the paint, w = the vertex colour lane baked per node, uv = uv0, d = the distance):
        ///   1 Del Sol       DS_Nat01       a' = lerp(a, lerp(lerp(a, k, 0.25), C(2 u, v), 1 - L.r), M(2.5 u, 0.5 v).g x w)
        ///                                  C DS_Ruts01, M GF_Ruts01_Parallax, L.r DS_HiResMask01.r (planar), k (0.757, 0.671, 0.549)
        ///   2 Pine Lakes    PL_Ruts01      a' = lerp(a, lerp(lerp(a, k, 0.6), C(6 u, 6 v), 0.3 x fade(d, 600)), w)
        ///                                  C PL_Ruts01, k (0.078, 0.071, 0.055)
        ///   3 Clearwater    CW_National    a' = lerp(a, L.rgb x (1 - 0.5 x M(uv).g x L.a) x k, M(uv).r x w)        w: the green lane
        ///                                  M CW_Nat_parallax, L.rgb CW_Nat_Base and L.a CW_Nat_parallax.b through uv1 (one map of the whole
        ///                                  track, baked planar), k the mean of SO_Dirt01 (Untamed: SO_Dirt01 planar x 150, a grain)
        ///   4 Crawley Creek CRAW_SMDirt01  a' = lerp(a, k, w) x lerp(1, C(3 u, 3 v), 0.7 w)                         w: the blue lane
        ///                                  C CRAW_Dirt03, k (0.129, 0.102, 0.086)
        ///   5 Copper Valley CR_Nat         a' = lerp(a, lerp(lerp(lerp(a, k, 0.2), C(4 u, 3 v), 0.5 x fade(d, 200)), 0.75 C(4 u, 3 v),
        ///                                  (C(2 u, 1.6 v).a + C(3 u, 2 v).a) x L.b), L.r)                           no vertex weight
        ///                                  C CR_Nat_Loose_Color, L CR_Nat_Mask through uv1 (baked planar), k (0.635, 0.537, 0.435)
        ///   6 Lakewood      LW_NatRuts01   a' = lerp(a, X(a), M(3 u, 0.75 v).g x w x fade(d, 1200)),
        ///                                  X(a) = 2 (sat(p) (p - 2 p D + D + e) + p D), p = 0.75 a, D (0.486, 0.471, 0.439), e (-0.014, -0.029, -0.061)
        ///                                  M LW_NatRuts01 (Untamed's D is LW_Dirt01 planar x 250 around that value: the grain is left out)
        /// fade(d, r) = 1 - s s (3 - 2 s), s = sat(min(d, r) / r). Not carried by any: the rut normal maps and the specular terms, Del
        /// Sol's and Copper Valley's view-dependent sheen (Black2white lookups of N.V).
        public sealed class Paint
        {
            public readonly int mode; public readonly string texC, texM, planar; public readonly double[] k;
            /// planar: null, "mask" (the terrain stage's mask texture on the client grid, its rgb) or "uv1:<rgb texture>[:<alpha texture>.<lane>]"
            /// (the textures through the material's second coordinate set, rastered onto the client grid).
            public Paint(int mode, string texC, string texM, string planar, double[] k) { this.mode = mode; this.texC = texC; this.texM = texM; this.planar = planar; this.k = k; }
        }
        const string PARALLAX = "GF_Ruts01_Parallax";
        /// The nationals and outdoor freestyle worlds (by disc level: a B line and a freestyle world read their A row's terrain), as their
        /// track materials' SharedPixelShader programs were read off the disc (the vertex colour is o5 / the uv0 pair o6 of the material's
        /// vertex program; the weight is the colour's red lane as on the stadiums):
        ///   Sutherlin_Valley_WORLD  SV_Nat01    albedo = lerp(albedo, (0.039, 0.035, 0.027), 0.75 x GF_Ruts01_Parallax.g(2 u, 0.5 v) x weight)
        ///   Greenfield_WORLD        GF_NatRuts  albedo = albedo x (1 - 0.4 x GF_Ruts01_Parallax.g(2 u, 0.25 v) x weight)
        /// Not carried from them: the rut normal map (lighting), Sutherlin's second darkening by the planar SV_HiResMask01 green x weight.
        static readonly Dictionary<string, Level> WORLDS = new Dictionary<string, Level>(StringComparer.Ordinal)
        {
            { "Sutherlin_Valley_WORLD", new Level(new Tex(PARALLAX, 1, 1.0, 0.75), null, new Layer("SV_Nat01", 0, 2, 0.5)) },
            { "Greenfield_WORLD", new Level(new Tex(PARALLAX, 1, 1.0, 0.4), null, new Layer("GF_NatRuts", 0, 2, 0.25)) },
            // round 2 (the programs read as the final colour, not the albedo alone):
            //   Kittery_Point_WORLD  KP_Ruts01    colour = (1 - 0.431372 x KP_Ruts01.g(u, 0.25 v) x weight) x light x albedo + specular
            //   Split_Oak_WORLD      SO_SideDirt  colour = lerp(1, 1.4 x SO_SideDirt(u, v), weight) x light x albedo   (SO_Ruts01: a normal map only)
            { "Kittery_Point_WORLD", new Level(new Tex("KP_Ruts01", 1, 1.0, 0.431372), null, new Layer("KP_Ruts01", 0, 1, 0.25)) },
            { "Split_Oak_WORLD", new Level(new Tex("SO_SideDirt", 1, 1.4), null, new Layer("SO_SideDirt", 0, 1, 1)) },
            { "DelSol_World", new Level(new Paint(1, "DS_Ruts01", PARALLAX, "mask", new[] { 0.756863, 0.670588, 0.54902 }), new Layer("DS_Nat01", 0, 1, 1)) },
            { "PineLakes_WORLD", new Level(new Paint(2, "PL_Ruts01", null, null, new[] { 0.078431, 0.070588, 0.054902 }), new Layer("PL_Ruts01", 0, 1, 1)) },
            { "Clearwater_WORLD", new Level(new Paint(3, null, "CW_Nat_parallax", "uv1:CW_Nat_Base:CW_Nat_parallax.b", null), new Layer("CW_National", 0, 1, 1, 1)) },
            { "Crawley_Creek_WORLD", new Level(new Paint(4, "CRAW_Dirt03", null, null, new[] { 0.129412, 0.101961, 0.086275 }), new Layer("CRAW_SMDirt01", 0, 1, 1, 2)) },
            { "CoyoteRidge_WORLD", new Level(new Paint(5, "CR_Nat_Loose_Color", null, "uv1:CR_Nat_Mask", new[] { 0.635294, 0.537255, 0.435294 }), new Layer("CR_Nat", 0, 1, 1, 3)) },
            { "Lakewood_WORLD", new Level(new Paint(6, null, "LW_NatRuts01", null, null), new Layer("LW_NatRuts01", 0, 1, 1)) },
            // the loading compound (a 2,048 ft grid as a national's; no material grid: the highest surface decides, as on a stadium):
            //   UI_Indoor  UI_Indoor_Ruts  colour = lerp(1, UI_Ruts(3 u, v), weight) x light x albedo   (the stadiums' form, its own strip)
            { "UI_Indoor", new Level(new Tex("UI_Ruts"), null, new Layer("UI_Indoor_Ruts", 0, 3, 1)) },
        };
        /// The compound's terrain materials that do not rut (UxBuildTrack.CompoundSoftness): its concrete pad, the supermoto strip painted
        /// on it, and the rock and log parts ridden on their own collision.
        public static readonly string[] COMPOUND_HARD = { "UI_Indoor_Concrete", "UI_Indoor_SM_Tracks", "UI_Indoor_Rocks", "UI_Indoor_Logs", "UI_Indoor_LogEnds" };

        /// The index of the highest terrain material over every texel centre of an n x n picture of the heightfield square (the client's
        /// texel centres, x = -S / 2 + (j + 0.5) S / n; row 0 = +z), -1 where the terrain has no surface.
        public static short[] TopMaterial(UxTerrainMesh terrain, double S, int n, CancellationToken cancel = default)
        {
            var o = new short[n * n]; var top = new double[n * n];
            for (int i = 0; i < o.Length; i++) { o[i] = -1; top[i] = double.NegativeInfinity; }
            double gs = n / S, gh = S / 2;
            for (int k = 0; k < terrain.materials.Count; k++)
            {
                cancel.ThrowIfCancellationRequested();
                var m = terrain.materials[k]; var P = m.pos; var T = m.tris;
                for (int t = 0; t + 2 < T.Length; t += 3)
                {
                    int a = T[t], b = T[t + 1], c = T[t + 2];
                    double ax = (P[3 * a] + gh) * gs - 0.5, az = (gh - P[3 * a + 2]) * gs - 0.5, bx = (P[3 * b] + gh) * gs - 0.5, bz = (gh - P[3 * b + 2]) * gs - 0.5;
                    double cx = (P[3 * c] + gh) * gs - 0.5, cz = (gh - P[3 * c + 2]) * gs - 0.5;
                    double den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                    if (Math.Abs(den) < 1e-12) continue;
                    int c0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 1e-6)), c1 = Math.Min(n - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) + 1e-6));
                    int r0 = Math.Max(0, (int)Math.Ceiling(Math.Min(az, Math.Min(bz, cz)) - 1e-6)), r1 = Math.Min(n - 1, (int)Math.Floor(Math.Max(az, Math.Max(bz, cz)) + 1e-6));
                    for (int r = r0; r <= r1; r++)
                        for (int col = c0; col <= c1; col++)
                        {
                            double l0 = ((bz - cz) * (col - cx) + (cx - bx) * (r - cz)) / den, l1 = ((cz - az) * (col - cx) + (ax - cx) * (r - cz)) / den, l2 = 1 - l0 - l1;
                            if (l0 < -1e-6 || l1 < -1e-6 || l2 < -1e-6) continue;
                            double y = l0 * P[3 * a + 1] + l1 * P[3 * b + 1] + l2 * P[3 * c + 1];
                            int i = r * n + col;
                            if (y > top[i]) { top[i] = y; o[i] = (short)k; }
                        }
                }
            }
            return o;
        }
        /// The rows by level key, looked up before the disc's (a freestyle world whose square holds another material than its national's):
        ///   coyoteridge-fmx  CR_Freestyle  colour = (1 - 0.396078 x (1 - CR_Masks.g(u, v)) x weight) x light x albedo
        ///   delsol-fmx       no row: DS_Nat01 does not reach the square (DS_Base, DS_Rock03, DS_DirtRoad01 only)
        static readonly Dictionary<string, Level> WORLD_KEYS = new Dictionary<string, Level>(StringComparer.Ordinal)
        {
            { "coyoteridge-fmx", new Level(new Tex("CR_Masks", 1, 1.0, 0.396078, true), null, new Layer("CR_Freestyle", 0, 1, 1)) },
            { "delsol-fmx", null },
        };
        /// The tracks without a row and why (by level key; tests/untamed_convert/check prints it).
        public static readonly Dictionary<string, string> WORLDS_WITHOUT = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "delsol-fmx", "DS_Nat01 (Del Sol's painted track material) does not reach the freestyle square: its ground is DS_Base, DS_Rock03 (a rock replacement by the green lane, drawn by the rock layer) and DS_DirtRoad01" },
        };
        /// What a listed world's row leaves out (the check prints it beside the overlay's numbers).
        public static readonly Dictionary<string, string> WORLDS_PARTIAL = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Crawley_Creek_WORLD", "the ruts themselves are a normal map (UI_Indoor_Ruts01_Norm): only the track's dark dirt and its CRAW_Dirt03 grain are colour" },
            { "Split_Oak_WORLD", "SO_Ruts01 (the lap's ruts) is a normal map only (SO_Ruts01_Norm): only the jump-side dirt (SO_SideDirt) is colour" },
            { "Sutherlin_Valley_WORLD", "the second darkening by the planar SV_HiResMask01 green x weight is not carried (the look as approved)" },
        };
        /// A world's row of WORLDS by disc level (the free ride track paint reads its national's materials: UxPartLook.TrackRules), or null.
        public static Level WorldRow(string disc) => disc != null && WORLDS.TryGetValue(disc, out var l) ? l : null;
        public static Level For(UxLevelRow lv) =>
            UxCommon.IsFrWorld(lv) ? null :      // a free ride world: none (its ground is the mesh, the heightfield a token or a course at 2 ft; Build's grid is a national's 1 ft frame)
            UxAuthored.IsOpenRun(lv) ? null :    // an authored open run: none (its heightfield is a free ride world's 2 ft grid: Build would paint the national's course at twice its place)
            LEVELS.TryGetValue(lv.disc, out var l) ? l : WORLD_KEYS.TryGetValue(UxCommon.LevelKey(lv), out l) ? l : WORLDS.TryGetValue(lv.disc, out l) ? l : null;

        /// A national's frame and ground for Build: S = the heightfield size - 1; mat (size x size, the terrain stage's material index per
        /// heightfield sample, row 0 = +z) with its names; erased (size x size, the bump eraser's samples) or null.
        public sealed class Ground
        {
            public double S; public int size; public short[] mat; public string[] matNames; public bool[] erased;
            /// The terrain stage's mask texture on the client grid (UxDirtLook.G x G x 3, 0 .. 1; UxNatGroundMaps.maskClient) and its name, for
            /// a paint whose planar source is "mask"; null otherwise.
            public float[] maskClient; public string maskTexture;
        }

        public sealed class Result
        {
            /// N x N, row 0 = +z (the height map's order).
            public float[] u, v, w;
            /// The two overlay textures (PC DXT1 with mips) and their mean colours (0 .. 1).
            public byte[] texA, texB; public double[] meanA, meanB;
            public JObj rec;
            /// A paint world (Level.paint): the parameters (16 floats: the mode, k rgb), its textures (C, M: the converted Untamed textures as
            /// they are; L: the planar one, DXT5 on the client grid; null = none), and what the far ground needs.
            public float[] p; public byte[] texC, texM, texL; public Paint paint; public double[] meanC, meanM; public byte[] planarPx;
            public static string NameP(string mask) => mask + "_UxOvP";
            public static string NameC(string mask) => mask + "_UxOvC";
            public static string NameM(string mask) => mask + "_UxOvM";
            public static string NameL(string mask) => mask + "_UxOvL";
            public static string NameU(string mask) => mask + "_UxOvU";
            public static string NameV(string mask) => mask + "_UxOvV";
            public static string NameW(string mask) => mask + "_UxOvW";
            public static string NameA(string mask) => mask + "_UxOvA";
            public static string NameB(string mask) => mask + "_UxOvB";
        }

        /// terrain: the level's terrain mesh; materials: its material names in order; readTexture(name): the converted (PC) texture bytes.
        /// ground: null on a stadium (the grid is the height field's own nodes), a national's frame and ground otherwise.
        public static Result Build(UxTerrainMesh terrain, IList<string> materials, Level level, Func<string, byte[]> readTexture, Action<string> log = null,
            CancellationToken cancel = default, Ground ground = null)
        {
            UxBin.Require(level != null && (level.a != null || level.paint != null), "ground overlay: the level has no layer A");
            var layers = level.layers;
            UxBin.Require(terrain.materials.Count == materials.Count, "ground overlay: the terrain's material count differs from its list");
            int NN = N * N;
            var chart = new byte[NN]; var top = new double[NN]; var u = new double[NN]; var v = new double[NN]; var wt = new double[NN];
            for (int i = 0; i < NN; i++) top[i] = double.NegativeInfinity;
            var tris = new long[3]; var us = new double[NN]; var vs = ground != null ? new double[NN] : null;
            // grid coordinates of a point: a stadium's nodes are the height samples (x + 511.5, 511.5 - z); a national's are the client's
            // texel centres over its square
            double gs = ground != null ? N / ground.S : 1.0, gh = ground != null ? ground.S / 2 : 0.0;
            for (int k = 0; k < terrain.materials.Count; k++)
            {
                cancel.ThrowIfCancellationRequested();
                byte role = 0; double uScale = 1, vScale = 1; int lane = 0;
                foreach (var ly in layers) if (ly.material == materials[k]) { role = (byte)(ly.slot + 1); uScale = ly.uScale; vScale = ly.vScale; lane = ly.lane; }
                var m = terrain.materials[k]; var P = m.pos; var T = m.tris;
                for (int t = 0; t + 2 < T.Length; t += 3)
                {
                    int a = T[t], b = T[t + 1], c = T[t + 2];
                    double ax, az, bx, bz, cx, cz;
                    if (ground == null) { ax = P[3 * a] + 511.5; az = 511.5 - P[3 * a + 2]; bx = P[3 * b] + 511.5; bz = 511.5 - P[3 * b + 2]; cx = P[3 * c] + 511.5; cz = 511.5 - P[3 * c + 2]; }
                    else
                    {
                        ax = (P[3 * a] + gh) * gs - 0.5; az = (gh - P[3 * a + 2]) * gs - 0.5; bx = (P[3 * b] + gh) * gs - 0.5; bz = (gh - P[3 * b + 2]) * gs - 0.5;
                        cx = (P[3 * c] + gh) * gs - 0.5; cz = (gh - P[3 * c + 2]) * gs - 0.5;
                    }
                    double den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                    if (Math.Abs(den) < 1e-12) continue;                                   // a vertical or degenerate triangle covers no node
                    int c0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 1e-6)), c1 = Math.Min(N - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) + 1e-6));
                    int r0 = Math.Max(0, (int)Math.Ceiling(Math.Min(az, Math.Min(bz, cz)) - 1e-6)), r1 = Math.Min(N - 1, (int)Math.Floor(Math.Max(az, Math.Max(bz, cz)) + 1e-6));
                    if (c0 > c1 || r0 > r1) continue;
                    tris[role]++;
                    double wa = role != 0 ? ((m.color[a] >> 16) & 255) / 255.0 : 0, wb = role != 0 ? ((m.color[b] >> 16) & 255) / 255.0 : 0, wc = role != 0 ? ((m.color[c] >> 16) & 255) / 255.0 : 0;
                    if (role != 0 && lane != 0)
                    {
                        if (lane == 3) wa = wb = wc = 1.0;
                        else { int sh = lane == 1 ? 8 : 0; wa = ((m.color[a] >> sh) & 255) / 255.0; wb = ((m.color[b] >> sh) & 255) / 255.0; wc = ((m.color[c] >> sh) & 255) / 255.0; }
                    }
                    for (int r = r0; r <= r1; r++)
                        for (int col = c0; col <= c1; col++)
                        {
                            double l0 = ((bz - cz) * (col - cx) + (cx - bx) * (r - cz)) / den, l1 = ((cz - az) * (col - cx) + (ax - cx) * (r - cz)) / den, l2 = 1 - l0 - l1;
                            if (l0 < -1e-6 || l1 < -1e-6 || l2 < -1e-6) continue;
                            double y = l0 * P[3 * a + 1] + l1 * P[3 * b + 1] + l2 * P[3 * c + 1];
                            int i = r * N + col;
                            if (!(y > top[i])) continue;                                    // the highest surface is the one seen (and ridden)
                            top[i] = y; chart[i] = role;
                            if (role == 0) continue;
                            u[i] = l0 * m.uv0[2 * a] + l1 * m.uv0[2 * b] + l2 * m.uv0[2 * c];
                            v[i] = l0 * m.uv0[2 * a + 1] + l1 * m.uv0[2 * b + 1] + l2 * m.uv0[2 * c + 1];
                            wt[i] = l0 * wa + l1 * wb + l2 * wc; us[i] = uScale; if (vs != null) vs[i] = vScale;
                        }
                }
            }
            // ---- a national: the weight only where the heightfield shows the layer's material, and not on the eraser's samples
            long offGround = 0, onEraser = 0;
            if (ground != null && ground.mat != null)      // (mat null: the loading compound, the frame alone; the highest surface decides as on a stadium)
            {
                UxBin.Require(ground.mat.Length == ground.size * ground.size, "ground overlay: the material grid is not size x size");
                var layerOf = new byte[ground.matNames.Length];
                for (int k = 0; k < layerOf.Length; k++) foreach (var ly in layers) if (ly.material == ground.matNames[k]) layerOf[k] = (byte)(ly.slot + 1);
                var hs = new int[N];                                              // the heightfield sample nearest a node (1 ft a sample from -S / 2)
                for (int j = 0; j < N; j++) hs[j] = Math.Min(ground.size - 1, Math.Max(0, (int)Math.Floor((j + 0.5) * ground.S / N + 0.5)));
                for (int r = 0; r < N; r++)
                    for (int c = 0; c < N; c++)
                    {
                        int i = r * N + c; if (chart[i] == 0 || wt[i] == 0) continue;
                        int h = hs[r] * ground.size + hs[c]; short m = ground.mat[h];
                        if (m < 0 || layerOf[m] != chart[i]) { wt[i] = 0; offGround++; }
                        else if (ground.erased != null && ground.erased[h]) { wt[i] = 0; onEraser++; }
                    }
            }
            long nA = 0, nB = 0; double maxA = 0, maxB = 0;
            for (int i = 0; i < NN; i++) { if (chart[i] == 1) { nA++; maxA = Math.Max(maxA, wt[i]); } else if (chart[i] == 2) { nB++; maxB = Math.Max(maxB, wt[i]); } }
            if (nA + nB == 0)
            {
                if (ground != null) { log?.Invoke("ground overlay: the layer's material covers no grid node of this square: none"); return null; }
                throw new UxException("ground overlay: no overlay material covers a grid node");
            }
            // ---- seams: a node whose neighbour belongs to the other layer, or whose coordinates jump to a neighbour of its own layer
            // (a 4,096 px world's nodes are 4 ft apart: twice the step of a 2,048 px world's, whose own stays the stadiums')
            double seamStep = ground != null && ground.S > 3000 ? 2 * SEAM_STEP : SEAM_STEP;
            var seam = new bool[NN]; long nSeam = 0;
            for (int r = 0; r < N; r++)
                for (int c = 0; c < N; c++)
                {
                    int i = r * N + c; if (chart[i] == 0) continue;
                    bool s = false;
                    for (int dr = -1; dr <= 1 && !s; dr++)
                        for (int dc = -1; dc <= 1 && !s; dc++)
                        {
                            int rr = r + dr, cc = c + dc; if ((dr == 0 && dc == 0) || rr < 0 || cc < 0 || rr >= N || cc >= N) continue;
                            int j = rr * N + cc; if (chart[j] == 0) continue;
                            s = chart[j] != chart[i] || Math.Abs(u[j] - u[i]) > seamStep || Math.Abs(v[j] - v[i]) > seamStep;
                        }
                    if (s) { seam[i] = true; nSeam++; }
                }
            // the weight is 0 on a seam node and on its neighbours, half one node further out
            bool[] kill = UxNd.BinaryDilation(seam, N, N, 1), half = UxNd.BinaryDilation(kill, N, N, 1);
            var res = new Result { u = new float[NN], v = new float[NN], w = new float[NN] };
            for (int i = 0; i < NN; i++)
            {
                if (chart[i] == 0) continue;
                // (a paint keeps its weight over a seam: its colour is a lerp, and a gap in it shows more than one node of stretched strip)
                double x = level.paint != null ? wt[i] : kill[i] ? 0.0 : half[i] ? 0.5 * wt[i] : wt[i];
                res.w[i] = (float)(chart[i] == 1 ? x : -x);
            }
            // ---- the coordinates of the unpainted nodes: the nearest painted node's
            cancel.ThrowIfCancellationRequested();
            var unpainted = new bool[NN]; for (int i = 0; i < NN; i++) unpainted[i] = chart[i] == 0;
            UxNd.DistanceTransformEdt(unpainted, N, N, out int[] nr, out int[] nc);
            for (int i = 0; i < NN; i++) { int j = chart[i] != 0 ? i : nr[i] * N + nc[i]; res.u[i] = (float)(u[j] * us[j]); res.v[i] = (float)(vs != null ? v[j] * vs[j] : v[j]); }
            // ---- the two textures
            if (level.paint != null) BuildPaint(res, terrain, materials, level, ground, readTexture, cancel);
            res.texA = Texture(level.a, readTexture, out res.meanA, out int aw, out int ah);
            res.texB = Texture(level.b, readTexture, out res.meanB, out int bw, out int bh);
            string Mats(int slot)
            {
                var n = new List<string>();
                foreach (var ly in layers)
                    if (ly.slot == slot) n.Add(ly.material + " x" + ly.uScale.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + (ly.vScale != 1.0 ? " (v x" + ly.vScale.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")" : ""));
                return string.Join(", ", n);
            }
            JObj L(Tex t, int slot, long nodes, double max, double[] mean, int w, int h, byte[] tex) => new JObj().Set("materials", Mats(slot)).Set("texture", t?.texture).Set("power", (long)(t?.power ?? 0))
                .Set("gain", t?.gain ?? 0.0).Set("nodes", nodes).Set("weight_max", UxNp.PyRound(max, 4)).Set("size", new List<object> { (long)w, (long)h })
                .Set("mean", new List<object> { UxNp.PyRound(mean[0], 4), UxNp.PyRound(mean[1], 4), UxNp.PyRound(mean[2], 4) }).Set("md5", UxBin.Md5(tex));
            res.rec = new JObj().Set("tool", TOOL).Set("grid", (long)N).Set("a", L(level.a, 0, nA, maxA, res.meanA, aw, ah, res.texA)).Set("b", L(level.b, 1, nB, maxB, res.meanB, bw, bh, res.texB))
                .Set("triangles", new List<object> { tris[1], tris[2], tris[0] }).Set("seam_nodes", nSeam).Set("seam_step", seamStep);
            if (ground != null)
            {
                long wA = 0, wB = 0; for (int i = 0; i < NN; i++) { if (res.w[i] > 0) wA++; else if (res.w[i] < 0) wB++; }
                if (level.a != null) { UxJson.Obj(res.rec.Get("a")).Set("dark", level.a.dark); if (level.a.invert) UxJson.Obj(res.rec.Get("a")).Set("invert", true); }
                if (level.paint != null)
                {
                    var pk = new List<object>(); for (int i = 1; i <= 3; i++) pk.Add(UxNp.PyRound(res.p[i], 6));
                    res.rec.Set("paint", new JObj().Set("mode", (long)level.paint.mode).Set("c", level.paint.texC).Set("m", level.paint.texM).Set("planar", level.paint.planar).Set("k", pk)
                        .Set("lane", (long)layers[0].lane).Set("c_md5", res.texC != null ? UxBin.Md5(res.texC) : null).Set("m_md5", res.texM != null ? UxBin.Md5(res.texM) : null)
                        .Set("l_md5", res.texL != null ? UxBin.Md5(res.texL) : null));
                }
                res.rec.Set("ground", new JObj().Set("heightfield", (long)ground.size).Set("node_ft", UxNp.PyRound(ground.S / N, 4)).Set("off_material_nodes", offGround)
                    .Set("eraser_nodes", onEraser).Set("weighted_nodes", new List<object> { wA, wB }));
                log?.Invoke("ground overlay: a national: " + offGround + " nodes where the heightfield does not show the layer's material, " + onEraser + " on the eraser; "
                    + (wA + wB) + " nodes carry a weight");
            }
            log?.Invoke("ground overlay: A " + nA + " nodes (weight max " + UxNp.PyRound(maxA, 3).ToString(System.Globalization.CultureInfo.InvariantCulture) + "), B " + nB
                + " nodes (weight max " + UxNp.PyRound(maxB, 3).ToString(System.Globalization.CultureInfo.InvariantCulture) + "), " + nSeam + " seam nodes");
            return res;
        }

        /// The overlay texture the client multiplies: gain x the Untamed texture's colour ^ power (clamped to 1), DXT1 with mips.
        /// A level without that layer: a white 4 x 4.
        static byte[] Texture(Tex l, Func<string, byte[]> readTexture, out double[] mean, out int w, out int h)
        {
            if (l == null)
            {
                w = h = 4; mean = new[] { 1.0, 1.0, 1.0 };
                var white = new byte[4 * 4 * 3]; for (int i = 0; i < white.Length; i++) white[i] = 255;
                return UxBase.TexBc(new UxImage(white, 4, 4, 3), false);
            }
            var im = UxDirtLook.Decode(readTexture(l.texture));
            w = im.w; h = im.h;
            var lut = new byte[256];
            for (int i = 0; i < 256; i++) { double x = i / 255.0, y = l.gain; for (int p = 0; p < l.power; p++) y *= x; lut[i] = (byte)Math.Min(255.0, Math.Floor(y * 255 + 0.5)); }
            if (l.dark > 0) for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Max(0.0, Math.Floor((1 - l.dark * (l.invert ? 1 - i / 255.0 : i / 255.0)) * 255 + 0.5));
            var px = new byte[im.w * im.h * 3]; long s0 = 0, s1 = 0, s2 = 0;
            for (int i = 0, s = 0, d = 0; i < im.w * im.h; i++, s += im.c, d += 3)
            {
                if (l.dark > 0) { px[d] = px[d + 1] = px[d + 2] = lut[im.data[s + 1]]; }
                else { px[d] = lut[im.data[s]]; px[d + 1] = lut[im.data[s + 1]]; px[d + 2] = lut[im.data[s + 2]]; }
                s0 += px[d]; s1 += px[d + 1]; s2 += px[d + 2];
            }
            double n = 255.0 * im.w * im.h;
            mean = new[] { s0 / n, s1 / n, s2 / n };
            return UxBase.TexBc(new UxImage(px, im.h, im.w, 3), false);
        }

        /// A paint world's parameters and textures (Result.p, texC, texM, texL).
        static void BuildPaint(Result res, UxTerrainMesh terrain, IList<string> materials, Level level, Ground ground, Func<string, byte[]> readTexture, CancellationToken cancel)
        {
            var pt = level.paint; res.paint = pt;
            UxBin.Require(ground != null, "ground overlay: a paint needs a national's ground");
            const int G = UxDirtLook.G;
            double[] k = pt.k;
            if (pt.mode == 3) k = Mean(UxDirtLook.Decode(readTexture("SO_Dirt01")), out _);
            res.p = new float[16]; res.p[0] = pt.mode;
            if (k != null) for (int i = 0; i < 3; i++) res.p[1 + i] = (float)k[i];
            if (pt.texC != null) { res.texC = readTexture(pt.texC); res.meanC = Mean(UxDirtLook.Decode(res.texC), out _); }
            if (pt.texM != null) { res.texM = readTexture(pt.texM); res.meanM = Mean(UxDirtLook.Decode(res.texM), out _); }
            if (pt.planar == null) return;
            var px = new byte[G * G * 4];
            if (pt.planar == "mask")
            {
                UxBin.Require(ground.maskClient != null && ground.maskClient.Length == G * G * 3, "ground overlay: the terrain stage has no mask on the client grid");
                UxBin.Require(string.Equals(ground.maskTexture, "DS_HiResMask01", StringComparison.OrdinalIgnoreCase), "ground overlay: the terrain stage's mask is " + ground.maskTexture + ", not DS_HiResMask01");
                for (int i = 0; i < G * G; i++)
                {
                    for (int c = 0; c < 3; c++) px[4 * i + c] = (byte)Math.Min(255.0, Math.Max(0.0, Math.Floor(ground.maskClient[3 * i + c] * 255 + 0.5)));
                    px[4 * i + 3] = 255;
                }
            }
            else
            {   // "uv1:<rgb>[:<alpha>.<lane>]": the layer material's triangles on the client grid, the textures fetched through uv1
                string[] parts = pt.planar.Split(':');
                var rgb = UxDirtLook.Decode(readTexture(parts[1]));
                UxImage alpha = null; int al = 0;
                if (parts.Length > 2) { string[] an = parts[2].Split('.'); alpha = UxDirtLook.Decode(readTexture(an[0])); al = "rgba".IndexOf(an[1], StringComparison.Ordinal); UxBin.Require(al >= 0 && al < alpha.c, "ground overlay: no lane " + parts[2]); }
                var top = new double[G * G]; for (int i = 0; i < top.Length; i++) top[i] = double.NegativeInfinity;
                double gs = G / ground.S, gh = ground.S / 2;
                for (int km = 0; km < terrain.materials.Count; km++)
                {
                    if (materials[km] != level.layers[0].material) continue;
                    cancel.ThrowIfCancellationRequested();
                    var m = terrain.materials[km]; var P = m.pos; var T = m.tris;
                    for (int t = 0; t + 2 < T.Length; t += 3)
                    {
                        int a = T[t], b = T[t + 1], c = T[t + 2];
                        double ax = (P[3 * a] + gh) * gs - 0.5, az = (gh - P[3 * a + 2]) * gs - 0.5, bx = (P[3 * b] + gh) * gs - 0.5, bz = (gh - P[3 * b + 2]) * gs - 0.5;
                        double cx = (P[3 * c] + gh) * gs - 0.5, cz = (gh - P[3 * c + 2]) * gs - 0.5;
                        double den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                        if (Math.Abs(den) < 1e-12) continue;
                        // one texel past the triangle: the client samples the planar texture bilinearly at the material's edge
                        int c0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))) - 1), c1 = Math.Min(G - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))) + 1);
                        int r0 = Math.Max(0, (int)Math.Floor(Math.Min(az, Math.Min(bz, cz))) - 1), r1 = Math.Min(G - 1, (int)Math.Ceiling(Math.Max(az, Math.Max(bz, cz))) + 1);
                        for (int r = r0; r <= r1; r++)
                            for (int col = c0; col <= c1; col++)
                            {
                                double l0 = ((bz - cz) * (col - cx) + (cx - bx) * (r - cz)) / den, l1 = ((cz - az) * (col - cx) + (ax - cx) * (r - cz)) / den, l2 = 1 - l0 - l1;
                                double inside = Math.Min(l0, Math.Min(l1, l2));
                                if (inside < -0.75) continue;
                                // inside the triangle wins over a neighbour's margin; among those the highest surface
                                double y = l0 * P[3 * a + 1] + l1 * P[3 * b + 1] + l2 * P[3 * c + 1] + (inside < -1e-6 ? -1e6 : 0);
                                int i = r * G + col;
                                if (!(y > top[i])) continue;
                                top[i] = y;
                                double u = l0 * m.uv1[2 * a] + l1 * m.uv1[2 * b] + l2 * m.uv1[2 * c], v = l0 * m.uv1[2 * a + 1] + l1 * m.uv1[2 * b + 1] + l2 * m.uv1[2 * c + 1];
                                Bilinear(rgb, u, v, out double cr, out double cg, out double cb, out _);
                                px[4 * i] = (byte)Math.Floor(cr + 0.5); px[4 * i + 1] = (byte)Math.Floor(cg + 0.5); px[4 * i + 2] = (byte)Math.Floor(cb + 0.5);
                                if (alpha != null)
                                {
                                    Bilinear(alpha, u, v, out double q0, out double q1, out double q2, out double q3);
                                    px[4 * i + 3] = (byte)Math.Floor((al == 0 ? q0 : al == 1 ? q1 : al == 2 ? q2 : q3) + 0.5);
                                }
                                else px[4 * i + 3] = 255;
                            }
                    }
                }
            }
            res.planarPx = px;
            res.texL = UxBase.TexBc(new UxImage(px, G, G, 4), true, true);
        }
        /// The mean colour (0 .. 1) of a decoded texture's first three lanes, and of its fourth (1 without one).
        static double[] Mean(UxImage im, out double alpha)
        {
            long s0 = 0, s1 = 0, s2 = 0, s3 = 0; int n = im.w * im.h;
            for (int i = 0, s = 0; i < n; i++, s += im.c) { s0 += im.data[s]; s1 += im.data[s + 1]; s2 += im.data[s + 2]; if (im.c > 3) s3 += im.data[s + 3]; }
            double d = 255.0 * n; alpha = im.c > 3 ? s3 / d : 1.0;
            return new[] { s0 / d, s1 / d, s2 / d, alpha };
        }
        /// A decoded texture at (u, v), wrapped, bilinear (0 .. 255 a lane; row 0 = v 0).
        static void Bilinear(UxImage im, double u, double v, out double r, out double g, out double b, out double a)
        {
            double x = (u - Math.Floor(u)) * im.w - 0.5, y = (v - Math.Floor(v)) * im.h - 0.5;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); double fx = x - x0, fy = y - y0;
            int xa = ((x0 % im.w) + im.w) % im.w, xb = (xa + 1) % im.w, ya = ((y0 % im.h) + im.h) % im.h, yb = (ya + 1) % im.h;
            double L(int ch)
            {
                if (ch >= im.c) return 255.0;
                double p00 = im.data[(ya * im.w + xa) * im.c + ch], p10 = im.data[(ya * im.w + xb) * im.c + ch], p01 = im.data[(yb * im.w + xa) * im.c + ch], p11 = im.data[(yb * im.w + xb) * im.c + ch];
                return (p00 * (1 - fx) + p10 * fx) * (1 - fy) + (p01 * (1 - fx) + p11 * fx) * fy;
            }
            r = L(0); g = L(1); b = L(2); a = L(3);
        }

        /// A paint world's far ground: the TopDown picture (G x G RGB) through the paint's own form with the textures' mean colours and, where
        /// the form fades with the distance, its far value (Pine Lakes: the strip gone, the dark kept; Lakewood: nothing).
        public static void ApplyTopDownPaint(byte[] topdown, int G, Result r)
        {
            UxBin.Require(topdown.Length == G * G * 3 && G % N == 0 && r.paint != null, "ground overlay: the TopDown picture is not a multiple of the grid");
            int f = G / N; var pt = r.paint; double[] k = { r.p[1], r.p[2], r.p[3] };
            for (int row = 0; row < G; row++)
                for (int col = 0; col < G; col++)
                {
                    double w = r.w[(row / f) * N + col / f];
                    if (!(w > 0)) continue;
                    int p = (row * G + col) * 3, q = (row * G + col) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        double a = topdown[p + c] / 255.0, o = a;
                        switch (pt.mode)
                        {
                            case 1: { double h = r.planarPx[q] / 255.0; double t = (a + (k[c] - a) * 0.25); t += (r.meanC[c] - t) * (1 - h); o = a + (t - a) * Math.Min(1.0, r.meanM[1] * w); break; }
                            case 2: o = a + ((a + (k[c] - a) * 0.6) - a) * w; break;
                            case 3: { double t = r.planarPx[q + c] / 255.0 * (1 - 0.5 * r.meanM[1] * r.planarPx[q + 3] / 255.0) * k[c]; o = a + (t - a) * Math.Min(1.0, r.meanM[0] * w); break; }
                            case 4: o = (a + (k[c] - a) * w) * (1 + (r.meanC[c] - 1) * 0.7 * w); break;
                            case 5: { double sgl = a + (k[c] - a) * 0.2, t = sgl + (0.75 * r.meanC[c] - sgl) * Math.Min(1.0, 2 * r.meanC[3] * r.planarPx[q + 2] / 255.0); o = a + (t - a) * (r.planarPx[q] / 255.0) * w; break; }
                        }
                        topdown[p + c] = (byte)Math.Min(255.0, Math.Max(0.0, Math.Floor(o * 255 + 0.5)));
                    }
                }
        }

        /// The far ground: a G x G RGB TopDown picture (row-major, the client's grid) times each overlay's mean colour by its weight.
        public static void ApplyTopDown(byte[] topdown, int G, Result r)
        {
            UxBin.Require(topdown.Length == G * G * 3 && G % N == 0, "ground overlay: the TopDown picture is not a multiple of the grid");
            int f = G / N;
            for (int row = 0; row < G; row++)
                for (int col = 0; col < G; col++)
                {
                    double w = r.w[(row / f) * N + col / f];
                    if (w == 0) continue;
                    double[] mean = w > 0 ? r.meanA : r.meanB; double a = Math.Abs(w); int p = (row * G + col) * 3;
                    for (int k = 0; k < 3; k++) topdown[p + k] = (byte)Math.Min(255.0, Math.Floor(topdown[p + k] * (1 + (mean[k] - 1) * a) + 0.5));
                }
        }
    }
}
