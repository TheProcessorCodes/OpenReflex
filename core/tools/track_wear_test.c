/* track_wear_test.c -- TRACK WEAR headless (game/track_wear.h, api/track_wear_session.inc; issue #45), through the product session only:
 *   track_wear_test <install root> [level (NAT_Concord)] [location id (7)] [race seconds (25)]
 * Four sessions of the same lap race, one after the other (create -> destroy -> create), the local rider on the throttle along the race line
 * with the game's default keys and three computer riders:
 *   A  erosion 1 (the original)          the race deforms the track; its grid is kept
 *   B  A's grid carried in, erosion 0    the session starts on A's ruts; nothing more is added; an activity restart comes back to A's ruts
 *                                        (not the untouched track); RESET TRACK drops the carry: the untouched track
 *   C  erosion 0                         the same ride leaves no deformation at all
 *   D  erosion 2                         the same ride deforms more than A's
 * Checks:
 *   fresh     every session without a carry starts on the untouched track (nothing leaks from the session before)
 *   deformed  A left deformed texels
 *   carried   B's start grid is A's end grid, texel for texel (rx_session_terrain_carried 2)
 *   still     B's grid after its race is A's still (erosion 0 adds nothing)
 *   restart   B's grid after rx_session_restart_activity and its first frames is A's still
 *   reset     after rx_session_terrain_reset the track is untouched and the carry is gone
 *   off       C left no deformed texel
 *   more      D's total depth is above A's
 *   range     an erosion out of 0 .. RX_EROSION_MAX is refused and changes nothing
 * Exit 0 = PASS. */
#include "rx_api.h"
#include "../game/rx_challenge_api.h"   /* rx_session_restart_activity (App.RestartActivity) */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int g_fail;
static void check(int ok, const char* what) { printf("%-4s %s\n", ok ? "ok" : "FAIL", what); if (!ok) g_fail = 1; }
static int scan_of(const rx_remap_table* r, int32_t id) { for (int k = 1; k < 256; k++) if (r->scan[k] == id) return k; return -1; }
static void forward_xz(const float q[4], float* fx, float* fz) {
    const float x = q[0], y = q[1], z = q[2], w = q[3];
    *fx = 2.f * (x * z + w * y); *fz = 1.f - 2.f * (x * x + y * y);
}

typedef struct { int thr, left, right; } keys_t;

/* one frame: the local rider on the throttle toward the race line once the race runs */
static int step(rx_session* s, const keys_t* k, int racing) {
    uint8_t keys[256]; memset(keys, 0, sizeof keys);
    if (racing) {
        float line[3 * 64]; rx_bike_state b;
        keys[k->thr] = 0x80;
        const int n = rx_session_race_line(s, line, 64);
        if (n > 0 && rx_session_bike(s, &b) == 0) {
            const float px = b.position[0][0], pz = b.position[0][2];
            int i = 0; while (i < n - 1 && hypotf(line[3 * i] - px, line[3 * i + 2] - pz) < 40.f) i++;
            float fx, fz; forward_xz(b.orientation[0], &fx, &fz);
            const float tx = line[3 * i] - px, tz = line[3 * i + 2] - pz;
            const float err = atan2f(fx * tz - fz * tx, fx * tx + fz * tz);
            if (fabsf(err) > 0.08f) keys[err > 0.f ? k->left : k->right] = 0x80;
        }
    }
    if (rx_session_set_input(s, keys, NULL, 0) || rx_session_advance_dt(s, 1.f / 60)) { printf("FAIL advance: %s\n", rx_session_last_error(s)); return 1; }
    return 0;
}

static float* grid_of(rx_session* s, int* n_out) {
    rx_terrain_info ti; memset(&ti, 0, sizeof ti);
    if (rx_session_terrain(s, &ti) != 0 || ti.samples == 0) return NULL;
    const int n = (int)ti.samples;
    float* g = (float*)malloc(sizeof(float) * (size_t)n * (size_t)n);
    if (g && rx_session_terrain_deform(s, g, 0, 0, n, n) != 0) { free(g); return NULL; }
    *n_out = n;
    return g;
}
static long touched(const float* g, int n) { long c = 0; for (long i = 0; i < (long)n * n; i++) if (g[i] != RX_DEFORM_UNTOUCHED) c++; return c; }
static double depth(const float* g, int n) { double d = 0; for (long i = 0; i < (long)n * n; i++) d += fabs((double)g[i] - (double)RX_DEFORM_UNTOUCHED); return d; }
static long differ(const float* a, const float* b, int n) { long c = 0; for (long i = 0; i < (long)n * n; i++) if (a[i] != b[i]) c++; return c; }

typedef struct { float* start; float* end; int n; rx_session* s; } run_t;

/* a session to the end of its race seconds; the session is left open (run->s) */
static int run(run_t* o, const char* root, const char* level, int location_id, const keys_t* k, float erosion, const float* carry, int carry_n, int seconds) {
    memset(o, 0, sizeof *o);
    rx_session* s = rx_session_create(root);
    if (!s) { printf("FAIL create: %s\n", rx_session_last_error(NULL)); return 1; }
    o->s = s;
    rx_event_spec e; rx_session_event_default(&e);
    snprintf(e.location, sizeof e.location, "%s", level); e.location_id = location_id;
    e.riders = 4; e.ai_difficulty = 95; e.duration = 3; snprintf(e.duration_type, sizeof e.duration_type, "Laps");
    if (rx_session_set_erosion(s, erosion) != 0 || rx_session_erosion(s) != erosion) { printf("FAIL erosion %g: %s\n", (double)erosion, rx_session_last_error(s)); return 1; }
    if (carry && rx_session_terrain_carry(s, carry, carry_n) != 0) { printf("FAIL carry: %s\n", rx_session_last_error(s)); return 1; }
    if (rx_session_event_load(s, &e) != 0) { printf("FAIL load: %s\n", rx_session_last_error(s)); return 1; }
    int racing = -1, last = -99;
    for (long f = 0; f < 60L * 240 && racing < seconds * 60; f++) {
        const rx_session_state st = rx_session_get_state(s);
        if ((int)st != last) { printf("  state %d at frame %ld\n", (int)st, f); last = (int)st; }
        if (st == RX_SESSION_ERROR) { printf("FAIL session error: %s\n", rx_session_last_error(s)); return 1; }
        if (st == RX_SESSION_FINISHED && racing >= 0) break;   /* (the load's own states read FINISHED before the activity is up) */
        if (st == RX_SESSION_RACING) {
            if (racing < 0) { o->start = grid_of(s, &o->n); if (!o->start) { printf("FAIL no terrain grid at the race start\n"); return 1; } }
            racing++;
        }
        if (step(s, k, racing >= 0)) return 1;
    }
    if (racing < 0) { printf("FAIL the race never started\n"); return 1; }
    for (int i = 0; i < 4; i++) if (step(s, k, 0)) return 1;   /* (the last stamps through the deformation pass and its readback) */
    o->end = grid_of(s, &o->n);
    if (!o->end) { printf("FAIL no terrain grid at the end\n"); return 1; }
    printf("  erosion %g%s: %d x %d, %ld texels touched at the start, %ld at the end, depth %.3f\n", (double)erosion, carry ? " (carried in)" : "", o->n, o->n,
           touched(o->start, o->n), touched(o->end, o->n), depth(o->end, o->n));
    return 0;
}
static void done(run_t* o) { if (o->s) rx_session_destroy(o->s); o->s = NULL; free(o->start); o->start = NULL; }

int main(int argc, char** argv) {
    if (argc < 2) { fprintf(stderr, "usage: track_wear_test <install root> [level] [location id] [race seconds]\n"); return 2; }
    setvbuf(stdout, NULL, _IONBF, 0);
    const char* level = argc > 2 ? argv[2] : "NAT_Concord";
    const int location_id = argc > 3 ? atoi(argv[3]) : 7, seconds = argc > 4 ? atoi(argv[4]) : 25;
    rx_remap_table remap; if (rx_remap_defaults(&remap)) { fprintf(stderr, "remap defaults\n"); return 2; }
    keys_t k = { scan_of(&remap, remap.keyboard[0]), scan_of(&remap, remap.keyboard[2]), scan_of(&remap, remap.keyboard[3]) };
    if (k.thr < 0 || k.left < 0 || k.right < 0) { fprintf(stderr, "a default key has no scan code\n"); return 2; }
    char what[256];

    printf("A: erosion 1\n");
    run_t a; if (run(&a, argv[1], level, location_id, &k, 1.0f, NULL, 0, seconds)) return 2;
    {   /* range: refused, nothing changed */
        const int r1 = rx_session_set_erosion(a.s, -0.5f), r2 = rx_session_set_erosion(a.s, RX_EROSION_MAX + 1.0f);
        snprintf(what, sizeof what, "range: an erosion of -0.5 and of %g refused (%d, %d), the scale still %g", (double)(RX_EROSION_MAX + 1.0f), r1, r2, (double)rx_session_erosion(a.s));
        check(r1 == 2 && r2 == 2 && rx_session_erosion(a.s) == 1.0f && rx_session_get_state(a.s) != RX_SESSION_ERROR, what);
    }
    const long a_start = touched(a.start, a.n), a_end = touched(a.end, a.n); const double a_depth = depth(a.end, a.n);
    snprintf(what, sizeof what, "fresh: A starts on the untouched track (%ld texels touched)", a_start); check(a_start == 0, what);
    snprintf(what, sizeof what, "deformed: A left %ld deformed texels", a_end); check(a_end > 200, what);
    const int n = a.n; float* ruts = a.end; a.end = NULL;
    done(&a);

    printf("B: A carried in, erosion 0\n");
    run_t b; if (run(&b, argv[1], level, location_id, &k, 0.0f, ruts, n, seconds)) return 2;
    snprintf(what, sizeof what, "carried: B starts on A's track (%ld texels differ, carried %d)", b.n == n ? differ(b.start, ruts, n) : -1L, (int)rx_session_terrain_carried(b.s));
    check(b.n == n && differ(b.start, ruts, n) == 0 && rx_session_terrain_carried(b.s) == 2, what);
    snprintf(what, sizeof what, "still: B's track after its race is A's (%ld texels differ)", differ(b.end, ruts, n)); check(differ(b.end, ruts, n) == 0, what);
    {
        const int rc = rx_session_restart_activity(b.s);
        for (int i = 0; i < 30; i++) if (step(b.s, &k, 0)) return 2;
        int m = 0; float* g = grid_of(b.s, &m);
        snprintf(what, sizeof what, "restart: after the activity's restart (rc %d) the track is A's (%ld texels differ)", rc, g ? differ(g, ruts, n) : -1L);
        check(rc == 0 && g && differ(g, ruts, n) == 0, what);
        free(g);
        const int rr = rx_session_terrain_reset(b.s);
        for (int i = 0; i < 4; i++) if (step(b.s, &k, 0)) return 2;
        g = grid_of(b.s, &m);
        snprintf(what, sizeof what, "reset: RESET TRACK (rc %d) gives the untouched track (%ld texels touched) and drops the carry (carried %d)", rr, g ? touched(g, n) : -1L, (int)rx_session_terrain_carried(b.s));
        check(rr == 0 && g && touched(g, n) == 0 && rx_session_terrain_carried(b.s) == 0, what);
        free(g);
    }
    free(b.end); done(&b);

    printf("C: erosion 0\n");
    run_t c; if (run(&c, argv[1], level, location_id, &k, 0.0f, NULL, 0, seconds)) return 2;
    snprintf(what, sizeof what, "fresh: C starts on the untouched track (%ld texels touched)", touched(c.start, c.n)); check(touched(c.start, c.n) == 0, what);
    snprintf(what, sizeof what, "off: C left no deformation (%ld texels touched)", touched(c.end, c.n)); check(touched(c.end, c.n) == 0, what);
    free(c.end); done(&c);

    printf("D: erosion 2\n");
    run_t d; if (run(&d, argv[1], level, location_id, &k, 2.0f, NULL, 0, seconds)) return 2;
    snprintf(what, sizeof what, "fresh: D starts on the untouched track (%ld texels touched)", touched(d.start, d.n)); check(touched(d.start, d.n) == 0, what);
    snprintf(what, sizeof what, "more: D's depth %.3f is above A's %.3f", depth(d.end, d.n), a_depth); check(depth(d.end, d.n) > a_depth * 1.2, what);
    free(d.end); done(&d);
    free(ruts);

    printf(g_fail ? "FAIL\n" : "PASS\n");
    return g_fail;
}
