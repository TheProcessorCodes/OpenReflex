/* phys_studio.h -- PHYSICS STUDIO (port addition, not original code; core/plan/PHYSICS_STUDIO.md): player-made changes to the
 * vehicle parameter files and the terrain grip table, after Open Unleashed's Physics Studio.
 *
 * What it changes, and where:
 *   - the registered vehicle parameters (the 108 / 103 / 98 records of 004392f0 / 00489cb0 / 004c9d40 / 004af510): written into the
 *     simulation's parameter block P = S + 0x2f10 right after the parameter file is read (0043a3f0 / 0048b5d0 / 004cb360 / 004b0b30 /
 *     0044f690), so the masses (0043b750 / 0048c750) and the garage tuning (0045f270 -> vf35) are computed from them as the original
 *     computes them from the file's values. Only the local players' vehicles (a spec with a controller: 00543020 >= 0) get them,
 *     unless the config says all_vehicles (the computer riders too).
 *   - the terrain grip table of 00461680 (layer 0: grip per material) for the local vehicles, or for every vehicle when the config
 *     says so (grip_global); the drag factors of 00461760 (layer 1) for everyone (that function has no vehicle).
 * Nothing is active until a session sets a config (rx_session_phys_set): with none, every site below is one test of a static that
 * is 0 and the game runs exactly as without this file. */
#pragma once
#include "rx_game.h"
#include <stdint.h>

struct fmt_install;

enum {
    RX_PS_MX125, RX_PS_MX250, RX_PS_MX250F, RX_PS_MX450F, RX_PS_ATV, RX_PS_UTV, RX_PS_BUGGY, RX_PS_TRUCK2WD, RX_PS_TRUCK2WDLITE,
    RX_PS_CLASSES
};
#define RX_PS_MAX_PARAMS 108
#define RX_PS_MAX_COMPS  22      /* a curve: 10 y, 10 x, the two end slopes */
#define RX_PS_GRIP 6             /* 00461680's materials: 0, 1, 2 (and every other code), 3, 4, 5 */
#define RX_PS_DRAG 4             /* 00461760's materials: 0, 2, 3, every other code */

/* the hooks (each returns at once while no config is set) */
extern int g_rx_ps_armed;        /* a config is set, or live tuning was asked for: the factory tracks the local vehicles */
extern int g_rx_ps_grip_on;      /* a grip or drag value is overridden */
void  rx_ps_params_loaded(rx_addr P, int cls);              /* after a parameter file's apply, P = S + 0x2f10 */
/* PORT ADDITION (LEADERBOARDS C.1): the class (RX_PS_*) whose parameter file filled the simulation S's block S + 0x2f10, armed or
 * not (the class is recorded at every params_loaded); -1 unknown */
int   rx_ps_class_of_sim(rx_addr S);
void  rx_ps_vehicle_begin(rx_addr spec);                    /* VehicleFactory_CreateVehicle 00542b90 entry */
void  rx_ps_vehicle_end(rx_addr spec);                      /* its end (spec +0xc4 = the vehicle) */
float rx_ps_grip(uint32_t material, rx_addr vehicle, float k);   /* 00461680's material value k */
float rx_ps_drag(uint32_t material, float k);                    /* 00461760's factor k */
/* CRASHES (port addition, issue 157): the WreckChecker's thresholds (006373e0: the table 0x009c4c00 / 0x009c4c60) and the wreck
 * recovery ("reflex save") window, as factors of the original's. A sensitivity s divides a group's thresholds (2 = a crash at half
 * the load / angle); the reflex factor multiplies the recovery window (0 = the rider falls at once, no arrows). 1 is the original.
 * For the local players' riders, or every rider with all_vehicles; never in the MotoSkills tutorials (the wreck avoidance lesson
 * needs the original's). */
enum { RX_PS_WRECK_IMPACT, RX_PS_WRECK_PITCH, RX_PS_WRECK_ROLL, RX_PS_WRECK_YAW, RX_PS_WRECK_REFLEX, RX_PS_WRECK_SAVE, RX_PS_WRECK };
extern int g_rx_ps_wreck_on;     /* a crash value is not 1: the checker asks rx_ps_wreck */
extern int g_rx_ps_tutorial;     /* the session runs the tutorials (api/tutorial_session.inc) */
float rx_ps_wreck(int which, rx_addr vehicle);              /* the factor for this vehicle's rider (1: the original; a sensitivity of 0: never) */
/* REFLEX SAVE (crash value `save`, 1 = on, 0 = off; port addition, issue 157): with it off a wreck the rider could have saved with the
 * reflex stick (a weight above the checker's "negligible") does not start at all: no arrows, no fall, the rider rides on. A wreck past
 * the outer limit (no save in the original either) still throws the rider. The same riders as every crash value. */
int   rx_reflex_save_off(rx_addr vehicle);                  /* 1: this vehicle's rider has the reflex save off */
/* a crash value was set in this session (now or earlier; a revert included): its laps carry RX_LAP_MOD_CRASHES and are never kept */
int   rx_ps_crashes_changed(void);
extern int g_rx_ps_wreck_tainted;                           /* (rx_session_create clears it) */
int   rx_ps_records_off(void);
void  rx_ps_guard(void);                                   /* before each frame: a local vehicle the config made diverge gets the file's values back */                              /* a config with changes is set: no offline records / highlights */

/* ALIVE CLASSES (port addition, core/plan/ALIVE_BIKES.md): a motorcycle parameter file of another game (MX vs ATV Alive's mx50_vehicle /
 * mx650f_vehicle, the same schema as the four mx*_vehicle files) written over a vehicle's own class file right after it is read (the
 * same place and the same record layout as the original's reader 0043a560 fills: the file's registered names, case-insensitive; a
 * name the file lacks keeps the class file's value; names the original does not register are ignored), for the LOCAL players' vehicles
 * of one VehicleModelId. The vehicle then reports its own physics class (rx_ps_class_of_sim: RX_VP_MX50 / RX_VP_MX650F). Nothing is
 * active until a session sets one (rx_session_vehicle_physics). OPEN REFLEX tunes the 50cc and the ATV 1000 as they are read (phys_studio.c
 * k_vp_tune: the Reflex class file's air records, more torque, the 50cc's taller final drive; ALIVE_BIKES.md "Tune"). */
/* UNTAMED CLASSES (port addition, core/plan/UNTAMED_VEHICLES.md): the same call takes machine files: a file of Reflex's truck2WD_vehicle /
 * buggy_vehicle schema (the Buggy / TrophyTruck table 004af510, 98 records) that the importer makes for an MX vs ATV Untamed trophy truck /
 * buggy, written over a local player's Pro 2 truck (the class file truck2WD_vehicle, not the Pro Lite's) / Super Buggy (buggy_vehicle) of
 * that VehicleModelId. Read as it is: no tune. The chassis collision proxy and the model hierarchy stay the Reflex slot's. */
enum { RX_VP_MX50 = RX_PS_CLASSES, RX_VP_MX650F, RX_VP_ATV1000,   /* 9, 10 motorcycles (the mx table); 11 an ATV (the atv table) */
       RX_VP_UX_TROPHY, RX_VP_UX_BUGGY,                           /* 12 root type "truck2WD" over RX_PS_TRUCK2WD; 13 "buggy" over RX_PS_BUGGY */
       RX_VP_CLASS_END };
#define RX_VP_MAX 8
int   rx_vp_set(int32_t vehicle_model, int32_t cls, const uint8_t* bxml, uint32_t size, char* report, uint32_t cap);   /* records read, < 0 refused */
void  rx_vp_clear(void);
int   rx_vp_set_nodes(int32_t vehicle_model, const char* text);   /* the bike's own hierarchy rest locals (after rx_vp_set); nodes read, < 0 none */
extern int g_rx_vp_on;   /* an Alive class is set: the factory tracks the vehicles being made */

/* the session side (api/phys_studio_session.inc) */
int   rx_ps_catalog_build(struct fmt_install* in);          /* 0 ok; reads the nine parameter files with the format library */
int   rx_ps_catalog_text(char* out, uint32_t cap, uint32_t* required);
uint32_t rx_ps_param_set_hash(void);
int   rx_ps_set_text(const char* text, char* report, uint32_t cap);   /* replaces the config; values applied, or < 0 */
int   rx_ps_get_text(char* out, uint32_t cap, uint32_t* required);
int   rx_ps_live_text(char* out, uint32_t cap, uint32_t* required);   /* the local vehicles' parameter values now */
void  rx_ps_arm(int on);
int   rx_ps_active(void);                                  /* 1: a config with changes; | 2: the guard restored a vehicle */
int   rx_ps_apply_live(void);                               /* the running local vehicles (MX / ATV): vehicles updated */
void  rx_ps_reset(void);
