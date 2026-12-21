/* ai_bikes.h -- PORT ADDITION (not original game code): AI BIKES, the bike a B.R.A.A.P. roster rider lines up on (core/plan/BRAAP.md
 * "BIKE"; issue #55: "the bike selection in the rider area has no impact on what bike they line up on").
 *
 * The original gives every computer rider a vehicle in MXUIManager_AddAIRiderOfClass 0059ebc0 (build_activity_event.c): one of the
 * class's VehicleClassType rows is drawn with the game's generator, and the rider takes HIS OWN AIRiderVehicle of that type. So the
 * bike follows the AIRider row the game drew, and a roster that renames that rider cannot say what he rides.
 *
 * The host hands a table of wishes before the event's riders are made: one row per computer rider, in the order the riders join
 * (the first AIRiderId the event adds takes row 0, the next new one row 1 ...; an AIRiderId added again - the next heat - keeps its
 * row). A row is up to RX_AI_BIKES_PER pairs (VehicleTypeId, AIVehicleId). After the original's draw, the pair of the DRAWN type
 * replaces the rider's own AIVehicle, when the AIRiderVehicle table really has that AIVehicle of that type. Nothing else changes: the
 * type draw and the generator's sequence are the original's (so a mixed class keeps its mix, and the rest of the event is the same),
 * and a row with no pair of the drawn type leaves the game's pick.
 *
 * No table (the core's default, the career, online) is the original bit for bit. The oracle build never asks. */
#ifndef RX_AI_BIKES_H
#define RX_AI_BIKES_H

#include <stdint.h>

#define RX_AI_BIKES_RIDERS 64   /* rows (the same spelling as rx_api.h) */
#define RX_AI_BIKES_PER    8    /* (type, vehicle) pairs of a row */

/* rows * per * 2 ints: (VehicleTypeId, AIVehicleId) pairs, a negative type ends a row. rows 0 (or NULL): no wishes. Forgets who took
 * which row. */
void rx_ai_bikes_set(const int32_t* pairs, int32_t rows, int32_t per);
/* the AIVehicleId the rider's row wishes for the drawn type, -1 none (the rider takes the next free row the first time he is asked) */
int32_t rx_ai_bikes_wish(uint32_t ai_rider_id, uint32_t vehicle_type_id);

#endif
