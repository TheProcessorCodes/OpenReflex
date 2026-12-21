using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Reflex.Port.RxCore.Tests
{
    /// TUNING SLOTS (OpenFrontEnd/TuningSlots.cs): a slot keeps where each slider sits between its ends, so one slot loads on every vehicle.
    public class TuningSlotsTests
    {
        // TuningSlots lives in Assembly-CSharp; Capture / Apply are pure (no save is read).
        static int[] Call(string name, params object[] args)
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Reflex.Port.OpenFrontEnd.TuningSlots")).First(t => t != null);
            return (int[])type.GetMethod(name, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        }
        static int[] Capture(int[] values, int[] bases) => Call("Capture", values, bases);
        static int[] Apply(int[] setting, int[] values, int[] bases) => Call("Apply", setting, values, bases);

        static readonly int[] Even = { 50, 50, 50, 50, 50, 50 };

        [Test] public void CaptureKeepsWhereEachSliderSits()
        {
            // engine 20 / 10 of 30 points: the second of the 7 places by effect (25/5, 20/10, 30/0, 15/15, 0/30, 10/20, 5/25: the game's
            // formula makes 30/0 weaker than 25/5), suspension stock (no points), tires even (the middle place)
            CollectionAssert.AreEqual(new[] { 167, -1, 500, 50, 100 }, Capture(new[] { 20, 10, 0, 0, 15, 15, 50, 100 }, Even));
        }

        [Test] public void LoadingOnTheSameVehicleGivesTheSameNumbersBack()
        {
            var saved = new[] { 20, 10, 0, 0, 15, 15, 50, 100 };
            var slot = Capture(saved, Even);
            CollectionAssert.AreEqual(saved, Apply(slot, saved, Even));
            CollectionAssert.AreEqual(saved, Apply(slot, new[] { 0, 30, 0, 0, 30, 0, 0, 0 }, Even));   // the same parts, tuned another way
        }

        [Test] public void LoadingOnAnotherVehicleKeepsItsPointsAndItsLimits()
        {
            // 60 engine points on a model whose own values are 80 / 50: the left value can hold 10 .. 20 of them
            var loaded = Apply(new[] { 333, -1, 500, 0, 100 }, new[] { 10, 50, 40, 0, 0, 0, 50, 50 }, new[] { 80, 50, 50, 50, 50, 50 });
            CollectionAssert.AreEqual(new[] { 15, 45 }, loaded.Take(2));          // a third of the way, on the 5 point step
            CollectionAssert.AreEqual(new[] { 40, 0 }, loaded.Skip(2).Take(2));   // the slot does not set the suspension: as it was
            CollectionAssert.AreEqual(new[] { 0, 0 }, loaded.Skip(4).Take(2));    // no tire points here: nothing to move
            CollectionAssert.AreEqual(new[] { 0, 100 }, loaded.Skip(6));
        }

        [Test] public void TheEndsAreTheEndsOnEveryVehicle()
        {
            var v = new[] { 10, 20, 0, 0, 0, 0, 50, 50 };
            // the ends are the strongest settings, not the most points: 25 / 5 leans further than 30 / 0 (ratio 0.67 against 0.23)
            CollectionAssert.AreEqual(new[] { 25, 5 }, Apply(new[] { 0, -1, -1, 50, 50 }, v, Even).Take(2));      // all the way left
            CollectionAssert.AreEqual(new[] { 5, 25 }, Apply(new[] { 1000, -1, -1, 50, 50 }, v, Even).Take(2));   // all the way right
        }

        [Test] public void AStepThatDoesNotFitStaysInsideTheRange()
        {
            // 12 / 18 is off the 5 point grid: the left end is 27 / 3 (32 would pass the 30 points there are)
            CollectionAssert.AreEqual(new[] { 27, 3 }, Apply(new[] { 0, -1, -1, 50, 50 }, new[] { 12, 18, 0, 0, 0, 0, 50, 50 }, Even).Take(2));
        }

        [Test] public void AnUnreadableSlotChangesNothing()
        {
            var v = new[] { 10, 20, 5, 5, 0, 0, 50, 100 };
            CollectionAssert.AreEqual(v, Apply(new int[0], v, Even));
            CollectionAssert.AreEqual(v, Apply(new[] { -1, -1, -1, 7, -1 }, v, Even));   // braking / steering only take 0 / 50 / 100
        }

        // ---------------------------------------------------------------------------------------------------- OWN TUNES (per vehicle)

        static Type Slots => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Reflex.Port.OpenFrontEnd.TuningSlots")).First(t => t != null);
        static Type Nested(string name) => Slots.GetNestedType(name, BindingFlags.Public | BindingFlags.NonPublic);
        static object Static(string name, params object[] args) => Slots.GetMethod(name, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        static object F(object o, string field) => o.GetType().GetField(field).GetValue(o);
        static void F(object o, string field, object v) => o.GetType().GetField(field).SetValue(o, v);
        static System.Collections.IList NewList(string type) => (System.Collections.IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(Nested(type)));
        static object Slot(string name, params int[] setting) { var s = Activator.CreateInstance(Nested("Slot")); F(s, "name", name); F(s, "setting", setting); F(s, "saved", 7L); return s; }
        /// The shared five (a Set: the store's own class is private, an own set has the same fields): TUNE A .. E, tune n's engine at n * 100.
        static object Shared(int active, int version = 2)
        {
            var set = Activator.CreateInstance(Nested("VehicleSet")); var slots = NewList("Slot");
            for (int i = 0; i < 5; i++) slots.Add(Slot("TUNE " + (char)('A' + i), i * 100, -1, 500, 50, 50));
            F(set, "slots", slots); F(set, "active", active); F(set, "version", version);
            return set;
        }
        static bool Toggle(object shared, System.Collections.IList sets, string key, string label, bool on) => (bool)Static("Toggle", shared, sets, key, label, on);
        static object Find(System.Collections.IList sets, string key) => Static("Find", sets, key);
        static string NameOf(object set, int i) => (string)F(((System.Collections.IList)F(set, "slots"))[i], "name");
        static int[] SettingOf(object set, int i) => (int[])F(((System.Collections.IList)F(set, "slots"))[i], "setting");

        [Test] public void DefaultNamesAreTheLabelAndTheNumber()
        {
            CollectionAssert.AreEqual(new[] { "KTM 450 1", "KTM 450 2", "KTM 450 3", "KTM 450 4", "KTM 450 5" }, (string[])Static("DefaultNames", "KTM 450"));
            // a long label is cut so the number always fits the 20 characters
            var names = (string[])Static("DefaultNames", "MONSTER ENERGY KAWASAKI 450");
            Assert.AreEqual("MONSTER ENERGY KAW 1", names[0]);
            Assert.IsTrue(names.All(n => n.Length <= 20) && names[4].EndsWith(" 5"));
            Assert.AreEqual("PRO LITE TRUCK 5", ((string[])Static("DefaultNames", "pro lite truck"))[4]);   // (upper case, as a typed name)
            Assert.AreEqual("TUNE 1", ((string[])Static("DefaultNames", ""))[0]);
        }

        [Test] public void LabelsAreTheBrandAndTheEngineSize()
        {
            Assert.AreEqual("KTM 450", Static("MakeLabel", "KTM", "KTM 450 SX-F", 450));
            Assert.AreEqual("DAKAMUTO 450", Static("MakeLabel", "Dakamuto", "Dakamuto 450F", 450));
            Assert.AreEqual("FORD F-150", Static("MakeLabel", "Ford", "F-150", 0));            // no size (a truck): the brand and the name
            Assert.AreEqual("FORD RAPTOR", Static("MakeLabel", "Ford", "Ford Raptor", 0));     // (the name alone when it starts with the brand)
            Assert.AreEqual("BLAZE 250F", Static("MakeLabel", null, "Blaze 250F", 250));       // no brand: the name
            // the game's own machines (a model per livery: the livery is left out) and an Untamed truck (brand and name too long: the name)
            Assert.AreEqual("RAVEN 660", Static("MakeLabel", "Raven", Static("WithoutLivery", "Raven CLAW, Rainbow"), 660));
            Assert.AreEqual("DAKUMOTO SPARK 4X2", Static("MakeLabel", "Dakumoto", Static("WithoutLivery", "Dakumoto Spark 4x2, Flames"), 0));
            Assert.AreEqual("BURST 600", Static("MakeLabel", "Burst", Static("WithoutLivery", "Burst 600, Circle"), 0));
            Assert.AreEqual("RED, WHITE & BOLD", Static("MakeLabel", "Team THQ", "Red, White & Bold", 0));   // (a mod's own name keeps its comma)
            Assert.AreEqual("RS SPORT", Static("MakeLabel", "Team Rainbow Studios", "RS Sport", 0));
            Assert.AreEqual(450, Static("Displacement", "MX450f"));
            Assert.AreEqual(450, Static("Displacement", "ATV450f"));
            Assert.AreEqual(660, Static("Displacement", "UTV660cc"));
            Assert.AreEqual(125, Static("Displacement", "MX125cc"));
            Assert.AreEqual(50, Static("Displacement", "50CC"));
            Assert.AreEqual(650, Static("Displacement", "650"));
            foreach (var none in new[] { "Pro2V8", "SuperBuggy16V", "ProLiteLS7", "Undefined", "", null }) Assert.AreEqual(0, Static("Displacement", none), none);
        }

        [Test] public void TheFirstOptInCopiesTheSharedTunesWithTheLabelsNames()
        {
            var shared = Shared(2); var sets = NewList("VehicleSet");
            Assert.IsTrue(Toggle(shared, sets, "m11", "KTM 450", true), "made by this call");
            var own = Find(sets, "m11");
            Assert.IsTrue((bool)F(own, "on")); Assert.AreEqual(2, F(own, "active"), "the number selected carries over");
            Assert.AreEqual("KTM 450 3", NameOf(own, 2)); Assert.AreEqual("KTM 450", F(own, "label"));
            CollectionAssert.AreEqual(SettingOf(shared, 4), SettingOf(own, 4));
            Assert.AreNotSame(SettingOf(shared, 4), SettingOf(own, 4), "a copy, not the shared tune's array");
            Assert.AreEqual("TUNE C", NameOf(shared, 2), "the shared names stay");
        }

        [Test] public void OptingOutKeepsTheSetAndOptingInBringsItBack()
        {
            var shared = Shared(0); var sets = NewList("VehicleSet");
            Toggle(shared, sets, "m11", "KTM 450", true);
            var own = Find(sets, "m11");
            F(own, "active", 3); SettingOf(own, 3)[0] = 999; F(((System.Collections.IList)F(own, "slots"))[3], "name", "MUD");   // ridden on tune 4, changed and renamed
            Assert.IsFalse(Toggle(shared, sets, "m11", "KTM 450", false));
            Assert.AreEqual(1, sets.Count, "nothing is deleted"); Assert.IsFalse((bool)F(own, "on"));
            Assert.AreEqual(3, F(shared, "active"), "off: the shared five on the number selected");
            F(shared, "active", 1);   // shared tune 2 ridden meanwhile
            Assert.IsFalse(Toggle(shared, sets, "m11", "OTHER", true), "no new copy");
            Assert.AreSame(own, Find(sets, "m11"));
            Assert.AreEqual(1, F(own, "active"), "on again: tune 2, the number selected");
            Assert.AreEqual("MUD", NameOf(own, 3)); Assert.AreEqual(999, SettingOf(own, 3)[0]);
            Assert.AreEqual(300, SettingOf(shared, 3)[0], "the shared tune was never changed by it");
        }

        [Test] public void OtherVehiclesAndNoVehicleKeepTheSharedTunes()
        {
            var shared = Shared(4); var sets = NewList("VehicleSet");
            Toggle(shared, sets, "m11", "KTM 450", true);
            Assert.IsNull(Static("Current", sets, "m12"), "another model rides the shared five");
            Assert.IsNull(Find(sets, "m12"));
            Assert.IsNotNull(Static("Current", sets, "m11"));
            Assert.IsFalse(Toggle(shared, sets, null, "X", true)); Assert.AreEqual(1, sets.Count, "no vehicle at hand: nothing");
            Assert.IsFalse(Toggle(shared, sets, "m12", "X", false)); Assert.AreEqual(1, sets.Count, "off without a set: nothing made");
            Assert.AreEqual(4, F(shared, "active"));
        }

        [Test] public void ARefusedSwitchIsUndoneWithBothNumbers()
        {
            // shared on tune 2, the KTM's own on tune 5; ALL VEHICLES pressed, the profile refuses the tune: everything as it was
            var shared = Shared(1); var sets = NewList("VehicleSet");
            Toggle(shared, sets, "m28", "KTM 450", true); var own = Find(sets, "m28"); F(own, "active", 4);
            var undo = Static("Snapshot", shared, sets, "m28");
            Toggle(shared, sets, "m28", "KTM 450", false);
            Assert.AreEqual(4, F(shared, "active"), "(the switch carried tune 5 over)");
            Static("Restore", undo, shared, sets);
            Assert.AreEqual(1, F(shared, "active"), "the shared number back"); Assert.AreEqual(4, F(own, "active"));
            Assert.IsTrue((bool)F(own, "on")); Assert.AreEqual(1, sets.Count);
            // a refused first opt-in: the five it made (never ridden) go again, the shared number stays
            var undo2 = Static("Snapshot", shared, sets, "m11");
            Assert.IsTrue(Toggle(shared, sets, "m11", "BLAZE 250", true));
            Static("Restore", undo2, shared, sets);
            Assert.IsNull(Find(sets, "m11")); Assert.AreEqual(1, sets.Count); Assert.AreEqual(1, F(shared, "active"));
            // a refused opt-in again of kept five: they stay, off, on their own number
            Toggle(shared, sets, "m28", "KTM 450", false); F(own, "active", 2); F(shared, "active", 0);
            var undo3 = Static("Snapshot", shared, sets, "m28");
            Toggle(shared, sets, "m28", "KTM 450", true); Static("Restore", undo3, shared, sets);
            Assert.AreSame(own, Find(sets, "m28")); Assert.IsFalse((bool)F(own, "on")); Assert.AreEqual(2, F(own, "active")); Assert.AreEqual(0, F(shared, "active"));
        }

        [Test] public void AModelChoiceOnlyMattersWithOwnTunesOn()
        {
            var shared = Shared(0); var sets = NewList("VehicleSet");
            Assert.IsFalse((bool)Static("AnyOnOf", sets, 14), "no own tunes: a MODEL change does nothing");
            Toggle(shared, sets, "m14:AliveBikes/650", "MX VS ATV 650", true);
            Assert.IsTrue((bool)Static("AnyOnOf", sets, 14)); Assert.IsFalse((bool)Static("AnyOnOf", sets, 1), "(model 1, not 14's prefix)");
            Toggle(shared, sets, "m14:AliveBikes/650", "MX VS ATV 650", false);
            Assert.IsFalse((bool)Static("AnyOnOf", sets, 14), "kept but off: as without");
            Toggle(shared, sets, "m14", "DAKUMOTO 450", true);
            Assert.IsTrue((bool)Static("AnyOnOf", sets, 14));
        }

        [Test] public void TheSavesKeepTheirFormat()
        {
            // "Garage.TuningSlots" is read by the released game into its own Store: the same three fields, nothing added
            var store = Activator.CreateInstance(Nested("Store"));
            Assert.AreEqual("{\"version\":2,\"active\":0,\"slots\":[]}", UnityEngine.JsonUtility.ToJson(store));
            // "Garage.TuningSlots.Vehicles": the sets with the fields of the shared five and their own, read back as written
            var shared = Shared(3); var vehicles = Activator.CreateInstance(Nested("Vehicles")); var sets = (System.Collections.IList)F(vehicles, "sets");
            Toggle(shared, sets, "m28", "KTM 450", true);
            string json = UnityEngine.JsonUtility.ToJson(vehicles);
            StringAssert.Contains("\"key\":\"m28\"", json); StringAssert.Contains("\"active\":3", json); StringAssert.Contains("\"on\":true", json);
            var back = (System.Collections.IList)F(UnityEngine.JsonUtility.FromJson(json, Nested("Vehicles")), "sets");
            Assert.AreEqual(1, back.Count); Assert.AreEqual("KTM 450 5", NameOf(back[0], 4)); CollectionAssert.AreEqual(SettingOf(shared, 4), SettingOf(back[0], 4));
            Assert.AreEqual(3, F(back[0], "active")); Assert.AreEqual(2, F(back[0], "version")); Assert.IsTrue((bool)F(back[0], "on"));
        }

        [Test] public void ASetCopiedFromVersionOneSlotsIsVersionOne()
        {
            // (the tuning notice not answered yet: the copies keep the old places, and are turned with the notice's answer on their own vehicle)
            var shared = Shared(0, 1); var sets = NewList("VehicleSet");
            Toggle(shared, sets, "m11:AliveBikes/650", "KTM 650", true);
            Assert.AreEqual(1, F(Find(sets, "m11:AliveBikes/650"), "version"));
            var shared2 = Shared(0); Toggle(shared2, sets, "m12", "HONDA 450", true);
            Assert.AreEqual(2, F(Find(sets, "m12"), "version"));
        }
    }
}
