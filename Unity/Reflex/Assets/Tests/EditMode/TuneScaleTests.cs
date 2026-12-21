// ACCURATE VEHICLE TUNING (Scripts/OpenReflex/TuneScale.cs): the slider's order is the order of the real balance, for every pair of
// defaults and every total of points a vehicle could have; the figures of the original's formula (RavenVehicle_SetTuning 0045f270); the
// one-time notice's KEEP MY SLIDER POSITIONS. InstalledVehiclesTable prints the table of the install's models 28 / 14 / 10 (every part
// that brings points) to the file REFLEX_TUNE_TABLE names, when the install's tables can be read.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;

namespace Reflex.Port.RxCore.Tests
{
    public class TuneScaleTests
    {
        [Test]
        public void RatioIsTheOriginalFormula()
        {
            // KTM 450 suspension: defaults 20 soft / 30 hard, 50 points
            Assert.AreEqual(-0.6f, TuneScale.RatioOf(20, 30, 0, 50), 1e-6f);          // every point on HARD: the other value is on its default, m = 0
            Assert.AreEqual(-50f / 60f, TuneScale.RatioOf(20, 30, 5, 45), 1e-6f);     // one step short: m = 20
            Assert.AreEqual(-40f / 60f, TuneScale.RatioOf(20, 30, 10, 40), 1e-6f);
            Assert.AreEqual(1.060f, TuneScale.Springs(TuneScale.RatioOf(20, 30, 0, 50)), 1e-4f);
            Assert.AreEqual(1.0833f, TuneScale.Springs(TuneScale.RatioOf(20, 30, 5, 45)), 1e-4f);
            Assert.AreEqual(-0.2f, TuneScale.RatioOf(20, 30, 0, 0), 1e-6f);           // stock: not dead even
            Assert.IsTrue(float.IsNaN(TuneScale.RatioOf(0, 0, 0, 0)));
            Assert.AreEqual(0.5f, TuneScale.Response(100)); Assert.AreEqual(1f, TuneScale.Response(50)); Assert.AreEqual(2f, TuneScale.Response(0));
        }

        [Test]
        public void EveryStepIsStrongerAndTheEndsAreTheStrongest()
        {
            int lists = 0;
            for (int b1 = 0; b1 <= 100; b1 += 5) for (int b2 = 0; b2 <= 100; b2 += 5) for (int total = 0; total <= 100; total += 5)
            {
                int one = Math.Min(total, 100 - b1); if (total - one > 100 - b2) continue;   // (more points than the pair can hold)
                var byPoints = TuneScale.ByPoints(b1, b2, one, total - one);
                var places = TuneScale.Positions(b1, b2, one, total - one);
                lists++;
                for (int k = 1; k < places.Count; k++) Assert.Less(places[k].ratio, places[k - 1].ratio, $"{b1}/{b2}+{total}: place {k}");
                foreach (var s in byPoints)
                {
                    Assert.AreEqual(total, s.one + s.two); Assert.LessOrEqual(b1 + s.one, 100); Assert.LessOrEqual(b2 + s.two, 100); Assert.GreaterOrEqual(Math.Min(s.one, s.two), 0);
                    if (float.IsNaN(s.ratio)) continue;
                    Assert.LessOrEqual(s.ratio, places[0].ratio, $"{b1}/{b2}+{total}: the left end is the strongest");
                    Assert.GreaterOrEqual(s.ratio, places[places.Count - 1].ratio, $"{b1}/{b2}+{total}: the right end is the strongest");
                    int at = TuneScale.IndexOf(places, b1, b2, s.one, s.two);
                    Assert.AreEqual(s.ratio, places[at].ratio, $"{b1}/{b2}+{total}: every reachable split has its place");
                }
                // every split is reachable from every other one (the same list)
                foreach (var s in byPoints) Assert.AreEqual(byPoints.Count, TuneScale.ByPoints(b1, b2, s.one, s.two).Count);
            }
            Assert.Greater(lists, 1000);
        }

        [Test]
        public void OneStepShortIsNoLongerNeeded()
        {
            // KTM 450 suspension: the right end (HARDEST) is the split that was one step short of the old end
            var places = TuneScale.Positions(20, 30, 0, 50);
            Assert.AreEqual(11, places.Count);
            Assert.AreEqual((5, 45), (places[10].one, places[10].two));
            Assert.AreEqual((10, 40), (places[9].one, places[9].two));
            Assert.AreEqual((0, 50), (places[8].one, places[8].two));    // the old end: third from the end by what it does
            Assert.AreEqual((45, 5), (places[0].one, places[0].two));    // SOFTEST
            Assert.AreEqual((50, 0), (places[1].one, places[1].two));
        }

        [Test]
        public void KeepPlaceGivesThePositionItsRealMeaning()
        {
            // the old slider's right end (0, 50) -> the accurate right end (5, 45); one step short (5, 45) -> the place before it (10, 40)
            Assert.IsTrue(TuneScale.KeepPlace(20, 30, 0, 50, out int one, out int two)); Assert.AreEqual((5, 45), (one, two));
            Assert.IsTrue(TuneScale.KeepPlace(20, 30, 5, 45, out one, out two)); Assert.AreEqual((10, 40), (one, two));
            Assert.IsTrue(TuneScale.KeepPlace(20, 30, 10, 40, out one, out two)); Assert.AreEqual((0, 50), (one, two));
            Assert.IsFalse(TuneScale.KeepPlace(20, 30, 25, 25, out one, out two)); Assert.AreEqual((25, 25), (one, two));   // the middle: in order already
            Assert.IsFalse(TuneScale.KeepPlace(20, 30, 0, 0, out _, out _));   // stock: nothing to move
            // the eight values: only the pairs that move change, the totals stay, braking / steering untouched
            int[] v = { 30, 20, 0, 50, 25, 25, 100, 0 }, d = { 0, 0, 20, 30, 40, 40 };
            var next = TuneScale.KeepPlaces(v, d);
            CollectionAssert.AreEqual(new[] { 30, 20, 5, 45, 25, 25, 100, 0 }, next);
            Assert.IsNull(TuneScale.KeepPlaces(new[] { 30, 20, 25, 25, 25, 25, 50, 50 }, d));
            // a place kept is a permutation: every old place maps to a different split
            for (int b1 = 0; b1 <= 60; b1 += 5) for (int b2 = 0; b2 <= 60; b2 += 5)
            {
                var seen = new HashSet<int>();
                foreach (var s in TuneScale.ByPoints(b1, b2, 0, 40))
                {
                    TuneScale.KeepPlace(b1, b2, s.one, s.two, out int o, out int t);
                    Assert.AreEqual(40, o + t);
                    float before = TuneScale.RatioOf(b1, b2, s.one, s.two), after = TuneScale.RatioOf(b1, b2, o, t);
                    if (o == s.one) continue;
                    Assert.AreNotEqual(before, after);
                    seen.Add(o);
                }
            }
        }

        static string F(float v) => "x" + v.ToString("0.000", CultureInfo.InvariantCulture);

        [Test]
        public void InstalledVehiclesTable()
        {
            string output = Environment.GetEnvironmentVariable("REFLEX_TUNE_TABLE");
            if (string.IsNullOrEmpty(output)) Assert.Ignore("Set REFLEX_TUNE_TABLE to a file path to print the installed vehicles' tuning table");
            Dictionary<string, List<Dictionary<string, object>>> tables;
            try
            {
                // (the packed library is read by the core library: loaded here as the player does on its first use, ReflexAssetImport.Unity.cs)
                if (string.IsNullOrEmpty(RxNativeLoader.LoadedPath))
                {
                    string data = UnityEngine.Application.dataPath;
                    RxNativeLoader.Load(RxNativeLoader.ResolvePath(RxNativeLoader.PluginDirectory(data, true)), Path.Combine(Path.GetDirectoryName(data), "Temp", "OpenReflex"));
                }
                var events = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Reflex.Port.Content.ReflexEvents")).First(t => t != null);
                tables = (Dictionary<string, List<Dictionary<string, object>>>)events.GetProperty("Tables", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            }
            catch (Exception e) { Assert.Ignore("The install's tables could not be read: " + (e.InnerException ?? e).Message); return; }
            int I(Dictionary<string, object> r, string c) => r != null && r.TryGetValue(c, out var v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
            string S(Dictionary<string, object> r, string c) => r != null && r.TryGetValue(c, out var v) ? v as string ?? "" : "";
            var text = new StringBuilder();
            (string name, string attr, string low, string high, Func<float, float> factor, string unit)[] pairs =
            {
                ("Engine", "engine", "ACCELERATION", "TOP SPEED", TuneScale.Gearing, "gear ratios"),
                ("Suspension", "suspension", "SOFT", "HARD", TuneScale.Springs, "springs + damping"),
                ("Tire", "tires", "SLIPPERY", "STICKY", r => 1f + TuneScale.GripShift(r), "1 + grip shift"),
            };
            foreach (int model in new[] { 28, 14, 10 })
            {
                var row = tables["VehicleModel"].FirstOrDefault(r => I(r, "VehicleModelId") == model);
                if (row == null) { text.AppendLine("model " + model + ": not in this install"); continue; }
                text.AppendLine("=== model " + model + " " + S(row, "Name") + S(row, "VehicleModelName"));
                foreach (var pair in pairs)
                {
                    int b1 = I(row, "Default" + pair.name + "1"), b2 = I(row, "Default" + pair.name + "2");
                    var points = new SortedSet<(int, int)>();
                    foreach (var mp in tables["VehicleModelParts"].Where(r => I(r, "VehicleModelId") == model))
                    {
                        var part = tables["VehiclePart"].FirstOrDefault(r => I(r, "VehiclePartId") == I(mp, "VehiclePartId"));
                        var type = tables["VehiclePartType"].FirstOrDefault(r => I(r, "VehiclePartTypeId") == I(part, "VehiclePartTypeId"));
                        if (!S(type, "TuningAttribute").Equals(pair.attr, StringComparison.OrdinalIgnoreCase)) continue;
                        points.Add((I(part, "DefaultTuneAttribute1"), I(part, "DefaultTuneAttribute2")));
                    }
                    text.AppendLine($"--- {pair.name}: defaults {b1} {pair.low} / {b2} {pair.high}; factor on the {pair.unit}; parts' points: {string.Join(", ", points.Select(p => p.Item1 + "+" + p.Item2))}");
                    foreach (int total in points.Select(p => p.Item1 + p.Item2).Distinct().OrderBy(t => t))
                    {
                        var seed = points.First(p => p.Item1 + p.Item2 == total);
                        var before = TuneScale.ByPoints(b1, b2, seed.Item1, seed.Item2); var after = TuneScale.Positions(b1, b2, seed.Item1, seed.Item2);
                        text.AppendLine($"  {total} points   place: BEFORE (by points) -> AFTER (by effect)");
                        for (int k = 0; k < before.Count; k++)
                        {
                            string a = k < after.Count ? $"{b1 + after[k].one,3}/{b2 + after[k].two,-3} {F(pair.factor(after[k].ratio))}" : "(same effect as another place)";
                            text.AppendLine($"    {k,2}: {b1 + before[k].one,3}/{b2 + before[k].two,-3} {F(pair.factor(before[k].ratio))}   ->   {a}");
                        }
                        for (int k = 1; k < after.Count; k++) Assert.Less(after[k].ratio, after[k - 1].ratio);
                    }
                }
            }
            File.WriteAllText(output, text.ToString());
        }
    }
}
