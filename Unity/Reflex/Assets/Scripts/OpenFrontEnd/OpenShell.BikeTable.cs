// GARAGE > VEHICLE > VEHICLE TUNING > COMPARISON TABLE (the code's "bike table"): how far every machine of a class tunes, side by side, on a full screen of its own.
//
//   [ 125 ] [ 250F ] [ 250 2T ] [ 450F ] [ ATV ] [ UTV ] ...          a chip per class with something to tune; the equipped machine's is open
//   #  MACHINE            ENGINE                 SUSPENSION                       TIRES
//                         0-60 MPH   TOP SPEED   SPRINGS SOFTER  SPRINGS STIFFER  LESS GRIP  MORE GRIP
//   1  KTM 450 SX-F       3.7 S      77.4 MPH    5.0%            8.3%             7.5%       7.5%        each a bar and its value
//
// A machine's numbers are the two ends of its three sliders (OpenReflex/TuneScale.cs: the strongest settings it can reach) with the parts
// that bring the most points fitted (exhaust, suspension, tires):
//   0-60 MPH (the 125s: 0-45, 60 is about their top speed), TOP SPEED   what the engine slider's two ends give, MEASURED on the stock physics (OpenReflex/TuneSpeed.cs: bikes and ATVs).
//                         They never follow a PHYSICS STUDIO config, and the screen says so. A class that was not measured (UTVs,
//                         buggies, trucks) shows SHORTER GEARING / TALLER GEARING in percent instead.
//   SPRINGS     the springs and the damping at SOFTEST / HARDEST
//   GRIP        how far the terrain's grip value moves on the tyre scale at MOST SLIPPERY / STICKIEST
// The best value of a column is gold. The order is the tuning's own: the widest engine range first (the most to choose from), then the
// highest top speed, then the stickiest tyres, then the widest suspension range. A class is a vehicle type, and for the bikes the engine
// too (125, 250F, 250 two-stroke, 450F). Liveries that are models of their own (the trucks, the UTVs) are one line when they tune alike.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.FrontEnd;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    /// The table's numbers (no UI).
    internal static class BikeTable
    {
        public sealed class Machine
        {
            public string title; public bool equipped;
            /// TuneSpeed's class of the machine (-1: none measured: the UTVs, the buggies, the trucks).
            public int physClass = -1;
            /// The measured standing-start time (s; to 60 mph, the 125s to 45: TuneSpeed.LaunchMph) at MAX ACCELERATION and top speed (mph) at MAX TOP SPEED, on the stock physics
            /// (OpenReflex/TuneSpeed.cs). False: a machine of a class that was not measured.
            public bool Measured(out float zeroToSixty, out float topMph)
            {
                zeroToSixty = topMph = float.NaN;
                return TuneSpeed.Launch(physClass, TuneScale.Gearing(ends[0]), out zeroToSixty) & TuneSpeed.Figures(physClass, TuneScale.Gearing(ends[1]), out topMph, out _);
            }
            public readonly int[] bases = new int[6], points = new int[6];
            /// The balance of each slider's two ends: engine left / right, suspension left / right, tires left / right (TuneScale.Ratio).
            public readonly float[] ends = new float[6];
            /// The six columns as shown (percent): ACCEL, TOP SPEED, SOFT, HARD, SLIPPERY, STICKY.
            public float[] Columns() => new[]
            {
                (TuneScale.Gearing(ends[0]) - 1f) * 100f, (1f / TuneScale.Gearing(ends[1]) - 1f) * 100f,
                (TuneScale.Springs(ends[2]) - 1f) * 100f, (TuneScale.Springs(ends[3]) - 1f) * 100f,
                TuneScale.GripShift(ends[4]) * 100f, -TuneScale.GripShift(ends[5]) * 100f,
            };
            internal string Same => string.Join(",", bases) + "+" + string.Join(",", points);
        }
        public sealed class Class { public int key; public string label; public List<Machine> machines = new List<Machine>(); }

        static readonly string[] Attributes = { "engine", "suspension", "tires" };
        static readonly int[] SizeOrder = { 2, 4, 3, 5 };   // MX125cc, MX250f, MX250cc, MX450f

        static string Label(int type, int size)
        {
            if (type == 2 || type == 3)
                switch (size) { case 2: return "125"; case 3: return "250 2T"; case 4: return "250F"; case 5: return "450F"; }
            return OpenGarageData.TypeName(type).ToUpperInvariant();
        }

        /// The most points a model's parts bring to each setting (VehicleModelId -> engine 1 / 2, suspension 1 / 2, tires 1 / 2: the part
        /// of each kind with the highest total). A model without a performance part is not in it.
        public static Dictionary<int, int[]> BestPoints()
        {
            var t = FeTables.Shared;
            if (s_best != null && ReferenceEquals(s_bestOf, t)) return s_best;
            var partPoints = new Dictionary<int, (int attr, int one, int two)>();
            foreach (var part in t.Rows("VehiclePart"))
            {
                var type = FeGarageData.Unique("VehiclePartType", "VehiclePartTypeId", FeTables.I(part, "VehiclePartTypeId"));
                int attr = Array.FindIndex(Attributes, a => string.Equals(FeTables.S(type, "TuningAttribute"), a, StringComparison.OrdinalIgnoreCase));
                if (attr >= 0) partPoints[FeTables.I(part, "VehiclePartId")] = (attr, Math.Max(0, FeTables.I(part, "DefaultTuneAttribute1", 0)), Math.Max(0, FeTables.I(part, "DefaultTuneAttribute2", 0)));
            }
            var best = new Dictionary<int, int[]>();
            foreach (var mp in t.Rows("VehicleModelParts"))
            {
                if (!partPoints.TryGetValue(FeTables.I(mp, "VehiclePartId"), out var p)) continue;
                int model = FeTables.I(mp, "VehicleModelId");
                if (!best.TryGetValue(model, out var b)) best[model] = b = new int[6];
                if (p.one + p.two > b[p.attr * 2] + b[p.attr * 2 + 1]) { b[p.attr * 2] = p.one; b[p.attr * 2 + 1] = p.two; }
            }
            s_best = best; s_bestOf = t;
            return best;
        }
        static Dictionary<int, int[]> s_best; static object s_bestOf;

        /// MAXED OUT: the vehicle has the best performance part of every kind its model offers (engine, suspension, tires). The points of a
        /// setting are exactly what the fitted part of that kind brings (the core keeps their total: rx_ui_profile_tune), so the test is
        /// the total of each pair against the most a part of the model brings. values: the eight PlayerVehicleTuning numbers.
        /// False for a model without an engine part (nothing to tune).
        public static bool MaxedOut(int model, int[] values)
        {
            if (values == null || values.Length < 6 || !BestPoints().TryGetValue(model, out var b) || b[0] + b[1] <= 0) return false;
            for (int a = 0; a < 6; a += 2) if (values[a] + values[a + 1] < b[a] + b[a + 1]) return false;
            return true;
        }

        /// The classes with something to tune, in the garage's order, each with its machines ranked.
        public static List<Class> Classes()
        {
            var t = FeTables.Shared;
            var best = BestPoints();
            var classes = new Dictionary<int, Class>(); var order = new List<(int rank, Class c)>();
            foreach (var v in OpenGarageData.Vehicles().GroupBy(x => x.id).Select(g => g.First()))
            {
                var row = FeGarageData.Unique("VehicleModel", "VehicleModelId", v.id);
                if (row == null || !best.TryGetValue(v.id, out var points) || points.Sum() == 0) continue;
                int size = FeTables.I(row, "VehicleEngineSizeId", 0), key = v.type * 100 + size;
                if (!classes.TryGetValue(key, out var c))
                {
                    classes[key] = c = new Class { key = key, label = Label(v.type, size) };
                    int s = Array.IndexOf(SizeOrder, size);
                    order.Add((OpenGarageData.TypeRank(v.type) * 100 + (s < 0 ? 50 + size : s), c));
                }
                var m = new Machine { title = (v.title ?? "").ToUpperInvariant(), equipped = v.equipped, physClass = TuneSpeed.ClassOf(v.type, size) };
                for (int k = 0; k < 6; k++) { m.bases[k] = FeTables.I(row, "Default" + OuTuneRow.Columns[k], 0); m.points[k] = points[k]; }
                for (int a = 0; a < 6; a += 2)
                {
                    var places = TuneScale.Positions(m.bases[a], m.bases[a + 1], m.points[a], m.points[a + 1]);
                    if (places.Count == 0) continue;
                    m.ends[a] = places[0].ratio; m.ends[a + 1] = places[places.Count - 1].ratio;
                }
                c.machines.Add(m);
            }
            foreach (var c in classes.Values)
            {
                // liveries that tune alike: one line under the name they share
                var lines = new List<Machine>();
                foreach (var g in c.machines.GroupBy(m => (m.title.Split(new[] { ", " }, StringSplitOptions.None)[0], m.Same)))
                {
                    var first = g.First();
                    if (g.Count() > 1) { first.title = g.Key.Item1; first.equipped = g.Any(m => m.equipped); }
                    lines.Add(first);
                }
                c.machines = lines.OrderByDescending(m => Round(m.ends[0] - m.ends[1])).ThenBy(m => Round(m.ends[1])).ThenBy(m => Round(m.ends[5]))
                                  .ThenByDescending(m => Round(m.ends[2] - m.ends[3])).ThenBy(m => m.title, StringComparer.Ordinal).ToList();
            }
            return order.OrderBy(o => o.rank).Select(o => o.c).ToList();
        }
        static double Round(float v) => Math.Round(v, 4);
    }

    public sealed partial class OpenShell
    {
        const float BikeTableMph = 100f, BikeTableSeconds = 5f;   // the full bar of the two measured columns

        /// One column of a machine: its value at the low and at the high end of the slider (lo: MAX ACCELERATION / SOFTEST / MOST SLIPPERY).
        struct BikeTableCell { public float lo, hi, barLo, barHi; public string textLo, textHi; public int better; }

        static string BikeTableSigned(float v)
        {
            string n = Mathf.Abs(v).ToString("0.0", CultureInfo.InvariantCulture);
            return (n == "0.0" ? "" : v < 0f ? "-" : "+") + n + "%";
        }
        static string BikeTableNumber(float v, string format = "0.0") => float.IsNaN(v) ? "—" : v.ToString(format, CultureInfo.InvariantCulture);

        /// "a / b unit": the one the bars show is white, the other one grey.
        static void BikeTablePair(VisualElement parent, string a, string b, string unit, bool showMin)
        {
            var pair = OuUi.Div("ou-btable-pair", parent);
            OuUi.Text(a, showMin ? "ou-btable-on" : "ou-btable-off", pair);
            OuUi.Text("/", "ou-btable-slash", pair);
            OuUi.Text(b, showMin ? "ou-btable-off" : "ou-btable-on", pair);
            if (!string.IsNullOrEmpty(unit)) OuUi.Text(unit, "ou-btable-unit", pair);
        }

        /// The bars change between the columns' MAX values (the start) and their MIN values (l.b = 1).
        void GarageBikeTableToggle()
        {
            var top = GTop; if (top == null || top.kind != GKind.BikeTable || garageBikeTable == null) return;
            top.b = top.b == 1 ? 0 : 1;
            OuSound.Play("LeftRight");
            RebuildGarageLevel(null);
        }

        VisualElement garageBikeTable; Label garageBikeTableStatus;
        readonly List<VisualElement> garageBikeTableHid = new List<VisualElement>();

        /// The table's screen goes (the level under it shows again); the focus is free of it.
        void GarageBikeTableClose()
        {
            if (garageBikeTable == null) return;
            if (_nav.Modal == garageBikeTable) _nav.Modal = null;
            garageBikeTable.RemoveFromHierarchy(); garageBikeTable = null; garageBikeTableStatus = null;
            foreach (var e in garageBikeTableHid) e.style.visibility = StyleKeyword.Null;
            garageBikeTableHid.Clear();
        }

        /// LB / RB (Q / E) on the table: the class before / after the open one.
        void GarageBikeTableStep(int d)
        {
            var top = GTop; if (top == null || top.kind != GKind.BikeTable) return;
            var classes = BikeTable.Classes(); if (classes.Count < 2) return;
            int at = classes.FindIndex(c => c.key == top.a);
            top.a = classes[((at < 0 ? 0 : at) + (d < 0 ? -1 : 1) + classes.Count) % classes.Count].key; top.focus = null;
            OuSound.Play("LeftRight");
            RebuildGarageLevel(null);
        }

        void GarageBikeTableStatus(string text) { if (garageBikeTableStatus != null) garageBikeTableStatus.text = text; }

        /// The level: a screen of its own over the garage (the panel and the stage are behind it). The class chips, then the open class's
        /// machines (l.a: its key; -1: the equipped machine's), each value a bar on one scale for every class and its percentage.
        void GarageBikeTablePage(GLevel l)
        {
            var classes = BikeTable.Classes();
            if (classes.Count == 0) { GarageNote("No machine of this install has tuning to compare."); return; }
            var open = classes.FirstOrDefault(c => c.key == l.a) ?? classes.FirstOrDefault(c => c.machines.Any(m => m.equipped)) ?? classes[0];
            l.a = open.key;
            // one scale for every percentage bar of every class: the largest value any machine reaches
            float scale = Mathf.Max(1f, classes.SelectMany(c => c.machines).SelectMany(m => m.Columns()).Max(v => Mathf.Abs(v)));
            bool measured = open.machines.All(m => m.Measured(out _, out _));
            int launchMph = TuneSpeed.LaunchMph(open.machines[0].physClass);   // (the 125s: 0-45)
            bool showMin = l.b == 1;
            // the columns: what the engine's two ends give where the class was measured (bikes, ATVs), else the gearing; springs; grip
            var heads = new List<(string name, string unit, int group)>();
            if (measured) { heads.Add(("0-" + launchMph + " MPH", "S", 0)); heads.Add(("TOP SPEED", "MPH", 0)); } else heads.Add(("SPEED IN EVERY GEAR", "", 0));
            heads.Add(("SPRINGS + DAMPING", "", 1)); heads.Add(("TIRE GRIP", "", 2));
            BikeTableCell Percent(float lo, float hi) => new BikeTableCell { lo = lo, hi = hi, barLo = Mathf.Abs(lo) / scale, barHi = Mathf.Abs(hi) / scale, textLo = BikeTableSigned(lo), textHi = BikeTableSigned(hi) };
            bool quickAtTop = false;   // the class's quickest standing start is with the engine slider at MAX TOP SPEED
            var cells = open.machines.Select(m =>
            {
                var v = m.Columns(); var c = new List<BikeTableCell>();
                if (measured)
                {
                    float g0 = TuneScale.Gearing(m.ends[0]), g1 = TuneScale.Gearing(m.ends[1]);
                    TuneSpeed.Launch(m.physClass, g0, out float t0); TuneSpeed.Launch(m.physClass, g1, out float t1);
                    TuneSpeed.Figures(m.physClass, g0, out float top0, out _); TuneSpeed.Figures(m.physClass, g1, out float top1, out _);
                    if (t0 > t1) { quickAtTop = true; (t0, t1) = (t1, t0); }   // (MIN is the quicker time, whichever end of the slider gives it)
                    c.Add(new BikeTableCell { lo = t0, hi = t1, barLo = float.IsNaN(t0) ? 0f : t0 / BikeTableSeconds, barHi = float.IsNaN(t1) ? 0f : t1 / BikeTableSeconds, textLo = BikeTableNumber(t0, "0.00"), textHi = BikeTableNumber(t1, "0.00"), better = -1 });   // (times to two decimals)
                    c.Add(new BikeTableCell { lo = top0, hi = top1, barLo = top0 / BikeTableMph, barHi = top1 / BikeTableMph, textLo = BikeTableNumber(top0), textHi = BikeTableNumber(top1), better = 1 });
                }
                else c.Add(Percent((1f / TuneScale.Gearing(m.ends[0]) - 1f) * 100f, v[1]));
                c.Add(Percent(v[2], v[3]));
                c.Add(Percent(-v[4], v[5]));
                return c;
            }).ToList();
            int n = heads.Count;
            // what the gold bar of a column goes by: the quickest time, the highest speed; else the furthest the shown end reaches
            double Score(BikeTableCell c)
            {
                float x = showMin ? c.lo : c.hi;
                if (float.IsNaN(x)) return -1e9;
                return Math.Round(c.better != 0 ? c.better * x : Math.Abs(x), c.better < 0 ? 2 : 1);   // (as shown)
            }

            // the garage's own page is not drawn under the table (its place is kept): the compound shows through the screen instead
            foreach (var e in _layer.Children()) if (e.resolvedStyle.visibility == Visibility.Visible) { e.style.visibility = Visibility.Hidden; garageBikeTableHid.Add(e); }
            var screen = OuUi.Div("ou-btable-screen", _layer); screen.name = "garage-btable";
            var sheet = Resources.Load<StyleSheet>(OuUi.ResourceRoot + "OuTune");
            if (sheet) screen.styleSheets.Add(sheet);
            garageBikeTable = screen; _nav.Modal = screen;

            OuUi.Text("GARAGE  ·  VEHICLE TUNING", "ou-btable-eyebrow", screen);
            OuUi.Text("COMPARISON TABLE", "ou-btable-title", screen);
            OuUi.Text("WHAT EVERY MACHINE REACHES AT THE ENDS OF ITS SLIDERS, BEST EXHAUST, SUSPENSION AND TIRES FITTED  ·  STOCK PHYSICS ONLY: PHYSICS STUDIO CHANGES ARE NOT SHOWN", "ou-btable-sub", screen);

            var chips = OuUi.Div("ou-btable-chips", screen);
            var chipKey = OuUi.Div("ou-btable-key", chips); chipKey.pickingMode = PickingMode.Ignore;
            OuUi.Hints(chipKey, (OuUi.KeyTabs, ""));
            var chipList = new List<VisualElement>();
            foreach (var c in classes)
            {
                var cls = c; string name = "garage-btable-class-" + c.key;
                var chip = OuUi.Button(c.label, "ou-chip ou-btable-chip" + (c == open ? " ou-btable-chip-on" : ""), () =>
                {
                    if (GTop == null || GTop.kind != GKind.BikeTable || GTop.a == cls.key) return;
                    GTop.a = cls.key;
                    RebuildGarageLevel(name);
                }, chips);
                chip.name = name; chipList.Add(chip);
                chip.RegisterCallback<FocusInEvent>(_ =>
                {
                    GarageRowFocused(chip);
                    GarageBikeTableStatus(cls.label + "  ·  " + cls.machines.Count + (cls.machines.Count == 1 ? " MACHINE" : " MACHINES") + (cls == open ? "" : "  ·  " + OuGlyphs.Retarget(OuUi.KeySubmit).ToUpperInvariant() + " TO OPEN"));
                });
            }
            // MIN / MAX, at the right of the classes: which of a column's two values the bars show (Y / F too)
            OuUi.Div("ou-spacer", chips);
            var modeKey = OuUi.Div("ou-btable-key", chips); modeKey.pickingMode = PickingMode.Ignore;
            OuUi.Hints(modeKey, (OuUi.KeyAlt, ""));
            var mode = OuUi.Button(showMin ? "BARS SHOW: MIN" : "BARS SHOW: MAX", "ou-chip ou-btable-chip ou-btable-mode", () => { if (GTop != null) GTop.focus = "garage-btable-mode"; GarageBikeTableToggle(); }, chips);
            mode.name = "garage-btable-mode"; chipList.Add(mode);
            mode.RegisterCallback<FocusInEvent>(_ =>
            {
                GarageRowFocused(mode);
                GarageBikeTableStatus("THE BARS SHOW EACH COLUMN'S " + (showMin ? "MIN" : "MAX") + " VALUE  ·  " + OuGlyphs.Retarget(OuUi.KeySubmit).ToUpperInvariant() + " FOR THE " + (showMin ? "MAX" : "MIN") + " VALUES");
            });
            OuWidgets.LinkRow(chipList);

            var table = OuUi.Div("ou-btable", screen);
            var groups = OuUi.Div("ou-btable-line ou-btable-groups", table);
            OuUi.Text("", "ou-btable-rank", groups); OuUi.Text("", "ou-btable-name", groups);
            for (int g = 0; g < 3; g++)
            {
                int count = heads.Count(h => h.group == g);
                var label = OuUi.Text(OpenGarageData.StatLabel(g), "ou-btable-group", groups);
                label.style.flexGrow = count; label.style.flexBasis = (count - 1) * 14;   // (as wide as its columns: OuTune.uss)
            }
            var head = OuUi.Div("ou-btable-line ou-btable-head", table);
            OuUi.Text("#", "ou-btable-rank", head); OuUi.Text("MACHINE", "ou-btable-name", head);
            for (int k = 0; k < n; k++)
            {
                var cell = OuUi.Div("ou-btable-cell" + (k == 0 || heads[k].group != heads[k - 1].group ? " ou-btable-cell-first" : ""), head);
                OuUi.Text(heads[k].name, "ou-btable-colname", cell);
                BikeTablePair(cell, "MIN", "MAX", null, showMin);
            }
            var list = new ScrollView { name = "garage-btable-rows" };
            list.AddToClassList("ou-btable-rows");
            list.horizontalScrollerVisibility = ScrollerVisibility.Hidden; list.verticalScrollerVisibility = ScrollerVisibility.Auto;
            table.Add(list);

            // the best of each column; no gold where every machine has the same
            var bestOf = new double[n]; var differs = new bool[n];
            for (int k = 0; k < n; k++)
            {
                var all = cells.Select(c => Score(c[k])).ToList();
                bestOf[k] = all.Max(); differs[k] = all.Min() < bestOf[k];
            }
            string first = null, mine = null;
            for (int i = 0; i < open.machines.Count; i++)
            {
                var m = open.machines[i]; var v = cells[i];
                var row = OuUi.Item(OuUi.Div("ou-btable-line ou-btable-row" + (m.equipped ? " ou-btable-mine" : ""), list.contentContainer), null);
                row.name = "garage-btable-row-" + i;
                first ??= row.name; if (m.equipped) mine = row.name;
                OuUi.Text((i + 1).ToString(), "ou-btable-rank", row);
                var name = OuUi.Div("ou-btable-name", row);
                OuUi.Text(m.title, "ou-btable-machine", name).enableRichText = false;
                if (m.equipped) OuUi.Text("YOUR RIDE", "ou-btable-yours", name);
                for (int k = 0; k < n; k++)
                {
                    bool best = differs[k] && Score(v[k]) >= bestOf[k];
                    var cell = OuUi.Div("ou-btable-cell" + (k == 0 || heads[k].group != heads[k - 1].group ? " ou-btable-cell-first" : "") + (best ? " ou-btable-best" : ""), row);
                    var fill = OuUi.Div("ou-btable-fill", OuUi.Div("ou-btable-track", cell));
                    fill.style.width = Length.Percent(Mathf.Clamp((showMin ? v[k].barLo : v[k].barHi) * 100f, 0f, 100f));
                    BikeTablePair(cell, v[k].textLo, v[k].textHi, heads[k].unit, showMin);
                }
                row.Query<VisualElement>().ForEach(e => { if (e != row) e.pickingMode = PickingMode.Ignore; });
                row.RegisterCallback<FocusInEvent>(_ =>
                {
                    GarageRowFocused(row);
                    OuUi.ScrollToFocused(list, row);   // (five rows show; the rest scroll)
                    GarageBikeTableStatus(m.title + (m.equipped ? "  ·  YOUR RIDE" : "") + "  ·  " + string.Join("  ·  ", Enumerable.Range(0, 3).Select(a =>
                        OpenGarageData.StatLabel(a) + " " + m.bases[a * 2] + " / " + m.bases[a * 2 + 1] + " + " + (m.points[a * 2] + m.points[a * 2 + 1]) + " POINTS")));
                });
            }
            if (l.focus == null) l.focus = mine ?? first;   // the page opens on the machine ridden

            garageBikeTableStatus = OuUi.Text("", "ou-btable-status", screen); garageBikeTableStatus.enableRichText = false;
            // the legend, a line each, right under the table
            var legend = OuUi.Div("ou-btable-legend", screen);
            void Line(string term, string text)
            {
                var line = OuUi.Div("ou-btable-legend-line", legend);
                OuUi.Text(term, "ou-btable-term", line); OuUi.Text(text, "ou-btable-meaning", line);
            }
            Line("MIN / MAX", "A column's value at the low end and at the high end of its slider. The bars show the white one: " + OuGlyphs.Retarget(OuUi.KeyAlt).ToUpperInvariant() + " or BARS SHOW changes it.");
            if (measured)
            {
                Line("0-" + launchMph + " MPH", "Time from a standstill: the quickest (MIN) and the slowest (MAX) the engine slider gives." + (quickAtTop ? " On this class the quickest is at MAX TOP SPEED." : ""));
                Line("TOP SPEED", "Speed on flat ground. MIN: the engine slider at MAX ACCELERATION. MAX: at MAX TOP SPEED.");
            }
            else Line("GEARING", "This class was not measured: the speed in every gear against the middle of the engine slider, at MAX ACCELERATION and at MAX TOP SPEED.");
            Line("SPRINGS", "Springs and damping against the middle of the slider. MIN: at SOFTEST. MAX: at HARDEST.");
            Line("GRIP", "Tire grip against the middle of the slider. MIN: at MOST SLIPPERY. MAX: at STICKIEST.");
            Line("GOLD BAR", "The best of the class in that column. The order of the machines does not change: the widest engine range first.");
            Line("STOCK PHYSICS", measured ? "Times and speeds were measured on the stock physics. They never change with a PHYSICS STUDIO config."
                                           : "Every value is for the stock physics. They never change with a PHYSICS STUDIO config.");
        }
    }
}
