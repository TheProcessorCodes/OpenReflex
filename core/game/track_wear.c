/* track_wear.c -- see track_wear.h. Port addition (TRACK WEAR: erosion strength, keep terrain), not original game logic. */
#include "track_wear.h"

uint32_t rx_track_keep_terrain_value;   /* restored to 0 with the core's statics at destroy */
float rx_track_erosion_value = 1.0f;    /* restored to 1 with the core's statics at destroy */
void rx_track_keep_terrain_set(int on) { rx_track_keep_terrain_value = on ? 1u : 0u; }
void rx_track_erosion_set(float scale) { rx_track_erosion_value = scale; }
