// Custom tracks (MODS/TRACKS): the PC community's track mods, installed by dropping each into a folder of its own in
// <client root>/Mods/Tracks/ (ReflexMods.cs) - no beta slots, no copying over the game's files.
//
// What the original needed: the community's tracks are built as the files of one of the beta slots their tools know - Beta_Track_Slot_<n>
// (a Free Ride map), Beta_Nat_Track_Slot_<n> (a National track), Beta_Sx_Track_Slot_<n> (a Supercross track): <slot>.dx9.database,
// .dx9.level, .dx9.package and .dx9.scene - and a player installed one by copying them over the slot's files in the game's Database folder,
// one track per slot (the install in this repository has no Beta_* files or table rows at all: the slots are the tools' convention). The
// game loads a level by its name only (MXGame's level config: the database <level>, the packages Shared / <level>Base, the scene file's
// own subscene directory), so a slot's files are a complete level.
//
// Here: a track is a folder at any depth under Mods/Tracks that holds a <stem>.dx9.{level,database,package,scene} set (any case; several
// stems in one folder are several tracks; a set with files missing is listed as a broken track with the reason). Its kind comes from the
// stem (Beta_Nat_Track_Slot_4: National, Beta_Sx_Track_Slot_1: Supercross, Beta_Track_Slot_1: Free Ride; an original level name's prefix
// NAT_ / SX_ / FR_ ... the same), its name from the folder ("1138-farm-14-mx" -> "Farm 14 MX"); mod.ini / mod.json (name, author,
// description, thumbnail, kind) override, like the bike mods. An archive (a zip, RAR or 7z by its first bytes, whatever its name says; or
// a .zip / .rar / .7z name) is installed by the game (TrackArchives.cs: extracted into <its folder>/<its name>/ on a worker, the archive
// kept); until then, or when it cannot be, it is listed as a note that says what is happening or what is wrong.
//
// Unlimited tracks, the install never modified: a track is bound to its stem (the level name) only for the event that rides it -
//   the core   rx_session_mount_level (core/include/rx_api.h): the session's file system sees the track's four files at
//              Database/<stem>.dx9.* (OpenReflexSimulation mounts the bound track before rx_session_event_load);
//   the client Rfx.Install.TrackRouter: the original install's Db(<stem>) answers the track's own install whose database is named
//              "modtrack:<id>>" + stem, so models, textures and materials are keyed by the mod's namespace (never cached under the slot's
//              name); the level's .scene / .level files through LevelFile. Bind() happens where the event scene takes its event
//              (ReflexEventSelect.Awake), so two Free Ride tracks that both ship as Beta_Track_Slot_1 coexist.
// Packed tracks (core/plan/RXARCHIVE.md): a .rxtrack version 5 file (an RXAR archive: an old track mod, a base or Alive track converted by
// tools/rxpack or the client) is a track like a folder: its files are "<file>.rxtrack/Database/<stem>.dx9.*" paths (RxFiles reads them), its
// dress (mod.ini, mod.json, pictures) "<file>.rxtrack/Mod/*"; the core mounts the archive itself (rx_session_mount_level takes its path). The
// gzip .rxtrack packages (RXPK, the MTX terrain tracks: ExperimentalTerrain) are told apart by their first bytes and keep their own path.
// The events: one Free Ride per track (FreeRide/<stem>/@<token>), plus a race for a National (the National type) or Supercross track
// (the Supercross type), or a WaypointRace for a track whose mod.ini says "kind = waypoint" (TrackMod.WaypointKind), made from the original's
// first event of the type (its rules, classes, durations) at no location row (-1). Every
// custom track is offline only and keeps no records (the core: map_scale.h rx_ms_custom_track).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Reflex.Port.Content
{
    public sealed class TrackMod
    {
        public string id;              // the folder relative to Mods/Tracks, '/' separators ("Farm 14"); "+<stem>" added when one folder holds several
        public string name, author = "", description = "", thumbnail;   // thumbnail: a full path or null
        /// The game an official track was converted from by one of the game's importers ("Untamed" ...), "" for a community
        /// track. Set by the scan (ImportedGameOf).
        public string importedGame = "";
        public string folder;
        /// The track files' stem, the level name the track is bound to while it is ridden ("Beta_Nat_Track_Slot_4").
        public string level;
        public bool experimentalTerrain, experimentalRacing;
        /// BASE SCALE of a custom track (mod.ini "map_scale = 75", percent, 50 .. 200): the track's own default MAP SCALE, as an Alive race
        /// level's (core/plan/MAP_SCALE.md "Base scale"). 1 without the key. The setup row's percent is relative to it.
        public float mapScaleBase = 1f;
        /// Where it is, as the menus say it: "Mods/Tracks/<id>", or "Mods/<path>" for a track found elsewhere in Mods (MODS ANYWHERE: ReflexMods.cs).
        public string Where => ReflexMods.Shown(ReflexMods.TracksName, id);
        /// A terrain package's own MAP SCALE default in percent (its metadata's defaultScale: 100 for a 1:1 import), 0 when it names none.
        public int defaultScale;
        /// A packed track (a .rxtrack version 5): folder is the archive file, its files are paths inside it (RxFiles).
        public bool packed;
        /// Where the dress files are (mod.ini's thumbnail is relative to it): the folder, or a packed track's Mod/.
        public string DressFolder => packed ? Path.Combine(folder, "Mod") : folder;
        /// The engine activity of its race ("National", "Supercross"), or "FreeRide" for a track that is only free-ridden.
        public string kind = "FreeRide";
        /// "FREE RIDE", "NATIONAL", "SUPERCROSS" ... (what the file names, or mod.ini, say the track is).
        public string kindLabel = "FREE RIDE";
        /// Why the track cannot be ridden (null: ready).
        public string problem;
        /// A loose archive: not a track, the note to extract it.
        public bool archive;
        /// The archive's file and its install (TrackArchives): null / "installing" / "failed" (a note in the browser either way).
        public string archivePath, archiveState;
        public long bytes;
        /// The track's files by lower-case file name.
        internal readonly Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.Ordinal);
        internal Rfx.Install install;
        public string Namespace => TrackMods.NamespaceMark + id + ">";
        public bool Ok => problem == null && !archive;
        public bool Races => (!experimentalTerrain || experimentalRacing) && Ok && (kind == "National" || kind == "Supercross" || kind == WaypointKind);
        /// A waypoint race (mod.ini "kind = waypoint"; the Untamed importer's waypoint tracks): raced as the original's WaypointRace activity
        /// (engine activity 6) on the track's level: the core loads the scene section "<level>WaypointRace" (its WaypointGate entities) and the
        /// race line "<level>-wp" (core build_activity_race.c rx_activity_area_name, build_activity_track.c), the original's first
        /// WaypointRace event (FR_Alpine's) lending its rules, classes and duration as for the other race kinds.
        public const string WaypointKind = "WaypointRace";
        /// The event keys' unique part: "@" + the id's letters and digits + a hash of the id ("@Farm-14.5f3a09c1").
        public string Token { get { var sb = new StringBuilder("@"); foreach (char c in id) sb.Append(char.IsLetterOrDigit(c) && c < 128 ? c : '-'); return sb + "." + TrackMods.Fnv(id).ToString("x8"); } }
        public string File(string ext) => files.TryGetValue((level + ext).ToLowerInvariant(), out var f) ? f : null;
        public string Title => string.IsNullOrEmpty(author) ? name : name + " · " + author;
    }

    public static class TrackMods
    {
        public const string NamespaceMark = "modtrack:";
        static TrackMods()
        {
            Rfx.Install.TrackRouter = Route; TrackArchives.Log = Debug.Log;
            LibraryFiles.Releasing += ReleaseUnder;   // (an importer replacing a track's files: its open package files close first)
        }

        static List<TrackMod> s_mods;
        static List<ReflexEvents.Event> s_events;
        static string s_signature;
        static readonly object s_lock = new object();
        /// Bumped by every rescan that found a change (OpenContent rebuilds its custom events).
        public static int Version { get; private set; }

        /// The scanned folder (<client root>/Mods/Tracks), null without a client root.
        public static string Folder => ReflexMods.Folder(ReflexMods.TracksName);

        /// What a rescan watches: the whole Mods folder (a track may lie anywhere in it), Mods/Tracks alone while there is no Mods folder.
        static string SignatureRoot { get { string m = ReflexMods.ModsRoot; return m != null && Directory.Exists(m) ? m : Folder; } }

        /// Every track found, broken ones and archive notes included (cached; Refresh rescans).
        public static List<TrackMod> All
        {
            get
            {
                lock (s_lock)
                {
                    if (s_mods != null) return s_mods;
                    Rfx.Install.TrackRouter = Route;
                    string folder = Folder;
                    s_archiveGen = TrackArchives.Generation;
                    try { s_mods = Scan(folder, ReflexMods.ModsRoot); SavePackageChecks(); }
                    catch (Exception e) { Debug.LogWarning("[TrackMods] scan: " + e.Message); s_mods = new List<TrackMod>(); }
                    s_signature = Signature(SignatureRoot);
                    try { Install(s_mods, folder); } catch (Exception e) { Debug.LogWarning("[TrackMods] archives: " + e.Message); }
                    s_events = null;
                    foreach (var m in s_mods)
                        Debug.Log($"[TrackMods] {m.id}: \"{m.name}\" {(m.archive ? "archive" : m.level)} {m.kindLabel}" + (m.problem != null ? " BROKEN: " + m.problem : "") + " in " + m.folder);
                    return s_mods;
                }
            }
        }
        /// Rescans when the folder changed since the last scan (a file or folder added, removed or rewritten). True when it did.
        public static bool Refresh()
        {
            lock (s_lock)
            {
                if (s_mods != null && Signature(SignatureRoot) == s_signature && TrackArchives.Generation == s_archiveGen) return false;
                s_mods = null; s_events = null; Version++;
            }
            _ = All;
            return true;
        }
        static int s_archiveGen;

        /// Closes the package files that the tracks under a folder of Mods/Tracks hold open ("Untamed/": a track ridden since the start
        /// keeps its .dx9.package open, and on Windows an open file cannot be replaced): an importer calls it before it replaces such a
        /// track (OpenShell.UntamedImport.cs). The next read of a track opens its files again.
        public static void Release(string idPrefix)
        {
            if (string.IsNullOrEmpty(idPrefix)) return;
            var mods = new List<TrackMod>();
            lock (s_lock) { if (s_mods != null) mods.AddRange(s_mods); }
            var bound = s_bound;
            if (bound != null && !mods.Contains(bound)) mods.Add(bound);
            foreach (var m in mods)
            {
                if (m.id == null || !m.id.StartsWith(idPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                lock (m.files) { m.install?.Close(); m.install = null; }
            }
        }

        /// Closes the package files of every track in or under path (a track's folder or archive, a folder of tracks) or holding path (a
        /// file of a track): LibraryFiles asks it before an importer replaces, moves or deletes them. The next read opens them again.
        static void ReleaseUnder(string path)
        {
            string key;
            try { key = Path.GetFullPath(path).TrimEnd('\\', '/'); } catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return; }
            bool Related(string folder)
            {
                if (string.IsNullOrEmpty(folder)) return false;
                string f;
                try { f = Path.GetFullPath(folder).TrimEnd('\\', '/'); } catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return false; }
                bool Under(string a, string b) => a.Length > b.Length && a.StartsWith(b, StringComparison.OrdinalIgnoreCase) && (a[b.Length] == '\\' || a[b.Length] == '/');
                return string.Equals(f, key, StringComparison.OrdinalIgnoreCase) || Under(f, key) || Under(key, f);
            }
            var mods = new List<TrackMod>();
            lock (s_lock) { if (s_mods != null) mods.AddRange(s_mods); }
            var bound = s_bound;
            if (bound != null && !mods.Contains(bound)) mods.Add(bound);
            int closed = 0;
            foreach (var m in mods)
            {
                if (!Related(m.folder)) continue;
                lock (m.files) { if (m.install != null) { m.install.Close(); m.install = null; closed++; } }
            }
            if (closed > 0) Debug.Log("[TrackMods] closed the files of " + closed + " track(s) under " + path);
        }

        /// The archives of a scan: each one's install started (TrackArchives.Ensure; once per file), its note says how it is going.
        static void Install(List<TrackMod> mods, string root)
        {
            foreach (var m in mods)
            {
                if (!m.archive || m.archivePath == null) continue;
                var job = TrackArchives.Ensure(m.archivePath, root);
                string file = Path.GetFileName(m.archivePath), kind = TrackArchives.Name(job.kind);
                if (job.state == "installing") { m.archiveState = "installing"; m.kindLabel = "INSTALLING"; m.problem = "installing " + file + (job.kind != TrackArchives.Kind.None ? " (a " + kind + " archive)" : "") + ": the game is extracting it into a folder of its own - it is listed here in a moment"; }
                else if (job.state == "failed") { m.archiveState = "failed"; m.kindLabel = "CANNOT INSTALL"; m.problem = job.error; }
                // done: the next scan lists the track (the folder it made) and leaves the archive out
            }
        }

        public static TrackMod Find(string id) => string.IsNullOrEmpty(id) ? null : All.FirstOrDefault(m => m.id == id);

        // ------------------------------------------------------------------------------------------------ binding

        static TrackMod s_bound;
        /// The track the current event rides (null: an original event).
        public static TrackMod Bound => s_bound;
        /// The event scene's event (ReflexEventSelect.Awake): its track bound to its level name, or none.
        public static void Bind(TrackMod m)
        {
            if (m != null && !m.Ok) m = null;
            Reflex.Port.RxCore.RxCustomTrack.Set(m?.level, m?.folder);   // (the core's mount: OpenReflexSimulation)
            if (m == s_bound) return;
            s_bound = m;
            Rfx.Install.TrackRouter = Route;
            Debug.Log(m != null ? $"[TrackMods] {m.level} is \"{m.name}\" ({m.folder}) for this event" : "[TrackMods] no custom track bound");
        }

        /// Rfx.Install.TrackRouter: a namespaced name to its track; the bound track's plain level name to it.
        static (Rfx.Install, string) Route(string db)
        {
            if (string.IsNullOrEmpty(db)) return (null, null);
            if (db.StartsWith(NamespaceMark, StringComparison.Ordinal))
            {
                int e = db.LastIndexOf('>');
                if (e <= NamespaceMark.Length) return (null, null);
                string id = db.Substring(NamespaceMark.Length, e - NamespaceMark.Length);
                var m = s_bound != null && s_bound.id == id ? s_bound : (s_mods ?? new List<TrackMod>()).FirstOrDefault(x => x.id == id && x.Ok);
                return m == null ? (null, null) : (InstallOf(m), db);
            }
            var b = s_bound;
            return b != null && !b.experimentalTerrain && string.Equals(db, b.level, StringComparison.OrdinalIgnoreCase) ? (InstallOf(b), b.Namespace + b.level) : (null, null);
        }
        /// A track's namespaced level name ("modtrack:<id>>" + stem) to the track (bound or not; null when no usable track has that id) and the stem.
        static (TrackMod mod, string stem) Namespaced(string name)
        {
            int e = name.LastIndexOf('>');
            if (e <= NamespaceMark.Length) return (null, null);
            string id = name.Substring(NamespaceMark.Length, e - NamespaceMark.Length);
            var m = s_bound != null && s_bound.id == id ? s_bound : (s_mods ?? new List<TrackMod>()).FirstOrDefault(x => x.id == id && x.Ok);
            return (m, name.Substring(e + 1));
        }

        /// A track's level read without binding it (its namespaced name: Rfx.Install.Db and LevelFile answer it from the track's own files, the
        /// global binding of the event, TrackMods.Bound / the core's mount, untouched): the front end's menu world (OpenFrontEnd/OpenMenuWorld).
        public static string NamespacedLevel(TrackMod m) => m == null ? null : m.Namespace + m.level;

        static Rfx.Install InstallOf(TrackMod m)
        {
            lock (m.files) return m.install ??= new Rfx.Install(m.packed ? Path.Combine(m.folder, "Database") : m.folder, m.Namespace, m.files);
        }

        /// A level's file (ext ".dx9.scene", ".dx9.level"): the bound track's own when level is its level name, a track's own when level is
        /// its namespaced name ("modtrack:<id>>" + stem: read without binding it, as the front end's menu world reads the Untamed Loading
        /// Compound, OpenFrontEnd/OpenMenuWorld), else the install's.
        public static string LevelFile(string level, string ext)
        {
            if (level != null && level.StartsWith(NamespaceMark, StringComparison.Ordinal))
            {
                var (m, stem) = Namespaced(level);
                if (m != null) return m.File(ext) ?? Path.Combine(m.folder, stem + ext);
            }
            var b = s_bound;
            if (b != null && !b.experimentalTerrain && string.Equals(level, b.level, StringComparison.OrdinalIgnoreCase)) return b.File(ext) ?? Path.Combine(b.folder, level + ext);
            return Path.Combine(ReflexInstall.Packages.dir, level + ext);
        }

        /// The level name as the client's per-level rules read it (the prefix: "SX_" a stadium, "NAT_" the Nationals' audio ...): a bound
        /// custom track's level gets its kind's prefix ("Beta_Sx_Track_Slot_1" -> "SX_Beta_Sx_Track_Slot_1"); any other name as it is.
        public static string Style(string level)
        {
            var imported=UnleashedLevels.Bound;
            if(imported?.level==level)
                return (Reflex.Port.Content.UnleashedImport.UnTrackId.IsSupercross(imported.source_id)||imported.environment_mode=="indoor"||imported.environment_mode=="stadium_night"?"SX_":"NAT_")+level;
            var b = s_bound;
            if (b == null || level == null || !string.Equals(level, b.level, StringComparison.OrdinalIgnoreCase)) return level;
            switch (b.kind)
            {
                case "National": return "NAT_" + level;
                case "Supercross": return "SX_" + level;
                case "Terracross": return "TRX_" + level;
                case "Powercross": return "PX_" + level;
                case "Freestyle": return "FMX_" + level;
                default: return "FR_" + level;
            }
        }

        // ------------------------------------------------------------------------------------------------ the events

        /// The custom tracks' events: a Free Ride per track that can be ridden, a race for a National / Supercross track (cached per scan).
        public static IReadOnlyList<ReflexEvents.Event> Events
        {
            get
            {
                var mods = All;
                lock (s_lock) if (s_events != null) return s_events;
                var list = new List<ReflexEvents.Event>();
                IReadOnlyList<ReflexEvents.Event> all;
                try { all = ReflexEvents.All; } catch (Exception e) { Debug.LogWarning("[TrackMods] events: " + e.Message); all = new List<ReflexEvents.Event>(); }
                int freeRideType = all.FirstOrDefault(e => e.spec.type == "FreeRide" && e.eventTypeLocationId >= 0)?.spec.typeId ?? 9;
                int order = 0;
                foreach (var m in mods)
                {
                    order++;
                    if (m.archive) continue;
                    list.Add(Make(m, "FreeRide", "Free Ride", freeRideType, null, order));
                    if (!m.Races) continue;
                    var template = all.FirstOrDefault(e => e.spec.type == m.kind && e.freeRideOf == null && !e.Dlc && e.vehicleClasses.Length > 0);
                    if (template != null) list.Add(Make(m, m.kind, template.typeName, template.spec.typeId, template, order));
                }
                lock (s_lock) return s_events ??= list;
            }
        }
        static ReflexEvents.Event Make(TrackMod m, string activity, string typeName, int typeId, ReflexEvents.Event template, int order)
        {
            int engine = ReflexEvents.ActivityIndex(activity);
            var e = new ReflexEvents.Event
            {
                key = activity + "/" + m.level + "/" + m.Token, typeName = typeName, location = m.level, locationLocId = -1,
                eventTypeLocationId = -1, storeProductId = -1, sort = 20000 + order, tables = "ModsTracks", trackMod = m,
                sceneSection = ReflexEvents.SceneSection(engine, m.level, 0),
                spec = new ReflexWorldFiles.EventSpec
                {
                    type = activity, location = m.level, durationType = template?.spec.durationType ?? "", typeId = typeId,
                    locationId = -1, trackId = 0, vehicleClass = template?.spec.vehicleClass ?? -1, riders = 1, ai = 0,
                    duration = template?.spec.duration ?? 0, activity = engine,
                },
            };
            if (template != null) { e.vehicleClasses = template.vehicleClasses; e.atv = template.Atv; }
            return e;
        }
        /// A custom track's event by key (ReflexEvents.Find), null when there is none (or its track is broken / gone).
        public static ReflexEvents.Event FindEvent(string key)
        {
            if (string.IsNullOrEmpty(key) || key.IndexOf("/@", StringComparison.Ordinal) < 0) return null;
            return Events.FirstOrDefault(e => string.Equals(e.key, key, StringComparison.OrdinalIgnoreCase));
        }

        // ------------------------------------------------------------------------------------------------ the scan

        const int MaxDepth = 10;
        const string DbExt = ".dx9.database", LevelExt = ".dx9.level", PkgExt = ".dx9.package", SceneExt = ".dx9.scene";
        static readonly string[] Parts = { LevelExt, DbExt, PkgExt, SceneExt };
        static readonly string[] Archives = TrackArchives.Extensions;
        static readonly string[] ThumbNames = { "thumbnail", "preview", "thumb", "screenshot", "cover", "image" };

        /// What the walk sees of a folder (names, sizes and write times of its files and folders, at any depth): a rescan only when it changes.
        static string Signature(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return "";
            var sb = new StringBuilder();
            void Walk(string dir, int depth)
            {
                try
                {
                    foreach (var f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
                    { var i = new FileInfo(f); sb.Append(f).Append('|').Append(i.Length).Append('|').Append(i.LastWriteTimeUtc.Ticks).Append('\n'); }
                    if (depth < MaxDepth) foreach (var d in Directory.GetDirectories(dir).OrderBy(x => x, StringComparer.Ordinal)) if (!ReflexMods.IsJunk(Path.GetFileName(d))) { sb.Append(d).Append('/').Append('\n'); Walk(d, depth + 1); }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            Walk(root, 0);
            return sb.ToString();
        }

        /// The tracks under root (pure file system, no Unity): every folder's <stem>.dx9.* sets (any depth, junk ignored), ordered by name;
        /// loose archives as notes.
        /// modsRoot (MODS ANYWHERE, ReflexMods.cs): the Mods folder; the rest of it is searched too, for .rxtrack files and for the folders
        /// that hold a <stem>.dx9.level (ids "../<path from Mods>"). Archives are installed in Mods/Tracks only.
        public static List<TrackMod> Scan(string root, string modsRoot = null)
        {
            var mods = new List<TrackMod>();
            bool home = !string.IsNullOrEmpty(root) && Directory.Exists(root), rest = !string.IsNullOrEmpty(modsRoot) && Directory.Exists(modsRoot) && !ReflexMods.SameFolder(modsRoot, root);
            if (!home && !rest) return mods;
            void Walk(string dir, int depth)
            {
                string[] files, dirs;
                try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }
                mods.AddRange(Probe(root, dir, files));
                if (depth >= MaxDepth) return;
                foreach (var d in dirs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) if (!ReflexMods.IsJunk(Path.GetFileName(d))) Walk(d, depth + 1);
            }
            if (home) Walk(root, 0);
            void WalkRest(string dir, int depth)
            {
                if (ReflexMods.SameFolder(dir, root)) return;   // (Mods/Tracks: walked above)
                string[] files, dirs;
                try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }
                mods.AddRange(Probe(root, dir, files, modsRoot));
                if (depth >= MaxDepth) return;
                foreach (var d in dirs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) if (!ReflexMods.IsJunk(Path.GetFileName(d))) WalkRest(d, depth + 1);
            }
            if (rest) WalkRest(modsRoot, 0);
            // two tracks of the same name: the parent folder (or the stem) tells them apart
            foreach (var g in mods.GroupBy(m => m.name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var m in g)
                {
                    int s = m.id.LastIndexOf('/'); string parent = s > 0 ? m.id.Substring(0, s) : null;
                    if (parent != null && parent.StartsWith(ReflexMods.OutsideMark, StringComparison.Ordinal)) parent = parent.Substring(ReflexMods.OutsideMark.Length);
                    else if (parent == "..") parent = ReflexMods.ModsName;
                    m.name += " (" + (parent ?? (m.archive ? "archive" : m.level)) + ")";
                }
            mods.Sort((a, b) => a.archive != b.archive ? (a.archive ? 1 : -1) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return mods;
        }

        /// The tracks of one folder.
        /// outside (MODS ANYWHERE): the Mods folder when dir is not under Mods/Tracks; then only what is a track by its files counts (a
        /// .rxtrack, a stem with its .dx9.level: a bike mod's or a kit pack's databases are not a broken track) and no archive is listed.
        static IEnumerable<TrackMod> Probe(string root, string dir, string[] paths, string outside = null)
        {
            var byLower = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in paths) { string n = Path.GetFileName(f); if (!ReflexMods.IsJunk(n)) byLower[n.ToLowerInvariant()] = f; }
            bool top = outside == null && string.Equals(Path.GetFullPath(dir).TrimEnd('/', '\\'), Path.GetFullPath(root).TrimEnd('/', '\\'), StringComparison.Ordinal);   // (files right in Mods/Tracks)
            bool loose = top || outside != null && ReflexMods.SameFolder(dir, outside);   // (or right in Mods: named by the file, not by a folder)
            string rel = outside != null ? ReflexMods.OutsideId(outside, dir) : top ? "" : ReflexMods.RelativeId(root, dir) ?? Path.GetFileName(dir);
            string pre = top ? "" : rel + "/";
            foreach (var package in byLower.Where(kv => kv.Key.EndsWith(".rxtrack", StringComparison.Ordinal)))
            {
                if (RxFiles.IsArchive(package.Value)) { foreach (var p in ProbePacked(rel, top, package.Value)) yield return p; continue; }
                var m = new TrackMod
                {
                    id = pre + Path.GetFileNameWithoutExtension(package.Value),
                    folder = package.Value, level = "NAT_Concord", name = Path.GetFileNameWithoutExtension(package.Value),
                    kind = "National", kindLabel = "NATIONAL · EXPERIMENTAL", experimentalTerrain = true,
                };
                // its own picture beside the package: one named as the package; in a folder of its own (the folder's only track), any the
                // folder tracks' rules take (preview.png ...). Without one the game draws it (TrackPictures.cs).
                string own = Path.GetFileNameWithoutExtension(package.Value).ToLowerInvariant();
                bool alone = !loose && byLower.Keys.Count(k => k.EndsWith(".rxtrack", StringComparison.Ordinal)) == 1 && !byLower.Keys.Any(k => k.EndsWith(LevelExt, StringComparison.Ordinal));
                m.thumbnail = alone ? Thumbnail(byLower, own) : byLower.Where(kv => IsImage(kv.Key) && Path.GetFileNameWithoutExtension(kv.Key) == own).Select(kv => kv.Value).FirstOrDefault();
                try
                {
                    var info = ExperimentalTerrain.Info(m.folder);
                    CheckPackage(m.folder);
                    m.kind = info.kind == "Supercross" ? "Supercross" : "National";
                    m.kindLabel = m.kind.ToUpperInvariant()+" · EXPERIMENTAL";
                    m.experimentalRacing = info.raceVersion == 1; m.name = info.name; m.bytes = new FileInfo(m.folder).Length;
                    m.defaultScale = info.defaultScale >= 50 && info.defaultScale <= 200 ? info.defaultScale : 0;
                }
                catch (Exception e) { m.problem = e.Message; }
                yield return m;
            }
            // the stems of the folder's track files ("beta_track_slot_1" -> its spelling on disk)
            var stems = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in byLower)
                foreach (var ext in Parts)
                    if (kv.Key.EndsWith(ext, StringComparison.Ordinal) && kv.Key.Length > ext.Length)
                    {
                        string disk = Path.GetFileName(kv.Value);
                        string stem = disk.Substring(0, disk.Length - ext.Length);
                        if (!stems.ContainsKey(stem.ToLowerInvariant()) || kv.Key.EndsWith(LevelExt, StringComparison.Ordinal)) stems[stem.ToLowerInvariant()] = stem;
                    }
            // a track is a stem with its .dx9.level or .dx9.scene (one of them missing: a broken track). Databases and packages alone are
            // another kind of mod (a bike mod, a kit pack: MODS ANYWHERE), wherever they lie; outside Mods/Tracks only a .dx9.level counts.
            foreach (var k in stems.Keys.Where(k => !byLower.ContainsKey(k + LevelExt) && (outside != null || !byLower.ContainsKey(k + SceneExt))).ToList()) stems.Remove(k);
            foreach (var stem in stems.Values)
            {
                string folderName = loose ? null : Path.GetFileName(dir.TrimEnd('/', '\\'));
                var m = new TrackMod
                {
                    id = loose ? pre + stem : rel + (stems.Count > 1 ? "+" + stem : ""), folder = dir, level = stem,
                    name = folderName != null ? Pretty(folderName) + (stems.Count > 1 ? " (" + Pretty(stem) + ")" : "") : Pretty(stem),
                };
                foreach (var kv in byLower) if (kv.Key.StartsWith(stem.ToLowerInvariant() + ".", StringComparison.Ordinal)) m.files[kv.Key] = kv.Value;
                foreach (var kv in byLower) if (kv.Key == "mod.ini" || kv.Key == "mod.json" || IsImage(kv.Key)) m.files[kv.Key] = kv.Value;
                (m.kind, m.kindLabel) = KindOf(stem);
                ReadInfo(m, byLower);
                m.thumbnail ??= Thumbnail(byLower, stem);
                m.problem = Check(m);
                try { foreach (var ext in Parts) { var f = m.File(ext); if (f != null) m.bytes += new FileInfo(f).Length; } } catch (Exception) { }
                yield return m;
            }
            if (outside != null) yield break;
            foreach (var kv in byLower)
            {
                // an archive by its first bytes (a RAR named .zip is a RAR) or by its name; one already installed (TrackArchives' marker in
                // the folder it made) is not listed again
                string ext = Path.GetExtension(kv.Key);
                bool part = Parts.Any(p => kv.Key.EndsWith(p, StringComparison.Ordinal)) || IsImage(kv.Key) || kv.Key == "mod.ini" || kv.Key == "mod.json" || ext == ".txt";
                var kind = part ? TrackArchives.Kind.None : TrackArchives.Sniff(kv.Value);
                if (kind == TrackArchives.Kind.None && !Archives.Contains(ext)) continue;
                if (kind == TrackArchives.Kind.RxMod || ext == ".rxmod") continue;   // (a .rxmod is never a track: BikeMods / KitPacks / RxGear read it wherever it lies)
                if (TrackArchives.InstalledFolder(kv.Value) != null) continue;
                string file = Path.GetFileName(kv.Value), stem = TrackArchives.SafeName(Path.GetFileNameWithoutExtension(file));
                yield return new TrackMod
                {
                    id = (top ? "" : rel + "/") + file, folder = dir, level = "", archive = true, archivePath = kv.Value, name = Pretty(Path.GetFileNameWithoutExtension(file)),
                    kindLabel = "ARCHIVE", problem = $"{file} is {(kind == TrackArchives.Kind.None ? "named as an archive" : "a " + TrackArchives.Name(kind) + " archive")}: the game extracts it into Mods/Tracks/{(top ? "" : rel + "/")}{stem}/ when it lists the tracks",
                };
            }
        }

        /// The tracks of a .rxtrack version 5 (one per <stem>.dx9.level inside it; normally one).
        static IEnumerable<TrackMod> ProbePacked(string rel, bool top, string file)
        {
            string fileStem = Path.GetFileNameWithoutExtension(file);
            string[] paths = RxFiles.PathsOf(file);
            if (paths.Length == 0)
            {
                yield return new TrackMod { id = (top ? "" : rel + "/") + fileStem, folder = file, level = "", packed = true, name = Pretty(fileStem), kindLabel = "PACKED TRACK",
                                            problem = Path.GetFileName(file) + " does not read (" + (RxNativeOk() ? "a damaged archive" : "the core library is not available") + ")" };
                yield break;
            }
            var byLower = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string p in paths)
            {
                string name = p.Substring(p.LastIndexOf('/') + 1);
                if (p.StartsWith("Database/", StringComparison.OrdinalIgnoreCase) && p.IndexOf('/', 9) < 0 || p.StartsWith("Mod/", StringComparison.OrdinalIgnoreCase) && p.IndexOf('/', 4) < 0)
                    byLower[name.ToLowerInvariant()] = Path.Combine(file, p.Replace('/', Path.DirectorySeparatorChar));
            }
            string meta = RxFiles.MetaOf(file);
            var stems = byLower.Keys.Where(k => k.EndsWith(LevelExt, StringComparison.Ordinal)).Select(k => Path.GetFileName(byLower[k])).Select(n => n.Substring(0, n.Length - LevelExt.Length)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string stem in stems)
            {
                var m = new TrackMod
                {
                    id = (top ? "" : rel + "/") + fileStem + (stems.Count > 1 ? "+" + stem : ""), folder = file, level = stem, packed = true,
                    name = Pretty(fileStem) + (stems.Count > 1 ? " (" + Pretty(stem) + ")" : ""),
                };
                foreach (var kv in byLower) if (kv.Key.StartsWith(stem.ToLowerInvariant() + ".", StringComparison.Ordinal) || kv.Key == "mod.ini" || kv.Key == "mod.json" || IsImage(kv.Key)) m.files[kv.Key] = kv.Value;
                string metaName = JsonString(meta, "name");
                if (!string.IsNullOrWhiteSpace(metaName) && !string.Equals(metaName, stem, StringComparison.Ordinal)) m.name = metaName.Trim();
                (m.kind, m.kindLabel) = KindOf(stem);
                ReadInfo(m, byLower);
                m.thumbnail ??= Thumbnail(byLower, stem);
                m.problem = Check(m);
                foreach (var ext in Parts) { var f = m.File(ext); if (f != null) m.bytes += Math.Max(0, RxFiles.Length(f)); }
                yield return m;
            }
        }
        static bool RxNativeOk() { try { return Reflex.Port.RxCore.RxArchiveNative.Available; } catch (Exception) { return false; } }
        /// A top-level string member of a JSON document ("name"), or null (the archive metadata written by tools/rxpack and ReflexDataPack).
        internal static string JsonString(string json, string member)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var mt = System.Text.RegularExpressions.Regex.Match(json, "\"" + System.Text.RegularExpressions.Regex.Escape(member) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!mt.Success) return null;
            try { return System.Text.RegularExpressions.Regex.Unescape(mt.Groups[1].Value); } catch (ArgumentException) { return mt.Groups[1].Value; }
        }

        static bool IsImage(string lower) => lower.EndsWith(".png", StringComparison.Ordinal) || lower.EndsWith(".jpg", StringComparison.Ordinal) || lower.EndsWith(".jpeg", StringComparison.Ordinal);

        /// A picture of the folder named like a thumbnail (preview.png, <stem>.jpg ...), else the folder's only picture.
        // ---- a terrain package's check, kept between starts ----
        // Reading a package to its end (ExperimentalTerrain.Read: 16 MB of heights and every section behind them, gunzipped) proves it is
        // whole, and takes about half a second: with dozens of packages the scan held the start for half a minute. A package is read once;
        // the answer (fine, or what is wrong) is kept by its path, size and time in <save folder>/track-packages.txt and asked again only
        // when the file changes. A run that writes no save (batch mode without a save folder of its own) keeps it for the run only.
        static Dictionary<string, string> s_packageChecks; static bool s_packageChecksDirty;
        static string PackageChecksFile { get { try { return Path.Combine(Reflex.Port.Options.ReflexSave.Folder, "track-packages.txt"); } catch (Exception) { return null; } } }
        static void CheckPackage(string path)
        {
            var f = new FileInfo(path);
            string key = f.Length + "|" + f.LastWriteTimeUtc.Ticks + "|" + path;
            if (s_packageChecks == null)
            {
                s_packageChecks = new Dictionary<string, string>(StringComparer.Ordinal);
                try
                {
                    string file = PackageChecksFile;
                    if (file != null && File.Exists(file))
                        foreach (var line in File.ReadAllLines(file))
                        { int tab = line.IndexOf('\t'); if (tab > 0) s_packageChecks[line.Substring(0, tab)] = line.Substring(tab + 1); }
                }
                catch (Exception e) { Debug.LogWarning("[TrackMods] the package checks do not read (" + e.Message + "): every package is read again"); }
            }
            if (!s_packageChecks.TryGetValue(key, out string problem))
            {
                try { ExperimentalTerrain.Read(path); problem = ""; }
                catch (Exception e) { problem = e.Message.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); if (problem.Length == 0) problem = "the package does not read"; }
                s_packageChecks[key] = problem; s_packageChecksDirty = true;
            }
            if (problem.Length > 0) throw new InvalidDataException(problem);
        }
        /// Writes the checks a scan added (only those of files that still exist: a removed package's line goes).
        static void SavePackageChecks()
        {
            if (!s_packageChecksDirty || s_packageChecks == null) return;
            s_packageChecksDirty = false;
            try
            {
                if (Reflex.Port.Options.ReflexSave.Sandboxed) return;
                string file = PackageChecksFile; if (file == null) return;
                var sb = new StringBuilder();
                foreach (var kv in s_packageChecks.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    int a = kv.Key.IndexOf('|'), b = a < 0 ? -1 : kv.Key.IndexOf('|', a + 1);
                    if (b < 0 || !File.Exists(kv.Key.Substring(b + 1))) continue;
                    sb.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, sb.ToString());
            }
            catch (Exception e) { Debug.LogWarning("[TrackMods] the package checks were not kept (" + e.Message + ")"); }
        }

        static string Thumbnail(Dictionary<string, string> byLower, string stem)
        {
            var images = byLower.Where(kv => IsImage(kv.Key)).ToList();
            foreach (var n in ThumbNames.Prepend(stem.ToLowerInvariant()))
                foreach (var kv in images) if (Path.GetFileNameWithoutExtension(kv.Key) == n) return kv.Value;
            return images.Count == 1 ? images[0].Value : null;
        }

        /// Why a track cannot be ridden (null: it can): a file of its set missing, a level name the core cannot take, a database or a scene
        /// that does not read.
        static string Check(TrackMod m)
        {
            var missing = Parts.Where(e => m.File(e) == null).Select(e => m.level + e).ToList();
            if (missing.Count > 0) return "missing " + string.Join(", ", missing);
            if (m.level.Length > 60 || m.level.Any(c => c > 126 || c < 32 || c == '/' || c == '\\' || c == ':' || c == '%'))
                return "the file name " + m.level + " cannot be a level name (plain letters, digits and _ only, at most 60)";
            try
            {
                var db = Rfx.Bxml(RxFiles.ReadAllBytes(m.File(DbExt)));
                if (!db.All().Any(n => n.tag == "Package")) return m.level + ".dx9.database lists no package";
                var sections = ReflexScene.SectionNames(RxFiles.ReadAllBytes(m.File(SceneExt)));
                if (!sections.Any(s => s.EndsWith("Base", StringComparison.Ordinal))) return m.level + ".dx9.scene has no Base section";
                if (RxFiles.Length(m.File(PkgExt)) <= 0) return m.level + ".dx9.package is empty";
            }
            catch (Exception e) { return "the track's files do not read (" + e.Message + ")"; }
            return null;
        }

        /// The kind of a track's stem: the community's slots (Beta_Track_Slot_N, Beta_Nat_Track_Slot_N, Beta_Sx_Track_Slot_N; any other
        /// Beta_<kind>_Track_Slot_N by its kind), an original level name's prefix (NAT_, SX_, FR_ ...), else a Free Ride map.
        public static (string kind, string label) KindOf(string stem)
        {
            string token = null;
            var beta = Regex.Match(stem ?? "", @"^Beta_(?:([A-Za-z]+)_)?Track_Slot_?\d*$", RegexOptions.IgnoreCase);
            if (beta.Success) token = beta.Groups[1].Success ? beta.Groups[1].Value : "";
            else { int us = (stem ?? "").IndexOf('_'); token = us > 0 ? stem.Substring(0, us) : null; }
            switch ((token ?? "-").ToLowerInvariant())
            {
                case "": case "fr": return ("FreeRide", "FREE RIDE");
                case "nat": case "mx": return ("National", "NATIONAL");
                case "sx": return ("Supercross", "SUPERCROSS");
                // free-ridden only (the race types below are not verified on custom tracks): named for the menus
                case "trx": case "tx": return ("FreeRide", "TERRACROSS  ·  FREE RIDE");
                case "px": return ("FreeRide", "POWERCROSS  ·  FREE RIDE");
                case "fmx": case "fs": return ("FreeRide", "FREESTYLE  ·  FREE RIDE");
                default: return ("FreeRide", beta.Success ? token.ToUpperInvariant() + "  ·  FREE RIDE" : "FREE RIDE");
            }
        }

        /// "1138-farm-14-mx" -> "Farm 14 MX", "redbull_straight_rhythm" -> "Redbull Straight Rhythm", "Beta_Track_Slot_1" -> "Beta Track Slot 1".
        public static string Pretty(string raw)
        {
            string s = (raw ?? "").Trim();
            var lead = Regex.Match(s, @"^\d+\s*[-_. ]+\s*(?=\S)");
            if (lead.Success && lead.Length < s.Length) s = s.Substring(lead.Length);
            s = Regex.Replace(s, @"[_\-.]+", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            if (s.Length == 0) return raw ?? "";
            var words = s.Split(' ').Select(w =>
            {
                string u = w.ToUpperInvariant();
                if (Upper.Contains(u)) return u;
                if (w.Any(char.IsUpper) && w.Any(char.IsLower)) return w;   // already cased ("RedBull", "McGrath")
                return w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant();
            });
            return string.Join(" ", words);
        }
        static readonly HashSet<string> Upper = new HashSet<string>(StringComparer.Ordinal) { "MX", "SX", "FMX", "ATV", "UTV", "TRX", "PX", "AMA", "GP", "MXGP", "FR", "II", "III", "IV", "USA", "UK" };

        [Serializable] sealed class Info { public string name, author, description, thumbnail, kind; }

        /// The manifest an importer writes into a track's folder, and the game it names (the same as its author's, "OPEN REFLEX <game>
        /// import"). Only these names count: any other "*-import.json" is a community track's own file.
        static readonly (string manifest, string game)[] ImporterManifests = { ("untamed-import.json", "Untamed") };
        /// The game of an importer's manifest file name (any case), "" for any other file.
        static string ImporterManifestGame(string fileName)
        {
            foreach (var (manifest, game) in ImporterManifests) if (string.Equals(fileName, manifest, StringComparison.OrdinalIgnoreCase)) return game;
            return "";
        }
        static readonly System.Text.RegularExpressions.Regex importerAuthorRx = new System.Text.RegularExpressions.Regex("^OPEN REFLEX (.{1,40}?) import$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        /// The game named by the author the game's importers write into an imported track's mod.ini ("OPEN REFLEX Untamed import": "Untamed"), "" for any other author.
        static string ImportedGame(string author)
        {
            var m = importerAuthorRx.Match((author ?? "").Trim());
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
        static string ImportedGameOf(TrackMod m, Dictionary<string, string> files)
        {
            string game = ImportedGame(m.author);
            if (game.Length > 0) return game;
            foreach (var k in files.Keys) { game = ImporterManifestGame(k); if (game.Length > 0) return game; }
            return "";
        }

        /// mod.ini (key = value; ';' / '#' comments) or mod.json ({"name": ..}) of the track's folder.
        static void ReadInfo(TrackMod m, Dictionary<string, string> files)
        {
            string name = null, author = null, description = null, thumb = null, kind = null;
            try
            {
                if (files.TryGetValue("mod.ini", out var ini))
                {
                    var kv = BikeMods.ParseIni(RxFiles.ReadAllText(ini));
                    kv.TryGetValue("name", out name); kv.TryGetValue("author", out author); kv.TryGetValue("description", out description);
                    kv.TryGetValue("thumbnail", out thumb); kv.TryGetValue("kind", out kind);
                    if (kv.TryGetValue("map_scale", out string ms) && float.TryParse((ms ?? "").Trim().TrimEnd('%').Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pct)
                        && pct >= 50f && pct <= 200f) m.mapScaleBase = pct / 100f;
                }
                else if (files.TryGetValue("mod.json", out var json))
                {
                    var info = JsonUtility.FromJson<Info>(RxFiles.ReadAllText(json));
                    if (info != null) { name = info.name; author = info.author; description = info.description; thumb = info.thumbnail; kind = info.kind; }
                }
            }
            catch (Exception e) { Debug.LogWarning("[TrackMods] " + m.folder + " info: " + e.Message); }
            if (!string.IsNullOrWhiteSpace(name)) m.name = name.Trim();
            if (!string.IsNullOrWhiteSpace(author)) m.author = author.Trim();
            m.importedGame = ImportedGameOf(m, files);
            if (!string.IsNullOrWhiteSpace(description)) m.description = description.Trim();
            if (!string.IsNullOrWhiteSpace(thumb))
            {
                string p = Path.Combine(m.DressFolder, thumb.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
                if (RxFiles.Exists(p)) m.thumbnail = p;
            }
            if (!string.IsNullOrWhiteSpace(kind))
                switch (kind.Trim().ToLowerInvariant().Replace(" ", ""))
                {
                    case "national": case "nat": case "mx": case "motocross": m.kind = "National"; m.kindLabel = "NATIONAL"; break;
                    case "supercross": case "sx": m.kind = "Supercross"; m.kindLabel = "SUPERCROSS"; break;
                    case "freeride": case "fr": m.kind = "FreeRide"; m.kindLabel = "FREE RIDE"; break;
                    case "waypoint": case "waypointrace": case "wp": m.kind = TrackMod.WaypointKind; m.kindLabel = "WAYPOINT RACE"; break;
                }
            ApplyUntamedNationalBase(m);
        }

        /// THE NATIONALS' SCALE (UxCommon.NationalMapScalePercent, 2026-12-10): an MX vs ATV Untamed national track in its import folder
        /// (Mods/Tracks/Untamed/<short>, or a hand-installed <short>-v<n>; kind National; short one of the 12 nationals) has a BASE SCALE of
        /// 85 %, whatever its mod.ini says (the copies imported before the poll have no map_scale key, and their files, so their hashes and
        /// boards, are the same). The free ride worlds, supermoto, opencross, oval and waypoint tracks have other short names and keep theirs.
        /// THE OPENCROSS LABEL (2026-12-14): an Untamed opencross course (kittery-opx, lakewood-opx1 ...) races on a national slot (mod.ini
        /// kind national, unchanged: its files, hashes and boards stay), but it is Untamed's open, every-vehicle race, so it is labelled as
        /// Reflex's own every-vehicle race, OMNICROSS, instead of NATIONAL (OpenContent.CustomEvent names its race event the same).
        internal static void ApplyUntamedNationalBase(TrackMod m)
        {
            if (m?.id == null || m.kind != "National") return;
            string prefix = Reflex.Port.Content.UntamedImport.UntamedImporter.TracksSubfolder + "/";
            if (!m.id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
            string folder = m.id.Substring(prefix.Length);
            if (folder.IndexOf('/') >= 0 || folder.IndexOf('+') >= 0) return;
            var v = System.Text.RegularExpressions.Regex.Match(folder, @"^(.+)-v\d+$");
            string shortName = (v.Success ? v.Groups[1].Value : folder).ToLowerInvariant();
            if (Reflex.Port.Content.UntamedImport.UxCommon.IsNationalShortName(shortName))
                m.mapScaleBase = Reflex.Port.Content.UntamedImport.UxCommon.NationalMapScalePercent / 100f;
            else if (Reflex.Port.Content.UntamedImport.UxCommon.IsOpencrossShortName(shortName))
                m.kindLabel = OmnicrossLabel;
        }
        /// The label (TrackMod.kindLabel, the race event's type name) of an Untamed opencross course: see ApplyUntamedNationalBase.
        public const string OmnicrossLabel = "OMNICROSS";

        internal static uint Fnv(string s) { uint h = 2166136261; foreach (char c in s ?? "") { h ^= c; h *= 16777619; } return h; }

        // ------------------------------------------------------------------------------------------------ the thumbnails

        static readonly Dictionary<string, Texture2D> s_thumbs = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        /// The track's thumbnail picture (loaded once; null when it has none or it does not read). Main thread.
        public static Texture2D Thumbnail(TrackMod m)
        {
            if (m?.thumbnail == null) return null;
            if (s_thumbs.TryGetValue(m.thumbnail, out var t)) return t;
            t = null;
            try
            {
                // (w-joincrash) a mod's picture is anyone's file: at most 32 MB read, and a picture of at most 8192 x 8192 kept
                long size = RxFiles.Length(m.thumbnail);
                if (size <= 0 || size > 32L << 20) { Debug.LogWarning("[TrackMods] thumbnail " + m.thumbnail + ": " + size + " bytes, not read"); return s_thumbs[m.thumbnail] = null; }
                var bytes = RxFiles.ReadAllBytes(m.thumbnail);
                t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "ou_trackmod " + m.id, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4, hideFlags = HideFlags.DontSave };
                if (!t.LoadImage(bytes, false)) { UnityEngine.Object.Destroy(t); t = null; }
                else if (t.width > 8192 || t.height > 8192) { Debug.LogWarning($"[TrackMods] thumbnail {m.thumbnail}: {t.width} x {t.height}, too large"); UnityEngine.Object.Destroy(t); t = null; }
            }
            catch (Exception e) { Debug.LogWarning("[TrackMods] thumbnail " + m.thumbnail + ": " + e.Message); t = null; }
            return s_thumbs[m.thumbnail] = t;
        }

        /// Opens Mods/Tracks in the desktop's file browser (made first when missing).
        public static void OpenFolder()
        {
            string f = Folder; if (f == null) return;
            try { ReflexMods.EnsureLayout(); Directory.CreateDirectory(f); } catch (Exception e) { Debug.LogWarning("[TrackMods] " + f + ": " + e.Message); }
            Application.OpenURL(new Uri(f.EndsWith(Path.DirectorySeparatorChar.ToString()) ? f : f + Path.DirectorySeparatorChar).AbsoluteUri);
        }
    }
}
