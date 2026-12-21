// MX vs ATV Untamed converter, assembly parts: the port of the Python reference converter's ux_dirtlook.py (DESIGN 23.10, the "dirt look"
// round of 2026-11-11): stock Reflex SX ground on the stock base (ux_build_track --dirt-look stock, the default of the sx builds).
// The base's own HF material and its four detail textures stay (stock bytes); this module generates the three maps around OUR track:
//   DetailMask (2048^2, alpha 0) and ChromLum (2048^2) from SX_FortDodge's profile (PROFILE_*: its mask / ChromLum alpha by signed
//   distance to its race corridor edge) on our track region = the race corridor of the build's tdf (every race section, 41 lateral
//   fractions of the outer edges, 0.5 ft steps, closed) U Untamed's painted lanes (the TMask ruts channel > 0.5 on the footprint);
//   ChromLum alpha x Untamed's macro brightness x occlusion (topdown_occ / the layer composite), its spread matched to FortDodge's;
//   an edge line in ChromLum rgb; outside the terrain footprint FortDodge's outside values;
//   TopDown (2048^2 RGB) = the client's near albedo of those maps at the base layers' mean colours.
//   UxDirtLook.StockLook(work, tdir, tj, tdf, means, S)   stock_look: (mask RGBA, chromlum RGBA, topdown RGB, record)
//   UxDirtLook.NatLook(ng, tdf, means, base, S) / NatZones(mask, tdf, base, W, H, S, ng)   nat_look / nat_zones (--dirt-look nat, --zones nat2;
//                                                           DESIGN 24, 24.11, 24.17): the national ground on the base national's layers
//   UxDirtLook.GroundColour(ng, footprint, track, sd, m8, c8, layers, S, k)   ground_colour (--ground-colour untamed, DESIGN 24.57): the four detail
//                                                           layers tinted to the level's Untamed ground colour, ChromLum alpha and TopDown after
//                                                           (its least-squares gains: UxLstsq, numpy's dgelsd)
//   UxDirtLook.MaterialTextures / LayerMeans / CorridorMask / CorridorPoints / ClientIndex / OnClientRgb / Composite   the pieces
// Number rules (they decide bytes): float64 throughout; np.interp with precomputed slopes; scipy's exact Euclidean distance transform
// (sqrt of an integer); np.median / np.std / np.mean with numpy's pairwise sums; uint8 by truncation of clip(x * 255 + 0.5).
// np.hypot (the corridor's segment lengths) is sqrt(x * x + y * y) with every step rounded, as the reference machine's C library.
// exp / log / pow: the reference calls the C library (np.exp, np.log, v ** k). Here they are computed in double-double arithmetic
// (+ - * / only; the logarithm starts from Math.Log and takes one Newton step, so that value's last bits do not matter) and rounded
// once: the correctly rounded value, on every platform and runtime. Where the C library's result is not the correctly rounded one
// (0.1 - 0.5 % of the values) it differs from this by one unit in the last place; that reaches a byte only when a value
// x * 255 + 0.5 lies within about 1e-13 of an integer (see UNTAMED_CONVERT.md; the 12 tracks' maps equal the reference's byte for byte).
// Not ported: the previews the builder saves (assembly/dirtlook_*.png) and main() (prints a build's record).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_dirtlook.py.
    public static class UxDirtLook
    {
        public const string TOOL = "ux_dirtlook";
        /// The reference module this port mirrors (md5 of ux_dirtlook.py; the builder records it as rollout.dirt_look.tool_md5).
        public const string TOOL_MD5 = "566533afdb855a43d62ec60d4e205e91";
        public static readonly string[] LOOKS = { "stock", "untamed" };
        /// DetailMask / ChromLum / TopDown size (texel j centre: x = -S/2 + (j + 0.5) S / G).
        public const int G = 2048;
        static readonly double[] LUM = { 0.299, 0.587, 0.114 };
        /// maskScale with the neutral deformation (ReflexTerrain.shader 516).
        public static readonly double MASK_SCALE = 1.0 - Math.Min(Math.Abs(128 / 255.0 - 0.5) * 8, 1.0);
        // SX_FortDodge: signed distance (ft) to the race-corridor edge (negative inside) -> mean DetailMask rgb and ChromLum alpha
        public static readonly double[] PROFILE_SD = { -12.0, -6.0, -3.0, -1.5, -0.5, 0.5, 1.5, 3.0, 6.0, 11.5, 22.5 };
        public static readonly double[][] PROFILE_MASK =
        {
            new[] { 0.289, 0.159, 0.059 }, new[] { 0.346, 0.131, 0.063 }, new[] { 0.391, 0.077, 0.061 }, new[] { 0.422, 0.053, 0.061 },
            new[] { 0.442, 0.043, 0.064 }, new[] { 0.472, 0.035, 0.064 }, new[] { 0.513, 0.027, 0.060 }, new[] { 0.578, 0.018, 0.060 },
            new[] { 0.693, 0.009, 0.048 }, new[] { 0.799, 0.010, 0.041 }, new[] { 0.750, 0.057, 0.021 },
        };
        public static readonly double[] PROFILE_A = { 0.411, 0.405, 0.450, 0.552, 0.593, 0.553, 0.473, 0.397, 0.355, 0.329, 0.331 };
        public static readonly double[] OUTSIDE_MASK = { 0.105, 0.781, 0.0 };
        public const double OUTSIDE_A = 0.442, OUTSIDE_AFTER_FT = 30.0;
        public const double LINE_PEAK = 0.40, LINE_CENTRE_FT = -0.6, LINE_SIGMA_FT = 1.1;
        public const double VAR_TARGET = 0.268, VAR_CLIP_LO = 0.55, VAR_CLIP_HI = 1.30, A_CLIP_LO = 0.05, A_CLIP_HI = 0.75;
        /// saturate(2 a) = 0.08 = ux_terrain.UNCLAMP_DARK.
        public const double UNCLAMP_A = 0.04, LANE_MIN = 0.5;
        public const string RUTS_TEX = "ui_indoor_ruts01";
        /// The loading compound's ruts texture (UxTerrainStage.RutsTex).
        public const string COMPOUND_RUTS_TEX = "ui_ruts";
        const string PROFILE_TEXT = "SX_FortDodge (work/combined/dirtlook/probe/profile.json)";
        const string VAR_SOURCE = "topdown_occ.png / layer composite (Untamed macro brightness x occlusion)";

        /// Tests only: true computes every v ** k in double-double arithmetic (the default takes the C library's pow and recomputes the
        /// values whose byte could depend on its last bits). The maps must not depend on it.
        public static bool ExactPow;

        // ================================================================================================ double-double exp / log / pow
        static void TwoSum(double a, double b, out double s, out double e) { s = a + b; double bb = s - a; e = (a - (s - bb)) + (b - bb); }
        static void QuickTwoSum(double a, double b, out double s, out double e) { s = a + b; e = b - (s - a); }
        static void Split(double a, out double hi, out double lo) { double t = 134217729.0 * a; hi = t - (t - a); lo = a - hi; }
        static void TwoProd(double a, double b, out double p, out double e)
        {
            p = a * b;
            Split(a, out double ah, out double al); Split(b, out double bh, out double bl);
            e = ((ah * bh - p) + ah * bl + al * bh) + al * bl;
        }
        /// A double-double value hi + lo (|lo| <= ulp(hi) / 2).
        struct Dd
        {
            public double hi, lo;
            public Dd(double hi, double lo = 0) { this.hi = hi; this.lo = lo; }
            public static Dd Add(Dd a, Dd b)
            {
                TwoSum(a.hi, b.hi, out double s, out double e); TwoSum(a.lo, b.lo, out double t, out double f);
                e += t; QuickTwoSum(s, e, out s, out e);
                e += f; QuickTwoSum(s, e, out s, out e);
                return new Dd(s, e);
            }
            public static Dd Mul(Dd a, Dd b)
            {
                TwoProd(a.hi, b.hi, out double p, out double e);
                e += a.hi * b.lo + a.lo * b.hi;
                QuickTwoSum(p, e, out p, out e);
                return new Dd(p, e);
            }
            public static Dd Mul(Dd a, double b)
            {
                TwoProd(a.hi, b, out double p, out double e);
                e += a.lo * b;
                QuickTwoSum(p, e, out p, out e);
                return new Dd(p, e);
            }
            public static Dd Div(Dd a, double b)
            {
                double q1 = a.hi / b;
                TwoProd(q1, b, out double p, out double e);
                double q2 = (((a.hi - p) - e) + a.lo) / b;
                QuickTwoSum(q1, q2, out q1, out q2);
                return new Dd(q1, q2);
            }
            public Dd Scale(double pow2) => new Dd(hi * pow2, lo * pow2);       // exact for a power of two
        }
        static readonly Dd LN2 = new Dd(BitConverter.Int64BitsToDouble(0x3FE62E42FEFA39EFL), BitConverter.Int64BitsToDouble(0x3C7ABC9E3B39803FL));
        static double Pow2(int k) => BitConverter.Int64BitsToDouble((long)(k + 1023) << 52);

        /// e^x as a double-double (|x| < 700): x = k ln 2 + r, e^(r / 512) - 1 by its Taylor series, squared nine times.
        static Dd ExpDd(Dd x)
        {
            int k = (int)Math.Floor(x.hi / LN2.hi + 0.5);
            var r = Dd.Add(x, Dd.Mul(LN2, -(double)k)).Scale(1.0 / 512);
            var s = new Dd(1.0);
            for (int n = 10; n >= 2; n--) s = Dd.Add(new Dd(1.0), Dd.Div(Dd.Mul(r, s), n));
            var p = Dd.Mul(r, s);                                                // e^r - 1
            for (int i = 0; i < 9; i++) p = Dd.Add(p.Scale(2.0), Dd.Mul(p, p));  // (1 + p)^2 - 1
            return Dd.Add(new Dd(1.0), p).Scale(Pow2(k));
        }
        /// ln x as a double-double (x > 0, finite): one Newton step from the C library's value (y0 + d - d^2/2 + d^3/3, d = x e^-y0 - 1;
        /// the result does not depend on y0's last bits).
        static Dd LogDd(double x)
        {
            double y0 = Math.Log(x);
            var d = Dd.Add(Dd.Mul(ExpDd(new Dd(-y0)), x), new Dd(-1.0));
            double dd = d.hi;
            var corr = Dd.Add(d, new Dd(dd * dd * (-0.5 + dd / 3.0)));
            return Dd.Add(new Dd(y0), corr);
        }
        /// exp(x), log(x), x ** k rounded once from the double-double value (see the header).
        public static double ExpExact(double x) { if (x == 0) return 1.0; var e = ExpDd(new Dd(x)); return e.hi + e.lo; }
        public static double LogExact(double x) { if (x == 1.0) return 0.0; var l = LogDd(x); return l.hi + l.lo; }
        public static double PowExact(double x, double k)
        {
            if (k == 0.0 || x == 1.0) return 1.0;
            if (k == 1.0) return x;
            var e = ExpDd(Dd.Mul(LogDd(x), k));
            return e.hi + e.lo;
        }
        /// np.hypot(x, y) for the segment lengths of the corridor (a few ft: no overflow or underflow): the reference machine's C
        /// library returns sqrt(x * x + y * y) with every step rounded (measured on 200,000 pairs: all equal; the correctly rounded
        /// value differs from it by one unit in the last place on 16 % of them).
        public static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);

        // ================================================================================================ small pieces
        /// material_textures(mat_bytes): HF material bytes -> (shader, the texture names in sampler order, {param: its values}).
        public static (string shader, List<string> textures, List<KeyValuePair<string, double[]>> parameters) MaterialTextures(byte[] material)
        {
            string x = new UxBxml(material).ToXml();
            var sh = Regex.Match(x, "<Shaders asset=\"([^\"]+)\"", RegexOptions.CultureInvariant);
            var pars = new List<KeyValuePair<string, double[]>>();
            foreach (Match m in Regex.Matches(x, "<Parameter name=\"([^\"]+)\"[^>]*>([^<]+)</Parameter>", RegexOptions.CultureInvariant))
            {
                var parts = m.Groups[2].Value.Split(',');
                var v = new double[parts.Length];
                for (int i = 0; i < parts.Length; i++) v[i] = UxJson.ParseDouble(parts[i].Trim());
                int at = pars.FindIndex(kv => kv.Key == m.Groups[1].Value);
                var row = new KeyValuePair<string, double[]>(m.Groups[1].Value, v);
                if (at >= 0) pars[at] = row; else pars.Add(row);
            }
            var texs = new List<string>();
            foreach (Match m in Regex.Matches(x, "<Texture textureName=\"([^\"]+)\"", RegexOptions.CultureInvariant)) texs.Add(m.Groups[1].Value);
            return (sh.Success ? sh.Groups[1].Value : null, texs, pars);
        }

        static readonly byte[] PC_DXT3 = { (byte)'D', (byte)'X', (byte)'T', (byte)'3' };
        /// _decode(data): mip 0 of a DXT texture as (h, w, 4) uint8 (the reference divides by 255).
        internal static UxImage Decode(byte[] data)
        {
            var t = new UxPcTexture(data);
            var (_, w, h, f) = t.recs[0];
            string name = UxTex.Fmt(f, UxTex.PC_DXT1) ? "DXT1" : UxTex.Fmt(f, UxTex.PC_DXT5) ? "DXT4_5" : UxTex.Fmt(f, PC_DXT3) ? "DXT2_3" : null;
            if (name == null) throw new UxException("texture format " + UxBin.Hex(f) + " is not DXT");
            int bpb = name == "DXT1" ? 8 : 16, need = (w / 4) * (h / 4) * bpb;
            UxBin.Require(t.entries[0].Length >= need, "texture mip 0 is shorter than its blocks");
            return UxTex.DecodeBlocks(new UxBlocks(UxBin.Slice(t.entries[0], 0, need), h / 4, w / 4, bpb), name);
        }
        /// layer_means(texture_bytes): [bytes of slots 1..4] -> 4 x 3 mean colours (mip 0, raw texel values), row-major. The mean along
        /// axis 0 of an (n, 3) array: numpy adds row by row.
        public static double[] LayerMeans(IList<byte[]> textures)
        {
            var o = new double[textures.Count * 3];
            for (int t = 0; t < textures.Count; t++)
            {
                var im = Decode(textures[t]);
                double s0 = 0, s1 = 0, s2 = 0; int n = im.w * im.h; var d = im.data;
                for (int i = 0, p = 0; i < n; i++, p += im.c) { s0 += d[p] / 255.0; s1 += d[p + 1] / 255.0; s2 += d[p + 2] / 255.0; }
                o[t * 3] = s0 / n; o[t * 3 + 1] = s1 / n; o[t * 3 + 2] = s2 / n;
            }
            return o;
        }

        /// client_index(n_src, S): the nearest source index per client texel. The client maps uv 0..1 over the HF pixel centres
        /// (x = -S/2 .. S/2), texel j centre x = -S/2 + (j + 0.5) S / G. DESIGN 24: the stage grids span S + 1 ft (a national:
        /// 2,048 ft for S = 2047; 1024 / 512 for the stadiums).
        public static int[] ClientIndex(int nSrc, double S = 1023.0)
        {
            var o = new int[G]; double E = S + 1.0, res = E / nSrc;
            for (int j = 0; j < G; j++)
            {
                double x = -S / 2 + (j + 0.5) * S / G;
                double v = UxNp.Round((x + E / 2) / res - 0.5);
                o[j] = v < 0 ? 0 : v > nSrc - 1 ? nSrc - 1 : (int)v;
            }
            return o;
        }
        /// on_client(_png(path)): a square RGB picture on the client grid as float64 / 255 (G x G x 3, row-major).
        public static double[] OnClientRgb(UxImage im, double S = 1023.0)
        {
            UxBin.Require(im.c == 3 && im.w == im.h, "on_client: a square RGB picture was expected");
            var ix = ClientIndex(im.h, S); var o = new double[G * G * 3];
            for (int r = 0; r < G; r++)
                for (int c = 0; c < G; c++)
                {
                    int s = (ix[r] * im.w + ix[c]) * 3, d = (r * G + c) * 3;
                    o[d] = im.data[s] / 255.0; o[d + 1] = im.data[s + 1] / 255.0; o[d + 2] = im.data[s + 2] / 255.0;
                }
            return o;
        }

        // ---- ux_verify_race.load_track / race_sections / corridor_points, as far as corridor_mask needs them
        sealed class Node { public double[] c, OL, OR; }
        /// np.round(np.linspace(-1, 1, 41), 3).
        static double[] Fractions()
        {
            var f = new double[41]; double step = 2.0 / 40;
            for (int i = 0; i < 41; i++) { double y = i == 40 ? 1.0 : i * step + -1.0; f[i] = UxNp.Round(y * 1000.0) / 1000.0; }
            return f;
        }
        /// corridor_mask(tdf_bytes, S, n): the race corridor (every race section at 41 lateral fractions of the outer edges, 0.5 ft
        /// steps) on the n-grid, closed (ndimage.binary_closing, 3 iterations of the 4-connected structure, border 0).
        /// tdf null (FREESTYLE.md: a free-ride build has no race line): an empty corridor.
        /// allWhenNoChute (an event course's zones, NatZones eventLap): a tdf with no kind-4 chute takes every section as its race sections (the
        /// supermoto / opencross lap and its side sections); with a chute, or false (every other caller), the chutes and what they reach as before.
        public static bool[] CorridorMask(byte[] tdf, double S, int n = G, bool allWhenNoChute = false)
        {
            if (tdf == null) return new bool[n * n];
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out _, out var secs);
            int ns = secs.Count;
            var kind = new uint[ns]; var next = new List<int>[ns]; var nodes = new List<Node>[ns];
            for (int si = 0; si < ns; si++)
            {
                byte[] k = UxTdf07.First(secs[si].fields, 17);
                kind[si] = k != null ? UxTdf07.U32(k) : 0;
                next[si] = new List<int>();
                foreach (uint x in UxTdf07.Links(secs[si], 14)) if (x < ns) next[si].Add((int)x);
                nodes[si] = new List<Node>();
                foreach (var nd in secs[si].nodes)
                {
                    var nf = UxTdf07.NodeDict(nd.GetRange(1, nd.Count - 1));
                    double[] c = UxTdf07.Vec3(UxTdf07.Field(nf, 21)), L = UxTdf07.Vec3(UxTdf07.Field(nf, 22)), R = UxTdf07.Vec3(UxTdf07.Field(nf, 23));
                    nodes[si].Add(new Node { c = c, OL = nf.TryGetValue(44, out var ol) ? UxTdf07.Vec3(ol) : L, OR = nf.TryGetValue(45, out var or) ? UxTdf07.Vec3(or) : R });
                }
            }
            // race_sections: the chutes (kind bit 4) and everything their next links reach
            var race = new List<int>(); var todo = new List<int>();
            for (int si = 0; si < ns; si++) if ((kind[si] & 4) != 0) todo.Add(si);
            if (allWhenNoChute && todo.Count == 0) for (int si = 0; si < ns; si++) todo.Add(si);
            for (int q = 0; q < todo.Count; q++)
            {
                int s = todo[q];
                if (race.Contains(s)) continue;
                race.Add(s);
                foreach (int x in next[s]) if (!race.Contains(x)) todo.Add(x);
            }
            double cs = S / n; const double step = 0.5;
            var t = new bool[n * n];
            void Mark(double x, double z)
            {
                double cc = Math.Floor((x + S / 2) / cs), rr = Math.Floor((S / 2 - z) / cs);
                if (cc >= 0 && cc < n && rr >= 0 && rr < n) t[(int)rr * n + (int)cc] = true;
            }
            var fr = Fractions();
            foreach (int s in race)
            {
                var N = nodes[s];
                if (N.Count < 2) continue;
                var px = new double[N.Count]; var pz = new double[N.Count];
                foreach (double f in fr)
                {
                    for (int i = 0; i < N.Count; i++)
                    {   // lateral_point(n, f, outer)
                        var c = N[i].c;
                        if (f >= 0) { px[i] = c[0] + (N[i].OR[0] - c[0]) * f; pz[i] = c[2] + (N[i].OR[2] - c[2]) * f; }
                        else { px[i] = c[0] + (N[i].OL[0] - c[0]) * -f; pz[i] = c[2] + (N[i].OL[2] - c[2]) * -f; }
                    }
                    for (int i = 0; i + 1 < N.Count; i++)
                    {   // dense(P, step)
                        double dx = px[i + 1] - px[i], dz = pz[i + 1] - pz[i];
                        int k = Math.Max(1, (int)Math.Ceiling(Hypot(dx, dz) / step));
                        for (int j = 0; j < k; j++) { double u = (double)j / k; Mark(px[i] + u * dx, pz[i] + u * dz); }
                    }
                    Mark(px[N.Count - 1], pz[N.Count - 1]);
                }
            }
            for (int i = 0; i < 3; i++) t = Morph(t, n, n, true);
            for (int i = 0; i < 3; i++) t = Morph(t, n, n, false);
            return t;
        }
        /// ux_verify_race.corridor_points(race_sections(secs), step, fractions = np.round(np.linspace(-1, 1, nfrac), 3)): the (x, z) samples
        /// every `step` ft along every race section at each lateral fraction of the outer edges, flattened, in the reference's order
        /// (section by race_sections order, fraction, segment, sample; each polyline's last point appended).
        public static double[] CorridorPoints(byte[] tdf, double step, int nfrac)
        {
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out _, out var secs);
            int ns = secs.Count;
            var kind = new uint[ns]; var next = new List<int>[ns]; var nodes = new List<Node>[ns];
            for (int si = 0; si < ns; si++)
            {
                byte[] k = UxTdf07.First(secs[si].fields, 17);
                kind[si] = k != null ? UxTdf07.U32(k) : 0;
                next[si] = new List<int>();
                foreach (uint x in UxTdf07.Links(secs[si], 14)) if (x < ns) next[si].Add((int)x);
                nodes[si] = new List<Node>();
                foreach (var nd in secs[si].nodes)
                {
                    var nf = UxTdf07.NodeDict(nd.GetRange(1, nd.Count - 1));
                    double[] c = UxTdf07.Vec3(UxTdf07.Field(nf, 21)), L = UxTdf07.Vec3(UxTdf07.Field(nf, 22)), R = UxTdf07.Vec3(UxTdf07.Field(nf, 23));
                    nodes[si].Add(new Node { c = c, OL = nf.TryGetValue(44, out var ol) ? UxTdf07.Vec3(ol) : L, OR = nf.TryGetValue(45, out var or) ? UxTdf07.Vec3(or) : R });
                }
            }
            var race = new List<int>(); var todo = new List<int>();
            for (int si = 0; si < ns; si++) if ((kind[si] & 4) != 0) todo.Add(si);
            for (int q = 0; q < todo.Count; q++)
            {
                int s = todo[q];
                if (race.Contains(s)) continue;
                race.Add(s);
                foreach (int x in next[s]) if (!race.Contains(x)) todo.Add(x);
            }
            var fr = new double[nfrac]; double fstep = 2.0 / (nfrac - 1);
            for (int i = 0; i < nfrac; i++) { double y = i == nfrac - 1 ? 1.0 : i * fstep + -1.0; fr[i] = UxNp.Round(y * 1000.0) / 1000.0; }
            var o = new List<double>();
            foreach (int s in race)
            {
                var N = nodes[s];
                if (N.Count < 2) continue;
                var px = new double[N.Count]; var pz = new double[N.Count];
                foreach (double f in fr)
                {
                    for (int i = 0; i < N.Count; i++)
                    {
                        var c = N[i].c;
                        if (f >= 0) { px[i] = c[0] + (N[i].OR[0] - c[0]) * f; pz[i] = c[2] + (N[i].OR[2] - c[2]) * f; }
                        else { px[i] = c[0] + (N[i].OL[0] - c[0]) * -f; pz[i] = c[2] + (N[i].OL[2] - c[2]) * -f; }
                    }
                    for (int i = 0; i + 1 < N.Count; i++)
                    {
                        double dx = px[i + 1] - px[i], dz = pz[i + 1] - pz[i];
                        int k = Math.Max(1, (int)Math.Ceiling(Hypot(dx, dz) / step));
                        for (int j = 0; j < k; j++) { double u = (double)j / k; o.Add(px[i] + u * dx); o.Add(pz[i] + u * dz); }
                    }
                    o.Add(px[N.Count - 1]); o.Add(pz[N.Count - 1]);
                }
            }
            return o.ToArray();
        }

        /// One binary dilation / erosion with the 4-connected structure, border value 0.
        static bool[] Morph(bool[] a, int h, int w, bool dilate)
        {
            var o = new bool[h * w];
            for (int r = 0; r < h; r++)
                for (int c = 0; c < w; c++)
                {
                    int i = r * w + c;
                    bool up = r > 0 && a[i - w], dn = r + 1 < h && a[i + w], lf = c > 0 && a[i - 1], rt = c + 1 < w && a[i + 1];
                    o[i] = dilate ? a[i] || up || dn || lf || rt : a[i] && up && dn && lf && rt;
                }
            return o;
        }

        /// Squared distance (in cells) of every element to the nearest element where mask is false (scipy's distance_transform_edt is
        /// the square root of it); 0 where mask is false.
        static int[] Edt2(bool[] mask, int n)
        {
            UxNd.DistanceTransformEdt(mask, n, n, out int[] row, out int[] col);
            var o = new int[n * n];
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    int i = r * n + c;
                    // a mask with no background element (an empty race corridor: a freestyle world has no race line): scipy measures to a
                    // phantom feature at (-1, 0)
                    int fr = row[i] < 0 ? -1 : row[i], fc = row[i] < 0 ? 0 : col[i];
                    int dr = fr - r, dc = fc - c;
                    o[i] = dr * dr + dc * dc;
                }
            return o;
        }

        /// np.interp(x, xp, fp) with the slopes numpy precomputes when there are more samples than points.
        static double Interp(double x, double[] xp, double[] fp, double[] slopes)
        {
            int n = xp.Length;
            if (x > xp[n - 1]) return fp[n - 1];
            if (x < xp[0]) return fp[0];
            int j = 0;
            while (j + 1 < n && xp[j + 1] <= x) j++;                                // xp[j] <= x < xp[j + 1]
            if (j == n - 1 || xp[j] == x) return fp[j];
            return slopes[j] * (x - xp[j]) + fp[j];
        }
        static double[] Slopes(double[] xp, double[] fp)
        {
            var s = new double[xp.Length - 1];
            for (int i = 0; i + 1 < xp.Length; i++) s[i] = (fp[i + 1] - fp[i]) / (xp[i + 1] - xp[i]);
            return s;
        }
        static double Clip(double v, double lo, double hi) => Math.Min(Math.Max(v, lo), hi);
        static byte U8(double v) => (byte)Clip(v * 255 + 0.5, 0, 255);

        /// composite(mask, cl, means) of one texel: the client's near albedo with each layer at its mean colour
        /// (ReflexTerrain.shader 578-651, no ruts). m0..m2: the mask bytes, line / alpha: the ChromLum rgb and alpha bytes.
        public static void Composite(byte m0, byte m1, byte m2, byte line, byte alpha, double[] means, double[] rgb)
        {
            double w0 = Clip(m0 / 255.0 * MASK_SCALE, 0, 1), w1 = Clip(m1 / 255.0 * MASK_SCALE, 0, 1), w2 = Clip(m2 / 255.0 * MASK_SCALE, 0, 1);
            double a = alpha / 255.0, cl = line / 255.0;
            double f = Clip(2 * a, 0, 1), g = Clip(a - 0.5, 0, 1);
            for (int c = 0; c < 3; c++)
            {
                double det = means[c];
                det = det * (1 - w0) + means[3 + c] * w0;
                det = det * (1 - w1) + means[6 + c] * w1;
                det = det * (1 - w2) + means[9 + c] * w2;
                rgb[c] = (det + 0.25 * cl) * f + g;
            }
        }

        /// What StockLook returns: the three maps (G x G, row-major) and the record.
        public sealed class Maps
        {
            /// DetailMask RGBA (alpha 0), ChromLum RGBA (rgb = the edge line, a = the luminance factor / 2), TopDown RGB.
            public byte[] mask, chromlum, topdown;
            public JObj rec;
            /// Diagnostics for the tests: the corridor / lane / track masks and the footprint on the client grid, the signed distance (ft).
            /// v = the clipped macro brightness ratio (null without the terrain stage's pictures).
            public bool[] corridor, lanes, track; public byte[] footprint; public double[] sd, v;
            /// ... and the exact variation numbers (the record rounds them): the track median, std(log v), the exponent; NaN = none.
            public double median = double.NaN, stdLog = double.NaN, exponent = double.NaN; public long powExact;
            /// --ground-colour untamed: the tinted layers and the rest of GroundColour's result (the builder's terrain textures and part look).
            public Ground ground;
        }

        // ================================================================================================ stock_look
        /// stock_look(tdir, tj, tdf_bytes, means, S): tdir = the terrain stage folder of the work store (footprint.npy, detailmask.png,
        /// topdown_occ.png), tj = its terrain.json, tdf = the build's Reflex tdf, means = LayerMeans of the base's four detail textures.
        public static Maps StockLook(UxWork work, string tdir, JObj tj, byte[] tdf, double[] means, double S = 1023.0, Action<string> log = null, int threads = 0,
            CancellationToken cancel = default, bool diagnostics = false)
        {
            UxBin.Require(means != null && means.Length == 12, "stock_look: the mean colours of four layers are needed");
            const int GG = G * G; double cs = S / G;
            var b255 = new double[256]; for (int i = 0; i < 256; i++) b255[i] = i / 255.0;
            // ---- the footprint and the track
            double[] fpSrc = UxEntities.ReadNpy(work.ReadBytes(tdir + "/footprint.npy"), out int[] fshape);
            UxBin.Require(fshape.Length == 2 && fshape[0] == fshape[1], "footprint.npy: a square grid was expected");
            var fix = ClientIndex(fshape[0], S);
            var fp = new byte[GG];
            for (int r = 0; r < G; r++) for (int c = 0; c < G; c++) fp[r * G + c] = (byte)fpSrc[fix[r] * fshape[0] + fix[c]];
            fpSrc = null;
            cancel.ThrowIfCancellationRequested();
            bool[] corr = CorridorMask(tdf, S);
            var ground = tj?.Get("ground") as JObj;
            string ch = null;
            if (UxJson.Get(ground, "tmask", "channel_layers") is JObj chl)
                foreach (var kv in chl.items) if (kv.Value as string == RUTS_TEX || kv.Value as string == COMPOUND_RUTS_TEX) { ch = kv.Key; break; }
            UxImage dm = work.Exists(tdir + "/detailmask.png") ? UxImaging.ReadPngRgb(work.ReadBytes(tdir + "/detailmask.png")) : null;
            int[] dix = null;
            if (dm != null) { UxBin.Require(dm.w == dm.h, "detailmask.png is not square"); dix = ClientIndex(dm.h, S); }
            bool[] lanes = null;
            if (ch != null && dm != null)
            {
                int k = "RGB".IndexOf(ch, StringComparison.Ordinal);
                if (k < 0 || ch.Length != 1) throw new UxException("the ruts channel '" + ch + "' is not R, G or B");
                lanes = new bool[GG];
                for (int r = 0; r < G; r++)
                    for (int c = 0; c < G; c++)
                        lanes[r * G + c] = b255[dm.data[(dix[r] * dm.w + dix[c]) * 3 + k]] > LANE_MIN && fp[r * G + c] == 1;
            }
            var track = new bool[GG]; long corrPx = 0, lanesPx = 0, lanesOut = 0, trackPx = 0;
            for (int i = 0; i < GG; i++)
            {
                bool l = lanes != null && lanes[i];
                track[i] = corr[i] || l;
                if (corr[i]) corrPx++; if (l) { lanesPx++; if (!corr[i]) lanesOut++; }
                if (track[i]) trackPx++;
            }
            if (trackPx == 0 || trackPx == GG) throw new UxException("dirt look: the track region is " + (trackPx == 0 ? "empty" : "the whole grid"));
            cancel.ThrowIfCancellationRequested();
            // ---- signed distance to the track edge (negative inside), the distance outside the footprint: three transforms
            var notTrack = new bool[GG]; var notFoot = new bool[GG]; long foot = 0;
            for (int i = 0; i < GG; i++) { notTrack[i] = !track[i]; notFoot[i] = fp[i] != 1; if (fp[i] == 1) foot++; }
            if (foot == 0) throw new UxException("dirt look: the terrain footprint is empty");
            int[] d2out = null, d2in = null, d2foot = null;
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            Parallel.Invoke(po, () => d2out = Edt2(notTrack, G), () => d2in = Edt2(track, G), () => d2foot = Edt2(notFoot, G));
            notTrack = null; notFoot = null;
            var sd = new double[GG];
            for (int i = 0; i < GG; i++) sd[i] = Math.Sqrt(d2out[i]) * cs - Math.Sqrt(d2in[i]) * cs;
            d2out = null; d2in = null;
            // ---- Untamed macro brightness x occlusion: topdown_occ / the layer composite ux_terrain made it from
            JObj varRec = null; double[] v = null; double kexp = 0; bool hasVar = false;
            double medOut = double.NaN, slOut = double.NaN;
            var lm = ground?.Get("layer_means") as JObj;
            if (dm != null && work.Exists(tdir + "/topdown_occ.png") && lm != null && lm.Has("base") && lm.Has("dirt_r") && lm.Has("dirt_g") && lm.Has("dirt_b"))
            {
                var occ = UxImaging.ReadPngRgb(work.ReadBytes(tdir + "/topdown_occ.png"));
                UxBin.Require(occ.w == occ.h, "topdown_occ.png is not square");
                var oix = ClientIndex(occ.h, S);
                double[] V3(string key) { var l = UxJson.Arr(lm.Get(key)); return new[] { UxJson.Num(l[0]), UxJson.Num(l[1]), UxJson.Num(l[2]) }; }
                double[] cb = V3("base"), c0 = V3("dirt_r"), c1 = V3("dirt_g"), c2 = V3("dirt_b");
                v = new double[GG]; long onN = 0, innerN = 0;
                Parallel.For(0, G, po, r =>
                {
                    for (int c = 0; c < G; c++)
                    {
                        int so = (oix[r] * occ.w + oix[c]) * 3, sm = (dix[r] * dm.w + dix[c]) * 3;
                        double o = ((b255[occ.data[so]] + b255[occ.data[so + 1]]) + b255[occ.data[so + 2]]) / 3.0;
                        double d0 = b255[dm.data[sm]], d1 = b255[dm.data[sm + 1]], d2 = b255[dm.data[sm + 2]];
                        double x0 = cb[0], x1 = cb[1], x2 = cb[2];
                        x0 = x0 * (1 - d0) + c0[0] * d0; x1 = x1 * (1 - d0) + c0[1] * d0; x2 = x2 * (1 - d0) + c0[2] * d0;
                        x0 = x0 * (1 - d1) + c1[0] * d1; x1 = x1 * (1 - d1) + c1[1] * d1; x2 = x2 * (1 - d1) + c1[2] * d1;
                        x0 = x0 * (1 - d2) + c2[0] * d2; x1 = x1 * (1 - d2) + c2[1] * d2; x2 = x2 * (1 - d2) + c2[2] * d2;
                        v[r * G + c] = (o + 1e-3) / (((x0 + x1) + x2) / 3.0 + 1e-3);    // the ratio
                    }
                });
                for (int i = 0; i < GG; i++) { if (fp[i] == 1) { if (track[i]) onN++; if (sd[i] < -4) innerN++; } }
                double med = 1.0;
                if (onN > 0)
                {
                    var sel = new double[onN]; long q = 0;
                    for (int i = 0; i < GG; i++) if (track[i] && fp[i] == 1) sel[q++] = v[i];
                    med = UxImaging.MedianInPlace(sel);
                }
                double div = Math.Max(med, 1e-3);
                for (int i = 0; i < GG; i++) v[i] = Clip(v[i] / div, VAR_CLIP_LO, VAR_CLIP_HI);
                double sl = 0.0;
                if (innerN > 0)
                {   // np.log(v[inner]).std(): the mean and the mean square deviation by pairwise sums
                    var lg = new double[innerN]; long q = 0;
                    for (int i = 0; i < GG; i++) if (sd[i] < -4 && fp[i] == 1) lg[q++] = v[i];
                    Parallel.For(0, (int)((innerN + 4095) / 4096), po, blk =>
                    {
                        long hi = Math.Min(innerN, (blk + 1) * 4096L);
                        for (long i = blk * 4096L; i < hi; i++) lg[i] = LogExact(lg[i]);
                    });
                    double mean = UxNp.Sum(lg, 0, lg.Length) / innerN;
                    for (long i = 0; i < innerN; i++) { double x = lg[i] - mean; lg[i] = x * x; }
                    sl = Math.Sqrt(UxNp.Sum(lg, 0, lg.Length) / innerN);
                }
                kexp = sl > 1e-6 ? Math.Min(1.0, VAR_TARGET / sl) : 0.0;
                hasVar = true; medOut = med; slOut = sl;
                varRec = new JObj().Set("source", VAR_SOURCE).Set("track_median", UxNp.PyRound(med, 4)).Set("clip", new List<object> { VAR_CLIP_LO, VAR_CLIP_HI })
                    .Set("std_log", UxNp.PyRound(sl, 4)).Set("exponent", UxNp.PyRound(kexp, 4)).Set("target_std_log", VAR_TARGET);
            }
            cancel.ThrowIfCancellationRequested();
            // ---- the maps
            double[][] mcol = new double[3][], mslope = new double[3][];
            for (int k = 0; k < 3; k++) { mcol[k] = new double[PROFILE_SD.Length]; for (int i = 0; i < PROFILE_SD.Length; i++) mcol[k][i] = PROFILE_MASK[i][k]; mslope[k] = Slopes(PROFILE_SD, mcol[k]); }
            double[] aslope = Slopes(PROFILE_SD, PROFILE_A);
            var m8 = new byte[GG * 4]; var c8 = new byte[GG * 4];
            byte outA = U8(OUTSIDE_A), unclampA = U8(UNCLAMP_A);
            byte[] outM = { U8(OUTSIDE_MASK[0]), U8(OUTSIDE_MASK[1]), U8(OUTSIDE_MASK[2]) };
            long exact = 0; bool allExact = ExactPow;
            Parallel.For(0, G, po, () => 0L, (r, state, nExact) =>
            {
                for (int c = 0; c < G; c++)
                {
                    int i = r * G + c; double s = sd[i];
                    // FortDodge's outside values only well outside the terrain footprint
                    bool outside = fp[i] == 0 && Math.Sqrt(d2foot[i]) * cs > OUTSIDE_AFTER_FT;
                    if (outside) { m8[4 * i] = outM[0]; m8[4 * i + 1] = outM[1]; m8[4 * i + 2] = outM[2]; }
                    else for (int k = 0; k < 3; k++) m8[4 * i + k] = U8(Interp(s, PROFILE_SD, mcol[k], mslope[k]));
                    byte ln = 0;
                    if (fp[i] == 1)
                    {
                        double u = (s - LINE_CENTRE_FT) / LINE_SIGMA_FT, arg = -0.5 * (u * u);
                        if (arg >= -7.0) ln = U8(LINE_PEAK * ExpExact(arg));           // below: 0.4 e^-7 x 255 + 0.5 < 1
                    }
                    c8[4 * i] = ln; c8[4 * i + 1] = ln; c8[4 * i + 2] = ln;
                    byte ab;
                    if (fp[i] == 2) ab = unclampA;
                    else if (outside) ab = outA;
                    else
                    {
                        double a = Interp(s, PROFILE_SD, PROFILE_A, aslope);
                        if (hasVar && kexp != 0.0)
                        {
                            double x = v[i];
                            if (kexp == 1.0) a = a * x;
                            else if (allExact) { a = a * PowExact(x, kexp); nExact++; }
                            else
                            {
                                double t = Clip(a * Math.Pow(x, kexp), A_CLIP_LO, A_CLIP_HI) * 255 + 0.5;
                                if (Math.Abs(t - Math.Round(t)) < 1e-6) { a = a * PowExact(x, kexp); nExact++; }      // the byte could hang on pow's last bits
                                else a = a * Math.Pow(x, kexp);
                            }
                        }
                        ab = U8(Clip(a, A_CLIP_LO, A_CLIP_HI));
                    }
                    c8[4 * i + 3] = ab;
                }
                return nExact;
            }, n => Interlocked.Add(ref exact, n));
            d2foot = null;
            cancel.ThrowIfCancellationRequested();
            // ---- TopDown = the near albedo of the maps; the record's luminances
            var td8 = new byte[GG * 3];
            long nTrack = 0, nOff = 0, nOn = 0;
            for (int i = 0; i < GG; i++)
                if (fp[i] == 1) { nOn++; if (track[i]) nTrack++; else if (sd[i] <= 30) nOff++; }
            var lumTrack = new double[nTrack]; var lumOff = new double[nOff]; var fac = new double[nOn];
            long qt = 0, qo = 0, qn = 0; var rgb = new double[3];
            for (int i = 0; i < GG; i++)
            {
                Composite(m8[4 * i], m8[4 * i + 1], m8[4 * i + 2], c8[4 * i], c8[4 * i + 3], means, rgb);
                td8[3 * i] = U8(rgb[0]); td8[3 * i + 1] = U8(rgb[1]); td8[3 * i + 2] = U8(rgb[2]);
                if (fp[i] != 1) continue;
                fac[qn++] = Clip(b255[unchecked((byte)(2 * c8[4 * i + 3]))], 0, 1);              // 2 * uint8 wraps in numpy
                bool tr = track[i];
                if (!tr && !(sd[i] <= 30)) continue;
                long m = tr ? nTrack : nOff;
                // alb[sel] @ LUM (cblas_dgemv on an (m, 3) matrix: UxNp.MatVec3's chains)
                double l = m == 1 ? UxNp.Fma(rgb[2], LUM[2], UxNp.Fma(rgb[1], LUM[1], rgb[0] * LUM[0])) : UxNp.Fma(rgb[2], LUM[2], UxNp.Fma(rgb[0], LUM[0], rgb[1] * LUM[1]));
                if (tr) lumTrack[qt++] = l; else lumOff[qo++] = l;
            }
            if (nOff == 0 || nOn == 0) throw new UxException("dirt look: no off-track ground on the footprint");
            var lmr = new List<object>();
            for (int t = 0; t < 4; t++) lmr.Add(new List<object> { UxNp.PyRound(means[t * 3], 4), UxNp.PyRound(means[t * 3 + 1], 4), UxNp.PyRound(means[t * 3 + 2], 4) });
            long f0 = 0, f1 = 0, f2 = 0; for (int i = 0; i < GG; i++) { if (fp[i] == 0) f0++; else if (fp[i] == 1) f1++; else if (fp[i] == 2) f2++; }
            var rec = new JObj().Set("look", "stock").Set("grid", (long)G).Set("S_ft", S).Set("profile", PROFILE_TEXT)
                .Set("track", new JObj().Set("corridor_px", corrPx).Set("lanes_channel", ch).Set("lanes_px", lanesPx).Set("lanes_outside_corridor_px", lanesOut).Set("track_px", trackPx))
                .Set("line", new JObj().Set("peak", LINE_PEAK).Set("centre_ft", LINE_CENTRE_FT).Set("sigma_ft", LINE_SIGMA_FT))
                .Set("variation", varRec).Set("layer_means", lmr)
                .Set("footprint_px", new JObj().Set("0", f0).Set("1", f1).Set("2", f2))
                .Set("near_lum_track", nTrack > 0 ? (object)UxNp.PyRound(UxNp.Sum(lumTrack, 0, lumTrack.Length) / nTrack, 4) : null)
                .Set("near_lum_offtrack", UxNp.PyRound(UxNp.Sum(lumOff, 0, lumOff.Length) / nOff, 4))
                .Set("chromlum_factor_footprint", UxNp.PyRound(UxNp.Sum(fac, 0, fac.Length) / nOn, 4));
            string N(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            log?.Invoke("dirt look stock: track " + N(trackPx) + " px (corridor " + N(corrPx) + ", lanes " + (ch ?? "None") + " " + N(lanesPx) + "), near lum track " +
                UxJson.Dumps(rec.Get("near_lum_track"), -1) + " off-track " + UxJson.Dumps(rec.Get("near_lum_offtrack"), -1) + ", ChromLum factor " +
                UxJson.Dumps(rec.Get("chromlum_factor_footprint"), -1) + (varRec != null ? ", variation exponent " + UxJson.Dumps(varRec.Get("exponent"), -1) : ""));
            var res = new Maps { mask = m8, chromlum = c8, topdown = td8, rec = rec, median = medOut, stdLog = slOut, exponent = hasVar ? kexp : double.NaN, powExact = exact };
            if (diagnostics) { res.corridor = corr; res.lanes = lanes; res.track = track; res.footprint = fp; res.sd = sd; res.v = v; }
            return res;
        }

        // ================================================================================================ national ground (DESIGN 24)
        /// The md5 of the nationals reference's ux_dirtlook.py: a national build records it as rollout.dirt_look.tool_md5 (the stadiums keep
        /// TOOL_MD5, the freestyle snapshot's).
        public const string TOOL_MD5_NAT = "4e193e726e4ced7f07493fabffc2942b";
        /// The outdoor freestyle worlds' ux_dirtlook.py (the fmxworld tools: the nationals' + its extra groove material).
        public const string TOOL_MD5_FMXW = "39d346240ff3ee84b43354a9674eb9e7";
        /// NAT_PROFILES[base]: the base national's DetailMask / ChromLum profile by signed distance to the course edge (work/nationals/dirtlook).
        public sealed class NatProfile
        {
            public string[] layerKeys, layerNames;
            public int grass, rock, dirt;
            public double[] sd, trackR, grassCap, a, rockW, clRgb;
            public double grassMax, aStdLog;
            public string source;
        }
        public static readonly Dictionary<string, NatProfile> NAT_PROFILES = new Dictionary<string, NatProfile>(StringComparer.Ordinal)
        {
            { "NAT_Bedford", new NatProfile
            {
                layerKeys = new[] { "base", "R", "G", "B" },
                layerNames = new[] { "NAT_BE_Dirt01 (track dirt)", "NAT_BE_Dirt02 (dirt variant)", "NAT_BE_B_RockTerrain", "NAT_BE_B_Grass01" },
                grass = 2, rock = 1, dirt = 0,
                sd = new[] { -12.0, -6.0, -3.0, -1.0, -0.5, 0.5, 2.0, 4.5, 9.0, 18.5, 37.5 },
                trackR = new[] { 0.195, 0.304, 0.347, 0.341, 0.325, 0.316, 0.304, 0.264, 0.171, 0.093, 0.043 },
                grassCap = new[] { 0.001, 0.041, 0.13, 0.211, 0.264, 0.30, 0.359, 0.452, 0.591, 0.72, 0.91 },
                a = new[] { 0.324, 0.352, 0.361, 0.360, 0.358, 0.355, 0.348, 0.336, 0.318, 0.317, 0.317 },
                rockW = new[] { 0.03, 0.97, 0.087 }, clRgb = new[] { 0.035, 0.024, 0.006 }, grassMax = 0.91, aStdLog = 0.27,
                source = "work/nationals/dirtlook/profile.json (NAT_Bedford)",
            } },
        };
        public const string NAT_ROCK_RX = "rock|cliff", NAT_ROAD_RX = "road|sand|ruts", NAT_TRACK_RX = @"nat\d*$|_nat";
        /// DESIGN 24.54 --groove-auto: share of the material inside the corridor (+3 px) and of the corridor it covers.
        public const double GROOVE_AUTO_MIN = 0.5;
        /// NatLook emptyTrackOk: the signed distance of every texel when the square holds no track (beyond every profile breakpoint).
        public const double EMPTY_TRACK_SD_FT = 1.0e6;
        static readonly double[] LUM_NAT = { 0.299, 0.587, 0.114 };
        /// re.search(rx, name, re.I) (the names are ASCII material names: no newline before the end).
        static bool Rx(string rx, string name) => Regex.IsMatch(name, rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// A groove material name: NAT_TRACK_RX, or the freestyle world's extra regex (null: none).
        static bool IsGroove(string name, string extraRx) => Rx(NAT_TRACK_RX, name) || !string.IsNullOrEmpty(extraRx) && Rx(extraRx, name);

        /// nat_groove_ids(names, mat, corr, auto): the terrain material indices of the national groove (names ~ NAT_TRACK_RX, or ~ extraRx: a
        /// freestyle world's own groove material, UxCommon.FmxWorldGrooveRx = ux_dirtlook.EXTRA_GROOVE_RX); with auto and no such name, every
        /// material >= GROOVE_AUTO_MIN inside the corridor dilated 3 px that covers >= GROOVE_AUTO_MIN of it.
        public static List<int> NatGrooveIds(string[] names, short[] mat, bool[] corr, bool auto, string extraRx = null)
        {
            var ids = new List<int>();
            for (int k = 0; k < names.Length; k++) if (IsGroove(names[k], extraRx)) ids.Add(k);
            if (ids.Count > 0 || !auto) return ids;
            bool[] near = corr;
            for (int i = 0; i < 3; i++) near = Morph(near, G, G, true);
            long nc = 0; foreach (bool b in corr) if (b) nc++;
            nc = Math.Max(nc, 1);
            var o = new List<int>();
            for (int k = 0; k < names.Length; k++)
            {
                long c = 0, cn = 0, cc = 0;
                for (int i = 0; i < mat.Length; i++) if (mat[i] == k) { c++; if (near[i]) cn++; if (corr[i]) cc++; }
                if (c > 0 && (double)cn / c >= GROOVE_AUTO_MIN && (double)cc / nc >= GROOVE_AUTO_MIN) o.Add(k);
            }
            return o;
        }
        static bool[] IsIn(short[] mat, List<int> ids)
        {
            var o = new bool[mat.Length];
            if (ids.Count == 0) return o;
            var set = new HashSet<int>(ids);
            for (int i = 0; i < mat.Length; i++) o[i] = set.Contains(mat[i]);
            return o;
        }
        static List<object> Strs(IEnumerable<string> s) { var o = new List<object>(); foreach (string x in s) o.Add(x); return o; }

        /// composite of one texel with a ChromLum rgb per channel (the national ChromLum rgb is the base's mean colour).
        public static void Composite(byte m0, byte m1, byte m2, byte[] cl, byte alpha, double[] means, double[] rgb)
        {
            double w0 = Clip(m0 / 255.0 * MASK_SCALE, 0, 1), w1 = Clip(m1 / 255.0 * MASK_SCALE, 0, 1), w2 = Clip(m2 / 255.0 * MASK_SCALE, 0, 1);
            double a = alpha / 255.0;
            double f = Clip(2 * a, 0, 1), g = Clip(a - 0.5, 0, 1);
            for (int c = 0; c < 3; c++)
            {
                double det = means[c];
                det = det * (1 - w0) + means[3 + c] * w0;
                det = det * (1 - w1) + means[6 + c] * w1;
                det = det * (1 - w2) + means[9 + c] * w2;
                rgb[c] = (det + 0.25 * (cl[c] / 255.0)) * f + g;
            }
        }
        /// x ** k as numpy computes v ** k for a float64 array and a Python float k (its fast paths for 0, 0.5, 1 and 2; else the C library's
        /// pow, recomputed exactly where the byte it feeds could depend on its last bits: a * pow lands within 1e-6 of a byte edge).
        static double PowNp(double x, double k, double a, bool exact)
        {
            if (k == 1.0) return x;
            if (k == 0.0) return 1.0;
            if (k == 0.5) return Math.Sqrt(x);
            if (k == 2.0) return x * x;
            if (exact) return PowExact(x, k);
            double p = Math.Pow(x, k), t = Clip(a * p, A_CLIP_LO, A_CLIP_HI) * 255 + 0.5;
            return Math.Abs(t - Math.Round(t)) < 1e-6 ? PowExact(x, k) : p;
        }

        /// nat_look(tdir, tdf_bytes, means, base_level, S, groove_auto) (--dirt-look nat, DESIGN 24): the national ground on the base national's
        /// own four layers -> (mask RGBA, chromlum RGBA, topdown RGB, record). ng = the terrain stage's national ground arrays
        /// (UxNatGroundMaps: Python reads them from nat_ground.npz).
        ///   race corridor U the Untamed groove material: the base dirt with the base's own track R mix by signed distance, grass only as the
        ///   base's edge ramp allows; off the track Untamed's grass / dirt layout (mask R = grass) capped by the same ramp, its dirt (+ the R
        ///   variant where the mask G is up); Untamed rock -> the base's rock layer (opened, blurred sigma 1.5); roads / sand / ruts -> dirt;
        ///   ChromLum alpha = the base's profile x Untamed's colour-map luminance variation, spread matched to the base's; TopDown = the
        ///   composite at the layer means.
        /// Numbers: grassy * grass_max is a float32 product (the mask is float32, the Python scalar is weak); lum = macro @ LUM a cblas_dgemv
        /// per row of the float64 cast (UxNp.MatVec3's chain); the means .mean(0) row by row, the 1-D means pairwise.
        /// keepTrack: the result keeps the track mask and its signed distance (Maps.track / sd) for GroundColour.
        /// emptyTrackOk (a freestyle world, UNTAMED_FMX_OUTDOOR.md section 7): a square with no race corridor and no groove material (Del Sol
        /// Freestyle: its national groove lies outside the trimmed square) is all off-track, every texel EMPTY_TRACK_SD_FT from the track;
        /// otherwise an empty track region throws.
        public static Maps NatLook(UxNatGroundMaps ng, byte[] tdf, double[] means, string baseLevel, double S = 2047.0, Action<string> log = null, int threads = 0,
            CancellationToken cancel = default, bool grooveAuto = false, bool keepTrack = false, string extraGrooveRx = null, bool emptyTrackOk = false)
        {
            if (!NAT_PROFILES.TryGetValue(baseLevel, out var pr))
            {
                var have = new List<string>(NAT_PROFILES.Keys); have.Sort(string.CompareOrdinal);
                throw new UxException("no national ground profile for base " + baseLevel + " (have " + PyStrList(have) + ")");
            }
            UxBin.Require(means != null && means.Length == 12, "nat_look: the mean colours of four layers are needed");
            const int GG = G * G; double cs = S / G;
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            string[] names = ng.matNames;
            short[] mat = ng.MatOnClient(S);
            bool[] corr = CorridorMask(tdf, S);
            List<int> grooveIds = NatGrooveIds(names, mat, corr, grooveAuto, extraGrooveRx);
            var rockIds = new List<int>(); var roadIds = new List<int>();
            for (int k = 0; k < names.Length; k++) { if (Rx(NAT_ROCK_RX, names[k])) rockIds.Add(k); if (Rx(NAT_ROAD_RX, names[k])) roadIds.Add(k); }
            bool[] groove = IsIn(mat, grooveIds), road = IsIn(mat, roadIds), rockM = IsIn(mat, rockIds);
            var track = new bool[GG]; var notTrack = new bool[GG];
            long corrPx = 0, groovePx = 0, trackPx = 0, grooveOut = 0;
            for (int i = 0; i < GG; i++)
            {
                track[i] = corr[i] || groove[i]; notTrack[i] = !track[i];
                if (corr[i]) corrPx++; if (groove[i]) { groovePx++; if (!corr[i]) grooveOut++; } if (track[i]) trackPx++;
            }
            bool noTrack = trackPx == 0 && emptyTrackOk;
            if (!noTrack && (trackPx == 0 || trackPx == GG)) throw new UxException("dirt look nat: the track region is " + (trackPx == 0 ? "empty" : "the whole grid"));
            cancel.ThrowIfCancellationRequested();
            var sd = new double[GG];
            if (noTrack) for (int i = 0; i < GG; i++) sd[i] = EMPTY_TRACK_SD_FT;
            else
            {
                int[] d2out = null, d2in = null;
                Parallel.Invoke(po, () => d2out = Edt2(notTrack, G), () => d2in = Edt2(track, G));
                for (int i = 0; i < GG; i++) sd[i] = Math.Sqrt(d2out[i]) * cs - Math.Sqrt(d2in[i]) * cs;
                d2out = null; d2in = null;
            }
            cancel.ThrowIfCancellationRequested();
            // ---- the layer weights
            int gk = pr.grass, rk = pr.rock, dk = pr.dirt;
            double[] capSl = Slopes(pr.sd, pr.grassCap), trSl = Slopes(pr.sd, pr.trackR), aSl = Slopes(pr.sd, pr.a);
            float gmax = (float)pr.grassMax;
            float[] um = ng.maskClient;
            var w = new double[GG * 3];
            // rock = binary_opening(isin(mat, rock_ids) & ~track) (1 iteration, cross, border 0); rf = gaussian_filter(rock, 1.5)
            var rockB = new bool[GG]; for (int i = 0; i < GG; i++) rockB[i] = rockM[i] && !track[i];
            rockB = Morph(Morph(rockB, G, G, false), G, G, true);
            var rf = new double[GG]; for (int i = 0; i < GG; i++) rf[i] = rockB[i] ? 1.0 : 0.0;
            rf = UxImaging.GaussianFilter(rf, G, G, 1.5, threads > 0 ? threads : -1);
            Parallel.For(0, G, po, r =>
            {
                for (int c = 0; c < G; c++)
                {
                    int i = r * G + c; double s = sd[i];
                    float u0 = um != null ? um[3 * i] : 0f, u1 = um != null ? um[3 * i + 1] : 0f;
                    float grassy = u0 < 0f ? 0f : u0 > 1f ? 1f : u0, u1c = u1 < 0f ? 0f : u1 > 1f ? 1f : u1;
                    double wg = Math.Min((double)(float)(grassy * gmax), Interp(s, pr.sd, pr.grassCap, capSl));
                    double wd = Interp(s, pr.sd, pr.trackR, trSl) + (s > 0 ? (double)(float)(0.5f * u1c) : 0.0);
                    double wr = 0.0;
                    if (road[i] && !track[i]) { wg = 0.0; wd = Math.Max(wd, 0.35); }
                    var wk = new double[3]; wk[gk] = wg; wk[dk] = wd; wk[rk] = wr;
                    double f = rf[i];
                    for (int k = 0; k < 3; k++) w[3 * i + k] = Clip(wk[k] * (1 - f) + pr.rockW[k] * f, 0, 1);
                }
            });
            rf = null; rockB = null;
            cancel.ThrowIfCancellationRequested();
            // ---- the ChromLum alpha: the profile x the Untamed colour-map luminance variation
            var a = new double[GG];
            for (int i = 0; i < GG; i++) a[i] = Interp(sd[i], pr.sd, pr.a, aSl);
            JObj varRec = null; long powExact = 0;
            if (ng.macroClient != null)
            {
                float[] mc = ng.macroClient;
                var lum = new double[GG];
                for (int i = 0; i < GG; i++) lum[i] = UxNp.Fma((double)mc[3 * i + 2], LUM_NAT[2], UxNp.Fma((double)mc[3 * i], LUM_NAT[0], (double)mc[3 * i + 1] * LUM_NAT[1]));
                var all = (double[])lum.Clone();
                double med = UxImaging.MedianInPlace(all); all = null;
                double medT = med;
                if (trackPx > 0)
                {
                    var sel = new double[trackPx]; long q = 0;
                    for (int i = 0; i < GG; i++) if (track[i]) sel[q++] = lum[i];
                    medT = UxImaging.MedianInPlace(sel);
                }
                var v = new double[GG];
                for (int i = 0; i < GG; i++) v[i] = Clip((lum[i] + 1e-3) / ((track[i] ? medT : med) + 1e-3), 0.55, 1.45);
                lum = null;
                // np.log(v).std(): log, the pairwise mean, the squared deviations, their pairwise mean
                var lg = new double[GG];
                Parallel.For(0, G, po, r => { for (int i = r * G; i < (r + 1) * G; i++) lg[i] = LogExact(v[i]); });
                double mean = UxNp.Sum(lg, 0, GG) / GG;
                for (int i = 0; i < GG; i++) { double x = lg[i] - mean; lg[i] = x * x; }
                double sl = Math.Sqrt(UxNp.Sum(lg, 0, GG) / GG);
                lg = null;
                double kx = sl > 1e-6 ? Math.Min(1.0, pr.aStdLog / sl) : 0.0;
                bool allExact = ExactPow;
                Parallel.For(0, G, po, () => 0L, (r, state, nEx) =>
                {
                    for (int i = r * G; i < (r + 1) * G; i++)
                    {
                        double p = PowNp(v[i], kx, a[i], allExact);
                        if (allExact && kx != 1.0 && kx != 0.0 && kx != 0.5 && kx != 2.0) nEx++;
                        a[i] = a[i] * p;
                    }
                    return nEx;
                }, n => Interlocked.Add(ref powExact, n));
                varRec = new JObj().Set("source", "Untamed whole-terrain colour map luminance / its median on the track and off it")
                    .Set("median", UxNp.PyRound(med, 4)).Set("median_track", UxNp.PyRound(medT, 4)).Set("std_log", UxNp.PyRound(sl, 4))
                    .Set("exponent", UxNp.PyRound(kx, 4)).Set("target_std_log", pr.aStdLog);
            }
            cancel.ThrowIfCancellationRequested();
            // ---- the maps
            var m8 = new byte[GG * 4]; var c8 = new byte[GG * 4];
            var clb = new byte[3]; for (int k = 0; k < 3; k++) clb[k] = U8(pr.clRgb[k]);
            double msc = Math.Max(MASK_SCALE, 1e-6);
            Parallel.For(0, G, po, r =>
            {
                for (int i = r * G; i < (r + 1) * G; i++)
                {
                    for (int k = 0; k < 3; k++) m8[4 * i + k] = U8(w[3 * i + k] / msc);
                    c8[4 * i] = clb[0]; c8[4 * i + 1] = clb[1]; c8[4 * i + 2] = clb[2];
                    c8[4 * i + 3] = U8(Clip(a[i], A_CLIP_LO, A_CLIP_HI));
                }
            });
            a = null;
            var td8 = new byte[GG * 3];
            var albLum = new double[GG];             // alb @ LUM of each texel as cblas_dgemv computes it over a selection of 2 rows or more
            Parallel.For(0, G, po, () => new double[3], (r, state, rgb) =>
            {
                for (int i = r * G; i < (r + 1) * G; i++)
                {
                    Composite(m8[4 * i], m8[4 * i + 1], m8[4 * i + 2], clb, c8[4 * i + 3], means, rgb);
                    for (int k = 0; k < 3; k++) td8[3 * i + k] = U8(rgb[k]);
                    albLum[i] = UxNp.Fma(rgb[2], LUM_NAT[2], UxNp.Fma(rgb[0], LUM_NAT[0], rgb[1] * LUM_NAT[1]));
                }
                return rgb;
            }, _ => { });
            cancel.ThrowIfCancellationRequested();
            // ---- the record
            double[] MeanRows(bool want)
            {   // w[sel].mean(0): row by row (null: no texel, a freestyle world without a track)
                double s0 = 0, s1 = 0, s2 = 0; long n = 0;
                for (int i = 0; i < GG; i++) if (track[i] == want) { s0 += w[3 * i]; s1 += w[3 * i + 1]; s2 += w[3 * i + 2]; n++; }
                return n == 0 ? null : new[] { s0 / n, s1 / n, s2 / n };
            }
            object LumMean(Func<int, bool> pick)
            {   // (alb[sel] @ LUM).mean(): cblas_dgemv over the (n, 3) selection, then the pairwise mean
                long n = 0; for (int i = 0; i < GG; i++) if (pick(i)) n++;
                if (n == 0) return null;
                var l = new double[n]; long q = 0;
                for (int i = 0; i < GG; i++)
                {
                    if (!pick(i)) continue;
                    if (n == 1)
                    {   // one row: the chain 0, 1, 2
                        var rgb = new double[3];
                        Composite(m8[4 * i], m8[4 * i + 1], m8[4 * i + 2], clb, c8[4 * i + 3], means, rgb);
                        l[q++] = UxNp.Fma(rgb[2], LUM_NAT[2], UxNp.Fma(rgb[1], LUM_NAT[1], rgb[0] * LUM_NAT[0]));
                    }
                    else l[q++] = albLum[i];
                }
                return UxNp.PyRound(UxNp.Sum(l, 0, l.Length) / n, 4);
            }
            List<object> R3(double[] m) => m == null ? null : new List<object> { UxNp.PyRound(m[0], 3), UxNp.PyRound(m[1], 3), UxNp.PyRound(m[2], 3) };
            var fac = new double[GG];
            for (int i = 0; i < GG; i++) fac[i] = Clip(unchecked((byte)(2 * c8[4 * i + 3])) / 255.0, 0, 1);              // 2 * uint8 wraps in numpy
            var lmr = new List<object>();
            for (int t = 0; t < 4; t++) lmr.Add(new List<object> { UxNp.PyRound(means[t * 3], 4), UxNp.PyRound(means[t * 3 + 1], 4), UxNp.PyRound(means[t * 3 + 2], 4) });
            var layers = new JObj(); for (int k = 0; k < 4; k++) layers.Set(pr.layerKeys[k], pr.layerNames[k]);
            var gm = new List<string>(); foreach (int k in grooveIds) gm.Add(names[k]);
            var rm = new List<string>(); foreach (int k in rockIds) rm.Add(names[k]);
            var dm = new List<string>(); foreach (int k in roadIds) dm.Add(names[k]);
            double[] wt = MeanRows(true), wo = MeanRows(false);
            object lt = LumMean(i => track[i]), lo = LumMean(i => !track[i] && sd[i] <= 30), lf = LumMean(i => sd[i] > 100);
            var rec = new JObj().Set("look", "nat").Set("grid", (long)G).Set("S_ft", S).Set("base", baseLevel).Set("profile", pr.source).Set("layers", layers)
                .Set("untamed_materials", Strs(names)).Set("groove_materials", Strs(gm)).Set("rock_materials", Strs(rm)).Set("road_materials", Strs(dm))
                .Set("track", new JObj().Set("corridor_px", corrPx).Set("groove_px", groovePx).Set("track_px", trackPx).Set("groove_outside_corridor_px", grooveOut))
                .Set("variation", varRec).Set("layer_means", lmr)
                .Set("weights_mean", new JObj().Set("track", R3(wt)).Set("offtrack", R3(wo)))
                .Set("near_lum_track", lt).Set("near_lum_offtrack", lo).Set("near_lum_far", lf)
                .Set("chromlum_factor", UxNp.PyRound(UxNp.Sum(fac, 0, GG) / GG, 4));
            if (grooveAuto) rec.Set("groove_auto", true);
            if (noTrack) rec.Set("no_track", new JObj().Set("sd_ft", EMPTY_TRACK_SD_FT).Set("rule", "a freestyle world without a race corridor or groove material in its square: all off-track"));
            string N(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string F3(object x) => UxImaging.PyFixed(x == null ? 0.0 : UxJson.Num(x), 3);
            log?.Invoke("dirt look nat (" + baseLevel + "): track " + N(trackPx) + " px (corridor " + N(corrPx) + ", groove " + N(groovePx) + "), near lum track " + F3(lt) +
                " off-track " + F3(lo) + " far " + F3(lf) + ", weights track " + UxJson.Dumps(R3(wt), -1) + " off " + UxJson.Dumps(R3(wo), -1));
            return new Maps { mask = m8, chromlum = c8, topdown = td8, rec = rec, powExact = powExact, track = keepTrack ? track : null, sd = keepTrack ? sd : null };
        }
        static string PyStrList(List<string> s) { var b = new System.Text.StringBuilder("["); for (int i = 0; i < s.Count; i++) { if (i > 0) b.Append(", "); b.Append('\'').Append(s[i]).Append('\''); } return b.Append(']').ToString(); }

        // ================================================================================================ ground colour (DESIGN 24.57)
        // --ground-colour untamed (the visual round): the base's four detail textures tinted per channel so the client's near albedo matches the
        // level's own Untamed ground colour (the whole-terrain colour map, nat_ground 'macro') x GROUND_K per region (track = corridor U groove,
        // rock, the rest off-track). DetailMask and ChromLum rgb (so the zones) are not touched; the ChromLum alpha and the TopDown follow.
        /// Untamed colour map -> our albedo per region (calibrated on sutherlin-v6), and the target luminance caps, in ground_regions order.
        public static readonly string[] GROUND_REGIONS = { "track", "rock", "off" };
        /// A free ride world (GroundColour freeRide) takes Untamed's own colour (k 1, no cap): the cap is the nationals' darker "dirt look", tuned
        /// under the base's eye adaptation; under Untamed's fixed exposure (UxSkyEnv hdr_fixed) it halved Del Sol's sand (0.50 -> 0.25, 2026-12-01).
        public static readonly double[] GROUND_K = { 1.0, 0.65, 0.65 }, GROUND_LUM_CAP = { 0.31, 0.25, 0.25 };
        public const double GROUND_GAIN_LO = 0.2, GROUND_GAIN_HI = 6.0, GROUND_MINOR = 0.05, GROUND_RAMP_FT = 10.0, GROUND_A_RATIO_LO = 0.7, GROUND_A_RATIO_HI = 1.5;
        /// A region smaller than this (G grid px) takes no own target: its layers follow the off-track gain.
        public const int GROUND_MIN_PX = 4000;
        /// Layer (base, R, G, B) -> unknown: dirt (base + R), rock (G), grass (B).
        static readonly int[] GROUND_GROUPS = { 0, 0, 1, 2 };

        /// What GroundColour returns: the tinted layers (h x w x 4 float64, alpha kept), their means (4 x 3), the new ChromLum (RGBA) and
        /// TopDown (RGB), the record; and the checkpoints the tests read (each lstsq call; each layer / channel's _gain_for_mean mean, target,
        /// result).
        public sealed class Ground
        {
            public double[][] layers; public int[] w = new int[4], h = new int[4];
            public double[] means; public byte[] chromlum, topdown; public JObj rec;
            public List<(double[] A, int m, int n, double[] b, double[] x)> lstsq = new List<(double[], int, int, double[], double[])>();
            public double[] gainMean = new double[12], gainWant = new double[12], scale = new double[12];
        }

        /// ground_colour(tdir, tdf_bytes, m8, c8, layers, S, k, groove_auto, detail) with ground_regions: ng = the terrain stage's national ground
        /// arrays (the colour map on the client grid), footprintNpy = the stage's footprint.npy, track / sd = NatLook's track mask (corridor U
        /// groove, the same as ground_regions') and its signed distance (keepTrack), m8 / c8 = NatLook's DetailMask / ChromLum, layerTextures =
        /// the base's four detail textures (bytes).
        ///   1. per-channel gains of the layer groups (dirt = base + R, rock = G, grass = B) for the region means of the client composite (least
        ///      squares, weakly pulled to one common gain: UxLstsq); a group carrying < GROUND_MINOR of every region's weight (or rock without a
        ///      rock region) only takes the off-track target's hue;
        ///   2. per-texture scales that give those means after clipping (bisection);
        ///   3. the remaining track / off-track luminance error into the ChromLum alpha (track ratio inside, off-track ratio ramped in over
        ///      GROUND_RAMP_FT, a <= max(a0, 0.5)).
        /// Numbers: region means .mean(0) row by row; 1-D means pairwise (a layer channel's mean is a strided pairwise sum, the bisection's a
        /// contiguous one); a 3-vector @ LUM the ddot chain (UxNp.Dot), an (n, 3) selection @ LUM the dgemv chain. detail 'untamed'
        /// (--ground-detail untamed, Del Sol): layer B (the base's grass) is replaced by the Untamed off-track material's grey detail texture
        /// (UntamedDetail, read from the disc level), resized to B's size (PIL LANCZOS, RGBA), alpha 1.
        public static Ground GroundColour(UxNatGroundMaps ng, byte[] footprintNpy, bool[] track, double[] sd, byte[] m8, byte[] c8, IList<byte[]> layerTextures,
            double S = 2047.0, double k = 1.0, string detail = "bedford", Action<string> log = null, int threads = 0, CancellationToken cancel = default,
            UxDiscLevel disc = null, bool freeRide = false)
        {
            if (detail != "bedford" && detail != "untamed") throw new UxException("--ground-detail " + detail + " is not ported (bedford, untamed)");
            if (detail == "untamed" && disc == null) throw new UxException("--ground-detail untamed reads the level's Untamed materials: no disc level given");
            if (ng?.macroClient == null) throw new UxException("nat_ground has no Untamed colour map (macro)");
            UxBin.Require(layerTextures != null && layerTextures.Count == 4, "ground_colour: four detail layers are needed");
            const int GG = G * G;
            UxBin.Require(track != null && track.Length == GG && sd != null && sd.Length == GG && m8.Length == GG * 4 && c8.Length == GG * 4, "ground_colour: G x G maps are needed");
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1, CancellationToken = cancel };
            // ---- ground_regions: track = corridor U groove, rock = chain weight G >= 0.5 off the track, off-track = the rest; footprint only
            byte[] fpSrc = UxImaging.ReadNpyUint8(footprintNpy, out int fh, out int fw);
            UxBin.Require(fh == fw, "footprint.npy: a square grid was expected");
            int[] fix = ClientIndex(fh, S);
            var wtab = new double[256]; for (int b = 0; b < 256; b++) wtab[b] = Clip(b / 255.0 * MASK_SCALE, 0, 1);
            var reg = new sbyte[GG]; var fp = new bool[GG]; var px = new long[3];
            var wsum = new double[3 * 4]; var msum = new double[3 * 3];
            float[] mc = ng.macroClient;
            for (int r = 0; r < G; r++)
                for (int c = 0; c < G; c++)
                {
                    int i = r * G + c;
                    fp[i] = fpSrc[fix[r] * fw + fix[c]] == 1;
                    double w0 = wtab[m8[4 * i]], w1 = wtab[m8[4 * i + 1]], w2 = wtab[m8[4 * i + 2]];
                    double W2 = w1 * (1 - w2);
                    int rg = !fp[i] ? -1 : track[i] ? 0 : W2 >= 0.5 ? 1 : 2;
                    reg[i] = (sbyte)rg;
                    if (rg < 0) continue;
                    px[rg]++;
                    wsum[rg * 4] += ((1 - w0) * (1 - w1)) * (1 - w2); wsum[rg * 4 + 1] += (w0 * (1 - w1)) * (1 - w2); wsum[rg * 4 + 2] += W2; wsum[rg * 4 + 3] += w2;
                    msum[rg * 3] += mc[3 * i]; msum[rg * 3 + 1] += mc[3 * i + 1]; msum[rg * 3 + 2] += mc[3 * i + 2];
                }
            fpSrc = null;
            cancel.ThrowIfCancellationRequested();
            // ---- the layers (mip 0 / 255) and their means
            var L = new double[4][]; var lw = new int[4]; var lh = new int[4];
            var m0 = new double[12];
            for (int kk = 0; kk < 4; kk++)
            {
                var im = Decode(layerTextures[kk]);
                int n = im.w * im.h; var la = new double[n * 4];
                for (int i = 0; i < n; i++) for (int ch = 0; ch < 4; ch++) la[4 * i + ch] = (ch < im.c ? im.data[im.c * i + ch] : 255) / 255.0;
                L[kk] = la; lw[kk] = im.w; lh[kk] = im.h;
                double s0 = 0, s1 = 0, s2 = 0;
                for (int i = 0; i < n; i++) { s0 += la[4 * i]; s1 += la[4 * i + 1]; s2 += la[4 * i + 2]; }
                m0[kk * 3] = s0 / n; m0[kk * 3 + 1] = s1 / n; m0[kk * 3 + 2] = s2 / n;
            }
            string bSrc = null;
            if (detail == "untamed")
            {   // untamed_detail(level_disc, names, mat, regs['off']) -> layer B, resized to B's size, alpha 1
                var (nm, img) = UntamedDetail(disc, ng, reg, S, cancel);
                if (nm == null) throw new UxException("--ground-detail untamed: no grey detail texture on the Untamed off-track material");
                int bw = lw[3], bh = lh[3];
                var rs = UxPil.Resize(img, bw, bh, UxPil.Filter.Lanczos);
                var la = new double[bw * bh * 4];
                for (int i = 0; i < bw * bh; i++) { for (int ch = 0; ch < 3; ch++) la[4 * i + ch] = rs.data[4 * i + ch] / 255.0; la[4 * i + 3] = 1.0; }
                L[3] = la;
                double s0 = 0, s1 = 0, s2 = 0;
                for (int i = 0; i < bw * bh; i++) { s0 += la[4 * i]; s1 += la[4 * i + 1]; s2 += la[4 * i + 2]; }
                m0[9] = s0 / (bw * bh); m0[10] = s1 / (bw * bh); m0[11] = s2 / (bw * bh);
                bSrc = nm;
            }
            var use = new List<int>(); for (int rg = 0; rg < 3; rg++) if (px[rg] >= GROUND_MIN_PX) use.Add(rg);
            if (!use.Contains(2)) throw new UxException("--ground-colour: no off-track region");
            // ---- the targets
            var T = new double[3][]; var umR = new double[3][]; var targets = new JObj();
            foreach (int rg in use)
            {
                var um = new double[3]; var t = new double[3];
                double kr = freeRide ? 1.0 : GROUND_K[rg];
                for (int c = 0; c < 3; c++) { um[c] = msum[rg * 3 + c] / px[rg]; t[c] = um[c] * kr * k; }
                double lt = UxNp.Dot(t, LUM_NAT), cap = freeRide ? double.PositiveInfinity : GROUND_LUM_CAP[rg];
                if (lt > cap) for (int c = 0; c < 3; c++) t[c] = t[c] * cap / lt;
                targets.Set(GROUND_REGIONS[rg], new JObj().Set("px", px[rg]).Set("untamed", R4s(um)).Set("target", R4s(t)).Set("capped", lt > cap));
                T[rg] = new double[3]; umR[rg] = new double[3];
                for (int c = 0; c < 3; c++) { T[rg][c] = UxNp.PyRound(t[c], 4); umR[rg][c] = UxNp.PyRound(um[c], 4); }
            }
            var ftab = new double[256]; for (int b = 0; b < 256; b++) ftab[b] = Clip(2 * (b / 255.0), 0, 1);
            // group shares: the mean lerp weight of each group per used region
            var share = new double[3];
            foreach (int rg in use)
            {
                var wm = new double[4]; for (int kk = 0; kk < 4; kk++) wm[kk] = wsum[rg * 4 + kk] / px[rg];
                for (int kk = 0; kk < 4; kk++)
                {
                    int g = GROUND_GROUPS[kk];
                    double cand = g != 0 ? wm[kk] : wm[0] + wm[1];
                    if (cand > share[g]) share[g] = cand;
                }
            }
            var minor = new List<int>(); var unk = new List<int>();
            for (int g = 0; g < 3; g++) { if (share[g] < GROUND_MINOR || (g == 1 && !use.Contains(1))) minor.Add(g); else unk.Add(g); }
            double[] toff = T[2];
            double ltoff = UxNp.Dot(toff, LUM_NAT);
            var hue = new double[3]; for (int c = 0; c < 3; c++) hue[c] = toff[c] / ltoff;
            var e = new double[9]; for (int i = 0; i < 9; i++) e[i] = 1.0;
            foreach (int g in minor)
            {   // hue only, luminance kept
                int kk = Array.IndexOf(GROUND_GROUPS, g);
                double lk = UxNp.Dot(new[] { m0[kk * 3], m0[kk * 3 + 1], m0[kk * 3 + 2] }, LUM_NAT);
                for (int c = 0; c < 3; c++) e[g * 3 + c] = hue[c] / (m0[kk * 3 + c] / lk);
            }
            // the pairwise region means: (f * W[:, kk]).mean() (the same for every channel) and the ChromLum term per channel
            var res = new Ground();
            var sf = new double[3 * 4]; var known0 = new double[3 * 3];
            long maxPx = 0; foreach (int rg in use) maxPx = Math.Max(maxPx, px[rg]);
            var buf = new double[maxPx];
            foreach (int rg in use)
            {
                for (int q = 0; q < 7; q++)
                {
                    cancel.ThrowIfCancellationRequested();
                    int n = 0;
                    for (int i = 0; i < GG; i++)
                    {
                        if (reg[i] != rg) continue;
                        double f = ftab[c8[4 * i + 3]], v;
                        if (q < 4)
                        {
                            double w0 = wtab[m8[4 * i]], w1 = wtab[m8[4 * i + 1]], w2 = wtab[m8[4 * i + 2]];
                            double W = q == 0 ? ((1 - w0) * (1 - w1)) * (1 - w2) : q == 1 ? (w0 * (1 - w1)) * (1 - w2) : q == 2 ? w1 * (1 - w2) : w2;
                            v = f * W;
                        }
                        else v = f * 0.25 * (c8[4 * i + q - 4] / 255.0) + Clip(c8[4 * i + 3] / 255.0 - 0.5, 0, 1);
                        buf[n++] = v;
                    }
                    double mean = UxNp.Sum(buf, 0, n) / n;
                    if (q < 4) sf[rg * 4 + q] = mean; else known0[rg * 3 + q - 4] = mean;
                }
            }
            buf = null;
            int nu = use.Count, nk = unk.Count;
            for (int c = 0; c < 3; c++)
            {
                var A = new double[nu * nk]; var bvec = new double[nu];
                for (int i = 0; i < nu; i++)
                {
                    int rg = use[i];
                    double known = known0[rg * 3 + c];
                    for (int kk = 0; kk < 4; kk++)
                    {
                        int g = GROUND_GROUPS[kk];
                        double v = sf[rg * 4 + kk] * m0[kk * 3 + c];
                        int j = unk.IndexOf(g);
                        if (j >= 0) A[i * nk + j] += v;
                        else known += v * e[g * 3 + c];
                    }
                    bvec[i] = T[rg][c] - known;
                }
                double asum = UxNp.Sum(A, 0, A.Length);
                double common = UxNp.Sum(bvec, 0, nu) / (1e-9 > asum ? 1e-9 : asum);
                double amax = 0; foreach (double v in A) amax = Math.Max(amax, Math.Abs(v));
                double lam = 0.05 * amax;
                var A2 = new double[(nu + nk) * nk]; var b2 = new double[nu + nk];
                Array.Copy(A, A2, A.Length); Array.Copy(bvec, b2, nu);
                for (int j = 0; j < nk; j++) { for (int q = 0; q < nk; q++) A2[(nu + j) * nk + q] = lam * (j == q ? 1.0 : 0.0); b2[nu + j] = lam * common * 1.0; }
                double[] sol = UxLstsq.Solve(A2, nu + nk, nk, b2);
                res.lstsq.Add((A2, nu + nk, nk, b2, sol));
                for (int j = 0; j < nk; j++) e[unk[j] * 3 + c] = Clip(sol[j], GROUND_GAIN_LO, GROUND_GAIN_HI);
            }
            cancel.ThrowIfCancellationRequested();
            // ---- 2. the per-texture scales (bisection) and the tinted layers
            var scale = new double[12];
            Parallel.For(0, 12, po, q =>
            {
                int kk = q / 3, c = q % 3, n = lw[kk] * lh[kk];
                double want = e[GROUND_GROUPS[kk] * 3 + c] * m0[kk * 3 + c];
                scale[q] = freeRide ? (m0[kk * 3 + c] > 1e-6 ? want / m0[kk * 3 + c] : 1.0) : GainForMean(L[kk], c, n, want, out double xm);
                res.gainMean[q] = m0[kk * 3 + c]; res.gainWant[q] = want;
            });
            Array.Copy(scale, res.scale, 12);
            var outL = new double[4][]; var means = new double[12]; var clipped = new List<object>(); var contrast = new List<object>();
            for (int kk = 0; kk < 4; kk++)
            {
                if (freeRide)
                {   // the layer at its target mean with its contrast cut to fit under 1 (HueKeptLayer): per-channel clipping of a x 3 scale
                    // turned Del Sol's sand white / blue-white with brown speckles (2026-12-02)
                    int nn = lw[kk] * lh[kk];
                    var wnt = new double[3]; for (int c = 0; c < 3; c++) wnt[c] = scale[kk * 3 + c] * m0[kk * 3 + c];
                    var (xk, gk, ck) = HueKeptLayer(L[kk], nn, new[] { m0[kk * 3], m0[kk * 3 + 1], m0[kk * 3 + 2] }, wnt);
                    double t0 = 0, t1 = 0, t2 = 0;
                    for (int i = 0; i < nn; i++) { t0 += xk[4 * i]; t1 += xk[4 * i + 1]; t2 += xk[4 * i + 2]; }
                    means[kk * 3] = t0 / nn; means[kk * 3 + 1] = t1 / nn; means[kk * 3 + 2] = t2 / nn;
                    outL[kk] = xk; clipped.Add(UxNp.PyRound(ck, 4)); contrast.Add(UxNp.PyRound(gk, 4));
                    continue;
                }
                int n = lw[kk] * lh[kk]; var x = (double[])L[kk].Clone(); long nClip = 0;
                for (int i = 0; i < n; i++)
                    for (int c = 0; c < 3; c++)
                    {
                        double v = L[kk][4 * i + c] * scale[kk * 3 + c];
                        if (v > 1) nClip++;
                        x[4 * i + c] = Clip(v, 0, 1);
                    }
                double s0 = 0, s1 = 0, s2 = 0;
                for (int i = 0; i < n; i++) { s0 += x[4 * i]; s1 += x[4 * i + 1]; s2 += x[4 * i + 2]; }
                means[kk * 3] = s0 / n; means[kk * 3 + 1] = s1 / n; means[kk * 3 + 2] = s2 / n;
                outL[kk] = x;
                clipped.Add(UxNp.PyRound((double)nClip / (3L * n), 4));
            }
            L = null;
            cancel.ThrowIfCancellationRequested();
            // ---- 3. the ChromLum alpha: the remaining luminance error per region (track inside, off-track ramped in over GROUND_RAMP_FT)
            var ramp = new double[GG]; var a0 = new double[GG]; var a = new double[GG];
            for (int i = 0; i < GG; i++) { ramp[i] = Clip(sd[i] / GROUND_RAMP_FT, 0, 1); a0[i] = c8[4 * i + 3] / 255.0; a[i] = a0[i]; }
            var c8n = (byte[])c8.Clone();
            bool hasTrack = use.Contains(0);
            double tlum = hasTrack ? UxNp.Dot(T[0], LUM_NAT) : 0.0;
            double rt = 1.0, ro = 1.0;
            const int BAND = 128;
            var band = new double[BAND * G * 3];
            // the composite of rows [r0, r0 + BAND) at the new means into band (parallel), then visit(i, rgb offset) in raster order
            void Albedo(Action<int, int> visit)
            {
                for (int r0 = 0; r0 < G; r0 += BAND)
                {
                    cancel.ThrowIfCancellationRequested();
                    int r1 = Math.Min(G, r0 + BAND);
                    Parallel.For(r0, r1, po, () => (new double[3], new byte[3]), (r, state, tl) =>
                    {
                        var (rgb, cl) = tl;
                        for (int cc = 0; cc < G; cc++)
                        {
                            int i = r * G + cc, o = ((r - r0) * G + cc) * 3;
                            cl[0] = c8n[4 * i]; cl[1] = c8n[4 * i + 1]; cl[2] = c8n[4 * i + 2];
                            Composite(m8[4 * i], m8[4 * i + 1], m8[4 * i + 2], cl, c8n[4 * i + 3], means, rgb);
                            band[o] = rgb[0]; band[o + 1] = rgb[1]; band[o + 2] = rgb[2];
                        }
                        return tl;
                    }, _ => { });
                    for (int i = r0 * G; i < r1 * G; i++) visit(i, (i - r0 * G) * 3);
                }
            }
            for (int it = 0; it < 4; it++)
            {
                for (int i = 0; i < GG; i++) c8n[4 * i + 3] = U8(a[i]);
                var rs = new double[6];
                Albedo((i, o) =>
                {
                    int rg = reg[i];
                    if (rg == 0) { rs[0] += band[o]; rs[1] += band[o + 1]; rs[2] += band[o + 2]; }
                    else if (rg == 2) { rs[3] += band[o]; rs[4] += band[o + 1]; rs[5] += band[o + 2]; }
                });
                double go = UxNp.Dot(new[] { rs[3] / px[2], rs[4] / px[2], rs[5] / px[2] }, LUM_NAT);
                if (hasTrack)
                {
                    double gt = UxNp.Dot(new[] { rs[0] / px[0], rs[1] / px[0], rs[2] / px[0] }, LUM_NAT);
                    rt *= Clip(tlum / gt, 0.9, 1.1);
                }
                ro *= Clip(ltoff / go, 0.9, 1.1);
                rt = Clip(rt, GROUND_A_RATIO_LO, GROUND_A_RATIO_HI); ro = Clip(ro, GROUND_A_RATIO_LO, GROUND_A_RATIO_HI);
                double rt_ = rt, ro_ = ro;
                Parallel.For(0, G, po, r =>
                {
                    for (int i = r * G; i < (r + 1) * G; i++) a[i] = Math.Min(a0[i] * (rt_ * (1 - ramp[i]) + ro_ * ramp[i]), Math.Max(a0[i], 0.5));
                });
            }
            for (int i = 0; i < GG; i++) c8n[4 * i + 3] = U8(a[i]);
            var td8 = new byte[GG * 3];
            var gs = new double[9];
            long n40 = 0; for (int i = 0; i < GG; i++) if (!track[i] && fp[i] && sd[i] <= 40) n40++;
            var l40 = new double[n40]; long q40 = 0;
            Albedo((i, o) =>
            {
                for (int c = 0; c < 3; c++) td8[3 * i + c] = U8(band[o + c]);
                int rg = reg[i];
                if (rg >= 0) { gs[rg * 3] += band[o]; gs[rg * 3 + 1] += band[o + 1]; gs[rg * 3 + 2] += band[o + 2]; }
                if (!track[i] && fp[i] && sd[i] <= 40)
                    l40[q40++] = n40 == 1 ? UxNp.Fma(band[o + 2], LUM_NAT[2], UxNp.Fma(band[o + 1], LUM_NAT[1], band[o] * LUM_NAT[0]))
                        : UxNp.Fma(band[o + 2], LUM_NAT[2], UxNp.Fma(band[o], LUM_NAT[0], band[o + 1] * LUM_NAT[1]));
            });
            band = null;
            var got = new JObj(); var gotLum = new double[3];
            for (int rg = 0; rg < 3; rg++)
            {
                if (px[rg] == 0) continue;
                var g_ = new[] { gs[rg * 3] / px[rg], gs[rg * 3 + 1] / px[rg], gs[rg * 3 + 2] / px[rg] };
                gotLum[rg] = UxNp.PyRound(UxNp.Dot(g_, LUM_NAT), 4);
                got.Set(GROUND_REGIONS[rg], new JObj().Set("rgb", R4s(g_)).Set("lum", gotLum[rg]));
            }
            object off40 = n40 > 0 ? (object)UxNp.PyRound(UxNp.Sum(l40, 0, l40.Length) / n40, 4) : null;
            double meanBefore = UxNp.Sum(a0, 0, GG) / GG, meanAfter = UxNp.Sum(a, 0, GG) / GG;
            // ---- the record
            List<object> Rows(double[] v, int rows) { var o = new List<object>(); for (int i = 0; i < rows; i++) o.Add(R4s(new[] { v[i * 3], v[i * 3 + 1], v[i * 3 + 2] })); return o; }
            var hueOnly = new List<object>(); foreach (int g in minor) hueOnly.Add((long)g);
            var rk = freeRide ? new JObj().Set("track", 1.0).Set("off", 1.0).Set("rock", 1.0) : new JObj().Set("track", GROUND_K[0]).Set("off", GROUND_K[2]).Set("rock", GROUND_K[1]);
            var lc = freeRide ? new JObj().Set("free_ride", "none: Untamed's own ground colour") : new JObj().Set("track", GROUND_LUM_CAP[0]).Set("off", GROUND_LUM_CAP[2]).Set("rock", GROUND_LUM_CAP[1]);
            var rec = new JObj().Set("option", "untamed").Set("detail", detail).Set("k", k).Set("region_k", rk).Set("lum_cap", lc).Set("regions", targets).Set("result", got)
                .Set("offtrack_40ft_lum", off40).Set("group_share", R4s(share)).Set("hue_only_groups", hueOnly)
                .Set("group_gain", Rows(e, 3)).Set("texture_scale", Rows(scale, 4)).Set("clipped_frac", clipped)
                .Set("layer_means_before", Rows(m0, 4)).Set("layer_means", Rows(means, 4)).Set("layer_b_source", bSrc)
                .Set("chromlum_alpha", new JObj().Set("ratio_track", UxNp.PyRound(rt, 4)).Set("ratio_off", UxNp.PyRound(ro, 4)).Set("ramp_ft", GROUND_RAMP_FT)
                    .Set("mean_before", UxNp.PyRound(meanBefore, 4)).Set("mean_after", UxNp.PyRound(meanAfter, 4)));
            if (freeRide) rec.Set("layer_contrast", contrast).Set("layer_fit", "free ride: target mean, contrast cut to fit under 1, hue kept (HueKeptLayer)");
            string F(double v, int d) => UxImaging.PyFixed(v, d);
            var parts = new List<string>();
            foreach (int rg in use)
                parts.Add(GROUND_REGIONS[rg] + " " + F(UxNp.Dot(umR[rg], LUM_NAT), 3) + " -> target " +
                    F(UxNp.Dot(T[rg], LUM_NAT), 3) + " got " + F(gotLum[rg], 3));
            log?.Invoke("ground colour untamed (k x " + F(k, 2) + ", detail " + (bSrc == null ? detail : "B = Untamed " + bSrc) + "): " + string.Join(", ", parts) + "; gains " + UxJson.Dumps(rec.Get("group_gain"), -1) +
                ", ChromLum a x " + F(rt, 3) + " / " + F(ro, 3));
            res.layers = outL; res.w = lw; res.h = lh; res.means = means; res.chromlum = c8n; res.topdown = td8; res.rec = rec;
            return res;
        }
        static List<object> R4s(double[] v) { var o = new List<object>(); foreach (double x in v) o.Add(UxNp.PyRound(x, 4)); return o; }

        /// GROUND_DETAIL_SKIP: texture names that are not a material's grey tiling detail (case ignored).
        const string GROUND_DETAIL_SKIP = "black|white|crack|norm|ruts|mask|parallax";
        /// untamed_detail(level_disc, mat_names, mat, region) (--ground-detail untamed): the first grey tiling detail texture of the Untamed terrain
        /// material that covers most of the region (reg == 2, off-track; the material grid on the client grid, the lowest id on a tie): its first
        /// texture that is not the material's colour map / a mask / normal / ramp / cracks / ruts texture (by name), with mean saturation <= 0.05
        /// (max - min of the mean colour, rgb / 255 added row by row) and at least 256 px high. -> (texture name, its RGBA image) or (null, null).
        public static (string name, UxImage image) UntamedDetail(UxDiscLevel disc, UxNatGroundMaps ng, sbyte[] reg, double S, CancellationToken cancel = default)
        {
            int[] mix = ClientIndex(ng.size, S);
            var cnt = new long[ng.matNames.Length];
            for (int r = 0; r < G; r++)
                for (int c = 0; c < G; c++)
                {
                    if (reg[r * G + c] != 2) continue;
                    int id = ng.mat[mix[r] * ng.size + mix[c]];
                    if (id >= 0) cnt[id]++;
                }
            int best = -1; for (int i = 0; i < cnt.Length; i++) if (cnt[i] > 0 && (best < 0 || cnt[i] > cnt[best])) best = i;
            if (best < 0) return (null, null);
            string m = ng.matNames[best];
            if (!disc.HasExtract(m, "material")) return (null, null);
            var mat = UxMat.ReadMaterial(disc.ReadExtract(m, "material", cancel));
            foreach (var kv in mat.passes[0].textures)
            {
                string t = kv.Key;
                if (Regex.IsMatch(t, GROUND_DETAIL_SKIP, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) || UxCommon.PyLower(t) == UxCommon.PyLower(m)) continue;
                string tl = UxCommon.PyLower(t);
                if (!disc.HasExtract(tl, "texture")) continue;
                UxImage a = new UxTexture(disc.ReadExtract(tl, "texture", cancel)).Rgba();
                UxBin.Require(a.c == 4, "untamed_detail: " + t + " did not decode to RGBA");
                int n = a.w * a.h; double s0 = 0, s1 = 0, s2 = 0;
                for (int i = 0; i < n; i++) { s0 += a.data[4 * i] / 255.0; s1 += a.data[4 * i + 1] / 255.0; s2 += a.data[4 * i + 2] / 255.0; }
                double c0 = s0 / n, c1 = s1 / n, c2 = s2 / n;
                if (Math.Max(c0, Math.Max(c1, c2)) - Math.Min(c0, Math.Min(c1, c2)) <= 0.05 && a.h >= 256) return (t, a);
            }
            return (null, null);
        }

        /// _gain_for_mean(x, want) for x = layer channel c (stride 4, n texels): the scale s with mean(clip(x * s, 0, 1)) == want by 40 bisection
        /// steps; xMean = x.mean() (one strided pairwise sum; the clipped products are a contiguous array: the same tree).
        /// HUE_KEPT_CLIP: the share of a free ride layer's texels allowed over 1 (scaled down whole, hue kept) when its contrast is cut.
        public const double HUE_KEPT_CLIP = 0.005;
        /// A free ride world's detail layer at its target mean without per-channel clipping: x' = want x (1 + g (x / mean - 1)) per channel,
        /// one contrast factor g <= 1 for the layer (the largest that keeps all but HUE_KEPT_CLIP of the texels under 1 in every channel), a
        /// texel still over 1 scaled down whole. The means stay at want (up to that share); the detail's variation keeps its hue. Returns the
        /// layer (RGBA, alpha kept), g and the share of texels scaled down.
        static (double[] x, double g, double clipped) HueKeptLayer(double[] L, int n, double[] mean, double[] want)
        {
            var w = new double[3]; for (int c = 0; c < 3; c++) w[c] = Math.Min(want[c], 0.999);
            var lim = new double[n];
            for (int i = 0; i < n; i++)
            {
                double gi = 1.0;
                for (int c = 0; c < 3; c++)
                {
                    if (mean[c] <= 1e-6) continue;
                    double d = L[4 * i + c] / mean[c] - 1.0;
                    if (d > 1e-9) gi = Math.Min(gi, (1.0 / w[c] - 1.0) / d);
                }
                lim[i] = gi;
            }
            var sorted = (double[])lim.Clone(); Array.Sort(sorted);
            double g = Math.Min(1.0, sorted[Math.Min(n - 1, (int)(HUE_KEPT_CLIP * n))]);
            var x = (double[])L.Clone(); long nc = 0;
            for (int i = 0; i < n; i++)
            {
                double mx = 0;
                for (int c = 0; c < 3; c++)
                {
                    double v = mean[c] <= 1e-6 ? w[c] : w[c] * (1.0 + g * (L[4 * i + c] / mean[c] - 1.0));
                    v = v < 0 ? 0 : v; x[4 * i + c] = v; if (v > mx) mx = v;
                }
                if (mx > 1) { nc++; for (int c = 0; c < 3; c++) x[4 * i + c] /= mx; }
            }
            return (x, g, (double)nc / n);
        }

        static double GainForMean(double[] x, int c, int n, double want, out double xMean)
        {
            double m0 = UxNp.Sum(x, c, n, 4) / n;
            xMean = m0;
            if (m0 <= 1e-6) return 1.0;
            double lo = 0.0, hi = want / m0 * 4.0;
            if (1.0 > hi) hi = 1.0;
            for (int it = 0; it < 40; it++)
            {
                double mid = 0.5 * (lo + hi);
                if (SumClipMul(x, c, n, mid) / n < want) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }
        /// UxNp.Sum's pairwise tree over clip(x[start + 4 i] * mid, 0, 1), i < n.
        static double SumClipMul(double[] x, int start, int n, double mid)
        {
            double V(int i) { double v = x[start + 4 * i] * mid; return v < 0 ? 0 : v > 1 ? 1 : v; }
            if (n < 8) { double res = 0; for (int i = 0; i < n; i++) res += V(i); return res; }
            if (n <= 128)
            {
                double r0 = V(0), r1 = V(1), r2 = V(2), r3 = V(3), r4 = V(4), r5 = V(5), r6 = V(6), r7 = V(7);
                int i;
                for (i = 8; i < n - (n % 8); i += 8) { r0 += V(i); r1 += V(i + 1); r2 += V(i + 2); r3 += V(i + 3); r4 += V(i + 4); r5 += V(i + 5); r6 += V(i + 6); r7 += V(i + 7); }
                double res = ((r0 + r1) + (r2 + r3)) + ((r4 + r5) + (r6 + r7));
                for (; i < n; i++) res += V(i);
                return res;
            }
            int n2 = n / 2; n2 -= n2 % 8;
            return SumClipMul(x, start, n2, mid) + SumClipMul(x, start + 4 * n2, n - n2, mid);
        }

        // ================================================================================================ national zones (DESIGN 24.11)
        /// NAT_ZONES[base]: NAT_Bedford's FrictionZones (work/nationals/zones/bedford_zones.json): L0 grip 2; L1 wheel drag 1 on the course,
        /// 2 off it, 3 on grass; L2 dust FX 0 on the course and off it, 2 on grass, 5 on rock; L3 terrain audio 0 dirt, 1 grass, 5 rock.
        public static readonly Dictionary<string, (string key, double v)[]> NAT_ZONES = new Dictionary<string, (string, double)[]>(StringComparer.Ordinal)
        {
            { "NAT_Bedford", new (string, double)[] { ("L0", 2), ("L1_track", 1), ("L1_off", 2), ("L1_grass", 3), ("L2_track", 0), ("L2_off", 0), ("L2_grass", 2), ("L2_rock", 5),
                ("L3_dirt", 0), ("L3_grass", 1), ("L3_rock", 5), ("grass_w", 0.5), ("rock_w", 0.5), ("track_ft", 0.0) } },
        };
        /// The rock weight of a base's zone profile (NatZones' rock rule; UxBuildTrack.NatSoftness asks it too).
        public static double NAT_ZONES_ROCK_W(string baseLevel) { foreach (var (k, v) in NAT_ZONES[baseLevel]) if (k == "rock_w") return v; throw new UxException("no rock_w for " + baseLevel); }
        const string NAT_ZONES_SOURCE = "work/nationals/zones/bedford_zones.json";
        static readonly HashSet<string> NAT_ZONES_FLOAT = new HashSet<string>(StringComparer.Ordinal) { "grass_w", "rock_w", "track_ft" };

        /// nat_zones(mask8, tdf_bytes, base_level, W, H, S, groove_tdir, groove_auto) (--zones nat / nat2): {1..4: the layer values in the
        /// engine's cell order (index = column * W + row of the image grid [row -z, col x])} from the build's DetailMask (the nat_look
        /// weights, sampled every G / W texels) and the race corridor on the W grid (signed distance <= track_ft = the course); nat2 (ng
        /// given) adds Untamed's painted groove. Returns (layers, record).
        public static (long[][] layers, JObj record) NatZones(byte[] mask8, byte[] tdf, string baseLevel, int W, int H, double S = 2047.0, UxNatGroundMaps grooveNg = null, bool grooveAuto = false,
            string extraGrooveRx = null, bool freeDrag = false, bool eventLap = false)
        {
            if (!NAT_ZONES.TryGetValue(baseLevel, out var zt)) throw new UxException("no national zone profile for " + baseLevel);
            var z = new Dictionary<string, double>(StringComparer.Ordinal); foreach (var (k, v) in zt) z[k] = v;
            var pr = NAT_PROFILES[baseLevel];
            int gk = pr.grass, rk = pr.rock;
            UxBin.Require(W == H, "nat_zones: a square zone grid was expected");
            // eventLap (an event course, UxEvent.Enabled): a chute-less tdf's lap and side sections are the race course here (the course's wheel
            // drag on its asphalt, not the off-course drag); every other track as before
            bool[] corr = CorridorMask(tdf, S, W, eventLap);
            var notC = new bool[W * W]; for (int i = 0; i < notC.Length; i++) notC[i] = !corr[i];
            int[] d2o = Edt2(notC, W), d2i = Edt2(corr, W);
            double cs = S / W;
            var track = new bool[W * W];
            for (int i = 0; i < track.Length; i++) track[i] = Math.Sqrt(d2o[i]) * cs - Math.Sqrt(d2i[i]) * cs <= z["track_ft"];
            int[] mi = new int[W]; for (int i = 0; i < W; i++) mi[i] = (int)((long)i * G / W);
            long grooveAdded = -1;
            if (grooveNg != null)
            {   // --zones nat2 (DESIGN 24.17): + Untamed's painted groove (G x G, image grid as nat_look)
                short[] mg = grooveNg.MatOnClient(S);
                List<int> gid;
                if (grooveAuto) gid = NatGrooveIds(grooveNg.matNames, mg, CorridorMask(tdf, S), true, extraGrooveRx);
                else { gid = new List<int>(); for (int k = 0; k < grooveNg.matNames.Length; k++) if (IsGroove(grooveNg.matNames[k], extraGrooveRx)) gid.Add(k); }
                bool[] groove = IsIn(mg, gid);
                grooveAdded = 0;
                for (int r = 0; r < W; r++)
                    for (int c = 0; c < W; c++)
                    {
                        bool gw = groove[mi[r] * G + mi[c]];
                        int i = r * W + c;
                        if (gw && !track[i]) grooveAdded++;
                        track[i] = track[i] || gw;
                    }
            }
            long trackPx = 0, grassPx = 0, rockPx = 0;
            var L = new long[5][]; for (int k = 1; k <= 4; k++) L[k] = new long[W * W];
            for (int r = 0; r < W; r++)
                for (int c = 0; c < W; c++)
                {
                    int i = r * W + c, s = (mi[r] * G + mi[c]) * 4;
                    double wg = mask8[s + gk] / 255.0 * MASK_SCALE, wr = mask8[s + rk] / 255.0 * MASK_SCALE;
                    bool t = track[i], grass = wg >= z["grass_w"] && !t, rock = wr >= z["rock_w"] && !t;
                    if (t) trackPx++; if (grass) grassPx++; if (rock) rockPx++;
                    int e = c * W + r;                                  // image [row -z, col x] -> engine (the transpose, flattened)
                    L[1][e] = (long)z["L0"];
                    // freeDrag (a freestyle world: no race course, so off-course drag would cap the speed almost everywhere): the course's wheel
                    // drag on every cell; grip, dust and audio stay as they are
                    L[2][e] = (long)(freeDrag || t ? z["L1_track"] : grass ? z["L1_grass"] : z["L1_off"]);
                    L[3][e] = (long)(t ? z["L2_track"] : rock ? z["L2_rock"] : grass ? z["L2_grass"] : z["L2_off"]);
                    L[4][e] = (long)(rock ? z["L3_rock"] : grass ? z["L3_grass"] : z["L3_dirt"]);
                }
            var vals = new JObj(); foreach (var (k, v) in zt) vals.Set(k, NAT_ZONES_FLOAT.Contains(k) ? (object)v : (long)v);
            var rec = new JObj().Set("mode", "nat").Set("base", baseLevel).Set("profile", NAT_ZONES_SOURCE).Set("track_px", trackPx).Set("grass_px", grassPx)
                .Set("rock_px", rockPx).Set("values", vals);
            if (grooveNg != null) rec.Set("mode", "nat2").Set("groove_px_added", grooveAdded);
            if (eventLap) rec.Set("event_course", "a tdf without a kind-4 chute: every section is the race course (course wheel drag on it)");
            if (freeDrag) rec.Set("wheel_drag", "course value " + ((long)z["L1_track"]).ToString(System.Globalization.CultureInfo.InvariantCulture) + " everywhere (freestyle world: no race course)");
            return (L, rec);
        }

        /// An all-mesh world's hard ground in the zone maps (UxCommon.IsHardGround by the Untamed terrain material under each cell's centre,
        /// the ground layout on the client grid as NatZones' groove): layer 0 (grip) HARD_L0 = 4 (0.8 against the dirt's 0.5), layer 1 (wheel
        /// drag) HARD_L1 = 0 (none against 0.25), layer 2 (dust) and layer 3 (audio zone) the profile's rock / stone values. The core reads
        /// these under a wheel on mesh ground only on a track that ships the mesh-ground marker (core/game/map_scale.h MESH GROUND); dust
        /// and audio zones are read by x, z either way. layers: NatZones' (1 .. 4, engine order, W x W). Returns the record.
        public const long HARD_L0 = 4, HARD_L1 = 0, HARD_L2 = 5, HARD_L3 = 5;
        public static JObj HardGroundZones(long[][] layers, UxNatGroundMaps ng, int W, double S)
        {
            short[] mg = ng.MatOnClient(S);
            var hard = new bool[ng.matNames.Length]; var names = new List<object>();
            for (int k = 0; k < hard.Length; k++) if (UxCommon.IsHardGround(ng.matNames[k])) { hard[k] = true; names.Add(ng.matNames[k]); }
            long cells = 0;
            for (int r = 0; r < W; r++)
                for (int c = 0; c < W; c++)
                {
                    int m = mg[(int)((long)r * G / W) * G + (int)((long)c * G / W)];
                    if (m < 0 || m >= hard.Length || !hard[m]) continue;
                    int e = c * W + r;                                  // image [row -z, col x] -> engine (the transpose, flattened)
                    layers[1][e] = HARD_L0; layers[2][e] = HARD_L1; layers[3][e] = HARD_L2; layers[4][e] = HARD_L3;
                    cells++;
                }
            return new JObj().Set("materials", names).Set("cells", cells).Set("cell_ft", UxNp.PyRound(S / W, 3))
                .Set("values", new JObj().Set("L0", HARD_L0).Set("L1", HARD_L1).Set("L2", HARD_L2).Set("L3", HARD_L3));
        }
    }
}
