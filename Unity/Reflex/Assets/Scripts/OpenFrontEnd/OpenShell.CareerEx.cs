// EXPANDED CAREER (OpenReflex/CareerExModel.cs, CareerExFlow.cs): the menus' side of a championship round.
//   launch    StartCareerExRound: the round's event (CareerExTracks.Resolve) as an ordinary single race with the career's AI, a full field
//             of 12, the event's default laps and the player's last vehicle / class / rider for the event; not a RECENT race and the
//             event's own setup is not touched (StartEvent). A round whose track is not installed is skipped instead (no points, no prize).
//   return    CareerExReturn (StartConnected, after any race scene): a recorded round is settled (seats, points, prize), a complete season
//             finished (medal, bonus), what is owed paid into the wallet; then the round card, or the championship hub (quit / failed load:
//             nothing recorded, the round is still next). A payment that fails stays owed and is tried again whenever the hub opens.
// The pages (mode page, pickers, hub, round card): OpenShell.CareerEx.Pages.cs, .Pickers.cs, .Hub.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.Options;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// Set by CareerExFlow.Leave: the round just recorded (variant, championship); the menus settle it and show its card.
        static (string variant, string champ)? s_returnCareerEx;
        /// The next StartEvent is a championship round's (not a RECENT race; CareerExFlow.Current kept).
        bool _careerExLaunch;

        public static void SetReturnCareerEx(string variant, string champId) => s_returnCareerEx = (variant, champId);

        /// Back from a championship round's race scene (or its quit / failed load): settle, pay, then the round card or the hub.
        bool CareerExReturn()
        {
            var round = CareerExFlow.Current;
            if (s_returnCareerEx == null && round == null) return false;
            string variant = s_returnCareerEx?.variant ?? round.variant, champ = s_returnCareerEx?.champ ?? round.champId, mode = round?.mode;
            bool recorded = s_returnCareerEx != null;
            s_returnCareerEx = null; CareerExFlow.Clear();
            s_returnEvent = null; s_returnFreeRide = false; s_returnPractice = false;
            _heroWalked = true;   // (the hub does not walk the bike in again)
            var save = CareerExStore.Load(variant, mode);
            if (save == null) { ShowCareerExHub(variant, champ); return true; }   // (not readable now: the hub says so; settled when it can be read)
            var settled = SettlePending(save);
            PayPending(save);
            if (!recorded) Debug.Log("[CareerEx] back without a result (quit or the load failed): " + variant + "/" + champ + " round " + (round != null ? round.index + 1 : 0) + " is still next");
            var shown = settled.LastOrDefault(x => x.champ.id == champ);
            if (shown.champ == null && settled.Count > 0) shown = settled[settled.Count - 1];
            if (shown.champ != null) ShowCareerExRoundCard(save, shown.champ, shown.index);
            else ShowCareerExHub(variant, champ);
            return true;
        }

        /// START ROUND: the round's event as a single race (above); its track missing: SKIP ROUND (status 3), the season finished when that
        /// was its last round, and the hub again.
        public void StartCareerExRound(CareerExSave s, CareerExChamp c, int i)
        {
            if (s == null || c?.rounds == null || i < 0 || i >= c.rounds.Length || c.state != CareerExRules.Running || c.rounds[i]?.status != CareerExRules.Pending)
            { Debug.LogWarning("[CareerEx] round " + (i + 1) + " of " + c?.id + " cannot be started"); return; }
            var round = c.rounds[i];
            var ev = CareerExTracks.Resolve(round.track);
            if (ev == null)
            {   // TRACK MISSING
                Debug.Log("[CareerEx] " + s.variant + "/" + c.id + " round " + (i + 1) + ": " + round.track + " is not installed: skipped");
                CareerExRules.Skip(c, i);
                FinishCareerExSeason(s, c);
                CareerExStore.Save(s);
                PayPending(s);
                ShowCareerExHub(s.variant, c.id);
                return;
            }
            CareerExFlow.Begin(new CareerExFlow.Round
            {
                variant = s.variant, mode = s.mode, champId = c.id, index = i, track = round.track, eventKey = ev.key,
                eventType = ev.ev.spec.type, location = ev.ev.spec.location,
            });
            CareerExStore.LastVariant = s.variant;
            _freeRide = false; _practice = false;
            _careerExLaunch = true;
            OpenSetup.PickedErosion = RxTrackWear.DefaultErosion;   // (a TRACK EROSION picked on a setup page left without launching is not the round's)
            StartEvent(ev, CareerExSetup(ev));
        }

        /// A round's setup (spec 2.2): the event's saved choices (vehicle, class, rider) with the career's AI difficulty, the full field of
        /// 12, the default laps, no roaming riders, the default weather; never practice. A copy: the event's own setup is not changed.
        public static OpenSetup CareerExSetup(OpenEvent ev)
        {
            var s = OpenHistory.SetupOf(ev.key).Clone();
            s.eventKey = ev.key;
            s.ai = CareerExAi();
            s.riders = RxRiderCap.Original;
            s.duration = -1; s.roam = 0; s.weather = -1; s.weatherIntensity = -1; s.practice = false;
            return s;
        }

        /// The career's AI (OPTIONS' CareerDifficulty 80 / 95 / 105 / 120) as a setup's AI OPPONENTS (1..4); ROOKIE (1) when unknown.
        public static int CareerExAi()
        {
            int i = Array.FindIndex(ReflexWorldFiles.AiSkills, a => a.skill == ReflexSettings.CareerDifficulty);
            return i < 0 ? 1 : Mathf.Clamp(i + 1, 1, ReflexWorldFiles.AiSkills.Length);
        }

        // ---- settle and pay (menus only: the profile cannot change while a ride session is open)

        /// Every recorded round of the save settled (points from SeriesPoints, the prize of its discipline and place) and every season whose
        /// last round that was finished (medal, bonus); saved when anything changed. The rounds settled, in order.
        public static List<(CareerExChamp champ, int index)> SettlePending(CareerExSave s)
        {
            var done = new List<(CareerExChamp, int)>();
            if (s?.champs == null) return done;
            var points = CareerExTracks.Points();
            bool changed = false;
            foreach (var c in s.champs.Where(x => x != null))
            {
                foreach (int i in CareerExRules.SettleRecorded(c, points, r => CareerExTracks.Prize((CareerExDiscipline)r.discipline, r.place).prize))
                {
                    var r = c.rounds[i];
                    Debug.Log($"[CareerEx] {s.variant}/{c.id} round {i + 1} ({r.name}) settled: place {r.place}, {r.points} points, prize {r.prize}; standings {CareerExRules.YourPlace(c)}");
                    done.Add((c, i)); changed = true;
                }
                changed |= FinishCareerExSeason(s, c);
            }
            if (changed) CareerExStore.Save(s);
            return done;
        }

        /// The season of a championship ended once its last round is settled or skipped: the medal and its bonus (CareerExTracks.Bonus). Not
        /// saved here. False when the season is not complete (or not running).
        public static bool FinishCareerExSeason(CareerExSave s, CareerExChamp c)
        {
            if (c == null || !CareerExRules.FinishSeason(c, m => CareerExTracks.Bonus(c, m), out int medal)) return false;
            Debug.Log($"[CareerEx] {s?.variant}/{c.id} season {c.season + 1} finished: standings {CareerExRules.YourPlace(c)}, medal {medal}, bonus {c.bonus}");
            return true;
        }

        /// What the save owes the player paid into the wallet (CoreGarageProfile.AddCredits), write-ahead (CareerExRules.Pay: each amount is
        /// marked paid in the saved progress before it is paid, un-marked again when the wallet refuses it); the profile read again after a
        /// payment (the credits shown). What could not be paid stays owed: "[CareerEx] payment pending" in the log. False when something is
        /// still owed.
        public static bool PayPending(CareerExSave s)
        {
            if (s?.champs == null) return true;
            bool all = true; int total = 0;
            foreach (var c in s.champs.Where(x => x != null))
            {
                if (CareerExRules.Owed(c) <= 0) continue;
                bool unsaved = false;
                int paid = CareerExRules.Pay(c, () => { bool ok = CareerExStore.Save(s); unsaved |= !ok; return ok; }, CoreGarageProfile.AddCredits, out bool refused);
                if (refused) { all = false; Debug.LogWarning("[CareerEx] payment pending: " + (unsaved ? "the progress could not be written" : CoreGarageProfile.Error ?? "refused") + " (" + CareerExRules.Owed(c) + " CR owed by " + s.variant + "/" + c.id + ")"); }
                if (paid > 0) Debug.Log($"[CareerEx] {s.variant}/{c.id}: {paid} CR paid");
                total += paid;
            }
            if (total > 0) { try { ReflexProfile.Open(); } catch (Exception e) { Debug.LogWarning("[CareerEx] profile not read again: " + e.Message); } }
            return all;
        }

        // ---- seasons

        /// START SEASON / NEW SEASON of a championship of the save's variant: its pool now (CareerExTracks.Championships; CUSTOM keeps the
        /// player's order), saved. False (nothing changed) when the variant has no such championship, its pool is under 3 tracks, or a
        /// season is running.
        public static bool StartCareerExSeason(CareerExSave s, string champId)
        {
            var def = CareerExTracks.Championships(s).FirstOrDefault(x => x.id == champId);
            if (def.id == null) { Debug.LogWarning("[CareerEx] " + s?.variant + " has no championship " + champId); return false; }
            var c = CareerExRules.Champ(s, def.id, def.title);
            if (c.state == CareerExRules.Running) return false;
            PayPending(s);   // (what is still owed after this is carried into the new season: CareerExRules.CarryOwed)
            if (!CareerExRules.StartSeason(c, s.variant, def.pool, s.variant == CareerExIds.Custom)) { Debug.LogWarning("[CareerEx] " + s.variant + "/" + champId + ": " + def.pool.Count + " tracks, a season needs " + CareerExRules.MinRounds); return false; }
            Debug.Log($"[CareerEx] {s.variant}/{c.id} season {c.season + 1} started: " + string.Join(" | ", c.rounds.Select(r => r.name)));
            CareerExStore.Save(s);
            return true;
        }

        /// RESET of a championship: no season, no medals (CUSTOM keeps its track list, which is the save's). Saved.
        public static void ResetCareerEx(CareerExSave s, string champId)
        {
            var c = s?.champs?.FirstOrDefault(x => x != null && x.id == champId);
            if (c == null) return;
            PayPending(s);   // (what is still owed after this is kept: CareerExRules.CarryOwed)
            CareerExRules.ResetChamp(c);
            Debug.Log("[CareerEx] " + s.variant + "/" + champId + " reset");
            CareerExStore.Save(s);
        }
    }
}
