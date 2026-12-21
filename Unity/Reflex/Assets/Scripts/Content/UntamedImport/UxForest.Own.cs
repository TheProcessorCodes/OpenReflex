// MX vs ATV Untamed converter, assembly parts: Untamed's own plants on a free ride world (--forest-species stock on a free ride world).
// The stock species (UxForest.Species.cs) draw every Untamed type with the closest stock Reflex SpeedTree type: Copper Valley's yucca as
// PX_Laguna's aloe, its ocotillo as NAT_Renne's creosote, Del Sol's saguaros as FR_Gibson's ... Their atlases and frond textures are dark
// (the owner's comparison at the Copper Valley spawn, 2026-12-01: plant brightness 13 - 26 in Reflex against 90 - 120 in Untamed) and they
// are other plants. Untamed's types whose every LOD is a plain mesh (no SpeedTree leaf cards: the cacti, yuccas, ocotillo, grasses,
// ferns, palms, conifers, the dead trees) are drawn here with their own geometry, texture and billboard instead:
//   - a tree asset (EERT v1, ReflexForest.ParseTree / core build_tree.c) whose frond block holds Untamed's mesh LODs, one LOD record per
//     Untamed mesh LOD (the billboard / placeholder LODs dropped), FLOAT16_4 position / uv / normal / tangent as the stock trees, strips of
//     triangles joined by degenerates (as the Alive converter), a Surfaces node naming each surface's material (the client's multi-material
//     trees);
//   - per Untamed forest material (frstmtl: one texture) a material made from the stock frond material PX_LA_B_Aloe (Template_Eco_Frond,
//     its states: alpha test, two-sided fronds) with the converted Untamed texture (DXT5, colour under the alpha test filled);
//   - a billboard row rendered from the LOD-0 mesh (OWN_FRAMES frames around the plant, the frame convention of ReflexTreeBillboard:
//     frame i is seen with the camera's forward at azimuth 2 pi i / count in the tree's own frame), repacked into the forest's atlas by
//     SpeciesFinish like the stock rows.
// The placement is not touched: PlaceV2 runs with the stand-in types as before, and a converted type is a copy of the stand-in's Type
// node (its trunk / crown collision, audio and shadow) whose geometry is pre-scaled by 1 / the trees' height ratio (T[7]), so every
// tree keeps its position, rotation and scale floats and therefore its collision, byte for byte; what it draws is Untamed's plant at
// Untamed's own scale (T[6]). One converted type per (Untamed type, stand-in type) pair (near-course conifers are retyped to
// NEAR_TYPE by PlaceV2 and get their own pair); trees whose T[7] differs from the pair's (the trunk cap) draw scaled by the ratio, as
// the stand-in did. The forest keeps at most MAX_TYPES types (the client's 60 billboard constant registers): the smallest pairs stay
// stock when a world would exceed it.
// Only free ride worlds (UxCommon.IsFrWorld): the nationals keep their stock species, byte for byte.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxForest
    {
        public const int OWN_FRAMES = 8, OWN_FRAME_PX = 512, MAX_TYPES = 20;
        /// The stock frond material and shader every converted material is made from (stock-lib-trees: PX_Laguna's aloe).
        public const string OWN_TEMPLATE_MATERIAL = "PX_LA_B_Aloe", OWN_TEMPLATE_TREE = "PX_LA_B_Aloe", OWN_SHADER = "Template_Eco_Frond";
        /// The farthest the 3D plant is drawn (ft, at draw distance ORIGINAL; HIGH / ULTRA reach 1.7 / 2.5 times as far); billboards beyond.
        public const double OWN_FAR_FT = 600.0, OWN_NEAR_FT = 1.0;

        /// The converted types of one build: the Type nodes (appended to TreeTypes), their billboard rows, their assets and the record.
        internal sealed class OwnResult
        {
            public readonly Dictionary<string, (UxImage d, UxImage n)> atlas = new Dictionary<string, (UxImage, UxImage)>(StringComparer.Ordinal);
            public readonly UxAssetMap assets = new UxAssetMap();
            public JObj rec = new JObj();
        }

        sealed class OwnSurf { public string surface, material; public int index; }
        sealed class OwnLod { public double dist; public List<OwnSurf> surfs = new List<OwnSurf>(); }
        sealed class OwnMesh { public float[] pos, nrm, tan, uv; public int[] tris; public string material; }

        static bool OwnIsBillboard(OwnSurf s)
        {
            string a = UxCommon.PyLower(s.surface), m = UxCommon.PyLower(s.material);
            return a.Contains("_bb") || a.EndsWith("bb", StringComparison.Ordinal) || a.Contains("billboard") || m.EndsWith("bb", StringComparison.Ordinal) || m.EndsWith("_2d", StringComparison.Ordinal);
        }

        /// The mesh LODs of an Untamed forest Type (null: the type has leaf cards, or no mesh LOD): its LODs in order up to the first billboard
        /// LOD or the placeholder bush (serviceBerry_01 / oakBark, which ends the cord grass, fern and mountain bush types).
        static List<OwnLod> OwnLods(UxElem type)
        {
            var o = new List<OwnLod>();
            foreach (var l in type.FindAll("LOD"))
                if (l.Find("LeafDistribution") != null) return null;
            foreach (var l in type.FindAll("LOD"))
            {
                var lod = new OwnLod { dist = F(l, "maxDrawDistance") };
                var ss = l.Find("Surfaces");
                if (ss != null)
                    foreach (var s in ss.FindAll("Surface"))
                        lod.surfs.Add(new OwnSurf { surface = s.AttrStr("surfaceAsset"), material = s.AttrStr("materialAsset"), index = (int)U32(s.AttrObj("surfaceIndex").raw) });
                if (lod.surfs.Count == 0) break;
                bool stop = false;
                foreach (var s in lod.surfs) if (OwnIsBillboard(s) || UxCommon.PyLower(s.surface) == "serviceberry_01") stop = true;
                if (stop) break;
                o.Add(lod);
                if (o.Count == 10) break;
            }
            return o.Count > 0 ? o : null;
        }

        static byte[] OwnExtract(UxContext ctx, string name, string type)
        {
            try { return ctx.disc.ReadExtract(name, type, ctx.cancel); }
            catch (UxException) { return ctx.disc.ReadExtract(UxCommon.PyLower(name), type, ctx.cancel); }
        }

        /// One surface group of an Untamed LOD as a triangle mesh, scaled by g (normals and tangents unit; missing ones derived).
        static OwnMesh OwnMeshOf(UxContext ctx, OwnSurf s, double g)
        {
            var gs = UxMesh.ReadSurface(OwnExtract(ctx, s.surface, "surface"));
            if (s.index < 0 || s.index >= gs.Count) throw new UxException("Untamed surface " + s.surface + " has no group " + s.index);
            var gr = gs[s.index];
            int n = gr.nverts;
            if (gr.pos == null || gr.uv0 == null || gr.uv0.f == null) throw new UxException("Untamed surface " + s.surface + " group " + s.index + " has no position / uv0");
            var m = new OwnMesh { material = s.material, tris = gr.tris, pos = new float[3 * n], nrm = new float[3 * n], tan = new float[3 * n], uv = new float[2 * n] };
            for (int i = 0; i < 3 * n; i++) m.pos[i] = (float)(gr.pos[i] * g);
            for (int i = 0; i < n; i++) { m.uv[2 * i] = gr.uv0.f[gr.uv0.comps * i]; m.uv[2 * i + 1] = gr.uv0.f[gr.uv0.comps * i + 1]; }
            if (gr.nrm != null) Array.Copy(gr.nrm, m.nrm, 3 * n);
            else
                for (int t = 0; t + 2 < m.tris.Length; t += 3)
                {
                    int a = m.tris[t], b = m.tris[t + 1], c = m.tris[t + 2];
                    double ux = m.pos[3 * b] - m.pos[3 * a], uy = m.pos[3 * b + 1] - m.pos[3 * a + 1], uz = m.pos[3 * b + 2] - m.pos[3 * a + 2];
                    double vx = m.pos[3 * c] - m.pos[3 * a], vy = m.pos[3 * c + 1] - m.pos[3 * a + 1], vz = m.pos[3 * c + 2] - m.pos[3 * a + 2];
                    float nx = (float)(uy * vz - uz * vy), ny = (float)(uz * vx - ux * vz), nz = (float)(ux * vy - uy * vx);
                    foreach (int v in new[] { a, b, c }) { m.nrm[3 * v] += nx; m.nrm[3 * v + 1] += ny; m.nrm[3 * v + 2] += nz; }
                }
            for (int i = 0; i < n; i++)
            {
                double x = m.nrm[3 * i], y = m.nrm[3 * i + 1], z = m.nrm[3 * i + 2], l = Math.Sqrt(x * x + y * y + z * z);
                if (!(l > 1e-12) || double.IsNaN(l)) { x = 0; y = 1; z = 0; l = 1; }
                m.nrm[3 * i] = (float)(x / l); m.nrm[3 * i + 1] = (float)(y / l); m.nrm[3 * i + 2] = (float)(z / l);
                // tangent: Untamed's, else any unit vector perpendicular to the normal
                double tx, ty, tz;
                if (gr.tan != null) { tx = gr.tan[3 * i]; ty = gr.tan[3 * i + 1]; tz = gr.tan[3 * i + 2]; }
                else { tx = 1; ty = 0; tz = 0; }
                double nx = m.nrm[3 * i], ny = m.nrm[3 * i + 1], nz = m.nrm[3 * i + 2], d = tx * nx + ty * ny + tz * nz;
                tx -= d * nx; ty -= d * ny; tz -= d * nz;
                double tl = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                if (!(tl > 1e-6)) { tx = -nz; ty = 0; tz = nx; tl = Math.Sqrt(tx * tx + tz * tz); if (!(tl > 1e-6)) { tx = 1; tz = 0; tl = 1; } }
                m.tan[3 * i] = (float)(tx / tl); m.tan[3 * i + 1] = (float)(ty / tl); m.tan[3 * i + 2] = (float)(tz / tl);
            }
            for (int i = 0; i < m.pos.Length; i++) if (float.IsNaN(m.pos[i]) || float.IsInfinity(m.pos[i])) throw new UxException("Untamed surface " + s.surface + ": a non-finite position");
            for (int i = 0; i < m.uv.Length; i++) if (float.IsNaN(m.uv[i]) || float.IsInfinity(m.uv[i])) m.uv[i] = 0f;
            return m;
        }

        /// The colour texture an Untamed forest material draws: its frstmtl's stages without the normal / parallax / occlusion maps, the ramps
        /// and the noise (names ending _NML, _NM, _Normal, _PLX, AO; holding noise or a ramp's 2grey / 2white / 2black: Split Oak's bark has
        /// Black2white_sharp, its inside wood grey2white_sharp2); of those the one whose name shares the longest
        /// start with the material's (at least 4 letters; ties: the shorter name: saguaro / saguaroLite -> saguaro, joshuaTree_bark ->
        /// joshuaTree_Bark), else the last (deadDesertTree: lowResNoise, deadDesertTreeAO, Black2grey_sharp, wood_grain_1, oakBark,
        /// oakBark_NML -> oakBark). Null when no stage is left (yuccaStem has no stage: OWN_FLAT_RGB).
        static string OwnTextureOf(UxContext ctx, string material)
        {
            byte[] b = ctx.disc.ReadExtractFile("frstmtl/" + material + ".frstmtl", ctx.cancel);
            var root = new UxBxml(b).ToTree();
            var cand = new List<string>();
            foreach (var st in root.FindAll("Stage"))
            {
                string t = st.AttrStr("textureName"); if (string.IsNullOrEmpty(t)) continue;
                string l = UxCommon.PyLower(t);
                if (l.EndsWith("_nml", StringComparison.Ordinal) || l.EndsWith("_nm", StringComparison.Ordinal) || l.EndsWith("_normal", StringComparison.Ordinal) || l.EndsWith("_plx", StringComparison.Ordinal)
                    || l.EndsWith("ao", StringComparison.Ordinal) || l.Contains("2grey") || l.Contains("2white") || l.Contains("2black") || l.Contains("noise")) continue;
                cand.Add(t);
            }
            if (cand.Count == 0) return null;
            string ml = UxCommon.PyLower(material), best = null; int bs = -1;
            foreach (string t in cand)
            {
                string l = UxCommon.PyLower(t); int k = 0; while (k < l.Length && k < ml.Length && l[k] == ml[k]) k++;
                if (k > bs || k == bs && t.Length < best.Length) { bs = k; best = t; }
            }
            return bs >= 4 ? best : cand[cand.Count - 1];
        }
        /// The colour of a forest material with no texture stage (Del Sol's yuccaStem): a dull yucca-stem brown.
        public static readonly byte[] OWN_FLAT_RGB = { 96, 86, 62 };

        /// The Untamed texture as RGBA (the colour under the alpha test filled with the drawn texels' mean, so the mips and the DXT5 edge
        /// blocks keep the plant's colour), and its mean drawn colour.
        static UxImage OwnTextureImage(UxContext ctx, string tex)
        {
            var im = new UxTexture(OwnExtract(ctx, tex, "texture")).Rgba();
            if (im.c != 4)
            {
                var o = new byte[im.w * im.h * 4];
                for (int i = 0; i < im.w * im.h; i++) { for (int k = 0; k < 3; k++) o[4 * i + k] = im.data[im.c * i + Math.Min(k, im.c - 1)]; o[4 * i + 3] = 255; }
                im = new UxImage(o, im.h, im.w, 4);
            }
            else im = new UxImage((byte[])im.data.Clone(), im.h, im.w, 4);
            var outs = new[] { im.data, new byte[im.data.Length] };
            FillUnderAlpha(outs, im.w, 0, 0, im.w, im.h);
            return im;
        }

        /// OWN_CARD_CLEAR: a texture with at least this share of its texels under the alpha test is a card texture (yucca, ocotillo, prickly
        /// pear, grass, fern: crossed quads cut out by the alpha), not a solid skin (saguaro, palm trunk, conifer bark).
        public const double OWN_CARD_CLEAR = 0.05, OWN_CARD_RADIAL = 0.5;
        static bool OwnIsCard(UxImage im)
        {
            long clear = 0, n = (long)im.w * im.h;
            for (long i = 0; i < n; i++) if (im.data[4 * i + 3] < BB_ALPHA_TEST) clear++;
            return clear >= OWN_CARD_CLEAR * n;
        }
        /// The normals of a card mesh: up, leaning OWN_CARD_RADIAL out from the plant's axis (the frond shader lights both faces of a
        /// two-sided card with the one vertex normal: a card's own normal leaves its far face, and half of a crossed-quad plant, unlit by
        /// the sun; Untamed draws these plants evenly lit). Tangents re-orthogonalised.
        static void OwnCardNormals(OwnMesh m)
        {
            for (int i = 0; i < m.pos.Length / 3; i++)
            {
                double x = m.pos[3 * i], z = m.pos[3 * i + 2], r = Math.Sqrt(x * x + z * z);
                double nx = r > 1e-6 ? OWN_CARD_RADIAL * x / r : 0, ny = 1, nz = r > 1e-6 ? OWN_CARD_RADIAL * z / r : 0, l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                nx /= l; ny /= l; nz /= l;
                m.nrm[3 * i] = (float)nx; m.nrm[3 * i + 1] = (float)ny; m.nrm[3 * i + 2] = (float)nz;
                double tx = m.tan[3 * i], ty = m.tan[3 * i + 1], tz = m.tan[3 * i + 2], d = tx * nx + ty * ny + tz * nz;
                tx -= d * nx; ty -= d * ny; tz -= d * nz;
                double tl = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                if (!(tl > 1e-6)) { tx = 1; ty = 0; tz = 0; d = nx; tx -= d * nx; ty -= d * ny; tz -= d * nz; tl = Math.Sqrt(tx * tx + ty * ty + tz * tz); }
                m.tan[3 * i] = (float)(tx / tl); m.tan[3 * i + 1] = (float)(ty / tl); m.tan[3 * i + 2] = (float)(tz / tl);
            }
        }

        static ushort Half(double v) => UxNp.FloatToHalf((float)v);

        /// The EERT v1 tree asset of the converted type: the frond block holds the LODs (half floats; strips of the LODs' triangles joined
        /// by degenerates), the BXML from the stock template (Lods with this type's near / far, BoundingBox, no shadow fit points, a Surfaces
        /// node per surface). `templ`: the stock template tree asset.
        static byte[] OwnTree(byte[] templ, List<List<OwnMesh>> lods, Func<string, string> matName, double near, double far, out double[] bounds)
        {
            UxBin.Require(templ.Length > 0x2ec && templ[0] == (byte)'E' && templ[1] == (byte)'E' && templ[2] == (byte)'R' && templ[3] == (byte)'T', "own tree: template is not a tree asset");
            int xs = UxBin.I32LE(templ, 8);
            var tb = new UxBxml(UxBin.Slice(templ, 0x2ec, xs));
            var root = tb.ToTree();
            // vertices: every LOD's surfaces after each other; per LOD one strip
            var verts = new List<float>(); int nv = 0;
            var starts = new List<int>(); var counts = new List<int>(); var idx = new List<int>();
            var surfs = new List<(int lod, string material, int start, int count)>();
            double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            for (int l = 0; l < lods.Count; l++)
            {
                int lodStart = idx.Count, t0 = 0;
                if ((lodStart & 1) != 0) idx.Add(idx[idx.Count - 1]);      // every LOD starts at an even index: the strip parity of its surfaces
                lodStart = idx.Count;
                var lod = new List<int>();
                foreach (var m in lods[l])
                {
                    int base0 = nv, n = m.pos.Length / 3;
                    for (int i = 0; i < n; i++)
                    {
                        verts.Add(m.pos[3 * i]); verts.Add(m.pos[3 * i + 1]); verts.Add(m.pos[3 * i + 2]); verts.Add(0f);
                        verts.Add(m.uv[2 * i]); verts.Add(m.uv[2 * i + 1]); verts.Add(0f); verts.Add(0f);
                        verts.Add(m.nrm[3 * i]); verts.Add(m.nrm[3 * i + 1]); verts.Add(m.nrm[3 * i + 2]); verts.Add(1f);
                        verts.Add(m.tan[3 * i]); verts.Add(m.tan[3 * i + 1]); verts.Add(m.tan[3 * i + 2]); verts.Add(1f);
                        if (l == 0)
                            for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], m.pos[3 * i + k]); hi[k] = Math.Max(hi[k], m.pos[3 * i + k]); }
                    }
                    nv += n;
                    int nt = 0;
                    for (int t = 0; t + 2 < m.tris.Length; t += 3)
                    {
                        int a = base0 + m.tris[t], b = base0 + m.tris[t + 1], c = base0 + m.tris[t + 2];
                        if (a == b || b == c || a == c) continue;
                        // triangle k of the LOD at 6 k of its strip (the Alive converter's join: last, last, a, a, b, c)
                        if (lod.Count > 0) { int last = lod[lod.Count - 1]; lod.Add(last); lod.Add(last); lod.Add(a); lod.Add(a); lod.Add(b); lod.Add(c); }
                        else { lod.Add(a); lod.Add(b); lod.Add(c); }
                        nt++;
                    }
                    if (nt > 0) surfs.Add((l, matName(m.material), lodStart + 6 * t0, 6 * nt - 3));
                    t0 += nt;
                }
                starts.Add(lodStart); counts.Add(lod.Count); idx.AddRange(lod);
            }
            if (nv >= 65536) throw new UxException("own tree: " + nv + " vertices (16-bit indices)");
            foreach (int v in starts) if (v >= 65536) throw new UxException("own tree: a LOD starts at index " + v + " (16-bit LOD table)");
            foreach (int v in counts) if (v >= 65536) throw new UxException("own tree: a LOD of " + v + " indices (16-bit LOD table)");
            const int stride = 32;
            var vb = new byte[nv * stride];
            for (int i = 0; i < verts.Count; i++) UxBin.PutU16(vb, 2 * i, Half(verts[i]));
            var ib = new byte[idx.Count * 2];
            for (int i = 0; i < idx.Count; i++) UxBin.PutU16(ib, 2 * i, (ushort)idx[i]);
            // the BXML: Lods (the template's values, this type's distances), the LOD-0 box, no shadow fit points, TreeAsset (no SPT data), Surfaces
            var lodsE = root.Find("Lods");
            foreach (var a in lodsE.attrs)
            {
                if (a.name == "near") { var b = new byte[4]; UxBin.PutF32(b, 0, (float)near); a.raw = b; }
                else if (a.name == "far") { var b = new byte[4]; UxBin.PutF32(b, 0, (float)far); a.raw = b; }
            }
            bounds = new[] { (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2, (hi[0] - lo[0]) / 2, (hi[1] - lo[1]) / 2, (hi[2] - lo[2]) / 2 };
            var box = root.Find("BoundingBox");
            foreach (var a in box.attrs)
            {
                if (a.name == "center") a.raw = F3(bounds[0], bounds[1], bounds[2]);
                else if (a.name == "half") a.raw = F3(bounds[3], bounds[4], bounds[5]);
            }
            var sfp = root.Find("ShadowFitPoints");
            foreach (var a in sfp.attrs) if (a.name == "numShadowFitPoints") { var b = (byte[])a.raw.Clone(); UxBin.PutU32(b, 0, 0); a.raw = b; }
            sfp.vtype = 0; sfp.vcount = 0; sfp.value = null;
            root.Find("TreeAsset").children.Clear();
            var sn = new UxElem("Surfaces");
            foreach (var (l, mat, st, cnt) in surfs)
                sn.children.Add(new UxElem("Surface", new List<UxAttr> { UxAttr.U32("block", 1), UxAttr.U32("lod", (uint)l), new UxAttr("material", mat), UxAttr.U32("start", (uint)st), UxAttr.U32("count", (uint)cnt) }));
            root.children.Add(sn);
            byte[] xml = UxBxml.EncodeTree(root, tb.version, tb.unknown, out _, true, true);
            // the header: the template's (declarations of every block), block 0 (branches) emptied, block 1 (fronds) this type's
            var head = UxBin.Slice(templ, 0, 0x2ec);
            UxBin.PutU32(head, 8, (uint)xml.Length);
            int h0 = 0xc;
            UxBin.PutU32(head, h0, 0); UxBin.PutU32(head, h0 + 4, 0); UxBin.PutU16(head, h0 + 0xe, 0);
            for (int k = 0; k < 10; k++) { UxBin.PutU16(head, h0 + 0x10 + 2 * k, 0); UxBin.PutU16(head, h0 + 0x24 + 2 * k, 0); }
            int h1 = 0xc + 0xb8;
            UxBin.Require(UxBin.U16LE(head, h1 + 0xc) == stride, "own tree: the template's frond stride is not 32");
            UxBin.PutU32(head, h1, (uint)ib.Length); UxBin.PutU32(head, h1 + 4, (uint)vb.Length); UxBin.PutU32(head, h1 + 8, 0);
            UxBin.PutU16(head, h1 + 0xe, (ushort)lods.Count);
            for (int k = 0; k < 10; k++)
            {
                UxBin.PutU16(head, h1 + 0x10 + 2 * k, (ushort)(k < starts.Count ? starts[k] : 0));
                UxBin.PutU16(head, h1 + 0x24 + 2 * k, (ushort)(k < counts.Count ? counts[k] : 0));
            }
            for (int k = 2; k < 4; k++) { int h = 0xc + k * 0xb8; UxBin.Require(UxBin.U32LE(head, h + 4) == 0 && UxBin.U16LE(head, h + 0xe) == 0, "own tree: the template has leaves"); }
            var o = new byte[head.Length + xml.Length + vb.Length + ib.Length];
            Buffer.BlockCopy(head, 0, o, 0, head.Length);
            Buffer.BlockCopy(xml, 0, o, head.Length, xml.Length);
            Buffer.BlockCopy(vb, 0, o, head.Length + xml.Length, vb.Length);
            Buffer.BlockCopy(ib, 0, o, head.Length + xml.Length + vb.Length, ib.Length);
            return o;
        }

        /// The converted material: the stock template material with its one texture replaced.
        static byte[] OwnMaterial(byte[] templ, string texture)
        {
            var b = new UxBxml(templ);
            var root = b.ToTree();
            int n = 0;
            foreach (var e in root.Iter())
                if (e.tag == "Texture") foreach (var a in e.attrs) if (a.name == "textureName") { a.str = texture; a.raw = null; a.type = 1; n++; }
            if (n != 1) throw new UxException("own material: the template has " + n + " textures");
            return UxBxml.EncodeTree(root, b.version, b.unknown, out _, true, true);
        }

        // ------------------------------------------------------------------------------------------------ billboard frames
        /// The billboard row of the converted plant: OWN_FRAMES frames of OWN_FRAME_PX square, side by side (diffuse: the texture's colour
        /// where the alpha test draws, alpha 255; normal: the camera-facing normal in the billboard's frame (right, up, toward the camera)
        /// as rgb = n / 2 + 1 / 2), orthographic views of the LOD-0 mesh with the camera's forward at azimuth 2 pi i / count (x = sin,
        /// z = cos) and right = (fwd.z, 0, -fwd.x) (ReflexTreeBillboard / OriginalForest: g_BBWorldX); width = twice the widest horizontal
        /// radius, height = the top (the quad stands on the tree's origin).
        static (UxImage d, UxImage n, double width, double height) OwnFrames(List<OwnMesh> lod0, Func<string, UxImage> tex)
        {
            double r = 0, top = 0;
            foreach (var m in lod0)
                for (int i = 0; i < m.pos.Length / 3; i++) { r = Math.Max(r, Math.Sqrt(m.pos[3 * i] * m.pos[3 * i] + m.pos[3 * i + 2] * m.pos[3 * i + 2])); top = Math.Max(top, m.pos[3 * i + 1]); }
            double width = Math.Max(2 * r * 1.02, 0.5), height = Math.Max(top * 1.01, 0.5);
            int FR = OWN_FRAME_PX, W = OWN_FRAMES * FR;
            var d = new byte[FR * W * 4]; var nm = new byte[FR * W * 4];
            for (int i = 0; i < FR * W; i++) { nm[4 * i] = 128; nm[4 * i + 1] = 128; nm[4 * i + 2] = 255; }
            var z = new float[FR * FR];
            for (int f = 0; f < OWN_FRAMES; f++)
            {
                double psi = 2 * Math.PI * f / OWN_FRAMES;
                double fx = Math.Sin(psi), fz = Math.Cos(psi), rx = fz, rz = -fx;
                for (int i = 0; i < z.Length; i++) z[i] = float.PositiveInfinity;
                foreach (var m in lod0)
                {
                    var im = tex(m.material);
                    int n = m.pos.Length / 3;
                    var sx = new double[n]; var sy = new double[n]; var sd = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        double px = m.pos[3 * i], py = m.pos[3 * i + 1], pz = m.pos[3 * i + 2];
                        sx[i] = ((px * rx + pz * rz) / width + 0.5) * FR; sy[i] = (1 - py / height) * FR; sd[i] = px * fx + pz * fz;
                    }
                    for (int t = 0; t + 2 < m.tris.Length; t += 3)
                    {
                        int a = m.tris[t], b = m.tris[t + 1], c = m.tris[t + 2];
                        double area = (sx[b] - sx[a]) * (sy[c] - sy[a]) - (sx[c] - sx[a]) * (sy[b] - sy[a]);
                        if (Math.Abs(area) < 1e-12) continue;
                        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(sx[a], Math.Min(sx[b], sx[c])))), x1 = Math.Min(FR - 1, (int)Math.Ceiling(Math.Max(sx[a], Math.Max(sx[b], sx[c]))));
                        int y0 = Math.Max(0, (int)Math.Floor(Math.Min(sy[a], Math.Min(sy[b], sy[c])))), y1 = Math.Min(FR - 1, (int)Math.Ceiling(Math.Max(sy[a], Math.Max(sy[b], sy[c]))));
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                            {
                                double px = x + 0.5, py = y + 0.5;
                                double w0 = ((sx[b] - px) * (sy[c] - py) - (sx[c] - px) * (sy[b] - py)) / area;
                                double w1 = ((sx[c] - px) * (sy[a] - py) - (sx[a] - px) * (sy[c] - py)) / area;
                                double w2 = 1 - w0 - w1;
                                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                                float dep = (float)(w0 * sd[a] + w1 * sd[b] + w2 * sd[c]);
                                int zi = y * FR + x;
                                if (!(dep < z[zi])) continue;
                                double u = w0 * m.uv[2 * a] + w1 * m.uv[2 * b] + w2 * m.uv[2 * c], v = w0 * m.uv[2 * a + 1] + w1 * m.uv[2 * b + 1] + w2 * m.uv[2 * c + 1];
                                var px4 = Sample(im, u, v);
                                if (px4.a < BB_ALPHA_TEST) continue;
                                z[zi] = dep;
                                int o = 4 * (y * W + f * FR + x);
                                d[o] = (byte)px4.r; d[o + 1] = (byte)px4.g; d[o + 2] = (byte)px4.b; d[o + 3] = 255;
                                double nx = w0 * m.nrm[3 * a] + w1 * m.nrm[3 * b] + w2 * m.nrm[3 * c], ny = w0 * m.nrm[3 * a + 1] + w1 * m.nrm[3 * b + 1] + w2 * m.nrm[3 * c + 1],
                                    nz = w0 * m.nrm[3 * a + 2] + w1 * m.nrm[3 * b + 2] + w2 * m.nrm[3 * c + 2];
                                double tr = nx * rx + nz * rz, tu = ny, tc = -(nx * fx + nz * fz);
                                if (tc < 0) { tr = -tr; tu = -tu; tc = -tc; }         // fronds are two-sided: the face the camera sees
                                double l = Math.Sqrt(tr * tr + tu * tu + tc * tc); if (!(l > 1e-9)) { tr = 0; tu = 0; tc = 1; l = 1; }
                                nm[o] = (byte)UxNp.Clip(UxNp.Round((tr / l * 0.5 + 0.5) * 255), 0, 255); nm[o + 1] = (byte)UxNp.Clip(UxNp.Round((tu / l * 0.5 + 0.5) * 255), 0, 255);
                                nm[o + 2] = (byte)UxNp.Clip(UxNp.Round((tc / l * 0.5 + 0.5) * 255), 0, 255); nm[o + 3] = 255;
                            }
                    }
                }
            }
            return (new UxImage(d, FR, W, 4), new UxImage(nm, FR, W, 4), width, height);
        }

        /// Bilinear RGBA sample with wrapping (u, v in D3D order: v = 0 the top row).
        static (int r, int g, int b, int a) Sample(UxImage im, double u, double v)
        {
            double x = (u - Math.Floor(u)) * im.w - 0.5, y = (v - Math.Floor(v)) * im.h - 0.5;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); double fx = x - x0, fy = y - y0;
            double[] acc = new double[4];
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    int xx = ((x0 + i) % im.w + im.w) % im.w, yy = ((y0 + j) % im.h + im.h) % im.h;
                    double w = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy);
                    int p = 4 * (yy * im.w + xx);
                    for (int k = 0; k < 4; k++) acc[k] += w * im.data[p + k];
                }
            return ((int)UxNp.Round(acc[0]), (int)UxNp.Round(acc[1]), (int)UxNp.Round(acc[2]), (int)UxNp.Round(acc[3]));
        }

        // ------------------------------------------------------------------------------------------------ the pass
        /// After PlaceV2 (T, utype as written): the trees of an Untamed mesh-only type are moved to a converted type made for their (Untamed
        /// type, stand-in type) pair; T[7] stays, the geometry carries 1 / T[7] (the pair's most common value). Appends the converted Type
        /// nodes to the forest's TreeTypes. Returns null when nothing is converted.
        internal static OwnResult OwnPlants(UxContext ctx, UxStock stock, Func<string, string, byte[]> read, UxElem root, double[] T, string[] utype, byte[] forest,
            Action<string> log)
        {
            var lv = ctx.lv;
            if (!UxCommon.IsFrWorld(lv)) return null;
            int nt = utype.Length;
            var uroot = new UxBxml(forest).ToTree();
            var utypes = uroot.Find("TreeTypes").FindAll("Type");
            var byName = new Dictionary<string, UxElem>(StringComparer.Ordinal); var dup = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in utypes) { string nm = t.AttrStr("SkinnedTreeAsset"); if (byName.ContainsKey(nm)) dup.Add(nm); else byName[nm] = t; }
            var lodsOf = new Dictionary<string, List<OwnLod>>(StringComparer.Ordinal);
            foreach (var kv in byName) if (!dup.Contains(kv.Key)) { var l = OwnLods(kv.Value); if (l != null) lodsOf[kv.Key] = l; }
            var tt = root.Find("TreeTypes");
            var types = tt.FindAll("Type");
            // the pairs, in first-tree order; their trees and T[7] histogram
            var pairs = new List<(string un, int ty)>(); var members = new Dictionary<(string, int), List<int>>();
            for (int i = 0; i < nt; i++)
            {
                if (!lodsOf.ContainsKey(utype[i])) continue;
                var k = (utype[i], (int)T[8 * i]);
                if (!members.TryGetValue(k, out var l)) { members[k] = l = new List<int>(); pairs.Add(k); }
                l.Add(i);
            }
            if (pairs.Count == 0) return null;
            // the type budget: the used types after the move must stay within MAX_TYPES; the smallest pairs stay stock
            var keep = new List<(string un, int ty)>(pairs);
            int UsedAfter(List<(string un, int ty)> conv)
            {
                var moved = new HashSet<int>(); foreach (var p in conv) foreach (int i in members[p]) moved.Add(i);
                var used = new HashSet<int>(); for (int i = 0; i < nt; i++) if (!moved.Contains(i)) used.Add((int)T[8 * i]);
                return used.Count + conv.Count;
            }
            var stockKept = new List<object>();
            while (keep.Count > 0 && UsedAfter(keep) > MAX_TYPES)
            {
                int mi = 0; for (int j = 1; j < keep.Count; j++) if (members[keep[j]].Count < members[keep[mi]].Count) mi = j;
                stockKept.Add(new List<object> { keep[mi].un, types[keep[mi].ty].AttrStr("TreeAsset"), (long)members[keep[mi]].Count });
                keep.RemoveAt(mi);
            }
            var res = new OwnResult();
            byte[] tmplTree = read(OWN_TEMPLATE_TREE, "tree"), tmplMat = read(OWN_TEMPLATE_MATERIAL, "material");
            string sh = lv.shortName;
            string Name(string kind, string n) => "UXF_" + sh + "_" + kind + "_" + n;
            var texImg = new Dictionary<string, UxImage>(StringComparer.Ordinal);      // Untamed material -> its texture (RGBA)
            var matTex = new Dictionary<string, string>(StringComparer.Ordinal);
            UxImage TexOf(string mat)
            {
                if (texImg.TryGetValue(mat, out var im)) return im;
                string tex = OwnTextureOf(ctx, mat);
                if (tex == null)
                {
                    tex = "Flat_" + mat; var px = new byte[4 * 4 * 4];
                    for (int i = 0; i < 16; i++) { px[4 * i] = OWN_FLAT_RGB[0]; px[4 * i + 1] = OWN_FLAT_RGB[1]; px[4 * i + 2] = OWN_FLAT_RGB[2]; px[4 * i + 3] = 255; }
                    im = new UxImage(px, 4, 4, 4);
                }
                else im = OwnTextureImage(ctx, tex);
                matTex[mat] = tex; texImg[mat] = im;
                string tn = Name("X", tex);
                if (!res.assets.Has(tn, "texture"))
                    res.assets.Set(tn, "texture", UxBase.TexBc(im, true, true), "texture/" + tex, "ux_forest own plants: Untamed " + tex + " (DXT5, colour under the alpha test filled)");
                string mn = Name("M", mat);
                if (!res.assets.Has(mn, "material"))
                    res.assets.Set(mn, "material", OwnMaterial(tmplMat, tn), "frstmtl/" + mat, "ux_forest own plants: stock " + OWN_TEMPLATE_MATERIAL + " with Untamed " + tex);
                return im;
            }
            var perType = new JObj();
            var meshCache = new Dictionary<(string, int, string, double), OwnMesh>();
            foreach (var p in keep)
            {
                ctx.cancel.ThrowIfCancellationRequested();
                var mem = members[p];
                // the pair's most common T[7] (ties: the smaller value)
                var hist = new SortedDictionary<double, int>();
                foreach (int i in mem) { double v = T[8 * i + 7]; hist[v] = hist.TryGetValue(v, out int c) ? c + 1 : 1; }
                double t7 = double.NaN; int best = -1; foreach (var kv in hist) if (kv.Value > best) { best = kv.Value; t7 = kv.Key; }
                if (!(t7 > 0)) throw new UxException("own plants: " + p.un + " has a non-positive height ratio " + t7);
                double g = 1.0 / t7;
                var src = types[p.ty]; string srcName = src.AttrStr("TreeAsset");
                string tn = Name("T", p.un + (keep.FindAll(q => q.un == p.un).Count > 1 ? "_" + srcName : ""));
                var lodsU = lodsOf[p.un];
                var meshes = new List<List<OwnMesh>>();
                foreach (var l in lodsU)
                {
                    var lm = new List<OwnMesh>();
                    foreach (var s in l.surfs)
                    {
                        var key = (s.surface, s.index, s.material, g);
                        var im = TexOf(s.material);
                        if (!meshCache.TryGetValue(key, out var m))
                        {
                            meshCache[key] = m = OwnMeshOf(ctx, s, g);
                            if (OwnIsCard(im)) OwnCardNormals(m);
                        }
                        lm.Add(m);
                    }
                    meshes.Add(lm);
                }
                double far = Math.Min(OWN_FAR_FT, lodsU[lodsU.Count - 1].dist > 0 ? lodsU[lodsU.Count - 1].dist : OWN_FAR_FT);
                byte[] tree = OwnTree(tmplTree, meshes, mat => Name("M", mat), OWN_NEAR_FT, far, out double[] bounds);
                res.assets.Set(tn, "tree", tree, "forest " + p.un, "ux_forest own plants: Untamed " + p.un + " mesh LODs x " + UxImaging.PyFixed(g, 4) + " (stand-in " + srcName + ")");
                var (fd, fn, bw, bhh) = OwnFrames(meshes[0], TexOf);
                res.atlas[tn] = (fd, fn);
                // the Type node: the stand-in's (collision, crown, audio, shadow), this type's tree, materials and billboard row
                var node = src.DeepCopy();
                string firstMat = Name("M", meshes[0][0].material);
                foreach (var a in node.attrs)
                {
                    if (a.name == "TreeAsset") { a.str = tn; a.raw = null; a.type = 1; }
                    else if (a.name == "BranchMaterial" || a.name == "FrondMaterial" || a.name == "LeafMaterial" || a.name == "3DLeafMaterial") { a.str = firstMat; a.raw = null; a.type = 1; }
                }
                var bb = node.Find("Billboard");
                if (bb == null) { bb = new UxElem("Billboard"); node.children.Add(bb); }
                bb.attrs.Clear();
                void Fa(string n, double v) { var b = new byte[4]; UxBin.PutF32(b, 0, (float)v); bb.attrs.Add(new UxAttr(n, 5, b)); }
                Fa("width", bw); Fa("height", bhh); Fa("uStartOffset", 0); Fa("vStartOffset", 0); Fa("uScale", 1.0 / OWN_FRAMES); Fa("vScale", 1.0); Fa("uStep", 1.0 / OWN_FRAMES);
                bb.attrs.Add(UxAttr.I32("count", OWN_FRAMES));
                int ni = tt.FindAll("Type").Count;
                tt.children.Add(node);
                foreach (int i in mem) T[8 * i] = ni;
                long tris = 0, verts = 0; var lodRec = new List<object>();
                for (int l = 0; l < meshes.Count; l++)
                {
                    long lt = 0, lvv = 0; foreach (var m in meshes[l]) { lt += m.tris.Length / 3; lvv += m.pos.Length / 3; }
                    tris += lt; verts += lvv;
                    lodRec.Add(new JObj().Set("untamed_ft", UxNp.PyRound(lodsU[l].dist, 1)).Set("triangles", lt).Set("vertices", lvv));
                }
                long off = 0; foreach (int i in mem) if (T[8 * i + 7] != t7) off++;
                var mats = new List<object>(); foreach (var l in lodsU) foreach (var s in l.surfs) if (!mats.Contains(s.material)) mats.Add(s.material);
                var texs = new List<object>(); foreach (object m in mats) { string tx = matTex[(string)m]; if (!texs.Contains(tx)) texs.Add(tx); }
                perType.Set(tn, new JObj().Set("untamed_type", p.un).Set("stand_in", srcName).Set("trees", (long)mem.Count).Set("height_ratio", UxNp.PyRound(t7, 6))
                    .Set("trees_other_ratio", off).Set("geometry_scale", UxNp.PyRound(g, 6)).Set("lods", lodRec).Set("vertices", verts).Set("near_ft", OWN_NEAR_FT).Set("far_ft", far)
                    .Set("billboard_ft", new List<object> { UxNp.PyRound(bw, 2), UxNp.PyRound(bhh, 2) }).Set("bounds", new List<object> { UxNp.PyRound(bounds[3] * 2, 2), UxNp.PyRound(bounds[4] * 2, 2), UxNp.PyRound(bounds[5] * 2, 2) })
                    .Set("materials", mats).Set("textures", texs).Set("tree_bytes", (long)tree.Length));
                // the stand-in's own assets the copied node still names (collision, crown collision, shadow) when it is a stock type
                var st = UxStock.TreeType(srcName);
                if (st != null)
                    foreach (string key in st.assets)
                    {
                        int dot = key.LastIndexOf('.'); string an = key.Substring(0, dot), ty = key.Substring(dot + 1);
                        if (ty == "collis" || ty == "texture" && an == node.Find("Shadow")?.AttrStr("texture"))
                            if (!res.assets.Has(an, ty)) res.assets.Set(an, ty, read(an, ty), "stock-lib-trees", "stock " + srcName + " (named by the own type " + tn + ")");
                    }
                foreach (string ca in new[] { node.AttrStr("CollisionFAsset"), node.AttrStr("CollisionMAsset"), node.AttrStr("CrownCollisionAsset") })
                    if (!string.IsNullOrEmpty(ca) && !res.assets.Has(ca, "collis")) res.assets.Set(ca, "collis", read(ca, "collis"), "stock-lib-trees", "collision named by the own type " + tn);
            }
            if (!res.assets.Has(OWN_SHADER, "shader")) res.assets.Set(OWN_SHADER, "shader", read(OWN_SHADER, "shader"), "stock-lib-trees", "the frond shader of the own plants' materials");
            var stockRest = new List<object>(); foreach (var kv in lodsOf) { bool any = false; foreach (var p in keep) if (p.un == kv.Key) any = true; if (!any) stockRest.Add(kv.Key); }
            res.rec = new JObj().Set("rule", "free ride worlds: Untamed's mesh-only types drawn with their own LODs, textures and billboards (UxForest.Own)")
                .Set("types", perType).Set("budget_kept_stock", stockKept).Set("frames", (long)OWN_FRAMES).Set("frame_px", (long)OWN_FRAME_PX)
                .Set("template", OWN_TEMPLATE_TREE).Set("shader", OWN_SHADER);
            log?.Invoke("forest own plants: " + perType.items.Count + " types (" + res.assets.Count + " assets)" + (stockKept.Count > 0 ? ", " + stockKept.Count + " pairs kept stock (type budget)" : ""));
            return res;
        }
    }
}
