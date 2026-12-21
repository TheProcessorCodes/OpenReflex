# Track wear (issue #45)

Port addition, opt in. The original deforms the track at one fixed strength and starts every session, and every activity restart, on the
untouched track. Track wear changes that in two ways: TRACK EROSION, how fast any race or Free Ride wears its track, and TRACK PREP, whether
a run of sessions on one level carries its ruts from session to session. The championship weekend uses both.

## What a player or host can choose

| Choice | Values | Default (the original) | Where |
|---|---|---|---|
| TRACK EROSION | OFF, 10 % .. 500 % in steps of 10 | 100 % | every race and Free Ride, offline and online |
| TRACK PREP | BEFORE EVERY STAGE, AFTER PRACTICE ONLY, NEVER | BEFORE EVERY STAGE | a championship weekend |

TRACK EROSION:

- Never saved: a choice is for the next ride (or session) only, and is back to 100 % after it.
- Offline: the setup page's EVENT tab, under CONDITIONS (`OpenShell.Setup.cs`), on every race and Free Ride setup; one choice for the next
  ride (`OpenSetup.PickedErosion`, put back to 100 % by `OpenSetup.Launch`; a weekend's later stages and the pause page's reload keep the
  ride's own, `RxTrackWear.RideErosion`). The weekend page's TRACK tab shows and changes the same
  value. The setup summary shows a TRACK EROSION chip when it is not 100 %.
- Online: the host page's TRACK EROSION row under CONDITIONS (`OpenShell.Online.cs`, not saved with the host's setup: the next host page
  starts at 100 %), for the whole session: a
  race, a Free Ride, a party mode, a weekend's stages. It travels as `rules.erosion` (0 .. 200), left out at 100 %, so a session without it
  is the rules it always was. Every rider's game wears its own track at it. The lobby shows a TRACK line when it is not 100 %.
- Never in PRACTICE (its laps go on the boards: it always rides 100 %, and a lap at another erosion would not count, `RxPractice.Erosion`),
  the career, the challenges, the test ride or the tutorials.

TRACK PREP:

- Offline weekend: the weekend setup page's TRACK tab (`OpenShell.ChampWeekend.cs`).
- Online weekend: the host page's TRACK WEAR row (`OpenShell.OnlineWeekend.cs`), as `rules.weekend.prep` (0 .. 2), left out at the default.
- Both pages share the remembered choice (`OpenReflex.ChampWeekend.Prep`).

With AFTER PRACTICE ONLY the track is prepared once, between practice and the first race; after that each stage starts on the ruts the
stage before left. A stage's RESTART starts again from the track that stage began on.

## Core (`core/game/track_wear.h`, `core/api/track_wear_session.inc`)

- `rx_session_set_erosion(s, scale)`: every deformation stamp's depth times `scale` (0 .. `RX_EROSION_MAX`). 0 queues no stamp; 1 leaves
  the stamp untouched, bit for bit. The hook is `phys_patch_add_stamp` (DeformablePatch_AddStamp 007c2ab0), so the rear wheel and the
  rider's body stamps both follow it. The tyre-track decals are separate and stay.
- `rx_session_set_keep_terrain(s, on)`: Activity::vf18 arms no level reset, so an activity restart keeps the ruts, berms and tyre
  tracks.
- `rx_session_terrain_carry(s, grid, samples)`: a whole deformation grid read from an earlier session (`rx_session_terrain_deform`)
  becomes this session's prepared track. The session keeps a copy and writes it into the terrain at the render boundary: once when a
  terrain of that size is up, and again after every level reset the game runs (the event's start, an activity restart). It fills the two
  render targets the stamps are drawn between and the system memory surface the physics reads. RESET TRACK drops the carry.

All three are host statics or session state: with nothing set the game is the original.

## Client (`RxTrackWear.cs`)

One static service, keyed on the session like `RxChampWeekend`:

- `Ride(percent)`: main thread, at every launch (`ReflexEventSelect.Launch`'s `erosion`, `OpenEventPrestart.Begin`): the ride's erosion. A
  race or Free Ride from the setup page passes `OpenSetup.Erosion`, an online launch `OnlineProtocol.Erosion(rules)`, the pause page's
  reload the ride's own; every other launch 100. The simulation takes `RideErosion` when its session is made (the load arena's own launch
  says 100 while the event's session is still loading), and only for an exhibition race or Free Ride.
- `Stage(level, carryIn, keepTerrainOnRestart)`: main thread, before a session of a run is launched.
- `AtLoad(session, level, erosion)`: worker, before `rx_session_event_load`. Sets the erosion, and for a run's session the keep flag and the
  carried grid.
- `AtSessionEnd(session)`: worker, before the session is destroyed. Reads the grid for the next session of the run.
- `Again()`: the running session does not count (a stage's RESTART): its grid is not read, the next session starts as this one did.
- `End()`: the run is over; the carried grid is forgotten.

The weekend calls `Stage` from `RxChampWeekend.Arm` (offline and online) when its TRACK PREP carries anything, `Again` on a RESTART and `End`
from `Abandon`. Its stages ride the erosion of the launch that started them (the next stage is a new session in the same scene).

A practice lap ridden at another erosion than 100 % would not be kept (`RxPractice.Erosion`, "TRACK EROSION"); PRACTICE never rides one.
Offline race records are kept at any erosion, as they are in any weather.

## Limits

- Deformation is each machine's own: online, every game carries its own grid. A rider who joins after a stage has nothing to carry and
  starts that stage on a prepared track.
- The tyre-track decals are not carried between sessions.
- The carried grid is held in memory only (16 MB for a 2048 x 2048 terrain); it is gone when the weekend ends or the game closes.

## Test

`core/tools/track_wear_test.c` (headless, through the product session): four sessions of one race at erosion 1 / 0 with the first one's
grid carried / 0 / 2. It checks that a session without a carry starts untouched, that the carried grid is the next session's start texel
for texel, that an activity restart comes back to it, that RESET TRACK drops it, that erosion 0 leaves nothing and that erosion 2 is
deeper. `tests/online/WeekendTests.cs` checks the two rules: `rules.erosion` in a weekend, a race, a Free Ride and a party mode, left out at
100 %, refused out of range; `rules.weekend.prep`; the lobby's TRACK line.
