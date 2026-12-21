// TEST ONLY (tests/untamed_import/import): the MX vs ATV Untamed import (Content/UntamedImport/UntamedImporter.Import.cs) outside Unity,
// from the player's disc and a Reflex library into a scratch Mods/Tracks. Nothing is written outside --scratch; the disc and the library
// are only read (their files' sizes and times are compared at the end).
//   quick   (default) two stadiums, Norton (supercross) and Lincoln (EnduroCross), and three nationals:
//             table        UntamedImporter's tested-build hashes = the .dx9 rows of tests/untamed_convert/check/expected.txt
//             library      a library without SX_FortDodge, without the EnduroCross water's level, an empty one: the clear error, nothing written;
//                          per track: without each of the two DLC levels (SX_DLC01_FreightYard: the 2 EnduroCross arenas, the 8 nationals
//                          and the 2 freestyle worlds with water; NAT_DLC05_Dalton: the 7 nationals and Copper Valley Freestyle that read it,
//                          its two tree types and three white-oak assets
//                          pinned to Dalton's copy) exactly those tracks are blocked, by name; without both, each blocked track's
//                          message names every level it lacks; Del Sol is the one national that needs neither
//             scan cancel  a scan cancelled from its progress callback: the disc image is closed at once
//             space, path  too little free space; (Windows) a tracks folder too deep: the clear error, nothing written
//             in the way   Mods/Tracks/Untamed is a file: the clear error before anything is converted; folders of the player's own
//                          where a track goes (an empty one, one next to a hand-installed copy, a file): the scan flags each
//                          (inTheWay) and the import refuses it with the same sentence, without converting
//             cancel       cancelled inside the first stadium: both Cancelled, the tracks folder as it was
//             import       both imported: the folders, the manifest (no path in it), the checks, the scan's view of them, the
//                          hand-installed Untamed/norton-v3 untouched, no staging folder left
//             outdated     a stadium imported by an older UxBuildTrack (/3 .. /7) from another library is outdated (/8 writes every
//                          track other files: the softness and overlay line and the visual review merged); one with the tested
//                          build's files is not
//             again        without 'replace': AlreadyImported, nothing rewritten
//             failure      re-import with a failure injected into Norton: Norton Failed and its old track intact, Lincoln replaced
//             cancel 2     re-import cancelled inside the second stadium: the first replaced (the desktops' files in it gone with
//                          it), the second's old track intact
//             in use       (Windows) a re-import of a track whose package is open: refused before it is converted, untouched
//             changed      a track changed by the player, a file / a dot-named file / a dot-named folder of the player's in it, a
//                          folder not made by the importer: refused, untouched
//             crash        a staging folder left by a crashed import (with a replaced track in it, and a link to a folder outside):
//                          removed, the track put back, the folder outside as it was; one whose lock is held: left
//             disc         (with --folder) a copy of Lincoln's files with one package byte changed: refused; without Fairview: refused;
//                          a copy of Crawley Creek's files without Sutherlin Valley's: both race lines found, refused (the calibration level)
//             nationals    the scan lists 35 tracks (the loading compound one of them, ready with no race line; Crawley Creek and Crawley Creek B two
//                          rows of one level), none not supported; a track chosen twice is
//                          refused; Crawley Creek and Crawley Creek B imported together into two folders, both National (Beta_Nat slot,
//                          mod.ini kind national, the tested build, the manifest's base NAT_Bedford); Pine Lakes (a 4,096 heightfield) imported
//                          as the tested build; Del Sol (the rock blend, the heightfield under the rock) imported as the tested build;
//                          every stock level they read is one the library check names for them; a national
//                          imported by UxBuildTrack/4 is outdated; Pine Lakes cancelled in its terrain stage and in its assembly (sky and light):
//                          Cancelled within seconds, the tracks folder as it was, no staging folder (its work store with it)
//             worlds       (fmx; quick runs it too) the 4 outdoor freestyle worlds: listed after the nationals as Freestyle free-ride rows of their
//                          national's level (Beta_Fmx_Track_Slot_1); Sutherlin Valley and Sutherlin Valley Freestyle imported together into two
//                          folders (Untamed/sutherlin National, Untamed/sutherlin-fmx free ride, kind freeride, base NAT_Bedford), each the tested
//                          build; Del Sol Freestyle (the two-rock blend) the tested build; every stock level they read named by the library check;
//                          a world imported by UxBuildTrack/4 is outdated
//   music   the soundtrack (UntamedImporter.Music.cs; quick runs it too) into a scratch Mods/Music:
//             import       the 22 songs as the table says (size, SHA-256), every MP3 frame whole, the tags ReflexSongLibrary reads,
//                          the music scan finds them (and never the staging folder); no staging folder left; the manifest has no path
//             again        an import into the folder made before: every song kept, nothing rewritten; a song deleted and one changed
//                          are put back, a file the player added stays
//             in the way   a folder of that name without the manifest, a file of that name: refused, untouched
//             cancel       cancelled while reading the songs: nothing written, no folder made
//             crash        a staging folder a crashed import left: removed by the next import
//             changed      a song the player changed (retagged, read-only) stays theirs; a deleted one is put back; a read-only manifest
//             pool         OPTIONS > AUDIO > SOUNDTRACK x YOUR MUSIC: what may play (ReflexSongLibrary.Pool)
//             installer    another encoder (old files go, the player's stay), a held manifest refused, a listed song missing made again
//             Alive        (with UX_ALIVE_ISO and REFLEX_FFMPEG) the Alive soundtrack converted with ffmpeg: every song's tags and length,
//                          the scan's view, again with nothing converted, a deleted song converted again, cancel and no ffmpeg
//   all     every track (72; --levels a,b: only those) into an empty tracks folder, each in an import of its own (the stock cache lives for one import, so what
//           an import reads of the library is that track's): time, size, every read of the library (UntamedImporter's check of that
//           track must name it), the longest staged path against UntamedImporter.WorkPathBudget
//   hide    --hide A,B --levels a,b: the named tracks from a library without the named levels, each in its own import: time, process peak
// Arguments: [quick|all] --iso <disc image> (or UX_DISC_ISO) --reflex <Reflex install or game files> (or UX_REFLEX / UX_CLIENT_LIB)
//            --scratch <dir> [--folder <extracted disc>] [--expected <tests/untamed_convert/check/expected.txt>] [--threads N]
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UntamedImport;
using Reflex.Port.Content.UntamedImport.Tests;
using Reflex.Port.Content;

/// A library that records what is read of it and can hide levels (a player's library without them).
sealed class ProbeLibrary : IUxLibrary
{
    readonly IUxLibrary _inner;
    public readonly HashSet<string> hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public readonly SortedSet<string> levels = new SortedSet<string>(StringComparer.Ordinal), roots = new SortedSet<string>(StringComparer.Ordinal);
    public ProbeLibrary(IUxLibrary inner) { _inner = inner; }
    public string Describe => _inner.Describe;
    public bool HasLevel(string level) { if (hidden.Contains(level)) return false; bool has = _inner.HasLevel(level); lock (levels) levels.Add((has ? "" : "(absent) ") + level); return has; }
    public byte[] ReadLevelFile(string level, string kind) { UxBin.Require(!hidden.Contains(level), "hidden " + level); lock (levels) levels.Add(level); return _inner.ReadLevelFile(level, kind); }
    public byte[] ReadRootFile(string relative) { if (hidden.Contains(relative)) return null; lock (roots) roots.Add(relative); return _inner.ReadRootFile(relative); }
    public UxTrackSet OpenLevel(string level) { UxBin.Require(!hidden.Contains(level), "stock level " + level + " not in " + Describe); lock (levels) levels.Add(level); return _inner.OpenLevel(level); }
    public List<string> Levels() => _inner.Levels().Where(l => !hidden.Contains(l)).ToList();
    public void Dispose() { }
}

static class Program
{
    static string F(double s) => s.ToString("0.0", CultureInfo.InvariantCulture);
    static string Mb(long b) => F(b / 1048576.0);
    static int Threads;
    static int N => UntamedImporter.TrackCount;              // the tracks of the supported disc (14 stadiums, 4 freestyle arenas, 12 nationals, 4 worlds, the loading compound, 37 extras)
    /// One of the 35 tracks of the reference converter (the rows expected.txt has), not an extra track (a free ride map, an event course,
    /// an authored track): the checks written for those 35 keep to them.
    static bool Base(UntamedKnown k) => k.mode != "fr" && !k.IsExtraRace;
    static int NBase => UntamedImporter.KnownTracks.Where(Base).Select(k => k.shortName).Distinct().Count();

    /// Every file under a folder (or the file itself): relative path -> size, write time and (hash: true) sha256.
    static SortedDictionary<string, string> Snapshot(string path, bool hash = false)
    {
        var r = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(path)) { var fi = new FileInfo(path); r[fi.Name] = fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; return r; }
        if (!Directory.Exists(path)) return r;
        string top = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        foreach (string d in Directory.EnumerateDirectories(top, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
            r[d.Substring(top.Length + 1).Replace('\\', '/') + "/"] = "dir";
        foreach (string f in Directory.EnumerateFiles(top, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
        {
            var fi = new FileInfo(f);
            r[f.Substring(top.Length + 1).Replace('\\', '/')] = fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + (hash ? "|" + UxBin.Sha256File(f) : "");
        }
        return r;
    }
    static bool Same(SortedDictionary<string, string> a, SortedDictionary<string, string> b, out string first)
    {
        first = null;
        foreach (var kv in a) if (!b.TryGetValue(kv.Key, out string v) || v != kv.Value) { first = kv.Key + (b.ContainsKey(kv.Key) ? " changed" : " gone"); return false; }
        foreach (var kv in b) if (!a.ContainsKey(kv.Key)) { first = kv.Key + " new"; return false; }
        return true;
    }
    static void Unchanged(string what, SortedDictionary<string, string> before, string path, bool hash = false)
    {
        bool same = Same(before, Snapshot(path, hash), out string first);
        UxTest.Check(same, what + (same ? "" : ": " + first));
    }
    static List<string> Staging(string tracks) =>
        Directory.Exists(tracks) ? Directory.GetDirectories(tracks).Select(Path.GetFileName).Where(n => n.StartsWith(UntamedImporter.StagingPrefix, StringComparison.Ordinal)).ToList() : new List<string>();

    static UntamedImportOptions Options(bool replace = false) => new UntamedImportOptions { replace = replace, threads = Threads };

    /// A hand-installed copy as hand-built releases are installed: a folder of files the importer must never touch.
    static void HandInstall(string tracks, string name)
    {
        string d = Path.Combine(tracks, "Untamed", name);
        Directory.CreateDirectory(d);
        foreach (string ext in new[] { "database", "level", "package", "scene" }) File.WriteAllText(Path.Combine(d, "Beta_Sx_Track_Slot_1.dx9." + ext), "hand-installed " + name + " " + ext + "\n");
        File.WriteAllText(Path.Combine(d, "mod.ini"), "name = " + name + " (by hand)\nkind = supercross\n");
    }

    static UntamedImportResult Run(UntamedSources found, IEnumerable<string> shorts, string tracks, IUxLibrary library, UntamedImportOptions options, CancellationToken cancel,
                                   Action<UntamedProgress> progress = null)
    {
        var chosen = shorts.Select(s => found.tracks.First(t => t.known.shortName == s)).ToList();
        return UntamedImporter.Import(found, chosen, tracks, library, options, progress, cancel);
    }

    /// A link to a folder: a junction on Windows (needs no privilege), a symbolic link elsewhere. False when none could be made.
    static bool Link(string link, string target)
    {
        try
        {
            if (Path.DirectorySeparatorChar != '\\') { Directory.CreateSymbolicLink(link, target); return true; }
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(); }
            return Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception) { return false; }
    }

    static string Throws(Action a)
    {
        try { a(); return null; }
        catch (UntamedImportException e) { return e.Message; }
    }

    /// UntamedImporter.Outdated of a copy of an imported track's manifest (alone in a scratch tracks folder) as another converter version
    /// would have written it: its converter replaced, and (otherFiles) its .dx9 hashes not the tested build's (another library's).
    static bool OutdatedAs(string scratch, string trackDir, UntamedKnown k, string converter, bool otherFiles)
    {
        string tracks = Path.Combine(UxTest.FreshFolder(scratch, "outdated"), "Mods", "Tracks"), d = Path.Combine(tracks, UntamedImporter.TracksSubfolder, k.shortName);
        Directory.CreateDirectory(d);
        string text = File.ReadAllText(Path.Combine(trackDir, UntamedImporter.ManifestName));
        UxBin.Require(text.Contains("\"" + UxBuildTrack.PORT + "\""), "the manifest names " + UxBuildTrack.PORT);
        text = text.Replace("\"" + UxBuildTrack.PORT + "\"", "\"" + converter + "\"");
        if (otherFiles)
            foreach (string kind in UxCommon.SlotFileKinds) text = text.Replace(UntamedImporter.TestedSha256(k.shortName, kind), new string('0', 64));
        File.WriteAllText(Path.Combine(d, UntamedImporter.ManifestName), text);
        return UntamedImporter.Outdated(tracks, k);
    }

    static int Main(string[] args)
    {
        string what = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "quick";
        string iso = UxTest.Arg(args, "iso", "UX_DISC_ISO"), reflex = UxTest.Arg(args, "reflex", "UX_REFLEX") ?? UxTest.Arg(args, "client", "UX_CLIENT_LIB");
        string scratch = UxTest.Arg(args, "scratch", "UX_SCRATCH"), folder = UxTest.Arg(args, "folder", "UX_DISC_FOLDER"), expected = UxTest.Arg(args, "expected", "UX_BUILD_EXPECTED");
        Threads = int.Parse(UxTest.Arg(args, "threads", null, "0"), CultureInfo.InvariantCulture);
        if (scratch == null) { Console.WriteLine("--scratch <dir> is needed"); return 2; }
        if (iso == null || !File.Exists(iso)) { UxTest.Skip("no disc image (--iso / UX_DISC_ISO)"); return UxTest.Result("untamed import"); }
        if (reflex == null || !Directory.Exists(reflex)) { UxTest.Skip("no Reflex library (--reflex / UX_REFLEX)"); return UxTest.Result("untamed import"); }
        Directory.CreateDirectory(scratch);
        var isoBefore = Snapshot(iso);
        var libBefore = Snapshot(reflex);
        UxTest.Log("disc " + iso + "; library " + reflex + " (" + libBefore.Count + " files and folders)");
        using (var dir = new UxDirectoryLibrary(reflex))
        {
            if (what == "quick" || what == "both") Quick(iso, dir, reflex, scratch, folder, expected);
            if (what == "quick" || what == "both" || what == "music") Music(iso, scratch);
            if (what == "quick" || what == "both" || what == "music") AliveSoundtrack(UxTest.Arg(args, "alive-iso", "UX_ALIVE_ISO"), UxTest.Arg(args, "ffmpeg", "REFLEX_FFMPEG"), scratch);
            if (what == "all" || what == "both") All(iso, dir, scratch, UxTest.Arg(args, "levels", null, ""));
            if (what == "hide") Hide(iso, dir, scratch, UxTest.Arg(args, "hide", null, ""), UxTest.Arg(args, "levels", null, "norton"));
            if (what == "quick" || what == "both" || what == "nat") Nationals(iso, dir, scratch, folder);
            if (what == "quick" || what == "both" || what == "fmx") Worlds(iso, dir, scratch);
        }
        UxTest.Section("sources unchanged");
        Unchanged("the disc image is as it was", isoBefore, iso);
        Unchanged("the library folder is as it was (every file's size and time)", libBefore, reflex);
        return UxTest.Result("untamed import (" + what + ")");
    }

    // ------------------------------------------------------------------------------------------------------- music
    static void Music(string iso, string scratch)
    {
        string root = UxTest.FreshFolder(scratch, "music");
        string tracks = Path.Combine(root, "Mods", "Tracks"), music = Path.Combine(root, "Mods", "Music");
        var none = CancellationToken.None;
        UxTest.Section("music");
        using (var found = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
        {
            var src = UntamedImporter.FindMusic(found, music, none);
            if (!UxTest.Report(src != null && src.Ok, "the soundtrack is found and is the supported disc's" + (src?.problem != null ? ": " + src.problem : ""))) return;
            UxTest.Check(src.imported == null && src.present == 0 && src.inTheWay == null, "nothing imported before");
            int n = UntamedImporter.Songs.Length;
            UxTest.Check(n == 22, "22 songs in the table");
            UxTest.Check(UntamedImporter.Songs.Select(x => x.FileName.ToLowerInvariant()).Distinct().Count() == n, "every song has its own file name");

            // cancel: while the songs are read
            var cts = new CancellationTokenSource();
            var r = UntamedImporter.ImportMusic(src, music, Options(), (what, f) => { if (f > 0.3f) cts.Cancel(); }, cts.Token);
            UxTest.Report(r.state == ReflexGameMusicState.Cancelled, "cancelled: " + r);
            UxTest.Check(!Directory.Exists(Path.Combine(music, UntamedImporter.MusicSubfolder)), "cancelled: no songs' folder");
            UxTest.Check(MusicStaging(music).Count == 0, "cancelled: no staging folder left");

            // a crashed import's staging folder
            Directory.CreateDirectory(Path.Combine(music, ReflexGameMusic.StagingPrefix + "0badf00d", "o"));
            File.WriteAllText(Path.Combine(music, ReflexGameMusic.StagingPrefix + "0badf00d", "o", "half.mp3"), "half");

            // import
            r = UntamedImporter.ImportMusic(src, music, Options(), null, none);
            UxTest.Report(r.Ok && r.written == n && r.kept == 0 && !r.updated, "imported: " + r + $" ({F(r.seconds)} s, {Mb(r.bytes)} MB)");
            string dest = Path.Combine(music, UntamedImporter.MusicSubfolder);
            UxTest.Check(MusicStaging(music).Count == 0, "no staging folder left (the crashed one removed too)");
            foreach (var song in UntamedImporter.Songs)
            {
                string f = Path.Combine(dest, song.FileName);
                if (!UxTest.Check(File.Exists(f), song.FileName + " is there")) continue;
                byte[] b = File.ReadAllBytes(f);
                UxTest.Check(b.Length == song.bytes && UxBin.Sha256(b) == song.sha256, song.FileName + ": the table's bytes");
                var tags = Reflex.Port.Content.ReflexSongLibrary.ReadTags(f);
                UxTest.Check(tags.artist == song.artist && tags.title == song.title && tags.album == "MX vs ATV Untamed" && tags.year == 2007, song.FileName + ": tags " + tags.Label);
                UxTest.Check(Frames(b) > 1000, song.FileName + ": an MP3 stream of whole frames after its tag");
            }
            string manifest = File.ReadAllText(Path.Combine(dest, UntamedImporter.MusicManifestName));
            UxTest.Check(UntamedImporter.ReadMusicManifest(dest) != null, "the manifest reads");
            UxTest.Check(NoPath(manifest, root, Path.GetDirectoryName(iso)), "the manifest names no path");
            var songs = Reflex.Port.Content.ReflexSongLibrary.Scan(music);
            UxTest.Check(songs.Count == n && songs.All(x => x.path.StartsWith(dest, StringComparison.Ordinal)), "the music scan finds the " + n + " songs and nothing else (" + songs.Count + ")");
            UxTest.Check(songs.All(x => x.source == ReflexSong.SourceUntamed), "the music scan counts them as the Untamed soundtrack");
            // the scan never reads a staging folder: one with a song in it
            string fake = Path.Combine(music, ReflexGameMusic.StagingPrefix + "12345678", "o");
            Directory.CreateDirectory(fake); File.Copy(Path.Combine(dest, UntamedImporter.Songs[0].FileName), Path.Combine(fake, "x.mp3"));
            UxTest.Check(ReflexSongLibrary.Scan(music).Count == n, "the music scan skips a staging folder");
            Directory.Delete(Path.Combine(music, ReflexGameMusic.StagingPrefix + "12345678"), true);
            UntamedImporter.RefreshMusic(src, music);
            UxTest.Check(src.Complete && src.imported == UntamedImporter.MusicSubfolder, "the scan's view: imported, every song there");

            // again: nothing rewritten
            var before = Snapshot(dest, true);
            r = UntamedImporter.ImportMusic(src, music, Options(), null, none);
            UxTest.Report(r.Ok && r.updated && r.written == 0 && r.kept == n, "again: " + r);
            Same(before, Snapshot(dest, true), out string first);
            UxTest.Check(first == null || first == UntamedImporter.MusicManifestName + " changed", "again: no song rewritten" + (first != null ? " (" + first + ")" : ""));

            // a song deleted, one changed by the player (retagged: read-only too), one of the player's own added
            File.Delete(Path.Combine(dest, UntamedImporter.Songs[0].FileName));
            string retagged = Path.Combine(dest, UntamedImporter.Songs[1].FileName);
            File.WriteAllText(retagged, "the player's retagged copy");
            File.SetAttributes(retagged, File.GetAttributes(retagged) | FileAttributes.ReadOnly);
            File.WriteAllText(Path.Combine(dest, "Mine - My Song.mp3"), "the player's");
            UntamedImporter.RefreshMusic(src, music);
            UxTest.Check(src.imported != null && src.present == n - 2 && !src.Complete, "the scan's view: " + src.present + " of " + n);
            r = UntamedImporter.ImportMusic(src, music, Options(), null, none);
            UxTest.Report(r.Ok && r.written == 1 && r.kept == n - 2 && r.changed == 1, "put back: " + r);
            UxTest.Check(File.ReadAllText(retagged) == "the player's retagged copy" && (File.GetAttributes(retagged) & FileAttributes.ReadOnly) != 0, "the song the player changed stays theirs (read-only kept)");
            File.SetAttributes(retagged, File.GetAttributes(retagged) & ~FileAttributes.ReadOnly);
            UxTest.Check(File.Exists(Path.Combine(dest, UntamedImporter.Songs[0].FileName)), "the deleted song is back");
            UntamedImporter.RefreshMusic(src, music);
            UxTest.Check(src.present == n - 1, "the scan's view: the changed song still counts as not the importer's (" + src.present + ")");
            UxTest.Check(File.Exists(Path.Combine(dest, "Mine - My Song.mp3")) && File.ReadAllText(Path.Combine(dest, "Mine - My Song.mp3")) == "the player's", "the player's own file stays");
            UxTest.Check(ReflexSongLibrary.Scan(music).Count(x => x.source == ReflexSong.SourceUntamed) == n + 1, "the player's file in the folder plays with the Untamed songs");
            // the player deletes the changed copy: the next import puts the song back
            File.Delete(retagged);
            r = UntamedImporter.ImportMusic(src, music, Options(), null, none);
            UxTest.Report(r.Ok && r.written == 1 && r.kept == n - 1, "deleted by the player, put back: " + r);
            UntamedImporter.RefreshMusic(src, music);
            UxTest.Check(src.Complete, "every song there again");
            // a read-only manifest (restored from a backup): the update still works, the manifest is replaced
            string mf = Path.Combine(dest, UntamedImporter.MusicManifestName);
            File.SetAttributes(mf, File.GetAttributes(mf) | FileAttributes.ReadOnly);
            File.Delete(Path.Combine(dest, UntamedImporter.Songs[2].FileName));
            r = UntamedImporter.ImportMusic(src, music, Options(), null, none);
            UxTest.Report(r.Ok && r.written == 1 && UntamedImporter.ReadMusicManifest(dest) != null, "a read-only manifest: updated (" + r + ")");

            // in the way: the player's folder of that name, a file of that name
            string music2 = Path.Combine(root, "Mods2", "Music"), own = Path.Combine(music2, UntamedImporter.MusicSubfolder);
            Directory.CreateDirectory(own); File.WriteAllText(Path.Combine(own, "Saosin - Collapse.mp3"), "mine");
            UntamedImporter.RefreshMusic(src, music2);
            UxTest.Check(src.inTheWay != null, "a folder of the player's own: the scan flags it");
            var snap = Snapshot(music2, true);
            r = UntamedImporter.ImportMusic(src, music2, Options(), null, none);
            UxTest.Report(r.state == ReflexGameMusicState.Failed && r.error != null && r.error.Contains("not made by this importer"), "a folder of the player's own: refused (" + r.error + ")");
            Unchanged("a folder of the player's own: untouched", snap, music2, true);
            string music3 = Path.Combine(root, "Mods3", "Music");
            Directory.CreateDirectory(music3); File.WriteAllText(Path.Combine(music3, UntamedImporter.MusicSubfolder), "a file");
            r = UntamedImporter.ImportMusic(src, music3, Options(), null, none);
            UxTest.Report(r.state == ReflexGameMusicState.Failed && File.ReadAllText(Path.Combine(music3, UntamedImporter.MusicSubfolder)) == "a file", "a file of that name: refused, untouched (" + r.error + ")");
            UntamedImporter.RefreshMusic(src, music);
        }
        Pool();
        Installer(scratch);
    }

    /// ReflexGameMusic.Install's rules on made-up songs: another encoder's names (the old files of the importer go, one the player changed
    /// stays), a manifest another program holds (refused, nothing changed), a manifest that lists songs not moved in yet (made again, never
    /// taken for the player's).
    static void Installer(string scratch)
    {
        UxTest.Section("music installer");
        string music = Path.Combine(UxTest.FreshFolder(scratch, "installer"), "Music");
        var g = ReflexSongLibrary.Alive; var none = CancellationToken.None;
        string dest = Path.Combine(music, g.folder);
        List<ReflexGameSong> Songs(string ext, string body) => Enumerable.Range(0, 4).Select(i => new ReflexGameSong
        {
            fileName = "Artist - Song " + i + ext, artist = "Artist", title = "Song " + i,
            write = (path, c) => File.WriteAllText(path, body + i),
        }).ToList();
        ReflexGameMusicResult Install(List<ReflexGameSong> songs) => ReflexGameMusic.Install(music, g, "test/1", new JObj(), songs, 1000, null, null, null, none);
        var r = Install(Songs(".mp3", "mp3 "));
        UxTest.Report(r.Ok && r.written == 4, "first import, .mp3: " + r);
        // the player retags one .mp3; then an import with the other encoder
        File.WriteAllText(Path.Combine(dest, "Artist - Song 1.mp3"), "the player's retag");
        r = Install(Songs(".ogg", "ogg "));
        UxTest.Report(r.Ok && r.written == 4 && r.removed == 3, "another encoder: 4 made, the 3 unchanged old files removed (" + r + ", " + r.removed + " removed)");
        var left = Directory.GetFiles(dest).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToList();
        UxTest.Check(left.Count(x => x.EndsWith(".ogg")) == 4 && left.Count(x => x.EndsWith(".mp3")) == 1 && File.Exists(Path.Combine(dest, "Artist - Song 1.mp3")),
                     "the player's retagged .mp3 stays, no other .mp3 (" + string.Join(", ", left) + ")");
        var st = ReflexGameMusic.Status(music, g);
        UxTest.Check(st.listed == 4 && st.present == 4, $"the manifest lists the 4 new songs ({st.present} of {st.listed})");
        // a manifest another program holds: refused, nothing changed (Windows enforces the share mode)
        if (Path.DirectorySeparatorChar == '\\')
        {
            File.Delete(Path.Combine(dest, "Artist - Song 2.ogg"));
            var before = Snapshot(dest, true);
            using (new FileStream(Path.Combine(dest, g.manifest), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                r = Install(Songs(".ogg", "ogg "));
                UxTest.Report(r.state == ReflexGameMusicState.Failed && r.error.Contains("can't be read now"), "a manifest another program holds: refused (" + r.error + ")");
            }
            Unchanged("a manifest another program holds: nothing changed", before, dest, true);
            r = Install(Songs(".ogg", "ogg "));
            UxTest.Report(r.Ok && r.written == 1, "then: the missing song made (" + r + ")");
        }
        // a manifest that lists a song whose file is not there (the import stopped after the manifest, before the move): made again
        File.Delete(Path.Combine(dest, "Artist - Song 3.ogg"));
        r = Install(Songs(".ogg", "ogg "));
        UxTest.Report(r.Ok && r.written == 1 && r.changed == 0, "a listed song missing: made again, nothing taken for the player's (" + r + ")");
        UxTest.Check(ReflexGameMusic.Status(music, g).present == 4, "every song as the importer wrote it");
    }

    /// The manifest holds neither folder, in any of the ways JSON writes a path (the separators as they are, as '/', escaped).
    static bool NoPath(string manifest, params string[] folders)
    {
        foreach (string f in folders)
        {
            if (string.IsNullOrEmpty(f)) continue;
            foreach (string form in new[] { f, f.Replace('\\', '/'), f.Replace("\\", "\\\\") })
                if (manifest.IndexOf(form, StringComparison.OrdinalIgnoreCase) >= 0) return false;
        }
        return true;
    }

    /// OPTIONS > AUDIO > SOUNDTRACK and YOUR MUSIC: what may play (ReflexSongLibrary.Pool).
    static void Pool()
    {
        UxTest.Section("music pool");
        ReflexSong Song(string source, int i) => new ReflexSong { path = source + i, title = "t" + i, source = source };
        var mine = Enumerable.Range(0, 3).Select(i => Song(ReflexSong.SourceCustom, i)).ToList();
        var alive = Enumerable.Range(0, 23).Select(i => Song(ReflexSong.SourceAlive, i)).ToList();
        var untamed = Enumerable.Range(0, 22).Select(i => Song(ReflexSong.SourceUntamed, i)).ToList();
        var all = mine.Concat(alive).Concat(untamed).ToList();
        int Of(List<ReflexSong> p, string source) => p.Count(x => x.source == source);
        void Case(string what, IEnumerable<ReflexSong> songs, int yours, int st, int wantMine, int wantAlive, int wantUntamed, bool wantGame)
        {
            var p = ReflexSongLibrary.Pool(songs, yours, st, out bool game);
            UxTest.Check(Of(p, ReflexSong.SourceCustom) == wantMine && Of(p, ReflexSong.SourceAlive) == wantAlive && Of(p, ReflexSong.SourceUntamed) == wantUntamed && game == wantGame,
                         what + $": {Of(p, ReflexSong.SourceCustom)} yours, {Of(p, ReflexSong.SourceAlive)} Alive, {Of(p, ReflexSong.SourceUntamed)} Untamed, Reflex's {(game ? "too" : "not")}");
        }
        int MixIn = ReflexSongLibrary.YourMusicMixIn, Off = ReflexSongLibrary.YourMusicOff, Only = ReflexSongLibrary.YourMusicOnly;
        Case("ALL SONGS, MIX IN", all, MixIn, ReflexSongLibrary.SoundtrackAll, 3, 23, 22, true);
        Case("ALL SONGS, OFF", all, Off, ReflexSongLibrary.SoundtrackAll, 0, 23, 22, true);
        Case("REFLEX ONLY, OFF", all, Off, ReflexSongLibrary.SoundtrackReflex, 0, 0, 0, true);
        Case("REFLEX ONLY, MIX IN", all, MixIn, ReflexSongLibrary.SoundtrackReflex, 3, 0, 0, true);
        Case("ALIVE ONLY, OFF", all, Off, ReflexSongLibrary.SoundtrackAlive, 0, 23, 0, false);
        Case("ALIVE ONLY, MIX IN", all, MixIn, ReflexSongLibrary.SoundtrackAlive, 3, 23, 0, false);
        Case("UNTAMED ONLY, OFF", all, Off, ReflexSongLibrary.SoundtrackUntamed, 0, 0, 22, false);
        Case("UNTAMED ONLY without Untamed songs: Reflex's", mine.Concat(alive), Off, ReflexSongLibrary.SoundtrackUntamed, 0, 0, 0, true);
        Case("ALIVE ONLY without Alive songs, MIX IN: Reflex's and yours", mine.Concat(untamed), MixIn, ReflexSongLibrary.SoundtrackAlive, 3, 0, 0, true);
        Case("YOUR MUSIC ONLY: yours alone", all, Only, ReflexSongLibrary.SoundtrackAlive, 3, 0, 0, false);
        Case("YOUR MUSIC ONLY without songs of yours: the soundtrack", alive.Concat(untamed), Only, ReflexSongLibrary.SoundtrackUntamed, 0, 0, 22, false);
        Case("nothing imported, ALL SONGS, OFF", new ReflexSong[0], Off, ReflexSongLibrary.SoundtrackAll, 0, 0, 0, true);
    }

    // ------------------------------------------------------------------------------------------------------- the Alive soundtrack
    /// The Alive disc's soundtrack (AliveMusic) converted with ffmpeg into a scratch Mods/Music: every song, its tags, its length, the
    /// music scan's view; again with nothing rewritten; cancel leaving nothing; no ffmpeg: a clear refusal.
    static void AliveSoundtrack(string aliveIso, string ffmpeg, string scratch)
    {
        UxTest.Section("Alive soundtrack");
        if (aliveIso == null || !File.Exists(aliveIso)) { UxTest.Skip("no MX vs ATV Alive disc image (--alive-iso / UX_ALIVE_ISO)"); return; }
        if (ffmpeg == null || !File.Exists(ffmpeg)) { UxTest.Skip("no ffmpeg (--ffmpeg / REFLEX_FFMPEG)"); return; }
        string root = UxTest.FreshFolder(scratch, "alive-music"), music = Path.Combine(root, "Mods", "Music");
        var none = CancellationToken.None;
        var isoBefore = Snapshot(aliveIso);
        using (var v = new DiscVolume(aliveIso))
        {
            var src = AliveMusic.Find(new Volume[] { v }, music, none);
            if (!UxTest.Report(src != null && src.Ok, "the soundtrack is found and is the supported disc's" + (src?.problem != null ? ": " + src.problem : ""))) return;
            int n = AliveMusic.Songs.Length;
            UxTest.Check(n == 23, "23 songs in the table");
            string enc = AliveMusic.Encoder(ffmpeg);
            UxTest.Report(enc != null, "ffmpeg encodes " + (enc ?? "neither Vorbis nor MP3"));
            var r0 = AliveMusic.Import(src, music, null, null, null, null, none);
            UxTest.Report(r0.state == ReflexGameMusicState.Failed && r0.error.Contains("ffmpeg") && !Directory.Exists(Path.Combine(music, ReflexSongLibrary.Alive.folder)), "no ffmpeg: refused, nothing written (" + r0.error + ")");
            var cts = new CancellationTokenSource();
            var r = AliveMusic.Import(src, music, ffmpeg, null, null, (what, f) => { if (f > 0.1f) cts.Cancel(); }, cts.Token);
            UxTest.Report(r.state == ReflexGameMusicState.Cancelled && !Directory.Exists(Path.Combine(music, ReflexSongLibrary.Alive.folder)) && !Directory.GetDirectories(music).Any(d => Path.GetFileName(d).StartsWith(ReflexGameMusic.StagingPrefix, StringComparison.Ordinal)),
                          "cancelled while converting: nothing left (" + r + ")");
            r = AliveMusic.Import(src, music, ffmpeg, null, null, null, none);
            UxTest.Report(r.Ok && r.written == n, "imported: " + r + $" ({F(r.seconds)} s, {Mb(r.bytes)} MB)");
            string dest = Path.Combine(music, ReflexSongLibrary.Alive.folder), ext = enc == "libvorbis" ? ".ogg" : ".mp3";
            foreach (var s in AliveMusic.Songs)
            {
                string f = Path.Combine(dest, ReflexGameMusic.SongFileName(s.artist, s.title, ext));
                if (!UxTest.Check(File.Exists(f), Path.GetFileName(f) + " is there")) continue;
                var tags = ReflexSongLibrary.ReadTags(f);
                UxTest.Check(tags.artist == s.artist && tags.title == s.title && tags.album == "MX vs ATV Alive" && tags.year == 2011, Path.GetFileName(f) + ": tags " + tags.Label + " / " + tags.album + " / " + tags.year);
                if (ext == ".ogg") { long got = AliveMusic.OggSamples(f); UxTest.Check(Math.Abs(got - s.samples) <= 4096, Path.GetFileName(f) + $": {got} samples, the song {s.samples}"); }
            }
            string manifest = File.ReadAllText(Path.Combine(dest, ReflexSongLibrary.Alive.manifest));
            UxTest.Check(NoPath(manifest, root, Path.GetDirectoryName(aliveIso), Path.GetDirectoryName(ffmpeg)), "the manifest names no path");
            var songs = ReflexSongLibrary.Scan(music);
            UxTest.Check(songs.Count == n && songs.All(x => x.source == ReflexSong.SourceAlive), "the music scan finds the " + n + " songs as the Alive soundtrack (" + songs.Count + ")");
            AliveMusic.RefreshStatus(src, music);
            UxTest.Check(src.Complete, "the scan's view: imported, every song there");
            var before = Snapshot(dest, true);
            r = AliveMusic.Import(src, music, ffmpeg, null, null, null, none);
            UxTest.Report(r.Ok && r.updated && r.written == 0 && r.kept == n, "again: nothing converted (" + r + $", {F(r.seconds)} s)");
            Same(before, Snapshot(dest, true), out string first);
            UxTest.Check(first == null || first == ReflexSongLibrary.Alive.manifest + " changed", "again: no song rewritten" + (first != null ? " (" + first + ")" : ""));
            File.Delete(Path.Combine(dest, ReflexGameMusic.SongFileName(AliveMusic.Songs[4].artist, AliveMusic.Songs[4].title, ext)));
            r = AliveMusic.Import(src, music, ffmpeg, null, null, null, none);
            UxTest.Report(r.Ok && r.written == 1 && r.kept == n - 1, "a deleted song converted again: " + r);
        }
        Unchanged("the Alive disc image is as it was", isoBefore, aliveIso);
    }

    static List<string> MusicStaging(string music) =>
        Directory.Exists(music) ? Directory.GetDirectories(music).Select(Path.GetFileName).Where(n => n.StartsWith(ReflexGameMusic.StagingPrefix, StringComparison.Ordinal)).ToList() : new List<string>();

    /// The MPEG-1 Layer III frames after an ID3v2 tag, to the file's last byte (0: not a whole stream).
    static int Frames(byte[] b)
    {
        if (b.Length < 10 || b[0] != 'I' || b[1] != 'D' || b[2] != '3') return 0;
        int p = 10 + ((b[6] & 0x7f) << 21 | (b[7] & 0x7f) << 14 | (b[8] & 0x7f) << 7 | (b[9] & 0x7f)), n = 0;
        int[] kbps = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        while (p < b.Length)
        {
            if (p + 4 > b.Length || b[p] != 0xFF || (b[p + 1] & 0xFE) != 0xFA || (b[p + 2] >> 4) == 0 || (b[p + 2] >> 4) == 15 || (b[p + 2] & 0x0C) != 0) return 0;
            p += 144000 * kbps[b[p + 2] >> 4] / 44100 + (b[p + 2] >> 1 & 1); n++;
        }
        return p == b.Length ? n : 0;
    }

    // ------------------------------------------------------------------------------------------------------- quick
    static void Quick(string iso, UxDirectoryLibrary dir, string reflex, string scratch, string folder, string expected)
    {
        string tracks = Path.Combine(UxTest.FreshFolder(scratch, "quick"), "Mods", "Tracks");
        var none = CancellationToken.None;

        UxTest.Section("table");
        if (expected != null && File.Exists(expected))
        {
            int rows = 0, bad = 0;
            foreach (string raw in File.ReadAllLines(expected))
            {
                string l = raw.Trim(); if (l.Length == 0 || l[0] == '#') continue;
                string sha = l.Substring(0, 64), rest = l.Substring(l.IndexOf('*') + 1);
                // only the default build's track files: '<short>/track/<slot>.dx9.<kind>'
                if (!rest.Contains("/track/") || !rest.Contains(".dx9.")) continue;
                string shortName = rest.Substring(0, rest.IndexOf('/')), kind = rest.Substring(rest.LastIndexOf('.') + 1);
                rows++;
                if (UntamedImporter.TestedSha256(shortName, kind) != sha) { bad++; UxTest.Log("     differs: " + rest); }
            }
            UxTest.Report(rows == 4 * NBase && bad == 0, "the importer's tested-build table = the track rows of expected.txt (" + rows + " rows, " + bad + " differ)");
        }
        else UxTest.Skip("no tests/untamed_convert/check/expected.txt (--expected)");
        {   // every row has its tested build (the extra tracks have no expected.txt rows: their table rows come from builds of the converter check)
            var lacking = UntamedImporter.KnownTracks.Where(k => UxCommon.SlotFileKinds.Any(kind => UntamedImporter.TestedSha256(k.shortName, kind) == null)).Select(k => k.shortName).Distinct().ToList();
            UxTest.Report(lacking.Count == 0, "every one of the " + N + " tracks has its tested build" + (lacking.Count > 0 ? " (not: " + string.Join(", ", lacking) + ")" : ""));
        }

        // ---- a cancelled scan holds nothing open
        UxTest.Section("a cancelled scan");
        {
            var cts = new CancellationTokenSource(); bool threw = false; string at = null; var clock = System.Diagnostics.Stopwatch.StartNew();
            try { UntamedImporter.Scan(new[] { iso }, tracks, (s, f) => { if (s.StartsWith("Checking ", StringComparison.Ordinal)) { at = at ?? s; cts.Cancel(); } }, cts.Token).Dispose(); }
            catch (OperationCanceledException) { threw = true; }
            UxTest.Report(threw && at != null, "cancelled at \"" + at + "\" (" + F(clock.Elapsed.TotalSeconds) + " s): the scan threw OperationCanceledException");
            string held = null; clock.Restart();
            try { using (new FileStream(iso, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
            catch (IOException e) { held = e.Message; }
            UxTest.Report(held == null, "the disc image is not held open after it (opened with no sharing " + F(clock.Elapsed.TotalSeconds) + " s later, no collection run)" + (held != null ? ": " + held : ""));
        }

        var scanClock = System.Diagnostics.Stopwatch.StartNew();
        using (var found = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
        {
            UxTest.Section("scan");
            UxTest.Report(found.Ready.Count() == N && found.tracks.All(t => t.imported == null && t.handInstalled.Count == 0 && t.inTheWay == null), N + " tracks ready, none imported, nothing in the way (" + F(scanClock.Elapsed.TotalSeconds) + " s)");

            // ---- preconditions: nothing may be written
            UxTest.Section("library, space, path");
            var probe = new ProbeLibrary(dir);
            probe.hidden.Add("SX_FortDodge");
            string m = Throws(() => Run(found, new[] { "norton", "lincoln" }, tracks, probe, Options(), none));
            UxTest.Report(m != null && m.Contains("SX_FortDodge") && m.Contains("stock supercross stadium"), "a library without SX_FortDodge: \"" + m + "\"");
            probe.hidden.Clear(); probe.hidden.Add("SX_DLC01_FreightYard");
            m = Throws(() => Run(found, new[] { "norton", "lincoln" }, tracks, probe, Options(), none));
            UxTest.Report(m != null && m.Contains("SX_DLC01_FreightYard") && m.Contains("Lincoln Memorial Arena") && m.Contains("other tracks can be imported without it"), "without the EnduroCross water's level: \"" + m + "\"");
            UxTest.Check(UntamedImporter.LibraryProblem(probe, found.tracks.Where(t => t.known.mode == "sx").Select(t => t.known)) == null, "the supercross stadiums need no SX_DLC01_FreightYard");
            probe.hidden.Clear(); probe.hidden.Add("NAT_Concord");
            m = Throws(() => Run(found, new[] { "norton", "rbwcenter" }, tracks, probe, Options(), none));
            UxTest.Report(m != null && m.Contains("NAT_Concord") && m.Contains("RBW Center Arena") && m.Contains("other tracks can be imported without it"), "without the freestyle wrap's level: \"" + m + "\"");
            UxTest.Check(UntamedImporter.LibraryProblem(probe, found.tracks.Where(t => t.known.mode != "fmx" && !t.known.World && !t.known.National).Select(t => t.known)) == null, "the stadiums need no NAT_Concord");
            probe.hidden.Clear(); probe.hidden.Add("AnimationSets.bxml");
            m = Throws(() => Run(found, new[] { "norton" }, tracks, probe, Options(), none));
            UxTest.Report(m != null && m.Contains("AnimationSets.bxml"), "without AnimationSets.bxml: \"" + m + "\"");
            probe.hidden.Clear();
            // ---- per track: a DLC level blocks exactly the tracks that need it, by name; the others stay importable
            {
                var full = UntamedImporter.CheckLibrary(probe, found.tracks.Select(t => t.known));
                UxTest.Check(full.common == null && full.tracks.Count == 0, "the complete library: no problem for any of the " + N + " tracks");
                var all = found.tracks.Select(t => t.known).Where(Base).ToList();         // (the DLC cases below: the 35 tracks they were written for)
                string[] water = { "fairview", "lincoln", "sutherlin", "clearwater", "crawley", "crawleyb", "greenfield", "kittery", "lakewood", "pinelakes", "sutherlin-fmx", "clearwater-fmx", "compound" };
                // (Dalton: its two tree types on Crawley Creek, Greenfield and Split Oak; Copper Valley's and Kittery Point's white oaks take three
                // assets the stock-lib-trees pins to Dalton's copy: WhiteOak_Wntr_MedAvg_Br.material, WhiteOakBark_Normal, Nat_ST_B_WhiteOakBark)
                string[] dalton = { "coyoteridge", "crawley", "crawleyb", "greenfield", "kittery", "splitoak", "splitoakb", "coyoteridge-fmx" };
                foreach (var (hide, want, names) in new[] { ("SX_DLC01_FreightYard", water, new[] { "Fairview Arena", "Sutherlin Valley", "Pine Lakes", "Crawley Creek B" }),
                                                            ("NAT_DLC05_Dalton", dalton, new[] { "Copper Valley", "Crawley Creek", "Crawley Creek B", "Greenfield", "Kittery Point", "Split Oak", "Split Oak B", "Copper Valley Freestyle" }) })
                {
                    probe.hidden.Clear(); probe.hidden.Add(hide);
                    var c = UntamedImporter.CheckLibrary(probe, all);
                    var blocked = c.tracks.Select(kv => kv.Key).OrderBy(x => x, StringComparer.Ordinal).ToList();
                    string msg = c.tracks.Select(kv => kv.Value).FirstOrDefault() ?? "";
                    UxTest.Report(c.common == null && blocked.SequenceEqual(want.OrderBy(x => x, StringComparer.Ordinal)) && c.tracks.All(kv => kv.Value.Contains(hide) && kv.Value.Contains("other tracks can be imported without it"))
                                  && names.All(msg.Contains), "without " + hide + ": exactly " + want.Length + " tracks blocked (" + string.Join(", ", blocked) + "): \"" + msg + "\"");
                }
                probe.hidden.Clear(); probe.hidden.Add("SX_DLC01_FreightYard"); probe.hidden.Add("NAT_DLC05_Dalton");
                var both = UntamedImporter.CheckLibrary(probe, all);
                var free = all.Where(k => !both.tracks.Has(k.shortName)).Select(k => k.shortName).ToList();
                UxTest.Report(both.common == null && both.tracks.Count == 17 && free.Contains("norton") && free.Contains("westlake") && free.Contains("delsol-fmx") && free.Count == all.Count - 17,
                              "without both DLC levels: " + both.tracks.Count + " tracks blocked, " + free.Count + " importable (the stadiums and arenas but the EnduroCross two, Del Sol and Del Sol Freestyle; not the compound: its water pit)");
                UxTest.Check(free.Where(x => UntamedImporter.KnownTracks.First(k => k.shortName == x).World).SequenceEqual(new[] { "delsol-fmx" }),
                             "every freestyle world but Del Sol's needs one of the two DLC levels (Sutherlin and Clearwater the water's, Copper Valley Dalton's white oaks)");
                UxTest.Check(free.Where(x => UntamedImporter.KnownTracks.First(k => k.shortName == x).National).SequenceEqual(new[] { "delsol" }),
                             "every national but Del Sol (no water, its stock trees from FR_Gibson, PX_Laguna and TRX_Verde) needs one of the two DLC levels");
                {   // a track that lacks both is told both; one that lacks one, that one
                    string cr = both.tracks.Get("crawley", ""), fv = both.tracks.Get("fairview", ""), so = both.tracks.Get("splitoak", "");
                    UxTest.Report(cr.Contains("have no SX_DLC01_FreightYard") && cr.Contains(", and no NAT_DLC05_Dalton") && cr.EndsWith("The other tracks can be imported without them.")
                                  && fv.Contains("SX_DLC01_FreightYard") && !fv.Contains("NAT_DLC05_Dalton") && fv.EndsWith("without it.")
                                  && so.Contains("NAT_DLC05_Dalton") && !so.Contains("SX_DLC01_FreightYard") && so.EndsWith("without it."),
                                  "without both, Crawley Creek is told both levels: \"" + cr + "\"");
                }
                m = Throws(() => Run(found, new[] { "norton", "crawley" }, tracks, probe, Options(), none));
                UxTest.Report(m != null && m.Contains("SX_DLC01_FreightYard") && m.Contains("which Crawley Creek needs") && !m.Contains("Norton"), "the import of Norton and Crawley Creek without them: \"" + m + "\"");
                UxTest.Check(!Directory.Exists(tracks), "nothing written");
            }
            probe.hidden.Clear();
            string emptyLib = UxTest.FreshFolder(scratch, "empty-library");
            Directory.CreateDirectory(Path.Combine(emptyLib, "Database"));
            m = Throws(() => UntamedImporter.Import(found, found.tracks.Where(t => t.known.shortName == "norton"), tracks, emptyLib, Options(), null, none));
            UxTest.Report(m != null && m.Contains("SX_FortDodge"), "an empty library folder: \"" + m + "\"");
            m = Throws(() => UntamedImporter.Import(found, found.tracks.Where(t => t.known.shortName == "norton"), tracks, Path.Combine(scratch, "no-such-library"), Options(), null, none));
            UxTest.Report(m != null && m.Contains("can't be read"), "a library folder that is not there: \"" + m + "\"");
            UxTest.Check(!Directory.Exists(tracks), "the tracks folder was not created by a refused import");

            var small = Options(); small.freeBytes = f => 200L << 20;
            m = Throws(() => Run(found, new[] { "norton", "lincoln" }, tracks, dir, small, none));
            UxTest.Report(m != null && m.Contains("Not enough free disk space") && m.Contains("200 MB are free"), "200 MB free: \"" + m + "\"");
            UxTest.Check(Staging(tracks).Count == 0 && !Directory.Exists(Path.Combine(tracks, "Untamed")), "nothing written by it");
            if (Path.DirectorySeparatorChar == '\\')
            {
                string deep = Path.Combine(scratch, "deep");
                while (deep.Length < 190) deep = Path.Combine(deep, "a-folder-with-a-long-name");
                m = Throws(() => Run(found, new[] { "norton" }, Path.Combine(deep, "Mods", "Tracks"), dir, Options(), none));
                UxTest.Report(m != null && m.Contains("too deeply nested") && m.Contains(@"\Games\OpenReflex"), "a tracks folder " + (deep.Length + 12) + " characters deep: \"" + m + "\"");
                UxTest.Check(Staging(Path.Combine(deep, "Mods", "Tracks")).Count == 0, "nothing staged there");
            }

            // ---- something of the player's own where the tracks go: said before a stadium is converted, by the scan and by the import
            UxTest.Section("in the way");
            {
                string tracksF = Path.Combine(UxTest.FreshFolder(scratch, "quick-file"), "Mods", "Tracks");
                Directory.CreateDirectory(tracksF); File.WriteAllText(Path.Combine(tracksF, "Untamed"), "a file\n");
                var wayBefore = Snapshot(tracksF, true);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                m = Throws(() => Run(found, new[] { "norton", "lincoln" }, tracksF, dir, Options(), none));
                UxTest.Report(m != null && m.Contains("Mods/Tracks/Untamed is a file") && clock.Elapsed.TotalSeconds < 5, "Mods/Tracks/Untamed is a file, in " + F(clock.Elapsed.TotalSeconds) + " s: \"" + m + "\"");
                Unchanged("nothing written there, the file as it was", wayBefore, tracksF, true);
                using (var scan = UntamedImporter.Scan(new[] { iso }, tracksF, null, none))
                    UxTest.Check(scan.tracks.Count == N && scan.tracks.All(t => t.inTheWay != null && t.inTheWay.Contains("Mods/Tracks/Untamed is a file")), "the scan flags every track with it");

                string tracksW = Path.Combine(UxTest.FreshFolder(scratch, "quick-way"), "Mods", "Tracks");
                Directory.CreateDirectory(Path.Combine(tracksW, "Untamed", "norton"));                      // no level file in it, no manifest
                File.WriteAllText(Path.Combine(tracksW, "Untamed", "norton", "my notes.txt"), "mine\n");
                HandInstall(tracksW, "lincoln"); HandInstall(tracksW, "lincoln-v2");                         // the player's own, next to a hand-installed copy
                File.WriteAllText(Path.Combine(tracksW, "Untamed", "denton"), "a file\n");
                HandInstall(tracksW, "wilford-v3");                                                          // only a hand-installed copy: nothing in the way
                wayBefore = Snapshot(tracksW, true);
                using (var scan = UntamedImporter.Scan(new[] { iso }, tracksW, null, none))
                {
                    UntamedTrackSource T(string s) => scan.tracks.First(t => t.known.shortName == s);
                    UxTest.Report(T("norton").inTheWay != null && T("norton").inTheWay.Contains("was not made by this importer") && T("norton").installed == null && T("norton").imported == null,
                                  "the scan: a folder without a level file is in the way: \"" + T("norton").inTheWay + "\"");
                    UxTest.Report(T("lincoln").inTheWay != null && T("lincoln").inTheWay.Contains("Mods/Tracks/Untamed/lincoln is already there and was not made by this importer")
                                  && T("lincoln").handInstalled.SequenceEqual(new[] { "Untamed/lincoln-v2" }), "the scan: a folder next to a hand-installed copy is in the way: \"" + T("lincoln").inTheWay + "\"");
                    UxTest.Report(T("denton").inTheWay != null && T("denton").inTheWay.Contains("Mods/Tracks/Untamed/denton is a file"), "the scan: a file is in the way: \"" + T("denton").inTheWay + "\"");
                    UxTest.Check(T("wilford").inTheWay == null && T("wilford").handInstalled.SequenceEqual(new[] { "Untamed/wilford-v3" }) && scan.tracks.Count(t => t.inTheWay != null) == 3,
                                 "the scan: a hand-installed copy alone is not in the way; 3 of " + N + " tracks flagged");
                    clock.Restart();
                    var r = Run(scan, new[] { "norton", "lincoln", "denton" }, tracksW, dir, Options(true), none);
                    UxTest.Report(r.tracks.All(t => t.state == UntamedImportState.Failed && t.error == T(t.shortName).inTheWay) && clock.Elapsed.TotalSeconds < 5,
                                  "the import refuses the three with the scan's sentence, in " + F(clock.Elapsed.TotalSeconds) + " s (nothing converted)");
                }
                Unchanged("all of it is untouched", wayBefore, tracksW, true);
            }

            // ---- a hand-installed copy: never touched from here on
            HandInstall(tracks, "norton-v3");
            var hand = Snapshot(Path.Combine(tracks, "Untamed", "norton-v3"), true);
            var tracksBefore = Snapshot(tracks, true);

            // ---- cancel inside the first stadium
            UxTest.Section("cancel inside the first stadium");
            {
                var cts = new CancellationTokenSource(); var clock = System.Diagnostics.Stopwatch.StartNew(); double at = -1; var stages = new List<string>();
                var r = Run(found, new[] { "norton", "lincoln" }, tracks, dir, Options(), cts.Token, p =>
                {
                    lock (stages) if (stages.Count == 0 || stages[stages.Count - 1] != p.stage) stages.Add(p.stage);
                    if (p.stage == "Converting: meshes" && at < 0) { at = clock.Elapsed.TotalSeconds; cts.Cancel(); }
                });
                double took = clock.Elapsed.TotalSeconds;
                UxTest.Report(at >= 0 && r.cancelled && r.tracks.All(t => t.state == UntamedImportState.Cancelled) && took - at < 5,
                              "cancelled at " + F(at) + " s (" + string.Join(" > ", stages) + "), ended " + F(took - at) + " s later: " + string.Join(", ", r.tracks.Select(t => t.shortName + " " + t.state)));
                Unchanged("the tracks folder is as it was (nothing staged, nothing published)", tracksBefore, tracks, true);
            }

            // ---- the import
            UxTest.Section("import Norton and Lincoln");
            var lib = new ProbeLibrary(dir);
            int longest = 0; string longestPath = "";
            var o = Options();
            o.staged = (k, work, outDir) =>
            {
                string top = Path.GetFullPath(work).TrimEnd(Path.DirectorySeparatorChar);
                foreach (string f in Directory.GetFiles(top, "*", SearchOption.AllDirectories)) if (f.Length - top.Length - 1 > longest) { longest = f.Length - top.Length - 1; longestPath = f.Substring(top.Length + 1); }
            };
            var progress = new List<UntamedProgress>();
            var res = Run(found, new[] { "norton", "lincoln" }, tracks, lib, o, none, p => { lock (progress) progress.Add(p); });
            foreach (var t in res.tracks) UxTest.Log("     " + t + "  " + F(t.seconds) + " s, " + Mb(t.bytes) + " MB, " + t.assets + " assets" + (t.warnings.Count > 0 ? "  warnings: " + string.Join(" | ", t.warnings) : ""));
            UxTest.Report(res.tracks.Count == 2 && res.tracks.All(t => t.Ok && !t.replaced) && !res.cancelled, "both imported in " + F(res.seconds) + " s");
            UxTest.Check(res.tracks.All(t => t.testedBuild), "both are the tested build (the four .dx9 files)");
            UxTest.Check(res.tracks[0].folder == "Untamed/norton" && res.tracks[1].folder == "Untamed/lincoln", "installed as Untamed/norton and Untamed/lincoln");
            UxTest.Check(res.tracks[0].olderCopies.SequenceEqual(new[] { "Untamed/norton-v3" }) && res.tracks[1].olderCopies.Count == 0, "Norton's result names the hand-installed Untamed/norton-v3");
            UxTest.Check(Staging(tracks).Count == 0, "no staging folder left");
            Unchanged("the hand-installed Untamed/norton-v3 is untouched", hand, Path.Combine(tracks, "Untamed", "norton-v3"), true);
            bool rising = true; float last = -1;
            lock (progress) foreach (var p in progress) { if (p.overall < last - 1e-6f || p.track < 0 || p.track > 1 || p.count != 2) rising = false; last = p.overall; }
            UxTest.Check(rising && progress.Count > 20 && Math.Abs(last - 1f) < 1e-6f, "progress rises to 1 (" + progress.Count + " calls: " + string.Join(", ", progress.Select(p => p.stage).Distinct()) + ")");
            UxTest.Check(longest > 0 && longest + 10 <= UntamedImporter.WorkPathBudget, "the longest staged path (" + longest + ": " + longestPath + ") + a temporary suffix fits WorkPathBudget " + UntamedImporter.WorkPathBudget);
            foreach (var t in res.tracks) CheckInstalled(tracks, t, found.tracks.First(s => s.known.shortName == t.shortName), iso);
            UxTest.Log("     library reads: " + string.Join(", ", lib.levels) + "; " + string.Join(", ", lib.roots));
            using (var again = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
            {
                var n = again.tracks.First(t => t.known.shortName == "norton"); var l = again.tracks.First(t => t.known.shortName == "lincoln");
                UxTest.Check(n.imported == "Untamed/norton" && n.handInstalled.SequenceEqual(new[] { "Untamed/norton-v3" }) && n.installed != null, "the scan: Norton imported (Untamed/norton), hand-installed Untamed/norton-v3");
                UxTest.Check(l.imported == "Untamed/lincoln" && l.handInstalled.Count == 0 && l.installed == "Untamed/lincoln", "the scan: Lincoln imported (Untamed/lincoln)");
                UxTest.Check(again.tracks.Count(t => t.imported != null) == 2 && UntamedImporter.Installed(tracks).Count == 2, "the scan: two tracks installed");
            }
            UxTest.Section("outdated");
            {
                var nk = found.tracks.First(t => t.known.shortName == "norton").known; string nd = Path.Combine(tracks, "Untamed", "norton");
                UxTest.Check(!UntamedImporter.Outdated(tracks, nk), "Norton as imported now: not outdated");
                UxTest.Check(!OutdatedAs(scratch, nd, nk, UxBuildTrack.PORT, true), "Norton of this version from another library: not outdated");
                UxTest.Check(OutdatedAs(scratch, nd, nk, "UxBuildTrack/4", true) && OutdatedAs(scratch, nd, nk, "UxBuildTrack/5", true)
                             && OutdatedAs(scratch, nd, nk, "UxBuildTrack/6", true) && OutdatedAs(scratch, nd, nk, "UxBuildTrack/7", true),
                             "Norton of UxBuildTrack/4 .. /7 from another library: outdated (/8: its base's softness, its machinery's paint)");
                UxTest.Check(OutdatedAs(scratch, nd, nk, "UxBuildTrack/3", true), "Norton of UxBuildTrack/3 from another library: outdated");
                UxTest.Check(!OutdatedAs(scratch, nd, nk, "UxBuildTrack/7", false) && !OutdatedAs(scratch, nd, nk, "UxBuildTrack/3", false),
                             "Norton of UxBuildTrack/7 or /3 with the tested build's files: not outdated");
                var lk = found.tracks.First(t => t.known.shortName == "lincoln").known; string ld = Path.Combine(tracks, "Untamed", "lincoln");
                UxTest.Check(!OutdatedAs(scratch, ld, lk, UxBuildTrack.PORT, true), "Lincoln of this version from another library: not outdated");
                UxTest.Check(OutdatedAs(scratch, ld, lk, "UxBuildTrack/7", true) && OutdatedAs(scratch, ld, lk, "UxBuildTrack/3", true),
                             "Lincoln of UxBuildTrack/7 or /3 from another library: outdated (/8: its gate riders' clips, the softness)");
            }
            var imported = Snapshot(tracks, true);

            // ---- again without replace
            UxTest.Section("import again, no re-import asked");
            res = Run(found, new[] { "norton", "lincoln" }, tracks, dir, Options(), none);
            UxTest.Report(res.tracks.All(t => t.state == UntamedImportState.AlreadyImported && t.folder != null) && res.seconds < 5, "both AlreadyImported in " + F(res.seconds) + " s");
            Unchanged("nothing was rewritten", imported, tracks, true);

            // ---- re-import: a failure in Norton, Lincoln replaced
            UxTest.Section("re-import with a failure injected into Norton");
            o = Options(true);
            o.staged = (k, work, outDir) => { if (k.shortName == "norton") throw new UxException("injected failure"); };
            var nortonBefore = Snapshot(Path.Combine(tracks, "Untamed", "norton"), true);
            var lincolnBefore = Snapshot(Path.Combine(tracks, "Untamed", "lincoln"), true);
            res = Run(found, new[] { "norton", "lincoln" }, tracks, dir, o, none);
            UxTest.Report(res.tracks[0].state == UntamedImportState.Failed && res.tracks[0].error == "injected failure" && res.tracks[0].folder == null, "Norton: " + res.tracks[0]);
            Unchanged("Norton's track imported before is intact", nortonBefore, Path.Combine(tracks, "Untamed", "norton"), true);
            UxTest.Report(res.tracks[1].Ok && res.tracks[1].replaced && res.tracks[1].testedBuild, "Lincoln went on and was replaced: " + res.tracks[1]);
            {
                var now = Snapshot(Path.Combine(tracks, "Untamed", "lincoln"), true);
                bool sameFiles = now.Count == lincolnBefore.Count && now.All(kv => kv.Key == UntamedImporter.ManifestName || lincolnBefore.TryGetValue(kv.Key, out string v) && v.Substring(v.LastIndexOf('|')) == kv.Value.Substring(kv.Value.LastIndexOf('|')));
                bool rewritten = now.Where(kv => kv.Key != UntamedImporter.ManifestName).All(kv => kv.Value != lincolnBefore[kv.Key]);
                UxTest.Check(sameFiles && rewritten, "the re-imported Lincoln: new files, the same bytes as before (a deterministic conversion)");
                string kind = UxJson.Get(UntamedImporter.ReadManifest(Path.Combine(tracks, "Untamed", "lincoln")), "library", "from") as string;
                UxTest.Check(kind == (dir.IsExtracted ? "game library" : "original install"), "its manifest names the kind of library, not its folder (\"" + kind + "\")");
            }
            UxTest.Check(Staging(tracks).Count == 0, "no staging folder left");
            Unchanged("the hand-installed Untamed/norton-v3 is untouched", hand, Path.Combine(tracks, "Untamed", "norton-v3"), true);

            // ---- re-import cancelled inside the second stadium
            UxTest.Section("re-import cancelled inside the second stadium");
            {
                var cts = new CancellationTokenSource();
                // what the desktops write into a folder does not make a track "changed", and goes with the replaced folder
                string[] desktop = { ".DS_Store", "._mod.ini", "Thumbs.db", "desktop.ini" };
                foreach (string n in desktop) File.WriteAllText(Path.Combine(tracks, "Untamed", "lincoln", n), "desktop\n");
                lincolnBefore = Snapshot(Path.Combine(tracks, "Untamed", "lincoln"), true);
                res = Run(found, new[] { "lincoln", "norton" }, tracks, dir, Options(true), cts.Token, p => { if (p.index == 1 && p.stage == "Converting: collision") cts.Cancel(); });
                UxTest.Report(res.cancelled && res.tracks[0].Ok && res.tracks[0].replaced && res.tracks[1].state == UntamedImportState.Cancelled, string.Join(", ", res.tracks.Select(t => t.shortName + " " + t.state)));
                Unchanged("Norton's track imported before is intact", nortonBefore, Path.Combine(tracks, "Untamed", "norton"), true);
                UxTest.Check(!Same(lincolnBefore, Snapshot(Path.Combine(tracks, "Untamed", "lincoln"), true), out _), "Lincoln was replaced before the cancel");
                UxTest.Check(desktop.All(n => !File.Exists(Path.Combine(tracks, "Untamed", "lincoln", n))), "the desktops' files in it (.DS_Store, ._mod.ini, Thumbs.db, desktop.ini) did not stop that and went with the old folder");
                UxTest.Check(Staging(tracks).Count == 0, "no staging folder left");
                foreach (string s in new[] { "norton", "lincoln" }) UxTest.Check(UntamedImporter.CheckTrack(Path.Combine(tracks, "Untamed", s)).Count == 0, "Untamed/" + s + " passes the track checks");
            }

            // ---- a track whose package the game keeps open and does not let go of (LibraryFiles: nothing released it): said before it is converted
            if (Path.DirectorySeparatorChar == '\\')
            {
                UxTest.Section("a re-import of a track that is in use");
                var inUse = Snapshot(tracks, true);
                using (new FileStream(Path.Combine(tracks, "Untamed", "lincoln", "Beta_Sx_Track_Slot_1.dx9.package"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    res = Run(found, new[] { "lincoln" }, tracks, dir, Options(true), none);
                    UxTest.Report(res.tracks[0].state == UntamedImportState.Failed && res.tracks[0].error.Contains("Mods/Tracks/Untamed/lincoln is still open in this game") && res.tracks[0].error.Contains("restart the game")
                                  && res.tracks[0].steps.Count == 0 && res.seconds < 8, "refused in " + F(res.seconds) + " s, before the disc is read: " + res.tracks[0].error);
                }
                Unchanged("the tracks folder is as it was", inUse, tracks, true);
            }

            // ---- the player's changes are theirs
            UxTest.Section("a changed track, a folder not made by the importer");
            File.AppendAllText(Path.Combine(tracks, "Untamed", "lincoln", "mod.ini"), "; my note\n");
            HandInstall(tracks, "wilford");
            var before = Snapshot(tracks, true);
            res = Run(found, new[] { "lincoln", "wilford" }, tracks, dir, Options(true), none);
            UxTest.Report(res.tracks[0].state == UntamedImportState.Failed && res.tracks[0].error.Contains("was changed since it was imported (mod.ini)"), "the changed Lincoln: " + res.tracks[0].error);
            UxTest.Report(res.tracks[1].state == UntamedImportState.Failed && res.tracks[1].error.Contains("was not made by this importer"), "the hand-made Untamed/wilford: " + res.tracks[1].error);
            File.WriteAllText(Path.Combine(tracks, "Untamed", "norton", "notes.txt"), "mine\n");
            var res2 = Run(found, new[] { "norton" }, tracks, dir, Options(true), none);
            UxTest.Report(res2.tracks[0].state == UntamedImportState.Failed && res2.tracks[0].error.Contains("holds a file the importer did not write (notes.txt)"), "Norton with a file of the player's: " + res2.tracks[0].error);
            File.Delete(Path.Combine(tracks, "Untamed", "norton", "notes.txt"));
            // a dot name is the player's too (only the desktops' own files are passed over)
            File.WriteAllText(Path.Combine(tracks, "Untamed", "norton", ".my-setup.txt"), "mine\n");
            res2 = Run(found, new[] { "norton" }, tracks, dir, Options(true), none);
            UxTest.Report(res2.tracks[0].state == UntamedImportState.Failed && res2.tracks[0].error.Contains("holds a file the importer did not write (.my-setup.txt)"), "Norton with a dot-named file of the player's: " + res2.tracks[0].error);
            UxTest.Check(File.Exists(Path.Combine(tracks, "Untamed", "norton", ".my-setup.txt")), "the file is still there");
            File.Delete(Path.Combine(tracks, "Untamed", "norton", ".my-setup.txt"));
            Directory.CreateDirectory(Path.Combine(tracks, "Untamed", "norton", ".mine")); File.WriteAllText(Path.Combine(tracks, "Untamed", "norton", ".mine", "notes.txt"), "mine\n");
            res2 = Run(found, new[] { "norton" }, tracks, dir, Options(true), none);
            UxTest.Report(res2.tracks[0].state == UntamedImportState.Failed && res2.tracks[0].error.Contains("holds a folder the importer did not write (.mine)"), "Norton with a dot-named folder of the player's: " + res2.tracks[0].error);
            UxTest.Check(File.Exists(Path.Combine(tracks, "Untamed", "norton", ".mine", "notes.txt")), "the folder and its file are still there");
            Directory.Delete(Path.Combine(tracks, "Untamed", "norton", ".mine"), true);
            Unchanged("all three are untouched", before, tracks, true);

            // ---- what a crashed import left
            UxTest.Section("a crashed import's staging folder");
            {
                string stale = Path.Combine(tracks, UntamedImporter.StagingPrefix + "0123abcd"), held = Path.Combine(tracks, UntamedImporter.StagingPrefix + "89abcdef");
                Directory.CreateDirectory(Path.Combine(stale, "w", "meshes")); File.WriteAllText(Path.Combine(stale, "w", "meshes", "x.surface"), "half");
                Directory.CreateDirectory(Path.Combine(stale, "o")); File.WriteAllText(Path.Combine(stale, "o", "Beta_Sx_Track_Slot_1.dx9.package.tmp"), "half");
                File.WriteAllText(Path.Combine(stale, "lock"), "");
                // the crash came after Denton's old track was set aside and before the new one was in; Lincoln's new one was in already
                Directory.CreateDirectory(Path.Combine(stale, "previous", "denton")); File.WriteAllText(Path.Combine(stale, "previous", "denton", UntamedImporter.ManifestName), "{}");
                File.WriteAllText(Path.Combine(stale, "previous", "denton", "mod.ini"), "name = old denton\n");
                Directory.CreateDirectory(Path.Combine(stale, "previous", "lincoln")); File.WriteAllText(Path.Combine(stale, "previous", "lincoln", "mod.ini"), "name = old lincoln\n");
                Directory.CreateDirectory(held); File.WriteAllText(Path.Combine(held, "lock"), "");
                // a link in it to a folder outside (with a read-only file): the clean-up removes the link and never goes through it
                string roLeft = Path.Combine(scratch, "quick-outside", "ro.txt");
                if (File.Exists(roLeft)) File.SetAttributes(roLeft, FileAttributes.Normal);   // (an earlier run's)
                string outside = UxTest.FreshFolder(scratch, "quick-outside");
                File.WriteAllText(Path.Combine(outside, "ro.txt"), "outside, read-only\n"); File.SetAttributes(Path.Combine(outside, "ro.txt"), FileAttributes.ReadOnly);
                Directory.CreateDirectory(Path.Combine(outside, "sub")); File.WriteAllText(Path.Combine(outside, "sub", "x.txt"), "outside\n");
                var outsideBefore = Snapshot(outside, true);
                bool linked = Link(Path.Combine(stale, "w", "link"), outside) && Link(Path.Combine(stale, "previous", "lincoln", ".link"), outside);
                // (and read-only files of its own, which must not stop it)
                File.SetAttributes(Path.Combine(stale, "w", "meshes", "x.surface"), FileAttributes.ReadOnly);
                var lincolnNow = Snapshot(Path.Combine(tracks, "Untamed", "lincoln"), true);
                using (new FileStream(Path.Combine(held, "lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    res = Run(found, new[] { "norton" }, tracks, dir, Options(), none);    // (AlreadyImported: only the clean-up runs)
                    UxTest.Check(res.tracks[0].state == UntamedImportState.AlreadyImported, "the import ran");
                    UxTest.Check(!Directory.Exists(stale), "the crashed import's staging folder was removed");
                    if (linked)
                    {
                        Unchanged("the folder outside that two links in it pointed at is as it was (its files, their times)", outsideBefore, outside, true);
                        UxTest.Check((File.GetAttributes(Path.Combine(outside, "ro.txt")) & FileAttributes.ReadOnly) != 0, "its read-only file is still read-only");
                    }
                    else UxTest.Skip("no link could be made here (mklink /J, or a symbolic link): the clean-up through a link is not tested");
                    UxTest.Check(File.Exists(Path.Combine(tracks, "Untamed", "denton", "mod.ini")) && File.ReadAllText(Path.Combine(tracks, "Untamed", "denton", "mod.ini")) == "name = old denton\n", "the track it had set aside is back (Untamed/denton)");
                    Unchanged("the track that had got in is untouched (Untamed/lincoln)", lincolnNow, Path.Combine(tracks, "Untamed", "lincoln"), true);
                    UxTest.Check(Directory.Exists(held), "a staging folder whose lock is held (a running import) is left");
                }
                UxTest.Check(UntamedImporter.CleanStaging(tracks) == 1 && !Directory.Exists(held), "once its lock is free it goes too");
            }
            Unchanged("the hand-installed Untamed/norton-v3 is untouched", hand, Path.Combine(tracks, "Untamed", "norton-v3"), true);
        }

        // ---- a disc that differs
        if (folder != null && Directory.Exists(Path.Combine(folder, "Database")))
        {
            UxTest.Section("a disc folder that differs");
            string copy = UxTest.FreshFolder(scratch, "disc-copy");
            Directory.CreateDirectory(Path.Combine(copy, "Database")); Directory.CreateDirectory(Path.Combine(copy, "AI"));
            foreach (string ext in new[] { "level", "database", "package", "scene" }) File.Copy(Path.Combine(folder, "Database", "Lincoln_STADIUM.xenon." + ext), Path.Combine(copy, "Database", "Lincoln_STADIUM.xenon." + ext));
            File.Copy(Path.Combine(folder, "AI", "Lincoln_STADIUM-ec.tdf07"), Path.Combine(copy, "AI", "Lincoln_STADIUM-ec.tdf07"));
            string tracks2 = Path.Combine(UxTest.FreshFolder(scratch, "quick2"), "Mods", "Tracks");
            using (var found = UntamedImporter.Scan(new[] { copy }, tracks2, null, CancellationToken.None))
            {
                var res = Run(found, new[] { "lincoln" }, tracks2, dir, Options(), CancellationToken.None);
                UxTest.Report(res.tracks[0].state == UntamedImportState.Failed && res.tracks[0].error.Contains("needs Fairview_STADIUM of the same disc"), "Lincoln alone in a folder: " + res.tracks[0].error);
            }
            string pkg = Path.Combine(copy, "Database", "Lincoln_STADIUM.xenon.package");
            using (var f = new FileStream(pkg, FileMode.Open, FileAccess.ReadWrite)) { f.Position = 20_000_000; int b = f.ReadByte(); f.Position = 20_000_000; f.WriteByte((byte)(b ^ 0x40)); }
            using (var found = UntamedImporter.Scan(new[] { copy }, tracks2, null, CancellationToken.None))
            {
                UxTest.Check(found.Ready.Count() == 1, "the scan takes the changed package (it does not read it)");
                var res = Run(found, new[] { "lincoln" }, tracks2, dir, Options(), CancellationToken.None);
                UxTest.Report(res.tracks[0].state == UntamedImportState.Failed && res.tracks[0].error.Contains("Lincoln_STADIUM.xenon.package differs from the supported disc"), "one package byte changed: " + res.tracks[0].error);
            }
            UxTest.Check(Staging(tracks2).Count == 0 && !Directory.Exists(Path.Combine(tracks2, "Untamed")), "nothing was left in the tracks folder");
            Directory.Delete(copy, true);
        }
        else UxTest.Log("(no --folder: the differing-disc test is not run)");
    }

    /// A published track: its files, the manifest against the files and the supported disc, the track checks.
    static void CheckInstalled(string tracks, UntamedTrackResult t, UntamedTrackSource src, string iso)
    {
        string dir = Path.Combine(tracks, "Untamed", t.shortName);
        var names = Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var k = src.known;
        var lv = UxCommon.Level(k.build);
        string stem = UntamedImporter.SlotStemOf(k), iniKind = k.FreeRideOnly ? "freeride" : UxCommon.IsWaypointTrack(lv) ? "waypoint" : k.National && !UxCommon.IsSupercrossCourse(lv) ? "national" : "supercross";
        if (k.World) UxTest.Check(k.FreeRideOnly && !k.National && stem == "Beta_Fmx_Track_Slot_1", t.shortName + ": a free-ride world (Beta_Fmx_Track_Slot_1)");
        var want = new[] { stem + ".dx9.database", stem + ".dx9.level", stem + ".dx9.package", stem + ".dx9.scene", "mod.ini", "preview.png", "sha256.txt", "untamed-import.json" };
        UxTest.Check(names.SequenceEqual(want) && Directory.GetDirectories(dir).Length == 0, t.shortName + ": the folder holds the four files, mod.ini, preview.png, sha256.txt and the manifest (" + string.Join(", ", names) + ")");
        var probs = UntamedImporter.CheckTrack(dir, null, k.FreeRideOnly, k.National, UxCommon.IsSupercrossCourse(lv), UxCommon.IsWaypointTrack(lv));
        UxTest.Check(probs.Count == 0, t.shortName + ": passes the track checks" + (probs.Count > 0 ? ": " + string.Join("; ", probs) : ""));
        var ini = File.ReadAllText(Path.Combine(dir, "mod.ini"));
        UxTest.Check(ini.Contains("name = " + lv.display + " (Untamed)\n") && ini.Contains("\nkind = " + iniKind + "\n") && ini.Contains("\nthumbnail = preview.png\n"), t.shortName + ": mod.ini names it, kind " + iniKind);
        var m = UntamedImporter.ReadManifest(dir);
        if (!UxTest.Check(m != null, t.shortName + ": the manifest reads")) return;
        bool head = (string)m.Get("importer") == UntamedImporter.ImporterVersion && (string)m.Get("converter") == UxBuildTrack.PORT && (string)m.Get("level") == k.level && (string)m.Get("short") == k.shortName
                    && (string)m.Get("slot") == stem && m.Get("tested_build") is bool tb && tb && m.Get("imported_utc") is string && m.Get("options") is JObj;
        UxTest.Check(head, t.shortName + ": the manifest names the importer, the converter, the level, the options and the tested build");
        string wantBase = k.National || k.World ? "NAT_Bedford" : "SX_FortDodge";
        UxTest.Check((string)UxJson.Get(m, "library", "base") == wantBase && (string)m.Get("kind") == k.Kind && (string)UxJson.Get(m, "source", "race_line") == k.tdf,
                     t.shortName + ": the manifest's base is " + wantBase + ", its kind " + k.Kind + ", its race line " + k.tdf);
        var s = UxJson.Get(m, "source", "sha256") as JObj;
        bool source = s != null && (string)s.Get("database") == k.databaseSha256 && (string)s.Get("scene") == k.sceneSha256 && (string)s.Get("tdf07") == k.tdfSha256 && (string)s.Get("package") == k.packageSha256
                      && ((string)s.Get("level")).Length == 64 && (string)UxJson.Get(m, "source", "from") == Path.GetFileName(iso) && (string)UxJson.Get(m, "source", "form") == "disc image"
                      && (string)UxJson.Get(m, "source", "title_id") == "545107DE";
        UxTest.Check(source, t.shortName + ": the manifest's source hashes are the supported disc's (database, scene, race line, package); it names the disc image");
        // the folder is shared as it is: no path in the manifest (the only '/' are in the importer's and the converter's versions)
        string text = File.ReadAllText(Path.Combine(dir, UntamedImporter.ManifestName)), from = UxJson.Get(m, "library", "from") as string;
        var slashed = text.Split('\n').Where(l => l.Contains('/')).Select(l => l.Trim().Split(':')[0].Trim('"')).ToList();
        bool noPath = !text.Contains('\\') && slashed.SequenceEqual(new[] { "importer", "converter" }) && (from == "library" || from == "original install" || from == "game library");
        UxTest.Check(noPath, t.shortName + ": the manifest holds no path (the disc image by name, the library as \"" + from + "\")");
        var files = (List<object>)m.Get("files");
        bool all = files.Count == 7;
        foreach (JObj f in files)
        {
            string p = Path.Combine(dir, (string)f.Get("name"));
            if (!File.Exists(p) || new FileInfo(p).Length != (long)f.Get("bytes") || UxBin.Sha256File(p) != (string)f.Get("sha256")) all = false;
        }
        UxTest.Check(all, t.shortName + ": the manifest lists the 7 files with their sizes and sha256");
        foreach (string kind in UxCommon.SlotFileKinds)
            UxTest.Check(UxBin.Sha256File(Path.Combine(dir, stem + ".dx9." + kind)) == UntamedImporter.TestedSha256(t.shortName, kind), t.shortName + ": ." + kind + " = the tested build");
    }

    // ------------------------------------------------------------------------------------------------------- the nationals
    /// The stock levels an import read (ProbeLibrary) that the library check does not name for these tracks (empty: it names them all).
    static List<string> Unnamed(UxDirectoryLibrary dir, ProbeLibrary read, IEnumerable<UntamedKnown> tracks)
    {
        var missed = new List<string>();
        foreach (string level in read.levels.Where(l => !l.StartsWith("(absent)", StringComparison.Ordinal)).Concat(read.roots).ToList())
        {
            var hide = new ProbeLibrary(dir); hide.hidden.Add(level);
            if (UntamedImporter.LibraryProblem(hide, tracks) == null) missed.Add(level);
        }
        return missed;
    }

    static void Nationals(string iso, UxDirectoryLibrary dir, string scratch, string folder)
    {
        var none = CancellationToken.None;
        string tracks = Path.Combine(UxTest.FreshFolder(scratch, "nat"), "Mods", "Tracks");
        using (var found = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
        {
            UxTest.Section("nationals: the scan");
            UntamedTrackSource T(string s) => found.tracks.First(t => t.known.shortName == s);
            var nats = found.tracks.Where(t => t.known.mode == "nat").ToList();
            var compound = found.tracks.Where(t => t.known.mode == "ui").ToList();
            UxTest.Report(found.tracks.Count == N && NBase == 35 && N == 72 && nats.Count == 12 && nats.All(t => t.Ok) && found.unsupported.Count == 0
                          && compound.Count == 1 && compound[0].Ok && compound[0].known.FreeRideOnly && !compound[0].known.HasRaceLine,
                          found.tracks.Count + " tracks listed, the loading compound " + (compound.Count == 1 && compound[0].Ok ? "ready (free ride only, no race line)" : "NOT ready") + ", " + nats.Count(t => t.Ok) + " of " + nats.Count + " nationals ready (" + string.Join(", ", nats.Select(t => t.known.shortName)) + "); not supported: " + string.Join(", ", found.unsupported));
            UxTest.Check(UntamedImporter.UnsupportedName("DelSol_World") == "Del Sol" && UntamedImporter.UnsupportedName("Sutherlin_Valley_WORLD") == "Sutherlin Valley"
                         && UntamedImporter.UnsupportedName("SX_Some_STADIUM") == "SX Some", "the UI names an unsupported level as the track (DelSol_World -> Del Sol, SX_Some_STADIUM -> SX Some)");
            var a = T("crawley").known; var b = T("crawleyb").known;
            UxTest.Check(a.level == b.level && a.TdfName == "Crawley_Creek_WORLD-nat.tdf07" && b.TdfName == "Crawley_Creek_WORLD-nat1.tdf07" && b.name == "Crawley Creek B" && a.Kind == "National" && b.Kind == "National"
                         && UntamedImporter.SlotStemOf(b) == "Beta_Nat_Track_Slot_1", "Crawley Creek and Crawley Creek B: two rows of one level, their own race lines, National, Beta_Nat_Track_Slot_1");
            UxTest.Check(found.tracks.Select(t => t.known.shortName).ToList().IndexOf("crawleyb") == found.tracks.Select(t => t.known.shortName).ToList().IndexOf("crawley") + 1, "listed in the table's order (the B line after the A line)");
            string m = Throws(() => Run(found, new[] { "crawley", "crawley" }, tracks, dir, Options(), none));
            UxTest.Report(m == "A track was chosen twice.", "a track chosen twice: \"" + m + "\"");

            UxTest.Section("nationals: Crawley Creek and Crawley Creek B together");
            var lib = new ProbeLibrary(dir);
            var progress = new List<UntamedProgress>();
            var res = Run(found, new[] { "crawley", "crawleyb" }, tracks, lib, Options(), none, p => { lock (progress) progress.Add(p); });
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                foreach (var t in res.tracks) UxTest.Log("     " + t + "  " + F(t.seconds) + " s, " + Mb(t.bytes) + " MB, " + t.assets + " assets; process peak so far " + Mb(proc.PeakWorkingSet64) + " MB" + (t.warnings.Count > 0 ? "  warnings: " + string.Join(" | ", t.warnings) : ""));
            UxTest.Report(res.tracks.Count == 2 && res.tracks.All(t => t.Ok && t.testedBuild) && res.tracks[0].folder == "Untamed/crawley" && res.tracks[1].folder == "Untamed/crawleyb",
                          "both imported (" + F(res.seconds) + " s) into two folders, Untamed/crawley and Untamed/crawleyb, both the tested build");
            foreach (var t in res.tracks) CheckInstalled(tracks, t, T(t.shortName), iso);
            foreach (string s in new[] { "crawley", "crawleyb" })
            {   // what TrackMods lists a track by: the Beta_Nat slot (KindOf: National) and mod.ini kind national
                string d = Path.Combine(tracks, "Untamed", s);
                bool nat = File.Exists(Path.Combine(d, "Beta_Nat_Track_Slot_1.dx9.level")) && !Directory.GetFiles(d, "Beta_Sx_*").Any()
                           && UntamedImporter.ParseIni(File.ReadAllText(Path.Combine(d, "mod.ini"))).TryGetValue("kind", out string kind) && kind == "national";
                UxTest.Check(nat, "Untamed/" + s + " lists as National (Beta_Nat_Track_Slot_1, mod.ini kind national)");
            }
            UxTest.Check(!UxBin.Same(File.ReadAllBytes(Path.Combine(tracks, "Untamed", "crawley", "Beta_Nat_Track_Slot_1.dx9.scene")), File.ReadAllBytes(Path.Combine(tracks, "Untamed", "crawleyb", "Beta_Nat_Track_Slot_1.dx9.scene"))),
                         "the two lines are two different tracks (their scenes differ)");
            bool rising = true; float last = -1;
            lock (progress) foreach (var p in progress) { if (p.overall < last - 1e-6f) rising = false; last = p.overall; }
            UxTest.Check(rising && Math.Abs(last - 1f) < 1e-6f, "progress rises to 1 (" + progress.Count + " calls)");
            var missed = Unnamed(dir, lib, new[] { a, b });
            UxTest.Report(missed.Count == 0, "the library check names, for these two, every stock level their import read (" + lib.levels.Count(l => !l.StartsWith("(", StringComparison.Ordinal)) + ")" + (missed.Count > 0 ? "; NOT named: " + string.Join(", ", missed) : ""));
            UxTest.Check(Staging(tracks).Count == 0, "no staging folder left");
            using (var again = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
            {
                var ca = again.tracks.First(t => t.known.shortName == "crawley"); var cb = again.tracks.First(t => t.known.shortName == "crawleyb");
                UxTest.Check(ca.imported == "Untamed/crawley" && cb.imported == "Untamed/crawleyb" && ca.installed == "Untamed/crawley" && cb.installed == "Untamed/crawleyb"
                             && UntamedImporter.Installed(tracks).Select(k => k.shortName).SequenceEqual(new[] { "crawley", "crawleyb" }), "the scan: each line imported in its own folder");
            }

            UxTest.Section("nationals: Pine Lakes (4,096 px heightfield)");
            var lib2 = new ProbeLibrary(dir);
            res = Run(found, new[] { "pinelakes" }, tracks, lib2, Options(), none);
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                UxTest.Report(res.tracks[0].Ok && res.tracks[0].testedBuild, res.tracks[0] + "  " + F(res.tracks[0].seconds) + " s, " + Mb(res.tracks[0].bytes) + " MB, tested build " + res.tracks[0].testedBuild + "; process peak so far " + Mb(proc.PeakWorkingSet64) + " MB");
            if (res.tracks[0].Ok) CheckInstalled(tracks, res.tracks[0], T("pinelakes"), iso);
            missed = Unnamed(dir, lib2, new[] { T("pinelakes").known });
            UxTest.Report(missed.Count == 0, "the library check names, for Pine Lakes, every stock level its import read" + (missed.Count > 0 ? "; NOT named: " + string.Join(", ", missed) : ""));
            UxTest.Log("     library reads: " + string.Join(", ", lib2.levels));

            UxTest.Section("nationals: Del Sol (the rock blend, the heightfield under the rock)");
            var lib3 = new ProbeLibrary(dir);
            res = Run(found, new[] { "delsol" }, tracks, lib3, Options(), none);
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                UxTest.Report(res.tracks[0].Ok && res.tracks[0].testedBuild && res.tracks[0].folder == "Untamed/delsol",
                              res.tracks[0] + "  " + F(res.tracks[0].seconds) + " s, " + Mb(res.tracks[0].bytes) + " MB, tested build " + res.tracks[0].testedBuild + "; process peak so far " + Mb(proc.PeakWorkingSet64) + " MB");
            if (res.tracks[0].Ok) CheckInstalled(tracks, res.tracks[0], T("delsol"), iso);
            missed = Unnamed(dir, lib3, new[] { T("delsol").known });
            UxTest.Report(missed.Count == 0, "the library check names, for Del Sol, every stock level its import read" + (missed.Count > 0 ? "; NOT named: " + string.Join(", ", missed) : ""));
            UxTest.Log("     library reads: " + string.Join(", ", lib3.levels));
            {
                var ck = T("crawley").known; string cd = Path.Combine(tracks, "Untamed", "crawley");
                UxTest.Check(!OutdatedAs(scratch, cd, ck, UxBuildTrack.PORT, true) && OutdatedAs(scratch, cd, ck, "UxBuildTrack/4", true),
                             "Crawley Creek of this version from another library: not outdated; of UxBuildTrack/4: outdated");
            }

            // ---- a national cancelled in its terrain stage (a 4,096 grid) and in its assembly: its work store and staged track go
            foreach (var (stage, after) in new[] { ("Converting: terrain", 6.0), ("Sky and light", 2.0) })
            {
                UxTest.Section("nationals: Pine Lakes re-import cancelled " + F(after) + " s into \"" + stage + "\"");
                var before = Snapshot(tracks, true);
                var cts = new CancellationTokenSource(); var clock = System.Diagnostics.Stopwatch.StartNew(); double at = -1; var stages = new List<string>(); bool armed = false;
                cts.Token.Register(() => at = clock.Elapsed.TotalSeconds);
                res = Run(found, new[] { "pinelakes" }, tracks, dir, Options(true), cts.Token, p =>
                {
                    lock (stages)
                    {
                        if (stages.Count == 0 || stages[stages.Count - 1] != p.stage) stages.Add(p.stage);
                        if (p.stage == stage && !armed) { armed = true; cts.CancelAfter(TimeSpan.FromSeconds(after)); }
                    }
                });
                double took = clock.Elapsed.TotalSeconds;
                UxTest.Report(at >= 0 && res.cancelled && res.tracks[0].state == UntamedImportState.Cancelled && took - at < 5,
                              "cancelled at " + F(at) + " s (" + string.Join(" > ", stages) + "), ended " + F(took - at) + " s later: " + res.tracks[0].state);
                Unchanged("the tracks folder is as it was (Untamed/pinelakes kept, nothing staged)", before, tracks, true);
                UxTest.Check(Staging(tracks).Count == 0, "no staging folder left (the work store went with it)");
            }
        }

        // ---- the calibration level: a national (besides Sutherlin) reads Sutherlin Valley of the same disc
        if (folder != null && Directory.Exists(Path.Combine(folder, "Database")))
        {
            UxTest.Section("nationals: a disc folder without Sutherlin Valley");
            string copy = UxTest.FreshFolder(scratch, "disc-nat");
            Directory.CreateDirectory(Path.Combine(copy, "Database")); Directory.CreateDirectory(Path.Combine(copy, "AI"));
            foreach (string ext in new[] { "level", "database", "package", "scene" }) File.Copy(Path.Combine(folder, "Database", "Crawley_Creek_WORLD.xenon." + ext), Path.Combine(copy, "Database", "Crawley_Creek_WORLD.xenon." + ext));
            foreach (string tdf in new[] { "Crawley_Creek_WORLD-nat.tdf07", "Crawley_Creek_WORLD-nat1.tdf07" }) File.Copy(Path.Combine(folder, "AI", tdf), Path.Combine(copy, "AI", tdf));
            string tracks2 = Path.Combine(UxTest.FreshFolder(scratch, "nat2"), "Mods", "Tracks");
            using (var found = UntamedImporter.Scan(new[] { copy }, tracks2, null, none))
            {
                UxTest.Check(found.Ready.Select(t => t.known.shortName).SequenceEqual(new[] { "crawley", "crawleyb" }), "the scan finds both race lines of the copy (" + string.Join(", ", found.Ready.Select(t => t.known.shortName)) + ")");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var res = Run(found, new[] { "crawleyb" }, tracks2, dir, Options(), none);
                UxTest.Report(res.tracks[0].state == UntamedImportState.Failed && res.tracks[0].error.Contains("needs Sutherlin_Valley_WORLD of the same disc") && res.tracks[0].error.Contains("choose the whole disc")
                              && clock.Elapsed.TotalSeconds < 15, "Crawley Creek B without Sutherlin Valley, refused in " + F(clock.Elapsed.TotalSeconds) + " s (before the build): " + res.tracks[0].error);
            }
            UxTest.Check(Staging(tracks2).Count == 0 && !Directory.Exists(Path.Combine(tracks2, "Untamed")), "nothing was left in the tracks folder");
            Directory.Delete(copy, true);
        }
        else UxTest.Log("(no --folder: the test without Sutherlin Valley's files is not run)");
    }

    // ------------------------------------------------------------------------------------------------------- the outdoor freestyle worlds
    static void Worlds(string iso, UxDirectoryLibrary dir, string scratch)
    {
        var none = CancellationToken.None;
        string tracks = Path.Combine(UxTest.FreshFolder(scratch, "fmx"), "Mods", "Tracks");
        string[] shorts = { "sutherlin-fmx", "clearwater-fmx", "delsol-fmx", "coyoteridge-fmx" };
        using (var found = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
        {
            UxTest.Section("worlds: the scan");
            UntamedTrackSource T(string s) => found.tracks.First(t => t.known.shortName == s);
            var w = found.tracks.Where(t => t.known.World && t.known.mode == "fmx").ToList();
            var order = found.tracks.Select(t => t.known.shortName).ToList();
            UxTest.Report(w.Select(t => t.known.shortName).SequenceEqual(shorts) && w.All(t => t.Ok && t.known.Kind == "Freestyle" && t.known.FreeRideOnly && !t.known.National
                                                                                     && UntamedImporter.SlotStemOf(t.known) == "Beta_Fmx_Track_Slot_1")
                          && order.IndexOf("sutherlin-fmx") > order.IndexOf("splitoakb"),
                          "the 4 worlds ready, after the nationals, as free-ride Freestyle rows (" + string.Join(", ", w.Select(t => t.known.shortName + " " + t.known.name)) + ")");
            foreach (string s in shorts)
            {
                var k = T(s).known; var nat = found.tracks.First(t => t.known.mode == "nat" && t.known.level == k.level).known;
                UxTest.Check(k.level == nat.level && k.databaseSha256 == nat.databaseSha256 && k.packageSha256 == nat.packageSha256 && k.TdfName == k.level + "-fmx.tdf07" && k.name == nat.name + " Freestyle",
                             s + ": the level files of " + nat.shortName + ", its own race line " + k.TdfName + ", named " + k.name);
            }
            UxTest.Section("worlds: Sutherlin Valley and Sutherlin Valley Freestyle together");
            var lib = new ProbeLibrary(dir);
            var res = Run(found, new[] { "sutherlin", "sutherlin-fmx" }, tracks, lib, Options(), none);
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                foreach (var t in res.tracks) UxTest.Log("     " + t + "  " + F(t.seconds) + " s, " + Mb(t.bytes) + " MB, " + t.assets + " assets; process peak so far " + Mb(proc.PeakWorkingSet64) + " MB" + (t.warnings.Count > 0 ? "  warnings: " + string.Join(" | ", t.warnings) : ""));
            UxTest.Report(res.tracks.Count == 2 && res.tracks.All(t => t.Ok && t.testedBuild) && res.tracks[0].folder == "Untamed/sutherlin" && res.tracks[1].folder == "Untamed/sutherlin-fmx",
                          "both imported (" + F(res.seconds) + " s) into two folders, Untamed/sutherlin and Untamed/sutherlin-fmx, both the tested build");
            foreach (var t in res.tracks) CheckInstalled(tracks, t, T(t.shortName), iso);
            {
                string d = Path.Combine(tracks, "Untamed", "sutherlin-fmx");
                bool fr = File.Exists(Path.Combine(d, "Beta_Fmx_Track_Slot_1.dx9.level")) && !Directory.GetFiles(d, "Beta_Nat_*").Any()
                          && UntamedImporter.ParseIni(File.ReadAllText(Path.Combine(d, "mod.ini"))).TryGetValue("kind", out string kind) && kind == "freeride";
                UxTest.Check(fr, "Untamed/sutherlin-fmx lists as a free-ride track (Beta_Fmx_Track_Slot_1, mod.ini kind freeride)");
            }
            var missed = Unnamed(dir, lib, new[] { T("sutherlin").known, T("sutherlin-fmx").known });
            UxTest.Report(missed.Count == 0, "the library check names, for these two, every stock level their import read" + (missed.Count > 0 ? "; NOT named: " + string.Join(", ", missed) : ""));
            UxTest.Log("     library reads: " + string.Join(", ", lib.levels));
            UxTest.Check(Staging(tracks).Count == 0, "no staging folder left");
            using (var again = UntamedImporter.Scan(new[] { iso }, tracks, null, none))
            {
                var a = again.tracks.First(t => t.known.shortName == "sutherlin"); var b = again.tracks.First(t => t.known.shortName == "sutherlin-fmx");
                UxTest.Check(a.imported == "Untamed/sutherlin" && b.imported == "Untamed/sutherlin-fmx", "the scan: the national and its world each imported in its own folder");
            }
            foreach (string s in new[] { "delsol-fmx" })
            {
                UxTest.Section("worlds: " + T(s).known.name + (s == "delsol-fmx" ? " (the heightfield under the rock, no groove in its square)" : ""));
                var lib2 = new ProbeLibrary(dir);
                res = Run(found, new[] { s }, tracks, lib2, Options(), none);
                using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                    UxTest.Report(res.tracks[0].Ok && res.tracks[0].testedBuild && res.tracks[0].folder == "Untamed/" + s,
                                  res.tracks[0] + "  " + F(res.tracks[0].seconds) + " s, " + Mb(res.tracks[0].bytes) + " MB, tested build " + res.tracks[0].testedBuild + "; process peak so far " + Mb(proc.PeakWorkingSet64) + " MB");
                if (res.tracks[0].Ok) CheckInstalled(tracks, res.tracks[0], T(s), iso);
                missed = Unnamed(dir, lib2, new[] { T(s).known });
                UxTest.Report(missed.Count == 0, "the library check names, for " + s + ", every stock level its import read" + (missed.Count > 0 ? "; NOT named: " + string.Join(", ", missed) : ""));
                UxTest.Log("     library reads: " + string.Join(", ", lib2.levels));
            }
            {
                var k = T("delsol-fmx").known; string d = Path.Combine(tracks, "Untamed", "delsol-fmx");
                UxTest.Check(!OutdatedAs(scratch, d, k, UxBuildTrack.PORT, true) && OutdatedAs(scratch, d, k, "UxBuildTrack/4", true),
                             "Del Sol Freestyle of this version from another library: not outdated; of UxBuildTrack/4: outdated");
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------- a library without some levels
    /// hide --hide A,B --levels norton,lincoln: imports the stadiums from a library that lacks the named stock levels (what the
    /// importer's library check lets through must then convert, and give the tested build).
    static void Hide(string iso, UxDirectoryLibrary dir, string scratch, string hide, string levels)
    {
        UxTest.Section("import " + levels + " without " + hide);
        string tracks = Path.Combine(UxTest.FreshFolder(scratch, "hide"), "Mods", "Tracks");
        var lib = new ProbeLibrary(dir);
        foreach (string h in hide.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) lib.hidden.Add(h);
        var memory = new Dictionary<string, string>();
        var o = Options();
        o.staged = (k, work, outDir) =>
        {
            long bytes = Directory.GetFiles(work, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) + Directory.GetFiles(outDir).Sum(f => new FileInfo(f).Length);
            using (var p = System.Diagnostics.Process.GetCurrentProcess())
                memory[k.shortName] = "managed heap " + Mb(GC.GetTotalMemory(false)) + " MB, working set " + Mb(p.WorkingSet64) + " MB, staged " + Mb(bytes) + " MB";
        };
        using (var found = UntamedImporter.Scan(new[] { iso }, tracks, null, CancellationToken.None))
        {
            UntamedImportResult res = null;
            string m = Throws(() => res = Run(found, levels.Split(','), tracks, lib, o, CancellationToken.None));
            if (m != null) { UxTest.Report(false, "refused: " + m); return; }
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                foreach (var t in res.tracks)
                    UxTest.Report(t.Ok && t.testedBuild, t.ToString() + (t.Ok ? "  tested build " + t.testedBuild : "") + "  " + F(t.seconds) + " s, " + Mb(t.bytes) + " MB; process peak " + Mb(proc.PeakWorkingSet64) + " MB"
                                  + (memory.TryGetValue(t.shortName, out string mem) ? "; when staged: " + mem : ""));
            foreach (var t in res.tracks) UxTest.Log("         " + string.Join("  ", t.steps.Select(st => st.Key + " " + F(st.Value))));
            UxTest.Log("     library reads: " + string.Join(", ", lib.levels));
        }
    }

    // ------------------------------------------------------------------------------------------------------- all
    static void All(string iso, UxDirectoryLibrary dir, string scratch, string levels = "")
    {
        // --levels a,b: only those tracks (the extra tracks alone, say); every other check as for all of them
        var only = new HashSet<string>(levels.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        int count = only.Count > 0 ? only.Count : N;
        UxTest.Section("import " + (only.Count > 0 ? count + " of the " + N : "all " + N) + " tracks");
        string tracks = Path.Combine(UxTest.FreshFolder(scratch, "all"), "Mods", "Tracks");
        var lib = new ProbeLibrary(dir);
        int longest = 0; string longestPath = ""; long peakStage = 0;
        var o = Options();
        var memory = new Dictionary<string, string>();
        o.staged = (k, work, outDir) =>
        {
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) memory[k.shortName] = "heap " + Mb(GC.GetTotalMemory(true)) + " MB, working set " + Mb(p.WorkingSet64) + " MB";
            string top = Path.GetFullPath(work).TrimEnd(Path.DirectorySeparatorChar); long bytes = 0;
            foreach (string f in Directory.GetFiles(top, "*", SearchOption.AllDirectories)) { bytes += new FileInfo(f).Length; if (f.Length - top.Length - 1 > longest) { longest = f.Length - top.Length - 1; longestPath = f.Substring(top.Length + 1); } }
            foreach (string f in Directory.GetFiles(outDir)) bytes += new FileInfo(f).Length;
            peakStage = Math.Max(peakStage, bytes);
        };
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        using (var found = UntamedImporter.Scan(new[] { iso }, tracks, null, CancellationToken.None))
        {
            // (the scan keeps every track: an import may need another of the same disc, the compound's race Fairview)
            var chosen = found.tracks.Where(t => only.Count == 0 || only.Contains(t.known.shortName)).ToList();
            long need = UntamedImporter.NeededBytes(chosen.Select(t => t.known));
            // each track in an import of its own with a library of its own: the stock cache lives for one import, so what an import reads is
            // what that track needs (in one import of all, a level read for an earlier track would not be read again)
            var res = new UntamedImportResult(); var reads = new Dictionary<string, ProbeLibrary>(StringComparer.Ordinal);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var src in chosen)
            {
                var own = reads[src.known.shortName] = new ProbeLibrary(dir);
                var one = UntamedImporter.Import(found, new[] { src }, tracks, own, o, null, CancellationToken.None);
                res.tracks.AddRange(one.tracks);
                foreach (string l in own.levels) lib.levels.Add(l);
                foreach (string r in own.roots) lib.roots.Add(r);
            }
            res.seconds = clock.Elapsed.TotalSeconds;
            long total = 0;
            foreach (var t in res.tracks)
            {
                UxTest.Log("     " + t.displayName.PadRight(28) + " " + t.state + "  " + F(t.seconds).PadLeft(5) + " s  " + Mb(t.bytes).PadLeft(5) + " MB  " + t.assets + " assets  tested build " + t.testedBuild
                           + "  estimate " + Mb(UntamedImporter.EstimatedBytes(t.known)) + " MB  after it: " + (memory.TryGetValue(t.shortName, out string mem) ? mem : "-") + (t.error != null ? "  " + t.error : "") + (t.warnings.Count > 0 ? "  warnings: " + string.Join(" | ", t.warnings) : ""));
                total += t.bytes;
                UxTest.Log("         " + string.Join("  ", t.steps.Select(st => st.Key + " " + F(st.Value))));
            }
            proc.Refresh();
            UxTest.Report(res.tracks.Count == count && res.tracks.All(t => t.Ok), res.tracks.Count(t => t.Ok) + " of " + count + " imported in " + F(res.seconds) + " s, " + Mb(total) + " MB installed; peak working set " + Mb(proc.PeakWorkingSet64) + " MB");
            UxTest.Check(res.tracks.All(t => t.testedBuild), "all " + count + " are the tested build" + (res.tracks.Any(t => !t.testedBuild) ? " (not: " + string.Join(", ", res.tracks.Where(t => !t.testedBuild).Select(t => t.shortName)) + ")" : ""));
            UxTest.Check(res.tracks.All(t => t.bytes <= UntamedImporter.EstimatedBytes(t.known)), "every track is within its disk space estimate");
            UxTest.Report(total + peakStage <= need, "the space check asks for " + Mb(need) + " MB; used: " + Mb(total) + " MB installed + at most " + Mb(peakStage) + " MB staged");
            UxTest.Check(Staging(tracks).Count == 0, "no staging folder left");
            UxTest.Check(longest > 0 && longest + 10 <= UntamedImporter.WorkPathBudget, "the longest staged path (" + longest + ": " + longestPath + ") + a temporary suffix fits WorkPathBudget " + UntamedImporter.WorkPathBudget);
            foreach (var t in res.tracks)
            {
                string d = Path.Combine(tracks, "Untamed", t.shortName);
                var lv = t.known != null ? UxCommon.Level(t.known.build) : null;
                var probs = Directory.Exists(d) ? UntamedImporter.CheckTrack(d, null, t.known != null && t.known.FreeRideOnly, t.known != null && t.known.National, UxCommon.IsSupercrossCourse(lv), UxCommon.IsWaypointTrack(lv)) : new List<string> { "not there" };
                UxTest.Check(probs.Count == 0 && UntamedImporter.ReadManifest(d) != null, t.shortName + ": installed, passes the track checks" + (probs.Count > 0 ? ": " + string.Join("; ", probs) : ""));
            }
            UxTest.Log("     library reads: " + string.Join(", ", lib.levels) + "; " + string.Join(", ", lib.roots));
            // every read must be one the importer's library check knows for the track that read it: hide each level read and ask the check of
            // that track alone (a level one national reads but the check names only for another is caught)
            var missed = new List<string>();
            foreach (var src in chosen)
                foreach (string level in Unnamed(dir, reads[src.known.shortName], new[] { src.known })) missed.Add(src.known.shortName + ": " + level);
            int pairs = reads.Values.Sum(r => r.levels.Count(l => !l.StartsWith("(absent)", StringComparison.Ordinal)) + r.roots.Count);
            UxTest.Report(missed.Count == 0, "per track, the library check of that track names every stock file its import read (" + pairs + " track and file pairs)" + (missed.Count > 0 ? "; NOT checked: " + string.Join(", ", missed) : ""));
        }
    }
}
