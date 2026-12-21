/* race_stuck_watch.h -- PORT ADDITION (not original code; fix-lakewood, 2026-11-21): the RACE STUCK WATCH of an imported Untamed event
 * course. See race_stuck_watch.c. Nothing here runs without the track's own "<level>-racewatch" asset (every stock level and every other
 * custom track: the original bit for bit). */
#pragma once
#include "rx_mem.h"

/* the reset reason (player +0x1170) of a stuck-watch reset: the original's are 1..9 (2 crash timer, 3 off track, 4 wrong way, 5 in place,
 * 6 reset material, 7 out of bounds, 9 reset trigger); only the challenge activity reads the field (== 2) */
#define RX_RSW_REASON 12u

/* the track's "<level>-racewatch" tdf-typed asset (the bytes TDFAsset holds: "RXRW", u32 version 1, float window s, float least progress
 * ft; little-endian), read by the event world's track load (build_activity_track.c, the event's own level on a mounted custom track);
 * 0 / bad data clears (the watch is off) */
void rx_rsw_set(rx_addr data, uint32_t size);
int  rx_rsw_on(void);
/* once a frame from RaceDriver::vf7 (race_driver_update.c 0050f620) for a racing AI driver, after its race update */
void rx_rsw_tick(rx_addr driver);
/* resets done since the watch was last set (the tools) */
uint32_t rx_rsw_resets(void);
/* WAYPOINT RESET LOOP (wp-loops): called by player_respawn (race_activity.c 00550650) when the waypoint race's respawn point (00579c70)
 * gave none, only with the marker: 1 = the rider's third reset in a row at one spot goes to the nearest node of a piece leading to his
 * next gate (pos / dir / up filled); 0 = the original's in-place reset. rx_rsw_waypoint_after: after the reset, the navigation takes that
 * piece. rx_rsw_waypoint_moves: relocations since the watch was last set (the tools) */
uint32_t rx_rsw_waypoint_respawn(rx_addr act, rx_addr p, rx_addr pos, rx_addr dir, rx_addr up);
void rx_rsw_waypoint_after(rx_addr p);
uint32_t rx_rsw_waypoint_moves(void);
/* WAYPOINT OFF TRACK (pinelakes-lake-road): with a version 2 marker, once a frame from the waypoint driver's update (waypoint_driver_update.c
 * 00516e10) while the race runs: a local rider outside the marker's corridor for its delay is reset to the race line (reason 3).
 * rx_rsw_offtrack_resets: such resets since the watch was last set (the tools) */
void rx_rsw_offtrack_tick(rx_addr driver, float dt);
uint32_t rx_rsw_offtrack_resets(void);
/* START HOLD (pinelakes-lake-road): with a version 2 marker, from the waypoint driver's update every frame (its activity state): while the
 * race has not started (state < 2) rx_rsw_start_hold() is 1 and bike_sim.c holds both brakes of every bike at 1.0 */
void rx_rsw_start_hold_update(rx_addr driver, uint32_t state);
int  rx_rsw_start_hold(void);
