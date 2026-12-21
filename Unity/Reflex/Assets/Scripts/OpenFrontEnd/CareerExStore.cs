// EXPANDED CAREER (OpenReflex/CareerExModel.cs): the progress of each variant, one JSON file each, apart from the original career's save:
// <SaveDirectory>/career-ex/{career|unlocked}/{combined|focused-<game>-<discipline>|custom}.json (Unlock Everything keeps its own progress).
// Plain file I/O (no profile access): safe in the race scene as long as the save names its mode (CareerExSave.mode, set by Load).
using System;
using System.IO;
using Reflex.Port.Content;
using Reflex.Port.Options;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OpenFrontEnd
{
    public static class CareerExStore
    {
        public const string CareerMode = "career", UnlockedMode = "unlocked";
        /// Tests / showcase: the folder the variant files go to (no mode folder below it); null: the save directory's.
        public static string DirOverride;

        /// The garage profile's mode now: "unlocked" with Unlock Everything on, else "career" (reads the profile: menus).
        public static string Mode => CoreGarageProfile.UnlockEverythingEnabled ? UnlockedMode : CareerMode;
        public static string Dir(string mode) => DirOverride ?? Path.Combine(CoreGarageProfile.SaveDirectory, "career-ex", mode == UnlockedMode ? UnlockedMode : CareerMode);
        public static string PathOf(string variant, string mode) => Path.Combine(Dir(mode), variant + ".json");

        /// Why the last Load returned null, for the pages ("THE FILE COULD NOT BE READ", ...); null after a Load that worked.
        public static string LoadError { get; private set; }

        /// A variant's progress (mode null: Mode). A missing file is a new save; a file that does not parse (or of a version under 1) is
        /// renamed to .bad (logged) and a new save starts. null (LoadError says why; the file is left as it is and, the caller having no
        /// save, nothing is written over it) when the file cannot be read now (an I/O error), was written by a newer build
        /// (CareerExRules.CheckSave), or is damaged and could not be moved aside.
        public static CareerExSave Load(string variant, string mode = null)
        {
            mode = mode ?? Mode;
            LoadError = null;
            string path = PathOf(variant, mode);
            CareerExSave s = null;
            if (File.Exists(path))
            {
                string json;
                try { json = File.ReadAllText(path); }
                catch (Exception e) { return Unreadable(path, "THE FILE COULD NOT BE READ", e.Message); }
                string why = null;
                try { s = JsonUtility.FromJson<CareerExSave>(json); }
                catch (Exception e) { s = null; why = e.Message; }
                var check = why != null ? CareerExRules.SaveCheck.Corrupt : CareerExRules.CheckSave(s);
                if (check == CareerExRules.SaveCheck.Newer) return Unreadable(path, "IT WAS SAVED BY A NEWER VERSION OF THE GAME", "version " + s.version);
                if (check == CareerExRules.SaveCheck.Corrupt)
                {
                    why = why ?? (s == null ? "empty" : "version " + s.version);
                    s = null;
                    string bad = path + ".bad";
                    try { if (File.Exists(bad)) bad = path + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ".bad"; File.Move(path, bad); }
                    catch (Exception e) { return Unreadable(path, "THE FILE IS DAMAGED AND COULD NOT BE SET ASIDE", why + "; not moved: " + e.Message); }
                    Debug.LogWarning("[CareerEx] " + path + " not read (" + why + "): kept as " + bad + ", a new save starts");
                }
            }
            s = s ?? new CareerExSave();
            s.variant = variant; s.mode = mode;
            s.customTracks = s.customTracks ?? new string[0];
            s.champs = s.champs ?? new CareerExChamp[0];
            foreach (var c in s.champs)
            {
                if (c == null) continue;
                c.rounds = c.rounds ?? new CareerExRound[0]; c.seats = c.seats ?? new CareerExSeat[0];
                foreach (var r in c.rounds) if (r != null) r.raw = r.raw ?? new CareerExRow[0];
                foreach (var seat in c.seats) if (seat != null) seat.places = seat.places ?? new int[0];
            }
            return s;
        }

        static CareerExSave Unreadable(string path, string error, string detail)
        {
            LoadError = error;
            Debug.LogWarning("[CareerEx] " + path + " not read (" + detail + "): left as it is, nothing is saved over it");
            return null;
        }

        /// Writes a variant's progress (atomically, to the mode Load gave it). False (logged) when it could not be written.
        public static bool Save(CareerExSave s)
        {
            if (s == null || string.IsNullOrEmpty(s.variant)) return false;
            string path = PathOf(s.variant, s.mode ?? Mode);
            try { CoreGarageProfile.WriteAtomicFile(path, JsonUtility.ToJson(s, true)); return true; }
            catch (Exception e) { Debug.LogWarning("[CareerEx] " + path + " not written: " + e.Message); return false; }
        }

        // ---- the pages' small state (save.json)

        public static string LastVariant
        {
            get => ReflexSave.GetString("CareerEx.LastVariant", "");
            set => ReflexSave.SetString("CareerEx.LastVariant", value ?? "");
        }
        public static CareerExGame FocusedGame
        {
            get => CareerExIds.TryGame(ReflexSave.GetString("CareerEx.FocusedGame", ""), out var g) ? g : CareerExGame.Untamed;
            set => ReflexSave.SetString("CareerEx.FocusedGame", CareerExIds.Slug(value));
        }
        public static CareerExDiscipline FocusedDiscipline
        {
            get => CareerExIds.TryDiscipline(ReflexSave.GetString("CareerEx.FocusedDiscipline", ""), out var d) ? d : CareerExDiscipline.Supercross;
            set => ReflexSave.SetString("CareerEx.FocusedDiscipline", CareerExIds.Slug(value));
        }
    }
}
