// EXPANDED CAREER (OpenReflex/CareerExModel.cs): which tracks the championships race. Every lap race of the browser's events (OpenContent.Events)
// is classified by game and discipline: the Reflex events (installed DLC included), the imported MX vs ATV Alive races (AliveLevels: Alive's
// Nationals and Short tracks race as Nationals), the imported MX vs ATV Untamed tracks (OpenContent.UntamedSectionOf) and the imported
// MX vs ATV Unleashed races (UnleashedLevels: Supercross and Nationals) and the imported MX Unleashed (PS2) races (UNL_Mxu...: Supercross and
// Nationals, a game of its own). Every game the GAME LIBRARY imports is in (CareerExGame): its
// tracks are in the pools as soon as the import ends (the importers rebuild OpenContent.Events, which All follows). Out: Free Ride,
// Freestyle and the other activities, restored levels, hand-made custom tracks, broken tracks, Untamed's Extras.
// Also the game's points and prize tables (SeriesPoints) the rounds pay from.
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.FrontEnd;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OpenFrontEnd
{
    public static class CareerExTracks
    {
        /// Tests / showcase: the tracks All yields instead of the install's (null: the install).
        public static Func<IEnumerable<CareerExTrack>> SourceOverride;

        static List<CareerExTrack> s_all;
        static IReadOnlyList<OpenEvent> s_source;
        static int s_rescanAt;
        const int RescanMs = 2000;

        /// The tracks of a classified event; null when the event is out of the expanded career.
        public static CareerExTrack Classify(OpenEvent e)
        {
            if (e?.ev == null || e.freeRide || e.Broken || e.ev.freeRideOf != null || string.IsNullOrEmpty(e.ev.location)) return null;
            string act = e.activity;
            if (act != "National" && act != "Supercross" && act != "WaypointRace") return null;
            CareerExGame game; CareerExDiscipline? d; string key;
            if (e.Untamed)
            {
                game = CareerExGame.Untamed; d = UntamedDiscipline(OpenContent.UntamedSectionOf(e.mod)); key = "ut:" + act + ":" + e.mod.id;
            }
            else if (e.Custom || e.Restored) return null;
            else if (e.MxUnleashed) { game = CareerExGame.MxUnleashed; d = ByActivity(act); key = "ev:" + e.key; }   // MX Unleashed (PS2): a game of its own, before the PC Unleashed
            else if (e.Unleashed) { game = CareerExGame.Unleashed; d = ByActivity(act); key = "ev:" + e.key; }
            else if (e.Alive)
            {
                game = CareerExGame.Alive; key = "ev:" + e.key;
                switch (AliveLevels.Get(e.ev.location)?.race?.activity)
                {
                    case "National": case "ShortTrack": d = CareerExDiscipline.Nationals; break;
                    case "Supercross": d = CareerExDiscipline.Supercross; break;
                    default: d = ByActivity(act); break;
                }
            }
            else { game = CareerExGame.Reflex; d = ByActivity(act); key = "ev:" + e.key; }
            if (d == null) return null;
            return new CareerExTrack
            {
                key = key, eventKey = e.key, activity = act, game = game, discipline = d.Value,
                name = (e.locationName ?? e.ev.location) + (e.ev.spec.trackId > 0 ? " TRACK " + (e.ev.spec.trackId + 1) : ""),
            };
        }
        static CareerExDiscipline? ByActivity(string act) =>
            act == "National" ? CareerExDiscipline.Nationals : act == "Supercross" ? CareerExDiscipline.Supercross : act == "WaypointRace" ? CareerExDiscipline.Waypoint : (CareerExDiscipline?)null;
        static CareerExDiscipline? UntamedDiscipline(OpenContent.UntamedSection s)
        {
            switch (s)
            {
                case OpenContent.UntamedSection.Supercross: return CareerExDiscipline.Supercross;
                case OpenContent.UntamedSection.Nationals: return CareerExDiscipline.Nationals;
                case OpenContent.UntamedSection.Supermoto: return CareerExDiscipline.Supermoto;
                case OpenContent.UntamedSection.Opencross: return CareerExDiscipline.Opencross;
                case OpenContent.UntamedSection.EnduroCross: return CareerExDiscipline.EnduroCross;
                case OpenContent.UntamedSection.Minimoto: return CareerExDiscipline.Minimoto;
                case OpenContent.UntamedSection.Waypoint: return CareerExDiscipline.Waypoint;
                default: return null;   // Extras, Freestyle, Free Ride
            }
        }

        /// Mods/Tracks rescanned at most every 2 s (TrackMods.Refresh walks the whole Mods folder).
        static void Rescan()
        {
            int now = Environment.TickCount;
            if (s_all != null && unchecked(now - s_rescanAt) < RescanMs) return;
            s_rescanAt = now;
            try { TrackMods.Refresh(); } catch (Exception ex) { Debug.LogWarning("[CareerEx] tracks rescan: " + ex.Message); }
        }

        /// Every raceable track (browser order; one per key). Cached until the events change (OpenContent rebuilds them on a Mods/Tracks
        /// change and after Reset).
        public static IReadOnlyList<CareerExTrack> All()
        {
            if (SourceOverride != null) return (SourceOverride() ?? Enumerable.Empty<CareerExTrack>()).Where(t => t != null).GroupBy(t => t.key).Select(g => g.First()).ToList();
            Rescan();
            var events = OpenContent.Events;
            if (s_all != null && ReferenceEquals(events, s_source)) return s_all;
            var list = new List<CareerExTrack>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in events)
            {
                CareerExTrack t;
                try { t = Classify(e); } catch (Exception ex) { Debug.LogWarning("[CareerEx] " + e?.key + ": " + ex.Message); continue; }
                if (t != null && seen.Add(t.key)) list.Add(t);
            }
            s_source = events; s_all = list;
            return list;
        }

        /// Forgets the cached tracks and tables (the game folder changed).
        public static void Reset() { s_all = null; s_source = null; s_points = null; s_prize.Clear(); }

        /// The tracks of a game (null: every game) and discipline.
        public static IReadOnlyList<CareerExTrack> Pool(CareerExGame? game, CareerExDiscipline d) => All().Where(t => t.discipline == d && (game == null || t.game == game.Value)).ToList();
        public static int Count(CareerExGame g, CareerExDiscipline d) => All().Count(t => t.game == g && t.discipline == d);
        /// At least one raceable track of that game.
        public static bool Imported(CareerExGame g) => All().Any(t => t.game == g);
        /// COMBINED / FOCUSED / CUSTOM are offered once any imported game (Alive, Untamed, Unleashed, MX Unleashed) has a raceable track.
        public static bool ExpansionAvailable => All().Any(t => t.game != CareerExGame.Reflex);
        /// The disciplines with at least `min` tracks of a game (null: every game), in enum order.
        public static IEnumerable<CareerExDiscipline> Disciplines(CareerExGame? g, int min = CareerExRules.MinRounds) =>
            ((CareerExDiscipline[])Enum.GetValues(typeof(CareerExDiscipline))).Where(d => Pool(g, d).Count >= min).ToList();
        /// A pool track by key (null when it is not installed now).
        public static CareerExTrack Find(string trackKey) => string.IsNullOrEmpty(trackKey) ? null : All().FirstOrDefault(t => t.key == trackKey);

        /// Tests / showcase: whether a round key is installed (null: Resolve). The pages ask Installed, never Resolve, for TRACK MISSING.
        public static Func<string, bool> InstalledOverride;
        /// The round key's track is installed now (TRACK MISSING / SKIP ROUND when not).
        public static bool Installed(string trackKey) => InstalledOverride != null ? InstalledOverride(trackKey) : Resolve(trackKey) != null;

        /// The event a round key rides now: "ev:<key>" OpenContent.Find, "ut:<activity>:<mod id>" the Untamed track's race. Null when it is not
        /// installed (or broken).
        public static OpenEvent Resolve(string trackKey)
        {
            if (string.IsNullOrEmpty(trackKey)) return null;
            Rescan();
            if (trackKey.StartsWith("ev:", StringComparison.Ordinal))
            {
                var e = OpenContent.Find(trackKey.Substring(3));
                return e == null || e.Broken || e.freeRide ? null : e;
            }
            if (trackKey.StartsWith("ut:", StringComparison.Ordinal))
            {
                int colon = trackKey.IndexOf(':', 3);
                if (colon < 0) return null;
                string act = trackKey.Substring(3, colon - 3), id = trackKey.Substring(colon + 1);
                return OpenContent.Events.FirstOrDefault(e => e.Untamed && !e.Broken && e.mod.id == id && e.activity == act);
            }
            return null;
        }

        // ---- points and prizes

        static Dictionary<int, int> s_points;

        /// SeriesPoints, SeriesPointId 1 by place (12 .. 1, 0 from 13th), as the online weekend reads it; CareerExRules.DefaultPointsOf
        /// when the table is not read.
        public static Func<int, int> Points()
        {
            if (s_points == null)
            {
                var p = new Dictionary<int, int>();
                try
                {
                    foreach (var r in FeTables.Shared.Rows("SeriesPoints"))
                        if (FeTables.I(r, "SeriesPointId") == 1) { int place = FeTables.I(r, "Place"); if (place >= 1 && !p.ContainsKey(place)) p[place] = FeTables.I(r, "Points", 0); }
                }
                catch (Exception e) { Debug.LogWarning("[CareerEx] SeriesPoints: " + e.Message); }
                if (p.Count == 0) { Debug.Log("[CareerEx] no SeriesPoints table read: the default 12 .. 1"); return CareerExRules.DefaultPointsOf; }
                s_points = p;
            }
            var pts = s_points;
            return place => pts.TryGetValue(place, out int v) ? Math.Max(0, v) : 0;
        }

        /// A discipline's prize table: the SeriesPoints rows of P(d), its Reward per place and BonusReward for places 1-3.
        public sealed class PrizeTable
        {
            public int pointId = -1;
            public int[] rewards = new int[0], bonus = new int[0];
            /// How P was chosen ("series 12 (lowest)", "median of ...", "fallback: ...").
            public string source;
        }
        static readonly Dictionary<CareerExDiscipline, PrizeTable> s_prize = new Dictionary<CareerExDiscipline, PrizeTable>();

        /// The Reflex activity whose career series price a discipline.
        public static string BaseActivity(CareerExDiscipline d)
        {
            switch (d)
            {
                case CareerExDiscipline.Supercross: case CareerExDiscipline.EnduroCross: case CareerExDiscipline.Minimoto: return "Supercross";
                case CareerExDiscipline.Waypoint: return "WaypointRace";
                default: return "National";
            }
        }

        /// P(d): the SeriesPointId of the lowest SeriesId whose EventTypeId is a Reflex event type of the discipline's base activity; when that
        /// entry series pays under a quarter of the fallback (places 1-12 summed), the median SeriesPointId of those series. Read once, logged.
        public static PrizeTable Table(CareerExDiscipline d)
        {
            if (s_prize.TryGetValue(d, out var cached)) return cached;
            var table = new PrizeTable(); bool failed = false;
            try
            {
                string act = BaseActivity(d);
                var t = FeTables.Shared;
                var types = new HashSet<int>(ReflexEvents.All.Where(e => e.spec.type == act && e.trackMod == null && !e.aliveRace && !e.restored
                                                                         && e.tables != "AliveConvertedMaps" && e.tables != "UnleashedConvertedMaps").Select(e => e.spec.typeId));
                var series = t.Rows("Series").Where(r => FeTables.I(r, "SeriesId") > -1 && types.Contains(FeTables.I(r, "EventTypeId")) && FeTables.I(r, "SeriesPointId") >= 0)
                              .OrderBy(r => FeTables.I(r, "SeriesId")).ToList();
                if (series.Count > 0)
                {
                    int p = FeTables.I(series[0], "SeriesPointId");
                    Fill(table, t, p); table.source = "series " + FeTables.I(series[0], "SeriesId") + " (lowest of " + series.Count + ")";
                    if (table.rewards.Take(12).Sum() * 4 < CareerExRules.DefaultPrize.Sum())
                    {
                        var ids = series.Select(r => FeTables.I(r, "SeriesPointId")).OrderBy(x => x).ToList();
                        int median = ids[ids.Count / 2];
                        string low = table.source + " paid " + table.rewards.Take(12).Sum();
                        Fill(table, t, median); table.source = "median SeriesPointId of " + series.Count + " series (" + low + ")";
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[CareerEx] prize table " + d + ": " + e.Message); table = new PrizeTable(); failed = true; }
            if (table.rewards.Length == 0) { table.pointId = -1; table.rewards = (int[])CareerExRules.DefaultPrize.Clone(); table.source = "fallback: no SeriesPoints rewards read"; }
            if (table.bonus.Length < 3 || table.bonus.Take(3).All(b => b <= 0)) table.bonus = (int[])CareerExRules.DefaultBonus.Clone();
            if (failed) return table;   // (the tables did not read: asked again next time)
            Debug.Log($"[CareerEx] prize {d}: P {table.pointId} ({table.source}), rewards {string.Join(" ", table.rewards)}, bonus {string.Join(" ", table.bonus)}");
            return s_prize[d] = table;
        }
        static void Fill(PrizeTable table, FeTables t, int pointId)
        {
            var rows = t.Rows("SeriesPoints").Where(r => FeTables.I(r, "SeriesPointId") == pointId && FeTables.I(r, "Place") >= 1).GroupBy(r => FeTables.I(r, "Place")).OrderBy(g => g.Key).ToList();
            int n = rows.Count == 0 ? 0 : rows.Last().Key;
            table.pointId = pointId;
            table.rewards = new int[n]; table.bonus = new int[Math.Min(3, n)];
            foreach (var g in rows)
            {
                table.rewards[g.Key - 1] = Math.Max(0, FeTables.I(g.First(), "Reward", 0));
                if (g.Key <= 3) table.bonus[g.Key - 1] = Math.Max(0, FeTables.I(g.First(), "BonusReward", 0));
            }
        }

        /// A round's prize for a place (Reward of P(d); at least 25 for a place in the table, 0 past it or for no place) and the season bonus
        /// of that place (BonusReward for 1st-3rd, else 0).
        public static (int prize, int bonus) Prize(CareerExDiscipline d, int place)
        {
            if (place < 1) return (0, 0);
            var t = Table(d);
            int prize = place <= t.rewards.Length ? Math.Max(25, t.rewards[place - 1]) : 0;
            int bonus = place <= 3 && place <= t.bonus.Length ? t.bonus[place - 1] : 0;
            return (prize, bonus);
        }

        /// The season bonus of a championship's medal (0 gold, 1 silver, 2 bronze): the bonus of the discipline most of its rounds race (CUSTOM
        /// mixes them; ties: the first in enum order).
        public static int Bonus(CareerExChamp c, int medal)
        {
            if (medal < 0 || medal > 2 || c?.rounds == null || c.rounds.Length == 0) return 0;
            var d = (CareerExDiscipline)c.rounds.GroupBy(r => r.discipline).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            return Prize(d, medal + 1).bonus;
        }

        // ---- championships

        /// The championships of a save's variant: COMBINED one per discipline with at least MinRounds tracks (enum order); FOCUSED exactly one,
        /// the game's discipline (its pool may be short: the page greys it); CUSTOM one, "custom", of the saved tracks in their order (tracks
        /// not installed now are left out).
        public static List<(string id, string title, IReadOnlyList<CareerExTrack> pool)> Championships(CareerExSave s)
        {
            var list = new List<(string, string, IReadOnlyList<CareerExTrack>)>();
            string v = s?.variant;
            if (v == CareerExIds.Combined)
            {
                foreach (CareerExDiscipline d in Enum.GetValues(typeof(CareerExDiscipline)))
                {
                    var pool = Pool(null, d);
                    if (pool.Count >= CareerExRules.MinRounds) list.Add((CareerExIds.Champ(d), CareerExIds.Title(d), pool));
                }
            }
            else if (CareerExIds.TryFocused(v, out var g, out var fd))
                list.Add((CareerExIds.Champ(fd), CareerExIds.Title(g) + " " + CareerExIds.Title(fd), Pool(g, fd)));
            else if (v == CareerExIds.Custom)
            {
                var all = All().ToDictionary(t => t.key, StringComparer.Ordinal);
                var pool = (s.customTracks ?? new string[0]).Where(k => k != null && all.ContainsKey(k)).Distinct().Select(k => all[k]).ToList();
                list.Add((CareerExIds.CustomChamp, "CUSTOM", pool));
            }
            return list;
        }
    }
}
