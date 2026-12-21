/* roam_course.h -- PORT ADDITION (not original code; w-untamed-freeride-mesh part I): the roaming riders of a MESH GROUND Free Ride ride
 * the events' own race lines. See roam_course.c. Nothing here runs without MESH GROUND (map_scale.h rx_ms_mesh_ground). */
#pragma once
#include "rx_mem.h"

/* section kind bits (tdf field 17, section +0x118) the importer (UxFrLines.cs) sets on the course lines it adds to a free ride line,
 * beside the event's own bit: a course line, and a closed lap */
#define RX_RC_COURSE 0x40000000u
#define RX_RC_LOOP   0x20000000u

/* once a frame from BehaviorRoamWorld's update (0052fcf0), after the line is seated: the course bookkeeping (where a rider joined a lap,
 * the lap's end after going round) */
void rx_rc_tick(rx_addr beh);
/* once a frame from the Free Ride driver's update (0050c070; it runs while another behaviour, such as the stuck recovery
 * BehaviorFixForwardProgress, claims the frame and the roaming's update does not run): an AI rider that has moved less than 50 ft in a 15 s
 * window is put back on its line, four nodes on, by the original reset 00550800 (with no target section first given the nearest node of a section that leads to
 * its target area) */
void rx_rc_watchdog(rx_addr driver);
/* the Free Ride respawn (00561650) of an AI rider the long watchdog sent back (no net 150 ft in 60 s): one of the activity's free ride start
 * slots at least 300 ft from where it stuck into pos / dir / up (1); it then takes a new target area. 0 for every other respawn */
int rx_rc_start_respawn(rx_addr act, rx_addr player, rx_addr beh, rx_addr pos, rx_addr dir, rx_addr up);
/* how many riders the long watchdog sent back to a start (also counted in the watchdog resets of rx_rc_stats) */
uint32_t rx_rc_long_resets(void);
/* the Free Ride respawn (00561650) of a drowned AI rider (vehicle +0x1314) with no target section: the nearest line node on dry ground becomes
 * its target (1), so the respawn puts it there instead of back at the water's edge it drowned from */
int rx_rc_drowned_target(rx_addr player, rx_addr beh);
/* the Free Ride respawn (00561650) of a drowned AI rider whose target node lies under water: its target moves on along its line to the first
 * dry node a respawn may use (1), so the respawn does not put it back in the water it drowned in (issue #64) */
int rx_rc_drowned_node(rx_addr player, rx_addr beh);
/* the follow states (1 / 3) found no next node: 1 when the rider goes on (a lap joined past its start continues at the lap's first node),
 * 0 to let the original go on (and at the end of a course line the rider has been sent to another area first) */
int rx_rc_section_end(rx_addr beh);
/* the area choice (0052f0e0) asks it of every candidate node: 0 when the original's target test (0052f4a0) would drop that node as the
 * target at once (its line more than 15 ft over the rider), so it is not chosen; 1 otherwise, and always without MESH GROUND */
int rx_rc_choice_ok(rx_addr beh, rx_addr area, rx_addr node);
/* the terrain-rise probes (00516590 / 005166e0) on MESH GROUND: the ground's height at (x, z) near the height y: 1 and *out when found */
int rx_rc_probe_ground(float x, float y, float z, float* out);
/* MESH GROUND only: the track block (a loaded tdf: sections +0x130, count +0x1d8) has a course section with the event bit `bit` */
int rx_rc_has_course(rx_addr track, uint32_t bit);
/* counts for the tools: courses done, laps taken on round past their end, watchdog resets, watchdog area changes, courses given up */
void rx_rc_stats(uint32_t out[5]);
/* courses done, by event (national, supermoto, waypoint, opencross) x how (95 % of a lap ridden, the end of the section reached, given up) */
void rx_rc_course_stats(uint32_t out[12]);
