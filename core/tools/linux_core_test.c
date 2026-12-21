/* linux_core_test.c -- librxcore.so loaded the way the client loads it (dlopen by path, exports by name), on Linux.
 *   linux_core_test <librxcore.so> <install root> [sessions (3)] [race frames (60)]
 *
 * 1. THE SESSION RESET (src/rx_reset.c, the rxdata / rxbss sections): <sessions> sessions one after another in the main image,
 *    each create -> reference event -> load frames -> race frames -> destroy. A hash of the local bike, the rider's bones, the
 *    bike's nodes and the camera after every race frame must be the same for every session, with the same number of load frames.
 * 2. THE ARENA IMAGE (RxNativeLoader.LoadArena): a copy of the library under another file name must load as a second image (its
 *    own exports, statics and arena), and a session in it must run while a session of the main image is alive, with the same hash.
 * Exit: 0 all equal, 1 a difference or an API failure, 2 usage. tools/linux_core_test.sh builds and runs it. */
#include "rx_api.h"

#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

typedef struct {
    void* lib;
    rx_session* (*create)(const char*);
    void (*destroy)(rx_session*);
    void (*event_default)(rx_event_spec*);
    int (*event_load)(rx_session*, const rx_event_spec*);
    int (*advance)(rx_session*);
    rx_session_state (*state)(const rx_session*);
    const char* (*last_error)(const rx_session*);
    int (*bike)(rx_session*, rx_bike_state*);
    int (*rider_pose)(rx_session*, float*, uint32_t);
    int (*bike_pose)(rx_session*, float*, uint32_t);
    int (*camera)(rx_session*, rx_camera*);
} image;

static void* sym(void* lib, const char* name) {
    void* p = dlsym(lib, name);
    if (!p) { fprintf(stderr, "linux_core_test: no export %s\n", name); exit(1); }
    return p;
}

static int open_image(image* im, const char* path) {
    im->lib = dlopen(path, RTLD_NOW | RTLD_LOCAL);
    if (!im->lib) { fprintf(stderr, "linux_core_test: dlopen %s: %s\n", path, dlerror()); return 0; }
    im->create = sym(im->lib, "rx_session_create");
    im->destroy = sym(im->lib, "rx_session_destroy");
    im->event_default = sym(im->lib, "rx_session_event_default");
    im->event_load = sym(im->lib, "rx_session_event_load");
    im->advance = sym(im->lib, "rx_session_advance");
    im->state = sym(im->lib, "rx_session_get_state");
    im->last_error = sym(im->lib, "rx_session_last_error");
    im->bike = sym(im->lib, "rx_session_bike");
    im->rider_pose = sym(im->lib, "rx_session_rider_pose");
    im->bike_pose = sym(im->lib, "rx_session_bike_pose");
    im->camera = sym(im->lib, "rx_session_camera");
    return 1;
}

static uint64_t fnv(uint64_t h, const void* p, size_t n) {
    const uint8_t* b = (const uint8_t*)p;
    for (size_t i = 0; i < n; i++) { h ^= b[i]; h *= 0x100000001b3ull; }
    return h;
}

typedef struct { uint64_t hash; int load_frames, race_frames; } result;

/* A session up to the end of its race frames; NULL with the reason printed when a step fails. */
static rx_session* ride(const image* im, const char* root, int frames, result* out, const char* what) {
    static float rider[69 * 16], nodes[64 * 16];
    memset(out, 0, sizeof *out);
    out->hash = 0xcbf29ce484222325ull;
    rx_session* s = im->create(root);
    if (!s) { fprintf(stderr, "linux_core_test: %s: create: %s\n", what, im->last_error(NULL)); return NULL; }
    rx_event_spec spec;
    im->event_default(&spec);
    if (im->event_load(s, &spec) != 0) { fprintf(stderr, "linux_core_test: %s: event load: %s\n", what, im->last_error(s)); im->destroy(s); return NULL; }
    while (im->state(s) == RX_SESSION_LOADING && out->load_frames < 10000) {
        if (im->advance(s) != 0) break;
        out->load_frames++;
    }
    for (int i = 0; i < frames && im->state(s) != RX_SESSION_ERROR; i++) {
        if (im->advance(s) != 0) break;
        out->race_frames++;
        rx_bike_state bike; rx_camera cam;
        memset(&bike, 0, sizeof bike); memset(&cam, 0, sizeof cam);
        memset(rider, 0, sizeof rider); memset(nodes, 0, sizeof nodes);
        im->bike(s, &bike); im->camera(s, &cam);
        const int nb = im->rider_pose(s, rider, 69), nn = im->bike_pose(s, nodes, 64);
        out->hash = fnv(out->hash, &bike, sizeof bike);
        out->hash = fnv(out->hash, &cam, sizeof cam);
        if (nb > 0) out->hash = fnv(out->hash, rider, (size_t)nb * 16 * sizeof(float));
        if (nn > 0) out->hash = fnv(out->hash, nodes, (size_t)nn * 16 * sizeof(float));
    }
    if (im->state(s) == RX_SESSION_ERROR) { fprintf(stderr, "linux_core_test: %s: %s\n", what, im->last_error(s)); im->destroy(s); return NULL; }
    printf("RESULT %s load_frames=%d race_frames=%d hash=%016llx\n", what, out->load_frames, out->race_frames, (unsigned long long)out->hash);
    return s;
}

static int same(const result* a, const result* b) { return a->hash == b->hash && a->load_frames == b->load_frames && a->race_frames == b->race_frames; }

int main(int argc, char** argv) {
    if (argc < 3) { fprintf(stderr, "usage: linux_core_test <librxcore.so> <install root> [sessions (3)] [race frames (60)]\n"); return 2; }
    const int sessions = argc > 3 ? atoi(argv[3]) : 3, frames = argc > 4 ? atoi(argv[4]) : 60;
    setvbuf(stdout, NULL, _IONBF, 0);
    image main_image, arena;
    if (!open_image(&main_image, argv[1])) return 1;

    result first, r;
    int ok = 1;
    for (int i = 0; i < sessions; i++) {
        char what[32];
        snprintf(what, sizeof what, "session=%d", i + 1);
        rx_session* s = ride(&main_image, argv[2], frames, i ? &r : &first, what);
        if (!s) return 1;
        main_image.destroy(s);
        if (i && !same(&first, &r)) { printf("FAIL %s differs from session 1 (the statics were not restored)\n", what); ok = 0; }
    }

    /* the arena image: a copy under another name, loaded while the main image stays */
    char copy[4096], cmd[8400];
    snprintf(copy, sizeof copy, "/tmp/librxcore-arena-%d.so", (int)getpid());
    snprintf(cmd, sizeof cmd, "cp '%s' '%s'", argv[1], copy);
    if (system(cmd) != 0) { fprintf(stderr, "linux_core_test: could not copy the library to %s\n", copy); return 1; }
    const int opened = open_image(&arena, copy);
    unlink(copy);
    if (!opened) return 1;
    if (arena.lib == main_image.lib || (void*)arena.create == (void*)main_image.create) { printf("FAIL the copy was mapped as the main image again (no second image)\n"); return 1; }
    rx_session* held = ride(&main_image, argv[2], frames, &r, "main-held");
    if (!held) return 1;
    if (!same(&first, &r)) { printf("FAIL the main image's session after the arena image loaded differs\n"); ok = 0; }
    rx_session* second = ride(&arena, argv[2], frames, &r, "arena-image");
    if (!second) return 1;
    if (!same(&first, &r)) { printf("FAIL the arena image's session differs\n"); ok = 0; }
    if (main_image.state(held) == RX_SESSION_ERROR || main_image.advance(held) != 0) { printf("FAIL the main image's session did not survive the arena image's\n"); ok = 0; }
    arena.destroy(second);
    main_image.destroy(held);
    printf(ok ? "PASS %d sessions and the arena image agree\n" : "FAIL\n", sessions);
    return ok ? 0 : 1;
}
