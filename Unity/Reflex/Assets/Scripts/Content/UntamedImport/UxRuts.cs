// MX vs ATV Untamed converter, assembly part (no reference: the C# importer's own, UNTAMED_NATIONALS.md M14): --ruts bedford, the worn race
// line of a national. A stock Reflex national paints its racing line into the terrain's RT_Bump layer with track-shaped HFBumpModelRSData
// models: flat decal meshes along the line, program HFB_1tex_vertalpha (RT_Bump.rgb = the texture, blended by its alpha x the vertex alpha;
// _re/notes/rt-bump.md). The national base keeps only NAT_Bedford's whole-terrain base bumps (its track-shaped models follow Bedford's own
// layout: UxBase policy bump_models), so an Untamed line was bare. This lays two of Bedford's own rut layers (Bedford's materials and
// textures, kept from the base package by the base prune) along the national's ride path (the race tdf: UxAiLimits.RidePath, the start
// chute and one lap):
//   line    NAT_BE_TrackRuts01 (texture NAT_BE_B_TrackRuts01_Bm, grooves along the line): Bedford's NAT_BE_BaseRuts, round the whole lap: a
//           ribbon on the AI line (tdf node field 21; Bedford's follows its own the same way), alpha LINE_ALPHA on the line falling to 0 at
//           +-W (W = half the track's half width, LINE_W_MIN .. LINE_W_MAX; Bedford: 14.2 ft on a 27.5 ft half width, peak 0.95), the
//           texture LINE_FT_ACROSS across and about LINE_FT_ALONG along as Bedford's (a whole number of repeats round the lap)
//   turns   FMX_BV_RutBump (the rough rutted dirt of Bedford's corners and start area: NAT_BE_Tire_Rut_01 / NAT_BE_Tractor_Bumps_01): every
//           corner (smoothed curvature radius under TURN_R0, full under TURN_R1, spread TURN_SPREAD_FT before and after) and the start
//           chute (Bedford's start straight), across the track between its tdf edges (fields 22 / 23), alpha TURN_ALPHA, the texture
//           TURN_FT_ACROSS x TURN_FT_ALONG as Bedford's
// The layers draw between the base bumps (SortBias 0) and the bump eraser (the base's + 1, UxHfEraser): line LINE_SORT, turns TURN_SORT, so
// the eraser still zeroes the lift at the visible rock. Left out: Bedford's tyre ruts (NAT_ST_A_Tire_Ruts: their blue, the client's vertex
// lift, reaches 0.71 ft after the client's 2 ft blur, over every national's base lift, so every eraser would grow), and its side-dirt and
// tractor bands (beside the line, Bedford's own layout).
// Geometry: the ride path's centres resampled every STEP_FT and smoothed (three box passes, SMOOTH_BOX), the tdf edges as signed offsets along the
// normal; each row's columns on the inner side of a turn compressed to FOLD x the local radius (no folded triangle; a quad that folds anyway
// is left out and counted); vertex xz snapped to 1/2 ft and v to 1/128, the quads cut into BLOCK_FT blocks (one model per layer and block
// of at most MaxGroupsPerModel groups, origin at the block centre, pieces of at most PIECE_FT of path): every position (under 1,024 ft from
// its origin) and v (under 16) exact in float16, so neighbouring pieces meet exactly (no seam, no double blend). Triangles face up (+y) as
// Bedford's. The client draws every bump model into each RT_Bump target (no culling): a lap takes 7 - 20 models (Bedford's own: 18 draws).
// Every number comes from + - x / sqrt and rounding alone (no exp / atan2: libm differs between platforms), so the bytes are the same on
// every machine.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// --ruts bedford: Bedford's rut layers along a national's ride path.
    public static class UxRuts
    {
        public const string PREFIX = "UXRUT_";
        public const long ID_BASE = 18_001_000;
        public const double STEP_FT = 4.0, FOLD = 0.7, FOLD_REACH_FT = 12.0, EDGE_KEEP = 0.9, MIN_EDGE_FT = 4.0;
        /// The smoothing: three passes of a box this many samples wide (sigma about 1.4, 4.5, 2.4 and 3.5 samples: 6, 18, 10 and 14 ft).
        public const int SMOOTH_BOX = 3, EDGE_BOX = 9, CURVE_BOX = 5, TURN_BOX = 7;
        public const double BLOCK_FT = 1024.0, PIECE_FT = 300.0, SNAP_XZ = 2.0, SNAP_V = 128.0;
        public const double LINE_ALPHA = 0.95, LINE_W_FRAC = 0.5, LINE_W_MIN = 14.0, LINE_W_MAX = 22.0, LINE_FT_ACROSS = 28.3, LINE_FT_ALONG = 25.5, LINE_SORT = 0.25;
        public const double TURN_ALPHA = 0.85, TURN_R0 = 220.0, TURN_R1 = 100.0, TURN_SPREAD_FT = 25.0, TURN_FT_ACROSS = 22.0, TURN_FT_ALONG = 27.2, TURN_SORT = 0.5;
        public const double START_W = 0.75, START_IN_FT = 12.0, START_OUT_FT = 60.0, W_EPS = 0.002;
        /// Line: column offsets in W (along the normal), their alpha share. Turns: columns at fractions of the track between its edges.
        static readonly double[] LINE_T = { -1.0, -0.5, 0.0, 0.5, 1.0 }, LINE_A = { 0.0, 0.6, 1.0, 0.6, 0.0 };
        static readonly double[] TURN_F = { 0.04, 0.2, 0.5, 0.8, 0.96 }, TURN_A = { 0.0, 1.0, 1.0, 1.0, 0.0 };

        /// One rut layer: Bedford's material (its program and texture checked against the base), the texture scale, the draw order and the
        /// vertex colour of Bedford's own mesh (RGB unused by the program).
        public sealed class Layer
        {
            public string key, material, texture; public double ftAcross, ftAlong, u0, sortBias; public byte rgb;
        }
        public static readonly Layer LINE = new Layer { key = "Line", material = "NAT_BE_TrackRuts01", texture = "NAT_BE_B_TrackRuts01_Bm", ftAcross = LINE_FT_ACROSS, ftAlong = LINE_FT_ALONG, u0 = 1.0, sortBias = LINE_SORT, rgb = 0 };
        public static readonly Layer TURNS = new Layer { key = "Turns", material = "FMX_BV_RutBump", texture = "FMX_BV_RutBump", ftAcross = TURN_FT_ACROSS, ftAlong = TURN_FT_ALONG, u0 = 0.5, sortBias = TURN_SORT, rgb = 255 };
        public const string PROGRAM = "HFB_1tex_vertalpha";

        public sealed class Result { public UxAssetMap assets = new UxAssetMap(); public List<UxElem> elems = new List<UxElem>(); public JObj record; }

        // ------------------------------------------------------------------------------------------------ the sampled path
        /// A path resampled every STEP_FT (closed: the lap; open: the chute): smoothed centre, its arc length, unit tangent, curvature (1/ft,
        /// + turning towards the left normal (-tz, tx)), the raw curvature's local maximum (the fold limit) and the track edges as signed
        /// offsets along the normal (eL > 0 > eR).
        internal sealed class Path
        {
            public int n; public bool closed; public double length;
            public double[] x, z, s, tx, tz, k, kfold, eL, eR;
            public double S(int i) => i < n ? s[i] : length;       // the closing row of a closed path
        }

        internal static Path Sample(IList<UxAiLimits.PathNode> nodes, bool closed)
        {
            int m = nodes.Count;
            if (m < 2) throw new UxException("--ruts: a ride path of " + m + " nodes");
            var nx = new double[m]; var nz = new double[m];
            for (int j = 0; j < m; j++) { nx[j] = nodes[j].c[0]; nz[j] = nodes[j].c[2]; }
            // the node arc lengths (closed: + the closing segment)
            var S = new double[m + 1];
            for (int j = 1; j < m; j++) S[j] = S[j - 1] + Hyp(nx[j] - nx[j - 1], nz[j] - nz[j - 1]);
            double total = closed ? S[m - 1] + Hyp(nx[0] - nx[m - 1], nz[0] - nz[m - 1]) : S[m - 1];
            S[m] = total;
            if (!(total > 4 * STEP_FT)) throw new UxException("--ruts: a ride path of " + total.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ft");
            // the edges along each node's polyline normal
            var neL = new double[m]; var neR = new double[m];
            for (int j = 0; j < m; j++)
            {
                int a = closed ? (j + m - 1) % m : Math.Max(j - 1, 0), b = closed ? (j + 1) % m : Math.Min(j + 1, m - 1);
                double tx = nx[b] - nx[a], tz = nz[b] - nz[a], tl = Hyp(tx, tz);
                if (tl < 1e-9) { tx = 1; tz = 0; } else { tx /= tl; tz /= tl; }
                double qx = -tz, qz = tx;
                var c = nodes[j].c; var l = nodes[j].l; var r = nodes[j].r;
                double da = (l[0] - c[0]) * qx + (l[2] - c[2]) * qz, db = (r[0] - c[0]) * qx + (r[2] - c[2]) * qz;
                neL[j] = Math.Max(Math.Max(da, db), MIN_EDGE_FT); neR[j] = Math.Min(Math.Min(da, db), -MIN_EDGE_FT);
            }
            // resample
            int N = Math.Max(closed ? 16 : 2, (int)UxNp.Round(total / STEP_FT));
            int cnt = closed ? N : N + 1;
            var p = new Path { n = cnt, closed = closed, x = new double[cnt], z = new double[cnt], eL = new double[cnt], eR = new double[cnt] };
            int seg = 0;
            for (int i = 0; i < cnt; i++)
            {
                double si = i == N ? total : total * i / N;
                while (seg < m - (closed ? 0 : 2) && S[seg + 1] < si) seg++;
                int a = seg % m, b = (seg + 1) % m;
                double len = S[seg + 1] - S[seg], f = len > 1e-9 ? Math.Min(1.0, Math.Max(0.0, (si - S[seg]) / len)) : 0.0;
                p.x[i] = nx[a] + (nx[b] - nx[a]) * f; p.z[i] = nz[a] + (nz[b] - nz[a]) * f;
                p.eL[i] = neL[a] + (neL[b] - neL[a]) * f; p.eR[i] = neR[a] + (neR[b] - neR[a]) * f;
            }
            p.x = Smooth(p.x, SMOOTH_BOX, closed); p.z = Smooth(p.z, SMOOTH_BOX, closed);
            p.eL = Smooth(p.eL, EDGE_BOX, closed); p.eR = Smooth(p.eR, EDGE_BOX, closed);
            // the smoothed line's arc length, tangents and curvature
            p.s = new double[cnt];
            for (int i = 1; i < cnt; i++) p.s[i] = p.s[i - 1] + Hyp(p.x[i] - p.x[i - 1], p.z[i] - p.z[i - 1]);
            p.length = closed ? p.s[cnt - 1] + Hyp(p.x[0] - p.x[cnt - 1], p.z[0] - p.z[cnt - 1]) : p.s[cnt - 1];
            p.tx = new double[cnt]; p.tz = new double[cnt]; var kr = new double[cnt];
            for (int i = 0; i < cnt; i++)
            {
                int a = closed ? (i + cnt - 1) % cnt : Math.Max(i - 1, 0), b = closed ? (i + 1) % cnt : Math.Min(i + 1, cnt - 1);
                double tx = p.x[b] - p.x[a], tz = p.z[b] - p.z[a], tl = Hyp(tx, tz);
                if (tl < 1e-9) { tx = 1; tz = 0; } else { tx /= tl; tz /= tl; }
                p.tx[i] = tx; p.tz[i] = tz;
            }
            for (int i = 0; i < cnt; i++)
            {   // the circle through the neighbours (Menger): 2 (u x v) / (|u| |v| |u + v|), + turning towards the left normal
                int a = closed ? (i + cnt - 1) % cnt : i - 1, b = closed ? (i + 1) % cnt : i + 1;
                if (a < 0 || b >= cnt) continue;          // an open path's end: 0
                double ux = p.x[i] - p.x[a], uz = p.z[i] - p.z[a], vx = p.x[b] - p.x[i], vz = p.z[b] - p.z[i];
                double den = Hyp(ux, uz) * Hyp(vx, vz) * Hyp(ux + vx, uz + vz);
                kr[i] = den > 1e-9 ? 2.0 * (ux * vz - uz * vx) / den : 0.0;
            }
            p.k = Smooth(kr, CURVE_BOX, closed);
            int reach = (int)Math.Ceiling(FOLD_REACH_FT / STEP_FT);
            p.kfold = new double[cnt];
            for (int i = 0; i < cnt; i++)
            {
                double mx = 0;
                for (int d = -reach; d <= reach; d++)
                {
                    int j = i + d;
                    if (closed) j = ((j % cnt) + cnt) % cnt; else if (j < 0 || j >= cnt) continue;
                    mx = Math.Max(mx, Math.Abs(kr[j]));
                }
                p.kfold[i] = mx;
            }
            return p;
        }

        /// Three passes of a box filter `width` samples wide (odd; a Gaussian of sigma sqrt((width^2 - 1) / 4) samples): closed wraps, open
        /// repeats the end values. Sums in index order.
        static double[] Smooth(double[] a, int width, bool closed)
        {
            int n = a.Length, r = width / 2;
            var cur = a;
            for (int pass = 0; pass < 3; pass++)
            {
                var o = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double acc = 0;
                    for (int d = -r; d <= r; d++)
                    {
                        int j = i + d;
                        j = closed ? ((j % n) + n) % n : Math.Min(n - 1, Math.Max(0, j));
                        acc += cur[j];
                    }
                    o[i] = acc / (2 * r + 1);
                }
                cur = o;
            }
            return cur;
        }
        static double Hyp(double x, double y) => Math.Sqrt(x * x + y * y);
        static double Smooth01(double t) { t = Math.Min(1.0, Math.Max(0.0, t)); return t * t * (3 - 2 * t); }

        /// The corner weight of a closed path: smoothstep of |curvature| between 1 / TURN_R0 and 1 / TURN_R1, its maximum within TURN_SPREAD_FT,
        /// smoothed (TURN_BOX).
        internal static double[] TurnWeight(Path p)
        {
            int n = p.n, reach = (int)Math.Round(TURN_SPREAD_FT / STEP_FT);
            double k0 = 1.0 / TURN_R0, k1 = 1.0 / TURN_R1;
            var c = new double[n]; for (int i = 0; i < n; i++) c[i] = Smooth01((Math.Abs(p.k[i]) - k0) / (k1 - k0));
            var m = new double[n];
            for (int i = 0; i < n; i++)
            {
                double mx = 0;
                for (int d = -reach; d <= reach; d++)
                {
                    int j = i + d;
                    if (p.closed) j = ((j % n) + n) % n; else if (j < 0 || j >= n) continue;
                    mx = Math.Max(mx, c[j]);
                }
                m[i] = mx;
            }
            var w = Smooth(m, TURN_BOX, p.closed);
            for (int i = 0; i < n; i++) w[i] = Math.Min(1.0, Math.Max(0.0, w[i]));
            return w;
        }

        // ------------------------------------------------------------------------------------------------ rows
        /// One cross-section: world x / z (snapped), u, v (snapped), alpha (0..1) per column.
        sealed class Row { public double[] x, z, u, a; public double v, sc; }

        /// The row of path sample i: offsets along the normal, the inner side compressed to FOLD x the local radius, then snapped.
        static Row MakeRow(Path p, int i, double[] off, double[] alpha, Layer L, double v, double sc)
        {
            int c = off.Length;
            var o = (double[])off.Clone();
            double kf = p.kfold[i];
            if (kf > 1e-9)
            {
                double lim = FOLD / kf;
                // the inner side: towards +normal when turning left (k > 0)
                double sign = p.k[i] >= 0 ? 1.0 : -1.0, far = 0;
                for (int j = 0; j < c; j++) far = Math.Max(far, sign * o[j]);
                if (far > lim) { double sc_ = lim / far; for (int j = 0; j < c; j++) if (sign * o[j] > 0) o[j] *= sc_; }
            }
            var r = new Row { x = new double[c], z = new double[c], u = new double[c], a = new double[c], v = Math.Round(v * SNAP_V) / SNAP_V, sc = sc };
            double qx = -p.tz[i], qz = p.tx[i];
            for (int j = 0; j < c; j++)
            {
                r.x[j] = Math.Round((p.x[i] + qx * o[j]) * SNAP_XZ) / SNAP_XZ;
                r.z[j] = Math.Round((p.z[i] + qz * o[j]) * SNAP_XZ) / SNAP_XZ;
                r.u[j] = L.u0 + o[j] / L.ftAcross;
                r.a[j] = Math.Min(1.0, Math.Max(0.0, alpha[j]));
            }
            return r;
        }

        static double[] LineOffsets(Path p, int i)
        {
            double hw = (p.eL[i] - p.eR[i]) / 2, W = Math.Min(LINE_W_MAX, Math.Max(LINE_W_MIN, LINE_W_FRAC * hw));
            var o = new double[LINE_T.Length];
            for (int j = 0; j < o.Length; j++) o[j] = Math.Min(EDGE_KEEP * p.eL[i], Math.Max(EDGE_KEEP * p.eR[i], LINE_T[j] * W));
            return o;
        }
        static double[] TurnOffsets(Path p, int i)
        {
            var o = new double[TURN_F.Length];
            for (int j = 0; j < o.Length; j++) o[j] = p.eR[i] + TURN_F[j] * (p.eL[i] - p.eR[i]);
            return o;
        }
        static double[] Scaled(double[] a, double f) { var o = new double[a.Length]; for (int j = 0; j < a.Length; j++) o[j] = a[j] * f; return o; }

        /// A run: consecutive rows (quads between neighbours).
        sealed class Run { public Layer L; public List<Row> rows = new List<Row>(); }

        /// The line layer round a closed lap: one run, its closing row the first again (v a whole number of repeats on).
        static Run LineRun(Path lap)
        {
            var run = new Run { L = LINE };
            double reps = Math.Max(1.0, Math.Round(lap.length / LINE.ftAlong)), lv = lap.length / reps;
            var alpha = Scaled(LINE_A, LINE_ALPHA);
            for (int i = 0; i <= lap.n; i++)
            {
                int k = i % lap.n;
                run.rows.Add(MakeRow(lap, k, LineOffsets(lap, k), alpha, LINE, -lap.S(i) / lv, lap.S(i)));
            }
            return run;
        }

        /// The turns layer round a closed lap: the quads where the corner weight is above W_EPS at either end, as runs (one closed run when
        /// every quad is in a corner).
        static List<Run> TurnRuns(Path lap, double[] w)
        {
            int n = lap.n;
            double reps = Math.Max(1.0, Math.Round(lap.length / TURNS.ftAlong)), lv = lap.length / reps;
            bool Q(int i) => Math.Max(w[i % n], w[(i + 1) % n]) > W_EPS;      // quad i: row i -> row i + 1
            var runs = new List<Run>();
            int start = -1;
            for (int i = 0; i < n; i++) if (!Q(i)) { start = i; break; }
            if (start < 0)
            {   // the whole lap
                var run = new Run { L = TURNS };
                for (int i = 0; i <= n; i++) run.rows.Add(TurnRow(lap, i % n, w[i % n], -lap.S(i) / lv, lap.S(i)));
                runs.Add(run);
                return runs;
            }
            // the path distance of the unwrapped row U (U >= n: the next time round), so a run over the lap's end stays continuous
            double SU(int U) => lap.S(U % n) + (U / n) * lap.length;
            Run cur = null;
            for (int t = 1; t <= n; t++)
            {
                int U = start + t, i = U % n;
                if (!Q(i)) { cur = null; continue; }
                if (cur == null) { cur = new Run { L = TURNS }; runs.Add(cur); cur.rows.Add(TurnRow(lap, i, w[i], -SU(U) / lv, SU(U))); }
                int j = (U + 1) % n;
                cur.rows.Add(TurnRow(lap, j, w[j], -SU(U + 1) / lv, SU(U + 1)));
            }
            return runs;
        }
        static Row TurnRow(Path p, int i, double w, double v, double sc) => MakeRow(p, i, TurnOffsets(p, i), Scaled(TURN_A, TURN_ALPHA * w), TURNS, v, sc);

        /// The turns layer over the start chute: START_W, faded in over START_IN_FT from the gate and out over the last START_OUT_FT (where
        /// the chute meets the lap).
        static Run ChuteRun(Path ch)
        {
            var run = new Run { L = TURNS };
            for (int i = 0; i < ch.n; i++)
            {
                double s = ch.s[i], f = START_W * Smooth01(s / START_IN_FT) * Smooth01((ch.length - s) / START_OUT_FT);
                run.rows.Add(MakeRow(ch, i, TurnOffsets(ch, i), Scaled(TURN_A, TURN_ALPHA * f), TURNS, -s / TURNS.ftAlong, s));
            }
            return run;
        }

        // ------------------------------------------------------------------------------------------------ build
        /// The ruts of a national: tdf = the race tdf (the ride path), bumpProto = the base's whole-terrain bump entity (copied for every rut
        /// entity: its y and every field but the model, materials, name, id, matrix and SortBias), material(name) = the base's material bytes
        /// (null: missing).
        public static Result Build(byte[] tdf, string shortName, UxElem bumpProto, Func<string, byte[]> material, Action<string> log)
        {
            if (tdf == null) throw new UxException("--ruts bedford: the level has no race tdf");
            foreach (var L in new[] { LINE, TURNS })
            {   // Bedford's materials, as the stock base holds them
                byte[] mb = material(L.material) ?? throw new UxException("--ruts bedford: the base has no material " + L.material + " (NAT_Bedford's)");
                var (_, texs, _) = UxDirtLook.MaterialTextures(mb);
                var shs = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var x in new UxBxml(mb).ToTree().Iter())
                    if (x.tag == "VertexShader" || x.tag == "PixelShader" || x.tag == "Shaders") { string a = x.AttrStr("asset"); if (!string.IsNullOrEmpty(a)) shs.Add(a); }
                if (shs.Count != 1 || !shs.Contains(PROGRAM) || texs.Count != 1 || texs[0] != L.texture)
                    throw new UxException("--ruts bedford: material " + L.material + " is " + string.Join("/", shs) + " [" + string.Join(", ", texs) + "], not " + PROGRAM + " [" + L.texture + "]");
            }
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out _, out var secs);
            var P = UxAiLimits.RidePath(secs, out int chuteN);
            if (chuteN < 1 || P.Count - chuteN < 8) throw new UxException("--ruts bedford: the race tdf's ride path has " + chuteN + " chute and " + (P.Count - chuteN) + " lap nodes");
            var lapNodes = P.GetRange(chuteN, P.Count - chuteN);
            var first = lapNodes[0].c; var last = lapNodes[lapNodes.Count - 1].c;
            if (Hyp(last[0] - first[0], last[2] - first[2]) < 0.01) lapNodes.RemoveAt(lapNodes.Count - 1);       // the lap ends on its first node
            var chuteNodes = P.GetRange(0, chuteN); chuteNodes.Add(P[chuteN]);
            var lap = Sample(lapNodes, true);
            var chute = Sample(chuteNodes, false);
            var w = TurnWeight(lap);
            var runs = new List<Run> { LineRun(lap) };
            runs.AddRange(TurnRuns(lap, w));
            runs.Add(ChuteRun(chute));
            // y of every rut entity: the base bump's
            double y = UxPcScene.GetMatrix(bumpProto)[13];
            var res = new Result();
            var layersRec = new JObj();
            long eid = ID_BASE;
            foreach (var L in new[] { LINE, TURNS })
            {
                var lr = Emit(runs.FindAll(r => r.L == L), L, shortName, bumpProto, y, ref eid, res);
                layersRec.Set(L.key.ToLowerInvariant(), lr);
            }
            double turnFt = 0; for (int i = 0; i < lap.n; i++) turnFt += w[i] > 0.5 ? (lap.S(i + 1) - lap.S(i)) : 0;
            res.record = new JObj().Set("program", PROGRAM)
                .Set("path", new JObj().Set("chute_nodes", (long)chuteN).Set("lap_nodes", (long)lapNodes.Count).Set("lap_ft", UxNp.PyRound(lap.length, 1))
                    .Set("chute_ft", UxNp.PyRound(chute.length, 1)).Set("step_ft", STEP_FT).Set("smooth_box", (long)SMOOTH_BOX).Set("turn_ft", UxNp.PyRound(turnFt, 1)))
                .Set("layers", layersRec).Set("block_ft", BLOCK_FT).Set("piece_ft", PIECE_FT).Set("entities", (long)res.elems.Count);
            string Sum(string k) { var j = (JObj)layersRec.Get(k); return j.Get("material") + " " + j.Get("models") + " models, " + j.Get("triangles") + " triangles" +
                (UxJson.Num(j.Get("left_out_folded")) > 0 ? ", " + j.Get("left_out_folded") + " folded quads left out" : ""); }
            log?.Invoke("ruts: " + res.elems.Count + " bump models along the ride path (lap " + UxImaging.PyFixed(lap.length, 0) + " ft, " + UxImaging.PyFixed(turnFt, 0) +
                " ft of it in corners; chute " + UxImaging.PyFixed(chute.length, 0) + " ft): " + Sum("line") + "; " + Sum("turns"));
            return res;
        }

        /// One layer's runs as models: every quad to the block of its centre, consecutive quads of a block in pieces of at most PIECE_FT
        /// (v made local per piece: v - floor(its smallest v)), each block's pieces one model (more past MaxGroupsPerModel groups).
        static JObj Emit(List<Run> runs, Layer L, string shortName, UxElem proto, double y, ref long eid, Result res)
        {
            var blocks = new SortedDictionary<(long bz, long bx), List<(Run run, int r0, int r1)>>();
            long quads = 0, flipped = 0, degenerate = 0;
            foreach (var run in runs)
            {
                int c = run.rows[0].x.Length, r0 = -1; (long, long) bk = (0, 0); double len = 0;
                for (int q = 0; q + 1 < run.rows.Count; q++)
                {
                    Row A = run.rows[q], B = run.rows[q + 1];
                    double cx = 0, cz = 0; for (int j = 0; j < c; j++) { cx += A.x[j] + B.x[j]; cz += A.z[j] + B.z[j]; }
                    cx /= 2 * c; cz /= 2 * c;
                    var b = ((long)Math.Floor(cz / BLOCK_FT), (long)Math.Floor(cx / BLOCK_FT));
                    double step = Math.Abs(B.sc - A.sc);
                    if (r0 < 0 || b != bk || len + step > PIECE_FT)
                    {
                        if (r0 >= 0) Add(blocks, bk, (run, r0, q));
                        r0 = q; bk = b; len = 0;
                    }
                    len += step;
                }
                if (r0 >= 0) Add(blocks, bk, (run, r0, run.rows.Count - 1));
            }
            int mi = 0; long verts = 0, tris = 0, bytes = 0; var models = new List<object>();
            foreach (var kv in blocks)
            {
                double ox = (kv.Key.bx + 0.5) * BLOCK_FT, oz = (kv.Key.bz + 0.5) * BLOCK_FT;
                var pos = new List<double>(); var uv = new List<double>(); var al = new List<double>(); var tl = new List<int>();
                foreach (var (run, r0, r1) in kv.Value)
                {
                    int c = run.rows[0].x.Length, b0 = pos.Count / 3;
                    double vmin = double.PositiveInfinity; for (int r = r0; r <= r1; r++) vmin = Math.Min(vmin, run.rows[r].v);
                    double kv0 = Math.Floor(vmin);
                    for (int r = r0; r <= r1; r++)
                    {
                        var R = run.rows[r];
                        for (int j = 0; j < c; j++)
                        {
                            double lx = R.x[j] - ox, lz = R.z[j] - oz, lv = R.v - kv0;
                            foreach (double t in new[] { lx, lz, lv })
                                if ((double)UxNp.HalfToFloat(UxNp.DoubleToHalf(t)) != t) throw new UxException("--ruts: " + L.key + " value " + t + " is not exact in float16");
                            pos.Add(lx); pos.Add(0.0); pos.Add(lz); uv.Add(R.u[j]); uv.Add(lv); al.Add(R.a[j]);
                        }
                    }
                    for (int r = 0; r < r1 - r0; r++)
                        for (int j = 0; j + 1 < c; j++)
                        {   // A = (r, j), B = (r, j + 1) (towards +normal), C = (r + 1, j), D = (r + 1, j + 1): (A, B, C), (B, D, C) face up
                            int A = b0 + r * c + j, B = A + 1, C = A + c, D = C + 1;
                            quads++;
                            if (Al(al, A) + Al(al, B) + Al(al, C) + Al(al, D) <= 0) continue;          // nothing drawn
                            double u1 = Up(pos, A, B, C), u2 = Up(pos, B, D, C);
                            if (u1 < -1e-6 || u2 < -1e-6) { flipped++; continue; }                  // folded: left out
                            if (u1 <= 1e-6 || u2 <= 1e-6) { degenerate++; continue; }              // no area (columns met at a track edge)
                            tl.Add(A); tl.Add(B); tl.Add(C); tl.Add(B); tl.Add(D); tl.Add(C);
                        }
                }
                if (tl.Count == 0) continue;
                var P = pos.ToArray();
                var parts = UxTerrainStage.SplitGroup(tl.ToArray(), P);
                for (int g0 = 0; g0 < parts.Count; g0 += UxCommon.Limits.MaxGroupsPerModel)
                {
                    string name = PREFIX + shortName + "_" + L.key + "_" + mi;
                    var groups = new List<UxSurfaceGroup>(); var gmats = new List<string>(); var rp = new List<double>();
                    for (int g = g0; g < Math.Min(parts.Count, g0 + UxCommon.Limits.MaxGroupsPerModel); g++)
                    {
                        var gp = parts[g]; int nv = gp.used.Length; var vb = new byte[nv * UxRmesh.STRIDE];
                        for (int i = 0; i < nv; i++)
                        {
                            int v = gp.used[i], o = i * UxRmesh.STRIDE;
                            for (int k = 0; k < 3; k++) { ushort hb = UxNp.DoubleToHalf(P[3 * v + k]); UxBin.PutU16(vb, o + 2 * k, hb); rp.Add(UxNp.HalfToFloat(hb)); }
                            UxBin.PutU16(vb, o + 6, 0x3C00);
                            UxBin.PutF32(vb, o + 8, 0f); UxBin.PutF32(vb, o + 12, 1f); UxBin.PutF32(vb, o + 16, 0f);
                            UxBin.PutU16(vb, o + 20, UxNp.DoubleToHalf(uv[2 * v])); UxBin.PutU16(vb, o + 22, UxNp.DoubleToHalf(uv[2 * v + 1]));
                            vb[o + 28] = L.rgb; vb[o + 29] = L.rgb; vb[o + 30] = L.rgb; vb[o + 31] = (byte)Math.Round(al[v] * 255.0);
                            UxBin.PutF32(vb, o + 32, 1f); UxBin.PutF32(vb, o + 36, 0f); UxBin.PutF32(vb, o + 40, 0f);
                        }
                        groups.Add(new UxSurfaceGroup(gp.strip, vb)); gmats.Add(L.material);
                        verts += nv; tris += gp.loc.Length / 3;
                    }
                    byte[] surf = UxRmesh.WriteSurface(groups);
                    var (radius, bcn, be) = UxRmesh.Bounds(rp.ToArray());
                    byte[] mdl = UxRmesh.WriteModel(new UxPcModel(name, gmats, (float)radius, new[] { (float)bcn[0], (float)bcn[1], (float)bcn[2] }, new[] { (float)be[0], (float)be[1], (float)be[2] }, null, 0));
                    res.assets.Set(name, "surface", surf, "ux_ruts", L.material + " along the ride path, block " + kv.Key.bx + "," + kv.Key.bz);
                    res.assets.Set(name, "model", mdl, "ux_ruts", "rmesh.write_model (RT_Bump only)");
                    var el = proto.DeepCopy();
                    foreach (var at in el.attrs) if (at.name == "entityId") { var bb = new byte[4]; UxBin.PutU32(bb, 0, (uint)eid); at.raw = bb; at.str = null; }
                    var Pp = UxEntities.PropsOf(el);
                    foreach (string k in new[] { "Name", "Id", "Matrix", "ModelAsset", "SurfaceAsset", "MaterialList", "SortBias" })
                        if (!Pp.Has(k)) throw new UxException("--ruts bedford: the base bump entity has no " + k);
                    UxEntities.SetValue(Pp["Name"], name); UxEntities.SetValue(Pp["Id"], eid);
                    UxEntities.SetValue(Pp["Matrix"], new double[] { 1.0, 0, 0, 0, 0, 1.0, 0, 0, 0, 0, 1.0, 0, ox, y, oz, 1.0 });
                    UxEntities.SetValue(Pp["ModelAsset"], new JObj().Set("asset", name).Set("type", "model"));
                    UxEntities.SetValue(Pp["SurfaceAsset"], new JObj().Set("asset", name).Set("type", "surface"));
                    var ml = new List<object>(); foreach (string _ in gmats) ml.Add(new JObj().Set("asset", L.material).Set("type", "material"));
                    UxEntities.SetValue(Pp["MaterialList"], ml);
                    UxEntities.SetValue(Pp["SortBias"], L.sortBias);
                    res.elems.Add(el);
                    models.Add(new JObj().Set("name", name).Set("id", eid).Set("block", new List<object> { kv.Key.bx, kv.Key.bz }).Set("groups", (long)groups.Count).Set("surface_bytes", (long)surf.Length));
                    bytes += surf.Length; mi++; eid++;
                }
            }
            return new JObj().Set("material", L.material).Set("texture", L.texture).Set("sort_bias", L.sortBias).Set("ft_across", L.ftAcross).Set("ft_along", L.ftAlong)
                .Set("runs", (long)runs.Count).Set("quads", quads).Set("left_out_folded", flipped).Set("left_out_degenerate", degenerate).Set("models", (long)mi).Set("vertices", verts).Set("triangles", tris)
                .Set("surface_bytes", bytes).Set("model_list", models);
        }
        static void Add(SortedDictionary<(long, long), List<(Run, int, int)>> d, (long, long) k, (Run, int, int) v)
        {
            if (!d.TryGetValue(k, out var l)) d[k] = l = new List<(Run, int, int)>();
            l.Add(v);
        }
        static double Al(List<double> a, int i) => a[i];
        /// The +y component of (b - a) x (c - a) in the xz plane (positions as x, y, z triples).
        static double Up(List<double> p, int a, int b, int c)
        {
            double bx = p[3 * b] - p[3 * a], bz = p[3 * b + 2] - p[3 * a + 2], cx = p[3 * c] - p[3 * a], cz = p[3 * c + 2] - p[3 * a + 2];
            return bz * cx - bx * cz;
        }
    }
}
