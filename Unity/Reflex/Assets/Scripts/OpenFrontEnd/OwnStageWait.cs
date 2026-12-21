// RESTORED CONTENT (championship weekend): the page a rider waits on once its stage is over for it while others still ride (its lap
// finished after the clock / the flag, or the hold ran out). Not part of the original PC game, where the finished rider rode on (in the
// weekend's PRACTICE that was more time on the track than the riders still out).
//   the bike   off the track for it (OriginalWorldRuntime.StageDone: not drawn, not heard, no input, no HUD)
//   the page   the race results' look (OuRaceResults): the side (your place, your times, the riders still out and the hold's time left)
//              and the live board (PRACTICE: by best lap; a heat / main / LCQ: by place), new times as they come in. No buttons: the
//              stage ends for everyone together (the results page); the pause page still opens.
// Up while the stage runs (race state InProgress) and this game's rider is done; one rider per game (SPLIT SCREEN keeps riding as before).
//   names  sw-page, sw-row-<i>
using System.Collections.Generic;
using System.Globalization;
using Reflex.Port.OriginalWorld;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    [DisallowMultipleComponent]
    public sealed class OwnStageWait : MonoBehaviour
    {
        const float RefreshEvery = 0.5f;
        OriginalWorldRuntime runtime;
        GameObject host;
        VisualElement root, body;
        bool shown, owns;
        float refreshAt;

        public bool Shown => shown;

        /// The world's rider is done with its weekend stage and others still ride (the page is wanted).
        public static bool Wanted(OriginalWorldRuntime rt)
        {
            if (!rt || !ChampWeekendFlow.InStage || RxSplitScreen.Active || ChampWeekendFlow.CardUp(rt)) return false;
            var race = rt.Race; if (race.valid == 0 || race.state != 2) return false;
            for (int i = 0; i < rt.DriverCount; i++) { var d = rt.Drivers[i]; if (d.local != 0) return d.finished != 0; }
            return false;
        }

        void Awake() => runtime = GetComponent<OriginalWorldRuntime>();

        void Update()
        {
            bool want = runtime && runtime.isActiveAndEnabled && Wanted(runtime);
            if (want != owns)
            {
                owns = want; if (runtime) runtime.StageDone = want;
                if (want) Debug.Log("[ChampWeekend] stage done for this rider: its bike leaves the track, the waiting page is up");
            }
            bool show = want && !runtime.paused;
            if (show != shown) { shown = show; if (show) { Build(); refreshAt = 0f; } else root?.AddToClassList("ou-results-hidden"); }
            if (shown && Time.unscaledTime >= refreshAt) { refreshAt = Time.unscaledTime + RefreshEvery; Fill(); }
        }

        void Build()
        {
            if (root != null) { root.RemoveFromClassList("ou-results-hidden"); return; }
            OuUi.EnsureEventSystem();
            host = new GameObject("Open Reflex stage wait"); host.transform.SetParent(transform, false);
            root = OuUi.CreateDocument(host, 74); OuTheme.Apply(root);
            foreach (var name in new[] { "OuRaceResults", "OuChampWeekend" })
            {
                var style = Resources.Load<StyleSheet>(OuUi.ResourceRoot + name);
                if (style) root.styleSheets.Add(style); else Debug.LogWarning("[ChampWeekend] missing stylesheet " + name);
            }
            var layer = OuUi.Div("mxa-layer mxa-dim ou-race-results ou-cw", root);
            layer.name = "sw-page"; layer.pickingMode = PickingMode.Ignore;
            body = OuUi.Div("ou-results-body", layer);
        }

        struct Line { public ReflexDriverResult d; public string name; }
        readonly List<Line> lines = new List<Line>();

        void Fill()
        {
            if (body == null || !runtime) return;
            bool practice = RxChampWeekend.PracticeInSession;
            int stage = RxChampWeekend.SessionStage;
            string label = stage >= 0 ? RxChampWeekend.StageLabel(stage) : "STAGE";
            lines.Clear();
            for (int i = 0; i < runtime.DriverCount; i++)
            {
                var d = runtime.Drivers[i];
                var entry = runtime.Roster?.entries.Find(e => e.slot.slot == d.slot);
                lines.Add(new Line { d = d, name = !string.IsNullOrEmpty(entry?.name) ? entry.name : "RIDER " + (d.slot + 1) });
            }
            if (practice) lines.Sort((a, b) =>
            {
                bool ta = a.d.best_lap > 0f && a.d.best_lap < 3600f, tb = b.d.best_lap > 0f && b.d.best_lap < 3600f;
                if (ta != tb) return ta ? -1 : 1;
                if (ta && a.d.best_lap != b.d.best_lap) return a.d.best_lap.CompareTo(b.d.best_lap);
                if (a.d.laps_completed != b.d.laps_completed) return b.d.laps_completed.CompareTo(a.d.laps_completed);
                return a.d.slot.CompareTo(b.d.slot);
            });
            else lines.Sort((a, b) => a.d.place != b.d.place ? (a.d.place <= 0 ? 1 : b.d.place <= 0 ? -1 : a.d.place.CompareTo(b.d.place)) : a.d.slot.CompareTo(b.d.slot));

            int out_ = 0, rank = 0, you = -1; Line me = default;
            for (int i = 0; i < lines.Count; i++) { if (lines[i].d.finished == 0) out_++; if (lines[i].d.local != 0) { you = i; me = lines[i]; } }
            rank = you >= 0 ? (practice ? you + 1 : me.d.place > 0 ? me.d.place : you + 1) : 0;

            body.Clear();
            OuTheme.Header(body, label + "  ·  FINISHED", "CHAMPIONSHIP WEEKEND  ·  " + (out_ > 0 ? "THE TIMES COME IN AS THE FIELD FINISHES" : "THE STAGE IS ENDING"));
            var pageEl = OuUi.Div("ou-page", body);
            if (lines.Count > RxRiderCap.Original) pageEl.AddToClassList("ou-results-big");
            var side = OuUi.Div("ou-page-side", pageEl); var main = OuUi.Div("ou-page-main", pageEl);

            var info = OuUi.Div("ou-results-info", side);
            if (rank > 0) OuWidgets.Place(info, rank, OuWidgets.Ordinal(rank));
            string wait = out_ == 0 ? "EVERYONE IS IN" : out_ == 1 ? "WAITING FOR 1 RIDER" : "WAITING FOR " + out_ + " RIDERS";
            OuWidgets.Pill(info, wait, out_ == 0 ? "good" : null).AddToClassList("ou-cw-status");
            var tiles = new List<(string, string, string)>();
            if (you >= 0)
            {
                if (practice) { tiles.Add(("BEST LAP", Clock(me.d.best_lap), "gold")); tiles.Add(("LAPS", me.d.laps_completed.ToString(CultureInfo.InvariantCulture), null)); }
                else { tiles.Add(("TIME", Clock(me.d.race_time), "gold")); tiles.Add(("BEST LAP", Clock(me.d.best_lap), null)); }
            }
            if (out_ > 0 && RxChampWeekend.SessionClock(out var c) && c.hold_until > 0f)
            {
                float left = Mathf.Max(0f, c.hold_until - c.elapsed);
                int s = Mathf.CeilToInt(left);
                tiles.Add(("STAGE ENDS IN", (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture), left <= 10f ? "bad" : null));
            }
            if (tiles.Count > 0) OuWidgets.StatGrid(info, tiles, 2);
            OwnRaceResults.FitSide(side, info);

            var spec = new OwnResultsSpec { title = label };
            if (practice) { spec.columns.Add(new OwnBoardColumn("BEST LAP", "ou-board-best")); spec.columns.Add(new OwnBoardColumn("LAPS", "ou-board-points")); }
            else { spec.columns.Add(new OwnBoardColumn("TIME", "ou-board-time")); spec.columns.Add(new OwnBoardColumn("BEST LAP", "ou-board-best")); }
            spec.columns.Add(new OwnBoardColumn("STATUS", "ou-board-status"));
            for (int i = 0; i < lines.Count; i++)
            {
                var d = lines[i].d;
                string status = d.finished != 0 ? "FINISHED" : "ON TRACK";
                var cells = practice
                    ? new[] { Clock(d.best_lap), d.laps_completed.ToString(CultureInfo.InvariantCulture), status }
                    : new[] { d.finished != 0 ? Clock(d.race_time) : "-", Clock(d.best_lap), status };
                int r = practice ? (d.best_lap > 0f && d.best_lap < 3600f ? i + 1 : 0) : d.place > 0 ? d.place : 0;
                spec.rows.Add(new OwnResultsRow { slot = d.slot, rank = r, name = (lines[i].name ?? "").ToUpperInvariant(), you = d.local != 0, cells = cells });
            }
            OwnRaceResults.BoardHead(main, spec);
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("ou-page-scroll"); scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden; main.Add(scroll);
            for (int i = 0; i < spec.rows.Count; i++) OwnRaceResults.BoardRow(scroll, spec, spec.rows[i]).name = "sw-row-" + i;
        }

        static string Clock(float t) => t > 0f && t < 3600f ? OuWidgets.Clock(t) : "-";

        void OnDisable()
        {
            if (owns && runtime) runtime.StageDone = false;
            owns = false; shown = false; root?.AddToClassList("ou-results-hidden");
        }
        void OnDestroy() { if (host) Destroy(host); }
    }
}
