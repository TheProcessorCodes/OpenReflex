/* map_scale.c -- PORT ADDITION (not original game code): MAP SCALE (map_scale.h, core/plan/MAP_SCALE.md). */
#include "map_scale.h"
#include "build_activity.h"
#include "../src/fmt_modtrack.h"
#include <math.h>
#include <string.h>
#include <strings.h>

static float g_scale = 1.0f;     /* the session's (rx_session_set_map_scale); restored to 1 with the core's statics at destroy */
static int   g_depth;            /* open level brackets */
static uint32_t g_class;         /* the scene entity class being read */

static int g_custom;             /* MODS/TRACKS: the session rides a mounted custom track (rx_session_mount_level) */
void  rx_ms_set_custom_track(int on) { g_custom = on ? 1 : 0; }
int   rx_ms_custom_track(void) { return g_custom; }
uint32_t rx_ms_free_ride_course_drag(uint32_t mat) {
    return mat > 1 && g_custom && strcasecmp(rx_event_spec_get()->event_type, "FreeRide") == 0 ? 1u : mat;
}
int rx_ms_track_boundary(void) { return g_custom && !fmt_modtrack_active(); }

/* ---- FREE RIDE TRACK REGION (map_scale.h) ---- */
static float g_reg[RX_MS_REGION_MAX * 6];
static uint32_t g_reg_n;
static float g_reg_box[4];
/* the closed perimeter's grid (version 2): n x n cells from (x0, z0), cell ft, one bit a cell (index j * n + i), set = reset; any point
 * off the grid is reset too (everything outside the perimeter, out past the square's edge) */
#define RX_MS_GRID_MAX 1024
static uint8_t g_grid[(RX_MS_GRID_MAX * RX_MS_GRID_MAX + 7) / 8];
static uint32_t g_grid_n;
static float g_grid_x0, g_grid_z0, g_grid_cell;
static struct { rx_addr p; uint32_t valid; uint8_t spot[32]; } g_reg_spot[16];

void rx_ms_track_region_set(rx_addr data, uint32_t size) {
    g_reg_n = 0; g_grid_n = 0;
    memset(g_reg_spot, 0, sizeof g_reg_spot);
    if (!data || size < 12 || U32(data, 0) != 0x52435852u /* "RXCR" */ || (U32(data, 4) != 1 && U32(data, 4) != 2)) return;
    const uint32_t version = U32(data, 4), n = U32(data, 8);
    if (n == 0 || n > RX_MS_REGION_MAX || 12u + n * 24u > size) return;
    const float k = g_scale;   /* MAP SCALE: the region is the event level's own data, in the level's feet; it follows the world (1: bit for bit) */
    if (version == 2) {   /* the perimeter's grid after the triangles */
        const uint32_t g = 12u + n * 24u;
        if (g + 16u > size) return;
        const uint32_t gn = U32(data, g + 12);
        if (gn == 0 || gn > RX_MS_GRID_MAX || g + 16u + (gn * gn + 7u) / 8u != size) return;
        const float gc = F32(data, g + 8);
        if (!(gc > 0.0f)) return;
        for (uint32_t b = 0; b < (gn * gn + 7u) / 8u; b++) g_grid[b] = U8(data, g + 16 + b);
        g_grid_x0 = F32(data, g); g_grid_z0 = F32(data, g + 4); g_grid_cell = gc; g_grid_n = gn;
        if (k != 1.0f) { g_grid_x0 *= k; g_grid_z0 *= k; g_grid_cell *= k; }
    }
    g_reg_box[0] = g_reg_box[1] = 1e30f; g_reg_box[2] = g_reg_box[3] = -1e30f;
    for (uint32_t i = 0; i < n * 6; i++) {
        const float f = k != 1.0f ? F32(data, 12 + 4 * i) * k : F32(data, 12 + 4 * i);
        g_reg[i] = f;
        const int z = i & 1;
        if (f < g_reg_box[z]) g_reg_box[z] = f;
        if (f > g_reg_box[2 + z]) g_reg_box[2 + z] = f;
    }
    g_reg_n = n;
}
uint32_t rx_ms_track_region_count(void) { return g_reg_n; }

/* ---- MESH GROUND (map_scale.h) ---- */
static int g_mesh_ground, g_mesh_ground_reseat;
void rx_ms_mesh_ground_set(rx_addr data, uint32_t size) {
    g_mesh_ground = data && size >= 12 && U32(data, 0) == 0x474d5852u /* "RXMG" */ && U32(data, 4) == 1 && (U32(data, 8) & 1u);
    g_mesh_ground_reseat = g_mesh_ground && (U32(data, 8) & 2u);   /* RESEAT (issue #60): bit 1, only with bit 0 */
}
int rx_ms_mesh_ground(void) { return g_mesh_ground; }
int rx_ms_mesh_ground_reseat(void) { return g_mesh_ground_reseat; }
static int g_wheel_on_entity;
void rx_ms_wheel_on_entity_set(int on) { g_wheel_on_entity = on && g_mesh_ground; }
int rx_ms_wheel_on_entity(void) { return g_wheel_on_entity; }
const float* rx_ms_track_region_tris(void) { return g_reg; }

static int grid_hit(float px, float pz) {
    if (!g_grid_n) return 0;
    const float fi = floorf((px - g_grid_x0) / g_grid_cell), fj = floorf((pz - g_grid_z0) / g_grid_cell);
    if (!(fi >= 0.0f && fj >= 0.0f && fi < (float)g_grid_n && fj < (float)g_grid_n)) return 1;   /* off the grid (or NaN): outside the perimeter */
    const uint32_t k = (uint32_t)fj * g_grid_n + (uint32_t)fi;
    return (g_grid[k >> 3] >> (k & 7)) & 1;
}
int rx_ms_track_region_hit(float px, float pz) {
    if (grid_hit(px, pz)) return 1;
    if (!g_reg_n || px < g_reg_box[0] || pz < g_reg_box[1] || px > g_reg_box[2] || pz > g_reg_box[3]) return 0;
    for (uint32_t i = 0; i < g_reg_n; i++) {
        const float* t = g_reg + 6 * i;
        const float ax = t[0], az = t[1], bx = t[2], bz = t[3], cx = t[4], cz = t[5];
        const int s0 = (bz - az) * (px - ax) - (pz - az) * (bx - ax) > 0.0f;
        const int s1 = (cz - bz) * (px - bx) - (pz - bz) * (cx - bx) > 0.0f;
        const int s2 = (az - cz) * (px - cx) - (pz - cz) * (ax - cx) > 0.0f;
        if (s0 == s1 && s1 == s2) return 1;
    }
    return 0;
}

int rx_ms_track_region_check(rx_addr p, rx_addr v) {
    if (!g_reg_n || !p || !v) return 0;
    int k = -1;
    for (int i = 0; i < 16; i++) if (g_reg_spot[i].p == p) { k = i; break; }
    if (k < 0) for (int i = 0; i < 16; i++) if (g_reg_spot[i].p == 0) { k = i; g_reg_spot[i].p = p; g_reg_spot[i].valid = 0; break; }
    if (k < 0) return 0;
    if (!rx_ms_track_region_hit(F32(v, 0xc0), F32(v, 0xc8))) {
        if (!rx_ms_track_region_hit(F32(v, 0x200), F32(v, 0x208))) {
            for (uint32_t b = 0; b < 32; b++) g_reg_spot[k].spot[b] = U8(v, 0x200 + b);
            g_reg_spot[k].valid = 1;
        }
        return 0;
    }
    if (F32(p, 0x116c) > 0.0f) return 0;      /* a reset already runs */
    if (!g_reg_spot[k].valid) return 2;
    for (uint32_t b = 0; b < 32; b++) SU8(v, 0x200 + b, g_reg_spot[k].spot[b]);
    return 1;
}

static int g_any_vehicle;        /* ANY VEHICLE (core/plan/ANY_VEHICLE.md): the event rides a vehicle or a class its type never offered */
void  rx_ms_set_any_vehicle(int on) { g_any_vehicle = on ? 1 : 0; }
int   rx_ms_any_vehicle(void) { return g_any_vehicle; }

/* SPLINES (map_scale.h): the spline handles of the level's own spline entities */
#define MS_SPLINES 256
static rx_addr g_spline[MS_SPLINES];
static int g_nspline;
void  rx_ms_set(float s) { g_scale = s; g_depth = 0; g_nspline = 0; }
void  rx_ms_spline_mark(rx_addr handle) {
    if (!handle || rx_ms_load() == 1.0f) return;
    for (int i = 0; i < g_nspline; i++) if (g_spline[i] == handle) return;
    if (g_nspline < MS_SPLINES) g_spline[g_nspline++] = handle;
}
float rx_ms_spline_scale(rx_addr handle) {
    if (g_scale == 1.0f) return 1.0f;
    for (int i = 0; i < g_nspline; i++) if (g_spline[i] == handle) return g_scale;
    return 1.0f;
}
float rx_ms_scale(void) { return g_scale; }
float rx_ms_load(void) { return g_depth > 0 ? g_scale : 1.0f; }

static float g_base = 1.0f;      /* the track's default scale (rx_session_set_map_scale_base); restored to 1 at destroy */
void  rx_ms_set_base(float base) { g_base = base; }
float rx_ms_base(void) { return g_base; }
/* the client passes the scale as base x the player's percent: at 100 % the same float as the base; a relative tolerance covers a client
 * that rounds it differently */
int   rx_ms_records_off(void) { return fabsf(g_scale - g_base) > 1e-4f * g_base; }

static int is_level(const char* name, int exact) {
    if (g_scale == 1.0f || !name) return 0;
    const char* loc = rx_event_spec_get()->location;
    size_t n = strlen(loc);
    if (!n) return 0;
    if (exact) return strcasecmp(name, loc) == 0;
    return strncasecmp(name, loc, n) == 0;
}
int rx_ms_level_begin(const char* name) {
    int was = g_depth;
    /* a database / package name matches exactly, a subscene ("<level>Base", "<level>FreeRide" ...) or a track asset by its prefix */
    if (is_level(name, 0)) g_depth++;
    return was;
}
int rx_ms_level_force(void) { int was = g_depth; if (g_scale != 1.0f) g_depth++; return was; }
void rx_ms_level_end(int previous) { g_depth = previous; }

/* ---- scene entity matrices ---- */

void rx_ms_scene_class(uint32_t id) { g_class = id; }

static int volume_class(uint32_t id) {
    switch (id) {
    case 0x1028: case 0x1071:   /* TriggerRSData, TutorialTriggerRSData: a box / sphere of the axes' size */
    case 0x1043:                /* WaypointGateRSData */
    case 0x1042: case 0x107b:   /* SectionRaceTriggerRSData, TimedSectionTriggerRSData */
    case 0x1017:                /* StartEntitySnakeTagRSData (its area) */
        return 1;
    }
    return 0;
}

void rx_ms_scene_matrix(float m[16]) {
    const float k = rx_ms_load();
    if (k == 1.0f) return;
    m[12] *= k; m[13] *= k; m[14] *= k;
    if (volume_class(g_class)) for (int i = 0; i < 12; i++) m[i] *= k;
}

/* ---- collision geometry (build_collis.c layouts) ---- */

static void xyzz(rx_addr p, float k) { rx_ms_v4(p, 0, k); }

void rx_ms_collision_geometry(rx_addr g, float k) {
    if (k == 1.0f || !g) return;
    switch (U32(g, 4)) {
    case 0: {    /* triangles: +0xc 3 n vertices (x, y, z, z), +0x10 n, +0x14 the radius */
        uint32_t n = U32(g, 0x10) * 3;
        for (uint32_t i = 0; i < n; i++) xyzz(U32(g, 0xc) + 16 * i, k);
        rx_ms_f(g, 0x14, k);
        break;
    }
    case 2: {    /* box list: +0xc n boxes of two vectors, +0x10 n, +0x14 the radius */
        uint32_t n = U32(g, 0x10) * 2;
        for (uint32_t i = 0; i < n; i++) xyzz(U32(g, 0xc) + 16 * i, k);
        rx_ms_f(g, 0x14, k);
        break;
    }
    case 11:     /* oriented box: +0x10 the axis vector, +0x30 the radius splat, +0x50 the half extents */
        rx_ms_v4(g, 0x10, k); rx_ms_v4(g, 0x30, k); rx_ms_v4(g, 0x50, k);
        break;
    case 15: {   /* composite: the children, each matrix's translation, the translations */
        uint32_t n = (U32(g, 0x4c) - U32(g, 0x48)) >> 2;
        for (uint32_t i = 0; i < n; i++) {
            rx_ms_collision_geometry(U32(U32(g, 0x48), 4 * i), k);
            rx_ms_v3(U32(g, 0x60) + 0x40 * i, 0x30, k);
            xyzz(U32(g, 0x90) + 0x10 * i, k);
        }
        break;
    }
    case 16:     /* sphere: +0xc the radius */
        rx_ms_f(g, 0xc, k);
        break;
    case 17:     /* cylinder: +0x10 / +0x20 / +0x30 the class vectors, +0x44 radius, +0x48 half height */
        rx_ms_v4(g, 0x10, k); rx_ms_v4(g, 0x20, k); rx_ms_v4(g, 0x30, k);
        rx_ms_f(g, 0x44, k); rx_ms_f(g, 0x48, k);
        break;
    case 22: {   /* triangle groups: +0xc n centres, +0x10 the groups, +0x14 n */
        uint32_t n = U32(g, 0x14);
        for (uint32_t i = 0; i < n; i++) {
            xyzz(U32(g, 0xc) + 16 * i, k);
            rx_ms_collision_geometry(U32(U32(g, 0x10), 4 * i), k);
        }
        break;
    }
    default: break;
    }
}
