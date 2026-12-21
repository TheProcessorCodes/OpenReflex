# MX vs ATV Untamed outdoor freestyle worlds: port plan and record

The four outdoor freestyle tracks of MX vs ATV Untamed (the freestyle areas of the Sutherlin Valley, Clearwater, Del Sol and Copper
Valley worlds) are built by the C# importer (`Unity/Reflex/Assets/Scripts/Content/UntamedImport`) as free-ride tracks on their national's
world pipeline. This is a byte-for-byte port of the reference converter's "fmxworld" work, done as the nationals were
(`core/plan/UNTAMED_NATIONALS.md`): only what these four builds reach, merged into the existing C# (no stadium, arena or national output
moves), each piece and each whole track checked against a fresh reference run.

## 1. The four tracks

Each is a free-ride build (`--kind sx --slot 1`, slot `Beta_Fmx_Track_Slot_1`, mod.ini `kind = freeride`, name `<display> (Untamed)`) of
Untamed's freestyle area, on the matching national's world: the same base (NAT_Bedford, here with the free-ride kit), terrain, ground look,
trees, scenery, sky / light and water options, minus the race-only options and the national-course entity fixes.

| Short (level key) | Display | Disc level | National | HF | Centre (Untamed x, z) | Lift ft | Reference final |
|---|---|---|---|---:|---|---:|---|
| sutherlin-fmx | Sutherlin Valley Freestyle | Sutherlin_Valley_WORLD | sutherlin-v7 | 2,048 | (-434, 1998) | 10 | sutherlin-fmx-v1 |
| clearwater-fmx | Clearwater Freestyle | Clearwater_WORLD | clearwater-v6 | 2,048 | (426, 1869) | 103 | clearwater-fmx-v1 |
| delsol-fmx | Del Sol Freestyle | DelSol_World | delsol-v8 | 2,048 | (-1614, -1606) | 239 | delsol-fmx-v1 |
| coyoteridge-fmx | Copper Valley Freestyle | CoyoteRidge_WORLD | coyoteridge-v6 | 2,048 | (1357, 1852) | 297 | coyoteridge-fmx-v1 |

- Since 2026-11-17 (section 7) every square is 2,048 ft around the freestyle area alone: the ridable area; outside it the world is
  render-only scenery. Before, each was 4,096 ft (centres (-434, 1120), (-774, 1040), (-828, -130), (828, 828)), Clearwater's and Del Sol's
  holding the national course too (ridable terrain with its painted groove, no race dressing): the reference's releases, sections 2 - 6.
- The race line file is `AI/<Level>-fmx.tdf07` (Untamed's AI freestyle lines): the terrain stage reads it, the forest guard and the
  heightfield pin under the rock use it (the builder's guard tdf, never shipped), nothing ships it.
- The rows (`UxCommon.FmxWorldLevels`) are not disc rows: the disc name still means the national. `Level()` finds a world by its short
  name, `LevelKey` is the short name, the work store is `<Level>-fmx`, and the crop (`LevelHf`) and lift (`LevelYLift`) rows are keyed by
  the short name first, then the disc (`UxCommon.LevelHfRow`, `YLift`). Tables written in the national's crop frame (the forest's
  Clearwater pit box, the tunnel boxes) are moved by `UxCommon.FrameDelta`.

## 2. What was ported (the reference's fmxworld changes)

The reference's fmxworld tools are the merge of the nationals tools and the freestyle tools (which the C# already mirrored) plus the fmxworld
work. Its diff against the merged stage tools (about 500 lines, verifier files apart) is what was ported:

| Python | C# | Change |
|---|---|---|
| ux_common | `UxCommon` | the 4 rows, `IsFmxWorld`, `IsWorld` (= national or world: the world machinery), `PolicyMode` ("nat" on every world), `LevelHfRow` key first, `FrameDelta`, `LowLayerBoxes` in the row's frame, `YLift` key first (Del Sol 239), `FmxWorldStart` (pinned free-ride poses), `FmxWorldRideOwn`, `FmxWorldGrooveRx`, `LevelKey` / `WorkName` |
| ux_base | `UxBase.FreerideExpect` | NAT_Bedford free-ride kit (Base 16, FreeRide 12) |
| ux_level | `UxLevel` | world rules on `IsWorld` (shift, crop, LOD, `+outside`, the national record with the world's own `hf`); the pinned start (`FindPinnedStart`, `synth.layout_first`); `FMXW_DROP_TYPES` (rule `+fmxworld`: no race-only entity); `+editorsurf` (a ModelRSData on the Editor_Default cube surface: Copper Valley's Flatbed_Truck 5103721) |
| ux_entities | `UxEntities` | the world drops on `IsWorld`; the pinned layout tried first |
| ux_terrain | `UxTerrainStage` | rock walls / lift term / nat ground on `IsWorld`; the edge rule anywhere on every world; the freestyle lines in the crop frame |
| ux_freestyle | `UxFreestyle` | carried faces indexed on the cropped trncol; kind-15 funbox carriers (a second pass, primitives tessellated: `UxCollision.PrimTrianglesOf`); own-collision ramps (Clearwater's VertWall); the world re-pose acceptance |
| ux_water | `UxWater.Nat` | world switches; the dry course also reads the national's race line (`CoursePoints`, `UxDiscLevel.ReadTdf(file)`) |
| ux_dirtlook | `UxDirtLook` | the world's own groove material (`extraGrooveRx`, Copper Valley `^CR_Freestyle$`), passed as a parameter (the reference's module global) |
| ux_forest | `UxForest` | Clearwater's pit box moved by `FrameDelta` (the record keeps the national's box) |
| ux_backdrop | `UxBackdrop` | `IsWorld` |
| ux_partlook | `UxPartLook` | hf-blend with several rock textures (Del Sol's square holds DS_Rock01 and DS_Rock02): `BuildBlendMulti`, `WeightField(..., triG)`, the per-material gains of `PartRockBlend` |
| ux_build_track | `UxBuildTrack` | base NAT_Bedford with the free-ride kit; level env / reflection name / tuff exception on `IsWorld`; `GuardTdf` (forest, `--hf-under-parts client`); the `freestyle_world` build_info record; implicit world defaults in `Parse`; the 4 `Table` rows; `PORTED_NATIONALS` holds them |
| ux_package | `UxPackage.ModIni` | the world's free-ride note ("the outdoor freestyle area's ramps and jumps in the open world") |

Reference behaviour reproduced in the first port (v1 parity), not fixed:
- `ux_freestyle.ramp_materials` shifts the already-shifted level.json matrices a second time on a world, so its boxes miss the carried faces
  and a world gets no freestyle ramp materials. (Fixed since: section 6.2.)
- With the edge rule anywhere and the freestyle 'wide' rule both on, a far triangle is counted in both lists: terrain.json
  `heightfield.edge_rounds[].moved` counts it twice (the edge set, and so the heightfield, is the same).
- The backdrop cell names replace every '-' of the name: `UXB_sutherlinmfmx_<a>_<b>` (the Ground texture keeps `UXB_sutherlin-fmx_Ground`).
- An empty race corridor (no race line): scipy's distance transform of an all-true mask measures to a phantom feature at (-1, 0)
  (`UxDirtLook.Edt2`), so the zone grid's corner cell counts as track.
- The carried-faces collis's source text names `work/<disc>/...` (the reference's `lv.disc`), not the work store.

## 3. Verification

Fresh reference builds (`tests/untamed_convert/reference/fmx_build/ref_fmx_build.py`, local and git-ignored: the reference's own command
line from its build_info, every stage fresh, its work roots redirected into scratch; a `--level-env` build first runs Sutherlin's national
level stage for the calibration) were compared with the C# builds (`reference/fmx_build/run.sh`, a copy of nat_build) and with the
reference's releases (the installed `Mods/Tracks/Untamed/<short>-v1` copies are the same files):

the four files (.level and the flag-patched .scene byte for byte, the database as a document apart from the Heap / Package offsets,
the package by decoded resources in order, also through the client's resource reader), mod.ini (the author and description wording apart)
and build_info.json as a document (the environment fields apart), plus the 115 switches of `UxTrackOptions.Record`. Stage outputs were
compared file by file on the way (level, terrain, meshes, collision, materials and textures equal apart from paths and tool hashes). Each
fresh reference build equals the reference's release on all four sha256s, so the release and the fresh build are one target.

## 4. Importer, UI and tests

- `UntamedImporter.KnownTracks`: the 4 rows (`tools/formats/untamed_disc.py --csharp`, whose table gained them): the national's level files,
  their own `-fmx.tdf07`, named `<national> Freestyle`. `UntamedKnown.World` (mode fmx on a *_WORLD level); `FreeRideOnly` holds, so the slot
  is Beta_Fmx_Track_Slot_1, the kind label FREESTYLE (FREE RIDE) and the track checks those of a free-ride track.
- Library needs (`OwnLevels`): a world's come from its options, as a national's (water, glass, sponsor wraps, stock trees), not the arenas'
  NAT_Concord wrap; `OtherDiscLevels`: no screen still level (a world has no screen); `--level-env untamed` needs Sutherlin_Valley_WORLD of the
  same disc (Clearwater, Del Sol and Copper Valley).
- `SameTrackFiles`: a world needs `UxBuildTrack/7` (section 8b; /6 with section 8, /5 before). `EstimatedBytes`: the measured size (`NationalMb`). The manifest's base is NAT_Bedford.
- UI: 34 tracks; the outdoor freestyle areas are free-ride tracks (texts in `OpenShell.UntamedImport.cs`).
- Tests: `tests/untamed_convert/check` builds the 4 after the nationals (rows `<short>/track/*`, `<short>/work/*` added to expected.txt);
  the import test's `fmx` part (in `quick`); the scan test expects 34 tracks.

## 5. Results

| World | Parity (fresh reference and release) | C# build, .NET, 16 threads | Package / logical | Resources | Scene bytes | Reference |
|---|---|---:|---|---:|---:|---:|
| sutherlin-fmx | PASS: level, scene, database, package, mod.ini, build_info | 44 s | 105.6 / 188.2 MB | 1,508 | 739,068 | 11 min |
| clearwater-fmx | PASS | 50 s | 104.9 / 183.2 MB | 1,047 | 442,045 | 20 min |
| delsol-fmx | PASS | 64 - 92 s | 111.2 / 190.1 MB | 1,912 | 616,101 | 24 min |
| coyoteridge-fmx | PASS | 54 s | 106.9 / 193.3 MB | 1,279 | 777,225 | 9 min |

(reference times with other work running; the .level of all four is the arenas' free-ride .level, `TestedFreeRideLevelSha256`)

Fixes found on the way (each checked on the stadiums too):
- `UxFreestyle.Inv3` (the carriers' np.linalg.inv): numpy's OpenBLAS dgesv scales the column by the reciprocal pivot and solves the upper
  system column by column with the inverted diagonal; the plain divisions missed Clearwater's funbox (a yaw of 73 degrees) by an ulp. The
  new form equals numpy on 501 of 501 probed float32 Y rotations (151 before).
- The part look runs before the carrier bounds widening (the reference's order; only an arena-free world has both).
- `UxDirtLook.Edt2`: an empty corridor no longer throws (the phantom feature).
- `UxDirtLook.TOOL_MD5_FMXW`: the worlds record the fmxworld ux_dirtlook.py's md5.

Memory (`UxHfUnder`): Del Sol Freestyle's heightfield under the rock has 21.3 M part samples (20.4 M visible) and 18.4 M kept-ground samples
on its 4,096 grid (the national: 4.9 M and 3.2 M). The part samples are now streamed in chunks (bounds and count, hidden flags, the exact
fill: no 511 MB sample array), the kept-ground samples too, each keeping its two cell offsets instead of four weights (recomputed by the same
expressions), and the targets and deficits are recomputed rather than stored; the builder collects after the step. Same bytes (fmx_build
Del Sol PASS after each change; the national Del Sol is checked by expected.txt). The C# build's process peak went from 4.7 to 3.6 GB.

Imports measured through `UntamedImporter.Import` (one track per process, 16 threads, from the disc image and the client's game files; the
Mono runs on Unity's `mono-2.0-bdwgc.dll` (unityjit profile) in the parent's 64-bit host, the peak read from outside the process):

| Track | .NET 8 | Unity Mono |
|---|---|---|
| Clearwater Freestyle | 44.2 s, peak working set 1.99 GB | 80.1 s, 2.46 GB |
| Del Sol Freestyle | 82.9 s, 3.53 GB | 171.8 s, 4.41 GB |

Work store + staged track at most 410 MB (within `StagingBytes`, 450 MB); the longest work path below the store 54 characters.

expected.txt: 4,533 rows added (28 track rows, 7 per world, and the work stores), written by `--write-expected` on a fresh scratch; the
21,110 rows before are unchanged (diff: additions only).

## 6. Intended divergences from the reference (2026-11-17, after the first ride)

The C# importer is the source of truth for the worlds from here on; these builds differ from the reference's releases on purpose.

1. **Wheel drag (FrictionZones L1).** The worlds copied NAT_Bedford's zones: L1 wheel drag 1 on the race course, 2 off it, 3 on grass. A
   freestyle world has no race corridor (only the painted groove counts as course), so nearly the whole map got 2 or 3 and the bikes were
   speed-capped (Del Sol Freestyle about 44 mph, Copper Valley 56 - 59 mph). Now `UxDirtLook.NatZones(..., freeDrag: IsFmxWorld)` writes the
   course value (1) on every cell; L0 grip, L2 dust and L3 audio are as before. Record: `zones.nat.wheel_drag`. Nationals and every other track
   unchanged (expected.txt).
2. **Ramp materials.** The reference's `ramp_materials` shifted the already-shifted level.json matrices a second time on a world, so its boxes
   missed the carried faces and the worlds got none of the arenas' ramp material fixes (Funbox_Metal white Editor_Default_White, the ramp side
   panels without the program colour). `UxFreestyle.RampMaterials` now places them as they are: the worlds get the same fixes as the arenas
   (Funbox_Metal / CW_Funbox_Metal / DS_Funbox_Metal: the literal albedo UXL_272220; RampSideBlue / Red / White: the tinted UXP_cement2_*
   textures). The arenas have no shift: byte-identical.

3. **The bump eraser (`--hf-under-parts erase`, `UNTAMED_NATIONALS.md` M12 / M13).** All four worlds take it (Del Sol Freestyle had `client`,
   the other three no `--hf-under-parts` at all, as their nationals): the ridable heightfield is the `on` solution and one more bump model
   per 1,024-sample block zeroes the client's RT_Bump lift around the visible rock, so the lifted terrain no longer shows through it.
   Sutherlin's national has no terrain parts, but its world's 4,096 square has (rock outcrops, the river gorge): it needs the eraser too.
   The check's `teeth` part now scans every world after its build (`UxCommon.IsWorld`); the race corridor of a world is its freestyle lines
   (the builder's guard tdf). Gate (`TeethLimits`, the nationals' rule: the measured residual + about 15 %, a corridor of at least 2 ft2;
   the lift may add at most 10 ft2):

   | World | v1 (the installed release) | with the eraser | in the corridor | the lift adds | erased samples (models) | limit (corridor, all) |
   |---|---:|---:|---:|---:|---:|---|
   | Sutherlin Freestyle | 133,114.0 ft2, 108 clusters | 1,096.0 ft2, 61 clusters | 1.6 | 0.7 | 403,307 (12) | 2, 1,260 |
   | Clearwater Freestyle | 310,710.1, 11 | 412.2, 21 | 0.0 | 1.2 | 205,357 (6) | 2, 475 |
   | Del Sol Freestyle | 5,632.5, 93 | 365.5, 21 | 11.1 | 1.1 | 650,599 (14) | 13, 420 |
   | Copper Valley Freestyle | 104,009.9, 127 | 2,746.2, 126 | 0.0 | 1.0 | 356,336 (12) | 2, 3,160 |

   (v1 scanned with the same `UxHfEraser.Scan` on the v1 builds; there the lift alone added 63,978 / 177,095 / 5,039 / 18,257 ft2.)
   **The residual is the heightfield's own**, the same with and without any lift (the lift adds 0.7 - 1.2 ft2 after the eraser), and no
   kept-ground bound is violated. The deep clusters were looked at:
   - Sutherlin (up to 50 ft: x 1634.7 z 980.8, 49.4 ft; x 2030.2 z -176.6, 46.6 ft; x 1389.7 z 65.8, 36.6 ft; x 1424.9 z 1628.1, 31.5 ft): tall
     rock cliffs (the heightfield climbs 92 -> 297 ft within 7 ft at the deepest). A 1 ft heightfield cell cannot follow a vertical face: its
     triangle stands in front of the face, at most 0.92 ft (the scan's sheet: depth / slope; p90 0.2 - 0.6 ft). As the nationals' cliff lips.
   - Del Sol (22.6 ft at x -859.0 z 964.7: the national's known undercut DS_Rock01 cliff; 19.9 ft at x 670.0 z 1026.2; the 90 ft maximum in a
     cluster under 5 ft2): the same class, sheets at most 0.57 ft.
   - Del Sol's 11.1 ft2 in the corridor: one cluster, 10.7 ft2 at x -1105.7 z -1356.0 on the freestyle lines (the bowl), at most 0.46 ft deep
     (p90 0.22 ft), 60 % kept-ground cells: kept ground held by the kept-ground bound (V7.1, 0.45 ft) over a thin rock piece, as the
     national's 1.0 ft2.
   - Copper Valley: many shallow clusters (at most 4.1 ft deep, most under 1.6 ft) on kept-ground lips (60 - 100 % kept-ground cells) beside
     the mesa rock; the world's square holds far more of them than the national's (209.9 ft2).
   Not changed, as on the nationals: letting the kept-ground bound yield would lower ridable lip ground and open notches behind the
   single-sided rock; none of it is the lift, so the eraser cannot help there.
   Memory: the erase mode holds the `on` solve's samples through its three teeth scans: Del Sol Freestyle's import peaks at 4.0 GB (.NET 8)
   / 4.6 GB (Unity Mono), Copper Valley Freestyle 3.4 GB (.NET); the eraser builds take 57 - 86 s on .NET, Del Sol Freestyle 138 s on Mono.

4. **Invisible carriers (the user's invisible wall on Del Sol Freestyle's funbox).** `UxFreestyle.WidenCarriers` gives a carrier whose model
   bounds do not hold its merged collision a bounds-only model copy `UXR_<model>` and re-points the entity's ModelAsset at it, its
   SurfaceAsset left on `<model>`. The client never reads SurfaceAsset: `ReflexScenery.LoadModel` reads the model **and its surface by the
   ModelAsset name**, finds no `UXR_<model>.surface`, warns "model ... skipped" and draws nothing, while the entity's collision (the funbox's
   box and deck, DriveOn 1) stays: the black steel deck with the THQ banners on Untamed's mound was an invisible box. Present since v1 (the
   reference renamed the model alone; v1, b158f923 and the 5a4fa8f0 / 94a3b094 builds hold the same scene). Fix: each variant ships its
   entity's surface under the same name (same bytes) and the entity's SurfaceAsset names it (as `UxBuildAssets.FilterDropped`'s part
   variants always did). Tracks with a widened carrier: the four worlds and THQ Spectrum Freestyle (an arena: one FS_kicker_Axcal,
   Untamed id 5216299, bounds 0.13 ft short, so that kicker was an invisible ramp there too); no national or stadium has a carrier.
   The check's `walls` part (`tests/untamed_convert/check/Walls.cs`, in `all` after each world's build, or `walls --track-dirs a;b` on any
   built folders): FAIL when any model the scene draws cannot be loaded as the client loads it; it also places every collision mesh and every
   drawn model (LOD 0, the model's node matrix, the entity matrix) and lists the collision with no drawn surface or heightfield within 1 ft
   (buried samples left out), the gap and the entity, and the colliding entities' up-facing drawn faces with no collision. Those lists are
   Untamed's own: its collision hulls are coarser than its models (rocks 5 - 6 ft, tents, buildings, flood lights, the funbox box ends 3 - 4 ft
   beside the drawn ramps), the same in Untamed, so they are reported, not gated.

5. **UV1 atlases drawn on UV0 (the CLEARWATER FMX sign).** Clearwater's VertWall_Wood is, in Untamed's pixel program,
   `FreestyleVertSignage (tf1, interpolant r6) x FreestyleVertWall_Wood (tf2, r5, with the normal map tf3) x the lighting ramp`: the signage is a
   0..1 atlas on the mesh's UV1 (a wood strip above the CLEARWATER FMX banner), the wood tiles on UV0 (-8.9 .. 20.3). The material stage picked
   the signage as the diffuse of Template_Diffuse_Nrm, which samples it on UV0: the atlas tiled 29 times across the wall, the sign came apart.
   The same holds for the AO-baked materials of the worlds (picnic tables, Sutherlin's lumber stack and wooden bridge, Del Sol's crater deck
   and observatory sign, Copper Valley's buildings: an AO atlas on UV1 times a tiled texture). Rule (`UxMaterials`, freestyle worlds only): when
   the picked diffuse is fetched on another interpolant than the normal map, another diffuse candidate shares the normal map's, and the mesh's UV0
   is tiled (`uv0_in01` < 0.5) while its UV1 is a 0..1 atlas (`uv1_in01` >= 0.99), the material becomes Template_Diffuse_AO with that UV0 texture
   as the diffuse and the atlas in the AO slot on UV1 (the client: `D x (1 - (1 - ao.rgb) k)`, Untamed's product; the normal map and the ramp
   term are not drawn). The nationals and arenas keep their materials (expected.txt unchanged there); the nationals hold the same AO-baked
   buildings (the next step, once the worlds have been ridden).
6. **The object audit** (the check's `walls` part, after 6.4): every Untamed entity with a render surface inside the square (level.json, kept
   or dropped) is placed as Untamed draws it (its model's top LOD, the model's node matrix, the entity matrix, the lift, a carrier's recorded
   re-pose translation; groups on a material the build drops left out) and sampled; a sample counts as drawn when our drawn geometry (as the
   client loads it) or the heightfield is within 0.5 ft (outside the square: the backdrop's; under the heightfield: out of reach). A kept object
   drawn over less than 90 % of its reachable render area is missing or partly missing (FAIL on the worlds, listed on the arenas and the
   compound); the objects a rule drops are listed by type and rule (animated people and birds, camera men, the race-only drop gate, the sky
   dome, the ad template, the dropped-material filter's EoW blenders, the rollout's parked props), and so are the kept objects Untamed collides
   with and ours does not. A third check lists the materials of the kept objects that still draw a UV1 atlas on UV0 (5.: FAIL on the worlds).
   Rigid multi-node models (the parked cars, the sawmill) are counted but not sampled (no node matrices per group).

   | Track | Untamed objects (render surface in the square) | kept / drawn >= 90 % | dropped by a rule | Untamed collides / ours | invisible before (6.4) | UV1 atlas on UV0 before (6.5) |
   |---|---:|---:|---:|---:|---:|---:|
   | Sutherlin Freestyle | 1,485 | 1,449 / 1,449 | 36 | 516 / 516 | 3 (funbox, SV_Wooden_Bridge, an FS_360_Axcal) | 5 materials (the lumber stack, the wooden bridge, the picnic tables) |
   | Clearwater Freestyle | 566 | 519 / 519 | 47 | 450 / 447 (Billboard03 render-only, 2 Portajohns on Editor_Default) | 3 (funbox, 2 FS_360_Axcal) | 2 (VertWall_Wood: the sign; the picnic tables) |
   | Del Sol Freestyle | 816 | 780 / 780 | 36 | 562 / 562 | 1 (DS_Freestyle_FunBox) | 6 (the crater deck's four, the observatory sign, the picnic tables) |
   | Copper Valley Freestyle | 1,081 | 1,060 / 1,060 | 21 | 820 / 820 | 0 | 11 building materials |
   | RBW Center / Southbend / THQ Spectrum / West Lake | 211 / 232 / 216 / 180 | all drawn | 9 / 12 / 9 / 9 | all / 150 of 153 (3 parked) / all / all | THQ Spectrum: 1 FS_kicker_Axcal | 0 |

Tests of this round (2026-11-18, the invisible carriers and the UV1 rule): `check all` 174 checks, the 8 failures the four worlds' rows
(rewritten: their track files, build_info and the rule's materials), every other row unchanged (the round's first step had rewritten THQ
Spectrum's and the worlds' rows for 6.4); the walls, objects and materials gates PASS on the four worlds, the arenas and the compound list
nothing; the import test `quick` 386 checks, 0 failed (the Alive part skipped); the scan test PASS (35 tracks, the table against
untamed_disc.py); the game assemblies compile with Unity's compiler, 0 errors.

Tests of this round (merged with untamed-nationals: M12 / M13, the loading compound, the core's free-ride course drag): `check all` PASS
(157 checks: 35 tracks; every non-world row of expected.txt = untamed-nationals'; the teeth gate on the 11 nationals with parts and the
4 worlds), the scan test PASS (35 tracks), the import test `quick` 393 checks, 0 failed (the cancelled scan's disc-image check run with
nothing else holding the image; the Alive soundtrack part skipped: no Alive image given), the game assemblies compile with Unity's compiler
(0 errors). Installed for the user through `UntamedImporter.Import` as `Mods/Tracks/Untamed/<short>` (sutherlin-fmx, clearwater-fmx,
delsol-fmx, coyoteridge-fmx: the tested build, 48 - 60 s each); the v1 folders moved to `Mods-backup-2026-11-17/`.
The core's own fix (untamed-nationals ef3f1ca2: a drag class above 1 read as 1 in a custom track's free ride) covers the same speed cap
from the client side; the converter's course drag (6.1) holds with any core.

## 7. Trimmed to the freestyle area (2026-11-17, branch untamed-fmx-trim)

The owner: "remove collision stuff outside of the freestyle area. We don't need the full national track there or anything. Just the scenery
elements that are visible from the freestyle area." Each world was a 4,096 ft square (97 - 124 MB; Del Sol Freestyle's import peaked at
4.6 GB under Unity's Mono, the most of any Untamed track), and Clearwater's and Del Sol's squares held their whole national course, ridable.

### 7.1 Design

**The ridable area is the heightfield square, now 2,048 ft, centred on the freestyle area.** The heightfield is the terrain's collision: every
foot of it is ridable, so the ridable area cannot be smaller than the square, and the square cannot be smaller than 2,048 (the client takes
only 2^k or 2^k + 1 samples; 1,024 does not hold any freestyle box: Del Sol's is 1,120 x 1,096 ft, Copper Valley's 1,854 ft wide). All four
freestyle boxes (the row notes: freestyle-only entities, ramps, every -fmx.tdf07 point, the freestyle starts) fit 2,048 with room:

| World | Freestyle box (Untamed x, z) | Centre (was) | Square (Untamed) | Margins box -> edge W / E / S / N ft |
|---|---|---|---|---|
| sutherlin-fmx | -1154..286, 1329..2668 | (-434, 1998) (-434, 1120) | x -1458..590, z 974..3022 | 304 / 304 / 355 / 354 |
| clearwater-fmx | -208..1059, 1199..2539 | (426, 1869) (-774, 1040) | x -598..1450, z 845..2893 | 390 / 391 / 354 / 354 |
| delsol-fmx | -2174..-1054, -2154..-1058 | (-1614, -1606) (-828, -130) | x -2638..-590, z -2630..-582 | 464 / 464 / 476 / 476 |
| coyoteridge-fmx | 430..2284, 1656..2661 | (1357, 1852) (828, 828) | x 333..2381, z 828..2876 | 97 / 97 / 828 / 215 (lines: 351 / 133 / 1167 / 243) |

(Copper Valley's square stays 4 ft inside the Untamed world's north edge, z 2880, as before; its box's west and east ends are props: its
freestyle lines run x 684..2248.) The national course of Clearwater and Del Sol lies wholly outside the new squares: nothing of it is ridable.

**Outside the square everything is render-only scenery, nothing has collision.** The nationals' crop machinery already does most of it:
- terrain: the backdrop (`--backdrop terrain3`: every Untamed terrain triangle outside the square, the rock walls too, render-only, with the
  far tint) and the forest (the whole world's trees, as before);
- terrain parts (rock with collision) come only from the trncol triangles reaching the square + 48 ft (`UxNational.CROP_MARGIN_FT`);
- entities wholly outside the square: a national drops them (rule `+outside`). A freestyle world now keeps the scenery among them that is
  in view of the freestyle area, drawn without collision (rule `+farscenery`, `UxLevel.FMXW_SCENERY_HALF_FT`): every CollisionRSData /
  ModelRSData entity (and a demoted one) within 2,048 ft of the square's centre in x and z (the 4,096 square the worlds had) becomes a
  ModelRSData with no collision, as `--render-only` does; its collision assets are not converted. Physics props there (picnic tables,
  cones, crash cushions, the national's signs) are dropped as before: they would fall through the backdrop. Beyond 2,048 ft: dropped
  (`+outside`), as before (the end-of-world models `--keep-far-scenery` names stay, render-only).
- entities that cross the edge keep their collision (part of them is reachable).

**The edge.** The client resets a rider for where he is (`core/game/free_ride_borders.h`, `loop_player.c` 0054f330):
- original borders: a rider within 30 ft of the heightfield's edge (the terrain's `EdgeBuffer` -30) is put back (out-of-bounds reset), so he
  never reaches the edge;
- OPEN REFLEX "free ride without borders" (no invisible walls): no reset zone; a rider past the heightfield's real edge who has been in the
  air for 4 s (the fall net) is put back the same way. Past the edge he drops through the render-only backdrop, as at the edge of every
  national and stock free-ride map; no invisible wall anywhere (nothing outside has collision).
The free-ride start is pinned on Untamed's freestyle start (`FmxWorldStart`), 300+ ft from any edge. The freestyle lines come at most
133 ft (Copper Valley, east) to 243 ft from an edge; the ramps lie inside the boxes above.

**What the trim changes in memory and size.** The heightfield, DISP, footprint, zones and every per-sample stage (terrain, the
heightfield under the rock, its teeth scans) scale with the square: 4.2 M samples instead of 16.8 M. Rock parts outside the square are no
longer parts (no hf-under-parts samples there).

**Gates.**
- the teeth scan stays a FAIL gate for every world (`TeethLimits`, re-measured on the trimmed squares);
- the ridable-area check (`UxNational.RidableCheck`, run by the builder on every freestyle world, a build problem when it fails, recorded in
  build_info.json `freestyle_world.ridable`): every entity of the final scene with a collision asset reaches the square (its collision's xz
  box overlaps it; how far it reaches past the edge is recorded), no `+farscenery` entity carries collision or is drawn inside the square,
  and every entity drawn from an Untamed collision entity that reaches the square carries its collision (the `--render-only` ids apart);
- every non-world row of expected.txt unchanged.

### 7.2 Results

| World | Track folder | DISP (stored, LZX) | Build (check, .NET) | Ridable check: collision entities (crossing the edge) / far scenery drawn / kept collision | Teeth all (corridor), was |
|---|---|---|---|---|---|
| sutherlin-fmx | 106.7 -> 54.1 MB | 64.5 -> 14.7 MB | 62.7 -> 33.4 s | 385 (0) / 301 / 373 of 373 | 28.0 (1.6) ft2, was 1,096.0 (1.6) |
| clearwater-fmx | 105.6 -> 58.4 MB | 65.4 -> 16.2 MB | 52.0 -> 35.1 s | 376 (1: CW_TelephoneLine4's wires, 477 ft past) / 63 / 374 of 374 | 1.0 (0.0), was 412.2 (0.0) |
| delsol-fmx | 112.2 -> 55.2 MB | 66.5 -> 17.2 MB | 62.1 -> 34.3 s | 343 (0) / 60 / 302 of 302 | 121.4 (11.6), was 365.5 (11.1) |
| coyoteridge-fmx | 108.1 -> 54.0 MB | 66.5 -> 15.8 MB | 64.5 -> 42.3 s | 762 (0) / 152 / 705 of 705 | 1,826.7 (0.0), was 2,746.2 (0.0) |

(The rest of each package is mostly the base's own NAT_Bedford assets (its 8 MB shadow maps, the detail layers) and the level's textures.)
New teeth limits (measured + about 15 %, corridor at least 2 ft2): Sutherlin (2, 35), Clearwater (2, 5), Del Sol (14, 140), Copper Valley
(2, 2,100); the lift adds 0.4 / 0.0 / 2.6 / 4.8 ft2 (limit 10). Del Sol's corridor cluster is the same bowl cluster as before (section 6.3).

Imports through `UntamedImporter.Import` (one track per process, 16 threads, the disc image and the client's game files; Mono = Unity's
`mono-2.0-bdwgc.dll` in a 64-bit host; the peak working set read from outside the process every 200 ms; nothing else running), before
(untamed-fmx-walls 36d01d46, the 4,096 worlds) -> after (the trim merged with it), each the tested build:

| World | .NET 8 | Unity Mono |
|---|---|---|
| Sutherlin Valley Freestyle | 50.0 s, 2.88 GB -> 28.6 s, 2.38 GB | 93.8 s, 4.14 GB -> 49.9 s, 2.40 GB |
| Clearwater Freestyle | 46.7 s, 2.62 GB -> 28.4 s, 1.83 GB | 85.2 s, 3.30 GB -> 50.6 s, 2.01 GB |
| Del Sol Freestyle | 57.8 s, 3.94 GB -> 29.6 s, 1.91 GB | 109.0 s, 3.94 GB -> 50.9 s, 2.36 GB |
| Copper Valley Freestyle | 56.5 s, 3.23 GB -> 36.2 s, 2.56 GB | 102.9 s, 3.92 GB -> 63.4 s, 2.60 GB |

(A first measurement against untamed-nationals ffc5f5d5 while another build ran gave the same picture: Mono peaks 3.6 - 4.4 GB -> 2.0 -
2.5 GB.) The after-peak is no longer the heightfield's: the level, base and backdrop steps (the whole Untamed level is read either way).

Other changes on the way:
- Del Sol Freestyle's square holds no groove material (its national groove DS_Nat01 lies outside): the nat dirt look took the empty track
  region as an error. On a world it is now all off-track (`UxDirtLook.NatLook` emptyTrackOk: every texel EMPTY_TRACK_SD_FT from the track,
  recorded as `dirt_look.no_track`), which is what the freestyle bowl already looked like (it lay > 1,000 ft from the national groove).
- Clearwater's lake seeds move with the frame (FrameDelta now (-2532, -1602)): CW_Lake=794,-2608 and -1406,-448.
- The importer: the worlds' tested sha256 (`TestedBuild`, = the track rows of expected.txt) and sizes (`NationalMb` 60 / 65 / 65 / 60 MB);
  an install of the 4,096 build is outdated (its files are not the tested build's).
- expected.txt: the four worlds' rows rewritten (4,547 rows -> 2,530: the smaller work stores); the 21,283 other rows unchanged.
- Merged with untamed-fmx-walls (6.4 - 6.6): its walls / objects / materials audit passes on the trimmed worlds as well (every drawn model loads
  as the client loads it, 0 skipped; 498 / 428 / 408 / 856 kept Untamed objects inside the squares, none drawn over less than 90 %; no
  UV1 atlas on UV0); its undrawn-collision lists (Untamed's own coarse hulls: tents, flood lights, Clearwater's water tower, Del Sol's
  observatory) are reported, not gated, as there.

Tests of this round (2026-11-18, merged with untamed-fmx-walls 36d01d46): `check all` PASS (178 checks, 0 failed: 35 tracks; every non-world
row of expected.txt = untamed-fmx-walls'; the teeth, ridable and walls / objects / materials gates on the four worlds); the import test
`quick` 386 checks, 0 failed (the Alive part skipped: no Alive image); the scan test PASS (35 tracks, the table against untamed_disc.py);
the game assemblies compile with Unity's compiler, 0 errors. Installed for the user through `UntamedImporter.Import` as
`Mods/Tracks/Untamed/<short>`, the walls round's builds moved to `Mods-backup-2026-11-17/<short>-r3`.

## 8. The freestyle reset region and its closed perimeter (2026-11-18, branch untamed-fmx-bounds)

The owner: "just like untamed, restrict the outdoor freestyle maps with their invisible barriers that let the rider ride through them but
will reset them back into the map. Untamed will reset them into the map just before they left the area." And, with a picture of Del Sol
Freestyle's curved line of sponsor banners: "In untamed, if you go just a few meters passed those you would get reset. I'm looking for a
1:1 exact reset boundary on each outdoor freestyle map."

### 8.1 Where Untamed keeps it

- **The rule**: `default.xex` (XEX2, retail AES key, basic compression: decrypted to its PE image for this, scratch only) holds the same
  driver rules as Reflex: RuleCannonball, RuleOfftrack, RuleOutOfSnakeBounds, **RuleInFreestyleCrowd** (RTTI `.?AVRuleInFreestyleCrowd@@`).
  In Reflex (`core/game/race_freestyle_rules.c`) RuleInFreestyleCrowd 0051bc70 puts a Freestyle rider back when his vehicle's position lies
  inside one of the triangles (006a6e90: the three edge functions agree) of the world's on-field crowd (+0x21df0, its region +0x9c),
  which 007677e0 builds from the world's OnFieldCrowdMap entity whose label matches the activity's track name, case-insensitive
  ("Freestyle"). (The core calls +0x21df0 "the racing line": it is the OnFieldCrowd, 0x100a, built from an OnFieldCrowdMap, 0x104c.)
- **The data**: each world's ChampionshipFreestyle sub-scene has an OnFieldCrowdMapRSData labelled "Freestyle" ("FreeStyle" on Del Sol
  and Copper Valley) whose CrowdMapAsset is `<World>FREE.ofcrowd` (BXML: CrowdMap / WorldImage (origin 0, 0, the world's size, rotation 0:
  world x / z) / Triangles / Triangle coords): SutherlinFREE 202 triangles, ClearwaterFREE 360, DelSolFREE 207, CoyoteRidgeFREE1 563.
  These are the spectator areas right behind the banner fences. Untamed's reset "a few metres past the barriers" is the rider entering them.
- **The ground truth**: the banner fence line lies at their edge (the fences within 300 ft of the region; WhiteBannerFence, BarricadeBannerMX,
  TO_Sign A-frames; level.json `fmx_reset.fence`):

  | World | Crowd map | Triangles | Area | Fence pieces | Fence -> region min / median / max | Fence pieces inside |
  |---|---|---:|---:|---:|---|---:|
  | sutherlin-fmx | SutherlinFREE | 202 | 88,008 ft2 | 6 (BarricadeBannerMX) | 0.4 / 13.8 / 16.4 ft | 0 |
  | clearwater-fmx | ClearwaterFREE | 360 | 190,707 ft2 | 121 (WhiteBannerFence) | 0 / 11.8 / 137.7 ft | 28 |
  | delsol-fmx | DelSolFREE | 207 | 83,008 ft2 | 42 (TO_Sign A-frames: the picture's curve) | 0 / 1.1 / 59.0 ft | 13 |
  | coyoteridge-fmx | CoyoteRidgeFREE1 | 563 | 270,705 ft2 | 284 (WhiteBannerFence, BarricadeBannerMX) | 0 / 18.4 / 220.5 ft | 33 |

  (The maxima are fence runs beside an open stretch of the region.) The regions are not closed rings: Del Sol's is one arc behind the
  north-east banner curve, Sutherlin's a pen west of the lines, Clearwater's a C round the west and south, Copper Valley's several
  patches. Past their open sides Untamed's world goes on (its world cannonball band is thousands of feet away).
- Searched first and not it: the world `-cb.tdf07` (the whole world's band, used before: dropped), the `-fmx.tdf07` (AI lines, no
  perimeter section), every AI file (no freestyle-only variant), the scenes' trigger volumes (event-start spheres), the terrain asset (its
  zones are culling boxes), the collision materials (audio), MX07Tables / MXRegistry / data.fpack ("Boundary*" belongs to the party modes;
  the exe's "OutOfBounds" is a voice cue).

### 8.2 Into Reflex: Untamed's regions 1:1, closed into a perimeter

The owner rode the 1:1 regions (a48dc4e9) on Del Sol Freestyle: "it worked but it needs to have a reset boundary around the entire perimeter
of the map. I literally just moved a bit to the right and was able to escape the map." Untamed's regions are open-ended (its world went on
past them). So each world now has Untamed's triangles, unchanged, plus a closed ring around the freestyle area.

- **The ring** (`UxFmxPerimeter`, the level stage; level.json `fmx_reset.perimeter`): a reset grid of 512 x 512 cells of 4 ft over the
  heightfield square, set on every cell outside the perimeter out to the square's edge (and the core counts any point off the grid as
  reset). The ridable area inside it:
  1. **open**: grown from the freestyle content (every -fmx.tdf07 node point, the freestyle starts, the ramp entities by name or model, the
     freestyle-only venue entities) by `OPEN_FT` 150 along the ground (8-connected Dijkstra), Untamed's triangles and the banner fence
     lines (posts of a family joined within 24 ft) blocking: past open ground the line lies 150 ft past the outermost content;
  2. **fence**: a fence line the area reaches gets the world's fence offset beyond it (the median fence-to-crowd distance of Untamed's own
     regions, 8 .. 25 ft: Sutherlin 13.8, Clearwater 11.8, Del Sol 8, Copper Valley 18.4 ft);
  3. **cliff-top**: steep rock touching the area (trncol triangles steeper than a normal y of 0.6, or a height step over 1.4 between 4 ft
     cells) is taken in up to 300 ft along it and 24 ft past its top: the line sits on top of / behind the cliff, never at its foot;
  4. **untamed**: where Untamed's crowd lies behind the area, the ground between them is taken in (a cell whose distances to the area and to
     the crowd add up to at most 240 ft, the two nearest cells on opposite sides: never round the crowd's end), so Untamed's triangles
     are the perimeter there, not a line in front of them;
  5. everything stays 60 ft inside the square (the original's edge zone is 30 ft); pockets the ring encloses are filled.
  The build refuses a ring that is not closed or that holds any freestyle content point.
- **The asset**: `Beta_Fmx_Track_Slot_1-fmxreset` version 2: a size word, "RXCR", 2, the triangle count, Untamed's triangles (float32),
  then the grid (x0, z0, cell, n, n x n bits). 37 - 46 KB raw.
- **The core** (`core/game/map_scale.h` FREE RIDE TRACK REGION): read at the event world's track load on a mounted custom track; every frame
  for every rider (Player_CheckOutOfBounds 0054f330): while his vehicle is outside the region its last ground spot is remembered (when that
  spot is outside too); the frame its position enters a triangle or a reset cell (or leaves the grid), on the ground or in the air, the
  remembered spot is written back and the original's in-place reset runs (00550920: that spot and heading, upright, at rest, reason 5,
  the respawn fade-in). The vehicle's position is sampled every frame and the reset region is everything outside the perimeter, so no bike
  crosses it between frames. Borders on or off alike. Stock levels, races and tracks without the asset: nothing changes.

| World | Perimeter | Untamed crowd | Fence | Cliff-top | Open | Inside | Min clearance to the course |
|---|---:|---|---|---|---|---:|---:|
| sutherlin-fmx | 11,869 ft | 6,717 ft (56.6 %) | 63 ft (0.5 %) | 0 | 5,089 ft (42.9 %) | 1.62 M ft2 | 150.6 ft |
| clearwater-fmx | 5,642 ft | 2,114 ft (37.5 %) | 50 ft (0.9 %) | 333 ft (5.9 %) | 3,145 ft (55.7 %) | 1.02 M ft2 | 60.0 ft |
| delsol-fmx | 10,348 ft | 3,478 ft (33.6 %) | 0 | 2,746 ft (26.5 %) | 4,125 ft (39.9 %) | 1.29 M ft2 | 42.6 ft |
| coyoteridge-fmx | 9,620 ft | 4,084 ft (42.5 %) | 311 ft (3.2 %) | 1,715 ft (17.8 %) | 3,509 ft (36.5 %) | 1.45 M ft2 | 28.3 ft |

(Lengths: the boundary between the ridable area and any reset, every face of Untamed's triangles touching it counted, from the 4 ft cells'
edges over 4 / pi; approximate. Clearance: the freestyle line centres, starts and ramps to the nearest reset, by cell.) Del Sol's line
follows the crater rim (cliff-top) and closes round both ends of the north-east banner arc; Clearwater's crowd C is the perimeter in the
west and south; Copper Valley's crowd patches are joined by cliff-top and open segments. Pictures: `scratch/<world>-perimeter.png`
(`scratch/render_perimeter.py`, not shipped).

### 8.3 Collision

Everything wholly inside the reset region by `REACH_FT` 8 all round is out of reach and drawn without collision (UxLevel `+inreset`; terrain
part cells likewise; physics props keep their physics): Sutherlin 25 entities and 3 of 12 part cells, Clearwater 83 and 2 of 2, Del Sol 81
and 1 of 41, Copper Valley 267 and 27 of 57 (55 physics props kept). Four track files r5 (a48dc4e9) -> now: Sutherlin 56,559,323 ->
56,555,360 B (-4.0 KB), Clearwater 61,062,460 -> 61,050,747 (-11.7 KB), Del Sol 57,680,006 -> 57,675,523 (-4.5 KB), Copper Valley
56,353,043 -> 56,288,699 (-64.3 KB). Small: the section-7 trim had already made everything outside the square render-only, and most of
the reset ring is bare heightfield (it cannot lose collision by region: one DISP draws and collides). Imports (`UntamedImporter.Import`, one track per process, .NET 8,
16 threads, the peak working set read from outside): Sutherlin 30.8 s, 1.60 GB; Clearwater 30.6 s, 1.75 GB; Del Sol 31.5 s, 1.90 GB; Copper
Valley 39.5 s, 2.06 GB (the level stage's perimeter adds about 1 s).

### 8.4 Gates and tests

- The build (UxLevel.FmxPerimeter): the ring is closed and no freestyle content point lies in the reset region, or the build fails.
- `UxNational.RidableCheck`: no collision out of reach in the region (physics props counted), no `+inreset` entity carries collision, the
  track's `-fmxreset` asset holds the record's triangles and grid.
- `tests/untamed_convert/check` walls part (`WallsBoundary`, FAIL on the worlds), from the built track's asset read as the core reads it:
  Untamed's triangles = the disc's crowd map moved by src_shift (float32-exact) = level.json; CLOSED (a flood over the grid from the
  free-ride start, through no reset cell and no crowd-triangle cell, never reaches the grid's border); COURSE CLEAR (no content point and
  no kept ramp object in the region; the minimum clearance reported); everything within reach collides. The split and the banner fence
  distances are reported.
- `core/tools/freeride_track_boundary_test.{c,sh}`: the band fixtures, the region fixtures (version 1 and 2: the asset, the triangle test,
  the grid cells, off-grid = reset, the remembered spot, the put-back, the wait while a reset runs); headless rides (`freeride_borders`
  `FRB_MOUNT`): `reg<k>` into 4 crowd triangles, `ring<k>` 8 rides outward from the spawn in the compass directions, `gap<k>` 2 rides at
  the points 80 ft past both ends of the crowd band (each from 250 ft before it: the a48dc4e9 escape round Del Sol's arc); every ring and
  gap probe must end inside the perimeter, never 3 frames in a row in the region, never past the edge.

Tests of this round (2026-11-18): `check all` on all 35 tracks PASS (194 checks, 0 failed; the worlds' rows rewritten, every other row
unchanged); the 4 worlds 46 checks PASS; import test `quick` (run alone) 386 checks, 0 failed (the Alive part skipped: no Alive image); scan
test PASS (35 tracks, the table against untamed_disc.py); game assemblies with Unity's Roslyn outside the
editor, 0 errors; rxcore.dll (WSL, `RX_WIN_CC=gcc`); `freeride_track_boundary_test.sh`: fixtures PASS, rides PASS in both border modes on
all four worlds: crowd probes put back 3 / 4 / 3 / 4 of 4 (Sutherlin / Clearwater / Del Sol / Copper Valley), perimeter probes 10 of 10
ending inside on every world (put back at the line 7 / 4 / 2 / 5 times; the others were stopped before it by a climb, a wall or a crash),
every gap probe put back at most 1 frame inside (Del Sol's gap1, the south end of the banner arc, where the owner rode out: put back,
ended inside). Installed through `UntamedImporter.Import`; the a48dc4e9 builds moved to `Mods-backup-2026-11-17/<short>-r6`.

## 8b. Softness and the ground overlay (2026-11-20, UxBuildTrack/7)

`UNTAMED_NATIONALS.md` section 7b. The four worlds take NAT_Bedford's softness (126, 126, 0; 16, 16, 16 before) with the national
softness map: none on rock, under the drawn parts and on the eraser's samples. The ground overlay (the table there): Sutherlin Valley
Freestyle carries the part of SV_Nat01 (the national's ruts) inside its square, Clearwater Freestyle the part of CW_National (paint mode
3), Copper Valley Freestyle its own CR_Freestyle (a multiply by CR_Masks; a row by level key, `WORLD_KEYS`); Del Sol Freestyle has none
(DS_Nat01 does not reach its square). `tests/untamed_convert/check`'s `Ground` gate
prints each world's numbers. `SameTrackFiles`: a world needs `UxBuildTrack/7`.

## 9. Open issues

1. (Fixed, section 6.2) the ramp materials on a world.
2. In-game check: load time, frame rate and the freestyle reset perimeter (section 8: riding into the crowd areas behind the banner fences,
   or past the added ring anywhere else, puts the rider back where he last stood, with OPEN REFLEX's borders on or off); that the free-ride start sits on Untamed's freestyle start and the ramps / funbox / Clearwater's VertWall ride; that the
   far scenery (drawn without collision) reads as before from the freestyle area. (The DISP is now 16 MB, inside the client reader's 64 MB.)
3. Memory: the worlds now peak at 1.6 - 2.6 GB (.NET) / 2.0 - 2.5 GB (Unity Mono); Del Sol Freestyle's 4.6 GB under Mono is gone.
4. The mod.ini description says "the outdoor freestyle area's ramps and jumps in the open world", the release's wording.
