// EXPANDED CAREER (OpenReflex/CareerExModel.cs): a championship round in the race scene. The round is launched from the menus
// (OpenShell.CareerEx.cs: StartCareerExRound, Begin) as an ordinary single race of its event; the results page (OwnRaceResults) offers
// CONTINUE CHAMPIONSHIP instead of RACE AGAIN while InRound, and that press is final: Record records the rows raw in the variant's save
// (file I/O only: the profile cannot change while a ride session is open; when that fails the page offers TRY AGAIN or leaving without the
// result) and Leave goes back to the menus, where the round is settled and paid (OpenShell.CareerExReturn). The pause page's RESTART runs the round again (nothing recorded); quitting from the pause page or a load that
// failed records nothing (the round stays next). Online races and championship weekend stages never count; any other launch clears the
// round (OpenShell.StartEvent).
using System;
using System.Linq;
using Reflex.Port.OriginalWorld;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OpenFrontEnd
{
    public static class CareerExFlow
    {
        /// The round being ridden: its save (variant, mode), championship and index, the track key it was frozen with, and what identifies
        /// its session (OriginalWorldRuntime.EventIdentity "<EventType>/<Location>#<generation>").
        public sealed class Round
        {
            public string variant, mode, champId, track, eventKey, eventType, location;
            public int index;
            public override string ToString() => variant + "/" + champId + " round " + (index + 1) + " (" + eventKey + ")";
        }

        public static Round Current { get; private set; }
        public static void Begin(Round round) { Current = round; Debug.Log("[CareerEx] round launched: " + round); }
        public static void Clear() => Current = null;

        /// The running session is the current round's race (offline, not a weekend stage, the round's event type and location).
        public static bool InRound(OriginalWorldRuntime rt)
        {
            var r = Current;
            return r != null && rt && !ChampWeekendFlow.InStage && rt.EventIdentity != null
                   && rt.EventIdentity.StartsWith(r.eventType + "/" + r.location + "#", StringComparison.Ordinal);
        }

        /// The results' rows as the save keeps them: YOU is the one local row (SPLIT SCREEN's second rider is a rival row, "Player 2").
        public static CareerExRow[] Rows(OwnRaceResultsSnapshot snap) =>
            snap?.Rows == null ? new CareerExRow[0] : snap.Rows.Where(r => r != null).Select(r => new CareerExRow { name = r.Name, you = r.IsLocal, position = r.Position }).ToArray();

        /// CONTINUE CHAMPIONSHIP: the round's result recorded in its save (not settled: the menus do that). null when it was recorded, or
        /// there is nothing to record (no round; the round not pending any more); else why the result could not be saved: the results
        /// page says so and offers TRY AGAIN or leaving without it (Leave(false)).
        public static string Record(OwnRaceResultsSnapshot snap)
        {
            var r = Current;
            if (r == null) { Debug.LogWarning("[CareerEx] CONTINUE CHAMPIONSHIP without a round"); return null; }
            try
            {
                var rows = Rows(snap);
                var save = CareerExStore.Load(r.variant, r.mode);
                if (save == null) return "the championship progress could not be read: " + CareerExStore.LoadError?.ToLowerInvariant();
                var c = save.champs.FirstOrDefault(x => x != null && x.id == r.champId);
                if (!CareerExRules.Record(c, r.index, r.track, rows)) { Debug.LogWarning("[CareerEx] " + r + ": the result was not recorded (the round is not pending any more)"); return null; }
                if (!CareerExStore.Save(save)) { Debug.LogWarning("[CareerEx] " + r + ": the result could not be saved"); return "the championship progress could not be written"; }
                Debug.Log("[CareerEx] " + r + " recorded: " + string.Join(", ", rows.OrderBy(x => x.position).Select(x => x.position + " " + x.name + (x.you ? " (you)" : ""))));
                return null;
            }
            catch (Exception e) { Debug.LogException(e); return e.Message; }
        }

        /// Back to the menus (OpenShell.CareerExReturn): recorded, the round's card; else (the player left without the result) the hub, the
        /// round still next.
        public static void Leave(bool recorded)
        {
            var r = Current;
            if (r != null && recorded) OpenShell.SetReturnCareerEx(r.variant, r.champId);
            else if (r != null) Debug.LogWarning("[CareerEx] " + r + ": left without saving the result");
            OriginalPauseMenu.QuitToFrontEnd();
        }
    }
}
