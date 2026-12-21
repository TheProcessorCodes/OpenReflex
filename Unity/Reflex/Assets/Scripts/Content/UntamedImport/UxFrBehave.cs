// MX vs ATV Untamed converter: the animals and birds of a free ride world as the Reflex classes that move them (plan-option3 part H,
// 2026-11-20). Every free ride world with mesh ground (UxCommon.IsFrMeshGround); every other build never reaches this file's work and
// stays byte-identical.
//
// Untamed's animals and birds are three entity classes the PC executable of Reflex still has (and the core now ports,
// core/game/build_scene_anim_untamed.c and build_scene_anim_roaming.c):
//   AnimEntitySoaringRSData            -> Reflex AirAnimalSoaring (0x1056): circles its start point (vultures)
//   AnimEntityProximityRSData          -> Reflex AnimEntityProximity (0x1054): idles, plays its proximity anim when a rider comes near
//   AnimEntityRoamingProximityRSData   -> Reflex LandAnimalProximity (0x1057): stands at home, flees riders, walks back (gila monsters,
//                                         and the crowd / camera people Untamed places with the same class)
// The type names are the same in both games, and so are the properties each class reads; this file writes those properties.
// Their models are skinned and their anims node animations: those assets are converted by the animated models work (UxFrAnim, part G,
// which runs first); an entity is made only when its model and every anim it plays were shipped (UxFrAnim.Shipped), else it is left out
// and recorded. Only entities present in Base or FreeRide are made (what Untamed loads in its free ride; the championship sub-scenes'
// people belong to their events); the others are recorded.
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrBehave
    {
        public static bool Enabled(UxLevelRow lv) => lv != null && UxCommon.IsFrMeshGround(lv);

        /// The Untamed types this file makes, and the anim properties each plays (all must be shipped).
        public static readonly string[] Types = { "AnimEntitySoaringRSData", "AnimEntityProximityRSData", "AnimEntityRoamingProximityRSData" };
        static string[] AnimProps(string type) =>
            type == "AnimEntitySoaringRSData" ? new[] { "LoopingAnimation" } :
            type == "AnimEntityProximityRSData" ? new[] { "LoopingAnimation", "ProximityAnimation" } :
            new[] { "LoopingAnimation", "MoveForwardAnimation", "MoveForwardMidAnimation" };

        /// The stop-logic vehicle: the Reflex class and the property its loader reads beyond the spline loop's (UxFrLife.SplineEntities).
        public const string STOP_TYPE = "AnimEntitySplineWithStopLogicRSData";
        public static string SplineTarget(string untamedType, string dflt) => untamedType == STOP_TYPE ? STOP_TYPE : dflt;
        public static void StopProps(UxElem rs, JObj props)
        {
            double d = props?.Get("StopDistance") != null && !(props.Get("StopDistance") is JObj) ? UxJson.Num(props.Get("StopDistance")) : 100.0;
            rs.children.Add(FloatProp("StopDistance", d));
        }

        static string AssetOf(JObj props, string k) => (props?.Get(k) as JObj)?.Get("asset") as string;
        static double Num(JObj props, string k, double dflt) => props?.Get(k) != null && !(props.Get(k) is JObj) && !(props.Get(k) is List<object>) ? UxJson.Num(props.Get(k)) : dflt;
        static JObj A(string name, string type) => new JObj().Set("asset", name).Set("type", type);
        static void SetAttr(UxElem e, string name, string value)
        {
            foreach (var a in e.attrs) if (a.name == name) { a.type = 1; a.str = value; a.raw = null; return; }
            throw new UxException("UxFrBehave: attr " + name + " not on " + e.tag);
        }
        static UxElem FloatProp(string name, double v)
        {
            var b = new byte[4]; UxBin.PutF32(b, 0, (float)v);
            return new UxElem("RSData", new List<UxAttr> { UxAttr.I32("version", 1), new UxAttr("namespace", UxCommon.NS_PREFIX + "FloatRSData"), new UxAttr("name", name) }, 0, 0, null,
                new List<UxElem> { new UxElem("Float", null, 5, 1, b) });
        }
        static UxElem BoolProp(string name, bool v)
        {
            var b = new byte[4]; UxBin.PutU32(b, 0, v ? 1u : 0u);
            return new UxElem("RSData", new List<UxAttr> { UxAttr.I32("version", 2), new UxAttr("namespace", UxCommon.NS_PREFIX + "BoolRSData"), new UxAttr("name", name) }, 0, 0, null,
                new List<UxElem> { new UxElem("Bool", null, 11, 1, b) });
        }
        static UxElem Vec3Prop(string name, double x, double y, double z)
        {
            var b = new byte[12]; UxBin.PutF32(b, 0, (float)x); UxBin.PutF32(b, 4, (float)y); UxBin.PutF32(b, 8, (float)z);
            return new UxElem("RSData", new List<UxAttr> { UxAttr.I32("version", 1), new UxAttr("namespace", UxCommon.NS_PREFIX + "Vector3RSData"), new UxAttr("name", name) }, 0, 0, null,
                new List<UxElem> { new UxElem("Vector3", null, 10, 1, b) });
        }
        static UxElem AssetProp(UxElem modelAssetProp, string name, string asset, string type)
        {
            var p = modelAssetProp.DeepCopy();
            SetAttr(p, "name", name);
            SetAttr(p.children[0], "name", asset); SetAttr(p.children[0], "type", type);
            return p;
        }

        /// Makes the animals and birds of level.json as Reflex entities, appended to baseList (Base sub-scene) or frList (FreeRide).
        /// shipped(name, type): the package name of a converted Untamed asset or null (UxFrAnim.Shipped). rec: counts and one record per
        /// entity (made or left out, with the reason).
        public static void Build(UxLevelRow lv, double lift, JObj levelDoc, UxEntities.Prototypes protos, List<UxElem> baseList, List<UxElem> frList,
            Func<string, string, string> shipped, out JObj rec, CancellationToken cancel = default)
        {
            var ents = new List<object>(); var counts = new JObj();
            rec = new JObj().Set("counts", counts).Set("entities", ents);
            if (!Enabled(lv)) return;
            var (sx, sz) = UxCommon.SrcShift(lv);
            var made = new Dictionary<string, long[]>();   // type -> seen, made
            foreach (string t in Types) made[t] = new long[2];
            var seen = new HashSet<long>();
            // the closure's material names (the disc's spelling): an entity may name one in another case (CrowdPerson10Skin / ...skin)
            var matName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if ((levelDoc.Get("closure") as JObj)?.Get("material") is JObj mc) foreach (var kv in mc.items) if (!matName.ContainsKey(kv.Key)) matName[kv.Key] = kv.Key;
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                cancel.ThrowIfCancellationRequested();
                var e = (JObj)eo; string type = e.Get("type") as string;
                if (Array.IndexOf(Types, type) < 0) continue;
                long uid = UxJson.Int(e.Get("id"));
                if (!seen.Add(uid)) continue;
                made[type][0]++;
                var props = e.Get("props") as JObj;
                string sub = e.Get("subscene") as string ?? "";
                var r = new JObj().Set("untamed_id", uid).Set("name", e.Get("name")).Set("type", type).Set("subscene", sub).Set("model", AssetOf(props, "ModelAsset"));
                ents.Add(r);
                // Untamed's free ride loads Base + FreeRide: the event sub-scenes' people (pit crew, judges, camera people) are not there
                var present = new List<string>();
                if (e.Get("present") is List<object> pl) foreach (object o in pl) if (o is string ps) present.Add(ps);
                if (present.Count == 0) present.Add(sub);
                bool inBase = present.Contains("Base"), inFr = present.Contains("FreeRide");
                r.Set("present", string.Join(",", present));
                if (!inBase && !inFr) { r.Set("made", "none").Set("why", "not in Untamed's free ride (only in " + string.Join(", ", present) + ")"); continue; }
                string model = AssetOf(props, "ModelAsset");
                string mname = model != null ? shipped(model, "model") : null, sname = model != null ? shipped(model, "surface") : null;
                if (mname == null || sname == null) { r.Set("made", "none").Set("why", "its model " + model + " was not converted (UxFrAnim)"); continue; }
                var anims = new JObj(); string missing = null;
                foreach (string ap in AnimProps(type))
                {
                    string an = AssetOf(props, ap);
                    string pn = an != null ? shipped(an, "anim") : null;
                    if (pn == null) { missing = ap + " " + (an ?? "(none)"); break; }
                    anims.Set(ap, pn);
                }
                r.Set("anims", anims);
                if (missing != null) { r.Set("made", "none").Set("why", "its anim " + missing + " was not converted (UxFrAnim)"); continue; }
                double[] m16 = null;
                if (e.Get("matrix") is List<object> ml16 && ml16.Count == 16) { m16 = new double[16]; for (int i = 0; i < 16; i++) m16[i] = UxJson.Num(ml16[i]); }
                if (m16 == null) { r.Set("made", "none").Set("why", "no matrix"); continue; }
                double[] mtx = UxEntities.Lifted(m16, new[] { sx, 0.0, sz }, lift);
                var mats = new List<object>();
                string matMissing = null;
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll)
                {
                    string mn = (m as JObj)?.Get("asset") as string ?? "";
                    if (matName.TryGetValue(mn, out string have)) mn = have; else matMissing = matMissing ?? mn;
                    mats.Add(A(mn, "material"));
                }
                if (matMissing != null) { r.Set("made", "none").Set("why", "its material " + matMissing + " is not in the level's material closure"); continue; }
                var sp = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", A(mname, "model")).Set("SurfaceAsset", A(sname, "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                bool fr = !inBase;
                var spec = new UxEntities.Spec { id = uid + UxEntities.ID_OFFSET, name = e.Get("name") as string ?? type, type = "ModelRSData", subscene = fr ? "FreeRide" : "Base", matrix = mtx, props = sp };
                UxElem el;
                try { el = UxEntities.SpecToElem(spec, protos); }
                catch (UxException ex) { r.Set("made", "none").Set("why", "element: " + ex.Message); continue; }
                var rs = el.children[0];
                SetAttr(rs, "namespace", UxCommon.NS_PREFIX + type);
                UxElem modelProp = null;
                foreach (var c in rs.children) if ((c.Attr("name") as string) == "ModelAsset") modelProp = c;
                if (modelProp == null) throw new UxException("UxFrBehave: the ModelRSData prototype has no ModelAsset");
                foreach (var kv in anims.items) rs.children.Add(AssetProp(modelProp, kv.Key, (string)kv.Value, "anim"));
                var vals = new JObj();
                void F(string k, double dflt) { double v = Num(props, k, dflt); rs.children.Add(FloatProp(k, v)); vals.Set(k, v); }
                void B(string k, bool dflt) { bool v = Num(props, k, dflt ? 1 : 0) != 0; rs.children.Add(BoolProp(k, v)); vals.Set(k, v ? 1L : 0L); }
                if (type == "AnimEntitySoaringRSData")
                {
                    F("CircleRadius", 80); F("DiveAmount", 1); F("Speed", 0.75); F("AnimationSpeed", 1); B("Clockwise", true);
                }
                else if (type == "AnimEntityProximityRSData")
                {
                    F("LoopingSpeed", 1); B("LockToTerrain", false); F("ProximityDistance", 100); B("LoopAnim", false);
                }
                else
                {
                    F("SlowToFastSpeed", 0.25); F("MaxRunSpeed", 0.75); F("ProximityDistance", 15); B("LockToTerrainNormal", false);
                    foreach (string h in new[] { "Home2", "Home3" })
                    {
                        bool on = Num(props, h + "InUse", 0) != 0 && props.Get(h) is List<object> hv && hv.Count == 3;
                        rs.children.Add(BoolProp(h + "InUse", on)); vals.Set(h + "InUse", on ? 1L : 0L);
                        if (on)
                        {   // a home is a world point: moved and lifted with the world
                            var hv3 = (List<object>)props.Get(h);
                            double hx = UxJson.Num(hv3[0]) + sx, hy = UxJson.Num(hv3[1]) + lift, hz = UxJson.Num(hv3[2]) + sz;
                            rs.children.Add(Vec3Prop(h, hx, hy, hz));
                            vals.Set(h, new List<object> { Math.Round(hx, 2), Math.Round(hy, 2), Math.Round(hz, 2) });
                        }
                    }
                }
                (fr ? frList : baseList).Add(el);
                made[type][1]++;
                r.Set("made", type.Replace("RSData", "")).Set("id", spec.id).Set("props", vals)
                    .Set("xyz", new List<object> { Math.Round(mtx[12], 2), Math.Round(mtx[13], 2), Math.Round(mtx[14], 2) });
            }
            foreach (var kv in made) counts.Set(kv.Key, new JObj().Set("seen", kv.Value[0]).Set("made", kv.Value[1]));
        }
    }
}
