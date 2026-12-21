// The MODERN HUD's MINIMAP (OPTIONS > CAMERA & HUD > MINIMAP, off by default): a circle at the bottom left with the lap's centre line as
// plain rounded lines around the rider. The rider is the triangle in the middle and always points up: the track turns under it with
// the bike's heading. The map is centred on the line's point nearest the bike (SnapToCourse), so the triangle sits on the line. The other riders of the race (the AI field, the other
// split-screen rider, online riders) are small white dots, the race leader's red (not when the leader is this rider: the triangle stays
// as it is), put on the line the same way (OtherDots); ghosts are not shown.
// The line is the core's lap loop (rx_session_course, fetched once per world by ReflexModernHud: HudCourse), so a track's alternative
// branches are not on it; the start chute is added from the race line at the start (HudCourse.Chute). A Waypoint race has no lap line:
// its line is the course's road as the track browser's map draws it (the level's -wp tdf: TrackPictures.RaceLine; HudCourse.road), with the
// map centred on it like a lap; a track without one (the stock waypoint races, whose maps are the game's own pictures) gets the gates in
// the race's order (rx_session_course_gates) in straight lines from the start, centred on the bike itself (riders do not ride the straight
// lines between the gates). A small amber ring marks the next gate (on the rim, pointing the way, while that gate is further than the map shows).
// Drawn into one HudVector each time the rider moved: every piece is cut against the circle (the HUD has no round mask), the bends get a
// round join.
using UnityEngine;

namespace Reflex.Port.Hud
{
    /// A lap's centre line over the ground for the minimap: count points, x and z each (world feet), thinned to MinStep. gates: a Waypoint
    /// race's gates in their order instead (a route, not where riders ride: the map does not snap to it).
    /// The first `lead` points are a lead-in that joins the loop at its point joinAt (-1: it does not): a lap race's start chute (from the
    /// gate to where it meets the lap; rx_session_course leaves it out), a Waypoint race's way from the start to its first gate. The loop's
    /// points follow (closed: its last point joins its first).
    public sealed class HudCourse
    {
        public const float MinStep = 6f;
        public float[] xz; public int count, lead, joinAt = -1; public bool closed, gates;
        /// A Waypoint race's road (the track map's line, in world feet): pieces x0, z0, x1, z1 each, drawn and snapped to instead of the
        /// gates' straight lines; null: none. Set on the main thread when it has been read (RoadFrom).
        public float[] road;

        /// The track map's line (TrackPictures.RaceLine: pieces in the level file's units) at the world's MAP SCALE, as a road: pieces that
        /// run on from one another merged until they are MinStep long. runs: how many separate runs it is made of (a course's road is one or
        /// a few; some converted open-country courses have only scattered AI hints there, dozens of short runs). null: too little line.
        public static float[] RoadFrom(float[] pieces, float scale, out int runs)
        {
            runs = 0;
            if (pieces == null || pieces.Length < 32) return null;
            var r = new System.Collections.Generic.List<float>(pieces.Length / 2);
            float ex = float.NaN, ez = 0f, kx = 0f, kz = 0f;   // (the last piece's end; the kept point the next piece goes on from)
            for (int i = 0; i + 3 < pieces.Length; i += 4)
            {
                float ax = pieces[i] * scale, az = pieces[i + 1] * scale, bx = pieces[i + 2] * scale, bz = pieces[i + 3] * scale;
                if (float.IsNaN(ex) || Mathf.Abs(ax - ex) > 0.01f || Mathf.Abs(az - ez) > 0.01f)
                {   // a new run: what was left of the last one first, and a short gap to it bridged (Split Oak's road has one at its start)
                    runs++;
                    if (!float.IsNaN(ex) && (ex != kx || ez != kz)) { r.Add(kx); r.Add(kz); r.Add(ex); r.Add(ez); }
                    if (!float.IsNaN(ex) && (ax - ex) * (ax - ex) + (az - ez) * (az - ez) < RoadBridgeFeet * RoadBridgeFeet) { r.Add(ex); r.Add(ez); r.Add(ax); r.Add(az); }
                    kx = ax; kz = az;
                }
                if ((bx - kx) * (bx - kx) + (bz - kz) * (bz - kz) >= MinStep * MinStep) { r.Add(kx); r.Add(kz); r.Add(bx); r.Add(bz); kx = bx; kz = bz; }
                ex = bx; ez = bz;
            }
            if (!float.IsNaN(ex) && (ex != kx || ez != kz)) { r.Add(kx); r.Add(kz); r.Add(ex); r.Add(ez); }
            return r.Count >= 8 ? r.ToArray() : null;
        }

        const float RoadBridgeFeet = 80f;

        /// How far a gate (x, z each) lies from the road, the middle of all gates (feet): a road read wrong (another scale, another
        /// course) is far from the gates the core placed.
        public static float GateMiss(float[] road, float[] gatesXyz, int gates)
        {
            if (road == null || gates <= 0) return float.MaxValue;
            var d = new float[gates];
            for (int g = 0; g < gates; g++)
            {
                float x = gatesXyz[g * 3], z = gatesXyz[g * 3 + 2], best = float.MaxValue;
                for (int i = 0; i + 3 < road.Length; i += 4) best = Mathf.Min(best, PieceDist2(road, i, x, z, out _, out _));
                d[g] = Mathf.Sqrt(best);
            }
            System.Array.Sort(d); return d[gates / 2];
        }
        public static float PieceDist2(float[] road, int i, float x, float z, out float px, out float pz)
        {
            float ax = road[i], az = road[i + 1], dx = road[i + 2] - ax, dz = road[i + 3] - az;
            float len2 = dx * dx + dz * dz, t = len2 > 1e-6f ? Mathf.Clamp01(((x - ax) * dx + (z - az) * dz) / len2) : 0f;
            px = ax + dx * t; pz = az + dz * t; return (x - px) * (x - px) + (z - pz) * (z - pz);
        }

        public int LoopCount => count - lead;
        /// The pieces: the lead-in's (0 .. LeadSegs - 1, the last ends where it joins the loop), then the loop's.
        public int LeadSegs => lead > 1 ? lead - 1 : 0;
        int LoopSegs => closed ? LoopCount : Mathf.Max(0, LoopCount - 1);
        public int Segs => LeadSegs + LoopSegs;
        public void Seg(int s, out int a, out int b)
        {
            if (s < LeadSegs) { a = s; b = s + 1; return; }
            int j = s - LeadSegs; a = lead + j; b = lead + (j + 1) % LoopCount;
        }
        /// The piece after s along the way it is ridden (-1: the line ends); the lead-in's last piece goes on at its join.
        public int Next(int s)
        {
            if (s < LeadSegs - 1) return s + 1;
            if (s == LeadSegs - 1) return joinAt >= 0 && joinAt < LoopSegs ? LeadSegs + joinAt : -1;
            return s - LeadSegs + 1 < LoopSegs ? s + 1 : closed ? LeadSegs : -1;
        }
        /// The piece before s (-1: none; the loop never steps back into the lead-in).
        public int Prev(int s)
        {
            if (s < LeadSegs) return s - 1;
            return s > LeadSegs ? s - 1 : closed ? LeadSegs + LoopSegs - 1 : -1;
        }

        /// From rx_session_course's points (x, y, z each): the height dropped, points closer than MinStep to the last kept one left out.
        public static HudCourse FromXyz(float[] xyz, int points, bool closed) => Make(null, 0, xyz, points, closed, false);

        /// From rx_session_course_gates' points (x, y, z each); closed: the race has more than one lap (the route loops back to the first
        /// gate). fromStart: the rider is at the start (no gate passed yet): the way from (startX, startZ) to the first gate leads in.
        public static HudCourse FromGates(float[] xyz, int points, bool closed, bool fromStart, float startX, float startZ)
        {
            float[] lead = null;
            if (fromStart && points > 0)
            {
                float dx = xyz[0] - startX, dz = xyz[2] - startZ;
                if (dx * dx + dz * dz > LeadMin * LeadMin) lead = new[] { startX, 0f, startZ, xyz[0], xyz[1], xyz[2] };
            }
            return Make(lead, lead == null ? 0 : 2, xyz, points, closed, true);
        }
        /// A lead-in shorter than this (feet) is left out: the rider starts on the line.
        const float LeadMin = 30f;

        /// rx_session_race_line_ex's points at the start of a lap race (the nodes ahead of the rider to the end of the section it is in, the
        /// same node graph rx_session_course walks): when the rider is not on the lap yet they are the start chute, up to where it runs onto
        /// the lap: two nodes in a row on the lap's line (one alone is a chute crossing a lane; a converted track's chute section can carry
        /// nodes of its own along the lap, not the lap's, so it is told by place). Returns the chute's points (x, y, z each; the join last),
        /// 0 when the rider is on the lap already. A chute that ends before the lap (its section ends) joins at the lap's point nearest its
        /// end, when that is close (else it stands alone); truncated (the line filled the buffer without meeting the lap): no chute.
        /// fromStart: the rider is at the gate: the chute starts at (startX, startZ) (the first node ahead is some way past the gate).
        public static int Chute(float[] loop, int loopPoints, float[] line, int linePoints, bool lineClosed, bool truncated, float[] chute, bool fromStart, float startX, float startZ)
        {
            if (lineClosed || linePoints < 2 || loopPoints < 2) return 0;
            int n = 0;
            if (fromStart)
            {
                float dx = line[0] - startX, dz = line[2] - startZ, d2 = dx * dx + dz * dz;
                if (d2 > ChuteFromRiderFeet * ChuteFromRiderFeet && d2 < ChuteGateFeet * ChuteGateFeet) { chute[0] = startX; chute[1] = line[1]; chute[2] = startZ; n = 1; }
            }
            bool prevOn = false; int prevSeg = -1;
            for (int k = 0; k < linePoints && n * 3 + 3 <= chute.Length; k++)
            {
                float x = line[k * 3], y = line[k * 3 + 1], z = line[k * 3 + 2];
                bool on = OnLap(loop, loopPoints, x, z, out int seg);
                if (on && prevOn)
                {   // the node before was the join, already kept; from the first node on: on the lap already. The join may lie between two
                    // of the lap's points (a chute's own nodes beside the lap's): the lap's point ahead of it is added, so the join is on the loop
                    if (k == 1) return 0;
                    int j = prevSeg + 1 == loopPoints ? 0 : prevSeg + 1;
                    float jx = loop[j * 3] - chute[(n - 1) * 3], jz = loop[j * 3 + 2] - chute[(n - 1) * 3 + 2];
                    if (jx * jx + jz * jz > 1f && n * 3 + 3 <= chute.Length) { chute[n * 3] = loop[j * 3]; chute[n * 3 + 1] = loop[j * 3 + 1]; chute[n * 3 + 2] = loop[j * 3 + 2]; n++; }
                    return n;
                }
                chute[n * 3] = x; chute[n * 3 + 1] = y; chute[n * 3 + 2] = z; n++; prevOn = on; prevSeg = seg;
            }
            if (truncated || n < 2) return 0;
            int best = -1; float bd = ChuteJoinFeet * ChuteJoinFeet;
            float ex = chute[(n - 1) * 3], ez = chute[(n - 1) * 3 + 2];
            for (int i = 0; i < loopPoints; i++) { float dx = loop[i * 3] - ex, dz = loop[i * 3 + 2] - ez, d = dx * dx + dz * dz; if (d < bd) { bd = d; best = i; } }
            if (best >= 0 && n * 3 + 3 <= chute.Length) { chute[n * 3] = loop[best * 3]; chute[n * 3 + 1] = loop[best * 3 + 1]; chute[n * 3 + 2] = loop[best * 3 + 2]; n++; }
            return n;
        }
        // a point within OnLapFeet of the lap's line (rx_session_course's points, the loop closed); seg: the segment (from point seg) it is on
        static bool OnLap(float[] loop, int n, float x, float z, out int seg)
        {
            seg = -1;
            for (int i = 0; i < n; i++)
            {
                int j = i + 1 == n ? 0 : i + 1;
                float ax = loop[i * 3], az = loop[i * 3 + 2], dx = loop[j * 3] - ax, dz = loop[j * 3 + 2] - az;
                float len2 = dx * dx + dz * dz, t = len2 > 1e-6f ? Mathf.Clamp01(((x - ax) * dx + (z - az) * dz) / len2) : 0f;
                float px = ax + dx * t - x, pz = az + dz * t - z;
                if (px * px + pz * pz < OnLapFeet * OnLapFeet) { seg = i; return true; }
            }
            return false;
        }
        const float OnLapFeet = 2.5f;
        /// The chute starts at the rider when its first node is further than this (feet): StonePoint's is 29 ft ahead of the gate, which
        /// left a gap under the triangle at MINIMAP ZOOM CLOSE with the lead-in's 30.
        const float ChuteFromRiderFeet = 4f;
        /// How far the end of a chute that stops short of the lap may be from it and still join it (feet; the nodes are 10 to 30 apart).
        const float ChuteJoinFeet = 60f;
        /// How far the first node ahead may be from the rider at the gate for the chute to start at the rider (feet; further: not at a gate).
        const float ChuteGateFeet = 200f;

        /// The lead-in (x, y, z each; null / 0: none; its last point is the join when the loop holds it) and the loop, thinned.
        public static HudCourse Make(float[] lead, int leadPoints, float[] xyz, int points, bool closed, bool gates)
        {
            var c = new HudCourse { xz = new float[(leadPoints + points) * 2], closed = closed, gates = gates };
            Thin(c, lead, leadPoints); c.lead = c.count;
            if (c.lead == 1) c.lead = c.count = 0;   // (one point is no line)
            Thin(c, xyz, points);
            if (c.lead > 0)
            {   // the join: the loop's point at the lead-in's end (the same node, or the kept point next to it when thinning left it out), else none
                float ex = c.xz[(c.lead - 1) * 2], ez = c.xz[(c.lead - 1) * 2 + 1]; float bd = (MinStep + 1f) * (MinStep + 1f);
                for (int i = c.lead; i < c.count; i++) { float dx = c.xz[i * 2] - ex, dz = c.xz[i * 2 + 1] - ez, d = dx * dx + dz * dz; if (d < bd) { bd = d; c.joinAt = i - c.lead; } }
                if (c.joinAt >= 0) { c.xz[(c.lead - 1) * 2] = c.xz[(c.lead + c.joinAt) * 2]; c.xz[(c.lead - 1) * 2 + 1] = c.xz[(c.lead + c.joinAt) * 2 + 1]; }
            }
            return c;
        }
        // points closer than MinStep to the last kept one left out (a chain's first and last point always kept)
        static void Thin(HudCourse c, float[] xyz, int points)
        {
            if (xyz == null) return;
            int first = c.count; float lx = 0f, lz = 0f;
            for (int i = 0; i < points; i++)
            {
                float x = xyz[i * 3], z = xyz[i * 3 + 2];
                if (c.count > first && i < points - 1 && (x - lx) * (x - lx) + (z - lz) * (z - lz) < MinStep * MinStep) continue;
                c.xz[c.count * 2] = lx = x; c.xz[c.count * 2 + 1] = lz = z; c.count++;
            }
        }
    }

    public sealed partial class ReflexHudView
    {
        /// The minimap's radius (HUD units), the line's width. The ground it shows from the rider to the rim is MINIMAP ZOOM's (Options.minimapFeet).
        public const float MapR = 104f, MapLine = 6f;
        float drawnMapFeet = 240f;
        /// What the minimap takes of the bottom left corner's width while it is on (ReflexNowPlaying's ride card moves right of it).
        public static float MinimapInset => MinimapWanted ? MapR * 2f + 16f : 0f;
        static bool MinimapWanted => Reflex.Port.Options.ReflexSettings.HudMinimap && Reflex.Port.Options.ReflexSettings.HudStyle == Reflex.Port.Options.HudStyle.Modern;

        RectTransform mapRt; HudVector mapBase, mapLines; HudGroup gMap;
        HudCourse mapCourse; float[] mapRoad; float mapX, mapZ, mapH, drawnMapX = float.NaN, drawnMapZ, drawnMapH;
        /// The Waypoint race's next gate (world x, z) as drawn; NaN: none (a lap race, the run finished).
        float mapGateX = float.NaN, mapGateZ;
        static readonly Color MapLineColor = new Color(0.97f, 0.97f, 0.96f, 1f);

        void BuildMinimap()
        {
            float c = ReflexHudKit.Margin + MapR;
            var size = new Vector2(MapR * 2 + 8, MapR * 2 + 8);
            mapRt = ReflexHudKit.Rect(root, "Minimap", BL, MC, new Vector2(c, c), size);
            mapBase = ReflexHudKit.Vector(mapRt, "Base", MC, Vector2.zero, size);
            mapBase.Draw = v => v.Disc(Vector2.zero, MapR, new Color(0.035f, 0.04f, 0.045f, 0.68f * ReflexHudKit.PanelOpacity), 128);
            mapLines = ReflexHudKit.Vector(mapRt, "Track", MC, Vector2.zero, size);
            mapLines.Draw = DrawMinimap;
            var rim = ReflexHudKit.Vector(mapRt, "Rim", MC, Vector2.zero, size);
            rim.Draw = v => v.Arc(Vector2.zero, MapR - 1.6f, MapR, -180f, 180f, new Color(1f, 1f, 1f, 0.28f), 128);
            var rider = ReflexHudKit.Vector(mapRt, "Rider", MC, Vector2.zero, new Vector2(36, 36));
            rider.Draw = v =>
            {   // the rider: a triangle pointing the way the bike points (up), dark edged so it reads on the line
                v.Tri(new Vector2(0f, 14f), new Vector2(-10.5f, -11f), new Vector2(10.5f, -11f), new Color(0f, 0f, 0f, 0.8f));
                v.Tri(new Vector2(0f, 10f), new Vector2(-7.5f, -8f), new Vector2(7.5f, -8f), ReflexHudKit.Amber);
            };
            gMap = NewGroup(mapRt, new Vector2(-24, 0), 0.35f, 0.2f);
        }

        void UpdateMinimap(ReflexHudModel m, bool show)
        {
            if (show)
            {
                bool fresh = !gMap.Active || mapCourse != m.course || mapRoad != m.course.road;
                mapCourse = m.course; mapRoad = mapCourse.road;
                // the rider's place ON the line: the map is centred on the line's point nearest the bike, so the triangle stays on the track
                // through a corner taken on the inside or the outside (the line is the lane's middle, a supercross lane is 20 ft and more wide).
                // A waypoint race: on its road (the track map's line); without one its route is gate to gate in straight lines, not a lane: the bike's own place.
                float sx = m.mapX, sz = m.mapZ;
                if (mapRoad != null) SnapToRoad(mapRoad, m.mapX, m.mapZ, out sx, out sz);
                else if (!mapCourse.gates) SnapToCourse(mapCourse, m.mapX, m.mapZ, fresh, out sx, out sz);
                bool gate = mapCourse.gates && m.nextGateShown;
                if (gate != !float.IsNaN(mapGateX) || gate && (m.nextGateX != mapGateX || m.nextGateZ != mapGateZ))
                {
                    mapGateX = gate ? m.nextGateX : float.NaN; mapGateZ = m.nextGateZ;
                    mapLines.SetVerticesDirty();
                }
                if (fresh || rm) { mapX = sx; mapZ = sz; }
                else { float k = 1f - Mathf.Exp(-20f * dt); mapX += (sx - mapX) * k; mapZ += (sz - mapZ) * k; }
                // the heading eased a little: a whip or a tank slapper does not shake the whole map
                if (fresh || rm) mapH = m.mapHeading; else mapH += Mathf.DeltaAngle(mapH, m.mapHeading) * (1f - Mathf.Exp(-12f * dt));
                if (Options.minimapFeet != drawnMapFeet) { drawnMapFeet = Options.minimapFeet; fresh = true; }
                if (OtherDots(m, fresh)) mapLines.SetVerticesDirty();
                if (fresh || float.IsNaN(drawnMapX) || Mathf.Abs(mapX - drawnMapX) > 0.25f || Mathf.Abs(mapZ - drawnMapZ) > 0.25f || Mathf.Abs(Mathf.DeltaAngle(mapH, drawnMapH)) > 0.15f)
                {
                    drawnMapX = mapX; drawnMapZ = mapZ; drawnMapH = mapH;
                    mapLines.SetVerticesDirty();
                }
            }
            gMap.Set(show, dt, rm);
            MinimapTop = 0f;
            if (gMap.Active && canvas)
            {   // (measured against the canvas itself, not Screen: right whatever the canvas renders into)
                mapRt.GetWorldCorners(corners); float mapTop = corners[1].y;
                ((RectTransform)canvas.transform).GetWorldCorners(corners); float h = corners[1].y - corners[0].y;
                if (h > 0f) MinimapTop = Mathf.Clamp01((corners[1].y - mapTop) / h);
            }
        }
        /// The minimap's top edge as a share of the screen's height from the top (0.75: three quarters down) while it shows or fades out;
        /// 0 while it is off. The online chat at the lower left sits above it.
        public float MinimapTop { get; private set; }

        // The line's point nearest the bike. The search stays around the piece found last (a neighbouring lane or the lane under a
        // bridge is never taken for the rider's own); the whole line is searched at the start and when that piece is far off (a reset).
        // Further than MapSnapFeet from every piece (well off the track): the bike's own place.
        const float MapSnapFeet = 45f;
        int mapSeg = -1;
        void SnapToCourse(HudCourse c, float x, float z, bool fresh, out float sx, out float sz) => SnapToCourse(c, x, z, fresh, ref mapSeg, out sx, out sz);
        static void SnapToCourse(HudCourse c, float x, float z, bool fresh, ref int seg, out float sx, out float sz)
        {
            sx = x; sz = z;
            int segs = c.Segs; if (segs < 1) return;
            float best = float.MaxValue; int bestSeg = -1; float bx = x, bz = z;
            if (!fresh && seg >= 0 && seg < segs)
            {   // (the pieces just behind and ahead along the way it is ridden: from the start chute on into the lap)
                NearestOnSeg(c, seg, x, z, ref best, ref bestSeg, ref bx, ref bz);
                for (int k = 0, i = seg; k < 4 && (i = c.Prev(i)) >= 0; k++) NearestOnSeg(c, i, x, z, ref best, ref bestSeg, ref bx, ref bz);
                for (int k = 0, i = seg; k < 12 && (i = c.Next(i)) >= 0; k++) NearestOnSeg(c, i, x, z, ref best, ref bestSeg, ref bx, ref bz);
            }
            if (best > MapSnapFeet * MapSnapFeet)
            {
                best = float.MaxValue;
                for (int i = 0; i < segs; i++) NearestOnSeg(c, i, x, z, ref best, ref bestSeg, ref bx, ref bz);
            }
            seg = bestSeg;
            if (best <= MapSnapFeet * MapSnapFeet) { sx = bx; sz = bz; }
        }

        // The other riders as drawn (world x, z each, on the line as the rider's own place is), each one's key and the line piece it was
        // snapped to last (kept per key: a rider is followed along the lap as the rider is, not taken for one in the next lane).
        float[] dotXz = new float[0]; int[] dotIds = new int[0], dotSeg = new int[0]; int dotCount, dotLeader = ReflexHudModel.NoLeader;
        int[] dotSegScratch = new int[0]; float[] dotXzScratch = new float[0];
        /// The other riders' dots for this frame (from the model's places); true when one moved, came or went (the map is drawn again).
        bool OtherDots(ReflexHudModel m, bool fresh)
        {
            int n = m.othersCount;
            if (dotXz.Length < n * 2) { System.Array.Resize(ref dotXz, n * 2); System.Array.Resize(ref dotIds, n); System.Array.Resize(ref dotSeg, n); dotSegScratch = new int[n]; dotXzScratch = new float[n * 2]; }
            bool changed = n != dotCount || m.leaderId != dotLeader; dotLeader = m.leaderId;
            // (a rider further from the middle than the map shows plus the snap distance is not snapped: it cannot be on the map)
            float reach = drawnMapFeet * 1.5f + MapSnapFeet, reach2 = reach * reach;
            for (int i = 0; i < n; i++)
            {
                int id = m.othersIds[i], seg = -1;
                for (int k = 0; k < dotCount; k++) if (dotIds[k] == id) { seg = dotSeg[k]; break; }
                float x = m.othersXz[i * 2], z = m.othersXz[i * 2 + 1], sx = x, sz = z;
                float dx = x - mapX, dz = z - mapZ;
                if (dx * dx + dz * dz < reach2)
                {
                    if (mapRoad != null) SnapToRoad(mapRoad, x, z, out sx, out sz);
                    else if (!mapCourse.gates) SnapToCourse(mapCourse, x, z, fresh || seg < 0, ref seg, out sx, out sz);
                }
                else seg = -1;
                dotSegScratch[i] = seg;
                if (!changed && (dotIds[i] != id || Mathf.Abs(dotXz[i * 2] - sx) > 0.25f || Mathf.Abs(dotXz[i * 2 + 1] - sz) > 0.25f)) changed = true;
                dotXzScratch[i * 2] = sx; dotXzScratch[i * 2 + 1] = sz;
            }
            for (int i = 0; i < n; i++) { dotIds[i] = m.othersIds[i]; dotXz[i * 2] = dotXzScratch[i * 2]; dotXz[i * 2 + 1] = dotXzScratch[i * 2 + 1]; dotSeg[i] = dotSegScratch[i]; }
            dotCount = n;
            return changed;
        }

        // The road's point nearest the bike (all of it: the pieces are in no order), within MapSnapFeet.
        static void SnapToRoad(float[] road, float x, float z, out float sx, out float sz)
        {
            sx = x; sz = z; float best = MapSnapFeet * MapSnapFeet;
            for (int i = 0; i + 3 < road.Length; i += 4)
            {
                float d = HudCourse.PieceDist2(road, i, x, z, out float px, out float pz);
                if (d < best) { best = d; sx = px; sz = pz; }
            }
        }

        static void NearestOnSeg(HudCourse c, int i, float x, float z, ref float best, ref int bestSeg, ref float bx, ref float bz)
        {
            c.Seg(i, out int p, out int q);
            float ax = c.xz[p * 2], az = c.xz[p * 2 + 1], dx = c.xz[q * 2] - ax, dz = c.xz[q * 2 + 1] - az;
            float len2 = dx * dx + dz * dz, t = len2 > 1e-6f ? Mathf.Clamp01(((x - ax) * dx + (z - az) * dz) / len2) : 0f;
            float px = ax + dx * t, pz = az + dz * t, d = (x - px) * (x - px) + (z - pz) * (z - pz);
            if (d < best) { best = d; bestSeg = i; bx = px; bz = pz; }
        }

        // world (x, z) -> the map: the rider at the middle, the bike's heading up (0 degrees = +Z, clockwise; Unity's axes, so +X is to the right)
        void DrawMinimap(HudVector v)
        {
            var c = mapCourse; if (c == null || c.count < 2) return;
            float s = MapR / drawnMapFeet, clip = MapR - 2f, clip2 = clip * clip, half = MapLine * 0.5f;
            float hr = drawnMapH * Mathf.Deg2Rad, sn = Mathf.Sin(hr), cs = Mathf.Cos(hr);
            if (c.road != null) { DrawRoad(v, c.road, s, sn, cs, clip, half); DrawGate(v, c, s, sn, cs, clip); DrawDots(v, s, sn, cs, clip); return; }
            int segs = c.Segs, prevEnd = -1;
            var dirPrev = Vector2.zero; bool drewPrev = false;
            for (int i = 0; i < segs; i++)
            {
                c.Seg(i, out int ia, out int ib);
                var a = MapPoint(c, ia, s, sn, cs); bool aIn = a.sqrMagnitude < clip2;
                var b = MapPoint(c, ib, s, sn, cs); bool bIn = b.sqrMagnitude < clip2;
                bool drew = false, joined = drewPrev && prevEnd == ia;
                // (both ends past the same side of the circle's box: nothing of it shows)
                if (aIn || bIn || !(a.x > clip && b.x > clip || a.x < -clip && b.x < -clip || a.y > clip && b.y > clip || a.y < -clip && b.y < -clip))
                {
                    var d = b - a; float len2 = d.sqrMagnitude;
                    if (len2 > 1e-6f)
                    {
                        float t0 = 0f, t1 = 1f;
                        if (!aIn || !bIn)
                        {   // cut at the circle: |a + t d| = clip
                            float bq = Vector2.Dot(a, d), disc = bq * bq - len2 * (a.sqrMagnitude - clip2);
                            if (disc <= 0f) t1 = -1f;
                            else { float r = Mathf.Sqrt(disc); t0 = Mathf.Max(0f, (-bq - r) / len2); t1 = Mathf.Min(1f, (-bq + r) / len2); }
                        }
                        if (t1 > t0)
                        {
                            var dir = d / Mathf.Sqrt(len2);
                            v.Segment(a + d * t0, a + d * t1, MapLine, MapLineColor);
                            // a round join where the line bends (a straight run needs none); where the lead-in meets the loop
                            if (joined && aIn && Vector2.Dot(dir, dirPrev) < 0.9995f) v.Disc(a, half, MapLineColor, 8);
                            if (i == c.LeadSegs - 1 && c.joinAt >= 0 && bIn) v.Disc(b, half, MapLineColor, 8);
                            dirPrev = dir; drew = true;
                        }
                    }
                }
                prevEnd = ib; drewPrev = drew;
            }
            if (c.closed && drewPrev && c.LoopCount > 0 && MapPoint(c, c.lead, s, sn, cs).sqrMagnitude < clip2) v.Disc(MapPoint(c, c.lead, s, sn, cs), half, MapLineColor, 8);   // (the loop's own join, at its first point)
            DrawGate(v, c, s, sn, cs, clip);
            DrawDots(v, s, sn, cs, clip);
        }

        // The other riders: a white dot each with a dark edge (it reads on the white line), over the line and the gate ring, under the
        // rider's triangle (its own vector, drawn after this one); a rider past the rim is not shown.
        void DrawDots(HudVector v, float s, float sn, float cs, float clip)
        {
            float edge = clip - MapDotR - 1.5f, edge2 = edge * edge;
            for (int i = 0; i < dotCount; i++)
            {
                float dx = dotXz[i * 2] - drawnMapX, dz = dotXz[i * 2 + 1] - drawnMapZ;
                var p = new Vector2((dx * cs - dz * sn) * s, (dx * sn + dz * cs) * s);
                if (p.sqrMagnitude > edge2) continue;
                v.Disc(p, MapDotR + 1.5f, new Color(0f, 0f, 0f, 0.75f), 16);
                v.Disc(p, MapDotR, dotIds[i] == dotLeader ? MapLeaderColor : MapDotColor, 16);
            }
        }
        const float MapDotR = 5f;
        static readonly Color MapDotColor = Color.white, MapLeaderColor = new Color(0.9f, 0.12f, 0.1f, 1f);   // (the race leader's dot: ReflexHudModel.leaderId)

        // A road's pieces (in no order), each cut at the circle, a round cap on every end inside it (the pieces meet at their ends).
        void DrawRoad(HudVector v, float[] road, float s, float sn, float cs, float clip, float half)
        {
            float clip2 = clip * clip;
            for (int i = 0; i + 3 < road.Length; i += 4)
            {
                float dx = road[i] - drawnMapX, dz = road[i + 1] - drawnMapZ;
                var a = new Vector2((dx * cs - dz * sn) * s, (dx * sn + dz * cs) * s);
                dx = road[i + 2] - drawnMapX; dz = road[i + 3] - drawnMapZ;
                var b = new Vector2((dx * cs - dz * sn) * s, (dx * sn + dz * cs) * s);
                bool aIn = a.sqrMagnitude < clip2, bIn = b.sqrMagnitude < clip2;
                if (!aIn && !bIn && (a.x > clip && b.x > clip || a.x < -clip && b.x < -clip || a.y > clip && b.y > clip || a.y < -clip && b.y < -clip)) continue;
                var d = b - a; float len2 = d.sqrMagnitude; if (len2 < 1e-6f) continue;
                float t0 = 0f, t1 = 1f;
                if (!aIn || !bIn)
                {
                    float bq = Vector2.Dot(a, d), disc = bq * bq - len2 * (a.sqrMagnitude - clip2);
                    if (disc <= 0f) continue;
                    float r = Mathf.Sqrt(disc); t0 = Mathf.Max(0f, (-bq - r) / len2); t1 = Mathf.Min(1f, (-bq + r) / len2);
                    if (t1 <= t0) continue;
                }
                v.Segment(a + d * t0, a + d * t1, MapLine, MapLineColor);
                if (aIn) v.Disc(a, half, MapLineColor, 8);
                if (bIn) v.Disc(b, half, MapLineColor, 8);
            }
        }

        void DrawGate(HudVector v, HudCourse c, float s, float sn, float cs, float clip)
        {
            if (c.gates && !float.IsNaN(mapGateX))
            {   // the next gate: a small amber ring on the line, held at the rim (pointing the way) while it is further off than the map shows
                float dx = mapGateX - drawnMapX, dz = mapGateZ - drawnMapZ;
                var g = new Vector2((dx * cs - dz * sn) * s, (dx * sn + dz * cs) * s);
                float edge = clip - MapGateR - 2f;
                if (g.sqrMagnitude > edge * edge) g = g.normalized * edge;
                v.Arc(g, MapGateR - 4.5f, MapGateR + 1.5f, -180f, 180f, new Color(0f, 0f, 0f, 0.6f), 24);
                v.Arc(g, MapGateR - 3f, MapGateR, -180f, 180f, ReflexHudKit.Amber, 24);
            }
        }
        const float MapGateR = 8f;

        Vector2 MapPoint(HudCourse c, int i, float s, float sn, float cs)
        {
            float dx = c.xz[i * 2] - drawnMapX, dz = c.xz[i * 2 + 1] - drawnMapZ;
            return new Vector2((dx * cs - dz * sn) * s, (dx * sn + dz * cs) * s);
        }
    }
}
