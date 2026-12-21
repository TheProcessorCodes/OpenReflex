// MX vs ATV Untamed rider gear, the model side (UntamedGear.cs): Untamed's big-endian v4 model (nodes, bindings, LODs), its rider
// hierarchy merged into the Reflex-style rig the client's gear fit reads (Content/RxGearRig.cs), and the .rxmesh writer. Unity-free.
//
// The rig. Untamed's rider (BaseRider/Rider_Hierarchy, copied into every skinned gear model) has 73 nodes: Reflex's joints under other
// names plus helper bones (arm and forearm twists, a deltoid, an elbow, a knee, a toe, two hips). RxGearRig knows Reflex's names
// (MXRider_*) and measures the rig from the joints' rest positions, so the bones are renamed and the helpers merged at import:
//   MX_Rider_ROOT                          -> MXRider_Root
//   MX_Rider_Spine01 / 02                  -> MXRider_SpineA / SpineB
//   MX_Rider_Spine03, MX_Rider_Chest       -> MXRider_Chest       (Reflex has no SpineC: RxGearRig would drive one by the chest anyway)
//   MX_RiderRArmCollarBone                 -> MXRider_RCollar
//   MX_RiderRArm1 + arm twists + deltoid   -> MXRider_RArmA
//   MX_RiderRArm2 + forearm twists + elbow -> MXRider_RArmB
//   MX_RiderRArmPalm                       -> MXRider_RWrist
//   XM_Rider_RFingerNN                     -> MXRider_RFingerNN   (the same fourteen bones, the same numbering)
//   MX_Rider_RLeg1 / RLeg2 + knee          -> MXRider_RLegA / RLegB
//   MX_Rider_RFoot + toe                   -> MXRider_RFoot
//   MX_RiderRightHip                       -> half MXRider_Root, half MXRider_RLegA (a helper at the hip joint: the buttock follows the
//                                             thigh half way)
//   MX_Rider_Neck / Head                   -> MXRider_Neck / MXRider_Head
//   Helmet01 / Goggles01                   -> Helmet / Goggles
//   Jersey01 / Gloves01 / Boots01 /        -> Jersey / Gloves / Boots / ChestProtector (the nodes the surfaces are bound on)
//   ChestProtector01
// (the left side the same). A merged helper's weights are added to its joint's; a vertex keeps its four largest weights, summing to 1.
// The node table written keeps the Reflex-style nodes only, each with the rest (T pose) world matrix of the Untamed joint it is named
// after, in Untamed's order (a parent before its children). One change to the rest: Untamed's left foot frame is its right one turned
// half a turn about the foot's axis (its Y axis points to +x); Reflex's feet share one convention (Y to -x) and RxGearRig turns a boot
// by the difference of the two frames, so the left foot is written in Reflex's convention (the same bone, Y and Z negated). And the
// nodes the surfaces are bound on (Jersey, Gloves, Boots, ChestProtector: RxGearRig drives them by the root or by name, through their
// position only) are written unturned: some models carry them mirrored (Boots_Gaerne_SG10) or scaled by 11 (Chstprt_Fly).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UntamedGear
    {
        // ------------------------------------------------------------------------------------------ maths (double, column vectors)
        /// p' = r p + t (r: 3x3 row-major).
        internal sealed class Xf
        {
            public double[] r = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }; public double[] t = { 0, 0, 0 };
            public double[] Point(double[] p) => new[] { r[0] * p[0] + r[1] * p[1] + r[2] * p[2] + t[0], r[3] * p[0] + r[4] * p[1] + r[5] * p[2] + t[1], r[6] * p[0] + r[7] * p[1] + r[8] * p[2] + t[2] };
            /// a then-applied-after b: (a * b)(p) = a(b(p)).
            public static Xf Mul(Xf a, Xf b)
            {
                var o = new Xf();
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) o.r[3 * i + j] = a.r[3 * i] * b.r[j] + a.r[3 * i + 1] * b.r[3 + j] + a.r[3 * i + 2] * b.r[6 + j];
                o.t = a.Point(b.t);
                return o;
            }
            public Xf Clone() => new Xf { r = (double[])r.Clone(), t = (double[])t.Clone() };
        }

        // ------------------------------------------------------------------------------------------ Untamed's model
        internal sealed class GNode { public string name; public int parent; public Xf world; }
        internal sealed class GBinding { public string material; public int surface, node; }
        internal sealed class GModel
        {
            public string name; public readonly List<GNode> nodes = new List<GNode>(); public readonly List<GBinding> bindings = new List<GBinding>();
            public int lod0First, lod0Count;
            /// The first LOD's bindings (the nearest one: what the gear is drawn with).
            public IEnumerable<GBinding> Lod0 => bindings.Skip(lod0First).Take(lod0Count);
            public int Node(string n) { for (int i = 0; i < nodes.Count; i++) if (string.Equals(nodes[i].name, n, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
        }

        static uint U32(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        static float F32(byte[] d, int o) => BitConverter.ToSingle(BitConverter.GetBytes(U32(d, o)), 0);
        static string CStr(byte[] d, int o, int end) { int e = o; while (e < end && d[e] != 0) e++; return Encoding.ASCII.GetString(d, o, e - o); }

        /// The big-endian v4 .model: a 172-byte header (10 u32, the name at 40), per node a row-vector local matrix (translation in row 3)
        /// then a 44-byte record (name offset, parent), the names, the LODs (12 bytes each: binding count, first binding, byte offset), the
        /// 20-byte bindings (material name offset, surface group, node), the material names, then the surface references.
        internal static GModel ReadModel(byte[] d, string what)
        {
            UxBin.Require(d != null && d.Length >= 172 && U32(d, 0) == 0x88aabb00 && U32(d, 4) == 4, what + ": not a version 4 model");
            int count = (int)U32(d, 12), namesSize = (int)U32(d, 16), lods = (int)U32(d, 20), matSize = (int)U32(d, 24), nbind = (int)U32(d, 28), nref = (int)U32(d, 32);
            long want = 172L + count * 108L + namesSize + lods * 12L + nbind * 20L + matSize + nref * 5L;
            UxBin.Require(want == d.Length, what + ": model size " + d.Length + ", its header says " + want);
            int recAt = 172 + count * 64, namesAt = recAt + count * 44, lodAt = namesAt + namesSize, bindAt = lodAt + lods * 12, matsAt = bindAt + nbind * 20;
            var m = new GModel { name = CStr(d, 40, 172) };
            for (int i = 0; i < count; i++)
            {
                int o = 172 + i * 64;
                var l = new Xf();   // row-vector matrix W: p' = p W3 + W[3] -> column form r = W3 transposed
                for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) l.r[3 * b + a] = F32(d, o + (a * 4 + b) * 4);
                for (int a = 0; a < 3; a++) l.t[a] = F32(d, o + (12 + a) * 4);
                uint par = U32(d, recAt + i * 44 + 4);
                int p = par == 0xffffffff ? -1 : (int)par;
                UxBin.Require(p < i, what + ": node " + i + " comes before its parent");
                m.nodes.Add(new GNode { name = CStr(d, namesAt + (int)U32(d, recAt + i * 44), namesAt + namesSize), parent = p, world = p < 0 ? l : Xf.Mul(m.nodes[p].world, l) });
            }
            for (int i = 0; i < nbind; i++)
            {
                int o = bindAt + i * 20;
                var b = new GBinding { material = CStr(d, matsAt + (int)U32(d, o), matsAt + matSize), surface = (int)U32(d, o + 4), node = (int)U32(d, o + 8) };
                UxBin.Require(b.node >= 0 && b.node < count, what + ": binding " + i + " names node " + b.node);
                m.bindings.Add(b);
            }
            m.lod0First = 0; m.lod0Count = nbind;
            if (lods > 0)
            {
                m.lod0Count = (int)U32(d, lodAt); m.lod0First = (int)U32(d, lodAt + 4);
                UxBin.Require(m.lod0First >= 0 && m.lod0Count >= 0 && m.lod0First + m.lod0Count <= nbind, what + ": its first LOD names bindings " + m.lod0First + " + " + m.lod0Count + " of " + nbind);
            }
            return m;
        }

        // ------------------------------------------------------------------------------------------ the rig
        /// Untamed node -> the Reflex-style node it is merged into (the left side and the fingers by rule: Into).
        static readonly Dictionary<string, string> s_into = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "MX_Rider_ROOT", "MXRider_Root" }, { "MX_Rider_Spine01", "MXRider_SpineA" }, { "MX_Rider_Spine02", "MXRider_SpineB" },
            { "MX_Rider_Spine03", "MXRider_Chest" }, { "MX_Rider_Chest", "MXRider_Chest" },
            { "MX_RiderRArmCollarBone", "MXRider_RCollar" }, { "MX_RiderLArmCollarBone", "MXRider_LCollar" },
            { "MX_RiderRArm1", "MXRider_RArmA" }, { "MX_RiderRightDeltoidTranslation", "MXRider_RArmA" }, { "MX_RiderRightArmTwist1", "MXRider_RArmA" }, { "MX_RiderRightArmTwist2", "MXRider_RArmA" },
            { "MX_RiderLArm1", "MXRider_LArmA" }, { "MX_RiderLeftDeltoidTranslation", "MXRider_LArmA" }, { "MX_RiderLeftArmTwist1", "MXRider_LArmA" }, { "MX_Rider_LArmTwist02", "MXRider_LArmA" },
            { "MX_RiderRArm2", "MXRider_RArmB" }, { "MX_RiderRightElbow", "MXRider_RArmB" }, { "MX_RiderRightForearmTwist1", "MXRider_RArmB" }, { "MX_RiderRightForearmTwist2", "MXRider_RArmB" },
            { "MX_RiderLArm2", "MXRider_LArmB" }, { "MX_RiderLeftElbow", "MXRider_LArmB" }, { "MX_RiderLeftForearmTwist1", "MXRider_LArmB" }, { "MX_RiderLeftForearmTwist2", "MXRider_LArmB" },
            { "MX_RiderRArmPalm", "MXRider_RWrist" }, { "MX_RiderLArmPalm", "MXRider_LWrist" },
            { "MX_Rider_Neck", "MXRider_Neck" }, { "MX_Rider_Head", "MXRider_Head" }, { "Helmet01", "Helmet" }, { "Goggles01", "Goggles" },
            { "MX_Rider_RLeg1", "MXRider_RLegA" }, { "MX_Rider_RLeg2", "MXRider_RLegB" }, { "MX_RiderRightKnee", "MXRider_RLegB" }, { "MX_Rider_RFoot", "MXRider_RFoot" }, { "MX_Rider_RToe", "MXRider_RFoot" },
            { "MX_Rider_LLeg1", "MXRider_LLegA" }, { "MX_Rider_LLeg2", "MXRider_LLegB" }, { "MX_RiderLeftKnee", "MXRider_LLegB" }, { "MX_Rider_LFoot", "MXRider_LFoot" }, { "MX_Rider_LToe", "MXRider_LFoot" },
            { "Jersey01", "Jersey" }, { "Gloves01", "Gloves" }, { "Boots01", "Boots" }, { "ChestProtector01", "ChestProtector" },
            // (the hips: split, see s_split; their node-table place is the root's)
            { "MX_RiderRightHip", "MXRider_Root" }, { "MX_RiderLeftHip", "MXRider_Root" },
        };
        /// The Untamed joints whose rest matrix the Reflex-style node takes (the others are helpers merged into it).
        static readonly HashSet<string> s_primary = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MX_Rider_ROOT", "MX_Rider_Spine01", "MX_Rider_Spine02", "MX_Rider_Chest", "MX_RiderRArmCollarBone", "MX_RiderLArmCollarBone", "MX_RiderRArm1", "MX_RiderLArm1",
            "MX_RiderRArm2", "MX_RiderLArm2", "MX_RiderRArmPalm", "MX_RiderLArmPalm", "MX_Rider_Neck", "MX_Rider_Head", "Helmet01", "Goggles01",
            "MX_Rider_RLeg1", "MX_Rider_RLeg2", "MX_Rider_RFoot", "MX_Rider_LLeg1", "MX_Rider_LLeg2", "MX_Rider_LFoot", "Jersey01", "Gloves01", "Boots01", "ChestProtector01",
        };
        /// Helpers whose weights are shared between two Reflex-style nodes (half each).
        static readonly Dictionary<string, string[]> s_split = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "MX_RiderRightHip", new[] { "MXRider_Root", "MXRider_RLegA" } }, { "MX_RiderLeftHip", new[] { "MXRider_Root", "MXRider_LLegA" } },
        };
        /// The nodes the surfaces are bound on (written without their turn: the file's header).
        static readonly HashSet<string> s_binding = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Jersey", "Gloves", "Boots", "ChestProtector" };
        static readonly Regex s_finger = new Regex("^XM_Rider_([RL])Finger([0-9][0-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// The Reflex-style node an Untamed node goes into (null: not a rider node this importer knows) and whether it is that node's joint.
        internal static string Into(string untamed, out bool primary)
        {
            var f = s_finger.Match(untamed ?? "");
            if (f.Success) { primary = true; return "MXRider_" + f.Groups[1].Value.ToUpperInvariant() + "Finger" + f.Groups[2].Value; }
            primary = untamed != null && s_primary.Contains(untamed);
            return untamed != null && s_into.TryGetValue(untamed, out var to) ? to : null;
        }

        /// Every node name a written gear mesh may hold (the --check of tests/untamed_gear): what RxGearRig reads (or drives by name).
        public static IEnumerable<string> RigNodeNames()
        {
            var o = new List<string>();
            foreach (var kv in s_into) if (!o.Contains(kv.Value)) o.Add(kv.Value);
            foreach (string side in new[] { "R", "L" }) for (int i = 1; i <= 14; i++) o.Add("MXRider_" + side + "Finger" + i.ToString("00", CultureInfo.InvariantCulture));
            return o;
        }

        internal sealed class GRig
        {
            public readonly List<GNode> nodes = new List<GNode>();
            /// Per source node: the rig nodes its weights go to and their shares.
            public (int node, float share)[][] of;
            /// Per source node: the rig node it is placed on (rigid surfaces, bindings).
            public int[] at;
            public int Index(string n) { for (int i = 0; i < nodes.Count; i++) if (string.Equals(nodes[i].name, n, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
            /// One line per rig node: its name, parent and the Untamed node(s) merged into it (the report, the harness's --list).
            public readonly List<string> report = new List<string>();
        }

        /// Untamed's rider hierarchy (a skinned model's own copy, or BaseRider's) merged into the Reflex-style rig (the file's header).
        internal static GRig MergeRig(GModel src)
        {
            int n = src.nodes.Count;
            var target = new string[n]; var primary = new bool[n];
            for (int i = 0; i < n; i++)
            {
                target[i] = Into(src.nodes[i].name, out primary[i]);
                UxBin.Require(target[i] != null, src.name + ": rider node " + src.nodes[i].name + " is not one this importer knows");
            }
            var rig = new GRig { of = new (int, float)[n][], at = new int[n] };
            var joint = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < n; i++)
                if (primary[i]) { UxBin.Require(!joint.ContainsKey(target[i]), src.name + ": two joints for " + target[i]); joint[target[i]] = i; }
            foreach (string t in target.Distinct(StringComparer.OrdinalIgnoreCase)) UxBin.Require(joint.ContainsKey(t), src.name + ": no joint for " + t + " (only helpers)");
            foreach (var kv in joint.OrderBy(kv => kv.Value))
            {
                int s = kv.Value;
                // the parent: the Reflex-style node of the first ancestor that is not merged into this one
                int a = src.nodes[s].parent;
                while (a >= 0 && string.Equals(target[a], kv.Key, StringComparison.OrdinalIgnoreCase)) a = src.nodes[a].parent;
                int parent = a < 0 ? -1 : rig.Index(target[a]);
                if (a >= 0 && parent < 0) throw new UxException(src.name + ": the parent of " + kv.Key + " (" + target[a] + ") comes after it");
                var w = src.nodes[s].world.Clone();
                bool foot = kv.Key.EndsWith("Foot", StringComparison.OrdinalIgnoreCase) && kv.Key.StartsWith("MXRider_", StringComparison.OrdinalIgnoreCase), turned = false;
                if (foot && w.r[1] > 0)
                {   // (the left foot: its Y axis, column 1, points to +x: Y and Z negated, Reflex's convention: see the file's header)
                    for (int row = 0; row < 3; row++) { w.r[3 * row + 1] = -w.r[3 * row + 1]; w.r[3 * row + 2] = -w.r[3 * row + 2]; }
                    turned = true;
                }
                if (s_binding.Contains(kv.Key)) w.r = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
                rig.nodes.Add(new GNode { name = kv.Key, parent = parent, world = w });
                var merged = Enumerable.Range(0, n).Where(i => string.Equals(target[i], kv.Key, StringComparison.OrdinalIgnoreCase) && !s_split.ContainsKey(src.nodes[i].name)).Select(i => src.nodes[i].name);
                rig.report.Add(kv.Key.PadRight(24) + " " + (parent < 0 ? "-" : rig.nodes[parent].name).PadRight(18) + " <- " + string.Join(" + ", merged)
                    + string.Format(CultureInfo.InvariantCulture, "   ({0:0.000}, {1:0.000}, {2:0.000})", w.t[0], w.t[1], w.t[2]) + (turned ? "  (frame turned to Reflex's convention)" : ""));
            }
            for (int i = 0; i < n; i++)
            {
                rig.at[i] = rig.Index(target[i]);
                if (s_split.TryGetValue(src.nodes[i].name, out var two)) rig.of[i] = new[] { (rig.Index(two[0]), 0.5f), (rig.Index(two[1]), 0.5f) };
                else rig.of[i] = new[] { (rig.at[i], 1f) };
                foreach (var (node, _) in rig.of[i]) UxBin.Require(node >= 0, src.name + ": " + src.nodes[i].name + " goes to a node the rig lacks");
            }
            foreach (var kv in s_split)
                if (src.Node(kv.Key) >= 0) rig.report.Add(kv.Key.PadRight(24) + " split: " + string.Join(" + ", kv.Value.Select(x => "0.5 " + x)));
            return rig;
        }

        // ------------------------------------------------------------------------------------------ surfaces
        internal sealed class Part
        {
            public string material, from;              // the mesh's material name (the model's binding); where it came from (notes)
            public int node;                           // rig node (rigid: the node it hangs on; skinned: the binding's)
            public float[] pos, nrm, uv0, uv1; public int[] tris;
            public bool skinned; public byte[] bones; public float[] weights;   // 4 per vertex: rig node indices (255 none), weights summing to 1
            public int Verts => pos.Length / 3;
        }

        /// A surface group of the model as a mesh part: positions, normals (unit), UVs; skinned: the palette's bones merged into the rig.
        internal static Part MakePart(UxGroup g, GModel src, GRig rig, GBinding b, string what)
        {
            int n = g.nverts;
            UxBin.Require(g.pos != null && g.uv0 != null && g.uv0.IsFloat && g.tris != null, what + ": a surface without positions, texture coordinates or triangles");
            var p = new Part { material = b.material, from = what, node = rig.at[b.node], pos = new float[3 * n], nrm = new float[3 * n], tris = (int[])g.tris.Clone() };
            foreach (int k in p.tris) UxBin.Require(k >= 0 && k < n, what + ": a triangle names vertex " + k + " of " + n);
            p.uv0 = (float[])g.uv0.Floats(2).Clone();
            if (g.uv1 != null && g.uv1.IsFloat) { var u = g.uv1.Floats(2); if (u.Any(x => x != 0)) p.uv1 = (float[])u.Clone(); }
            for (int i = 0; i < n; i++)
            {
                double x = g.nrm != null ? g.nrm[3 * i] : 0, y = g.nrm != null ? g.nrm[3 * i + 1] : 1, z = g.nrm != null ? g.nrm[3 * i + 2] : 0;
                double l = Math.Sqrt(x * x + y * y + z * z); if (l < 1e-9) { x = 0; y = 1; z = 0; l = 1; }
                for (int a = 0; a < 3; a++) p.pos[3 * i + a] = g.pos[3 * i + a];
                p.nrm[3 * i] = (float)(x / l); p.nrm[3 * i + 1] = (float)(y / l); p.nrm[3 * i + 2] = (float)(z / l);
            }
            bool skinned = g.flags != 0 && g.bidx != null && g.bwgt != null && g.palette != null && g.npal > 0;
            if (!skinned) return p;
            // skinned: model space; the weights' bones through the group's palette (the UBYTE4 indices are stored reversed)
            p.skinned = true; p.bones = new byte[4 * n]; p.weights = new float[4 * n];
            var bi = g.bidx.u8; var bw = g.bwgt.Floats(4);
            UxBin.Require(bi != null && bi.Length >= 4 * n && bw.Length >= 4 * n, what + ": blend indices are not bytes");
            var acc = new Dictionary<int, double>();
            for (int i = 0; i < n; i++)
            {
                acc.Clear();
                for (int k = 0; k < 4; k++)
                {
                    float w = bw[4 * i + k]; int pal = bi[4 * i + 3 - k];
                    if (!(w > 0)) continue;
                    UxBin.Require(pal < g.npal, what + ": a vertex names bone " + pal + " of a " + g.npal + "-bone palette");
                    int sn = g.palette[pal];
                    UxBin.Require(sn < src.nodes.Count, what + ": the palette names node " + sn + " of " + src.nodes.Count);
                    foreach (var (node, share) in rig.of[sn]) acc[node] = (acc.TryGetValue(node, out double v) ? v : 0) + w * share;
                }
                var top = acc.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(4).ToList();
                double sum = top.Sum(kv => kv.Value);
                if (sum <= 1e-9) top = new List<KeyValuePair<int, double>> { new KeyValuePair<int, double>(p.node, 1) };
                if (sum <= 1e-9) sum = 1;
                for (int k = 0; k < 4; k++)
                {
                    if (k < top.Count) { p.bones[4 * i + k] = (byte)top[k].Key; p.weights[4 * i + k] = (float)(top[k].Value / sum); }
                    else { p.bones[4 * i + k] = 255; p.weights[4 * i + k] = 0; }
                }
            }
            return p;
        }

        // ------------------------------------------------------------------------------------------ .rxmesh
        /// core/plan/RXMOD.md "Mesh" (as AliveBikes.WriteMesh writes it): the rig's nodes (rest world matrices, row-major, column vectors),
        /// the materials, the surfaces (rigid: in the space of their node; skinned: in the model's space, the rig's rest).
        internal static byte[] WriteMesh(GRig rig, List<Part> parts, List<string> materials, UntamedGearResult res)
        {
            UxBin.Require(rig.nodes.Count <= 255, "too many rig nodes for a skin");
            var ms = new MemoryStream(); var w = new BinaryWriter(ms, Encoding.UTF8);
            void Str(string s) { var b = Encoding.UTF8.GetBytes(s ?? ""); w.Write((ushort)b.Length); w.Write(b); }
            w.Write(Encoding.ASCII.GetBytes("RXMS")); w.Write(1); w.Write(0);
            w.Write(rig.nodes.Count);
            foreach (var n in rig.nodes)
            {
                Str(n.name); w.Write(n.parent);
                for (int a = 0; a < 3; a++) { for (int b = 0; b < 3; b++) w.Write((float)n.world.r[3 * a + b]); w.Write((float)n.world.t[a]); }
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
            }
            w.Write(materials.Count); foreach (var m in materials) Str(m);
            w.Write(parts.Count);
            foreach (var p in parts)
            {
                int v = p.Verts; bool uv1 = p.uv1 != null;
                int mi = materials.IndexOf(p.material); UxBin.Require(mi >= 0, p.from + ": material " + p.material + " is not in the mesh's list");
                w.Write(mi); w.Write(p.node); w.Write((p.skinned ? 1 : 0) | (uv1 ? 2 : 0)); w.Write(v); w.Write(p.tris.Length);
                foreach (float x in p.pos) w.Write(x);
                foreach (float x in p.nrm) w.Write(x);
                for (int i = 0; i < v; i++) { w.Write(p.uv0[2 * i]); w.Write(1f - p.uv0[2 * i + 1]); }      // (the texture's origin at the bottom left)
                if (uv1) for (int i = 0; i < v; i++) { w.Write(p.uv1[2 * i]); w.Write(1f - p.uv1[2 * i + 1]); }
                if (p.skinned)
                {
                    for (int i = 0; i < v * 4; i++) w.Write(p.weights[i] > 0 ? p.bones[i] : (byte)255);
                    for (int i = 0; i < v * 4; i++) w.Write(p.weights[i] > 0 ? p.weights[i] : 0f);
                }
                foreach (int k in p.tris) w.Write(k);
                res.surfaces++; res.vertices += v; res.triangles += p.tris.Length / 3;
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
