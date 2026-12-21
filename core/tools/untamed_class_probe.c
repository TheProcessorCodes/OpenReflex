/* untamed_class_probe.c -- UNTAMED CLASSES (core/plan/UNTAMED_VEHICLES.md "Physics"): a local Pro 2 truck / Super Buggy with and without a
 * generated machine parameter file (rx_session_vehicle_physics, classes 12 ux_trophy / 13 ux_buggy), standing and driven on a Powercross
 * track. Uses rx_api.h only, so it links against the built core as it ships (core/tools/untamed_class_probe.sh).
 *
 * usage: untamed_class_probe <game files> truck|buggy <racing frames>
 * env:   UX_PHYS=<file>          the generated parameter file (none: the stock machine)
 *        UX_RADIUS=<front>,<rear> the tyre radii (ft) of that file, for the ground line of the stance (default: the stock machine's)
 *        UX_EVENT=<type>,<type id>,<location>,<location id>   (default Powercross,16,PX_Laguna,58)
 *        UX_REST=<frames>        racing frames with no input before the drive (default 240)
 *        UX_SWEEP=0              no steering sweep (default: 2 s straight at full throttle, then 3 s of full left / right steer, 0.75 s each)
 *        UX_RIDERS=<n>            the field size (default 1: the local machine alone)
 *        UX_EROSION=<scale>      rx_session_set_erosion (0: no deformation; default the original 1)
 *        UX_TRACE=1              one line every frame instead of every 30; 2: also a "P" line for every frame before the race (spawn, settling)
 * The local machine: the pro rider's Pro 2 (PlayerVehicle 125, VehicleModelId 64) / Super Buggy (123, 47).
 *
 * Output:
 *   "class <n>"                  rx_session_local_phys_class at the first racing frame (7 / 6 stock, 12 / 13 with a file)
 *   "STANCE ..."                 at the end of the rest: the four wheel bodies in the chassis body's frame (x right, y up, z forward, from the
 *                                chassis body = its centre of mass), track / wheelbase, the chassis' pitch and roll (degrees, against the
 *                                world's up: the start straight is not exactly level, so compare with the stock run), the centre of mass's
 *                                height over the ground line under the wheels, and how much the chassis still moved in the last second
 *   "F <frame> ..."              every 30 racing frames: speed (ft/s), gear, rpm, up (the chassis' up vector's y), the wheels' y in the frame
 *   "SWEEP ..."                  the steering sweep: peak yaw rate (deg/s), peak roll (deg), speed
 *   "DRIVE ..."                  the drive along the course's centre line (a pursuit autopilot: steer at a point 60 ft ahead, lift when the
 *                                heading is more than 0.35 rad off): top speed, the gears seen and the shifts, the lowest up, the wheels'
 *                                travel in the frame (min / max y: bump and droop used), the frames all four wheels hung at full droop
 *                                (in the air) and the longest such run, course length covered, not-finite frames
 * Exit 0: ran and every value stayed finite. Development tool only. */
#include "rx_api.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct { float x, y, z; } v3;
static v3 sub(v3 a, v3 b) { return (v3){a.x - b.x, a.y - b.y, a.z - b.z}; }
/* v rotated by the quaternion q (x, y, z, w); inv: by its inverse */
static v3 rot(const float* q, v3 v, int inv) {
    const float x = inv ? -q[0] : q[0], y = inv ? -q[1] : q[1], z = inv ? -q[2] : q[2], w = q[3];
    const float tx = 2 * (y * v.z - z * v.y), ty = 2 * (z * v.x - x * v.z), tz = 2 * (x * v.y - y * v.x);
    return (v3){v.x + w * tx + (y * tz - z * ty), v.y + w * ty + (z * tx - x * tz), v.z + w * tz + (x * ty - y * tx)};
}
static void cell(rx_profile_cell* c, const char* t, const char* col, int v) {
    memset(c, 0, sizeof *c); snprintf(c->table, sizeof c->table, "%s", t); snprintf(c->column, sizeof c->column, "%s", col); c->value = v;
}
static int env_int(const char* n, int d) { const char* v = getenv(n); return v && *v ? atoi(v) : d; }

/* a field (UX_RIDERS > 1): the other vehicles' centres, and the nearest gap between one of our wheel centres and one of theirs */
static void neighbours(struct rx_session* s, int riders, int frame, const v3* p)
{
    for (int slot = 0; slot < riders; slot++) {
        rx_vehicle_info o; memset(&o, 0, sizeof o);
        if (rx_session_vehicle_info(s, slot, &o) || o.bodies < 5) continue;
        if (fabsf(o.render_position[0] - p[0].x) < 1e-4f && fabsf(o.render_position[2] - p[0].z) < 1e-4f) continue;
        float gap = 1e9f;
        for (int a = 1; a < 5; a++) for (int b2 = 1; b2 < 5; b2++) {
            const float dx = o.render_position[4 * b2] - p[a].x, dz = o.render_position[4 * b2 + 2] - p[a].z, d = sqrtf(dx * dx + dz * dz);
            if (d < gap) gap = d;
        }
        printf("NEIGHBOUR frame %d: slot %d type %d at x %.1f z %.1f (%.1f ft away), nearest wheel centres %.2f ft apart, speed %.2f\n", frame, slot, (int)o.type,
               o.render_position[0], o.render_position[2], sqrtf((o.render_position[0] - p[0].x) * (o.render_position[0] - p[0].x) + (o.render_position[2] - p[0].z) * (o.render_position[2] - p[0].z)), gap, o.speed);
    }
}

int main(int argc, char** argv) {
    if (argc < 4) { fprintf(stderr, "usage: %s <game files> truck|buggy <racing frames>\n", argv[0]); return 2; }
    setvbuf(stdout, NULL, _IONBF, 0);
    const int buggy = strcmp(argv[2], "buggy") == 0, frames = atoi(argv[3]);
    const int model = buggy ? 47 : 64, vehicle = buggy ? 123 : 125, vclass = buggy ? 19 : 27, own = buggy ? 13 : 12;
    float radius[2] = {buggy ? 1.4f : 1.46f, buggy ? 1.4f : 1.46f};
    if (getenv("UX_RADIUS")) sscanf(getenv("UX_RADIUS"), "%f,%f", &radius[0], &radius[1]);
    rx_session* s = rx_session_create(argv[1]);
    if (!s) { fprintf(stderr, "create: %s\n", rx_session_last_error(NULL)); return 1; }
    if (getenv("UX_EROSION")) rx_session_set_erosion(s, (float)atof(getenv("UX_EROSION")));   /* 0: the track never deforms */
    rx_profile_cell c[5];
    cell(&c[0], "PlayerRider", "LastEquippedVehicle", vehicle); cell(&c[1], "PlayerRider", "LastRiderId", 33);
    cell(&c[2], "PlayerRider", "LastRiderGearSetId", 24);
    cell(&c[3], "PlayerVehicle", "PlayerVehicleId", 0); cell(&c[4], "PlayerVehicle", "VehicleModelId", model);
    if (rx_session_profile_import(s, c, 5)) { fprintf(stderr, "profile: %s\n", rx_session_last_error(s)); return 1; }
    if (getenv("UX_PHYS")) {
        FILE* f = fopen(getenv("UX_PHYS"), "rb"); if (!f) { fprintf(stderr, "no file %s\n", getenv("UX_PHYS")); return 2; }
        static uint8_t b[1 << 20]; const size_t n = fread(b, 1, sizeof b, f); fclose(f);
        char rep[256];
        const int r = rx_session_vehicle_physics(s, model, own, b, (uint32_t)n, rep, sizeof rep);
        printf("vehicle physics: %d (%s)%s%s\n", r, rep, r < 0 ? ": " : "", r < 0 ? rx_session_last_error(s) : "");
        if (r < 0) return 1;
    }
    rx_event_spec e; rx_session_event_default(&e);
    e.riders = env_int("UX_RIDERS", 1); e.vehicle_class = vclass;
    snprintf(e.event_type, sizeof e.event_type, "Powercross"); e.event_type_id = 16;
    snprintf(e.location, sizeof e.location, "PX_Laguna"); e.location_id = 58;
    if (getenv("UX_EVENT")) {
        char buf[256]; snprintf(buf, sizeof buf, "%s", getenv("UX_EVENT"));
        char* f[4] = {0}; int k = 0; for (char* t = strtok(buf, ","); t && k < 4; t = strtok(NULL, ",")) f[k++] = t;
        if (k != 4) return 2;
        snprintf(e.event_type, sizeof e.event_type, "%s", f[0]); e.event_type_id = atoi(f[1]);
        snprintf(e.location, sizeof e.location, "%s", f[2]); e.location_id = atoi(f[3]);
    }
    if (rx_session_event_load(s, &e)) { fprintf(stderr, "load: %s\n", rx_session_last_error(s)); return 1; }

    const int rest = env_int("UX_REST", 240), sweep_on = env_int("UX_SWEEP", 1), trace = env_int("UX_TRACE", 0);
    const int sweep0 = rest, sweep1 = sweep_on ? rest + 120 : rest, sweep2 = sweep_on ? sweep1 + 180 : rest;   /* straight, then the slalom */
    static float course[3 * 4096]; int ncourse = 0, closed = 0; float lap = 0;
    int racing = 0, bad = 0, cls = -2, steer_sign = 0;
    float top = 0, min_up = 1, wy_min[4], wy_max[4], rest_lo = 1e9f, rest_hi = -1e9f, covered = 0;
    float sweep_yaw = 0, sweep_roll = 0, sweep_speed = 0, yaw_resp = 0, prev_heading = 0;
    int gears = 0, shifts = 0, last_gear = -99, air = 0, air_run = 0, air_longest = 0, cursor = 0, shown_model = 0;
    v3 prev = {0, 0, 0};
    for (int k = 0; k < 4; k++) { wy_min[k] = 1e9f; wy_max[k] = -1e9f; }
    for (int i = 0; i < frames + 100000 && racing < frames; i++) {
        rx_pad pad[4]; memset(pad, 0, sizeof pad);
        rx_vehicle_info v; memset(&v, 0, sizeof v);
        const int have = (racing || trace >= 2) && rx_session_vehicle_info(s, -1, &v) == 0 && v.bodies >= 5;
        v3 p[5], w[4], fwd = {0, 0, 1}, up = {0, 1, 0};
        const float* q = v.render_orientation;
        float heading = 0, pitch = 0, roll = 0;
        if (have) {
            for (int k = 0; k < 5; k++) p[k] = (v3){v.render_position[4 * k], v.render_position[4 * k + 1], v.render_position[4 * k + 2]};
            for (int k = 0; k < 4; k++) w[k] = rot(q, sub(p[k + 1], p[0]), 1);
            fwd = rot(q, (v3){0, 0, 1}, 0); up = rot(q, (v3){0, 1, 0}, 0);
            const v3 right = rot(q, (v3){1, 0, 0}, 0);
            heading = atan2f(fwd.x, fwd.z); pitch = asinf(fwd.y) * 57.29578f; roll = asinf(-right.y) * 57.29578f;
            for (int k = 0; k < 5; k++) if (!isfinite(p[k].x) || !isfinite(p[k].y) || !isfinite(p[k].z) || fabsf(p[k].x) > 1e6f || fabsf(p[k].y) > 1e6f) bad++;
            if (!isfinite(v.speed) || !isfinite(v.rpm)) bad++;
        }
        /* ---- the input of this frame ---- */
        if (have && racing >= sweep0 && racing < sweep1) pad[0].right_trigger = 255;
        else if (have && racing >= sweep1 && racing < sweep2) {
            pad[0].right_trigger = 160;
            pad[0].lx = (short)((((racing - sweep1) / 45) & 1) ? -32000 : 32000);
        } else if (have && racing >= sweep2) {
            if (!ncourse) {
                ncourse = rx_session_course(s, course, 4096, &closed, &lap);
                printf("course: %d points, closed %d, lap %.0f ft; steer sign %d\n", ncourse, closed, lap, steer_sign >= 0 ? 1 : -1);
                if (ncourse < 2) ncourse = -1;
            }
            pad[0].right_trigger = 255;
            if (ncourse > 1) {
                /* the nearest course point from the cursor on (a window, so a crossing section is not taken), then the point 60 ft ahead */
                int best = cursor; float bd = 1e30f;
                for (int k = 0; k < 40; k++) {
                    int j = cursor + k; if (j >= ncourse) { if (!closed) break; j -= ncourse; }
                    const float dx = course[3 * j] - p[0].x, dz = course[3 * j + 2] - p[0].z, d = dx * dx + dz * dz;
                    if (d < bd) { bd = d; best = j; }
                }
                cursor = best;
                int j = best; float ahead = 0;
                while (ahead < 60.0f) {
                    int n = j + 1; if (n >= ncourse) { if (!closed) break; n = 0; }
                    const float dx = course[3 * n] - course[3 * j], dz = course[3 * n + 2] - course[3 * j + 2];
                    ahead += sqrtf(dx * dx + dz * dz); j = n;
                    if (j == best) break;
                }
                const float want = atan2f(course[3 * j] - p[0].x, course[3 * j + 2] - p[0].z);
                float err = want - heading; while (err > 3.14159265f) err -= 6.2831853f; while (err < -3.14159265f) err += 6.2831853f;
                float st = err * 2.5f; if (st > 1) st = 1; if (st < -1) st = -1;
                pad[0].lx = (short)(32000 * st * (steer_sign >= 0 ? 1 : -1));
                if (fabsf(err) > 0.35f && v.speed > 45.0f) { pad[0].right_trigger = 0; if (v.speed > 70.0f) pad[0].left_trigger = 200; }
                else if (fabsf(err) > 0.2f && v.speed > 80.0f) pad[0].right_trigger = 0;
            }
        }
        if (rx_session_set_input(s, NULL, pad, 1) || rx_session_advance_dt(s, 1.f / 60)) { fprintf(stderr, "advance: %s\n", rx_session_last_error(s)); return 1; }
        if (!racing && have)   /* UX_TRACE=2: the frames before the race too (spawn, settling, countdown) */
            printf("P %d state %d speed %.2f y %.3f pitch %.2f roll %.2f wheels y %.3f %.3f %.3f %.3f\n", i, (int)rx_session_get_state(s), v.speed, p[0].y, pitch, roll,
                   w[0].y, w[1].y, w[2].y, w[3].y);
        if (!racing && have && i % 120 == 0 && e.riders > 1) neighbours(s, e.riders, -i, p);
        if (rx_session_get_state(s) != RX_SESSION_RACING) { if (rx_session_get_state(s) == RX_SESSION_ERROR) { fprintf(stderr, "error: %s\n", rx_session_last_error(s)); return 1; } if (racing) break; continue; }
        if (!racing) { cls = rx_session_local_phys_class(s); printf("class %d\n", cls); }
        racing++;
        if (!have) { prev_heading = heading; continue; }
        if (!shown_model) {
            rx_appearance a; shown_model = 1;
            if (rx_session_appearance(s, 0, &a) == 0) printf("local vehicle: VehicleModelId %d, factory type %d, %d bodies\n", (int)a.vehicle_model_id, (int)v.type, (int)v.bodies);
        }
        float dh = heading - prev_heading; while (dh > 3.14159265f) dh -= 6.2831853f; while (dh < -3.14159265f) dh += 6.2831853f;
        const float yaw_rate = dh * 60.0f * 57.29578f;
        prev_heading = heading;
        if (racing > rest - 60 && racing <= rest) { if (p[0].y < rest_lo) rest_lo = p[0].y; if (p[0].y > rest_hi) rest_hi = p[0].y; }
        if (racing == rest / 2 || racing == rest) {
            const float ground_f = 0.5f * (p[1].y + p[2].y) - radius[0], ground_r = 0.5f * (p[3].y + p[4].y) - radius[1];
            /* the ground line under the centre of mass, between the axles (by the wheels' z in the frame) */
            const float zf = 0.5f * (w[0].z + w[1].z), zr = 0.5f * (w[2].z + w[3].z), t = zf != zr ? (0 - zr) / (zf - zr) : 0.5f;
            const float ground = ground_r + (ground_f - ground_r) * t;
            printf("STANCE frame %d: wheels in the chassis frame FL (%.3f %.3f %.3f) FR (%.3f %.3f %.3f) RL (%.3f %.3f %.3f) RR (%.3f %.3f %.3f)\n", racing,
                   w[0].x, w[0].y, w[0].z, w[1].x, w[1].y, w[1].z, w[2].x, w[2].y, w[2].z, w[3].x, w[3].y, w[3].z);
            printf("STANCE frame %d: track F %.3f R %.3f, wheelbase %.3f, pitch %.2f deg, roll %.2f deg, wheel centres over the ground F %.3f R %.3f (their radii), "
                   "centre of mass %.3f ft over the ground line, ground slope %.2f deg, chassis y moved %.4f ft in the last second, speed %.2f, at x %.1f z %.1f\n", racing,
                   w[1].x - w[0].x, w[3].x - w[2].x, zf - zr, pitch, roll, radius[0], radius[1], p[0].y - ground,
                   atanf((ground_f - ground_r) / (zf - zr)) * 57.29578f, rest_hi - rest_lo, v.speed, p[0].x, p[0].z);
            neighbours(s, e.riders, racing, p);
        }
        if (racing > rest) {
            if (v.speed > top) top = v.speed;
            if (up.y < min_up) min_up = up.y;
            if (v.gear != last_gear) { if (last_gear != -99) shifts++; last_gear = v.gear; }
            if (v.gear >= 0 && v.gear < 31) gears |= 1 << v.gear;
            int droop = 0;
            for (int k = 0; k < 4; k++) { if (w[k].y < wy_min[k]) wy_min[k] = w[k].y; if (w[k].y > wy_max[k]) wy_max[k] = w[k].y; if (w[k].y < wy_min[k] + 0.04f) droop++; }
            if (droop == 4 && racing > rest + 60) { air++; air_run++; if (air_run > air_longest) air_longest = air_run; } else air_run = 0;
            covered += sqrtf((p[0].x - prev.x) * (p[0].x - prev.x) + (p[0].z - prev.z) * (p[0].z - prev.z));
        }
        prev = p[0];
        if (racing > sweep1 && racing <= sweep2) {
            if (fabsf(yaw_rate) > sweep_yaw) sweep_yaw = fabsf(yaw_rate);
            if (fabsf(roll) > sweep_roll) sweep_roll = fabsf(roll);
            if (racing - sweep1 > 10 && racing - sweep1 <= 45) yaw_resp += yaw_rate;   /* the first stroke is lx > 0: which way it turns */
            sweep_speed = v.speed;
            if (racing == sweep2) {
                steer_sign = yaw_resp >= 0 ? 1 : -1;
                printf("SWEEP: peak yaw rate %.1f deg/s, peak roll %.1f deg, speed at its end %.1f ft/s, lx > 0 turns %s\n", sweep_yaw, sweep_roll, sweep_speed,
                       yaw_resp >= 0 ? "towards +x (right)" : "towards -x");
            }
        }
        if (trace || racing % 30 == 0)
            printf("F %d speed %.3f gear %d rpm %.0f up %.3f pitch %.2f roll %.2f yaw/s %.0f y %.4f wheels y %.3f %.3f %.3f %.3f%s\n", racing, v.speed, (int)v.gear, v.rpm,
                   up.y, pitch, roll, yaw_rate, p[0].y, w[0].y, w[1].y, w[2].y, w[3].y, racing <= rest ? " rest" : racing <= sweep1 ? " straight" : racing <= sweep2 ? " sweep" : "");
    }
    char g[64] = ""; for (int k = 0; k < 31; k++) if (gears >> k & 1) snprintf(g + strlen(g), sizeof g - strlen(g), "%d ", k);
    printf("DRIVE: class %d, %d racing frames, top speed %.1f ft/s (%.1f mph), gears seen %s(%d shifts), lowest up %.3f, covered %.0f ft\n", cls, racing, top,
           top * 0.6818f, g, shifts, min_up, covered);
    printf("DRIVE: wheel travel in the frame (y min / max) FL %.3f %.3f FR %.3f %.3f RL %.3f %.3f RR %.3f %.3f; all four at full droop %d frames, longest %d; "
           "not finite %d\n", wy_min[0], wy_max[0], wy_min[1], wy_max[1], wy_min[2], wy_max[2], wy_min[3], wy_max[3], air, air_longest, bad);
    rx_session_destroy(s);
    return bad ? 3 : 0;
}
