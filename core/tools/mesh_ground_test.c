/* mesh_ground_test.c -- MESH GROUND (port addition, game/map_scale.h rx_ms_mesh_ground) fixtures. Link with the current core objects
 * (tools/mesh_ground_test.sh). No oracle claim: the rule is a port addition; the test pins the marker a track ships:
 *   - nothing set: off (every stock level and every other custom track: the original's wheel code);
 *   - the asset body "RXMG", version 1, flags bit 0: on;
 *   - a wrong magic, another version, a clear flag bit, a short body, no data: off;
 *   - setting 0 after a good marker clears it (the next level's load);
 *   - RESEAT (issue #60): flags bit 1 with bit 0 on a good marker: on; bit 0 alone, bit 1 alone, another version: off.
 * What the flag changes in the wheel code (world_veh_wheels.c, vehicle_atv_wheels.c, race_misc_vehicle.c) is ridden headless on a
 * built all-mesh track by the script's second part (tools/freeride_borders.c with FRB_MOUNT). */
#include "rx_mem.h"
#include "rx_fn.h"
#include "rx_image.h"
#include "map_scale.h"
#include <stdio.h>
#include <string.h>

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #c); return 1; } } while (0)
enum { MARK = 0x2000000 };

static void marker(uint32_t magic, uint32_t version, uint32_t flags) { SU32(MARK, 0, magic); SU32(MARK, 4, version); SU32(MARK, 8, flags); }

int main(void) {
    CHECK(rx_mem_init()); CHECK(rx_image_load(NULL) == 0); CHECK(rx_image_load_crt(NULL) == 0);
    rx_set_sp(0x3000000);

    CHECK(rx_ms_mesh_ground() == 0);                                                    /* nothing loaded */
    marker(0x474d5852u, 1, 1); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 1);
    rx_ms_mesh_ground_set(0, 0); CHECK(rx_ms_mesh_ground() == 0);                       /* the next level clears it */
    marker(0x474d5852u, 1, 3); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 1);   /* other bits are ignored */
    marker(0x52435852u, 1, 1); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 0);   /* "RXCR": the reset region's magic */
    marker(0x474d5852u, 2, 1); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 0);   /* another version */
    marker(0x474d5852u, 1, 0); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 0);   /* the flag bit clear */
    marker(0x474d5852u, 1, 1); rx_ms_mesh_ground_set(MARK, 8); CHECK(rx_ms_mesh_ground() == 0);    /* a short body */
    rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 1);
    rx_ms_mesh_ground_set(0, 12); CHECK(rx_ms_mesh_ground() == 0);                      /* no data */
    /* RESEAT (issue #60): bit 1, read only with bit 0 and a good marker */
    marker(0x474d5852u, 1, 1); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 1 && rx_ms_mesh_ground_reseat() == 0);   /* bit 0 alone: no reseat */
    marker(0x474d5852u, 1, 3); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 1 && rx_ms_mesh_ground_reseat() == 1);
    marker(0x474d5852u, 1, 2); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 0 && rx_ms_mesh_ground_reseat() == 0);   /* bit 1 alone */
    marker(0x474d5852u, 2, 3); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground() == 0 && rx_ms_mesh_ground_reseat() == 0);   /* another version */
    marker(0x474d5852u, 1, 3); rx_ms_mesh_ground_set(MARK, 12); CHECK(rx_ms_mesh_ground_reseat() == 1);
    rx_ms_mesh_ground_set(0, 0); CHECK(rx_ms_mesh_ground() == 0 && rx_ms_mesh_ground_reseat() == 0);                               /* the next level clears it */
    CHECK(rx_ms_mesh_ground_respawn_y(1.0f, 50.0f, 2.0f, 10.0f) == 50.0f);              /* without RESEAT the respawn keeps the highest ground */
    puts("PASS MESH GROUND (marker fixtures)");
    return 0;
}
