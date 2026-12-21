// tests/untamed_convert/check: the MX vs ATV Untamed converter end to end, from the player's disc and a Reflex library only. Every file the
// converter writes for a track (the seven files of the track folder and every file of its work store: the stage outputs S1 - S8 and the
// builder's records) is hashed and compared with expected.txt beside this file: SHA-256 of what this converter writes, recorded when its
// output was confirmed equal to the conversion it was ported from. The list holds hashes only, no game bytes; the files depend on the disc,
// the stock library and the converter, never on the machine, the platform, the folders or the time.
//   lzx          UxLzxEncoder on synthetic inputs: 616 blobs (sizes around the frame and chunk limits, one repeated byte ... noise) decode to
//                their input through LzxDecoder and the client's resource reader
//   half         float16 <-> float32: every half round trips; ties to even, overflow, underflow
//   build        every track (default options, packing lzx): the 18 stadiums and arenas, then the 12 nationals and the 4 outdoor freestyle worlds
//                (UxTrackOptions.PORTED_NATIONALS)
//                into <scratch>/out/<short>, work store <scratch>/work/<WorkName> (the
//                disc level; a national's B line <Level>-nat1); each file against expected.txt ('<sha256> *<short>/track/<file>',
//                '<sha256> *<short>/work/<path>'); the build's progress rises to 1
//   teeth        (in 'all' after each national's build; alone: on the builds already in <scratch>/out and <scratch>/work) the drawn terrain
//                over the rock: the built DISP + the client's RT_Bump lift at fade 1 (the base bump models and the rut layers of --ruts,
//                UxHfUnder.BumpLift; zero where the --hf-under-parts erase eraser is drawn, its mip blur modelled conservatively:
//                UxHfEraser.EffectiveLift) against every visible terrain part sample, both cell diagonals (UxHfEraser.Scan): covered area,
//                clusters. Every national with terrain parts (--hf-under-parts erase, M13): an eraser is drawn, the lift adds at most
//                TeethLiftFt2 and the covered area (the heightfield's own residual) stays within the track's TeethLimits row (in the race
//                corridor, in all)
//   ridable      (in 'all' after each freestyle world's build) the builder's ridable-area record (UxNational.RidableCheck, UNTAMED_FMX_OUTDOOR.md
//                sections 7 and 8): every collision reaches the HF square and none lies out of reach in the freestyle reset region, no far
//                scenery or entity in the region has collision, no kept collision entity lost it, the region's asset ships the record's triangles
//   walls        (in 'all' after each freestyle arena's, world's and the loading compound's build; alone with --track-dirs a;b: any
//                built track folders, an installed track or a backup) Walls.cs: every model the scene draws loads as the client loads it
//                (the surface named after the model; FAIL otherwise: the model is skipped and its collision is an invisible wall), and the
//                collision with nothing drawn within 1 ft (listed); every Untamed object of the level drawn over >= 90 % of its render area
//                (Walls.Coverage) and no material of a kept object drawing a UV1 atlas on UV0 (Walls.DiffuseUv): FAIL on the freestyle
//                worlds, listed on the arenas and the compound (UNTAMED_FMX_OUTDOOR.md section 6.4 - 6.6); on the worlds the track's own reset region
//                (its "<slot>-fmxreset" asset, read as the core reads it) exists, matches level.json, misses the free-ride start, and every kept Untamed
//                collision object and terrain part within its reach collides (FAIL; section 8); on a free ride world the free region ends where
//                the ground grid does, less 8 - 64 ft, and every free ride start stands 60 ft or more inside it (FAIL; FrResetAgainstGround)
//   variants     (not in 'all') the other option values the converter keeps (the older ground, shore, water and reflection looks; packing
//                stored / raw): the four .dx9 files against expected.txt ('<short>@<variant>/<file>')
//   determinism  (not in 'all') each named level three times (twice with all threads, once with one thread): the same files
//   cancel       (not in 'all') a build cancelled after 0, 1.5, 5 and 9 s ends with an OperationCanceledException within 3 s
// Arguments: [lzx|half|build|teeth|walls|variants|determinism|cancel|all] --levels a,b (short names or level keys) --core-blobs --write-expected <file> (+ UxTest.OpenEnv's: the disc
// with --iso / UX_DISC_ISO or --folder / UX_DISC_FOLDER, the library with --reflex / UX_REFLEX or --client / UX_CLIENT_LIB, --scratch).
// --core-blobs also writes <scratch>/coreblobs/<short>.bin for core_lzx_test.sh (the C core's resource reader on this build's bytes).
// --write-expected writes the hashes of this run (every level, and the variants when they ran) to <file>; nothing is written outside
// --scratch otherwise.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UntamedImport;
using Reflex.Port.Content.UntamedImport.Tests;

static class Program
{
    static string F(double s, string f = "0.0") => s.ToString(f, CultureInfo.InvariantCulture);
    static string Mb(long b) => F(b / 1048576.0);
    static string ExpectedPath;
    static readonly Dictionary<string, string> s_expected = new Dictionary<string, string>(StringComparer.Ordinal);
    static readonly SortedDictionary<string, string> s_written = new SortedDictionary<string, string>(StringComparer.Ordinal);
    static bool CoreBlobs, Writing;

    /// The option values the converter keeps besides the defaults, each with the levels it is checked on.
    /// The stadiums that had builds before the stock dirt look (the Minimoto stadiums and the freestyle arenas came after it).
    static readonly string[] OldLookLevels = UxCommon.Levels.Where(lv => lv.mode == "sx" || lv.mode == "ec").Select(lv => lv.shortName).ToArray();
    /// Every track checked: the stadiums and arenas, then the nationals whose whole build is ported (the importer's order: A line, then B line),
    /// then the outdoor freestyle worlds.
    static readonly UxLevelRow[] CheckLevels = UxCommon.Levels
        .Concat(new[] { "sutherlin", "clearwater", "coyoteridge", "crawley", "crawleyb", "delsol", "greenfield", "kittery", "lakewood", "pinelakes", "splitoak", "splitoakb",
            "sutherlin-fmx", "clearwater-fmx", "delsol-fmx", "coyoteridge-fmx" }
            .Select(UxCommon.Level).Where(lv => Array.IndexOf(UxTrackOptions.PORTED_NATIONALS, UxCommon.LevelKey(lv)) >= 0))
        .ToArray();
    static readonly (string name, string[] levels, Action<UxTrackOptions> set)[] Variants =
    {
        // the ground, shore and water reflection of the builds before the stock dirt look
        ("oldlook", OldLookLevels, o => { o.dirtLook = "untamed"; o.ecWaterShore = "untamed"; o.ecWaterReflection = "level"; }),
        // the arenas' water before the arena look, without the spray
        ("oldwater", new[] { "fairview", "lincoln" }, o => { o.dirtLook = "untamed"; o.ecWaterLook = "untamed"; o.ecWaterSplash = "off"; o.ecWaterReflection = "level"; }),
        // the arenas' water reflecting the level cube itself (the stadium lights not dimmed)
        ("levelcube", new[] { "fairview", "lincoln" }, o => { o.ecWaterReflection = "level"; }),
        ("nolights", new[] { "fairview" }, o => { o.ecWaterReflection = "nolights"; }),
        // the other package forms
        ("stored", new[] { "norton", "lincoln" }, o => { o.packing = "stored"; }),
        ("raw", new[] { "norton", "lincoln" }, o => { o.packing = "raw"; }),
    };

    static int Main(string[] args)
    {
        string what = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "all";
        ExpectedPath = UxTest.Arg(args, "expected", "UX_CHECK_EXPECTED", Path.Combine(AppContext.BaseDirectory, "expected.txt"));
        string write = UxTest.Arg(args, "write-expected");
        CoreBlobs = UxTest.Flag(args, "core-blobs"); Writing = write != null;
        if (File.Exists(ExpectedPath)) foreach (var kv in UxTest.ReadMd5List(ExpectedPath)) s_expected[kv.Key] = kv.Value;
        using (var env = UxTest.OpenEnv(args))
        {
            if (what == "all" || what == "lzx") LzxCases(env);
            if (what == "all" || what == "half") Half();
            if (what == "lzx" || what == "half") return UxTest.Result("check " + what);
            string dirs = UxTest.Arg(args, "track-dirs");
            if (what == "walls" && dirs != null)
            {   // the walls audit of any built track folders (';'-separated: an installed track, a backup), report only
                foreach (string d in dirs.Split(';'))
                {
                    UxTest.Section("walls " + d);
                    var sw = Stopwatch.StartNew();
                    Walls.Result R;
                    try { R = Walls.Audit(d, UxTest.Log); }
                    catch (Exception e) { UxTest.Fail(d + ": " + e.GetType().Name + ": " + e.Message); continue; }
                    UxTest.Log("     audited in " + F(sw.Elapsed.TotalSeconds) + " s");
                    Walls.Print(R, UxTest.Log, 0.5, 60);
                    UxTest.Report(R.skipped.Count == 0, d + ": " + R.skipped.Count + " models the client skips");
                }
                return UxTest.Result("check " + what);
            }
            if (env.disc == null || env.stock == null)
            {
                UxTest.Skip("the disc and a Reflex library are needed (UX_DISC_ISO / UX_DISC_FOLDER, UX_REFLEX / UX_CLIENT_LIB)");
                return UxTest.Result("check " + what);
            }
            env.stock.templateNames["sx"] = UxTemplateNames.Pinned("sx"); env.stock.templateNames["fr"] = UxTemplateNames.Pinned("fr");
            if (s_expected.Count == 0 && write == null) UxTest.Skip("no expected hashes (" + ExpectedPath + ")");
            string only = UxTest.Arg(args, "levels");
            // the free ride worlds (UNTAMED_FREERIDE.md, in progress: no expected.txt rows yet) are built only when --levels names them
            var levels = CheckLevels.Where(lv => only == null || only.Split(',').Contains(lv.shortName) || only.Split(',').Contains(UxCommon.LevelKey(lv)))
                .Concat(UxCommon.FrWorldLevels.Where(lv => only != null && only.Split(',').Contains(lv.shortName)))
                .Concat(UxCommon.EventLevels.Where(lv => only != null && only.Split(',').Contains(lv.shortName))).ToList();      // the event courses (plan-event-tracks.md): the same, by name only
            UxTest.Log("disc " + (UxTest.Arg(args, "iso", "UX_DISC_ISO") ?? UxTest.Arg(args, "folder", "UX_DISC_FOLDER")) + ", " + env.library.Describe);
            var shared = new UxBuildShared(env.stock);
            if (what == "all" || what == "build")
            {
                var table = new List<string>();
                foreach (var lv in levels)
                {
                    UxTest.Section(UxCommon.LevelKey(lv));
                    try { table.Add(BuildAndCheck(env, shared, lv)); }
                    catch (Exception e) { UxTest.Fail(UxCommon.LevelKey(lv) + ": " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace); }
                }
                UxTest.Section("summary");
                UxTest.Log("     level                 result  seconds  peak MB  package MB  files");
                foreach (string row in table) UxTest.Log("     " + row);
            }
            if (what == "teeth")
                foreach (var lv in levels)
                {
                    if (!UxCommon.IsWorld(lv)) continue;
                    UxTest.Section("teeth " + UxCommon.LevelKey(lv));
                    try { Teeth(env, lv, Path.Combine(env.scratch, "out", lv.shortName)); }
                    catch (Exception e) { UxTest.Fail(UxCommon.LevelKey(lv) + " teeth: " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace); }
                }
            if (what == "walls")
                foreach (var lv in levels)
                {
                    if (!UxCommon.IsFmx(lv) && !UxCommon.IsFmxWorld(lv)) continue;
                    UxTest.Section("walls " + UxCommon.LevelKey(lv));
                    try { WallsGate(env, lv, Path.Combine(env.scratch, "out", lv.shortName)); }
                    catch (Exception e) { UxTest.Fail(UxCommon.LevelKey(lv) + " walls: " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace); }
                }
            if (what == "variants")
                foreach (var v in Variants)
                    foreach (var lv in levels)
                    {
                        if (v.levels != null && !v.levels.Contains(lv.shortName)) continue;
                        UxTest.Section(lv.disc + " @" + v.name);
                        try { Variant(env, shared, lv, v.name, v.set); }
                        catch (Exception e) { UxTest.Fail(lv.disc + " @" + v.name + ": " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace); }
                    }
            if (what == "determinism")
                foreach (var lv in levels) { UxTest.Section("determinism " + UxCommon.LevelKey(lv)); Determinism(env, shared, lv); }
            if (what == "cancel")
                foreach (var lv in levels) { UxTest.Section("cancel " + UxCommon.LevelKey(lv)); Cancel(env, shared, lv); }
            if (write != null)
            {
                var sb = new StringBuilder();
                sb.Append("# tests/untamed_convert/check/expected.txt: SHA-256 of every file the MX vs ATV Untamed converter writes for each stadium from the\n");
                sb.Append("# supported disc and a stock MX vs ATV Reflex library: <short>/track/<file> = the track folder, <short>/work/<path> = its work store,\n");
                sb.Append("# <short>@<variant>/<file> = the four track files with other option values (Program.cs Variants). Hashes only, no game bytes.\n");
                sb.Append("# Written by: run.sh <scratch> all --write-expected <file>  (and run.sh <scratch> variants --write-expected <file>, merged).\n");
                var merged = new SortedDictionary<string, string>(s_expected, StringComparer.Ordinal);
                foreach (var kv in s_written) merged[kv.Key] = kv.Value;
                foreach (var kv in merged) sb.Append(kv.Value).Append(" *").Append(kv.Key).Append('\n');
                File.WriteAllText(write, sb.ToString(), new UTF8Encoding(false));
                UxTest.Log("wrote " + merged.Count + " hashes (" + s_written.Count + " from this run) to " + write);
            }
            return UxTest.Result("check " + what);
        }
    }

    // ============================================================================================== a build
    static UxBuildResult Run(UxTest.Env env, UxBuildShared shared, UxLevelRow lv, string outDir, string workName, UxTrackOptions o, List<float> progress = null)
    {
        var ctx = env.Level(lv, workName, true); ctx.log = s => { };
        if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        if (Environment.GetEnvironmentVariable("UX_MEM_LOG") == null) return UxBuildTrack.Build(ctx, env.disc, o, outDir, (f, text) => progress?.Add(f), default, shared);
        // UX_MEM_LOG: the working set and the managed heap sampled every 50 ms, their highest value per progress step
        string step = "start"; var steps = new List<string>(); var ws = new Dictionary<string, long>(); var heap = new Dictionary<string, long>(); bool done = false;
        var sampler = new System.Threading.Thread(() =>
        {
            var proc = Process.GetCurrentProcess();
            while (!done)
            {
                proc.Refresh(); string st = step; long w = proc.WorkingSet64, h = GC.GetTotalMemory(false);
                lock (ws) { if (!ws.ContainsKey(st)) { steps.Add(st); ws[st] = 0; heap[st] = 0; } ws[st] = Math.Max(ws[st], w); heap[st] = Math.Max(heap[st], h); }
                System.Threading.Thread.Sleep(50);
            }
        }) { IsBackground = true };
        sampler.Start();
        try { return UxBuildTrack.Build(ctx, env.disc, o, outDir, (f, text) => { progress?.Add(f); step = text ?? step; }, default, shared); }
        finally
        {
            done = true; sampler.Join();
            foreach (string st in steps) UxTest.Log("     mem " + Mb(ws[st]).PadLeft(8) + " MB working set, " + Mb(heap[st]).PadLeft(8) + " MB managed  " + st);
        }
    }

    /// Every file of a folder, '/'-separated paths relative to it -> SHA-256 (build_info.json without its step times).
    static SortedDictionary<string, string> Hashes(string dir)
    {
        var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(dir)) return d;
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            string rel = f.Substring(dir.Length + 1).Replace('\\', '/');
            // build_info.json records how long each step took: its "seconds" fields are hashed as 0
            d[rel] = Path.GetFileName(f) == "build_info.json"
                ? UxBin.Sha256(Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(f), "\"seconds\": *-?[0-9.eE+-]+", "\"seconds\": 0")))
                : UxBin.Sha256File(f);
        }
        return d;
    }

    /// The files of one build against the expected list: keys "<prefix>/<path>". Reports equal / different / missing / unexpected.
    static bool Check(string what, string prefix, SortedDictionary<string, string> got)
    {
        int same = 0; var diff = new List<string>(); var extra = new List<string>(); var missing = new List<string>();
        foreach (var kv in got)
        {
            string key = prefix + "/" + kv.Key;
            s_written[key] = kv.Value;
            if (!s_expected.TryGetValue(key, out string want)) extra.Add(kv.Key);
            else if (want == kv.Value) same++;
            else diff.Add(kv.Key);
        }
        foreach (var k in s_expected.Keys)
            if (k.StartsWith(prefix + "/", StringComparison.Ordinal) && !got.ContainsKey(k.Substring(prefix.Length + 1))) missing.Add(k.Substring(prefix.Length + 1));
        if (s_expected.Count == 0) return true;
        if (Writing && diff.Count == 0 && missing.Count == 0 && extra.Count > 0)
        {   // --write-expected: files new to the list are recorded, not failed
            UxTest.Log("     " + what + ": " + same + " of " + got.Count + " files have the expected SHA-256, " + extra.Count + " new (recorded)");
            return true;
        }
        bool ok = diff.Count == 0 && extra.Count == 0 && missing.Count == 0;
        UxTest.Report(ok, what + ": " + same + " of " + got.Count + " files have the expected SHA-256" +
            (ok ? "" : " (" + diff.Count + " differ, " + missing.Count + " missing, " + extra.Count + " not expected)"));
        foreach (string k in diff.Take(12)) UxTest.Log("       differs   " + k);
        foreach (string k in missing.Take(12)) UxTest.Log("       missing   " + k);
        foreach (string k in extra.Take(12)) UxTest.Log("       unexpected " + k);
        return ok;
    }

    static string BuildAndCheck(UxTest.Env env, UxBuildShared shared, UxLevelRow lv)
    {
        var o = UxTrackOptions.ForLevel(lv);
        string outDir = Path.Combine(env.scratch, "out", lv.shortName);
        var progress = new List<float>();
        var sw = Stopwatch.StartNew();
        var r = Run(env, shared, lv, outDir, "work", o, progress);
        double sec = sw.Elapsed.TotalSeconds;
        long peak = Process.GetCurrentProcess().PeakWorkingSet64;
        bool rising = progress.Count >= 10 && progress[progress.Count - 1] == 1f;
        for (int i = 1; i < progress.Count; i++) rising &= progress[i] >= progress[i - 1];
        string key = UxCommon.LevelKey(lv);
        UxTest.Report(rising, key + ": progress was reported " + progress.Count + " times, rising to 1");
        var steps = string.Join(", ", r.steps.Select(kv => kv.Key + " " + F(kv.Value)));
        UxTest.Log("     built " + outDir + " in " + F(sec) + " s (" + steps + "); package " + Mb(r.packageBytes) + " MB, " + r.assets + " resources");
        foreach (string w in r.warnings) UxTest.Log("     warning: " + w);
        int f0 = UxTest.Failures;
        var track = Hashes(outDir);
        // (a world of UxFrSound.Worlds has an eighth file beside the seven: its sounds, plan-option3 part E)
        bool listed = track.Count == 7 + (UxFrSound.Enabled(lv) && r.files.Any(f => f.name == UxFrSound.FILE) ? 1 : 0);
        foreach (var f in r.files) listed &= track.TryGetValue(f.name, out string h) && h == f.sha256;
        UxTest.Report(listed, key + ": the seven track files are on disk as the build listed them");
        var work = Hashes(Path.Combine(env.scratch, "work", UxCommon.WorkName(lv)));
        Check(key + " track folder", lv.shortName + "/track", track);
        Check(key + " work store (the stage outputs and the builder's records)", lv.shortName + "/work", work);
        if (CoreBlobs) WriteCoreBlobs(env, lv, outDir, r.slot);
        if (UxCommon.IsFrMeshWorld(lv)) UxTest.Log("     " + key + " teeth: not run (an all-mesh world: its heightfield is a flat token under the ground, nothing of it is drawn over the parts)");
        else if (UxCommon.IsWorld(lv)) Teeth(env, lv, outDir);
        if (UxCommon.IsFrWorld(lv) || UxAuthored.IsOpenRun(lv)) GroundFr(env, lv); else Ground(env, lv);
        if (UxCommon.IsFmxWorld(lv)) Ridable(env, lv);
        if (UxCommon.IsFmx(lv) || UxCommon.IsFmxWorld(lv)) WallsGate(env, lv, outDir);     // every track with freestyle carriers
        return key.PadRight(22) + (UxTest.Failures == f0 ? "PASS" : "FAIL").PadRight(8) + F(sec).PadLeft(7) + Mb(peak).PadLeft(9) + Mb(r.packageBytes).PadLeft(12) +
            (track.Count + work.Count).ToString().PadLeft(7);
    }

    // ============================================================================================== softness and the ground overlay
    /// Every track: the SoftnessMask is its base's own value (UxBuildTrack.BaseSoftness: SX_FortDodge 101, 102, 0; NAT_Bedford 126, 126, 0), never
    /// the 16, 16, 16 of the builds before. A national or freestyle world: the mask's record says where the ground does not rut (rock, under
    /// the drawn parts, the eraser's samples: UxBuildTrack.NatSoftness), and every erased texel is among them; a world UxGroundOverlay lists
    /// has its overlay record (weighted nodes, none where the heightfield does not show the layer's material or on the eraser: Build drops
    /// them and counts them; the multiply's texture, or a paint mode from 1 to 6 with exactly the textures that mode samples), a track it
    /// does not list has none and a stated reason (UxGroundOverlay.WORLDS_WITHOUT, by level key). Every national and world is one or the other.
    /// A free ride world's ground (Ground's free ride form): no ground overlay (UxGroundOverlay.For: a national's 1 ft frame), and the
    /// SoftnessMask the constant UxBuildTrack.SOFTNESS_FR_RGB, with UxBuildTrack.SOFTNESS_COURSE on a course-heightfield world's course.
    /// An authored open run (UxAuthored.IsOpenRun, on a free ride world's 2 ft heightfield) is held to the same: no overlay, the constant.
    static void GroundFr(UxTest.Env env, UxLevelRow lv)
    {
        string key = UxCommon.LevelKey(lv);
        var bi = UxJson.Obj(UxJson.Parse(File.ReadAllText(Path.Combine(env.scratch, "work", UxCommon.WorkName(lv), "build_info.json"))));
        UxTest.Report(UxJson.Get(bi, "assembly", "ground_overlay") == null, key + " ground overlay: none (a free ride world or an open run)");
        var def = UxJson.Get(bi, "assembly", "terrain_textures", "Custom_DEF") as JObj;
        var cst = def?.Get("constant") as List<object>;
        bool soft = cst != null && cst.Count >= 3;
        for (int k = 0; soft && k < 3; k++) soft = Convert.ToInt64(cst[k]) == UxBuildTrack.SOFTNESS_FR_RGB[k];
        string course = "";
        if (UxCommon.IsFrCourseWorld(lv) || UxCommon.IsFrRutWorld(lv))
        {
            var c = def?.Get("course") as JObj;
            soft = soft && c != null && Convert.ToInt64(c.Get("value")) == UxBuildTrack.SOFTNESS_COURSE && Convert.ToInt64(c.Get("pixels")) > 0;
            course = c == null ? ", no course record" : ", course " + c.Get("value") + " on " + c.Get("pixels") + " pixels";
        }
        UxTest.Report(soft, key + " softness: " + (cst == null ? "no record" : string.Join(", ", cst)) + course + " (want " + string.Join(", ", UxBuildTrack.SOFTNESS_FR_RGB)
            + (course.Length > 0 ? ", the course " + UxBuildTrack.SOFTNESS_COURSE : "") + ")");
    }
    static void Ground(UxTest.Env env, UxLevelRow lv)
    {
        string key = UxCommon.LevelKey(lv);
        var bi = UxJson.Obj(UxJson.Parse(File.ReadAllText(Path.Combine(env.scratch, "work", UxCommon.WorkName(lv), "build_info.json"))));
        var def = UxJson.Get(bi, "assembly", "terrain_textures", "Custom_DEF") as JObj;
        var cst = def?.Get("constant") as List<object>;
        string baseLevel = UxJson.Get(bi, "assembly", "base", "level") as string ?? (UxCommon.IsWorld(lv) || UxCommon.IsFmxWorld(lv) ? "NAT_Bedford" : "SX_FortDodge");
        long[] want = UxCommon.IsWorld(lv) || UxCommon.IsFmxWorld(lv) ? new long[] { 126, 126, 0 } : new long[] { 101, 102, 0 };
        bool soft = cst != null && cst.Count >= 3 && Convert.ToInt64(cst[0]) == want[0] && Convert.ToInt64(cst[1]) == want[1] && Convert.ToInt64(cst[2]) == want[2];
        UxTest.Report(soft, key + " softness: " + (cst == null ? "no record" : string.Join(", ", cst)) + " (its base's own, want " + string.Join(", ", want) + ")");
        var ov = UxJson.Get(bi, "assembly", "ground_overlay") as JObj;
        bool listed = UxGroundOverlay.For(lv) != null;
        if (!(UxCommon.IsWorld(lv) || UxCommon.IsFmxWorld(lv)))
        {
            UxTest.Report((ov != null) == listed, key + " ground overlay: " + (ov != null ? "baked" : "none") + (listed ? "" : " (not listed)"));
            if (lv.disc == "UI_Indoor")
            {   // the loading compound: its softness map (the concrete, the supermoto strip, the rocks and logs do not rut) and its rut strip
                var ch = def?.Get("hard") as JObj; var by = ch?.Get("by_material") as JObj;
                UxTest.Report(ch != null && Convert.ToInt64(ch.Get("hard_texels")) > 0 && by != null && by.Get("UI_Indoor_Concrete") != null,
                    key + " softness map: " + (ch == null ? "no record" : ch.Get("hard_texels") + " texels do not rut (" + UxJson.Dumps(by, -1) + ")"));
                var cg = ov?.Get("ground") as JObj; var cw = cg?.Get("weighted_nodes") as List<object>;
                UxTest.Report(ov != null && (string)UxJson.Get(ov, "a", "texture") == "UI_Ruts" && cw != null && Convert.ToInt64(cw[0]) >= 1000 && Convert.ToInt64(cg.Get("heightfield")) == UxCommon.HfSize(lv),
                    key + " ground overlay: multiply by UI_Ruts: " + (ov == null ? "none" : UxJson.Get(ov, "a", "nodes") + " nodes of " + UxJson.Get(ov, "a", "materials") + ", " + (cw == null ? "?" : cw[0]) + " weighted; " + ov.Get("seam_nodes") + " seam nodes"));
            }
            return;
        }
        var hard = def?.Get("hard") as JObj;
        bool hardOk = hard != null && Convert.ToInt64(hard.Get("hard_texels")) >= Convert.ToInt64(hard.Get("erased_texels")) && Convert.ToInt64(hard.Get("hard_texels")) >= Convert.ToInt64(hard.Get("rock_texels"))
            && Convert.ToInt64(hard.Get("hard_texels")) >= Convert.ToInt64(hard.Get("part_texels"));
        var eras = UxJson.Get(bi, "assembly", "hf_under_parts", "eraser") as JObj;
        if (hardOk && eras != null && Convert.ToInt64(eras.Get("erased_samples")) > 0) hardOk = Convert.ToInt64(hard.Get("erased_texels")) > 0;
        UxTest.Report(hardOk, key + " softness map: " + (hard == null ? "no record" : hard.Get("hard_texels") + " texels do not rut (rock " + hard.Get("rock_texels") + ", under the drawn parts "
            + hard.Get("part_texels") + ", erased " + hard.Get("erased_texels") + ")"));
        if (UxEvent.Enabled(lv))
        {   // an event course: its asphalt and paved road on the heightfield do not rut either (NatSoftness' eventHard; lost between
            // 2026-11-27 and 2026-12-13, when the national branch returned before the event rule). A supermoto course always has asphalt.
            object eh = hard?.Get("event_hard_texels"); bool sm = UxCommon.EventCourse(lv).kind == "Supermoto";
            UxTest.Report(eh != null && (!sm || Convert.ToInt64(eh) > 0), key + " softness map, hard ground: " + (eh == null ? "no record" : eh + " texels of asphalt / paved road do not rut"));
        }
        if (!listed)
        {
            bool why = UxGroundOverlay.WORLDS_WITHOUT.TryGetValue(key, out string reason);
            UxTest.Report(ov == null && why, key + " ground overlay: none (" + (why ? reason : "NO REASON LISTED") + ")");
            return;
        }
        if (ov == null) { UxTest.Fail(key + " ground overlay: listed, but the build has no assembly.ground_overlay record"); return; }
        var g = ov.Get("ground") as JObj; var wn = g?.Get("weighted_nodes") as List<object>;
        long nodes = Convert.ToInt64(UxJson.Get(ov, "a", "nodes")) + Convert.ToInt64(UxJson.Get(ov, "b", "nodes")), weighted = wn == null ? 0 : Convert.ToInt64(wn[0]) + Convert.ToInt64(wn[1]);
        // a world's square may hold only a corner of the race track (a freestyle world), and Split Oak's only colour layer is its jump-side
        // dirt: a thousand nodes; a national's lap at least 5 % of its grid
        long least = UxCommon.IsFmxWorld(lv) || lv.disc == "Split_Oak_WORLD" ? 1000 : UxGroundOverlay.N * UxGroundOverlay.N / 20;
        bool ok = g != null && weighted >= least && weighted <= nodes && Convert.ToInt64(g.Get("heightfield")) == UxCommon.HfSize(lv)
            && (string)ov.Get("mask") != null && (ov.Get("paint") != null || Convert.ToInt64(ov.Get("seam_nodes")) * 20 < nodes);
        // the form: the multiply's texture (layer A), or a paint mode with its parameters and every texture the mode samples
        var paint = ov.Get("paint") as JObj; string form;
        if (paint != null)
        {
            long mode = Convert.ToInt64(paint.Get("mode"));
            bool needC = mode == 1 || mode == 2 || mode == 4 || mode == 5, needM = mode == 1 || mode == 3 || mode == 6, needL = mode == 1 || mode == 3 || mode == 5;
            ok &= mode >= 1 && mode <= 6 && (paint.Get("c_md5") != null) == needC && (paint.Get("m_md5") != null) == needM && (paint.Get("l_md5") != null) == needL;
            form = "paint mode " + mode + " (" + string.Join(", ", new[] { paint.Get("c") as string, paint.Get("m") as string, paint.Get("planar") as string }.Where(x => x != null)) + ")";
        }
        else
        {
            ok &= UxJson.Get(ov, "a", "texture") is string;
            form = "multiply by " + UxJson.Get(ov, "a", "texture");
        }
        if (UxGroundOverlay.WORLDS_PARTIAL.TryGetValue(lv.disc, out string partial) && !(lv.disc == "Sutherlin_Valley_WORLD" || UxGroundOverlay.For(lv).layers[0].material == "CR_Freestyle")) form += "; " + partial;
        UxTest.Report(ok, key + " ground overlay: " + form + ": " + nodes + " nodes of " + UxJson.Get(ov, "a", "materials") + ", " + weighted + " weighted (>= " + least + "); dropped: "
            + g?.Get("off_material_nodes") + " where the heightfield shows another material, " + g?.Get("eraser_nodes") + " on the eraser; " + ov.Get("seam_nodes") + " seam nodes; "
            + g?.Get("node_ft") + " ft a node");
    }

    // ============================================================================================== the ridable area
    /// A freestyle world's ridable-area check (UxNational.RidableCheck, run by the builder: a violation fails the build): its record in the
    /// work store's build_info.json says ok, every entity with collision reaches the square, no far scenery has collision, none was lost.
    static void Ridable(UxTest.Env env, UxLevelRow lv)
    {
        string key = UxCommon.LevelKey(lv);
        var bi = JsonOf(Path.Combine(env.scratch, "work", UxCommon.WorkName(lv), "build_info.json"));
        var r = UxJson.Get(bi, "rollout", "freestyle_world", "ridable") as JObj;
        if (r == null) { UxTest.Fail(key + " ridable: no rollout.freestyle_world.ridable record"); return; }
        var c = (JObj)r.Get("collision"); var f = (JObj)r.Get("far_scenery"); var k = (JObj)r.Get("kept_collision");
        bool ok = r.Get("ok") is bool b && b && UxJson.Arr(c.Get("outside")).Count == 0 && UxJson.Int(f.Get("with_collision")) == 0 && UxJson.Arr(k.Get("lost")).Count == 0
            && UxJson.Int(k.Get("with_collision")) + UxJson.Int(k.Get("render_only")) + UxJson.Int(k.Get("left_out")) == UxJson.Int(k.Get("untamed_entities"));
        var bd = r.Get("bounds") as JObj;      // the freestyle reset region (section 8): its asset ships the record's triangles, nothing in it collides
        // (a free ride world has no crowd region record: its perimeter grid is the "reset region" line of the walls gate)
        ok = ok && (bd != null ? bd.Get("tdf_state") as string == "ok" && UxJson.Int(bd.Get("in_reset_with_collision")) == 0 : UxCommon.IsFrWorld(lv));
        if (bd != null) UxTest.Log("     " + key + " reset region record: " + bd.Get("triangles") + " triangles, " + F(UxJson.Num(bd.Get("area_ft2")), "0") + " ft2, " +
            bd.Get("in_reset_render_only") + " entities inside it drawn without collision, " + bd.Get("physics_props_in_reset") + " physics props inside it kept, asset " + bd.Get("tdf") + " " + bd.Get("tdf_state"));
        UxTest.Report(ok, key + " ridable: " + c.Get("entities") + " entities with collision, all reaching the " + (bd != null ? "freestyle area (none out of reach in the reset region) inside the " : "") + F(2 * UxJson.Num(r.Get("half_ft"))) + " ft square (" +
            c.Get("crossing_edge") + " cross its edge); " + f.Get("drawn") + " far-scenery entities drawn, none with collision; " + k.Get("with_collision") + " of " +
            k.Get("untamed_entities") + " kept Untamed collision entities carry it (" + k.Get("render_only") + " --render-only, " + k.Get("left_out") + " left out)");
    }
    static JObj JsonOf(string path) => UxJson.Obj(UxJson.Parse(File.ReadAllText(path)));
    // ============================================================================================== the walls audit
    /// The walls audit of a built freestyle arena, world or the loading compound (Walls.cs): every model the scene draws must load as the client loads it (its surface is read
    /// by the model's name: a model renamed alone is skipped and its collision rides invisible, Del Sol Freestyle's funbox); the collision spots
    /// with nothing drawn within WallTolFt are listed (Untamed's own collision hulls are coarser than its models: rocks, tents, buildings).
    static void WallsGate(UxTest.Env env, UxLevelRow lv, string outDir)
    {
        string key = UxCommon.LevelKey(lv);
        var sw = Stopwatch.StartNew();
        var R = Walls.Audit(outDir);
        UxTest.Log("     " + key + " walls (" + F(sw.Elapsed.TotalSeconds) + " s):");
        Walls.Print(R, UxTest.Log, 100, 12);
        UxTest.Report(R.skipped.Count == 0 && R.drawn.Count > 0, key + " walls: " + R.drawn.Count + " drawn models load as the client loads them, " + R.skipped.Count + " skipped (" +
            R.skipped.Count(k => k.collides) + " of them colliding)");
        // Untamed's objects against ours (the work store's level.json): a FAIL gate on the freestyle worlds, listed on the arenas and the compound
        var ctx = env.Level(lv, "work", false); ctx.log = s => { };
        var objs = Walls.Coverage(ctx, R);
        var bad = Walls.PrintCoverage(objs, UxTest.Log);
        string what = key + " objects: " + objs.Count(b => b.Kept) + " kept Untamed objects, " + bad.Count + " drawn over less than " +
            Walls.CoverMinPct.ToString("0", CultureInfo.InvariantCulture) + " % of their render area (" + F(sw.Elapsed.TotalSeconds) + " s)";
        if (UxCommon.IsFmxWorld(lv)) UxTest.Report(bad.Count == 0, what);
        else UxTest.Log("     (report only) " + what);
        var uv = Walls.DiffuseUv(ctx, objs);
        foreach (var u in uv)
            UxTest.Log("       diffuse on the wrong UV set: " + u.material + " (" + u.template + ") draws " + u.picked + " (Untamed fetches it on " + u.pickedUv + ") on UV0; its normal map " +
                u.normal + " is on " + u.normalUv + "; " + u.objects + " objects, e.g. " + string.Join(", ", u.names));
        string uvWhat = key + " materials: " + uv.Count + " draw their diffuse (a UV1 atlas) on the tiled UV0";
        if (UxCommon.IsFmxWorld(lv)) UxTest.Report(uv.Count == 0, uvWhat);
        else UxTest.Log("     (report only) " + uvWhat);
        if (UxCommon.IsFmxWorld(lv)) WallsBoundary(ctx, lv, R, objs);
    }

    /// A free ride world's reset region against what the build stands on, not against UxCommon.FrWorldHalf, the constant the builder itself
    /// resets by (WallsBoundary's own line reads that constant back, so a wrong half passed it: Sutherlin Valley's start fault, issue #61).
    /// Along the four axes through the Untamed world's centre the ground grid (terrain/hf.npy; past the Untamed world's edge it holds its fill
    /// value, the grid's lowest ground) must reach FrGroundPastFreeFt beyond the free region (the builder resets 40 ft before the edge: a half
    /// too small puts riders back hundreds of feet inside the world, one too large lets them ride off the ground), and every free ride start
    /// (build_info assembly.freeride_starts) stands FrStartMarginFt or more from the reset band along x and z.
    static readonly (double lo, double hi) FrGroundPastFreeFt = (8.0, 64.0);
    const double FrStartMarginFt = 60.0;
    static void FrResetAgainstGround(UxContext ctx, UxLevelRow lv, UxFmxBounds.Region reg, string key, string asset)
    {
        double[] h = UxEntities.ReadNpy(ctx.work.ReadBytes("terrain/hf.npy"), out int[] shape);
        int n = shape[0]; double res = UxCommon.HfRes(lv), fill = double.MaxValue;
        foreach (double v in h) if (v < fill) fill = v;
        var (fx, fz) = UxCommon.SrcShift(lv);
        // the free run from (x, z) along (dx, dz), 1 ft steps, to the first reset point (the cell's inner edge to within 1 ft)
        double FreeRun(double x, double z, int dx, int dz) { double d = 0; while (d < 6000 && !reg.Hit(x + dx * (d + 1), z + dz * (d + 1))) d++; return d; }
        // the ground's reach from the centre along (dx, dz): the farthest sample on the axis that is not the fill value, as its centre's distance
        double GroundReach(int dx, int dz)
        {
            int c0 = (int)Math.Round(fx / res + n / 2.0 - 0.5), r0 = (int)Math.Round(n / 2.0 - 0.5 - fz / res); double far = double.NaN;
            for (int k = 0; ; k++)
            {
                int c = c0 + dx * k, r = r0 - dz * k;
                if (c < 0 || r < 0 || c >= n || r >= n) break;
                if (Math.Abs(h[r * n + c] - fill) > 1e-6) far = Math.Abs(dx != 0 ? (c - n / 2.0 + 0.5) * res - fx : (n / 2.0 - 0.5 - r) * res - fz);
            }
            return far;
        }
        var axes = new (string name, int dx, int dz)[] { ("+x", 1, 0), ("-x", -1, 0), ("+z", 0, 1), ("-z", 0, -1) };
        var parts = new List<string>(); bool reach = true;
        foreach (var a in axes)
        {
            double g = GroundReach(a.dx, a.dz), f = FreeRun(fx, fz, a.dx, a.dz), past = g - f;
            reach &= !double.IsNaN(g) && past >= FrGroundPastFreeFt.lo && past <= FrGroundPastFreeFt.hi;
            parts.Add(a.name + " ground " + F(g, "0") + " free " + F(f, "0"));
        }
        UxTest.Report(reach, key + " reset region against the ground: " + asset + ": the ground grid (terrain/hf.npy) reaches " + F(FrGroundPastFreeFt.lo, "0") + " - " +
            F(FrGroundPastFreeFt.hi, "0") + " ft past the free region on every axis from the world's centre (" + string.Join(", ", parts) + " ft)");
        var bi = ctx.work.ReadJsonObj("build_info.json");
        var starts = UxJson.Get(bi, "assembly", "freeride_starts", "starts") as List<object>;
        if (starts == null || starts.Count == 0) { UxTest.Fail(key + " reset region starts: build_info has no assembly.freeride_starts.starts"); return; }
        var near = new List<string>(); int ok = 0; double least = double.MaxValue; string leastAt = "";
        foreach (object o in starts)
        {
            var s = (List<object>)o; double x = UxJson.Num(s[1]), z = UxJson.Num(s[3]);
            double m = reg.Hit(x, z) ? 0 : axes.Min(a => FreeRun(x, z, a.dx, a.dz));
            if (m >= FrStartMarginFt) ok++; else near.Add("start " + s[0] + " at (" + F(x, "0") + ", " + F(z, "0") + ") " + F(m, "0") + " ft");
            if (m < least) { least = m; leastAt = "start " + s[0] + " at (" + F(x, "0") + ", " + F(z, "0") + ")"; }
        }
        UxTest.Report(near.Count == 0, key + " reset region starts: " + ok + " of " + starts.Count + " free ride starts stand " + F(FrStartMarginFt, "0") +
            " ft or more from the reset band along x and z (nearest: " + leastAt + ", " + F(least, "0") + " ft)" + (near.Count > 0 ? "; too near: " + string.Join("; ", near) : ""));
    }

    /// The freestyle reset region (UNTAMED_FMX_OUTDOOR.md section 8), from the built track's own "<slot>-fmxreset" asset (Walls.Audit reads it as
    /// the core does). Hard gates: Untamed's triangles are the crowd map's (re-read from the disc, moved by src_shift, float32-exact) and the
    /// record's; CLOSED: a flood over the grid's cells from the free-ride start, through no reset cell and no cell whose centre lies in a crowd
    /// triangle, never reaches the grid's border; COURSE CLEAR: the perimeter record's freestyle content (the -fmx.tdf07 centres, the starts,
    /// the ramps) has no point in the reset region, and no kept Untamed ramp object (by name or model) lies in it; everything within reach
    /// collides (every kept Untamed collision object and terrain part not out of reach). The split (Untamed / fence / cliff-top / open) and
    /// the banner fence distances are reported.
    static void WallsBoundary(UxContext ctx, UxLevelRow lv, Walls.Result R, List<Walls.Obj> objs)
    {
        string key = UxCommon.LevelKey(lv);
        var reg = R.region;
        if (reg == null || reg.grid == null) { UxTest.Fail(key + " reset region: the track ships no -fmxreset asset with a perimeter grid"); return; }
        if (UxCommon.IsFrWorld(lv))
        {   // a free ride world: no crowd map; the grid alone (reset past the Untamed world's edge less 40 ft), read back from the track's asset
            var (fx, fz) = UxCommon.SrcShift(lv); long nr = 0; foreach (bool b in reg.grid.reset) if (b) nr++;
            double lim = UxCommon.FrWorldHalf(lv);      // (UxCommon.FrWideWorlds: 3,456 ft)
            bool centreFree = !reg.Hit(fx, fz), edgeReset = reg.Hit(fx + lim, fz) && reg.Hit(fx - lim, fz) && reg.Hit(fx, fz + lim) && reg.Hit(fx, fz - lim);
            bool innerFree = !reg.Hit(fx + lim - 60, fz) && !reg.Hit(fx - lim + 60, fz) && !reg.Hit(fx, fz + lim - 60) && !reg.Hit(fx, fz - lim + 60);
            UxTest.Report(centreFree && edgeReset && innerFree, key + " reset region: " + R.regionAsset + ": grid " + reg.grid.n + " x " + reg.grid.n + " of " + reg.grid.cell + " ft, " + nr +
                " reset cells; the world's centre free " + centreFree + ", 60 ft inside its edge free " + innerFree + ", its edge reset " + edgeReset);
            FrResetAgainstGround(ctx, lv, reg, key, R.regionAsset);
            return;
        }
        var lj = ctx.work.ReadJsonObj("level.json");
        var rec = UxFmxBounds.FromRecord(lj.Get("fmx_reset") as JObj);
        var pm = UxJson.Get(lj, "fmx_reset", "perimeter") as JObj;
        // Untamed's triangles: the disc's crowd map, moved, = the asset's
        string map = rec?.rec?.Get("crowd_map") as string;
        var disc = UxFmxBounds.CrowdTriangles(ctx.disc.Read(map, "bxml"));
        var (dx, dz) = UxCommon.SrcShift(lv);
        bool untamed = disc.Count == reg.count;
        for (int t = 0; untamed && t < disc.Count; t++)
            for (int k = 0; untamed && k < 6; k++) untamed = (double)(float)(disc[t][k] + (k % 2 == 0 ? dx : dz)) == reg.tris[6 * t + k];
        bool same = rec != null && rec.grid != null && rec.count == reg.count;
        for (int k = 0; same && k < reg.grid.reset.Length; k++) same = rec.grid.reset[k] == reg.grid.reset[k];
        UxTest.Report(untamed && same, key + " reset region: " + R.regionAsset + ": Untamed's " + reg.count + " crowd triangles (" + map + ") unchanged " + untamed + ", = level.json " + same);
        // CLOSED
        int N = reg.grid.n; double c = reg.grid.cell, x0 = reg.grid.x0;
        double[] st = UxJson.Get(lj, "freeride_start", "position") is List<object> sp ? new[] { UxJson.Num(sp[0]), UxJson.Num(sp[2]) } : null;
        bool closed = st != null && !reg.Hit(st[0], st[1]); long reached = 0;
        if (closed)
        {
            var seen = new bool[N * N]; var q = new Queue<int>();
            int s0 = (int)Math.Floor((st[1] - x0) / c) * N + (int)Math.Floor((st[0] - x0) / c); seen[s0] = true; q.Enqueue(s0);
            while (q.Count > 0)
            {
                int k = q.Dequeue(), i = k % N, j = k / N; reached++;
                if (i == 0 || j == 0 || i == N - 1 || j == N - 1) { closed = false; break; }
                foreach (int m in new[] { k - 1, k + 1, k - N, k + N })
                    if (!seen[m]) { seen[m] = true; int mi = m % N, mj = m / N; if (!reg.grid.reset[m] && !reg.TriHit(x0 + (mi + 0.5) * c, x0 + (mj + 0.5) * c)) q.Enqueue(m); }
            }
        }
        var split = pm?.Get("split") as JObj; var gate = pm?.Get("gate") as JObj;
        UxTest.Report(closed, key + " perimeter CLOSED: a flood from the free-ride start over " + reached + " cells of " + F(c, "0") + " ft never reaches the square's edge; perimeter " +
            pm?.Get("perimeter_ft") + " ft: Untamed crowd " + split?.Get("untamed_pct") + " %, fence " + split?.Get("fence_pct") + " %, cliff-top " + split?.Get("cliff_pct") + " %, open " + split?.Get("open_pct") +
            " % (" + split?.Get("untamed_ft") + " / " + split?.Get("fence_ft") + " / " + split?.Get("cliff_ft") + " / " + split?.Get("open_ft") + " ft); inside " + F(UxJson.Num(pm?.Get("inside_area_ft2") ?? 0.0) / 1e6, "0.00") + " M ft2");
        // COURSE CLEAR
        var ramps = objs.Where(b => b.Kept && System.Text.RegularExpressions.Regex.IsMatch(b.name ?? "", @"^(FS_|Freestyle|.*Fun[Bb]ox|.*Kicker|.*Ramp|.*_FMX)") || b.Kept && System.Text.RegularExpressions.Regex.IsMatch(b.model ?? "", @"^(FS_|Freestyle|.*Fun[Bb]ox|.*Kicker|.*Ramp|.*_FMX)")).ToList();
        var rampsIn = ramps.Where(b => reg.Hit(b.x, b.z)).ToList();
        foreach (var b in rampsIn) UxTest.Log("       RAMP IN THE RESET REGION: " + b.name + " at x " + F(b.x) + " z " + F(b.z));
        long cin = gate != null ? UxJson.Int(gate.Get("content_in_reset")) : -1;
        UxTest.Report(cin == 0 && rampsIn.Count == 0, key + " perimeter COURSE CLEAR: " + gate?.Get("content_points") + " freestyle content points (lines, starts, ramps), " + cin + " in the reset region; " +
            ramps.Count + " kept ramp objects, " + rampsIn.Count + " in it; minimum clearance " + gate?.Get("min_clearance_ft") + " ft (at " + UxJson.Dumps(gate?.Get("min_clearance_at")) + ")");
        var fence = UxJson.Get(lj, "fmx_reset", "fence") as JObj;
        UxTest.Log("     " + key + " banner fence line: " + (fence == null ? "?" : fence.Get("count") + " pieces within 300 ft of Untamed's crowd triangles: min " + fence.Get("min_ft") + " / median " +
            fence.Get("median_ft") + " / max " + fence.Get("max_ft") + " ft (" + fence.Get("inside") + " inside); fence offset " + pm?.Get("fence_offset_ft") + " ft"));
        // everything within reach collides
        var inObjs = objs.Where(b => b.Kept && b.untamedCollision && !reg.BoxUnreachable(b.x, b.x, b.z, b.z)).ToList();
        var lost = inObjs.Where(b => !b.ourCollision).ToList();
        var outObjs = objs.Where(b => b.Kept && b.untamedCollision && reg.BoxUnreachable(b.x, b.x, b.z, b.z)).ToList();
        foreach (var b in lost.Take(20)) UxTest.Log("       NO COLLISION within reach: " + b.name + " [" + b.type + " " + b.id + ", " + b.model + "] at x " + F(b.x) + " z " + F(b.z));
        var collNames = new HashSet<string>(R.collision.Select(p => p.name ?? ""), StringComparer.Ordinal);
        int partsIn = 0, partsOut = 0; var partsLost = new List<string>();
        foreach (var p in R.drawn.Where(p => (p.name ?? "").StartsWith("UXT_", StringComparison.Ordinal)))
        {
            double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
            for (int i = 0; i < p.T.Length; i += 3) { a0 = Math.Min(a0, p.T[i]); a1 = Math.Max(a1, p.T[i]); b0 = Math.Min(b0, p.T[i + 2]); b1 = Math.Max(b1, p.T[i + 2]); }
            if (reg.BoxUnreachable(a0, a1, b0, b1)) { partsOut++; continue; }
            partsIn++;
            if (!collNames.Contains(p.name)) partsLost.Add(p.name);
        }
        foreach (string nm in partsLost.Take(20)) UxTest.Log("       NO COLLISION within reach: terrain part " + nm);
        UxTest.Report(lost.Count == 0 && partsLost.Count == 0, key + " reset region collision: " + (inObjs.Count - lost.Count) + " of " + inObjs.Count + " kept Untamed collision objects within reach collide, " +
            (partsIn - partsLost.Count) + " of " + partsIn + " terrain parts within reach collide; out of reach: " + outObjs.Count(b => !b.ourCollision) + " objects drawn only (" +
            outObjs.Count(b => b.ourCollision) + " still colliding: their placed box reaches in), " + partsOut + " terrain parts");
    }

    // ============================================================================================== the teeth scan
    /// What the lift may still add on any national (the eraser's modelled mip-blur leak: 0.0 - 4.6 ft2 measured, Kittery Point the most).
    const double TeethLiftFt2 = 10.0;
    /// Per national with terrain parts: the covered area allowed in the race corridor and in all, ft2 (the heightfield's own residual, the
    /// same without any lift: kept ground and a vertical or undercut rock face in one cell, at cliff lips and tunnel portals; measured
    /// (UNTAMED_NATIONALS.md M12 / M13) and rounded up by about 15 %, a corridor of at most 0.2 ft2 to 2).
    static readonly Dictionary<string, (double corridor, double all)> TeethLimits = new Dictionary<string, (double, double)>(StringComparer.Ordinal)
    {
        { "clearwater", (12, 475) }, { "coyoteridge", (2, 245) }, { "crawley", (175, 215) }, { "crawleyb", (175, 215) }, { "delsol", (2, 250) },
        { "greenfield", (40, 90) }, { "kittery", (385, 1075) }, { "lakewood", (2, 165) }, { "pinelakes", (290, 785) }, { "splitoak", (2, 50) },
        { "splitoakb", (2, 50) },
        // the outdoor freestyle worlds (UNTAMED_FMX_OUTDOOR.md sections 6.3 and 7, the 2,048 squares; the corridor: their freestyle lines): the same rule
        { "sutherlin-fmx", (2, 35) }, { "clearwater-fmx", (2, 5) }, { "delsol-fmx", (14, 140) }, { "coyoteridge-fmx", (2, 2100) },
        // the event courses (plan-event-tracks.md; the corridor: the course's lap): the same rule (delsol-sm measured 0.0 / 2.6 ft2)
        { "delsol-sm", (2, 5) }, { "crawley-sm", (2, 5) }, { "coyoteridge-opx", (2, 1800) },       // (coyoteridge-opx measured 0.0 / 1,535 ft2: its 4,096 square holds the freestyle hills, as coyoteridge-fmx)
        { "splitoak-sm", (2, 50) },        // courses-b (measured 0.0 / 41.7 ft2)
        { "pinelakes-sm", (15, 350) },     // (measured 11.1 / 302.5 ft2 since its pavement, PL_Curb among it, is drawn as own-texture parts over an erased heightfield; 5,514 / 7,390 before)
        { "pinelakes-opx", (2, 4150) },    // courses-b (measured 0.0 / 3,604 ft2: the 4,096 square holds the supermoto's curbs and the national's rock parts)
        { "clearwater-sm", (2, 5) },       // courses-a (measured 0.0 / 0.0 ft2)
        { "clearwater-oval", (2, 5) },     // the authored oval (measured 0.0 / 2.6 ft2)
        { "crawley-oval", (2, 5) },        // the authored speedway (UxAuthored; measured 0.0 / 0.0 ft2)
        { "compound-race", (2, 5) },       // the loading compound race (UxAuthored.Path; measured 0.0 / 2.9 ft2)
        { "pinelakes-road", (2, 275) },     // the authored mountain road run (UxAuthored.Waypoint.cs; measured 0.0 / 238.4 ft2: the 4,096 square's curbs and rock parts, off the road)
        { "pinelakes-road-down", (2, 275) },  // the same road downhill (the same square and parts)
        { "pinelakes-lake", (2, 750) },  // the dirt lake road (first build: 0.0 in the corridor, 652.1 in all: rocks and parts off the road)
        { "pinelakes-lake-right", (2, 750) },  // the same road the other way
        { "splitoak-road-right", (2, 750) },  // Split Oak's outer dirt road (built: 0.0 in the corridor, 3.8 ft2 in all)
        { "splitoak-road-left", (2, 750) },  // the same road the other way
        { "greenfield-trail-wp", (2, 110) },  // the trail run (built: 0.0 in the corridor, 91.1 ft2 in all, five clusters under 0.6 ft deep, off the trail)
        { "greenfield-sm", (2, 10) },      // courses-a (measured 0.0 / 6.3 ft2)
        { "kittery-opx", (25, 1205) },     // courses-c (measured 21.2 / 1,046.9 ft2: Kittery's rock parts, as its national (385, 1075))
        { "lakewood-opx", (7, 295) },      // courses-c (measured 5.2 / 254.7 ft2, the corridor's in clusters < 5 ft2)
        { "lakewood-opx1", (2, 80) },      // courses-c (measured 0.0 / 66.9 ft2; the whole world at 2 ft)
        { "kittery-wp", (2, 930) },        // wp-pilot (measured 0.0 / 807.3 ft2; the corridor: the -wp start chute only; Kittery's rock parts, as kittery-opx)
        { "delsol-wp", (2, 5) }, { "splitoak-wp", (2, 5) }, { "greenfield-wp", (2, 5) },      // wp-pilot's first draft builds (measured 0.0 / 0.0, 0.0 / 0.4, 0.0 / 0.0 ft2)
    };

    /// The teeth scan of a built national (outDir: its track folder; its work store in <scratch>/work): the DISP and the bump models from the
    /// built track, the part samples from the work store's terrain stage (UxHfUnder.Prepare; the not-drawn materials of build_info's
    /// hf_under_parts record, none without it).
    static void Teeth(UxTest.Env env, UxLevelRow lv, string outDir)
    {
        string key = UxCommon.LevelKey(lv);
        var scenes = Directory.Exists(outDir) ? Directory.GetFiles(outDir, "*.dx9.scene") : new string[0];
        if (scenes.Length != 1) { UxTest.Fail(key + " teeth: no built track in " + outDir + " (run build first)"); return; }
        string slot = Path.GetFileName(scenes[0]); slot = slot.Substring(0, slot.Length - ".dx9.scene".Length);
        var sw = Stopwatch.StartNew();
        var ctx = env.Level(lv, "work", false); ctx.log = s => { };
        var bi = ctx.work.ReadJsonObj("build_info.json");
        var src = UxTerrainStage.OpenTrnColView(ctx.disc, ctx.work);
        var ex = UxEntities.ReadNpy(ctx.work.ReadBytes("terrain/excluded_tris.npy"), out _).Select(v => (int)v).ToArray();
        double[] stage = UxEntities.ReadNpy(ctx.work.ReadBytes("terrain/hf.npy"), out int[] shape);
        int n = shape[0];
        var notDrawn = new HashSet<string>(StringComparer.Ordinal);
        if (UxJson.Get(bi, "assembly", "hf_under_parts", "not_drawn_materials") is List<object> nd) foreach (object m in nd) notDrawn.Add((string)m);
        var pp = UxHfUnder.Prepare(stage, n, src, ex, k => !notDrawn.Contains(src.mats[k]), src.lift);
        if (pp.nv == 0) { UxTest.Log("     " + key + " teeth: no visible terrain part samples (no parts)"); return; }
        // the built track: DISP, bump models (the eraser apart), race corridor
        var ts = new UxTrackSet(slot, File.ReadAllBytes(Path.Combine(outDir, slot + ".dx9.database")), File.ReadAllBytes(Path.Combine(outDir, slot + ".dx9.package")));
        var TA = new UxTemplateAssets(ts);
        var subs = UxPcScene.Load(File.ReadAllBytes(scenes[0]));
        string dispName = (string)UxJson.Get(bi, "assembly", "base", "hf_roles", "by_role", "Custom_DISP");
        var dt = new UxPcTexture(TA.Logical(ts.Get(dispName, "texture")));
        if (dt.recs[0].w != n || dt.recs[0].h != n) throw new UxException("DISP " + dt.recs[0].w + " x " + dt.recs[0].h + ", hf.npy " + n);
        var disp = new double[n * n];
        for (int i = 0; i < disp.Length; i++) disp[i] = (double)UxBin.F32LE(dt.entries[0], 4 * i) * UxCommon.HEIGHT_SCALE;
        bool Eraser(UxElem e) => ((UxEntities.GetValue(UxEntities.PropsOf(e)["ModelAsset"]) as JObj)?.Get("asset") as string ?? "").StartsWith("UXH_", StringComparison.Ordinal);
        var draws = UxBuildTrack.BumpDraws(subs, ts, TA, null, null, e => !Eraser(e));
        var (lift, _) = UxHfUnder.BumpLift(draws, n, src.x0, src.z1, src.res, null);
        draws = null;
        bool[] erased = null; int eraserModels = 0;
        foreach (var sub in subs)
            foreach (var e in sub.Entities())
            {
                if (UxPcScene.Ns(e) != "HFBumpModelRSData" || !Eraser(e)) continue;
                eraserModels++;
                var P = UxEntities.PropsOf(e);
                string sa = (UxEntities.GetValue(P["SurfaceAsset"]) as JObj)?.Get("asset") as string;
                double[] M = UxPcScene.GetMatrix(e);
                var V = new List<double>(); var F = new List<int>();
                foreach (var g in UxRmesh.ReadSurface(TA.Logical(ts.Get(sa, "surface"))))
                {
                    int b = V.Count / 3;
                    for (int i = 0; i < g.VertexCount; i++)
                    {
                        int vo = i * UxRmesh.STRIDE;
                        double x = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo)), y = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 2)), z = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 4));
                        for (int c = 0; c < 3; c++) V.Add(z * M[8 + c] + y * M[4 + c] + x * M[c] + M[12 + c]);
                    }
                    foreach (int t in UxRmesh.StripToTris(g.strip)) F.Add(b + t);
                }
                // an erased sample: its whole 1 ft square covered (the four points 0.45 ft from its centre)
                bool[] all = null;
                foreach (double dx in new[] { -0.45, 0.45 })
                    foreach (double dz in new[] { -0.45, 0.45 })
                    {
                        var cov = UxTerrainStage.RasterCovered(V.ToArray(), F.ToArray(), F.Count / 3, src.x0 + dx, src.z1 + dz, src.res, n, n);
                        if (all == null) all = cov; else for (int i = 0; i < all.Length; i++) all[i] &= cov[i];
                    }
                if (erased == null) erased = all; else for (int i = 0; i < erased.Length; i++) erased[i] |= all[i];
            }
        long nErased = 0; if (erased != null) foreach (bool b in erased) if (b) nErased++;
        // the race corridor (a national: its shipped race line); a freestyle world ships none: its freestyle lines in the crop frame, the
        // builder's guard tdf (UxBuildTrack.GuardTdf)
        byte[] tdfBytes = UxCommon.IsFmxWorld(lv) ? UxTdf07.Convert(UxNational.ShiftTdf(ctx.disc.ReadTdf(), lv), out _, true, true, "off")
            : TA.Logical(ts.Get(slot + UxCommon.RaceTdfSuffix(lv, slot), "tdf"));      // (a waypoint race ships "<slot>-wp": phase W)
        bool[] corridor = UxDirtLook.CorridorMask(tdfBytes, n - 1, n);
        var withLift = UxHfEraser.Scan(pp, disp, UxHfEraser.EffectiveLift(lift, erased, n), stage, src.x0, src.z1, src.res, corridor);
        var alone = UxHfEraser.Scan(pp, disp, new double[n * n], stage, src.x0, src.z1, src.res, corridor);
        double fromLift = withLift.area - alone.area;
        UxTest.Log("     " + key + " teeth (" + F(sw.Elapsed.TotalSeconds) + " s): " + eraserModels + " eraser models (" + nErased + " samples erased); drawn terrain " + withLift.Line());
        UxTest.Log("       the heightfield alone (no lift): " + alone.Line() + "; the lift adds " + F(fromLift, "0.0") + " ft2");
        // the largest clusters, then the deepest and those in the corridor that are not among them
        var shown = withLift.clusters.Take(8).ToList();
        foreach (var c in withLift.clusters.OrderByDescending(c => c.maxDepth).Take(5).Concat(withLift.clusters.Where(c => c.pinPct > 0))) if (!shown.Contains(c)) shown.Add(c);
        foreach (var c in shown)
            UxTest.Log("       cluster " + F(c.area, "0.0").PadLeft(7) + " ft2 at x " + F(c.x, "0.0").PadLeft(7) + " z " + F(c.z, "0.0").PadLeft(7) + "  depth max " + F(c.maxDepth, "0.00") +
                " p90 " + F(c.p90, "0.00") + " ft, sheet p90 " + F(c.sheetP90, "0.00") + " max " + F(c.sheetMax, "0.00") + " ft, kept-ground cells " + F(c.keptPct, "0") + " %, corridor " + F(c.pinPct, "0") + " %");
        if (!TeethLimits.TryGetValue(lv.shortName, out var lim)) { UxTest.Fail(key + " teeth: no TeethLimits row for a national with terrain parts"); return; }
        UxTest.Report(eraserModels > 0 && fromLift <= TeethLiftFt2 && withLift.CorridorArea <= lim.corridor && withLift.area <= lim.all,
            key + " teeth: an eraser is drawn, the lift adds " + F(fromLift, "0.0") + " ft2 (<= " + F(TeethLiftFt2, "0") + "), " + F(withLift.CorridorArea, "0.0") +
            " ft2 covered in the race corridor (<= " + F(lim.corridor, "0") + "), " + F(withLift.area, "0.0") + " ft2 in all (<= " + F(lim.all, "0") + ")");
    }

    static void Variant(UxTest.Env env, UxBuildShared shared, UxLevelRow lv, string name, Action<UxTrackOptions> set)
    {
        var o = UxTrackOptions.ForLevel(lv); set(o);
        string outDir = Path.Combine(env.scratch, "variants", lv.shortName + "@" + name);
        var sw = Stopwatch.StartNew();
        var r = Run(env, shared, lv, outDir, "variantwork", o);
        UxTest.Log("     built in " + F(sw.Elapsed.TotalSeconds) + " s; package " + Mb(r.packageBytes) + " MB");
        var dx9 = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in Hashes(outDir)) if (kv.Key.Contains(".dx9.")) dx9[kv.Key] = kv.Value;
        Check(lv.disc + " @" + name + ": the four track files", lv.shortName + "@" + name, dx9);
        if (o.packing != "lzx")
        {   // another package form holds the same resources: every one decodes to the lzx build's bytes (when that build is in <scratch>/out)
            string lzxDir = Path.Combine(env.scratch, "out", lv.shortName);
            if (!File.Exists(Path.Combine(lzxDir, r.slot + ".dx9.package"))) { UxTest.Skip(lv.disc + " @" + name + ": no lzx build in " + lzxDir + " to compare the resources with (run build first)"); return; }
            var a = Set(lzxDir, r.slot); var b = Set(outDir, r.slot);
            int same = 0, n = Math.Min(a.assets.Count, b.assets.Count);
            for (int i = 0; i < n; i++) if (a.assets[i].name == b.assets[i].name && a.assets[i].type == b.assets[i].type && UxBin.Same(a.ReadLogical(a.assets[i]), b.ReadLogical(b.assets[i]))) same++;
            UxTest.Report(a.assets.Count == b.assets.Count && same == n, lv.disc + " @" + name + ": " + same + " of " + a.assets.Count + " resources decode to the lzx build's bytes, same order");
        }
    }

    static void Determinism(UxTest.Env env, UxBuildShared shared, UxLevelRow lv)
    {
        var lists = new List<SortedDictionary<string, string>>(); var names = new[] { "run A (all threads)", "run B (all threads, again, no shared state)", "run C (one thread)" };
        for (int i = 0; i < 3; i++)
        {
            var o = UxTrackOptions.ForLevel(lv); o.threads = i == 2 ? 1 : 0;
            string outDir = Path.Combine(env.scratch, "det" + i, lv.shortName);
            var sw = Stopwatch.StartNew();
            if (i == 1)
            {   // the short entry point: no shared state, the disc taken from the level's own volume
                var ctx = env.Level(lv, "detwork" + i, true); ctx.log = s => { };
                if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
                UxBuildTrack.Build(ctx, o, outDir);
            }
            else Run(env, shared, lv, outDir, "detwork" + i, o);
            var all = Hashes(outDir);
            foreach (var kv in Hashes(Path.Combine(env.scratch, "detwork" + i, UxCommon.WorkName(lv)))) all["work/" + kv.Key] = kv.Value;
            lists.Add(all);
            UxTest.Log("     " + names[i] + ": " + F(sw.Elapsed.TotalSeconds) + " s, " + all.Count + " files");
        }
        bool Same(SortedDictionary<string, string> x, SortedDictionary<string, string> y) => x.Count == y.Count && x.All(kv => y.TryGetValue(kv.Key, out string v) && v == kv.Value);
        UxTest.Report(Same(lists[0], lists[1]), UxCommon.LevelKey(lv) + ": two runs write the same files (track folder and work store)");
        UxTest.Report(Same(lists[0], lists[2]), UxCommon.LevelKey(lv) + ": a one-thread run writes the same files");
        foreach (var kv in lists[0]) foreach (int j in new[] { 1, 2 })
            if (!lists[j].TryGetValue(kv.Key, out string v) || v != kv.Value) UxTest.Log("       " + names[j] + " differs: " + kv.Key);
    }

    static void Cancel(UxTest.Env env, UxBuildShared shared, UxLevelRow lv)
    {
        foreach (int ms in new[] { 0, 1500, 5000, 9000 })
        {   // a build cancelled after ms milliseconds must end soon with an OperationCanceledException (also inside an AggregateException)
            var ctx = env.Level(lv, "cancelwork", true); ctx.log = s => { };
            string outDir = Path.Combine(env.scratch, "cancel", lv.shortName);
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            using (var cts = new System.Threading.CancellationTokenSource())
            {
                var sw = Stopwatch.StartNew(); string how = "finished"; double at = 0;
                if (ms == 0) cts.Cancel(); else cts.CancelAfter(ms);
                cts.Token.Register(() => at = sw.Elapsed.TotalSeconds);
                try { UxBuildTrack.Build(ctx, env.disc, UxTrackOptions.ForLevel(lv), outDir, null, cts.Token, shared); }
                catch (OperationCanceledException) { how = "OperationCanceledException"; }
                catch (AggregateException e) { how = "AggregateException"; foreach (var x in e.Flatten().InnerExceptions) how += " [" + x.GetType().Name + "]"; }
                catch (Exception e) { how = e.GetType().Name + ": " + e.Message; }
                double late = sw.Elapsed.TotalSeconds - at;
                UxTest.Report(how == "OperationCanceledException" && late < 3.0, UxCommon.LevelKey(lv) + ": cancelled after " + F(ms / 1000.0) + " s -> " + how + " " + F(late) + " s later");
            }
        }
    }

    /// --core-blobs: per compressed resource of the package, its stored bytes and what the client's reader decodes them to, for the C core's
    /// reader (core_lzx_test.sh). Scratch only: the decoded bytes are game content.
    static UxTrackSet Set(string dir, string slot) =>
        new UxTrackSet(slot, File.ReadAllBytes(Path.Combine(dir, slot + ".dx9.database")), File.ReadAllBytes(Path.Combine(dir, slot + ".dx9.package")));
    static void WriteCoreBlobs(UxTest.Env env, UxLevelRow lv, string dir, string slot)
    {
        Directory.CreateDirectory(Path.Combine(env.scratch, "coreblobs"));
        var p = Set(dir, slot); int n = 0;
        using (var w = new BinaryWriter(File.Create(Path.Combine(env.scratch, "coreblobs", lv.shortName + ".bin"))))
            foreach (var m in p.assets)
            {
                if (!m.compressed) continue;
                byte[] blob = p.Blob(m), b = p.ReadLogical(m);
                w.Write(blob.Length); w.Write(blob); w.Write(b.Length); w.Write(b); n++;
            }
        UxTest.Log("     core blobs: " + n + " compressed resources -> " + Path.Combine(env.scratch, "coreblobs", lv.shortName + ".bin"));
    }

    // ============================================================================================== units without the disc
    static void LzxCases(UxTest.Env env)
    {
        UxTest.Section("UxLzxEncoder: synthetic inputs");
        int[] sizes = { 1, 2, 3, 4, 17, 255, 256, 257, 258, 1000, 4095, 32766, 32767, 32768, 32769, 32770, 40000, 65534, 65535, 65536, 65537, 65538, 98304, 131071, 131072, 131073, 200001, 300000 };
        string[] kinds = { "zeros", "one byte", "period 2", "period 3", "period 257", "ramp", "words", "sparse", "noise", "noise then copy", "runs" };
        Directory.CreateDirectory(Path.Combine(env.scratch, "coreblobs"));
        int cases = 0, bad = 0; long raw = 0, packed = 0;
        using (var w = new BinaryWriter(File.Create(Path.Combine(env.scratch, "coreblobs", "_cases.bin"))))
            foreach (int n in sizes)
                for (int k = 0; k < kinds.Length; k++)
                {
                    var d = new byte[n]; uint x = (uint)(n * 2654435761u + k * 40503u + 1);
                    uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
                    for (int i = 0; i < n; i++)
                        switch (k)
                        {
                            case 0: d[i] = 0; break;
                            case 1: d[i] = 0xE8; break;
                            case 2: d[i] = (byte)(i % 2 == 0 ? 0x41 : 0x42); break;
                            case 3: d[i] = (byte)(i % 3); break;
                            case 4: d[i] = (byte)(i % 257 * 7); break;
                            case 5: d[i] = (byte)(i >> 3); break;
                            case 6: d[i] = (byte)("the quick brown fox jumps over the lazy dog "[(int)((i + (i / 44) * (Next() % 3)) % 44)]); break;
                            case 7: d[i] = (byte)(Next() % 97 == 0 ? Next() : 0); break;
                            case 8: d[i] = (byte)Next(); break;
                            case 9: d[i] = i < n / 2 || n < 8 ? (byte)Next() : d[i - n / 2]; break;
                            default: d[i] = (byte)(i == 0 || Next() % 23 == 0 ? Next() : d[i - 1]); break;
                        }
                    foreach (bool lzx in new[] { true, false })
                    {
                        cases++;
                        byte[] blob = lzx ? UxLzxEncoder.EncodeBlob(d) : UxLzxEncoder.StoredBlob(d);
                        bool ok;
                        try { ok = UxBin.Same(UxPkg.Decode(blob), d) && UxBin.Same(UxPkg.RfxLzx(blob), d); } catch (Exception e) { ok = false; UxTest.Log("       " + e.Message); }
                        if (!ok) { bad++; if (bad <= 8) UxTest.Log("       " + (lzx ? "lzx" : "stored") + " " + n + " bytes of '" + kinds[k] + "' does not decode to the input"); }
                        if (lzx) { raw += n; packed += blob.Length; }
                        w.Write(blob.Length); w.Write(blob); w.Write(d.Length); w.Write(d);
                    }
                }
        UxTest.Report(bad == 0, "UxLzxEncoder: " + cases + " blobs (" + sizes.Length + " sizes x " + kinds.Length + " contents, LZX and stored) decode to their input through LzxDecoder and the client's reader; LZX " +
            raw + " -> " + packed + " bytes");
    }

    static void Half()
    {
        UxTest.Section("float16 <-> float32");
        int bad = 0;
        for (int h = 0; h < 65536; h++) { float f = UxWater.HalfToFloat((ushort)h); if (!float.IsNaN(f) && UxWater.FloatToHalf(f) != (ushort)h) bad++; }
        UxTest.Report(bad == 0 && UxWater.FloatToHalf(1.00048828125f) == 0x3C00 && UxWater.FloatToHalf(1.00146484375f) == 0x3C02 && UxWater.FloatToHalf(65520f) == 0x7C00
            && UxWater.FloatToHalf(2.98023224e-08f) == 0 && UxWater.FloatToHalf(2.98023259e-08f) == 1 && UxWater.FloatToHalf(-2f) == 0xC000,
            "half <-> float: 65536 halves round trip, ties to even, overflow and underflow (" + bad + " differ)");
    }
}
