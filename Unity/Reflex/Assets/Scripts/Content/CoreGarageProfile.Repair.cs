using System.Collections.Generic;
using System.Linq;

namespace Reflex.Port.Content
{
    // A profile can wear rider gear or vehicle parts of a DLC / community pack that was in the install's Database folder when they
    // were equipped and is not any more (a tester's report, 2026-12-06: two helmet packs taken out again; the garage then answered
    // "Duplicate rider gear slot" for good, with no way to change the gear that caused it). Such a row has no type, so nothing can be
    // equipped over it. Here the view shows a stock piece in its place, as a removed Mods/Gear pack already does (KitPacks): opening
    // the profile writes nothing, so putting the pack back brings the choice back until the player changes that slot or rides (the
    // session imports the stock pieces; a profile still in the old json form saves the whole view with its first change).
    public static partial class CoreGarageProfile
    {
        /// The view's rows that name gear / parts absent from the install get a stock piece of a slot the rider / vehicle has none in.
        /// A row no stock piece can be found for is left as it is (Validate then says what is unavailable).
        static void ReplaceUninstalledPieces(ProfileData p)
        {
            List<string> notes = null;

            var g = p.T("PlayerRiderGear");
            var absent = new List<int>(); var worn = new HashSet<int>();
            for (int r = 0; r < g.rows; r++)
            {
                var row = Row("RiderGear", "RiderGearId", g.Int("RiderGearId", r));
                if (row == null) absent.Add(r); else worn.Add(Rfx.Int(row, "RiderGearTypeId"));
            }
            if (absent.Count > 0 && ReflexEvents.Tables.TryGetValue("RiderGear", out var allGear))
            {
                // the starter profile's outfit first (one piece per slot), then "no chest protector" / "no neck brace" (EquipGear's ids),
                // then whatever the install has
                var stock = (ReflexEvents.Tables.TryGetValue("PlayerRiderGear", out var starter) ? starter.Select(x => Rfx.Int(x, "RiderGearId")) : Enumerable.Empty<int>())
                    .Concat(new[] { 13, 322 }).Concat(allGear.Select(x => Rfx.Int(x, "RiderGearId")).OrderBy(x => x)).ToList();
                foreach (int r in absent)
                {
                    int id = -1;
                    foreach (int x in stock)
                        if (x >= 0 && Row("RiderGear", "RiderGearId", x) is Dictionary<string, object> row && worn.Add(Rfx.Int(row, "RiderGearTypeId"))) { id = x; break; }
                    if (id < 0) break;
                    (notes ??= new List<string>()).Add("rider gear " + g.Int("RiderGearId", r) + " -> " + id);
                    Set(g, "RiderGearId", r, id);
                }
            }

            var parts = p.T("PlayerVehicleParts"); var v = p.T("PlayerVehicle");
            var fitted = new Dictionary<int, HashSet<int>>(); absent.Clear();
            for (int r = 0; r < parts.rows; r++)
            {
                int vehicle = parts.Int("PlayerVehicleId", r);
                if (!fitted.TryGetValue(vehicle, out var types)) fitted[vehicle] = types = new HashSet<int>();
                var row = Row("VehiclePart", "VehiclePartId", parts.Int("VehiclePartId", r));
                if (row == null) absent.Add(r); else types.Add(Rfx.Int(row, "VehiclePartTypeId"));
            }
            if (absent.Count > 0 && ReflexEvents.Tables.TryGetValue("VehicleModelParts", out var modelParts))
                foreach (int r in absent)
                {
                    int vehicle = parts.Int("PlayerVehicleId", r), vr = v.Find("PlayerVehicleId", vehicle);
                    if (vr < 0) continue;
                    // the model's authored default part of a slot the vehicle has nothing in
                    int model = v.Int("VehicleModelId", vr), id = -1;
                    foreach (var m in RowIndex.All(modelParts, "VehicleModelId", model))
                    {
                        if (Rfx.Int(m, "Default", 0) == 0) continue;
                        var row = Row("VehiclePart", "VehiclePartId", Rfx.Int(m, "VehiclePartId"));
                        if (row == null || !fitted[vehicle].Add(Rfx.Int(row, "VehiclePartTypeId"))) continue;
                        id = Rfx.Int(m, "VehiclePartId"); break;
                    }
                    if (id < 0) continue;
                    (notes ??= new List<string>()).Add("vehicle " + vehicle + " part " + parts.Int("VehiclePartId", r) + " -> " + id);
                    Set(parts, "VehiclePartId", r, id);
                }

            if (notes != null) UnityEngine.Debug.LogWarning("[Garage] the profile wears pieces that are not in this install (a DLC or community pack taken out of the Database folder?): the stock piece shown instead: " + string.Join(", ", notes));
        }
    }
}
