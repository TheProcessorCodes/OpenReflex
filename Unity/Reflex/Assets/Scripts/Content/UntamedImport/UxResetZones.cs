// MX vs ATV Untamed converter, port addition (no reference counterpart): reset zones. Untamed's stadiums carry no out-of-bounds paint (the
// converter fills the FrictionZones map with one value, UxTrackOptions.zonesFill), so a rider can leave the lane anywhere the layout lets him,
// and the race rules (race_rules.c: the off-track rule sees only riders outside every track quad; the track-advance rule takes a skip of
// under 90 ft silently) miss a cut that stays near the race line's wide quads. A reset zone is a polygon in world feet painted into layer 0 of
// the FrictionZones map with 7, the game's own reset terrain: Player_CheckResetTerrain (0054f3e0) resets a rider whose bike is over it
// (any height: jumping across is caught too) through Player_ResetTerrain (00550b70), which puts him back on the race line at the node he
// was last counted at (MXActivityRaceStub::vf19 00569010), so behind the cut. Free Ride never resets on it (FREE RIDE WITHOUT BORDERS, the
// default) and the grip is unchanged (00461680: 7 and the fill's 2 are both 0.5). Each zone keeps clear of every leaderboard ghost that
// rides the stadium correctly and of every race-line section (the computer riders' lines); a respawn spot (a node's centre moved half
// way to an edge) that lies in a zone is moved onto the node's centre by the core, so a reset never lands a rider in a zone.
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxResetZones
    {
        /// The FrictionZones layer 0 value of the game's reset terrain.
        public const int RESET = 7;
        /// The world extent of the zone map (ft): the terrain's, centred on the origin (UxCommon.HF_SIZE px at 1 ft).
        public const double EXTENT = UxCommon.HF_SIZE;

        // Fairview Arena (EnduroCross), placed 2026-11-25 against the 13 laps of the stock mx450f board and the race line
        // (AI/Fairview_STADIUM-ec.tdf07), then against the owner's rides. The 0:54.804 lap that takes both cuts is inside the first at
        // 28.55 s (where it leaves the water pit for the infield) and the second at 40.14 s; no other lap of the board enters either.
        /// The infield between the pit lane up the middle-right U, the top straight and the middle hairpin's outer berm: crossed diagonally
        /// from the pit lane over the berm onto the top straight instead of riding the corner. Clear of the laps that ride the corner by
        /// 6.7 ft, of the race line's sections by 7.7 ft and of every respawn spot by 5.5 ft.
        public const string FairviewTopStraight = "fairview-top-straight=12,100;42,100;42,140;33,151;20,158;5,161;-10,163;-25,165;-50,168;-52,152;-30,148;-15,146;-5,138;4,125";
        /// The inside of the bottom-left bowl: the berm's inner face and its crest above the rock garden, bounded by the main race line's
        /// inner edge (its nodes 139 - 151: the game's own track edge, where OFF TRACK shows), the pop-down bales (z -139: north of them is
        /// the start lane on lap 1; a cut through the infield there is reset by the game's off-track rule) and the right-hand straight's
        /// inside lane (x -98.5). Turning the bowl short across the inside and riding along the crest past the potted plants both enter it.
        /// Three of the inside line's respawn spots (section 12) lie in it: the core moves such a respawn onto the node's centre
        /// (rx_race_stub_respawn_point).
        public const string FairviewBowl = "fairview-bowl=-119.8,-139;-98.5,-139;-98.5,-160;-95.5,-166.1;-98.1,-167.5;-101.6,-168.3;-106.7,-168.9;-110.5,-168.2;-113.9,-167.3;-116.8,-164.6;-118.9,-162.2;-119.8,-158;-120.2,-152.5;-120.1,-146.9";

        // Lincoln Memorial Arena (EnduroCross), placed 2026-12-07 against the 21 laps of the stock mx450f board, the terrain collision and the
        // race line (AI/Lincoln_STADIUM-ec.tdf07). The log whoops of the left-hand straight (cross logs at z 90 - 148) lie between two
        // lengthwise border logs; the left one (x -208.5 ... -204.5, z 66 ... 165, its top 2.4 ft up) is smooth, with open flat ground
        // beyond it. The 0:50.759 lap jumps off the table before the whoops onto that log's line and follows it (x -204.2 ... -206.4 from
        // z 80 to 127, 20.8 - 22.8 s), clear of every cross log; the race rules miss it, 1 - 3.5 ft outside the track's edge for 2 s.
        /// The left border log of the log whoops and the ground beyond it, from just past the first cross log (z 94, the owner's line: a wide landing off the table beside the first log is not
        /// reset) to the last cross log: the zone's inner edge
        /// (x -206, the owner's line; the cells are 2 ft, so it is -204 or -206) runs along the log's middle, 2.7 ft or more outside the
        /// race line's left edge (x -202.9 ... -203.3). The other 20 laps of the board stay 7.4 ft or more inside it (the nearest:
        /// x -198.6); the 0:50.759 lap still enters it (22.2 - 22.5 s, z 101 - 117). A reset there walks back to section 1's node 60
        /// (z 66, the foot of the table, before the first log): the nodes of the whoops (61 - 67) are flagged no respawn
        /// (deck_norespawn; rx_race_stub_respawn_point).
        public const string LincolnLogWhoops = "lincoln-log-whoops=-300,93.9;-205.9,93.9;-205.9,150.1;-300,150.1";

        public sealed class Zone { public string name; public double[][] poly; }

        /// "NAME=x,z;x,z;..." each (at least three vertices, finite, inside the terrain): the zones; a bad one throws.
        public static Zone[] Parse(IList<string> specs)
        {
            var o = new List<Zone>();
            foreach (string spec in specs)
            {
                int eq = spec.IndexOf('=');
                if (eq <= 0) throw new UxException("reset-zone '" + spec + "' is not NAME=x,z;x,z;...");
                var pts = new List<double[]>();
                foreach (string p in spec.Substring(eq + 1).Split(';'))
                {
                    var xz = p.Split(',');
                    if (xz.Length != 2 || !double.TryParse(xz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                        || !double.TryParse(xz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double z)
                        || double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(z) || double.IsInfinity(z)
                        || Math.Abs(x) >= EXTENT / 2 || Math.Abs(z) >= EXTENT / 2)
                        throw new UxException("reset-zone " + spec.Substring(0, eq) + ": vertex '" + p + "' is not x,z inside the terrain");
                    pts.Add(new[] { x, z });
                }
                if (pts.Count < 3) throw new UxException("reset-zone " + spec.Substring(0, eq) + " needs three vertices or more");
                o.Add(new Zone { name = spec.Substring(0, eq), poly = pts.ToArray() });
            }
            return o.ToArray();
        }

        /// The zone map's cells (indices into a w x h layer) lying wholly inside the polygon (its four corners inside: a cell the edge
        /// crosses stays as it was). The game samples the map at u = (extent / 2 + x) / extent, v = (extent / 2 - z) / extent
        /// (TerrainMaterialAt 007c5120) and reads cell floor(w * u) * w + floor(w * v) (PackedGrid_SampleUV 007f8e00: x selects the row,
        /// -z the column); square maps only.
        public static List<int> Cells(double[][] poly, int w, int h)
        {
            if (w != h || w <= 0) throw new UxException("reset zones need a square zone map, not " + w + " x " + h);
            double cell = EXTENT / w, half = EXTENT / 2;
            double xmin = double.MaxValue, xmax = double.MinValue, zmin = double.MaxValue, zmax = double.MinValue;
            foreach (var p in poly) { xmin = Math.Min(xmin, p[0]); xmax = Math.Max(xmax, p[0]); zmin = Math.Min(zmin, p[1]); zmax = Math.Max(zmax, p[1]); }
            int a0 = Math.Max(0, (int)Math.Floor((xmin + half) / cell)), a1 = Math.Min(w - 1, (int)Math.Floor((xmax + half) / cell));
            int b0 = Math.Max(0, (int)Math.Floor((half - zmax) / cell)), b1 = Math.Min(w - 1, (int)Math.Floor((half - zmin) / cell));
            var o = new List<int>();
            for (int a = a0; a <= a1; a++)
                for (int b = b0; b <= b1; b++)
                {
                    double x0 = a * cell - half, x1 = x0 + cell, z1 = half - b * cell, z0 = z1 - cell;
                    if (Inside(poly, x0, z0) && Inside(poly, x1, z0) && Inside(poly, x0, z1) && Inside(poly, x1, z1)) o.Add(a * w + b);
                }
            return o;
        }

        /// Even-odd point in polygon (a point on an edge may fall either side).
        public static bool Inside(double[][] poly, double x, double z)
        {
            bool c = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                double xi = poly[i][0], zi = poly[i][1], xj = poly[j][0], zj = poly[j][1];
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) c = !c;
            }
            return c;
        }
    }
}
