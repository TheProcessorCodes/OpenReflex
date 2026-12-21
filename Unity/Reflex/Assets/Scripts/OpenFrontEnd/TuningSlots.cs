// VEHICLE TUNING's five tunes (the garage's page and the race pause's: OuTuneSlots.cs draws the two tabs, the five chips and the name box).
// Five shared by every vehicle, not five per class: every class tunes the same five settings, and only the points to share out differ (they
// come from the fitted exhaust / suspension / tires and the model's own values); a vehicle may opt in to five of its own (OWN TUNES below). So a tune does not keep the eight PlayerVehicleTuning numbers,
// it keeps where each slider sits between its two ends:
//   engine / suspension / tires   0 .. 1000 (0 the left end, 1000 the right end), -1 when the vehicle it was saved on had no points to tune
//                                 there (a stock part): putting the tune on a vehicle leaves that setting as it is. The slider is the
//                                 accurate one (OpenReflex/TuneScale.cs: the reachable splits in the order of what they do), so the place
//                                 is the split's place in that order, and 0 / 1000 are the strongest settings a vehicle has.
//                                 Store version 1 (before the accurate sliders) kept the place in the order of the points: it is read that
//                                 way until the one-time tuning notice is answered (OpenShell.TuningNotice.cs), then turned into version 2
//                                 by the answer: MIGRATE keeps what each tune does on the vehicle at hand, KEEP MY SLIDER POSITIONS keeps
//                                 the number (the same place on the new slider).
//   braking / steering            the value itself (0 / 50 / 100)
// One tune is always the selected one (Active). It is the tune ridden: a slider change is kept in it at once (Keep), and choosing another
// chip, riding another vehicle or fitting another part puts it on the vehicle (Sync: each slider on the nearest step that vehicle can reach,
// so on the vehicle a tune was set on it gives the same eight numbers back). A tune never set takes the tuning ridden when it is first
// selected. Names: "TUNE n" until the player types one (20 characters). Kept in the client save ("Garage.TuningSlots", JSON), never in the
// game's profile.
//
// OWN TUNES (opt-in, per vehicle; off for every vehicle until the player turns it on): a vehicle rides its own five tunes instead of the
// shared five. The vehicle at hand (Use: its key and label) picks the set every call below acts on (Active, Get, Name, Rename, Keep, Sync):
// its own five when it has them on, else the shared five. OpenGarageData sets it (UseVehicle / UseModel; SyncTune, KeepTune and
// SelectVehicle set it themselves), so a tune is never kept into, or taken from, another vehicle's set. Own: it rides its own five now;
// HasOwn: it has its own five kept (on or off); Label: its label; SetOwn(on): the switch (see below).
//   the key          VehicleKey: "m<VehicleModelId>" (the game's own table id, the same on every start), or "m<id>:<mod id>" for a bike mod
//                    with physics of its own that the model is ridden as (an imported Alive 50cc / 650, an Untamed trophy truck or buggy:
//                    another machine on the same model; the mod id is its folder under Mods/Bikes, the same after an import again). A mod
//                    drawn over the model's own physics (a skin, a classic mod, an Alive bike of the same size) rides the model's set.
//   the label        VehicleLabel: the brand and the engine size ("KTM 450", "DAKUMOTO 450", a UTV "RAVEN 660"), the model's name
//                    without its livery where there is no size ("DAKUMOTO SPARK 4X2", "BURST XL1600"; an Untamed truck "RS SPORT"). It names the five when they are made: "<label> 1" .. "<label> 5" (DefaultNames), the label
//                    shortened so the number always fits the 20 characters.
//   SetOwn(true)     the first time: five copies of the shared five's settings (CopyOf; names not copied: the label's). Afterwards the same
//                    five come back as they were. SetOwn(false) keeps them (nothing is ever deleted) and the shared five are ridden again.
//                    Each set keeps its own selected number, but the switch itself never changes it: the number selected now carries over
//                    into the set switched to (tune 3 shared -> on: the vehicle's tune 3; off: shared tune 3). The caller then puts the
//                    tune on the vehicle (OpenGarageData.SyncTune).
//   the save         "Garage.TuningSlots.Vehicles" (JSON: { "sets": [ { key, label, on, version, active, slots } ] }), a key of its own: the
//                    released game reads "Garage.TuningSlots" into its own Store and writes it back, so a field added there would be lost;
//                    a key it does not know is kept (ReflexSave keeps every key). "Garage.TuningSlots" keeps its format.
//                    Unreadable (a write cut short): the text is kept under "Garage.TuningSlots.Vehicles.Unreadable" (not over an older one)
//                    before the store starts empty.
//   a refused switch SetOwn(on, out undo), then Undo(undo) when the profile refuses the tune: both selected numbers and on / off as they were
//                    (five made by that switch go again: never ridden).
//   toggle off       with no own five on, everything is as before own tunes: a MODEL choice change (BikeMods.Changed) or the end of a forced
//                    ride (OpenGarageData.EndForcedRide) only re-syncs when a set of that model is on (AnyOn / IsOn).
//   version 1        each set has its own version: a set copied from version 1 slots stays version 1 (as copied) until it is next used after
//                    the tuning notice was answered, then it is turned into version 2 on its own vehicle (ByPoints), as the shared five are.
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.FrontEnd;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OpenFrontEnd
{
    public static class TuningSlots
    {
        public const string SaveKey = "Garage.TuningSlots", VehiclesKey = "Garage.TuningSlots.Vehicles", UnreadableKey = VehiclesKey + ".Unreadable";
        public const int Count = 5, MaxName = 20;

        [Serializable] public sealed class Slot
        {
            public string name = ""; public long saved; public int[] setting = new int[0];
            public bool Filled => setting != null && setting.Length == 5;
        }
        /// Five tunes and the selected one: the shared five (Store, under SaveKey: exactly these three fields, the released game's format)
        /// or a vehicle's own (VehicleSet).
        [Serializable] public abstract class Set { public int version = 2; public int active; public List<Slot> slots = new List<Slot>(); }
        [Serializable] sealed class Store : Set { }
        /// A vehicle's own five (key: VehicleKey; label: VehicleLabel when they were made; on: ridden now, else the shared five are).
        [Serializable] public sealed class VehicleSet : Set { public string key = "", label = ""; public bool on; }
        [Serializable] sealed class Vehicles { public List<VehicleSet> sets = new List<VehicleSet>(); }

        static T Normal<T>(T s) where T : Set
        {
            s.slots ??= new List<Slot>();
            while (s.slots.Count < Count) s.slots.Add(new Slot());
            if (s.slots.Count > Count) s.slots.RemoveRange(Count, s.slots.Count - Count);
            s.active = Mathf.Clamp(s.active, 0, Count - 1);
            return s;
        }
        static T Load<T>(string key, string what) where T : new()
        {
            string json = Options.ReflexSave.GetString(key, "");
            try { return string.IsNullOrEmpty(json) ? new T() : JsonUtility.FromJson<T>(json) ?? new T(); }
            catch (Exception e) { Debug.LogWarning("[TuningSlots] the saved " + what + " could not be read (" + e.Message + "): starting empty"); return new T(); }
        }

        static Store s_store;
        static Store Data => s_store ??= Normal(Load<Store>(SaveKey, "slots"));
        static Vehicles s_vehicles;
        static Vehicles Sets
        {
            get
            {
                if (s_vehicles != null) return s_vehicles;
                // (unreadable, a write cut short: the text is kept under UnreadableKey before the empty store's first write goes over it; an older
                // backup there is not replaced. The kept sets are never thrown away.)
                Vehicles v; string json = Options.ReflexSave.GetString(VehiclesKey, "");
                try { v = string.IsNullOrEmpty(json) ? new Vehicles() : JsonUtility.FromJson<Vehicles>(json) ?? throw new FormatException("no sets"); }
                catch (Exception e)
                {
                    bool kept = !Options.ReflexSave.Has(UnreadableKey);
                    if (kept) { Options.ReflexSave.SetString(UnreadableKey, json); Options.ReflexSave.Save(); }
                    Debug.LogWarning("[TuningSlots] the saved vehicle tunes could not be read (" + e.Message + "): starting empty; the text is " + (kept ? "kept under " : "not kept again (an older one is under ") + UnreadableKey + (kept ? "" : ")"));
                    v = new Vehicles();
                }
                v.sets ??= new List<VehicleSet>();
                v.sets.RemoveAll(o => o == null || string.IsNullOrEmpty(o.key));
                foreach (var o in v.sets) Normal(o);
                return s_vehicles = v;
            }
        }
        static void Write(Set s)
        {
            if (s is VehicleSet) Options.ReflexSave.SetString(VehiclesKey, JsonUtility.ToJson(Sets));
            else Options.ReflexSave.SetString(SaveKey, JsonUtility.ToJson(Data));
            Options.ReflexSave.Save();
        }
        static void WriteBoth() { Options.ReflexSave.SetString(SaveKey, JsonUtility.ToJson(Data)); Options.ReflexSave.SetString(VehiclesKey, JsonUtility.ToJson(Sets)); Options.ReflexSave.Save(); }

        // ------------------------------------------------------------------------------------------------ the vehicle at hand

        static string s_key, s_label;
        /// The vehicle at hand (key: VehicleKey, null: none, the shared five; label: VehicleLabel, names a set made for it).
        public static void Use(string vehicleKey, string label) { s_key = string.IsNullOrEmpty(vehicleKey) ? null : vehicleKey; s_label = label ?? ""; }
        public static string Key => s_key;
        /// The vehicle at hand's label ("KTM 450"; "" none).
        public static string Label => s_label ?? "";
        /// The vehicle at hand rides its own five tunes.
        public static bool Own => Current(Sets.sets, s_key) != null;
        /// The vehicle at hand has its own five kept (ridden or not).
        public static bool HasOwn => Find(Sets.sets, s_key) != null;
        /// This key's own five are ridden (a key, not the vehicle at hand: OpenGarageData compares two keys of one vehicle).
        public static bool IsOn(string key) => Current(Sets.sets, key) != null;
        /// Some own five of this model are ridden ("m<id>" or one of its "m<id>:<mod>" keys): only then can a change of the model's ridden
        /// mod change the five it rides.
        public static bool AnyOn(int model) => AnyOnOf(Sets.sets, model);
        /// The five the calls below act on: the vehicle at hand's own when on, else the shared five.
        static Set Cur => (Set)Current(Sets.sets, s_key) ?? Data;

        /// Turns the vehicle at hand's own tunes on or off (none at hand: nothing). True: its five were made by this call (the first time).
        /// The selected number carries over; the caller then puts the selected tune on the vehicle (OpenGarageData.SyncTune).
        public static bool SetOwn(bool on)
        {
            if (s_key == null) return false;
            var shared = Data; int before = shared.active; var was = Find(Sets.sets, s_key); bool wasOn = was != null && was.on; int wasActive = was?.active ?? -1;
            bool made = Toggle(shared, Sets.sets, s_key, s_label, on);
            var o = Find(Sets.sets, s_key);
            if (made || o != null && (o.on != wasOn || o.active != wasActive)) Write(o);
            if (shared.active != before) Write(shared);
            return made;
        }
        /// SetOwn with its undo (the switch the profile then refused: Undo(undo) puts every number back).
        public static bool SetOwn(bool on, out OwnUndo undo) { undo = Snapshot(Data, Sets.sets, s_key); return SetOwn(on); }
        /// Puts the two sets back as the undo found them (Restore) and writes both.
        public static void Undo(OwnUndo undo) { if (undo?.key == null) return; Restore(undo, Data, Sets.sets); WriteBoth(); }

        // ---- the pure parts (no save read: the tests call them)

        /// What a switch changes, to put back: the shared five's selected number, and whether the vehicle's own five were there, on, and
        /// their selected number.
        public sealed class OwnUndo { public string key; public int sharedActive, active; public bool existed, on; }
        public static OwnUndo Snapshot(Set shared, List<VehicleSet> sets, string key)
        {
            var o = Find(sets, key);
            return new OwnUndo { key = key, sharedActive = shared?.active ?? 0, existed = o != null, on = o != null && o.on, active = o?.active ?? 0 };
        }
        /// Back to the snapshot: both selected numbers and on / off. Own five made by the undone switch (the first opt-in, never ridden) are
        /// removed again, so the next opt-in copies the shared five as they are then; kept five are never removed.
        public static void Restore(OwnUndo u, Set shared, List<VehicleSet> sets)
        {
            if (u?.key == null || shared == null || sets == null) return;
            shared.active = u.sharedActive;
            var o = Find(sets, u.key); if (o == null) return;
            if (!u.existed) { sets.Remove(o); return; }
            o.on = u.on; o.active = u.active;
        }
        public static bool AnyOnOf(List<VehicleSet> sets, int model)
        {
            string k = "m" + model;
            return model >= 0 && sets != null && sets.Any(o => o.on && (o.key == k || o.key.StartsWith(k + ":", StringComparison.Ordinal)));
        }

        /// A vehicle's own five (null: none kept).
        public static VehicleSet Find(List<VehicleSet> sets, string key) => string.IsNullOrEmpty(key) || sets == null ? null : sets.FirstOrDefault(o => o.key == key);
        /// A vehicle's own five when it rides them (null: it rides the shared five).
        public static VehicleSet Current(List<VehicleSet> sets, string key) { var o = Find(sets, key); return o != null && o.on ? o : null; }

        /// SetOwn on these sets: on makes the vehicle's five the first time (CopyOf the shared five, version and all) and turns them on; off
        /// turns them off (kept). Either way the number selected in the set ridden so far is the one selected in the set ridden now.
        public static bool Toggle(Set shared, List<VehicleSet> sets, string key, string label, bool on)
        {
            if (string.IsNullOrEmpty(key) || shared == null || sets == null) return false;
            var o = Find(sets, key);
            if (!on) { if (o == null || !o.on) return false; o.on = false; shared.active = o.active; return false; }
            if (o != null && o.on) return false;
            bool made = o == null;
            if (made) sets.Add(o = new VehicleSet { key = key, label = label ?? "", version = shared.version, slots = CopyOf(shared.slots, label) });
            o.on = true; o.active = Mathf.Clamp(shared.active, 0, Count - 1);
            return made;
        }

        /// Five new tunes with the settings of these (a copy: none shares an array with them) and the label's names.
        public static List<Slot> CopyOf(List<Slot> from, string label)
        {
            var names = DefaultNames(label);
            return Enumerable.Range(0, Count).Select(i =>
            {
                var s = from != null && i < from.Count ? from[i] : null;
                return new Slot { name = names[i], saved = s?.saved ?? 0, setting = s?.setting != null ? (int[])s.setting.Clone() : new int[0] };
            }).ToList();
        }

        /// "<label> 1" .. "<label> 5", the label cut so the number fits MaxName ("" label: "TUNE 1" ..).
        public static string[] DefaultNames(string label)
        {
            string l = CleanName(label ?? "");
            if (l.Length == 0) l = "TUNE";
            if (l.Length > MaxName - 2) l = l.Substring(0, MaxName - 2).TrimEnd(' ', '-', '_');
            return Enumerable.Range(1, Count).Select(n => l + " " + n).ToArray();
        }

        /// A vehicle's label: the brand and the engine size ("KTM 450"); no brand: the model's name; no size: the brand and the name
        /// ("DAKUMOTO SPARK 4X2"; the name alone when it starts with the brand, or when both do not fit and the name does: an Untamed
        /// "Team Rainbow Studios" "RS Sport" is "RS SPORT"). Upper case.
        public static string MakeLabel(string brand, string title, int cc)
        {
            string b = (brand ?? "").Trim().ToUpperInvariant(), t = (title ?? "").Trim().ToUpperInvariant();
            if (b.Length > 0 && cc > 0) return b + " " + cc;
            if (b.Length == 0) return t.Length > 0 ? t : cc > 0 ? cc.ToString() : "";
            if (t.Length == 0) return b;
            string full = t.StartsWith(b + " ", StringComparison.Ordinal) || t == b ? t : b + " " + t;
            return full.Length > MaxName - 2 && t.Length <= MaxName - 2 ? t : full;
        }

        /// A game machine's model name without its livery ("Burst 600, Circle": "Burst 600"; each livery is a model of its own, they tune alike).
        public static string WithoutLivery(string title) { string t = (title ?? "").Trim(); int comma = t.IndexOf(','); return comma > 0 ? t.Substring(0, comma).Trim() : t; }

        /// The engine size in a size's name, 0 none: "MX450f" / "ATV450f" 450, "UTV660cc" 660, "MX125cc" 125, "50CC" 50, "650" 650;
        /// "Pro2V8", "SuperBuggy16V", "ProLiteLS7", "Undefined" 0 (trucks and buggies: no cc).
        public static int Displacement(string sizeName)
        {
            var m = System.Text.RegularExpressions.Regex.Match((sizeName ?? "").Trim(), @"(?<![0-9])([0-9]{2,4})\s*(cc|f)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        // ------------------------------------------------------------------------------------------------ the five in use

        public static Slot Get(int i) => i >= 0 && i < Count ? Cur.slots[i] : null;
        /// The selected tune (0 .. 4): the one ridden, and the one the sliders change.
        public static int Active
        {
            get => Cur.active;
            set { var s = Cur; int v = Mathf.Clamp(value, 0, Count - 1); if (v == s.active) return; s.active = v; Write(s); }
        }
        /// The tune's name as shown: its own, else "TUNE n".
        public static string Name(int i) { var s = Get(i); return s != null && !string.IsNullOrEmpty(s.name) ? s.name : "TUNE " + (i + 1); }
        public static string CleanName(string s)
        {
            string n = GaragePresets.CleanName(s);
            return n.Length > MaxName ? n.Substring(0, MaxName).Trim() : n;
        }

        // ------------------------------------------------------------------------------------------------ the sliders

        /// The model's own six split values (VehicleModel.DefaultEngine1 ... DefaultTire2).
        public static int[] Bases(Dictionary<string, object> modelRow) => Enumerable.Range(0, 6).Select(k => FeTables.I(modelRow, "Default" + OuTuneRow.Columns[k], 0)).ToArray();

        /// A split row's range of its left value's points (as OuTuneRow: the total of both stays, neither value past 100, no points below 0).
        static (int lo, int hi) Range(int[] v, int[] bases, int row)
        {
            int a = row * 2, total = v[a] + v[a + 1];
            return (Math.Max(0, total - (100 - bases[a + 1])), Math.Min(total, 100 - bases[a]));
        }

        /// Where the five sliders of these eight tuning values sit (what a slot keeps): a split row's place among the splits the
        /// vehicle can reach, in the order of what they do.
        public static int[] Capture(int[] values, int[] bases)
        {
            var s = new int[5];
            for (int r = 0; r < 3; r++)
            {
                int a = r * 2; var places = TuneScale.Positions(bases[a], bases[a + 1], values[a], values[a + 1]);
                int at = places.Count < 2 ? -1 : TuneScale.IndexOf(places, bases[a], bases[a + 1], values[a], values[a + 1]);
                s[r] = at < 0 ? -1 : Mathf.RoundToInt(at * 1000f / (places.Count - 1));
            }
            s[3] = values[6]; s[4] = values[7];
            return s;
        }

        /// The eight tuning values with a slot's sliders put on them (a new array): each split row on the reachable split nearest the
        /// slot's place on this vehicle's slider, its total kept; a row the slot does not set, or with nothing to tune here, stays.
        public static int[] Apply(int[] setting, int[] values, int[] bases)
        {
            var v = (int[])values.Clone();
            if (setting == null || setting.Length != 5) return v;
            for (int r = 0; r < 3; r++)
            {
                int a = r * 2; var places = TuneScale.Positions(bases[a], bases[a + 1], v[a], v[a + 1]);
                if (setting[r] < 0 || places.Count < 2) continue;
                var p = places[Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(setting[r], 0, 1000) / 1000f * (places.Count - 1)), 0, places.Count - 1)];
                v[a] = p.one; v[a + 1] = p.two;
            }
            for (int k = 0; k < 2; k++) { int s = setting[3 + k]; if (s == 0 || s == 50 || s == 100) v[6 + k] = s; }
            return v;
        }

        // ---- store version 1: the place in the order of the points (the slider before the accurate one)

        static int[] CaptureByPoints(int[] values, int[] bases)
        {
            var s = new int[5];
            for (int r = 0; r < 3; r++)
            {
                var (lo, hi) = Range(values, bases, r);
                s[r] = hi <= lo ? -1 : Mathf.Clamp(Mathf.RoundToInt((hi - values[r * 2]) * 1000f / (hi - lo)), 0, 1000);
            }
            s[3] = values[6]; s[4] = values[7];
            return s;
        }
        static int[] ApplyByPoints(int[] setting, int[] values, int[] bases)
        {
            var v = (int[])values.Clone();
            if (setting == null || setting.Length != 5) return v;
            for (int r = 0; r < 3; r++)
            {
                int a = r * 2; var (lo, hi) = Range(v, bases, r);
                if (setting[r] < 0 || hi <= lo) continue;
                float target = hi - Mathf.Clamp(setting[r], 0, 1000) / 1000f * (hi - lo);
                int one = v[a] + Mathf.RoundToInt((target - v[a]) / 5f) * 5;
                while (one > hi) one -= 5;
                while (one < lo) one += 5;
                if (one > hi) continue;
                int total = v[a] + v[a + 1];
                v[a] = one; v[a + 1] = total - one;
            }
            for (int k = 0; k < 2; k++) { int s = setting[3 + k]; if (s == 0 || s == 50 || s == 100) v[6 + k] = s; }
            return v;
        }

        /// The five in use still keep places in the order of the points (true until the tuning notice is answered). Once it is, they
        /// become version 2 here, on the vehicle at hand: after MIGRATE each tune keeps the split it gave this vehicle (a setting this
        /// vehicle cannot tune keeps its number); after KEEP MY SLIDER POSITIONS the numbers stay. A vehicle's own five are only ever
        /// in use on that vehicle, so theirs are turned on the vehicle they were set on.
        static bool ByPoints(Set set, int[] values, int[] bases)
        {
            if (set.version >= 2) return false;
            int answer = Options.ReflexSave.GetInt(OpenShell.TuningNoticeKey, 0);
            if (answer == 0) return true;
            if (answer != 2)
                foreach (var s in set.slots)
                {
                    if (!s.Filled) continue;
                    var now = Capture(ApplyByPoints(s.setting, values, bases), bases);
                    for (int r = 0; r < 3; r++) if (s.setting[r] >= 0 && now[r] >= 0) s.setting[r] = now[r];
                }
            set.version = 2; Write(set);
            return false;
        }

        // ------------------------------------------------------------------------------------------------ the selected tune

        /// The tuning ridden now is the selected tune's (after a slider moved, a bike preset was loaded).
        public static void Keep(int[] values, int[] bases)
        {
            var set = Cur; var s = set.slots[set.active]; var now = ByPoints(set, values, bases) ? CaptureByPoints(values, bases) : Capture(values, bases);
            if (s.Filled && s.setting.SequenceEqual(now)) return;
            s.setting = now; s.saved = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Write(set);
        }

        /// The eight values the selected tune gives this vehicle, null when they are the ones it has. A tune never set takes the vehicle's
        /// tuning instead (null: nothing to change).
        public static int[] Sync(int[] values, int[] bases)
        {
            var set = Cur; var s = set.slots[set.active];
            if (!s.Filled) { Keep(values, bases); return null; }
            var v = ByPoints(set, values, bases) ? ApplyByPoints(s.setting, values, bases) : Apply(s.setting, values, bases);
            return v.SequenceEqual(values) ? null : v;
        }

        public static void Rename(int i, string name)
        {
            var set = Cur; var s = i >= 0 && i < Count ? set.slots[i] : null; string n = CleanName(name); if (s == null || n.Length == 0 || n == s.name) return;
            s.name = n; Write(set);
        }

        /// Tests: forget the loaded stores (the next read takes the client save again).
        public static void Reload() { s_store = null; s_vehicles = null; }
    }
}
