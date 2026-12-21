/* track_wear.h -- PORT ADDITION (not original game code): TRACK WEAR, the host's say over the deformable terrain (issue #45).
 *
 * The original deforms the event terrain (ruts, berms: DeformablePatch_AddStamp 007c2ab0, _re/notes/terrain-deformation.md) at one fixed
 * strength and puts it back to the untouched surface at every load and every activity restart (Activity::vf18 00557de0 arms the level reset,
 * the terrain's +0x44b8). Three switches, used by the championship weekend (the track's wear carried from stage to stage) and by any mode
 * whose rounds restart in one world:
 *   EROSION       every stamp's depth times a scale: 0 no stamp at all (the track never deforms; the tyre-track decals stay), 1 the
 *                 original (the stamp untouched, bit for bit), above 1 deeper ruts and higher berms sooner (the deformation shader's own
 *                 limits, the softness map's, still hold).
 *   KEEP TERRAIN  Activity::vf18 arms no level reset: a restart keeps the ruts, the berms and the tyre tracks. Nothing else of the restart
 *                 changes. RESET TRACK (rx_session_terrain_reset) still resets the terrain.
 *   CARRY         (api/track_wear_session.inc: the session holds the grid) a deformation grid taken from an earlier session
 *                 (rx_session_terrain_deform) is this terrain's prepared state: put in once the terrain is up and again after every level
 *                 reset, so a load, a restart and the event's own start all come back to the carried ruts instead of the untouched track.
 * Host statics only (restored with the session's statics at destroy); with nothing set the game is the original bit for bit. */
#pragma once
#include <stdint.h>

extern uint32_t rx_track_keep_terrain_value;
extern float rx_track_erosion_value;
static inline int rx_track_keep_terrain(void) { return rx_track_keep_terrain_value != 0; }
static inline float rx_track_erosion(void) { return rx_track_erosion_value; }
void rx_track_keep_terrain_set(int on);
void rx_track_erosion_set(float scale);
