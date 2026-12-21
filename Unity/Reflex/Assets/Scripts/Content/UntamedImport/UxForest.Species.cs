// MX vs ATV Untamed converter, assembly parts: the stock species of the port of ux_forest.py (the nationals' visual round, --forest-species
// stock with --forest bedford3): every Untamed species is drawn with the closest stock Reflex SpeedTree type of any stock level (FR_Gibson's
// saguaro, PX_Laguna's palm, TRX_Verde's mesquite / yucca, NAT_DLC05_Dalton's willow / oak, TRX_Lynchburg's oaks, FR_Alpine's birch / elm /
// maple ...) instead of a Bedford fir or snakeweed (SPECIES_LEVEL). The stock types' Type nodes are appended to the base forest's TreeTypes
// (SpeciesTypes), placed by the bedford3 rules (a stock species is never retyped to the near-course fir), and after placement only the used
// types are kept and their billboard frames repacked into one atlas UXF_<short>_BB_D / _N (each frame cropped, LANCZOS-resized into a
// CELL px cell; SpeciesFinish). The stock bytes come from the player's library through the stock-lib-trees pins (UxStock.TreeGet; the
// reference's templates/stock-lib-trees, an md5-pinned copy of the install), registered before the forest asset (V4.14 load order).
// Numbers: the atlas boxes are Python round() (half to even) of float64 products of the float32 Billboard attributes; PIL crop pads with
// zero; the resize is UxPil.Resize (RGBA premultiplied, as Pillow); the new Billboard attributes are float32 of float64 quotients.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxForest
    {
        public static readonly string[] SPECIES_CHOICES = { "bedford", "stock" };
        public const int CELL = 256;
        /// STOCK_TYPES: stock TreeAsset -> the stock level whose forest holds it (the reference's order).
        public static readonly (string type, string level)[] STOCK_TYPES =
        {
            ("Eco_Saguaro", "FR_Gibson"), ("FR_GI_HoneyMesquite", "FR_Gibson"), ("FR_GI_Broom_Med", "FR_Gibson"),
            ("PX_LA_B_Palm", "PX_Laguna"), ("PX_LA_B_Aloe", "PX_Laguna"),
            ("TRX_VE_HoneyMesquite", "TRX_Verde"), ("TRX_VE_HoneyMesquite_Large", "TRX_Verde"), ("Trx_Ve_Frailejon", "TRX_Verde"),
            ("NAT_CO_Weeds", "NAT_Concord"),
            ("NAT_RN_Creosote", "NAT_Renne"), ("NAT_RN_Mesquite", "NAT_Renne"),
            ("NAT_CO_SilverMaple", "NAT_Concord"), ("NAT_CO_HorseChestnut", "NAT_Concord"),
            ("NAT_DA_WeepingWillow", "NAT_DLC05_Dalton"), ("NAT_DA_WhiteOak", "NAT_DLC05_Dalton"),
            ("WhiteOak_Wntr_MedAvg", "NAT_Stillwater"),
            ("FR_AL_EuroWhtBrch1", "FR_Alpine"), ("FR_AL_BigLfMple1", "FR_Alpine"), ("FR_AL_AmerElmMossy1", "FR_Alpine"),
            ("FR_AL_RiverBirch_Med", "FR_Alpine"), ("FR_AL_WstrnRdCdr_Dead1", "FR_Alpine"),
            ("TRX_LY_WhiteOak", "TRX_Lynchburg"), ("TRX_LY_WhiteOak_02", "TRX_Lynchburg"),
            ("TRX_HA_RedCedar", "TRX_Halifax"), ("TRX_HA_Fern1", "TRX_Halifax"),
        };
        /// SPECIES_LEVEL: per Untamed level, {Untamed type: (tree type, kind)} in the reference's row order; kind 'tree' (trunk rules, height
        /// from the Untamed LOD-2 surface) or 'bush' (no trunk guard; the Untamed LOD-2 height, or its leaf-cloud width without a LOD surface).
        static readonly Dictionary<string, (string un, string type, string kind)[]> SPECIES_LEVEL = new Dictionary<string, (string, string, string)[]>(StringComparer.Ordinal)
        {
            { "DelSol_World", new[] { ("saguaroA_01", "Eco_Saguaro", "tree"), ("saguaroB_01", "Eco_Saguaro", "tree"), ("saguaroC_01", "Eco_Saguaro", "tree"),
                ("saguaroBare_01", "Eco_Saguaro", "tree"), ("joshuaTree_01", "TRX_VE_HoneyMesquite", "tree"), ("organPipeCactus_01", "PX_LA_B_Aloe", "bush"),
                ("pricklyPearCactus_Skinned", "Trx_Ve_Frailejon", "bush"), ("soaptree_yucca_01", "PX_LA_B_Aloe", "bush"), ("soaptree_yuccaB", "PX_LA_B_Aloe", "bush"),
                ("yucca_Skinned", "PX_LA_B_Aloe", "bush") } },
            { "CoyoteRidge_WORLD", new[] { ("paloverdeSkinned", "FR_GI_HoneyMesquite", "tree"), ("paloverdeLarge_Skinned", "TRX_VE_HoneyMesquite_Large", "tree"),
                ("deadDesertTree_Skinned", "WhiteOak_Wntr_MedAvg", "tree"), ("ocotillo_Skinned", "NAT_RN_Creosote", "bush"), ("soaptreeYucca_Skinned", "PX_LA_B_Aloe", "bush"),
                ("CR_pricklyPearCactus_Skinned", "Trx_Ve_Frailejon", "bush"), ("distributionBush", "FR_GI_Broom_Med", "bush") } },
            { "Clearwater_WORLD", new[] { ("cordGrass", "NAT_CO_Weeds", "bush"), ("riverBirch_Skinned", "FR_AL_RiverBirch_Med", "tree"),
                ("B_baldCypressSkinned", "FR_AL_AmerElmMossy1", "tree"), ("sugarMapleSkinned", "NAT_CO_SilverMaple", "tree"), ("palmBentSkinned", "PX_LA_B_Palm", "tree"),
                ("palmTallSkinned", "PX_LA_B_Palm", "tree"), ("Mangrove_tall_skinned", "NAT_CO_HorseChestnut", "tree"), ("pampasGrass_01", "NAT_CO_Weeds", "bush"),
                ("soaptreeYucca_Skinned", "PX_LA_B_Aloe", "bush"), ("baldCypress_01", "FR_AL_AmerElmMossy1", "tree") } },
            { "Greenfield_WORLD", new[] { ("blackWillowSkinned", "NAT_DA_WeepingWillow", "tree"), ("blackWillowBSkinned", "NAT_DA_WeepingWillow", "tree"),
                ("cottonwoodSkinned", "FR_AL_BigLfMple1", "tree"), ("cottonwoodBSkinned", "FR_AL_BigLfMple1", "tree"), ("hackberrySkinned", "NAT_CO_HorseChestnut", "tree"),
                ("smallerHackberrySkinned", "NAT_CO_SilverMaple", "tree") } },
            { "Kittery_Point_WORLD", new[] { ("redMapleSkinned", "NAT_CO_SilverMaple", "tree"), ("oakSkinned", "TRX_LY_WhiteOak", "tree"),
                ("tallOakSkinned", "TRX_LY_WhiteOak_02", "tree"), ("beechSkinnedJoe", "FR_AL_BigLfMple1", "tree") } },
            { "Crawley_Creek_WORLD", new[] { ("liveOakSkinned", "NAT_DA_WhiteOak", "tree"), ("elmSkinned", "FR_AL_AmerElmMossy1", "tree"), ("hickorySkinned", "TRX_LY_WhiteOak_02", "tree") } },
            { "Split_Oak_WORLD", new[] { ("whiteBirch_Skinned", "FR_AL_EuroWhtBrch1", "tree"), ("oakSkinned", "TRX_LY_WhiteOak", "tree"),
                ("blackMapleSkinned", "NAT_CO_SilverMaple", "tree"), ("appleTreeSkinned", "NAT_RN_Mesquite", "tree"), ("splitOak_01", "NAT_DA_WhiteOak", "tree"),
                ("fern_01", "TRX_HA_Fern1", "bush") } },
            { "Lakewood_WORLD", new[] { ("lakewoodCedarSkinned", "TRX_HA_RedCedar", "tree"), ("smaller_RedCedarSkinned", "TRX_HA_RedCedar", "tree"),
                ("thinnerRedCedarSkinned", "TRX_HA_RedCedar", "tree"), ("smallRedCedar_Skinned", "TRX_HA_RedCedar", "tree"), ("dead_RedCedarSkinned", "FR_AL_WstrnRdCdr_Dead1", "tree") } },
        };
        /// COLLISION_BORROW: a stock type without collision of its own borrows another stock type's trunk (PX_Laguna's palms are ride-through in
        /// Reflex; Untamed's are solid): a single upright cylinder.
        static readonly (string type, string collis)[] COLLISION_BORROW = { ("PX_LA_B_Palm", "TRX_HA_RedCedar_H") };

        /// A bush stand-in for place_v2: (base type, Untamed width ft or NaN = the leaf cloud / the stand-in width, or by the Untamed LOD-2 height).
        internal struct BushRule { public string bt; public double w; public bool byHeight; }

        static string StockLevelOf(string type) { foreach (var (t, l) in STOCK_TYPES) if (t == type) return l; return null; }
        static string Borrow(string type) { foreach (var (t, c) in COLLISION_BORROW) if (t == type) return c; return null; }

        /// The stock Reflex levels --forest-species stock may read for a level (the importer's library check, UntamedImporter.LibraryProblem):
        /// per stock type of SPECIES_LEVEL, the level whose forest holds it, the sources of its stock-lib-trees assets (forest, atlases and the
        /// type's own assets: a few are pinned to another level's copy) and of a borrowed trunk collision. In first-use order; empty for a level
        /// without stock species. (The build reads an asset from the base first, so it may read fewer of them.)
        public static List<string> StockSpeciesLevels(UxLevelRow lv)
        {
            var r = new List<string>();
            void Add(string level) { if (level != null && !r.Contains(level)) r.Add(level); }
            void AddAsset(string name, string typ) => Add(UxStock.TreeRecord(name, typ)?.source);
            if (lv != null && UxCommon.IsFrWorld(lv))      // UxForest.Own: the template frond tree / material and its shader
                foreach (var (n, t) in new[] { (OWN_TEMPLATE_TREE, "tree"), (OWN_TEMPLATE_MATERIAL, "material"), (OWN_SHADER, "shader") }) AddAsset(n, t);
            if (lv == null || !SPECIES_LEVEL.TryGetValue(lv.disc, out var rows)) return r;
            foreach (var (_, type, _) in rows)
            {
                Add(StockLevelOf(type));
                var t = UxStock.TreeType(type);
                if (t != null)
                {
                    Add(t.source); AddAsset(t.forest, "forest"); AddAsset(t.atlasD, "texture"); AddAsset(t.atlasN, "texture");
                    foreach (string a in t.assets) { int dot = a.LastIndexOf('.'); if (dot > 0) AddAsset(a.Substring(0, dot), a.Substring(dot + 1)); }
                }
                string b = Borrow(type);
                if (b != null) AddAsset(b, "collis");
            }
            return r;
        }

        /// stock_type_node(tname): a deep copy of the stock Type node (from its level's forest asset, md5 pinned).
        static UxElem StockTypeNode(UxStock stock, string tname)
        {
            var r = UxStock.TreeType(tname) ?? throw new UxException("stock tree type " + tname + " not in the stock-lib-trees pins");
            byte[] fb = stock.TreeGet(r.forest, "forest") ?? throw new UxException("stock forest " + r.forest + " not in the stock-lib-trees pins");
            foreach (var t in new UxBxml(fb).ToTree().Find("TreeTypes").FindAll("Type"))
                if (t.AttrStr("TreeAsset") == tname) return t.DeepCopy();
            throw new UxException(r.source + " has no tree type " + tname);
        }
        /// _stock_reader(ts): the base package first, then the stock-lib-trees pins.
        static Func<string, string, byte[]> StockReader(UxTrackSet ts, UxTemplateAssets TA, UxStock stock)
            => (n, t) =>
            {
                var a = ts.TryGet(n, t);
                if (a != null) return TA.Logical(a);
                return stock.TreeGet(n, t) ?? throw new UxException(n + "." + t + " in neither the base nor the stock-lib-trees");
            };

        /// _species_types(lv, root, tmap, bnames): appends the level's stock types to the base forest's TreeTypes. Returns the new type map, the
        /// record, the bush rules for place_v2 (null = BUSH_LEVEL as before) and the count of the base types (the indices that may still be retyped).
        static ((string un, string bt, string surf)[] tmap, JObj rec, Dictionary<string, BushRule> bush, int retypeOk) SpeciesTypes(UxStock stock, UxLevelRow lv, UxElem root,
            (string un, string bt, string surf)[] tmap, List<string> bnames, UxPaths paths)
        {
            var sp = SPECIES_LEVEL.TryGetValue(lv.disc, out var s0) ? s0 : new (string, string, string)[0];
            var spD = new Dictionary<string, (string type, string kind)>(StringComparer.Ordinal); foreach (var (u, t, k) in sp) spD[u] = (t, k);
            var tmD = new Dictionary<string, string>(StringComparer.Ordinal); foreach (var (u, _, s) in tmap) tmD[u] = s;
            var miss = new SortedSet<string>(StringComparer.Ordinal); foreach (var (u, _, _) in sp) if (!tmD.ContainsKey(u)) miss.Add(u);
            if (miss.Count > 0) throw new UxException("SPECIES_LEVEL[" + lv.disc + "] names Untamed types with no type map row: " + string.Join(", ", miss));
            var tt = root.Find("TreeTypes");
            var added = new List<string>(); var borrowed = new JObj();
            foreach (var (u, n, kind) in sp)
            {
                if (bnames.Contains(n) || added.Contains(n)) continue;
                if (StockLevelOf(n) == null) throw new UxException(n + " is neither a base type nor in STOCK_TYPES");
                var node = StockTypeNode(stock, n);
                string bc = Borrow(n);
                if (string.IsNullOrEmpty(node.AttrStr("CollisionFAsset")) && bc != null)
                {
                    node.attrs.Add(new UxAttr("CollisionMAsset", bc)); node.attrs.Add(new UxAttr("CollisionFAsset", bc));
                    borrowed.Set(n, bc);
                }
                tt.children.Add(node);
                added.Add(n);
            }
            var nmap = new (string, string, string)[tmap.Length];
            for (int i = 0; i < tmap.Length; i++) { var (u, bn, sn) = tmap[i]; nmap[i] = (u, spD.TryGetValue(u, out var v) ? v.type : bn, sn); }
            var bushK = new List<string>(); var bush = new Dictionary<string, BushRule>(StringComparer.Ordinal);
            foreach (var (u, n, k) in sp) if (k == "bush") { bushK.Add(u); bush[u] = new BushRule { bt = n, w = double.NaN, byHeight = !string.IsNullOrEmpty(tmD[u]) }; }
            Dictionary<string, BushRule> bl = null;
            if (bush.Count > 0)
            {
                bl = new Dictionary<string, BushRule>(StringComparer.Ordinal);
                bool hasBase = BUSH_LEVEL.TryGetValue(lv.disc, out var bt);
                if (hasBase) foreach (var (un, b, w) in bt) bl[un] = new BushRule { bt = b, w = w };
                if (!hasBase && tmD.ContainsKey("distributionBush")) bl["distributionBush"] = new BushRule { bt = BUSH_TYPE, w = double.NaN };
                foreach (var kv in bush) bl[kv.Key] = kv.Value;
                foreach (var (u, _, k) in sp) if (k == "tree") bl.Remove(u);
            }
            bushK.Sort(string.CompareOrdinal);
            var map = new JObj(); foreach (var (u, n, _) in sp) map.Set(u, n);
            var at = new JObj(); foreach (string n in added) at.Set(n, StockLevelOf(n));
            var rec = new JObj().Set("choice", "stock").Set("lib", paths.Templates("stock-lib-trees/index.json")).Set("lib_md5", UxStock.TREE_LIB_INDEX_MD5)
                .Set("map", map).Set("bushes", Strs(bushK)).Set("added_types", at).Set("collision_borrowed", borrowed);
            return (nmap, rec, bl, bnames.Count);
        }
        static List<object> Strs(IEnumerable<string> s) { var l = new List<object>(); foreach (string x in s) l.Add(x); return l; }

        static UxImage DecodeDxt(byte[] data)
        {
            var t = new UxPcTexture(data);
            var (_, w, h, f) = t.recs[0];
            string fm = UxTex.Fmt(f, UxTex.PC_DXT1) ? "DXT1" : UxTex.Fmt(f, UxTex.PC_DXT5) ? "DXT4_5" : UxTex.Fmt(f, new[] { (byte)'D', (byte)'X', (byte)'T', (byte)'3' }) ? "DXT2_3" : null;
            if (fm == null) throw new UxException("billboard atlas format " + UxTex.FmtText(f));
            int bpb = fm == "DXT1" ? 8 : 16, hb = h / 4, wb = w / 4;
            var blk = new byte[hb * wb * bpb]; Array.Copy(t.entries[0], blk, blk.Length);
            return UxTex.DecodeBlocks(new UxBlocks(blk, hb, wb, bpb), fm);
        }
        static void SetF(UxElem e, string name, double v)
        {
            float f = (float)v;
            foreach (var a in e.attrs)
                if (a.name == name) { var b = (byte[])a.raw.Clone(); UxBin.PutF32(b, 0, f); a.raw = b; return; }
            var nb = new byte[4]; UxBin.PutF32(nb, 0, f); e.attrs.Add(new UxAttr(name, 5, nb));
        }
        /// PIL Image.crop(box): the box's pixels, zero outside the image.
        static UxImage Crop(UxImage im, int l, int t, int r, int b)
        {
            int w = Math.Max(0, r - l), h = Math.Max(0, b - t), c = im.c;
            var o = new byte[w * h * c];
            for (int y = 0; y < h; y++)
            {
                int sy = t + y; if (sy < 0 || sy >= im.h) continue;
                for (int x = 0; x < w; x++)
                {
                    int sx = l + x; if (sx < 0 || sx >= im.w) continue;
                    Buffer.BlockCopy(im.data, (sy * im.w + sx) * c, o, (y * w + x) * c, c);
                }
            }
            return new UxImage(o, h, w, c);
        }
        static int PyRoundInt(double v) => (int)UxNp.Round(v);

        /// repack_atlas(types, atlas_imgs, short): the used types' frames in one atlas (a row per type, CELL px cells, 2 px inset); the Billboard
        /// uv attributes rewritten in place. -> (diffuse bytes, normal bytes, names, record). atlas: the source atlas pair (diffuse, normal) of
        /// each type, decoded by load when first needed and dropped after its last row (a row reads only its own atlas, so the output does
        /// not depend on it): only the atlases in use are alive, not all of them (4096 x 4096 is 64 MB decoded).
        static (byte[] d, byte[] n, string[] names, JObj rec) RepackAtlas(List<UxElem> types, List<(string d, string n)> atlas, Func<string, UxImage> load, string shortName)
        {
            var lastUse = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int r_ = 0; r_ < atlas.Count; r_++) { lastUse[atlas[r_].d] = 2 * r_; lastUse[atlas[r_].n] = 2 * r_ + 1; }
            var live = new Dictionary<string, UxImage>(StringComparer.Ordinal);
            var cnt = new List<int>();
            foreach (var t in types) { var c = t.Find("Billboard").AttrObj("count"); cnt.Add(c != null ? (int)UxBin.U32LE(c.raw, 0) : 8); }
            int mc = 0; foreach (int c in cnt) mc = Math.Max(mc, c);
            int W = 1 << CeilLog2(mc * CELL), H = 1 << CeilLog2(Math.Max(types.Count, 1) * CELL);
            var outs = new[] { new byte[H * W * 4], new byte[H * W * 4] };
            for (int i = 0; i < H * W; i++) { outs[1][4 * i] = 128; outs[1][4 * i + 1] = 128; outs[1][4 * i + 2] = 255; outs[1][4 * i + 3] = 0; }
            var rows = new List<object>();
            for (int r_ = 0; r_ < types.Count; r_++)
            {
                var t = types[r_]; var b = t.Find("Billboard");
                double u0 = F(b, "uStartOffset"), v0 = F(b, "vStartOffset"), us = F(b, "uScale"), vs = F(b, "vScale");
                double ust = b.AttrObj("uStep") != null ? F(b, "uStep") : us;
                for (int j = 0; j < 2; j++)
                {
                    string an = j == 0 ? atlas[r_].d : atlas[r_].n;
                    if (!live.TryGetValue(an, out var src)) live[an] = src = load(an);
                    int sh = src.h, sw = src.w;
                    for (int i = 0; i < cnt[r_]; i++)
                    {
                        int l = PyRoundInt((u0 + i * ust) * sw), tp = PyRoundInt(v0 * sh), rr = PyRoundInt((u0 + i * ust + us) * sw), bt = PyRoundInt((v0 + vs) * sh);
                        var cell = UxPil.Resize(Crop(src, l, tp, rr, bt), CELL - 4, CELL - 4, UxPil.Filter.Lanczos);
                        for (int y = 0; y < CELL - 4; y++)
                            Buffer.BlockCopy(cell.data, y * (CELL - 4) * 4, outs[j], ((r_ * CELL + 2 + y) * W + i * CELL + 2) * 4, (CELL - 4) * 4);
                    }
                    if (lastUse[an] == 2 * r_ + j) live.Remove(an);
                }
                SetF(b, "uStartOffset", 2.0 / W); SetF(b, "vStartOffset", (r_ * CELL + 2.0) / H);
                SetF(b, "uScale", (CELL - 4.0) / W); SetF(b, "vScale", (CELL - 4.0) / H); SetF(b, "uStep", (double)CELL / W);
                rows.Add(t.AttrStr("TreeAsset"));
            }
            var names = new[] { "UXF_" + shortName + "_BB_D", "UXF_" + shortName + "_BB_N" };
            FillUnderAlpha(outs, W, 0, 0, W, H);       // the unused cells: the mean of the whole atlas (their straight-alpha mips meet the used ones)
            long filled = 0;
            for (int r_ = 0; r_ < types.Count; r_++) for (int i = 0; i < cnt[r_]; i++) filled += FillUnderAlpha(outs, W, i * CELL, r_ * CELL, CELL, CELL);
            // straight alpha mips: the colour under the alpha test is the cell's own (FillUnderAlpha), so no premultiplied resize divides the
            // ringing of an almost transparent texel back up into a saturated colour
            byte[] dd = UxBase.TexBc(new UxImage(outs[0], H, W, 4), true, true), nn = UxBase.TexBc(new UxImage(outs[1], H, W, 4), true, true);
            var rec = new JObj().Set("size", new List<object> { (long)W, (long)H }).Set("cell", (long)CELL).Set("rows", rows).Set("names", Strs(names))
                .Set("fill", new JObj().Set("alpha_below", (long)BB_ALPHA_TEST).Set("texels", filled).Set("mips", "straight"));
            return (dd, nn, names, rec);
        }

        /// The billboard alpha test (Shaders/ReflexTreeBillboard.shader BBClip: round(sat(alpha x weight - 84 / 255) x 255) > 0.5): a texel with
        /// alpha below 85 is never drawn.
        public const int BB_ALPHA_TEST = 85;
        /// M14 follow-up: the texels of a w x h region of the atlas (a CELL x CELL cell, inset included) that the alpha test never draws get the mean colour
        /// of the drawn ones, in the diffuse (outs[0]) and the normal atlas (outs[1], by the diffuse alpha); alpha unchanged. The LANCZOS resize
        /// (premultiplied, as Pillow) leaves black under alpha 0 and saturated colours at alpha 1 - 3 (its ringing divided by the alpha), which
        /// the DXT5 colour endpoints of the edge blocks and the mips spread into the drawn texels: the coloured specks and the dark fringe of the
        /// converted billboards (Split Oak's hillside bushes). A stock atlas carries the foliage colour under its alpha the same way. Returns the
        /// texels changed (0 for a region with no drawn texel).
        static long FillUnderAlpha(byte[][] outs, int W, int left, int top, int w, int h)
        {
            var sum = new double[2, 3]; long n = 0;
            for (int y = top; y < top + h; y++)
                for (int x = left; x < left + w; x++)
                {
                    int p = 4 * (y * W + x);
                    if (outs[0][p + 3] < BB_ALPHA_TEST) continue;
                    for (int j = 0; j < 2; j++) for (int k = 0; k < 3; k++) sum[j, k] += outs[j][p + k];
                    n++;
                }
            if (n == 0) return 0;
            var mean = new byte[2, 3];
            for (int j = 0; j < 2; j++) for (int k = 0; k < 3; k++) mean[j, k] = (byte)UxNp.Clip(UxNp.Round(sum[j, k] / n), 0, 255);
            long changed = 0;
            for (int y = top; y < top + h; y++)
                for (int x = left; x < left + w; x++)
                {
                    int p = 4 * (y * W + x);
                    if (outs[0][p + 3] >= BB_ALPHA_TEST) continue;
                    for (int j = 0; j < 2; j++) for (int k = 0; k < 3; k++) outs[j][p + k] = mean[j, k];
                    changed++;
                }
            return changed;
        }
        static int CeilLog2(int v) { int e = 0; while ((1L << e) < v) e++; return e; }

        /// _species_finish(lv, root, T, ts, rec): keeps only the used types (indices remapped) and repacks their billboard frames into one atlas.
        /// Returns the remapped T, the kept Type nodes, and the atlas + the stock types' assets (registered before the forest asset).
        static (double[] T, List<UxElem> kept, UxAssetMap extra) SpeciesFinish(UxStock stock, UxTrackSet ts, UxTemplateAssets TA, UxLevelRow lv, UxElem root, double[] T, int nt,
            JObj rec, Action<string> log, OwnResult own = null)
        {
            var tt = root.Find("TreeTypes");
            var allt = tt.FindAll("Type");
            var usedSet = new SortedSet<int>(); for (int i = 0; i < nt; i++) usedSet.Add((int)T[8 * i]);
            var used = new List<int>(usedSet);
            var remap = new Dictionary<int, int>(); for (int i = 0; i < used.Count; i++) remap[used[i]] = i;
            T = (double[])T.Clone();
            for (int i = 0; i < nt; i++) T[8 * i] = remap[(int)T[8 * i]];
            var kept = new List<UxElem>(); foreach (int i in used) kept.Add(allt[i]);
            var ch = new List<UxElem>(); foreach (var c in tt.children) if (c.tag != "Type") ch.Add(c); ch.AddRange(kept); tt.children = ch;
            foreach (var a in tt.attrs) if (a.name == "numTypes") { var b = (byte[])a.raw.Clone(); UxBin.PutU32(b, 0, (uint)kept.Count); a.raw = b; }
            var ba = root.Find("BillboardAtlas");
            string bd = ba.AttrStr("diffuse"), bn = ba.AttrStr("normal");
            var added = (JObj)rec.Get("added_types");
            UxImage Img(string name)
            {
                if (name.StartsWith("own:", StringComparison.Ordinal)) { var o = own.atlas[name.Substring(6)]; return name[4] == 'd' ? o.d : o.n; }
                var a = ts.TryGet(name, "texture");
                byte[] b = a != null ? TA.Logical(a) : stock.TreeGet(name, "texture") ?? throw new UxException("billboard atlas " + name + " in neither the base nor the stock-lib-trees");
                return DecodeDxt(b);
            }
            var atlas = new List<(string, string)>();
            foreach (var t in kept)
            {
                string n = t.AttrStr("TreeAsset");
                if (own != null && own.atlas.ContainsKey(n)) { atlas.Add(("own:d:" + n, "own:n:" + n)); continue; }     // UxForest.Own: its rendered row
                var tr = added.Get(n) != null ? UxStock.TreeType(n) : null;
                atlas.Add(tr != null ? (tr.atlasD, tr.atlasN) : (bd, bn));
            }
            var (db, nb, names, arec) = RepackAtlas(kept, atlas, Img, lv.shortName);
            foreach (var a in ba.attrs) { if (a.name == "diffuse") { a.str = names[0]; a.raw = null; a.type = 1; } else if (a.name == "normal") { a.str = names[1]; a.raw = null; a.type = 1; } }
            var extra = new UxAssetMap();
            extra.Set(names[0], "texture", db, "ux_forest", "repacked billboard atlas (diffuse) of the used tree types");
            extra.Set(names[1], "texture", nb, "ux_forest", "repacked billboard atlas (normal) of the used tree types");
            var borrowed = (JObj)rec.Get("collision_borrowed");
            foreach (var t in kept)
            {
                string n = t.AttrStr("TreeAsset");
                if (added.Get(n) == null) continue;
                foreach (string key in UxStock.TreeType(n).assets)
                {
                    int dot = key.LastIndexOf('.'); string an = key.Substring(0, dot), ty = key.Substring(dot + 1);
                    if (!extra.Has(an, ty)) extra.Set(an, ty, stock.TreeGet(an, ty), "stock-lib-trees", "stock " + n + " (" + added.Get(n) + ")");
                }
                if (borrowed.Get(n) is string c && !extra.Has(c, "collis"))
                    extra.Set(c, "collis", stock.TreeGet(c, "collis"), "stock-lib-trees", "stock collision borrowed by " + n);
            }
            if (own != null) foreach (var kv in own.assets) if (!extra.Has(kv.Key.name, kv.Key.type)) extra[kv.Key] = kv.Value;
            var tk = new List<object>(); foreach (var t in kept) tk.Add(t.AttrStr("TreeAsset"));
            rec.Set("types_kept", tk).Set("atlas", arec).Set("atlas_bytes", new List<object> { (long)db.Length, (long)nb.Length });
            var tkS = new List<string>(); foreach (object o in tk) tkS.Add((string)o);
            var sz = (List<object>)arec.Get("size");
            log?.Invoke("forest species stock: " + kept.Count + " types kept (" + string.Join(", ", tkS) + "), atlas " + sz[0] + "x" + sz[1] + " (" + db.Length + " + " + nb.Length +
                " B), " + (extra.Count - 2) + " stock assets");
            return (T, kept, extra);
        }
    }
}
