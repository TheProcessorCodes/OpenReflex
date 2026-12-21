// EXPANDED CAREER: the championship hub and the round card (spec 5.4, 5.5).
//   hub   the variant's championships (COMBINED only: one per discipline, left; LB / RB or focusing a row switches), the shown one's ROUNDS
//         (the season's, or the next season's picks before it starts: place, points, NEXT, TRACK MISSING, SKIPPED) over the next round's track
//         picture, the STANDINGS (top 12 and YOU), and START (START SEASON / START ROUND n / SKIP ROUND n / NEW SEASON), EDIT TRACKS (CUSTOM;
//         asks first when it would restart a raced season) and RESET (asks first); FOCUSED / COMBINED: SHUFFLE under the standings (the
//         rounds still to race in a random order; before a season, the order START will use). Every opening settles what a race recorded and pays what
//         is owed (a refused payment is tried again here). BACK: the mode page (FOCUSED: its picker).
//         Names: careerex-hub, careerex-champ-<id>, careerex-round-<n>, careerex-standings, careerex-shuffle, careerex-start, careerex-edit, careerex-reset,
//         careerex-reset-cancel / careerex-reset-confirm, careerex-edit-confirm / careerex-edit-cancel.
//   card  a settled round: the place, +POINTS, PRIZE, the standings' top 5; after the season's last round its medal and CHAMPIONSHIP BONUS.
//         NEXT ROUND launches the next round, CHAMPIONSHIP (or BACK) the hub. Names: careerex-roundcard, careerex-roundcard-next / -hub.
using System;
using System.Collections.Generic;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The championships a hub lists: the variant's (CareerExTracks.Championships) and, in COMBINED, a running season whose pool has gone
        /// under 3 tracks since (it goes on).
        static List<(string id, string title, IReadOnlyList<CareerExTrack> pool)> CareerExHubChamps(CareerExSave s)
        {
            var defs = CareerExTracks.Championships(s);
            foreach (var c in s.champs.Where(x => x != null && x.state == CareerExRules.Running && defs.All(d => d.id != x.id)))
                defs.Add((c.id, c.title ?? c.id.ToUpperInvariant(), new List<CareerExTrack>()));
            return defs;
        }

        static string CareerExVariantName(string variant) => CareerExIds.VariantOf(variant) switch
        {
            CareerExVariant.Combined => "COMBINED", CareerExVariant.Focused => "FOCUSED", CareerExVariant.Custom => "CUSTOM", _ => "CAREER",
        };

        public void ShowCareerExHub(string variant, string focusChamp = null)
        {
            var save = CareerExStore.Load(variant);
            if (save == null)
            {   // the progress cannot be read now: said so, nothing is saved over it
                bool fromFocused = CareerExIds.VariantOf(variant) == CareerExVariant.Focused;
                ShowCareerExUnreadable(variant, () => { if (fromFocused) ShowCareerExFocused(); else ShowCareerModes(); }, () => ShowCareerExHub(variant, focusChamp));
                return;
            }
            SettlePending(save);
            bool paid = PayPending(save);   // (a result not settled yet, what a refused payment left owed: again whenever the hub opens)
            if (CareerExIds.VariantOf(variant) != null) CareerExStore.LastVariant = variant;
            var defs = CareerExHubChamps(save);
            int cur = Mathf.Max(0, defs.FindIndex(d => d.id == focusChamp));
            if (focusChamp == null)
            {   // no championship asked for: the one with a running season, else the first
                int running = defs.FindIndex(d => save.champs.Any(c => c != null && c.id == d.id && c.state == CareerExRules.Running));
                if (running >= 0) cur = running;
            }
            bool combined = variant == CareerExIds.Combined, custom = variant == CareerExIds.Custom, focused = CareerExIds.VariantOf(variant) == CareerExVariant.Focused;
            var mid = CareerExFrame("careerex-hub", "CAREER  ·  " + CareerExVariantName(variant), defs.Count > 0 ? defs[cur].title : CareerExVariantName(variant),
                                    CareerExVariantName(variant), null, out var title, out var note, out var bottom);
            var stage = _layer.Q("careerex-stage");
            var actions = OuUi.Div("cx-actions", null); bottom.Insert(0, actions);
            Action back = () => { if (focused) ShowCareerExFocused(); else ShowCareerModes(); };

            ScrollView champList = null;
            var champRows = new List<VisualElement>();
            if (combined) champList = CareerExListPanel(mid, "CHAMPIONSHIPS", "cx-champs", out _, out _);
            var rounds = CareerExListPanel(mid, "ROUNDS", "cx-rounds", out var roundsPanel, out var roundsInfo);
            roundsPanel.name = "careerex-rounds";
            var rightCol = OuUi.Div("cx-hub-right", mid); rightCol.name = "careerex-hub-right";
            var standPanel = OcUi.Panel(rightCol, "STANDINGS", out var standBody, out _, "cx-panel cx-standings");
            standPanel.name = "careerex-standings";
            var standInfo = OuUi.Text("", "cx-bar-info", standPanel.Q(className: "oc-panel-bar"));

            VisualElement start = null, shuffle = null;
            var roundRows = new List<VisualElement>();

            void Fill(int i)
            {
                cur = i;
                var def = defs[i];
                var s = CareerExStore.Load(variant) ?? save;   // (not readable a moment later: the page's own copy)
                var c = s.champs.FirstOrDefault(x => x != null && x.id == def.id);
                title.text = def.title;
                foreach (var r in champRows) r.EnableInClassList("cx-row-on", r.name == "careerex-champ-" + def.id);
                var act = CareerExView.StartOf(c, def.pool.Count, CareerExTracks.Installed, out int next);

                // ROUNDS: the season's, or (no season yet / one to come) the picks of the season START would make
                rounds.contentContainer.Clear(); roundRows.Clear();
                bool preview = c == null || c.state == CareerExRules.Idle;
                var shownRounds = preview
                    ? CareerExRules.SelectSeason(def.pool, c != null && c.seed != 0 ? c.seed : CareerExRules.SeedOf(variant, def.id), c?.season ?? 0, custom, custom ? 0 : c?.orderSalt ?? 0)
                        .Select(t => new CareerExRound { track = t.key, eventKey = t.eventKey, name = t.name, game = (int)t.game, discipline = (int)t.discipline }).ToArray()
                    : c.rounds ?? new CareerExRound[0];
                int season = (c?.season ?? 0) + 1;
                roundsInfo.text = preview ? (shownRounds.Length == 0 ? "" : "SEASON " + season + "  ·  " + shownRounds.Length + " ROUNDS")
                                : "SEASON " + season + "  ·  " + def.pool.Count + (def.pool.Count == 1 ? " TRACK" : " TRACKS");
                for (int k = 0; k < shownRounds.Length; k++)
                {
                    var r = shownRounds[k]; if (r == null) continue;
                    bool isNext = !preview && k == next && c.state == CareerExRules.Running;
                    bool missing = r.status == CareerExRules.Pending && !CareerExTracks.Installed(r.track);
                    string sub = CareerExIds.Title((CareerExGame)r.game) + (custom ? "  ·  " + CareerExIds.Title((CareerExDiscipline)r.discipline) : "");
                    Action submit = isNext ? () => CareerExStart(variant, def.id) : (Action)null;
                    var row = CareerExRow(rounds.contentContainer, "careerex-round-" + (k + 1), (r.name ?? r.track ?? "").ToUpperInvariant(), sub, submit, "cx-row-mid" + (isNext ? " cx-row-on" : ""));
                    int medal = r.status == CareerExRules.Settled && r.place >= 1 && r.place <= 3 ? r.place - 1 : -1;
                    row.Insert(0, OcUi.Slot(null, k + 1, medal, false, false, "oc-event-slot"));
                    var tags = RowTags(row);
                    if (r.status == CareerExRules.Settled)
                    {
                        OuUi.Text(CareerExView.Ordinal(r.place), "cx-place", tags).enableRichText = false;
                        OuUi.Text("+" + r.points + " PTS", "cx-points", tags).enableRichText = false;
                    }
                    else if (r.status == CareerExRules.Skipped) OcUi.Tag(tags, "SKIPPED");
                    else if (r.status == CareerExRules.Recorded) OcUi.Tag(tags, "RESULT PENDING", "orange");
                    else if (missing) OcUi.Tag(tags, "TRACK MISSING", "warn");
                    else if (isNext) OcUi.Tag(tags, "NEXT", "orange");
                    if (preview || r.status == CareerExRules.Pending && !isNext) row.AddToClassList("cx-row-pending");
                    roundRows.Add(row);
                }
                if (shownRounds.Length == 0)
                    OuUi.Text(custom ? "NO TRACK PICKED: EDIT TRACKS PICKS THE TRACKS OF YOUR CHAMPIONSHIP." : "NOT ENOUGH TRACKS INSTALLED FOR A SEASON OF THIS CHAMPIONSHIP.", "cx-empty", rounds.contentContainer).enableRichText = false;

                // the next round's track behind the page (else the first of the list)
                var pic = shownRounds.Skip(Mathf.Max(0, next)).Concat(shownRounds).Select(r => r == null ? null : CareerExTracks.Resolve(r.track)).FirstOrDefault(e => e != null);
                Texture2D tex = null;
                try { tex = pic != null ? OpenContent.Backdrop(pic) : null; } catch (Exception e) { Debug.LogWarning("[CareerEx] backdrop: " + e.Message); }
                SetBackground(tex); stage?.EnableInClassList("cx-stage-photo", tex != null);

                // STANDINGS
                standBody.Clear();
                var st = c != null && c.state != CareerExRules.Idle ? CareerExRules.Standings(c) : new List<CareerExSeat>();
                bool raced = c != null && (c.rounds ?? new CareerExRound[0]).Any(r => r != null && r.status == CareerExRules.Settled);
                standInfo.text = c != null && c.state == CareerExRules.Done ? "FINAL" : raced ? "AFTER ROUND " + ((c.rounds.Select((r, k) => (r, k)).Where(x => x.r != null && x.r.status != CareerExRules.Pending).Select(x => x.k + 1).DefaultIfEmpty(0).Max())) : "";
                if (!raced) OuUi.Text(c != null && c.state == CareerExRules.Running ? "THE FIELD FILLS IN AFTER THE FIRST ROUND." : "EVERY ROUND'S TOP 12 SCORE POINTS: 12 FOR A WIN DOWN TO 1 FOR 12TH. THE TOP THREE OF THE SEASON WIN A MEDAL AND A BONUS.", "cx-empty", standBody).enableRichText = false;
                else
                {
                    var head = OuUi.Div("cx-stand-head", standBody); head.pickingMode = PickingMode.Ignore;
                    OuUi.Text("POS", "cx-stand-pos", head); OuUi.Text("RIDER", "cx-stand-name", head); OuUi.Text("PTS", "cx-stand-pts", head);
                    int you = st.FindIndex(x => x.you);
                    for (int k = 0; k < st.Count && k < 12; k++) StandRow(standBody, k + 1, st[k]);
                    if (you >= 12) { OuUi.Text("· · ·", "cx-stand-gap", standBody); StandRow(standBody, you + 1, st[you]); }
                }

                // START / EDIT TRACKS / RESET
                actions.Clear();
                var acts = new List<VisualElement>();
                bool locked = act == CareerExView.Action.NeedsTracks || act == CareerExView.Action.Waiting;
                start = OcUi.Button(CareerExView.StartLabel(act, next), "careerex-start", () => { if (locked) { OuSound.Play("Locked"); return; } CareerExStart(variant, def.id); }, actions, locked ? "oc-btn-locked" : null);
                acts.Add(start);
                if (custom)
                {
                    var edit = OcUi.Button("EDIT TRACKS", "careerex-edit", () =>
                    {
                        var c2 = CareerExStore.Load(variant)?.champs.FirstOrDefault(x => x != null && x.id == def.id);   // (not readable: the picker says so)
                        if (!CareerExView.EditResetsSeason(c2)) { ShowCareerExCustom(true); return; }
                        OpenPopup("careerex-edit-ask", "EDIT TRACKS", null, "NEW TRACKS RESTART THE CURRENT SEASON: ITS ROUNDS AND POINTS START AGAIN. CREDITS YOU HAVE WON ARE KEPT.",
                            () => { }, 1, false, ("EDIT TRACKS", "careerex-edit-confirm", () => ShowCareerExCustom(true)), ("CANCEL", "careerex-edit-cancel", null));
                    }, actions, "oc-btn-quiet");
                    acts.Add(edit);
                }
                if (c != null && (c.state != CareerExRules.Idle || c.seasonsDone > 0))
                {
                    var reset = OcUi.Button("RESET", "careerex-reset", () =>
                        OpenPopup("careerex-reset-ask", "RESET CHAMPIONSHIP", def.title, "EVERY SEASON AND MEDAL OF THIS CHAMPIONSHIP IS WIPED AND IT STARTS AGAIN FROM SEASON 1." + (custom ? " YOUR TRACKS ARE KEPT." : "") + " CREDITS YOU HAVE WON ARE KEPT.",
                            () => { }, 0, false, ("CANCEL", "careerex-reset-cancel", null),
                            ("RESET", "careerex-reset-confirm", () => { ResetCareerEx(CareerExStore.Load(variant), def.id); ShowCareerExHub(variant, def.id); })),
                        actions, "oc-btn-quiet");
                    acts.Add(reset);
                }
                // SHUFFLE (FOCUSED / COMBINED, right column): the rounds still to race in a random order (no season yet: the season START makes)
                shuffle?.RemoveFromHierarchy(); shuffle = null;
                if (!custom)
                {
                    int movable = c != null && c.state == CareerExRules.Running ? c.rounds.Count(r => r != null && r.status == CareerExRules.Pending)
                                : c == null || c.state == CareerExRules.Idle ? shownRounds.Length : 0;
                    bool canShuffle = movable >= 2;
                    shuffle = OcUi.Button("SHUFFLE", "careerex-shuffle", () =>
                    {
                        var s2 = CareerExStore.Load(variant);
                        if (s2 == null || !canShuffle) { OuSound.Play("Locked"); return; }
                        var c2 = CareerExRules.Champ(s2, def.id, def.title);
                        uint rnd = unchecked((uint)Environment.TickCount ^ (uint)Guid.NewGuid().GetHashCode());
                        if (!CareerExRules.ShuffleRounds(c2, variant, def.pool, rnd) || !CareerExStore.Save(s2)) { OuSound.Play("Locked"); return; }
                        Debug.Log("[CareerEx] " + variant + "/" + def.id + ": rounds shuffled");
                        Fill(cur);
                        if (shuffle != null) _nav.Focus(shuffle);
                    }, rightCol, "oc-btn-quiet" + (canShuffle ? "" : " oc-btn-locked"));
                }
                OuWidgets.LinkRow(acts);
                OuWidgets.LinkColumn(roundRows);
                var anchor = roundRows.FirstOrDefault(r => r.ClassListContains("cx-row-on")) ?? roundRows.LastOrDefault();
                if (shuffle != null)
                {
                    var sn = (OuNavItem)shuffle.userData;
                    sn.left = anchor ?? start; sn.down = start; sn.up = shuffle; sn.right = shuffle;
                    foreach (var r in roundRows) ((OuNavItem)r.userData).right = shuffle;
                    ((OuNavItem)acts[acts.Count - 1].userData).right = shuffle;
                }
                foreach (var a in acts) ((OuNavItem)a.userData).up = anchor ?? a;
                if (roundRows.Count > 0) ((OuNavItem)roundRows[roundRows.Count - 1].userData).down = start;
                var champRow = champRows.FirstOrDefault(r => r.name == "careerex-champ-" + def.id);
                foreach (var r in roundRows) ((OuNavItem)r.userData).left = champRow ?? r;
                foreach (var r in champRows) ((OuNavItem)r.userData).right = anchor ?? start;

                // the note: what is going on
                int owed = c == null ? 0 : CareerExRules.Owed(c);
                note.text = owed > 0 && !paid ? CareerExView.Credits(owed) + " OWED: PAID AS SOON AS YOUR PROFILE CAN BE SAVED."
                          : act == CareerExView.Action.NeedsTracks ? (custom ? "PICK AT LEAST " + CareerExRules.MinRounds + " INSTALLED TRACKS WITH EDIT TRACKS." : "THIS CHAMPIONSHIP NEEDS AT LEAST " + CareerExRules.MinRounds + " INSTALLED TRACKS.")
                          : act == CareerExView.Action.SkipRound ? "ROUND " + (next + 1) + "'S TRACK IS NOT INSTALLED: SKIP IT (NO POINTS), OR INSTALL IT AGAIN."
                          : act == CareerExView.Action.NewSeason ? "SEASON " + season + " OVER: " + (c.lastMedal >= 0 ? CareerExView.MedalName(c.lastMedal) + " MEDAL." : "NO MEDAL.") + (c.bestMedal >= 0 ? " BEST: " + CareerExView.MedalName(c.bestMedal) + "." : "")
                          : act == CareerExView.Action.StartSeason ? (c != null && c.seasonsDone > 0 ? "" : "POINTS FOR THE TOP 12 OF EVERY ROUND. THE SEASON'S TOP 3 WIN A MEDAL AND A BONUS.")
                          : "";
            }

            void StandRow(VisualElement parent, int pos, CareerExSeat seat)
            {
                var row = OuUi.Div("cx-stand" + (seat.you ? " cx-stand-you" : "") + (pos <= 3 ? " cx-stand-" + pos : ""), parent); row.pickingMode = PickingMode.Ignore;
                OuUi.Text(pos.ToString(), "cx-stand-pos", row);
                OuUi.Text(seat.you ? "YOU" : (seat.name ?? "").ToUpperInvariant(), "cx-stand-name", row).enableRichText = false;
                OuUi.Text(seat.points.ToString(), "cx-stand-pts", row);
            }

            if (combined)
            {
                for (int k = 0; k < defs.Count; k++)
                {
                    int idx = k; var def = defs[k];
                    var c = save.champs.FirstOrDefault(x => x != null && x.id == def.id);
                    var row = CareerExRow(champList.contentContainer, "careerex-champ-" + def.id, def.title, CareerExView.Progress(c), () => { if (cur != idx) Fill(idx); if (start != null) _nav.Focus(start); }, "cx-row-tall");
                    row.Insert(0, OcUi.Slot(null, 0, c?.bestMedal ?? -1, false, false, "oc-event-slot"));
                    row.RegisterCallback<FocusInEvent>(_ => { if (cur != idx) Fill(idx); });
                    champRows.Add(row);
                }
                OuWidgets.LinkColumn(champRows);
                _nav.OnTab = d =>
                {
                    if (defs.Count < 2) return;
                    bool onChamp = champRows.Contains(_nav.Focused);
                    int i = Mathf.Clamp(cur + d, 0, defs.Count - 1);
                    if (i == cur) return;
                    Fill(i);
                    _nav.Focus(onChamp ? champRows[i] : start);
                };
            }

            if (defs.Count == 0)
            {
                OuUi.Text("NO CHAMPIONSHIP HERE HAS " + CareerExRules.MinRounds + " INSTALLED TRACKS.", "cx-empty", rounds.contentContainer).enableRichText = false;
                start = OcUi.Button("BACK", "careerex-start", back, actions, "oc-btn-quiet");
            }
            else Fill(cur);
            var legend = new List<(string, string, Action)> { (OuUi.KeySubmit, "SELECT", null), (OuUi.KeyCancel, "BACK", back) };
            if (combined && defs.Count > 1) legend.Add((OuUi.KeyTabs, "CHAMPIONSHIP", null));
            OcUi.Legend(_layer, legend.ToArray());
            _nav.OnCancel = () => { back(); return true; };
            _nav.DefaultItem = () => start;
            _nav.Focus(start);
            if (champList != null && cur < champRows.Count) champList.schedule.Execute(() => OuNav.Reveal(champRows[cur])).ExecuteLater(60);
        }

        /// START of a championship: a new season (then the hub again, START ROUND 1 focused), or its next round (raced, or skipped when its track is
        /// missing).
        void CareerExStart(string variant, string champId)
        {
            var s = CareerExStore.Load(variant);
            if (s == null) { OuSound.Play("Locked"); ShowCareerExHub(variant, champId); return; }   // (not readable now: the hub says so)
            var c = s.champs.FirstOrDefault(x => x != null && x.id == champId);
            if (c == null || c.state != CareerExRules.Running)
            {
                if (!StartCareerExSeason(s, champId)) { OuSound.Play("Locked"); return; }
                ShowCareerExHub(variant, champId);
                return;
            }
            int next = CareerExRules.NextRound(c);
            if (next < 0) { OuSound.Play("Locked"); return; }
            StartCareerExRound(s, c, next);
        }

        // ------------------------------------------------------------------------------------------------ the round card

        /// A settled round's card (the return from its race): place, +points, prize, the standings' top 5; after the season's last round its
        /// medal and bonus. NEXT ROUND launches the next round; CHAMPIONSHIP / BACK: the hub.
        public void ShowCareerExRoundCard(CareerExSave s, CareerExChamp c, int i)
        {
            var r = c.rounds[i];
            bool final = c.state == CareerExRules.Done;
            int n = c.rounds.Length;
            var body = CareerChoicePage("careerex-roundcard", "ROUND " + (i + 1) + " RESULT", ((r.name ?? "").ToUpperInvariant() + "  ·  " + (c.title ?? c.id).ToUpperInvariant() + "  ·  ROUND " + (i + 1) + " OF " + n), "", out var note);
            var panel = body.parent; panel.AddToClassList("cx-card");
            CareerExSheet(panel.parent);
            note.style.display = DisplayStyle.None;
            var row = OuUi.Div("cx-card-row", body); row.pickingMode = PickingMode.Ignore;
            var left = OuUi.Div("cx-card-left", row); left.pickingMode = PickingMode.Ignore;
            var right = OuUi.Div("cx-card-right", row); right.pickingMode = PickingMode.Ignore;
            if (r.place > 0) OcUi.Place(left, r.place, CareerExView.Ordinal(r.place).Substring(r.place.ToString().Length));
            else OcUi.Stat(left, "PLACE", "DID NOT FINISH");
            var stats = OuUi.Div("oc-stats", left); stats.pickingMode = PickingMode.Ignore;
            OcUi.Stat(stats, "POINTS", "+" + r.points, r.points > 0 ? "good" : null).name = "careerex-roundcard-points";
            OcUi.Stat(stats, "PRIZE", CareerExView.Credits(r.prize), r.prize > 0 ? "gold" : null).name = "careerex-roundcard-prize";
            int place = CareerExRules.YourPlace(c);
            OcUi.Stat(stats, final ? "FINAL" : "STANDING", CareerExView.Ordinal(place));
            if (final)
            {
                var medal = OcUi.Reward(left, "SEASON " + (c.season + 1), CareerExView.MedalName(c.lastMedal), c.lastMedal >= 0 ? "gold" : null); medal.name = "careerex-roundcard-medal";
                var cup = c.lastMedal >= 0 ? OcUi.Trophy(c.lastMedal) : null;
                if (cup) { var t = OuUi.Div("cx-trophy", medal); t.style.backgroundImage = cup; t.pickingMode = PickingMode.Ignore; medal.Insert(1, t); }
                OcUi.Reward(left, "CHAMPIONSHIP BONUS", CareerExView.Credits(c.bonus), c.bonus > 0 ? "good" : null).name = "careerex-roundcard-bonus";
            }
            OuUi.Text(final ? "FINAL STANDINGS" : "STANDINGS AFTER ROUND " + (i + 1), "cx-card-heading", right).enableRichText = false;
            var st = CareerExRules.Standings(c);
            var head = OuUi.Div("cx-stand-head", right); head.pickingMode = PickingMode.Ignore;
            OuUi.Text("POS", "cx-stand-pos", head); OuUi.Text("RIDER", "cx-stand-name", head); OuUi.Text("PTS", "cx-stand-pts", head);
            int you = st.FindIndex(x => x.you);
            void Line(int k) { var x = st[k]; var l = OuUi.Div("cx-stand" + (x.you ? " cx-stand-you" : "") + (k < 3 ? " cx-stand-" + (k + 1) : ""), right); l.pickingMode = PickingMode.Ignore; OuUi.Text((k + 1).ToString(), "cx-stand-pos", l); OuUi.Text(x.you ? "YOU" : (x.name ?? "").ToUpperInvariant(), "cx-stand-name", l).enableRichText = false; OuUi.Text(x.points.ToString(), "cx-stand-pts", l); }
            for (int k = 0; k < st.Count && k < 5; k++) Line(k);
            if (you >= 5) { OuUi.Text("· · ·", "cx-stand-gap", right); Line(you); }

            var buttonsRow = OuUi.Div("cx-card-buttons", body);
            var buttons = new List<VisualElement>();
            int next = c.state == CareerExRules.Running ? CareerExRules.NextRound(c) : -1;
            Action hub = () => ShowCareerExHub(s.variant, c.id);
            if (next >= 0)
                buttons.Add(OcUi.Button("NEXT ROUND", "careerex-roundcard-next", () => CareerExStart(s.variant, c.id), buttonsRow));
            buttons.Add(OcUi.Button("CHAMPIONSHIP", "careerex-roundcard-hub", hub, buttonsRow, next >= 0 ? "oc-btn-quiet" : null));
            if (next >= 0)
            {
                var nr = c.rounds[next];
                OuUi.Text("NEXT: ROUND " + (next + 1) + "  ·  " + (nr.name ?? "").ToUpperInvariant() + (CareerExTracks.Installed(nr.track) ? "" : "  ·  TRACK MISSING"), "cx-card-next", body).enableRichText = false;
            }
            else if (final) OuUi.Text("SEASON " + (c.season + 1) + " IS OVER: NEW SEASON IS ON THE CHAMPIONSHIP PAGE.", "cx-card-next", body).enableRichText = false;
            OuWidgets.LinkRow(buttons);
            OcUi.Legend(_layer, (OuUi.KeySubmit, "SELECT", null), (OuUi.KeyCancel, "CHAMPIONSHIP", hub));
            _nav.OnCancel = () => { hub(); return true; }; _nav.DefaultItem = () => buttons[0]; _nav.Focus(buttons[0]);
        }
    }
}
