/* track_wear_session.inc -- TRACK WEAR (port addition, issue #45; game/track_wear.h), included by rx_session.c (it uses session_ok,
 * active_terrain, terrain_deform_bits and the terrain export cache).
 *
 * EROSION and KEEP TERRAIN are the game-side switches of game/track_wear.h. CARRY is the session's: the grid given to
 * rx_session_terrain_carry is copied to host memory and written into the terrain by the session's render boundary (frame_hook, right after
 * the game's own HFTerrainSurface::vf14): once when the terrain is first up with no level reset pending, and again after every level reset
 * vf14 consumed (the event's start, an activity restart). The write fills the three surfaces the deformation lives in - the two render
 * targets the stamps are drawn between (DeformablePatch +8 / +0xc) and the system memory surface the physics and the exports read
 * (+0x10) - so the next stamp deforms the carried ruts. The tyre-track decals are not carried. RESET TRACK drops the carry: its reset is
 * the untouched track. */
#include "../game/track_wear.h"

int rx_session_set_erosion(struct rx_session* s, float scale) {
    if (!session_ok(s) || s->state == RX_SESSION_ERROR) return 1;
    if (!(scale >= 0.0f && scale <= RX_EROSION_MAX)) { snprintf(s->error, sizeof s->error, "erosion: the scale is 0 to %g", (double)RX_EROSION_MAX); return 2; }
    if (scale != rx_track_erosion()) fprintf(stderr, "rxcore: EROSION %g%s\n", (double)scale, scale == 0.0f ? ": the track does not deform" : scale == 1.0f ? ": the original" : "");
    rx_track_erosion_set(scale);
    return 0;
}
float rx_session_erosion(const struct rx_session* s) { return s && s->magic == RX_SESSION_MAGIC ? rx_track_erosion() : 1.0f; }

int rx_session_set_keep_terrain(struct rx_session* s, int32_t on) {
    if (!session_ok(s) || s->state == RX_SESSION_ERROR) return 1;
    if ((on != 0) != rx_track_keep_terrain())
        fprintf(stderr, "rxcore: KEEP TERRAIN %s\n", on ? "on: a restart keeps the deformation (ruts, berms, tyre tracks)" : "off");
    rx_track_keep_terrain_set(on != 0);
    return 0;
}
int32_t rx_session_keep_terrain(const struct rx_session* s) { return s && s->magic == RX_SESSION_MAGIC ? (int32_t)rx_track_keep_terrain() : 0; }

static void track_wear_drop(struct rx_session* s) { free(s->wear_grid); s->wear_grid = NULL; s->wear_samples = 0; s->wear_state = 0; s->wear_terrain = 0; }

int rx_session_terrain_carry(struct rx_session* s, const float* grid, int32_t samples) {
    if (!session_ok(s) || s->state == RX_SESSION_ERROR) return 1;
    if (!grid) { track_wear_drop(s); return 0; }
    if (samples < 2 || samples > 8192) { snprintf(s->error, sizeof s->error, "terrain carry: %d samples", (int)samples); return 2; }
    const size_t n = (size_t)samples * (size_t)samples;
    float* copy = (float*)malloc(n * sizeof *copy);
    if (!copy) { snprintf(s->error, sizeof s->error, "terrain carry: out of memory"); return 2; }
    for (size_t i = 0; i < n; i++) { const float v = grid[i]; copy[i] = v >= 0.0f && v <= 1.0f ? v : RX_DEFORM_UNTOUCHED; }   /* (the surface range; a NaN is untouched) */
    track_wear_drop(s);
    s->wear_grid = copy; s->wear_samples = samples; s->wear_state = 1;
    return 0;
}
int32_t rx_session_terrain_carried(const struct rx_session* s) { return s && s->magic == RX_SESSION_MAGIC ? s->wear_state : 0; }

/* frame_hook, after rx_fx_terrain_sync(terrain): reset = vf14 consumed a level reset in this frame */
static void track_wear_after_sync(struct rx_session* s, rx_addr terrain, int reset) {
    if (!s->wear_grid || !terrain || U32(terrain, 0x44b8) != 0) return;   /* (a reset still pending: not the active scene yet) */
    if (s->wear_state == 2 && !reset && terrain == s->wear_terrain) return;
    const rx_addr P = terrain + 0x230;
    const uint32_t samples = U32(terrain, 0x44c0);
    uint32_t pitch[3] = {0, 0, 0};
    const rx_addr bits[3] = {terrain_deform_bits(terrain, &pitch[0]), U32(P, 8) ? rx_d3d_bits(U32(P, 8), 0, &pitch[1]) : 0, U32(P, 0xc) ? rx_d3d_bits(U32(P, 0xc), 0, &pitch[2]) : 0};
    if (!bits[0] || !bits[1] || !bits[2]) return;   /* (no CPU-visible deformation surfaces yet: tried again at the next frame) */
    /* (another terrain than the carried one's: the load's own scene has one too; the carry waits for a terrain of its size) */
    if (samples != (uint32_t)s->wear_samples || pitch[0] < 4u * samples || pitch[1] != pitch[0] || pitch[2] != pitch[0]) return;
    const size_t row = 4u * (size_t)samples;
    for (int k = 0; k < 3; k++)
        for (uint32_t z = 0; z < samples; z++) memcpy(rx_base + bits[k] + (size_t)z * pitch[k], s->wear_grid + (size_t)z * samples, row);
    rx_d3d_track_note(U32(terrain, 0x240), 0, 0, (int32_t)samples, (int32_t)samples);
    terrain_dirty_invalidate(&s->terrain_cache);
    if (s->wear_state != 2 || terrain != s->wear_terrain) fprintf(stderr, "rxcore: TERRAIN CARRY: the carried deformation (%u x %u) is the prepared state of this terrain\n", samples, samples);
    s->wear_state = 2; s->wear_terrain = terrain;
}
