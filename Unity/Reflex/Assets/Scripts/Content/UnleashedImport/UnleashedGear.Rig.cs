// MX vs ATV Unleashed rider gear, the model side (UnleashedGear.cs): Unleashed's rider (Data\Rider\Anim\mrider.dxg, read by UnDxg) split
// into its four gear surfaces, its 22 nodes merged into the Reflex-style rig the client's gear fit reads (Content/RxGearRig.cs), the name /
// number layout for Reflex's plate, and the .rxmesh writer. Unity-free.
//
// The source. mrider.dxg is the rider a player rides with: one LOD group (distance FLT_MAX), 22 nodes, 5 surfaces named by their base
// texture (acerbis_jersey_01: the suit, jersey and pants with the gloves and the neck's skin; alpinestars_boots_01; m2r_helmet_01;
// blackflys_goggles_02 with its strap; namedefault: the name / number decal on the back). Every vertex hangs on ONE node (the bone index,
// slot 4: a float, through the file's one palette, weight 1) and is stored in that node's space; every node's rest matrix is a pure
// translation (row vectors, world = local x parent world), so the rest pose is the stored position plus the node's world translation.
// Feet, Y up, +x the rider's right, +z forward (Reflex's frame); the rest pose is a T pose, the arms 12 degrees under the horizontal,
// the pelvis at the origin: the whole rig is lifted so the soles stand at y = 0 (the boots' lowest vertex: 3.237 ft), as Reflex's.
// (Data\Rider\Geom\{gear,helmet,boots,goggles,gloves}.dxg, more detailed, are the garage's display models: one node, centred and scaled
// to a box, the suit in a display pose: not used. Anim\airider.dxg is the AI riders' model on their own 128 x 128 textures: not used.)
//
// The rig. Unleashed's nodes are Reflex's joints under other names, fewer of them:
//   Pelvis                         -> MXRider_Root
//   LwrTorso                       -> MXRider_SpineB  (3.745 ft; Reflex's SpineB 3.652, SpineA 3.315: no SpineA here)
//   UprTorso                       -> MXRider_Chest   (4.009 ft; Reflex's 3.969)
//   ShoulderR / ShoulderL          -> MXRider_RCollar / LCollar (the collar bones' root is 4.962 ft high, 0.15 over the shoulder
//                                     joints; Reflex's collars sit level with its shoulder joints, so the rig node is put level with
//                                     the shoulder joint, 4.809 ft: RxGearRig lays the collar segment collar -> shoulder on Reflex's,
//                                     and from Unleashed's own root that turned the shoulder's top 17 degrees and pressed it 0.3 ft
//                                     down, 0.15 more than the chest beside it: a dent over each shoulder)
//   UprArmR / LwrArmR              -> MXRider_RArmA / RArmB
//   HandR + Dummy_hand_R           -> MXRider_RWrist
//   UprLegR / LwrLegR              -> MXRider_RLegA / RLegB
//   FootR + Dummy_foot_R           -> MXRider_RFoot  (Dummy_foot: the sole under the ankle; no toe node)
//   Head                           -> MXRider_Head   (the head's pivot at the neck's top, 5.183 ft; Reflex's 5.129)
//   (made)                         -> MXRider_Neck   (Unleashed has none; RxGearRig lays the neck bases of the two rigs on each other: placed
//                                     half way between the collar bones' root and the head's pivot, 5.073 ft; Reflex's 4.913)
//   (made)                         -> Helmet, Goggles (at the head's pivot, as Reflex's: the nodes the rigid head pieces are written on)
// (the left side the same). The Dummy nodes carry no vertex. Each rig node keeps the rest position of the node it is named after (but
// for the collars' height); its frame is the identity (Unleashed's own), but for the feet: RxGearRig turns a boot by the difference of the two rigs' foot frames, and
// Unleashed's are unturned, so the feet are written in Reflex's frame (MXRider_RFoot / LFoot rest: X along the foot pitched 13 degrees
// down, Y to -x, both sides alike): Unleashed's boots stand flat on their soles as Reflex's do, so the boot is not turned.
//
// The suit's gloves (the vertices on the hands) and the neck's skin (on the head) are not written: Reflex's gloves, neck and head stay, as
// with Alive's and Untamed's suits; a triangle with any such vertex goes with them (the sleeve ends at the wrist: 1.00 of the forearm).
//
// The weights. Unleashed hangs every vertex on one bone (weight 1): its rider bends little and its suit's bones meet in hard rings. On
// Reflex's rider, which crouches on the bike (knees, hips and elbows bent far, the back leaning forward), those rings opened into creases
// and steps. So a suit's and the boots' weights are smoothed across each joint (SmoothJoints): around the ring where the source's two
// bones meet (its middle, measured along the limb) the vertices within the joint's reach are blended between the two bones by a few
// rounds of averaging over the mesh's edges (welded at the texture seams), so the blend follows the source's own boundary, also where it
// runs across the limb at a slant (the hips, the shoulders). A vertex ends with at most two bones a joint (four in all), the weights
// summing to 1.
//
// The head box (mod.json "headBox": the client lays it on Reflex's Answer helmet, centre on centre, scaled by the heights). The helmet's
// bounds WITHOUT its chin strap: the strap is two loose strips of their own (10 and 8 vertices, joined to nothing) under the chin
// bar, one hanging 0.14 ft below it. (The visor, 44 vertices, is loose too: it stays.) Reflex's reference box leaves its strap out too; with it, Unleashed's box was 14 % too tall, so the helmet came
// out 11 % small and sat high, the chin bar at the mouth and the jaw showing under it.
//
// The name / number. Unleashed draws the rider's name over his number on a decal of its own (the namedefault surface: 27 vertices on
// UprTorso over the upper back, alpha blended) with the top half of a 64 x 128 name texture (NN01 .. NN80 for the pro riders, NameDefault
// filled at run time: the name across the top, the number under it, light with a dark edge). Reflex draws its plate (Rider_NamNum_Plate,
// the whole 0 .. 1 square: the name over the number) in the jersey program at the mesh's second UV set. So the decal is not written; the
// suit gets a second UV set that lays the plate where the decal lay: the decal's own mapping (x, y -> u, v; a plane fitted to its 27
// vertices, projected along z) with v over 0 .. 0.5 (the texture's top half) stretched to the plate's 0 .. 1. Vertices facing forward are
// moved far outside it (u + 8: the plate's clear border, clamped), so the plate is not projected through onto the chest.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Reflex.Port.Content.UnleashedImport
{
    public static partial class UnleashedGear
    {
        internal const string RiderModel = @"Data\Rider\Anim\mrider.dxg";
        /// Reflex's foot frame (MXRider_RFoot / LFoot in MXRider_Hierarchy's rest: X = (0, -0.224957, 0.974370), Y = (-1, 0, 0)): the pitch.
        internal const double ReflexFootPitchDeg = 13.0;
        /// How far forward-facing vertices are moved out of the plate (the file's header).
        const float PlateAway = 8f;

        internal sealed class RNode { public string name; public int parent; public double[] r = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }; public double[] t = new double[3]; }

        internal sealed class Part
        {
            public string material, from;              // the mesh's material name; where it came from (notes)
            public int node;                           // rig node (rigid: the node it hangs on; skinned: the root)
            public float[] pos, nrm, uv0, uv1; public int[] tris;
            public bool skinned; public byte[] bones; public float[] weights;   // 4 per vertex: rig node indices (255 none), weights summing to 1
            public int Verts => pos.Length / 3;
        }

        /// Unleashed's rider merged into the Reflex-style rig, with its four gear surfaces.
        internal sealed class RiderRig
        {
            public readonly List<RNode> nodes = new List<RNode>();
            public readonly List<string> report = new List<string>(), notes = new List<string>();
            public readonly Dictionary<string, Part> parts = new Dictionary<string, Part>(StringComparer.Ordinal);
            public float[] headBox;                    // Unleashed's helmet in the rig's rest space (min x y z, max x y z)
            public double lift;                        // what the rig is lifted by (feet)
            public double plateRms;                    // how well the plane fits the decal's mapping (texture units)
            public int Index(string n) { for (int i = 0; i < nodes.Count; i++) if (string.Equals(nodes[i].name, n, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
            public Part Part(string slot) => parts.TryGetValue(slot, out var p) ? p : throw new InvalidDataException("Unleashed's rider has no " + slot + " surface");
        }

        /// The rig (the file's header): the Reflex-style node, its parent and the Unleashed nodes merged into it (none: made here).
        static readonly (string to, string parent, string[] from)[] s_rig =
        {
            ("MXRider_Root", null, new[] { "Pelvis" }),
            ("MXRider_SpineB", "MXRider_Root", new[] { "LwrTorso" }),
            ("MXRider_Chest", "MXRider_SpineB", new[] { "UprTorso" }),
            ("MXRider_RCollar", "MXRider_Chest", new[] { "ShoulderR" }),
            ("MXRider_RArmA", "MXRider_RCollar", new[] { "UprArmR" }),
            ("MXRider_RArmB", "MXRider_RArmA", new[] { "LwrArmR" }),
            ("MXRider_RWrist", "MXRider_RArmB", new[] { "HandR", "Dummy_hand_R" }),
            ("MXRider_Neck", "MXRider_Chest", new string[0]),
            ("MXRider_Head", "MXRider_Neck", new[] { "Head" }),
            ("Helmet", "MXRider_Head", new string[0]),
            ("Goggles", "MXRider_Head", new string[0]),
            ("MXRider_LCollar", "MXRider_Chest", new[] { "ShoulderL" }),
            ("MXRider_LArmA", "MXRider_LCollar", new[] { "UprArmL" }),
            ("MXRider_LArmB", "MXRider_LArmA", new[] { "LwrArmL" }),
            ("MXRider_LWrist", "MXRider_LArmB", new[] { "HandL", "Dummy_hand_L" }),
            ("MXRider_RLegA", "MXRider_Root", new[] { "UprLegR" }),
            ("MXRider_RLegB", "MXRider_RLegA", new[] { "LwrLegR" }),
            ("MXRider_RFoot", "MXRider_RLegB", new[] { "FootR", "Dummy_foot_R" }),
            ("MXRider_LLegA", "MXRider_Root", new[] { "UprLegL" }),
            ("MXRider_LLegB", "MXRider_LLegA", new[] { "LwrLegL" }),
            ("MXRider_LFoot", "MXRider_LLegB", new[] { "FootL", "Dummy_foot_L" }),
        };
        /// The suit's vertices on these nodes are not written (the file's header: the gloves, the neck's skin).
        static readonly HashSet<string> s_notSuit = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Head", "HandR", "HandL", "Dummy_hand_R", "Dummy_hand_L" };

        /// Every node name a written gear mesh holds (the --check of tests/unleashed_gear).
        public static IEnumerable<string> RigNodeNames() => s_rig.Select(r => r.to);

        /// The material name a slot's surface is written with (the mesh's binding; mod.json's materials are keyed by it).
        internal static string MaterialName(string slot) => "Unleashed_" + SlotWord(slot);

        static double[] Mul4(double[] a, double[] b)
        {
            var o = new double[16];
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) { double s = 0; for (int k = 0; k < 4; k++) s += a[r * 4 + k] * b[k * 4 + c]; o[r * 4 + c] = s; }
            return o;
        }

        sealed class Src { public string texture; public double[] pos, nrm; public float[] uv; public int[] node, tris; public int Verts => node.Length; }

        /// One surface of the rider in the rest pose (the file's header): world positions and normals (row vectors through the vertex's
        /// node), its UVs, the Unleashed node of each vertex, the strip's triangles.
        static Src Surface(UnDxg m, UnDxgSurface s, double[][] world)
        {
            string tex = s.material < m.textures.Count ? m.textures[(int)s.material] : "?";
            if (!s.attrs.TryGetValue(0, out var ap) || !s.attrs.TryGetValue(1, out var an) || !s.attrs.TryGetValue(3, out var at) || !s.attrs.TryGetValue(4, out var ab))
                throw new InvalidDataException(RiderModel + ": surface " + tex + " lacks positions, normals, texture coordinates or bone indices");
            var pos = UnDxg.Decode(ap.Key, ap.Value, s.PosScale, out int pc);
            var nrm = UnDxg.Decode(an.Key, an.Value, 1.0, out int nc);
            var uv = UnDxg.Decode(at.Key, at.Value, s.UvScale, out int uc);
            var bone = UnDxg.Decode(ab.Key, ab.Value, 1.0, out int bc);
            int n = s.nverts;
            if (pc != 3 || nc != 3 || uc != 2 || bc != 1 || pos.Length != 3 * n || nrm.Length != 3 * n || uv.Length != 2 * n || bone.Length != n)
                throw new InvalidDataException(RiderModel + ": surface " + tex + " is not float positions, normals, UVs and one bone a vertex");
            byte[] palette = m.palettes != null && m.palettes.Count > 0 ? m.palettes[Math.Min(s.palette ?? 0, m.palettes.Count - 1)] : null;
            var o = new Src { texture = tex, pos = new double[3 * n], nrm = new double[3 * n], uv = new float[2 * n], node = new int[n], tris = UnDxg.StripTris(s.indices, n) };
            for (int i = 0; i < n; i++)
            {
                int slot = (int)bone[i];
                int node = palette != null ? (slot >= 0 && slot < palette.Length ? palette[slot] : -1) : slot;
                if (node < 0 || node >= world.Length || slot != bone[i]) throw new InvalidDataException(RiderModel + ": surface " + tex + ": vertex " + i + " names bone " + bone[i]);
                var W = world[node]; double x = pos[3 * i], y = pos[3 * i + 1], z = pos[3 * i + 2];
                o.pos[3 * i] = x * W[0] + y * W[4] + z * W[8] + W[12];
                o.pos[3 * i + 1] = x * W[1] + y * W[5] + z * W[9] + W[13];
                o.pos[3 * i + 2] = x * W[2] + y * W[6] + z * W[10] + W[14];
                double a = nrm[3 * i], b = nrm[3 * i + 1], c = nrm[3 * i + 2];
                double nx = a * W[0] + b * W[4] + c * W[8], ny = a * W[1] + b * W[5] + c * W[9], nz = a * W[2] + b * W[6] + c * W[10];
                double l = Math.Sqrt(nx * nx + ny * ny + nz * nz); if (l < 1e-9) { nx = 0; ny = 1; nz = 0; l = 1; }
                o.nrm[3 * i] = nx / l; o.nrm[3 * i + 1] = ny / l; o.nrm[3 * i + 2] = nz / l;
                o.uv[2 * i] = (float)uv[2 * i]; o.uv[2 * i + 1] = (float)uv[2 * i + 1];
                o.node[i] = node;
            }
            foreach (int k in o.tris) if (k < 0 || k >= n) throw new InvalidDataException(RiderModel + ": surface " + tex + ": a triangle names vertex " + k + " of " + n);
            return o;
        }

        /// Reads Unleashed's rider from common.pak and makes the rig and the four gear surfaces (the file's header).
        internal static RiderRig LoadRider(UnPak pak)
        {
            var m = UnDxg.Parse(pak.Read(RiderModel));
            if (m.groups.Count == 0) throw new InvalidDataException(RiderModel + ": no geometry");
            int count = m.nodes.Count;
            var world = new double[count][];
            for (int i = 0; i < count; i++)
            {
                var L = m.nodes[i].matrix.Select(x => (double)x).ToArray();
                int p = m.nodes[i].parent;
                if (p >= i) throw new InvalidDataException(RiderModel + ": node " + m.nodes[i].name + " comes before its parent");
                world[i] = p < 0 ? L : Mul4(L, world[p]);
            }
            int Src(string n) { for (int i = 0; i < count; i++) if (string.Equals(m.nodes[i].name, n, StringComparison.OrdinalIgnoreCase)) return i; return -1; }

            // the surfaces by their base texture
            var src = new Dictionary<string, Src>(StringComparer.Ordinal);
            foreach (var s in m.groups[0].surfaces)
            {
                var x = Surface(m, s, world); string t = x.texture.ToLowerInvariant();
                string slot = t.Contains("_jersey_") ? "jersey" : t.Contains("_boots_") ? "boots" : t.Contains("_helmet_") ? "helmet" : t.Contains("_goggles_") ? "goggles" : t.StartsWith("namedefault", StringComparison.Ordinal) ? "plate" : null;
                if (slot == null) throw new InvalidDataException(RiderModel + ": a surface of texture " + x.texture + " is no gear this converter knows");
                if (src.ContainsKey(slot)) throw new InvalidDataException(RiderModel + ": two " + slot + " surfaces");
                src[slot] = x;
            }
            foreach (string slot in new[] { "jersey", "boots", "helmet", "goggles", "plate" })
                if (!src.ContainsKey(slot)) throw new InvalidDataException(RiderModel + ": no " + slot + " surface");

            var rig = new RiderRig();
            double lo = double.MaxValue; var bp = src["boots"].pos; for (int i = 1; i < bp.Length; i += 3) lo = Math.Min(lo, bp[i]);
            rig.lift = -lo;

            // the rig nodes (the file's header)
            var into = new int[count]; for (int i = 0; i < count; i++) into[i] = -1;
            double[] At(string n) { int i = Src(n); if (i < 0) throw new InvalidDataException(RiderModel + ": no node " + n + " (not the rider this converter knows)"); return new[] { world[i][12], world[i][13] + rig.lift, world[i][14] }; }
            foreach (var (to, parent, from) in s_rig)
            {
                var node = new RNode { name = to, parent = parent == null ? -1 : rig.Index(parent) };
                if (parent != null && node.parent < 0) throw new InvalidOperationException("rig table: " + to + " before its parent");
                if (from.Length > 0) node.t = At(from[0]);
                else if (to == "MXRider_Neck") { var a = At("ShoulderR"); var b = At("ShoulderL"); var h = At("Head"); for (int k = 0; k < 3; k++) node.t[k] = ((a[k] + b[k]) * 0.5 + h[k]) * 0.5; }
                else node.t = At("Head");
                if (to.EndsWith("Collar", StringComparison.Ordinal)) node.t[1] = At(to == "MXRider_RCollar" ? "UprArmR" : "UprArmL")[1];   // (level with the shoulder joint: the file's header)
                if (to.EndsWith("Foot", StringComparison.Ordinal))
                {   // Reflex's foot frame (the file's header), columns = the node's X, Y, Z in the rig's space
                    double p = ReflexFootPitchDeg * Math.PI / 180, s = Math.Sin(p), c = Math.Cos(p);
                    node.r = new[] { 0, -1, 0, -s, 0, -c, c, 0, -s };
                }
                foreach (string f in from) into[Src(f)] = rig.nodes.Count;
                rig.nodes.Add(node);
                rig.report.Add(to.PadRight(18) + " " + (parent ?? "-").PadRight(16) + " <- " + (from.Length > 0 ? string.Join(" + ", from) : "(made)")
                    + string.Format(CultureInfo.InvariantCulture, "   ({0:0.000}, {1:0.000}, {2:0.000})", node.t[0], node.t[1], node.t[2])
                    + (to.EndsWith("Foot", StringComparison.Ordinal) ? "  (Reflex's foot frame)" : ""));
            }
            for (int i = 0; i < count; i++) if (into[i] < 0) throw new InvalidDataException(RiderModel + ": node " + m.nodes[i].name + " is not one this converter knows");

            // the name / number decal's mapping (the file's header): u, v = a x + b y + c, least squares over its vertices
            var plate = src["plate"];
            var fu = Plane(plate, 0, out double ru); var fv = Plane(plate, 1, out double rv);
            rig.plateRms = Math.Max(ru, rv);

            // the suit: its gloves and the neck's skin left out
            var suit = src["jersey"];
            var keep = new bool[suit.Verts]; int gloves = 0, skin = 0;
            for (int i = 0; i < suit.Verts; i++)
            {
                string n = m.nodes[suit.node[i]].name;
                keep[i] = !s_notSuit.Contains(n);
                if (!keep[i]) { if (n.StartsWith("Head", StringComparison.OrdinalIgnoreCase)) skin++; else gloves++; }
            }
            rig.parts["jersey"] = MakePart(suit, keep, rig, into, "jersey", true, -1, (x, y, z, nz) =>
            {
                float u = (float)(fu[0] * x + fu[1] * y + fu[2]), v = (float)((fv[0] * x + fv[1] * y + fv[2]) / 0.5);
                return nz > 0 ? (u + PlateAway, v) : (u, v);
            });
            rig.notes.Add("jersey: " + SmoothJoints(rig.parts["jersey"], rig));
            rig.notes.Add(string.Format(CultureInfo.InvariantCulture, "jersey: the suit of {0} ({1} vertices, {2} triangles): {3} glove and {4} neck skin vertices left out, {5} vertices and {6} triangles written; the plate at uv1 from the name decal (plane fit within {7:0.0000})",
                RiderModel, suit.Verts, suit.tris.Length / 3, gloves, skin, rig.parts["jersey"].Verts, rig.parts["jersey"].tris.Length / 3, rig.plateRms));
            rig.parts["boots"] = MakePart(src["boots"], null, rig, into, "boots", true, -1, null);
            rig.notes.Add("boots: " + SmoothJoints(rig.parts["boots"], rig));
            rig.parts["helmet"] = MakePart(src["helmet"], null, rig, into, "helmet", false, rig.Index("Helmet"), null);
            rig.parts["goggles"] = MakePart(src["goggles"], null, rig, into, "goggles", false, rig.Index("Goggles"), null);
            foreach (string slot in new[] { "boots", "helmet", "goggles" })
                rig.notes.Add(slot + ": " + src[slot].texture + "'s surface of " + RiderModel + ", " + rig.parts[slot].Verts + " vertices, " + rig.parts[slot].tris.Length / 3 + " triangles, "
                    + (rig.parts[slot].skinned ? "skinned" : "rigid on " + rig.nodes[rig.parts[slot].node].name));

            // the helmet's bounds (headBox), its chin strap left out (the file's header)
            var helmet = src["helmet"]; var hp = helmet.pos; double[] bl = { 1e9, 1e9, 1e9 }, bh = { -1e9, -1e9, -1e9 };
            var shell = Shell(helmet);
            for (int i = 0; i < helmet.Verts; i++)
                if (shell[i]) for (int k = 0; k < 3; k++) { double v = hp[3 * i + k] + (k == 1 ? rig.lift : 0); bl[k] = Math.Min(bl[k], v); bh[k] = Math.Max(bh[k], v); }
            rig.headBox = new[] { (float)bl[0], (float)bl[1], (float)bl[2], (float)bh[0], (float)bh[1], (float)bh[2] };
            rig.notes.Add(string.Format(CultureInfo.InvariantCulture, "helmet: head box ({0:0.000}, {1:0.000}, {2:0.000}) .. ({3:0.000}, {4:0.000}, {5:0.000}), {6} strap vertices left out of it",
                bl[0], bl[1], bl[2], bh[0], bh[1], bh[2], shell.Count(x => !x)));
            return rig;
        }

        /// The helmet's shell: its vertices but those of small loose pieces (the chin strap's strips, joined to nothing: fewer than a
        /// twentieth of the vertices; the visor, also loose, has more), the vertices welded by position, joined by the triangles.
        static bool[] Shell(Src h)
        {
            int n = h.Verts; var up = new int[n];
            for (int i = 0; i < n; i++) up[i] = i;
            int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
            void Join(int a, int b) { a = Root(a); b = Root(b); if (a != b) up[a] = b; }
            var at = new Dictionary<(long, long, long), int>();
            for (int i = 0; i < n; i++)
            {
                var key = ((long)Math.Round(h.pos[3 * i] * 1e4), (long)Math.Round(h.pos[3 * i + 1] * 1e4), (long)Math.Round(h.pos[3 * i + 2] * 1e4));
                if (at.TryGetValue(key, out int j)) Join(i, j); else at[key] = i;
            }
            for (int t = 0; t + 2 < h.tris.Length; t += 3) { Join(h.tris[t], h.tris[t + 1]); Join(h.tris[t], h.tris[t + 2]); }
            var size = new Dictionary<int, int>();
            for (int i = 0; i < n; i++) { int r = Root(i); size[r] = size.TryGetValue(r, out int c) ? c + 1 : 1; }
            var keep = new bool[n];
            for (int i = 0; i < n; i++) keep[i] = size[Root(i)] * 20 >= n;
            return keep;
        }

        /// u (axis 0) or v (axis 1) of the decal as a x + b y + c (least squares; the decal faces -z); rms: the residual.
        static double[] Plane(Src d, int axis, out double rms)
        {
            double sxx = 0, sxy = 0, sx = 0, syy = 0, sy = 0, n = d.Verts, tx = 0, ty = 0, t1 = 0;
            for (int i = 0; i < d.Verts; i++)
            {
                double x = d.pos[3 * i], y = d.pos[3 * i + 1], t = d.uv[2 * i + axis];
                sxx += x * x; sxy += x * y; sx += x; syy += y * y; sy += y; tx += t * x; ty += t * y; t1 += t;
            }
            // [sxx sxy sx; sxy syy sy; sx sy n] (a b c) = (tx ty t1), by Cramer's rule
            double Det(double a, double b, double c, double d2, double e, double f, double g, double h, double k) => a * (e * k - f * h) - b * (d2 * k - f * g) + c * (d2 * h - e * g);
            double D = Det(sxx, sxy, sx, sxy, syy, sy, sx, sy, n);
            if (Math.Abs(D) < 1e-12) throw new InvalidDataException(RiderModel + ": the name decal is degenerate");
            var o = new[] { Det(tx, sxy, sx, ty, syy, sy, t1, sy, n) / D, Det(sxx, tx, sx, sxy, ty, sy, sx, t1, n) / D, Det(sxx, sxy, tx, sxy, syy, ty, sx, sy, t1) / D };
            double e2 = 0;
            for (int i = 0; i < d.Verts; i++) { double r = o[0] * d.pos[3 * i] + o[1] * d.pos[3 * i + 1] + o[2] - d.uv[2 * i + axis]; e2 += r * r; }
            rms = Math.Sqrt(e2 / Math.Max(1, d.Verts));
            return o;
        }

        /// A rider surface as a mesh part: the kept vertices (keep null: all) and the triangles whose three vertices are kept. Skinned: in the
        /// rig's rest space, each vertex on its node's rig node with weight 1; rigid: in the space of rig node `at`. plate: the second UV set
        /// of a vertex from its rest position (x, y, z) and its normal's z (before the lift: the decal's own space).
        static Part MakePart(Src s, bool[] keep, RiderRig rig, int[] into, string slot, bool skinned, int at, Func<double, double, double, double, (float, float)> plate)
        {
            var map = new int[s.Verts]; int n = 0;
            for (int i = 0; i < s.Verts; i++) map[i] = keep == null || keep[i] ? n++ : -1;
            var tris = new List<int>();
            for (int t = 0; t + 2 < s.tris.Length; t += 3)
                if (map[s.tris[t]] >= 0 && map[s.tris[t + 1]] >= 0 && map[s.tris[t + 2]] >= 0) { tris.Add(map[s.tris[t]]); tris.Add(map[s.tris[t + 1]]); tris.Add(map[s.tris[t + 2]]); }
            // (a vertex no kept triangle uses is still written: harmless, and the vertex order stays the source's)
            var p = new Part { material = MaterialName(slot), from = RiderModel + ":" + s.texture, node = skinned ? 0 : at, pos = new float[3 * n], nrm = new float[3 * n], uv0 = new float[2 * n], tris = tris.ToArray(), skinned = skinned };
            if (skinned) { p.bones = new byte[4 * n]; p.weights = new float[4 * n]; }
            if (plate != null) p.uv1 = new float[2 * n];
            var origin = skinned ? new double[3] : rig.nodes[at].t;
            for (int i = 0; i < s.Verts; i++)
            {
                int j = map[i]; if (j < 0) continue;
                double x = s.pos[3 * i], y = s.pos[3 * i + 1], z = s.pos[3 * i + 2];
                p.pos[3 * j] = (float)(x - origin[0]); p.pos[3 * j + 1] = (float)(y + rig.lift - origin[1]); p.pos[3 * j + 2] = (float)(z - origin[2]);
                for (int k = 0; k < 3; k++) p.nrm[3 * j + k] = (float)s.nrm[3 * i + k];
                p.uv0[2 * j] = s.uv[2 * i]; p.uv0[2 * j + 1] = s.uv[2 * i + 1];
                if (skinned)
                {
                    int node = into[s.node[i]]; if (node < 0 || node > 254) throw new InvalidDataException(RiderModel + ": a vertex on no rig node");
                    p.bones[4 * j] = (byte)node; p.weights[4 * j] = 1f;
                    for (int k = 1; k < 4; k++) { p.bones[4 * j + k] = 255; p.weights[4 * j + k] = 0f; }
                }
                if (plate != null) { var (u, v) = plate(x, y, z, s.nrm[3 * i + 2]); p.uv1[2 * j] = u; p.uv1[2 * j + 1] = v; }
            }
            foreach (float f in p.pos) if (float.IsNaN(f) || float.IsInfinity(f)) throw new InvalidDataException(p.from + ": a position is not a number");
            return p;
        }

        // ------------------------------------------------------------------------------------------ the weights
        /// The joints a suit or boots bend at (the file's header "The weights"): the parent and the child bone, the direction along the
        /// limb (from the child towards `along`; null: straight up, the spine), and how far either side of the bones' boundary the blend
        /// reaches (feet, along the limb).
        static readonly (string parent, string child, string along, double reach)[] s_joints =
        {
            ("MXRider_Root", "MXRider_SpineB", null, 0.12), ("MXRider_SpineB", "MXRider_Chest", null, 0.12),
            ("MXRider_Root", "MXRider_RLegA", "MXRider_RLegB", 0.25), ("MXRider_RLegA", "MXRider_RLegB", "MXRider_RFoot", 0.2), ("MXRider_RLegB", "MXRider_RFoot", "-MXRider_RLegB", 0.1),
            ("MXRider_Root", "MXRider_LLegA", "MXRider_LLegB", 0.25), ("MXRider_LLegA", "MXRider_LLegB", "MXRider_LFoot", 0.2), ("MXRider_LLegB", "MXRider_LFoot", "-MXRider_LLegB", 0.1),
            ("MXRider_Chest", "MXRider_RCollar", "MXRider_RArmA", 0.15), ("MXRider_RCollar", "MXRider_RArmA", "MXRider_RArmB", 0.2), ("MXRider_RArmA", "MXRider_RArmB", "MXRider_RWrist", 0.15),
            ("MXRider_Chest", "MXRider_LCollar", "MXRider_LArmA", 0.15), ("MXRider_LCollar", "MXRider_LArmA", "MXRider_LArmB", 0.2), ("MXRider_LArmA", "MXRider_LArmB", "MXRider_LWrist", 0.15),
        };
        /// How far from a joint's line a vertex may be to blend (feet), and the rounds of averaging.
        const double JointRadius = 0.6; const int SmoothRounds = 6;

        /// Smooths a skinned part's one-bone weights across its joints (the file's header "The weights"); returns a note.
        static string SmoothJoints(Part p, RiderRig rig)
        {
            int n = p.Verts, nn = rig.nodes.Count;
            // welded vertices (a texture seam splits one point into several vertices: they must move as one)
            var weld = new int[n]; var byPos = new Dictionary<(long, long, long), int>();
            for (int i = 0; i < n; i++)
            {
                var k = ((long)Math.Round(p.pos[3 * i] * 1e4), (long)Math.Round(p.pos[3 * i + 1] * 1e4), (long)Math.Round(p.pos[3 * i + 2] * 1e4));
                if (!byPos.TryGetValue(k, out int g)) byPos[k] = g = byPos.Count;
                weld[i] = g;
            }
            int groups = byPos.Count;
            var bone = new int[groups]; var at = new double[groups][];
            for (int i = 0; i < n; i++) { bone[weld[i]] = p.bones[4 * i]; at[weld[i]] = new double[] { p.pos[3 * i], p.pos[3 * i + 1], p.pos[3 * i + 2] }; }
            var nbr = new HashSet<int>[groups]; for (int g = 0; g < groups; g++) nbr[g] = new HashSet<int>();
            for (int t = 0; t + 2 < p.tris.Length; t += 3)
                for (int a = 0; a < 3; a++) { int u = weld[p.tris[t + a]], v = weld[p.tris[t + (a + 1) % 3]]; if (u != v) { nbr[u].Add(v); nbr[v].Add(u); } }
            // each group's joint: the nearest (in its reach) of the joints whose parent or child its bone is
            var joint = new int[groups]; for (int g = 0; g < groups; g++) joint[g] = -1;
            var best = new double[groups]; for (int g = 0; g < groups; g++) best[g] = double.MaxValue;
            int used = 0;
            for (int j = 0; j < s_joints.Length; j++)
            {
                var (pa, ch, along, reach) = s_joints[j];
                int pi = rig.Index(pa), ci = rig.Index(ch); if (pi < 0 || ci < 0) continue;
                double[] J = rig.nodes[ci].t, d;
                if (along == null) d = new double[] { 0, 1, 0 };
                else
                {
                    bool back = along[0] == '-'; var o = rig.nodes[rig.Index(back ? along.Substring(1) : along)].t;
                    d = back ? new[] { J[0] - o[0], J[1] - o[1], J[2] - o[2] } : new[] { o[0] - J[0], o[1] - J[1], o[2] - J[2] };
                }
                double l = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]); d[0] /= l; d[1] /= l; d[2] /= l;
                int side = ch.StartsWith("MXRider_R", StringComparison.Ordinal) ? 1 : ch.StartsWith("MXRider_L", StringComparison.Ordinal) ? -1 : 0;
                double T(int g, out double lat)
                {
                    double x = at[g][0] - J[0], y = at[g][1] - J[1], z = at[g][2] - J[2], t = x * d[0] + y * d[1] + z * d[2];
                    lat = Math.Sqrt(Math.Max(0, x * x + y * y + z * z - t * t)); return t;
                }
                bool Mine(int g) => (bone[g] == pi || bone[g] == ci) && (side == 0 || side * at[g][0] >= 0);
                // the boundary's middle along the limb: between the parent's farthest and the child's nearest vertex (near the line)
                double tp = double.MinValue, tc = double.MaxValue;
                for (int g = 0; g < groups; g++)
                {
                    if (!Mine(g)) continue;
                    double t = T(g, out double lat); if (lat > JointRadius || Math.Abs(t) > 0.6) continue;
                    if (bone[g] == pi) tp = Math.Max(tp, t); else tc = Math.Min(tc, t);
                }
                if (tp == double.MinValue || tc == double.MaxValue) continue;
                double mid = Math.Max(-0.3, Math.Min(0.3, (tp + tc) * 0.5));
                used++;
                for (int g = 0; g < groups; g++)
                {
                    if (!Mine(g)) continue;
                    double t = T(g, out double lat), f = Math.Abs(t - mid) / reach;
                    if (lat > JointRadius || f >= 1 || f >= best[g]) continue;
                    best[g] = f; joint[g] = j;
                }
            }
            // rounds of averaging over the edges, a group in a joint's reach between that joint's two bones only (the others hold theirs)
            var w = new double[groups][]; for (int g = 0; g < groups; g++) { w[g] = new double[nn]; w[g][bone[g]] = 1; }
            for (int round = 0; round < SmoothRounds; round++)
            {
                var next = new double[groups][];
                for (int g = 0; g < groups; g++)
                {
                    next[g] = w[g];
                    if (joint[g] < 0 || nbr[g].Count == 0) continue;
                    int pi = rig.Index(s_joints[joint[g]].parent), ci = rig.Index(s_joints[joint[g]].child);
                    double a = w[g][pi], b = w[g][ci];
                    foreach (int o in nbr[g]) { double s = w[o][pi] + w[o][ci]; if (s <= 0) { if (bone[o] == pi) a += 1; else if (bone[o] == ci) b += 1; continue; } a += w[o][pi] / s; b += w[o][ci] / s; }
                    var x = new double[nn]; double sum = a + b;
                    x[pi] = a / sum; x[ci] = b / sum;
                    next[g] = x;
                }
                w = next;
            }
            int blended = 0;
            for (int i = 0; i < n; i++)
            {
                var x = w[weld[i]];
                var top = Enumerable.Range(0, nn).Where(k => x[k] > 1e-3).OrderByDescending(k => x[k]).Take(4).ToArray();
                double s = top.Sum(k => x[k]);
                for (int k = 0; k < 4; k++) { p.bones[4 * i + k] = k < top.Length ? (byte)top[k] : (byte)255; p.weights[4 * i + k] = k < top.Length ? (float)(x[top[k]] / s) : 0f; }
                // (the weights rounded to floats: the last takes the rest, so they sum to 1)
                if (top.Length > 1) { float r = 1f; for (int k = 1; k < top.Length; k++) r -= p.weights[4 * i + k]; p.weights[4 * i] = r; }
                if (top.Length > 1) blended++;
            }
            return string.Format(CultureInfo.InvariantCulture, "weights smoothed across {0} joints: {1} of {2} vertices on two bones", used, blended, n);
        }

        // ------------------------------------------------------------------------------------------ .rxmesh
        /// core/plan/RXMOD.md "Mesh" (as UntamedGear.WriteMesh writes it): the rig's nodes (rest world matrices, row-major, column vectors),
        /// the materials, the surfaces (rigid: in the space of their node; skinned: in the rig's rest space). The texture's origin is moved
        /// to the bottom left (v -> 1 - v), both UV sets.
        internal static byte[] WriteMesh(RiderRig rig, List<Part> parts, List<string> materials, UnleashedGearResult res)
        {
            if (rig.nodes.Count > 255) throw new InvalidDataException("too many rig nodes for a skin");
            var ms = new MemoryStream(); var w = new BinaryWriter(ms, Encoding.UTF8);
            void Str(string s) { var b = Encoding.UTF8.GetBytes(s ?? ""); w.Write((ushort)b.Length); w.Write(b); }
            w.Write(Encoding.ASCII.GetBytes("RXMS")); w.Write(1); w.Write(0);
            w.Write(rig.nodes.Count);
            foreach (var n in rig.nodes)
            {
                Str(n.name); w.Write(n.parent);
                for (int a = 0; a < 3; a++) { for (int b = 0; b < 3; b++) w.Write((float)n.r[3 * a + b]); w.Write((float)n.t[a]); }
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
            }
            w.Write(materials.Count); foreach (var m in materials) Str(m);
            w.Write(parts.Count);
            foreach (var p in parts)
            {
                int v = p.Verts; bool uv1 = p.uv1 != null;
                int mi = materials.IndexOf(p.material); if (mi < 0) throw new InvalidOperationException(p.from + ": material " + p.material + " is not in the mesh's list");
                w.Write(mi); w.Write(p.node); w.Write((p.skinned ? 1 : 0) | (uv1 ? 2 : 0)); w.Write(v); w.Write(p.tris.Length);
                foreach (float x in p.pos) w.Write(x);
                foreach (float x in p.nrm) w.Write(x);
                for (int i = 0; i < v; i++) { w.Write(p.uv0[2 * i]); w.Write(1f - p.uv0[2 * i + 1]); }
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
