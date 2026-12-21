// MX vs ATV Untamed converter: the life of a free ride world (plan-option3 parts C and D, 2026-11-20). Opt-in per level row
// (UxFrLife.Worlds); every other build never reaches this file's work and stays byte-identical.
//
// Part C, the roaming riders. Untamed ships a free ride line per world (AI/<World>-fr.tdf07: sections of nodes leading to the world's
// event start points, each section flagged with the events it leads to) and "StartActivity" triggers in the FreeRide sub-scene (one
// per event of the world). Reflex kept both: MXActivityFreeRide loads "<level>-fr" (track kind 7) and gives every AI rider a
// BehaviorRoamWorld that picks one of the scene's StartActivity triggers, follows the sections flagged for that trigger's event and
// rides to its centre (core/game/race_beh2_roam_world.c). So the line and the triggers go over as they are:
//   RoamTdf       the Untamed line in the Reflex tdf form (UxTdf07.Convert, no start gate), shipped as the tdf "<slot>-fr". Its nodes
//                 carry no heights (one constant y); the core seats them on the ground at load (on a MESH GROUND track: on the mesh,
//                 core/game/mesh_ground_height.c).
//   AreaTriggers  the FreeRide sub-scene's StartActivity triggers as Reflex TriggerRSData in the track's FreeRide sub-scene, lifted with
//                 the world. The track has none of the events, so the core switches each trigger off for the player
//                 (rx_free_ride_triggers_refresh: no "<slot>-nat" ... tdf); the AI riders still use them as goals.
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrLife
    {
        /// The level rows (short names) that take this file's work.
        public static readonly string[] Worlds = UxCommon.WithFrRutVariantsOf(new[] { "delsol-fr-mesh", "delsol-fr-ruts", "sutherlin-fr", "clearwater-fr", "coyoteridge-fr", "crawley-fr", "greenfield-fr",
            "kittery-fr", "lakewood-fr", "pinelakes-fr", "splitoak-fr" });      // (+ the dormant rut variants of the nine: UxCommon.FrRutMeshOf)
        public static bool Enabled(UxLevelRow lv) => lv != null && Array.IndexOf(Worlds, lv.shortName) >= 0;

        // ------------------------------------------------------------------------------------------------ part C: the roam line
        /// The world's free ride line as a Reflex tdf (the row's tdf: AI/<World>-fr.tdf07), in the level's frame; rec: the record
        /// (sections, nodes, length, the sections' event flags).
        public static byte[] RoamTdf(UxDiscLevel disc, UxLevelRow lv, out JObj rec, CancellationToken cancel = default)
        {
            byte[] src = disc.ReadTdf(cancel);
            byte[] tdf = UxTdf07.Convert(UxNational.ShiftTdf(src, lv), out JObj info, true, true, "off");
            var sp = UxTdf07.Split(tdf);
            UxTdf07.Structure(sp.items, out _, out var secs);
            long nodes = 0; double len = 0; var kinds = new SortedDictionary<uint, long>();
            foreach (var s in secs)
            {
                uint k = UxTdf07.SectionKind(s); kinds[k] = (kinds.TryGetValue(k, out long c) ? c : 0) + 1;
                double[] prev = null;
                foreach (var n in s.nodes)
                {
                    nodes++;
                    var p = UxTdf07.Vec3(UxTdf07.Field(UxTdf07.NodeDict(n), 21));
                    if (prev != null) len += Math.Sqrt((p[0] - prev[0]) * (p[0] - prev[0]) + (p[2] - prev[2]) * (p[2] - prev[2]));
                    prev = p;
                }
            }
            var kj = new JObj(); foreach (var kv in kinds) kj.Set("0x" + kv.Key.ToString("x"), kv.Value);
            rec = new JObj().Set("source", lv.tdf).Set("sections", (long)secs.Count).Set("nodes", nodes).Set("length_ft", Math.Round(len, 1)).Set("section_kinds", kj)
                .Set("bytes", (long)tdf.Length).Set("md5", UxBin.Md5(tdf)).Set("added", info.Get("added"));
            return tdf;
        }

        // ------------------------------------------------------------------------------------------------ part C: the activity areas
        /// The Untamed FreeRide sub-scene's StartActivity triggers as Reflex TriggerRSData elements (id + UxEntities.ID_OFFSET, lifted by
        /// `lift`, moved by the level's source shift); rec: one record per trigger.
        public static List<UxElem> AreaTriggers(UxDiscLevel disc, UxEntities.Prototypes protos, UxLevelRow lv, double lift, out List<object> rec, CancellationToken cancel = default)
        {
            var o = new List<UxElem>(); rec = new List<object>();
            var (sx, sz) = UxCommon.SrcShift(lv);
            var sig = protos.Signature("TriggerRSData");
            foreach (var sub in UxXScene.Load(disc.ReadFile("scene", cancel)))
            {
                if (sub.Short(lv.disc) != "FreeRide") continue;
                foreach (var e in sub.Entities())
                {
                    if (e.type != "TriggerRSData" || !string.Equals(e.props.Get("TriggerID") as string, "StartActivity", StringComparison.OrdinalIgnoreCase)) continue;
                    var m = e.Matrix; if (m == null || e.Id < 0) continue;
                    var props = new JObj();
                    foreach (string k in new[] { "TriggerType", "TriggerEntityType", "TriggerID", "InverseTickFreq", "LevelConfig", "EnableTick" })
                    {
                        if (!e.props.Has(k)) continue;
                        if (!sig.ContainsKey(k)) throw new UxException("UxFrLife: the stock TriggerRSData prototype has no prop " + k);
                        object v = e.props.Get(k);
                        if (v is JObj vo && vo.Has("Enum")) v = new JObj().Set("Enum", vo.Get("Enum")).Set("EnumValue", vo.Get("EnumValue"));
                        props.Set(k, v);
                    }
                    foreach (string k in new[] { "RenderIntoStaticShadow", "RenderIntoVolumeShadow", "LockScale" }) if (sig.ContainsKey(k)) props.Set(k, 0L);
                    double[] mtx = UxEntities.Lifted(m, new[] { sx, 0.0, sz }, lift);
                    var spec = new UxEntities.Spec { id = e.Id + UxEntities.ID_OFFSET, name = e.Name ?? "StartActivity", type = "TriggerRSData", subscene = "FreeRide", matrix = mtx, props = props };
                    o.Add(UxEntities.SpecToElem(spec, protos));
                    rec.Add(new JObj().Set("untamed_id", e.Id).Set("id", spec.id).Set("name", spec.name).Set("level_config", (e.props.Get("LevelConfig") as JObj)?.Get("Enum"))
                        .Set("xyz", new List<object> { Math.Round(mtx[12], 2), Math.Round(mtx[13], 2), Math.Round(mtx[14], 2) }));
                }
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------------ part D: moving collision
        // inv-train (2026-11-27, the owner's ride of Lakewood: "the train has no collision"). Untamed gives the moving entities that riders
        // should hit an AnimationCollisionAsset (Lakewood's train: the engine, the cars and the connectors; the wheel sets and every car of a
        // road have Editor_Default, a 1 ft token box). It is a kind-19 collis: groups of one primitive each (a box or a cylinder, the kind-15
        // primitive layout), each bound to a node of the model by name; on these models every group names the model's root node, so the
        // primitives are in the model's frame. The Reflex executable reads no collision on an AnimEntitySplineAnimLoop and no kind-19 collis;
        // the core takes the field this writes (core/game/spline_collision.c, MOVING COLLISION): a static object moved with the entity.
        //   Opt-in per world (MovingCollisionWorlds); a world off the list is byte-identical.
        public static readonly string[] MovingCollisionWorlds = UxCommon.WithFrRutVariantsOf(new[] { "lakewood-fr" });
        public static bool MovingCollision(UxLevelRow lv) => Enabled(lv) && Array.IndexOf(MovingCollisionWorlds, lv.shortName) >= 0;
        public const string MOVING_COLLIS_SUFFIX = "_UXmv";

        /// An Untamed kind-19 collis (big endian) as a Reflex PC kind-15 primitive list (version 3, no names), or null with `why` when it is
        /// not one this converts (another kind, a group bound to a node other than `rootNode`, a primitive type the core has no kind-15 reader for).
        public static byte[] Kind19ToPc15(byte[] d, string rootNode, out int prims, out string why)
        {
            prims = 0; why = null;
            if (d.Length < 0x18 || UxBin.U32BE(d, 0) != 1234 || d[4] != 'c' || d[5] != 'o' || d[6] != 'l' || d[7] != 0) { why = "not a collis"; return null; }
            uint ver = UxBin.U32BE(d, 8), kind = UxBin.U32BE(d, 12);
            if (kind != 19 || ver < 2) { why = "kind " + kind + " version " + ver + " (only kind 19, version 2+)"; return null; }
            int o = 20; uint groups = UxBin.U32BE(d, o); o += 4;
            var body = new UxWriter(64 + 96 * (int)groups);
            for (uint g = 0; g < groups; g++)
            {
                if (o + 140 > d.Length) { why = "truncated group " + g; return null; }
                uint gtype = UxBin.U32BE(d, o); o += 4;
                int z = 0; while (z < 128 && d[o + z] != 0) z++;
                string node = System.Text.Encoding.ASCII.GetString(d, o, z); o += 128;
                uint np = UxBin.U32BE(d, o), ntag = UxBin.U32BE(d, o + 4); o += 8 + (int)ntag;
                if (gtype != 6) { why = "group " + g + " of type " + gtype + " (only 6, a node-bound group)"; return null; }
                if (!string.Equals(node, rootNode, StringComparison.OrdinalIgnoreCase)) { why = "group " + g + " bound to node " + node + ", not the root " + rootNode; return null; }
                for (uint i = 0; i < np; i++)
                {
                    uint ty = UxBin.U32BE(d, o); int size = UxMesh.PrimSize(ty);
                    if (ty != 5 && ty != 8) { why = "primitive type " + ty; return null; }
                    if (o + size > d.Length) { why = "primitive outside the file"; return null; }
                    for (int k = 0; k < size; k += 4) body.U32(UxBin.U32BE(d, o + k));   // every field is a 32-bit word: the PC byte order
                    o += size; prims++;
                }
            }
            if (o != d.Length) { why = (d.Length - o) + " bytes after the groups"; return null; }
            var w = new UxWriter(28 + body.Length);
            w.U32(1234).Bytes(new byte[] { (byte)'c', (byte)'o', (byte)'l', 0 }).U32(3).U32(15).U32(0).U32((uint)prims).U32(0).Bytes(body.ToArray());
            return w.ToArray();
        }

        /// One collis asset to ship.
        public sealed class Collis { public string name; public byte[] data; public string origin; }

        /// After SplineEntities (MovingCollision(lv) only): every entity it made a spline loop of whose Untamed AnimationCollisionAsset is a
        /// kind-19 collis on the model's root node gets it as a kind-15 collis "<asset>_UXmv", named AnimationCollisionAsset on the RSData of its
        /// first part (the parts of one model ride together). Returns the collis assets to ship; rec: one record per such entity.
        public static List<Collis> MovingCollisions(UxDiscLevel disc, UxLevelRow lv, JObj levelDoc, IList<List<UxElem>> lists, List<object> splineRec,
            Func<string, bool> taken, out List<object> rec, CancellationToken cancel = default)
        {
            var o = new List<Collis>(); rec = new List<object>();
            if (!MovingCollision(lv) || splineRec == null) return o;
            var src = new Dictionary<long, JObj>();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities"))) { var e = (JObj)eo; src[UxJson.Int(e.Get("id"))] = e; }
            var byId = new Dictionary<long, UxElem>();
            foreach (var list in lists) foreach (var el in list) { long id = ElemId(el); if (id >= 0) byId[id] = el; }
            var made = new Dictionary<string, Collis>(StringComparer.OrdinalIgnoreCase);
            foreach (object ro in splineRec)
            {
                cancel.ThrowIfCancellationRequested();
                var r = (JObj)ro;
                if ((r.Get("made") as string) != "spline" || !(r.Get("untamed_id") is long uid) || !src.TryGetValue(uid, out var e)) continue;
                var props = e.Get("props") as JObj;
                string col = ((props?.Get("AnimationCollisionAsset")) as JObj)?.Get("asset") as string;
                if (string.IsNullOrEmpty(col) || string.Equals(col, "Editor_Default", StringComparison.OrdinalIgnoreCase)) continue;
                var cr = new JObj().Set("untamed_id", uid).Set("name", e.Get("name")).Set("collis", col);
                rec.Add(cr);
                string root = (e.Get("model") as JObj)?.Get("name") as string;
                if (!disc.HasExtract(col, "collis")) { cr.Set("made", "none").Set("why", "no collis " + col + " on the disc"); continue; }
                if (!made.TryGetValue(col, out var c))
                {
                    byte[] pc = Kind19ToPc15(disc.ReadExtract(col, "collis", cancel), root, out int np, out string why);
                    if (pc == null) { cr.Set("made", "none").Set("why", why); continue; }
                    string name = col + MOVING_COLLIS_SUFFIX;
                    if (taken(name)) { cr.Set("made", "none").Set("why", "a collis " + name + " exists"); continue; }
                    c = new Collis { name = name, data = pc, origin = "UxFrLife: Untamed kind-19 collis " + col + " (" + np + " primitives on the root node " + root + ") as kind 15" };
                    made[col] = c; o.Add(c);
                }
                var ids = r.Get("ids") as List<object>;
                if (ids == null || ids.Count == 0 || !byId.TryGetValue(UxJson.Int(ids[0]), out var el0)) { cr.Set("made", "none").Set("why", "no element of its first part"); continue; }
                var rs = el0.children[0];
                UxElem modelProp = null;
                foreach (var ch in rs.children) if ((ch.Attr("name") as string) == "ModelAsset") modelProp = ch;
                if (modelProp == null) { cr.Set("made", "none").Set("why", "its element has no ModelAsset"); continue; }
                rs.children.Add(AssetProp(modelProp, "AnimationCollisionAsset", c.name, "collis"));
                cr.Set("made", "moving").Set("asset", c.name).Set("element", UxJson.Int(ids[0])).Set("parts", (long)ids.Count);
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------------ part D: things on splines
        // Untamed's vehicles, aircraft, boats and trains are AnimEntitySplineAnimLoop / AnimEntitySplineWithStopLogic entities: a model
        // moved along an "animation spline" (an anim asset with one position track and one rotation track in world coordinates).
        // Reflex kept AnimEntitySplineAnimLoop whole (core/game/build_scene_anim.c 006ba690, anim_ik_ent.c 006bb010; the client draws it,
        // OriginalWorld/OriginalAmbient.cs kind 2) and its anim reader still takes Untamed's unpacked version 11 (build_anim.c 0082bf10).
        // The core has no AnimEntitySplineWithStopLogic (0x1053), so a vehicle rides its spline as a plain spline entity: it does not
        // stop for a rider and has no collision.
        //   Reclass          level stage: the spline entities are kept as static models, so the meshes / materials / textures stages
        //                    convert their models as they do any scenery (a rigid multi-node model baked: --rigid-models bake)
        //   SplineEntities   track builder: the static ModelRSData the entities stage made for each becomes an
        //                    AnimEntitySplineAnimLoopRSData with Untamed's own spline values; the spline anims are shipped
        //   AnimToPc         an Untamed anim asset (big endian, unpacked version 11) in the PC byte order, its position keys moved
        public static readonly string[] SplineTypes = { "AnimEntitySplineAnimLoopRSData", "AnimEntitySplineWithStopLogicRSData" };
        public const string SPLINE_RULE = "frlife:spline";
        public const string SPLINE_TARGET = "AnimEntitySplineAnimLoopRSData";

        /// The level stage's class of an entity on a world of this file: an Untamed spline entity is kept as a static model.
        public static (string cls, string reflex, string reason, string rule) Reclass(UxLevelRow lv, string etype, (string cls, string reflex, string reason, string rule) c)
        {
            if (!Enabled(lv) || Array.IndexOf(SplineTypes, etype) < 0) return c;
            return ("keep", "ModelRSData", "plan-option3 part D: its model is converted as a static model and the track builder makes it a Reflex " + SPLINE_TARGET +
                " on its Untamed spline (UxFrLife)", SPLINE_RULE);
        }

        /// An Untamed anim asset (big endian; the unpacked form, version 11) in the PC byte order. world: the position keys are world
        /// coordinates (an animation spline) and move by (dx, dy, dz). shift (0 .. 1, a spline only): the keys of every track turned
        /// round by that share of the loop (the times stay), so an entity on this copy starts that far along the spline; the last key is
        /// then the first again.
        /// yOver (a spline only, issue #58): per SOURCE key of the first position track the height to write in the game's frame, NaN
        /// for the key's own (UxFrRoad.Road: the far road).
        public static byte[] AnimToPc(byte[] d, bool world, double dx, double dy, double dz, double shift = 0, double[] yOver = null)
        {
            int o = 0;
            var w = new UxWriter(d.Length + 16);
            uint U() { uint v = UxBin.U32BE(d, o); o += 4; return v; }
            uint Copy() { uint v = U(); w.U32(v); return v; }
            int version = -(int)U(); w.U32((uint)(-version));
            if (version != 11) throw new UxException("UxFrLife: anim version " + version + " (only the unpacked version 11 is converted)");
            if (Copy() == 0x12345678u) throw new UxException("UxFrLife: a packed anim");
            Copy();                                             // +0x48
            uint names = Copy();
            for (uint i = 0; i < names; i++) { int len = (int)Copy(); w.Bytes(UxBin.Slice(d, o, len)); o += len; }
            Copy();                                             // the length in seconds
            Copy(); Copy();
            uint nPos = Copy(), nRot = Copy();
            uint nFloat = Copy(), keyBones = Copy(), flag30 = Copy();
            if (nFloat != 0 || keyBones != 0 || flag30 != 0) throw new UxException("UxFrLife: an anim with float or bone key tracks (" + nFloat + ", " + keyBones + ", " + flag30 + ")");
            Copy(); Copy(); Copy();
            // key k of a turned track is the source key Turn(k, count)
            int Turn(uint k, uint cnt) => TurnKey((int)k, (int)cnt, shift);
            for (uint t = 0; t < nPos; t++)
            {
                uint cnt = Copy(); Copy();
                int at = o;
                for (uint k = 0; k < cnt; k++)
                {   // time, x, y, z
                    w.U32(UxBin.U32BE(d, at + 16 * (int)k));
                    int q = at + 16 * Turn(k, cnt) + 4;
                    float x = UxBin.F32BE(d, q), y = UxBin.F32BE(d, q + 4), z = UxBin.F32BE(d, q + 8);
                    if (world) { x = (float)(x + dx); y = (float)(y + dy); z = (float)(z + dz); }
                    if (world && yOver != null && t == 0) { int sk = Turn(k, cnt); if (sk < yOver.Length && !double.IsNaN(yOver[sk])) y = (float)yOver[sk]; }
                    var b = new byte[12]; UxBin.PutF32(b, 0, x); UxBin.PutF32(b, 4, y); UxBin.PutF32(b, 8, z); w.Bytes(b);
                }
                o = at + 16 * (int)cnt;
            }
            for (uint t = 0; t < nRot; t++)
            {
                uint cnt = Copy(); Copy();
                int at = o;
                for (uint k = 0; k < cnt; k++)
                {   // time, then the packed rotation: four 16-bit words (half angle, axis x, y, z: core/game/phys_quat.c)
                    w.U32(UxBin.U32BE(d, at + 12 * (int)k));
                    int q = at + 12 * Turn(k, cnt) + 4;
                    var b = new byte[8];
                    for (int i = 0; i < 4; i++) { b[2 * i] = d[q + 2 * i + 1]; b[2 * i + 1] = d[q + 2 * i]; }
                    w.Bytes(b);
                }
                o = at + 12 * (int)cnt;
            }
            if (o != d.Length) throw new UxException("UxFrLife: " + (d.Length - o) + " bytes left after the tracks of an anim");
            return w.ToArray();
        }

        /// The source key that key k of a track of cnt keys holds when the track is turned round by `shift` of the loop (AnimToPc).
        public static int TurnKey(int k, int cnt, double shift)
        {
            if (!(shift > 0) || cnt < 3) return k;
            int loop = cnt - 1, s = (int)Math.Round(shift * loop) % loop;
            return ((k == cnt - 1 ? 0 : k) + s) % loop;
        }

        static int S16BE(byte[] d, int o) => (short)((d[o] << 8) | d[o + 1]);
        static int U16BE(byte[] d, int o) => (d[o] << 8) | d[o + 1];
        /// The world matrix a spline gives its entity at its first key (the core's rx_spline_entity_sample 006bb6e0: the packed rotation
        /// of core/game/phys_quat.c as a matrix in the spline's own axis order, the position), moved by (dx, dy, dz): where a
        /// one-key spline parks its vehicle.
        public static double[] SplineStartMatrix(byte[] d, double dx, double dy, double dz)
        {
            int o = 8;
            uint U() { uint v = UxBin.U32BE(d, o); o += 4; return v; }
            U(); uint names = U();
            for (uint i = 0; i < names; i++) { int len = (int)U(); o += len; }
            o += 12;
            uint nPos = U(), nRot = U();
            o += 24;
            if (nPos < 1 || nRot < 1) throw new UxException("UxFrLife: a spline without a position or a rotation track");
            uint pc = U(); U();
            if (pc < 1) throw new UxException("UxFrLife: a spline without a position key");
            double px = UxBin.F32BE(d, o + 4), py = UxBin.F32BE(d, o + 8), pz = UxBin.F32BE(d, o + 12);
            o += 16 * (int)pc;
            for (uint t = 1; t < nPos; t++) { uint c = U(); U(); o += 16 * (int)c; }
            uint rc = U(); U();
            if (rc < 1) throw new UxException("UxFrLife: a spline without a rotation key");
            double h = U16BE(d, o + 4) * (Math.PI / 4096.0), sn = Math.Sin(h) / 32767.0;
            double qx = S16BE(d, o + 6) * sn, qy = S16BE(d, o + 8) * sn, qz = S16BE(d, o + 10) * sn, qw = Math.Cos(h);
            if (qw < 0) { qx = -qx; qy = -qy; qz = -qz; qw = -qw; }
            double x2 = 2 * qx, y2 = 2 * qy, z2 = 2 * qz, xx = x2 * qx, yy = y2 * qy, zz = z2 * qz, wx = x2 * qw, wy = y2 * qw, wz = z2 * qw, xy = x2 * qy, xz = x2 * qz, yz = y2 * qz;
            return UxEntities.F32List(new double[]
            {
                1 - (yy + zz), xy + wz, xz - wy, 0,
                xz + wy, yz - wx, 1 - (yy + xx), 0,
                -(xy - wz), -(1 - (xx + zz)), -(wx + yz), 0,
                px + dx, py + dy, pz + dz, 1,
            });
        }

        /// The rows whose parked stop-logic vehicles (one-key splines) stand on the ground (worlds-a, 2026-11-21). Untamed stands an
        /// AnimEntitySplineWithStopLogic on its terrain whatever the spline's height; a parked one's single key holds one default height
        /// for the whole world (Sutherlin y 921.5 over ground at 84 .. 137, Kittery 131 .. 200 ft up, Greenfield 96 ft up), so the static
        /// model floated. Del Sol's rows too since 2026-11-21 (issue #58: its three parked cars at the diner stood 34 ft up).
        public static bool ParkOnGround(UxLevelRow lv) => lv != null && UxCommon.IsFrMeshGround(lv);

        /// A static matrix stood on the ground: its translation's y = ground(x, z) and its axes rebuilt as the core stands a stop-logic
        /// vehicle (build_scene_anim_untamed.c rx_stop_logic_vf19, after the game's own code): the up row (row 1) becomes the ground's
        /// normal N (central differences 4 ft either side), R = F x U, the forward row F' = N x R, the right row N x F'. Issue #58 (the
        /// owner's ride, 2026-11-22): the earlier rule turned whichever row lay nearest the world's up onto N, and the diner's parked
        /// cars, whose key leaves the forward row nearest the world's up, stood on their noses.
        public static double[] StandOnGround(double[] m, Func<double, double, double> ground)
        {
            double x = m[12], z = m[14], d = 4.0;
            double gx = (ground(x + d, z) - ground(x - d, z)) / (2 * d), gz = (ground(x, z + d) - ground(x, z - d)) / (2 * d);
            if (double.IsNaN(gx) || double.IsNaN(gz)) { gx = 0; gz = 0; }      // at the ground's edge: upright
            double[] N = { -gx, 1.0, -gz };
            double[] U = { m[4], m[5], m[6] }, F = { m[8], m[9], m[10] };
            double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
            double[] Unit(double[] a) { double l = Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]); return l > 1e-9 ? new[] { a[0] / l, a[1] / l, a[2] / l } : null; }
            N = Unit(N);
            double[] R = Cross(F, U), F2 = Unit(Cross(N, R));
            if (F2 == null) return UxEntities.F32List(m);     // no forward left across the normal: kept as it was
            double[] R2 = Cross(N, F2);
            var o = (double[])m.Clone();
            for (int k = 0; k < 3; k++) { o[k] = R2[k]; o[4 + k] = N[k]; o[8 + k] = F2[k]; }
            o[13] = ground(x, z);
            return UxEntities.F32List(o);
        }

        static void SetAttr(UxElem e, string name, string value)
        {
            foreach (var a in e.attrs) if (a.name == name) { a.type = 1; a.str = value; a.raw = null; return; }
            throw new UxException("UxFrLife: attr " + name + " not on " + e.tag);
        }
        /// A FloatRSData property element, as the stock scenes write one.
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
        /// An AssetRSData property element: a copy of the ModelAsset property of the entity with another name and asset.
        static UxElem AssetProp(UxElem modelAssetProp, string name, string asset, string type)
        {
            var p = modelAssetProp.DeepCopy();
            SetAttr(p, "name", name);
            SetAttr(p.children[0], "name", asset); SetAttr(p.children[0], "type", type);
            return p;
        }
        /// An Untamed spline entity (level.json row) with LockToLeader set and a SplinePosition of its own (>= 0).
        static bool Locked(JObj e)
        {
            var p = e.Get("props") as JObj; if (p == null) return false;
            object l = p.Get("LockToLeader"), s = p.Get("SplinePosition");
            bool lk = l is bool b ? b : l != null && UxJson.Num(l) == 1;
            return lk && s != null && UxJson.Num(s) >= 0;
        }
        static long ElemId(UxElem e)
        {
            foreach (var a in e.attrs) if (a.name == "entityId" && a.raw != null && a.raw.Length >= 4) return UxBin.U32LE(a.raw, 0);
            return -1;
        }

        /// One anim asset to ship.
        public sealed class Anim { public string name; public byte[] data; public string origin; }

        /// Turns the static models of the kept Untamed spline entities (level.json: SPLINE_RULE) into SPLINE_TARGET entities, in place in
        /// `lists` (the converted Base and FreeRide entities). levelDoc: level.json; entitiesDoc: the record of the entities stage (its
        /// specs name the Untamed entity and part each element came from); baseHasAnim(name): the base already holds that anim asset.
        /// Returns the anim assets to ship; rec: one record per entity (made or left as it is, with the reason).
        public static List<Anim> SplineEntities(UxDiscLevel disc, UxLevelRow lv, double lift, JObj levelDoc, JObj entitiesDoc, IList<List<UxElem>> lists,
            Func<string, bool> baseHasAnim, out List<object> rec, CancellationToken cancel = default, Func<double, double, double> ground = null, UxFrRoad.FarSurface far = null)
        {
            var anims = new List<Anim>(); rec = new List<object>();
            var (sx, sz) = UxCommon.SrcShift(lv);
            // the Untamed entities
            var src = new Dictionary<long, JObj>();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                var e = (JObj)eo;
                if (Array.IndexOf(SplineTypes, e.Get("type") as string) < 0 || (e.Get("cls") as string) != "keep") continue;
                src[UxJson.Int(e.Get("id"))] = e;
            }
            if (src.Count == 0) return anims;
            // the elements the entities stage made of them: Untamed id -> (element id, parts, origin offset zero)
            var made = new Dictionary<long, List<(long id, long parts, bool zero)>>();
            foreach (object so in UxJson.Arr(entitiesDoc.Get("entities")))
            {
                var s = (JObj)so; var from = s.Get("source") as JObj;
                if (from == null || !(from.Get("id") is long uid) || !src.ContainsKey(uid)) continue;
                bool zero = true;
                if (from.Get("origin_offset") is List<object> oo) foreach (object x in oo) if (UxJson.Num(x) != 0) zero = false;
                if (!made.TryGetValue(uid, out var l)) made[uid] = l = new List<(long, long, bool)>();
                l.Add((UxJson.Int(s.Get("id")), from.Get("parts") is long np ? np : 1, zero));
            }
            var byId = new Dictionary<long, (List<UxElem> list, int at)>();
            foreach (var list in lists) for (int i = 0; i < list.Count; i++) { long id = ElemId(list[i]); if (id >= 0) byId[id] = (list, i); }
            // the moving entities of each spline, in id order: entity j of m starts j / m of the loop along it (Untamed starts each at a
            // random point; the parts of one model must start together, so the start is fixed and each entity rides its own turned copy)
            var ids = new List<long>(src.Keys); ids.Sort();
            var onSpline = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
            var keys = new Dictionary<long, uint>();
            foreach (long uid in ids)
            {
                string sp = ((src[uid].Get("props") as JObj)?.Get("AnimationSpline") as JObj)?.Get("asset") as string;
                if (string.IsNullOrEmpty(sp) || !disc.HasExtractFile("anim/" + sp + ".anim") || !made.ContainsKey(uid)) continue;
                keys[uid] = UxBin.U32BE(disc.ReadExtractFile("anim/" + sp + ".anim", cancel), 8);
                if (keys[uid] <= 1) continue;
                if (!onSpline.TryGetValue(sp, out var l)) onSpline[sp] = l = new List<long>();
                l.Add(uid);
            }
            // issue #58 finding 3 (UxFrRoad): the road of a stop-logic vehicle over the kept far models. Its keys there take the height of the
            // surface that is seen, and the runs of such keys are named to the core, which keeps the spline's height inside them
            var roads = new Dictionary<string, UxFrRoad.Baked>(StringComparer.OrdinalIgnoreCase);
            if (far != null && far.Triangles > 0 && ground != null && ParkOnGround(lv))
                foreach (var kv in onSpline)
                {
                    bool stop = false; foreach (long m in kv.Value) if ((src[m].Get("type") as string) == UxFrBehave.STOP_TYPE) stop = true;
                    if (!stop) continue;
                    var bk = UxFrRoad.Road(disc.ReadExtractFile("anim/" + kv.Key + ".anim", cancel), sx, lift, sz, ground, far);
                    bool any = false; foreach (bool f in bk.far) if (f) any = true;
                    if (any) roads[kv.Key] = bk;
                }
            var shipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Ship(string name, string source, bool world, double shift)
            {
                if (!shipped.Add(name) || baseHasAnim(name)) return;
                byte[] raw = disc.ReadExtractFile("anim/" + source + ".anim", cancel);
                roads.TryGetValue(source, out var road);
                anims.Add(new Anim { name = name, data = AnimToPc(raw, world, sx, lift, sz, shift, world ? road?.y : null), origin = "UxFrLife: Untamed anim " + source +
                    (world ? " (an animation spline, moved with the world" + (shift > 0 ? ", started " + Math.Round(100 * shift) + " % along" : "") +
                        (road != null ? ", its keys over the far models on the seen surface" : "") + ")" : "") });
            }
            foreach (long uid in ids)
            {
                cancel.ThrowIfCancellationRequested();
                var e = src[uid]; var props = (JObj)e.Get("props");
                var r = new JObj().Set("untamed_id", uid).Set("name", e.Get("name")).Set("untamed_type", e.Get("type")).Set("model", (props.Get("ModelAsset") as JObj)?.Get("asset"));
                rec.Add(r);
                string spline = (props.Get("AnimationSpline") as JObj)?.Get("asset") as string, loop = (props.Get("LoopingAnimation") as JObj)?.Get("asset") as string;
                r.Set("spline", spline);
                if (!made.TryGetValue(uid, out var parts)) { r.Set("made", "none").Set("why", "the entities stage made no element of it (model not converted)"); continue; }
                // every way out below leaves no stray static model behind: the matrix of the entity is an editor position, not where it is seen
                string why = null;
                foreach (var pt in parts)
                {
                    if (!pt.zero) why = "a part model has an origin offset (the spline gives the origin of the model itself)";
                    else if (!byId.TryGetValue(pt.id, out var hit)) why = "its element " + pt.id + " is not among the converted entities";
                    else if (((string)hit.list[hit.at].children[0].Attr("namespace")).Replace(UxCommon.NS_PREFIX, "") != "ModelRSData") why = "its element is a " + hit.list[hit.at].children[0].Attr("namespace");
                }
                if (why == null && !keys.ContainsKey(uid)) why = "no animation spline asset " + spline;
                // a node animation (a propeller, a combine's reel, a boat's rocking) on a model the mesh stage baked rigid: it rides its spline
                // as a rigid model and the node animation is not played (worlds-b, 2026-11-21: Greenfield's crop duster and combine were left
                // out before; every world whose spline entities all had LoopingAnimation Editor_Default, Del Sol's, is byte-identical)
                // (a skinned model, a person, stays left out: its rigid copy would ride in the bind pose)
                string stillLoop = null;
                if (why == null && !string.IsNullOrEmpty(loop) && !string.Equals(loop, "Editor_Default", StringComparison.OrdinalIgnoreCase))
                {
                    if ((e.Get("model") as JObj)?.Get("skinned") is bool sk && !sk) stillLoop = loop;
                    else why = "it plays the node animation " + loop + " on a model converted without its nodes (a skinned model)";
                }
                if (stillLoop != null) r.Set("node_anim_not_played", stillLoop + " (the model is the mesh stage's rigid copy, without its nodes)");
                if (why != null)
                {
                    var gone = new HashSet<long>(); foreach (var pt in parts) gone.Add(pt.id);
                    foreach (var list in lists) list.RemoveAll(x => gone.Contains(ElemId(x)));
                    byId.Clear();
                    foreach (var list in lists) for (int i = 0; i < list.Count; i++) { long id = ElemId(list[i]); if (id >= 0) byId[id] = (list, i); }
                    r.Set("made", "none").Set("why", why + ": left out");
                    continue;
                }
                r.Set("parts", (long)parts.Count);
                if (keys[uid] <= 1)
                {   // a one-key spline: a parked vehicle, a static model at the point of the spline
                    double[] m = SplineStartMatrix(disc.ReadExtractFile("anim/" + spline + ".anim", cancel), sx, lift, sz);
                    if (ground != null && ParkOnGround(lv) && (e.Get("type") as string) == UxFrBehave.STOP_TYPE)
                    {
                        double y0 = m[13];
                        if (double.IsNaN(ground(m[12], m[14]))) r.Set("stood_on_ground", "no: no ground under it (the spline height kept)");
                        else
                        {
                            m = StandOnGround(m, ground);
                            r.Set("stood_on_ground", "spline key at y " + Math.Round(y0, 2) + ", the ground " + Math.Round(m[13], 2) + " (Untamed stands a stop-logic vehicle on its terrain)");
                            // issue #58 (the owner's ride, 2026-11-22): the tyres, not the model's origin, on the ground (UxFrRoad.TyreLift)
                            double tl = UxFrRoad.TyreLift(disc, (props.Get("ModelAsset") as JObj)?.Get("asset") as string, (props.Get("SurfaceAsset") as JObj)?.Get("asset") as string, cancel);
                            if (tl > 0)
                            {
                                int ur = 1; double ub = -1;   // the up row, the ground's normal since StandOnGround (issue #58)
                                double ul = Math.Sqrt(m[4 * ur] * m[4 * ur] + m[4 * ur + 1] * m[4 * ur + 1] + m[4 * ur + 2] * m[4 * ur + 2]), us = m[4 * ur + 1] < 0 ? -1.0 : 1.0;
                                var ml = (double[])m.Clone();
                                for (int k = 0; k < 3; k++) ml[12 + k] += us * tl * m[4 * ur + k] / ul;
                                m = UxEntities.F32List(ml);
                                r.Set("up", new List<object> { Math.Round(m[4], 3), Math.Round(m[5], 3), Math.Round(m[6], 3) }).Set("forward", new List<object> { Math.Round(m[8], 3), Math.Round(m[9], 3), Math.Round(m[10], 3) }).Set("tyre_lift_ft", tl).Set("ground_y", Math.Round(ground(m[12], m[14]), 2));
                            }
                        }
                    }
                    foreach (var pt in parts) UxEntities.SetValue(UxEntities.PropsOf(byId[pt.id].list[byId[pt.id].at])["Matrix"], m);
                    r.Set("made", "static").Set("why", "its spline has one key (a parked vehicle): a static model at the point of the spline")
                        .Set("xyz", new List<object> { Math.Round(m[12], 2), Math.Round(m[13], 2), Math.Round(m[14], 2) });
                    continue;
                }
                var mates = onSpline[spline];
                int j = mates.IndexOf(uid);
                double shift = mates.Count > 1 ? (double)j / mates.Count : 0;
                string asset = j > 0 ? spline + "_s" + j : spline;
                // one part, alone on its spline: the start Untamed gives it (-1: a random point); else the fixed start of its copy
                double speed = props.Get("SplineSpeed") != null ? UxJson.Num(props.Get("SplineSpeed")) : 0.05;
                double pos = parts.Count == 1 && mates.Count == 1 && props.Get("SplinePosition") != null ? UxJson.Num(props.Get("SplinePosition")) : 0.0;
                // a convoy (worlds-c, 2026-11-21): every entity on the spline has LockToLeader and its own SplinePosition >= 0 (Lakewood's
                // train: 47 cars, connectors and wheel sets at 0.014 .. 0.797 of TrainAnim; Sutherlin's boat pairs): each rides the one shared
                // spline at the place Untamed gives it, so the train stays one train (spread copies would scatter its cars over the loop).
                // No world before this had such a spline (Del Sol's cars have no LockToLeader): their rows are unchanged
                bool convoy = mates.Count > 1 && mates.TrueForAll(m => Locked(src[m]));
                if (convoy) { shift = 0; asset = spline; pos = UxJson.Num(props.Get("SplinePosition")); r.Set("convoy", "LockToLeader on all " + mates.Count + " entities of the spline: its own SplinePosition on the shared spline"); }
                double loopSpeed = props.Get("LoopingSpeed") != null ? UxJson.Num(props.Get("LoopingSpeed")) : 1.0;
                foreach (var pt in parts)
                {
                    var rs = byId[pt.id].list[byId[pt.id].at].children[0];
                    SetAttr(rs, "namespace", UxCommon.NS_PREFIX + UxFrBehave.SplineTarget(e.Get("type") as string, SPLINE_TARGET));   // part H: a stop-logic vehicle keeps its class
                    UxElem modelProp = null;
                    foreach (var c in rs.children) if ((c.Attr("name") as string) == "ModelAsset") modelProp = c;
                    if (modelProp == null) throw new UxException("UxFrLife: the element of " + uid + " has no ModelAsset");
                    rs.children.Add(AssetProp(modelProp, "LoopingAnimation", "Editor_Default", "anim"));
                    rs.children.Add(FloatProp("LoopingSpeed", loopSpeed));
                    rs.children.Add(AssetProp(modelProp, "AnimationSpline", asset, "anim"));
                    rs.children.Add(FloatProp("SplineSpeed", speed));
                    rs.children.Add(FloatProp("SplinePosition", pos));
                    rs.children.Add(FloatProp("RepeatDelay", props.Get("RepeatDelay") != null ? UxJson.Num(props.Get("RepeatDelay")) : 0.0));
                    rs.children.Add(BoolProp("LockToLeader", false));
                    if ((e.Get("type") as string) == UxFrBehave.STOP_TYPE) UxFrBehave.StopProps(rs, props);   // part H: StopDistance
                    if ((e.Get("type") as string) == UxFrBehave.STOP_TYPE && roads.TryGetValue(spline, out var rd))
                    {   // issue #58 finding 3: the far runs of this copy of the road, as spline times
                        double sh = shift; int kn = rd.time.Length;
                        UxFrRoad.AddRuns(rs, UxFrRoad.Runs(rd, k => TurnKey(k, kn, sh)));
                    }
                }
                if ((e.Get("type") as string) == UxFrBehave.STOP_TYPE && roads.TryGetValue(spline, out var rdr))
                {
                    double sh = shift; int kn = rdr.time.Length; var rl = new List<object>();
                    foreach (var (f0, t0) in UxFrRoad.Runs(rdr, k => TurnKey(k, kn, sh))) rl.Add(new List<object> { Math.Round(f0, 3), Math.Round(t0, 3) });
                    r.Set("far_road", UxJson.Obj(UxJson.Parse(UxJson.Dumps(rdr.rec))).Set("runs_s", rl).Set("how", "inside a run the core keeps the spline's height (the seen surface: the far model, or the ground under its fade)"));
                }
                Ship(asset, spline, true, shift);
                Ship("Editor_Default", "Editor_Default", false, 0);
                var pids = new List<object>(); foreach (var pt in parts) pids.Add(pt.id);
                r.Set("made", "spline").Set("ids", pids).Set("spline_asset", asset).Set("start_share", Math.Round(shift, 4)).Set("spline_speed", speed).Set("spline_position", pos)
                    .Set("stop_logic", (e.Get("type") as string) == "AnimEntitySplineWithStopLogicRSData" ? "AnimEntitySplineWithStopLogic (part H): stops for riders and the vehicles ahead on its road, StopDistance " + (props.Get("StopDistance") ?? 100.0) + " ft; no collision" : null);
            }
            return anims;
        }
    }
}
