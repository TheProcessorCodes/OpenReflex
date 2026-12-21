// MX vs ATV Untamed converter: the animated models of a free ride world (plan-option3 part G, 2026-11-20). Every free ride world with
// mesh ground (UxCommon.IsFrMeshGround); every other build never reaches this file's work and stays byte-identical.
//
// Untamed's animated entities (AnimEntity*, TrackSideFlagHolder, SXSeatedCameraMan) were dropped because the mesh stage bakes a model
// into one rigid piece and nothing converted anims. What was found (plan file, "Part G: animated models"):
//   * an Untamed .model IS Reflex's PC v4 model in big-endian (header, node matrices, 44-byte node records, node-name pool, LODs,
//     20-byte bindings, material-name pool, flags, order); a skinned one has header word 2 = 1. So a model keeps its node tree and
//     bind pose by a plain byte-order turn (ModelToPc).
//   * an Untamed .surface is the Xbox v4 container the Alive importer already converts (AliveConverters.Surfaces): Xenon vertex
//     declarations expanded into the client's PC layout (FLOAT16 positions and UVs, FLOAT3 normals / tangents, D3DCOLOR, UBYTE4 blend
//     indices through the group's bone palette). Untamed's skinned groups (flags 0x0003000N, N weights per vertex) carry FLOAT16_4
//     weights; the PC form is UBYTE4N (flags 0x40003): SurfaceToPc.
//   * every anim the free ride worlds' animated entities play is the unpacked version 11 form with plain position / rotation tracks per
//     node name (no float or bone-key tracks), which the Reflex anim reader takes as it is once its byte order is turned
//     (UxFrLife.AnimToPc, world = false). The core binds a track to the model node of the same name (case-insensitive).
//   * the client draws every animated entity the core reports (OriginalWorld/OriginalAmbient.cs): skinned surfaces by their weights,
//     rigid ones on their node, posed from the core's node world matrices. Nothing new is needed there.
// The work:
//   Reclass        level stage: the types this file PLACES keep cls "drop" (the entities stage makes nothing of them) with this file's
//                  rule and reason; WantsMaterials: the closure takes the MaterialList materials of every animated entity, so the
//                  materials / textures stages convert them by name.
//   Build          track builder: for every animated entity of level.json, its model + surface (nodes and skin kept) and every anim it
//                  names are converted and shipped (Shipped tells under which name); the PLACED types become Reflex entities:
//                    AnimEntitySingleAnimLoopRSData   as itself (windmills, fans, windsocks, sitting / standing crowd loops)
//                    TrackSideFlagHolderRSData        as itself (Reflex's flagger class, Untamed's model and IdleAnimation / WaveFlag)
//                    ScoreTowerFlagHolderRSData       as itself, the same way (issue #59: Untamed's FlagPerson, the score tower's flagger, is
//                                                     TrackFlagPerson's rig: the same 31 node names, 4 skinned groups, 1,288 vertices, the
//                                                     same two anims; its policy is demote, which a skinned model never passed)
//                    SXSeatedCameraManRSData          a static ModelRSData (its Untamed model is one rigid node with no animation; the
//                                                     core's class 0x106b is not built)
//                  The animals and birds (AnimEntityRoamingProximity / Proximity / Soaring) are NOT placed here: their entities belong
//                  to the behaviour work (UxFrBehave), which reads Shipped for the model and anim names.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrAnim
    {
        public static bool Enabled(UxLevelRow lv) => lv != null && UxCommon.IsFrMeshGround(lv);
        public const string RULE = "frlife:anim";
        /// The rows whose moving spline loops (AnimEntitySplineAnimLoop, not stop logic) play their Untamed node animation on the node-kept
        /// copy of their model (issue #67 finding 12: Clearwater's helicopter, whose LoopingAnimation HP_Helicopter turns its TProp and BProp
        /// rotors; SplineNodeAnims). Lakewood (issue #64): the train's 24 wheel sets (TrainWheels1), whose Train_Wheels turns the TrainW01 /
        /// TrainW02 axles a full turn per 1 s loop (the root holds its bind pose) at Untamed's LoopingSpeed 4; the two sets under the engine
        /// keep Untamed's 1.4 x scale (the core scales a spline loop's pose by its matrix). Every other row's spline loops ride as the mesh
        /// stage's rigid copy, byte for byte: Greenfield's crop duster, Sutherlin's biplane and boats and Kittery's boat play node animations
        /// too, not looked at yet.
        public static readonly string[] NodeAnimWorlds = UxCommon.WithFrRutVariantsOf(new[] { "clearwater-fr", "lakewood-fr" });
        public static bool NodeAnims(UxLevelRow lv) => Enabled(lv) && Array.IndexOf(NodeAnimWorlds, lv.shortName) >= 0;
        /// The Untamed types this file turns into Reflex entities.
        public static readonly string[] PlacedTypes = { "AnimEntitySingleAnimLoopRSData", "TrackSideFlagHolderRSData", "SXSeatedCameraManRSData", "ScoreTowerFlagHolderRSData" };
        /// The two flagger classes (Reflex's TrackSideFlagHolder 0x1038 / ScoreTowerFlagHolder 0x1039: the same ModelAsset, IdleAnimation, WaveFlag).
        static bool FlagHolder(string t) => t == "TrackSideFlagHolderRSData" || t == "ScoreTowerFlagHolderRSData";
        /// An Untamed type whose model and anims this file converts (the spline entities excepted: UxFrLife keeps them as static models).
        public static bool AssetType(string t) => t != null && (t.StartsWith("AnimEntity", StringComparison.Ordinal) || Array.IndexOf(PlacedTypes, t) >= 0)
            && Array.IndexOf(UxFrLife.SplineTypes, t) < 0;

        /// The level stage's class of an entity of a placed type on a world of this file (still "drop": the track builder makes it).
        /// ScoreTowerFlagHolderRSData's policy is demote (a static CollisionRSData), which its skinned model never passed (the level stage
        /// dropped it as an unconverted model): here it is taken like the track-side flag holders.
        public static (string cls, string reflex, string reason, string rule) Reclass(UxLevelRow lv, string etype, (string cls, string reflex, string reason, string rule) c)
        {
            if (!Enabled(lv) || Array.IndexOf(PlacedTypes, etype) < 0 || c.cls != "drop" && !(etype == "ScoreTowerFlagHolderRSData" && c.cls == "demote")) return c;
            return ("drop", null, "plan-option3 part G: not made by the entities stage; the track builder converts its model with its nodes and skin and its " +
                "animation, and places it (UxFrAnim)", RULE);
        }
        /// The closure takes the MaterialList of this entity (level stage, after the kept entities' closure).
        public static bool WantsMaterials(UxLevelRow lv, string etype, string cls) => Enabled(lv) && (cls == "drop" && AssetType(etype) || SplinePerson(etype, cls));
        /// A spline entity the level stage dropped (worlds-b: a skinned model, a person riding a path; Build places it when its model is
        /// skinned). No Del Sol spline entity is dropped.
        public static bool SplinePerson(string etype, string cls) => cls == "drop" && Array.IndexOf(UxFrLife.SplineTypes, etype) >= 0;

        // ------------------------------------------------------------------------------------------------ what was shipped
        static readonly Dictionary<string, string> s_shipped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// The package name of a converted Untamed asset (name, type "model" / "surface" / "anim"), or null when this build did not ship
        /// it. Valid after Build ran (the track builder's entity pass); the behaviour work (UxFrBehave) reads it.
        public static string Shipped(string name, string type)
        {
            lock (s_shipped) return name != null && s_shipped.TryGetValue(type + "|" + name, out string r) ? r : null;
        }

        // ------------------------------------------------------------------------------------------------ models
        /// An Untamed (big-endian) v4 model in the Reflex PC byte order, its node tree, bind pose and skin flag kept. assetName goes in the
        /// header's name field (the core pairs a model with the surface asset of that name); materials (null: the model's own): one per
        /// binding, written into the material-name pool.
        public static byte[] ModelToPc(byte[] d, string assetName, IList<string> materials, out JObj info)
        {
            UxBin.Require(d.Length >= 172, "model: too short");
            var h = new uint[10]; for (int i = 0; i < 10; i++) h[i] = UxBin.U32BE(d, 4 * i);
            if (h[0] != 0x88aabb00u || h[1] != 4) throw new UxException("not an Untamed v4 model");
            long count = h[3], namesSize = h[4], lods = h[5], matSize = h[6], binds = h[7], refs = h[8];
            if (count < 1 || count > 255) throw new UxException("model: " + count + " nodes");
            long expected = 172L + count * 108L + namesSize + lods * 12L + binds * 20L + matSize + refs * 5L;
            if (expected != d.Length) throw new UxException("model: " + d.Length + " bytes, the layout says " + expected);
            int pNames = (int)(172 + count * 108), pLods = (int)(pNames + namesSize), pBinds = (int)(pLods + lods * 12), pMats = (int)(pBinds + binds * 20), pFlags = (int)(pMats + matSize);
            // the bindings' material names
            var mats = new List<string>();
            for (int i = 0; i < binds; i++) mats.Add(UxBin.CStr(d, pMats + (int)UxBin.U32BE(d, pBinds + 20 * i), (int)(matSize - UxBin.U32BE(d, pBinds + 20 * i))));
            bool own = materials == null || materials.Count != binds;
            if (!own) { mats.Clear(); foreach (string m in materials) mats.Add(m ?? ""); }
            var pool = new UxWriter(); var offs = new List<uint>();
            foreach (string m in mats) { offs.Add((uint)pool.Length); pool.Bytes(Encoding.ASCII.GetBytes(m)).U8(0); }
            byte[] matPool = pool.ToArray();
            var o = new UxWriter(d.Length + matPool.Length);
            for (int i = 0; i < 10; i++) o.U32(i == 6 ? (uint)matPool.Length : h[i]);
            var nb = new byte[128]; byte[] an = Encoding.ASCII.GetBytes(assetName); UxBin.Require(an.Length < 128, "model: asset name too long");
            Buffer.BlockCopy(an, 0, nb, 0, an.Length); o.Bytes(nb);
            int p = 0xA8;
            int words = (int)(1 + count * 16 + count * 11);
            for (int i = 0; i < words; i++, p += 4) o.U32(UxBin.U32BE(d, p));
            o.Bytes(d, pNames, (int)namesSize);
            for (int i = 0; i < lods * 3; i++) o.U32(UxBin.U32BE(d, pLods + 4 * i));
            for (int i = 0; i < binds; i++)
                for (int k = 0; k < 5; k++) o.U32(k == 0 ? offs[i] : UxBin.U32BE(d, pBinds + 20 * i + 4 * k));
            o.Bytes(matPool);
            o.Bytes(d, pFlags, (int)refs);
            for (int i = 0; i < refs; i++) o.U32(UxBin.U32BE(d, pFlags + (int)refs + 4 * i));
            // the node names, and the root record's radius (+8 of the 44-byte record)
            var names = new List<object>();
            for (int i = 0; i < count; i++) names.Add(UxBin.CStr(d, pNames + (int)UxBin.U32BE(d, (int)(172 + count * 64) + 44 * i), (int)namesSize - (int)UxBin.U32BE(d, (int)(172 + count * 64) + 44 * i)));
            double radius = UxBin.F32BE(d, (int)(172 + count * 64) + 8);
            info = new JObj().Set("nodes", count).Set("skinned", h[2] != 0).Set("bindings", binds).Set("surface_groups", refs).Set("lods", lods)
                .Set("radius_ft", Math.Round(radius, 1)).Set("node_names", names).Set("materials", own ? "the model's own" : "the entity's MaterialList");
            return o.ToArray();
        }

        // ------------------------------------------------------------------------------------------------ surfaces
        // Xenon declaration types: (PC type, PC size)
        const uint X_F16_4 = 0x1a2360, X_DEC3N = 0x2a2187, X_F16_2 = 0x2c235f, X_COLOR = 0x182886, X_UBYTE4 = 0x1a2286, X_UBYTE4N = 0x1a2086;
        static readonly Dictionary<uint, (int pc, int size)> s_types = new Dictionary<uint, (int, int)>
        {
            { X_F16_4, (16, 8) }, { X_DEC3N, (2, 12) }, { X_F16_2, (15, 4) }, { X_COLOR, (4, 4) }, { X_UBYTE4, (5, 4) }, { X_UBYTE4N, (8, 4) },
        };
        /// An Untamed (Xbox v4, big-endian) surface in the client's PC layout (Content/RfxData.cs ParseSurfaces), one stream per group:
        /// FLOAT16_4 positions, FLOAT3 normals / tangents (from DEC3N), FLOAT16_2 UVs, D3DCOLOR, UBYTE4 blend indices; a skinned group's
        /// FLOAT16_4 blend weights become UBYTE4N (rounded, summing to 255) and its flags 0x40003. Ported from AliveConverters.Surfaces.
        public static byte[] SurfaceToPc(byte[] s, out JObj info)
        {
            UxBin.Require(s.Length >= 16 && UxBin.U32BE(s, 0) == 0x99bbcc00u && UxBin.U32BE(s, 4) == 4, "not an Untamed v4 surface");
            int count = (int)UxBin.U32BE(s, 8);
            UxBin.Require(count > 0 && count <= 4096, "surface: group count");
            long cursor = 12 + (long)count * 352;
            UxBin.Require(cursor + 4 <= s.Length && UxBin.U32BE(s, (int)cursor) == 0, "surface: data start");
            cursor += 4;
            var headers = new List<byte[]>(); var buffers = new List<byte[]>();
            long skinnedGroups = 0, verts = 0;
            for (int g = 0; g < count; g++)
            {
                int q = 12 + g * 352;
                var w = new uint[88]; for (int k = 0; k < 88; k++) w[k] = UxBin.U32BE(s, q + 4 * k);
                // the record read from 4 bytes before it (as AliveConverters.Surfaces): word 0 the container's zero / the previous record's
                // last word, 2 = -1, 3 flags, 4 prims, 5 vertices, 6 index bytes, decls at +28, 67 streams, 68 stream 0 bytes, 84 palette
                uint flags = w[3], prims = w[4], nv = w[5], ib = w[6], streams = w[67], vb = w[68];
                bool skinned = (flags & 0xffff0000u) == 0x30000u;
                uint pal = skinned ? w[84] : 0;
                if (!(flags == 0 || skinned)) throw new UxException("surface group " + g + ": flags 0x" + flags.ToString("x"));
                if (streams > 1) throw new UxException("surface group " + g + ": " + streams + " vertex streams (only one is converted)");
                UxBin.Require(nv > 0 && nv <= 65535 && ib == ((long)prims + 2) * 2 && vb > 0 && vb % nv == 0 && pal <= 256, "surface group " + g + ": buffers");
                UxBin.Require(cursor + pal + ib + vb <= s.Length, "surface group " + g + ": payload");
                int stride = (int)(vb / nv);
                var decls = new List<(int offset, uint typ, int usage, int outoff, int size)>(); int outstride = 0;
                var header = new byte[352];
                for (int k = 1; k < 7; k++) UxBin.PutU32(header, 4 * k, w[k]);
                UxBin.PutU32(header, 12, skinned ? 0x40003u : 0u);
                bool terminated = false, weights = false, indices = false;
                for (int dd = 0; dd < 20; dd++)
                {
                    int at = q + 28 + dd * 12;
                    int stream = UxBin.U16BE(s, at), offset = UxBin.U16BE(s, at + 2); uint typ = UxBin.U32BE(s, at + 4);
                    int usage = s[at + 9], index = s[at + 10];
                    if (stream == 255) { PutDecl(header, 28 + dd * 8, 255, 0, 17, 0, 0); terminated = true; break; }
                    if (stream != 0 || !s_types.TryGetValue(typ, out var ty)) throw new UxException("surface group " + g + ": vertex element type 0x" + typ.ToString("x") + " stream " + stream);
                    int outType = ty.pc, size = ty.size;
                    if (usage == 1 && typ == X_F16_4) { outType = 8; size = 4; weights = true; }      // blend weights: FLOAT16_4 -> UBYTE4N
                    else if (usage == 1) weights = true;
                    if (usage == 2) indices = true;
                    UxBin.Require(offset + (typ == X_F16_4 ? 8 : 4) <= stride, "surface group " + g + ": element outside the vertex");
                    PutDecl(header, 28 + dd * 8, 0, outstride, outType, usage, index);
                    decls.Add((offset, typ, usage, outstride, size));
                    outstride += size;
                }
                UxBin.Require(terminated, "surface group " + g + ": unterminated declaration");
                if (skinned && !(weights && indices && pal > 0)) throw new UxException("surface group " + g + ": skinned without blend weights / indices / palette");
                UxBin.PutU32(header, 188, 1); UxBin.PutU32(header, 192, (uint)(nv * outstride));
                UxBin.PutU32(header, 256, pal);
                var palette = UxBin.Slice(s, (int)cursor, (int)pal);
                cursor += pal;
                var idx = new byte[ib];
                for (int k = 0; k < ib / 2; k++)
                {
                    int v = UxBin.U16BE(s, (int)cursor + 2 * k);
                    UxBin.Require(v < nv, "surface group " + g + ": index outside the vertices");
                    idx[2 * k] = (byte)v; idx[2 * k + 1] = (byte)(v >> 8);
                }
                cursor += ib;
                var vtx = new byte[nv * outstride];
                foreach (var (offset, typ, usage, outoff, size) in decls)
                    for (int v = 0; v < nv; v++)
                    {
                        int at = (int)cursor + v * stride + offset, dest = v * outstride + outoff;
                        if (typ == X_DEC3N)
                        {
                            uint word = UxBin.U32BE(s, at);
                            for (int k = 0; k < 3; k++)
                            {
                                int x = (int)((word >> (10 * k)) & 1023);
                                double f = Math.Max(-1.0, ((x & 512) != 0 ? x - 1024 : x) / 511.0);
                                UxBin.PutF32(vtx, dest + 4 * k, (float)f);
                            }
                        }
                        else if (typ == X_F16_4 && usage == 1)
                        {   // weights: the four halves -> bytes summing to 255 (the largest takes the rounding rest)
                            var f = new double[4]; double sum = 0;
                            for (int k = 0; k < 4; k++) { f[k] = Math.Max(0.0, UxNp.HalfToFloat(UxBin.U16BE(s, at + 2 * k))); if (double.IsNaN(f[k])) f[k] = 0; sum += f[k]; }
                            if (sum <= 0) { f[0] = 1; sum = 1; }
                            var b = new int[4]; int tot = 0, big = 0;
                            for (int k = 0; k < 4; k++) { b[k] = (int)Math.Round(255.0 * f[k] / sum); tot += b[k]; if (f[k] > f[big]) big = k; }
                            b[big] += 255 - tot;
                            for (int k = 0; k < 4; k++) vtx[dest + k] = (byte)Math.Max(0, Math.Min(255, b[k]));
                        }
                        else if (typ == X_F16_4 || typ == X_F16_2)
                            for (int k = 0; k < size; k += 2) { vtx[dest + k] = s[at + k + 1]; vtx[dest + k + 1] = s[at + k]; }
                        else
                            for (int k = 0; k < 4; k++) vtx[dest + k] = s[at + 3 - k];
                    }
                cursor += vb;
                headers.Add(header);
                buffers.Add(UxBin.Concat(UxBin.Concat(palette, idx), vtx));
                if (skinned) skinnedGroups++;
                verts += nv;
            }
            UxBin.Require(cursor == s.Length, "surface: trailing data");
            var o = new UxWriter(s.Length * 2);
            o.U32(0x99bbcc00u).U32(4).U32((uint)count);
            foreach (var hd in headers) o.Bytes(hd);
            o.U32(0);
            foreach (var bf in buffers) o.Bytes(bf);
            info = new JObj().Set("groups", (long)count).Set("skinned_groups", skinnedGroups).Set("vertices", verts);
            return o.ToArray();
        }
        static void PutDecl(byte[] b, int at, int stream, int offset, int type, int usage, int index)
        {
            UxBin.PutU16(b, at, (ushort)stream); UxBin.PutU16(b, at + 2, (ushort)offset);
            b[at + 4] = (byte)type; b[at + 5] = 0; b[at + 6] = (byte)usage; b[at + 7] = (byte)index;
        }

        // ------------------------------------------------------------------------------------------------ anims
        /// The node names an anim's tracks bind to (the names table of the unpacked form), and its track and key counts.
        public static (List<string> names, int posTracks, int rotTracks, long keys, double seconds) AnimFacts(byte[] d)
        {
            int o = 0;
            uint U() { uint v = UxBin.U32BE(d, o); o += 4; return v; }
            U(); U(); U();
            uint n = U(); var names = new List<string>();
            for (uint i = 0; i < n; i++) { int len = (int)U(); names.Add(UxBin.CStr(d, o, len)); o += len; }
            double sec = UxBin.F32BE(d, o); o += 4;
            U(); U();
            uint nPos = U(), nRot = U();
            o += 24;
            long keys = 0;
            for (uint t = 0; t < nPos; t++) { uint c = U(); U(); keys += c; o += 16 * (int)c; }
            for (uint t = 0; t < nRot; t++) { uint c = U(); U(); keys += c; o += 12 * (int)c; }
            return (names, (int)nPos, (int)nRot, keys, sec);
        }
        /// Does an anim (the unpacked form, as AnimFacts reads it) move anything: a position track with a key more than 1e-4 ft from its
        /// first key, or a rotation track with a packed rotation unlike its first key's (issue #61: a held pose is not played).
        public static bool AnimMoves(byte[] d)
        {
            int o = 0;
            uint U() { uint v = UxBin.U32BE(d, o); o += 4; return v; }
            U(); U(); U();
            uint n = U();
            for (uint i = 0; i < n; i++) { int len = (int)U(); o += len; }
            o += 4; U(); U();
            uint nPos = U(), nRot = U();
            o += 24;
            bool moves = false;
            for (uint t = 0; t < nPos; t++)
            {
                uint c = U(); U();
                for (int k = 1; k < c && !moves; k++)
                    for (int a = 0; a < 3; a++) if (Math.Abs(UxBin.F32BE(d, o + 16 * k + 4 + 4 * a) - UxBin.F32BE(d, o + 4 + 4 * a)) > 1e-4) moves = true;
                o += 16 * (int)c;
            }
            for (uint t = 0; t < nRot; t++)
            {
                uint c = U(); U();
                for (int k = 1; k < c && !moves; k++)
                    for (int b = 4; b < 12; b++) if (d[o + 12 * k + b] != d[o + b]) moves = true;
                o += 12 * (int)c;
            }
            return moves;
        }

        // ------------------------------------------------------------------------------------------------ elements
        static void SetAttr(UxElem e, string name, string value)
        {
            foreach (var a in e.attrs) if (a.name == name) { a.type = 1; a.str = value; a.raw = null; return; }
            throw new UxException("UxFrAnim: attr " + name + " not on " + e.tag);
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
        static UxElem AssetProp(UxElem modelAssetProp, string name, string asset, string type)
        {
            var p = modelAssetProp.DeepCopy();
            SetAttr(p, "name", name);
            SetAttr(p.children[0], "name", asset); SetAttr(p.children[0], "type", type);
            return p;
        }
        static JObj A(string name, string type) => new JObj().Set("asset", name).Set("type", type);
        static string AssetOf(JObj props, string k) => (props?.Get(k) as JObj)?.Get("asset") as string;
        static double Num(JObj props, string k, double dflt) => props?.Get(k) != null && !(props.Get(k) is JObj) ? UxJson.Num(props.Get(k)) : dflt;

        /// One asset to ship.
        public sealed class Asset { public string name, type, origin; public byte[] data; }

        /// The track builder's pass: converts the models and anims of every animated entity of level.json (cls drop, AssetType) and places
        /// the PlacedTypes in `baseList` (the FreeRide sub-scene's in `frList`). taken(name, type): the name is already used in the build
        /// or the base (a shipped asset then takes "UXA_" before its name). Returns the assets to ship; rec: the record.
        public static List<Asset> Build(UxDiscLevel disc, UxLevelRow lv, double lift, JObj levelDoc, UxEntities.Prototypes protos, List<UxElem> baseList,
            List<UxElem> frList, Func<string, string, bool> taken, out JObj rec, CancellationToken cancel = default)
        {
            lock (s_shipped) s_shipped.Clear();
            var assets = new List<Asset>();
            var ents = new List<object>(); var models = new JObj(); var anims = new JObj();
            var counts = new SortedDictionary<string, long[]>(StringComparer.Ordinal);     // type -> seen, assets converted, placed
            rec = new JObj().Set("entities", ents).Set("models", models).Set("anims", anims);
            if (!Enabled(lv)) return assets;
            var (sx, sz) = UxCommon.SrcShift(lv);
            var matName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if ((levelDoc.Get("closure") as JObj)?.Get("material") is JObj mc) foreach (var kv in mc.items) if (!matName.ContainsKey(kv.Key)) matName[kv.Key] = kv.Key;
            string MatName(string m) => m != null && matName.TryGetValue(m, out string c) ? c : m;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string NameFor(string want, string type)
            {
                string n = want;
                for (int k = 0; names.Contains(type + "|" + n) || taken(n, type); k++) n = (k == 0 ? "UXA_" : "UXA" + k + "_") + want;
                names.Add(type + "|" + n);
                return n;
            }
            // one converted model per (model, MaterialList); failures remembered
            var modelDone = new Dictionary<string, (string name, string why)>(StringComparer.OrdinalIgnoreCase);
            var modelCopies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            (string name, string why) Model(string model, string surface, List<string> ml)
            {
                string key = model + "\n" + surface + "\n" + string.Join("\n", ml);
                if (modelDone.TryGetValue(key, out var have)) return have;
                (string, string) r;
                try
                {
                    if (!disc.HasExtract(model, "model")) throw new UxException("no model " + model + " on the disc");
                    if (!disc.HasExtract(surface, "surface")) throw new UxException("no surface " + surface + " on the disc");
                    int copy = modelCopies.TryGetValue(model, out int c) ? c : 0; modelCopies[model] = copy + 1;
                    string want = copy == 0 ? model : model + "_m" + copy;
                    var mb0 = disc.ReadExtract(model, "model", cancel);
                    if (UxBin.F32BE(mb0, (int)(172 + UxBin.U32BE(mb0, 12) * 64) + 8) > UxLevel.SKY_MIN_RADIUS_FT)
                        throw new UxException("a sky dome (radius over " + UxLevel.SKY_MIN_RADIUS_FT + " ft): the template sky draws the sky");
                    string nm = NameFor(want, "model");
                    if (!taken(nm, "surface")) names.Add("surface|" + nm); else throw new UxException("the surface name " + nm + " is taken");
                    byte[] mb = ModelToPc(mb0, nm, ml.Count > 0 ? ml : null, out JObj mi);
                    byte[] sb = SurfaceToPc(disc.ReadExtract(surface, "surface", cancel), out JObj si);
                    if (UxJson.Int(mi.Get("surface_groups")) != UxJson.Int(si.Get("groups"))) throw new UxException("model has " + mi.Get("surface_groups") + " surface groups, surface " + si.Get("groups"));
                    assets.Add(new Asset { name = nm, type = "model", data = mb, origin = "UxFrAnim: Untamed model " + model + " (nodes and skin kept)" });
                    assets.Add(new Asset { name = nm, type = "surface", data = sb, origin = "UxFrAnim: Untamed surface " + surface });
                    models.Set(nm, mi.Set("source", model).Set("surface", si).Set("model_bytes", (long)mb.Length).Set("surface_bytes", (long)sb.Length));
                    lock (s_shipped) { if (copy == 0) { s_shipped["model|" + model] = nm; s_shipped["surface|" + model] = nm; } }
                    r = (nm, null);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { r = (null, ex.Message); }
                modelDone[key] = r;
                return r;
            }
            var animDone = new Dictionary<string, (string name, string why)>(StringComparer.OrdinalIgnoreCase);
            (string name, string why) Anim(string anim, string modelName)
            {
                if (animDone.TryGetValue(anim, out var have)) return have;
                (string, string) r;
                try
                {
                    if (!disc.HasExtract(anim, "anim")) throw new UxException("no anim " + anim + " on the disc");
                    byte[] raw = disc.ReadExtract(anim, "anim", cancel);
                    byte[] pc = UxFrLife.AnimToPc(raw, false, 0, 0, 0);
                    var f = AnimFacts(raw);
                    string nm = NameFor(anim, "anim");
                    assets.Add(new Asset { name = nm, type = "anim", data = pc, origin = "UxFrAnim: Untamed anim " + anim + " (byte order turned)" });
                    anims.Set(nm, new JObj().Set("source", anim).Set("seconds", Math.Round(f.seconds, 3)).Set("node_names", (long)f.names.Count)
                        .Set("position_tracks", (long)f.posTracks).Set("rotation_tracks", (long)f.rotTracks).Set("keys", f.keys).Set("bytes", (long)pc.Length).Set("md5", UxBin.Md5(pc)));
                    lock (s_shipped) s_shipped["anim|" + anim] = nm;
                    r = (nm, null);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { r = (null, ex.Message); }
                animDone[anim] = r;
                return r;
            }

            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                cancel.ThrowIfCancellationRequested();
                var e = (JObj)eo; string type = e.Get("type") as string;
                if (!AssetType(type) || (e.Get("cls") as string) != "drop" || (e.Get("rule") as string) == UxFrDress.SKIP_RULE) continue;      // (SKIP_RULE: not in Untamed's free ride)
                if (!counts.TryGetValue(type, out var cnt)) counts[type] = cnt = new long[3];
                cnt[0]++;
                var props = e.Get("props") as JObj; long uid = UxJson.Int(e.Get("id"));
                string model = AssetOf(props, "ModelAsset"), surface = AssetOf(props, "SurfaceAsset") ?? model;
                var r = new JObj().Set("untamed_id", uid).Set("name", e.Get("name")).Set("type", type).Set("subscene", e.Get("subscene")).Set("model", model);
                ents.Add(r);
                if (string.IsNullOrEmpty(model) || model == "Editor_Default") { r.Set("made", "none").Set("why", "no model"); continue; }
                var ml = new List<string>();
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll) ml.Add((m as JObj)?.Get("asset") as string ?? "");
                var (mname, mwhy) = Model(model, surface, ml);
                if (mname == null) { r.Set("made", "none").Set("why", "model not converted: " + mwhy); continue; }
                r.Set("model_asset", mname);
                // every anim the entity names
                var animProps = new JObj(); bool animFail = false;
                foreach (var kv in props.items)
                {
                    if (!(kv.Value is JObj av) || (av.Get("type") as string) != "anim") continue;
                    string an = av.Get("asset") as string;
                    if (string.IsNullOrEmpty(an) || string.Equals(an, "Editor_Default", StringComparison.OrdinalIgnoreCase)) continue;
                    var (aname, awhy) = Anim(an, mname);
                    animProps.Set(kv.Key, aname ?? ("not converted: " + awhy));
                    if (aname == null) animFail = true;
                }
                r.Set("anims", animProps);
                cnt[1]++;
                if (Array.IndexOf(PlacedTypes, type) < 0) { r.Set("made", "assets").Set("why", "its entity belongs to the behaviour work (UxFrBehave)"); continue; }
                string loop = FlagHolder(type) ? "IdleAnimation" : type == "AnimEntitySingleAnimLoopRSData" ? "LoopingAnimation" : null;
                if (loop != null && (animFail || !(animProps.Get(loop) is string la) || la.StartsWith("not converted", StringComparison.Ordinal)))
                { r.Set("made", "none").Set("why", "its " + loop + " was not converted"); continue; }
                if (FlagHolder(type) && !(animProps.Get("WaveFlag") is string)) { r.Set("made", "none").Set("why", "no WaveFlag anim"); continue; }
                // the element: a ModelRSData of the stock prototype, then the class and its props
                double[] m16 = null;
                if (e.Get("matrix") is List<object> ml16 && ml16.Count == 16) { m16 = new double[16]; for (int i = 0; i < 16; i++) m16[i] = UxJson.Num(ml16[i]); }
                if (m16 == null) { r.Set("made", "none").Set("why", "no matrix"); continue; }
                double[] mtx = UxEntities.Lifted(m16, new[] { sx, 0.0, sz }, lift);
                // the element names each material in the closure's spelling (the disc's): an entity may name one in another case (Kittery
                // Point's FortPerson5: CrowdPerson6Skin, converted as CrowdPerson6skin), which the asset collection does not resolve
                var mats = new List<object>(); foreach (string m in ml) mats.Add(A(MatName(m), "material"));
                var sp = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", A(mname, "model")).Set("SurfaceAsset", A(mname, "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                var spec = new UxEntities.Spec { id = uid + UxEntities.ID_OFFSET, name = e.Get("name") as string ?? type, type = "ModelRSData", subscene = (e.Get("subscene") as string) == "FreeRide" ? "FreeRide" : "Base", matrix = mtx, props = sp };
                UxElem el;
                try { el = UxEntities.SpecToElem(spec, protos); }
                catch (UxException ex) { r.Set("made", "none").Set("why", "element: " + ex.Message); continue; }
                string made = "static";
                if (type != "SXSeatedCameraManRSData")
                {
                    var rs = el.children[0];
                    SetAttr(rs, "namespace", UxCommon.NS_PREFIX + type);
                    UxElem modelProp = null;
                    foreach (var c in rs.children) if ((c.Attr("name") as string) == "ModelAsset") modelProp = c;
                    if (modelProp == null) throw new UxException("UxFrAnim: the ModelRSData prototype has no ModelAsset");
                    if (type == "AnimEntitySingleAnimLoopRSData")
                    {
                        rs.children.Add(AssetProp(modelProp, "LoopingAnimation", (string)animProps.Get("LoopingAnimation"), "anim"));
                        rs.children.Add(FloatProp("LoopingSpeed", Num(props, "LoopingSpeed", 1.0)));
                        rs.children.Add(BoolProp("RandomAnimStart", Num(props, "RandomAnimStart", 1) != 0));
                        made = "single_anim_loop";
                    }
                    else
                    {   // TrackSideFlagHolder / ScoreTowerFlagHolder: the idle loop and the wave (the passing / yellow and the checkered / white flag
                        // textures are left out: optional, not converted; in free ride, activity kind 8, the score tower takes no race event, core
                        // world_flag_holders.c rx_score_tower_activity_init, so it only ever plays its IdleAnimation)
                        rs.children.Add(AssetProp(modelProp, "IdleAnimation", (string)animProps.Get("IdleAnimation"), "anim"));
                        rs.children.Add(AssetProp(modelProp, "WaveFlag", (string)animProps.Get("WaveFlag"), "anim"));
                        made = type == "ScoreTowerFlagHolderRSData" ? "score_tower_flag_holder" : "flag_holder";
                    }
                }
                (spec.subscene == "FreeRide" ? frList : baseList).Add(el);
                cnt[2]++;
                r.Set("made", made).Set("id", spec.id).Set("xyz", new List<object> { Math.Round(mtx[12], 2), Math.Round(mtx[13], 2), Math.Round(mtx[14], 2) });
            }
            // people riding a path (worlds-b, 2026-11-21: Clearwater's Ferris wheel and Berserker riders): a spline entity whose model is
            // skinned is dropped by the level stage (a skinned model is not baked) and UxFrLife never sees it. Here it becomes an
            // AnimEntitySplineAnimLoop on its node-kept, skinned model playing its LoopingAnimation (a sitting loop), riding its own spline
            // shipped in the world frame as UxFrLife ships one. Reached only by a dropped spline entity with a skinned model: Del Sol has
            // none (its spline entities are all kept), so its builds are byte-identical.
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                cancel.ThrowIfCancellationRequested();
                var e = (JObj)eo; string type = e.Get("type") as string;
                if (!SplinePerson(type, e.Get("cls") as string) || (e.Get("rule") as string) == UxFrDress.SKIP_RULE || !((e.Get("model") as JObj)?.Get("skinned") is bool sk && sk)) continue;
                const string KEY = "AnimEntitySplineAnimLoopRSData (skinned, on a path)";
                if (!counts.TryGetValue(KEY, out var cnt)) counts[KEY] = cnt = new long[3];
                cnt[0]++;
                var props = e.Get("props") as JObj; long uid = UxJson.Int(e.Get("id"));
                string model = AssetOf(props, "ModelAsset"), surface = AssetOf(props, "SurfaceAsset") ?? model;
                string loopAnim = AssetOf(props, "LoopingAnimation"), spline = AssetOf(props, "AnimationSpline");
                var r = new JObj().Set("untamed_id", uid).Set("name", e.Get("name")).Set("type", type).Set("subscene", e.Get("subscene")).Set("model", model).Set("spline", spline);
                ents.Add(r);
                if (string.IsNullOrEmpty(model) || model == "Editor_Default") { r.Set("made", "none").Set("why", "no model"); continue; }
                if (string.IsNullOrEmpty(spline) || !disc.HasExtract(spline, "anim")) { r.Set("made", "none").Set("why", "no animation spline " + spline); continue; }
                byte[] rawSpline = disc.ReadExtract(spline, "anim", cancel);
                if (rawSpline.Length < 12 || UxBin.U32BE(rawSpline, 8) <= 1) { r.Set("made", "none").Set("why", "its spline has one key"); continue; }
                var ml = new List<string>();
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll) ml.Add((m as JObj)?.Get("asset") as string ?? "");
                var (mname, mwhy) = Model(model, surface, ml);
                if (mname == null) { r.Set("made", "none").Set("why", "model not converted: " + mwhy); continue; }
                string aname = "Editor_Default";
                if (!string.IsNullOrEmpty(loopAnim) && !string.Equals(loopAnim, "Editor_Default", StringComparison.OrdinalIgnoreCase))
                {
                    var (an, awhy) = Anim(loopAnim, mname);
                    if (an == null) { r.Set("made", "none").Set("why", "its LoopingAnimation was not converted: " + awhy); continue; }
                    aname = an;
                }
                string sname = NameFor(spline, "anim");
                byte[] spc = UxFrLife.AnimToPc(rawSpline, true, sx, lift, sz, 0);
                assets.Add(new Asset { name = sname, type = "anim", data = spc, origin = "UxFrAnim: Untamed anim " + spline + " (an animation spline, moved with the world)" });
                anims.Set(sname, new JObj().Set("source", spline).Set("spline", true).Set("bytes", (long)spc.Length).Set("md5", UxBin.Md5(spc)));
                cnt[1]++;
                double[] m16 = null;
                if (e.Get("matrix") is List<object> ml16 && ml16.Count == 16) { m16 = new double[16]; for (int i = 0; i < 16; i++) m16[i] = UxJson.Num(ml16[i]); }
                if (m16 == null) { r.Set("made", "none").Set("why", "no matrix"); continue; }
                double[] mtx = UxEntities.Lifted(m16, new[] { sx, 0.0, sz }, lift);
                var mats = new List<object>(); foreach (string m in ml) mats.Add(A(MatName(m), "material"));
                var sp = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", A(mname, "model")).Set("SurfaceAsset", A(mname, "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                var spec = new UxEntities.Spec { id = uid + UxEntities.ID_OFFSET, name = e.Get("name") as string ?? type, type = "ModelRSData", subscene = (e.Get("subscene") as string) == "FreeRide" ? "FreeRide" : "Base", matrix = mtx, props = sp };
                UxElem el;
                try { el = UxEntities.SpecToElem(spec, protos); }
                catch (UxException ex) { r.Set("made", "none").Set("why", "element: " + ex.Message); continue; }
                var rs = el.children[0];
                SetAttr(rs, "namespace", UxCommon.NS_PREFIX + "AnimEntitySplineAnimLoopRSData");
                UxElem modelProp = null;
                foreach (var c in rs.children) if ((c.Attr("name") as string) == "ModelAsset") modelProp = c;
                if (modelProp == null) throw new UxException("UxFrAnim: the ModelRSData prototype has no ModelAsset");
                double pos = Num(props, "SplinePosition", 0.0), speed = Num(props, "SplineSpeed", 0.05);
                rs.children.Add(AssetProp(modelProp, "LoopingAnimation", aname, "anim"));
                rs.children.Add(FloatProp("LoopingSpeed", Num(props, "LoopingSpeed", 1.0)));
                rs.children.Add(AssetProp(modelProp, "AnimationSpline", sname, "anim"));
                rs.children.Add(FloatProp("SplineSpeed", speed));
                rs.children.Add(FloatProp("SplinePosition", pos));
                rs.children.Add(FloatProp("RepeatDelay", Num(props, "RepeatDelay", 0.0)));
                rs.children.Add(BoolProp("LockToLeader", false));
                (spec.subscene == "FreeRide" ? frList : baseList).Add(el);
                cnt[2]++;
                r.Set("made", "spline_person").Set("id", spec.id).Set("model_asset", mname).Set("anims", new JObj().Set("LoopingAnimation", aname).Set("AnimationSpline", sname))
                    .Set("spline_speed", speed).Set("spline_position", pos);
            }
            // the spline vehicles and aircraft (UxFrLife draws them from the mesh stage's baked, rigid copy): their Untamed models keep named
            // nodes (VehicleWheel_FR / FL / BR / BL on the cars, Pilot on the ultralight) but no anim plays on them in Untamed (LoopingAnimation
            // Editor_Default): the wheels are turned by the stop-logic class's code. A node-kept copy is shipped for that class (Shipped).
            var splineModels = new JObj();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                var e = (JObj)eo;
                if (Array.IndexOf(UxFrLife.SplineTypes, e.Get("type") as string) < 0 || (e.Get("cls") as string) != "keep") continue;
                var props = e.Get("props") as JObj;
                string model = AssetOf(props, "ModelAsset"), surface = AssetOf(props, "SurfaceAsset") ?? model;
                if (string.IsNullOrEmpty(model) || splineModels.Has(model)) continue;
                var ml = new List<string>();
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll) ml.Add((m as JObj)?.Get("asset") as string ?? "");
                var (mname, mwhy) = Model(model, surface, ml);
                splineModels.Set(model, mname != null ? (object)new JObj().Set("asset", mname).Set("nodes", (models.Get(mname) as JObj)?.Get("node_names")) : "not converted: " + mwhy);
            }
            rec.Set("spline_models", splineModels);
            // issue #60 finding 1: a moving stop-logic vehicle that UxFrRoad.WheelModels draws from its node-kept copy (a model with wheel nodes)
            // plays its Untamed LoopingAnimation when that is not Editor_Default. Greenfield's combine: Combine_ARM, whose Combine_Blade track turns
            // the reel 360 deg per 0.333 s (its root and wheel tracks hold the bind pose). Converted here, so it ships under a free name (Shipped);
            // WheelModels names it in the entity. On the ten free ride worlds this is the only such vehicle (every other stop-logic vehicle names
            // Editor_Default), so no other build changes.
            // issue #61 finding 8: a moving spline-loop entity (AnimEntitySplineAnimLoop) whose rigid model plays a node animation that moves
            // (Sutherlin Valley's boats rock and bob, boat05 / boat02MovingBob; its biplane's blade turns, BiplaneBlade) is converted the same
            // way when every node the animation drives is on the node-kept copy; UxFrRoad.LoopModels then puts the entity on that copy (it takes
            // only the loops named here: Shipped(loop, "splineloop")). An animation that holds one pose is not played, the rigid copy already
            // draws it (Greenfield's crop duster propeller, CropDuster_B_PropB: 11 identical keys). On rebuild this also plays Clearwater's
            // helicopter, Kittery Point's fishing boat and Lakewood's train wheel sets; Del Sol, Crawley and Greenfield keep their bytes.
            var splineLoops = new JObj();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
            {
                var e = (JObj)eo; string type = e.Get("type") as string;
                bool stop = type == UxFrBehave.STOP_TYPE, loopClass = type == UxFrLife.SplineTypes[0];
                if (!stop && !loopClass || (e.Get("cls") as string) != "keep") continue;
                var props = e.Get("props") as JObj;
                string model = AssetOf(props, "ModelAsset"), loop = AssetOf(props, "LoopingAnimation"), spline = AssetOf(props, "AnimationSpline");
                if (string.IsNullOrEmpty(loop) || string.Equals(loop, "Editor_Default", StringComparison.OrdinalIgnoreCase) || splineLoops.Has(loop)) continue;
                string cname = Shipped(model, "model");
                if (cname == null || !((models.Get(cname) as JObj)?.Get("node_names") is List<object> nn)) continue;
                if (stop && !nn.Exists(x => x is string s && s.StartsWith(UxFrRoad.WHEEL_NODE, StringComparison.OrdinalIgnoreCase))) continue;
                if (loopClass && !((e.Get("model") as JObj)?.Get("skinned") is bool sk && !sk)) continue;   // a person rides its path as a spline_person (above)
                if (string.IsNullOrEmpty(spline) || !disc.HasExtract(spline, "anim")) continue;
                byte[] sraw = disc.ReadExtract(spline, "anim", cancel);
                if (sraw.Length < 12 || UxBin.U32BE(sraw, 8) <= 1) continue;   // parked: a one-key spline
                if (loopClass)
                {
                    if (!disc.HasExtract(loop, "anim")) { splineLoops.Set(loop, "not converted: no anim " + loop + " on the disc"); continue; }
                    byte[] araw = disc.ReadExtract(loop, "anim", cancel);
                    var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (object x in nn) if (x is string s) have.Add(s);
                    string miss = AnimFacts(araw).names.Find(x => !have.Contains(x));
                    if (miss != null) { splineLoops.Set(loop, "not played: it drives the node " + miss + ", which the node-kept copy " + cname + " lacks"); continue; }
                    if (!AnimMoves(araw)) { splineLoops.Set(loop, "not played: it holds one pose (the rigid copy draws it)"); continue; }
                }
                var (lname, lwhy) = Anim(loop, cname);
                splineLoops.Set(loop, lname ?? "not converted: " + lwhy);
                if (loopClass && lname != null) lock (s_shipped) s_shipped["splineloop|" + loop] = lname;
            }
            // issue #67 finding 12 (NodeAnimWorlds): a moving spline loop (AnimEntitySplineAnimLoop) whose model is not skinned and whose
            // node-kept copy (above) has every node its Untamed LoopingAnimation names plays that anim (SplineNodeAnims draws it from the copy):
            // Clearwater's helicopter, HP_Helicopter (TProp turns 361 deg and BProp 721 deg per 1.97 s loop; the root holds its bind pose)
            if (NodeAnims(lv))
                foreach (object eo in UxJson.Arr(levelDoc.Get("entities")))
                {
                    var e = (JObj)eo;
                    if ((e.Get("type") as string) != UxFrLife.SPLINE_TARGET || (e.Get("cls") as string) != "keep") continue;
                    if ((e.Get("model") as JObj)?.Get("skinned") is bool sk && sk) continue;
                    var props = e.Get("props") as JObj;
                    string model = AssetOf(props, "ModelAsset"), loop = AssetOf(props, "LoopingAnimation"), spline = AssetOf(props, "AnimationSpline");
                    if (string.IsNullOrEmpty(loop) || string.Equals(loop, "Editor_Default", StringComparison.OrdinalIgnoreCase) || splineLoops.Has(loop)) continue;
                    string cname = Shipped(model, "model");
                    if (cname == null || !((models.Get(cname) as JObj)?.Get("node_names") is List<object> nn)) continue;
                    if (string.IsNullOrEmpty(spline) || !disc.HasExtract(spline, "anim") || !disc.HasExtract(loop, "anim")) continue;
                    byte[] sraw = disc.ReadExtract(spline, "anim", cancel);
                    if (sraw.Length < 12 || UxBin.U32BE(sraw, 8) <= 1) continue;   // parked: a one-key spline
                    var tracks = AnimFacts(disc.ReadExtract(loop, "anim", cancel)).names;
                    if (!tracks.TrueForAll(tn => nn.Exists(x => x is string s && string.Equals(s, tn, StringComparison.OrdinalIgnoreCase))))
                    { splineLoops.Set(loop, "not converted: a track names a node " + model + " has not"); continue; }
                    var (lname, lwhy) = Anim(loop, cname);
                    splineLoops.Set(loop, lname ?? "not converted: " + lwhy);
                }
            if (splineLoops.items.Count > 0) rec.Set("spline_loops", splineLoops);
            var cj = new JObj();
            foreach (var kv in counts) cj.Set(kv.Key, new JObj().Set("entities", kv.Value[0]).Set("assets_converted", kv.Value[1]).Set("placed", kv.Value[2]));
            rec.Set("counts", cj).Set("shipped_assets", (long)assets.Count);
            return assets;
        }

        static long ElemId(UxElem e)
        {
            foreach (var a in e.attrs) if (a.name == "entityId" && a.raw != null && a.raw.Length >= 4) return UxBin.U32LE(a.raw, 0);
            return -1;
        }

        /// issue #67 finding 12, after Build and UxFrRoad.WheelModels (NodeAnimWorlds only): every moving spline loop of splineRec
        /// (UxFrLife.SplineEntities' record: made "spline", Untamed type AnimEntitySplineAnimLoop, "node_anim_not_played") whose node-kept
        /// model copy and LoopingAnimation Build shipped (shipped(name, type), Shipped) becomes ONE entity on that copy playing the anim: the
        /// first cell's element is replaced (same id, same class and spline properties, LoopingAnimation the shipped anim), the other cells'
        /// are removed, as WheelModels does for a car. The core plays a spline loop's LoopingAnimation when it is not Editor_Default (core
        /// build_scene_anim.c 006ba690, as the fairground riders' sitting loops), and the client poses each rigid group on its node. A spline
        /// loop it cannot do this for stays on its rigid cells, with the reason in its record ("node_anim").
        public static void SplineNodeAnims(UxDiscLevel disc, UxLevelRow lv, double lift, JObj levelDoc, UxEntities.Prototypes protos, IList<List<UxElem>> lists, List<object> splineRec,
            Func<string, string, string> shipped, CancellationToken cancel = default, IReadOnlyDictionary<string, string> materialMap = null)
        {
            if (splineRec == null || !NodeAnims(lv)) return;
            var (sx, sz) = UxCommon.SrcShift(lv);
            var src = new Dictionary<long, JObj>();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities"))) { var e = (JObj)eo; if (e.Get("id") != null) src[UxJson.Int(e.Get("id"))] = e; }
            var matName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if ((levelDoc.Get("closure") as JObj)?.Get("material") is JObj mc) foreach (var kv in mc.items) if (!matName.ContainsKey(kv.Key)) matName[kv.Key] = kv.Key;
            foreach (object ro in splineRec)
            {
                cancel.ThrowIfCancellationRequested();
                var r = ro as JObj;
                if (r == null || (r.Get("made") as string) != "spline" || (r.Get("untamed_type") as string) != UxFrLife.SPLINE_TARGET || !r.Has("node_anim_not_played")) continue;
                if (!(r.Get("ids") is List<object> ids) || ids.Count == 0 || !(r.Get("untamed_id") is long uid) || !src.TryGetValue(uid, out var e)) continue;
                var props = e.Get("props") as JObj;
                string model = r.Get("model") as string, loop = AssetOf(props, "LoopingAnimation");
                if (string.IsNullOrEmpty(model) || props == null || string.IsNullOrEmpty(loop)) continue;
                string mname = shipped(model, "model"), sname = shipped(model, "surface"), lname = shipped(loop, "anim");
                if (mname == null || sname == null) { r.Set("node_anim", "not played: the node-kept copy of " + model + " was not shipped"); continue; }
                if (lname == null) { r.Set("node_anim", "not played: " + loop + " was not converted (fr_anim spline_loops)"); continue; }
                var at = new List<(List<UxElem> list, int i)>();
                foreach (object io in ids)
                {
                    long id = UxJson.Int(io);
                    foreach (var list in lists) for (int i = 0; i < list.Count; i++) if (ElemId(list[i]) == id) at.Add((list, i));
                }
                if (at.Count != ids.Count) { r.Set("node_anim", "not played: " + (ids.Count - at.Count) + " of its elements were not found"); continue; }
                var mats = new List<object>(); string missing = null;
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll)
                {
                    string mn = (m as JObj)?.Get("asset") as string ?? "";
                    if (matName.TryGetValue(mn, out string have)) mn = have; else missing = missing ?? mn;
                    if (materialMap != null && materialMap.TryGetValue(mn, out string mapped)) mn = mapped;      // (the cells' lists were re-pointed by --material-map / --glass-map)
                    mats.Add(A(mn, "material"));
                }
                if (missing != null) { r.Set("node_anim", "not played: its material " + missing + " is not in the level's material closure"); continue; }
                double[] m16 = null;
                if (e.Get("matrix") is List<object> ml16 && ml16.Count == 16) { m16 = new double[16]; for (int i = 0; i < 16; i++) m16[i] = UxJson.Num(ml16[i]); }
                if (m16 == null) { r.Set("node_anim", "not played: no matrix"); continue; }
                var first = at[0];
                var oldRs = first.list[first.i].children[0];
                var sp = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", A(mname, "model")).Set("SurfaceAsset", A(sname, "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                var spec = new UxEntities.Spec { id = UxJson.Int(ids[0]), name = e.Get("name") as string ?? model, type = "ModelRSData", subscene = first.list == lists[0] ? "Base" : "FreeRide",
                    matrix = UxEntities.Lifted(m16, new[] { sx, 0.0, sz }, lift), props = sp };
                UxElem el;
                try { el = UxEntities.SpecToElem(spec, protos); }
                catch (UxException ex) { r.Set("node_anim", "not played: element: " + ex.Message); continue; }
                var rs = el.children[0];
                SetAttr(rs, "namespace", (string)oldRs.Attr("namespace"));
                var have0 = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in rs.children) have0.Add(c.Attr("name") as string ?? "");
                foreach (var c in oldRs.children)
                {   // the spline properties UxFrLife wrote on the cell
                    string cn = c.Attr("name") as string ?? "";
                    if (!have0.Contains(cn)) rs.children.Add(c);
                }
                bool set = false;
                foreach (var c in rs.children)
                    if ((c.Attr("name") as string) == "LoopingAnimation" && c.children.Count > 0) { SetAttr(c.children[0], "name", lname); set = true; }
                if (!set) throw new UxException("UxFrAnim: the spline element of " + uid + " has no LoopingAnimation");
                first.list[first.i] = el;
                var gone = new HashSet<long>(); for (int i = 1; i < ids.Count; i++) gone.Add(UxJson.Int(ids[i]));
                foreach (var list in lists) list.RemoveAll(x => gone.Contains(ElemId(x)));
                r.items.RemoveAll(kv => kv.Key == "node_anim_not_played");
                r.Set("ids", new List<object> { ids[0] }).Set("cells_removed", (long)gone.Count).Set("model_asset", mname)
                    .Set("node_anim", loop + " plays on the node-kept copy of " + model + " (shipped as " + lname + "), one entity");
            }
        }
    }
}
