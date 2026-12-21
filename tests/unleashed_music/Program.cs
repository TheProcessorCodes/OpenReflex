// tests/unleashed_music: the MX vs ATV Unleashed soundtrack import (Content/UnleashedImport/UnleashedMusic.cs) outside Unity.
//   --data DIR     the Unleashed data folder (holding Aud.pak); else UNL_DATA
//   --ffmpeg EXE   the ffmpeg the import encodes with; else REFLEX_FFMPEG (none: the decode checks only, INCOMPLETE)
//   --out DIR      the scratch music folder (Mods/Music stand-in) the songs install into; default <scratch>/Music. Never the player's.
//   --decode-only  skip the import
// Checks: music.pb's list (20 songs on the retail PC game, every file in Aud.pak, title case); every song decoded (stereo IMA ADPCM, both
// channels kept): its length, level, clipping, DC, smoothness (lag-1 autocorrelation: music is near 1, noise near 0, a wrong nibble order
// or channel split far below) and the channels' correlation; a 20 s excerpt of the first song as <scratch>/excerpt.wav to listen to;
// SOUNDTRACK's pool with the Unleashed songs; then the import into --out (every song Ogg, the right length, tagged), the music scan
// marking them MX vs ATV UNLEASHED, and a second import keeping them all. Exit 1 on any failure, 2 when inputs are missing.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Reflex.Port.Content;
using Reflex.Port.Content.UnleashedImport;

static class Program
{
    static int bad;
    static void Fail(string s) { Console.WriteLine("FAIL: " + s); bad++; }

    static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    static int Main(string[] a)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string scratch = Arg(a, "--scratch") ?? ".", data = Arg(a, "--data") ?? Environment.GetEnvironmentVariable("UNL_DATA");
        string ffmpeg = Arg(a, "--ffmpeg") ?? Environment.GetEnvironmentVariable("REFLEX_FFMPEG"), music = Arg(a, "--out") ?? Path.Combine(scratch, "Music");
        if (string.IsNullOrEmpty(data)) { Console.Error.WriteLine("--data <Unleashed data folder> or UNL_DATA"); return 2; }

        // ---- title case
        foreach (var (i, o) in new[] { ("AUTHORITY ZERO", "Authority Zero"), ("SATURDAY NIGHT (ROCK MIX)", "Saturday Night (Rock Mix)"), ("LET'S RIDE", "Let's Ride"), ("HEROES & VILLAINS", "Heroes & Villains"), ("POWERMAN 5000", "Powerman 5000"), ("Mixed case", "Mixed case") })
            if (UnleashedMusic.TitleCase(i) != o) Fail($"TitleCase(\"{i}\") = \"{UnleashedMusic.TitleCase(i)}\", expected \"{o}\"");

        // ---- the list
        UnleashedMusicSource src;
        using (var pak = UnleashedEngineSounds.OpenAud(data))
        {
            src = UnleashedMusic.Find(pak);
            Console.WriteLine($"found {src.songs.Count} songs, {src.TotalSeconds / 60:0.0} min, about {src.MusicBytes >> 20} MB as Ogg{(src.problem != null ? ", PROBLEM " + src.problem : "")}");
            if (src.songs.Count != 20) Fail("expected the retail game's 20 songs");
            if (!src.Ok) Fail("the soundtrack is not importable: " + src.problem);
            if (src.songs.Any(s => s.entry.IndexOf("_UI", StringComparison.OrdinalIgnoreCase) >= 0)) Fail("a menu theme is listed as a song");

            // ---- every song decoded
            Console.WriteLine("song                                              rate ch    sec   peak  rmsdB  clip%   dcL    dcR  ac1L  ac1R   L/R");
            bool excerpt = false;
            foreach (var s in src.songs)
            {
                var wav = pak.Read(s.entry);
                var pcm = UnleashedMusic.Decode(wav, out int rate, out int ch);
                if (rate != 44100 || ch != 2) Fail(s.Label + $": {rate} Hz {ch} ch, expected 44100 Hz stereo");
                long frames = pcm.Length / ch;
                if (frames != s.Frames) Fail(s.Label + $": {frames} frames decoded, the header says {s.Frames}");
                double sec = frames / (double)rate;
                var st = Stats(pcm, ch);
                Console.WriteLine($"{Trim(s.Label, 48),-48} {rate,6} {ch,2} {sec,6:0.0} {st.peak,6} {st.rmsDb,6:0.0} {st.clip * 100,6:0.000} {st.dc[0],6:0} {st.dc[1],6:0} {st.ac1[0],5:0.000} {st.ac1[1],5:0.000} {st.lr,5:0.00}");
                if (sec < 90 || sec > 360) Fail(s.Label + $": {sec:0.0} s is not a song's length");
                if (st.rmsDb < -30 || st.rmsDb > -6) Fail(s.Label + $": level {st.rmsDb:0.0} dBFS");
                if (st.clip > 0.001) Fail(s.Label + $": {st.clip * 100:0.000}% of the samples at full scale");
                if (Math.Abs(st.dc[0]) > 500 || Math.Abs(st.dc[1]) > 500) Fail(s.Label + ": DC offset (the predictor drifted)");
                if (st.ac1[0] < 0.8 || st.ac1[1] < 0.8) Fail(s.Label + ": not smooth (noise: a wrong nibble order or channel split?)");
                if (st.lr < 0.3) Fail(s.Label + ": the channels do not agree (a wrong channel split?)");
                if (!excerpt)
                {   // 20 s from the song's middle, to listen to
                    int from = (int)(frames / 2) * ch, n = Math.Min(20 * rate * ch, pcm.Length - from);
                    var cut = new short[n]; Array.Copy(pcm, from, cut, 0, n);
                    UnleashedMusic.WritePcmWave(Path.Combine(scratch, "excerpt.wav"), cut, rate, ch);
                    Console.WriteLine("  excerpt: " + Path.Combine(scratch, "excerpt.wav"));
                    excerpt = true;
                }
            }
        }

        // ---- SOUNDTRACK's pool
        var unl = src.songs.Select(s => new ReflexSong { path = s.Label, source = ReflexSong.SourceUnleashed }).ToList();
        var alive = Enumerable.Range(0, 3).Select(i => new ReflexSong { path = "a" + i, source = ReflexSong.SourceAlive }).ToList();
        var mine = Enumerable.Range(0, 2).Select(i => new ReflexSong { path = "m" + i }).ToList();
        var all = unl.Concat(alive).Concat(mine).ToList();
        void Pool(string name, IEnumerable<ReflexSong> songs, int yours, int st, int want, bool game)
        {
            var p = ReflexSongLibrary.Pool(songs, yours, st, out bool g);
            if (p.Count != want || g != game) Fail($"Pool {name}: {p.Count} songs, game tracks {g}; expected {want}, {game}");
        }
        Pool("ALL SONGS", all, ReflexSongLibrary.YourMusicMixIn, ReflexSongLibrary.SoundtrackAll, 25, true);
        Pool("UNLEASHED ONLY", all, ReflexSongLibrary.YourMusicOff, ReflexSongLibrary.SoundtrackUnleashed, 20, false);
        Pool("UNLEASHED ONLY, MIX IN", all, ReflexSongLibrary.YourMusicMixIn, ReflexSongLibrary.SoundtrackUnleashed, 22, false);
        Pool("UNLEASHED ONLY without its songs", alive.Concat(mine), ReflexSongLibrary.YourMusicOff, ReflexSongLibrary.SoundtrackUnleashed, 0, true);
        Pool("ALIVE ONLY", all, ReflexSongLibrary.YourMusicOff, ReflexSongLibrary.SoundtrackAlive, 3, false);
        Pool("REFLEX ONLY", all, ReflexSongLibrary.YourMusicOff, ReflexSongLibrary.SoundtrackReflex, 0, true);
        if (ReflexSongLibrary.SoundtrackNames.Length != 5 || ReflexSongLibrary.SoundtrackOf(ReflexSongLibrary.SoundtrackUnleashed) != ReflexSongLibrary.Unleashed) Fail("SOUNDTRACK has no UNLEASHED SONGS ONLY");

        // ---- the import
        if (a.Contains("--decode-only")) return Done(false);
        if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg)) { Console.WriteLine("no ffmpeg (--ffmpeg / REFLEX_FFMPEG): the import is not tested"); return Done(true); }
        if (Directory.Exists(music) && Directory.EnumerateFileSystemEntries(music).Any()) { Console.WriteLine("--out " + music + " is not empty: use a new scratch folder"); return 2; }
        Directory.CreateDirectory(music);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r = UnleashedMusic.Import(src, data, music, ffmpeg, null, Console.WriteLine, (what, f) => { }, CancellationToken.None);
        Console.WriteLine($"import: {r} {r.bytes >> 20} MB in {clock.Elapsed.TotalSeconds:0} s");
        if (!r.Ok || r.written != src.songs.Count) Fail("the import did not write every song");
        string folder = Path.Combine(music, ReflexSongLibrary.Unleashed.folder);
        if (!File.Exists(Path.Combine(folder, ReflexSongLibrary.Unleashed.manifest))) Fail("no manifest");
        if (Directory.GetDirectories(music).Any(d => Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal)) || Directory.GetFiles(folder, ".*").Length > 0) Fail("a staging folder or temporary file was left");
        var scanned = ReflexSongLibrary.Scan(music);
        int marked = scanned.Count(s => s.source == ReflexSong.SourceUnleashed);
        Console.WriteLine($"music scan: {scanned.Count} songs, {marked} MX vs ATV UNLEASHED");
        if (marked != src.songs.Count) Fail("the music scan does not count every song as Unleashed's");
        foreach (var s in scanned.Take(3)) Console.WriteLine($"  {ReflexSongLibrary.FileName(s.path)}: \"{s.title}\" by \"{s.artist}\", album \"{s.album}\", {s.year}, {s.size >> 10} KB");
        foreach (var s in src.songs)
        {
            var got = scanned.FirstOrDefault(x => x.title == s.title && x.artist == s.artist);
            if (got == null) Fail(s.Label + ": not found by its tags");
            else if (got.album != ReflexSongLibrary.Unleashed.album || got.year != 2005) Fail(s.Label + $": album \"{got.album}\" year {got.year}");
        }
        var st2 = ReflexGameMusic.Status(music, ReflexSongLibrary.Unleashed);
        if (st2.imported == null || st2.present != src.songs.Count) Fail($"Status: imported {st2.imported}, {st2.present} of {st2.listed} present");
        var again = UnleashedMusic.Import(src, data, music, ffmpeg, null, Console.WriteLine, (what, f) => { }, CancellationToken.None);
        Console.WriteLine("again: " + again);
        if (!again.Ok || again.written != 0 || again.kept != src.songs.Count) Fail("a second import did not keep every song");
        return Done(false);
    }

    static int Done(bool incomplete)
    {
        Console.WriteLine(bad == 0 ? (incomplete ? "INCOMPLETE (no failures)" : "PASS") : bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }

    static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";

    sealed class St { public int peak; public double rmsDb, clip, lr; public double[] dc = new double[2], ac1 = new double[2]; }

    static St Stats(short[] pcm, int ch)
    {
        var st = new St();
        long n = pcm.Length / ch, clip = 0; double sq = 0;
        var sum = new double[ch]; var s2 = new double[ch]; var lag = new double[ch];
        double lr = 0;
        for (long i = 0; i < n; i++)
            for (int c = 0; c < ch; c++)
            {
                int v = pcm[i * ch + c];
                int av = Math.Abs(v); if (av > st.peak) st.peak = av;
                if (v >= 32767 || v <= -32768) clip++;
                sum[c] += v; s2[c] += (double)v * v; sq += (double)v * v;
                if (i > 0) lag[c] += (double)v * pcm[(i - 1) * ch + c];
                if (c == 1) lr += (double)v * pcm[i * ch];
            }
        st.rmsDb = 20 * Math.Log10(Math.Sqrt(sq / pcm.Length) / 32768.0 + 1e-12);
        st.clip = clip / (double)pcm.Length;
        for (int c = 0; c < ch; c++) { st.dc[c] = sum[c] / n; st.ac1[c] = s2[c] > 0 ? lag[c] / s2[c] : 0; }
        st.lr = ch == 2 ? lr / Math.Sqrt(s2[0] * s2[1] + 1e-12) : 1;
        return st;
    }
}
