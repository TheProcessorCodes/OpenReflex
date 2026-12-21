// The MODERN race HUD (OPTIONS > CAMERA & HUD > HUD STYLE MODERN; the pause menus' HUD STYLE), in Open Unleashed's MxaRaceHud look
// (MxaHudKit's panels and type). This component drives it: it fills the shared ReflexHudModel from the running game every frame and
// hands it to ReflexHudView (ReflexHudView.cs / .Modes.cs: the layout, the animations; the gallery drives the same view with
// synthetic models). What it shows, per mode, is in the view's header and the model's (ReflexHudModel.HudMode): lap races (Race,
// Waypoint, Terracross, Powercross), Eliminator, Overtake, Outrun, Section Race, Freestyle, Free Ride and its challenges, with the
// position / field board, the timers, the speed and gear gauge, the countdowns, the warnings and the mode's own counters.
// ORIGINAL keeps the game's own HUD exactly as before (OriginalLiveUi's live layers, or OriginalHud's hand-built fallback). MODERN
// hides the game's HUD page layers (a CanvasGroup at alpha 0 on the live layer views of the "... Single Player Page"; OriginalHud's
// canvas) and shows this one, in every mode it covers (ReflexHudModel.Covered: a Tutorial, and a live Free Ride with the game's own
// Hit Discovery page, keep the game's HUD: OriginalHud.ClientHides asks CoversMode); the post-race pages, popups and the pause page
// stay the game's. Switched live. H hides the HUD (both styles) for the session, unless the game binds H (its remap table).
using System.Collections.Generic;
using Reflex.Port.Options;
using Reflex.Port.OriginalWorld;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Reflex.Port.Hud
{
    [DisallowMultipleComponent, DefaultExecutionOrder(900)]
    public sealed class ReflexModernHud : MonoBehaviour
    {
        OriginalWorldRuntime rt; OriginalLiveUi live;
        public readonly ReflexHudModel Model = new ReflexHudModel();
        ReflexHudView view;
        // SPLIT SCREEN (w-split): the second rider's HUD, the same model + view in the bottom half (HudSafeRoot's half 1), filled from the
        // runtime's SplitHud; shown only while the screen is cut in two (RxSplitScreen.TwoViews)
        readonly ReflexHudModel model2 = new ReflexHudModel(); ReflexHudView view2; float optionsAt2 = -1f; string fillError2;
        /// The second rider's model and view (tests; the view is null until first shown).
        public ReflexHudModel Model2 => model2;
        public ReflexHudView View2 => view2;
        OriginalFreeRideHud originalFreeRide;   // HUD STYLE ORIGINAL: the install's Free Ride / challenge layers (compass, timer, Hit Discovery ...; the open core has no page of the game's there)
        Canvas canvas;   // the view's canvas (the career flow's probe reads this field)

        /// The MODERN HUD is on screen.
        public bool Shown => canvas && canvas.enabled && fullHud;
        public bool SpeedometerShown => canvas && canvas.enabled && presentation != 0;
        bool fullHud; int presentation;
        /// The game's live HUD layers are hidden by the style / H (tests).
        public bool LiveHudHidden { get; private set; }
        /// The game's HUD page shows in the live UI this frame (its "... Single Player Page" layers).
        public bool LiveHudPage { get; private set; }
        /// HUD STYLE ORIGINAL's Free Ride / challenge layers (tests; null until first shown).
        public OriginalFreeRideHud OriginalFreeRide => originalFreeRide;
        /// The view (the gallery and the tests read its options and counters).
        public ReflexHudView View => view;
        /// The bottom of the MODERN HUD's right column on screen (pixels from the top), 0 while the HUD or the column is not shown.
        public float RightColumnBottomPx => Shown && view != null ? view.RightColumnBottomPx : 0f;
        /// The left column's bottom (screen px from the top; 0 none), for PRACTICE's lap list (w-lb-practice).
        public float LeftColumnBottomPx => Shown && view != null ? view.LeftColumnBottomPx : 0f;
        /// The minimap's top edge (share of the screen height from the top; 0 off).
        public float MinimapTop => Shown && view != null ? view.MinimapTop : 0f;

        /// The MODERN HUD has a layout for the race that runs now (a mode it does not cover keeps the game's HUD: OriginalHud.ClientHides).
        public static bool CoversMode { get; private set; } = true;

        float optionsAt = -1f;

        void Awake() { rt = GetComponent<OriginalWorldRuntime>(); }

        void Build()
        {
            if (view != null) return;
            view = ReflexHudView.Create(transform, "Modern HUD", 11);
            canvas = view.Canvas;
            view.Options.FromSettings();
        }

        // ------------------------------------------------------------------------------------------------ per frame
        void Update()
        {
            // H: the HUD hidden / shown (a port extra; the key stays the game's when its remap table binds it)
            var kb = Keyboard.current;
            if (kb != null && kb.hKey.wasPressedThisFrame && rt && rt.Running && !MenuOpen && !OriginalOnboardAdjust.KeyboardCaptured && !OriginalInput.GameBinds(Key.H))
                ReflexSettings.HudHidden = !ReflexSettings.HudHidden;
        }

        bool MenuOpen => ReflexOptions.IsOpen || rt && (rt.OwnMenuActive || rt.pauseMenu && rt.pauseMenu.IsOpen) || OriginalPostRace.Active;

        void LateUpdate() { var am = Reflex.Port.Platform.ReflexAllocMeter.Begin(); LateUpdateMetered(); Reflex.Port.Platform.ReflexAllocMeter.End(Reflex.Port.Platform.ReflexAllocMeter.Hud, am); }   // (the perf line's alloc share, w-gcspikes)
        void LateUpdateMetered()
        {
            if (!rt) return;
            if (!live) live = rt.GetComponent<OriginalLiveUi>();
            float real = Time.unscaledDeltaTime;
            FillModel(real);
            TickCourse();
            bool modern = ReflexSettings.HudStyle == HudStyle.Modern || Reflex.Port.RxCore.RxSplitScreen.Active;   // (SPLIT SCREEN: both riders the MODERN HUD, the classic one cannot be made twice)
            bool liveHud = live && live.enabled && live.Running && !(live.race && live.Unavailable);
            LiveHudPage = liveHud && HudPageShown();
            // The modes the MODERN HUD lays out. The legacy plugin's live Free Ride page carries the game's own Hit Discovery component and stays the game's
            // there; the open core exports the discovery counts (rx_session_race_hud), which this HUD draws. A Tutorial's prompts are the game's.
            bool covered = Model.Covered && !(liveHud && Model.mode == HudMode.FreeRide);
            CoversMode = covered || Model.mode == HudMode.None;
            bool unobstructed = rt.Running && !Model.inPost && !OriginalPostRace.Active && !rt.IntroCardShown && rt.OriginalHudVisible && !ReflexSettings.HudHidden && !(rt.hovercraft && rt.hovercraft.Driving)
                                && !MenuOpen && (!liveHud || LiveHudPage);
            presentation = Presentation(modern, ReflexSettings.ClassicSpeedometer, covered, unobstructed);
            bool show = presentation != 0;
            fullHud = presentation == 2;
            // A gauge-only overlay must never suppress the classic race display.
            bool hideLive = liveHud && (modern && covered || ReflexSettings.HudHidden);
            if (hideLive != LiveHudHidden || hideLive) HideLiveHud(hideLive);
            if (show) Build();
            if (view != null)
            {
                if (show && !view.Visible) view.Visible = true;
                if (Time.unscaledTime >= optionsAt) { optionsAt = Time.unscaledTime + 0.25f; view.Options.FromSettings(); }
                if (view.Visible)
                {
                    view.Apply(Model, real, presentation);
                    // fully faded out: off the canvas
                    if (!show && view.GroupsShown == 0) view.Visible = false;
                }
            }
            SecondHud(unobstructed, real);
            // Gauge-only mode preserves the classic HUD, except its duplicate
            // authored numeric speed. Use actual canvas visibility, not just a preference.
            if (rt.originalHud) rt.originalHud.SetLegacySpeedometerHidden(SpeedometerShown);
            TickOriginalFreeRide(modern, unobstructed && !liveHud, real);
        }

        // MINIMAP: the lap's centre line, asked of the core once per world (rx_session_course, on the simulation thread between two frames; it
        // answers 0 until the race has its driver, so asked again every second until then). Only while the option is on and a lap race runs.
        // A lap race asked at its start also gets its start chute: rx_session_course leaves the nodes before the lap out, rx_session_race_line_ex
        // gives the nodes ahead of the rider to the end of its section, which at the gate is the chute (HudCourse.Chute).
        // A Waypoint race: its gates in their order instead (rx_session_course_gates), led in from the
        // rider's place while no gate is passed (the start); rx_session_course is never asked there (it reads the lap race driver's track
        // fields, which a waypoint driver does not have).
        // Both split screen riders ride the same lap: one line for both.
        long courseWorld = -1; float courseAskAt; HudCourse course; volatile HudCourse courseTaken; long courseTakenWorld; bool courseMissing;
        // A Waypoint race on a custom track: its road, the track map's line (TrackPictures.RaceLine, read on a pool thread once per world), put
        // on the course once both are there, if it is one road (a few runs: RoadRuns; Untamed's open-country courses have scattered hints
        // there, 2026-12-17: Greenfield 60 runs, Del Sol 36, Split Oak's roads 3) and lies on the gates (GateMiss: a road from another course
        // or at another scale is dropped). Otherwise the gates' straight lines stay.
        System.Threading.Tasks.Task<(float[] road, int runs)> roadTask; long roadWorld = -1; float[] gateCopy; int gateCount;
        const float RoadGateMissFeet = 40f;
        static int RoadRuns(int gates) => 2 + gates / 8;
        void TickCourse()
        {
            long world = rt.WorldGeneration;
            if (world != courseWorld) { courseWorld = world; course = null; courseAskAt = 0f; roadTask = null; gateCopy = null; }
            var got = courseTaken;
            if (got != null) { courseTaken = null; if (courseTakenWorld == world) course = got; }
            if (Model.mode == HudMode.Waypoint && ReflexSettings.HudMinimap && roadWorld != world)
            {
                roadWorld = world;
                var mod = Reflex.Port.Content.TrackMods.Bound; float scale = Reflex.Port.RxCore.RxMapScale.Current;
                if (mod != null)
                    roadTask = System.Threading.Tasks.Task.Run(() =>
                    {
                        var pieces = Reflex.Port.Content.TrackPictures.RaceLine(mod, "-wp", out string name);
                        var road = HudCourse.RoadFrom(pieces, scale, out int runs);
                        Debug.Log(road != null ? $"[Minimap] {mod.id}: the road from {name}, {road.Length / 4} pieces in {runs} runs" : $"[Minimap] {mod.id}: no road line, the gates' straight lines");
                        return (road, runs);
                    });
            }
            if (course != null && course.gates && course.road == null && roadTask != null && roadTask.IsCompleted && gateCopy != null)
            {
                var (road, runs) = roadTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? roadTask.Result : (null, 0); roadTask = null;
                float miss = HudCourse.GateMiss(road, gateCopy, gateCount);
                bool one = runs <= RoadRuns(gateCount), on = miss <= RoadGateMissFeet;
                if (road != null) Debug.Log($"[Minimap] the road lies {miss:0.0} ft from the gates (middle gate), {runs} runs" + (one && on ? "" : !one ? ": scattered, not one road: the gates' straight lines" : ": not this course's: the gates' straight lines"));
                if (road != null && one && on) course.road = road;
            }
            Model.course = course; model2.course = course;
            var mode = Model.mode;
            bool lapRace = mode == HudMode.Race || mode == HudMode.Eliminator || mode == HudMode.Overtake || mode == HudMode.Outrun || mode == HudMode.SectionRace;
            bool waypoint = mode == HudMode.Waypoint;
            // (asked once the race is under way, its countdown at the earliest: before it the rider is not placed at the start yet)
            if (course != null || courseMissing || !ReflexSettings.HudMinimap || !(lapRace || waypoint) || !Model.valid || Model.state < 1 || !rt.Running || rt.SimDriver == null || Time.unscaledTime < courseAskAt) return;
            courseAskAt = Time.unscaledTime + 1f;
            // the rider's place when it is at the start (the countdown, or the first moments of the race before a lap or a gate is done):
            // where the chute or the way to the first gate leads in from
            // (a Powercross or an Unleashed national starts behind the line: lap -1)
            bool atStart = Model.mapKnown && (Model.state == 1 || Model.state == 2 && Model.raceTime < 5f) && Model.lapsCompleted <= 0 && Model.gatesPassed == 0;
            float startX = Model.mapX, startZ = Model.mapZ;
            rt.SimDriver.BetweenFrames(session =>
            {   // (the simulation thread)
                try
                {
                    var buf = new float[3 * Reflex.Port.RxCore.RxCourse.MaxPoints];
                    if (waypoint)
                    {   // the gates in order; more than one lap: the route loops back to the first gate
                        int g = Reflex.Port.RxCore.RxCourse.Gates(session, buf, out int laps);
                        if (g >= 2) { gateCopy = (float[])buf.Clone(); gateCount = g; courseTakenWorld = world; courseTaken = HudCourse.FromGates(buf, g, laps > 1, atStart, startX, startZ); }
                        return;
                    }
                    int n = Reflex.Port.RxCore.RxCourse.Line(session, buf, out bool closed, out _);
                    if (n < 8) return;
                    float[] chute = null; int chuteN = 0;
                    try
                    {
                        // (a chute is a few dozen nodes, a few hundred on a converted track with nodes 2 ft apart; its section can go on round the lap)
                        var line = new float[3 * 1024];
                        int ln = Reflex.Port.RxCore.RxApiNative.rx_session_race_line_ex(session, line, (uint)(line.Length / 3), out int lineClosed);
                        chute = new float[line.Length + 6];   // (the rider at the gate first, the join last)
                        chuteN = HudCourse.Chute(buf, n, line, ln, lineClosed != 0, ln >= line.Length / 3, chute, atStart, startX, startZ);
                    }
                    catch (System.EntryPointNotFoundException) { }   // (an older core: the lap without its chute)
                    courseTakenWorld = world; courseTaken = HudCourse.Make(chute, chuteN, buf, n, closed, false);
                }
                catch (System.EntryPointNotFoundException) { courseMissing = true; }   // an older core: no minimap
            });
        }

        // A fill that throws (bad install data) must not stop the HUD: the clock, the lap and the rest still draw from what was filled, and the
        // error is logged once per message instead of every frame (a German install's missing trick names froze the timer and the lap, 2026-11-05).
        string fillError;
        void FillModel(float real)
        {
            try { Model.Fill(rt, rt.paused ? 0f : real); }
            catch (System.Exception e)
            {
                if (e.Message != fillError) { fillError = e.Message; Debug.LogException(e); }
            }
        }

        // SPLIT SCREEN (w-split): the second rider's HUD. The model is filled whenever the world has a second rider (its event baselines stay
        // in step through a one-view spell); the view is on only while two views are shown, and goes at once when they collapse (its safe
        // root is the whole screen then: no fade there). unobstructed is the first rider's (the menus, the intro card, H, Post: the same for both).
        void SecondHud(bool unobstructed, float real)
        {
            var src = Reflex.Port.RxCore.RxSplitScreen.Active ? rt.SplitHud : null;
            bool have = src != null && src.Valid;
            if (have)
            {
                try { model2.Fill(src, rt.paused ? 0f : real); }
                catch (System.Exception e) { if (e.Message != fillError2) { fillError2 = e.Message; Debug.LogException(e); } }
            }
            bool two = have && Reflex.Port.RxCore.RxSplitScreen.TwoViews;
            int p2 = two && unobstructed && model2.Covered ? 2 : 0;
            if (p2 != 0 && view2 == null) { view2 = ReflexHudView.Create(transform, "Modern HUD (player 2)", 11, 1); view2.Options.FromSettings(); }
            if (view2 == null) return;
            if (!two) { if (view2.Visible) { view2.Visible = false; view2.Snap(); } return; }
            if (p2 != 0 && !view2.Visible) view2.Visible = true;
            if (Time.unscaledTime >= optionsAt2) { optionsAt2 = Time.unscaledTime + 0.25f; view2.Options.FromSettings(); }
            if (view2.Visible)
            {
                view2.Apply(model2, real, p2);
                if (p2 == 0 && view2.GroupsShown == 0) view2.Visible = false;
            }
        }

        // HUD STYLE ORIGINAL in the open core's Free Ride, its challenges and the Waypoint race (its compass only): the install's layers (OriginalFreeRideHud): the compass (the camera's
        // heading; the challenge areas, the targets or the finish from rx_session_compass), the event timer, the counter ("n/m" for 3 s on a find / a
        // hit), the Hill Climb's height. A live Free Ride page (the legacy emulator's UI) carries the components itself; MODERN has its own panels.
        void TickOriginalFreeRide(bool modern, bool unobstructed, float dt)
        {
            var page = OriginalFreeRideHud.Page.None;
            if (Model.mode == HudMode.FreeRide) page = OriginalFreeRideHud.Page.FreeRide;
            else if (Model.mode == HudMode.Waypoint) page = OriginalFreeRideHud.Page.Waypoint;   // its compass: the way to the next gate (the race HUD is OriginalHud's)
            else if (Model.mode == HudMode.Challenge)
                page = Model.challengeKind == 1 ? OriginalFreeRideHud.Page.HillClimb : Model.challengeKind == 6 ? OriginalFreeRideHud.Page.Trailblazer
                     : Model.challengeKind == 8 ? OriginalFreeRideHud.Page.TargetPractice : OriginalFreeRideHud.Page.FreeRide;
            bool allowed = !modern && unobstructed && page != OriginalFreeRideHud.Page.None;
            if (originalFreeRide == null)
            {
                if (!allowed) return;
                originalFreeRide = new OriginalFreeRideHud(transform);
            }
            var cam = rt.chaseCamera ? rt.chaseCamera.transform : null;
            // the EventTimerComponent (MXUITimerComponent 005f7140) shows in every activity but the Free Ride's (UI kind 8): the time left, or the clock of an
            // activity that counts up (Trailblazer): the challenge's clock, whether or not it has a limit
            bool timerShown = Model.timerShown; float timerValue = Model.timerValue;
            if (Model.mode == HudMode.Challenge && rt.HasRaceHud)
            {
                var rh = rt.RaceHud;
                timerShown = true; timerValue = rh.clockCountsUp != 0 ? rh.clock : Mathf.Max(0f, rh.clockLimit - rh.clock);
            }
            var f = new OriginalFreeRideHud.Frame
            {
                dt = dt, allowed = allowed, page = page,
                viewPosition = cam ? cam.position : Vector3.zero, viewForward = cam ? cam.forward : Vector3.forward,
                compass = rt.Compass, hasCompass = rt.HasCompass,
                discoveryFound = Model.discoveryFound, discoveryTotal = Model.discoveryTotal, discoverySerial = Model.discoverySerial,
                timerShown = timerShown, timerValue = timerValue,
                valueValid = Model.mode == HudMode.Challenge && Model.challengeValueValid, value = Model.challengeValue,
                metric = ReflexSettings.Metric,
            };
            originalFreeRide.Tick(f);
        }

        // 0 hidden, 1 supplemental gauge, 2 full modern race HUD. `covered`: the MODERN HUD lays out the race that runs.
        internal static int Presentation(bool modern, bool classicGauge, bool covered, bool unobstructed)
            => !unobstructed ? 0 : modern && covered ? 2 : !modern && classicGauge ? 1 : 0;

        // ------------------------------------------------------------------------------------------------ the game's live HUD layers
        readonly HashSet<string> hudLayers = new HashSet<string>(System.StringComparer.Ordinal);
        readonly List<CanvasGroup> hidden = new List<CanvasGroup>();
        Transform liveRoot;

        bool HudPageShown()
        {
            var f = live.Last; if (f == null) return false;
            bool any = false;
            hudLayers.Clear();
            for (int i = 0; i < f.layers.Count; i++)
            {
                var l = f.layers[i];
                if ((l.state & 0x10) == 0 || l.page == null || !l.page.EndsWith("Single Player Page", System.StringComparison.Ordinal) || l.name == "PostEvent_ActivityDashboard") continue;
                hudLayers.Add(l.name); any = true;
            }
            return any;
        }

        void HideLiveHud(bool hide)
        {
            LiveHudHidden = hide;
            if (!liveRoot && live)
            {
                foreach (var c in live.GetComponentsInChildren<Canvas>(true))
                    if (c.name.StartsWith("Original UI (live)", System.StringComparison.Ordinal)) { liveRoot = c.transform.childCount > 0 ? c.transform.GetChild(0) : null; break; }
            }
            if (!liveRoot) return;
            for (int i = 0; i < liveRoot.childCount; i++)
            {
                var t = liveRoot.GetChild(i);
                bool h = hide && hudLayers.Contains(t.name);
                var g = t.GetComponent<CanvasGroup>();
                if (h && !g) { g = t.gameObject.AddComponent<CanvasGroup>(); g.interactable = false; g.blocksRaycasts = false; hidden.Add(g); }
                if (g && hidden.Contains(g)) { float a = h ? 0f : 1f; if (g.alpha != a) g.alpha = a; }
            }
        }

        void OnDisable()
        {
            CoversMode = true;
            if (rt && rt.originalHud) rt.originalHud.SetLegacySpeedometerHidden(false);
            if (LiveHudHidden) HideLiveHud(false);
            if (view != null) view.Visible = false;
            if (view2 != null) view2.Visible = false;
            originalFreeRide?.Hide();
        }

        void OnDestroy() { CoversMode = true; originalFreeRide?.Dispose(); }
    }
}
