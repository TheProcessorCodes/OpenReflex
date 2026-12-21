// (In the Reflex.OpenReflex assembly, free of the game and of Unity, so the edit-mode tests reach it: Tests/EditMode/TuneScaleTests.cs.)
// ACCURATE VEHICLE TUNING: what the garage's engine / suspension / tires points really do, and the slider that follows it.
//
// The physics are the original's and stay as they are (RavenVehicle_SetTuning 0045f270, core/game/loop_vehicle.c lv_tune_ratio): each
// setting is a pair of values (the model's default + the equipped part's points), and only the pair's balance reaches the simulation:
//     ratio = (a - b) / (|a - m| + |b - m|),   m = min(default a, default b) when BOTH values differ from their defaults, else 0
// Because of m, the balance is not in the order of the points: with every point on one side the other value is back on its default, m
// is 0 and the lean is weaker than one step short of it (KTM 450 suspension, 20 / 30 + 50 points: all hard x1.060, one step short x1.083).
//
// So the slider is not the points any more: it is the list of the splits the player can reach (5 points a step, the total kept, no
// value over 100), sorted by the balance they really give. A step toward an end is always a stronger lean, and the end is the strongest
// one the vehicle has. The stored values are still the original's points (profile, presets, online: nothing else changes).
//
//   ratio > 0 leans to the pair's first value (ACCELERATION / SOFT / SLIPPERY: the slider's left end), < 0 to the second.
//   engine      gear ratios x (1 + 0.1 ratio)                      (S+0x2ef4: the five DriveTrain_GearRatio values)
//   suspension  springs and damping x (1 - 0.1 ratio)              (S+0x2ef0: ShockKSpring and both ShockDamp values, front and rear)
//   tires       0.1 ratio added to the terrain's grip value        (vehicle+0x224, rx_world_terrain_grip: 0 sticky .. 1 slippery tyre preset)
//   braking / steering (0 / 50 / 100)  response time x max(0.5, 2 - 2 value / 100)
using System;
using System.Collections.Generic;

namespace Reflex.Port.RxCore
{
    public static class TuneScale
    {
        public const int Step = 5;

        /// One reachable split of a pair's points and the balance it gives.
        public readonly struct Split
        {
            public readonly int one, two; public readonly float ratio;
            public Split(int one, int two, float ratio) { this.one = one; this.two = two; this.ratio = ratio; }
        }

        /// The balance the simulation takes of a pair (lv_tune_ratio): a, b the values (default + points), da, db the model's defaults.
        /// NaN: no balance (both values 0; the core refuses such a pair from the network).
        public static float Ratio(int a, int b, int da, int db)
        {
            float m = da != a && db != b ? Math.Min(da, db) : 0f;
            float u = a - m, w = b - m, den = Math.Abs(u) + Math.Abs(w);
            return den == 0f ? float.NaN : (u - w) / den;
        }
        public static float RatioOf(int base1, int base2, int one, int two) => Ratio(base1 + one, base2 + two, base1, base2);

        /// The splits the player can reach from (one, two), in the order of the points: all the points the first value can take first
        /// (the order of the slider before this: its left end first).
        public static List<Split> ByPoints(int base1, int base2, int one, int two)
        {
            int total = one + two, lo = Math.Max(0, total - (100 - base2)), hi = Math.Min(total, 100 - base1);
            var list = new List<Split>();
            if (one < lo || one > hi) { list.Add(new Split(one, two, RatioOf(base1, base2, one, two))); return list; }   // (outside its limits: left alone)
            int top = one + (hi - one) / Step * Step;
            for (int v = top; v >= lo; v -= Step) list.Add(new Split(v, total - v, RatioOf(base1, base2, v, total - v)));
            return list;
        }

        /// The same splits in the order of what they do: the strongest lean to the first value first, the strongest to the second last
        /// (equal balances stay in the order of the points). A split without a balance is left out.
        public static List<Split> ByEffect(int base1, int base2, int one, int two)
        {
            var list = ByPoints(base1, base2, one, two);
            list.RemoveAll(s => float.IsNaN(s.ratio));
            var sorted = new List<Split>(list.Count);
            foreach (var s in list)
            {   // (a stable insertion sort: the lists are at most 21 long)
                int k = sorted.Count;
                while (k > 0 && sorted[k - 1].ratio < s.ratio) k--;
                sorted.Insert(k, s);
            }
            return sorted;
        }

        /// The slider's positions: ByEffect with one split of each balance (two splits that do the same are one position).
        public static List<Split> Positions(int base1, int base2, int one, int two)
        {
            var sorted = ByEffect(base1, base2, one, two);
            for (int k = sorted.Count - 1; k > 0; k--) if (sorted[k].ratio == sorted[k - 1].ratio) sorted.RemoveAt(sorted[k].one == one ? k - 1 : k);   // (the split set stays)
            return sorted;
        }

        /// The position of the split (one, two) in a Positions list: the one of its balance (-1: none).
        public static int IndexOf(List<Split> positions, int base1, int base2, int one, int two)
        {
            float r = RatioOf(base1, base2, one, two); int best = -1;
            for (int k = 0; k < positions.Count; k++)
                if (best < 0 || Math.Abs(positions[k].ratio - r) < Math.Abs(positions[best].ratio - r)) best = k;
            return float.IsNaN(r) ? -1 : best;
        }

        /// KEEP THE SLIDER (the one-time notice's second answer): the split whose place on the accurate slider is the place (one, two)
        /// had on the slider of the points. false: nothing to change (the same split, or a pair that cannot move).
        public static bool KeepPlace(int base1, int base2, int one, int two, out int nextOne, out int nextTwo)
        {
            nextOne = one; nextTwo = two;
            var before = ByPoints(base1, base2, one, two); var after = ByEffect(base1, base2, one, two);
            if (before.Count < 2 || after.Count != before.Count) return false;
            int place = before.FindIndex(s => s.one == one);
            if (place < 0) return false;
            // (two splits of one balance: the accurate slider shows them as one place, and the split already there stays)
            if (after[place].ratio == RatioOf(base1, base2, one, two)) return false;
            nextOne = after[place].one; nextTwo = after[place].two;
            return true;
        }

        /// The eight PlayerVehicleTuning values with every pair moved by KeepPlace (a new array; null: nothing changes). defaults: the
        /// model's DefaultEngine1 / 2, DefaultSuspension1 / 2, DefaultTire1 / 2.
        public static int[] KeepPlaces(int[] values, int[] defaults)
        {
            if (values == null || values.Length != 8 || defaults == null || defaults.Length < 6) return null;
            int[] next = null;
            for (int a = 0; a < 6; a += 2)
                if (KeepPlace(defaults[a], defaults[a + 1], values[a], values[a + 1], out int one, out int two))
                { next ??= (int[])values.Clone(); next[a] = one; next[a + 1] = two; }
            return next;
        }

        // ---- what a balance does

        /// The factor on the gear ratios (above 1: shorter gearing, more acceleration; below: taller, more top speed).
        public static float Gearing(float ratio) => 1f + 0.1f * Clean(ratio);
        /// The factor on the springs and the damping (above 1: harder).
        public static float Springs(float ratio) => 1f - 0.1f * Clean(ratio);
        /// The shift of the terrain's grip value on the tyre scale 0 sticky .. 0.5 normal .. 1 slippery (above 0: toward slippery).
        public static float GripShift(float ratio) => 0.1f * Clean(ratio);
        /// Braking / steering (0 / 50 / 100): the factor on the response time (0.5: twice as quick; 2: half as quick).
        public static float Response(int level) => Math.Max(0.5f, 2f - 2f * (level / 100f));
        static float Clean(float ratio) => float.IsNaN(ratio) ? 0f : ratio;
    }
}
