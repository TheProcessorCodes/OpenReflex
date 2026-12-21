// MX vs ATV Untamed converter, assembly parts: the nationals part of the port of ux_water.py (DESIGN 24.12, 24.18, 24.23, 24.46):
// --ec-water nat, every Untamed WaterSystemRSData of a national as a Reflex water surface beside the course.
//   UxWater.BuildNat(ctx, hf, n, options, log)   build_nat(level, hf, look, reach_ft, clip, dry_course, seeds, far_names, tilt): per Untamed
//                                                surface a PC water asset UXW_<asset> on the Untamed plane (src_shift, + lift, no depth cap),
//                                                its box = the wet cells of the world height (WorldHeights: our HF inside the square, the
//                                                Untamed terrain outside, then the kept far scenery) within reach_ft of the HF square + MARGIN,
//                                                the description map at NAT_CELL_FT (row 0 = -Z; G = valid (wet, dilated 2 cells, cross),
//                                                B = the arena look's shore blend by depth), the arena-look material, a WaterSystemRSData;
//                                                the kit first. Options: clip 'lower' (LowerClip: one owner per point, the lower plane wins),
//                                                dry_course (DryCourseClip: the wet components holding a race-line point stay dry), seeds
//                                                (SeedClip: only the components holding a seed), far (the kept far scenery's ground beyond
//                                                the Untamed terrain), tilt (TiltStrips: a tilted plane cut into flat bands), mask (OwnValid:
//                                                only the wet cells Untamed's own description map marks as water, issue #66)
//   UxWater.WorldHeights / FarSceneryTris / LowerClip / DryCourseClip / SeedClip / TiltStrips / Label8 / CoursePoints   the pieces
//   UxWater.ReadUntamedRiver / WaterRiverPc      --nat-water-river ASSET (issue #65, Split Oak): an Untamed river (a flow map and a description
//                                                that holds heights: its level follows its bed) converted as Untamed has it, not as a plane
// Not ported: --nat-water-clip own (dead: DESIGN 24.20), the 'untamed' look on a national. --nat-water-skip ASSET (issue #59, crawley-fr's
// CRAW_Pond01) leaves a surface out before anything is read of it.
// The player's library must hold the WaterSystemRSData prototype's level (SX_DLC01_FreightYard, DLC): gating is the importer's question.
// Numbers: the far-scenery triangles are g.pos @ M[:3, :3] + M[3, :3] (cblas_dgemm: UxNp.MatMul's chain), lifted; the world heights
// raster the whole shifted Untamed trncol ('max', UxTerrainStage.Raster) + lift - 0.5, the HF bilinear inside the square as the reference
// writes it; ndimage.label 8-connected numbers components by their first cell in raster order. round() of a numpy scalar is np.round,
// of a Python float Python's round (the record's box mixes the two, as the reference's types do).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxWater
    {
        public const double NAT_CELL_FT = 10.0;
        public const int NAT_MAX_CELLS = 1 << 20;
        public const long TILT_ID_BASE = 47_000_000;
        public const double TILT_MAX_DEG = 3.0;
        public const float REFLECTION_SUN = 10.0f;

        /// The --ec-water nat options (build_nat's keywords; the builder's defaults are the reference's).
        public sealed class NatOptions
        {
            public string look = "arena"; public double reachFt = 1500.0; public string clip = "off"; public bool dryCourse;
            /// --nat-water-skip ASSET (repeatable; issue #59): the Untamed water assets left out, or null.
            public string[] skip;
            /// {Untamed water asset: [(x, z)]} in option order (--nat-water-seed ASSET=X,Z), or null.
            public UxOrdered<string, List<(double x, double z)>> seeds;
            /// --nat-water-far on: the kept far-scenery model names (--keep-far-scenery), or null.
            public IList<string> farNames;
            /// --nat-water-tilt ASSET=STEP (strips, TiltStrips) or ASSET=plane (NaN: one tilted surface, TiltSlope), or null.
            public Dictionary<string, double> tilt;
            /// --nat-water-river ASSET (repeatable; issue #65): the Untamed rivers converted with Untamed's own maps, or null.
            public string[] river;
            /// --nat-water-mask ASSET (repeatable; issue #66): the Untamed water assets whose own description map also bounds the water, or null.
            public string[] mask;
        }
        /// The water reflection copy's name of a base cube (water_reflection): UXW_<cube>; on a national a cube named *ReflectionMap (NAT_Bedford's
        /// NAT_BE_A_ReflectionMap, also the bikes' object-shading cube, taken by that name) becomes UXW_<cube minus ReflectionMap>WaterCube.
        public static string ReflectionAssetName(string cube, bool national)
        {
            string name = REFLECTION_PREFIX + cube;
            if (national && name.ToLowerInvariant().EndsWith("reflectionmap", StringComparison.Ordinal)) name = REFLECTION_PREFIX + cube.Substring(0, cube.Length - "ReflectionMap".Length) + "WaterCube";
            return name;
        }
        /// Tests: every WorldHeights grid in call order (H, row-major), when not null.
        public static List<double[]> NatHeightsProbe;

        // ------------------------------------------------------------------------------------------------ world heights
        /// The shifted Untamed trncol of a level (read once per BuildNat call; the whole trncol, not the stage's crop).
        sealed class World
        {
            public double[] V; public int[] F; public int nt; public double lift; public double[] far; public int nfar;
            public double[] hf; public int n;
            /// ft per heightfield sample (UxCommon.HfRes: 1; a free ride world's ground grid 2).
            public double res = 1.0;
            /// A free ride world (UxCommon.IsFrWorld): its ground grid also covers the land past the Untamed world's edge, where it holds a
            /// fill value (the lowest ground), not ground. There the grid is not read: only the far scenery counts, else +inf.
            public bool gridOnTerrain;
        }
        /// far_scenery_tris(lv, names): the (m, 3, 3) world triangles (level frame, + lift) of the kept far-scenery models named (level.json
        /// keep entities whose model is in names, or whose model starts with one of the prefixes), flattened.
        public static double[] FarSceneryTris(UxContext ctx, JObj L, ICollection<string> names = null, string[] prefixes = null, bool lifted = true)
        {
            double lift = L.Get("y_lift") != null ? Num(L.Get("y_lift")) : UxCommon.YLift(ctx.lv);
            var o = new List<double>();
            foreach (object eo in UxJson.Arr(L.Get("entities")))
            {
                var e = UxJson.Obj(eo);
                string nm = (e.Get("model") as JObj)?.Get("name") as string ?? "";
                bool want = names != null ? names.Contains(nm) : StartsWithAny(nm, prefixes);
                if (e.Get("cls") as string != "keep" || !want || !(e.Get("matrix") is List<object> ml) || ml.Count == 0) continue;
                string sa = nm;
                if (e.Get("refs") is List<object> refs)
                    foreach (object ro in refs) { var r = (List<object>)ro; if (r[0] as string == "SurfaceAsset") { sa = (string)r[1]; break; } }
                if (!ctx.disc.HasExtract(sa, "surface")) continue;
                var M = new double[16]; for (int i = 0; i < 16; i++) M[i] = Num(ml[i]);
                var R = new double[9]; for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) R[3 * r + c] = M[4 * r + c];
                foreach (var g in UxMesh.ReadSurface(ctx.disc.ReadExtract(sa, "surface", ctx.cancel)))
                {
                    if (g.pos == null || g.tris == null || g.tris.Length == 0) continue;
                    int nv = g.pos.Length / 3;
                    var P = new double[3 * nv]; for (int i = 0; i < P.Length; i++) P[i] = g.pos[i];
                    double[] W = UxNp.MatMul(P, nv, 3, R, 3);
                    for (int i = 0; i < nv; i++) { W[3 * i] += M[12]; W[3 * i + 1] += M[13]; W[3 * i + 2] += M[14]; if (lifted) W[3 * i + 1] += lift; }
                    foreach (int v in g.tris) { o.Add(W[3 * v]); o.Add(W[3 * v + 1]); o.Add(W[3 * v + 2]); }
                }
            }
            return o.ToArray();
        }
        static bool StartsWithAny(string s, string[] prefixes)
        {
            if (prefixes == null) return false;
            foreach (string p in prefixes) if (s.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }
        static World ReadWorld(UxContext ctx, JObj L, double[] hf, int n, double[] far)
        {
            var t = UxJson.Obj(L.Get("terrain")); var cl = UxJson.Obj(L.Get("closure"));
            var rec = UxJson.Obj(UxJson.Obj(cl.Get("trncol")).Get(UxJson.Str(t.Get("trncol"))) ?? throw new UxException("level.json: no closure record of the trncol"));
            var C = UxTerrain.ReadTrncol(ctx.disc.ReadExtractFile(UxJson.Str(rec.Get("file")), ctx.cancel));
            var (dx, dz) = UxCommon.SrcShift(ctx.lv);
            var V = (double[])C.verts.Clone(); for (int i = 0; i + 2 < V.Length; i += 3) { V[i] += dx; V[i + 2] += dz; }
            return new World { V = V, F = C.tris, nt = C.tris.Length / 3, lift = L.Get("y_lift") != null ? Num(L.Get("y_lift")) : UxCommon.YLift(ctx.lv), far = far, nfar = far == null ? 0 : far.Length / 9, hf = hf, n = n,
                res = UxCommon.HfRes(ctx.lv), gridOnTerrain = UxCommon.IsFrWorld(ctx.lv) };
        }
        /// world_heights(lv, hf, x0, z1, res, nx, nz, drop, far): the ground height (lifted ft) on a grid (row 0 = +Z, x0 / z1 = the outer
        /// edges): our heightfield inside its square (bilinear, w.res ft per sample), the Untamed terrain (+ lift - drop) outside, then the far
        /// scenery; +inf where none. On a free ride world (w.gridOnTerrain) the heightfield is read only where the Untamed terrain is: past
        /// the world's edge its fill value is no ground. X / Z: the cell centres (row-major).
        /// (Until 2026-11-26 the grid was read at 1 ft per sample on every row: on a free ride world's 2 ft ground grid the ground at (x, z)
        /// came from (2x, 2z), and Crawley Creek's creek joined a false ring of water round the middle 4,096 ft. Issue #59.)
        static double[] WorldHeights(World w, double x0, double z1, double res, int nx, int nz, out double[] X, out double[] Z, double drop = 0.5)
        {
            UxTerrainStage.Raster(w.V, w.F, w.nt, x0, z1, res, nz, nx, true, out double[] top, out _);
            var h = new double[nx * nz];
            for (int i = 0; i < h.Length; i++) h[i] = top[i] + w.lift - drop;
            if (w.nfar > 0)
            {
                UxTerrainStage.Raster(w.far, null, w.nfar, x0, z1, res, nz, nx, true, out double[] ftop, out _);
                for (int i = 0; i < h.Length; i++) if (!UxNp.Finite(h[i]) && UxNp.Finite(ftop[i])) h[i] = ftop[i];
            }
            X = new double[nx * nz]; Z = new double[nx * nz];
            int n = w.n; double half = n / 2.0, gres = w.res, edge = half * gres - gres;     // (gres 1: half - 1 and xx + half - 0.5, as before)
            for (int r = 0; r < nz; r++)
            {
                double zz = z1 - (r + 0.5) * res;
                for (int c = 0; c < nx; c++)
                {
                    int i = r * nx + c; double xx = x0 + (c + 0.5) * res;
                    X[i] = xx; Z[i] = zz;
                    if (Math.Abs(xx) <= edge && Math.Abs(zz) <= edge && (!w.gridOnTerrain || UxNp.Finite(top[i])))
                    {
                        double cc = xx / gres + half - 0.5, rr = half - 0.5 - zz / gres;
                        int c0 = (int)Math.Min(Math.Max(Math.Floor(cc), 0), n - 2), r0 = (int)Math.Min(Math.Max(Math.Floor(rr), 0), n - 2);
                        double fc = UxNp.Clip(cc - c0, 0, 1), fr = UxNp.Clip(rr - r0, 0, 1);
                        double[] hf = w.hf;
                        h[i] = (hf[r0 * n + c0] * (1 - fc) + hf[r0 * n + c0 + 1] * fc) * (1 - fr) + (hf[(r0 + 1) * n + c0] * (1 - fc) + hf[(r0 + 1) * n + c0 + 1] * fc) * fr;
                    }
                    if (!UxNp.Finite(h[i])) h[i] = double.PositiveInfinity;
                }
            }
            NatHeightsProbe?.Add((double[])h.Clone());
            return h;
        }
        /// The rows of a (h, w) grid reversed (H[::-1]).
        static T[] FlipRows<T>(T[] a, int h, int w)
        {
            var o = new T[a.Length];
            for (int r = 0; r < h; r++) Array.Copy(a, r * w, o, (h - 1 - r) * w, w);
            return o;
        }

        // ------------------------------------------------------------------------------------------------ tilt strips (Kittery)
        public sealed class Strip { public int k; public string axis; public double b0, b1, wy; public double[] g; }
        /// tilt_strips(m, ex0, ez0, lift, lim, step, uname) (--nat-water-tilt ASSET=STEP, DESIGN 24.46): a plane tilted up to TILT_MAX_DEG with
        /// no yaw and a slope along one world axis cut into flat bands across the slope, each at the tilted plane's height at its centre.
        public static List<Strip> TiltStrips(double[] m, double ex0, double ez0, double lift, double lim, double step, string uname)
        {
            double xa0 = m[0], xa2 = m[2], ya0 = m[4], ya1 = m[5], ya2 = m[6], za0 = m[8], za2 = m[10];
            if (ya1 < Math.Cos(TILT_MAX_DEG * (Math.PI / 180)) || Math.Abs(xa2) > 1e-6 || Math.Abs(za0) > 1e-6)
                throw new UxException("Untamed water " + uname + ": --nat-water-tilt needs a tilt <= " + UxEntities.Py.G(TILT_MAX_DEG) + " deg and no yaw");
            double gx = -ya0 / ya1, gz = -ya2 / ya1;
            bool alongZ = Math.Abs(gz) >= Math.Abs(gx);
            string axis = alongZ ? "z" : "x"; double g = alongZ ? gz : gx, other = alongZ ? gx : gz, c = alongZ ? m[14] : m[12];
            if (Math.Abs(other) > 1e-6 || Math.Abs(g) < 1e-9)
                throw new UxException("Untamed water " + uname + ": --nat-water-tilt needs a slope along one world axis (" + UxEntities.Py.G(gx) + ", " + UxEntities.Py.G(gz) + ")");
            double half = (alongZ ? Math.Abs(za2) * ez0 : Math.Abs(xa0) * ex0) / 2.0;
            double lo = Math.Max(c - half, -lim), hi = Math.Min(c + half, lim);
            double L = Math.Max(NAT_CELL_FT, Math.Ceiling(step / Math.Abs(g) / NAT_CELL_FT) * NAT_CELL_FT);
            int nst = Math.Max(1, (int)Math.Ceiling((hi - lo) / L));
            var o = new List<Strip>();
            for (int k = 0; k < nst; k++)
            {
                double b0 = lo + k * L, b1 = Math.Min(lo + (k + 1) * L, hi);
                o.Add(new Strip { k = k, axis = axis, b0 = b0, b1 = b1, g = new[] { gx, gz }, wy = m[13] + lift + g * ((b0 + b1) / 2.0 - c) });
            }
            return o;
        }

        /// tilt_plane(m, uname) (--nat-water-tilt ASSET=plane, 2026-12-01, Kittery Point Free Ride): the slope (gx, gz: ft of level per ft along
        /// world x / z) of an Untamed plane tilted up to TILT_MAX_DEG, whatever its yaw. The surface is then written as ONE plane with that
        /// slope and no yaw (TiltedMatrix): the Reflex water reads a full surface matrix everywhere (the core's water set intersects the
        /// vertical through a point with the plane through the matrix' position along its second row, world_node_water.c 007e9dc0; the
        /// client draws the clipmap with the whole matrix, OriginalWater gWorld, and brings the camera into its frame, Clipmap.Update), so
        /// Untamed's tilted ocean needs no flat strips. The strips (TiltStrips) stepped 5 ft every 290 ft: the steps showed as terraces with
        /// dark seams and the water stood up to 2.5 ft over Untamed's, overhanging the shores (the owner's report, 2026-12-01).
        public static (double gx, double gz) TiltSlope(double[] m, string uname)
        {
            double xa2 = m[2], ya0 = m[4], ya1 = m[5], ya2 = m[6], za0 = m[8];
            if (ya1 < Math.Cos(TILT_MAX_DEG * (Math.PI / 180)))
                throw new UxException("Untamed water " + uname + ": --nat-water-tilt needs a tilt <= " + UxEntities.Py.G(TILT_MAX_DEG) + " deg");
            return (-ya0 / ya1, -ya2 / ya1);
        }
        /// The un-yawed surface matrix (D3D rows: x axis, the normal, z axis, the position) of a plane with slope (gx, gz) through (cx, wy, cz):
        /// the normal n = (-gx, 1, -gz) / |..|, the x axis world x made perpendicular to n, the z axis x x n. A point of the plane at world
        /// (x, z) has the level wy + gx (x - cx) + gz (z - cz); its local (u, v) are its world offsets to within 1 - cos(tilt) (0.015 % at 1 deg).
        public static double[] TiltedMatrix(double gx, double gz, double cx, double wy, double cz)
        {
            double nl = Math.Sqrt(gx * gx + 1 + gz * gz), nx = -gx / nl, ny = 1 / nl, nz = -gz / nl;
            double ax = 1 - nx * nx, ay = -nx * ny, az = -nx * nz, al = Math.Sqrt(ax * ax + ay * ay + az * az);
            ax /= al; ay /= al; az /= al;
            double zx = ay * nz - az * ny, zy = az * nx - ax * nz, zz = ax * ny - ay * nx;
            return new[] { ax, ay, az, 0, nx, ny, nz, 0, zx, zy, zz, 0, cx, wy, cz, 1.0 };
        }

        // ------------------------------------------------------------------------------------------------ rivers (Split Oak, issue #65)
        /// The two maps of an Untamed (BE) river asset, as a Reflex PC asset stores them (rows without padding, row 0 = the -Z edge,
        /// column 0 = the -X edge of the asset's extents). flow: G16R16F, 4 bytes a texel (the river programs' UV map: R runs along the
        /// stream and grows downstream, G across it). desc: 4 bytes a texel: 0 = the colour blend (0 on Untamed's rivers: the a set),
        /// 1 = valid (the mask, 0 = no water), 2 / 3 = a 16-bit height (hi, lo): the water level there is the plane +
        /// height / 65535 x scale + offset along the plane's normal (the core's rx_world_water_patch_height, the client's
        /// gRiverHeightValue). scaleBits / offsetBits: the two floats as stored. matrix / extentX / extentZ: the asset's plane and size.
        public sealed class UntamedRiver
        {
            public int flowW, flowH, descW, descH; public uint scaleBits, offsetBits; public byte[] flow, desc;
            public double[] matrix = new double[16]; public double extentX, extentZ;
            public double Scale => BitConverter.Int32BitsToSingle((int)scaleBits);
            public double Offset => BitConverter.Int32BitsToSingle((int)offsetBits);
            /// The level offset (ft over the plane) of texel i; NaN where the texel is not valid.
            public double Level(int i) => desc[4 * i + 1] == 0 ? double.NaN : (desc[4 * i + 2] * 256 + desc[4 * i + 3]) / 65535.0 * Scale + Offset;
        }
        /// An Untamed river asset's plane and maps (--nat-water-river). The Xbox asset pads each map row to a multiple of 256 bytes (UxWater.Parse
        /// reads the padded rows since issue #66, but keeps neither the flow map nor the heights' scale and offset: it is not used here). The description's texel bytes are the
        /// PC asset's as they are; a flow texel is one big-endian 32-bit word (G in the high half), so its four bytes are reversed.
        /// Measured on Split Oak (issue #65): read this way the valid texels lie in the brook's channel and its levels follow the bed
        /// (SO_Water01: 304.8 ft where the brook enters at the north-west corner down to 196.7, SO_Water02 on to 176.9 at the south-west
        /// pond; 3.5 ft deep at the median), the flow halves step smoothly from texel to texel (median 0.06 - 0.2), R grows downstream on
        /// both assets (correlation with the level -0.98 / -0.56; stock TRX_LY_River's -0.84) and runs on from one into the other
        /// (-46.6 / -48.8); the 16-bit swap alone would put the across-stream G where R is.
        public static UntamedRiver ReadUntamedRiver(byte[] b, string uname)
        {
            UxBin.Require(b.Length >= 0xe0 && UxBin.U32(b, 0, true) == MAGIC, "Untamed water " + uname + ": not an Untamed (BE) water asset");
            if (UxBin.U32(b, 0xd4, true) == 0 || UxBin.U32(b, 0xd8, true) == 0 || UxBin.U32(b, 0xdc, true) == 0)
                throw new UxException("Untamed water " + uname + ": --nat-water-river needs a flow map and a description that holds heights");
            long Pitch(long w) => (4 * w + 255) / 256 * 256;
            var o = new UntamedRiver();
            for (int i = 0; i < 16; i++) o.matrix[i] = UxBin.F32(b, 0x8c + 4 * i, true);
            o.extentX = UxBin.F32(b, 0xcc, true); o.extentZ = UxBin.F32(b, 0xd0, true);
            long p = 0xe0;
            o.flowW = (int)UxBin.U32(b, (int)p, true); o.flowH = (int)UxBin.U32(b, (int)p + 4, true); p += 8;
            long fp = Pitch(o.flowW);
            UxBin.Require(o.flowW > 0 && o.flowH > 0 && p + fp * o.flowH + 16 <= b.Length, "Untamed water " + uname + ": the flow map runs past the end of the asset");
            o.flow = new byte[4 * o.flowW * o.flowH];
            for (int r = 0; r < o.flowH; r++)
                for (int c = 0; c < o.flowW; c++)
                    for (int k = 0; k < 4; k++) o.flow[4 * (r * o.flowW + c) + k] = b[p + r * fp + 4 * c + (3 - k)];
            p += fp * o.flowH;
            o.descW = (int)UxBin.U32(b, (int)p, true); o.descH = (int)UxBin.U32(b, (int)p + 4, true);
            o.scaleBits = (uint)UxBin.U32(b, (int)p + 8, true); o.offsetBits = (uint)UxBin.U32(b, (int)p + 12, true); p += 16;
            long dp = Pitch(o.descW);
            UxBin.Require(o.descW > 0 && o.descH > 0 && p + dp * o.descH == b.Length, "Untamed water " + uname + ": the description does not end with the asset");
            o.desc = new byte[4 * o.descW * o.descH];
            for (int r = 0; r < o.descH; r++) Buffer.BlockCopy(b, (int)(p + r * dp), o.desc, 4 * r * o.descW, 4 * o.descW);
            return o;
        }
        /// A Reflex PC v5 river asset: WaterPc's header, then the flow map and the description with its heights (the core's water_load
        /// 007f0320: three flags, the flow map's size and texels, the description's size, height scale and offset, its texels as stored).
        public static byte[] WaterRiverPc(double[] matrix, double ex, double ez, UntamedRiver rv)
        {
            var o = new UxWriter(0xf8 + rv.flow.Length + rv.desc.Length);
            o.U32(MAGIC).U32(5).U32(0);
            for (int i = 12; i < 0x8c; i++) o.U8(0xcc);
            foreach (double m in matrix) o.F32((float)m);
            o.F32((float)ex).F32((float)ez).U32(1).U32(1).U32(1);
            o.U32((uint)rv.flowW).U32((uint)rv.flowH).Bytes(rv.flow);
            o.U32((uint)rv.descW).U32((uint)rv.descH).U32(rv.scaleBits).U32(rv.offsetBits).Bytes(rv.desc);
            return o.ToArray();
        }

        // ------------------------------------------------------------------------------------------------ clips
        /// ndimage.label(mask, structure=ones((3, 3))): 8-connected components numbered 1.. by their first cell in raster order; 0 = background.
        public static int[] Label8(bool[] mask, int h, int w, out int count)
        {
            var lab = new int[h * w]; count = 0;
            var stack = new Stack<int>();
            for (int s = 0; s < h * w; s++)
            {
                if (!mask[s] || lab[s] != 0) continue;
                lab[s] = ++count; stack.Push(s);
                while (stack.Count > 0)
                {
                    int p = stack.Pop(), r = p / w, c = p % w;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || rr >= h || cc < 0 || cc >= w) continue;
                            int q = rr * w + cc;
                            if (mask[q] && lab[q] == 0) { lab[q] = count; stack.Push(q); }
                        }
                }
            }
            return lab;
        }
        /// course_points(lv): x / z (level frame) of every TDF node centre and edge point (fields 21 / 22 / 23) of every section of the
        /// level's race line (shifted); a freestyle world also reads its national's race line (its basins stay dry as in the national).
        public static List<(double x, double z)> CoursePoints(UxContext ctx)
        {
            var files = new List<string> { ctx.lv.tdf };
            if (UxCommon.IsFmxWorld(ctx.lv)) files.Add(UxCommon.Level(ctx.lv.disc).tdf);
            var o = new List<(double, double)>();
            foreach (string file in files)
            {
                var sp = UxTdf07.Split(UxNational.ShiftTdf(ctx.disc.ReadTdf(file, ctx.cancel), ctx.lv));
                UxTdf07.Structure(sp.items, out _, out var secs);
                foreach (var sc in secs)
                    foreach (var nd in sc.nodes)
                    {
                        var nf = UxTdf07.NodeDict(nd.GetRange(1, nd.Count - 1));
                        foreach (uint k in new uint[] { 21, 22, 23 })
                            if (nf.TryGetValue(k, out var raw)) { var v = UxTdf07.Vec3(raw); o.Add((v[0], v[2])); }
                    }
            }
            return o;
        }
        /// The cell of a level-frame point on a description grid (cell centres X / Z, row 0 = -Z), as dry_course_clip / seed_clip find it.
        static (long r, long c) CellOf(double x, double z, double[] X, double[] Z, int w)
        {
            double cell = w > 1 ? X[1] - X[0] : NAT_CELL_FT;
            return ((long)Math.Floor((z - (Z[0] - cell / 2)) / cell), (long)Math.Floor((x - (X[0] - cell / 2)) / cell));
        }
        /// dry_course_clip(wet, X, Z, lv) (--nat-water-dry-course, Clearwater): every 8-connected wet component that holds a race-line point
        /// is dropped. -> (wet, record).
        public static (bool[] wet, JObj rec) DryCourseClip(UxContext ctx, bool[] wet, int h, int w, double[] X, double[] Z)
        {
            int[] lab = Label8(wet, h, w, out int n);
            var dropped = new List<object>();
            var rec = new JObj().Set("components", (long)n).Set("dropped", dropped).Set("kept_cells", 0L);
            if (n == 0) return (wet, rec);
            var hits = new List<int>();
            foreach (var (x, z) in CoursePoints(ctx))
            {
                var (r, c) = CellOf(x, z, X, Z, w);
                if (c >= 0 && c < w && r >= 0 && r < h) hits.Add(lab[r * w + c]);
            }
            var hit = new SortedSet<int>(); foreach (int k in hits) if (k > 0) hit.Add(k);
            var o = new bool[wet.Length]; long kept = 0;
            for (int i = 0; i < wet.Length; i++) { o[i] = wet[i] && !hit.Contains(lab[i]); if (o[i]) kept++; }
            foreach (int k in hit)
            {
                long size = 0; foreach (int l in lab) if (l == k) size++;
                long pts = 0; foreach (int l in hits) if (l == k) pts++;
                dropped.Add(new List<object> { (long)k, size, pts });
            }
            rec.Set("kept_cells", kept);
            return (o, rec);
        }
        /// seed_clip(wet, X, Z, pts) (--nat-water-seed, Clearwater): only the 8-connected wet components that hold a seed point. -> (wet, record).
        public static (bool[] wet, JObj rec) SeedClip(bool[] wet, int h, int w, double[] X, double[] Z, List<(double x, double z)> pts)
        {
            int[] lab = Label8(wet, h, w, out int n);
            var keep = new HashSet<int>(); var seeds = new List<object>();
            var rec = new JObj().Set("components", (long)n).Set("seeds", seeds);
            foreach (var (x, z) in pts)
            {
                var (r, c) = CellOf(x, z, X, Z, w);
                int k = r >= 0 && r < h && c >= 0 && c < w ? lab[r * w + c] : 0;
                seeds.Add(new List<object> { x, z, (long)k });
                if (k != 0) keep.Add(k);
            }
            var o = new bool[wet.Length]; long kept = 0, drop = 0;
            for (int i = 0; i < wet.Length; i++) { o[i] = keep.Contains(lab[i]) && wet[i]; if (o[i]) kept++; else if (wet[i]) drop++; }
            rec.Set("kept_cells", kept).Set("dropped_cells", drop);
            return (o, rec);
        }

        /// Whether Untamed's own description map marks the level-frame point (x, z) as water (--nat-water-mask, issue #66): the texel under
        /// the point, G != 0; the map covers the asset's extents (m: its shifted matrix, an upright plane), row 0 at the -Z edge and column 0
        /// at the -X edge; no water outside the extents. "Ground under the plane" alone also floods what stands behind a model: the gorge and
        /// the power plant below Pine Lakes' dam lie up to 259 ft under the reservoir's plane, and the dam is a model, not terrain.
        static bool OwnValid(Asset src, double[] m, double x, double z)
        {
            double u = (x - (m[12] - src.extentX / 2)) / src.extentX * src.descW, v = (z - (m[14] - src.extentZ / 2)) / src.extentZ * src.descH;
            if (!(u >= 0 && v >= 0 && u < src.descW && v < src.descH)) return false;
            return src.desc[4 * ((int)v * src.descW + (int)u) + 1] != 0;
        }

        sealed class Pending
        {
            public JObj e, srec; public string uname; public double wy, ex, ez, cx, cz, x0, z0; public int w, h;
            public double[] Hd, Xd, Zd; public bool[] valid; public long lost;
            public long eid = -1; public string ename, wname, mname;
            public bool xNp = true, zNp = true;                       // the box ends are numpy scalars (np.round) or Python floats (round)
            /// --nat-water-tilt ASSET=plane: the level's slope along world x / z (0, 0: a flat plane at wy); wy is the level at (cx, cz)
            public double gx, gz; public bool tilted;
            public double Level(double x, double z) => tilted ? wy + gx * (x - cx) + gz * (z - cz) : wy;
        }
        /// lower_clip(pending) (--nat-water-clip lower, DESIGN 24.23): on the final (dilated) masks a cell whose centre lies on a valid cell of a
        /// surface with a lower plane (equal planes: the earlier one) is cleared.
        static void LowerClip(List<Pending> pending)
        {
            if (pending.Exists(p => p.tilted)) { LowerClipLevels(pending); return; }
            var order = new List<int>(); for (int i = 0; i < pending.Count; i++) order.Add(i);
            UxNp.StableSort(order, (a, b) => { int c = pending[a].wy.CompareTo(pending[b].wy); return c != 0 ? c : a.CompareTo(b); });
            for (int rank = 0; rank < order.Count; rank++)
            {
                var p = pending[order[rank]];
                long lost = 0;
                for (int j = 0; j < rank; j++)
                {
                    var q = pending[order[j]];
                    for (int i = 0; i < p.valid.Length; i++)
                    {
                        long c = (long)Math.Floor((p.Xd[i] - q.x0) / NAT_CELL_FT), r = (long)Math.Floor((p.Zd[i] - q.z0) / NAT_CELL_FT);
                        bool hit = c >= 0 && c < q.w && r >= 0 && r < q.h && q.valid[r * q.w + c];
                        if (hit && p.valid[i]) { lost++; p.valid[i] = false; }
                    }
                }
                p.lost = lost;
            }
        }
        /// LowerClip with a tilted surface among them (--nat-water-tilt ASSET=plane): no plane is lower everywhere, so the levels are compared
        /// where they meet: in the same order (the levels at the box centres, then the list order), a cell is cleared where a surface met
        /// before it is valid and its level there is lower (equal: the earlier one wins).
        static void LowerClipLevels(List<Pending> pending)
        {
            var order = new List<int>(); for (int i = 0; i < pending.Count; i++) order.Add(i);
            UxNp.StableSort(order, (a, b) => { int c = pending[a].wy.CompareTo(pending[b].wy); return c != 0 ? c : a.CompareTo(b); });
            for (int rank = 0; rank < order.Count; rank++)
            {
                var p = pending[order[rank]];
                long lost = 0;
                for (int j = 0; j < order.Count; j++)
                {
                    if (j == rank) continue;
                    var q = pending[order[j]];
                    for (int i = 0; i < p.valid.Length; i++)
                    {
                        if (!p.valid[i]) continue;
                        long c = (long)Math.Floor((p.Xd[i] - q.x0) / NAT_CELL_FT), r = (long)Math.Floor((p.Zd[i] - q.z0) / NAT_CELL_FT);
                        if (!(c >= 0 && c < q.w && r >= 0 && r < q.h && q.valid[r * q.w + c])) continue;
                        double lp = p.Level(p.Xd[i], p.Zd[i]), lq = q.Level(p.Xd[i], p.Zd[i]);
                        if (lq < lp || (lq == lp && j < rank)) { lost++; p.valid[i] = false; }
                    }
                }
                p.lost = lost;
            }
        }

        // ------------------------------------------------------------------------------------------------ build_nat
        /// build_nat(level, hf, ...) (--ec-water nat, DESIGN 24.12). hf: the N x N height field (float64 values of terrain/hf.npy). Returns the
        /// record, the assets (the kit first, then each surface's water and material) and the entities.
        public static Result BuildNat(UxContext ctx, double[] hf, int n, NatOptions opt, UxPaths paths = null, Action<string> log = null)
        {
            paths = paths ?? new UxPaths();
            var lv = ctx.lv; var stock = ctx.stock;
            if (!UxCommon.IsWorld(lv)) throw new UxException("--ec-water nat is for a national level");
            if (opt.clip != "off" && opt.clip != "lower") throw new UxException("--nat-water-clip " + opt.clip + " is not ported (off | lower)");
            CheckLook(opt.look);
            var L = ctx.work.ReadJsonObj("level.json");
            double lift = L.Get("y_lift") != null ? Num(L.Get("y_lift")) : UxCommon.YLift(lv);
            var ents = new List<JObj>();
            foreach (object eo in UxJson.Arr(L.Get("entities"))) { var e = UxJson.Obj(eo); if (e.Get("type") as string == "WaterSystemRSData") ents.Add(e); }
            var surfaces = new List<object>();
            var rec = new JObj().Set("schema", SCHEMA).Set("option", "nat").Set("cell_ft", NAT_CELL_FT).Set("reach_ft", opt.reachFt).Set("lift", lift).Set("look", opt.look).Set("surfaces", surfaces);
            var res = new Result { record = rec };
            if (ents.Count == 0) { rec.Set("reason", "no Untamed WaterSystemRSData"); return res; }
            double half = UxCommon.HfExtent(lv) / 2.0, lim = half + opt.reachFt;
            rec.Set("clip", opt.clip);
            if (opt.dryCourse) rec.Set("dry_course", true);
            if (opt.seeds != null && opt.seeds.Count > 0)
            {
                var keys = new List<string>(opt.seeds.Keys); keys.Sort(string.CompareOrdinal);
                var sj = new JObj();
                foreach (string k in keys) { var l = new List<object>(); foreach (var (x, z) in opt.seeds[k]) l.Add(new List<object> { x, z }); sj.Set(k, l); }
                rec.Set("seeds", sj);
            }
            double[] far = null;
            if (opt.farNames != null && opt.farNames.Count > 0)
            {
                far = FarSceneryTris(ctx, L, new HashSet<string>(opt.farNames, StringComparer.Ordinal));
                var fn = new List<string>(opt.farNames); fn.Sort(string.CompareOrdinal);
                var fl = new List<object>(); foreach (string s in fn) fl.Add(s);
                rec.Set("far_ground", fl);
            }
            var world = ReadWorld(ctx, L, hf, n, far);
            var pending = new List<Pending>();
            var rivers = new List<(JObj e, string uname, double[] matrix, double ex, double ez, UntamedRiver rv, JObj srec)>();
            if (opt.river != null && opt.river.Length > 0)
            {   // only when given: every other build's record stays as it was
                var rl = new List<object>(); foreach (string s in opt.river) rl.Add(s);
                rec.Set("river", rl);
            }
            int ntilt = 0;
            UxNp.StableSort(ents, (a, b) => UxJson.Int(a.Get("id")).CompareTo(UxJson.Int(b.Get("id"))));
            double[] ident = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
            foreach (var e in ents)
            {
                ctx.cancel.ThrowIfCancellationRequested();
                var props = UxJson.Obj(e.Get("props"));
                string uname = UxJson.Str(UxJson.Get(props, "WaterAsset", "asset"));
                if (opt.skip != null && Array.IndexOf(opt.skip, uname) >= 0)
                {   // --nat-water-skip ASSET (issue #59): this surface is left out
                    surfaces.Add(new JObj().Set("untamed_entity", e.Get("id")).Set("name", e.Get("name")).Set("untamed_asset", uname).Set("skipped", "--nat-water-skip"));
                    continue;
                }
                byte[] raw = ctx.disc.ReadExtract(uname, "water", ctx.cancel);
                if (opt.river != null && Array.IndexOf(opt.river, uname) >= 0)
                {   // --nat-water-river ASSET (issue #65): Untamed's own river, whole: its plane and extents, its flow map and its description
                    // with the heights. No box, no mask of ours and no clip: where its level is under the ground the ground hides it, as in Untamed.
                    var rv = ReadUntamedRiver(raw, uname);
                    double[] rmx = UxCommon.ShiftMatrix(rv.matrix, lv);
                    for (int i = 0; i < 12; i++)
                        if (rmx[5] <= 0 || !(Math.Abs(Math.Abs(rmx[i]) - ident[i]) <= 1e-6)) throw new UxException("Untamed water " + uname + " has a rotated plane");
                    double[] rm = { 1.0, 0, 0, 0, 0, 1.0, 0, 0, 0, 0, 1.0, 0, rmx[12], rmx[13] + lift, rmx[14], 1.0 };
                    rivers.Add((e, uname, rm, rv.extentX, rv.extentZ, rv, new JObj().Set("untamed_entity", e.Get("id")).Set("name", e.Get("name")).Set("untamed_asset", uname)));
                    continue;
                }
                var src = Parse(raw);
                double[] m = UxCommon.ShiftMatrix(src.matrix, lv);
                double ex0 = src.extentX, ez0 = src.extentZ;
                bool rotated = m[5] <= 0;
                for (int i = 0; i < 12; i++) if (!(Math.Abs(Math.Abs(m[i]) - ident[i]) <= 1e-6)) rotated = true;
                var parts = new List<Strip> { null };
                bool tiltPlane = false; double tgx = 0, tgz = 0;
                if (opt.tilt != null && opt.tilt.ContainsKey(uname) && rotated && double.IsNaN(opt.tilt[uname]))
                {   // --nat-water-tilt ASSET=plane: one surface on Untamed's tilted plane (TiltSlope), its extents along the world axes
                    (tgx, tgz) = TiltSlope(m, uname); tiltPlane = true;
                    ex0 = Math.Abs(m[0]) * ex0; ez0 = Math.Abs(m[10]) * ez0;
                }
                else if (opt.tilt != null && opt.tilt.ContainsKey(uname) && rotated)
                {
                    parts = new List<Strip>(TiltStrips(m, ex0, ez0, lift, lim, opt.tilt[uname], uname));
                    ex0 = Math.Abs(m[0]) * ex0; ez0 = Math.Abs(m[10]) * ez0;
                    ntilt++;
                }
                else if (rotated) throw new UxException("Untamed water " + uname + " has a rotated plane");
                bool own = opt.mask != null && Array.IndexOf(opt.mask, uname) >= 0;
                if (own && (rotated || src.desc == null || src.desc_float != 0 || src.descW <= 0 || src.descH <= 0 || src.end != src.size))
                    throw new UxException("Untamed water " + uname + ": --nat-water-mask needs an upright plane and a description map without heights");
                foreach (var part in parts)
                {
                    double bx0 = Math.Max(m[12] - ex0 / 2, -lim), bx1 = Math.Min(m[12] + ex0 / 2, lim);
                    double bz0 = Math.Max(m[14] - ez0 / 2, -lim), bz1 = Math.Min(m[14] + ez0 / 2, lim);
                    if (part != null)
                    {
                        if (part.axis == "z") { bz0 = Math.Max(bz0, part.b0); bz1 = Math.Min(bz1, part.b1); }
                        else { bx0 = Math.Max(bx0, part.b0); bx1 = Math.Min(bx1, part.b1); }
                    }
                    var srec = new JObj().Set("untamed_entity", e.Get("id")).Set("name", e.Get("name")).Set("untamed_asset", uname);
                    if (part != null)
                        srec.Set("strip", (long)part.k).Set("strip_axis", part.axis).Set("band", new List<object> { UxNp.PyRound(part.b0, 3), UxNp.PyRound(part.b1, 3) })
                            .Set("tilt_slope", new List<object> { UxNp.PyRound(part.g[0], 6), UxNp.PyRound(part.g[1], 6) });
                    if (bx1 <= bx0 || bz1 <= bz0)
                    {
                        srec.Set("skipped", "farther than " + UxImaging.PyFixed(opt.reachFt, 0) + " ft from the HF square");
                        surfaces.Add(srec); continue;
                    }
                    double wy = part == null ? m[13] + lift : part.wy;
                    double mx = m[12], mz = m[14];
                    // the level at (x, z): the plane's (a flat plane or a strip: wy)
                    double Lv(double x, double z) => tiltPlane ? m[13] + lift + tgx * (x - mx) + tgz * (z - mz) : wy;
                    int nx = (int)Math.Ceiling((bx1 - bx0) / NAT_CELL_FT), nz = (int)Math.Ceiling((bz1 - bz0) / NAT_CELL_FT);
                    double[] H = WorldHeights(world, bx0, bz1, NAT_CELL_FT, nx, nz, out double[] Xb, out double[] Zb);
                    int rmin = int.MaxValue, rmax = -1, cmin = int.MaxValue, cmax = -1;
                    for (int r = 0; r < nz; r++)
                        for (int c = 0; c < nx; c++)
                            if (H[r * nx + c] < Lv(Xb[r * nx + c], Zb[r * nx + c]) && (!own || OwnValid(src, m, Xb[r * nx + c], Zb[r * nx + c]))) { rmin = Math.Min(rmin, r); rmax = Math.Max(rmax, r); cmin = Math.Min(cmin, c); cmax = Math.Max(cmax, c); }
                    if (rmax < 0) { srec.Set("skipped", own ? "no ground under the plane where Untamed has water" : "no ground under the plane"); surfaces.Add(srec); continue; }
                    double x0 = bx0 + cmin * NAT_CELL_FT - MARGIN, x1 = bx0 + (cmax + 1) * NAT_CELL_FT + MARGIN;
                    double z1 = bz1 - rmin * NAT_CELL_FT + MARGIN, z0 = bz1 - (rmax + 1) * NAT_CELL_FT - MARGIN;
                    var p = new Pending { e = e, uname = uname, srec = srec, wy = wy };
                    if (tiltPlane)
                    {
                        p.tilted = true; p.gx = tgx; p.gz = tgz;
                        srec.Set("tilt_plane", new List<object> { UxNp.PyRound(tgx, 6), UxNp.PyRound(tgz, 6) });
                    }
                    if (part != null)
                    {
                        if (part.axis == "z") { z0 = bz0; z1 = bz1; p.zNp = false; } else { x0 = bx0; x1 = bx1; p.xNp = false; }
                    }
                    int w = (int)Math.Ceiling((x1 - x0) / NAT_CELL_FT), h = (int)Math.Ceiling((z1 - z0) / NAT_CELL_FT);
                    if ((long)w * h > NAT_MAX_CELLS) throw new UxException(uname + ": " + w + " x " + h + " description cells > " + NAT_MAX_CELLS);
                    double ex = w * NAT_CELL_FT, ez = h * NAT_CELL_FT;
                    double cx = x0 + ex / 2, cz = z0 + ez / 2;
                    // description rows: row 0 = the -Z edge, column 0 = the -X edge (cell centres)
                    double[] Hd = WorldHeights(world, x0, z0 + ez, NAT_CELL_FT, w, h, out double[] Xd, out double[] Zd);
                    Hd = FlipRows(Hd, h, w); Xd = FlipRows(Xd, h, w); Zd = FlipRows(Zd, h, w);
                    var wetd = new bool[w * h]; for (int i = 0; i < wetd.Length; i++) wetd[i] = Hd[i] < Lv(Xd[i], Zd[i]);
                    if (own)
                    {   // --nat-water-mask (issue #66): of the ground under the plane, only where Untamed's own description has water
                        long under = 0, kept = 0, texels = 0; double deep = 0;
                        for (int i = 0; i < wetd.Length; i++)
                        {
                            if (!wetd[i]) continue;
                            under++; wetd[i] = OwnValid(src, m, Xd[i], Zd[i]);
                            if (wetd[i]) { kept++; deep = Math.Max(deep, Lv(Xd[i], Zd[i]) - Hd[i]); }
                        }
                        for (int i = 0; i < src.descW * src.descH; i++) if (src.desc[4 * i + 1] != 0) texels++;
                        srec.Set("untamed_mask", new JObj().Set("texels", new List<object> { (long)src.descW, (long)src.descH }).Set("valid_texels", texels)
                            .Set("under_plane_cells", under).Set("kept_cells", kept).Set("depth_max", UxNp.PyRound(deep, 3)));
                    }
                    if (opt.dryCourse) { var (wd, drec) = DryCourseClip(ctx, wetd, h, w, Xd, Zd); wetd = wd; srec.Set("dry_course", drec); }
                    if (opt.seeds != null && opt.seeds.TryGet(uname, out var spts)) { var (ws, srec2) = SeedClip(wetd, h, w, Xd, Zd, spts); wetd = ws; srec.Set("seeds", srec2); }
                    if (tiltPlane) p.wy = Lv(cx, cz);
                    p.w = w; p.h = h; p.ex = ex; p.ez = ez; p.cx = cx; p.cz = cz; p.x0 = x0; p.z0 = z0; p.Hd = Hd; p.Xd = Xd; p.Zd = Zd;
                    p.valid = UxNd.BinaryDilation(wetd, h, w, DILATE, true);
                    if (part != null)
                    {
                        p.eid = part.k == 0 ? UxJson.Int(e.Get("id")) + UxEntities.ID_OFFSET : TILT_ID_BASE + 1000 * (ntilt - 1) + part.k;
                        p.ename = e.Get("name") + "_s" + part.k.ToString("00"); p.wname = "UXW_" + uname + "_s" + part.k.ToString("00"); p.mname = "UXW_" + uname;
                    }
                    pending.Add(p);
                }
            }
            if (opt.clip == "lower")
            {
                LowerClip(pending);
                var cl = new List<object>(); foreach (var p in pending) cl.Add(new List<object> { p.uname, p.lost });
                rec.Set("clip_lower", cl);
            }
            var assets = new UxAssetMap();
            foreach (var p in pending)
            {
                int w = p.w, h = p.h;
                var tex = new byte[h * w * 4];
                for (int i = 0; i < h * w; i++)
                {
                    tex[4 * i + 1] = p.valid[i] ? (byte)255 : (byte)0;
                    tex[4 * i + 2] = ShoreBlend(UxNp.Finite(p.Hd[i]) ? p.Level(p.Xd[i], p.Zd[i]) - p.Hd[i] : 0.0, opt.look);
                }
                double[] matrix = p.tilted ? TiltedMatrix(p.gx, p.gz, p.cx, p.wy, p.cz) : new[] { 1.0, 0, 0, 0, 0, 1.0, 0, 0, 0, 0, 1.0, 0, p.cx, p.wy, p.cz, 1.0 };
                string wname = p.wname ?? "UXW_" + p.uname, mname = p.mname ?? wname;
                byte[] wdata = WaterPc(matrix, p.ex, p.ez, w, h, tex);
                var chk = Parse(wdata);
                if (chk.end != wdata.Length || chk.descW != w || chk.descH != h) throw new UxException("water asset " + wname + " does not re-read");
                var (mdata, mvals) = Material(stock, UxJson.Obj(p.e.Get("props")), opt.look, null);
                if (!assets.Has(wname, "water")) assets.Set(wname, "water", wdata, paths.Extract(lv, "water/" + p.uname + ".water"), "ux_water.build_nat (Untamed plane, box / mask from our HF + the Untamed terrain)");
                else assets[(wname, "water")] = new UxAsset(wdata, assets.Get(wname, "water").source, assets.Get(wname, "water").origin);
                if (!assets.Has(mname, "material")) assets.Set(mname, "material", mdata, paths.Templates("reflex-lib/materials/Water.material"), "ux_water.material (" + opt.look + " look, Untamed shore colour)");
                else assets[(mname, "material")] = new UxAsset(mdata, assets.Get(mname, "material").source, assets.Get(mname, "material").origin);
                long eid = p.eid >= 0 ? p.eid : UxJson.Int(p.e.Get("id")) + UxEntities.ID_OFFSET;
                res.elems.Add(SetEntity(stock.Prototype("WaterSystemRSData").entity, eid, p.ename ?? p.e.Get("name") as string, matrix, wname, mname));
                long validCells = 0, wetIn = 0; double dmax = double.NegativeInfinity;
                for (int i = 0; i < h * w; i++)
                {
                    if (p.valid[i]) validCells++;
                    double lvi = p.Level(p.Xd[i], p.Zd[i]);
                    if (p.Hd[i] < lvi && Math.Abs(p.Xd[i]) <= half && Math.Abs(p.Zd[i]) <= half) { wetIn++; dmax = Math.Max(dmax, lvi - p.Hd[i]); }
                }
                object R3x(double v, bool np) => np ? UxNp.Round(v, 3) : UxNp.PyRound(v, 3);
                p.srec.Set("entity", eid).Set("asset", wname).Set("material", mname).Set("plane", UxNp.PyRound(p.wy, 4))
                    .Set("box", new List<object> { R3x(p.x0, p.xNp), R3x(p.x0 + p.ex, p.xNp), R3x(p.z0, p.zNp), R3x(p.z0 + p.ez, p.zNp) })
                    .Set("desc", new List<object> { (long)w, (long)h }).Set("valid_cells", validCells).Set("wet_cells_inside_hf", wetIn)
                    .Set("depth_max_inside_hf", wetIn > 0 ? UxNp.PyRound(dmax, 3) : 0.0)
                    .Set("water_md5", UxBin.Md5(wdata)).Set("material_md5", UxBin.Md5(mdata)).Set("material_params", mvals);
                surfaces.Add(p.srec);
            }
            foreach (var (e, uname, rm, ex, ez, rv, srec) in rivers)
            {
                string wname = "UXW_" + uname;
                byte[] wdata = WaterRiverPc(rm, ex, ez, rv);
                var chk = Parse(wdata);
                if (chk.end != wdata.Length || chk.descW != rv.descW || chk.descH != rv.descH) throw new UxException("water asset " + wname + " does not re-read");
                var props = UxJson.Obj(e.Get("props"));
                var (mdata, mvals) = Material(stock, props, opt.look, null);
                double flowRate = props.Get("FlowRate") != null ? Num(props.Get("FlowRate")) : 0.0;
                assets.Set(wname, "water", wdata, paths.Extract(lv, "water/" + uname + ".water"), "ux_water.build_nat (Untamed river: its plane, flow map and description with heights)");
                assets.Set(wname, "material", mdata, paths.Templates("reflex-lib/materials/Water.material"), "ux_water.material (" + opt.look + " look, Untamed shore colour)");
                long eid = UxJson.Int(e.Get("id")) + UxEntities.ID_OFFSET;
                res.elems.Add(SetEntity(stock.Prototype("WaterSystemRSData").entity, eid, e.Get("name") as string, rm, wname, wname, flowRate));
                long valid = 0; double lmin = double.PositiveInfinity, lmax = double.NegativeInfinity;
                for (int i = 0; i < rv.descW * rv.descH; i++)
                {
                    double l = rv.Level(i);
                    if (double.IsNaN(l)) continue;
                    valid++; lmin = Math.Min(lmin, rm[13] + l); lmax = Math.Max(lmax, rm[13] + l);
                }
                srec.Set("entity", eid).Set("asset", wname).Set("material", wname).Set("plane", UxNp.PyRound(rm[13], 4)).Set("river", true)
                    .Set("box", new List<object> { UxNp.PyRound(rm[12] - ex / 2, 3), UxNp.PyRound(rm[12] + ex / 2, 3), UxNp.PyRound(rm[14] - ez / 2, 3), UxNp.PyRound(rm[14] + ez / 2, 3) })
                    .Set("desc", new List<object> { (long)rv.descW, (long)rv.descH }).Set("flow", new List<object> { (long)rv.flowW, (long)rv.flowH })
                    .Set("height_scale", UxNp.PyRound(rv.Scale, 4)).Set("height_offset", UxNp.PyRound(rv.Offset, 4)).Set("flow_rate", flowRate)
                    .Set("valid_cells", valid).Set("levels", valid > 0 ? new List<object> { UxNp.PyRound(lmin, 3), UxNp.PyRound(lmax, 3) } : new List<object>())
                    .Set("water_md5", UxBin.Md5(wdata)).Set("material_md5", UxBin.Md5(mdata)).Set("material_params", mvals);
                surfaces.Add(srec);
            }
            if (res.elems.Count > 0)
            {
                foreach (var key in KIT)
                {
                    byte[] b = stock.Get(key.name, key.type) ?? throw new UxException("stock-lib has no " + key.name + "." + key.type);
                    res.assets.Set(key.name, key.type, b, paths.StockLib(key.name, key.type), "stock " + UxStock.Record(key.name, key.type).source + " (templates/stock-lib, md5 pinned)");
                }
                foreach (var kv in assets) res.assets[kv.Key] = kv.Value;
            }
            var ids = new List<object>(); foreach (object s in surfaces) if (((JObj)s).Has("entity")) ids.Add(((JObj)s).Get("entity"));
            var kl = new List<object>(); if (res.elems.Count > 0) foreach (var k in KIT) kl.Add(k.name + "." + k.type);
            rec.Set("entity_ids", ids).Set("kit", kl).Set("kit_order", "first");
            if (log != null)
            {
                var pl = new List<string>();
                foreach (object s in surfaces)
                {
                    var j = (JObj)s;
                    pl.Add(j.Get("name") + " " + (j.Get("asset") ?? "-") + " plane " + UxImaging.PyFixed(j.Get("plane") is object pv ? UxJson.Num(pv) : 0.0, 2) + " desc " +
                        (j.Get("desc") != null ? UxJson.Dumps(j.Get("desc"), -1) : j.Get("skipped") as string));
                }
                log("national water: " + string.Join("; ", pl));
            }
            return res;
        }

        // ------------------------------------------------------------------------------------------------ the kept water, for the line stage
        /// One surface BuildNat wrote: its plane (lifted ft) and its valid description cells (NAT_CELL_FT square, row 0 at the -Z edge z0,
        /// column 0 at the -X edge x0): where the water is drawn and where the core finds it (the description's G byte), after every clip.
        public sealed class Kept { public string asset; public double plane, x0, z0, cell; public int w, h; public bool[] valid; }
        /// kept_surfaces(result): every surface of a BuildNat result, read back from its record (plane, box) and its written water asset
        /// (UxFrLines.FordDetours, issue #59). Empty for a result with no surface.
        public static List<Kept> KeptSurfaces(Result r)
        {
            var o = new List<Kept>();
            if (r?.record == null || !(r.record.Get("surfaces") is List<object> surfaces)) return o;
            foreach (object so in surfaces)
            {
                var s = UxJson.Obj(so);
                if (!(s.Get("asset") is string an) || !r.assets.Has(an, "water")) continue;
                if (s.Get("river") is bool river && river)
                    // --nat-water-river (issue #65): a texel grid of its own size and a level per texel, which a Kept (a flat plane on
                    // NAT_CELL_FT cells) cannot hold: the ford rules would read it wrong, so a FordWorlds row with a river stops here
                    throw new UxException("UxWater.KeptSurfaces: " + an + " is an Untamed river (--nat-water-river); the ford rules read flat surfaces only");
                var a = Parse(r.assets.Get(an, "water").data);
                if (a.desc == null || a.descW <= 0 || a.descH <= 0) continue;
                var box = UxJson.Arr(s.Get("box"));
                var k = new Kept { asset = an, plane = UxJson.Num(s.Get("plane")), x0 = UxJson.Num(box[0]), z0 = UxJson.Num(box[2]), cell = NAT_CELL_FT, w = a.descW, h = a.descH };
                k.valid = new bool[k.w * k.h];
                for (int i = 0; i < k.valid.Length; i++) k.valid[i] = a.desc[4 * i + 1] != 0;
                o.Add(k);
            }
            return o;
        }
    }
}
