/* roam_course.c -- PORT ADDITION (not original code; map_scale.h MESH GROUND, w-untamed-freeride-mesh part I).
 *
 * On an imported Untamed free ride world the roaming AI riders (BehaviorRoamWorld, race_beh2_roam_world.c) follow Untamed's free ride
 * line to an event's start; the track has none of the events. The importer (UxFrLines.cs) adds each event's own race line to the free
 * ride line as further sections, flagged with the event's bit like the free ride sections that lead there, so the original's choice of
 * a section (0052f0e0: the nearest node within 200 ft that the rider heads toward) puts a rider that arrives at an event onto the course
 * and the original follow (0052f510) rides it, a chute leading into a lap by the section's own next link. What the original cannot do is
 * added here:
 *  - a course line marks its sections RX_RC_COURSE; at the end of one (the follow finds no next node and no linked section) the rider
 *    goes on to another area (0052ed50, as the original does when it cannot start an activity), instead of choosing the course again
 *    (rx_rc_section_end, from the follow states of 0052fcf0);
 *  - a closed lap (RX_RC_LOOP) that a rider joined past its first node is ridden on from the first node to where he joined, so every
 *    rider rides one whole lap (rx_rc_tick / rx_rc_section_end);
 *  - the original never sends a rider to a Waypoint Race area (0052ed50 skips type 6); with the waypoint race's course line on the track
 *    it may (rx_rc_has_course, race_beh2_perform_init.c);
 *  - a stuck watchdog (rx_rc_watchdog, from the Free Ride driver's update 0050c070, which runs even while the stuck recovery
 *    BehaviorFixForwardProgress claims the frame and the roaming's own update is skipped): an AI rider that has moved less than 105 ft in a 15 s
 *    window (under walking pace: at a wall, rocking, crawling, or wrecking at the same spot again and again) is put back on its line by the original reset (00550800, whose point is the Free Ride respawn 00561650 at the rider's section /
 *    node, on the mesh ground) four nodes on along its line; one with no target section is first given the nearest node of a section that
 *    leads to its target area;
 *  - a drowned AI rider with no target section gets no point from the Free Ride respawn (00561650 returns 0 without one), so the respawn
 *    (00550650) puts it back where its vehicle last stood safely (+0x200): the water's edge it rode in from, facing the water, so it drowns
 *    again and again until the watchdog moves it. 00561650 now first gives it the nearest line node on dry ground (rx_rc_drowned_target)
 *    and puts it there. A drowned AI rider whose target node itself lies under water (a line through water deeper than a bike rides) was
 *    put back on that node, drowned again at once and was put back again every few frames until the watchdog moved it; 00561650 now
 *    first moves its target on along its line to the first dry node (rx_rc_drowned_node, issue #64).
 *  - the original's area choice (0052f0e0) takes nodes that its own target test (0052f4a0) drops the next frame (a line more than 15 ft
 *    over the rider, which the choice's level test lets through past about 50 ft), so a rider under a course was given such a node and
 *    lost it again every frame or two; such a node is not chosen (rx_rc_choice_ok, issue #61).
 * And the terrain-rise probes of the "hold off to the side" states read the mesh ground (waypoint_navigation_probe.c calls
 * rx_rc_probe_ground). A human rider is never touched (his roaming update is off and every function here returns for him). Without
 * MESH GROUND none of this runs. */
#include "roam_course.h"
#include "map_scale.h"
#include "race_beh2_extern.h"
#include "loop_vehicle.h"
#include "world_node.h"

#define RC_SLOTS      32
#define RC_STUCK_FT   105.0f  /* less than this in RC_STUCK_S (7 ft/s: over the 4 to 5 ft/s of a rider backing up in the stuck recovery for good): stuck */
#define RC_SKIP       4
#define RC_STUCK_S    15.0f
#define RC_MAX_NODES  4096
/* the long watchdog: a rider whose net move over RC_LONG_S stays under RC_LONG_FT, whatever the 15 s watchdog did meanwhile (put back on
 * its line where it sticks again, or rocking and sliding over more than RC_STUCK_FT within each window), is put down at a free ride start
 * at least RC_START_AWAY_FT from where it stuck and sent to a new target area */
#define RC_LONG_S        60.0f
#define RC_LONG_FT       150.0f
#define RC_START_AWAY_FT 300.0f

typedef struct {
    rx_addr beh, sec, area;         /* the course section of the current run, the target area it was ridden for */
    rx_addr last;                   /* the target node last seen and its index (a cache: the follow moves one node at a time) */
    int last_idx, best, seen_n, nodes, wrapped, losses;
    uint8_t seen[RC_MAX_NODES / 8];  /* the course's nodes the rider has been given as targets in this run */
    float ax, az, t_anchor;
    float lx, lz, t_long;           /* the long watchdog's window */
    int to_start, repick;           /* the next respawn goes to a free ride start; then a new target area */
} rc_rider;
static rc_rider g_rc[RC_SLOTS];
static uint32_t g_rc_next, g_rc_stats[5], g_rc_long;

void rx_rc_stats(uint32_t out[5]) { for (int i = 0; i < 5; i++) out[i] = g_rc_stats[i]; }

static rc_rider* rc_of(rx_addr beh) {
    for (int i = 0; i < RC_SLOTS; i++) if (g_rc[i].beh == beh) return &g_rc[i];
    rc_rider* r = &g_rc[g_rc_next++ % RC_SLOTS];
    memset(r, 0, sizeof *r);
    r->beh = beh;
    r->t_anchor = -1.0f;
    r->t_long = -1.0f;
    return r;
}

#define RC_DRIVER(b)  U32((b), 8)
#define RC_PLAYER(b)  U32(RC_DRIVER(b), 0x74)
#define RC_VEHICLE(b) U32(RC_PLAYER(b), 0x1ac)
#define RC_CLOCK(b)   F32(RC_DRIVER(b), 0x130)

static uint32_t rc_kind(rx_addr sec) { return sec ? U32(sec, 0x118) : 0; }
static int rc_index(rx_addr sec, rx_addr node) { int i = 0; for (rx_addr n = U32(sec, 0); n; n = U32(n, 0x64), i++) if (n == node) return i; return -1; }
static rx_addr rc_node_at(rx_addr sec, int idx) { rx_addr n = U32(sec, 0); for (int i = 0; n && i < idx; i++) n = U32(n, 0x64); return n; }

/* the course line is done: the rider goes on to another area (the caller clears the target, or the original state 1 / 3 code does) */
static uint32_t g_rc_done[4][3];   /* by event (national, supermoto, waypoint, opencross) and how: whole lap, the section's end, given up */
void rx_rc_course_stats(uint32_t out[12]) { for (int i = 0; i < 12; i++) out[i] = g_rc_done[i / 3][i % 3]; }
static void rc_course_done(rx_addr beh, rc_rider* r, rx_addr sec, int how) {
    const uint32_t k = rc_kind(sec);
    const int ev = (k & 0x800) ? 0 : (k & 0x20) ? 1 : (k & 0x100) ? 2 : (k & 0x400) ? 3 : -1;
    if (ev >= 0) g_rc_done[ev][how]++;
    r->sec = 0; r->area = 0;
    g_rc_stats[0]++;
    RACE_CORE_CALL(1, (void)rx_behavior_roam_world_pick_area(beh));
}
static void rc_course_done_now(rx_addr beh, rc_rider* r, rx_addr sec, int how) {
    rc_course_done(beh, r, sec, how);
    SF32(beh, 0x6c, RC_CLOCK(beh) + F32(beh, 0x68));
    SU32(beh, 0x30, 0); SU32(beh, 0x34, 0); SU32(beh, 0xc, 4);
}

/* a lap run lost (see rx_rc_tick): the target back on the run's lap, at the first node of the next RC_AHEAD past the furthest reached that
 * lies within RC_LEVEL_FT of the rider's height, ridden to (state 0); with none (a fall left the rider under the line) the original reset
 * (00550800) puts it down at the next node; the RC_LOSSES-th loss gives the lap up */
#define RC_AHEAD    40
#define RC_LEVEL_FT 12.0f
#define RC_LOSSES   5
static void rc_lost(rx_addr beh, rc_rider* r) {
    const rx_addr sec = r->sec;
    if (++r->losses >= RC_LOSSES) { g_rc_stats[4]++; rc_course_done_now(beh, r, sec, 2); return; }
    const rx_addr v = RC_VEHICLE(beh);
    const float y = F32(v, 0xc4);
    rx_addr first = rc_node_at(sec, r->best + 1), pick = 0;
    if (!first) first = U32(sec, 0);
    int k = 0;
    for (rx_addr n = first; n && k < RC_AHEAD; n = U32(n, 0x64), k++)
        if (fabsf(F32(n, 4) - y) < RC_LEVEL_FT) { pick = n; break; }
    int reset = 0;
    if (!pick) { pick = first; k = 0; reset = 1; }
    SU32(beh, 0x30, sec); SU32(beh, 0x34, pick); SU32(beh, 0xc, 0); SF32(beh, 0x6c, RC_CLOCK(beh));
    r->last = 0;
    for (int i = r->best + 1; i <= r->best + k && i < RC_MAX_NODES; i++)   /* the nodes passed over count as ridden */
        if (i >= 0 && !(r->seen[i >> 3] & (1u << (i & 7)))) { r->seen[i >> 3] |= (uint8_t)(1u << (i & 7)); r->seen_n++; }
    r->best += k;
    if (reset && !(F32(RC_PLAYER(beh), 0x116c) > 0.0f)) { g_rc_stats[2]++; RACE_CORE_CALL(0, rx_player_reset_to_track(RC_PLAYER(beh))); }
}

void rx_rc_tick(rx_addr beh) {
    if (!rx_ms_mesh_ground() || !RC_DRIVER(beh) || !RC_PLAYER(beh) || !RC_VEHICLE(beh)) return;
    const rx_addr player = RC_PLAYER(beh);
    if (!U32(player, 0x10)) return;                                   /* an AI rider only */
    rc_rider* r = rc_of(beh);
    const rx_addr sec = U32(beh, 0x30);
    rx_addr node = U32(beh, 0x34);
    if (r->sec && U32(beh, 0x10) != r->area) r->sec = 0;            /* another target area: the run is over */
    if (!sec || !node || !(rc_kind(sec) & RX_RC_COURSE)) return;
    if (r->sec != sec) {
        r->sec = sec; r->area = U32(beh, 0x10); r->last = 0; r->best = -1; r->seen_n = 0; r->wrapped = 0; r->losses = 0;
        r->nodes = 0;
        for (rx_addr n = U32(sec, 0); n; n = U32(n, 0x64)) r->nodes++;
        memset(r->seen, 0, sizeof r->seen);
    }
    int idx = node == r->last ? r->last_idx : r->last && node == U32(r->last, 0x64) ? r->last_idx + 1 : rc_index(sec, node);
    if (idx < 0) return;
    if (r->best >= 0 && idx < r->best - 3 && (rc_kind(sec) & RX_RC_LOOP)) {
        /* the rider lost its lap (a fall left it more than 15 ft under the line and the original dropped the target, 0052f4a0) and the
         * original's choice put it back on the lap behind the furthest node it had reached (where the line crosses itself): back on at
         * the first node past the furthest reached that lies near its height, else put down there by the original reset (rc_lost) */
        rc_lost(beh, r);
        return;
    }
    r->last = node; r->last_idx = idx;
    if (idx < RC_MAX_NODES && !(r->seen[idx >> 3] & (1u << (idx & 7)))) { r->seen[idx >> 3] |= (uint8_t)(1u << (idx & 7)); r->seen_n++; }
    if (idx > r->best) r->best = idx;
    /* a closed lap is done when the rider has had 95 % of its nodes as targets (it joined at any node and went round) */
    if ((rc_kind(sec) & RX_RC_LOOP) && r->seen_n * 100 >= r->nodes * 95) rc_course_done_now(beh, r, sec, 0);
}

/* the nearest node, over the line's sections that suit the rider's vehicle (section +0x18 + 4 * (kind + 4 * class) bit 0) and lead to its
 * target area (0052efa0), else over every section that suits the vehicle: the section and node into the behaviour's target */
static int rc_nearest_line_node(rx_addr beh) {
    const rx_addr track = U32(RC_DRIVER(beh), 0x10), v = RC_VEHICLE(beh);
    if (!track) return 0;
    const uint32_t k = U32(v, 0x198) + 4u * U32(v, 0x194);
    const float x = F32(v, 0xc0), y = F32(v, 0xc4), z = F32(v, 0xc8);
    for (int pass = 0; pass < 2; pass++) {
        rx_addr bs = 0, bn = 0; float bd = 3.4e38f;
        for (int32_t i = 0; i < I32(track, 0x1d8); i++) {
            const rx_addr sec = U32(U32(track, 0x130), 4u * (uint32_t)i);
            if (!(U8(sec, 0x18 + 4 * k) & 1)) continue;
            if (pass == 0) { uint32_t m; RACE_CORE_CALL(1, m = rx_roam_area_matches(beh, sec)); if (!m) continue; }
            for (rx_addr n = U32(sec, 0); n; n = U32(n, 0x64)) {
                const float dx = F32(n, 0) - x, dy = F32(n, 4) - y, dz = F32(n, 8) - z, d = dx * dx + dy * dy + dz * dz;
                if (d < bd) { bd = d; bs = sec; bn = n; }
            }
        }
        if (bs) { SU32(beh, 0x30, bs); SU32(beh, 0x34, bn); SU32(beh, 0xc, 0); SF32(beh, 0x6c, RC_CLOCK(beh)); return 1; }
    }
    return 0;
}

/* a point more than `depth` under the highest water surface over it (the water set 007efef0, as the vehicles' water code reads it) */
static int rc_under_water(float x, float y, float z, float depth) {
    const rx_addr sp0 = rx_sp(), P = (sp0 - 0x40u) & ~15u;   /* the query point, below the caller's frame */
    SF32(P, 0, x); SF32(P, 4, y); SF32(P, 8, z); SF32(P, 0xc, 1.0f);
    rx_set_sp(P - 8u);                                         /* as a call pushes its argument and the return address */
    const uint32_t found = rx_world_water_set_height(0x00d72aacu, P);
    const float wy = F32(P, 4);
    rx_set_sp(sp0);
    return found && wy - y > depth;
}

/* rc_nearest_line_node's choice (the sections that suit the rider's vehicle and lead to its target area, else every section that suits the
 * vehicle), over the nodes a respawn may use (no "no respawn" flag, node +0x68 + 4 * (kind + 4 * class) bit 1, as 00561650 reads it) whose point
 * is not more than 1 ft (at MAP SCALE) under water */
static int rc_nearest_dry_node(rx_addr beh) {
    const rx_addr track = U32(RC_DRIVER(beh), 0x10), v = RC_VEHICLE(beh);
    if (!track) return 0;
    const uint32_t k = U32(v, 0x198) + 4u * U32(v, 0x194);
    const float x = F32(v, 0xc0), y = F32(v, 0xc4), z = F32(v, 0xc8), depth = 1.0f * rx_ms_scale();
    for (int pass = 0; pass < 2; pass++) {
        rx_addr bs = 0, bn = 0; float bd = 3.4e38f;
        for (int32_t i = 0; i < I32(track, 0x1d8); i++) {
            const rx_addr sec = U32(U32(track, 0x130), 4u * (uint32_t)i);
            if (!(U8(sec, 0x18 + 4 * k) & 1)) continue;
            if (pass == 0) { uint32_t m; RACE_CORE_CALL(1, m = rx_roam_area_matches(beh, sec)); if (!m) continue; }
            for (rx_addr n = U32(sec, 0); n; n = U32(n, 0x64)) {
                if (U8(n, 0x68 + 4 * k) & 2) continue;
                const float dx = F32(n, 0) - x, dy = F32(n, 4) - y, dz = F32(n, 8) - z, d = dx * dx + dy * dy + dz * dz;
                if (d < bd && !rc_under_water(F32(n, 0), F32(n, 4), F32(n, 8), depth)) { bd = d; bs = sec; bn = n; }
            }
        }
        if (bs) { SU32(beh, 0x30, bs); SU32(beh, 0x34, bn); SU32(beh, 0xc, 0); SF32(beh, 0x6c, RC_CLOCK(beh)); return 1; }
    }
    return 0;
}

int rx_rc_drowned_target(rx_addr player, rx_addr beh) {
    if (!rx_ms_mesh_ground() || !player || !beh || !U32(player, 0x10)) return 0;            /* an AI rider on MESH GROUND only */
    if (U32(beh, 0x30) || !RC_DRIVER(beh) || RC_PLAYER(beh) != player || !RC_VEHICLE(beh)) return 0;
    if (!U32(RC_VEHICLE(beh), 0x1314)) return 0;                                               /* drowned (the water code's flag) */
    return rc_nearest_dry_node(beh);
}

/* A drowned AI rider (the water code's flag, vehicle +0x1314) whose target node lies more than 1 ft (at MAP SCALE) under water: the Free
 * Ride respawn (00561650) put it down on that node, under water, where it drowned again at once and was put down there again every three
 * frames until the watchdog moved it on 15 s later (issue #64: Lakewood's opencross laps share ten nodes 6.6 - 20.8 ft under LW_Lake05's
 * east arm, 1,395 - 2,369 such respawns per 3-minute run). Its target moves on along its section to the first node a respawn may use
 * (no "no respawn" flag, node +0x68 + 4 * (kind + 4 * class) bit 1, as 00561650 reads it) that is not under water, a lap going on at its
 * first node and a section with a next link at that section's first node, as the watchdog's skip goes; with none ahead, the nearest dry
 * node of the line (rc_nearest_dry_node). 1 when the target moved. */
int rx_rc_drowned_node(rx_addr player, rx_addr beh) {
    if (!rx_ms_mesh_ground() || !player || !beh || !U32(player, 0x10)) return 0;                 /* an AI rider on MESH GROUND only */
    if (!U32(beh, 0x30) || !U32(beh, 0x34) || !RC_DRIVER(beh) || RC_PLAYER(beh) != player || !RC_VEHICLE(beh)) return 0;
    const rx_addr v = RC_VEHICLE(beh);
    if (!U32(v, 0x1314)) return 0;                                                               /* drowned */
    const float depth = 1.0f * rx_ms_scale();
    const rx_addr n0 = U32(beh, 0x34);
    if (!rc_under_water(F32(n0, 0), F32(n0, 4), F32(n0, 8), depth)) return 0;                    /* its node is dry: the respawn as before */
    const uint32_t k = U32(v, 0x198) + 4u * U32(v, 0x194);
    rx_addr sec = U32(beh, 0x30), n = n0;
    for (int i = 0; i < RC_MAX_NODES; i++) {
        rx_addr next = U32(n, 0x64);
        if (!next) {
            if (rc_kind(sec) & RX_RC_LOOP) next = U32(sec, 0);
            else if (U32(sec, 0x10) && U32(U32(sec, 8), 0) && U32(U32(U32(sec, 8), 0), 0)) { sec = U32(U32(sec, 8), 0); next = U32(sec, 0); }
            else break;
        }
        n = next;
        if (n == n0) break;
        if (!(U8(n, 0x68 + 4 * k) & 2) && !rc_under_water(F32(n, 0), F32(n, 4), F32(n, 8), depth)) { SU32(beh, 0x30, sec); SU32(beh, 0x34, n); return 1; }
    }
    return rc_nearest_dry_node(beh);
}

void rx_rc_watchdog(rx_addr driver) {
    if (!rx_ms_mesh_ground() || !driver) return;
    rx_addr beh;
    RACE_CORE_CALL(1, beh = rx_driver_roam_behavior(driver));
    if (!beh || !U32(beh, 4) || !RC_PLAYER(beh) || !RC_VEHICLE(beh)) return;
    const rx_addr player = RC_PLAYER(beh);
    if (!U32(player, 0x10)) return;                                   /* an AI rider only */
    rc_rider* r = rc_of(beh);
    const rx_addr v = RC_VEHICLE(beh);
    const float x = F32(v, 0xc0), z = F32(v, 0xc8), now = RC_CLOCK(beh);
    const int resetting = F32(player, 0x116c) > 0.0f;
    /* back from a long-watchdog respawn at a free ride start: a new target area from there (as a rider with no line, below) */
    if (r->repick && !resetting) {
        r->repick = 0;
        RACE_CORE_CALL(1, (void)rx_behavior_roam_world_pick_area(beh));
        SU32(beh, 0xc, 4);
        r->ax = x; r->az = z; r->t_anchor = now; r->lx = x; r->lz = z; r->t_long = now;
        return;
    }
    /* the long window (the owner's rule, 2026-11-30: a rider stuck for a minute goes back to a spawn point) */
    if (r->t_long < 0.0f || now < r->t_long) { r->lx = x; r->lz = z; r->t_long = now; }
    else if (now - r->t_long >= RC_LONG_S && !resetting) {
        const float lmoved = hypotf(x - r->lx, z - r->lz);
        r->lx = x; r->lz = z; r->t_long = now;
        if (lmoved < RC_LONG_FT && !r->to_start) {
            r->to_start = 1;
            r->ax = x; r->az = z; r->t_anchor = now;
            g_rc_stats[2]++; g_rc_long++;
            RACE_CORE_CALL(0, rx_player_reset_to_track(player));
            return;
        }
    }
    /* the net move over a fixed window: a rider pushing at a wall, rocking, crawling up a bank or falling and being put back at the
     * same spot again and again stays within RC_STUCK_FT of where the window began */
    if (r->t_anchor < 0.0f || now < r->t_anchor) { r->ax = x; r->az = z; r->t_anchor = now; return; }
    if (now - r->t_anchor < RC_STUCK_S) return;
    const float moved = hypotf(x - r->ax, z - r->az);
    r->ax = x; r->az = z; r->t_anchor = now;
    if (moved >= RC_STUCK_FT || F32(player, 0x116c) > 0.0f) return;
    /* no line to go back to: the nearest node of a section that leads to its target (else of any section) becomes its target */
    if ((!U32(beh, 0x30) || !U32(beh, 0x34)) && !rc_nearest_line_node(beh)) {
        g_rc_stats[3]++;
        RACE_CORE_CALL(1, (void)rx_behavior_roam_world_pick_area(beh));
        SU32(beh, 0xc, 4);
        return;
    }
    /* past the spot it stuck at: the target RC_SKIP nodes on along its section (a respawn at the same node would put it back on the
     * wall, or facing the drop it fell from) */
    for (int k = 0; k < RC_SKIP; k++) {
        const rx_addr sec = U32(beh, 0x30), next = U32(U32(beh, 0x34), 0x64);
        if (next) { SU32(beh, 0x34, next); continue; }
        /* the section's end: a lap goes on at its first node, a section with a next link at that section's first node */
        if (rc_kind(sec) & RX_RC_LOOP) { SU32(beh, 0x34, U32(sec, 0)); continue; }
        if (U32(sec, 0x10) && U32(U32(sec, 8), 0) && U32(U32(U32(sec, 8), 0), 0)) {
            const rx_addr to = U32(U32(sec, 8), 0);
            SU32(beh, 0x30, to); SU32(beh, 0x34, U32(to, 0));
            continue;
        }
        break;
    }
    g_rc_stats[2]++;
    /* the original reset (00550800): the activity's respawn point, the Free Ride's 00561650 at the target section / node */
    RACE_CORE_CALL(0, rx_player_reset_to_track(player));
}

int rx_rc_start_respawn(rx_addr act, rx_addr player, rx_addr beh, rx_addr pos, rx_addr dir, rx_addr up) {
    if (!rx_ms_mesh_ground() || !act || !player || !beh || !U32(player, 0x10)) return 0;
    rc_rider* r = 0;
    for (int i = 0; i < RC_SLOTS; i++) if (g_rc[i].beh == beh) { r = &g_rc[i]; break; }
    if (!r || !r->to_start) return 0;
    r->to_start = 0;
    /* where it stuck: the vehicle, else the long window's anchor */
    const rx_addr v = U32(player, 0x1ac);
    const float sx = v ? F32(v, 0xc0) : r->lx, sz = v ? F32(v, 0xc8) : r->lz;
    /* the activity's twelve start slots (00560cd0: A + 0x340 + 0x30 k, position, direction at +0x10): the riders put back go round
     * them, skipping the ones near the stuck spot */
    int pick = -1;
    for (int j = 0; j < 12 && pick < 0; j++) {
        const int k = (int)((g_rc_long + (uint32_t)j) % 12u);
        const rx_addr d = act + 0x340 + 0x30u * (uint32_t)k;
        if (hypotf(F32(d, 0) - sx, F32(d, 8) - sz) >= RC_START_AWAY_FT) pick = k;
    }
    if (pick < 0) pick = (int)(g_rc_long % 12u);
    const rx_addr d = act + 0x340 + 0x30u * (uint32_t)pick;
    for (uint32_t i = 0; i < 3; i++) SU32(pos, 4 * i, U32(d, 4 * i));
    for (uint32_t i = 0; i < 3; i++) SU32(dir, 4 * i, U32(d, 0x10 + 4 * i));
    SU32(up, 0, 0); SU32(up, 4, 0x3f800000); SU32(up, 8, 0);
    r->repick = 1;
    return 1;
}

uint32_t rx_rc_long_resets(void) { return g_rc_long; }

int rx_rc_has_course(rx_addr track, uint32_t bit) {
    if (!rx_ms_mesh_ground() || !track || !U32(track, 0x130)) return 0;
    for (int32_t i = 0; i < I32(track, 0x1d8); i++) {
        const uint32_t kind = U32(U32(U32(track, 0x130), 4u * (uint32_t)i), 0x118);
        if ((kind & RX_RC_COURSE) && (kind & bit)) return 1;
    }
    return 0;
}

/* The original's area choice (0052f0e0) keeps a node whose segment lies level with the rider within about 17 deg (the unit offset to the
 * rider's projection on it: y under 0.3), while its target test (0052f4a0) drops a target whose line, projected from the node's previous
 * one, lies more than 15 ft over the rider. Past about 50 ft the choice takes nodes the test drops: the rider got such a node, lost it the
 * next frame, and the choice gave it the next one, round and round (issue #61, Sutherlin Valley: a rider in the valley under the
 * opencross ridge was given nodes 17 - 54 ft over it, 10 of its 11 dropped targets in two minutes; 110 of the 123 course starts of the
 * audit's 3-minute run were given up within 1 s, and every free ride world had the loop). On MESH GROUND a candidate the test would drop
 * is not chosen: the test itself is asked, with the candidate set as the target for the call. */
int rx_rc_choice_ok(rx_addr beh, rx_addr area, rx_addr node) {
    if (!rx_ms_mesh_ground() || !RC_DRIVER(beh) || !RC_PLAYER(beh) || !RC_VEHICLE(beh) || !U32(RC_PLAYER(beh), 0x10)) return 1;
    const uint32_t a0 = U32(beh, 0x30), n0 = U32(beh, 0x34);
    SU32(beh, 0x30, area); SU32(beh, 0x34, node);
    uint32_t ok;
    RACE_CORE_CALL(0, ok = rx_roam_target_ok(beh));
    SU32(beh, 0x30, a0); SU32(beh, 0x34, n0);
    return ok != 0;
}

int rx_rc_section_end(rx_addr beh) {
    if (!rx_ms_mesh_ground()) return 0;
    const rx_addr sec = U32(beh, 0x30);
    const uint32_t kind = rc_kind(sec);
    if (!(kind & RX_RC_COURSE)) return 0;
    rc_rider* r = rc_of(beh);
    if ((kind & RX_RC_LOOP) && r->sec == sec && !r->wrapped && r->seen_n * 100 < r->nodes * 95) {
        /* the end of a lap the rider joined past its start: on from the lap's first node (the furthest reached starts again) */
        r->wrapped = 1; r->best = -1; r->last = 0;
        g_rc_stats[1]++;
        SU32(beh, 0x34, U32(sec, 0));
        return 1;
    }
    rc_course_done(beh, r, sec, 1);
    return 0;
}

/* the level's physics world (as mesh_ground_height.c finds it) */
static rx_addr rc_physics_world(void) {
    const rx_addr ctx = U32(0, 0x00a95844), game = U32(0, 0x00a946b8);
    rx_addr level = 0;
    if (!ctx || !game) return 0;
    if (U32(ctx, 0x20) && U32(U32(ctx, 0x20), 0x34) == 1) level = U32(game, 0x5a54);
    else if (U32(ctx, 0x1c) && U32(U32(ctx, 0x1c), 0x34) == 1) level = U32(game, 0x20c8);
    return level ? U32(level, 0x20134) : 0;
}

int rx_rc_probe_ground(float x, float y, float z, float* out) {
    if (!rx_ms_mesh_ground()) return 0;
    const rx_addr world = rc_physics_world();
    if (!world) return 0;
    const float up = 150.0f, down = 250.0f;   /* a probe step: the highest ground from 150 ft over the last step's height to 250 ft under it */
    const rx_addr sp0 = rx_sp();
    const rx_addr F = ((sp0 - 0x80u) & ~15u);
    rx_set_sp(F);
    SF32(F, 0x00, x); SF32(F, 0x04, y + up); SF32(F, 0x08, z); SF32(F, 0x0c, 1.0f);
    SF32(F, 0x10, x); SF32(F, 0x14, y - down); SF32(F, 0x18, z); SF32(F, 0x1c, 1.0f);
    for (uint32_t k = 0; k < 0x30; k += 4) SU32(F, 0x20 + k, 0);
    rx_physics_world_raycast_bodies(world, F, 1, F + 0x20, 0);
    const int hit = U8(F, 0x20) != 0;
    const float h = F32(F, 0x34);
    rx_set_sp(sp0);
    if (!hit || !(h > y - down) || !(h < y + up)) return 0;
    *out = h;
    return 1;
}
