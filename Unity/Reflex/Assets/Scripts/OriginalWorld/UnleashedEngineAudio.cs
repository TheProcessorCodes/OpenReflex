using System;
using System.Collections.Generic;
using Reflex.Port.Content;
using UnityEngine;

namespace Reflex.Port.OriginalWorld
{
    // An imported MX vs ATV Unleashed engine set (Content/UnleashedEngineSets.cs) on one vehicle: EnginePackPlayer makes one of these instead
    // of its sound layer voices when the chosen pack stands for an Unleashed set (EnginePack.unleashed), and keeps doing what it does for every
    // pack around it (the carrier AudioSource, 3D rolloff, the system reverb, the Engine channel, the loudness match, the output limiter).
    //
    //   the machine   UnleashedEngineMachine (Unleashed's MotocrossEngineSoundEmitter) every render frame on the rider's telemetry: a tyre on
    //                 the ground (!airborne), drive enabled (false while the core holds the rider at the start line), the gas (throttle >
    //                 0.1 is Unleashed's "pressed": its gas was a button), the speed (ft/s; derived from the position when the caller has
    //                 none: online ghosts, the replay) and the clutch. A computer rider is the machine's AI (no free rev in the air, a released
    //                 gas held 0.25 s).
    //   the voices    one per recording (UnleashedEngineMixer): played from its start at its own rate (22050 Hz, resampled to the output
    //                 with 4-point Hermite), no pitch change (the game never changed one), stopped at its end unless it loops; stop fades
    //                 over StopFadeMs and a start ramps in over StartFadeMs so a cut recording does not click (DirectSound cut them dead).
    //   loudness      Level: the A-weighted rms of the set's recordings by list, weighted by how a ride uses them (RideWeights; the
    //                 on-throttle lists counted twice: power and sputter overlap), the same measure EnginePackLoudness takes of a pack,
    //                 so EnginePackPlayer puts the set at the original Reflex engine's level like any pack.
    public sealed class UnleashedEngineAudio
    {
        public const float GasPressed = 0.1f;
        /// How a ride spends its time per list (Idle, LowAccel, HighAccel, Decel, Power, Sputter, Panic, Clutch) x the overlap there.
        static readonly float[] RideWeights = { 0.12f, 0.08f, 0.2f, 0.1f, 0.7f, 0.3f, 0.04f, 0.01f };

        readonly UnleashedEngineMachine machine;
        readonly UnleashedEngineMixer mixer;
        Vector3 lastPos; bool havePos; float derivedSpeed;
        public UnleashedEngineMachine Machine => machine;
        public UnleashedEngineMixer Mixer => mixer;

        public UnleashedEngineAudio(UnleashedEngineSet set, Dictionary<string, EngineWav.Data> data, int outputRate, uint seed)
        {
            var voices = new List<(float[] data, int rate, bool loop)>(); var durations = new float[set.sounds.Count];
            for (int i = 0; i < set.sounds.Count; i++)
            {
                var (file, loop) = set.sounds[i];
                if (data.TryGetValue(file, out var d) && d.samples.Length > 0) { voices.Add((d.samples, d.rate, loop)); durations[i] = d.samples.Length / (float)Math.Max(1, d.rate); }
                else voices.Add((new float[4], 22050, false));   // (a missing recording: silent, ends at once)
            }
            mixer = new UnleashedEngineMixer(voices, outputRate);
            machine = new UnleashedEngineMachine(set, durations, false, seed);
            machine.Play = mixer.Play; machine.Stop = mixer.Stop; machine.Pause = mixer.Pause; machine.Resume = mixer.Resume;
        }

        /// One render frame. speed < 0: derived from the position. gain: the output gain (Engine channel x loudness x trim).
        public void Update(float dt, bool airborne, bool driveOn, float throttle, float speed, bool clutch, bool ai, Vector3 position, float gain)
        {
            if (speed < 0f)
            {
                if (havePos && dt > 1e-4f) derivedSpeed = Mathf.Lerp(derivedSpeed, (position - lastPos).magnitude / dt, 1f - Mathf.Exp(-dt * 8f));
                speed = derivedSpeed;
            }
            lastPos = position; havePos = true;
            machine.Ai = ai;
            machine.Update(Mathf.Max(0f, dt), !airborne, driveOn, throttle > GasPressed ? 1f : 0f, speed, clutch ? 1f : 0f);
            mixer.Commit(gain);
        }

        /// The set's A-weighted rms at gain 1 over a ride (see the header).
        public static float Level(UnleashedEngineSet set, Dictionary<string, EngineWav.Data> data)
        {
            double acc = 0, wsum = 0;
            for (int l = 0; l < set.lists.Length && l < RideWeights.Length; l++)
            {
                double ms = 0; int n = 0;
                foreach (int k in set.lists[l])
                    if (data.TryGetValue(set.sounds[k].file, out var d) && d.samples.Length > 0) { ms += EnginePackLoudness.AMeanSquareOf(d.samples, d.rate); n++; }
                if (n == 0) continue;
                acc += RideWeights[l] * ms / n; wsum += Math.Min(1f, RideWeights[l]);
            }
            return wsum > 0 ? (float)Math.Sqrt(acc / wsum) : 0f;
        }
    }

    /// The Unleashed set's voices, mixed on the audio thread by EnginePackFilter: one voice per recording, commands (play from the start, stop,
    /// pause, resume) queued by the main thread in order and applied at the next buffer, one output gain ramped per buffer, then the packs'
    /// lookahead limiter (EnginePackLimiter).
    public sealed class UnleashedEngineMixer : IEngineMix
    {
        public const float StopFadeMs = 6f, StartFadeMs = 1.5f;
        const int OpPlay = 0, OpStop = 1, OpPause = 2, OpResume = 3;
        sealed class Voice { public float[] d; public double step, pos, tailPos; public bool loop, on, tailOn; public float amp, target, tailAmp; }
        readonly Voice[] v;
        readonly object gate = new object();
        readonly List<(int voice, int op)> pending = new List<(int, int)>(), taken = new List<(int, int)>();
        readonly EnginePackLimiter limiter;
        readonly float stopStep, startStep;
        float gainTarget, gainNow, gainPending;
        float[] mono = new float[0];

        public UnleashedEngineMixer(List<(float[] data, int rate, bool loop)> voices, int outputRate)
        {
            outputRate = Math.Max(8000, outputRate);
            v = new Voice[voices.Count];
            for (int i = 0; i < v.Length; i++) { var (d, rate, loop) = voices[i]; v[i] = new Voice { d = d.Length >= 4 ? d : new float[4], step = rate / (double)outputRate, loop = loop }; }
            limiter = new EnginePackLimiter(outputRate);
            stopStep = 1000f / (StopFadeMs * outputRate); startStep = 1000f / (StartFadeMs * outputRate);
        }

        public void Play(int i) => Queue(i, OpPlay);
        public void Stop(int i) => Queue(i, OpStop);
        public void Pause(int i) => Queue(i, OpPause);
        public void Resume(int i) => Queue(i, OpResume);
        void Queue(int i, int op) { if (i >= 0 && i < v.Length) lock (gate) pending.Add((i, op)); }
        public void Commit(float gain) { lock (gate) gainPending = gain; }
        /// The voices sounding now (diagnostics).
        public int Sounding { get { int n = 0; foreach (var x in v) if (x.on && x.target > 0f) n++; return n; } }

        public void Mix(float[] data, int channels)
        {
            int frames = data.Length / Math.Max(1, channels);
            if (mono.Length < frames) mono = new float[frames];
            Array.Clear(mono, 0, frames);
            lock (gate) { taken.Clear(); taken.AddRange(pending); pending.Clear(); gainTarget = gainPending; }
            foreach (var (i, op) in taken)
            {
                var x = v[i];
                switch (op)
                {
                    case OpPlay:
                        // a recording restarted while it still sounds (power after power): its old sound fades out on the release slot
                        if (x.on && x.amp > 0f) { x.tailOn = true; x.tailPos = x.pos; x.tailAmp = x.amp; }
                        x.pos = 0; x.on = true; x.amp = 0f; x.target = 1f; break;
                    case OpStop: case OpPause: x.target = 0f; break;   // (a paused voice keeps its position: it fades and holds)
                    case OpResume: x.on = true; x.target = 1f; break;
                }
            }
            for (int i = 0; i < v.Length; i++)
            {
                var x = v[i];
                if (x.tailOn) Tail(x, frames);
                if (!x.on) continue;
                var d = x.d; int n = d.Length; double pos = x.pos; float amp = x.amp;
                for (int k = 0; k < frames; k++)
                {
                    if (amp < x.target) { amp += startStep; if (amp > x.target) amp = x.target; }
                    else if (amp > x.target) { amp -= stopStep; if (amp <= x.target) { amp = x.target; if (amp <= 0f) break; } }
                    int i0 = (int)pos; float t = (float)(pos - i0);
                    float xm1 = Sample(d, i0 - 1, x.loop), x0 = Sample(d, i0, x.loop), x1 = Sample(d, i0 + 1, x.loop), x2 = Sample(d, i0 + 2, x.loop);
                    float c1 = 0.5f * (x1 - xm1), c2 = xm1 - 2.5f * x0 + 2f * x1 - 0.5f * x2, c3 = 0.5f * (x2 - xm1) + 1.5f * (x0 - x1);
                    mono[k] += amp * (((c3 * t + c2) * t + c1) * t + x0);
                    pos += x.step;
                    if (pos >= n) { if (x.loop) pos -= n; else { x.on = false; break; } }
                }
                x.amp = amp; x.pos = pos;
                if (amp <= 0f && x.target <= 0f) x.on = false;   // (stopped, or paused: Resume carries on from pos)
            }
            float g0 = gainNow, g1 = gainTarget;
            for (int k = 0; k < frames; k++) mono[k] *= g0 + (g1 - g0) * ((k + 1f) / frames);
            gainNow = g1;
            limiter.Process(mono, frames);
            for (int k = 0, o = 0; k < frames; k++) { float y = mono[k]; for (int c = 0; c < channels; c++, o++) data[o] *= y; }
        }

        // the release slot: the voice's previous sound, fading out over StopFadeMs from where it was
        void Tail(Voice x, int frames)
        {
            var d = x.d; int n = d.Length; double pos = x.tailPos; float amp = x.tailAmp;
            for (int k = 0; k < frames && amp > 0f; k++)
            {
                amp -= stopStep;
                if (amp <= 0f) break;
                int i0 = (int)pos; float t = (float)(pos - i0);
                float x0 = Sample(d, i0, x.loop), x1 = Sample(d, i0 + 1, x.loop);
                mono[k] += amp * (x0 + (x1 - x0) * t);
                pos += x.step;
                if (pos >= n) { if (x.loop) pos -= n; else { amp = 0f; break; } }
            }
            x.tailPos = pos; x.tailAmp = amp; x.tailOn = amp > 0f;
        }

        static float Sample(float[] d, int i, bool loop)
        {
            int n = d.Length;
            if (i >= 0 && i < n) return d[i];
            if (!loop) return 0f;
            i %= n; if (i < 0) i += n; return d[i];
        }
    }
}
