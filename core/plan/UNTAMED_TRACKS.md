# MX vs ATV Untamed tracks: disc check and import

The player's own MX vs ATV Untamed (Xbox 360) disc, turned into OPEN REFLEX custom tracks. The conversion itself was developed outside this
repository: the Python Untamed converter (the reference: about 21k lines on the build path plus 10k of verification; its design notes are
its `docs/DESIGN.md`). It converts the 10 supercross, 2 EnduroCross and 2 Minimoto stadiums, the 4 freestyle arenas and the outdoor
nationals natively (the nationals: `core/plan/UNTAMED_NATIONALS.md`):
textures by block copy, meshes by vertex
re-declaration, collision, materials onto stock Reflex shader templates, the ground as a 1 ft heightfield drawn with the stock supercross
dirt (since its dirt-look rounds of 2026-11-11) and the race line from the disc's `AI/<level>-<mode>.tdf07`. It writes one `Beta_Sx_Track_Slot_1.dx9.{database,level,package,scene}` set (a freestyle arena: `Beta_Fmx_Track_Slot_1`, a free-ride track; a national: `Beta_Nat_Track_Slot_1`) and a `mod.ini` per track, installed
by hand as `Mods/Tracks/Untamed/<short>-v<n>/` (TrackMods.cs). All 12 pass that converter's offline checks and its headless race (11 AI,
3 laps on rxcore; the two EnduroCross arenas warn only because Untamed's EnduroCross has no holeshot line). In game, Norton and Foothills
have been ridden so far.

The client now imports them itself (v1, below): players need nothing but their disc and their Reflex game files, as with the Alive
importer (`core/plan/ALIVE_TRACKS.md`). The import also puts the disc's soundtrack into the client's music folder, where OPTIONS > AUDIO > SOUNDTRACK plays it ("The soundtrack", below). The converter is a C# port of the Python one (`core/plan/UNTAMED_CONVERT.md`: its contract, tests
and numbers). Not done yet: a Unity compile and an in-game check of the import (see "Open").

## The supported disc

`tools/formats/untamed_disc.py <disc image or extracted folder>` prints the layout, the title id, each track's five file sizes with the
SHA-256 of its database, scene and race line (`--package` adds the package's), and the disc's other stadium and world levels (standard library only;
`--csharp` prints the table rows of `UntamedImporter.KnownTracks`). The disc read so far: `mxvsatvuntamed.iso`, 2,946,695,168 bytes, a bare
game-partition XDVDFS image (descriptor at 0x10000, 462 files), title id `545107DE`, media id `76BBD0C5`, disc 1 of 1 (the last two from
`default.xex`). An extracted copy of the same disc gives the same rows. Another revision or region shows "differs from the supported disc"
until its rows are added after the table's (the check takes the first row of a track whose files match). A track is known by its short
name: Crawley Creek and Split Oak each have two race lines (`-nat`, the A Track, and `-nat1`, the B Track), two rows of one level.

| Level | Short | Mode | Location (MX07Tables Free Ride name) | Package MB | Race line |
|---|---|---|---|---:|---|
| Norton_STADIUM | norton | sx | Norton Coliseum | 48.9 | AI/Norton_STADIUM-sx.tdf07 |
| Capital_City_STADIUM | capitalcity | sx | Capital City Stadium | 49.3 | AI/Capital_City_STADIUM-sx.tdf07 |
| Columbus_STADIUM | columbus | sx | Columbus Stadium | 51.7 | AI/Columbus_STADIUM-sx.tdf07 |
| Denton_STADIUM | denton | sx | Denton Stadium | 48.2 | AI/Denton_STADIUM-sx.tdf07 |
| HarrisPark_STADIUM | harrispark | sx | Harris Park Stadium | 53.6 | AI/HarrisPark_STADIUM-sx.tdf07 |
| Foothills_STADIUM | foothills | sx | Foothills Stadium | 50.5 | AI/Foothills_STADIUM-sx.tdf07 |
| WestStone_STADIUM | weststone | sx | West Stone Gardens Stadium | 40.9 | AI/WestStone_STADIUM-sx.tdf07 |
| Jefferson_STADIUM | jefferson | sx | Jefferson Stadium | 51.0 | AI/Jefferson_STADIUM-sx.tdf07 |
| Wilford_STADIUM | wilford | sx | Wilford Stadium | 55.4 | AI/Wilford_STADIUM-sx.tdf07 |
| BridgePort_STADIUM | bridgeport | sx | Bridgeport Stadium | 60.6 | AI/BridgePort_STADIUM-sx.tdf07 |
| Fairview_STADIUM | fairview | ec | Fairview Arena | 35.5 | AI/Fairview_STADIUM-ec.tdf07 |
| Lincoln_STADIUM | lincoln | ec | Lincoln Memorial Arena | 35.3 | AI/Lincoln_STADIUM-ec.tdf07 |
| Dyson_STADIUM | dyson | mm | Specter Arena | 33.4 | AI/Dyson_STADIUM-mm.tdf07 |
| Edgewater_STADIUM | edgewater | mm | Edgewater Arena | 35.3 | AI/Edgewater_STADIUM-mm.tdf07 |
| RBWCenter_STADIUM | rbwcenter | fmx | RBW Center Arena | 34.5 | AI/RBWCenter_STADIUM-fmx.tdf07 (freestyle lines) |
| Southbend_STADIUM | southbend | fmx | Southbend Arena | 30.6 | AI/Southbend_STADIUM-fmx.tdf07 (freestyle lines) |
| THQSpectrum_STADIUM | thqspectrum | fmx | THQ Spectrum Arena | 29.2 | AI/THQSpectrum_STADIUM-fmx.tdf07 (freestyle lines) |
| WestLake_STADIUM | westlake | fmx | West Lake Arena | 32.6 | AI/WestLake_STADIUM-fmx.tdf07 (freestyle lines) |
| Sutherlin_Valley_WORLD | sutherlin | nat | Sutherlin Valley | 59.0 | AI/Sutherlin_Valley_WORLD-nat.tdf07 |
| Clearwater_WORLD | clearwater | nat | Clearwater | 57.0 | AI/Clearwater_WORLD-nat.tdf07 |
| CoyoteRidge_WORLD | coyoteridge | nat | Copper Valley | 45.5 | AI/CoyoteRidge_WORLD-nat.tdf07 |
| Crawley_Creek_WORLD | crawley | nat | Crawley Creek | 58.5 | AI/Crawley_Creek_WORLD-nat.tdf07 |
| Crawley_Creek_WORLD | crawleyb | nat | Crawley Creek B | 58.5 | AI/Crawley_Creek_WORLD-nat1.tdf07 (the B Track) |
| DelSol_World | delsol | nat | Del Sol | 54.6 | AI/DelSol_World-nat.tdf07 |
| Greenfield_WORLD | greenfield | nat | Greenfield | 58.0 | AI/Greenfield_WORLD-nat.tdf07 |
| Kittery_Point_WORLD | kittery | nat | Kittery Point | 61.2 | AI/Kittery_Point_WORLD-nat.tdf07 |
| Lakewood_WORLD | lakewood | nat | Lakewood | 61.1 | AI/Lakewood_WORLD-nat.tdf07 |
| PineLakes_WORLD | pinelakes | nat | Pine Lakes | 60.5 | AI/PineLakes_WORLD-nat.tdf07 |
| Split_Oak_WORLD | splitoak | nat | Split Oak | 50.9 | AI/Split_Oak_WORLD-nat.tdf07 |
| Split_Oak_WORLD | splitoakb | nat | Split Oak B | 50.9 | AI/Split_Oak_WORLD-nat1.tdf07 (the B Track) |
| UI_Indoor | compound | ui | Loading Compound (free ride only) | 8.9 | none |

EnduroCross races as supercross: Reflex has no EnduroCross race, and a `Beta_Ec` stem would make the track Free Ride only. The Minimoto
stadiums (added 2026-11-12) race as supercross too, on their `-mm` race lines, with full-size bikes (the jumps are built for minibikes;
not rescaled). The four freestyle arenas (added 2026-11-12, the reference's final arena round v3) are free-ride tracks: OPEN REFLEX has
no freestyle event for custom tracks, so they are installed in a `Beta_Fmx_Track_Slot_1` slot, which `TrackMods.KindOf` lists under
FREE RIDE only ("FREESTYLE · FREE RIDE"). They are built on SX_FortDodge reduced to its free-ride kit (no race line, gate, 30 s board or
cut-scenes; the 12 free-ride starts on Untamed's start pad). Untamed's steel ramps keep Untamed's own riding faces: collision-only
terrain triangles that leave the heightfield and go into the collision of the ramp they lie on (DriveOn 1, the stock FMX ramp-top
values); on THQ Spectrum four ramps whose steel Untamed placed up to 0.7 ft off their riding faces are moved onto them. The ramps'
perforated grating, their navy / red side panels, RBW Center's dark funbox frame and the Untamed logo on the jumbotron are drawn as in
the reference. The `-fmx.tdf07` (Untamed's AI freestyle lines) is read by the terrain stage only, never shipped.

The 12 nationals (added 2026-11-15, the reference's final national builds: sutherlin-v7, clearwater-v6, coyoteridge-v6, crawley-v6,
crawleyb-v5, delsol-v8, greenfield-v5, kittery-v5, lakewood-v5, pinelakes-v6, splitoak-v6, splitoakb-v7) race as nationals: a
`Beta_Nat_Track_Slot_1` slot (`TrackMods.KindOf`: National, under FREE RIDE and RACE), `mod.ini` `kind = national`, built on the stock
national NAT_Bedford. The B lines of Crawley Creek and Split Oak are tracks of their own ("Crawley Creek B", "Split Oak B"), chosen freely
next to their A line, each in its own folder. Each national reads its own level, and the 11 other than Sutherlin also read Sutherlin
Valley of the same disc (their sky and light are calibrated on its light). Copper Valley, Pine Lakes and Split Oak (A and B) have a 4,096 px
heightfield (2 ft per texel of the ground maps), the others 2,048. Del Sol (M11 of `UNTAMED_NATIONALS.md`) also draws its rock blended
into the ground per pixel and keeps its heightfield under the rock (`--part-look hf-blend`, `--hf-under-parts`); since M12 the importer's
Del Sol is its own build, no longer the reference's delsol-v8: one more bump model, drawn after the level's own, sets the client's terrain
lift to 0 around the visible rock (`--hf-under-parts erase`), so the lifted terrain no longer shows through the rock near the rider
(delsol-v8 still did beside the track); since M13 the other ten nationals with terrain parts do the same (their own builds too). It is the one national that needs neither DLC level.

The 4 outdoor freestyle worlds (added 2026-11-17, the reference's sutherlin-fmx-v1, clearwater-fmx-v1, delsol-fmx-v1, coyoteridge-fmx-v1;
`core/plan/UNTAMED_FMX_OUTDOOR.md`): Untamed's freestyle areas of Sutherlin Valley, Clearwater, Del Sol and Copper Valley, each built on its
national's world (the same base, ground, trees, scenery, sky and water) in a 4,096 ft square, as free-ride tracks like the freestyle arenas
(`Beta_Fmx_Track_Slot_1`, `kind = freeride`, FREESTYLE (FREE RIDE) in the list). They are rows of their own ("Sutherlin Valley Freestyle" ...,
short name `<national>-fmx`) next to their national, with its level files and their own `-fmx.tdf07`. Clearwater's and Del Sol's squares
also hold the national course as ridable terrain. Sutherlin's and Clearwater's need SX_DLC01_FreightYard (water), Copper Valley's
NAT_DLC05_Dalton (white oaks); Del Sol Freestyle needs neither.

**The loading compound** (added 2026-11-17; short name `compound`, "Loading Compound (Untamed)"): `Database/UI_Indoor.xenon.*`, the
indoor hall Untamed is ridden in while an event loads (its front end's world, the counterpart of Reflex's UI_Compound): a dirt track, two
FS_kicker_Axcal_UI and two FS_360_Axcal_UI steel ramps, a dirt oval with a stacked-tyre wall, rocks and logs, and 12 free-ride starts in
its `FreeRide` sub-scene (its sub-scenes are `Base` and `FreeRide` only). It has no race line on the disc (`UntamedKnown.tdf` null,
`HasRaceLine` false: the scan and the import check its four level files only). It is **free ride only**: built as the freestyle arenas
are (mode `ui`, `UxCommon.IsFmx` true, `IsCompound` true) on SX_FortDodge's free-ride kit in a `Beta_Fmx_Track_Slot_1` with `mod.ini`
`kind = freeride` (the browser's label FREE RIDE; never listed under RACE, no leaderboard). What is its own:
- `UxCommon.ChampionshipSubscene("ui")` = `FreeRide` (the merge is Base + FreeRide); the level stage drops the front end's
  CustomizeVehicleStart (rider / machine stands), CameraScreenshot and TutorialPickup ("Loading" sprockets) entities (policies listed in
  level.json for the compound only, so no other level's record moves).
- The grid: 2,048 px x 1 ft centred on the Untamed origin (`LevelHf` row, no shift). Its riding area runs x -510..630 (the east oval ends at
  x 630), wider than 1,024 ft; Untamed's terrain is 1,400 ft square, all inside. Past the terrain the planar-mapped Untamed masks, occlusion
  and shadow would repeat the hall in the ground maps, so there the ground is the plain base (outside the hall's walls; not seen riding).
- The terrain stage has no AI line for its ruts test (no pixel is near a line); the compound's ruts texture is `ui_ruts` and its base helper
  `ui_basehelper` (the stadiums': `ui_indoor_ruts01`, `hp_base_helper`).
- Its EnduroCross section (fixed 2026-11-17 after the first ride: the logs and rocks had come out as dirt humps in the HF): the rocks, logs
  and log ends (`UI_Indoor_Rocks` / `_Logs` / `_LogEnds`, 3,500 terrain triangles) leave the heightfield as the EnduroCross arenas' do
  (EXCLUDE row, no COLLISION_ONLY: the collision-only faces stay the ramps' and the tyre wall's) and are drawn and collided as terrain
  parts in their own places. They are drawn with Fairview's textures (`UxDisc.Level` borrows them, `UxDiscLevel.Borrow`): `Lincoln_Rock`
  (1,024 px) as `UI_Rock` and `cottonwoodBark` (256 x 512) as `UI_Bark`, the compound's own being 128 px / 64 x 128 copies of them, and
  `stumptop` on the log ends, which have no texture of their own (a vertex-colour shader) and carry the logs' bark UVs: each of the 137
  ends (flat caps, 1 - 5 triangles, 1 - 3.4 ft across) gets a planar UV across its own plane (`UxTerrainStage.LogEndDiscUv`). So the
  import also reads Fairview_STADIUM of the disc.
- Ramps: the four steel ramps carry their 42 riding faces each, as in the arenas. The tyre wall `UI_Indoor_Tires01` is a plain model in
  Untamed whose collision is 560 collision-only terrain faces: they go to that model, rebuilt as a CollisionRSData with its own model,
  surface, materials and pose (`UxFreestyle.CompoundHosts`; DriveOn 1, MXBike, TireAmbient, no re-pose).
- The 12 starts: Untamed's free-ride start 1 (x 560, by the bike stands) and 11 more 3 ft apart, as every free-ride build.
- Its water pit (WaterSystem at x 566) is built with the arenas' water look, so its import needs FR_Alpine and SX_DLC01_FreightYard of
  the Reflex library, as the EnduroCross arenas do.
- Build: 12 s, 13.3 MB installed (package 13.2 MB), reads Fairview_STADIUM of the disc for the borrowed textures (it has no jumbotron). Tests (2026-11-17): the converter
  check (all 31 levels byte-identical to expected.txt, the compound's 173 files added), the import test `nat` (78 checks: the scan lists
  31 tracks, the compound ready) and `all` (40 checks: every track imported, the compound the tested build, its library reads declared),
  a Unity compile with 0 errors. Untested in game.

## M1 (done): choose the disc, recognize the stadiums

GAME LIBRARY > MX vs ATV UNTAMED > CHOOSE UNTAMED DISC (`OpenFrontEnd/OpenShell.UntamedImport.cs`), the same gamepad folder / file browser
as the Alive import: the disc image (.iso) or the extracted disc folder (the one holding `Database` and `AI`). FIND TRACKS runs
`Content/UntamedImport/UntamedImporter.Scan` on a worker thread:

- a file opens as a disc image (`DiscVolume`, AliveContainers.cs); one whose `default.xex` names another title is refused with its title id;
- a folder opens as a `FolderVolume` that also lists `*.tdf07` and `default.xex` (its optional file filter);
- each stadium's four `.xenon` files and its race line must exist with the table's sizes, then the SHA-256 of the files the converter reads
  whole (database, scene, tdf07: about 18 MB for the 12) must match; the package hash is in the table for the import step. A file that
  can't be read marks its stadium, not the whole scan;
- the custom track converted before is found in `Mods/Tracks/Untamed/<short>` or `<short>-v<n>` (the highest n); `imported` is the
  importer's own (`<short>` with `untamed-import.json`), `handInstalled` the `<short>-v<n>` copies;
- `inTheWay` says what of the player's own is where the track goes (`UntamedImporter.DestinationProblem`, the import's own test:
  `Untamed/<short>` without the import manifest whatever it holds, a file of that name, a link, `Mods/Tracks/Untamed` being a file).
  The list blocks such a stadium with that sentence.

The scan writes nothing, and one that is cancelled or fails closes the sources it opened. The browser marks a folder `✓ UNTAMED` when it holds `Database` with stadium levels and `AI` (the `Database`
folder alone lacks the race lines).
Headless test: `sh tests/untamed_import/run.sh <scratch> <disc image> [<extracted folder>] [<another game's disc image>]` (image, folder,
both, another title, a non-disc file, an installed track, and the table against `untamed_disc.py`). It builds with Unity's bundled SDK on
macOS or with Visual Studio Build Tools' Roslyn and the .NET 8 runtime on Windows (Git Bash). The UI itself is not covered by it.

## The import (v1)

`Content/UntamedImport/UntamedImporter.Import.cs` (`UntamedImporter.Import`, Unity-free) and the screens in
`OpenFrontEnd/OpenShell.UntamedImport.cs`.

**Screens.** After FIND TRACKS the 34 tracks (14 stadiums, 4 freestyle arenas, 12 nationals, 4 outdoor freestyle worlds: SUPERCROSS,
ENDUROCROSS, MINIMOTO, FREESTYLE or NATIONAL) are a list to choose from. Ready ones are chosen. One that is installed already is marked
and not chosen: IMPORTED (choosing it imports it again and replaces it) or INSTALLED BY HAND (choosing it imports a new copy, the older
one stays). A track that can't be imported says why (its disc files, the Reflex game files it needs, a folder in the way); a stock
level only some tracks need (a DLC level) blocks those tracks alone, by name, and the others stay importable. IMPORT n TRACKS
shows the track in progress with its step, a bar for the track and one for the whole import, and CANCEL. The results list every
track (installed, failed with the reason, cancelled), the folder, the hand-installed copies still there, and where to find the
tracks, listed in a section of their own: FREE RIDE and RACE > MX vs ATV Untamed (every track under `Mods/Tracks/Untamed/`; `OpenContent.UntamedGroup`), not under CUSTOM TRACKS. `TrackMods.Refresh()` lists them without a restart.

**What Import does**, per chosen track, on a worker thread:

1. Checks the track's five disc files against the supported disc again, the package included (the scan leaves it out), and the
   other levels of the same disc its build reads: the stadium the jumbotron picture is made from (WestStone for the supercross, Minimoto
   and freestyle arenas, Fairview for the EnduroCross arenas) and, for a national, `UxTrackOptions.RequiredDiscLevels` (Sutherlin Valley,
   the calibration of `--level-env untamed`): the whole disc is needed, and a missing one stops the track before it is built.
2. Builds the track with `UxBuildTrack.Build` (each track's options: `UxTrackOptions.ForLevel` of its short name) into a staging folder
   inside `Mods/Tracks`: `.untamed-<8 hex>/w` (the work store, 90 - 155 MB a stadium, 179 - 293 MB a national), `/o` (the track),
   `/previous` (a replaced track until the new one is in), `/lock` (held open). A dot name, so `TrackMods` never lists it.
3. Checks the result: the rules `TrackMods` lists a track by (`UxPackage.Rules`: one complete set, a level name the core takes, a
   database that covers the package, a scene with a Base section), `mod.ini` as the client reads it (name, kind supercross or, for a
   freestyle arena, freeride, for a national, national, the picture), and every file re-hashed against `sha256.txt` and the builder's result.
4. Writes `untamed-import.json` (importer and converter versions, the disc files' SHA-256, the disc image's file name, the kind of
   library and its base level, the options, the seven files with size and SHA-256, whether the four `.dx9` files are the tested build's,
   the time) and
   moves the folder to `Mods/Tracks/Untamed/<short>/`. The manifest holds no path: players share a track folder as it is.

Rules it keeps:

- The disc and the Reflex game files are only read. The library is `UxDirectoryLibrary` over `ReflexInstall.Dir`: an original install, or
  the client's game files (loose or packed), read without Unity.
- Before anything is written: the library holds what the converter reads (`UntamedImporter.CheckLibrary` / `LibraryProblem`: for every
  track SX_FortDodge and 15 more stock levels, 7 game databases, `AnimationSets.bxml`; per track (`OwnLevels`) the EnduroCross arenas'
  and the 8 water nationals' FR_Alpine and SX_DLC01_FreightYard, the freestyle arenas' NAT_Concord (RBW Center's tuff blocks wear its
  Acerbis wrap), a national's glass (NAT_Stillwater), sponsor wraps (TRX_Verde, NAT_Concord) and stock tree species (from
  `UxForest.StockSpeciesLevels`: FR_Alpine, FR_Gibson, NAT_Concord, NAT_Renne, NAT_Stillwater, PX_Laguna, TRX_Halifax, TRX_Lynchburg,
  TRX_Verde and NAT_DLC05_Dalton)), free disk space (the tracks' estimate + 450 MB while importing), on Windows the path lengths, and
  `Mods/Tracks/Untamed` not being a file or a link. A failure says which and stops the import. Two of these levels come with Reflex's
  downloadable content: without SX_DLC01_FreightYard the 2 EnduroCross arenas and the 8 nationals with water (Sutherlin Valley,
  Clearwater, Crawley Creek A and B, Greenfield, Kittery Point, Lakewood, Pine Lakes) are blocked; without NAT_DLC05_Dalton the 7
  nationals whose trees take its assets (Copper Valley, Crawley Creek A and B, Greenfield, Kittery Point, Split Oak A and B). The
  message of each blocked track names every such level it lacks, each with the tracks that need it; the other tracks import. No fallback is built (water off, Bedford trees): it would have no
  reference to test against.
- A track is there complete or not at all: one folder move. A failed or cancelled track leaves nothing; the others go on. Cancel
  works between tracks and inside one. The staging folder is removed however the import ends; one left by a crash or by closing
  the game is removed when the shell first starts, and by the next FIND TRACKS or import; a replaced track still in it goes back
  first. The shell destroyed while a scan or an import runs (a ride starts, the game quits) cancels it.
- `Untamed/<short>` is replaced only when it carries the importer's manifest, nothing in it changed since (every file re-hashed; no
  other file but `.DS_Store`, `._*`, `Thumbs.db` and `desktop.ini`, and no folder: any other name, dot names included, is the
  player's) and the player chose it. Any other `Untamed/<short>` stops that track. `Untamed/<short>-v<n>` is never changed.
- What stops a track is found before it is converted: something in the way (`DestinationProblem`), a changed track, and on Windows
  a track to replace that has a file open (the game keeps the package of a track ridden since it started open; the shell closes those
  first with `TrackMods.Release`).
- The importer removes only its own folders (staging, a replaced track), walking them by hand: a link in one is removed as a link and
  never entered, so nothing outside is deleted or changed.
- The four `.dx9` files are compared with the tested build's hashes (the track rows of `tests/untamed_convert/check/expected.txt`,
  a table in the importer); a track that differs is still installed and the result says so.

**Test** (headless, .NET 8, Windows): `sh tests/untamed_import/import/run.sh <scratch> [quick|nat|all|both|hide]` with `UX_DISC_ISO` and
`UX_REFLEX` or `UX_CLIENT_LIB` (and `UX_DISC_FOLDER` for the differing-disc checks). 2026-11-11, from the disc image (the nationals rows
2026-11-15):

| Run | Result |
|---|---|
| `quick`, an original (Steam) install | 102 checks pass: Norton and Lincoln imported (22 s; the tested build), the manifest (no path in it), re-import, an injected failure, cancel inside the first and inside the second stadium (ends 0.1 s later), a cancelled scan (the disc image closed at once), `Mods/Tracks/Untamed` being a file, folders and a file in the way (flagged by the scan, refused by the import before converting), a track in use (refused before converting), a changed track, a file / dot-named file / dot-named folder of the player's in a track, the desktops' files (pass, go with the replaced folder), a folder not made by the importer, a hand-installed `norton-v3` untouched, a crashed import's staging folder with links to a folder outside (that folder as it was, its read-only file still read-only), the library / space / path errors, a changed package byte, the sources unchanged |
| `quick`, the client's game files (packed) | 98 checks pass (run without the extracted disc: no differing-disc checks) |
| `quick` with the nationals, the client's game files, the extracted disc too | 183 checks pass (200 s): the above, then a stadium imported by `UxBuildTrack/4` from another library not outdated (one of /3 is), 29 tracks scanned (Del Sol not supported, shown as "Del Sol"), a track chosen twice refused, a library without SX_DLC01_FreightYard (exactly 10 tracks blocked by name: the 2 EnduroCross arenas and 8 nationals), without NAT_DLC05_Dalton (exactly 7 nationals), without both (13; no national left; Crawley Creek's message names both levels), Crawley Creek and Crawley Creek B imported together into two folders, both National and the tested build, Pine Lakes (4,096) imported as the tested build, every stock level each import read named by the library check for it, a national of /4 outdated, Pine Lakes re-imported and cancelled 6 s into its terrain stage and 2 s into its assembly (Cancelled 0.0 / 0.2 s later, the tracks folder as it was, no staging folder), Crawley Creek's files without Sutherlin Valley's refused before the build |
| `quick` with Del Sol (M11), the soundtrack (the Alive one too), the client's game files, the extracted disc too | 420 checks pass (315 s): the above with 30 tracks scanned (none listed as not supported), without both DLC levels 17 tracks importable (Del Sol the one national among them), Del Sol imported as the tested build (39 s) with every stock level its import read named by the library check for it |
| `all`, the client's game files (29 tracks) | 29 of 29 imported, each in an import of its own (the stock cache lives for one import, so its library reads are that track's), in 566 s (stadiums and arenas 10.1 - 16.8 s, the 2,048 nationals 21 - 28 s, the 4,096 ones 36 - 47 s; 16 threads), 1,733 MB installed, all 29 the tested build and within their estimate; at most 403 MB staged (the space check asked 2,443 MB); peak working set 2.5 GB in one process (managed heap 216 - 370 MB between tracks; one import of all 29: 3.2 - 3.5 GB, 218 - 449 MB, the cache kept); every stock file each import read is one the library check of that track names (760 track and file pairs) |
| `all`, an original (Steam) install | 12 of 12 imported in 134 s (9.8 - 14.5 s each, 16 threads; another run, beside the reference's verifier, 151 s), 619 MB installed, all 12 the tested build; at most 211 MB staged; peak working set 1.7 - 1.9 GB, managed heap 119 - 150 MB between tracks; every stock file read is one `LibraryProblem` checks |

Outside Unity the whole game assembly (428 files, `OpenShell.UntamedImport.cs` and `TrackMods.cs` included) compiles with 0 errors
against the installed client's Unity 6000.6.1f1 assemblies, with its Mono class library and with .NET Standard 2.1; and the importer run
under that client's Mono (`mono-2.0-bdwgc.dll` in a small embedding host) gives the tested build (all 12, en-US and tr-TR, before
the review's fixes; Norton, Denton, Wilford and Lincoln again after them; with the dirt-look converter Norton, Foothills, Fairview
and Lincoln, tr-TR: 103 s for the four).

## The soundtrack

`Content/UntamedImport/UntamedImporter.Music.cs` (the disc's songs) on `Content/ReflexGameMusic.cs` (the installer it shares with the
Alive soundtrack, `core/plan/ALIVE_TRACKS.md` "The soundtrack"), both Unity-free. The disc's 22 licensed songs go into the client's
music folder (`ReflexCustomMusic`: `Mods/Music`) as `Mods/Music/MX vs ATV Untamed/<Artist> - <Title>.mp3`. The music scan counts the
songs of that folder (when it holds the importer's manifest, `untamed-music.json`) as the Untamed soundtrack, not as the player's own
(`ReflexSongLibrary.Classify`), so they play whatever YOUR MUSIC is set to: OPTIONS > AUDIO > SOUNDTRACK decides (below). NOW
PLAYING names them MX vs ATV UNTAMED; SKIP SONG (N) works as for any song.

**On the disc.** `Database/Music.xenon.{database,package}` beside the stadium levels: the playlist asset `MX_ATV_music` and one
`sounddat` asset per song, each in a package of its own, stored as they are (no LZX). A `sounddat` is a 72-byte big-endian header
(1, 1, 44100, 2 channels, 16, the stream's length in bytes, ..., the length in seconds as a float) and a plain MPEG-1 Layer III stream:
96 kbps, 44.1 kHz, joint stereo, whole frames to its last byte. Unity's own decoder plays it as it is, so nothing is transcoded: the
import puts an ID3v2.3 tag (title, artist, album "MX vs ATV Untamed", year 2007; what `ReflexSongLibrary` reads for NOW PLAYING) in
front of the stream. All 22 decode with no error in ffmpeg (2026-11-14).

**Screens.** The soundtrack is one more row of the Untamed list (SOUNDTRACK · 22 SONGS), chosen unless every song is in the folder
already; IMPORT n TRACKS + SOUNDTRACK writes it first (a second or two), then converts the tracks. The results have a row for it
with the folder and whether SOUNDTRACK plays it; the music folder is scanned again at once. It needs nothing of the Reflex game files.

**Rules** (`ReflexGameMusic`). The disc's Music files are checked against the supported disc (sizes, the database's SHA-256) when the
disc is scanned, and every song file against its size and SHA-256 in `UntamedImporter.Songs` as it is written; each stream is walked
frame by frame. The songs are made in `Mods/Music/.game-music-<8 hex>/` (a dot name: the music scan never reads it; removed however
the import ends, one a crash left by the next import). A new folder is moved in whole. Into the folder made before, a re-import makes
only the songs that are missing; a song as the importer wrote it stays; a song the player changed (retagged, replaced, made
read-only) is the player's and stays as it is; any other file of the player's stays; a file the importer wrote under a name it no
longer uses (the Alive songs as `.mp3` after an import with an ffmpeg that has only libmp3lame, now `.ogg`) goes when it is
unchanged. The order: those old files out, the manifest replaced in one step (`File.Replace`, never deleted first) listing the new
songs before they are moved in, the songs in (so a crash or a held file in between leaves songs the next import makes again, never
songs taken for the player's), then the manifest once more with the hashes of songs that replaced an older file. A manifest that
does not read (held by another program) stops the import with that reason; it is never taken for "not the importer's". A
`Mods/Music/MX vs ATV Untamed` of the player's own (no manifest), a file or a link of that name is never written. The manifest names
the disc's file name, never a path. The music scan sets each song's source in one write (the song objects are shared with the main
thread) and a change of sources alone makes the music player build its queue again.

**OPTIONS > AUDIO > SOUNDTRACK** (`ReflexSettings.Soundtrack`, `ReflexSongLibrary.Pool`): ALL SONGS (the default: Reflex's own
tracks, the Alive and the Untamed songs together, each song as likely as each of Reflex's tracks), REFLEX SONGS ONLY, ALIVE SONGS
ONLY, UNTAMED SONGS ONLY (that game's songs alone, in the races and in the menus, where they replace the game's themes; Reflex's
tracks while that game's soundtrack is not imported: never silence). YOUR MUSIC keeps its meaning for the player's own songs: OFF
none, MIX IN among whichever soundtrack, ONLY instead of any (while there are some).

**Test.** `sh tests/untamed_import/import/run.sh <scratch> music` (quick runs it too), 2026-11-14 from the disc images: 224 checks
pass (`quick`, with the stadiums: 326). Untamed: the 22 files as the table says, their tags, the music scan finding them as the Untamed soundtrack and never a staging
folder, again with nothing rewritten, a song the player changed (read-only) left as theirs, a deleted song put back, a read-only
manifest replaced, a folder and a file in the way refused untouched, a cancel leaving nothing, a crashed import's staging folder
removed. The pool: SOUNDTRACK x YOUR MUSIC, 12 cases. The installer on made-up songs: another encoder's names (the 3 unchanged
old files removed, the player's retagged one kept), a manifest another program holds (refused, nothing changed), a listed song whose
file is missing (made again). Alive (with `UX_ALIVE_ISO` and `REFLEX_FFMPEG`): see `ALIVE_TRACKS.md`.

## Rider gear (2026-12-13)

`Content/UntamedImport/UntamedGear.cs` (+ `.Rig.cs`, `.Materials.cs`), Unity-free, like the Alive gear (`ALIVE_BIKES.md` "Rider gear").
Each gear MODEL of the disc becomes one `"type": "gear"` folder (`RXMOD.md` "Gear") in `<Reflex game files>/UntamedGear/<slug>/`, its
colourways as pieces, with `"rig": "untamed"` in `mod.json`. Imported from the supported disc: **283 pieces of 56 models** (61 helmets,
60 goggles, 65 suits, 53 boots, 44 chest protectors), about 57 MB, a few seconds.

**Source data.** `MX07Tables.bxml` at the disc's root: `RiderGearType` 1 Helmet, 2 Goggles, 3 Gear (the suit: one model,
`Jerseys_BaseModel`, for every colourway), 4 Boots, 9 Chest Protector; `RiderGear` rows name a model package (`<Type>_Models`) and a
material package (`<Type>_Materials`), and through `StoreProductId` the colourway's title, product line and brand. Hidden store
products, the "No Chest Protector" row and the `*_Generic` models no row names are not imported. Untamed has no SFX map: the converter
writes a flat one per role (`UntamedGear.Materials.cs`).

**Bone merge.** Untamed's rider (`Rider_Hierarchy`, 73 nodes, copied into every skinned model) has Reflex's joints under other names
plus helper bones (twists, deltoid, elbow, knee, toe, two hips). The converter renames the joints to `MXRider_*` and adds each helper's
weights to its joint (a hip helper half to the root, half to the thigh), so the client's fit reads Untamed's rest skeleton as it reads
Alive's. The left foot frame is written in Reflex's convention; the nodes surfaces are bound on are written unturned (some models carry
them mirrored or scaled by 11).

**Rig "untamed"** (`RxGearRig.Rig.Untamed`; Alive's fit is `Rig.Alive`, unchanged). Measured on the rest skeletons (Y up, feet):
Untamed's rider is 7 - 15 % larger than Reflex's (upper arm 1.078, forearm 1.081, thigh 1.018, shin 1.069, hips to neck 1.145,
shoulders 1.076 and hips 1.123 as wide), its arms straight out. The same fit as Alive's (torso by the hip / shoulder / neck anchors,
each limb segment turned and stretched onto Reflex's joints, the feet by the bone frames: Untamed's foot bone is pitched 21 degrees,
Reflex's 13, and the boot box fit then sits the boot on Reflex's sole), with two measures of its own:
* the sleeve: an Untamed suit's sleeve ends at 0.833 of Untamed's forearm (both sides, the one suit mesh), so the forearm reach is
  0.877 / 0.833 = 1.053 (Alive's 0.877 / 0.695 pulled it over the glove); the wrist then shows as much skin as the stock jersey's;
* the torso's width: narrowed across by Reflex's shoulder width over Untamed's (0.93), so a chest protector, which the girth reshape
  does not touch, meets the arms.
Helmets and goggles use the head box (`headBox`: Untamed's reference helmet), suits and boots the girth / boot reshape, as Alive's.

**Chest protectors** take slot 9: an Untamed protector replaces the stock one (over an Untamed suit or a stock jersey). Their materials
borrow `Chestprt_plst_FNL`, the stock protector plastic's program. They are drawn opaque: an Untamed protector's alpha is a plastic /
strap mask, not a cut-out (cut at its ALPHAREF the plates vanished), and the clear plastic Untamed blends is opaque here.

**Screens.** GAME LIBRARY > MX vs ATV UNTAMED: a RIDER GEAR row beside the soundtrack (pieces per slot, the estimated size, new /
older import / imported; chosen when a model is new or outdated). It needs the Reflex game files (the gear installs beside them). The
import converts it after the soundtrack and before the tracks, then `RxGear.Refresh()`: GARAGE > RIDER lists the pieces in each gear
type, by brand and line, tagged UNTAMED (Alive's: ALIVE). The choice is saved as `RxGear.<type>` = `<mod id>/<piece id>` and survives a
restart; a piece no longer installed falls back to the stock piece.

**The rider's name and number** (2026-12-14, `UntamedGear.ImportVersion` 2). Untamed draws them as Reflex does, from the same
kind of run-time plate (read from the disassembled Xenos shaders):
* the suit: `Ridername_Test_Texture` fetched at the second texcoord (uv1), colour = lerp(diffuse, plate.rgb, plate.a), as Reflex's
  `Jersey_FNL` draws `Rider_NamNum_Plate` at uv1. `Jerseys_BaseModel`'s uv1 lays the whole 0..1 plate over the upper back (x -0.68 ..
  0.66, y 4.0 .. 5.35 ft, v = 0 at the top, u growing with x; every other vertex far outside, clamped away). The converter keeps uv1 and
  marks the suit's material `"plate": true`, so the client keeps `Jersey_FNL`'s plate slot.
* the chest protector: each of the 10 protector models has a back number plate surface (`ChstprtNumberPlate_*`, `ChstrprtNmbrPlt_*`,
  `ChstNumberplate_*`) drawing `Chestprotectorname` at uv0, blended. It is written as role `"number_plate"` (no diffuse) and drawn
  with `Chestprt_bck_FNL`, the program of Reflex's protector back plate (`Rider_CP_NamNum_Plate`, alpha blended). Untamed adds a faint
  white panel under the text (alpha + 0.29); Reflex's program has none, so only the text shows.
* which one carries them: Reflex's rule (a protector worn: on its plate, else on the suit). The colours follow the row's
  `InvertTextColors` (0 on every Untamed row: light text, dark edge), written as the piece's `"invertText"`. Only the drawing changes
  (`ReflexRiderModel.PlateText`): the plate flags sent online and kept in ghosts stay the profile's stock gear's.
An import of version 1 shows OUTDATED on the RIDER GEAR row; re-importing writes the plates.

**Texture enhancement** (2026-12-16, `UntamedGear.ImportVersion` 3). Every colour (diffuse) map goes through the Unleashed gear's
texture enhancer (`UNLEASHED_IMPORT.md` "Rider gear: texture enhancement": Real-ESRGAN general-x4v3 + denoise 0.5 + colour anchor,
always 4x), then down by a whole factor (`UnGearEnhanceMath.Downscale`: Lanczos-3 on the colour in the texture's sRGB values, the
box average on the alpha) to the slot's cap, the sizes Unleashed's gear ends at: suit 2048, helmet, boots and chest protector 1024,
goggles 512 (long side). The net factor is 4 where 4x fits, else 2, else 1 (the map is written as before, not enhanced): suits
1024 x 512 -> 2048 x 1024 (63 of them, net 2; the one 512 x 256 suit net 4, the one 2048 x 1024 not at all), helmets 512 -> 1024
(60, net 2), the helmets' 128 cloth liners -> 512 (17, net 4), boots and chest protectors 256 -> 1024 (53 and 44, net 4), goggles
128 -> 512 (60, net 4; their straps use the frame's map). (The larger sizes measured on an installed import, helmets of 1024 and
2048, protectors of 1024, are normal maps.) A whole factor keeps the layout (the UVs). Normal maps are not enhanced (the
network is not made for them) and not resized: the UVs are shared, a normal map smaller than its diffuse is fine; the flat SFX maps
stay 8 x 8. Alpha: no Untamed gear material is a real cut-out (the protectors' alpha test is a mask, drawn opaque), so every diffuse
is made opaque before it goes in; a cut-out would keep its alpha (the enhancer's thresholded 0/255 mask, then the box average
thresholded again: checked on a goggle texture with a made-up binary mask, identical to the source's at 2x). A texture several
materials or colourways name is enhanced once per model. `"enhanced"` (the enhancer's `Id`) is written in `mod.json` and the
model's `import.json`; `GearState(content, model, enhancerId)` marks an import of an older version (2: unenhanced) or one made by a
lesser enhancer than this machine runs (none < classic < network, `UnGearEnhancerRank`) as an update, so the RIDER GEAR row is
chosen again. The import screen makes the enhancer on the main thread before the worker, as the Unleashed screen does, and names
the step in its progress ("ENHANCING THE TEXTURES UP TO 4X ON THE GPU · n DONE", the bar by pieces); `REFLEX_UNTAMED_GEAR_DIR` (a
folder named `UntamedGear`) redirects the screen's install as well as the garage's reading (tests).
Measured (2026-12-16, RTX 3080 Ti, 16 threads): 313 colour maps, 57.7 million source pixels; the whole import through the import
screen on the GPU 340 s (452.2 MB, 376 tiles on the GPU, none on the CPU; the Unity editor in batch mode, the same machine);
the CPU network (.NET 8, AVX2, `tests/untamed_gear --enhance cpu`) 885 s of enhancing, 16 minutes in
all; the classic fallback 13 s. Size: 452 MB with the network (a suit 3.3 MB a colourway, a helmet 1.5, boots 1.6, a chest
protector 1.35, goggles 0.43), 292 MB with the classic fallback, 54 MB without an enhancer (the owner's older import: 57 MB).
Seen on the sheets (on the machine that chose it): logos, text and panel edges come out clean and
sharp and the DXT block noise goes on every slot; what the network loses is the finest fabric texture of the 1024 x 512 suits (a
mesh panel's dot grid smooths away) and tiny unreadable strap text on goggles turns into glyph-like blobs.

**Not imported.** Untamed's gloves (`Gloves_BaseModel`: Reflex's gripping gloves stay), the suit's head, neck skin and eyes (Reflex's
head and skin stay), mud masks, metal flakes and denim detail (no slot in Reflex's programs). **Online:** rx gear is not sent, as with
Alive's: other riders and ghosts show the profile's stock piece.

**Test.** `tests/untamed_gear/run.sh <scratch> --disc <disc> --gear all --check` (2026-12-14: PASS, 97,918 checks, all 283 pieces).
With the enhancer: `--enhance cpu|classic` (and `--ref <an unenhanced run's output>`: every diffuse is its disc size times the
slot's net factor, normal and SFX maps unchanged; `--install <dir>` checks the outdated rule); 2026-12-16 PASS without an
enhancer, with `cpu` (99,694 checks) and with `classic` (100,199, with `--install`).

## Why the converter can't simply be copied in

| Input | What it gives each track | Can it ship? | Replacement |
|---|---|---|---|
| A community Digital Earthworks supercross slot ("a Sketch of a sx Tack", 2015) | the clone base: 951 of its 962 assets (37.8% of Norton's package), 174 entities (gate kit, anchors, scenario actors, crew chiefs, environment, HFTerrain), its sky | No: 820 of its assets are stock Reflex bytes, the rest third-party work with no licence | clone a stock SX level from the player's imported library (SX_FortDodge: same start gate, drop gate and gate collision as the DE kit, 41 of its 45 anchors, all 59 scenario actors) |
| A community free-ride slot (HuCkiT, 2013) | one value, the dirt tint (0.329, 0.290, 0.239, 1) | No | the base terrain material's own value (the default since the dirt-look round), or the constant (`--dirt-tint const`, the older builds) |
| A library built from the Reflex install (8 shaders, 8 exemplar materials, 9 entity prototypes, GL_Hay) | every converted material and entity is a filled-in copy | No (stock bytes) | read at import from the client's game files (`Rfx.Install.Read`), as `AliveInstall` already copies crowd.shader and Water_Wake.shader |
| Microsoft XMemCompress (`mszip.dll`) | LZX for every new package resource | No | an own LZX encoder (`UxLzxEncoder`: packages 6.4 % larger; the core and `RfxData.Lzx` decode them) |
| numpy, scipy, Pillow | LANCZOS resampling and BC1/BC3 encoding of the ground textures, convex hulls and seeded sampling for 27 box-fit collisions, float16 rounding | not in the client | portable C# versions, first adopted in the Python reference so the outputs can be compared |

So an imported track's `.package` differs in bytes from the Python reference's (and with it the offsets in `.database`); every resource
decodes to the same bytes, and `.level` and `.scene` are identical. The C# output is deterministic; its own hashes are the tested build.

## Reuse from the Alive importer

Untamed's resource layouts are Reflex PC's, byte-swapped (texture v6 vs v4, surface / model v4 with the same group record, collis v3, the
0xC0FFFEEE scene container, BXML 0x103EA, `.tdf07` = the Reflex tdf without its size word). What it shares with Alive is the Xbox 360 layer.

- As is: `DiscVolume` / `FolderVolume`; `LzxDecoder` with the `RfxData.Lzx` framing (md5-identical to the converter on all 15,143 LZX
  resources of the 12 levels); `AliveTextures.TiledOffset` / `PackedMipOffset` / the PC texture assembler; `AliveRace.WalkTdf`; the shader
  readers `AliveConverters.Shaders` / `AliveRecipe.Disassemble` (the converter's shader module is a port of them).
- Not as is: `XMem.Decode` (rejects every Untamed resource: their chunks have no terminator); `AliveTextures.ConvertBc` for LIN_DXT1 / LIN_DXT5
  (187 textures; Untamed's linear pitch differs); Alive's DXN path (Untamed needs G16R16F, and its BC4 rounding differs);
  `AliveConverters.Material` (different cull, blend-op and sampler value maps).

## Milestones

1. **M2 (done): read the disc's content.** `UxDisc` and the readers of `UNTAMED_CONVERT.md` ("The foundation").
2. **M3 (done, by the converter's owner): the Python reference on the stock base.** SX_FortDodge from the player's library; the releases
   norton-v7, capitalcity-v5, columbus-v6, denton-v5, harrispark-v6, foothills-v6, weststone-v5, jefferson-v5, wilford-v5,
   bridgeport-v5, fairview-v7, lincoln-v7 pass its checks and the headless race (the arenas' v7 = its water-glare round of
   2026-11-12: the water reflects a copy of the level cube with the stadium lights dimmed, no white bloom blobs). They carry its two rounds of 2026-11-11 after the
   owner's first ride ("the dirt is very bright and uses the same patterns everywhere"): the stock supercross ground (SX_FortDodge's
   own dirt layers; a lighter racing surface, a darker infield and an edge line generated around each track) and, in the two
   arenas, a shore colour taken from that ground.
3. **M4 (done on Windows): the stages and the builder in C#**, compared with those releases on all 12 levels (`UNTAMED_CONVERT.md`);
   the ground and shore of the releases before them (norton-v6 ... lincoln-v5) remain as builder options, still compared.
4. **M5 (v1 written, not yet run in the game): the import**, above.
5. **M6: polish.** An MX vs ATV Untamed filter in the browser (like MX vs ATV Alive), an ENDUROCROSS label, menu pictures from the disc's UI.
6. **The nationals (done but for the in-game check): `UNTAMED_NATIONALS.md`.** The 12 finals (Del Sol as delsol-v8, M11) are in the
   converter (byte for byte with fresh builds of the nationals reference and its releases), in `check/expected.txt` and in the import.

## Open

- **In-game check.** No Unity editor on the machine this was written on (the compile and the Mono run above are outside it). Not run:
  Unity's own compile and asset import, the screens, a gamepad on them, an import inside the client (its time and memory there are
  unknown), riding an imported track.
- **Memory after an import.** The conversion needs over 1 GB for a while (peak working set 1.6 - 1.9 GB on .NET 8). Under the client's
  Mono in the embedding host the process stayed at 1.0 - 1.7 GB private bytes after an import (1,361 MB after 4 stadiums, the same after
  18 more collections with 50 MB live): Boehm keeps the heap for reuse and did not give it back. Whether the player does the same is
  not measured; the shell logs the managed heap (used / reserved) when an import ends. If it holds there: lower the converter's
  transient peak (not found by capping threads: 2 threads left 1,047 MB), or tell the player to restart after a large import.
- **Two clients on one Mods/Tracks, macOS / Linux.** A staging folder whose `lock` is held open belongs to a running import and is left
  by the clean-up (first shell start, FIND TRACKS, import). Windows enforces that lock between processes; Unity's Mono elsewhere may
  only track it inside one process, in which case a second client started on the same folder could remove a running import's staging
  folder (that stadium then fails; nothing half-written is published). Not run on macOS.
- **macOS.** The converter and the import test have run on Windows only. `tests/untamed_convert/check/expected.txt` must hold there too (the ground maps
  take `exp`, `log` and `pow` from the converter's own arithmetic, not from the platform's C library, for that reason).
- **The look of the new ground and shore in the game.** The reference's owner rode norton-v7 ("dirt is much better and water is
  fine"); the other 11 tracks' ground and the arenas' new shore colour have only passed the offline checks, in the reference and here.
- **A stadium imported next to a hand-installed copy** is listed twice, the import under MX vs ATV Untamed and the hand-installed copy under CUSTOM TRACKS, with nearly the same name (both `mod.ini` say
  "<name> (Untamed)"); the results tell the player the older folder is still there.
- **A track ridden since the start and then re-imported**: `TrackMods.Release` closes its package file first; models and textures
  the client already loaded from it stay until the next start (the same bytes unless the converter changed).
- Menu pictures from the disc's UI.
- **The nationals in game.** Not ridden yet. A 4,096 heightfield (Copper Valley, Pine Lakes, Split Oak A and B) is new to the client:
  frame rate, load time, the far edges, and the client's own resource reader, which caps a resource at 64 MB (`RfxData.cs`, `Bxml.cs`)
  while such a track's `NAT_BE_DISP.texture` decodes to 85.3 MB (the core's reader allows 256 MB).
- **Memory of a national import in the client.** Under Unity's Mono (the client's runtime, measured outside Unity in a 64-bit host) a
  2,048 national peaks at 2.0 GB of process memory (51 s), a 4,096 one at 2.7 GB (71 s; .NET 8: 1.85 / 2.28 GB, 32 / 41 s), Del Sol (2,048,
  the heightfield under the rock) at 2.8 GB (72 s; .NET 8: 2.27 GB, 43 s), and Boehm keeps that heap after the import.
- **The two DLC levels.** Without SX_DLC01_FreightYard and NAT_DLC05_Dalton no national but Del Sol can be imported (10 and 7 tracks need them; the
  three Dalton assets of Copper Valley's and Kittery Point's white oaks are pinned to Dalton's copy, though NAT_Stillwater and
  TRX_Lynchburg may hold the same bytes). No fallback is built.
- The outdoor freestyle venues.
- **The heightfield over the rock (done, M12 / M13 of `UNTAMED_NATIONALS.md`).** Every national with terrain parts (all but Sutherlin)
  keeps its heightfield under the visible rock and draws the bump eraser (`--hf-under-parts erase`); the `teeth` part of
  `tests/untamed_convert/check` gates each. To check in game: the bridge and tunnel decks of Kittery Point, Pine Lakes and Crawley Creek,
  where the rider now rides the deck's own collision and the tunnel underneath is open.
- **The freestyle arenas in game through the import.** The reference's owner rode its first arena builds (v1: "they look good"; the
  ramps' missing grating was fixed after that); the final builds (v3) and this importer's identical files have passed the offline
  checks and the reference's headless free-ride load check only. To look at in game: navy / red ramp side panels, RBW Center's dark
  funbox frame, the Untamed logo on the jumbotrons, the wheels on the steel of all five THQ Spectrum ramps, and THQ ramp 5216299,
  whose Untamed riding faces are about 0.7 ft wider than its drawn plate on one side (Untamed's own geometry, kept: a wheel can sit
  on an invisible strip just past the plate edge).
