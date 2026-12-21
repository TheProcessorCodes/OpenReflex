/* freeride_track_boundary_test.c -- FREE RIDE TRACK BOUNDARY (port addition, game/map_scale.h rx_ms_track_boundary, game/free_ride_borders.h
 * rx_frb_cannonball_for) fixtures. Link with the current core objects (tools/freeride_track_boundary_test.sh). No oracle claim: the rule is a
 * port addition; the test pins the gate RuleCannonball (race_rules.c 0051a300) and the camera's cannon test (loop_player.c 0054c348) read:
 *   - FREE RIDE WITHOUT BORDERS off (mode 0): the band is never skipped (the original bit for bit), stock level or custom track;
 *   - the option on (mode 1), a stock level: a human's Free Ride skips the band (w-reyesborders, unchanged);
 *   - the option on, a mounted custom track (its own "<level>-cb", the Untamed freestyle worlds' boundary): the band stays;
 *   - an AI rider, and the UI world's Free Ride (mode 4: MotoSkills, the garage's test ride): never skipped (rx_frb_for's own gate);
 *   - rx_frb_for itself (the reset zones, triggers, the edge zone) is unchanged by a custom track.
 * FREE RIDE TRACK REGION (map_scale.h rx_ms_track_region_*: Untamed's freestyle reset region, 1:1): the asset parses (bad magic, version
 * or size: no region), the point test is 006a6e90's, and rx_ms_track_region_check remembers the vehicle's last ground spot only while
 * the vehicle and the spot are outside, puts back (1) with that spot written back when the vehicle enters, falls back to the
 * out-of-bounds reset (2) without one, and waits while a reset runs.
 * The headless rides over a built track are the script's second part (freeride_borders with FRB_MOUNT, the "reg" probes). */
#include "rx_mem.h"
#include "rx_fn.h"
#include "rx_image.h"
#include "map_scale.h"
#include "free_ride_borders.h"
#include <stdio.h>
#include <string.h>

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #c); return 1; } } while (0)
enum { PLAYER = 0x2000000, ACT = 0x2010000, VEH = 0x2020000, REG = 0x2030000 };

static void player(uint32_t computer, uint32_t act_type, uint32_t act_mode) {
    memset(rx_base + PLAYER, 0, 0x2000); memset(rx_base + ACT, 0, 0x1000);
    SU32(PLAYER, 0x10, computer); SU32(PLAYER, 0x94, ACT);
    SU32(ACT, 0x23c, act_type); SU32(ACT, 0x238, act_mode);
}

static int expect(uint32_t mode, int custom, uint32_t computer, uint32_t act_type, uint32_t act_mode, uint32_t want_skip, uint32_t want_frb, const char* what) {
    rx_frb_set(mode); rx_ms_set_custom_track(custom); player(computer, act_type, act_mode);
    const uint32_t skip = rx_frb_cannonball_for(PLAYER), frb = rx_frb_for(PLAYER);
    if (skip != want_skip || frb != want_frb) {
        fprintf(stderr, "FAIL %s: band skipped %u (want %u), borders gate %u (want %u)\n", what, skip, want_skip, frb, want_frb);
        return 1;
    }
    printf("ok   %-62s band %s, borders gate %u\n", what, skip ? "skipped" : "kept", frb);
    return 0;
}

int main(void) {
    CHECK(rx_mem_init()); CHECK(rx_image_load(NULL) == 0); CHECK(rx_image_load_crt(NULL) == 0);
    rx_set_sp(0x3000000);

    rx_ms_set_custom_track(0); CHECK(rx_ms_track_boundary() == 0);
    rx_ms_set_custom_track(1); CHECK(rx_ms_track_boundary() == 1);

    /*           mode custom AI type mode  skip frb */
    CHECK(!expect(0, 0, 0, 8, 1, 0, 0, "borders original, stock level, human Free Ride"));
    CHECK(!expect(0, 1, 0, 8, 1, 0, 0, "borders original, custom track, human Free Ride"));
    CHECK(!expect(1, 0, 0, 8, 1, 1, 1, "borders open, stock level (FR_Gibson ...), human Free Ride"));
    CHECK(!expect(1, 1, 0, 8, 1, 0, 1, "borders open, custom track (its own -cb), human Free Ride"));
    CHECK(!expect(1, 0, 1, 8, 1, 0, 0, "borders open, stock level, AI rider"));
    CHECK(!expect(1, 1, 1, 8, 1, 0, 0, "borders open, custom track, AI rider"));
    CHECK(!expect(1, 0, 0, 8, 4, 0, 0, "borders open, UI world's Free Ride (mode 4)"));
    CHECK(!expect(1, 1, 0, 2, 1, 0, 0, "borders open, custom track, a race activity"));

    /* the region: two triangles making the square x 100..200, z 100..200 */
    {
        static const float tri[12] = {100, 100, 200, 100, 200, 200, 100, 100, 200, 200, 100, 200};
        SU32(REG, 0, 0x52435852u); SU32(REG, 4, 1); SU32(REG, 8, 2);
        for (int i = 0; i < 12; i++) SF32(REG, 12 + 4 * i, tri[i]);
        rx_ms_track_region_set(REG, 12 + 48); CHECK(rx_ms_track_region_count() == 2);
        CHECK(rx_ms_track_region_hit(150, 150) && rx_ms_track_region_hit(120, 180) && rx_ms_track_region_hit(180, 120));
        CHECK(!rx_ms_track_region_hit(99, 150) && !rx_ms_track_region_hit(150, 201) && !rx_ms_track_region_hit(-150, -150));
        SU32(REG, 4, 3); rx_ms_track_region_set(REG, 60); CHECK(rx_ms_track_region_count() == 0);       /* another version: none */
        SU32(REG, 4, 1); rx_ms_track_region_set(REG, 59); CHECK(rx_ms_track_region_count() == 0);       /* short: none */
        SU32(REG, 0, 0); rx_ms_track_region_set(REG, 60); CHECK(rx_ms_track_region_count() == 0);       /* not RXCR: none */
        SU32(REG, 0, 0x52435852u); rx_ms_track_region_set(REG, 60); CHECK(rx_ms_track_region_count() == 2);
        player(0, 8, 1); memset(rx_base + VEH, 0, 0x400);
        #define POS(x, z) (SF32(VEH, 0xc0, x), SF32(VEH, 0xc8, z))
        #define SPOT(x, z, w) (SF32(VEH, 0x200, x), SF32(VEH, 0x208, z), SF32(VEH, 0x21c, w))
        POS(150, 150); SPOT(150, 150, 1); CHECK(rx_ms_track_region_check(PLAYER, VEH) == 2);           /* inside, nothing remembered */
        POS(50, 150); SPOT(60, 150, 0.5f); CHECK(rx_ms_track_region_check(PLAYER, VEH) == 0);           /* outside: spot (60, 150) kept */
        POS(90, 150); SPOT(95, 150, 0.7f); CHECK(rx_ms_track_region_check(PLAYER, VEH) == 0);           /* outside: spot (95, 150) kept */
        POS(98, 150); SPOT(110, 150, 0.9f); CHECK(rx_ms_track_region_check(PLAYER, VEH) == 0);          /* outside, but its spot inside: (95, 150) stays */
        POS(105, 150); SPOT(110, 150, 0.9f); CHECK(rx_ms_track_region_check(PLAYER, VEH) == 1);         /* entered: put back */
        CHECK(F32(VEH, 0x200) == 95.0f && F32(VEH, 0x208) == 150.0f && F32(VEH, 0x21c) == 0.7f);        /* the remembered spot written back */
        POS(105, 150); SF32(PLAYER, 0x116c, 1.0f); CHECK(rx_ms_track_region_check(PLAYER, VEH) == 0); /* a reset runs: wait */
        SF32(PLAYER, 0x116c, 0.0f);
        printf("ok   %-62s 2 triangles, the put-back spot (95, 150)\n", "FREE RIDE TRACK REGION: asset, test, remembered spot, put-back");
        /* version 2: the triangles and a 4 x 4 grid of 100 ft cells from (-200, -200): reset cells (3, 0) and (0, 2); off the grid: reset */
        SU32(REG, 4, 2);
        const uint32_t g = 12 + 48;
        SF32(REG, g, -200.0f); SF32(REG, g + 4, -200.0f); SF32(REG, g + 8, 100.0f); SU32(REG, g + 12, 4);
        SU8(REG, g + 16, (uint8_t)(1u << 3)); SU8(REG, g + 17, (uint8_t)(1u << 0));     /* bit 3 (cell 3, 0), bit 8 (cell 0, 2) */
        rx_ms_track_region_set(REG, g + 16 + 2); CHECK(rx_ms_track_region_count() == 2);
        CHECK(rx_ms_track_region_hit(150, -150) && rx_ms_track_region_hit(-150, 50));            /* the two reset cells */
        CHECK(rx_ms_track_region_hit(150, 150) && rx_ms_track_region_hit(120, 180));             /* the triangles still */
        CHECK(!rx_ms_track_region_hit(-150, -150) && !rx_ms_track_region_hit(50, 50) && !rx_ms_track_region_hit(-50, 150));
        CHECK(rx_ms_track_region_hit(-201, 0) && rx_ms_track_region_hit(0, 200.5f) && rx_ms_track_region_hit(5000, 5000)); /* off the grid */
        rx_ms_track_region_set(REG, g + 16 + 1); CHECK(rx_ms_track_region_count() == 0);         /* a short grid: none */
        printf("ok   %-62s grid cells, off-grid reset, the triangles kept\n", "FREE RIDE TRACK REGION version 2: the closed perimeter's grid");
        rx_ms_track_region_set(0, 0); CHECK(rx_ms_track_region_count() == 0);
    }

    CHECK(rx_sp() == 0x3000000);
    rx_frb_set(0); rx_ms_set_custom_track(0);
    rx_mem_shutdown();
    puts("PASS FREE RIDE TRACK BOUNDARY: a custom track's own cannonball band stays with FREE RIDE WITHOUT BORDERS on; stock levels keep the option's rule; the track's reset region puts a rider back where he last stood outside it");
    return 0;
}
