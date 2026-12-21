/* ai_bikes.c -- PORT ADDITION (not original game code): AI BIKES (ai_bikes.h). */
#include "ai_bikes.h"
#include <string.h>

static int32_t  g_pairs[RX_AI_BIKES_RIDERS][RX_AI_BIKES_PER][2];
static uint32_t g_rider[RX_AI_BIKES_RIDERS];   /* the AIRiderId that took the row */
static int32_t  g_rows, g_taken;

void rx_ai_bikes_set(const int32_t* pairs, int32_t rows, int32_t per) {
    g_rows = 0; g_taken = 0;
    if (!pairs || rows <= 0 || per <= 0) return;
    if (rows > RX_AI_BIKES_RIDERS) rows = RX_AI_BIKES_RIDERS;
    memset(g_pairs, 0xff, sizeof g_pairs);   /* every type -1 */
    for (int32_t r = 0; r < rows; r++)
        for (int32_t k = 0; k < per && k < RX_AI_BIKES_PER; k++) {
            g_pairs[r][k][0] = pairs[(r * per + k) * 2];
            g_pairs[r][k][1] = pairs[(r * per + k) * 2 + 1];
        }
    g_rows = rows;
}

int32_t rx_ai_bikes_wish(uint32_t rider, uint32_t type) {
    if (g_rows <= 0) return -1;
    int32_t row = 0;
    while (row < g_taken && g_rider[row] != rider) row++;
    if (row == g_taken) {
        if (g_taken >= g_rows) return -1;
        g_rider[g_taken++] = rider;
    }
    for (int32_t k = 0; k < RX_AI_BIKES_PER && g_pairs[row][k][0] >= 0; k++)
        if ((uint32_t)g_pairs[row][k][0] == type) return g_pairs[row][k][1];
    return -1;
}
