/* freeride_roam.c -- w-untamed-freeride-mesh part I: where the roaming riders of a Free Ride get stuck, and what they ride, read headless
 * through the PRODUCT session API (a sibling of freeride_life.c, which lists the riders and the ambient entities).
 *   freeride_roam <install root> <level> <location id> <riders> [frames]
 * Env: FRR_MOUNT=<track folder> rides a custom track mounted as <level>; FRR_LOG=<file> one line per AI rider per second (t, slot,
 * x y z, speed, state, target type, section, node index, fix-forward stage, resets); FRR_SLOW=<ft/s> walking pace (default 4.4);
 * FRR_AI=<skill> (default 95); FRR_WRECK=1 holds the local player's throttle (to see where his crash respawns him).
 * Prints
 *   TRACK    the roam line: sections (index, kind flags, node count, length, first / last node);
 *   AREAS    the StartActivity triggers;
 *   STUCK    every stretch an AI rider spends under walking pace for 3 s or more: start, length, position, state, target, section, node,
 *            and whether it got out (moved on) or was reset;
 *   COURSE   (when the track has sections with the course-line mark 0x40000000) every course run: rider, section, the share of the
 *            section ridden, how it ended;
 *   SUMMARY  per rider: distance, time under walking pace, longest stretch, resets, lowest y, areas reached; and the number of riders
 *            stuck (under walking pace for more than 10 s) at the same time, at most and on average;
 *   RESETS   per AI rider: its resets by kind (the reset's reason +0x1170: 2 a wreck's respawn, 4 back to the track: the stuck watchdog
 *            or a lost lap when roam_course's reset counter rose in the same frame, else the original's), and the sum over the AI riders.
 *            A human's reset runs its reset timer (+0x116c) and is counted by its rise; an AI rider's finishes in the same call
 *            (005501f0 -> 0054fff0), so its timer never rises: every reset of every rider sets the respawn fade clock (+0x11a8) to the
 *            fade length (0054fff0 -> 0054b780), and an AI rider's resets are counted by the rises of that clock. An AI rider's reset
 *            does not end a stuck stretch (a rider wrecking and put back at the same spot again and again stays one stretch, as before);
 *            a stretch that ends in the frame of an AI reset (the reset moved it on: the watchdog's, or a respawn a few feet away) says
 *            "reset".
 * Build: as freeride_life.c (static link with the product objects). */
#include "rx_api.h"
#include "rx_mem.h"
#include "../game/world_veh.h"
#include "../game/phys_terrain.h"
#include "../game/build_alloc.h"
#include "../game/map_scale.h"
#include "../game/race.h"
#include "../game/world_misc.h"
#include "../game/roam_course.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define COURSE_MARK 0x40000000u

static rx_session* s;
static rx_addr act, blk;
static int nsec;

static int sec_index(rx_addr sec) {
    const rx_addr secs = U32(blk, 0x130);
    for (int k = 0; k < nsec; k++) if (U32(secs, 4u * (uint32_t)k) == sec) return k;
    return -1;
}
static int node_index(rx_addr sec, rx_addr node) {
    int i = 0;
    if (!sec) return -1;
    for (rx_addr n = U32(sec, 0); n; n = U32(n, 0x64), i++) if (n == node) return i;
    return -1;
}
static int sec_nodes(rx_addr sec) { int i = 0; for (rx_addr n = sec ? U32(sec, 0) : 0; n; n = U32(n, 0x64)) i++; return i; }
static const char* area_type(rx_addr roam) {
    const rx_addr a = roam ? U32(roam, 0x10) : 0;
    return a ? (const char*)(rx_base + a + 0x108) : "-";
}
static rx_addr fix_forward(rx_addr d) {
    for (uint32_t i = 0; i < U32(d, 0xee0); i++) { const rx_addr b = U32(d, 0xe8 + 4 * i); if (b && U32(b, 0) == 0x0093fbbcu) return b; }
    return 0;
}

typedef struct {
    float last[3], rode, miny, slow_t, slow_total, slow_max, run_start_t; int have, resets, stuck_now, areas; float prior_timer, prior_fade;
    int by_reason[10], watchdog;
    float sx, sy, sz; int s_state, s_sec, s_node, s_reset0; char s_type[32];
    rx_addr c_sec; int c_first, c_best; float c_t0; rx_addr last_area;
    int laps;
    float hist[60][3]; int hn;
    uint8_t seen[2048]; int nseen;
} rider_t;
static int laps_by_sec[64];

int main(int argc, char** argv) {
    if (argc < 5) { fprintf(stderr, "usage: freeride_roam <install> <level> <location id> <riders> [frames]\n"); return 2; }
    setvbuf(stdout, NULL, _IONBF, 0);
    s = rx_session_create(argv[1]);
    if (!s) { fprintf(stderr, "create: %s\n", rx_session_last_error(NULL)); return 1; }
    if (getenv("FRR_MOUNT") && rx_session_mount_level(s, argv[2], getenv("FRR_MOUNT")) != 0) { fprintf(stderr, "mount: %s\n", rx_session_last_error(s)); return 1; }
    /* RX_MAP_SCALE_BASE / RX_MAP_SCALE: the track's default scale and the scale ridden (a track with mod.ini map_scale = 75: 0.75 / 0.75) */
    if (getenv("RX_MAP_SCALE_BASE") && rx_session_set_map_scale_base(s, (float)atof(getenv("RX_MAP_SCALE_BASE"))) != 0) { fprintf(stderr, "base: %s\n", rx_session_last_error(s)); return 1; }
    if (getenv("RX_MAP_SCALE") && rx_session_set_map_scale(s, (float)atof(getenv("RX_MAP_SCALE"))) != 0) { fprintf(stderr, "scale: %s\n", rx_session_last_error(s)); return 1; }
    rx_event_spec e; rx_session_event_default(&e);
    snprintf(e.event_type, sizeof e.event_type, "FreeRide");
    e.event_type_id = 9;
    snprintf(e.location, sizeof e.location, "%s", argv[2]);
    e.location_id = atoi(argv[3]);
    e.track_id = 0; e.vehicle_class = -1; e.riders = atoi(argv[4]); e.ai_difficulty = getenv("FRR_AI") ? atoi(getenv("FRR_AI")) : 95; e.duration = 0; e.duration_type[0] = 0; e.event_activation[0] = 0;
    const int frames = argc > 5 ? atoi(argv[5]) : 18000;
    const float slow = getenv("FRR_SLOW") ? (float)atof(getenv("FRR_SLOW")) : 4.4f;
    FILE* lg = getenv("FRR_LOG") ? fopen(getenv("FRR_LOG"), "w") : NULL;
    if (rx_session_event_load(s, &e) != 0) { printf("LOAD failed: %s\n", rx_session_last_error(s)); return 1; }
    int f = 0;
    while (rx_session_get_state(s) == RX_SESSION_LOADING && f++ < 3000) if (rx_session_advance_dt(s, 1.f / 60)) break;
    for (int i = 0; i < 1500 && rx_session_get_state(s) != RX_SESSION_RACING; i++) if (rx_session_advance_dt(s, 1.f / 60)) break;
    if (rx_session_get_state(s) != RX_SESSION_RACING) { printf("not racing (state %d): %s\n", (int)rx_session_get_state(s), rx_session_last_error(s)); return 1; }
    const rx_addr g = U32(0, 0x00a946b8u);
    static rx_slot slots[RX_MAX_RIDERS]; const int ns = rx_session_slots(s, slots, RX_MAX_RIDERS);
    for (int i = 0; i < ns; i++) { const rx_addr p = g + 0x7460 + (uint32_t)slots[i].slot * 0x12a0; if (U32(p, 0x94)) { act = U32(p, 0x94); break; } }
    printf("LEVEL %s riders asked %d slots %d mesh_ground %d activity %08x\n", argv[2], e.riders, ns, rx_ms_mesh_ground(), act);
    if (!act) return 1;
    blk = act + 0x890; nsec = (int)U32(blk, 0x1d8);
    int ncourse = 0;
    {
        const rx_addr secs = U32(blk, 0x130);
        for (int k = 0; k < nsec && secs; k++) {
            const rx_addr sec = U32(secs, 4u * (uint32_t)k);
            int nn = 0; rx_addr first = U32(sec, 0), lastn = 0;
            for (rx_addr n = first; n; n = U32(n, 0x64)) { nn++; lastn = n; }
            if (U32(sec, 0x118) & COURSE_MARK) ncourse++;
            printf("  SECTION %d kind %08x veh %02x nodes %d length %.0f next %u first %.0f %.0f %.0f last %.0f %.0f %.0f\n", k, U32(sec, 0x118), U8(sec, 0x18 + 4 * 1), nn,
                   F32(sec, 0x120), U32(sec, 0x10), first ? F32(first, 0) : 0, first ? F32(first, 4) : 0, first ? F32(first, 8) : 0,
                   lastn ? F32(lastn, 0) : 0, lastn ? F32(lastn, 4) : 0, lastn ? F32(lastn, 8) : 0);
        }
        printf("TRACK %s sections %d course sections %d\n", (const char*)(rx_base + blk + 0x1f0), nsec, ncourse);
    }
    for (uint32_t k = 0; k < 0x18; k++) {
        const rx_addr t = U32(act, 0xff190 + 4 * k);
        if (t) printf("  AREA %u type '%s' area byte %u at %.0f %.0f %.0f\n", k, (const char*)(rx_base + t + 0x108), U8(t, 0x104), F32(t, 0x60), F32(t, 0x64), F32(t, 0x68));
    }
    {   /* the view's activities the roaming's journey's end looks its area up in (00530740: 0055f630 over holder + 0x21da0) */
        const rx_addr frame = U32(0, 0x00a95844);
        rx_addr holder = 0;
        if (U32(U32(frame, 0x20), 0x34) == 1) holder = U32(U32(0, 0x00a946b8), 0x5a54);
        else if (U32(U32(frame, 0x1c), 0x34) == 1) holder = U32(U32(0, 0x00a946b8), 0x20c8);
        if (holder) {
            const rx_addr mgr = holder + 0x21da0;
            for (int32_t i = 0; i < I32(mgr, 8); i++) { const rx_addr a = U32(U32(mgr, 4), 4u * (uint32_t)i); printf("  ACTIVITY %d kind %u area %u at %08x\n", (int)i, U32(a, 0x23c), U32(a, 0x220), a); }
        }
    }
    static rider_t R[RX_MAX_RIDERS];
    for (int i = 0; i < ns; i++) R[i].miny = 1e9f;
    rx_remap_table remap; memset(&remap, 0, sizeof remap); rx_remap_defaults(&remap);
    int dik_of[256] = {0};
    for (int d = 255; d > 0; d--) if (remap.scan[d] > 0 && remap.scan[d] < 256) dik_of[remap.scan[d]] = d;
    int stuck_max = 0; double stuck_sum = 0; int stuck_samples = 0, episodes = 0, episodes10 = 0;
    uint32_t rc_resets_prior = 0;
    for (int fr = 0; fr <= frames; fr++) {
        const float t = fr / 60.0f;
        int stuck_count = 0;
        uint32_t rc[5]; rx_rc_stats(rc);
        const int rc_reset = fr > 0 && rc[2] != rc_resets_prior;   /* roam_course reset a rider in the last frame (the watchdog, a lost lap) */
        rc_resets_prior = rc[2];
        for (int i = 0; i < ns; i++) {
            const rx_addr p = g + 0x7460 + (uint32_t)slots[i].slot * 0x12a0, veh = U32(p, 0x1ac);
            if (!veh) continue;
            rider_t* r = &R[i];
            const float x = F32(veh, 0xc0), y = F32(veh, 0xc4), z = F32(veh, 0xc8);
            /* the speed: the ground distance over the last second (the velocity field +0x130 is not in ft/s) */
            const int hk = r->hn % 60;
            const float sp = r->hn >= 60 ? hypotf(x - r->hist[hk][0], z - r->hist[hk][2]) : 99.f;
            r->hist[hk][0] = x; r->hist[hk][1] = y; r->hist[hk][2] = z; r->hn++;
            if (r->have) { const float d = hypotf(x - r->last[0], z - r->last[2]); if (d < 20.f) r->rode += d; }
            const float timer = F32(p, 0x116c);
            int reset = 0, ai_reset = 0;
            if (timer > r->prior_timer + .1f) { r->resets++; reset = 1; }
            const float fade = F32(p, 0x11a8);
            if (U32(p, 0x10) && r->have && !reset && fade > r->prior_fade + 1e-4f) {   /* an AI rider's reset: its fade clock rose */
                r->resets++; ai_reset = 1;
                const uint32_t why = U32(p, 0x1170);
                if (why < 10) r->by_reason[why]++;
                if (why == 4 && rc_reset) r->watchdog++;
            }
            r->prior_timer = timer; r->prior_fade = fade; if (y < r->miny) r->miny = y;
            r->last[0] = x; r->last[1] = y; r->last[2] = z; r->have = 1;
            if (!U32(p, 0x10)) {   /* the human: where a reset puts him, against where it started and the nearest node of the line */
                static int hframe = -1; static float hx, hy, hz, px_, pz_;
                if (reset) { hframe = fr; hx = x; hy = y; hz = z; }
                const int jump = hframe >= 0 && fr > hframe && hypotf(x - px_, z - pz_) > 8.f;   /* the reset's move: one frame, more than 8 ft */
                px_ = x; pz_ = z;
                if (hframe >= 0 && fr > hframe + 600) { printf("HUMAN reset at frame %d at %.0f %.1f %.0f: no move within 10 s\n", hframe, hx, hy, hz); hframe = -1; }
                if (hframe >= 0 && jump) {
                    float best = 1e30f; int bs = -1;
                    for (int k = 0; k < nsec; k++)
                        for (rx_addr n = U32(U32(U32(blk, 0x130), 4u * (uint32_t)k), 0); n; n = U32(n, 0x64)) {
                            const float d = hypotf(F32(n, 0) - x, F32(n, 8) - z);
                            if (d < best) { best = d; bs = k; }
                        }
                    printf("HUMAN reset began at frame %d at %.0f %.1f %.0f (where he lay); put down %d frames later at %.0f %.1f %.0f, %.0f ft from there; the nearest line node %.0f ft (section %d)\n",
                           hframe, hx, hy, hz, fr - hframe, x, y, z, hypotf(x - hx, z - hz), best, bs);
                    hframe = -1;
                }
                continue;
            }
            const uint32_t idx = (uint32_t)rx_world_group_rider_index(act, p);
            const rx_addr driver = U32(U32(act, U32(p, 0x908) ? 0x27c : 0x268), 4 * idx);
            const rx_addr roam = driver ? rx_driver_roam_behavior(driver) : 0;
            const rx_addr ff = driver ? fix_forward(driver) : 0;
            const rx_addr sec = roam ? U32(roam, 0x30) : 0, node = roam ? U32(roam, 0x34) : 0;
            const int si = sec ? sec_index(sec) : -1;
            if (roam && U32(roam, 0x10) != r->last_area) { if (r->last_area) r->areas++; r->last_area = U32(roam, 0x10); }
            /* course runs */
            if (sec && (U32(sec, 0x118) & COURSE_MARK) && r->c_sec == sec) {
                const int ni = node_index(sec, node);
                if (ni >= 0 && ni < 2048 && !r->seen[ni]) { r->seen[ni] = 1; r->nseen++; }
                if (ni > r->c_best) r->c_best = ni;
            } else {
                if (r->c_sec) {
                    /* the run ends: a lap (or the course once) when the rider was given 95 % of the section's nodes as targets */
                    const int nn = sec_nodes(r->c_sec), full = r->nseen * 100 >= nn * 95;
                    printf("COURSE slot %d section %d (%s) from node %d, %d of %d nodes in %.0f s, %s (now %s, section %d)\n", slots[i].slot, sec_index(r->c_sec),
                           (U32(r->c_sec, 0x118) & 0x800) ? "national" : (U32(r->c_sec, 0x118) & 0x20) ? "supermoto" : (U32(r->c_sec, 0x118) & 0x100) ? "waypoint" :
                           (U32(r->c_sec, 0x118) & 0x400) ? "opencross" : "?", r->c_first, r->nseen, nn, t - r->c_t0, full ? "WHOLE" : "part", area_type(roam), si);
                    if (full) { r->laps++; const int k = sec_index(r->c_sec); if (k >= 0 && k < 64) laps_by_sec[k]++; }
                    r->c_sec = 0;
                }
                if (sec && (U32(sec, 0x118) & COURSE_MARK)) {
                    const int ni = node_index(sec, node);
                    r->c_sec = sec; r->c_first = ni; r->c_best = ni; r->c_t0 = t; memset(r->seen, 0, sizeof r->seen); r->nseen = 0;
                    if (ni >= 0 && ni < 2048) { r->seen[ni] = 1; r->nseen = 1; }
                }
            }
            if (lg && fr % 60 == 0)
                fprintf(lg, "%.0f %d %.0f %.1f %.0f %.1f %u %s %d %d %u %d %.2f %.2f %u %.1f in %.2f %.2f %.2f rev %u fwd %.2f %.2f %.2f vel %.1f %.1f %.1f\n", t, slots[i].slot, x, y, z, sp, roam ? U32(roam, 0xc) : 99, area_type(roam), si,
                        node_index(sec, node), ff ? U32(ff, 0x18) : 99, r->resets, F32(p, 0x116c), F32(p, 0x1168), U32(veh, 0x280), driver ? F32(driver, 0x130) : -1.f,
                        driver ? F32(driver, 0x3c0) : 0.f, driver ? F32(driver, 0x3c4) : 0.f, driver ? F32(driver, 0x3c8) : 0.f, driver ? U32(driver, 0x3d0) : 0u,
                        F32(veh, 0x130), F32(veh, 0x134), F32(veh, 0x138), F32(veh, 0x160), F32(veh, 0x164), F32(veh, 0x168));
            if (sp < slow && !reset) {
                if (r->slow_t == 0) { r->run_start_t = t; r->sx = x; r->sy = y; r->sz = z; r->s_state = roam ? (int)U32(roam, 0xc) : -1; r->s_sec = si; r->s_node = node_index(sec, node);
                                      r->s_reset0 = r->resets; snprintf(r->s_type, sizeof r->s_type, "%s", area_type(roam)); }
                r->slow_t += 1 / 60.0f; r->slow_total += 1 / 60.0f;
                if (r->slow_t > r->slow_max) r->slow_max = r->slow_t;
                if (r->slow_t > 10.f) stuck_count++;
            } else if (r->slow_t > 0) {
                if (r->slow_t >= 3.f) {
                    episodes++; if (r->slow_t > 10.f) episodes10++;
                    printf("STUCK slot %d from %.0f s for %.1f s at %.0f %.1f %.0f state %d target %s section %d node %d, %s at %.0f %.0f (state now %u, ff %u)\n", slots[i].slot,
                           r->run_start_t, r->slow_t, r->sx, r->sy, r->sz, r->s_state, r->s_type, r->s_sec, r->s_node, (reset || ai_reset) ? "reset" : "moved on", x, z,
                           roam ? U32(roam, 0xc) : 99, ff ? U32(ff, 0x18) : 99);
                }
                r->slow_t = 0;
            }
        }
        if (stuck_count > stuck_max) stuck_max = stuck_count;
        stuck_sum += stuck_count; stuck_samples++;
        uint8_t keys[256] = {0};
        if (getenv("FRR_WRECK")) keys[dik_of[remap.keyboard[0] & 255] & 255] = 0x80;
        if (rx_session_set_input(s, keys, NULL, 0) != 0 || rx_session_advance_dt(s, 1.f / 60)) { printf("stopped at frame %d: %s\n", fr, rx_session_last_error(s)); break; }
    }
    int ai_resets[5] = {0};
    for (int i = 0; i < ns; i++) {
        rider_t* r = &R[i];
        const rx_addr p = g + 0x7460 + (uint32_t)slots[i].slot * 0x12a0;
        if (r->slow_t >= 3.f)
            printf("STUCK slot %d from %.0f s for %.1f s at %.0f %.1f %.0f state %d target %s section %d node %d, still there at the end\n", slots[i].slot, r->run_start_t,
                   r->slow_t, r->sx, r->sy, r->sz, r->s_state, r->s_type, r->s_sec, r->s_node);
        printf("SUMMARY slot %d %s rode %.0f ft, under walking pace %.0f s (longest %.0f s), resets %d, lowest y %.1f, last at %.0f %.1f %.0f, area changes %d, course runs end to end %d\n",
               slots[i].slot, U32(p, 0x10) ? "AI" : "human", r->rode, r->slow_total, r->slow_max, r->resets, r->miny, r->last[0], r->last[1], r->last[2], r->areas, r->laps);
        if (U32(p, 0x10)) {
            const int b = r->by_reason[2] + r->by_reason[4];
            printf("RESETS slot %d AI %d: wreck respawns %d, back to the track %d (stuck watchdog or lost lap %d), other %d\n", slots[i].slot, r->resets,
                   r->by_reason[2], r->by_reason[4], r->watchdog, r->resets - b);
            ai_resets[0] += r->resets; ai_resets[1] += r->by_reason[2]; ai_resets[2] += r->by_reason[4]; ai_resets[3] += r->watchdog; ai_resets[4] += r->resets - b;
        }
    }
    printf("RESETS AI riders %d: wreck respawns %d, back to the track %d (stuck watchdog or lost lap %d), other %d\n", ai_resets[0], ai_resets[1], ai_resets[2],
           ai_resets[3], ai_resets[4]);
    printf("STUCK riders (under %.1f ft/s for more than 10 s) at once: at most %d, on average %.2f; stretches of 3 s or more %d, of more than 10 s %d\n", slow, stuck_max,
           stuck_samples ? stuck_sum / stuck_samples : 0.0, episodes, episodes10);
    for (int k = 0; k < 64 && k < nsec; k++) if (laps_by_sec[k]) printf("LAPS section %d: %d whole runs\n", k, laps_by_sec[k]);
    { uint32_t c[12]; rx_rc_course_stats(c); static const char* ev[4] = {"national", "supermoto", "waypoint", "opencross"};
      for (int k = 0; k < 4; k++) printf("COURSES %s: whole laps / runs (95 %% of the nodes) %u, ended at the section's end %u, given up %u\n", ev[k], c[3 * k], c[3 * k + 1], c[3 * k + 2]); }
    { uint32_t st[5]; rx_rc_stats(st); printf("ROAM COURSE (roam_course.c) courses done %u, laps taken on round past their end %u, watchdog resets %u, watchdog area changes %u, courses given up %u, stuck a minute and sent to a free ride start %u\n", st[0], st[1], st[2], st[3], st[4], rx_rc_long_resets()); }
    if (lg) fclose(lg);
    rx_session_destroy(s);
    return 0;
}
