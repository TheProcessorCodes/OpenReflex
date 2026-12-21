// MX vs ATV Untamed converter: the path rule of the authored tracks (UxAuthored.Row.line = LINE_PATH; compound-race, 2026-12-08, the owner's
// drawing of a race round the loading compound's dirt lanes: "The big double jump is the finish line. Setup yellow pylons around the race
// path and add race boundaries. And then do another version with (whoops) at the end of the title").
//   the line    the lap and the start chute are hand-laid polylines in the Untamed frame (Row.pathLap closed, Row.pathChute open), each corner
//               rounded by its own radius (a fillet: straight, arc, straight); the chute's last point is the lap's first node (the merge)
//   the corridor  a fixed half width each side (Row.pathHalfFt): the lanes are walled dirt strips wider than the line, and the ground has no
//               material edge to march to (the whole floor is one dirt)
//   the tdf     Untamed's stadium form (Fairview_STADIUM-ec: section 0 the start chute, kind 4, next [1]; section 1 the closed lap, next [1],
//               prev [0, 1]; global 4 = the chute's length, 7 = 0: the first crossing of the finish counts, as in a supercross); G8 / G43 in
//               the chute, G9 / G10 / G35 on the lap
//   the markers both edges of the lap and the chute lined with the yellow stakes (Row.edgeMarkers: spacing, offset, gate and finish clear),
//               none inside any part of the corridor, plus straight lines of them across lanes the race does not use (Row.markerLines);
//               the off-track boundary (tdf fields 44 / 45) at the stake line + boundaryOutsideFt
//               (compound-race, 2026-12-14) a block kind (GL_HayBale_Double) lays the stakes as walls of stock tuff blocks (BlockWalls)
//   the whoops  (Row.hfWhoops) cosine whoops added to the heightfield along a lane (UxTerrainStage via RaiseDecks); the node heights carry them
// Only rows with line = LINE_PATH: every other track is byte-identical.
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxAuthored
    {
        public const string LINE_PATH = "path";
        /// the stadium template's form (start chute + closed lap)
        public const string PATH_TEMPLATE = "Fairview_STADIUM-ec.tdf07";

        /// A filleted polyline sampled every DENSE_FT: points { x, z, corner radius } (the radius of the first and last point of an open line
        /// is ignored). closed: the last point joins the first.
        static List<double[]> Fillet(double[][] pts, bool closed, string what)
        {
            int m = pts.Length;
            if (m < (closed ? 3 : 2)) throw new UxException(what + ": too few points");
            // each corner's tangent points and arc
            var outPts = new List<double[]>();
            void Line(double ax, double az, double bx, double bz)
            {
                double L = Hyp(bx - ax, bz - az); int k = Math.Max(1, (int)Math.Ceiling(L / DENSE_FT));
                for (int i = 0; i < k; i++) outPts.Add(new[] { ax + (bx - ax) * i / k, az + (bz - az) * i / k });
            }
            var tin = new double[m][]; var tout = new double[m][]; var arc = new List<double[]>[m];
            for (int i = 0; i < m; i++)
            {
                var p = pts[i];
                if (!closed && (i == 0 || i == m - 1)) { tin[i] = tout[i] = new[] { p[0], p[1] }; continue; }
                var a = pts[(i - 1 + m) % m]; var b = pts[(i + 1) % m];
                double ux = p[0] - a[0], uz = p[1] - a[1], ul = Hyp(ux, uz); ux /= ul; uz /= ul;
                double vx = b[0] - p[0], vz = b[1] - p[1], vl = Hyp(vx, vz); vx /= vl; vz /= vl;
                double cr = ux * vz - uz * vx, th = Math.Atan2(Math.Abs(cr), ux * vx + uz * vz), r = p.Length > 2 ? p[2] : 0;
                double t = r * Math.Tan(th / 2);
                if (t > Math.Min(ul, vl) + 1e-6) throw new UxException(what + ": corner " + i + " (" + p[0] + ", " + p[1] + ") radius " + r + " needs " + R1(t) + " ft each side");
                tin[i] = new[] { p[0] - ux * t, p[1] - uz * t }; tout[i] = new[] { p[0] + vx * t, p[1] + vz * t };
                arc[i] = new List<double[]>();
                if (r <= 0 || th < 1e-9) continue;
                double sg = cr > 0 ? 1 : -1;                 // +1 = a left turn (x east, z north: the left normal of (ux, uz) is (-uz, ux))
                double cx = tin[i][0] - sg * uz * r, cz = tin[i][1] + sg * ux * r;
                double a0 = Math.Atan2(tin[i][1] - cz, tin[i][0] - cx);
                int k = Math.Max(2, (int)Math.Ceiling(r * th / DENSE_FT));
                for (int j = 0; j < k; j++) { double ang = a0 + sg * th * j / k; arc[i].Add(new[] { cx + r * Math.Cos(ang), cz + r * Math.Sin(ang) }); }
            }
            int segs = closed ? m : m - 1;
            for (int i = 0; i < segs; i++)
            {
                int j = (i + 1) % m;
                if (i > 0 || closed) outPts.AddRange(arc[i] ?? new List<double[]>());
                Line(tout[i][0], tout[i][1], tin[j][0], tin[j][1]);
            }
            if (!closed) outPts.Add(new[] { pts[m - 1][0], pts[m - 1][1] });
            // repeated points (a corner whose tangent point meets the next one's: a hairpin, a chute ending on its last corner) dropped
            var o = new List<double[]>();
            foreach (var q in outPts) if (o.Count == 0 || Hyp(q[0] - o[o.Count - 1][0], q[1] - o[o.Count - 1][1]) > 1e-6) o.Add(q);
            if (closed && o.Count > 1 && Hyp(o[0][0] - o[o.Count - 1][0], o[0][1] - o[o.Count - 1][1]) <= 1e-6) o.RemoveAt(o.Count - 1);
            return o;
        }

        /// The whoops' height over (x, z) in the Untamed frame (0 off every whoop strip). w = { x0, z0, x1, z1, half width, crest spacing,
        /// height }: crests every spacing ft from the start, the first and the last at half height, a 3 ft fade at the strip's sides.
        static double WhoopAt(double[][] whoops, double x, double z)
        {
            if (whoops == null) return 0;
            double best = 0;
            foreach (var w in whoops)
            {
                double dx = w[2] - w[0], dz = w[3] - w[1], len = Hyp(dx, dz), ux = dx / len, uz = dz / len;
                double t = (x - w[0]) * ux + (z - w[1]) * uz, off = Math.Abs(-(x - w[0]) * uz + (z - w[1]) * ux);
                double hw = w[4], sp = w[5], ht = w[6];
                if (t < 0 || t > len || off > hw) continue;
                int N = Math.Max(1, (int)Math.Round(len / sp));
                double ph = t * N / len;                            // troughs at whole numbers (both ends of the strip), crests at i + 0.5
                double v = (1 - Math.Cos(2 * Math.PI * ph)) / 2;
                int i = Math.Min(N - 1, (int)Math.Floor(ph));
                if (N > 2 && (i == 0 || i == N - 1)) v *= 0.5;      // the first and the last whoop at half height
                double side = Math.Min(1, (hw - off) / 3.0);        // a 3 ft fade at the strip's sides
                best = Math.Max(best, ht * v * side);
            }
            return best;
        }
        /// (compound-race) Row.hfWhoops added to a heightfield h (S x S, row 0 = max z) in the stage's frame (SrcShift).
        static (long, double) AddWhoops(UxLevelRow lv, double[][] whoops, int S, double x0, double z1, double res, Func<int, double> get, Action<int, double> set)
        {
            var (fdx, fdz) = UxCommon.SrcShift(lv); long n = 0; double most = 0;
            foreach (var w in whoops)
            {
                double ax = w[0], az = w[1], bx = w[2], bz = w[3], hw = w[4];
                int c0 = Math.Max(0, (int)((Math.Min(ax, bx) + fdx - hw - x0) / res)), c1 = Math.Min(S - 1, (int)((Math.Max(ax, bx) + fdx + hw - x0) / res) + 1);
                int r0 = Math.Max(0, (int)((z1 - Math.Max(az, bz) - fdz - hw) / res)), r1 = Math.Min(S - 1, (int)((z1 - Math.Min(az, bz) - fdz + hw) / res) + 1);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        double ux = x0 + c * res - fdx, uz = z1 - r * res - fdz;
                        double v = WhoopAt(new[] { w }, ux, uz);
                        if (v <= 0) continue;
                        int i = r * S + c; set(i, get(i) + v); n++; most = Math.Max(most, v);
                    }
            }
            return (n, most);
        }

        /// A node of the path rule: centre, travel direction, edges (22 / 23) and outer points (44 / 45), Untamed frame.
        /// (compound-race) how far a lap node looks sideways for a Row.pathBounds line (ft)
        const double BOUND_RAY_FT = 110.0;
        sealed class P { public double x, z, y, tx, tz, lx, lz, ly, rx, rz, ry, lxo, lzo, lyo, rxo, rzo, ryo, hL, hR; }

        static Geo BuildPath(UxDiscLevel disc, Row row, CancellationToken cancel)
        {
            var lv = disc.lv; string sn = lv.shortName;
            if (row.kind != KIND_NATIONAL) throw new UxException(sn + ": the path rule writes laps only");
            if (row.pathLap == null || row.pathChute == null || row.gateAt == null || row.finishAt == null || row.pathHalfFt <= 0)
                throw new UxException(sn + ": the path rule needs pathLap, pathChute, gateAt, finishAt and pathHalfFt");
            // the terrain collision (heights)
            UxEntity terr = null;
            foreach (var s in UxXScene.Load(disc.ReadFile("scene", cancel)))
                foreach (var e in s.Entities())
                    if (terr == null && e.type == "TerrainRSData" && s.Short(lv.disc) == "Base") terr = e;
            if (terr == null) throw new UxException(sn + ": no TerrainRSData in Base");
            string cAsset = (terr.props.Get("TerrainCollisionAsset") as JObj)?.Get("asset") as string ?? throw new UxException(sn + ": no TerrainCollisionAsset");
            var C = UxTerrain.ReadTrncol(disc.Read(cAsset, "trncol", cancel));
            double half = row.pathHalfFt, halfC = row.pathChuteHalfFt > 0 ? row.pathChuteHalfFt : row.pathHalfFt;
            double Ground(double x, double z) => (TrncolTop(C, x, z) ?? throw new UxException(sn + ": no terrain under Untamed (" + R1(x) + ", " + R1(z) + ")")) + WhoopAt(row.hfWhoops, x, z);

            // the dense lines: the lap rotated to start at the sample nearest the chute's end (the merge)
            var lapD = Fillet(row.pathLap, true, sn + " lap");
            var chD = Fillet(row.pathChute, false, sn + " chute");
            var merge = chD[chD.Count - 1];
            {
                int ib = 0; double db = double.MaxValue;
                for (int i = 0; i < lapD.Count; i++) { double d = Hyp(lapD[i][0] - merge[0], lapD[i][1] - merge[1]); if (d < db) { db = d; ib = i; } }
                if (db > 2.5) throw new UxException(sn + ": the chute ends " + R1(db) + " ft off the lap");
                var rot = new List<double[]>(lapD.Count); for (int i = 0; i < lapD.Count; i++) rot.Add(lapD[(ib + i) % lapD.Count]);
                lapD = rot; lapD[0] = new[] { merge[0], merge[1] };
            }
            // nodes evenly spaced (NODE_FT) along each line; the chute's last node = the lap's node 0
            List<double[]> Nodes(List<double[]> D, bool closed, out double len)
            {
                int m = D.Count; var S = new double[m + 1]; int segs = closed ? m : m - 1;
                for (int i = 0; i < segs; i++) S[i + 1] = S[i] + Hyp(D[(i + 1) % m][0] - D[i][0], D[(i + 1) % m][1] - D[i][1]);
                len = S[segs]; int n = Math.Max(2, (int)Math.Round(len / NODE_FT)); var o = new List<double[]>();
                int j = 0;
                for (int k = 0; k < (closed ? n : n + 1); k++)
                {
                    double t = len * k / n;
                    while (j < segs - 1 && S[j + 1] < t) j++;
                    double f = (t - S[j]) / Math.Max(1e-12, S[j + 1] - S[j]);
                    var a = D[j]; var b = D[(j + 1) % m];
                    o.Add(new[] { a[0] + f * (b[0] - a[0]), a[1] + f * (b[1] - a[1]) });
                }
                return o;
            }
            var LP = Nodes(lapD, true, out double lapLine); var CP = Nodes(chD, false, out double chLine);
            int n = LP.Count, nc = CP.Count - 1;
            CP[nc] = new[] { LP[0][0], LP[0][1] };

            // per node: centre, edges (fixed half width), heights, travel direction
            double outFt = row.edgeMarkers != null && row.edgeMarkers.boundaryOutsideFt > 0 ? row.edgeMarkers.offsetFt + row.edgeMarkers.boundaryOutsideFt : 0;
            // the chute's half width along it (ft from its start): Row.pathGateHalfFt round the gate (from the chute's start to 20 ft past
            // G8), narrowing linearly over pathGateTaperFt to the chute's own (the 16-lane gate's template lanes span ~68 ft)
            double sGate = 0; { int kg = 0; double db = double.MaxValue; for (int k = 0; k <= nc; k++) { double d = Hyp(CP[k][0] - row.gateAt[0], CP[k][1] - row.gateAt[1]); if (d < db) { db = d; kg = k; } } sGate = chLine * kg / nc; }
            double HalfC(double sAlong)
            {
                if (row.pathGateHalfFt <= halfC) return halfC;
                double a = sGate + (row.pathGateHoldFt > 0 ? row.pathGateHoldFt : 20.0), b = a + Math.Max(1.0, row.pathGateTaperFt);
                return sAlong <= a ? row.pathGateHalfFt : sAlong >= b ? halfC : row.pathGateHalfFt + (halfC - row.pathGateHalfFt) * (sAlong - a) / (b - a);
            }
            // the lap's half widths per node and side (Row.pathWiden: a box's widths, tapered linearly over pathWidenTaperFt of lap)
            var hl = new double[n]; var hr = new double[n]; var bndL = new double[n]; var bndR = new double[n];
            {
                var tl = new double[n]; var tr = new double[n]; var fixedL = new bool[n]; var fixedR = new bool[n];
                for (int k = 0; k < n; k++)
                {
                    tl[k] = tr[k] = half;
                    if (row.pathWiden != null)
                        foreach (var zn in row.pathWiden)
                            if (LP[k][0] >= zn[0] && LP[k][0] <= zn[2] && LP[k][1] >= zn[1] && LP[k][1] <= zn[3])
                            { if (zn[4] > 0) tl[k] = zn[4]; if (zn[5] > 0) tr[k] = zn[5]; }
                    Bounds(LP, true, k, 1, tl, tr, fixedL, fixedR, bndL, bndR);
                }
                double step = lapLine / n, taper = row.pathWidenTaperFt > 0 ? row.pathWidenTaperFt : 30.0; int w = (int)Math.Ceiling(taper / step);
                for (int k = 0; k < n; k++)
                {
                    double dl = 0, dr = 0;      // the nearby change of largest size (wider or narrower), faded with the distance
                    for (int j = -w; j <= w; j++)
                    {
                        int q = ((k + j) % n + n) % n; double f = 1 - Math.Abs(j) * step / taper; if (f <= 0) continue;
                        double vl = fixedL[q] ? 0 : (tl[q] - half) * f, vr = fixedR[q] ? 0 : (tr[q] - half) * f;
                        if (Math.Abs(vl) > Math.Abs(dl)) dl = vl; if (Math.Abs(vr) > Math.Abs(dr)) dr = vr;
                    }
                    hl[k] = fixedL[k] ? tl[k] : half + dl; hr[k] = fixedR[k] ? tr[k] : half + dr;
                }
                if (row.pathBounds != null) { InnerClamp(LP, true, hl, hr); Convexify(LP, true, hl, hr); }
            }
            // (Row.pathBounds) node k of a line: each boundary line meeting its sideways ray (BOUND_RAY_FT) sets that side's half width (the
            // boundary on the line: less the stakes' and the boundary's outset); |side| 2: fixed (not tapered, and no taper source); |side| 3:
            // the off-track boundary only (44 / 45; the edges 22 / 23 the AI steers by stay);
            // Row.pathBoundsAt limits a line to the nodes in a box of the lap (1) or the chute (2); without it the line acts on the lap only
            void Bounds(List<double[]> pts, bool closed, int k, int target, double[] tl, double[] tr, bool[] fixedL, bool[] fixedR, double[] bndL = null, double[] bndR = null)
            {
                if (row.pathBounds == null) return;
                int m = pts.Count;
                var pa = closed ? pts[(k - 1 + m) % m] : pts[Math.Max(0, k - 1)]; var pb = closed ? pts[(k + 1) % m] : pts[Math.Min(m - 1, k + 1)];
                double tx = pb[0] - pa[0], tz = pb[1] - pa[1], tl0 = Hyp(tx, tz); if (tl0 < 1e-9) return; tx /= tl0; tz /= tl0;
                for (int bi = 0; bi < row.pathBounds.Length; bi++)
                {
                    var bd = row.pathBounds[bi]; var at = row.pathBoundsAt != null && bi < row.pathBoundsAt.Length ? row.pathBoundsAt[bi] : null;
                    if (at == null ? target != 1 : (int)at[4] != target || pts[k][0] < at[0] || pts[k][0] > at[2] || pts[k][1] < at[1] || pts[k][1] > at[3]) continue;
                    double sg = bd[0] > 0 ? 1 : -1, dx = -tz * sg, dz = tx * sg, best = double.MaxValue;
                    for (int i = 1; i + 3 < bd.Length; i += 2)
                    {   // the ray (pts[k] + t d) against the segment (bd[i], bd[i+1]) .. (bd[i+2], bd[i+3])
                        double ex = bd[i + 2] - bd[i], ez = bd[i + 3] - bd[i + 1], den = dx * ez - dz * ex;
                        if (Math.Abs(den) < 1e-9) continue;
                        double wx = bd[i] - pts[k][0], wz = bd[i + 1] - pts[k][1];
                        double t = (wx * ez - wz * ex) / den, u = (wx * dz - wz * dx) / den;
                        if (t > 0 && t <= BOUND_RAY_FT && u >= 0 && u <= 1) best = Math.Min(best, t);
                    }
                    if (best == double.MaxValue) continue;
                    double hw = Math.Max(4.0, best - outFt); bool fx = Math.Abs(bd[0]) > 1.5;
                    if (Math.Abs(bd[0]) > 2.5 && bndL != null) { if (sg > 0) bndL[k] = hw; else bndR[k] = hw; continue; }   // |side| 3: the boundary only
                    if (sg > 0) { tl[k] = hw; fixedL[k] |= fx; } else { tr[k] = hw; fixedR[k] |= fx; }
                }
            }
            // then every segment convex as the core tests it (below): of a segment that is not, the side whose two widths differ most loses
            // 10 % of the wider one, until none is left (where drawn lines meet a turn; the straights' corridors still reach the line)
            void Convexify(List<double[]> pts, bool closed, double[] hL, double[] hR)
            {
                int m = pts.Count, segs = closed ? m : m - 1;
                double[] Nrm(int k)
                {
                    var a = closed ? pts[(k - 1 + m) % m] : pts[Math.Max(0, k - 1)]; var b = closed ? pts[(k + 1) % m] : pts[Math.Min(m - 1, k + 1)];
                    double tx = b[0] - a[0], tz = b[1] - a[1], l = Hyp(tx, tz); return new[] { -tz / l, tx / l };
                }
                bool Ok(int k)
                {   // the edges (22 / 23) and the outer points (44 / 45, the off-track test's)
                    int k1 = (k + 1) % m; var na = Nrm(k); var nb = Nrm(k1); var a = pts[k]; var b = pts[k1];
                    foreach (double o in new[] { 0.0, outFt })
                    {
                        double[] qx = { a[0] + (hL[k] + o) * na[0], b[0] + (hL[k1] + o) * nb[0], b[0] - (hR[k1] + o) * nb[0], a[0] - (hR[k] + o) * na[0] };
                        double[] qz = { a[1] + (hL[k] + o) * na[1], b[1] + (hL[k1] + o) * nb[1], b[1] - (hR[k1] + o) * nb[1], a[1] - (hR[k] + o) * na[1] };
                        for (int e = 0; e < 4; e++)
                            for (int v = 0; v < 4; v++)
                                if (v != e && v != (e + 1) % 4 && (qz[v] - qz[e]) * (qx[e] - qx[(e + 1) % 4]) + (qx[v] - qx[e]) * (qz[(e + 1) % 4] - qz[e]) < 1e-3) return false;
                    }
                    return true;
                }
                for (int pass = 0; pass < 400; pass++)
                {
                    bool any = false;
                    for (int k = 0; k < segs; k++)
                    {
                        if (Ok(k)) continue;
                        any = true; int k1 = (k + 1) % m;
                        var h = Math.Abs(hL[k] - hL[k1]) >= Math.Abs(hR[k] - hR[k1]) ? hL : hR; int w = h[k] >= h[k1] ? k : k1;
                        h[w] = Math.Max(4.0, h[w] * 0.9);
                    }
                    if (!any) return;
                }
            }
            // a segment stays convex only while the inside of a turn is narrower than its radius: the inner side (boundary included) kept
            // 1 ft inside the radius through the node's neighbours (a drawn boundary past a turn's centre is left to the straights' corridors)
            void InnerClamp(List<double[]> pts, bool closed, double[] hL, double[] hR)
            {
                int m = pts.Count;
                for (int k = 0; k < m; k++)
                {
                    if (!closed && (k == 0 || k == m - 1)) continue;
                    var a = pts[(k - 1 + m) % m]; var b = pts[k]; var c = pts[(k + 1) % m];
                    double ab = Hyp(b[0] - a[0], b[1] - a[1]), bc = Hyp(c[0] - b[0], c[1] - b[1]), ca = Hyp(a[0] - c[0], a[1] - c[1]);
                    double cr = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]);
                    if (Math.Abs(cr) < 1e-6) continue;
                    double R = ab * bc * ca / (2 * Math.Abs(cr)), lim = Math.Max(4.0, R - outFt - 1.0);
                    if (cr > 0) hL[k] = Math.Min(hL[k], lim); else hR[k] = Math.Min(hR[k], lim);
                }
            }
            P[] Make(List<double[]> pts, bool closed, Func<int, double> halfAt, Func<int, double> halfRAt = null, double[] outL = null, double[] outR = null)
            {
                int m = pts.Count; var o = new P[m];
                for (int k = 0; k < m; k++)
                {
                    var a = closed ? pts[(k - 1 + m) % m] : pts[Math.Max(0, k - 1)]; var b = closed ? pts[(k + 1) % m] : pts[Math.Min(m - 1, k + 1)];
                    double tx = b[0] - a[0], tz = b[1] - a[1], tl = Hyp(tx, tz); tx /= tl; tz /= tl;
                    double nx = -tz, nz = tx, x = pts[k][0], z = pts[k][1], hL = halfAt(k), hR = halfRAt != null ? halfRAt(k) : hL;
                    var p = new P { x = x, z = z, tx = tx, tz = tz, lx = x + hL * nx, lz = z + hL * nz, rx = x - hR * nx, rz = z - hR * nz, hL = hL, hR = hR };
                    p.y = Ground(x, z); p.ly = Ground(p.lx, p.lz); p.ry = Ground(p.rx, p.rz);
                    double oL = Math.Max(hL, outL != null ? outL[k] : 0) + outFt, oR = Math.Max(hR, outR != null ? outR[k] : 0) + outFt;
                    p.lxo = x + oL * nx; p.lzo = z + oL * nz; p.rxo = x - oR * nx; p.rzo = z - oR * nz;
                    p.lyo = outFt > 0 ? (TrncolTop(C, p.lxo, p.lzo) ?? p.ly) : p.ly; p.ryo = outFt > 0 ? (TrncolTop(C, p.rxo, p.rzo) ?? p.ry) : p.ry;
                    o[k] = p;
                }
                return o;
            }
            var cl = new double[nc + 1]; var cr = new double[nc + 1];
            {
                var fl = new bool[nc + 1]; var fr = new bool[nc + 1];
                for (int k = 0; k <= nc; k++) { cl[k] = cr[k] = HalfC(chLine * k / nc); Bounds(CP, false, k, 2, cl, cr, fl, fr); }
                if (row.pathBounds != null) { InnerClamp(CP, false, cl, cr); Convexify(CP, false, cl, cr); }
            }
            var lap = Make(LP, true, k => hl[k], k => hr[k], bndL, bndR); var ch = Make(CP, false, k => cl[k], k => cr[k]);
            long filled = 0;
            if (row.pathTurnFill != null)
                for (int k = 0; k < n; k++)
                    for (int i = 0; i + 5 < row.pathTurnFill.Length; i += 6)
                    {   // (Row.pathTurnFill) every lap node in the fill's box: the side facing the fill point has its outer point (44 / 45) ON
                        // it, bit for bit, so those segments are triangles meeting there (the core lets an edge of two equal points not limit a
                        // segment); the point lies on the drawn boundary where the two straights' corridors meet, so the boundary stays a line
                        var fb = row.pathTurnFill;
                        if (lap[k].x < fb[i + 2] || lap[k].x > fb[i + 4] || lap[k].z < fb[i + 3] || lap[k].z > fb[i + 5]) continue;
                        double fx = fb[i], fz = fb[i + 1], vx = fx - lap[k].x, vz = fz - lap[k].z, dv = Hyp(vx, vz);
                        if (dv < 1) continue;
                        double side = (vz * lap[k].tx - vx * lap[k].tz) / dv;          // the left normal (-tz, tx) . v
                        double fy = TrncolTop(C, fx, fz) ?? lap[k].y;
                        if (side > 0) { lap[k].lxo = fx; lap[k].lzo = fz; lap[k].lyo = fy; } else { lap[k].rxo = fx; lap[k].rzo = fz; lap[k].ryo = fy; }
                        filled++; break;
                    }
            double HalfCk(int k) => HalfC(chLine * k / nc);
            // the merge node: the lap's own (the chute's last node repeats it)
            ch[nc] = lap[0];
            cancel.ThrowIfCancellationRequested();

            // the lines: G9 on the lap nearest finishAt; G10 / G35 a third and two thirds of the lap past it; G8 in the chute nearest gateAt, G43 gridBackFt behind it
            int Nearest(P[] a, double[] at, int lo, int hi) { int ib = lo; double db = double.MaxValue; for (int k = lo; k <= hi; k++) { double d = Hyp(a[k].x - at[0], a[k].z - at[1]); if (d < db) { db = d; ib = k; } } return ib; }
            int k9 = Nearest(lap, row.finishAt, 0, n - 1), k10 = (k9 + (int)Math.Round(n / 3.0)) % n, k35 = (k9 + (int)Math.Round(2 * n / 3.0)) % n;
            int k8 = Nearest(ch, row.gateAt, 0, nc), k43 = k8 - (int)Math.Round(row.gridBackFt / (chLine / nc));
            if (!(0 < k43 && k43 < k8 && k8 < nc)) throw new UxException(sn + ": the start lines do not fit the chute (G43 " + k43 + ", G8 " + k8 + ", " + nc + " chute segments)");

            double SegL(int k) { int j = (k + 1) % n; return Hyp(lap[j].x - lap[k].x, lap[j].z - lap[k].z); }
            double SegC(int k) => Hyp(ch[k + 1].x - ch[k].x, ch[k + 1].z - ch[k].z);
            double lapLen = 0; for (int k = 0; k < n; k++) lapLen += SegL(k);
            double chLen = 0; for (int k = 0; k < nc; k++) chLen += SegC(k);
            var f25L = new double[n]; { double v = 0; for (int j = 0; j < n; j++) { int k = ((k9 - j) % n + n) % n; f25L[k] = v; v += SegL((k - 1 + n) % n); } }
            var f25C = new double[nc + 1]; { f25C[nc] = f25L[0]; for (int k = nc - 1; k >= 0; k--) f25C[k] = f25C[k + 1] + SegC(k); }

            // the template's stock forms
            var tsp = UxTdf07.Split(disc.ReadTdf(row.template ?? PATH_TEMPLATE, cancel));
            UxTdf07.Structure(tsp.items, out var tglob, out var tsecs);
            if (tsecs.Count < 2) throw new UxException(row.template + ": fewer than two sections");
            byte[] tLine = UxTdf07.First(tglob, 9) ?? throw new UxException(row.template + ": no finish line");
            byte[] Need(UxTdfSection s, uint id) => UxTdf07.First(s.fields, id) ?? throw new UxException(row.template + ": a section has no field " + id);
            byte[] c18 = Need(tsecs[0], 18), c19 = Need(tsecs[0], 19), l18 = Need(tsecs[1], 18), l19 = Need(tsecs[1], 19);

            byte[] Vec(double x, double y, double z) { var b = new byte[12]; UxBin.PutF32(b, 0, (float)x, true); UxBin.PutF32(b, 4, (float)y, true); UxBin.PutF32(b, 8, (float)z, true); return b; }
            byte[] F(double v) { var b = new byte[4]; UxBin.PutF32(b, 0, (float)v, true); return b; }
            byte[] U(uint v) { var b = new byte[4]; UxBin.PutU32(b, 0, v, true); return b; }
            byte[] Link(uint a, uint b) { var o = new byte[8]; UxBin.PutU32(o, 0, a, true); UxBin.PutU32(o, 4, b, true); return o; }
            byte[] Grid(uint fill) { var g = new byte[136]; UxBin.PutU32(g, 0, 8, true); UxBin.PutU32(g, 4, 4, true); for (int i = 0; i < 32; i++) UxBin.PutU32(g, 8 + 4 * i, fill, true); return g; }
            const uint NEG1 = 0xBF800000u;
            byte[] GridF(double v) { var g = new byte[136]; UxBin.PutU32(g, 0, 8, true); UxBin.PutU32(g, 4, 4, true); for (int i = 0; i < 32; i++) UxBin.PutF32(g, 8 + 4 * i, (float)v, true); return g; }
            // the lap's own AI speed caps (grid 29; Row.slowZones { Untamed x, z, radius ft, speed ft/s }, braking ramps before them at
            // Row.brakeFtS2): the AI limits stage only lowers them further. The double's lip on B: at race speed the AI flew ~150 ft to flat
            // ground and landed in the next hairpin
            var vcap = new double[n]; long capped = 0;
            if (row.slowZones != null)
            {
                for (int k = 0; k < n; k++)
                {
                    vcap[k] = double.MaxValue;
                    foreach (var zn in row.slowZones) if (Hyp(lap[k].x - zn[0], lap[k].z - zn[1]) <= zn[2]) vcap[k] = Math.Min(vcap[k], zn[3]);
                }
                double br = row.brakeFtS2 > 0 ? row.brakeFtS2 : 20.0;
                for (int pass = 0; pass < 2; pass++)
                    for (int k = n - 1; k >= 0; k--) { int j = (k + 1) % n; vcap[k] = Math.Min(vcap[k], Math.Sqrt(vcap[j] * vcap[j] + 2 * br * SegL(k))); }
                for (int k = 0; k < n; k++) { if (vcap[k] >= WP_V_CEIL_FTS) vcap[k] = 0; else capped++; }
            }
            List<UxTdfItem> Node(P p, double seg, double f25, bool last, double dirx, double dirz, double cap = 0)
            {
                var items = new List<UxTdfItem>
                {
                    new UxTdfItem(20, 0, new byte[0]),
                    new UxTdfItem(21, UxTdf07.VEC3, Vec(p.x, p.y, p.z)),
                    new UxTdfItem(22, UxTdf07.VEC3, Vec(p.lx, p.ly, p.lz)),
                    new UxTdfItem(23, UxTdf07.VEC3, Vec(p.rx, p.ry, p.rz)),
                    new UxTdfItem(26, UxTdf07.VEC3, Vec(dirx, 0, dirz)),
                    new UxTdfItem(24, 4, F(last ? 0.0 : seg)),
                    new UxTdfItem(25, 4, F(f25)),
                    new UxTdfItem(27, 4, U(0)), new UxTdfItem(37, 4, U(0)),
                    new UxTdfItem(28, 136, Grid(0)), new UxTdfItem(29, 136, cap > 0 ? GridF(cap) : Grid(NEG1)),
                    new UxTdfItem(33, 136, Grid(0)), new UxTdfItem(34, 136, Grid(0)), new UxTdfItem(40, 136, Grid(0)),
                };
                if (outFt > 0) items.InsertRange(4, new[] { new UxTdfItem(44, UxTdf07.VEC3, Vec(p.lxo, p.lyo, p.lzo)), new UxTdfItem(45, UxTdf07.VEC3, Vec(p.rxo, p.ryo, p.rzo)) });
                return items;
            }
            UxTdfSection Sec(uint kind, double len, byte[] s18, byte[] s19, List<uint> next, List<uint> prev)
            {
                var s = new UxTdfSection { head = new UxTdfItem(11, 0, new byte[0]) };
                s.fields.Add(new UxTdfItem(13, 4, F(len))); s.fields.Add(new UxTdfItem(17, 4, U(kind)));
                s.fields.Add(new UxTdfItem(18, 136, (byte[])s18.Clone())); s.fields.Add(new UxTdfItem(19, 136, (byte[])s19.Clone()));
                s.fields.Add(new UxTdfItem(42, 4, U(0)));
                s.fields.Add(new UxTdfItem(12, 4, U((uint)next.Count))); for (int i = 0; i < next.Count; i++) s.fields.Add(new UxTdfItem(14, 8, Link((uint)i, next[i])));
                s.fields.Add(new UxTdfItem(15, 4, U((uint)prev.Count))); for (int i = 0; i < prev.Count; i++) s.fields.Add(new UxTdfItem(16, 8, Link((uint)i, prev[i])));
                return s;
            }
            // section 0: the chute (kind 4) into the lap
            var s0 = Sec(4, chLen, c18, c19, new List<uint> { 1 }, new List<uint>());
            for (int k = 0; k <= nc; k++)
            {
                bool last = k == nc; double dx = last ? ch[k].x - ch[k - 1].x : ch[k + 1].x - ch[k].x, dz = last ? ch[k].z - ch[k - 1].z : ch[k + 1].z - ch[k].z, dl = Hyp(dx, dz);
                s0.nodes.Add(Node(ch[k], last ? 0 : SegC(k), f25C[k], last, dx / dl, dz / dl));
            }
            // section 1: the closed lap (node n = node 0)
            var s1 = Sec(0, lapLen, l18, l19, new List<uint> { 1 }, new List<uint> { 0, 1 });
            for (int k = 0; k <= n; k++)
            {
                int kk = k % n, j = (kk + 1) % n; bool last = k == n;
                double dx = last ? lap[kk].x - lap[(kk - 1 + n) % n].x : lap[j].x - lap[kk].x, dz = last ? lap[kk].z - lap[(kk - 1 + n) % n].z : lap[j].z - lap[kk].z, dl = Hyp(dx, dz);
                s1.nodes.Add(Node(lap[kk], SegL(kk), f25L[kk], last, dx / dl, dz / dl, vcap[kk]));
            }
            var secs = new List<UxTdfSection> { s0, s1 };
            byte[] LineAt(P p, double dirx, double dirz, uint sec, uint node, double half)
            {
                var raw = (byte[])tLine.Clone();
                UxBin.PutF32(raw, 0, (float)p.x, true); UxBin.PutF32(raw, 4, (float)p.y, true); UxBin.PutF32(raw, 8, (float)p.z, true);
                UxBin.PutF32(raw, 16, (float)dirx, true); UxBin.PutF32(raw, 20, 0f, true); UxBin.PutF32(raw, 24, (float)dirz, true);
                UxBin.PutF32(raw, 32, (float)(half + LINE_PAD_FT), true);
                raw[36] = 1;
                UxBin.PutU32(raw, 40, sec, true); UxBin.PutU32(raw, 44, node, true);
                return raw;
            }
            byte[] LapLine(int k) => LineAt(lap[k], lap[k].tx, lap[k].tz, 1, (uint)k, Math.Max(hl[k], hr[k]));
            byte[] ChLine(int k) => LineAt(ch[k], ch[k].tx, ch[k].tz, 0, (uint)k, HalfCk(k));
            var w36 = new byte[36]; UxBin.PutU32(w36, 0, 8, true); for (int i = 0; i < 8; i++) UxBin.PutF32(w36, 4 + 4 * i, (float)row.offtrackFt, true);
            var glob = new List<UxTdfItem>();
            foreach (var g in tglob)
            {
                switch (g.id)
                {
                    case 31: glob.Add(new UxTdfItem(31, 4, U(UxEvent.NATIONAL_TRACK_TYPE))); break;
                    case 7: glob.Add(new UxTdfItem(7, 4, U(0))); break;         // the stadium form: the first crossing of the finish ends lap 1
                    case 4: glob.Add(new UxTdfItem(4, 4, F(chLen))); break;     // the stadium form: the chute's length
                    case 5: glob.Add(new UxTdfItem(5, 4, F(lapLen))); break;
                    case 36: glob.Add(new UxTdfItem(36, 36, w36)); break;
                    case 8: case 9: case 10: case 35: case 43: break;
                    default: glob.Add(g); break;
                }
            }
            glob.Add(new UxTdfItem(9, 48, LapLine(k9))); glob.Add(new UxTdfItem(8, 48, ChLine(k8))); glob.Add(new UxTdfItem(10, 48, LapLine(k10)));
            glob.Add(new UxTdfItem(35, 48, LapLine(k35))); glob.Add(new UxTdfItem(43, 48, ChLine(k43)));
            var hdr = new uint[] { (uint)(nc + 1 + n + 1), 2, 2, 2, tsp.hdr[4], tsp.hdr[5] };
            byte[] tdf = UxTdf07.Join(hdr, tsp.path, UxTdf07.Flatten(glob, secs), false);
            var bad = UxTdf07.WalkCheck(hdr, UxTdf07.Split(tdf).items);
            if (bad.Count > 0) throw new UxException(sn + ": the synthesised tdf does not walk: " + string.Join("; ", bad));

            // every segment convex as the core tests it (race_track.c rx_track_segment_contains)
            var badSeg = new List<object>();
            double Side(double ax, double az, double bx, double bz, double px, double pz) => (pz - az) * (ax - bx) + (px - ax) * (bz - az);
            void Convex(P a, P b, string what, int k)
            {
                double[] qx = { a.lx, b.lx, b.rx, a.rx }, qz = { a.lz, b.lz, b.rz, a.rz };
                for (int e = 0; e < 4; e++)
                    for (int v = 0; v < 4; v++)
                        if (Side(qx[e], qz[e], qx[(e + 1) % 4], qz[(e + 1) % 4], qx[v], qz[v]) < -1e-6) { badSeg.Add(new JObj().Set("line", what).Set("node", (long)k).Set("untamed", new List<object> { R1(a.x), R1(a.z) })); return; }
            }
            for (int k = 0; k < n; k++) Convex(lap[k], lap[(k + 1) % n], "lap", k);
            for (int k = 0; k < nc; k++) Convex(ch[k], ch[k + 1], "chute", k);
            if (badSeg.Count > 0) throw new UxException(sn + ": " + badSeg.Count + " segments are not convex as the core tests them: " + UxJson.Dumps(badSeg, -1));

            // the markers: both edges of both lines at spacingFt, offsetFt outside the edge; none inside the corridor, near the gate or the finish
            List<double[]> markers = null; JObj mkRec = null;
            if (row.edgeMarkers != null)
            {
                var em = row.edgeMarkers; markers = new List<double[]>();
                var all = new List<P>(lap); all.AddRange(ch);
                bool InCorridor(double x, double z)
                {   // within the corridor (+1 ft) of any centre-line segment (the lap's: the half width of the side the point is on)
                    bool Near(P a, P b, double ring)
                    {
                        double dx = b.x - a.x, dz = b.z - a.z, l2 = dx * dx + dz * dz, t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((x - a.x) * dx + (z - a.z) * dz) / l2));
                        return Hyp(a.x + t * dx - x, a.z + t * dz - z) < ring - 1.0;
                    }
                    // the lap: beside a segment only (a strip, no round ends: round a turn the inner side reaches far past the next node)
                    for (int k = 0; k < n; k++)
                    {
                        var a = lap[k]; var b = lap[(k + 1) % n];
                        double dx = b.x - a.x, dz = b.z - a.z, l2 = dx * dx + dz * dz; if (l2 < 1e-9) continue;
                        double t = ((x - a.x) * dx + (z - a.z) * dz) / l2; if (t < 0 || t > 1) continue;
                        double side = ((x - a.x) * -dz + (z - a.z) * dx) / Math.Sqrt(l2);
                        double ring = (side >= 0 ? a.hL + t * (b.hL - a.hL) : a.hR + t * (b.hR - a.hR)) + em.offsetFt;
                        if (Math.Abs(side) < ring - 1.0) return true;
                    }
                    for (int k = 0; k < nc; k++)
                    {   // the chute: its half width linear along the segment (a stake where the gate's width narrows stays outside the wider neighbour)
                        var a = ch[k]; var b = ch[k + 1];
                        double dx = b.x - a.x, dz = b.z - a.z, l2 = dx * dx + dz * dz, t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((x - a.x) * dx + (z - a.z) * dz) / l2));
                        double side = (x - a.x) * -dz + (z - a.z) * dx;
                        if (Near(a, b, (side >= 0 ? a.hL + t * (b.hL - a.hL) : a.hR + t * (b.hR - a.hR)) + em.offsetFt)) return true;
                    }
                    return false;
                }
                bool TooClose(double x, double z) { foreach (var q in markers) if (Hyp(q[0] - x, q[2] - z) < em.spacingFt * 0.45) return true; return false; }
                long dropCorr = 0, dropGate = 0, dropFinish = 0, dropClose = 0, dropSkip = 0, lines = 0;
                bool Skipped(double x, double z)
                {
                    if (row.pylonSkip != null) foreach (var b in row.pylonSkip) if (x >= b[0] && x <= b[2] && z >= b[1] && z <= b[3]) return true;
                    return false;
                }
                // along-line positions of G8 (chute) and G9 (lap)
                double sG8 = 0; for (int k = 0; k < k8; k++) sG8 += SegC(k);
                double sG9 = 0; for (int k = 0; k < k9; k++) sG9 += SegL(k);
                void Edge(List<double[]> D, bool closed, bool isLap)
                {
                    int m = D.Count;
                    foreach (int sg in new[] { 1, -1 })
                    {
                        double acc = em.spacingFt / 2, s = 0, px = double.NaN, pz = double.NaN;
                        int cnt = closed ? m + 1 : m;
                        for (int ii = 0; ii < cnt; ii++)
                        {
                            int i = ii % m; var a = D[i];
                            var pa = closed ? D[(i - 1 + m) % m] : D[Math.Max(0, i - 1)]; var pb = closed ? D[(i + 1) % m] : D[Math.Min(m - 1, i + 1)];
                            double tx = pb[0] - pa[0], tz = pb[1] - pa[1], tl = Hyp(tx, tz); tx /= tl; tz /= tl;
                            if (ii > 0) { var q = D[(ii - 1) % m]; s += Hyp(a[0] - q[0], a[1] - q[1]); }
                            double ring = isLap ? (sg > 0 ? hl : hr)[(int)Math.Round(s / lapLine * n) % n] + em.offsetFt : (sg > 0 ? cl : cr)[Math.Min(nc, (int)Math.Round(s / chLine * nc))] + em.offsetFt;
                            double x = a[0] - sg * tz * ring, z = a[1] + sg * tx * ring;
                            if (ii > 0) acc += Hyp(x - px, z - pz);
                            px = x; pz = z;
                            if (acc < em.spacingFt) continue;
                            acc = 0;
                            if (isLap) { double ds = Math.Abs(s - sG9); ds = Math.Min(ds, lapLen - ds); if (ds < em.finishClearFt) { dropFinish++; continue; } }
                            else if (s > sG8 - em.gateBackFt && s < sG8 + em.gateAheadFt) { dropGate++; continue; }
                            if (InCorridor(x, z)) { dropCorr++; continue; }
                            if (Skipped(x, z)) { dropSkip++; continue; }
                            if (TooClose(x, z)) { dropClose++; continue; }
                            double? gy = TrncolTop(C, x, z);
                            if (gy == null) throw new UxException(sn + ": edge marker at Untamed (" + R1(x) + ", " + R1(z) + ") has no terrain under it");
                            markers.Add(new[] { x, gy.Value, z, Math.Atan2(tx, tz) * 180 / Math.PI });
                        }
                    }
                }
                Edge(lapD, true, true); int onLap = markers.Count;
                Edge(chD, false, false); int onChute = markers.Count - onLap;
                long fixedN = 0;
                if (row.pylonFixed != null)
                {   // the owner's own set: exactly these stakes, each turned along the nearest centre-line node
                    markers.Clear(); onLap = onChute = 0;
                    for (int i = 0; i + 1 < row.pylonFixed.Length; i += 2)
                    {
                        double x = row.pylonFixed[i], z = row.pylonFixed[i + 1], db = double.MaxValue; P nb = null;
                        foreach (var q in all) { double dd = Hyp(q.x - x, q.z - z); if (dd < db) { db = dd; nb = q; } }
                        double? gy = TrncolTop(C, x, z);
                        if (gy == null) throw new UxException(sn + ": fixed stake (" + R1(x) + ", " + R1(z) + ") has no terrain under it");
                        markers.Add(new[] { x, gy.Value, z, Math.Atan2(nb.tx, nb.tz) * 180 / Math.PI }); fixedN++;
                    }
                }
                if (row.markerLines != null)
                    foreach (var ml in row.markerLines)
                    {
                        double dx = ml[2] - ml[0], dz = ml[3] - ml[1], len = Hyp(dx, dz); int k = Math.Max(1, (int)Math.Round(len / em.mouthSpacingFt));
                        for (int i = 0; i <= k; i++)
                        {
                            double x = ml[0] + dx * i / k, z = ml[1] + dz * i / k;
                            if (InCorridor(x, z)) { dropCorr++; continue; }
                            double? gy = TrncolTop(C, x, z);
                            if (gy == null) throw new UxException(sn + ": marker line point (" + R1(x) + ", " + R1(z) + ") has no terrain under it");
                            markers.Add(new[] { x, gy.Value, z, Math.Atan2(dx, dz) * 180 / Math.PI }); lines++;
                        }
                    }
                JObj wallRec = null; long stakes = markers.Count;
                if (IsBlockKind(em))
                {   // (tuff blocks) the stakes become walls of stock tuff blocks (UxAuthored.Markers.cs BlockWalls)
                    var (bp, br) = BlockWalls(em, markers, (x, z) => TrncolTop(C, x, z), sn);
                    markers = bp; wallRec = br;
                }
                mkRec = new JObj().Set("model", em.model).Set("spacing_ft", em.spacingFt).Set("offset_ft", em.offsetFt).Set("count", (long)markers.Count)
                    .Set("lap", (long)onLap).Set("chute", (long)onChute).Set("lines", lines).Set("fixed", fixedN)
                    .Set("dropped_in_corridor", dropCorr).Set("dropped_at_gate", dropGate).Set("dropped_at_finish", dropFinish).Set("dropped_too_close", dropClose).Set("dropped_in_skip_boxes", dropSkip)
                    .Set("boundary_outside_corridor_ft", outFt).Set("stakes", stakes).Set("block_walls", wallRec)
                    .Set("rule", "UxAuthored.Path: both edges of the lap and the chute at spacing_ft, offset_ft outside the corridor; none inside it, at the gate or the finish; plus Row.markerLines");
            }

            var geo = new Geo { tdf = tdf, trncol = C, markers = markers };
            geo.g9x = lap[k9].x; geo.g9y = lap[k9].y; geo.g9z = lap[k9].z; geo.g9fx = lap[k9].tx; geo.g9fz = lap[k9].tz;
            JObj LineRec(string what, P p, int sec, int k, double f25, double hw = 0) => new JObj().Set("what", what).Set("section", (long)sec).Set("node", (long)k)
                .Set("untamed", new List<object> { R1(p.x), R1(p.y), R1(p.z) }).Set("half_width_ft", hw > 0 ? hw : half).Set("to_finish_ft", R1(f25));
            geo.rec = new JObj().Set("rule", "UxAuthored.Path: the lap and the start chute laid by hand (filleted polylines), a fixed corridor")
                .Set("lap_ft", R1(lapLen)).Set("chute_ft", R1(chLen)).Set("nodes", (long)n).Set("chute_nodes", (long)(nc + 1)).Set("half_width_ft", half).Set("chute_half_width_ft", halfC).Set("gate_half_width_ft", HalfCk(k8))
                .Set("sections", new List<object> { new JObj().Set("kind", 4L).Set("nodes", (long)(nc + 1)).Set("length_ft", R1(chLen)), new JObj().Set("kind", 0L).Set("nodes", (long)(n + 1)).Set("length_ft", R1(lapLen)) })
                .Set("lines", new List<object> { LineRec("G9 finish", lap[k9], 1, k9, f25L[k9]), LineRec("G8 start (drop gate)", ch[k8], 0, k8, f25C[k8], HalfCk(k8)), LineRec("G43 back of the grid", ch[k43], 0, k43, f25C[k43], HalfCk(k43)),
                    LineRec("G10 checkpoint", lap[k10], 1, k10, f25L[k10]), LineRec("G35 checkpoint", lap[k35], 1, k35, f25L[k35]) })
                .Set("offtrack_window_ft", row.offtrackFt).Set("template", row.template ?? PATH_TEMPLATE)
                .Set("authored", new JObj().Set("table", "UxAuthored.Rows").Set("kind", row.kind).Set("line", row.line));
            if (row.slowZones != null) geo.rec.Set("ai_speed_caps", new JObj().Set("zones", (long)row.slowZones.Length).Set("nodes_capped", capped).Set("brake_ft_s2", row.brakeFtS2 > 0 ? row.brakeFtS2 : 20.0));
            if (mkRec != null)
            {
                var poses = new List<object>(); foreach (var q in markers) poses.Add(new List<object> { R1(q[0]), R1(q[2]) });
                geo.rec.Set("edge_markers", mkRec.Set("untamed_xz", poses));
            }
            {   // the centre lines (Untamed x, z per node): previews and probes
                var lp = new List<object>(); foreach (var q in lap) lp.Add(new List<object> { R1(q.x), R1(q.z) });
                var cp = new List<object>(); foreach (var q in ch) cp.Add(new List<object> { R1(q.x), R1(q.z) });
                geo.rec.Set("lap_untamed_xz", lp).Set("chute_untamed_xz", cp);
                if (outFt > 0)
                {   // the race boundary (the nodes' items 44 / 45) per line and side, for maps
                    List<object> B(IEnumerable<P> ps, bool left) { var o = new List<object>(); foreach (var q in ps) o.Add(new List<object> { R1(left ? q.lxo : q.rxo), R1(left ? q.lzo : q.rzo) }); return o; }
                    geo.rec.Set("boundary_untamed_xz", new JObj().Set("lap_left", B(lap, true)).Set("lap_right", B(lap, false)).Set("chute_left", B(ch, true)).Set("chute_right", B(ch, false)));
                }
            }
            if (row.pathWiden != null)
            {
                double wmax = 0; long wn = 0; for (int k = 0; k < n; k++) { wmax = Math.Max(wmax, Math.Max(hl[k], hr[k])); if (hl[k] > half || hr[k] > half) wn++; }
                geo.rec.Set("widened", new JObj().Set("zones", (long)row.pathWiden.Length).Set("nodes", wn).Set("max_half_ft", R1(wmax)).Set("taper_ft", row.pathWidenTaperFt > 0 ? row.pathWidenTaperFt : 30.0));
            }
            if (row.hfWhoops != null) geo.rec.Set("whoops", new JObj().Set("strips", (long)row.hfWhoops.Length).Set("rule", "UxAuthored.Row.hfWhoops: cosine whoops added to the heightfield; the node heights carry them"));
            return geo;
        }
    }
}
