# MX vs ATV Untamed nationals: port plan

This plan adds the 12 outdoor national tracks of MX vs ATV Untamed to the C# importer
(`Unity/Reflex/Assets/Scripts/Content/UntamedImport`). The importer is a byte-for-byte port of the reference converter
(`core/plan/UNTAMED_CONVERT.md` is its contract, `core/plan/UNTAMED_TRACKS.md` the import plan). Today the port covers the
18 stadiums and arenas (modes `sx`, `ec`, `mm`, `fmx`). It has none of the national mode (`nat`). That includes the parts
that the reference's freestyle snapshot (the one the C# mirrors) already had: the frame shift and crop, `--ec-water nat`,
`--backdrop terrain`, the Bedford forest, `--zones nat`, `--dirt-look nat`, `--intro-follow`, `--tdf-unlink-sections`,
`--massive-ads-skip`, `--rigid-models bake`, `--lod-models` and the NAT_Bedford base policy.

Module names below (`ux_forest`, `ux_ailimits` ...) and DESIGN section numbers refer to the reference converter.

## 1. Goal and scope

### The 12 tracks

Every national is built with the race build (`--kind sx --slot 1`) into the slot `Beta_Nat_Track_Slot_1`. Its race line
asset is `Beta_Nat_Track_Slot_1-nat`, its mod.ini says `kind = national`, and its name is `<display> (Untamed)`. The
level mode is `nat`. The base is the stock level NAT_Bedford, not SX_FortDodge.

| Display name | Short | Untamed level | Race line | HF px | Lift ft | Reference final |
|---|---|---|---|---:|---:|---|
| Sutherlin Valley | sutherlin | Sutherlin_Valley_WORLD | `-nat` | 2,048 | 10 | sutherlin-v7 |
| Clearwater | clearwater | Clearwater_WORLD | `-nat` | 2,048 | 103 | clearwater-v6 |
| Copper Valley | coyoteridge | CoyoteRidge_WORLD | `-nat` | 4,096 | 297 | coyoteridge-v6 |
| Crawley Creek | crawley | Crawley_Creek_WORLD | `-nat` | 2,048 | 83 | crawley-v6 |
| Crawley Creek B | crawleyb | Crawley_Creek_WORLD | `-nat1` | 2,048 | 83 | crawleyb-v5 |
| Del Sol | delsol | DelSol_World | `-nat` | 2,048 | 174 | delsol-v8 |
| Greenfield | greenfield | Greenfield_WORLD | `-nat` | 2,048 | 145 | greenfield-v5 |
| Kittery Point | kittery | Kittery_Point_WORLD | `-nat` | 2,048 | 195 | kittery-v5 |
| Lakewood | lakewood | Lakewood_WORLD | `-nat` | 2,048 | 373 | lakewood-v5 |
| Pine Lakes | pinelakes | PineLakes_WORLD | `-nat` | 4,096 | 10 | pinelakes-v6 |
| Split Oak | splitoak | Split_Oak_WORLD | `-nat` | 4,096 | 187 | splitoak-v6 |
| Split Oak B | splitoakb | Split_Oak_WORLD | `-nat1` | 4,096 | 187 | splitoakb-v7 |

The race line file is `AI/<Level>-nat.tdf07`, or `AI/<Level>-nat1.tdf07` for a B line. `DelSol_World` is spelt with a
mixed-case "World" on the disc.

The two B lines are their own level rows (`NAT_LINE_LEVELS` in `ux_common`). They have the same disc files as the A row,
their own short name and race line, a `-nat1` work store and the `ChampionshipNational1` sub-scene. Their display name is
the location plus " B". The disc name always means the A row; a B row is found by its short name only.

### The frame (DESIGN 24.2, 24.58)

- **Shift and crop.** A world is cropped to a square of `size` ft centred on a fixed Untamed point (`LEVEL_HF`). Everything
  Untamed is moved by `-centre` where it is read: entities, trncol and terrain vertices, the tdf and water.
- **Heightfield size.** The heightfield is 2,048 px at 1 ft per px, or 4,096 px when the race line does not fit. The client
  takes only 2^k or 2^k+1 samples, which is why the 3,072 crops of the early rounds are gone.
- **TopDown and detail masks.** These stay 2,048 px, so they are 2 ft per px at 4,096.

### What the player needs

- **The supported disc.** Each national reads only its own `Database/<Level>.xenon.{level,database,package,scene}` and its
  race line. Unlike the stadiums, it needs no other disc level (no jumbotron stills).
- **Exception: `--level-env untamed`.** It calibrates the light and the water cube on Sutherlin_Valley_WORLD's IBL entity and
  cubes for every level (the visual round). So Sutherlin's disc files are read for the 11 tracks that use it.
  `UxTrackOptions.RequiredDiscLevels(lv)` names it (M8), for the importer to find and verify before the build (section 7).
- **Stock Reflex levels** (all md5-pinned):

| Needed by | Stock levels |
|---|---|
| all 12 | NAT_Bedford (the base: its four files whole), the stadium set already required (FortDodge + B, Kingston + B, Manchester + B, Springfield + B, FR_Gibson, Ctrl_AmbientAnimation) |
| glass `--material-map` / `--glass-map` (10) | NAT_Stillwater |
| sponsor wraps | TRX_Verde, FMX_BuenaVista (sutherlin); NAT_BedfordB, NAT_Concord (delsol); FMX_BuenaVistaB, FMX_BuenaVista (greenfield); FMX_Springfield (lakewood); FMX_BuenaVista, NAT_Concord (splitoak A/B); SX_Kingston (SixSixOne, 6 tracks) |
| `--ec-water nat` (8) | FR_Alpine, **SX_DLC01_FreightYard (DLC)** |
| `--level-env-hdr SX_FortDodge` (crawley A/B) | SX_FortDodge scene (already required) |
| `--forest-species stock` (9) | clearwater: FR_Alpine, NAT_Concord, PX_Laguna, TRX_Halifax. coyoteridge: FR_Gibson, NAT_Renne, NAT_Stillwater, PX_Laguna, TRX_Verde. crawley A/B: FR_Alpine, **NAT_DLC05_Dalton (DLC)**, TRX_Lynchburg. delsol: FR_Gibson, PX_Laguna, TRX_Verde. greenfield: FR_Alpine, NAT_Concord, NAT_DLC05_Dalton. kittery: FR_Alpine, NAT_Concord, TRX_Lynchburg. splitoak A/B: FR_Alpine, NAT_Concord, NAT_DLC05_Dalton, NAT_Renne, TRX_Halifax, TRX_Lynchburg |

So two DLC levels gate tracks: FreightYard gates the 8 water tracks and Dalton gates 5. See the open questions. (M10: Dalton gates 7: the
stock-lib-trees pins three of the white oaks' assets that Copper Valley and Kittery Point use to Dalton's copy, and both imports read it.)

### Del Sol (settled: delsol-v8; the importer's own since M12)

- **The final: delsol-v8** (DESIGN 24.63 - 24.65). It uses `--part-look hf-blend`, `--ground-colour untamed`, `--ground-detail untamed` and
  `--hf-under-parts client` (= delsol-v6's options + the client form of the heightfield under the rock, module `ux_hfunder`).
- **The earlier rounds.** delsol-v6 (no `--hf-under-parts`) and delsol-v7 (`--hf-under-parts on`) are superseded; `on` alone is not offered
  (the `client` form runs it first).
- **Effect on the other areas.** `--hf-under-parts` changes only the DISP texture, not the stage `hf.npy`, the race line or the
  dirt-look maps. Del Sol's race tdf and ground maps are identical in v6, v7 and v8.
- **The other nationals.** The reference says every national with terrain parts (all but Sutherlin) should take `--hf-under-parts client` in
  its next build (DESIGN 24.65; not rebuilt). Their finals here stay as they are until the reference declares new ones.

The port targets delsol-v8 (M11). Since M12 the importer builds Del Sol as delsol-v8 with `--hf-under-parts erase` (the `on` heightfield
and a bump eraser over the rock) instead of `client`: its own, no longer the reference's.

## 2. What exists, and what must not change

### Reused C# pieces

| Piece | Used by the nationals for |
|---|---|
| `UxDisc`, `UxRxar`, `UxPcPkg`, `UxTex`, `UxMesh`, `UxMat`, `UxBxml`, `UxScene`, `UxTdf07`, `UxTerrain` (ReadTerrain/ReadTrncol) | every disc read; worlds are read the same way as stadiums |
| `UxLevel`, `UxTerrainStage`, `UxMeshes`, `UxCollision`, `UxMaterials`, `UxTextures` | the six stages, which gain nat branches (no rewrite) |
| `UxMaterials`, `UxShaderProg`, `UxTextures` | **unchanged**: their reference diffs against the freestyle snapshot are only the freestyle features the nationals snapshot lacks |
| `UxRmesh` (Read/WriteSurface, Stripify, StripToTris, Read/WriteModel, Bounds) | backdrop cells, part-look re-cut parts |
| `UxBase.TexBc`, `UxPil.Resize` (LANCZOS, premultiplied RGBA), `UxPil.BcEncode` | every new texture (UXB_, UXE_, UXS_, UXF_BB_, UXP_, tinted layers) |
| `UxNp` (Sum pairwise, Dot/MatVec3/MatMul FMA chains, Round, PyRound, DoubleToHalf, Norm), `UxRaceNum` (PyHypot, NpHypot, Norm3, Inv, Linspace01) | all numerics below |
| `UxImaging` (GaussianFilter reflect, Edt2, k-nearest grid), `UxNd` (BinaryDilation) | dirt look, zones, forest, water |
| `UxDirtLook` shared parts (MaterialTextures, LayerMeans, CorridorMask, Composite, Interp, Exp/Log/PowExact) | nat look, zones, ground colour |
| `UxWater` (Parse, WaterPc, Material, SetEntity, ShoreBlend, Inpaint, FloatToHalf, CubeLayout) | national water |
| `UxStartPack` (EdgeClear, Reseat), `UxBuildTrack.AnchorMoves`, `UxTuff`, `UxLapPacing` | as they are |
| `UxPackage.Write(kind)`, `UxLzxEncoder`, `UxLzx` | packaging (kind `national`) |
| `TrackMods.KindOf/ReadInfo` | already lists `Beta_Nat_Track_Slot_N` / `kind = national` as a National track |

### The 18 stadium and arena outputs must not move

- **The guard.** `tests/untamed_convert/check/expected.txt` holds the SHA-256 of every file the converter writes for the 18
  tracks: the track folder and the work store, including `work/build_info.json`. Every milestone below ends with
  `run.sh <scratch> all` passing against an **unchanged** expected.txt for those 18 tracks.
- **The opt-in claim holds by code reading.** The reference claims every nationals change is opt-in. The area reviews behind
  this plan checked it by reading the code, and it holds. Every new path is gated by one of these:
  - `is_nat(level)`;
  - a data row keyed by a world disc or a B short name;
  - an option whose default gives the old bytes.

  The reference's last stadium proofs (norton-v7, fairview-v7, md5-identical) predate the visual round, the second lines,
  part-look and the stock-lib-mm overlay rows. Later proofs rebuilt only nationals. So for us, expected.txt is the real proof.
- **Merge, never replace.** The reference's nationals snapshot forked before the freestyle work. A plain diff therefore shows
  the freestyle code as deleted: `FMX_LEVELS`, `is_fmx`, the free-ride kit, `freestyle_ramps`, `PARKED_MIN_FT`, the fmx
  terrain edge rule, the fmx `CHAMPIONSHIP_SUBSCENE`, the empty-corridor branch of `corridor_mask`, and the fmx mod.ini text.
  Add nat branches to the existing C# functions and never copy a nationals function wholesale. In particular:
  - Keep `stock_look(..., tdfBytes or null)` null-tolerant. The nationals snapshot passes `self.tdf_bytes` directly, which
    throws on a free-ride arena.
  - Take the freestyle snapshot's `ux_base`, `ux_package`, `ux_screens` and `ux_orcheck` as they are. The nationals copies are
    older files: every NAT_Bedford line is already in the freestyle copy.
- **build_info.json.** The reference writes `vars(o)`, so its national builds carry about 45 more option keys.
  - The C# `UxTrackOptions.Record` must write those keys **only for a national**. A stadium record stays byte-identical, and
    so does its expected.txt hash.
  - `level` / `options.level` become `LevelKey(lv)`. That is the disc name for every non-B row, so no stadium change.
- **Constants that become per-level.**
  - `UxCommon.HF_SIZE`, the terrain grid `X0`/`Z1`/`TD_RES` and the `-sx` suffix must give exactly 1024 / -512 / 512 / 0.5 /
    `-sx` for the 18 tracks.
  - The shared FortDodge base stays the base of the 18.
  - Bump `UxBuildTrack.PORT` (the stage stamp) when the shared stages change.

## 3. Options

### Union of the options in the 12 final builds

Abbreviations: SV sutherlin, CW clearwater, CR coyoteridge (Copper Valley), CC crawley, CCb crawleyb, DS delsol,
GF greenfield, KP kittery, LW lakewood, PL pinelakes, SO splitoak, SOb splitoakb.

**Common to all 12** (in every args file):
`--kind sx --slot 1 --jobs 3 --type9 accept --forest bedford3 --rigid-models bake --lod-models top --zones nat2
--intro-follow gate --backdrop terrain3 --keep-far-scenery <EoW models> --dress banners --ai-limits auto
--ai-limits-rule v5 --ai-limits-vn-margin 1.0 --ai-limits-override S:N0-N1=V... --offtrack-window 150
--steep-norespawn 0.58 --steep-norespawn-mode uphill --shortcut-markers auto --anchor-move NAME=dx,dy,dz...`

**Implicit national defaults** (set by `parse()` when `is_nat`, never in the args):
- base: `base stock`, `base_level NAT_Bedford`;
- ground: `dirt_look nat`, `dirt_tint template`, `hf_params base`;
- base kit: `dropgate_materials template`, `bales tuff`, `screens stills` (a no-op on a world), `massive_ads keep`;
- race: `lappacing none`, `base_scripts stock`, `base_layout neutral`, `ai_limits_scale 1.0`.

The current C# defaults are FortDodge's (`dirtLook stock` ...). `UxTrackOptions` must derive these from `IsNat(lv)`.

| Module (C# target) | Option and values | Tracks |
|---|---|---|
| `UxWater` | `--ec-water nat` | SV CW CC CCb GF KP LW PL (`off`: CR DS SO SOb) |
| | `--nat-water-reach 6000` / `7000` | 6000 on the 8, except KP 7000 |
| | `--nat-water-dry-course` | CW CC CCb GF KP LW PL |
| | `--nat-water-clip lower` | SV CC CCb GF KP LW PL |
| | `--nat-water-seed CW_Lake=3326,-1006`, `CW_Lake=1126,1154` | CW |
| | `--nat-water-far on` | SV KP |
| | `--nat-water-tilt KP_OceanMain=10` | KP |
| | `--ec-water-reflection clamp` | the 8 water tracks |
| `UxAds` | `--massive-ads-skip` Sutherlin_AD_4 / CrawleyCreek_AD_2 | SV, CCb |
| `UxNational` / `UxRace` | `--tdf-unlink-sections 2` | SV |
| | `--tdf-edge-pull` 2:92-112:R=30 / 27:36-48:L=12, 27:131-137:R=12 / 1:0-0:L=10 | CW / CR / DS |
| `UxRace` | `--intro-yaw` 333 / 150 / 300 / 45 / 315 / 165 | SV CW CR DS LW PL |
| | `--intro-lift` -43 / -30 / -20 / 15 / 15 / -45 / -38 / -20 | SV CW CR CC CCb DS LW PL |
| `UxStartPack` (ported) | `--bale-edge-clear 4` | all but SO SOb |
| | `--bale-reseat 6` | SO SOb |
| `UxAiLimits` | `--ai-limits-alat 75` | SV CW DS KP |
| | `--shortcut-min-gain 60` (default 100 otherwise) | CW CR CC CCb DS GF PL |
| | `--norespawn-nodes` | SV CC CCb GF KP PL |
| | `--finish-respawn pull` / `pull-anchor` | SV GF LW / SO SOb |
| `UxEntities` | `--render-only` 5059536 / 5059118 | SV / CW |
| `UxBuildTrack` | `--reseat-on-ground 5059540`, `--prop-move 4774290=-0.33,0.0,-1.97` | SV |
| | `--flagger base1` | SV CW CR KP PL SO SOb |
| | `--material-map X=Nat_Sw_DeckBuilding_Glass` | all but SO SOb |
| | `--glass-map Nat_Sw_DeckBuilding_Glass` | CR KP PL |
| | `--far-tint auto` | all but CR LW |
| | `--far-tint-blend` SV_LndMrk03=sv_dirt02 / DS_EoW=ds_eowbase / GF_LndMrk01=gf_fieldcutdry / KP_Lndmrk01=kp_lndmrk01 / PL_LndMrk=pl_grass01 | SV DS GF KP PL |
| | `--hf-gate-pad 0.0` (0.0 is on; absent is off) | CW |
| `UxLevel` | `--dress fences` (besides banners) | CR |
| `UxSkyEnv` | `--level-env untamed` | all but SV |
| | `--level-env-hdr SX_FortDodge` | CC CCb |
| `UxForest` | `--forest-species stock` (default `bedford` on SV LW PL) | CW CR CC CCb DS GF KP SO SOb |
| `UxDirtLook` | `--groove-auto` | CC CCb KP PL SO SOb |
| | `--ground-colour untamed` | CR DS |
| | `--ground-detail untamed` | DS |
| `UxPartLook` | `--part-look hf` | all but SV DS |
| | `--part-look hf-blend` | DS |
| `UxHfUnder` | `--hf-under-parts client` / `erase` (`UxHfEraser`, M12: the importer's own) | DS (v8: client; the importer: erase; `on` alone: v7 only, not offered) |
| `UxBuildTrack` (`UxLzxEncoder.CoreSafe`) | `--lzx-core-safe` | CCb (see below) |

### Options the port skips

| Option | Why |
|---|---|
| `--lzx-core-safe` | Works around an XMemCompress defect (an odd-length uncompressed block with no pad byte, DESIGN 24.60). `UxLzxEncoder` writes only frame-aligned VERBATIM blocks, so the defect cannot occur. The raw-stored chunk decodes to the same resource. Not skipped after all (M8): build_info carries the `assembly.lzx_core_safe` record, so the port runs the same check (`UxLzxEncoder.CoreSafe`: every LZX chunk decoded by `UxLzx.XmemDecompress`, a chunk that fails stored raw) and records it; its `raw_chunks` is empty where the reference's lists `UXF_crawleyb_Eco.forest#0` (a stored-form field, not compared). |
| `--ai-limits-rule v4` (`compute`), `--steep-norespawn-mode abs` (`node_grade`), `--ai-limits-scale` other than 1, `--ai-limits off` with overrides | no final uses them; `Validate` refuses them |
| `--forest bedford` / `bedford2`, `--backdrop terrain` / `terrain2`, `--flagger base`, `--zones nat` | superseded by bedford3, terrain3, base1, nat2 |
| `--nat-water-clip own`, `--nat-water-skip`, the nat `untamed` water look | dead (DESIGN 24.20: own regions are unreliable; tilt replaced skip) |
| `--ground-k` | never used (k = 1.0) |
| `--ec-water-reflection dim/nolights/level` on a national, `--level-env template` (= off), `--hf-gate-pad` other than 0.0 | unused values |
| `--reuse`, `--twice`, `--no-content`, `--compare-proto`, `--proto`, `--slot-check`, `--acceptance`, `--out` | tooling |
| the long list of legacy or A/B switches (`--safe`, `--alpha`, `--prelit-off`, `--static-bales`, `--sx-flags`, `--minimal-tdf`, `--template`, ...) | already refused by `Validate`; unchanged |
| `ux_launchcheck` (drives the core headless), `ux_verify*`, `ux_racetest` | check-only; their results are frozen in the args (`--norespawn-nodes`) |
| `ux_stocklib --add-extra / --add-mm`, `fetch_trees` | library population at tool time; C# reads pinned bytes from the player's library |
| the `nat_ground.npz` file itself | keep the arrays in memory; the npz carries a zip timestamp, so its bytes change on every reference run |
| `ux_terrain --lift / --check`, `measure_lift` | table maintenance only |

## 4. Module-by-module port list

Size estimates are C# lines. The total is about 9,000 new or changed lines, on top of the current 38,000.

### 4.1 Level table and frame

| C# | Reference | Work | Size |
|---|---|---|---:|
| `UxCommon.cs` | `ux_common` | `NatLevels` (10) and `NatLineLevels` (2). `LevelHf` (size, centre, and the note text verbatim: level.json `national.hf` records it). The nat `LevelYLift` rows. `LowLayerBoxes` (Kittery 3, Pine Lakes 1, Crawley 1). `ChampionshipSubscene(lv)` by level key. `OtherLineExhibition` (Crawley A). `HfSize`, `SrcShift`, `IsNat`, `IsLineLevel`, `LevelKey`, `WorkName` (disc, or `<Level>-nat1`). `RaceSlotName` (nat branch, `Beta_Nat_Track_Slot_N`), `TdfSuffix` (`-nat`), `SLOT_PREFIX_NAT`, `ShiftMatrix`/`ShiftScene`/`ShiftPoints`. `Level(name)` returns the A row for a disc name and the B row only by short name. **Keep the FMX rows.** | 220 |
| new `UxNational.cs` | `ux_national` | `ShiftCropTerrain` (shift render positions and trncol by `SrcShift`; drop trncol triangles whose xz box misses the square + 48 ft; recompute plane d; record `_ux_crop`): `UxTrnCol` needs settable fields or a copy constructor. `InnerMask` (inset 1 ft). `AlignRender` (Lakewood only; every other level returns early). `ShiftTdf`, `UnlinkSections` and `EdgePull` (see 4.4). | 400 |
| hard-coded 1024 and disc keys | - | Replace `UxCommon.HF_SIZE` in `UxBuildTrack` (896, 1609, 1623, 1696), `UxEntities` (969, 979) and `UxRace` (1010-1038) by `HfSize(lv)` or the npy shape. Replace every `"work/" + lv.disc` (`UxBuildAssets` 82-85, 276; `UxMaterials` 1619, 2507, 2601 (out_dir); `UxFreestyle.Ramps` 133), `UxWork.ForLevel`, `UxTrackOptions.ForLevel` and the stage identity (`PORT + lv.disc + sha(database)`) by `WorkName`/`LevelKey`. Otherwise crawley and crawleyb would share stage outputs. Not `UxMaterials` 2599: `materials.json` `source_files.level_json` stays `"work/" + lv.disc + "/level.json"` (the disc name, also on a B row), as Python writes it (found in M3). | 40 |

### 4.2 Stage ports (S1-S6)

| C# | Reference | Work | Size |
|---|---|---|---:|
| `UxLevel.cs` | `ux_level` mode nat | `PolicyNat` (with BillboardRSData, AIAvoidRSData, ParticleRSData). `ShiftScene` over **all** sub-scenes: `national.entities_shifted` counts them all (Sutherlin 43,592). The crop rules `+outside` (half - 2 ft), `outside_crop` and `crosses_hf_edge`, using `PlacedXzBounds` with `UxNp.MatMul`. `keepFar` (argv order in, sorted in level.json `options.keep_far`, part of the stage key). `lodModels drop|top` (`+lod`). `rigidModels bake` + `RigidBakeProblems`. Free-ride start: first FreeRide start inside the crop minus 64 ft and outside the tunnel boxes, then the `StartEntitySnakeTag` fallback (LW, SO, SOb), then the DropGate pose 40 ft back (`GateFreerideStart`; GF, KP). Rule `other_line` (Crawley A drops 4 pylons). `ChampionshipSubscene` for B rows. `--dress banners|fences` (`DressEntity`, `BannerPoles` from the `banner` BXML: 2 static pole models at the asset's pole matrices (+-10 ft, + 5 ft; M14), right id + 10,000,000; fences as static models; no collision). The `national`/`options`/`template` blocks of level.json. | 720 |
| `UxMeshes.cs` | `ux_meshes` | From the closure record: `lod_top` (keep the top-LOD groups, same group/surface remap; the flags slice quirk is kept) and node bake (`BakePivot` with the node matrix, FLOAT3 path, identity pivot, zero origin) in `ConvertModel` and `VerifyModel`. Cache keyed by `LevelKey`. | 120 |
| `UxTerrainStage.cs` | `ux_terrain` | Make the constants a per-run grid (`hfSize`, `x0`, `z1`, `tdRes = hfSize/2048`) about 40 uses. `Source` calls `ShiftCropTerrain` + `InnerMask`. Add `EDGE_ANYWHERE` (8 worlds), the nat `EXCLUDE` rows and `NAT_ROCK_PARTS` (CW, DS, CR), `LowLayerBoxes`, `RequiredLift(terrainMin)` with the exact `LIFT_RULE_NAT` text, the unclampable TD resample when TD != 2*HF (instead of the kron), the `national` result block, and `NatGround` (mat int16, mask and macro float32x3, mat_names; `NAT_MASK_FROM_MACRO` for Clearwater) returned in memory. Keep the fmx code. | 350 |
| `UxCollision.cs` | `ux_collision` | Nothing for the crop: in `ux_collision` only `overlay_png` (a preview the port does not write) reads the trncol through `shift_crop_terrain`. type-9 accept is already ported. | 0 |
| `UxMaterials.cs`, `UxTextures.cs` | - | Paths only (4.1). The new cloth, pole, fence and far-scenery materials go through the existing rules; check `materials.json`. | 0 |

### 4.3 Base, stock library and package

| C# | Reference | Work | Size |
|---|---|---|---:|
| `UxBase.cs` | `ux_base` (freestyle copy) | `DEFAULT_NAT_LEVEL`. The NAT_Bedford policy: roles with `NAT_BE_AF_Camera_Startline` / `_30Second`, intro track `BE_AF`, single types without VolumeFog and with DistanceFog, named anchors/actors/storages as FortDodge, bump model `NAT_BE_A_BaseBumps`, expected Base 139 / FreeRide 12 / SectionRace 1, heightmap `NAT_BE_DISP`. No DistanceFog is synthesised (Bedford has one). `FOLLOW['forest']` = (tree, material, texture, collis, particle, bxml), appended last in `FOLLOW_TYPES`. | 80 |
| `UxStock.cs` | `ux_stocklib` | `StockPin('NAT_Bedford')` (four md5s). The 6 `EXTRA` rows the port left out (SP_ProArmor, SP_Gaerne, HB_Double_Gaerne, Nat_Sw_DeckBuilding_Glass, SX_FD_90_Black, Template_Glass_Transperant) and 6 overlay wraps (SP_Pep, SP_TagMetals, SP_Thor, SP_HydroDynamics, SP_Sano, SP_Alba), in index key order. SP_Scott and SP_FactoryConnection are already in with the same md5. The 226-row stock-lib-trees pin table for forest species. A `MatInfo(material)` helper for the material-map fallback. | 260 |
| `UxBuildTrack.cs` (`UxBuildShared`) | - | One shared base per base level (FortDodge, NAT_Bedford), created lazily, plus access to the FortDodge scene for `--level-env-hdr`. The rename map becomes `tslot + TdfSuffix(tslot) -> slot + TdfSuffix(slot)`. Replace `-sx` literals (298, 729, 1412-1413, 1718; `UxRace` 663, 2057) with `TdfSuffix`. Package kind: `fmx ? freeride : nat ? national : supercross` (1840). | 60 |
| `UxScreens.cs` | `ux_screens` | Confirm an unlisted world returns an empty result (0 stills), as Lincoln does. | 5 |

### 4.4 Race line and AI

| C# | Reference | Work | Size |
|---|---|---|---:|
| `UxNational.cs` | `ux_national` | `ShiftTdf`: x/z of node ids 21, 22, 23, 44, 45, line records 8, 9, 10, 35, 43 and globals 1/2, repacked as big-endian float32; a no-op without a `LevelHf` row. `UnlinkSections`: kind 2, drop links 14/16, re-index, counts 12/15, walk check. `EdgePull`: edge 22/44 (L) or 23/45 (R) toward the centre, min 2 ft, y kept. | (in 4.1) |
| `UxRace.cs` | `ux_race` | `ShiftTdf` right after reading the race line. Its `TerrainQuery` shifts and crops the trncol (`ShiftCropTerrain`, done in M3). Generalise `UxRaceTemplate` (now FortDodge-only, 502-560) to the base policy. On Bedford: gate model and collision from TO_StartingGate (BE_StartGate / BE_StartGate_COL), `start_gate_behind = -(S-D) @ flat_dir(D z)` (6.73 ft, not the constant 7.4), the Bedford HF. Add `GATE_COL_SKIP_SECTIONS` (Clearwater 23, 24, 29) to `CorridorSamples`. `UnlinkSections` after the zero padding. `intro_follow gate` and `intro_yaw`/`intro_lift`: `fn = drop_new @ T(-g) @ Ry(yaw) @ T(g + (0, lift, 0))`, taken when either is non-zero. | 250 |
| `UxStartPack.cs` | `ux_startpack` | `TdfSections` through `ShiftTdf` (needed for `--bale-reseat`). | 5 |
| `UxEntities.cs` | `ux_entities` | `TerrainQuery` reads the trncol through `ShiftCropTerrain` before `CollisionMaterials`, as `ux_entities.TerrainQuery` does (done in M3, also in `UxRace`'s copy, since `ux_race` uses the same class; check it in M5). `render_only` (CollisionRSData drawn as ModelRSData without collision). For a national: a multi-part PhysicsRSData family entity is left out with a warning; a WP3-skipped model is left out instead of being a problem. **Keep `PARKED_MIN_FT`** (the nationals snapshot just predates it). | 40 |
| `UxAds.cs` | `ux_ads` | `skip` list (error if a name is missing) and the `outside_crop` filter. | 20 |
| new `UxAiLimits.cs` | `ux_ailimits` (v5 path) | `HfSampler`, `RidePath`, `PathArrays`, `TakeoffLimit(v5)`, `ComputeV5` (+ overrides in argv order, later wins, floored at 40), `Apply` (only lowers), `Window`, `RespawnPoints`, `RaceSectionIds`, `NodeGradeSigned`, `SteepNoRespawn(uphill)`, `FlagNodes`, `FinishPull(own|anchor)`, `ShortcutMarkers` (bits 0x10000 / 0x20000). | 600 |
| `UxBuildTrack.RaceLineTuning` | builder `race_line_tuning` | Fixed order: edge pull, limits, window, steep, listed nodes, finish pull (clears 0x2 on moved nodes), shortcut markers. Refresh `race.tdf.facts`. Record `ai_tuning`. `tdfBytes` must hold the **tuned** bytes before the forest, dirt look, zones and the package read them. Returns the input unchanged when every option is off. | 120 |

### 4.5 Builder (`UxBuildTrack.cs`)

| Piece | Work | Size |
|---|---|---:|
| `UxTrackOptions` | Fields, `Parse`, `Validate` and `Table` rows for the 12 finals, keyed by short name. Validation: `--forest-species stock` needs bedford3; `--ground-colour` needs dirt-look nat; `--ground-detail` needs ground-colour untamed; forest, terrain backdrop, dirt-look nat and level-env are refused off a national. `Record`: the national key set for nationals only. | 250 |
| ctor and stages | Slot, `TdfSuffix`, base by `IsNat`. Level stage options (`rigid_models`, `lod_models`, `keep_far`, `dress`) go into the stamp. | 80 |
| S7 hooks | `render_only` into `UxEntitiesOptions`. `ReseatOnGround` (owner collision triangles via `CollisionWorld`; points within 0.5 ft of the min y; `dy = min(H - y)`; `M[13] = (float)(M[13] + dy)`). `PropMoves` (`M[12..14] += d` as float32, record handed to the forest). | 70 |
| `LevelEnv` | Runs before the combined round. Sky (`UXS_SkyMap` DXT1, `UXS_Sky`), ADL light props + `UXS_LightSLM` (DXT5), `AutoSphericalLightMap 1`, `UsesOldLighting 0`, HDR props copied from FortDodge, water cube kept for the reflection. | 130 |
| `CombinedEntities` | Order: tuff, water nat (+ reflection), ads (skip), backdrop terrain3 (the first `DirtLookMaps()` call), forest bedford3, flagger. `BaseFlagger base1`: id 18,000,003, Untamed pose + lift, axes rescaled to the base entity's row norms. `AddExtra`: the national exception keeps Bedford's own SP_DuncanRacing texture when the bytes differ. | 110 |
| `WaterReflection` | `clamp`. National name `UXW_<cube minus ReflectionMap>WaterCube`. Source = the level-env cube when set. Keep the source cube as a base closure root. | 40 |
| `AssembleScene` | `MapMaterials` (argv order, then glass-map rows `sorted(set(dropped) & used)` matching `/glass/i`, explicit rows win; stock-lib fallback for material, textures and shader) before the dropped filter. Then `FarTint`, then the filter, `_final_dropped`, `PartLook` / `PartRockBlend`, then the y offset. | 220 |
| assets | `ZonesReplacement nat2`, `DirtLookMaps` nat branch (+ ground colour layers), `TerrainReplacements` (gate pad, then hf-under-parts on a copy; tinted layers via `TexBc(straight_alpha)`; tdf `NAT_Bedford-nat`). `TerrainReplacements` must stop freeing `dl.mask` / `dl.topdown` before zones and part-look have run. | 180 |
| `BuildInfo` | `level_key`; rollout records `level_env`, `reseat_on_ground`, `prop_move`, `render_only`, `ai_tuning`, `national{slot, tdf_suffix, hf, src_shift, base_level, backdrop, massive_ads_skip, tdf_unlink_sections}`, `backdrop`, `forest`, `flagger`, `far_tint`, `part_look`. | 80 |

### 4.6 Scenery

| C# | Reference | Work | Size |
|---|---|---|---:|
| `UxWater.cs` (+ `UxWater.Nat.cs`) | `ux_water.build_nat` | `ReflectionCube` clamp branch (`REFLECTION_SUN` 10, in-paint the sun texels, clamp max channel to 1 keeping the hue). `WorldHeights` (inside the square: HF bilinear; outside: Untamed trncol raster max + lift - 0.5; then far scenery; NaN becomes +inf). `FarSceneryTris`, `BuildNat` (box, wet test, description grid flipped so row 0 = -Z, dry course, seeds, dilation 2 cross, lower clip, textures, entities; kit first). `LowerClip`, `CoursePoints`, `DryCourseClip`, `SeedClip`, `TiltStrips`, `UxNd.Label8`. Expose `UxTerrainStage.Raster` (same tie rule) instead of rewriting it. Cache the shifted trncol per level (the reference re-rasterises up to ~70 times on Kittery). | 450 |
| new `UxBackdrop.cs` | `ux_backdrop` (rule clip) | Untamed terrain outside the square, clipped at +-(half - 0.5) by Sutherland-Hodgman (x=+h, x=-h, z=+h, z=-h, in float64, stored once as float32). 512 ft cells keyed by **float32** centroids. One tinted colour map `UXB_<short>_Ground` (DXT1 1024, gain = TopDown ring mean / colour-map ring mean). Render-only models with ids 46,000,000 + n. | 280 |
| new `UxForest.cs` | `ux_forest` bedford3 | Base forest NAT_ST_A_Eco and its 6 types. Untamed trees (one `.forest`) mapped by `TYPE_MAP(_LEVEL)`. `PlaceV3`: 60 ft near rule, conifer retype, trunk cap, 7/15 ft guards with the bend radius from `RidePath`, prop collision drop (after `--prop-move`), `covered_2d` for outside trees, `CLEAR_LEVEL` (Clearwater), 16-point root-ring sink. 20 x 20 clusters, float32 data, BXML forest encoding with the forest flags as `UXF_<short>_Eco`, entity id 18,000,002. `FAR_SCENERY_PREFIXES` deliberately omits KP_EoW and PL_EoW: keep it (209 and 152 trees dropped). | 750 |
| `UxForest.Species.cs` | `ux_forest` stock species | `_species_types` (stock types appended; `retype_ok` uses the indices from before), `_species_finish` (keep used types, repack the billboard atlas: crop, LANCZOS to 252, 256 cells, DXT5 `UXF_<short>_BB_D/_N`), `COLLISION_BORROW`. Register the extra assets **before** the forest asset (V4.14 load order). | 300 |
| new `UxSkyEnv.cs` | `ux_skyenv` | `UntamedEnv`, `CheckDome`, `LookupGrid` (2880 x 1440 az/el raster, pole fans, wrap pass, column fill), `SkyImage`, `SkyMaterial`, `RawRig` + NNLS, `Rig` (Sutherlin calibration, sun elevation >= 20 deg), `AdlMatrix`, `ColourProps`, `SlmImage`, `WaterCube` (Untamed specular cube x k, box reduce, own mips, float16), `HDR_PROPS`. | 670 |
| far tint (builder) | `far_tint` | Far entities = level.json keep entities matching `/_EoW/i`. Land materials = Template_Diffuse, not lake/water, plus `--far-tint-blend` rows. Source = `sorted(set(land.values()))[0]` (ordinal). `UXE_<short>_FarGround` DXT1. | 80 |

### 4.7 Ground look and parts

| C# | Reference | Work | Size |
|---|---|---|---:|
| `UxDirtLook.cs` | `ux_dirtlook` | `NatLook` + `NatGrooveIds` (groove-auto: 50 % rules, corridor dilated 3 px). `NatZones` (W = 1024, transposed engine order, nat2 ORs the painted groove). `GroundColour`, `GroundRegions`, `ChainWeights`, `GainForMean`, `UntamedDetail`. S = `HfSize - 1` (2047 or 4095). | 950 |
| `UxBuildTrack.ZonesPatch` | builder | Mode `nat` (layers given, shape check, keep the "layer 0 still holds 7" check). | 30 |
| new `UxPartLook.cs` | `ux_partlook` | `WeightChannels`, `DetailTexture`, `LightTexture`, `TileUv`, `Chunks`, `Group`, `Build` (hf), `WeightField`, `RockBlendTextures`, `BuildBlend` (hf-blend). Builder `PartLook` / `PartRockBlend`: roles from `material_requests.json` and `terrain.json`, variants, `_extra` order, MaterialList re-point, `Template_Diffuse_AO` added from the lib if missing. | 900 |
| new `UxHfUnder.cs` | `ux_hfunder` | `Samples`, `Hidden`, `Cells`, `UnderParts` (80 iterations), `BumpLift` (client). Called on a copy after the gate pad. Done in M11. | 280 |

### 4.8 Numeric parity hazards and how to handle them

The reference runs numpy 2.5.4 and scipy 1.18.1. `core/plan/UNTAMED_CONVERT.md` "numpy rules that decide bytes" applies;
these are the national additions.

| Hazard | Where | Handling |
|---|---|---|
| `scipy.ndimage.gaussian_filter` kernels | `nat_look` (sigma 1.5, reflect, radius 6); `weight_field` (sigma 0.7, **constant** mode, radius 3) | Pin the half-kernels as bit patterns, never `Math.Exp`. 1.5: `3f17638649a0fcd1 3f50d891ab53680a 3f7f1e741f80c9b8 3fa26dd9e7a284e1 3fbbfdc88289323c 3fcb42851d1c8a96 3fd1058ef29a59d7`. 0.7: `3f0eaf0abfddfc57 3f83b3170a27df78 3fca4a892b55c7f0 3fe23c2d39adde1d`. Add a zero-border variant of `UxImaging.GaussianFilter`; axis 0 then axis 1, the existing symmetric order. |
| `scipy.optimize.nnls` (Lawson-Hanson, BLAS over 2048-long columns) | `ux_skyenv.raw_rig`, 3 channels per level + the Sutherlin calibration | Done (M8): `UxNnls` ports scipy 1.18's `src/nnls.c` with the OpenBLAS kernels it runs (DYNAMIC_ARCH SkylakeX on the reference machine: ddot = 4 AVX-512 FMA accumulators folded to 4 AVX2 ones, x87 dnrm2 with 4 accumulators at the Windows x64 double precision control, the SSE2 dgemv_t one-column kernel + its fused scalar tail, the daxpy FMA under dger) and netlib dlarfgp / dlarf / dlartgp / dlapy2. Bit for bit on all 66 calls of the 11 level-env finals and on 40 random 2048 x 4 problems: no pinned table. |
| `np.linalg.lstsq` (dgelsd) | `ground_colour` (CR, DS) | Done for one unknown (M9, Copper Valley): `UxLstsq` ports dgelsd's path in **numpy's own** OpenBLAS (0.3.34, SkylakeX kernels; not scipy's). Its LAPACK is netlib 3.12.1, whose reflectors are applied by the new `dlarf1f` (v(1) = 1 implicit: w = dgemv_t over rows 2..m, w += c1 by daxpy, c1 = fma(-tau, w, c1)); the older `dlarf` that scipy's LAPACK still runs misses by an ulp on 72 of 132 random problems. Path 1a: dgeqr2's dlarfg (x87 dnrm2, netlib dlapy2), dorm2r, dlalsd's n = 1 branch = dlascl (b1 * (1 / d1)). Bit for bit on Copper Valley's 3 calls and on 134 random one-unknown problems (`lstsqprobe.py`): no pinned table. Del Sol solves two unknowns and its bump plane three (M11): dgebd2, dlasdq / dbdsqr (dlasv2, dlartg, dlas2, dlasr, the strided drot as gcc contracts it), dgemm as an fma chain, dorml2: ported, bit for bit on 2,000 probe problems and the 5 calls (see M11). |
| `np.linalg.inv` (dgesv) | node bake (`UxMeshes.Inv3`, so far validated on 5 pivots only), `gate_pad`, intro chain | Validate `Inv3` bit for bit on every node matrix of every baked model of the 12 levels before trusting it. |
| BLAS FMA chains behind `@` | placed bounds, far scenery tris, sky grid, rig/SLM gemv, lum dot products, `start_gate_behind`, intro matrices | `UxNp.MatMul`/`MatVec3`/`Dot`, `UxRaceNum.Norm3`/`Dot3`/`MatMul4`. Check that MatMul is row-count independent for large m (thousands of far-scenery vertices). `norm(axis=k)` is **not** BLAS: sequential sum of squares. |
| float32 vs float64 (NEP 50 weak scalars) | `nat_look` (mask float32; `grassy * 0.91` in float32), backdrop cell keys (float32), clamp cube (float32), Clearwater macro mask (`macro @ float32 lum` is a float32 sgemv) | Cast explicitly. The Clearwater sgemv (contiguous, lda 3) is `fma(b, w2, fma(g, w1, r * w0))`: bit-identical on all 4.2M pixels (M3). |
| Mean order | `.mean(0)` on (N,3): sequential slice adds (ring means, far tint, layer means, rock luminance, cube face means); 1-D and whole-array means: pairwise | `UxNp.Sum` for pairwise, a plain loop for axis 0. |
| `hypot` | `math.hypot` (CPython vector norm) in `_path_arrays` and `gate_freeride_start` (GF, KP free-ride start); `np.hypot` everywhere else | `UxRaceNum.PyHypot` vs `NpHypot`; never mix. |
| Transcendentals | `math.atan/atan2/sin/cos` in `takeoff_limit`, `np.cos/np.sin(np.radians(yaw))` (written float32), 2048-point Fibonacci hemisphere (arguments to ~4,900 rad), sky grid | Windows .NET and CPython both use the ucrt. macOS / Linux libm may differ by 1 ulp. Verify on each platform with the race tdf md5s; ship correctly rounded versions if a platform differs. |
| `planar_fits` `lstsq` | the sign of 0.0 (known deviation) | Re-measure on the 10 worlds' many more materials. |
| `ndimage.label` 8-connected numbering, `np.unique`, `ndimage.sum` | water dry course / seeds (labels appear in records) | `UxNd.Label8`: number by first pixel in raster order. |
| `distance_transform_edt` of an all-true mask | `lap_distance` when the lap misses the grid | Returns distances to a phantom feature at (-1, 0); `UxNd`/`Edt2` must reproduce it. |
| `ux_terrain.lap_polyline` reads the **unshifted** tdf | ruts test numbers in terrain.json | Reproduce the quirk; do not fix it. |
| cKDTree | `align_render` (Lakewood), forest corridor/groove/prop distances, nearest ride-path index (bend radius) | `UxImaging` k-nearest grid with lowest-index ties. The forest's `props_hit` owner is `ids[0]` of an unsorted `query_ball_point`: the first hit in the tree's index array, reproduced by `UxForest.KdOrder` (scipy's build.cxx with libstdc++'s `nth_element` / `partition`: scipy's Windows wheel is a GCC / mingw-w64 build), equal to `cKDTree.indices` on 30 random point sets (M8). |
| Ordering | glass-map rows, far-tint source, base colour-map texture, `dress` set, keep_far (argv order in, sorted record), overrides (argv order, later wins), mmap insertion order, water asset order (re-set keeps the first position), species type indices | `StringComparer.Ordinal`; insertion-ordered maps; `UxAssetMap.Set` must keep the first position. |
| Rounding | `round()` / `np.round` half-even; `(x*255+0.5).astype(uint8)` truncation; `astype(int)` truncation; `round(v, 1)` for AI limits | `UxNp.Round`, `PyRound`, explicit truncation. |
| float16 | water cube `.astype('<f2')` from float64; part-look uv | `UxNp.DoubleToHalf` (never through float). |
| numpy `%` | heading wrap, lap modulo, `_dome_uv`, `_bilinear_wrap`, `sample_tex` | Floor-mod helpers (C# `%` truncates). |
| Python `sum()` over np.float64 items | `flat_light` | Plain left-to-right (not the Neumaier path for Python floats). |
| HF bilinear variants | `_hf_sampler` (AI, reseat, forest, water) vs `ux_terrain.sample_tex` vs `_bilinear_wrap` | One helper per convention, written in the exact operation order, with no FMA contraction (watch IL2CPP/clang `-ffp-contract`). |
| `weight_field` pick | `np.lexsort((ww, y, idx))`, last per idx, strict `y > best` across chunks of `400000 // len(L)` | Keep the chunk partition. Measured (M11): the points' einsum (strided k) is `(a0+a1)+a2`, the weights' (contiguous) `(a0+a2)+a1` (numpy's SIMD kernel). |
| PIL LANCZOS + BC | atlas repack (crop + resize RGBA), backdrop resize to 1024, Untamed detail resize, every `tex_bc` mip chain | `UxPil.Resize` / `UxBase.TexBc` as they are. |
| `tex_r32f` floor slicing | DISP mips | Same bytes as the C# loop for power-of-two sizes (every final). Assert power of two. |

## 5. Port order (milestones)

Each milestone ends in a checkable state. Every milestone also ends with the 18 stadium/arena hashes of expected.txt
unchanged.

**M0. Freeze the reference.** The reference's finals were built with six different builder versions, mostly with stage
reuse, and its nationals snapshot cannot build the freestyle arenas.

1. Make one merged reference (freestyle snapshot + nationals). Prove it on norton-v7, fairview-v7, dyson-v2 and westlake-v3.
2. Rebuild the 12 finals (and delsol-v7) from scratch, without reuse, and compare with the releases.
3. Copy the stage outputs and build files into the local, git-ignored `tests/untamed_convert/reference/` as the parity targets.

*Done when:* the merged reference rebuilds the 4 stadium proofs and the 12 finals identically, or every difference is
explained and the new bytes are accepted as the target.

**M1. Level table and frame plumbing.** `UxCommon` rows and helpers, `LevelKey`/`WorkName` everywhere, `HfSize`
replacing `HF_SIZE`, `UxNational.ShiftCropTerrain`/`InnerMask`/`ShiftTdf` (stadium input unchanged), `UxStock` pins and
rows, `UxBase` NAT_Bedford policy, `UxBuildShared` per base level.
*Done when:* `Prepare()` on NAT_Bedford keeps exactly Base 139 / FreeRide 12 / SectionRace 1 and its Base sub-scene equals
the reference's; stadium hashes unchanged.

**M2. Level and meshes stages for Sutherlin.** `UxLevel` mode nat (shift, crop, keep_far, lod top, rigid bake, dress,
free-ride start), `UxMeshes` lod top + node bake (after `Inv3` is validated on all node matrices).
*Done when:* Sutherlin's `level.json` and `level_fr.json` equal the reference as documents (except tool md5s), and
`meshes.json` and every part md5 match. Then the same for all 12 (Lakewood SnakeTag, Greenfield/Kittery DropGate,
Crawley A `other_line`, the B rows' `ChampionshipNational1`, Copper Valley fences).

**M3. Terrain stage at 2,048.** Grid refactor, crop and inner mask, nat tables, low-layer boxes, lift rule, `national`
block, `NatGround` arrays. Order: Sutherlin, Clearwater (EXCLUDE, macro mask), Kittery (boxes), Lakewood (`AlignRender`),
Crawley A/B, Greenfield, Del Sol. Collision, materials and textures stages on the national inputs.
*Done when:* `hf.npy`, `excluded_tris.npy`, `footprint.npy`, parts, collision, materials and textures match, and
`terrain.json` equals the reference as a document except the npz md5, for the eight 2,048 levels.

**M4. Terrain stage at 4,096.** Copper Valley, Pine Lakes, Split Oak (A and B). Memory: band the full-grid passes and free
grids per round (section 7).
Already done in the M3 review: the heightfield's per-round grids are reused and every grid is dropped after its last use; the
five reach rasters and the outside fill are skipped when the footprint is the whole square (every national); `checks.outside`
is computed right after the heightfield; the map references are z-scored one at a time; `choose_map` and `std` allocate no
temporaries (`UxNp.SumProduct`, `UxNp.SumSquaredDeviations`); `nat_ground.mat` is rastered in bands. Still open at 4,096: the
z-scored references stay live while the maps are chosen (up to 22 x 134 MB: recompute them per texture, or band the
correlation); each edge-round raster is a full grid plus its int grid; measure the peak under Unity Mono, not only dotnet.
*Done when:* the same checks as M3 pass for the four 4,096 builds.
*Done (M4).* Copper Valley, Pine Lakes and Split Oak A / B match fresh reference outputs as the 2,048 levels do: every terrain file
byte for byte, terrain.json as a document (0 / 0 / 10 / 10 planar-fit zeros of the other sign), the nat_ground arrays bit for bit, and
the collision, materials and textures stages byte for byte. The terrain code needed no numeric change at 4,096; the work was memory:
- `MapReferences` keeps only the z-scored height (in place of the raster's top surface), the material per pixel (int16, as the
  nat_ground `mat`) and each coverage reference's mean and std. `ChooseMaps` chooses the maps of all textures in one pass: the
  correlation `(a * r).mean()` is a pairwise sum, taken node by node (`UxNp.PairwiseNodes` / `PairwiseFold`, nodes of 2^18 values)
  with each coverage reference rebuilt per node from its rows (`UxImaging.GaussianFilterRows`: the same lines, the same values).
  The means and stds (of each coverage reference, and of each texture / map / channel's samples) are node sums folded the same
  way, the squared deviations in a second pass, so no full-size sample array is made. The banded filter runs at most 8 workers
  (`COVER_JOBS`) from one buffer pool shared by both functions (about 9 MB a worker), whatever the thread count.
- `BuildHeightfield` works in two reused float64 grids (h, aux) and one pair of int grids (the nearest-feature transform), rasters
  in parallel row bands (`RasterInto`, no triangle grid when unused), fills holes from h in place (no `nearest_fill` copies),
  computes `near` from the transform without distance grids, and on a national aliases hFinal to h. `UxNd.DistanceTransformEdt`
  gained a buffer + jobs + cancel overload (lines in parallel, the same result).
- Fidelity, coverage and the preview read the float32 heightfield directly (no float64 copies).
- `UxTerrainOptions.collect` (passed from the builder's `collect`) collects at each step, and inside the ground step after the
  map references, after the map choice and after the layer test; the ground step has its own progress steps (ground maps per
  node, ground layers). Every `Parallel.For` of the stage (and the float `UxImaging.GaussianFilter` it calls) takes the stage's
  `jobs` and cancel token, `CheckParts` / `Match` included. `HfPreview`'s sort (1-2 s) is not cancellable inside.
Measured per level in its own process (16 threads, `collect` on). "Import" is how the importer runs the stage (`keepNatGround`
false); "kept" is the nat_m3 harness, which keeps the nat_ground arrays to compare them (0.23-0.58 GB more):

| Level | Import, .NET 8 | Import, Unity Mono (64-bit Boehm) | Kept, .NET 8 | Kept, Mono | Reference (Python) |
|---|---|---|---|---|---|
| Copper Valley | 18.4 s, 0.89 GB | 32.5 s, 0.86 GB | 18.6 s, 1.12 GB | 32.4 s, 1.33 GB | 367 s, 7.5 GB |
| Pine Lakes | 13.9 s, 1.05 GB | 23.4 s, 0.92 GB | 14.4 s, 1.40 GB | 24.1 s, 1.50 GB | 215 s, 5.8 GB |
| Split Oak | 13.1 s, 1.02 GB | 21.4 s, 0.90 GB | 13.0 s, 1.33 GB | 22.1 s, 1.34 GB | 214 s, 5.8 GB |
| Split Oak B | 12.7 s, 1.03 GB | 21.6 s, 0.90 GB | 13.9 s, 1.34 GB | 22.5 s, 1.34 GB | 216 s, 5.8 GB |

Before M4 the C# peaks were 3.0-4.9 GB (.NET); the 32-bit `mono-bdwgc.exe` ran out of memory. In the first M4 round (kept
arrays) they were 1.38-1.64 GB (.NET) and 1.50-1.62 GB (Mono); the map test then peaked above the heightfield (one 134 MB sample
array in each of `MapReferences` and `ChooseMaps`, uncollected between them, and a filter buffer pool per function sized by the
thread count). Where the import peaks now, per step (peak working set):
- Mono (the in-game runtime): the heightfield 856-899 MB and the map test 860-919 MB are within 20 MB of each other (Pine Lakes
  919 MB in "ground maps"). Live there: the heightfield's h, aux, the transform pair, ten bool grids and the sources; or the map
  test's 134 MB height reference, the 34 MB material grid, the footprint and the 72 MB filter pool. Going lower means banding the
  hole fill and the edge-mask transforms, and holding the height reference by node.
- .NET: "ground layers" (1.02-1.05 GB at Pine Lakes and Split Oak, 0.79 GB at Copper Valley), above the heightfield (0.85-0.96
  GB). It is mostly short-lived 2,048 px arrays of the layer test and the TopDown (rasters, lap distance, mask samples, footprint
  filters, PNG buffers) that .NET collects late; Mono, which reuses the space, does not peak there.
The kept nat_ground arrays (435 MB of data) add 0.23-0.58 GB to the peak (M7 decides whether they are regenerated or stored). The Mono measure runs the
converter in Unity's EmbedRuntime `mono-2.0-bdwgc.dll` on the unityjit profile (local harness `reference/nat_m3/mono.sh`,
`UX_KEEP=0` for the import measure), byte-identical there too. Reference times were taken with two reference runs at once.

**M5. Race build.** `UxRace` Bedford template, `-nat` asset, `UnlinkSections`, gate-col skip, intro follow/yaw/lift;
`UxEntities` render-only and national drops; `UxAds` skip + outside_crop; reseat and prop-move.
*Done when:* the race tdf md5 before tuning equals the reference's `ai_tuning.md5_before` for all 12 (table in 6.2), and
`Anchor_Intro` matches on the 8 yaw/lift tracks.
*Done (M5).* For all 12 finals, with each final's own command line (`UxTrackOptions.Table`), the port matches a fresh run of the current
reference (local harness `reference/nat_m5`: `ref_nat_m5.py` runs the builder's S7 / S8 code and the MassiveAd panels on the M2 / M3
reference stage outputs):
- the race tdf before race-line tuning byte for byte. The fresh reference run gives exactly the md5s of table 6.2, `md5_before` and
  `md5_after` alike, so table 6.2 stands as the target for M6 too;
- race.json as a document (outside the paths in `source`, `tdf.source` and `freeride.layout.hf_source`), `moves.Anchor_Intro` included on
  every track (all 12 use `--intro-follow gate`; 8 turn or lift it);
- entities.json as a document (outside the paths), every element's (sub-scene, Id, Matrix) after `--reseat-on-ground` / `--prop-move`
  (Sutherlin), and their records;
- the MassiveAd record, the panel entities' props and their assets (`--massive-ads-skip` on Sutherlin and Crawley B);
- `UxTrackOptions.Record` equals `vars(o)` on every key it writes.

What changed: `UxRaceTemplate` reads a non-FortDodge base through `UxBase.LoadPrepared` and, for a `-nat` base, takes the gate model /
collis from its TO_StartingGate (BE_StartGate / BE_StartGate_COL) and its own drop gate -> start gate distance (6.7309 ft, a `cblas_ddot`
chain); `UxRace` shifts the race line (`UxNational.ShiftTdf`), unlinks sections after the zero padding (`UxNational.UnlinkSections`), skips
Clearwater's sections 23 / 24 / 29 in the start-gate collision test and moves `Anchor_Intro` with the gate (`--intro-yaw` uses `Math.Cos` /
`Math.Sin` of `yaw * (pi / 180)`, as `np.cos(np.radians(yaw))`: bit-identical on Windows (ucrt), still to check on macOS / Linux, open
question 8); `UxStartPack.TdfSections` and the entities' bale reseat read the shifted line; `UxEntities` has `render_only`, the national
WP3-skipped and multi-part physics drops (Crawley A / B: 2 each) and the `lod_top` group count; `UxAds` has the skip list and the
`outside_crop` filter; `UxBuildTrack` has `ReseatOnGround`, `PropMoves`, the national option rows and the national `Record` keys, and the
builder uses the base level's race template and the template's own race-line name `tslot + TdfSuffix(tslot)` (`-sx` on a stadium /
arena base, `-nat` on NAT_Bedford) in the asset rename, the tdf replacement and the closure root, as the reference (review fix after M6:
the last two still said `-sx`, latent while `Validate` refuses national builds). The race build does not see `--render-only` / `--reseat-on-ground` /
`--prop-move` (it reads level.json itself), as the reference (question 11). A national build still stops in `Validate` until M6-M11.
Left for later: race-line tuning (M6); `--flagger base1`, `--anchor-move` on the assembled scene, the level-stage options in the stage
stamp, the build_info `national` / `ai_tuning` records (M7); `--hf-gate-pad` (the DISP gate pad, M8).

**M6. Race-line tuning.** `UxAiLimits`, `EdgePull`, `RaceLineTuning`.
*Done when:* the final tdf md5 equals `ai_tuning.md5_after` for all 12.
*Done (M6).* For all 12 finals the port's race build tuned by `UxBuildTrack.RaceLineTuning` gives the final tdf of a fresh run of the
current reference byte for byte, and that is the md5_after of table 6.2 on every track (local harness `reference/nat_m6`: `ref_nat_m6.py`
runs the builder's `race_line_tuning` on the M5 reference's race build and dumps every step's tdf, the limits and the cuts). Also equal:
`race.ai_tuning` and the whole race.json as documents (outside the paths), each step's tdf (edge pull, limits, window, steep no-respawn,
listed nodes, finish pull, shortcut markers), the limits `[(section, node, v, why)]` and the cuts `(side, i, j)`.
What changed: new `UxAiLimits.cs` (the v5 path of `ux_ailimits`: `HfSampler` = `_hf_sampler`, `RidePath`, `ComputeV5` with the take-off rule,
the circular lap approaches / corner windows and the overrides, `Apply`, `Window`, `SteepNoRespawn` (uphill; abs is the absolute value),
`FlagNodes`, `FinishPull` own / anchor, `ShortcutMarkers` returning its cuts instead of the `last_cuts` function attribute);
`UxBuildTrack.RaceLineTuning` in the builder's order right after S8, so `tdfBytes` holds the tuned bytes for every later step, with
`race.tdf.facts` refreshed (`UxRace.TdfFacts`) and `race.ai_tuning` recorded (also `rollout.ai_tuning` in build_info, after `render_only`).
`Validate` refuses the tuning options off a national and the values no final uses (`--ai-limits-rule` other than v5, `--ai-limits-scale`
other than 1, overrides without `--ai-limits auto`, `--steep-norespawn-mode abs`). Numbers: `math.atan` / `math.atan2` / `math.sin` /
`math.cos` are `Math.Atan` / `Atan2` / `Sin` / `Cos` (the take-off rule, the headings): equal on Windows (ucrt), to check on macOS / Linux
(open question 8); `math.sqrt` is correctly rounded everywhere. No scipy call is involved; the numpy parts are element-wise (the HF
bilinear, `np.hypot` = sqrt(x*x + y*y) as measured), `cumsum` left to right, float `%` as fmod with the sign fix, `searchsorted` left,
`argmin` first index, `linspace(0, 1, n)` and `np.linalg.norm` (a ddot chain, `UxRaceNum.Norm3`).
Review round after M6: the builder's tdf replacement and closure root now use `tslot + TdfSuffix(tslot)` like the rename (see M5), and the
`--reseat-on-ground` log line is `'%+.2f' % round(dy, 3)` (dy's sign bit, `UxRaceNum.PyFixed` of `UxNp.PyRound(dy, 3)`) instead of .NET's
`"0.00"`, which rounded the raw dy and drops the sign of a negative value rounding to zero on Mono (log text only; the record was right).
Re-run afterwards: nat_m5, nat_m6 (all 12), nat_m2, nat_m3 (all 12) and the full stadium check (fresh scratch) pass, `expected.txt` unchanged.

**M7. Sutherlin end to end.** Sutherlin is the simplest final: no level-env, part-look, species or ground colour. It needs
the following, each checked on its own first:
- `NatLook` and `NatZones` (dirt-look `maps_md5`, zones `md5_after`);
- national water with lower clip and far scenery;
- `UxBackdrop` terrain3 (cell surfaces/models, `UXB_` texture);
- far tint (+ blend);
- `UxForest` bedford3 (`UXF_sutherlin_Eco`);
- flagger base1, material-map, ads skip, the package kind;
- the nat ground arrays. `UxTerrainStage.Convert(..., keepNatGround, out natGround)` returns them only from a fresh terrain
  run in the same process. Decide before wiring the dirt look. Either persist them in the work store as deterministic raw
  arrays (not an npz, which carries zip time stamps), so that a reused terrain stage (`build_stages.json`) or another process
  can read them. Or call `NatGround` again from the dirt-look step (hf, excluded set and the ground record re-read), so that
  nothing is held across stages (about 435 MB at 4,096, past the `GC.Collect` at each step boundary).

*Done when:* sutherlin-v7's `.dx9.level` and flag-patched `.dx9.scene` are byte-identical to the release, the package is
equal by decoded resources and the database by all but Heap/Package offsets.
*Done (M7 pieces).* Each piece matches a fresh run of the current reference on Sutherlin's final options (local harness
`reference/nat_m7`: `ref_nat_m7.py` runs the builder's own `dirt_look_maps`, `zones_replacement`, `water_reflection`, `far_tint` and
`ux_water.build_nat`, `ux_backdrop.build`, `ux_forest.build` on the M3 / M5 reference stage outputs and the M6 tuned tdf; the fresh records
equal sutherlin-v7's build_info):
- **The nat_ground arrays: kept in the work store.** The terrain stage writes `terrain/nat_ground/mat.npy` (int16, the npz's `mat`,
  np.save bytes) and `mask_client.npy` / `macro_client.npy` (float32 2048 x 2048 x 3: `on_client(mask / macro, size - 1)`, the only form
  any reader takes them in: nat_look, nat_zones, ground_colour, untamed_detail). `UxNatGroundMaps.Read` gives them to the dirt look, the
  zones and the forest (the whole `mat` for its groove points). Nothing is held across the stages, a reused terrain stage keeps them, and the
  client grid is 2048 at 4,096 px (133 MB written at 4,096, 108 MB at 2,048; the band loop fills them, no full mask / macro is made unless
  `keepNatGround`). The import peak at 4,096 is unchanged on .NET (Pine Lakes 1.05 GB, Copper Valley 0.89 GB); Mono not re-measured.
  The files are not in terrain.json `files` (the reference has the npz there). **Bump `UxBuildTrack.PORT` with the assembly step**: a
  terrain stage staged before this change has no `nat_ground/` folder.
- `UxDirtLook.NatLook` / `NatZones` (+ `ZonesPatch` mode nat): the three maps byte for byte (maps_md5), zones layers and packdata
  (md5_after), both records. Gaussian sigma 1.5 / 0.7 kernels pinned in `UxImaging.GaussianKernel`. A national records `tool_md5`
  `TOOL_MD5_NAT` (the nationals ux_dirtlook.py), a stadium keeps the freestyle snapshot's.
- `UxWater.BuildNat` (`UxWater.Nat.cs`) + `ReflectionCube` clamp + `ReflectionAssetName`: every `world_heights` grid bit for bit, the
  record, all assets and entities, on **all 8 water finals** (lower clip, far scenery, dry course and seeds on Clearwater, tilt strips on
  Kittery; the reference run has no level-env cube, so the reflection source is Bedford's cube).
- `UxBackdrop` (terrain3): the clipped materials bit for bit, 179 cells, 360 assets byte for byte, the entities and record.
- `UxBuildTrack.FarTint`: record, `UXE_sutherlin_FarGround` texture / material, the 4 re-pointed MaterialLists.
- `UxForest` (bedford3, Bedford species): place_v2 input / keep / output bit for bit, `UXF_sutherlin_Eco` byte for byte (4,983 trees),
  the entity and record. The forest BXML writes numeric attribute counts 1 (`UxBxml.EncodeTree(..., countNumericAttrs)`).
Wired in the builder but not yet run end to end (national builds still stop in `Validate`): the dirt look / zones nat branches, `--ec-water
nat` + the national reflection name, `--backdrop terrain3`, `--forest bedford3` (prop-move record), `--far-tint auto` before the dropped
filter. Still open for the assembly step: flagger base1, material-map / glass-map, the level-stage options in the stage stamp, the
build_info national keys, the whole-track comparison; CLEAR_LEVEL (Clearwater) and stock species in the forest (M8); the level-env water
cube as the reflection source (M8).
*Done (M7 assembly).* sutherlin-v7 builds end to end from the disc and the Reflex library (`UxBuildTrack.Build`, 23-26 s on 16 threads,
39 s on one) and matches a fresh whole-track run of the current reference (`ref_nat_build.py`: every stage fresh, 167 s), whose four files
are in turn identical to release/sutherlin-v7 (all four sha256s, the package included). Local harness `reference/nat_build`:
- `.dx9.level` byte for byte (sha256 25c6163e..., the `TestedNatLevelSha256` of section 6.3) and the flag-patched `.dx9.scene` byte for byte
  (755,364 bytes), against the fresh build and the release;
- `.dx9.database` as a document apart from Heap offset / size and Package offset / heapOffset; the package by decoded resources (1,533 of
  1,533, same order, also through the client's reader), against both;
- mod.ini (`kind = national`, `Sutherlin Valley (Untamed)`) apart from the author / description wording; build_info.json as a document (the
  national key set: `rollout.backdrop` / `forest` / `flagger` / `national` / `ai_tuning` / `reseat_on_ground` / `prop_move` / `render_only`,
  `assembly.material_map`, `far_tint`), outside the environment fields of the stadium comparison; the 115 switches of
  `UxTrackOptions.Record` equal the reference's `options`;
- one thread gives the same seven files; a second run reusing the staged stages (`build_stages.json`, the `terrain/nat_ground/` arrays
  read back) gives them too;
- a build cancelled at 12 points from 0 to 18 s ends with an `OperationCanceledException` within 0.7 s (`nat_build --cancel`; cancel
  checks added between the combined-round pieces, the terrain textures, before the zones and in `UxForest`, which had none: up to 3 s
  before).
What changed: `Validate(lv)` builds a national only when its level key is in `UxTrackOptions.PORTED_NATIONALS` (Sutherlin) and refuses the
switches of M8-M11 (`--level-env`, `--part-look`, `--forest-species stock`, `--glass-map`, `--hf-gate-pad`, `--groove-auto`, `--ground-colour`);
the level stage gets `lod_models`, `keep_far` and `dress` (also in its stage key); `BaseFlagger` (`--flagger base1`, id 18,000,003, last in
the combined round); `MapMaterials` (`--material-map`, stock-lib fallback with `UxStock.MatInfo`, + the `--glass-map` rows) before the far tint,
the mapped names taken out of the dropped set; the dirt look `nat` in `TerrainReplacements` (its maps freed only after the zones); `AddExtra`'s
national tuff-texture exception; the base cube kept as a closure root behind the water's reflection copy; `UxPackage` kind `national`; the
rollout's national records. Process peak 1.55-1.93 GB (.NET, 16 threads; the managed heap at the step boundaries at most 0.58 GB): to measure
under Mono with the importer (M10). **`UxBuildTrack.PORT` must go to `UxBuildTrack/5` before the nationals ship** (comment at `PORT`): a
work store staged by /4 has no `terrain/nat_ground/` and an older level-stage key.
*M7 review fixes.* `UxForest.TYPE_MAP_LEVEL` was only partly ported (Clearwater with 3 of its 11 rows, no other level): it now holds the
reference's whole table in its row order (Clearwater's 11 rows, Del Sol, Greenfield, Lakewood, Kittery Point, Crawley Creek, Copper Valley,
Pine Lakes, Split Oak; checked against the reference's source by a script). `nat_m7 lakewood pinelakes --parts forest` (both finals run the
Bedford species) now matches a fresh reference run bit for bit: place_v2 in / keep / out, the record, `UXF_<short>_Eco`, the entity (Lakewood
has one tree inside a dynamic prop, so the prop-hit path is exercised once there). The forest no longer reads a second copy of
`terrain/nat_ground/`: `UxForest.Build(..., ground)` takes the builder's cached `UxNatGroundMaps` (the backdrop's `DirtLookMaps()` has read
it when the dirt look is `nat`, every national's default), and otherwise reads the mat alone (`UxNatGroundMaps.Read(..., matOnly: true)`,
no mask / macro client grids: 100 MB less at 4096 px) and the material names from terrain.json. Process peak after the fix: 1.64 GB for a
fresh build, 1.36 GB for the reuse run (was the highest, up to 1.93 GB). Still open for M8: CLEAR_LEVEL (Clearwater) and the stock species.

**M8. The visual round.**
- `UxSkyEnv`: sky, light (NNLS or pinned table), HDR, water cube.
- Forest species stock.
- `UxPartLook` hf.
- Glass-map, groove-auto, gate pad (Clearwater).

Go in this order: Pine Lakes and Lakewood (no species), then Greenfield, Kittery, Clearwater, Crawley A/B, Split Oak A/B.
*Done when:* those 9 finals match as in M7.
*Done (M8 pieces).* Each piece matches a fresh run of the current reference on every final that uses it (local harness `reference/nat_m8`:
`ref_nat_m8.py` runs the builder's own `level_env`, `water_reflection`, `part_look`, the material-map / glass-map block, `gate_pad` and
`base_flagger` on the M5 reference stage outputs and the M6 tuned tdf; `../nat_m7/ref_nat_m7.py --parts forest` the stock species;
`blasprobe.py` / `kdprobe.py` probe scipy's own kernels on random data):
- **`UxSkyEnv`** (new, `--level-env untamed` [+ `--level-env-hdr SX_FortDodge`]) on all 11 level-env finals: the units (the 2048-point hemisphere,
  every cube sample, every nnls call's A / b / x / rnorm, the rig, the 2880 x 1440 lookup grid, the sky image, the SLM image) bit for bit; the
  `level_env` record (outside the extract path in `sky.texture_file`), UXS_SkyMap / UXS_Sky / UXS_LightSLM byte for byte, the edited
  AmbientDirectionalLight / SkyRSData / HDRSettings props (the FortDodge HDR values on Crawley A / B), the water cube and its record.
  Open question 6 resolved: Sutherlin's calibration IBL is read from Sutherlin's disc scene (`UxSkyEnv.CalibrationEnv`; its float32 values
  through ux_level's `_f32s` as level.json holds them), its cubes from Sutherlin's extract. The builder runs it before the combined round
  (`Builder.LevelEnv`, record `level_env`, rollout `level_env`).
- **The level-env cube as the reflection source** (the M7 TODO): `UxBuildTrack.WaterReflectionCopy` (shared by the builder) on the 8 water finals:
  record (`level_env_cube`), `UXW_NAT_BE_A_WaterCube` byte for byte, the retargeted light.
- **`--forest-species stock`** (`UxForest.Species.cs`; the 226-row stock-lib-trees pin table + the 25 type rows in `UxStock.TreeAssets` /
  `TreeTypes`, read from the player's stock levels incl. NAT_DLC05_Dalton by `UxStock.TreeGet`) and **`CLEAR_LEVEL`** (Clearwater) on all 9
  species finals: place_v2 in / keep / out, the record (outside `source` and the template path `species.lib`), the repacked atlas
  `UXF_<short>_BB_D / _N`, the stock tree assets and the forest asset byte for byte, the entity.
- **`UxPartLook`** (new, `--part-look hf`) on the 9 hf finals without ground colour (Copper Valley's tinted base layer is M9, Del Sol's
  hf-blend M11): the record (weight channels, stats, per-material counts), PartLight / PartDirt / UXP_<short>_Dirt, every re-cut surface and
  model byte for byte, the re-pointed MaterialLists; the stock Template_Diffuse_AO shader when the base lacks it. Builder: after the dropped
  filter (`info['part_look']`).
- **`--glass-map` / `--material-map`** (`UxBuildTrack.MaterialMap`, static now) on all 11: the glass and material-map records, the stock-lib
  fallback assets (material, textures, shader via `UxStock.MatInfo`), the re-pointed lists, the dropped set after.
- **`--groove-auto`** (`UxDirtLook.NatGrooveIds`, ported in M7) on Crawley A / B, Kittery, Pine Lakes, Split Oak A / B: the three dirt-look maps
  and the zones (nat_m7 dirtlook / zones; the harness cached the maps across levels, fixed).
- **`--hf-gate-pad 0.0`** (`UxBuildTrack.GatePad`, Clearwater): the padded heightfield bit for bit (628 values raised) and the record; the
  DISP and `terrain_textures` min / max take the padded grid, `hf.npy` and the builder's hf stay.
- **`--flagger base1`** (`UxBuildTrack.BaseFlaggerEntity`, static now) on its 6 finals besides Sutherlin.
`Validate` now accepts the M8 switches and `PORTED_NATIONALS` holds the nine finals without ground colour or blend (Clearwater, Crawley A / B,
Greenfield, Kittery, Lakewood, Pine Lakes, Split Oak A / B) besides Sutherlin; a first whole-track comparison (nat_build against a fresh reference build and the release) passed first on Lakewood, Clearwater and Crawley A (all nine below). Copper Valley
(M9) and Del Sol (M11) stay refused. The reference itself reads Sutherlin's work level.json for every level-env final (a fresh reference build of
one needs Sutherlin's level stage first; the local ref_nat_build.py now runs it); the port reads Sutherlin's disc instead.
*Done (M8).* The nine finals build end to end from the disc and the Reflex library and match as in M7 (local harness `reference/nat_build`,
one process per track, against a fresh whole-track run of the current reference (`ref_nat_build.py`) and against the release): `.dx9.level`
byte for byte (the 25c6163e... of 6.3), the flag-patched `.dx9.scene` byte for byte, the database as a document apart from the Heap / Package
offsets, the package by decoded resources (same order), mod.ini, the 115 switches and build_info.json as a document. The fresh reference
builds equal the releases on all nine (all four sha256s, the package included), so the release and the fresh build are the same target.
| Final | C# build (16 threads) | process peak (.NET 8, after the review fixes) | package | logical | resources |
|---|---:|---:|---:|---:|---:|
| pinelakes-v6 | 41.6 s | 1.94 GB | 108.1 MB | 217.5 MB | 1,834 |
| lakewood-v5 | 28.0 s | 1.66 GB | 62.1 MB | 140.9 MB | 1,495 |
| greenfield-v5 | 30.7 s | 2.18 GB | 66.2 MB | 148.7 MB | 1,443 |
| kittery-v5 | 33.1 s | 2.13 GB | 66.9 MB | 150.9 MB | 1,638 |
| clearwater-v6 | 30.1 s | 1.93 GB | 66.3 MB | 149.1 MB | 1,604 |
| crawley-v6 | 32.5 s | 1.64 GB | 62.0 MB | 136.0 MB | 1,534 |
| crawleyb-v5 | 31.3 s | 1.68 GB | 62.0 MB | 136.4 MB | 1,533 |
| splitoak-v6 | 41.1 s | 1.98 GB | 110.9 MB | 203.9 MB | 1,334 |
| splitoakb-v7 | 40.4 s | 2.15 GB | 110.9 MB | 203.9 MB | 1,327 |
The reference took 3.5-9 min per final (two runs at once). The peaks (1.64-2.18 GB; Sutherlin 1.69 GB in the same run) are still to
measure under Mono with the importer in M10. What changed: `--lzx-core-safe` (Crawley B) is no longer ignored: `UxLzxEncoder.CoreSafe` decodes every LZX
chunk with `UxLzx.XmemDecompress` and stores a failing one raw, as `ux_build_track.lzx_core_safe`, and build_info gets the
`assembly.lzx_core_safe` record (section 3). Found on the way: the client's resource reader caps a resource at 64 MB, below a 4,096 DISP
(section 7); nat_build skips that resource in its client-reader check and names it.
*M8 review fixes.* Memory: the builder drops the level env's checkpoint arrays once `Builder.LevelEnv` has used them (the 2880 x 1440
sky lookup grid alone is 66 MB; only the water cube and its record stay for the reflection); `--forest-species stock` repacks the billboard
atlas one source atlas at a time (`RepackAtlas` decodes an atlas when its first row needs it and drops it after its last row; a 4096 x 4096
DXT5 atlas is 64 MB decoded, and Split Oak used to hold at least 368 MB of them at once); `UxStock.TreeGet` keeps only stock-lib-trees
assets up to 1 MB in the UxStock cache, which lives for a whole import run (the 2.8-22 MB atlases and the larger textures are read and
md5-checked on every call). Process peaks before -> after: Split Oak 2.96 -> 1.98 GB, Split Oak B 2.72 -> 2.15, Pine Lakes 2.67 -> 1.94,
Crawley B 2.17 -> 1.68, Crawley A 1.96 -> 1.64 (Kittery 1.98 -> 2.13, within the run-to-run spread of the collection points). Progress:
the 0.72-0.78 window (7-12 s of level env, backdrop, forest and part look on a national) now reports `sky and light` 0.72, `tuff blocks,
water, panels` 0.73, `backdrop` 0.74, `trees` 0.75, `scene` 0.76 and `part look` 0.77 (a stadium build reports what it did before).
Calibration level: `UxSkyEnv.OpenCalibration` opens Sutherlin with no decoded-asset cache (each of its assets is read once) and turns a
missing file into a "needs Sutherlin_Valley_WORLD of the same disc ... choose the whole disc" refusal; the cancel token reaches its scene
and cube reads; `UxTrackOptions.RequiredDiscLevels(lv)` names it for the importer's up-front check (M10, section 7). Local harnesses:
`nat_build/run.sh` with UX_PYTHON now rebuilds the reference of every final of `--levels` (it rebuilt only Sutherlin's), and
`nat_m8/run.sh` drops each `--x` together with its value when it hands the level names to the reference scripts (`--parts sky` used to
pass `sky` as a level). All outputs unchanged: nat_build passes on Sutherlin and the nine finals against the same fresh references, every
other nat harness passes, and the stadium check passes with expected.txt unchanged.

**M9. Ground colour.** `GroundColour` and the tinted layers with `--ground-detail bedford`.
*Done when:* coyoteridge-v6 matches as in M7.
*Done (M9).* Copper Valley builds end to end from the disc and the Reflex library and matches as in M7/M8 (`nat_build`): `.dx9.level` byte for
byte (25c6163e...), the flag-patched `.dx9.scene` byte for byte (1,248,583 bytes), the database as a document apart from the Heap / Package
offsets, the package by decoded resources (1,968 of 1,968, same order, 227.3 MB logical; 1,967 also through the client's reader, the 85.3 MB
DISP past its 64 MB cap), mod.ini, the 115 switches and build_info.json as a document, against a fresh whole-track reference build (9 min) and
against release/coyoteridge-v6; the fresh build equals the release on all four sha256s. C# build 50-55 s on 16 threads (terrain 19 s, assemble
14 s), process peak 2.21 GB (.NET 8; managed heap at the progress reports at most 1.26 GB). A second run reusing the staged stages gives the
same files (28.7 s; its process peak 2.71 GB is above the fresh run's, to look at with the Mono measure in M10). The pieces first (local harnesses):
- `nat_m7 coyoteridge --parts dirtlook` (`ref_nat_m7.py` now also dumps the ground colour's checkpoints when the final has it): the three lstsq
  calls (A 3 x 1, b, x) bit for bit, `UxLstsq` also on the reference's own A / b; the 12 `_gain_for_mean` calls (x.mean, target, scale) bit for
  bit; the four tinted layers (float64), their uint8 forms and their textures (`tex_bc`, straight alpha) byte for byte; DetailMask / ChromLum /
  TopDown (maps_md5) and the dirt-look record with its `ground_colour` block as a document.
- `nat_m8 coyoteridge --parts partlook` on the tinted base layer (float64, as the builder hands `dl['layers'][0]` on): the record, 283 of 283 assets
  byte for byte, the re-pointed MaterialLists. `nat_m8 --parts probe` adds `lstsqprobe.py`: 134 random one-unknown problems shaped like the
  ground colour's, all bit for bit (section 4.8).
What changed: `UxDirtLook.GroundColour` (ground_regions + ground_colour: regions, targets, group shares, the hue-only groups, the per-channel
least squares through `UxLstsq`, the bisection scales, the ChromLum alpha loop; the composites in 128-row bands, no full-size albedo grid);
`NatLook(..., keepTrack)` keeps the track mask and signed distance for it (the same as ground_regions'); `UxLstsq` (in `UxSkyEnv.cs`, beside the
OpenBLAS kernel models it reuses); `UxImaging.ReadNpyUint8` (footprint.npy without a float copy); the builder runs it in `DirtLookMaps` when
`--ground-colour untamed` (record `rollout.dirt_look.ground_colour`, the maps_md5 after it, so the backdrop, the far tint and the part look see the
new TopDown), collects after it, writes the four tinted layers in `TerrainReplacements` (stock size / format, `terrain_textures` records) and
hands layer 0 to `UxPartLook.Apply(..., tinted)`; `Validate` accepts `--ground-colour untamed` (still `--ground-detail bedford` only) and
`PORTED_NATIONALS` holds Copper Valley. A first run peaked at 3.09 GB: the ChromLum loop allocated a 3-byte array per texel per composite (20M
arrays); fixed (per-thread buffer) and the grids collected after the ground colour. Not ported (M11): `--ground-detail untamed` and lstsq with
more than one unknown (Del Sol). Re-run afterwards: nat_build on the ten finals of M7 / M8 against the same fresh references, nat_m2, nat_m3
(all 12), nat_m5, nat_m6, nat_m7 (Sutherlin, water 7, forest 2, groove 6, Copper Valley), nat_m8 (11 levels; its 3 skips are Del Sol's blend
and the two Bedford-species finals) pass, and the stadium check passes with expected.txt unchanged.
Review (M9): `GroundColour` declared a local function, `RegionTable`, that nothing called. It was the build's only warning (CS8321), so it is
removed; the record builds `region_k` / `lum_cap` inline. The harnesses now build with no warnings. Output unchanged: nat_build passes on all 11
matching finals (Copper Valley and the ten of M7 / M8, one process each, against the same fresh references), nat_m2, nat_m3 (all 12), nat_m5,
nat_m6 and nat_m7 (Sutherlin, water 7, forest 2, groove 6, Copper Valley dirtlook) pass, nat_m8 passes on Copper Valley's probe and part look,
nat_m8 on 11 levels has the same 3 skips, and the stadium check (fresh scratch) passes with expected.txt unchanged.

**M10. Importer, UI and tests.** Section 7 importer work.
*Done when:*
- The 11 non-Del Sol tracks have rows in expected.txt (track + work).
- The importer lists, checks and imports all 12 rows (Del Sol builds as v6 once M11 lands).
- The UI shows them as NATIONAL.
- An in-game check of one 2,048 and one 4,096 track has been done.

*Done (M10, all but the in-game check).* The importer lists, checks and imports the 11 finals besides Del Sol, and the UI shows them as
NATIONAL. Decisions taken (open questions 3, 4, 9, 10): a DLC level the library lacks blocks exactly the tracks that need it, with the
level and those tracks named, and the others stay importable (no fallback); Sutherlin ships as v7; Del Sol is not offered yet (no
`KnownTracks` row, the scan lists `DelSol_World` as not supported; `UxCommon`, `UxTrackOptions.Table` and the importer's code paths
stay ready for it); the B lines are rows of their own, chosen freely.
- **`UntamedImporter.cs`.** `UntamedKnown` has the race line's file name (`tdf`, `TdfName`; `-nat1` for a B line), `Kind` "National" and
  `National`. `KnownTracks` holds the 11 national rows that `tools/formats/untamed_disc.py --csharp` prints (its table gained the 10
  worlds, the B lines and an explicit race-line column; the stadium rows gained that column too). Identity is the short name everywhere:
  `TrackCount` (was `StadiumCount`: distinct shorts, 29), `IsKnown`, `Order`, `SameTrack` (was `SameLevel`), `Installed`, and the scan,
  which checks each track of a level (Crawley_Creek_WORLD gives crawley and crawleyb) with its own disc revisions. Unsupported `*_WORLD`
  levels are listed like the stadiums (DelSol_World).
- **`UntamedImporter.Import.cs`.** `SlotStemOf` gives `Beta_Nat_Track_Slot_1`; `CheckTrack(..., national)` wants token `nat` and `kind =
  national`; `ImportTrack` resolves the level by short name (`UxCommon.Level(k.shortName)`) and refuses a short chosen twice; the
  other disc levels a build reads (`OtherDiscLevels`: a stadium's still level by its mode as before, none for a national (not made
  data-driven from `UxScreens`: Lincoln has no screen row and the import test pins its Fairview refusal), plus
  `UxTrackOptions.RequiredDiscLevels`) are
  found on the same disc folder and verified (`VerifySource`) before the build, with the "choose the whole disc" refusal; the manifest's
  `library.base` is `o.baseLevel` for a national (NAT_Bedford), SX_FortDodge otherwise; `TestedBuild` has the 11 rows and
  `TestedNatLevelSha256` (25c6163e..., the same `.level` for all 11), chosen by `TestedSha256(short, "level")`. The library check is per
  track: `CheckLibrary` (common problem + short -> problem) over `StockLevels` (every track) and `OwnLevels(k)` (EnduroCross water,
  freestyle wrap; a national's from its options: `--ec-water nat` FR_Alpine + SX_DLC01_FreightYard, `--material-map` / `--glass-map`
  NAT_Stillwater, the sponsor-wrap levels by disc, `--forest-species stock` the levels of `UxForest.StockSpeciesLevels(lv)`: each stock
  type's forest level and the pinned sources of its stock-lib-trees assets, atlases and borrowed collision); a blocked track's message
  names every such level it lacks, each with the tracks that need it; `LibraryProblem` is its first problem. `Outdated` asks
  `SameTrackFiles`: a stadium or arena imported by `UxBuildTrack/4` is not outdated (/5 writes it the same seven files), a national
  needs /5. Sizes re-measured on the C# output: `EstimatedBytes` of a national from a per-track table (`NationalMb`: the seven
  files are 63 - 124 MB, rounded up to 5 MB plus 5 MB), `StagingBytes` 320 -> 450 MB (a national's work store + track at most 403 MB:
  Pine Lakes 293 + 110, Copper Valley 279 + 124), `WorkPathBudget` 96 unchanged (the longest work path is still a stadium's, 62
  characters; a national's at most 61).
- **`OpenShell.UntamedImport.cs`.** `_untamedChosen` holds short names; the per-mode library problems are per-track problems
  (`_untamedTrackProblem` from `CheckLibrary`); `UntamedKindLabel` gives NATIONAL; the texts count 29 tracks (11 nationals) and give
  "about 30 - 125 MB each: a stadium or arena about 30 - 60 MB, a national about 60 - 125 MB" (measured 28.7 - 59.4 and 63.0 - 123.6 MB);
  the NOT SUPPORTED YET line names a level as the track (`UntamedImporter.UnsupportedName`: DelSol_World -> "Del Sol"); the title is
  UNTAMED TRACKS.
- **Found on the way.** (1) NAT_DLC05_Dalton gates 7 tracks, not the 5 of section 1: Copper Valley's and Kittery Point's white oaks
  (`WhiteOak_Wntr_MedAvg`, `TRX_LY_WhiteOak`) take `WhiteOak_Wntr_MedAvg_Br.material`, `WhiteOakBark_Normal.texture` and
  `Nat_ST_B_WhiteOakBark.texture`, which the stock-lib-trees pins to Dalton's copy (an import of each read NAT_DLC05_Dalton, recorded by
  the test's probe library). With SX_DLC01_FreightYard (10 tracks: 2 EnduroCross + 8 nationals) that leaves no national importable
  without both DLC levels. Reading those three assets from NAT_Stillwater / TRX_Lynchburg when their bytes are the pinned md5 would free
  Copper Valley and Kittery Point from Dalton; not done (a converter change). (2) `UxLstsq` called `Math.CopySign`, which .NET Standard
  2.1 (Unity's profile) lacks: Unity's compile of the game assembly failed on it. It is now a bit copy of the sign (the same value).
- **`UxBuildTrack.PORT` is `UxBuildTrack/5`.** Only the stadium records that carry the string changed: `work/build_info.json` (`port`)
  and `work/build_stages.json` (`identity`) of each of the 18, 36 rows; replacing `/5` by `/4` in the new files gives the old hashes
  exactly, and every track file (7 per track, 126 rows) and every other work file is unchanged.
- **expected.txt.** 6,932 national rows added (77 track + 6,855 work, `--write-expected` on a fresh scratch) and the 36 PORT rows
  changed; nothing removed (20,275 hashes). `check/Program.cs` builds the 18, then the 11 nationals of `PORTED_NATIONALS` in the
  importer's order, keyed by `LevelKey`, work store `WorkName`.
- **Measured** (one track per process, 16 threads, the import as the client runs it, `UntamedImporter.Import` from the disc image and the
  client's game files; Mono = Unity's EmbedRuntime `mono-2.0-bdwgc.dll` on the unityjit profile in a 64-bit host, peak = the process's
  peak working set):

| Track | .NET 8 | Unity Mono |
|---|---|---|
| Crawley Creek (2,048) | 31.8 s, peak 1.85 GB (managed heap at the progress steps at most 1.38 GB) | 51.4 s, peak 2.04 GB (commit 2.09 GB; Boehm keeps it: 2.04 GB after the import) |
| Pine Lakes (4,096) | 41.3 s, peak 2.28 GB (managed heap at most 1.26 GB) | 70.9 s, peak 2.70 GB (commit 2.71 GB, all kept after the import) |

  On Mono the 4,096 terrain stage takes 24 s (14 s on .NET) and the assembly 13 s; the import's other steps scale alike (about 1.6 -
  1.8x). The in-game import of a 4,096 national therefore needs about 2.7 GB of process memory on top of the client's own, which Boehm
  does not return until the game quits.
- **Tests** (all from the disc image and the client's game files): `check/run.sh all` PASS on a fresh scratch against the merged list;
  `determinism` (two runs and a one-thread run, track folder and work store) and `cancel` (after 0 / 1.5 / 5 / 9 s: the exception 0.0 / 0.0 / 2.2 / 0.0 s later) on Pine Lakes PASS; `variants` PASS; the import test `quick` PASS (169 checks: the stadium checks as before
  plus the nationals part: 29 tracks scanned, a track chosen twice refused, both DLC levels hidden one at a time and together (exactly
  the 10 / 7 / 13 tracks blocked, by name), Crawley Creek A and B imported together into Untamed/crawley and Untamed/crawleyb (both
  National: Beta_Nat slot, `kind = national`, the tested build, base NAT_Bedford, their own race line in the manifest), Pine Lakes
  imported as the tested build, every stock level each import read named by the library check for it, and a disc folder with Crawley
  Creek but without Sutherlin Valley refused before the build); the import test `all` PASS (29 of 29 imported in 545 s, all the tested build and within their estimate, at most 403 MB staged, every stock
  file read named by the library check); the scan test PASS (29 of 29 on the image, the folder and both; a
  hand-installed `crawleyb-v5` is Crawley Creek B's, not Crawley Creek's; Del Sol listed as not supported; the table = untamed_disc.py);
  `nat_build` PASS on Sutherlin, Pine Lakes and Crawley Creek B against the same fresh references as M9; the game assembly compiles with
  Unity 6000.6.1f1's compiler against its .NET Standard 2.1 references (`OpenShell.UntamedImport.cs` included).
- **Still open.** The in-game check of one 2,048 and one 4,096 national (frame rate, load time, far edges, the client's 64 MB resource
  cap against the 85.3 MB DISP of a 4,096 track: `RfxData.cs`, `Bxml.cs`); Del Sol (M11).

Review (M10): ten findings, all fixed (none rejected).
(1) `Outdated` compared the manifest's converter with `PORT` exactly. So after the bump, a stadium imported by /4 from a library that was not
the tested one counted as outdated and was chosen for a re-import that writes the same files. It now asks `SameTrackFiles` (/4 and /5 are
the same for a stadium or arena, a national needs /5). The import test checks Norton as /5, /4 and /3 from another library (not, not,
outdated), /3 with the tested files (not outdated) and Crawley Creek as /4 (outdated).
(2) `all` checked the library reads only over the union of the 29 tracks. Each track is now imported in an import of its own with its own
probe library (`UxStock`'s cache lives for one import, so in one import of all, a level read for an earlier track is not read again). Each
read is checked against that track's own `CheckLibrary` (760 track and file pairs).
(3) The test header said Dalton blocks 5 tracks; it now says 7.
(4) No national went through `Import` cancelled. Pine Lakes is now re-imported and cancelled 6 s into its terrain stage and 2 s into its
assembly ("Sky and light"). Both end Cancelled 0.0 / 0.2 s later, the tracks folder as it was, no staging folder (the work store with it).
(5) A blank line split the test table in `UNTAMED_TRACKS.md`; removed.
(6) The README again says the importer is written but not yet tested in the game.
(7) The UI's sizes were above the smallest measured; they now read "about 30 - 125 MB each: a stadium or arena about 30 - 60 MB, a
national about 60 - 125 MB".
(8) Without both DLC levels, a track's message named only its first missing level. It now names every missing level, each with the tracks
that need it ("... and no NAT_DLC05_Dalton (...), which ... need. The other tracks can be imported without them."); tested on Crawley
Creek, Fairview and Split Oak.
(9) The intro of `UNTAMED_TRACKS.md` now names `Beta_Nat_Track_Slot_1`.
(10) NOT SUPPORTED YET showed "DelSol"; `UntamedImporter.UnsupportedName` now gives "Del Sol" (tested).
Converter output unchanged (only a comment at `PORT`); expected.txt unchanged. Re-run: `check all` PASS (118 checks, fresh scratch, 541 s),
`variants` PASS (25), the import test `quick` PASS (183 checks, 200 s) and `all` PASS (38 checks, 569 s; 29 imports in 566 s, peak
working set 2.5 GB), the scan test PASS, `nat_build` PASS on Pine Lakes and Crawley Creek B (the M9 fresh references), and the game
assembly compiles with Unity's compiler (0 errors).

**M11. Del Sol (last).**
- `--ground-detail untamed`, `--part-look hf-blend` (`WeightField`, `RockBlendTextures`, `BuildBlend`, `PartRockBlend`).
  Re-diff `ux_partlook` and the builder's `part_look` first.
- *Done when:* delsol-v6 matches; then add Del Sol to expected.txt.
- Then, only when the reference declares a final Del Sol: `UxHfUnder` behind `--hf-under-parts`. Re-baseline Del Sol.

*Done (M11).* The reference declared its final Del Sol: delsol-v8 (DESIGN 24.63 - 24.65; `v8.args` = delsol-v6's options + `--hf-under-parts
client`), and Del Sol ships as delsol-v8. Del Sol builds end to end from the disc and the Reflex library and matches as in M7 - M9
(`nat_build`): `.dx9.level` byte for byte (25c6163e...), the flag-patched `.dx9.scene` byte for byte (664,265 bytes), the database as a document
apart from the Heap / Package offsets, the package by decoded resources (1,737 of 1,737, same order, 143.4 MB logical; 1,737 also through the
client's reader), mod.ini, the 115 switches and build_info.json as a document, against a fresh whole-track reference build (6 min) and
release/delsol-v8; the fresh build equals the release on all four sha256s. C# build 41 s on 16 threads (hf under parts 10 s, assemble 9 s),
process peak 2.26 GB (.NET 8). The ux_partlook and builder part_look the hf port mirrors were the same as the current reference's (only
part_rock_blend / _build_blend and the hf_under_parts additions of 18:36 are new), so no hf change. The pieces first, each against fresh
reference outputs (the M3 / M5 / M6 reference stage outputs of the earlier sessions still hold: only ux_build_track.py's hf_under_parts
additions and ux_hfunder.py changed after them):
- **lstsq, two and three unknowns.** `UxLstsq` (in `UxSkyEnv.cs`) is now dgelsd's path 1a for any n up to smlsiz (25) with m >= int(1.6 n):
  dgeqr2 / dorm2r (dlarfg, dlarf1f), dgebd2 on the n x n R (its left reflectors are the identity there; right ones through dlarf1f 'Right':
  dgemv 'N' row tail, daxpy, dger), dormbr Q, dlalsd's n <= smlsiz branch (dlanst / dlascl scaling, dlasdq = dbdsqr with VT: dlasv2 for a 2 x 2
  block, otherwise the implicit zero-shift / shifted QR sweeps with dlartg (LAPACK 3.10's la_xlartg), dlas2, dlasr; dbdsqr's descending sort
  then dlasdq's ascending one, each kept row of b scaled by 1 / d_i through dlascl, dgemm('T') as an fma chain over k (not OpenBLAS's small
  kernel: its TN permit refuses K < 32; no GEMM_GEMV_FORWARD on x86_64), the 1 / orgnrm unscale), dormbr P = dorml2 in reverse. drot (strided)
  is gcc's contraction of the kernel's C: x' = fma(c, x, s y), y' = fma(c, y, -(s x)); the netlib Fortran itself is not contracted. Sources
  read: netlib LAPACK 3.12.1 as OpenBLAS 0.3.34 bundles it, and OpenBLAS 0.3.34's kernel/x86_64 + interface. Bit for bit with numpy on
  `lstsqprobe.py`'s 2,000 problems (now 134 with one unknown, 1,133 with two: Del Sol-like region rows + regularisation rows and random
  m x 2, 733 with three: the bump plane's affine uv fits on 4 - 16 vertices and random m x 3) and on the converter's 5 calls (Del Sol's three 4 x 2 ground-colour
  solves, the bump plane's two 4 x 3 fits). Refused, with a message: m < mnthr (the no-QR path), dgemv 'T' over 4 or more rows on 4 or more
  columns (the AVX2 4 x 4 kernel: five or more unknowns; two or three columns go through dgemv_kernel_4x2 + 4x1, modelled), dgemv 'N' over 4 or more rows, a strided dnrm2
  of more than one value, dlascl's multi-step and dlarfg's / dgelsd's rescaling.
- **`--ground-detail untamed`** (`UxDirtLook.UntamedDetail` + `GroundColour(..., disc)`): layer B = the Untamed off-track material's grey
  detail texture (the most common material id in the off-track region on the client grid, its first texture not matching
  GROUND_DETAIL_SKIP or the material's own name, grey and >= 256 px: DS_NtD01 on Del Sol), read from the disc, PIL LANCZOS RGBA to B's size,
  alpha 1; record `layer_b_source`. `nat_m7 delsol --parts dirtlook`: the three lstsq calls (A, b, x), the 12 _gain_for_mean calls, the four
  tinted layers (float64, a8, texture), DetailMask / ChromLum / TopDown (maps_md5) and the record, all bit for bit. The other nat_m7 parts on
  Del Sol (natground, zones, water, backdrop, fartint) pass too; its stock species pass as nat_m8 `species`.
- **`--part-look hf-blend`** (`UxPartLook.BuildBlend`, `WeightField`, `RockBlendTextures`, `PartRockBlend`): `nat_m8 delsol --parts partlook`:
  weight_field on the reference's own 17,305 rock triangles, before and after the Gaussian (sigma 0.7, `UxImaging.GaussianFilter(...,
  constant: true)`, zero borders), bit for bit; the record, all 122 assets byte for byte, the asset order and the re-pointed MaterialLists.
  Found: the weights' einsum ('mk,tk', both operands contiguous) is numpy's SIMD sum-of-products, a 4-lane fma accumulator folded
  (0 + 2) + (1 + 3), so (L0 W0 + L2 W2) + L1 W1; the points' einsum ('mk,tkj', a strided k) is (L0 P0 + L1 P1) + L2 P2.
- **`--hf-under-parts client`** (new `UxHfUnder.cs` = ux_hfunder; `UxBuildTrack.HfUnderParts` / `BumpDraws` = the builder's hf_under_parts,
  hf_under_parts_client and bump_draws; `UxTerrainStage.OpenTrnColView` / `RasterCovered` expose the stage's trncol view and raster):
  `nat_m8 delsol --parts hfunder`: the bump draw (NAT_BE_A_BaseBumps/0, HFB_4tex_vertalpha, 4 vertices: world vertices, triangles, uv0), the
  two lstsq fits, the RT_Bump lift grid (each bump texture's blue through scipy's uniform_filter1d, mode wrap, its running sum modelled), the
  'on' and 'client' under_parts grids and records, the final DISP heightfield and the record, all bit for bit (13 s). Only what delsol-v8
  reaches is ported: the 'exact' HFB_4tex lift (the reference's conservative maximum for another bump program or a non-affine uv is refused);
  `--hf-under-parts on` alone (delsol-v7, no final) is refused by `Validate`, though its code runs as the first half of `client`. Memory: a
  first whole build peaked at 3.20 GB (growing sample lists, a per-call deficit array): the samples now go into exact-size arrays (a counting
  pass), the hash index into one CSR, about 30 bytes per visible sample stay (cell, offsets, target; Del Sol 4.9 M samples), and the builder
  collects between the 'on' and 'client' runs: 2.26 GB.
`Validate` accepts `--part-look hf-blend`, `--hf-under-parts client` and `--ground-detail untamed` (which needs `--ground-colour untamed`) and
`PORTED_NATIONALS` holds all 12; the Del Sol row of `UxTrackOptions.Table` is delsol-v8's. **expected.txt:** 835 Del Sol rows added (7 track
+ 828 work, `--write-expected` on a fresh scratch, merged), nothing else changed (the 20,275 rows before it byte for byte; a copy of the list
before is kept in the session's scratch). `check all` PASS (122 checks, 629 s) with it. **Importer:** the Del Sol row of `KnownTracks`
(`tools/formats/untamed_disc.py --csharp`, Del Sol added to its table; nothing is listed as not supported on the supported disc now), its
`TestedBuild` row (the check's track hashes), `NationalMb` 75 (the seven files 66.7 MB), 30 tracks / 12 nationals in the texts and the UI.
Its library needs follow from its options as for the others: NAT_Stillwater (glass), NAT_BedfordB and NAT_Concord (sponsor wraps), FR_Gibson,
PX_Laguna and TRX_Verde (stock trees): **Del Sol needs neither DLC level**, so it is the one national a library without SX_DLC01_FreightYard and
NAT_DLC05_Dalton can import. Its work store is 191 MB (+ 67 MB track: within `StagingBytes`).
**Measured** (one Del Sol import per process through `UntamedImporter.Import`, from the disc image and the client's game files, 16 threads):
.NET 8 43.3 s, process peak 2.27 GB (managed heap at the progress steps at most 1.08 GB); Unity Mono (the M10 host) 72.4 s, peak working set
2.77 GB (commit 2.81 GB; the managed heap at the steps at most 1.2 - 1.7 GB), Boehm keeping it, as M10 found: above Pine Lakes' 2.70 GB.
On Mono the heightfield under the rock takes 17 s (10 s on .NET) and the assets step 25 s.
**Tests:** nat_build delsol PASS (above); nat_m7 delsol dirtlook PASS; nat_m8 delsol partlook / hfunder / species / probe PASS; `check all` PASS;
the scan test PASS (30 of 30 on the image, the folder and both; Del Sol ready; nothing listed as not supported; the table = untamed_disc.py);
the import test `quick` PASS (420 checks with the Alive soundtrack: the above, Del Sol imported as the tested build with every stock level its
import read named by the library check, without both DLC levels 17 tracks importable, Del Sol the one national among them); the game
assemblies compile with Unity's compiler (0 errors, no new warning).
**The other nationals.** The reference (DESIGN 24.65, `v8/scan-nationals.txt`) says every national with terrain parts (all but Sutherlin)
should take `--hf-under-parts client` in its next build (the client's RT_Bump lift covers 8.5 - 94 % of their visible part surface near the
rider); not rebuilt there, so their finals here are unchanged. When they are: their table rows gain the switch, the bump-lift kernels already
ported apply as long as their bump draw is the same NAT_Bedford plane (4 vertices), and their expected.txt / TestedBuild rows change.

**M12. Del Sol: the bump eraser (`--hf-under-parts erase`) and the teeth scan (2026-11-17).** From here the C# importer is the source of
truth for Del Sol: its build intentionally differs from the reference's delsol-v8 (the other 29 tracks still match their references).
- **Why.** The user's video of delsol-v8 in the client shows teeth of terrain over the rock in the turn about 300 ft past the finish line.
  The client draws the heightfield as a Unity Terrain lifted by the RT_Bump displacement (`ReflexTerrainInput.hlsl` `RfxRTBumpDisplace`:
  y += fade x RT.b, fade 1 near the rider, 0 at the slices' far edge; the vertex fetch reads the mip whose texel spans two height cells), and RT_Bump is
  the level's HFBumpModelRSData meshes (`ReflexRTBump.cs`, `ReflexRTBump.shader`: alpha blended over the clear colour (0.5, 1, 0)). `client`
  lowered the heightfield by that lift but pinned the race corridor at its `on` heights, so near the track the lift still pushed the
  terrain over the rock. The teeth scan below (on the installed delsol-v8): 2,145.6 ft2 of visible rock covered by more than 0.05 ft in 31
  clusters, 652.3 ft2 of it in the race corridor; the lift adds 1,923.8 of the 2,145.6 ft2. The largest: 730.5 ft2 at x 414.6, z -313.1
  (63 % corridor), 454.4 ft2 at x -4.2, z 152.1 (41 % corridor: the video spot, the turn after the finish), 136.8 ft2 at x -84.8, z 804.3.
- **The client (no change).** `ReflexScenery` stage 1 takes every HFBumpModelRSData entity with a ModelAsset and a Matrix into
  `bumpEntities`, ordered by SortBias, then scene order; `BuildBumpModels` makes one draw per surface group with the mesh's vertex colours
  (white when a surface has none) and a `Hidden/Reflex/RTBump` material whose pass is the material's pixel program, every texture slot bound
  by its sampler name; `ReflexRTBump` draws them in that order into the three slices and the world-locked near target, before the tyre
  tracks (a multiply: 0 stays 0). So one more entity in the track's Base scene, with a larger SortBias, is drawn after the base bumps.
  The program: the base bump material's own HFB_4tex_vertalpha; with every texture the same constant c the lerp chain returns c exactly
  (lerp(c, c, t) = c), alpha = c.a x the vertex alpha. A8R8G8B8 is read by `ReflexLevelTextures` (BGRA32, linear: the bytes as they are).
- **The converter.** `--hf-under-parts erase` (new value; `off` / `on` / `client` unchanged; Del Sol's `UxTrackOptions.Table` row switches
  from `client` to `erase`). `UxBuildTrack.HfUnderParts` runs the `on` solution only (the ridable heightfield is `on`'s: no client
  lowering, no pin), then `UxHfEraser` (in `UxHfUnder.cs`):
  - core: the corners of every heightfield cell holding a visible part sample less than reach = the largest base lift + MARGIN_FT above
    the drawn `on` terrain (both diagonals); Del Sol: lift max 0.498 ft, reach 0.598 ft, 3,430,773 part samples -> 94,048 core samples;
  - erased: the core dilated by PAD = 4 samples (square). Why 4: the vertex fetch is trilinear between the level whose texel spans 1 - 2 ft
    and the next (2 - 4 ft), each bilinear (+-1.5 texels). Simulated over random texel phase, rotation and level fraction, the worst share
    of an outside lift reaching a vertex whose eraser edge is 1 .. 7 ft away is 0.75, 0.28, 0.075, 0.015, 0.002, 0.0003, 0; with the
    squares grown 0.5 ft a core vertex's edge is >= 5 ft away: <= 0.2 % of 0.5 ft. (Farther from the rider the RT texels grow but stay
    under two cells out to the far edge, so the fetch level never clamps at 0.) Del Sol: 140,057 samples erased;
  - mesh: each erased sample's 1 ft square grown by GROW_FT 0.5 (neighbouring quads overlap: no rasterisation crack at a T junction;
    overlap is harmless with alpha 1), rectangles of equal row runs, per 1,024-sample block one model `UXH_<short>_Eraser_<i>` with its
    origin at the block's centre (every corner a multiple of 0.5 ft within +-520.5: exact in float16; checked), groups through
    `UxTerrainStage.SplitGroup` (the group limits), at most 24 per model; a rectangle on the grid's edge goes EDGE_FT 8 ft past it
    (the scan treats the outside as its edge sample continued). Del Sol: 1,984 rectangles, 7,936 vertices, 3,968 triangles, 4 models of
    one group each, 374,448 surface bytes;
  - material `UXH_<short>_Eraser` = the base bump material (NAT_BE_A_BaseBumps, HFB_4tex_vertalpha) with its five texture names
    (strings, each exactly once) re-pointed to the texture `UXH_<short>_Eraser`: A8R8G8B8 8 x 8 (128, 255, 0, 255), exactly the clear
    colour (DXT1 would give red 132: 565);
  - entities: copies of the base bump entity (the one with the largest SortBias), ids 18,000,010 + i, SortBias that + 1 (Del Sol 1.0),
    identity rotation at the block origin (the base bump's y), vertex colour 0xFFFFFFFF, added after the converted Base entities;
  - order: the eraser adds assets and entities, so in erase mode the DISP (`DispHeights`: the stage hf, --hf-gate-pad, the
    heightfield under the rock) is made at the start of `CollectAssets` (before its references are collected) instead of in
    `TerrainReplacements`; every other mode keeps the old order (same files, same log).
  - record `assembly.hf_under_parts`: mode `erase`, the `on` record, `bump_lift`, `eraser` (reach, core, pad, erased), `eraser_assets`
    (rectangles, vertices, models), and three teeth scans: `teeth_without_eraser` (`on` + the full lift), `teeth` (with the eraser),
    `teeth_heightfield_alone` (no lift).
- **The teeth scan** (`UxHfEraser.Scan`, `EffectiveLift`; run by `tests/untamed_convert/check` part `teeth` after each national's build
  in `all`, or alone on the builds in a scratch folder): the drawn terrain = the built DISP (from the package) + the effective lift (the
  base bump models through `UxHfUnder.BumpLift` at fade 1, the eraser models (ModelAsset `UXH_*`) apart: a sample whose whole 1 ft square
  they cover is erased, and an erased vertex k samples inside gets LEAK[k] x the largest base lift within 8 samples, LEAK the simulated
  shares above rounded up: 1, 1, 0.8, 0.3, 0.08, 0.015, 0.003, 0.0005, 0 from 8) against every visible part sample (`UxHfUnder.Prepare` on the work
  store), both diagonals; covered = more than 0.05 ft under the drawn terrain, area 0.35^2 / 2 ft2 per sample; clusters on a 4 ft grid
  (one cross dilation, 4-connected), each with its depth, share in the race corridor (the tdf's `CorridorMask`), share of kept-ground
  cells and of cells `--hf-under-parts` did not lower, and the sheet (depth / the drawn triangle's slope: how far the terrain stands in
  front of the rock). On the installed delsol-v8 it gives the reference scan's numbers (2,145.6 ft2, 31 clusters, the same largest ones).
  Report only, except Del Sol (`TeethFixed`): an eraser is drawn, the lift adds <= 5 ft2, <= 2 ft2 covered in the race corridor, <= 250 ft2 in all.
- **Del Sol with the eraser:** 216.9 ft2 covered (3,541 samples) in 11 clusters, 1.1 ft2 in the race corridor; the lift adds 1.0 ft2: the
  heightfield alone (no lift) covers 215.8 ft2 (1.0 in the corridor). The video spot (x -4.2, z 152.1) and the 730 ft2 band at (414.6,
  -313.1) have no covered sample left. Without the eraser the same `on` heightfield would be covered over 79,167 ft2 (the lift alone).
- **The residual: the deep clusters (7 - 23 ft deep) are the `on` heightfield's own, not the lift.** The scan's three views say so: with
  and without any lift the same 11 clusters (215.8 vs 216.9 ft2), in delsol-v8 too (221.8 ft2 with no lift). The dev dump of the worst
  ones (trncol, stage / `on` heights, kept-ground samples): at x -69.1, z -71.2 (22.6 ft deep) kept DS_Base ground reaches the edge of an
  undercut DS_Rock01 cliff (lip at 52.9 ft, the face down to 22 ft under it, normals ny -0.2); at x 100.7, z -154.8 (11.2 ft) the kept
  ground ends at z -154.3 and the rock face drops 13 ft at z -154.57, 0.27 ft away; at x 54.7, z -138.0 and x 123.2, z 104.4 the same.
  The kept-ground bound (V7.1: the heightfield within 0.45 ft under kept up-facing trncol) holds the lip corner up, and a 1 ft cell cannot
  drop 13 - 30 ft in 0.3 ft: its triangle stands in front of the face. They are thin: the sheet is at most 0.47 ft in front of the
  rock in every residual cluster (p90 0.15 - 0.32 ft), 7 - 38 ft2 each, all outside the race corridor, 44 - 140 ft from the race line;
  the corridor's 1.0 ft2 is 17 samples at most 0.14 ft deep at x 401, z -369 (a rock sliver in kept ground). Not changed: letting the
  ground bound yield would lower ridable lip ground (V7.1 above 0.45 ft) and open a notch behind the single-sided rock lip that shows
  through it; none of it is the RT_Bump lift, so the eraser cannot help there.
- **Files** (Del Sol): `.dx9.database`, `.dx9.package` (1,747 resources: + 4 surfaces, 4 models, 1 material, 1 texture), `.dx9.scene`,
  `sha256.txt` and `build_info.json` change; the `.dx9.level`, mod.ini, preview.png and the 827 other work-store files do not. expected.txt:
  those five Del Sol rows; `UntamedImporter.TestedBuild` delsol row. The other 29 tracks' rows are unchanged (`check all` PASS).
- **Test install.** Del Sol built by this code installed by hand as `Mods/Tracks/Untamed/delsol-eraser` (mod.ini name "Del Sol Eraser Test
  (Untamed)", kind national) next to delsol-v8 (unchanged), to ride both in the editor.
- **Tests:** `check all` PASS (123 checks, 757 s; the 18 stadiums and arenas and the 11 other nationals byte for byte); the import test
  `quick` 331 checks, 0 failed (Del Sol imported as the tested build, 33.6 s; the Alive soundtrack part skipped: no Alive image given);
  the scan test PASS (the table = untamed_disc.py); the game assemblies compile with Unity's compiler (0 errors, no new warning).
  **In game** (the user, delsol-eraser in the editor): the teeth are gone.
- **The other nationals** keep their finals; the `teeth` part reports them (`check all`, 2026-11-17: covered ft2 / of it in the race
  corridor / deepest ft / clusters): Sutherlin no parts; Clearwater 248,596.5 / 694.3 / 32.0 / 9; Coyote Ridge 69,023.1 / 0.3 / 27.9 / 99;
  Crawley Creek and Crawley Creek B 5,711.9 / 3,360.6 / 19.5 / 13; Greenfield 5,647.1 / 649.4 / 1.5 / 19; Kittery Point 120,989.5 /
  47,290.0 / 118.4 / 30; Lakewood 4,673.4 / 6.2 / 6.7 / 8; Pine Lakes 97,367.4 / 5,380.4 / 103.9 / 58; Split Oak 6,864.3 / 68.0 / 1.8 / 29,
  Split Oak B 6,864.3 / 33.9 / 1.8 / 29. Those with deep clusters have no `--hf-under-parts` at all (the stage heightfield over the rock,
  DESIGN 24.64's scan): they need `on` first, then the eraser. Each can take `erase` once its eraser is checked in game
  on Del Sol: the eraser is generic (any level with terrain parts and an HFB_4tex* / HFB_1tex_vertalpha base bump model).
- **Open / not modelled.** The RT_Bump slices meet 16 and 64 units past the near edge: a vertex there fetches a mip texel that straddles
  two slices of different scales, so for a band a few feet wide the blur reaches farther than the 8 samples modelled (a client property,
  not changed). Rider ruts (rxcore deformation) are drawn as tyre tracks multiplied into RT_Bump: 0 stays 0 inside the eraser. The eraser
  also removes the bump shading (H = R + 2B) and the rut tint inside its region (up to 4 ft past the rock): the ground there is flat-shaded.

**M13. The eraser on the other 10 nationals with terrain parts (2026-11-17).** After the user rode delsol-eraser (teeth gone), every
national with terrain parts takes `--hf-under-parts erase`: Clearwater, Copper Valley (coyoteridge), Crawley Creek A and B, Greenfield,
Kittery Point, Lakewood, Pine Lakes, Split Oak A and B (Sutherlin has no parts: unchanged). Their `UxTrackOptions.Table` rows gain the
switch (comment `+ --hf-under-parts erase`); none had `on` or `client` before, so their ridable heightfield is now the `on` solution.
- **Code.** No new mechanism: the M12 eraser is generic. For the 4,096 grids the scan and `EffectiveLift` got leaner (no lift copy for the
  heightfield alone, byte distances, float row maxima rounded up), and the erase record gains `ridable_vs_stage` (the race corridor and the
  kept-trncol footprint outside it: samples lowered, by > 0.1 ft, max). The check's `teeth` gate now covers every national with parts
  (`TeethLimits`: per track the corridor and total residual, measured + ~15 %; the lift may add at most 10 ft2).
- **Teeth** (covered ft2 / in the race corridor / clusters; the installed finals without any `--hf-under-parts` -> `on` + the full lift
  -> `on` + the eraser; the lift's own share after the eraser):

  | track | finals (M12 report) | `on`, no eraser | `on` + eraser | lift adds |
  |---|---|---|---|---|
  | Clearwater | 248,596.5 / 694.3 / 9 | 15,543.2 / 202.9 / 6 | 411.2 / 10.2 / 21 | 1.3 |
  | Copper Valley (4,096) | 69,023.1 / 0.3 / 99 | 12,565.5 / 0.0 / 14 | 209.9 / 0.0 / 8 | 0.2 |
  | Crawley Creek (A and B) | 5,711.9 / 3,360.6 / 13 | 1,870.3 / 437.0 / 7 | 185.3 / 151.3 / 7 | 0.6 |
  | Greenfield | 5,647.1 / 649.4 / 19 | 2,414.4 / 127.2 / 14 | 76.1 / 33.3 / 4 | 0.2 |
  | Kittery Point | 120,989.5 / 47,290.0 / 30 | 46,677.3 / 16,806.2 / 26 | 931.1 / 331.7 / 11 | 4.5 |
  | Lakewood | 4,673.4 / 6.2 / 8 | 3,614.2 / 1.7 / 7 | 141.6 / 0.1 / 1 | 0.7 |
  | Pine Lakes (4,096) | 97,367.4 / 5,380.4 / 58 | 36,606.7 / 250.5 / 30 | 678.3 / 250.5 / 21 | 0.2 |
  | Split Oak (A and B, 4,096) | 6,864.3 / 68.0 (B 33.9) / 29 | 4,302.0 / 30.9 (B 4.1) / 11 | 43.1 / 0.6 / 2 | 0.0 |

  Eraser sizes: Clearwater 55,532 erased samples (1,093 rectangles, 4 models), Copper Valley 614,699 (4,586, 14 models), Crawley 8,955
  (230, 3), Greenfield 12,723 (291, 4), Kittery 68,297 (1,208, 4), Lakewood 6,542 (164, 3), Pine Lakes 368,299 (4,858, 10), Split Oak
  21,264 (566, 13). Lift max 0.486 - 0.500 ft, Kittery / Lakewood / Pine Lakes 0.945 - 0.947 ft (their masks use the rock bump layer):
  reach 0.59 - 1.05 ft.
- **Ridable ground** (`on` vs the stage heightfield). Kept up-facing ground: the bound holds everywhere (0 violations: the heightfield,
  bilinear, at most 0.45 ft under every kept up-facing trncol sample near the parts; at most 0.72 - 1.07 ft, Pine Lakes 3.29 ft, under the
  stage heightfield, which itself lay up to that much over the ground). Kept trncol footprint outside the corridor, per sample: lowered
  470 - 23,854 samples; the large ones (Kittery 13.5 ft, Pine Lakes 138 ft, Copper Valley 11.4 ft) are near-vertical kept rock faces
  (KP_Rock01_Inside, PL_Rock01, ny 0.0 - 0.1) above visible rock, not ground. **Race corridor:** lowered by > 0.1 ft on 9 (Copper
  Valley) - 3,407 (Kittery) samples; > 1 ft only under bridge and tunnel decks (`dev2`: the top trncol there is an up-facing PART,
  ny 0.94 - 1.0, KP_Base / KP_Ruts01 / PL_Ruts01 / CRAW_Base, 0.1 ft above the stage heightfield): Kittery 6 decks up to 30.1 ft (x 341,
  z -472; x 313, z -433; x 254, z -189; x 246, z -225; x -615, z -598; x -649, z -591), Pine Lakes 2 up to 24.7 ft (x -1288, z -113;
  x -1262, z -226), Crawley Creek (A and B) 3 up to 23.4 ft (x -405, z 314; x -425, z 250; x -394, z 242). There the stage heightfield
  filled the tunnel under the deck; now the rider rides the deck's own part collision (as on Del Sol's rock) and the tunnel opens as in
  Untamed. Elsewhere in the corridors more than 1 ft only at single samples under steep part faces, whose surface is the ridable one
  there: Split Oak (A and B) 4 samples up to 3.5 ft (SO_Base, ny 0.47, x 993, z 955), Greenfield 16 samples up to 2.2 ft (GF_NatRuts
  jump faces, ny 0.26 - 0.32, x 450 - 478, z -833 .. -842), Clearwater 1 sample 1.0 ft (CW_Rock_Walls); Copper Valley at most 0.28 ft,
  Lakewood 0.45 ft.
- **The residual** (as Del Sol's: the same with and without any lift). Every cluster is a thin sheet: the drawn terrain stands at most
  0.5 - 1.3 ft in front of the rock (p90 0.13 - 0.6 ft), at cells where kept ground and a vertical or undercut rock face meet: cliff
  lips, and on Kittery, Crawley and Pine Lakes the tunnel portals under the decks (the kept road or approach and the portal wall in one
  cell; these are the corridor residuals). Kittery's deepest (x 210, z 1005, 317 ft2, up to 118 ft deep) is its sea cliff at the map's
  north edge, 90 % kept-ground cells the bound holds; sheet at most 0.95 ft.
- **Files.** expected.txt: each of the 10 tracks' four changing track rows (database, package, scene, sha256.txt) and build_info.json,
  Del Sol's build_info.json (the new ridable record); the 18 stadiums and arenas and Sutherlin byte for byte. `TestedBuild`: the 10 rows.
  `NationalMb` unchanged (the seven files: 63.0 - 123.6 MB, each still within its estimate).
- **Installed for the user's test:** each rebuilt national as `Mods/Tracks/Untamed/<short>-eraser` (the build's own mod.ini: the same
  names as before), the replaced folders (clearwater-v6, coyoteridge-v6, crawley-v6, crawleyb-v5, greenfield-v5, kittery-v5, lakewood-v5,
  pinelakes-v6, splitoak-v6, splitoakb-v7, delsol-v8) moved to a `Mods-backup-2026-11-17` folder;
  Del Sol is delsol-eraser with its build's mod.ini ("Del Sol (Untamed)"). The fmx-v1 folders, the stadiums and Sutherlin are untouched.
- **Measured** (one import per process through `UntamedImporter.Import`, .NET 8, 16 threads, the import test's `hide` part): Crawley
  Creek (2,048) 34.5 s, process peak 1.66 GB (hf under parts 2.1 s); Copper Valley (4,096, 16.4 M visible part samples, 10.5 M kept-ground
  samples) 69.4 s, process peak 4.03 GB (hf under parts 16.0 s, assets 20.2 s) - about 1.7 GB more than before `--hf-under-parts` on a
  4,096 grid: `UxHfUnder.Prepare` (the samples, about 28 bytes per visible and 44 per kept sample, plus their transient positions) and
  `Solve`'s grids. Unity Mono (Boehm) will peak higher; **open:** a leaner Prepare / Solve for the 4,096 nationals (Copper Valley, Pine
  Lakes, Split Oak A and B) before players with 8 GB import them in game.
- **Tests:** `check all` PASS (133 checks, 0 failed, 782 s; every teeth gate); the import test `quick` PASS (413 checks, 0 failed, with the
  Alive soundtrack; Crawley Creek A and B, Pine Lakes and Del Sol imported as the tested build); the scan test PASS (the table =
  untamed_disc.py); the game assemblies compile with Unity's compiler (0 errors, no new warning). (A first `quick` run lost its
  "disc image not held open" check to another process holding the image at that moment; the rerun passed.)

**After M11: the outdoor freestyle worlds.** The freestyle areas of Sutherlin Valley, Clearwater, Del Sol and Copper Valley are built on these
national worlds as free-ride tracks (rows `sutherlin-fmx` ... of `UxCommon.FmxWorldLevels`); their port and record: `core/plan/UNTAMED_FMX_OUTDOOR.md`.

**M14. The visual review's fixes (2026-11-20).** All 12 nationals imported (the tested build) and photographed in an offscreen ENHANCED
test player (13 cameras a track, a race with computer riders; tests/lighting_showcase) and reviewed at full size. Fixed:
- **The ground drawn in static shadow.** The base keeps NAT_Bedford's ShadowMapRSData (SINGLE_TYPES), so every world shipped Bedford's
  volume shadow map `NAT_BE_Shadowmaps` (2,048 R32F, made for Bedford's terrain). The client's static terrain shadow (ReflexTerrainMaterial:
  visibility = 500 x (height + 0.002 - shadow)) then drew 99.4 % of every national's heightfield in shadow: the ground 1.5 - 4x darker than
  with it off (the showcase's `enhanced-nostatic`; stock Bedford x1.00), Crawley Creek near black. `VolumeShadowReplacement` (outdoor worlds:
  `UxCommon.IsWorld`) bakes the map again for the DISP and the level's sun (the base AmbientDirectionalLight after the level env, -(row 2)):
  one sweep from the sun's side along its major grid axis, S(p) = max(H(q), S(q)) - L tan(elevation) / 2048 with q one step towards the
  sun (linear on the minor axis), stored only above the ground (else -1: the map compresses to almost nothing), at the stock map's size
  (a 4,096 DISP gets the 2,048 map as the 2 x 2 block maximum; the client resamples a map of another size). Same asset name, size and
  format: the scene does not change. Record build_info `volume_shadow` (asset, size, sun, the shadowed share with the stock and the baked
  map; no libm in the record). Measured in static shadow now: 0 - 0.7 % under a high sun, Kittery 4.5 % (34 deg), Clearwater 6.5 % (20 deg),
  Copper Valley 10.3 % (24 deg).
- **Machinery drawn as noise.** `PickDiffuse` took TrackLoaderBlendMap / WaterTruckBlendMap (a black / white paint-and-dirt mask, role
  "diffuse" by name) before TrackLoaderA / WaterTruckA (material order, equal scores): `BLEND_MAP` (`blend_?map`) now scores as masky.
  The stadiums with the same machinery (all but Fairview, Lincoln, RBW Center) change with it.
- **The client's 64 MB resource cap** (RfxData: LZX output, extracted and packaged asset size) refused a 4,096 national's 85.3 MB DISP: the
  level content had no height map (`terrain 0x0`, a NullReferenceException in the static shadow job), so Copper Valley, Pine Lakes and Split
  Oak A / B drew without the per-pixel normal and the static shadow. `Rfx.MaxResourceBytes` = 256 MB (the core's).
- **Skies (user decision 2026-11-20): the ENHANCED skies, not Untamed's panoramas.** `ReflexEnhancedSky.UntamedNationals` (the import manifest's
  short name; a freestyle world `<short>-fmx` takes its national's): clear (Sutherlin), golden (Clearwater, Copper Valley), overcast (Crawley A / B,
  exposure x2.5, no sun glow; Greenfield), cumulus (Del Sol), partly cloudy (Kittery, Pine Lakes), cloud layer (Lakewood, as FR_Alpine), soft
  overcast (Split Oak A / B). keep 0 (the HDRI's own gradient; only its exposure and tint follow the baked panorama, so each track keeps its
  mood) and the horizon blend below the horizon. In ENHANCED the water reflects the enhanced sky's cube (OriginalWater.SetReflectionOverride),
  so the national water no longer reads as a pale slab.
- Converter `UxBuildTrack/7`; tests: expected.txt and `TestedBuild` from a fresh `check build`, `NationalMb` re-measured.

Found in the review, not fixed yet:
- **No ruts or tyre marks painted along the racing line** (the user, 2026-11-20). A Reflex national draws them with track-shaped
  HFBumpModelRSData models (into RT_Bump along the line); the national base keeps only the plane `NAT_BE_A_BaseBumps` (`UxBase` policy
  `bump_models`: Bedford's track-shaped ones follow Bedford's layout and are dropped) and Untamed's own `TracksEntityRSData` is not
  converted, so the Untamed line was bare. **Fixed (branch nat-ruts, the C# importer's own): `--ruts bedford`, every national's default**
  (`UxTrackOptions.Parse`, `UxRuts`): two of Bedford's own rut layers (its materials and textures, kept from the base package once the scene
  names them; only surfaces, models and entities are new) along each national's ride path (the race tdf's chute and one lap,
  `UxAiLimits.RidePath`, resampled every 4 ft and smoothed): **line** `NAT_BE_TrackRuts01` round the lap, as Bedford's `NAT_BE_BaseRuts`
  (one ribbon on its tdf centre line, alpha 0.95 on the line falling to 0 at +-14.2 ft, texture 28.3 ft across x 25.5 ft along): on the AI
  line, alpha 0.95 falling to 0 at +-W (W = half the track's half width, 14 - 22 ft), Bedford's texture scale; **turns** `FMX_BV_RutBump`
  (Bedford's corners and start straight) across the track between the tdf edges, alpha 0.85, in every corner (smoothed radius under 220 ft,
  full under 100 ft, 25 ft either side) and over the start chute. SortBias 0.25 / 0.5: after the base bumps, before the eraser (which still
  clears the rock). A turn's inner side is compressed to 0.7 x its radius (no folded triangle on any national); xz snapped to 1/2 ft and v
  to 1/128 in 1,024 ft blocks (every value exact in float16: the pieces meet exactly, no seam or double blend); + - x / sqrt and rounding
  only (no libm: the same bytes on every platform); 8 - 15 models a track. Not laid: Bedford's tyre ruts `NAT_ST_A_Tire_Ruts` (their blue,
  the vertex lift, is 0.71 ft after the client's 2 ft blur, over every base lift: every eraser would grow) and its side-dirt / tractor bands
  (Bedford's own layout). The four freestyle worlds get none (no race line; `--ruts` is refused there, their files and records unchanged).
  **Lift and teeth:** `UxHfUnder.BumpLift` takes HFB_1tex_vertalpha draws (each triangle's blue blurred at its own uv scale; the maximum
  wherever the vertex alpha is above 0, an upper bound of the blend); the build's lift and the check's teeth scan include the ruts; the
  eraser core's reach grows only near them (`UxHfEraser.Core` near). The ruts' lift is at most 0.467 ft (the base 0.486 - 0.947), so every
  eraser is the same as before. **Check** (`build`, the 12 nationals + Norton + the 4 freestyle worlds: 115 checks, the 24 failures the
  nationals' two hash rows): each national changes its .dx9.database / .package / .scene, sha256.txt and work build_info.json (level,
  mod.ini, preview unchanged), package +0.82 - 0.90 MB; Norton and the freestyle worlds byte for byte; the importer's builds (the import
  test's `hide`) equal the check's. Teeth, every gate ok: Clearwater, Copper Valley, Greenfield, Lakewood, Split Oak A / B unchanged;
  corridor / all ft2 Crawley A 151.3 / 185.3 -> 151.7 / 185.6 (B 185.9), Del Sol 1.1 -> 1.2 / 216.9, Kittery 331.7 / 931.1 -> 332.7 / 932.0,
  Pine Lakes 250.5 / 678.3 -> 251.0 / 679.0 (the lift adds at most 5.5 ft2, Kittery). **Shots:** the M14 builds and these through the same
  player with fixed cameras along each line (the sharpest corners from 150 ft and at eye level, the longest straights) and stock Bedford:
  worn grooves along the line, concentric ruts round the corners and over the start chute, inside the tdf edges, no seam (nat-ruts worktree
  builds/natcheck/ruts).
- **Riders in the bind pose at the gate: fixed (branch nat-gate-pose).** Each rider at the gate plays a member of `RiderStartLineBike` /
  `RiderStartLineATV`, its vehicle the member's `_BIKE` / `_ATV` pose (core anim_scenario_race_intro.c 00749b10, anim_scenario_intro.c
  0074be10). Only core code names those sets and the stock bike / ATV levels carry their clips in their own packages, so the base prune
  dropped all 44 of Bedford's (the crews' `SC_CC_*` were kept): the riders found no clip. Not the event's missing location (the client's
  title card only). The two sets are now in `UxBase.ENGINE_ANIM_SETS`, roots of every race kit: the nationals and, by the user's decision
  (2026-11-20), the 14 race stadiums, which had the same gap (not the free-ride kits: freestyle arenas, worlds, compound). +0.36 MB a
  package; database, package, sha256.txt and build_info.json change (leaderboards are not part of this repository), and Fairview /
  Lincoln leave `UntamedImporter.UnchangedBy7`. Community tracks and the Alive
  nationals carry the clips.
- **No drop-gate sound or activity cues** (not fixed): both bases drop the `RaceActivityAudioManagerRSData`, activity_cues.c's source of
  `ACTIVITY_NATIONALS/ACTIVITY/DROP_GATE`.
- **Banner sheets** (`--dress banners`): fixed (branch `claude/nat-banners-lights-d8a57b`, below).
- **Crawley Creek A / B's floodlights**: fixed (same branch, below).
- **Split Oak A / B**: the four horizon rings (`--keep-far-scenery SO_EoW_1..4`, `--far-tint auto`) are one flat far-tint colour; from the
  start's height they stand above the hills as a flat grey-blue band with a hard top under the clouds (not the dome: it covers down to
  -16 deg). Options: no far tint for Split Oak (the rings' own grass), or no rings.
- The hillside crowd on Split Oak (low-res blobs), Copper Valley's black rock shards in the dirt banks beside the line, the hard seam where
  the heightfield meets the tinted backdrop (visible from above: Crawley, Del Sol), the flat-shaded facets of the terrain parts from above.

**M14 banners and Crawley's floodlights (2026-11-20, branch `claude/nat-banners-lights-d8a57b`).**
- **Banners** (`--dress banners`, all 12 nationals and the 4 freestyle worlds; `UxLevel.ApplyDress`). The sheet was never unposed: each pole
  model (`LeftPost04` / `RightPost04`) carries its half of the sheet as front and back quads from pole-model y -0.5 to 6.5 ft out to the
  banner's middle, which is exactly the rest shape of Untamed's cloth (`bannerMesh_penant`: 20 x 7 ft, pinned along both poles from y -0.5 to
  6.5). The converter placed the poles at x -/+ 10 ft and ignored the rest of the `.banner` asset's pole matrices: `BannerInstance04` puts them
  at y + 5 ft (and the right pole at scale 1.01935). The entities sit 2.1 - 5.2 ft (median 3.6) under the ground, so every pole stood 5 ft too
  deep: only the top of the sheet showed (half-cut lettering, the "black strips" and "course tape" between stakes). Now each pole is the asset's
  pole matrix times the entity matrix: the pole feet ~3.6 ft in the ground, the sheet from ~0.9 to ~7.9 ft above it, as in the original
  (the dark Crawley B banners in the reference measure ~2.8 : 1, the sheet 20.2 : 7). The asset's uniform scale is not applied (the right
  half would stand 0.13 ft over the left at the middle seam, where Untamed's simulated cloth runs on without one); the dress record keeps
  `offset_ft` and `asset_scale`.
- **Banner cloth material** (`--dress banners` sets the material option `banner_sheet`; `UxMaterials.BannerSheet`, generated kind `banner`).
  Raised, the sheets showed only their lettering: every BannerInstance material (`Fox_Banner`, `AlpineStars_Red_Banner`, ...,
  `*_TearBanner`) is alpha-tested and went to `Template_Diffuse_Alpha` with the logo's own alpha as the cut-out (Clearwater's
  `Parts_Unlimited_Banners`, whose logo has no transparent texel, was dropped). Untamed's program (recognised from the listing: the
  `AnalyseComposite` lerp on the logo, the logo's scaled fetch, two identity fetches) composites the logo, fetched at uv x 1.25 - 0.125 (the
  middle 80 % of the sheet), over the sheet colour literal (grey 0.533, AlpineStars red, Kicker blue, black ...), times the cloth AO
  (`Banner_Cloth_Ao`) and the image light; its alpha is `Banner_Fade_Alpha` (19 - 255) x the runtime fade of a torn cloth against ALPHAREF 1,
  so the sheet at rest is opaque. Now an opaque `Template_Diffuse` on one generated texture `UXB_<logo>_<h>` (the composite at the logo's
  placement with each texture's own address modes, x the AO), stored lossless as A8R8G8B8 (logo size, 256 x 128 with mips: ~175 KB a sheet,
  5 - 12 sheets a level). DXT1 was tried first: logo, sheet colour and AO put more colours in a 4 x 4 block than it keeps, and Del Sol's PEP
  lettering came out as blocks while the level's mean error (3.6) stayed well under the bake tolerance (12).
  The variant that also reads the static shadow map (`Dubach_Banner`, `Duncan_Banner`, `Progressive_Banner`) is the same cloth.
- **Floodlights** (`--lamp-glow untamed`, Crawley A / B rows; `UxMaterials.LampGlow`). The glow is not a light entity: Crawley has no
  `LightFlareRSData` (the other nine nationals' are sun flares 4,000 - 9,000 ft up: `Sun_Flare` / `LightFlare` with *SunFlare textures, not
  drawn by Reflex's PC build either) and `OverlayLightRSData` is one overlay colour (Reflex: `OverlayColorEntity`, the motion-blur pass), no
  light pools; the pale lit dirt and hard rider shadows come from the level's image-based-light sun (`SunColor` 4.4, shadow caster), which
  the level env already converts. The glow is in the floodlight model `CC_Floodlight_1`: the additive cones and lamp-face copies
  (`VictoryStandLight`, `VictoryStandLight2`: rgb = `WhiteBlackNoise` at the view-angle gradient 1 - |V.N| x (0.886, 0.835, 0.761), alpha =
  vertex alpha, SRCALPHA / ONE, no depth write, no cull) were dropped (no stock alpha template) and the bulbs (`CC_floodlight_Bulb`: the
  fogged literal 10000) drawn as lit white. With the option, both programs (recognised from their Untamed pixel programs, not by name)
  become `Template_LightGlow` materials (Reflex's own glow program, exemplar SX_Kingston `SpotLightTrailer_Beams`, pinned, loaded only by such
  a build) with a Parameter `usr_ux_light` = (r, g, b, mode): the client (`ReflexLightGlow.Configure`) draws them with the new program 9 of
  `Shaders/ReflexLightGlow.shader`, the Untamed formula (beams: mode 1; bulbs: mode 0 at `LAMP_BULB_MAX` 16, bright enough for the ENHANCED
  bloom at night). Not picked up by VOLUMETRIC LIGHT's fake-shaft scan (it would hide the whole floodlight renderer). The 4 stadiums that drop
  `VictoryStandLight` too (RBW Center, Southbend, THQ Spectrum, WestLake) are unchanged (no option). The other nationals' floodlights
  (`FloodlightBulbs`, `FloodLightLamps`) are ordinary image-lit programs with no emissive term: switched off on day tracks, as converted.
- **Checked.** `check build` on the 16 affected levels: every functional gate passes; only the expected hash rows differ (each level's track
  folder: database, package, scene, sha256.txt; its work store: level.json and the records holding its md5, the banner materials,
  materials.json, the new `UXB_*` textures; Crawley A / B also `VictoryStandLight(2)`, `CC_floodlight_Bulb`, `shaders/Template_LightGlow`).
  The 4 stadiums are byte-identical (PASS). C# compiles for osx and win. Renders, same player and world-fixed cameras, before = the M14
  import (hash-equal to expected.txt), after = this branch, each national's two banners nearest the start and Crawley's floodlight
  tower from the side and the front: before, every sheet sunk to its top edge (half-cut lettering, the white or black strips at the
  ground); after, upright, the whole sheet and its logo readable; Crawley's lamps dark before, glowing with their light shafts after.
  Against the user's Crawley B screenshots the lit lamp heads and their shafts now match; the original's dirt still reads paler and
  bluer than the client's (its ground light is the level's sun, converted by M14, not the lamps; not changed here).
- Seen, not fixed: the fence banners' `UXC_*` composites (`Black_Banner_*`) still go through the DXT1 bake and may block up on busy logos
  the same way; Crawley's Hinson / Douglas_Wheel / Fast50s / ITP banners are dropped as outside the national crop (x ~1760, z ~-3799);
  two tall poles beside Clearwater's One Industries banner draw a black-and-white noise texture (already in the M14 import).

**M14 follow-up: the terrain items (2026-11-20, branch `claude/nat-terrain-polish-012041`).** Measured again on a fresh import of 8ea686c4.
shots3 came from `builds/natcheck/import-v2`, made before M14's final volume shadow bake (its `NAT_BE_Shadowmaps` is the only asset that
differs): its border texels held ground heights, which shadowed the lower backdrop beyond the clamped edge (shots3's dark Crawley backdrop).
- **Split Oak A / B band**: not the EoW rings (`--far-tint auto` re-points only their `SO_Road01`) but `SO_sky_fog_fadeoff`, Untamed's
  blended ring (r 8,700 - 9,800 ft, top 1,780 ft: 11 deg from the start) that fades the horizon into Untamed's sky. Its program has no
  texture, so the converter drew it opaque white and the fog turned it grey-blue. New S1 option `--drop-model MODEL` (rule `+dropmodel`,
  level.json options `drop_models`, recorded only when set); the two Split Oak rows drop it. The rings and their far tint stay.
- **Split Oak "crowd"**: the forest's `distributionBush` (`BrmSnakeWeed_Big` billboards). The repacked atlas `UXF_<short>_BB_D` had black under
  its alpha and 1,104 saturated speck texels the alpha test draws (the premultiplied LANCZOS resize divides its ringing by alpha 1 - 3; DXT5
  colour endpoints and the mips spread it). `RepackAtlas` now fills every texel under the billboard alpha test (85) with its cell's mean drawn
  colour (the whole atlas's mean outside the cells), as a stock atlas does, and builds straight-alpha mips (record `atlas.fill`).
- **Copper Valley "shards"**: the black was M14's 64 MB cap (no height map); still visible after it as smooth, untextured flaps. These are
  part triangles (`UXT_coyoteridge_21_27` ...) whose UV0 mixed the top-down and the wall projection: the plane was chosen per vertex, so a
  triangle straddling |ny| = 0.5 got v ~100 tiles apart and drew its smallest mip. `UxPartLook.SplitByPlane`: one plane per triangle (its face
  normal), vertices split per plane.
- **Seam**: (1) the border texels of the baked volume shadow map are -1 (record `volume_shadow.border_cleared`; Copper Valley 950, Clearwater
  146, Lakewood 205, Greenfield 113 ...): the client samples it clamped, so a shadowed border texel streaked the backdrop to the horizon.
  (2) The backdrop gain x the heightfield / scenery light of up-facing ground (`UxBackdrop.SceneryLightRatio`, record `backdrop.light`,
  `colour.light_ratio`, `colour.scenery_ring_mean`; the far tint takes the same target). The heightfield's light map clips the fills at 1.0
  and its sun is 1.25x; scenery's fills are not clipped (Del Sol blue 1.56 against 1.0). Ratios 0.73 - 1.17; Sutherlin (the stock light) 1.
  (3) The ring gain matches the means around the whole edge only; locally the colour map and our TopDown differ by up to +-30 %. Along each
  edge (every 16 ft, 48 ft bands, 64 ft windows, smoothed +-64 ft, clamped 0.5 - 2) the texture is scaled to the TopDown x light inside,
  fading out over 256 ft and 16 ft into the square (the edge's filter and DXT blocks) (`UxBackdrop.EdgeMatch`, record `colour.edge_match`): backdrop / (TopDown x light) along the edge p10 - p90
  0.75 - 1.22 -> 0.88 - 1.12 (Crawley west), 0.84 - 1.17 -> 0.90 - 1.06 (Del Sol north).
- **Facets from above**: the heightfield's own (rasterised from Untamed's trncol triangles, normals from those planar heights), not the parts.
  Needs smoothed shading normals in the client; not changed.
- **Found while checking, not changed**: Copper Valley's kept far scenery `CR_EoW_1..4` (material `CR_BaseEOW`) is converted as
  Template_Diffuse_Nrm with only its detail texture `CR_AlpDirt`, not the `CR_Base` colour map Untamed's program also samples: pale lilac
  hills beyond the west and east edges (from high views; a corner of the horizon in wide shots). Same before this follow-up. Options:
  `--far-tint auto` for Copper Valley (one flat colour), or a two-texture conversion of `CR_BaseEOW`.

**M14 merged (2026-11-21).** The four follow-up branches (gate pose `claude/nat-gate-pose-c52d0e`, ruts `claude/nat-ruts-08c52f`, banners
and floodlights `claude/nat-banners-lights-d8a57b`, terrain `claude/nat-terrain-polish-012041`) merged onto 8ea686c4; the one conflict
(`UxBuildTrack.cs`'s options) keeps both `ruts` and `lampGlow`. `check/run.sh` on the merged code: no gate failed, hash rows only; the
14 stadiums (the gate riders' clips), the 12 nationals and the 4 freestyle worlds changed, rbwcenter, southbend, thqspectrum, westlake and
compound did not (`UnchangedBy7`). expected.txt and `TestedBuild` regenerated. Still open: Copper Valley's lilac far scenery, the fence
banners under DXT1, the noisy light-pole texture (Clearwater, Greenfield), the drop-gate cue and the faceted heightfield from above.

## 6. Verification

### 6.1 Per stage (local only)

The reference's stage outputs (level.json, level_fr.json, terrain files, meshes, collision, materials, textures,
`nat_ground` arrays, race.json, the final tdf, build_info) go in the git-ignored `tests/untamed_convert/reference/`. They
are compared by `reference/<part>` tests, as in `UNTAMED_CONVERT.md`.

- **What is compared.**
  - Bytes, wherever the reference writes deterministic files.
  - Documents (key by key, numbers exact) for JSON files that carry tool md5s.
  - Arrays, not files, for `nat_ground.npz`, which carries zip timestamps.
- **Unit checkpoints.** Water, forest, backdrop, sky and part-look each get unit checkpoints on intermediate arrays dumped
  from the reference. Examples:
  - water: the `world_heights` grids;
  - forest: per-tree placement;
  - sky: `raw_rig`;
  - part-look: `weight_field`.

### 6.2 Race-line checkpoints (from the finals' build_info)

| Release | Before tuning | Final tdf |
|---|---|---|
| sutherlin-v7 | eddddcceaa66a9d9493f28c7fc59ddd2 | 60bad81b1a3796825d791a9affd8b298 |
| clearwater-v6 | 5d67de31732c343c10440ddcd7e6ac30 | 58b820355238c87d25c11ac9030aaed2 |
| coyoteridge-v6 | 86a5da5ff881fd4e93e76fd622f58f40 | 55126b2faa0fe5f2641a21efb918d358 |
| crawley-v6 | 20e96008dd87f6bfaca8b5d4fa62ec87 | c2cd1d0f85536371c0511568ef167cca |
| crawleyb-v5 | fb0eb1f9d7ee156e99c8aa10ecb5450c | 975dcce14d252ad5df4cc6848a913668 |
| delsol-v8 (= v6, v7) | 2f122d5fb0715a8733f979ee35e7abc6 | 2744a1fc059e88a1d9426f10363ff123 |
| greenfield-v5 | 48364e58ed82c42dbf149d42df026faf | 174c468598e7933acd61ac1f670ef9c1 |
| kittery-v5 | 2403d09747668c3bf6d6de67071e5c9b | 18082ddaba70b7565e5b5be6d557a9f5 |
| lakewood-v5 | 102562f856e025438f26cdace3833e25 | a337235642c5716e26b0bf911ea524b5 |
| pinelakes-v6 | 202f36dea17fb2f8e88f22863f176dcd | d4070c1927f2b65d8406ac6ea2734c7a |
| splitoak-v6 | 025944ba5f076d9ace90eea6d7e888ef | dcb85bdc491f359f161b5abc572ff57c |
| splitoakb-v7 | 9b538dee50c82c8b5b475dfb4e3bcedb | f686ab7be71085b5abf5065e0252fd10 |

Valid once M0 has confirmed that the merged reference rebuilds them.

### 6.3 Track files

- **`.dx9.level`.** The same for all 12 finals: SHA-256
  `25c6163e1fe01a8ae1d20cba231c157e16ff4670fa9491d9184b9bedad89b3dd`. It does not depend on LZX, so the port must hit it
  exactly. It also becomes `TestedNatLevelSha256`.
- **Flag-patched `.dx9.scene`.** Byte-exact against each release, as norton's already is.
- **Package and database.**
  - Packages are compared by decoded resource content. XMemCompress and `UxLzxEncoder` differ, and crawleyb's raw-stored
    chunk changes nothing decoded.
  - The database is compared on everything except Heap/Package offsets.
- **build_info.json.** Compared as a document against the reference, with the national key set.

### 6.4 expected.txt and the import test

- After each milestone: `run.sh <scratch> all` with the stadium rows unchanged.
- After M10 (and M11 for Del Sol), write the national rows (`<short>/track/*`, `<short>/work/*`) with
  `--write-expected` and merge them. Review the diff: only new rows may appear.
- Also run `determinism` and `cancel` on one 4,096 track.
- Import test: scan the disc, check the library (with and without the two DLC levels), import crawley and crawleyb
  together, and confirm two separate track folders that both list as National.

## 7. Importer, UI and runtime

### `UntamedImporter.cs`

- **`UntamedKnown`.**
  - Add a `tdf` field; `TdfName` returns it (`-nat1` for B lines).
  - `Kind` is "National" for mode nat.
  - `FreeRideOnly` stays false.
- **`KnownTracks`.** Add 12 rows; the disc file sizes are in the table below. Extend `tools/formats/untamed_disc.py` with the
  10 worlds and an explicit tdf column (B lines). Its `--csharp` output then gives the rows, including the SHA-256s of
  database, scene and tdf.
- **Identity is the short name, not the level.** Two rows share a disc level, so key these by short name:
  - `Scan` (rows of one level are treated as disc revisions today), `IsKnown`, `Order`, `SameLevel`;
  - `StadiumCount` (count distinct shorts; rename it);
  - the install folder and the manifest.

| Level | level | database | package | scene | tdf `-nat` | tdf `-nat1` |
|---|---:|---:|---:|---:|---:|---:|
| Sutherlin_Valley_WORLD | 429 | 122,606 | 58,959,486 | 15,542,181 | 670,492 | |
| Clearwater_WORLD | 395 | 120,109 | 56,968,191 | 5,249,166 | 921,312 | |
| CoyoteRidge_WORLD | 394 | 80,320 | 45,487,671 | 6,938,673 | 670,544 | |
| Crawley_Creek_WORLD | 391 | 107,534 | 58,493,881 | 7,008,729 | 463,580 | 724,828 |
| DelSol_World | 399 | 125,556 | 54,595,170 | 4,757,647 | 774,580 | |
| Greenfield_WORLD | 370 | 104,797 | 57,987,917 | 5,547,124 | 643,844 | |
| Kittery_Point_WORLD | 402 | 133,542 | 61,196,397 | 6,245,666 | 667,344 | |
| Lakewood_WORLD | 372 | 100,444 | 61,119,435 | 6,227,323 | 863,584 | |
| PineLakes_WORLD | 378 | 88,853 | 60,538,411 | 7,124,587 | 1,077,612 | |
| Split_Oak_WORLD | 400 | 94,652 | 50,875,665 | 10,081,194 | 393,304 | 516,848 |

### `UntamedImporter.Import.cs`

- `SlotStemOf`: nat gives `Beta_Nat_Track_Slot_1` (21 characters, so `CheckPathLengths` is unchanged).
- The "chosen twice" check (322) and `UxCommon.Level(k.level)` in `ImportTrack` must use the short name. Otherwise crawleyb
  builds the A line.
- No still level for nat (431). Make it data-driven from the `UxScreens` plan.
- The other disc levels a national reads: `UxTrackOptions.RequiredDiscLevels(lv)` (Sutherlin_Valley_WORLD for `--level-env untamed`:
  the 11 tracks other than Sutherlin). Find each on the same disc folder and `VerifySource` it before the build, as the still
  level is handled now, with the same "choose the whole disc" refusal. Without the check, a missing Sutherlin is found at about 69 % of
  the build (`UxSkyEnv.OpenCalibration` names it) and a modified one builds and is flagged only by the tested-build sha.
- `StockLevels` / `LibraryProblem`: per track instead of per mode, as in section 1. The messages must name the tracks that
  need FreightYard or Dalton.
- `CheckTrack`: token `nat`, ini kind `national`. Optionally check that the database lists `<stem>-nat` (tdf) and its size word.
- Manifest `library.base` = the real base level (NAT_Bedford).
- `TestedBuild` rows plus `TestedNatLevelSha256`; `TestedSha256('level')` chooses by mode, as it does for fmx.
- Re-measure `EstimatedBytes` on the C# output: the reference packages are 59-118 MB from 45-61 MB disc packages
  (Copper Valley 2.6x). Use a per-track table. Re-measure `StagingBytes` (320 MB) and `WorkPathBudget` (96) too.

### `OpenShell.UntamedImport.cs`

- `UntamedOwnModes` (47) gains "nat", or the library check becomes per track, so that a library without the DLC levels does
  not block the stadiums.
- `_untamedChosen` holds short names (287, 396, 414, 445, 463, 476).
- `UntamedKindLabel` (419): nat is "NATIONAL".
- Texts: the track counts (65) and "about 50 MB each" (433), which becomes "50-120 MB".
- `LooksLikeUntamedFolder` (`*_STADIUM`) is fine: the same disc holds both.

### Elsewhere

- **`TrackMods.cs`.** No change: Beta_Nat folders already list under FREE RIDE and RACE > CUSTOM TRACKS. Many
  `Beta_Nat_Track_Slot_1` folders coexist, as the Beta_Sx ones do.
- **`UxDisc.Open`.** It finds `Database` by a `*_STADIUM` file. That is fine on a full disc.
- **Off-course drag in a free ride (core, 2026-11-17).** The zones' layer 1 (wheel drag 1 on the course, 2 off it, 3 on grass) is a
  race rule, but the same four files serve the track's race and its free ride. The core decides it, not the data (no second copy of
  any map): on a custom track (`rx_ms_custom_track`, every mounted mod track, not only the Untamed imports) whose event is a Free Ride,
  00461760 `rx_world_terrain_layer1_factor` reads a drag class above 1 as 1 (`rx_ms_free_ride_course_drag`, game/map_scale.h). Races and
  their practice, the stock levels (their Free Rides too) and the other layers (grip, dust, audio) are unchanged. Test:
  `core/tools/freeride_course_drag_test.sh [windows build dir]`.

### Merged onto the soundtrack (2026-11-15)

M1-M10 were written on the 18-track importer; the branch they now live on also has the Untamed soundtrack import
(`core/plan/UNTAMED_TRACKS.md` "The soundtrack").

- **`OpenShell.UntamedImport.cs`** keeps both: the SOUNDTRACK row (chosen, ALL / NONE, IMPORT n TRACKS + SOUNDTRACK, a soundtrack-only
  import, its result row) beside the track rows keyed by short name (29 then; 30 with Del Sol, M11), with the per-track library problems (`_untamedTrackProblem`,
  locked: the scan's worker fills it). The soundtrack still needs nothing of the Reflex game files, so a library that blocks every
  track leaves it importable.
- **Leaderboards** are not part of this repository. The PORT bump to `UxBuildTrack/5` leaves every stadium's and arena's track
  files as /4 wrote them.
- **Tests.** The import test's `quick` runs the stadiums (Norton, Lincoln), the soundtrack part (`music`, and the Alive soundtrack with
  `UX_ALIVE_ISO` / `REFLEX_FFMPEG`), then the nationals part (`nat`).

### Runtime and memory of an in-game import

| Item | Reference measure | What to do |
|---|---|---|
| Terrain stage time | 40-53 s at 2,048; 184-320 s at 4,096 (`choose_map` over 16.7M px per map is most of it) | Progress and cancel in every grid loop; row-parallel bands. |
| Grids at 4,096 | a double grid is 134 MB; `build_heightfield` keeps ~15 grids alive | Done in M4: 0.86-0.92 GB peak per 4,096 level on Unity Mono as the importer runs it (0.89-1.05 GB on .NET), 13-33 s; the heightfield and the map test peak within 20 MB of each other on Mono. |
| `nat_ground` | mat 33 MB + mask/macro 201 MB each + ~0.5 GB temporaries | Generate in row bands; hand the arrays to `UxDirtLook` in memory; never write the npz. |
| `ux_hfunder` (Del Sol) | 4.9M samples, ~0.6 GB of temporaries | Done in M11: about 30 bytes per visible sample (cell, offsets, target), exact-size arrays, a collection between the `on` and `client` runs; 10 s on 16 threads. |
| Work store | 156 MB (Sutherlin) to 263 MB (Split Oak); `hf.npy` 64 MB, `footprint.npy` 16 MB at 4,096 | Delete the work store after a successful import, as now. |
| Track package | 96-118 MB at 4,096 (DISP R32F 64 MB + mips) | Size check before import. |
| Client resource reader | `RfxData.cs` `Rfx.Lzx` / `ReadPackaged` (and `Bxml.cs`) refuse a resource over 64 MB; a 4,096 track's `NAT_BE_DISP.texture` decodes to 85.3 MB (core `fmt_lzx.c` allows 256 MB) | Found in M8 (nat_build's client-reader check, Pine Lakes / Split Oak A / B): raise the client caps or check every reader path of a 4,096 track in M10. |
| Base prune | keeps ~716-719 of Bedford's 2,070 assets (43 MB stored), about 2x FortDodge | Re-measure the client-library re-encode time. |
| In game | 4,096 HF frame rate, load time and far edges are unverified (DESIGN 24.58) | In-game check in M10 (still to do). |
| Import in the client (M10, M11) | .NET 8: Crawley Creek 31.8 s / 1.85 GB, Pine Lakes 41.3 s / 2.28 GB, Del Sol 43.3 s / 2.27 GB; Unity Mono: 51.4 s / 2.04 GB, 70.9 s / 2.70 GB and 72.4 s / 2.77 GB (process peak; Boehm keeps it) | Measured through `UntamedImporter.Import`, one track per process. |
| Water | ~70 full trncol rasters on Kittery | Cache the shifted trncol per level. |

## 7b. Softness and the ground overlay (2026-11-20, branch untamed-nationals-deform, UxBuildTrack/7)

The branch merges `untamed-deform` (23c4d116, the base's softness; 8cf1feae, the stadiums' ground overlay) and carries both to the
nationals and the outdoor freestyle worlds.

### Softness

- **The value.** `UxBuildTrack.BaseSoftness` gives every track the most common texel of its base's own SoftnessMask: SX_FortDodge
  101, 102, 0 (the stadiums, arenas and the compound), **NAT_Bedford 126, 126, 0** (the 12 nationals and the 4 worlds). Bedford's mask is
  that value on 83.6 % of its texels, the rest within a few steps of it, and no texel is 0: a stock national ruts everywhere. The builds
  before wrote 16, 16, 16, about 1/8 of that depth (`fx_deform.c`: R scales the dig rate, G caps the depth both ways, B is the berm floor).
- **Not flat on a national (`UxBuildTrack.NatSoftness`).** The game stamps the heightfield under any wheel contact, whatever the wheel
  stands on (`_re/notes/terrain-deformation.md`: the contact flag, not the surface), and Bedford has no rock ground, no parts and no
  decks. So the mask is 0, 0, 0 (no dig, no berm) where the ground must not rut, on the client grid as the DetailMask (2,048 x 2,048):
  - **rock**: the DetailMask's rock layer at the zones' rock weight (0.5) or more: `UxDirtLook.NatZones`' own rock rule (Untamed's
    rock / cliff materials off the track);
  - **under the drawn parts**: every heightfield cell under a visible drawn terrain part sample at any height (the rock the rider rides
    on its own collision, a deck over a tunnel), one texel wider (`UxHfEraser.Core` with no reach limit);
  - **erased**: the bump eraser's samples (`--hf-under-parts erase`): a berm stamp there would lift the heightfield through the rock as
    the bump models did.

  Untamed paints no ruts on any of these (its rut layers are the track materials' own), so none is kept.
- **Texels that do not rut** (of 4,194,304; the three sets overlap):

| Track | Hard texels | rock | under parts | erased |
|---|---:|---:|---:|---:|
| Sutherlin Valley | 0 | 0 | 0 | 0 |
| Clearwater | 55,532 | 0 | 37,734 | 55,532 |
| Copper Valley | 156,765 | 0 | 143,964 | 156,765 |
| Crawley Creek A / B | 13,079 | 0 | 9,260 | 8,955 |
| Del Sol | 140,077 | 0 | 107,158 | 140,057 |
| Greenfield | 12,723 | 0 | 6,536 | 12,723 |
| Kittery Point | 142,931 | 81,120 | 52,091 | 68,297 |
| Lakewood | 8,693 | 2,454 | 3,719 | 6,542 |
| Pine Lakes | 411,744 | 331,946 | 85,621 | 95,415 |
| Split Oak A / B | 5,822 | 0 | 3,987 | 5,822 |

  The record is `assembly.terrain_textures.Custom_DEF` (`constant`, `hard`). Mixed 4 x 4 blocks go through the DXT1 encoder, so a soft
  texel beside a hard one can read 123 - 132 instead of 126 (Bedford's own mask varies as much).

### The ground overlay

`UxGroundOverlay` (see `UNTAMED_CONVERT.md`) bakes a stadium's painted ruts from one shared family of pixel programs. The worlds' terrain
materials each have their own program. Round 2 (2026-11-20, after the owner's ride of Kittery Point, Del Sol and Pine Lakes) reduced
each track material's `SharedPixelShader` symbolically to its **final colour** (light x albedo + specular, before the fog), with the
material's own textures and the vertex colour kept as symbols and the rest folded (the interpolators from its vertex program: the vertex
colour o2 or o5, uv0 the first coordinate fetch, uv1 the second). Round 1 had read the albedo alone and missed every factor Untamed puts
on the lit colour (Kittery's ruts, Split Oak's side dirt). Two forms:

**A multiply** (`UxGroundOverlay.WORLDS`; the stadiums' own form and client code, nothing new):

| Track | Material | Untamed's program | Carried |
|---|---|---|---|
| Sutherlin Valley (+ Freestyle) | SV_Nat01 | albedo = lerp(albedo, (0.039, 0.035, 0.027), 0.75 x GF_Ruts01_Parallax.g(2 u, 0.5 v) x w) | x (1 - 0.75 x green); approved, unchanged |
| Greenfield | GF_NatRuts | albedo x (1 - 0.4 x GF_Ruts01_Parallax.g(2 u, 0.25 v) x w) | exact; approved, unchanged |
| Kittery Point | KP_Ruts01 | colour = (1 - 0.431372 x KP_Ruts01.g(u, 0.25 v) x w) x light x albedo + KP_Ruts01.r x w x 0.15 x specular | the multiply, exact; not the specular |
| Split Oak A / B | SO_SideDirt | colour = lerp(1, 1.4 x SO_SideDirt(u, v), w) x light x albedo | exact up to the 8-bit clamp at 1 |
| Copper Valley Freestyle | CR_Freestyle | colour = (1 - 0.396078 x (1 - CR_Masks.g(u, v)) x w) x light x albedo | exact |

**A paint mode** (`UxGroundOverlay.Paint`; the client's `UxGroundPaint` in `ReflexTerrain.shader`, on the near albedo after the chroma /
luminance step, one case per world; a = the albedo below, w = the vertex colour lane baked per node, d = the distance,
fade(d, r) = 1 - s s (3 - 2 s) with s = sat(min(d, r) / r)):

| Mode | Track | Material | Form, as the program has it | Sources |
|---:|---|---|---|---|
| 1 | Del Sol | DS_Nat01 | a' = lerp(a, lerp(lerp(a, k, 0.25), C(2 u, v), 1 - L.r), M(2.5 u, 0.5 v).g x w) | C DS_Ruts01; M GF_Ruts01_Parallax; L.r DS_HiResMask01.r (planar: the terrain stage's mask on the client grid); k (0.757, 0.671, 0.549); w red |
| 2 | Pine Lakes | PL_Ruts01 | a' = lerp(a, lerp(lerp(a, k, 0.6), C(6 u, 6 v), 0.3 x fade(d, 600)), w) | C PL_Ruts01; k (0.078, 0.071, 0.055); w red |
| 3 | Clearwater (+ Freestyle) | CW_National | a' = lerp(a, L.rgb x (1 - 0.5 x M(uv).g x L.a) x k, M(uv).r x w) | M CW_Nat_parallax; L.rgb CW_Nat_Base and L.a CW_Nat_parallax.b through **uv1** (one map of the whole track, rastered onto the client grid); k = the mean of SO_Dirt01; w green |
| 4 | Crawley Creek A / B | CRAW_SMDirt01 | a' = lerp(a, k, w) x lerp(1, C(3 u, 3 v), 0.7 w) | C CRAW_Dirt03; k (0.129, 0.102, 0.086); w blue |
| 5 | Copper Valley | CR_Nat | a' = lerp(a, lerp(lerp(lerp(a, k, 0.2), C(4 u, 3 v), 0.5 x fade(d, 200)), 0.75 C(4 u, 3 v), (C(2 u, 1.6 v).a + C(3 u, 2 v).a) x L.b), L.r) | C CR_Nat_Loose_Color; L CR_Nat_Mask through **uv1** (rastered planar); k (0.635, 0.537, 0.435); no vertex weight |
| 6 | Lakewood | LW_NatRuts01 | a' = lerp(a, X(a), M(3 u, 0.75 v).g x w x fade(d, 1200)); X(a) = 2 (sat(p)(p - 2 p D + D + e) + p D), p = 0.75 a | M LW_NatRuts01; D (0.486, 0.471, 0.439), e (-0.014, -0.029, -0.061); w red |

What is not carried, and why:

- **Every world: the rut normal maps and the specular terms.** The overlay and the paint act on colour; the terrain's normal comes from
  the heightfield and its bump path. A normal-map layer would be cheap to add to the shader (one more fetch of a `<M>_UxOvN` texture at
  the mode's uv, its xy added to the terrain normal by the weight before the lighting), but it changes the lighting path every terrain
  shares, so it is proposed, not built.
- **Crawley Creek and Split Oak: the ruts themselves.** CRAW_SMDirt01's ruts are UI_Indoor_Ruts01_Norm and SO_Ruts01's are SO_Ruts01_Norm:
  normal maps only, no colour term at all. Crawley still gets its track's dark dirt and CRAW_Dirt03 grain (mode 4), Split Oak its
  jump-side dirt. Their rut lines need the normal-map path above.
- **Del Sol, Copper Valley: the view-dependent sheen** (Black2white lookups of N.V in an overlay blend around 0.5).
- **Clearwater: SO_Dirt01's grain** (planar x 150; its mean colour is used). **Lakewood: LW_Dirt01's grain** (planar x 250 around D).
- **Sutherlin Valley: the second darkening** by the planar SV_HiResMask01 green x w. The paint path could carry it, but the owner approved
  Sutherlin as it is and its package stays byte for byte.
- **Del Sol Freestyle: nothing.** DS_Nat01 does not reach its square (DS_Base, DS_Rock03, DS_DirtRoad01 only; DS_Rock03's vertex paint is
  a rock replacement, which the rock layer draws).
- Minor materials with their own vertex paint inside a square and no row: Kittery's KP_Ruts02 / KP_RutsFreestyle / KP_OPXRuts01 (0.3 %
  of the square each), Pine Lakes' PL_Ruts02 (1.5 %), Split Oak's SO_SideDirt_Shore, Greenfield's GF_Trail.

What differs from a stadium (`UxGroundOverlay.Ground`):

- **The grid** is 1,024 x 1,024 nodes over the heightfield square whatever its size (2 ft a node at 2,048 px, 4 ft at 4,096: Copper
  Valley, Pine Lakes, Split Oak): texel j's centre is the client's x = -S / 2 + (j + 0.5) S / N, S = size - 1, as `UxDirtLook.ClientIndex`
  maps the other maps. Untamed paints the weight per vertex (about 7 ft apart), and the coordinates are linear between them. The seam
  step doubles at 4 ft a node; a paint keeps its weight over a seam (a gap in a lerp shows more than one node of stretched strip).
- **The frame**: the render terrain shifted by the crop (`UxNational.ShiftCropTerrain`).
- **The ground rule**: a node keeps its weight only where the terrain stage's material grid (`nat_ground/mat.npy`, the material the
  heightfield shows) names the layer's material at the node's sample, so there is no paint under a rock part or a deck, on the
  backdrop or under another material; and none on the eraser's samples.
- **The planar texture** (`<M>_UxOvL`, 2,048 x 2,048 DXT5 on the client grid as the DetailMask): the terrain stage's mask (Del Sol), or
  the material's triangles rastered with uv1 (Clearwater, Copper Valley), one texel past each triangle for the bilinear fetch.
- **The dirt look**: the multiply acts on the detail the nat look draws, the paint on the near albedo after it; the TopDown takes the
  form's far value in `TerrainReplacements` (after the eraser, which needs the DetailMask first; `ApplyTopDownPaint` uses the textures'
  mean colours), so `dirt_look.maps_md5.topdown` is the map before it.

### The loading compound (UI_Indoor)

- **Its dirt is heightfield.** The compound's terrain materials UI_Indoor_Base, UI_Indoor_Ruts, UI_Indoor_Concrete and UI_Indoor_SM_Tracks
  are the 2,048 px heightfield (the mesh spans +-700 ft; the plain base ground lies past it); only UI_Indoor_Rocks, UI_Indoor_Logs and
  UI_Indoor_LogEnds are parts with their own collision. So the ridable dirt deforms. It took SX_FortDodge's softness (101, 102, 0) since
  the merge, flat: the concrete pad and the supermoto strip painted on it rutted like the dirt.
- **Softness map (`UxBuildTrack.CompoundSoftness`).** 0, 0, 0 where the highest terrain surface is one of `UxGroundOverlay.COMPOUND_HARD`
  (the concrete, the supermoto strip, the rocks, the logs), one texel wider: 30,828 of 1,048,576 texels (the mask is FortDodge's 1,024 x
  1,024, 2 ft a texel here). Props and ramps are collision entities, not terrain: the heightfield under them keeps the dirt's value (the
  game stamps under any wheel contact), which is only visible where a ramp stands on dirt.
- **Track paint.** UI_Indoor_Ruts is of the stadiums' family: colour = lerp(1, UI_Ruts(3 u, v), weight) x light x albedo, the weight the
  vertex colour's red lane (0 .. 0.737). A row in `WORLDS` (`Tex("UI_Ruts")`, u x 3), baked with a national's frame (1,024 nodes over
  the 2,048 ft square) and no material grid: the highest surface decides, as on a stadium. 76,940 nodes, 59,662 weighted, 98 seam
  nodes. Not carried: UI_Ruts_NML (the normal map), and the supermoto strip's tyre marks on the concrete pad (UI_Indoor_SM_Tracks: a
  multiply by (1 - UI_Indoor_SM_tracks.r)^2 through the inverse of the blue lane; it could take the overlay's second layer, not done:
  it is the pad's look, not the dirt track's paint).
- Package 13.2 -> 14.4 MB.

### Kittery Point's brightness (the ride of 2026-11-20)

The owner's shot of Kittery from the gate is far darker and browner than Untamed's. Checked:

- **Not this round.** The installed package and the one before it (`Mods-backup-2026-11-20/kittery-eraser`) differ in one asset of 1,648:
  `NAT_BE_DEF`, the softness mask (deformation only). TopDown, ChromLum, DetailMask and the four detail layers are the same bytes, and
  the package then had no overlay texture, so the shader's overlay and paint branches were off (their switches default to 0).
- **Not the albedo.** On the lap (KP_Ruts01's cells) the client's near albedo is (0.212, 0.168, 0.137) and its TopDown (0.208, 0.166,
  0.131); Untamed's own KP_Base colour map there is (0.204, 0.178, 0.133), and its track dirt's constant is 0.75 x (0.294, 0.192, 0.122)
  + 0.25 x its grass texture: the same dark brown. Untamed's ground is not tan in albedo.
- **So it is the light**: Untamed lights that albedo about three times brighter (its image-based ambient and exposure) than the
  national environment the importer writes (`--level-env untamed`, calibrated on Sutherlin's cubes). That is how the nationals have
  looked on this branch since M8, on every track. Proposed, not done: calibrate each world's ambient / exposure against its own
  Untamed IBL entity (or a per-world gain on the terrain's light) and look at it with the owner; the ground look was not changed.

### Sizes and import memory

Package size, MB (before = the flat-softness build of the merge; round 1 = the softness map and the first two overlays; round 2 = every
row above):

| Track | Form | Nodes weighted | before | round 1 | round 2 |
|---|---|---:|---:|---:|---:|
| Sutherlin Valley | multiply | 108,672 | 64.2 | 66.1 | 66.1 |
| Greenfield | multiply | 278,617 | 66.2 | 70.4 | 70.4 |
| Kittery Point | multiply | 168,164 | 66.9 | 66.9 | 69.6 |
| Split Oak A / B | multiply | 2,381 | 111.0 / 110.9 | 111.0 / 110.9 | 111.4 / 111.3 |
| Del Sol | paint 1 | 227,612 | 65.9 | 65.9 | 70.7 |
| Pine Lakes | paint 2 | 92,631 | 108.2 | 108.2 | 110.0 |
| Clearwater | paint 3 | 84,638 | 66.3 | 66.4 | 68.9 |
| Crawley Creek A / B | paint 4 | 152,219 | 62.0 | 62.0 | 64.4 |
| Copper Valley | paint 5 | 107,734 | 122.1 | 122.1 | 123.9 |
| Lakewood | paint 6 | 168,180 | 62.1 | 62.2 | 64.7 |
| Sutherlin Valley Freestyle | multiply | 13,649 | 53.5 | 54.0 | 54.0 |
| Clearwater Freestyle | paint 3 | 51,598 | 57.8 | 57.8 | 59.7 |
| Copper Valley Freestyle | multiply | 33,380 | 53.0 | 53.0 | 54.2 |
| Del Sol Freestyle | none | - | 54.6 | 54.7 | 54.7 |

Import peak (.NET 8, `check build`, one track a process; the same binary varies by several hundred MB from run to run, Copper Valley's
"before" read 3.03, 3.21 and 4.05 GB):

| Track | before | round 1 | round 2 |
|---|---|---|---|
| Copper Valley | 3.0 - 4.0 GB | 3.4 - 3.7 GB | 3.67 GB |
| Pine Lakes | 3.2 - 3.5 GB | 3.2 - 3.4 GB | 3.44 GB |
| Split Oak | 2.5 - 2.7 GB | 2.4 - 2.6 GB | 2.81 GB |
| Del Sol | | 2.36 GB | 2.51 GB |
| Kittery Point | | 2.17 GB | 2.19 GB |

Round 2 adds, on a world with a row, the 1,024-node bake (about 60 MB of doubles), the render terrain read once more, and a paint's
decoded textures and 2,048 x 2,048 planar picture (16 + 32 MB) for the time of the bake: 0.15 - 0.3 GB on the three 4,096 px worlds in
back-to-back runs, inside their run-to-run spread. The importer's Unity Mono peak was not re-measured.

### PORT, the tables, the gate

- `UxBuildTrack.PORT` is **`UxBuildTrack/7`**. Both branches had a /5 and a /6 that mean different things, so neither number could stay.
  `SameTrackFiles` is "this version only"; `Outdated` still compares the four `.dx9` hashes, so a stadium imported by untamed-deform's /6
  (the same files) is not offered again, and every national, world, the compound and THQ Spectrum (whose files this branch changed) is,
  once.
- `tests/untamed_convert/check` gate `Ground` (after every build): the softness constant is the base's; a national's mask has its
  `hard` record and, when the eraser erased samples, erased texels; a listed track has its overlay record (weighted nodes >= 5 % of the
  grid on a national's lap, >= 1,000 on a world or on Split Oak's side dirt; the heightfield size; a multiply's texture and seams
  < 5 %, or a paint mode from 1 to 6 with exactly the textures that mode samples), an unlisted one has none and a stated reason
  (`WORLDS_WITHOUT`, by level key: Del Sol Freestyle only). Every national and world is one or the other.
- Round 2 keeps `UxBuildTrack/7` (the branch is unpushed). A track imported by an older version is offered as before. A round-1 /7
  import is NOT offered again (`SameTrackFiles` takes this version as it is): the only ones were the freestyle worlds on the owner's
  machine, replaced by hand with round 2's.

## 8. Open questions

1. **Del Sol.** Ship delsol-v6 now and add `--hf-under-parts` when the reference declares a final v7+? (Recommended.) v7
   fails its own verifier so far, and `ux_hfunder` was still being edited.
   *Resolved (M11):* the reference declared delsol-v8 (`--hf-under-parts client`, DESIGN 24.65) final; Del Sol ships as delsol-v8.
   *M12:* the importer's Del Sol takes `--hf-under-parts erase` instead (the bump eraser; the C# importer is the source of truth from here).
2. **Merge base and targets.** Do we agree on M0? That means one merged reference, proved on the stadiums and freestyle
   arenas, and the 12 finals rebuilt fresh as the targets. If a fresh rebuild differs from a release, the fresh bytes are the
   target.
3. **DLC levels.** SX_DLC01_FreightYard (water, 8 tracks) and NAT_DLC05_Dalton (species, 5 tracks). Block those tracks when
   the player lacks them, or build a fallback (water off, Bedford trees)? A fallback has no reference.
   *Resolved (M10):* blocked, per track, with the level and the tracks named; no fallback. Dalton gates 7 tracks (see section 1), so
   without both DLC levels no national but Del Sol (M11: it needs neither) can be imported.
4. **Sutherlin.** sutherlin-v7 predates the visual round: no level-env, no part-look, Bedford species. Ship it as it is, or
   ask the reference for a v8 with the visual-round options?
   *Resolved (M10):* shipped as sutherlin-v7.
5. **NNLS and lstsq.** NNLS resolved in M8: the live port is bit-exact (section 4.8), no table. lstsq resolved in M9 for one unknown (Copper
   Valley): the live port of numpy's dgelsd is bit-exact, no table. Del Sol's two-unknown solve (M11) goes through dbdsqr: port it the same
   way (probe numpy, model its OpenBLAS kernels), or pin Del Sol's gains if that fails.
   *Resolved (M11):* ported the same way (dbdsqr, dlasv2, drot, dgemm modelled), bit-exact on 2,000 probe problems and Del Sol's calls; no table.
6. **Cross-level input.** Resolved in M8 as proposed: `--level-env untamed` reads Sutherlin's IBL straight from Sutherlin's disc scene and
   its cubes from Sutherlin's extract (`UxSkyEnv.CalibrationEnv`); no Sutherlin stage has to run first.
7. **Clearwater macro mask.** Resolved in M3: the sgemv chain is modelled (`fma(b, w2, fma(g, w1, r * w0))`) and the mask is bit-identical. It is the reference machine's OpenBLAS kernel; another CPU kernel could contract differently.
8. **Platform maths.** Do macOS / Linux libm `sin`/`cos`/`atan`/`atan2` match the reference for the intro yaw and the AI
   take-off rule? Decide after the M6 checkpoints run on each platform.
9. **B lines in the UI.** Separate rows the player picks freely (proposed), or imported with their A line?
   *Resolved (M10):* separate rows, chosen freely; the short name is the identity everywhere.
10. **Size budgets.** `EstimatedBytes`, `StagingBytes` and `WorkPathBudget` for nationals, to measure on the C# output. Is a
    4,096 import acceptable for the in-game time and memory budget?
    *Resolved (M10):* `EstimatedBytes` per national (63 - 124 MB measured), `StagingBytes` 450 MB, `WorkPathBudget` 96 unchanged. The
    in-game time and memory: 51 s / 2.0 GB (2,048) and 71 s / 2.7 GB (4,096) under Unity's Mono; whether that is acceptable in game is the
    in-game check's to say.
11. **Known quirks.** Confirm that we reproduce them rather than fix them:
    - `lap_polyline` reading the unshifted tdf;
    - `FAR_SCENERY_PREFIXES` without KP/PL;
    - the respawn logic following tunnel floors under lap-over-lap decks;
    - the race build not seeing `--render-only` / `--reseat-on-ground` / `--prop-move`.
