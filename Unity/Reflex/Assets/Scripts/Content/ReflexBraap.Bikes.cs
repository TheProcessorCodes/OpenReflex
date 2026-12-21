// B.R.A.A.P. BIKE (issue #55, "the bike selection in the rider area has no impact on what bike they line up on"): the bike a roster rider
// lines up on. The game gives every computer rider HIS OWN AIVehicle of the vehicle type it draws for the event's class
// (MXUIManager_AddAIRiderOfClass 0059ebc0), so a roster rider used to ride whatever the AIRider row behind him rides. Here:
//   the bikes     every VehicleModel the game's AI riders have an AIVehicle of (AIVehicle -> VehicleModel, listed by AIRiderVehicle under
//                 the model's own VehicleTypeId): the game's ten MX Lite and ten MX bikes, its ATVs and machines;
//   a wish        a rider's BIKE (a VehicleModelId) as one AIVehicle per vehicle type: his model for its own type, and for every other
//                 type the bike of the same make (the first word of its name; the same engine letter first: a 450F rider takes the
//                 make's 250F in an MX Lite race). BIKE on AUTO with BIKE GRAPHICS chosen: the bikes that kit fits. Else none;
//   the draw      the event's field in the order it lines up (BraapDraw), made on the main thread when the event's session is made
//                 (OpenReflexSimulation), because the core needs the wishes BEFORE it makes the riders (rx_session_set_ai_bikes: row r
//                 is the r-th computer rider to join). ReflexBraap.BeginEvent then hands the same order out (RiderFor).
// The core still draws each rider's vehicle type, so a mixed class keeps its mix; only the model within the type is the rider's.
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.Options;
using UnityEngine;

namespace Reflex.Port.Content
{
    /// A bike (or ATV, machine) the computer riders can line up on.
    public sealed class BraapBike
    {
        public int model, type;                           // VehicleModelId, VehicleTypeId
        public string name = "", typeName = "";
        public List<int> vehicles = new List<int>();      // the AIVehicleIds of this model (each a rider's own livery and parts)
        public Dictionary<int, string> kits = new Dictionary<int, string>();   // AIVehicleId -> its graphic kit's package ("MX_VenusF_THQ_Yellow")
        public string Make => (name ?? "").Split(new[] { ' ', '|' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        public string Label => (typeName.Length > 0 ? typeName + " · " : "") + name;
    }

    /// An event's field, drawn before its riders are made: the roster's riders in the order they line up, and their bike wishes.
    public sealed class BraapDraw
    {
        public string roster = "";
        public List<BraapRider> pool = new List<BraapRider>();
        public int[] pairs = new int[0];   // rows * ReflexBraap.BikePer * 2: (VehicleTypeId, AIVehicleId), a row ended by a negative type
        public int rows;
    }

    public static partial class ReflexBraap
    {
        public const int BikeRows = 64, BikePer = 8;   // rx_api.h RX_AI_BIKES_RIDERS / RX_AI_BIKES_PER
        static List<BraapBike> s_bikes;

        /// Every bike the game's computer riders have, by vehicle type and name (empty without an install).
        public static List<BraapBike> Bikes()
        {
            if (s_bikes != null && s_bikes.Count > 0) return s_bikes;
            var l = new Dictionary<int, BraapBike>();
            try
            {
                var modelOf = new Dictionary<int, int>();
                foreach (var r in Rows("AIVehicle")) { int v = Rfx.Int(r, "AIVehicleId", -1), m = Rfx.Int(r, "VehicleModelId", -1); if (v >= 0 && m >= 0) modelOf[v] = m; }
                foreach (var r in Rows("AIRiderVehicle"))
                {
                    int v = Rfx.Int(r, "AIVehicleId", -1), ty = Rfx.Int(r, "VehicleTypeId", -1);
                    if (v < 0 || ty < 0 || !modelOf.TryGetValue(v, out int m)) continue;
                    if (!l.TryGetValue(m, out var b))
                    {
                        var row = Row("VehicleModel", "VehicleModelId", m);
                        if (row == null || Rfx.Int(row, "VehicleTypeId", -1) != ty) continue;   // (the core asks AIRiderVehicle for the model's own type)
                        l[m] = b = new BraapBike { model = m, type = ty, name = BikeName(m), typeName = TypeName(ty) };
                    }
                    if (b.type == ty && !b.vehicles.Contains(v)) b.vehicles.Add(v);
                }
            }
            catch (Exception e) { Debug.LogWarning("[Braap] bikes: " + e.Message); }
            foreach (var b in l.Values) b.vehicles.Sort();
            try   // each AIVehicle's graphic kit (VehiclePartTypeId 11: its material package), for LIVERY below
            {
                var partKit = new Dictionary<int, int>();
                foreach (var r in Rows("VehiclePart")) if (Rfx.Int(r, "VehiclePartTypeId", -1) == 11) partKit[Rfx.Int(r, "VehiclePartId", -1)] = Rfx.Int(r, "MaterialPackageDatabaseId", -1);
                var byVehicle = new Dictionary<int, BraapBike>();
                foreach (var b in l.Values) foreach (int v in b.vehicles) byVehicle[v] = b;
                foreach (var r in Rows("AIVehicleParts"))
                {
                    int v = Rfx.Int(r, "AIVehicleId", -1);
                    if (!byVehicle.TryGetValue(v, out var b) || b.kits.ContainsKey(v) || !partKit.TryGetValue(Rfx.Int(r, "VehiclePartId", -1), out int pkgDb)) continue;
                    string pkg = PackageName(pkgDb);
                    if (pkg != null) b.kits[v] = pkg;
                }
            }
            catch (Exception e) { Debug.LogWarning("[Braap] bike liveries: " + e.Message); }
            return s_bikes = l.Values.OrderBy(b => b.type).ThenBy(b => b.name, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.model).ToList();
        }

        // the names the garage shows (the model's store product: "Dakumoto 450F"; the type: "MX Lite")
        static string BikeName(int model)
        {
            string n = null;
            try { n = Reflex.Port.OpenFrontEnd.GaragePresets.BikeName(model); } catch (Exception) { }
            n = CleanName(n ?? "");
            return n.Length == 0 || n == "BIKE" ? "BIKE " + model : n;
        }
        static string TypeName(int type)
        {
            try { return CleanName(Reflex.Port.OpenFrontEnd.OpenContent.VehicleTypeName(type) ?? "").ToUpperInvariant(); } catch (Exception) { return ""; }
        }

        // AssetPackageDatabase -> AssetPackage.PackageName (ReflexGameTables.Package, on the shared tables)
        static string PackageName(int packageDatabaseId)
        {
            var apd = Row("AssetPackageDatabase", "PackageDatabaseId", packageDatabaseId);
            return apd == null ? null : Rfx.Str(Row("AssetPackage", "PackageId", Rfx.Int(apd, "PackageId", -1)), "PackageName");
        }

        // LIVERY (issue #55: "Justin Cooper, who should be on a Yamaha, is constantly showing up on a yellow bike"): of a bike's stock
        // liveries (its AIVehicles) a rider takes one in his make's colours, by the colour word in the kit's name. The make is his TEAM note
        // when it names one (the season rosters' riders; a make with no colours here, Ducati, Triumph ..., leaves the livery alone), else the
        // bike's own make by its paint (every stock kit of a model is in its colours or white / black: Blaze red, Dakumoto green, Shima blue,
        // Takashi yellow, KTM orange). No livery of those colours: any of the bike's, by his name as before; then ReflexRoster.ApplyBraap
        // paints one of the model's stock kits in them (KitPartsInColour).
        static readonly Dictionary<string, string[]> MakeColours = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["honda"] = new[] { "Red" }, ["blaze"] = new[] { "Red" },
            ["yamaha"] = new[] { "Blue" }, ["shima"] = new[] { "Blue" },
            ["kawasaki"] = new[] { "Green" }, ["dakumoto"] = new[] { "Green" },
            ["suzuki"] = new[] { "Yellow" }, ["takashi"] = new[] { "Yellow" },
            ["ktm"] = new[] { "Orange", "Orng" },   // (the THQ / Rainbow / Delta kits spell it Orng)
            ["husqvarna"] = new[] { "White" },
            ["gasgas"] = new[] { "Red" },
        };
        static readonly HashSet<string> KnownMakes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Ducati", "Triumph", "Beta", "Fantic", "TM", "Sherco", "Stark", "Husaberg", "Aprilia" };
        public static string[] ColoursOf(BraapRider r, BraapBike b)
        {
            string team = (r?.team ?? "").Trim().Split(' ').FirstOrDefault() ?? "";
            if (team.Length > 0 && MakeColours.TryGetValue(team, out var c)) return c;
            if (team.Length > 0 && KnownMakes.Contains(team)) return new string[0];   // (a real make the game has no bike for: his livery is the game's)
            return b != null && MakeColours.TryGetValue(b.Make, out c) ? c : new string[0];
        }
        /// The AIVehicle (livery) of bike b a rider lines up on; -1 for none.
        public static int LiveryFor(BraapRider r, BraapBike b)
        {
            if (b == null || b.vehicles.Count == 0) return -1;
            int h = NameHash(r?.name);
            foreach (string colour in ColoursOf(r, b))
            {
                var m = b.vehicles.Where(v => b.kits.TryGetValue(v, out var k) && k.Split('_').Any(w => string.Equals(w, colour, StringComparison.OrdinalIgnoreCase))).ToList();
                if (m.Count > 0) return m[h % m.Count];
            }
            return b.vehicles[h % b.vehicles.Count];
        }

        /// The graphic kits (VehiclePartTypeId 11 parts of VehicleModelParts) of a model in a rider's make's colours, in his order (by name), from
        /// the database of the kit it wears now (db: the stock kits, not a DLC's that may be missing); the first colour that has any. Used when
        /// none of the bike's AI liveries is in his colours (ReflexRoster.ApplyBraap draws it: the kit is paint only, the core's bike stays).
        public static List<int> KitPartsInColour(BraapRider r, int model, string make, ReflexGameTables t, string db)
        {
            var o = new List<int>();
            var colours = ColoursOf(r, new BraapBike { name = make ?? "" });
            if (colours.Length == 0 || t == null) return o;
            var kits = new List<(int part, string pkg)>();
            foreach (int row in t.Where("VehicleModelParts", "VehicleModelId", model))
            {
                int part = t.Int("VehicleModelParts", "VehiclePartId", row), pr = t.Find("VehiclePart", "VehiclePartId", part);
                if (pr < 0 || t.Int("VehiclePart", "VehiclePartTypeId", pr) != 11) continue;
                var pkg = t.Package(t.Int("VehiclePart", "MaterialPackageDatabaseId", pr));
                if (pkg != null && (db == null || pkg.Value.db == db)) kits.Add((part, pkg.Value.pkg));
            }
            foreach (string c in colours)
            {
                var m = kits.Where(k => k.pkg.Split('_').Any(w => string.Equals(w, c, StringComparison.OrdinalIgnoreCase))).Select(k => k.part).Distinct().OrderBy(x => x).ToList();
                if (m.Count == 0) continue;
                int h = NameHash(r?.name);
                for (int i = 0; i < m.Count; i++) o.Add(m[(h + i) % m.Count]);
                break;
            }
            return o;
        }
        public static bool InColours(BraapRider r, string make, string kitPkg) =>
            ColoursOf(r, new BraapBike { name = make ?? "" }).Any(c => (kitPkg ?? "").Split('_').Any(w => string.Equals(w, c, StringComparison.OrdinalIgnoreCase)));

        public static BraapBike Bike(int model) => model < 0 ? null : Bikes().FirstOrDefault(b => b.model == model);

        /// The BIKE row's value: AUTO, the bike's name, or the saved name of a bike this install does not have.
        public static string BikeLabel(BraapRider r)
        {
            if (r == null || r.bike < 0) return "AUTO";
            var b = Bike(r.bike);
            return (b != null ? b.name : string.IsNullOrEmpty(r.bikeName) ? "BIKE " + r.bike : r.bikeName + " (MISSING)").ToUpperInvariant();
        }

        /// The models a rider wishes for: his BIKE and, for the other vehicle types, the same make's (the same engine letter first); with
        /// BIKE on AUTO, the bikes his BIKE GRAPHICS fit. One per vehicle type; empty: the game's pick.
        public static List<BraapBike> WishedBikes(BraapRider r)
        {
            var o = new List<BraapBike>();
            if (r == null) return o;
            var all = Bikes();
            var own = Bike(r.bike);
            if (own != null)
            {
                o.Add(own);
                string make = own.Make; char letter = own.name.Length > 0 ? char.ToUpperInvariant(own.name[own.name.Length - 1]) : '\0';
                if (make.Length > 0)
                    foreach (var g in all.Where(b => b.type != own.type && string.Equals(b.Make, make, StringComparison.OrdinalIgnoreCase)).GroupBy(b => b.type))
                        o.Add(g.OrderBy(b => b.name.Length > 0 && char.ToUpperInvariant(b.name[b.name.Length - 1]) == letter ? 0 : 1).First());
            }
            else if (r.bike < 0 && r.kits != null && r.kits.Count > 0)
            {
                try
                {
                    var fits = new HashSet<int>(r.kits.Select(KitPacks.FromToken).Where(k => k != null && k.bike).SelectMany(k => k.models ?? new int[0]));
                    foreach (var g in all.Where(b => fits.Contains(b.model)).GroupBy(b => b.type))
                    {
                        var c = g.ToList();
                        o.Add(c[NameHash(r.name) % c.Count]);
                    }
                }
                catch (Exception e) { Debug.LogWarning("[Braap] kit bikes of " + r.name + ": " + e.Message); }
            }
            return o.Take(BikePer).ToList();
        }

        /// OpenReflexSimulation asks through RxAiBikes (its assembly does not know the rosters): offline and outside the career only.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void HookSimulation()
        {
            Reflex.Port.RxCore.RxAiBikes.Prepare = exhibition =>
            {
                var d = PrepareEvent(exhibition && ReflexCareer.Current == null);
                return d == null ? null : new Reflex.Port.RxCore.RxAiBikeWishes { pairs = d.pairs, rows = d.rows, per = BikePer, owner = d };
            };
        }

        /// The event's field before its riders exist (the main thread, when the event's session is made). Null: this event's computer riders
        /// are the game's own (DEFAULT in use, the career, online).
        public static BraapDraw PrepareEvent(bool allowed)
        {
            try
            {
                if (!allowed || UsingDefault || Active.EnabledCount == 0) return null;
                var d = new BraapDraw { roster = ActiveId, pool = DrawPool(Active) };
                if (d.pool.Count == 0) return null;
                d.rows = BikeRows;
                d.pairs = new int[BikeRows * BikePer * 2];
                bool any = false;
                var log = new System.Text.StringBuilder();
                for (int row = 0; row < BikeRows; row++)
                {
                    var r = d.pool[row % d.pool.Count];
                    var wish = WishedBikes(r);
                    for (int k = 0; k < BikePer; k++)
                    {
                        int at = (row * BikePer + k) * 2;
                        var b = k < wish.Count ? wish[k] : null;
                        if (b == null || b.vehicles.Count == 0) { d.pairs[at] = -1; d.pairs[at + 1] = -1; continue; }
                        d.pairs[at] = b.type; d.pairs[at + 1] = LiveryFor(r, b);
                        any = true;
                    }
                    if (row < d.pool.Count && wish.Count > 0) log.Append(log.Length > 0 ? ", " : "").Append(r.name).Append(": ").Append(string.Join(" / ", wish.Select(b => { int v = LiveryFor(r, b); return b.name + (b.kits.TryGetValue(v, out var k) ? " (" + k + ")" : ""); })));
                }
                if (!any) { d.rows = 0; d.pairs = new int[0]; }
                else Debug.Log("[Braap] bikes of '" + Active.name + "': " + log);
                return d;
            }
            catch (Exception e) { Debug.LogWarning("[Braap] the event's draw: " + e.Message); return null; }
        }
    }
}
