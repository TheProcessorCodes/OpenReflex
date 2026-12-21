// MX vs ATV Untamed converter, nationals (DESIGN 24): the port of the Python reference converter's ux_national.py, the helpers that put an
// Untamed outdoor *_WORLD level into the frame of a stock Reflex national (a 2,048 or 4,096 px x 1 ft heightfield centred on the origin).
// The crop is the level's UxCommon.LevelHf row (size, centre); the whole level is moved by -centre (UxCommon.SrcShift): the scene entities
// (UxCommon.ShiftScene), the trncol and terrain vertices (ShiftCropTerrain, here), the race line points (ShiftTdf, here) and the water.
// Trncol triangles that do not reach the HF square (+ CROP_MARGIN_FT) are dropped, so every HF check works on the cropped world as on a
// stadium. Every function is a no-op (returns its input) for a level without a LevelHf row: the stadium pipeline never changes here.
//   UxNational.ShiftCropTerrain(T, C, lv)   shift_crop_terrain: in place on the render terrain and the trncol; the crop record
//   UxNational.InnerMask(P, I, lv, inset)   inner_mask: per triangle, all three vertices inside the HF square minus the inset
//   UxNational.ShiftTdf(data, lv)           shift_tdf: every world x / z of a tdf07 (or Reflex tdf) moved by src_shift; y untouched
//   UxNational.UnlinkSections(data, ids)    unlink_sections: --tdf-unlink-sections S (sections made unlinked kind-2 side sections)
//   UxNational.EdgePull(data, specs)        edge_pull: --tdf-edge-pull S:N0-N1:L|R=FT (a node edge pulled toward the node centre)
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// ux_national.py.
    public static class UxNational
    {
        /// CROP_MARGIN_FT: trncol triangles whose xz box reaches the HF square + this margin are kept.
        public const double CROP_MARGIN_FT = 48.0;

        /// active(lv): the level has a src_shift (a national with a LevelHf row).
        public static bool Active(UxLevelRow lv)
        {
            if (lv == null) return false;
            var (dx, dz) = UxCommon.SrcShift(lv);
            // a free ride world is in the world frame with no shift at all (centre 0, 0): active all the same (the crop record, the checks)
            // an event course is a national crop even when its square is centred on the world (lakewood-opx1: the whole world at 2 ft, shift 0, 0)
            return !(dx == 0.0 && dz == 0.0) || UxCommon.IsFrWorld(lv) || UxCommon.IsEventTrack(lv);
        }

        /// half(lv): half the HF square, ft.
        public static double Half(UxLevelRow lv) => UxCommon.HfExtent(lv) / 2.0;

        // ================================================================================================ terrain
        /// shift_crop_terrain(T, C, lv): shifts the render terrain T (every material's pos) and the trncol C (verts, plane d) by src_shift and
        /// crops C to the triangles that reach the HF square + CROP_MARGIN_FT. In place, once per object (shifted flags); returns C's crop record
        /// (C._ux_crop: src_shift, half_ft, margin_ft, tris_before, tris_after), or null (a stadium, or C null or already shifted).
        public static JObj ShiftCropTerrain(UxTerrainMesh T, UxTrnCol C, UxLevelRow lv)
        {
            if (!Active(lv)) return null;
            var (dx, dz) = UxCommon.SrcShift(lv);
            if (T != null && !T.shifted)
            {
                foreach (var m in T.materials)
                {
                    var p = (double[])m.pos.Clone();
                    for (int i = 0; i + 2 < p.Length; i += 3) { p[i] += dx; p[i + 2] += dz; }
                    m.pos = p;
                }
                T.shifted = true;
            }
            JObj info = null;
            if (C != null && !C.shifted)
            {
                int n0 = C.tris.Length / 3;
                var V = (double[])C.verts.Clone();
                for (int i = 0; i + 2 < V.Length; i += 3) { V[i] += dx; V[i + 2] += dz; }
                int[] I = C.tris;
                double h = Half(lv) + CROP_MARGIN_FT;
                if (UxCommon.IsFrWorld(lv)) h = double.MaxValue;      // a free ride world keeps the whole trncol: the ground past the square is terrain parts
                var keep = new bool[n0]; int nk = 0;
                for (int t = 0; t < n0; t++)
                {
                    int a = 3 * I[3 * t], b = 3 * I[3 * t + 1], c = 3 * I[3 * t + 2];
                    double lox = Math.Min(Math.Min(V[a], V[b]), V[c]), hix = Math.Max(Math.Max(V[a], V[b]), V[c]);
                    double loz = Math.Min(Math.Min(V[a + 2], V[b + 2]), V[c + 2]), hiz = Math.Max(Math.Max(V[a + 2], V[b + 2]), V[c + 2]);
                    keep[t] = hix >= -h && lox <= h && hiz >= -h && loz <= h;
                    if (keep[t]) nk++;
                }
                var tris = new int[3 * nk]; var flags = new uint[nk]; var pl = new double[4 * nk];
                for (int t = 0, k = 0; t < n0; t++)
                {
                    if (!keep[t]) continue;
                    Array.Copy(I, 3 * t, tris, 3 * k, 3); flags[k] = C.flags[t]; Array.Copy(C.planes, 4 * t, pl, 4 * k, 4);
                    // d of the moved plane: -(pl[:, :3] * V[tris[:, 0]]).sum(1) (a 3-element row sum: left to right from 0)
                    int v0 = 3 * tris[3 * k];
                    double s = 0.0; s += pl[4 * k] * V[v0]; s += pl[4 * k + 1] * V[v0 + 1]; s += pl[4 * k + 2] * V[v0 + 2];
                    pl[4 * k + 3] = -s;
                    k++;
                }
                C.verts = V; C.tris = tris; C.flags = flags; C.planes = pl; C.ntris = nk;
                if (V.Length > 0)
                {
                    var mn = new[] { V[0], V[1], V[2] }; var mx = new[] { V[0], V[1], V[2] };
                    for (int i = 3; i < V.Length; i += 3)
                        for (int c = 0; c < 3; c++) { if (V[i + c] < mn[c]) mn[c] = V[i + c]; if (V[i + c] > mx[c]) mx[c] = V[i + c]; }
                    C.bmin = mn; C.bmax = mx;
                }
                C.shifted = true;
                C.crop = new JObj().Set("src_shift", new List<object> { dx, dz }).Set("half_ft", Half(lv)).Set("margin_ft", CROP_MARGIN_FT)
                    .Set("tris_before", (long)n0).Set("tris_after", (long)nk);
                info = C.crop;
            }
            if (T != null && C != null) AlignRender(T, C);
            return info;
        }

        /// align_render(T, C): Lakewood's whole render mesh sits a constant (-0.0002, 0, -0.0627) ft off its trncol, so no trncol triangle matched
        /// a render triangle (keys round at 1/64 ft). Only when under half the trncol vertices have an exact render vertex (every other level:
        /// about all of them, so nothing changes) is the render mesh moved by the median nearest-vertex offset: P = the used trncol vertices
        /// (np.unique order), every max(1, len(P) // 20000)-th of them queried against all render vertices (cKDTree, k = 1), r = nearest - P,
        /// off = np.median(r, 0); kept only when the 99th percentile of max|r - off| per point is under 1e-3 ft and |off| < 1 ft. In place,
        /// once per T (T.aligned); the offset is T.renderOffset (_ux_render_offset; null when the mesh was not moved).
        static void AlignRender(UxTerrainMesh T, UxTrnCol C)
        {
            if (T.aligned || C.verts.Length == 0) return;
            T.aligned = true;
            T.renderOffset = null;
            int nv = 0; foreach (var m in T.materials) nv += m.pos.Length / 3;
            if (nv == 0) return;
            var have = new HashSet<long>();
            foreach (var m in T.materials) for (int i = 0; i + 2 < m.pos.Length; i += 3) have.Add(Key(m.pos, i));
            // used = np.unique(C.tris.ravel()) when there are triangles, else every vertex
            int nC = C.verts.Length / 3; var used = new bool[nC]; int nu = 0;
            if (C.tris.Length > 0) { foreach (int v in C.tris) if (!used[v]) { used[v] = true; nu++; } }
            else { for (int v = 0; v < nC; v++) used[v] = true; nu = nC; }
            long hit = 0;
            for (int v = 0; v < nC; v++) if (used[v] && have.Contains(Key(C.verts, 3 * v))) hit++;
            if ((double)hit / nu >= 0.5) return;
            // V = np.concatenate of every material's pos (material order)
            var V = new double[3 * nv]; int at = 0;
            foreach (var m in T.materials) { Array.Copy(m.pos, 0, V, at, m.pos.Length - m.pos.Length % 3); at += m.pos.Length / 3 * 3; }
            var grid = new UxImaging.PointGrid(V);
            int step = Math.Max(1, nu / 20000), ns = (nu + step - 1) / step;
            var r = new double[3][] { new double[ns], new double[ns], new double[ns] };
            var idx = new int[1]; var d2 = new double[1];
            for (int v = 0, j = 0, k = 0; v < nC; v++)
            {
                if (!used[v]) continue;
                if (j++ % step != 0) continue;
                double px = C.verts[3 * v], py = C.verts[3 * v + 1], pz = C.verts[3 * v + 2];
                grid.Query(px, py, pz, 1, idx, d2);
                int q = 3 * idx[0];
                r[0][k] = V[q] - px; r[1][k] = V[q + 1] - py; r[2][k] = V[q + 2] - pz;
                k++;
            }
            var off = new double[3];
            for (int c = 0; c < 3; c++) off[c] = UxImaging.MedianInPlace((double[])r[c].Clone());
            var dev = new double[ns];
            for (int k = 0; k < ns; k++)
                dev[k] = Math.Max(Math.Max(Math.Abs(r[0][k] - off[0]), Math.Abs(r[1][k] - off[1])), Math.Abs(r[2][k] - off[2]));
            Array.Sort(dev);
            double offMax = Math.Max(Math.Max(Math.Abs(off[0]), Math.Abs(off[1])), Math.Abs(off[2]));
            if (UxImaging.PercentileSorted(dev, 99) >= 1e-3 || offMax >= 1.0) return;
            foreach (var m in T.materials)
            {   // m.pos - off.astype(float64): a new array
                var p = (double[])m.pos.Clone();
                for (int i = 0; i + 2 < p.Length; i += 3) { p[i] -= off[0]; p[i + 1] -= off[1]; p[i + 2] -= off[2]; }
                m.pos = p;
            }
            T.renderOffset = off;
        }
        /// keys(X): np.round(X * 64).astype(int64), then k0 * 1000003^2 + k1 * 1000003 + k2 (int64, wrapping as numpy does).
        static long Key(double[] X, int i)
        {
            unchecked
            {
                long k0 = (long)Math.Round(X[i] * 64, MidpointRounding.ToEven), k1 = (long)Math.Round(X[i + 1] * 64, MidpointRounding.ToEven), k2 = (long)Math.Round(X[i + 2] * 64, MidpointRounding.ToEven);
                const long M = 1000003;
                return k0 * (M * M) + k1 * M + k2;
            }
        }

        /// inner_mask(P, I, lv, inset): per triangle, all three vertices inside the HF square minus `inset` ft (all true for a stadium). A
        /// triangle that crosses the HF edge is still rasterised into the HF; only the checks skip it (their samples past the edge would read
        /// the clamped border). P: (n, 3) flat, I: (m, 3) flat.
        public static bool[] InnerMask(double[] P, int[] I, UxLevelRow lv, double inset = 1.0)
        {
            int m = I.Length / 3;
            var o = new bool[m];
            if (!Active(lv)) { for (int t = 0; t < m; t++) o[t] = true; return o; }
            double h = Half(lv) - inset;
            for (int t = 0; t < m; t++)
            {
                bool all = true;
                for (int k = 0; k < 3 && all; k++)
                {
                    int v = 3 * I[3 * t + k];
                    all = Math.Abs(P[v]) <= h && Math.Abs(P[v + 2]) <= h;
                }
                o[t] = all;
            }
            return o;
        }

        // ================================================================================================ tdf
        /// _XZ_VEC_IDS: node centre / inner edges / outer edges (vec3 x y z).
        static readonly uint[] XZ_VEC_IDS = { 21, 22, 23, 44, 45 };
        /// _LINE_IDS: the 48-byte line records (pos x y z at +0).
        static readonly uint[] LINE_IDS = { 8, 9, 10, 35, 43 };
        /// _EXTENT_IDS: globals 1 / 2 = the grid box max / min corner (a stock national's (1024, 1, 1024) / (-1024, 0, -1024); core block
        /// +0x100 / +0x110); 3 = its size (unchanged).
        static readonly uint[] EXTENT_IDS = { 1, 2 };

        /// shift_tdf(data, lv): a tdf07 (or a Reflex tdf) with every world x / z moved by src_shift: node items 21, 22, 23, 44, 45, line records
        /// 8, 9, 10, 35, 43 and globals 1 / 2, repacked as big-endian float32 (the Reflex size word, when present, is kept). The input itself
        /// for a stadium.
        public static byte[] ShiftTdf(byte[] data, UxLevelRow lv)
        {
            if (!Active(lv)) return data;
            var (dx, dz) = UxCommon.SrcShift(lv);
            int b = UxTdf07.Detect(data) == "reflex" ? 4 : 0;
            var out_ = (byte[])data.Clone();
            long p = b + 24 + (long)UxBin.U32BE(data, b + 20);
            while (p + 8 <= data.Length)
            {
                uint i = UxBin.U32BE(data, (int)p), s = UxBin.U32BE(data, (int)p + 4);
                long L = s == UxTdf07.VEC3 ? 12 : s;
                int q = (int)(p + 8);
                bool vec = (Array.IndexOf(XZ_VEC_IDS, i) >= 0 || Array.IndexOf(EXTENT_IDS, i) >= 0) && s == UxTdf07.VEC3;
                bool line = !vec && Array.IndexOf(LINE_IDS, i) >= 0 && s == 48;
                if (vec || line)
                {
                    double x = UxBin.F32BE(data, q), z = UxBin.F32BE(data, q + 8);
                    UxBin.PutF32(out_, q, (float)(x + dx), true);
                    UxBin.PutF32(out_, q + 8, (float)(z + dz), true);
                }
                p = q + L;
            }
            return out_;
        }

        /// unlink_sections(data, ids): --tdf-unlink-sections. A Reflex tdf (size word) with the sections `ids` turned into unlinked side sections:
        /// section kind (field 17) 2, their own predecessor / successor lists emptied (fields 12 / 15 = 0, no 14 / 16 items) and every 14 / 16
        /// link of the other sections pointing at them removed (counts 12 / 15 lowered, the entries left re-indexed). Node data is untouched.
        /// Why (Sutherlin): its section 4 forks into two kind-0 lap sections (2 and 3) that rejoin section 26; G5 (the lap length) is the route
        /// through 3, section 2 a 281 ft shorter cut. Every Untamed side line is already such an unlinked kind-2 island, as stock nationals keep
        /// their side lines. Record: {sections (sorted, unique), removed_links [[section, field, target], ...]}.
        public static byte[] UnlinkSections(byte[] data, IEnumerable<int> ids, out JObj record)
        {
            var set = new SortedSet<int>(ids);
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            var removed = new List<object>();
            var sl = new List<object>(); foreach (int i in set) sl.Add((long)i);
            record = new JObj().Set("sections", sl).Set("removed_links", removed);
            foreach (int i in set) if (i < 0 || i >= secs.Count) throw new UxException("section " + i + " not in the tdf (" + secs.Count + " sections)");
            for (int si = 0; si < secs.Count; si++)
            {
                var f = secs[si].fields;
                var kept = new List<UxTdfItem>();
                foreach (var it in f)
                {
                    if (it.id == 14 || it.id == 16)
                    {
                        uint b = UxBin.U32BE(it.raw, 4);
                        if (set.Contains(si) || set.Contains((int)b)) { removed.Add(new List<object> { (long)si, (long)it.id, (long)b }); continue; }
                    }
                    kept.Add(it);
                }
                uint n14 = 0, n16 = 0; foreach (var it in kept) { if (it.id == 14) n14++; else if (it.id == 16) n16++; }
                var nw = new List<UxTdfItem>(); uint k14 = 0, k16 = 0;
                foreach (var it0 in kept)
                {
                    var it = it0;
                    if (it.id == 14 || it.id == 16)
                    {   // (list index, section): re-index the entries left
                        uint b = UxBin.U32BE(it.raw, 4);
                        var raw = new byte[8]; UxBin.PutU32(raw, 0, it.id == 14 ? k14 : k16, true); UxBin.PutU32(raw, 4, b, true);
                        it = new UxTdfItem(it.id, it.size, raw);
                        if (it.id == 14) k14++; else k16++;
                    }
                    if (it.id == 12) it = new UxTdfItem(12, it.size, U32Raw(n14));
                    else if (it.id == 15) it = new UxTdfItem(15, it.size, U32Raw(n16));
                    else if (it.id == 17 && set.Contains(si)) it = new UxTdfItem(17, it.size, U32Raw(2));
                    nw.Add(it);
                }
                f.Clear(); f.AddRange(nw);
            }
            byte[] o = UxTdf07.Join(sp.hdr, sp.path, UxTdf07.Flatten(glob, secs), sp.Reflex);
            var sp2 = UxTdf07.Split(o);
            var probs = UxTdf07.WalkCheck(sp2.hdr, sp2.items);
            if (probs.Count > 0) throw new UxException("unlinked tdf fails the walk check: " + string.Join("; ", probs));
            return o;
        }
        static byte[] U32Raw(uint v) { var r = new byte[4]; UxBin.PutU32(r, 0, v, true); return r; }

        /// edge_pull(data, specs): --tdf-edge-pull S:N0-N1:L|R=FT. Moves the left (22 / 44) or right (23 / 45) edge point of section S nodes
        /// N0..N1 toward the node centre (21) by FT ft, never closer than 2 ft to it; y kept. Why (Clearwater): Untamed's line keeps a corridor
        /// half 44 ft wide on the right over a plateau whose side drops 25 ft just past it; the AI's outer lanes ran to the brink. A Reflex tdf
        /// (size word) in; the edited tdf and the record [[S, node, side, L, new L], ...] (L rounded to 0.01 ft) out.
        public static byte[] EdgePull(byte[] data, IEnumerable<string> specs, out List<object> record)
        {
            var sp = UxTdf07.Split(data);
            UxTdf07.Structure(sp.items, out var glob, out var secs);
            var rec = new List<object>();
            foreach (string spec in specs)
            {
                string[] parts = spec.Split(':');
                if (parts.Length != 3) throw new UxException("--tdf-edge-pull '" + spec + "'");
                int s_ = int.Parse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                string[] rng = parts[1].Split('-');
                if (rng.Length != 2) throw new UxException("--tdf-edge-pull '" + spec + "'");
                int n0 = int.Parse(rng[0], CultureInfo.InvariantCulture), n1 = int.Parse(rng[1], CultureInfo.InvariantCulture);
                string[] sf = parts[2].Split('=');
                if (sf.Length != 2) throw new UxException("--tdf-edge-pull '" + spec + "'");
                string side = sf[0].ToUpperInvariant(); double ft = UxJson.ParseDouble(sf[1]);
                uint[] ids = side == "L" ? new uint[] { 22, 44 } : side == "R" ? new uint[] { 23, 45 } : null;
                if (ids == null || s_ < 0 || s_ >= secs.Count) throw new UxException("--tdf-edge-pull '" + spec + "'");
                for (int ni = n0; ni <= n1; ni++)
                {
                    var node = secs[s_].nodes[ni];
                    var c = UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(node), 21));
                    for (int k = 0; k < node.Count; k++)
                    {
                        var it = node[k];
                        if (Array.IndexOf(ids, it.id) < 0 || it.raw.Length != 12) continue;
                        var p = UxTdf07.Vec3(it.raw);
                        double ddx = p[0] - c[0], ddz = p[2] - c[2];
                        double L = Math.Sqrt(ddx * ddx + ddz * ddz);           // np.hypot (sqrt(x * x + y * y), every step rounded)
                        double nl = Math.Max(2.0, L - ft);
                        double f = L > 0 ? nl / L : 0.0;
                        double qx = c[0] + ddx * f, qz = c[2] + ddz * f;
                        var raw = new byte[12];
                        UxBin.PutF32(raw, 0, (float)qx, true); UxBin.PutF32(raw, 4, (float)p[1], true); UxBin.PutF32(raw, 8, (float)qz, true);
                        node[k] = new UxTdfItem(it.id, it.size, raw);
                        if (it.id == ids[0]) rec.Add(new List<object> { (long)s_, (long)ni, side, UxNp.PyRound(L, 2), UxNp.PyRound(nl, 2) });
                    }
                }
            }
            byte[] o = UxTdf07.Join(sp.hdr, sp.path, UxTdf07.Flatten(glob, secs), sp.Reflex);
            var sp2 = UxTdf07.Split(o);
            var probs = UxTdf07.WalkCheck(sp2.hdr, sp2.items);
            if (probs.Count > 0) throw new UxException("edge-pulled tdf fails the walk check: " + string.Join("; ", probs));
            record = rec;
            return o;
        }
        // ================================================================================================ the ridable area (a freestyle world)
        /// How far (ft) a far-scenery model's drawn box may reach into the square: the level stage chose them by their placed surface wholly
        /// outside the square inset by UxLevel.OUTSIDE_INSET_FT; the model header's box is a little larger than the surface's.
        public const double FAR_REACH_TOL_FT = 4.0;

        /// ridable_check (UNTAMED_FMX_OUTDOOR.md section 7): on a freestyle world the ridable area is the HF square. Over the final scene
        /// (every sub-scene's entities, assets read by name and type through `read`), the level record (level.json) and the entities stage's
        /// record (entities.json):
        ///   1. every entity with a collision asset (FemaleCollisionAsset other than Editor_Default) reaches the square: the xz box of its
        ///      placed collision overlaps it (how far it reaches past the edge is recorded, not gated: the trncol parts reach 48 ft past it);
        ///   2. no far-scenery entity (level.json far_scenery, rule '+farscenery') carries collision, and its drawn model box reaches at most
        ///      FAR_REACH_TOL_FT into the square;
        ///   3. every Untamed collision entity the level stage kept (not far scenery) that is drawn carries its collision, but those
        ///      --render-only names (renderOnly) on purpose.
        /// With the reset region (level.json fmx_reset, UxFmxBounds: Untamed's freestyle crowd areas; section 8): 1. no collision lies wholly
        /// out of reach inside it (physics props there are counted: a dynamic object keeps its physics); 4. the region's asset (boundaryTdf)
        /// is in the track and holds the record's triangles; no entity the level stage moved into it ('+inreset') carries collision.
        /// Each violation goes to `problems`; the record holds the counts.
        public static JObj RidableCheck(UxLevelRow lv, IEnumerable<UxSubScene> subs, Func<string, string, byte[]> read, JObj levelDoc, JObj entDoc,
            ICollection<long> renderOnly, List<string> problems, string boundaryTdf = null)
        {
            double h = Half(lv);
            var rec = new JObj().Set("half_ft", h);
            var bounds = UxFmxBounds.FromRecord(levelDoc.Get("fmx_reset") as JObj);
            if (UxCommon.IsFmxWorld(lv) && !UxCommon.IsFrWorld(lv) && bounds == null) problems.Add("ridable check: level.json has no fmx_reset (the freestyle reset region)");
            // ---- 1. collision in the scene
            long nColl = 0, inside = 0, crossing = 0, physicsBeyond = 0; double maxOver = 0.0; string maxOverName = null;
            var byType = new SortedDictionary<string, long>(StringComparer.Ordinal); var outside = new List<object>(); var unread = new SortedSet<string>(StringComparer.Ordinal);
            var cache = new Dictionary<string, double[]>(StringComparer.Ordinal);       // collis name -> local points (x, y, z ...)
            var sceneById = new Dictionary<long, List<UxElem>>();
            foreach (var sub in subs)
                foreach (var e in sub.Entities())
                {
                    long id = EntityIdOf(e);
                    if (!sceneById.TryGetValue(id, out var l)) { l = new List<UxElem>(); sceneById[id] = l; }
                    l.Add(e);
                    string fem = AssetName(e, "FemaleCollisionAsset");
                    if (string.IsNullOrEmpty(fem) || fem == "Editor_Default") continue;
                    nColl++;
                    string ns = UxPcScene.Ns(e); byType[ns] = (byType.TryGetValue(ns, out long c0) ? c0 : 0) + 1;
                    if (!cache.TryGetValue(fem, out double[] pts)) { pts = CollisPoints(read(fem, "collis")); cache[fem] = pts; }
                    if (pts == null) { unread.Add(fem); continue; }
                    if (pts.Length == 0) { inside++; continue; }          // an empty kind-15 primitive list: no extent to place
                    var b = XzBox(pts, MatrixOf(e));
                    if (bounds != null && ns == "PhysicsRSData" && bounds.BoxUnreachable(b[0], b[1], b[2], b[3]))
                    {   // a physics prop inside the reset region, out of reach (signs, cones): a dynamic object keeps its physics (it cannot
                        // become a static render-only model the way CollisionRSData does); counted (section 8)
                        physicsBeyond++;
                        continue;
                    }
                    bool fr = UxCommon.IsFrWorld(lv);       // a free ride world is ridable past the square: outside = off the Untamed world
                    if (fr && !UxCommon.OutsideFrWorld(lv, b[0], b[1], b[2], b[3])) { if (b[1] < -h || b[0] > h || b[3] < -h || b[2] > h) crossing++; else inside++; continue; }
                    if (b[1] < -h || b[0] > h || b[3] < -h || b[2] > h || bounds != null && bounds.BoxUnreachable(b[0], b[1], b[2], b[3]))
                    {
                        outside.Add(NameOf(e) + " (" + ns + ", " + fem + "): x " + UxImaging.PyFixed(b[0], 1) + ".." + UxImaging.PyFixed(b[1], 1) + ", z " +
                            UxImaging.PyFixed(b[2], 1) + ".." + UxImaging.PyFixed(b[3], 1));
                        continue;
                    }
                    double over = Math.Max(Math.Max(b[1] - h, -h - b[0]), Math.Max(b[3] - h, -h - b[2]));
                    if (over > 0) { crossing++; if (over > maxOver) { maxOver = over; maxOverName = NameOf(e); } } else inside++;
                }
            foreach (string n in unread) problems.Add("ridable check: collision " + n + " cannot be read");
            foreach (object o in outside) problems.Add("ridable check: collision wholly outside the ridable " + (bounds != null ? "area (square, out of the reset region's reach)" : "square") + ": " + o);
            var bt = new JObj(); foreach (var kv in byType) bt.Set(kv.Key, kv.Value);
            rec.Set("collision", new JObj().Set("entities", nColl).Set("by_type", bt).Set("inside", inside).Set("crossing_edge", crossing)
                .Set("max_past_edge_ft", UxNp.PyRound(maxOver, 1)).Set("max_past_edge_entity", maxOverName).Set("outside", outside).Set("unread", (long)unread.Count));
            // ---- the level stage's and the entities stage's records
            var far = new HashSet<long>(); var keptColl = new SortedSet<long>(); var beyond = new SortedSet<long>();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                var j = UxJson.Obj(eo); string cls = j.Get("cls") as string;
                if (cls != "keep" && cls != "demote") continue;
                long uid = UxJson.Int(j.Get("id"));
                if (j.Get("far_scenery") is bool fs && fs) far.Add(uid);
                else if (j.Get("in_reset") is bool bbo && bbo) beyond.Add(uid);
                else if (j.Get("collision") is bool co && co) keptColl.Add(uid);
            }
            var specsOf = new Dictionary<long, List<JObj>>();
            foreach (object so in UxJson.Arr(entDoc.Get("entities")))
            {
                var sp = UxJson.Obj(so); var src = sp.Get("source") as JObj;
                if (src == null || !src.Has("id") || src.Get("id") == null) continue;
                long uid = UxJson.Int(src.Get("id"));
                if (!specsOf.TryGetValue(uid, out var l)) { l = new List<JObj>(); specsOf[uid] = l; }
                l.Add(sp);
            }
            // ---- 2. far scenery
            long farSpecs = 0, farDrawn = 0, farColl = 0; double maxReach = 0.0; string maxReachName = null;
            var mcache = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (long uid in far)
            {
                if (!specsOf.TryGetValue(uid, out var l)) continue;
                foreach (var sp in l)
                {
                    farSpecs++;
                    if (sp.Get("collision") is bool sc && sc) { farColl++; problems.Add("ridable check: far scenery " + sp.Get("name") + " (" + uid + ") has collision"); }
                    if (!sceneById.TryGetValue(UxJson.Int(sp.Get("id")), out var es)) continue;
                    foreach (var e in es)
                    {
                        farDrawn++;
                        if (!string.IsNullOrEmpty(AssetName(e, "FemaleCollisionAsset"))) { farColl++; problems.Add("ridable check: far scenery " + NameOf(e) + " carries a collision asset in the scene"); }
                        string mn = AssetName(e, "ModelAsset");
                        if (string.IsNullOrEmpty(mn)) continue;
                        if (!mcache.TryGetValue(mn, out double[] corners)) { corners = ModelCorners(read(mn, "model")); mcache[mn] = corners; }
                        if (corners == null) { problems.Add("ridable check: model " + mn + " cannot be read"); continue; }
                        var b = XzBox(corners, MatrixOf(e));
                        double reach = Math.Min(Math.Min(b[1] + h, h - b[0]), Math.Min(b[3] + h, h - b[2]));     // > 0: the box overlaps the square by this much
                        if (reach > maxReach) { maxReach = reach; maxReachName = NameOf(e); }
                    }
                }
            }
            if (maxReach > FAR_REACH_TOL_FT && !UxCommon.IsFrWorld(lv))
                problems.Add("ridable check: far scenery " + maxReachName + " is drawn " + UxImaging.PyFixed(maxReach, 1) + " ft into the ridable square (> " + UxImaging.PyFixed(FAR_REACH_TOL_FT, 0) + ")");
            rec.Set("far_scenery", new JObj().Set("untamed_entities", (long)far.Count).Set("converted", farSpecs).Set("drawn", farDrawn).Set("with_collision", farColl)
                .Set("max_reach_into_square_ft", UxNp.PyRound(maxReach, 1)).Set("max_reach_entity", maxReachName).Set("tolerance_ft", FAR_REACH_TOL_FT));
            // ---- 3. the kept collision entities keep their collision
            long withColl = 0, leftOut = 0, ro = 0; var lost = new List<object>();
            foreach (long uid in keptColl)
            {
                if (!specsOf.TryGetValue(uid, out var l) || l.Count == 0) { leftOut++; continue; }
                bool any = false; foreach (var sp in l) if (sp.Get("collision") is bool sc && sc) any = true;
                if (any) { withColl++; continue; }
                if (renderOnly != null && renderOnly.Contains(uid)) { ro++; continue; }
                if (l[0].Get("source") is JObj s0 && s0.Get("empty_collision") is bool ec && ec) { ro++; continue; }     // UxEntities: an empty kind-15 list (free ride mesh worlds)
                lost.Add(l[0].Get("name") + " (" + uid + ")");
            }
            foreach (object o in lost) problems.Add("ridable check: " + o + " is drawn without its collision");
            rec.Set("kept_collision", new JObj().Set("untamed_entities", (long)keptColl.Count).Set("with_collision", withColl).Set("render_only", ro)
                .Set("left_out", leftOut).Set("lost", lost));
            // ---- 4. the reset region (a freestyle world)
            bool boundsOk = true;
            if (bounds != null)
            {
                long bSpecs = 0, bColl = 0;
                foreach (long uid in beyond)
                {
                    if (!specsOf.TryGetValue(uid, out var l)) continue;
                    foreach (var sp in l)
                    {
                        bSpecs++;
                        if (sp.Get("collision") is bool sc && sc) { bColl++; problems.Add("ridable check: " + sp.Get("name") + " (" + uid + ") inside the reset region has collision"); }
                        if (!sceneById.TryGetValue(UxJson.Int(sp.Get("id")), out var es)) continue;
                        foreach (var e in es)
                            if (!string.IsNullOrEmpty(AssetName(e, "FemaleCollisionAsset"))) { bColl++; problems.Add("ridable check: " + NameOf(e) + " inside the reset region carries a collision asset"); }
                    }
                }
                string tdfState = "not checked";
                if (boundaryTdf != null)
                {
                    var got = UxFmxBounds.FromAsset(read(boundaryTdf, "tdf"));
                    bool good = got != null && got.count == bounds.count && got.grid != null && bounds.grid != null && got.grid.n == bounds.grid.n;
                    for (int i = 0; good && i < got.tris.Length; i++) good = got.tris[i] == (double)(float)bounds.tris[i];
                    for (int k = 0; good && k < got.grid.reset.Length; k++) good = got.grid.reset[k] == bounds.grid.reset[k];
                    tdfState = got == null ? "missing" : good ? "ok" : "bad";
                    if (!good) problems.Add("ridable check: the track's reset region asset " + boundaryTdf + " is " + (got == null ? "missing" : "not the record's triangles"));
                }
                boundsOk = bColl == 0 && (boundaryTdf == null || tdfState == "ok");
                rec.Set("bounds", new JObj().Set("triangles", (long)bounds.count).Set("area_ft2", bounds.rec.Get("area_ft2"))
                    .Set("in_reset_untamed_entities", (long)beyond.Count).Set("physics_props_in_reset", physicsBeyond).Set("in_reset_render_only", bSpecs).Set("in_reset_with_collision", bColl)
                    .Set("tdf", boundaryTdf).Set("tdf_state", tdfState));
            }
            rec.Set("ok", outside.Count == 0 && unread.Count == 0 && farColl == 0 && maxReach <= FAR_REACH_TOL_FT && lost.Count == 0 && boundsOk);
            return rec;
        }

        static string AssetName(UxElem e, string prop)
        {
            var p = UxPcScene.Prop(e, prop);
            return p != null && p.children.Count > 0 ? p.children[0].AttrStr("name") : null;
        }
        static string NameOf(UxElem e)
        {
            var p = UxPcScene.Prop(e, "Name");
            return p != null && p.children.Count > 0 ? p.children[0].value as string : null;
        }
        static long EntityIdOf(UxElem e)
        {
            foreach (var a in e.attrs) if (a.name == "entityId" && a.raw != null && a.raw.Length >= 4) return UxBin.U32LE(a.raw, 0);
            return -1;
        }
        static double[] MatrixOf(UxElem e) => UxPcScene.Prop(e, "Matrix") != null ? UxPcScene.GetMatrix(e) : new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        /// The local points of a Reflex PC collis (kind 22: the clusters' triangle corners; kind 15: the primitives tessellated), or null.
        static double[] CollisPoints(byte[] data)
        {
            if (data == null) return null;
            var cl = UxRmesh.ReadCollis(data, out uint kind);
            if (kind == 15) return UxCollision.PrimTrianglesOf(data) ?? (UxCollision.ParsePcCollis(data).prims is var pr && pr != null && pr.Count == 0 ? new double[0] : null);      // an empty primitive list (as stock NAT_CO_WhitePine_S): read, nothing to place
            if (kind != 22 || cl == null) return null;
            var o = new List<double>();
            foreach (var c in cl)
                for (int i = 0; i + 2 < c.t.Length; i += 3) { o.Add(c.c[0] + c.t[i]); o.Add(c.c[1] + c.t[i + 1]); o.Add(c.c[2] + c.t[i + 2]); }
            return o.ToArray();
        }
        /// The 8 corners of a Reflex model's header box (centre +- extents), or null.
        static double[] ModelCorners(byte[] data)
        {
            if (data == null) return null;
            var m = UxRmesh.ReadModel(data);
            if (m.center == null || m.extents == null) return null;
            var o = new double[24]; int k = 0;
            for (int sx = -1; sx <= 1; sx += 2) for (int sy = -1; sy <= 1; sy += 2) for (int sz = -1; sz <= 1; sz += 2)
            { o[k++] = m.center[0] + sx * m.extents[0]; o[k++] = m.center[1] + sy * m.extents[1]; o[k++] = m.center[2] + sz * m.extents[2]; }
            return o;
        }
        /// (xmin, xmax, zmin, zmax) of points placed by an entity matrix (row vectors: p @ M[:3, :3] + M[3, :3]).
        static double[] XzBox(double[] p, double[] m)
        {
            double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, z0 = double.PositiveInfinity, z1 = double.NegativeInfinity;
            for (int i = 0; i + 2 < p.Length; i += 3)
            {
                double x = p[i] * m[0] + p[i + 1] * m[4] + p[i + 2] * m[8] + m[12], z = p[i] * m[2] + p[i + 1] * m[6] + p[i + 2] * m[10] + m[14];
                if (x < x0) x0 = x; if (x > x1) x1 = x; if (z < z0) z0 = z; if (z > z1) z1 = z;
            }
            return new[] { x0, x1, z0, z1 };
        }
    }
}
