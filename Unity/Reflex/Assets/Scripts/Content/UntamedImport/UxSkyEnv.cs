// MX vs ATV Untamed converter, assembly parts: the port of the Python reference converter's ux_skyenv.py (DESIGN 24.55, the nationals'
// visual round): --level-env untamed, a national's own sky and light from its Untamed level in place of the national base's (NAT_Bedford's)
// midday.
//   sky    the Untamed sky panorama (the textured sky ModelRSData) resampled onto the base dome's lat-long layout (u = (90 - az) / 360,
//          v = 1 - el / 90) as seen from the start gate: texture UXS_SkyMap (DXT1) and material UXS_Sky (the base sky material with its one
//          texture name changed); the base SkyRSData's MaterialList points at UXS_Sky.
//   light  the base AmbientDirectionalLight edited in place: sun = -(Untamed IBL matrix row 2), sun colour = SunColor, the four fills a
//          non-negative least-squares fit (Lawson-Hanson, UxNnls) of the IBL diffuse cube minus the sun lobe over 2048 hemisphere
//          directions, bounce = the cube straight down; two gains calibrate Sutherlin Valley to the base's own sun / fill luminance
//          (UNTAMED_NATIONALS.md open question 6: Sutherlin's IBL is read straight from its disc scene), an exposure keeps the base's flat
//          ground light; sun elevation >= 20 deg. A free ride world (UxCommon.IsFrWorld) keeps Untamed's own sun / sky balance instead: one
//          gain for the sun, the fills and the bounce (only the exposure), since the Sutherlin gains (sun x 0.254, fills x 0.517) halve the
//          sun against the sky and left every free ride world's ground flat and blue under its sky light (2026-12-01). A baked spherical light map UXS_LightSLM (128 px DXT5) with AutoSphericalLightMap 1,
//          UsesOldLighting 0.
//   hdr    --level-env-hdr SX_FortDodge: the stock night stadium's HDRSettings values copied into the base's (Crawley Creek A / B). A free
//          ride world then takes a fixed exposure (Min = Max Camera Adaptation = 2 x Key Value): Untamed has no eye adaptation.
//   water  the Untamed specular cube (A16B16G16R16F, scaled by the Sutherlin calibration of reflection cubes) as the source of the EC water's
//          reflection copy (UxBuildTrack.WaterReflection).
//   UxSkyEnv.LevelEnv(...)          Builder.level_env (the builder part: record, extra assets, the edited base entities, the water cube)
// Numbers: numpy's float64 sin / cos / arctan2 / arcsin are the C library's (Math.*: the ucrt on Windows, open question 8 elsewhere);
// np.radians / np.degrees multiply by pi / 180 and 180 / pi; norm(axis=1) of (m, 3) rows is sqrt((x*x + y*y) + z*z); a vector norm is
// sqrt(ddot) (UxRaceNum.Norm3); (m, 3) @ (3,) is UxNp.MatVec3 and (m, 3) @ (3, 3) UxNp.MatMul (cblas); means along axis 0 add row by row.
// scipy.optimize.nnls (scipy 1.18: C Lawson-Hanson over OpenBLAS ddot / dnrm2 / dlarfgp / dlarf / dlartgp) is ported in UxNnls with the
// OpenBLAS kernels it runs (SkylakeX build: the ddot AVX-512 / AVX2 accumulators, the x87 dnrm2 with four accumulators at double precision,
// the dgemv_t one-column SSE2 kernel, the daxpy FMA) and the netlib LAPACK routines; UxLstsq adds dgemv_t's two-column SSE2 kernel.
// UxLstsq (here for those kernel models): np.linalg.lstsq of small overdetermined problems (numpy's own dgelsd over OpenBLAS 0.3.34 and
// LAPACK 3.12.1: dgeqr2, dgebd2, dlalsd / dbdsqr) for ux_dirtlook.ground_colour (UxDirtLook.GroundColour) and ux_hfunder.bump_lift (UxHfUnder).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_skyenv.py.
    public static class UxSkyEnv
    {
        public const string SKY_TEX = "UXS_SkyMap", SKY_MAT = "UXS_Sky", SLM_TEX = "UXS_LightSLM", CAL_LEVEL = "Sutherlin_Valley_WORLD";
        public const double ELEV_MIN = 20.0;
        public const int SLM_SIZE = 128, GRID_W = 2880, GRID_H = 1440, HEMI_N = 2048;
        public static readonly double[] FILL_AZ = { 135.0, -135.0, 45.0, -45.0 };
        public static readonly (string colour, string intensity)[] FILL_PROPS =
        {
            ("BackLightColor", "BackLightColorIntensity"), ("SideLightAColor", "SideLightAColorIntensity"),
            ("SideLightBColor", "SideLightBColorIntensity"), ("FrontLightColor", "FrontLightColorIntensity"),
        };
        public static readonly string[] HDR_PROPS =
        {
            "Bloom Attenuation", "HDR Adaptation Rate", "Max Camera Adaptation", "Min Camera Adaptation",
            "Max Bloom Luminance", "Min Bloom Luminance", "Key Value", "WholeSceneBloomAmount",
        };
        const double DEG = 180.0 / Math.PI, RAD = Math.PI / 180.0;

        /// lum(c): 0.3 r + 0.59 g + 0.11 b.
        public static double Lum(double r, double g, double b) => 0.3 * r + 0.59 * g + 0.11 * b;
        public static double Lum(double[] c, int o = 0) => Lum(c[o], c[o + 1], c[o + 2]);

        // ============================================================================================ Untamed sources
        /// untamed_env(lv): the textured sky ModelRSData, the ImageBasedLight entity and the start gate height.
        public sealed class Env
        {
            public string skyEntity, skyModel, skySurface, skyMaterial, skyTexture; public long skyId; public double[] skyMatrix;
            public double groundY;
            public long iblId; public string diffuse, specular; public double[] sunColor, iblMatrix;
            public JObj IblRecord() => new JObj().Set("id", iblId).Set("diffuse", diffuse).Set("specular", specular).Set("sun_color", L(sunColor));
        }
        static List<object> L(double[] v) { var l = new List<object>(v.Length); foreach (double x in v) l.Add(x); return l; }
        static double[] Nums(object v) { var l = (List<object>)v; var r = new double[l.Count]; for (int i = 0; i < r.Length; i++) r[i] = UxJson.Num(l[i]); return r; }
        static string AssetOf(JObj p, string key) => (p.Get(key) as JObj)?.Get("asset") as string;

        /// untamed_env(lv) from the level stage's level.json (the work store) and the disc's extracted materials.
        public static Env UntamedEnv(UxDiscLevel disc, JObj levelJson)
        {
            var ents = (List<object>)levelJson.Get("entities");
            var ibl = new List<JObj>();
            foreach (object eo in ents) if (eo is JObj e && e.Get("type") as string == "ImageBasedLightRSData") ibl.Add(e);
            if (ibl.Count != 1) throw new UxException(disc.lv.disc + ": " + ibl.Count + " ImageBasedLightRSData (want 1)");
            var skies = new List<Env>();
            foreach (object eo in ents)
            {
                var e = (JObj)eo; var P = (JObj)e.Get("props");
                if (e.Get("type") as string != "ModelRSData") continue;
                string model = AssetOf(P, "ModelAsset") ?? "";
                string name = e.Get("name") as string ?? "";
                if (UxCommon.PyLower(name).IndexOf("sky", StringComparison.Ordinal) < 0 && UxCommon.PyLower(model).IndexOf("sky", StringComparison.Ordinal) < 0) continue;
                if (!(P.Get("MaterialList") is List<object> ml)) continue;
                foreach (object mo in ml)
                {
                    string m = (mo as JObj)?.Get("asset") as string;
                    var mat = UxMat.ReadMaterial(disc.ReadExtract(m, "material"));
                    var tex = new List<string>();
                    foreach (var ps in mat.passes) foreach (var t in ps.textures) tex.Add(t.Key);
                    if (tex.Count > 0)
                        skies.Add(new Env
                        {
                            skyEntity = name, skyId = UxJson.Int(e.Get("id")), skyModel = model, skySurface = AssetOf(P, "SurfaceAsset") ?? model,
                            skyMaterial = m, skyTexture = tex[0], skyMatrix = Nums(P.Get("Matrix")),
                        });
                }
            }
            if (skies.Count != 1)
            {
                var names = new List<object>(); foreach (var s in skies) names.Add(s.skyEntity);
                throw new UxException(disc.lv.disc + ": " + skies.Count + " textured sky models (want 1): " + UxRaceNum.PyRepr(names));
            }
            var env = skies[0];
            var gate = UxJson.Get(levelJson, "race_poses", "TO_StartingGate") as JObj;
            env.groundY = gate != null && gate.Get("matrix") is List<object> gm ? UxJson.Num(gm[13]) : 0.0;
            FillIbl(env, (JObj)ibl[0].Get("props"), UxJson.Int(ibl[0].Get("id")));
            return env;
        }
        static double F32s(double x) { float v = (float)x; return (double)v == x && !float.IsInfinity(v) ? UxLevel.F32Shortest(v) : x; }
        static void FillIbl(Env env, JObj P, long id)
        {
            env.iblId = id; env.diffuse = AssetOf(P, "DiffuseCubeMap"); env.specular = AssetOf(P, "SpecularCubeMap");
            env.sunColor = Nums(P.Get("SunColor")); env.iblMatrix = Nums(P.Get("Matrix"));
        }
        /// The calibration level's ImageBasedLight straight from its disc scene (open question 6): the props the level stage would write.
        public static Env CalibrationEnv(UxDiscLevel cal, CancellationToken cancel = default)
        {
            var found = new List<UxEntity>(); var ids = new HashSet<long>();
            foreach (var s in UxXScene.Load(cal.ReadFile("scene", cancel)))
                foreach (var e in s.Entities())
                    if (e.type == "ImageBasedLightRSData" && ids.Add(e.Id)) found.Add(e);
            if (found.Count != 1) throw new UxException(cal.lv.disc + ": " + found.Count + " ImageBasedLightRSData (want 1)");
            var env = new Env();
            FillIbl(env, found[0].props, found[0].Id);
            // as level.json holds them (ux_level's _f32s: a float32 value becomes the double of its shortest decimal)
            for (int i = 0; i < env.sunColor.Length; i++) env.sunColor[i] = F32s(env.sunColor[i]);
            for (int i = 0; i < env.iblMatrix.Length; i++) env.iblMatrix[i] = F32s(env.iblMatrix[i]);
            return env;
        }

        // ============================================================================================ cube maps
        /// cube_faces(t): level 0 of an Untamed float cube as 6 faces of n x n x 3 float64 (D3D face order +X -X +Y -Y +Z -Z).
        public static double[][] CubeFaces(UxTexture t, out int n)
        {
            if (t.faces != 6) throw new UxException("not a cube texture");
            var F = new double[6][]; n = t.surfaces[0].w;
            int c = 0;
            for (int f = 0; f < 6; f++)
            {
                var b = t.LevelBlocks(0, f, 0);
                float[] fl = t.FloatLevel(0, f, 0);
                c = b.bpb / 2;
                UxBin.Require(b.hb == n && b.wb == n && c >= 3, "cube face " + f + ": " + b.wb + "x" + b.hb + " x " + c);
                var o = new double[n * n * 3];
                for (int i = 0; i < n * n; i++) for (int k = 0; k < 3; k++) o[3 * i + k] = fl[c * i + k];
                F[f] = o;
            }
            return F;
        }

        /// cube_sample(F, d): nearest-texel lookup of directions d (m, 3) -> (m, 3).
        public static double[] CubeSample(double[][] F, int n, double[] d)
        {
            int m = d.Length / 3; var r = new double[m * 3];
            for (int i = 0; i < m; i++)
            {
                double x0 = d[3 * i], y0 = d[3 * i + 1], z0 = d[3 * i + 2];
                double nn = Math.Sqrt((x0 * x0 + y0 * y0) + z0 * z0);
                double x = x0 / nn, y = y0 / nn, z = z0 / nn;
                double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
                int axis = ax >= ay ? (ax >= az ? 0 : 2) : (ay >= az ? 1 : 2);        // argmax: the first maximum
                int face; double uu, ww, ma;
                if (axis == 0 && x > 0) { face = 0; uu = -z; ww = -y; ma = x; }
                else if (axis == 0) { face = 1; uu = z; ww = -y; ma = -x; }
                else if (axis == 1 && y > 0) { face = 2; uu = x; ww = z; ma = y; }
                else if (axis == 1) { face = 3; uu = x; ww = -z; ma = -y; }
                else if (z > 0) { face = 4; uu = x; ww = -y; ma = z; }
                else { face = 5; uu = -x; ww = -y; ma = -z; }
                double u = uu / Math.Abs(ma), w = ww / Math.Abs(ma);
                int px = ClipI(TruncI((u + 1) / 2 * n), 0, n - 1), py = ClipI(TruncI((w + 1) / 2 * n), 0, n - 1);
                int o = 3 * (py * n + px);
                r[3 * i] = F[face][o]; r[3 * i + 1] = F[face][o + 1]; r[3 * i + 2] = F[face][o + 2];
            }
            return r;
        }
        static int ClipI(long v, int lo, int hi) => v < lo ? lo : v > hi ? hi : (int)v;
        /// astype(int) of a float64: truncation toward zero (NaN / out of range: numpy gives INT64_MIN).
        static long TruncI(double v) => double.IsNaN(v) || v >= 9.2e18 || v <= -9.2e18 ? long.MinValue : (long)v;

        /// _hemisphere(n): the Fibonacci spiral of upper-hemisphere normals (n, 3).
        public static double[] Hemisphere(int n = HEMI_N)
        {
            var N = new double[n * 3];
            double g3 = 3 - Math.Sqrt(5);                               // a = i * pi * (3 - sqrt 5), left to right
            for (int k = 0; k < n; k++)
            {
                double i = k + 0.5, y = i / n, r = Math.Sqrt(1 - y * y), a = i * Math.PI * g3;
                N[3 * k] = r * Math.Cos(a); N[3 * k + 1] = y; N[3 * k + 2] = r * Math.Sin(a);
            }
            return N;
        }

        /// fill_dirs(sun, offset_deg): the four fill directions of the Reflex rig.
        public static double[][] FillDirs(double[] sun, double offsetDeg)
        {
            double phi = Math.Atan2(sun[2], sun[0]), e = offsetDeg * RAD;
            var r = new double[4][];
            for (int k = 0; k < 4; k++)
            {
                double a = phi + FILL_AZ[k] * RAD;
                r[k] = new[] { Math.Cos(e) * Math.Cos(a), Math.Sin(e), Math.Cos(e) * Math.Sin(a) };
            }
            return r;
        }
        static double[] Unit3(double[] v) { double n = UxRaceNum.Norm3(v[0], v[1], v[2]); return new[] { v[0] / n, v[1] / n, v[2] / n }; }

        /// raw_rig(lv, offset_deg): the Untamed light in Untamed units.
        public sealed class RawRig
        {
            public double[] sun, sunColor, bounce; public double[][] fills; public double rmse, peakDotSun; public Env env;
            /// unit checkpoints (the reference dumps): N, the cube samples, the nnls calls (A columns, b, x, rnorm).
            public double[] N, T; public List<(double[] A, double[] b, double[] x, double r)> nnls = new List<(double[], double[], double[], double)>();
        }
        public static RawRig MakeRawRig(Env env, UxDiscLevel disc, double offsetDeg, CancellationToken cancel = default)
        {
            var m = env.iblMatrix;
            var sun = Unit3(new[] { -m[8], -m[9], -m[10] });
            var F = CubeFaces(new UxTexture(disc.ReadExtract(env.diffuse, "texture", cancel)), out int n);
            double[] N = Hemisphere();
            int M = N.Length / 3;
            double[] T = CubeSample(F, n, N);
            double[] sc = { env.sunColor[0], env.sunColor[1], env.sunColor[2] };
            double[] ns = UxNp.MatVec3(N, M, sun);
            var resid = new double[M * 3];
            for (int i = 0; i < M; i++) { double c = Math.Max(ns[i], 0); for (int k = 0; k < 3; k++) resid[3 * i + k] = T[3 * i + k] - c * sc[k]; }
            var Ld = FillDirs(sun, offsetDeg);
            var A = new double[M * 4];
            for (int j = 0; j < 4; j++) { double[] v = UxNp.MatVec3(N, M, Ld[j]); for (int i = 0; i < M; i++) A[4 * i + j] = Math.Max(v[i], 0); }
            var rr = new RawRig { sun = sun, sunColor = sc, env = env, N = N, T = T, fills = new double[4][] };
            for (int j = 0; j < 4; j++) rr.fills[j] = new double[3];
            double err = 0.0;
            for (int ch = 0; ch < 3; ch++)
            {
                var b = new double[M]; for (int i = 0; i < M; i++) b[i] = resid[3 * i + ch];
                var (x, r) = UxNnls.Solve(A, M, 4, b);
                for (int j = 0; j < 4; j++) rr.fills[j][ch] = x[j];
                err += r * r;
                rr.nnls.Add((A, b, x, r));
            }
            rr.bounce = CubeSample(F, n, new[] { 0.0, -1.0, 0.0 });
            int best = 0; double bl = double.NegativeInfinity;
            for (int i = 0; i < M; i++) { double l = Lum(T, 3 * i); if (l > bl || double.IsNaN(l) && !double.IsNaN(bl)) { bl = l; best = i; } }
            rr.rmse = Math.Sqrt(err / (3 * M));
            rr.peakDotSun = UxNp.Dot(new[] { N[3 * best], N[3 * best + 1], N[3 * best + 2] }, sun);
            return rr;
        }

        /// base_light(P): the base light's sun, sun colour / fills / bounce (colour x intensity) and direction offset.
        public sealed class BaseLight { public double[] sun, sunColor, bounce; public double[][] fills; public double offset; }
        public static BaseLight MakeBaseLight(UxEntities.PropMap P)
        {
            double[] G(string k) { var l = (List<object>)UxEntities.GetValue(P[k]); var r = new double[l.Count]; for (int i = 0; i < r.Length; i++) r[i] = UxJson.Num(l[i]); return r; }
            double[] Rgb(string c, string i) { var v = G(c); double k = UxJson.Num(UxEntities.GetValue(P[i])); return new[] { v[0] * k, v[1] * k, v[2] * k }; }
            var m = G("Matrix");
            var bl = new BaseLight { sun = Unit3(new[] { -m[8], -m[9], -m[10] }), sunColor = Rgb("SunLightColor", "SunLightColorIntensity"), fills = new double[4][],
                bounce = Rgb("BounceLightColor", "BounceLightColorIntensity"), offset = UxJson.Num(UxEntities.GetValue(P["_Light Direction Offset"])) };
            for (int k = 0; k < 4; k++) bl.fills[k] = Rgb(FILL_PROPS[k].colour, FILL_PROPS[k].intensity);
            return bl;
        }

        /// flat_light(sun, sun_color, fills, offset): the light on flat, unshadowed ground (Python sum(): left to right from 0).
        public static double FlatLight(double[] sun, double[] sunColor, double[][] fills, double offset)
        {
            var dirs = FillDirs(sun, offset);
            double s = 0;
            for (int k = 0; k < 4; k++) s += Math.Max(0.0, dirs[k][1]) * Lum(fills[k]);
            return 1.25 * Math.Max(0.0, sun[1]) * Lum(sunColor) + s;
        }
        static double SumLums(double[][] c) { var v = new double[c.Length]; for (int i = 0; i < v.Length; i++) v[i] = Lum(c[i]); return UxNp.Sum(v); }

        /// A free ride world's light against its Untamed screenshots (lit and shadowed ground of one colour, with the converted albedo there):
        /// the sun's gain and the fills' (and bounce's) per-channel tint applied after the untamed balance. Del Sol (2026-12-02): Untamed's
        /// sand shows at about its colour map x 1.0, neutral, shadow / lit (0.60, 0.60, 0.68); the rig's fit gave (1.51, 1.59, 1.84) on flat
        /// sand, shadow / lit (0.44, 0.47, 0.60): the bright sand clipped to blue-white under the blue sky fills. With sun x 0.72 and fills x
        /// (1.33, 1.14, 0.77): (1.49, 1.45, 1.38), shadow / lit (0.59, 0.58, 0.62); the rendered ground (0.72, 0.69, 0.63) against Untamed's
        /// (0.82, 0.76, 0.72). The other worlds' frames are within their screenshots' range (not calibrated).
        public sealed class FrBalance { public double sun; public double[] fill; public string why; }
        public static readonly Dictionary<string, FrBalance> FR_LIGHT_BALANCE = new Dictionary<string, FrBalance>(StringComparer.Ordinal)
        {
            { "DelSol_World", new FrBalance { sun = 0.72, fill = new[] { 1.33, 1.14, 0.77 }, why = "Untamed screenshots: lit sand ~ colour map x 1.0, shadow / lit 0.6" } },
        };

        /// rig(lv, base): the Reflex rig of a level, calibrated on CAL_LEVEL.
        public sealed class Rig
        {
            public double[] sun, sunUntamed, sunColor, bounce; public double[][] fills; public double elevationUntamed, offset, kSun, kFill, kBounce, exposure, fitRmse, peakDotSun;
            public Env env; public RawRig raw, cal;
        }
        /// untamedBalance: one gain for every term (the level's own sun / fill / bounce ratios; the exposure alone scales them).
        public static Rig MakeRig(Env env, UxDiscLevel disc, Env calEnv, UxDiscLevel calDisc, BaseLight b, CancellationToken cancel = default, bool untamedBalance = false)
        {
            double off = b.offset;
            var cal = MakeRawRig(calEnv, calDisc, off, cancel);
            double kSun = Lum(b.sunColor) / Lum(cal.sunColor);
            double kFill = SumLums(b.fills) / SumLums(cal.fills);
            double kBounce = Lum(b.bounce) / Math.Max(Lum(cal.bounce), 1e-6);
            if (untamedBalance) kSun = kFill = kBounce = 1.0;
            cancel.ThrowIfCancellationRequested();
            var r = MakeRawRig(env, disc, off, cancel);
            var sun = (double[])r.sun.Clone();
            double el = Math.Asin(sun[1]) * DEG;
            if (el < ELEV_MIN)
            {
                double h = UxRaceNum.PyHypot(sun[0], sun[2]), e = ELEV_MIN * RAD;
                sun = new[] { sun[0] / h * Math.Cos(e), Math.Sin(e), sun[2] / h * Math.Cos(e) };
            }
            var sc = Scale(r.sunColor, kSun); var fl = new double[4][]; for (int k = 0; k < 4; k++) fl[k] = Scale(r.fills[k], kFill);
            var bo = Scale(r.bounce, kBounce);
            double norm = FlatLight(b.sun, b.sunColor, b.fills, off) / FlatLight(sun, sc, fl, off);
            var g = new Rig { sun = sun, sunUntamed = r.sun, elevationUntamed = el, sunColor = Scale(sc, norm), bounce = Scale(bo, norm), offset = off,
                kSun = kSun, kFill = kFill, kBounce = kBounce, exposure = norm, fitRmse = r.rmse, peakDotSun = r.peakDotSun, env = env, raw = r, cal = cal, fills = new double[4][] };
            for (int k = 0; k < 4; k++) g.fills[k] = Scale(fl[k], norm);
            return g;
        }
        static double[] Scale(double[] v, double k) { var r = new double[v.Length]; for (int i = 0; i < r.Length; i++) r[i] = v[i] * k; return r; }

        /// slm_image(sun, fills, offset): the terrain's spherical light map, RGBA uint8 SLM_SIZE^2.
        public static byte[] SlmImage(double[] sun, double[][] fills, double offset)
        {
            int s = SLM_SIZE;
            var dirs = FillDirs(sun, offset);
            var N = new double[s * s * 3];
            for (int i = 0; i < s; i++)
                for (int j = 0; j < s; j++)
                {
                    double X = 2 * (j + 0.5) / s - 1, Z = 1 - 2 * (i + 0.5) / s;
                    double r = Math.Sqrt(X * X + Z * Z);
                    double sc = r > 1 ? 1 / Math.Max(r, 1e-9) : 1.0;
                    X *= sc; Z *= sc;
                    int o = 3 * (i * s + j);
                    N[o] = X; N[o + 1] = Math.Sqrt(UxNp.Clip(1 - X * X - Z * Z, 0, 1)); N[o + 2] = Z;
                }
            var rgb = new double[s * s * 3];
            for (int k = 0; k < 4; k++)
            {
                double[] v = MatVecRows(N, s, s, dirs[k]);
                for (int p = 0; p < s * s; p++) { double c = UxNp.Clip(v[p], 0, 1); for (int q = 0; q < 3; q++) rgb[3 * p + q] += c * fills[k][q]; }
            }
            double[] a = MatVecRows(N, s, s, sun);
            var img = new byte[s * s * 4];
            for (int p = 0; p < s * s; p++)
            {
                for (int q = 0; q < 3; q++) img[4 * p + q] = U8(UxNp.Round(UxNp.Clip(rgb[3 * p + q], 0, 1) * 255));
                img[4 * p + 3] = U8(UxNp.Round(UxNp.Clip(a[p], 0, 1) * 255));
            }
            return img;
        }
        /// (b, rows, 3) @ (3,): numpy matmul runs one gemv per leading index (rows >= 2: UxNp.MatVec3 per block).
        static double[] MatVecRows(double[] A, int blocks, int rows, double[] x)
        {
            var y = new double[blocks * rows];
            var blk = new double[rows * 3];
            for (int b = 0; b < blocks; b++)
            {
                Array.Copy(A, b * rows * 3, blk, 0, rows * 3);
                Array.Copy(UxNp.MatVec3(blk, rows, x), 0, y, b * rows, rows);
            }
            return y;
        }
        static byte U8(double v) => unchecked((byte)(long)v);

        /// adl_matrix(old, sun): a light matrix whose row 2 is -sun (orthonormal rows, the old translation kept).
        public static double[] AdlMatrix(IList<double> old, double[] sun)
        {
            var r2 = Unit3(new[] { -sun[0], -sun[1], -sun[2] });
            double[] up = { 0.0, 1.0, 0.0 };
            var r0 = Unit3(Cross(up, r2));
            var r1 = Cross(r2, r0);
            return new[] { r0[0], r0[1], r0[2], 0.0, r1[0], r1[1], r1[2], 0.0, r2[0], r2[1], r2[2], 0.0, old[12], old[13], old[14], old[15] };
        }
        /// np.cross of two 3-vectors.
        static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

        /// colour_props(c): ([r, g, b, 0] with max 1, intensity).
        public static (List<object> colour, double intensity) ColourProps(double[] c)
        {
            double k = Math.Max(Math.Max(c[0], c[1]), c[2]);
            if (k <= 0) return (new List<object> { 0.0, 0.0, 0.0, 0.0 }, 0.0);
            return (new List<object> { c[0] / k, c[1] / k, c[2] / k, 0.0 }, k);
        }

        // ============================================================================================ sky
        /// numpy float % (np.mod): the result takes the sign of the divisor.
        static double NpMod(double a, double b)
        {
            double m = a % b;                                           // C fmod
            if (m != 0) { if ((b < 0) != (m < 0)) m += b; }
            else m = b < 0 ? -0.0 : 0.0;
            return m;
        }

        /// check_dome(surface, rmesh): the max |uv - layout| over the base dome's vertices above the horizon, and their count.
        public static (double err, long n) CheckDome(byte[] surface)
        {
            double worst = double.NegativeInfinity; long cnt = 0;
            double du_max = double.NegativeInfinity, dv_max = double.NegativeInfinity;
            foreach (var g in UxRmesh.ReadSurface(surface))
            {
                int nv = g.VertexCount;
                for (int i = 0; i < nv; i++)
                {
                    int o = i * UxRmesh.STRIDE;
                    double px = (double)UxNp.HalfToFloat(UxBin.U16LE(g.verts, o)), py = (double)UxNp.HalfToFloat(UxBin.U16LE(g.verts, o + 2)), pz = (double)UxNp.HalfToFloat(UxBin.U16LE(g.verts, o + 4));
                    double u0 = (double)UxNp.HalfToFloat(UxBin.U16LE(g.verts, o + 20)), v0 = (double)UxNp.HalfToFloat(UxBin.U16LE(g.verts, o + 22));
                    double nn = Math.Sqrt((px * px + py * py) + pz * pz);
                    double dx = px / nn, dy = py / nn, dz = pz / nn;
                    var (u, w) = DomeUv(dx, dy, dz);
                    double el = Math.Asin(dy) * DEG;
                    if (!(el > 0.5 && el < 89.0)) continue;
                    cnt++;
                    double du = Math.Abs(u - u0); du = Math.Min(du, 1 - du);
                    double dv = Math.Abs(w - v0);
                    if (du > du_max || double.IsNaN(du)) du_max = du;
                    if (dv > dv_max || double.IsNaN(dv)) dv_max = dv;
                }
            }
            worst = Math.Max(du_max, dv_max);
            return (worst, cnt);
        }
        /// _dome_uv(d): u = (90 - az) / 360 mod 1, v = 1 - el / 90.
        static (double u, double v) DomeUv(double x, double y, double z)
        {
            double az = Math.Atan2(z, x) * DEG, el = Math.Asin(UxNp.Clip(y, -1, 1)) * DEG;
            return (NpMod((90.0 - az) / 360.0, 1.0), 1.0 - el / 90.0);
        }

        /// _lookup_grid(pos, uv, tris, gw, gh): the Untamed dome's UVs rasterised into an (az, el) grid (gh, gw, 2), gaps filled.
        public static double[] LookupGrid(double[] pos, double[] uv, int[] tris, int gw = GRID_W, int gh = GRID_H, CancellationToken cancel = default)
        {
            int nv = pos.Length / 3;
            var az = new double[nv]; var el = new double[nv];
            for (int i = 0; i < nv; i++)
            {
                double x = pos[3 * i], y = pos[3 * i + 1], z = pos[3 * i + 2];
                double nn = Math.Sqrt((x * x + y * y) + z * z);
                double dx = x / nn, dy = y / nn, dz = z / nn;
                az[i] = Math.Atan2(dz, dx) * DEG; el[i] = Math.Asin(UxNp.Clip(dy, -1, 1)) * DEG;
            }
            var o = new double[gh * gw * 2];
            for (int i = 0; i < o.Length; i++) o[i] = double.NaN;
            var a = new double[3]; var e = new double[3]; var xs = new double[3]; var ys = new double[3];
            for (int t = 0; t < tris.Length / 3; t++)
            {
                if ((t & 1023) == 0) cancel.ThrowIfCancellationRequested();
                int i0 = tris[3 * t], i1 = tris[3 * t + 1], i2 = tris[3 * t + 2];
                int[] vi = { i0, i1, i2 };
                for (int k = 0; k < 3; k++) { a[k] = az[vi[k]]; e[k] = el[vi[k]]; }
                double amin = Math.Min(Math.Min(a[0], a[1]), a[2]), amax = Math.Max(Math.Max(a[0], a[1]), a[2]);
                if (amax - amin > 180) for (int k = 0; k < 3; k++) if (a[k] < 0) a[k] += 360;
                double emax = Math.Max(Math.Max(e[0], e[1]), e[2]);
                if (emax > 89.9)
                {
                    int p = 0; for (int k = 1; k < 3; k++) if (e[k] > e[p]) p = k;
                    int q0 = p == 0 ? 1 : 0, q1 = p == 2 ? 1 : 2;
                    a[p] = (a[q0] + a[q1]) / 2;
                }
                foreach (double shift in new[] { 0.0, -360.0 })
                {
                    for (int k = 0; k < 3; k++) { xs[k] = (a[k] + shift + 180) / 360 * gw; ys[k] = (90 - e[k]) / 180 * gh; }
                    double xmin = Math.Min(Math.Min(xs[0], xs[1]), xs[2]), xmax = Math.Max(Math.Max(xs[0], xs[1]), xs[2]);
                    double ymin = Math.Min(Math.Min(ys[0], ys[1]), ys[2]), ymax = Math.Max(Math.Max(ys[0], ys[1]), ys[2]);
                    int x0 = (int)Math.Max(0, Math.Floor(xmin)), x1 = (int)Math.Min(gw - 1, Math.Ceiling(xmax));
                    int y0 = (int)Math.Max(0, Math.Floor(ymin)), y1 = (int)Math.Min(gh - 1, Math.Ceiling(ymax));
                    if (x1 < x0 || y1 < y0) continue;
                    double den = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2]);
                    if (Math.Abs(den) < 1e-12) continue;
                    for (int r = y0; r <= y1; r++)
                    {
                        double Y = r + 0.5;
                        for (int c = x0; c <= x1; c++)
                        {
                            double X = c + 0.5;
                            double l0 = ((ys[1] - ys[2]) * (X - xs[2]) + (xs[2] - xs[1]) * (Y - ys[2])) / den;
                            double l1 = ((ys[2] - ys[0]) * (X - xs[2]) + (xs[0] - xs[2]) * (Y - ys[2])) / den;
                            double l2 = 1 - l0 - l1;
                            if (!(l0 >= -1e-6 && l1 >= -1e-6 && l2 >= -1e-6)) continue;
                            int q = 2 * (r * gw + c);
                            for (int k = 0; k < 2; k++) o[q + k] = l0 * uv[2 * i0 + k] + l1 * uv[2 * i1 + k] + l2 * uv[2 * i2 + k];
                        }
                    }
                }
            }
            // per column: rows above the first covered row take it, rows below the last take that, interior holes the nearest covered row
            var okRows = new List<int>();
            for (int c = 0; c < gw; c++)
            {
                okRows.Clear();
                for (int r = 0; r < gh; r++) if (!double.IsNaN(o[2 * (r * gw + c)])) okRows.Add(r);
                if (okRows.Count == 0) continue;
                int f0 = okRows[0], fl = okRows[okRows.Count - 1];
                for (int r = 0; r < f0; r++) Copy2(o, r, c, f0, c, gw);
                for (int r = fl + 1; r < gh; r++) Copy2(o, r, c, fl, c, gw);
                for (int g = f0; g <= fl; g++)
                {
                    if (!double.IsNaN(o[2 * (g * gw + c)])) continue;
                    int best = okRows[0]; long bd = Math.Abs((long)okRows[0] - g);
                    foreach (int k in okRows) { long dd = Math.Abs((long)k - g); if (dd < bd) { bd = dd; best = k; } }
                    Copy2(o, g, c, best, c, gw);
                }
            }
            var empty = new List<int>(); for (int c = 0; c < gw; c++) if (double.IsNaN(o[2 * c])) empty.Add(c);
            foreach (int c in empty)
            {
                int best = -1; long bd = long.MaxValue;
                for (int g = 0; g < gw; g++) if (!double.IsNaN(o[2 * g])) { long dd = Math.Abs((long)g - c); if (dd < bd) { bd = dd; best = g; } }
                if (best < 0) throw new UxException("sky lookup grid: no covered column");
                for (int r = 0; r < gh; r++) Copy2(o, r, c, r, best, gw);
            }
            return o;
        }
        static void Copy2(double[] o, int r, int c, int rs, int cs, int gw) { o[2 * (r * gw + c)] = o[2 * (rs * gw + cs)]; o[2 * (r * gw + c) + 1] = o[2 * (rs * gw + cs) + 1]; }

        /// _bilinear_wrap(img, u, v) of one point: u wraps, v clamps.
        static void BilinearWrap(double[] img, int h, int w, double u, double v, double[] o)
        {
            double x = NpMod(u, 1.0) * w - 0.5, y = UxNp.Clip(v, 0, 1) * h - 0.5;
            double fx0 = Math.Floor(x), fy0 = Math.Floor(y);
            long x0 = (long)fx0, y0 = (long)fy0;
            double fx = x - x0, fy = y - y0;
            int x0m = (int)UxNp.Mod(x0, w), x1m = (int)UxNp.Mod(x0 + 1, w);
            int y0c = ClipI(y0, 0, h - 1), y1c = ClipI(y0 + 1, 0, h - 1);
            for (int k = 0; k < 3; k++)
                o[k] = (img[3 * (y0c * w + x0m) + k] * (1 - fx) + img[3 * (y0c * w + x1m) + k] * fx) * (1 - fy) +
                       (img[3 * (y1c * w + x0m) + k] * (1 - fx) + img[3 * (y1c * w + x1m) + k] * fx) * fy;
        }

        /// sky_image(lv, base_sky_matrix, size): the Untamed panorama on the base dome's layout seen from the start gate.
        public sealed class SkyResult { public byte[] rgb; public int w, h; public JObj record; public double[] grid; }
        public static SkyResult SkyImage(UxDiscLevel disc, Env env, IList<double> baseSkyMatrix, string textureFile, int size = 0, CancellationToken cancel = default)
        {
            var groups = UxMesh.ReadSurface(disc.ReadExtract(env.skySurface, "surface"));
            var t = new UxTexture(disc.ReadExtract(env.skyTexture, "texture"));
            var im = t.Rgba(0, 0, 0);
            int sh = im.h, sw = im.w;
            var src = new double[sh * sw * 3];
            for (int i = 0; i < sh * sw; i++) for (int k = 0; k < 3; k++) src[3 * i + k] = im.data[im.c * i + k];
            var mu = env.skyMatrix;
            double[] cam = { mu[12], env.groundY, mu[14] };
            double[] R = { mu[0], mu[1], mu[2], mu[4], mu[5], mu[6], mu[8], mu[9], mu[10] };
            var pos = new List<double>(); var uvs = new List<double>(); var tri = new List<int>(); int kk = 0;
            foreach (var g in groups)
            {
                int n = g.nverts;
                var P = new double[n * 3]; for (int i = 0; i < n * 3; i++) P[i] = g.pos[i];
                var Q = UxNp.MatMul(P, n, 3, R, 3);
                for (int i = 0; i < n; i++) for (int c = 0; c < 3; c++) pos.Add((Q[3 * i + c] + mu[12 + c]) - cam[c]);
                float[] u2 = g.uv0.Floats(2);
                for (int i = 0; i < n * 2; i++) uvs.Add(u2[i]);
                foreach (int ix in g.tris) tri.Add(ix + kk);
                kk += n;
            }
            var grid = LookupGrid(pos.ToArray(), uvs.ToArray(), tri.ToArray(), GRID_W, GRID_H, cancel);
            int w = size > 0 ? size : Math.Min(4096, Math.Max(1024, 1 << (int)UxNp.Round(Log2(sw))));
            int h = w / 4;
            double[] mb = { baseSkyMatrix[0], baseSkyMatrix[1], baseSkyMatrix[2], baseSkyMatrix[4], baseSkyMatrix[5], baseSkyMatrix[6], baseSkyMatrix[8], baseSkyMatrix[9], baseSkyMatrix[10] };
            var rot = new double[9];
            for (int r = 0; r < 3; r++)
            {
                double nn = Math.Sqrt((mb[3 * r] * mb[3 * r] + mb[3 * r + 1] * mb[3 * r + 1]) + mb[3 * r + 2] * mb[3 * r + 2]);
                for (int c = 0; c < 3; c++) rot[3 * r + c] = mb[3 * r + c] / nn;
            }
            var img = new double[h * w * 3];
            var row = new double[w * 3]; var px = new double[3];
            for (int i = 0; i < h; i++)
            {
                if ((i & 31) == 0) cancel.ThrowIfCancellationRequested();
                double V = (i + 0.5) / h;
                double elv = (90.0 * (1 - V)) * RAD;
                for (int j = 0; j < w; j++)
                {
                    double U = (j + 0.5) / w;
                    double azv = (90.0 - 360.0 * U) * RAD;
                    row[3 * j] = Math.Cos(elv) * Math.Cos(azv); row[3 * j + 1] = Math.Sin(elv); row[3 * j + 2] = Math.Cos(elv) * Math.Sin(azv);
                }
                var dw = UxNp.MatMul(row, w, 3, rot, 3);
                for (int j = 0; j < w; j++)
                {
                    double waz = Math.Atan2(dw[3 * j + 2], dw[3 * j]) * DEG, wel = Math.Asin(UxNp.Clip(dw[3 * j + 1], -1, 1)) * DEG;
                    int gx = ClipI(TruncI((waz + 180) / 360 * GRID_W), 0, GRID_W - 1), gy = ClipI(TruncI((90 - wel) / 180 * GRID_H), 0, GRID_H - 1);
                    int q = 2 * (gy * GRID_W + gx);
                    BilinearWrap(src, sh, sw, grid[q], grid[q + 1], px);
                    for (int k = 0; k < 3; k++) img[3 * (i * w + j) + k] = px[k];
                }
            }
            var mean = new double[3];
            for (int p = 0; p < h * w; p++) for (int k = 0; k < 3; k++) mean[k] += img[3 * p + k];
            var rgb = new byte[h * w * 3];
            for (int p = 0; p < rgb.Length; p++) rgb[p] = U8(UxNp.Clip(UxNp.Round(img[p]), 0, 255));
            var rec = new JObj().Set("entity", env.skyEntity).Set("model", env.skyModel).Set("texture", env.skyTexture).Set("texture_file", textureFile)
                .Set("source_size", new List<object> { (long)sw, (long)sh }).Set("size", new List<object> { (long)w, (long)h })
                .Set("camera_drop_ft", UxNp.PyRound(mu[13] - env.groundY, 1))
                .Set("mean_rgb", new List<object> { UxNp.PyRound(mean[0] / (h * w), 1), UxNp.PyRound(mean[1] / (h * w), 1), UxNp.PyRound(mean[2] / (h * w), 1) });
            return new SkyResult { rgb = rgb, w = w, h = h, record = rec, grid = grid };
        }
        /// math.log2 of a positive int: exact for a power of two (the only sizes the sky textures have; others round the same way).
        static double Log2(int v) { int e = 0; while ((1 << e) < v) e++; return (1 << e) == v ? e : Math.Log(v) / Math.Log(2); }

        /// sky_material(base material, base texture): the base sky material with its one texture name replaced by SKY_TEX.
        public static byte[] SkyMaterial(byte[] baseMaterial, string baseTexture)
        {
            var x = new UxBxml(baseMaterial);
            if (!UxBin.Same(x.ToBytes(), baseMaterial)) throw new UxException("base sky material does not round-trip through bxml");
            int n = 0; foreach (string s in x.strings) if (s == baseTexture) n++;
            if (n != 1) throw new UxException("base sky material names " + baseTexture + " " + n + " times (want 1)");
            x.ReplaceStrings(new Dictionary<string, string> { { baseTexture, SKY_TEX } });
            return x.ToBytes();
        }

        // ============================================================================================ water cube
        /// water_cube(lv, base cube): the Untamed specular cube as PC A16B16G16R16F at the base cube's size and mip count, scaled by the
        /// Sutherlin calibration (lum of the base cube's mean / lum of Sutherlin's) -> (bytes, record).
        public static (byte[] data, JObj record) WaterCube(Env env, UxDiscLevel disc, Env calEnv, UxDiscLevel calDisc, byte[] baseCube, CancellationToken cancel = default)
        {
            var ents = UxTextures.PcEntries(baseCube, out var t0);
            var (nm, size, _, fmt) = t0.recs[0];
            if (t0.kind != 2 || !UxTex.Fmt(fmt, UxTex.PC_A16B16G16R16F)) throw new UxException("base cube is not an A16B16G16R16F cube");
            var faceMeans = new List<double[]>();
            foreach (var e in ents)
            {
                if (e.m != 0) continue;
                int np = e.raw.Length / 8; var s = new double[3];
                for (int i = 0; i < np; i++) for (int k = 0; k < 3; k++) s[k] += (double)UxNp.HalfToFloat(UxBin.U16LE(e.raw, 8 * i + 2 * k));
                faceMeans.Add(new[] { s[0] / np, s[1] / np, s[2] / np });
            }
            var bmean = new double[3];
            foreach (var fm in faceMeans) for (int k = 0; k < 3; k++) bmean[k] += fm[k];
            for (int k = 0; k < 3; k++) bmean[k] /= faceMeans.Count;
            var cal = CubeFaces(new UxTexture(calDisc.ReadExtract(calEnv.specular, "texture", cancel)), out int cn);
            var cm = new double[3]; long cnt = 0;
            for (int f = 0; f < 6; f++) for (int i = 0; i < cn * cn; i++) { for (int k = 0; k < 3; k++) cm[k] += cal[f][3 * i + k]; cnt++; }
            for (int k = 0; k < 3; k++) cm[k] /= cnt;
            double scale = Lum(bmean) / Lum(cm);
            var F = CubeFaces(new UxTexture(disc.ReadExtract(env.specular, "texture", cancel)), out int n);
            var recs = new List<(int, int, int, byte[])> { (nm, size, size, UxTex.PC_A16B16G16R16F) };
            var table = new List<(int, int)>(); var payload = new List<byte[]>();
            for (int f = 0; f < 6; f++)
            {
                var img = new double[n * n * 3];
                for (int i = 0; i < img.Length; i++) img[i] = F[f][i] * scale;
                int cur = n;
                if (n != size) { img = BoxReduce(img, n, size); cur = size; }
                for (int m = 0; m < nm; m++)
                {
                    int w = Math.Max(1, size >> m);
                    if (m > 0 && cur >= 2 * w) { img = BoxReduce(img, cur, w); cur = w; }
                    var d = new byte[cur * cur * 8];
                    for (int i = 0; i < cur * cur; i++)
                    {
                        for (int k = 0; k < 3; k++) UxBin.PutU16(d, 8 * i + 2 * k, UxNp.DoubleToHalf(img[3 * i + k]));
                        UxBin.PutU16(d, 8 * i + 6, UxNp.DoubleToHalf(1.0));
                    }
                    table.Add((d.Length, UxTex.PcPitch(UxTex.PC_A16B16G16R16F, w))); payload.Add(d);
                }
            }
            byte[] b = UxTex.BuildPc(recs, table, payload, 2, 0);
            var rec = new JObj().Set("source", env.specular).Set("scale", UxNp.PyRound(scale, 4)).Set("size", (long)size).Set("mips", (long)nm).Set("calibration", CAL_LEVEL);
            return (b, rec);
        }
        /// img.reshape(w, s, w, s, 3).mean((1, 3)): the s x s blocks, added in memory order (row a, then column b), divided by s * s.
        static double[] BoxReduce(double[] img, int n, int w)
        {
            int s = n / w; var o = new double[w * w * 3];
            for (int i = 0; i < w; i++)
                for (int j = 0; j < w; j++)
                    for (int k = 0; k < 3; k++)
                    {
                        double acc = 0; bool first = true;
                        for (int a = 0; a < s; a++)
                            for (int b = 0; b < s; b++)
                            {
                                double v = img[3 * ((i * s + a) * n + j * s + b) + k];
                                if (first) { acc = v; first = false; } else acc += v;
                            }
                        o[3 * (i * w + j) + k] = acc / (s * s);
                    }
            return o;
        }

        // ============================================================================================ the builder part
        /// Builder.level_env's result: the record (info['level_env']), the extra assets (UXS_SkyMap, UXS_Sky, UXS_LightSLM), the water cube.
        public sealed class LevelEnvResult
        {
            public JObj record; public UxAssetMap assets = new UxAssetMap(); public byte[] waterCube; public JObj waterCubeRecord;
            public Rig rig; public SkyResult sky; public byte[] slm;
        }

        /// level_env (--level-env untamed [+ --level-env-hdr]): edits the base Base sub-scene's AmbientDirectionalLight, SkyRSData and
        /// HDRSettings in place. baseEntities: the template Base entities; TA: the base package; hdrScene: the --level-env-hdr level's scene
        /// (null = template).
        public static LevelEnvResult LevelEnv(UxDiscLevel disc, JObj levelJson, IEnumerable<UxElem> baseEntities, UxTemplateAssets TA, string option, string hdr,
            byte[] hdrScene, UxPaths paths, Action<string> log, CancellationToken cancel = default)
        {
            paths = paths ?? new UxPaths();
            var lv = disc.lv;
            var adl = new List<UxElem>(); var sky = new List<UxElem>(); var hdrE = new List<UxElem>();
            foreach (var e in baseEntities)
            {
                string t = UxCommon.RsdataType(e);
                if (t == "AmbientDirectionalLightRSData") adl.Add(e); else if (t == "SkyRSData") sky.Add(e); else if (t == "HDRSettingsRSData") hdrE.Add(e);
            }
            if (adl.Count != 1 || sky.Count != 1 || hdrE.Count != 1)
                throw new UxException("--level-env untamed: base has " + adl.Count + " light / " + sky.Count + " sky / " + hdrE.Count + " HDR entities (want 1 each)");
            var res = new LevelEnvResult();
            var rec = new JObj().Set("option", option).Set("hdr", hdr);
            var env = UntamedEnv(disc, levelJson);
            var calRow = UxCommon.Level(CAL_LEVEL);
            var calDisc = lv.disc == CAL_LEVEL ? disc : OpenCalibration(disc, calRow, cancel);
            var calEnv = CalibrationEnv(calDisc, cancel);
            // sky: the base dome keeps its model; its material is the base one with the Untamed panorama
            var SP = UxEntities.PropsOf(sky[0]);
            var mats = (List<object>)UxEntities.GetValue(SP["MaterialList"]);
            string dome = (string)((JObj)UxEntities.GetValue(SP["SurfaceAsset"])).Get("asset");
            if (mats.Count != 1) throw new UxException("--level-env untamed: base sky has " + mats.Count + " materials");
            string baseMat = (string)((JObj)mats[0]).Get("asset");
            var mta = TA.Clash(baseMat, "material"); var sta = TA.Clash(dome, "surface");
            var (err, nvd) = CheckDome(TA.Logical(sta));
            if (err > 0.01) throw new UxException("--level-env untamed: base dome " + dome + " is not the lat-long layout (uv error " + err.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) + ")");
            byte[] mb = TA.Logical(mta);
            var (btex, _) = UxStock.MatInfo(mb);
            if (btex.Count != 1) throw new UxException("--level-env untamed: base sky material has " + btex.Count + " textures");
            var skyFile = disc.ExtractAsset(env.skyTexture, "texture");
            string texFile = paths.Extract(lv, skyFile.file.Replace('\\', '/'));
            var sr = SkyImage(disc, env, UxPcScene.GetMatrix(sky[0]), texFile, 0, cancel);
            res.sky = sr;
            byte[] ttex = UxBase.TexBc(new UxImage(sr.rgb, sr.h, sr.w, 3), false);
            byte[] tmat = SkyMaterial(mb, btex[0]);
            res.assets.Set(SKY_TEX, "texture", ttex, texFile, "ux_skyenv.sky_image (" + env.skyTexture + " on " + dome + ")");
            res.assets.Set(SKY_MAT, "material", tmat, baseMat, "base sky material, texture " + btex[0] + " -> " + SKY_TEX);
            UxEntities.SetValue(SP["MaterialList"], new List<object> { new JObj().Set("asset", SKY_MAT).Set("type", "material") });
            var srec = sr.record;
            srec.Set("dome", dome).Set("dome_uv_error", UxNp.PyRound(err, 5)).Set("dome_vertices", nvd).Set("base_material", baseMat).Set("base_texture", btex[0])
                .Set("md5", new JObj().Set("texture", UxBin.Md5(ttex)).Set("material", UxBin.Md5(tmat)));
            rec.Set("sky", srec);
            cancel.ThrowIfCancellationRequested();
            // light
            var P = UxEntities.PropsOf(adl[0]);
            var bl = MakeBaseLight(P);
            bool balance = UxCommon.IsFrWorld(lv);
            var r = MakeRig(env, disc, calEnv, calDisc, bl, cancel, balance);
            JObj frBal = null;
            if (balance && FR_LIGHT_BALANCE.TryGetValue(lv.disc ?? "", out var fb))
            {   // a free ride world calibrated on its Untamed screenshots (FR_LIGHT_BALANCE): the sun scaled, the fills / bounce tinted
                r.sunColor = Scale(r.sunColor, fb.sun);
                for (int k = 0; k < 4; k++) for (int q = 0; q < 3; q++) r.fills[k][q] *= fb.fill[q];
                for (int q = 0; q < 3; q++) r.bounce[q] *= fb.fill[q];
                frBal = new JObj().Set("sun", fb.sun).Set("fill", new List<object> { fb.fill[0], fb.fill[1], fb.fill[2] }).Set("rule", fb.why);
            }
            res.rig = r;
            var before = new JObj();
            foreach (string k in P.names) if (k != "Id" && k != "Name") before.Set(k, UxEntities.GetValue(P[k]));
            var oldM = Nums(before.Get("Matrix"));
            UxPcScene.SetMatrix(adl[0], AdlMatrix(oldM, r.sun));
            var cprops = new List<(string, string)> { ("SunLightColor", "SunLightColorIntensity") }; cprops.AddRange(FILL_PROPS); cprops.Add(("BounceLightColor", "BounceLightColorIntensity"));
            var cvals = new List<double[]> { r.sunColor }; cvals.AddRange(r.fills); cvals.Add(r.bounce);
            for (int i = 0; i < cprops.Count; i++)
            {
                var (col, k) = ColourProps(cvals[i]);
                UxEntities.SetValue(P[cprops[i].Item1], col); UxEntities.SetValue(P[cprops[i].Item2], k);
            }
            byte[] slmImg = SlmImage(r.sun, r.fills, r.offset);
            byte[] slm = UxBase.TexBc(new UxImage(slmImg, SLM_SIZE, SLM_SIZE, 4), true);
            res.slm = slmImg;
            res.assets.Set(SLM_TEX, "texture", slm, env.diffuse, "ux_skyenv.slm_image (rig from " + env.diffuse + ")");
            UxEntities.SetValue(P["AutoSphericalLightMap"], 1L);
            UxEntities.SetValue(P["UsesOldLighting"], 0L);
            UxEntities.SetValue(P["SphericalLightMap"], SLM_TEX);
            List<object> Rnd(double[] v) { var l = new List<object>(); foreach (double x in v) l.Add(UxNp.PyRound(x, 4)); return l; }
            var fillsRec = new List<object>(); foreach (var f in r.fills) fillsRec.Add(Rnd(f));
            var beforeNoM = new JObj(); foreach (var kv in before.items) if (kv.Key != "Matrix") beforeNoM.Set(kv.Key, kv.Value);
            rec.Set("light", new JObj().Set("source", env.IblRecord()).Set("sun_untamed", Rnd(r.sunUntamed)).Set("elevation_untamed", UxNp.PyRound(r.elevationUntamed, 2))
                .Set("sun", Rnd(r.sun)).Set("sun_color", Rnd(r.sunColor)).Set("fills", fillsRec).Set("bounce", Rnd(r.bounce)).Set("offset", r.offset)
                .Set("gains", new JObj().Set("sun", UxNp.PyRound(r.kSun, 5)).Set("fill", UxNp.PyRound(r.kFill, 5)).Set("bounce", UxNp.PyRound(r.kBounce, 5)).Set("level", balance ? "none (free ride: Untamed's own balance)" : CAL_LEVEL).Set("exposure", UxNp.PyRound(r.exposure, 5)))
                .Set("fit_rmse", UxNp.PyRound(r.fitRmse, 4)).Set("peak_dot_sun", UxNp.PyRound(r.peakDotSun, 4)).Set("slm", SLM_TEX).Set("slm_md5", UxBin.Md5(slm))
                .Set("before", beforeNoM).Set("matrix_before", before.Get("Matrix")));
            if (frBal != null) ((JObj)rec.Get("light")).Set("fr_balance", frBal);
            // HDR
            if (hdr != "template")
            {
                if (hdrScene == null) throw new UxException("--level-env-hdr " + hdr + ": no scene");
                var src = new List<UxElem>();
                foreach (var s in UxPcScene.Load(hdrScene)) foreach (var e in s.Entities()) if (UxPcScene.Ns(e) == "HDRSettingsRSData") src.Add(e);
                if (src.Count != 1) throw new UxException("--level-env-hdr " + hdr + ": " + src.Count + " HDRSettingsRSData");
                var SPh = UxEntities.PropsOf(src[0]); var HP = UxEntities.PropsOf(hdrE[0]);
                var hrec = new JObj();
                foreach (string k in HDR_PROPS)
                {
                    hrec.Set(k, new List<object> { UxEntities.GetValue(HP[k]), UxEntities.GetValue(SPh[k]) });
                    UxEntities.SetValue(HP[k], UxEntities.GetValue(SPh[k]));
                }
                rec.Set("hdr_values", hrec);
            }
            if (balance)
            {   // a free ride world keeps Untamed's fixed exposure: Untamed has no eye adaptation (no HDRSettings entity in any world), so its
                // bright desert (Del Sol) stays bright and its night (Crawley Creek) dark. The base's adaptation (NAT_Bedford: Key 0.11, adapted
                // luminance clamped to 0.3 .. 1.0, exposure 2 Key / adapted = 0.22 .. 0.73) pulled every world towards one grey: Del Sol's sand
                // at 0.22. Min = Max Camera Adaptation = 2 Key gives exposure 1 in both post chains (2026-12-01).
                var HP = UxEntities.PropsOf(hdrE[0]);
                double key = UxJson.Num(UxEntities.GetValue(HP["Key Value"]));
                var frec = new JObj().Set("key", UxNp.PyRound(key, 5))
                    .Set("adaptation_before", new List<object> { UxEntities.GetValue(HP["Min Camera Adaptation"]), UxEntities.GetValue(HP["Max Camera Adaptation"]) });
                UxEntities.SetValue(HP["Min Camera Adaptation"], 2.0 * key);
                UxEntities.SetValue(HP["Max Camera Adaptation"], 2.0 * key);
                frec.Set("adaptation", 2.0 * key).Set("exposure", 1.0).Set("rule", "free ride: Untamed's fixed exposure (no eye adaptation)");
                rec.Set("hdr_fixed", frec);
            }
            // water reflection source (UxBuildTrack.WaterReflection takes it when the build makes a UXW_ copy)
            string cube = (string)((JObj)UxEntities.GetValue(P["_ReflectionMap"])).Get("asset");
            var cta = TA.Clash(cube, "texture");
            if (cta != null)
            {
                cancel.ThrowIfCancellationRequested();
                var (wb, wrec) = WaterCube(env, disc, calEnv, calDisc, TA.Logical(cta), cancel);
                res.waterCube = wb; res.waterCubeRecord = wrec;
                rec.Set("water_cube", wrec);
            }
            res.record = rec;
            log?.Invoke("level env " + option + ": sky " + env.skyTexture + " -> " + SKY_TEX + " (" + sr.w + "x" + sr.h + "), sun el " + F1(Math.Asin(r.sun[1]) * DEG) +
                " (Untamed " + F1(r.elevationUntamed) + ") colour " + UxRaceNum.PyRepr(Rnd(r.sunColor)) + ", fills lum " + F2(SumLums(r.fills)) + ", exposure x" + F2(r.exposure) + ", HDR " + hdr);
            return res;
        }
        /// The calibration level (CAL_LEVEL) next to the level on the same disc (UxTrackOptions.RequiredDiscLevels names it for the importer's
        /// check). Each of its assets is read once, so it keeps no decoded cache.
        static UxDiscLevel OpenCalibration(UxDiscLevel disc, UxLevelRow calRow, CancellationToken cancel)
        {
            UxDiscLevel cal;
            try { cal = new UxDiscLevel(disc.volume, disc.directory, disc.root, calRow, cancel); }
            catch (UxException ex)
            {
                throw new UxException("--level-env untamed: " + disc.lv.disc + " needs " + CAL_LEVEL + " of the same disc (its light and water cube are " +
                    "calibrated on it), which could not be read (" + ex.Message + "); choose the whole disc");
            }
            cal.CacheBytes = 0;
            return cal;
        }
        static string F1(double v) => UxRaceNum.PyFixed(v, 1);
        static string F2(double v) => UxRaceNum.PyFixed(v, 2);
    }

    /// scipy.optimize.nnls (scipy 1.18.1: src/nnls.c, Lawson-Hanson) with the OpenBLAS (SkylakeX kernels) and netlib LAPACK routines it calls.
    public static class UxNnls
    {
        // ------------------------------------------------------------------------------------ OpenBLAS kernels (x86_64, SkylakeX build)
        static double Fma(double a, double b, double c) => UxNp.Fma(a, b, c);

        /// ddot (kernel/x86_64/ddot.c + ddot_microk_skylakex-2.c), unit strides: n & -16 elements through four AVX-512 accumulators (blocks of
        /// 32, fused multiply-add), folded to four AVX2 accumulators (blocks of 16), summed ((a0 + a1) + a2) + a3, lanes (0 + 2) + (1 + 3); the
        /// tail dot = fma(y, x, dot).
        public static double Ddot(int n, double[] x, int xo, double[] y, int yo)
        {
            if (n <= 0) return 0.0;
            int n1 = n & -16;
            double dot = 0.0;
            if (n1 > 0)
            {
                var a5 = new double[32]; int i = 0;
                int n32 = n1 & ~31;
                for (; i < n32; i += 32) for (int l = 0; l < 32; l++) a5[l] = Fma(x[xo + i + l], y[yo + i + l], a5[l]);
                var a4 = new double[16];
                for (int k = 0; k < 4; k++) for (int l = 0; l < 4; l++) a4[4 * k + l] = a5[8 * k + l] + a5[8 * k + 4 + l];
                for (; i < n1; i += 16) for (int l = 0; l < 16; l++) a4[l] = Fma(x[xo + i + l], y[yo + i + l], a4[l]);
                var s = new double[4];
                for (int l = 0; l < 4; l++) s[l] = ((a4[l] + a4[4 + l]) + a4[8 + l]) + a4[12 + l];
                dot = (s[0] + s[2]) + (s[1] + s[3]);
            }
            for (int i = n1; i < n; i++) dot = Fma(y[yo + i], x[xo + i], dot);
            return dot;
        }

        /// dnrm2 (kernel/x86_64/nrm2.S): x87 squares into four accumulators A..D (elements 8k + 0, 4 / 1, 5 / 2, 6 / 3, 7; the tail to A),
        /// D + ((C + A) + B), fsqrt; the x87 precision control at double (the Windows x64 default), so each step rounds to double.
        public static double Dnrm2(int n, double[] x, int xo)
        {
            if (n <= 0) return 0.0;
            double A = 0, B = 0, C = 0, D = 0;
            int i = 0, blocks = n >> 3;
            for (int b = 0; b < blocks; b++, i += 8)
            {
                double s0 = x[xo + i] * x[xo + i], s1 = x[xo + i + 1] * x[xo + i + 1], s2 = x[xo + i + 2] * x[xo + i + 2], s3 = x[xo + i + 3] * x[xo + i + 3];
                D += s3; C += s2; B += s1; A += s0;
                s0 = x[xo + i + 4] * x[xo + i + 4]; s1 = x[xo + i + 5] * x[xo + i + 5]; s2 = x[xo + i + 6] * x[xo + i + 6]; s3 = x[xo + i + 7] * x[xo + i + 7];
                D += s3; C += s2; B += s1; A += s0;
            }
            for (; i < n; i++) A += x[xo + i] * x[xo + i];
            return Math.Sqrt(D + ((C + A) + B));
        }

        /// dgemv('T', m, 1, 1.0, a, lda, x, 1, 0.0, y, 1) (interface/gemv.c + kernel/x86_64/dgemv_t_4.c): y = 0; rows in blocks of NBMAX
        /// (2048) / the multiple of 4 below m, each through dgemv_kernel_4x1 (two SSE2 accumulators: elements 4k, 4k + 1 and 4k + 2, 4k + 3,
        /// mulpd / addpd, then (acc0 + acc1) lane sums + hadd), y += r * alpha; the last m & 3 rows by the scalar tail.
        public static double DgemvT1(int m, double[] a, int ao, double[] x, int xo)
        {
            const int NBMAX = 2048;
            double y = 0.0;
            if (m < 1) return y;
            int m3 = m & 3, m1 = m & -4, m2 = (m & (NBMAX - 1)) - m3;
            int NB = NBMAX, off = 0;
            while (NB == NBMAX)
            {
                m1 -= NB;
                if (m1 < 0) { if (m2 == 0) break; NB = m2; }
                double l0 = 0, l1 = 0, h0 = 0, h1 = 0; int i = 0, n = NB;
                if ((n & 2) != 0) { l0 += a[ao + off] * x[xo + off]; l1 += a[ao + off + 1] * x[xo + off + 1]; i = 2; n -= 2; }
                for (; n > 0; i += 4, n -= 4)
                {
                    l0 += a[ao + off + i] * x[xo + off + i]; l1 += a[ao + off + i + 1] * x[xo + off + i + 1];
                    h0 += a[ao + off + i + 2] * x[xo + off + i + 2]; h1 += a[ao + off + i + 3] * x[xo + off + i + 3];
                }
                double r = (l0 + h0) + (l1 + h1);
                y = Fma(r, 1.0, y);
                off += NB;
            }
            if (m3 == 0) return y;
            // the scalar tail (C, fused by the compiler): a0 x0 + a1 x1 [+ a2 x2] as fma(a2, x2, fma(a0, x0, a1 x1)), then y + it (one row: fma)
            if (m3 == 3) return y + Fma(a[ao + off + 2], x[xo + off + 2], Fma(a[ao + off], x[xo + off], a[ao + off + 1] * x[xo + off + 1]));
            if (m3 == 2) return y + Fma(a[ao + off], x[xo + off], a[ao + off + 1] * x[xo + off + 1]);
            return Fma(a[ao + off], x[xo + off], y);
        }

        /// dger(m, 1, alpha, x, 1, [w], 1, a, lda) (interface/ger.c -> generic ger kernel -> daxpy): a_i = fma(alpha * w, x_i, a_i).
        public static void Dger1(int m, double alpha, double[] x, int xo, double w, double[] a, int ao)
        {
            double da = alpha * w;
            for (int i = 0; i < m; i++) a[ao + i] = Fma(da, x[xo + i], a[ao + i]);
        }

        // ------------------------------------------------------------------------------------ netlib LAPACK (3.12)
        const double SAFMIN = 2.2250738585072014e-308, EPS_E = 1.1102230246251565e-16, EPS_P = 2.220446049250313e-16;
        internal static double Dlapy2(double x, double y)
        {
            bool xn = double.IsNaN(x), yn = double.IsNaN(y);
            double r = 0;
            if (xn) r = x;
            if (yn) r = y;
            if (!(xn || yn))
            {
                double xa = Math.Abs(x), ya = Math.Abs(y), w = Math.Max(xa, ya), z = Math.Min(xa, ya);
                if (z == 0.0 || w > double.MaxValue) r = w;
                else { double q = z / w; r = w * Math.Sqrt(1.0 + q * q); }
            }
            return r;
        }
        internal static double Sign(double a, double b) => b >= 0 || (b == 0 && !double.IsNegative(b)) ? Math.Abs(a) : -Math.Abs(a);

        /// dlarfgp(n, alpha, x(1:n-1), tau): beta >= 0.
        static void Dlarfgp(int n, ref double alpha, double[] x, int xo, out double tau)
        {
            if (n <= 0) { tau = 0; return; }
            double xnorm = Dnrm2(n - 1, x, xo);
            if (xnorm <= EPS_P * Math.Abs(alpha))
            {
                if (alpha >= 0) tau = 0;
                else { tau = 2; for (int j = 0; j < n - 1; j++) x[xo + j] = 0; alpha = -alpha; }
                return;
            }
            double beta = Sign(Dlapy2(alpha, xnorm), alpha);
            double smlnum = SAFMIN / EPS_E;
            int knt = 0;
            if (Math.Abs(beta) < smlnum)
            {
                double bignum = 1.0 / smlnum;
                do { knt++; for (int j = 0; j < n - 1; j++) x[xo + j] *= bignum; beta *= bignum; alpha *= bignum; } while (Math.Abs(beta) < smlnum && knt < 20);
                xnorm = Dnrm2(n - 1, x, xo);
                beta = Sign(Dlapy2(alpha, xnorm), alpha);
            }
            double savealpha = alpha;
            alpha = alpha + beta;
            if (beta < 0) { beta = -beta; tau = -alpha / beta; }
            else { alpha = xnorm * (xnorm / alpha); tau = alpha / beta; alpha = -alpha; }
            if (Math.Abs(tau) <= smlnum)
            {
                if (savealpha >= 0) tau = 0;
                else { tau = 2; for (int j = 0; j < n - 1; j++) x[xo + j] = 0; beta = -savealpha; }
            }
            else { double s = 1.0 / alpha; for (int j = 0; j < n - 1; j++) x[xo + j] = s * x[xo + j]; }
            for (int j = 0; j < knt; j++) beta *= smlnum;
            alpha = beta;
        }

        /// dlarf('L', m, 1, v, 1, tau, c, ldc, work): c -= tau v (v^T c) for one column.
        static void Dlarf1(int m, double[] v, int vo, double tau, double[] c, int co)
        {
            if (tau == 0.0) return;
            int lastv = m;
            while (lastv > 0 && v[vo + lastv - 1] == 0.0) lastv--;
            if (lastv <= 0) return;
            // iladlc(lastv, 1, c): 1 unless the column is zero in rows 1..lastv
            bool nz = c[co] != 0.0 || c[co + lastv - 1] != 0.0;
            if (!nz) for (int i = 0; i < lastv; i++) if (c[co + i] != 0.0) { nz = true; break; }
            if (!nz) return;
            double w = DgemvT1(lastv, c, co, v, vo);
            Dger1(lastv, -tau, v, vo, w, c, co);
        }

        /// dlartgp(f, g, cs, sn, r).
        static void Dlartgp(double f, double g, out double cs, out double sn, out double r)
        {
            const double safmn2 = 1.9958403095347198e-146, safmx2 = 5.0104209225711285e+145;     // 2^-484, 2^484
            if (g == 0) { cs = Sign(1.0, f); sn = 0; r = Math.Abs(f); return; }
            if (f == 0) { cs = 0; sn = Sign(1.0, g); r = Math.Abs(g); return; }
            double f1 = f, g1 = g, scale = Math.Max(Math.Abs(f1), Math.Abs(g1));
            if (scale >= safmx2)
            {
                int count = 0;
                do { count++; f1 *= safmn2; g1 *= safmn2; scale = Math.Max(Math.Abs(f1), Math.Abs(g1)); } while (scale >= safmx2 && count < 20);
                r = Math.Sqrt(f1 * f1 + g1 * g1); cs = f1 / r; sn = g1 / r;
                for (int i = 0; i < count; i++) r *= safmx2;
            }
            else if (scale <= safmn2)
            {
                int count = 0;
                do { count++; f1 *= safmx2; g1 *= safmx2; scale = Math.Max(Math.Abs(f1), Math.Abs(g1)); } while (scale <= safmn2);
                r = Math.Sqrt(f1 * f1 + g1 * g1); cs = f1 / r; sn = g1 / r;
                for (int i = 0; i < count; i++) r *= safmn2;
            }
            else { r = Math.Sqrt(f1 * f1 + g1 * g1); cs = f1 / r; sn = g1 / r; }
            if (r < 0) { cs = -cs; sn = -sn; r = -r; }
        }

        // ------------------------------------------------------------------------------------ nnls
        /// nnls(A, b): A row-major (m x n), b (m) -> (x, rnorm). maxiter = 3 n; info 3 (the iteration limit) raises, as scipy does.
        public static (double[] x, double rnorm) Solve(double[] Arow, int m, int n, double[] bIn)
        {
            var a = new double[m * n];                 // column-major copy (the module's a[i + j*m])
            for (int c = 0; c < n; c++) for (int r = 0; r < m; r++) a[r + c * m] = Arow[r * n + c];
            var b = (double[])bIn.Clone();
            var x = new double[n]; var w = new double[n]; var zz = new double[m]; var indices = new int[n];
            long maxiter = 3 * n;
            int info = 1;
            int i_ = 0, ii, ip, indz = 0, iteration = 0, iz = 0, izmax = 0, j = 0, jj = 0, k;
            double tau = 0, unorm, ztest, alpha, cc, ss, wmax, T, tmp, pivot = 1.0, pivot2, spacing;
            double rnorm;
            for (int t = 0; t < n; t++) indices[t] = t;
            if (m <= 0 || n <= 0) throw new UxException("nnls: empty problem");
            while (indz < Math.Min(m, n))
            {
                for (i_ = indz; i_ < n; i_++) { j = indices[i_]; w[j] = Ddot(m - indz, a, indz + j * m, b, indz); }
                while (true)
                {
                    wmax = 0.0;
                    for (k = indz; k < n; k++) { j = indices[k]; if (w[j] > wmax) { wmax = w[j]; izmax = k; } }
                    if (wmax <= 0.0) goto END;
                    iz = izmax; j = indices[iz];
                    pivot = a[indz + j * m];
                    Dlarfgp(m - indz, ref pivot, a, indz + 1 + j * m, out tau);
                    unorm = indz > 0 ? Dnrm2(indz, a, j * m) : 0.0;
                    spacing = unorm > 0.0 ? BitIncrement(unorm) - unorm : 0.0;
                    if (Math.Abs(pivot) > 100.0 * spacing)
                    {
                        for (int t = 0; t < m; t++) zz[t] = b[t];
                        pivot2 = a[indz + j * m];
                        a[indz + j * m] = 1.0;
                        Dlarf1(m - indz, a, indz + j * m, tau, zz, indz);
                        ztest = zz[indz] / pivot;
                        if (ztest > 0.0) break;
                        a[indz + j * m] = pivot2;
                    }
                    w[j] = 0.0;
                }
                for (int t = 0; t < m; t++) b[t] = zz[t];
                indices[iz] = indices[indz]; indices[indz] = j; indz++;
                if (indz < n)
                    for (k = indz; k < n; k++) { jj = indices[k]; Dlarf1(m - indz + 1, a, indz - 1 + j * m, tau, a, indz - 1 + jj * m); }
                a[indz - 1 + j * m] = pivot;
                if (indz < m) for (int t = indz; t < m; t++) a[j * m + t] = 0.0;
                w[j] = 0.0;
                for (k = 0; k < indz; k++)
                {
                    ip = indz - 1 - k;
                    if (k != 0) for (int t = 0; t <= ip; t++) zz[t] = zz[t] - a[t + jj * m] * zz[ip + 1];
                    jj = indices[ip];
                    zz[ip] = zz[ip] / a[ip + jj * m];
                }
                while (true)
                {
                    iteration++;
                    if (iteration >= maxiter) { info = 3; goto END; }
                    alpha = 2.0;
                    for (ip = 0; ip < indz; ip++)
                    {
                        k = indices[ip];
                        if (zz[ip] <= 0.0) { T = -x[k] / (zz[ip] - x[k]); if (alpha > T) { alpha = T; jj = ip; } }
                    }
                    if (alpha == 2.0) break;
                    for (ip = 0; ip < indz; ip++) { k = indices[ip]; x[k] = x[k] + alpha * (zz[ip] - x[k]); }
                    i_ = indices[jj];
                    while (true)
                    {
                        x[i_] = 0.0;
                        if (jj != indz - 1)
                        {
                            jj++;
                            for (j = jj; j < indz; j++)
                            {
                                ii = indices[j];
                                indices[j - 1] = ii;
                                Dlartgp(a[j - 1 + ii * m], a[j + ii * m], out cc, out ss, out double rr);
                                a[j - 1 + ii * m] = rr;
                                a[j + ii * m] = 0.0;
                                for (k = 0; k < n; k++)
                                    if (k != ii)
                                    {
                                        tmp = a[j - 1 + k * m];
                                        a[j - 1 + k * m] = cc * tmp + ss * a[j + k * m];
                                        a[j + k * m] = -ss * tmp + cc * a[j + k * m];
                                    }
                                tmp = b[j - 1];
                                b[j - 1] = cc * tmp + ss * b[j];
                                b[j] = -ss * tmp + cc * b[j];
                            }
                        }
                        indz--;
                        indices[indz] = i_;
                        bool nobreak = false;
                        for (jj = 0; jj < indz; jj++)
                        {
                            i_ = indices[jj];
                            if (x[i_] <= 0.0) break;
                            if (jj == indz - 1) nobreak = true;
                        }
                        if (nobreak) break;
                    }
                    for (int t = 0; t < m; t++) zz[t] = b[t];
                    for (k = 0; k < indz; k++)
                    {
                        ip = indz - 1 - k;
                        if (k != 0) for (int t = 0; t <= ip; t++) zz[t] = zz[t] - a[t + jj * m] * zz[ip + 1];
                        jj = indices[ip];
                        zz[ip] = zz[ip] / a[ip + jj * m];
                    }
                }
                for (k = 0; k < indz; k++) { i_ = indices[k]; x[i_] = zz[k]; }
            }
        END:
            if (indz < m) rnorm = Dnrm2(m - indz, b, indz);
            else rnorm = 0.0;
            if (info == 3) throw new UxException("nnls: maximum number of iterations reached");
            return (x, rnorm);
        }
        /// nextafter(x, +inf) for a finite positive x.
        static double BitIncrement(double v) => BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(v) + 1);
    }

    /// np.linalg.lstsq(A, b, rcond=None)[0] (numpy 2.5.4: LAPACK dgelsd in numpy's own OpenBLAS 0.3.34, SkylakeX kernels, whose LAPACK is
    /// netlib 3.12.1: its Householder reflectors are applied by dlarf1f, v(1) = 1 implicit) for the small overdetermined problems the converter
    /// solves: ux_dirtlook.ground_colour (one unknown on Copper Valley, two on Del Sol) and ux_hfunder.bump_lift (the bump plane's affine uv,
    /// three unknowns). dgelsd's path 1a (m >= mnthr = int(1.6 n)):
    ///   dgeqr2 = dlarfg per column (xnorm = the x87 dnrm2, beta = -sign(dlapy2(alpha, xnorm), alpha), tau = (beta - alpha) / beta, x scaled by
    ///   dscal 1 / (alpha - beta)) with dlarf1f on the columns to its right; dorm2r = dlarf1f on b; dgebd2 on the n x n R (its left reflectors
    ///   are the identity there; the right ones, for n >= 3, go through dlarf1f 'Right'); dormbr Q; dlalsd's n <= smlsiz branch: the bidiagonal
    ///   scaled by its largest entry (dlanst 'M', dlascl), dlasdq = dbdsqr with VT (dlasv2 for a 2 x 2 block, otherwise the implicit QR sweeps:
    ///   dlartg, dlas2 shift, dlasr) and its descending sort, then dlasdq's ascending sort, each kept singular value's row of b scaled by dlascl
    ///   (d_i -> 1), dgemm('T', 'N') = VT^T b, unscaled by 1 / the bidiagonal's scale; dormbr P = dorml2 (reverse order).
    /// The OpenBLAS kernels as they run on the reference machine (gcc contracts a*b + c into an FMA): dlarf1f's dgemv 'T' = UxNnls.DgemvT1 for
    /// one column (dgemv_kernel_4x1) and, for two or three, dgemv_kernel_4x2 on a pair (one SSE2 accumulator per column: even rows lane 0, odd
    /// rows lane 1, lane 0 + lane 1) then 4x1 on the third, each with the scalar row tail of the last rows & 3 rows (fma(a2, x2, fma(a0, x0,
    /// a1 x1)), then + y; fewer than 4 rows only the tail), dgemv 'N' the
    /// row tail (temp = fma(a, x, temp) per column, y += temp), daxpy / dger fma(alpha, x, y), drot (strided) x' = fma(c, x, s y),
    /// y' = fma(c, y, -(s x)), dgemm's kernel an fma chain over k from the first product. The netlib Fortran itself has no contraction.
    /// Bit for bit with numpy on the local lstsqprobe's 2,000 problems (one, two and three unknowns with m up to 16: ground-colour solves, the
    /// bump plane's affine uv fits on 4 - 16 vertices, random) and on the converter's calls (UNTAMED_NATIONALS.md M11). Refused (not modelled):
    /// m < mnthr, n > smlsiz, dgelsd's / dlarfg's rescaling, dgemv 'T' over 4+ rows on 4+ columns (the AVX2 4 x 4 kernel: five or more
    /// unknowns), dgemv 'N' over 4+ rows.
    public static class UxLstsq
    {
        const double SAFMIN = 2.2250738585072014e-308, EPS = 1.1102230246251565e-16;     // dlamch 'S', 'E' (eps / 2: the rounding unit)
        const int SMLSIZ = 25;                                                          // ilaenv(9, 'DGELSD')
        /// Fortran SIGN(x, y) as Math.CopySign (|x| with y's sign bit), which .NET Standard 2.1 (Unity's API profile) does not have.
        static double CopySign(double x, double y) =>
            BitConverter.Int64BitsToDouble((BitConverter.DoubleToInt64Bits(x) & 0x7FFFFFFFFFFFFFFFL) | (BitConverter.DoubleToInt64Bits(y) & unchecked((long)0x8000000000000000UL)));
        static double Fma(double a, double b, double c) => UxNp.Fma(a, b, c);

        /// x for A (m x n, row-major) and b (m).
        public static double[] Solve(double[] Arow, int m, int n, double[] b)
        {
            UxBin.Require(Arow.Length == m * n && b.Length == m && m >= 1 && n >= 1, "lstsq: shapes");
            int mnthr = (int)((float)Math.Min(m, n) * 1.6f);                    // ilaenv(6, 'DGELSD'): INT(REAL(MIN(M, N)) * 1.6E0)
            if (m < mnthr || n > SMLSIZ)
                throw new UxException("np.linalg.lstsq " + m + " x " + n + " is not ported (dgelsd path 1a with n <= " + SMLSIZ + " only)");
            double smlnum = SAFMIN / (2 * EPS), bignum = 1.0 / smlnum;      // dgelsd: dlamch('S') / dlamch('P')
            double anrm = 0, bnrm = 0;                                     // dlange('M')
            for (int i = 0; i < m * n; i++) { double v = Math.Abs(Arow[i]); if (anrm < v || double.IsNaN(v)) anrm = v; }
            for (int i = 0; i < m; i++) { double v = Math.Abs(b[i]); if (bnrm < v || double.IsNaN(v)) bnrm = v; }
            if (double.IsNaN(anrm) || double.IsNaN(bnrm)) throw new UxException("lstsq: NaN input");
            if (anrm == 0) return new double[n];
            if (anrm < smlnum || anrm > bignum || (bnrm > 0 && bnrm < smlnum) || bnrm > bignum)
                throw new UxException("lstsq: values outside dgelsd's unscaled range (its rescaling is not modelled)");
            var a = new double[m * n];                                     // column-major, lda = m
            for (int r = 0; r < m; r++) for (int c = 0; c < n; c++) a[r + c * m] = Arow[r * n + c];
            var c_ = (double[])b.Clone();
            var tau = new double[n];
            // dgeqrf (dgeqr2) and dormqr (dorm2r, 'L', 'T')
            for (int i = 0; i < n; i++)
            {
                Dlarfg(m - i, ref a[i + i * m], a, Math.Min(i + 1, m - 1) + i * m, 1, out tau[i]);
                if (i < n - 1) Dlarf1fLeft(m - i, n - i - 1, a, i + i * m, 1, tau[i], a, i + (i + 1) * m, m);
            }
            for (int i = 0; i < n; i++) Dlarf1fLeft(m - i, 1, a, i + i * m, 1, tau[i], c_, i, m);
            for (int j = 0; j < n - 1; j++) for (int i = j + 1; i < n; i++) a[i + j * m] = 0.0;      // dlaset('L', n-1, n-1, 0, 0, A(2, 1))
            // dgebd2 (m >= n) on the n x n R
            var d = new double[n]; var e = new double[Math.Max(1, n - 1)]; var tauq = new double[n]; var taup = new double[n];
            for (int i = 0; i < n; i++)
            {
                Dlarfg(n - i, ref a[i + i * m], a, Math.Min(i + 1, n - 1) + i * m, 1, out tauq[i]);
                d[i] = a[i + i * m];
                if (i < n - 1)
                {
                    Dlarf1fLeft(n - i, n - i - 1, a, i + i * m, 1, tauq[i], a, i + (i + 1) * m, m);
                    Dlarfg(n - i - 1, ref a[i + (i + 1) * m], a, i + Math.Min(i + 2, n - 1) * m, m, out taup[i]);
                    e[i] = a[i + (i + 1) * m];
                    Dlarf1fRight(n - i - 1, n - i - 1, a, i + (i + 1) * m, m, taup[i], a, (i + 1) + (i + 1) * m, m);
                }
                else taup[i] = 0.0;
            }
            // dormbr('Q', 'L', 'T') = dorm2r with tauq
            for (int i = 0; i < n; i++) Dlarf1fLeft(n - i, 1, a, i + i * m, 1, tauq[i], c_, i, m);
            Dlalsd(n, d, e, c_, (2 * EPS) * Math.Max(m, n));                // numpy: rcond = finfo(float64).eps * max(m, n)
            // dormbr('P', 'L', 'N') = dormlq('L', 'T', n - 1, 1, n - 1, A(1, 2), taup, C(2, 1)) = dorml2, i = k .. 1
            for (int i = n - 2; i >= 0; i--) Dlarf1fLeft(n - 1 - i, 1, a, i + (i + 1) * m, m, taup[i], c_, i + 1, m);
            var x = new double[n]; Array.Copy(c_, x, n);
            return x;
        }

        // ------------------------------------------------------------------------------------------------ LAPACK (netlib 3.12.1)
        /// dlarfg(n, alpha, x(1:n-1) at xo by incx, tau).
        static void Dlarfg(int n, ref double alpha, double[] x, int xo, int incx, out double tau)
        {
            tau = 0.0;
            if (n <= 1) return;
            double xnorm = Nrm2(n - 1, x, xo, incx);
            if (xnorm == 0.0) return;
            double beta = -CopySign(UxNnls.Dlapy2(alpha, xnorm), alpha);
            UxBin.Require(Math.Abs(beta) >= SAFMIN / EPS, "lstsq: dlarfg rescaling is not modelled");
            tau = (beta - alpha) / beta;
            double s = 1.0 / (alpha - beta);
            for (int j = 0; j < n - 1; j++) x[xo + j * incx] = s * x[xo + j * incx];
            alpha = beta;
        }
        static double Nrm2(int n, double[] x, int xo, int incx)
        {
            if (incx == 1) return UxNnls.Dnrm2(n, x, xo);
            UxBin.Require(n <= 1, "lstsq: a strided dnrm2 over more than one value is not modelled");
            return n == 1 ? UxNnls.Dnrm2(1, new[] { x[xo] }, 0) : 0.0;
        }

        /// dlarf1f('Left', m, n, v (v(1) = 1 implicit) at vo by incv, tau, C at co, ldc): C -= tau v (v^T C).
        static void Dlarf1fLeft(int m, int n, double[] v, int vo, int incv, double tau, double[] C, int co, int ldc)
        {
            if (tau == 0.0) return;
            int lastv = m, iv = vo + (lastv - 1) * incv;
            while (lastv > 1 && v[iv] == 0.0) { lastv--; iv -= incv; }
            int lastc = Iladlc(lastv, n, C, co, ldc);
            if (lastc == 0) return;
            if (lastv == 1) { double s = 1.0 - tau; for (int j = 0; j < lastc; j++) C[co + j * ldc] = s * C[co + j * ldc]; return; }
            var w = new double[lastc];
            int rows = lastv - 1;
            var xv = new double[rows]; for (int i = 0; i < rows; i++) xv[i] = v[vo + (i + 1) * incv];     // dgemv's x (copy_x when strided)
            for (int j = 0; j < lastc; j++) w[j] = GemvTColumn(rows, C, co + 1 + j * ldc, xv, j, lastc);
            for (int j = 0; j < lastc; j++) w[j] = Fma(1.0, C[co + j * ldc], w[j]);                   // daxpy(lastc, 1, C(1, :), w)
            for (int j = 0; j < lastc; j++) C[co + j * ldc] = Fma(-tau, w[j], C[co + j * ldc]);      // daxpy(lastc, -tau, w, C(1, :))
            for (int j = 0; j < lastc; j++)                                                         // dger(rows, lastc, -tau, v(2:), w, C(2:, :))
            {
                double y0 = -tau * w[j];
                for (int i = 0; i < rows; i++) C[co + 1 + i + j * ldc] = Fma(y0, xv[i], C[co + 1 + i + j * ldc]);
            }
        }
        /// Column j of dgemv('T', rows, cols, 1.0, a, lda, x, 1, 0.0, y, 1) (kernel/x86_64/dgemv_t_4.c): below 4 rows only the scalar row
        /// tail runs (the same for every column: UxNnls.DgemvT1); from 4 rows the columns go in groups of four through dgemv_kernel_4x4 (the
        /// AVX2 microkernel: not modelled, refused), then a pair through dgemv_kernel_4x2 (DgemvT4x2), then a last single one through
        /// dgemv_kernel_4x1 (UxNnls.DgemvT1). Up to three columns are what three unknowns reach.
        static double GemvTColumn(int rows, double[] a, int ao, double[] x, int j, int cols)
        {
            if (cols == 1 || rows < 4) return UxNnls.DgemvT1(rows, a, ao, x, 0);
            if (cols >= 4) throw new UxException("lstsq: dgemv 'T' over " + rows + " rows on " + cols + " columns is not modelled");
            return (cols & 2) != 0 && j < 2 ? DgemvT4x2(rows, a, ao, x) : UxNnls.DgemvT1(rows, a, ao, x, 0);
        }
        /// One column of a pair through dgemv_t_4.c's dgemv_kernel_4x2 (SSE2): per block of NB rows (NBMAX 2048 / the multiple of 4 below rows)
        /// one accumulator per column, rows taken two at a time (movups, mulpd, addpd: lane 0 the even rows, lane 1 the odd ones, in order),
        /// haddpd = lane 0 + lane 1, y = fma(r, alpha, y) (alpha 1); the last rows & 3 rows by the scalar tail (as UxNnls.DgemvT1's).
        static double DgemvT4x2(int m, double[] a, int ao, double[] x)
        {
            const int NBMAX = 2048;
            double y = 0.0;
            int m3 = m & 3, m1 = m & -4, m2 = (m & (NBMAX - 1)) - m3;
            int NB = NBMAX, off = 0;
            while (NB == NBMAX)
            {
                m1 -= NB;
                if (m1 < 0) { if (m2 == 0) break; NB = m2; }
                double l0 = 0, l1 = 0;
                for (int i = 0; i < NB; i += 2) { l0 += a[ao + off + i] * x[off + i]; l1 += a[ao + off + i + 1] * x[off + i + 1]; }
                y = Fma(l0 + l1, 1.0, y);
                off += NB;
            }
            if (m3 == 0) return y;
            if (m3 == 3) return y + Fma(a[ao + off + 2], x[off + 2], Fma(a[ao + off], x[off], a[ao + off + 1] * x[off + 1]));
            if (m3 == 2) return y + Fma(a[ao + off], x[off], a[ao + off + 1] * x[off + 1]);
            return Fma(a[ao + off], x[off], y);
        }

        /// dlarf1f('Right', m, n, v (v(1) = 1 implicit) at vo by incv, tau, C at co, ldc): C -= tau (C v) v^T.
        static void Dlarf1fRight(int m, int n, double[] v, int vo, int incv, double tau, double[] C, int co, int ldc)
        {
            if (tau == 0.0) return;
            int lastv = n, iv = vo + (lastv - 1) * incv;
            while (lastv > 1 && v[iv] == 0.0) { lastv--; iv -= incv; }
            int lastc = Iladlr(m, lastv, C, co, ldc);
            if (lastc == 0) return;
            if (lastv == 1) { double s = 1.0 - tau; for (int r = 0; r < lastc; r++) C[co + r] = s * C[co + r]; return; }
            UxBin.Require(lastc < 4, "lstsq: dgemv 'N' over 4 or more rows is not modelled");
            var w = new double[lastc];
            for (int r = 0; r < lastc; r++)                                                         // dgemv('N') row tail: temp = fma(a, x, temp)
            {
                double t = 0.0;
                for (int j = 1; j < lastv; j++) t = j == 1 ? C[co + r + j * ldc] * v[vo + j * incv] : Fma(C[co + r + j * ldc], v[vo + j * incv], t);
                w[r] = t;                                                                           // y (0) += alpha (1) * temp
            }
            for (int r = 0; r < lastc; r++) w[r] = Fma(1.0, C[co + r], w[r]);
            for (int r = 0; r < lastc; r++) C[co + r] = Fma(-tau, w[r], C[co + r]);
            for (int j = 1; j < lastv; j++)
            {
                double y0 = -tau * v[vo + j * incv];
                for (int r = 0; r < lastc; r++) C[co + r + j * ldc] = Fma(y0, w[r], C[co + r + j * ldc]);
            }
        }
        /// iladlc(m, n, A): the last non-zero column (0: none).
        static int Iladlc(int m, int n, double[] A, int ao, int lda)
        {
            if (n == 0) return 0;
            if (A[ao + (n - 1) * lda] != 0.0 || A[ao + m - 1 + (n - 1) * lda] != 0.0) return n;
            for (int j = n; j >= 1; j--) for (int i = 0; i < m; i++) if (A[ao + i + (j - 1) * lda] != 0.0) return j;
            return 0;
        }
        /// iladlr(m, n, A): the last non-zero row (0: none).
        static int Iladlr(int m, int n, double[] A, int ao, int lda)
        {
            if (m == 0) return 0;
            if (A[ao + m - 1] != 0.0 || A[ao + m - 1 + (n - 1) * lda] != 0.0) return m;
            int last = 0;
            for (int j = 0; j < n; j++)
            {
                int i = m;
                while (i >= 1 && A[ao + Math.Max(i, 1) - 1 + j * lda] == 0.0) i--;
                last = Math.Max(last, i);
            }
            return last;
        }

        /// dlalsd('U', smlsiz, n, 1, d, e, b, ldb, rcond) for n <= smlsiz: b(1:n) becomes the solution of the bidiagonal problem.
        static void Dlalsd(int n, double[] d, double[] e, double[] b, double rcond)
        {
            double rcnd = rcond <= 0 || rcond >= 1 ? EPS : rcond;
            if (n == 1)
            {
                if (d[0] == 0.0) b[0] = 0.0;
                else { b[0] = Dlascl(d[0], 1.0, b[0]); d[0] = Math.Abs(d[0]); }
                return;
            }
            double orgnrm = Math.Abs(d[n - 1]);                               // dlanst('M')
            for (int i = 0; i < n - 1; i++)
            {
                double s = Math.Abs(d[i]); if (orgnrm < s || double.IsNaN(s)) orgnrm = s;
                s = Math.Abs(e[i]); if (orgnrm < s || double.IsNaN(s)) orgnrm = s;
            }
            if (orgnrm == 0.0) { for (int i = 0; i < n; i++) b[i] = 0.0; return; }
            double mul = DlasclMul(orgnrm, 1.0);
            for (int i = 0; i < n; i++) d[i] *= mul;
            for (int i = 0; i < n - 1; i++) e[i] *= mul;
            var vt = new double[n * n];                                          // dlaset('A', n, n, 0, 1): VT = I (column-major, ld n)
            for (int i = 0; i < n; i++) vt[i + i * n] = 1.0;
            Dbdsqr(n, d, e, vt, b);
            for (int i = 0; i < n; i++)                                          // dlasdq: ascending sort (one transposition per position)
            {
                int isub = i; double smin = d[i];
                for (int j = i + 1; j < n; j++) if (d[j] < smin) { isub = j; smin = d[j]; }
                if (isub != i) { d[isub] = d[i]; d[i] = smin; SwapRows(vt, n, isub, i); double t = b[isub]; b[isub] = b[i]; b[i] = t; }
            }
            double dmax = Math.Abs(d[0]);                                        // |d(idamax)|: the largest |d|
            for (int i = 1; i < n; i++) if (Math.Abs(d[i]) > dmax) dmax = Math.Abs(d[i]);
            double tol = rcnd * dmax;
            for (int i = 0; i < n; i++) b[i] = d[i] <= tol ? 0.0 : Dlascl(d[i], 1.0, b[i]);
            var x = new double[n];                                               // dgemm('T', 'N', n, 1, n, 1, VT, n, b, ldb, 0): fma chain over k
            for (int j = 0; j < n; j++)
            {
                double acc = vt[0 + j * n] * b[0];
                for (int k = 1; k < n; k++) acc = Fma(vt[k + j * n], b[k], acc);
                x[j] = acc;
            }
            double mul2 = DlasclMul(orgnrm, 1.0);                                // dlascl('G', orgnrm -> 1) on b
            for (int j = 0; j < n; j++) b[j] = x[j] * mul2;
        }
        static void SwapRows(double[] vt, int n, int r1, int r2)
        {
            for (int c = 0; c < n; c++) { double t = vt[r1 + c * n]; vt[r1 + c * n] = vt[r2 + c * n]; vt[r2 + c * n] = t; }
        }

        /// dbdsqr('U', n, ncvt = n, nru = 0, ncc = 1, d, e, vt, n, -, -, c, ldc): the SVD of the upper bidiagonal (d, e) by implicit QR, the
        /// rotations applied to the rows of VT (n x n, column-major) and to c.
        static void Dbdsqr(int n, double[] d, double[] e, double[] vt, double[] c)
        {
            const double MEIGTH = -0.125, HNDRTH = 0.01, TEN = 10.0, HNDRD = 100.0;
            const int MAXITR = 6;
            double eps = EPS, unfl = SAFMIN;
            int nm1 = n - 1, nm12 = nm1 + nm1, nm13 = nm12 + nm1;
            var work = new double[Math.Max(1, 4 * n)];
            int idir = 0;
            double tolmul = Math.Max(TEN, Math.Min(HNDRD, Math.Pow(eps, MEIGTH)));
            double tol = tolmul * eps;
            double smax = 0.0;
            for (int i = 0; i < n; i++) smax = Math.Max(smax, Math.Abs(d[i]));
            for (int i = 0; i < n - 1; i++) smax = Math.Max(smax, Math.Abs(e[i]));
            double smin = 0.0, sminoa, mu, thresh;
            // tol >= 0: relative accuracy
            sminoa = Math.Abs(d[0]);
            if (sminoa != 0.0)
            {
                mu = sminoa;
                for (int i = 1; i < n; i++)
                {
                    mu = Math.Abs(d[i]) * (mu / (mu + Math.Abs(e[i - 1])));
                    sminoa = Math.Min(sminoa, mu);
                    if (sminoa == 0.0) break;
                }
            }
            sminoa = sminoa / Math.Sqrt((double)n);
            thresh = Math.Max(tol * sminoa, MAXITR * (n * (n * unfl)));
            int maxitdivn = MAXITR * n, iterdivn = 0, iter = -1, oldll = -1, oldm = -1;
            int M = n;                                                          // 1-based below, as the Fortran
            double D(int i) => d[i - 1];
            double E(int i) => e[i - 1];
            double cs, sn, r, oldcs, oldsn, h, f, g, cosr, sinr, cosl, sinl, shift, sll, abss, abse;
            while (true)
            {
                if (M <= 1) break;
                if (iter >= n)
                {
                    iter -= n; iterdivn++;
                    if (iterdivn >= maxitdivn) throw new UxException("lstsq: dbdsqr did not converge");
                }
                // find the diagonal block to work on (tol >= 0: nothing is zeroed by thresh)
                smax = Math.Abs(D(M));
                int ll = 0; bool split = false;
                for (int lll = 1; lll <= M - 1; lll++)
                {
                    ll = M - lll;
                    abss = Math.Abs(D(ll)); abse = Math.Abs(E(ll));
                    if (abse <= thresh) { split = true; break; }
                    smax = Math.Max(smax, Math.Max(abss, abse));
                }
                if (split)
                {
                    e[ll - 1] = 0.0;
                    if (ll == M - 1) { M = M - 1; continue; }
                }
                else ll = 0;
                ll = ll + 1;
                if (ll == M - 1)
                {   // 2 x 2 block
                    Dlasv2(D(M - 1), E(M - 1), D(M), out double sigmn, out double sigmx, out double sinr2, out double cosr2, out double sinl2, out double cosl2);
                    d[M - 2] = sigmx; e[M - 2] = 0.0; d[M - 1] = sigmn;
                    RotRows(vt, n, M - 2, M - 1, n, cosr2, sinr2);
                    Rot1(c, M - 2, M - 1, cosl2, sinl2);
                    M = M - 2;
                    continue;
                }
                if (ll > oldm || M < oldll) idir = Math.Abs(D(ll)) >= Math.Abs(D(M)) ? 1 : 2;
                bool restart = false;
                if (idir == 1)
                {
                    if (Math.Abs(E(M - 1)) <= Math.Abs(tol) * Math.Abs(D(M))) { e[M - 2] = 0.0; continue; }
                    mu = Math.Abs(D(ll)); smin = mu;
                    for (int lll = ll; lll <= M - 1; lll++)
                    {
                        if (Math.Abs(E(lll)) <= tol * mu) { e[lll - 1] = 0.0; restart = true; break; }
                        mu = Math.Abs(D(lll + 1)) * (mu / (mu + Math.Abs(E(lll))));
                        smin = Math.Min(smin, mu);
                    }
                }
                else
                {
                    if (Math.Abs(E(ll)) <= Math.Abs(tol) * Math.Abs(D(ll))) { e[ll - 1] = 0.0; continue; }
                    mu = Math.Abs(D(M)); smin = mu;
                    for (int lll = M - 1; lll >= ll; lll--)
                    {
                        if (Math.Abs(E(lll)) <= tol * mu) { e[lll - 1] = 0.0; restart = true; break; }
                        mu = Math.Abs(D(lll)) * (mu / (mu + Math.Abs(E(lll))));
                        smin = Math.Min(smin, mu);
                    }
                }
                if (restart) continue;
                oldll = ll; oldm = M;
                if (n * tol * (smin / smax) <= Math.Max(eps, HNDRTH * tol)) shift = 0.0;
                else
                {
                    if (idir == 1) { sll = Math.Abs(D(ll)); Dlas2(D(M - 1), E(M - 1), D(M), out shift, out r); }
                    else { sll = Math.Abs(D(M)); Dlas2(D(ll), E(ll), D(ll + 1), out shift, out r); }
                    if (sll > 0.0) { double q = shift / sll; if (q * q < eps) shift = 0.0; }
                }
                iter = iter + M - ll;
                if (shift == 0.0)
                {
                    if (idir == 1)
                    {
                        cs = 1.0; oldcs = 1.0; oldsn = 0.0;
                        for (int i = ll; i <= M - 1; i++)
                        {
                            Dlartg(D(i) * cs, E(i), out cs, out sn, out r);
                            if (i > ll) e[i - 2] = oldsn * r;
                            Dlartg(oldcs * r, D(i + 1) * sn, out oldcs, out oldsn, out double di);
                            d[i - 1] = di;
                            work[i - ll] = cs; work[i - ll + nm1] = sn; work[i - ll + nm12] = oldcs; work[i - ll + nm13] = oldsn;
                        }
                        h = D(M) * cs; d[M - 1] = h * oldcs; e[M - 2] = h * oldsn;
                        DlasrLVF(M - ll + 1, n, work, 0, work, nm1, vt, ll - 1, n);
                        DlasrLVF(M - ll + 1, 1, work, nm12, work, nm13, c, ll - 1, n);
                        if (Math.Abs(E(M - 1)) <= thresh) e[M - 2] = 0.0;
                    }
                    else
                    {
                        cs = 1.0; oldcs = 1.0; oldsn = 0.0;
                        for (int i = M; i >= ll + 1; i--)
                        {
                            Dlartg(D(i) * cs, E(i - 1), out cs, out sn, out r);
                            if (i < M) e[i - 1] = oldsn * r;
                            Dlartg(oldcs * r, D(i - 1) * sn, out oldcs, out oldsn, out double di);
                            d[i - 1] = di;
                            work[i - ll - 1] = cs; work[i - ll - 1 + nm1] = -sn; work[i - ll - 1 + nm12] = oldcs; work[i - ll - 1 + nm13] = -oldsn;
                        }
                        h = D(ll) * cs; d[ll - 1] = h * oldcs; e[ll - 1] = h * oldsn;
                        DlasrLVB(M - ll + 1, n, work, nm12, work, nm13, vt, ll - 1, n);
                        DlasrLVB(M - ll + 1, 1, work, 0, work, nm1, c, ll - 1, n);
                        if (Math.Abs(E(ll)) <= thresh) e[ll - 1] = 0.0;
                    }
                }
                else
                {
                    if (idir == 1)
                    {
                        f = (Math.Abs(D(ll)) - shift) * (CopySign(1.0, D(ll)) + shift / D(ll));
                        g = E(ll);
                        for (int i = ll; i <= M - 1; i++)
                        {
                            Dlartg(f, g, out cosr, out sinr, out r);
                            if (i > ll) e[i - 2] = r;
                            f = cosr * D(i) + sinr * E(i);
                            e[i - 1] = cosr * E(i) - sinr * D(i);
                            g = sinr * D(i + 1);
                            d[i] = cosr * D(i + 1);
                            Dlartg(f, g, out cosl, out sinl, out r);
                            d[i - 1] = r;
                            f = cosl * E(i) + sinl * D(i + 1);
                            d[i] = cosl * D(i + 1) - sinl * E(i);
                            if (i < M - 1) { g = sinl * E(i + 1); e[i] = cosl * E(i + 1); }
                            work[i - ll] = cosr; work[i - ll + nm1] = sinr; work[i - ll + nm12] = cosl; work[i - ll + nm13] = sinl;
                        }
                        e[M - 2] = f;
                        DlasrLVF(M - ll + 1, n, work, 0, work, nm1, vt, ll - 1, n);
                        DlasrLVF(M - ll + 1, 1, work, nm12, work, nm13, c, ll - 1, n);
                        if (Math.Abs(E(M - 1)) <= thresh) e[M - 2] = 0.0;
                    }
                    else
                    {
                        f = (Math.Abs(D(M)) - shift) * (CopySign(1.0, D(M)) + shift / D(M));
                        g = E(M - 1);
                        for (int i = M; i >= ll + 1; i--)
                        {
                            Dlartg(f, g, out cosr, out sinr, out r);
                            if (i < M) e[i - 1] = r;
                            f = cosr * D(i) + sinr * E(i - 1);
                            e[i - 2] = cosr * E(i - 1) - sinr * D(i);
                            g = sinr * D(i - 1);
                            d[i - 2] = cosr * D(i - 1);
                            Dlartg(f, g, out cosl, out sinl, out r);
                            d[i - 1] = r;
                            f = cosl * E(i - 1) + sinl * D(i - 1);
                            d[i - 2] = cosl * D(i - 1) - sinl * E(i - 1);
                            if (i > ll + 1) { g = sinl * E(i - 2); e[i - 3] = cosl * E(i - 2); }
                            work[i - ll - 1] = cosr; work[i - ll - 1 + nm1] = -sinr; work[i - ll - 1 + nm12] = cosl; work[i - ll - 1 + nm13] = -sinl;
                        }
                        e[ll - 1] = f;
                        if (Math.Abs(E(ll)) <= thresh) e[ll - 1] = 0.0;
                        DlasrLVB(M - ll + 1, n, work, nm12, work, nm13, vt, ll - 1, n);
                        DlasrLVB(M - ll + 1, 1, work, 0, work, nm1, c, ll - 1, n);
                    }
                }
            }
            // singular values positive (VT rows negated), then sorted into decreasing order
            for (int i = 0; i < n; i++)
            {
                if (d[i] == 0.0) d[i] = 0.0;
                if (d[i] < 0.0) { d[i] = -d[i]; for (int col = 0; col < n; col++) vt[i + col * n] = -1.0 * vt[i + col * n]; }
            }
            for (int i = 1; i <= n - 1; i++)
            {
                int isub = 1; double sm = d[0];
                for (int j = 2; j <= n + 1 - i; j++) if (d[j - 1] <= sm) { isub = j; sm = d[j - 1]; }
                if (isub != n + 1 - i)
                {
                    d[isub - 1] = d[n - i]; d[n - i] = sm;
                    SwapRows(vt, n, isub - 1, n - i);
                    double t = c[isub - 1]; c[isub - 1] = c[n - i]; c[n - i] = t;
                }
            }
        }
        /// drot over rows r1, r2 of a column-major matrix with ld (n columns; stride ld: the kernel's strided loop, contracted by gcc).
        static void RotRows(double[] A, int ld, int r1, int r2, int n, double c, double s)
        {
            for (int j = 0; j < n; j++)
            {
                double x = A[r1 + j * ld], y = A[r2 + j * ld];
                double t = Fma(c, x, s * y);
                A[r2 + j * ld] = Fma(c, y, -(s * x));
                A[r1 + j * ld] = t;
            }
        }
        static void Rot1(double[] v, int i1, int i2, double c, double s)
        {
            double x = v[i1], y = v[i2];
            double t = Fma(c, x, s * y);
            v[i2] = Fma(c, y, -(s * x));
            v[i1] = t;
        }
        /// dlasr('L', 'V', 'F', m, n, c, s, A at ao, lda).
        static void DlasrLVF(int m, int n, double[] cv, int co, double[] sv, int so, double[] A, int ao, int lda)
        {
            for (int j = 0; j < m - 1; j++)
            {
                double ct = cv[co + j], st = sv[so + j];
                if (ct != 1.0 || st != 0.0)
                    for (int i = 0; i < n; i++)
                    {
                        double temp = A[ao + j + 1 + i * lda];
                        A[ao + j + 1 + i * lda] = ct * temp - st * A[ao + j + i * lda];
                        A[ao + j + i * lda] = st * temp + ct * A[ao + j + i * lda];
                    }
            }
        }
        /// dlasr('L', 'V', 'B', m, n, c, s, A at ao, lda).
        static void DlasrLVB(int m, int n, double[] cv, int co, double[] sv, int so, double[] A, int ao, int lda)
        {
            for (int j = m - 2; j >= 0; j--)
            {
                double ct = cv[co + j], st = sv[so + j];
                if (ct != 1.0 || st != 0.0)
                    for (int i = 0; i < n; i++)
                    {
                        double temp = A[ao + j + 1 + i * lda];
                        A[ao + j + 1 + i * lda] = ct * temp - st * A[ao + j + i * lda];
                        A[ao + j + i * lda] = st * temp + ct * A[ao + j + i * lda];
                    }
            }
        }

        /// dlartg (la_xlartg, LAPACK 3.10+).
        static void Dlartg(double f, double g, out double c, out double s, out double r)
        {
            const double safmin = SAFMIN, safmax = 1.0 / SAFMIN;
            double rtmin = Math.Sqrt(safmin), rtmax = Math.Sqrt(safmax / 2);
            double f1 = Math.Abs(f), g1 = Math.Abs(g);
            if (g == 0.0) { c = 1.0; s = 0.0; r = f; }
            else if (f == 0.0) { c = 0.0; s = CopySign(1.0, g); r = g1; }
            else if (f1 > rtmin && f1 < rtmax && g1 > rtmin && g1 < rtmax)
            {
                double dd = Math.Sqrt(f * f + g * g);
                c = f1 / dd; r = CopySign(dd, f); s = g / r;
            }
            else
            {
                double u = Math.Min(safmax, Math.Max(safmin, Math.Max(f1, g1)));
                double fs = f / u, gs = g / u, dd = Math.Sqrt(fs * fs + gs * gs);
                c = Math.Abs(fs) / dd; r = CopySign(dd, f); s = gs / r; r = r * u;
            }
        }

        /// dlas2(f, g, h, ssmin, ssmax): the singular values of [[f, g], [0, h]].
        static void Dlas2(double f, double g, double h, out double ssmin, out double ssmax)
        {
            double fa = Math.Abs(f), ga = Math.Abs(g), ha = Math.Abs(h);
            double fhmn = Math.Min(fa, ha), fhmx = Math.Max(fa, ha);
            if (fhmn == 0.0)
            {
                ssmin = 0.0;
                if (fhmx == 0.0) ssmax = ga;
                else { double q = Math.Min(fhmx, ga) / Math.Max(fhmx, ga); ssmax = Math.Max(fhmx, ga) * Math.Sqrt(1.0 + q * q); }
            }
            else if (ga < fhmx)
            {
                double as_ = 1.0 + fhmn / fhmx, at = (fhmx - fhmn) / fhmx, q = ga / fhmx, au = q * q;
                double cc = 2.0 / (Math.Sqrt(as_ * as_ + au) + Math.Sqrt(at * at + au));
                ssmin = fhmn * cc; ssmax = fhmx / cc;
            }
            else
            {
                double au = fhmx / ga;
                if (au == 0.0) { ssmin = (fhmn * fhmx) / ga; ssmax = ga; }
                else
                {
                    double as_ = 1.0 + fhmn / fhmx, at = (fhmx - fhmn) / fhmx;
                    double p1 = as_ * au, p2 = at * au;
                    double cc = 1.0 / (Math.Sqrt(1.0 + p1 * p1) + Math.Sqrt(1.0 + p2 * p2));
                    ssmin = (fhmn * cc) * au; ssmin = ssmin + ssmin; ssmax = ga / (cc + cc);
                }
            }
        }

        /// dlasv2(f, g, h): the SVD of [[f, g], [0, h]]: ssmin, ssmax, the right (snr, csr) and left (snl, csl) rotations.
        static void Dlasv2(double f, double g, double h, out double ssmin, out double ssmax, out double snr, out double csr, out double snl, out double csl)
        {
            double ft = f, fa = Math.Abs(ft), ht = h, ha = Math.Abs(h);
            int pmax = 1;
            bool swap = ha > fa;
            if (swap) { pmax = 3; double t = ft; ft = ht; ht = t; t = fa; fa = ha; ha = t; }
            double gt = g, ga = Math.Abs(gt);
            double clt, crt, slt, srt;
            if (ga == 0.0) { ssmin = ha; ssmax = fa; clt = 1.0; crt = 1.0; slt = 0.0; srt = 0.0; }
            else
            {
                bool gasmal = true;
                ssmin = ssmax = 0; clt = crt = slt = srt = 0;
                if (ga > fa)
                {
                    pmax = 2;
                    if (fa / ga < EPS)
                    {
                        gasmal = false;
                        ssmax = ga;
                        ssmin = ha > 1.0 ? fa / (ga / ha) : (fa / ga) * ha;
                        clt = 1.0; slt = ht / gt; srt = 1.0; crt = ft / gt;
                    }
                }
                if (gasmal)
                {
                    double dd = fa - ha;
                    double l = dd == fa ? 1.0 : dd / fa;
                    double mm_ = gt / ft, t = 2.0 - l, mm = mm_ * mm_, tt = t * t;
                    double s = Math.Sqrt(tt + mm);
                    double r = l == 0.0 ? Math.Abs(mm_) : Math.Sqrt(l * l + mm);
                    double a = 0.5 * (s + r);
                    ssmin = ha / a; ssmax = fa * a;
                    if (mm == 0.0)
                    {
                        if (l == 0.0) t = CopySign(2.0, ft) * CopySign(1.0, gt);
                        else t = gt / CopySign(dd, ft) + mm_ / t;
                    }
                    else t = (mm_ / (s + t) + mm_ / (r + l)) * (1.0 + a);
                    l = Math.Sqrt(t * t + 4.0);
                    crt = 2.0 / l; srt = t / l;
                    clt = (crt + srt * mm_) / a;
                    slt = (ht / ft) * srt / a;
                }
            }
            if (swap) { csl = srt; snl = crt; csr = slt; snr = clt; }
            else { csl = clt; snl = slt; csr = crt; snr = srt; }
            double tsign = 0;
            if (pmax == 1) tsign = CopySign(1.0, csr) * CopySign(1.0, csl) * CopySign(1.0, f);
            if (pmax == 2) tsign = CopySign(1.0, snr) * CopySign(1.0, csl) * CopySign(1.0, g);
            if (pmax == 3) tsign = CopySign(1.0, snr) * CopySign(1.0, snl) * CopySign(1.0, h);
            ssmax = CopySign(ssmax, tsign);
            ssmin = CopySign(ssmin, tsign * CopySign(1.0, f) * CopySign(1.0, h));
        }

        /// dlascl('G', 0, 0, cfrom, cto, 1, 1, x): x * cto / cfrom without overflow, in dlascl's steps.
        static double Dlascl(double cfrom, double cto, double x)
        {
            double smlnum = SAFMIN, bignum = 1.0 / smlnum, cfromc = cfrom, ctoc = cto;
            while (true)
            {
                double cfrom1 = cfromc * smlnum, mul; bool done;
                if (cfrom1 == cfromc) { mul = ctoc / cfromc; done = true; }
                else
                {
                    double cto1 = ctoc / bignum;
                    if (cto1 == ctoc) { mul = ctoc; done = true; }
                    else if (Math.Abs(cfrom1) > Math.Abs(ctoc) && ctoc != 0.0) { mul = smlnum; done = false; cfromc = cfrom1; }
                    else if (Math.Abs(cto1) > Math.Abs(cfromc)) { mul = bignum; done = false; ctoc = cto1; }
                    else { mul = ctoc / cfromc; done = true; if (mul == 1.0) return x; }
                }
                x *= mul;
                if (done) return x;
            }
        }
        /// dlascl's single multiplier for (cfrom, cto) in the normal range (the multi-step scaling is not modelled).
        static double DlasclMul(double cfrom, double cto)
        {
            double smlnum = SAFMIN, bignum = 1.0 / smlnum;
            double cfrom1 = cfrom * smlnum, cto1 = cto / bignum;
            UxBin.Require(cfrom1 != cfrom && cto1 != cto && !(Math.Abs(cfrom1) > Math.Abs(cto) && cto != 0.0) && !(Math.Abs(cto1) > Math.Abs(cfrom)),
                "lstsq: dlascl's multi-step scaling is not modelled");
            return cto / cfrom;
        }
    }
}
