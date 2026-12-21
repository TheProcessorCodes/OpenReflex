// MX vs ATV Untamed converter, nationals (DESIGN 24.17 / 24.21): the port of the Python reference converter's ux_ailimits.py, the race-line
// tuning of a national's Reflex tdf (UxBuildTrack.RaceLineTuning runs it after S8, in the builder's order):
//   ComputeV5 / Apply   --ai-limits auto (rule v5): take-off (ballistic) and corner AI speed limits per ride-path node, braking approaches
//                       (the lap circular), --ai-limits-override S:N0-N1=V (argv order, later wins, floored at V_FLOOR); written into node
//                       grid 29 in every class cell, only lowering
//   Window              --offtrack-window FT: global 36 (the off-track window) for vehicle classes 0 and 1
//   SteepNoRespawn      --steep-norespawn GRADE (--steep-norespawn-mode uphill | abs): grid 28 bit 0x2 on race nodes whose respawn points
//                       stand on a steeper grade along the node direction
//   FlagNodes           --norespawn-nodes S:N0-N1: grid 28 bit 0x2 on the listed nodes
//   FinishPull          --finish-respawn pull | pull-anchor: the steep nodes just before the finish node moved back onto the last launchable
//                       node, 0.75 ft apart (lengths 24 / 25 rewritten)
//   ShortcutMarkers     --shortcut-markers auto (--shortcut-min-gain): grid 28 bits 0x10000 (L) / 0x20000 (R) on the nodes a cut skips
// The heightfield is terrain/hf.npy as float64 (HfSampler: _hf_sampler's clamped bilinear, in its operation order). Number rules as in
// UxRaceNum: math.hypot (PyHypot) for the half widths, np.hypot (NpHypot) everywhere else, cumsum left to right, Python / numpy float `%`
// as fmod + the sign fix (FloorMod), round() correctly rounded (UxNp.PyRound), '%.1f' (UxRaceNum.PyFixed). math.atan / atan2 / sin / cos
// are Math.Atan / Atan2 / Sin / Cos: the platform's libm (the ucrt on Windows, as CPython there; UNTAMED_NATIONALS.md open question 8).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_ailimits.py (the v5 path).
    public static class UxAiLimits
    {
        public const string SCHEMA = "ux_ailimits/1";
        public const double G_FT = 32.174, VN_MAX = 26.0, AIR_MAX = 12.0, LAND_FRAC = 0.9, A_LAT = 60.0, CURVE_WIN = 20.0, FREE_FT_S = 100.0,
            BRAKE_FT_S2 = 30.0, MIN_APPROACH_FT = 40.0, MAX_APPROACH_FT = 160.0, V_FLOOR = 40.0, V_CEIL = 110.0, LIP_MIN_DROP = 3.0,
            STEEP_GRADE = 0.6, VN_MARGIN = 1.3, CLIMB_SKIP_FT = 28.0, WRAP_FLOOR = 60.0;
        public const double MARK_MIN_GAIN_FT = 100.0, MARK_INSET_FT = 8.0, MARK_GRADE_MAX = 0.7, PULL_STEP_FT = 0.75;
        public const uint MARK_L = 0x10000, MARK_R = 0x20000;

        // ================================================================================================ heightfield
        /// _hf_sampler(hf): hf a square float64 grid (row 0 = +z, column 0 = -x, 1 ft, centred) -> bilinear (x, z) -> y, clamped to the grid.
        public sealed class HfSampler
        {
            readonly double[] h; readonly int n;
            readonly double res;
            /// res: ft per sample (1; a free ride world 2, UxCommon.HfRes).
            public HfSampler(double[] h, int n, double res = 1.0)
            {
                UxBin.Require(n >= 2 && h.Length == n * n, "hf: not a square grid");
                this.h = h; this.n = n; this.res = res;
            }
            public double this[double x, double z]
            {
                get
                {
                    double c = x / res + n / 2.0 - 0.5, r = n / 2.0 - 0.5 - z / res;
                    int c0 = (int)UxNp.Clip(Math.Floor(c), 0, n - 2), r0 = (int)UxNp.Clip(Math.Floor(r), 0, n - 2);
                    double fc = UxNp.Clip(c - c0, 0, 1), fr = UxNp.Clip(r - r0, 0, 1);
                    int q = r0 * n + c0;
                    return (h[q] * (1 - fc) + h[q + 1] * fc) * (1 - fr) + (h[q + n] * (1 - fc) + h[q + n + 1] * fc) * fr;
                }
            }
        }

        // ================================================================================================ numbers
        /// Python / numpy float a % b: fmod, then b added when the signs differ; a zero takes b's sign.
        static double FloorMod(double a, double b)
        {
            double m = a % b;
            if (m != 0) { if ((b < 0) != (m < 0)) m += b; }
            else m = b < 0 ? -0.0 : 0.0;
            return m;
        }
        /// np.searchsorted(s, v) (side 'left'): the first index with s[i] >= v.
        static int SearchLeft(double[] s, double v)
        {
            int lo = 0, hi = s.Length;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (s[mid] < v) lo = mid + 1; else hi = mid; }
            return lo;
        }
        static string I(long v) => v.ToString(CultureInfo.InvariantCulture);
        static string F1(double v) => UxRaceNum.PyFixed(v, 1);

        // ================================================================================================ the ride path
        /// One ride_path() row: (section, node, centre xyz, edge22, edge23, dir or null).
        internal sealed class PathNode { public int s, n; public double[] c, l, r, dir; }

        /// ride_path(data): every node of the first chute section (kind bit 4) in file order, then the lap from the section the chute leads to,
        /// following the first next link (14) once round. Also the chute's node count.
        internal static List<PathNode> RidePath(List<UxTdfSection> secs, out int chuteN, (int s, int n)? lapStart = null)
        {
            var o = new List<PathNode>(); var seen = new HashSet<(int, int)>();
            PathNode Rec(int si, int ni)
            {
                var f = UxTdf07.NodeDict(secs[si].nodes[ni]);
                return new PathNode
                {
                    s = si, n = ni, c = UxTdf07.Vec3(UxTdf07.Field(f, 21)), l = UxTdf07.Vec3(UxTdf07.Field(f, 22)), r = UxTdf07.Vec3(UxTdf07.Field(f, 23)),
                    dir = f.TryGetValue(26, out var d) ? UxTdf07.Vec3(d) : null,
                };
            }
            int first = -1;
            for (int k = 0; k < secs.Count; k++) if ((UxTdf07.SectionKind(secs[k]) & 4) != 0) { first = k; break; }
            chuteN = 0;
            if (first < 0 && lapStart != null)
            {   // an event course (UxEvent: no start chute): the lap alone, from its start line G8's node round its first next links (chuteN 0)
                int si = lapStart.Value.s, ni = lapStart.Value.n;
                long tot = 2; foreach (var sc in secs) tot += sc.nodes.Count;
                for (long g = 0; g < tot; g++)
                {
                    if (si < 0 || si >= secs.Count || ni >= secs[si].nodes.Count || seen.Contains((si, ni))) break;
                    o.Add(Rec(si, ni)); seen.Add((si, ni));
                    ni++;
                    if (ni >= secs[si].nodes.Count)
                    {
                        var nx2 = UxTdf07.Links(secs[si], 14);
                        if (nx2.Count == 0) break;
                        si = checked((int)nx2[0]); ni = 0;
                    }
                }
                return o;
            }
            if (first < 0) return o;
            int ci = first;
            for (int ni = 0; ni < secs[ci].nodes.Count; ni++) { o.Add(Rec(ci, ni)); seen.Add((ci, ni)); }
            var nx = UxTdf07.Links(secs[ci], 14);
            int csi = nx.Count > 0 ? checked((int)nx[0]) : -1, cni = 0;
            long total = 2; foreach (var sc in secs) total += sc.nodes.Count;
            for (long g = 0; g < total; g++)
            {
                if (csi < 0 || seen.Contains((csi, cni))) break;
                o.Add(Rec(csi, cni)); seen.Add((csi, cni));
                cni++;
                if (cni >= secs[csi].nodes.Count)
                {
                    nx = UxTdf07.Links(secs[csi], 14);
                    if (nx.Count == 0) break;
                    csi = checked((int)nx[0]); cni = 0;
                }
            }
            chuteN = secs[first].nodes.Count;
            return o;
        }

        /// An event course's lap start for RidePath (UxEvent: no start chute): the node of its start line G8 (tdf global 8), or null.
        internal static (int s, int n)? EventLapStart(IList<UxTdfItem> glob)
        {
            var g8 = UxTdf07.First(glob, 8);
            if (g8 == null) return null;
            var L = UxTdf07.LineRec(g8);
            return ((int)L.a, (int)L.b);
        }

        /// _path_arrays(P): centres x / z, arc length s (np.hypot steps, cumsum), half width hw (0.5 * math.hypot of edge 22 - 23) and the
        /// heading hd (math.atan2 over the neighbours).
        internal sealed class PathArrays
        {
            public double[] cx, cz, s, hw, hd;
            public PathArrays(List<PathNode> P)
            {
                int N = P.Count;
                cx = new double[N]; cz = new double[N]; s = new double[N]; hw = new double[N]; hd = new double[N];
                for (int i = 0; i < N; i++) { cx[i] = P[i].c[0]; cz[i] = P[i].c[2]; }
                double acc = 0.0;
                for (int i = 0; i < N; i++)
                {
                    if (i > 0) acc += UxRaceNum.NpHypot(cx[i] - cx[i - 1], cz[i] - cz[i - 1]);
                    s[i] = acc;
                }
                for (int i = 0; i < N; i++) hw[i] = 0.5 * UxRaceNum.PyHypot(P[i].l[0] - P[i].r[0], P[i].l[2] - P[i].r[2]);
                for (int i = 0; i < N; i++)
                {
                    int a = Math.Max(i - 1, 0), b = Math.Min(i + 1, N - 1);
                    hd[i] = Math.Atan2(cz[b] - cz[a], cx[b] - cx[a]);
                }
            }
        }

        // ================================================================================================ take-offs
        const int ND = 599;                                  // np.arange(1.0, 600.0, 1.0)
        const int NV = 111;                                  // np.arange(30.0, 141.0, 1.0)

        /// One speed's result of takeoff_limit (the record's values before rounding).
        struct Shot { public double v; public bool ok, landed; public double land, vn, lateral, halfw, air; }
        static JObj ShotRec(Shot r)
        {
            if (!r.landed) return new JObj().Set("v", r.v).Set("land_ft", null).Set("vn", null).Set("reason", "no landing within 600 ft");
            return new JObj().Set("v", r.v).Set("land_ft", r.land).Set("vn", UxNp.PyRound(r.vn, 1)).Set("lateral", UxNp.PyRound(r.lateral, 1))
                .Set("halfw", UxNp.PyRound(r.halfw, 1)).Set("air", UxNp.PyRound(r.air, 1));
        }

        /// takeoff_limit(C, s, hw, i, H, vn_max, chute_n, air_max, rule='v5', ahead, vn_margin): the highest speed (ft/s; null = no limit up to
        /// 140) for a take-off at path node i, and its record {last_ok, first_fail}.
        static double? TakeoffLimit(PathArrays A, int i, HfSampler H, double vnMax, double airMax, int[] ahead, double vnMargin, out JObj rec,
            double[] Xb, double[] Zb, double[] Gb)
        {
            rec = null;
            int N = A.cx.Length;
            double x0 = A.cx[i], z0 = A.cz[i];
            int j = i + 1 < N ? i + 1 : i, ib = Math.Max(i - 1, 0);
            double u0 = A.cx[j] - A.cx[ib], u1 = A.cz[j] - A.cz[ib];
            double nu = UxRaceNum.NpHypot(u0, u1);
            if (nu < 1e-6) return null;
            u0 /= nu; u1 /= nu;
            double g0 = H[x0, z0];
            double gb = H[x0 - 8 * u0, z0 - 8 * u1];
            double tan_t = (g0 - gb) / 8.0;
            double th = Math.Atan(tan_t);
            for (int k = 0; k < ND; k++) { double d = k + 1; Xb[k] = x0 + d * u0; Zb[k] = z0 + d * u1; Gb[k] = H[Xb[k], Zb[k]]; }
            // only where the ground falls away from the tangent (a lip / crest)
            if ((g0 + tan_t * 20.0) - Gb[19] < LIP_MIN_DROP) return null;
            double cth = Math.Cos(th), sth = Math.Sin(th), halfG = 0.5 * G_FT, lim = vnMax * vnMargin;
            var res = new Shot[NV];
            for (int q = 0; q < NV; q++)
            {
                double v = 30.0 + q;
                double vx = v * cth, vs = v * sth;
                int hit = -1; double air = double.NegativeInfinity, tk = 0;
                for (int k = 0; k < ND; k++)
                {
                    double d = k + 1, t = d / vx;
                    double y = (g0 + vs * t) - halfG * t * t;
                    double a = y - Gb[k];
                    if (a > air) air = a;
                    if (y <= Gb[k] && d > 2.0) { hit = k; tk = t; break; }
                }
                if (hit < 0) { res[q] = new Shot { v = v, ok = false, landed = false }; continue; }
                {
                    int k = hit;
                    double vy = vs - G_FT * tk;
                    int kk = Math.Min(k + 2, ND - 1), kb = Math.Max(k - 2, 0);
                    double phi = Math.Atan((Gb[kk] - Gb[kb]) / Math.Max((double)(kk - kb), 1e-6));
                    double vn = -(vy * Math.Cos(phi) - vx * Math.Sin(phi));
                    // np.argmin over the path (inf off `ahead`): the first index of the least distance; `ahead` is in index order
                    int m = -1; double dm = double.PositiveInfinity;
                    foreach (int a in ahead)
                    {
                        double dd = UxRaceNum.NpHypot(A.cx[a] - Xb[k], A.cz[a] - Zb[k]);
                        if (m < 0 || dd < dm) { m = a; dm = dd; }
                    }
                    bool ok = vn <= lim && dm <= LAND_FRAC * A.hw[m] && air <= airMax;
                    res[q] = new Shot { v = v, ok = ok, landed = true, land = k + 1, vn = vn, lateral = dm, halfw = A.hw[m], air = air };
                }
            }
            // the limit is the highest safe speed: scanning down from 140 ft/s, the first speed whose landing is safe (no safe speed at all
            // -> no limit)
            if (res[NV - 1].ok) return null;
            int top = -1;
            for (int q = 0; q < NV; q++) if (res[q].ok) top = q;
            if (top < 0) return null;
            rec = new JObj().Set("last_ok", ShotRec(res[top])).Set("first_fail", ShotRec(res[top + 1]));
            return res[top].v;
        }

        // ================================================================================================ limits
        /// compute(..., rule='v5') = compute_v5(data, hf, scale, overrides, a_lat, vn_max, vn_margin): the limits {(section, node): (v, why)} in
        /// ride-path order (then the overrides: an existing key keeps its place) and the report.
        public static UxOrdered<(int s, int n), (double v, string why)> ComputeV5(byte[] data, HfSampler H, double scale, IList<string> overrides,
            double? aLat, double? vnMax, double? vnMargin, out JObj rep, bool eventLap = false)
        {
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            var P = RidePath(secs, out int chuteN, eventLap ? EventLapStart(glob) : null);      // (eventLap: an event course, the lap from G8 without a chute)
            UxBin.Require(P.Count > 0 && (chuteN > 0 || eventLap) && chuteN < P.Count, "ux_ailimits: the tdf has no chute and lap");
            var A = new PathArrays(P);
            int N = P.Count;
            double vn = (vnMax ?? VN_MAX) * scale, al = (aLat ?? A_LAT) * scale, margin = vnMargin ?? VN_MARGIN;
            var lap = new int[N - chuteN]; for (int k = 0; k < lap.Length; k++) lap[k] = chuteN + k;
            int nl = lap.Length;
            double[] s = A.s;
            var s_lap = new double[nl]; for (int k = 0; k < nl; k++) s_lap[k] = s[chuteN + k] - s[chuteN];
            double close = UxRaceNum.NpHypot(A.cx[N - 1] - A.cx[chuteN], A.cz[N - 1] - A.cz[chuteN]);
            double L = s_lap[nl - 1] + close;
            var want = new double[N]; for (int k = 0; k < N; k++) want[k] = double.PositiveInfinity;
            var why = new string[N]; for (int k = 0; k < N; k++) why[k] = "";

            void Put(int j, double v, string w) { if (v < want[j]) { want[j] = v; why[j] = w; } }
            void Approach(int i, double v, string w)
            {
                double app = Math.Min(Math.Max((FREE_FT_S * FREE_FT_S - v * v) / (2 * BRAKE_FT_S2), MIN_APPROACH_FT), MAX_APPROACH_FT);
                if (i < chuteN)
                {   // a chute node: back along the chute only
                    for (int j = i; j >= 0; j--) { if (s[i] - s[j] > app) break; Put(j, v, w); }
                    return;
                }
                int li = i - chuteN;
                for (int back = 0; back < nl; back++)
                {   // back round the lap (circular)
                    int j = (int)UxNp.Mod(li - back, nl);
                    double dist = FloorMod(s_lap[li] - s_lap[j], L);
                    if (back != 0 && dist > app) break;
                    if (back != 0 && j > li) Put(lap[j], Math.Max(v, WRAP_FLOOR), w + " (wrapped)");     // wrapped past the lap's first node
                    else Put(lap[j], v, w);
                }
                if (s_lap[li] < app)
                {   // lap 1: the chute before the lap's first node
                    double rem = app - s_lap[li];
                    for (int j = chuteN - 1; j >= 0; j--) { if (s[chuteN] - s[j] > rem) break; Put(j, v, w); }
                }
            }
            // circular headings on the lap
            var hdc = (double[])A.hd.Clone();
            for (int li = 0; li < nl; li++)
            {
                int a_ = lap[(int)UxNp.Mod(li - 1, nl)], b_ = lap[(li + 1) % nl];
                hdc[lap[li]] = Math.Atan2(A.cz[b_] - A.cz[a_], A.cx[b_] - A.cx[a_]);
            }
            int[] AheadOf(int i)
            {
                var o = new List<int>();
                if (i < chuteN) { for (int j = i; j < N; j++) if (s[j] - s[i] <= 700.0) o.Add(j); }
                else { int li = i - chuteN; for (int j = 0; j < nl; j++) if (FloorMod(s_lap[j] - s_lap[li], L) <= 700.0) o.Add(lap[j]); }
                return o.ToArray();
            }
            var lips = new List<object>();
            double[] Xb = new double[ND], Zb = new double[ND], Gb = new double[ND];
            for (int i = 0; i < N; i++)
            {
                int j = i;
                while (j > 0 && s[i] - s[j] < 30.0) j--;
                double rise30 = H[A.cx[i], A.cz[i]] - H[A.cx[j], A.cz[j]];
                if (rise30 > CLIMB_SKIP_FT)
                {
                    lips.Add(new JObj().Set("section", (long)P[i].s).Set("node", (long)P[i].n).Set("limit", null).Set("reason", "climb lip: " + F1(rise30) + " ft rise in 30 ft"));
                    continue;
                }
                double? v = TakeoffLimit(A, i, H, vn, AIR_MAX * scale, AheadOf(i), margin, out JObj rec, Xb, Zb, Gb);
                if (v != null)
                {
                    var lr = new JObj().Set("section", (long)P[i].s).Set("node", (long)P[i].n).Set("limit", v.Value);
                    if (rec != null) foreach (var kv in rec.items) lr.Set(kv.Key, kv.Value);
                    lips.Add(lr);
                    Approach(i, v.Value, "take-off S" + I(P[i].s) + " n" + I(P[i].n));
                }
            }
            long corners = 0;
            for (int i = 0; i < N; i++)
            {
                double dh, arc;
                if (i < chuteN)
                {
                    int lo = Math.Max(SearchLeft(s, s[i] - CURVE_WIN), 0), hi = Math.Min(SearchLeft(s, s[i] + CURVE_WIN), N - 1);
                    if (hi - lo < 2 || s[hi] - s[lo] < 1.0) continue;
                    dh = FloorMod(A.hd[hi] - A.hd[lo] + Math.PI, 2 * Math.PI) - Math.PI;
                    arc = s[hi] - s[lo];
                }
                else
                {   // circular window on the lap
                    int li = i - chuteN, a = li, b = li;
                    while (FloorMod(s_lap[li] - s_lap[(int)UxNp.Mod(a - 1, nl)], L) < CURVE_WIN && (li - a) < nl - 2) a--;
                    while (FloorMod(s_lap[(int)UxNp.Mod(b + 1, nl)] - s_lap[li], L) < CURVE_WIN && (b - li) < nl - 2) b++;
                    int ia = lap[(int)UxNp.Mod(a, nl)], ib = lap[(int)UxNp.Mod(b, nl)];
                    arc = FloorMod(s_lap[(int)UxNp.Mod(b, nl)] - s_lap[(int)UxNp.Mod(a, nl)], L);
                    if (b - a < 2 || arc < 1.0) continue;
                    dh = FloorMod(hdc[ib] - hdc[ia] + Math.PI, 2 * Math.PI) - Math.PI;
                }
                double kappa = Math.Abs(dh) / arc;
                if (kappa < 1e-4) continue;
                double v = Math.Sqrt(al / kappa);
                if (v >= V_CEIL) continue;
                corners++;
                Approach(i, v, "corner S" + I(P[i].s) + " n" + I(P[i].n) + " R " + UxRaceNum.PyFixed(1 / kappa, 0));
            }
            var o_ = new UxOrdered<(int s, int n), (double v, string why)>();
            for (int i = 0; i < N; i++)
            {
                double v = want[i];
                if (!UxNp.Finite(v) || v >= V_CEIL) continue;
                o_[(P[i].s, P[i].n)] = (UxNp.PyRound(V_FLOOR > v ? V_FLOOR : v, 1), why[i]);
            }
            var ov = new List<object>();
            foreach (string spec in overrides ?? new string[0])
            {
                ov.Add(spec);
                ParseOverride(spec, out int si, out int n0, out int n1, out double val);
                for (int ni = n0; ni <= n1; ni++) o_[(si, ni)] = (V_FLOOR > val ? V_FLOOR : val, "override " + spec);
            }
            rep = new JObj().Set("schema", SCHEMA).Set("rule", "v5").Set("scale", scale).Set("vn_max", vn).Set("vn_margin", margin).Set("wrap_floor", WRAP_FLOOR)
                .Set("climb_skip_ft", CLIMB_SKIP_FT).Set("a_lat", al).Set("land_frac", LAND_FRAC).Set("v_floor", V_FLOOR).Set("v_ceil", V_CEIL)
                .Set("path_nodes", (long)N).Set("chute_nodes", (long)chuteN).Set("lap_ft", UxNp.PyRound(L, 1)).Set("takeoffs", lips).Set("corners", corners)
                .Set("overrides", ov);
            return o_;
        }

        /// compute_v5 for a waypoint race (phase W, wp-pilot): its tdf is no lap but unlinked pieces (chains of sections through next links)
        /// that the AI rides between its gates. Every chain from a section without a previous link (then any section not reached yet) is an
        /// open path ridden in its node order, and gets the v5 rule as a national's start chute does: take-off limits from the ground ahead
        /// (TakeoffLimit, the landing on the chain ahead), corner limits from the heading change over the curve window, each approached back
        /// along the chain only. A node on several chains keeps the lowest limit. Same constants as ComputeV5.
        public static UxOrdered<(int s, int n), (double v, string why)> ComputeV5Pieces(byte[] data, HfSampler H, double scale, double? aLat, double? vnMax,
            double? vnMargin, out JObj rep)
        {
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out _, out var secs);
            double vn = (vnMax ?? VN_MAX) * scale, al = (aLat ?? A_LAT) * scale, margin = vnMargin ?? VN_MARGIN;
            var best = new Dictionary<(int s, int n), (double v, string why)>();
            var order = new List<(int s, int n)>();
            var covered = new HashSet<int>();
            var heads = new List<int>();
            for (int k = 0; k < secs.Count; k++) if (UxTdf07.Links(secs[k], 16).Count == 0) heads.Add(k);
            for (int k = 0; k < secs.Count; k++) heads.Add(k);      // (then every section a chain did not reach: a cycle)
            var lips = new List<object>(); long corners = 0, chains = 0, nodesN = 0;
            double[] Xb = new double[ND], Zb = new double[ND], Gb = new double[ND];
            foreach (int h in heads)
            {
                if (covered.Contains(h)) continue;
                var P = new List<PathNode>(); var seenS = new HashSet<int>();
                for (int si = h; si >= 0 && si < secs.Count && seenS.Add(si);)
                {
                    covered.Add(si);
                    for (int ni = 0; ni < secs[si].nodes.Count; ni++)
                    {
                        var f = UxTdf07.NodeDict(secs[si].nodes[ni]);
                        P.Add(new PathNode { s = si, n = ni, c = UxTdf07.Vec3(UxTdf07.Field(f, 21)), l = UxTdf07.Vec3(UxTdf07.Field(f, 22)), r = UxTdf07.Vec3(UxTdf07.Field(f, 23)),
                            dir = f.TryGetValue(26, out var d) ? UxTdf07.Vec3(d) : null });
                    }
                    var nx = UxTdf07.Links(secs[si], 14);
                    si = nx.Count > 0 ? checked((int)nx[0]) : -1;
                }
                int N = P.Count;
                if (N < 3) continue;
                chains++; nodesN += N;
                var A = new PathArrays(P); double[] s = A.s;
                var want = new double[N]; var why = new string[N];
                for (int k = 0; k < N; k++) { want[k] = double.PositiveInfinity; why[k] = ""; }
                void Put(int j, double v, string w) { if (v < want[j]) { want[j] = v; why[j] = w; } }
                void Approach(int i, double v, string w)
                {
                    double app = Math.Min(Math.Max((FREE_FT_S * FREE_FT_S - v * v) / (2 * BRAKE_FT_S2), MIN_APPROACH_FT), MAX_APPROACH_FT);
                    for (int j = i; j >= 0; j--) { if (s[i] - s[j] > app) break; Put(j, v, w); }
                }
                for (int i = 0; i < N; i++)
                {
                    int j = i;
                    while (j > 0 && s[i] - s[j] < 30.0) j--;
                    double rise30 = H[A.cx[i], A.cz[i]] - H[A.cx[j], A.cz[j]];
                    if (rise30 > CLIMB_SKIP_FT) continue;
                    var ahead = new List<int>(); for (int q = i; q < N; q++) if (s[q] - s[i] <= 700.0) ahead.Add(q);
                    double? v = TakeoffLimit(A, i, H, vn, AIR_MAX * scale, ahead.ToArray(), margin, out JObj rec, Xb, Zb, Gb);
                    if (v == null) continue;
                    var lr = new JObj().Set("section", (long)P[i].s).Set("node", (long)P[i].n).Set("limit", v.Value);
                    if (rec != null) foreach (var kv in rec.items) lr.Set(kv.Key, kv.Value);
                    lips.Add(lr);
                    Approach(i, v.Value, "take-off S" + I(P[i].s) + " n" + I(P[i].n));
                }
                for (int i = 0; i < N; i++)
                {
                    int lo = Math.Max(SearchLeft(s, s[i] - CURVE_WIN), 0), hi = Math.Min(SearchLeft(s, s[i] + CURVE_WIN), N - 1);
                    if (hi - lo < 2 || s[hi] - s[lo] < 1.0) continue;
                    double dh = FloorMod(A.hd[hi] - A.hd[lo] + Math.PI, 2 * Math.PI) - Math.PI, arc = s[hi] - s[lo];
                    double kappa = Math.Abs(dh) / arc;
                    if (kappa < 1e-4) continue;
                    double v = Math.Sqrt(al / kappa);
                    if (v >= V_CEIL) continue;
                    corners++;
                    Approach(i, v, "corner S" + I(P[i].s) + " n" + I(P[i].n) + " R " + UxRaceNum.PyFixed(1 / kappa, 0));
                }
                for (int i = 0; i < N; i++)
                {
                    if (!UxNp.Finite(want[i]) || want[i] >= V_CEIL) continue;
                    var key = (P[i].s, P[i].n);
                    if (!best.TryGetValue(key, out var old)) { best[key] = (want[i], why[i]); order.Add(key); }
                    else if (want[i] < old.v) best[key] = (want[i], why[i]);
                }
            }
            var o_ = new UxOrdered<(int s, int n), (double v, string why)>();
            foreach (var key in order) { var b = best[key]; o_[key] = (UxNp.PyRound(V_FLOOR > b.v ? V_FLOOR : b.v, 1), b.why); }
            rep = new JObj().Set("schema", SCHEMA).Set("rule", "v5 pieces (a waypoint race: every chain of pieces an open path, as a chute)").Set("scale", scale).Set("vn_max", vn)
                .Set("vn_margin", margin).Set("climb_skip_ft", CLIMB_SKIP_FT).Set("a_lat", al).Set("land_frac", LAND_FRAC).Set("v_floor", V_FLOOR).Set("v_ceil", V_CEIL)
                .Set("chains", chains).Set("path_nodes", nodesN).Set("takeoffs", lips).Set("corners", corners);
            return o_;
        }

        /// 'S:N0-N1=V' (or 'S:N=V').
        static void ParseOverride(string spec, out int si, out int n0, out int n1, out double val)
        {
            string[] wv = spec.Split('=');
            if (wv.Length != 2) throw new UxException("--ai-limits-override '" + spec + "': want S:N0-N1=V");
            val = UxJson.ParseDouble(wv[1].Trim());
            ParseNodes(wv[0], out si, out n0, out n1, "--ai-limits-override");
        }
        /// 'S:N0-N1' (or 'S:N').
        static void ParseNodes(string spec, out int si, out int n0, out int n1, string what)
        {
            string[] sr = spec.Split(':');
            if (sr.Length != 2) throw new UxException(what + " '" + spec + "': want S:N0-N1");
            si = int.Parse(sr[0].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            string rng = sr[1];
            if (rng.IndexOf('-') >= 0)
            {
                string[] r = rng.Split('-');
                if (r.Length != 2) throw new UxException(what + " '" + spec + "': want S:N0-N1");
                n0 = int.Parse(r[0].Trim(), CultureInfo.InvariantCulture); n1 = int.Parse(r[1].Trim(), CultureInfo.InvariantCulture);
            }
            else n0 = n1 = int.Parse(rng.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        static List<UxTdfItem> NodeAt(List<UxTdfSection> secs, int si, int ni, string what)
        {
            if (si < 0 || si >= secs.Count || ni < 0 || ni >= secs[si].nodes.Count) throw new UxException(what + ": no node S" + I(si) + " n" + I(ni) + " in the tdf");
            return secs[si].nodes[ni];
        }
        static byte[] Rejoin(UxTdfSplit sp, List<UxTdfItem> glob, List<UxTdfSection> secs, int size, string what)
        {
            byte[] o = UxTdf07.Join(sp.hdr, sp.path, UxTdf07.Flatten(glob, secs), sp.Reflex);
            if (o.Length != size) throw new UxException(what + " changed the tdf size");
            return o;
        }

        /// apply(data, limits): every cell of grid 29 of each listed node lowered to the limit (a cell < 0, none, takes it). The changes
        /// [{section, node, before, after, why}] (before / after: class 2's cell, or the first, round(x, 2)).
        public static byte[] Apply(byte[] data, UxOrdered<(int s, int n), (double v, string why)> limits, out List<JObj> changes)
        {
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            changes = new List<JObj>();
            foreach (var kv in limits)
            {
                var nd = NodeAt(secs, kv.Key.s, kv.Key.n, "ux_ailimits.apply");
                double v = kv.Value.v;
                for (int j = 0; j < nd.Count; j++)
                {
                    var it = nd[j];
                    if (it.id != 29) continue;
                    int cnt = checked((int)UxBin.U32BE(it.raw, 0)), el = checked((int)UxBin.U32BE(it.raw, 4)), m = cnt * el;
                    var vals = new double[m]; var nw = new double[m]; bool diff = false;
                    for (int q = 0; q < m; q++)
                    {
                        double x = UxBin.F32BE(it.raw, 8 + 4 * q);
                        vals[q] = x;
                        nw[q] = x >= 0 ? (v < x ? v : x) : v;
                        if (nw[q] != x) diff = true;
                    }
                    if (!diff) continue;
                    var raw = (byte[])it.raw.Clone();
                    for (int q = 0; q < m; q++) UxBin.PutF32(raw, 8 + 4 * q, (float)nw[q], true);
                    nd[j] = new UxTdfItem(it.id, it.size, raw);
                    changes.Add(new JObj().Set("section", (long)kv.Key.s).Set("node", (long)kv.Key.n).Set("before", UxNp.PyRound(m > 2 ? vals[2] : vals[0], 2))
                        .Set("after", UxNp.PyRound(m > 2 ? nw[2] : nw[0], 2)).Set("why", kv.Value.why));
                }
            }
            if (changes.Count == 0) return data;
            return Rejoin(sp, glob, secs, data.Length, "ux_ailimits.apply");
        }

        // ================================================================================================ window
        /// window(data, ft, classes=(0, 1)): global 36 (count + f32 per class) set to ft for the classes. before / after: the values.
        public static byte[] Window(byte[] data, double ft, out List<object> before, out List<object> after, int[] classes = null)
        {
            classes = classes ?? new[] { 0, 1 };
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            for (int j = 0; j < glob.Count; j++)
            {
                var it = glob[j];
                if (it.id != 36) continue;
                int n = checked((int)UxBin.U32BE(it.raw, 0));
                before = new List<object>(); after = new List<object>(); bool diff = false;
                var nw = new double[n];
                for (int k = 0; k < n; k++)
                {
                    double x = UxBin.F32BE(it.raw, 4 + 4 * k);
                    nw[k] = Array.IndexOf(classes, k) >= 0 ? ft : x;
                    if (nw[k] != x) diff = true;
                    before.Add(x); after.Add(nw[k]);
                }
                if (!diff) return data;
                var raw = (byte[])it.raw.Clone();
                for (int k = 0; k < n; k++) UxBin.PutF32(raw, 4 + 4 * k, (float)nw[k], true);
                glob[j] = new UxTdfItem(it.id, it.size, raw);
                return Rejoin(sp, glob, secs, data.Length, "window");
            }
            throw new UxException("tdf has no global 36");
        }

        // ================================================================================================ respawn points
        /// respawn_points(c, l, r): the centre +- half the half width along the l -> r axis (xz).
        static void RespawnPoints(double[] c, double[] l, double[] r, double[] q)
        {
            double a0 = r[0] - l[0], a1 = r[2] - l[2];
            double an = Math.Max(UxRaceNum.NpHypot(a0, a1), 1e-12);
            a0 /= an; a1 /= an;
            for (int k = 0; k < 2; k++)
            {
                double[] e = k == 0 ? l : r; double sg = k == 0 ? -1.0 : 1.0;
                double m = sg * 0.5 * UxRaceNum.NpHypot(e[0] - c[0], e[2] - c[2]);
                q[2 * k] = c[0] + m * a0; q[2 * k + 1] = c[2] + m * a1;
            }
        }
        /// node_grade_signed(H, q, dirv, half=4) (signed: rising ahead > 0); node_grade: its absolute value.
        static double NodeGrade(HfSampler H, double qx, double qz, double[] dirv, bool signed, double half = 4.0)
        {
            double d0 = dirv[0], d1 = dirv[2];
            double dn = Math.Max(UxRaceNum.NpHypot(d0, d1), 1e-12);
            d0 /= dn; d1 /= dn;
            double a = H[qx - half * d0, qz - half * d1], b = H[qx + half * d0, qz + half * d1];
            return signed ? (b - a) / (2 * half) : Math.Abs(b - a) / (2 * half);
        }
        /// race_section_ids(secs): the chutes (kind & 4) and the sections their next links reach, in that order.
        /// allWhenNoChute (courses-b: an event course, SteepNoRespawn eventLap): a tdf without a kind-4 chute takes every section.
        /// all (phase W: a waypoint race's unlinked pieces are all ridden): every section, the chutes first.
        static List<int> RaceSectionIds(List<UxTdfSection> secs, bool allWhenNoChute = false, bool all = false)
        {
            var nexts = new List<List<uint>>(); foreach (var sc in secs) nexts.Add(UxTdf07.Links(sc, 14));
            var race = new List<int>(); var todo = new List<int>();
            for (int k = 0; k < secs.Count; k++) if ((UxTdf07.SectionKind(secs[k]) & 4) != 0) todo.Add(k);
            if (allWhenNoChute && todo.Count == 0 || all) for (int k = 0; k < secs.Count; k++) todo.Add(k);
            while (todo.Count > 0)
            {
                int k = todo[0]; todo.RemoveAt(0);
                if (race.Contains(k)) continue;
                race.Add(k);
                foreach (uint x in nexts[k]) if (x < secs.Count && !race.Contains((int)x)) todo.Add((int)x);
            }
            return race;
        }
        /// grid 28 of the node with `bits` ORed (and the others cleared by `clear`) in every cell; whether a cell changed (per item).
        static List<bool> OrGrid28(List<UxTdfItem> nd, uint bits, uint clear = 0)
        {
            var o = new List<bool>();
            for (int j = 0; j < nd.Count; j++)
            {
                var it = nd[j];
                if (it.id != 28) continue;
                int rows = checked((int)UxBin.U32BE(it.raw, 0)), cols = checked((int)UxBin.U32BE(it.raw, 4)), m = rows * cols;
                var raw = (byte[])it.raw.Clone(); bool diff = false;
                for (int q = 0; q < m; q++)
                {
                    uint w = UxBin.U32BE(raw, 8 + 4 * q), nw = (w | bits) & ~clear;
                    if (nw != w) { diff = true; UxBin.PutU32(raw, 8 + 4 * q, nw, true); }
                }
                if (diff || clear != 0) nd[j] = new UxTdfItem(it.id, it.size, raw);
                o.Add(diff);
            }
            return o;
        }

        /// steep_norespawn(data, hf, grade, mode): 0x2 ORed into grid 28 of the race nodes (with 28 and 26) whose respawn point(s) stand on a
        /// grade > `grade` along the node direction (mode 'uphill': signed, only ground rising ahead; 'abs': either way). The records
        /// [{section, node, grade [round(g, 3), ...], changed}].
        public static byte[] SteepNoRespawn(byte[] data, HfSampler H, double grade, string mode, out List<JObj> recs, bool eventLap = false, bool allSections = false)
        {
            bool signed = mode == "uphill";
            if (!signed && mode != "abs") throw new UxException("--steep-norespawn-mode '" + mode + "' (abs | uphill)");
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            recs = new List<JObj>(); bool any = false;
            var q = new double[4];
            foreach (int si in RaceSectionIds(secs, eventLap, allSections))
                for (int ni = 0; ni < secs[si].nodes.Count; ni++)
                {
                    var nd = secs[si].nodes[ni];
                    var f = UxTdf07.NodeDict(nd);
                    if (!f.ContainsKey(28) || !f.ContainsKey(26)) continue;
                    double[] c = UxTdf07.Vec3(UxTdf07.Field(f, 21)), l = UxTdf07.Vec3(UxTdf07.Field(f, 22)), r = UxTdf07.Vec3(UxTdf07.Field(f, 23)), dv = UxTdf07.Vec3(f[26]);
                    RespawnPoints(c, l, r, q);
                    double g0 = NodeGrade(H, q[0], q[1], dv, signed), g1 = NodeGrade(H, q[2], q[3], dv, signed);
                    if ((g1 > g0 ? g1 : g0) <= grade) continue;
                    var gl = new List<object> { UxNp.PyRound(g0, 3), UxNp.PyRound(g1, 3) };
                    foreach (bool ch in OrGrid28(nd, 0x2))
                    {
                        any |= ch;
                        recs.Add(new JObj().Set("section", (long)si).Set("node", (long)ni).Set("grade", gl).Set("changed", ch));
                    }
                }
            if (!any) return data;
            return Rejoin(sp, glob, secs, data.Length, "steep_norespawn");
        }

        /// flag_nodes(data, specs): 0x2 (no respawn) ORed into grid 28 of the listed nodes ('S:N0-N1'). The records [{section, node, spec, changed}].
        public static byte[] FlagNodes(byte[] data, IList<string> specs, out List<JObj> recs)
        {
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            recs = new List<JObj>(); bool any = false;
            foreach (string spec in specs)
            {
                ParseNodes(spec, out int si, out int n0, out int n1, "--norespawn-nodes");
                for (int ni = n0; ni <= n1; ni++)
                    foreach (bool ch in OrGrid28(NodeAt(secs, si, ni, "--norespawn-nodes"), 0x2))
                    {
                        any |= ch;
                        recs.Add(new JObj().Set("section", (long)si).Set("node", (long)ni).Set("spec", spec).Set("changed", ch));
                    }
            }
            if (!any) return data;
            return Rejoin(sp, glob, secs, data.Length, "flag_nodes");
        }

        // ================================================================================================ finish-face respawn pull
        /// finish_pull(data, hf, grade, edges): the nodes just before the finish node (global 9's a / b) whose respawn points stand on a signed
        /// uphill grade > `grade` are moved (centre 21, edges 22 / 23 / 44 / 45) back onto the last launchable node before them (the anchor),
        /// PULL_STEP_FT apart along its direction; their no-respawn bit is cleared; tag 24 of the anchor and the moved nodes and tag 25 of every
        /// node whose path to the finish runs through them are rewritten. edges 'anchor' (--finish-respawn pull-anchor): the moved nodes' edges are
        /// the anchor's, moved with the centre. The record {finish_node, anchor, moved [{node, moved_ft}], length_delta_ft, tag25_shifted, step_ft,
        /// grade(, edges)}, or {moved: [], reason} when nothing is steep.
        /// runupFt > 0 (--finish-respawn-runup FT, fix-pinelakes; 0 = off for every existing row, bytes unchanged): the anchor is taken further
        /// back, the last node at least FT along the centre line before the first steep node, and the nodes between it and the steep run are
        /// moved with them, so a rider reset on the climb restarts with a run-up instead of at its foot (pinelakes-opx: a 31-36 degree ramp up
        /// to the finish line that the slower machines cannot climb from a standstill). The record gains runup_ft / runup_measured_ft.
        public static byte[] FinishPull(byte[] data, HfSampler H, double grade, string edges, out JObj rec, double runupFt = 0)
        {
            bool anchorEdges = edges == "anchor";
            if (!anchorEdges && edges != "own") throw new UxException("finish_pull edges '" + edges + "' (own | anchor)");
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            var fin = UxTdf07.LineRec(UxTdf07.First(glob, 9) ?? throw new UxException("tdf: no finish line (global 9)"));
            int sa = checked((int)fin.a), na = checked((int)fin.b);
            UxBin.Require(sa < secs.Count && na < secs[sa].nodes.Count, "tdf: the finish line's node is not in the tdf");
            var nodes = secs[sa].nodes;
            var q = new double[4];
            bool Steep(int ni)
            {
                var f = UxTdf07.NodeDict(nodes[ni]);
                double[] c = UxTdf07.Vec3(UxTdf07.Field(f, 21)), l = UxTdf07.Vec3(UxTdf07.Field(f, 22)), r = UxTdf07.Vec3(UxTdf07.Field(f, 23)), dv = UxTdf07.Vec3(UxTdf07.Field(f, 26));
                RespawnPoints(c, l, r, q);
                double g0 = NodeGrade(H, q[0], q[1], dv, true), g1 = NodeGrade(H, q[2], q[3], dv, true);
                return (g1 > g0 ? g1 : g0) > grade;
            }
            var run = new List<int>();
            int k = na - 1;
            while (k > 0 && Steep(k)) { run.Insert(0, k); k--; }
            if (run.Count == 0)
            {
                rec = new JObj().Set("moved", new List<object>()).Set("reason", "no steep node before the finish node");
                return data;
            }
            double runupMeasured = -1;
            if (runupFt > 0)
            {   // walk back along the centre line from the first steep node until the run-up is long enough (or the section begins)
                double[] Cen(int ni) => UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(nodes[ni]), 21));
                double acc0 = 0;
                double[] prev = Cen(run[0]);
                while (true)
                {
                    double[] ck = Cen(k);
                    acc0 += UxRaceNum.NpHypot(prev[0] - ck[0], prev[2] - ck[2]);
                    prev = ck;
                    if (acc0 >= runupFt || k == 0) break;
                    run.Insert(0, k); k--;
                }
                runupMeasured = acc0;
            }
            int anchor = k;
            var fa = UxTdf07.NodeDict(nodes[anchor]);
            var ca = UxTdf07.Vec3(UxTdf07.Field(fa, 21)); var dv0 = UxTdf07.Vec3(UxTdf07.Field(fa, 26)); dv0[1] = 0.0;
            double dl = Math.Max(UxRaceNum.Norm3(dv0[0], dv0[1], dv0[2]), 1e-9);             // np.linalg.norm: sqrt(ddot)
            for (int c = 0; c < 3; c++) dv0[c] /= dl;
            double old25Anchor = UxTdf07.F32(UxTdf07.Field(fa, 25));
            var moved = new List<object>();
            for (int jj = 0; jj < run.Count; jj++)
            {
                int j = jj + 1, ni = run[jj];
                var nd = nodes[ni];
                var cOwn = UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(nd), 21));
                var off = new double[3];
                for (int c = 0; c < 3; c++) off[c] = ca[c] + dv0[c] * PULL_STEP_FT * j - cOwn[c];
                off[1] = 0.0;
                if (anchorEdges)
                    for (int jx = 0; jx < nd.Count; jx++)
                    {
                        var it = nd[jx];
                        if (!(it.id == 22 || it.id == 23 || it.id == 44 || it.id == 45) || !fa.ContainsKey(it.id)) continue;
                        var e = UxTdf07.Vec3(fa[it.id]);
                        nd[jx] = new UxTdfItem(it.id, it.size, Vec3Raw(e[0] - ca[0] + cOwn[0] + off[0], e[1] - ca[1] + cOwn[1] + off[1], e[2] - ca[2] + cOwn[2] + off[2]));
                    }
                for (int jx = 0; jx < nd.Count; jx++)
                {
                    var it = nd[jx];
                    bool edge = it.id == 22 || it.id == 23 || it.id == 44 || it.id == 45;
                    if (it.id == 21 || edge && (!anchorEdges || !fa.ContainsKey(it.id)))
                    {
                        var p = UxTdf07.Vec3(it.raw);
                        nd[jx] = new UxTdfItem(it.id, it.size, Vec3Raw(p[0] + off[0], p[1] + off[1], p[2] + off[2]));
                    }
                    else if (it.id == 28)
                    {
                        int rows = checked((int)UxBin.U32BE(it.raw, 0)), cols = checked((int)UxBin.U32BE(it.raw, 4));
                        var raw = (byte[])it.raw.Clone();
                        for (int qq = 0; qq < rows * cols; qq++) UxBin.PutU32(raw, 8 + 4 * qq, UxBin.U32BE(raw, 8 + 4 * qq) & ~0x2u, true);
                        nd[jx] = new UxTdfItem(it.id, it.size, raw);
                    }
                }
                moved.Add(new JObj().Set("node", (long)ni).Set("moved_ft", UxNp.PyRound(UxRaceNum.NpHypot(off[0], off[2]), 2)));
            }
            // lengths: tag 24 from the anchor to the finish node, tag 25 on that chain
            var chain = new List<int> { anchor }; chain.AddRange(run); chain.Add(na);
            var pos = new List<double[]>(); foreach (int i in chain) pos.Add(UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(nodes[i]), 21)));
            var seg = new double[chain.Count - 1];
            for (int i = 0; i < seg.Length; i++) seg[i] = UxRaceNum.NpHypot(pos[i + 1][0] - pos[i][0], pos[i + 1][2] - pos[i][2]);
            double t25 = UxTdf07.F32(UxTdf07.Field(UxTdf07.NodeDict(nodes[na]), 25));
            var new25 = new Dictionary<int, double>();
            double acc = t25;
            for (int i = chain.Count - 2; i >= 0; i--) { acc += seg[i]; new25[chain[i]] = acc; }
            for (int i = 0; i < chain.Count - 1; i++)
            {
                var nd = nodes[chain[i]];
                for (int jx = 0; jx < nd.Count; jx++)
                {
                    var it = nd[jx];
                    if (it.id == 24) nd[jx] = new UxTdfItem(it.id, it.size, F32Raw(seg[i]));
                    else if (it.id == 25) nd[jx] = new UxTdfItem(it.id, it.size, F32Raw(new25[chain[i]]));
                }
            }
            double delta = new25[anchor] - old25Anchor;
            long shifted = 0;
            var inChain = new HashSet<int>(chain);
            for (int si = 0; si < secs.Count; si++)                  // every other node whose distance to the finish runs through the chain
                for (int ni = 0; ni < secs[si].nodes.Count; ni++)
                {
                    if (si == sa && inChain.Contains(ni)) continue;
                    var nd = secs[si].nodes[ni];
                    for (int jx = 0; jx < nd.Count; jx++)
                    {
                        var it = nd[jx];
                        if (it.id != 25) continue;
                        double v = UxTdf07.F32(it.raw);
                        if (v > old25Anchor + 1e-3) { nd[jx] = new UxTdfItem(it.id, it.size, F32Raw(v + delta)); shifted++; }
                    }
                }
            byte[] o = Rejoin(sp, glob, secs, data.Length, "finish_pull");
            rec = new JObj().Set("finish_node", new List<object> { (long)sa, (long)na }).Set("anchor", (long)anchor).Set("moved", moved)
                .Set("length_delta_ft", UxNp.PyRound(delta, 2)).Set("tag25_shifted", shifted).Set("step_ft", PULL_STEP_FT).Set("grade", grade);
            if (anchorEdges) rec.Set("edges", "anchor");
            if (runupFt > 0) rec.Set("runup_ft", runupFt).Set("runup_measured_ft", UxNp.PyRound(runupMeasured, 1));
            return o;
        }
        static byte[] Vec3Raw(double x, double y, double z)
        {
            var r = new byte[12]; UxBin.PutF32(r, 0, (float)x, true); UxBin.PutF32(r, 4, (float)y, true); UxBin.PutF32(r, 8, (float)z, true); return r;
        }
        static byte[] F32Raw(double v) { var r = new byte[4]; UxBin.PutF32(r, 0, (float)v, true); return r; }

        // ================================================================================================ shortcut markers
        /// shortcut_markers(data, hf, window, min_gain, grade_max): a cut is a straight ride from 8 ft inside one edge of lap node A to 8 ft inside
        /// the same edge of a node B further on, chord <= the off-track window (global 36, class 0; 150 ft without it), skipped track <= 1.714 x
        /// window, skipped track - chord >= min_gain, over ground no steeper than grade_max per chord step (n = max(int(chord / 5), 2) steps);
        /// every node after A up to B gets that side's bit (0x10000 L, 0x20000 R) in every grid-28 cell. The records [{section, node, sides,
        /// changed}] (lap order) and the cuts [(side, i, j, round(D, 1), round(chord, 1))] (shortcut_markers.last_cuts).
        public static byte[] ShortcutMarkers(byte[] data, HfSampler H, double? window, double minGain, double gradeMax, out List<JObj> recs, out List<object> cuts, bool eventLap = false)
        {
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            double win;
            if (window != null) win = window.Value;
            else { var w36 = UxTdf07.First(glob, 36); win = w36 != null ? UxBin.F32BE(w36, 4) : 150.0; }
            var P = RidePath(secs, out int chuteN, eventLap ? EventLapStart(glob) : null);      // (eventLap: an event course, the lap from G8 without a chute)
            int nl = P.Count - chuteN;
            UxBin.Require(nl > 2, "shortcut_markers: the tdf has no lap");
            var cx = new double[nl]; var cz = new double[nl];
            for (int k = 0; k < nl; k++) { cx[k] = P[chuteN + k].c[0]; cz[k] = P[chuteN + k].c[2]; }
            var cum = new double[nl + 1];
            {
                double acc = 0.0;
                for (int k = 0; k < nl; k++)
                {   // np.hypot(*(np.roll(C, -1, 0) - C).T), cumsum
                    int k1 = (k + 1) % nl;
                    acc += UxRaceNum.NpHypot(cx[k1] - cx[k], cz[k1] - cz[k]);
                    cum[k + 1] = acc;
                }
            }
            double Lft = cum[nl];
            var qx = new double[2][]; var qz = new double[2][];
            for (int sd = 0; sd < 2; sd++)
            {
                qx[sd] = new double[nl]; qz[sd] = new double[nl];
                for (int k = 0; k < nl; k++)
                {
                    double[] E = sd == 0 ? P[chuteN + k].l : P[chuteN + k].r;
                    double v0 = cx[k] - E[0], v1 = cz[k] - E[2];
                    double ln = Math.Max(UxRaceNum.NpHypot(v0, v1), 1e-6);
                    qx[sd][k] = E[0] + MARK_INSET_FT * v0 / ln; qz[sd][k] = E[2] + MARK_INSET_FT * v1 / ln;
                }
            }
            cuts = new List<object>();
            var mark = new bool[nl, 2];
            double skipMax = 1.714 * win;
            for (int sd = 0; sd < 2; sd++)
                for (int i = 0; i < nl; i++)
                    for (int step = 2; step < nl; step++)
                    {
                        int j = (i + step) % nl;
                        double D = FloorMod(cum[j] - cum[i], Lft);
                        if (D > skipMax) break;
                        double chord = UxRaceNum.NpHypot(qx[sd][j] - qx[sd][i], qz[sd][j] - qz[sd][i]);
                        if (chord > win || D - chord < minGain) continue;
                        int n = Math.Max((int)(chord / 5.0), 2);
                        var t = UxRaceNum.Linspace01(n + 1);
                        double dxq = qx[sd][j] - qx[sd][i], dzq = qz[sd][j] - qz[sd][i], stepLen = chord / n;
                        bool steep = false; double gPrev = 0;
                        for (int m = 0; m <= n; m++)
                        {
                            double g = H[qx[sd][i] + t[m] * dxq, qz[sd][i] + t[m] * dzq];
                            if (m > 0 && Math.Abs(g - gPrev) / stepLen > gradeMax) { steep = true; break; }
                            gPrev = g;
                        }
                        if (steep) continue;
                        cuts.Add(new List<object> { sd == 0 ? "L" : "R", (long)i, (long)j, UxNp.PyRound(D, 1), UxNp.PyRound(chord, 1) });
                        for (int s_ = 1; s_ <= step; s_++) mark[(i + s_) % nl, sd] = true;
                    }
            recs = new List<JObj>(); bool any = false;
            for (int li = 0; li < nl; li++)
            {
                if (!mark[li, 0] && !mark[li, 1]) continue;
                int si = P[chuteN + li].s, ni = P[chuteN + li].n;
                uint bits = (mark[li, 0] ? MARK_L : 0) | (mark[li, 1] ? MARK_R : 0);
                string sides = (mark[li, 0] ? "L" : "") + (mark[li, 1] ? "R" : "");
                foreach (bool ch in OrGrid28(secs[si].nodes[ni], bits))
                {
                    any |= ch;
                    recs.Add(new JObj().Set("section", (long)si).Set("node", (long)ni).Set("sides", sides).Set("changed", ch));
                }
            }
            return any ? Rejoin(sp, glob, secs, data.Length, "shortcut_markers") : data;
        }
    }
}
