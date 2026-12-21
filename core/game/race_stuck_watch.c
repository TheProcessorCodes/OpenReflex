/* race_stuck_watch.c -- PORT ADDITION (not original code; fix-lakewood, 2026-11-21).
 *
 * The original engine puts a racing rider back on the course only when he is wrecked (the crash timer, Player_UpdateCrashResetTimer
 * 0054ee00 -> 00550650, reason 2), off the course (RuleOfftrackTimePenalty 0051b130 -> 005507a0, reason 3), riding the wrong way
 * (RuleBackwards 00519990 -> 00550800, reason 4: only once he has gone 60 ft back along the course, or at its start), over a reset
 * material (00550b70, reason 6), out of the terrain's box (00550a20, reason 7) or in a reset trigger (00550cc0, reason 9). The AI's stuck
 * recovery (BehaviorFixForwardProgress 00523570) only steers away and backs up; it never resets. So an AI wedged on a prop or on parts
 * broken off the machines in the MIDDLE of the course, not wrecked, inside the corridor and facing the right way, rocks there for the
 * rest of the race (an imported Untamed opencross course: one rider 587 s until the race's time limit).
 *
 * The watch: on a track that ships the marker "<level>-racewatch" (the importer writes it for Untamed's supermoto / opencross courses
 * only), every racing AI rider (never a human, never a remote player) whose progress ALONG THE COURSE (the driver's track place: the
 * section / node RuleTrackAdvance 0051d400 keeps, plus the vehicle's position along its segment) stays under the asset's least progress
 * over the asset's window is reset to the course by the original's reset 00550800 (the activity's respawn point vf19 00569010: the
 * driver's node, past nodes flagged no-respawn, a quarter of the course's width to the side the rider is on), the reason then set to
 * RX_RSW_REASON; his stuck recovery's manoeuvre is ended (the fields the behaviour clears itself when a manoeuvre ends), so he does not
 * reverse out of the respawn into a wrong-way reset. The window starts again after any reset, while wrecked, and whenever the rider is
 * not racing (before the start, finished, the race not in progress). Without the asset every function returns at once: the original
 * bit for bit. */
#include "race.h"
#include "race_extern.h"
#include "race_stuck_watch.h"
#include "race_beh2.h"              /* rx_driver_behavior_14: the waypoint navigation */
#include "world_misc.h"             /* rx_world_group_rider_index */
#include "world_board_handlers.h"   /* rx_terrain_for_scene */
#include "fx.h"                     /* rx_fx_terrain_registry */
#include "phys_terrain.h"           /* phys_terrain_base_height_at */
#include "map_scale.h"              /* rx_ms_scale: the corridor follows MAP SCALE */
#include <math.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>

#define RSW_SLOTS     32
#define RSW_MAX_STEPS 4096

static int g_rsw_on;
static float g_rsw_window, g_rsw_min;
static uint32_t g_rsw_resets, g_rsw_next;
typedef struct {
    rx_addr driver;
    rx_addr sec, node;     /* the driver's track place when the window began */
    float along, t0;       /* the vehicle's distance along that node's segment then; the window's start (driver clock); t0 < 0: none */
} rsw_rider;
static rsw_rider g_rsw[RSW_SLOTS];
static void rsw_wp_clear(void);
static void rsw_off_set(rx_addr data, uint32_t size);

void rx_rsw_set(rx_addr data, uint32_t size) {
    g_rsw_on = 0;
    memset(g_rsw, 0, sizeof g_rsw);
    g_rsw_next = 0; g_rsw_resets = 0;
    rsw_wp_clear();
    rsw_off_set(0, 0);
    if (!data || size < 16 || U32(data, 0) != 0x57525852u /* "RXRW" */ || (U32(data, 4) != 1 && U32(data, 4) != 2)) return;
    const float w = F32(data, 8), m = F32(data, 12);
    if (!(w >= 5.0f && w <= 600.0f) || !(m >= 1.0f && m <= 2000.0f)) return;
    g_rsw_window = w; g_rsw_min = m; g_rsw_on = 1;
    if (U32(data, 4) == 2) rsw_off_set(data, size);     /* version 2: + the WAYPOINT OFF TRACK corridor (the end of this file) */
}
int rx_rsw_on(void) { return g_rsw_on; }
uint32_t rx_rsw_resets(void) { return g_rsw_resets; }

static rsw_rider* rsw_of(rx_addr d) {
    for (int i = 0; i < RSW_SLOTS; i++) if (g_rsw[i].driver == d) return &g_rsw[i];
    rsw_rider* r = &g_rsw[g_rsw_next++ % RSW_SLOTS];
    memset(r, 0, sizeof *r);
    r->driver = d; r->t0 = -1.0f;
    return r;
}

/* the vehicle's distance along the node's segment (its direction +0x50 / +0x58 in the ground plane), clamped to the segment's length +0x4f0 */
static float rsw_along(rx_addr node, float x, float z) {
    const float dx = F32(node, 0x50), dz = F32(node, 0x58), l = hypotf(dx, dz);
    if (!(l > 1e-6f)) return 0.0f;
    float t = ((x - F32(node, 0)) * dx + (z - F32(node, 8)) * dz) / l;
    const float len = F32(node, 0x4f0);
    if (t < 0.0f) t = 0.0f;
    if (len > 0.0f && t > len) t = len;
    return t;
}

/* the course length from the start of node `a` (section `sec`) on to the start of node `c`, following each node's next (+0x64) and at a
 * section's end its first next section (+8 / +0x10, as RuleTrackAdvance goes on for a section without forks); -1 when `c` is not met
 * within `limit` ft (further on, on another fork, or behind) */
static float rsw_course_between(rx_addr sec, rx_addr a, rx_addr c, float limit) {
    float sum = 0.0f;
    rx_addr n = a;
    for (int k = 0; k < RSW_MAX_STEPS && n; k++) {
        if (n == c) return sum;
        sum += F32(n, 0x4f0);
        if (sum > limit) return -1.0f;
        rx_addr next = U32(n, 0x64);
        if (!next) {
            if (!sec || I32(sec, 0x10) <= 0 || !U32(sec, 8)) return -1.0f;
            sec = U32(U32(sec, 8), 0);
            next = sec ? U32(sec, 0) : 0;
        }
        n = next;
    }
    return -1.0f;
}

void rx_rsw_tick(rx_addr d) {
    if (!g_rsw_on || !d) return;
    const rx_addr player = U32(d, 0x74);
    if (!player || U32(player, 0x10) != 1 || U32(player, 0x908) != 0) return;     /* an AI rider of this machine only */
    rsw_rider* r = rsw_of(d);
    const rx_addr veh = U32(player, 0x1ac), act = U32(player, 0x94);
    const rx_addr sec = U32(d, 0x14), node = U32(d, 0x18);
    const float now = F32(d, 0x130);
    /* not racing, finished, being reset, wrecked or without a track place: the window starts again */
    if (!veh || !act || U32(act, 0x21c) != 2 || U32(d, 0x138) != 2 || U32(d, 0x70) != 0 || U32(d, 0x10f4) != 0 ||
        F32(player, 0x116c) > 0.0f || U32(veh, 0x280) != 0 || !sec || !node) { r->t0 = -1.0f; return; }
    const float x = F32(veh, 0xc0), z = F32(veh, 0xc8);
    if (r->t0 < 0.0f || now < r->t0) { r->sec = sec; r->node = node; r->along = rsw_along(node, x, z); r->t0 = now; return; }
    if (now - r->t0 < g_rsw_window) return;
    const float between = rsw_course_between(r->sec, r->node, node, g_rsw_min + 4000.0f);
    const float made = between < 0.0f ? g_rsw_min + 4000.0f : between + rsw_along(node, x, z) - r->along;
    const float t0 = r->t0;
    r->sec = sec; r->node = node; r->along = rsw_along(node, x, z); r->t0 = now;
    if (made >= g_rsw_min) return;
    /* stuck: the original's reset to the course (00550800: the activity's respawn point), then the stuck recovery's manoeuvre ended */
    /* whether it ran: 005501f0 stores the reset point at +0x1180 and, for an AI, finishes the reset at once (+0x116c back to 0), so a
     * marker in the stored point's x tells (overwritten when the reset ran, put back when there was no respawn point) */
    const uint32_t keep_x = U32(player, 0x1180), keep_reason = U32(player, 0x1170);
    SU32(player, 0x1180, 0x7fc0deadu);
    RACE_CORE_CALL(0, rx_player_reset_to_track(player));
    if (U32(player, 0x1180) == 0x7fc0deadu) {      /* no respawn point: nothing moved; the next window tries again */
        SU32(player, 0x1180, keep_x); SU32(player, 0x1170, keep_reason);
        return;
    }
    SU32(player, 0x1170, RX_RSW_REASON);
    rx_addr b;
    RACE_CORE_CALL(1, b = rx_driver_fix_progress_behavior(d));
    if (b) {
        SU32(b, 0x14, 0); SU32(b, 0x18, 0); SF32(b, 0x1c, 0.0f); SF32(b, 0x20, 0.0f);
        SU32(b, 0x50, 0); SU32(b, 0x54, 0); SU32(b, 0x58, 0);
        SF32(d, 0x3cc, 0.0f);
    }
    g_rsw_resets++;
    if (g_rsw_resets <= 64)
        fprintf(stderr, "rxcore: RACE STUCK WATCH: an AI made %.0f ft along the course in %.0f s at (%.0f, %.0f): reset to the course\n",
                (double)made, (double)(now - t0), (double)x, (double)z);
    r->t0 = -1.0f;
}

/* ---- WAYPOINT RESET LOOP (PORT ADDITION, wp-loops 2026-11-21) ----------------------
 *
 * The original waypoint race resets a crashed rider where he was: its respawn point (activity vf19 00579c70) gives the navigation's
 * node only when that node is flagged no-respawn, otherwise 00550650 takes the vehicle's last reset point (+0x200 / +0x210, kept by
 * Player_UpdateResetPoint 0054eee0 wherever the ground probe finds a spot that is not within 5 ft of reset terrain, zone value 7). Stock
 * FR_Alpine has no reset terrain at all (its FrictionZones hold 1 / 2 / 4 only) and its route avoids its water, so the in-place reset is
 * harmless there. On an imported Untamed waypoint race the free legs between the gates cross rivers, gorges, banks and bridges: a rider
 * whose last reset point lies in a river (drowned again at once), at the foot of a wall he cannot climb, or against a bridge's wall is
 * reset onto the same spot for ever (Sutherlin 651 resets in a row, Greenfield 188, Split Oak 10).
 *
 * The addition, only with the track's "<level>-racewatch" marker (the importer writes it for Untamed's event courses only) and only on
 * the waypoint race's own in-place fallback: when a rider's (an AI's; a local human's only while drowned) third reset in a row lands within
 * RSW_WP_SPOT ft of the first, he is reset
 * instead at the nearest node (not flagged no-respawn for his vehicle class) of a piece of the race line that leads to his next gate
 * (the navigation's own candidate filter: not a chute, not linked-from, allowed for the class, field 42 == the gate's slot), placed as
 * the original's flagged-node respawn places him (the node's x / z, the terrain's base height, the node's direction, up), and his
 * navigation follows that piece from that node. A later loop at that node takes the piece's next node. No piece within RSW_WP_REACH ft
 * (or none for that gate): the original's in-place reset. Every stock level and every other custom track: never called. */
#define RSW_WP_SPOT  20.0f
#define RSW_WP_COUNT 3
#define RSW_WP_REACH 1500.0f
typedef struct {
    rx_addr player;
    float x, z;            /* the in-place reset point the run started at */
    int count;             /* resets in a row within RSW_WP_SPOT of it */
    rx_addr moved_node;    /* the node the last relocation used (0: none) */
    float mx, mz;
    rx_addr nav, sec, node; int pending;   /* the navigation to point at the piece once the reset has run */
} rsw_wp;
static rsw_wp g_rsw_wp[RSW_SLOTS];
static uint32_t g_rsw_wp_next, g_rsw_wp_moves;
static void rsw_wp_clear(void) { memset(g_rsw_wp, 0, sizeof g_rsw_wp); g_rsw_wp_next = 0; g_rsw_wp_moves = 0; }

static rsw_wp* rsw_wp_of(rx_addr p) {
    for (int i = 0; i < RSW_SLOTS; i++) if (g_rsw_wp[i].player == p) return &g_rsw_wp[i];
    rsw_wp* r = &g_rsw_wp[g_rsw_wp_next++ % RSW_SLOTS];
    memset(r, 0, sizeof *r);
    r->player = p;
    return r;
}

/* the next node after `n` along its section and on into the section's first next section (0 at the end of the line) */
static rx_addr rsw_wp_next_node(rx_addr* sec, rx_addr n) {
    rx_addr next = U32(n, 0x64);
    if (next) return next;
    if (!*sec || I32(*sec, 0x10) <= 0 || !U32(*sec, 8)) return 0;
    *sec = U32(U32(*sec, 8), 0);
    return *sec ? U32(*sec, 0) : 0;
}

uint32_t rx_rsw_waypoint_respawn(rx_addr act, rx_addr p, rx_addr pos, rx_addr dir, rx_addr up) {
    if (!g_rsw_on || !act || !p) return 0;
    const rx_addr v = U32(p, 0x1ac);
    if (!v || U32(p, 0x908)) return 0;                     /* not a remote player */
    rsw_wp* r = rsw_wp_of(p);
    r->pending = 0;
    /* a human only while drowned (+0x1314): a human who keeps failing at one spot is his own business, one reset under water for ever is not */
    const int ai = U32(p, 0x10) == 1;
    if (!ai && !U32(v, 0x1314)) { r->count = 0; return 0; }
    const float x = F32(v, 0x200), z = F32(v, 0x208);
    if (r->count > 0 && hypotf(x - r->x, z - r->z) < RSW_WP_SPOT) r->count++;
    else { r->count = 1; r->x = x; r->z = z; }
    if (r->count < RSW_WP_COUNT) return 0;
    /* the rider's driver (as 00579c70 finds it) and his next gate */
    int32_t index;
    RACE_CORE_CALL(0, index = rx_world_group_rider_index(act, p));
    if (index < 0) return 0;
    const rx_addr d = U32(U32(act, U32(p, 0x908) ? 0x27c : 0x268), 4u * (uint32_t)index);
    const int32_t gates = I32(act, 0xff074);
    if (!d || gates <= 0 || !U32(d, 0x10)) return 0;
    if (I32(d, 0x10d4) >= gates - 1) { r->count = 0; return 0; }   /* finished (the last gate passed): the original's reset */
    const int32_t target = (int32_t)((I32(d, 0x10d4) + 1) % gates);
    const uint32_t type = U32(v, 0x198) + U32(v, 0x194) * 4u, flag = 0x68u + 4u * type;
    rx_addr best = 0, best_sec = 0; float best_d = RSW_WP_REACH;
    /* a loop at the node the last relocation used: that piece's next unflagged node */
    if (r->moved_node && hypotf(x - r->mx, z - r->mz) < RSW_WP_SPOT) {
        rx_addr sec = 0;
        const rx_addr blk = U32(d, 0x10);
        for (int32_t i = 0; i < I32(blk, 0x1d8) && !sec; i++) {
            const rx_addr s = U32(U32(blk, 0x130), 4u * (uint32_t)i);
            for (rx_addr n = U32(s, 0); n; n = U32(n, 0x64)) if (n == r->moved_node) { sec = s; break; }
        }
        rx_addr n = r->moved_node;
        for (int k = 0; sec && k < RSW_MAX_STEPS; k++) {
            n = rsw_wp_next_node(&sec, n);
            if (!n) break;
            if (!(U8(n, flag) & 2) && hypotf(F32(n, 0) - x, F32(n, 8) - z) >= RSW_WP_SPOT) { best = n; best_sec = sec; break; }
        }
    }
    if (!best) {
        const rx_addr blk = U32(d, 0x10);
        for (int32_t i = 0; i < I32(blk, 0x1d8); i++) {
            const rx_addr s = U32(U32(blk, 0x130), 4u * (uint32_t)i);
            if (!s || U32(s, 0x14) || (U8(s, 0x118) & 4) || !(U8(s, 0x18 + type * 4u) & 1) || I32(s, 0x11c) != target) continue;
            int k = 0;
            for (rx_addr n = U32(s, 0); n && k < RSW_MAX_STEPS; n = U32(n, 0x64), k++) {
                if (U8(n, flag) & 2) continue;
                const float dd = hypotf(F32(n, 0) - x, F32(n, 8) - z);
                if (dd < best_d) { best_d = dd; best = n; best_sec = s; }
            }
        }
    }
    if (!best) return 0;
    /* placed as 00579c70 places a rider on a flagged node: the node's x / z, its height + 5 then the terrain's base height, its direction */
    SF32(pos, 0, F32(best, 0)); SF32(pos, 4, F32(best, 4) + 5.0f); SF32(pos, 8, F32(best, 8));
    const rx_addr scene = U32(U32(act, 0x234), 0x20138);
    rx_addr registry, terrain;
    RACE_CORE_CALL(0, registry = rx_fx_terrain_registry());
    RACE_CORE_CALL(0, terrain = rx_terrain_for_scene(registry, scene));
    if (terrain) { uint32_t edx = 0; RACE_CORE_CALL(1, (void)phys_terrain_base_height_at(terrain, pos, &edx)); }
    for (uint32_t i = 0; i < 12; i += 4) SF32(dir, i, F32(best, 0x50 + i));
    SF32(up, 0, 0.0f); SF32(up, 4, 1.0f); SF32(up, 8, 0.0f);
    rx_addr nav;
    RACE_CORE_CALL(1, nav = rx_driver_behavior_14(d));
    r->nav = nav; r->sec = best_sec; r->node = best; r->pending = nav != 0;
    r->moved_node = best; r->mx = F32(best, 0); r->mz = F32(best, 8);
    r->count = 0;
    g_rsw_wp_moves++;
    if (g_rsw_wp_moves <= 64)
        fprintf(stderr, "rxcore: WAYPOINT RESET LOOP: %s reset %d times at (%.0f, %.0f) is reset at the race line (%.0f, %.0f), %.0f ft away, heading for gate slot %d\n",
                ai ? "an AI" : "a drowned human", RSW_WP_COUNT, (double)x, (double)z, (double)F32(best, 0), (double)F32(best, 8), (double)hypotf(F32(best, 0) - x, F32(best, 8) - z), (int)target);
    return 1;
}

void rx_rsw_waypoint_after(rx_addr p) {
    if (!g_rsw_on || !p) return;
    for (int i = 0; i < RSW_SLOTS; i++) {
        rsw_wp* r = &g_rsw_wp[i];
        if (r->player != p || !r->pending) continue;
        r->pending = 0;
        /* the navigation takes the piece from that node as its own reselect does (0052e060: section, node, the clock + its delay,
         * state 0: it seeks the node, then follows the piece) */
        SU32(r->nav, 0xa4, r->sec); SU32(r->nav, 0xa8, r->node);
        SF32(r->nav, 0xe0, F32(U32(r->nav, 8), 0x130) + F32(r->nav, 0xdc)); SU32(r->nav, 0xc, 0);
    }
}
uint32_t rx_rsw_waypoint_moves(void) { return g_rsw_wp_moves; }

/* ---- WAYPOINT OFF TRACK (PORT ADDITION, pinelakes-lake-road 2026-12-01) --------------------------------------------------------------
 *
 * The original waypoint race has no off-track rule (its driver binds the free ride and advance rules, waypoint_driver_rules.c): a rider
 * may leave the road anywhere, and only the gates' order counts. An authored run whose owner wants a strict boundary (Untamed's Pine Lakes
 * lake road: yellow stakes 10 ft outside the road's edges, "the off track boundaries should be very strict") ships version 2 of the
 * "-racewatch" marker: after version 1's fields, float delay (s), u32 count, count x (x, z, left half width, right half width) in the
 * track's frame along the run in travel order (the importer's UxAuthored.OfftrackCorridor). Every racing rider of this machine (a local
 * human or an AI; never a remote player, never before the start or after the finish, never while a reset runs) whose vehicle centre lies
 * outside that corridor (beyond the left or right half width from the polyline, measured on the segment nearest the rider's last place
 * on it) for `delay` seconds in a row is reset onto the race line where it left the corridor: the nearest node of a piece leading to the
 * rider's next gate (the WAYPOINT RESET LOOP's own search and placement), the navigation following that piece; reason 3 (the original's
 * off-track reason). An AI that keeps leaving at one place is put a few nodes further on each time (no reset loop). Without version 2
 * nothing here runs. */
#define RSW_OFF_LOCAL   40          /* segments searched each side of the rider's last segment */
#define RSW_OFF_LOST_FT 120.0f      /* nearer than this on the local search, else the whole corridor */
#define RSW_OFF_REPEAT_SEGS 4       /* a reset within this many segments of the last one counts as a repeat */
#define RSW_OFF_STEP_NODES 3        /* nodes further on per repeat (an AI only) */
static float g_rsw_off_delay;
static uint32_t g_rsw_off_n, g_rsw_off_resets;
static float* g_rsw_off;            /* x, z, hl, hr per point */
typedef struct { rx_addr player; int seg, last_in, rep_seg, repeat; float t_out; } rsw_off_rider;
static rsw_off_rider g_rsw_offr[RSW_SLOTS];
static uint32_t g_rsw_offr_next;

static int g_rsw_hold, g_rsw_hold_n, g_rsw_hold_logged;
static void rsw_off_set(rx_addr data, uint32_t size) {
    free(g_rsw_off); g_rsw_off = 0; g_rsw_off_n = 0; g_rsw_off_resets = 0; g_rsw_off_delay = 0.0f;
    memset(g_rsw_offr, 0, sizeof g_rsw_offr); g_rsw_offr_next = 0;
    g_rsw_hold = 0; g_rsw_hold_n = 0; g_rsw_hold_logged = 0;
    if (!data || size < 24) return;
    const float delay = F32(data, 16); const uint32_t n = U32(data, 20);
    if (!(delay >= 0.0f && delay <= 30.0f) || n < 2 || n > 100000 || size < 24u + 16u * n) return;
    g_rsw_off = (float*)malloc(16u * n);
    if (!g_rsw_off) return;
    /* MAP SCALE: the corridor is the event level's own data in the level's feet (scaled about the world origin with the world, as the
     * track region); 1 = as written */
    const float k = rx_ms_scale();
    for (uint32_t i = 0; i < 4u * n; i++) g_rsw_off[i] = F32(data, 24 + 4 * i) * k;
    g_rsw_off_n = n; g_rsw_off_delay = delay;
    fprintf(stderr, "rxcore: WAYPOINT OFF TRACK: a %u-point corridor, a rider outside it for %.2f s is reset to the race line\n", n, (double)delay);
}
uint32_t rx_rsw_offtrack_resets(void) { return g_rsw_off_resets; }

static rsw_off_rider* rsw_off_of(rx_addr p) {
    for (int i = 0; i < RSW_SLOTS; i++) if (g_rsw_offr[i].player == p) return &g_rsw_offr[i];
    rsw_off_rider* r = &g_rsw_offr[g_rsw_offr_next++ % RSW_SLOTS];
    memset(r, 0, sizeof *r);
    r->player = p; r->seg = -1; r->last_in = -1; r->rep_seg = -1000;
    return r;
}

/* distance from (x, z) to segment i, its parameter t and the signed lateral offset (+ = left of the travel) */
static float rsw_off_seg(int i, float x, float z, float* t_out, float* lat_out) {
    const float* a = g_rsw_off + 4 * i; const float* b = a + 4;
    const float dx = b[0] - a[0], dz = b[1] - a[1], l2 = dx * dx + dz * dz;
    float t = l2 > 1e-6f ? ((x - a[0]) * dx + (z - a[1]) * dz) / l2 : 0.0f;
    if (t < 0.0f) t = 0.0f;
    if (t > 1.0f) t = 1.0f;
    const float px = a[0] + t * dx, pz = a[1] + t * dz, l = sqrtf(l2);
    *t_out = t;
    *lat_out = l > 1e-3f ? ((x - a[0]) * (-dz) + (z - a[1]) * dx) / l : 0.0f;
    return hypotf(x - px, z - pz);
}

/* ---- START HOLD (PORT ADDITION, pinelakes-lake-road 2026-12-01) ----------------------------------------------------------------------
 * A waypoint race starts without a gate (gateless_race_start.c): nothing holds the riders on their grid spots. The bike's own brake hold
 * (the input block's latch +0x38, bike_sim.c) is cleared by any throttle, and even with both brakes on a bike on a sloping grid
 * slides back (Pine Lakes lake road, below the lodge: ~1 ft/s, 7 ft over the countdown). With a version 2 marker (an authored run), until the race runs
 * (activity state below 2) both brakes of every bike read 1.0 whatever the rider presses and its bodies' ground-plane velocity is zeroed (bike_sim.c
 * bike_start_hold): the riders may rev, the bikes stay put (0.08 ft at most over the countdown). Logged once at the green light: how far any rider moved during the hold. */
typedef struct { rx_addr driver; float x, z, moved; } rsw_hold_rider;
static rsw_hold_rider g_rsw_holdr[RSW_SLOTS];
int rx_rsw_start_hold(void) { return g_rsw_hold; }
void rx_rsw_start_hold_update(rx_addr d, uint32_t state) {
    if (!g_rsw_on || !g_rsw_off) { g_rsw_hold = 0; return; }
    const rx_addr p = d ? U32(d, 0x74) : 0, v = p ? U32(p, 0x1ac) : 0;
    if (state < 2) {
        g_rsw_hold = 1; g_rsw_hold_logged = 0;
        if (!v || state != 1) return;          /* measured over the countdown (state 1; the grid is placed in state 0) */
        const float x = F32(v, 0xc0), z = F32(v, 0xc8);
        for (int i = 0; i < g_rsw_hold_n; i++)
            if (g_rsw_holdr[i].driver == d) { const float m = hypotf(x - g_rsw_holdr[i].x, z - g_rsw_holdr[i].z); if (m > g_rsw_holdr[i].moved) g_rsw_holdr[i].moved = m; return; }
        if (g_rsw_hold_n < RSW_SLOTS) { rsw_hold_rider* r = &g_rsw_holdr[g_rsw_hold_n++]; r->driver = d; r->x = x; r->z = z; r->moved = 0.0f; }
        return;
    }
    if (g_rsw_hold && !g_rsw_hold_logged) {
        float most = 0.0f; for (int i = 0; i < g_rsw_hold_n; i++) if (g_rsw_holdr[i].moved > most) most = g_rsw_holdr[i].moved;
        fprintf(stderr, "rxcore: START HOLD: released at the start; %d riders held, the most any moved during the countdown %.2f ft\n", g_rsw_hold_n, (double)most);
        g_rsw_hold_logged = 1; g_rsw_hold_n = 0;
    }
    g_rsw_hold = 0;
}

/* the nearest node (not flagged no-respawn for the vehicle's class) of a piece leading to the driver's next gate, then `step` nodes on */
static rx_addr rsw_off_node(rx_addr d, rx_addr v, float x, float z, int step, rx_addr* sec_out) {
    const rx_addr act = U32(U32(d, 0x74), 0x94);
    const int32_t gates = I32(act, 0xff074);
    if (gates <= 0 || !U32(d, 0x10)) return 0;
    const int32_t target = (int32_t)((I32(d, 0x10d4) + 1) % gates);
    const uint32_t type = U32(v, 0x198) + U32(v, 0x194) * 4u, flag = 0x68u + 4u * type;
    rx_addr best = 0, best_sec = 0; float best_d = RSW_WP_REACH;
    const rx_addr blk = U32(d, 0x10);
    for (int32_t i = 0; i < I32(blk, 0x1d8); i++) {
        const rx_addr s = U32(U32(blk, 0x130), 4u * (uint32_t)i);
        if (!s || U32(s, 0x14) || (U8(s, 0x118) & 4) || !(U8(s, 0x18 + type * 4u) & 1) || I32(s, 0x11c) != target) continue;
        int k = 0;
        for (rx_addr n = U32(s, 0); n && k < RSW_MAX_STEPS; n = U32(n, 0x64), k++) {
            if (U8(n, flag) & 2) continue;
            const float dd = hypotf(F32(n, 0) - x, F32(n, 8) - z);
            if (dd < best_d) { best_d = dd; best = n; best_sec = s; }
        }
    }
    for (int k = 0; best && k < step; k++) {
        rx_addr sec = best_sec, n = rsw_wp_next_node(&sec, best);
        if (!n) break;
        best = n; best_sec = sec;
    }
    *sec_out = best_sec;
    return best;
}

void rx_rsw_offtrack_tick(rx_addr d, float dt) {
    if (!g_rsw_on || !g_rsw_off || !d) return;
    const rx_addr p = U32(d, 0x74);
    if (!p || U32(p, 0x908) || U32(p, 0x10) > 1) return;                 /* a local human or an AI of this machine */
    const rx_addr v = U32(p, 0x1ac), act = U32(p, 0x94);
    rsw_off_rider* r = rsw_off_of(p);
    if (!v || !act || U32(act, 0x21c) != 2 || F32(p, 0x116c) > 0.0f) { r->t_out = 0.0f; return; }
    const int32_t gates = I32(act, 0xff074);
    if (gates <= 0 || I32(d, 0x10d4) >= gates - 1) { r->t_out = 0.0f; return; }   /* finished */
    const float x = F32(v, 0xc0), z = F32(v, 0xc8);
    const int segs = (int)g_rsw_off_n - 1;
    int best = -1; float bd = 1e30f, bt = 0.0f, blat = 0.0f;
    if (r->seg >= 0) {
        const int lo = r->seg - RSW_OFF_LOCAL < 0 ? 0 : r->seg - RSW_OFF_LOCAL, hi = r->seg + RSW_OFF_LOCAL >= segs ? segs - 1 : r->seg + RSW_OFF_LOCAL;
        for (int i = lo; i <= hi; i++) { float t, lat; const float dd = rsw_off_seg(i, x, z, &t, &lat); if (dd < bd) { bd = dd; best = i; bt = t; blat = lat; } }
    }
    if (best < 0 || bd > RSW_OFF_LOST_FT) {
        bd = 1e30f; best = -1;
        for (int i = 0; i < segs; i++) { float t, lat; const float dd = rsw_off_seg(i, x, z, &t, &lat); if (dd < bd) { bd = dd; best = i; bt = t; blat = lat; } }
    }
    if (best < 0) return;
    r->seg = best;
    const float* a = g_rsw_off + 4 * best; const float* b = a + 4;
    const float hl = a[2] + bt * (b[2] - a[2]), hr = a[3] + bt * (b[3] - a[3]);
    if (blat <= hl && -blat <= hr) { r->last_in = best; r->t_out = 0.0f; return; }
    r->t_out += dt;
    if (r->t_out < g_rsw_off_delay) return;
    /* off the track: back onto the race line where the rider left the corridor */
    const int at = r->last_in >= 0 ? r->last_in : best;
    const int ai = U32(p, 0x10) == 1;
    if (ai && at - r->rep_seg <= RSW_OFF_REPEAT_SEGS && at - r->rep_seg >= -RSW_OFF_REPEAT_SEGS) r->repeat++; else r->repeat = 0;
    r->rep_seg = at;
    rx_addr sec = 0;
    const rx_addr node = rsw_off_node(d, v, g_rsw_off[4 * at], g_rsw_off[4 * at + 1], ai ? r->repeat * RSW_OFF_STEP_NODES : 0, &sec);
    if (!node) { r->t_out = 0.0f; return; }
    RACE_FRAME16_ENTER(F, 0x30);
    const rx_addr pos = F + 0x10, dir = F, up = F + 0x20;
    SF32(pos, 0, F32(node, 0)); SF32(pos, 4, F32(node, 4) + 5.0f); SF32(pos, 8, F32(node, 8));
    const rx_addr scene = U32(U32(act, 0x234), 0x20138);
    rx_addr registry, terrain;
    RACE_CORE_CALL(0, registry = rx_fx_terrain_registry());
    RACE_CORE_CALL(0, terrain = rx_terrain_for_scene(registry, scene));
    if (terrain) { uint32_t edx = 0; RACE_CORE_CALL(1, (void)phys_terrain_base_height_at(terrain, pos, &edx)); }
    for (uint32_t i = 0; i < 12; i += 4) SF32(dir, i, F32(node, 0x50 + i));
    SF32(up, 0, 0.0f); SF32(up, 4, 1.0f); SF32(up, 8, 0.0f);
    rx_addr nav;
    RACE_CORE_CALL(1, nav = rx_driver_behavior_14(d));
    rsw_wp* w = rsw_wp_of(p);
    w->nav = nav; w->sec = sec; w->node = node; w->pending = nav != 0;
    RACE_CORE_CALL(1, rx_player_reset_to(p, pos, dir));
    RACE_FRAME16_LEAVE(F);
    rx_rsw_waypoint_after(p);
    SU32(p, 0x1170, 3u);
    g_rsw_off_resets++;
    if (g_rsw_off_resets <= 200)
        fprintf(stderr, "rxcore: WAYPOINT OFF TRACK: %s at (%.0f, %.0f), %.1f ft %s of the line (limit %.1f), reset to the race line (%.0f, %.0f)%s\n",
                ai ? "an AI" : "a human", (double)x, (double)z, (double)fabsf(blat), blat > 0 ? "left" : "right", (double)(blat > 0 ? hl : hr),
                (double)F32(node, 0), (double)F32(node, 8), r->repeat ? " (moved on: a repeat)" : "");
    r->t_out = 0.0f; r->seg = at;
}
