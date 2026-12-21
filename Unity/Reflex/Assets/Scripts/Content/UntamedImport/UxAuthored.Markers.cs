// MX vs ATV Untamed converter: edge markers of the authored tracks (UxAuthored.Row.edgeMarkers; agent greenfield-trail, 2026-11-22, the owner
// after riding greenfield-trail-v0: "the race boundaries lined with the yellow track markers ... light collision and can be uprooted, but
// shouldn't necessarily cause the user to crash").
//   the marker  a stock Reflex knock-over prop any track can place (EdgeMarkerKinds): GL_Pillon, the yellow stake the stock nationals line
//               their courses with (NAT_Bedford 157, Renne, Dalton): PhysicsRSData, PhysicsType LightSolid, CollisionAudioMaterial
//               PylonSpring, AIAvoid, kind-15 box collision GL_Pillon_COL (0.46 x 3.56 ft). Its six assets come from the player's Reflex
//               library (NAT_Bedford, md5 pinned) and its props are the stock entity's (NAT_BedfordBase GL_Pillon, 129 of the 157)
//   the poses   UxAuthored.Build (Untamed frame): both edges of the lap walked at Row.edgeMarkers.spacingFt along the marker line, each marker
//               offsetFt outside the surface's own edge (the trail's material edge, not the convex-narrowed node edge); where the surface goes
//               on far past maxHalfFt over a short stretch of the lap (a junction: the branch the lap does not take; MOUTH_*) the line runs
//               straight across the branch's mouth from the edge before it to the edge after it, mouthSpacingFt apart, moved out of the
//               corridor where it cuts it; none inside any lap segment, none on the start grid or at the finish
//   the entities  UxBuildTrack's combined round (EdgeMarkerEntities): one PhysicsRSData per pose (SpecToElem on the stock prototype), ids
//               EDGE_MARKER_ID_BASE + n, upright, turned along the course, on the terrain collision top + the level lift
//   tuff blocks (compound-race, 2026-12-14, the owner: "use tuff blocks instead of the yellow pylons ... look at how the stock Reflex tracks
//               place their tuff blocks"): the kind GL_HayBale_Double lays walls of stock tuff blocks as the stock supercross tracks do (SX_FortDodge,
//               Kingston, Manchester, Springfield, FreightYard measured: 3,000 GL_HayBale_Double PhysicsRSData, HaySolid, TuffBlock audio,
//               AIAvoid, casting shadows; each block's long axis along its line, the next block's centre 9.5 / 11.6 / 13.3 ft on (p25 / median /
//               p75; the block is 8.15 ft long, so 1-5 ft gaps), up to ~1 ft sideways jitter, the block leaning with the ground: along its line
//               up to 40 deg (on jump faces), across it 98 % within 15 deg). BlockWalls turns the marker poses into such walls: consecutive markers at most
//               blockChainFt apart are one line, laid with blocks at most blockPitchFt apart from its first marker to its last (a lone marker is
//               one block along the course); each block slides up to BLOCK_SLIDE_FT sideways to the footing where it sinks least (the
//               compound's stakes stand at the foot of the lane walls) and leans at most BLOCK_PITCH_DEG along / BLOCK_ROLL_DEG across. Assets from the stock library (UxStock, md5 pinned), the
//               wraps SX_FortDodge's own (one per wall, in turn)
// Only rows with edgeMarkers set: every other track is byte-identical.
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxAuthored
    {
        /// The authored-tracks table's optional column "edge markers: model, spacing, offset" (+ the junction and keep-clear numbers).
        public sealed class EdgeMarkers
        {
            public string model = "GL_Pillon";  // an EdgeMarkerKinds row
            public double spacingFt = 50.0;     // along each edge's marker line
            public double offsetFt = 3.0;       // outside the surface's edge
            public double mouthSpacingFt = 10.0;    // across a junction mouth (the branch the lap leaves alone)
            public double gateBackFt = 80.0, gateAheadFt = 20.0;   // no marker from this far behind the start line G8 to this far past it (the grid)
            public double finishClearFt = 20.0;    // none within this far of the finish line G9 (along the lap)
            // (round 3, the owner: "hug the yellow pylons ... the off-track menu shows and resets you. Move the race boundary to the yellow
            // pylons") > 0: the lap's node edges moved out to the marker line + this many ft wherever they lie inside it (WidenToMarkers;
            // not at a junction's mouth, not onto another part of the lap); 0 = the boundary stays the surface's edge
            public double boundaryOutsideFt;
            // (tuff blocks) a block kind (EdgeMarkerKind.block): markers at most blockChainFt apart (in their order) make one wall, its blocks at
            // most blockPitchFt apart centre to centre (the stock supercross median, 11.6 ft)
            public double blockChainFt = 30.0, blockPitchFt = 11.5;
            // (tuff blocks) boxes { Untamed xmin, zmin, xmax, zmax }: a block whose line point lies in one stays on the line (no sideways slide)
            public double[][] blockStraight;
        }

        /// A stock Reflex marker: its source level, its assets (name, type, md5) and the stock entity's physics props.
        sealed class EdgeMarkerKind
        {
            public string model, collis, material, level;
            public (string name, string type, string md5)[] assets;
            public string physicsType; public long physicsTypeValue; public string audio; public long audioValue; public bool softCollision;
            // (tuff blocks) a block laid in walls (BlockWalls): its collision box's half extents (long axis x, up y, across z), its material
            // family's wraps (material wrapMaterial + wrap; the assets from the stock library, UxTuff.Assets), shadows as the stock blocks
            public bool block, castsShadow; public double halfLen, halfHeight, halfWidth; public string wrapMaterial; public string[] wraps;
        }
        static readonly EdgeMarkerKind[] EdgeMarkerKinds =
        {
            new EdgeMarkerKind
            {
                model = "GL_Pillon", collis = "GL_Pillon_COL", material = "GL_Pillon", level = "NAT_Bedford",
                assets = new[]
                {
                    ("GL_Pillon", "model", "e5b135e934ff726141e435d9df08177d"), ("GL_Pillon", "surface", "7c34d2cca3ab630ddcf65a7ec8ebb4ed"),
                    ("GL_Pillon_COL", "collis", "2b153c42d49e1ca573baed310bb608c4"), ("GL_Pillon", "material", "d979abb103189b01712c75e936ae739c"),
                    ("GL_Pillons", "texture", "559a60dd8d58b856113711edeeebf5cc"), ("Template_Trackside_Pillons", "shader", "af6c786cddaecbef08cd20efc4f8256f"),
                },
                // NAT_BedfordBase's GL_Pillon PhysicsRSData (129 of 157; 28 differ only in UseSoftCollision, an audio hardness word in the core)
                physicsType = "LightSolid", physicsTypeValue = 7, audio = "PylonSpring", audioValue = 24, softCollision = false,
            },
            new EdgeMarkerKind
            {   // (tuff blocks) SX_FortDodge's double tuff block: GL_HayBale_Double_COL is one box, half extents 4.075 x 0.905 x 1.061 ft about
                // the block's origin; the stock lines' PhysicsRSData: HaySolid, TuffBlock, AIAvoid 1, UseSoftCollision 0, CastsShadow 1
                model = "GL_HayBale_Double", collis = "GL_HayBale_Double_COL", level = "SX_FortDodge", block = true,
                halfLen = 4.075, halfHeight = 0.905, halfWidth = 1.061, wrapMaterial = "HB_Double_", wraps = UxTuff.FD_WRAPS,
                physicsType = "HaySolid", physicsTypeValue = 9, audio = "TuffBlock", audioValue = 33, softCollision = false, castsShadow = true,
            },
        };
        static EdgeMarkerKind MarkerKind(string model)
        {
            foreach (var k in EdgeMarkerKinds) if (k.model == model) return k;
            throw new UxException("edge markers: no stock marker kind " + model + " (UxAuthored.EdgeMarkerKinds)");
        }

        /// Reflex entity ids of the markers (Untamed ids + ID_OFFSET stay under 40,000,000 - 1,000,000; SYNTH_ID_BASE is 40,000,000).
        public const long EDGE_MARKER_ID_BASE = 39_000_000;
        /// A marker ray that finds surface this far past Row.maxHalfFt may be in a junction's mouth (else it found the surface's own edge) ...
        public const double MOUTH_PAST_FT = 30.0;
        /// ... when such rays run on for at most this long along the lap: a branch's mouth (40-130 ft); a longer run is a wide bend (Greenfield's
        /// north-east bend bulges 60-90 ft from the centre line over ~200 ft), whose markers stand at its own edge (searched to EDGE_SEARCH_FT)
        public const double MOUTH_RUN_MAX_FT = 150.0, EDGE_SEARCH_FT = 150.0, MOUTH_DEEP_FT = 45.0;

        /// The marker poses of an authored row (Untamed frame: x, ground y, z, yaw deg about +y), else null.
        public static List<double[]> EdgeMarkerPoses(UxDiscLevel disc, CancellationToken cancel) => Find(disc.lv)?.edgeMarkers == null ? null : Get(disc, cancel).markers;
        /// True for an authored row with edge markers.
        public static bool HasEdgeMarkers(UxLevelRow lv) => Find(lv)?.edgeMarkers != null;
        /// (tuff blocks) True when the row's marker kind is laid as walls of blocks (BlockWalls).
        static bool IsBlockKind(EdgeMarkers em) => em != null && MarkerKind(em.model).block;
        /// (tuff blocks) how far a block may slide sideways off its wall's line for a better footing (ft; the stock lines' sideways jitter;
        /// the compound's stakes stand 3 ft outside the corridor: the block's inner face stays >= 0.94 ft outside it), the step of that
        /// search, what a ft of slide costs against a ft of sinking (the lines stay straight unless sliding saves more), and the most a block leans
        /// along its wall and across it (deg; the stock supercross lines: along up to 40 (lying on jump faces), across 99.8 % within 20)
        public const double BLOCK_SLIDE_FT = 1.0, BLOCK_SLIDE_STEP_FT = 0.25, BLOCK_SLIDE_COST = 0.3, BLOCK_PITCH_DEG = 35.0, BLOCK_ROLL_DEG = 20.0;

        /// (tuff blocks) The marker poses (Untamed frame { x, ground y, z, yaw }, in their order) as walls of the block kind: a pose per block
        /// { x, centre y, z, yaw, then the rotation rows x (along the wall), y (up), z (across), the wall's index }: consecutive markers at most
        /// blockChainFt apart are one wall from the first to the last, ceil(length / blockPitchFt) blocks centred on equal parts of it, each
        /// turned along the wall (the chord 2 x halfLen long through its centre); a lone marker is one block turned as the marker was. Each
        /// block slides sideways (up to BLOCK_SLIDE_FT) to the footing where it sinks least (Footing; + BLOCK_SLIDE_COST a ft of slide): it leans with
        /// the ground (capped) and stands with its lowest bottom corner on it.
        static (List<double[]> poses, JObj rec) BlockWalls(EdgeMarkers em, List<double[]> markers, Func<double, double, double?> top, string sn)
        {
            var kind = MarkerKind(em.model);
            var poses = new List<double[]>(); var walls = new List<object>();
            long lone = 0, slid = 0, tiltCapped = 0, sunkHalf = 0, sunkMore = 0; double longest = 0, maxSink = 0; var sunkAt = new List<object>();
            double G(double x, double z) => top(x, z) ?? throw new UxException(sn + ": tuff block at Untamed (" + R1(x) + ", " + R1(z) + ") has no terrain under it");
            int i0 = 0;
            while (i0 < markers.Count)
            {
                int i1 = i0;
                while (i1 + 1 < markers.Count && Hyp(markers[i1 + 1][0] - markers[i1][0], markers[i1 + 1][2] - markers[i1][2]) <= em.blockChainFt) i1++;
                // the wall's polyline and its length
                var cum = new double[i1 - i0 + 1];
                for (int i = i0 + 1; i <= i1; i++) cum[i - i0] = cum[i - i0 - 1] + Hyp(markers[i][0] - markers[i - 1][0], markers[i][2] - markers[i - 1][2]);
                double L = cum[cum.Length - 1];
                (double x, double z) At(double s)
                {   // the point s ft along the wall (past its ends: straight on along the end segment)
                    if (i1 == i0) return (markers[i0][0], markers[i0][2]);
                    int k = 0; while (k + 1 < cum.Length - 1 && cum[k + 1] < s) k++;
                    var a = markers[i0 + k]; var b = markers[i0 + k + 1]; double seg = cum[k + 1] - cum[k];
                    double f = seg < 1e-9 ? 0 : (s - cum[k]) / seg;
                    return (a[0] + f * (b[0] - a[0]), a[2] + f * (b[2] - a[2]));
                }
                int nb = i1 == i0 ? 1 : Math.Max(1, (int)Math.Ceiling(L / em.blockPitchFt));
                for (int j = 0; j < nb; j++)
                {
                    double s = i1 == i0 ? 0 : L * (j + 0.5) / nb;
                    var (mx, mz) = At(s);
                    double ux, uz;
                    if (i1 == i0) { double yaw = markers[i0][3] * Math.PI / 180; ux = Math.Sin(yaw); uz = Math.Cos(yaw); }   // a lone marker: along its course (its z row)
                    else { var (ax, az) = At(s - kind.halfLen); var (bx, bz) = At(s + kind.halfLen); ux = bx - ax; uz = bz - az; double l = Hyp(ux, uz); ux /= l; uz /= l; }
                    double vx = -uz, vz = ux;       // across (left of the wall's direction)
                    // the footing: the sideways slide on which the block, leaning with the ground (capped) and standing on its lowest bottom
                    // corner, sinks least (its deepest corner under the ground), little slide preferred
                    double best = double.MaxValue, cx = mx, cz = mz, bo = 0, cy = 0, sink = 0; double[] X = null, Y = null, Z = null; bool capped = false;
                    double slideMax = BLOCK_SLIDE_FT;
                    if (em.blockStraight != null) foreach (var b in em.blockStraight) if (mx >= b[0] && mx <= b[2] && mz >= b[1] && mz <= b[3]) slideMax = 0;
                    for (double o = -slideMax; o <= slideMax + 1e-9; o += BLOCK_SLIDE_STEP_FT)
                    {
                        double px = mx + vx * o, pz = mz + vz * o;
                        var f = Footing(kind, px, pz, ux, uz, vx, vz, G);
                        double score = f.sink + BLOCK_SLIDE_COST * Math.Abs(o);
                        if (score < best - 1e-9) { best = score; cx = px; cz = pz; bo = o; cy = f.cy; sink = f.sink; X = f.X; Y = f.Y; Z = f.Z; capped = f.capped; }
                    }
                    if (Math.Abs(bo) > 1e-9) slid++;
                    if (capped) tiltCapped++;
                    maxSink = Math.Max(maxSink, sink); if (sink > 0.5) sunkHalf++; if (sink > kind.halfHeight) { sunkMore++; sunkAt.Add(new List<object> { R1(cx), R1(cz), Math.Round(sink, 2), R1(bo) }); }
                    poses.Add(new[] { cx, cy, cz, Math.Atan2(ux, uz) * 180 / Math.PI, X[0], X[1], X[2], Y[0], Y[1], Y[2], Z[0], Z[1], Z[2], walls.Count });
                }
                if (i1 == i0) lone++;
                longest = Math.Max(longest, L);
                walls.Add(new List<object> { (long)(i1 - i0 + 1), (long)nb, R1(L), R1(markers[i0][0]), R1(markers[i0][2]), R1(markers[i1][0]), R1(markers[i1][2]) });
                i0 = i1 + 1;
            }
            var rec = new JObj().Set("rule", "UxAuthored.BlockWalls: markers at most chain_ft apart make one wall of " + kind.model + " blocks at most pitch_ft apart, long axis along the wall, slid sideways to the footing where it sinks least, leaning with the ground up to pitch_max_deg along / roll_max_deg across (the stock supercross lines)")
                .Set("chain_ft", em.blockChainFt).Set("pitch_ft", em.blockPitchFt).Set("slide_max_ft", BLOCK_SLIDE_FT).Set("pitch_max_deg", BLOCK_PITCH_DEG).Set("roll_max_deg", BLOCK_ROLL_DEG)
                .Set("walls", (long)walls.Count).Set("lone_blocks", lone).Set("blocks", (long)poses.Count).Set("slid", slid).Set("tilt_capped", tiltCapped)
                .Set("deepest_corner_sunk_ft", Math.Round(maxSink, 2)).Set("sunk_over_0_5_ft", sunkHalf).Set("sunk_over_half_height", sunkMore).Set("sunk_over_half_height_untamed_xz_ft_slide", sunkAt)
                .Set("longest_wall_ft", R1(longest)).Set("walls_markers_blocks_ft_from_to", walls);
            return (poses, rec);
        }
        /// (tuff blocks) A block centred over (px, pz), its long axis (ux, uz), left (vx, vz): the ground (G) under its four bottom corners
        /// (top() of the terrain), its lean with their mean slopes along and across (capped at BLOCK_PITCH_DEG / BLOCK_ROLL_DEG), the rows (x along,
        /// y up, z left), the centre height that puts its lowest bottom corner on the ground (none floats) and how deep the deepest one (or the
        /// middle of its bottom) sinks.
        static (double[] X, double[] Y, double[] Z, double cy, double sink, bool capped) Footing(EdgeMarkerKind kind, double px, double pz, double ux, double uz,
            double vx, double vz, Func<double, double, double> G)
        {
            // corners 0..3: (-len, +w), (+len, +w), (-len, -w), (+len, -w); +w = left
            var fs = new[] { -1.0, 1.0, -1.0, 1.0 }; var fw = new[] { 1.0, 1.0, -1.0, -1.0 };
            var g = new double[4];
            for (int c = 0; c < 4; c++) g[c] = G(px + fs[c] * ux * kind.halfLen + fw[c] * vx * kind.halfWidth, pz + fs[c] * uz * kind.halfLen + fw[c] * vz * kind.halfWidth);
            double slopeX = ((g[1] + g[3]) - (g[0] + g[2])) / 2 / (2 * kind.halfLen), slopeZ = ((g[0] + g[1]) - (g[2] + g[3])) / 2 / (2 * kind.halfWidth);
            double pmax = Math.Tan(BLOCK_PITCH_DEG * Math.PI / 180), rmax = Math.Tan(BLOCK_ROLL_DEG * Math.PI / 180);
            bool capped = Math.Abs(slopeX) > pmax || Math.Abs(slopeZ) > rmax;
            slopeX = Math.Max(-pmax, Math.Min(pmax, slopeX)); slopeZ = Math.Max(-rmax, Math.Min(rmax, slopeZ));
            // the rows: x along the wall with its slope, the left vector with its slope, y = left x x (up), z = x x y (UxLevel's form; z = left)
            double[] X = Unit(ux, slopeX, uz), V = Unit(vx, slopeZ, vz);
            double[] Y = Unit(Cross(V, X)); if (Y[1] < 0) Y = new[] { -Y[0], -Y[1], -Y[2] };
            double[] Z = Unit(Cross(X, Y));
            var oy = new double[4]; double cy = double.MaxValue, sink = 0;
            for (int c = 0; c < 4; c++) { oy[c] = fs[c] * kind.halfLen * X[1] + fw[c] * kind.halfWidth * Z[1] - kind.halfHeight * Y[1]; cy = Math.Min(cy, g[c] - oy[c]); }
            for (int c = 0; c < 4; c++) sink = Math.Max(sink, g[c] - (cy + oy[c]));
            sink = Math.Max(sink, G(px, pz) - (cy - kind.halfHeight * Y[1]));     // a hump under the middle of its bottom
            return (X, Y, Z, cy, sink, capped);
        }
        static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        static double[] Unit(double[] v) => Unit(v[0], v[1], v[2]);
        static double[] Unit(double x, double y, double z) { double l = Math.Sqrt(x * x + y * y + z * z); return new[] { x / l, y / l, z / l }; }

        /// Build's marker step: the poses along both edges (Untamed frame) and the record.
        static (List<double[]> poses, JObj rec) PlaceEdgeMarkers(Row row, Raster R, Func<double, double, double?> ground, double[] dL, double[] dR, int n, double h, double[] cx_, double[] cz_, double[] nxs, double[] nzs,
            double[] nl, double[] nr, int k8, int k9, string shortName, CancellationToken cancel, bool open = false)
        {
            // open (an authored waypoint run, UxAuthored.Waypoint.cs): the n nodes are a line from node 0 to node n - 1, not a lap: no segment
            // from the last node back to the first, distances along the line, the walk from node 0 (k9 = the finish gate's node)
            var em = row.edgeMarkers;
            if (MarkerKind(em.model).block) throw new UxException(shortName + ": edge markers: " + em.model + " walls are laid on LINE_PATH rows only (UxAuthored.Path.cs)");
            double cap = row.maxHalfFt > 0 ? row.maxHalfFt : 200;
            // the lap quads (left a, left b, right b, right a) of the corridor: a marker inside one would stand on the course
            bool InCorridor(double x, double z)
            {
                for (int k = 0; k < (open ? n - 1 : n); k++)
                {
                    int j = (k + 1) % n;
                    double[] qx = { cx_[k] + nl[k] * nxs[k], cx_[j] + nl[j] * nxs[j], cx_[j] - nr[j] * nxs[j], cx_[k] - nr[k] * nxs[k] };
                    double[] qz = { cz_[k] + nl[k] * nzs[k], cz_[j] + nl[j] * nzs[j], cz_[j] - nr[j] * nzs[j], cz_[k] - nr[k] * nzs[k] };
                    if (Math.Max(Math.Max(qx[0], qx[1]), Math.Max(qx[2], qx[3])) < x || Math.Min(Math.Min(qx[0], qx[1]), Math.Min(qx[2], qx[3])) > x) continue;
                    if (Math.Max(Math.Max(qz[0], qz[1]), Math.Max(qz[2], qz[3])) < z || Math.Min(Math.Min(qz[0], qz[1]), Math.Min(qz[2], qz[3])) > z) continue;
                    int pos = 0, neg = 0;
                    for (int e = 0; e < 4; e++)
                    {
                        double s = (qx[(e + 1) % 4] - qx[e]) * (z - qz[e]) - (qz[(e + 1) % 4] - qz[e]) * (x - qx[e]);
                        if (s > 0) pos++; else if (s < 0) neg++;
                    }
                    if (pos == 0 || neg == 0) return true;
                }
                return false;
            }
            int LapDist(int a, int b) { if (open) return Math.Abs(a - b); int d = ((a - b) % n + n) % n; return Math.Min(d, n - d); }
            int gb = (int)Math.Round(em.gateBackFt / h), ga = (int)Math.Round(em.gateAheadFt / h), fc = (int)Math.Round(em.finishClearFt / h);
            bool KeepClear(int k)
            {
                int behind8 = open ? (k <= k8 ? k8 - k : int.MaxValue) : ((k8 - k) % n + n) % n, past8 = open ? (k >= k8 ? k - k8 : int.MaxValue) : ((k - k8) % n + n) % n;
                return behind8 <= gb || past8 <= ga || LapDist(k, k9) <= fc;
            }
            var poses = new List<double[]>(); var rows = new List<object>();
            long dropCorridor = 0, dropClear = 0, mouths = 0, perSide0 = 0, pushed = 0; var runsRec = new List<object>();
            var spacingSeen = new List<double>();
            foreach (int sg in new[] { 1, -1 })      // 1 = the left edge (the left normal), -1 = the right edge
            {
                // the marker line: per node, the surface's own edge + offset, or straight across a junction's mouth
                var px = new double[n]; var pz = new double[n]; var mouth = new bool[n]; var far = new bool[n]; var tk = new double[n];
                for (int k = 0; k < n; k++)
                {
                    double t = 0;
                    while (t < cap + EDGE_SEARCH_FT && R.In(cx_[k] + sg * (t + RAY_STEP_FT) * nxs[k], cz_[k] + sg * (t + RAY_STEP_FT) * nzs[k])) t += RAY_STEP_FT;
                    far[k] = t >= cap + MOUTH_PAST_FT; tk[k] = t;
                    double d = Math.Min(t, cap + EDGE_SEARCH_FT) + em.offsetFt;
                    px[k] = cx_[k] + sg * d * nxs[k]; pz[k] = cz_[k] + sg * d * nzs[k];
                }
                // runs of far rays: a short run is a branch's mouth: its marker line runs straight across it, from the edge before to the edge after
                int start = 0; while (start < n && far[start]) start++;
                if (start == n) throw new UxException(shortName + ": edge markers: no edge found on the " + (sg == 1 ? "left" : "right"));
                for (int c = 1; c <= n; c++)
                {
                    int k0 = (start + c) % n; if (!far[k0] || far[(k0 - 1 + n) % n]) continue;
                    int len = 0; while (far[(k0 + len) % n]) len++;
                    if (open && (k0 == 0 || k0 + len >= n)) continue;       // (open) a run reaching the line's end is no mouth between two edges
                    int a = (k0 - 1 + n) % n, b = (k0 + len) % n;
                    double tmax = 0; for (int i = 0; i < len; i++) tmax = Math.Max(tmax, tk[(k0 + i) % n]);
                    bool isMouth = len * h <= MOUTH_RUN_MAX_FT && tmax >= cap + MOUTH_DEEP_FT;
                    runsRec.Add(new List<object> { sg == 1 ? "L" : "R", (long)k0, R1(len * h), isMouth ? "mouth" : "wide bend", R1(cx_[k0]), R1(cz_[k0]), R1(tmax) });
                    if (!isMouth) continue;
                    for (int i = 0; i < len; i++)
                    {
                        int k = (k0 + i) % n; double f = (i + 1.0) / (len + 1.0);
                        px[k] = px[a] + f * (px[b] - px[a]); pz[k] = pz[a] + f * (pz[b] - pz[a]); mouth[k] = true;
                    }
                }
                // the marker line's distance from the centre per node (NaN across a mouth): the boundary rule's target (WidenToMarkers)
                var dS = sg == 1 ? dL : dR;
                for (int k = 0; k < n; k++) dS[k] = mouth[k] || KeepClear(k) ? double.NaN : Hyp(px[k] - cx_[k], pz[k] - cz_[k]);     // (no stakes on the grid or at the finish: the boundary stays the trail's edge there)
                // walked from the finish, a marker every spacing (mouthSpacing on a segment with a mouth at either end)
                double acc = 0; int lastIdx = -1; double lastX = 0, lastZ = 0;
                for (int c = 0; c < (open ? n - 1 : n); c++)
                {
                    cancel.ThrowIfCancellationRequested();
                    int k = open ? c : (k9 + c) % n, j = (k + 1) % n;
                    double sx = px[j] - px[k], sz = pz[j] - pz[k], seg = Hyp(sx, sz);
                    bool m = mouth[k] || mouth[j];
                    double sp = m ? em.mouthSpacingFt : em.spacingFt;
                    double f0 = 0;
                    while (seg > 1e-9 && acc + (1 - f0) * seg >= sp)
                    {
                        double f = f0 + (sp - acc) / seg; acc = 0; f0 = f;
                        double x = px[k] + f * sx, z = pz[k] + f * sz;
                        int kn = f < 0.5 ? k : j;
                        if (KeepClear(kn)) { dropClear++; continue; }
                        if (m && InCorridor(x, z))
                        {   // a mouth line cut by the corridor (it reaches maxHalfFt into the mouth): moved out across the corridor's edge + offset
                            int st = 0; while (st < 60 && InCorridor(x, z)) { x += sg * 0.5 * nxs[kn]; z += sg * 0.5 * nzs[kn]; st++; }
                            if (st >= 60) { dropCorridor++; continue; }
                            x += sg * em.offsetFt * nxs[kn]; z += sg * em.offsetFt * nzs[kn]; pushed++;
                        }
                        if (InCorridor(x, z)) { dropCorridor++; continue; }
                        double? gy = ground(x, z);
                        if (gy == null) throw new UxException(shortName + ": edge marker at Untamed (" + R1(x) + ", " + R1(z) + ") has no terrain under it");
                        double yaw = Math.Atan2(sx, sz) * 180 / Math.PI;
                        poses.Add(new[] { x, gy.Value, z, yaw });
                        if (m) mouths++;
                        if (sg == 1) perSide0++;
                        if (lastIdx >= 0 && !m) spacingSeen.Add(Hyp(x - lastX, z - lastZ));
                        lastIdx = poses.Count - 1; lastX = x; lastZ = z;
                        rows.Add(new List<object> { sg == 1 ? "L" : "R", (long)kn, R1(x), R1(gy.Value), R1(z), m ? "mouth" : "edge" });
                    }
                    acc += (1 - f0) * seg;
                }
            }
            spacingSeen.Sort();
            var rec = new JObj().Set("model", em.model).Set("spacing_ft", em.spacingFt).Set("offset_ft", em.offsetFt).Set("mouth_spacing_ft", em.mouthSpacingFt)
                .Set("keep_clear", new JObj().Set("gate_back_ft", em.gateBackFt).Set("gate_ahead_ft", em.gateAheadFt).Set("finish_ft", em.finishClearFt))
                .Set("count", (long)poses.Count).Set("left", perSide0).Set("right", (long)poses.Count - perSide0).Set("across_mouths", mouths)
                .Set("far_runs", runsRec).Set("mouth_markers_moved_out_of_corridor", pushed).Set("dropped_in_corridor", dropCorridor).Set("dropped_keep_clear", dropClear)
                .Set("spacing_seen_ft_p10_median_p90", spacingSeen.Count == 0 ? null : new List<object> { R1(spacingSeen[spacingSeen.Count / 10]), R1(spacingSeen[spacingSeen.Count / 2]), R1(spacingSeen[spacingSeen.Count * 9 / 10]) })
                .Set("markers_untamed", rows);
            return (poses, rec);
        }

        /// (round 3) The race boundary at the marker line: each node edge lying inside the marker line (dL / dR: its distance from the centre, NaN
        /// across a junction's mouth, where the edge keeps its cap) is moved out to it + boundaryOutsideFt, unless the new edge point would lie
        /// in the corridor of another part of the lap (more than WIDEN_OTHER_FT away along it); then every segment is made convex again
        /// (ConvexEdges). Returns the record: nodes moved per side, the largest move, nodes refused, and the nodes whose final edge still lies
        /// inside the marker line (ConvexEdges may narrow a few).
        public const double WIDEN_OTHER_FT = 200.0;
        static JObj WidenToMarkers(Row row, string name, int n, double h, double[] cx, double[] cz, double[] cy, double[] nx, double[] nz, double[] nl, double[] nr,
            double[] lx, double[] lz, double[] rx, double[] rz, double[] ly, double[] ry, Raster R, double[] dL, double[] dR)
        {
            double outFt = row.edgeMarkers.boundaryOutsideFt;
            var nl0 = (double[])nl.Clone(); var nr0 = (double[])nr.Clone();
            int other = (int)Math.Ceiling(WIDEN_OTHER_FT / h);
            bool InOther(int k0, double x, double z)
            {
                for (int k = 0; k < n; k++)
                {
                    int d = ((k - k0) % n + n) % n; if (Math.Min(d, n - d) <= other) continue;
                    int j = (k + 1) % n;
                    double[] qx = { cx[k] + nl0[k] * nx[k], cx[j] + nl0[j] * nx[j], cx[j] - nr0[j] * nx[j], cx[k] - nr0[k] * nx[k] };
                    double[] qz = { cz[k] + nl0[k] * nz[k], cz[j] + nl0[j] * nz[j], cz[j] - nr0[j] * nz[j], cz[k] - nr0[k] * nz[k] };
                    int pos = 0, neg = 0;
                    for (int e = 0; e < 4; e++)
                    {
                        double s = (qx[(e + 1) % 4] - qx[e]) * (z - qz[e]) - (qz[(e + 1) % 4] - qz[e]) * (x - qx[e]);
                        if (s > 0) pos++; else if (s < 0) neg++;
                    }
                    if (pos == 0 || neg == 0) return true;
                }
                return false;
            }
            long movedL = 0, movedR = 0, refused = 0; double maxMove = 0; var refusedAt = new List<object>();
            for (int k = 0; k < n; k++)
                foreach (int sg in new[] { 1, -1 })
                {
                    double d = sg == 1 ? dL[k] : dR[k]; if (double.IsNaN(d)) continue;
                    double target = d + outFt, cur = sg == 1 ? nl[k] : nr[k];
                    if (target <= cur) continue;
                    double x = cx[k] + sg * target * nx[k], z = cz[k] + sg * target * nz[k];
                    if (InOther(k, x, z)) { refused++; refusedAt.Add(new List<object> { sg == 1 ? "L" : "R", (long)k, R1(x), R1(z) }); continue; }
                    maxMove = Math.Max(maxMove, target - cur);
                    if (sg == 1) { nl[k] = target; movedL++; } else { nr[k] = target; movedR++; }
                }
            for (int k = 0; k < n; k++)
            {
                lx[k] = cx[k] + nl[k] * nx[k]; lz[k] = cz[k] + nl[k] * nz[k]; rx[k] = cx[k] - nr[k] * nx[k]; rz[k] = cz[k] - nr[k] * nz[k];
                ly[k] = R.Y(lx[k], lz[k]); if (double.IsNaN(ly[k])) ly[k] = cy[k];
                ry[k] = R.Y(rx[k], rz[k]); if (double.IsNaN(ry[k])) ry[k] = cy[k];
            }
            // a widened segment that is not convex: its widened edges pulled back 0.5 ft at a time (towards their pre-widening width), the one
            // of the four corners that mends it first, else the turn's inner side at both nodes; ConvexEdges (x 0.85 steps) only for what is left
            double Cr(double ox, double oz, double ax, double az, double bx, double bz) => (ax - ox) * (bz - oz) - (az - oz) * (bx - ox);
            void Edge(int k)
            {
                lx[k] = cx[k] + nl[k] * nx[k]; lz[k] = cz[k] + nl[k] * nz[k]; rx[k] = cx[k] - nr[k] * nx[k]; rz[k] = cz[k] - nr[k] * nz[k];
                ly[k] = R.Y(lx[k], lz[k]); if (double.IsNaN(ly[k])) ly[k] = cy[k];
                ry[k] = R.Y(rx[k], rz[k]); if (double.IsNaN(ry[k])) ry[k] = cy[k];
            }
            bool Convex(int k)
            {
                int j = (k + 1) % n;
                double[] qx = { lx[k], lx[j], rx[j], rx[k] }, qz = { lz[k], lz[j], rz[j], rz[k] };
                int pos = 0, neg = 0;
                for (int i = 0; i < 4; i++)
                {
                    double c = Cr(qx[i], qz[i], qx[(i + 1) % 4], qz[(i + 1) % 4], qx[(i + 2) % 4], qz[(i + 2) % 4]);
                    if (c > 1e-9) pos++; else if (c < -1e-9) neg++;
                }
                return pos == 4 || neg == 4;
            }
            long mendSteps = 0;
            for (int pass = 0; pass < 400; pass++)
            {
                bool any = false;
                for (int k = 0; k < n; k++)
                {
                    if (Convex(k)) continue;
                    int j = (k + 1) % n; bool done = false;
                    foreach (var (t, left) in new[] { (k, true), (j, true), (k, false), (j, false) })
                    {
                        double[] w = left ? nl : nr, w0 = left ? nl0 : nr0;
                        if (w[t] - 0.5 < w0[t]) continue;
                        w[t] -= 0.5; Edge(t);
                        if (Convex(k)) { done = true; mendSteps++; break; }
                        w[t] += 0.5; Edge(t);
                    }
                    if (done) continue;
                    double turn = nz[k] * (-nx[j]) - (-nx[k]) * nz[j];
                    bool inL = Math.Abs(turn) > 1e-6 ? turn > 0 : nl[k] + nl[j] > nr[k] + nr[j];
                    double[] wi = inL ? nl : nr, wi0 = inL ? nl0 : nr0;
                    foreach (int t in new[] { k, j }) if (wi[t] - 0.5 >= wi0[t]) { wi[t] -= 0.5; Edge(t); any = true; mendSteps++; }
                }
                if (!any) break;
            }
            var convex = ConvexEdges(name, n, cx, cz, cy, nx, nz, nl, nr, lx, lz, rx, rz, ly, ry, R).Set("mend_steps_0_5ft", mendSteps);
            var inside = new List<object>();
            for (int k = 0; k < n; k++)
            {
                if (!double.IsNaN(dL[k]) && nl[k] < dL[k] - 1e-6) inside.Add(new List<object> { "L", (long)k, R1(dL[k] - nl[k]) });
                if (!double.IsNaN(dR[k]) && nr[k] < dR[k] - 1e-6) inside.Add(new List<object> { "R", (long)k, R1(dR[k] - nr[k]) });
            }
            return new JObj().Set("outside_markers_ft", outFt).Set("moved_left", movedL).Set("moved_right", movedR).Set("largest_move_ft", R1(maxMove))
                .Set("refused_other_part_of_lap", refused).Set("refused_at_untamed", refusedAt).Set("convex", convex)
                .Set("edges_still_inside_marker_line", inside).Set("marker_line_untamed", MarkerLine());
            // the marker line per node (Untamed x, z; null across a mouth): what the sampling probe tests against the corridor
            List<object> MarkerLine()
            {
                var o = new List<object>();
                object P(double d, int k, int sg) => double.IsNaN(d) ? null : new List<object> { R1(cx[k] + sg * d * nx[k]), R1(cz[k] + sg * d * nz[k]) };
                for (int k = 0; k < n; k++) o.Add(new List<object> { (long)k, P(dL[k], k, 1), P(dR[k], k, -1) });
                return o;
            }
        }

        /// UxBuildTrack's combined round: the marker entities of an authored row (game frame + lift), the stock assets they use and the record.
        public static (List<UxElem> elems, UxAssetMap assets, JObj record) EdgeMarkerEntities(UxDiscLevel disc, UxStock stock, UxEntities.Prototypes protos, double lift,
            string groupNumber, HashSet<long> usedIds, CancellationToken cancel)
        {
            var row = Find(disc.lv) ?? throw new UxException(disc.lv.shortName + ": not an authored track");
            var kind = MarkerKind(row.edgeMarkers.model);
            var poses = Get(disc, cancel).markers ?? new List<double[]>();
            var assets = new UxAssetMap(); var arows = new List<object>();
            if (kind.block)
            {   // (tuff blocks) the model, its collision, the normal map and shader of its material family, and each wall's wrap (material +
                // sponsor texture): stock-library assets, md5 pinned (UxTuff.Assets, as the swapped bales)
                var need = new List<(string, string)> { (kind.model, "model"), (kind.model, "surface"), (kind.collis, "collis"), (UxTuff.NormalMap("Double"), "texture"), (UxTuff.Shader("Double"), "shader") };
                var wrapsUsed = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var p in poses) wrapsUsed.Add(kind.wraps[(int)p[13] % kind.wraps.Length]);
                foreach (string w in wrapsUsed) { need.Add((kind.wrapMaterial + w, "material")); need.Add(("SP_" + w, "texture")); }
                foreach (var kv in UxTuff.Assets(stock, need))
                {
                    assets[kv.Key] = kv.Value;
                    arows.Add(new List<object> { kv.Key.name, kv.Key.type, UxBin.Md5(kv.Value.data), (long)kv.Value.data.Length });
                }
            }
            else foreach (var (name, type, md5) in kind.assets)
            {
                byte[] b = stock.ReadStock(kind.level, name, type);
                if (b == null) throw new UxException("edge markers: " + name + "." + type + " is not in the Reflex library's " + kind.level);
                string got = UxBin.Md5(b);
                if (got != md5) throw new UxException("edge markers: " + kind.level + " " + name + "." + type + " does not match its pinned md5 " + md5 + " (got " + got + ")");
                assets.Set(name, type, b, "stock " + kind.level, "stock " + kind.level + " (UxAuthored.EdgeMarkerKinds, md5 pinned)");
                arows.Add(new List<object> { name, type, md5, (long)b.Length });
            }
            var psig = protos.Signature("PhysicsRSData");
            JObj A(string a, string t) => new JObj().Set("asset", a).Set("type", t);
            var (dx, dz) = UxCommon.SrcShift(disc.lv);
            var elems = new List<UxElem>();
            for (int i = 0; i < poses.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                long id = EDGE_MARKER_ID_BASE + i;
                if (usedIds.Contains(id)) throw new UxException("edge markers: entity id " + id + " is taken");
                var p = poses[i];
                double c = Math.Cos(p[3] * Math.PI / 180), s = Math.Sin(p[3] * Math.PI / 180);
                // rows: x axis (cos, 0, -sin), y up, z axis (sin, 0, cos) (UxLevel's extra entities' form): upright, its z along the course;
                // (tuff blocks) a block's own rows (BlockWalls: x along its wall, leaning with the ground)
                var mtx = kind.block ? new[] { p[4], p[5], p[6], 0, p[7], p[8], p[9], 0, p[10], p[11], p[12], 0, p[0] + dx, p[1] + lift, p[2] + dz, 1.0 }
                    : new[] { c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, p[0] + dx, p[1] + lift, p[2] + dz, 1.0 };
                string material = kind.block ? kind.wrapMaterial + kind.wraps[(int)p[13] % kind.wraps.Length] : kind.material;
                var props = new JObj().Set("ModelAsset", A(kind.model, "model")).Set("SurfaceAsset", A(kind.model, "surface"))
                    .Set("MaterialList", new List<object> { A(material, "material") })
                    .Set("FemaleCollisionAsset", A(kind.collis, "collis")).Set("MaleCollisionAsset", A(kind.collis, "collis"))
                    .Set("PhysicsType", new JObj().Set("Enum", kind.physicsType).Set("EnumValue", kind.physicsTypeValue))
                    .Set("CollisionAudioMaterial", new JObj().Set("Enum", kind.audio).Set("EnumValue", kind.audioValue))
                    .Set("AIAvoid", 1L).Set("DriveOn", 0L).Set("UseSoftCollision", kind.softCollision ? 1L : 0L).Set("CastsShadow", kind.castsShadow ? 1L : 0L).Set("AlwaysVisible", 0L);
                if (psig.ContainsKey("DriveOnMaterial")) props.Set("DriveOnMaterial", new JObj().Set("Enum", "ID 0").Set("EnumValue", 0L));
                if (groupNumber == "zero" && psig.ContainsKey("GroupNumber")) props.Set("GroupNumber", 0L);
                foreach (var kv in props.items) if (!psig.ContainsKey(kv.Key)) throw new UxException("edge markers: the PhysicsRSData prototype has no " + kv.Key);
                var spec = new UxEntities.Spec { id = id, name = kind.model, type = "PhysicsRSData", subscene = "Base", matrix = mtx, props = props };
                elems.Add(UxEntities.SpecToElem(spec, protos));
            }
            var rec = new JObj().Set("rule", kind.block ? "UxAuthored.Row.edgeMarkers: stock " + kind.model + " (" + kind.level + ") tuff blocks (PhysicsRSData) in walls along the race boundary (BlockWalls)"
                    : "UxAuthored.Row.edgeMarkers: stock " + kind.model + " (" + kind.level + ") knock-over PhysicsRSData along both edges of the lap")
                .Set("model", kind.model).Set("collis", kind.collis).Set("physics_type", kind.physicsType).Set("collision_audio", kind.audio)
                .Set("count", (long)elems.Count).Set("ids", new List<object> { EDGE_MARKER_ID_BASE, EDGE_MARKER_ID_BASE + Math.Max(0, elems.Count - 1) })
                .Set("lift_ft", lift).Set("assets", arows);
            return (elems, assets, rec);
        }
    }
}
