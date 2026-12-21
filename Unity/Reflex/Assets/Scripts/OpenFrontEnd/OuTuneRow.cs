// One tuning row of GARAGE > VEHICLE > VEHICLE TUNING and of the race pause's TUNING: what the setting does, at a glance.
//
//   ENGINE          TOP SPEED 75.1 MPH  ·  0-60 3.8 S                MORE TOP SPEED
//   ‹  ACCELERATION  ━━━━━━━━━━━|━━━━━●━━━━  TOP SPEED  ›
//      40                                       50
//
// ACCURATE TUNING (OpenReflex/TuneScale.cs): the slider of engine / suspension / tires is the list of the point splits the vehicle can reach,
// in the order of what they really do (the original's balance formula is not in the order of the points), and the thumb sits where that
// balance is between the strongest one of each side. A step toward an end is always stronger, the end is the strongest. The line in the
// middle of the head says what the setting does in the simulation (the factor on the gear ratios, on the springs and damping, the shift
// of the tyre grip scale, the brake / steering response time). The engine row of a MAXED OUT vehicle (the best engine, suspension and tire
// parts its model offers) says instead how fast that is: its top speed and its 0-60 mph time on flat ground at this setting, as measured
// in the simulation (OpenReflex/TuneSpeed.cs); any other vehicle keeps the gearing numbers (GEARING -3.3 %  ·  SPEED IN GEAR +3.4 %).
// The ends are the game's own words for the two sides (STR_TUNE_ENGINE1 / 2 "Acceleration" / "Top Speed", SUSPENSION1 / 2 "Soft" / "Hard",
// TIRES1 / 2 "Slippery" / "Sticky", BRAKING_LOW / HIGH "Soft" / "Hard", STEERING_LOW / HIGH "Slow" / "Quick"); the thumb sits where the
// setting is between them (the tick: where both sides are equal), the side it leans to is lit, and the verdict on the right says it in words
// (BALANCED, MORE TOP SPEED, MAX TOP SPEED; STANDARD / HARD for braking and steering). RIGHT always moves toward the right-hand end.
//   engine / suspension / tires: the equipped performance part's bonus points move between the two values (the total stays, 5 points a
//     step); the ends show each value (the model's default + its points, of 100). Stock parts bring no points: the row says so (its
//     thumb then shows the stock balance on the whole scale, which is rarely dead even).
//   braking / steering: 0 / 50 / 100, the original's three steps.
using System;
using System.Collections.Generic;
using System.Globalization;
using Reflex.Port.Content;
using Reflex.Port.FrontEnd;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed class OuTuneRow
    {
        public static readonly string[] Columns = { "Engine1", "Engine2", "Suspension1", "Suspension2", "Tire1", "Tire2", "Braking", "Steering" };
        static readonly string[] Keys = { "ENGINE", "SUSPENSION", "TIRES", "BRAKING", "STEERING" };
        static readonly (string low, string high)[] Fallback = { ("ACCELERATION", "TOP SPEED"), ("SOFT", "HARD"), ("SLIPPERY", "STICKY"), ("SOFT", "HARD"), ("SLOW", "QUICK") };

        public readonly VisualElement row;
        public readonly int index;
        readonly int[] values;
        readonly Dictionary<string, object> modelRow;
        readonly Label verdict, effect, lowName, highName, lowValue, highValue, leftArrow, rightArrow;
        readonly VisualElement track, mid, fill, thumb;
        /// After a step that changed the values (save them); refused: a step that could not be made (why, for the status line).
        public Action changed;
        public Action<string> refused;

        public bool Split => index < 3;
        public string Name => OpenGarageData.StatLabel(index);
        public string LowEnd => End(index < 3 ? "STR_TUNE_" + Keys[index] + "1" : "STR_TUNE_" + Keys[index] + "_LOW", Fallback[index].low);
        public string HighEnd => End(index < 3 ? "STR_TUNE_" + Keys[index] + "2" : "STR_TUNE_" + Keys[index] + "_HIGH", Fallback[index].high);
        /// What the setting is for, in words (the stage's card on VEHICLE TUNING). The engine's is our own: the original's text promises
        /// acceleration from a dead stop, and the measured runs (OpenReflex/TuneSpeed.cs) show the launch hardly moving while the top
        /// speed does. The other rows keep the original's text.
        public string Description => index == 0 ? EngineDescription
            : OpenContent.Str("STR_TUNE_" + OpenGarageData.StatNames[index].ToUpperInvariant() + "_DESCRIPTION", "");
        const string EngineDescription =
            "This slider changes your gearing. Every gear gets shorter toward ACCELERATION and taller toward TOP SPEED.\n\n"
            + "Top speed is what really changes. Taller gearing adds several mph on a long straight; shorter gearing takes them away.\n\n"
            + "Launches barely change. The gearbox always picks the strongest gear, so 0-60 moves by about a tenth of a second across the whole slider.\n\n"
            + "Toward ACCELERATION each gear pulls harder at the rear wheel and you shift sooner. Toward TOP SPEED each gear runs longer before the shift.";
        static string End(string key, string fallback) { string s = OpenContent.Str(key, null); return string.IsNullOrEmpty(s) || s.StartsWith("STR_") ? fallback : s.ToUpperInvariant(); }

        int Base(int k) => FeTables.I(modelRow, "Default" + Columns[k], 0);

        /// values: the eight PlayerVehicleTuning numbers (changed in place); modelRow: the VehicleModel row (its Default* values).
        public OuTuneRow(VisualElement parent, string name, string extraClass, int index, int[] values, Dictionary<string, object> modelRow)
        {
            this.index = index; this.values = values; this.modelRow = modelRow;
            var sheet = Resources.Load<StyleSheet>(OuUi.ResourceRoot + "OuTune");
            row = OuUi.Item(OuUi.Div("mxa-row ou-tune2-row ou-tune2" + (string.IsNullOrEmpty(extraClass) ? "" : " " + extraClass), parent), null);
            if (sheet) row.styleSheets.Add(sheet);
            row.name = name;
            var head = OuUi.Div("ou-tune2-head", row);
            OuUi.Text(Name, "mxa-row-label ou-tune2-name", head);
            effect = OuUi.Text("", "ou-tune2-effect", head); effect.pickingMode = PickingMode.Ignore;
            verdict = OuUi.Text("", "ou-tune2-verdict", head);
            var line = OuUi.Div("ou-tune2-line", row);
            leftArrow = OuUi.Text("‹", "mxa-arrow ou-tune2-arrow", line);
            var low = OuUi.Div("ou-tune2-end ou-tune2-end-low", line);
            lowName = OuUi.Text(LowEnd, "ou-tune2-end-name", low); lowValue = OuUi.Text("", "ou-tune2-end-value", low);
            track = OuUi.Div("ou-tune2-track", line);
            mid = OuUi.Div("ou-tune2-mid", track);
            fill = OuUi.Div("ou-tune2-fill", track);
            thumb = OuUi.Div("ou-tune2-thumb", track);
            var high = OuUi.Div("ou-tune2-end ou-tune2-end-high", line);
            highName = OuUi.Text(HighEnd, "ou-tune2-end-name", high); highValue = OuUi.Text("", "ou-tune2-end-value", high);
            rightArrow = OuUi.Text("›", "mxa-arrow ou-tune2-arrow", line);
            foreach (var e in new VisualElement[] { head, line, low, high, track, mid, fill, thumb }) e.pickingMode = PickingMode.Ignore;
            leftArrow.pickingMode = rightArrow.pickingMode = PickingMode.Position;
            leftArrow.RegisterCallback<ClickEvent>(e => { Step(-1); e.StopPropagation(); });
            rightArrow.RegisterCallback<ClickEvent>(e => { Step(+1); e.StopPropagation(); });
            var item = (OuNavItem)row.userData;
            item.adjust = d => Step(d);
            item.submit = () => Step(AtRightEnd ? -2 : +1);   // A / Enter: one step right (at the right end: back to the left)
            Draw();
        }

        /// A split row's balance now (TuneScale.Ratio: above 0 leans to the left end), 0 where the pair has none.
        public float Ratio()
        {
            if (!Split) return 0f;
            int a = index * 2; float r = TuneScale.RatioOf(Base(a), Base(a + 1), values[a], values[a + 1]);
            return float.IsNaN(r) ? 0f : r;
        }
        /// A split row's positions, the left end first (TuneScale.Positions: the reachable splits in the order of their balance).
        List<TuneScale.Split> Places() { int a = index * 2; return TuneScale.Positions(Base(a), Base(a + 1), values[a], values[a + 1]); }
        /// The balances of the slider's two ends (left, right). A row that cannot move: the whole scale (+1 .. -1), so its thumb shows the stock balance.
        (float left, float right) Span()
        {
            var places = Places();
            return places.Count < 2 ? (1f, -1f) : (places[0].ratio, places[places.Count - 1].ratio);
        }
        float At(float ratio) { var (left, right) = Span(); return left <= right ? 0.5f : Mathf.Clamp01((left - ratio) / (left - right)); }

        /// Where the setting sits between its two ends (0 the left end, 1 the right end): a split row by its real balance.
        public float Position() => Split ? At(Ratio()) : Mathf.Clamp01(values[index + 3] / 100f);
        /// The row is at its left / right end (a split row: the strongest setting of that side the vehicle has; false when it cannot move).
        public bool AtLeftEnd { get { if (!Split) return values[index + 3] <= 0; var places = Places(); return places.Count > 1 && Where(places) == 0; } }
        public bool AtRightEnd { get { if (!Split) return values[index + 3] >= 100; var places = Places(); return places.Count > 1 && Where(places) == places.Count - 1; } }
        bool CanMove => !Split || Places().Count > 1;
        int Where(List<TuneScale.Split> places) { int a = index * 2; return TuneScale.IndexOf(places, Base(a), Base(a + 1), values[a], values[a + 1]); }
        public bool Locked => Split && values[index * 2] + values[index * 2 + 1] == 0;
        /// Where neither side is leaned to (the centre mark): a split row's balance of 0 (an end when it is out of reach).
        public float Even() => Split ? At(0f) : 0.5f;
        /// The side the setting leans to: -1 the left end, +1 the right end, 0 even (split rows: by their balance; the others: by STANDARD).
        public int Lean()
        {
            if (!Split) return Math.Sign(values[index + 3] - 50);
            float r = Ratio();
            return Mathf.Abs(r) < 0.0005f ? 0 : r > 0f ? -1 : +1;
        }
        static string Percent(float factor) => (factor >= 1f ? "+" : "-") + Mathf.Abs((factor - 1f) * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " %";
        /// The engine row's gearing in numbers (the factor on the gear ratios, and what it does to the speed in every gear).
        public string GearingText() { float g = TuneScale.Gearing(Ratio()); return "GEARING " + Percent(g) + "  ·  SPEED IN GEAR " + Percent(1f / g); }
        /// TOP SPEED AND 0-60 (OpenReflex/TuneSpeed.cs: measured on flat ground, flat out from a standstill): the engine row's numbers for the
        /// setting it is on. Only for a vehicle that is MAXED OUT (BikeTable.MaxedOut: the best engine, suspension and tire parts its model
        /// offers, the state the numbers were measured in) on the original physics (no PHYSICS STUDIO config in use); false otherwise.
        int launchMph = 60;
        public bool SpeedFigures(out float topMph, out float zeroToSixty)
        {
            topMph = zeroToSixty = float.NaN;
            if (index != 0 || modelRow == null) return false;
            string physics = PhysicsLibrary.ActiveId;
            if (!string.IsNullOrEmpty(physics) && physics != "preset-original") return false;
            if (!BikeTable.MaxedOut(FeTables.I(modelRow, "VehicleModelId", -1), values)) return false;
            int cls = TuneSpeed.ClassOf(FeTables.I(modelRow, "VehicleTypeId", -1), FeTables.I(modelRow, "VehicleEngineSizeId", -1));
            launchMph = TuneSpeed.LaunchMph(cls);   // (the 125s: 0-45)
            return TuneSpeed.Figures(cls, TuneScale.Gearing(Ratio()), out topMph, out _) && TuneSpeed.Launch(cls, TuneScale.Gearing(Ratio()), out zeroToSixty);
        }
        /// The line for the status bar after a step: what the setting does in the simulation (the engine: its gearing, which the row's
        /// head gives up for the top speed and the 0-60 time on a maxed-out vehicle).
        public string Detail() => index == 0 ? GearingText() : Effect();
        /// What the setting does, in numbers (the row's head).
        public string Effect()
        {
            float r = Ratio();
            switch (index)
            {
                case 0: return SpeedFigures(out float top, out float t60) ? TuneSpeed.Text(top, t60, launchMph) : GearingText();
                case 1: return "SPRINGS + DAMPING " + Percent(TuneScale.Springs(r));
                case 2:
                {
                    float shift = TuneScale.GripShift(r);
                    return Mathf.Abs(shift) < 0.00005f ? "GRIP SCALE UNCHANGED"
                        : "GRIP SCALE " + Mathf.Abs(shift * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " % TOWARD " + (shift > 0f ? LowEnd : HighEnd);
                }
                default:
                {
                    float f = TuneScale.Response(values[index + 3]);
                    return "RESPONSE TIME x" + f.ToString("0.00", CultureInfo.InvariantCulture) + (f < 1f ? "  ·  QUICKER" : f > 1f ? "  ·  SLOWER" : "");
                }
            }
        }
        static readonly (string moreLow, string moreHigh, string mostLow, string mostHigh)[] Words =
        {
            ("MORE ACCELERATION", "MORE TOP SPEED", "MAX ACCELERATION", "MAX TOP SPEED"),
            ("SOFTER", "HARDER", "SOFTEST", "HARDEST"),
            ("MORE SLIPPERY", "STICKIER", "MOST SLIPPERY", "STICKIEST"),
        };

        /// d > 0: toward the right-hand end (d = -2: all the way back to the left).
        public void Step(int d)
        {
            if (d == -2)
            {
                bool any = false;
                while (Split ? Move(-1) : values[index + 3] > 0 && SetLevel(values[index + 3] - 50)) any = true;
                if (any) { Draw(); changed?.Invoke(); }
                return;
            }
            bool ok = Split ? Move(Math.Sign(d)) : SetLevel(values[index + 3] + Math.Sign(d) * 50);
            if (!ok)
            {
                refused?.Invoke(Locked ? ("NO " + Name + " POINTS: FIT A PERFORMANCE PART (CUSTOMIZE VEHICLE) TO TUNE IT")
                                       : (Name + " IS ALREADY AT " + (d > 0 ? HighEnd : LowEnd)));
                OuSound.Play("Locked"); return;
            }
            Draw(); changed?.Invoke();
        }
        bool Move(int toRight)
        {
            // toward the right end: the next split in the order of the balance (not of the points: TuneScale)
            int a = index * 2; var places = Places(); int at = Where(places), next = at + toRight;
            if (at < 0 || next < 0 || next >= places.Count) return false;
            values[a] = places[next].one; values[a + 1] = places[next].two; return true;
        }
        bool SetLevel(int v)
        {
            v = Mathf.Clamp(v, 0, 100);
            if (v == values[index + 3]) return false;
            values[index + 3] = v; return true;
        }

        /// The verdict in words.
        public string Verdict()
        {
            if (Locked) return "STOCK PART · NO POINTS";
            if (!Split) { float at = Position(); return at < 0.25f ? LowEnd : at > 0.75f ? HighEnd : End("STR_TUNE_" + Keys[index] + "_MID", "STANDARD"); }
            var w = Words[index];
            if (AtLeftEnd) return w.mostLow;   // as far as it goes: the strongest the vehicle has
            if (AtRightEnd) return w.mostHigh;
            int lean = Lean();
            return lean < 0 ? w.moreLow : lean > 0 ? w.moreHigh : "BALANCED";
        }

        public void Draw()
        {
            float p = Position();
            thumb.style.left = Length.Percent(p * 100f);
            float even = Even(); mid.style.left = Length.Percent(even * 100f);
            float from = Mathf.Min(p, even), to = Mathf.Max(p, even);   // the lit part: from the even mark to the thumb
            fill.style.left = Length.Percent(from * 100f); fill.style.width = Length.Percent((to - from) * 100f);
            verdict.text = Verdict(); effect.text = Effect();
            if (Split)
            {
                int a = index * 2;
                lowValue.text = (Base(a) + values[a]).ToString(); highValue.text = (Base(a + 1) + values[a + 1]).ToString();
            }
            else { lowValue.text = ""; highValue.text = ""; }
            lowValue.style.display = highValue.style.display = Split ? DisplayStyle.Flex : DisplayStyle.None;
            row.EnableInClassList("ou-tune2-locked", Locked);
            int side = Locked ? 0 : Lean();
            lowName.parent.EnableInClassList("ou-tune2-end-on", side < 0);
            highName.parent.EnableInClassList("ou-tune2-end-on", side > 0);
            leftArrow.EnableInClassList("ou-tune2-arrow-off", !CanMove || AtLeftEnd);
            rightArrow.EnableInClassList("ou-tune2-arrow-off", !CanMove || AtRightEnd);
        }
    }
}
