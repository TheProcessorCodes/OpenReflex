// tests/unleashed_gear: the MX vs ATV Unleashed rider gear converter (Content/UnleashedImport/UnleashedGear*.cs) outside Unity.
//   --data DIR            the game's data folder (holding common.pak) or its install folder (else UNL_DATA)
//   --list                the gear of the game: one line per model (slug, slot, pieces, title) and each piece (texture, name, in the store)
//   --gear all|<slot>|<slug>[,<slug>...]   converts those models into --out/<slug> (default <scratch>/converted)
//   --limit N             at most N models (after the selection)
//   --enhance nearest2    sends every texture through a test enhancer (2 x nearest neighbour, Id "nearest2/1": the contract, not quality)
//   --enhance cpu         ... through the game's texture enhancer on the CPU (UnGearEnhancerCpu: Real-ESRGAN, 4x, the same Id and pixels as
//                         the game's GPU run; the weights: --weights FILE, else UNL_GEAR_WEIGHTS, else the repo's ThirdParty/RealESRGAN copy)
//   --enhance classic     ... through the classic fallback (UnGearEnhancerClassic: bilateral + bicubic, 4x)
//   --out DIR             where the folders go (made; a model's folder is replaced)
//   --install DIR         also installs the selection the game's way (UnleashedGear.ImportGear) into DIR/UnleashedGear (a scratch content
//                         folder, never the game library) and checks each model's state (New before, UpToDate after) and import.json
//   --check               validates every gear folder in --out (what --gear wrote, or an earlier run's): mod.json (fields, rig, importVersion,
//                         enhanced, slots, roles, every file it names), gear.rxmesh read back (counts, parents, node names RxGearRig knows,
//                         rotations, bone indices and weights, normals, no NaN, the slot's bounds, the soles at 0), the name / number plate
//                         (the suit's uv1 over the back only), every PNG decodes at the slot's size; with --gear all also that every
//                         convertible piece is there
// Exit code 0: every check held. Never writes into the game's folder or the game library: only into --out.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UnleashedImport;
using Reflex.Port.Content.UntamedImport;

static class Program
{
    static readonly string[] Slots = { "helmet", "goggles", "jersey", "boots" };
    /// The disc's texture size of each slot (the PNG's size divided by the enhancer's factor).
    static readonly Dictionary<string, (int w, int h)> s_size = new Dictionary<string, (int, int)> { { "jersey", (512, 256) }, { "helmet", (256, 256) }, { "boots", (256, 256) }, { "goggles", (128, 128) } };

    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture; Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        string scratch = T.Arg(args, "scratch", "UNL_SCRATCH", Path.Combine(Path.GetTempPath(), "unleashed-gear"));
        string outDir = Path.GetFullPath(T.Arg(args, "out", null, Path.Combine(scratch, "converted")));
        string data = T.Arg(args, "data", "UNL_DATA");
        string want = T.Arg(args, "gear"), enh = T.Arg(args, "enhance");
        int limit = int.Parse(T.Arg(args, "limit", null, "100000"), CultureInfo.InvariantCulture);
        bool list = T.Flag(args, "list"), check = T.Flag(args, "check");
        if (!list && want == null && !check) { Console.Error.WriteLine("usage: --data DIR [--list] [--gear all|<slot>|<slug>] [--limit N] [--enhance nearest2|cpu|classic] [--out DIR] [--check]"); return 2; }
        IUnGearEnhancer enhancer = null;
        switch (enh)
        {
            case null: break;
            case "nearest2": enhancer = new Nearest2(); break;
            case "classic": enhancer = new UnGearEnhancerClassic(); break;
            case "cpu":
            {
                string weights = T.Arg(args, "weights", "UNL_GEAR_WEIGHTS");
                if (weights == null || !File.Exists(weights)) { Console.Error.WriteLine("--enhance cpu: no weights file (--weights, UNL_GEAR_WEIGHTS): " + weights); return 2; }
                var model = UnGearSrModel.Parse(File.ReadAllBytes(weights));
                enhancer = new UnGearEnhancerCpu(model);
                T.Log($"enhancer: {enhancer.Id} on the CPU ({Environment.ProcessorCount} threads, SIMD vectors {(System.Numerics.Vector.IsHardwareAccelerated ? "accelerated" : "NOT accelerated: slow")}), weights {weights}");
                break;
            }
            default: Console.Error.WriteLine("--enhance: nearest2, cpu or classic"); return 2;
        }
        if (enhancer != null) enhancer = new Timed { inner = enhancer };

        UnPak pak = null; List<UnleashedGearModel> gear = null;
        if (list || want != null)
        {
            if (data == null || !Directory.Exists(data)) { T.Fail("no game data folder (--data, UNL_DATA)"); return T.Result(); }
            pak = UnleashedGear.OpenCommon(data);
            T.Section("the gear of " + data);
            gear = UnleashedGear.FindGear(pak);
        }
        if (list) List(gear);
        int expected = -1; var expectedBySlot = new Dictionary<string, int>();
        if (want != null)
        {
            var pick = gear.Where(m => want == "all" || m.slot == want || want.Split(',').Contains(m.Slug)).Take(limit).ToList();
            T.Check(pick.Count > 0, "--gear " + want + ": no model of the game");
            if (want == "all" && limit >= gear.Count)
            {
                expected = gear.Sum(m => m.pieces.Count(p => p.problem == null));
                foreach (var m in gear) expectedBySlot[m.slot] = (expectedBySlot.TryGetValue(m.slot, out int x) ? x : 0) + m.pieces.Count(p => p.problem == null);
            }
            Convert(pak, pick, outDir, enhancer);
            string install = T.Arg(args, "install");
            if (install != null) Install(pak, pick, Path.GetFullPath(install), enhancer);
        }
        if (check) Check(outDir, expected, expectedBySlot, enhancer);
        pak?.Dispose();
        return T.Result();
    }

    /// The factor an enhancer enlarges by (its Id: the harness's test one 2, the game's 4).
    static int ScaleOf(string id) => id == null ? 1 : id == "nearest2/1" ? 2 : 4;

    /// An enhancer with its time and count (the run's log).
    sealed class Timed : IUnGearEnhancer
    {
        public IUnGearEnhancer inner; public int count; public double seconds;
        public string Id => inner.Id;
        public byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var o = inner.Enhance(rgba, width, height, kind, out outWidth, out outHeight);
            seconds += clock.Elapsed.TotalSeconds; count++;
            return o;
        }
    }

    /// The harness's test enhancer: every pixel four times (2 x 2), the layout and alpha kept.
    sealed class Nearest2 : IUnGearEnhancer
    {
        public string Id => "nearest2/1";
        public byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight)
        {
            outWidth = width * 2; outHeight = height * 2; var o = new byte[outWidth * outHeight * 4];
            for (int y = 0; y < outHeight; y++) for (int x = 0; x < outWidth; x++) Buffer.BlockCopy(rgba, ((y / 2) * width + x / 2) * 4, o, (y * outWidth + x) * 4, 4);
            return o;
        }
    }

    // ------------------------------------------------------------------------------------------ --list
    static void List(List<UnleashedGearModel> gear)
    {
        T.Log(string.Format("{0,-36} {1,-8} {2,6}  {3}", "slug", "slot", "pieces", "title"));
        foreach (var m in gear)
        {
            T.Log(string.Format("{0,-36} {1,-8} {2,6}  {3}", m.Slug, m.slot, m.pieces.Count, m.Title));
            foreach (var p in m.pieces) T.Log("    " + p.Id + " " + p.texture.PadRight(28) + " " + p.name.PadRight(22) + (p.inStore ? "" : " (not in the store)") + (p.problem != null ? "  PROBLEM: " + p.problem : ""));
        }
        foreach (var g in gear.GroupBy(m => m.slot)) T.Log(string.Format("{0}: {1} models, {2} pieces ({3} not in the store)", g.Key, g.Count(), g.Sum(m => m.pieces.Count), g.Sum(m => m.pieces.Count(p => !p.inStore))));
        T.Log("models: " + gear.Count + ", pieces: " + gear.Sum(m => m.pieces.Count) + ", with a problem: " + gear.Sum(m => m.pieces.Count(p => p.problem != null)));
    }

    // ------------------------------------------------------------------------------------------ --gear
    static void Convert(UnPak pak, List<UnleashedGearModel> pick, string outDir, IUnGearEnhancer enhancer)
    {
        Directory.CreateDirectory(outDir);
        bool rigShown = false;
        foreach (var m in pick)
        {
            T.Section("convert " + m.Slug);
            var res = UnleashedGear.ConvertGear(m, pak, Path.Combine(outDir, m.Slug), enhancer);
            T.Report(res.ok, string.Format(CultureInfo.InvariantCulture, "{0}: {1} pieces of {2}, {3} surfaces, {4} vertices, {5} triangles, {6} nodes, {7} maps, {8:0.00} MB, {9:0.0} s{10}",
                m.Slug, res.pieces, m.pieces.Count, res.surfaces, res.vertices, res.triangles, res.nodes, res.maps, res.bytes / 1048576.0, res.seconds, res.ok ? "" : ": " + res.error));
            foreach (var n in res.notes.Where(n => !n.Contains(" -> "))) T.Log("    " + n);
            if (res.ok && !rigShown && res.rig.Count > 0) { rigShown = true; T.Log("    rig:"); foreach (var r in res.rig) T.Log("      " + r); }
        }
        long written = Directory.GetDirectories(outDir).Where(d => pick.Any(m => m.Slug == Path.GetFileName(d))).Sum(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length));
        T.Log("estimated size of the selection: " + (UnleashedGear.EstimatedBytes(pick, enhancer?.Id) / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB, written "
            + (written / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB");
        if (enhancer is Timed t) T.Log(string.Format(CultureInfo.InvariantCulture, "enhancer {0}: {1} textures in {2:0.0} s", t.Id, t.count, t.seconds));
    }

    // ------------------------------------------------------------------------------------------ --install
    static void Install(UnPak pak, List<UnleashedGearModel> pick, string content, IUnGearEnhancer enhancer)
    {
        T.Section("install into " + content);
        string root = UnleashedGear.GearRoot(content);
        Directory.CreateDirectory(root);
        foreach (var m in pick)
        {   // (a fresh start for the models picked: their folder and import.json)
            if (Directory.Exists(Path.Combine(root, m.Slug))) Directory.Delete(Path.Combine(root, m.Slug), true);
            File.Delete(Path.Combine(root, m.Slug + ".import.json"));
            T.Check(UnleashedGear.GearState(content, m) == UnleashedGearState.New, m.Slug + ": not New before the install");
        }
        var res = UnleashedGear.ImportGear(pick, pak, content, null, enhancer);
        foreach (var r in res)
        {
            T.Report(r.ok && r.folder == Path.Combine(root, r.model.Slug), r.model.Slug + ": installed" + (r.ok ? "" : ": " + r.error));
            T.Check(UnleashedGear.GearState(content, r.model, enhancer?.Id) == UnleashedGearState.UpToDate, r.model.Slug + ": not UpToDate after the install");
            T.Check(enhancer == null || UnleashedGear.GearState(content, r.model, "other/1") == UnleashedGearState.Update, r.model.Slug + ": another enhancer is not an Update");
            // (the outdated rule: an import is offered again on a machine whose enhancer ranks higher - none < classic < the network -, never lower)
            T.Check(UnleashedGear.GearState(content, r.model, UnGearEnhancerClassic.MethodId) == (enhancer == null ? UnleashedGearState.Update : UnleashedGearState.UpToDate), r.model.Slug + ": against the classic enhancer");
            T.Check(UnleashedGear.GearState(content, r.model, UnGearSrEnhancer.MethodId) == (enhancer?.Id == UnGearSrEnhancer.MethodId ? UnleashedGearState.UpToDate : UnleashedGearState.Update), r.model.Slug + ": against the network");
            var j = UxJson.Obj(UxJson.ParseUtf8(File.ReadAllBytes(Path.Combine(root, r.model.Slug + ".import.json"))));
            T.Check(j.Get("version") is long v && v == UnleashedGear.ImportVersion && (j.Get("files") as List<object>)?.Count == Directory.GetFiles(r.folder, "*", SearchOption.AllDirectories).Length,
                r.model.Slug + ": import.json");
        }
        T.Check(!Directory.GetDirectories(root, ".unl-*").Any(), root + ": a staging folder was left");
    }

    // ------------------------------------------------------------------------------------------ --check
    static void Check(string outDir, int expected, Dictionary<string, int> expectedBySlot, IUnGearEnhancer enhancer)
    {
        T.Section("check " + outDir);
        var known = new HashSet<string>(UnleashedGear.RigNodeNames(), StringComparer.Ordinal);
        var bySlot = new SortedDictionary<string, int>(StringComparer.Ordinal); int folders = 0, pngs = 0; long bytes = 0;
        foreach (string dir in Directory.GetDirectories(outDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(dir);
            if (name.StartsWith(".", StringComparison.Ordinal) || !File.Exists(Path.Combine(dir, "mod.json"))) continue;
            folders++;
            int before = T.Failures;
            var mesh = CheckFolder(dir, name, known, bySlot, ref pngs, enhancer);
            bytes += Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            T.Report(T.Failures == before, name + (mesh != null ? ": " + mesh : ""));
        }
        T.Check(folders > 0, outDir + ": no gear folder");
        T.Log("pieces per slot: " + string.Join(", ", bySlot.Select(kv => kv.Key + " " + kv.Value)) + "; total " + bySlot.Values.Sum() + " in " + folders + " folders, " + pngs + " maps decoded, "
            + (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB");
        if (expected >= 0)
        {
            T.Report(bySlot.Values.Sum() == expected, "every convertible piece is there: " + bySlot.Values.Sum() + " of " + expected);
            foreach (var kv in expectedBySlot) T.Report(bySlot.TryGetValue(kv.Key, out int got) && got == kv.Value, kv.Key + ": " + (bySlot.TryGetValue(kv.Key, out int g2) ? g2 : 0) + " of " + kv.Value);
        }
    }

    static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    static string CheckFolder(string dir, string name, HashSet<string> known, SortedDictionary<string, int> bySlot, ref int pngs, IUnGearEnhancer enhancer)
    {
        JObj j;
        try { j = UxJson.Obj(UxJson.ParseUtf8(File.ReadAllBytes(Path.Combine(dir, "mod.json")))); }
        catch (Exception e) { T.Fail(name + ": mod.json: " + e.Message); return null; }
        string S(JObj o, string k) => o.Get(k) as string;
        T.Check(S(j, "format") == "reflex-mod", name + ": format " + S(j, "format"));
        T.Check(j.Get("version") is long v1 && v1 == 1, name + ": version");
        T.Check(S(j, "type") == "gear", name + ": type " + S(j, "type"));
        T.Check(S(j, "id") == name && name.StartsWith("unleashed-", StringComparison.Ordinal), name + ": id " + S(j, "id") + " is not the folder's name");
        foreach (string k in new[] { "name", "author", "description" }) T.Check(!string.IsNullOrWhiteSpace(S(j, k)), name + ": no " + k);
        T.Check(S(j, "rig") == UnleashedGear.Rig, name + ": rig " + S(j, "rig"));
        T.Check(j.Get("importVersion") is long iv && iv == UnleashedGear.ImportVersion, name + ": importVersion");
        T.Check(enhancer == null ? j.Get("enhanced") == null : S(j, "enhanced") == enhancer.Id, name + ": enhanced " + S(j, "enhanced"));
        int scale = ScaleOf(S(j, "enhanced"));
        var gear = j.Get("gear") as List<object>;
        if (!T.Check(gear != null && gear.Count > 0, name + ": no gear list")) return null;
        var head = j.Get("headBox") as List<object>;
        if (head != null) T.Check(head.Count == 6 && head.All(x => (x is double || x is long) && Finite(UxJson.Num(x))) && UxJson.Num(head[4]) > UxJson.Num(head[1]), name + ": headBox is not 6 numbers (min, max)");

        var meshes = new Dictionary<string, Mesh>(StringComparer.Ordinal); var maps = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string slot0 = null;
        foreach (var o in gear)
        {
            var p = o as JObj; if (!T.Check(p != null, name + ": a piece is not an object")) continue;
            string id = S(p, "id"), slot = S(p, "slot"), mesh = S(p, "mesh");
            T.Check(!string.IsNullOrEmpty(id) && ids.Add(id), name + ": piece id " + id + " missing or repeated");
            T.Check(!string.IsNullOrWhiteSpace(S(p, "name")) && names.Add(S(p, "name")), name + ": piece " + id + " has no name or the name of another (" + S(p, "name") + ")");
            foreach (string k in new[] { "line", "brand", "source" }) T.Check(!string.IsNullOrWhiteSpace(S(p, k)), name + ": piece " + id + " has no " + k);
            T.Check(p.Get("inStore") is bool, name + ": piece " + id + ": inStore");
            if (!T.Check(Array.IndexOf(Slots, slot) >= 0, name + ": piece " + id + ": slot " + slot + " is not a gear slot")) continue;
            slot0 = slot0 ?? slot; T.Check(slot == slot0, name + ": pieces of two slots");
            T.Check(name.StartsWith("unleashed-" + slot + "-", StringComparison.Ordinal), name + ": a " + slot + " in a folder of another slot");
            T.Check(slot == "jersey" ? p.Get("invertText") is bool b0 && !b0 : p.Get("invertText") == null, name + ": piece " + id + ": invertText");
            bySlot[slot] = (bySlot.TryGetValue(slot, out int c) ? c : 0) + 1;
            T.Check((slot == "helmet" || slot == "goggles") == (head != null), name + ": headBox on a " + slot);
            if (!T.Check(mesh != null && File.Exists(Path.Combine(dir, mesh)), name + ": piece " + id + ": mesh " + mesh + " is not in the folder")) continue;
            if (!meshes.TryGetValue(mesh, out var m)) meshes[mesh] = m = ReadMesh(Path.Combine(dir, mesh), name + "/" + mesh, known, slot);
            var mats = p.Get("materials") as JObj;
            if (!T.Check(mats != null && mats.items.Count > 0, name + ": piece " + id + ": no materials")) continue;
            foreach (var kv in mats.items)
            {
                var e = kv.Value as JObj; if (!T.Check(e != null, name + ": piece " + id + ": material " + kv.Key + " is not an object")) continue;
                string role = S(e, "role");
                T.Check(role == slot, name + ": piece " + id + ": material " + kv.Key + ": role " + role);
                if (m != null) T.Check(m.materials.Contains(kv.Key), name + ": piece " + id + ": material " + kv.Key + " is not one of the mesh's");
                T.Check(e.Get("diffuse") is string && e.Get("sfx") is string && e.Get("normal") == null, name + ": piece " + id + ": " + kv.Key + ": a diffuse and an sfx map, no normal map");
                foreach (string f in new[] { "diffuse", "sfx" })
                    if (e.Get(f) is string file && T.Check(File.Exists(Path.Combine(dir, file)), name + ": piece " + id + ": " + kv.Key + "." + f + " " + file + " is not in the folder"))
                        maps[file] = f == "diffuse" ? slot : "sfx";
                bool plate = e.Get("plate") is bool pb && pb;
                T.Check(plate == (slot == "jersey"), name + ": piece " + id + ": material " + kv.Key + ": \"plate\" " + plate);
                if (plate && m != null) T.Check(m.uv1, name + ": piece " + id + ": the suit's surface has no uv1");
                T.Check(e.Get("alphaTest") == null && e.Get("alphaBlend") == null, name + ": piece " + id + ": " + kv.Key + " is not opaque");
            }
            if (m != null) foreach (string mm in m.materials) T.Check(mats.Has(mm), name + ": piece " + id + ": the mesh's material " + mm + " has no entry");
        }
        // every PNG of the folder decodes at its slot's size (x the enhancer's), opaque; nothing in maps/ is left unreferenced
        foreach (var kv in maps.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            string err = PngCheck(Path.Combine(dir, kv.Key), out int w, out int h, out bool opaque);
            if (!T.Check(err == null, name + ": " + kv.Key + ": " + err)) continue;
            pngs++;
            if (kv.Value == "sfx") T.Check(w == 8 && h == 8, name + ": " + kv.Key + ": " + w + " x " + h);
            // (one texture of the disc is smaller than its slot's: BlackFlys_Goggles_02, the rider model's own, 128 x 64 in the same layout)
            else T.Check((w == s_size[kv.Value].w * scale && h == s_size[kv.Value].h * scale || kv.Value == "goggles" && w == 128 * scale && h == 64 * scale) && opaque, name + ": " + kv.Key + ": " + w + " x " + h + (opaque ? "" : ", not opaque") + ", want " + s_size[kv.Value].w * scale + " x " + s_size[kv.Value].h * scale);
        }
        string mapsDir = Path.Combine(dir, "maps");
        if (Directory.Exists(mapsDir))
            foreach (string f in Directory.GetFiles(mapsDir)) T.Check(maps.ContainsKey("maps/" + Path.GetFileName(f)), name + ": maps/" + Path.GetFileName(f) + " is named by no piece");
        return string.Join("; ", meshes.Values.Where(x => x != null).Select(x => x.Summary)) + ", " + gear.Count + " pieces, " + maps.Count + " maps";
    }

    // ------------------------------------------------------------------------------------------ .rxmesh read back
    sealed class Mesh { public List<string> materials = new List<string>(); public bool uv1; public string Summary; }

    static Mesh ReadMesh(string path, string what, HashSet<string> known, string slot)
    {
        try
        {
            var d = File.ReadAllBytes(path); var r = new BinaryReader(new MemoryStream(d), Encoding.UTF8);
            string Str() { int n = r.ReadUInt16(); return Encoding.UTF8.GetString(r.ReadBytes(n)); }
            if (!T.Check(Encoding.ASCII.GetString(r.ReadBytes(4)) == "RXMS" && r.ReadInt32() == 1, what + ": not an RXMS v1 file")) return null;
            r.ReadInt32();
            int nn = r.ReadInt32(); T.Check(nn == known.Count, what + ": " + nn + " nodes, want " + known.Count);
            var names = new string[nn]; var world = new double[nn][];
            for (int i = 0; i < nn; i++)
            {
                names[i] = Str(); int par = r.ReadInt32(); world[i] = new double[16]; for (int k = 0; k < 16; k++) world[i][k] = r.ReadSingle();
                T.Check(par >= -1 && par < i && (par >= 0) == (i > 0), what + ": node " + names[i] + "'s parent " + par);
                T.Check(known.Contains(names[i]), what + ": node " + names[i] + " is not one of the rig's");
                T.Check(world[i].All(Finite) && world[i][12] == 0 && world[i][13] == 0 && world[i][14] == 0 && world[i][15] == 1, what + ": node " + names[i] + "'s matrix");
                double[] w = world[i];
                double det = w[0] * (w[5] * w[10] - w[6] * w[9]) - w[1] * (w[4] * w[10] - w[6] * w[8]) + w[2] * (w[4] * w[9] - w[5] * w[8]);
                T.Check(Math.Abs(det - 1) < 1e-4, what + ": node " + names[i] + "'s rotation has determinant " + det.ToString("0.000000"));
                // (the feet carry Reflex's foot frame: their X (column 0) along the foot, forward and pitched down, their Y (column 1) to -x)
                if (names[i].EndsWith("Foot", StringComparison.Ordinal)) T.Check(w[1] < -0.99 && w[4] < -0.1 && w[8] > 0.9, what + ": " + names[i] + " is not in Reflex's foot frame");
                else T.Check(w[0] == 1 && w[5] == 1 && w[10] == 1, what + ": " + names[i] + " is turned");
            }
            T.Check(names.Distinct().Count() == nn, what + ": a node name twice");
            var m = new Mesh(); int nm = r.ReadInt32(); for (int i = 0; i < nm; i++) m.materials.Add(Str());
            int ns = r.ReadInt32(); T.Check(ns == 1 && nm == 1, what + ": " + ns + " surfaces, " + nm + " materials (one each)");
            int verts = 0, tris = 0; double[] lo = { 1e9, 1e9, 1e9 }, hi = { -1e9, -1e9, -1e9 };
            for (int s = 0; s < ns; s++)
            {
                int mi = r.ReadInt32(), node = r.ReadInt32(), fl = r.ReadInt32(), nv = r.ReadInt32(), ni = r.ReadInt32();
                string sw = what + " surface " + s;
                T.Check(mi >= 0 && mi < nm, sw + ": material " + mi); T.Check(node >= 0 && node < nn, sw + ": node " + node);
                T.Check(nv > 0 && ni > 0 && ni % 3 == 0, sw + ": " + nv + " vertices, " + ni + " indices");
                var pos = new float[3 * nv]; for (int i = 0; i < pos.Length; i++) pos[i] = r.ReadSingle();
                var nrm = new float[3 * nv]; for (int i = 0; i < nrm.Length; i++) nrm[i] = r.ReadSingle();
                var uv = new float[2 * nv]; for (int i = 0; i < uv.Length; i++) uv[i] = r.ReadSingle();
                float[] uv1 = null;
                if ((fl & 2) != 0) { uv1 = new float[2 * nv]; for (int i = 0; i < uv1.Length; i++) uv1[i] = r.ReadSingle(); m.uv1 = true; }
                T.Check((uv1 != null) == (slot == "jersey"), sw + ": uv1 " + (uv1 != null) + " on a " + slot);
                bool skin = (fl & 1) != 0; int bad = 0, badW = 0;
                T.Check(skin == (slot == "jersey" || slot == "boots"), sw + ": skinned " + skin + " on a " + slot);
                if (skin)
                {
                    T.Check(names[node] == "MXRider_Root", sw + ": a skinned surface on " + names[node]);
                    var bi = r.ReadBytes(4 * nv); var bw = new float[4 * nv]; for (int i = 0; i < bw.Length; i++) bw[i] = r.ReadSingle();
                    var used = new HashSet<string>();
                    for (int i = 0; i < nv; i++)
                    {
                        double sum = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float w = bw[4 * i + k]; byte b = bi[4 * i + k];
                            if (!Finite(w) || w < 0) badW++;
                            if (w > 0) { sum += w; if (b >= nn) bad++; else used.Add(names[b]); } else if (b != 255) bad++;
                        }
                        if (Math.Abs(sum - 1) > 1e-3) badW++;
                    }
                    T.Check(bad == 0, sw + ": " + bad + " bone indices out of range");
                    T.Check(badW == 0, sw + ": " + badW + " vertices whose weights do not sum to 1");
                    // (the suit leaves its gloves and the neck's skin out: nothing on the wrists or the head)
                    T.Check(!used.Any(u => u.Contains("Wrist") || u.Contains("Head") || u == "Helmet" || u == "Goggles"), sw + ": vertices on " + string.Join(", ", used.Where(u => u.Contains("Wrist") || u.Contains("Head"))));
                    if (slot == "boots") T.Check(used.All(u => u.Contains("Leg") || u.Contains("Foot")), sw + ": boots on " + string.Join(", ", used));
                }
                else T.Check(names[node] == (slot == "helmet" ? "Helmet" : "Goggles"), sw + ": a rigid " + slot + " on " + names[node]);
                var idx = new int[ni]; for (int i = 0; i < ni; i++) idx[i] = r.ReadInt32();
                T.Check(idx.All(k => k >= 0 && k < nv), sw + ": a triangle index out of range");
                int degenerate = 0; for (int t = 0; t + 2 < ni; t += 3) if (idx[t] == idx[t + 1] || idx[t + 1] == idx[t + 2] || idx[t] == idx[t + 2]) degenerate++;
                T.Check(degenerate == 0, sw + ": " + degenerate + " degenerate triangles");
                int nanP = pos.Count(x => !Finite(x)) + uv.Count(x => !Finite(x)) + (uv1?.Count(x => !Finite(x)) ?? 0), badN = 0;
                for (int i = 0; i < nv; i++) { double l = Math.Sqrt(nrm[3 * i] * nrm[3 * i] + nrm[3 * i + 1] * nrm[3 * i + 1] + nrm[3 * i + 2] * nrm[3 * i + 2]); if (!(Math.Abs(l - 1) < 0.01)) badN++; }
                T.Check(nanP == 0, sw + ": " + nanP + " positions / UVs not a number");
                T.Check(badN == 0, sw + ": " + badN + " normals not unit");
                // the triangles wind with their normals (cross(b - a, c - a) . n > 0, as Untamed's gear)
                int with = 0, against = 0;
                for (int t = 0; t + 2 < ni; t += 3)
                {
                    int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                    double ux = pos[3 * b] - pos[3 * a], uy = pos[3 * b + 1] - pos[3 * a + 1], uz = pos[3 * b + 2] - pos[3 * a + 2];
                    double vx = pos[3 * c] - pos[3 * a], vy = pos[3 * c + 1] - pos[3 * a + 1], vz = pos[3 * c + 2] - pos[3 * a + 2];
                    double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                    double dn = cx * (nrm[3 * a] + nrm[3 * b] + nrm[3 * c]) + cy * (nrm[3 * a + 1] + nrm[3 * b + 1] + nrm[3 * c + 1]) + cz * (nrm[3 * a + 2] + nrm[3 * b + 2] + nrm[3 * c + 2]);
                    if (dn > 0) with++; else if (dn < 0) against++;
                }
                T.Check(with > 20 * Math.Max(1, against), sw + ": " + with + " triangles wind with their normals, " + against + " against");
                // the name / number plate (uv1, v as written: 1 - the plate's v): inside the 0 .. 1 square only on the back (normals to -z)
                if (uv1 != null)
                {
                    int onBack = 0, onFront = 0;
                    for (int i = 0; i < nv; i++)
                    {
                        bool inside = uv1[2 * i] >= 0 && uv1[2 * i] <= 1 && uv1[2 * i + 1] >= 0 && uv1[2 * i + 1] <= 1;
                        if (!inside) continue;
                        if (nrm[3 * i + 2] < 0) onBack++; else onFront++;
                    }
                    T.Check(onBack >= 10 && onFront == 0, sw + ": the plate's square holds " + onBack + " back and " + onFront + " front vertices");
                }
                // bounds in the rig's rest space (a rigid surface through its node)
                var W = world[node];
                for (int i = 0; i < nv; i++)
                {
                    double x = pos[3 * i], y = pos[3 * i + 1], z = pos[3 * i + 2];
                    double[] q = skin ? new[] { x, y, z } : new[] { W[0] * x + W[1] * y + W[2] * z + W[3], W[4] * x + W[5] * y + W[6] * z + W[7], W[8] * x + W[9] * y + W[10] * z + W[11] };
                    for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], q[k]); hi[k] = Math.Max(hi[k], q[k]); }
                }
                verts += nv; tris += ni / 3;
            }
            T.Check(r.BaseStream.Position == d.Length, what + ": " + (d.Length - r.BaseStream.Position) + " bytes after the surfaces");
            // the slot's bounds (feet, the rig's T pose: Y up, the rider facing +Z, the soles at 0)
            (double y0, double y1, double x) want = slot == "boots" ? (0.0, 1.5, 0.8) : slot == "jersey" ? (0.9, 5.35, 3.2) : slot == "helmet" ? (5.0, 6.4, 0.5) : (5.4, 6.0, 0.5);
            T.Check(lo[1] >= want.y0 - 1e-4 && hi[1] <= want.y1 && Math.Max(-lo[0], hi[0]) <= want.x && Math.Abs(lo[0] + hi[0]) < 0.05 && lo[2] > -0.8 && hi[2] < 0.9,
                string.Format(CultureInfo.InvariantCulture, "{0}: bounds ({1:0.00}, {2:0.00}, {3:0.00}) .. ({4:0.00}, {5:0.00}, {6:0.00}) are not a {7}'s", what, lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], slot));
            if (slot == "boots") T.Check(Math.Abs(lo[1]) < 1e-4, what + ": the soles at y " + lo[1].ToString("0.0000"));
            m.Summary = string.Format(CultureInfo.InvariantCulture, "{0} nodes, {1} vertices, {2} triangles, ({3:0.00}, {4:0.00}, {5:0.00}) .. ({6:0.00}, {7:0.00}, {8:0.00})", nn, verts, tris, lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]);
            return m;
        }
        catch (Exception e) when (e is EndOfStreamException || e is IOException) { T.Fail(what + ": " + e.Message); return null; }
    }

    // ------------------------------------------------------------------------------------------ PNG decode
    /// Decodes a PNG (chunks, CRCs, zlib, the five row filters); null: fine, else what is wrong. opaque: every alpha 255 (or no alpha).
    static string PngCheck(string path, out int w, out int h, out bool opaque)
    {
        w = h = 0; opaque = true;
        var d = File.ReadAllBytes(path);
        byte[] sig = { 137, 80, 78, 71, 13, 10, 26, 10 };
        if (d.Length < 33 || !d.Take(8).SequenceEqual(sig)) return "not a PNG";
        int p = 8, depth = 0, colour = 0; var idat = new MemoryStream(); bool end = false;
        uint U(int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        while (p + 12 <= d.Length && !end)
        {
            int len = (int)U(p); string type = Encoding.ASCII.GetString(d, p + 4, 4);
            if (len < 0 || p + 12 + len > d.Length) return "a chunk runs past the end";
            if (Crc(d, p + 4, len + 4) != U(p + 8 + len)) return "bad CRC in " + type;
            if (type == "IHDR") { w = (int)U(p + 8); h = (int)U(p + 12); depth = d[p + 16]; colour = d[p + 17]; if (d[p + 20] != 0) return "interlaced"; }
            else if (type == "IDAT") idat.Write(d, p + 8, len);
            else if (type == "IEND") end = true;
            p += 12 + len;
        }
        if (!end) return "no IEND";
        if (depth != 8 || (colour != 2 && colour != 6)) return "colour type " + colour + " depth " + depth;
        if (w < 1 || h < 1 || w > 8192 || h > 8192) return "size " + w + " x " + h;
        int bpp = colour == 6 ? 4 : 3, stride = w * bpp;
        byte[] raw;
        try { idat.Position = 0; using (var z = new ZLibStream(idat, CompressionMode.Decompress)) using (var o = new MemoryStream()) { z.CopyTo(o); raw = o.ToArray(); } }
        catch (InvalidDataException e) { return "zlib: " + e.Message; }
        if (raw.Length != h * (stride + 1)) return "pixel data is " + raw.Length + " bytes, want " + h * (stride + 1);
        var prev = new byte[stride]; var cur = new byte[stride];
        for (int y = 0; y < h; y++)
        {
            int f = raw[y * (stride + 1)]; if (f > 4) return "row " + y + ": filter " + f;
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bpp ? cur[x - bpp] : 0, b = prev[x], c = x >= bpp ? prev[x - bpp] : 0, v = raw[y * (stride + 1) + 1 + x];
                int pr = f == 0 ? 0 : f == 1 ? a : f == 2 ? b : f == 3 ? (a + b) / 2 : Paeth(a, b, c);
                cur[x] = (byte)(v + pr);
                if (bpp == 4 && x % 4 == 3 && cur[x] != 255) opaque = false;
            }
            var t = prev; prev = cur; cur = t;
        }
        return null;
    }
    static int Paeth(int a, int b, int c) { int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c); return pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
    static uint[] s_crc;
    static uint Crc(byte[] d, int at, int n)
    {
        if (s_crc == null) { s_crc = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; s_crc[i] = c; } }
        uint x = 0xffffffffu; for (int i = at; i < at + n; i++) x = s_crc[(x ^ d[i]) & 0xff] ^ (x >> 8);
        return x ^ 0xffffffffu;
    }
}

/// The harness's small check helper (tests/untamed_convert's UxTest names Untamed's types, so this list has its own): checks, sections,
/// the result line and exit code.
static class T
{
    public static int Failures, Passes;
    public static void Log(string s) => Console.WriteLine(s);
    public static void Section(string s) => Console.WriteLine("== " + s);
    public static void Fail(string s) { Failures++; Console.WriteLine("FAIL " + s); }
    public static bool Check(bool ok, string what) { if (ok) Passes++; else Fail(what); return ok; }
    public static void Report(bool ok, string what) { if (ok) { Passes++; Console.WriteLine("ok   " + what); } else Fail(what); }
    public static int Result() { Console.WriteLine("unleashed_gear: " + (Failures == 0 ? "PASS" : "FAIL") + " (" + Passes + " checks held, " + Failures + " failed)"); return Failures == 0 ? 0 : 1; }
    public static string Arg(string[] a, string name, string env = null, string def = null)
    {
        for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "--" + name) return a[i + 1];
        string e = env != null ? Environment.GetEnvironmentVariable(env) : null;
        return string.IsNullOrEmpty(e) ? def : e;
    }
    public static bool Flag(string[] a, string name) => a.Contains("--" + name);
}
