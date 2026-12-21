# MX vs ATV Untamed trophy trucks and buggies

Status: **in work** (branch `untamed-vehicles`, started 2026-12-13). The Untamed importer (GAME LIBRARY > MX VS ATV UNTAMED) imported
tracks only. This adds Untamed's **trophy trucks** (TT_01, TT02: 8 trucks) and **offroad buggies** (DB_01, DB_02: 8 buggies) as `.rxmod`
vehicle folders made on the player's machine from their own Xbox 360 disc, like the Alive bikes (`ALIVE_BIKES.md`, `RXMOD.md`).
Sand rails (SR), monster trucks (MT), golf carts (GC) and the Rhino are not imported yet; the design below is per family so they can follow.

## What Untamed ships (survey, 2026-12-13)

`MX07Tables.bxml`: `VehicleModel` -> `VehicleModelParts` (rows marked `Default`) -> `VehiclePart` (`AssetName` = a sub-package of the
family's database; part types 4 Frame, 8 Tires, 9 Bumper, 11 GraphicKit, 20 SkidPlate, 22 SuspensionColor, 24 TrophyKit) ->
`StoreProducts` / `Brand` (names). Family databases (no table names them: fixed per factory): `TTs`, `TTTires`, `TTBumpers`,
`TT_GraphicKits`, `TT_TrophyKit`; `DBs`, `DBTires`, `DBBumpers`, `DB_GraphicKits`, `DB_TrophyKit`; physics in `Vehicle_Machine_Physics`
(`TrophyTruckPhysics`, `BuggyPhysics`: Untamed's own schema, 300 records, no name shared with Reflex's `truck2WD_vehicle` / `buggy_vehicle`).

| family | VehicleType | models (VehicleModelId: name) | chassis / hierarchy |
|---|---|---|---|
| Trophy truck | 6 `TrophyTruck` | 10 Fierce, 57 Buzz Kill, 67 Red, White & Bold, 68 RS Sport | TT_01 / TT_Hierarchy (81 nodes) |
| | | 23 Thresher, 58 Cyclone, 69 Torched, 70 Creeper | TT_02 / TT02_Hierarchy (82) |
| Offroad buggy | 7 `Buggy` | 12 Buggy Runnin', 59 Desert Rat, 63 Danger Danger, 64 Dragon King | DB_01 / DB01_Hierarchy (82) |
| | | 19 Bird O' Prey, 60 Manga Pop, 65 Wildstyle, 66 Vulture | DB_02 / DB02_Hierarchy (80) |

(The hidden gold trophy-kit models 83 / 80 are left out.) A model's four kits differ in materials and textures only.

Sizes against Reflex (ft): TT wheelbase 10.18, track 7.25, tyre radius 1.71 (Pro 2: 10.43 / 6.41 / 1.46); DB 9.18, 7.4 front / 8.0
rear, tyres 1.59 / 1.68 (Super Buggy 9.97 / 5.9 / 1.4). The node trees share almost no names with Reflex's and the suspensions differ, so
an Untamed machine cannot be drawn on a Reflex machine's nodes or scaled onto its axles. It gets:

* **its own physics geometry**: a Reflex-schema parameter file made by the importer (below), so the wheels roll where the model has them;
* **its own pose**: drawn from the simulation's five bodies (chassis + four wheels) by a rig the mesh describes, not from the Reflex
  hierarchy's arm nodes (the core's truck / buggy pose solves those for Reflex's authored arms).

## Rides as

A trophy truck rides in a **Pro 2 truck**'s slot (VehicleType 15, factory `TrophyTruck`, class file `truck2WD_vehicle`), a buggy in a
**Super Buggy**'s (type 12, `Buggy`, `buggy_vehicle`): the importer takes the lowest VehicleModelId of that type in the player's Reflex
tables (Reflex 1.6: 2 for the Pro 2 truck, 5 for the Super Buggy). Ownership, price, AI field and classes are that slot's. Each is an own class (like the Alive 50cc): garage sections
`TROPHY TRUCK` / `OFFROAD BUGGY`, VEHICLE choices of their own (`OpenSetup.OwnTypes`).

## Physics: own classes in the core

`rx_session_vehicle_physics(model, class, bxml)` (phys_studio.c "ALIVE CLASSES") takes machine files too:

| class id | name (`mod.json`) | table | root type | written over |
|---:|---|---|---|---|
| 12 | `ux_trophy` | `k_bt_params` (98) | `truck2WD` | a local player's `RX_PS_TRUCK2WD` vehicle of that VehicleModelId |
| 13 | `ux_buggy` | `k_bt_params` (98) | `buggy` | `RX_PS_BUGGY` |

The file is Reflex's schema, made by the importer per chassis: the base class's own file (read from the player's Reflex install) with
these records replaced from Untamed's data (the model's rest geometry and `TrophyTruckPhysics` / `BuggyPhysics`): suspension attachment
vectors and arm lengths (track, wheelbase), spring rest / bottom-out lengths for the tyre size, tyre radius and width, body mass, inertia
and centre of mass (springs and dampers scaled with the mass), the engine torque curve and rev range, the gear ratios. Friction, drag and
air control stay the Reflex class's. The body frame (the simulation's chassis origin) is the mesh's `OBJ_Frame` node (below).
Not driven by the file: the chassis collision proxy (the base slot's).

The client passes classes 12 / 13 only to a librxcore whose `rx_vehicle_physics_class_end()` is above them (a refused class is a session
error); an older library draws the mod on its slot's own physics. Only the local players' vehicles take the file: computer riders and
remote riders of that model run the stock class.

What the mapping (`UntamedVehiclePhysics.Build`) decides, found with the native probe:

* **Centre of mass height is the Reflex machine's** (3.32 ft truck, 3.62 ft buggy over the ground), not Untamed's CofG: the core's
  chassis-to-ground contact is fixed probe points in the centre-of-mass frame, the lowest 2 ft below it, and Untamed's lower CofG put
  them into the ground (the standing vehicle bobbed). The fore / aft position is Untamed's. Bump travel is capped so they stay clear.
* **A zero-torque point 5 % past Untamed's last engine point**: without it the automatic gearbox never shifted up.
* **Springs**: each axle's rate per sprung mass is the Reflex machine's x 0.75, the dampers keep its damping ratio.
* **The stand includes the contact bias**: a standing wheel keeps a steady downward speed against the tyre contact, which the rebound
  damper turns into a pull on the chassis; `Build` puts that in the stand and the rest lengths.
* **A trophy truck takes the Pro 2's body inertia** (1250, 1750, 750), not Untamed's (1300, 6000, 3500): with Untamed's the standing
  truck kept leaving and re-entering the simulation's rest state and rocked at 4-5 Hz. The buggies keep Untamed's.
* Mass, the buggies' inertia, tyre sizes, engine curve, gears and final drive are Untamed's; brakes, side-slip drag and doughnut force scale with
  the weight; friction, drag curves, steering, air control and clutch are Reflex's.

## The `.rxmod` folder

`<content>/UntamedVehicles/<slug>/` (mod ids `UntamedVehicles/<slug>`), `<slug>.import.json` beside it (as the Alive bikes):

```
mod.json
vehicle.rxmesh
maps/*.png
physics/<class>.bxml
```

`mod.json` bike entry (fields beyond RXMOD.md's):

```json
{
  "bike": 61, "original": "Pro 2 ...", "brand": "Team THQ", "model": "Fierce",
  "mesh": "vehicle.rxmesh", "fit": "machine", "class": "TROPHY TRUCK",
  "physics": { "file": "physics/ux_trophy.bxml", "class": "ux_trophy" },
  "machine": {
    "frame": "OBJ_Frame",
    "wheels": ["WHL_FL", "WHL_FR", "WHL_RL", "WHL_RR"],
    "stand": [[x, y, z], [x, y, z], [x, y, z], [x, y, z]],
    "seat": [x, y, z], "hands": [[x, y, z], [x, y, z]], "feet": [[x, y, z], [x, y, z]],
    "nodes": {
      "HUB_FL":  { "kind": "hub", "wheel": 0 },
      "AXLE_R":  { "kind": "axle", "a": 2, "b": 3 },
      "ARM_FL_UPR": { "kind": "aim", "on": "OBJ_Frame", "to": "HUB_FL", "tip": [x, y, z], "stretch": false },
      "PRT_Spare": { "on": "OBJ_Frame" }
    }
  },
  "materials": { ... }
}
```

### The rig (`"fit": "machine"`)

The mesh is in feet, X right, Y up, Z forward, at the model's own size. Every mesh node has a **delta**: the transform that carries its
rest-pose geometry (mesh space) to the world this frame. A surface is drawn with its node's delta; a skinned surface blends its bone
nodes' deltas. Deltas come from the simulation's five bodies only:

| node | delta |
|---|---|
| `frame` node (`OBJ_Frame`) | the slot hierarchy's `OBJ_Frame` row of the model pose x inverse(its rest world matrix) (body 0 is the centre of mass; the core carries `OBJ_Frame` from it by the file's offset). Its rest matrix is **the physics body frame in mesh space**: identity rotation, origin where the parameter file's attachment vectors are measured from. |
| `wheels[i]` (order: front left, front right, rear left, rear right: the simulation's bodies 1-4) | wheel body i x inverse(rest). Rest matrix: identity rotation at the wheel centre. Tyre, rim and everything that spins. Local vehicle: render bodies 1-4; other riders, ghosts, replays: the slot's `OBJ_FRT_LFT_Wheel`, `OBJ_FRT_RHT_Wheel`, `OBJ_BCK_LFT_Wheel`, `OBJ_BCK_RHT_Wheel` rows. A wheel's X is its axle, pointing right on both sides; unsteered, its rotation is the frame's with spin about X. |
| `kind: hub` | wheel i's position and steering, without its spin: the rotation that carries the frame's X axis onto the wheel's axle axis, applied to the frame's rotation, about the wheel centre (uprights, brake calipers, the tyre-side ends of arms and rods). |
| `kind: axle` | a solid axle between wheels a and b: origin at their midpoint, X along a -> b, its Y kept nearest the frame's Y. |
| `kind: aim` | starts as the delta of `on`; then turned about the node's own origin (as `on` carries it) so that `tip` (a mesh-space rest point - unlike `stand`, `seat`, `hands` and `feet`, which are in the frame's space - carried by `to`'s delta) lies on its axis; `stretch: true` also scales along that axis to reach it (shock bodies, springs' ends, tie rods, drive shafts). |
| any other | the delta of `on` (default: its mesh parent, else the frame). |

Nodes are evaluated in mesh order (a node's `on` / `to` come before it). `stand`: the four wheel centres in the frame's space with the
vehicle standing on level ground (garage, menus and anywhere no simulation runs: the wheels there, the frame at rest). `seat`: the
driver's seat point in the frame's space (the Reflex slot's rider is moved by its difference from the slot's `NDE_RiderLocator`).
`hands`: left, right grips in the frame's space; the driver's wrists are put on them (two-bone IK) while the animation holds them
within 1.25 ft. `feet` is written but not used yet.

The mesh's rest pose is Untamed's stored pose (suspension hanging) with each wheel turned upright about its centre and what hangs from
it carried along, so `stand` differs from the rest wheel centres (a trophy truck's rear by about 1.45 ft). Rig nodes keep Untamed's
node names for aimed parts, plus `HUB_*`, `AXLE_R`, `PRT_Spare`, `PRT_Bumper_F` / `PRT_Bumper_R`.

| chassis | nodes (aim) | hubs / axle | aimed parts | skinned |
|---|---|---|---|---|
| TT_01 | 35 (23) | two front hubs; `AXLE_R` (the solid rear axle) | front A-arms frame -> hub (stretch); shock halves on frame / lower arm; rear swing arms frame -> axle (stretch); rear struts; drive shaft axle -> frame | coil springs, tie rods |
| TT02 | 38 (27) | same | as TT_01, a second front shock pair | springs, tie rods |
| DB_01 | 38 (26) | four hubs | four A-arm pairs frame -> hub (stretch); shock halves; half shafts frame -> hub; tie-rod bushings | springs, tie rods, drive-shaft bars |
| DB_02 | 35 (24) | four hubs | as DB_01, no tie-rod bushings | same |

Materials use `RXMOD.md`'s templates on the reference bike's programs (as an Alive ATV does): `plastic` (painted body), `frame` (frame,
arms, parts), `tire`, `wheel` (rims), `chain` (alpha-tested: netting, brake discs, springs). Maps are `diffuse` + `sfx` (+ `normal` for tyres), no `spec`. The part colours
(`VehiclePartColor` -> the constant each part names: cage, skid plate, coil spring, rim) are baked into the diffuse as the Untamed
programs apply them (read from the disassembled Xenos shaders). Number plates are left out.

## Code

| part | where |
|---|---|
| core: machine own classes | `core/game/phys_studio.c` / `.h`, probe `core/tools/untamed_class_probe.c` |
| importer (Unity-free) | `Content/UntamedImport/UntamedVehicles*.cs`, test `tests/untamed_vehicles/` |
| draw + pose | `Content/RxModBikes.cs` (manifest), `Content/ReflexBikeModel.RxMod.cs`, `OriginalWorld/RxMachinePose.cs`, `Content/BikeMods.cs` |
| menus | `OpenFrontEnd/OpenShell.UntamedImport.cs` (UNTAMED VEHICLES rows), garage sections |

## Verified (2026-12-13)

* **Importer outside Unity** (`tests/untamed_vehicles/run.sh <scratch> --determinism --install`, `UX_DISC_FOLDER` / `UX_DISC_ISO` +
  `UX_CLIENT_LIB`): 16 machines listed and converted, 19,343 checks passed; the same bytes twice and from the ISO as from the extracted
  disc; NEW / UPDATE / UP TO DATE; a folder the importer did not make is left alone. 35-38 nodes, 69-85 surfaces, 1.8-5.2 MB each.
* **Native probe** (`core/tools/untamed_class_probe.sh`, PX_Laguna, 3000 frames; also NAT_Concord and SX_Kingston, no non-finite frame):

  | | class | track F / R | wheelbase | top speed ft/s | gears | peak yaw deg/s |
  |---|---:|---|---:|---:|---|---:|
  | stock Pro 2 | 7 | 6.27 / 6.41 | 10.46 | 126.6 | 1-4 | 73.1 |
  | TT_01 | 12 | 7.24 / 7.27 | 10.18 | 118.6 | 1-4 | 59 |
  | TT02 | 12 | 7.11 / 7.27 | 10.18 | 121.8 | 1-4 | 69 |
  | stock Super Buggy | 6 | 8.13 / 6.80 | 9.87 | 129.9 | 1-5 | 93.5 |
  | DB_01 | 13 | 7.38 / 8.04 | 9.17 | 119.3 | 1-5 | 78 |
  | DB02 | 13 | 7.63 / 8.19 | 9.16 | 119.6 | 1-5 | 81 |

  Standing alone for 3 s on SX_Springfield, NAT_Concord, SX_Kingston and PX_Laguna: wheel centres within 0.034 ft of `stand`, the
  chassis at 0.014 ft/s or less, all four chassis.

* **In the editor** (headless play mode, StonePoint round 1, muted; a truck and a buggy from real converted folders, on the slot's
  physics and on their own): wheels in the fenders and on the ground, steering, arms attached, mud, the driver seated with hands on the
  wheel (wrists within 0.05 ft of the grips); garage sections TROPHY TRUCK (8) / OFFROAD BUGGY (8), SOURCE filter UNTAMED. The
  import screen against the real disc: 16 rows, one truck and one buggy imported into a test folder, both then in the garage. (The
  editor pictures predate the last stance fix; the fix was checked natively only.)

## Known limits

* Not ridden by a person yet.
* **A full field at a bike gate**: the slots are about 6 ft apart and a buggy is 9.4 ft wide, so the machines ride up on their
  neighbours and bob before the start (a stock Super Buggy in a 12-rider field does too). Needs wider start places for four-wheelers.
* Import screen paths not run: an UPDATE re-import, cancelling mid-vehicle, vehicles and tracks in one import.
* Computer riders keep the stock Reflex vehicles (as with the Alive bikes); online puppets, ghosts, split screen and replays of a machine
  mod have code paths but were not run.
* The start gate is a bike gate (ANY_VEHICLE.md): the bar passes through a truck's tyres.
* The steering wheel model does not turn; number plates and Untamed's other tyre sets, bumpers and kits per model are not imported
  (each model comes with its default parts). The chassis collision proxy is the Reflex slot's.
* Engine sound is the slot's (Pro 2 / Super Buggy), not Untamed's.
* Sand rails, monster trucks, golf carts and the Rhino are not imported.
