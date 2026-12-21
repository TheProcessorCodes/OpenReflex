/* freeride_life.c -- w-untamed-freeride-mesh (parts C and D): what lives in a level's Free Ride besides the player, read headless through
 * the PRODUCT session API.
 *   freeride_life <install root> <level> <location id> <riders> [frames]
 * Env: FRL_MOUNT=<track folder> rides a custom track mounted as <level> (rx_session_mount_level); FRL_EVERY=<frames between reports>
 * (default 300); FRL_AMBIENT=<n> prints at most n ambient entities a report (default 12); FRL_WRECK=1 holds the throttle of the local
 * player into whatever is ahead (to see where a crash respawns him).
 * Prints
 *   TRACK    the Free Ride activity's roam line (the "<level>-fr" tdf, activity + 0x890): sections, nodes, the first nodes' heights and
 *            the base terrain's height under them (on a MESH GROUND track the two differ by the mesh ground's height over the token);
 *   AREAS    the scene's "StartActivity" triggers the roaming AI rides to (activity + 0xff190);
 *   RIDER    every player slot each report: human / AI, position, speed, the roam behaviour's enabled flag, state, target section / node,
 *            the distance ridden since the last report, the reset timer and reason;
 *   AMBIENT  the ambient animated entities (kind, model, position), and how far each moved since the last report.
 * FRL_BEH=1: the behaviour test of the animals, birds and stop-logic vehicles instead of the report loop (frl_beh, part H).
 * Build: as freeride_borders.c (static link with the product objects). */
#include "rx_api.h"
#include "rx_mem.h"
#include "../game/world_veh.h"
#include "../game/phys_terrain.h"
#include "../game/build_alloc.h"
#include "../game/map_scale.h"
#include "../game/race.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../game/world_misc.h"
#include "../game/anim_ik.h"

int rx_ut_road_state(rx_addr e, float t, int* far, int* wheels, float* angle, float* radius);   /* build_scene_anim_untamed.c (issue #58) */
static rx_session* s;
static rx_addr terrain(void) {
    if (!(U8(0, 0x009e30e0) & 1)) { SU32(0, 0x009e30e0, U32(0, 0x009e30e0) | 1); SU32(0, 0x009e30dc, 0); }
    return rx_world_find_by_controller(0x009e30d4);
}
static const char* kind_name(int k) {
    static const char* n[17] = {"SingleAnimLoop", "Scenario", "SplineAnimLoop", "CrewChief", "Instanced", "SingleAnimLoopParticles", "SplineAnimLoopParticles",
        "LandAnimalProximity", "BillboardCrowd", "ScoreTowerFlagHolder", "TrackSideFlagHolder", "SplineWithStopLogic", "SplineWithStopLogicParticles",
        "Proximity", "Trigger", "AirAnimalSoaring", "ThirtySecondBoard"};
    return k >= 0 && k < 17 ? n[k] : "?";
}


/* ---- FRL_BEH=1 (part H, w-untamed-freeride-mesh): the behaviour of the animals, birds and stop-logic vehicles, headless. One human rider;
 * the tool moves him (rx_session_spawn_at_instant) to provoke each class:
 *   SOAR   every AirAnimalSoaring for 60 s: distance from its centre (+0x750) against CircleRadius, height, height over the mesh ground
 *          (rx_ms_mesh_ground_height) under it, how far round it went;
 *   ROAM   every LandAnimalProximity for 60 s: its height against the mesh ground under it (largest gap), how far from home it went;
 *          then the rider put next to the first animal with a proximity of 30 ft or more for 8 s (it flees), taken away for 40 s (home);
 *   PROX   the first AnimEntityProximity: its state (+0x370) before, with the rider put 30 ft from it, and after he leaves;
 *   STOP   a moving AnimEntitySplineWithStopLogic: the rider put on its spline ahead of it (on a MESH GROUND world 3 ft over the mesh
 *          ground there, where the vehicle drives); its state (+0x834), step and position each second until it has stood 5 s, then the
 *          rider taken away and the vehicle seen to drive on.
 * "Put": rx_session_spawn_at_instant places a rider on the heightfield (y ignored), which on a MESH GROUND world is the token far under
 * the ground, so the tool instead HOLDS the position these classes read (RavenVehicle::vf17 004301f0: the vehicle's +0xc0 .. +0xc8)
 * at the point before every frame while "put" (frl_hold); the rider's physics stays where it is. That reaches the stop-logic vehicles'
 * check (a control run without the hold drives on through the same point); the animals read the position later in the frame, after the
 * physics has written it back, so for them the ANIMAL is moved next to the parked rider instead (frl_move: its root translation, and for
 * a land animal its home +0x780 too) and moved back after. */
static void frl_move(rx_addr o, float x, float y, float z) {
    const rx_addr rec = U32(o, 0x210), m = U32(U32(rec, 0), 0x18) + 0x40u * U8(rec, 0xb);
    SF32(m, 0x30, x); SF32(m, 0x34, y); SF32(m, 0x38, z);
}
static float g_hold[3]; static int g_holding;
static rx_addr frl_vehicle(void) {
    rx_slot sl[RX_MAX_RIDERS]; rx_session_slots(s, sl, RX_MAX_RIDERS);
    return U32(U32(0, 0x00a946b8u) + 0x7460 + (uint32_t)sl[0].slot * 0x12a0, 0x1ac);
}
static float frl_token(rx_addr ter, rx_addr scratch, float x, float z) {
    SF32(scratch, 0, x); SF32(scratch, 4, 0); SF32(scratch, 8, z); SF32(scratch, 12, 1);
    uint32_t edx = 0; float h = 0; if (phys_terrain_base_height_at(ter, scratch, &edx)) h = F32(scratch, 4);
    return h;
}
static int frl_ground(rx_addr ter, rx_addr scratch, float x, float z, float* y) { return rx_ms_mesh_ground_height(x, z, frl_token(ter, scratch, x, z), y); }
static int frl_step(int n) {
    uint8_t keys[256] = {0};
    for (int i = 0; i < n; i++) {
        if (g_holding) { const rx_addr v = frl_vehicle(); SF32(v, 0xc0, g_hold[0]); SF32(v, 0xc4, g_hold[1]); SF32(v, 0xc8, g_hold[2]); }
        if (rx_session_set_input(s, keys, NULL, 0) != 0 || rx_session_advance_dt(s, 1.f / 60)) { printf("stopped: %s\n", rx_session_last_error(s)); return 1; }
    }
    return 0;
}
static void frl_pos(rx_addr o, float p[3]) {   /* vf17 of a character entity: the root's translation (00618020) */
    const rx_addr rec = U32(o, 0x210), m = U32(U32(rec, 0), 0x18) + 0x40u * U8(rec, 0xb);
    p[0] = F32(m, 0x30); p[1] = F32(m, 0x34); p[2] = F32(m, 0x38);
}
static void frl_hold(const float* p) {   /* p: the point held as the rider's position; NULL: released */
    if (p) { g_hold[0] = p[0]; g_hold[1] = p[1]; g_hold[2] = p[2]; g_holding = 1; } else g_holding = 0;
}
static void frl_rider(float p[3]) {
    rx_slot sl[RX_MAX_RIDERS]; rx_session_slots(s, sl, RX_MAX_RIDERS);
    const rx_addr veh = U32(U32(0, 0x00a946b8u) + 0x7460 + (uint32_t)sl[0].slot * 0x12a0, 0x1ac);
    p[0] = F32(veh, 0xc0); p[1] = F32(veh, 0xc4); p[2] = F32(veh, 0xc8);
}
static int frl_beh(rx_addr ter, rx_addr scratch) {
    static rx_ambient_entity amb[4096];
    rx_ambient_info info; memset(&info, 0, sizeof info);
    const int na = rx_session_ambient_entities(s, amb, 4096, NULL, 0, &info);
    static rx_addr soar[64], roam[64], prox[64], stop[64]; int ns = 0, nr = 0, np = 0, nt = 0;
    for (int i = 0; i < na; i++) {
        const rx_addr o = amb[i].object_id;
        if (amb[i].kind == 15 && ns < 64) soar[ns++] = o;
        if (amb[i].kind == 7 && nr < 64) roam[nr++] = o;
        if (amb[i].kind == 13 && np < 64) prox[np++] = o;
        if (amb[i].kind == 11 && nt < 64) stop[nt++] = o;
    }
    printf("BEH soaring %d roaming %d proximity %d stop-logic %d\n", ns, nr, np, nt);
    for (int k = 0; k < nt; k++)
        printf("  STOPCAR %d id %d spline '%s' speed %.3f length %.1f stop %.0f ft mates %u check phase %u state %u\n", k, (int)U32(stop[k], 0x14),
               (const char*)(rx_base + U32(stop[k], 0x370) + 4), F32(stop[k], 0x36c), F32(stop[k], 0x368), F32(stop[k], 0x83c), U32(stop[k], 0x830), U32(stop[k], 0x89c), U32(stop[k], 0x834));
    float rider[3]; frl_rider(rider);
    printf("  rider at %.0f %.1f %.0f\n", rider[0], rider[1], rider[2]);
    /* ---- 60 s watched: birds and animals */
    static float ang[64], lasta[64], rmin[64], rmax[64], ymin[64], ymax[64], gmin[64], gmax[64], path[64], last[64][3];
    static float agap[64], hmax[64], a0[64][3]; static int gmiss[64], gseen[64];
    for (int k = 0; k < ns; k++) { rmin[k] = gmin[k] = ymin[k] = 1e9f; rmax[k] = gmax[k] = ymax[k] = -1e9f; ang[k] = 0; frl_pos(soar[k], last[k]);
        lasta[k] = atan2f(last[k][2] - F32(soar[k], 0x758), last[k][0] - F32(soar[k], 0x750)); }
    for (int k = 0; k < nr; k++) frl_pos(roam[k], a0[k]);
    for (int sec = 0; sec < 60; sec++) {
        if (frl_step(60)) return 1;
        for (int k = 0; k < ns; k++) {
            float p[3]; frl_pos(soar[k], p);
            const float cx = F32(soar[k], 0x750), cz = F32(soar[k], 0x758), r = hypotf(p[0] - cx, p[2] - cz);
            if (r < rmin[k]) rmin[k] = r;
            if (r > rmax[k]) rmax[k] = r;
            if (p[1] < ymin[k]) ymin[k] = p[1];
            if (p[1] > ymax[k]) ymax[k] = p[1];
            float g; if (frl_ground(ter, scratch, p[0], p[2], &g)) { const float h = p[1] - g; if (h < gmin[k]) gmin[k] = h; if (h > gmax[k]) gmax[k] = h; }
            path[k] += sqrtf((p[0] - last[k][0]) * (p[0] - last[k][0]) + (p[1] - last[k][1]) * (p[1] - last[k][1]) + (p[2] - last[k][2]) * (p[2] - last[k][2]));
            const float a = atan2f(p[2] - cz, p[0] - cx); float d = a - lasta[k];
            while (d > 3.14159265f) d -= 6.2831853f;
            while (d < -3.14159265f) d += 6.2831853f;
            ang[k] += d; lasta[k] = a; last[k][0] = p[0]; last[k][1] = p[1]; last[k][2] = p[2];
        }
        for (int k = 0; k < nr; k++) {
            float p[3]; frl_pos(roam[k], p); float g;
            if (frl_ground(ter, scratch, p[0], p[2], &g)) { gseen[k]++; const float d = fabsf(p[1] - g); if (d > agap[k]) agap[k] = d; } else gmiss[k]++;
            const float h = hypotf(p[0] - F32(roam[k], 0x780), p[2] - F32(roam[k], 0x788));
            if (h > hmax[k]) hmax[k] = h;
        }
    }
    for (int k = 0; k < ns; k++)
        printf("  SOAR %2d id %d radius %.0f: from centre %.1f .. %.1f ft, y %.1f .. %.1f, over the mesh ground %.1f .. %.1f ft, path %.0f ft, %.2f turns in 60 s\n",
               k, (int)U32(soar[k], 0x14), F32(soar[k], 0x7a0), rmin[k], rmax[k], ymin[k], ymax[k], gmin[k], gmax[k], path[k], ang[k] / 6.2831853f);
    for (int k = 0; k < nr; k++)
        printf("  ROAM %2d id %d at %.0f %.1f %.0f proximity %.0f: largest |y - mesh ground| %.2f ft over %d samples (%d without ground), farthest from home %.1f ft\n",
               k, (int)U32(roam[k], 0x14), a0[k][0], a0[k][1], a0[k][2], F32(roam[k], 0x368), agap[k], gseen[k], gmiss[k], hmax[k]);
    /* ---- a roaming animal provoked */
    int rk = -1;
    for (int k = 0; k < nr; k++) if (F32(roam[k], 0x368) >= 30.f) { rk = k; break; }
    if (rk >= 0) {
        const rx_addr a = roam[rk]; float p[3]; frl_pos(a, p);
        printf("ROAMTEST animal id %d at %.1f %.1f %.1f, proximity %.0f ft, top speed %.2f\n", (int)U32(a, 0x14), p[0], p[1], p[2], F32(a, 0x368), F32(a, 0x834));
        float rp0[3]; frl_rider(rp0);
        const float home[3] = {F32(a, 0x780), F32(a, 0x784), F32(a, 0x788)};
        frl_move(a, rp0[0] + 12.f, rp0[1], rp0[2]);
        SF32(a, 0x780, rp0[0] + 12.f); SF32(a, 0x784, rp0[1]); SF32(a, 0x788, rp0[2]);
        printf("  animal moved (with its home) 12 ft from the rider at %.0f %.1f %.0f\n", rp0[0], rp0[1], rp0[2]);
        (void)home;
        float gap = 0, far = 0;
        for (int t = 0; t < 48; t++) {
            if (t == 8) { printf("  (its home moved 40 ft further from the rider: it walks there)\n"); SF32(a, 0x780, rp0[0] + 52.f); }
            if (frl_step(60)) return 1;
            float q[3]; frl_pos(a, q); float g = 0; const int gg = frl_ground(ter, scratch, q[0], q[2], &g);
            const float h = hypotf(q[0] - F32(a, 0x780), q[2] - F32(a, 0x788));
            if (gg && fabsf(q[1] - g) > gap) gap = fabsf(q[1] - g);
            if (h > far) far = h;
            float rp[3]; frl_rider(rp);
            if (t < 12 || t % 6 == 5) printf("  t %2d s at %.1f %.2f %.1f mesh ground %s%.2f speed %.3f walk %u from home %.1f ft, rider %.0f ft away\n", t + 1, q[0], q[1], q[2],
                                            gg ? "" : "(none) ", g, F32(a, 0x830), U32(a, 0x770), h, hypotf(rp[0] - q[0], rp[2] - q[2]));
        }
        printf("ROAMTEST largest |y - mesh ground| %.2f ft, farthest from home %.1f ft\n", gap, far);
    }
    /* ---- a proximity animal */
    int pk = -1; float pbest = 1e9f;   /* the one nearest the mesh ground (a perched vulture: the rider must come within its distance in 3-D) */
    for (int k = 0; k < np; k++) { float q[3], g; frl_pos(prox[k], q); if (frl_ground(ter, scratch, q[0], q[2], &g) && fabsf(q[1] - g) < pbest) { pbest = fabsf(q[1] - g); pk = k; } }
    for (int k = 0; k < np; k++) { float q[3], g = 0; frl_pos(prox[k], q); const int gg = frl_ground(ter, scratch, q[0], q[2], &g);
        printf("  PROX %d id %d at %.1f %.1f %.1f, %s%.1f ft over the mesh ground\n", k, (int)U32(prox[k], 0x14), q[0], q[1], q[2], gg ? "" : "(no ground) ", q[1] - g); }
    if (pk >= 0) {
        const rx_addr v = prox[pk]; float p[3]; frl_pos(v, p);
        printf("PROXTEST id %d at %.1f %.1f %.1f distance %.0f ft loop %u: state %u shown %u\n", (int)U32(v, 0x14), p[0], p[1], p[2], F32(v, 0x368), U32(v, 0x374), U32(v, 0x370), U32(v, 0x70));
        float rp0[3]; frl_rider(rp0);
        frl_move(v, rp0[0] + 30.f, rp0[1], rp0[2]);
        printf("  vulture moved 30 ft from the rider at %.0f %.1f %.0f\n", rp0[0], rp0[1], rp0[2]);
        for (int t = 0; t < 40; t++) {
            if (t == 6) { printf("  (vulture moved back to its perch)\n"); frl_move(v, p[0], p[1], p[2]); }
            if (frl_step(30)) return 1;
            float rp[3]; frl_rider(rp);
            printf("  t %4.1f s state %u shown %u clip done %u near-rider %08x drawn %u frame %u phase %u since %.2f; rider at %.0f %.1f %.0f, %.0f ft away\n", (t + 1) * 0.5f,
                   U32(v, 0x370), U32(v, 0x70), U32(v, 0x1d0), U32(v, 0x384), U32(v, 0x340), U32(U32(U32(0, 0x00a95844u), 0x10), 0x54), U32(v, 0x380), F32(v, 0x35c),
                   rp[0], rp[1], rp[2], sqrtf((rp[0] - p[0]) * (rp[0] - p[0]) + (rp[1] - p[1]) * (rp[1] - p[1]) + (rp[2] - p[2]) * (rp[2] - p[2])));
        }
    }
    /* ---- a stop-logic vehicle: the first on a long spline (a road) */
    int ck = -1;
    for (int k = 0; k < nt; k++) if (F32(stop[k], 0x368) > 2.f && F32(stop[k], 0x36c) > 0.f) { ck = k; break; }   /* a spline of more than 2 s (a road, not a parked spot) */
    if (ck >= 0) {
        const rx_addr c = stop[ck];
        const float ahead = F32(c, 0x364) + 12.f * F32(c, 0x36c);   /* where it will be in about 12 s */
        const rx_addr M = rx_reflex_aligned_alloc(64);
        rx_spline_entity_sample(c, fmodf(ahead, F32(c, 0x368)), M);
        const float tx = F32(M, 0x30), tz = F32(M, 0x38), fx = F32(M, 0x20), fz = F32(M, 0x28);
        float p[3]; frl_pos(c, p);
        printf("STOPTEST car id %d at %.0f %.1f %.0f; rider put on its spline at %.0f %.0f (%.0f ft ahead)\n", (int)U32(c, 0x14), p[0], p[1], p[2], tx, tz, hypotf(tx - p[0], tz - p[2]));
        {   /* on a MESH GROUND world the vehicle stands on the mesh ground under its spline (rx_stop_logic_vf19) and tests the riders from
             * there, and an Untamed road spline can run far over the road (issue #62: Kittery Point's Kittery_Point_Am_Cars 57 - 208 ft, 73 ft
             * at this point, so a rider held at the spline was never ahead of the car within StopDistance): the rider is held 3 ft over the
             * mesh ground there, where a rider on the road is */
            float h[3] = {tx, F32(M, 0x34) + 3.f, tz}, gy = 0;
            if (rx_ms_mesh_ground() && frl_ground(ter, scratch, tx, tz, &gy)) { printf("  (held 3 ft over the mesh ground %.1f; the spline is at %.1f)\n", gy, F32(M, 0x34)); h[1] = gy + 3.f; }
            frl_hold(h);
        }
        (void)fx; (void)fz;
        int stood = 0, away = 0;
        for (int t = 0; t < 60; t++) {
            if (frl_step(60)) return 1;
            float q[3]; frl_pos(c, q); float g = 0; const int gg = frl_ground(ter, scratch, q[0], q[2], &g);
            int cells = 0;
            for (int k = 0; k < nt; k++) { float r[3]; frl_pos(stop[k], r); if (stop[k] != c && fabsf(r[0] - q[0]) < 0.01f && fabsf(r[2] - q[2]) < 0.01f) cells++; }
            float rp[3]; frl_rider(rp);
            float wang = 0, wrad = 0; int wn = 0; rx_ut_road_state(c, F32(c, 0x364), NULL, &wn, &wang, &wrad);   /* issue #58: the wheels stand with the car */
            printf("  t %2d s state %u step %.5f car at %.1f %.2f %.1f (mesh ground %s%.2f) from the rider %.0f ft, cells with it %d, wheels %d angle %.4f\n", t + 1, U32(c, 0x834), F32(c, 0x894),
                   q[0], q[1], q[2], gg ? "" : "(none) ", g, hypotf(q[0] - rp[0], q[2] - rp[2]), cells, wn, wang);
            if (!away && U32(c, 0x834) == 2) stood++;
            if (!away && stood >= 5) { away = 1; printf("  (rider taken away)\n"); frl_hold(NULL); }
            else if (away && ++away > 12) break;
        }
    }
    printf("END beh\n");
    return 0;
}

int main(int argc, char** argv) {
    if (argc < 5) { fprintf(stderr, "usage: freeride_life <install> <level> <location id> <riders> [frames]\n"); return 2; }
    setvbuf(stdout, NULL, _IONBF, 0);
    s = rx_session_create(argv[1]);
    if (!s) { fprintf(stderr, "create: %s\n", rx_session_last_error(NULL)); return 1; }
    if (getenv("FRL_MOUNT") && rx_session_mount_level(s, argv[2], getenv("FRL_MOUNT")) != 0) { fprintf(stderr, "mount: %s\n", rx_session_last_error(s)); return 1; }
    /* RX_MAP_SCALE_BASE / RX_MAP_SCALE: the track's default scale and the scale ridden */
    if (getenv("RX_MAP_SCALE_BASE") && rx_session_set_map_scale_base(s, (float)atof(getenv("RX_MAP_SCALE_BASE"))) != 0) { fprintf(stderr, "base: %s\n", rx_session_last_error(s)); return 1; }
    if (getenv("RX_MAP_SCALE") && rx_session_set_map_scale(s, (float)atof(getenv("RX_MAP_SCALE"))) != 0) { fprintf(stderr, "scale: %s\n", rx_session_last_error(s)); return 1; }
    rx_event_spec e; rx_session_event_default(&e);
    snprintf(e.event_type, sizeof e.event_type, "FreeRide");
    e.event_type_id = 9;
    snprintf(e.location, sizeof e.location, "%s", argv[2]);
    e.location_id = atoi(argv[3]);
    e.track_id = 0; e.vehicle_class = -1; e.riders = atoi(argv[4]); e.ai_difficulty = getenv("FRL_AI") ? atoi(getenv("FRL_AI")) : 95; e.duration = 0; e.duration_type[0] = 0; e.event_activation[0] = 0;
    const int frames = argc > 5 ? atoi(argv[5]) : 3600;
    const int every = getenv("FRL_EVERY") ? atoi(getenv("FRL_EVERY")) : 300;
    const int amb_max = getenv("FRL_AMBIENT") ? atoi(getenv("FRL_AMBIENT")) : 12;
    if (rx_session_event_load(s, &e) != 0) { printf("LOAD failed: %s\n", rx_session_last_error(s)); return 1; }
    int f = 0;
    while (rx_session_get_state(s) == RX_SESSION_LOADING && f++ < 3000) if (rx_session_advance_dt(s, 1.f / 60)) break;
    for (int i = 0; i < 1500 && rx_session_get_state(s) != RX_SESSION_RACING; i++) if (rx_session_advance_dt(s, 1.f / 60)) break;
    if (rx_session_get_state(s) != RX_SESSION_RACING) { printf("not racing (state %d): %s\n", (int)rx_session_get_state(s), rx_session_last_error(s)); return 1; }
    const rx_addr g = U32(0, 0x00a946b8u), ter = terrain(), scratch = rx_reflex_aligned_alloc(64);
    static rx_slot slots[RX_MAX_RIDERS]; const int ns = rx_session_slots(s, slots, RX_MAX_RIDERS);
    rx_addr act = 0;
    for (int i = 0; i < ns; i++) { const rx_addr p = g + 0x7460 + (uint32_t)slots[i].slot * 0x12a0; if (U32(p, 0x94)) { act = U32(p, 0x94); break; } }
    printf("LEVEL %s riders asked %d slots %d mesh_ground %d activity %08x\n", argv[2], e.riders, ns, rx_ms_mesh_ground(), act);
    if (!act || !ter) { printf("no activity / terrain\n"); return 1; }
    /* the roam line */
    {
        const rx_addr blk = act + 0x890, secs = U32(blk, 0x130);
        const int32_t nsec = (int32_t)U32(blk, 0x1d8);
        int nodes = 0, shown = 0; double dsum = 0, dmax = 0;
        for (int32_t k = 0; k < nsec && secs; k++) {
            const rx_addr sec = U32(secs, 4u * (uint32_t)k);
            int nn = 0;
            for (rx_addr n = U32(sec, 0); n; n = U32(n, 0x64)) {
                nn++; nodes++;
                SF32(scratch, 0, F32(n, 0)); SF32(scratch, 4, 0); SF32(scratch, 8, F32(n, 8)); SF32(scratch, 12, 1);
                uint32_t edx = 0; float h = 0;
                if (phys_terrain_base_height_at(ter, scratch, &edx)) h = F32(scratch, 4);
                const double d = F32(n, 4) - h; dsum += d; if (fabs(d) > dmax) dmax = fabs(d);
                if (shown < 6 && (nn == 1)) { shown++; printf("  NODE section %d first node at %.1f %.1f %.1f, the heightfield under it %.1f\n", (int)k, F32(n, 0), F32(n, 4), F32(n, 8), h); }
            }
            if (k < 40) printf("  SECTION %d nodes %d kind %08x next %u prev %u\n", (int)k, nn, U32(sec, 0x118), U32(sec, 0x10), U32(sec, 0x14));
        }
        printf("TRACK %s sections %d nodes %d, node height over the heightfield: mean %.1f ft, largest %.1f ft\n", (const char*)(rx_base + blk + 0x1f0), (int)nsec, nodes,
               nodes ? dsum / nodes : 0.0, dmax);
    }
    {
        int na = 0;
        for (uint32_t k = 0; k < 0x18; k++) {
            const rx_addr t = U32(act, 0xff190 + 4 * k);
            if (!t) continue;
            na++;
            printf("  AREA %u type '%s' area %u enabled %u at %.0f %.0f %.0f\n", k, (const char*)(rx_base + t + 0x108), U32(t, 0x104), U8(t, 0x210), F32(t, 0x60), F32(t, 0x64), F32(t, 0x68));
        }
        printf("AREAS %d StartActivity triggers\n", na);
    }
    if (getenv("FRL_BEH")) { const int r = frl_beh(ter, scratch); rx_session_destroy(s); return r; }   /* part H */
    static float last[RX_MAX_RIDERS][3], rode[RX_MAX_RIDERS], prior[RX_MAX_RIDERS], miny[RX_MAX_RIDERS]; static int resets[RX_MAX_RIDERS], have[RX_MAX_RIDERS];
    static rx_ambient_entity amb[4096]; static float amb0[4096][3]; static int amb_have;
    for (int i = 0; i < ns; i++) miny[i] = 1e9f;
    rx_remap_table remap; memset(&remap, 0, sizeof remap); rx_remap_defaults(&remap);
    int dik_of[256] = {0};
    for (int d = 255; d > 0; d--) if (remap.scan[d] > 0 && remap.scan[d] < 256) dik_of[remap.scan[d]] = d;
    for (int fr = 0; fr <= frames; fr++) {
        for (int i = 0; i < ns; i++) {
            const rx_addr p = g + 0x7460 + (uint32_t)slots[i].slot * 0x12a0, veh = U32(p, 0x1ac);
            if (!veh) continue;
            const float x = F32(veh, 0xc0), y = F32(veh, 0xc4), z = F32(veh, 0xc8);
            if (have[i]) { const float d = hypotf(x - last[i][0], z - last[i][2]); if (d < 20.f) rode[i] += d; }
            const float timer = F32(p, 0x116c);
            if (timer > prior[i] + .1f) { resets[i]++; if (resets[i] <= 12) printf("  RESET slot %d frame %d reason %u at %.0f %.1f %.0f\n", slots[i].slot, fr, U32(p, 0x1170), x, y, z); }
            prior[i] = timer; if (y < miny[i]) miny[i] = y;
            last[i][0] = x; last[i][1] = y; last[i][2] = z; have[i] = 1;
        }
        if (fr % every == 0) {
            printf("T %d (%.0f s)\n", fr, fr / 60.0);
            for (int i = 0; i < ns; i++) {
                const rx_addr p = g + 0x7460 + (uint32_t)slots[i].slot * 0x12a0, veh = U32(p, 0x1ac);
                if (!veh) { printf("  RIDER slot %d no vehicle\n", slots[i].slot); continue; }
                const uint32_t idx = (uint32_t)rx_world_group_rider_index(act, p);
                const rx_addr driver = U32(U32(act, U32(p, 0x908) ? 0x27c : 0x268), 4 * idx);
                const rx_addr roam = driver ? rx_driver_roam_behavior(driver) : 0;
                SF32(scratch, 0, last[i][0]); SF32(scratch, 4, 0); SF32(scratch, 8, last[i][2]); SF32(scratch, 12, 1);
                uint32_t edx = 0; float h = 0; if (phys_terrain_base_height_at(ter, scratch, &edx)) h = F32(scratch, 4);
                const float vx = F32(veh, 0x130), vz = F32(veh, 0x138);
                printf("  RIDER slot %d %s at %.0f %.1f %.0f (heightfield %.1f) speed %.1f rode %.0f ft resets %d lowest %.1f roam %s enabled %u state %u area %08x section %08x node %08x\n",
                       slots[i].slot, U32(p, 0x10) ? "AI" : "human", last[i][0], last[i][1], last[i][2], h, hypotf(vx, vz), rode[i], resets[i], miny[i],
                       roam ? "yes" : "none", roam ? U32(roam, 4) : 0, roam ? U32(roam, 0xc) : 0, roam ? U32(roam, 0x10) : 0, roam ? U32(roam, 0x30) : 0, roam ? U32(roam, 0x34) : 0);
                rode[i] = 0;
            }
            rx_ambient_info info; memset(&info, 0, sizeof info);
            static float nodes[16384 * 16];   /* FRL_ROAD (issue #58): the node world matrices, as the client gets them */
            const int na = getenv("FRL_ROAD") ? rx_session_ambient_entities(s, amb, 4096, nodes, 16384, &info) : rx_session_ambient_entities(s, amb, 4096, NULL, 0, &info);
            int shown = 0, moved = 0, kinds[17] = {0};
            for (int i = 0; i < na; i++) {
                if (amb[i].kind >= 0 && amb[i].kind < 17) kinds[amb[i].kind]++;
                const float x = amb[i].matrix[12], y = amb[i].matrix[13], z = amb[i].matrix[14];
                const float d = amb_have ? sqrtf((x - amb0[i][0]) * (x - amb0[i][0]) + (y - amb0[i][1]) * (y - amb0[i][1]) + (z - amb0[i][2]) * (z - amb0[i][2])) : 0.f;
                if (d > 0.5f) moved++;
                if (amb[i].kind != 4 && amb[i].kind != 8 && shown < amb_max && (d > 0.5f || !amb_have)) {
                    shown++;
                    float gy = 0.f; const int gg = rx_ms_mesh_ground_height(x, z, y, &gy);   /* the mesh ground under it, and its axes (MAP SCALE checks) */
                    printf("  AMBIENT %d %s '%s' id %d flags %x bones %d at %.1f %.1f %.1f moved %.1f ft; over the mesh ground %s%.1f; up %.2f %.2f %.2f fwd %.2f %.2f %.2f\n", i, kind_name(amb[i].kind), amb[i].model, amb[i].entity_id, amb[i].flags,
                           amb[i].bones, x, y, z, d, gg ? "" : "(none) ", y - gy, amb[i].matrix[4], amb[i].matrix[5], amb[i].matrix[6], amb[i].matrix[8], amb[i].matrix[9], amb[i].matrix[10]);
                    if (amb[i].kind == 11 && getenv("FRL_ROAD")) {   /* issue #58: the stop-logic vehicle's spline time, state, far road and wheels */
                        const rx_addr o = amb[i].object_id; int far = 0, wh = 0; float ang = 0, rad = 0;
                        const int have = rx_ut_road_state(o, F32(o, 0x364), &far, &wh, &ang, &rad);
                        printf("    ROAD id %d t %.3f state %u step %.5f lod %.0f far %d wheels %d radius %.3f angle %.3f%s" "\n", amb[i].entity_id, F32(o, 0x364), U32(o, 0x834), F32(o, 0x894),
                               amb[i].lod_distance, far, wh, rad, ang, have ? "" : " (no road row)");
                        if (amb[i].bones > 1 && amb[i].first_matrix >= 0 && amb[i].first_matrix + amb[i].bones <= 16384) {
                            /* node 1 (a wheel) in the root's frame, from the exported world matrices: where its centre is, and its up axis */
                            const float* R = nodes + 16 * amb[i].first_matrix; const float* Wm = R + 16;
                            float c[3], u[3];
                            for (int a = 0; a < 3; a++) {
                                c[a] = (Wm[12] - R[12]) * R[4 * a] + (Wm[13] - R[13]) * R[4 * a + 1] + (Wm[14] - R[14]) * R[4 * a + 2];
                                u[a] = Wm[4] * R[4 * a] + Wm[5] * R[4 * a + 1] + Wm[6] * R[4 * a + 2];
                            }
                            printf("    WHEEL id %d node 1 centre in the car's frame %.3f %.3f %.3f; its up axis there %.3f %.3f %.3f (angle %.3f)\n", amb[i].entity_id, c[0], c[1], c[2],
                                   u[0], u[1], u[2], atan2f(u[2], u[1]));
                            if (amb[i].bones >= 5) {   /* the four wheel centres in the world (the tyre bottoms against the ground: analyse.py) */
                                printf("    TYRES id %d", amb[i].entity_id);
                                for (int wi = 1; wi <= 4; wi++) printf(" %.2f %.3f %.2f", R[16 * wi + 12], R[16 * wi + 13], R[16 * wi + 14]);
                                printf("\n");
                            }
                        }
                    }
                }
                amb0[i][0] = x; amb0[i][1] = y; amb0[i][2] = z;
            }
            amb_have = 1;
            printf("  AMBIENT entities %d (objects %d) moved since the last report %d; by kind:", na, info.objects, moved);
            for (int k = 0; k < 17; k++) if (kinds[k]) printf(" %s %d", kind_name(k), kinds[k]);
            printf("\n");
        }
        uint8_t keys[256] = {0};
        if (getenv("FRL_HOLD")) {   /* FRL_HOLD=x:y:z (issue #58): the place the stop-logic vehicles read as the rider's, so none stops for him */
            float h[3] = {0, 0, 0}; sscanf(getenv("FRL_HOLD"), "%f:%f:%f", &h[0], &h[1], &h[2]);
            const rx_addr v = frl_vehicle(); SF32(v, 0xc0, h[0]); SF32(v, 0xc4, h[1]); SF32(v, 0xc8, h[2]);
        }
        if (getenv("FRL_WRECK")) keys[dik_of[remap.keyboard[0] & 255] & 255] = 0x80;
        if (rx_session_set_input(s, keys, NULL, 0) != 0 || rx_session_advance_dt(s, 1.f / 60)) { printf("stopped at frame %d: %s\n", fr, rx_session_last_error(s)); break; }
    }
    printf("END state %d\n", (int)rx_session_get_state(s));
    rx_session_destroy(s);
    return 0;
}
