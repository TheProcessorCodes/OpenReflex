// MX vs ATV Untamed converter: the guide rule of the authored tracks (UxAuthored.LINE_GUIDE; agent greenfield-trail, 2026-11-22).
// A dirt trail or a road is not a ring round an
// off-surface centre (UxAuthored LINE_RING): it has junctions, spurs and crossings, and an open road has two ends. Here the centre line is
// the least-cost path over the surface raster through the row's guide points, in their order:
//   gaps       material gaps up to 2 x Row.closeFt wide are filled first (a closing by a disc: Untamed paints a trail's joins with a sliver of
//              grass between two pieces of the same material; the ground there is continuous)
//   path       on a coarse grid (GUIDE_CELL_FT) of the surface, 8-connected, every step costs its length x (1 + GUIDE_K_FT / clearance), the
//              clearance being the distance to the surface's edge: the path keeps to the middle and takes the branch the guide points name
//              (each guide point snapped to the clearest surface cell near it)
//   centre     the joined path resampled, smoothed and re-centred: each sample moved to the middle of the two edges found perpendicular on
//              the fine raster when both lie within Row.maxHalfFt (left alone where a junction opens one side), GUIDE_CENTRE_PASSES times
// The result is UxAuthored.Build's dense centre line D (DENSE_FT samples in travel order; a lap does not repeat its first sample). Used
// only by rows whose line is LINE_GUIDE: every other row is unchanged.
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxAuthored
    {
        public const double GUIDE_CELL_FT = 2.0, GUIDE_K_FT = 20.0, GUIDE_SNAP_FT = 60.0;
        public const int GUIDE_CENTRE_PASSES = 3, GUIDE_SMOOTH2 = 3;

        /// The surface triangles whose box meets the row's clip box (Untamed x0, x1, z0, z1).
        static List<int> ClipTris(List<int> tris, double[] V, int[] I, double[] box)
        {
            var o = new List<int>();
            foreach (int t in tris)
            {
                double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
                for (int k = 0; k < 3; k++) { int v = 3 * I[3 * t + k]; x0 = Math.Min(x0, V[v]); x1 = Math.Max(x1, V[v]); z0 = Math.Min(z0, V[v + 2]); z1 = Math.Max(z1, V[v + 2]); }
                if (x1 >= box[0] && x0 <= box[1] && z1 >= box[2] && z0 <= box[3]) o.Add(t);
            }
            return o;
        }
        /// Cells outside the clip box become off-surface; the surface box shrinks to the box.
        static void ClipRaster(Raster R, double[] box, ref double bx0, ref double bx1, ref double bz0, ref double bz1)
        {
            for (int r = 0; r < R.H; r++)
                for (int c = 0; c < R.W; c++)
                {
                    double px = R.x0 + (c + 0.5) * R.res, pz = R.z1 - (r + 0.5) * R.res;
                    if (px < box[0] || px > box[1] || pz < box[2] || pz > box[3]) R.y[r * R.W + c] = float.NaN;
                }
            bx0 = Math.Max(bx0, box[0]); bx1 = Math.Min(bx1, box[1]); bz0 = Math.Max(bz0, box[2]); bz1 = Math.Min(bz1, box[3]);
        }

        /// The closing of the surface by a disc of radius closeFt (dilated, then eroded): gaps up to 2 x closeFt wide filled; a filled cell takes
        /// the height of the nearest surface cell (4-connected flood from the surface). Returns the cells filled.
        static long CloseGaps(Raster R, double closeFt, CancellationToken cancel)
        {
            int W = R.W, H = R.H, N = W * H; double rc = closeFt / R.res, r2 = rc * rc;
            var on = new bool[N]; for (int i = 0; i < N; i++) on[i] = !float.IsNaN(R.y[i]);
            double[] dOn = Edt(on, W, H);
            var dil = new bool[N]; for (int i = 0; i < N; i++) dil[i] = dOn[i] <= r2;
            dOn = null;
            var notDil = new bool[N]; for (int i = 0; i < N; i++) notDil[i] = !dil[i];
            double[] dOut = Edt(notDil, W, H);
            cancel.ThrowIfCancellationRequested();
            var add = new bool[N]; long nAdd = 0;
            for (int i = 0; i < N; i++) if (dil[i] && dOut[i] > r2 && !on[i]) { add[i] = true; nAdd++; }
            if (nAdd == 0) return 0;
            var q = new int[N]; int qh = 0, qt = 0;
            for (int i = 0; i < N; i++) if (on[i]) q[qt++] = i;
            while (qh < qt)
            {
                int p = q[qh++]; int pr = p / W, pc = p % W; float y = R.y[p];
                void Try(int j) { if (add[j] && float.IsNaN(R.y[j])) { R.y[j] = y; q[qt++] = j; } }
                if (pc > 0) Try(p - 1); if (pc < W - 1) Try(p + 1); if (pr > 0) Try(p - W); if (pr < H - 1) Try(p + W);
            }
            return nAdd;
        }

        /// (waypoint-roads) Row.fillPaths: the off-surface cells within each segment's half width become surface, each with the height of the
        /// nearest surface cell (4-connected flood from the surface, as CloseGaps). Returns the cells filled.
        static long FillPaths(Raster R, double[][] paths)
        {
            int W = R.W, H = R.H, N = W * H; var add = new bool[N]; long nAdd = 0;
            foreach (var s in paths)
            {
                double ax = s[0], az = s[1], bx = s[2], bz = s[3], hw = s[4], dx = bx - ax, dz = bz - az, l2 = Math.Max(1e-9, dx * dx + dz * dz);
                int c0 = Math.Max(0, (int)((Math.Min(ax, bx) - hw - R.x0) / R.res)), c1 = Math.Min(W - 1, (int)((Math.Max(ax, bx) + hw - R.x0) / R.res));
                int r0 = Math.Max(0, (int)((R.z1 - Math.Max(az, bz) - hw) / R.res)), r1 = Math.Min(H - 1, (int)((R.z1 - Math.Min(az, bz) + hw) / R.res));
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        int i = r * W + c; if (add[i] || !float.IsNaN(R.y[i])) continue;
                        double px = R.x0 + (c + 0.5) * R.res, pz = R.z1 - (r + 0.5) * R.res;
                        double t = Math.Max(0, Math.Min(1, ((px - ax) * dx + (pz - az) * dz) / l2)), ex = ax + t * dx - px, ez = az + t * dz - pz;
                        if (ex * ex + ez * ez <= hw * hw) { add[i] = true; nAdd++; }
                    }
            }
            if (nAdd == 0) return 0;
            var q = new int[N]; int qh = 0, qt = 0;
            for (int i = 0; i < N; i++) if (!float.IsNaN(R.y[i])) q[qt++] = i;
            while (qh < qt)
            {
                int p = q[qh++]; int pr = p / W, pc = p % W; float y = R.y[p];
                void Try(int j) { if (add[j] && float.IsNaN(R.y[j])) { R.y[j] = y; q[qt++] = j; } }
                if (pc > 0) Try(p - 1); if (pc < W - 1) Try(p + 1); if (pr > 0) Try(p - W); if (pr < H - 1) Try(p + W);
            }
            return nAdd;
        }

        /// (waypoint-roads) Row.pinPaths: the centre line's samples near each segment (within PIN_NEAR_FT of it) are moved onto it, fully along
        /// the segment and fading out over PIN_BLEND_FT past each end; the line is then resampled. pinned: the samples moved.
        public const double PIN_NEAR_FT = 40.0, PIN_BLEND_FT = 40.0;
        static List<double[]> PinLine(List<double[]> D, double[][] segs, bool closed, out long pinned)
        {
            pinned = 0; var E = new List<double[]>(D.Count);
            foreach (var q in D)
            {
                double x = q[0], z = q[1];
                foreach (var s in segs)
                {
                    double dx = s[2] - s[0], dz = s[3] - s[1], len = Math.Sqrt(dx * dx + dz * dz); if (len < 1e-6) continue;
                    double ux = dx / len, uz = dz / len, t = (x - s[0]) * ux + (z - s[1]) * uz, off = -(x - s[0]) * uz + (z - s[1]) * ux;
                    if (Math.Abs(off) > PIN_NEAR_FT || t < -PIN_BLEND_FT || t > len + PIN_BLEND_FT) continue;
                    double w = t < 0 ? 1 + t / PIN_BLEND_FT : t > len ? 1 - (t - len) / PIN_BLEND_FT : 1;
                    x += off * uz * w; z -= off * ux * w; pinned++;
                    break;
                }
                E.Add(new[] { x, z });
            }
            return ResampleL(E, DENSE_FT, closed);
        }

        /// (waypoint-roads) A node's edge march cap: a pinned segment's own half width (its fifth value) when the node lies on it (within
        /// PIN_ON_FT of the segment, between its ends), else cap.
        public const double PIN_ON_FT = 2.0;
        static double PinHalfWidth(double[][] segs, double x, double z, double cap)
        {
            foreach (var s in segs)
            {
                if (s.Length < 5) continue;
                double dx = s[2] - s[0], dz = s[3] - s[1], len = Math.Sqrt(dx * dx + dz * dz); if (len < 1e-6) continue;
                double ux = dx / len, uz = dz / len, t = (x - s[0]) * ux + (z - s[1]) * uz, off = -(x - s[0]) * uz + (z - s[1]) * ux;
                if (t >= 0 && t <= len && Math.Abs(off) <= PIN_ON_FT) return Math.Min(cap, s[4]);
            }
            return cap;
        }

        /// The guide rule's dense centre line (see the file head). rec: the record (level.json event.oval.guide_line).
        static List<double[]> GuideLine(Raster R, Row row, string name, out JObj rec, CancellationToken cancel)
        {
            bool closed = row.closed;
            double cap = row.maxHalfFt > 0 ? row.maxHalfFt : 200;
            long pathFilled = row.fillPaths != null ? FillPaths(R, row.fillPaths) : 0;     // (waypoint-roads) null on every other row
            long filled = row.closeFt > 0 ? CloseGaps(R, row.closeFt, cancel) : 0;
            // the coarse grid: a cell is surface when half or more of its fine cells are
            int f = Math.Max(1, (int)Math.Round(GUIDE_CELL_FT / R.res)), CW = (R.W + f - 1) / f, CH = (R.H + f - 1) / f, CN = CW * CH;
            double cs = f * R.res;
            var on = new bool[CN];
            for (int cr = 0; cr < CH; cr++)
                for (int cc = 0; cc < CW; cc++)
                {
                    int cnt = 0, tot = 0;
                    for (int r = cr * f; r < Math.Min(R.H, cr * f + f); r++) for (int c = cc * f; c < Math.Min(R.W, cc * f + f); c++) { tot++; if (!float.IsNaN(R.y[r * R.W + c])) cnt++; }
                    on[cr * CW + cc] = tot > 0 && 2 * cnt >= tot;
                }
            var off = new bool[CN]; for (int i = 0; i < CN; i++) off[i] = !on[i];
            double[] clr = Edt(off, CW, CH); for (int i = 0; i < CN; i++) clr[i] = Math.Sqrt(clr[i]) * cs;
            double Cx(int i) => R.x0 + ((i % CW) + 0.5) * cs;
            double Cz(int i) => R.z1 - ((i / CW) + 0.5) * cs;
            cancel.ThrowIfCancellationRequested();

            // the guide points: the nearest surface cell, then the clearest surface cell within the half width of it
            var snapped = new int[row.guide.Length]; var snapRec = new List<object>();
            for (int g = 0; g < row.guide.Length; g++)
            {
                double gx = row.guide[g][0], gz = row.guide[g][1];
                int gc = (int)Math.Floor((gx - R.x0) / cs), gr = (int)Math.Floor((R.z1 - gz) / cs), sr = (int)Math.Ceiling(GUIDE_SNAP_FT / cs);
                int best = -1; double bd = double.MaxValue;
                for (int r = Math.Max(0, gr - sr); r <= Math.Min(CH - 1, gr + sr); r++)
                    for (int c = Math.Max(0, gc - sr); c <= Math.Min(CW - 1, gc + sr); c++)
                    {
                        int i = r * CW + c; if (!on[i]) continue;
                        double d2 = (Cx(i) - gx) * (Cx(i) - gx) + (Cz(i) - gz) * (Cz(i) - gz);
                        if (d2 < bd) { bd = d2; best = i; }
                    }
                if (best < 0) throw new UxException(name + ": guide point " + g + " (" + gx + ", " + gz + ") has no surface within " + GUIDE_SNAP_FT + " ft");
                double reach = Math.Min(cap, 30.0); int rr = (int)Math.Ceiling(reach / cs), br = best / CW, bc = best % CW, pick = best;
                for (int r = Math.Max(0, br - rr); r <= Math.Min(CH - 1, br + rr); r++)
                    for (int c = Math.Max(0, bc - rr); c <= Math.Min(CW - 1, bc + rr); c++)
                    {
                        int i = r * CW + c; if (!on[i]) continue;
                        double d2 = (Cx(i) - Cx(best)) * (Cx(i) - Cx(best)) + (Cz(i) - Cz(best)) * (Cz(i) - Cz(best));
                        if (d2 <= reach * reach && clr[i] > clr[pick]) pick = i;
                    }
                snapped[g] = pick;
                snapRec.Add(new JObj().Set("asked", new List<object> { gx, gz }).Set("untamed", new List<object> { R1(Cx(pick)), R1(Cz(pick)) }).Set("clearance_ft", R1(clr[pick])));
            }

            // the least-cost paths from guide point to guide point
            var dist = new double[CN]; var prev = new int[CN];
            var hk = new List<double>(); var hv = new List<int>();
            List<int> Path(int a, int b)
            {
                for (int i = 0; i < CN; i++) { dist[i] = double.MaxValue; prev[i] = -1; }
                hk.Clear(); hv.Clear();
                void Push(double k, int v)
                {
                    hk.Add(k); hv.Add(v); int j = hk.Count - 1;
                    while (j > 0) { int p = (j - 1) / 2; if (hk[p] <= hk[j]) break; (hk[p], hk[j]) = (hk[j], hk[p]); (hv[p], hv[j]) = (hv[j], hv[p]); j = p; }
                }
                (double k, int v) Pop()
                {
                    var top = (hk[0], hv[0]); int last = hk.Count - 1;
                    hk[0] = hk[last]; hv[0] = hv[last]; hk.RemoveAt(last); hv.RemoveAt(last);
                    int j = 0;
                    while (true)
                    {
                        int l = 2 * j + 1, r = l + 1, s = j;
                        if (l < hk.Count && hk[l] < hk[s]) s = l; if (r < hk.Count && hk[r] < hk[s]) s = r;
                        if (s == j) break;
                        (hk[s], hk[j]) = (hk[j], hk[s]); (hv[s], hv[j]) = (hv[j], hv[s]); j = s;
                    }
                    return top;
                }
                dist[a] = 0; Push(0, a);
                while (hk.Count > 0)
                {
                    var (d, u) = Pop();
                    if (u == b) break;
                    if (d > dist[u]) continue;
                    int ur = u / CW, uc = u % CW;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            if (dr == 0 && dc == 0) continue;
                            int vr = ur + dr, vc = uc + dc; if (vr < 0 || vc < 0 || vr >= CH || vc >= CW) continue;
                            int v = vr * CW + vc; if (!on[v]) continue;
                            double nd = d + cs * (dr != 0 && dc != 0 ? Math.Sqrt(2.0) : 1.0) * (1 + GUIDE_K_FT / Math.Max(clr[v], cs));
                            if (nd < dist[v]) { dist[v] = nd; prev[v] = u; Push(nd, v); }
                        }
                }
                if (prev[b] < 0 && a != b) throw new UxException(name + ": no surface path between two guide points (" + R1(Cx(a)) + ", " + R1(Cz(a)) + ") and (" + R1(Cx(b)) + ", " + R1(Cz(b)) + ")");
                var p2 = new List<int>(); for (int v = b; v != -1; v = v == a ? -1 : prev[v]) p2.Add(v);
                p2.Reverse();
                return p2;
            }
            var pts = new List<double[]>();
            int segs = closed ? snapped.Length : snapped.Length - 1;
            for (int s = 0; s < segs; s++)
            {
                var p = Path(snapped[s], snapped[(s + 1) % snapped.Length]);
                for (int k = pts.Count == 0 ? 0 : 1; k < p.Count; k++) pts.Add(new[] { Cx(p[k]), Cz(p[k]) });
                cancel.ThrowIfCancellationRequested();
            }
            if (closed && pts.Count > 1) pts.RemoveAt(pts.Count - 1);
            double rawLen = LineLen(pts, closed);

            // resampled, smoothed and re-centred on the fine raster
            double MarchR(double x, double z, double nx, double nz)
            {
                double t = 0; while (t < cap && R.In(x + (t + RAY_STEP_FT) * nx, z + (t + RAY_STEP_FT) * nz)) t += RAY_STEP_FT; return t;
            }
            var D = SmoothL(ResampleL(pts, DENSE_FT, closed), SMOOTH, closed);
            long centred = 0, onFixed = 0;
            for (int pass = 0; pass < GUIDE_CENTRE_PASSES; pass++)
            {
                int n = D.Count; var E = new List<double[]>(n); centred = 0; onFixed = 0;
                for (int i = 0; i < n; i++)
                {
                    var (nx, nz) = NormalL(D, i, closed);
                    double x = D[i][0], z = D[i][1];
                    if (!R.In(x, z))
                    {   // smoothed off the surface (an inside corner): onto the nearer side's surface
                        double tl = 0, tr = 0;
                        while (tl < cap && !R.In(x + tl * nx, z + tl * nz)) tl += RAY_STEP_FT;
                        while (tr < cap && !R.In(x - tr * nx, z - tr * nz)) tr += RAY_STEP_FT;
                        if (tl < cap || tr < cap) { double sg = tl <= tr ? tl + RAY_STEP_FT : -(tr + RAY_STEP_FT); x += sg * nx; z += sg * nz; onFixed++; }
                    }
                    double l = MarchR(x, z, nx, nz), r = MarchR(x, z, -nx, -nz);
                    if (l < cap && r < cap) { x += (l - r) / 2 * nx; z += (l - r) / 2 * nz; centred++; }
                    E.Add(new[] { x, z });
                }
                D = ResampleL(SmoothL(E, GUIDE_SMOOTH2, closed), DENSE_FT, closed);
            }
            long pinned = 0;
            if (row.pinPaths != null) D = PinLine(D, row.pinPaths, closed, out pinned);     // (waypoint-roads) null on every other row
            long offAfter = 0; foreach (var p in D) if (!R.In(p[0], p[1])) offAfter++;
            rec = new JObj().Set("rule", "UxAuthored.GuideLine: the least-cost path down the middle of the surface through the guide points (cost = step x (1 + "
                    + GUIDE_K_FT + " ft / clearance), " + GUIDE_CELL_FT + " ft grid), resampled, smoothed, re-centred between the edges within the cap")
                .Set("closed", closed).Set("guide", snapRec).Set("clip_box", row.clipBox == null ? null : new List<object>(Array.ConvertAll(row.clipBox, v => (object)v)))
                .Set("gap_close_ft", row.closeFt).Set("gap_filled_ft2", Math.Round(filled * R.res * R.res))
                .Set("path_raw_ft", R1(rawLen)).Set("centre_line_ft", R1(LineLen(D, closed))).Set("samples", (long)D.Count)
                .Set("last_pass_centred", centred).Set("last_pass_moved_onto_surface", onFixed).Set("samples_off_surface", offAfter);
            if (row.fillPaths != null) rec.Set("fill_paths", (long)row.fillPaths.Length).Set("fill_paths_filled_ft2", Math.Round(pathFilled * R.res * R.res));
            if (row.pinPaths != null) rec.Set("pin_paths", (long)row.pinPaths.Length).Set("pin_paths_samples", pinned);
            return D;
        }

        /// Every lap segment's quad (left a, left b, right b, right a) made convex, as the core's rx_track_segment_contains needs it (a segment
        /// whose edge runs backwards contains nothing: a rider on it reads as off the track). A bad segment's inner side (the side the lap turns
        /// to; the larger side when straight) is narrowed at both its nodes by GUIDE_CONVEX_SHRINK per pass, down to GUIDE_CONVEX_MIN_FT, then the
        /// other side. The edge points and their heights follow. Throws when a segment stays bad. Returns the record.
        public const double GUIDE_CONVEX_SHRINK = 0.85, GUIDE_CONVEX_MIN_FT = 4.0;
        static JObj ConvexEdges(string name, int n, double[] cx, double[] cz, double[] cy, double[] nx, double[] nz, double[] nl, double[] nr,
            double[] lx, double[] lz, double[] rx, double[] rz, double[] ly, double[] ry, Raster R)
        {
            double Cr(double ox, double oz, double ax, double az, double bx, double bz) => (ax - ox) * (bz - oz) - (az - oz) * (bx - ox);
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
            void Edge(int k)
            {
                lx[k] = cx[k] + nl[k] * nx[k]; lz[k] = cz[k] + nl[k] * nz[k]; rx[k] = cx[k] - nr[k] * nx[k]; rz[k] = cz[k] - nr[k] * nz[k];
                ly[k] = R.Y(lx[k], lz[k]); if (double.IsNaN(ly[k])) ly[k] = cy[k];
                ry[k] = R.Y(rx[k], rz[k]); if (double.IsNaN(ry[k])) ry[k] = cy[k];
            }
            var before = new List<object>(); var shrunk = new HashSet<int>();
            for (int k = 0; k < n; k++) if (!Convex(k)) before.Add((long)k);
            int passes = 0;
            for (; passes < 60; passes++)
            {
                bool any = false;
                for (int k = 0; k < n; k++)
                {
                    if (Convex(k)) continue;
                    any = true; int j = (k + 1) % n;
                    // the lap turns left when the normal turns left (cross of the tangents (nz, -nx) > 0)
                    double turn = nz[k] * (-nx[j]) - (-nx[k]) * nz[j];
                    bool left = Math.Abs(turn) > 1e-6 ? turn > 0 : nl[k] + nl[j] > nr[k] + nr[j];
                    bool CanL() => nl[k] > GUIDE_CONVEX_MIN_FT || nl[j] > GUIDE_CONVEX_MIN_FT;
                    bool CanR() => nr[k] > GUIDE_CONVEX_MIN_FT || nr[j] > GUIDE_CONVEX_MIN_FT;
                    bool doLeft = left ? CanL() || !CanR() : !(CanR() || !CanL());
                    foreach (int t in new[] { k, j })
                    {
                        if (doLeft) nl[t] = Math.Max(GUIDE_CONVEX_MIN_FT, nl[t] * GUIDE_CONVEX_SHRINK); else nr[t] = Math.Max(GUIDE_CONVEX_MIN_FT, nr[t] * GUIDE_CONVEX_SHRINK);
                        Edge(t); shrunk.Add(t);
                    }
                }
                if (!any) break;
            }
            var after = new List<object>(); for (int k = 0; k < n; k++) if (!Convex(k)) after.Add((long)k);
            if (after.Count > 0) throw new UxException(name + ": " + after.Count + " lap segments stay non-convex after narrowing (first lap node " + after[0] + ")");
            var nodes = new List<int>(shrunk); nodes.Sort();
            return new JObj().Set("rule", "UxAuthored.ConvexEdges: every lap quad convex (core rx_track_segment_contains); the inner side narrowed x " + GUIDE_CONVEX_SHRINK + " per pass")
                .Set("bad_before", before).Set("passes", (long)passes).Set("nodes_narrowed", new List<object>(nodes.ConvertAll(v => (object)(long)v)));
        }

        static double LineLen(List<double[]> P, bool closed)
        {
            double L = 0; int n = P.Count;
            for (int i = 0; i + 1 < n; i++) L += Hyp(P[i + 1][0] - P[i][0], P[i + 1][1] - P[i][1]);
            if (closed && n > 1) L += Hyp(P[0][0] - P[n - 1][0], P[0][1] - P[n - 1][1]);
            return L;
        }
        /// The left normal (-tz, tx) of the line at sample i (a lap wraps, an open line's ends take their one neighbour).
        static (double nx, double nz) NormalL(List<double[]> P, int i, bool closed)
        {
            int n = P.Count;
            var a = closed ? P[(i - 1 + n) % n] : P[Math.Max(0, i - 1)];
            var b = closed ? P[(i + 1) % n] : P[Math.Min(n - 1, i + 1)];
            double tx = b[0] - a[0], tz = b[1] - a[1], tl = Math.Max(1e-12, Hyp(tx, tz));
            return (-tz / tl, tx / tl);
        }
        /// Evenly spaced samples about `step` apart (a lap: no repeated first sample; an open line: both ends kept).
        static List<double[]> ResampleL(List<double[]> P, double step, bool closed)
        {
            int n = P.Count; var Q = new List<double[]>(P); if (closed) Q.Add(P[0]);
            var s = new double[Q.Count]; for (int i = 1; i < Q.Count; i++) s[i] = s[i - 1] + Hyp(Q[i][0] - Q[i - 1][0], Q[i][1] - Q[i - 1][1]);
            double L = s[Q.Count - 1]; int m = Math.Max(1, (int)Math.Round(L / step));
            var o = new List<double[]>(m + 1); int j = 0;
            int cnt = closed ? m : m + 1;
            for (int k = 0; k < cnt; k++)
            {
                double t = L * k / m;
                while (j < Q.Count - 2 && s[j + 1] < t) j++;
                double fr = (t - s[j]) / Math.Max(1e-12, s[j + 1] - s[j]);
                o.Add(new[] { Q[j][0] + fr * (Q[j + 1][0] - Q[j][0]), Q[j][1] + fr * (Q[j + 1][1] - Q[j][1]) });
            }
            return o;
        }
        static List<double[]> SmoothL(List<double[]> P, int w, bool closed)
        {
            int n = P.Count; var o = new List<double[]>(n);
            for (int i = 0; i < n; i++)
            {
                if (!closed && (i == 0 || i == n - 1)) { o.Add(new[] { P[i][0], P[i][1] }); continue; }
                double x = 0, z = 0; int c = 0;
                for (int k = -w; k <= w; k++)
                {
                    int j = i + k;
                    if (closed) j = ((j % n) + n) % n; else j = Math.Max(0, Math.Min(n - 1, j));
                    x += P[j][0]; z += P[j][1]; c++;
                }
                o.Add(new[] { x / c, z / c });
            }
            return o;
        }
    }
}
