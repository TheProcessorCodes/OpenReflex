// tests/untamed_vehicles: MX vs ATV Untamed's trophy trucks and buggies converted into .rxmod vehicle folders
// (Content/UntamedImport/UntamedVehicles*.cs, core/plan/UNTAMED_VEHICLES.md), from the player's disc and Reflex library. Each folder is
// read back with readers of its own (the mod.json as JSON, the .rxmesh by its layout) and checked:
//   the manifest    parses; "fit": "machine"; the frame, the four wheels and every rig node are nodes of the mesh; a node's "on" / "to"
//                   come before it in the mesh; the stand is four points; the seat is there
//   the mesh        counts above zero, no NaN, indices in range, skin weights summing to one on nodes of the mesh, triangles clockwise
//                   from outside (against the vertex normals), wheels round and centred on their nodes, left and right wheel centres
//                   mirrored, every aim node's tip a sensible distance from its origin
//   the materials   every material a surface names is in the manifest, with a template; every map is a PNG with power-of-two sides
//   determinism     converting again gives the same bytes
// and a table is printed. Run by run.sh; see there for the inputs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport.Tests
{
    static class Program
    {
        sealed class Node { public string name; public int parent; public float[] m; public float[] Origin => new[] { m[3], m[7], m[11] }; }
        sealed class Surf { public int material, node, flags, v, i; public float[] pos, nrm, uv0; public byte[] bones; public float[] weights; public int[] tris; }
        sealed class Mesh { public List<Node> nodes = new List<Node>(); public List<string> materials = new List<string>(); public List<Surf> surfaces = new List<Surf>(); }

        static Mesh ReadMesh(byte[] d)
        {
            var r = new BinaryReader(new MemoryStream(d), Encoding.UTF8);
            string Str() { int n = r.ReadUInt16(); return Encoding.UTF8.GetString(r.ReadBytes(n)); }
            float[] F(int n) { var o = new float[n]; for (int k = 0; k < n; k++) o[k] = r.ReadSingle(); return o; }
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RXMS" || r.ReadInt32() != 1) throw new InvalidDataException("not an RXMS 1 mesh");
            r.ReadInt32();
            var m = new Mesh();
            int nn = r.ReadInt32(); for (int k = 0; k < nn; k++) m.nodes.Add(new Node { name = Str(), parent = r.ReadInt32(), m = F(16) });
            int nm = r.ReadInt32(); for (int k = 0; k < nm; k++) m.materials.Add(Str());
            int ns = r.ReadInt32();
            for (int k = 0; k < ns; k++)
            {
                var s = new Surf { material = r.ReadInt32(), node = r.ReadInt32(), flags = r.ReadInt32(), v = r.ReadInt32(), i = r.ReadInt32() };
                s.pos = F(3 * s.v); s.nrm = F(3 * s.v); s.uv0 = F(2 * s.v);
                if ((s.flags & 2) != 0) F(2 * s.v);
                if ((s.flags & 4) != 0) F(4 * s.v);
                if ((s.flags & 1) != 0) { s.bones = r.ReadBytes(4 * s.v); s.weights = F(4 * s.v); }
                s.tris = new int[s.i]; for (int q = 0; q < s.i; q++) s.tris[q] = r.ReadInt32();
                m.surfaces.Add(s);
            }
            if (r.BaseStream.Position != d.Length) throw new InvalidDataException("bytes after the last surface");
            return m;
        }

        static bool Pow2(int x) => x > 0 && (x & (x - 1)) == 0;
        static double Num(object v) => UxJson.Num(v);
        static double[] Vec(object v) { var l = UxJson.Arr(v); return new[] { Num(l[0]), Num(l[1]), Num(l[2]) }; }
        static string Fx(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);

        /// Reads a converted folder back and checks it. Returns a short description for the table.
        static string Validate(string folder, UntamedVehicleResult res)
        {
            string id = Path.GetFileName(folder);
            void Ck(bool ok, string what) => UxTest.Check(ok, id + ": " + what);
            var mod = UxJson.Obj(UxJson.Parse(File.ReadAllText(Path.Combine(folder, "mod.json"))));
            Ck((mod.Get("format") as string) == "reflex-mod" && (mod.Get("type") as string) == "bikes" && UxJson.Int(mod.Get("version")) == 1, "the manifest's format, type and version");
            Ck((mod.Get("author") as string) == UntamedVehicles.Author, "the author");
            var bikes = UxJson.Arr(mod.Get("bikes")); Ck(bikes.Count == 1, "one bike entry");
            var bike = UxJson.Obj(bikes[0]);
            Ck((bike.Get("fit") as string) == "machine" && (bike.Get("mesh") as string) == "vehicle.rxmesh", "fit machine on vehicle.rxmesh");
            Ck(UxJson.Int(bike.Get("bike")) > 0 && !string.IsNullOrEmpty(bike.Get("original") as string), "the Reflex machine it rides as");
            string cls = bike.Get("class") as string; Ck(cls == "TROPHY TRUCK" || cls == "OFFROAD BUGGY", "class " + cls);
            if (bike.Has("physics"))
            {
                var ph = UxJson.Obj(bike.Get("physics")); string file = ph.Get("file") as string, pc = ph.Get("class") as string;
                Ck((pc == "ux_trophy") == (cls == "TROPHY TRUCK") && (pc == "ux_trophy" || pc == "ux_buggy"), "physics class " + pc);
                Ck(file == "physics/" + pc + ".bxml" && File.Exists(Path.Combine(folder, file)) && new FileInfo(Path.Combine(folder, file)).Length > 64, "the physics file " + file);
            }
            var mesh = ReadMesh(File.ReadAllBytes(Path.Combine(folder, "vehicle.rxmesh")));
            var at = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < mesh.nodes.Count; i++) { Ck(!at.ContainsKey(mesh.nodes[i].name), "node " + mesh.nodes[i].name + " once"); at[mesh.nodes[i].name] = i; }

            // ---- the rig
            var machine = UxJson.Obj(bike.Get("machine"));
            string frame = machine.Get("frame") as string; Ck(frame != null && at.ContainsKey(frame) && at[frame] == 0, "the frame node is the mesh's first");
            var wheels = UxJson.Arr(machine.Get("wheels")).Select(x => x as string).ToList();
            Ck(wheels.Count == 4 && wheels.All(w => w != null && at.ContainsKey(w)), "four wheel nodes of the mesh");
            var stand = UxJson.Arr(machine.Get("stand")); Ck(stand.Count == 4, "a stand of four points");
            var fo = mesh.nodes[0].Origin;
            var st = stand.Select(Vec).ToList();
            // standing: the wheels' fore-aft and sideways places are the mesh's, every tyre bottom on one plane is the builder's business
            for (int w = 0; w < 4 && wheels.Count == 4 && at.ContainsKey(wheels[w]); w++)
            {
                var c = mesh.nodes[at[wheels[w]]].Origin;
                Ck(Math.Abs(st[w][0] - (c[0] - fo[0])) < 0.6 && Math.Abs(st[w][2] - (c[2] - fo[2])) < 1.0 && Math.Abs(st[w][1] - (c[1] - fo[1])) < 2.5, "stand " + w + " is near the wheel's rest place");
            }
            Ck(machine.Has("seat") && Vec(machine.Get("seat")).All(x => !double.IsNaN(x) && Math.Abs(x) < 12), "the seat point");
            var nodes = UxJson.Obj(machine.Get("nodes"));
            var rigNames = new HashSet<string>(nodes.items.Select(kv => kv.Key), StringComparer.Ordinal);
            for (int i = 0; i < mesh.nodes.Count; i++)
            {
                var n = mesh.nodes[i];
                bool basic = n.name == frame || wheels.Contains(n.name);
                Ck(basic || rigNames.Contains(n.name), "mesh node " + n.name + " is described by the rig");
                for (int k = 0; k < 16; k++) Ck(!float.IsNaN(n.m[k]) && !float.IsInfinity(n.m[k]), "node " + n.name + " matrix");
                Ck(n.m[12] == 0 && n.m[13] == 0 && n.m[14] == 0 && n.m[15] == 1, "node " + n.name + " is affine");
            }
            int aims = 0, hubs = 0, axles = 0, others = 0; double worstTip = 0;
            double[] lo = { 1e9, 1e9, 1e9 }, hi = { -1e9, -1e9, -1e9 };
            foreach (var s in mesh.surfaces) for (int i = 0; i < s.v; i++) for (int a = 0; a < 3; a++) { lo[a] = Math.Min(lo[a], s.pos[3 * i + a]); hi[a] = Math.Max(hi[a], s.pos[3 * i + a]); }
            foreach (var kv in nodes.items)
            {
                var n = UxJson.Obj(kv.Value); string kind = n.Get("kind") as string;
                if (!at.TryGetValue(kv.Key, out int me)) { Ck(false, "rig node " + kv.Key + " is in the mesh"); continue; }
                void Before(string key)
                {
                    string other = n.Get(key) as string;
                    Ck(other != null && at.ContainsKey(other) && at[other] < me, "rig node " + kv.Key + ": \"" + key + "\" (" + other + ") is a mesh node before it");
                }
                switch (kind)
                {
                    case "hub": hubs++; { long w = UxJson.Int(n.Get("wheel")); Ck(w >= 0 && w < 4, kv.Key + ": wheel " + w); var o = mesh.nodes[me].Origin; var c = mesh.nodes[at[wheels[(int)w]]].Origin; Ck(Math.Abs(o[0] - c[0]) + Math.Abs(o[1] - c[1]) + Math.Abs(o[2] - c[2]) < 1e-4, kv.Key + ": rests at its wheel's centre"); } break;
                    case "axle": axles++; { long a = UxJson.Int(n.Get("a")), b = UxJson.Int(n.Get("b")); Ck(a >= 0 && a < 4 && b >= 0 && b < 4 && a != b, kv.Key + ": wheels " + a + " " + b); } break;
                    case "aim":
                    {
                        aims++; Before("on"); Before("to");
                        var tip = Vec(n.Get("tip")); var o = mesh.nodes[me].Origin;
                        double len = Math.Sqrt(Math.Pow(tip[0] - o[0], 2) + Math.Pow(tip[1] - o[1], 2) + Math.Pow(tip[2] - o[2], 2));
                        worstTip = Math.Max(worstTip, len);
                        Ck(len > 0.25 && len < 8, kv.Key + ": its tip is " + Fx(len) + " ft from its origin");
                        for (int a = 0; a < 3; a++) Ck(tip[a] > lo[a] - 1 && tip[a] < hi[a] + 1, kv.Key + ": its tip is inside the machine");
                        Ck(n.Get("stretch") is bool, kv.Key + ": stretch is a flag");
                        break;
                    }
                    case null: others++; Before("on"); break;
                    default: Ck(false, kv.Key + ": kind " + kind); break;
                }
            }
            Ck(hubs + 2 * axles == 4, "every wheel has a hub or an axle end (" + hubs + " hubs, " + axles + " axles)");
            Ck(aims >= 8, aims + " aim nodes (arms and shock halves)");

            // ---- the wheels: mirrored, round, centred
            if (wheels.All(at.ContainsKey))
            {
                var c = wheels.Select(w => mesh.nodes[at[w]].Origin).ToList();
                for (int ax = 0; ax < 2; ax++)
                {
                    var l = c[2 * ax]; var r = c[2 * ax + 1];
                    Ck(l[0] < 0 && r[0] > 0 && Math.Abs(l[0] + r[0]) < 0.15 && Math.Abs(l[1] - r[1]) < 0.1 && Math.Abs(l[2] - r[2]) < 0.1,
                        (ax == 0 ? "front" : "rear") + " wheel centres are mirrored (" + Fx(l[0]) + " " + Fx(l[1]) + " " + Fx(l[2]) + " / " + Fx(r[0]) + " " + Fx(r[1]) + " " + Fx(r[2]) + ")");
                }
                Ck(c[0][2] > c[2][2] + 6, "the front wheels are ahead of the rear ones");
                for (int w = 0; w < 4; w++)
                {
                    double[] wl = { 1e9, 1e9, 1e9 }, wh = { -1e9, -1e9, -1e9 }; int count = 0;
                    foreach (var s in mesh.surfaces.Where(s => s.node == at[wheels[w]] && (s.flags & 1) == 0))
                        for (int i = 0; i < s.v; i++, count++) for (int a = 0; a < 3; a++) { wl[a] = Math.Min(wl[a], s.pos[3 * i + a]); wh[a] = Math.Max(wh[a], s.pos[3 * i + a]); }
                    Ck(count > 100, wheels[w] + " has a tyre (" + count + " vertices)");
                    double ry = (wh[1] - wl[1]) / 2, rz = (wh[2] - wl[2]) / 2;
                    Ck(ry > 1.2 && ry < 2.4 && Math.Abs(ry - rz) < 0.06, wheels[w] + " is round (radius " + Fx(ry) + " / " + Fx(rz) + ")");
                    Ck(Math.Abs((wl[1] + wh[1]) / 2 - c[w][1]) < 0.06 && Math.Abs((wl[2] + wh[2]) / 2 - c[w][2]) < 0.06 && Math.Abs((wl[0] + wh[0]) / 2 - c[w][0]) < 0.5, wheels[w] + " is centred on its node");
                }
            }

            // ---- the surfaces
            var materials = UxJson.Obj(bike.Get("materials"));
            Ck(mesh.surfaces.Count > 0 && mesh.materials.Count > 0, "surfaces and materials");
            long tris = 0, verts = 0, front = 0, counted = 0;
            foreach (var s in mesh.surfaces)
            {
                Ck(s.v > 0 && s.i > 0 && s.i % 3 == 0, "a surface of " + s.v + " vertices, " + s.i + " indices");
                Ck(s.material >= 0 && s.material < mesh.materials.Count && s.node >= 0 && s.node < mesh.nodes.Count, "a surface's material and node");
                bool bad = false; foreach (float f in s.pos) bad |= float.IsNaN(f) || float.IsInfinity(f) || Math.Abs(f) > 40;
                foreach (float f in s.nrm) bad |= float.IsNaN(f) || Math.Abs(f) > 1.01f;
                foreach (float f in s.uv0) bad |= float.IsNaN(f) || float.IsInfinity(f);
                Ck(!bad, "a surface's numbers (" + mesh.materials[Math.Max(0, Math.Min(mesh.materials.Count - 1, s.material))] + ")");
                foreach (int k in s.tris) if (k < 0 || k >= s.v) { Ck(false, "a triangle index out of range"); break; }
                if (s.bones != null)
                    for (int i = 0; i < s.v; i++)
                    {
                        float sum = 0; bool ok = true;
                        for (int k = 0; k < 4; k++) { if (s.bones[4 * i + k] != 255) { ok &= s.bones[4 * i + k] < mesh.nodes.Count; sum += s.weights[4 * i + k]; } }
                        if (!ok || Math.Abs(sum - 1) > 0.02) { Ck(false, "a skinned vertex's bones (weights " + sum + ")"); break; }
                    }
                verts += s.v; tris += s.i / 3;
                bool twoSided = materials.Has(mesh.materials[s.material]) && UxJson.Obj(materials.Get(mesh.materials[s.material])).Get("twoSided") is bool b2 && b2;
                if (twoSided) continue;
                for (int t = 0; t + 2 < s.i; t += 3)
                {   // clockwise from outside (left-handed axes): (b - a) x (c - a) points out
                    int a = s.tris[t], b = s.tris[t + 1], c = s.tris[t + 2];
                    double ux = s.pos[3 * b] - s.pos[3 * a], uy = s.pos[3 * b + 1] - s.pos[3 * a + 1], uz = s.pos[3 * b + 2] - s.pos[3 * a + 2];
                    double vx = s.pos[3 * c] - s.pos[3 * a], vy = s.pos[3 * c + 1] - s.pos[3 * a + 1], vz = s.pos[3 * c + 2] - s.pos[3 * a + 2];
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    double ax = s.nrm[3 * a] + s.nrm[3 * b] + s.nrm[3 * c], ay = s.nrm[3 * a + 1] + s.nrm[3 * b + 1] + s.nrm[3 * c + 1], az = s.nrm[3 * a + 2] + s.nrm[3 * b + 2] + s.nrm[3 * c + 2];
                    double dot = nx * ax + ny * ay + nz * az;
                    if (Math.Abs(dot) < 1e-12) continue;
                    counted++; if (dot > 0) front++;
                }
            }
            double facing = counted == 0 ? 0 : (double)front / counted;
            Ck(facing > 0.93, "triangles are clockwise from outside (" + (facing * 100).ToString("0.0", CultureInfo.InvariantCulture) + " % agree with the vertex normals)");
            Ck(hi[0] - lo[0] > 6 && hi[0] - lo[0] < 11 && hi[2] - lo[2] > 12 && hi[2] - lo[2] < 22 && hi[1] - lo[1] > 4 && hi[1] - lo[1] < 10,
                "the machine's size (" + Fx(hi[0] - lo[0]) + " x " + Fx(hi[1] - lo[1]) + " x " + Fx(hi[2] - lo[2]) + " ft)");

            // ---- materials and maps
            int maps = 0;
            foreach (string name in mesh.materials)
            {
                if (!materials.Has(name)) { Ck(false, "material " + name + " is in the manifest"); continue; }
                var e = UxJson.Obj(materials.Get(name)); string t = e.Get("template") as string;
                Ck(t == "plastic" || t == "frame" || t == "tire" || t == "wheel" || t == "chain", "material " + name + ": template " + t);
                Ck(e.Has("diffuse"), "material " + name + " has a diffuse map");
                foreach (string k in new[] { "diffuse", "sfx", "normal" })
                {
                    if (!e.Has(k)) continue;
                    string p = Path.Combine(folder, (e.Get(k) as string ?? "?").Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(p)) { Ck(false, "material " + name + ": " + k + " map " + e.Get(k)); continue; }
                    var h = new byte[24]; using (var f = File.OpenRead(p)) f.Read(h, 0, 24);
                    int w = h[16] << 24 | h[17] << 16 | h[18] << 8 | h[19], hh = h[20] << 24 | h[21] << 16 | h[22] << 8 | h[23];
                    Ck(h[0] == 0x89 && h[1] == 'P' && h[2] == 'N' && h[3] == 'G' && Pow2(w) && Pow2(hh) && w <= 4096 && hh <= 4096, "material " + name + ": " + k + " map is a " + w + " x " + hh + " PNG");
                    maps++;
                }
            }
            foreach (var kv in materials.items) Ck(mesh.materials.Contains(kv.Key), "manifest material " + kv.Key + " is used by the mesh");
            long bytes = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            return string.Format(CultureInfo.InvariantCulture, "{0,3} nodes ({1} aim) {2,3} surf {3,6} v {4,6} t {5,2} mat {6,2} maps {7,5:0.0} MB  wheelbase {8:0.00} track {9:0.00}/{10:0.00}  facing {11:0.0} %",
                mesh.nodes.Count, aims, mesh.surfaces.Count, verts, tris, mesh.materials.Count, Directory.GetFiles(Path.Combine(folder, "maps")).Length, bytes / 1048576.0,
                mesh.nodes[at[wheels[0]]].Origin[2] - mesh.nodes[at[wheels[2]]].Origin[2], mesh.nodes[at[wheels[1]]].Origin[0] - mesh.nodes[at[wheels[0]]].Origin[0],
                mesh.nodes[at[wheels[3]]].Origin[0] - mesh.nodes[at[wheels[2]]].Origin[0], facing * 100);
        }

        static bool SameFolders(string a, string b, out string why)
        {
            var fa = Directory.GetFiles(a, "*", SearchOption.AllDirectories).Select(f => f.Substring(a.Length + 1)).OrderBy(f => f, StringComparer.Ordinal).ToList();
            var fb = Directory.GetFiles(b, "*", SearchOption.AllDirectories).Select(f => f.Substring(b.Length + 1)).OrderBy(f => f, StringComparer.Ordinal).ToList();
            if (!fa.SequenceEqual(fb)) { why = "the file lists differ"; return false; }
            foreach (string f in fa)
                if (UxBin.Sha256File(Path.Combine(a, f)) != UxBin.Sha256File(Path.Combine(b, f))) { why = f + " differs"; return false; }
            why = fa.Count + " files"; return true;
        }

        static int Main(string[] args)
        {
            using (var env = UxTest.OpenEnv(args))
            {
                if (env.disc == null) { UxTest.Skip("no MX vs ATV Untamed disc (UX_DISC_FOLDER or UX_DISC_ISO)"); return UxTest.Result("untamed_vehicles"); }
                if (env.library == null) { UxTest.Skip("no Reflex library (UX_CLIENT_LIB or UX_REFLEX)"); return UxTest.Result("untamed_vehicles"); }
                string outDir = UxTest.Arg(args, "out", null, Path.Combine(env.scratch, "out"));
                string root = Path.Combine(outDir, UntamedVehicles.Folder);
                Directory.CreateDirectory(root);

                if (UxTest.Flag(args, "reflex-types"))
                {   // (a look at the library's tables: what RidesAs chooses from)
                    var t = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
                    foreach (string level in env.library.Levels().Where(l => l.StartsWith("MXTables_", StringComparison.Ordinal)))
                    { var set = env.library.OpenLevel(level); foreach (var a in set.assets) if (a.type == "tbldata") UntamedVehicles.ReadTables(set.ReadLogical(a), t); }
                    foreach (string tn in new[] { "VehicleType", "VehicleModel" })
                        foreach (var r in t[tn]) UxTest.Log(tn + ": " + string.Join(", ", r.Select(kv => kv.Key + "=" + kv.Value)));
                }
                UxTest.Section("the machines of the disc");
                var all = UntamedVehicles.List(env.disc);
                foreach (var v in all) UxTest.Log(string.Format(CultureInfo.InvariantCulture, "  {0,3} {1,-22} {2,-8} {3,-24} chassis {4,-6} kit {5,-18} tyres {6,-18} bumper {7}", v.modelId, v.slug, v.family, v.Label, v.chassis, v.kit, v.tires, v.bumper ?? "-"));
                UxTest.Report(all.Count == 16 && all.Count(v => v.family == "trophy") == 8 && all.Count(v => v.family == "buggy") == 8, all.Count + " machines: " + all.Count(v => v.family == "trophy") + " trophy trucks, " + all.Count(v => v.family == "buggy") + " buggies");
                UxTest.Check(all.Select(v => v.slug).Distinct().Count() == all.Count, "every slug once");
                foreach (string want in new[] { "tt-fierce", "tt-buzz-kill", "tt-red-white-bold", "tt-rs-sport", "tt-thresher", "tt-cyclone", "tt-torched", "tt-creeper",
                    "db-buggy-runnin", "db-desert-rat", "db-danger-danger", "db-dragon-king", "db-bird-o-prey", "db-manga-pop", "db-wildstyle", "db-vulture" })
                    UxTest.Check(all.Any(v => v.slug == want), "the disc has " + want);
                foreach (var v in all) UxTest.Check(v.cageColor != null && v.rimColor != null && v.skidColor != null && v.springColor != null, v.slug + " has its four part colours");

                string pick = UxTest.Arg(args, "vehicles", null, "all");
                var chosen = pick == "all" ? all : all.Where(v => pick.Split(',').Contains(v.slug)).ToList();
                UxTest.Check(chosen.Count > 0, "machines chosen by --vehicles " + pick);
                bool everyTwice = UxTest.Flag(args, "determinism");
                UntamedVehicles.SkipPhysics = UxTest.Flag(args, "no-physics");

                UxTest.Section("converting " + chosen.Count + " into " + root);
                var table = new List<string>(); bool first = true;
                foreach (var v in chosen)
                {
                    string folder = Path.Combine(root, v.slug);
                    var res = UntamedVehicles.Convert(v, env.disc, env.library, folder);
                    if (!UxTest.Check(res.ok, v.slug + " converts" + (res.ok ? "" : ": " + res.error))) { table.Add(v.slug.PadRight(20) + " FAILED " + res.error); continue; }
                    File.WriteAllLines(Path.Combine(env.scratch, v.slug + ".log.txt"), new[] { "## rig" }.Concat(res.rig).Concat(new[] { "## surfaces" }).Concat(res.parts).Concat(new[] { "## notes" }).Concat(res.notes).Concat(new[] { "## physics", res.physicsReport ?? "" }));
                    foreach (string n in res.notes.Where(n => n.Contains("not found") || n.Contains("left out") || n.Contains("stays on the body") || n.Contains("no node marks"))) UxTest.Log("  note " + v.slug + ": " + n);
                    string row;
                    try { row = Validate(folder, res); }
                    catch (Exception e) when (e is InvalidDataException || e is UxException || e is IOException || e is KeyNotFoundException || e is ArgumentException || e is NullReferenceException || e is InvalidCastException) { UxTest.Fail(v.slug + ": reading it back: " + e.Message); row = "unreadable"; }
                    if (first || everyTwice)
                    {
                        string again = UxTest.FreshFolder(env.scratch, "again");
                        var r2 = UntamedVehicles.Convert(v, env.disc, env.library, Path.Combine(again, v.slug));
                        string why = r2.error; bool same = r2.ok && SameFolders(folder, Path.Combine(again, v.slug), out why);
                        UxTest.Check(same,v.slug + ": a second conversion gives the same bytes (" + why + ")");
                        Directory.Delete(again, true);
                    }
                    first = false;
                    table.Add(string.Format(CultureInfo.InvariantCulture, "{0,-20} {1,-22} as {2,3} {3,-5} {4}  {5,4:0.0} s", v.slug, v.name, res.ridesAs, res.physics ? "phys" : "-", row, res.seconds));
                }

                if (UxTest.Flag(args, "install") && chosen.Count > 0)
                {
                    UxTest.Section("installing " + chosen[0].slug);
                    string content = UxTest.FreshFolder(env.scratch, "content"); var v = chosen[0];
                    UxTest.Check(UntamedVehicles.ImportState(content, v) == UntamedVehicleState.New, "not imported: NEW");
                    var r = UntamedVehicles.Import(new[] { v }, env.disc, env.library, content, null);
                    string dest = Path.Combine(content, UntamedVehicles.Folder, v.slug), manifest = dest + ".import.json";
                    UxTest.Check(r.Count == 1 && r[0].ok && File.Exists(Path.Combine(dest, "mod.json")) && File.Exists(manifest), "installed with its import.json" + (r.Count == 1 && !r[0].ok ? ": " + r[0].error : ""));
                    UxTest.Check(UntamedVehicles.ImportState(content, v) == UntamedVehicleState.UpToDate, "imported: UP TO DATE");
                    UxTest.Check(SameFolders(dest, Path.Combine(root, v.slug), out string why), "the installed folder is the converted one (" + why + ")");
                    if (File.Exists(manifest))
                    {
                        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"version\": " + UntamedVehicles.ImportVersion, "\"version\": 0"));
                        UxTest.Check(UntamedVehicles.ImportState(content, v) == UntamedVehicleState.Update, "an older import: UPDATE");
                        r = UntamedVehicles.Import(new[] { v }, env.disc, env.library, content, null);
                        UxTest.Check(r[0].ok && UntamedVehicles.ImportState(content, v) == UntamedVehicleState.UpToDate, "imported again over its own folder");
                        File.Delete(manifest);
                        r = UntamedVehicles.Import(new[] { v }, env.disc, env.library, content, null);
                        UxTest.Check(!r[0].ok && Directory.Exists(dest), "a folder without its import.json is left alone (" + r[0].error + ")");
                    }
                    UxTest.Check(!Directory.GetDirectories(Path.Combine(content, UntamedVehicles.Folder)).Any(d => Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal)), "no stage folder is left");
                }

                UxTest.Section("table");
                foreach (string row in table) UxTest.Log(row);
                return UxTest.Result("untamed_vehicles");
            }
        }
    }
}
