// MX vs ATV Untamed converter, the outdoor freestyle worlds' reset region (core/plan/UNTAMED_FMX_OUTDOOR.md section 8). Untamed's Freestyle
// rule RuleInFreestyleCrowd (default.xex's RTTI; the same rule as Reflex's: 0051bc70, the region test 006a6e90) puts a rider back when his
// vehicle's position lies inside one of the triangles of the world's on-field crowd map labelled "Freestyle": the OnFieldCrowdMapRSData
// entity "Freestyle" of the ChampionshipFreestyle sub-scene, its CrowdMapAsset <World>FREE.ofcrowd (BXML: CrowdMap / WorldImage (origin
// 0, 0, the world's size, rotation 0: the coordinates are world x / z) / Triangles / Triangle (coords: three float2, weights)). Those are
// the spectator areas right behind the banner fences (Clearwater's and Copper Valley's WhiteBannerFence, Sutherlin's and Copper Valley's
// BarricadeBannerMX, Del Sol's TO_Sign A-frames): "a few metres past the barriers you get reset". The regions are Untamed's own, 1:1
// (the triangles moved by the crop's src_shift); they are not closed rings (Untamed's world is open past them).
// The track ships them as its own tdf-typed asset "<slot>-fmxreset" (a size word, then "RXCR", version 1, count, count x 6 float32, LE; the core:
// core/game/map_scale.h rx_ms_track_region_*): the frame a vehicle's position enters a triangle he is put back where he last stood on
// the ground outside them (00550920). Everything wholly inside the region by REACH_FT all round is out of reach (the vehicle's centre
// enters first and is put back): drawn without collision (UxLevel '+inreset', the terrain parts).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFmxBounds
    {
        /// a placed box this far inside the region all round cannot be touched: the vehicle (about 3 ft from its centre to its ends, plus a
        /// frame's travel and room) is put back the frame its centre enters
        public const double REACH_FT = 8.0;
        /// the box test samples the grown box every this many ft (and its edges)
        const double SAMPLE_FT = 2.0;
        /// the core's asset magic "RXCR" and version
        const uint MAGIC = 0x52435852u, VERSION = 2;

        /// the closed perimeter's reset grid (UxFmxPerimeter): n x n cells from (x0, z0), cell ft, index j * n + i (i along x); a point off
        /// the grid counts as reset
        public sealed class Grid
        {
            public int n; public double x0, z0, cell; public bool[] reset;
            public bool Hit(double x, double z)
            {
                int i = (int)Math.Floor((x - x0) / cell), j = (int)Math.Floor((z - z0) / cell);
                if (i < 0 || j < 0 || i >= n || j >= n) return true;
                return reset[j * n + i];
            }
        }

        public sealed class Region
        {
            public Grid grid;
            /// the triangles, 6 numbers each (ax, az, bx, bz, cx, cz), in the build frame (float32-exact: the asset's values)
            public double[] tris; public int count;
            public double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            public JObj rec;
            /// reset at (x, z): inside one of Untamed's triangles or on a reset cell of the perimeter's grid
            public bool Hit(double px, double pz) => TriHit(px, pz) || grid != null && grid.Hit(px, pz);
            /// 006a6e90's test: (x, z) inside a triangle when the three edge functions have the same sign (> 0)
            public bool TriHit(double px, double pz)
            {
                if (count == 0 || px < x0 || px > x1 || pz < z0 || pz > z1) return false;
                for (int i = 0; i < count; i++)
                {
                    int t = 6 * i;
                    double ax = tris[t], az = tris[t + 1], bx = tris[t + 2], bz = tris[t + 3], cx = tris[t + 4], cz = tris[t + 5];
                    bool s0 = (bz - az) * (px - ax) - (pz - az) * (bx - ax) > 0, s1 = (cz - bz) * (px - bx) - (pz - bz) * (cx - bx) > 0,
                        s2 = (az - cz) * (px - cx) - (pz - cz) * (ax - cx) > 0;
                    if (s0 == s1 && s1 == s2) return true;
                }
                return false;
            }
            /// the xz box grown by REACH_FT lies wholly in the region (sampled every SAMPLE_FT and on its edges): nothing in it can be reached
            public bool BoxUnreachable(double bx0, double bx1, double bz0, double bz1)
            {
                double a0 = bx0 - REACH_FT, a1 = bx1 + REACH_FT, c0 = bz0 - REACH_FT, c1 = bz1 + REACH_FT;
                if (grid == null && (count == 0 || a0 < x0 || a1 > x1 || c0 < z0 || c1 > z1)) return false;
                int nx = Math.Max(1, (int)Math.Ceiling((a1 - a0) / SAMPLE_FT)), nz = Math.Max(1, (int)Math.Ceiling((c1 - c0) / SAMPLE_FT));
                for (int i = 0; i <= nx; i++)
                    for (int j = 0; j <= nz; j++)
                        if (!Hit(a0 + (a1 - a0) * i / nx, c0 + (c1 - c0) * j / nz)) return false;
                return true;
            }
            /// the distance from (x, z) to Untamed's triangles (0 inside)
            public double Distance(double px, double pz)
            {
                if (TriHit(px, pz)) return 0;
                double best = double.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    int t = 6 * i;
                    for (int e = 0; e < 3; e++)
                    {
                        double ax = tris[t + 2 * e], az = tris[t + 2 * e + 1], bx = tris[t + (2 * e + 2) % 6], bz = tris[t + (2 * e + 3) % 6];
                        double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                        double u = l2 > 0 ? Math.Max(0, Math.Min(1, ((px - ax) * dx + (pz - az) * dz) / l2)) : 0;
                        double qx = ax + u * dx - px, qz = az + u * dz - pz;
                        best = Math.Min(best, Math.Sqrt(qx * qx + qz * qz));
                    }
                }
                return best;
            }
            public double Area()
            {
                double s = 0;
                for (int i = 0; i < count; i++) { int t = 6 * i; s += Math.Abs((tris[t + 2] - tris[t]) * (tris[t + 5] - tris[t + 1]) - (tris[t + 4] - tris[t]) * (tris[t + 3] - tris[t + 1])) / 2; }
                return s;
            }
            internal void Box()
            {
                for (int i = 0; i < 6 * count; i += 2) { x0 = Math.Min(x0, tris[i]); x1 = Math.Max(x1, tris[i]); z0 = Math.Min(z0, tris[i + 1]); z1 = Math.Max(z1, tris[i + 1]); }
            }
        }

        /// the triangles of an Untamed on-field crowd map (BXML: every attribute named 'coords', three float2), in world x / z
        public static List<double[]> CrowdTriangles(byte[] bxml)
        {
            var b = new UxBxml(bxml); var o = new List<double[]>();
            foreach (var a in b.attrs)
            {
                if (b.strings[(int)a[0]] != "coords") continue;
                int p = (int)a[1]; UxBin.Require(p + 24 <= b.pool.Length, "ofcrowd: coords outside the pool");
                var t = new double[6]; for (int k = 0; k < 6; k++) t[k] = UxBin.F32LE(b.pool, p + 4 * k);
                o.Add(t);
            }
            return o;
        }

        /// the region in the build frame: Untamed's triangles moved by (dx, dz), each value rounded to float32 (what the asset carries)
        public static Region Of(string key, string mapAsset, List<double[]> untamed, double dx, double dz)
        {
            var r = new Region { count = untamed.Count, tris = new double[6 * untamed.Count] };
            for (int i = 0; i < untamed.Count; i++)
                for (int k = 0; k < 6; k++) r.tris[6 * i + k] = (float)(untamed[i][k] + (k % 2 == 0 ? dx : dz));
            r.Box();
            r.rec = new JObj().Set("source", "Untamed: RuleInFreestyleCrowd's region, the triangles of the on-field crowd map labelled 'Freestyle' (" + mapAsset +
                    "), moved by the crop's src_shift; 1:1 (UNTAMED_FMX_OUTDOOR.md section 8)")
                .Set("key", key).Set("crowd_map", mapAsset).Set("triangles", (long)r.count).Set("area_ft2", UxNp.PyRound(r.Area(), 0))
                .Set("box", new List<object> { UxNp.PyRound(r.x0, 1), UxNp.PyRound(r.x1, 1), UxNp.PyRound(r.z0, 1), UxNp.PyRound(r.z1, 1) })
                .Set("reach_ft", REACH_FT);
            return r;
        }

        /// the record's triangles (level.json fmx_reset.tris: 6 numbers per triangle) back
        public static Region FromRecord(JObj rec)
        {
            if (rec == null || !(rec.Get("tris") is List<object> l)) return null;
            var r = new Region { count = l.Count / 6, tris = new double[l.Count], rec = rec };
            for (int i = 0; i < l.Count; i++) r.tris[i] = Convert.ToDouble(l[i]);
            r.Box();
            if (rec.Get("perimeter") is JObj pm && pm.Get("grid") is string gs)
            {
                int n = (int)UxJson.Int(pm.Get("grid_n")); double cell = UxJson.Num(pm.Get("cell_ft"));
                r.grid = new Grid { n = n, cell = cell, x0 = -n * cell / 2, z0 = -n * cell / 2, reset = UxFmxPerimeter.Unpack(gs, n * n) };
            }
            return r;
        }
        public static void Store(Region r)
        {
            var l = new List<object>(r.tris.Length); foreach (double v in r.tris) l.Add(v);
            r.rec.Set("tris", l);
        }

        /// the core's asset (map_scale.h rx_ms_track_region_set): the tdf asset form, a little-endian size word and the body (TDFAssetIO
        /// 0053a0c0 reads the word and holds that many bytes), the body "RXCR", version 2, count, the triangles, then the perimeter's grid:
        /// x0, z0, cell (float32), n (u32), n * n bits (bit k of byte k / 8 = cell k, index j * n + i)
        public static byte[] Asset(Region r)
        {
            int n = r.grid.n, gb = (n * n + 7) / 8, body = 12 + 24 * r.count + 16 + gb;
            var w = new UxWriter(4 + body);
            w.U32((uint)body).U32(MAGIC).U32(VERSION).U32((uint)r.count);
            foreach (double v in r.tris) w.F32((float)v);
            w.F32((float)r.grid.x0).F32((float)r.grid.z0).F32((float)r.grid.cell).U32((uint)n);
            var bits = new byte[gb]; for (int k = 0; k < n * n; k++) if (r.grid.reset[k]) bits[k >> 3] |= (byte)(1 << (k & 7));
            w.Bytes(bits);
            return w.ToArray();
        }
        /// the asset back (null: not one)
        public static Region FromAsset(byte[] d)
        {
            if (d == null || d.Length < 16 || UxBin.U32LE(d, 0) != d.Length - 4 || UxBin.U32LE(d, 4) != MAGIC || UxBin.U32LE(d, 8) != VERSION) return null;
            int n = (int)UxBin.U32LE(d, 12);
            if (n <= 0 || 16L + 24L * n + 16 > d.Length) return null;
            var r = new Region { count = n, tris = new double[6 * n] };
            for (int i = 0; i < 6 * n; i++) r.tris[i] = UxBin.F32LE(d, 16 + 4 * i);
            r.Box();
            int g = 16 + 24 * n, gn = (int)UxBin.U32LE(d, g + 12);
            if (gn <= 0 || g + 16L + (gn * (long)gn + 7) / 8 != d.Length) return null;
            r.grid = new Grid { x0 = UxBin.F32LE(d, g), z0 = UxBin.F32LE(d, g + 4), cell = UxBin.F32LE(d, g + 8), n = gn, reset = new bool[gn * gn] };
            for (int k = 0; k < gn * gn; k++) r.grid.reset[k] = (d[g + 16 + (k >> 3)] >> (k & 7) & 1) != 0;
            return r;
        }

        /// the banner fence line of a world (UNTAMED_FMX_OUTDOOR.md section 8: the barriers the region lies behind): the names a check uses
        public static bool IsFence(string name) =>
            name != null && (name.StartsWith("WhiteBannerFence", StringComparison.Ordinal) || name.StartsWith("BarricadeBannerMX", StringComparison.Ordinal)
                             || name.StartsWith("TO_Sign", StringComparison.Ordinal));
    }
}
