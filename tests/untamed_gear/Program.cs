// tests/untamed_gear: the MX vs ATV Untamed rider gear importer (Content/UntamedImport/UntamedGear*.cs) outside Unity.
//   --disc DIR|ISO        the disc (else UX_DISC_FOLDER / UX_DISC_ISO)
//   --list                the gear of the disc: one line per model (slug, slot, pieces, title, problems) and the models no row names
//   --gear all|<slot>|<slug>[,<slug>...]   converts those models into --out/<slug> (default <scratch>/converted)
//   --limit N             at most N models (after the selection)
//   --enhance cpu|classic|nearest2   every diffuse through a texture enhancer (UntamedGear.Materials.cs "the enhancement"): cpu the game's
//                         network on the CPU (UnGearEnhancerCpu: Real-ESRGAN 4x, the GPU's Id and pixels; weights: --weights or
//                         UNL_GEAR_WEIGHTS, run.sh sets the shipped copy), classic the fallback (UnGearEnhancerClassic, 4x), nearest2 a test
//                         one (2 x nearest neighbour: the contract and an enhancer that enlarges less than the net factor)
//   --install DIR         also installs the models into DIR/UntamedGear (ImportGear) and checks their state against the enhancers' Ids and
//                         an older import (version 2: an update)
//   --ref DIR             (with --check) an earlier run's output without an enhancer: every diffuse must be its size times the net factor
//                         of its slot's cap (4, 2 or 1; at most the enhancer's), every normal and SFX map its size
//   --out DIR             where the folders go (made; a model's folder is replaced)
//   --check               validates every gear folder in --out (what --gear wrote, or an earlier run's): mod.json (fields, slots, roles,
//                         every file it names), gear.rxmesh read back (counts, parents, bone indices and weights, no NaN, sane bounds,
//                         node names RxGearRig knows), every PNG decodes; with --gear all also that every convertible piece is there;
//                         "enhanced" is the enhancer's Id (none without one); with an enhancer no diffuse is above its slot's cap unless
//                         the disc's was (--ref); a cut-out material's diffuse has alpha, every other is opaque
// Exit code 0: every check held (UxTest.Result).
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
using Reflex.Port.Content.UntamedImport.Tests;

static class Program
{
    static readonly string[] Slots = { "helmet", "goggles", "jersey", "boots", "chest_protector", "neck_brace" };
    static readonly string[] Roles = { "jersey", "helmet", "boots", "goggles", "lens", "strap", "neck_brace", "chest_protector", "number_plate" };

    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture; Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        string scratch = UxTest.Arg(args, "scratch", "UX_SCRATCH", Path.Combine(Path.GetTempPath(), "untamed-gear"));
        string outDir = Path.GetFullPath(UxTest.Arg(args, "out", null, Path.Combine(scratch, "converted")));
        string discPath = UxTest.Arg(args, "disc", "UX_DISC_FOLDER") ?? UxTest.Arg(args, "iso", "UX_DISC_ISO");
        string want = UxTest.Arg(args, "gear");
        int limit = int.Parse(UxTest.Arg(args, "limit", null, "100000"), CultureInfo.InvariantCulture);
        bool list = UxTest.Flag(args, "list"), check = UxTest.Flag(args, "check");
        if (!list && want == null && !check) { Console.Error.WriteLine("usage: --disc DIR [--list] [--gear all|<slot>|<slug>] [--limit N] [--enhance cpu|classic|nearest2] [--install DIR] [--out DIR] [--check [--ref DIR]]"); return 2; }
        IUnGearEnhancer enhancer = null;
        switch (UxTest.Arg(args, "enhance"))
        {
            case null: break;
            case "nearest2": enhancer = new Nearest2(); break;
            case "classic": enhancer = new UnGearEnhancerClassic(); break;
            case "cpu":
            {
                string weights = UxTest.Arg(args, "weights", "UNL_GEAR_WEIGHTS");
                if (weights == null || !File.Exists(weights)) { Console.Error.WriteLine("--enhance cpu: no weights file (--weights, UNL_GEAR_WEIGHTS): " + weights); return 2; }
                enhancer = new UnGearEnhancerCpu(UnGearSrModel.Parse(File.ReadAllBytes(weights)));
                UxTest.Log($"enhancer: {enhancer.Id} on the CPU ({Environment.ProcessorCount} threads, SIMD vectors {(System.Numerics.Vector.IsHardwareAccelerated ? "accelerated" : "NOT accelerated: slow")}), weights {weights}");
                break;
            }
            default: Console.Error.WriteLine("--enhance: cpu, classic or nearest2"); return 2;
        }
        if (enhancer != null) enhancer = new Timed { inner = enhancer };
        string refDir = UxTest.Arg(args, "ref");

        UxDisc disc = null; List<UntamedGearModel> gear = null;
        if (list || want != null)
        {
            if (discPath == null || !(Directory.Exists(discPath) || File.Exists(discPath))) { UxTest.Skip("no disc (--disc, UX_DISC_FOLDER, UX_DISC_ISO)"); return UxTest.Result("untamed_gear"); }
            disc = UxDisc.Open(discPath);
            UxTest.Section("the gear of " + discPath);
            gear = UntamedGear.FindGear(disc);
        }
        if (list) List(disc, gear);
        int expected = -1; var expectedBySlot = new Dictionary<string, int>();
        if (want != null)
        {
            var pick = gear.Where(m => want == "all" || m.slot == want || want.Split(',').Contains(m.Slug)).Take(limit).ToList();
            UxTest.Check(pick.Count > 0, "--gear " + want + ": no model of the disc");
            if (want == "all" && limit >= gear.Count)
            {
                expected = gear.Sum(m => m.pieces.Count(p => !p.hidden && p.problem == null));
                foreach (var m in gear) expectedBySlot[m.slot] = (expectedBySlot.TryGetValue(m.slot, out int x) ? x : 0) + m.pieces.Count(p => !p.hidden && p.problem == null);
            }
            Convert(disc, gear, pick, outDir, enhancer);
            string install = UxTest.Arg(args, "install");
            if (install != null) Install(disc, gear, pick, Path.GetFullPath(install), enhancer);
        }
        if (check) Check(outDir, expected, expectedBySlot, enhancer, refDir != null ? Path.GetFullPath(refDir) : null);
        disc?.Dispose();
        return UxTest.Result("untamed_gear");
    }

    /// The factor an enhancer enlarges by (its Id: the harness's test one 2, the game's 4).
    static int ScaleOf(string id) => id == null ? 1 : id == "nearest2/1" ? 2 : 4;

    /// An enhancer with its time and count (the run's log).
    sealed class Timed : IUnGearEnhancer
    {
        public IUnGearEnhancer inner; public int count; public double seconds; public long pixels;
        public string Id => inner.Id;
        public byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var o = inner.Enhance(rgba, width, height, kind, out outWidth, out outHeight);
            seconds += clock.Elapsed.TotalSeconds; count++; pixels += (long)width * height;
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
    static void List(UxDisc disc, List<UntamedGearModel> gear)
    {
        UxTest.Log(string.Format("{0,-44} {1,-16} {2,6}  {3}", "slug", "slot", "pieces", "title  [model package]"));
        foreach (var m in gear)
        {
            UxTest.Log(string.Format("{0,-44} {1,-16} {2,6}  {3}  [{4}/{5}]", m.Slug, m.slot, m.pieces.Count, m.Title, m.modelDb, m.model));
            foreach (var p in m.pieces.Where(p => p.hidden || p.problem != null)) UxTest.Log("    piece " + p.gearId + " " + p.name + ": " + (p.hidden ? "hidden " : "") + (p.problem ?? ""));
        }
        foreach (var g in gear.GroupBy(m => m.slot)) UxTest.Log(string.Format("{0}: {1} models, {2} pieces", g.Key, g.Count(), g.Sum(m => m.pieces.Count)));
        UxTest.Log("models: " + gear.Count + ", pieces: " + gear.Sum(m => m.pieces.Count));
        UxTest.Log("not named by any RiderGear row (not imported): " + string.Join(", ", UntamedGear.UnreferencedModels(disc, gear)));
    }

    // ------------------------------------------------------------------------------------------ --gear
    static void Convert(UxDisc disc, List<UntamedGearModel> all, List<UntamedGearModel> pick, string outDir, IUnGearEnhancer enhancer)
    {
        Directory.CreateDirectory(outDir);
        bool rigShown = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var bySlot = new SortedDictionary<string, (int pieces, long bytes)>(StringComparer.Ordinal);
        foreach (var m in pick)
        {
            UxTest.Section("convert " + m.Slug);
            var res = UntamedGear.ConvertGear(m, disc, Path.Combine(outDir, m.Slug), default, all, enhancer);
            if (res.ok) { bySlot.TryGetValue(m.slot, out var s); bySlot[m.slot] = (s.pieces + res.pieces, s.bytes + res.bytes); }
            UxTest.Report(res.ok, string.Format(CultureInfo.InvariantCulture, "{0}: {1} pieces of {2}, {3} surfaces, {4} vertices, {5} triangles, {6} nodes, {7} maps, {8:0.0} MB, {9:0.0} s{10}",
                m.Slug, res.pieces, m.pieces.Count, res.surfaces, res.vertices, res.triangles, res.nodes, res.maps, res.bytes / 1048576.0, res.seconds, res.ok ? "" : ": " + res.error));
            foreach (var n in res.notes) UxTest.Log("    " + n);
            if (res.ok && !rigShown && res.rig.Count > 0 && m.slot == "jersey") { rigShown = true; UxTest.Log("    rig:"); foreach (var r in res.rig) UxTest.Log("      " + r); }
        }
        // the size per slot (UntamedGear.EstimatedBytes' numbers) and the estimate
        foreach (var kv in bySlot) UxTest.Log(string.Format(CultureInfo.InvariantCulture, "slot {0}: {1} pieces, {2:0.0} MB, {3:0} bytes a piece", kv.Key, kv.Value.pieces, kv.Value.bytes / 1048576.0, kv.Value.bytes / (double)Math.Max(1, kv.Value.pieces)));
        UxTest.Log(string.Format(CultureInfo.InvariantCulture, "written {0:0.0} MB in {1:0.0} s; estimated {2:0.0} MB", bySlot.Values.Sum(v => v.bytes) / 1048576.0, clock.Elapsed.TotalSeconds,
            UntamedGear.EstimatedBytes(pick, enhancer?.Id) / 1048576.0));
        if (enhancer is Timed t) UxTest.Log(string.Format(CultureInfo.InvariantCulture, "enhancer {0}: {1} textures ({2:0.0} million source pixels) in {3:0.0} s", t.Id, t.count, t.pixels / 1e6, t.seconds));
    }

    // ------------------------------------------------------------------------------------------ --install
    static void Install(UxDisc disc, List<UntamedGearModel> all, List<UntamedGearModel> pick, string content, IUnGearEnhancer enhancer)
    {
        UxTest.Section("install into " + content);
        string root = UntamedGear.GearRoot(content);
        Directory.CreateDirectory(root);
        foreach (var m in pick)
        {   // (a fresh start for the models picked: their folder and import.json)
            if (Directory.Exists(Path.Combine(root, m.Slug))) Directory.Delete(Path.Combine(root, m.Slug), true);
            File.Delete(Path.Combine(root, m.Slug + ".import.json"));
            UxTest.Check(UntamedGear.GearState(content, m) == UntamedGearState.New, m.Slug + ": not New before the install");
        }
        var res = UntamedGear.ImportGear(pick, disc, content, null, default, all, enhancer);
        foreach (var r in res)
        {
            string manifest = Path.Combine(root, r.model.Slug + ".import.json");
            UxTest.Report(r.ok && r.folder == Path.Combine(root, r.model.Slug), r.model.Slug + ": installed" + (r.ok ? "" : ": " + r.error));
            if (!r.ok) continue;
            UxTest.Check(UntamedGear.GearState(content, r.model, enhancer?.Id) == UntamedGearState.UpToDate, r.model.Slug + ": not UpToDate after the install");
            UxTest.Check(enhancer == null || UntamedGear.GearState(content, r.model, "other/1") == UntamedGearState.Update, r.model.Slug + ": another enhancer is not an Update");
            // (the outdated rule: an import is offered again on a machine whose enhancer ranks higher - none < classic < the network -, never lower)
            UxTest.Check(UntamedGear.GearState(content, r.model, UnGearEnhancerClassic.MethodId) == (enhancer == null ? UntamedGearState.Update : UntamedGearState.UpToDate), r.model.Slug + ": against the classic enhancer");
            UxTest.Check(UntamedGear.GearState(content, r.model, UnGearSrEnhancer.MethodId) == (enhancer?.Id == UnGearSrEnhancer.MethodId ? UntamedGearState.UpToDate : UntamedGearState.Update), r.model.Slug + ": against the network");
            var j = UxJson.Obj(UxJson.ParseUtf8(File.ReadAllBytes(manifest)));
            UxTest.Check(j.Get("version") is long v && v == UntamedGear.ImportVersion && (j.Get("files") as List<object>)?.Count == Directory.GetFiles(r.folder, "*", SearchOption.AllDirectories).Length,
                r.model.Slug + ": import.json");
            UxTest.Check(enhancer == null ? j.Get("enhanced") == null : j.Get("enhanced") as string == enhancer.Id, r.model.Slug + ": import.json enhanced " + j.Get("enhanced"));
            // an import of version 2 (before the enhancement) is an update, with or without an enhancer now
            string text = File.ReadAllText(manifest);
            File.WriteAllText(manifest, text.Replace("\"version\": " + UntamedGear.ImportVersion, "\"version\": 2"));
            UxTest.Check(UntamedGear.GearState(content, r.model) == UntamedGearState.Update && UntamedGear.GearState(content, r.model, UnGearEnhancerClassic.MethodId) == UntamedGearState.Update,
                r.model.Slug + ": a version 2 import is not an Update");
            File.WriteAllText(manifest, text);
        }
        UxTest.Check(!Directory.GetDirectories(root, ".ug-*").Any(), root + ": a staging folder was left");
    }

    // ------------------------------------------------------------------------------------------ --check
    static void Check(string outDir, int expected, Dictionary<string, int> expectedBySlot, IUnGearEnhancer enhancer, string refDir)
    {
        UxTest.Section("check " + outDir + (refDir != null ? " against " + refDir : ""));
        var known = new HashSet<string>(UntamedGear.RigNodeNames(), StringComparer.Ordinal);
        var bySlot = new SortedDictionary<string, int>(StringComparer.Ordinal); int folders = 0, pngs = 0;
        foreach (string dir in Directory.GetDirectories(outDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(dir);
            if (name.StartsWith(".", StringComparison.Ordinal) || !File.Exists(Path.Combine(dir, "mod.json"))) continue;
            folders++;
            int before = UxTest.Failures;
            var mesh = CheckFolder(dir, name, known, bySlot, ref pngs, enhancer, refDir != null ? Path.Combine(refDir, name) : null);
            UxTest.Report(UxTest.Failures == before, name + (mesh != null ? ": " + mesh : ""));
        }
        UxTest.Check(folders > 0, outDir + ": no gear folder");
        UxTest.Log("pieces per slot: " + string.Join(", ", bySlot.Select(kv => kv.Key + " " + kv.Value)) + "; total " + bySlot.Values.Sum() + " in " + folders + " folders, " + pngs + " maps decoded");
        if (expected >= 0)
        {
            UxTest.Report(bySlot.Values.Sum() == expected, "every convertible piece is there: " + bySlot.Values.Sum() + " of " + expected);
            foreach (var kv in expectedBySlot) UxTest.Report(bySlot.TryGetValue(kv.Key, out int got) && got == kv.Value, kv.Key + ": " + (bySlot.TryGetValue(kv.Key, out int g2) ? g2 : 0) + " of " + kv.Value);
        }
    }

    static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    static string CheckFolder(string dir, string name, HashSet<string> known, SortedDictionary<string, int> bySlot, ref int pngs, IUnGearEnhancer enhancer, string refFolder)
    {
        JObj j;
        try { j = UxJson.Obj(UxJson.ParseUtf8(File.ReadAllBytes(Path.Combine(dir, "mod.json")))); }
        catch (Exception e) { UxTest.Fail(name + ": mod.json: " + e.Message); return null; }
        string S(JObj o, string k) => o.Get(k) as string;
        UxTest.Check(S(j, "format") == "reflex-mod", name + ": format " + S(j, "format"));
        UxTest.Check(j.Get("version") is long v1 && v1 == 1, name + ": version");
        UxTest.Check(S(j, "type") == "gear", name + ": type " + S(j, "type"));
        UxTest.Check(S(j, "id") == name, name + ": id " + S(j, "id") + " is not the folder's name");
        foreach (string k in new[] { "name", "author", "description" }) UxTest.Check(!string.IsNullOrWhiteSpace(S(j, k)), name + ": no " + k);
        UxTest.Check(S(j, "rig") == UntamedGear.Rig, name + ": rig " + S(j, "rig"));
        UxTest.Check(enhancer == null ? j.Get("enhanced") == null : S(j, "enhanced") == enhancer.Id, name + ": enhanced " + S(j, "enhanced"));
        int scale = ScaleOf(S(j, "enhanced"));
        // the maps by what they are (a diffuse of a cut-out or not, a normal or SFX map) for the sizes and alpha
        var diffuse = new Dictionary<string, bool>(StringComparer.Ordinal); var other = new HashSet<string>(StringComparer.Ordinal);
        var gear = j.Get("gear") as List<object>;
        if (!UxTest.Check(gear != null && gear.Count > 0, name + ": no gear list")) return null;
        var head = j.Get("headBox") as List<object>;
        if (head != null) UxTest.Check(head.Count == 6 && head.All(x => (x is double || x is long) && Finite(UxJson.Num(x))) && UxJson.Num(head[4]) > UxJson.Num(head[1]), name + ": headBox is not 6 numbers (min, max)");

        // the files of the pieces
        var meshes = new Dictionary<string, Mesh>(StringComparer.Ordinal); var maps = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string slot0 = null;
        foreach (var o in gear)
        {
            var p = o as JObj; if (!UxTest.Check(p != null, name + ": a piece is not an object")) continue;
            string id = S(p, "id"), slot = S(p, "slot"), mesh = S(p, "mesh");
            UxTest.Check(!string.IsNullOrEmpty(id) && ids.Add(id), name + ": piece id " + id + " missing or repeated");
            UxTest.Check(!string.IsNullOrWhiteSpace(S(p, "name")), name + ": piece " + id + " has no name");
            if (!UxTest.Check(Array.IndexOf(Slots, slot) >= 0, name + ": piece " + id + ": slot " + slot + " is not a gear slot")) continue;
            slot0 = slot0 ?? slot; UxTest.Check(slot == slot0, name + ": pieces of two slots");
            UxTest.Check(slot == "jersey" || slot == "chest_protector" ? p.Get("invertText") is bool : p.Get("invertText") == null, name + ": piece " + id + ": invertText");
            bySlot[slot] = (bySlot.TryGetValue(slot, out int c) ? c : 0) + 1;
            if (slot == "helmet" || slot == "goggles") UxTest.Check(head != null, name + ": a " + slot + " without headBox");
            if (!UxTest.Check(mesh != null && File.Exists(Path.Combine(dir, mesh)), name + ": piece " + id + ": mesh " + mesh + " is not in the folder")) continue;
            if (!meshes.TryGetValue(mesh, out var m)) meshes[mesh] = m = ReadMesh(Path.Combine(dir, mesh), name + "/" + mesh, known, slot);
            var mats = p.Get("materials") as JObj;
            if (!UxTest.Check(mats != null && mats.items.Count > 0, name + ": piece " + id + ": no materials")) continue;
            foreach (var kv in mats.items)
            {
                var e = kv.Value as JObj; if (!UxTest.Check(e != null, name + ": piece " + id + ": material " + kv.Key + " is not an object")) continue;
                string role = S(e, "role");
                UxTest.Check(Array.IndexOf(Roles, role) >= 0, name + ": piece " + id + ": material " + kv.Key + ": role " + role);
                // (a goggles piece's strap is for the helmet's GoggleStrap_Default binding, not its own mesh)
                if (m != null) UxTest.Check(m.materials.Contains(kv.Key) || role == "strap" && slot == "goggles", name + ": piece " + id + ": material " + kv.Key + " is not one of the mesh's");
                foreach (string f in new[] { "diffuse", "sfx", "normal" })
                {
                    if (!(e.Get(f) is string file)) { UxTest.Check(e.Get(f) == null, name + ": " + kv.Key + "." + f + " is not a path"); continue; }
                    if (UxTest.Check(File.Exists(Path.Combine(dir, file)), name + ": piece " + id + ": " + kv.Key + "." + f + " " + file + " is not in the folder")) maps.Add(file);
                    if (f != "diffuse") { other.Add(file); continue; }
                    bool cutOut = e.Get("alphaTest") is bool at && at;
                    UxTest.Check(!diffuse.TryGetValue(file, out bool was) || was == cutOut, name + ": " + file + " is the diffuse of a cut-out and of an opaque material");
                    diffuse[file] = cutOut;
                }
                UxTest.Check(role == "lens" || role == "number_plate" || e.Get("diffuse") is string, name + ": piece " + id + ": material " + kv.Key + " has no diffuse");
                // the rider's name / number: every suit carries Reflex's jersey plate at its second UV set, a protector's number plate (only
                // a protector's) the protector plate; the gear that may carry it says its InvertTextColors
                bool plate = e.Get("plate") is bool pb && pb;
                if (role == "jersey") { UxTest.Check(plate, name + ": piece " + id + ": suit material " + kv.Key + " without \"plate\""); if (m != null) UxTest.Check(m.uv1.Contains(kv.Key), name + ": piece " + id + ": suit material " + kv.Key + ": its surfaces have no uv1"); }
                if (role == "number_plate") UxTest.Check(plate && slot == "chest_protector", name + ": piece " + id + ": number plate " + kv.Key + " without \"plate\" or not on a chest protector");
                else if (role != "jersey") UxTest.Check(!plate, name + ": piece " + id + ": material " + kv.Key + " (" + role + ") has \"plate\"");
                if (e.Get("alphaRef") != null) UxTest.Check(e.Get("alphaRef") is long ar && ar >= 1 && ar <= 255, name + ": " + kv.Key + ": alphaRef");
            }
            if (m != null)
                foreach (string mm in m.materials)
                    UxTest.Check(mats.Has(mm) || slot == "helmet" && mm.IndexOf("Strap", StringComparison.OrdinalIgnoreCase) >= 0, name + ": piece " + id + ": the mesh's material " + mm + " has no entry");
        }
        // every PNG of the folder decodes (and nothing in maps/ is left unreferenced)
        int cutOuts = 0;
        foreach (string f in maps.OrderBy(x => x, StringComparer.Ordinal))
        {
            string err = PngCheck(Path.Combine(dir, f), out int w, out int h, out bool alpha);
            if (!UxTest.Check(err == null, name + ": " + f + ": " + err)) continue;
            pngs++;
            if (!diffuse.TryGetValue(f, out bool cutOut)) cutOut = false;
            // every map but a cut-out's diffuse is opaque; a cut-out keeps its alpha (UntamedGear.Materials.cs: the enhancer's alpha, then the
            // box average: with --ref, alpha where the disc's had it)
            bool isDiffuse = diffuse.ContainsKey(f) && !other.Contains(f);
            UxTest.Check(!alpha || isDiffuse && cutOut, name + ": " + f + " has alpha" + (isDiffuse ? " (an opaque material's diffuse)" : ""));
            if (isDiffuse && cutOut) cutOuts++;
            int cap = UntamedGear.EnhanceCap(slot0 ?? "");
            if (refFolder != null)
            {   // the size against the run without an enhancer: the net factor of the slot's cap for a diffuse (at most the enhancer's), else the same
                string rf = Path.Combine(refFolder, f);
                if (!UxTest.Check(File.Exists(rf), name + ": " + f + " is not in the reference " + refFolder)) continue;
                PngCheck(rf, out int rw, out int rh, out bool refAlpha);
                if (isDiffuse && cutOut) UxTest.Check(alpha == refAlpha, name + ": " + f + ": the cut-out's alpha " + (refAlpha ? "was lost" : "appeared"));
                int net = isDiffuse && enhancer != null ? UntamedGear.NetFactor(slot0 ?? "", rw, rh) : 1;
                while (net > scale) net /= 2;
                UxTest.Check(w == rw * net && h == rh * net, name + ": " + f + ": " + w + " x " + h + ", want " + rw * net + " x " + rh * net + " (the disc's " + rw + " x " + rh + " x " + net + ")");
            }
            else if (isDiffuse && enhancer != null && Math.Max(w, h) > cap)
                UxTest.Log("    " + name + ": " + f + ": " + w + " x " + h + " is above the " + slot0 + " cap " + cap + " (the disc's size: not enhanced; --ref checks it)");
        }
        string mapsDir = Path.Combine(dir, "maps");
        if (Directory.Exists(mapsDir))
            foreach (string f in Directory.GetFiles(mapsDir)) UxTest.Check(maps.Contains("maps/" + Path.GetFileName(f)), name + ": maps/" + Path.GetFileName(f) + " is named by no piece");
        return string.Join("; ", meshes.Values.Where(x => x != null).Select(x => x.Summary)) + ", " + gear.Count + " pieces, " + maps.Count + " maps" + (cutOuts > 0 ? " (" + cutOuts + " cut-out diffuse)" : "");
    }

    // ------------------------------------------------------------------------------------------ .rxmesh read back
    sealed class Mesh { public List<string> materials = new List<string>(); public HashSet<string> uv1 = new HashSet<string>(); public string Summary; }

    static Mesh ReadMesh(string path, string what, HashSet<string> known, string slot)
    {
        try
        {
            var d = File.ReadAllBytes(path); var r = new BinaryReader(new MemoryStream(d), Encoding.UTF8);
            string Str() { int n = r.ReadUInt16(); return Encoding.UTF8.GetString(r.ReadBytes(n)); }
            if (!UxTest.Check(Encoding.ASCII.GetString(r.ReadBytes(4)) == "RXMS" && r.ReadInt32() == 1, what + ": not an RXMS v1 file")) return null;
            r.ReadInt32();
            int nn = r.ReadInt32(); UxTest.Check(nn > 0 && nn <= 255, what + ": " + nn + " nodes");
            var names = new string[nn]; var world = new double[nn][];
            for (int i = 0; i < nn; i++)
            {
                names[i] = Str(); int par = r.ReadInt32(); world[i] = new double[16]; for (int k = 0; k < 16; k++) world[i][k] = r.ReadSingle();
                UxTest.Check(par >= -1 && par < i, what + ": node " + names[i] + "'s parent " + par + " is not before it");
                UxTest.Check(known.Contains(names[i]), what + ": node " + names[i] + " is not one RxGearRig knows");
                UxTest.Check(world[i].All(Finite) && world[i][12] == 0 && world[i][13] == 0 && world[i][14] == 0 && world[i][15] == 1, what + ": node " + names[i] + "'s matrix");
                double det = world[i][0] * (world[i][5] * world[i][10] - world[i][6] * world[i][9]) - world[i][1] * (world[i][4] * world[i][10] - world[i][6] * world[i][8]) + world[i][2] * (world[i][4] * world[i][9] - world[i][5] * world[i][8]);
                UxTest.Check(det > 0.5 && det < 2, what + ": node " + names[i] + "'s rotation has determinant " + det.ToString("0.000"));
            }
            UxTest.Check(names.Distinct().Count() == nn, what + ": a node name twice");
            foreach (string must in new[] { "MXRider_Root", "MXRider_RLegA", "MXRider_LLegA", "MXRider_RArmA", "MXRider_LArmA", "MXRider_Neck", "MXRider_Head", "Helmet", "Goggles", "MXRider_RFoot", "MXRider_LFoot", "MXRider_RWrist", "MXRider_LWrist" })
                UxTest.Check(Array.IndexOf(names, must) >= 0, what + ": no node " + must);
            var m = new Mesh(); int nm = r.ReadInt32(); for (int i = 0; i < nm; i++) m.materials.Add(Str());
            int ns = r.ReadInt32(); UxTest.Check(ns > 0, what + ": no surfaces");
            var noUv1 = new HashSet<string>();   // (m.uv1: the materials every surface of which has a second UV set)
            int verts = 0, tris = 0, skinned = 0; double[] lo = { 1e9, 1e9, 1e9 }, hi = { -1e9, -1e9, -1e9 };
            for (int s = 0; s < ns; s++)
            {
                int mi = r.ReadInt32(), node = r.ReadInt32(), fl = r.ReadInt32(), nv = r.ReadInt32(), ni = r.ReadInt32();
                string sw = what + " surface " + s;
                UxTest.Check(mi >= 0 && mi < nm, sw + ": material " + mi); UxTest.Check(node >= 0 && node < nn, sw + ": node " + node);
                UxTest.Check(nv > 0 && ni > 0 && ni % 3 == 0, sw + ": " + nv + " vertices, " + ni + " indices");
                var pos = new float[3 * nv]; for (int i = 0; i < pos.Length; i++) pos[i] = r.ReadSingle();
                var nrm = new float[3 * nv]; for (int i = 0; i < nrm.Length; i++) nrm[i] = r.ReadSingle();
                var uv = new float[2 * nv]; for (int i = 0; i < uv.Length; i++) uv[i] = r.ReadSingle();
                if ((fl & 2) != 0) for (int i = 0; i < 2 * nv; i++) UxTest.Check(Finite(r.ReadSingle()), sw + ": uv1 NaN");
                if (mi >= 0 && mi < nm) { if ((fl & 2) != 0 && !noUv1.Contains(m.materials[mi])) m.uv1.Add(m.materials[mi]); else if ((fl & 2) == 0) { noUv1.Add(m.materials[mi]); m.uv1.Remove(m.materials[mi]); } }
                bool skin = (fl & 1) != 0; int bad = 0, badW = 0;
                if (skin)
                {
                    skinned++;
                    var bi = r.ReadBytes(4 * nv); var bw = new float[4 * nv]; for (int i = 0; i < bw.Length; i++) bw[i] = r.ReadSingle();
                    for (int i = 0; i < nv; i++)
                    {
                        double sum = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float w = bw[4 * i + k]; byte b = bi[4 * i + k];
                            if (!Finite(w) || w < 0) badW++;
                            if (w > 0) { sum += w; if (b >= nn) bad++; } else if (b != 255) bad++;
                        }
                        if (Math.Abs(sum - 1) > 1e-3) badW++;
                    }
                    UxTest.Check(bad == 0, sw + ": " + bad + " bone indices out of range");
                    UxTest.Check(badW == 0, sw + ": " + badW + " vertices whose weights do not sum to 1");
                }
                else UxTest.Check(names[node] == "Helmet" || names[node] == "Goggles", sw + ": a rigid surface on " + names[node] + " (only head pieces are rigid)");
                var idx = new int[ni]; for (int i = 0; i < ni; i++) idx[i] = r.ReadInt32();
                UxTest.Check(idx.All(k => k >= 0 && k < nv), sw + ": a triangle index out of range");
                int nanP = pos.Count(x => !Finite(x)) + uv.Count(x => !Finite(x)), badN = 0;
                for (int i = 0; i < nv; i++) { double l = Math.Sqrt(nrm[3 * i] * nrm[3 * i] + nrm[3 * i + 1] * nrm[3 * i + 1] + nrm[3 * i + 2] * nrm[3 * i + 2]); if (!(Math.Abs(l - 1) < 0.01)) badN++; }
                UxTest.Check(nanP == 0, sw + ": " + nanP + " positions / UVs not a number");
                UxTest.Check(badN == 0, sw + ": " + badN + " normals not unit");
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
            UxTest.Check(r.BaseStream.Position == d.Length, what + ": " + (d.Length - r.BaseStream.Position) + " bytes after the surfaces");
            // sane bounds (feet, the rig's T pose: Y up, the rider facing +Z, the soles at 0)
            (double y0, double y1, double x) want = slot == "boots" ? (-0.1, 2.2, 1.0) : slot == "jersey" ? (0.5, 6.0, 3.0) : slot == "chest_protector" ? (3.0, 6.0, 1.2) : (5.0, 7.0, 0.8);
            UxTest.Check(lo[1] >= want.y0 && hi[1] <= want.y1 && Math.Max(-lo[0], hi[0]) <= want.x && hi[1] - lo[1] > 0.1 && Math.Abs(lo[0] + hi[0]) < 0.1 && lo[2] > -1.5 && hi[2] < 1.5,
                string.Format(CultureInfo.InvariantCulture, "{0}: bounds ({1:0.00}, {2:0.00}, {3:0.00}) .. ({4:0.00}, {5:0.00}, {6:0.00}) are not a {7}'s", what, lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], slot));
            m.Summary = string.Format(CultureInfo.InvariantCulture, "{0} nodes, {1} surfaces ({2} skinned), {3} vertices, {4} triangles, y {5:0.00} .. {6:0.00}", nn, ns, skinned, verts, tris, lo[1], hi[1]);
            return m;
        }
        catch (Exception e) when (e is EndOfStreamException || e is IOException) { UxTest.Fail(what + ": " + e.Message); return null; }
    }

    // ------------------------------------------------------------------------------------------ PNG decode
    /// Decodes a PNG (chunks, CRCs, zlib, the five row filters) far enough to know every row is there; null: fine, else what is wrong.
    static string PngCheck(string path, out int w, out int h, out bool alpha)
    {
        w = h = 0; alpha = false;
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
        alpha = colour == 6;   // (AliveBikeMaps.Png writes RGBA only when some alpha is not 255)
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
