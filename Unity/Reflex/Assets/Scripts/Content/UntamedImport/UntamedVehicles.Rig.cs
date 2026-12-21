// MX vs ATV Untamed machines, the model side (core/plan/UNTAMED_VEHICLES.md "The rig"): Untamed's big-endian v4 model (nodes + bindings),
// the chassis' node tree classified into the rig the mesh describes (frame, wheels, hubs, a solid axle, aimed arms and shock halves),
// the rig's evaluation (used to bake the upright-wheel rest pose and by the test) and the .rxmesh writer. Unity-free.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UntamedVehicles
    {
        // ------------------------------------------------------------------------------------------ maths (double, column vectors)
        /// p' = r p + t (r: 3x3 row-major).
        internal sealed class Xf
        {
            public double[] r = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }; public double[] t = { 0, 0, 0 };
            public static Xf Identity => new Xf();
            public double[] Point(double[] p) => new[] { r[0] * p[0] + r[1] * p[1] + r[2] * p[2] + t[0], r[3] * p[0] + r[4] * p[1] + r[5] * p[2] + t[1], r[6] * p[0] + r[7] * p[1] + r[8] * p[2] + t[2] };
            public double[] Dir(double[] d) => new[] { r[0] * d[0] + r[1] * d[1] + r[2] * d[2], r[3] * d[0] + r[4] * d[1] + r[5] * d[2], r[6] * d[0] + r[7] * d[1] + r[8] * d[2] };
            /// a then-applied-after b: (a * b)(p) = a(b(p)).
            public static Xf Mul(Xf a, Xf b)
            {
                var o = new Xf();
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) o.r[3 * i + j] = a.r[3 * i] * b.r[j] + a.r[3 * i + 1] * b.r[3 + j] + a.r[3 * i + 2] * b.r[6 + j];
                o.t = a.Point(b.t);
                return o;
            }
            /// The linear part m applied about the point c.
            public static Xf About(double[] c, double[] m)
            {
                var o = new Xf { r = (double[])m.Clone() };
                var mc = o.Dir(c);
                o.t = new[] { c[0] - mc[0], c[1] - mc[1], c[2] - mc[2] };
                return o;
            }
            public static Xf Move(double[] from, double[] to) => new Xf { t = Sub(to, from) };
            /// The matrix normals are carried by (inverse transpose of r; the caller normalises).
            public double[] NormalMatrix()
            {
                double a = r[0], b = r[1], c = r[2], d = r[3], e = r[4], f = r[5], g = r[6], h = r[7], i = r[8];
                return new[] { e * i - f * h, f * g - d * i, d * h - e * g, c * h - b * i, a * i - c * g, b * g - a * h, b * f - c * e, c * d - a * f, a * e - b * d };
            }
        }
        internal static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        internal static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
        internal static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        internal static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        internal static double Len(double[] a) => Math.Sqrt(Dot(a, a));
        internal static double[] Unit(double[] a) { double l = Len(a); return l < 1e-12 ? new[] { 1.0, 0, 0 } : new[] { a[0] / l, a[1] / l, a[2] / l }; }
        /// The shortest rotation that carries the unit vector a onto the unit vector b (3x3 row-major).
        internal static double[] RotationBetween(double[] a, double[] b)
        {
            var v = Cross(a, b); double c = Dot(a, b);
            if (c < -0.999999)
            {   // opposite: half a turn about any axis square to a
                var ax = Unit(Cross(a, Math.Abs(a[0]) < 0.9 ? new[] { 1.0, 0, 0 } : new[] { 0.0, 1, 0 }));
                return new[] { 2 * ax[0] * ax[0] - 1, 2 * ax[0] * ax[1], 2 * ax[0] * ax[2], 2 * ax[1] * ax[0], 2 * ax[1] * ax[1] - 1, 2 * ax[1] * ax[2], 2 * ax[2] * ax[0], 2 * ax[2] * ax[1], 2 * ax[2] * ax[2] - 1 };
            }
            double k = 1 / (1 + c);
            return new[]
            {
                c + k * v[0] * v[0], k * v[0] * v[1] - v[2], k * v[0] * v[2] + v[1],
                k * v[1] * v[0] + v[2], c + k * v[1] * v[1], k * v[1] * v[2] - v[0],
                k * v[2] * v[0] - v[1], k * v[2] * v[1] + v[0], c + k * v[2] * v[2],
            };
        }
        static double[] Mul3(double[] a, double[] b)
        {
            var o = new double[9];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) o[3 * i + j] = a[3 * i] * b[j] + a[3 * i + 1] * b[3 + j] + a[3 * i + 2] * b[6 + j];
            return o;
        }
        /// I + (s - 1) u u^T: a scale by s along the unit vector u.
        static double[] ScaleAlong(double[] u, double s)
        {
            double k = s - 1;
            return new[] { 1 + k * u[0] * u[0], k * u[0] * u[1], k * u[0] * u[2], k * u[1] * u[0], 1 + k * u[1] * u[1], k * u[1] * u[2], k * u[2] * u[0], k * u[2] * u[1], 1 + k * u[2] * u[2] };
        }

        // ------------------------------------------------------------------------------------------ Untamed's model
        internal sealed class SrcNode { public string name; public int parent; public Xf world; }
        internal sealed class SrcBinding { public string material; public int surface, node; }
        internal sealed class SrcModel
        {
            public string name; public List<SrcNode> nodes = new List<SrcNode>(); public List<SrcBinding> bindings = new List<SrcBinding>();
            public int Node(string n) { for (int i = 0; i < nodes.Count; i++) if (string.Equals(nodes[i].name, n, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
        }

        static uint U32(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        static float F32(byte[] d, int o) => BitConverter.ToSingle(BitConverter.GetBytes(U32(d, o)), 0);
        static string CStr(byte[] d, int o, int end) { int e = o; while (e < end && d[e] != 0) e++; return Encoding.ASCII.GetString(d, o, e - o); }

        /// The big-endian v4 .model: a 172-byte header (10 u32, the name at 40), per node a row-vector local matrix (translation in row 3)
        /// then a 44-byte record (name offset, parent), the names, the LODs, the 20-byte bindings (material name offset, surface group,
        /// node), the material names, then the surface references.
        internal static SrcModel ReadModel(byte[] d, string what)
        {
            UxBin.Require(d.Length >= 172 && U32(d, 0) == 0x88aabb00 && U32(d, 4) == 4, what + ": not a version 4 model");
            int count = (int)U32(d, 12), namesSize = (int)U32(d, 16), lods = (int)U32(d, 20), matSize = (int)U32(d, 24), nbind = (int)U32(d, 28), nref = (int)U32(d, 32);
            long want = 172L + count * 108L + namesSize + lods * 12L + nbind * 20L + matSize + nref * 5L;
            UxBin.Require(want == d.Length, what + ": model size " + d.Length + ", its header says " + want);
            int recAt = 172 + count * 64, namesAt = recAt + count * 44, bindAt = namesAt + namesSize + lods * 12, matsAt = bindAt + nbind * 20;
            var m = new SrcModel { name = CStr(d, 40, 172) };
            for (int i = 0; i < count; i++)
            {
                int o = 172 + i * 64;
                var l = new Xf();   // row-vector matrix W: p' = p W3 + W[3] -> column form r = W3 transposed
                for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) l.r[3 * b + a] = F32(d, o + (a * 4 + b) * 4);
                for (int a = 0; a < 3; a++) l.t[a] = F32(d, o + (12 + a) * 4);
                uint par = U32(d, recAt + i * 44 + 4);
                int p = par == 0xffffffff ? -1 : (int)par;
                UxBin.Require(p < i, what + ": node " + i + " comes before its parent");
                m.nodes.Add(new SrcNode { name = CStr(d, namesAt + (int)U32(d, recAt + i * 44), namesAt + namesSize), parent = p, world = p < 0 ? l : Xf.Mul(m.nodes[p].world, l) });
            }
            for (int i = 0; i < nbind; i++)
            {
                int o = bindAt + i * 20;
                var b = new SrcBinding { material = CStr(d, matsAt + (int)U32(d, o), matsAt + matSize), surface = (int)U32(d, o + 4), node = (int)U32(d, o + 8) };
                UxBin.Require(b.node >= 0 && b.node < count, what + ": binding " + i + " names node " + b.node);
                m.bindings.Add(b);
            }
            return m;
        }

        // ------------------------------------------------------------------------------------------ the rig
        internal sealed class RigNode
        {
            public string name, kind;                    // kind: frame, wheel, hub, axle, aim, on
            public int wheel = -1, a = -1, b = -1;
            public string on, to; public bool stretch;
            public double[] origin = { 0, 0, 0 };        // mesh space, rest
            public double[] rot = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            public double[] tip;                         // aim: a mesh-space rest point carried by `to`
            public string source;                        // the Untamed node(s) it was made of (the report)
            public Xf delta = Xf.Identity;
            public int index;
        }
        internal sealed class Part
        {
            public string node, material, from;          // rig node; the resolved material's name; where it came from (notes)
            public float[] pos, nrm, uv0, uv1; public int[] tris;
            public bool skinned; public string[] bones; public byte[] boneIdx; public float[] boneWgt;   // bones: rig node names; boneIdx: 4 per vertex into bones (255 none)
            public int Verts => pos.Length / 3;
        }
        internal sealed class Rig
        {
            public readonly List<RigNode> nodes = new List<RigNode>();
            readonly Dictionary<string, RigNode> _by = new Dictionary<string, RigNode>(StringComparer.Ordinal);
            public RigNode this[string name] => _by.TryGetValue(name, out var n) ? n : null;
            public RigNode Add(RigNode n) { UxBin.Require(!_by.ContainsKey(n.name), "rig node twice: " + n.name); n.index = nodes.Count; nodes.Add(n); _by[n.name] = n; return n; }

            /// Every node's delta from the five bodies (core/plan/UNTAMED_VEHICLES.md "The rig"): body: the chassis (the frame node's rest
            /// matrix carried to the world), wheels[i]: wheel i's (rest: identity at its centre). hubOverride (the bake): a hub's delta.
            public void Evaluate(Xf body, Xf[] wheels, Func<RigNode, Xf> hubOverride = null)
            {
                RigNode frame = nodes[0];
                double[] WheelPos(int i) => wheels[i].t;
                foreach (var n in nodes)
                {
                    switch (n.kind)
                    {
                        case "frame": n.delta = Xf.Mul(body, new Xf { t = new[] { -n.origin[0], -n.origin[1], -n.origin[2] } }); break;
                        case "wheel": n.delta = Xf.Mul(wheels[n.wheel], new Xf { t = new[] { -n.origin[0], -n.origin[1], -n.origin[2] } }); break;
                        case "hub":
                        {
                            if (hubOverride != null) { n.delta = hubOverride(n); break; }
                            var w = wheels[n.wheel];
                            var fx = new[] { body.r[0], body.r[3], body.r[6] };            // the frame's X axis
                            var ax = Unit(new[] { w.r[0], w.r[3], w.r[6] });               // the wheel's axle
                            if (Dot(fx, ax) < 0) ax = new[] { -ax[0], -ax[1], -ax[2] };
                            var rot = Mul3(RotationBetween(Unit(fx), ax), body.r);
                            var d = new Xf { r = rot }; var c = d.Dir(n.origin);
                            d.t = Sub(w.t, c); n.delta = d; break;
                        }
                        case "axle":
                        {
                            if (hubOverride != null) { n.delta = hubOverride(n); break; }
                            var pa = WheelPos(n.a); var pb = WheelPos(n.b);
                            var x = Unit(Sub(pb, pa)); var fy = new[] { body.r[1], body.r[4], body.r[7] };
                            var z = Unit(Cross(x, fy)); var y = Cross(z, x);
                            var d = new Xf { r = new[] { x[0], y[0], z[0], x[1], y[1], z[1], x[2], y[2], z[2] } };   // (rest: identity at the midpoint)
                            var mid = new[] { (pa[0] + pb[0]) / 2, (pa[1] + pb[1]) / 2, (pa[2] + pb[2]) / 2 };
                            d.t = Sub(mid, d.Dir(n.origin)); n.delta = d; break;
                        }
                        case "aim":
                        {
                            var on = this[n.on].delta; var to = this[n.to].delta;
                            var o = on.Point(n.origin);
                            var a = Sub(on.Point(n.tip), o); var b = Sub(to.Point(n.tip), o);
                            double la = Len(a), lb = Len(b);
                            if (la < 1e-9 || lb < 1e-9) { n.delta = on; break; }
                            var ub = Unit(b);
                            var m = RotationBetween(Unit(a), ub);
                            if (n.stretch) m = Mul3(ScaleAlong(ub, lb / la), m);
                            n.delta = Xf.Mul(Xf.About(o, m), on); break;
                        }
                        default: n.delta = this[n.on ?? frame.name].delta; break;
                    }
                }
            }

            /// The rest pose: every delta the identity.
            public void Rest() { foreach (var n in nodes) n.delta = Xf.Identity; }

            /// Makes the evaluated pose the rest pose: geometry, origins and tips carried by their deltas.
            public void Bake(List<Part> parts)
            {
                foreach (var p in parts)
                {
                    int v = p.Verts;
                    if (!p.skinned)
                    {
                        var d = this[p.node].delta; var nm = d.NormalMatrix();
                        for (int i = 0; i < v; i++) Carry(p, i, d, nm, 1, i == 0);
                        continue;
                    }
                    var ds = new Xf[p.bones.Length]; var nms = new double[p.bones.Length][];
                    for (int k = 0; k < ds.Length; k++) { ds[k] = this[p.bones[k]].delta; nms[k] = ds[k].NormalMatrix(); }
                    for (int i = 0; i < v; i++)
                    {
                        double px = 0, py = 0, pz = 0, nx = 0, ny = 0, nz = 0, sum = 0;
                        var p0 = new double[] { p.pos[3 * i], p.pos[3 * i + 1], p.pos[3 * i + 2] }; var n0 = new double[] { p.nrm[3 * i], p.nrm[3 * i + 1], p.nrm[3 * i + 2] };
                        for (int k = 0; k < 4; k++)
                        {
                            int b = p.boneIdx[4 * i + k]; double w = p.boneWgt[4 * i + k];
                            if (b == 255 || w <= 0) continue;
                            var q = ds[b].Point(p0); var m = nms[b];
                            px += w * q[0]; py += w * q[1]; pz += w * q[2]; sum += w;
                            nx += w * (m[0] * n0[0] + m[1] * n0[1] + m[2] * n0[2]); ny += w * (m[3] * n0[0] + m[4] * n0[1] + m[5] * n0[2]); nz += w * (m[6] * n0[0] + m[7] * n0[1] + m[8] * n0[2]);
                        }
                        if (sum <= 0) continue;
                        p.pos[3 * i] = (float)(px / sum); p.pos[3 * i + 1] = (float)(py / sum); p.pos[3 * i + 2] = (float)(pz / sum);
                        var un = Unit(new[] { nx, ny, nz });
                        p.nrm[3 * i] = (float)un[0]; p.nrm[3 * i + 1] = (float)un[1]; p.nrm[3 * i + 2] = (float)un[2];
                    }
                }
                foreach (var n in nodes) if (n.tip != null) n.tip = this[n.to].delta.Point(n.tip);
                foreach (var n in nodes) n.origin = n.delta.Point(n.origin);
                Rest();
            }
            static void Carry(Part p, int i, Xf d, double[] nm, double w, bool first)
            {
                var q = d.Point(new double[] { p.pos[3 * i], p.pos[3 * i + 1], p.pos[3 * i + 2] });
                p.pos[3 * i] = (float)q[0]; p.pos[3 * i + 1] = (float)q[1]; p.pos[3 * i + 2] = (float)q[2];
                double x = p.nrm[3 * i], y = p.nrm[3 * i + 1], z = p.nrm[3 * i + 2];
                var un = Unit(new[] { nm[0] * x + nm[1] * y + nm[2] * z, nm[3] * x + nm[4] * y + nm[5] * z, nm[6] * x + nm[7] * y + nm[8] * z });
                p.nrm[3 * i] = (float)un[0]; p.nrm[3 * i + 1] = (float)un[1]; p.nrm[3 * i + 2] = (float)un[2];
            }
        }

        public static readonly string[] WheelNames = { "WHL_FL", "WHL_FR", "WHL_RL", "WHL_RR" };
        static readonly string[] HubNames = { "HUB_FL", "HUB_FR", "HUB_RL", "HUB_RR" };
        public const string FrameNode = "OBJ_Frame";

        /// The chassis' node tree read as a rig. Untamed poses a machine by look-at constraints its hierarchy implies (the hub hangs from the
        /// upper arm, shock halves from an arm and the body, NDE_ nodes mark what an arm or shaft looks at); the rig keeps the same joints but
        /// hangs them from the five simulated bodies.
        internal sealed class Chassis
        {
            public SrcModel model; public Rig rig = new Rig();
            public int[] tyre = { -1, -1, -1, -1 };           // the tyre node of each wheel
            public int[] hubRoot = { -1, -1, -1, -1 };        // the top node the wheel carries (two wheels sharing one: a solid axle)
            public double[][] centre = new double[4][];
            readonly string[] _rigOf;
            readonly string[] _lower;
            public readonly List<string> notes = new List<string>();

            public Chassis(SrcModel m)
            {
                model = m; _rigOf = new string[m.nodes.Count]; _lower = new string[m.nodes.Count];
                for (int i = 0; i < m.nodes.Count; i++) _lower[i] = m.nodes[i].name.ToLowerInvariant();
                for (int i = 0; i < m.nodes.Count; i++)
                {
                    string n = _lower[i];
                    if (!n.StartsWith("obj_", StringComparison.Ordinal) || !n.EndsWith("_tire", StringComparison.Ordinal) || n.Contains("spare")) continue;
                    int w = WheelOf(n);
                    if (w >= 0 && tyre[w] < 0) tyre[w] = i;
                }
                for (int w = 0; w < 4; w++)
                {
                    UxBin.Require(tyre[w] >= 0, m.name + ": no tyre node for wheel " + WheelNames[w]);
                    centre[w] = (double[])m.nodes[tyre[w]].world.t.Clone();
                    int h = m.nodes[tyre[w]].parent;
                    UxBin.Require(h >= 0 && !IsBody(h), m.name + ": the tyre node of " + WheelNames[w] + " hangs from the body");
                    while (m.nodes[h].parent >= 0 && !IsBody(m.nodes[h].parent) && !IsArm(m.nodes[h].parent)) h = m.nodes[h].parent;
                    hubRoot[w] = h;
                }
                rig.Add(new RigNode { name = FrameNode, kind = "frame", source = "the body" });
                for (int w = 0; w < 4; w++) rig.Add(new RigNode { name = WheelNames[w], kind = "wheel", wheel = w, origin = centre[w], source = m.nodes[tyre[w]].name });
                for (int w = 0; w < 4; w++)
                {
                    int other = w ^ 1;
                    if (hubRoot[other] == hubRoot[w])
                    {
                        if (w > other) continue;
                        string an = w < 2 ? "AXLE_F" : "AXLE_R";
                        rig.Add(new RigNode { name = an, kind = "axle", a = w, b = other, origin = new[] { (centre[w][0] + centre[other][0]) / 2, (centre[w][1] + centre[other][1]) / 2, (centre[w][2] + centre[other][2]) / 2 }, source = m.nodes[hubRoot[w]].name });
                    }
                    else rig.Add(new RigNode { name = HubNames[w], kind = "hub", wheel = w, origin = centre[w], source = m.nodes[hubRoot[w]].name });
                }
            }

            bool IsBody(int i) => model.nodes[i].parent < 0 || _lower[i] == "obj_trophytruckbody" || _lower[i] == "obj_frame";
            bool IsArm(int i) { string n = _lower[i]; return n.StartsWith("obj_", StringComparison.Ordinal) && ((n.Contains("aarm") && !n.Contains("mount")) || n.Contains("swingarm")); }
            static int SideOf(string n) => n.Contains("_lft") ? 0 : n.Contains("_rht") ? 1 : -1;
            /// front left, front right, rear left, rear right from a node's name, or -1.
            static int WheelOf(string n)
            {
                int s = SideOf(n); if (s < 0) return -1;
                bool front = n.Contains("_frt") || n.Contains("_fnt") || n.Contains("tierod"), rear = n.Contains("_bck") || n.Contains("swingarm") || n.Contains("driveshaft");
                return front == rear ? -1 : (front ? 0 : 2) + s;
            }
            bool Under(int i, int root) { for (; i >= 0; i = model.nodes[i].parent) if (i == root) return true; return false; }
            string CarrierOf(int w) => hubRoot[w] == hubRoot[w ^ 1] ? (w < 2 ? "AXLE_F" : "AXLE_R") : HubNames[w];
            int ArmWheel(int arm)
            {
                for (int w = 0; w < 4; w++) if (Under(hubRoot[w], arm)) return w;
                return WheelOf(_lower[arm]);
            }
            int ArmAbove(int i) { for (i = model.nodes[i].parent; i >= 0; i = model.nodes[i].parent) if (IsArm(i)) return i; return -1; }
            double[] Pos(int i) => (double[])model.nodes[i].world.t.Clone();
            int Find(Func<string, bool> ok) { for (int i = 0; i < _lower.Length; i++) if (ok(_lower[i])) return i; return -1; }

            RigNode Aim(int i, string on, string to, double[] tip, bool stretch)
                => rig.Add(new RigNode { name = model.nodes[i].name, kind = "aim", on = on, to = to, tip = tip, stretch = stretch, origin = Pos(i), source = model.nodes[i].name });

            /// The rig node an Untamed node's geometry (or a skin's bone) moves with; made on first use, after the nodes it hangs from.
            public string RigOf(int i)
            {
                if (_rigOf[i] != null) return _rigOf[i];
                string n = _lower[i]; var nodes = model.nodes; string r = null;
                for (int w = 0; w < 4 && r == null; w++) if (Under(i, tyre[w])) r = WheelNames[w];
                for (int w = 0; w < 4 && r == null; w++)
                {
                    if (!Under(i, hubRoot[w])) continue;
                    string carrier = CarrierOf(w);
                    if (n.StartsWith("obj_", StringComparison.Ordinal) && n.EndsWith("driveshaft", StringComparison.Ordinal))
                    {
                        if (rig[carrier].kind == "axle")
                        {   // a solid axle's prop shaft: from the differential to the gearbox end the body carries
                            int la = Find(x => x.Contains("driveshaftlookat"));
                            if (la >= 0) { r = Aim(i, carrier, FrameNode, Pos(la), true).name; break; }
                        }
                        else
                        {   // a half shaft's outer joint: on the hub, pointing at the inner joint on the body
                            int inner = Find(x => x.StartsWith("obj_", StringComparison.Ordinal) && x.Contains("upr_driveshaft") && SideOf(x) == SideOf(n));
                            if (inner >= 0) { r = Aim(i, carrier, FrameNode, Pos(inner), false).name; break; }
                        }
                    }
                    r = carrier;
                }
                if (r == null && IsArm(i))
                {
                    int w = ArmWheel(i);
                    if (w >= 0)
                    {
                        string carrier = CarrierOf(w); int root = hubRoot[w]; int side = w & 1;
                        string level = n.Contains("upr") ? "upr" : n.Contains("lwr") ? "lwr" : null;
                        int tip = -1;
                        for (int k = 0; k < nodes.Count && tip < 0; k++)
                        {
                            string x = _lower[k];
                            if (!x.StartsWith("nde_", StringComparison.Ordinal) || !Under(k, root) || SideOf(x) != side) continue;
                            if (n.Contains("swingarm") ? x.Contains("swingarm") : level != null && x.Contains(level) && (x.Contains("hub") || x.Contains("aarmmount") || x.Contains("spindle"))) tip = k;
                        }
                        if (tip < 0) for (int k = 0; k < nodes.Count && tip < 0; k++) if (nodes[k].parent == i && _lower[k].StartsWith("nde_", StringComparison.Ordinal) && _lower[k].Contains("arm")) tip = k;
                        if (tip < 0) notes.Add(nodes[i].name + ": no node marks where it meets the hub; it aims at the wheel centre");
                        r = Aim(i, FrameNode, carrier, tip >= 0 ? Pos(tip) : (double[])centre[w].Clone(), true).name;
                    }
                }
                if (r == null && n.StartsWith("obj_", StringComparison.Ordinal) && (n.Contains("strut") || n.Contains("shock")) && !n.Contains("spring") && !n.Contains("sping") && !n.Contains("shockarm"))
                {
                    bool lower = n.Contains("_lwr_"), upper = n.Contains("_upr_");
                    if (lower || upper)
                    {
                        string pn = lower ? n.Replace("_lwr_", "_upr_") : n.Replace("_upr_", "_lwr_");
                        int partner = Find(x => x == pn);
                        int low = lower ? i : partner, arm = low >= 0 ? ArmAbove(low) : -1;
                        if (partner >= 0 && arm >= 0)
                        {
                            string armNode = RigOf(arm);
                            r = lower ? Aim(i, armNode, FrameNode, Pos(partner), false).name : Aim(i, FrameNode, armNode, Pos(partner), false).name;
                        }
                        else notes.Add(nodes[i].name + ": no " + (partner < 0 ? "other half" : "arm under its lower half") + "; it stays on the body");
                    }
                }
                if (r == null && n.StartsWith("obj_", StringComparison.Ordinal) && n.Contains("tierodbushing"))
                {   // the rack end of a tie rod: on the body, pointing at the rod end the hub carries
                    int w = WheelOf(n), mount = Find(x => x.StartsWith("obj_", StringComparison.Ordinal) && x.Contains("tierodmount") && SideOf(x) == SideOf(n));
                    if (w >= 0 && mount >= 0) r = Aim(i, FrameNode, CarrierOf(w), Pos(mount), false).name;
                }
                if (r == null && n.StartsWith("obj_", StringComparison.Ordinal) && n.Contains("upr_driveshaft"))
                {   // a half shaft's inner joint
                    int w = WheelOf(n), outer = Find(x => x.StartsWith("obj_", StringComparison.Ordinal) && x.Contains("lwr_driveshaft") && SideOf(x) == SideOf(n));
                    if (w >= 0 && outer >= 0) r = Aim(i, FrameNode, CarrierOf(w), Pos(outer), false).name;
                }
                if (r == null && n == "obj_steeringwheel")
                {
                    var w = nodes[i].world; var rn = new RigNode { name = nodes[i].name, kind = "on", on = FrameNode, origin = Pos(i), source = nodes[i].name };
                    if (Orthonormal(w.r)) rn.rot = (double[])w.r.Clone();
                    r = rig.Add(rn).name;
                }
                if (r == null && n.StartsWith("obj_", StringComparison.Ordinal) && (n.Contains("spare") || n.Contains("bumper")))
                {
                    string name = n.Contains("spare") ? "PRT_Spare" : n.Contains("_bck") ? "PRT_Bumper_R" : "PRT_Bumper_F";
                    r = (rig[name] ?? rig.Add(new RigNode { name = name, kind = "on", on = FrameNode, origin = Pos(i), source = nodes[i].name })).name;
                }
                if (r == null)
                {   // anything else moves with what it hangs from (a boot on a shock, a look-at node on an arm), else with the body
                    int p = nodes[i].parent;
                    r = p < 0 || IsBody(p) ? FrameNode : RigOf(p);
                    if (rig[r].kind == "on") r = FrameNode;
                }
                return _rigOf[i] = r;
            }
            static bool Orthonormal(double[] r)
            {
                for (int a = 0; a < 3; a++) for (int b = a; b < 3; b++)
                {
                    double d = r[a] * r[b] + r[3 + a] * r[3 + b] + r[6 + a] * r[6 + b];
                    if (Math.Abs(d - (a == b ? 1 : 0)) > 1e-3) return false;
                }
                return true;
            }
        }

        // ------------------------------------------------------------------------------------------ .rxmesh
        /// core/plan/RXMOD.md "Mesh": the rig's nodes (rest world matrices, row-major, column vectors), the materials, the surfaces in mesh space.
        internal static byte[] WriteMesh(Rig rig, List<Part> parts, List<string> materials, UntamedVehicleResult res)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms, Encoding.UTF8);
            void Str(string s) { var b = Encoding.UTF8.GetBytes(s ?? ""); w.Write((ushort)b.Length); w.Write(b); }
            w.Write(Encoding.ASCII.GetBytes("RXMS")); w.Write(1); w.Write(0);
            w.Write(rig.nodes.Count);
            foreach (var n in rig.nodes)
            {
                Str(n.name);
                w.Write(n.kind == "frame" ? -1 : n.kind == "aim" || n.kind == "on" ? rig[n.on].index : 0);
                for (int a = 0; a < 3; a++) { for (int b = 0; b < 3; b++) w.Write((float)n.rot[3 * a + b]); w.Write((float)n.origin[a]); }
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
            }
            w.Write(materials.Count); foreach (var m in materials) Str(m);
            w.Write(parts.Count);
            foreach (var p in parts)
            {
                int v = p.Verts; bool uv1 = p.uv1 != null;
                w.Write(materials.IndexOf(p.material)); w.Write(rig[p.node].index); w.Write((p.skinned ? 1 : 0) | (uv1 ? 2 : 0)); w.Write(v); w.Write(p.tris.Length);
                foreach (float x in p.pos) w.Write(x);
                foreach (float x in p.nrm) w.Write(x);
                for (int i = 0; i < v; i++) { w.Write(p.uv0[2 * i]); w.Write(1f - p.uv0[2 * i + 1]); }      // (the texture's origin at the bottom left)
                if (uv1) for (int i = 0; i < v; i++) { w.Write(p.uv1[2 * i]); w.Write(1f - p.uv1[2 * i + 1]); }
                if (p.skinned)
                {
                    for (int i = 0; i < v * 4; i++) w.Write((byte)(p.boneIdx[i] == 255 || p.boneWgt[i] <= 0 ? 255 : rig[p.bones[p.boneIdx[i]]].index));
                    for (int i = 0; i < v * 4; i++) w.Write(p.boneIdx[i] == 255 ? 0f : p.boneWgt[i]);
                }
                foreach (int k in p.tris) w.Write(k);
                res.surfaces++; res.vertices += v; res.triangles += p.tris.Length / 3;
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
