/* map_scale.h -- PORT ADDITION (not original game code): MAP SCALE, after Open Unleashed's map_scale.h (core/plan/MAP_SCALE.md).
 *
 * A session's track loads scaled by s about the world origin (the open shell's race setup row MAP SCALE, 50 % .. 200 %): the
 * terrain (its cell spacing and heights), the level's static collision geometry, every scene entity's placement, the volumes
 * of the trigger-like entities, the .tdf07 track definition (AI racing line, start / finish records, section and node lengths),
 * the forest's trees, the water heights, the replay cameras' areas / paths / ranges ... The vehicles, the riders, gravity and the
 * physics keep their real size.
 *
 * s = 1 is the original game bit for bit: every site is guarded by `rx_ms_load() != 1.0f` (or rx_ms_on()) and does nothing.
 *
 * The scale only applies to data of the event's own level: rx_ms_level_begin / rx_ms_level_end bracket the loads whose source is
 * the level (the level database's packages, the level's subscenes); the front end's world (UI_Compound) that an event session also
 * builds, and the vehicle / rider databases, load unscaled. rx_ms_load() is the scale of the data being loaded right now (s inside
 * such a bracket, else 1); rx_ms_scale() is the session's scale (for the few runtime sites, and the exports). */
#ifndef RX_MAP_SCALE_H
#define RX_MAP_SCALE_H

#include "../src/rx_mem.h"
#include <stdint.h>

/* the session's scale (1 = off); set before the event loads (rx_session_set_map_scale) */
void  rx_ms_set(float s);
float rx_ms_scale(void);
/* the scale of the data loading now: rx_ms_scale() inside a level bracket, else 1 */
float rx_ms_load(void);
/* a bracket around a load whose source is `name` (a database, a package or a subscene name): it is the level's when the name
 * starts with the event's location (case-insensitive). Nested brackets are counted; returns the previous depth for _end. */
int   rx_ms_level_begin(const char* name);
void  rx_ms_level_end(int previous);
/* an unconditional bracket (the caller knows the data is the level's: the .tdf07 of the event's level) */
int   rx_ms_level_force(void);

static inline int rx_ms_on(void) { return rx_ms_scale() != 1.0f; }
/* BASE SCALE (port addition, w-alivegates): the track's default scale, the scale its event counts as unscaled at (1 for the game's tracks;
 * the client gives an MX vs ATV Alive level its own: Nationals and short tracks 1.1, Supercross 1.3, core/plan/MAP_SCALE.md "Base scale").
 * The world loads at rx_ms_scale() as before (the base is already in it); only the records test the base: at the track's default the event
 * keeps its offline records, best laps and highlights, at any other scale none (rx_ms_records_off). Set before the event loads
 * (rx_session_set_map_scale_base); restored to 1 with the core's statics at destroy. */
void  rx_ms_set_base(float base);
float rx_ms_base(void);
/* the world's scale is not its track's default: no offline records, best laps, highlights (and the lap log's map scale bit) */
int   rx_ms_records_off(void);
/* ANY VEHICLE (port addition, core/plan/ANY_VEHICLE.md; rx_session_set_any_vehicle): the client says this event rides a vehicle type or a
 * vehicle class the event type's own tables (EventTypeVehicleClasses) never offered. Nothing of the game runs differently: like a scaled
 * or a custom track the event keeps no offline records, best laps or highlights, and its laps carry RX_LAP_MOD_ANY_VEHICLE. Restored to 0
 * with the core's statics at destroy. */
void  rx_ms_set_any_vehicle(int on);
int   rx_ms_any_vehicle(void);
/* MODS/TRACKS (port addition, rx_session_mount_level): the event rides a custom track read from a mod's folder. Like a scaled track it
 * keeps no offline records or highlight progress (the profile's records are keyed by level name: a mod's slot name is shared by every
 * mod that ships as that slot). Restored to 0 with the core's statics at destroy. */
void  rx_ms_set_custom_track(int on);
int   rx_ms_custom_track(void);
/* FREE RIDE COURSE DRAG (port addition, w-untamed-frdrag): a custom track's FrictionZones serve its race and its Free Ride alike (one
 * level, four files), and a national's layer 1 (the wheel drag class 00461760 reads: 0 -> 0, 1 -> 0.25 the race course, 2 -> 0.75 off
 * it, 3 -> 1 the grass; the Untamed imports carry NAT_Bedford's, core/plan/UNTAMED_NATIONALS.md) slows a rider who leaves the course.
 * That is a race's rule; in a Free Ride there is no course to keep to. So on a custom track (rx_ms_custom_track) whose event is a Free
 * Ride (the event spec's EventType "FreeRide", as the client's PhysicsContext.FreeRide), a drag class above the course's (2, 3, any
 * higher) reads as the course's, 1; class 0 (no drag) stays. Races (National, Supercross ... and their practice), the stock levels
 * (their Free Rides too: rx_ms_custom_track() is 0 there, the original bit for bit), the other zone layers (grip 0, dust 2, audio 3)
 * are untouched. Every vehicle of the event reads the same class (00461760 has no vehicle), so AI and remote riders agree.
 * Returns the class 00461760 uses for `mat` (the caller tests rx_ms_custom_track() and mat > 1 first). */
uint32_t rx_ms_free_ride_course_drag(uint32_t mat);
/* FREE RIDE TRACK BOUNDARY (port addition, w-untamed-fmxbounds, core/plan/UNTAMED_FMX_OUTDOOR.md section 8): the Free Ride's own boundary
 * is the world's cannonball spline (the track asset "<level>-cb", kind 8, loaded by every world, 00536ef0 from build_mxworld.c; RuleCannonball
 * 0051a300: past its inner line the screen fades to white, at its centre line a local human is put back where his vehicle last stood on the
 * ground, upright, at rest: MX vs ATV Untamed's own world boundary, the same rule and the same -cb.tdf07). A custom track that ships its
 * own "<level>-cb" (the Untamed outdoor freestyle worlds: the freestyle area's boundary) means it: so on a mounted custom track
 * (rx_ms_custom_track, a .rxtrack or a track folder; its four files replace the slot's, so any cannonball spline of the event is the
 * track's) FREE RIDE WITHOUT BORDERS (free_ride_borders.h) leaves the band alone: the track's own boundary always applies. A terrain.rxmod
 * (fmt_modtrack_active: its preset level's spline does not describe the mod's terrain) and every stock level keep the option's rule
 * (the original bit for bit with the option off). A track without "<level>-cb" has no band, so nothing changes there either. */
int rx_ms_track_boundary(void);
/* FREE RIDE TRACK REGION (port addition, w-untamed-fmxbounds, core/plan/UNTAMED_FMX_OUTDOOR.md section 8): MX vs ATV Untamed's freestyle
 * reset, 1:1. Untamed's Freestyle rule RuleInFreestyleCrowd (the same rule as Reflex's, 0051bc70 / 006a6e90) puts a rider back when his
 * vehicle's position lies inside one of the triangles of the world's on-field crowd map labelled "Freestyle" (<World>FREE.ofcrowd: the
 * spectator areas right behind the banner fences). A custom track may ship those triangles as its own tdf-typed asset "<level>-fmxreset"
 * (the tdf asset form: a size word, then the body TDFAsset holds): "RXCR", u32 version 1 or 2, u32 count, then count x 6 float32 (ax, az, bx, bz, cx, cz); version 2
 * then the closed perimeter's grid (UxFmxPerimeter: Untamed's regions are not a closed ring): float32 x0, z0, cell, u32 n, n x n bits (cell j * n + i,
 * bit k & 7 of byte k / 8; set = reset; any point off the grid is reset, so everything outside the perimeter is, to the square's edge and past it), all
 * little-endian, in the track's world frame. The event world's track load (00536ef0 kind 8, the event's own level only) reads it on a
 * mounted custom track (rx_ms_track_boundary); every other level has none and nothing changes.
 * Then, for every rider whose out-of-bounds check runs (Player_CheckOutOfBounds 0054f330, every frame, before the edge test): while his
 * vehicle (+0xc0) is outside the region, his vehicle's last ground spot (+0x200 position, +0x210 orientation) is remembered whenever that
 * spot lies outside the region too; the frame the vehicle's position enters a triangle (on the ground or in the air), the remembered
 * spot is written back and the original's in-place reset runs (00550920: that spot, its heading, upright, at rest, reason 5, the respawn
 * fade-in): "back into the map just before he left". With no remembered spot the original's out-of-bounds reset (00550a20) runs. Applies
 * with OPEN REFLEX's borders on or off (the track's own reset); not in a replay (mode 2). */
#define RX_MS_REGION_MAX 8192
/* MESH GROUND (port addition, w-untamed-freeride-mesh): a custom track whose whole ground is static collision entities (the Untamed
 * free ride worlds built with all their terrain as mesh: the heightfield is a flat token far under it) says so with its own tdf-typed
 * asset "<level>-meshground" (the tdf asset form: a size word, then "RXMG", u32 version 1, u32 flags, bit 0 set; little-endian). The
 * event world's track load reads it with the reset region (00536ef0 kind 8, the event's own level on a mounted custom track); every
 * other level has none. While it is set:
 *  - a bike or ATV wheel standing on a collision entity takes its grip and wheel drag from the terrain's zone maps under the contact
 *    point (00461680 / 00461760), as a wheel on the heightfield does, instead of the original's fixed 0.5 / 0 for a collision entity.
 *    The buggy, truck and UTV already look the zones up on every surface (fourwheel_wheel_effects.c);
 *  - the bike's wheel report (00466de0) no longer marks a wheel on a collision entity as off the ground, so the dirt effects that
 *    need ground contact (roost, dust) run on the mesh ground; their kind is the zone map's, by x / z, as before.
 *  - the visual tyre tracks (TerrainTracks strips, 004607e0) are laid by a wheel on a collision entity too: the wheel keeps its track
 *    contact flag there. The strips carry x / z only, so they lie right on any ground; the client shows them on the mesh ground.
 *    The deformation stamps of the same function (ruts, berms) stay off on a collision entity: the callers say so per wheel with
 *    rx_ms_wheel_on_entity_set, and the stamp half of 004607e0 then sees no contact (a rut being stamped on the heightfield ends
 *    with its last stamp, as when the wheel leaves the ground).
 *  - the reset placement (bike_setup.c 0043d1f0, vehicle_atv_physics_place.c 0048f9e0, vehicle_fourwheel_ground_place.c 004cc980 /
 *    004b2180: every placement through 00460020, so the initial spawn, Player_Reset, SPAWN AT and the mode resets, human riders too; issue
 *    #60) takes the heightfield under a wheel only within the wheel ray's reach: a wheel whose ray meets no body over a heightfield under
 *    the ray's end (the token) has no ground, except in the first probe, where it takes the mesh surface up to 4 ft over the ray start (a
 *    wheel that starts inside a slope); a placement whose probe fails keeps the pose it set before the probe (3.5 over the point, or over
 *    the mesh deck rx_ms_mesh_ground_deck finds there when that is higher), not the caller's stack leftovers;
 *  - a drowned AI rider with no target section gets the nearest line node on dry ground before the Free Ride respawn (roam_course.c
 *    rx_rc_drowned_target; issue #60), and one whose target node lies under water the next dry node of its line (rx_rc_drowned_node;
 *    issue #64).
 * Not changed: ruts and slip marks belong to the heightfield and stay off on a collision entity. Without the asset
 * (every stock level and every other custom track) nothing changes: the original bit for bit.
 * RESEAT (issue #60): flags bit 1, set by the importer for an opt-in list of worlds only (bit 0 set too; a core that does not know the
 * bit ignores it, mesh_ground_test.c): the roam line's raised runs (a line through a hangar, a tunnel, a tent or under an arch, seated
 * on its roof) go down to the floor under them (mesh_ground_height.c mg_reseat_runs), and the Free Ride respawn at such a node puts the
 * bike on that floor (rx_ms_mesh_ground_respawn_y). Without the bit (every other mesh-ground world) the line stays on the highest
 * ground, as before. */
void rx_ms_mesh_ground_set(rx_addr data, uint32_t size);   /* the asset's bytes (guest memory); 0 / bad data clears */
int  rx_ms_mesh_ground(void);
int  rx_ms_mesh_ground_reseat(void);                        /* RESEAT: MESH GROUND with the marker's bit 1 */
/* part C (mesh_ground_height.c): the mesh ground's height over (x, z): a body ray cast straight down from far over the heightfield's
 * height base_y, the first body from above. 0 (and *out_y untouched) without MESH GROUND, before the level's physics world exists or
 * when nothing is hit. rx_ms_mesh_ground_snap: that height, or base_y. Used for the node points of a track definition, the Free Ride
 * respawn point and nothing else. */
int   rx_ms_mesh_ground_height(float x, float z, float base_y, float* out_y);
float rx_ms_mesh_ground_snap(float x, float base_y, float z);
/* issue #58 (SPAWN AT, core/api/spawn_marker_session.inc): the mesh ground a requested spot (x, y, z) stands on: the first body surface
 * going down from 4 ft over y (the floor of the spot: in an alcove, under a roof, on a roof), else the highest body surface over (x, z) (y
 * under the ground). 1 and *out_y, else 0 (no MESH GROUND, no physics world, or no ground at all over (x, z): past the world's edge). */
int   rx_ms_mesh_ground_deck(float x, float y, float z, float* out_y);
/* every node point of a loaded track definition (the block rx_track_load 00536ef0 fills: the Free Ride's roam line) onto the mesh
 * ground, once per load: the loader seats them on the heightfield before the level's collision exists, so this runs from the
 * roaming's update and from the Free Ride respawn. Nothing without MESH GROUND; cheap once done. With RESEAT the raised runs then go
 * down to the floor under them (mg_reseat_runs). */
void  rx_ms_mesh_ground_track_ensure(rx_addr block);
/* RESEAT (issue #60): the Free Ride respawn's height at a line node's point (x, z), given the highest ground y_top there and the node's
 * seated height seat_y: a node the seating took off a roof (seated more than the step under the highest ground) gets the floor it is
 * seated on; any other node, and every node without RESEAT, keeps y_top. */
float rx_ms_mesh_ground_respawn_y(float x, float y_top, float z, float seat_y);
/* part C: on a MESH GROUND track a roaming AI rider that has reached an activity area the track has no activity for goes on to
 * another area (race_beh2_roam_world.c 00530740) instead of circling it for good. 1 while MESH GROUND is on. */
static inline int rx_ms_roam_wander(void) { return rx_ms_mesh_ground(); }
/* the wheel 004607e0 is about to run for stands on a collision entity of a mesh-ground track (set by its three callers before
 * every call; always 0 without MESH GROUND) */
void rx_ms_wheel_on_entity_set(int on);
int  rx_ms_wheel_on_entity(void);
/* SPLINES (port addition, w-untamed-freeride-mesh): the path of a spline entity (AnimEntitySplineAnimLoop 0x1052, its particles class
 * and AnimEntitySplineWithStopLogic 0x1053) is an animation asset in the level's feet, not scene data, so the scene's scaling does not
 * reach it: on a scaled map the vehicles and aircraft of Untamed's worlds drove their real-size roads through a smaller world (in the
 * air, or tipped onto whatever ground lay under the wrong place). The spline loader (006ba690) marks the spline handle of an entity
 * loaded with the level (rx_ms_spline_mark, inside the level brackets); the sampler (006bb6e0) scales the pose's place for a marked
 * handle (rx_ms_spline_scale: the map's scale, else 1). The spline's time, length and SplineSpeed stay, so a lap of the road takes as
 * long as at 100 %. At scale 1 nothing is marked: the original bit for bit. The marks are dropped when a session's scale is set. */
void  rx_ms_spline_mark(rx_addr handle);
float rx_ms_spline_scale(rx_addr handle);
void     rx_ms_track_region_set(rx_addr data, uint32_t size);   /* the asset's bytes (guest memory); 0 / bad data clears */
uint32_t rx_ms_track_region_count(void);
const float* rx_ms_track_region_tris(void);   /* 6 floats a triangle (the tools) */
int      rx_ms_track_region_hit(float x, float z);             /* 1: (x, z) inside a triangle (006a6e90's test: the three edge signs agree) */
/* per frame for player p with vehicle v: 0 nothing, 1 put back in place (00550920; the remembered spot written back), 2 no remembered
 * spot: the out-of-bounds reset (00550a20) */
int      rx_ms_track_region_check(rx_addr p, rx_addr v);
/* the drop gate's slots (GateStart_NN, model space) scale with the gate, but never below 0.38 (Open Unleashed's floor: the bikes keep
 * room side by side) */
static inline float rx_ms_gate_slots(void) { const float s = rx_ms_scale(); return s < 0.38f ? 0.38f : s; }

/* helpers on game memory (no-ops when k == 1) */
static inline void rx_ms_f(rx_addr p, uint32_t off, float k) { if (k != 1.0f) SF32(p, off, F32(p, off) * k); }
static inline void rx_ms_v3(rx_addr p, uint32_t off, float k) {
    if (k == 1.0f) return;
    for (uint32_t i = 0; i < 12; i += 4) SF32(p, off + i, F32(p, off + i) * k);
}
static inline void rx_ms_v4(rx_addr p, uint32_t off, float k) {
    if (k == 1.0f) return;
    for (uint32_t i = 0; i < 16; i += 4) SF32(p, off + i, F32(p, off + i) * k);
}

/* the scene entity class of the RSData being read (rx_scene_entity_from_rsdata): the classes whose matrix axes are the size of a
 * volume (Trigger, TutorialTrigger, WaypointGate, SectionRaceTrigger, TimedSectionTrigger, StartEntitySnakeTag) scale whole, the
 * others move only (their axes stay a rotation) */
void rx_ms_scene_class(uint32_t id);
void rx_ms_scene_matrix(float m[16]);

/* the collision geometry of a collis asset (build_collis.c's kinds 2 / 11 / 15 / 16 / 17 / 22), scaled in place */
void rx_ms_collision_geometry(rx_addr g, float k);

#endif
