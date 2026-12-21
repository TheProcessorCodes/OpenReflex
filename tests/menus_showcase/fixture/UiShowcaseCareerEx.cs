// TEST ONLY (tests/menus_showcase, run.py --batch): the EXPANDED CAREER's pages from the product's own code (OpenShell.CareerEx.Pages*.cs)
// with a fixed track list: the install's Reflex lap races (CareerExTracks.Classify) plus invented Alive, Untamed and Unleashed tracks (long names with
// commas; Untamed: Supercross 29, Nationals 42, Waypoint 11, Supermoto 6, Opencross 6, EnduroCross 2, Minimoto 2; Unleashed: Supercross 16, Nationals 24; Alive: Supercross 2,
// Nationals 20), fed through CareerExTracks.SourceOverride; the progress files go to a scratch folder (CareerExStore.DirOverride), made by
// the real rules (StartCareerExSeason, CareerExRules.Record, SettlePending).
//   careerex-modes            the mode page, the expansion open (COMBINED's progress: a gold)
//   careerex-modes-locked     the same with Reflex tracks only: COMBINED / FOCUSED / CUSTOM greyed, the line and GAME LIBRARY
//   careerex-focused          FOCUSED's picker on UNTAMED (EnduroCross / Minimoto greyed: 2 tracks), a season of Supercross running
//   careerex-custom           CUSTOM's picker with 8 picks (one of them not installed), the 146 rows of ALL
//   careerex-hub-combined     COMBINED's hub on NATIONALS: round 5 of 10 next, 4 raced, the standings
//   careerex-hub-focused      FOCUSED UNTAMED SUPERCROSS after a finished season (gold): NEW SEASON
//   careerex-roundcard        the card after round 4 of NATIONALS
//   careerex-roundcard-final  the card after the season's last round: the medal and the CHAMPIONSHIP BONUS
//   careerex-walk             the pad's walk through them (no pictures): locked page (A plays the sound, GAME LIBRARY opens the library,
//                             B comes back), PLAY > CAREER > the mode page, REFLEX and back, COMBINED: START SEASON, LB / RB, RESET; FOCUSED:
//                             a locked discipline, a pair, B back on it; CUSTOM: 3 picks, SAVE TRACKS, the hub
// Result lines "[ui-showcase] [careerex] PASS|FAIL ..."; failures count as the showcase's NAV failures.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.OpenFrontEnd;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Reflex.Port.Showcase
{
    static class UiShowcaseCareerEx
    {
        const string Tag = "[ui-showcase] [careerex] ";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            UiShowcase.Register("careerex-modes", () => Page("careerex-modes", Modes(true)));
            UiShowcase.Register("careerex-modes-locked", () => Page("careerex-modes-locked", Modes(false)));
            UiShowcase.Register("careerex-focused", () => Page("careerex-focused", Focused()));
            UiShowcase.Register("careerex-custom", () => Page("careerex-custom", Custom()));
            UiShowcase.Register("careerex-hub-combined", () => Page("careerex-hub-combined", HubCombined()));
            UiShowcase.Register("careerex-hub-focused", () => Page("careerex-hub-focused", HubFocused()));
            UiShowcase.Register("careerex-roundcard", () => Page("careerex-roundcard", RoundCard(false)));
            UiShowcase.Register("careerex-roundcard-final", () => Page("careerex-roundcard-final", RoundCard(true)));
            UiShowcase.Register("careerex-walk", () => Page("careerex-walk", Walk()));
        }

        static OpenShell Shell => OpenShell.Instance;
        static VisualElement Q(string name) => Shell.Root.Q(name);
        static string F => Shell.Nav.Focused?.name ?? "(none)";
        static string Text(string name) { var e = Q(name); return (e?.Q<Label>(className: "oc-event-title") ?? e?.Q<Label>(className: "oc-btn-label") ?? e?.Q<Label>())?.text ?? "(none)"; }
        static bool Check(bool ok, string what) { Debug.Log(Tag + (ok ? "PASS " : "FAIL ") + what); UiShowcaseNav.Check(ok, "careerex", what); return ok; }
        static IEnumerator Tap(GamepadButton b, int frames = 10) { yield return UiShowcaseNav.PadTap(b); yield return UiShowcase.Frames(frames); }

        // ------------------------------------------------------------------------------------------------ the fixed world

        static readonly string[] Riders = { "J. LAWRENCE", "C. WEBB", "E. TOMAC", "K. ROCZEN", "J. ANDERSON", "M. STEWART", "A. CIANCIULLI", "D. FERRANDIS", "H. LAWRENCE", "J. COOPER", "S. MCELRATH" };

        static List<CareerExTrack> s_reflex;
        /// The install's Reflex lap races (classified once, before any override).
        static List<CareerExTrack> ReflexTracks()
        {
            if (s_reflex != null) return s_reflex;
            CareerExTracks.SourceOverride = null; CareerExTracks.Reset();
            return s_reflex = CareerExTracks.All().Where(t => t.game == CareerExGame.Reflex).ToList();
        }

        static readonly string[] UtPlaces = { "Budds Creek, Mechanicsville MD", "Glen Helen Raceway, San Bernardino", "Lagartija Raceway, Baja California Sur", "Hangtown, Sacramento",
                                              "Red Bud, Buchanan MI", "Southwick, Massachusetts", "Thunder Valley, Lakewood CO", "Washougal, Washington", "Unadilla, New Berlin NY",
                                              "Millville, Spring Valley MN", "Steel City, Delmont PA", "High Point, Mount Morris PA", "Ironman Raceway, Crawfordsville IN", "Fox Raceway, Pala CA" };
        static IEnumerable<CareerExTrack> Fake(CareerExGame g, CareerExDiscipline d, int n, string act)
        {
            for (int i = 0; i < n; i++)
            {
                string place = UtPlaces[(i * 5 + (int)d * 3) % UtPlaces.Length];
                string name = (d == CareerExDiscipline.Supercross || d == CareerExDiscipline.EnduroCross || d == CareerExDiscipline.Minimoto ? "Stadium " + (i + 1) + ", " : "") + place + (i >= UtPlaces.Length ? " " + (i / UtPlaces.Length + 1) : "");
                string id = CareerExIds.Slug(g) + "-" + CareerExIds.Slug(d) + "-" + i.ToString("D2");
                yield return new CareerExTrack
                {
                    key = g == CareerExGame.Untamed ? "ut:" + act + ":" + id : "ev:" + act + "/" + id, eventKey = act + "/" + id, name = name, game = g, discipline = d, activity = act,
                };
            }
        }

        static List<CareerExTrack> World(bool expansion)
        {
            var list = new List<CareerExTrack>(ReflexTracks());
            if (!expansion) return list;
            list.AddRange(Fake(CareerExGame.Alive, CareerExDiscipline.Supercross, 2, "Supercross"));
            list.AddRange(Fake(CareerExGame.Alive, CareerExDiscipline.Nationals, 20, "National"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.Supercross, 29, "Supercross"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.Nationals, 42, "National"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.Waypoint, 11, "WaypointRace"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.Supermoto, 6, "National"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.Opencross, 6, "National"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.EnduroCross, 2, "Supercross"));
            list.AddRange(Fake(CareerExGame.Untamed, CareerExDiscipline.Minimoto, 2, "Supercross"));
            list.AddRange(Fake(CareerExGame.Unleashed, CareerExDiscipline.Supercross, 16, "Supercross"));
            list.AddRange(Fake(CareerExGame.Unleashed, CareerExDiscipline.Nationals, 24, "National"));
            return list;
        }

        /// A page with the fixed world and an empty progress folder; the overrides go when it ends.
        static IEnumerator Page(string name, IEnumerator body)
        {
            ReflexTracks();
            string dir = Path.Combine(CoreGarageProfile.SaveDirectory, "careerex-showcase", name);
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception e) { Debug.LogWarning(Tag + e.Message); }
            Directory.CreateDirectory(dir);
            CareerExStore.DirOverride = dir;
            CareerExTracks.InstalledOverride = k => k != null && !k.Contains("gone");
            Use(true);
            try { while (true) { object cur; try { if (!body.MoveNext()) break; cur = body.Current; } catch (Exception e) { Check(false, name + ": " + e); break; } yield return cur; } }
            finally { CareerExTracks.SourceOverride = null; CareerExTracks.InstalledOverride = null; CareerExStore.DirOverride = null; CareerExTracks.Reset(); }
        }
        static void Use(bool expansion) { var w = World(expansion); CareerExTracks.SourceOverride = () => w; }

        /// A season of a championship with its first `raced` rounds raced (YOU at `places`), settled and paid (nothing for the wallet).
        static CareerExChamp Season(string variant, string champ, int raced, int[] places)
        {
            var s = CareerExStore.Load(variant);
            if (!Check(OpenShell.StartCareerExSeason(s, champ), "season of " + variant + "/" + champ + " started")) return null;
            var c = s.champs.First(x => x.id == champ);
            for (int r = 0; r < raced && r < c.rounds.Length; r++)
            {
                int you = places[r % places.Length];
                var rows = new List<CareerExRow> { new CareerExRow { name = "Player", you = true, position = you } };
                int p = 1;
                for (int k = 0; k < Riders.Length; k++, p++)
                {
                    if (p == you) p++;
                    rows.Add(new CareerExRow { name = Riders[(k + r) % Riders.Length], position = p });
                }
                CareerExRules.Record(c, r, c.rounds[r].track, rows.ToArray());
            }
            CareerExStore.Save(s);
            OpenShell.SettlePending(s);
            foreach (var r in c.rounds) r.paid = true;
            c.bonusPaid = true;
            CareerExStore.Save(s);
            return c;
        }

        // ------------------------------------------------------------------------------------------------ the pages

        static IEnumerator Modes(bool open)
        {
            Use(open);
            if (open) Season(CareerExIds.Combined, "nationals", 10, new[] { 1, 2, 1, 3 });   // (a gold in COMBINED)
            Shell.ShowCareerModes(); yield return UiShowcase.Frames(40);
            Check(Q("careerex-modes") != null, "the mode page is up");
            foreach (var m in new[] { "combined", "focused", "custom" })
                Check(Q("careerex-mode-" + m)?.ClassListContains("oc-btn-locked") == !open, m + (open ? " open" : " greyed"));
            Check((Q("careerex-modes-locked-note") != null) == !open && (Q("careerex-modes-library") != null) == !open, "the import line and GAME LIBRARY " + (open ? "hidden" : "shown"));
            yield return UiShowcase.Shot(open ? "careerex-modes" : "careerex-modes-locked");
            if (!open) { Shell.Nav.Focus(Q("careerex-mode-focused")); yield return UiShowcase.Frames(20); yield return UiShowcase.Shot("careerex-modes-locked-focus"); }
        }

        static IEnumerator Focused()
        {
            CareerExStore.FocusedGame = CareerExGame.Untamed; CareerExStore.FocusedDiscipline = CareerExDiscipline.Supercross;
            Season(CareerExIds.Focused(CareerExGame.Untamed, CareerExDiscipline.Supercross), "supercross", 3, new[] { 2, 4, 1 });
            Shell.ShowCareerExFocused(); yield return UiShowcase.Frames(40);
            Check(F == "careerex-focused-discipline-supercross", "the last pair has the focus (" + F + ")");
            Check(Q("careerex-focused-discipline-endurocross")?.ClassListContains("cx-row-locked") == true, "EnduroCross (2 tracks) greyed");
            Check(Q("careerex-focused-discipline-nationals")?.Q<Label>(className: "oc-event-sub")?.text?.StartsWith("42 TRACKS") == true, "Nationals: 42 TRACKS");
            yield return UiShowcase.Shot("careerex-focused");
            Shell.Nav.Focus(Q("careerex-focused-game-alive")); yield return UiShowcase.Frames(20);
            Check(Q("careerex-focused-discipline-supercross")?.ClassListContains("cx-row-locked") == true && Text("careerex-focused-discipline-nationals") == "NATIONALS (INCL. SHORT TRACK)", "ALIVE: Supercross (2) greyed, NATIONALS (INCL. SHORT TRACK)");
            yield return UiShowcase.Shot("careerex-focused-alive");
        }

        static IEnumerator Custom()
        {
            var s = CareerExStore.Load(CareerExIds.Custom);
            var w = CareerExTracks.All();
            s.customTracks = new[] { w[3].key, w[40].key, w[80].key, "ut:National:gone-track", w[12].key, w[100].key, w[61].key, w[20].key };
            CareerExStore.Save(s);
            Shell.ShowCareerExCustom(); yield return UiShowcase.Frames(40);
            Check(Q("careerex-custom") != null && Shell.Root.Query(className: "cx-row-short").ToList().Count == w.Count + 1, "every track a row, the missing pick too (" + Shell.Root.Query(className: "cx-row-short").ToList().Count + ")");
            Check(Q("careerex-custom-count")?.Q<Label>(className: "oc-stat-value")?.text == "7 + 1", "the count: 7 + 1 (" + Q("careerex-custom-count")?.Q<Label>(className: "oc-stat-value")?.text + ")");
            yield return UiShowcase.Shot("careerex-custom");
            for (int i = 0; i < 40; i++) yield return UiShowcaseNav.PadTap(GamepadButton.DpadDown);
            yield return UiShowcase.Frames(20);
            Check(Shell.Nav.Focused != null && Shell.Nav.Focused.ClassListContains("cx-row-short"), "40 rows down: a row still has the focus (" + F + ")");
            yield return UiShowcase.Shot("careerex-custom-scrolled");
        }

        static IEnumerator HubCombined()
        {
            Season(CareerExIds.Combined, "nationals", 4, new[] { 3, 1, 6, 2 });
            Season(CareerExIds.Combined, "supercross", 10, new[] { 1, 1, 2 });
            Shell.ShowCareerExHub(CareerExIds.Combined, "nationals"); yield return UiShowcase.Frames(40);
            Check(Text("careerex-start") == "START ROUND 5", "START ROUND 5 (" + Text("careerex-start") + ")");
            Check(Q("careerex-round-10") != null && Q("careerex-round-11") == null, "10 rounds");
            Check(Shell.Root.Query(className: "cx-stand").ToList().Count >= 12, "the standings: 12 rows");
            yield return UiShowcase.Shot("careerex-hub-combined");
            yield return Tap(GamepadButton.LeftShoulder, 20);
            Check(Shell.Root.Q<Label>(className: "cx-title")?.text == "SUPERCROSS", "LB: SUPERCROSS (" + Shell.Root.Q<Label>(className: "cx-title")?.text + ")");
            yield return UiShowcase.Shot("careerex-hub-combined-supercross");
        }

        static IEnumerator HubFocused()
        {
            Season(CareerExIds.Focused(CareerExGame.Untamed, CareerExDiscipline.Supercross), "supercross", 10, new[] { 1, 2, 1, 1, 4 });
            Shell.ShowCareerExHub(CareerExIds.Focused(CareerExGame.Untamed, CareerExDiscipline.Supercross)); yield return UiShowcase.Frames(40);
            Check(Text("careerex-start") == "NEW SEASON", "NEW SEASON (" + Text("careerex-start") + ")");
            Check(Q("careerex-champ-supercross") == null, "FOCUSED has no championship column");
            yield return UiShowcase.Shot("careerex-hub-focused");
        }

        static IEnumerator RoundCard(bool final)
        {
            var c = Season(CareerExIds.Combined, "nationals", final ? 10 : 4, final ? new[] { 1, 2, 1, 3, 2 } : new[] { 3, 1, 6, 2 });
            var s = CareerExStore.Load(CareerExIds.Combined);
            c = s.champs.First(x => x.id == "nationals");
            Check(final == (c.state == CareerExRules.Done), "the season " + (final ? "is over" : "goes on"));
            Shell.ShowCareerExRoundCard(s, c, final ? c.rounds.Length - 1 : 3); yield return UiShowcase.Frames(40);
            Check(Q("careerex-roundcard") != null && (Q("careerex-roundcard-next") != null) == !final, "the round card" + (final ? " without NEXT ROUND" : " with NEXT ROUND"));
            if (final) Check(Q("careerex-roundcard-medal") != null && Q("careerex-roundcard-bonus") != null, "the medal and the bonus");
            yield return UiShowcase.Shot(final ? "careerex-roundcard-final" : "careerex-roundcard");
            yield return Tap(GamepadButton.East, 30);
            Check(Q("careerex-hub") != null, "B: the championship");
        }

        // ------------------------------------------------------------------------------------------------ the walk

        static IEnumerator Walk()
        {
            // locked: A on COMBINED stays here, GAME LIBRARY opens the library, B comes back
            Use(false);
            Shell.ShowCareerModes(); yield return UiShowcase.Frames(30);
            Shell.Nav.Focus(Q("careerex-mode-combined")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 20);
            Check(Q("careerex-modes") != null && F == "careerex-mode-combined", "locked COMBINED: A does nothing (" + F + ")");
            Shell.Nav.Focus(Q("careerex-modes-library")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 30);
            Check(Shell.Current == OpenShell.Screen.Library, "GAME LIBRARY opens the library (" + Shell.Current + ")");
            Use(true);   // (as if an import finished meanwhile)
            yield return Tap(GamepadButton.East, 30);
            Check(Q("careerex-modes") != null && Q("careerex-mode-combined")?.ClassListContains("oc-btn-locked") == false, "B from the library: the mode page again, COMBINED open now");

            // PLAY > CAREER > the mode page; REFLEX and back
            Shell.ShowPlay(); yield return UiShowcase.Frames(30);
            Shell.Nav.Focus(Q("ou-hub-career")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 30);
            Check(Q("careerex-modes") != null, "CAREER opens the mode page");
            Shell.Nav.Focus(Q("careerex-mode-reflex")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 60);
            Check(Q("careerex-modes") == null && (Q("career-welcome") != null || Shell.Root.Q(className: "oc-carousel") != null), "REFLEX opens the original career");
            yield return Tap(GamepadButton.East, 30);
            Check(Q("careerex-modes") != null && F == "careerex-mode-reflex", "B from the original career: the mode page, REFLEX focused (" + F + ")");

            // COMBINED: START SEASON, LB / RB, RESET
            Shell.Nav.Focus(Q("careerex-mode-combined")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 30);
            Check(Q("careerex-hub") != null && F == "careerex-start" && Text("careerex-start") == "START SEASON", "COMBINED: the hub, START SEASON focused (" + F + " " + Text("careerex-start") + ")");
            string first = Shell.Root.Q<Label>(className: "cx-title")?.text;
            yield return Tap(GamepadButton.South, 30);
            Check(Text("careerex-start") == "START ROUND 1" && Q("careerex-round-1") != null && Shell.Root.Q<Label>(className: "cx-title")?.text == first, "START SEASON: START ROUND 1 and the rounds");
            yield return Tap(GamepadButton.RightShoulder, 20);
            Check(Shell.Root.Q<Label>(className: "cx-title")?.text != first && F == "careerex-start", "RB: the next championship (" + Shell.Root.Q<Label>(className: "cx-title")?.text + ")");
            yield return Tap(GamepadButton.LeftShoulder, 20);
            yield return Tap(GamepadButton.DpadUp, 10);
            Check(F.StartsWith("careerex-round-"), "up from START: a round row (" + F + ")");
            Shell.Nav.Focus(Q("careerex-reset")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 20);
            Check(Shell.PopupOpen && F == "careerex-reset-cancel", "RESET asks, CANCEL focused (" + F + ")");
            yield return Tap(GamepadButton.DpadRight, 6);
            yield return Tap(GamepadButton.South, 30);
            Check(!Shell.PopupOpen && Text("careerex-start") == "START SEASON" && Q("careerex-reset") == null, "RESET: the championship from the start");
            yield return Tap(GamepadButton.East, 30);
            Check(Q("careerex-modes") != null && F == "careerex-mode-combined", "B: the mode page on COMBINED (" + F + ")");

            // FOCUSED: a greyed discipline, a pair, B back on it
            Shell.Nav.Focus(Q("careerex-mode-focused")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 30);
            Check(Q("careerex-focused") != null, "FOCUSED: the picker");
            Shell.Nav.Focus(Q("careerex-focused-game-untamed")); yield return UiShowcase.Frames(10);
            Shell.Nav.Focus(Q("careerex-focused-discipline-minimoto")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 20);
            Check(Q("careerex-focused") != null, "a discipline of 2 tracks cannot be entered");
            Shell.Nav.Focus(Q("careerex-focused-game-untamed")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.DpadRight, 10);
            Check(F == "careerex-focused-discipline-supercross", "right from UNTAMED: its first discipline (" + F + ")");
            yield return Tap(GamepadButton.South, 30);
            Check(Q("careerex-hub") != null && CareerExStore.LastVariant == "focused-untamed-supercross", "the pair's hub (" + CareerExStore.LastVariant + ")");
            yield return Tap(GamepadButton.East, 30);
            Check(Q("careerex-focused") != null && F == "careerex-focused-discipline-supercross", "B: the picker on that pair (" + F + ")");
            yield return Tap(GamepadButton.East, 30);

            // CUSTOM: 3 picks, SAVE TRACKS
            Shell.Nav.Focus(Q("careerex-mode-custom")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 30);
            Check(Q("careerex-custom") != null, "CUSTOM without tracks: the picker");
            Shell.Nav.Focus(Q("careerex-custom-done")); yield return UiShowcase.Frames(6);
            yield return Tap(GamepadButton.South, 20);
            Check(Q("careerex-custom") != null, "SAVE TRACKS with none picked stays");
            var rows = Shell.Root.Query(className: "cx-row-short").ToList();
            Shell.Nav.Focus(rows[0]); yield return UiShowcase.Frames(6);
            for (int i = 0; i < 3; i++) { yield return Tap(GamepadButton.South, 6); yield return Tap(GamepadButton.DpadDown, 6); }
            Check(Q("careerex-custom-count")?.Q<Label>(className: "oc-stat-value")?.text == "3", "3 picked");
            yield return Tap(GamepadButton.DpadRight, 10);
            Check(F == "careerex-custom-done", "right from a row: SAVE TRACKS (" + F + ")");
            yield return Tap(GamepadButton.South, 30);
            Check(Q("careerex-hub") != null && Q("careerex-round-3") != null && Q("careerex-round-4") == null && Q("careerex-edit") != null, "SAVE TRACKS: CUSTOM's hub with 3 rounds and EDIT TRACKS");
            yield return Tap(GamepadButton.East, 30);
            Check(Q("careerex-modes") != null, "B: the mode page");
        }
    }
}
