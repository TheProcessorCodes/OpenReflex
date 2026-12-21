/* timed_start_skip_test.c -- a timed stage's start with the event intro skipped, headless (the online gate that never dropped, 1.5.0).
 * A timed race (the championship HEAT class: an online timed race, a weekend's stage) starts on the start board: its Countdown ends when
 * the board, counting in its job states 0 / 4, ran its time out (MXActivityRace::vf26). The race intro walks the board there (step 6, then
 * its end), but skipped under a championship event kind it ends at once (RaceIntroScenario::vf4) and leaves the board waiting at B (job
 * state 2), which counts nothing: the Countdown never ended. Online every rider's intro is skipped, so no timed race started.
 * One session: the exhibition event, the weekend's HEAT timed 1:00 + 2, the start board armed (the host's draw), then
 *   skip     rx_session_skip_scenario every frame of the Pre state from the 30th on (the online ride's skip)
 *   noskip   the intro left alone
 * and the frames from the Countdown's first to the race's (60 Hz). Prints "COUNTDOWN <frames>".
 *   timed_start_skip_test <install root> skip|noskip [location (NAT_Concord)] [board seconds (4)] [discipline 0 National | 1 Supercross (location SX_Springfield)]
 * Exit 0: the race began within a second of the board's time; 1: it did not (or never). Links against the product core. */
#include "rx_api.h"
#include "rx_champ_weekend.h"
#include "rx_scene_pages_api.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

int main(int argc, char** argv) {
    if (argc < 3) { fprintf(stderr, "usage: timed_start_skip_test <install root> skip|noskip [location] [board seconds] [discipline]\n"); return 2; }
    const int skip = !strcmp(argv[2], "skip");
    const char* location = argc > 3 ? argv[3] : "NAT_Concord";
    const float board = argc > 4 ? (float)atof(argv[4]) : 4.0f;
    const int discipline = argc > 5 ? atoi(argv[5]) : RX_CHAMP_NATIONAL;
    setvbuf(stdout, NULL, _IONBF, 0);

    rx_champ_weekend w;
    if (rx_champ_weekend_begin(&w, discipline) != 0) { fprintf(stderr, "begin failed\n"); return 2; }
    if (rx_champ_weekend_goto_stage(&w, 1) != 0 || rx_champ_weekend_set_timing(&w, 1, 1, 2) != 0) { fprintf(stderr, "the HEAT's timing failed\n"); return 2; }
    rx_session* s = rx_session_create(argv[1]);
    if (!s) { fprintf(stderr, "create: %s\n", rx_session_last_error(NULL)); return 2; }
    if (rx_session_set_start_board(s, board)) { fprintf(stderr, "arm: %s\n", rx_session_last_error(s)); return 2; }
    rx_event_spec e; rx_session_event_default(&e);
    snprintf(e.location, sizeof e.location, "%s", location);
    e.riders = 1;
    if (discipline == RX_CHAMP_SUPERCROSS) {   /* the Supercross exhibition event (as champ_weekend_test: EventTypeId 8, SX_Springfield 78) */
        snprintf(e.event_type, sizeof e.event_type, "Supercross");
        e.event_type_id = 8; e.location_id = 78;
    }
    if (rx_session_event_load(s, &e)) { fprintf(stderr, "load: %s\n", rx_session_last_error(s)); return 2; }
    if (rx_session_champ_stage_apply(s, &w)) { fprintf(stderr, "stage apply: %s\n", rx_session_last_error(s)); return 2; }
    uint8_t keys[256]; memset(keys, 0, sizeof keys);
    int state = -1, pre = 0, countdown = -1, skips = 0;
    const int limit = (int)((board + 1.0f) * 60.0f);
    for (int i = 0; i < 40000; i++) {
        if (rx_session_get_state(s) == RX_SESSION_ERROR) { fprintf(stderr, "%s\n", rx_session_last_error(s)); return 2; }
        rx_race_state rs; memset(&rs, 0, sizeof rs); rx_session_race(s, &rs);
        if (rs.valid && rs.state != state) { printf("frame %6d activity state %d\n", i, rs.state); state = rs.state; }
        if (rs.valid && rs.state == 0 && ++pre >= 30 && skip) { rx_session_skip_scenario(s); skips++; }
        if (rs.valid && rs.state == 1 && countdown < 0) countdown = 0;
        if (rs.valid && rs.state >= 2) {
            printf("COUNTDOWN %d frames (%.3f s), board %.3f s, %d skip request(s)\n", countdown, countdown / 60.0, (double)board, skips);
            const int ok = countdown >= 0 && countdown <= limit;
            printf("%s the race began within a second of the board's time\n", ok ? "PASS" : "FAIL");
            return ok ? 0 : 1;
        }
        if (countdown >= 0 && ++countdown > limit + 600) {
            printf("COUNTDOWN never ended: %d frames (%.1f s) against a board of %.3f s (its timer still %.3f s), %d skip request(s)\n", countdown, countdown / 60.0, (double)board, (double)rs.start_timer, skips);
            printf("FAIL the race began within a second of the board's time\n");
            return 1;
        }
        if (rx_session_set_input(s, keys, NULL, 0) || rx_session_advance_dt(s, 1.f / 60)) { fprintf(stderr, "advance: %s\n", rx_session_last_error(s)); return 2; }
    }
    fprintf(stderr, "no Countdown\n"); return 1;
}
