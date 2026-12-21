// MX vs ATV Untamed converter, assembly parts: the track paint of an all-mesh free ride world (2026-12-01). A national built on its own
// draws Untamed's painted track (the ruts' darkening, the track's own dirt colour, the jump-side dirt) on its heightfield: UxGroundOverlay
// bakes Untamed's track UV and vertex weight onto the heightfield grid and the client's terrain shader multiplies or paints them in
// (UxGroundOverlay.WORLDS, read off each world's SharedPixelShader). A free ride world's ground is all mesh: UxGroundOverlay.For gives it
// none, and the part look re-cut the same track materials onto the plain dirt (UXP_<short>_Dirt: the light map x the dirt's detail on a
// world tiling, Untamed's UV0 and vertex colours dropped), or drew their texture alone as an own texture (Kittery's ruts as their shade,
// Pine Lakes' and Lakewood's rut strips, Del Sol's rut colour, without the weight). So the national course areas looked like any dirt.
// TrackPaint draws them the way the national does, on the mesh itself: each track material's groups (kept whole: role 'track') move to
//   UXP_<short>_Trk_<material> = Template_DF_X2_VXB_AO_NM [the parts' light map (UV1), Target (UV0), Base (UV0), flat normal map (UV0)]
// NAT_Bedford's own vertex blend program (the base of every free ride world), which the client draws as lerp(Base, Target, vertex rgb) x
// the AO map (ReflexSceneryMaterial mode 16):
//   UV0     Untamed's UV0 (the terrain stage's whole-tile shift put back) / P: one tile of the composite covers P_u x P_v of Untamed's UV
//           tiles, the smallest whole numbers that hold every texture the form fetches a whole number of times (Del Sol: C at 2 u, M at
//           2.5 u: P_u 2)
//   Base    the dirt's detail layer at its grey mean (as UXP_<short>_PartDirt) repeated a whole number of times per composite tile so that
//           it keeps about the dirt's period (the track at weight 0 looks as the dirt around it)
//   Target  Base x m, m the form's multiplier at weight 1 per texel (below)
//   vertex  rgb = Untamed's weight (the lane the form reads: red, green, blue, or 255 for a form without one)
// lerp(Base, Base x m, w) = Base x lerp(1, m, w): the stadiums' and the multiply worlds' form exactly; a paint mode (lerp(a, X(a), f w))
// is exact in w as well, with m = lerp(a, X(a), f) / a taken at a = the mean of the light map under the material (the light map is the
// build's picture of Untamed's ground colour; the paint's own colour k and textures C, M stay per texel). Left out as on the nationals:
// the rut normal maps, the specular terms and the view-dependent sheens; planar sources (Del Sol's mask L.r, Clearwater's uv1 base map)
// enter at their texture's mean, a distance fade at its near value 1. Copper Valley's weight IS its planar mask (CR_Nat_Mask.r through
// UV1, the course's shape; no vertex weight): it is read per vertex through the source UV1's plane (PlanarWeight) into the vertex rgb.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxPartLook
    {
        /// The composite's largest side; the repeat of the dirt's detail per composite tile is at most TRACK_MAX_REPEAT.
        public const int TRACK_MAX_SIZE = 2048, TRACK_MAX_REPEAT = 64, TRACK_MAX_P = 8;

        /// One painted track material of a free ride world: a multiply (tex at (su, sv) x Untamed's UV0) or a paint mode (UxGroundOverlay.Paint).
        public sealed class TrackRule
        {
            public string material; public int lane; public UxGroundOverlay.Tex tex; public double su = 1, sv = 1; public UxGroundOverlay.Paint paint;
            /// laneInvert: the weight is 1 - the lane; channel: the texture channel a 'dark' form reads (1 green, 3 alpha); a 'dark' form
            /// without a texture (tex.texture null) darkens by the weight alone
            public bool laneInvert; public int channel = 1;
        }

        /// The event courses' track materials of the free ride worlds (supermoto, opencross; not their national's: UxGroundOverlay.WORLDS
        /// has those), as their SharedPixelShader programs reduce to the final colour (light x albedo + specular; the symbolic reduction of
        /// the national round, w = the vertex colour lane):
        ///   Greenfield   GF_Ruts01    (the supermoto's dirt)   colour = (1 - 0.55 x GF_Ruts01_Parallax.g(2.5 u, 0.5 v) x w.r) x light x albedo
        ///                GF_SuperMotoBase                       no own term (the plain ground: stays dirt)
        ///   Sutherlin    SV_OPX_Ruts  (the opencross)          colour x (1 - 0.15 x SV_DirtRoad01.a(u, 0.25 v) x (1 - w.b)) (its sand lerp by
        ///                                                       1 - w.r and the rut normal map are not carried)
        ///   Kittery      KP_Ruts02    (the freestyle areas)    colour = (1 - 0.23529 x w.g) x light x albedo
        /// SV_OPX_Ruts is NOT taken (rendered 2026-12-01): its own-texture look (SV_DirtRoad01's RGB, the rut strip) shows the ruts that Untamed
        /// draws with its normal map; the 15 % darkening alone left the opencross flatter than before.
        /// Not carried (their colour terms mix the rut normal map's lighting or a sum not read to the end): KP_OPXRuts01, PL_Ruts02,
        /// CR_OpenCross_Base / _River (a brightening by CR_Masks.r), SO_Ruts01 (a normal map only, as on the national).
        static readonly Dictionary<string, TrackRule[]> EVENT_RULES = new Dictionary<string, TrackRule[]>(StringComparer.Ordinal)
        {
            { "Greenfield_WORLD", new[] { new TrackRule { material = "GF_Ruts01", lane = 0, tex = new UxGroundOverlay.Tex("GF_Ruts01_Parallax", 1, 1.0, 0.55), su = 2.5, sv = 0.5 } } },
            { "Kittery_Point_WORLD", new[] { new TrackRule { material = "KP_Ruts02", lane = 1, tex = new UxGroundOverlay.Tex(null, 1, 1.0, 0.235294) } } },
        };

        /// The track rules of a free ride world (lv.disc's row of UxGroundOverlay.WORLDS: the same materials as its national, then its
        /// EVENT_RULES), or null.
        public static List<TrackRule> TrackRules(UxLevelRow lv)
        {
            var o = new List<TrackRule>();
            // (a rut variant, UxCommon.FrRutWorlds: its national course is the shipped heightfield, which this pass does not draw; its few mesh
            // groups of the course material stay as the course's dirt rather than painted beside an unpainted course)
            var L = UxCommon.IsFrRutWorld(lv) ? null : UxGroundOverlay.WorldRow(lv.disc);
            if (L != null)
                foreach (var ly in L.layers)
                {
                    if (L.paint != null) { o.Add(new TrackRule { material = ly.material, lane = ly.lane, paint = L.paint }); continue; }
                    var t = ly.slot == 0 ? L.a : L.b;
                    if (t != null) o.Add(new TrackRule { material = ly.material, lane = ly.lane, tex = t, su = ly.uScale, sv = ly.vScale });
                }
            if (lv.disc != null && EVENT_RULES.TryGetValue(lv.disc, out var ev)) o.AddRange(ev);
            return o.Count > 0 ? o : null;
        }

        /// A paint weight read per vertex from a texture channel through a plane of the position (PlanarWeightOf): the texture at
        /// (c0 x + c2 z + c4, c1 x + c3 z + c5), clamped to the texture (Untamed's mask covers the course; beyond it the weight is the edge's).
        sealed class PlanarWeight
        {
            public UxImage im; public double[] c; public int channel;
            public double At(double x, double z)
            {
                double u = c[0] * x + c[2] * z + c[4], v = c[1] * x + c[3] * z + c[5];
                u = Math.Max(0.5 / im.w, Math.Min(1 - 0.5 / im.w, u)); v = Math.Max(0.5 / im.h, Math.Min(1 - 0.5 / im.h, v));
                return Bil4(im, u * im.w, v * im.h, channel);
            }
        }
        /// PlanarWeightOf (2026-12-02, the owner: Copper Valley's national shows no track paint while Sutherlin's does): Copper Valley's CR_Nat
        /// paints by its mask CR_Nat_Mask.r through UV1 (the course's shape, 2.8 ft a texel; no vertex weight), which entered at its mean
        /// (0.24): the paint at 1.04 x the ground over the whole material, so nothing showed. The source UV1 of the material is a plane of the
        /// position (terrain.json ground.uv_sets_per_material.<material>.uv1, RMS under UV1_PLANE_RMS: CR_Nat 9e-5, 2900 x 1450 ft), so the
        /// mask is read at each vertex into the weight. Null (the mean as before) without such a plane.
        static PlanarWeight PlanarWeightOf(JObj tj, string material, string texture, int channel, UxImage im, JObj rec)
        {
            var f = UxJson.Get(tj, "ground", "uv_sets_per_material", material, "uv1") as JObj;
            if (!(f?.Get("coef") is List<object> rows) || rows.Count != 3) { rec.Set("planar_weight", "no source UV1 fit"); return null; }
            var c = new double[6];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 2; j++) c[2 * i + j] = UxJson.Num(((List<object>)rows[i])[j]);
            double rms = UxJson.Num(f.Get("residual"));
            if (!(rms < UV1_PLANE_RMS)) { rec.Set("planar_weight", "source UV1 not a plane (RMS " + UxImaging.PyFixed(rms, 6) + ")"); return null; }
            rec.Set("planar_weight", new JObj().Set("texture", texture).Set("channel", "rgba".Substring(channel, 1)).Set("source_uv1_rms", rms)
                .Set("uv1_plane", new List<object> { c[0], c[1], c[2], c[3], c[4], c[5] }));
            return new PlanarWeight { im = im, c = c, channel = channel };
        }

        /// One texture a form fetches at (su, sv) x Untamed's UV0.
        sealed class TrackFetch { public string name; public double su, sv; public UxImage im; }

        static double Bil4(UxImage a, double x, double y, int k)
        {   // texel centres at i + 0.5, wrapping; 0 .. 1; a missing channel reads 1 (alpha) or the last colour channel
            if (k >= a.c) { if (k == 3) return 1.0; k = a.c - 1; }
            x -= 0.5; y -= 0.5; int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); double fx = x - x0, fy = y - y0;
            int X0 = ((x0 % a.w) + a.w) % a.w, X1 = (X0 + 1) % a.w, Y0 = ((y0 % a.h) + a.h) % a.h, Y1 = (Y0 + 1) % a.h;
            double p = a.data[a.c * (Y0 * a.w + X0) + k], q = a.data[a.c * (Y0 * a.w + X1) + k], r = a.data[a.c * (Y1 * a.w + X0) + k], s = a.data[a.c * (Y1 * a.w + X1) + k];
            return ((p * (1 - fx) + q * fx) * (1 - fy) + (r * (1 - fx) + s * fx) * fy) / 255.0;
        }
        /// The smallest whole P (1 .. TRACK_MAX_P) with s x P a whole number (1 when none).
        static int WholeP(double s)
        {
            for (int p = 1; p <= TRACK_MAX_P; p++) { double x = Math.Abs(s) * p; if (x >= 0.999 && Math.Abs(x - Math.Round(x)) < 1e-3) return p; }
            return 1;
        }
        static int Lcm(int a, int b) { int x = a, y = b; while (y != 0) { int t = x % y; x = y; y = t; } return Math.Min(TRACK_MAX_P, a / x * b); }

        /// TrackPaint (see the top of the file): the free ride world's track rules applied to the parts' 'track' groups. td8: the TopDown under the
        /// light map (G x G x 3, the light frame lf); detailRgb: the dirt's base detail layer (0 .. 1), detailPeriod its period in ft.
        static void TrackPaint(UxDiscLevel disc, IList<JObj> parts, Result res, List<TrackRule> rules, LightFrame lf, string shortName, UxStock stock,
            Func<string, byte[]> readSurface, Func<string, byte[]> readModel, Action<string> log, CancellationToken cancel,
            byte[] td8, double[] detailRgb, int detailW, int detailH, double detailPeriod, JObj tj = null)
        {
            string tl = "UXP_" + shortName + "_PartLight";
            if (!res.assets.Has(tl, "texture")) throw new UxException("track paint: no " + tl);
            var byMat = new Dictionary<string, TrackRule>(StringComparer.Ordinal);
            foreach (var r in rules) byMat["UXT_" + r.material] = r;
            var cache = new Dictionary<string, UxImage>(StringComparer.Ordinal);
            UxImage Load(string name)
            {
                if (cache.TryGetValue(name, out var have)) return have;
                string nl = UxCommon.PyLower(name);
                if (!disc.HasExtract(nl, "texture")) throw new UxException("track paint: no Untamed texture " + name);
                var a = new UxTexture(disc.ReadExtract(nl, "texture", cancel)).Rgba();
                var im = new UxImage(a.data, a.h, a.w, a.c); cache[name] = im; return im;
            }
            double[] Mean(string name, int[] ks)
            {
                var a = Load(name); var m = new double[ks.Length]; int n = a.w * a.h;
                for (int i = 0; i < n; i++) for (int j = 0; j < ks.Length; j++) m[j] += (ks[j] < a.c ? a.data[a.c * i + ks[j]] : 255) / 255.0;
                for (int j = 0; j < ks.Length; j++) m[j] /= n;
                return m;
            }
            int G = (int)Math.Round(Math.Sqrt(td8.Length / 3.0)); double LS = lf.side;
            // ---- pass 1: per material, Untamed's UV rate (UV units per ft, median over the triangles) and the light map's mean under it
            var gu = new Dictionary<string, List<double>>(StringComparer.Ordinal); var gv = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            var aSum = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var p in parts)
            {
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                List<string> mats;
                if (!res.lists.TryGet(name, out mats)) { mats = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) mats.Add((string)x); }
                bool any = false; foreach (string m in mats) if (m != null && byMat.ContainsKey(m)) { any = true; break; }
                if (!any) continue;
                var groups = UxRmesh.ReadSurface(res.assets.Has(name, "surface") ? res.assets.Get(name, "surface").data : readSurface(name), out _);
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oy = UxJson.Num(org[1]), oz = UxJson.Num(org[2]);
                var sh = Uv0Shifts(p, mats);
                for (int gi = 0; gi < groups.Count && gi < mats.Count; gi++)
                {
                    string mn = mats[gi]; if (mn == null || !byMat.ContainsKey(mn)) continue;
                    if (!gu.ContainsKey(mn)) { gu[mn] = new List<double>(); gv[mn] = new List<double>(); aSum[mn] = new double[4]; }
                    var g = groups[gi]; int[] tr = UxRmesh.StripToTris(g.strip); var P = new double[9]; var U = new double[6];
                    for (int o = 0; o < g.verts.Length; o += STRIDE)
                    {
                        double x = H(g.verts, o) + ox - lf.cx, z = H(g.verts, o + 4) + oz - lf.cz;
                        int c = Math.Min(G - 1, Math.Max(0, (int)Math.Floor((x + LS / 2) / LS * G))), r = Math.Min(G - 1, Math.Max(0, (int)Math.Floor((LS / 2 - z) / LS * G)));
                        for (int k = 0; k < 3; k++) aSum[mn][k] += td8[3 * (r * G + c) + k] / 255.0;
                        aSum[mn][3] += 1;
                    }
                    for (int q = 0; q + 2 < tr.Length; q += 3)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            int o = tr[q + c] * STRIDE;
                            P[3 * c] = H(g.verts, o) + ox; P[3 * c + 1] = H(g.verts, o + 2) + oy; P[3 * c + 2] = H(g.verts, o + 4) + oz;
                            U[2 * c] = H(g.verts, o + 20) + sh[gi][0]; U[2 * c + 1] = H(g.verts, o + 22) + sh[gi][1];
                        }
                        double e1x = P[3] - P[0], e1y = P[4] - P[1], e1z = P[5] - P[2], e2x = P[6] - P[0], e2y = P[7] - P[1], e2z = P[8] - P[2];
                        double a = e1x * e1x + e1y * e1y + e1z * e1z, b = e1x * e2x + e1y * e2y + e1z * e2z, d = e2x * e2x + e2y * e2y + e2z * e2z, det = a * d - b * b;
                        if (det < 4.0) continue;
                        double Grad(double d1, double d2) => Math.Sqrt(Math.Max(0, (d * d1 * d1 - 2 * b * d1 * d2 + a * d2 * d2) / det));
                        gu[mn].Add(Grad(U[2] - U[0], U[4] - U[0])); gv[mn].Add(Grad(U[3] - U[1], U[5] - U[1]));
                    }
                }
            }
            if (gu.Count == 0) { res.record.Set("track_paint", new JObj().Set("materials", new JObj()).Set("why", "no part holds a track material")); return; }
            // ---- the textures: per material its fetches, composite period, detail repeat, Base and Target
            byte[] detPx = DetailTexture(detailRgb, detailW * detailH).rgb;
            var detIm = new UxImage(detPx, detailH, detailW, 3);
            string nrm = "UXP_" + shortName + "_TrkFlatNrm";
            var flat = new byte[4 * 4 * 3]; for (int i = 0; i < 16; i++) { flat[3 * i] = 128; flat[3 * i + 1] = 128; flat[3 * i + 2] = 255; }
            res.assets.Set(nrm, "texture", UxBase.TexBc(new UxImage(flat, 4, 4, 3), false), "ux_partlook", "flat normal map (track paint: no rut normal map)");
            var sp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", 3L);
            var smp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
            var matOf = new Dictionary<string, string>(StringComparer.Ordinal); var pOf = new Dictionary<string, (int pu, int pv)>(StringComparer.Ordinal);
            var wOf = new Dictionary<string, PlanarWeight>(StringComparer.Ordinal);
            var per = new JObj();
            var keys = new List<string>(gu.Keys); keys.Sort(StringComparer.Ordinal);
            foreach (string mn in keys)
            {
                cancel.ThrowIfCancellationRequested();
                var rule = byMat[mn]; var rec = new JObj(); per.Set(mn, rec);
                if (gu[mn].Count == 0) { rec.Set("why", "no triangle of 1 ft2 or more"); continue; }
                double mu = Median(gu[mn]), mv = Median(gv[mn]);
                double[] a0 = { aSum[mn][0] / aSum[mn][3], aSum[mn][1] / aSum[mn][3], aSum[mn][2] / aSum[mn][3] };
                for (int k = 0; k < 3; k++) a0[k] = Math.Max(a0[k], 1.0 / 255);
                var F = new List<TrackFetch>();
                TrackFetch Fetch(string t, double su, double sv) { var f = new TrackFetch { name = t, su = su, sv = sv, im = Load(t) }; F.Add(f); return f; }
                Func<double, double, double[]> mOf;           // the multiplier at Untamed's (u, v) (rgb)
                var pt = rule.paint; string form;
                if (pt == null)
                {
                    var tx = rule.tex; var f = tx.texture != null ? Fetch(tx.texture, rule.su, rule.sv) : null; string ch = "." + "rgba"[rule.channel];
                    form = tx.texture == null ? "1 - " + UxImaging.PyFixed(tx.dark, 5) : tx.dark > 0 ? "1 - " + UxImaging.PyFixed(tx.dark, 4) + " x " + (tx.invert ? "(1 - " + tx.texture + ch + ")" : tx.texture + ch)
                        : UxImaging.PyFixed(tx.gain, 4) + " x " + tx.texture + (tx.power != 1 ? " ^ " + tx.power : "");
                    mOf = (u, v) =>
                    {
                        if (f == null) { double c = 1 - tx.dark; return new[] { c, c, c }; }
                        double x = f.su * u * f.im.w, y = f.sv * v * f.im.h;
                        if (tx.dark > 0) { double g = Bil4(f.im, x, y, rule.channel); double m = 1 - tx.dark * (tx.invert ? 1 - g : g); return new[] { m, m, m }; }
                        var o = new double[3]; for (int k = 0; k < 3; k++) o[k] = tx.gain * Math.Pow(Bil4(f.im, x, y, k), tx.power);
                        return o;
                    };
                }
                else
                {
                    double[] k = pt.k; var a = a0;
                    double[] Lerp3(double[] p, double[] q, double t) => new[] { p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t };
                    double[] Ratio(double[] x) => new[] { x[0] / a[0], x[1] / a[1], x[2] / a[2] };
                    double[] Rgb(TrackFetch f, double u, double v) { double x = f.su * u * f.im.w, y = f.sv * v * f.im.h; return new[] { Bil4(f.im, x, y, 0), Bil4(f.im, x, y, 1), Bil4(f.im, x, y, 2) }; }
                    double Ch(TrackFetch f, double u, double v, int c) => Bil4(f.im, f.su * u * f.im.w, f.sv * v * f.im.h, c);
                    switch (pt.mode)
                    {
                        case 1:
                        {   // Del Sol: lerp(a, lerp(lerp(a, k, 0.25), C(2u, v), 1 - L.r), M(2.5u, 0.5v).g x w)
                            var C = Fetch(pt.texC, 2, 1); var M = Fetch(pt.texM, 2.5, 0.5);
                            string mask = UxCommon.PyLower(pt.planar == "mask" ? "DS_HiResMask01" : pt.planar);
                            double lr = Mean(mask, new[] { 0 })[0]; rec.Set("planar_mean", UxNp.PyRound(lr, 4));
                            var inner = Lerp3(a, k, 0.25);
                            mOf = (u, v) => Ratio(Lerp3(a, Lerp3(inner, Rgb(C, u, v), 1 - lr), Ch(M, u, v, 1)));
                            form = "lerp(a, lerp(lerp(a, k, 0.25), C(2u, v), 1 - mean L.r), M(2.5u, 0.5v).g) / a";
                            break;
                        }
                        case 2:
                        {   // Pine Lakes: lerp(a, lerp(lerp(a, k, 0.6), C(6u, 6v), 0.3), w)
                            var C = Fetch(pt.texC, 6, 6); var inner = Lerp3(a, k, 0.6);
                            mOf = (u, v) => Ratio(Lerp3(inner, Rgb(C, u, v), 0.3));
                            form = "lerp(lerp(a, k, 0.6), C(6u, 6v), 0.3) / a";
                            break;
                        }
                        case 3:
                        {   // Clearwater: lerp(a, L.rgb x (1 - 0.5 M.g L.a) x k, M.r x w), L through uv1 (its mean), k the mean of SO_Dirt01
                            var M = Fetch(pt.texM, 1, 1); var ps = pt.planar.Split(':');
                            var L = Mean(ps[1], new[] { 0, 1, 2 }); var la = ps.Length > 2 ? Mean(ps[2].Split('.')[0], new[] { "rgba".IndexOf(ps[2].Split('.')[1][0]) })[0] : 1.0;
                            var kk = Mean("SO_Dirt01", new[] { 0, 1, 2 });
                            rec.Set("planar_mean", new List<object> { UxNp.PyRound(L[0], 4), UxNp.PyRound(L[1], 4), UxNp.PyRound(L[2], 4), UxNp.PyRound(la, 4) }).Set("k", R4(kk));
                            mOf = (u, v) =>
                            {
                                double g = Ch(M, u, v, 1), r = Ch(M, u, v, 0), s = 1 - 0.5 * g * la;
                                return Ratio(Lerp3(a, new[] { L[0] * s * kk[0], L[1] * s * kk[1], L[2] * s * kk[2] }, r));
                            };
                            form = "lerp(a, mean L.rgb x (1 - 0.5 M.g x mean L.a) x k, M.r) / a";
                            break;
                        }
                        case 4:
                        {   // Crawley Creek: lerp(a, k, w) x lerp(1, C(3u, 3v), 0.7 w)
                            var C = Fetch(pt.texC, 3, 3);
                            mOf = (u, v) => { var c = Rgb(C, u, v); var o = new double[3]; for (int q = 0; q < 3; q++) o[q] = k[q] / a[q] * (1 + 0.7 * (c[q] - 1)); return o; };
                            form = "k / a x lerp(1, C(3u, 3v), 0.7)";
                            break;
                        }
                        case 5:
                        {   // Copper Valley: lerp(a, lerp(lerp(lerp(a, k, 0.2), C(4u, 3v), 0.5), 0.75 C(4u, 3v), (C(2u, 1.6v).a + C(3u, 2v).a) x L.b), L.r)
                            var C = Fetch(pt.texC, 4, 3); var C2 = Fetch(pt.texC, 2, 1.6); var C3 = Fetch(pt.texC, 3, 2);
                            string ln = pt.planar.Split(':')[1];
                            var L = Mean(ln, new[] { 0, 2 }); rec.Set("planar_mean", new List<object> { UxNp.PyRound(L[0], 4), UxNp.PyRound(L[1], 4) });
                            var pw = PlanarWeightOf(tj, rule.material, ln, 0, Load(ln), rec);
                            if (pw != null) { wOf[mn] = pw; L[0] = 1.0; }     // (the weight L.r per vertex: Target = the paint at L.r 1)
                            var inner = Lerp3(a, k, 0.2);
                            mOf = (u, v) =>
                            {
                                var c = Rgb(C, u, v); double t = Math.Min(1.0, (Ch(C2, u, v, 3) + Ch(C3, u, v, 3)) * L[1]);
                                var y = Lerp3(Lerp3(inner, c, 0.5), new[] { 0.75 * c[0], 0.75 * c[1], 0.75 * c[2] }, t);
                                return Ratio(Lerp3(a, y, L[0]));
                            };
                            form = "lerp(a, lerp(lerp(lerp(a, k, 0.2), C(4u, 3v), 0.5), 0.75 C(4u, 3v), (C(2u, 1.6v).a + C(3u, 2v).a) x mean L.b), " + (pw != null ? "1" : "mean L.r") + ") / a";
                            break;
                        }
                        case 6:
                        {   // Lakewood: lerp(a, X(a), M(3u, 0.75v).g x w)
                            var M = Fetch(pt.texM, 3, 0.75);
                            double[] D = { 0.486, 0.471, 0.439 }, e = { -0.014, -0.029, -0.061 }; var X = new double[3];
                            for (int q = 0; q < 3; q++) { double p = 0.75 * a[q], s = Math.Max(0, Math.Min(1, p)); X[q] = 2 * (s * (p - 2 * p * D[q] + D[q] + e[q]) + p * D[q]); }
                            mOf = (u, v) => Ratio(Lerp3(a, X, Ch(M, u, v, 1)));
                            form = "lerp(a, X(a), M(3u, 0.75v).g) / a";
                            break;
                        }
                        default: rec.Set("why", "paint mode " + pt.mode + " not carried"); continue;
                    }
                }
                int Pu = 1, Pv = 1; foreach (var f in F) { Pu = Lcm(Pu, WholeP(f.su)); Pv = Lcm(Pv, WholeP(f.sv)); }
                int ru = (int)Math.Max(1, Math.Min(TRACK_MAX_REPEAT, Math.Round(Pu / mu / detailPeriod))), rv = (int)Math.Max(1, Math.Min(TRACK_MAX_REPEAT, Math.Round(Pv / mv / detailPeriod)));
                int P2(double x) { int q = 1; while (q < x && q < TRACK_MAX_SIZE) q <<= 1; return Math.Min(q, TRACK_MAX_SIZE); }
                double wNeed = ru * detailW, hNeed = rv * detailH;
                foreach (var f in F) { wNeed = Math.Max(wNeed, Math.Abs(f.su) * Pu * f.im.w); hNeed = Math.Max(hNeed, Math.Abs(f.sv) * Pv * f.im.h); }
                int W = P2(wNeed), Hh = P2(hNeed);
                var bpx = new byte[W * Hh * 3]; var tpx = new byte[W * Hh * 3]; long clip = 0; var msum = new double[3];
                for (int y = 0; y < Hh; y++)
                    for (int x = 0; x < W; x++)
                    {
                        double s = (x + 0.5) / W, t = (y + 0.5) / Hh;
                        var m = mOf(s * Pu, t * Pv); bool any = false;
                        for (int q = 0; q < 3; q++)
                        {
                            double b = Bil4(detIm, s * ru * detailW, t * rv * detailH, q), tv = b * m[q];
                            msum[q] += m[q];
                            if (tv > 1.0) any = true;
                            bpx[3 * (y * W + x) + q] = U8(b * 255 + 0.5); tpx[3 * (y * W + x) + q] = U8(tv * 255 + 0.5);
                        }
                        if (any) clip++;
                    }
                string tb = "UXP_" + shortName + "_TrkBase_" + rule.material, tt = "UXP_" + shortName + "_TrkTarget_" + rule.material, mat = "UXP_" + shortName + "_Trk_" + rule.material;
                res.assets.Set(tb, "texture", UxBase.TexBc(new UxImage(bpx, Hh, W, 3), false), "ux_partlook", "track paint: the dirt's detail layer at grey mean " + UxImaging.PyFixed(M_GREY, 2) + ", " + ru + " x " + rv + " times per tile");
                res.assets.Set(tt, "texture", UxBase.TexBc(new UxImage(tpx, Hh, W, 3), false), "ux_partlook", "track paint: " + tb + " x " + form);
                res.assets.Set(mat, "material", UxMaterials.BuildMaterial(stock, UxMaterials.VERTEX_BLEND_TEMPLATE, new[] { tl, tt, tb, nrm }, sp, new List<JObj> { smp, smp, smp, smp }), "ux_partlook",
                    UxMaterials.VERTEX_BLEND_TEMPLATE + " [" + tl + ", " + tt + ", " + tb + ", " + nrm + "]");
                matOf[mn] = mat; pOf[mn] = (Pu, Pv);
                var fl = new List<object>(); foreach (var f in F) fl.Add(new List<object> { f.name, f.su, f.sv });
                double npx = (double)W * Hh;
                rec.Set("material", mat).Set("form", form).Set("lane", wOf.ContainsKey(mn) ? "planar" : (rule.laneInvert ? "1 - " : "") + "rgbn".Substring(rule.lane == 0 ? 0 : rule.lane == 1 ? 1 : rule.lane == 2 ? 2 : 3, 1)).Set("fetches", fl)
                    .Set("period", new List<object> { (long)Pu, (long)Pv }).Set("uv_per_ft", new List<object> { UxNp.PyRound(mu, 5), UxNp.PyRound(mv, 5) })
                    .Set("detail_repeat", new List<object> { (long)ru, (long)rv }).Set("size", new List<object> { (long)W, (long)Hh }).Set("albedo_ref", R4(a0))
                    .Set("m_mean", new List<object> { UxNp.PyRound(msum[0] / npx, 4), UxNp.PyRound(msum[1] / npx, 4), UxNp.PyRound(msum[2] / npx, 4) })
                    .Set("clipped_frac", UxNp.PyRound(clip / npx, 4)).Set("groups", 0L).Set("tris", 0L);
            }
            // ---- pass 2: the groups move to their material, UV0 = Untamed's / P (whole tiles off per group), UV1 = the light map, rgb = the weight
            long nParts = 0;
            foreach (var p in parts)
            {
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                List<string> mats;
                if (!res.lists.TryGet(name, out mats)) { mats = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) mats.Add((string)x); }
                bool any = false; foreach (string m in mats) if (m != null && matOf.ContainsKey(m)) { any = true; break; }
                if (!any) continue;
                var groups = UxRmesh.ReadSurface(res.assets.Has(name, "surface") ? res.assets.Get(name, "surface").data : readSurface(name), out byte[] tail);
                var md = UxRmesh.ReadModel(res.assets.Has(name, "model") ? res.assets.Get(name, "model").data : readModel(name));
                if (groups.Count != mats.Count) throw new UxException(name + ": " + groups.Count + " groups, " + mats.Count + " materials");
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oz = UxJson.Num(org[2]);
                var outG = new List<UxSurfaceGroup>(); var outM = new List<string>(); var sh = Uv0Shifts(p, mats);
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var g = groups[gi]; string mn = mats[gi];
                    if (mn == null || !matOf.TryGetValue(mn, out string mat)) { outG.Add(g); outM.Add(mn); continue; }
                    var rule = byMat[mn]; var (Pu, Pv) = pOf[mn]; wOf.TryGetValue(mn, out var pwt);
                    var v = (byte[])g.verts.Clone(); int nv = v.Length / STRIDE;
                    var U = new double[2 * nv]; double fu = double.PositiveInfinity, fv = double.PositiveInfinity;
                    for (int i = 0; i < nv; i++)
                    {
                        int o = i * STRIDE;
                        U[2 * i] = (H(v, o + 20) + sh[gi][0]) / Pu; U[2 * i + 1] = (H(v, o + 22) + sh[gi][1]) / Pv;
                        fu = Math.Min(fu, U[2 * i]); fv = Math.Min(fv, U[2 * i + 1]);
                    }
                    fu = Math.Floor(fu); fv = Math.Floor(fv);
                    for (int i = 0; i < nv; i++)
                    {
                        int o = i * STRIDE;
                        UxBin.PutU16(v, o + 20, UxNp.DoubleToHalf(U[2 * i] - fu)); UxBin.PutU16(v, o + 22, UxNp.DoubleToHalf(U[2 * i + 1] - fv));
                        double x = H(v, o) + ox - lf.cx, z = H(v, o + 4) + oz - lf.cz;
                        UxBin.PutU16(v, o + 24, UxNp.DoubleToHalf((x + LS / 2) / LS)); UxBin.PutU16(v, o + 26, UxNp.DoubleToHalf((LS / 2 - z) / LS));
                        // the weight: the colour's byte of the lane (byte 28 + q = colour >> 8 q: blue, green, red), or 255
                        byte w = rule.lane == 3 ? (byte)255 : v[o + 28 + (rule.lane == 0 ? 2 : rule.lane == 1 ? 1 : 0)];
                        if (rule.laneInvert && rule.lane != 3) w = (byte)(255 - w);
                        if (pwt != null) w = U8(pwt.At(H(v, o) + ox, H(v, o + 4) + oz) * 255 + 0.5);
                        v[o + 28] = w; v[o + 29] = w; v[o + 30] = w;
                    }
                    outG.Add(new UxSurfaceGroup(g.strip, v, g.rec)); outM.Add(mat);
                    var pr = (JObj)per.Get(mn); pr.Set("groups", (long)pr.Get("groups") + 1).Set("tris", (long)pr.Get("tris") + UxRmesh.StripToTris(g.strip).Length / 3);
                }
                var nm = new UxPcModel(md.name, outM, md.radius, md.center, md.extents, null, md.draw_distance, md.matrix);
                res.assets.Set(name, "surface", UxRmesh.WriteSurface(outG, tail), "ux_partlook", "part-look: track paint groups on the light map");
                res.assets.Set(name, "model", UxRmesh.WriteModel(nm), "ux_partlook", "part-look track paint material list");
                res.lists[name] = outM;
                nParts++;
            }
            res.record.Set("track_paint", new JObj().Set("template", UxMaterials.VERTEX_BLEND_TEMPLATE).Set("light", tl).Set("normal", nrm).Set("parts", nParts).Set("materials", per));
            log?.Invoke("part look: track paint, " + matOf.Count + " track materials on " + UxMaterials.VERTEX_BLEND_TEMPLATE + ", " + nParts + " parts");
        }
    }
}
