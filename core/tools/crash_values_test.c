/* crash_values_test.c (issue 157) -- PHYSICS STUDIO's crash values (game/phys_studio.h "CRASHES"), headless through the product session.
 *   crash_values_test <install root> text
 *       the config text: `w` lines are taken, clamped, refused and written back as documented; a value of 1 is no change; the catalog
 *       has the five W lines and its hash is printed (it must equal a core's without the crash values).
 *   crash_values_test <install root> ride [race frames (3600)] [config text, "\n" and "\t" written out, e.g. "w\timpact\t3\n"]
 *       a National (NAT_Concord, the default MX bike, no computer riders) ridden flat out toward the race line with the default keys,
 *       so it crashes a lot. Every frame reads rx_session_reflex_hud and counts:
 *         wrecks    a wreck started for the local rider (the wreck kind P + 0xb44 leaves 0)
 *         saves     "WreckRecoverySuccess" events, falls: the player's fall total (P + 0x11d4)
 *         window    the longest reflex window seen (time_max, s)
 *         shown     frames the reflex arrows were on screen
 *       config "w\tsave\t0": REFLEX SAVE off: savable wrecks must not start.
 *       and prints one RESULT line. The rider never flicks the reflex stick, so saves stay 0 either way; the window and the falls tell.
 * Exit 0 ok, 1 a check failed, 2 usage / API failure. Compare runs with tools/crash_values_test.sh. */
#include "rx_api.h"
#include "rx_reflex_hud.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int fails;
static void check(int ok, const char* what) { printf("%s %s\n", ok ? "PASS" : "FAIL", what); if (!ok) fails++; }

static int scan_of(const rx_remap_table* r, int32_t id) { for (int k = 1; k < 256; k++) if (r->scan[k] == id) return k; return -1; }
static void forward_xz(const float q[4], float* fx, float* fz) {
    const float x = q[0], y = q[1], z = q[2], w = q[3];
    *fx = 2.f * (x * z + w * y); *fz = 1.f - 2.f * (x * x + y * y);
}
/* "\n" / "\t" written out in an argument -> the characters */
static void unescape(char* s) {
    char* o = s;
    for (; *s; s++) {
        if (s[0] == '\\' && s[1] == 'n') { *o++ = '\n'; s++; }
        else if (s[0] == '\\' && s[1] == 't') { *o++ = '\t'; s++; }
        else *o++ = *s;
    }
    *o = 0;
}

static int text_checks(rx_session* s, const char* root) {
    static char cat[4 << 20], rep[4096], got[4096];
    uint32_t need = 0;
    if (rx_phys_catalog(root, cat, sizeof cat, &need) != 0) { fprintf(stderr, "catalog: needs %u\n", need); return 2; }
    int w = 0;
    for (const char* p = cat; (p = strstr(p, "\nW\t")) != NULL; p++) w++;
    printf("HASH %08x\n", rx_phys_param_set_hash());
    check(w == 6, "the catalog has six W lines");
    check(strstr(cat, "\nW\timpact\t") && strstr(cat, "\nW\tpitch\t") && strstr(cat, "\nW\troll\t") && strstr(cat, "\nW\tyaw\t") && strstr(cat, "\nW\treflex\t") && strstr(cat, "\nW\tsave\t"),
          "impact, pitch, roll, yaw, reflex, save");

    int n = rx_session_phys_set(s, "w\timpact\t2\nw\treflex\t0\n", rep, sizeof rep);
    check(n == 2, "two crash values are two values set");
    check(rx_session_phys_active(s) & 1, "a config with only crash values is a config with changes (no records)");
    rx_session_phys_get(s, got, sizeof got, &need);
    check(strcmp(got, "w\timpact\t2\nw\treflex\t0\n") == 0, "written back as set");

    n = rx_session_phys_set(s, "w\tpitch\t99\nw\troll\t-4\nw\treflex\t7\n", rep, sizeof rep);
    rx_session_phys_get(s, got, sizeof got, &need);
    /* reflex 7 clamps to 1 = the original: not a change */
    check(n == 2 && strcmp(got, "w\tpitch\t3\nw\troll\t0\n") == 0 && strstr(rep, "clamped"), "values clamp to 0 .. 3 (reflex 0 .. 1)");

    n = rx_session_phys_set(s, "w\tyaw\t1\n", rep, sizeof rep);
    check(n == 0 && !(rx_session_phys_active(s) & 1), "a value of 1 is the original: no config");

    n = rx_session_phys_set(s, "w\tgravity\t2\nw\timpact\tnan\nw\timpact\n", rep, sizeof rep);
    check(n == 0 && strstr(rep, "3 line(s) refused"), "an unknown id, a non-number and a short line are refused");

    n = rx_session_phys_set(s, "", rep, sizeof rep);
    check(n == 0, "the empty config clears");
    n = rx_session_phys_set(s, "w\tsave\t0\n", rep, sizeof rep);
    got[0] = 0; rx_session_phys_get(s, got, sizeof got, &need);
    check(n == 1 && strcmp(got, "w\tsave\t0\n") == 0 && (rx_session_phys_active(s) & 1), "REFLEX SAVE off is a crash value");
    n = rx_session_phys_set(s, "w\tsave\t0.5\n", rep, sizeof rep);
    check(n == 0 && strstr(rep, "save is 0 or 1"), "REFLEX SAVE takes only 0 or 1");
    rx_session_phys_set(s, "", rep, sizeof rep);
    return fails ? 1 : 0;
}

int main(int argc, char** argv) {
    if (argc < 3) { fprintf(stderr, "usage: crash_values_test <install root> text | ride [race frames] [config text]\n"); return 2; }
    setvbuf(stdout, NULL, _IONBF, 0);
    rx_session* s = rx_session_create(argv[1]);
    if (!s) { fprintf(stderr, "create: %s\n", rx_session_last_error(NULL)); return 2; }
    if (strcmp(argv[2], "text") == 0) { const int r = text_checks(s, argv[1]); rx_session_destroy(s); return r; }

    const int frames = argc > 3 ? atoi(argv[3]) : 3600;
    char text[1024] = "";
    if (argc > 4) { snprintf(text, sizeof text, "%s", argv[4]); unescape(text); }
    rx_remap_table remap; if (rx_remap_defaults(&remap)) { fprintf(stderr, "remap defaults\n"); return 2; }
    const int K_THR = scan_of(&remap, remap.keyboard[0]), K_LEFT = scan_of(&remap, remap.keyboard[2]), K_RIGHT = scan_of(&remap, remap.keyboard[3]);
    if (K_THR < 0 || K_LEFT < 0 || K_RIGHT < 0) { fprintf(stderr, "a default key has no scan code\n"); return 2; }
    int values = 0;
    if (text[0]) {
        char rep[2048];
        values = rx_session_phys_set(s, text, rep, sizeof rep);
        printf("CONFIG %d value(s): %s", values, rep);
        if (values <= 0) { fprintf(stderr, "the config set nothing\n"); rx_session_destroy(s); return 2; }
    }
    rx_event_spec e; rx_session_event_default(&e);
    e.vehicle_class = 2; e.riders = 1; e.ai_difficulty = 0; e.duration = 20; snprintf(e.duration_type, sizeof e.duration_type, "Laps");
    if (rx_session_event_load(s, &e)) { fprintf(stderr, "event load: %s\n", rx_session_last_error(s)); rx_session_destroy(s); return 2; }

    static float line[3 * 64];
    int racing = -1, wrecks = 0, shown = 0, prev_mode = 0, kinds[13] = {0};
    uint32_t saves = 0, fails_ev = 0, falls = 0, recovered = 0;
    float window = 0.f;
    for (int i = 0; i < 40000 && racing < frames; i++) {
        const rx_session_state st = rx_session_get_state(s);
        if (st == RX_SESSION_ERROR) { fprintf(stderr, "error: %s\n", rx_session_last_error(s)); break; }
        if (st == RX_SESSION_FINISHED) break;
        if (st == RX_SESSION_RACING) racing++;
        uint8_t keys[256] = {0};
        if (racing >= 0) {
            keys[K_THR] = 0x80;
            rx_bike_state b; const int n = rx_session_race_line(s, line, 64);
            if (n > 0 && rx_session_bike(s, &b) == 0) {
                const float px = b.position[0][0], pz = b.position[0][2];
                int k = 0; while (k < n - 1 && hypotf(line[3 * k] - px, line[3 * k + 2] - pz) < 40.f) k++;
                float fx, fz; forward_xz(b.orientation[0], &fx, &fz);
                const float tx = line[3 * k] - px, tz = line[3 * k + 2] - pz;
                const float err = atan2f(fx * tz - fz * tx, fx * tx + fz * tz);
                if (fabsf(err) > 0.08f) keys[err > 0.f ? K_LEFT : K_RIGHT] = 0x80;
            }
        }
        if (rx_session_set_input(s, keys, NULL, 0) || rx_session_advance_dt(s, 1.f / 60)) { fprintf(stderr, "advance: %s\n", rx_session_last_error(s)); rx_session_destroy(s); return 2; }
        if (racing < 0) continue;
        rx_reflex_hud_state h; memset(&h, 0, sizeof h); h.size = sizeof h; h.version = RX_REFLEX_HUD_VERSION;
        if (rx_session_reflex_hud(s, &h) || !h.valid) continue;
        if (h.mode != 0 && prev_mode == 0) {
            wrecks++;
            if (h.mode <= 12) kinds[h.mode]++;
            if (getenv("CRASH_TRACE")) printf("WRECK f %5d kind %2u class %2u type %2u window %.3f\n", racing, h.mode, h.wreck_class, h.wreck_type, h.time_max);
        }
        prev_mode = (int)h.mode;
        if (h.time_max > window) window = h.time_max;
        if (h.shown) shown++;
        saves = h.success_events; fails_ev = h.fail_events; falls = h.falls; recovered = h.recovered;
    }
    const int tainted = rx_session_phys_active(s);
    rx_session_destroy(s);
    if (racing < frames / 2) { printf("FAIL no race (%d race frames)\n", racing); return 1; }
    printf("RESULT frames %d values %d active %d wrecks %d falls %u fail_events %u saves %u recovered %u window %.3f shown %d kinds",
           racing, values, tainted, wrecks, falls, fails_ev, saves, recovered, window, shown);
    for (int k = 1; k <= 12; k++) if (kinds[k]) printf(" %d:%d", k, kinds[k]);
    printf("\n");
    return 0;
}
