// GAME LIBRARY  ·  MX vs ATV UNLEASHED: the tracks of the player's own MX vs ATV Unleashed (the PC game, or an Open Unleashed install) imported
// as levels of the game library by the in-client converter (Content/UnleashedImport; plan: core/plan/UNLEASHED_IMPORT.md).
//   folder    the whole screen (OpenShell.ImportPages.cs): what to open on the left, the folder browser on the right (FolderPane; a
//             gamepad works): the game folder, its Game Files folder or the data folder (the one that holds Nat01.pak, SX01.pak ...);
//             USE THIS FOLDER. The folder used last is kept in the client save
//   tracks    the folder is read on a worker thread (UnleashedImporter.Scan: which of the catalogue's 64 locations it has, which the
//             library has already) and listed by category: choose them, IMPORT n TRACKS. Ready ones are chosen; one installed already
//             is marked and not chosen: choosing it imports it again (replaces it). Freestyle arenas and machine challenge courses
//             are Free Ride maps (no lap race)
//   gear      the folder's rider gear (Content/UnleashedImport/UnleashedGear.cs: every helmet, pair of goggles, suit and pair of boots of the
//             game, 279 pieces in 60 models, read from data\common.pak beside the tracks' paks) is one more row above the tracks: chosen when
//             a model is new, was made by an older converter or with a lesser texture enhancer than this machine can run now
//             (UnleashedGear.GearState with UnGearEnhance.BestId); each model is converted into a "gear" mod folder beside the Reflex
//             game files, <content>/UnleashedGear/<slug> (REFLEX_UNLEASHED_GEAR_DIR: another folder named UnleashedGear, tests), its
//             textures enlarged 4x by the enhancer made on the main thread before the worker starts (UnGearEnhance.Create: the GPU,
//             else the CPU network, else the classic upscale), before the tracks; RxGear.Refresh() so GARAGE > RIDER lists the pieces
//   sounds    the folder's four bike engine sets (data\Aud.pak) are one more row, above the rider gear: OpenShell.UnleashedEngineSounds.cs
//   music     the folder's soundtrack (data\Aud.pak, the 20 jukebox songs) is one more row, above the engine sounds, into the music folder
//             (Mods/Music/MX vs ATV Unleashed): OpenShell.UnleashedMusic.cs
//   import    the chosen tracks converted, packed and installed one after another on a worker thread (UnleashedImporter.Import: the
//             current track and its step, a bar for the track and one for the whole import, CANCEL), then each track's result;
//             RxFiles.Reset() / ReflexEvents.Refresh() / OpenContent.Reset() so FREE RIDE and RACE list them at once. The Unleashed
//             folder and the Reflex game files are only read; the tracks are new files in the game files' Tracks folder.
//   leaving   the shell destroyed while a scan or an import runs (a ride starts, the game quits) cancels it (StopUnleashedImport); what an
//             import that did not end left in the game files is removed when the shell first starts (CleanUnleashedStaging) and by a scan
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Reflex.Port.Content;
using Reflex.Port.Content.UnleashedImport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The folder used last is kept between sessions (the client save), as the Alive import keeps its sources.
        const string UnleashedFolderKey = "UnleashedImport.Folder", UnleashedDiscKey = "UnleashedImport.Disc";
        /// The screens below serve two sources: the PC game's folder (MX vs ATV Unleashed) and a PS2 or Xbox disc image (MX Unleashed, the
        /// game before it: same engine, its tracks converted by the same code through MxuVolume). True: the disc image.
        bool _unleashedDisc;
        string UnleashedGame => _unleashedDisc ? "MX Unleashed" : "MX vs ATV Unleashed";
        string UnleashedNone => _unleashedDisc ? "No MX Unleashed disc here: open the folder that holds your own disc's image (.iso), or your Xbox game's folder (default.xbe)."
                                               : "No MX vs ATV Unleashed tracks here: open the game folder, its Game Files folder or its data folder.";
        string _unleashedDir;
        UnleashedSources _unleashedFound;
        /// The tracks chosen for the import (their level names).
        readonly HashSet<string> _unleashedChosen = new HashSet<string>(StringComparer.Ordinal);
        Task _unleashedTask; CancellationTokenSource _unleashedCancel;
        string _unleashedStatus = "";
        UnleashedProgress _unleashedProgress;
        /// The progress screen: the step, the bar of the track in progress; importing, the whole import's line and bar.
        Label _unleashedStatusLabel, _unleashedAllLabel; VisualElement _unleashedFill, _unleashedAllFill;
        Exception _unleashedError; string _unleashedNotice;
        bool _unleashedImporting; UnleashedImportResult _unleashedResult;
        /// The running import's tracks (0: the rider gear alone) and whether it imports the rider gear.
        int _unleashedImportTracks; bool _unleashedImportGear, _unleashedImportSounds, _unleashedImportMusic;
        /// The folder's rider gear models (null: none found, or not read), whether its row is chosen, and its import's results.
        List<UnleashedGearModel> _unleashedGear; bool _unleashedGearChosen; List<UnleashedGearResult> _unleashedGearResults;
        /// How the running / last gear import enlarged its textures (GearEnhancerName), for its results.
        string _unleashedGearEnhancer;
        /// The level the rider gear's progress carries (UnleashedProgress.level).
        const string UnleashedGearLevel = "Gear";
        bool UnleashedBusy => _unleashedTask != null && !_unleashedTask.IsCompleted;
        public bool UnleashedScanRunning => UnleashedBusy && !_unleashedImporting;
        public bool UnleashedImportRunning => UnleashedBusy && _unleashedImporting;
        /// The last scan's tracks (null before / during a scan or an import; tests read them).
        public IReadOnlyList<UnleashedTrackSource> UnleashedTracks => UnleashedBusy ? null : _unleashedFound?.tracks;
        /// The last import's per-track results (null before / during one; tests read them).
        public IReadOnlyList<UnleashedTrackResult> UnleashedResults => UnleashedBusy ? null : _unleashedResult?.tracks;

        /// The library tile (ShowLibrary): how many Unleashed tracks are installed, IMPORT.
        void UnleashedLibraryCard(VisualElement grid)
        {
            UnleashedLibraryCard(grid, false);
            UnleashedLibraryCard(grid, true);   // MX UNLEASHED (PS2 or Xbox disc image)
        }

        void UnleashedLibraryCard(VisualElement grid, bool disc)
        {
            string problem = UnleashedImporter.LibraryProblem(ReflexInstall.Dir);
            int installed = 0;
            try { installed = UnleashedLevels.All.Count(x => x.level.StartsWith("UNL_Mxu", StringComparison.Ordinal) == disc); } catch (Exception) { }
            var have = new List<string>();
            if (installed > 0) have.Add($"{installed} {(installed == 1 ? "TRACK" : "TRACKS")}");
            if (!disc)
            {
                int gear = 0;
                try { gear = RxGear.All.Count(p => p.rig == RxGear.RigUnleashed); } catch (Exception) { }
                if (gear > 0) have.Add($"{gear} GEAR PIECES");
                int sounds = 0;
                try { sounds = UnleashedEngineSets.All.Count; } catch (Exception) { }
                if (sounds > 0) have.Add($"{sounds} ENGINE {(sounds == 1 ? "SOUND" : "SOUNDS")}");
            }
            LibraryTile(grid, disc ? "PS2 OR XBOX  ·  DISC IMAGE OR XBOX FOLDER" : "PC  ·  GAME FOLDER", disc ? "MX UNLEASHED" : "MX vs ATV UNLEASHED",
                        disc ? "Its nationals, supercross tracks and free ride maps." : "Its nationals, supercross and supermoto tracks, freestyle arenas, machine challenge courses, rider gear and bike engine sounds.", problem,
                        have, disc ? "ou-library-mxu-state" : "ou-library-unleashed-state", UnleashedImportRunning ? "IMPORT IN PROGRESS" : UnleashedScanRunning ? "CHECK IN PROGRESS" : "IMPORT",
                        disc ? "ou-library-mxu-import" : "ou-library-unleashed-import",
                        () =>
                        {
                            if (UnleashedBusy) { ShowUnleashedProgress(); return; }
                            if (_unleashedDisc != disc) { _unleashedDisc = disc; _unleashedDir = null; _unleashedFound = null; _unleashedResult = null; _unleashedGear = null; _unleashedSounds = null; _unleashedMusic = null; _unleashedChosen.Clear(); }
                            ShowUnleashedSources();
                        }, problem == null || UnleashedBusy, out _);
        }

        // --------------------------------------------------------------------------------------------- the folder

        public void ShowUnleashedSources()
        {
            Clear(Screen.Install, "import");
            SetBackground(null);
            DriveScanner.Default.BeginRefresh();
            if (string.IsNullOrEmpty(_unleashedDir)) _unleashedDir = Options.ReflexSave.GetString(_unleashedDisc ? UnleashedDiscKey : UnleashedFolderKey, "");   // (the folder used last)
            if (string.IsNullOrEmpty(_unleashedDir) || !ReflexFs.Within(2500, () => Directory.Exists(_unleashedDir), out _))
                _unleashedDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var box = FullPage("ou-unleashed-sources", _unleashedDisc ? "MX UNLEASHED  ·  CHOOSE YOUR DISC IMAGE" : "MX vs ATV UNLEASHED  ·  CHOOSE YOUR GAME FOLDER");
            FullColumns(box, out var side, out var main);
            var buttons = OuUi.Div("mxa-install-buttons", box);
            SideText(_unleashedDisc ? "Open the folder that holds the image of your own MX Unleashed disc (PlayStation 2 or Xbox, .iso) and choose the image, or press USE THIS FOLDER. The files of the Xbox disc work too: open the folder with default.xbe in it and press USE THIS FOLDER." : "Open the folder of your own MX vs ATV Unleashed (the PC game), or your Open Unleashed install, and press USE THIS FOLDER.", side);
            if (!_unleashedDisc) SideText("The game folder, its Game Files folder or its data folder (the one that holds Nat01.pak, SX01.pak ...) all work.", side, "mxa-note");
            OuUi.Text("THE OPEN FOLDER", "mxa-dir-header", side);
            var status = SideText("", side, "mxa-install-status"); status.name = "ou-unleashed-status";
            SideText("Your files are only read. Nothing in them is changed.", side, "mxa-note");
            string notice = _unleashedNotice; _unleashedNotice = null;
            var pane = BuildFolderPane(main, "ou-unleashed-path", _unleashedDir, new FolderPane
            {
                folderMark = d => LooksLikeUnleashedFolder(d) ? (_unleashedDisc ? "✓ MX UNLEASHED" : "✓ UNLEASHED") : null,
                // the disc image itself is listed too; choosing it reads it
                fileShown = _unleashedDisc ? f => f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) : (Func<string, bool>)null,
                add = _unleashedDisc ? f => { string d = Path.GetDirectoryName(f); if (LooksLikeUnleashedFolder(d)) { _unleashedDir = d; BeginUnleashedScan(); } else { status.text = UnleashedNone; status.RemoveFromClassList("mxa-ok"); OuSound.Play("Locked"); } } : (Action<string>)null,
                opened = d =>
                {
                    _unleashedDir = d;
                    bool ok = LooksLikeUnleashedFolder(d);
                    string image = null;
                    bool xbox = false;
                    if (ok && _unleashedDisc) { try { string at = UnleashedImporter.DiscImage(d); xbox = Directory.Exists(at); image = Path.GetFileName(at); } catch (Exception) { } }
                    status.text = ok ? (_unleashedDisc ? (xbox ? "✓  MX Unleashed Xbox game folder" : "✓  MX Unleashed disc image found here" + (image != null ? ": " + image : "")) : "✓  MX vs ATV Unleashed tracks found here") : UnleashedNone;
                    status.EnableInClassList("mxa-ok", ok);
                },
                // any drive letter, a network path; a pasted file (a pak, the game's exe) stands for its folder
                typedFileIsFolder = true,
                error = why => { status.text = why; status.RemoveFromClassList("mxa-ok"); },
            });
            var use = OuUi.Button("USE THIS FOLDER", "mxa-start", () =>
            {
                if (LooksLikeUnleashedFolder(_unleashedDir)) BeginUnleashedScan();
                else { status.text = UnleashedNone; status.RemoveFromClassList("mxa-ok"); OuSound.Play("Locked"); }
            }, buttons);
            use.name = "ou-unleashed-use";
            OuUi.Button("BACK", "mxa-secondary", LeaveUnleashed, buttons);
            if (notice != null) { status.text = notice; status.RemoveFromClassList("mxa-ok"); }
            DrivesChanged();
            ScreenUpdate = () => { if (DrivesChanged()) pane.Reload(); };
            _nav.OnCancel = () => { LeaveUnleashed(); return true; };
            _nav.DefaultItem = () => use;
            Hints((OuUi.KeySubmit, "OPEN / SELECT"), (OuUi.KeyCancel, "BACK"));
            _nav.Focus(LooksLikeUnleashedFolder(_unleashedDir) ? use : (pane.First ?? use));
        }

        /// Back to the library.
        void LeaveUnleashed()
        {
            if (UnleashedBusy) return;
            _unleashedFound = null;
            ShowLibrary(_libraryFromMain);
        }

        /// The shell goes (a ride starts, the game quits) while a scan or an import runs: cancelled, so no track is converted behind a
        /// ride (OnDestroy). The import ends within moments, removes the track in progress and its staging folder; the tracks finished
        /// before stay.
        void StopUnleashedImport()
        {
            try { _unleashedCancel?.Cancel(); } catch (ObjectDisposedException) { }
        }

        static bool s_unleashedStagingChecked;
        /// Once a run, when the shell first starts: what an Unleashed import that did not end left in the game files (the game was closed,
        /// or crashed, while it ran: a hidden staging folder, an archive on its way into Tracks) is removed on a worker thread. A staging
        /// folder whose lock is held belongs to an import that is running and stays (UnleashedImporter.CleanStaging).
        void CleanUnleashedStaging()
        {
            if (s_unleashedStagingChecked) return;
            s_unleashedStagingChecked = true;
            string library = ReflexInstall.Dir;   // (main thread: the game folder comes from Unity's paths and settings)
            if (UnleashedImporter.LibraryProblem(library) != null) return;
            Task.Run(() =>
            {
                try { UnleashedImporter.CleanStaging(library, s => Debug.Log("[OpenReflex] " + s)); }
                catch (Exception ex) { Debug.LogWarning("[OpenReflex] Unleashed import, staging folders: " + ex.Message); }
            });
        }

        /// A folder the importer finds Unleashed tracks in: the game folder, its Game Files folder or the data folder (cheap: names only).
        bool LooksLikeUnleashedFolder(string d)
        {
            try { return _unleashedDisc ? UnleashedImporter.DiscImage(d) != null : UnleashedImporter.DataFolder(d) != null; }
            catch (Exception) { return false; }
        }

        /// Where the rider gear installs: the content folder whose UnleashedGear folder takes it (the Reflex game files'; REFLEX_UNLEASHED_GEAR_DIR
        /// names another UnleashedGear folder, tests: its parent), null with the reason. Main thread (the game files' folder).
        static string UnleashedGearContent(out string problem)
        {
            problem = null;
            string env = Environment.GetEnvironmentVariable(UnleashedGear.TestFolderEnv);
            if (!string.IsNullOrEmpty(env))
            {
                string full = Path.GetFullPath(env).TrimEnd('/', '\\');
                if (string.Equals(Path.GetFileName(full), UnleashedGear.Folder, StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(full);
                problem = UnleashedGear.TestFolderEnv + " names " + env + ": the import installs only into a folder named " + UnleashedGear.Folder;
                return null;
            }
            if (string.IsNullOrEmpty(ReflexInstall.Dir)) { problem = "Needs your MX vs ATV Reflex game files: the rider gear is installed beside them"; return null; }
            return ReflexInstall.Dir;
        }
        /// Why the rider gear's row can't be chosen (null: it can). Main thread.
        string UnleashedGearBlocked
        {
            get
            {
                if (_unleashedGear == null || _unleashedGear.Count == 0) return "No rider gear was found (data\\" + UnleashedGear.PakName + ")";
                UnleashedGearContent(out string problem); return problem;
            }
        }
        bool UnleashedGearWanted => _unleashedGearChosen && UnleashedGearBlocked == null;
        /// The rider gear's pieces that can be converted (one whose texture is not in common.pak: not).
        static int UnleashedGearPieces(IEnumerable<UnleashedGearModel> models) => models.Sum(g => g.pieces.Count(p => p.problem == null));
        static string UnleashedGearSlotName(string slot) => slot == "jersey" ? "SUITS (JERSEY + PANTS)" : slot == "boots" ? "BOOTS" : slot == "goggles" ? "GOGGLES" : "HELMETS";
        /// What the progress names a gear texture enhancer by (the Unleashed and the Untamed rider gear imports).
        static string GearEnhancerName(IUnGearEnhancer e) => e is UnGearEnhancerGpu ? "ON THE GPU" : e is UnGearEnhancerCpu ? "ON THE CPU" : "CLASSIC UPSCALE (NO GPU FOUND)";

        // --------------------------------------------------------------------------------------------- scan / import (worker thread)

        void BeginUnleashedScan()
        {
            if (UnleashedBusy || string.IsNullOrEmpty(_unleashedDir)) return;
            _unleashedFound = null; _unleashedError = null; _unleashedImporting = false; _unleashedGear = null; _unleashedSounds = null; _unleashedMusic = null;
            _unleashedCancel = new CancellationTokenSource();
            string picked = _unleashedDir; var token = _unleashedCancel.Token;
            // the folder is kept at once (the client save), so the picker opens there next time even if this scan fails or is cancelled
            try { Options.ReflexSave.SetString(_unleashedDisc ? UnleashedDiscKey : UnleashedFolderKey, picked); Options.ReflexSave.Save(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Unleashed folder not saved: " + e.Message); }
            string library = ReflexInstall.Dir;   // (main thread: the game folder comes from Unity's paths and settings)
            string soundsContent = UnleashedSoundsContent(out _), musicFolder = MusicFolderOrNull();
            _unleashedStatus = _unleashedDisc ? "Reading your disc…" : "Reading your Unleashed folder…";
            bool disc = _unleashedDisc;
            _unleashedTask = Task.Run(() =>
            {
                // what an import that did not end left in the game files (the game closed, a crash): its staging folder goes now
                try { if (UnleashedImporter.LibraryProblem(library) == null) UnleashedImporter.CleanStaging(library, s => Debug.Log("[OpenReflex] " + s)); }
                catch (Exception ex) { Debug.LogWarning("[OpenReflex] Unleashed import, staging folders: " + ex.Message); }
                var found = UnleashedImporter.Scan(picked, library, token, disc);
                // the rider gear (data\common.pak beside the tracks' paks; it needs nothing of the Reflex game files to be read). The PC
                // game's only: MX Unleashed (a disc) has no gear import
                if (!disc && found.dataDir != null)
                {
                    _unleashedStatus = "Checking the rider gear…";
                    try { using (var pak = UnleashedGear.OpenCommon(found.dataDir)) _unleashedGear = UnleashedGear.FindGear(pak, token); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { _unleashedGear = null; Debug.LogWarning("[OpenReflex] Unleashed rider gear: " + ex.Message); }
                    _unleashedStatus = "Checking the engine sounds…";
                    UnleashedSoundsScan(found.dataDir, soundsContent, token);
                    _unleashedStatus = "Checking the soundtrack…";
                    UnleashedMusicScan(found.dataDir, musicFolder, token);
                }
                _unleashedFound = found;
            }, token);
            ShowUnleashedProgress();
        }

        void BeginUnleashedImport()
        {
            if (UnleashedBusy || _unleashedFound == null) return;
            string library = ReflexInstall.Dir;   // (main thread)
            var found = _unleashedFound;
            var chosen = found.tracks.Where(t => t.Ok && _unleashedChosen.Contains(t.level)).ToList();
            if (library == null) chosen.Clear();
            string gearContent = UnleashedGearContent(out _);
            var gear = UnleashedGearWanted && gearContent != null ? _unleashedGear.Where(g => g.pieces.Any(p => p.problem == null)).ToList() : null;
            string soundsContent = UnleashedSoundsContent(out _);
            var sounds = UnleashedSoundsWanted && soundsContent != null ? UnleashedSoundsReady() : null;
            if (sounds != null && sounds.Count == 0) sounds = null;
            string musicFolder = MusicFolderOrNull(), ffmpeg = FfmpegBinkSource.Relocate();
            var song = UnleashedMusicWanted && musicFolder != null && ffmpeg != null ? _unleashedMusic : null;
            if (chosen.Count == 0 && (gear == null || gear.Count == 0) && sounds == null && song == null) return;
            _unleashedCancel = new CancellationTokenSource(); _unleashedResult = null; _unleashedGearResults = null; _unleashedSoundResults = null; _unleashedMusicResult = null; _unleashedError = null; _unleashedImporting = true; _unleashedProgress = null;
            var token = _unleashedCancel.Token;
            var options = new UnleashedImportOptions { freeBytes = ReflexAssetImport.FreeBytes, log = s => Debug.Log("[OpenReflex] " + s) };
            _unleashedStatus = "Starting…";
            if (chosen.Count > 0) Debug.Log("[OpenReflex] Unleashed import: " + string.Join(", ", chosen.Select(c => c.level)) + " -> " + Path.Combine(library, ReflexDataPack.TracksDir) + " (from " + (found.disc ?? found.dataDir) + ")");
            // the texture enhancer: made here, on the main thread (it loads its network and, with a GPU, runs its tiles on this thread)
            IUnGearEnhancer enhancer = null;
            if (gear != null)
            {
                enhancer = UnGearEnhance.Create();
                _unleashedGearEnhancer = GearEnhancerName(enhancer);
                Debug.Log("[OpenReflex] Unleashed import: the rider gear -> " + UnleashedGear.GearRoot(gearContent) + ", textures " + enhancer.Id + " " + GearEnhancerName(enhancer).ToLowerInvariant());
            }
            int soundSteps = sounds != null ? 1 : 0, musicSteps = song != null ? 1 : 0, gearSteps = gear != null ? 1 : 0, steps = chosen.Count + gearSteps + soundSteps + musicSteps;
            int beforeGear = soundSteps + musicSteps;
            _unleashedImportTracks = chosen.Count; _unleashedImportGear = gear != null; _unleashedImportSounds = sounds != null; _unleashedImportMusic = song != null;
            string dataDir = found.dataDir;
            _unleashedTask = Task.Run(() =>
            {
                // the engine sounds first (a second or two), the soundtrack (about a minute), the rider gear (about a minute with a GPU), then
                // the tracks (minutes each)
                UnleashedSoundsImport(sounds, dataDir, soundsContent, steps, token);
                if (token.IsCancellationRequested) return;
                UnleashedMusicImport(song, dataDir, musicFolder, ffmpeg, soundSteps, steps, token);
                if (token.IsCancellationRequested) return;
                if (gear != null)
                {
                    int pieces = Math.Max(1, UnleashedGearPieces(gear)); string model = "";
                    string how = GearEnhancerName(enhancer);
                    void Report(string stage, float f) => Interlocked.Exchange(ref _unleashedProgress, new UnleashedProgress { level = UnleashedGearLevel, name = "MX vs ATV Unleashed rider gear", stage = stage, index = beforeGear, count = steps, track = f, overall = (beforeGear + f) / steps });
                    var counted = new UnGearCountingEnhancer { inner = enhancer, enhanced = n => Report($"{model}  ·  enhancing the textures 4x {how}  ·  {Math.Min(n, pieces)} of {pieces}", (float)n / pieces) };
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    using (var pak = UnleashedGear.OpenCommon(dataDir))
                        _unleashedGearResults = UnleashedGear.ImportGear(gear, pak, gearContent, what => { model = what.StartsWith("Converting ", StringComparison.Ordinal) ? what.Substring(11) : what; Report(what, _unleashedProgress?.track ?? 0f); }, counted, token);
                    var gpu = enhancer as UnGearEnhancerGpu;
                    Debug.Log($"[OpenReflex] Unleashed rider gear: {_unleashedGearResults.Count(r => r.ok)} of {gear.Count} models, {_unleashedGearResults.Sum(r => r.pieces)} pieces, {_unleashedGearResults.Sum(r => r.bytes) / 1048576.0:0.0} MB in {clock.Elapsed.TotalSeconds:0.0} s, textures {enhancer.Id}"
                        + (gpu != null ? $" ({gpu.GpuTiles} tiles on the GPU, {gpu.CpuTiles} on the CPU)" : "")
                        + string.Concat(_unleashedGearResults.Where(r => !r.ok).Take(8).Select(r => "; FAILED " + r.model.Title + ": " + r.error)));
                }
                if (chosen.Count == 0) return;
                token.ThrowIfCancellationRequested();   // (cancelled during the gear: no track is started)
                _unleashedResult = UnleashedImporter.Import(found, chosen, library, options, p =>
                {
                    p.index += gearSteps + beforeGear; p.count = steps; p.overall = (p.index + p.track) / steps;
                    Interlocked.Exchange(ref _unleashedProgress, p);
                }, token);
            }, token);
            ShowUnleashedProgress();
        }

        /// The running scan / import (CANCEL).
        void ShowUnleashedProgress()
        {
            Clear(Screen.Install, "import");
            var page = OuUi.Div("mxa-panel mxa-install ou-full", _layer);
            page.name = "ou-unleashed-progress";
            bool gearOnly = _unleashedImporting && _unleashedImportTracks == 0 && _unleashedImportGear;
            bool soundsOnly = _unleashedImporting && _unleashedImportTracks == 0 && !_unleashedImportGear && _unleashedImportSounds && !_unleashedImportMusic;
            bool musicOnly = _unleashedImporting && _unleashedImportTracks == 0 && !_unleashedImportGear && !_unleashedImportSounds && _unleashedImportMusic;
            OuUi.Text(musicOnly ? "IMPORTING THE UNLEASHED SOUNDTRACK" : soundsOnly ? "IMPORTING UNLEASHED ENGINE SOUNDS" : gearOnly ? "IMPORTING UNLEASHED RIDER GEAR" : _unleashedImporting ? "IMPORTING UNLEASHED TRACKS" : _unleashedDisc ? "CHECKING YOUR DISC IMAGE" : "CHECKING YOUR UNLEASHED FOLDER", "mxa-screen-title", page);
            var box = FullCentre(page);
            string library = ReflexInstall.Dir, gearInto = UnleashedGearContent(out _);
            gearInto = gearInto != null ? UnleashedGear.GearRoot(gearInto) : UnleashedGear.Folder;
            string source = _unleashedDisc ? "disc" : "Unleashed folder";
            OuUi.Text(musicOnly ? "Converting the songs of your Unleashed on this computer and writing them into " + Path.Combine(MusicFolderOrNull() ?? "Mods/Music", ReflexSongLibrary.Unleashed.folder) + ". Your Unleashed folder is only read. CANCEL leaves nothing behind."
                      : soundsOnly ? "Decoding the engine recordings and installing each set into " + Path.Combine(library ?? "", UnleashedEngineSounds.Folder) + ". Your Unleashed folder is only read." : gearOnly ? "Converting each gear model on this computer, its textures enlarged and cleaned up 4x, and installing it into " + gearInto + ". Your Unleashed folder is only read. CANCEL removes the model in progress; models finished before stay."
                      : _unleashedImporting ? "Converting " + (_unleashedImportGear ? "the rider gear (into " + gearInto + ") and " : "") + "each track on this computer and installing it into " + (library != null ? Path.Combine(library, ReflexDataPack.TracksDir) : "your game files") +
                                            ". Your " + source + " and your Reflex game files are only read. CANCEL removes the " + (_unleashedImportGear ? "model or track" : "track") + " in progress; those finished before stay."
                                          : _unleashedDisc ? "Looking for the tracks on your disc. Your files are only read." : "Looking for the tracks, the rider gear, the engine sounds and the soundtrack in your folder. Your files are only read.", "mxa-install-text", box).style.whiteSpace = WhiteSpace.Normal;
            _unleashedStatusLabel = OuUi.Text(_unleashedStatus, "mxa-install-status", box); _unleashedStatusLabel.style.whiteSpace = WhiteSpace.Normal;
            var bar = OuUi.Div("ou-progress", box);
            bar.name = "ou-unleashed-bar";
            _unleashedFill = OuUi.Div("ou-progress-fill", bar); OuTheme.Backdrop(_unleashedFill);
            _unleashedFill.style.width = Length.Percent(0);
            _unleashedAllLabel = null; _unleashedAllFill = null;
            if (_unleashedImporting)
            {   // the whole import under the track in progress
                _unleashedAllLabel = OuUi.Text("", "mxa-note", box); _unleashedAllLabel.style.whiteSpace = WhiteSpace.Normal;
                var all = OuUi.Div("ou-progress", box);
                all.name = "ou-unleashed-bar-all";
                _unleashedAllFill = OuUi.Div("ou-progress-fill", all); OuTheme.Backdrop(_unleashedAllFill);
                _unleashedAllFill.style.width = Length.Percent(0);
            }
            var cancel = OuUi.Button("CANCEL", "mxa-secondary", () => _unleashedCancel?.Cancel(), box);
            cancel.name = "ou-unleashed-cancel";
            _nav.DefaultItem = () => cancel; _nav.OnCancel = () => { _unleashedCancel?.Cancel(); return true; };
            Hints((OuUi.KeySubmit, "SELECT"), (OuUi.KeyCancel, "CANCEL"));
            _nav.Focus(cancel);
        }

        /// Called every frame (UpdateBuild): the worker's progress, then the tracks found or the import's results.
        void UpdateUnleashedImport()
        {
            if (_unleashedTask == null) return;
            if (!_unleashedTask.IsCompleted)
            {
                if (Current != Screen.Install || _layer.Q("ou-unleashed-progress") == null || _unleashedStatusLabel == null || _unleashedFill == null) return;
                var p = _unleashedImporting ? Interlocked.CompareExchange(ref _unleashedProgress, null, null) : null;
                if (p != null)
                {
                    _unleashedStatusLabel.text = (p.name ?? p.level ?? "").ToUpperInvariant() + "  ·  " + (p.stage ?? "").ToUpperInvariant();
                    _unleashedFill.style.width = Length.Percent(Mathf.Clamp01(p.track) * 100f);
                    if (_unleashedAllLabel != null) _unleashedAllLabel.text = $"{(p.level == UnleashedGearLevel ? "RIDER GEAR" : p.level == UnleashedSoundsLevel ? "ENGINE SOUNDS" : p.level == UnleashedMusicLevel ? "SOUNDTRACK" : "TRACK")} {p.index + 1} OF {p.count}  ·  {Mathf.Clamp01(p.overall) * 100f:0}% OF THE IMPORT";
                    if (_unleashedAllFill != null) _unleashedAllFill.style.width = Length.Percent(Mathf.Clamp01(p.overall) * 100f);
                }
                else _unleashedStatusLabel.text = _unleashedStatus;
                return;
            }
            var t = _unleashedTask; _unleashedTask = null; _unleashedCancel?.Dispose(); _unleashedCancel = null;
            if (t.IsFaulted) _unleashedError = t.Exception?.GetBaseException();
            bool cancelled = t.IsCanceled || _unleashedError is OperationCanceledException;
            if (_unleashedImporting)
            {
                _unleashedImporting = false;
                if (_unleashedResult != null && _unleashedResult.cancelled) cancelled = true;
                if (_unleashedGearResults != null && _unleashedGearResults.Any(r => r.error == "Cancelled")) cancelled = true;
                // the engine sounds: read again, so GARAGE > ENGINE SOUND lists them at once
                if (UnleashedSoundsFinished()) cancelled = true;
                // the soundtrack: the music folder read again, so the songs play from the next one on
                if (UnleashedMusicFinished()) cancelled = true;
                // the rider gear: read again, so GARAGE > RIDER lists the pieces at once
                if (_unleashedGearResults != null && _unleashedGearResults.Any(r => r.ok)) { try { RxGear.Refresh(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Unleashed import, rider gear: " + e.Message); } }
                // the new levels: the library's archives, the event list and the shell's content read again, so FREE RIDE / RACE list them
                // without a restart (UnleashedLevels follows RxFiles.Generation)
                try { RxFiles.Reset(); ReflexEvents.Refresh(); OpenContent.Reset(); }
                catch (Exception e) { Debug.LogWarning("[OpenReflex] Unleashed import, the event list: " + e.Message); }
                if (_unleashedError != null && !cancelled)
                {
                    if (_unleashedError is UnleashedImportException) Debug.LogWarning("[OpenReflex] Unleashed import: " + _unleashedError.Message);
                    else Debug.LogException(_unleashedError);
                }
                if (_unleashedResult != null)
                    foreach (var r in _unleashedResult.tracks)
                    {
                        // (a level the game does not list after all: UnleashedLevels' own checks of level.json and the terrain say why in the log)
                        if (r.Ok) { try { if (UnleashedLevels.Get(r.level) == null) r.warnings.Add("installed, but the game does not list it (see the log)"); } catch (Exception) { } }
                        Debug.Log("[OpenReflex] Unleashed import " + r + (r.Ok ? $" ({r.bytes >> 20} MB, {r.files} files, {r.seconds:0.0} s)" : "") + (r.warnings.Count > 0 ? "  [" + string.Join("; ", r.warnings) + "]" : ""));
                    }
                RefreshUnleashedInstalled();
                ShowUnleashedResults(cancelled);
                return;
            }
            if (_unleashedError != null && !cancelled) Debug.LogWarning("[OpenReflex] Unleashed folder: " + _unleashedError.Message);
            if (cancelled || _unleashedFound == null || (_unleashedFound.dataDir == null && _unleashedFound.disc == null))   // (a disc image has no data folder)
            {
                _unleashedNotice = cancelled ? "Cancelled." : _unleashedFound != null ? _unleashedFound.warnings.FirstOrDefault() ?? UnleashedNone : "This folder could not be read: " + _unleashedError?.Message;
                _unleashedFound = null;
                ShowUnleashedSources(); return;
            }
            // the folder is kept for the next time (the client save)
            try { Options.ReflexSave.SetString(_unleashedDisc ? UnleashedDiscKey : UnleashedFolderKey, _unleashedDir); Options.ReflexSave.Save(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Unleashed folder not saved: " + e.Message); }
            Debug.Log("[OpenReflex] Unleashed folder " + (_unleashedFound.disc ?? _unleashedFound.dataDir) + ": " + _unleashedFound.Ready.Count() + " of " + _unleashedFound.tracks.Count + " tracks found, " + _unleashedFound.tracks.Count(x => x.installed) + " installed already");
            // chosen: every track that can be imported and is not installed yet, or was installed by an older converter (one installed is
            // chosen by the player: a re-import)
            _unleashedChosen.Clear();
            foreach (var tr in _unleashedFound.tracks) if (tr.Ok && (!tr.installed || tr.outdated)) _unleashedChosen.Add(tr.level);
            // the rider gear: chosen when a model is new, made by an older converter, or with a lesser enhancer than this machine runs now
            string gearContent = UnleashedGearContent(out _), best = UnGearEnhance.BestId;
            Debug.Log("[OpenReflex] Unleashed rider gear: " + (_unleashedGear == null ? "not found" : $"{_unleashedGear.Count} models, {UnleashedGearPieces(_unleashedGear)} pieces, textures here: {best}" + (UnleashedGearBlocked != null ? ": " + UnleashedGearBlocked : "")));
            _unleashedGearChosen = UnleashedGearBlocked == null && _unleashedGear.Any(g => UnleashedGear.GearState(gearContent, g, best) != UnleashedGearState.UpToDate);
            // the engine sounds: chosen when a set is not installed yet
            Debug.Log("[OpenReflex] Unleashed engine sounds: " + (_unleashedSounds == null ? "not found" : string.Join(", ", _unleashedSounds.Select(x => x.set + (x.installed ? " (installed)" : "") + (x.problem != null ? " (" + x.problem + ")" : "")))));
            UnleashedSoundsPick();
            // the soundtrack: chosen unless every song is in the music folder already
            UnleashedMusicPick();
            ShowUnleashedTracks();
        }

        /// After an import: what is installed now, for the list (MORE TRACKS); the tracks just imported are not chosen again.
        void RefreshUnleashedInstalled()
        {
            if (_unleashedFound == null) return;
            string library = ReflexInstall.Dir;
            foreach (var tr in _unleashedFound.tracks) { tr.installed = UnleashedImporter.Installed(library, tr.level); tr.outdated = tr.installed && UnleashedImporter.Outdated(library, tr.level); }
            if (_unleashedResult != null)
                foreach (var r in _unleashedResult.tracks) if (r.Ok) _unleashedChosen.Remove(r.level);
            if (_unleashedGearResults != null && _unleashedGearResults.All(r => r.ok)) _unleashedGearChosen = false;
        }

        // --------------------------------------------------------------------------------------------- tracks / results

        static readonly string[] UnleashedGroups = { "NATIONALS", "SUPERCROSS", "SUPERMOTO", "FREESTYLE  ·  FREE RIDE MAPS", "MACHINE CHALLENGE  ·  FREE RIDE MAPS", "OTHER" };
        static string UnleashedKindLabel(UnCatalogEntry e)
        {
            if (string.Equals(e.category, "free ride", StringComparison.OrdinalIgnoreCase)) return "FREE RIDE MAP (NO LAP RACE)";   // (MX Unleashed)
            switch (UnleashedImporter.GroupOf(e.category))
            {
                case 0: return "NATIONAL";
                case 1: return "SUPERCROSS";
                case 2: return "SUPERMOTO";
                case 3: return "FREESTYLE  ·  FREE RIDE MAP (NO LAP RACE)";
                case 4: return "MACHINE CHALLENGE  ·  FREE RIDE MAP (NO LAP RACE)";
                default: return (e.category ?? "").ToUpperInvariant();
            }
        }

        void ShowUnleashedTracks()
        {
            Clear(Screen.Install, "import");
            var box = OuUi.Div("mxa-panel mxa-install mxa-library ou-full", _layer);
            box.name = "ou-unleashed-tracks";
            OuUi.Text("UNLEASHED TRACKS", "mxa-screen-title", box);
            var found = _unleashedFound;
            string library = ReflexInstall.Dir;
            string problem = UnleashedImporter.LibraryProblem(library);
            int ready = found.Ready.Count();
            OuUi.Text(ready == 0 ? "No " + UnleashedGame + " track was found in this folder."
                      : $"{ready} of {found.tracks.Count} tracks found in your folder are ready. Tick what to import: each is converted on this computer and installed as a track of your game library" + (_unleashedDisc ? "." : "; the rider gear goes to GARAGE > RIDER, the engine sounds to GARAGE > ENGINE SOUND, the soundtrack to OPTIONS > AUDIO > SOUNDTRACK."),
                      ready == 0 ? "mxa-error" : "mxa-install-text", box).style.whiteSpace = WhiteSpace.Normal;
            OuUi.Text("Converted from your own game files in " + (found.disc ?? found.dataDir) + ", which are only read; nothing from " + (_unleashedDisc ? "MX Unleashed" : "Unleashed") + " ships with " + OpenReflex.Name + ".", "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            if (problem != null) OuUi.Text(problem, "mxa-error", box).style.whiteSpace = WhiteSpace.Normal;
            foreach (var w in found.warnings.Take(6)) OuUi.Text(w, "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("mxa-library-list"); box.Add(scroll); ImportGrid(scroll);
            var buttons = OuUi.Div("mxa-install-buttons", box);
            VisualElement import = null, first = null;
            void Count()
            {
                int n = found.tracks.Count(t => t.Ok && _unleashedChosen.Contains(t.level));
                bool g = UnleashedGearWanted, snd = UnleashedSoundsWanted, mus = UnleashedMusicWanted;
                string what = string.Join(" + ", new[] { n > 0 ? $"{n} {(n == 1 ? "TRACK" : "TRACKS")}" : null, g ? "RIDER GEAR" : null, snd ? "ENGINE SOUNDS" : null, mus ? "SOUNDTRACK" : null }.Where(x => x != null));
                var lbl = import?.Q<Label>(); if (lbl != null) lbl.text = what.Length > 0 ? "IMPORT " + what : "IMPORT";
                import?.SetEnabled((n > 0 && problem == null) || g || snd || mus);
            }
            var musicRow = UnleashedMusicRow(scroll.contentContainer, Count);
            var soundsRow = UnleashedSoundsRow(scroll.contentContainer, Count);
            first = musicRow ?? soundsRow;
            if (_unleashedGear != null && _unleashedGear.Count > 0)
            {   // the rider gear: one row (every helmet, pair of goggles, suit and pair of boots of the game), into the Reflex game files' folder
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-unleashed-gear";
                var c = OuUi.Div("ou-cache-copy", row);
                var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
                string blocked = UnleashedGearBlocked, content = UnleashedGearContent(out _), best = UnGearEnhance.BestId;
                var models = _unleashedGear; int pieces = UnleashedGearPieces(models);
                int fresh = 0, older = 0;
                if (blocked == null) foreach (var g in models) { var st = UnleashedGear.GearState(content, g, best); if (st == UnleashedGearState.New) fresh++; else if (st == UnleashedGearState.Update) older++; }
                bool network = UnleashedGear.EnhancerRank(best) >= 2;
                string state = fresh == models.Count ? "READY"
                             : fresh == 0 && older == 0 ? $"IMPORTED ({UnleashedGear.Folder})  ·  CHOOSE IT TO IMPORT IT AGAIN (REPLACES IT)"
                             : string.Join(", ", new[] { fresh > 0 ? $"{fresh} OF {models.Count} MODELS NEW" : null, older > 0 ? $"{older} IMPORTED BY AN OLDER VERSION OR WITH LESS SHARP TEXTURES: IMPORT IT AGAIN TO UPDATE THEM" : null }.Where(x => x != null));
                string slots = string.Join("  ·  ", models.GroupBy(g => g.slot).Select(g => UnleashedGearPieces(g) + " " + UnleashedGearSlotName(g.Key)));
                OuUi.Text(blocked ?? $"{slots}  ·  INTO GARAGE > RIDER ({UnleashedGear.Folder} BESIDE YOUR REFLEX GAME FILES)  ·  TEXTURES ENLARGED 4X {(network ? "BY A NEURAL NETWORK (REAL-ESRGAN)" : "(CLASSIC UPSCALE: NO GPU FOUND)")}  ·  ABOUT {OpenWorldCache.SizeText(UnleashedGear.EstimatedBytes(models, best))}  ·  {state}",
                          blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
                void Title() => title.text = (blocked == null ? (_unleashedGearChosen ? "☑  " : "☐  ") : "✕  ") + "RIDER GEAR  ·  " + pieces + " PIECES OF " + models.Count + " MODELS";
                Title();
                if (blocked == null)
                {
                    OuUi.Item(row, () => { _unleashedGearChosen = !_unleashedGearChosen; Title(); Count(); });
                    if (first == null) first = row;
                }
            }
            int group = -1;
            foreach (var t in found.tracks)
            {
                int g = UnleashedImporter.GroupOf(t.entry.category);
                if (g != group)
                {   // the category's header, with what it has
                    group = g;
                    int of = found.tracks.Count(x => UnleashedImporter.GroupOf(x.entry.category) == g), have = found.tracks.Count(x => x.Ok && UnleashedImporter.GroupOf(x.entry.category) == g);
                    OuUi.Text((_unleashedDisc && g == 3 ? "FREE RIDE MAPS" : UnleashedGroups[g]) + "  ·  " + have + " OF " + of, "mxa-dir-header", scroll.contentContainer);
                }
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-unleashed-track-" + t.entry.id;
                var c = OuUi.Div("ou-cache-copy", row);
                var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
                string blocked = t.problem;
                // installed already: marked, and not chosen unless the player chooses it
                string state = t.installed && t.outdated ? "IMPORTED BY AN OLDER VERSION  ·  IMPORT IT AGAIN TO UPDATE IT (REPLACES IT)"
                             : t.installed ? "INSTALLED  ·  CHOOSE IT TO IMPORT IT AGAIN (REPLACES IT)" : "READY";
                OuUi.Text(blocked ?? $"{UnleashedKindLabel(t.entry)}  ·  {OpenWorldCache.SizeText(t.bytes)}  ·  {state}",
                          blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
                var source = t; string level = t.level;
                void Title() => title.text = (blocked == null ? (_unleashedChosen.Contains(level) ? "☑  " : "☐  ") : "✕  ") + source.Label.ToUpperInvariant();
                Title();
                if (blocked == null)
                {
                    OuUi.Item(row, () => { if (!_unleashedChosen.Remove(level)) _unleashedChosen.Add(level); Title(); Count(); });
                    if (first == null) first = row;
                }
            }
            import = OuUi.Button("IMPORT", "mxa-start", BeginUnleashedImport, buttons); import.name = "ou-unleashed-import";
            OuUi.Button("ALL", "mxa-secondary", () => { foreach (var t in found.tracks) if (t.Ok) _unleashedChosen.Add(t.level); _unleashedGearChosen = UnleashedGearBlocked == null; _unleashedSoundsChosen = UnleashedSoundsBlocked == null; _unleashedMusicChosen = UnleashedMusicBlocked == null; ShowUnleashedTracks(); }, buttons).name = "ou-unleashed-all";
            OuUi.Button("NONE", "mxa-secondary", () => { _unleashedChosen.Clear(); _unleashedGearChosen = false; _unleashedSoundsChosen = false; _unleashedMusicChosen = false; ShowUnleashedTracks(); }, buttons).name = "ou-unleashed-none";
            OuUi.Button("BACK", "mxa-secondary", ShowUnleashedSources, buttons).name = "ou-unleashed-other";
            Count();
            _nav.OnCancel = () => { ShowUnleashedSources(); return true; };
            _nav.DefaultItem = () => import.enabledInHierarchy ? import : first ?? import;
            Hints((OuUi.KeySubmit, "CHOOSE"), (OuUi.KeyCancel, "BACK"));
            _nav.Focus(first ?? import);
        }

        void ShowUnleashedResults(bool cancelled)
        {
            Clear(Screen.Install, "import");
            var box = OuUi.Div("mxa-panel mxa-install mxa-library ou-full", _layer);
            box.name = "ou-unleashed-results";
            OuUi.Text("UNLEASHED IMPORT", "mxa-screen-title", box);
            var results = _unleashedResult != null ? _unleashedResult.tracks : new List<UnleashedTrackResult>();
            int ok = results.Count(r => r.Ok);
            string root = _unleashedResult?.root ?? ReflexInstall.Dir;
            string listed = "They are listed in FREE RIDE and in RACE under " + UnleashedGame + ".";
            var gr = _unleashedGearResults; int gok = gr?.Count(r => r.ok) ?? 0;
            string gearLine = gr == null ? null : gok == gr.Count ? $"{gr.Sum(r => r.pieces)} pieces of rider gear installed: GARAGE > RIDER lists them in each gear type, tagged UNLEASHED." : $"{gok} of {gr.Count} rider gear models installed.";
            var sr = _unleashedSoundResults; int sok = sr?.Count(r => r.ok) ?? 0;
            string soundsLine = UnleashedSoundsLine();
            gearLine = gearLine == null ? soundsLine : soundsLine == null ? gearLine : soundsLine + " " + gearLine;
            var mr = _unleashedMusicResult; string musicLine = UnleashedMusicLine();
            gearLine = gearLine == null ? musicLine : musicLine == null ? gearLine : musicLine + " " + gearLine;
            int fin = ok + gok + sok + (mr != null && mr.Ok ? 1 : 0);   // (everything installed before a cancel)
            string head = cancelled ? "Import cancelled. What was in progress was removed" + (fin > 0 ? $"; the {fin} finished before {(fin == 1 ? "stays" : "stay")} installed." + (ok > 0 ? " " + listed : "") : ".")
                        : _unleashedError != null ? "Import stopped: " + _unleashedError.Message
                        : results.Count == 0 ? gearLine ?? "Nothing was imported."
                        : (ok == results.Count ? $"{ok} {(ok == 1 ? "track" : "tracks")} installed. " + listed
                        : $"{ok} of {results.Count} tracks installed." + (ok > 0 ? " " + listed : "")) + (gearLine != null ? " " + gearLine : "");
            bool bad = cancelled || _unleashedError != null || ok < results.Count || (gr != null && gok < gr.Count) || (sr != null && sok < sr.Count) || (mr != null && !mr.Ok);
            OuUi.Text(head, bad ? "mxa-error" : "mxa-install-text", box).style.whiteSpace = WhiteSpace.Normal;
            if (ok > 0) OuUi.Text("Installed in " + (root != null ? Path.Combine(root, ReflexDataPack.TracksDir) : "your game files") + ".", "mxa-note", box).style.whiteSpace = WhiteSpace.Normal;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("mxa-library-list"); box.Add(scroll); ImportGrid(scroll);
            UnleashedMusicResultRow(scroll.contentContainer);
            UnleashedSoundsResultRow(scroll.contentContainer);
            if (gr != null)
            {
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-unleashed-result-gear";
                var c = OuUi.Div("ou-cache-copy", row);
                OuUi.Text((gok == gr.Count ? "✓  " : "✕  ") + "RIDER GEAR", "mxa-track-name ou-cache-name", c);
                string enhanced = _unleashedGearEnhancer != null ? "  ·  TEXTURES ENLARGED 4X " + _unleashedGearEnhancer : "";
                OuUi.Text($"{gr.Sum(r => r.pieces)} PIECES OF {gok} MODELS  ·  " + string.Join("  ·  ", gr.Where(r => r.ok).GroupBy(r => r.model.slot).Select(g => g.Sum(x => x.pieces) + " " + UnleashedGearSlotName(g.Key)))
                    + enhanced + "  ·  " + OpenWorldCache.SizeText(gr.Sum(r => r.bytes)) + $"  ·  {gr.Sum(r => r.seconds):0} S  ·  " + UnleashedGear.Folder
                    + (gok < gr.Count ? "  ·  NOT CONVERTED: " + string.Join(", ", gr.Where(r => !r.ok).Take(6).Select(r => r.model.Title + " (" + r.error + ")")) : ""),
                    gok == gr.Count ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
            }
            foreach (var r in results)
            {
                var row = OuUi.Div("ou-cache-row", scroll.contentContainer);
                row.name = "ou-unleashed-result-" + r.entry.id;
                var c = OuUi.Div("ou-cache-copy", row);
                OuUi.Text((r.Ok ? "✓  " : "✕  ") + r.displayName.ToUpperInvariant(), "mxa-track-name ou-cache-name", c);
                string detail;
                switch (r.state)
                {
                    case UnleashedImportState.Imported:
                        detail = $"{UnleashedKindLabel(r.entry)}  ·  {OpenWorldCache.SizeText(r.bytes)}  ·  {r.seconds:0} S  ·  {r.archive}"
                                 + (r.replaced ? "  ·  REPLACED THE TRACK INSTALLED BEFORE" : "")
                                 + (r.warnings.Count > 0 ? "  ·  " + string.Join("  ·  ", r.warnings).ToUpperInvariant() : "");
                        break;
                    case UnleashedImportState.Cancelled: detail = "CANCELLED  ·  NOT INSTALLED"; break;
                    default: detail = string.IsNullOrEmpty(r.error) ? "Not installed" : r.error; break;
                }
                OuUi.Text(detail, r.state == UnleashedImportState.Failed ? "mxa-error" : "ou-card-sub ou-cache-sub", c).style.whiteSpace = WhiteSpace.Normal;
            }
            var buttons = OuUi.Div("mxa-install-buttons", box);
            var done = OuUi.Button("DONE", "mxa-start", LeaveUnleashed, buttons);
            done.name = "ou-unleashed-done";
            OuUi.Button("MORE TRACKS", "mxa-secondary", () => { if (_unleashedFound != null) ShowUnleashedTracks(); else ShowUnleashedSources(); }, buttons).name = "ou-unleashed-more";
            if (mr != null && mr.Ok) OuUi.Button("OPEN MUSIC FOLDER", "mxa-secondary", ReflexCustomMusic.OpenFolder, buttons).name = "ou-unleashed-open-music";
            _nav.OnCancel = () => { LeaveUnleashed(); return true; };
            _nav.DefaultItem = () => done;
            Hints((OuUi.KeySubmit, "SELECT"), (OuUi.KeyCancel, "BACK"));
            _nav.Focus(done);
        }
    }
}
