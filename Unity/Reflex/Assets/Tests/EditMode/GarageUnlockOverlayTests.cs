using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Reflex.Port.RxCore.Tests
{
    // Unity's EditMode runner executes these fixtures serially. Its bundled NUnit
    // profile does not expose the NonParallelizable attribute.
    public class GarageUnlockOverlayTests
    {
        Type core, events;
        object previousTables;
        string previousSave, directory;
        Dictionary<string, List<Dictionary<string, object>>> catalog;
        static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
        object Call(string method, params object[] args) => core.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
        string PathOf(string name) => (string)core.GetProperty(name).GetValue(null);
        static Dictionary<string, object> Row(params (string key, object value)[] cells) => cells.ToDictionary(x => x.key, x => x.value is int n ? (object)(double)n : x.value);
        void Add(string table, params Dictionary<string, object>[] rows) => catalog[table] = rows.ToList();

        [SetUp]
        public void Setup()
        {
            core = Find("Reflex.Port.Content.CoreGarageProfile"); events = Find("Reflex.Port.Content.ReflexEvents");
            previousSave = Environment.GetEnvironmentVariable("REFLEX_SAVE_DIR");
            previousTables = events.GetField("_tables", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reflex-unlock-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory); Environment.SetEnvironmentVariable("REFLEX_SAVE_DIR", directory); Call("Close");
            catalog = new Dictionary<string, List<Dictionary<string, object>>>();
            Add("PlayerRider", Row(("LastEquippedVehicle", 7), ("LastRiderId", 0)));
            Add("PlayerVehicle", Row(("PlayerVehicleId", 7), ("VehicleModelId", 10), ("Favorite", 1)));
            Add("PlayerVehicleParts", Row(("PlayerVehicleId", 7), ("VehiclePartId", 100)));
            Add("PlayerVehicleTuning", Row(("PlayerVehicleId", 7), ("Engine1", 2), ("Engine2", 3), ("Braking", 50), ("Steering", 50)));
            Add("PlayerRiderGear", Row(("RiderGearId", 200)));
            Add("PlayerAssetsPurchased", Row(("StoreAssetId", 1000)));
            Add("PlayerRecords", Row(("TotalEvents", 42)));
            Add("VehicleModel", Row(("VehicleModelId", 10), ("StoreAssetId", 1000), ("DefaultEngine1", 40), ("DefaultEngine2", 40)), Row(("VehicleModelId", 11), ("StoreAssetId", 1001), ("DefaultEngine1", 40), ("DefaultEngine2", 40)));
            Add("VehicleModelParts", Row(("VehicleModelId", 10), ("VehiclePartId", 100), ("Default", 1), ("StoreAssetId", 1000)), Row(("VehicleModelId", 11), ("VehiclePartId", 101), ("Default", 1), ("StoreAssetId", 1001)));
            Add("VehiclePart", Row(("VehiclePartId", 100), ("VehiclePartTypeId", 1), ("DefaultTuneAttribute1", 2), ("DefaultTuneAttribute2", 3)), Row(("VehiclePartId", 101), ("VehiclePartTypeId", 1), ("DefaultTuneAttribute1", 4), ("DefaultTuneAttribute2", 6)));
            Add("VehiclePartType", Row(("VehiclePartTypeId", 1), ("TuningAttribute", "engine")));
            Add("RiderGear", Row(("RiderGearId", 200), ("RiderGearTypeId", 9), ("StoreAssetId", 1002)), Row(("RiderGearId", 201), ("RiderGearTypeId", 9), ("StoreAssetId", 1003)));
            Add("StoreAssets", Enumerable.Range(0, 5).Select(i => Row(("StoreAssetId", 1000 + i), ("StoreProductId", 9000 + i))).ToArray());
            Add("StoreProducts", Enumerable.Range(0, 6).Select(i => Row(("StoreProductId", 9000 + i), ("Price", 100))).ToArray());
            events.GetField("_tables", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, catalog);
            var seed = Call("FromRows", catalog.Where(x => x.Key.StartsWith("Player", StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value));
            File.WriteAllText(PathOf("CareerFilePath"), JsonUtility.ToJson(Call("Encode", seed), true));
        }

        [TearDown]
        public void Cleanup()
        {
            Call("Close");
            events.GetField("_tables", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, previousTables);
            Environment.SetEnvironmentVariable("REFLEX_SAVE_DIR", previousSave);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        int Cell(object profile, string table, string column, int row = 0)
        {
            object t = profile.GetType().GetMethod("T").Invoke(profile, new object[] { table });
            return (int)t.GetType().GetMethod("Int").Invoke(t, new object[] { column, row, -1 });
        }

        [Test]
        public void OverlayEditsAndRepeatedTogglesNeverChangeCareerBytesOrSelections()
        {
            byte[] career = File.ReadAllBytes(PathOf("CareerFilePath"));
            Assert.IsTrue((bool)Call("SetUnlockEverything", true), (string)core.GetProperty("Error").GetValue(null));
            object p = Call("Capture");
            Assert.AreEqual(7, Cell(p, "PlayerRider", "LastEquippedVehicle"));
            Assert.AreEqual(42, Cell(p, "PlayerRecords", "TotalEvents"));
            Assert.AreEqual(11, Cell(p, "PlayerVehicle", "VehicleModelId", 1));
            Assert.AreEqual(101, Cell(p, "PlayerVehicleParts", "VehiclePartId", 1));
            Assert.AreEqual(4, Cell(p, "PlayerVehicleTuning", "Engine1", 1));
            Assert.AreEqual(6, Cell(p, "PlayerVehicleTuning", "Engine2", 1));
            Assert.AreEqual(false, p.GetType().GetMethod("IsLocked").Invoke(p, new object[] { 9005 }), "Event/parent products without an asset row are also unlocked");
            Assert.IsTrue((bool)Call("SelectRider", 0, -1, 8));
            Assert.IsTrue((bool)Call("EquipGear", 201));
            Call("Close");
            Assert.IsTrue((bool)core.GetProperty("UnlockEverythingEnabled").GetValue(null), "Mode survives reload");
            Assert.IsTrue((bool)Call("SetUnlockEverything", false));
            p = Call("Capture");
            Assert.AreEqual(7, Cell(p, "PlayerRider", "LastEquippedVehicle"));
            Assert.AreEqual(200, Cell(p, "PlayerRiderGear", "RiderGearId"));
            Assert.AreEqual(true, p.GetType().GetMethod("IsLocked").Invoke(p, new object[] { 9005 }));
            Assert.IsTrue((bool)Call("SetUnlockEverything", true));
            p = Call("Capture");
            Assert.AreEqual(8, Cell(p, "PlayerRider", "LastEquippedVehicle"));
            Assert.AreEqual(201, Cell(p, "PlayerRiderGear", "RiderGearId"));
            CollectionAssert.AreEqual(career, File.ReadAllBytes(PathOf("CareerFilePath")));
            Assert.IsFalse(File.Exists(PathOf("CareerFilePath") + ".bak"), "Even a backup rewrite would indicate touching career");
        }

        // A tester's report (2026-12-06): gear of two packs that were taken out of the Database folder again locked the garage with
        // "Duplicate rider gear slot".
        [Test]
        public void PiecesOfARemovedPackShowStockAndComeBackWithThePack()
        {
            catalog["RiderGear"].Add(Row(("RiderGearId", 300), ("RiderGearTypeId", 3), ("StoreAssetId", 1004)));
            catalog["RiderGear"].Add(Row(("RiderGearId", 322), ("RiderGearTypeId", 11), ("StoreAssetId", 1004)));
            catalog["VehiclePart"].Add(Row(("VehiclePartId", 102), ("VehiclePartTypeId", 2)));
            catalog["VehicleModelParts"].Add(Row(("VehicleModelId", 10), ("VehiclePartId", 102), ("Default", 1), ("StoreAssetId", 1000)));
            var saved = catalog.Where(x => x.Key.StartsWith("Player", StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value);
            saved["PlayerRiderGear"] = new[] { 200, 900, 901 }.Select(id => Row(("RiderGearId", id))).ToList();
            saved["PlayerVehicleParts"] = new[] { 100, 950 }.Select(id => Row(("PlayerVehicleId", 7), ("VehiclePartId", id))).ToList();
            File.WriteAllText(PathOf("CareerFilePath"), JsonUtility.ToJson(Call("Encode", Call("FromRows", saved)), true));
            Add("PlayerRiderGear", Row(("RiderGearId", 200)), Row(("RiderGearId", 300)));   // the starter outfit
            byte[] career = File.ReadAllBytes(PathOf("CareerFilePath"));

            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"^\[Garage\] .*rider gear 900 -> 300, rider gear 901 -> 322, vehicle 7 part 950 -> 102$"));
            Assert.IsTrue((bool)Call("Open"), (string)core.GetProperty("Error").GetValue(null));
            object p = Call("Capture");
            Assert.AreEqual(200, Cell(p, "PlayerRiderGear", "RiderGearId", 0));
            Assert.AreEqual(300, Cell(p, "PlayerRiderGear", "RiderGearId", 1), "the starter outfit's piece of a slot the rider has nothing in");
            Assert.AreEqual(322, Cell(p, "PlayerRiderGear", "RiderGearId", 2), "then no neck brace");
            Assert.AreEqual(100, Cell(p, "PlayerVehicleParts", "VehiclePartId", 0));
            Assert.AreEqual(102, Cell(p, "PlayerVehicleParts", "VehiclePartId", 1), "the model's default part of the empty slot");
            CollectionAssert.AreEqual(career, File.ReadAllBytes(PathOf("CareerFilePath")), "Opening does not rewrite the saved choice");
            Assert.IsTrue((bool)Call("Command", "save"), "the garage takes changes again: " + (string)core.GetProperty("Error").GetValue(null));

            // the packs back in the install: the pieces nobody changed are worn again
            Call("Close");
            File.WriteAllBytes(PathOf("CareerFilePath"), career);
            Add("RiderGear", catalog["RiderGear"].Concat(new[] { Row(("RiderGearId", 900), ("RiderGearTypeId", 3), ("StoreAssetId", 1004)), Row(("RiderGearId", 901), ("RiderGearTypeId", 4), ("StoreAssetId", 1004)) }).ToArray());
            Add("VehiclePart", catalog["VehiclePart"].Concat(new[] { Row(("VehiclePartId", 950), ("VehiclePartTypeId", 2)) }).ToArray());
            Add("VehicleModelParts", catalog["VehicleModelParts"].Concat(new[] { Row(("VehicleModelId", 10), ("VehiclePartId", 950), ("Default", 0), ("StoreAssetId", 1000)) }).ToArray());
            Assert.IsTrue((bool)Call("Open"), (string)core.GetProperty("Error").GetValue(null));
            p = Call("Capture");
            Assert.AreEqual(900, Cell(p, "PlayerRiderGear", "RiderGearId", 1));
            Assert.AreEqual(901, Cell(p, "PlayerRiderGear", "RiderGearId", 2));
            Assert.AreEqual(950, Cell(p, "PlayerVehicleParts", "VehiclePartId", 1));
        }

        [Test]
        public void CorruptDestinationFailsWithoutChangingModeOrCareer()
        {
            byte[] career = File.ReadAllBytes(PathOf("CareerFilePath"));
            Assert.IsTrue((bool)Call("Open"));
            File.WriteAllText(PathOf("UnlockedFilePath"), "broken json");
            Assert.IsFalse((bool)Call("SetUnlockEverything", true));
            Assert.IsFalse((bool)core.GetProperty("UnlockEverythingEnabled").GetValue(null));
            Assert.IsNotEmpty((string)core.GetProperty("Error").GetValue(null));
            CollectionAssert.AreEqual(career, File.ReadAllBytes(PathOf("CareerFilePath")));
            Assert.IsFalse(File.Exists(PathOf("ModeFilePath")));
        }

        [Test]
        public void CorruptModeIsExplicitErrorAndExplicitDisableRecoversOnlyMode()
        {
            byte[] career = File.ReadAllBytes(PathOf("CareerFilePath"));
            File.WriteAllText(PathOf("ModeFilePath"), "broken json");
            Assert.IsFalse((bool)Call("Open"));
            Assert.IsNotEmpty((string)core.GetProperty("Error").GetValue(null));
            Assert.IsTrue((bool)Call("SetUnlockEverything", false));
            Assert.AreEqual(7, Cell(Call("Capture"), "PlayerRider", "LastEquippedVehicle"));
            CollectionAssert.AreEqual(career, File.ReadAllBytes(PathOf("CareerFilePath")));
        }
    }
}
