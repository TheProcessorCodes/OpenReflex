// EXPANDED CAREER: FOCUSED's and CUSTOM's pickers (spec 5.2, 5.3).
//   FOCUSED  GAME on the left (raceable track counts; a game with none greyed), its DISCIPLINES on the right (counts; one under 3 tracks
//            greyed with the reason, none hidden); focusing a game fills the right column; LB / RB the next game. A discipline opens its
//            championship's hub (focused-<game>-<discipline>); its BACK comes back here, on that row.
//            Names: careerex-focused, careerex-focused-game-<game>, careerex-focused-discipline-<discipline>.
//   CUSTOM   every raceable track under a heading per discipline, filtered ALL / one game (CareerExGame; LB / RB, or a click on the bar's
//            chips); A picks or drops a track (the picks keep their order: the rounds' order), Y / F picks (or drops) every track of the
//            filter; SAVE TRACKS (3 .. 30 picked) keeps them and opens the championship; SHUFFLE puts the picks in a random order (the
//            rounds' order); CLEAR drops every pick; BACK discards.
//            Names: careerex-custom, careerex-custom-filter-<filter>, careerex-custom-track-<i>, careerex-custom-count, careerex-custom-done,
//            careerex-custom-shuffle, careerex-custom-clear.
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        // ------------------------------------------------------------------------------------------------ FOCUSED

        public void ShowCareerExFocused()
        {
            if (!CareerExTracks.ExpansionAvailable) { ShowCareerModes(); return; }
            var mid = CareerExFrame("careerex-focused", "CAREER  ·  FOCUSED", "ONE GAME, ONE DISCIPLINE", "FOCUSED", null, out _, out var note, out _);
            note.text = "ONE GAME'S TRACKS OF ONE DISCIPLINE, AT LEAST " + CareerExRules.MinRounds + ".";
            var games = CareerExListPanel(mid, "GAME", "cx-games", out _, out _);
            var discs = CareerExListPanel(mid, "DISCIPLINE", "cx-discs", out var discPanel, out var discInfo);
            var discNote = OuUi.Text("", "cx-panel-note", discPanel.Q(className: "oc-panel-body")); discNote.enableRichText = false;
            discNote.name = "careerex-focused-note";
            var unreadable = new HashSet<string>(StringComparer.Ordinal);
            var saves = CareerExFocusedSaves(unreadable).ToDictionary(s => s.variant, StringComparer.Ordinal);
            var gameRows = new Dictionary<CareerExGame, VisualElement>();
            var discRows = new List<VisualElement>();
            CareerExGame shown = (CareerExGame)(-1);
            CareerExGame savedGame = CareerExStore.FocusedGame; CareerExDiscipline savedDisc = CareerExStore.FocusedDiscipline;
            var allDisc = (CareerExDiscipline[])Enum.GetValues(typeof(CareerExDiscipline));

            void Fill(CareerExGame g)
            {
                if (g == shown) return;
                shown = g;
                foreach (var kv in gameRows) kv.Value.EnableInClassList("cx-row-on", kv.Key == g);
                discs.contentContainer.Clear(); discRows.Clear();
                discInfo.text = CareerExGameName(g);
                int total = CareerExTracks.All().Count(t => t.game == g);
                if (total == 0)
                {
                    OuUi.Text(CareerExGameName(g) + " IS NOT IMPORTED. IMPORT IT IN THE GAME LIBRARY TO RACE ITS CHAMPIONSHIPS.", "cx-empty", discs.contentContainer).enableRichText = false;
                    discNote.text = "";
                }
                VisualElement firstOpen = null;
                foreach (var d in allDisc)
                {
                    int n = CareerExTracks.Count(g, d);
                    if (n == 0) continue;
                    bool locked = n < CareerExRules.MinRounds;
                    string variant = CareerExIds.Focused(g, d);
                    saves.TryGetValue(variant, out var save);
                    var c = save?.champs.FirstOrDefault(x => x != null && x.id == CareerExIds.Champ(d));
                    string sub = locked ? "NEEDS AT LEAST " + CareerExRules.MinRounds + " TRACKS (" + n + " INSTALLED)"
                                        : n + (n == 1 ? " TRACK" : " TRACKS") + "  ·  " + Math.Min(n, CareerExRules.MaxRounds) + " ROUNDS A SEASON";
                    var gg = g; var dd = d;
                    var row = CareerExRow(discs.contentContainer, "careerex-focused-discipline-" + CareerExIds.Slug(d), CareerExDisciplineName(g, d), sub,
                        () => { if (locked) { OuSound.Play("Locked"); return; } CareerExStore.FocusedGame = gg; CareerExStore.FocusedDiscipline = dd; ShowCareerExHub(CareerExIds.Focused(gg, dd)); },
                        locked ? "cx-row-locked" : null);
                    row.Insert(0, OcUi.Slot(null, 0, c?.bestMedal ?? -1, locked, false, "oc-event-slot"));
                    var tags = RowTags(row);
                    if (locked) OcUi.Tag(tags, "LOCKED", "warn");
                    else if (unreadable.Contains(variant)) OcUi.Tag(tags, "PROGRESS NOT READ", "warn");   // (its hub says why)
                    else if (c != null && (c.state != CareerExRules.Idle || c.seasonsDone > 0)) OcUi.Tag(tags, CareerExView.Progress(c), c.state == CareerExRules.Running ? "orange" : null);
                    var cup = c != null && c.bestMedal >= 0 ? OcUi.Trophy(c.bestMedal) : null;
                    if (cup) { var t = OuUi.Div("cx-trophy", tags); t.style.backgroundImage = cup; t.pickingMode = PickingMode.Ignore; }
                    discRows.Add(row);
                    if (!locked && firstOpen == null) firstOpen = row;
                }
                if (total > 0)
                {
                    int open = CareerExTracks.Disciplines(g).Count();
                    discNote.text = open == 0 ? "NO DISCIPLINE OF " + CareerExIds.Title(g) + " has " + CareerExRules.MinRounds + " TRACKS YET: IMPORT MORE OF ITS TRACKS TO RACE ONE."
                                  : g == CareerExGame.Alive ? "ALIVE'S SHORT TRACKS RACE IN ITS NATIONALS CHAMPIONSHIP." : "SEASONS OF UP TO " + CareerExRules.MaxRounds + " ROUNDS ROTATE THROUGH EVERY TRACK OF THE DISCIPLINE.";
                }
                OuWidgets.LinkColumn(discRows);
                var gameRow = gameRows[g];
                foreach (var r in discRows) ((OuNavItem)r.userData).left = gameRow;
                foreach (var kv in gameRows) ((OuNavItem)kv.Value.userData).right = kv.Key == g ? (firstOpen ?? discRows.FirstOrDefault() ?? kv.Value) : null;
            }

            var order = new List<VisualElement>();
            foreach (CareerExGame g in CareerExIds.Games)
            {
                int n = CareerExTracks.All().Count(t => t.game == g);
                int open = n == 0 ? 0 : CareerExTracks.Disciplines(g).Count();
                bool locked = n == 0;
                var gg = g;
                var row = CareerExRow(games.contentContainer, "careerex-focused-game-" + CareerExIds.Slug(g), CareerExIds.Title(g),
                    locked ? "NOT IMPORTED" : n + (n == 1 ? " RACEABLE TRACK" : " RACEABLE TRACKS"),
                    () => { if (locked) { OuSound.Play("Locked"); return; } Fill(gg); var first = discRows.FirstOrDefault(r => !r.ClassListContains("cx-row-locked")) ?? discRows.FirstOrDefault(); if (first != null) _nav.Focus(first); },
                    "cx-row-tall" + (locked ? " cx-row-locked" : ""));
                var tags = RowTags(row);
                if (locked) OcUi.Tag(tags, "LOCKED", "warn");
                else OcUi.Tag(tags, open + (open == 1 ? " CHAMPIONSHIP" : " CHAMPIONSHIPS"));
                row.RegisterCallback<FocusInEvent>(_ => Fill(gg));
                gameRows[g] = row; order.Add(row);
            }
            OuWidgets.LinkColumn(order);

            // the game shown first: the one picked last (if it has tracks), else the first imported expansion game
            var start = CareerExTracks.Imported(savedGame) ? savedGame
                      : CareerExTracks.Imported(CareerExGame.Untamed) ? CareerExGame.Untamed : CareerExIds.ImportedGames.Where(CareerExTracks.Imported).DefaultIfEmpty(CareerExGame.Reflex).First();
            Fill(start);
            var focus = start == savedGame ? discRows.FirstOrDefault(r => r.name == "careerex-focused-discipline-" + CareerExIds.Slug(savedDisc) && !r.ClassListContains("cx-row-locked")) : null;
            focus = focus ?? gameRows[start];
            _nav.OnTab = d =>
            {   // LB / RB: the next game that has tracks
                var list = CareerExIds.Games.Where(CareerExTracks.Imported).ToList();
                int i = list.IndexOf(shown); if (list.Count == 0) return;
                var next = list[((i < 0 ? 0 : i + d) % list.Count + list.Count) % list.Count];
                _nav.Focus(gameRows[next]);
            };
            Action back = () => ShowCareerModes();
            OcUi.Legend(_layer, (OuUi.KeySubmit, "SELECT", null), (OuUi.KeyCancel, "BACK", back), (OuUi.KeyTabs, "GAME", null));
            _nav.OnCancel = () => { back(); return true; }; _nav.DefaultItem = () => focus; _nav.Focus(focus);
        }

        // ------------------------------------------------------------------------------------------------ CUSTOM

        /// "all", then one filter per game (filter f: the game f - 1).
        static readonly string[] CustomFilters = new[] { "all" }.Concat(CareerExIds.Games.Select(CareerExIds.Slug)).ToArray();
        static int s_customFilter;

        /// CUSTOM's track picker; fromHub: opened by the hub's EDIT TRACKS (BACK goes back there, not to the mode page).
        public void ShowCareerExCustom(bool fromHub = false)
        {
            if (!CareerExTracks.ExpansionAvailable) { ShowCareerModes(); return; }
            var save = CareerExStore.Load(CareerExIds.Custom);
            if (save == null)
            {   // the progress cannot be read now: said so, nothing is saved over it
                ShowCareerExUnreadable(CareerExIds.Custom, () => { if (fromHub) ShowCareerExHub(CareerExIds.Custom); else ShowCareerModes(); }, () => ShowCareerExCustom(fromHub));
                return;
            }
            var before = save.customTracks.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
            var picked = new List<string>(before);
            var all = CareerExTracks.All().ToList();
            var byKey = new Dictionary<string, CareerExTrack>(StringComparer.Ordinal);
            foreach (var t in all) byKey[t.key] = t;
            // the names of picked tracks that are not installed now (the season's frozen rounds know them)
            var oldNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var r in save.champs.Where(x => x != null).SelectMany(x => x.rounds ?? new CareerExRound[0]).Where(x => x?.track != null)) oldNames[r.track] = r.name;

            var mid = CareerExFrame("careerex-custom", "CAREER  ·  CUSTOM", "PICK YOUR TRACKS", "CUSTOM", null, out _, out var note, out _);
            note.text = "THE ROUNDS RUN IN THE ORDER YOU PICK THE TRACKS, OR SHUFFLE THEM.";
            var list = CareerExListPanel(mid, "TRACKS", "cx-tracks", out var tracksPanel, out var tracksInfo);
            tracksInfo.RemoveFromHierarchy();
            var chips = OuUi.Div("cx-chips", tracksPanel.Q(className: "oc-panel-bar"));
            var side = OcUi.Panel(mid, "YOUR TRACKS", out var sideBody, out _, "cx-side");
            var count = OcUi.Stat(sideBody, "TRACKS PICKED", "0", "gold"); count.name = "careerex-custom-count"; count.AddToClassList("cx-count");
            var sideNote = OuUi.Text("", "cx-side-note", sideBody); sideNote.enableRichText = false; sideNote.name = "careerex-custom-note";
            var picks = new ScrollView(ScrollViewMode.Vertical); picks.AddToClassList("cx-picks"); picks.horizontalScrollerVisibility = ScrollerVisibility.Hidden; sideBody.Add(picks);
            picks.name = "careerex-custom-picks";
            VisualElement done = null, shuffle = null, clear = null, lastRow = null;
            var rows = new Dictionary<string, VisualElement>(StringComparer.Ordinal);
            string flash = null;   // (a refused pick's reason, until the next change)

            bool Installed(string k) => byKey.ContainsKey(k);
            string NameOf(string k) => byKey.TryGetValue(k, out var t) ? t.name : oldNames.TryGetValue(k, out var n) ? n
                                        : k.Substring(Math.Max(k.LastIndexOf(':'), k.LastIndexOf('/')) + 1).Replace('-', ' ').Replace('_', ' ');   // (a key no save names: its last part)

            void Refresh()
            {
                int ok = picked.Count(Installed);
                count.Q<Label>(className: "oc-stat-value").text = ok + (picked.Count > ok ? " + " + (picked.Count - ok) : "");
                string why = CareerExView.SaveBlocked(ok, picked.Count);
                done.EnableInClassList("oc-btn-locked", why != null);
                shuffle.EnableInClassList("oc-btn-locked", picked.Count < 2);
                sideNote.EnableInClassList("cx-side-warn", flash != null || why != null && picked.Count > 0);
                sideNote.text = flash ?? (why != null ? why + "." : ok + (ok == 1 ? " ROUND" : " ROUNDS") + " A SEASON, IN THIS ORDER.")
                                + (picked.Count > ok ? " TRACKS NOT INSTALLED ARE LEFT OUT OF NEW SEASONS." : "");
                foreach (var kv in rows)
                {
                    int i = picked.IndexOf(kv.Key);
                    var box = kv.Value.Q(className: "cx-check");
                    box.EnableInClassList("cx-check-on", i >= 0);
                    box.Q<Label>().text = i >= 0 ? (i + 1).ToString() : "";
                }
                picks.contentContainer.Clear();
                for (int i = 0; i < picked.Count; i++)
                {
                    var line = OuUi.Div("cx-pick" + (Installed(picked[i]) ? "" : " cx-pick-missing"), picks.contentContainer); line.pickingMode = PickingMode.Ignore;
                    OuUi.Text((i + 1).ToString(), "cx-pick-n", line);
                    OuUi.Text(NameOf(picked[i]).ToUpperInvariant() + (Installed(picked[i]) ? "" : "  (NOT INSTALLED)"), "cx-pick-name", line).enableRichText = false;
                }
                if (picked.Count == 0) OuUi.Text("NOTHING PICKED YET: PRESS A TRACK TO ADD IT AS THE NEXT ROUND.", "cx-side-note", picks.contentContainer).enableRichText = false;
            }

            void Toggle(string key)
            {
                flash = null;
                if (!Installed(key) && !picked.Contains(key)) { OuSound.Play("Locked"); return; }
                if (!CareerExView.Toggle(picked, key)) { OuSound.Play("Locked"); flash = "AT MOST " + CareerExRules.MaxCustom + " TRACKS: DROP ONE FIRST."; }
                Refresh();
            }

            IEnumerable<CareerExTrack> Shown(int f) => f == 0 ? all : all.Where(t => (int)t.game == f - 1);

            void Fill(int f, string focusKey)
            {
                s_customFilter = f;
                foreach (var c in chips.Children()) c.EnableInClassList("cx-chip-on", c.name == "careerex-custom-filter-" + CustomFilters[f]);
                list.contentContainer.Clear(); rows.Clear();
                var order = new List<VisualElement>();
                bool firstHead = true;
                foreach (CareerExDiscipline d in Enum.GetValues(typeof(CareerExDiscipline)))
                {
                    var tracks = Shown(f).Where(t => t.discipline == d).OrderBy(t => (int)t.game).ThenBy(t => all.IndexOf(t)).ToList();
                    if (tracks.Count == 0) continue;
                    var head = OuUi.Text(CareerExIds.Title(d) + "  ·  " + tracks.Count, "oc-heading cx-heading" + (firstHead ? " cx-heading-first" : ""), list.contentContainer); head.enableRichText = false;
                    firstHead = false;
                    foreach (var t in tracks)
                    {
                        string key = t.key;
                        var row = CareerExRow(list.contentContainer, "careerex-custom-track-" + all.IndexOf(t), t.name.ToUpperInvariant(), null, () => Toggle(key), "cx-row-short");
                        var box = OuUi.Div("cx-check", null); box.pickingMode = PickingMode.Ignore; OuUi.Text("", "cx-check-num", box);
                        row.Insert(0, box);
                        OcUi.Tag(RowTags(row), CareerExIds.Title(t.game), "plain").AddToClassList("cx-tag-plain");
                        row.RegisterCallback<FocusInEvent>(_ => { lastRow = row; if (done != null) ((OuNavItem)done.userData).left = row; if (shuffle != null) ((OuNavItem)shuffle.userData).left = row; if (clear != null) ((OuNavItem)clear.userData).left = row; });
                        rows[key] = row; order.Add(row);
                    }
                }
                var missing = f == 0 ? picked.Where(k => !Installed(k)).ToList() : new List<string>();
                if (missing.Count > 0)
                {
                    OuUi.Text("NOT INSTALLED  ·  " + missing.Count, "oc-heading cx-heading", list.contentContainer).enableRichText = false;
                    for (int i = 0; i < missing.Count; i++)
                    {
                        string key = missing[i];
                        var row = CareerExRow(list.contentContainer, "careerex-custom-missing-" + i, NameOf(key).ToUpperInvariant(), null, () => Toggle(key), "cx-row-short cx-row-locked");
                        var box = OuUi.Div("cx-check", null); box.pickingMode = PickingMode.Ignore; OuUi.Text("", "cx-check-num", box);
                        row.Insert(0, box);
                        OcUi.Tag(RowTags(row), "NOT INSTALLED", "warn");
                        row.RegisterCallback<FocusInEvent>(_ => { lastRow = row; if (done != null) ((OuNavItem)done.userData).left = row; if (shuffle != null) ((OuNavItem)shuffle.userData).left = row; if (clear != null) ((OuNavItem)clear.userData).left = row; });
                        rows[key] = row; order.Add(row);
                    }
                }
                if (order.Count == 0) OuUi.Text("NO RACEABLE TRACK OF THIS GAME IS INSTALLED.", "cx-empty", list.contentContainer).enableRichText = false;
                OuWidgets.LinkColumn(order);
                foreach (var r in order) ((OuNavItem)r.userData).right = done;
                Refresh();
                var target = focusKey != null && rows.TryGetValue(focusKey, out var again) ? again : order.FirstOrDefault();
                lastRow = target;
                if (done != null) ((OuNavItem)done.userData).left = target ?? done;
                if (shuffle != null) ((OuNavItem)shuffle.userData).left = target ?? shuffle;
                if (clear != null) ((OuNavItem)clear.userData).left = target ?? clear;
                if (target != null) _nav.Focus(target);
            }

            for (int i = 0; i < CustomFilters.Length; i++)
            {
                int f = i;
                int n = Shown(f).Count();
                var chip = OuUi.Div("cx-chip" + (n == 0 ? " cx-chip-none" : ""), chips); chip.name = "careerex-custom-filter-" + CustomFilters[i];
                OuUi.Text(CustomFilters[i].ToUpperInvariant(), "cx-chip-label", chip);
                OuUi.Text(n.ToString(), "cx-chip-n", chip);
                chip.pickingMode = PickingMode.Position;
                chip.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; OuSound.Play("LeftRight"); Fill(f, KeyOf(_nav.Focused)); });
            }
            string KeyOf(VisualElement e) => e == null ? null : rows.FirstOrDefault(kv => kv.Value == e).Key;

            Action back = () => { if (fromHub) ShowCareerExHub(CareerExIds.Custom); else ShowCareerModes(); };
            done = OcUi.Button("SAVE TRACKS", "careerex-custom-done", () =>
            {
                int ok = picked.Count(Installed);
                string why = CareerExView.SaveBlocked(ok, picked.Count);
                if (why != null) { OuSound.Play("Locked"); flash = why + "."; Refresh(); return; }
                var s2 = CareerExStore.Load(CareerExIds.Custom);
                if (s2 == null) { OuSound.Play("Locked"); flash = "NOT SAVED: YOUR CUSTOM PROGRESS COULD NOT BE READ (" + CareerExStore.LoadError + ")."; Refresh(); return; }
                PayPending(s2);   // (a season restarted below carries what is still owed after this: CareerExRules.CarryOwed)
                bool changed = !s2.customTracks.SequenceEqual(picked);
                s2.customTracks = picked.ToArray();
                var c = s2.champs.FirstOrDefault(x => x != null && x.id == CareerExIds.CustomChamp);
                if (changed && c != null && c.state == CareerExRules.Running)
                {   // EDIT TRACKS of a running season: the season again with the new tracks (the page asked first when a round had been raced)
                    var def = CareerExTracks.Championships(s2).FirstOrDefault(x => x.id == CareerExIds.CustomChamp);
                    if (def.id != null && CareerExRules.StartSeason(c, CareerExIds.Custom, def.pool, true)) Debug.Log("[CareerEx] custom: season " + (c.season + 1) + " restarted with the new tracks");
                }
                CareerExStore.Save(s2);
                Debug.Log("[CareerEx] custom tracks saved: " + string.Join(" | ", picked));
                ShowCareerExHub(CareerExIds.Custom);
            }, sideBody);
            shuffle = OcUi.Button("SHUFFLE", "careerex-custom-shuffle", () =>
            {   // the picks in a random order (the rounds' order); the list on the left keeps its place
                flash = null;
                if (!CareerExView.Shuffle(picked, unchecked((uint)Environment.TickCount ^ (uint)Guid.NewGuid().GetHashCode()))) { OuSound.Play("Locked"); return; }
                Refresh();
            }, sideBody, "oc-btn-quiet");
            clear = OcUi.Button("CLEAR", "careerex-custom-clear", () => { flash = null; picked.Clear(); Refresh(); }, sideBody, "oc-btn-quiet");
            OuWidgets.LinkColumn(new List<VisualElement> { done, shuffle, clear });

            int filter = Mathf.Clamp(s_customFilter, 0, CustomFilters.Length - 1);
            Fill(filter, picked.FirstOrDefault(Installed));
            _nav.OnTab = d => { int f = ((s_customFilter + d) % CustomFilters.Length + CustomFilters.Length) % CustomFilters.Length; Fill(f, KeyOf(_nav.Focused)); };
            _nav.OnAlt = () =>
            {   // Y / F: every track of the filter picked, or dropped when they all are
                flash = null;
                int n = CareerExView.ToggleAll(picked, Shown(s_customFilter).Select(t => t.key));
                if (n == 0) OuSound.Play("Locked");
                else if (picked.Count >= CareerExRules.MaxCustom && n > 0 && Shown(s_customFilter).Any(t => !picked.Contains(t.key))) flash = "AT MOST " + CareerExRules.MaxCustom + " TRACKS: THE FIRST ONES OF THE LIST WERE PICKED.";
                Refresh();
            };
            OcUi.Legend(_layer, (OuUi.KeySubmit, "PICK", null), (OuUi.KeyAlt, "ALL OF THE FILTER", null), (OuUi.KeyTabs, "FILTER", null), (OuUi.KeyCancel, "BACK", back));
            _nav.OnCancel = () => { back(); return true; };
            _nav.DefaultItem = () => lastRow != null && lastRow.panel != null ? lastRow : done;
            if (_nav.Focused == null) _nav.Focus(done);
        }
    }
}
