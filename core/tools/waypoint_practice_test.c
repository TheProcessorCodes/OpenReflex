/* waypoint_practice_test.c (waypoint-practice, 2026-12-09) -- headless checks of WAYPOINT PRACTICE (core/game/practice.h rx_practice_waypoint) on a
 * mounted waypoint track, through the product session API (linked with the core build's objects: core/tools/build_waypoint_practice_test.sh).
 *   waypoint_practice_test <install root> <level stem> <practice 0|1> [class]
 *     env WPP_MOUNT=<track folder> (a custom track folder, read only)
 * One rider, no AI. Checks:
 *   start     practice: InProgress within 1.5 s of the load, no countdown number (1..3) ever; control (practice 0): the countdown runs
 *   marker    a marker kept (rx_session_spawn_pose), ridden away from, rx_session_spawn_at_instant back answers 0, the bike is there
 *   restart   mid-run rx_session_restart_activity answers 0; the race is InProgress again within 1 s, with no countdown number, the bike
 *             at its start spot at a standstill, the local race clock re-armed (< 0.1 s, then running), the deformation back to the
 *             untouched track's
 *   finish    every gate passed (the test puts the rider before each gate: a marker-style respawn, then throttle), the finish flag rises;
 *             a restart right at the finish and one in WindDown both answer 0 and give the same start as above (Post itself is not
 *             reached headless: the race's post presentation needs the client's replay presenter; in the client the finish menu holds
 *             the world before it) */
#include "rx_api.h"
#include "rx_challenge_api.h"
#include "rx_mem.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static struct rx_session* s;
static int g_fail, practice, frame_no;
static uint8_t keys[256];
static void check(int ok, const char* what) { printf("%-4s %s\n", ok ? "ok" : "FAIL", what); if (!ok) g_fail = 1; }

static rx_addr local_player(void) {
    const rx_addr g = U32(0, 0x00a946b8u);
    if (!g) return 0;
    for (uint32_t i = 0; i < U8(g, 0x1541c) && i < 8; i++) {
        const uint32_t slot = U32(g, 0x153ec + 4u * i);
        if (slot >= 16) continue;
        const rx_addr p = g + 0x7460 + slot * 0x12a0;
        if (U32(p, 0x10) != 0 || U32(p, 4) == 0) continue;
        return p;
    }
    return 0;
}
static rx_addr local_driver(void) {
    const rx_addr p = local_player();
    const rx_addr a = p ? U32(p, 0x94) : 0, list = a ? U32(a, 0x268) : 0;
    for (uint32_t k = 0; list && k < U32(a, 0x26c) && k < 64; k++) if (U32(U32(list, 4u * k), 0x74) == p) return U32(list, 4u * k);
    return 0;
}

static void step(void) {
    rx_session_set_input(s, keys, NULL, 0);
    if (rx_session_advance(s) != 0 || rx_session_get_state(s) == RX_SESSION_ERROR) { printf("FAIL advance at frame %d: %s\n", frame_no, rx_session_last_error(s)); exit(1); }
    frame_no++;
}
static rx_race_state race(void) { rx_race_state r; memset(&r, 0, sizeof r); rx_session_race(s, &r); return r; }
static int bike(float pos[3], float* speed) {
    rx_bike_state b; memset(&b, 0, sizeof b);
    if (rx_session_bike(s, &b) != 0) return 0;
    pos[0] = b.position[0][0]; pos[1] = b.position[0][1]; pos[2] = b.position[0][2]; *speed = b.speed;
    return 1;
}
static int local_result(rx_driver_result* out) {
    rx_driver_result r[16]; const int n = rx_session_standings(s, r, 16);
    for (int i = 0; i < n; i++) if (r[i].local) { *out = r[i]; return 1; }
    return 0;
}
static float dist3(const float* a, const float* b) { return sqrtf((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2])); }

/* the deformation grid against the untouched track's (the copy taken at the first start): texels that differ, the sum of the differences */
static float *g_def, *g_base; static int g_samples;
static void deform(int* count, double* sum) {
    *count = 0; *sum = 0;
    if (!g_def) return;
    if (rx_session_terrain_deform(s, g_def, 0, 0, g_samples, g_samples) != 0) return;
    const long n = (long)g_samples * g_samples;
    if (!g_base) { g_base = malloc(sizeof(float) * (size_t)n); memcpy(g_base, g_def, sizeof(float) * (size_t)n); }
    for (long i = 0; i < n; i++) { const float d = fabsf(g_def[i] - g_base[i]); if (d > 1e-5f) { (*count)++; *sum += d; } }
}

/* ---- the gates (evwp.c) ---- */
#define MAXG 64
static rx_addr gates[MAXG]; static int ngates; static float gc[MAXG][3];
static void gate_centre(rx_addr g, float* p) {
    const double a[3][3] = {{F32(g, 0x240), F32(g, 0x250), F32(g, 0x260)}, {F32(g, 0x244), F32(g, 0x254), F32(g, 0x264)}, {F32(g, 0x248), F32(g, 0x258), F32(g, 0x268)}};
    const double t[3] = {-F32(g, 0x270), -F32(g, 0x274), -F32(g, 0x278)};
    const double det = a[0][0] * (a[1][1] * a[2][2] - a[1][2] * a[2][1]) - a[0][1] * (a[1][0] * a[2][2] - a[1][2] * a[2][0]) + a[0][2] * (a[1][0] * a[2][1] - a[1][1] * a[2][0]);
    for (int k = 0; k < 3; k++) {
        double m[3][3]; memcpy(m, a, sizeof m);
        for (int r = 0; r < 3; r++) m[r][k] = t[r];
        const double dk = m[0][0] * (m[1][1] * m[2][2] - m[1][2] * m[2][1]) - m[0][1] * (m[1][0] * m[2][2] - m[1][2] * m[2][0]) + m[0][2] * (m[1][0] * m[2][1] - m[1][1] * m[2][0]);
        p[k] = det != 0 ? (float)(dk / det) : 0.0f;
    }
}
static void read_gates(void) {
    const rx_addr p = local_player(), A = p ? U32(p, 0x94) : 0;
    if (!A) return;
    ngates = I32(A, 0xff074); if (ngates > MAXG) ngates = MAXG;
    for (int k = 0; k < ngates; k++) { gates[k] = U32(U32(A, 0xff078), 4u * (uint32_t)k); gate_centre(gates[k], gc[k]); }
    printf("GATES %d (activity type %u mode %u, laps %d)\n", ngates, U32(A, 0x23c), U32(A, 0x238), I32(A, 0xff090));
}

/* wait for InProgress (at most `max` frames), logging the states; returns the frames waited (-1 none). max countdown number seen. */
static int wait_racing(int max, int* max_count, const char* tag) {
    int prev = -99; *max_count = -1;
    for (int f = 0; f < max; f++) {
        step();
        const rx_race_state r = race();
        if (r.countdown_step > *max_count) *max_count = r.countdown_step;
        if (r.state != prev) { printf("  %s frame +%d: race state %d (countdown %d)\n", tag, f, r.state, r.countdown_step); prev = r.state; }
        if (r.state == 2) return f;
    }
    return -1;
}

static float start_pos[3]; static int def0_count; static double def0_sum;

/* the checks of a start (the first one or after a restart): the bike at the start spot, still, the race clock re-armed */
static void check_start(const char* tag, int first) {
    float pos[3], speed; char what[256];
    if (!bike(pos, &speed)) { check(0, "bike state"); return; }
    rx_driver_result me; memset(&me, 0, sizeof me); local_result(&me);
    printf("  %s at InProgress: pos (%.1f, %.1f, %.1f) speed %.2f race clock %.3f finished %d\n", tag, pos[0], pos[1], pos[2], speed, me.race_time, me.finished);
    if (first) { memcpy(start_pos, pos, sizeof pos); }
    else {
        snprintf(what, sizeof what, "%s: the bike is back at its start spot (%.2f ft away)", tag, dist3(pos, start_pos)); check(dist3(pos, start_pos) < 3.0f, what);
    }
    snprintf(what, sizeof what, "%s: standstill at the start (speed %.2f)", tag, speed); check(fabsf(speed) < 0.5f, what);
    snprintf(what, sizeof what, "%s: the race clock is re-armed (%.3f s, not finished)", tag, me.race_time); check(me.race_time < 0.1f && !me.finished, what);
    for (int k = 0; k < 30; k++) step();
    memset(&me, 0, sizeof me); local_result(&me);
    snprintf(what, sizeof what, "%s: the race clock runs (%.3f s after 30 frames)", tag, me.race_time); check(me.race_time > 0.3f && me.race_time < 0.7f, what);
    int c; double sum; deform(&c, &sum);
    printf("  %s deformation: %d texels differ from the untouched track (sum %.4f)\n", tag, c, sum);
    if (!first) { snprintf(what, sizeof what, "%s: the track is untouched again (%d texels differ)", tag, c); check(c == 0, what); }
}

static void ride(int frames, int throttle) {
    keys[0x11] = throttle ? 0x80 : 0;
    for (int f = 0; f < frames; f++) step();
    keys[0x11] = 0;
}

static int restart(const char* tag) {
    const rx_race_state before = race();
    const int rc = rx_session_restart_activity(s);
    char what[160]; snprintf(what, sizeof what, "%s: rx_session_restart_activity answers 0 (from race state %d): %d %s", tag, before.state, rc, rc ? rx_session_last_error(s) : "");
    check(rc == 0, what);
    if (rc) return 0;
    int cmax; const int waited = wait_racing(600, &cmax, tag);
    snprintf(what, sizeof what, "%s: InProgress again %d frames after the restart (<= 60), no countdown number (max %d)", tag, waited, cmax);
    check(waited >= 0 && waited <= 60 && cmax <= 0, what);
    if (waited < 0) return 0;
    check_start(tag, 0);
    return 1;
}

/* the rider through every gate: before each next gate a respawn 20 ft short of it, facing it, then the throttle until it is passed */
static int ride_to_finish(const char* tag) {
    const rx_addr d = local_driver();
    if (!d || ngates <= 0) { check(0, "a driver and gates"); return 0; }
    for (int guard = 0; guard < ngates * 3; guard++) {
        rx_driver_result me; memset(&me, 0, sizeof me); local_result(&me);
        if (me.finished) { printf("  %s finished: race clock %.3f (frame %d), last gate %d\n", tag, me.race_time, frame_no, I32(d, 0x10d4)); return 1; }
        const int last = I32(d, 0x10d4), next = last + 1;
        if (next >= ngates) { ride(60, 1); continue; }
        float from[3]; float speed;
        if (next > 0) memcpy(from, gc[next - 1], sizeof from); else bike(from, &speed);
        float dir[3] = {gc[next][0] - from[0], 0, gc[next][2] - from[2]};
        float len = sqrtf(dir[0] * dir[0] + dir[2] * dir[2]); if (len < 1e-3f) { dir[0] = 0; dir[2] = 1; len = 1; }
        dir[0] /= len; dir[2] /= len;
        const float back = len < 40.0f ? len * 0.5f : 20.0f;
        const float pos[3] = {gc[next][0] - dir[0] * back, gc[next][1] + 2.0f, gc[next][2] - dir[2] * back};
        int rc = rx_session_spawn_at_instant(s, pos, dir);
        if (rc != 0) { ride(30, 0); rc = rx_session_spawn_at_instant(s, pos, dir); }
        if (rc != 0) printf("  %s gate %d: respawn refused %d (%s)\n", tag, next, rc, rx_session_last_error(s));
        keys[0x11] = 0x80;
        int f = 0;
        for (; f < 400 && I32(d, 0x10d4) < next; f++) { step(); memset(&me, 0, sizeof me); local_result(&me); if (me.finished) break; }
        keys[0x11] = 0;
        if (I32(d, 0x10d4) < next && !me.finished) printf("  %s gate %d not passed after %d frames (at %.0f, %.0f)\n", tag, next, f, pos[0], pos[2]);
    }
    rx_driver_result me; memset(&me, 0, sizeof me); local_result(&me);
    return me.finished;
}

int main(int argc, char** argv) {
    if (argc < 4) { fprintf(stderr, "usage: wpp_test <install root> <level> <practice 0|1> [class]\n"); return 2; }
    setvbuf(stdout, NULL, _IOLBF, 0);
    practice = atoi(argv[3]);
    s = rx_session_create(argv[1]);
    if (!s) { printf("FAIL create: %s\n", rx_session_last_error(NULL)); return 1; }
    const char* mount = getenv("WPP_MOUNT");
    if (mount && *mount && rx_session_mount_level(s, argv[2], mount) != 0) { printf("FAIL mount: %s\n", rx_session_last_error(s)); return 1; }
    if (rx_session_set_practice(s, practice) != 0) { printf("FAIL set_practice: %s\n", rx_session_last_error(s)); return 1; }
    rx_event_spec e; rx_session_event_default(&e);
    snprintf(e.event_type, sizeof e.event_type, "WaypointRace"); e.event_type_id = 14;
    snprintf(e.location, sizeof e.location, "%s", argv[2]); e.location_id = mount && *mount ? -1 : atoi(getenv("WPP_LOC") ? getenv("WPP_LOC") : "45");
    e.track_id = 0; e.vehicle_class = argc > 4 ? atoi(argv[4]) : 2; e.duration = 1; snprintf(e.duration_type, sizeof e.duration_type, "Laps");
    e.riders = 1; e.ai_difficulty = 0; e.event_activation[0] = 0;
    if (rx_session_event_load(s, &e) != 0) { printf("FAIL event load: %s\n", rx_session_last_error(s)); return 1; }
    int f = 0;
    while (rx_session_get_state(s) == RX_SESSION_LOADING && f < 3000) { if (rx_session_advance(s) != 0) break; f++; }
    if (rx_session_get_state(s) == RX_SESSION_ERROR) { printf("FAIL load: %s\n", rx_session_last_error(s)); return 1; }
    printf("loaded after %d frames; practice %d\n", f, rx_session_practice(s));
    rx_terrain_info ti; memset(&ti, 0, sizeof ti);
    if (rx_session_terrain(s, &ti) == 0 && ti.samples > 0) { g_samples = (int)ti.samples; g_def = malloc(sizeof(float) * (size_t)g_samples * g_samples); printf("TERRAIN %d samples\n", g_samples); }

    /* ---- start ---- */
    int cmax; const int waited = wait_racing(1200, &cmax, "start");
    char what[256];
    if (practice) {
        snprintf(what, sizeof what, "start: InProgress %d frames after the load (<= 90), no countdown number (max %d)", waited, cmax);
        check(waited >= 0 && waited <= 90 && cmax <= 0, what);
    } else {
        snprintf(what, sizeof what, "control (no practice): the countdown runs (InProgress after %d frames, countdown max %d)", waited, cmax);
        check(waited > 120 && cmax >= 1, what);
        printf(g_fail ? "FAIL\n" : "PASS\n");
        return g_fail;
    }
    if (waited < 0) { printf("FAIL\n"); return 1; }
    deform(&def0_count, &def0_sum);
    check_start("start", 1);
    read_gates();

    /* ---- ride, the marker, a mid-run restart ---- */
    ride(240, 1);
    int c1; double s1; deform(&c1, &s1);
    printf("  after 4 s of throttle: %d texels deformed (sum %.4f)\n", c1, s1);
    float mpos[3], mdir[3];
    check(rx_session_spawn_pose(s, mpos, mdir) == 0, "marker: rx_session_spawn_pose");
    ride(180, 1);
    float pos[3], speed; bike(pos, &speed);
    printf("  3 s after the marker: %.1f ft from it\n", dist3(pos, mpos));
    int rc = rx_session_spawn_at_instant(s, mpos, mdir);
    snprintf(what, sizeof what, "marker: rx_session_spawn_at_instant in a waypoint practice answers 0 (%d %s)", rc, rc ? rx_session_last_error(s) : ""); check(rc == 0, what);
    step(); bike(pos, &speed);
    snprintf(what, sizeof what, "marker: the bike is at the marker (%.2f ft horizontally)", hypotf(pos[0] - mpos[0], pos[2] - mpos[2])); check(hypotf(pos[0] - mpos[0], pos[2] - mpos[2]) < 4.0f, what);
    { rx_race_state r = race(); snprintf(what, sizeof what, "marker: the race goes on (state %d)", r.state); check(r.state == 2, what); }
    ride(120, 1);
    restart("restart mid-run");

    /* ---- a run to the finish, a restart at the finish ---- */
    if (ride_to_finish("run 1")) {
        rx_race_state r = race();
        printf("  run 1 at the finish: race state %d\n", r.state);
        rc = rx_session_spawn_at_instant(s, mpos, mdir);
        snprintf(what, sizeof what, "marker after the finish is refused (%d)", rc); check(rc != 0, what);
        restart("restart at the finish");
    } else check(0, "run 1 reached the finish");

    /* ---- a run to the finish, the race to WindDown, a restart there ---- */
    if (ride_to_finish("run 2")) {
        int prev = -1, post = 0;
        for (int k = 0; k < 60 * 60; k++) {
            step();
            rx_race_state r = race();
            rx_event_ui_state u; memset(&u, 0, sizeof u); rx_session_event_ui_state(s, &u);
            if (r.state != prev) { printf("  run 2 +%d: race state %d (post %d)\n", k, r.state, u.post_state); prev = r.state; }
            if (r.state == 3) { post = 1; for (int j = 0; j < 30; j++) step(); break; }
        }
        rx_event_ui_state u; memset(&u, 0, sizeof u); rx_session_event_ui_state(s, &u);
        snprintf(what, sizeof what, "run 2 reached WindDown (state %d)", race().state); check(post, what);
        restart("restart in WindDown");
        ride(120, 1);
        restart("restart again");
    } else check(0, "run 2 reached the finish");

    printf(g_fail ? "FAIL\n" : "PASS\n");
    rx_session_destroy(s);
    return g_fail;
}
