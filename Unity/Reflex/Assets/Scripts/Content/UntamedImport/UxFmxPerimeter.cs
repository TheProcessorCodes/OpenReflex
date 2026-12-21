// MX vs ATV Untamed converter, the outdoor freestyle worlds' closed reset perimeter (core/plan/UNTAMED_FMX_OUTDOOR.md section 8). Untamed's
// own freestyle reset region (UxFmxBounds: the crowd areas behind the banner fences, 1:1) is not a closed ring: the owner rode round the end
// of Del Sol's arc and out of the map. This closes it: a reset grid (GRID_N x GRID_N cells over the heightfield square) that is set on
// every cell outside the perimeter, out to the square's edge (and the core counts any point off the grid as outside), so no fast or
// airborne bike crosses it between frames (the core samples the vehicle's position every frame). The perimeter:
//   1. the ridable area grows from the freestyle content (the -fmx.tdf07 node points, the freestyle starts, the freestyle ramps and
//      venue entities) by OPEN_FT along the ground (8-connected Dijkstra), Untamed's crowd triangles and the banner fence lines being
//      obstacles: past the open ground the line runs OPEN_FT past the outermost content ('open');
//   2. a fence line the growth reaches gets the world's fence offset beyond it (the median fence-to-crowd distance of Untamed's own
//      regions, FENCE_MIN_FT .. FENCE_MAX_FT): the line follows the fence a few metres outside it ('fence');
//   3. steep rock or cliff (trncol triangles with a normal steeper than STEEP_NY, or a height step steeper than STEEP_GRADE between cells)
//      touching the area is taken in up to CLIFF_FT along it, and CLIFF_TOP_FT past its top: the line sits on top of / behind the cliff,
//      never at its foot ('cliff');
//   3b. where Untamed's crowd lies behind the area (a fence with the crowd past it), the ground between them is the area's: a cell whose
//      distances to the area and to the crowd add up to at most STRIP_FT is taken in, so Untamed's own triangles are the perimeter there
//      ('untamed'), never a line in front of them;
//   4. everything stays EDGE_FT inside the square (the original's edge zone is 30 ft: the perimeter always comes first); pockets the ring
//      encloses are filled (no reset inside the ring but Untamed's crowd triangles).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFmxPerimeter
    {
        public const int GRID_N = 512;                  // 4 ft cells on the 2,048 ft square
        public const double OPEN_FT = 150.0, EDGE_FT = 60.0, FENCE_MIN_FT = 8.0, FENCE_MAX_FT = 25.0, FENCE_LINK_FT = 24.0;
        public const double CLIFF_FT = 300.0, CLIFF_TOP_FT = 24.0, STEEP_NY = 0.6, STEEP_GRADE = 1.4, STRIP_FT = 240.0;
        /// fence families: entity names (digits stripped) the perimeter treats as fence lines
        static readonly string[] FENCES = { "WhiteBannerFence", "BarricadeBannerMX", "TO_Sign", "BlackBannerFence", "FenceBarrier", "OrangeMeshFence", "Concrete_Barrier", "PlasticBarrier" };
        public static string FenceFamily(string name)
        {
            if (name == null) return null;
            foreach (string f in FENCES) if (name.StartsWith(f, StringComparison.Ordinal)) return f;
            return null;
        }

        /// the build: r gets its grid; returns the record (types per boundary edge, the gates' facts)
        public static JObj Build(UxFmxBounds.Region r, UxTrnCol C, double half, List<double[]> content, List<double[]> gateContent,
            List<(string fam, double x, double z)> fences, double fenceOff, double[] start)
        {
            int N = GRID_N; double c = 2 * half / N, x0 = -half;
            int K = N * N;
            Func<double, int> Ix = v => (int)Math.Floor((v - x0) / c);
            Func<int, double> Cx = i => x0 + (i + 0.5) * c;
            var crowd = new bool[K];
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) crowd[j * N + i] = r.TriHit(Cx(i), Cx(j));
            // ---- heights and steep rock from the terrain collision (the crop frame)
            var H = new double[K]; for (int k = 0; k < K; k++) H[k] = double.NaN;
            var steep = new bool[K];
            double[] V = C.verts; int[] T = C.tris; int nt = T.Length / 3;
            for (int t = 0; t < nt; t++)
            {
                int a = 3 * T[3 * t], b = 3 * T[3 * t + 1], d = 3 * T[3 * t + 2];
                double ax = V[a], ay = V[a + 1], az = V[a + 2], bx = V[b], by = V[b + 1], bz = V[b + 2], cx = V[d], cy = V[d + 1], cz = V[d + 2];
                double lo = Math.Min(ax, Math.Min(bx, cx)), hi = Math.Max(ax, Math.Max(bx, cx)), lz = Math.Min(az, Math.Min(bz, cz)), hz = Math.Max(az, Math.Max(bz, cz));
                if (hi < -half || lo > half || hz < -half || lz > half) continue;
                double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-9) continue;
                bool st = Math.Abs(ny / nl) < STEEP_NY;
                int i0 = Math.Max(0, Ix(lo)), i1 = Math.Min(N - 1, Ix(hi)), j0 = Math.Max(0, Ix(lz)), j1 = Math.Min(N - 1, Ix(hz));
                double den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int k = j * N + i;
                        if (st) steep[k] = true;                                  // a steep face marks every cell its xz box touches
                        if (Math.Abs(den) < 1e-9) continue;
                        double px = Cx(i), pz = Cx(j);
                        double w0 = ((bz - cz) * (px - cx) + (cx - bx) * (pz - cz)) / den, w1 = ((cz - az) * (px - cx) + (ax - cx) * (pz - cz)) / den, w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        double h = w0 * ay + w1 * by + w2 * cy;
                        if (double.IsNaN(H[k]) || h > H[k]) H[k] = h;
                    }
            }
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int k = j * N + i; if (double.IsNaN(H[k])) continue;
                    if (i + 1 < N && !double.IsNaN(H[k + 1]) && Math.Abs(H[k + 1] - H[k]) / c > STEEP_GRADE) { steep[k] = true; steep[k + 1] = true; }
                    if (j + 1 < N && !double.IsNaN(H[k + N]) && Math.Abs(H[k + N] - H[k]) / c > STEEP_GRADE) { steep[k] = true; steep[k + N] = true; }
                }
            // ---- fence lines: each post joined to its two nearest posts of the same family within FENCE_LINK_FT
            var wall = new bool[K];
            void Mark(double px, double pz) { int i = Ix(px), j = Ix(pz); if (i >= 0 && i < N && j >= 0 && j < N) wall[j * N + i] = true; }
            for (int a = 0; a < fences.Count; a++)
            {
                var f = fences[a];
                var near = new List<(double d, int b)>();
                for (int b = 0; b < fences.Count; b++)
                    if (b != a && fences[b].fam == f.fam) { double d = Math.Sqrt((fences[b].x - f.x) * (fences[b].x - f.x) + (fences[b].z - f.z) * (fences[b].z - f.z)); if (d <= FENCE_LINK_FT) near.Add((d, b)); }
                near.Sort((p, q) => p.d.CompareTo(q.d));
                Mark(f.x, f.z);
                for (int m = 0; m < Math.Min(2, near.Count); m++)
                {
                    var g = fences[near[m].b]; int steps = Math.Max(1, (int)Math.Ceiling(near[m].d / (c / 4)));
                    for (int s = 0; s <= steps; s++) Mark(f.x + (g.x - f.x) * s / steps, f.z + (g.z - f.z) * s / steps);
                }
            }
            bool Allowed(int k) { int i = k % N, j = k / N; double px = Cx(i), pz = Cx(j); return Math.Abs(px) <= half - EDGE_FT && Math.Abs(pz) <= half - EDGE_FT; }
            // ---- 1. the open ground: Dijkstra from the content, crowd and fences block
            var geo = Dijkstra(N, c, SeedCells(content, Ix, N, k => !crowd[k] && !wall[k]), k => !crowd[k] && !wall[k] && Allowed(k), OPEN_FT);
            var inside = new bool[K]; for (int k = 0; k < K; k++) inside[k] = geo[k] <= OPEN_FT;
            // ---- 2. the fences the area reaches: their offset beyond them
            var fenceSeeds = new List<int>();
            for (int k = 0; k < K; k++) if (wall[k] && Touches(inside, k, N)) fenceSeeds.Add(k);
            var fz = Dijkstra(N, c, fenceSeeds, k => !crowd[k] && Allowed(k), fenceOff);
            var fenceZone = new bool[K];
            for (int k = 0; k < K; k++) if (fz[k] <= fenceOff) { fenceZone[k] = true; inside[k] = true; }
            // ---- 3. cliffs: steep rock touching the area, then CLIFF_TOP_FT past it
            var cliffSeeds = new List<int>();
            for (int k = 0; k < K; k++) if (!inside[k] && steep[k] && !crowd[k] && Allowed(k) && Touches(inside, k, N)) cliffSeeds.Add(k);
            var cg = Dijkstra(N, c, cliffSeeds, k => steep[k] && !crowd[k] && Allowed(k) && !inside[k], CLIFF_FT);
            var cliffSet = new List<int>(); for (int k = 0; k < K; k++) if (cg[k] <= CLIFF_FT) cliffSet.Add(k);
            var ct = Dijkstra(N, c, cliffSet, k => !crowd[k] && Allowed(k), CLIFF_TOP_FT);
            var cliffZone = new bool[K];
            for (int k = 0; k < K; k++) if (ct[k] <= CLIFF_TOP_FT && !inside[k]) { cliffZone[k] = true; inside[k] = true; }
            // ---- 3b. the strips between the area and Untamed's crowd: theirs
            var inSeeds = new List<int>(); var crSeeds = new List<int>();
            for (int k = 0; k < K; k++) { if (inside[k]) inSeeds.Add(k); if (crowd[k]) crSeeds.Add(k); }
            var dI = Dijkstra(N, c, inSeeds, k => !crowd[k] && Allowed(k), STRIP_FT, out int[] sI);
            var dC = Dijkstra(N, c, crSeeds, k => !crowd[k] && !inside[k] && Allowed(k), STRIP_FT, out int[] sC);
            long nStrip = 0;
            for (int k = 0; k < K; k++)
            {
                if (inside[k] || crowd[k] || !(dI[k] + dC[k] <= STRIP_FT)) continue;
                // between them: the nearest area cell and the nearest crowd cell lie on opposite sides (more than 120 degrees apart), not
                // round the crowd's end (the ground behind Untamed's crowd stays outside)
                int i = k % N, j = k / N, a = sI[k], b = sC[k];
                double ax = a % N - i, az = a / N - j, bx = b % N - i, bz = b / N - j, la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
                if (la > 0 && lb > 0 && (ax * bx + az * bz) / (la * lb) > -0.5) continue;
                inside[k] = true; nStrip++;
            }
            // ---- 4. the ring: the cells the square's border reaches without crossing the area are outside; the rest is inside
            var outside = new bool[K]; var q = new Queue<int>();
            for (int i = 0; i < N; i++) foreach (int k in new[] { i, (N - 1) * N + i, i * N, i * N + N - 1 }) if (!inside[k] && !outside[k]) { outside[k] = true; q.Enqueue(k); }
            while (q.Count > 0)
            {
                int k = q.Dequeue(), i = k % N, j = k / N;
                foreach (int m in new[] { i > 0 ? k - 1 : -1, i < N - 1 ? k + 1 : -1, j > 0 ? k - N : -1, j < N - 1 ? k + N : -1 })
                    if (m >= 0 && !inside[m] && !outside[m]) { outside[m] = true; q.Enqueue(m); }
            }
            r.grid = new UxFmxBounds.Grid { n = N, x0 = x0, z0 = x0, cell = c, reset = outside };
            // ---- facts: the boundary by type, the clearance of the freestyle content, the start, the closure
            double lU = 0, lF = 0, lC = 0, lO = 0;
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int k = j * N + i; if (outside[k] || crowd[k]) continue;
                    foreach (int m in new[] { i > 0 ? k - 1 : -1, i < N - 1 ? k + 1 : -1, j > 0 ? k - N : -1, j < N - 1 ? k + N : -1 })
                    {
                        if (m < 0 || !(outside[m] || crowd[m])) continue;
                        if (crowd[m]) lU += c; else if (fenceZone[k] || wall[k]) lF += c; else if (cliffZone[k]) lC += c; else lO += c;
                    }
                }
            const double MANHATTAN = 4.0 / Math.PI;      // a staircase boundary's edge length over its true length (any direction, mean)
            lU /= MANHATTAN; lF /= MANHATTAN; lC /= MANHATTAN; lO /= MANHATTAN;
            double total = lU + lF + lC + lO;
            // clearance: the distance from each gate content point to the nearest reset cell (grid or crowd), a Dijkstra over all cells
            var rs = new List<int>(); for (int k = 0; k < K; k++) if (outside[k] || crowd[k]) rs.Add(k);
            var dist = Dijkstra(N, c, rs, k => true, 1e9);
            double minClear = double.MaxValue; double[] minAt = null; long inReset = 0;
            foreach (var p in gateContent)
            {
                int i = Ix(p[0]), j = Ix(p[1]);
                if (i < 0 || j < 0 || i >= N || j >= N) { inReset++; continue; }
                if (r.Hit(p[0], p[1])) inReset++;
                double d = dist[j * N + i];
                if (d < minClear) { minClear = d; minAt = p; }
            }
            bool closed = start != null && !r.Hit(start[0], start[1]);
            if (closed)
            {   // a flood from the start over the cells that are not reset never reaches the square's border row / column
                var seen = new bool[K]; int s0 = Ix(start[1]) * N + Ix(start[0]); seen[s0] = true; q.Enqueue(s0);
                while (q.Count > 0)
                {
                    int k = q.Dequeue(), i = k % N, j = k / N;
                    if (i == 0 || j == 0 || i == N - 1 || j == N - 1) { closed = false; break; }
                    foreach (int m in new[] { k - 1, k + 1, k - N, k + N })
                        if (!seen[m] && !outside[m] && !crowd[m]) { seen[m] = true; q.Enqueue(m); }
                }
                q.Clear();
            }
            long nOut = 0, nSteep = 0, nWall = 0; for (int k = 0; k < K; k++) { if (outside[k]) nOut++; if (steep[k]) nSteep++; if (wall[k]) nWall++; }
            double area = (K - nOut) * c * c;
            return new JObj().Set("source", "added (UNTAMED_FMX_OUTDOOR.md section 8): the ring closing Untamed's crowd regions; every grid cell outside it is reset, out to the square's edge")
                .Set("grid_n", (long)N).Set("cell_ft", c).Set("open_ft", OPEN_FT).Set("edge_ft", EDGE_FT).Set("fence_offset_ft", UxNp.PyRound(fenceOff, 1))
                .Set("cliff_ft", CLIFF_FT).Set("cliff_top_ft", CLIFF_TOP_FT).Set("steep_ny", STEEP_NY).Set("steep_grade", STEEP_GRADE)
                .Set("inside_area_ft2", UxNp.PyRound(area, 0)).Set("reset_cells", nOut).Set("strip_cells", nStrip).Set("strip_ft", STRIP_FT).Set("steep_cells", nSteep).Set("fence_cells", nWall).Set("fence_posts", (long)fences.Count)
                .Set("perimeter_ft", UxNp.PyRound(total, 0))
                .Set("split", new JObj()
                    .Set("untamed_ft", UxNp.PyRound(lU, 0)).Set("fence_ft", UxNp.PyRound(lF, 0)).Set("cliff_ft", UxNp.PyRound(lC, 0)).Set("open_ft", UxNp.PyRound(lO, 0))
                    .Set("untamed_pct", UxNp.PyRound(100 * lU / Math.Max(1, total), 1)).Set("fence_pct", UxNp.PyRound(100 * lF / Math.Max(1, total), 1))
                    .Set("cliff_pct", UxNp.PyRound(100 * lC / Math.Max(1, total), 1)).Set("open_pct", UxNp.PyRound(100 * lO / Math.Max(1, total), 1)))
                .Set("gate", new JObj().Set("closed", closed).Set("content_points", (long)gateContent.Count).Set("content_in_reset", inReset)
                    .Set("min_clearance_ft", minAt != null ? UxNp.PyRound(minClear, 1) : (object)null)
                    .Set("min_clearance_at", minAt != null ? new List<object> { UxNp.PyRound(minAt[0], 1), UxNp.PyRound(minAt[1], 1) } : null))
                .Set("zones", new JObj().Set("fence", Pack(fenceZone)).Set("cliff", Pack(cliffZone)))
                .Set("grid", Pack(outside));
        }

        static List<int> SeedCells(List<double[]> pts, Func<double, int> ix, int N, Func<int, bool> ok)
        {
            var o = new List<int>();
            foreach (var p in pts)
            {
                int i = ix(p[0]), j = ix(p[1]);
                if (i < 0 || j < 0 || i >= N || j >= N) continue;
                int k = j * N + i; if (ok(k)) o.Add(k);
            }
            return o;
        }
        static bool Touches(bool[] set, int k, int N)
        {
            int i = k % N, j = k / N;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int a = i + di, b = j + dj;
                    if ((di != 0 || dj != 0) && a >= 0 && b >= 0 && a < N && b < N && set[b * N + a]) return true;
                }
            return false;
        }
        /// 8-connected Dijkstra (steps c, c sqrt 2) from the seeds through the cells `pass` allows (the seeds always), up to `limit`
        static double[] Dijkstra(int N, double c, List<int> seeds, Func<int, bool> pass, double limit) => Dijkstra(N, c, seeds, pass, limit, out _);
        /// the same, with each reached cell's seed (src)
        static double[] Dijkstra(int N, double c, List<int> seeds, Func<int, bool> pass, double limit, out int[] src)
        {
            int K = N * N; var d = new double[K]; for (int k = 0; k < K; k++) d[k] = double.PositiveInfinity;
            var sr = new int[K]; for (int k = 0; k < K; k++) sr[k] = -1;
            foreach (int s0 in seeds) sr[s0] = s0;
            src = sr;
            var pq = new SortedSet<(double, int)>();
            foreach (int s in seeds) if (d[s] > 0) { d[s] = 0; pq.Add((0, s)); }
            double diag = c * Math.Sqrt(2);
            while (pq.Count > 0)
            {
                var (dv, k) = pq.Min; pq.Remove(pq.Min);
                if (dv > d[k] || dv > limit) continue;
                int i = k % N, j = k / N;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        if (di == 0 && dj == 0) continue;
                        int a = i + di, b = j + dj; if (a < 0 || b < 0 || a >= N || b >= N) continue;
                        int m = b * N + a; if (!pass(m)) continue;
                        double nd = dv + (di != 0 && dj != 0 ? diag : c);
                        if (nd < d[m] && nd <= limit) { if (!double.IsPositiveInfinity(d[m])) pq.Remove((d[m], m)); d[m] = nd; sr[m] = sr[k]; pq.Add((nd, m)); }
                    }
            }
            return d;
        }
        public static string Pack(bool[] b)
        {
            var o = new byte[(b.Length + 7) / 8];
            for (int k = 0; k < b.Length; k++) if (b[k]) o[k >> 3] |= (byte)(1 << (k & 7));
            return Convert.ToBase64String(o);
        }
        public static bool[] Unpack(string s, int n)
        {
            var o = Convert.FromBase64String(s); var b = new bool[n];
            for (int k = 0; k < n; k++) b[k] = (o[k >> 3] >> (k & 7) & 1) != 0;
            return b;
        }
    }
}
