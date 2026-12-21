using System;
using System.Collections.Generic;
using Reflex.Port.Content;
using Reflex.Port.RxCore;
using UnityEngine;

namespace Reflex.Port.OriginalWorld
{
    // An imported MX vs ATV Untamed engine set's sound, beside OriginalEngineAudio (Reflex's own) and AliveEngineAudio: one emitter per rider
    // who plays an Untamed set (UntamedEngineSets), fed every game frame with the core's RxVehicleAudioRider.
    //
    // What plays is decided by UntamedEngineMachine (Content/UntamedEngineMachine.cs: the set's recordings by the rules of Alive's engine).
    // This class maps it onto OriginalAudio's host commands, as AliveEngineAudio does for an Alive set:
    //  - every emitter plays on two wrappers in turn: a new recording starts on one (the event's fade-in) while the old one fades out on
    //    the other (sub 1), so no state change is a cut. A recording's "End" sync point (ReflexAudioSet.BuildUntamedSet: 80 ms before its
    //    end) restarts it or moves on, crossfaded: the loops have no seam.
    //  - the pulling recordings (UntamedEngineMachine.Pitched) follow the engine's revs a little in pitch (the events' PITCH parameter:
    //    UntamedEngineSet.PitchLow .. PitchHigh over the idle .. limiter range, by EnginePackRpm's audio rpm): Untamed's sustain and
    //    upper-gear recordings hold one note, and Reflex's gears are short.
    //  - the start line (cues and the core's StartLine / Rev serial: each rev one REV recording, the idle between them), the wreck (silent:
    //    Untamed has no wreck recording), the drowned engine (CHOKE, then silent), the event volume (sub 2: the AI field trim for computer
    //    riders), the 3D position every frame (sub 5), the underwater occlusion (0.6): as AliveEngineAudio.
    public sealed class UntamedEngineAudio
    {
        const float UnderwaterOcclusion = 0.6f;
        const float TailSeconds = 1f;                                   // a stopped event's wrapper keeps its 3D position while it fades

        sealed class Emitter
        {
            public uint vehicle; public int slot; public UntamedEngineSet set; public UntamedEngineMachine machine;
            public readonly RxVehicleAudioRider rider = new RxVehicleAudioRider();
            public readonly EnginePackRpm rpm = new EnginePackRpm();
            public uint wrapperA, wrapperB, wrapper, serial; public string path = ""; public bool playing;
            public uint other; public float otherTail;
            public float trimA = -1f, trimB = -1f, pitch = -1f, audioRpm;
            public Vector3 position;
            public bool startLine, coreStartLine, finishReported; public uint coreSerial;
            public bool seen;
        }

        readonly OriginalAudio audio;
        readonly Dictionary<uint, Emitter> emitters = new Dictionary<uint, Emitter>();
        readonly Dictionary<uint, Emitter> byWrapper = new Dictionary<uint, Emitter>();
        readonly List<uint> gone = new List<uint>();
        readonly Stack<uint> freePairs = new Stack<uint>();
        uint nextWrapper, nextSerial, lastCue; bool cueInit;
        float fieldTrim = 1f;
        /// A bike's rev played to its end on an emitter the core's start line drives: the sound slot (as AliveEngineAudio.ReportFinished).
        public Action<int> ReportFinished;
        public int EmitterCount => emitters.Count;

        public UntamedEngineAudio(OriginalAudio audio)
        {
            this.audio = audio;
            nextWrapper = OriginalAudio.HostWrapperBase + 0xC00;
            if (audio) { audio.HostFinished += OnFinished; audio.HostSync += OnSync; }
        }

        public void Dispose()
        {
            if (audio)
            {
                audio.HostFinished -= OnFinished; audio.HostSync -= OnSync;
                foreach (var e in emitters.Values) { audio.Host(12, e.wrapperA, 0, "", null, 0f, Vector3.zero, false); audio.Host(12, e.wrapperB, 0, "", null, 0f, Vector3.zero, false); }
            }
            emitters.Clear(); byWrapper.Clear();
        }

        /// The state of a rider's emitter (diagnostics): its name, "" without an emitter.
        public string StateOf(int slot) { foreach (var e in emitters.Values) if (e.slot == slot) return e.machine.State.ToString(); return ""; }
        /// The event a rider's emitter plays (diagnostics), "" none.
        public string EventOf(int slot) { foreach (var e in emitters.Values) if (e.slot == slot) return e.playing ? e.path : ""; return ""; }
        /// The PITCH parameter last posted for a rider's emitter (diagnostics), -1 none.
        public float PitchOf(int slot) { foreach (var e in emitters.Values) if (e.slot == slot) return e.pitch; return -1f; }

        void OnFinished(uint wrapper, uint serial)
        {
            if (!byWrapper.TryGetValue(wrapper, out var e)) return;
            if (e.wrapper == wrapper && e.serial == serial) { e.playing = false; e.machine.End(); }   // (no End marker passed: a very short recording)
            else if (e.other == wrapper) e.otherTail = 0f;
        }

        void OnSync(uint wrapper, uint serial, string name)
        {
            if (name == UntamedEngineSet.EndMarker && byWrapper.TryGetValue(wrapper, out var e) && e.wrapper == wrapper && e.serial == serial && e.playing) e.machine.End();
        }

        /// One game frame (a collected core result). `setOf`: the rider's Untamed set, null when another emitter plays the rider. A set
        /// whose sounds the player has not loaded (yet) has no emitter: Reflex's own engine plays meanwhile.
        public void Frame(RxVehicleAudioState state, float dt, Func<RxVehicleAudioRider, UntamedEngineSet> setOf, float fieldTrim)
        {
            if (!audio || state == null) return;
            this.fieldTrim = fieldTrim;
            ApplyCues(state);
            foreach (var e in emitters.Values) e.seen = false;
            for (int i = 0; i < state.riderCount; i++)
            {
                var r = state.riders[i];
                if ((r.flags & RxVehicleAudioRider.Valid) == 0) continue;
                var set = setOf != null ? setOf(r) : null;
                if (set == null || !audio.SetLoaded(set.id)) continue;
                if (emitters.TryGetValue(r.vehicle, out var e) && e.set != set) { Remove(e); e = null; }
                if (e == null) e = Register(r, set);
                e.seen = true;
                e.rider.CopyFrom(r);
                e.position = new Vector3(r.px, r.py, r.pz);
                FollowCore(e, r);
                Update(e, dt);
            }
            gone.Clear();
            foreach (var kv in emitters) if (!kv.Value.seen) gone.Add(kv.Key);
            foreach (var k in gone) Remove(emitters[k]);
        }

        Emitter Register(RxVehicleAudioRider r, UntamedEngineSet set)
        {
            var e = new Emitter { vehicle = r.vehicle, slot = r.slot, set = set, machine = new UntamedEngineMachine() };
            if (freePairs.Count > 0) e.wrapperA = freePairs.Pop(); else { e.wrapperA = nextWrapper; nextWrapper += 2; }
            e.wrapperB = e.wrapperA + 1;
            e.wrapper = e.wrapperB;                                    // the first play goes to A
            e.rider.CopyFrom(r);
            e.position = new Vector3(r.px, r.py, r.pz);
            emitters[r.vehicle] = e; byWrapper[e.wrapperA] = e; byWrapper[e.wrapperB] = e;
            var em = e;
            e.machine.Has = s => set.states.ContainsKey(s);
            e.machine.Play = s => Play(em, s);
            e.machine.Silence = () => Stop(em);
            e.machine.RevEnded = () => RevEnded(em);
            e.machine.GoIdle();
            return e;
        }

        void Remove(Emitter e)
        {
            if (e.playing) audio.Host(12, e.wrapper, e.serial, "", null, 0f, Vector3.zero, false);
            if (e.otherTail > 0f) audio.Host(12, e.other, 0, "", null, 0f, Vector3.zero, false);
            e.playing = false; e.otherTail = 0f;
            emitters.Remove(e.vehicle); byWrapper.Remove(e.wrapperA); byWrapper.Remove(e.wrapperB);
            freePairs.Push(e.wrapperA);
        }

        bool LocalHuman(Emitter e) => (e.rider.flags & RxVehicleAudioRider.LocalHuman) != 0;

        // ------------------------------------------------------------------------------------------------ the wrappers
        void Stop(Emitter e)
        {
            if (e.playing)
            {
                audio.Host(1, e.wrapper, e.serial, e.path, null, 0f, Vector3.zero, false);
                e.other = e.wrapper; e.otherTail = TailSeconds;
            }
            e.playing = false; e.path = "";
            e.serial = ++nextSerial;                                   // the old event's late marker / end no longer match
        }

        // a recording state (also the one that plays): the old event fades out, the new one fades in on the other wrapper
        void Play(Emitter e, string state)
        {
            Stop(e);
            string path = e.set.EventOf(state);
            if (path.Length == 0) return;
            e.wrapper = e.wrapper == e.wrapperA ? e.wrapperB : e.wrapperA;
            if (e.other == e.wrapper) e.otherTail = 0f;
            e.path = path; e.playing = true;
            audio.Host(0, e.wrapper, e.serial, e.path, null, 0f, e.position, true);
            if (e.wrapper == e.wrapperA) e.trimA = -1f; else e.trimB = -1f;
            e.pitch = -1f;
            PostPitch(e); PostVolume(e);
        }

        void PostVolume(Emitter e)
        {
            if (!e.playing) return;
            float v = LocalHuman(e) ? 1f : fieldTrim;
            float posted = e.wrapper == e.wrapperA ? e.trimA : e.trimB;
            if (Mathf.Abs(posted - v) < 0.004f) return;
            if (e.wrapper == e.wrapperA) e.trimA = v; else e.trimB = v;
            audio.Host(2, e.wrapper, e.serial, e.path, null, v, Vector3.zero, false);
        }

        // the PITCH parameter: the audio rpm's place in the idle .. limiter range for a pulling recording, else the value that leaves the
        // recording at its own pitch
        void PostPitch(Emitter e)
        {
            if (!e.playing) return;
            var r = e.rider;
            float p = UntamedEngineSet.PitchNeutral;
            if (e.machine.Pitched && r.maxRpm > r.idleRpm) p = Mathf.Clamp01((e.audioRpm - r.idleRpm) / (r.maxRpm - r.idleRpm));
            if (Mathf.Abs(p - e.pitch) < 0.004f) return;
            e.pitch = p;
            audio.Host(4, e.wrapper, e.serial, e.path, UntamedEngineSet.PitchParam, p, Vector3.zero, false);
        }

        // ------------------------------------------------------------------------------------------------ the start line (as AliveEngineAudio)
        void ApplyCues(RxVehicleAudioState st)
        {
            if (!cueInit) { cueInit = true; lastCue = 0; }
            if (st.cueSerial < lastCue) lastCue = 0;    // a new session
            if (st.cueSerial == lastCue) return;
            for (uint n = lastCue + 1; n <= st.cueSerial; n++)
            {
                RxVehicleAudioCue cue = null;
                foreach (var c in st.cues) if (c.serial == n) { cue = c; break; }
                if (cue == null) continue;
                switch (cue.kind)
                {
                    case RxVehicleAudioState.CueStartLineEnable:
                        foreach (var e in emitters.Values) { e.startLine = true; if (!e.coreStartLine) e.machine.GoLine(); }
                        break;
                    case RxVehicleAudioState.CueStartLineDisable:
                        foreach (var e in emitters.Values) e.startLine = false;
                        break;
                    case RxVehicleAudioState.CuePreExited:
                        foreach (var e in emitters.Values) { e.startLine = false; e.machine.GoIdle(); }
                        break;
                }
            }
            lastCue = st.cueSerial;
        }

        // the core's start line: a new serial enters the line's idle or plays a rev (again)
        void FollowCore(Emitter e, RxVehicleAudioRider r)
        {
            e.coreStartLine = (r.flags & RxVehicleAudioRider.StartLine) != 0;
            if (!e.coreStartLine || r.startLineSerial == e.coreSerial) return;
            e.coreSerial = r.startLineSerial;
            if (r.startLineState == 4) { e.startLine = true; e.machine.GoLine(); }
            else if (r.startLineState == 2) { e.finishReported = false; e.machine.GoRev(); }
        }

        void RevEnded(Emitter e)
        {
            if (e.coreStartLine) { if (!e.finishReported) { e.finishReported = true; if (e.rider.audioSlot >= 0) ReportFinished?.Invoke(e.rider.audioSlot); } }
            else if (e.startLine) e.machine.GoLine(); else e.machine.GoIdle();
        }

        // ------------------------------------------------------------------------------------------------ per frame
        void Update(Emitter e, float dt)
        {
            var r = e.rider; var m = e.machine;
            var s = m.State;
            bool line = s == UntamedEngineMachine.Kind.Line || s == UntamedEngineMachine.Kind.Rev;
            if (line) { if (!e.startLine) m.GoIdle(); }
            else if (r.wrecked) { if (s != UntamedEngineMachine.Kind.None) m.GoNone(); }
            else if (r.underwater && r.drowned) { if (s != UntamedEngineMachine.Kind.Choke && s != UntamedEngineMachine.Kind.None) m.GoChoke(); }
            else if (s == UntamedEngineMachine.Kind.None || s == UntamedEngineMachine.Kind.Choke) m.GoIdle();
            e.rpm.Step(r.rpm, r.idleRpm, r.maxRpm, r.throttle, r.gear, r.airborne, dt, out e.audioRpm, out _);
            var t = new UntamedEngineMachine.Tele
            {
                throttle = r.throttle, speed = r.speed, gear = r.gear, airborne = r.airborne, clutch = r.clutch,
                // the rear wheels: a bike's contact group 0 (group 1 is the front), an ATV's rear left / right (as AliveEngineAudio)
                rearAirborne = r.vehicleClass == RxVehicleAudioRider.ClassMx ? r.wheelAir[0] : r.wheelAir[0] && r.wheelAir[1],
            };
            m.Step(in t, dt);
            if (e.playing) audio.Host(5, e.wrapper, e.serial, e.path, null, 0f, e.position, true);
            if (e.otherTail > 0f) { e.otherTail -= dt; audio.Host(5, e.other, 0, "", null, 0f, e.position, true); }
            if (e.playing) audio.Host(10, e.wrapper, e.serial, e.path, null, r.underwater ? UnderwaterOcclusion : 0f, Vector3.zero, false);
            PostPitch(e); PostVolume(e);
        }
    }
}
