/* train_hit.c -- inv-train (2026-11-27): MOVING COLLISION (spline_collision.c) on a mounted custom track. Not a product tool.
 *   train_hit <install root> <level> <location id> [frames]      env TH_MOUNT=<track folder> (mounted as <level>)
 * Without TH_AT: the spline-collision entities and, every TH_EVERY frames (default 60), the first entity's position and its static
 * record's pose (they must agree) and the player's position.
 * TH_AT="x:y:z:dx:dz:frame": at that frame the player is placed (the save spot + UseResetPoint, as freeride_borders) at (x, y, z) facing
 * (dx, dz), then left without input: every 10 frames its position, speed, wreck and reset state and the nearest moving-collision entity;
 * an END line with the largest move from the placed point, the wrecks and the resets.
 * TH_RIDE=1 with TH_AT: throttle held after the placement (a rider riding into the train's side).
 * Build: corebuild.sh-style link against the core objects. */
#include "rx_api.h"
#include "rx_mem.h"
#include "../game/world_veh.h"
#include "../game/build_alloc.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

int rx_spline_collision_count(void);
uint32_t rx_spline_collision_updates(void);
int rx_spline_collision_entry(int i, rx_addr* e, int32_t* index);
rx_addr rx_phys_world_of_scene(rx_addr scene);

static rx_session* s;
static rx_addr player;
static int dik_of[256];
static rx_remap_table remap;
#define KB(col) (dik_of[remap.keyboard[(col)] & 255] & 255)

static rx_addr local_player(void) {
    const rx_addr g = U32(0, 0x00a946b8u);
    for (uint32_t i = 0; i < U8(g, 0x1541c) && i < 8; i++) {
        const uint32_t slot = U32(g, 0x153ec + 4u * i);
        if (slot < 16 && U32(g + 0x7460 + slot * 0x12a0, 0x10) == 0) return g + 0x7460 + slot * 0x12a0;
    }
    return 0;
}
static int step(const uint8_t* keys) {
    if (rx_session_set_input(s, keys, NULL, 0) != 0) return 1;
    return rx_session_advance_dt(s, 1.f / 60);
}
static void pose(float pos[3], float* speed) {
    rx_bike_state b; memset(&b, 0, sizeof b); rx_session_bike(s, &b);
    pos[0] = b.position[0][0]; pos[1] = b.position[0][1]; pos[2] = b.position[0][2]; *speed = b.speed;
}
uint32_t scene_vcall(rx_addr obj, uint32_t off, int nargs, const uint32_t* args);
static rx_addr mbuf;
/* the entity's world matrix translation (vf15, the root matrix) */
static void ent_pos(rx_addr e, float p[3]) {
    if (!mbuf) mbuf = rx_reflex_aligned_alloc(64);
    uint32_t a = mbuf; scene_vcall(e, 0x3c, 1, &a);
    p[0] = F32(mbuf, 0x30); p[1] = F32(mbuf, 0x34); p[2] = F32(mbuf, 0x38);
}
/* the nearest moving-collision entity to p: its index, the distance */
static int nearest(const float p[3], float* dist, float q[3]) {
    int best = -1; float bd = 1e30f;
    for (int i = 0; i < rx_spline_collision_count(); i++) {
        rx_addr e; int32_t idx; rx_spline_collision_entry(i, &e, &idx);
        float t[3]; ent_pos(e, t);
        const float d = sqrtf((t[0] - p[0]) * (t[0] - p[0]) + (t[1] - p[1]) * (t[1] - p[1]) + (t[2] - p[2]) * (t[2] - p[2]));
        if (d < bd) { bd = d; best = i; q[0] = t[0]; q[1] = t[1]; q[2] = t[2]; }
    }
    *dist = bd; return best;
}

int main(int argc, char** argv) {
    if (argc < 4) { fprintf(stderr, "usage: train_hit <install> <level> <location id> [frames]\n"); return 2; }
    setvbuf(stdout, NULL, _IONBF, 0);
    s = rx_session_create(argv[1]);
    if (!s) { fprintf(stderr, "create: %s\n", rx_session_last_error(NULL)); return 1; }
    if (getenv("TH_MOUNT") && rx_session_mount_level(s, argv[2], getenv("TH_MOUNT")) != 0) { fprintf(stderr, "mount: %s\n", rx_session_last_error(s)); return 1; }
    rx_event_spec e; rx_session_event_default(&e);
    snprintf(e.event_type, sizeof e.event_type, "FreeRide"); e.event_type_id = 9;
    snprintf(e.location, sizeof e.location, "%s", argv[2]);
    e.location_id = atoi(argv[3]);
    e.track_id = 0; e.vehicle_class = -1; e.riders = 1; e.ai_difficulty = 0; e.duration = 0; e.duration_type[0] = 0; e.event_activation[0] = 0;
    const int frames = argc > 4 ? atoi(argv[4]) : 1800;
    if (rx_session_event_load(s, &e) != 0) { printf("LOAD failed: %s\n", rx_session_last_error(s)); return 1; }
    int f = 0;
    while (rx_session_get_state(s) == RX_SESSION_LOADING && f++ < 3000) if (rx_session_advance_dt(s, 1.f / 60)) break;
    for (int i = 0; i < 1500 && rx_session_get_state(s) != RX_SESSION_RACING; i++) if (rx_session_advance_dt(s, 1.f / 60)) break;
    if (rx_session_get_state(s) != RX_SESSION_RACING) { printf("not racing (state %d): %s\n", (int)rx_session_get_state(s), rx_session_last_error(s)); return 1; }
    memset(&remap, 0, sizeof remap); rx_remap_defaults(&remap);
    for (int d = 255; d > 0; d--) if (remap.scan[d] > 0 && remap.scan[d] < 256) dik_of[remap.scan[d]] = d;
    player = local_player();
    if (!player) { printf("no player\n"); return 1; }
    const int n = rx_spline_collision_count();
    printf("MOVING %d entities, %u pose updates so far\n", n, rx_spline_collision_updates());
    for (int i = 0; i < n; i++) {
        rx_addr en; int32_t idx; rx_spline_collision_entry(i, &en, &idx);
        float p[3]; ent_pos(en, p);
        const rx_addr world = rx_phys_world_of_scene(U32(en, 0x10));
        const rx_addr rec = world ? U32(world, 0x19c0) + ((uint32_t)idx << 6) : 0;
        const rx_addr sh = rec ? U32(rec, 0x28) : 0;
        printf("  ENT %d entity %08x static %d at %.1f %.1f %.1f record %.1f %.1f %.1f shape kind %u flags %x enabled %u\n", i, en, idx, p[0], p[1], p[2],
               rec ? F32(rec, 0) : 0.f, rec ? F32(rec, 4) : 0.f, rec ? F32(rec, 8) : 0.f, sh ? U32(sh, 0xc) : 0, sh ? U32(sh, 0x10) : 0, rec ? U8(rec, 0x38) : 0);
    }
    const char* at = getenv("TH_AT");
    float ax = 0, ay = 0, az = 0, adx = 0, adz = 1; int aframe = -1;
    if (at && sscanf(at, "%f:%f:%f:%f:%f:%d", &ax, &ay, &az, &adx, &adz, &aframe) != 6) { printf("bad TH_AT\n"); return 2; }
    const int every = getenv("TH_EVERY") ? atoi(getenv("TH_EVERY")) : 60;
    const int ride = getenv("TH_RIDE") != NULL;
    float place[3] = {0, 0, 0}, maxmove = 0, minnear = 1e30f;
    int placed = 0, wrecks = 0, wprev = 0, resets = 0; float prior_timer = 0;
    for (int i = 0; i < frames; i++) {
        uint8_t keys[256] = {0};
        if (i == aframe) {
            const float a = atan2f(adx, adz);
            SF32(player, 0x1140, ax); SF32(player, 0x1144, ay); SF32(player, 0x1148, az); SF32(player, 0x114c, 1.f);
            SF32(player, 0x1150, 0.f); SF32(player, 0x1154, sinf(a / 2)); SF32(player, 0x1158, 0.f); SF32(player, 0x115c, cosf(a / 2));
            SU32(player, 0x1130, 1);
            for (int k = 0; k < 3; k++) { uint8_t kk[256] = {0}; kk[KB(13)] = 0x80; if (step(kk)) return 1; i++; }
            for (int k = 0; k < 240; k++) {
                if (step(keys)) return 1;
                i++;
                float p[3], sp; pose(p, &sp);
                if (!(F32(player, 0x116c) > 0.f) && fabsf(p[0] - ax) < 15.f && fabsf(p[2] - az) < 15.f && k > 30) break;
            }
            float p[3], sp; pose(p, &sp);
            place[0] = p[0]; place[1] = p[1]; place[2] = p[2]; placed = 1; prior_timer = F32(player, 0x116c);
            float d, q[3]; int k = nearest(p, &d, q);
            printf("PLACED frame %d at %.1f %.1f %.1f speed %.1f nearest %d at %.1f ft (%.1f %.1f %.1f)\n", i, p[0], p[1], p[2], sp, k, d, q[0], q[1], q[2]);
            continue;
        }
        if (placed && ride) keys[KB(0)] = 0x80;
        if (step(keys)) { printf("stopped at %d: %s\n", i, rx_session_last_error(s)); return 1; }
        float p[3], sp; pose(p, &sp);
        if (!placed) {
            if (i % every == 0 && n > 0) {
                rx_addr en; int32_t idx; rx_spline_collision_entry(0, &en, &idx);
                const rx_addr world = rx_phys_world_of_scene(U32(en, 0x10));
                const rx_addr rec = U32(world, 0x19c0) + ((uint32_t)idx << 6);
                float q[3]; ent_pos(en, q);
                printf("  T %d ent0 %.1f %.1f %.1f record %.1f %.1f %.1f q %.3f %.3f %.3f %.3f player %.0f %.1f %.0f updates %u\n", i, q[0], q[1], q[2],
                       F32(rec, 0), F32(rec, 4), F32(rec, 8), F32(rec, 0x10), F32(rec, 0x14), F32(rec, 0x18), F32(rec, 0x1c), p[0], p[1], p[2], rx_spline_collision_updates());
            }
            continue;
        }
        rx_onboard_state o; memset(&o, 0, sizeof o); rx_session_onboard_state(s, &o);
        if (o.wrecked && !wprev) { wrecks++; printf("  WRECK frame %d at %.1f %.1f %.1f\n", i, p[0], p[1], p[2]); }
        wprev = o.wrecked;
        const float timer = F32(player, 0x116c);
        if (timer > prior_timer + .1f) { resets++; printf("  RESET frame %d reason %u at %.1f %.1f %.1f\n", i, U32(player, 0x1170), p[0], p[1], p[2]); }
        prior_timer = timer;
        const float mv = sqrtf((p[0] - place[0]) * (p[0] - place[0]) + (p[1] - place[1]) * (p[1] - place[1]) + (p[2] - place[2]) * (p[2] - place[2]));
        if (mv > maxmove) maxmove = mv;
        float d, q[3]; int k = nearest(p, &d, q);
        if (d < minnear) minnear = d;
        if (i % 10 == 0) printf("  S %d pos %.1f %.1f %.1f speed %.1f wrecked %d timer %.2f moved %.1f nearest %d %.1f ft (%.1f %.1f %.1f)\n", i, p[0], p[1], p[2], sp, o.wrecked, timer, mv, k, d, q[0], q[1], q[2]);
    }
    if (getenv("TH_RELOAD")) {   /* the event loaded again in the same session: the old scene's moving statics must be gone */
        rx_addr en0; int32_t ix0; rx_spline_collision_entry(0, &en0, &ix0);
        const rx_addr w0 = n > 0 ? rx_phys_world_of_scene(U32(en0, 0x10)) : 0;
        printf("RELOAD before: moving %d statics %d\n", rx_spline_collision_count(), w0 ? (int)((U32(w0, 0x19c4) - U32(w0, 0x19c0)) >> 6) : -1);
        rx_session_destroy(s);
        printf("RELOAD destroyed: moving %d (the host statics restored)\n", rx_spline_collision_count());
        s = rx_session_create(argv[1]);
        if (!s || (getenv("TH_MOUNT") && rx_session_mount_level(s, argv[2], getenv("TH_MOUNT")) != 0)) { printf("RELOAD create failed\n"); return 1; }
        if (rx_session_event_load(s, &e) != 0) { printf("RELOAD failed: %s\n", rx_session_last_error(s)); return 1; }
        int g = 0;
        while (rx_session_get_state(s) == RX_SESSION_LOADING && g++ < 3000) if (rx_session_advance_dt(s, 1.f / 60)) break;
        for (int k = 0; k < 1500 && rx_session_get_state(s) != RX_SESSION_RACING; k++) if (rx_session_advance_dt(s, 1.f / 60)) break;
        rx_addr en; int32_t ix; rx_spline_collision_entry(0, &en, &ix);
        const rx_addr w = rx_spline_collision_count() > 0 ? rx_phys_world_of_scene(U32(en, 0x10)) : 0;
        printf("RELOAD after: state %d moving %d statics %d world %08x (before %08x)\n", (int)rx_session_get_state(s), rx_spline_collision_count(),
               w ? (int)((U32(w, 0x19c4) - U32(w, 0x19c0)) >> 6) : -1, w, w0);
        for (int k = 0; k < 120; k++) { uint8_t kk[256] = {0}; if (step(kk)) break; }
        printf("RELOAD ran 120 frames, updates %u\n", rx_spline_collision_updates());
    }
    float p[3], sp; pose(p, &sp);
    printf("END updates %u placed %d end %.1f %.1f %.1f max_move %.1f min_nearest %.1f wrecks %d resets %d\n", rx_spline_collision_updates(), placed, p[0], p[1], p[2], maxmove, minnear, wrecks, resets);
    return 0;
}
