// ACCURATE VEHICLE TUNING, the one-time notice (OpenReflex/TuneScale.cs: the engine / suspension / tires sliders now go by what a setting
// really does). The first start of a version with the accurate sliders asks, once ever, what to do with the setups made on the old ones:
//
//   MIGRATE MY SETUPS           every vehicle and bike preset keeps riding exactly as it does (the stored points stay); the sliders
//                               simply show where each setup really sits (often one step short of an end)
//   KEEP MY SLIDER POSITIONS    every slider stays where the player left it: each pair's points move to the split that has that place on
//                               the accurate slider (TuneScale.KeepPlace), so the vehicle gets what the position stands for
//
// Asked only when the two answers differ for something the player has (an owned vehicle of the open garage mode, a bike preset): a new
// profile and a profile of stock or in-order setups never see it, and are marked as settled at once (setups made on the accurate slider
// must never be asked about later). Back does nothing: the question stays until it is answered; a game closed on it asks again.
//
// The client save (shared by every build that reads save.json):
//   "Garage.AccurateTuning"            0 not settled, 1 MIGRATE, 2 KEEP POSITIONS, 3 nothing to ask
//   "Garage.AccurateTuning.Career" / ".Unlocked"   that garage mode's vehicles are settled (the other mode's profile is a file of its own:
//                               after KEEP POSITIONS it is moved the first time it is opened; a mode without a profile yet is settled, its
//                               profile will be a copy of settled setups)
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.FrontEnd;
using Reflex.Port.Options;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        public const string TuningNoticeKey = "Garage.AccurateTuning";
        const int TuningUnsettled = 0, TuningMigrated = 1, TuningKeptPlaces = 2, TuningNothing = 3;
        static string TuningModeKey(bool unlocked) => TuningNoticeKey + (unlocked ? ".Unlocked" : ".Career");

        bool _tuningNoticeDue;

        /// The model's DefaultEngine1 / 2, DefaultSuspension1 / 2, DefaultTire1 / 2 (null: no such model in this install).
        internal static int[] TuningDefaults(int model)
        {
            var row = FeGarageData.Unique("VehicleModel", "VehicleModelId", model);
            return row == null ? null : OuTuneRow.Columns.Take(6).Select(c => FeTables.I(row, "Default" + c, 0)).ToArray();
        }

        /// The owned vehicles of the open profile whose points KEEP MY SLIDER POSITIONS would move: (PlayerVehicleId, the new eight values).
        internal static List<(int vehicle, int[] values)> TuningMoves()
        {
            var moves = new List<(int, int[])>();
            var p = ReflexProfile.Current; if (p == null) return moves;
            var tt = p.T("PlayerVehicleTuning"); var pv = p.T("PlayerVehicle");
            for (int r = 0; r < tt.rows; r++)
            {
                int vehicle = tt.Int("PlayerVehicleId", r), vr = pv.Find("PlayerVehicleId", vehicle);
                if (vr < 0) continue;
                var next = TuneScale.KeepPlaces(OuTuneRow.Columns.Select(c => tt.Int(c, r, 0)).ToArray(), TuningDefaults(pv.Int("VehicleModelId", vr)));
                if (next != null) moves.Add((vehicle, next));
            }
            return moves;
        }

        /// Start of the shell (the hub is coming up): settles what needs no question, and notes that the question is due.
        void TuningNoticeStart()
        {
            _tuningNoticeDue = false;
            if (!Reflex.Port.RxCore.Bridge.OpenReflexSelector.UseOpenReflex) return;
            try
            {
                if (!ReflexProfile.Open().Result || ReflexProfile.Current == null) return;
                bool unlocked = CoreGarageProfile.UnlockEverythingEnabled;
                int answer = ReflexSave.GetInt(TuningNoticeKey, TuningUnsettled);
                if (answer != TuningUnsettled) { TuningSettleMode(answer, unlocked); return; }
                if (TuningMoves().Count == 0 && GaragePresets.TuningMoves() == 0) { TuningAnswer(TuningNothing); return; }
                // (tests and probes that start the shell without its first-run pages: not asked, and not settled either)
                if (SkipIntro || Environment.GetEnvironmentVariable("REFLEX_NO_WELCOME") == "1") return;
                _tuningNoticeDue = true;
            }
            catch (Exception e) { Debug.LogWarning("[TuningNotice] " + e.Message); }
        }

        /// Each frame: the question comes up on the hub once the menu takes input (after the 3D intro).
        void TuningNoticeUpdate()
        {
            if (!_tuningNoticeDue || Current != Screen.Main || IntroBlocksInput || PopupOpen) return;
            _tuningNoticeDue = false;
            ShowTuningNotice();
        }

        /// The question (tests: also on request).
        public void ShowTuningNotice()
        {
            int vehicles = TuningMoves().Count, presets = GaragePresets.TuningMoves();
            string what = (vehicles > 0 ? vehicles + (vehicles == 1 ? " vehicle" : " vehicles") : "") + (vehicles > 0 && presets > 0 ? " and " : "")
                        + (presets > 0 ? presets + (presets == 1 ? " bike preset" : " bike presets") : "");
            OpenPopup("popup-tuning-notice", "VEHICLE TUNING IS NOW ACCURATE", null,
                "The engine, suspension and tire sliders now follow what each setting really does: every step toward an end is stronger, and the end is the strongest setting your vehicle has. "
                + "Before, the strongest setting was often one step short of the end. Each slider also shows its real effect in numbers.\n\n"
                + (what.Length > 0 ? "This matters for " + what + " you tuned on the old sliders.\n\n" : "")
                + "MIGRATE MY SETUPS: your vehicles keep riding exactly as they do now. The sliders move to show where each setup really sits.\n\n"
                + "KEEP MY SLIDER POSITIONS: the sliders stay where you left them, so your vehicles get what those positions really stand for and may ride a little differently.\n\n"
                + "You are asked this once.",
                null, 0, true,
                ("MIGRATE MY SETUPS", "popup-tuning-migrate", () => { TuningAnswer(TuningMigrated); _statusText.text = "VEHICLE TUNING  ·  YOUR SETUPS RIDE AS BEFORE"; }),
                ("KEEP MY SLIDER POSITIONS", "popup-tuning-keep", () => { int n = TuningAnswer(TuningKeptPlaces); _statusText.text = "VEHICLE TUNING  ·  " + n + (n == 1 ? " SETUP" : " SETUPS") + " MOVED TO THE SLIDER POSITIONS"; }));
        }

        /// Keeps the answer and settles the open garage mode and the presets. Returns how many setups were moved.
        internal static int TuningAnswer(int answer)
        {
            bool unlocked = CoreGarageProfile.UnlockEverythingEnabled;
            int moved = 0;
            if (answer == TuningKeptPlaces) moved = TuningMoveVehicles() + GaragePresets.KeepTuningPlaces();
            ReflexSave.SetInt(TuningNoticeKey, answer);
            ReflexSave.SetInt(TuningModeKey(unlocked), 1);
            // the other mode: without a profile of its own yet, the one it gets is a copy of settled setups
            if (answer != TuningKeptPlaces || !CoreGarageProfile.ModeProfileExists(!unlocked)) ReflexSave.SetInt(TuningModeKey(!unlocked), 1);
            ReflexSave.Save();
            Debug.Log("[TuningNotice] answer " + answer + ": " + moved + " setups moved");
            return moved;
        }

        /// A garage mode opened after the answer (the start of the shell, the garage's UNLOCK EVERYTHING switch): after KEEP MY SLIDER
        /// POSITIONS, its vehicles are moved the first time.
        internal static void TuningSettleMode(int answer, bool unlocked)
        {
            if (ReflexSave.GetInt(TuningModeKey(unlocked), 0) != 0) return;
            int moved = answer == TuningKeptPlaces ? TuningMoveVehicles() : 0;
            ReflexSave.SetInt(TuningModeKey(unlocked), 1); ReflexSave.Save();
            Debug.Log("[TuningNotice] " + (unlocked ? "unlocked" : "career") + " garage settled: " + moved + " setups moved");
        }
        /// After the garage's mode switch.
        internal static void TuningModeChanged()
        {
            int answer = ReflexSave.GetInt(TuningNoticeKey, TuningUnsettled);
            if (answer == TuningUnsettled || !CoreGarageProfile.Open() || ReflexProfile.Current == null) return;
            try { TuningSettleMode(answer, CoreGarageProfile.UnlockEverythingEnabled); }
            catch (Exception e) { Debug.LogWarning("[TuningNotice] " + e.Message); }
        }

        static int TuningMoveVehicles()
        {
            int moved = 0;
            foreach (var (vehicle, t) in TuningMoves())
            {
                bool ok = ReflexProfile.SetTuning(vehicle, new ReflexGarage.Tuning { engine1 = t[0], engine2 = t[1], suspension1 = t[2], suspension2 = t[3], tire1 = t[4], tire2 = t[5], braking = t[6], steering = t[7] }).Result;
                if (ok) moved++; else Debug.LogWarning("[TuningNotice] vehicle " + vehicle + " was left as it was: " + ReflexProfile.Error);
            }
            if (moved > 0) ReflexProfile.Open();
            return moved;
        }
    }
}
