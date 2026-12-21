/* build_scene_anim_untamed.c -- the three animated entity classes the PC executable keeps from MX vs ATV Untamed and no stock Reflex level
 * uses (w-untamed-freeride-mesh part H, 2026-11-20; read from the disassembly of MXReflex.exe, hand transliterations, not lifted code):
 *
 *   0x1053 AnimEntitySplineWithStopLogic (0x8a0 bytes; factory 004051d9 -> ctor 006bc090; vtables 0x0095f9cc / 0x0095fa4c / 0x0095fa8c):
 *          a spline loop (006ba570 / 006ba690) that stops for riders. vf5 006bc0d0, vf19 006bc240, the start-of-activity list of the other
 *          stop-logic entities on the same spline 006bc170 (called by the activity entities' start 00557fe0 at 005581e5).
 *   0x1054 AnimEntityProximity (0x770 bytes; factory 004051f5 -> ctor 006b8d90, already in build_scene_anim_roaming.c; vtables 0x0095f5ac /
 *          0x0095f62c / 0x0095f66c): an animal that plays its idle loop and switches to its "proximity" animation (vultures: fly off) when a
 *          rider comes within ProximityDistance. vf5 006b8e50, vf19 006b95e0, the rider test 006b99e0, sdtor 006b8de0.
 *   0x1056 AirAnimalSoaring (0x7c0 bytes; factory 00405250: the AnimEntitySingleAnimLoop ctor 006b9ad0 then vtables 0x00960c6c / 0x00960cec /
 *          0x00960d2c): a bird circling its start point (CircleRadius, a slow radius wobble of 5 %, DiveAmount up and down, Speed / radius
 *          radians per frame), its animation speed rising and falling with the dive. vf5 006cecf0, vf19 006cf1b0.
 *
 * The other slots of the three vtables are the CharacterEntity / spline loop / single loop ones the core already has (vf20 006bb3c0 and
 * 006ba220 are only reached through the scene's +0x28 list, which none of the three joins).
 *
 * AUDIO BOUNDARY (build_boundary_audio.h): the classes' sound objects (AnimEntityProximity +0x388 from a SoundAsset that is not
 * "Editor_Default", the SoundActions lists 006b91c0 / 006b9d50) are not made; the host plays no sound from the core. Untamed's entities name
 * "Editor_Default" and no SoundActions.
 *
 * PORT ADDITIONS (labelled where they are):
 *   - AnimEntitySplineWithStopLogic::vf19 builds its world matrix in +0x850 and never hands it to the entity (the PC executable has no
 *     caller of vf16 for this class; no stock level has one, so the vehicle would stand still at its load position). The port hands the
 *     matrix over as the spline loop's job does at the same point (006bb32a).
 *   - the stop-logic entities that are cells of one model (the importer cuts a large model into cells, each an entity on the same spline
 *     copy with the same start) move as one: the first cell drives the others and they are not in its list of vehicles to stop behind;
 *     and the importer's turned copies of one road ("<spline>_s<k>") count as the same spline for that list.
 *   - MESH GROUND (map_scale.h): the ground the stop-logic vehicles, the proximity animals locked to the terrain and the land animals
 *     (fx_animal.c) follow is the mesh ground under them (a short body ray cast), not the token heightfield 60 ft below.
 *   - THE FAR ROAD and THE WHEELS (issue #58, 2026-11-21; ut_road below): properties only the Untamed importer writes on a stop-logic
 *     vehicle. "FarRoadFromN" / "FarRoadToN" (N 1 .. 8, spline times): a stretch of its road that runs over the world's far models, drawn
 *     only, where the spline's own height is the surface that is seen; there the vehicle keeps that height instead of the mesh ground's.
 *     "WheelRadius" (ft): its model keeps wheel nodes (VehicleWheel...), turned by the distance driven. "WheelLift" (ft): how far its
 *     tyres reach under the model's origin; the vehicle is raised by that along its up axis. A vehicle without them is as before.
 * With none of these entities in a level nothing here runs: every stock level and every other custom track is the original. */
#include "build_scene_int.h"
#include "build_rider.h"
#include "build_alloc.h"
#include "anim.h"
#include "anim_ik.h"
#include "anim_scenario.h"
#include "crt.h"
#include "world_veh.h"
#include "world_rider.h"
#include "world_node.h"
#include "world_board_handlers.h"
#include "phys_terrain.h"
#include "map_scale.h"
#include "loop_vehicle.h"
#include "loop_platform.h"
#include <math.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

/* ---------------------------------------------------------------------------------------------------------------------------- helpers */

#define G_GAME    0x00a946b8u
#define G_CTX     0x00a95844u
#define TER_LIST  0x009e30d4u

/* the world of the entity's scene (the inlined test of every vf19 here): [ctx + 0x20] -> game + 0x5a54, [ctx + 0x1c] -> game + 0x20c8 */
static int ut_world_running(rx_addr e) {
    const rx_addr ctx = U32(0, G_CTX), scene = U32(e, 0x10);
    rx_addr w = 0;
    if (scene == U32(ctx, 0x20)) w = U32(U32(0, G_GAME), 0x5a54);
    else if (scene == U32(ctx, 0x1c)) w = U32(U32(0, G_GAME), 0x20c8);
    if (!w) return 0;   /* the original reads [0 + 0x20014]: no entity of these classes lives outside the two scenes */
    return U32(w, 0x20014) == 0 && U32(U32(ctx, 0x10), 0xc) == 0;
}
static uint32_t ut_frame(void) { return U32(U32(U32(0, G_CTX), 0x10), 0x54); }

/* the terrain of the entity's scene (the inlined search of 006bc9a7 .. / 0042d960 over the list 0x009e30d4, its lazy init) */
static rx_addr ut_terrain(rx_addr e) {
    if ((U32(0, 0x009e30e0) & 1) == 0) { SU32(0, 0x009e30e0, U32(0, 0x009e30e0) | 1); SU32(0, 0x009e30dc, 0); }
    const uint32_t n = U32(0, 0x009e30dc);
    for (uint32_t i = 0; i < n; i++) {
        const rx_addr t = U32(TER_LIST, 4 * i);
        if (t && U32(e, 0x10) == U32(t, 0x44a8)) return t;
    }
    return 0;
}

/* a 3-vector of the guest */
static void v3_get(rx_addr a, float v[3]) { v[0] = F32(a, 0); v[1] = F32(a, 4); v[2] = F32(a, 8); }
static void v3_put(rx_addr a, const float v[3]) { SF32(a, 0, v[0]); SF32(a, 4, v[1]); SF32(a, 8, v[2]); }

/* vf17 / vf15 / vf16 of an object into / from guest memory */
static void ut_pos(rx_addr o, rx_addr out) { uint32_t a = out; scene_vcall(o, 0x44, 1, &a); }
static void ut_matrix(rx_addr o, rx_addr out) { uint32_t a = out; scene_vcall(o, 0x3c, 1, &a); }
static void ut_set_matrix(rx_addr o, rx_addr m) { uint32_t a = m; scene_vcall(o, 0x40, 1, &a); }

/* the polynomial of 0x935d3c .. 0x935d50 at u = pi - (|x| mod 2 pi): about cos(u) = -cos(x) (AirAnimalSoaring::vf19's inlined cosine) */
static float ut_kcos(float x) {
    float w = fabsf(x);                                                   /* Float_Abs_Thunk 00401000 */
    w = w - (float)(int32_t)(w * 0.15915493667125702f) * 6.2831854820251465f;
    const float u = 3.1415927410125732f - w, s = u * u, s2 = s * s;
    const float a = s * F32(0, 0x00935d50) + F32(0, 0x00935d48);
    const float b = s * F32(0, 0x00935d44) + F32(0, 0x00935d4c);
    const float c = s * F32(0, 0x00935d40) + F32(0, 0x00935d3c);
    return (a * s2 + b) * s2 + c;
}

/* PORT ADDITION (MESH GROUND): the mesh ground under (x, z) between y_top and y_bottom: a body ray cast down (as mesh_ground_height.c, but
 * short, so a vehicle under a bridge keeps its road). Returns 1 with the height and the up-facing unit normal of the ground hit. */
static rx_addr ut_physics_world(void) {
    const rx_addr ctx = U32(0, G_CTX), game = U32(0, G_GAME);
    rx_addr level = 0;
    if (!ctx || !game) return 0;
    if (U32(ctx, 0x20) && U32(U32(ctx, 0x20), 0x34) == 1) level = U32(game, 0x5a54);
    else if (U32(ctx, 0x1c) && U32(U32(ctx, 0x1c), 0x34) == 1) level = U32(game, 0x20c8);
    return level ? U32(level, 0x20134) : 0;
}
int rx_ut_mesh_ground_probe(float x, float y_top, float y_bottom, float z, float* out_y, float n[3]) {
    if (!rx_ms_mesh_ground()) return 0;
    const rx_addr world = ut_physics_world();
    if (!world) return 0;
    const rx_addr sp0 = rx_sp(), F = (sp0 - 0x80u) & ~15u;
    rx_set_sp(F);
    SF32(F, 0x00, x); SF32(F, 0x04, y_top); SF32(F, 0x08, z); SF32(F, 0x0c, 1.0f);
    SF32(F, 0x10, x); SF32(F, 0x14, y_bottom); SF32(F, 0x18, z); SF32(F, 0x1c, 1.0f);
    for (uint32_t k = 0; k < 0x30; k += 4) SU32(F, 0x20 + k, 0);
    SF32(F, 0x30, x); SF32(F, 0x34, 1.0e7f); SF32(F, 0x38, z);   /* the "closest so far" starts far away */
    rx_physics_world_raycast_bodies(world, F, 1, F + 0x20, 0);
    const int hit = U8(F, 0x20) != 0;
    const float y = F32(F, 0x34);
    float nx = F32(F, 0x40), ny = F32(F, 0x44), nz = F32(F, 0x48);
    rx_set_sp(sp0);
    if (!hit || !(y <= y_top) || !(y >= y_bottom)) return 0;
    if (ny < 0) { nx = -nx; ny = -ny; nz = -nz; }
    const float l = sqrtf(nx * nx + ny * ny + nz * nz);
    if (!(l > 1e-6f) || !(ny / l > 0.2f)) { nx = 0; ny = 1; nz = 0; } else { nx /= l; ny /= l; nz /= l; }
    *out_y = y;
    if (n) { n[0] = nx; n[1] = ny; n[2] = nz; }
    return 1;
}
/* how far over / under its current height a thing on the ground looks for the mesh ground (ft) */
#define UT_GROUND_UP   12.0f
#define UT_GROUND_DOWN 80.0f
/* PORT ADDITION (MESH GROUND, nine worlds' pilot 2026-11-20): when the short probe finds nothing, the ground far under the thing, then the
 * highest ground over (x, z) at all. The original stands these things on the terrain at (x, z) whatever the spline's height: Untamed's
 * Split Oak drives two pickups on a spline 500 ft over the ground (PickUp1AnimKeyOPT, keys at y 500 with the nose pointing down), and
 * the terrain stand gives them their height and their heading. The short probe alone left them flying nose down 500 ft up. */
#define UT_GROUND_FAR  6000.0f
/* PORT ADDITION (MESH GROUND, worlds-a 2026-11-21): a last probe 20,000 ft down. Untamed's Pine Lakes drives two stop-logic vehicles
 * (SUV_1, ATVPickUP_1) on splines about 8,250 ft over the ground (game y 9,502 over ground near 1,250): every probe above missed and
 * they flew there. Reached only when the three above miss (Del Sol's and Split Oak's vehicles stand on the first or second). */
#define UT_GROUND_DEEP 20000.0f
static int ut_mesh_ground_stand(float x, float y, float z, float* out_y, float n[3]) {
    if (rx_ut_mesh_ground_probe(x, y + UT_GROUND_UP, y - UT_GROUND_DOWN, z, out_y, n)) return 1;
    if (rx_ut_mesh_ground_probe(x, y + UT_GROUND_UP, y - UT_GROUND_FAR, z, out_y, n)) return 1;
    if (rx_ut_mesh_ground_probe(x, y + UT_GROUND_FAR, y - UT_GROUND_FAR, z, out_y, n)) return 1;
    return rx_ut_mesh_ground_probe(x, y + UT_GROUND_UP, y - UT_GROUND_DEEP, z, out_y, n);
}

/* the inline name of an asset handle (vf2: +4) */
static void ut_handle_name(rx_addr h, char out[264]) {
    uint32_t i = 0;
    if (h) for (; i < 263 && U8(h, 4 + i); i++) out[i] = (char)U8(h, 4 + i);
    out[i] = 0;
}

/* ============================================================================================= 0x1053 AnimEntitySplineWithStopLogic */

uint32_t rx_anim_spline_loop_vf5(rx_addr e, uint32_t reader);   /* 006ba690 (build_scene_anim.c) */

/* 006ba570 (the spline loop's ctor, as build_scene_anim.c) then 006bc090 */
static rx_addr stop_construct(rx_addr e) {
    rx_character_entity_construct(e);
    SU32(e, 0, 0x0095f83c); SU32(e, 0x90, 0x0095f8bc); SU32(e, 0x140, 0x0095f8fc);
    SF32(e, 0x364, 0.0f); SF32(e, 0x368, 0.0f); SU32(e, 0x370, 0);
    for (uint32_t k = 0; k < 0x3d4; k += 4) SU32(e, 0x3b0 + k, 0);
    SF32(e, 0x784, 0.0f); SF32(e, 0x788, 0.0f);
    SU32(e, 0x790, 0); SU32(e, 0x830, 0);
    SU32(e, 0, 0x0095f9cc); SU32(e, 0x90, 0x0095fa4c); SU32(e, 0x140, 0x0095fa8c);
    return e;
}
rx_addr rx_stop_logic_create(void) {
    const rx_addr e = rx_reflex_aligned_alloc(0x8a0);
    return e ? stop_construct(e) : 0;
}

/* PORT ADDITION (issue #58): the far road and the wheels of a stop-logic vehicle. A table of the core, nothing in the entities (as the cells
 * below); an entity's row is made, or cleared, each time it is loaded (vf5).
 *   The far road. Untamed's car roads run out of the world onto its far models (the end-of-world hills: drawn, no collision). The original
 *   stands the vehicle on the terrain only inside the terrain's bounds and leaves it on its spline outside; the port's mesh ground does the
 *   same where there is no ground at all. But the far model overlaps the ground's last 150 ft, about 1 ft over it, and the ground's own
 *   edge dips 5 .. 8 ft under it (Del Sol, measured): stood on the ground, a car sank into the far model, dropped at the edge and popped up
 *   where the ground ends. The importer writes the height of the surface that is SEEN into the spline's keys over the far models and names
 *   those stretches (spline times); inside one the vehicle keeps the spline's height, on the ground's slope while the ground is no more than
 *   UT_FAR_UNDER below it (the overlap), else with the spline's own attitude (the dip, and past the ground).
 *   The wheels. The model's nodes named VehicleWheel... turn about their own x (the axle) by the distance the vehicle moved over the
 *   wheel's radius: local = Rx(angle) x the node's local matrix as loaded. Standing still (the stop logic, state 2) they stand still. */
#define UT_ROADS      64
#define UT_FAR_RUNS   8
#define UT_WHEELS     8
#define UT_FAR_UNDER  2.0f     /* ft: the far model lies 0.8 .. 1.1 ft over the ground it covers */
#define UT_WHEEL_JUMP 30.0f    /* ft in one frame: the loop's wrap, not a drive */
static struct ut_road {
    rx_addr e;
    int nruns; float from[UT_FAR_RUNS], to[UT_FAR_RUNS];
    float radius, lift; int nwheel, have_bind, have_last; uint8_t node[UT_WHEELS];
    float bind[UT_WHEELS][16], angle, last[3];
} g_road[UT_ROADS];
static int g_nroad;
static struct ut_road* ut_road_find(rx_addr e) {
    for (int i = 0; i < g_nroad; i++) if (g_road[i].e == e) return &g_road[i];
    return NULL;
}
static void ut_road_load(rx_addr e) {
    struct ut_road r; memset(&r, 0, sizeof r); r.e = e;
    for (int i = 0; i < UT_FAR_RUNS; i++) {
        char a[24], b[24];
        snprintf(a, sizeof a, "FarRoadFrom%d", i + 1); snprintf(b, sizeof b, "FarRoadTo%d", i + 1);
        if (!rs_has(a, 0) || !rs_has(b, 0)) break;
        const float f = rs_float(a), t = rs_float(b);
        if (t > f) { r.from[r.nruns] = f; r.to[r.nruns] = t; r.nruns++; }
    }
    /* the tyres under the origin (issue #58, the owner's ride 2026-11-22). Untamed's car models have their origin 1.3 ft over the tyres'
     * bottoms (the body's place over wheels hung at full droop), and the stand puts the ORIGIN on the ground: the tyres ran 1.3 ft under it */
    if (rs_has("WheelLift", 0)) { r.lift = rs_float("WheelLift"); if (!(r.lift > 0.0f) || r.lift > 10.0f) r.lift = 0.0f; }
    if (rs_has("WheelRadius", 0)) {
        r.radius = rs_float("WheelRadius");
        const rx_addr set = e + 0x210;
        for (uint32_t i = 0; r.radius > 0.05f && i < U32(set, 0xc) && i < 255 && r.nwheel < UT_WHEELS; i++) {
            const rx_addr rec = U32(set, 8) + 16 * i;
            const uint32_t w = U16(rec, 8);
            if (w == 0xffff) continue;
            const rx_addr a = U32(U32(rec, 0), 0x10) + w;
            static const char want[] = "vehiclewheel";
            uint32_t k = 0;
            while (want[k] && (U8(a, k) | 0x20) == (uint8_t)want[k]) k++;
            if (!want[k]) r.node[r.nwheel++] = (uint8_t)i;
        }
    }
    struct ut_road* have = ut_road_find(e);
    if (!r.nruns && !r.nwheel && r.lift == 0.0f) { if (have) *have = g_road[--g_nroad]; return; }
    if (!have) { if (g_nroad == UT_ROADS) return; have = &g_road[g_nroad++]; }
    *have = r;
}
static int ut_road_far(const struct ut_road* r, float t) {
    for (int i = 0; i < r->nruns; i++) if (t >= r->from[i] && t <= r->to[i]) return 1;
    return 0;
}
/* the wheel nodes' local matrices for the vehicle now at P (before its matrix is handed over) */
static void ut_wheels_turn(struct ut_road* r, rx_addr e, const float P[3]) {
    const rx_addr set = e + 0x210;
    if (!r->have_bind) {
        for (int i = 0; i < r->nwheel; i++) {
            const rx_addr rec = U32(set, 8) + 16u * r->node[i], L = U32(set, 0x18) + 64u * U8(rec, 0xb);
            for (uint32_t k = 0; k < 16; k++) r->bind[i][k] = F32(L, 4 * k);
        }
        r->have_bind = 1;
    }
    if (r->have_last) {
        const float dx = P[0] - r->last[0], dy = P[1] - r->last[1], dz = P[2] - r->last[2];
        const float d = sqrtf(dx * dx + dy * dy + dz * dz);
        if (d < UT_WHEEL_JUMP) r->angle += d / r->radius;
        if (r->angle > 6.2831854820251465f) r->angle -= 6.2831854820251465f * (float)(int32_t)(r->angle / 6.2831854820251465f);
    }
    r->last[0] = P[0]; r->last[1] = P[1]; r->last[2] = P[2]; r->have_last = 1;
    const float c = cosf(r->angle), s = sinf(r->angle);
    for (int i = 0; i < r->nwheel; i++) {
        const rx_addr rec = U32(set, 8) + 16u * r->node[i], L = U32(set, 0x18) + 64u * U8(rec, 0xb);
        const float* b = r->bind[i];
        for (uint32_t k = 0; k < 4; k++) {
            SF32(L, 0x10 + 4 * k, c * b[4 + k] + s * b[8 + k]);
            SF32(L, 0x20 + 4 * k, c * b[8 + k] - s * b[4 + k]);
        }
    }
}
/* after the matrix was handed over (vf16 invalidates the root's subtree while it is valid): the wheels' world matrices are stale */
static void ut_wheels_stale(const struct ut_road* r, rx_addr e) {
    const rx_addr set = e + 0x210;
    for (int i = 0; i < r->nwheel; i++) {
        const rx_addr rec = U32(set, 8) + 16u * r->node[i];
        SU8(rec, 0xc, U8(rec, 0xc) & 0xfe);
    }
}
/* the tool's view (tools/freeride_life.c): the far runs and the wheel angle of a stop-logic vehicle; 0 when it has neither */
int rx_ut_road_state(rx_addr e, float t, int* far, int* wheels, float* angle, float* radius) {
    const struct ut_road* r = ut_road_find(e);
    if (!r) return 0;
    if (far) *far = ut_road_far(r, t);
    if (wheels) *wheels = r->nwheel;
    if (angle) *angle = r->angle;
    if (radius) *radius = r->radius;
    return 1;
}

/* 006bc0d0 AnimEntitySplineWithStopLogic::vf5 (ECX = e; RET 4): the spline loop's loader, StopDistance (+0x83c, squared +0x840), the root
 * matrix into +0x850 (vf15), +0x838 / +0x834 0, the step and the clip step +0x894 / +0x890 = 0.02 [0x977408], the rider check every 7th
 * frame (+0x898 = 6, the phase +0x89c = rand() % 6). */
uint32_t rx_stop_logic_vf5(rx_addr e, uint32_t reader) {
    rx_anim_spline_loop_vf5(e, reader);
    const float d = rs_float("StopDistance");
    SF32(e, 0x83c, d); SF32(e, 0x840, d * d);
    ut_matrix(e, e + 0x850);
    SF32(e, 0x838, 0.0f); SU32(e, 0x834, 0);
    SF32(e, 0x890, F32(0, 0x00977408)); SF32(e, 0x894, F32(0, 0x00977408));
    SU32(e, 0x898, 6);
    SU32(e, 0x89c, (uint32_t)(crt_rand() % 6));
    ut_road_load(e);   /* PORT ADDITION (issue #58): FarRoadFromN / FarRoadToN, WheelRadius; nothing without them */
    return 0;
}
#ifndef RX_ORACLE
RX_FUNCTION(0x006bc0d0, rx_stop_logic_vf5)
#endif

/* PORT ADDITION: the importer's turned copy "<spline>_s<k>" of a road is the road */
static void ut_road_name(const char* s, char out[264]) {
    size_t n = strlen(s);
    snprintf(out, 264, "%s", s);
    size_t k = n;
    while (k > 0 && s[k - 1] >= '0' && s[k - 1] <= '9') k--;
    if (k < n && k >= 2 && s[k - 1] == 's' && s[k - 2] == '_') out[k - 2] = 0;
}

/* PORT ADDITION: the cells of one model. The importer cuts a large model into cells, each a stop-logic entity on the same spline copy with
 * the same start (+0x360). Run apart, a cell updated after the first of them sees that one a step ahead and brakes for it. So the first
 * cell (in scene order) drives the others: its update writes their matrix and state, theirs does nothing. Rebuilt at each activity start
 * (rx_stop_logic_link); a table of the core, nothing in the entities. */
static struct { rx_addr cell, lead; } g_cells[256];
static int g_ncells;
static rx_addr ut_cell_lead(rx_addr e) {
    for (int i = 0; i < g_ncells; i++) if (g_cells[i].cell == e) return g_cells[i].lead;
    return 0;
}
static void ut_cell_set(rx_addr e, rx_addr lead) {
    int k = -1;
    for (int i = 0; i < g_ncells; i++) if (g_cells[i].cell == e) { k = i; break; }
    if (!lead) { if (k >= 0) g_cells[k] = g_cells[--g_ncells]; return; }
    if (k < 0) { if (g_ncells == 256) return; k = g_ncells++; }
    g_cells[k].cell = e; g_cells[k].lead = lead;
}
static int ut_same_cell(rx_addr a, rx_addr b) {
    char x[264], y[264];
    ut_handle_name(U32(a, 0x370), x); ut_handle_name(U32(b, 0x370), y);
    return strcasecmp(x, y) == 0 && U32(a, 0x360) == U32(b, 0x360);
}

/* 006bc170 (EDI = e): once (+0x830 still 0): the scene's stop-logic entities (at most 100, 007d2920) whose spline handle has the same name
 * (_stricmp of the handles' vf2) go into the list +0x790 (count +0x830), the entity itself left out. */
void rx_stop_logic_link(rx_addr e) {
    if (U32(e, 0x830) != 0) return;
    const rx_addr ctx = U32(0, G_CTX), scene = U32(e, 0x10);
    rx_addr w = 0;
    if (scene == U32(ctx, 0x20)) w = U32(U32(0, G_GAME), 0x5a54);
    else if (scene == U32(ctx, 0x1c)) w = U32(U32(0, G_GAME), 0x20c8);
    if (!w) return;
    RX_FRAME_ENTER(F, 0x1a0);
    const int32_t n = (int32_t)rx_scene_manager_collect_typed(U32(w, 0x20138), 0x1053, F + 0x10, 0x64, F);
    char mine[264], other[264], mroad[264], oroad[264];
    ut_handle_name(U32(e, 0x370), mine); ut_road_name(mine, mroad);
    for (int32_t i = 0; i < n; i++) {
        const rx_addr o = U32(F + 0x10, 4u * (uint32_t)i);
        if (o == e || ut_same_cell(o, e)) continue;   /* PORT ADDITION: not its own model's cells */
        ut_handle_name(U32(o, 0x370), other); ut_road_name(other, oroad);
        if (strcasecmp(mine, other) != 0 && strcasecmp(mroad, oroad) != 0) continue;   /* PORT ADDITION: the road's turned copies */
        if (U32(e, 0x830) >= 40) break;   /* the list holds 40 (+0x790 .. +0x830); the original writes on past it */
        SU32(e, 0x790 + 4 * U32(e, 0x830), o);
        SU32(e, 0x830, U32(e, 0x830) + 1);
    }
    /* PORT ADDITION: the first cell of its model leads it */
    ut_cell_set(e, 0);
    for (int32_t i = 0; i < n; i++) {
        const rx_addr o = U32(F + 0x10, 4u * (uint32_t)i);
        if (ut_same_cell(o, e)) { if (o != e) ut_cell_set(e, o); break; }
    }
    RX_FRAME_LEAVE(F, 0x1a0);
}

/* the stop test of one thing at V against the vehicle at P heading F (the two loops of 006bc240): within the stop distance and ahead
 * (cos > 0.85 [0x9cd958]); returns the brake share (stop2 - d2) / stop2 * 0.0035 [0x977de4] or -1 */
static float stop_test(rx_addr e, const float P[3], const float Fw[3], const float V[3], float dir_out[3]) {
    const float dx = P[0] - V[0], dy = P[1] - V[1], dz = P[2] - V[2];
    const float d2 = dx * dx + dy * dy + dz * dz, stop2 = F32(e, 0x840);
    if (!(stop2 > d2)) return -1.0f;
    float ux = V[0] - P[0], uy = V[1] - P[1], uz = V[2] - P[2];
    const float l2 = uy * uy + uz * uz + ux * ux;
    if (l2 > 0.0f) { const float r = 1.0f / sqrtf(l2); ux *= r; uy *= r; uz *= r; }
    dir_out[0] = ux; dir_out[1] = uy; dir_out[2] = uz;
    if (!(uz * Fw[2] + uy * Fw[1] + ux * Fw[0] > F32(0, 0x009cd958))) return -1.0f;
    return (stop2 - d2) / stop2 * F32(0, 0x00977de4);
}

/* 006bc240 AnimEntitySplineWithStopLogic::vf19 (dt; RET 4). While the world runs: the clip sampled with the clip step +0x890 x LoopingSpeed
 * (or restarted, 00839bb0); every 7th frame the riders' vehicles (00552b90 kind 3, +0x1ac) and the vehicles of its list ahead of it within
 * StopDistance (the listed ones also heading its way: forward . forward > 0.55 [0x9776f0]) set the brake +0x838 (the largest share) and
 * the state +0x834 1; none: state 0 and no brake. State 0 drives: the step +0x894 grows by SplineSpeed x 0.001 [0x97743c] a frame up to
 * SplineSpeed x dt, the clip step by 0.001 up to dt; 1 brakes: both fall by the brake (the step by SplineSpeed x brake) to 0, then 2
 * stops. The spline time +0x364 advances by the step and wraps at its length; the spline is sampled into +0x850 (006bb6e0); inside the
 * terrain (+0x44d8 .. +0x44e4 less the margin +0x44f0) the vehicle stands on it: its height and normal (007c5c90), forward = N x right,
 * right = N x forward; the rows scaled by +0x378 / +0x37c / +0x380. */
void rx_stop_logic_vf19(rx_addr e, float dt) {
    if (!ut_world_running(e)) return;
    if (g_ncells && ut_cell_lead(e)) return;   /* PORT ADDITION: a cell led by the first cell of its model (above) */
    RX_FRAME_ENTER(F, 0xd0);
    if (U32(e, 0x16c) != 0 && U32(e, 0x1f4) != 0) rx_character_entity_play_slot(e, U32(e, 0x1f4));
    else rx_character_sample_keyframes(e + 0x148, F32(e, 0x890) * F32(e, 0x374));
    /* sound events +0x3ac / +0x3b0: none (the spline loader aborts on SoundActions) */
    SU32(e, 0x89c, U32(e, 0x89c) + 1);
    if ((int32_t)U32(e, 0x89c) > (int32_t)U32(e, 0x898)) {
        float P[3], Fw[3], V[3], dir[3];
        v3_get(e + 0x880, P); v3_get(e + 0x870, Fw);
        SU32(e, 0x89c, 0);
        int found = 0;
        const rx_addr g = U32(0, G_GAME);
        const int32_t n = (int32_t)U8(g, 0x1541c);
        for (int32_t i = 0; i < n; i++) {
            const rx_addr pl = rx_world_players_find(g + 0x7460, (uint32_t)i, 3);
            if (!pl || !U32(pl, 0x1ac)) continue;
            ut_pos(U32(pl, 0x1ac), F + 0x60); v3_get(F + 0x60, V);
            const float s = stop_test(e, P, Fw, V, dir);
            if (s < 0.0f) continue;
            found = 1;
            if (s > F32(e, 0x838)) SF32(e, 0x838, s);
        }
        for (uint32_t j = 0; j < U32(e, 0x830); j++) {
            const rx_addr o = U32(e, 0x790 + 4 * j);
            ut_pos(o, F + 0x60); v3_get(F + 0x60, V);
            const float s = stop_test(e, P, Fw, V, dir);
            if (s < 0.0f) continue;
            ut_matrix(o, F + 0x80);
            if (!(F32(F + 0x80, 0x28) * Fw[2] + F32(F + 0x80, 0x24) * Fw[1] + F32(F + 0x80, 0x20) * Fw[0] > F32(0, 0x009776f0))) continue;
            found = 1;
            if (s > F32(e, 0x838)) SF32(e, 0x838, s);
        }
        if (found) SU32(e, 0x834, 1);
        else if (U32(e, 0x834) != 0) { SU32(e, 0x834, 0); SF32(e, 0x838, 0.0f); }
    }
    const float speed = F32(e, 0x36c), sd = speed * dt;
    switch (U32(e, 0x834)) {
    case 0: {
        const float k = F32(0, 0x0097743c);
        float st = speed * k + F32(e, 0x894); if (st > sd) st = sd; SF32(e, 0x894, st);
        float cs = F32(e, 0x890) + k; if (cs > dt) cs = dt; SF32(e, 0x890, cs);
        break; }
    case 1: {
        const float b = F32(e, 0x838);
        float st = F32(e, 0x894) - speed * b;
        SF32(e, 0x894, st);
        if (0.0f > st) { SF32(e, 0x894, 0.0f); SU32(e, 0x834, 2); }
        float cs = F32(e, 0x890) - b;
        SF32(e, 0x890, cs);
        if (0.0f > cs) SF32(e, 0x890, 0.0f);
        break; }
    case 2: SF32(e, 0x894, 0.0f); SF32(e, 0x890, 0.0f); break;
    default: break;
    }
    {
        float t = F32(e, 0x894) + F32(e, 0x364);
        const float len = F32(e, 0x368);
        SF32(e, 0x364, t);
        if (t > len) SF32(e, 0x364, t - len);
    }
    const rx_addr m = e + 0x850;
    rx_spline_entity_sample(e, F32(e, 0x364), m);
    {
        float P[3], U[3], Fw[3];
        v3_get(m + 0x30, P); v3_get(m + 0x10, U); v3_get(m + 0x20, Fw);
        float N[3] = {U[0], U[1], U[2]};
        int stand = 0;
        struct ut_road* const road = g_nroad ? ut_road_find(e) : NULL;
        if (rx_ms_mesh_ground() && road && ut_road_far(road, F32(e, 0x364))) {
            /* PORT ADDITION (issue #58, the far road): the spline's height is the seen surface; the ground's slope while it is just under */
            float y;
            if (rx_ut_mesh_ground_probe(P[0], P[1] + UT_GROUND_UP, P[1] - UT_FAR_UNDER, P[2], &y, N)) { if (y > P[1]) P[1] = y; stand = 1; }
            else { N[0] = U[0]; N[1] = U[1]; N[2] = U[2]; }
        } else if (rx_ms_mesh_ground()) {   /* PORT ADDITION (MESH GROUND): the mesh ground under the spline point, not the token heightfield */
            float y;
            if (ut_mesh_ground_stand(P[0], P[1], P[2], &y, N)) { P[1] = y; stand = 1; }
        } else {
            const rx_addr T = ut_terrain(e);
            /* the original reads the bounds of terrain 0 when the scene has none (0x44d8 ..): no level with this class lacks one */
            if (T) {
                const float mg = F32(T, 0x44f0);
                if (!(F32(T, 0x44d8) > P[0] + mg) && !(P[0] - mg > F32(T, 0x44e0)) && !(F32(T, 0x44dc) > P[2] + mg) && !(P[2] - mg > F32(T, 0x44e4))) {
                    v3_put(F + 0x30, P); SF32(F + 0x30, 0xc, F32(m, 0x3c));
                    v3_put(F + 0x20, U);
                    phys_terrain_base_height_normal(F + 0x20, T, F + 0x30);
                    v3_get(F + 0x30, P); v3_get(F + 0x20, N);
                    stand = 1;
                }
            }
        }
        if (stand) {
            const float R[3] = {Fw[1] * U[2] - Fw[2] * U[1], Fw[2] * U[0] - Fw[0] * U[2], Fw[0] * U[1] - Fw[1] * U[0]};   /* F x U */
            const float F2[3] = {R[2] * N[1] - R[1] * N[2], R[0] * N[2] - R[2] * N[0], R[1] * N[0] - R[0] * N[1]};   /* N x R */
            const float R2[3] = {N[1] * F2[2] - N[2] * F2[1], N[2] * F2[0] - N[0] * F2[2], N[0] * F2[1] - N[1] * F2[0]};   /* N x F' (00401630) */
            v3_put(m, R2); SF32(m, 0xc, 0.0f);
            v3_put(m + 0x10, N); SF32(m, 0x1c, 0.0f);
            v3_put(m + 0x20, F2); SF32(m, 0x2c, 0.0f);
            v3_put(m + 0x30, P); SF32(m, 0x3c, 1.0f);
        }
        if (road && road->lift != 0.0f)   /* PORT ADDITION (issue #58): raised so the tyres' bottoms, not the origin, are on the surface */
            for (uint32_t k = 0; k < 3; k++) SF32(m, 0x30 + 4 * k, F32(m, 0x30 + 4 * k) + road->lift * F32(m, 0x10 + 4 * k));
    }
    for (int r = 0; r < 3; r++) {
        const float sc = F32(e, 0x378 + 4 * (uint32_t)r);
        for (int c = 0; c < 3; c++) SF32(m, 0x10 * (uint32_t)r + 4 * (uint32_t)c, sc * F32(m, 0x10 * (uint32_t)r + 4 * (uint32_t)c));
    }
    /* PORT ADDITION: the matrix handed to the entity (the original leaves it in +0x850; see the head of this file) */
    struct ut_road* const wheels = g_nroad ? ut_road_find(e) : NULL;
    if (wheels && wheels->nwheel) { const float Pw[3] = {F32(m, 0x30), F32(m, 0x34), F32(m, 0x38)}; ut_wheels_turn(wheels, e, Pw); }   /* (issue #58) */
    for (uint32_t k = 0; k < 0x40; k += 4) SU32(F, k, U32(m, k));
    ut_set_matrix(e, F);
    if (wheels && wheels->nwheel) ut_wheels_stale(wheels, e);
    for (int i = 0; i < g_ncells; i++) {   /* PORT ADDITION: its cells take its place and state */
        const rx_addr c = g_cells[i].cell;
        if (g_cells[i].lead != e) continue;
        static const uint16_t st[] = {0x364, 0x834, 0x838, 0x890, 0x894};
        for (unsigned k = 0; k < sizeof st / sizeof *st; k++) SU32(c, st[k], U32(e, st[k]));
        for (uint32_t k = 0; k < 0x40; k += 4) { SU32(c, 0x850 + k, U32(m, k)); SU32(F, k, U32(m, k)); }
        ut_set_matrix(c, F);
    }
    RX_FRAME_LEAVE(F, 0xd0);
}
RX_FUNCTION(0x006bc240, rx_stop_logic_vf19)

/* ================================================================================================== 0x1054 AnimEntityProximity */

rx_addr rx_animal_proximity_construct(rx_addr e);   /* 006b8d90 (build_scene_anim_roaming.c) */
rx_addr rx_proximity_create(void) {
    const rx_addr e = rx_reflex_aligned_alloc(0x770);
    return e ? rx_animal_proximity_construct(e) : 0;
}

/* 006b8e50 AnimEntityProximity::vf5 (ECX = e; RET 4) */
uint32_t rx_proximity_vf5(rx_addr e, uint32_t reader) {
    (void)reader;
    scene_character_load_model(e, rs_asset("ModelAsset"));
    rx_model_instance_init(e + 0xa0);
    rx_entity_vf5(e);
    scene_copy_words(e + 0xc0, e + 0x30, 16);
    char loop_name[264], prox_name[264];
    const rx_addr loop = rs_asset("LoopingAnimation");
    SU32(e, 0x144, loop);
    ut_handle_name(loop, loop_name);
    const rx_addr slot = scene_character_set_animation(e + 0x148, loop, 0);
    SU32(e, 0x1f4, slot); SU32(e, 0x354, slot);
    SU32(loop, 0x4c, 1); SU32(U32(loop, 0x44), 0x54, 1);
    SU32(U32(e, 0x144), 0x4c, 0);
    const rx_addr prox = rs_asset("ProximityAnimation");
    SU32(e, 0x350, prox);
    ut_handle_name(prox, prox_name);
    if (strcasecmp(loop_name, prox_name) == 0) SU32(e, 0x358, U32(e, 0x354));
    else SU32(e, 0x358, scene_character_set_animation(e + 0x148, prox, 0));
    SF32(e, 0x360, rs_float("LoopingSpeed"));
    SU32(e, 0x378, rs_bool("LockToTerrain"));
    const float d = rs_float("ProximityDistance");
    SF32(e, 0x368, d); SF32(e, 0x36c, d * d);
    SU32(e, 0x370, 0);
    SU32(e, 0x374, rs_bool("LoopAnim"));
    SF32(e, 0x35c, 1.0f);
    SU32(e, 0x37c, 4);
    SU32(e, 0x380, (uint32_t)(crt_rand() % 4));
    SU32(e, 0x398, 0); SF32(e, 0x390, 0.0f); SF32(e, 0x394, 0.0f);
    SU32(e, 0x38c, 0);
    if (rs_has("SoundActions", 0)) { SU32(e, 0x38c, rs_asset("SoundActions"));
        fprintf(stderr, "rxcore: scene: AnimEntityProximity SoundActions (006b91c0) left out: AUDIO BOUNDARY\n"); }
    SU32(e, 0x384, 0);
    SU16(e, 0xb0, (U16(e, 0xb0) & 0xffef) | 8);
    /* the root node's index in the node set (vf28 -> +0x210: the record of the set's own name, 007de9e0), -1 when none */
    {
        const rx_addr set = e + 0x210, name = U32(set, 0x10);
        int32_t idx = -1;
        SU32(set, 0x30, 0);
        for (uint32_t i = 0; i < U32(set, 0xc) && name; i++) {
            const rx_addr rec = U32(set, 8) + 16 * i;
            const uint32_t w = U16(rec, 8);
            if (w == 0xffff) continue;
            rx_addr a = U32(U32(rec, 0), 0x10) + w, b = name;
            while (U8(a, 0) && (U8(a, 0) | 0x20) == (U8(b, 0) | 0x20)) { a++; b++; }
            if ((U8(a, 0) | 0x20) == (U8(b, 0) | 0x20) && !U8(a, 0) == !U8(b, 0)) { idx = (int32_t)i; break; }
        }
        SU32(e, 0x364, (uint32_t)idx);
    }
    /* "SoundAsset" other than Editor_Default: an FMOD event at +0x388 (006788f0 / 00678c10): AUDIO BOUNDARY, left 0 */
    return 0;
}
#ifndef RX_ORACLE
RX_FUNCTION(0x006b8e50, rx_proximity_vf5)
#endif

/* 006b99e0 (EDI = e): a rider's vehicle within ProximityDistance of the entity (vf17): it goes into +0x384 and 1; else +0x384 0 and 0 */
static int proximity_near(rx_addr e, rx_addr F) {
    ut_pos(e, F);
    const float px = F32(F, 0), py = F32(F, 4), pz = F32(F, 8);
    const rx_addr g = U32(0, G_GAME);
    const int32_t n = (int32_t)U8(g, 0x1541c);
    for (int32_t i = 0; i < n; i++) {
        const rx_addr pl = rx_world_players_find(g + 0x7460, (uint32_t)i, 3);
        if (!pl || !U32(pl, 0x1ac)) continue;
        SU32(e, 0x384, U32(pl, 0x1ac));
        ut_pos(U32(pl, 0x1ac), F + 0x10);
        const float dz = F32(F, 0x18) - pz, dx = F32(F, 0x10) - px, dy = F32(F, 0x14) - py;
        if (F32(e, 0x36c) > dz * dz + dx * dx + dy * dy) return 1;
    }
    SU32(e, 0x384, 0);
    return 0;
}

/* 006b95e0 AnimEntityProximity::vf19 (dt; RET 4). While the world runs and the entity was drawn within 5 frames: the check phase +0x380
 * steps round 4; +0x35c rises by dt to 1; the clip sampled at LoopingSpeed x dt (or restarted). Idle (+0x370 0): on the check frame a rider
 * within the distance switches it (1) to the proximity clip, blended in over 0.5 s (00837510). Reacting: when the clip has run out (+0x1d0)
 * a non-looping reaction hides the entity (+0x70 0, the model instance +0xa2 0); then a rider still near replays the proximity clip, else
 * back to idle and the idle clip. LockToTerrain: the entity's matrix (vf15) moved to the terrain height under its root node (the node's
 * world matrix 007dd2b0, the height 007c5950), right = up x forward. */
void rx_proximity_vf19(rx_addr e, float dt) {
    if (!ut_world_running(e)) return;
    if (U32(e, 0x340) + 5u < ut_frame()) return;
    RX_FRAME_ENTER(F, 0x100);
    SU32(e, 0x380, (uint32_t)(((int32_t)U32(e, 0x380) + 1) % (int32_t)U32(e, 0x37c)));
    {
        const float v = dt + F32(e, 0x35c);
        SF32(e, 0x35c, v);
        if (!(v < 1.0f)) SF32(e, 0x35c, 1.0f);
    }
    if (U32(e, 0x16c) != 0 && U32(e, 0x1f4) != 0) rx_character_entity_play_slot(e, U32(e, 0x1f4));
    else rx_character_sample_keyframes(e + 0x148, F32(e, 0x360) * dt);
    if (U32(e, 0x370) == 0) {
        if (U32(e, 0x380) == 0 && proximity_near(e, F + 0x80)) {
            SU32(e, 0x370, 1);
            SF32(e, 0x35c, 0.0f);
            rx_character_anim_play(e + 0x148, U32(e, 0x358), 0.5f);
        }
    } else if (U32(e, 0x1d0) != 0) {
        if (U32(e, 0x374) == 0) { SU32(e, 0x70, 0); SU8(e, 0xa2, 0); }
        if (proximity_near(e, F + 0x80)) rx_character_entity_play_slot(e, U32(e, 0x358));
        else { SU32(e, 0x370, 0); rx_character_entity_play_slot(e, U32(e, 0x354)); }
    }
    /* the reaction's sound events (+0x398 / +0x39c): none (AUDIO BOUNDARY, see vf5) */
    if (U32(e, 0x378) != 0) {
        const rx_addr rec = U32(e + 0x210, 8) + 16u * U32(e, 0x364);
        /* 007dd2b0 (EDI = node record, ESI = out): the node's world matrix */
        rx_world_node_evaluate_world(rec, 0);
        const rx_addr nm = U32(U32(rec, 0), 0x1c) + 0x40u * U8(rec, 0xb);
        for (uint32_t k = 0; k < 0x40; k += 4) SU32(F + 0xa0, k, U32(nm, k));
        ut_matrix(e, F);   /* F + 0x00: the entity's matrix */
        float P[3] = {F32(F + 0xa0, 0x30), F32(F + 0xa0, 0x34), F32(F + 0xa0, 0x38)};
        float y = P[1];
        if (rx_ms_mesh_ground()) {   /* PORT ADDITION (MESH GROUND) */
            float my;
            if (ut_mesh_ground_stand(P[0], P[1], P[2], &my, NULL)) y = my;
        } else {
            const rx_addr T = ut_terrain(e);
            if (T) {
                SF32(F + 0x90, 0, P[0]); SF32(F + 0x90, 4, P[1]); SF32(F + 0x90, 8, P[2]); SF32(F + 0x90, 0xc, F32(F + 0xa0, 0x3c));
                uint32_t edx = 0;
                phys_terrain_base_height_at(T, F + 0x90, &edx);
                y = F32(F + 0x90, 4);
            }
        }
        const float U[3] = {F32(F, 0x10), F32(F, 0x14), F32(F, 0x18)}, Fw[3] = {F32(F, 0x20), F32(F, 0x24), F32(F, 0x28)};
        const float R[3] = {U[1] * Fw[2] - U[2] * Fw[1], U[2] * Fw[0] - U[0] * Fw[2], U[0] * Fw[1] - U[1] * Fw[0]};   /* up x forward */
        v3_put(F, R); SF32(F, 0xc, 0.0f);
        SF32(F, 0x1c, 0.0f); SF32(F, 0x2c, 0.0f);
        SF32(F, 0x34, y); SF32(F, 0x3c, 1.0f);
        ut_set_matrix(e, F);
    }
    RX_FRAME_LEAVE(F, 0x100);
}
RX_FUNCTION(0x006b95e0, rx_proximity_vf19)

/* 006b8de0 AnimEntityProximity scalar deleting destructor (ECX = e; flags; RET 4): the vtables restored, the sound object (+0x388,
 * 0041c850: never made in the product), the character animation released (006248c0), freed under the allocator lock */
rx_addr rx_proximity_sdtor(rx_addr e, uint32_t flags) {
    SU32(e, 0, 0x0095f5ac); SU32(e, 0x90, 0x0095f62c); SU32(e, 0x140, 0x0095f66c);
    rx_rider_character_release_animation(e);
    if (flags & 1) {
        if (U8(0, 0x00da67d8) != 0) loop_enter_cs(0x00d61704);
        crt_aligned_free(e);
        if (U8(0, 0x00da67d8) != 0) loop_leave_cs(0x00d61704);
    }
    return e;
}
RX_FUNCTION(0x006b8de0, rx_proximity_sdtor)

/* ===================================================================================================== 0x1056 AirAnimalSoaring */

/* 00405250: 0x7c0 bytes, the AnimEntitySingleAnimLoop ctor 006b9ad0 (as build_scene_anim.c), the AirAnimalSoaring vtables */
rx_addr rx_soaring_create(void) {
    const rx_addr e = rx_reflex_aligned_alloc(0x7c0);
    if (!e) return 0;
    rx_character_entity_construct(e);
    for (uint32_t i = 0; i < 0x23; i++) SU32(e, 0x36c + 0x1c * i + 0x18, 0);
    SU32(e, 0x740, 1); SU32(e, 0x744, 0);
    SU32(e, 0, 0x00960c6c); SU32(e, 0x90, 0x00960cec); SU32(e, 0x140, 0x00960d2c);
    return e;
}

/* 006cecf0 AirAnimalSoaring::vf5 (ECX = e; RET 4): the model and LoopingAnimation; CircleRadius +0x7a0, DiveAmount +0x798, Speed +0x790
 * (0.75 [0x935aa8]), AnimationSpeed +0x7b4 (1), Clockwise +0x78c (1); the dive angle +0x794 and the circle angle +0x79c random in
 * [0, 2 pi); the wobble +0x7a4 = radius x 0.05 [0x9d3bfc], its angle +0x7a8 0; the angular step +0x7ac = Speed / radius (negative when not
 * clockwise); the row scales +0x780 .. +0x788 (vf15); the centre +0x750 (vf17); the heading +0x760 (1, 0, 0) and its right +0x770. */
uint32_t rx_soaring_vf5(rx_addr e, uint32_t reader) {
    (void)reader;
    scene_character_load_model(e, rs_asset("ModelAsset"));
    rx_model_instance_init(e + 0xa0);
    rx_entity_vf5(e);
    scene_copy_words(e + 0xc0, e + 0x30, 16);
    const rx_addr anim = rs_asset("LoopingAnimation");
    SU32(e, 0x144, anim);
    SU32(e, 0x1f4, scene_character_set_animation(e + 0x148, anim, 0));
    SU32(e, 0x368, 0); SF32(e, 0x360, 0.0f); SF32(e, 0x364, 0.0f); SU32(e, 0x35c, 0);
    if (rs_has("SoundActions", 0)) SU32(e, 0x35c, rs_asset("SoundActions"));
    SU32(anim, 0x4c, 1); SU32(U32(anim, 0x44), 0x54, 1);
    SU32(U32(e, 0x144), 0x4c, 0);
    SF32(e, 0x7a0, rs_float("CircleRadius"));
    SF32(e, 0x798, rs_float("DiveAmount"));
    SF32(e, 0x790, F32(0, 0x00935aa8));
    if (rs_has("Speed", 0)) SF32(e, 0x790, rs_float("Speed"));
    SF32(e, 0x7b4, 1.0f);
    if (rs_has("AnimationSpeed", 0)) SF32(e, 0x7b4, rs_float("AnimationSpeed"));
    SU32(e, 0x78c, 1);
    if (rs_has("Clockwise", 0)) SU32(e, 0x78c, rs_bool("Clockwise"));
    SF32(e, 0x794, (float)crt_rand() * 3.0518509447574615e-05f * 6.2831854820251465f);
    SF32(e, 0x79c, (float)crt_rand() * 3.0518509447574615e-05f * 6.2831854820251465f);
    const float r = F32(e, 0x7a0);
    SF32(e, 0x7a4, r * 0.05f);
    SF32(e, 0x7a8, 0.0f);
    float step = F32(e, 0x790) / r;
    if (U32(e, 0x78c) == 0) step = step * -1.0f;
    SF32(e, 0x7ac, step);
    SF32(e, 0x7b0, 0.0f);
    RX_FRAME_ENTER(F, 0x40);
    ut_matrix(e, F);
    SF32(e, 0x780, sqrtf(F32(F, 0x00) * F32(F, 0x00) + F32(F, 0x10) * F32(F, 0x10) + F32(F, 0x20) * F32(F, 0x20)));
    SF32(e, 0x784, sqrtf(F32(F, 0x04) * F32(F, 0x04) + F32(F, 0x14) * F32(F, 0x14) + F32(F, 0x24) * F32(F, 0x24)));
    SF32(e, 0x788, sqrtf(F32(F, 0x08) * F32(F, 0x08) + F32(F, 0x18) * F32(F, 0x18) + F32(F, 0x28) * F32(F, 0x28)));
    RX_FRAME_LEAVE(F, 0x40);
    ut_pos(e, e + 0x750);
    SF32(e, 0x760, 1.0f); SF32(e, 0x764, 0.0f); SF32(e, 0x768, 0.0f);
    {
        const float dx = F32(e, 0x760), dy = F32(e, 0x764), dz = F32(e, 0x768);
        SF32(e, 0x770, dy * 0.0f - dz); SF32(e, 0x774, dz * 0.0f - dx * 0.0f); SF32(e, 0x778, dx - dy * 0.0f);
    }
    SU16(e, 0xb0, (U16(e, 0xb0) & 0xffef) | 8);
    if (U32(e, 0x35c) != 0) fprintf(stderr, "rxcore: scene: AirAnimalSoaring SoundActions (006b9d50) left out: AUDIO BOUNDARY\n");
    return 0;
}
#ifndef RX_ORACLE
RX_FUNCTION(0x006cecf0, rx_soaring_vf5)
#endif

/* 006cf1b0 AirAnimalSoaring::vf19 (dt; RET 4). While the world runs: the dive angle +0x794 advances by 2 dt below pi, 0.5 dt above
 * (a slow climb, a fast dive), the circle angle +0x79c by +0x7ac a frame, the wobble angle +0x7a8 by 2 dt, each wrapped to 2 pi; the clip
 * phase +0x7b0 by (1 - sin dive) x AnimationSpeed x dt, wrapped at 1. The new point: the centre +0x750 plus (cos c, sin c) x (radius +
 * wobble x sin w) in x / z and cos(dive) x DiveAmount in y; outside the terrain's x / z bounds it is put back by Speed inside the other
 * side. Heading: the unit step from the current position (vf17); right = heading x up, up' = right x heading, the rows (up' x heading,
 * up', heading) scaled by +0x780 .. +0x788, the point; vf16. Drawn within 20 frames: the clip sampled by the phase step (or restarted). */
void rx_soaring_vf19(rx_addr e, float dt) {
    if (!ut_world_running(e)) return;
    RX_FRAME_ENTER(F, 0xc0);
    const float pi = 3.1415927410125732f, two_pi = 6.2831854820251465f, half_pi = 1.5707963705062866f;
    {
        const float a0 = F32(e, 0x794);
        const float a = (pi > a0 ? dt * 2.0f : dt * 0.5f) + a0;
        const float c = F32(e, 0x7ac) + F32(e, 0x79c);
        const float w = dt * 2.0f + F32(e, 0x7a8);
        SF32(e, 0x794, a); SF32(e, 0x79c, c); SF32(e, 0x7a8, w);
        if (a > two_pi) SF32(e, 0x794, a - two_pi);
        if (c > two_pi) SF32(e, 0x79c, c - two_pi);
        else if (0.0f > c) SF32(e, 0x79c, c + two_pi);
        if (w > two_pi) SF32(e, 0x7a8, w - two_pi);
    }
    const float old_phase = F32(e, 0x7b0);
    float phase = (1.0f - ut_kcos(F32(e, 0x794) + half_pi)) * F32(e, 0x7b4) * dt + old_phase;
    const float dphase = phase - old_phase;
    SF32(e, 0x7b0, phase);
    if (phase > 1.0f) SF32(e, 0x7b0, phase - 1.0f);
    ut_matrix(e, F);   /* (the original's frame; its rows are not read) */
    const rx_addr T = ut_terrain(e);
    float minx = -1e30f, minz = -1e30f, maxx = 1e30f, maxz = 1e30f;
    if (T) { maxx = F32(T, 0x44e0); maxz = F32(T, 0x44e4); minx = F32(T, 0x44d8); minz = F32(T, 0x44dc); }   /* (the original has a terrain) */
    const float wob = ut_kcos(F32(e, 0x7a8) + half_pi) * F32(e, 0x7a4);
    float P[3];
    ut_pos(e, F + 0x40); v3_get(F + 0x40, P);
    float y = -0.0f - ut_kcos(F32(e, 0x794)) * F32(e, 0x798) + F32(e, 0x754);
    const float c = F32(e, 0x79c), rr = F32(e, 0x7a0) + wob;
    float x = -0.0f - ut_kcos(c) * rr + F32(e, 0x750);
    float z = ut_kcos(c + half_pi) * rr + F32(e, 0x758);
    if (x > maxx) x = F32(e, 0x790) + minx;
    else if (minx > x) x = maxx - F32(e, 0x790);
    if (z > maxz) z = F32(e, 0x790) + minz;
    else if (minz > z) z = maxz - F32(e, 0x790);
    float D[3] = {x - P[0], y - P[1], z - P[2]};
    {
        const float l2 = D[0] * D[0] + D[1] * D[1] + D[2] * D[2];
        if (l2 > 0.0f) { const float k = 1.0f / sqrtf(l2); D[0] *= k; D[1] *= k; D[2] *= k; }
    }
    v3_put(e + 0x760, D);
    const float R[3] = {D[1] * 0.0f - D[2], D[2] * 0.0f - D[0] * 0.0f, D[0] - D[1] * 0.0f};
    v3_put(e + 0x770, R);
    const float U[3] = {D[2] * R[1] - D[1] * R[2], D[0] * R[2] - R[0] * D[2], R[0] * D[1] - D[0] * R[1]};   /* R x D */
    const float X[3] = {U[1] * D[2] - U[2] * D[1], U[2] * D[0] - U[0] * D[2], U[0] * D[1] - U[1] * D[0]};   /* U x D (00401630) */
    const float s0 = F32(e, 0x780), s1 = F32(e, 0x784), s2 = F32(e, 0x788);
    const rx_addr m = F + 0x60;
    SF32(m, 0x00, X[0] * s0); SF32(m, 0x04, X[1] * s0); SF32(m, 0x08, X[2] * s0); SF32(m, 0x0c, 0.0f);
    SF32(m, 0x10, U[0] * s1); SF32(m, 0x14, U[1] * s1); SF32(m, 0x18, U[2] * s1); SF32(m, 0x1c, 0.0f);
    SF32(m, 0x20, s2 * D[0]); SF32(m, 0x24, s2 * D[1]); SF32(m, 0x28, s2 * D[2]); SF32(m, 0x2c, 0.0f);
    SF32(m, 0x30, x); SF32(m, 0x34, y); SF32(m, 0x38, z); SF32(m, 0x3c, 1.0f);
    ut_set_matrix(e, m);
    if (!(U32(e, 0x340) + 0x14u < ut_frame())) {
        if (U32(e, 0x16c) != 0 && U32(e, 0x1f4) != 0) rx_character_entity_play_slot(e, U32(e, 0x1f4));
        else rx_character_sample_keyframes(e + 0x148, dphase);
        /* sound events +0x368 / +0x36c: none (AUDIO BOUNDARY, see vf5) */
    }
    RX_FRAME_LEAVE(F, 0xc0);
}
RX_FUNCTION(0x006cf1b0, rx_soaring_vf19)
