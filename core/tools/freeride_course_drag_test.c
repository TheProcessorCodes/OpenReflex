/* freeride_course_drag_test.c -- FREE RIDE COURSE DRAG (port addition, game/map_scale.h rx_ms_free_ride_course_drag) fixtures.
 * Link with the current core objects (tools/freeride_course_drag_test.sh). No oracle claim: the rule is a port addition; the test pins
 * that 00461760 rx_world_terrain_layer1_factor keeps the original's factors everywhere but a custom track's Free Ride.
 *
 * A hand-built terrain (+0x44ac the zone object, its +0x44 a packed grid of two levels, 2 x 2 cells each, 8 bits a sample; +0x44d0 /
 * +0x44d4 the 100 x 100 ft world) whose layer 1 holds the drag classes 0 / 1 / 2 / 3 and layer 0 the grip materials 5 / 4 / 3 / 2:
 *   - stock level (rx_ms_custom_track 0), Free Ride or National: 0, 0.25, 0.75, 1 (the original)
 *   - custom track, National / Supercross (races, practice): 0, 0.25, 0.75, 1 (unchanged)
 *   - custom track, Free Ride ("FreeRide", any case): 0, 0.25, 0.25, 0.25 (off-course and grass read as the course)
 *   - layer 0 (grip) reads its raw materials in every case. */
#include "rx_mem.h"
#include "rx_fn.h"
#include "rx_image.h"
#include "world_veh.h"
#include "phys_terrain.h"
#include "map_scale.h"
#include "build_activity.h"
#include "build_globals.h"
#include <stdio.h>
#include <string.h>

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #c); return 1; } } while (0)
enum { TERRAIN = 0x2000000, ZONES = 0x2010000, GRID = 0x2020000, DATA0 = 0x2030000, DATA1 = 0x2031000, POINT = 0x2040000 };

/* the four cells' points: index = floor(2u) * 2 + trunc(2v) with u = (50 + x) / 100, v = (50 - z) / 100 */
static const float cell_x[4] = {-25.0f, -25.0f, 25.0f, 25.0f}, cell_z[4] = {25.0f, -25.0f, 25.0f, -25.0f};
static const uint8_t drag_class[4] = {0, 1, 2, 3}, grip_material[4] = {5, 4, 3, 2};

static void setup(void) {
    memset(rx_base + TERRAIN, 0, 0x50000);
    SU32(TERRAIN, 0x44ac, ZONES); SF32(TERRAIN, 0x44d0, 100.0f); SF32(TERRAIN, 0x44d4, 100.0f);
    SU32(ZONES, 0x44, GRID);
    SU32(GRID, 0x10, 0);   /* per-level packing (007f8e00) */
    for (uint32_t l = 0; l < 2; l++) {
        SF32(GRID, 0x48 + 4 * l, 2.0f); SF32(GRID, 0x38 + 4 * l, 2.0f); SU32(GRID, 0x68 + 4 * l, 8);
        SU32(GRID, 0x88 + 4 * l, l ? DATA1 : DATA0);
    }
    for (uint32_t i = 0; i < 4; i++) { SU8(DATA0, i, grip_material[i]); SU8(DATA1, i, drag_class[i]); }
}

static void event(const char* type, int custom) {
    rx_event_spec e; rx_event_spec_default(&e);
    snprintf(e.event_type, sizeof e.event_type, "%s", type);
    rx_event_set_spec(&e);
    rx_ms_set_custom_track(custom);
}

static float drag_at(uint32_t i) {
    SF32(POINT, 0, cell_x[i]); SF32(POINT, 4, 0.0f); SF32(POINT, 8, cell_z[i]); SF32(POINT, 12, 0.0f);
    return rx_world_terrain_layer1_factor(POINT, TERRAIN).v[0];
}
static uint32_t layer_at(uint32_t i, uint32_t layer) {
    SF32(POINT, 0, cell_x[i]); SF32(POINT, 4, 0.0f); SF32(POINT, 8, cell_z[i]); SF32(POINT, 12, 0.0f);
    return phys_terrain_material_at(TERRAIN, POINT, layer, NULL, NULL);
}

/* the expected factors: the original's (0, 0.25, 0.75, 1) or the Free Ride's (0, 0.25, 0.25, 0.25) */
static int expect(int free_ride, const char* what) {
    static const float original[4] = {0.0f, 0.25f, 0.75f, 1.0f}, course[4] = {0.0f, 0.25f, 0.25f, 0.25f};
    for (uint32_t i = 0; i < 4; i++) {
        const float want = free_ride ? course[i] : original[i], got = drag_at(i);
        if (got != want) { fprintf(stderr, "FAIL %s: drag class %u -> %g, want %g\n", what, drag_class[i], (double)got, (double)want); return 1; }
        if (layer_at(i, 1) != drag_class[i]) { fprintf(stderr, "FAIL %s: layer 1 raw %u, want %u\n", what, layer_at(i, 1), drag_class[i]); return 1; }
        if (layer_at(i, 0) != grip_material[i]) { fprintf(stderr, "FAIL %s: layer 0 %u, want %u\n", what, layer_at(i, 0), grip_material[i]); return 1; }
    }
    printf("ok   %-44s drag 0/1/2/3 -> %g %g %g %g\n", what, (double)drag_at(0), (double)drag_at(1), (double)drag_at(2), (double)drag_at(3));
    return 0;
}

int main(void) {
    CHECK(rx_mem_init()); CHECK(rx_image_load(NULL) == 0); CHECK(rx_image_load_crt(NULL) == 0);
    rx_crt_startup();   /* msvcr90's startup data: the SSE2 libm paths floor (007f8e00) takes */
    rx_set_sp(0x3000000);
    setup();
    for (uint32_t i = 0; i < 4; i++) CHECK(layer_at(i, 1) == drag_class[i]);   /* the fixture's grid reads back */

    event("FreeRide", 0);   CHECK(!expect(0, "stock level, Free Ride (original)"));
    event("National", 0);   CHECK(!expect(0, "stock level, National (original)"));
    event("National", 1);   CHECK(!expect(0, "custom track, National (race unchanged)"));
    event("Supercross", 1); CHECK(!expect(0, "custom track, Supercross (race unchanged)"));
    event("FreeRide", 1);   CHECK(!expect(1, "custom track, Free Ride (course drag)"));
    event("freeride", 1);   CHECK(!expect(1, "custom track, freeride (any case)"));
    event("FreeRide", 0);   CHECK(!expect(0, "custom track unmounted, Free Ride (original)"));

    /* the helper alone: classes 0 / 1 pass, 2 / 3 / 7 read 1 only in a custom Free Ride */
    event("FreeRide", 1);
    CHECK(rx_ms_free_ride_course_drag(0) == 0 && rx_ms_free_ride_course_drag(1) == 1);
    CHECK(rx_ms_free_ride_course_drag(2) == 1 && rx_ms_free_ride_course_drag(3) == 1 && rx_ms_free_ride_course_drag(7) == 1);
    event("National", 1);
    CHECK(rx_ms_free_ride_course_drag(2) == 2 && rx_ms_free_ride_course_drag(3) == 3);

    CHECK(rx_sp() == 0x3000000);
    rx_ms_set_custom_track(0);
    rx_mem_shutdown();
    puts("PASS FREE RIDE COURSE DRAG: a custom track's Free Ride reads drag classes 2 / 3 as the course's 1; races and stock levels keep the original");
    return 0;
}
