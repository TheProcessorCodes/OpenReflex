// tests/mxunleashed_import: MX Unleashed converted from its disc image (PS2 or Xbox) with the Unleashed converter, outside Unity (build.sh).
//   MxuImport.dll list <iso>
//       the disc (PS2 / Xbox) and its tracks.
//   MxuImport.dll convert <data files dir> <iso> <reflex library> <out dir> [--no-scenery] <track id | source id | all>...
//       UnConvert.ConvertLevel for each track ("MxuNat01" or "nat01"), every file written under <out dir> as the library has it
//       (Database/UNL_<id>.dx9.*, Assets/unleashed/UNL_<id>/*). Prints per track: files, bytes, seconds, level.json's notes.
//       Exit 0 when every track converted.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Reflex.Port.Content.UnleashedImport;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "list")
        {
            using (var v = MxuVolume.Open(args[1]))
            {
                Console.WriteLine("disc: " + v.Platform);
                foreach (string id in v.TrackIds()) Console.WriteLine(id);
            }
            return 0;
        }
        if (args.Length < 6 || args[0] != "convert") { Console.Error.WriteLine("usage: convert <data files dir> <iso> <reflex library> <out dir> [--no-scenery] <track>... | list <iso>"); return 2; }
        string data = args[1], iso = args[2], reflex = args[3], outDir = args[4];
        UnData.Loader = name => { string p = Path.Combine(data, name); return File.Exists(p) ? File.ReadAllText(p) : null; };
        var want = new List<UnCatalogEntry>();
        for (int a = 5; a < args.Length; a++)
        {
            if (args[a] == "--no-scenery") { UnConvert.Scenery = null; continue; }
            bool any = false;
            foreach (var e in UnConvert.MxuCatalog)
                if (args[a] == "all" || e.id == args[a] || e.source == args[a] || (args[a].EndsWith("*") && e.source.StartsWith(args[a].TrimEnd('*')))) { want.Add(e); any = true; }
            if (!any) { Console.WriteLine("FAIL  " + args[a] + ": not in mxu_tracks.json"); return 1; }
        }
        int failed = 0;
        using (var v = MxuVolume.Open(iso))
            foreach (var e in want)
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    Dictionary<string, byte[]> files;
                    using (var m = v.Mount(e.source, e.id))
                        files = UnConvert.ConvertLevel(m.Key, reflex, e, null, CancellationToken.None);
                    long bytes = 0;
                    foreach (var kv in files)
                    {
                        string p = Path.Combine(outDir, kv.Key);
                        Directory.CreateDirectory(Path.GetDirectoryName(p));
                        File.WriteAllBytes(p, kv.Value); bytes += kv.Value.Length;
                    }
                    Console.WriteLine("ok    " + e.id + " (" + e.name + "): " + files.Count + " files, " + (bytes >> 20) + " MB, " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s");
                }
                catch (Exception x) { Console.WriteLine("FAIL  " + e.id + " (" + e.name + "): " + x.GetType().Name + ": " + x.Message); Console.WriteLine(x.StackTrace); failed++; }
            }
        Console.WriteLine(failed == 0 ? "MX UNLEASHED CONVERT PASS: " + want.Count + " tracks" : "MX UNLEASHED CONVERT FAIL: " + failed + " of " + want.Count);
        return failed == 0 ? 0 : 1;
    }
}
