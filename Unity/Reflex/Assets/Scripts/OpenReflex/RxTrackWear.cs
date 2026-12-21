// TRACK WEAR (port addition, issue #45; core/game/track_wear.h, core/api/track_wear_session.inc). Not part of the original PC game: the original
// deforms the track at one strength and every session starts on the untouched track. This is the one place a ride or a mode says otherwise:
//   EROSION        how fast the track deforms: 0 % (never) .. 500 % in steps of 10 (100: the original; rx_session_set_erosion). A RIDE's
//                  choice, never remembered: every race and Free Ride launch says it (Ride: offline the setup page's TRACK EROSION, back to
//                  100 % once the ride is launched; online the host's rules.erosion, for that session only); every
//                  other launch (PRACTICE, the career, the challenges, the test ride, the tutorials) rides the original's. The simulation
//                  takes it when its session is made (RideErosion) and gives it to AtLoad.
// and, for a RUN of sessions on one level (a championship weekend's stages):
//   CARRY          the next session starts on the track as the run's last session left it (ruts and berms; not the tyre-track decals): the
//                  deformation grid is read when a session of the run ends (rx_session_terrain_deform) and given to the next one before its
//                  event loads (rx_session_terrain_carry: the core puts it back after every level reset of that session)
//   KEEP ON RESTART  an activity restart inside a session keeps the terrain (rx_session_set_keep_terrain: rounds that restart in one world)
// Opt in: at 100 % and with no run armed nothing here touches a session. A mode arms each session of its run with Stage (main thread, before
// the launch); the simulation's worker calls AtLoad before rx_session_event_load and AtSessionEnd before the session is destroyed; End forgets
// the run.
// Everything a session does is keyed on that session, as RxChampWeekend's stages are.
using System;

namespace Reflex.Port.RxCore
{
    public static class RxTrackWear
    {
        /// EROSION's choices in percent (100: the original) and their names.
        public static readonly int[] Erosions = BuildErosions();
        static int[] BuildErosions() { var e = new int[MaxErosion / 10 + 1]; for (int i = 0; i < e.Length; i++) e[i] = i * 10; return e; }
        /// A spinner's step from `percent` (k: -1 / +1): the next choice, held at OFF and at 500 % (no wrap from one end to the other).
        public static int ErosionStep(int percent, int k)
        {
            int i = Array.IndexOf(Erosions, ErosionChoice(percent));
            return Erosions[Math.Max(0, Math.Min(Erosions.Length - 1, i + k))];
        }
        public const int DefaultErosion = 100, MaxErosion = 500;
        public static string ErosionName(int percent) => percent <= 0 ? "OFF" : percent == DefaultErosion ? "100 %  ·  NORMAL" : percent + " %";
        /// The nearest offered choice of a saved / received value.
        public static int ErosionChoice(int percent)
        {
            int best = DefaultErosion;
            foreach (int e in Erosions) if (Math.Abs(e - percent) < Math.Abs(best - percent)) best = e;
            return best;
        }

        /// TRACK PREP's choices: when the track is put back to the untouched surface between the sessions of a run.
        public const int PrepEvery = 0, PrepAfterPractice = 1, PrepNever = 2, PrepCount = 3;
        public static string PrepName(int prep) => prep == PrepNever ? "NEVER  ·  RUTS STAY ALL WEEKEND" : prep == PrepAfterPractice ? "AFTER PRACTICE ONLY" : "BEFORE EVERY STAGE";
        /// The session after `previousLabel` ("PRACTICE", "MOTO 1"; null: the run's first) starts on the track that session left.
        public static bool Carries(int prep, string previousLabel)
            => previousLabel != null && (prep == PrepNever || prep == PrepAfterPractice && !string.Equals(previousLabel, "PRACTICE", StringComparison.OrdinalIgnoreCase));

        // ---- the ride's EROSION (main thread: every launch)
        static volatile int ride = DefaultErosion;
        /// The erosion the next ride's session is made with (100: the original).
        public static int RideErosion => ride;
        /// Main thread, at a launch: the ride's erosion in percent (a race's or a Free Ride's; 100 for everything else).
        public static void Ride(int percent) => ride = Math.Max(0, Math.Min(MaxErosion, percent));

        static readonly object sync = new object();
        static bool armed, carry, keepOnRestart, again;
        static string location;
        static IntPtr worn; static int wornErosion = DefaultErosion;   // the session riding at another erosion than 100 (Zero: none)
        static float[] grid; static int samples;       // the track as the run's last session left it
        static IntPtr owned;                           // the running session of the run (Zero: none)
        static bool missing;                           // this librxcore has no TRACK WEAR

        /// A run is armed or riding.
        public static bool Active { get { lock (sync) return armed || owned != IntPtr.Zero; } }
        /// The erosion of the running session (100 when it rides the original's): a lap ridden at another strength is not a record's.
        public static int SessionErosion { get { lock (sync) return worn != IntPtr.Zero ? wornErosion : DefaultErosion; } }
        /// A carried track is held for `level` (tests, the pages' notes).
        public static bool Holds(string level) { lock (sync) return grid != null && string.Equals(level, location, StringComparison.OrdinalIgnoreCase); }
        /// This librxcore refused TRACK WEAR (an older core): the pages say so.
        public static bool Missing { get { lock (sync) return missing; } }

        /// Main thread, before a session of the run is launched at `level`: whether it starts on the track the last session of the run left
        /// (when one was read at this level), and whether its own restarts keep the terrain. A run that moves to another level forgets the
        /// carried track. (The session's erosion is the ride's: Ride.)
        public static void Stage(string level, bool carryIn, bool keepTerrainOnRestart = false)
        {
            lock (sync)
            {
                if (!string.Equals(level, location, StringComparison.OrdinalIgnoreCase)) { grid = null; samples = 0; }
                location = level; carry = carryIn; keepOnRestart = keepTerrainOnRestart;
                armed = !string.IsNullOrEmpty(level); again = false;
            }
        }

        /// The running session of the run ends without counting (a stage's RESTART): its track is not read, and the next session at the level
        /// starts as this one did.
        public static void Again() { lock (sync) if (owned != IntPtr.Zero) again = true; }

        /// The run is over (or abandoned): nothing is armed, the carried track is forgotten.
        public static void End() { lock (sync) { armed = carry = keepOnRestart = again = false; location = null; grid = null; samples = 0; owned = IntPtr.Zero; } }

        /// Worker thread, before rx_session_event_load of `level`: the session's erosion (`erosionPercent`, the RideErosion the session was made
        /// with: 100 for a session that rides the original's) and, when a run armed one for that level, its carried track and keep flag. Null
        /// when there is nothing to say, else what to log (the session rides on as the original: wear is never a reason to fail a load).
        public static string AtLoad(IntPtr session, string level, int erosionPercent = DefaultErosion)
        {
            lock (sync)
            {
                int erosion = Math.Max(0, Math.Min(MaxErosion, erosionPercent));
                bool run = armed && string.Equals(level, location, StringComparison.OrdinalIgnoreCase);
                if (run) { armed = false; owned = session; again = false; }
                if (!run && erosion == DefaultErosion) return null;
                bool carrying = run && carry, keeping = run && keepOnRestart;
                if (missing && erosion == DefaultErosion && !carrying && !keeping) return null;
                try
                {
                    string said = null;
                    if (erosion != DefaultErosion)
                    {
                        if (RxApiNative.rx_session_set_erosion(session, erosion / 100f) != 0) said = "EROSION " + erosion + " % refused: " + RxApiNative.rx_session_last_error(session);
                        else { worn = session; wornErosion = erosion; }
                    }
                    if (keeping && RxApiNative.rx_session_set_keep_terrain(session, true) != 0)
                        said = "KEEP TERRAIN refused: " + RxApiNative.rx_session_last_error(session);
                    if (carrying && grid != null && RxApiNative.rx_session_terrain_carry(session, grid, samples) != 0)
                        said = "the carried track was refused: " + RxApiNative.rx_session_last_error(session);
                    return said ?? ("TRACK WEAR: erosion " + erosion + " %" + (!run ? "" : carrying && grid != null ? ", on the track the last session left (" + samples + " x " + samples + ")" : carrying ? ", nothing to carry yet" : ", a prepared track") + (keeping ? ", restarts keep the terrain" : ""));
                }
                catch (EntryPointNotFoundException)
                {
                    missing = true; worn = IntPtr.Zero;
                    return "this librxcore has no TRACK WEAR (rx_session_set_erosion / rx_session_terrain_carry): the original erosion, a prepared track; rebuild the core";
                }
            }
        }

        /// Worker thread, before rx_session_destroy (after the mode's own end of session, which may have called Again): the track as the run's
        /// session leaves it is read for the next one. Null, or what to log.
        public static string AtSessionEnd(IntPtr session)
        {
            lock (sync)
            {
                if (session != IntPtr.Zero && session == worn) { worn = IntPtr.Zero; wornErosion = DefaultErosion; }
                if (session == IntPtr.Zero || session != owned) return null;
                owned = IntPtr.Zero;
                if (again) { again = false; armed = true; return "TRACK WEAR: the stage runs again from the track it began on"; }
                if (missing) return null;
                try
                {
                    var info = new RxTerrainInfo();
                    if (RxApiNative.rx_session_terrain(session, ref info) != 0 || info.samples < 2 || info.samples > 8192) return null;   // (no terrain was up: the held track stays)
                    int n = (int)info.samples;
                    var g = grid != null && samples == n ? grid : new float[n * n];
                    if (RxApiNative.rx_session_terrain_deform(session, g, 0, 0, n, n) != 0) return "TRACK WEAR: the track could not be read (" + RxApiNative.rx_session_last_error(session) + ")";
                    grid = g; samples = n;
                    return null;
                }
                catch (EntryPointNotFoundException) { return null; }
            }
        }
    }
}
