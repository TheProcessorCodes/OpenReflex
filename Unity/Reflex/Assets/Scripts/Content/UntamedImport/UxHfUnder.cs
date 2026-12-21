// MX vs ATV Untamed converter, assembly part: the port of the Python reference converter's ux_hfunder.py (DESIGN 24.64 / 24.65, Del Sol):
// --hf-under-parts keeps the client's heightfield surface under the drawn terrain mesh parts (UXT_ / UXP_ excluded rock and dirt). The
// client draws the heightfield as two triangles per 1 ft cell from the DISP samples and the parts as ordinary scenery; the terrain stage
// keeps the heightfield 0.1 ft under the lowest part surface only at each sample, so between samples the cell triangles rise in front of
// steep rock ("dark spikes" that grow near the rider).
//   UxHfUnder.UnderParts(...)   under_parts(hf, src, excl_ids, drawn, lift, hf_min, client_lift, pin, pin_values): every drawn part
//                               triangle sampled every SAMPLE_FT; a sample no kept trncol covers from above (by HIDDEN_FT) must lie MARGIN_FT
//                               (client: + the largest RT_Bump lift of its cell's corners) above both cell diagonals; violations lowered
//                               by an iterative minimum-norm projection of the cell corners (kept-ground corners take KEPT_SHARE of the
//                               correction, the second half of the iterations evenly), alternating with a ground bound (kept up-facing
//                               trncol near the parts keeps the HF, bilinear, within KEPT_TOL_FT under it, or no lower than it was), which
//                               wins a conflict; only lowers; pinned samples (client: the race corridor) stay at their given heights.
//   UxHfUnder.BumpLift(...)     bump_lift(draws, n, x0, z1, res): the Open Reflex RT_Bump vertex lift per HF sample at fade 1 (--hf-under-parts
//                               client, DESIGN 24.65): HFB_4tex* bump draws, each bump texture's blue box-blurred over BUMP_BLUR_FT in texel
//                               space (scipy uniform_filter, wrap), a lerp chain by the DetailMask at the plane's affine uv (np.linalg.lstsq:
//                               UxLstsq); several draws: the maximum.
//   UxHfEraser (below)          --hf-under-parts erase (no reference: the C# importer's own, UNTAMED_NATIONALS.md M12): the 'on' heightfield +
//                               a bump model over the visible rock that zeroes the client's lift there; and the teeth scan (Scan).
// Only the paths delsol-v8 reaches are ported: the 'exact' HFB_4tex* lift (any other bump program, or a non-affine uv, the reference's
// conservative maximum, is refused); the builder runs 'on' (no client lift) and then 'client' (UxBuildTrack, --hf-under-parts client); a build
// with --hf-under-parts on alone is refused by UxTrackOptions.Validate (no final uses it).
// Numbers (numpy 2.5.4, bit for bit with the reference): float64 element-wise in the reference's operation order; numpy's sum over 4 corners
// ((a + b) + c) + d; np.maximum.at as a max scatter (order free); the edge length norm sqrt((x*x + y*y) + z*z); means of 3 vertices
// ((a + b) + c) / 3; np.percentile 'linear' (a sort, then numpy's _lerp); uniform_filter1d's running sum (tmp += in[i + size] - in[i]).
// Memory: per visible part sample its cell (int), the cell offsets (tx, tz), its height and (per solve) its target, about 36 bytes (Del Sol:
// 4.9 M samples); the input-only half (Prepare) is made once for the builder's two solves.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_hfunder.py.
    public static class UxHfUnder
    {
        public const double SAMPLE_FT = 0.35, MARGIN_FT = 0.10, HIDDEN_FT = 0.25, KEPT_SHARE = 0.2, HASH_FT = 4.0, KEPT_TOL_FT = 0.45, BUMP_BLUR_FT = 2.0;
        public const int ITERS = 80;
        const double UP_NY = 0.05;                     // ux_terrain.UP_NY
        /// The md5 of the reference's ux_hfunder.py (the record's tool_md5).
        public const string TOOL_MD5 = "a4a5940f3f4e37a796acbf124d8cb8cf";

        // ------------------------------------------------------------------------------------------------ samples
        /// _samples(P, I, ids): k = clip(ceil(longest edge / step), 1, 400) per triangle, the barycentric grid u = i / k, v = j / k (i, j <= k,
        /// u + v <= 1 + 1e-12), point = (t0 + u (t1 - t0)) + v (t2 - t0). visit(x, y, z) per sample (the order is free: every use is per sample).
        static void Samples(double[] P, int[] I, int[] ids, Action<double, double, double> visit, double step = SAMPLE_FT)
        {
            foreach (int t in ids)
            {
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double e = 0;
                for (int q = 0; q < 3; q++)
                {
                    int p0 = q == 0 ? a : q == 1 ? b : c, p1 = q == 0 ? b : q == 1 ? c : a;
                    double dx = P[p1] - P[p0], dy = P[p1 + 1] - P[p0 + 1], dz = P[p1 + 2] - P[p0 + 2];
                    double l = Math.Sqrt((dx * dx + dy * dy) + dz * dz);
                    if (q == 0 || l > e || double.IsNaN(l)) e = l;
                }
                double kf = Math.Ceiling(e / step);
                long k = (long)kf; if (k < 1) k = 1; if (k > 400) k = 400;
                double ax = P[a], ay = P[a + 1], az = P[a + 2];
                double ex1 = P[b] - ax, ey1 = P[b + 1] - ay, ez1 = P[b + 2] - az, ex2 = P[c] - ax, ey2 = P[c + 1] - ay, ez2 = P[c + 2] - az;
                double fk = k;
                for (long i = 0; i <= k; i++)
                    for (long j = 0; j <= k; j++)
                    {
                        double u = i / fk, v = j / fk;
                        if (!(u + v <= 1 + 1e-12)) continue;
                        visit((ax + u * ex1) + v * ex2, (ay + u * ey1) + v * ey2, (az + u * ez1) + v * ez2);
                    }
            }
        }

        /// _hidden(Q, P, I, kept_ids): true where a kept trncol triangle lies above the point by more than tol (an exact vertical ray test
        /// through the reference's HASH_FT cell index: the same candidate triangles per point).
        /// The kept trncol triangles' vertical-ray index of _hidden over the samples' xz bounds (lox / loz / hix / hiz: the min / max of every
        /// sample, before the HASH_FT pad); Hidden(x, y, z) is the reference's test of one sample. Built from the bounds alone, so the samples
        /// need not be held (UxHfUnder.Prepare streams them).
        sealed class HiddenIndex
        {
            readonly double[] P; readonly int[] I; int[] tri; Dictionary<long, int> start, cnt; double lox, loz; readonly double G, tol; long ncx; bool none;
            public HiddenIndex(double lox, double loz, double hix, double hiz, double[] P, int[] I, int[] keptIds, double tol = HIDDEN_FT, double G = HASH_FT)
            {
                this.P = P; this.I = I; this.G = G; this.tol = tol;
                if (keptIds.Length == 0 || double.IsPositiveInfinity(lox)) { none = true; return; }
                lox -= G; loz -= G; hix += G; hiz += G;
                this.lox = lox; this.loz = loz;
                Build(lox, loz, hix, hiz, keptIds);
            }
            void Build(double lox, double loz, double hix, double hiz, int[] keptIds)
            {
            var near = new List<int>();
            foreach (int t in keptIds)
            {
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double tx0 = Math.Min(Math.Min(P[a], P[b]), P[c]), tx1 = Math.Max(Math.Max(P[a], P[b]), P[c]);
                double tz0 = Math.Min(Math.Min(P[a + 2], P[b + 2]), P[c + 2]), tz1 = Math.Max(Math.Max(P[a + 2], P[b + 2]), P[c + 2]);
                if (tx1 >= lox && tx0 <= hix && tz1 >= loz && tz0 <= hiz) near.Add(t);
            }
            if (near.Count == 0) { none = true; return; }
            ncx = (long)Math.Ceiling((hix - lox) / G) + 1;
            long ncx_ = ncx;
            // cell -> the near triangles whose xz box reaches it (CSR; the reference's key r * ncx + c, its wrap past a row included)
            void Box(int t, out long c0, out long c1, out long r0, out long r1)
            {
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double tx0 = Math.Min(Math.Min(P[a], P[b]), P[c]), tx1 = Math.Max(Math.Max(P[a], P[b]), P[c]);
                double tz0 = Math.Min(Math.Min(P[a + 2], P[b + 2]), P[c + 2]), tz1 = Math.Max(Math.Max(P[a + 2], P[b + 2]), P[c + 2]);
                c0 = (long)Math.Floor((tx0 - lox) / G); c1 = (long)Math.Floor((tx1 - lox) / G);
                r0 = (long)Math.Floor((tz0 - loz) / G); r1 = (long)Math.Floor((tz1 - loz) / G);
            }
            cnt = new Dictionary<long, int>();
            foreach (int t in near)
            {
                Box(t, out long c0, out long c1, out long r0, out long r1);
                for (long r = r0; r <= r1; r++) for (long cc = c0; cc <= c1; cc++) { long key = r * ncx_ + cc; cnt.TryGetValue(key, out int v); cnt[key] = v + 1; }
            }
            start = new Dictionary<long, int>(cnt.Count); long total = 0;
            foreach (var kv in cnt) { start[kv.Key] = (int)total; total += kv.Value; }
            UxBin.Require(total < int.MaxValue, "hf under parts: too many cell entries");
            var fill = new Dictionary<long, int>(start);
            tri = new int[total];
            foreach (int t in near)
            {
                Box(t, out long c0, out long c1, out long r0, out long r1);
                for (long r = r0; r <= r1; r++) for (long cc = c0; cc <= c1; cc++) { long key = r * ncx_ + cc; tri[fill[key]++] = t; }
            }
            }
            public bool Hidden(double px, double py, double pz)
            {
                if (none) return false;
                long key = (long)Math.Floor((pz - loz) / G) * ncx + (long)Math.Floor((px - lox) / G);
                if (!start.TryGetValue(key, out int s0)) return false;
                int s1 = s0 + cnt[key];
                for (int s = s0; s < s1; s++)
                {
                    int t = tri[s]; int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                    double ax = P[a], az = P[a + 2], bx = P[b], bz = P[b + 2], cx = P[c], cz = P[c + 2];
                    double det = (bx - ax) * (cz - az) - (cx - ax) * (bz - az);
                    if (!(Math.Abs(det) > 1e-12)) continue;
                    double l1 = ((px - ax) * (cz - az) - (cx - ax) * (pz - az)) / det;
                    double l2 = ((bx - ax) * (pz - az) - (px - ax) * (bz - az)) / det;
                    double l0 = 1 - l1 - l2;
                    if (!(l0 >= -1e-9 && l1 >= -1e-9 && l2 >= -1e-9)) continue;
                    double y = (l0 * P[a + 1] + l1 * P[b + 1]) + l2 * P[c + 1];
                    if (y > py + tol) return true;
                }
                return false;
            }
        }

        /// The drawn part samples inside the grid streamed in chunks of CHUNK samples (24 MB), in the order of Samples, without holding them all:
        /// chunk(buf, count) gets flat (x, y, z) triples.
        const int CHUNK = 1 << 20;
        static void InsideChunks(double[] P, int[] I, int[] ids, double x0, double z1, double res, int n, Action<double[], int> chunk)
        {
            double xl = x0 + res, xh = x0 + (n - 1) * res, zh = z1 - res, zl = z1 - (n - 1) * res;
            var buf = new double[3 * CHUNK]; int m = 0;
            Samples(P, I, ids, (x, y, z) =>
            {
                if (!(x > xl && x < xh && z < zh && z > zl)) return;
                buf[3 * m] = x; buf[3 * m + 1] = y; buf[3 * m + 2] = z;
                if (++m == CHUNK) { chunk(buf, m); m = 0; }
            });
            if (m > 0) chunk(buf, m);
        }

        /// _cells(Q): the cell (its first corner a = r n + c, c and r clipped to 0 .. n-2) and the offsets tx, tz in it (clipped to 0 .. 1).
        static void Cell(double x, double z, double x0, double z1, double res, int n, out int ia, out double tx, out double tz)
        {
            double fc = (x - x0) / res - 0.5, fr = (z1 - z) / res - 0.5;
            double c = Math.Floor(fc), r = Math.Floor(fr);
            c = c < 0 ? 0 : c > n - 2 ? n - 2 : c; r = r < 0 ? 0 : r > n - 2 ? n - 2 : r;
            tx = fc - c; tz = fr - r;
            tx = tx < 0 ? 0 : tx > 1 ? 1 : tx; tz = tz < 0 ? 0 : tz > 1 ? 1 : tz;
            ia = (int)r * n + (int)c;
        }
        /// The weights of the four corners (a, b, c, d) for diagonal b-c (w1) and diagonal a-d (w2).
        static void W1(double tx, double tz, out double a, out double b, out double c, out double d)
        {
            if (tx + tz <= 1) { a = 1 - tx - tz; b = tx; c = tz; d = 0.0; }
            else { a = 0.0; b = 1 - tz; c = 1 - tx; d = tx + tz - 1; }
        }
        static void W2(double tx, double tz, out double a, out double b, out double c, out double d)
        {
            if (tx >= tz) { a = 1 - tx; b = tx - tz; c = 0.0; d = tz; }
            else { a = 1 - tz; b = 0.0; c = tz - tx; d = tx; }
        }
        static void MaxAt(double[] arr, int i, double v)
        {
            double cur = Volatile.Read(ref arr[i]);
            while (v > cur || double.IsNaN(v))
            {
                double seen = Interlocked.CompareExchange(ref arr[i], v, cur);
                if (BitConverter.DoubleToInt64Bits(seen) == BitConverter.DoubleToInt64Bits(cur)) return;
                cur = seen;
            }
        }

        // ------------------------------------------------------------------------------------------------ under_parts
        /// under_parts(hf, src, excl_ids, drawn_material, lift, hf_min, client_lift, pin, pin_values): hf (n x n float64, the stage heightfield in
        /// the lifted frame), src the level's trncol (UxTerrainStage.OpenTrnColView), exIds excluded_tris.npy, drawn(k) true when terrain material k
        /// is drawn as a part, lift the level's lift. clientLift: null (--hf-under-parts on: margin MARGIN_FT) or BumpLift's grid (client).
        /// pin / pinValues: samples held at those values throughout (client: the race corridor at its 'on' heights). -> (new hf, record).
        /// = Solve(Prepare(...), ...).
        public static (double[] h, JObj rec) UnderParts(double[] hf, int n, UxTerrainStage.TrnColView src, int[] exIds, Func<int, bool> drawn, double lift, double hfMin,
            Action<string> log, double[] clientLift = null, bool[] pin = null, double[] pinValues = null, int threads = 0, CancellationToken cancel = default)
            => Solve(Prepare(hf, n, src, exIds, drawn, lift, threads, cancel), hfMin, log, clientLift, pin, pinValues, threads, cancel);

        /// The half of under_parts that depends only on its inputs (hf, src, exIds, drawn, lift): the drawn part samples inside the grid, the
        /// hidden ones, the visible ones' cells, offsets and heights (y + lift), the kept trncol footprint, the kept up-facing ground samples
        /// and their bound. 'on' and 'client' differ only in the margin and the pin, so the builder prepares once and solves twice (the same
        /// arrays, the same numbers). About 28 bytes per visible part sample and 44 per kept-ground sample (Del Sol: 4.9 M and 3.2 M).
        public sealed class Prepared
        {
            internal double[] hf; internal int n, partTris, nq, nHidden, nv, nk;
            internal int[] ia, kia; internal double[] tx, tz, yl, kt, klo; internal bool[] footKept;
        }
        public static Prepared Prepare(double[] hf, int n, UxTerrainStage.TrnColView src, int[] exIds, Func<int, bool> drawn, double lift, int threads = 0,
            CancellationToken cancel = default)
        {
            double x0 = src.x0, z1 = src.z1, res = src.res;
            double[] P = src.P; int[] I = src.I; int ntri = I.Length / 3;
            var drawnIds = new List<int>();
            foreach (int t in exIds) if (src.rtri[t] >= 0 && drawn(src.cm[t])) drawnIds.Add(t);
            var isEx = new bool[ntri]; foreach (int t in exIds) isEx[t] = true;
            var keptList = new List<int>(); for (int t = 0; t < ntri; t++) if (!isEx[t]) keptList.Add(t);
            int[] keptIds = keptList.ToArray(); keptList = null;
            // the drawn part samples inside the grid, the hidden ones, the visible ones' cells and heights, streamed (a 4,096 freestyle world has
            // 21 M samples, 511 MB as doubles): their bounds and count, then the hidden flags chunk by chunk, then the exact-size fill
            int[] drawnArr = drawnIds.ToArray();
            double lox = double.PositiveInfinity, loz = double.PositiveInfinity, hix = double.NegativeInfinity, hiz = double.NegativeInfinity; long nql = 0;
            InsideChunks(P, I, drawnArr, x0, z1, res, n, (buf, m) =>
            {
                cancel.ThrowIfCancellationRequested();
                for (int i = 0; i < m; i++)
                {
                    double x = buf[3 * i], z = buf[3 * i + 2];
                    if (x < lox) lox = x; if (x > hix) hix = x; if (z < loz) loz = z; if (z > hiz) hiz = z;
                }
                nql += m;
            });
            UxBin.Require(3 * nql < int.MaxValue, "hf under parts: too many part samples");
            int nq = (int)nql;
            var index = new HiddenIndex(lox, loz, hix, hiz, P, I, keptIds);
            var hid = new bool[nq];
            var po0 = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            {
                int off = 0;
                InsideChunks(P, I, drawnArr, x0, z1, res, n, (buf, m) => { int o0 = off; Parallel.For(0, m, po0, i => hid[o0 + i] = index.Hidden(buf[3 * i], buf[3 * i + 1], buf[3 * i + 2])); off += m; });
            }
            index = null;
            int nv = 0; for (int i = 0; i < nq; i++) if (!hid[i]) nv++;
            var ia = new int[nv]; var tx = new double[nv]; var tz = new double[nv]; var yl = new double[nv];
            {
                int q = 0, i = 0;
                InsideChunks(P, I, drawnArr, x0, z1, res, n, (buf, m) =>
                {
                    cancel.ThrowIfCancellationRequested();
                    for (int s = 0; s < m; s++, i++)
                    {
                        if (hid[i]) continue;
                        Cell(buf[3 * s], buf[3 * s + 2], x0, z1, res, n, out ia[q], out tx[q], out tz[q]);
                        yl[q] = buf[3 * s + 1] + lift;
                        q++;
                    }
                });
            }
            int nHidden = nq - nv;
            hid = null;
            var keptTris = new int[3 * keptIds.Length]; for (int q = 0; q < keptIds.Length; q++) { keptTris[3 * q] = I[3 * keptIds[q]]; keptTris[3 * q + 1] = I[3 * keptIds[q] + 1]; keptTris[3 * q + 2] = I[3 * keptIds[q] + 2]; }
            bool[] footKept = UxTerrainStage.RasterCovered(P, keptTris, keptIds.Length, x0, z1, res, n, n, threads, cancel);
            keptTris = null;
            // the kept up-facing ground near the parts: the HF (bilinear, as V7.1 measures it) stays within KEPT_TOL_FT of it
            var rc = new bool[n * n];
            for (int q = 0; q < nv; q++) { int a = ia[q]; rc[a] = true; rc[a + 1] = true; rc[a + n] = true; rc[a + n + 1] = true; }
            rc = UxNd.BinaryDilation(rc, n, n, 2);
            int Ci(double v) { double f = Math.Floor(v); return f < 0 ? 0 : f > n - 1 ? n - 1 : (int)f; }
            var kup = new List<int>();
            foreach (int t in keptIds)
            {
                if (!(src.ny[t] > UP_NY)) continue;
                int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                double cx = ((P[a] + P[b]) + P[c]) / 3, cz = ((P[a + 2] + P[b + 2]) + P[c + 2]) / 3;
                bool vin = rc[Ci(z1 - P[a + 2]) * n + Ci(P[a] - x0)] || rc[Ci(z1 - P[b + 2]) * n + Ci(P[b] - x0)] || rc[Ci(z1 - P[c + 2]) * n + Ci(P[c] - x0)];
                if (vin || rc[Ci(z1 - cz) * n + Ci(cx - x0)]) kup.Add(t);
            }
            rc = null;
            // the kept ground samples (their triangles' samples, then their centroids, inside the grid), streamed as the part samples are (a 4,096
            // world has 18 M): the count, then each one's cell, offsets (ktx, ktz: the four bilinear weights are KW of them) and bound
            var cen = new double[3 * kup.Count];
            for (int q = 0; q < kup.Count; q++)
            {
                int t = kup[q], a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                cen[3 * q] = ((P[a] + P[b]) + P[c]) / 3; cen[3 * q + 1] = ((P[a + 1] + P[b + 1]) + P[c + 1]) / 3; cen[3 * q + 2] = ((P[a + 2] + P[b + 2]) + P[c + 2]) / 3;
            }
            int[] kupArr = kup.ToArray(); kup = null;
            double xl = x0 + res, xh = x0 + (n - 1) * res, zh = z1 - res, zl = z1 - (n - 1) * res;
            bool InG(double x, double z) => x > xl && x < xh && z < zh && z > zl;
            long nkl = 0;
            InsideChunks(P, I, kupArr, x0, z1, res, n, (buf, m) => nkl += m);
            for (int i = 0; i < cen.Length; i += 3) if (InG(cen[i], cen[i + 2])) nkl++;
            UxBin.Require(3 * nkl < int.MaxValue, "hf under parts: too many kept ground samples");
            int nk = (int)nkl;
            var kia = new int[nk]; var kt = new double[2 * nk]; var klo = new double[nk];
            double[] h0 = hf;
            int kq = 0;
            void Kept(double x, double y, double z)
            {
                int q = kq++;
                Cell(x, z, x0, z1, res, n, out kia[q], out _, out _);
                double fc = (x - x0) / res - 0.5, fr = (z1 - z) / res - 0.5;
                double ktx = fc - Math.Floor(fc), ktz = fr - Math.Floor(fr);
                kt[2 * q] = ktx; kt[2 * q + 1] = ktz;
                KW(kt, q, out double w0, out double w1, out double w2, out double w3);
                int ka = kia[q];
                double bil = ((h0[ka] * w0 + h0[ka + 1] * w1) + h0[ka + n] * w2) + h0[ka + n + 1] * w3;      // Sum4
                double lim = (y + lift) - KEPT_TOL_FT;
                klo[q] = lim < bil || double.IsNaN(lim) ? lim : bil;
            }
            InsideChunks(P, I, kupArr, x0, z1, res, n, (buf, m) => { cancel.ThrowIfCancellationRequested(); for (int s = 0; s < m; s++) Kept(buf[3 * s], buf[3 * s + 1], buf[3 * s + 2]); });
            for (int i = 0; i < cen.Length; i += 3) if (InG(cen[i], cen[i + 2])) Kept(cen[i], cen[i + 1], cen[i + 2]);
            return new Prepared { hf = hf, n = n, partTris = drawnIds.Count, nq = nq, nHidden = nHidden, nv = nv, nk = nk, ia = ia, tx = tx, tz = tz, yl = yl,
                footKept = footKept, kia = kia, kt = kt, klo = klo };
        }

        /// The four bilinear weights of kept ground sample q from its offsets: (1 - tx)(1 - tz), tx (1 - tz), (1 - tx) tz, tx tz (the same values
        /// wherever they are computed).
        static void KW(double[] kt, int q, out double w0, out double w1, out double w2, out double w3)
        {
            double ktx = kt[2 * q], ktz = kt[2 * q + 1];
            w0 = (1 - ktx) * (1 - ktz); w1 = ktx * (1 - ktz); w2 = (1 - ktx) * ktz; w3 = ktx * ktz;
        }

        /// The other half of under_parts: the targets (each visible part sample's height less MARGIN_FT, client: less MARGIN_FT + the largest
        /// client lift of its cell's corners), the iterative projection and the record, on a prepared input (pp.hf stays unchanged).
        /// progress(f): f from 0 to 1 through the iterations (the extra ground passes the last 0.3).
        public static (double[] h, JObj rec) Solve(Prepared pp, double hfMin, Action<string> log, double[] clientLift = null, bool[] pin = null, double[] pinValues = null,
            int threads = 0, CancellationToken cancel = default, Action<float> progress = null)
        {
            double[] hf = pp.hf, h0 = hf; int n = pp.n, nq = pp.nq, nHidden = pp.nHidden, nv = pp.nv, nk = pp.nk;
            int[] ia = pp.ia, kia = pp.kia; double[] tx = pp.tx, tz = pp.tz, kt = pp.kt, klo = pp.klo; bool[] footKept = pp.footKept;
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            // the target of visible sample q: its height less MARGIN_FT (client: less MARGIN_FT + the largest client lift of its cell's corners),
            // computed where it is needed (the same value every time; a 4,096 world has 20 M samples: no 160 MB array)
            double[] yl = pp.yl;
            double Tgt(int q)
            {
                if (clientLift == null) return yl[q] - MARGIN_FT;
                int a = ia[q];
                double cl = Math.Max(Math.Max(Math.Max(clientLift[a], clientLift[a + 1]), clientLift[a + n]), clientLift[a + n + 1]);
                return yl[q] - (MARGIN_FT + cl);
            }
            var h = (double[])hf.Clone();
            double Sum4(double[] hh, int a, double w0, double w1, double w2, double w3) => ((hh[a] * w0 + hh[a + 1] * w1) + hh[a + n] * w2) + hh[a + n + 1] * w3;
            double Excess(int q)
            {
                W1(tx[q], tz[q], out double a1, out double b1, out double c1, out double d1); W2(tx[q], tz[q], out double a2, out double b2, out double c2, out double d2);
                return Math.Max(Sum4(h, ia[q], a1, b1, c1, d1), Sum4(h, ia[q], a2, b2, c2, d2)) - Tgt(q);
            }
            // before
            long viol0 = 0; double emax0 = double.NegativeInfinity;
            for (int q = 0; q < nv; q++) { double e = Excess(q); if (e > 1e-3) viol0++; if (e > emax0 || double.IsNaN(e)) emax0 = e; }
            var before = new JObj().Set("samples", (long)nq).Set("hidden", (long)nHidden).Set("visible", (long)nv).Set("violating", viol0)
                .Set("max_excess_ft", nv > 0 ? UxNp.PyRound(emax0, 3) : 0.0);
            // the pinned samples, listed once (Pin runs after every Down and Up)
            int[] pinIdx;
            {
                int np_ = 0; if (pin != null) for (int i = 0; i < n * n; i++) if (pin[i]) np_++;
                pinIdx = new int[np_]; np_ = 0;
                if (pin != null) for (int i = 0; i < n * n; i++) if (pin[i]) pinIdx[np_++] = i;
            }
            void Pin() { foreach (int i in pinIdx) h[i] = pinValues[i]; }
            Pin();
            double Deficit(int q) { KW(kt, q, out double w0, out double w1, out double w2, out double w3); return klo[q] - Sum4(h, kia[q], w0, w1, w2, w3); }
            var delta = new double[n * n];
            double Down(bool final)
            {
                Array.Clear(delta, 0, delta.Length);
                double m1 = 0, m2 = 0; object gate = new object();
                Parallel.For(0, nv, po, () => (0.0, 0.0), (q, _, acc) =>
                {
                    int a = ia[q]; double tq = Tgt(q);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        double w0, w1, w2, w3;
                        if (pass == 0) W1(tx[q], tz[q], out w0, out w1, out w2, out w3); else W2(tx[q], tz[q], out w0, out w1, out w2, out w3);
                        double e = Sum4(h, a, w0, w1, w2, w3) - tq;
                        if (pass == 0) { if (e > acc.Item1) acc.Item1 = e; } else { if (e > acc.Item2) acc.Item2 = e; }
                        if (!(e > 1e-3)) continue;
                        double s0 = 1.0, s1 = 1.0, s2 = 1.0, s3 = 1.0;
                        if (!final)
                        {
                            s0 = footKept[a] ? KEPT_SHARE : 1.0; s1 = footKept[a + 1] ? KEPT_SHARE : 1.0; s2 = footKept[a + n] ? KEPT_SHARE : 1.0; s3 = footKept[a + n + 1] ? KEPT_SHARE : 1.0;
                        }
                        double ws0 = w0 * s0, ws1 = w1 * s1, ws2 = w2 * s2, ws3 = w3 * s3;
                        double den = ((w0 * ws0 + w1 * ws1) + w2 * ws2) + w3 * ws3;
                        den = den < 1e-12 || double.IsNaN(den) ? (double.IsNaN(den) ? den : 1e-12) : den;
                        MaxAt(delta, a, e * ws0 / den); MaxAt(delta, a + 1, e * ws1 / den); MaxAt(delta, a + n, e * ws2 / den); MaxAt(delta, a + n + 1, e * ws3 / den);
                    }
                    return acc;
                }, acc => { lock (gate) { if (acc.Item1 > m1) m1 = acc.Item1; if (acc.Item2 > m2) m2 = acc.Item2; } });
                Parallel.For(0, n, po, r => { for (int i = r * n; i < (r + 1) * n; i++) { double v = h[i] - delta[i]; h[i] = v < hfMin ? hfMin : v; } });
                Pin();
                return Math.Max(m1, m2);
            }
            var rise = new double[n * n];
            double Up()
            {
                double dmax = double.NegativeInfinity; bool any = false; object gate = new object();
                Parallel.For(0, nk, po, () => (double.NegativeInfinity, false), (q, _, acc) =>
                {
                    double d = Deficit(q);
                    if (d > acc.Item1 || double.IsNaN(d)) acc.Item1 = d;
                    if (d > 1e-3) acc.Item2 = true;
                    return acc;
                }, acc => { lock (gate) { if (acc.Item1 > dmax || double.IsNaN(acc.Item1)) dmax = acc.Item1; any |= acc.Item2; } });
                if (!any) return 0.0;
                Array.Clear(rise, 0, rise.Length);
                Parallel.For(0, nk, po, q =>
                {
                    double d = Deficit(q);              // h is unchanged since the first pass: the same value (no 150 MB array)
                    if (!(d > 1e-3)) return;
                    int a = kia[q];
                    KW(kt, q, out double w0, out double w1, out double w2, out double w3);
                    double s0 = footKept[a] ? 1.0 : KEPT_SHARE, s1 = footKept[a + 1] ? 1.0 : KEPT_SHARE, s2 = footKept[a + n] ? 1.0 : KEPT_SHARE, s3 = footKept[a + n + 1] ? 1.0 : KEPT_SHARE;
                    double ws0 = w0 * s0, ws1 = w1 * s1, ws2 = w2 * s2, ws3 = w3 * s3;
                    double den = ((w0 * ws0 + w1 * ws1) + w2 * ws2) + w3 * ws3;
                    den = den < 1e-12 ? 1e-12 : den;
                    MaxAt(rise, a, d * ws0 / den); MaxAt(rise, a + 1, d * ws1 / den); MaxAt(rise, a + n, d * ws2 / den); MaxAt(rise, a + n + 1, d * ws3 / den);
                });
                Parallel.For(0, n, po, r => { for (int i = r * n; i < (r + 1) * n; i++) { double v = h[i] + rise[i]; h[i] = v < h0[i] || double.IsNaN(v) ? v : h0[i]; } });
                Pin();
                return dmax;
            }
            int it = 0;
            for (it = 0; it < ITERS; it++)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Invoke(0.7f * it / ITERS);
                double a_ = Down(it >= ITERS / 2), b_ = Up();
                if (a_ <= 1e-3 && b_ <= 1e-3) break;
            }
            if (it == ITERS) it = ITERS - 1;
            for (int k = 0; k < 200; k++) { cancel.ThrowIfCancellationRequested(); progress?.Invoke(0.7f + 0.3f * k / 200); if (Up() <= 1e-3) break; }
            {
                bool anyBad = false; for (int q = 0; q < nk && !anyBad; q++) if (Deficit(q) > 1e-3) anyBad = true;
                if (anyBad)
                {   // feasible (h0 satisfies it): restore those cells
                    var bad = new List<int>();
                    for (int q = 0; q < nk; q++) if (Deficit(q) > 1e-3) bad.Add(q);
                    foreach (int q in bad) { int a = kia[q]; h[a] = h0[a]; h[a + 1] = h0[a + 1]; h[a + n] = h0[a + n]; h[a + n + 1] = h0[a + n + 1]; }
                    Pin();
                }
            }
            delta = null; rise = null;
            // the record
            long afterViol = 0, over05 = 0, over01 = 0; double emax = double.NegativeInfinity;
            for (int q = 0; q < nv; q++) { double e = Excess(q); if (e > 1e-3) afterViol++; if (e > 0.5) over05++; if (e > 0.1) over01++; if (e > emax || double.IsNaN(e)) emax = e; }
            long moved = 0, km = 0; double dzMax = double.NegativeInfinity;
            var movedVals = new List<double>(); var keptVals = new List<double>();
            for (int i = 0; i < n * n; i++)
            {
                double dz = hf[i] - h[i];
                if (dz > dzMax || double.IsNaN(dz)) dzMax = dz;
                if (dz > 1e-6) { moved++; movedVals.Add(dz); if (footKept[i]) { km++; keptVals.Add(dz); } }
            }
            long kViol = 0; double kExtra = double.NegativeInfinity;
            for (int q = 0; q < nk; q++)
            {
                if (Deficit(q) > 1e-3) kViol++;
                int a = kia[q];
                KW(kt, q, out double w0, out double w1, out double w2, out double w3);
                double ex = (((h0[a] - h[a]) * w0 + (h0[a + 1] - h[a + 1]) * w1) + (h0[a + n] - h[a + n]) * w2) + (h0[a + n + 1] - h[a + n + 1]) * w3;
                if (ex > kExtra || double.IsNaN(ex)) kExtra = ex;
            }
            var rec = new JObj().Set("sample_ft", SAMPLE_FT).Set("margin_ft", MARGIN_FT).Set("hidden_ft", HIDDEN_FT).Set("kept_share", KEPT_SHARE).Set("kept_tol_ft", KEPT_TOL_FT)
                .Set("kept_ground_samples", (long)nk).Set("kept_ground_max_extra_under_ft", nk > 0 ? UxNp.PyRound(kExtra, 3) : 0.0)
                .Set("kept_ground_bound_violations", kViol).Set("residual_visible_samples_over_0_5ft", over05)
                .Set("part_triangles", (long)pp.partTris).Set("before", before).Set("iterations", (long)(it + 1))
                .Set("after_violating", afterViol).Set("after_max_excess_ft", nv > 0 ? UxNp.PyRound(emax, 3) : 0.0)
                .Set("samples_lowered", moved).Set("max_lower_ft", UxNp.PyRound(dzMax, 3))
                .Set("mean_lower_ft", moved > 0 ? UxNp.PyRound(UxNp.Sum(movedVals.ToArray()) / moved, 3) : 0.0)
                .Set("kept_samples_lowered", km).Set("kept_lower_p50_p95_max_ft", km > 0 ? Pct3(keptVals.ToArray(), 50, 95, 100) : new List<object> { 0L, 0L, 0L });
            movedVals = null; keptVals = null;
            if (clientLift != null)
            {
                var mg = new double[nv];
                for (int q = 0; q < nv; q++)
                {
                    int a = ia[q];
                    mg[q] = MARGIN_FT + Math.Max(Math.Max(Math.Max(clientLift[a], clientLift[a + 1]), clientLift[a + n]), clientLift[a + n + 1]);
                }
                var mp = nv > 0 ? Pct3(mg, 50, 95, 100) : new List<object> { 0L, 0L, 0L };
                rec.Set("client_margin_p50_p95_max_ft", mp);
                rec.Set("residual_visible_samples_over_0_1ft", over01);
                log?.Invoke("hf under parts client: visible part samples need the terrain " + F2(UxJson.Num(mp[0])) + " ft (p50) / " + F2(UxJson.Num(mp[2])) + " ft (max) under them");
            }
            log?.Invoke("hf under parts: kept ground " + nk + " samples, bound violations " + kViol + ", HF lowered under them by at most " + F3(UxJson.Num(rec.Get("kept_ground_max_extra_under_ft"))) +
                " ft; residual visible part samples > 0.5 ft under the HF: " + over05);
            var kp = (List<object>)rec.Get("kept_lower_p50_p95_max_ft");
            log?.Invoke("hf under parts: " + pp.partTris + " part tris, " + nq + " samples (" + nHidden + " hidden by kept terrain), " + viol0 + " violating (max " + F2(UxJson.Num(before.Get("max_excess_ft"))) +
                " ft) -> " + afterViol + " (max " + F3(UxJson.Num(rec.Get("after_max_excess_ft"))) + "); " + moved + " HF samples lowered (max " + F2(UxJson.Num(rec.Get("max_lower_ft"))) + " ft), " + km +
                " of them kept ground (p95 " + F2(UxJson.Num(kp[1])) + " ft)");
            return (h, rec);
        }
        static string F2(double v) => UxImaging.PyFixed(v, 2);
        static string F3(double v) => UxImaging.PyFixed(v, 3);

        /// [round(float(x), 3) for x in np.percentile(v, qs)] (method 'linear': the sorted values at (n - 1) q / 100, numpy's _lerp).
        static List<object> Pct3(double[] v, params double[] qs)
        {
            var s = v; Array.Sort(s);          // in place: every caller hands over a scratch array
            var o = new List<object>();
            foreach (double q in qs) o.Add(UxNp.PyRound(Percentile(s, q), 3));
            return o;
        }
        /// np.percentile(sorted, q) for an ascending array: virtual index (n - 1) (q / 100), _lerp(below, above, gamma).
        public static double Percentile(double[] sorted, double q)
        {
            int n = sorted.Length;
            double idx = (n - 1) * (q / 100.0);
            double fl = Math.Floor(idx);
            int lo = (int)fl; if (lo < 0) lo = 0; if (lo > n - 1) lo = n - 1;
            int hi = Math.Min(lo + 1, n - 1);
            double g = idx - fl;
            double a = sorted[lo], b = sorted[hi], diff = b - a;
            return g >= 0.5 ? b - diff * (1 - g) : a + diff * g;
        }

        // ------------------------------------------------------------------------------------------------ bump_lift
        /// One HFBumpModelRSData surface group (Builder.bump_draws): world vertices P (k x 3), triangles I, uv0 (k x 2), the vertex alpha (k, 0..1;
        /// null: 1), the material's pixel program, its textures in sampler order (RGBA uint8, h x w x 4: the reference's float array is these
        /// bytes / 255) and usr_bump_map_tile_rate.
        public sealed class Draw
        {
            public string name, shader; public double[] P, uv, alpha; public int[] I; public List<(byte[] rgba, int w, int h)> tex = new List<(byte[], int, int)>(); public double[] tile;
        }

        /// bump_lift(draws, n, x0, z1, res, blur_ft): the client's RT_Bump vertex lift per HF sample at fade 1. HFB_4tex / HFB_4tex_vertalpha with
        /// an affine uv (lstsq residual < 1e-4): blue = lerp(lerp(lerp(B0, B1, m.r), B2, m.g), B3, m.b), B_k each texture's blue box-blurred over
        /// blur_ft (in texel space: round(blur_ft |grad u| tile_k w) texels, scipy uniform_filter, mode 'wrap'), sampled at tile_k uv, the mask at
        /// uv; 0 outside the draw's footprint; several draws: the maximum. -> (lift n x n, record).
        public static (double[] lift, JObj rec) BumpLift(IList<Draw> draws, int n, double x0, double z1, double res, Action<string> log, int threads = 0, CancellationToken cancel = default,
            double blurFt = BUMP_BLUR_FT)
        {
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            var lift = new double[n * n];
            var rdraws = new List<object>();
            var rec = new JObj().Set("blur_ft", blurFt).Set("draws", rdraws);
            var parts = new List<string>();
            var blurred = new Dictionary<(byte[] tex, int sv, int su), double[]>();
            int vaDraws = 0; long vaCovered = 0; double vaMax = 0;
            foreach (var d in draws)
            {
                if (d.shader == UxRuts.PROGRAM)
                {   // a rut layer (UxRuts): its own bound, no affine uv needed
                    var (ncv, mx, row) = VertAlphaLift(d, lift, n, x0, z1, res, blurFt, blurred, threads, cancel);
                    rdraws.Add(row); vaDraws++; vaCovered += ncv; vaMax = Math.Max(vaMax, mx);
                    continue;
                }
                int k = d.P.Length / 3;
                bool[] cov = UxTerrainStage.RasterCovered(d.P, d.I, d.I.Length / 3, x0, z1, res, n, n, threads, cancel);
                var A = new double[3 * k]; var bu = new double[k]; var bv = new double[k];
                for (int i = 0; i < k; i++) { A[3 * i] = d.P[3 * i]; A[3 * i + 1] = d.P[3 * i + 2]; A[3 * i + 2] = 1.0; bu[i] = d.uv[2 * i]; bv[i] = d.uv[2 * i + 1]; }
                double[] cu = UxLstsq.Solve(A, k, 3, bu), cv = UxLstsq.Solve(A, k, 3, bv);
                double resid = 1.0;
                if (k > 0)
                {
                    double ru = 0, rv = 0;
                    for (int i = 0; i < k; i++)
                    {   // A @ c: the dgemv row tail fma(a2, c2, fma(a0, c0, a1 c1))
                        double pu = UxNp.Fma(A[3 * i + 2], cu[2], UxNp.Fma(A[3 * i], cu[0], A[3 * i + 1] * cu[1]));
                        double pv = UxNp.Fma(A[3 * i + 2], cv[2], UxNp.Fma(A[3 * i], cv[0], A[3 * i + 1] * cv[1]));
                        ru = Math.Max(ru, Math.Abs(pu - bu[i])); rv = Math.Max(rv, Math.Abs(pv - bv[i]));
                    }
                    resid = Math.Max(ru, rv);
                }
                string sh = d.shader ?? "";
                double[] tile = d.tile ?? new[] { 1.0, 1.0, 1.0, 1.0 };
                bool exact = sh.StartsWith("HFB_4tex", StringComparison.Ordinal) && d.tex.Count >= 5 && resid < 1e-4;
                if (!exact)
                    throw new UxException("--hf-under-parts client: bump draw " + d.name + " (" + sh + ", " + d.tex.Count + " textures, uv residual " + UxImaging.PyFixed(resid, 6) +
                        ") is not an affine HFB_4tex draw: the reference's conservative maximum is not ported");
                double gu = UxRaceNum.NpHypot(cu[0], cu[1]), gv = UxRaceNum.NpHypot(cv[0], cv[1]);
                var Bk = new double[4][];
                for (int t = 0; t < 4; t++)
                {
                    var (im, w, hh) = d.tex[t];
                    long su = Math.Max(1, (long)UxNp.Round(blurFt * gu * tile[t] * w)), sv = Math.Max(1, (long)UxNp.Round(blurFt * gv * tile[t] * hh));
                    var blue = new double[w * hh]; for (int i = 0; i < blue.Length; i++) blue[i] = im[4 * i + 2] / 255.0;
                    Bk[t] = UniformFilterWrap(blue, hh, w, (int)Math.Min(sv, hh), (int)Math.Min(su, w), threads, cancel);
                }
                var M = d.tex[4];
                var o = new double[n * n];
                Parallel.For(0, n, po, r =>
                {
                    double Z = z1 - (r + 0.5) * res;
                    for (int c = 0; c < n; c++)
                    {
                        int i = r * n + c;
                        if (!cov[i]) { o[i] = 0.0; continue; }
                        double X = x0 + (c + 0.5) * res;
                        double u = (cu[0] * X + cu[1] * Z) + cu[2], v = (cv[0] * X + cv[1] * Z) + cv[2];
                        int mi = Texel(M.h, M.w, u, v);
                        double mr = M.rgba[4 * mi] / 255.0, mgc = M.rgba[4 * mi + 1] / 255.0, mb = M.rgba[4 * mi + 2] / 255.0;
                        double b0 = Bk[0][Texel(d.tex[0].h, d.tex[0].w, tile[0] * u, tile[0] * v)], b1 = Bk[1][Texel(d.tex[1].h, d.tex[1].w, tile[1] * u, tile[1] * v)];
                        double b2 = Bk[2][Texel(d.tex[2].h, d.tex[2].w, tile[2] * u, tile[2] * v)], b3 = Bk[3][Texel(d.tex[3].h, d.tex[3].w, tile[3] * u, tile[3] * v)];
                        double r3 = b0 + (b1 - b0) * mr;
                        double r4 = r3 + (b2 - r3) * mgc;
                        o[i] = r4 + (b3 - r4) * mb;
                    }
                });
                long ncov = 0;
                for (int i = 0; i < n * n; i++) { if (o[i] > lift[i] || double.IsNaN(o[i])) lift[i] = o[i]; if (cov[i]) ncov++; }
                var covVals = new double[ncov]; { long at = 0; for (int i = 0; i < n * n; i++) if (cov[i]) covVals[at++] = o[i]; }
                o = null;
                var pc = ncov > 0 ? Pct3(covVals, 50, 99, 100) : new List<object> { 0L, 0L, 0L };
                covVals = null;
                rdraws.Add(new JObj().Set("shader", sh).Set("textures", (long)d.tex.Count).Set("uv_affine_residual", UxNp.PyRound(resid, 6)).Set("mode", "exact")
                    .Set("covered_samples", ncov).Set("lift_p50_p99_max_ft", pc));
                parts.Add(sh + " exact p50 " + F2(UxJson.Num(pc[0])) + " p99 " + F2(UxJson.Num(pc[1])) + " max " + F2(UxJson.Num(pc[2])) + " ft");
            }
            if (vaDraws > 0) parts.Add(vaDraws + " " + UxRuts.PROGRAM + " (rut) draws, " + vaCovered + " samples, max " + F2(vaMax) + " ft");
            double lmax = double.NegativeInfinity; foreach (double v in lift) if (v > lmax) lmax = v;
            rec.Set("lift_max_ft", UxNp.PyRound(lmax, 3));
            log?.Invoke("hf under parts client: RT_Bump lift (fade 1) from " + draws.Count + " bump draw(s): " + string.Join("; ", parts));
            return (lift, rec);
        }

        /// The blur ladder of VertAlphaLift: round(2^(i / 4)), distinct (written out: no libm).
        static readonly int[] BLUR_LADDER = { 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 13, 16, 19, 23, 27, 32, 38, 45, 54, 64, 76, 91, 108, 128, 152, 181, 215, 256, 304, 362,
            431, 512, 609, 724, 861, 1024, 1218, 1448, 1722, 2048, 2435, 2896, 3444, 4096, 4871, 5793, 6889, 8192 };
        /// The ladder size at or below x (at least 1).
        static int LadderFloor(double x)
        {
            int o = 1; foreach (int v in BLUR_LADDER) { if (v <= x) o = v; else break; }
            return o;
        }
        /// An HFB_1tex_vertalpha draw (the rut layers, UxRuts; the C# importer's own, UNTAMED_NATIONALS.md M14): RT_Bump.rgb = lerp(under, tex.rgb,
        /// tex.a x the vertex alpha), so where the interpolated vertex alpha is above 0 the lift lies between the lift under it and the texture's
        /// blue: lift = max(lift, blue) bounds it. The blue box-blurred over blurFt as BumpLift's, at each triangle's own uv scale (its |grad u|,
        /// |grad v|: a ribbon's uv stretches on the outside of a turn), the texel count rounded down to BLUR_LADDER (a smaller blur keeps more of
        /// the peaks: an upper bound). Every HF sample centre in a triangle (edges included). -> (covered samples, their largest lift, record).
        static (long covered, double max, JObj row) VertAlphaLift(Draw d, double[] lift, int n, double x0, double z1, double res, double blurFt,
            Dictionary<(byte[] tex, int sv, int su), double[]> blurred, int threads, CancellationToken cancel)
        {
            if (d.tex.Count < 1 || d.alpha == null) throw new UxException("bump draw " + d.name + " (" + d.shader + "): no texture or vertex alpha");
            var (im, w, h) = d.tex[0];
            var vals = new List<double>(); var seen = new HashSet<int>();
            int nt = d.I.Length / 3, minSu = int.MaxValue, minSv = int.MaxValue;
            for (int t = 0; t < nt; t++)
            {
                cancel.ThrowIfCancellationRequested();
                int ia = d.I[3 * t], ib = d.I[3 * t + 1], ic = d.I[3 * t + 2];
                double ax = d.P[3 * ia], az = d.P[3 * ia + 2], bx = d.P[3 * ib] - ax, bz = d.P[3 * ib + 2] - az, cx = d.P[3 * ic] - ax, cz = d.P[3 * ic + 2] - az;
                double det = bx * cz - cx * bz;
                if (Math.Abs(det) < 1e-6) continue;                         // degenerate: no area
                if (d.alpha[ia] <= 0 && d.alpha[ib] <= 0 && d.alpha[ic] <= 0) continue;
                // the uv gradient over (x, z)
                double du1 = d.uv[2 * ib] - d.uv[2 * ia], du2 = d.uv[2 * ic] - d.uv[2 * ia], dv1 = d.uv[2 * ib + 1] - d.uv[2 * ia + 1], dv2 = d.uv[2 * ic + 1] - d.uv[2 * ia + 1];
                double gux = (du1 * cz - du2 * bz) / det, guz = (du2 * bx - du1 * cx) / det, gvx = (dv1 * cz - dv2 * bz) / det, gvz = (dv2 * bx - dv1 * cx) / det;
                int su = Math.Min(w, LadderFloor(blurFt * Math.Sqrt(gux * gux + guz * guz) * w)), sv = Math.Min(h, LadderFloor(blurFt * Math.Sqrt(gvx * gvx + gvz * gvz) * h));
                minSu = Math.Min(minSu, su); minSv = Math.Min(minSv, sv);
                if (!blurred.TryGetValue((im, sv, su), out var B))
                {
                    var blue = new double[w * h]; for (int i = 0; i < blue.Length; i++) blue[i] = im[4 * i + 2] / 255.0;
                    blurred[(im, sv, su)] = B = UniformFilterWrap(blue, h, w, sv, su, threads, cancel);
                }
                // the samples whose centre lies in the triangle (barycentric, edges in)
                double mnx = Math.Min(0, Math.Min(bx, cx)) + ax, mxx = Math.Max(0, Math.Max(bx, cx)) + ax, mnz = Math.Min(0, Math.Min(bz, cz)) + az, mxz = Math.Max(0, Math.Max(bz, cz)) + az;
                int c0 = Math.Max(0, (int)Math.Floor((mnx - x0) / res - 0.5)), c1 = Math.Min(n - 1, (int)Math.Ceiling((mxx - x0) / res - 0.5));
                int r0 = Math.Max(0, (int)Math.Floor((z1 - mxz) / res - 0.5)), r1 = Math.Min(n - 1, (int)Math.Ceiling((z1 - mnz) / res - 0.5));
                for (int r = r0; r <= r1; r++)
                {
                    double pz = z1 - (r + 0.5) * res - az;
                    for (int c = c0; c <= c1; c++)
                    {
                        double px = x0 + (c + 0.5) * res - ax;
                        double l1 = (px * cz - cx * pz) / det, l2 = (bx * pz - px * bz) / det, l0 = 1 - l1 - l2;
                        if (l0 < -1e-9 || l1 < -1e-9 || l2 < -1e-9) continue;
                        double a = l0 * d.alpha[ia] + l1 * d.alpha[ib] + l2 * d.alpha[ic];
                        if (!(a > 0)) continue;
                        double u = l0 * d.uv[2 * ia] + l1 * d.uv[2 * ib] + l2 * d.uv[2 * ic], v = l0 * d.uv[2 * ia + 1] + l1 * d.uv[2 * ib + 1] + l2 * d.uv[2 * ic + 1];
                        double o = B[Texel(h, w, u, v)];
                        int i = r * n + c;
                        if (o > lift[i] || double.IsNaN(o)) lift[i] = o;
                        if (seen.Add(i)) vals.Add(o);
                    }
                }
            }
            double mx = 0; foreach (double v in vals) mx = Math.Max(mx, v);
            long ncov = vals.Count;
            var pc = ncov > 0 ? Pct3(vals.ToArray(), 50, 99, 100) : new List<object> { 0L, 0L, 0L };
            var row = new JObj().Set("shader", d.shader).Set("textures", (long)d.tex.Count).Set("mode", "vertalpha max").Set("name", d.name)
                .Set("blur_texels_min", new List<object> { (long)(minSu == int.MaxValue ? 0 : minSu), (long)(minSv == int.MaxValue ? 0 : minSv) })
                .Set("covered_samples", ncov).Set("lift_p50_p99_max_ft", pc);
            return (ncov, mx, row);
        }
        /// S(im, u, v): the texel im[floor(mod(v, 1) h) % h, floor(mod(u, 1) w) % w] (row-major index).
        static int Texel(int h, int w, double u, double v)
        {
            long r = (long)Math.Floor(NpMod1(v) * h) % h, c = (long)Math.Floor(NpMod1(u) * w) % w;
            return (int)(r * w + c);
        }
        /// np.mod(x, 1.0): fmod, + 1 when negative and not zero.
        static double NpMod1(double x)
        {
            double m = x % 1.0;
            if (m != 0) { if (m < 0) m += 1.0; }
            else m = 0.0;
            return m;
        }

        /// scipy.ndimage.uniform_filter(a, size=(sr, sc), mode='wrap') of a float64 (h, w) array: uniform_filter1d along axis 0, then axis 1
        /// (a size of 1 skips its axis), each line extended periodically by size / 2 before and size - size / 2 - 1 after, the window sum
        /// tmp added in order, out[0] = tmp / size, then tmp += in[i + size - 1] - in[i - 1] (the difference first), out[i] = tmp / size.
        public static double[] UniformFilterWrap(double[] a, int h, int w, int sr, int sc, int threads = 0, CancellationToken cancel = default)
        {
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            var cur = (double[])a.Clone();
            if (sr > 1)
            {
                var o = new double[cur.Length];
                Parallel.For(0, w, po, () => (new double[h + sr], new double[h]), (c, _, buf) =>
                {
                    for (int r = 0; r < h; r++) buf.Item1[r] = cur[r * w + c];
                    Filter1D(buf.Item1, h, sr, buf.Item2);
                    for (int r = 0; r < h; r++) o[r * w + c] = buf.Item2[r];
                    return buf;
                }, _ => { });
                cur = o;
            }
            if (sc > 1)
            {
                var o = new double[cur.Length];
                Parallel.For(0, h, po, () => (new double[w + sc], new double[w]), (r, _, buf) =>
                {
                    Array.Copy(cur, r * w, buf.Item1, 0, w);
                    Filter1D(buf.Item1, w, sc, buf.Item2);
                    Array.Copy(buf.Item2, 0, o, r * w, w);
                    return buf;
                }, _ => { });
                cur = o;
            }
            return cur;
        }
        /// One line (line[0 .. len) on input, used as scratch) through NI_UniformFilter1D with 'wrap' borders (size <= len).
        static void Filter1D(double[] line, int len, int size, double[] o)
        {
            int size1 = size / 2, size2 = size - size1 - 1;
            var ext = new double[len + size1 + size2];
            for (int i = 0; i < size1; i++) ext[i] = line[(len - size1 + i) % len];
            for (int i = 0; i < len; i++) ext[size1 + i] = line[i];
            for (int i = 0; i < size2; i++) ext[size1 + len + i] = line[i % len];
            double tmp = 0.0;
            for (int ll = 0; ll < size; ll++) tmp += ext[ll];
            o[0] = tmp / size;
            for (int ll = 1; ll < len; ll++)
            {
                tmp += ext[ll + size - 1] - ext[ll - 1];
                o[ll] = tmp / size;
            }
        }
    }

    /// --hf-under-parts erase (no reference: the C# importer's own, UNTAMED_NATIONALS.md M12) and the teeth scan. The client lifts every terrain
    /// vertex by fade x RT_Bump.b (ReflexTerrainInput.hlsl RfxRTBumpDisplace), and RT_Bump is the level's HFBumpModelRSData meshes alpha-blended
    /// in ascending SortBias over the clear colour (0.5, 1, 0) (Rendering/ReflexRTBump.cs). 'client' lowered the heightfield by that lift but
    /// pinned the race corridor, so the lift still pushed the terrain over the rock there. 'erase' keeps the 'on' heightfield (the ridable
    /// surface of 'on') and adds one more bump model, drawn after the base bumps, that writes the clear colour with alpha 1 over the
    /// heightfield samples near the visible rock: the lift there is 0.
    ///   Core(...)            the corners of every HF cell holding a visible part sample less than reach (the largest lift + MARGIN_FT) above
    ///                        the drawn terrain (both cell diagonals)
    ///   Erased(core, n)      the core dilated by PAD samples (square): the vertex fetch reads RT_Bump at the mip whose texel spans two height
    ///                        cells, trilinear (that level and the next, texels of 1 - 2 and 2 - 4 ft), bilinear (+-1.5 texels): LEAK below is
    ///                        the worst share of an outside lift that still reaches a vertex k samples inside the erased region
    ///   Rects / Assets       the erased samples' 1 ft squares (grown by GROW_FT so neighbouring quads overlap: no rasterisation crack) merged
    ///                        into rectangles per 1,024-sample block, one model per block (origin at its centre: every corner exact in float16)
    ///   Scan(...)            the teeth scan: the drawn terrain = DISP + the effective lift (the base lift, LEAK x the nearby maximum inside the
    ///                        erased region) against every visible part sample, both diagonals; covered samples (> TOL_FT) in clusters
    public static class UxHfEraser
    {
        public const int PAD = 4, BLOCK = 1024;
        /// A rectangle on the grid's edge goes this far past it (the outside counts as its edge sample continued: Inside).
        public const double EDGE_FT = 8.0;
        public const double GROW_FT = 0.5, TOL_FT = 0.05, GRID_FT = 4.0, MIN_CLUSTER_FT2 = 5.0;
        public const long ID_BASE = 18_000_010;
        /// The worst share of the lift outside the erased region at a vertex whose nearest non-erased sample is k samples away (index k; 0 for
        /// k >= LEAK.Length). Measured on the shader's fetch (random texel phase, rotation and level fraction: 0.75, 0.28, 0.075, 0.015, 0.002,
        /// 0.0003, 0 at an eraser edge 1 .. 7 ft from the vertex: an erased sample's square grown by GROW_FT puts the edge k ft away) and rounded up.
        static readonly double[] LEAK = { 1.0, 1.0, 0.8, 0.3, 0.08, 0.015, 0.003, 0.0005 };
        public static string Name(string shortName) => "UXH_" + shortName + "_Eraser";

        /// The core vertices and the number of visible part samples that set them (h: the drawn heightfield in the lifted frame). near (null: none):
        /// per sample a larger lift close by (the rut layers, UxRuts: their largest lift within LEAK.Length samples, NearMax), so a cell there
        /// takes reach MARGIN_FT + near when that is more; elsewhere the core is the same as without it.
        public static bool[] Core(UxHfUnder.Prepared pp, double[] h, double reach, out long samples, double[] near = null)
        {
            int n = pp.n; var core = new bool[n * n]; samples = 0;
            for (int q = 0; q < pp.nv; q++)
            {
                double rq = near == null ? reach : Math.Max(reach, UxHfUnder.MARGIN_FT + near[pp.ia[q]]);
                if (!(pp.yl[q] - Drawn(h, n, pp.ia[q], pp.tx[q], pp.tz[q]) < rq)) continue;
                int a = pp.ia[q]; core[a] = true; core[a + 1] = true; core[a + n] = true; core[a + n + 1] = true; samples++;
            }
            return core;
        }
        /// The higher of the cell's two triangles at (tx, tz) and that triangle's slope (|gradient| per cell).
        static double Drawn(double[] h, int n, int a, double tx, double tz, out double slope)
        {
            double h0 = h[a], h1 = h[a + 1], h2 = h[a + n], h3 = h[a + n + 1];
            double d1, g1x, g1z, d2, g2x, g2z;
            if (tx + tz <= 1) { d1 = (1 - tx - tz) * h0 + tx * h1 + tz * h2; g1x = h1 - h0; g1z = h2 - h0; }
            else { d1 = (1 - tz) * h1 + (1 - tx) * h2 + (tx + tz - 1) * h3; g1x = h3 - h2; g1z = h3 - h1; }
            if (tx >= tz) { d2 = (1 - tx) * h0 + (tx - tz) * h1 + tz * h3; g2x = h1 - h0; g2z = h3 - h1; }
            else { d2 = (1 - tz) * h0 + (tz - tx) * h2 + tx * h3; g2x = h3 - h2; g2z = h2 - h0; }
            if (d1 >= d2) { slope = Math.Sqrt(g1x * g1x + g1z * g1z); return d1; }
            slope = Math.Sqrt(g2x * g2x + g2z * g2z); return d2;
        }
        /// The higher of the cell's two triangles at (tx, tz) (UxHfUnder's W1 / W2).
        static double Drawn(double[] h, int n, int a, double tx, double tz)
        {
            double h0 = h[a], h1 = h[a + 1], h2 = h[a + n], h3 = h[a + n + 1];
            double d1 = tx + tz <= 1 ? (1 - tx - tz) * h0 + tx * h1 + tz * h2 : (1 - tz) * h1 + (1 - tx) * h2 + (tx + tz - 1) * h3;
            double d2 = tx >= tz ? (1 - tx) * h0 + (tx - tz) * h1 + tz * h3 : (1 - tz) * h0 + (tz - tx) * h2 + tx * h3;
            return Math.Max(d1, d2);
        }

        /// The largest of lift within LEAK.Length samples (a square) of every sample, from the samples where lift is above 0 (a sparse lift: the
        /// rut layers along the line).
        public static double[] NearMax(double[] lift, int n)
        {
            int r = LEAK.Length; var o = new double[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double v = lift[y * n + x];
                    if (!(v > 0)) continue;
                    for (int yy = Math.Max(0, y - r); yy <= Math.Min(n - 1, y + r); yy++)
                        for (int xx = Math.Max(0, x - r); xx <= Math.Min(n - 1, x + r); xx++)
                            if (v > o[yy * n + xx]) o[yy * n + xx] = v;
                }
            return o;
        }

        /// The core dilated by PAD samples (a square: Chebyshev distance).
        public static bool[] Erased(bool[] core, int n) => Dilate(core, n, PAD);
        static bool[] Dilate(bool[] m, int n, int r)
        {
            var rows = new bool[n * n]; var o = new bool[n * n];
            for (int y = 0; y < n; y++)
            {
                int last = int.MinValue / 2;
                for (int x = 0; x < n; x++) { if (m[y * n + x]) last = x; rows[y * n + x] = x - last <= r; }
                last = int.MaxValue / 2;
                for (int x = n - 1; x >= 0; x--) { if (m[y * n + x]) last = x; if (last - x <= r) rows[y * n + x] = true; }
            }
            for (int x = 0; x < n; x++)
            {
                int last = int.MinValue / 2;
                for (int y = 0; y < n; y++) { if (rows[y * n + x]) last = y; o[y * n + x] = y - last <= r; }
                last = int.MaxValue / 2;
                for (int y = n - 1; y >= 0; y--) { if (rows[y * n + x]) last = y; if (last - y <= r) o[y * n + x] = true; }
            }
            return o;
        }
        /// The Chebyshev distance of every sample to the nearest sample that is not erased (0 outside the erased region), capped at cap. The
        /// grid's outside continues its edge samples (Build extends a rectangle on the grid's edge EDGE_FT past it).
        static byte[] Inside(bool[] erased, int n, int cap)
        {
            var d = new byte[n * n];
            for (int i = 0; i < d.Length; i++) d[i] = erased[i] ? (byte)cap : (byte)0;
            int At(int y, int x) => d[Math.Min(n - 1, Math.Max(0, y)) * n + Math.Min(n - 1, Math.Max(0, x))];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    int i = y * n + x; if (d[i] == 0) continue;
                    int v = Math.Min(Math.Min(At(y - 1, x - 1), At(y - 1, x)), Math.Min(At(y - 1, x + 1), At(y, x - 1))) + 1;
                    if (v < d[i]) d[i] = (byte)v;
                }
            for (int y = n - 1; y >= 0; y--) for (int x = n - 1; x >= 0; x--)
                {
                    int i = y * n + x; if (d[i] == 0) continue;
                    int v = Math.Min(Math.Min(At(y + 1, x + 1), At(y + 1, x)), Math.Min(At(y + 1, x - 1), At(y, x + 1))) + 1;
                    if (v < d[i]) d[i] = (byte)v;
                }
            return d;
        }
        /// The lift a terrain vertex gets with the eraser drawn: the base lift (fade 1, UxHfUnder.BumpLift) outside the erased region, inside it
        /// LEAK[k] x the largest base lift within LEAK.Length samples (k: Inside); erased null: the base lift.
        public static double[] EffectiveLift(double[] lift, bool[] erased, int n)
        {
            if (erased == null) return (double[])lift.Clone();
            int reach = LEAK.Length;
            byte[] k = Inside(erased, n, reach);
            // the largest lift within reach samples (square), separable (the row maxima as float, rounded up: a bound)
            var rows = new float[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    double m = 0; for (int dx = Math.Max(0, x - reach); dx <= Math.Min(n - 1, x + reach); dx++) m = Math.Max(m, lift[y * n + dx]);
                    float f = (float)m; if (f < m) f = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(f) + 1);     // m >= 0
                    rows[y * n + x] = f;
                }
            var o = new double[n * n];
            for (int x = 0; x < n; x++) for (int y = 0; y < n; y++)
                {
                    int i = y * n + x, ki = k[i];
                    if (ki == 0) { o[i] = lift[i]; continue; }
                    if (ki >= LEAK.Length) { o[i] = 0.0; continue; }
                    double m = 0; for (int dy = Math.Max(0, y - reach); dy <= Math.Min(n - 1, y + reach); dy++) m = Math.Max(m, rows[dy * n + x]);
                    o[i] = LEAK[ki] * m;
                }
            return o;
        }

        // ------------------------------------------------------------------------------------------------ the scan
        /// One cluster of covered samples: area, mean position, depth (max, p90), the share whose cell holds kept ground / was not lowered /
        /// lies in the race corridor, and the sheet: how far (horizontally) the drawn terrain stands in front of a covered sample (its depth
        /// over the drawn triangle's slope: p90, max).
        public sealed class Cluster { public double area, x, z, maxDepth, p90, keptPct, unloweredPct, pinPct, sheetP90, sheetMax; public long samples; }
        public sealed class Teeth
        {
            public long visible, covered, corridorCovered; public double area, maxDepth; public List<Cluster> clusters = new List<Cluster>();
            public double CorridorArea => corridorCovered * UxHfUnder.SAMPLE_FT * UxHfUnder.SAMPLE_FT / 2;
            /// The clusters of at least MIN_CLUSTER_FT2, largest first.
            public JObj Record(int top = 25)
            {
                var rows = new List<object>();
                for (int i = 0; i < clusters.Count && i < top; i++)
                {
                    var c = clusters[i];
                    rows.Add(new JObj().Set("area_ft2", UxNp.PyRound(c.area, 1)).Set("x", UxNp.PyRound(c.x, 1)).Set("z", UxNp.PyRound(c.z, 1)).Set("max_ft", UxNp.PyRound(c.maxDepth, 2))
                        .Set("p90_ft", UxNp.PyRound(c.p90, 2)).Set("kept_cell_pct", UxNp.PyRound(c.keptPct, 1)).Set("unlowered_pct", UxNp.PyRound(c.unloweredPct, 1))
                        .Set("corridor_pct", UxNp.PyRound(c.pinPct, 1)).Set("sheet_p90_max_ft", new List<object> { UxNp.PyRound(c.sheetP90, 2), UxNp.PyRound(c.sheetMax, 2) }));
                }
                return new JObj().Set("tol_ft", TOL_FT).Set("visible_samples", visible).Set("covered_samples", covered).Set("covered_ft2", UxNp.PyRound(area, 1))
                    .Set("corridor_covered_ft2", UxNp.PyRound(CorridorArea, 1))
                    .Set("max_depth_ft", UxNp.PyRound(maxDepth, 2)).Set("clusters", (long)clusters.Count).Set("largest", rows);
            }
            public string Line() => covered + " of " + visible + " visible part samples covered (" + UxImaging.PyFixed(area, 1) + " ft2, " + UxImaging.PyFixed(CorridorArea, 1) +
                " ft2 in the race corridor, max " + UxImaging.PyFixed(maxDepth, 2) + " ft) in " + clusters.Count + " clusters >= " + UxImaging.PyFixed(MIN_CLUSTER_FT2, 0) + " ft2";
        }
        /// The teeth scan: disp = the heightfield the client draws (the built DISP in the lifted frame), lift = the effective lift
        /// (EffectiveLift; null: none), stage = the heightfield before --hf-under-parts (a cell whose corners it did not lower counts as 'unlowered'),
        /// corridor = the race corridor (or null). A visible part sample is covered when the drawn terrain lies more than TOL_FT above it
        /// (either diagonal); its area is SAMPLE_FT^2 / 2. Clusters: the covered samples on a GRID_FT grid, dilated once (cross), 4-connected.
        public static Teeth Scan(UxHfUnder.Prepared pp, double[] disp, double[] lift, double[] stage, double x0, double z1, double res, bool[] corridor = null)
        {
            int n = pp.n; double[] h = disp;            // lift null: the heightfield alone
            if (lift != null) { h = new double[n * n]; for (int i = 0; i < h.Length; i++) h[i] = disp[i] + lift[i]; }
            var keptCell = new bool[n * n]; for (int q = 0; q < pp.nk; q++) keptCell[pp.kia[q]] = true;
            var t = new Teeth { visible = pp.nv };
            var idx = new List<int>(); var dep = new List<double>(); var sheet = new List<double>();
            double a = UxHfUnder.SAMPLE_FT * UxHfUnder.SAMPLE_FT / 2;
            for (int q = 0; q < pp.nv; q++)
            {
                double e = Drawn(h, n, pp.ia[q], pp.tx[q], pp.tz[q], out double slope) - pp.yl[q];
                if (!(e > TOL_FT)) continue;
                idx.Add(q); dep.Add(e); sheet.Add(e * res / Math.Max(slope, 1e-9)); if (e > t.maxDepth) t.maxDepth = e;
            }
            t.covered = idx.Count; t.area = idx.Count * a;
            if (idx.Count == 0) return t;
            int gn = (int)(n * res / GRID_FT) + 1;
            var gx = new int[idx.Count]; var gz = new int[idx.Count]; var px = new double[idx.Count]; var pz = new double[idx.Count];
            var m = new bool[gn * gn];
            for (int i = 0; i < idx.Count; i++)
            {
                int q = idx[i], r = pp.ia[q] / n, c = pp.ia[q] % n;
                px[i] = x0 + (c + 0.5 + pp.tx[q]) * res; pz[i] = z1 - (r + 0.5 + pp.tz[q]) * res;
                if (corridor != null && corridor[Math.Min(n - 1, Math.Max(0, (int)Math.Floor(z1 - pz[i]))) * n + Math.Min(n - 1, Math.Max(0, (int)Math.Floor(px[i] - x0)))]) t.corridorCovered++;
                gx[i] = Math.Min(gn - 1, Math.Max(0, (int)Math.Floor((px[i] - x0) / GRID_FT))); gz[i] = Math.Min(gn - 1, Math.Max(0, (int)Math.Floor((z1 - pz[i]) / GRID_FT)));
                m[gz[i] * gn + gx[i]] = true;
            }
            var dm = UxNd.BinaryDilation(m, gn, gn, 1, true);
            var lab = new int[gn * gn]; int nl = 0; var stack = new Stack<int>();
            for (int s = 0; s < dm.Length; s++)
            {
                if (!dm[s] || lab[s] != 0) continue;
                lab[s] = ++nl; stack.Push(s);
                while (stack.Count > 0)
                {
                    int u = stack.Pop(), uy = u / gn, ux = u % gn;
                    foreach (int v in new[] { ux > 0 ? u - 1 : -1, ux < gn - 1 ? u + 1 : -1, uy > 0 ? u - gn : -1, uy < gn - 1 ? u + gn : -1 })
                        if (v >= 0 && dm[v] && lab[v] == 0) { lab[v] = nl; stack.Push(v); }
                }
            }
            var members = new Dictionary<int, List<int>>();
            for (int i = 0; i < idx.Count; i++) { int l = lab[gz[i] * gn + gx[i]]; if (!members.TryGetValue(l, out var li)) members[l] = li = new List<int>(); li.Add(i); }
            foreach (var kv in members)
            {
                var li = kv.Value;
                if (li.Count * a < MIN_CLUSTER_FT2) continue;
                double sx = 0, sz = 0, mx = double.NegativeInfinity; long kept = 0, unl = 0, pin = 0; var ds = new double[li.Count]; var ss = new double[li.Count];
                for (int j = 0; j < li.Count; j++)
                {
                    int i = li[j], q = idx[i], ca = pp.ia[q];
                    sx += px[i]; sz += pz[i]; ds[j] = dep[i]; ss[j] = sheet[i]; if (dep[i] > mx) mx = dep[i];
                    if (keptCell[ca]) kept++;
                    if (stage != null && disp[ca] >= stage[ca] - 1e-3 && disp[ca + 1] >= stage[ca + 1] - 1e-3 && disp[ca + n] >= stage[ca + n] - 1e-3 && disp[ca + n + 1] >= stage[ca + n + 1] - 1e-3) unl++;
                    if (corridor != null)
                    {
                        int col = Math.Min(n - 1, Math.Max(0, (int)Math.Floor(px[i] - x0))), row = Math.Min(n - 1, Math.Max(0, (int)Math.Floor(z1 - pz[i])));
                        if (corridor[row * n + col]) pin++;
                    }
                }
                Array.Sort(ds); Array.Sort(ss);
                t.clusters.Add(new Cluster { samples = li.Count, area = li.Count * a, x = sx / li.Count, z = sz / li.Count, maxDepth = mx, p90 = UxHfUnder.Percentile(ds, 90),
                    sheetP90 = UxHfUnder.Percentile(ss, 90), sheetMax = ss[ss.Length - 1],
                    keptPct = 100.0 * kept / li.Count, unloweredPct = 100.0 * unl / li.Count, pinPct = 100.0 * pin / li.Count });
            }
            t.clusters.Sort((u, w) => w.area.CompareTo(u.area) != 0 ? w.area.CompareTo(u.area) : u.x.CompareTo(w.x));
            return t;
        }

        // ------------------------------------------------------------------------------------------------ the eraser mesh
        /// The erased samples of the block [r0, r0 + size) x [c0, c0 + size) as rectangles (r0, c0, r1, c1: rows r0 .. r1 - 1, columns c0 .. c1 - 1):
        /// each row's runs, a run extended down while the next row has the same run.
        public static List<(int r0, int c0, int r1, int c1)> Rects(bool[] erased, int n, int br, int bc, int size)
        {
            var o = new List<(int, int, int, int)>();
            var open = new Dictionary<(int, int), int>();          // (c0, c1) -> its first row
            int rEnd = Math.Min(n, br + size), cEnd = Math.Min(n, bc + size);
            for (int r = br; r <= rEnd; r++)
            {
                var runs = new HashSet<(int, int)>();
                if (r < rEnd)
                    for (int c = bc; c < cEnd;)
                    {
                        if (!erased[r * n + c]) { c++; continue; }
                        int c1 = c; while (c1 < cEnd && erased[r * n + c1]) c1++;
                        runs.Add((c, c1)); c = c1;
                    }
                var close = new List<(int, int)>();
                foreach (var kv in open) if (!runs.Contains(kv.Key)) close.Add(kv.Key);
                close.Sort();
                foreach (var k in close) { o.Add((open[k], k.Item1, r, k.Item2)); open.Remove(k); }
                var add = new List<(int, int)>(runs); add.Sort();
                foreach (var k in add) if (!open.ContainsKey(k)) open[k] = r;
            }
            o.Sort();
            return o;
        }

        public sealed class Result { public UxAssetMap assets = new UxAssetMap(); public List<UxElem> elems = new List<UxElem>(); public JObj record; }
        /// The eraser's assets and entities: per BLOCK x BLOCK sample block with erased samples one surface + model UXH_<short>_Eraser_<i> (groups
        /// within the group limits, at most MaxGroupsPerModel per model), one material UXH_<short>_Eraser = the base bump material with every
        /// texture re-pointed to the texture UXH_<short>_Eraser (A8R8G8B8 8 x 8, the clear colour (128, 255, 0), alpha 255: every bump layer
        /// and the mask the same constant, so the program's output is that colour, alpha 1 x the vertex alpha 255), one HFBumpModelRSData per
        /// model (a copy of the base bump entity: ids ID_BASE + i, SortBias the base's largest + 1, after it in the scene).
        public static Result Build(bool[] erased, int n, double x0, double z1, double res, string shortName, UxElem bumpProto, double sortBias, byte[] bumpMaterial,
            Action<string> log)
        {
            var res_ = new Result();
            string nm = Name(shortName);
            // the material: the base bump program, every texture the constant
            var (_, texs, _) = UxDirtLook.MaterialTextures(bumpMaterial);
            var shs = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var x in new UxBxml(bumpMaterial).ToTree().Iter())
                if (x.tag == "VertexShader" || x.tag == "PixelShader" || x.tag == "Shaders") { string a = x.AttrStr("asset"); if (!string.IsNullOrEmpty(a)) shs.Add(a); }
            string shader = null; foreach (string a in shs) { shader = a; break; }
            if (shader == null || !(shader.StartsWith("HFB_4tex", StringComparison.Ordinal) || shader == "HFB_1tex_vertalpha"))
                throw new UxException("--hf-under-parts erase: the base bump material's program " + (shader ?? "(none)") + " is not HFB_4tex* / HFB_1tex_vertalpha");
            var B = new UxBxml(bumpMaterial);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string t in texs)
            {
                int cnt = 0; foreach (string s in B.strings) if (s == t) cnt++;
                if (cnt != 1) throw new UxException("--hf-under-parts erase: the base bump material names texture " + t + " " + cnt + " times in its strings");
                map[t] = nm;
            }
            B.ReplaceStrings(map);
            byte[] mat = B.ToBytes();
            var check = UxDirtLook.MaterialTextures(mat).textures;
            if (check.Count != texs.Count || check.Exists(t => t != nm)) throw new UxException("--hf-under-parts erase: the eraser material's textures are " + string.Join(", ", check));
            var px = new byte[8 * 8 * 3];
            for (int i = 0; i < 64; i++) { px[3 * i] = 128; px[3 * i + 1] = 255; px[3 * i + 2] = 0; }
            byte[] tex = UxScreens.Encode(new UxImage(px, 8, 8, 3), "A8R8G8B8").data;
            res_.assets.Set(nm, "texture", tex, "ux_hferaser", "the RT_Bump clear colour (128, 255, 0), alpha 255 (A8R8G8B8 8 x 8)");
            res_.assets.Set(nm, "material", mat, "ux_hferaser", "the base bump material (" + shader + ") with its " + texs.Count + " textures re-pointed to " + nm);
            // the meshes
            double y = UxPcScene.GetMatrix(bumpProto)[13];
            var rows = new List<object>(); long cells = 0, rects = 0, verts = 0, tris = 0, bytes = 0; int mi = 0;
            for (int i = 0; i < erased.Length; i++) if (erased[i]) cells++;
            // a block is BLOCK ft a side (BLOCK samples at 1 ft): its corner offsets must stay exact in float16 (a free ride world's 2 ft
            // samples: half as many per block)
            int blk = Math.Max(1, (int)(BLOCK / res));
            for (int br = 0; br < n; br += blk)
                for (int bc = 0; bc < n; bc += blk)
                {
                    var rl = Rects(erased, n, br, bc, blk);
                    if (rl.Count == 0) continue;
                    double ox = x0 + (bc + blk / 2) * res, oz = z1 - (br + blk / 2) * res;
                    var pos = new double[rl.Count * 12]; var tl = new int[rl.Count * 6];
                    for (int k = 0; k < rl.Count; k++)
                    {
                        var (r0, c0, r1, c1) = rl[k];
                        double xa = x0 + c0 * res - GROW_FT - ox, xb = x0 + c1 * res + GROW_FT - ox, za = z1 - r0 * res + GROW_FT - oz, zb = z1 - r1 * res - GROW_FT - oz;
                        if (c0 == 0) xa -= EDGE_FT; if (c1 == n) xb += EDGE_FT; if (r0 == 0) za += EDGE_FT; if (r1 == n) zb -= EDGE_FT;
                        double[] cx = { xa, xb, xa, xb }, cz = { za, za, zb, zb };
                        for (int v = 0; v < 4; v++)
                        {
                            foreach (double w in new[] { cx[v], cz[v] })
                                if ((double)UxNp.HalfToFloat(UxNp.DoubleToHalf(w)) != w) throw new UxException("--hf-under-parts erase: corner offset " + w + " is not exact in float16");
                            pos[12 * k + 3 * v] = cx[v]; pos[12 * k + 3 * v + 1] = 0.0; pos[12 * k + 3 * v + 2] = cz[v];
                        }
                        int b = 4 * k; tl[6 * k] = b; tl[6 * k + 1] = b + 1; tl[6 * k + 2] = b + 2; tl[6 * k + 3] = b + 2; tl[6 * k + 4] = b + 1; tl[6 * k + 5] = b + 3;
                    }
                    var parts = UxTerrainStage.SplitGroup(tl, pos);
                    for (int g0 = 0; g0 < parts.Count; g0 += UxCommon.Limits.MaxGroupsPerModel)
                    {
                        string name = nm + "_" + mi;
                        var groups = new List<UxSurfaceGroup>(); var gmats = new List<string>(); var rp = new List<double>();
                        for (int g = g0; g < Math.Min(parts.Count, g0 + UxCommon.Limits.MaxGroupsPerModel); g++)
                        {
                            var gp = parts[g]; int nv = gp.used.Length; var vb = new byte[nv * UxRmesh.STRIDE];
                            for (int i = 0; i < nv; i++)
                            {
                                int v = gp.used[i], o = i * UxRmesh.STRIDE;
                                for (int c = 0; c < 3; c++) { ushort hb = UxNp.DoubleToHalf(pos[3 * v + c]); UxBin.PutU16(vb, o + 2 * c, hb); rp.Add(UxNp.HalfToFloat(hb)); }
                                UxBin.PutU16(vb, o + 6, 0x3C00);
                                UxBin.PutF32(vb, o + 8, 0f); UxBin.PutF32(vb, o + 12, 1f); UxBin.PutF32(vb, o + 16, 0f);
                                UxBin.PutU32(vb, o + 28, 0xFFFFFFFFu);
                                UxBin.PutF32(vb, o + 32, 1f); UxBin.PutF32(vb, o + 36, 0f); UxBin.PutF32(vb, o + 40, 0f);
                            }
                            groups.Add(new UxSurfaceGroup(gp.strip, vb)); gmats.Add(nm);
                            verts += nv; tris += gp.loc.Length / 3;
                        }
                        byte[] surf = UxRmesh.WriteSurface(groups);
                        var (radius, bcn, be) = UxRmesh.Bounds(rp.ToArray());
                        byte[] mdl = UxRmesh.WriteModel(new UxPcModel(name, gmats, (float)radius, new[] { (float)bcn[0], (float)bcn[1], (float)bcn[2] }, new[] { (float)be[0], (float)be[1], (float)be[2] }, null, 0));
                        res_.assets.Set(name, "surface", surf, "ux_hferaser", "the erased heightfield samples of block " + (br / blk) + "," + (bc / blk) + " (" + rl.Count + " rectangles)");
                        res_.assets.Set(name, "model", mdl, "ux_hferaser", "rmesh.write_model (RT_Bump only)");
                        long eid = ID_BASE + mi;
                        var el = bumpProto.DeepCopy();
                        foreach (var at in el.attrs) if (at.name == "entityId") { var bb = new byte[4]; UxBin.PutU32(bb, 0, (uint)eid); at.raw = bb; at.str = null; }
                        var P = UxEntities.PropsOf(el);
                        foreach (string k in new[] { "Name", "Id", "Matrix", "ModelAsset", "SurfaceAsset", "MaterialList", "SortBias" })
                            if (!P.Has(k)) throw new UxException("--hf-under-parts erase: the base bump entity has no " + k);
                        UxEntities.SetValue(P["Name"], name); UxEntities.SetValue(P["Id"], eid);
                        UxEntities.SetValue(P["Matrix"], new double[] { 1.0, 0, 0, 0, 0, 1.0, 0, 0, 0, 0, 1.0, 0, ox, y, oz, 1.0 });
                        UxEntities.SetValue(P["ModelAsset"], new JObj().Set("asset", name).Set("type", "model"));
                        UxEntities.SetValue(P["SurfaceAsset"], new JObj().Set("asset", name).Set("type", "surface"));
                        var ml = new List<object>(); foreach (string _ in gmats) ml.Add(new JObj().Set("asset", nm).Set("type", "material"));
                        UxEntities.SetValue(P["MaterialList"], ml);
                        UxEntities.SetValue(P["SortBias"], sortBias + 1.0);
                        res_.elems.Add(el);
                        rows.Add(new JObj().Set("name", name).Set("id", eid).Set("block", new List<object> { (long)(br / blk), (long)(bc / blk) }).Set("rectangles", (long)rl.Count)
                            .Set("groups", (long)groups.Count).Set("origin", new List<object> { UxNp.PyRound(ox, 3), UxNp.PyRound(y, 3), UxNp.PyRound(oz, 3) }).Set("surface_bytes", (long)surf.Length));
                        bytes += surf.Length; mi++;
                    }
                    rects += rl.Count;
                }
            res_.record = new JObj().Set("material", nm).Set("texture", nm).Set("program", shader).Set("pad_samples", (long)PAD).Set("grow_ft", GROW_FT).Set("edge_ft", EDGE_FT).Set("sort_bias", sortBias + 1.0)
                .Set("erased_samples", cells).Set("rectangles", rects).Set("vertices", verts).Set("triangles", tris).Set("surface_bytes", bytes).Set("models", rows);
            log?.Invoke("hf under parts erase: " + cells + " heightfield samples erased in " + rects + " rectangles (" + verts + " vertices, " + mi + " models, " +
                UxImaging.PyFixed(bytes / 1e6, 2) + " MB)");
            return res_;
        }
    }
}
