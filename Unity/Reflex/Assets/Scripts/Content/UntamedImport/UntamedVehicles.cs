// MX vs ATV Untamed's trophy trucks and offroad buggies as .rxmod vehicle folders (core/plan/UNTAMED_VEHICLES.md), made from the player's
// own Xbox 360 copy like the Alive bikes (AliveImport/AliveBikes.cs):
//   which          MX07Tables.bxml: VehicleModel (types TrophyTruck, Buggy) -> VehicleModelParts (the Default rows) -> VehiclePart
//                  (AssetName: a sub-package of the family's database) / VehiclePartColor; StoreProducts and Brand name it. A model
//                  without a graphic kit (the gold trophy models) is left out.
//   the model      the chassis package's model (TTs / DBs) + the tyre set's five models (TTTires / DBTires) + the bumper's
//                  (TTBumpers / DBBumpers), each bound on the chassis' node of its own node's name; materials from the model's graphic kit
//                  (TT_GraphicKits / DB_GraphicKits) by AliveBikes' key rule, else the model package's own
//   the rig        UntamedVehicles.Rig.cs: the mesh's nodes are the frame, four wheels, hubs / a solid axle, aimed arms, shock halves and
//                  shafts; the wheels and what they carry are stood upright (the rest pose has the suspension hanging: up to 7.6 degrees
//                  of camber on a buggy's rear), everything aimed at them re-aimed
//   the physics    UntamedVehiclePhysics.Build: the Reflex class file (truck2WD_vehicle / buggy_vehicle of the player's Reflex library)
//                  with the model's geometry and Untamed's TrophyTruckPhysics / BuggyPhysics; it also gives the frame origin and the stand
//   rides as       the lowest VehicleModelId of the Reflex VehicleType TrophyTruck (15, Pro 2) / Buggy (12, Super Buggy)
// A folder is the same bytes on every run. Unity-free (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// One Untamed machine the importer can make.
    public sealed class UntamedVehicleSource
    {
        public int modelId;
        public string family;                   // "trophy" or "buggy"
        public string prefix;                   // the family's database prefix: "TT" or "DB"
        public string name, brand, slug;
        public string chassis, hierarchy, kit, tires, bumper;      // sub-packages (bumper: null when the model has none)
        public float[] cageColor, rimColor, skidColor, springColor;
        public string Label => string.IsNullOrEmpty(brand) ? name : brand + " " + name;
        public string ClassName => family == "trophy" ? "TROPHY TRUCK" : "OFFROAD BUGGY";
        public string PhysicsClass => family == "trophy" ? "ux_trophy" : "ux_buggy";
        public string Id => "UntamedVehicles/" + slug;
    }

    public sealed class UntamedVehicleResult
    {
        public UntamedVehicleSource vehicle; public string folder, error; public bool ok;
        public int surfaces, vertices, triangles, maps, nodes; public long bytes; public double seconds;
        /// The physics file was made (false: UntamedVehiclePhysics.Build failed, physicsReport says why; the frame origin and the stand are the importer's own).
        public bool physics; public string physicsReport;
        public int ridesAs; public string ridesAsName;
        public readonly List<string> notes = new List<string>();
        /// The rig, one line per node (the import log, the test's table).
        public readonly List<string> rig = new List<string>();
        /// The surfaces, one line each: where it came from, its material and the rig node(s) it moves with (the import log).
        public readonly List<string> parts = new List<string>();
    }

    public enum UntamedVehicleState { New, Update, UpToDate }

    public static partial class UntamedVehicles
    {
        public const string Folder = "UntamedVehicles";
        public const string Author = "MX vs ATV Untamed";
        /// The version of what this importer makes (<slug>.import.json "version"): an older folder is offered again (UPDATE).
        public const int ImportVersion = 1;
        /// Tests: convert without the physics builder (its fallback: no physics file, the importer's own frame origin and stand).
        internal static bool SkipPhysics;

        // ------------------------------------------------------------------------------------------ tables
        /// The rows of a tables document (MX07Tables.bxml; Reflex's tbldata): table name -> rows (column -> value).
        internal static Dictionary<string, List<Dictionary<string, object>>> ReadTables(byte[] data, Dictionary<string, List<Dictionary<string, object>>> into = null)
        {
            var o = into ?? new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
            var b = new UxBxml(data);
            for (int i = 0; i < b.nodes.Count; i++)
            {
                if (b.Name(i) != "Table") continue;
                string name = null; int rows = -1;
                foreach (int c in b.Children(i)) { if (b.Name(c) == "Name") name = b.NodeValue(c) as string; else if (b.Name(c) == "Rows") rows = c; }
                if (name == null || rows < 0) continue;
                if (!o.TryGetValue(name, out var list)) o[name] = list = new List<Dictionary<string, object>>();
                foreach (int r in b.Children(rows))
                {
                    if (b.Name(r) != "Row") continue;
                    var d = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var kv in b.AttrItems(r)) d[kv.Value] = b.AttrValue(kv.Key);
                    list.Add(d);
                }
            }
            return o;
        }
        static long L(Dictionary<string, object> r, string k, long missing = -1)
        {
            if (r == null || !r.TryGetValue(k, out var v) || v == null) return missing;
            if (v is long l) return l;
            if (v is double d) return (long)d;
            if (v is string s) { if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long x)) return x; if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return 1; if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return 0; }
            return missing;
        }
        static double D(Dictionary<string, object> r, string k, double missing = 0)
        {
            if (r == null || !r.TryGetValue(k, out var v) || v == null) return missing;
            if (v is double d) return d;
            if (v is long l) return l;
            return v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : missing;
        }
        static string S(Dictionary<string, object> r, string k) => r != null && r.TryGetValue(k, out var v) ? v as string ?? (v == null ? null : System.Convert.ToString(v, CultureInfo.InvariantCulture)) : null;
        static IEnumerable<Dictionary<string, object>> Of(Dictionary<string, List<Dictionary<string, object>>> t, string table) => t.TryGetValue(table, out var l) ? l : Enumerable.Empty<Dictionary<string, object>>();

        /// A loose file of the disc's root (beside the Database folder).
        static byte[] ReadRootFile(UxDisc disc, string name, CancellationToken cancel)
        {
            string dir = disc.root ?? (disc.directory.LastIndexOf('/') < 0 ? "" : disc.directory.Substring(0, disc.directory.LastIndexOf('/')));
            string rel = dir.Length == 0 ? name : dir + "/" + name;
            var f = disc.volume.Find(rel);
            if (f != null) return disc.volume.Read(f, cancel);
            if (disc.volume is FolderVolume)
            {   // (a folder volume lists the package files only)
                string p = Path.Combine(disc.volume.origin, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(p)) return File.ReadAllBytes(p);
            }
            throw new UxException(disc.volume.displayName + ": no " + rel);
        }

        static string Slug(string prefix, string name)
        {
            var o = new StringBuilder(prefix.ToLowerInvariant()); bool dash = true; o.Append('-');
            foreach (char c in name.ToLowerInvariant())
            {
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') { o.Append(c); dash = false; }
                else if (c == '\'') continue;
                else if (!dash) { o.Append('-'); dash = true; }
            }
            return o.ToString().TrimEnd('-');
        }

        /// The trophy trucks and buggies of the disc (MX07Tables.bxml), by VehicleModelId.
        public static List<UntamedVehicleSource> List(UxDisc disc, CancellationToken cancel = default)
        {
            var t = ReadTables(ReadRootFile(disc, "MX07Tables.bxml", cancel));
            var typeOf = new Dictionary<long, string>();
            foreach (var r in Of(t, "VehicleType"))
            {
                string f = S(r, "FactoryName");
                if (f == "TrophyTruck") typeOf[L(r, "VehicleTypeId")] = "trophy"; else if (f == "Buggy") typeOf[L(r, "VehicleTypeId")] = "buggy";
            }
            var parts = Of(t, "VehiclePart").ToDictionary(r => L(r, "VehiclePartId"), r => r);
            var colours = Of(t, "VehiclePartColor").ToDictionary(r => L(r, "VehiclePartColorId"), r => r);
            var products = new Dictionary<long, Dictionary<string, object>>(); foreach (var r in Of(t, "StoreProducts")) products[L(r, "StoreProductId")] = r;
            var brands = new Dictionary<long, Dictionary<string, object>>(); foreach (var r in Of(t, "Brand")) brands[L(r, "BrandId")] = r;
            var hiers = new Dictionary<long, string>(); foreach (var r in Of(t, "VechicleHierarchies")) hiers[L(r, "VehicleHierarchyId")] = S(r, "AssetName");
            var o = new List<UntamedVehicleSource>();
            foreach (var m in Of(t, "VehicleModel").OrderBy(r => L(r, "VehicleModelId")))
            {
                if (!typeOf.TryGetValue(L(m, "VehicleTypeId"), out string family)) continue;
                long id = L(m, "VehicleModelId");
                var v = new UntamedVehicleSource { modelId = (int)id, family = family, prefix = family == "trophy" ? "TT" : "DB" };
                foreach (var mp in Of(t, "VehicleModelParts"))
                {
                    if (L(mp, "VehicleModelId") != id || L(mp, "Default", 0) == 0 || !parts.TryGetValue(L(mp, "VehiclePartId"), out var part)) continue;
                    string asset = S(part, "AssetName"); if (string.IsNullOrEmpty(asset)) asset = null;
                    float[] colour = null;
                    if (colours.TryGetValue(L(mp, "VehiclePartColorId"), out var c)) colour = new[] { (float)D(c, "RValue1", 1), (float)D(c, "GValue1", 1), (float)D(c, "BValue1", 1) };
                    switch (L(part, "VehiclePartTypeId"))
                    {
                        case 4: v.chassis = asset; break;
                        case 8: v.tires = asset; break;
                        case 9: v.bumper = asset; break;
                        case 11: v.kit = asset; break;
                    }
                    // the colour goes to the shader constant the part names (frame: usr_cage_color, tyres: usr_rim_color_control, skid
                    // plate: usr_skidplate_color, suspension colour: usr_coilover_spring_color)
                    if (colour == null) continue;
                    switch (S(part, "ColorConstantName1"))
                    {
                        case "usr_cage_color": v.cageColor = colour; break;
                        case "usr_rim_color_control": v.rimColor = colour; break;
                        case "usr_skidplate_color": v.skidColor = colour; break;
                        case "usr_coilover_spring_color": v.springColor = colour; break;
                    }
                }
                if (v.chassis == null || v.kit == null || v.tires == null) continue;   // (no graphic kit: a gold trophy model)
                products.TryGetValue(L(m, "StoreProductId"), out var product);
                v.name = S(product, "Title") ?? ("Model " + id);
                if (product != null && brands.TryGetValue(L(product, "BrandId"), out var brand)) v.brand = S(brand, "BrandName");
                hiers.TryGetValue(L(m, "VehicleHierarchyId"), out v.hierarchy);
                v.slug = Slug(v.prefix, v.name);
                o.Add(v);
            }
            return o;
        }

        /// The Reflex machine a family rides as: the lowest VehicleModelId of the family's VehicleType (factory TrophyTruck / Buggy) in the
        /// library's tables (MXTables_Default and the DLC tables).
        internal static (int id, string name) RidesAs(IUxLibrary library, string family)
        {
            var t = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
            foreach (string level in library.Levels())
            {
                if (!level.StartsWith("MXTables_", StringComparison.Ordinal) || level.StartsWith("MXTables_Schema", StringComparison.Ordinal) || level.StartsWith("MXTables_Leaderboards", StringComparison.Ordinal)) continue;
                var set = library.OpenLevel(level);
                foreach (var a in set.assets) if (a.type == "tbldata") ReadTables(set.ReadLogical(a), t);
            }
            // Reflex kept Untamed's type ids (6 TrophyTruck, 7 Buggy: no models) and added its own on the same factories: the Pro 2 truck
            // (15, STR_VEHICLE_PRO2TRUCK) and the Super Buggy (12, STR_VEHICLE_SUPERBUGGY)
            string factory = family == "trophy" ? "TrophyTruck" : "Buggy", typeName = family == "trophy" ? "STR_VEHICLE_PRO2TRUCK" : "STR_VEHICLE_SUPERBUGGY";
            var types = Of(t, "VehicleType").Where(r => S(r, "FactoryName") == factory).ToList();
            var pick = types.FirstOrDefault(r => S(r, "Name") == typeName) ?? types.FirstOrDefault(r => L(r, "VehicleTypeId") == (family == "trophy" ? 15 : 12));
            UxBin.Require(pick != null, library.Describe + ": no vehicle type " + typeName + " in the tables");
            long type = L(pick, "VehicleTypeId");
            var model = Of(t, "VehicleModel").Where(r => L(r, "VehicleTypeId") == type).OrderBy(r => L(r, "VehicleModelId")).FirstOrDefault();
            UxBin.Require(model != null, library.Describe + ": no vehicle of type " + type + " (" + typeName + ") in the tables");
            string kind = S(pick, "ShortName");
            return ((int)L(model, "VehicleModelId"), string.IsNullOrEmpty(kind) ? (family == "trophy" ? "Pro 2 Truck" : "Super Buggy") : kind);
        }

        // ------------------------------------------------------------------------------------------ converting
        static double R5(double x) => Math.Round(x, 5);
        static List<object> V3(double[] p) => new List<object> { R5(p[0]), R5(p[1]), R5(p[2]) };

        /// Converts one machine into `folder` (made, or emptied of what a run before left).
        public static UntamedVehicleResult Convert(UntamedVehicleSource v, UxDisc disc, IUxLibrary library, string folder, CancellationToken cancel = default)
        {
            var res = new UntamedVehicleResult { vehicle = v, folder = folder };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try { Build(v, disc, library, folder, res, cancel); res.ok = true; }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (!(e is OperationCanceledException))
            {   // (a machine that cannot be made is reported, never the end of the import: the others still go)
                res.error = e is UxException || e is AliveImportException || e is InvalidDataException || e is IOException ? e.Message : e.GetType().Name + ": " + e.Message;
            }
            res.seconds = clock.Elapsed.TotalSeconds;
            return res;
        }

        static void Build(UntamedVehicleSource v, UxDisc disc, IUxLibrary library, string folder, UntamedVehicleResult res, CancellationToken cancel)
        {
            UxBin.Require(library != null, "the Reflex game library is needed (the class file and the tables the machine rides on)");
            var px = new Packs(disc, cancel);
            string chassisDb = v.prefix + "s", kitDb = v.prefix + "_GraphicKits", tyreDb = v.prefix + "Tires", bumperDb = v.prefix + "Bumpers";
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);

            // ---- the chassis and its rig
            var models = px.Of(chassisDb, v.chassis, "model").Where(a => a.name.IndexOf("Hierarchy", StringComparison.OrdinalIgnoreCase) < 0).ToList();
            UxBin.Require(models.Count == 1, chassisDb + "/" + v.chassis + ": " + models.Count + " chassis models");
            string cname = models[0].name;
            var src = ReadModel(px.Read(chassisDb, v.chassis, cname, "model"), cname + ".model");
            var ch = new Chassis(src);
            var kit = ReadMaterials(px, kitDb, v.kit);
            UxBin.Require(kit.Count > 0, kitDb + "/" + v.kit + ": no materials");
            var pools = new Dictionary<string, List<Mat>>(StringComparer.Ordinal);
            List<Mat> Pool(string db, string pkg) { string id = db + "\n" + pkg; return pools.TryGetValue(id, out var l) ? l : pools[id] = ReadMaterials(px, db, pkg); }
            var used = new List<Mat>();
            Mat Resolve(string binding, string db, string pkg)
            {
                string key = MaterialKey(binding);
                Mat m = kit.FirstOrDefault(x => x.key == key) ?? kit.FirstOrDefault(x => x.key.Length > 0 && key.StartsWith(x.key, StringComparison.Ordinal) && key.Length > x.key.Length && key[x.key.Length] == '_')
                    ?? Pool(db, pkg).FirstOrDefault(x => x.name == binding) ?? Pool(chassisDb, v.chassis).FirstOrDefault(x => x.name == binding)
                    ?? Pool(db, pkg).FirstOrDefault(x => x.key == key);
                if (m == null) return null;
                var same = used.FirstOrDefault(x => x.name == m.name && x.db == m.db && x.pkg == m.pkg);
                if (same == null) { UxBin.Require(!used.Any(x => x.name == m.name), "two materials named " + m.name); used.Add(m); same = m; }
                return same;
            }

            var parts = new List<Part>();
            var srcBones = new List<string>();
            var wheelBox = new double[4][];     // per wheel: the tyre model's local bounds (min x y z, max x y z)
            void AddModel(SrcModel pm, List<UxGroup> groups, string db, string pkg, bool own)
            {
                foreach (var b in pm.bindings)
                {
                    cancel.ThrowIfCancellationRequested();
                    string nodeName = pm.nodes[b.node].name;
                    if (b.material == "Nameplate_Machine" || nodeName.StartsWith("NDE_BONE", StringComparison.OrdinalIgnoreCase)) continue;   // (the name plate; a 4-vertex marker)
                    UxBin.Require(b.surface >= 0 && b.surface < groups.Count, pm.name + ": binding names surface " + b.surface + " of " + groups.Count);
                    var g = groups[b.surface];
                    int ci = own ? b.node : src.Node(nodeName);
                    if (ci < 0) { res.notes.Add(pm.name + ": the chassis has no node " + nodeName + "; left out"); continue; }
                    var mat = Resolve(b.material, db, pkg);
                    if (mat == null) { res.notes.Add(pm.name + ": material " + b.material + " not found; its surface on " + nodeName + " is left out"); continue; }
                    int n = g.nverts;
                    var p = new Part { material = mat.name, from = pm.name + ":" + nodeName, pos = new float[3 * n], nrm = new float[3 * n], tris = (int[])g.tris.Clone() };
                    UxBin.Require(g.pos != null && g.uv0 != null && g.uv0.IsFloat, pm.name + ": a surface without positions or texture coordinates");
                    p.uv0 = (float[])g.uv0.Floats(2).Clone();
                    if (g.uv1 != null && g.uv1.IsFloat) { var u = g.uv1.Floats(2); if (u.Any(x => x != 0)) p.uv1 = (float[])u.Clone(); }
                    if (g.flags == 0 || g.bidx == null || g.bwgt == null || g.palette == null)
                    {
                        p.node = ch.RigOf(ci);
                        int wheel = Array.IndexOf(WheelNames, p.node);
                        bool tyreNode = wheel >= 0 && ci == ch.tyre[wheel];
                        var w = src.nodes[ci].world;
                        if (tyreNode && wheelBox[wheel] == null) wheelBox[wheel] = new[] { 1e9, 1e9, 1e9, -1e9, -1e9, -1e9 };
                        for (int i = 0; i < n; i++)
                        {
                            var l = new double[] { g.pos[3 * i], g.pos[3 * i + 1], g.pos[3 * i + 2] };
                            var nl = g.nrm != null ? new double[] { g.nrm[3 * i], g.nrm[3 * i + 1], g.nrm[3 * i + 2] } : new[] { 0.0, 1, 0 };
                            // a wheel is stood upright: its own axes on the mesh's, at the wheel centre (the rest pose leans it with the hanging suspension)
                            double[] q = tyreNode ? Add(l, ch.centre[wheel]) : w.Point(l), nq = tyreNode ? nl : Unit(w.Dir(nl));
                            if (tyreNode) for (int a = 0; a < 3; a++) { wheelBox[wheel][a] = Math.Min(wheelBox[wheel][a], l[a]); wheelBox[wheel][3 + a] = Math.Max(wheelBox[wheel][3 + a], l[a]); }
                            for (int a = 0; a < 3; a++) { p.pos[3 * i + a] = (float)q[a]; p.nrm[3 * i + a] = (float)nq[a]; }
                        }
                    }
                    else
                    {   // skinned: model space; the weights' bones through the group's palette (the UBYTE4 indices are stored reversed)
                        p.skinned = true; p.node = FrameNode;
                        var bones = new List<string>(); srcBones.Clear(); p.boneIdx = new byte[4 * n]; p.boneWgt = new float[4 * n];
                        var bi = g.bidx.u8; var bw = g.bwgt.Floats(4);
                        UxBin.Require(bi != null && bi.Length >= 4 * n, pm.name + ": blend indices are not bytes");
                        for (int i = 0; i < n; i++)
                        {
                            for (int a = 0; a < 3; a++) { p.pos[3 * i + a] = g.pos[3 * i + a]; p.nrm[3 * i + a] = g.nrm != null ? g.nrm[3 * i + a] : (a == 1 ? 1 : 0); }
                            for (int k = 0; k < 4; k++)
                            {
                                float wgt = bw[4 * i + k]; int pal = bi[4 * i + 3 - k];
                                p.boneIdx[4 * i + k] = 255;
                                if (!(wgt > 0)) continue;
                                UxBin.Require(pal < g.npal, pm.name + ": a vertex names bone " + pal + " of a " + g.npal + "-bone palette");
                                int sn = g.palette[pal];
                                int cn = own ? sn : src.Node(pm.nodes[sn].name);
                                if (!srcBones.Contains(pm.nodes[sn].name)) srcBones.Add(pm.nodes[sn].name);
                                string rn = cn < 0 ? FrameNode : ch.RigOf(cn);
                                int at = bones.IndexOf(rn); if (at < 0) { at = bones.Count; bones.Add(rn); }
                                p.boneIdx[4 * i + k] = (byte)at; p.boneWgt[4 * i + k] = wgt;
                            }
                        }
                        p.bones = bones.ToArray();
                    }
                    parts.Add(p);
                    res.parts.Add(p.from.PadRight(44) + " " + mat.name.PadRight(24) + " " + n.ToString(CultureInfo.InvariantCulture).PadLeft(5) + " v  " + (p.skinned ? "skin " + string.Join(" + ", p.bones) + "  <- " + string.Join(" + ", srcBones) : p.node));
                }
            }
            List<UxGroup> Surface(string db, string pkg, string name)
            {
                var d = px.Read(db, pkg, name, "surface") ?? throw new UxException(db + "/" + pkg + ": no surface " + name);
                return UxMesh.ReadSurface(d);
            }
            AddModel(src, Surface(chassisDb, v.chassis, cname), chassisDb, v.chassis, true);
            foreach (var (db, pkg) in new[] { (tyreDb, v.tires), (bumperDb, v.bumper) })
            {
                if (pkg == null) continue;
                var list = px.Of(db, pkg, "model").OrderBy(a => a.name, StringComparer.Ordinal).ToList();
                UxBin.Require(list.Count > 0, db + "/" + pkg + ": no models");
                foreach (var a in list) AddModel(ReadModel(px.Read(db, pkg, a.name, "model"), a.name + ".model"), Surface(db, pkg, a.name), db, pkg, false);
            }
            for (int w = 0; w < 4; w++) UxBin.Require(wheelBox[w] != null, v.tires + ": no tyre for " + WheelNames[w]);

            // ---- the geometry the physics is made for
            var rig = ch.rig;
            double Radius(int w) => (wheelBox[w][4] - wheelBox[w][1] + wheelBox[w][5] - wheelBox[w][2]) / 4;
            double Width(int w) => wheelBox[w][3] - wheelBox[w][0];
            float[] P(double[] p) => new[] { (float)p[0], (float)p[1], (float)p[2] };
            double[] Pivot(bool front, int side)
            {
                string want = side == 0 ? "_lft" : "_rht";
                SrcNode best = null;
                foreach (var n in src.nodes)
                {
                    string x = n.name.ToLowerInvariant();
                    if (!x.StartsWith("obj_", StringComparison.Ordinal) || !x.Contains(want) || x.Contains("mount")) continue;
                    bool arm = front ? (x.Contains("_frt") || x.Contains("_fnt")) && x.Contains("lwr_aarm") : x.Contains("swingarm") || x.Contains("_bck") && x.Contains("lwr_aarm");
                    if (arm) { best = n; break; }
                }
                UxBin.Require(best != null, cname + ": no " + (front ? "front" : "rear") + " arm on the " + (side == 0 ? "left" : "right"));
                return best.world.t;
            }
            var geo = new UntamedVehiclePhysics.Geometry
            {
                wheelCentres = new[] { P(ch.centre[0]), P(ch.centre[1]), P(ch.centre[2]), P(ch.centre[3]) },
                tyreRadius = new[] { (float)((Radius(0) + Radius(1)) / 2), (float)((Radius(2) + Radius(3)) / 2) },
                tyreWidth = new[] { (float)((Width(0) + Width(1)) / 2), (float)((Width(2) + Width(3)) / 2) },
                frontArmPivot = new[] { P(Pivot(true, 0)), P(Pivot(true, 1)) },
                rearArmPivot = new[] { P(Pivot(false, 0)), P(Pivot(false, 1)) },
            };
            var rides = RidesAs(library, v.family);
            res.ridesAs = rides.id; res.ridesAsName = rides.name;
            string classFile = v.family == "trophy" ? "truck2WD_vehicle" : "buggy_vehicle", untamedFile = v.family == "trophy" ? "TrophyTruckPhysics" : "BuggyPhysics";
            double[] frameOrigin; double[][] stand; byte[] bxml = null;
            try
            {
                if (SkipPhysics) throw new NotSupportedException("skipped (a test)");
                var deps = library.OpenLevel("EngineDependencies");
                var reflex = deps.ReadLogical(deps.TryGet(classFile, "bxml") ?? throw new UxException(library.Describe + ": no " + classFile + " in EngineDependencies"));
                var untamed = px.Read("Vehicle_Machine_Physics", null, untamedFile, "bxml") ?? ReadAny(px, "Vehicle_Machine_Physics", untamedFile, "bxml");
                var built = UntamedVehiclePhysics.Build(v.family, reflex, untamed, geo);
                UxBin.Require(built != null && built.bxml != null && built.frameOrigin != null && built.stand != null && built.stand.Length == 4, "the physics builder returned nothing");
                bxml = built.bxml; res.physics = true; res.physicsReport = built.report;
                frameOrigin = new double[] { built.frameOrigin[0], built.frameOrigin[1], built.frameOrigin[2] };
                stand = built.stand.Select(s => new double[] { s[0], s[1], s[2] }).ToArray();
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {   // no builder (or it failed on this machine): the frame 1.4 ft over the wheel centres' mean, the wheels standing on one level
                // plane 0.3 ft over the highest hanging tyre's bottom, and no physics file (the machine then rides on the Reflex class as it is)
                bxml = null; res.physics = false;
                frameOrigin = new[] { 0.0, 1.4, 0 };
                for (int w = 0; w < 4; w++) for (int a = 0; a < 3; a++) frameOrigin[a] += ch.centre[w][a] / 4;
                double ground = -1e9; for (int w = 0; w < 4; w++) ground = Math.Max(ground, ch.centre[w][1] - Radius(w));
                ground += 0.3;
                stand = new double[4][];
                for (int w = 0; w < 4; w++) stand[w] = new[] { ch.centre[w][0] - frameOrigin[0], ground + Radius(w) - frameOrigin[1], ch.centre[w][2] - frameOrigin[2] };
                res.physicsReport = "no physics file (" + e.GetType().Name + ": " + e.Message + "); the frame origin and the stand are the importer's own";
                res.notes.Add("physics: " + res.physicsReport);
            }
            rig.nodes[0].origin = frameOrigin;

            // ---- the wheels stood upright: what a wheel carries turns with it about the wheel centre, what aims at that follows
            var lean = new double[4][];
            for (int w = 0; w < 4; w++)
            {
                var wr = src.nodes[ch.tyre[w]].world.r;
                lean[w] = RotationBetween(Unit(new[] { wr[0], wr[3], wr[6] }), new[] { 1.0, 0, 0 });   // the tyre's axle (its local X) onto the mesh's X
            }
            var id4 = new[] { new Xf { t = ch.centre[0] }, new Xf { t = ch.centre[1] }, new Xf { t = ch.centre[2] }, new Xf { t = ch.centre[3] } };
            rig.Evaluate(new Xf { t = frameOrigin }, id4, n => n.kind == "hub" ? Xf.About(ch.centre[n.wheel], lean[n.wheel]) : Xf.Identity);
            rig.Bake(parts);

            // ---- the mesh: surfaces in rig-node order (stable), skinned ones last
            var order = parts.Select((p, i) => (p, i)).OrderBy(x => x.p.skinned ? 1 : 0).ThenBy(x => rig[x.p.node].index).ThenBy(x => x.i).Select(x => x.p).ToList();
            var materials = new List<string>(); foreach (var p in order) if (!materials.Contains(p.material)) materials.Add(p.material);
            foreach (var p in order)
            {
                foreach (float f in p.pos) UxBin.Require(!float.IsNaN(f) && !float.IsInfinity(f), p.from + ": a position is not a number");
                if (p.skinned) UxBin.Require(rig.nodes.Count <= 254, "too many rig nodes for a skin");
            }
            var mesh = WriteMesh(rig, order, materials, res);
            File.WriteAllBytes(Path.Combine(folder, "vehicle.rxmesh"), mesh); res.bytes += mesh.Length; res.nodes = rig.nodes.Count;

            // ---- materials
            var o = new MapOut { folder = folder, res = res };
            var materialsJson = new JObj();
            foreach (string name in materials) materialsJson.Set(name, MaterialEntry(used.First(m => m.name == name), v, px, o, res.notes));

            // ---- mod.json
            var nodesJson = new JObj();
            foreach (var n in rig.nodes)
            {
                string line = n.name.PadRight(28) + " " + n.kind.PadRight(5);
                switch (n.kind)
                {
                    case "hub": nodesJson.Set(n.name, new JObj().Set("kind", "hub").Set("wheel", (long)n.wheel)); line += " wheel " + n.wheel; break;
                    case "axle": nodesJson.Set(n.name, new JObj().Set("kind", "axle").Set("a", (long)n.a).Set("b", (long)n.b)); line += " wheels " + n.a + " " + n.b; break;
                    case "aim": nodesJson.Set(n.name, new JObj().Set("kind", "aim").Set("on", n.on).Set("to", n.to).Set("tip", V3(n.tip)).Set("stretch", n.stretch)); line += " on " + n.on + " to " + n.to + (n.stretch ? " (stretch)" : ""); break;
                    case "on": nodesJson.Set(n.name, new JObj().Set("on", n.on)); line += " on " + n.on; break;
                }
                if (n.source != null && n.source != n.name) line += "   <- " + n.source;
                res.rig.Add(line);
            }
            double[] Local(string node) { int i = src.Node(node); return i < 0 ? null : Sub(src.nodes[i].world.t, frameOrigin); }
            var machine = new JObj().Set("frame", FrameNode).Set("wheels", WheelNames.Cast<object>().ToList())
                .Set("stand", stand.Select(s => (object)V3(s)).ToList());
            var seat = Local("NDE_SeatNode"); if (seat != null) machine.Set("seat", V3(seat));
            var lh = Local("NDE_LFT_Hand"); var rh = Local("NDE_RHT_Hand"); if (lh != null && rh != null) machine.Set("hands", new List<object> { V3(lh), V3(rh) });
            var lf = Local("NDE_LFT_Foot"); var rf = Local("NDE_RHT_Foot"); if (lf != null && rf != null) machine.Set("feet", new List<object> { V3(lf), V3(rf) });
            machine.Set("nodes", nodesJson);
            var bike = new JObj().Set("bike", (long)rides.id).Set("original", rides.name).Set("id", v.slug).Set("brand", v.brand ?? "").Set("model", v.name)
                .Set("mesh", "vehicle.rxmesh").Set("fit", "machine").Set("class", v.ClassName);
            if (bxml != null)
            {
                Directory.CreateDirectory(Path.Combine(folder, "physics"));
                File.WriteAllBytes(Path.Combine(folder, "physics", v.PhysicsClass + ".bxml"), bxml); res.bytes += bxml.Length;
                bike.Set("physics", new JObj().Set("file", "physics/" + v.PhysicsClass + ".bxml").Set("class", v.PhysicsClass));
            }
            bike.Set("machine", machine).Set("materials", materialsJson);
            var manifest = new JObj().Set("format", "reflex-mod").Set("version", 1L).Set("type", "bikes").Set("id", v.slug)
                .Set("name", v.Label).Set("author", Author)
                .Set("description", v.name + " (" + (v.family == "trophy" ? "trophy truck" : "offroad buggy") + ") from MX vs ATV Untamed, imported from your own copy; rides "
                    + (bxml != null ? "on its own physics (" + v.PhysicsClass + ") " : "") + "in the " + rides.name + "'s garage slot")
                .Set("bikes", new List<object> { bike });
            var text = Encoding.UTF8.GetBytes(AliveImport.Json.Dumps(manifest, 1) + "\n");
            File.WriteAllBytes(Path.Combine(folder, "mod.json"), text); res.bytes += text.Length;
            res.notes.AddRange(ch.notes);
            res.notes.Add(string.Format(CultureInfo.InvariantCulture, "geometry: wheelbase {0:0.00} ft, track {1:0.00} / {2:0.00}, tyre radius {3:0.00} / {4:0.00}, width {5:0.00} / {6:0.00}",
                (ch.centre[0][2] + ch.centre[1][2] - ch.centre[2][2] - ch.centre[3][2]) / 2, ch.centre[1][0] - ch.centre[0][0], ch.centre[3][0] - ch.centre[2][0], geo.tyreRadius[0], geo.tyreRadius[1], geo.tyreWidth[0], geo.tyreWidth[1]));
            for (int w = 0; w < 4; w++)
            {
                double off = Math.Sqrt(Math.Pow((wheelBox[w][1] + wheelBox[w][4]) / 2, 2) + Math.Pow((wheelBox[w][2] + wheelBox[w][5]) / 2, 2));
                double leanDeg = Math.Acos(Math.Max(-1, Math.Min(1, (lean[w][0] + lean[w][4] + lean[w][8] - 1) / 2))) * 180 / Math.PI;
                res.notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: stood upright from {1:0.0} degrees; the tyre's centre is {2:0.000} ft off its node", WheelNames[w], leanDeg, off));
            }
        }
        static byte[] ReadAny(Packs px, string db, string name, string type)
        {
            var l = px.Level(db); var a = l.TryGet(name, type);
            return a == null ? throw new UxException(db + ": no " + name + "." + type) : l.Read(a);
        }

        // ------------------------------------------------------------------------------------------ installing
        /// Where the imported machines go: <content>/UntamedVehicles (BikeMods scans it like AliveBikes).
        public static string Root(string content) => Path.Combine(content, Folder);
        static string ManifestOf(string content, UntamedVehicleSource v) => Path.Combine(Root(content), v.slug + ".import.json");

        /// Where a machine of the disc stands in the content folder: New (not imported), Update (imported by an older version of this
        /// importer, or its folder is not whole), UpToDate.
        public static UntamedVehicleState ImportState(string content, UntamedVehicleSource v)
        {
            string manifest = ManifestOf(content, v);
            if (!File.Exists(manifest) || !File.Exists(Path.Combine(Root(content), v.slug, "mod.json"))) return UntamedVehicleState.New;
            try
            {
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(manifest), "\"version\"\\s*:\\s*(\\d+)");
                return m.Success && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) >= ImportVersion ? UntamedVehicleState.UpToDate : UntamedVehicleState.Update;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return UntamedVehicleState.Update; }
        }
        /// The state as the menus show it.
        public static string StateLabel(UntamedVehicleState s) => s == UntamedVehicleState.New ? "NEW" : s == UntamedVehicleState.Update ? "UPDATE" : "UP TO DATE";

        /// Converts and installs the given machines into <content>/UntamedVehicles/<slug> (each staged, then moved in; a folder this
        /// importer made before is replaced, any other is left alone). A failed machine leaves nothing behind.
        public static List<UntamedVehicleResult> Import(IEnumerable<UntamedVehicleSource> vehicles, UxDisc disc, IUxLibrary library, string content, Action<string> status, CancellationToken cancel = default)
        {
            content = Path.GetFullPath(content);
            string root = Root(content);
            Directory.CreateDirectory(root);
            UxBin.Require(!ReflexFs.IsLink(root), "Would write through a symbolic link: " + root);
            var results = new List<UntamedVehicleResult>();
            foreach (var v in vehicles)
            {
                if (cancel.IsCancellationRequested) break;
                status?.Invoke("Converting " + v.Label);
                string stage = Path.Combine(root, ".uv-" + v.slug), dest = Path.Combine(root, v.slug), manifest = ManifestOf(content, v);
                UntamedVehicleResult res;
                try
                {
                    res = Convert(v, disc, library, stage, cancel);
                    if (res.ok)
                    {
                        if (Directory.Exists(dest))
                        {
                            UxBin.Require(File.Exists(manifest), v.Label + ": " + dest + " exists and was not made by this importer; remove it first");
                            Directory.Delete(dest, true);
                        }
                        Directory.Move(stage, dest);
                        var files = Directory.GetFiles(dest, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                            .Select(f => (object)new JObj().Set("path", f.Substring(dest.Length + 1).Replace('\\', '/')).Set("sha256", UxBin.Sha256File(f))).ToList();
                        var about = new JObj().Set("version", (long)ImportVersion).Set("untamed_model", (long)v.modelId).Set("name", v.Label).Set("family", v.family)
                            .Set("rides_as", (long)res.ridesAs).Set("physics", res.physics)
                            .Set("imported_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Set("files", files);
                        File.WriteAllText(manifest, AliveImport.Json.Dumps(about, 1) + "\n", new UTF8Encoding(false));
                        res.folder = dest;
                    }
                }
                catch (OperationCanceledException) { res = new UntamedVehicleResult { vehicle = v, error = "Cancelled" }; results.Add(res); break; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UxException || e is AliveImportException) { res = new UntamedVehicleResult { vehicle = v, error = e.Message }; }
                finally { try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch (Exception) { } }
                results.Add(res);
            }
            return results;
        }
    }
}
