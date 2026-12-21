/* mesh_ground_height.c -- PORT ADDITION (not original code; map_scale.h MESH GROUND, w-untamed-freeride-mesh part C).
 *
 * On a MESH GROUND track the ground is static collision (the track's "terrain parts"); the heightfield is a flat token far under
 * it. The original puts two things of the roaming on the heightfield's height that a rider then uses as ground: every node point of
 * a track definition at load (rx_track_load 00536ef0) and the Free Ride respawn point (00561650). Here those take the height of the
 * mesh ground instead: a body ray cast (PhysicsWorld_RayCastBodies 0085d360, the cast the reset placement 0043d1f0 makes for its
 * wheel probes, which finds terrain parts) straight down over (x, z). The level's collision does not exist yet when the track
 * definition loads, so its node points are seated when the roaming first uses the track (rx_ms_mesh_ground_track_ensure).
 *
 * The cast returns the first body from above: the highest ground. Untamed's free ride lines carry no heights of their own (every
 * node has one constant y), so there is nothing to choose a lower deck by; a node under a bridge or a roof lands on top of it. On a
 * world whose marker has the RESEAT bit (issue #60, map_scale.h), a run of such nodes that rises from the line and comes back down to
 * it is then seated on the floor under the roof (mg_reseat_runs), and the respawn at such a node uses that floor.
 * The SPAWN AT respawns (rx_session_spawn_at / _instant, issue #58) do have a height: rx_ms_mesh_ground_deck picks the deck by it.
 * Without MESH GROUND nothing here runs. */
#include "map_scale.h"
#include "loop_vehicle.h"
#include <stdio.h>
#include <math.h>

/* how far over the heightfield the cast starts, and how far under it it ends (ft): the worlds' ground lies 60 .. about 1,200 ft over
 * the token */
#define MG_CAST_UP   6000.0f
#define MG_CAST_DOWN 4.0f

static rx_addr mg_physics_world(void) {
    const rx_addr ctx = U32(0, 0x00a95844), game = U32(0, 0x00a946b8);
    rx_addr level = 0;
    if (!ctx || !game) return 0;
    if (U32(ctx, 0x20) && U32(U32(ctx, 0x20), 0x34) == 1) level = U32(game, 0x5a54);
    else if (U32(ctx, 0x1c) && U32(U32(ctx, 0x1c), 0x34) == 1) level = U32(game, 0x20c8);
    return level ? U32(level, 0x20134) : 0;
}

/* one body ray cast straight down over (x, z) from y0 to y1 (y0 > y1): 1 and the first body's height from above, else 0 */
static int mg_cast_down(rx_addr world, float x, float z, float y0, float y1, float* out_y) {
    const rx_addr sp0 = rx_sp();
    const rx_addr F = ((sp0 - 0x80u) & ~15u);   /* one ray (0x20: start, end) and one hit (0x30), 16-aligned, below the caller's frame */
    rx_set_sp(F);
    SF32(F, 0x00, x); SF32(F, 0x04, y0); SF32(F, 0x08, z); SF32(F, 0x0c, 1.0f);
    SF32(F, 0x10, x); SF32(F, 0x14, y1); SF32(F, 0x18, z); SF32(F, 0x1c, 1.0f);
    for (uint32_t k = 0; k < 0x30; k += 4) SU32(F, 0x20 + k, 0);
    rx_physics_world_raycast_bodies(world, F, 1, F + 0x20, 0);
    const int hit = U8(F, 0x20) != 0;
    const float y = F32(F, 0x34);
    rx_set_sp(sp0);
    if (!hit) return 0;
    *out_y = y;
    return 1;
}

int rx_ms_mesh_ground_height(float x, float z, float base_y, float* out_y) {
    if (!rx_ms_mesh_ground()) return 0;
    const rx_addr world = mg_physics_world();
    if (!world) return 0;
    float y;
    if (!mg_cast_down(world, x, z, base_y + MG_CAST_UP, base_y - MG_CAST_DOWN, &y)) return 0;
    if (!(y > base_y) || !(y < base_y + MG_CAST_UP)) return 0;
    *out_y = y;
    return 1;
}

/* SPAWN AT (issue #58): the deck a requested spot stands on. The first surface going down from MG_DECK_ABOVE over the requested height
 * (the spot's own floor: under a roof, in an alcove, on a roof), else the highest ground over (x, z) (a height given under the ground).
 * How far a cast reaches each way: MG_DECK_REACH. */
#define MG_DECK_ABOVE 4.0f
#define MG_DECK_REACH 12000.0f
int rx_ms_mesh_ground_deck(float x, float y, float z, float* out_y) {
    if (!rx_ms_mesh_ground() || !isfinite(x) || !isfinite(y) || !isfinite(z)) return 0;
    const rx_addr world = mg_physics_world();
    if (!world) return 0;
    const float top = y + MG_DECK_ABOVE;
    float g;
    if (mg_cast_down(world, x, z, top, top - MG_DECK_REACH, &g) || mg_cast_down(world, x, z, top + MG_DECK_REACH, top, &g)) { *out_y = g; return 1; }
    return 0;
}

float rx_ms_mesh_ground_snap(float x, float base_y, float z) {
    float y;
    return rx_ms_mesh_ground_height(x, z, base_y, &y) ? y : base_y;
}

/* the tracks already seated (or given up on): the block and its node memory (a reload allocates it anew) */
static struct { rx_addr block, mem; uint32_t calls, tries, done; } g_tracks[8];
static uint32_t g_track_next;

/* RESEAT (issue #60; only on a world whose marker has the bit, map_scale.h): a line through a building, a tunnel, a tent or a finish
 * arch lands on its roof, since the cast takes the highest ground (Greenfield: the supermoto lap through the two airport hangars, 51 - 58
 * ft up, and its finish arch, 80 ft: 13 nodes; the waypoint route ran under a party tent, 17 - 31 ft, until the importer's route fix,
 * UxFrLines RouteFixWorlds, took it round the tent). Along each section, a node whose centre stands
 * more than the step over the node before it starts a raised run, which ends at the first node (at most MG_RUN_MAX on) back within the
 * step of the height before the run. Every point of the run's nodes is seated again on the first surface under the line's own height
 * there (interpolated between the nodes before and after the run, + the step) when that surface lies more than the step under the roof
 * and within the step of the line's height, faces up and has room over it (a cast straight up from just over it meets nothing within the
 * step): the floor under the roof. A hill, or a bridge deck the line reaches over its banks or ramps (level with the nodes before and
 * after it), has no such floor or starts no run, and stays. The cast reads both sides of a box (a raised drawbridge leaf: its underside,
 * read from inside it, looks down) and a solid's inner faces (a rock: a face with another right over it), so neither passes for a floor.
 * The step is 10 ft of the world's own size: MAP SCALE scales the line and the collision (map_scale.h), so it scales with them
 * (rx_ms_scale), and the same nodes move at every scale. Returns the nodes seated again. */
#define MG_STEP_FT    (10.0f * rx_ms_scale())
#define MG_RUN_MAX    16
#define MG_SEC_NODES  4096
#define MG_FLOOR_NY   0.5f    /* a floor's normal points up (y over 0.5: under 60 degrees) */
#define MG_FLOOR_EPS  0.25f   /* the headroom cast starts this far over the floor */

/* one body ray cast straight along y from y0 to y1 (either way) over (x, z): 1, the first body's height from y0 and its normal's y, else 0 */
static int mg_cast_y(rx_addr world, float x, float z, float y0, float y1, float* out_y, float* out_ny) {
    const rx_addr sp0 = rx_sp();
    const rx_addr F = ((sp0 - 0x80u) & ~15u);   /* as mg_cast_down; the hit's normal at +0x40 */
    rx_set_sp(F);
    SF32(F, 0x00, x); SF32(F, 0x04, y0); SF32(F, 0x08, z); SF32(F, 0x0c, 1.0f);
    SF32(F, 0x10, x); SF32(F, 0x14, y1); SF32(F, 0x18, z); SF32(F, 0x1c, 1.0f);
    for (uint32_t k = 0; k < 0x30; k += 4) SU32(F, 0x20 + k, 0);
    rx_physics_world_raycast_bodies(world, F, 1, F + 0x20, 0);
    const int hit = U8(F, 0x20) != 0;
    const float y = F32(F, 0x34), ny = F32(F, 0x44);
    rx_set_sp(sp0);
    if (!hit) return 0;
    *out_y = y; *out_ny = ny;
    return 1;
}

static uint32_t mg_reseat_runs(rx_addr secs, int32_t ns) {
    static const uint8_t off[5] = {0x00, 0x10, 0x20, 0x30, 0x40};
    static rx_addr nd[MG_SEC_NODES];
    const float step = MG_STEP_FT;
    const rx_addr world = mg_physics_world();
    uint32_t moved = 0;
    if (!world) return 0;
    for (int32_t s = 0; s < ns && secs; s++) {
        int n = 0;
        for (rx_addr q = U32(U32(secs, 4u * (uint32_t)s), 0); q && n < MG_SEC_NODES; q = U32(q, 0x64)) nd[n++] = q;
        for (int i = 1; i < n; i++) {
            const float y0 = F32(nd[i - 1], 4);
            if (!(F32(nd[i], 4) - y0 > step)) continue;
            int j = i + 1;
            while (j < n && j - i <= MG_RUN_MAX && !(fabsf(F32(nd[j], 4) - y0) < step)) j++;
            if (j >= n || j - i > MG_RUN_MAX) continue;              /* no way back down within the run's reach: left as it is */
            /* the line's height along the run: from the node before it to the node after it, by the plan distance */
            float total = 0.0f;
            for (int k = i; k <= j; k++) total += hypotf(F32(nd[k], 0) - F32(nd[k - 1], 0), F32(nd[k], 8) - F32(nd[k - 1], 8));
            const float y1 = F32(nd[j], 4);
            float along = 0.0f;
            for (int k = i; k < j; k++) {
                along += hypotf(F32(nd[k], 0) - F32(nd[k - 1], 0), F32(nd[k], 8) - F32(nd[k - 1], 8));
                const float t = total > 0.0f ? along / total : 0.5f, yref = y0 + (y1 - y0) * t;
                for (int p = 0; p < 5; p++) {
                    float g, ny, over, ony;
                    const float x = F32(nd[k], off[p]), z = F32(nd[k], off[p] + 8), was = F32(nd[k], off[p] + 4);
                    /* the floor: the first surface down from the step over the line's height, within the step of it, the step under the roof,
                     * facing up, with nothing over it within the step */
                    if (mg_cast_y(world, x, z, yref + step, yref - step, &g, &ny) && g < was - step && fabsf(g - yref) < step && ny > MG_FLOOR_NY &&
                        !mg_cast_y(world, x, z, g + MG_FLOOR_EPS, g + step, &over, &ony)) {
                        SF32(nd[k], off[p] + 4, g);
                        if (p == 0) moved++;
                    }
                }
            }
            i = j;
        }
    }
    return moved;
}

float rx_ms_mesh_ground_respawn_y(float x, float y_top, float z, float seat_y) {
    if (!rx_ms_mesh_ground_reseat()) return y_top;
    const float step = MG_STEP_FT;
    float deck;
    if (y_top > seat_y + step && rx_ms_mesh_ground_deck(x, seat_y, z, &deck) && fabsf(deck - seat_y) < step) return deck;
    return y_top;
}

void rx_ms_mesh_ground_track_ensure(rx_addr block) {
    if (!block || !rx_ms_mesh_ground()) return;
    const rx_addr mem = U32(block, 0x320);
    if (!mem) return;
    int e = -1;
    for (int i = 0; i < 8; i++) if (g_tracks[i].block == block && g_tracks[i].mem == mem) { e = i; break; }
    if (e < 0) { e = (int)(g_track_next++ & 7u); g_tracks[e].block = block; g_tracks[e].mem = mem; g_tracks[e].calls = 0; g_tracks[e].tries = 0; g_tracks[e].done = 0; }
    if (g_tracks[e].done || g_tracks[e].tries >= 20) return;
    if (g_tracks[e].calls++ % 30u != 0) return;   /* a failed pass (no collision under any node yet) is tried again 30 calls later, 20 times */
    static const uint8_t off[5] = {0x00, 0x10, 0x20, 0x30, 0x40};
    const rx_addr secs = U32(block, 0x130);
    const int32_t ns = (int32_t)U32(block, 0x1d8);
    uint32_t hits = 0, points = 0;
    for (int32_t s = 0; s < ns && secs; s++)
        for (rx_addr n = U32(U32(secs, 4u * (uint32_t)s), 0); n; n = U32(n, 0x64))
            for (int k = 0; k < 5; k++) {
                float y;
                points++;
                if (rx_ms_mesh_ground_height(F32(n, off[k]), F32(n, off[k] + 8), F32(n, off[k] + 4), &y)) { SF32(n, off[k] + 4, y); hits++; }
            }
    g_tracks[e].tries++;
    if (hits) {
        g_tracks[e].done = 1;
        if (rx_ms_mesh_ground_reseat()) {   /* RESEAT (issue #60): nodes on a roof, a tent or an arch back on the floor under it */
            const uint32_t down = mg_reseat_runs(secs, ns);
            fprintf(stderr, "rxcore: MESH GROUND %s: %u of %u node points seated on the mesh ground; RESEAT: %u nodes off a roof\n",
                    (const char*)(rx_base + block + 0x1f0), hits, points, down);
        } else fprintf(stderr, "rxcore: MESH GROUND %s: %u of %u node points seated on the mesh ground\n", (const char*)(rx_base + block + 0x1f0), hits, points);
    }
}
