// MX vs ATV Untamed converter, assembly parts: the port of the Python reference converter's ux_partlook.py (DESIGN 24.62, the nationals'
// visual round): --part-look hf draws the national terrain mesh parts (UXT_<short>_aa_bb: tunnel decks, portal walls, steep faces, rock
// outcrops the 1 ft heightfield cannot follow) like the heightfield around them, instead of a flat tan slab.
//   one material UXP_<short>_Dirt = Template_Diffuse_AO [UXP_<short>_PartLight (UV1), UXP_<short>_PartDirt (UV0)]:
//     PartDirt  = the heightfield's base detail layer scaled per channel to a grey mean M_GREY (structure only);
//     PartLight = the build's TopDown / M_GREY (the heightfield's own far colour), same grid.
//   every dirt-role group (ux_terrain material role 'dirt') and every triangle of a colour-map rock group (an Untamed rock material that
//   samples the level colour map) whose mean vertex weight (vertex colour byte k / 255, k per material by WeightChannels) is below ROCK_W
//   is re-cut onto UXP_<short>_Dirt: UV1 = the TopDown grid, UV0 = world tiling at the heightfield's base detail period, projected per
//   triangle on the plane its face normal faces most (M14 follow-up: per vertex before; SplitByPlane), shifted by whole tiles per group and plane
//   (FLOAT16 precision). Other groups are unchanged.
//   Changed per part: the surface (groups re-cut, restripified), the model (material list) and the entity MaterialList.
//   UxPartLook.WeightChannels(disc, level.json, names)     weight_channels(lv, names)
//   UxPartLook.Build(...)                                  build(parts, ..., rock_blend): (assets, materials per part, record)
//   UxPartLook.Apply(...)                                  the builder's part_look (roles, the Template_Diffuse_AO shader, re-pointed lists)
//                                                          and part_rock_blend (--part-look hf-blend)
// --part-look hf-blend (DESIGN 24.63, Del Sol): the dirt groups as hf; every colour-map rock group with a weight byte stays whole (same strips
// and vertices) on UXP_<short>_Rock = Template_Diffuse_AO [UXP_<short>_RockLight (UV1 = the TopDown grid), UXP_<short>_RockTex (UV0 = the source
// rock UV)]: RockLight = TopDown / M_GREY x (1 + (gain - 1) W), W = the vertex rock weight rasterised on the TopDown grid (WeightField: the
// topmost rock surface, samples every BLEND_STEP px, Gaussian BLEND_SIGMA_PX px, zero borders); RockTex = the rock texture's luminance at grey mean
// M_GREY; gain = the Untamed rock / off-track detail luminance (1 without --ground-detail untamed).
// Numbers: the means along axis 0 add row by row; np.round(x, 2) is rint(x * 100) / 100; norm(axis=1) is sqrt((x*x + y*y) + z*z); the
// vertex fields are float16 / float32 read as float64, the new UVs float64 rounded straight to float16 (UxNp.DoubleToHalf).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_partlook.py.
    public static partial class UxPartLook
    {
        public static readonly string[] CHOICES = { "source", "hf", "hf-blend" };
        public const double M_GREY = 0.5, ROCK_W = 0.5, WEIGHT_SEP = 128.0, STEEP_NY = 0.5;
        public const int MAX_VERTS = 4800, MAX_INDICES = 9600;
        public const double FR_WEIGHT_SEP = 64.0;
        /// OwnTextures: an own texture under DETAIL_PX_FT texels per ft at Untamed's UV takes the dirt's detail when its program fetches a detail on
        /// the world map at >= DETAIL_WORLD_SCALE tiles; the detail repeats at most DETAIL_MAX_REPEAT times per own tile, a composite is at most DETAIL_MAX_SIZE px.
        public const double DETAIL_PX_FT = 8.0, DETAIL_WORLD_SCALE = 50.0;
        public const int DETAIL_MAX_REPEAT = 16, DETAIL_MAX_SIZE = 2048;
        const int STRIDE = UxRmesh.STRIDE;

        static double H(byte[] v, int o) => UxNp.HalfToFloat(UxBin.U16LE(v, o));

        // ------------------------------------------------------------------------------------------------ weight channels
        /// weight_channels(lv, names): {material: the vertex-colour byte (0..2) carrying the rock weight, or null} for Untamed terrain rock
        /// materials: the vertices a material shares with any other terrain material (by position rounded to 0.01 ft) are its dirt border;
        /// the weight byte is the first whose interior mean is >= WEIGHT_SEP above the border mean. Returns (channels, record).
        public static (UxOrdered<string, int?> channels, JObj record) WeightChannels(UxDiscLevel disc, JObj levelJson, IList<string> names)
        {
            var t = UxJson.Obj(levelJson.Get("terrain")); var cl = UxJson.Obj(levelJson.Get("closure"));
            var trec = UxJson.Obj(UxJson.Obj(cl.Get("terrain")).Get(UxJson.Str(t.Get("terrain"))));
            var T = UxTerrain.ReadTerrain(disc.ReadExtractFile(UxJson.Str(trec.Get("file"))));
            var mats = new List<string>(); foreach (object o in (List<object>)t.Get("materials")) mats.Add((string)o);
            var keys = new List<HashSet<(long, long, long)>>();
            var uniq = new List<int[]>();
            foreach (var m in T.materials)
            {
                var u = new SortedSet<int>(m.tris); var ua = new int[u.Count]; u.CopyTo(ua);
                uniq.Add(ua);
                var ks = new HashSet<(long, long, long)>();
                foreach (int v in ua) ks.Add(Key(m.pos, v));
                keys.Add(ks);
            }
            var outp = new UxOrdered<string, int?>(StringComparer.Ordinal); var rec = new JObj();
            foreach (string name in names)
            {
                string src = name.StartsWith("UXT_", StringComparison.Ordinal) ? name.Substring(4) : name;
                int k = mats.IndexOf(src);
                if (k < 0) { outp[name] = null; rec.Set(name, "not a terrain material"); continue; }
                var m = T.materials[k]; var u = uniq[k];
                var border = new bool[u.Length]; int nb = 0;
                for (int i = 0; i < u.Length; i++)
                {
                    var key = Key(m.pos, u[i]);
                    for (int j = 0; j < keys.Count; j++) if (j != k && keys[j].Contains(key)) { border[i] = true; break; }
                    if (border[i]) nb++;
                }
                if (nb == 0 || nb == u.Length) { outp[name] = null; rec.Set(name, "no border / interior split"); continue; }
                var si = new double[3]; var sb = new double[3];
                for (int i = 0; i < u.Length; i++)
                {
                    uint c = m.color[u[i]];
                    for (int q = 0; q < 3; q++) { double v = (c >> (8 * q)) & 0xFF; if (border[i]) sb[q] += v; else si[q] += v; }
                }
                var sep = new double[3];
                for (int q = 0; q < 3; q++) sep[q] = si[q] / (u.Length - nb) - sb[q] / nb;
                int? ch = null; for (int q = 0; q < 3; q++) if (sep[q] >= WEIGHT_SEP) { ch = q; break; }
                outp[name] = ch;
                rec.Set(name, new JObj().Set("byte", ch.HasValue ? (object)(long)ch.Value : null).Set("border", (long)nb).Set("verts", (long)u.Length)
                    .Set("separation", new List<object> { UxNp.PyRound(sep[0], 1), UxNp.PyRound(sep[1], 1), UxNp.PyRound(sep[2], 1) }));
            }
            return (outp, rec);
        }
        static (long, long, long) Key(double[] pos, int v) =>
            (BitConverter.DoubleToInt64Bits(UxNp.Round(pos[3 * v], 2) + 0.0), BitConverter.DoubleToInt64Bits(UxNp.Round(pos[3 * v + 1], 2) + 0.0), BitConverter.DoubleToInt64Bits(UxNp.Round(pos[3 * v + 2], 2) + 0.0));

        // ------------------------------------------------------------------------------------------------ textures
        /// detail_texture(base_rgb): (h, w, 3) 0..1 base detail layer -> grey-mean structure texture (uint8 RGB) and record.
        public static (byte[] rgb, JObj rec) DetailTexture(double[] a, int npx)
        {
            var mean = new double[3];
            for (int i = 0; i < npx; i++) for (int k = 0; k < 3; k++) mean[k] += a[3 * i + k];
            for (int k = 0; k < 3; k++) mean[k] /= npx;
            var f = new double[3]; for (int k = 0; k < 3; k++) f[k] = M_GREY / Math.Max(mean[k], 1e-6);
            var o = new byte[npx * 3]; long clip = 0;
            for (int i = 0; i < npx; i++)
            {
                bool any = false;
                for (int k = 0; k < 3; k++) { double d = a[3 * i + k] * f[k]; if (d > 1.0) any = true; o[3 * i + k] = U8(d * 255 + 0.5); }
                if (any) clip++;
            }
            var rec = new JObj().Set("source_mean", R4(mean)).Set("grey_mean", M_GREY).Set("clipped_frac", UxNp.PyRound((double)clip / npx, 4));
            return (o, rec);
        }
        /// light_texture(td8): TopDown (G, G, 3) uint8 -> ao map TopDown / M_GREY (uint8) and record.
        public static (byte[] rgb, JObj rec) LightTexture(byte[] td8, int npx)
        {
            var mean = new double[3]; var o = new byte[npx * 3]; long clip = 0;
            for (int i = 0; i < npx; i++)
            {
                bool any = false;
                for (int k = 0; k < 3; k++)
                {
                    double t = td8[3 * i + k] / 255.0; mean[k] += t;
                    double ao = t / M_GREY; if (ao > 1.0) any = true; o[3 * i + k] = U8(ao * 255 + 0.5);
                }
                if (any) clip++;
            }
            for (int k = 0; k < 3; k++) mean[k] /= npx;
            return (o, new JObj().Set("topdown_mean", R4(mean)).Set("clipped_frac", UxNp.PyRound((double)clip / npx, 5)));
        }
        static List<object> R4(double[] v) { var l = new List<object>(); foreach (double x in v) l.Add(UxNp.PyRound(x, 4)); return l; }
        /// np.clip(v, 0, 255).astype(np.uint8).
        static byte U8(double v) => v >= 255 ? (byte)255 : v <= 0 || double.IsNaN(v) ? (byte)0 : (byte)(int)v;

        // ------------------------------------------------------------------------------------------------ geometry
        /// _chunks(tris): consecutive triangles cut where a piece would pass the group limits.
        static List<List<int>> Chunks(List<int> tris)
        {
            var o = new List<List<int>>(); var cur = new List<int>(); var used = new HashSet<int>();
            for (int t = 0; t < tris.Count / 3; t++)
            {
                var nw = new HashSet<int>(used) { tris[3 * t], tris[3 * t + 1], tris[3 * t + 2] };
                if (nw.Count > MAX_VERTS - 3 || 3 * (cur.Count / 3 + 1) * 2 > MAX_INDICES)
                {
                    o.Add(cur); cur = new List<int>();
                    nw = new HashSet<int> { tris[3 * t], tris[3 * t + 1], tris[3 * t + 2] };
                }
                cur.Add(tris[3 * t]); cur.Add(tris[3 * t + 1]); cur.Add(tris[3 * t + 2]); used = nw;
            }
            if (cur.Count > 0) o.Add(cur);
            return o;
        }
        public const int PLANE_TOP = 0, PLANE_WALL_X = 1, PLANE_WALL_Z = 2;
        /// M14 follow-up: the UV0 projection plane per TRIANGLE (its face normal: top when |ny| >= STEEP_NY, else the wall facing x or z most; a degenerate
        /// triangle takes its vertex normals' mean), each vertex copied once per plane its triangles use. The plane was chosen per vertex before,
        /// so a triangle whose vertices straddle |ny| = STEEP_NY mixed the top-down v ((S/2 - z) / period) with the wall v (-y / period), tens of
        /// tiles apart: the base detail squeezed across the triangle and drawn as its smallest mip (Copper Valley's flat, untextured bank
        /// "shards"). The plane rides in the copy's UV0 u (a half: 0, 1, 2) until the UV loop writes the real UV0. Returns (vertices, triangles).
        static (byte[] V, List<int> tris) SplitByPlane(byte[] V, List<int> tris)
        {
            int nt = tris.Count / 3;
            var index = new Dictionary<long, int>(); var outV = new List<byte>(V.Length); var outT = new List<int>(tris.Count);
            double[] Pos(int i) => new[] { H(V, i * STRIDE), H(V, i * STRIDE + 2), H(V, i * STRIDE + 4) };
            for (int t = 0; t < nt; t++)
            {
                int i0 = tris[3 * t], i1 = tris[3 * t + 1], i2 = tris[3 * t + 2];
                double[] a = Pos(i0), b = Pos(i1), c = Pos(i2);
                double ex = b[0] - a[0], ey = b[1] - a[1], ez = b[2] - a[2], fx = c[0] - a[0], fy = c[1] - a[1], fz = c[2] - a[2];
                double nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx;
                double nn = Math.Sqrt((nx * nx + ny * ny) + nz * nz);
                if (!(nn > 1e-9))
                {   // degenerate: the mean of its vertex normals
                    nx = ny = nz = 0;
                    foreach (int i in new[] { i0, i1, i2 }) { nx += UxBin.F32LE(V, i * STRIDE + 8); ny += UxBin.F32LE(V, i * STRIDE + 12); nz += UxBin.F32LE(V, i * STRIDE + 16); }
                    nn = Math.Max(Math.Sqrt((nx * nx + ny * ny) + nz * nz), 1e-9);
                }
                nx /= nn; ny /= nn; nz /= nn;
                int plane = Math.Abs(ny) >= STEEP_NY ? PLANE_TOP : Math.Abs(nx) >= Math.Abs(nz) ? PLANE_WALL_X : PLANE_WALL_Z;
                foreach (int i in new[] { i0, i1, i2 })
                {
                    long key = (long)i * 3 + plane;
                    if (!index.TryGetValue(key, out int ni))
                    {
                        ni = outV.Count / STRIDE; index[key] = ni;
                        var vb = new byte[STRIDE]; Buffer.BlockCopy(V, i * STRIDE, vb, 0, STRIDE);
                        UxBin.PutU16(vb, 20, UxNp.DoubleToHalf(plane));
                        outV.AddRange(vb);
                    }
                    outT.Add(ni);
                }
            }
            return (outV.ToArray(), outT);
        }

        /// _group(verts, tris): the compacted vertices (sorted unique indices) and the strip; halves the triangles while over the limits.
        static List<(ushort[] strip, byte[] verts)> Group(byte[] verts, List<int> tris)
        {
            var u = new SortedSet<int>(tris); var used = new int[u.Count]; u.CopyTo(used);
            var inv = new Dictionary<int, int>(used.Length); for (int i = 0; i < used.Length; i++) inv[used[i]] = i;
            var loc = new int[tris.Count]; for (int i = 0; i < loc.Length; i++) loc[i] = inv[tris[i]];
            int[] strip = UxRmesh.Stripify(loc);
            if (strip.Length > MAX_INDICES || used.Length > MAX_VERTS)
            {
                int h = tris.Count / 3 / 2;
                if (h == 0) throw new UxException("one triangle over the group limits");
                var r = Group(verts, tris.GetRange(0, 3 * h));
                r.AddRange(Group(verts, tris.GetRange(3 * h, tris.Count - 3 * h)));
                return r;
            }
            var v = new byte[used.Length * STRIDE];
            for (int i = 0; i < used.Length; i++) Buffer.BlockCopy(verts, used[i] * STRIDE, v, i * STRIDE, STRIDE);
            var s16 = new ushort[strip.Length]; for (int i = 0; i < strip.Length; i++) s16[i] = unchecked((ushort)strip[i]);
            return new List<(ushort[], byte[])> { (s16, v) };
        }

        // ------------------------------------------------------------------------------------------------ build
        /// The square the light maps (td8, UV1) cover when it is not the heightfield's (a free ride world: the whole Untamed world, so that
        /// the ground parts past the heightfield have their own colour): side ft, centre (cx, cz) in the level frame. null = the heightfield's.
        public sealed class LightFrame { public double side, cx, cz; }

        // ------------------------------------------------------------------------------------------------ the ground's large detail layers
        /// GroundMacro (2026-12-01, the owner: open fields on every free ride world look like one small texture repeated): an all-mesh world's
        /// ground is drawn as the light map (UV1, the world's colour, about 3.4 ft a texel) x one detail texture (UV0, the base detail layer, Kittery's
        /// every 32 ft), so that tile repeats unbroken over whole fields. Untamed's ground programs lay several detail layers at
        /// different scales over the colour map (Kittery's KP_Base: KP_GrassLeafy01 at the world map x 500 = 14 ft, KP_NtD_Base x 70 = 99 ft,
        /// KP_MacroDetail, all blended by KP_Masks01). Of these, the layers the light map can hold are baked into it: every colour texture (its RGB
        /// fetched: not a mask, not a normal map) the ground program (the dirt-role material with the most triangles) fetches on its world map interpolant at a scale
        /// whose tile is MACRO_MIN_FT .. MACRO_MAX_FT, as its luminance over its mean, 1 + MACRO_WEIGHT (lum / mean - 1) (Untamed's far land
        /// program weighs its macro detail 0.25 + 0.75 t, issue #62's edge hills). Layers finer than that stay out: the light map cannot draw
        /// them. Returns the record (null when the world has no such layer); light is changed in place.
        public const double MACRO_MIN_FT = 40.0, MACRO_MAX_FT = 4000.0, MACRO_WEIGHT = 0.75;
        public static JObj GroundMacro(UxDiscLevel disc, JObj tj, JObj rq, byte[] light, int n, LightFrame lf, CancellationToken cancel = default)
        {
            if (rq == null || tj == null || lf == null) return null;
            var tris = new Dictionary<string, long>(StringComparer.Ordinal);
            if (tj.Get("parts") is List<object> pl)
                foreach (object po in pl)
                    if (((JObj)po).Get("groups") is List<object> gl)
                        foreach (object go in gl) { var g = (JObj)go; string m = g.Get("material") as string; if (m != null) tris[m] = (tris.TryGetValue(m, out long t) ? t : 0) + UxJson.Int(g.Get("tris")); }
            string best = null; long bt = -1;
            foreach (var kv in rq.items)
                if ((kv.Value as JObj)?.Get("role") as string == "dirt" && tris.TryGetValue(kv.Key, out long t) && t > bt) { bt = t; best = kv.Key; }
            if (best == null) return null;
            string srcMat = (rq.Get(best) as JObj)?.Get("source_material") as string ?? best.Substring(4);
            UxMatPass p0 = null; UxShaderInfo info = null;
            try
            {
                var m = UxMat.ReadMaterial(disc.ReadExtractFile("material/" + srcMat + ".material", cancel));
                if (m.passes.Count > 0) p0 = m.passes[0];
                var a = p0 != null && !string.IsNullOrEmpty(p0.ps) ? disc.AssetOfFile("shader/" + p0.ps + ".shader") : null;
                if (a != null) info = UxShaderProg.ShaderInfo(disc.Read(a, cancel), p0.ps_entry);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { info = null; }
            var rec = new JObj().Set("material", best).Set("source_material", srcMat);
            if (info == null) return rec.Set("layers", new List<object>()).Set("reason", "no readable program");
            var fs = new List<UxSpFetchUv>(); for (int i = 0; i < p0.textures.Count; i++) fs.Add(UxShaderProg.FetchUv(info, i));
            // the world map's interpolant: the register of an identity fetch of a world 'base' (else 'mask') map, as OwnUvOf
            var tm = UxJson.Get(tj, "ground", "texture_maps") as JObj; var maps = new Dictionary<string, double[]>(StringComparer.Ordinal);
            if (UxJson.Get(tj, "ground", "uv_maps") is List<object> ul)
                foreach (object mo in ul)
                {
                    var mj = (JObj)mo; var rows = (List<object>)mj.Get("coef"); var c = new double[6];
                    for (int i = 0; i < 3; i++) for (int j = 0; j < 2; j++) c[2 * i + j] = UxJson.Num(((List<object>)rows[i])[j]);
                    maps[(string)mj.Get("id")] = c;
                }
            string wreg = null; double[] wmap = null;
            foreach (string want in new[] { "base", "mask" })
                for (int i = 0; i < fs.Count && wreg == null; i++)
                {
                    if (fs[i].kind != "identity" || fs[i].terms == null || fs[i].terms.Count == 0) continue;
                    var r = tm?.Get(UxCommon.PyLower(p0.textures[i].Key)) as JObj;
                    if (r?.Get("role") as string != want || !(r.Get("map") is string mid) || !maps.TryGetValue(mid, out var c)) continue;
                    wreg = Reg(fs[i].terms[0].v); wmap = c;
                }
            if (wreg == null) return rec.Set("layers", new List<object>()).Set("reason", "no world map interpolant");
            double ftPerUnit = 1.0 / Math.Max(Math.Sqrt(wmap[0] * wmap[0] + wmap[2] * wmap[2]), 1e-12);      // ft per world-map unit along u
            var layers = new List<(string name, double su, double sv, double bu, double bv, float[] lum, int w, int h)>(); var lrec = new List<object>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < fs.Count; i++)
            {
                var f = fs[i]; string tn = UxCommon.PyLower(p0.textures[i].Key);
                if (f.kind != "scaled" || f.terms == null || f.terms.Count != 2 || seen.Contains(tn)) continue;
                if (tn.Contains("norm") || tn.EndsWith("_n", StringComparison.Ordinal) || !UxShaderProg.FetchesColour(info, i)) continue;      // (a colour layer: RGB fetched; not a mask or a normal map)
                if (Reg(f.terms[0].v) != wreg || Reg(f.terms[1].v) != wreg || !f.terms[0].v.EndsWith(".x", StringComparison.Ordinal) || !f.terms[1].v.EndsWith(".y", StringComparison.Ordinal)) continue;
                double tile = ftPerUnit / Math.Abs(f.terms[0].a);
                if (!(tile >= MACRO_MIN_FT && tile <= MACRO_MAX_FT) || !disc.HasExtract(tn, "texture")) continue;
                seen.Add(tn);
                var a = new UxTexture(disc.ReadExtract(tn, "texture", cancel)).Rgba();
                var lum = new float[a.w * a.h]; double mean = 0;
                for (int q = 0; q < lum.Length; q++) { lum[q] = (float)(0.299 * a.data[a.c * q] + 0.587 * a.data[a.c * q + 1] + 0.114 * a.data[a.c * q + 2]); mean += lum[q]; }
                mean /= lum.Length; double sd = 0;
                for (int q = 0; q < lum.Length; q++) { lum[q] = (float)(1 + MACRO_WEIGHT * (lum[q] / Math.Max(mean, 1e-6) - 1)); sd += (lum[q] - 1) * (lum[q] - 1); }
                layers.Add((p0.textures[i].Key, f.terms[0].a, f.terms[1].a, f.terms[0].b, f.terms[1].b, lum, a.w, a.h));
                lrec.Add(new JObj().Set("texture", p0.textures[i].Key).Set("scale", new List<object> { f.terms[0].a, f.terms[1].a }).Set("tile_ft", UxNp.PyRound(tile, 2))
                    .Set("size", new List<object> { (long)a.w, (long)a.h }).Set("factor_sd", UxNp.PyRound(Math.Sqrt(sd / lum.Length), 4)));
            }
            rec.Set("layers", lrec).Set("weight", MACRO_WEIGHT).Set("tile_ft_range", new List<object> { MACRO_MIN_FT, MACRO_MAX_FT });
            if (layers.Count == 0) return rec;
            double px = lf.side / n;
            for (int q = 0; q < layers.Count; q++)
            {   // box-filtered down (2 x 2 halvings, a mip level) until a texel is at least a light texel: no aliasing noise
                var L = layers[q]; double tile = ftPerUnit / Math.Abs(L.su); int halv = 0;
                while (L.w > 4 && L.h > 4 && tile / L.w < px)
                {
                    int w2 = L.w / 2, h2 = L.h / 2; var m = new float[w2 * h2];
                    for (int y = 0; y < h2; y++) for (int x = 0; x < w2; x++)
                        m[y * w2 + x] = 0.25f * (L.lum[(2 * y) * L.w + 2 * x] + L.lum[(2 * y) * L.w + 2 * x + 1] + L.lum[(2 * y + 1) * L.w + 2 * x] + L.lum[(2 * y + 1) * L.w + 2 * x + 1]);
                    L = (L.name, L.su, L.sv, L.bu, L.bv, m, w2, h2); halv++;
                }
                layers[q] = L; ((JObj)lrec[q]).Set("filtered_size", new List<object> { (long)L.w, (long)L.h });
            }
            System.Threading.Tasks.Parallel.For(0, n, new System.Threading.Tasks.ParallelOptions { CancellationToken = cancel }, i =>
            {
                double z = lf.cz + lf.side / 2 - (i + 0.5) * px;
                for (int j = 0; j < n; j++)
                {
                    double x = lf.cx - lf.side / 2 + (j + 0.5) * px;
                    double u0 = (wmap[0] * x + wmap[2] * z) + wmap[4], v0 = (wmap[1] * x + wmap[3] * z) + wmap[5], f = 1;
                    foreach (var L in layers) f *= SampleWrap(L.lum, L.w, L.h, L.su * u0 + L.bu, L.sv * v0 + L.bv);
                    for (int k = 0; k < 3; k++) { int o = 3 * (i * n + j) + k; light[o] = (byte)UxNp.Clip(light[o] * f + 0.5, 0, 255); }
                }
            });
            return rec;
        }
        /// Bilinear sample of a w x h float map at (u, v) in tiles, wrapped (texel centres at (k + 0.5) / w, row 0 at v = 0).
        static double SampleWrap(float[] a, int w, int h, double u, double v)
        {
            double x = (u - Math.Floor(u)) * w - 0.5, y = (v - Math.Floor(v)) * h - 0.5;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); double fx = x - x0, fy = y - y0;
            int xa = ((x0 % w) + w) % w, xb = (xa + 1) % w, ya = ((y0 % h) + h) % h, yb = (ya + 1) % h;
            return (a[ya * w + xa] * (1 - fx) + a[ya * w + xb] * fx) * (1 - fy) + (a[yb * w + xa] * (1 - fx) + a[yb * w + xb] * fx) * fy;
        }
        public sealed class Result { public UxAssetMap assets = new UxAssetMap(); public UxOrdered<string, List<string>> lists = new UxOrdered<string, List<string>>(StringComparer.Ordinal); public JObj record; }

        /// build(parts, ..., rock_blend=None) (--part-look hf). parts: terrain.json parts ({name, origin, material_list}); roles: {material:
        /// 'dirt' | 'rock_map' | other}; td8: the TopDown (G x G x 3); baseRgb: the base detail layer (h x w x 3, 0..1); S: the heightfield span
        /// (size - 1); tile: usr_detail_tile.x. The assets: the two textures and the material, then per changed part its surface and model.
        public static Result Build(IList<JObj> parts, Func<string, byte[]> readSurface, Func<string, byte[]> readModel, UxOrdered<string, string> roles, byte[] td8, int tdPx,
            double[] baseRgb, int baseW, int baseH, double S, double tile, string shortName, UxOrdered<string, int?> channels, UxStock stock, Action<string> log, CancellationToken cancel = default,
            RockBlend rockBlend = null, int threads = 0, LightFrame lf = null)
        {
            if (rockBlend != null) return BuildBlend(parts, readSurface, readModel, roles, td8, tdPx, baseRgb, baseW, baseH, S, tile, shortName, channels, stock, log, cancel, rockBlend, threads, lf);
            double LS = lf?.side ?? S, lcx = lf?.cx ?? 0.0, lcz = lf?.cz ?? 0.0;
            string mat = "UXP_" + shortName + "_Dirt", tl = "UXP_" + shortName + "_PartLight", td = "UXP_" + shortName + "_PartDirt";
            double period = S / tile;
            int basePx = baseW * baseH;
            var (d8, drec) = DetailTexture(baseRgb, basePx);
            var (a8, arec) = LightTexture(td8, tdPx);
            int G = (int)Math.Round(Math.Sqrt(tdPx));
            var res = new Result();
            res.assets.Set(tl, "texture", UxBase.TexBc(new UxImage(a8, G, G, 3), false), "ux_partlook", "TopDown / " + UxImaging.PyFixed(M_GREY, 2) + " (part-look hf)");
            res.assets.Set(td, "texture", UxBase.TexBc(new UxImage(d8, baseH, baseW, 3), false), "ux_partlook", "base detail layer / its mean x " + UxImaging.PyFixed(M_GREY, 2));
            var sp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", 3L);
            var smp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
            byte[] mb = UxMaterials.BuildMaterial(stock, "Template_Diffuse_AO", new[] { tl, td }, sp, new List<JObj> { smp, smp });
            res.assets.Set(mat, "material", mb, "ux_partlook", "Template_Diffuse_AO [" + tl + ", " + td + "]");
            long partsChanged = 0, dirtGroups = 0, dirtTris = 0, rockToDirt = 0, rockKept = 0, keptGroups = 0, groupsBefore = 0, groupsAfter = 0;
            var perMat = new UxOrdered<string, long[]>(StringComparer.Ordinal); var perRole = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in parts)
            {
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                var groups = UxRmesh.ReadSurface(readSurface(name), out byte[] tail);
                var m = UxRmesh.ReadModel(readModel(name));
                var plist = new List<string>(); foreach (object o in (List<object>)p.Get("material_list")) plist.Add((string)o);
                bool same = plist.Count == m.materials.Count; for (int i = 0; same && i < plist.Count; i++) same = plist[i] == m.materials[i];
                if (!same || groups.Count != m.materials.Count) throw new UxException(name + ": model materials do not match terrain.json");
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oy = UxJson.Num(org[1]), oz = UxJson.Num(org[2]);
                var outG = new List<UxSurfaceGroup>(); var outM = new List<string>(); var pool = new List<(byte[] verts, List<int> tris)>();
                bool changed = false;
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var g = groups[gi]; string mname = m.materials[gi];
                    string role = roles.TryGet(mname, out var rr) ? rr : null;
                    var tris = new List<int>(UxRmesh.StripToTris(g.strip));
                    int ntr = tris.Count / 3;
                    if (!perMat.TryGet(mname, out var st)) { st = new long[2]; perMat[mname] = st; perRole[mname] = role; }
                    st[0] += ntr;
                    if (role == "dirt")
                    {
                        pool.Add((g.verts, tris)); st[1] += ntr; changed = true; dirtTris += ntr;
                        continue;
                    }
                    int? ch = null;
                    if (role == "rock_map") ch = channels != null && channels.TryGet(mname, out var cv) ? cv : 0;
                    if (role == "rock_map" && ch.HasValue)
                    {
                        var low = new List<int>(); var high = new List<int>();
                        for (int t = 0; t < ntr; t++)
                        {
                            double w0 = g.verts[tris[3 * t] * STRIDE + 28 + ch.Value] / 255.0, w1 = g.verts[tris[3 * t + 1] * STRIDE + 28 + ch.Value] / 255.0,
                                w2 = g.verts[tris[3 * t + 2] * STRIDE + 28 + ch.Value] / 255.0;
                            var dst = ((w0 + w1) + w2) / 3 < ROCK_W ? low : high;
                            dst.Add(tris[3 * t]); dst.Add(tris[3 * t + 1]); dst.Add(tris[3 * t + 2]);
                        }
                        if (low.Count > 0)
                        {
                            changed = true;
                            pool.Add((g.verts, low)); st[1] += low.Count / 3;
                            rockToDirt += low.Count / 3; rockKept += high.Count / 3;
                            if (high.Count > 0)
                                foreach (var (s, v) in Group(g.verts, high)) { outG.Add(new UxSurfaceGroup(s, v, g.rec)); outM.Add(mname); keptGroups++; }
                            continue;
                        }
                        rockKept += ntr;
                    }
                    outG.Add(g); outM.Add(mname); keptGroups++;
                }
                groupsBefore += groups.Count;
                if (!changed) { groupsAfter += groups.Count; continue; }
                // the dirt pool: one vertex pool for the part's dirt triangles, cut to the group limits
                int total = 0; foreach (var (v, _) in pool) total += v.Length;
                var V = new byte[total]; var all = new List<int>(); int off = 0;
                foreach (var (v, tr) in pool)
                {
                    Buffer.BlockCopy(v, 0, V, off, v.Length);
                    int vo = off / STRIDE; foreach (int i in tr) all.Add(i + vo);
                    off += v.Length;
                }
                // a free ride world (lf): the dirt is the whole ground past the square, cliffs included, so the projection is chosen per
                // triangle by its face normal (0 top-down, 1 wall facing x, 2 wall facing z) and each class is its own groups: no triangle
                // mixes two projections (a per-vertex choice smears the texture across a triangle whose vertices disagree)
                // (every other world: SplitByPlane, the M14 follow-up, puts the plane in each triangle's vertex copies; cls -1)
                var classes = new List<(int cls, List<int> tris)>();
                if (lf == null) { (V, all) = SplitByPlane(V, all); classes.Add((-1, all)); }
                else
                {
                    var byCls = new[] { new List<int>(), new List<int>(), new List<int>() };
                    for (int t = 0; t < all.Count / 3; t++)
                    {
                        int a0 = all[3 * t] * STRIDE, a1 = all[3 * t + 1] * STRIDE, a2 = all[3 * t + 2] * STRIDE;
                        double e1x = H(V, a1) - H(V, a0), e1y = H(V, a1 + 2) - H(V, a0 + 2), e1z = H(V, a1 + 4) - H(V, a0 + 4);
                        double e2x = H(V, a2) - H(V, a0), e2y = H(V, a2 + 2) - H(V, a0 + 2), e2z = H(V, a2 + 4) - H(V, a0 + 4);
                        double fx = e1y * e2z - e1z * e2y, fy = e1z * e2x - e1x * e2z, fz = e1x * e2y - e1y * e2x;
                        double fl = Math.Max(Math.Sqrt(fx * fx + fy * fy + fz * fz), 1e-12);
                        int c = Math.Abs(fy) / fl >= STEEP_NY ? 0 : Math.Abs(fx) >= Math.Abs(fz) ? 1 : 2;
                        byCls[c].Add(all[3 * t]); byCls[c].Add(all[3 * t + 1]); byCls[c].Add(all[3 * t + 2]);
                    }
                    for (int c = 0; c < 3; c++) if (byCls[c].Count > 0) classes.Add((c, byCls[c]));
                }
                foreach (var (cls, ctris) in classes)
                foreach (var piece in Chunks(ctris))
                    foreach (var (s, gv) in Group(V, piece))
                    {
                        int nv = gv.Length / STRIDE;
                        var P = new double[3 * nv]; var u0 = new double[2 * nv];
                        // the whole-tile shift per plane (a plane's vertices never share a triangle with another plane's): no projection keeps
                        // the other's tens of tiles in FLOAT16 (a v of 64 .. 128 tiles steps 1/16 tile = 2 ft)
                        var umin = new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }; var vmin = (double[])umin.Clone();
                        var pl = new int[nv];
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * STRIDE;
                            double x = H(gv, o) + ox, y = H(gv, o + 2) + oy, z = H(gv, o + 4) + oz;
                            P[3 * i] = x; P[3 * i + 1] = y; P[3 * i + 2] = z;
                            int plane = pl[i] = cls >= 0 ? cls : (int)UxNp.HalfToFloat(UxBin.U16LE(gv, o + 20));     // the triangle's plane (its class; SplitByPlane)
                            double u = (x + S / 2) / period, w = (S / 2 - z) / period;
                            bool wallX = plane == PLANE_WALL_X, wallZ = plane == PLANE_WALL_Z;
                            if (wallX) u = (S / 2 - z) / period;
                            if (wallX || wallZ) w = -y / period;
                            u0[2 * i] = u; u0[2 * i + 1] = w;
                            if (u < umin[plane] || double.IsNaN(u)) umin[plane] = u;
                            if (w < vmin[plane] || double.IsNaN(w)) vmin[plane] = w;
                        }
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * STRIDE;
                            double fu = Math.Floor(umin[pl[i]]), fv = Math.Floor(vmin[pl[i]]);
                            UxBin.PutU16(gv, o + 20, UxNp.DoubleToHalf(u0[2 * i] - fu)); UxBin.PutU16(gv, o + 22, UxNp.DoubleToHalf(u0[2 * i + 1] - fv));
                            UxBin.PutU16(gv, o + 24, UxNp.DoubleToHalf((P[3 * i] - lcx + LS / 2) / LS)); UxBin.PutU16(gv, o + 26, UxNp.DoubleToHalf((LS / 2 - (P[3 * i + 2] - lcz)) / LS));
                        }
                        outG.Add(new UxSurfaceGroup(s, gv)); outM.Add(mat); dirtGroups++;
                    }
                if (outG.Count > UxCommon.Limits.MaxGroupsPerModel) throw new UxException(name + ": " + outG.Count + " groups after the re-cut (limit " + UxCommon.Limits.MaxGroupsPerModel + ")");
                byte[] surf = UxRmesh.WriteSurface(outG, tail);
                var nm = new UxPcModel(m.name, outM, m.radius, m.center, m.extents, null, m.draw_distance, m.matrix);
                res.assets.Set(name, "surface", surf, "ux_partlook", "part-look hf re-cut of the terrain-stage surface");
                res.assets.Set(name, "model", UxRmesh.WriteModel(nm), "ux_partlook", "part-look hf material list");
                res.lists[name] = outM;
                partsChanged++;
                groupsAfter += outG.Count;
            }
            var wb = new JObj(); var ck = new List<string>(); if (channels != null) foreach (var kv in channels) ck.Add(kv.Key);
            ck.Sort(string.CompareOrdinal);
            foreach (string k in ck) { var v = channels[k]; wb.Set(k, v.HasValue ? (object)(long)v.Value : null); }
            var rj = new JObj(); var rk = new List<string>(); foreach (var kv in roles) rk.Add(kv.Key);
            rk.Sort(string.CompareOrdinal);
            foreach (string k in rk) rj.Set(k, roles[k]);
            var stats = new JObj().Set("parts_changed", partsChanged).Set("dirt_groups", dirtGroups).Set("dirt_tris", dirtTris).Set("rock_tris_to_dirt", rockToDirt)
                .Set("rock_tris_kept", rockKept).Set("kept_groups", keptGroups).Set("groups_before", groupsBefore).Set("groups_after", groupsAfter);
            var pm = new JObj(); foreach (var kv in perMat) pm.Set(kv.Key, new JObj().Set("role", perRole[kv.Key]).Set("tris", kv.Value[0]).Set("to_dirt", kv.Value[1]));
            res.record = new JObj().Set("option", "hf").Set("material", mat).Set("template", "Template_Diffuse_AO").Set("textures", new List<object> { tl, td }).Set("grey_mean", M_GREY)
                .Set("rock_weight", ROCK_W).Set("weight_bytes", wb).Set("detail_period_ft", UxNp.PyRound(period, 3)).Set("S_ft", S).Set("detail", drec).Set("light", arec)
                .Set("roles", rj).Set("stats", stats).Set("materials", pm);
            log?.Invoke("part look hf: " + partsChanged + " parts re-cut, " + dirtTris + " dirt triangles + " + rockToDirt + " dirt-weighted rock triangles -> " + mat + " (" + dirtGroups +
                " groups); " + rockKept + " rock triangles kept; detail period " + UxImaging.PyFixed(period, 1) + " ft, ao clip " + UxImaging.PyFixed(UxJson.Num(arec.Get("clipped_frac")), 4) +
                ", detail clip " + UxImaging.PyFixed(UxJson.Num(drec.Get("clipped_frac")), 4));
            return res;
        }

        // ------------------------------------------------------------------------------------------------ hf-blend (DESIGN 24.63)
        public const int G_LIGHT = 2048;
        public const double BLEND_SIGMA_PX = 0.7, BLEND_STEP = 0.4;
        /// rock_blend: {rock material: its diffuse RGB (h x w x 3, 0..1: the build's converted texture)} and the rock / ground gain.
        public sealed class RockBlend
        {
            public UxOrdered<string, (double[] rgb, int w, int h)> textures = new UxOrdered<string, (double[], int, int)>(StringComparer.Ordinal);
            public double gain = 1.0;
            /// Several rock textures (Del Sol Freestyle's 4,096 square before the 2026-11-17 trim held DS_Rock01 and DS_Rock02): the gain per rock material (sorted),
            /// for the multi-material blend; null otherwise.
            public UxOrdered<string, double> gains;
        }

        /// weight_field(tri_P, tri_w, S, n): the rock weight of the topmost colour-map rock surface per light-map pixel (pixel j centre
        /// x = -S/2 + (j + 0.5) S / n, row i centre z = S/2 - (i + 0.5) S / n): barycentric samples of each triangle (k = ceil(longest xz edge /
        /// (BLEND_STEP cs)) steps per edge), per pixel the highest sample (a tie: the larger weight within one chunk, the earlier chunk across
        /// chunks: the reference's lexsort per chunk of 400000 // len(L) triangles, then a strict y > best), then gaussian_filter(sigma
        /// BLEND_SIGMA_PX, mode 'constant'), clipped to 0..1. triP: (T, 3, 3) world vertices, triW: (T, 3) weights. -> (field, covered).
        /// Numbers: l0 = (1 - l1) - l2; the points' einsum ('mk,tkj', strided k) sums (L0 P0 + L1 P1) + L2 P2, the weights' ('mk,tk', both contiguous:
        /// numpy's SIMD sum-of-products, a 4-lane fma accumulator folded (0 + 2) + (1 + 3)) (L0 W0 + L2 W2) + L1 W1.
        public static (double[] field, bool[] cov) WeightField(double[] triP, double[] triW, int T, double S, int n = G_LIGHT, int threads = 0, CancellationToken cancel = default)
            => WeightField(triP, triW, T, S, n, threads, cancel, out _);
        /// WeightField with the unfiltered field (raw: the topmost sample's weight per pixel, 0 where none; the tests' checkpoint).
        public static (double[] field, bool[] cov) WeightField(double[] triP, double[] triW, int T, double S, int n, int threads, CancellationToken cancel, out double[] raw)
            => WeightField(triP, triW, T, S, n, threads, cancel, out raw, null, out _);
        /// weight_field(..., tri_g) (the multi-material blend): also the per-pixel value of the topmost sample's triangle (triG: one value per
        /// triangle; within a chunk the lexsort's last sample of the pixel's highest y and largest weight, a later sample on a full tie; 0 where
        /// none). gv is null without triG.
        public static (double[] field, bool[] cov) WeightField(double[] triP, double[] triW, int T, double S, int n, int threads, CancellationToken cancel, out double[] raw,
            double[] triG, out double[] gv)
        {
            gv = triG != null ? new double[n * n] : null;
            double cs = S / n, step = BLEND_STEP * cs;
            var k = new long[T];
            for (int t = 0; t < T; t++)
            {
                double best = double.NegativeInfinity;
                for (int e = 0; e < 3; e++)
                {
                    int a = e, b = (e + 1) % 3;           // edges P1 - P0, P2 - P1, P0 - P2
                    double ex = triP[9 * t + 3 * b] - triP[9 * t + 3 * a], ez = triP[9 * t + 3 * b + 2] - triP[9 * t + 3 * a + 2];
                    double l = Math.Sqrt(ex * ex + ez * ez);
                    if (l > best || double.IsNaN(l)) best = l;
                }
                double kk = Math.Ceiling(best / step);
                k[t] = (long)Math.Max(1.0, kk);
            }
            var kv = new SortedSet<long>(k);
            var bestY = new double[n * n]; var wv = new double[n * n]; var chunkOf = new int[n * n];
            for (int i = 0; i < bestY.Length; i++) bestY[i] = double.NegativeInfinity;
            int chunk = 0;
            foreach (long kk in kv)
            {
                cancel.ThrowIfCancellationRequested();
                var sel = new List<int>(); for (int t = 0; t < T; t++) if (k[t] == kk) sel.Add(t);
                var L = new List<(double l0, double l1, double l2)>();
                for (long a = 0; a <= kk; a++)
                    for (long b = 0; b <= kk; b++)
                    {
                        if (a + b > kk) continue;
                        double l1 = (double)a / kk, l2 = (double)b / kk;
                        L.Add((1 - l1 - l2, l1, l2));
                    }
                int per = Math.Max(1, 400000 / L.Count);
                for (int c0 = 0; c0 < sel.Count; c0 += per, chunk++)
                {
                    int c1 = Math.Min(sel.Count, c0 + per);
                    for (int si = c0; si < c1; si++)
                    {
                        int t = sel[si], o = 9 * t;
                        double x0 = triP[o], y0 = triP[o + 1], z0 = triP[o + 2], x1 = triP[o + 3], y1 = triP[o + 4], z1 = triP[o + 5], x2 = triP[o + 6], y2 = triP[o + 7], z2 = triP[o + 8];
                        double w0 = triW[3 * t], w1 = triW[3 * t + 1], w2 = triW[3 * t + 2];
                        double tg = triG != null ? triG[t] : 0.0;
                        foreach (var (l0, l1, l2) in L)
                        {
                            double px = (l0 * x0 + l1 * x1) + l2 * x2, py = (l0 * y0 + l1 * y1) + l2 * y2, pz = (l0 * z0 + l1 * z1) + l2 * z2;
                            double ww = (l0 * w0 + l2 * w2) + l1 * w1;      // einsum's contiguous kernel: lanes (0 + 2) + (1 + 3)
                            double fc = Math.Floor((px + S / 2) / cs), fr = Math.Floor((S / 2 - pz) / cs);
                            if (!(fc >= 0 && fc < n && fr >= 0 && fr < n)) continue;
                            int idx = (int)fr * n + (int)fc;
                            if (py > bestY[idx]) { bestY[idx] = py; wv[idx] = ww; chunkOf[idx] = chunk; if (gv != null) gv[idx] = tg; }
                            else if (py == bestY[idx] && chunkOf[idx] == chunk)
                            {
                                if (ww > wv[idx]) { wv[idx] = ww; if (gv != null) gv[idx] = tg; }
                                else if (gv != null && ww == wv[idx]) gv[idx] = tg;          // the stable lexsort's last of equal (y, w)
                            }
                        }
                    }
                }
            }
            var cov = new bool[n * n];
            for (int i = 0; i < cov.Length; i++) cov[i] = !double.IsNegativeInfinity(bestY[i]) && !double.IsNaN(bestY[i]);
            bestY = null; chunkOf = null;
            raw = wv;
            var f = UxImaging.GaussianFilter(wv, n, n, BLEND_SIGMA_PX, threads > 0 ? threads : -1, true, cancel);
            for (int i = 0; i < f.Length; i++) f[i] = f[i] < 0 ? 0 : f[i] > 1 ? 1 : f[i];
            return (f, cov);
        }

        /// rock_blend_textures(td8, rock_rgb, wfield, gain): light = TopDown / M_GREY x (1 + (gain - 1) W) (uint8 RGB, G x G), structure = the
        /// rock texture's luminance (an (h w, 3) @ LUM dgemv: fma(b, .114, fma(r, .299, g .587))) at grey mean M_GREY (uint8, grey RGB), record.
        public static (byte[] light, byte[] rock, JObj rec) RockBlendTextures(byte[] td8, int tdPx, double[] rockRgb, int rockPx, double[] wfield, double gain)
        {
            var l8 = new byte[tdPx * 3]; long lclip = 0;
            for (int i = 0; i < tdPx; i++)
            {
                double fct = 1.0 + (gain - 1.0) * wfield[i]; bool any = false;
                for (int c = 0; c < 3; c++)
                {
                    double v = td8[3 * i + c] / 255.0 / M_GREY * fct;
                    if (v > 1.0) any = true;
                    l8[3 * i + c] = U8(v * 255 + 0.5);
                }
                if (any) lclip++;
            }
            var lum = new double[rockPx];
            for (int i = 0; i < rockPx; i++) lum[i] = UxNp.Fma(rockRgb[3 * i + 2], 0.114, UxNp.Fma(rockRgb[3 * i], 0.299, rockRgb[3 * i + 1] * 0.587));
            double lmean = UxNp.Sum(lum, 0, rockPx) / rockPx;
            double sc = M_GREY / Math.Max(lmean, 1e-6);
            var d8 = new byte[rockPx * 3]; long dclip = 0;
            for (int i = 0; i < rockPx; i++)
            {
                double d = lum[i] * sc;
                if (d > 1.0) dclip++;
                byte b = U8(d * 255 + 0.5);
                d8[3 * i] = b; d8[3 * i + 1] = b; d8[3 * i + 2] = b;
            }
            var rec = new JObj().Set("gain", UxNp.PyRound(gain, 4)).Set("light_clipped_frac", UxNp.PyRound((double)lclip / tdPx, 5))
                .Set("rock_source_lum", UxNp.PyRound(lmean, 4)).Set("rock_clipped_frac", UxNp.PyRound((double)dclip / rockPx, 5)).Set("weight_field_mean_on_rock", null);
            return (l8, d8, rec);
        }

        /// _build_blend (--part-look hf-blend): hf for the dirt groups (the blended rock groups' weight byte withheld, so they stay whole), then
        /// the weight field of every blended rock triangle, the two textures and the material, and the blended rock groups re-pointed whole
        /// (same strips / vertices, UV1 = the TopDown grid as float16) onto UXP_<short>_Rock.
        static Result BuildBlend(IList<JObj> parts, Func<string, byte[]> readSurface, Func<string, byte[]> readModel, UxOrdered<string, string> roles, byte[] td8, int tdPx,
            double[] baseRgb, int baseW, int baseH, double S, double tile, string shortName, UxOrdered<string, int?> channels, UxStock stock, Action<string> log,
            CancellationToken cancel, RockBlend rb, int threads, LightFrame lf = null)
        {
            double LS = lf?.side ?? S, lcx = lf?.cx ?? 0.0, lcz = lf?.cz ?? 0.0;
            var blend = new Dictionary<string, int>(StringComparer.Ordinal);
            var chHf = new UxOrdered<string, int?>(StringComparer.Ordinal);
            if (channels != null)
                foreach (var kv in channels)
                {
                    bool bl = kv.Value.HasValue && roles.TryGet(kv.Key, out var ro) && ro == "rock_map";
                    if (bl) blend[kv.Key] = kv.Value.Value;
                    chHf[kv.Key] = bl ? null : kv.Value;
                }
            var res = Build(parts, readSurface, readModel, roles, td8, tdPx, baseRgb, baseW, baseH, S, tile, shortName, chHf, stock, log, cancel, null, 0, lf);
            byte[] SurfNow(string nm) => res.assets.Has(nm, "surface") ? res.assets.Get(nm, "surface").data : readSurface(nm);
            List<string> MatsOf(JObj p, string nm)
            {
                if (res.lists.TryGet(nm, out var l)) return l;
                var o = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) o.Add((string)x); return o;
            }
            bool HasBlend(JObj p) { foreach (object x in (List<object>)p.Get("material_list")) if (blend.ContainsKey((string)x)) return true; return false; }
            // 2. the weight field of every blended rock triangle (world)
            var tp = new List<double>(); var tw = new List<double>(); var srcMats = new SortedSet<string>(StringComparer.Ordinal);
            var tg = rb?.gains != null ? new List<double>() : null;            // the multi-material blend: the gain of each triangle's material
            foreach (var p in parts)
            {
                if (!HasBlend(p)) continue;
                string name = (string)p.Get("name");
                var groups = UxRmesh.ReadSurface(SurfNow(name));
                var mats = MatsOf(p, name);
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oy = UxJson.Num(org[1]), oz = UxJson.Num(org[2]);
                for (int gi = 0; gi < groups.Count && gi < mats.Count; gi++)
                {
                    if (!blend.TryGetValue(mats[gi], out int ch)) continue;
                    var g = groups[gi]; int[] t = UxRmesh.StripToTris(g.strip);
                    foreach (int vi in t)
                    {
                        int o = vi * STRIDE;
                        tp.Add(H(g.verts, o) + ox - lcx); tp.Add(H(g.verts, o + 2) + oy); tp.Add(H(g.verts, o + 4) + oz - lcz);
                        tw.Add(g.verts[o + 28 + ch] / 255.0);
                    }
                    if (tg != null)
                    {
                        if (!rb.gains.TryGet(mats[gi], out double gm)) throw new UxException("hf-blend: no gain for rock material " + mats[gi]);
                        for (int k = 0; k < t.Length / 3; k++) tg.Add(gm);
                    }
                    srcMats.Add(mats[gi]);
                }
            }
            if (tp.Count == 0) { res.record.Set("rock_blend", new JObj().Set("groups", 0L)); return res; }
            if (srcMats.Count > 1)
            {
                var ids = new HashSet<double[]>(); bool none = false;
                foreach (string m in srcMats) { if (rb.textures.TryGet(m, out var tx)) ids.Add(tx.rgb); else none = true; }      // (.get(m): None is one more id)
                if (ids.Count + (none ? 1 : 0) > 1)
                {
                    if (rb.gains == null) throw new UxException("hf-blend: " + srcMats.Count + " colour-map rock materials with different textures (one RockTex only)");
                    return BuildBlendMulti(parts, res, SurfNow, MatsOf, HasBlend, readModel, blend, tp.ToArray(), tw.ToArray(), tg.ToArray(), srcMats, td8, tdPx, LS, shortName,
                        stock, rb, log, cancel, threads, lcx, lcz);
                }
            }
            int T = tw.Count / 3;
            var (wf, cov) = WeightField(tp.ToArray(), tw.ToArray(), T, LS, G_LIGHT, threads, cancel);
            tp = null; tw = null;
            string first = null; foreach (string m in srcMats) { first = m; break; }
            var rock = rb.textures[first];
            var (l8, d8, brec) = RockBlendTextures(td8, tdPx, rock.rgb, rock.w * rock.h, wf, rb.gain);
            long ncov = 0; var sel = new List<double>();
            for (int i = 0; i < cov.Length; i++) if (cov[i]) { ncov++; sel.Add(wf[i]); }
            brec.Set("weight_field_mean_on_rock", UxNp.PyRound(UxNp.Sum(sel.ToArray(), 0, sel.Count) / sel.Count, 4));
            brec.Set("covered_px", ncov);
            sel = null;
            string mat = "UXP_" + shortName + "_Rock", tl = "UXP_" + shortName + "_RockLight", tr = "UXP_" + shortName + "_RockTex";
            res.assets.Set(tl, "texture", UxBase.TexBc(new UxImage(l8, G_LIGHT, G_LIGHT, 3), false), "ux_partlook",
                "TopDown / " + UxImaging.PyFixed(M_GREY, 2) + " x (1 + (gain - 1) rock weight) (part-look hf-blend)");
            res.assets.Set(tr, "texture", UxBase.TexBc(new UxImage(d8, rock.h, rock.w, 3), false), "ux_partlook", "rock texture luminance at grey mean " + UxImaging.PyFixed(M_GREY, 2));
            var sp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", 3L);
            var smp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
            res.assets.Set(mat, "material", UxMaterials.BuildMaterial(stock, "Template_Diffuse_AO", new[] { tl, tr }, sp, new List<JObj> { smp, smp }), "ux_partlook",
                "Template_Diffuse_AO [" + tl + ", " + tr + "]");
            // 3. the blended rock groups re-pointed: same strips / vertices, UV1 = the TopDown grid
            long nG = 0, nT = 0;
            foreach (var p in parts)
            {
                if (!HasBlend(p)) continue;
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                var groups = UxRmesh.ReadSurface(SurfNow(name), out byte[] tail);
                var mats = new List<string>(MatsOf(p, name));
                var m = UxRmesh.ReadModel(res.assets.Has(name, "model") ? res.assets.Get(name, "model").data : readModel(name));
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oz = UxJson.Num(org[2]);
                var outG = new List<UxSurfaceGroup>(); var outM = new List<string>();
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var g = groups[gi]; string mn = gi < mats.Count ? mats[gi] : null;
                    if (mn != null && blend.ContainsKey(mn))
                    {
                        var v = (byte[])g.verts.Clone(); int nv = v.Length / STRIDE;
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * STRIDE;
                            double x = H(v, o) + ox - lcx, z = H(v, o + 4) + oz - lcz;
                            UxBin.PutU16(v, o + 24, UxNp.DoubleToHalf((x + LS / 2) / LS)); UxBin.PutU16(v, o + 26, UxNp.DoubleToHalf((LS / 2 - z) / LS));
                        }
                        outG.Add(new UxSurfaceGroup(g.strip, v, g.rec)); outM.Add(mat);
                        nG++; nT += UxRmesh.StripToTris(g.strip).Length / 3;
                    }
                    else { outG.Add(g); outM.Add(mn); }
                }
                var nm = new UxPcModel(m.name, outM, m.radius, m.center, m.extents, null, m.draw_distance, m.matrix);
                res.assets.Set(name, "surface", UxRmesh.WriteSurface(outG, tail), "ux_partlook", "part-look hf-blend: rock groups on " + mat);
                res.assets.Set(name, "model", UxRmesh.WriteModel(nm), "ux_partlook", "part-look hf-blend material list");
                res.lists[name] = outM;
            }
            var ml = new List<object>(); foreach (string x in srcMats) ml.Add(x);
            brec.Set("material", mat).Set("textures", new List<object> { tl, tr }).Set("groups", nG).Set("tris", nT).Set("materials", ml)
                .Set("sigma_px", BLEND_SIGMA_PX).Set("step_px", BLEND_STEP);
            res.record.Set("option", "hf-blend");
            res.record.Set("rock_blend", brec);
            log?.Invoke("part look hf-blend: " + nG + " colour-map rock groups (" + nT + " triangles) whole on " + mat + "; gain " + UxImaging.PyFixed(UxJson.Num(brec.Get("gain")), 3) +
                ", weight on rock " + UxImaging.PyFixed(UxJson.Num(brec.Get("weight_field_mean_on_rock")), 3) + ", light clip " + UxImaging.PyFixed(UxJson.Num(brec.Get("light_clipped_frac")), 5) +
                ", rock clip " + UxImaging.PyFixed(UxJson.Num(brec.Get("rock_clipped_frac")), 5));
            return res;
        }

        /// _build_blend_multi (--part-look hf-blend with several colour-map rock materials of different textures: a freestyle world, Del Sol's
        /// DS_Rock01 + DS_Rock02; the single-material path is unchanged): one shared RockLight = TopDown / M x (1 + (G - 1) W), W the weight field
        /// of the topmost rock surface of any blended material, G the gain of that surface's material (rb.gains; an uncovered pixel takes the
        /// nearest covered pixel's gain, distance_transform_edt's indices); one RockTex and one material per rock material (sorted:
        /// UXP_<short>_Rock / _RockTex, then _Rock2 / _RockTex2 ...).
        static Result BuildBlendMulti(IList<JObj> parts, Result res, Func<string, byte[]> surfNow, Func<JObj, string, List<string>> matsOf, Func<JObj, bool> hasBlend,
            Func<string, byte[]> readModel, Dictionary<string, int> blend, double[] triP, double[] triW, double[] triG, SortedSet<string> srcMats, byte[] td8, int tdPx, double S,
            string shortName, UxStock stock, RockBlend rb, Action<string> log, CancellationToken cancel, int threads, double lcx = 0.0, double lcz = 0.0)
        {
            var order = new List<string>(srcMats);          // sorted (ordinal)
            int T = triW.Length / 3, n = G_LIGHT;
            var (wf, cov) = WeightField(triP, triW, T, S, n, threads, cancel, out _, triG, out double[] gv);
            triP = null; triW = null; triG = null;
            double[] gf = gv;
            bool anyCov = false; foreach (bool c in cov) if (c) { anyCov = true; break; }
            if (anyCov)
            {
                var bg = new bool[n * n]; for (int i = 0; i < bg.Length; i++) bg[i] = !cov[i];
                UxNd.DistanceTransformEdt(bg, n, n, out int[] ri, out int[] ci);
                gf = new double[n * n]; for (int i = 0; i < gf.Length; i++) gf[i] = gv[ri[i] * n + ci[i]];
            }
            gv = null;
            UxBin.Require(tdPx == n * n, "hf-blend: the TopDown is not the light-map grid");
            var l8 = new byte[tdPx * 3]; long lclip = 0;
            for (int i = 0; i < tdPx; i++)
            {
                double fct = 1.0 + (gf[i] - 1.0) * wf[i]; bool any = false;
                for (int c = 0; c < 3; c++)
                {
                    double v = td8[3 * i + c] / 255.0 / M_GREY * fct;
                    if (v > 1.0) any = true;
                    l8[3 * i + c] = U8(v * 255 + 0.5);
                }
                if (any) lclip++;
            }
            gf = null;
            string tl = "UXP_" + shortName + "_RockLight";
            res.assets.Set(tl, "texture", UxBase.TexBc(new UxImage(l8, G_LIGHT, G_LIGHT, 3), false), "ux_partlook",
                "TopDown / " + UxImaging.PyFixed(M_GREY, 2) + " x (1 + (gain of the topmost rock - 1) rock weight) (part-look hf-blend, " + order.Count + " rock materials)");
            l8 = null;
            var matOf = new UxOrdered<string, string>(StringComparer.Ordinal); var texs = new List<object> { tl }; var per = new JObj();
            var sp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", 3L);
            var smp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
            for (int i = 0; i < order.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                string m = order[i], suf = i == 0 ? "" : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                string mn = "UXP_" + shortName + "_Rock" + suf, tr = "UXP_" + shortName + "_RockTex" + suf;
                var rock = rb.textures[m];
                var (_, d8, brec) = RockBlendTextures(td8, tdPx, rock.rgb, rock.w * rock.h, wf, rb.gains[m]);
                res.assets.Set(tr, "texture", UxBase.TexBc(new UxImage(d8, rock.h, rock.w, 3), false), "ux_partlook", m + " rock texture luminance at grey mean " + UxImaging.PyFixed(M_GREY, 2));
                res.assets.Set(mn, "material", UxMaterials.BuildMaterial(stock, "Template_Diffuse_AO", new[] { tl, tr }, sp, new List<JObj> { smp, smp }), "ux_partlook",
                    "Template_Diffuse_AO [" + tl + ", " + tr + "]");
                matOf[m] = mn; texs.Add(tr);
                per.Set(m, new JObj().Set("material", mn).Set("texture", tr).Set("gain", UxNp.PyRound(rb.gains[m], 4)).Set("rock_source_lum", brec.Get("rock_source_lum"))
                    .Set("rock_clipped_frac", brec.Get("rock_clipped_frac")).Set("groups", 0L).Set("tris", 0L));
            }
            var onList = new List<string>(); foreach (var kv in matOf) onList.Add(kv.Value);
            long nG = 0, nT = 0;
            foreach (var p in parts)
            {
                if (!hasBlend(p)) continue;
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                var groups = UxRmesh.ReadSurface(surfNow(name), out byte[] tail);
                var mats = new List<string>(matsOf(p, name));
                var md = UxRmesh.ReadModel(res.assets.Has(name, "model") ? res.assets.Get(name, "model").data : readModel(name));
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oz = UxJson.Num(org[2]);
                var outG = new List<UxSurfaceGroup>(); var outM = new List<string>();
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var g = groups[gi]; string mn = gi < mats.Count ? mats[gi] : null;
                    if (mn != null && blend.ContainsKey(mn))
                    {
                        var v = (byte[])g.verts.Clone(); int nv = v.Length / STRIDE;
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * STRIDE;
                            double x = H(v, o) + ox - lcx, z = H(v, o + 4) + oz - lcz;
                            UxBin.PutU16(v, o + 24, UxNp.DoubleToHalf((x + S / 2) / S)); UxBin.PutU16(v, o + 26, UxNp.DoubleToHalf((S / 2 - z) / S));
                        }
                        outG.Add(new UxSurfaceGroup(g.strip, v, g.rec)); outM.Add(matOf[mn]);
                        long k = UxRmesh.StripToTris(g.strip).Length / 3;
                        nG++; nT += k;
                        var pm = (JObj)per.Get(mn); pm.Set("groups", (long)pm.Get("groups") + 1); pm.Set("tris", (long)pm.Get("tris") + k);
                    }
                    else { outG.Add(g); outM.Add(mn); }
                }
                var nm = new UxPcModel(md.name, outM, md.radius, md.center, md.extents, null, md.draw_distance, md.matrix);
                res.assets.Set(name, "surface", UxRmesh.WriteSurface(outG, tail), "ux_partlook", "part-look hf-blend: rock groups on " + string.Join(", ", onList));
                res.assets.Set(name, "model", UxRmesh.WriteModel(nm), "ux_partlook", "part-look hf-blend material list");
                res.lists[name] = outM;
            }
            long ncov = 0; var sel = new List<double>();
            for (int i = 0; i < cov.Length; i++) if (cov[i]) { ncov++; sel.Add(wf[i]); }
            double wmean = UxNp.PyRound(UxNp.Sum(sel.ToArray(), 0, sel.Count) / sel.Count, 4);
            var ml = new List<object>(); foreach (string x in order) ml.Add(x);
            var brec2 = new JObj().Set("gain", ((JObj)per.Get(order[0])).Get("gain")).Set("light_clipped_frac", UxNp.PyRound((double)lclip / tdPx, 5))
                .Set("weight_field_mean_on_rock", wmean).Set("covered_px", ncov).Set("material", matOf[order[0]]).Set("textures", texs).Set("groups", nG).Set("tris", nT)
                .Set("materials", ml).Set("per_material", per).Set("sigma_px", BLEND_SIGMA_PX).Set("step_px", BLEND_STEP);
            res.record.Set("option", "hf-blend");
            res.record.Set("rock_blend", brec2);
            var gl = new List<string>(); foreach (string m in order) gl.Add("'" + m + "': " + UxRaceNum.PyRepr(((JObj)per.Get(m)).Get("gain")));
            log?.Invoke("part look hf-blend: " + order.Count + " rock materials ['" + string.Join("', '", order) + "'], " + nG + " colour-map rock groups (" + nT + " triangles) whole; gains {" +
                string.Join(", ", gl) + "}, weight on rock " + UxImaging.PyFixed(wmean, 3) + ", light clip " + UxImaging.PyFixed((double)lclip / tdPx, 5));
            return res;
        }

        // ------------------------------------------------------------------------------------------------ the builder's part_look
        /// Builder.part_look's result: the re-cut surfaces / models (variant assets), the other assets (extra, tag 'part-look'), the record.
        public sealed class ApplyResult { public UxAssetMap variants = new UxAssetMap(), extra = new UxAssetMap(); public JObj record; }

        /// part_look(conv_base) (--part-look hf / hf-blend, DESIGN 24.62 / 24.63): roles from material_requests.json ('dirt'; 'rock' that samples a
        /// colour map of role 'base' = 'rock_map'), the terrain.json parts, the weight channels of the colour-map rock materials, (hf-blend) the
        /// rock blend of PartRockBlend, Build, the stock Template_Diffuse_AO shader when the base lacks it, and every part entity's MaterialList
        /// re-pointed (in place) to the re-cut lists. td8: the dirt look's TopDown (G x G x 3); baseLayer: the base detail texture (bytes); tinted:
        /// --ground-colour untamed's result, whose layer 0 (float64, as the builder hands dl['layers'][0] on) replaces the texture and whose record
        /// names the Untamed layer B source (--ground-detail untamed: the blend's gain); detailTile: the HF material's usr_detail_tile.x.
        public static ApplyResult Apply(UxDiscLevel disc, UxWork work, string terrainDir, UxSources sources, UxTemplateAssets TA, UxStock stock, string option, IList<UxElem> convBase,
            byte[] td8, byte[] baseLayer, double detailTile, int hfSize, Action<string> log, CancellationToken cancel = default, UxDirtLook.Ground tinted = null, int threads = 0, LightFrame lf = null,
            IList<string> ownOverride = null)
        {
            if (option != "hf" && option != "hf-blend") throw new UxException("--part-look " + option + " is not ported (hf, hf-blend)");
            var lv = disc.lv;
            var tj = work.ReadJsonObj(terrainDir + "/terrain.json");
            var rqf = terrainDir + "/material_requests.json";
            var rq = work.Exists(rqf) ? work.ReadJsonObj(rqf).Get("requests") as JObj ?? new JObj() : new JObj();
            JObj ownRec = null;
            if (ownOverride != null && ownOverride.Count > 0)
            {   // --part-own MATERIAL=TEXTURE | MATERIAL=none (issue #63): the own texture of an all-mesh world's ground material, instead of the
                // terrain stage's pick (in memory: material_requests.json stays the stage's output)
                // (+ a row with pavement parts, UxAuthored.PartMaterials: a supermoto course whose colour map does not carry its asphalt)
                if (lf == null && UxAuthored.PartMaterials(lv).Length == 0) throw new UxException("--part-own: textures of their own are drawn on an all-mesh free ride world or a row with pavement parts only");
                ownRec = new JObj();
                foreach (string row in ownOverride)
                {
                    var (om, ot, ow) = UxTrackOptions.ParsePartOwn(row);
                    if (!(rq.Get("UXT_" + om) is JObj r)) throw new UxException("--part-own: no terrain material request UXT_" + om);
                    string was = r.Get("own_texture") as string, now = ot == "none" ? null : UxCommon.PyLower(ot);
                    r.items.RemoveAll(kv => kv.Key == "own_texture" || kv.Key == "own_texture_grey" || kv.Key == "own_texture_weight" || kv.Key == "own_texture_tint" || kv.Key == "own_texture_uv");
                    if (now != null) r.Set("own_texture", now).Set("own_texture_grey", true).Set("own_texture_weight", ow);      // (OwnTextures: its luminance x W)
                    ownRec.Set("UXT_" + om, new JObj().Set("stage", was).Set("drawn", now).Set("weight", now == null ? null : (object)ow));
                    if (UxTrackOptions.ParsePartOwnTint(row) is double[] ot3)
                    {   // (issue #66: its grey mean x a colour of its own; a key of its own, so every row without a tint keeps its record)
                        var otl = new List<object> { ot3[0], ot3[1], ot3[2] };
                        r.Set("own_texture_tint", otl); ((JObj)ownRec.Get("UXT_" + om)).Set("tint", otl);
                    }
                    if (UxTrackOptions.ParsePartOwnUv(row) is ValueTuple<double, double> ou)
                    {   // (the UV Untamed's program fetches it at, where the reader calls the fetch 'complex': OwnTextures)
                        var oul = new List<object> { ou.Item1, ou.Item2 };
                        r.Set("own_texture_uv", oul); ((JObj)ownRec.Get("UXT_" + om)).Set("uv", oul);
                    }
                }
            }
            var cmap = new HashSet<string>(StringComparer.Ordinal);
            if (UxJson.Get(tj, "ground", "texture_maps") is JObj tm) foreach (var kv in tm.items) if ((kv.Value as JObj)?.Get("role") as string == "base") cmap.Add(kv.Key);
            var roles = new UxOrdered<string, string>(StringComparer.Ordinal);
            // an authored oval (UxAuthored, a heightfield national): its pavement parts carry 'own_texture' too, drawn on the heightfield's own frame
            bool ovalOwn = lf == null && UxAuthored.PartMaterials(lv).Length > 0;
            foreach (var kv in rq.items)
            {
                var r = (JObj)kv.Value; string role = r.Get("role") as string;
                bool usesMap = false;
                if (r.Get("source_textures") is List<object> stx) foreach (object x in stx) if (x is string s && cmap.Contains(s)) usesMap = true;
                roles[kv.Key] = role == "dirt" ? "dirt" : role == "rock" && usesMap ? "rock_map" : role;
                // an all-mesh world (the terrain stage's 'own_texture'): a ground material drawn with its own Untamed texture (OwnTextures)
                if ((lf != null || ovalOwn) && r.Get("own_texture") is string) roles[kv.Key] = "own";
            }
            // an all-mesh world's painted track materials (UxPartLook.Track.cs): their groups stay whole for TrackPaint, not the dirt's or an
            // own texture's (in memory: material_requests.json stays the stage's output)
            var trackRules = lf != null ? TrackRules(lv) : null;
            if (trackRules != null)
            {
                var keep = new List<TrackRule>();
                foreach (var tr in trackRules)
                {
                    if (!(rq.Get("UXT_" + tr.material) is JObj r) || !roles.Has("UXT_" + tr.material)) continue;
                    roles["UXT_" + tr.material] = "track"; keep.Add(tr);
                    r.items.RemoveAll(kv => kv.Key == "own_texture" || kv.Key == "own_texture_grey" || kv.Key == "own_texture_weight" || kv.Key == "own_texture_tint");
                }
                trackRules = keep.Count > 0 ? keep : null;
            }
            var res = new ApplyResult();
            var parts = new List<JObj>(); if (tj.Get("parts") is List<object> pl) foreach (object o in pl) parts.Add((JObj)o);
            if (parts.Count == 0) { res.record = new JObj().Set("option", option).Set("parts", 0L); return res; }
            int bw, bh; double[] brgb;
            // a free ride world's PartDirt (structure only: each channel over its own mean) takes the untinted base layer: the tinted one is
            // its target colour with its contrast cut to fit under 1 (UxDirtLook.HueKeptLayer), near flat; per-channel clipped before that,
            // its bright texels turned blue-white and its dark ones brown over its mean (Del Sol's speckled "snow", 2026-12-02)
            if (tinted != null && lf == null)
            {
                bw = tinted.w[0]; bh = tinted.h[0]; double[] t0 = tinted.layers[0];
                brgb = new double[bw * bh * 3];
                for (int i = 0; i < bw * bh; i++) for (int k = 0; k < 3; k++) brgb[3 * i + k] = t0[4 * i + k];
            }
            else
            {
                var im = UxDirtLook.Decode(baseLayer);
                bw = im.w; bh = im.h; brgb = new double[bw * bh * 3];
                for (int i = 0; i < bw * bh; i++) for (int k = 0; k < 3; k++) brgb[3 * i + k] = im.data[im.c * i + k] / 255.0;
            }
            var rockNames = new List<string>(); foreach (var kv in roles) if (kv.Value == "rock_map") rockNames.Add(kv.Key);
            rockNames.Sort(string.CompareOrdinal);
            var (chans, crec) = WeightChannels(disc, work.ReadJsonObj("level.json"), rockNames);
            if (lf != null)
                foreach (string rn in rockNames)
                {   // a free ride world: a colour-map rock material whose weight byte misses WEIGHT_SEP (Del Sol's DS_Rock03: 124.1) would stay on
                    // its source material, the one ground material drawn without the light map; it blends on its best byte from FR_WEIGHT_SEP
                    if (chans.TryGet(rn, out var have) && have.HasValue) continue;
                    if (!((crec.Get(rn) as JObj)?.Get("separation") is List<object> sp)) continue;
                    int best = 0; for (int q = 1; q < sp.Count; q++) if (UxJson.Num(sp[q]) > UxJson.Num(sp[best])) best = q;
                    if (UxJson.Num(sp[best]) < FR_WEIGHT_SEP) continue;
                    chans[rn] = best; ((JObj)crec.Get(rn)).Set("byte", (long)best).Set("rule", "free ride world: separation >= " + UxImaging.PyFixed(FR_WEIGHT_SEP, 0));
                }
            RockBlend rb = option == "hf-blend" ? PartRockBlend(disc, sources, roles, chans, rq, tinted?.rec?.Get("layer_b_source") as string, log, cancel) : null;
            var b = Build(parts, n => sources.Read((n, "surface")), n => sources.Read((n, "model")), roles, td8, td8.Length / 3, brgb, bw, bh, hfSize - 1, detailTile, lv.shortName, chans, stock, log, cancel, rb, threads, lf);
            b.record.Set("weight_channels", crec);
            if (ownRec != null) b.record.Set("own_override", ownRec);
            if (lf != null) OwnTextures(disc, parts, b, rq, lf, lv.shortName, stock, n => sources.Read((n, "surface")), n => sources.Read((n, "model")), log, cancel,
                tj, brgb, bw, bh, (hfSize - 1) / detailTile, td8);
            // the oval: the light map is the TopDown on the heightfield grid (Build's own frame without lf: side S, centre 0, 0)
            else if (ovalOwn) OwnTextures(disc, parts, b, rq, new LightFrame { side = hfSize - 1, cx = 0, cz = 0 }, lv.shortName, stock, n => sources.Read((n, "surface")), n => sources.Read((n, "model")), log, cancel);
            if (trackRules != null) TrackPaint(disc, parts, b, trackRules, lf, lv.shortName, stock, n => sources.Read((n, "surface")), n => sources.Read((n, "model")), log, cancel,
                td8, brgb, bw, bh, (hfSize - 1) / detailTile, tj);
            foreach (var kv in b.assets)
            {
                if (kv.Key.type == "surface" || kv.Key.type == "model") res.variants[kv.Key] = kv.Value;
                else res.extra[kv.Key] = new UxAsset(kv.Value.data, "ux_partlook", kv.Value.origin);
            }
            if (!TA.Has("Template_Diffuse_AO", "shader"))
                res.extra.Set("Template_Diffuse_AO", "shader", stock.LibShaderBytes("Template_Diffuse_AO"), "ux_materials lib", "stock Template_Diffuse_AO shader");
            if (trackRules != null && b.record.Get("track_paint") is JObj tpr && tpr.Get("parts") is long tpn && tpn > 0 && !TA.Has(UxMaterials.VERTEX_BLEND_TEMPLATE, "shader"))
                res.extra.Set(UxMaterials.VERTEX_BLEND_TEMPLATE, "shader", stock.LibShaderBytes(UxMaterials.VERTEX_BLEND_TEMPLATE), "ux_materials lib", "stock " + UxMaterials.VERTEX_BLEND_TEMPLATE + " shader");
            long n_ = 0;
            foreach (var e in convBase)
            {
                var P = UxEntities.PropsOf(e);
                if (!P.Has("MaterialList")) continue;
                string hit = null;
                foreach (var r in UxBuildAssets.EntityRefs(e)) if (r.type == "surface" && b.lists.Has(r.name)) { hit = r.name; break; }
                if (hit == null) continue;
                var ml = (List<object>)UxEntities.GetValue(P["MaterialList"]);
                var first = (JObj)ml[0]; var nl = new List<object>();
                foreach (string mname in b.lists[hit])
                {
                    var c = new JObj(); foreach (var it in first.items) c.Set(it.Key, it.Key == "asset" ? (object)mname : it.Value);
                    if (!c.Has("asset")) c.Set("asset", mname);
                    nl.Add(c);
                }
                UxEntities.SetValue(P["MaterialList"], nl); n_++;
            }
            if (n_ != b.lists.Count) throw new UxException("--part-look: " + b.lists.Count + " re-cut parts, " + n_ + " part entities re-pointed");
            b.record.Set("entities", n_);
            res.record = b.record;
            return res;
        }

        /// An all-mesh world's ground materials with a texture of their own (material_requests 'own_texture': asphalt, roads, the national's
        /// ruts, gravel): their groups stay whole and move to UXP_<short>_Own_<texture> = Template_Diffuse_AO [the parts' light map, the
        /// Untamed texture]; UV1 = the light map's grid, as the dirt's. The texture is scaled per channel to the grey mean (as the dirt's
        /// detail layer, DetailTexture): the light map, which is the build's own top-down picture of Untamed's ground, carries the colour and
        /// the brightness of the place; the texture gives the surface its pattern (lane lines, ruts, gravel).
        /// UV0 = Untamed's own UV for the texture (OwnUvOf): the Untamed pixel program fetches it at a UV that is often not UV0 as is: UV0 x 2
        /// (Copper Valley's sharp mesas), or the world map's UV x 40 .. 500 (river beds, parking lots, gravel pits, whose UV0 is the world map
        /// coordinate: drawn on UV0 they are one texture per world, a flat colour). A 'scaled' fetch is drawn at that UV: on the world map's
        /// interpolant (the register of an identity fetch of a texture terrain.json texture_maps calls a world 'base' or 'mask' map) the world
        /// map (uv_maps) of the vertex position x the scale, on any other interpolant UV0 x the scale; each group shifted by whole tiles
        /// (FLOAT16). An 'identity' or 'complex' fetch keeps UV0 as is.
        /// The near detail (OwnDetail): an own texture that stays coarse at Untamed's UV (under DETAIL_PX_FT texels per ft: a 256 px mesa
        /// colour over 150 ft) is not alone in Untamed either: its program also fetches a detail texture on the world map (CR_AlpDirt at the
        /// world map x 200, the dirt's near look). Its texture is then a composite: the own texture x the dirt's detail layer (the base detail at
        /// its grey mean, as UXP_<short>_PartDirt), tiled a whole number of times per own tile so that it keeps about the dirt's period.
        /// A control map (OwnUv.mask): an own texture that the program never fetches as a colour (no fetch takes its R, G and B at once) and
        /// reads one or two colour channels of as values (Kittery's KP_Ruts01: R the ruts' wetness, G their shade; the R/G/B mask drawn as
        /// colour was red, green and magenta blobs). Untamed takes the ground's colour there from the world's ground textures, as the light map
        /// does; the texture is drawn grey as its shade (1 + k x the channel of the program's factor UxShaderProg.ShadeFactor, at the grey
        /// mean: UXP_<short>_Own(Tex)_<t>_Shade<C>) or, without one, flat at the grey mean (.._<t>_Flat); either takes the dirt's detail when
        /// its UV moves at a known rate (an identity or scaled fetch), whatever its own texel density.
        static void OwnTextures(UxDiscLevel disc, IList<JObj> parts, Result res, JObj rq, LightFrame lf, string shortName, UxStock stock,
            Func<string, byte[]> readSurface, Func<string, byte[]> readModel, Action<string> log, CancellationToken cancel,
            JObj tj = null, double[] detailRgb = null, int detailW = 0, int detailH = 0, double detailPeriod = 0, byte[] lightRgb = null)
        {
            var texOf = new UxOrdered<string, string>(StringComparer.Ordinal);
            foreach (var kv in rq.items) if ((kv.Value as JObj)?.Get("own_texture") is string t) texOf[kv.Key] = t;
            if (texOf.Count == 0) return;
            // --part-own (issue #63): a texture an override names is drawn as its luminance (grey), the same for every material that uses it
            var grey = new HashSet<string>(StringComparer.Ordinal); var greyW = new Dictionary<string, double>(StringComparer.Ordinal);
            var tintOf = new Dictionary<string, double[]>(StringComparer.Ordinal); var tintSeen = new HashSet<string>(StringComparer.Ordinal);
            bool SameTint(double[] p, double[] q) => (p == null && q == null) || (p != null && q != null && p[0] == q[0] && p[1] == q[1] && p[2] == q[2]);
            foreach (var kv in rq.items)
                if (kv.Value is JObj rj && rj.Get("own_texture") is string tg && rj.Get("own_texture_grey") is bool gb && gb)
                {
                    double w = rj.Get("own_texture_weight") is double dw ? dw : 1.0;
                    if (greyW.TryGetValue(tg, out double w0) && w0 != w) throw new UxException("part look: " + tg + " is drawn at two --part-own weights");
                    grey.Add(tg); greyW[tg] = w;
                    // --part-own ...*R,G,B (issue #66): the grey mean x a colour, the same for every material that uses the texture
                    double[] tn = rj.Get("own_texture_tint") is List<object> tq ? new[] { UxJson.Num(tq[0]), UxJson.Num(tq[1]), UxJson.Num(tq[2]) } : null;
                    if (tintSeen.Contains(tg) && !SameTint(tintOf.TryGetValue(tg, out var t0) ? t0 : null, tn)) throw new UxException("part look: " + tg + " is drawn at two --part-own tints");
                    tintSeen.Add(tg); if (tn != null) tintOf[tg] = tn;
                }
            foreach (var kv in rq.items)
                if (kv.Value is JObj rj && rj.Get("own_texture") is string tg && grey.Contains(tg) && !(rj.Get("own_texture_grey") is bool gb && gb))
                    throw new UxException("part look: " + tg + " is drawn grey for a --part-own row and in colour for " + kv.Key);
            string tl = "UXP_" + shortName + "_PartLight";
            if (!res.assets.Has(tl, "texture")) throw new UxException("part look: no " + tl + " for the own-texture materials");
            (double[] mean, UxImage im) Load(string name)
            {
                string nl = UxCommon.PyLower(name);
                if (!disc.HasExtract(nl, "texture")) throw new UxException("part look: no Untamed texture " + name);
                var a = new UxTexture(disc.ReadExtract(nl, "texture", cancel)).Rgba();
                int n = a.w * a.h; var m = new double[3];
                for (int i = 0; i < n; i++) for (int k = 0; k < 3; k++) m[k] += a.data[a.c * i + k] / 255.0;
                for (int k = 0; k < 3; k++) m[k] /= n;
                return (m, a);
            }
            var sp = new JObj().Set("ALPHABLENDENABLE", 0L).Set("ALPHATESTENABLE", 0L).Set("CULLMODE", 3L);
            var smp = new JObj().Set("ADDRESSU", 1L).Set("ADDRESSV", 1L).Set("ADDRESSW", 3L).Set("MIPFILTER", 2L);
            var distinct = new SortedSet<string>(StringComparer.Ordinal); foreach (var kv in texOf) distinct.Add(kv.Value);
            var loaded = new Dictionary<string, (double[] mean, UxImage im)>(StringComparer.Ordinal);
            foreach (string t in distinct) loaded[t] = Load(t);
            // Untamed's UV for the texture per material (OwnUvOf), then (with a world detail) the texel density it gives, per triangle in its plane
            var uvOf = new Dictionary<string, OwnUv>(StringComparer.Ordinal);
            foreach (var kv in texOf) uvOf[kv.Key] = OwnUvOf(disc, tj, (rq.Get(kv.Key) as JObj)?.Get("source_material") as string ?? kv.Key.Substring(4), kv.Value, cancel);
            foreach (var kv in texOf)
            {   // --part-own ...~SU,SV: the row's UV for a fetch the reader cannot follow, UV0 x the factors
                if (!((rq.Get(kv.Key) as JObj)?.Get("own_texture_uv") is List<object> ou)) continue;
                var u = uvOf[kv.Key]; string was = u.kind;
                u.kind = "scaled"; u.au = UxJson.Num(ou[0]); u.av = UxJson.Num(ou[1]); u.bu = 0; u.bv = 0; u.world = false; u.map = null;
                u.Rec().Set("fetch", "scaled").Set("read_as", was).Set("scale", new List<object> { u.au, u.av }).Set("offset", new List<object> { 0.0, 0.0 }).Set("on", "UV0 (--part-own)");
            }
            OwnPlane(parts, res, texOf, uvOf, readSurface, cancel);
            OwnOnUv1(tj, texOf, uvOf, t => loaded.TryGetValue(t, out var lt) ? lt.im : Load(t).im);
            foreach (var kv in texOf) if (!loaded.ContainsKey(kv.Value)) { loaded[kv.Value] = Load(kv.Value); distinct.Add(kv.Value); }
            // the drawn picture per material: the texture (a colour), or for a control map its shade / flat look (a --part-own grey override wins)
            var baseOf = new Dictionary<string, string>(StringComparer.Ordinal); var shadeOf = new Dictionary<string, UxSpShade>(StringComparer.Ordinal);
            foreach (var kv in texOf)
            {
                var uw = uvOf[kv.Key];
                if (!uw.mask || grey.Contains(kv.Value)) { baseOf[kv.Key] = kv.Value; uw.mask = false; continue; }
                string bk = kv.Value + (uw.shade != null ? "_Shade" + "RGBA"["xyzw".IndexOf(uw.shade.channel)] : "_Flat");
                if (uw.shade != null)
                {
                    if (shadeOf.TryGetValue(bk, out var s0) && s0.k != uw.shade.k) throw new UxException("part look: " + bk + " is drawn at two shade factors");
                    shadeOf[bk] = uw.shade;
                }
                baseOf[kv.Key] = bk;
            }
            var detailOf = new Dictionary<string, (int ru, int rv)>(StringComparer.Ordinal);
            if (detailRgb != null && detailPeriod > 0)
            {
                var gu = new Dictionary<string, List<double>>(StringComparer.Ordinal); var gv = new Dictionary<string, List<double>>(StringComparer.Ordinal);
                foreach (var kv in texOf) if ((uvOf[kv.Key].worldDetail != null || uvOf[kv.Key].mask) && (uvOf[kv.Key].kind == "identity" || uvOf[kv.Key].kind == "scaled")) { gu[kv.Key] = new List<double>(); gv[kv.Key] = new List<double>(); }
                if (gu.Count > 0)
                    foreach (var p in parts)
                    {
                        cancel.ThrowIfCancellationRequested();
                        string name = (string)p.Get("name");
                        List<string> mats;
                        if (!res.lists.TryGet(name, out mats)) { mats = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) mats.Add((string)x); }
                        bool any = false; foreach (string m in mats) if (m != null && gu.ContainsKey(m)) { any = true; break; }
                        if (!any) continue;
                        var groups = UxRmesh.ReadSurface(res.assets.Has(name, "surface") ? res.assets.Get(name, "surface").data : readSurface(name), out _);
                        var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oy = UxJson.Num(org[1]), oz = UxJson.Num(org[2]);
                        var sh = Uv0Shifts(p, mats);
                        for (int gi = 0; gi < groups.Count && gi < mats.Count; gi++)
                        {
                            string mn = mats[gi]; if (mn == null || !gu.ContainsKey(mn)) continue;
                            var g = groups[gi]; var uw = uvOf[mn]; int[] tr = UxRmesh.StripToTris(g.strip);
                            var P = new double[9]; var U = new double[6];
                            for (int q = 0; q + 2 < tr.Length; q += 3)
                            {
                                for (int c = 0; c < 3; c++)
                                {
                                    int o = tr[q + c] * STRIDE;
                                    P[3 * c] = H(g.verts, o) + ox; P[3 * c + 1] = H(g.verts, o + 2) + oy; P[3 * c + 2] = H(g.verts, o + 4) + oz;
                                    var (u, v) = uw.Uv(H(g.verts, o + 20) + sh[gi][0], H(g.verts, o + 22) + sh[gi][1], P[3 * c], P[3 * c + 2]); U[2 * c] = u; U[2 * c + 1] = v;
                                }
                                double e1x = P[3] - P[0], e1y = P[4] - P[1], e1z = P[5] - P[2], e2x = P[6] - P[0], e2y = P[7] - P[1], e2z = P[8] - P[2];
                                double a = e1x * e1x + e1y * e1y + e1z * e1z, b = e1x * e2x + e1y * e2y + e1z * e2z, d = e2x * e2x + e2y * e2y + e2z * e2z, det = a * d - b * b;
                                if (det < 4.0) continue;   // (a triangle of about 1 ft2 or more)
                                double Grad(double d1, double d2) => Math.Sqrt(Math.Max(0, (d * d1 * d1 - 2 * b * d1 * d2 + a * d2 * d2) / det));
                                gu[mn].Add(Grad(U[2] - U[0], U[4] - U[0])); gv[mn].Add(Grad(U[3] - U[1], U[5] - U[1]));
                            }
                        }
                    }
                foreach (var kv in gu)
                {
                    if (kv.Value.Count == 0) continue;
                    double mu = Median(kv.Value), mv = Median(gv[kv.Key]); var im = loaded[texOf[kv.Key]].im;
                    double px = Math.Sqrt(im.w * mu * (im.h * mv));       // texels per ft at Untamed's UV (geometric mean of the two axes)
                    uvOf[kv.Key].Rec().Set("texels_per_ft", UxNp.PyRound(px, 2));
                    if (!(px < DETAIL_PX_FT || uvOf[kv.Key].mask) || !(mu > 0) || !(mv > 0)) continue;
                    int ru = (int)Math.Max(1, Math.Min(DETAIL_MAX_REPEAT, Math.Round(1.0 / mu / detailPeriod))), rv = (int)Math.Max(1, Math.Min(DETAIL_MAX_REPEAT, Math.Round(1.0 / mv / detailPeriod)));
                    detailOf[kv.Key] = (ru, rv);
                }
            }
            // the variants: a texture without the detail keeps its names (UXP_<short>_Own_<t>); with it, one per repeat (.._D<ru>x<rv>)
            string VariantOf(string m) => detailOf.TryGetValue(m, out var dd) ? baseOf[m] + "_D" + dd.ru.ToString(CultureInfo.InvariantCulture) + "x" + dd.rv.ToString(CultureInfo.InvariantCulture) : baseOf[m];
            var variants = new SortedDictionary<string, (string tex, int ru, int rv)>(StringComparer.Ordinal);
            foreach (var kv in texOf) { var dd = detailOf.TryGetValue(kv.Key, out var x) ? x : (0, 0); variants[VariantOf(kv.Key)] = (baseOf[kv.Key], dd.Item1, dd.Item2); }
            var bases = new SortedSet<string>(StringComparer.Ordinal); var texOfBase = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in texOf) { bases.Add(baseOf[kv.Key]); texOfBase[baseOf[kv.Key]] = kv.Value; }
            byte[] dStruct = detailOf.Count > 0 ? DetailTexture(detailRgb, detailW * detailH).rgb : null;
            var lightOf = OwnLightMeans(parts, res, texOf, baseOf, lightRgb, lf, readSurface, cancel);
            var matOfVar = new Dictionary<string, string>(StringComparer.Ordinal); var per = new JObj();
            var d8Of = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string t in bases)
            {
                cancel.ThrowIfCancellationRequested();
                var (mean, a) = loaded[texOfBase[t]];
                int n = a.w * a.h; var d8 = new byte[3 * n]; long clip = 0;
                var f = new double[3]; for (int k = 0; k < 3; k++) f[k] = M_GREY / Math.Max(mean[k], 1e-6);
                bool gr = grey.Contains(t), ctl = t != texOfBase[t];
                if (ctl)
                {   // a control map: its shade (1 + k x the channel) at the grey mean, or flat; grey
                    shadeOf.TryGetValue(t, out var sh);
                    var sv = new double[n]; double sm = 0; int ci = sh == null ? 0 : "xyzw".IndexOf(sh.channel);
                    for (int i = 0; i < n; i++) { sv[i] = sh == null ? 1.0 : 1.0 + sh.k * (ci < a.c ? a.data[a.c * i + ci] : 255) / 255.0; sm += sv[i]; }
                    sm /= n;
                    for (int i = 0; i < n; i++)
                    {
                        double d = M_GREY * sv[i] / Math.Max(sm, 1e-6);
                        if (d > 1.0) clip++;
                        byte b8 = U8(d * 255 + 0.5); d8[3 * i] = b8; d8[3 * i + 1] = b8; d8[3 * i + 2] = b8;
                    }
                }
                else if (gr)
                {   // --part-own: the luminance at the grey mean, the same in the three channels
                    double lm = 0.299 * mean[0] + 0.587 * mean[1] + 0.114 * mean[2], fg = M_GREY / Math.Max(lm, 1e-6), gw = greyW[t];
                    for (int i = 0; i < n; i++)
                    {
                        double d = (1 - gw) * M_GREY + gw * ((0.299 * a.data[a.c * i] + 0.587 * a.data[a.c * i + 1] + 0.114 * a.data[a.c * i + 2]) / 255.0 * fg);
                        if (tintOf.TryGetValue(t, out double[] tc))
                        {
                            if (d * Math.Max(tc[0], Math.Max(tc[1], tc[2])) > 1.0) clip++;
                            for (int k = 0; k < 3; k++) d8[3 * i + k] = U8(d * tc[k] * 255 + 0.5);
                            continue;
                        }
                        if (d > 1.0) clip++;
                        byte b8 = U8(d * 255 + 0.5); d8[3 * i] = b8; d8[3 * i + 1] = b8; d8[3 * i + 2] = b8;
                    }
                }
                else
                {
                    if (lightOf.TryGetValue(t, out double[] lm3))
                    {   // a colour texture keeps its own hue (OwnLightMeans): scaled by one factor to the grey mean, then divided by the light's own
                        // hue where it is drawn, so that light x texture is the texture's colour at the light's brightness
                        double tl0 = 0.299 * mean[0] + 0.587 * mean[1] + 0.114 * mean[2], ll = 0.299 * lm3[0] + 0.587 * lm3[1] + 0.114 * lm3[2];
                        for (int k = 0; k < 3; k++) f[k] = M_GREY / Math.Max(tl0, 1e-6) * ll / Math.Max(lm3[k], 1e-6);
                    }
                    bool hue = lightOf.ContainsKey(t);
                    for (int i = 0; i < n; i++)
                    {
                        double d0 = a.data[a.c * i] / 255.0 * f[0], d1 = a.data[a.c * i + 1] / 255.0 * f[1], d2 = a.data[a.c * i + 2] / 255.0 * f[2], dm = Math.Max(d0, Math.Max(d1, d2));
                        if (dm > 1.0) clip++;
                        // own hue: a texel over 1 is scaled down whole (its hue kept: kp_roadleafy's orange leaves stayed yellow when each channel clipped alone)
                        double q = hue && dm > 1.0 ? 1.0 / dm : 1.0;
                        d8[3 * i] = U8(d0 * q * 255 + 0.5); d8[3 * i + 1] = U8(d1 * q * 255 + 0.5); d8[3 * i + 2] = U8(d2 * q * 255 + 0.5);
                    }
                }
                string paint = UxAuthored.PaintTexture(disc.lv, texOfBase[t]);
                if (paint != null && paint.StartsWith("checker:", StringComparison.Ordinal))
                {   // an authored row (UxAuthored.Row.paintTextures): a painted checkerboard on Untamed's UV0 instead of the source texture (a flat
                    // white the grey scaling would turn into the surface's own grey): white squares 2 x the light map, black ones 0.08 x
                    var cr = paint.Substring(8).Split('x'); int nu = int.Parse(cr[0]), nv = int.Parse(cr[1]);
                    for (int yy = 0; yy < a.h; yy++)
                        for (int xx = 0; xx < a.w; xx++)
                        {
                            bool white = (((xx * nu) / a.w) + ((yy * nv) / a.h)) % 2 == 0;
                            byte v8 = white ? (byte)255 : (byte)10; int i = yy * a.w + xx;
                            d8[3 * i] = v8; d8[3 * i + 1] = v8; d8[3 * i + 2] = v8;
                        }
                    clip = 0;
                }
                d8Of[t] = d8;
                per.Set(t, new JObj().Set("material", "UXP_" + shortName + "_Own_" + t).Set("texture", "UXP_" + shortName + "_OwnTex_" + t).Set("size", new List<object> { (long)a.w, (long)a.h }).Set("source_mean", R4(mean))
                    .Set("clipped_frac", UxNp.PyRound((double)clip / n, 4)).Set("groups", 0L).Set("tris", 0L));
                if (ctl)
                {
                    var pc = ((JObj)per.Get(t)).Set("control_map", texOfBase[t]);
                    if (shadeOf.TryGetValue(t, out var sh)) pc.Set("shade", new JObj().Set("channel", sh.channel.ToString()).Set("k", UxNp.PyRound(sh.k, 5)).Set("pc", (long)sh.pc));
                    else pc.Set("flat", true);
                }
                if (gr) ((JObj)per.Get(t)).Set("grey", true).Set("weight", greyW[t]);
                if (!gr && !ctl && lightOf.TryGetValue(t, out double[] lmr)) ((JObj)per.Get(t)).Set("own_hue", new JObj().Set("light_mean", R4(lmr)));
                if (gr && tintOf.TryGetValue(t, out double[] tr3)) ((JObj)per.Get(t)).Set("tint", new List<object> { tr3[0], tr3[1], tr3[2] });
                if (paint != null) ((JObj)per.Get(t)).Set("painted", paint + " (UxAuthored.Row.paintTextures)");
            }
            foreach (var kv in variants)
            {
                string t = kv.Value.tex, vk = kv.Key; var a = loaded[texOfBase[t]].im;
                string tr = "UXP_" + shortName + "_OwnTex_" + vk, mn = "UXP_" + shortName + "_Own_" + vk;
                if (kv.Value.ru == 0)
                    res.assets.Set(tr, "texture", UxBase.TexBc(new UxImage(d8Of[t], a.h, a.w, 3), false), "ux_partlook", "Untamed " + t + (grey.Contains(t) ? " (luminance)" : "") + (t != texOfBase[t] ? " (control map)" : "") + " at grey mean " + UxImaging.PyFixed(M_GREY, 2));
                else
                {
                    var (cimg, cclip) = OwnDetail(d8Of[t], a.w, a.h, dStruct, detailW, detailH, kv.Value.ru, kv.Value.rv);
                    res.assets.Set(tr, "texture", UxBase.TexBc(cimg, false), "ux_partlook", "Untamed " + t + (grey.Contains(t) ? " (luminance)" : "") + (t != texOfBase[t] ? " (control map)" : "") + " at grey mean " + UxImaging.PyFixed(M_GREY, 2) +
                        " x the dirt's detail layer " + kv.Value.ru + " x " + kv.Value.rv + " times");
                    var pt = (JObj)per.Get(t); if (!(pt.Get("detail_variants") is JObj dvs)) { dvs = new JObj(); pt.Set("detail_variants", dvs); }
                    dvs.Set(vk, new JObj().Set("material", mn).Set("texture", tr).Set("size", new List<object> { (long)cimg.w, (long)cimg.h })
                        .Set("detail_repeat", new List<object> { (long)kv.Value.ru, (long)kv.Value.rv }).Set("clipped_frac", UxNp.PyRound(cclip, 4)).Set("groups", 0L).Set("tris", 0L));
                }
                res.assets.Set(mn, "material", UxMaterials.BuildMaterial(stock, "Template_Diffuse_AO", new[] { tl, tr }, sp, new List<JObj> { smp, smp }), "ux_partlook",
                    "Template_Diffuse_AO [" + tl + ", " + tr + "]");
                matOfVar[vk] = mn;
            }
            double LS = lf.side; long nParts = 0;
            foreach (var p in parts)
            {
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                List<string> mats;
                if (!res.lists.TryGet(name, out mats)) { mats = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) mats.Add((string)x); }
                bool any = false; foreach (string m in mats) if (m != null && texOf.Has(m)) { any = true; break; }
                if (!any) continue;
                var groups = UxRmesh.ReadSurface(res.assets.Has(name, "surface") ? res.assets.Get(name, "surface").data : readSurface(name), out byte[] tail);
                var md = UxRmesh.ReadModel(res.assets.Has(name, "model") ? res.assets.Get(name, "model").data : readModel(name));
                if (groups.Count != mats.Count) throw new UxException(name + ": " + groups.Count + " groups, " + mats.Count + " materials");
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oz = UxJson.Num(org[2]);
                var outG = new List<UxSurfaceGroup>(); var outM = new List<string>(); var sh = Uv0Shifts(p, mats);
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var g = groups[gi]; string mn = mats[gi];
                    if (mn == null || !texOf.TryGet(mn, out string t)) { outG.Add(g); outM.Add(mn); continue; }
                    var v = (byte[])g.verts.Clone(); int nv = v.Length / STRIDE;
                    var uw = uvOf[mn];
                    if (uw.Moves)
                    {   // Untamed's own UV for the texture, shifted by the group's whole tiles
                        var U = new double[2 * nv]; double fu = double.PositiveInfinity, fv = double.PositiveInfinity;
                        for (int i = 0; i < nv; i++)
                        {
                            int o = i * STRIDE;
                            var (u, w) = uw.Uv(H(v, o + 20) + sh[gi][0], H(v, o + 22) + sh[gi][1], H(v, o) + ox, H(v, o + 4) + oz);
                            U[2 * i] = u; U[2 * i + 1] = w; fu = Math.Min(fu, u); fv = Math.Min(fv, w);
                        }
                        fu = Math.Floor(fu); fv = Math.Floor(fv);
                        for (int i = 0; i < nv; i++) { UxBin.PutU16(v, i * STRIDE + 20, UxNp.DoubleToHalf(U[2 * i] - fu)); UxBin.PutU16(v, i * STRIDE + 22, UxNp.DoubleToHalf(U[2 * i + 1] - fv)); }
                    }
                    for (int i = 0; i < nv; i++)
                    {
                        int o = i * STRIDE;
                        double x = H(v, o) + ox - lf.cx, z = H(v, o + 4) + oz - lf.cz;
                        UxBin.PutU16(v, o + 24, UxNp.DoubleToHalf((x + LS / 2) / LS)); UxBin.PutU16(v, o + 26, UxNp.DoubleToHalf((LS / 2 - z) / LS));
                    }
                    string vk = VariantOf(mn);
                    outG.Add(new UxSurfaceGroup(g.strip, v, g.rec)); outM.Add(matOfVar[vk]);
                    long k = UxRmesh.StripToTris(g.strip).Length / 3;
                    var pm = (JObj)per.Get(baseOf[mn]);
                    if (vk == baseOf[mn]) { pm.Set("groups", (long)pm.Get("groups") + 1); pm.Set("tris", (long)pm.Get("tris") + k); }
                    else { var pv = (JObj)((JObj)pm.Get("detail_variants")).Get(vk); pv.Set("groups", (long)pv.Get("groups") + 1); pv.Set("tris", (long)pv.Get("tris") + k); }
                }
                var nm = new UxPcModel(md.name, outM, md.radius, md.center, md.extents, null, md.draw_distance, md.matrix);
                res.assets.Set(name, "surface", UxRmesh.WriteSurface(outG, tail), "ux_partlook", "part-look: own-texture ground groups on the light map");
                res.assets.Set(name, "model", UxRmesh.WriteModel(nm), "ux_partlook", "part-look own-texture material list");
                res.lists[name] = outM;
                nParts++;
            }
            // a texture whose every material takes a detail variant has no plain material and texture (variants holds only the drawn ones)
            foreach (string t in bases) if (!variants.ContainsKey(t)) ((JObj)per.Get(t)).Set("material", null).Set("texture", null);
            var mrec = new JObj(); foreach (var kv in texOf) mrec.Set(kv.Key, kv.Value);
            var urec = new JObj();
            foreach (var kv in texOf)
            {
                var uw = uvOf[kv.Key]; if (uw.rec == null) continue;
                if (detailOf.TryGetValue(kv.Key, out var dd)) uw.rec.Set("detail", new JObj().Set("variant", VariantOf(kv.Key)).Set("repeat", new List<object> { (long)dd.ru, (long)dd.rv }));
                urec.Set(kv.Key, uw.rec);
            }
            var orec = new JObj().Set("materials", mrec).Set("per_texture", per).Set("parts", nParts).Set("light", tl).Set("grey_mean", M_GREY);
            if (urec.items.Count > 0) orec.Set("untamed_uv", urec);
            res.record.Set("own_textures", orec);
            int nCtl = 0; foreach (var kv in texOf) if (uvOf[kv.Key].mask) nCtl++;
            log?.Invoke("part look: " + texOf.Count + " ground materials on " + distinct.Count + " textures of their own, " + nParts + " parts" +
                (detailOf.Count > 0 ? ", " + detailOf.Count + " with the dirt's detail" : "") + (nCtl > 0 ? ", " + nCtl + " on a control map (shade / flat)" : ""));
        }

        /// The own texture's composite with the dirt's detail (OwnTextures): own (w x h, grey-mean RGB) resampled to the composite size (a power
        /// of two per axis: at least the own size and ru (rv) detail tiles at the detail's size, at most DETAIL_MAX_SIZE) x the detail structure
        /// / M_GREY tiled ru x rv times; bilinear, wrapping. Returns the image and its clipped fraction.
        static (UxImage img, double clip) OwnDetail(byte[] own, int w, int h, byte[] det, int dw, int dh, int ru, int rv)
        {
            int P2(int x) { int p = 1; while (p < x) p <<= 1; return p; }
            int W = Math.Min(DETAIL_MAX_SIZE, P2(Math.Max(w, ru * dw))), Hh = Math.Min(DETAIL_MAX_SIZE, P2(Math.Max(h, rv * dh)));
            var o = new byte[W * Hh * 3]; long clip = 0;
            double Bil(byte[] src, int sw, int sh, double x, double y, int k)
            {   // texel centres at i + 0.5, wrapping
                x -= 0.5; y -= 0.5; int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); double fx = x - x0, fy = y - y0;
                int X0 = ((x0 % sw) + sw) % sw, X1 = (X0 + 1) % sw, Y0 = ((y0 % sh) + sh) % sh, Y1 = (Y0 + 1) % sh;
                double a = src[3 * (Y0 * sw + X0) + k], b = src[3 * (Y0 * sw + X1) + k], c = src[3 * (Y1 * sw + X0) + k], d = src[3 * (Y1 * sw + X1) + k];
                return ((a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy) / 255.0;
            }
            for (int y = 0; y < Hh; y++)
                for (int x = 0; x < W; x++)
                {
                    double s = (x + 0.5) / W, t = (y + 0.5) / Hh; bool any = false;
                    for (int k = 0; k < 3; k++)
                    {
                        double v = Bil(own, w, h, s * w, t * h, k) * (Bil(det, dw, dh, s * ru * dw, t * rv * dh, k) / M_GREY);
                        if (v > 1.0) any = true;
                        o[3 * (y * W + x) + k] = U8(v * 255 + 0.5);
                    }
                    if (any) clip++;
                }
            return (new UxImage(o, Hh, W, 3), (double)clip / ((double)W * Hh));
        }

        /// An own-texture material's UV in Untamed (OwnUvOf): kind 'scaled' moves UV0 (Moves); world = on the world map's interpolant.
        sealed class OwnUv
        {
            public string kind, srcMat; public bool world; public double au = 1, av = 1, bu, bv; public double[] map, plane; public string worldDetail; public JObj rec;
            /// mask: the texture is a control map (no fetch takes its R, G and B, one reads a colour channel); shade: its shade factor or null
            public bool mask; public UxSpShade shade;
            /// a control map whose program also reads another texture's colour at an identity UV on an interpolant that is neither the own
            /// texture's nor the world map's (Kittery's KP_Road02: KP_Road01 + KP_RoadMasks01 on UV0, its own texture on UV1): that texture,
            /// or null (OwnTextures, OwnOnUv1)
            public string uv0Colour;
            public bool Moves => kind == "scaled";
            public JObj Rec() => rec ?? (rec = new JObj().Set("fetch", kind).Set("source_material", srcMat));
            public (double u, double v) Uv(double u0, double v0, double x, double z)
            {
                if (!Moves) return (u0, v0);
                var c = world ? map : plane;       // (UV0 that is a plane of the position: evaluated from it, OwnPlane)
                if (c != null) { u0 = (c[0] * x + c[2] * z) + c[4]; v0 = (c[1] * x + c[3] * z) + c[5]; }
                return (au * u0 + bu, av * v0 + bv);
            }
        }
        /// OwnLightMeans (2026-12-01, the owner: Kittery's leafy trails drawn blue-black with bright yellow bands, its asphalt flat brown): a
        /// colour own texture scaled per channel to the grey mean takes the light map's colour in place of its own mean colour and stretches
        /// each channel apart by a different factor (kp_roadleafy, mean 0.22 / 0.18 / 0.13: blue x 3.9 against red x 2.3, so its dark soil turns
        /// blue and its orange leaves clip to yellow; grey asphalt takes the brown of the fields around). Untamed draws these textures in their
        /// own colour (KP_DirtRoad01's program lays KP_RoadLeafy's RGB over the ground by KP_RoadMasks01). So each colour texture is scaled by one
        /// factor to the grey mean and divided by the light map's mean hue under its groups (lum / channel of the mean light at their vertices):
        /// light x texture is then the texture's own colour at the light's brightness. Returns {base texture: the light's mean RGB 0..1 there};
        /// empty without a light map (the textures keep the per-channel rule).
        static Dictionary<string, double[]> OwnLightMeans(IList<JObj> parts, Result res, UxOrdered<string, string> texOf, Dictionary<string, string> baseOf, byte[] light,
            LightFrame lf, Func<string, byte[]> readSurface, CancellationToken cancel)
        {
            var o = new Dictionary<string, double[]>(StringComparer.Ordinal);
            if (light == null || lf == null) return o;
            int n = (int)Math.Round(Math.Sqrt(light.Length / 3.0)); if (3 * n * n != light.Length) return o;
            var sum = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var p in parts)
            {
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                List<string> mats;
                if (!res.lists.TryGet(name, out mats)) { mats = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) mats.Add((string)x); }
                bool any = false; foreach (string m in mats) if (m != null && texOf.Has(m)) { any = true; break; }
                if (!any) continue;
                var groups = UxRmesh.ReadSurface(res.assets.Has(name, "surface") ? res.assets.Get(name, "surface").data : readSurface(name), out _);
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oz = UxJson.Num(org[2]);
                for (int gi = 0; gi < groups.Count && gi < mats.Count; gi++)
                {
                    string m = mats[gi]; if (m == null || !texOf.Has(m) || !baseOf.TryGetValue(m, out string bt)) continue;
                    if (!sum.TryGetValue(bt, out var acc)) sum[bt] = acc = new double[4];
                    var v = groups[gi].verts;
                    for (int q = 0; q < v.Length; q += STRIDE)
                    {
                        double x = H(v, q) + ox - lf.cx, z = H(v, q + 4) + oz - lf.cz;
                        int j = (int)Math.Floor((x + lf.side / 2) / lf.side * n), i = (int)Math.Floor((lf.side / 2 - z) / lf.side * n);
                        if (j < 0 || i < 0 || j >= n || i >= n) continue;
                        for (int k = 0; k < 3; k++) acc[k] += light[3 * (i * n + j) + k] / 255.0;
                        acc[3]++;
                    }
                }
            }
            foreach (var kv in sum) if (kv.Value[3] > 0) o[kv.Key] = new[] { kv.Value[0] / kv.Value[3], kv.Value[1] / kv.Value[3], kv.Value[2] / kv.Value[3] };
            return o;
        }
        /// OwnOnUv1 (2026-12-02, Kittery's KP_Road02, the owner: the town's streets drawn with lane lines ACROSS them, a grid of yellow and
        /// white stripes). KP_Road02's vertex program sends texcoord 0 to the pixel program's r3 and texcoord 1 to r4 (o3 / o4, fetched in
        /// that order); the pixel program reads KP_Road01 and KP_RoadMasks01 on r3 (UV0, as KP_Road01's own material reads that pair on its
        /// only texcoord) and its own KP_Road02 at 2 x r4 (UV1). UV0 is degenerate here (u 0.92 .. 1.0, where KP_RoadMasks01's road weight is
        /// 0.08: KP_Road01's markings never show); the street is KP_Road02's own grey asphalt (its R, lerped in by the vertex colour, 1 on the
        /// streets) at 2 x UV1, a plane of the position (42 x 27 ft a tile, so 21 x 13 ft drawn). The earlier Uv1Colour drew KP_Road01 at UV1
        /// (its lanes run along v, so every street not along z got them crosswise). So a control-map material (OwnUv.mask) with such a second
        /// colour texture (OwnUv.uv0Colour) whose own texture is grey (its R, G and B within GREY_SPREAD of each other at 99 % of its texels:
        /// the one channel read IS the colour) and whose source UV1 is a plane of the position (terrain.json ground.uv_sets_per_material.
        /// <material>.uv1, RMS under UV1_PLANE_RMS, both directions moving; the parts' UV1 of a dirt-role group is the heightfield's grid) is
        /// drawn with its own texture in colour at that plane times the fetch's own scale and offset. Otherwise nothing changes.
        public const double UV1_PLANE_RMS = 1e-3;
        public const int GREY_SPREAD = 12;
        static void OwnOnUv1(JObj tj, UxOrdered<string, string> texOf, Dictionary<string, OwnUv> uvOf, Func<string, UxImage> image)
        {
            var sets = UxJson.Get(tj, "ground", "uv_sets_per_material") as JObj;
            var keys = new List<string>(); foreach (var kv in texOf) keys.Add(kv.Key);
            foreach (string key in keys)
            {
                var uw = uvOf[key]; if (!uw.mask || uw.uv0Colour == null || uw.kind != "scaled" || uw.world) continue;
                var urec = new JObj().Set("uv0_colour", uw.uv0Colour);
                uw.Rec().Set("own_on_uv1", urec);
                var im = image(texOf[key]); long n = (long)im.w * im.h, off = 0;
                for (long i = 0; i < n; i++)
                {
                    int r = im.data[im.c * i], g = im.data[im.c * i + 1], b = im.data[im.c * i + 2];
                    if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > GREY_SPREAD) off++;
                }
                double offShare = n > 0 ? (double)off / n : 1;
                urec.Set("not_grey_share", UxNp.PyRound(offShare, 5));
                if (!(offShare <= 0.01)) { urec.Set("drawn", false).Set("reason", "own texture not grey"); continue; }
                var f = (sets?.Get(uw.srcMat) as JObj)?.Get("uv1") as JObj;
                if (!(f?.Get("coef") is List<object> rows) || rows.Count != 3) { urec.Set("drawn", false).Set("reason", "no source UV1 fit"); continue; }
                var c = new double[6];
                for (int i = 0; i < 3; i++) for (int j = 0; j < 2; j++) c[2 * i + j] = UxJson.Num(((List<object>)rows[i])[j]);
                double rms = UxJson.Num(f.Get("residual"));
                bool planar = rms < UV1_PLANE_RMS && (Math.Abs(c[0]) + Math.Abs(c[2])) > 1e-6 && (Math.Abs(c[1]) + Math.Abs(c[3])) > 1e-6;
                urec.Set("source_uv1_rms", rms).Set("uv1_plane", new List<object> { c[0], c[1], c[2], c[3], c[4], c[5] }).Set("drawn", planar);
                if (!planar) continue;
                var nu = new OwnUv { kind = "scaled", srcMat = uw.srcMat, plane = c, au = uw.au, av = uw.av, bu = uw.bu, bv = uw.bv, rec = uw.rec };
                nu.rec.Set("fetch", "scaled").Set("on", "Untamed's UV1, a plane of the position (evaluated from it)").Set("scale", new List<object> { uw.au, uw.av }).Set("offset", new List<object> { uw.bu, uw.bv });
                uvOf[key] = nu;
            }
        }
        /// OwnPlane: a material whose own texture moves on UV0 (not the world map) and whose UV0 is a plane of the position (x, z) up to FLOAT16
        /// rounding (a least-squares fit over every vertex, RMS residual under the FLOAT16 step at its largest |UV0|) takes the UV0 of that plane
        /// at the vertex position: x 150 of a FLOAT16 UV0 near 4 steps 0.6 tiles (Del Sol's DS_Asphalt02 gravel).
        static void OwnPlane(IList<JObj> parts, Result res, UxOrdered<string, string> texOf, Dictionary<string, OwnUv> uvOf, Func<string, byte[]> readSurface, CancellationToken cancel)
        {
            var acc = new Dictionary<string, List<double>>(StringComparer.Ordinal); var bigOf = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var kv in texOf) if (uvOf[kv.Key].Moves && !uvOf[kv.Key].world) { acc[kv.Key] = new List<double>(); bigOf[kv.Key] = new double[1]; }
            if (acc.Count == 0) return;
            foreach (var p in parts)
            {
                cancel.ThrowIfCancellationRequested();
                string name = (string)p.Get("name");
                List<string> mats;
                if (!res.lists.TryGet(name, out mats)) { mats = new List<string>(); foreach (object x in (List<object>)p.Get("material_list")) mats.Add((string)x); }
                bool any = false; foreach (string m in mats) if (m != null && acc.ContainsKey(m)) { any = true; break; }
                if (!any) continue;
                var groups = UxRmesh.ReadSurface(res.assets.Has(name, "surface") ? res.assets.Get(name, "surface").data : readSurface(name), out _);
                var org = (List<object>)p.Get("origin"); double ox = UxJson.Num(org[0]), oz = UxJson.Num(org[2]);
                var sh = Uv0Shifts(p, mats);
                for (int gi = 0; gi < groups.Count && gi < mats.Count; gi++)
                {
                    if (mats[gi] == null || !acc.TryGetValue(mats[gi], out var l)) continue;
                    var v = groups[gi].verts; var big = bigOf[mats[gi]];
                    for (int o = 0; o < v.Length; o += STRIDE)
                    {
                        double u = H(v, o + 20), w = H(v, o + 22);
                        big[0] = Math.Max(big[0], Math.Max(Math.Abs(u), Math.Abs(w)));      // (the stored FLOAT16 value, before its group's whole-tile shift)
                        l.Add(H(v, o) + ox); l.Add(H(v, o + 4) + oz); l.Add(u + sh[gi][0]); l.Add(w + sh[gi][1]);
                    }
                }
            }
            foreach (var kv in acc)
            {
                var l = kv.Value; int n = l.Count / 4; if (n < 3) continue;
                double mx = 0, mz = 0; for (int i = 0; i < n; i++) { mx += l[4 * i]; mz += l[4 * i + 1]; }
                mx /= n; mz /= n;
                double sxx = 0, sxz = 0, szz = 0, big = bigOf[kv.Key][0]; var sxu = new double[2]; var szu = new double[2]; var su = new double[2];
                for (int i = 0; i < n; i++)
                {
                    double x = l[4 * i] - mx, z = l[4 * i + 1] - mz;
                    sxx += x * x; sxz += x * z; szz += z * z;
                    for (int k = 0; k < 2; k++) { double u = l[4 * i + 2 + k]; sxu[k] += x * u; szu[k] += z * u; su[k] += u; }
                }
                double det = sxx * szz - sxz * sxz; if (!(det > 0)) continue;
                var c = new double[6]; var rms = new double[2];
                for (int k = 0; k < 2; k++)
                {
                    double a = (szz * sxu[k] - sxz * szu[k]) / det, b = (sxx * szu[k] - sxz * sxu[k]) / det, c0 = su[k] / n;
                    c[k] = a; c[2 + k] = b; c[4 + k] = c0 - a * mx - b * mz;
                    double e2 = 0; for (int i = 0; i < n; i++) { double r = l[4 * i + 2 + k] - ((a * l[4 * i] + b * l[4 * i + 1]) + c[4 + k]); e2 += r * r; }
                    rms[k] = Math.Sqrt(e2 / n);
                }
                double step = big > 0 ? Math.Pow(2, Math.Floor(Math.Log(Math.Max(big, 6.103515625e-05), 2)) - 10) : 0;      // the FLOAT16 spacing at |UV0| max
                var uw = uvOf[kv.Key];
                uw.Rec().Set("uv0_plane_rms", new List<object> { UxNp.PyRound(rms[0], 6), UxNp.PyRound(rms[1], 6) }).Set("uv0_float16_step", step);
                if (rms[0] < step && rms[1] < step) { uw.plane = c; uw.rec.Set("on", "UV0, a plane of the position (evaluated from it)"); }
            }
        }
        /// Uv0Shifts(part, material list): per group the whole tiles the terrain stage took off its UV0 (terrain.json groups 'uv0_shift', FLOAT16),
        /// matched by material and order (the part look keeps an own-texture material's groups whole and in order); {0, 0} for the others. A
        /// scale that is not a whole number (x 0.75) needs the true UV0, or the groups would not meet.
        static double[][] Uv0Shifts(JObj part, List<string> mats)
        {
            var o = new double[mats.Count][]; var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var src = new List<JObj>(); if (part.Get("groups") is List<object> gl) foreach (object x in gl) src.Add((JObj)x);
            for (int gi = 0; gi < mats.Count; gi++)
            {
                o[gi] = new double[2]; string m = mats[gi]; if (m == null) continue;
                int k = seen.TryGetValue(m, out int kk) ? kk : 0; seen[m] = k + 1;
                foreach (var g in src)
                {
                    if (g.Get("material") as string != m) continue;
                    if (k-- > 0) continue;
                    if (g.Get("uv0_shift") is List<object> s2) { o[gi][0] = UxJson.Num(s2[0]); o[gi][1] = UxJson.Num(s2[1]); }
                    break;
                }
            }
            return o;
        }
        static double Median(List<double> l) { var a = l.ToArray(); Array.Sort(a); int n = a.Length; return n % 2 == 1 ? a[n / 2] : 0.5 * (a[n / 2 - 1] + a[n / 2]); }
        static string Reg(string v) { int d = v.IndexOf('.'); return d < 0 ? v : v.Substring(0, d); }

        /// OwnUvOf(source material, own texture): how the Untamed pixel program of the material's first pass fetches the texture (FetchUv):
        /// 'identity', 'scaled' (u = a_u r.x + b_u, v = a_v r.y + b_v on one interpolant r; a swizzled or two-register form counts as
        /// 'complex'), 'complex', 'never' or 'none' (no readable program); world = the interpolant is the world map's (the register of an
        /// identity fetch of a texture terrain.json texture_maps calls a world 'base' or 'mask' map; map = its uv_maps coefficients);
        /// worldDetail = a texture (not a normal map) the program fetches on the world map at >= DETAIL_WORLD_SCALE tiles.
        static OwnUv OwnUvOf(UxDiscLevel disc, JObj tj, string srcMat, string tex, CancellationToken cancel)
        {
            var o = new OwnUv { kind = "none", srcMat = srcMat };
            UxMatPass p0 = null; UxShaderInfo info = null;
            try
            {
                var m = UxMat.ReadMaterial(disc.ReadExtractFile("material/" + srcMat + ".material", cancel));
                if (m.passes.Count > 0) p0 = m.passes[0];
                var a = p0 != null && !string.IsNullOrEmpty(p0.ps) ? disc.AssetOfFile("shader/" + p0.ps + ".shader") : null;
                if (a != null) info = UxShaderProg.ShaderInfo(disc.Read(a, cancel), p0.ps_entry);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { info = null; }
            if (info == null) { o.Rec(); return o; }
            int own = -1; for (int i = 0; i < p0.textures.Count; i++) if (UxCommon.PyLower(p0.textures[i].Key) == tex) { own = i; break; }
            if (own < 0) { o.Rec(); return o; }
            var fs = new List<UxSpFetchUv>(); for (int i = 0; i < p0.textures.Count; i++) fs.Add(UxShaderProg.FetchUv(info, i));
            var f = fs[own];
            o.kind = f.kind ?? "never";
            string fch = UxShaderProg.FetchedChannels(info, own);
            if (!UxShaderProg.FetchesColour(info, own) && fch.IndexOfAny(new[] { 'x', 'y', 'z' }) >= 0)
            {
                o.mask = true; o.shade = UxShaderProg.ShadeFactor(info, own);
                o.Rec().Set("control_map", fch);
            }
            string reg = null;
            if (f.kind == "scaled")
            {
                if (f.terms == null || f.terms.Count != 2 || !f.terms[0].v.EndsWith(".x", StringComparison.Ordinal) || !f.terms[1].v.EndsWith(".y", StringComparison.Ordinal) || Reg(f.terms[0].v) != Reg(f.terms[1].v))
                    o.kind = "complex";
                else { reg = Reg(f.terms[0].v); o.au = f.terms[0].a; o.bu = f.terms[0].b; o.av = f.terms[1].a; o.bv = f.terms[1].b; }
            }
            // the world map's interpolant
            var tm = UxJson.Get(tj, "ground", "texture_maps") as JObj; var maps = new Dictionary<string, double[]>(StringComparer.Ordinal);
            if (UxJson.Get(tj, "ground", "uv_maps") is List<object> ul)
                foreach (object mo in ul)
                {
                    var mj = (JObj)mo; var rows = (List<object>)mj.Get("coef"); var c = new double[6];
                    for (int i = 0; i < 3; i++) for (int j = 0; j < 2; j++) c[2 * i + j] = UxJson.Num(((List<object>)rows[i])[j]);
                    maps[(string)mj.Get("id")] = c;
                }
            string wreg = null, wtex = null; double[] wmap = null;
            foreach (string want in new[] { "base", "mask" })       // (a colour map first: Clearwater's chalk pit fetches its mask CW_TestMasque on UV0)
                for (int i = 0; i < fs.Count && wreg == null; i++)
                {
                    if (fs[i].kind != "identity" || fs[i].terms == null || fs[i].terms.Count == 0) continue;
                    var r = tm?.Get(UxCommon.PyLower(p0.textures[i].Key)) as JObj;
                    if (r?.Get("role") as string != want || !(r.Get("map") is string mid) || !maps.TryGetValue(mid, out var c)) continue;
                    wreg = Reg(fs[i].terms[0].v); wmap = c; wtex = p0.textures[i].Key;
                }
            if (wreg != null)
                for (int i = 0; i < fs.Count; i++)
                {
                    if (i == own || fs[i].kind != "scaled" || fs[i].terms == null || fs[i].terms.Count == 0) continue;
                    string dl = UxCommon.PyLower(p0.textures[i].Key);
                    if (dl.Contains("norm") || dl.EndsWith("_n", StringComparison.Ordinal)) continue;      // (a colour detail, not a normal map)
                    bool on = true; foreach (var tt in fs[i].terms) if (Reg(tt.v) != wreg || !(Math.Abs(tt.a) >= DETAIL_WORLD_SCALE)) on = false;
                    if (on) { o.worldDetail = p0.textures[i].Key; break; }
                }
            if (o.mask)
            {   // the colour of a control map's material: the one texture other than the own fetched whole (RGB) at an identity UV off the
                // own texture's interpolant and the world map's (UV0 by the vertex program's texcoord order: OwnOnUv1 draws the own texture on UV1)
                string oreg = f.terms != null && f.terms.Count > 0 ? Reg(f.terms[0].v) : null; var cands = new List<string>();
                for (int i = 0; i < fs.Count; i++)
                {
                    if (i == own || fs[i].kind != "identity" || fs[i].terms == null || fs[i].terms.Count == 0 || !UxShaderProg.FetchesColour(info, i)) continue;
                    string r = Reg(fs[i].terms[0].v), dl = UxCommon.PyLower(p0.textures[i].Key);
                    if (r == oreg || r == wreg || dl.Contains("norm") || dl.EndsWith("_n", StringComparison.Ordinal)) continue;
                    if (!cands.Contains(p0.textures[i].Key)) cands.Add(p0.textures[i].Key);
                }
                if (cands.Count == 1) o.uv0Colour = cands[0];
            }
            o.world = o.kind == "scaled" && wreg != null && reg == wreg;
            if (o.world) o.map = wmap;
            if (o.kind != "identity") o.Rec();
            if (o.Moves) o.rec.Set("scale", new List<object> { o.au, o.av }).Set("offset", new List<object> { o.bu, o.bv }).Set("on", o.world ? "the world map (" + wtex + ")" : "UV0");
            if (o.worldDetail != null) o.Rec().Set("untamed_detail", o.worldDetail);
            return o;
        }

        /// part_rock_blend(roles, chans, rq, dl) (--part-look hf-blend, DESIGN 24.63): {rock material: its diffuse RGB (the build's converted
        /// texture, material_requests 'textures'[0], decoded / 255)} for every colour-map rock material with a weight byte, and the gain = the
        /// luminance of the Untamed rock texture over the Untamed off-track detail texture (--ground-detail untamed's layer B source; each a mean
        /// colour, rows added in order, @ LUM: the ddot chain), 1 without --ground-detail untamed.
        public static RockBlend PartRockBlend(UxDiscLevel disc, UxSources sources, UxOrdered<string, string> roles, UxOrdered<string, int?> chans, JObj rq, string bSrc,
            Action<string> log, CancellationToken cancel = default)
        {
            double SrcLum(string name)
            {
                string nl = UxCommon.PyLower(name);
                if (!disc.HasExtract(nl, "texture")) throw new UxException("--part-look hf-blend: no Untamed texture " + name);
                var a = new UxTexture(disc.ReadExtract(nl, "texture", cancel)).Rgba();
                int n = a.w * a.h; double s0 = 0, s1 = 0, s2 = 0;
                for (int i = 0; i < n; i++) { s0 += a.data[a.c * i] / 255.0; s1 += a.data[a.c * i + 1] / 255.0; s2 += a.data[a.c * i + 2] / 255.0; }
                return UxNp.Dot(new[] { s0 / n, s1 / n, s2 / n }, new[] { 0.299, 0.587, 0.114 });
            }
            var rb = new RockBlend();
            var src = new UxOrdered<string, string>(StringComparer.Ordinal);
            var names = new List<string>(); foreach (var kv in roles) if (kv.Value == "rock_map" && chans.TryGet(kv.Key, out var ch) && ch.HasValue) names.Add(kv.Key);
            names.Sort(string.CompareOrdinal);
            foreach (string m in names)
            {
                string t = null;
                if ((rq.Get(m) as JObj)?.Get("textures") is List<object> tl && tl.Count > 0) t = tl[0] as string;
                if (string.IsNullOrEmpty(t)) throw new UxException("--part-look hf-blend: " + m + " has no diffuse texture");
                var im = UxDirtLook.Decode(sources.Read((t, "texture")));
                var rgb = new double[im.w * im.h * 3];
                for (int i = 0; i < im.w * im.h; i++) for (int c = 0; c < 3; c++) rgb[3 * i + c] = im.data[im.c * i + c] / 255.0;
                rb.textures[m] = (rgb, im.w, im.h);
                src[m] = t;
            }
            string first = names.Count > 0 ? names[0] : null;
            rb.gain = first != null && bSrc != null ? SrcLum(src[first]) / SrcLum(bSrc) : 1.0;
            var parts = new List<string>(); foreach (var kv in src) parts.Add("'" + kv.Key + "': '" + kv.Value + "'");
            log?.Invoke("part look hf-blend: rock textures {" + string.Join(", ", parts) + "}, gain " + UxImaging.PyFixed(rb.gain, 4) + " (" +
                (first != null && bSrc != null ? "Untamed " + src[first] + " / " + bSrc : "no --ground-detail untamed") + ")");
            var distinct = new HashSet<string>(StringComparer.Ordinal); foreach (var kv in src) distinct.Add(kv.Value);
            if (distinct.Count > 1)
            {   // several rock textures (a freestyle world): a gain per material (sorted)
                rb.gains = new UxOrdered<string, double>(StringComparer.Ordinal);
                double? bl = null;
                foreach (string m in names) { if (bSrc != null && bl == null) bl = SrcLum(bSrc); rb.gains[m] = bSrc != null ? SrcLum(src[m]) / bl.Value : 1.0; }
                var gl = new List<string>(); foreach (var kv in rb.gains) gl.Add("'" + kv.Key + "': " + UxRaceNum.PyRepr(UxNp.PyRound(kv.Value, 4)));
                log?.Invoke("part look hf-blend: per-material gains {" + string.Join(", ", gl) + "}");
            }
            return rb;
        }
    }
}
