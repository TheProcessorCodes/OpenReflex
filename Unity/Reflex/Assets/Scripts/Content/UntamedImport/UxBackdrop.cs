// MX vs ATV Untamed converter, assembly parts: the port of the Python reference converter's ux_backdrop.py (DESIGN 24, the nationals): the
// Untamed world terrain OUTSIDE a national's heightfield square, drawn as render-only scenery so the world does not end in a void at the
// HF edge (ux_build_track --backdrop terrain3, every national final).
//   triangles: every render triangle of the Untamed .terrain (all materials) with a vertex outside the square, moved by the level's
//   src_shift and lifted; the part inside +-(half - CLIP_FT) is cut away (Sutherland-Hodgman against x = +h, x = -h, z = +h, z = -h in
//   float64, the pieces outside fan-triangulated, normal / tangent interpolated, stored once as float32); BACKDROP_DROP_FT lower than the
//   source; cut into CELL_FT (512 ft) cells by the float32 centroid (one model each, origin = the cell centre; FLOAT16 error <= 1/8 ft);
//   one material UXB_<short>_Ground on Template_Diffuse with one DXT1 texture UXB_<short>_Ground = the Untamed whole-terrain colour map
//   (the terrain stage's role 'base', through its chosen planar map) scaled per channel so its mean in a RING_FT ring just outside the HF
//   edge equals the mean of the build's TopDown in the ring just inside it, times (M14 follow-up) the heightfield's light over the scenery's light of
//   up-facing ground (SceneryLightRatio: the backdrop is drawn as scenery, the heightfield by HFTerrain), and near the HF edge matched to
//   the TopDown inside it (M14 follow-up: EdgeMatch); UV0 = UV1 = that planar map;
//   ModelRSData entities (the reflex-lib prototype), render only, draw distance 0, ids BACKDROP_ID_BASE + n.
//   UxBackdrop.Build(ctx, stock, lift, topdown, rule)   build(level, lift, topdown, rule): (record, assets, entities)
// Only rule 'clip' (terrain3) is ported: 'centroid' (terrain) and 'any' (terrain2) are superseded (UNTAMED_NATIONALS.md section 3).
// Numbers: the clipped positions are float32, so are the centroids (.mean(1) of float32: ((a + b) + c) / 3 in float32) and the cell keys
// (floor((c + half) / 512) in float32: the Python scalars are weak); the TopDown ring mean and the colour-map ring mean add row by row
// (.mean(0)); the ring angles are np.linspace(0, 2 pi, 4096, endpoint=False) = i * (2 pi / 4096).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_backdrop.py.
    public static class UxBackdrop
    {
        public const string SCHEMA = "ux_backdrop/1";
        public static readonly string[] CHOICES = { "terrain", "terrain2", "terrain3", "off" };
        public const double CELL_FT = 512.0, BACKDROP_DROP_FT = 0.5, RING_FT = 48.0, CLIP_FT = 0.5;
        public const long BACKDROP_ID_BASE = 46_000_000;
        public const int TEX_SIZE = 1024;

        public sealed class Result
        {
            public JObj record; public UxAssetMap assets = new UxAssetMap(); public List<UxElem> elems = new List<UxElem>();
            /// Tests: the clipped materials (k, pos float32 values, normal, tangent, tris) in material order.
            public List<(int k, Mat m)> clipped;
        }
        /// A clipped copy of one terrain material (_Mat): pos / normal / tangent (n, 3) float32 values, tris (m, 3).
        public sealed class Mat { public double[] pos, normal, tangent; public int[] tris; }

        /// _source(lv): the Untamed render terrain, shifted (UxNational.ShiftCropTerrain; the trncol is not read), and level.json.
        static (UxTerrainMesh T, JObj d) Source(UxContext ctx)
        {
            var d = ctx.work.ReadJsonObj("level.json");
            var t = UxJson.Obj(d.Get("terrain")); var cl = UxJson.Obj(d.Get("closure"));
            var rec = UxJson.Obj(UxJson.Obj(cl.Get("terrain")).Get(UxJson.Str(t.Get("terrain"))) ?? throw new UxException("level.json: no closure record of the terrain"));
            var T = UxTerrain.ReadTerrain(ctx.disc.ReadExtractFile(UxJson.Str(rec.Get("file")), ctx.cancel));
            UxNational.ShiftCropTerrain(T, null, ctx.disc.lv);
            return (T, d);
        }

        /// The closure record of an Untamed asset: by name, then ignoring case (the first in the closure's order), as ux_terrain.Source.rec.
        static JObj ClosureRec(JObj d, string name, string typ)
        {
            var c = UxJson.Obj(d.Get("closure")).Get(typ) as JObj;
            if (c == null) return null;
            if (c.Get(name) is JObj r) return r;
            foreach (var kv in c.items) if (string.Equals(kv.Key.ToLowerInvariant(), name.ToLowerInvariant(), StringComparison.Ordinal)) return UxJson.Obj(kv.Value);
            return null;
        }

        /// colour_map(lv, d, topdown): (the 'base' role texture, its planar map coef, the gain per channel, the record). light (M14 follow-up, null = 1):
        /// per channel, the heightfield's light / the backdrop's light on up-facing ground (SceneryLightRatio); the gain is multiplied by it, so
        /// the backdrop, lit as scenery, shows the colour the heightfield shows at the ring (record light_ratio, scenery_ring_mean).
        static (UxTerrainStage.FImg img, double[] coef, double[] gain, JObj rec) ColourMap(UxContext ctx, JObj d, byte[] topdown, int n, double[] light = null)
        {
            var lv = ctx.disc.lv;
            var tj = ctx.work.ReadJsonObj("terrain/terrain.json");
            var g = tj.Get("ground") as JObj ?? new JObj();
            var tm = g.Get("texture_maps") as JObj ?? new JObj();
            var bases = new List<string>();
            foreach (var kv in tm.items) if (UxJson.Obj(kv.Value).Get("role") as string == "base") bases.Add(kv.Key);
            if (bases.Count == 0) throw new UxException("no whole-terrain base colour texture (ux_terrain role base)");
            bases.Sort(string.CompareOrdinal);
            string name = bases[0];
            string mapId = (string)UxJson.Obj(tm.Get(name)).Get("map");
            double[] coef = null;
            if (g.Get("uv_maps") is List<object> ul)
                foreach (object mo in ul)
                {
                    var m = (JObj)mo;
                    if ((string)m.Get("id") != mapId) continue;
                    var rows = (List<object>)m.Get("coef"); coef = new double[6];
                    for (int i = 0; i < 3; i++) for (int j = 0; j < 2; j++) coef[2 * i + j] = UxJson.Num(((List<object>)rows[i])[j]);
                }
            if (coef == null) throw new UxException("terrain.json: no uv map " + mapId);
            var trec = ClosureRec(d, name, "texture") ?? throw new UxException("level.json: no closure record of texture " + name);
            UxImage im = new UxTexture(ctx.disc.ReadExtractFile(UxJson.Str(trec.Get("file")), ctx.cancel)).Rgba();
            var img = new UxTerrainStage.FImg { h = im.h, w = im.w, c = im.c, b = im.data };
            // gain: the TopDown mean just inside the edge / the colour map mean just outside it
            double S = (UxCommon.HfSize(lv) - 1.0) * UxCommon.HfRes(lv), half = UxCommon.HfExtent(lv) / 2.0;
            int ringPx = Math.Max(1, (int)UxNp.Round(RING_FT / (S / n)));
            double t0 = 0, t1 = 0, t2 = 0; long tn = 0;
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    if (!(r < ringPx || r >= n - ringPx || c < ringPx || c >= n - ringPx)) continue;
                    int q = 3 * (r * n + c); t0 += topdown[q]; t1 += topdown[q + 1]; t2 += topdown[q + 2]; tn++;
                }
            double[] td = { t0 / tn / 255.0, t1 / tn / 255.0, t2 / tn / 255.0 };
            const int NA = 4096;
            double rr = half + RING_FT / 2, step = 2 * Math.PI / NA;
            double c0 = 0, c1 = 0, c2 = 0;
            for (int i = 0; i < NA; i++)
            {
                double ang = i * step + 0.0;
                double xs = UxNp.Clip(Math.Cos(ang) * rr * 1.5, -rr, rr), zs = UxNp.Clip(Math.Sin(ang) * rr * 1.5, -rr, rr);
                UxTerrainStage.ApplyMap(coef, xs, zs, out double u, out double v);
                c0 += UxTerrainStage.Sample(img, 0, u, v); c1 += UxTerrainStage.Sample(img, 1, u, v); c2 += UxTerrainStage.Sample(img, 2, u, v);
            }
            double[] cm = { c0 / NA, c1 / NA, c2 / NA };
            var gain = new double[3]; for (int k = 0; k < 3; k++) gain[k] = td[k] / Math.Max(cm[k], 1e-3);
            List<object> R4(double[] a) => new List<object> { UxNp.PyRound(a[0], 4), UxNp.PyRound(a[1], 4), UxNp.PyRound(a[2], 4) };
            var rec = new JObj().Set("texture", name).Set("map", mapId).Set("topdown_ring_mean", R4(td)).Set("colour_map_ring_mean", R4(cm));
            if (light != null)
            {
                var sm = new double[3];
                for (int k = 0; k < 3; k++) { gain[k] *= light[k]; sm[k] = td[k] * light[k]; }
                rec.Set("light_ratio", R4(light)).Set("scenery_ring_mean", R4(sm));
            }
            rec.Set("gain", R4(gain)).Set("ring_ft", RING_FT);
            return (img, coef, gain, rec);
        }

        /// A free ride world's light map (UxPartLook.LightFrame): n x n RGB over the whole Untamed world (side 2 x FR_WORLD_HALF_FT, centred on
        /// the Untamed origin = src_shift in the level frame). Inside the heightfield square: the build's TopDown (bilinear). Outside: the
        /// Untamed colour map x the ring gain (ColourMap, as a national's backdrop), reached over FEATHER_FT from the TopDown's edge colour.
        public const double FEATHER_FT = 48.0;
        public static (byte[] rgb, UxPartLook.LightFrame frame, JObj rec) WorldLight(UxContext ctx, byte[] topdown, int n)
        {
            var lv = ctx.disc.lv;
            UxBin.Require(topdown != null && topdown.Length == 3 * n * n, "world light: the TopDown (" + n + " x " + n + " RGB) is needed");
            var d = ctx.work.ReadJsonObj("level.json");
            var (img, coef, gain, crec) = ColourMap(ctx, d, topdown, n);
            double S = (UxCommon.HfSize(lv) - 1.0) * UxCommon.HfRes(lv), half = S / 2, side = 2 * UxCommon.FrWorldHalf(lv);   // (UxCommon.FrWideWorlds: 6,912 ft)
            var (cx, cz) = UxCommon.SrcShift(lv);
            var o = new byte[3 * n * n];
            double Td(int k, double x, double z)
            {   // the TopDown at (x, z) (clamped to the square), bilinear: pixel j centre x = -S/2 + (j + 0.5) S / n
                double u = UxNp.Clip((x + half) / S * n - 0.5, 0, n - 1), v = UxNp.Clip((half - z) / S * n - 0.5, 0, n - 1);
                int j0 = (int)Math.Floor(u), i0 = (int)Math.Floor(v), j1 = Math.Min(j0 + 1, n - 1), i1 = Math.Min(i0 + 1, n - 1);
                double fu = u - j0, fv = v - i0;
                double a = topdown[3 * (i0 * n + j0) + k] * (1 - fu) + topdown[3 * (i0 * n + j1) + k] * fu, b = topdown[3 * (i1 * n + j0) + k] * (1 - fu) + topdown[3 * (i1 * n + j1) + k] * fu;
                return a * (1 - fv) + b * fv;
            }
            System.Threading.Tasks.Parallel.For(0, n, new System.Threading.Tasks.ParallelOptions { CancellationToken = ctx.cancel }, i =>
            {
                double z = cz + side / 2 - (i + 0.5) * side / n;
                for (int j = 0; j < n; j++)
                {
                    double x = cx - side / 2 + (j + 0.5) * side / n;
                    double dist = Math.Max(Math.Max(Math.Abs(x) - half, Math.Abs(z) - half), 0.0);
                    double t = Math.Min(1.0, dist / FEATHER_FT);
                    double u = 0, v = 0; if (t > 0) UxTerrainStage.ApplyMap(coef, x, z, out u, out v);
                    for (int k = 0; k < 3; k++)
                    {
                        double c = t < 1 ? Td(k, x, z) : 0.0;
                        if (t > 0) c = c * (1 - t) + UxNp.Clip(UxTerrainStage.Sample(img, k, u, v) * gain[k], 0, 1) * 255.0 * t;
                        o[3 * (i * n + j) + k] = (byte)UxNp.Clip(c + 0.5, 0, 255);
                    }
                }
            });
            var rec = new JObj().Set("side_ft", side).Set("centre", new List<object> { cx, cz }).Set("px", (long)n).Set("feather_ft", FEATHER_FT).Set("colour", crec);
            return (o, new UxPartLook.LightFrame { side = side, cx = cx, cz = cz }, rec);
        }

        /// A free ride world's light map under steep ground: a top-down map drawn on a cliff shows each texel as a stripe down the face.
        /// Every pixel a steep part triangle (face normal y below STEEP_NY) covers, and its 8 neighbours, takes the light blurred over about
        /// STEEP_BLUR_PX pixels (three box passes) instead. tris: 9 doubles per triangle (x y z per corner, level frame). Returns the count.
        public const double STEEP_NY = 0.6; public const int STEEP_BLUR_PX = 6;
        public static long SmoothSteep(byte[] rgb, int n, UxPartLook.LightFrame fr, List<double> tris)
        {
            var mask = new bool[n * n]; double px = fr.side / n;
            for (int t = 0; t < tris.Count / 9; t++)
            {
                int o = 9 * t;
                double e1x = tris[o + 3] - tris[o], e1y = tris[o + 4] - tris[o + 1], e1z = tris[o + 5] - tris[o + 2];
                double e2x = tris[o + 6] - tris[o], e2y = tris[o + 7] - tris[o + 1], e2z = tris[o + 8] - tris[o + 2];
                double fx = e1y * e2z - e1z * e2y, fy = e1z * e2x - e1x * e2z, fz = e1x * e2y - e1y * e2x;
                double fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
                if (fl < 1e-9 || Math.Abs(fy) / fl >= STEEP_NY) continue;
                double longest = Math.Max(Math.Sqrt(e1x * e1x + e1z * e1z), Math.Max(Math.Sqrt(e2x * e2x + e2z * e2z), Math.Sqrt((e2x - e1x) * (e2x - e1x) + (e2z - e1z) * (e2z - e1z))));
                int k = Math.Max(1, (int)Math.Ceiling(longest / (0.5 * px)));
                for (int a = 0; a <= k; a++)
                    for (int b = 0; a + b <= k; b++)
                    {
                        double u = (double)a / k, v = (double)b / k;
                        double x = tris[o] + u * e1x + v * e2x, z = tris[o + 2] + u * e1z + v * e2z;
                        int j = (int)Math.Floor((x - fr.cx + fr.side / 2) / px), i = (int)Math.Floor((fr.side / 2 - (z - fr.cz)) / px);
                        for (int di = -1; di <= 1; di++) for (int dj = -1; dj <= 1; dj++)
                        { int ii = i + di, jj = j + dj; if (ii >= 0 && ii < n && jj >= 0 && jj < n) mask[ii * n + jj] = true; }
                    }
            }
            long cnt = 0; foreach (bool m in mask) if (m) cnt++;
            if (cnt == 0) return 0;
            var buf = new float[3 * n * n]; for (int i = 0; i < buf.Length; i++) buf[i] = rgb[i];
            var tmp = new float[3 * n * n]; int r = STEEP_BLUR_PX / 2 + 1;
            for (int pass = 0; pass < 3; pass++)
            {
                System.Threading.Tasks.Parallel.For(0, n, i =>
                {   // rows
                    for (int c = 0; c < 3; c++)
                    {
                        double s = 0; int cntw = 0;
                        for (int j = -r; j <= r; j++) { if (j >= 0 && j < n) { s += buf[3 * (i * n + j) + c]; cntw++; } }
                        for (int j = 0; j < n; j++)
                        {
                            tmp[3 * (i * n + j) + c] = (float)(s / cntw);
                            int add = j + r + 1, rem = j - r;
                            if (add < n) { s += buf[3 * (i * n + add) + c]; cntw++; }
                            if (rem >= 0) { s -= buf[3 * (i * n + rem) + c]; cntw--; }
                        }
                    }
                });
                System.Threading.Tasks.Parallel.For(0, n, j =>
                {   // columns
                    for (int c = 0; c < 3; c++)
                    {
                        double s = 0; int cntw = 0;
                        for (int i = -r; i <= r; i++) { if (i >= 0 && i < n) { s += tmp[3 * (i * n + j) + c]; cntw++; } }
                        for (int i = 0; i < n; i++)
                        {
                            buf[3 * (i * n + j) + c] = (float)(s / cntw);
                            int add = i + r + 1, rem = i - r;
                            if (add < n) { s += tmp[3 * (add * n + j) + c]; cntw++; }
                            if (rem >= 0) { s -= tmp[3 * (rem * n + j) + c]; cntw--; }
                        }
                    }
                });
            }
            for (int i = 0; i < n * n; i++) if (mask[i]) for (int c = 0; c < 3; c++) rgb[3 * i + c] = (byte)UxNp.Clip(buf[3 * i + c] + 0.5, 0, 255);
            return cnt;
        }

        public const double EDGE_BAND_FT = 48.0, EDGE_WINDOW_FT = 64.0, EDGE_STEP_FT = 16.0, EDGE_SMOOTH_FT = 64.0, EDGE_FADE_FT = 256.0, EDGE_K_MIN = 0.5, EDGE_K_MAX = 2.0,
            EDGE_INSIDE_FT = 16.0;
        /// M14 follow-up: the backdrop texture (im, the colour map x gain at TEX_SIZE, in place) matched to the heightfield along the HF square's edge. The
        /// ring gain matches the means around the whole edge only; locally the Untamed colour map and our TopDown differ by up to +-30 %, a hard
        /// step at the edge. Per edge every EDGE_STEP_FT: k = (the TopDown in the EDGE_BAND_FT band inside x light) / (the texture in the band
        /// outside), both over an EDGE_WINDOW_FT window along the edge, smoothed +-EDGE_SMOOTH_FT along it and clamped to [EDGE_K_MIN,
        /// EDGE_K_MAX]; every texel outside the square takes 1 + (k - 1) w of its nearest edge point, w = 1 - smoothstep(0, EDGE_FADE_FT,
        /// distance outside the square), and the texels up to EDGE_INSIDE_FT inside it (not drawn: the texture filter and the DXT1 blocks at
        /// the edge read them) w = 1. coef: the texture's planar map (u, v from world x, z); topdown: n x n RGB, row 0 = +z; size: the HF
        /// size (S = size - 1 ft wide). Returns the record (k per channel: min, mean, max).
        static JObj EdgeMatch(UxImage im, double[] coef, byte[] topdown, int n, int size, double[] light)
        {
            double S = size - 1.0, half = S / 2.0;
            int W = im.w, H = im.h, C = im.c;
            double det = coef[0] * coef[3] - coef[2] * coef[1];
            if (Math.Abs(det) < 1e-12) throw new UxException("backdrop: the planar map is singular");
            void World(double u, double v, out double x, out double z)
            {   // the inverse of u = c0 x + c2 z + c4, v = c1 x + c3 z + c5
                double du = u - coef[4], dv = v - coef[5];
                x = (coef[3] * du - coef[2] * dv) / det; z = (-coef[1] * du + coef[0] * dv) / det;
            }
            double Td(double x, double z, int k)
            {   // the TopDown at a world point (nearest texel)
                int c = (int)Math.Floor((x + half) / S * n), r = (int)Math.Floor((half - z) / S * n);
                c = Math.Max(0, Math.Min(n - 1, c)); r = Math.Max(0, Math.Min(n - 1, r));
                return topdown[3 * (r * n + c) + k] / 255.0;
            }
            double Tex(double x, double z, int k)
            {   // the texture at a world point (bilinear, clamped)
                double u = x * coef[0] + z * coef[2] + coef[4], v = x * coef[1] + z * coef[3] + coef[5];
                double fx = u * W - 0.5, fy = v * H - 0.5;
                int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy); double ax = fx - x0, ay = fy - y0;
                int Cx(int q) => Math.Max(0, Math.Min(W - 1, q)); int Cy(int q) => Math.Max(0, Math.Min(H - 1, q));
                double a = im.data[C * (Cy(y0) * W + Cx(x0)) + k], b = im.data[C * (Cy(y0) * W + Cx(x0 + 1)) + k];
                double c = im.data[C * (Cy(y0 + 1) * W + Cx(x0)) + k], d = im.data[C * (Cy(y0 + 1) * W + Cx(x0 + 1)) + k];
                return ((a * (1 - ax) + b * ax) * (1 - ay) + (c * (1 - ax) + d * ax) * ay) / 255.0;
            }
            // the profiles: edge e (0 x = +half, 1 x = -half, 2 z = +half, 3 z = -half), sample j at s = -half + j step
            int N = (int)Math.Floor(S / EDGE_STEP_FT) + 1;
            var k = new double[4, N, 3];
            for (int e = 0; e < 4; e++)
                for (int j = 0; j < N; j++)
                {
                    double s = Math.Min(half, -half + j * EDGE_STEP_FT);
                    var tin = new double[3]; var tout = new double[3]; int cnt = 0;
                    for (double t = 2.0; t <= EDGE_BAND_FT; t += 4.0)
                        for (double a = -EDGE_WINDOW_FT / 2; a <= EDGE_WINDOW_FT / 2; a += 4.0)
                        {
                            double sa = Math.Max(-half, Math.Min(half, s + a)), xi, zi, xo, zo;
                            if (e < 2) { double sg = e == 0 ? 1 : -1; xi = sg * (half - t); xo = sg * (half + t); zi = zo = sa; }
                            else { double sg = e == 2 ? 1 : -1; zi = sg * (half - t); zo = sg * (half + t); xi = xo = sa; }
                            for (int c = 0; c < 3; c++) { tin[c] += Td(xi, zi, c); tout[c] += Tex(xo, zo, c); }
                            cnt++;
                        }
                    for (int c = 0; c < 3; c++) k[e, j, c] = (tin[c] / cnt * light[c]) / Math.Max(tout[c] / cnt, 1e-3);
                }
            int sm = (int)Math.Round(EDGE_SMOOTH_FT / EDGE_STEP_FT);
            var ks = new double[4, N, 3];
            for (int e = 0; e < 4; e++)
                for (int j = 0; j < N; j++)
                    for (int c = 0; c < 3; c++)
                    {
                        double sum = 0; int m = 0;
                        for (int q = Math.Max(0, j - sm); q <= Math.Min(N - 1, j + sm); q++) { sum += k[e, q, c]; m++; }
                        ks[e, j, c] = UxNp.Clip(sum / m, EDGE_K_MIN, EDGE_K_MAX);
                    }
            // the texture: each texel outside the square towards its nearest edge point's k
            long changed = 0;
            for (int i = 0; i < H; i++)
                for (int jx = 0; jx < W; jx++)
                {
                    World((jx + 0.5) / W, (i + 0.5) / H, out double x, out double z);
                    double dx = Math.Abs(x) - half, dz = Math.Abs(z) - half, dist = Math.Max(dx, dz);
                    if (dist <= -EDGE_INSIDE_FT || dist >= EDGE_FADE_FT) continue;
                    int e; double s;
                    if (dx >= dz) { e = x > 0 ? 0 : 1; s = z; } else { e = z > 0 ? 2 : 3; s = x; }
                    double f = (Math.Max(-half, Math.Min(half, s)) + half) / EDGE_STEP_FT; int j0 = Math.Min(N - 1, (int)Math.Floor(f)), j1 = Math.Min(N - 1, j0 + 1); double fj = f - j0;
                    double tt = Math.Max(0.0, dist) / EDGE_FADE_FT, w = 1 - tt * tt * (3 - 2 * tt);
                    for (int c = 0; c < 3; c++)
                    {
                        double kk = ks[e, j0, c] * (1 - fj) + ks[e, j1, c] * fj;
                        int p = C * (i * W + jx);
                        im.data[p + c] = (byte)UxNp.Clip(Math.Round(im.data[p + c] * (1 + (kk - 1) * w)), 0, 255);
                    }
                    changed++;
                }
            var mn = new double[3]; var mx = new double[3]; var mean = new double[3];
            for (int c = 0; c < 3; c++) { mn[c] = double.MaxValue; mx[c] = double.MinValue; }
            for (int e = 0; e < 4; e++) for (int j = 0; j < N; j++) for (int c = 0; c < 3; c++) { double v = ks[e, j, c]; mn[c] = Math.Min(mn[c], v); mx[c] = Math.Max(mx[c], v); mean[c] += v / (4.0 * N); }
            List<object> R3(double[] a) => new List<object> { UxNp.PyRound(a[0], 3), UxNp.PyRound(a[1], 3), UxNp.PyRound(a[2], 3) };
            return new JObj().Set("band_ft", EDGE_BAND_FT).Set("window_ft", EDGE_WINDOW_FT).Set("step_ft", EDGE_STEP_FT).Set("smooth_ft", EDGE_SMOOTH_FT)
                .Set("fade_ft", EDGE_FADE_FT).Set("inside_ft", EDGE_INSIDE_FT).Set("k_min", R3(mn)).Set("k_mean", R3(mean)).Set("k_max", R3(mx)).Set("texels", changed);
        }

        /// M14 follow-up: per channel, the light of up-facing ground under the heightfield program over that under the scenery program, from the level's
        /// AmbientDirectionalLight as the client reads it (Content/ReflexLevelContent.cs ParseLighting) and its own spherical light map
        /// (AutoSphericalLightMap): HFTerrain lights the heightfield with 1.25 x sun colour x slm.a + slm.rgb (Shaders/ReflexTerrain.shader: the
        /// map at N = up, bilinear at uv (0.5, 0.5): the four fills x N.L baked and clipped to 1, a = N.sun), Template_Diffuse lights scenery
        /// with sun colour x N.L + the four fills x N.L, not clipped (Shaders/ReflexOriginalScenery.shader). With the sky's bright fills
        /// the clip alone makes the scenery bluer (Del Sol: blue 1.56 against 1.0 on the heightfield). slm: the light map texture (Reflex PC).
        /// Returns (ratio, record).
        public static (double[] ratio, JObj rec) SceneryLightRatio(double[] sun, double[] sunColor, double[][] fills, double offsetDeg, byte[] slm)
        {
            var im = UxTextures.PcRgba(slm);
            int x0 = im.w / 2 - 1, y0 = im.h / 2 - 1;
            var s = new double[4];
            for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++) for (int k = 0; k < 4; k++) s[k] += im.data[((y0 + dy) * im.w + x0 + dx) * im.c + Math.Min(k, im.c - 1)] / 255.0 / 4;
            double e = Math.Sin(offsetDeg * Math.PI / 180.0), sy = Math.Max(0.0, sun[1]);
            double[] lt = new double[3], ls = new double[3], r = new double[3];
            for (int k = 0; k < 3; k++)
            {
                double f = 0; foreach (var fl in fills) f += fl[k] * Math.Max(0.0, e);
                lt[k] = 1.25 * sunColor[k] * s[3] + s[k];
                ls[k] = sunColor[k] * sy + f;
                r[k] = lt[k] / Math.Max(ls[k], 1e-6);
            }
            List<object> R4(double[] a) => new List<object> { UxNp.PyRound(a[0], 4), UxNp.PyRound(a[1], 4), UxNp.PyRound(a[2], 4) };
            var rec = new JObj().Set("slm_up", R4(s)).Set("slm_up_alpha", UxNp.PyRound(s[3], 4)).Set("terrain_light", R4(lt)).Set("scenery_light", R4(ls)).Set("ratio", R4(r));
            return (r, rec);
        }

        // ------------------------------------------------------------------------------------------------ the clip (terrain3)
        /// A polygon vertex: pos, normal, tangent (float64).
        struct V9 { public double px, py, pz, nx, ny, nz, tx, ty, tz; }
        static double Ax(in V9 v, int axis) => axis == 0 ? v.px : v.pz;
        static V9 Lerp(in V9 a, in V9 b, double t) => new V9
        {
            px = a.px + t * (b.px - a.px), py = a.py + t * (b.py - a.py), pz = a.pz + t * (b.pz - a.pz),
            nx = a.nx + t * (b.nx - a.nx), ny = a.ny + t * (b.ny - a.ny), nz = a.nz + t * (b.nz - a.nz),
            tx = a.tx + t * (b.tx - a.tx), ty = a.ty + t * (b.ty - a.ty), tz = a.tz + t * (b.tz - a.tz),
        };
        /// _split(poly, axis, val, keep_ge): the Sutherland-Hodgman half-plane clip at pos[axis] = val.
        static List<V9> Split(List<V9> poly, int axis, double val, bool keepGe)
        {
            var o = new List<V9>(); int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                V9 a = poly[i], b = poly[(i + 1) % n];
                bool ia = keepGe ? Ax(a, axis) >= val : Ax(a, axis) <= val, ib = keepGe ? Ax(b, axis) >= val : Ax(b, axis) <= val;
                if (ia) o.Add(a);
                if (ia != ib) { double t = (val - Ax(a, axis)) / (Ax(b, axis) - Ax(a, axis)); o.Add(Lerp(a, b, t)); }
            }
            return o;
        }
        static double NanToNum(double v) => double.IsNaN(v) ? 0.0 : double.IsPositiveInfinity(v) ? double.MaxValue : double.IsNegativeInfinity(v) ? -double.MaxValue : v;
        static double F32(double v) => (double)(float)v;

        /// clip_materials(T, lv): every terrain triangle with a vertex outside the square, the part inside +-(half - CLIP_FT) removed.
        public static List<(int k, Mat m)> ClipMaterials(UxTerrainMesh T, UxLevelRow lv, CancellationToken cancel = default)
        {
            double h = UxCommon.HfExtent(lv) / 2.0 - CLIP_FT;
            var o = new List<(int, Mat)>();
            for (int k = 0; k < T.materials.Count; k++)
            {
                cancel.ThrowIfCancellationRequested();
                var m = T.materials[k];
                int nt = m.tris.Length / 3;
                if (nt == 0) continue;
                bool Out(int vi) => Math.Abs(m.pos[3 * vi]) > h || Math.Abs(m.pos[3 * vi + 2]) > h;
                var sel = new List<int>();
                for (int t = 0; t < nt; t++) if (Out(m.tris[3 * t]) || Out(m.tris[3 * t + 1]) || Out(m.tris[3 * t + 2])) sel.Add(t);
                if (sel.Count == 0) continue;
                int nv = m.pos.Length / 3;
                var P = new List<double>(m.pos); var N = new List<double>(m.normal); var Tn = new List<double>(m.tangent.Length);
                foreach (double x in m.tangent) Tn.Add(NanToNum(x));
                var tri = new List<int>();
                V9 Vert(int i) => new V9
                {
                    px = m.pos[3 * i], py = m.pos[3 * i + 1], pz = m.pos[3 * i + 2], nx = m.normal[3 * i], ny = m.normal[3 * i + 1], nz = m.normal[3 * i + 2],
                    tx = NanToNum(m.tangent[3 * i]), ty = NanToNum(m.tangent[3 * i + 1]), tz = NanToNum(m.tangent[3 * i + 2]),
                };
                foreach (int t in sel)
                {
                    int i0 = m.tris[3 * t], i1 = m.tris[3 * t + 1], i2 = m.tris[3 * t + 2];
                    bool allOut = Out(i0) && Out(i1) && Out(i2);
                    if (allOut && !Crosses(m.pos, i0, i1, i2, h)) { tri.Add(i0); tri.Add(i1); tri.Add(i2); continue; }       // wholly outside: shared
                    var rest = new List<V9> { Vert(i0), Vert(i1), Vert(i2) };
                    var pieces = new List<List<V9>>();
                    foreach (var (axis, val, ge) in new[] { (0, h, true), (0, -h, false), (2, h, true), (2, -h, false) })
                    {
                        if (rest.Count < 3) break;
                        var outp = Split(rest, axis, val, ge);
                        rest = Split(rest, axis, val, !ge);
                        if (outp.Count >= 3) pieces.Add(outp);
                    }
                    foreach (var pc in pieces)
                    {
                        int b = P.Count / 3;
                        foreach (var v in pc) { P.Add(v.px); P.Add(v.py); P.Add(v.pz); N.Add(v.nx); N.Add(v.ny); N.Add(v.nz); Tn.Add(v.tx); Tn.Add(v.ty); Tn.Add(v.tz); }
                        for (int j = 1; j + 1 < pc.Count; j++) { tri.Add(b); tri.Add(b + j); tri.Add(b + j + 1); }
                    }
                }
                var mm = new Mat { pos = P.ToArray(), normal = N.ToArray(), tangent = Tn.ToArray(), tris = tri.ToArray() };
                for (int i = 0; i < mm.pos.Length; i++) { mm.pos[i] = F32(mm.pos[i]); mm.normal[i] = F32(mm.normal[i]); mm.tangent[i] = F32(mm.tangent[i]); }
                o.Add((k, mm));
            }
            return o;
        }
        /// _crosses(P, h): a vertex strictly inside |x|, |z| < h, or the triangle's x / z box overlaps the square (the clip decides).
        static bool Crosses(double[] pos, int i0, int i1, int i2, double h)
        {
            foreach (int i in new[] { i0, i1, i2 }) if (Math.Abs(pos[3 * i]) < h && Math.Abs(pos[3 * i + 2]) < h) return true;
            double lox = Math.Min(Math.Min(pos[3 * i0], pos[3 * i1]), pos[3 * i2]), hix = Math.Max(Math.Max(pos[3 * i0], pos[3 * i1]), pos[3 * i2]);
            double loz = Math.Min(Math.Min(pos[3 * i0 + 2], pos[3 * i1 + 2]), pos[3 * i2 + 2]), hiz = Math.Max(Math.Max(pos[3 * i0 + 2], pos[3 * i1 + 2]), pos[3 * i2 + 2]);
            if (hix < -h || lox > h || hiz < -h || loz > h) return false;
            return true;
        }

        /// '%+03d' % v with '+' -> 'p' and '-' -> 'm'.
        static string Signed3(long v) => (v < 0 ? "m" : "p") + Math.Abs(v).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        static float Cen(double[] pos, int[] tris, int t, int k)
            => (float)((float)((float)pos[3 * tris[3 * t] + k] + (float)pos[3 * tris[3 * t + 1] + k]) + (float)pos[3 * tris[3 * t + 2] + k]) / 3f;

        /// build(level, lift, topdown, rule): topdown = the build's TopDown (G x G RGB, the dirt look's). Returns the record, the assets
        /// (texture, material, then each cell's surface and model) and the entities.
        public static Result Build(UxContext ctx, UxStock stock, double lift, byte[] topdown, string rule = "clip", Action<string> log = null, bool keepClipped = false,
            double[] light = null)
        {
            var lv = ctx.disc.lv;
            if (!UxCommon.IsWorld(lv)) throw new UxException("the backdrop is for an outdoor world level (DESIGN 24)");
            if (rule != "clip") throw new UxException("--backdrop rule '" + rule + "' is not ported (terrain3 = clip only)");
            int n = UxDirtLook.G;
            UxBin.Require(topdown != null && topdown.Length == 3 * n * n, "backdrop: the TopDown (2048 x 2048 RGB) is needed");
            var (T, d) = Source(ctx);
            var (img, coef, gain, crec) = ColourMap(ctx, d, topdown, n, light);
            string shortName = lv.shortName, tname = "UXB_" + shortName + "_Ground", mname = tname;
            var res = new Result();
            // texture: the colour map x gain, DXT1 with a full mip chain
            var px = new byte[img.h * img.w * 3];
            for (int i = 0, q = 0; i < img.h * img.w; i++)
                for (int k = 0; k < 3; k++, q++)
                    px[q] = (byte)(UxNp.Clip((double)img.F((long)i * img.c + k) * gain[k], 0, 1) * 255 + 0.5);
            var im = new UxImage(px, img.h, img.w, 3);
            if (im.w != TEX_SIZE || im.h != TEX_SIZE) im = UxPil.Resize(im, TEX_SIZE, TEX_SIZE, UxPil.Filter.Lanczos);
            crec.Set("edge_match", EdgeMatch(im, coef, topdown, n, UxCommon.HfSize(lv), light ?? new[] { 1.0, 1.0, 1.0 }));
            byte[] tex = UxBase.TexBc(im, false);
            byte[] mat = UxMaterials.BuildMaterial(stock, "Template_Diffuse", new[] { tname });
            string gainText = UxJson.Dumps(crec.Get("gain"), -1);
            res.assets.Set(tname, "texture", tex, "ux_backdrop", "Untamed " + crec.Get("texture") + " x gain " + gainText + " (DXT1 " + TEX_SIZE + " px)");
            res.assets.Set(mname, "material", mat, "ux_backdrop", "ux_materials.build_material(Template_Diffuse, [" + tname + "])");
            // geometry: the clipped copies stand in for the source materials
            var cm = ClipMaterials(T, lv, ctx.cancel);
            if (keepClipped) res.clipped = cm;
            double half = UxCommon.HfExtent(lv) / 2.0; float halfF = (float)half, cellF = (float)CELL_FT;
            var cells = new SortedDictionary<(long a, long b), List<(int k, Mat m, List<int> ids)>>();
            foreach (var (k, m) in cm)
            {
                int nt = m.tris.Length / 3;
                var keyOf = new (long, long)[nt];
                var keys = new SortedSet<(long, long)>();
                for (int t = 0; t < nt; t++)
                {
                    float cx = Cen(m.pos, m.tris, t, 0), cz = Cen(m.pos, m.tris, t, 2);
                    long ix = (long)Math.Floor((float)((float)(cx + halfF) / cellF)), iz = (long)Math.Floor((float)((float)(halfF - cz) / cellF));
                    keyOf[t] = (ix, iz); keys.Add((ix, iz));
                }
                foreach (var key in keys)
                {
                    var pick = new List<int>(); for (int t = 0; t < nt; t++) if (keyOf[t] == key) pick.Add(t);
                    if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<(int, Mat, List<int>)>();
                    l.Add((k, m, pick));
                }
            }
            var proto = stock.LibPrototype("ModelRSData").entity;
            var rows = new List<object>(); var ids = new List<object>();
            long ntri = 0, surfTotal = 0; int cn = 0;
            string terrainName = UxJson.Str(UxJson.Obj(d.Get("terrain")).Get("terrain"));
            foreach (var kv in cells)
            {
                ctx.cancel.ThrowIfCancellationRequested();
                var (a, b) = kv.Key; var parts = kv.Value;
                // ('UXB_%s_%+03d_%+03d' % (short, a, b)).replace('+', 'p').replace('-', 'm'): a freestyle world's hyphen becomes 'm' too
                string name = "UXB_" + shortName.Replace('+', 'p').Replace('-', 'm') + "_" + Signed3(a) + "_" + Signed3(b);
                float ylo = float.PositiveInfinity, yhi = float.NegativeInfinity;
                foreach (var (k, m, pick) in parts)
                    foreach (int t in pick) for (int v = 0; v < 3; v++) { float y = (float)m.pos[3 * m.tris[3 * t + v] + 1]; if (y < ylo) ylo = y; if (y > yhi) yhi = y; }
                double[] origin = { -half + CELL_FT * (a + 0.5), UxNp.Round(((double)ylo + (double)yhi) / 2), half - CELL_FT * (b + 0.5) };
                var groups = new List<UxSurfaceGroup>(); var gmats = new List<string>(); var rp = new List<double>();
                long cellTris = 0;
                foreach (var (k, m, pick) in parts)
                {
                    cellTris += pick.Count;
                    var tl = new int[3 * pick.Count];
                    for (int i = 0; i < pick.Count; i++) { tl[3 * i] = m.tris[3 * pick[i]]; tl[3 * i + 1] = m.tris[3 * pick[i] + 1]; tl[3 * i + 2] = m.tris[3 * pick[i] + 2]; }
                    foreach (var gp in UxTerrainStage.SplitGroup(tl, m.pos, true))
                    {
                        int nv = gp.used.Length; var vb = new byte[nv * UxRmesh.STRIDE];
                        for (int i = 0; i < nv; i++)
                        {
                            int v = gp.used[i], o = i * UxRmesh.STRIDE;
                            for (int c = 0; c < 3; c++)
                            {
                                double p = m.pos[3 * v + c] - origin[c];
                                if (c == 1) p = p - BACKDROP_DROP_FT;
                                ushort hb = UxNp.DoubleToHalf(p);
                                UxBin.PutU16(vb, o + 2 * c, hb); rp.Add(UxNp.HalfToFloat(hb));
                            }
                            UxBin.PutU16(vb, o + 6, 0x3C00);
                            double nx = m.normal[3 * v], ny = m.normal[3 * v + 1], nz = m.normal[3 * v + 2];
                            double ln = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                            if (ln > 1e-6) { double dv = Math.Max(ln, 1e-12); nx /= dv; ny /= dv; nz /= dv; } else { nx = 0; ny = 1; nz = 0; }
                            UxBin.PutF32(vb, o + 8, (float)nx); UxBin.PutF32(vb, o + 12, (float)ny); UxBin.PutF32(vb, o + 16, (float)nz);
                            UxTerrainStage.ApplyMap(coef, m.pos[3 * v], m.pos[3 * v + 2], out double u, out double w);
                            ushort hu = UxNp.DoubleToHalf(u), hw = UxNp.DoubleToHalf(w);
                            UxBin.PutU16(vb, o + 20, hu); UxBin.PutU16(vb, o + 22, hw); UxBin.PutU16(vb, o + 24, hu); UxBin.PutU16(vb, o + 26, hw);
                            UxBin.PutU32(vb, o + 28, 0xFFFFFFFFu);
                            for (int c = 0; c < 3; c++) UxBin.PutF32(vb, o + 32 + 4 * c, (float)NanToNum(m.tangent[3 * v + c]));
                        }
                        groups.Add(new UxSurfaceGroup(gp.strip, vb)); gmats.Add(mname);
                        ntri += gp.loc.Length / 3;
                    }
                }
                if (groups.Count > UxCommon.Limits.MaxGroupsPerModel) throw new UxException(name + ": " + groups.Count + " groups");
                byte[] surf = UxRmesh.WriteSurface(groups);
                var (radius, bc, be) = UxRmesh.Bounds(rp.ToArray());
                byte[] mdl = UxRmesh.WriteModel(new UxPcModel(name, gmats, (float)radius, new[] { (float)bc[0], (float)bc[1], (float)bc[2] }, new[] { (float)be[0], (float)be[1], (float)be[2] }, null, 0));
                res.assets.Set(name, "surface", surf, "ux_backdrop", "Untamed " + terrainName + " render triangles outside the HF, cell " + a + "," + b);
                res.assets.Set(name, "model", mdl, "ux_backdrop", "rmesh.write_model (render only, draw distance 0)");
                long eid = BACKDROP_ID_BASE + cn;
                var el = proto.DeepCopy();
                foreach (var at in el.attrs) if (at.name == "entityId") { var bb = new byte[4]; UxBin.PutU32(bb, 0, (uint)eid); at.raw = bb; at.str = null; }
                var P = UxEntities.PropsOf(el);
                double[] matrix = { 1.0, 0, 0, 0, 0, 1.0, 0, 0, 0, 0, 1.0, 0, origin[0], origin[1] + lift, origin[2], 1.0 };
                UxEntities.SetValue(P["Name"], name); UxEntities.SetValue(P["Id"], eid); UxEntities.SetValue(P["Matrix"], matrix);
                UxEntities.SetValue(P["ModelAsset"], new JObj().Set("asset", name).Set("type", "model"));
                UxEntities.SetValue(P["SurfaceAsset"], new JObj().Set("asset", name).Set("type", "surface"));
                var ml = new List<object>(); foreach (string _ in gmats) ml.Add(new JObj().Set("asset", mname).Set("type", "material"));
                UxEntities.SetValue(P["MaterialList"], ml);
                foreach (string k in new[] { "RenderIntoStaticShadow", "RenderIntoVolumeShadow", "CastsShadow", "GroupNumber" }) if (P.Has(k)) UxEntities.SetValue(P[k], 0L);
                res.elems.Add(el);
                rows.Add(new JObj().Set("name", name).Set("id", eid).Set("cell", new List<object> { a, b }).Set("groups", (long)groups.Count).Set("tris", cellTris)
                    .Set("origin", new List<object> { UxNp.PyRound(origin[0], 3), UxNp.PyRound(origin[1], 3), UxNp.PyRound(origin[2], 3) }).Set("surface_bytes", (long)surf.Length));
                ids.Add(eid); surfTotal += surf.Length; cn++;
            }
            res.record = new JObj().Set("schema", SCHEMA).Set("option", "terrain3").Set("cell_ft", CELL_FT).Set("drop_ft", BACKDROP_DROP_FT).Set("lift", lift)
                .Set("material", mname).Set("texture", tname).Set("colour", crec).Set("cells", rows).Set("tris", ntri).Set("surface_bytes", surfTotal).Set("entity_ids", ids);
            log?.Invoke("backdrop: " + cn + " cells, " + ntri + " triangles outside the HF, surface " + UxImaging.PyFixed(surfTotal / 1e6, 1) + " MB, colour gain " + gainText);
            return res;
        }
    }
}
