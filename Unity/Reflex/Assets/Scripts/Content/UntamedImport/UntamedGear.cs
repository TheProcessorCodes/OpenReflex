// MX vs ATV Untamed's rider gear as "gear" .rxmod folders (core/plan/RXMOD.md "Gear"), made from the player's own Xbox 360 copy like the
// Alive gear (AliveImport/AliveGear.cs): each gear MODEL of Untamed (a helmet shell, a goggle frame, a pair of boots, a chest protector,
// the one jersey-and-pants suit) becomes a folder <content>/UntamedGear/<slug>/:
//   mod.json      "type": "gear", "rig": "untamed": the pieces (one per RiderGear row of that model: its store name, product line and
//                 brand, its slot - helmet, goggles, jersey, boots, chest_protector -, the mesh, and its materials by the mesh's material
//                 names; a suit's and a chest protector's also "invertText": the row's InvertTextColors); helmets and goggles carry
//                 "headBox" (the reference helmet's shell bounds in the rig's rest space)
//   gear.rxmesh   the model's first LOD on Untamed's rider merged into Reflex's node names (UntamedGear.Rig.cs): a helmet / goggles rigid
//                 in the space of its node (Helmet / Goggles), a suit, boots or chest protector skinned in the rig's rest space
//   maps/*.png    the piece's diffuse (enhanced: UntamedGear.Materials.cs "the enhancement"), SFX and normal maps (UntamedGear.Materials.cs;
//                 AliveBikeMaps' deterministic PNG); mod.json "enhanced": the enhancer's Id (UnGearEnhance.cs), none: the disc's sizes
// What the disc holds (MX07Tables.bxml at its root): RiderGearType 1 Helmet, 2 Goggles, 3 Gear (the suit: Jersey_BaseModel, one model for
// every colourway), 4 Boots, 9 Chest Protector; RiderGear (ModelAssetName: a package of <Type>_Models, MaterialAssetName: a package of
// <Type>_Materials, StoreProductId: the colourway's title, its product line and brand). The "No Chest Protector" row (no model) and the
// models no row names (*_Generic) are not imported.
// The suit's own head, neck skin and eyes (Rider_Skin_*, Rider_Eye_*) are not written: Reflex's head and skin stay, as with Alive's suits.
// The rider's name and number (UntamedGear.Materials.cs "the name / number"): the suit keeps its second UV set and its material "plate"
// (Reflex's jersey plate is drawn there, as Untamed drew its own); a chest protector's number plate surface is written with the role
// "number_plate" (Reflex's chest protector plate).
// Untamed's gloves (Gloves_BaseModel, in the suit's package) are not imported either: Reflex's gripping gloves stay on the rider.
// A folder is the same bytes on every run (with the same enhancer). Unity-free (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UnleashedImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// One piece of Untamed rider gear (a RiderGear row: a colourway of a model).
    public sealed class UntamedGearPiece
    {
        public int gearId; public string slot = "", name = "", line = "", brand = "";
        public string modelDb = "", model = "";           // the model package (ModelAssetName) and its database
        public string materialsDb = "", materials = "";   // the colourway's material package (MaterialAssetName) and its database
        public bool hidden;                               // StoreProducts Hidden (not converted, as the Alive importer does)
        public bool invertText;                           // InvertTextColors: the name / number dark with a light edge (0 on every row of the disc)
        public string problem;                            // why it cannot be converted (a package not on the disc), null: it can
    }

    /// The pieces that share one model (a product line's colours): one "gear" .rxmod folder.
    public sealed class UntamedGearModel
    {
        public string slot = "", modelDb = "", model = "";
        public readonly List<UntamedGearPiece> pieces = new List<UntamedGearPiece>();
        /// The product line ("<brand> <line>"); a model several lines share (the one suit of every jersey) is named by its slot.
        public string Title => pieces.Select(p => p.line).Distinct().Count() > 1 ? (slot == "jersey" ? "MX vs ATV Untamed riding gear" : "MX vs ATV Untamed " + slot.Replace('_', ' '))
            : pieces.Count > 0 && pieces[0].line.Length > 0 ? (pieces[0].brand.Length > 0 && !pieces[0].line.StartsWith(pieces[0].brand, StringComparison.OrdinalIgnoreCase) ? pieces[0].brand + " " + pieces[0].line : pieces[0].line) : model;
        public string Slug => UntamedGear.SlugOf(slot, model);
    }

    public sealed class UntamedGearResult
    {
        public UntamedGearModel model; public bool ok; public string error, folder;
        public int pieces, maps, surfaces, vertices, triangles, nodes; public long bytes; public double seconds;
        public readonly List<string> notes = new List<string>();
        /// The rig written, one line per node (name, parent, the Untamed nodes merged into it, the rest position).
        public readonly List<string> rig = new List<string>();
    }

    public enum UntamedGearState { New, Update, UpToDate }

    public static partial class UntamedGear
    {
        public const string Folder = "UntamedGear";
        public const string Author = "MX vs ATV Untamed";
        public const string Rig = "untamed";
        /// Names another UntamedGear folder to install into and read from (tests; RxGear.UntamedFolder, the import screen).
        public const string TestFolderEnv = "REFLEX_UNTAMED_GEAR_DIR";
        /// The version of what this importer makes (<slug>.import.json "version"): an older folder is offered again.
        /// 2 (2026-12-14): the rider's name and number (a suit's "plate", a chest protector's number plate surface, "invertText").
        /// 3 (2026-12-16): the diffuse maps enhanced (UntamedGear.Materials.cs "the enhancement"; "enhanced" in mod.json and import.json).
        public const int ImportVersion = 3;

        /// Untamed's RiderGearType FactoryName -> the gear slot (RxGear.TypeOf's keys); null: not imported.
        static string SlotOf(string factory)
        {
            switch (factory)
            {
                case "Helmet": return "helmet";
                case "Goggle": return "goggles";
                case "Jersey": return "jersey";
                case "Boots": return "boots";
                case "ChestProtector": return "chest_protector";
                default: return null;
            }
        }
        /// The slot's databases' stem: <stem>_Models, <stem>_Materials.
        static string DbStem(string slot)
        {
            switch (slot)
            {
                case "helmet": return "Helmets";
                case "goggles": return "Goggles";
                case "jersey": return "Jerseys";
                case "boots": return "Boots";
                default: return "ChestProtector";
            }
        }

        internal static string SlugOf(string slot, string model)
        {
            var o = new StringBuilder("untamed-" + slot.Replace('_', '-') + "-"); bool dash = true;
            foreach (char c in (model ?? "").ToLowerInvariant())
            {
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') { o.Append(c); dash = false; }
                else if (!dash) { o.Append('-'); dash = true; }
            }
            return o.ToString().TrimEnd('-');
        }

        // ------------------------------------------------------------------------------------------ tables
        /// The rows of a tables document (MX07Tables.bxml): table name -> rows (column -> value).
        internal static Dictionary<string, List<Dictionary<string, object>>> ReadTables(byte[] data)
        {
            var o = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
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

        // ------------------------------------------------------------------------------------------ the gear of the disc
        /// The gear models of the disc with their pieces (RiderGear joined with StoreProducts and Brand), by slot and title.
        public static List<UntamedGearModel> FindGear(UxDisc disc, CancellationToken cancel = default) => FindGear(new Packs(disc, cancel));

        internal static List<UntamedGearModel> FindGear(Packs px)
        {
            var t = ReadTables(ReadRootFile(px.disc, "MX07Tables.bxml", px.Cancel));
            var types = new Dictionary<long, string>(); foreach (var r in Of(t, "RiderGearType")) types[L(r, "RiderGearTypeId")] = SlotOf(S(r, "FactoryName"));
            var products = new Dictionary<long, Dictionary<string, object>>(); foreach (var r in Of(t, "StoreProducts")) products[L(r, "StoreProductId")] = r;
            var brands = new Dictionary<long, string>(); foreach (var r in Of(t, "Brand")) brands[L(r, "BrandId")] = S(r, "BrandName");
            var models = new Dictionary<string, UntamedGearModel>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in Of(t, "RiderGear").OrderBy(r => L(r, "RiderGearId")))
            {
                px.Cancel.ThrowIfCancellationRequested();
                if (!types.TryGetValue(L(g, "RiderGearTypeId"), out string slot) || slot == null) continue;
                string model = (S(g, "ModelAssetName") ?? "").Trim(), mats = (S(g, "MaterialAssetName") ?? "").Trim();
                if (model.Length == 0) continue;   // ("No Chest Protector": nothing to wear)
                products.TryGetValue(L(g, "StoreProductId"), out var prow);
                var p = new UntamedGearPiece
                {
                    gearId = (int)L(g, "RiderGearId"), slot = slot, name = (S(prow, "Title") ?? "").Trim(), hidden = L(prow, "Hidden", 0) == 1, invertText = L(g, "InvertTextColors", 0) != 0,
                    modelDb = DbStem(slot) + "_Models", model = model, materialsDb = DbStem(slot) + "_Materials", materials = mats,
                };
                if (p.name.Length == 0) p.name = mats.Length > 0 ? mats : model;
                if (products.TryGetValue(L(prow, "ProductLineStoreProductId"), out var line)) p.line = (S(line, "Title") ?? "").Trim();
                if (brands.TryGetValue(L(prow, "BrandId"), out string bn) && !string.IsNullOrEmpty(bn) && !bn.StartsWith(".", StringComparison.Ordinal) && bn != "None") p.brand = bn.Trim();
                if (!px.HasPackage(p.modelDb, model)) p.problem = "its model " + p.modelDb + "/" + model + " is not on the disc";
                else if (mats.Length == 0 || !px.HasPackage(p.materialsDb, mats)) p.problem = "its materials " + p.materialsDb + "/" + mats + " are not on the disc";
                string key = p.modelDb + "/" + model;
                if (!models.TryGetValue(key, out var m)) models[key] = m = new UntamedGearModel { slot = slot, modelDb = p.modelDb, model = model };
                m.pieces.Add(p);
            }
            return models.Values.OrderBy(m => m.slot, StringComparer.Ordinal).ThenBy(m => m.Title, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.model, StringComparer.Ordinal).ToList();
        }

        /// The model packages of the gear databases no RiderGear row names (*_Generic, a test helmet: not imported; the harness lists them).
        public static List<string> UnreferencedModels(UxDisc disc, IEnumerable<UntamedGearModel> found, CancellationToken cancel = default)
        {
            var px = new Packs(disc, cancel); var used = new HashSet<string>(found.Select(m => m.modelDb + "/" + m.model), StringComparer.OrdinalIgnoreCase);
            var o = new List<string>();
            foreach (string slot in new[] { "helmet", "goggles", "jersey", "boots", "chest_protector" })
            {
                string db = DbStem(slot) + "_Models"; if (!px.Has(db)) continue;
                foreach (string pkg in px.Level(db).assets.Where(a => a.type == "model").Select(a => a.package).Distinct().OrderBy(x => x, StringComparer.Ordinal))
                    if (!used.Contains(db + "/" + pkg)) o.Add(db + "/" + pkg);
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------ converting
        /// Converts one gear model with its pieces into a "gear" .rxmod folder at `folder` (made, or emptied of what a run before left).
        /// all: every model of the disc (the helmets give the head reference: HeadBox); null: FindGear's. enhancer: what every diffuse goes
        /// through (UnGearEnhance.cs), null: written at the disc's size.
        public static UntamedGearResult ConvertGear(UntamedGearModel g, UxDisc disc, string folder, CancellationToken cancel = default, IEnumerable<UntamedGearModel> all = null, IUnGearEnhancer enhancer = null)
        {
            var px = new Packs(disc, cancel);
            return ConvertGear(g, px, folder, HeadBox(px, all ?? FindGear(px)), enhancer);
        }

        static UntamedGearResult ConvertGear(UntamedGearModel g, Packs px, string folder, float[] headBox, IUnGearEnhancer enhancer)
        {
            var res = new UntamedGearResult { model = g, folder = folder };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                GearInto(g, px, folder, res, g.slot == "helmet" || g.slot == "goggles" ? headBox : null, enhancer);
                res.ok = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (!(e is OperationCanceledException))
            {   // (a model that cannot be made is reported, never the end of the import: the others still go)
                res.error = e is UxException || e is AliveImportException || e is InvalidDataException || e is IOException ? e.Message : e.GetType().Name + ": " + e.Message;
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { }
            }
            res.seconds = clock.Elapsed.TotalSeconds;
            return res;
        }

        /// The gear model's mesh asset in its package (a suit's package also holds Untamed's gloves: Jersey_BaseModel is the suit).
        static string ModelAsset(Packs px, UntamedGearModel g)
        {
            var names = px.Of(g.modelDb, g.model, "model").Select(a => a.name).Where(n => n.IndexOf("Hierarchy", StringComparison.OrdinalIgnoreCase) < 0).Distinct().ToList();
            if (g.slot == "jersey") names = names.Where(n => n.StartsWith("Jersey", StringComparison.OrdinalIgnoreCase)).ToList();
            UxBin.Require(names.Count == 1, g.modelDb + "/" + g.model + ": " + names.Count + " gear models (" + string.Join(", ", names) + ")");
            return names[0];
        }

        /// Untamed's rider (BaseRider/Rider_Hierarchy): the rig a rigid piece (helmet, goggles: one node) is written on.
        static GModel BaseRig(Packs px)
        {
            var a = px.Level("BaseRider").TryGet("Rider_Hierarchy", "model") ?? throw new UxException("BaseRider: no Rider_Hierarchy (Untamed's rider)");
            return ReadModel(px.Level("BaseRider").Read(a, px.Cancel), "BaseRider/Rider_Hierarchy");
        }

        /// The bounds (min x y z, max x y z) of Untamed's reference helmet in the rig's rest space: what the client lays on a Reflex helmet's
        /// to place Untamed's helmets and goggles (RxGearRig.Head). The first helmet model by package name (straps and the cloth liner left
        /// out, as ReflexHeadBox measures Reflex's); null: none.
        internal static float[] HeadBox(Packs px, IEnumerable<UntamedGearModel> models)
        {
            GModel rig = null;
            foreach (var g in models.Where(m => m.slot == "helmet").OrderBy(m => m.model, StringComparer.Ordinal))
            {
                try
                {
                    string name = ModelAsset(px, g);
                    var model = ReadModel(px.Read(g.modelDb, g.model, name, "model"), g.model + "/" + name);
                    var groups = UxMesh.ReadSurface(px.Read(g.modelDb, g.model, name, "surface") ?? throw new UxException(g.model + ": no surface"));
                    rig = rig ?? BaseRig(px);
                    double[] lo = { 1e9, 1e9, 1e9 }, hi = { -1e9, -1e9, -1e9 };
                    foreach (var b in model.Lod0)
                    {
                        if (b.material.IndexOf("Strap", StringComparison.OrdinalIgnoreCase) >= 0 || b.material.IndexOf("Cloth", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        int node = rig.Node(model.nodes[b.node].name); if (node < 0 || b.surface >= groups.Count || groups[b.surface].pos == null) continue;
                        var w = rig.nodes[node].world; var gp = groups[b.surface].pos;
                        for (int i = 0; i + 2 < gp.Length; i += 3)
                        {
                            var q = w.Point(new double[] { gp[i], gp[i + 1], gp[i + 2] });
                            for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], q[k]); hi[k] = Math.Max(hi[k], q[k]); }
                        }
                    }
                    if (hi[1] > lo[1]) return new[] { (float)lo[0], (float)lo[1], (float)lo[2], (float)hi[0], (float)hi[1], (float)hi[2] };
                }
                catch (UxException) { }
            }
            return null;
        }

        static void GearInto(UntamedGearModel g, Packs px, string folder, UntamedGearResult res, float[] headBox, IUnGearEnhancer enhancer)
        {
            var cancel = px.Cancel;
            string name = ModelAsset(px, g);
            var src = ReadModel(px.Read(g.modelDb, g.model, name, "model"), g.model + "/" + name);
            var groups = UxMesh.ReadSurface(px.Read(g.modelDb, g.model, name, "surface") ?? throw new UxException(g.modelDb + "/" + g.model + ": no surface " + name));
            // the rig the mesh is written on: a skinned model's own copy of Untamed's rider hierarchy; a rigid one (a single node: Helmet01,
            // Goggles01) on Untamed's rider itself, so the client has the rest pose the piece was made for (Content/RxGearRig.cs)
            var rigSrc = src.nodes.Count == 1 ? BaseRig(px) : src;
            var rig = MergeRig(rigSrc);
            res.rig.AddRange(rig.report); res.nodes = rig.nodes.Count;

            // the first LOD; the suit's head, neck skin and eyes are Reflex's: not written. A chest protector's number plate (its name / number
            // surface, ChstrprtNmbrPlt_Fox_Racecage, ChstprtNumberPlate_XCR ...) is: Reflex's chest protector plate is drawn on it
            var parts = new List<Part>(); int dropped = 0;
            foreach (var b in src.Lod0)
            {
                cancel.ThrowIfCancellationRequested();
                string bm = b.material;
                if (bm.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0 || bm.IndexOf("_Eye", StringComparison.OrdinalIgnoreCase) >= 0
                    || IsNumberPlate(bm) && g.slot != "chest_protector")
                { dropped++; continue; }
                UxBin.Require(b.surface >= 0 && b.surface < groups.Count, name + ": binding names surface " + b.surface + " of " + groups.Count);
                string nodeName = src.nodes[b.node].name;
                int rn = rigSrc.Node(nodeName);
                UxBin.Require(rn >= 0, name + ": the gear hangs on " + nodeName + ", not a node of Untamed's rider");
                var rb = new GBinding { material = bm, surface = b.surface, node = rn };
                var p = MakePart(groups[b.surface], rigSrc, rig, rb, name + ":" + b.surface);
                UxBin.Require(!p.skinned || rigSrc == src, name + ": a skinned surface on a one-node model");
                foreach (float f in p.pos) UxBin.Require(!float.IsNaN(f) && !float.IsInfinity(f), p.from + ": a position is not a number");
                parts.Add(p);
            }
            UxBin.Require(parts.Count > 0, name + ": the gear model has no surfaces");
            if (dropped > 0) res.notes.Add(name + ": " + dropped + " surface(s) of the rider's skin or eyes not written");
            res.notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: LOD0 = bindings {1} + {2} of {3}; {4}", name, src.lod0First, src.lod0Count, src.bindings.Count,
                rigSrc == src ? "skinned on its own rider hierarchy (" + src.nodes.Count + " nodes)" : "rigid on " + src.nodes[0].name + " of BaseRider/Rider_Hierarchy"));
            Directory.CreateDirectory(folder);
            var materials = parts.Select(p => p.material).Distinct(StringComparer.Ordinal).ToList();
            var mesh = WriteMesh(rig, parts, materials, res);
            File.WriteAllBytes(Path.Combine(folder, "gear.rxmesh"), mesh);
            res.bytes += mesh.Length;

            // the pieces' materials
            var o = new MapOut { folder = folder, res = res, enhancer = enhancer };
            var own = ReadMaterials(px, g.modelDb, g.model);
            var piecesJson = new List<object>();
            var mnotes = new List<string>();
            foreach (var p in g.pieces)
            {
                cancel.ThrowIfCancellationRequested();
                if (p.hidden) { res.notes.Add(p.name + ": hidden in the store (left out)"); continue; }
                if (p.problem != null) { res.notes.Add(p.name + ": " + p.problem + " (left out)"); continue; }
                var colour = ReadMaterials(px, p.materialsDb, p.materials);
                var mats = new JObj(); var missing = new List<string>();
                foreach (string binding in materials)
                {
                    // (a helmet's goggle strap takes the worn goggles' strap: the client's, as with Alive's helmets)
                    if (g.slot == "helmet" && binding.IndexOf("Strap", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    // (a chest protector's number plate: Reflex's plate program; Untamed's material names only the name placeholder)
                    if (IsNumberPlate(binding)) { mats.Set(binding, NumberPlateEntry(Resolve(binding, colour, own), mnotes)); continue; }
                    var m = Resolve(binding, colour, own);
                    if (m == null) { missing.Add(binding); continue; }
                    var e = MaterialEntry(m, g.slot, px, o, mnotes, (g.modelDb, g.model), parts.Where(x => x.material == binding).ToArray());
                    if (e != null) mats.Set(binding, e); else missing.Add(binding);
                }
                if (g.slot == "goggles")
                {   // the strap a worn Untamed helmet's GoggleStrap_Default takes (the goggles' mesh has none of its own)
                    var strap = colour.FirstOrDefault(x => x.family == "gogglestrap");
                    var e = strap != null ? MaterialEntry(strap, g.slot, px, o, mnotes, (g.modelDb, g.model), new Part[0]) : null;
                    if (e != null) mats.Set("GoggleStrap_Default", e); else res.notes.Add(p.name + ": no goggle strap material in " + p.materials);
                }
                if (missing.Count > 0) res.notes.Add(p.name + ": no material of " + p.materials + " for " + string.Join(", ", missing) + " (drawn as the client's plain grey)");
                if (mats.items.Count == 0) { res.notes.Add(p.name + ": no material of " + p.materials + " fits the model's bindings (" + string.Join(", ", materials) + ") (left out)"); continue; }
                var j = new JObj().Set("id", p.gearId.ToString(CultureInfo.InvariantCulture)).Set("slot", p.slot).Set("name", p.name);
                if (p.line.Length > 0) j.Set("line", p.line);
                if (p.brand.Length > 0) j.Set("brand", p.brand);
                if (g.slot == "jersey" || g.slot == "chest_protector") j.Set("invertText", p.invertText);   // (the gear that may carry the name / number)
                j.Set("mesh", "gear.rxmesh").Set("materials", mats);
                piecesJson.Add(j);
                res.pieces++;
            }
            foreach (var n in mnotes.Distinct()) res.notes.Add(n);
            UxBin.Require(piecesJson.Count > 0, "no piece of the model could be converted");
            var manifest = new JObj().Set("format", "reflex-mod").Set("version", 1L).Set("type", "gear").Set("id", g.Slug)
                .Set("name", g.Title).Set("author", Author)
                .Set("description", g.Title + " (" + g.slot.Replace('_', ' ') + ") from MX vs ATV Untamed, imported from your own copy")
                .Set("rig", Rig);
            if (enhancer != null) manifest.Set("enhanced", enhancer.Id);
            if (headBox != null) manifest.Set("headBox", headBox.Select(v => (object)(double)v).ToList());
            manifest.Set("gear", piecesJson);
            var text = Encoding.UTF8.GetBytes(AliveImport.Json.Dumps(manifest, 1) + "\n");
            File.WriteAllBytes(Path.Combine(folder, "mod.json"), text);
            res.bytes += text.Length;
        }

        // ------------------------------------------------------------------------------------------ installing
        /// Where the imported gear goes: <content>/UntamedGear (beside AliveGear).
        public static string GearRoot(string content) => Path.Combine(content, Folder);
        static string ManifestOf(string content, UntamedGearModel g) => Path.Combine(GearRoot(content), g.Slug + ".import.json");
        public static bool GearInstalled(string content, UntamedGearModel g) => File.Exists(Path.Combine(GearRoot(content), g.Slug, "mod.json"));

        /// About how many bytes the models take installed (the import screen's size), by the enhancer that will make the diffuse maps (its
        /// Id; null: none, the disc's sizes; UnGearEnhancerRank): per convertible piece of each slot, the mean of a whole import. At the
        /// disc's sizes (2026-12-13, ImportVersion 1: 283 pieces, 57 MB; a suit's colourway carries 2048 maps, a goggle's a small strap map;
        /// version 2 adds the protectors' number plate surfaces, a few KB). Measured again on whole imports (2026-12-16, ImportVersion 3,
        /// tests/untamed_gear, 283 pieces; per piece its share of its folder): at the disc's sizes 54 MB (a suit 0.52 MB, a helmet 0.22,
        /// boots 0.10, a chest protector 0.07, goggles 0.02); enhanced by the network (UnGearSrEnhancer) 452 MB: 3.26, 1.50, 1.63, 1.35,
        /// 0.43; by the classic fallback (smoother, so smaller) 292 MB: 2.41, 1.04, 0.91, 0.55, 0.23.
        public static long EstimatedBytes(IEnumerable<UntamedGearModel> models, string enhanced = null)
        {
            int rank = UnGearEnhancerRank.Of(enhanced);
            long total = 0;
            foreach (var g in models)
            {
                int k = g.slot == "jersey" ? 0 : g.slot == "helmet" ? 1 : g.slot == "boots" ? 2 : g.slot == "chest_protector" ? 3 : 4;
                long per = rank == 2 ? new long[] { 3_257_000, 1_497_000, 1_629_000, 1_348_000, 426_000 }[k]
                         : rank == 1 ? new long[] { 2_409_000, 1_042_000, 906_000, 550_000, 229_000 }[k]
                         : new long[] { 516_000, 222_000, 102_000, 71_000, 20_000 }[k];
                total += per * g.pieces.Count(p => !p.hidden && p.problem == null);
            }
            return total;
        }

        /// Where a model of the disc stands in the content folder: New (not imported), Update (imported by an older version of this
        /// importer, or its folder is not whole, or - `enhancerId`: what this machine would enhance with now, null: not asked - its diffuse
        /// maps were made by a lesser enhancer than that one, or by another of the same rank: UnGearEnhancerRank.Outdated), UpToDate.
        public static UntamedGearState GearState(string content, UntamedGearModel g, string enhancerId = null)
        {
            string manifest = ManifestOf(content, g);
            if (!File.Exists(manifest) || !GearInstalled(content, g)) return UntamedGearState.New;
            try
            {
                string text = File.ReadAllText(manifest);
                var m = System.Text.RegularExpressions.Regex.Match(text, "\"version\"\\s*:\\s*(\\d+)");
                if (!m.Success || int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) < ImportVersion) return UntamedGearState.Update;
                if (enhancerId != null)
                {
                    var e = System.Text.RegularExpressions.Regex.Match(text, "\"enhanced\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                    if (UnGearEnhancerRank.Outdated(e.Success ? e.Groups[1].Value : "", AliveImport.Json.Dumps(enhancerId).Trim('"'))) return UntamedGearState.Update;
                }
                return UntamedGearState.UpToDate;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return UntamedGearState.Update; }
        }

        /// Converts and installs the gear models into <content>/UntamedGear/<slug> (each staged, then moved in; a folder this importer made
        /// before is replaced, any other is left alone). A failed model leaves nothing behind. all: every model of the disc (the head
        /// reference); null: FindGear's. enhancer: what every diffuse goes through (UnGearEnhance.cs; its Id goes into mod.json and the
        /// model's import.json "enhanced"), null: the disc's sizes.
        public static List<UntamedGearResult> ImportGear(IEnumerable<UntamedGearModel> models, UxDisc disc, string content, Action<string> status, CancellationToken cancel = default, IEnumerable<UntamedGearModel> all = null,
                                                         IUnGearEnhancer enhancer = null)
        {
            models = models.ToList();
            content = Path.GetFullPath(content);
            string root = GearRoot(content);
            Directory.CreateDirectory(root);
            UxBin.Require(!ReflexFs.IsLink(root), "Would write through a symbolic link: " + root);
            var px = new Packs(disc, cancel);
            var headBox = HeadBox(px, all ?? FindGear(px));   // (one reference for every helmet and goggle: Untamed's goggles keep their place in Untamed's helmets)
            var results = new List<UntamedGearResult>();
            foreach (var g in models)
            {
                if (cancel.IsCancellationRequested) break;
                status?.Invoke("Converting " + g.Title);
                string stage = Path.Combine(root, ".ug-" + g.Slug), dest = Path.Combine(root, g.Slug), manifest = ManifestOf(content, g);
                UntamedGearResult res;
                try
                {
                    res = ConvertGear(g, px, stage, headBox, enhancer);
                    if (res.ok)
                    {
                        if (Directory.Exists(dest))
                        {
                            UxBin.Require(File.Exists(manifest), g.Title + ": " + dest + " exists and was not made by this importer; remove it first");
                            Directory.Delete(dest, true);
                        }
                        Directory.Move(stage, dest);
                        res.folder = dest;
                        var files = Directory.GetFiles(dest, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                            .Select(f => (object)new JObj().Set("path", f.Substring(dest.Length + 1).Replace('\\', '/')).Set("sha256", UxBin.Sha256File(f))).ToList();
                        var m = new JObj().Set("version", (long)ImportVersion).Set("name", g.Title).Set("slot", g.slot).Set("model", g.model).Set("pieces", (long)res.pieces);
                        if (enhancer != null) m.Set("enhanced", enhancer.Id);
                        m.Set("imported_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Set("files", files);
                        File.WriteAllText(manifest, AliveImport.Json.Dumps(m, 1) + "\n", new UTF8Encoding(false));
                    }
                }
                catch (OperationCanceledException) { res = new UntamedGearResult { model = g, error = "Cancelled" }; results.Add(res); break; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UxException || e is AliveImportException) { res = new UntamedGearResult { model = g, error = e.Message }; }
                finally { try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch (Exception) { } }
                results.Add(res);
            }
            return results;
        }
    }
}
