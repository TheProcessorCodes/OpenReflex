// MX vs ATV Untamed converter: ux_freestyle.ramps / repose / widen_carriers (FREESTYLE.md), the freestyle arenas' ramp carriers.
//   UxFreestyle.Ramps          every carried ramp face (terrain/carried_tris.npy) goes into the collision of the converted Untamed
//                              CollisionRSData whose placed collision box (+1 ft, +3 ft vertically) is the smallest holding its centroid:
//                              a new kind-22 asset UXR_<short>_<Untamed id> = its converted collis + its faces in its local frame, with the
//                              stock FMX ramp-top values (DriveOn 1, MXBike, MetalFrame, UseSoftCollision 0). Arena v3 re-pose: a carrier
//                              whose drawn deck sits off its riding faces (p95 > 0.075 ft) is moved by the best-fit translation (scipy
//                              Powell, ported exactly in UxFreestyle.Fit.cs) when that at least halves the misfit; the faces stay put.
//                              The loading compound (UI_Indoor) also keeps the collision of its stacked-tyre wall in the terrain's
//                              collision-only faces: a face in no ramp box goes to the kept ModelRSData whose placed model bounds (+1 ft)
//                              are the smallest holding it, and that model becomes a CollisionRSData (same model, surface, materials and
//                              pose) whose collision is those faces (DriveOn 1, MXBike, TireAmbient, UseSoftCollision 0; no re-pose).
//   UxFreestyle.WidenCarriers  bounds-only model copies UXR_<model> for carriers whose model bounds do not hold their merged collision, each
//                              with its surface copied under the same name (the client reads a model's surface by the model's name).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UxFreestyle
    {
        public const double BOUNDS_TOL_FT = 0.05;          // = ux_verify V6.2's tolerance
        public const string STOCK_REF = "FMX_DLC03_FunFactory DLC_RampSKickerDouble_top / DLC_Ramp_360_Double / DO_Ramp360_COL_Top " +
            "(DriveOn 1, MXBike 0, MetalFrame 13, UseSoftCollision 0)";
        static readonly string[] OLD_KEYS = { "FemaleCollisionAsset", "MaleCollisionAsset", "DriveOn", "PhysicsType", "CollisionAudioMaterial", "UseSoftCollision" };

        /// RAMP_VALUES (a fresh copy).
        static JObj RampValues() => new JObj().Set("DriveOn", 1L).Set("PhysicsType", new JObj().Set("Enum", "MXBike").Set("EnumValue", 0L))
            .Set("CollisionAudioMaterial", new JObj().Set("Enum", "MetalFrame").Set("EnumValue", 13L)).Set("UseSoftCollision", 0L);

        static string G(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        static double[] Matrix(UxEntities.PropMap P)
        {
            var l = (System.Collections.IList)UxEntities.GetValue(P["Matrix"]);
            var m = new double[16]; for (int i = 0; i < 16; i++) m[i] = UxJson.Num(l[i]);
            return m;
        }
        static double[] Rot(double[] M) { var R = new double[9]; for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) R[3 * i + j] = M[4 * i + j]; return R; }
        /// The triangles of kind-22 clusters: (c + t) in float32, as float64 (np.concatenate([c + t for c, t in cl]).astype(np.float64)).
        static double[] ClusterTris(List<UxRmesh.Cluster> cl)
        {
            int n = 0; foreach (var c in cl) n += c.t.Length;
            var T = new double[n]; int at = 0;
            foreach (var c in cl) for (int i = 0; i < c.t.Length; i++) T[at++] = (float)(c.c[i % 3] + c.t[i]);
            return T;
        }

        sealed class Cand { public UxElem e; public UxEntities.PropMap P; public double[] T, M, lo, hi; public double vol; public string collis; public bool host; public uint kind; }

        /// The values of a compound host (a drawn model that carries collision-only faces): the ramp values with a tyre's sound.
        static JObj HostValues() => RampValues().Set("CollisionAudioMaterial", new JObj().Set("Enum", "TireAmbient").Set("EnumValue", 55L));

        /// compound_hosts: for the faces in no ramp box, the kept Base ModelRSData items whose placed model bounds (+BOX_PAD_FT) hold a
        /// face centroid, each rebuilt as a CollisionRSData on the template of a ramp carrier (the model's own props copied over the ones
        /// both types have) and put in its place in items. Returns the new candidates (T empty: no collis of their own).
        static List<Cand> CompoundHosts(List<KeyValuePair<string, UxElem>> items, UxSources sources, Dictionary<long, JObj> untamed, UxElem template,
            double[] cen, int[] own)
        {
            var hosts = new List<Cand>();
            if (template == null) return hosts;
            for (int idx = 0; idx < items.Count; idx++)
            {
                var it = items[idx];
                if (it.Key != "Base" || UxPcScene.Ns(it.Value) != "ModelRSData") continue;
                var P = UxEntities.PropsOf(it.Value);
                if (!P.Has("Id") || !P.Has("ModelAsset") || !P.Has("Matrix")) continue;
                if (!untamed.ContainsKey(UxJson.Int(UxEntities.GetValue(P["Id"])) - UxEntities.ID_OFFSET)) continue;
                string ma = (UxEntities.GetValue(P["ModelAsset"]) as JObj)?.Get("asset") as string;
                if (string.IsNullOrEmpty(ma) || !sources.assets.Has((ma, "model"))) continue;
                var m = UxRmesh.ReadModel(sources.Read((ma, "model")));
                double[] M = Matrix(P);
                // the model's bounds box, its 8 corners placed
                var corners = new double[24];
                for (int c = 0; c < 8; c++)
                    for (int a = 0; a < 3; a++) corners[3 * c + a] = (double)m.center[a] + (((c >> a) & 1) == 0 ? -1.0 : 1.0) * m.extents[a];
                var box = PlacedBox(corners, M);
                if (box == null) continue;
                bool holds = false;
                for (int i = 0; i < own.Length && !holds; i++)
                {
                    if (own[i] >= 0) continue;
                    bool inside = true;
                    for (int a = 0; a < 3 && inside; a++) inside = cen[3 * i + a] >= box.Value.lo[a] && cen[3 * i + a] <= box.Value.hi[a];
                    holds = inside;
                }
                if (!holds) continue;
                var e = template.DeepCopy();
                e.attrs = it.Value.DeepCopy().attrs;                                         // its entityId (the props say the same)
                var Q = UxEntities.PropsOf(e);
                foreach (string name in P.names)
                    if (Q.Has(name) && Q[name].Attr("namespace") as string == P[name].Attr("namespace") as string) UxEntities.SetValue(Q[name], UxEntities.GetValue(P[name]));
                items[idx] = new KeyValuePair<string, UxElem>("Base", e);
                hosts.Add(new Cand { e = e, P = Q, T = new double[0], M = Matrix(Q), lo = box.Value.lo, hi = box.Value.hi, vol = box.Value.vol, collis = null, host = true });
            }
            return hosts;
        }

        /// ramps(items, lv, sources, lift): rewrites the ramp carriers of items [(subscene, entity)] in place; returns (record, assets).
        public static (JObj record, UxAssetMap assets) Ramps(List<KeyValuePair<string, UxElem>> items, UxContext ctx, UxSources sources, double lift,
            Action<string> log = null, CancellationToken cancel = default)
        {
            var lv = ctx.lv;
            var (ids, W) = CarriedWorld(ctx);
            var rec = new JObj().Set("schema", SCHEMA).Set("carried_tris", (long)ids.Length)
                .Set("rule", "smallest placed collision box (+1 ft, <= 200 ft wide; 3 ft vertically) holding the face centroid")
                .Set("values", RampValues()).Set("stock_reference", STOCK_REF).Set("carriers", new List<object>());
            var assets = new UxAssetMap();
            if (ids.Length == 0) return (rec, assets);
            int nt = ids.Length;
            var Wl = new double[W.Length];
            for (int i = 0; i < W.Length; i += 3) { Wl[i] = W[i] + 0.0; Wl[i + 1] = W[i + 1] + lift; Wl[i + 2] = W[i + 2] + 0.0; }
            var cen = Centroids(Wl);
            var lj = ctx.work.ReadJsonObj("level.json");
            var untamed = new Dictionary<long, JObj>();
            foreach (object x in UxJson.Arr(lj.Get("entities"))) { var ue = UxJson.Obj(x); untamed[UxJson.Int(ue.Get("id"))] = ue; }
            var cands = new List<Cand>();
            foreach (var it in items)
            {
                var e = it.Value;
                if (it.Key != "Base" || UxPcScene.Ns(e) != "CollisionRSData") continue;
                var P = UxEntities.PropsOf(e);
                if (!untamed.ContainsKey(UxJson.Int(UxEntities.GetValue(P["Id"])) - UxEntities.ID_OFFSET)) continue;   // not the terrain parts UXT_*
                var fa = P.Has("FemaleCollisionAsset") ? UxEntities.GetValue(P["FemaleCollisionAsset"]) as JObj : null;
                string fan = fa?.Get("asset") as string;
                if (string.IsNullOrEmpty(fan)) continue;
                if (!sources.assets.Has((fan, "collis"))) throw new UxException("FreestyleError: collis " + fan + " of " + UxEntities.GetValue(P["Name"]) + " not in the stage outputs");
                byte[] b = sources.Read((fan, "collis"));
                var cl = UxRmesh.ReadCollis(b, out uint k);
                double[] T;
                if (k == 15 && UxCommon.IsFmxWorld(lv))
                {   // a freestyle world's funbox: a kind-15 box whose flat deck faces lie 0.06 - 0.84 ft over it; it carries only the faces no mesh
                    // carrier holds (the second pass below), its primitives tessellated (prim_triangles)
                    try { T = UxCollision.PrimTrianglesOf(b); }
                    catch (Exception ex) when (!(ex is OperationCanceledException)) { throw new UxException("FreestyleError: kind-15 collis " + fan + ": " + ex.Message); }
                    if (T == null || T.Length == 0) continue;
                }
                else if (k != 22 || cl == null || cl.Count == 0) continue;             // primitive props never carry a ramp face
                else T = ClusterTris(cl);
                double[] M = Matrix(P);
                var box = PlacedBox(T, M);
                if (box == null) continue;
                cands.Add(new Cand { e = e, P = P, T = T, M = M, lo = box.Value.lo, hi = box.Value.hi, vol = box.Value.vol, collis = fan, kind = k });
            }
            var boxes = new List<(double[] lo, double[] hi, double vol)>(); foreach (var c in cands) boxes.Add(c.kind == 22 ? (c.lo, c.hi, c.vol) : (null, null, 0.0));
            var own = Owners(cen, boxes);
            {   // a freestyle world's second pass: the kind-15 boxes (in order) take only the faces no kind-22 box holds
                int n = cen.Length / 3;
                for (int j = 0; j < cands.Count; j++)
                {
                    if (cands[j].kind == 22) continue;
                    var c = cands[j];
                    for (int i = 0; i < n; i++)
                    {
                        if (own[i] >= 0) continue;
                        bool inside = true;
                        for (int a = 0; a < 3 && inside; a++) inside = cen[3 * i + a] >= c.lo[a] && cen[3 * i + a] <= c.hi[a];
                        if (inside) own[i] = j;          // (own < 0 holds best = inf, so c.vol < best)
                    }
                }
            }
            if (UxCommon.IsCompoundWorld(lv) && Array.IndexOf(own, -1) >= 0)
            {   // the loading compound: the faces in no ramp box go to the drawn models that hold them (its stacked-tyre wall)
                var hosts = CompoundHosts(items, sources, untamed, cands.Count > 0 ? cands[0].e : null, cen, own);
                var hb = new List<(double[] lo, double[] hi, double vol)>(); foreach (var c in hosts) hb.Add((c.lo, c.hi, c.vol));
                var hown = Owners(cen, hb);
                for (int i = 0; i < nt; i++) if (own[i] < 0 && hown[i] >= 0) own[i] = cands.Count + hown[i];
                cands.AddRange(hosts);
            }
            var bad = new List<string>();
            for (int i = 0; i < nt; i++) if (own[i] < 0) bad.Add("[" + G(UxNp.Round(cen[3 * i], 1)) + ", " + G(UxNp.Round(cen[3 * i + 1], 1)) + ", " + G(UxNp.Round(cen[3 * i + 2], 1)) + "]");
            // an all-mesh free ride world (UxCommon.IsFrMeshWorld): its collision-only trncol faces in no ramp box are not ramp faces (Greenfield:
            // 6 under GF_Highway_Bridge, a box over 200 ft wide); they are left out and listed (the throw stays for every other world)
            if (bad.Count > 0 && UxCommon.IsFrMeshWorld(lv))
            {
                rec.Set("uncarried_left_out", new JObj().Set("tris", (long)bad.Count).Set("centroids", new List<object>(bad.GetRange(0, Math.Min(20, bad.Count)))));
                log?.Invoke("freestyle ramps: " + bad.Count + " collision-only faces in no ramp collision box left out (all-mesh world)");
                for (int i = 0; i < nt; i++) if (own[i] < 0) own[i] = int.MaxValue;
            }
            else if (bad.Count > 0) throw new UxException("FreestyleError: " + bad.Count + " carried ramp faces in no ramp collision box, e.g. centroids [" + string.Join(", ", bad.GetRange(0, Math.Min(4, bad.Count))) + "]");
            var carriers = (List<object>)rec.Get("carriers");
            for (int j = 0; j < cands.Count; j++)
            {
                cancel.ThrowIfCancellationRequested();
                var sel = new List<int>(); for (int i = 0; i < nt; i++) if (own[i] == j) sel.Add(i);
                if (sel.Count == 0) continue;
                var c = cands[j]; var P = c.P; double[] M = c.M;
                var F = new double[9 * sel.Count];
                for (int s = 0; s < sel.Count; s++) Array.Copy(Wl, 9 * sel[s], F, 9 * s, 9);
                long eid = UxJson.Int(UxEntities.GetValue(P["Id"])), uid = eid - UxEntities.ID_OFFSET;
                var (t, rp) = Repose(ctx, !c.host && untamed.TryGetValue(uid, out var uent) ? uent : null, M, F, log);
                if (t != null)
                {
                    var M2 = (double[])M.Clone();
                    for (int a = 0; a < 3; a++) M2[12 + a] += t[a];
                    var vals = new List<object>(); foreach (double v in M2) vals.Add(v);
                    UxEntities.SetValue(P["Matrix"], vals);
                    M = Matrix(P);                                                           // the stored (float32) pose
                    rp.Set("matrix_translation_written", new List<object> { M[12], M[13], M[14] });
                }
                var Rinv = Inv3(Rot(M));
                var rel = new double[F.Length];
                for (int i = 0; i < F.Length; i += 3) for (int a = 0; a < 3; a++) rel[i + a] = F[i + a] - M[12 + a];
                var loc = UxNp.MatMul(rel, F.Length / 3, 3, Rinv, 3);
                var Tall = new double[c.T.Length + loc.Length];
                Array.Copy(c.T, Tall, c.T.Length); Array.Copy(loc, 0, Tall, c.T.Length, loc.Length);
                var clusters = UxTerrainStage.ClusterMesh(Tall, out int nSplit);
                byte[] col = UxRmesh.WriteCollis(clusters);
                var back = UxRmesh.ReadCollis(col, out uint k2);
                int nb = 0; if (back != null) foreach (var q in back) nb += q.TriCount;
                if (k2 != 22 || nb != nSplit) throw new UxException("FreestyleError: carrier collis read-back: kind " + k2 + ", " + nb + " of " + nSplit + " triangles");
                string name = PREFIX + lv.shortName + "_" + uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var old = new JObj();
                foreach (string key in OLD_KEYS) if (P.Has(key)) old.Set(key, UxEntities.GetValue(P[key]));
                foreach (string key in new[] { "FemaleCollisionAsset", "MaleCollisionAsset" })
                {
                    if (!P.Has(key)) throw new UxException("FreestyleError: " + UxEntities.GetValue(P["Name"]) + " has no " + key);
                    UxEntities.SetValue(P[key], new JObj().Set("asset", name).Set("type", "collis"));
                }
                foreach (var kv in (c.host ? HostValues() : RampValues()).items)
                {
                    if (!P.Has(kv.Key)) throw new UxException("FreestyleError: " + UxEntities.GetValue(P["Name"]) + " has no " + kv.Key + " prop");
                    UxEntities.SetValue(P[kv.Key], kv.Value);
                }
                assets.Set(name, "collis", col, "work/" + (UxCommon.IsFmxWorld(lv) ? lv.disc : UxCommon.WorkName(lv)) + "/terrain/carried_tris.npy" + (c.host ? "" : " + " + c.collis + ".collis"),
                    c.host ? "ux_freestyle compound host (the model's collision-only terrain faces, kind 22)" : "ux_freestyle carrier (converted collis + carried ramp faces, kind 22)");
                double top = double.NegativeInfinity; for (int i = 1; i < F.Length; i += 3) if (F[i] > top) top = F[i];
                carriers.Add(new JObj().Set("id", eid).Set("untamed_id", uid).Set("name", UxEntities.GetValue(P["Name"])).Set("collis", name).Set("source_collis", c.collis)
                    .Set("source_tris", (long)(c.T.Length / 9)).Set("carried_tris", (long)sel.Count).Set("collision_tris", (long)nSplit).Set("clusters", (long)clusters.Count)
                    .Set("md5", UxBin.Md5(col)).Set("carried_top_ft", UxNp.PyRound(top, 3)).Set("old", old).Set("repose", rp));
                if (c.host) ((JObj)carriers[carriers.Count - 1]).Set("host", "the compound's drawn model, rebuilt as a CollisionRSData for its collision-only faces");
            }
            if (UxCommon.IsFmxWorld(lv)) OwnCollisionRamps(items, lv, sources, carriers, assets);
            rec.Set("carrier_count", (long)carriers.Count);
            var reposed = new List<object>(); foreach (JObj c in carriers) if (Equals(((JObj)c.Get("repose")).Get("applied"), true)) reposed.Add(c.Get("untamed_id"));
            rec.Set("reposed", reposed);
            var byName = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (JObj c in carriers) { string n = c.Get("name") as string; byName[n] = (byName.TryGetValue(n, out long v) ? v : 0) + 1; }
            var bn = new JObj(); var bnText = new List<string>();
            foreach (var kv in byName) { bn.Set(kv.Key, kv.Value); bnText.Add("'" + kv.Key + "': " + kv.Value); }
            rec.Set("by_name", bn);
            log?.Invoke("freestyle ramps: " + nt + " carried faces on " + carriers.Count + " carriers {" + string.Join(", ", bnText) + "}");
            return (rec, assets);
        }

        /// A freestyle world's ramps that ride on their own Untamed collision (UxCommon.FmxWorldRideOwn: Clearwater's VertWall): the converted collis
        /// copied as UXR_<short>_<Untamed id> (same bytes) and the entity given the stock ramp-top values, recorded as an 'own' carrier.
        static void OwnCollisionRamps(List<KeyValuePair<string, UxElem>> items, UxLevelRow lv, UxSources sources, List<object> carriers, UxAssetMap assets)
        {
            string key = UxCommon.LevelKey(lv);
            var want = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var r in UxCommon.FmxWorldRideOwn) if (r.key == key) want.Add(r.name);
            foreach (var it in items)
            {
                var e = it.Value;
                if (want.Count == 0 || it.Key != "Base" || UxPcScene.Ns(e) != "CollisionRSData") continue;
                var P = UxEntities.PropsOf(e);
                string ename = UxEntities.GetValue(P["Name"]) as string;
                if (ename == null || !want.Contains(ename)) continue;
                var fa = P.Has("FemaleCollisionAsset") ? UxEntities.GetValue(P["FemaleCollisionAsset"]) as JObj : null;
                string fan = fa?.Get("asset") as string;
                byte[] b = !string.IsNullOrEmpty(fan) && sources.assets.Has((fan, "collis")) ? sources.Read((fan, "collis")) : null;
                if (b == null) throw new UxException("FreestyleError: own-collision ramp " + ename + ": no collis");
                long eid = UxJson.Int(UxEntities.GetValue(P["Id"])), uid = eid - UxEntities.ID_OFFSET;
                string name = PREFIX + lv.shortName + "_" + uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var old = new JObj();
                foreach (string k in OLD_KEYS) if (P.Has(k)) old.Set(k, UxEntities.GetValue(P[k]));
                foreach (string k in new[] { "FemaleCollisionAsset", "MaleCollisionAsset" }) UxEntities.SetValue(P[k], new JObj().Set("asset", name).Set("type", "collis"));
                foreach (var kv in RampValues().items) if (P.Has(kv.Key)) UxEntities.SetValue(P[kv.Key], kv.Value);
                assets.Set(name, "collis", b, fan + ".collis (same bytes)", "ux_freestyle own-collision ramp (fmxworld; DriveOn 1, stock ramp-top values)");
                carriers.Add(new JObj().Set("id", eid).Set("untamed_id", uid).Set("name", ename).Set("collis", name).Set("source_collis", fan).Set("carried_tris", 0L)
                    .Set("own", true).Set("md5", UxBin.Md5(b)).Set("old", old).Set("repose", new JObj().Set("applied", false).Set("note", "own collision")));
                want.Remove(ename);
            }
            if (want.Count > 0) throw new UxException("FreestyleError: own-collision ramps not found in the build: ['" + string.Join("', '", want) + "']");
        }

        /// widen_bounds(model, lo, hi): the model bytes with only the bounds changed (radius 0xF4, centre 0xF8, extents 0x108; w kept).
        public static byte[] WidenBounds(byte[] model, double[] lo, double[] hi)
        {
            var b = (byte[])model.Clone();
            var c = new double[3]; var e = new double[3];
            for (int a = 0; a < 3; a++) { c[a] = (lo[a] + hi[a]) / 2; e[a] = (hi[a] - lo[a]) / 2; }
            UxBin.PutF32(b, 0xF4, (float)UxNp.Norm(e));
            for (int a = 0; a < 3; a++) { UxBin.PutF32(b, 0xF8 + 4 * a, (float)c[a]); UxBin.PutF32(b, 0x108 + 4 * a, (float)e[a]); }
            return b;
        }

        /// widen_carriers(entities, rec, read_model, read_collis): bounds-only UXR_<model> copies for carriers whose model bounds (+ 0.05 ft)
        /// do not hold their merged collision; sets bounds_over_ft / model_variant on rec's carriers; returns the new assets.
        /// The variant's surface: the client (ReflexScenery.LoadModel, as ModelInstance_Init) reads a model's surface by the MODEL's name, not
        /// the entity's SurfaceAsset, so a model renamed alone is skipped and the carrier rides as an invisible box (Del Sol Freestyle's funbox,
        /// UNTAMED_FMX_OUTDOOR.md section 6.4). Each variant therefore ships its entity's surface under the same name (same bytes) and the
        /// entity's SurfaceAsset names it. (The reference renamed the model only.)
        public static UxAssetMap WidenCarriers(List<UxElem> entities, JObj rec, Func<string, byte[]> readModel, Func<string, byte[]> readSurface, Func<string, byte[]> readCollis,
            Action<string> log = null)
        {
            var byId = new Dictionary<long, JObj>();
            if (rec.Get("carriers") is List<object> cs) foreach (JObj c in cs) byId[UxJson.Int(c.Get("id"))] = c;
            var assets = new UxAssetMap();
            foreach (var e in entities)
            {
                var P = UxEntities.PropsOf(e);
                if (!P.Has("Id") || !byId.TryGetValue(UxJson.Int(UxEntities.GetValue(P["Id"])), out var c)) continue;
                string ma = (string)((JObj)UxEntities.GetValue(P["ModelAsset"])).Get("asset");
                byte[] mb = readModel(ma) ?? throw new UxException("FreestyleError: model " + ma + " of " + c.Get("name") + " not found");
                var m = UxRmesh.ReadModel(mb);
                var cl = UxRmesh.ReadCollis(readCollis((string)c.Get("collis")), out _);
                double[] pts = ClusterTris(cl);
                double over = double.NegativeInfinity;
                var lo = new double[3]; var hi = new double[3];
                for (int a = 0; a < 3; a++) { lo[a] = double.PositiveInfinity; hi[a] = double.NegativeInfinity; }
                for (int i = 0; i < pts.Length; i += 3)
                    for (int a = 0; a < 3; a++)
                    {
                        double v = pts[i + a];
                        double d = Math.Abs(v - m.center[a]) - m.extents[a];
                        if (d > over || double.IsNaN(d)) over = d;
                        if (v < lo[a]) lo[a] = v; if (v > hi[a]) hi[a] = v;
                    }
                c.Set("bounds_over_ft", UxNp.PyRound(over, 4));
                c.Set("model_variant", null);
                if (over <= BOUNDS_TOL_FT) continue;
                for (int a = 0; a < 3; a++)
                {
                    double clo = (double)m.center[a] - m.extents[a], chi = (double)m.center[a] + m.extents[a];
                    lo[a] = Math.Min(lo[a], clo); hi[a] = Math.Max(hi[a], chi);
                }
                byte[] vb = WidenBounds(mb, lo, hi);
                string sa = P.Has("SurfaceAsset") ? (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string : null;
                byte[] sb = string.IsNullOrEmpty(sa) ? null : readSurface(sa);
                if (sb == null) throw new UxException("FreestyleError: surface " + sa + " of " + c.Get("name") + " not found");
                string variant = PREFIX + ma;
                if (assets.Has(variant, "model") && (!UxBin.Same(assets.Get(variant, "model").data, vb) || !UxBin.Same(assets.Get(variant, "surface").data, sb)))
                    variant = PREFIX + ma + "_" + UxJson.Int(c.Get("untamed_id")).ToString(System.Globalization.CultureInfo.InvariantCulture);
                assets.Set(variant, "model", vb, ma + ".model (bounds widened)", "ux_freestyle carrier model variant (bounds = render U carried collision)");
                assets.Set(variant, "surface", sb, sa + ".surface (same bytes)", "ux_freestyle carrier model variant's surface (the client reads a model's surface by the model's name)");
                UxEntities.SetValue(P["ModelAsset"], new JObj().Set("asset", variant).Set("type", "model"));
                UxEntities.SetValue(P["SurfaceAsset"], new JObj().Set("asset", variant).Set("type", "surface"));
                c.Set("model_variant", variant);
            }
            var names = new SortedSet<string>(StringComparer.Ordinal); int n = 0;
            if (rec.Get("carriers") is List<object> cs2) foreach (JObj c in cs2) if (c.Get("model_variant") is string s) { n++; names.Add(s); }
            var q = new List<string>(); foreach (string s in names) q.Add("'" + s + "'");
            log?.Invoke("freestyle ramps: " + n + " carrier model variants (bounds widened over 0.05 ft): [" + string.Join(", ", q) + "]");
            return assets;
        }

        /// np.linalg.inv of a 3 x 3 float64 matrix (numpy's OpenBLAS dgesv): LU with partial pivoting, the column scaled by the reciprocal pivot,
        /// then the triangular solves, the upper one column by column with the inverted diagonal. Equal to numpy on every float32 Y rotation
        /// probed (501 of 501; Clearwater's funbox carrier); the divisions the arenas' carriers were first checked with matched only 151 of them.
        static double[] Inv3(double[] R)
        {
            const int n = 3;
            var A = (double[])R.Clone(); var piv = new[] { 0, 1, 2 };
            for (int k = 0; k < n; k++)
            {
                int p = k;
                for (int i = k + 1; i < n; i++) if (Math.Abs(A[i * n + k]) > Math.Abs(A[p * n + k])) p = i;
                if (A[p * n + k] == 0) throw new UxException("Singular matrix");
                if (p != k)
                {
                    for (int j = 0; j < n; j++) { double t = A[k * n + j]; A[k * n + j] = A[p * n + j]; A[p * n + j] = t; }
                    int tp = piv[k]; piv[k] = piv[p]; piv[p] = tp;
                }
                double rk = 1.0 / A[k * n + k];                  // dgetf2: the column scaled by the reciprocal pivot (dscal)
                for (int i = k + 1; i < n; i++)
                {
                    A[i * n + k] = A[i * n + k] * rk;
                    for (int j = k + 1; j < n; j++) A[i * n + j] = A[i * n + j] - A[i * n + k] * A[k * n + j];
                }
            }
            var X = new double[9]; var b = new double[3];
            for (int c = 0; c < n; c++)
            {
                for (int i = 0; i < n; i++) b[i] = piv[i] == c ? 1.0 : 0.0;
                for (int i = 0; i < n; i++) for (int j = 0; j < i; j++) b[i] = b[i] - A[i * n + j] * b[j];
                // the upper solve column by column with the inverted diagonal (OpenBLAS's trsm kernels)
                for (int j = n - 1; j >= 0; j--)
                {
                    b[j] = b[j] * (1.0 / A[j * n + j]);
                    for (int i = 0; i < j; i++) b[i] = b[i] - A[i * n + j] * b[j];
                }
                for (int i = 0; i < n; i++) X[i * n + c] = b[i];
            }
            return X;
        }
    }
}
