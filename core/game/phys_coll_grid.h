/* phys_coll_grid.h -- the broadphase grid (0x00882xxx) with its SIMD integer helpers, the floor-to-integer kernel and the
 * int64 helpers. LTCG register conventions (native/game/notes/collision.md): the Int4 helpers take xmm0 / xmm1 and return xmm0
 * (signed 32-bit integer lanes, held bit for bit in the lanes of an rx_v4); the grid functions take the grid in ESI. */
#pragma once
#include "phys_vec.h"
#ifdef __cplusplus
extern "C" {
#endif
/* integer lanes of an rx_v4 (bit patterns) */
rx_v4 phys_int4_gt_mask(rx_v4 a, rx_v4 b);                          /* 00882170 Int4GreaterMask */
rx_v4 phys_int4_below_flags(rx_v4 a, rx_v4 b, uint32_t* flags);     /* 008821e0 Int4BelowFlags */
rx_v4 phys_int4_min(rx_v4 a, rx_v4 b);                              /* 00882290 Int4Min */
rx_v4 phys_int4_max(rx_v4 a, rx_v4 b);                              /* 00882300 Int4Max */
rx_v4 phys_vec4_floor_to_int(rx_v4 x);                              /* 0069b2f0 Vec4FloorToInt */
/* 0069b400 Vec4StoreAligned: stores x at (dest & ~15) unless dest is null; returns the xmm0 the original leaves */
rx_v4 phys_vec4_store_aligned(rx_v4 x, rx_addr dest);

/* the grid object (see phys_coll_grid.c for the layout) */
void phys_grid_query_cells(rx_addr grid, rx_addr lo, rx_addr hi);   /* 00882d90 BroadphaseGrid_QueryCells */
void phys_grid_query_boxes(rx_addr grid, rx_addr lo, rx_addr hi);   /* 00883020 BroadphaseGrid_QueryBoxes */
void phys_grid_insert(rx_addr grid, uint32_t id);                   /* 008826d0 BroadphaseGrid_Insert */
void phys_grid_remove(rx_addr grid, uint32_t id);                   /* 00882980 BroadphaseGrid_Remove */
/* the same with the original's frame (its helpers' too): E = the return slot, the caller's EBP / EBX / EDI (they are pushed) */
void phys_grid_remove_fr(rx_addr grid, uint32_t id, rx_addr E, uint32_t ebp, uint32_t ebx, uint32_t edi);
void phys_grid_update(uint32_t id, rx_addr object, rx_addr lo, rx_addr hi); /* 0084a1a0 BroadphaseGrid_Update */

/* KEYED CAP (PORT ADDITION, w-keyedcap; not original game code). The grid's box arrays (+0x41c / +0x420) hold `capacity` ids (+0x40c)
 * and are indexed by the record's index; the original writes them with no check, so a record past the capacity (the event world's keyed
 * props past 2,000) wrote past the blocks.
 *  - phys_grid_box_slot(grid, id): 1 when the id has a box slot. Past the capacity: on the grid made growable (below) the box arrays are
 *    reallocated first (capacity doubled, at least id + 1, at most RX_GRID_BOX_MAX); otherwise, or past the maximum, 0: the caller leaves
 *    the object out of the broadphase (a hard stop: it collides with nothing, nothing is written past a block) and it is counted
 *    (phys_grid_dropped) with a log line for the first few. Every box read / write by id goes through this test (insert, remove, update,
 *    the slot clear, the extent union, the kinematic box read); for an id under the capacity it is a no-op, so a level that stays under
 *    the original capacities runs as before, bit for bit (no allocation, no write changes).
 *  - phys_grid_set_growable(grid): the one grid that may grow: the event world's keyed grid on a mounted custom track
 *    (rx_ms_custom_track(), known at the world's construction; build_world.c). Any grid constructed at that address afterwards forgets it
 *    (rx_bp_grid_construct calls phys_grid_forget); the host static goes back to 0 with the core's statics at session destroy.
 *  - On that grid, while MESH GROUND is set (rx_ms_mesh_ground(): the Untamed all-mesh free ride worlds; set by the track load before
 *    the world's finalize re-inserts every prop), a full cell (+0x414 ids) is grown (ids per cell doubled, at most RX_GRID_CELL_MAX, the
 *    cell lists re-laid out) instead of the original's "last slot overwritten". Every other grid and level: the original rule.
 *  - STATIC CELLS (issue #64): phys_grid_set_cells_growable(grid) names the event world's STATIC grid on a mounted custom track
 *    (build_world.c, as above; forgotten the same way). While MESH GROUND is set, a full cell of it (500 ids) grows the same way, up to
 *    RX_GRID_STATIC_CELL_MAX, instead of losing a collision object (Lakewood's national rut mesh puts 382 ground clusters into one cell).
 *    Its box arrays never grow (the static vector holds 20,000 records and stops the load past them). Under 500 ids a cell: as before. */
#define RX_GRID_BOX_MAX  16384u
#define RX_GRID_CELL_MAX 640u
#define RX_GRID_STATIC_CELL_MAX 2000u
int      phys_grid_box_slot(rx_addr grid, uint32_t id);
void     phys_grid_set_growable(rx_addr grid);
void     phys_grid_set_cells_growable(rx_addr grid);   /* STATIC CELLS (issue #64): the static grid whose full cells may grow */
void     phys_grid_forget(rx_addr grid);
int      phys_grid_is_growable(rx_addr grid);
uint32_t phys_grid_dropped(void);        /* ids refused a box slot so far (each refusal counted, also repeats of the same id) */
uint32_t phys_grid_cell_grows(void);     /* times a cell list was grown */
uint32_t phys_grid_box_grows(void);      /* times the box arrays were grown */

uint64_t phys_int64_load(rx_addr self);                             /* 0088bd90 FUN_0088bd90 */
uint64_t phys_int64_assign(rx_addr self, rx_addr src);              /* 0088bd50 FUN_0088bd50: returns the (lo, hi) it copied */
void phys_int64_add(rx_addr self, rx_addr out, uint32_t lo, uint32_t hi);   /* 0088be10 FUN_0088be10 */
#ifdef __cplusplus
}
#endif
