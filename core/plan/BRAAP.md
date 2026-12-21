# B.R.A.A.P. — the player's race AI (2026-11-16)

**B.R.A.A.P.** (*Build Riders: AI, Appearance & Plates*), after Open Unleashed's feature of the same name: rosters of AI riders with
their names, jersey names, numbers, gear and bike graphics. Hub chip **B.R.A.A.P.**; the race setup's **AI ROSTER** row picks the
roster in use too.

## What a roster changes

- The roster **in use** renames and redresses the **computer riders of offline races**: the name on the HUD / results / podium, the
  jersey and plate text, the gear, the bike graphics. `ReflexRoster.ReadOpen` → `ApplyBraap` (`OriginalWorld/ReflexRoster.Braap.cs`).
- The core still runs its own `AIRider` rows; only the entry Unity draws and names changes (as a gear / kit pack only changes the
  drawing). Two things are given to the core: each rider's SKILL tier and his BIKE (both below).
- **Not in the career** (its standings name the game's riders) and **not in an online session**. `ReflexBraap.BeginEvent(allowed)`
  in `OriginalWorldRuntime` decides per event.
- `DEFAULT` in use = nothing is changed at all.

## Rosters (`Content/ReflexBraap.cs`)

- **DEFAULT**: the game's `AIRider` rows, read-only. **Season rosters** (`ReflexBraap.Seasons.cs`): built-in, read-only, the real
  fields of a season's series in final standings order (2026 and 2025: AMA Supercross 450 / 250 East / 250 West, Pro Motocross
  450 / 250, SuperMotocross 450 / 250, MXGP, MX2, WMX), with the number each rider ran in that series and his bike's make as the
  card's note. Names, numbers and makes only. **The player's**: copies of those (EDIT A COPY) or new ones.
- A rider: NAME (24), JERSEY NAME (25 capitals, ReflexPlateRaster.MaxName; a longer one than the jersey holds runs off both ends; empty = his family name), NUMBER (0..999), IN THE FIELD, SKILL, TEAM (a note),
  LOOK, BIKE GRAPHICS.
- **SKILL**: EVENT'S (the race setup's AI OPPONENTS, as the game spreads it over the field: the default) or ROOKIE / AMATEUR / PRO /
  ALL TIME, always. These are the game's own four tiers: the Player List's AIDifficulty cell that `MXUIManager_BuildAIRoster`
  buckets the field into, player `+0x8f4` (0 All Time .. 3 Rookie), which the AI code reads every frame. Unity gives each roster
  rider's tier to the core once the event's riders exist (`rx_session_set_ai_tier`, `OpenReflexSimulation.SetAiTiers`; again for
  the next heat). RIDERS has EVERY RIDER'S SKILL to set the whole roster at once.
- **LOOK** = picks, one per gear type: a stock `RiderGearId`, a gear pack piece's token (`g:<hash>:<row>`) or an Alive gear piece's
  token (`<mod>/<piece>`). No picks = **AUTO**: the gear set of one of the game's riders, picked by the rider's name (the same every
  race). The LOOK row sets a whole outfit (the garage's RIDER PRESETS, gear pack lines, Alive gear lines, every game rider's set);
  the rows under it change single pieces. A pick this game does not have leaves AUTO's piece of that type.
- **BIKE** (issue #55; `Content/ReflexBraap.Bikes.cs`, `core/game/ai_bikes.h`) = the bike he lines up on: AUTO (the game's pick, the
  default) or one of the bikes the game's computer riders have (`AIVehicle` -> `VehicleModel`, saved as the `VehicleModelId` + its name).
  The game gives every computer rider HIS OWN `AIRiderVehicle` of the vehicle type it draws for the event's class
  (`MXUIManager_AddAIRiderOfClass` 0059ebc0), so without this a roster rider rode whatever the `AIRider` row behind him rides ("could
  select a Kawasaki 450, and they might line up on a honda 250 2 stroke"). Now the event's field is drawn when its session is made
  (`ReflexBraap.PrepareEvent`, through `RxAiBikes` in `OpenReflexSimulation`), and the riders' wishes go to the core before the event load
  (`rx_session_set_ai_bikes`: row r = the r-th computer rider to join, pairs of VehicleTypeId + AIVehicleId). The core's type draw and
  generator sequence are the original's; the wished `AIVehicle` of the DRAWN type replaces the rider's own. So a mixed class keeps its
  mix, and for a type that is not his bike's a rider takes the same make's bike of that type (first word of the name, the same engine
  letter first: a 450F rider the make's 250F in an MX Lite race); no such bike = the game's pick. The livery is one of the game's for
  that model (by the rider's name), under his BIKE GRAPHICS when they fit. An older core (no export) keeps the game's picks.
  The **season rosters'** riders have their real make's bike (`ReflexBraap.Seasons.cs` `SeasonBike`), matched by the game bikes' paint
  (every stock kit of a model is in one colour or white / black): Honda = Blaze (red), Kawasaki = Dakumoto (green), Yamaha = Shima (blue),
  Suzuki = Takashi (yellow), KTM / Husqvarna / GasGas = KTM (orange); the 450F in a 450 series and MXGP, the 250F in the others. A make
  the game has nothing for (Ducati, Triumph, Beta, Fantic, TM) stays AUTO.
- **LIVERY**: a rider's bike is painted in his make's colours (his TEAM note's make, else the bike's): first one of the bike's AI
  liveries in them (the core's AIVehicle, `ReflexBraap.LiveryFor`), else one of the model's stock kits in them, drawn only
  (`ReflexRoster.ApplyBraap`, `KitPartsInColour`). A kit pack kit (BIKE GRAPHICS) is drawn instead.
- **BIKE GRAPHICS** = a kit pack's kit (its tokens for every bike it fits); drawn when it fits the bike he lines up on. With BIKE on
  AUTO, he lines up on a bike the kit fits (when the event's class has one).
- **THE FIELD**: A RANDOM DRAW (per event, nobody twice before everybody raced) or FROM THE TOP (the list's first riders, in
  order). The draw is keyed by `AIRiderId`, so the next heat keeps each rider.
- Storage: the client save, key `Braap.Rosters` (JSON).

## Sharing

- **Share code**: `RXBRAAP1:` + base64 of the gzipped JSON; found anywhere in pasted text.
- **Roster file**: `<name>.braap` (pretty JSON `{format, version, roster}`) in `<save>/Braap`; ROSTER FILES lists the folder.
- Open Unleashed's codes (`BRAAP1:`) and `.braap` files read here, and these read there: names, numbers and who lines up (the
  gear and bikes are another game's, so AUTO).

## Tests

- `tests/menus_showcase` page `braap` (`fixture/UiShowcaseBraap.cs`): the rosters, editing and the save, share codes and files,
  the draw, a look that builds, the screens. Log lines `[braap-test] PASS|FAIL`.
- A race: `REFLEX_BRAAP_USE=<roster id>` (e.g. `season:mx450-2026`) puts a roster in use without a save; `REFLEX_BRAAP_SEED`
  fixes the random draw; `REFLEX_BRAAP_SKILL=1..4` puts every rider at one skill (the log's `AI TIERS` line is the core's answer);
  `REFLEX_BRAAP_BIKE=<VehicleModelId>` puts every rider on one bike (`BraapRaceProbe` checks who lines up on what). The player log's `Reflex opponents:` lines name every rider.
