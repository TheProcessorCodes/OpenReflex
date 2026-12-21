// WAYPOINT PRACTICE (waypoint-practice): the finish menu of a practice run on a waypoint track.
//
// RxPractice dispatches the finished run (one RxLap, run = true) and opens this page at once. The
// world pauses under it (the race does not go on to WindDown / Post, so no results page and no podium), and the page waits for the rider:
//   RESTART (focused)  the run starts again in place (OriginalWorldRuntime.RestartWaypointRun(manual: true): no loading, no countdown, a fresh
//                      track, the session's spawn marker wiped)
//   EXIT TO MENU       back to the front end (OriginalPauseMenu.QuitToFrontEnd)
// It shows the run's time, whether it counted (the first failing rule), the session's best clean run, the gates and resets. What was held when the page appeared (the throttle, A) does not choose; nothing is chosen by itself.
using System;
using System.Collections.Generic;
using Reflex.Port.Practice;
using Reflex.Port.OriginalWorld;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    [DisallowMultipleComponent]
    public sealed class OwnWaypointFinish : MonoBehaviour
    {
        OriginalWorldRuntime runtime;
        GameObject host; VisualElement root, layer, card, stats;
        Label eyebrow, titleText, timeText, leadText;
        readonly VisualElement[] button = new VisualElement[2];
        bool built, failed, open, armed, committed, pausedBefore, cursorLease;
        int focus, openedFrame = -1;
        RxLap lap;
        OuMenuInput input;

        /// The page is up (the world is paused and takes no input).
        public bool Active => open;
        /// The run the page shows (tests).
        public RxLap Shown => lap;
        /// 0 RESTART, 1 EXIT TO MENU.
        public int FocusedButton => focus;

        /// RxPractice: a waypoint practice run finished (dispatched, its post queued).
        public static void Show(OriginalWorldRuntime rt, RxLap lap, RxWaypointRun.Result run)
        {
            if (!rt || lap == null || !rt.Running) return;
            var p = rt.waypointFinish ? rt.waypointFinish : rt.GetComponent<OwnWaypointFinish>() ?? rt.gameObject.AddComponent<OwnWaypointFinish>();
            rt.waypointFinish = p; p.runtime = rt;
            p.Open(lap, run);
        }

        // ------------------------------------------------------------------------------------------------------ input
        static bool AcceptDown()
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.enterKey.isPressed || kb.numpadEnterKey.isPressed || kb.spaceKey.isPressed)) return true;
            if (Mouse.current?.leftButton.isPressed == true) return true;
            foreach (var pad in Gamepad.all) if (pad.buttonSouth.isPressed) return true;
            return false;
        }
        static bool AcceptPressed()
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) return true;
            foreach (var pad in Gamepad.all) if (pad.buttonSouth.wasPressedThisFrame) return true;
            return false;
        }
        int MoveStep()
        {
            input ??= new OuMenuInput();
            var st = input.Step();
            int d = st.x != 0 ? st.x : -st.y;
            var kb = Keyboard.current;
            if (kb != null) { if (kb.aKey.wasPressedThisFrame) d--; if (kb.dKey.wasPressedThisFrame) d++; }
            return Mathf.Clamp(d, -1, 1);
        }

        void Update()
        {
            if (!open) return;
            if (!runtime || !runtime.Running) { Close(); return; }
            if (!runtime.paused) runtime.paused = true;   // (held while the page is up: the race must not run on into WindDown / Post)
            if (Time.frameCount <= openedFrame) return;
            if (!armed) { if (!AcceptDown()) armed = true; return; }   // what was held at the finish does not choose
            if (committed) return;
            int move = MoveStep();
            if (move != 0) SetFocus(Mathf.Clamp(focus + (move < 0 ? -1 : 1), 0, 1));
            if (AcceptPressed()) Choose(focus);
        }

        void Open(RxLap shown, RxWaypointRun.Result run)
        {
            Build();
            if (!built) return;
            if (!open) pausedBefore = runtime.paused;
            lap = shown; open = true; armed = false; committed = false; openedFrame = Time.frameCount;
            runtime.paused = true; runtime.ClearMenuInput();
            OuMenuInput.HoldUntilReleased();
            Populate(run);
            root.style.display = DisplayStyle.Flex;
            OuMotion.Sync(root);
            layer.RemoveFromClassList("ou-in"); OuMotion.Fade(layer);
            OriginalHud.UiSound(runtime, "play", "PopupShow");
            SetFocus(0);
            if (!cursorLease) { cursorLease = true; Reflex.Port.Platform.ReflexCursor.Want(this, true); }
            Debug.Log("[Practice] waypoint run finish menu: " + RxPractice.LapText(lap.ms) + " " + (lap.invalid ?? "clean"));
        }

        /// The page goes (RESTART, EXIT, the world gone); the world's pause is what it was before the page.
        public void Close()
        {
            if (!open) return;
            open = false; armed = false; committed = false;
            input?.Dispose(); input = null;
            if (root != null) root.style.display = DisplayStyle.None;
            if (runtime) { runtime.ClearMenuInput(); runtime.paused = pausedBefore; }
            if (cursorLease) { cursorLease = false; Reflex.Port.Platform.ReflexCursor.Want(this, false); }
        }

        void SetFocus(int index)
        {
            focus = index;
            if (button[index] != null && button[index].panel != null && button[index].focusController?.focusedElement != button[index]) button[index].Focus();
        }

        void Choose(int index)
        {
            if (!open || !armed || committed || Time.frameCount <= openedFrame) return;
            committed = true;
            OriginalHud.UiSound(runtime, "play", "Accept");
            var rt = runtime;
            if (index == 0)
            {
                Debug.Log("[Practice] finish menu: RESTART");
                Close();
                if (!rt.RestartWaypointRun(true)) rt.RestartEvent();
            }
            else
            {
                Debug.Log("[Practice] finish menu: EXIT TO MENU");
                Close();
                OriginalPauseMenu.QuitToFrontEnd();
            }
        }

        // ------------------------------------------------------------------------------------------------------ the page
        void Build()
        {
            if (built || failed) return;
            try
            {
                OuUi.EnsureEventSystem();
                host = new GameObject("Open Reflex Waypoint Finish"); host.transform.SetParent(transform, false);
                root = OuUi.CreateDocument(host, 72); OuTheme.Apply(root);
                root.style.display = DisplayStyle.None;
                layer = OuUi.Div("mxa-layer ou-dialog-layer", root);
                card = OuWidgets.Dialog(layer);
                eyebrow = OuUi.Text("PRACTICE  ·  WAYPOINT RUN", "ou-eyebrow2 ou-label", card); eyebrow.enableRichText = false;
                titleText = OuUi.Text("", "ou-dialog-title ou-display", card); titleText.enableRichText = false;
                timeText = OuUi.Text("", "ou-stat-value ou-display", card); timeText.enableRichText = false; timeText.style.marginBottom = 12; timeText.style.fontSize = 56;
                leadText = OuUi.Text("", "ou-dialog-lead", card); leadText.enableRichText = false;
                stats = OuUi.Div("", card);
                var row = OuUi.Div("ou-button-row", card);
                string[] labels = { "RESTART", "EXIT TO MENU" }, names = { "waypoint-finish-restart", "waypoint-finish-exit" };
                for (int i = 0; i < 2; i++)
                {
                    int index = i;
                    button[i] = OuUi.Button(labels[i], "mxa-main-button" + (i == 0 ? " ou-primary" : ""), () => { SetFocus(index); Choose(index); }, row); button[i].name = names[i];
                    button[i].RegisterCallback<FocusInEvent>(_ => focus = index);
                }
                OuWidgets.LinkRow(button);
                built = true;
            }
            catch (Exception e) { failed = true; Debug.LogWarning("[Practice] the waypoint finish menu was not built: " + e.Message); if (host) Destroy(host); }
        }

        void Populate(RxWaypointRun.Result run)
        {
            bool clean = lap.invalid == null;
            titleText.text = clean ? "RUN COMPLETE" : "RUN NOT COUNTED";
            timeText.text = RxPractice.LapText(lap.ms);
            string key = OriginalSpawnMarker.RideControls();
            leadText.text = (clean ? "A CLEAN RUN" : "NOT COUNTED  ·  " + lap.invalid)
                + (string.IsNullOrEmpty(key) ? "" : "\nWHILE RIDING, " + key + " RESTARTS THE RUN (WITH NO SPAWN MARKER SET)");
            stats.Clear();
            var best = RxPractice.SessionBest;
            var tiles = new List<(string, string, string)>
            {
                ("SESSION BEST", best != null ? RxPractice.LapText(best.ms) : "-:--.---", best != null && best == lap ? "good" : null),
                ("GATES", run != null && run.gateCount > 0 ? run.gates + " / " + run.gateCount : "-", null),
                ("RESETS", run != null ? run.resets.ToString() : "-", null),
            };
            OuWidgets.StatGrid(stats, tiles, 3);
        }

        void OnDisable() => Close();
        void OnDestroy() { Close(); if (host) Destroy(host); if (runtime && runtime.waypointFinish == this) runtime.waypointFinish = null; }
    }
}
