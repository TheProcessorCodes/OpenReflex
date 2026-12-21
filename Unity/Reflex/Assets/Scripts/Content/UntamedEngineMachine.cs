// The state machine an imported MX vs ATV Untamed engine set plays by (OriginalWorld/UntamedEngineAudio feeds it; tests/untamed_engine_sounds
// rides it outside Unity). Untamed's own engine (the forerunner of Reflex's emitter) holds one sustain recording for as long as the gas is
// held and cuts to the limiter the frame the bike leaves the ground; with Reflex's short gears and long flights that is a steady hum. So
// the set's recordings are played by the rules of MX vs ATV Alive's engine instead (its EngineActions lists, OriginalWorld/AliveEngineAudio):
//   on the gas     full throttle (> 0.85): the gear's accel recording ("gear<N>fast"); when it ends, the next one if the bike has shifted up
//                  meanwhile, else a sustain recording; a later upshift plays that gear's accel recording. 0.5 .. 0.85: the "slow" accel
//                  recordings and the second sustain set. Below 0.5: the half-throttle pair. A throttle band counts once held 0.1 s.
//   off the gas    the high or the low decel recording, then the idle
//   in the air     (the rear wheel, off the ground for 0.1 s: a shorter hop changes nothing) the panic start (a short rev out), then the
//                  limiter loop while the gas is held, so the limiter comes in 0.25 to 0.35 s after the take-off; off the gas the decel.
//                  Landing on the gas: the gear's accel recording again
//   whoops         from the second short hop (under 0.4 s in the air, at most 66 ft/s): the landing recording on every touch-down, as Alive
//   the clutch     pulled with the gas on: the panic start and the limiter loop
// Every recording is restarted by End (its last 80 ms: the player crossfades), so the loops have no seam. The host owns the start line
// (Line, Rev), the wreck (None) and the drowned engine (Choke): no rule runs in those.
// Pure C# (System only).
using System;

namespace Reflex.Port.Content
{
    public sealed class UntamedEngineMachine
    {
        public enum Kind { None, Idle, Line, Rev, Accel, Sustain, HalfAccel, HalfSustain, Decel, AirStart, AirLoop, Landing, Choke }
        public struct Tele { public float throttle, speed; public int gear; public bool rearAirborne, airborne, clutch; }

        /// Alive's numbers: a state's first 0.05 s decide nothing, a throttle band counts after 0.1 s, the bands, the whoops.
        public const float Settle = 0.05f, Held = 0.1f, Full = 0.85f, Half = 0.5f, WhoopMaxAir = 0.4f, WhoopGround = 1.5f, WhoopSpeed = 66f;
        /// A sustain recording gives way to the new gear's accel recording this long after it started at the earliest.
        public const float ShiftSettle = 0.25f;
        /// The rear wheel must be off the ground this long before a pulling recording gives way to the panic start (Alive: a state's 0.05 s).
        public const float AirDelay = 0.1f;

        public Kind State { get; private set; } = Kind.None;
        /// The recording state that plays ("gear2fast"), "" none.
        public string Recording { get; private set; } = "";
        public float StateTime { get; private set; }
        public int Whoops { get; private set; }
        /// Whether the playing recording follows the engine's revs in pitch (the pulling recordings; not the idle, revs, decels and the air).
        public bool Pitched => State == Kind.Accel || State == Kind.Sustain || State == Kind.HalfAccel || State == Kind.HalfSustain;
        /// Play this recording state now (also the one that plays: again, crossfaded).
        public Action<string> Play;
        /// Stop the engine's sound.
        public Action Silence;
        /// A rev at the start line played to its end.
        public Action RevEnded;
        /// Whether the set has a recording state (a set without one: the nearest it has).
        public Func<string, bool> Has;

        Tele t; bool power; int gearAt;
        int family, lastFamily = -1; float familyTime;
        float airTime, groundTime, rearUp; bool wasAirborne;

        bool Host => State == Kind.None || State == Kind.Line || State == Kind.Rev || State == Kind.Choke;

        // ------------------------------------------------------------------------------------------------ the host's states
        public void GoIdle() => Enter(Kind.Idle, "idle");
        public void GoLine() => Enter(Kind.Line, "idle");
        public void GoRev() => Enter(Kind.Rev, "rev");
        public void GoChoke() => Enter(Kind.Choke, "choke");
        public void GoNone() { State = Kind.None; Recording = ""; StateTime = 0f; Silence?.Invoke(); }

        void Enter(Kind k, string recording)
        {
            State = k; StateTime = 0f; gearAt = Gear;
            Recording = Pick(recording);
            if (Recording.Length > 0) Play?.Invoke(Recording); else Silence?.Invoke();
        }

        // a recording the set lacks: the nearest one it has ("" none)
        string Pick(string r)
        {
            if (Has == null || Has(r)) return r;
            string alt = r == "sustain1" ? "sustain0" : r == "lowdecel" ? "decel" : r == "enterpanic" ? "enterair" : r == "accel_half" ? "sustain_half"
                       : r == "sustain_half" ? "sustain1" : r.StartsWith("gear", StringComparison.Ordinal) && r.EndsWith("slow", StringComparison.Ordinal) ? r.Substring(0, 5) + "fast"
                       : r.StartsWith("gear", StringComparison.Ordinal) ? "sustain0" : "";
            return alt.Length > 0 && Has(alt) ? alt : alt == "sustain1" && Has("sustain0") ? "sustain0" : "";
        }

        int Gear => t.gear < 1 ? 1 : t.gear > 5 ? 5 : t.gear;
        void Accel(bool pwr) { power = pwr; Enter(Kind.Accel, "gear" + Gear + (pwr ? "fast" : "slow")); }
        void Sustain(bool pwr) { power = pwr; Enter(Kind.Sustain, pwr ? "sustain0" : "sustain1"); }
        void Decel(bool high) => Enter(Kind.Decel, high ? "decel" : "lowdecel");
        void AirStart() => Enter(Kind.AirStart, "enterpanic");
        bool InWhoops => Whoops >= 2 && t.speed <= WhoopSpeed;
        bool HeldIn(int f, float seconds = Held) => family == f && familyTime >= seconds - 1e-4f;

        // back on the ground (or the clutch let go) with the gas on
        void OnGas()
        {
            if (family == 3) Accel(true);
            else if (family == 2) Sustain(false);
            else Enter(Kind.HalfAccel, "accel_half");
        }

        // ------------------------------------------------------------------------------------------------ a frame
        public void Step(in Tele tele, float dt)
        {
            if (dt < 0f) dt = 0f;
            t = tele;
            family = t.throttle > Full ? 3 : t.throttle > Half ? 2 : t.throttle > 0f ? 1 : 0;
            if (family != lastFamily) { lastFamily = family; familyTime = 0f; } else familyTime += dt;
            // numwhoops: consecutive hops shorter than 0.4 s; a longer flight or 1.5 s on the ground ends the count
            if (t.airborne) { if (!wasAirborne) airTime = 0f; airTime += dt; }
            else if (wasAirborne) { if (airTime < WhoopMaxAir) Whoops++; else Whoops = 0; groundTime = 0f; }
            else { groundTime += dt; if (groundTime > WhoopGround) Whoops = 0; }
            wasAirborne = t.airborne;
            StateTime += dt;
            if (Host || StateTime <= Settle) return;
            rearUp = t.rearAirborne ? rearUp + dt : 0f;
            bool up = t.rearAirborne || t.clutch, off = t.clutch || rearUp >= AirDelay;   // off: a pulling recording gives way
            switch (State)
            {
                case Kind.Idle: case Kind.Decel:
                    if (family == 0) break;
                    if (up) AirStart();
                    else if (family == 3) Accel(true);
                    else if (HeldIn(2)) Accel(false);
                    else if (HeldIn(1, 0.2f)) Enter(Kind.HalfAccel, "accel_half");
                    break;
                case Kind.Accel: case Kind.Sustain:
                    if (family == 0) Decel(power);
                    else if (off) AirStart();
                    else if (up) break;
                    else if (power && InWhoops) Enter(Kind.Landing, "landing");
                    else if (power && HeldIn(2)) Sustain(false);
                    else if (!power && HeldIn(3)) Accel(true);
                    else if (HeldIn(1)) Enter(Kind.HalfSustain, "sustain_half");
                    else if (State == Kind.Sustain && Gear > gearAt && StateTime > ShiftSettle) Accel(power);
                    break;
                case Kind.HalfAccel: case Kind.HalfSustain:
                    if (family == 0) Decel(false);
                    else if (off) AirStart();
                    else if (up) break;
                    else if (HeldIn(3)) Accel(true);
                    else if (HeldIn(2)) Sustain(false);
                    break;
                case Kind.AirStart: case Kind.AirLoop:
                    if (family == 0) Decel(true);
                    else if (up) break;
                    else if (InWhoops) Enter(Kind.Landing, "landing");
                    else OnGas();
                    break;
                case Kind.Landing:
                    if (family == 0) Decel(false);
                    else if (off) AirStart();
                    else if (!up && HeldIn(1)) Enter(Kind.HalfSustain, "sustain_half");
                    break;
            }
        }

        /// The playing recording reached its end (its last 80 ms, or the end itself).
        public void End()
        {
            switch (State)
            {
                case Kind.Idle: case Kind.Line: case Kind.AirLoop: case Kind.HalfSustain: case Kind.Sustain:
                    Enter(State, Recording.Length > 0 ? Base(State) : ""); break;
                case Kind.Accel: if (Gear > gearAt) Accel(power); else Sustain(power); break;
                case Kind.HalfAccel: Enter(Kind.HalfSustain, "sustain_half"); break;
                case Kind.Decel: Enter(Kind.Idle, "idle"); break;
                case Kind.AirStart: if (family > 0) Enter(Kind.AirLoop, "panicloop"); else Decel(true); break;
                case Kind.Landing:
                    if (family == 3) Sustain(true); else if (family == 2) Sustain(false); else if (family == 1) Enter(Kind.HalfSustain, "sustain_half"); else Decel(false);
                    break;
                case Kind.Rev: RevEnded?.Invoke(); break;
                case Kind.Choke: GoNone(); break;
            }
        }

        string Base(Kind k) => k == Kind.AirLoop ? "panicloop" : k == Kind.HalfSustain ? "sustain_half" : k == Kind.Sustain ? (power ? "sustain0" : "sustain1") : "idle";
    }
}
