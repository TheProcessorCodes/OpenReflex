/* The running race's course, read only: the track's centre line and a waypoint race's gates (the HUD's MINIMAP).
 * Included by rx_session.c. */

/* The course's centre line (the HUD's MINIMAP, Scripts/OpenReflex/RxCourse.cs): from the local driver's track section and node
 * (D+0x14 / D+0x18, as 00512690 reads them) along the nodes' next links (+0x64), a section's end continuing at the first node of its
 * first next section ((sec+8)[0], as 00512690 does). The walk reaches the lap's loop (a start chute first, on some tracks); the first
 * node met twice closes it. The loop is returned (x, y, z of each node's centre +0), rotated to start at the finish node (track
 * +0x9c) when the loop holds it, closed = 1; a chain that ends without a loop is returned as walked (closed = 0). The lap length
 * (track +0x1dc) in *lap. Read only. Returns the points written, 0 outside a race, -1 invalid. */
int rx_session_course(struct rx_session* s, float* out, uint32_t max, int32_t* closed, float* lap) {
    if (closed) *closed = 0; if (lap) *lap = 0;
    if (!session_ok(s) || !out || max == 0) return -1;
    const rx_addr p = local_player(); if (!p) return 0;
    const rx_addr d = race_driver_for(p, 0); if (!d) return 0;
    const rx_addr track = U32(d, 0x10);
    if (lap && track) *lap = F32(track, 0x1dc);
    enum { CAP = 8192 };
    static rx_addr nodes[CAP];
    rx_addr sec = U32(d, 0x14), node = U32(d, 0x18);
    uint32_t n = 0, loop_at = CAP;
    while (node && n < CAP) {
        for (uint32_t k = 0; k < n; k++) if (nodes[k] == node) { loop_at = k; break; }
        if (loop_at != CAP) break;
        nodes[n++] = node;
        rx_addr next = U32(node, 0x64);
        if (!next) {
            if (!sec || !U32(sec, 8)) break;
            sec = U32(U32(sec, 8), 0); if (!sec) break;
            next = U32(sec, 0);
        }
        node = next;
    }
    uint32_t from = 0, count = n, rot = 0;
    if (loop_at != CAP) {
        from = loop_at; count = n - loop_at; if (closed) *closed = 1;
        const rx_addr finish = track ? U32(track, 0x9c) : 0;
        for (uint32_t k = 0; k < count; k++) if (nodes[from + k] == finish) { rot = k; break; }
    }
    uint32_t w = 0;
    for (uint32_t k = 0; k < count && w < max; k++, w++) {
        const rx_addr nd = nodes[from + (rot + k) % count];
        out[3 * w] = F32(nd, 0); out[3 * w + 1] = F32(nd, 4); out[3 * w + 2] = F32(nd, 8);
    }
    return (int)w;
}

/* A waypoint race's gates in their order (the Waypoint activity's sorted gate list A+0xff078, count A+0xff074): each gate's world
 * position (the MXTrigger's translation copy +0x220); *laps
 * the race's laps (A+0xff090; more than 1: the gates loop). Read only. Returns the gates written, 0 when the local driver is not a
 * waypoint racer, -1 invalid. */
int rx_session_course_gates(struct rx_session* s, float* out, uint32_t max, int32_t* laps) {
    if (laps) *laps = 0;
    if (!session_ok(s) || !out) return -1;
    const rx_addr p = local_player(); if (!p) return 0;
    rx_addr a = 0; const rx_addr d = race_driver_for(p, &a);
    if (!a || !waypoint_driver_layout(d)) return 0;
    const int32_t n = I32(a, 0xff074); const rx_addr list = U32(a, 0xff078);
    if (n <= 0 || !list) return 0;
    if (laps) *laps = I32(a, 0xff090);
    uint32_t w = 0;
    for (int32_t i = 0; i < n && w < max; i++) {
        const rx_addr g = U32(list, 4u * (uint32_t)i); if (!g) continue;
        /* a gate is an MXTrigger (WaypointGateRSData 0x1043, build_scene_trigger.c): MXTrigger::vf16 00409b70 keeps its matrix at +0x30
         * and a copy of the translation row at +0x220 (the +0x240 block is the inverse) */
        out[3 * w] = F32(g, 0x220); out[3 * w + 1] = F32(g, 0x224); out[3 * w + 2] = F32(g, 0x228); w++;
    }
    return (int)w;
}
