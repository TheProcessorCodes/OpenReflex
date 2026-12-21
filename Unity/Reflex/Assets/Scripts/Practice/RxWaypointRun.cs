// RxWaypointRun: a WAYPOINT RACE's run, timed. A waypoint race is point to point (or a loop)
// through gates in order, so what counts is the whole run, from the start to the finish gate (the local driver's race clock D+0x134, which
// stops at its finish: ReflexDriverResult.race_time), not a lap. The core's lap log never follows a waypoint driver (practice_session.inc
// lap_log_driver), so the run is watched here, from the completed game frames (RxPractice.OnFrame feeds Frame), and becomes one RxLap with
// run = true.
//   start     the race going InProgress (state 2) after this world saw it before the start (a run joined after its start is NOT FROM THE START)
//   during    every rider reset counted (the reset key, a crash, WAYPOINT OFF TRACK, the reset loop: the core's reset timer), the off-track rule's penalty (the largest seen), seconds off the track, the wrong-way
//             sign, the PHYSICS STUDIO / map scale / any-vehicle bits (OR over the run), the gates passed (the HUD's gate_index + 1, the most seen)
//   finish    the local driver's finished flag with its race clock: the result, once; a race that leaves InProgress without it ends the run
//   restart   the race back before InProgress drops the run. (waypoint-practice) The in-place restart (rx_session_restart_activity) is back
//             InProgress within 2 frames, which a collect of several frames may not show: Restarted() arms a watch, and the first frame whose
//             local race clock went back (InProgress or later, not finished) is the new run, from the start; frames still of the old run before
//             the restart applies count as the old run's (a finish in them is a real finish)
//   practice  (waypoint-practice) the SPAWN MARKER (MarkerUsed) in the run voids it (MARKER); a VEHICLE TUNING change in the run (TuningUsed)
//             voids it (TUNING; tuned before the start or after the finish, the next run counts)
// The rules of a counted run (Invalid): from the start, no TRACK RESET, no cut penalty, every
// gate passed (the game itself refuses a finish without them: this is a second check, one gate short allowed for the finish gate's own
// count), the track's default map scale, one of the event's own vehicles, at least MinRunMs. Resets, time off the track and the wrong-way sign
// do not void a run, whatever reset it was (the owner, 2026-12-02: the line between the gates is free and a crash costs its own time; a
// lap course's flying-lap rules don't apply; a waypoint driver has no off-track penalty rule, so a reset is never a CUT).
// Engine-free.
using System;

namespace Reflex.Port.Practice
{
    public sealed class RxWaypointRun
    {
        /// The shortest run that counts (ms).
        public const int MinRunMs = 5000;
        /// A run first seen InProgress counts as from the start when the rider's race clock is under this (s) then.
        public const float StartWindow = 1f;
        /// The mods bits (as rx_lap_record.mods): PHYSICS STUDIO config / restored, map scale off the default, a vehicle the event never had.
        public const uint ModPhysConfig = 1, ModPhysRestored = 2, ModPhysTaint = 4, ModMapScale = 16, ModAnyVehicle = 32, ModCrashes = 64;
        /// The reasons a run is not counted.
        public const string NotFromStart = "NOT FROM THE START", TrackReset = "TRACK RESET", Cut = "CUT", GatesMissed = "GATES MISSED",
                            MapScale = "MAP SCALE", AnyVehicle = "ANY VEHICLE", Crashes = "CRASH VALUES CHANGED", TooShort = "TOO SHORT", Marker = "MARKER", Tuning = "TUNING";
        /// The local race clock this much (s) below the last frame's, InProgress or later: the run was restarted in place.
        public const float ClockBack = 0.5f;

        /// One completed game frame, as the run reads it.
        public struct Frame
        {
            public bool raceValid; public int raceState; public float resetTimer, dt;
            public bool hud, onTrack, wrongWay; public float penalty;
            public bool gates; public int gateIndex, gateCount;
            public bool local, localFinished; public float localRaceTime;
            public uint mods;
        }

        /// A finished run: its race clock at the finish (s) and what the run had.
        public sealed class Result
        {
            public float time; public bool fromStart, trackReset, wrongWay, marker, tuning; public uint resets, mods; public float penalty, offTrack; public int gates, gateCount;
            public int Ms => (int)Math.Round(time * 1000.0);
        }

        public bool Running { get; private set; }
        /// The run ended (finished or not) and nothing more is watched until a restart.
        public bool Done { get; private set; }
        bool sawPreStart, fromStart, resetting, trackReset, wrongWay, marker, tuning;
        float lastClock = -1f; bool restartArmed;
        uint resets, mods; float penalty, offTrack; int gates, gateCount;

        /// A new world: nothing seen yet.
        public void Reset() { Running = Done = sawPreStart = restartArmed = false; lastClock = -1f; Clear(); }
        /// (waypoint-practice) The run was restarted in place (OriginalWorldRuntime.RestartWaypointRun): the next frame from the start is a new run.
        public void Restarted() => restartArmed = true;
        void Clear() { fromStart = resetting = trackReset = wrongWay = marker = tuning = false; resets = mods = 0; penalty = offTrack = 0f; gates = gateCount = 0; }

        /// RESET TRACK during the run (ReflexTrackReset: the ruts and tyre tracks gone under it): the run is not counted.
        public void TrackResetUsed() { if (Running) trackReset = true; }
        /// (waypoint-practice) The rider rode back to the SPAWN MARKER during the run: it is not counted.
        public void MarkerUsed() { if (Running) marker = true; }
        /// (waypoint-practice) VEHICLE TUNING changed during the run (the pause page): it was ridden with two setups, so it is not counted.
        public void TuningUsed() { if (Running) tuning = true; }

        /// A completed frame; the finished run once (null otherwise).
        public Result Step(in Frame f)
        {
            if (!f.raceValid) return null;
            if (restartArmed && f.raceState < 2) restartArmed = false;   // (seen going back: the rule below drops the run)
            if (restartArmed && f.local && !f.localFinished && f.localRaceTime >= 0f && (lastClock < 0f || f.localRaceTime + ClockBack < lastClock || f.localRaceTime < StartWindow))
            {   // (waypoint-practice) restarted in place between two collected frames: what was watched is dropped, the new run is from the start
                restartArmed = false; Running = Done = false; Clear(); sawPreStart = true;
            }
            if (f.local) lastClock = f.localRaceTime;
            if (f.raceState < 2)
            {   // before the start (the countdown) or back there: a restart drops what was watched
                if (Running || Done) { Running = Done = false; Clear(); }
                sawPreStart = true;
                return null;
            }
            if (Done) return null;
            if (!Running)
            {
                if (f.raceState != 2) return null;   // (a world first seen after its race: nothing to time)
                // from the start: the race was seen before InProgress, or the rider's race clock has barely begun (a start with no countdown frame)
                Running = true; Clear(); fromStart = sawPreStart || (f.local && f.localRaceTime >= 0f && f.localRaceTime < StartWindow);
            }
            // the frame's state over the run
            bool r = f.resetTimer > 0f;
            if (r && !resetting) resets++;
            resetting = r;
            if (f.hud)
            {
                if (f.penalty > penalty) penalty = f.penalty;
                if (!f.onTrack) offTrack += Math.Max(0f, f.dt);
                if (f.wrongWay) wrongWay = true;
            }
            mods |= f.mods;
            if (f.gates && f.gateCount > 0)
            {
                gateCount = Math.Max(gateCount, f.gateCount);
                gates = Math.Max(gates, Math.Min(f.gateIndex + 1, f.gateCount));
            }
            if (f.local && f.localFinished && f.localRaceTime > 0f && !float.IsNaN(f.localRaceTime) && !float.IsInfinity(f.localRaceTime))
            {
                Running = false; Done = true;
                return new Result { time = f.localRaceTime, fromStart = fromStart, trackReset = trackReset, wrongWay = wrongWay, marker = marker, tuning = tuning, resets = resets, mods = mods,
                                    penalty = penalty, offTrack = offTrack, gates = gates, gateCount = gateCount };
            }
            if (f.raceState > 2) { Running = false; Done = true; }   // (the race ended without this rider's finish)
            return null;
        }

        /// The first rule a run fails (null: counted). mapScaled / anyVehicle: the client's own word (RxMapScale.OffDefault, RxAnyVehicle.Current).
        public static string Invalid(Result r, bool mapScaled, bool anyVehicle)
        {
            if (r == null) return NotFromStart;
            if (!r.fromStart) return NotFromStart;
            if (r.marker) return Marker;
            if (r.tuning) return Tuning;
            if (r.trackReset) return TrackReset;
            if (r.penalty > 0f) return Cut;
            if (r.gateCount > 1 && r.gates < r.gateCount - 1) return GatesMissed;
            if (mapScaled || (r.mods & ModMapScale) != 0) return MapScale;
            if (anyVehicle || (r.mods & ModAnyVehicle) != 0) return AnyVehicle;
            if ((r.mods & ModCrashes) != 0) return Crashes;   // (issue 157: a PHYSICS STUDIO crash value in the event: never counted or posted, no ghost)
            if (r.Ms < MinRunMs) return TooShort;
            return null;
        }

    }
}
