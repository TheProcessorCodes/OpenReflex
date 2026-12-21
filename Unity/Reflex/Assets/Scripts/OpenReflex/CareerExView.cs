// EXPANDED CAREER (CareerExModel.cs): what the pages decide without Unity (OpenFrontEnd/OpenShell.CareerEx.Pages*.cs draw it): the hub's
// START button for a championship, CUSTOM's track picks (toggle, select all, whether they can be saved) and whether EDIT TRACKS resets a
// season. Tested in Tests/EditMode/CareerExViewTests.cs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Reflex.Port.RxCore
{
    public static class CareerExView
    {
        /// What the hub's START button does for a championship.
        public enum Action { StartSeason, StartRound, SkipRound, NewSeason, NeedsTracks, Waiting }

        /// The championship's START: START SEASON (no season yet), START ROUND n (the next round's track installed), SKIP ROUND n (it is not),
        /// NEW SEASON (the season is over), NeedsTracks (no season running and a pool under MinRounds), Waiting (a running season without a
        /// pending round: a result not settled yet). round: the round it starts or skips (0-based), else -1.
        public static Action StartOf(CareerExChamp c, int poolCount, Func<string, bool> installed, out int round)
        {
            round = -1;
            bool running = c != null && c.state == CareerExRules.Running;
            if (!running && poolCount < CareerExRules.MinRounds) return Action.NeedsTracks;
            if (c == null || c.state == CareerExRules.Idle) return Action.StartSeason;
            if (c.state == CareerExRules.Done) return Action.NewSeason;
            round = CareerExRules.NextRound(c);
            if (round < 0) return Action.Waiting;
            return installed == null || installed(c.rounds[round].track) ? Action.StartRound : Action.SkipRound;
        }

        /// The START button's label.
        public static string StartLabel(Action a, int round) =>
            a == Action.StartSeason ? "START SEASON" : a == Action.StartRound ? "START ROUND " + (round + 1) : a == Action.SkipRound ? "SKIP ROUND " + (round + 1)
            : a == Action.NewSeason ? "NEW SEASON" : a == Action.NeedsTracks ? "START SEASON" : "START ROUND";

        /// EDIT TRACKS (CUSTOM) restarts a running season once a round of it was raced or skipped: the page asks first.
        public static bool EditResetsSeason(CareerExChamp c) =>
            c != null && c.state == CareerExRules.Running && (c.rounds ?? new CareerExRound[0]).Any(r => r != null && r.status != CareerExRules.Pending);

        // ---- CUSTOM's picks (track keys in play order)

        /// Picks a track (appended: the next round) or drops it. False (nothing changed) when it would be the MaxCustom + 1st.
        public static bool Toggle(List<string> picked, string key)
        {
            if (picked == null || string.IsNullOrEmpty(key)) return false;
            if (picked.Remove(key)) return true;
            if (picked.Count >= CareerExRules.MaxCustom) return false;
            picked.Add(key);
            return true;
        }

        /// SELECT ALL of a filter: every track of it picked (in the order given, after the picks already made, up to MaxCustom); when every
        /// one of them is picked already, all of them dropped instead. The number of tracks picked (+) or dropped (-).
        public static int ToggleAll(List<string> picked, IEnumerable<string> keys)
        {
            if (picked == null || keys == null) return 0;
            var list = keys.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
            if (list.Count == 0) return 0;
            if (list.All(picked.Contains)) { foreach (var k in list) picked.Remove(k); return -list.Count; }
            int n = 0;
            foreach (var k in list)
            {
                if (picked.Contains(k)) continue;
                if (picked.Count >= CareerExRules.MaxCustom) break;
                picked.Add(k); n++;
            }
            return n;
        }

        /// SHUFFLE: the picks put in a random order (seed), never the order they had (a list of 2 swaps). False (nothing changed) under 2 picks.
        public static bool Shuffle(List<string> picked, uint seed)
        {
            if (picked == null || picked.Count < 2) return false;
            var before = picked.ToList();
            for (int tries = 0; tries < 8; tries++)
            {
                CareerExRules.Shuffle(picked, seed + (uint)tries * 0x9E3779B9u);
                if (!picked.SequenceEqual(before)) return true;
            }
            picked.Add(picked[0]); picked.RemoveAt(0);   // (every try came back the same: the first round goes last)
            return true;
        }

        /// Why the picks cannot be saved (null: they can): fewer than MinRounds installed tracks, more than MaxCustom.
        public static string SaveBlocked(int installedPicked, int picked)
        {
            if (installedPicked < CareerExRules.MinRounds) return "PICK AT LEAST " + CareerExRules.MinRounds + " TRACKS" + (installedPicked > 0 ? " (" + (CareerExRules.MinRounds - installedPicked) + " MORE)" : "");
            if (picked > CareerExRules.MaxCustom) return "AT MOST " + CareerExRules.MaxCustom + " TRACKS";
            return null;
        }

        // ---- words

        /// 1 -> "1ST", 22 -> "22ND"; 0 or less -> "-".
        public static string Ordinal(int n)
        {
            if (n <= 0) return "-";
            int t = n % 100;
            return n + (t >= 11 && t <= 13 ? "TH" : n % 10 == 1 ? "ST" : n % 10 == 2 ? "ND" : n % 10 == 3 ? "RD" : "TH");
        }

        public static string MedalName(int medal) => medal == 0 ? "GOLD" : medal == 1 ? "SILVER" : medal == 2 ? "BRONZE" : "NO MEDAL";

        /// "1,250 CR".
        public static string Credits(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " CR";

        /// A championship's progress in a few words: "NOT STARTED", "SEASON 2 · ROUND 3/10", "SEASON 1 OVER · 2ND".
        public static string Progress(CareerExChamp c)
        {
            if (c == null || c.state == CareerExRules.Idle) return c != null && c.seasonsDone > 0 ? "SEASON " + (c.season + 1) : "NOT STARTED";
            int n = c.rounds?.Length ?? 0;
            if (c.state == CareerExRules.Done) return "SEASON " + (c.season + 1) + " OVER · " + Ordinal(CareerExRules.YourPlace(c));
            int done = (c.rounds ?? new CareerExRound[0]).Count(r => r != null && r.status != CareerExRules.Pending);
            return "SEASON " + (c.season + 1) + " · ROUND " + Math.Min(n, done + 1) + "/" + n;
        }
    }
}
