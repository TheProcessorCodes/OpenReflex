// TEST ONLY (tests/gearmods/scan_cache_test.sh): KitPacks.ScanCache - a rescan of Mods/Gear reads again only the packs whose folder changed.
//   ScanCacheTest <scratch dir> <packed Database dir> [copies]
// Makes <copies> pack folders (default 185, the size of a big Mods/Gear seen in a report) from the original game's MXTables_DLC003 (a packed
// install: the .dx9.package files are needed). That table declares no gear, so each folder is read in full and listed as a problem: the scan
// cache keeps problems as it keeps packs (GeicoTest checks that a pack taken again builds the same catalog). Scans <scratch>/Gear with one
// ScanCache: the first reads every folder, the second none (the same problems), a touched folder is read again alone, a removed one is
// forgotten. Prints the times. Exit 0: SCAN CACHE PASS.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Reflex.Port.Content;

static class ScanCacheTest
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) fails++; }

    static int Main(string[] args)
    {
        string scratch = args[0], db = args[1]; int copies = args.Length > 2 ? int.Parse(args[2]) : 185;
        string gear = Path.Combine(scratch, "Gear");
        if (Directory.Exists(gear)) Directory.Delete(gear, true);
        Directory.CreateDirectory(gear);
        var src = Directory.GetFiles(db).Where(f =>
        {
            string n = Path.GetFileName(f);
            return n.StartsWith("MXTables_DLC003.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("MXUI_DLC003.", StringComparison.OrdinalIgnoreCase);
        }).ToList();
        if (!src.Any(f => f.EndsWith("MXTables_DLC003.dx9.package", StringComparison.OrdinalIgnoreCase))) { Console.WriteLine("no MXTables_DLC003.dx9.package in " + db + " (a packed install is needed)"); return 2; }
        for (int i = 0; i < copies; i++)
        {
            string dir = Path.Combine(gear, "pack" + i.ToString("000"));
            Directory.CreateDirectory(dir);
            foreach (var f in src) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            File.WriteAllText(Path.Combine(dir, "mod.ini"), "name=Pack " + i + "\n");
        }

        var cache = new KitPacks.ScanCache();
        (List<KitPack> packs, List<string> problems, long ms) Scan()
        {
            var w = Stopwatch.StartNew();
            cache.BeginScan();
            var problems = new List<KitPacks.Problem>();
            var packs = KitPacks.Scan(gear, problems, reuse: cache);
            cache.EndScan();
            return (packs, problems.Select(p => p.ToString()).ToList(), w.ElapsedMilliseconds);
        }
        var plain = new List<KitPacks.Problem>();
        var wp = Stopwatch.StartNew();
        KitPacks.Scan(gear, plain);
        Console.WriteLine("scan without the cache: " + plain.Count + " problems, " + wp.ElapsedMilliseconds + " ms");

        var a = Scan();
        Console.WriteLine("first scan: " + a.problems.Count + " problems, " + a.ms + " ms (" + cache.Read + " read, " + cache.Reused + " unchanged)");
        Console.WriteLine("  e.g. " + a.problems.FirstOrDefault());
        Check(a.packs.Count == 0 && a.problems.Count == copies && a.problems.SequenceEqual(plain.Select(p => p.ToString())), "every folder is the same problem as without the cache");
        Check(cache.Read == copies && cache.Reused == 0, "first scan reads all " + copies);

        var b = Scan();
        Console.WriteLine("second scan: " + b.problems.Count + " problems, " + b.ms + " ms (" + cache.Read + " read, " + cache.Reused + " unchanged)");
        Check(cache.Read == 0 && cache.Reused == copies, "second scan reads none");
        Check(b.problems.SequenceEqual(a.problems), "the same problems");

        string touched = Path.Combine(gear, "pack005", "mod.ini");
        File.WriteAllText(touched, "name=Pack 5 renamed\n");
        File.SetLastWriteTimeUtc(touched, DateTime.UtcNow.AddMinutes(1));
        Directory.Delete(Path.Combine(gear, "pack007"), true);
        var c = Scan();
        Console.WriteLine("third scan: " + c.problems.Count + " problems, " + c.ms + " ms (" + cache.Read + " read, " + cache.Reused + " unchanged)");
        Check(cache.Read == 1 && cache.Reused == copies - 2, "only the touched folder is read again");
        Check(c.problems.Count == copies - 1 && !c.problems.Any(p => p.Contains("pack007")), "the removed folder is gone");

        Directory.CreateDirectory(Path.Combine(gear, "pack007"));
        foreach (var f in src) File.Copy(f, Path.Combine(gear, "pack007", Path.GetFileName(f)));
        var d = Scan();
        Check(cache.Read == 1 && d.problems.Count == copies, "a folder put back is read again (" + cache.Read + " read)");

        Console.WriteLine(fails == 0 ? "SCAN CACHE PASS" : "SCAN CACHE FAIL (" + fails + ")");
        return fails == 0 ? 0 : 1;
    }
}
