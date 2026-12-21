/* spline_collision.c -- PORT ADDITION (not original game code; inv-train prototype, 2026-11-27): MOVING COLLISION, the collision of a
 * spline-riding entity (AnimEntitySplineAnimLoop) that carries an AnimationCollisionAsset.
 *
 * Reflex's AnimEntitySplineAnimLoop (006ba690) reads no collision: its vehicles move through everything. MX vs ATV Untamed authored one
 * for the moving entities whose riders should hit them (Lakewood's train: 22 cars and connectors, a kind-19 collis of node-bound box and
 * cylinder primitives; Greenfield's combine), which the Reflex executable cannot read (its collis loader takes kinds 0, 2, 11, 15, 16, 17, 22).
 * The Untamed importer writes them as a plain kind-15 primitive list in the model's frame and names it in the entity's RSData as
 * AnimationCollisionAsset (a field only it writes). Here, on a custom track only:
 *   rx_spline_collision_add (from the spline loop's loader, vf5): the asset becomes one static object of the entity's scene's physics world
 *     (rx_static_add_asset, as a CollisionEntity's), at the entity's matrix;
 *   rx_spline_collision_update (at the top of the physics world's solver dispatch, every physics step, before the vehicles collect their
 *     nearby statics): each object's pose (position +0, orientation quaternion +0x10 of its static record) set from the entity's world
 *     matrix as the spline left it, and its broadphase box updated (00773ad0, the original's own static grid update).
 * The object is a static: the contact code sees it as a wall at its pose of this step, with no velocity of its own (a bike ridden into it
 * hits it; a car moving into a bike pushes it out by the penetration correction). Nothing changes for a level without the field. */
#include "build_scene_int.h"
#include "build_collision.h"
#include "build_world.h"
#include "build_alloc.h"
#include "map_scale.h"
#include "phys_static_objects.h"
#include "world_veh.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define SC_MAX 128
static struct { rx_addr e, world, ref; } g_sc[SC_MAX];
static int g_sc_n;
static uint32_t g_sc_updates;

int rx_spline_collision_count(void) { return g_sc_n; }
uint32_t rx_spline_collision_updates(void) { return g_sc_updates; }
/* the tool's view: entry i's entity and its static record index (-1: none) */
int rx_spline_collision_entry(int i, rx_addr* e, int32_t* index) {
    if (i < 0 || i >= g_sc_n) return 0;
    if (e) *e = g_sc[i].e;
    if (index) *index = g_sc[i].ref ? (int32_t)U32(g_sc[i].ref, 8) : -1;
    return 1;
}
void rx_spline_collision_reset(void) { g_sc_n = 0; g_sc_updates = 0; }

/* the static's owner (record +0x30): the contacts take it for a CollisionEntity (a rider's body hit tests its type, vf22 0x58: a DropGate's
 * 0x1033 is passed by, anything else wrecks a fast rider; the collision audio reads its material +0x14c and hardness +0x150). A hidden
 * CollisionEntity (the temporary constructor of build_collision.c), never in the scene, with the entity's scene, matrix and audio material
 * (the RSData's CollisionAudioMaterial when it has one: Untamed's train has Metal) */
static rx_addr owner_make(rx_addr e, int32_t material) {
    const rx_addr o = rx_reflex_aligned_alloc(0x1a0);
    if (!o) return 0;
    for (uint32_t k = 0; k < 0x1a0; k += 4) SU32(o, k, 0);
    rx_collision_entity_construct_temp(o);
    SU32(o, 0x10, U32(e, 0x10));
    for (uint32_t k = 0; k < 0x40; k += 4) SU32(o, 0x30 + k, U32(e, 0x30 + k));
    SU32(o, 0x14c, material > 0 ? (uint32_t)material : 0);
    SU32(o, 0x150, 5);
    return o;
}

void rx_spline_collision_add(rx_addr e, rx_addr h, int32_t material) {
    if (!rx_ms_custom_track() || !h || !U32(h, 0x44) || !U32(U32(h, 0x44), 0x10)) return;
    const uint32_t kind = U32(U32(U32(h, 0x44), 0x10), 4);
    if (kind != 15 && kind != 11 && kind != 17) { fprintf(stderr, "rxcore: moving collision: collis kind %u is not taken\n", kind); return; }
    if (g_sc_n >= SC_MAX) { fprintf(stderr, "rxcore: moving collision: more than %d entities\n", SC_MAX); return; }
    const rx_addr world = rx_phys_world_of_scene(U32(e, 0x10));
    if (!world) return;
    RX_FRAME_ENTER(F, 0x50);
    SU32(F, 0, 0); SU32(F, 4, 0);
    { uint32_t a = F + 0x10; scene_vcall(e, 0x3c, 1, &a); }   /* vf15: the entity's world matrix at load */
    rx_static_add_asset(world, F, F + 0x10, 0, 1, h, 0);
    const rx_addr ref = U32(F, 4);    /* the handle's reference (kept for the session, as the Alive gate's bar) */
    RX_FRAME_LEAVE(F, 0x50);
    if (!ref) return;
    const rx_addr owner = owner_make(e, material);
    if (owner) SU32(U32(world, 0x19c0) + (U32(ref, 8) << 6), 0x30, owner);
    g_sc[g_sc_n].e = e; g_sc[g_sc_n].world = world; g_sc[g_sc_n].ref = ref; g_sc_n++;
}

/* the entity's destructor (006ba5f0, anim_entity_dtors.c): its static object goes with it (the reference dropped; at 0 the record is
 * removed from the world, 00773e10, as a CollisionEntity's), so nothing of it stays in a world that outlives the scene. (The owner's 0x1a0
 * bytes stay allocated: nothing else holds them.) */
void rx_spline_collision_remove(rx_addr e) {
    for (int i = 0; i < g_sc_n; i++) {
        if (g_sc[i].e != e) continue;
        const rx_addr r = g_sc[i].ref;
        if (r) { SU32(r, 0, U32(r, 0) - 1); if (!U32(r, 0)) rx_static_record_free(r); }
        g_sc[i] = g_sc[--g_sc_n];
        i--;
        if (g_sc_n == 0) fprintf(stderr, "rxcore: MOVING COLLISION: the last moving static object removed with its entity\n");
    }
}

void rx_spline_collision_update(rx_addr world) {
    for (int i = 0; i < g_sc_n; i++) {
        if (g_sc[i].world != world || !g_sc[i].ref) continue;
        const rx_addr r = g_sc[i].ref, vec = world + 0x19b4;
        const uint32_t idx = U32(r, 8);
        if (idx >= (uint32_t)((int32_t)(U32(vec, 0x10) - U32(vec, 0xc)) >> 6)) continue;
        const rx_addr rec = U32(vec, 0xc) + (idx << 6);
        RX_FRAME_ENTER(F, 0xa0);
        /* the entity's world matrix: vf15 (slot 0x3c), the root matrix of its model instance, as the spline job left it (+0x30 is not
         * kept by a character entity) */
        const rx_addr M = F + 0x60;
        { uint32_t a = M; scene_vcall(g_sc[i].e, 0x3c, 1, &a); }
        /* the rotation rows without the entity's scale (the spline job scales them by +0x378 / +0x37c / +0x380) */
        for (uint32_t row = 0; row < 3; row++) {
            float x = F32(M, 16 * row), y = F32(M, 16 * row + 4), z = F32(M, 16 * row + 8);
            const float l = sqrtf(x * x + y * y + z * z);
            if (l > 1e-6f) { x /= l; y /= l; z /= l; }
            SF32(F + 0x10, 16 * row, x); SF32(F + 0x10, 16 * row + 4, y); SF32(F + 0x10, 16 * row + 8, z); SF32(F + 0x10, 16 * row + 12, 0.0f);
        }
        for (uint32_t k = 0x30; k < 0x40; k += 4) SU32(F + 0x10, k, U32(M, k));
        rx_world_matrix3_to_quaternion_to(F, F + 0x10);
        const uint32_t x = U32(M, 0x30), y = U32(M, 0x34), z = U32(M, 0x38);
        SU32(rec, 0, x); SU32(rec, 4, y); SU32(rec, 8, z); SU32(rec, 0xc, z);
        for (uint32_t k = 0; k < 0x10; k += 4) SU32(rec + 0x10, k, U32(F, k));
        RX_FRAME_LEAVE(F, 0xa0);
        rx_static_body_update_grid(vec, (int32_t)idx);
        g_sc_updates++;
    }
}
