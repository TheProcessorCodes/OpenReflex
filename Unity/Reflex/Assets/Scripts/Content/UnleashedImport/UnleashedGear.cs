// MX vs ATV Unleashed's (PC, 2006) rider gear as "gear" .rxmod folders (core/plan/RXMOD.md "Gear"), made from the player's own copy like the
// Alive and Untamed gear (AliveImport/AliveGear.cs, UntamedImport/UntamedGear.cs). Unleashed has ONE rider model: every helmet, pair of
// goggles, suit and pair of boots of the game is a texture on it (Data\Rider\Tex\<Brand>_<Jersey|Helmet|Goggles|Boots>_<nn>.dxt in
// common.pak). So each slot and BRAND becomes a folder <content>/UnleashedGear/<slug>/ (unleashed-<slot>-<brand>), its textures as pieces:
//   mod.json      "type": "gear", "rig": "unleashed": the pieces (one per texture: a colour name made from the texture, the brand as the line,
//                 the slot, the mesh, its material); a suit's also "invertText" (false: Unleashed's names are light with a dark edge); helmets
//                 and goggles carry "headBox" (Unleashed's helmet in the rig's rest space); "importVersion" and, when the textures went
//                 through an enhancer (UnGearEnhance.cs), "enhanced": its Id
//   gear.rxmesh   the slot's surface of Unleashed's rider merged into Reflex's node names (UnleashedGear.Rig.cs): a suit or boots skinned in
//                 the rig's rest space, a helmet / goggles rigid in the space of its node (Helmet / Goggles)
//   maps/*.png    the piece's diffuse (decoded with UnDxt, enhanced) and flat SFX maps (UnleashedGear.Materials.cs)
// The catalogue (Data\Rider\Gear.dat, an .ini): [Jerseys] jersey=<Brand>,1,2,..., [Helmets] helmet=..., [Goggles] goggles=..., [Boots]
// boots=... (what the store offers; [<Brand>_<Slot>_<n>] Locked = TRUE / FALSE: the store's unlocks, not read: an imported piece is owned),
// [Gear Sets] sub=<Brand>,1,... (rider presets, Data\Rider\Anim\<Brand><n>.sub: a texture per slot, not pieces of their own). Gear.dat
// names 265 textures; common.pak holds 14 more complete ones in the same layout that the store does not list (Fox jersey 8, which a pro
// rider's preset wears; Azonic and Troy Lee Designs goggles; Thor boots and goggles 4 and 5): imported too, "inStore": false.
// Not imported: the AI riders' textures (*_AI_*: a 128 x 128 layout of the AI rider model), the pro riders' suits (Pro_mx_* / Pro_quad_*:
// only their .dxm and AI textures are on the PC disc), Ghost_* (the translucent ghost rider), Generic_* (named by a preset, not on the disc),
// the mud overlays (*_Mud) and the name / number textures (NN01 .. NN80, NameDefault*: the rider's plate, Reflex draws its own).
// A folder is the same bytes on every run (with the same enhancer). Unity-free (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UnleashedImport
{
    /// One piece of Unleashed rider gear: a texture of a slot.
    public sealed class UnleashedGearPiece
    {
        public string slot = "", brandKey = "", brand = "", line = "";
        public string texture = "";       // the source texture's name (Fox_Jersey_03): its file is Data\Rider\Tex\<texture>.dxt
        public int number;                // its number (3)
        public bool inStore;              // Gear.dat lists it
        public string name = "";          // the colourway's name (FindGear: from the texture's colours)
        public string problem;            // why it cannot be converted (its texture is not in common.pak or does not decode), null: it can
        public string Id => number.ToString("00", CultureInfo.InvariantCulture);
    }

    /// The pieces of one slot and brand: one "gear" .rxmod folder.
    public sealed class UnleashedGearModel
    {
        public string slot = "", brandKey = "", brand = "", line = "";
        public readonly List<UnleashedGearPiece> pieces = new List<UnleashedGearPiece>();
        public string Title => line + " " + UnleashedGear.SlotTitle(slot);
        public string Slug => UnleashedGear.SlugOf(slot, brandKey);
    }

    public sealed class UnleashedGearResult
    {
        public UnleashedGearModel model; public bool ok; public string error, folder;
        public int pieces, maps, surfaces, vertices, triangles, nodes; public long bytes; public double seconds;
        public readonly List<string> notes = new List<string>();
        /// The rig written, one line per node (name, parent, the Unleashed node(s) merged into it, the rest position).
        public readonly List<string> rig = new List<string>();
    }

    public enum UnleashedGearState { New, Update, UpToDate }

    public static partial class UnleashedGear
    {
        public const string Folder = "UnleashedGear";
        /// Names another gear folder than <content>/UnleashedGear (tests: RxGear reads it, the import screen installs into it).
        public const string TestFolderEnv = "REFLEX_UNLEASHED_GEAR_DIR";
        public const string Author = "MX vs ATV Unleashed";
        public const string Rig = "unleashed";
        /// The version of what this converter makes (mod.json "importVersion", <slug>.import.json "version"): an older folder is offered again.
        /// 1 (2026-12-16): the first.
        public const int ImportVersion = 1;
        /// The archive that holds the rider (Data\Rider\...) in the game's data folder.
        public const string PakName = "common.pak";
        const string TexDir = @"Data\Rider\Tex\", GearDat = @"Data\Rider\Gear.dat";

        /// The gear slots (RxGear.TypeOf's keys) in the order the catalogue lists them.
        public static readonly string[] Slots = { "helmet", "goggles", "jersey", "boots" };

        /// The slot's word in Unleashed's texture names and Gear.dat sections.
        internal static string SlotWord(string slot) => slot == "jersey" ? "Jersey" : slot == "helmet" ? "Helmet" : slot == "goggles" ? "Goggles" : "Boots";
        internal static string SlotTitle(string slot) => slot == "jersey" ? "riding gear" : slot == "helmet" ? "helmets" : slot == "goggles" ? "goggles" : "boots";
        static string SlotOfWord(string word)
        {
            switch ((word ?? "").ToLowerInvariant())
            {
                case "jersey": case "jerseys": return "jersey";
                case "helmet": case "helmets": return "helmet";
                case "goggles": return "goggles";
                case "boots": return "boots";
                default: return null;
            }
        }

        internal static string SlugOf(string slot, string brandKey)
        {
            var o = new StringBuilder("unleashed-" + slot + "-"); bool dash = true;
            foreach (char c in (brandKey ?? "").ToLowerInvariant())
            {
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') { o.Append(c); dash = false; }
                else if (!dash) { o.Append('-'); dash = true; }
            }
            return o.ToString().TrimEnd('-');
        }

        /// The brands as the garage names them (the files spell them run together: "TroyLeeDesigns", "Oneal"); the line a brand's pieces are
        /// listed under; an unknown key keeps its own spelling.
        static readonly Dictionary<string, (string brand, string line)> s_brands = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            { "acerbis", ("Acerbis", "Acerbis") }, { "alloy", ("Alloy", "Alloy") }, { "alpinestartech10", ("Alpinestars", "Alpinestars Tech 10") },
            { "alpinestars", ("Alpinestars", "Alpinestars") }, { "answer", ("Answer", "Answer") }, { "axo", ("AXO", "AXO") }, { "azonic", ("Azonic", "Azonic") },
            { "bell", ("Bell", "Bell") }, { "blackflys", ("Black Flys", "Black Flys") }, { "blur", ("Blur", "Blur") }, { "dragon", ("Dragon", "Dragon") },
            { "electric", ("Electric", "Electric") }, { "fly", ("Fly Racing", "Fly Racing") }, { "four", ("Four", "Four") }, { "fox", ("Fox Racing", "Fox Racing") },
            { "gaerne", ("Gaerne", "Gaerne") }, { "hjc", ("HJC", "HJC") }, { "kbc", ("KBC", "KBC") }, { "m2r", ("M2R", "M2R") }, { "msr", ("MSR", "MSR") },
            { "nofear", ("No Fear", "No Fear") }, { "oakley", ("Oakley", "Oakley") }, { "one", ("One Industries", "One Industries") }, { "oneal", ("O'Neal", "O'Neal") },
            { "oxtar", ("Oxtar", "Oxtar") }, { "rainbow", ("Rainbow Studios", "Rainbow Studios") }, { "scott", ("Scott", "Scott") }, { "shift", ("Shift", "Shift") },
            { "shoei", ("Shoei", "Shoei") }, { "sidi", ("Sidi", "Sidi") }, { "smith", ("Smith", "Smith") }, { "spy", ("Spy", "Spy") }, { "thor", ("Thor", "Thor") },
            { "thq", ("THQ", "THQ") }, { "troyleedesigns", ("Troy Lee Designs", "Troy Lee Designs") }, { "utopia", ("Utopia", "Utopia") },
            { "vonzipper", ("Von Zipper", "Von Zipper") },
        };
        static (string brand, string line) BrandOf(string key) => s_brands.TryGetValue(key, out var b) ? b : (key, key);

        // ------------------------------------------------------------------------------------------ the game
        /// common.pak of the game: `data` is the game's data folder (holding common.pak) or the install folder (holding data\common.pak).
        public static UnPak OpenCommon(string data)
        {
            string p = Path.Combine(data, PakName);
            if (!File.Exists(p)) p = Path.Combine(data, "data", PakName);
            if (!File.Exists(p)) throw new FileNotFoundException("No " + PakName + " in " + data + " (the MX vs ATV Unleashed data folder)");
            return UnPak.Open(p);
        }

        static string Text(UnPak pak, string name) { var b = pak.Read(name); return UnPak.Latin1(b, 0, b.Length); }

        /// Gear.dat: slot -> (brand as spelled, its numbers) in file order. The file is an .ini whose keys repeat (one jersey= line per brand),
        /// so it is read line by line: ';' starts a comment, [Section], key = value.
        internal static List<(string slot, string brand, int number)> ReadCatalogue(UnPak pak)
        {
            var o = new List<(string, string, int)>();
            string section = null;
            foreach (string raw in Text(pak, GearDat).Split('\n'))
            {
                string line = raw; int c = line.IndexOf(';'); if (c >= 0) line = line.Substring(0, c);
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[') { section = line.Trim('[', ']').Trim(); continue; }
                int eq = line.IndexOf('='); if (eq < 0 || section == null) continue;
                string slot = SlotOfWord(section), key = SlotOfWord(line.Substring(0, eq).Trim());
                if (slot == null || key != slot) continue;   // ([Gear Sets] sub=..., the Locked flags)
                var parts = line.Substring(eq + 1).Split(',').Select(x => x.Trim()).ToArray();
                if (parts.Length < 2 || parts[0].Length == 0) continue;
                for (int i = 1; i < parts.Length; i++)
                    if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 && n < 100) o.Add((slot, parts[0], n));
            }
            return o;
        }

        static readonly Regex s_texture = new Regex(@"^data\\rider\\tex\\([a-z0-9]+)_(jersey|helmet|goggles|boots)_([0-9][0-9])\.dxt$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // ------------------------------------------------------------------------------------------ the gear of the game
        /// The gear of the game by slot and brand: Gear.dat's pieces, then the store-less textures of the same layout (the file's header). Each
        /// piece's name is made from its texture's colours (UnleashedGear.Materials.cs ColourName); a texture that is not there or does not
        /// decode is a piece with a problem.
        public static List<UnleashedGearModel> FindGear(UnPak pak, CancellationToken cancel = default)
        {
            var models = new Dictionary<string, UnleashedGearModel>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string slot, string brandKey, int number, bool inStore)
            {
                string texture = brandKey + "_" + SlotWord(slot) + "_" + number.ToString("00", CultureInfo.InvariantCulture);
                if (!seen.Add(texture)) return;
                string key = slot + "/" + brandKey.ToLowerInvariant();
                var (brand, line) = BrandOf(brandKey);
                if (!models.TryGetValue(key, out var m)) models[key] = m = new UnleashedGearModel { slot = slot, brandKey = brandKey, brand = brand, line = line };
                m.pieces.Add(new UnleashedGearPiece { slot = slot, brandKey = brandKey, brand = brand, line = line, texture = texture, number = number, inStore = inStore });
            }
            foreach (var (slot, brand, number) in ReadCatalogue(pak)) Add(slot, brand, number, true);
            foreach (string name in pak.Names)
            {
                var mm = s_texture.Match(name); if (!mm.Success) continue;
                string brandKey = mm.Groups[1].Value;
                // (a store brand keeps Gear.dat's spelling: the pak spells some twice, "Alpinestartech10" and "AlpinestarTech10")
                var known = models.Values.FirstOrDefault(x => string.Equals(x.brandKey, brandKey, StringComparison.OrdinalIgnoreCase));
                Add(SlotOfWord(mm.Groups[2].Value), known?.brandKey ?? brandKey, int.Parse(mm.Groups[3].Value, CultureInfo.InvariantCulture), false);
            }
            // (the names count only the texels the slot's surface shows: the rest of a texture is unused space or, on a suit, the gloves)
            RiderRig rider = null;
            try { rider = LoadRider(pak); } catch (InvalidDataException) { }
            var masks = new Dictionary<string, bool[]>(StringComparer.Ordinal);
            foreach (var m in models.Values)
            {
                m.pieces.Sort((a, b) => a.number.CompareTo(b.number));
                var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in m.pieces)
                {
                    cancel.ThrowIfCancellationRequested();
                    var img = p.problem == null ? Decode(pak, p.texture, out p.problem) : null;
                    string n = "No. " + p.number.ToString(CultureInfo.InvariantCulture);
                    if (img != null)
                    {
                        var (w, h, px) = img.Value; string mk = p.slot + "/" + w + "x" + h;
                        if (rider != null && !masks.ContainsKey(mk)) masks[mk] = UvMask(rider.Part(p.slot), w, h);
                        n = ColourName(px, w, h, rider != null ? masks[mk] : null);
                    }
                    // (two colourways of one brand may come out with one name: the later ones are numbered)
                    names[n] = names.TryGetValue(n, out int k) ? k + 1 : 1;
                    p.name = names[n] == 1 ? n : n + " " + names[n].ToString(CultureInfo.InvariantCulture);
                }
            }
            return models.Values.OrderBy(m => Array.IndexOf(Slots, m.slot)).ThenBy(m => m.line, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ------------------------------------------------------------------------------------------ converting
        /// Converts one slot and brand with its pieces into a "gear" .rxmod folder at `folder` (made, or emptied of what a run before left).
        /// enhancer: what every colour texture goes through (UnGearEnhance.cs), null: written at the disc's size.
        public static UnleashedGearResult ConvertGear(UnleashedGearModel g, UnPak pak, string folder, IUnGearEnhancer enhancer = null, CancellationToken cancel = default)
            => ConvertGear(g, pak, LoadRider(pak), folder, enhancer, cancel);

        static UnleashedGearResult ConvertGear(UnleashedGearModel g, UnPak pak, RiderRig rider, string folder, IUnGearEnhancer enhancer, CancellationToken cancel)
        {
            var res = new UnleashedGearResult { model = g, folder = folder };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                GearInto(g, pak, rider, folder, res, enhancer, cancel);
                res.ok = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {   // (a model that cannot be made is reported, never the end of the import: the others still go)
                res.error = e is UnValueError || e is InvalidDataException || e is IOException || e is KeyNotFoundException ? e.Message : e.GetType().Name + ": " + e.Message;
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { }
            }
            res.seconds = clock.Elapsed.TotalSeconds;
            return res;
        }

        static void GearInto(UnleashedGearModel g, UnPak pak, RiderRig rider, string folder, UnleashedGearResult res, IUnGearEnhancer enhancer, CancellationToken cancel)
        {
            res.rig.AddRange(rider.report); res.nodes = rider.nodes.Count;
            res.notes.AddRange(rider.notes.Where(n => n.StartsWith(g.slot + ":", StringComparison.Ordinal)));
            var part = rider.Part(g.slot);
            Directory.CreateDirectory(folder);
            var mesh = WriteMesh(rider, new List<Part> { part }, new List<string> { part.material }, res);
            File.WriteAllBytes(Path.Combine(folder, "gear.rxmesh"), mesh);
            res.bytes += mesh.Length;

            var o = new MapOut { folder = folder, res = res };
            var piecesJson = new List<object>();
            foreach (var p in g.pieces)
            {
                cancel.ThrowIfCancellationRequested();
                if (p.problem != null) { res.notes.Add(p.texture + ": " + p.problem + " (left out)"); continue; }
                var mats = Materials(p, part, rider, pak, o, enhancer, res.notes);
                if (mats == null) continue;
                var j = new JObj().Set("id", p.Id).Set("slot", p.slot).Set("name", p.name).Set("line", p.line).Set("brand", p.brand)
                    .Set("source", p.texture).Set("inStore", p.inStore);
                if (g.slot == "jersey") j.Set("invertText", false);   // (the gear that carries the name / number: UnleashedGear.Rig.cs "the name")
                j.Set("mesh", "gear.rxmesh").Set("materials", mats);
                piecesJson.Add(j);
                res.pieces++;
            }
            if (piecesJson.Count == 0) throw new InvalidDataException("no piece of " + g.Title + " could be converted");
            var manifest = new JObj().Set("format", "reflex-mod").Set("version", 1L).Set("type", "gear").Set("id", g.Slug)
                .Set("name", g.Title).Set("author", Author)
                .Set("description", g.Title + " from MX vs ATV Unleashed, imported from your own copy")
                .Set("rig", Rig).Set("importVersion", (long)ImportVersion);
            if (enhancer != null) manifest.Set("enhanced", enhancer.Id);
            if (g.slot == "helmet" || g.slot == "goggles") manifest.Set("headBox", rider.headBox.Select(v => (object)(double)v).ToList());
            manifest.Set("gear", piecesJson);
            var text = Encoding.UTF8.GetBytes(AliveImport.Json.Dumps(manifest, 1) + "\n");
            File.WriteAllBytes(Path.Combine(folder, "mod.json"), text);
            res.bytes += text.Length;
        }

        // ------------------------------------------------------------------------------------------ installing
        /// Where the imported gear goes: <content>/UnleashedGear (beside AliveGear and UntamedGear).
        public static string GearRoot(string content) => Path.Combine(content, Folder);
        static string ManifestOf(string content, UnleashedGearModel g) => Path.Combine(GearRoot(content), g.Slug + ".import.json");
        public static bool GearInstalled(string content, UnleashedGearModel g) => File.Exists(Path.Combine(GearRoot(content), g.Slug, "mod.json"));

        /// About how many bytes the gear takes installed (the import screen's size), by the enhancer that will make its textures (its Id;
        /// null: none, the disc's size; EnhancerRank). Measured on whole imports (2026-12-16, ImportVersion 1, tests/unleashed_gear, 279
        /// pieces): per folder its mesh and mod.json, per convertible piece its diffuse map as PNG. At the disc's size (a suit 512 x 256,
        /// a helmet or boots 256 x 256, goggles 128 x 128) 23.6 MB in all; enlarged 4x by the network (UnGearSrEnhancer: its detail
        /// compresses far worse than the disc's DXT blocks, so the maps grow by more than the square) 587 MB (560 MiB): a suit 3.58 MB,
        /// a helmet 1.85, boots 1.78, goggles 0.41; by the classic fallback (smoother, so smaller) 356 MB (339 MiB): 2.17, 1.19, 1.04,
        /// 0.22.
        public static long EstimatedBytes(IEnumerable<UnleashedGearModel> models, string enhanced = null)
        {
            int rank = EnhancerRank(enhanced);
            long total = 0;
            foreach (var g in models)
            {
                int k = g.slot == "jersey" ? 0 : g.slot == "helmet" ? 1 : g.slot == "boots" ? 2 : 3;
                long per = rank == 2 ? new long[] { 3_580_000, 1_850_000, 1_780_000, 412_000 }[k]
                         : rank == 1 ? new long[] { 2_170_000, 1_190_000, 1_040_000, 221_000 }[k]
                         : new long[] { 140_000, 76_000, 68_000, 18_000 }[k];
                total += (g.slot == "jersey" ? 56_000 : g.slot == "goggles" ? 7_000 : 22_000) + per * g.pieces.Count(p => p.problem == null);
            }
            return total;
        }

        /// How good an import's textures are, by the enhancer that made them (mod.json / import.json "enhanced"): 0 none (the disc's size),
        /// 1 the classic fallback (UnGearEnhancerClassic: no network), 2 the network (UnGearSrEnhancer.MethodId: the GPU and the CPU run share
        /// it) or any other enhancer (a later method).
        public static int EnhancerRank(string id) => UnGearEnhancerRank.Of(id);

        /// Where a model of the game stands in the content folder: New (not imported), Update (imported by an older version of this converter,
        /// or its folder is not whole, or - `enhancerId`: what this machine would enhance with now, null: not asked - its textures were made
        /// by a lesser enhancer than that one (EnhancerRank: none < classic < the network), or by another of the same rank), UpToDate.
        /// So an import made without the network (no GPU and no fast CPU then, or the harness) is offered again once the machine can run it;
        /// a network import is never offered again on a machine that can only run the classic fallback.
        public static UnleashedGearState GearState(string content, UnleashedGearModel g, string enhancerId = null)
        {
            string manifest = ManifestOf(content, g);
            if (!File.Exists(manifest) || !GearInstalled(content, g)) return UnleashedGearState.New;
            try
            {
                string text = File.ReadAllText(manifest);
                var m = Regex.Match(text, "\"version\"\\s*:\\s*(\\d+)");
                if (!m.Success || int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) < ImportVersion) return UnleashedGearState.Update;
                if (enhancerId != null)
                {
                    var e = Regex.Match(text, "\"enhanced\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                    string had = e.Success ? e.Groups[1].Value : "", want = AliveImport.Json.Dumps(enhancerId).Trim('"');
                    int rh = EnhancerRank(had), rw = EnhancerRank(enhancerId);
                    if (rh < rw || rh == rw && had != want) return UnleashedGearState.Update;
                }
                return UnleashedGearState.UpToDate;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return UnleashedGearState.Update; }
        }

        /// Converts and installs the gear into <content>/UnleashedGear/<slug> (each staged, then moved in; a folder this converter made before
        /// is replaced, any other is left alone). A failed model leaves nothing behind.
        public static List<UnleashedGearResult> ImportGear(IEnumerable<UnleashedGearModel> models, UnPak pak, string content, Action<string> status,
                                                           IUnGearEnhancer enhancer = null, CancellationToken cancel = default)
        {
            models = models.ToList();
            content = Path.GetFullPath(content);
            string root = GearRoot(content);
            Directory.CreateDirectory(root);
            if (ReflexFs.IsLink(root)) throw new IOException("Would write through a symbolic link: " + root);
            var rider = LoadRider(pak);
            var results = new List<UnleashedGearResult>();
            foreach (var g in models)
            {
                if (cancel.IsCancellationRequested) break;
                status?.Invoke("Converting " + g.Title);
                string stage = Path.Combine(root, ".unl-" + g.Slug), dest = Path.Combine(root, g.Slug), manifest = ManifestOf(content, g);
                UnleashedGearResult res;
                try
                {
                    res = ConvertGear(g, pak, rider, stage, enhancer, cancel);
                    if (res.ok)
                    {
                        if (Directory.Exists(dest))
                        {
                            if (!File.Exists(manifest)) throw new IOException(g.Title + ": " + dest + " exists and was not made by this importer; remove it first");
                            Directory.Delete(dest, true);
                        }
                        Directory.Move(stage, dest);
                        res.folder = dest;
                        var files = Directory.GetFiles(dest, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                            .Select(f => (object)new JObj().Set("path", f.Substring(dest.Length + 1).Replace('\\', '/')).Set("sha256", Sha256File(f))).ToList();
                        var m = new JObj().Set("version", (long)ImportVersion).Set("name", g.Title).Set("slot", g.slot).Set("brand", g.brandKey).Set("pieces", (long)res.pieces);
                        if (enhancer != null) m.Set("enhanced", enhancer.Id);
                        m.Set("imported_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Set("files", files);
                        File.WriteAllText(manifest, AliveImport.Json.Dumps(m, 1) + "\n", new UTF8Encoding(false));
                    }
                }
                catch (OperationCanceledException) { res = new UnleashedGearResult { model = g, error = "Cancelled" }; results.Add(res); break; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UnValueError || e is InvalidDataException) { res = new UnleashedGearResult { model = g, error = e.Message }; }
                finally { try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch (Exception) { } }
                results.Add(res);
            }
            return results;
        }

        static string Sha256File(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create()) using (var f = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }
    }
}
