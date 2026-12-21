// GAME LIBRARY  ·  MX vs ATV UNTAMED: the stadiums, arenas, nationals, outdoor freestyle worlds, free ride maps and event courses of the player's own Untamed disc (Xbox 360) imported
// as custom tracks by the in-client converter (Content/UntamedImport: no Python, no native code; plans: core/plan/UNTAMED_TRACKS.md,
// core/plan/UNTAMED_NATIONALS.md, core/plan/UNTAMED_FMX_OUTDOOR.md).
//   sources   the whole screen (OpenShell.ImportPages.cs): on the left what to choose and the disc chosen (REMOVE), on the right the
//             folder / file browser (FolderPane; a gamepad works): the disc image (.iso) or the folder the disc was extracted into
//             (the one holding Database and AI); choosing either adds it (ADD THIS FOLDER adds the open folder)
//   tracks    FIND TRACKS reads them on a worker thread (UntamedImporter.Scan: each track's files against the supported disc; then what
//             the converter needs of the Reflex game files, per track: UntamedImporter.CheckLibrary) and lists the 72 tracks (a national's
//             A and B lines are two rows, chosen freely; the free ride maps, supermoto, opencross and waypoint courses and authored laps
//             are rows of their own on their world's level): choose them, IMPORT n TRACKS. Ready ones are chosen; one installed already
//             (imported before: Mods/Tracks/Untamed/<short>; or by hand: <short>-v<n>) is marked and not chosen: choosing it imports it
//             again (a hand-installed copy is never changed). A track whose stock levels the Reflex game files lack (a DLC level) is
//             blocked with the reason; the others stay importable
//   import    the chosen tracks converted and installed one after another on a worker thread (UntamedImporter.Import: the current
//             track and its step, a bar for the track and one for the whole import, CANCEL), then each stadium's result and where the
//             tracks are; TrackMods.Refresh() so FREE RIDE / RACE > MX vs ATV Untamed lists them at once. The disc and the Reflex game
//             files are only read; the tracks are new files in Mods/Tracks/Untamed.
//   music     the disc's soundtrack (22 songs: UntamedImporter.Music.cs) is one more row of the list: chosen, its songs go into the music
//             pool, Mods/Music/MX vs ATV Untamed (ReflexGameMusic), before the tracks are converted;
//             the music folder is scanned again at once (ReflexCustomMusic.Rescan); OPTIONS > AUDIO > SOUNDTRACK plays them (ALL SONGS,
//             UNTAMED SONGS ONLY)
//   gear      the disc's rider gear (Content/UntamedImport/UntamedGear.cs: every helmet, goggle, suit, boot and chest protector its tables
//             list, 56 models) is one more row: chosen, each model is converted into a "gear" mod folder of the Reflex game files'
//             folder, <content>/UntamedGear/<slug> (REFLEX_UNTAMED_GEAR_DIR: another folder named UntamedGear, tests), after the soundtrack
//             and before the tracks, its colour maps enlarged by the texture enhancer (UnGearEnhance.Create(), made on the main thread
//             before the worker, as the Unleashed import does; UntamedGear.Materials.cs "the enhancement"); RxGear.Refresh() so GARAGE >
//             RIDER lists the pieces at once (tagged UNTAMED)
//   vehicles  the disc's 8 trophy trucks and 8 offroad buggies (UntamedVehicles.List, core/plan/UNTAMED_VEHICLES.md) are rows of their own
//             between the soundtrack and the tracks, NOT IMPORTED YET / NEED AN UPDATE / ALREADY IMPORTED (UntamedVehicles.ImportState; the first two ticked). Ticked
//             ones are converted after the soundtrack and the rider gear, before the tracks, into BikeMods.UntamedTarget (<game files>/UntamedVehicles/<slug>, or
//             REFLEX_UNTAMED_VEHICLES_DIR: the folder the garage scans); one that fails stops nothing else. BikeMods.Refresh() then gives
//             them their garage cards (source UNTAMED) at once
//   leaving   the shell destroyed while a scan or an import runs (a ride starts, the game quits) cancels it (StopUntamedImport); what an
//             import that did not end left in Mods/Tracks is removed when the shell first starts (CleanUntamedStaging) and by FIND TRACKS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content;
using Reflex.Port.Content.UnleashedImport;
using Reflex.Port.Content.UntamedImport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        readonly List<string> _untamedSourcePaths = new List<string>();
        string _untamedDir;
        UntamedSources _untamedFound;
        /// The tracks chosen for the import (their short names: a national's A and B lines share their disc level).
        readonly HashSet<string> _untamedChosen = new HashSet<string>(StringComparer.Ordinal);
        Task _untamedTask; CancellationTokenSource _untamedCancel;
        string _untamedStatus = ""; float _untamedFraction;
        UntamedProgress _untamedProgress;
        /// The progress screen: the step, the bar of the scan / of the track in progress; importing, the whole import's line and bar.
        Label _untamedStatusLabel, _untamedAllLabel; VisualElement _untamedFill, _untamedAllFill;
        Exception _untamedError; string _untamedNotice;
        bool _untamedImporting; UntamedImportResult _untamedResult;
        /// Why the Reflex game files can't give the converter what every track needs (null: they can; UntamedImporter.CheckLibrary, asked
        /// by the scan's worker).
        string _untamedLibraryProblem;
        /// What the Reflex game files lack for some tracks only (the water of the EnduroCross arenas, 8 nationals and 2 freestyle worlds, a freestyle arena's
        /// wrap, a national's stock trees; the two DLC levels): short name -> why.
        readonly Dictionary<string, string> _untamedTrackProblem = new Dictionary<string, string>(StringComparer.Ordinal);
        /// The disc's soundtrack (null: none in the sources), whether it is chosen, and its import's result.
        UntamedMusicSource _untamedMusic; bool _untamedMusicChosen; ReflexGameMusicResult _untamedMusicResult;
        /// The running import's tracks and vehicles (both 0: the soundtrack and / or the rider gear alone), and whether it imports the rider gear.
        int _untamedImportTracks, _untamedImportVehicles; bool _untamedImportGear, _untamedImportMusic;
        /// The vehicles chosen for the import (their slugs), where each stands in the vehicles folder (UntamedVehicles.ImportState), and the
        /// last import's per-vehicle results.
        readonly HashSet<string> _untamedVehiclesChosen = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, UntamedVehicleState> _untamedVehicleState = new Dictionary<string, UntamedVehicleState>(StringComparer.Ordinal);
        List<UntamedVehicleResult> _untamedVehicleResults;
        /// The last import's per-vehicle results (null before / during one; tests read them).
        public IReadOnlyList<UntamedVehicleResult> UntamedVehicleResults => UntamedBusy ? null : _untamedVehicleResults;
        /// The disc's rider gear models (null: none in the sources, or not read), whether its row is chosen, and its import's results.
        List<UntamedGearModel> _untamedGear; bool _untamedGearChosen; List<UntamedGearResult> _untamedGearResults;
        /// How the running / last gear import enlarged its textures (GearEnhancerName), for its results.
        string _untamedGearEnhancer;
        /// Why the rider gear's row can't be chosen (null: it can). Main thread (the Reflex game files' folder).
        string UntamedGearBlocked
        {
            get
            {
                if (_untamedGear == null || _untamedGear.Count == 0) return "No rider gear was found";
                UntamedGearContent(out string problem); return problem;
            }
        }
        /// Where the rider gear installs: the content folder whose UntamedGear folder takes it (the Reflex game files'; REFLEX_UNTAMED_GEAR_DIR
        /// names another UntamedGear folder, tests: its parent; RxGear.UntamedFolder reads the same), null with the reason. Main thread.
        static string UntamedGearContent(out string problem)
        {
            problem = null;
            string env = Environment.GetEnvironmentVariable(UntamedGear.TestFolderEnv);
            if (!string.IsNullOrEmpty(env))
            {
                string full = Path.GetFullPath(env).TrimEnd('/', '\\');
                if (string.Equals(Path.GetFileName(full), UntamedGear.Folder, StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(full);
                problem = UntamedGear.TestFolderEnv + " names " + env + ": the import installs only into a folder named " + UntamedGear.Folder;
                return null;
            }
            if (string.IsNullOrEmpty(ReflexInstall.Dir)) { problem = "Needs your MX vs ATV Reflex game files: the rider gear is installed beside them"; return null; }
            return ReflexInstall.Dir;
        }
        bool UntamedGearWanted => _untamedGearChosen && UntamedGearBlocked == null;
        /// The rider gear's pieces that can be converted (a hidden one, one whose packages are not on the disc: not).
        static int UntamedGearPieces(IEnumerable<UntamedGearModel> models) => models.Sum(g => g.pieces.Count(p => !p.hidden && p.problem == null));
        static string UntamedGearSlotName(string slot) => slot == "jersey" ? "SUITS (JERSEY + PANTS)" : slot == "chest_protector" ? "CHEST PROTECTORS" : slot == "boots" ? "BOOTS" : slot == "goggles" ? "GOGGLES" : "HELMETS";
        /// Why the soundtrack's row can't be chosen (null: it can).
        string UntamedMusicBlocked => _untamedMusic == null ? "No soundtrack was found" : !_untamedMusic.Ok ? _untamedMusic.problem : _untamedMusic.inTheWay;
        bool UntamedMusicWanted => _untamedMusic != null && _untamedMusicChosen && UntamedMusicBlocked == null;
        bool UntamedBusy => _untamedTask != null && !_untamedTask.IsCompleted;
        public bool UntamedScanRunning => UntamedBusy && !_untamedImporting;
        public bool UntamedImportRunning => UntamedBusy && _untamedImporting;
        /// The last scan's tracks (null before / during a scan or an import; tests read them).
        public IReadOnlyList<UntamedTrackSource> UntamedTracks => UntamedBusy ? null : _untamedFound?.tracks;
        /// The last import's per-track results (null before / during one; tests read them).
        public IReadOnlyList<UntamedTrackResult> UntamedResults => UntamedBusy ? null : _untamedResult?.tracks;
        /// The last scan's soundtrack and the last import's result for it (null before / during one, or none; tests read them).
        public UntamedMusicSource UntamedMusic => UntamedBusy ? null : _untamedMusic;
        public ReflexGameMusicResult UntamedMusicResult => UntamedBusy ? null : _untamedMusicResult;

        /// The library tile (ShowLibrary): what of Untamed is installed (counts), IMPORT.
        void UntamedLibraryCard(VisualElement grid)
        {
            // what is installed, as counts (the tracks are not named here: FREE RIDE / RACE list them)
            var have = new List<string>();
            int tracks = 0;
            try { tracks = UntamedImporter.Installed(TrackMods.Folder).Count; } catch (Exception) { }
            if (tracks > 0) have.Add($"{tracks} {(tracks == 1 ? "TRACK" : "TRACKS")}");
            int machines = 0;
            try { machines = BikeMods.All.Count(m => m.only == null && m.id != null && m.id.StartsWith(BikeMods.UntamedFolderName + "/", StringComparison.Ordinal)); } catch (Exception) { }
            if (machines > 0) have.Add($"{machines} {(machines == 1 ? "VEHICLE" : "VEHICLES")}");
            int gear = 0;
            try { gear = RxGear.All.Count(p => p.rig == RxGear.RigUntamed); } catch (Exception) { }
            if (gear > 0) have.Add($"{gear} GEAR PIECES");
            bool songs = false;
            try { string mf = MusicFolderOrNull(); songs = mf != null && UntamedImporter.ReadMusicManifest(Path.Combine(mf, UntamedImporter.MusicSubfolder)) != null; } catch (Exception) { }
            if (songs) have.Add("SOUNDTRACK");
            LibraryTile(grid, "XBOX 360  ·  DISC IMAGE (.ISO)", "MX vs ATV UNTAMED", "Its tracks, trophy trucks and buggies, rider gear and soundtrack.", null,
                        have, "ou-library-untamed-state", UntamedImportRunning ? "IMPORT IN PROGRESS" : UntamedScanRunning ? "CHECK IN PROGRESS" : "IMPORT", "ou-library-untamed-import",
                        () => { if (UntamedBusy) ShowUntamedProgress(); else ShowUntamedSources(); }, true, out _);
        }

        // --------------------------------------------------------------------------------------------- sources

        public void ShowUntamedSources()
        {
            Clear(Screen.Install, "import");
            SetBackground(null);
            LoadUntamedSources();
            DriveScanner.Default.BeginRefresh();
            _untamedDir = ImportStartDir(UntamedDirKey, _untamedDir, _untamedSourcePaths);
            var box = FullPage("ou-untamed-sources", "MX vs ATV UNTAMED  ·  CHOOSE YOUR DISC");
            FullColumns(box, out var side, out var main);
            var buttons = OuUi.Div("mxa-install-buttons", box);
            SideText("Find your MX vs ATV Untamed disc image (.iso) in the list and choose it.", side);
            SideText("Extracted the disc into a folder instead? Choose that folder (the one that holds Database and AI): it is marked the same way.", side, "mxa-note");
            OuUi.Text("YOUR DISC", "mxa-dir-header", side);
            var chosen = OuUi.Div("ou-imp-chosen-list", side);
            var status = SideText(_untamedNotice ?? "", side, "mxa-install-status");
            _untamedNotice = null;
            SideText("Your files are only read. Nothing in them is changed.", side, "mxa-note");
            VisualElement find = null;
            void ShowChosen()
            {
                chosen.Clear();
                if (_untamedSourcePaths.Count == 0) SideText("Nothing chosen yet.", chosen, "mxa-note");
                foreach (string p in _untamedSourcePaths.ToList())
                {
                    string path = p;
                    ChosenRow(chosen, ReflexPaths.LabelOf(path), path, null, () => { _untamedSourcePaths.RemoveAll(q => ReflexPaths.SamePath(q, path)); SaveUntamedSources(); ShowChosen(); status.text = ""; });
                }
                find?.SetEnabled(_untamedSourcePaths.Count > 0);
            }
            void Add(string path)
            {
                try { path = Path.GetFullPath(path); }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { status.text = "That path can't be used: " + e.Message; status.RemoveFromClassList("mxa-ok"); return; }
                if (!_untamedSourcePaths.Any(p => ReflexPaths.SamePath(p, path))) _untamedSourcePaths.Add(path);
                RememberImportDir(UntamedDirKey, path);
                SaveUntamedSources();
                status.text = "✓  Added " + ReflexPaths.LabelOf(path) + ". FIND TRACKS reads it."; status.AddToClassList("mxa-ok");
                ShowChosen();
                if (find != null) _nav.Focus(find);
            }
            var pane = BuildFolderPane(main, "ou-untamed-path", _untamedDir, new FolderPane
            {
                // an extracted disc folder is added by choosing it, as a disc image is
                folderMark = d => LooksLikeUntamedFolder(d) ? "✓ UNTAMED DISC  ·  CHOOSE TO ADD" : null,
                folderAdds = LooksLikeUntamedFolder,
                fileShown = f => f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase),
                add = Add,
                opened = d => _untamedDir = d,
                error = why => { status.text = why; status.RemoveFromClassList("mxa-ok"); },
                empty = "No folders and no disc images (.iso) in here.",
            });
            find = OuUi.Button("FIND TRACKS", "mxa-start", BeginUntamedScan, buttons); find.name = "ou-untamed-find";
            var add = OuUi.Button("ADD THIS FOLDER", "mxa-secondary", () => Add(_untamedDir), buttons); add.name = "ou-untamed-add";
            OuUi.Button("BACK", "mxa-secondary", LeaveUntamed, buttons);
            ShowChosen();
            DrivesChanged();
            ScreenUpdate = () => { if (DrivesChanged()) pane.Reload(); };
            _nav.OnCancel = () => { LeaveUntamed(); return true; };
            _nav.DefaultItem = () => _untamedSourcePaths.Count > 0 ? find : (pane.First ?? add);
            Hints((OuUi.KeySubmit, "OPEN / ADD"), (OuUi.KeyCancel, "BACK"));
            _nav.Focus(_untamedSourcePaths.Count > 0 ? find : (pane.First ?? add));
        }

        /// The sources are kept between sessions (the client save, like Alive's): the ones still there are offered again.
        const string UntamedSourcesKey = "UntamedImport.Sources", UntamedDirKey = "UntamedImport.Dir";
        bool _untamedSourcesLoaded;
        void SaveUntamedSources() { Options.ReflexSave.SetString(UntamedSourcesKey, string.Join("\n", _untamedSourcePaths)); Options.ReflexSave.Save(); }
        void LoadUntamedSources()
        {
            if (_untamedSourcesLoaded) return;
            _untamedSourcesLoaded = true;
            if (_untamedSourcePaths.Count > 0) return;
            foreach (string p in Options.ReflexSave.GetString(UntamedSourcesKey, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (ReflexFs.Within(1500, () => File.Exists(p) || Directory.Exists(p), out _) && !_untamedSourcePaths.Any(q => ReflexPaths.SamePath(q, p))) _untamedSourcePaths.Add(p);
        }

        /// Back to the library: the sources found are closed (their files are not held open).
        void LeaveUntamed()
        {
            if (UntamedBusy) return;
            _untamedFound?.Dispose(); _untamedFound = null;
            ShowLibrary(_libraryFromMain);
        }

        /// The shell goes (a ride starts, the game quits) while a scan or an import runs: cancelled, so no track is converted behind a
        /// ride (OnDestroy). The import ends within moments, removes the track in progress and its staging folder; the tracks finished
        /// before stay. The sources are closed when the worker has ended (no screen is left to do it).
        void StopUntamedImport()
        {
            var task = _untamedTask;
            try { _untamedCancel?.Cancel(); } catch (ObjectDisposedException) { }
            if (task == null || task.IsCompleted) { _untamedFound?.Dispose(); _untamedFound = null; return; }
            task.ContinueWith(_ => { try { _untamedFound?.Dispose(); } catch (Exception) { } }, TaskScheduler.Default);
        }

        static bool s_untamedStagingChecked;
        /// Once a run, when the shell first starts: what an Untamed import that did not end left in Mods/Tracks (the game was closed, or
        /// crashed, while it ran: a hidden staging folder of up to about 410 MB, and in it the track a re-import had just set aside) is
        /// removed on a worker thread, that track put back first; the browser reads the folder again when it is opened. A staging
        /// folder whose lock is held belongs to an import that is running and stays (UntamedImporter.CleanStaging).
        void CleanUntamedStaging()
        {
            if (s_untamedStagingChecked) return;
            s_untamedStagingChecked = true;
            string tracks;
            try { tracks = TrackMods.Folder; } catch (Exception) { return; }   // (main thread: the client root comes from Unity's paths)
            if (string.IsNullOrEmpty(tracks)) return;
            Task.Run(() =>
            {
                try { UntamedImporter.CleanStaging(tracks, s => Debug.Log("[OpenReflex] " + s)); }
                catch (Exception ex) { Debug.LogWarning("[OpenReflex] Untamed import, staging folders: " + ex.Message); }
            });
        }

        /// An extracted Untamed disc folder: Database with the stadium levels (the same disc holds the national worlds), and AI with their race
        /// lines (cheap: names only). Not the Database folder itself: the race lines are next to it.
        static bool LooksLikeUntamedFolder(string d)
        {
            try
            {
                string db = Path.Combine(d, "Database");
                return Directory.Exists(db) && Directory.EnumerateFiles(db, "*_STADIUM.xenon.level").Any() && Directory.Exists(Path.Combine(d, "AI"));
            }
            catch (Exception) { return false; }
        }

        // --------------------------------------------------------------------------------------------- scan / import (worker thread)

        void BeginUntamedScan()
        {
            if (UntamedBusy || _untamedSourcePaths.Count == 0) return;
            _untamedFound?.Dispose(); _untamedFound = null; _untamedError = null; _untamedImporting = false;
            _untamedLibraryProblem = null; lock (_untamedTrackProblem) _untamedTrackProblem.Clear(); _untamedMusic = null; _untamedGear = null; _untamedSounds = null; _untamedSoundResults = null;
            _untamedVehicleState.Clear(); _untamedVehiclesChosen.Clear(); _untamedVehicleResults = null;
            _untamedCancel = new CancellationTokenSource();
            var paths = _untamedSourcePaths.ToList(); var token = _untamedCancel.Token;
            string tracks = TrackMods.Folder, library = ReflexInstall.Dir;   // (main thread: the client root and the game folder come from Unity's paths and settings)
            string music = MusicFolderOrNull(), soundsContent = UntamedSoundsContent(out _);
            _untamedStatus = "Opening your sources…"; _untamedFraction = 0;
            _untamedTask = Task.Run(() =>
            {
                // what an import that did not end left in Mods/Tracks (the game closed, a crash): its staging folder goes now
                try { UntamedImporter.CleanStaging(tracks, s => Debug.Log("[OpenReflex] " + s)); }
                catch (Exception ex) { Debug.LogWarning("[OpenReflex] Untamed import, staging folders: " + ex.Message); }
                var found = UntamedImporter.Scan(paths, tracks, (s, f) => { _untamedStatus = s; _untamedFraction = f; }, token);
                // what the converter needs of the Reflex game files, so the list says it before IMPORT (the import checks it again)
                _untamedStatus = "Checking your Reflex game files";
                try
                {
                    // what every track needs, then per track (a level only some need: the message names them, the others stay importable)
                    var check = UntamedImporter.CheckLibrary(library, found.tracks.Select(t => t.known).ToList());
                    _untamedLibraryProblem = check.common;
                    lock (_untamedTrackProblem) foreach (var kv in check.tracks) _untamedTrackProblem[kv.Key] = kv.Value;
                }
                catch (OperationCanceledException) { found.Dispose(); throw; }
                catch (Exception ex) { _untamedLibraryProblem = "Your MX vs ATV Reflex game files can't be read: " + ex.Message; }
                // the soundtrack beside the tracks (it needs nothing of the Reflex game files)
                _untamedStatus = "Checking the soundtrack";
                try { _untamedMusic = UntamedImporter.FindMusic(found, music, token); }
                catch (OperationCanceledException) { found.Dispose(); throw; }
                catch (Exception ex) { _untamedMusic = null; Debug.LogWarning("[OpenReflex] Untamed soundtrack: " + ex.Message); }
                // the trophy trucks and buggies (the disc's tables: they need nothing of the Reflex game files to be listed)
                _untamedStatus = "Reading the vehicles";
                try { UntamedImporter.FindVehicles(found, token); }
                catch (OperationCanceledException) { found.Dispose(); throw; }
                catch (Exception ex) { found.vehicles.Clear(); found.vehicleDisc = null; found.vehiclesProblem = "The vehicles can't be read: " + ex.Message; }
                // the rider gear (its tables and models are on the disc beside the levels; it needs nothing of the Reflex game files)
                _untamedStatus = "Checking the rider gear";
                try { var disc = UntamedGearDisc(found); _untamedGear = disc != null ? UntamedGear.FindGear(disc, token) : null; }
                catch (OperationCanceledException) { found.Dispose(); throw; }
                catch (Exception ex) { _untamedGear = null; Debug.LogWarning("[OpenReflex] Untamed rider gear: " + ex.Message); }
                // the engine sounds (their tables are on the disc beside the levels; they need nothing of the Reflex game files to be listed)
                _untamedStatus = "Checking the engine sounds";
                try { UntamedSoundsScan(found, soundsContent, token); }
                catch (OperationCanceledException) { found.Dispose(); throw; }
                _untamedFound = found;
            }, token);
            ShowUntamedProgress();
        }

        /// The disc the rider gear is read from: the volume and folders of the first track of the supported disc (the sources own the volume:
        /// never disposed here), null: none.
        static UxDisc UntamedGearDisc(UntamedSources found) => found?.tracks.Where(t => t.Ok).Select(t => new UxDisc(t.volume, t.directory, t.root)).FirstOrDefault();

        /// Why a track found can't be chosen for the import (null: it can).
        string UntamedBlocked(UntamedTrackSource t)
        {
            if (!t.Ok) return t.problem;
            if (_untamedLibraryProblem != null) return "Needs your MX vs ATV Reflex game files (see above)";
            lock (_untamedTrackProblem) if (_untamedTrackProblem.TryGetValue(t.known.shortName, out string own)) return own;
            // something of the player's own where the track goes (Untamed/<short> without the importer's manifest, whatever it holds and
            // whatever copies are next to it; a file; a link): never replaced. The import's own test (UntamedImporter.DestinationProblem)
            return t.inTheWay;
        }

        /// The music pool's folder (ReflexCustomMusic.Folder: Mods/Music), null when there is none. Main thread.
        static string MusicFolderOrNull()
        {
            try { return ReflexCustomMusic.Folder; } catch (Exception) { return null; }
        }

        /// The content folder the vehicles are installed under (UntamedVehicles.Import writes <content>/UntamedVehicles/<slug>): the parent of
        /// BikeMods.UntamedTarget, the very folder the garage scans (REFLEX_UNTAMED_VEHICLES_DIR in tests, else <game files>/UntamedVehicles).
        /// null: none, why says why. Main thread.
        static string UntamedVehiclesContent(out string why)
        {
            why = null;
            string target = null;
            try { target = BikeMods.UntamedTarget; } catch (Exception) { }
            if (string.IsNullOrEmpty(target)) { why = "Your MX vs ATV Reflex game files were not found: the vehicles are installed beside them."; return null; }
            try
            {
                target = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string parent = Path.GetDirectoryName(target);
                // (the import writes <content>/UntamedVehicles: a folder of another name would be written beside the one the garage reads)
                if (string.IsNullOrEmpty(parent) || !string.Equals(Path.GetFileName(target), UntamedVehicles.Folder, StringComparison.OrdinalIgnoreCase))
                { why = "The vehicles folder must be named " + UntamedVehicles.Folder + ": " + target; return null; }
                return parent;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { why = "The vehicles folder can't be used: " + e.Message; return null; }
        }

        /// Why the vehicles found can't be chosen for the import (null: they can). Main thread.
        string UntamedVehiclesBlocked()
        {
            var found = _untamedFound;
            if (found == null || found.vehicleDisc == null) return found?.vehiclesProblem ?? "No MX vs ATV Untamed vehicles were found in these sources.";
            if (string.IsNullOrEmpty(ReflexInstall.Dir)) return "Needs your MX vs ATV Reflex game files: each vehicle is made with its Reflex class's physics.";
            UntamedVehiclesContent(out string why);
            return why;
        }

        /// Where each vehicle found stands in the vehicles folder (NEW without a folder to look in).
        void RefreshUntamedVehicleStates()
        {
            _untamedVehicleState.Clear();
            var found = _untamedFound; if (found == null) return;
            string content = UntamedVehiclesContent(out _);
            foreach (var v in found.vehicles)
            {
                var s = UntamedVehicleState.New;
                if (content != null) { try { s = UntamedVehicles.ImportState(content, v); } catch (Exception) { } }
                _untamedVehicleState[v.slug] = s;
            }
        }
        UntamedVehicleState VehicleStateOf(UntamedVehicleSource v) => _untamedVehicleState.TryGetValue(v.slug, out var s) ? s : UntamedVehicleState.New;
        /// A vehicle as the lists name it: BRAND · MODEL.
        static string UntamedVehicleLabel(UntamedVehicleSource v) => (string.IsNullOrEmpty(v.brand) ? v.name : v.brand + "  ·  " + v.name).ToUpperInvariant();
        static string UntamedVehicleClass(UntamedVehicleSource v) => v.family == "trophy" ? "PRO 2 TRUCK" : "SUPER BUGGY";

        /// The level the vehicles' progress carries (UntamedProgress.level).
        const string UntamedVehicleLevel = "Vehicle";

        void BeginUntamedImport()
        {
            if (UntamedBusy || _untamedFound == null) return;
            string tracks = TrackMods.Folder, library = ReflexInstall.Dir, music = MusicFolderOrNull();   // (main thread)
            var found = _untamedFound;
            var chosen = found.tracks.Where(t => UntamedBlocked(t) == null && _untamedChosen.Contains(t.known.shortName)).ToList();
            var song = UntamedMusicWanted && music != null ? _untamedMusic : null;
            string gearContent = UntamedGearContent(out _);
            var gear = UntamedGearWanted && gearContent != null ? _untamedGear : null;
            if (chosen.Count > 0 && (tracks == null || library == null)) chosen.Clear();
            // the vehicles: only into the folder the garage scans (UntamedVehiclesContent), read from the scan's disc
            string vehicleContent = UntamedVehiclesBlocked() == null ? UntamedVehiclesContent(out _) : null;
            var vehicles = vehicleContent == null || library == null ? new List<UntamedVehicleSource>() : found.vehicles.Where(v => _untamedVehiclesChosen.Contains(v.slug)).ToList();
            var vehicleDisc = found.vehicleDisc;
            // the engine sounds: the sets that can be installed, read from the scan's disc
            string soundsContent = UntamedSoundsContent(out _);
            var soundsFound = _untamedSounds;
            var sounds = UntamedSoundsWanted && soundsContent != null ? UntamedSoundsReady() : new List<UntamedEngineSoundSource>();
            if (chosen.Count == 0 && song == null && gear == null && vehicles.Count == 0 && sounds.Count == 0) return;
            // a track ridden since the start keeps its package file open: closed, so a re-import can replace it (TrackMods opens it again)
            if (chosen.Count > 0) { try { TrackMods.Release(UntamedImporter.TracksSubfolder + "/"); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Untamed import: " + e.Message); } }
            _untamedCancel = new CancellationTokenSource(); _untamedResult = null; _untamedMusicResult = null; _untamedVehicleResults = null; _untamedGearResults = null; _untamedSoundResults = null; _untamedError = null; _untamedImporting = true; _untamedProgress = null;
            var token = _untamedCancel.Token;
            // choosing a track imported before asks for the re-import
            var options = new UntamedImportOptions { replace = true, freeBytes = ReflexAssetImport.FreeBytes, log = s => Debug.Log("[OpenReflex] " + s) };
            _untamedStatus = "Starting…"; _untamedFraction = 0;
            if (chosen.Count > 0) Debug.Log("[OpenReflex] Untamed import: " + string.Join(", ", chosen.Select(c => c.known.shortName)) + " -> " + Path.Combine(tracks, UntamedImporter.TracksSubfolder) + " (Reflex game files: " + library + ")");
            if (song != null) Debug.Log("[OpenReflex] Untamed import: the soundtrack -> " + Path.Combine(music, UntamedImporter.MusicSubfolder));
            // the texture enhancer: made here, on the main thread (it loads its network and, with a GPU, runs its tiles on this thread)
            IUnGearEnhancer enhancer = null;
            if (gear != null)
            {
                enhancer = UnGearEnhance.Create();
                _untamedGearEnhancer = GearEnhancerName(enhancer);
                Debug.Log("[OpenReflex] Untamed import: the rider gear -> " + UntamedGear.GearRoot(gearContent) + ", textures " + enhancer.Id + " " + GearEnhancerName(enhancer).ToLowerInvariant());
            }
            if (vehicles.Count > 0) Debug.Log("[OpenReflex] Untamed import: " + string.Join(", ", vehicles.Select(v => v.slug)) + " -> " + UntamedVehicles.Root(vehicleContent) + " (Reflex game files: " + library + ")");
            // a vehicle imported before is replaced: the garage's mods close their files first (they are read again after the import)
            if (vehicles.Any(v => VehicleStateOf(v) != UntamedVehicleState.New)) BikeMods.Refresh();
            int songSteps = song != null ? 1 : 0, soundSteps = sounds.Count > 0 ? 1 : 0, gearSteps = gear != null ? 1 : 0, steps = chosen.Count + songSteps + soundSteps + gearSteps + vehicles.Count;
            _untamedImportTracks = chosen.Count; _untamedImportVehicles = vehicles.Count; _untamedImportGear = gear != null; _untamedImportSounds = sounds.Count > 0; _untamedImportMusic = song != null;
            _untamedTask = Task.Run(() =>
            {
                // the soundtrack first (seconds), then the engine sounds (a second), the rider gear (seconds to minutes), the vehicles (seconds
                // each), then the tracks (minutes)
                if (song != null)
                {
                    _untamedMusicResult = UntamedImporter.ImportMusic(song, music, options, (what, f) => Interlocked.Exchange(ref _untamedProgress,
                        new UntamedProgress { level = UntamedMusicLevel, name = "MX vs ATV Untamed soundtrack", stage = what, index = 0, count = steps, track = f, overall = f / steps }), token);
                    Debug.Log("[OpenReflex] Untamed import " + _untamedMusicResult);
                    UntamedImporter.RefreshMusic(song, music);   // (hashes the songs: here, not on the main thread)
                }
                if (sounds.Count > 0 && !token.IsCancellationRequested) UntamedSoundsImport(soundsFound, sounds, soundsContent, songSteps, steps, token);
                if (gear != null && !token.IsCancellationRequested)
                {   // one folder per gear model in <content>/UntamedGear (Content/UntamedImport/UntamedGear.cs); the bar by pieces: those of the
                    // models done, and in the model in progress one a texture enhanced (a suit's colourway is one; the suit model holds 65)
                    int at = songSteps + soundSteps, total = Math.Max(1, UntamedGearPieces(gear)), next = 0, before = 0, modelPieces = 0, inModel = 0;
                    string model = "", how = GearEnhancerName(enhancer);
                    void Report(string stage)
                    {
                        float f = Math.Min(1f, (before + Math.Min(inModel, modelPieces)) / (float)total);
                        Interlocked.Exchange(ref _untamedProgress, new UntamedProgress { level = UntamedGearLevel, name = "MX vs ATV Untamed rider gear", stage = stage, index = at, count = steps, track = f, overall = (at + f) / steps });
                    }
                    var counted = new UnGearCountingEnhancer { inner = enhancer, enhanced = n => { inModel++; Report($"{model}  ·  enhancing the textures up to 4x {how}  ·  {n} done"); } };
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var disc = UntamedGearDisc(found);
                    _untamedGearResults = UntamedGear.ImportGear(gear, disc, gearContent, what =>
                    {
                        before += modelPieces; inModel = 0;
                        modelPieces = next < gear.Count ? UntamedGearPieces(new[] { gear[next++] }) : 0;
                        model = what.StartsWith("Converting ", StringComparison.Ordinal) ? what.Substring(11) : what;
                        Report(what);
                    }, token, gear, counted);
                    var gpu = enhancer as UnGearEnhancerGpu;
                    Debug.Log($"[OpenReflex] Untamed rider gear: {_untamedGearResults.Count(r => r.ok)} of {gear.Count} models, {_untamedGearResults.Sum(r => r.pieces)} pieces, {_untamedGearResults.Sum(r => r.bytes) / 1048576.0:0.0} MB in {clock.Elapsed.TotalSeconds:0.0} s, textures {enhancer.Id}"
                        + (gpu != null ? $" ({gpu.GpuTiles} tiles on the GPU, {gpu.CpuTiles} on the CPU)" : "")
                        + string.Concat(_untamedGearResults.Where(r => !r.ok).Take(8).Select(r => "; FAILED " + r.model.Title + ": " + r.error)));
                }
                if (vehicles.Count > 0) _untamedVehicleResults = ImportUntamedVehicles(vehicles, vehicleDisc, library, vehicleContent, songSteps + soundSteps + gearSteps, steps, token);
                if (chosen.Count == 0) return;
                token.ThrowIfCancellationRequested();   // (cancelled during the vehicles: no track is started)
                int first = songSteps + soundSteps + gearSteps + vehicles.Count;
                _untamedResult = UntamedImporter.Import(found, chosen, tracks, library, options, p =>
                {
                    p.index += first; p.count = steps; p.overall = (p.index + p.track) / steps;
                    Interlocked.Exchange(ref _untamedProgress, p);
                }, token);
            }, token);
            ShowUntamedProgress();
        }

        /// The vehicles step of the import (worker thread): each converted and installed into <content>/UntamedVehicles/<slug> on its own
        /// (UntamedVehicles.Import), so one that fails, whatever the reason, leaves the others and the tracks after it alone. A cancel ends
        /// the step; the vehicle in progress leaves nothing behind (its staging folder goes), those finished before stay.
        List<UntamedVehicleResult> ImportUntamedVehicles(List<UntamedVehicleSource> vehicles, UxDisc disc, string libraryFolder, string content, int index, int steps, CancellationToken token)
        {
            var results = new List<UntamedVehicleResult>();
            UxDirectoryLibrary library = null;
            string libraryProblem = null;
            try { library = new UxDirectoryLibrary(libraryFolder); }
            catch (Exception e) when (!(e is OperationCanceledException)) { libraryProblem = "Your MX vs ATV Reflex game files in " + libraryFolder + " can't be read: " + e.Message; }
            try
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    var v = vehicles[i];
                    if (token.IsCancellationRequested) { results.Add(new UntamedVehicleResult { vehicle = v, error = "Cancelled" }); continue; }
                    if (libraryProblem != null) { results.Add(new UntamedVehicleResult { vehicle = v, error = libraryProblem }); continue; }
                    int at = index + i;
                    Interlocked.Exchange(ref _untamedProgress, new UntamedProgress { level = UntamedVehicleLevel, name = v.Label, stage = "Converting", index = at, count = steps, track = 0.1f, overall = (at + 0.1f) / steps });
                    UntamedVehicleResult r;
                    try { r = UntamedVehicles.Import(new[] { v }, disc, library, content, null, token).FirstOrDefault() ?? new UntamedVehicleResult { vehicle = v, error = "Not imported" }; }
                    catch (OperationCanceledException) { r = new UntamedVehicleResult { vehicle = v, error = "Cancelled" }; }
                    catch (Exception e) { r = new UntamedVehicleResult { vehicle = v, error = e.GetType().Name + ": " + e.Message }; }
                    results.Add(r);
                    Debug.Log("[OpenReflex] Untamed vehicle " + (r.ok ? "OK " : "FAILED ") + v.slug + (r.ok ? $" -> {r.folder} ({r.surfaces} surfaces, {r.maps} maps, {r.bytes >> 10} KB, {r.seconds:0.0} s, rides as {r.ridesAs} {r.ridesAsName}, "
                              + (r.physics ? "its own physics" : "no physics file: " + r.physicsReport) + ")" : ": " + r.error));
                    Interlocked.Exchange(ref _untamedProgress, new UntamedProgress { level = UntamedVehicleLevel, name = v.Label, stage = r.ok ? "Installed" : "Failed", index = at, count = steps, track = 1, overall = (at + 1f) / steps });
                }
            }
            finally { library?.Dispose(); }
            return results;
        }

        /// A game soundtrack's import result as one line: where, what was written, and whether OPTIONS > AUDIO > SOUNDTRACK plays it.
        static string GameMusicDetail(ReflexGameMusicResult mr, int only)
        {
            if (mr.state == ReflexGameMusicState.Cancelled) return mr.updated ? "CANCELLED  ·  THE SONGS PUT BACK BEFORE THAT STAY" : "CANCELLED  ·  NOT IMPORTED";
            if (mr.state != ReflexGameMusicState.Imported) return string.IsNullOrEmpty(mr.error) ? "Not imported" : mr.error;
            int st = Reflex.Port.Options.ReflexSettings.Soundtrack;
            string plays = st == ReflexSongLibrary.SoundtrackAll || st == only ? "PLAYED WITH SOUNDTRACK: " + ReflexSongLibrary.SoundtrackNames[st]
                         : "SOUNDTRACK IS " + ReflexSongLibrary.SoundtrackNames[st] + ": SET IT TO ALL SONGS OR " + ReflexSongLibrary.SoundtrackNames[only] + " (OPTIONS > AUDIO) TO HEAR THEM";
            if (Reflex.Port.Options.ReflexSettings.CustomMusic == ReflexSongLibrary.YourMusicOnly && ReflexCustomMusic.CountOf(ReflexSong.SourceCustom) > 0) plays = "YOUR MUSIC IS ON ONLY: SET IT TO MIX IN OR OFF (OPTIONS > AUDIO) TO HEAR THEM";
            string what = mr.updated ? (mr.written == 0 ? "ALL SONGS WERE THERE ALREADY" : $"{mr.written} PUT BACK, {mr.kept} WERE THERE") : $"{mr.written} SONGS";
            if (mr.changed > 0) what += $"  ·  {mr.changed} CHANGED BY YOU, LEFT AS THEY ARE";
            if (mr.removed > 0) what += $"  ·  {mr.removed} OLDER COPIES REPLACED";
            return $"Mods/Music/{mr.folder}  ·  {OpenWorldCache.SizeText(mr.bytes)}  ·  {what}  ·  {plays}";
        }

        /// The level the soundtrack's and the rider gear's progress carry (UntamedProgress.level).
        const string UntamedMusicLevel = "Music", UntamedGearLevel = "Gear";

        /// The running scan / import (CANCEL).
        void ShowUntamedProgress()
        {
            Clear(Screen.Install, "import");
            var page = OuUi.Div("mxa-panel mxa-install ou-full", _layer);
            page.name = "ou-untamed-progress";
            bool noTracks = _untamedImporting && _untamedImportTracks == 0;
            bool vehiclesOnly = noTracks && _untamedImportVehicles > 0 && !_untamedImportGear;
            bool gearOnly = noTracks && _untamedImportGear && _untamedImportVehicles == 0;
            bool musicOnly = noTracks && !_untamedImportGear && _untamedImportVehicles == 0 && !_untamedImportSounds;
            bool soundsOnly = noTracks && !_untamedImportGear && _untamedImportVehicles == 0 && _untamedImportSounds;
            bool gearAndVehicles = noTracks && _untamedImportGear && _untamedImportVehicles > 0;
            OuUi.Text(soundsOnly ? (_untamedImportMusic ? "IMPORTING THE UNTAMED SOUNDTRACK AND ENGINE SOUNDS" : "IMPORTING UNTAMED ENGINE SOUNDS") : gearOnly ? "IMPORTING UNTAMED RIDER GEAR" : musicOnly ? "IMPORTING THE UNTAMED SOUNDTRACK" : vehiclesOnly ? "IMPORTING UNTAMED VEHICLES" : gearAndVehicles ? "IMPORTING UNTAMED VEHICLES AND RIDER GEAR"
                      : _untamedImporting ? "IMPORTING UNTAMED TRACKS" : "CHECKING YOUR UNTAMED DISC", "mxa-screen-title", page);
            var box = FullCentre(page);
            string tracks = TrackMods.Folder;
            string vehiclesInto = UntamedVehiclesContent(out _); vehiclesInto = vehiclesInto != null ? UntamedVehicles.Root(vehiclesInto) : UntamedVehicles.Folder;
            string gearInto = UntamedGearContent(out _); gearInto = gearInto != null ? UntamedGear.GearRoot(gearInto) : UntamedGear.Folder;
            string soundsInto = UntamedSoundsContent(out _); soundsInto = soundsInto != null ? UntamedEngineSounds.Root(soundsInto) : UntamedEngineSounds.Folder;
            OuUi.Text(soundsOnly ? "Writing the engine recordings of your disc into " + soundsInto + ". Your disc is only read. CANCEL removes the set in progress; sets finished before stay."
                      : gearOnly ? "Converting each gear model on this computer, its textures enlarged and cleaned up (up to 4x), and installing it into " + gearInto + ". Your disc is only read. CANCEL removes the model in progress; models finished before stay."
                      : musicOnly ? "Writing the songs of your disc into " + Path.Combine(MusicFolderOrNull() ?? "Mods/Music", UntamedImporter.MusicSubfolder) + ". Your disc is only read. CANCEL leaves nothing behind."
                      : vehiclesOnly ? "Converting each vehicle on this computer and installing it into " + vehiclesInto + ". Your disc and your Reflex game files are only read. CANCEL removes the vehicle in progress; vehicles finished before stay."
                      : gearAndVehicles ? "Converting each vehicle and gear model on this computer and installing them into " + vehiclesInto + " and " + gearInto + ". Your disc and your Reflex game files are only read. CANCEL removes the one in progress; those finished before stay."
                      : _untamedImporting ? "Converting each track on this computer and installing it into " + (tracks != null ? Path.Combine(tracks, UntamedImporter.TracksSubfolder) : "Mods/Tracks/" + UntamedImporter.TracksSubfolder) +
                                          ". Your disc and your Reflex game files are only read. CANCEL removes the track in progress; tracks finished before stay."
                                        : "Reading each track's files and checking them against the supported disc. Your source files are only read.", "mxa-install-text", box).style.whiteSpace = WhiteSpace.Normal;
            _untamedStatusLabel = OuUi.Text(_untamedStatus, "mxa-install-status", box); _untamedStatusLabel.style.whiteSpace = WhiteSpace.Normal;
            var bar = OuUi.Div("ou-progress", box);
            bar.name = "ou-untamed-bar";
            _untamedFill = OuUi.Div("ou-progress-fill", bar); OuTheme.Backdrop(_untamedFill);
            _untamedFill.style.width = Length.Percent(0);
            _untamedAllLabel = null; _untamedAllFill = null;
            if (_untamedImporting)
            {   // the whole import under the track in progress
                _untamedAllLabel = OuUi.Text("", "mxa-note", box); _untamedAllLabel.style.whiteSpace = WhiteSpace.Normal;
                var all = OuUi.Div("ou-progress", box);
                all.name = "ou-untamed-bar-all";
                _untamedAllFill = OuUi.Div("ou-progress-fill", all); OuTheme.Backdrop(_untamedAllFill);
                _untamedAllFill.style.width = Length.Percent(0);
            }
            var cancel = OuUi.Button("CANCEL", "mxa-secondary", () => _untamedCancel?.Cancel(), box);
            cancel.name = "ou-untamed-cancel";
            _nav.DefaultItem = () => cancel; _nav.OnCancel = () => { _untamedCancel?.Cancel(); return true; };
            Hints((OuUi.KeySubmit, "SELECT"), (OuUi.KeyCancel, "CANCEL"));
            _nav.Focus(cancel);
        }

        /// Called every frame (UpdateBuild): the worker's progress, then the tracks found or the import's results.
        void UpdateUntamedImport()
        {
            if (_untamedTask == null) return;
            if (!_untamedTask.IsCompleted)
            {
                if (Current != Screen.Install || _layer.Q("ou-untamed-progress") == null || _untamedStatusLabel == null || _untamedFill == null) return;
                var p = _untamedImporting ? Interlocked.CompareExchange(ref _untamedProgress, null, null) : null;
                if (p != null)
                {
                    _untamedStatusLabel.text = (p.name ?? p.level ?? "").ToUpperInvariant() + "  ·  " + (p.stage ?? "").ToUpperInvariant();
                    _untamedFill.style.width = Length.Percent(Mathf.Clamp01(p.track) * 100f);
                    if (_untamedAllLabel != null) _untamedAllLabel.text = $"{(p.level == UntamedMusicLevel ? "SOUNDTRACK" : p.level == UntamedSoundsLevel ? "ENGINE SOUNDS" : p.level == UntamedGearLevel ? "RIDER GEAR" : p.level == UntamedVehicleLevel ? "VEHICLE" : "TRACK")} {p.index + 1} OF {p.count}  ·  {Mathf.Clamp01(p.overall) * 100f:0}% OF THE IMPORT";
                    if (_untamedAllFill != null) _untamedAllFill.style.width = Length.Percent(Mathf.Clamp01(p.overall) * 100f);
                }
                else
                {
                    _untamedStatusLabel.text = _untamedStatus;
                    _untamedFill.style.width = Length.Percent(Mathf.Clamp01(_untamedFraction) * 100f);
                }
                return;
            }
            var t = _untamedTask; _untamedTask = null; _untamedCancel?.Dispose(); _untamedCancel = null;
            if (t.IsFaulted) _untamedError = t.Exception?.GetBaseException();
            bool cancelled = t.IsCanceled || _untamedError is OperationCanceledException;
            if (_untamedImporting)
            {
                _untamedImporting = false;
                if (_untamedResult != null && _untamedResult.cancelled) cancelled = true;
                if (_untamedVehicleResults != null && _untamedVehicleResults.Any(r => r.error == "Cancelled")) cancelled = true;
                // the new vehicles: the garage's mods are read again, so their cards (source UNTAMED) are there without a restart
                if (_untamedVehicleResults != null && _untamedVehicleResults.Any(r => r.ok)) { try { BikeMods.Refresh(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Untamed import, vehicles: " + e.Message); } }
                // the new tracks: Mods/Tracks is read again, so FREE RIDE / RACE > MX vs ATV Untamed lists them without a restart (the shell's
                // event list follows TrackMods.Version)
                try { TrackMods.Refresh(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Untamed import, custom tracks: " + e.Message); }
                // the songs: the music pool is read again, so they play from the next race on
                if (_untamedMusicResult != null && _untamedMusicResult.Ok) { try { ReflexCustomMusic.Rescan(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Untamed import, music: " + e.Message); } }
                // the rider gear: read again, so GARAGE > RIDER lists the pieces at once
                if (_untamedGearResults != null && _untamedGearResults.Any(r => r.ok)) { try { RxGear.Refresh(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Untamed import, rider gear: " + e.Message); } }
                // the engine sounds: read again, so GARAGE > ENGINE SOUND lists the sets at once
                if (UntamedSoundsFinished()) cancelled = true;
                if (_untamedError != null && !cancelled)
                {
                    if (_untamedError is UntamedImportException) Debug.LogWarning("[OpenReflex] Untamed import: " + _untamedError.Message);
                    else Debug.LogException(_untamedError);
                }
                if (_untamedResult != null)
                    foreach (var r in _untamedResult.tracks) Debug.Log("[OpenReflex] Untamed import " + r + (r.Ok ? $" ({r.bytes >> 20} MB, {r.seconds:0.0} s, tested build: {r.testedBuild})" : ""));
                // (the conversion needs over 1 GB for a while; outside Unity the client's Mono kept it reserved afterwards: the log says what
                // it is here, core/plan/UNTAMED_TRACKS.md "Open")
                Debug.Log($"[OpenReflex] Untamed import: managed heap {UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() >> 20} MB used of {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() >> 20} MB reserved");
                RefreshUntamedInstalled();
                ShowUntamedResults(cancelled);
                return;
            }
            if (_untamedError != null && !cancelled) Debug.LogWarning("[OpenReflex] Untamed sources: " + _untamedError.Message);
            if (cancelled || _untamedFound == null)
            {
                _untamedFound?.Dispose(); _untamedFound = null;
                _untamedNotice = cancelled ? "Cancelled." : "These sources could not be read: " + _untamedError?.Message;
                ShowUntamedSources(); return;
            }
            foreach (var tr in _untamedFound.tracks) Debug.Log("[OpenReflex] Untamed " + tr.known.shortName + ": " + (tr.Ok ? "ready" : tr.problem) + (tr.installed != null ? " (installed: " + tr.installed + ")" : ""));
            if (_untamedLibraryProblem != null) Debug.Log("[OpenReflex] Untamed import not possible: " + _untamedLibraryProblem);
            else lock (_untamedTrackProblem) foreach (var kv in _untamedTrackProblem) Debug.Log("[OpenReflex] Untamed " + kv.Key + " not possible: " + kv.Value);
            // chosen: every track that can be imported and is not installed yet (one installed is chosen by the player: a re-import)
            _untamedChosen.Clear();
            // ... and one imported by an older converter whose files this one writes differently (an update: Fairview and Lincoln after the water-glare round)
            foreach (var tr in _untamedFound.tracks) { try { tr.outdated = UntamedImporter.Outdated(TrackMods.Folder, tr.known); } catch (Exception) { tr.outdated = false; } }
            foreach (var tr in _untamedFound.tracks) if (UntamedBlocked(tr) == null && (tr.installed == null || tr.outdated)) _untamedChosen.Add(tr.known.shortName);
            // the soundtrack: chosen unless every song is in the music pool already
            Debug.Log("[OpenReflex] Untamed soundtrack: " + (_untamedMusic == null ? "not found" : (UntamedMusicBlocked ?? "ready") + (_untamedMusic.imported != null ? $" (imported: {_untamedMusic.present} of {UntamedImporter.Songs.Length} songs)" : "")));
            _untamedMusicChosen = _untamedMusic != null && UntamedMusicBlocked == null && !_untamedMusic.Complete;
            // the rider gear: chosen when a model is new or was imported by an older version of the importer
            // (or made by a lesser texture enhancer than this machine runs: UntamedGear.GearState)
            string content = UntamedGearContent(out _), best = UnGearEnhance.BestId;
            Debug.Log("[OpenReflex] Untamed rider gear: " + (_untamedGear == null ? "not found" : $"{_untamedGear.Count} models, {UntamedGearPieces(_untamedGear)} pieces" + (UntamedGearBlocked != null ? ": " + UntamedGearBlocked : "")));
            _untamedGearChosen = UntamedGearBlocked == null && _untamedGear.Any(g => UntamedGear.GearState(content, g, best) != UntamedGearState.UpToDate);
            // the engine sounds: chosen when a set is not installed yet
            UntamedSoundsPick();
            // the vehicles: chosen when NEW or made by an older importer (UPDATE); one up to date is chosen by the player
            RefreshUntamedVehicleStates();
            _untamedVehiclesChosen.Clear();
            string vehiclesBlocked = UntamedVehiclesBlocked();
            Debug.Log("[OpenReflex] Untamed vehicles: " + (_untamedFound.vehicleDisc == null ? (_untamedFound.vehiclesProblem ?? "not found")
                      : _untamedFound.vehicles.Count + " (" + string.Join(", ", _untamedFound.vehicles.Select(v => v.slug + " " + UntamedVehicles.StateLabel(VehicleStateOf(v)))) + ")" + (vehiclesBlocked != null ? "; " + vehiclesBlocked : "")));
            if (vehiclesBlocked == null)
                foreach (var v in _untamedFound.vehicles) if (VehicleStateOf(v) != UntamedVehicleState.UpToDate) _untamedVehiclesChosen.Add(v.slug);
            ShowUntamedTracks();
        }

        /// After an import: what is installed now, for the list (MORE TRACKS); the tracks just imported are not chosen again.
        void RefreshUntamedInstalled()
        {
            if (_untamedFound == null) return;
            string folder = TrackMods.Folder;
            foreach (var tr in _untamedFound.tracks)
            {
                tr.installed = UntamedImporter.InstalledFolder(folder, tr.known);
                tr.imported = UntamedImporter.ImportedFolder(folder, tr.known);
                try { tr.outdated = UntamedImporter.Outdated(folder, tr.known); } catch (Exception) { tr.outdated = false; }
                tr.handInstalled = UntamedImporter.HandInstalled(folder, tr.known);
                tr.inTheWay = UntamedImporter.DestinationProblem(folder, tr.known);
            }
            if (_untamedResult != null)
                foreach (var r in _untamedResult.tracks) if (r.Ok) _untamedChosen.Remove(r.shortName);
            if (_untamedMusicResult != null && _untamedMusicResult.Ok) _untamedMusicChosen = false;   // (its folder's status: read by the import's worker)
            RefreshUntamedVehicleStates();
            if (_untamedVehicleResults != null)
                foreach (var r in _untamedVehicleResults) if (r.ok) _untamedVehiclesChosen.Remove(r.vehicle.slug);
            if (_untamedGearResults != null && _untamedGearResults.All(r => r.ok)) _untamedGearChosen = false;
        }

        // --------------------------------------------------------------------------------------------- tracks / results

        static string UntamedKindLabel(UntamedKnown k) => k.mode == "ec" ? "ENDUROCROSS (RACES AS SUPERCROSS)" : k.mode == "mm" ? "MINIMOTO (RACES AS SUPERCROSS)"
            : k.mode == "fmx" ? "FREESTYLE (FREE RIDE)" : k.mode == "ui" ? "FREE RIDE ONLY" : k.mode == "nat" ? "NATIONAL"
            : k.mode == "fr" ? "FREE RIDE MAP (THE WHOLE WORLD, FREE RIDE)" : k.mode == "sm" ? "SUPERMOTO (RACES AS NATIONAL)" : k.mode == "opx" ? "OPENCROSS (LISTED AS OMNICROSS)"
            : k.mode == "wp" ? "WAYPOINT RACE" : k.mode == "oval" ? "OVAL (RACES AS NATIONAL)" : k.mode == "race" ? "INDOOR RACE (RACES AS SUPERCROSS)" : "SUPERCROSS";

        void ShowUntamedTracks()
        {
            Clear(Screen.Install, "import");
            var box = OuUi.Div("mxa-panel mxa-install mxa-library ou-full", _layer);
            box.name = "ou-untamed-tracks";
            var found = _untamedFound;
            bool vehiclesSection = found.vehicles.Count > 0 || found.vehiclesProblem != null;
            OuUi.Text(vehiclesSection ? "UNTAMED TRACKS AND VEHICLES" : "UNTAMED TRACKS", "mxa-screen-title", box);
            string vehiclesBlocked = UntamedVehiclesBlocked();
            string tracksFolder = TrackMods.Folder, musicFolder = MusicFolderOrNull();
            string into = tracksFolder != null ? Path.Combine(tracksFolder, UntamedImporter.TracksSubfolder) : "Mods/Tracks/" + UntamedImporter.TracksSubfolder;
            int ready = found.Ready.Count();
            OuUi.Text(found.tracks.Count == 0 ? "No MX vs ATV Untamed track was found in these sources."
                      : $"{ready} of {UntamedImporter.TrackCount} tracks found on your disc are ready. Tick what to import: each is converted on this computer and installed as a custom track.",
                      found.tracks.Count == 0 ? "mxa-error" : "mxa-install-text", box).style.whiteSpace = WhiteSpace.Normal;
            OuUi.Text("Converted from your own disc and your Reflex game files, as new files in " + into + ".", "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            if (_untamedLibraryProblem != null && found.tracks.Count > 0) OuUi.Text(_untamedLibraryProblem, "mxa-error", box).style.whiteSpace = WhiteSpace.Normal;
            if (tracksFolder == null) OuUi.Text("The custom tracks folder (Mods/Tracks) was not found.", "mxa-error", box).style.whiteSpace = WhiteSpace.Normal;
            foreach (var s in found.sources) OuUi.Text(s, "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            foreach (var w in found.warnings.Take(6)) OuUi.Text(w, "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("mxa-library-list"); box.Add(scroll); ImportGrid(scroll);
            var buttons = OuUi.Div("mxa-install-buttons", box);
            VisualElement import = null, first = null;
            void Count()
            {
                int n = found.tracks.Count(t => UntamedBlocked(t) == null && _untamedChosen.Contains(t.known.shortName));
                int nv = vehiclesBlocked == null ? found.vehicles.Count(v => _untamedVehiclesChosen.Contains(v.slug)) : 0;
                bool m = UntamedMusicWanted && musicFolder != null, g = UntamedGearWanted, e = UntamedSoundsWanted;
                string what = string.Join(" + ", new[] { n > 0 ? $"{n} {(n == 1 ? "TRACK" : "TRACKS")}" : null, nv > 0 ? $"{nv} {(nv == 1 ? "VEHICLE" : "VEHICLES")}" : null, m ? "SOUNDTRACK" : null, e ? "ENGINE SOUNDS" : null, g ? "RIDER GEAR" : null }.Where(x => x != null));
                var lbl = import?.Q<Label>(); if (lbl != null) lbl.text = what.Length > 0 ? "IMPORT " + what : "IMPORT";
                import?.SetEnabled((n > 0 && tracksFolder != null) || nv > 0 || m || g || e);
            }
            if (_untamedMusic != null)
            {   // the soundtrack: one row, into the music pool
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-untamed-music";
                var c = OuUi.Div("ou-cache-copy", row);
                var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
                string blocked = UntamedMusicBlocked ?? (musicFolder == null ? "The music folder (Mods/Music) was not found." : null);
                var mu = _untamedMusic; int all = UntamedImporter.Songs.Length;
                string state = mu.Complete ? $"IMPORTED (Mods/Music/{mu.imported})  ·  CHOOSE IT TO CHECK AND IMPORT IT AGAIN"
                             : mu.imported != null ? $"{mu.present} OF {all} SONGS AS IMPORTED IN Mods/Music/{mu.imported}  ·  CHOOSE IT TO PUT BACK THE MISSING ONES (SONGS YOU CHANGED STAY AS THEY ARE)"
                             : "READY";
                OuUi.Text(blocked ?? $"{all} SONGS INTO THE MUSIC FOLDER (Mods/Music/{UntamedImporter.MusicSubfolder}): OPTIONS > AUDIO > SOUNDTRACK PLAYS THEM  ·  {OpenWorldCache.SizeText(mu.bytes)}  ·  {state}",
                          blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
                void Title() => title.text = (blocked == null ? (_untamedMusicChosen ? "☑  " : "☐  ") : "✕  ") + "SOUNDTRACK  ·  " + all + " SONGS";
                Title();
                if (blocked == null)
                {
                    OuUi.Item(row, () => { _untamedMusicChosen = !_untamedMusicChosen; Title(); Count(); });
                    first = row;
                }
            }
            if (_untamedGear != null && _untamedGear.Count > 0)
            {   // the rider gear: one row (every helmet, goggle, suit, boot and chest protector the disc's tables list), into the Reflex game files' folder
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-untamed-gear";
                var c = OuUi.Div("ou-cache-copy", row);
                var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
                string blocked = UntamedGearBlocked, content = UntamedGearContent(out _), best = UnGearEnhance.BestId;
                var models = _untamedGear; int pieces = UntamedGearPieces(models);
                int fresh = 0, older = 0;
                if (blocked == null) foreach (var g in models) { var st = UntamedGear.GearState(content, g, best); if (st == UntamedGearState.New) fresh++; else if (st == UntamedGearState.Update) older++; }
                bool network = UnGearEnhancerRank.Of(best) >= 2;
                string state = fresh == models.Count ? "READY"
                             : fresh == 0 && older == 0 ? $"IMPORTED ({UntamedGear.Folder})  ·  CHOOSE IT TO IMPORT IT AGAIN (REPLACES IT)"
                             : string.Join(", ", new[] { fresh > 0 ? $"{fresh} OF {models.Count} MODELS NEW" : null, older > 0 ? $"{older} IMPORTED BY AN OLDER VERSION: IMPORT IT AGAIN TO UPDATE THEM" : null }.Where(x => x != null));
                string slots = string.Join("  ·  ", models.GroupBy(g => g.slot).Select(g => UntamedGearPieces(g) + " " + UntamedGearSlotName(g.Key)));
                OuUi.Text(blocked ?? $"{slots}  ·  INTO GARAGE > RIDER ({UntamedGear.Folder} BESIDE YOUR REFLEX GAME FILES)  ·  TEXTURES ENLARGED UP TO 4X {(network ? "BY A NEURAL NETWORK (REAL-ESRGAN)" : "(CLASSIC UPSCALE: NO GPU FOUND)")}  ·  ABOUT {OpenWorldCache.SizeText(UntamedGear.EstimatedBytes(models, best))}  ·  {state}",
                          blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
                void Title() => title.text = (blocked == null ? (_untamedGearChosen ? "☑  " : "☐  ") : "✕  ") + "RIDER GEAR  ·  " + pieces + " PIECES OF " + models.Count + " MODELS";
                Title();
                if (blocked == null)
                {
                    OuUi.Item(row, () => { _untamedGearChosen = !_untamedGearChosen; Title(); Count(); });
                    if (first == null) first = row;
                }
            }
            {   // the engine sounds: one row (the bikes' and the ATV's sets), into the Reflex game files' folder
                var row = UntamedSoundsRow(scroll.contentContainer, Count);
                if (row != null && first == null) first = row;
            }
            if (vehiclesSection)
            {   // the trophy trucks and buggies: each a garage card (source UNTAMED) in its Reflex class, drawn and posed as itself
                int nNew = found.vehicles.Count(v => VehicleStateOf(v) == UntamedVehicleState.New), nUpdate = found.vehicles.Count(v => VehicleStateOf(v) == UntamedVehicleState.Update);
                int nDone = found.vehicles.Count - nNew - nUpdate;
                OuUi.Text(found.vehicles.Count == 0 ? "UNTAMED VEHICLES  ·  NONE FOUND"
                          : $"UNTAMED VEHICLES ON YOUR DISC  ·  {found.vehicles.Count}  ·  {nNew} NOT IMPORTED YET  ·  {nUpdate} NEED AN UPDATE  ·  {nDone} ALREADY IMPORTED", "mxa-dir-header", scroll.contentContainer).style.whiteSpace = WhiteSpace.Normal;
                if (vehiclesBlocked != null) OuUi.Text(vehiclesBlocked, "mxa-error", scroll.contentContainer).style.whiteSpace = WhiteSpace.Normal;
                else
                {
                    string root = UntamedVehicles.Root(UntamedVehiclesContent(out _));
                    OuUi.Text("Each becomes a garage card under UNTAMED: the trophy trucks race in the Pro 2 Truck class, the buggies in the Super Buggy class. Converted from your own disc and your Reflex game files, as new files in " + root + ".",
                              "mxa-note", scroll.contentContainer).style.whiteSpace = WhiteSpace.Normal;
                }
                foreach (var (family, head) in new[] { ("trophy", "TROPHY TRUCKS"), ("buggy", "OFFROAD BUGGIES") })
                {
                    var group = found.vehicles.Where(v => v.family == family).ToList();
                    if (group.Count == 0) continue;
                    OuUi.Text($"{head} ({group.Count})", "mxa-dir-header", scroll.contentContainer);
                    foreach (var v in group)
                    {
                        var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                        row.name = "ou-untamed-vehicle-" + v.slug;
                        var c = OuUi.Div("ou-cache-copy", row);
                        var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
                        var st = VehicleStateOf(v);
                        string state = st == UntamedVehicleState.New ? "NOT IMPORTED YET" : st == UntamedVehicleState.Update ? "IMPORTED BY AN OLDER IMPORTER, OR NOT WHOLE  ·  IMPORTING REPLACES IT" : "ALREADY IMPORTED  ·  TICK TO IMPORT IT AGAIN";
                        OuUi.Text($"{state}  ·  {v.ClassName} IN THE {UntamedVehicleClass(v)} CLASS", "ou-card-sub ou-cache-sub", c).style.whiteSpace = WhiteSpace.Normal;
                        var source = v; string slug = v.slug;
                        void Title() => title.text = (vehiclesBlocked == null ? (_untamedVehiclesChosen.Contains(slug) ? "☑  " : "☐  ") : "✕  ") + UntamedVehicleLabel(source);
                        Title();
                        if (vehiclesBlocked == null)
                        {
                            OuUi.Item(row, () => { if (!_untamedVehiclesChosen.Remove(slug)) _untamedVehiclesChosen.Add(slug); Title(); Count(); });
                            if (first == null) first = row;
                        }
                    }
                }
                if (found.tracks.Count > 0) OuUi.Text($"TRACKS  ·  {ready} OF {found.tracks.Count} READY", "mxa-dir-header", scroll.contentContainer);
            }
            foreach (var t in found.tracks)
            {
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-untamed-track-" + t.known.shortName;
                var c = OuUi.Div("ou-cache-copy", row);
                var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
                string blocked = UntamedBlocked(t);
                // installed already: marked, and not chosen unless the player chooses it
                string state = t.imported != null && t.outdated ? $"IMPORTED BY AN OLDER VERSION (Mods/Tracks/{t.imported})  ·  IMPORT IT AGAIN TO UPDATE IT (REPLACES IT)"
                             : t.imported != null ? $"IMPORTED (Mods/Tracks/{t.imported})  ·  CHOOSE IT TO IMPORT IT AGAIN (REPLACES IT)"
                             : t.handInstalled.Count > 0 ? $"INSTALLED BY HAND (Mods/Tracks/{t.handInstalled[0]})  ·  CHOOSE IT TO IMPORT A NEW COPY; THE OLDER ONE STAYS AS IT IS"
                             : "READY";
                OuUi.Text(blocked ?? $"{UntamedKindLabel(t.known)}  ·  {OpenWorldCache.SizeText(t.bytes)}  ·  {state}",
                          blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
                var source = t; string shortName = t.known.shortName;
                void Title() => title.text = (blocked == null ? (_untamedChosen.Contains(shortName) ? "☑  " : "☐  ") : "✕  ") + source.Label.ToUpperInvariant();
                Title();
                if (blocked == null)
                {
                    OuUi.Item(row, () => { if (!_untamedChosen.Remove(shortName)) _untamedChosen.Add(shortName); Title(); Count(); });
                    if (first == null) first = row;
                }
            }
            if (found.unsupported.Count > 0)
                OuUi.Text("NOT SUPPORTED YET:  " + string.Join(", ", found.unsupported.Select(UntamedImporter.UnsupportedName)),
                          "mxa-note", scroll.contentContainer).style.whiteSpace = WhiteSpace.Normal;
            import = OuUi.Button("IMPORT", "mxa-start", BeginUntamedImport, buttons); import.name = "ou-untamed-import";
            OuUi.Button("ALL", "mxa-secondary", () => { foreach (var t in found.tracks) if (UntamedBlocked(t) == null) _untamedChosen.Add(t.known.shortName); _untamedMusicChosen = _untamedMusic != null && UntamedMusicBlocked == null; _untamedGearChosen = UntamedGearBlocked == null; _untamedSoundsChosen = UntamedSoundsBlocked == null;
                                                         if (vehiclesBlocked == null) foreach (var v in found.vehicles) _untamedVehiclesChosen.Add(v.slug); ShowUntamedTracks(); }, buttons).name = "ou-untamed-all";
            OuUi.Button("NONE", "mxa-secondary", () => { _untamedChosen.Clear(); _untamedMusicChosen = false; _untamedGearChosen = false; _untamedSoundsChosen = false; _untamedVehiclesChosen.Clear(); ShowUntamedTracks(); }, buttons).name = "ou-untamed-none";
            OuUi.Button("BACK", "mxa-secondary", ShowUntamedSources, buttons).name = "ou-untamed-other";
            Count();
            _nav.OnCancel = () => { ShowUntamedSources(); return true; };
            _nav.DefaultItem = () => import.enabledInHierarchy ? import : first ?? import;
            Hints((OuUi.KeySubmit, "CHOOSE"), (OuUi.KeyCancel, "BACK"));
            _nav.Focus(first ?? import);
        }

        void ShowUntamedResults(bool cancelled)
        {
            Clear(Screen.Install, "import");
            var box = OuUi.Div("mxa-panel mxa-install mxa-library ou-full", _layer);
            box.name = "ou-untamed-results";
            OuUi.Text("UNTAMED IMPORT", "mxa-screen-title", box);
            var results = _untamedResult != null ? _untamedResult.tracks : new List<UntamedTrackResult>();
            int ok = results.Count(r => r.Ok);
            string folder = _untamedResult?.tracksFolder ?? TrackMods.Folder;
            string into = folder != null ? Path.Combine(folder, UntamedImporter.TracksSubfolder) : "Mods/Tracks/" + UntamedImporter.TracksSubfolder;
            string listed = "They are listed in FREE RIDE and in RACE under MX vs ATV Untamed.";
            var mr = _untamedMusicResult; var gr = _untamedGearResults;
            int gok = gr?.Count(r => r.ok) ?? 0;
            string gearLine = gr == null ? null : gok == gr.Count ? $"{gr.Sum(r => r.pieces)} pieces of rider gear installed: GARAGE > RIDER lists them in each gear type." : $"{gok} of {gr.Count} rider gear models installed.";
            { string soundsLine = UntamedSoundsLine(); if (soundsLine != null) gearLine = gearLine == null ? soundsLine : soundsLine + " " + gearLine; }
            var sr = _untamedSoundResults;
            var vr = _untamedVehicleResults ?? new List<UntamedVehicleResult>();
            int vok = vr.Count(r => r.ok);
            string garage = vok == 1 ? "The garage lists it under UNTAMED." : "The garage lists them under UNTAMED.";
            string vehiclesHead = vr.Count == 0 ? "" : vok == vr.Count ? $"{vok} {(vok == 1 ? "vehicle" : "vehicles")} installed. " + garage
                                : $"{vok} of {vr.Count} vehicles installed." + (vok > 0 ? " " + garage : "");
            string head = cancelled ? "Import cancelled. What was in progress was removed" + (ok + vok > 0 ? $"; the {ok + vok} finished before {(ok + vok == 1 ? "stays" : "stay")} installed." : ".")
                        : _untamedError != null ? "Import stopped: " + _untamedError.Message
                        : results.Count == 0 ? string.Join(" ", new[] { mr == null ? null : mr.Ok ? "The soundtrack is in your music." : "The soundtrack was not imported.", vehiclesHead.Length > 0 ? vehiclesHead : null, gearLine }.Where(x => x != null))
                        : (ok == results.Count ? $"{ok} {(ok == 1 ? "track" : "tracks")} installed. " + listed
                        : $"{ok} of {results.Count} tracks installed." + (ok > 0 ? " " + listed : "")) + (vehiclesHead.Length > 0 ? " " + vehiclesHead : "") + (gearLine != null ? " " + gearLine : "");
            bool bad = cancelled || _untamedError != null || ok < results.Count || vok < vr.Count || (mr != null && !mr.Ok) || (gr != null && gok < gr.Count) || (sr != null && sr.Any(r => !r.ok));
            OuUi.Text(head, bad ? "mxa-error" : "mxa-install-text", box).style.whiteSpace = WhiteSpace.Normal;
            if (ok > 0) OuUi.Text("Installed in " + into + ".", "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            var older = results.Where(r => r.Ok).SelectMany(r => r.olderCopies).ToList();
            if (older.Count > 0)
                OuUi.Text((older.Count == 1 ? "An older copy installed by hand is still there and was not changed: " : "Older copies installed by hand are still there and were not changed: ") +
                          string.Join(", ", older.Select(o => "Mods/Tracks/" + o)) + ". It is listed under CUSTOM TRACKS; you can delete the older " + (older.Count == 1 ? "folder" : "folders") + " yourself.",
                          "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("mxa-library-list"); box.Add(scroll); ImportGrid(scroll);
            if (mr != null)
            {
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-untamed-result-music";
                var c = OuUi.Div("ou-cache-copy", row);
                OuUi.Text((mr.Ok ? "✓  " : "✕  ") + "SOUNDTRACK  ·  " + UntamedImporter.Songs.Length + " SONGS", "mxa-track-name ou-cache-name", c);
                OuUi.Text(GameMusicDetail(mr, ReflexSongLibrary.SoundtrackUntamed), mr.state == ReflexGameMusicState.Failed ? "mxa-error" : "ou-card-sub ou-cache-sub", c).style.whiteSpace = WhiteSpace.Normal;
            }
            UntamedSoundsResultRow(scroll.contentContainer);
            if (gr != null)
            {
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-untamed-result-gear";
                var c = OuUi.Div("ou-cache-copy", row);
                OuUi.Text((gok == gr.Count ? "✓  " : "✕  ") + "RIDER GEAR", "mxa-track-name ou-cache-name", c);
                OuUi.Text($"{gr.Sum(r => r.pieces)} PIECES OF {gok} MODELS  ·  " + string.Join("  ·  ", gr.Where(r => r.ok).GroupBy(r => r.model.slot).Select(g => g.Sum(x => x.pieces) + " " + UntamedGearSlotName(g.Key)))
                    + (_untamedGearEnhancer != null ? "  ·  TEXTURES ENLARGED UP TO 4X " + _untamedGearEnhancer : "")
                    + "  ·  " + OpenWorldCache.SizeText(gr.Sum(r => r.bytes)) + $"  ·  {gr.Sum(r => r.seconds):0} S  ·  " + UntamedGear.Folder
                    + (gok < gr.Count ? "  ·  NOT CONVERTED: " + string.Join(", ", gr.Where(r => !r.ok).Take(6).Select(r => r.model.Title + " (" + r.error + ")")) : ""),
                    gok == gr.Count ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
            }
            if (vr.Count > 0)
            {   // the vehicles: where each went and what it rides as, or why it did not get in
                OuUi.Text($"UNTAMED VEHICLES  ·  {vok} OF {vr.Count} INSTALLED", "mxa-dir-header", scroll.contentContainer).style.whiteSpace = WhiteSpace.Normal;
                foreach (var r in vr)
                {
                    var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                    row.name = "ou-untamed-result-vehicle-" + r.vehicle.slug;
                    var c = OuUi.Div("ou-cache-copy", row);
                    OuUi.Text((r.ok ? "✓  " : "✕  ") + UntamedVehicleLabel(r.vehicle), "mxa-track-name ou-cache-name", c);
                    string detail = r.ok ? $"{r.vehicle.ClassName}  ·  RIDES AS THE {(r.ridesAsName ?? UntamedVehicleClass(r.vehicle)).ToUpperInvariant()}"
                                           + (r.physics ? " WITH ITS OWN UNTAMED PHYSICS" : " WITH THAT VEHICLE'S PHYSICS") + $"  ·  {OpenWorldCache.SizeText(r.bytes)}  ·  {r.seconds:0.0} S  ·  {UntamedVehicles.Folder}/{r.vehicle.slug}"
                                  : r.error == "Cancelled" ? "CANCELLED  ·  NOT INSTALLED" : string.IsNullOrEmpty(r.error) ? "Not installed" : r.error;
                    OuUi.Text(detail, r.ok || r.error == "Cancelled" ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
                }
            }
            foreach (var r in results)
            {
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-untamed-result-" + r.shortName;
                var c = OuUi.Div("ou-cache-copy", row);
                OuUi.Text((r.Ok || r.state == UntamedImportState.AlreadyImported ? "✓  " : "✕  ") + r.displayName.ToUpperInvariant(), "mxa-track-name ou-cache-name", c);
                string detail;
                switch (r.state)
                {
                    case UntamedImportState.Imported:
                        detail = $"{UntamedKindLabel(r.known)}  ·  {OpenWorldCache.SizeText(r.bytes)}  ·  {r.seconds:0} S  ·  Mods/Tracks/{r.folder}"
                                 + (r.replaced ? "  ·  REPLACED THE TRACK IMPORTED BEFORE" : "")
                                 + (r.olderCopies.Count > 0 ? "  ·  THE COPY INSTALLED BY HAND IS STILL THERE (" + string.Join(", ", r.olderCopies) + ")" : "")
                                 + (r.testedBuild ? "" : "  ·  ITS FILES DIFFER FROM THE TESTED BUILD");
                        break;
                    case UntamedImportState.AlreadyImported: detail = "ALREADY IMPORTED  ·  Mods/Tracks/" + r.folder; break;
                    case UntamedImportState.Cancelled: detail = "CANCELLED  ·  NOT INSTALLED"; break;
                    default: detail = string.IsNullOrEmpty(r.error) ? "Not installed" : r.error; break;
                }
                OuUi.Text(detail, r.state == UntamedImportState.Failed ? "mxa-error" : "ou-card-sub ou-cache-sub", c).style.whiteSpace = WhiteSpace.Normal;
            }
            var buttons = OuUi.Div("mxa-install-buttons", box);
            var done = OuUi.Button("DONE", "mxa-start", LeaveUntamed, buttons);
            done.name = "ou-untamed-done";
            OuUi.Button("MORE TRACKS", "mxa-secondary", () => { if (_untamedFound != null) ShowUntamedTracks(); else ShowUntamedSources(); }, buttons).name = "ou-untamed-more";
            if (ok > 0) OuUi.Button("OPEN TRACKS FOLDER", "mxa-secondary", TrackMods.OpenFolder, buttons).name = "ou-untamed-open";
            if (mr != null && mr.Ok) OuUi.Button("OPEN MUSIC FOLDER", "mxa-secondary", ReflexCustomMusic.OpenFolder, buttons).name = "ou-untamed-open-music";
            _nav.OnCancel = () => { LeaveUntamed(); return true; };
            _nav.DefaultItem = () => done;
            Hints((OuUi.KeySubmit, "SELECT"), (OuUi.KeyCancel, "BACK"));
            _nav.Focus(done);
        }
    }
}
