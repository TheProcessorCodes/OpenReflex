using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Reflex.Port.Content;
using UnityEngine;
using UnityEngine.Networking;

namespace Reflex.Port.OriginalWorld
{
    // OPEN REFLEX (not the original game's): the sounds of an imported MX vs ATV Untamed free ride world (plan-option3 part E). The
    // Untamed importer writes <track folder>/untamed-sounds.bin beside the track's four files (Content/UntamedImport/UxFrSound.cs:
    // "UXSND1\0\0", u32 manifest bytes, the manifest as JSON, then Untamed's own MPEG-1 Layer III streams back to back); a track
    // without that file makes none of this (TryCreate returns null), so stock levels and every other custom track sound as before.
    //  - an emitter: Untamed's AudioEmitter (a point; a line emitter plays at the point of its polyline nearest the listener) with
    //    Untamed's distances (full volume inside `min`, silent beyond `max`, linear between: the rolloff the game's own 3D events use
    //    here) and replay delays: delay 0 + 0 with one recording is a loop that runs while the listener is inside `max`; anything else
    //    plays one of its recordings (never the same twice running), then waits delay + random(0 .. delayRandom) seconds.
    //  - a mover: the same on a moving entity (a car, a truck, the ultralight): its position is the spline entity's own, read every
    //    frame from the core's ambient export (OriginalAmbient.Frame: the entity id the importer recorded).
    //  - a recording: decoded by Unity from a cached .mp3 (the stream as it is), the 529 samples of decoder delay cut (as OriginalAudio
    //    does for the game's banks); a loop's last samples are cross-faded into its first, because Untamed's encoder dropped the last
    //    partial frame (the recording does not end where it began). Its volume and pitch range are the sounddat header's.
    // Own AudioSources (the game's event library is not touched); the level follows the Effects channel (OriginalAudio.ChannelGain),
    // the reverb send is the 3D events' (OriginalReverb.Route), a split screen's second listener is honoured (OriginalAudio.Hear),
    // the pause menu holds the voices (AudioListener.pause) and the replay viewer silences them (OriginalAudio.ReplayIsolated).
    // MAP SCALE: the emitters stand where the scaled track puts them and their ranges follow (as OriginalLevelSound).
    public sealed class UntamedWorldSound
    {
        public const string FileName = "untamed-sounds.bin";
        const int Mp3DecoderDelay = 529, LoopCrossfade = 2048;
        /// A loop is stopped this far (a share of `max`) past its range, so a listener on the boundary does not restart it every frame.
        const float RangeKeep = 1.05f;

        [Serializable] sealed class WaveDef { public string name = ""; public int offset, bytes, rate, channels, frames; public float seconds, volume = 1f, pitch = 1f, pitchRandom; public string md5 = ""; }
        [Serializable] sealed class EmitterDef { public string name = ""; public int id, entity; public float x, y, z, min, max, delay, delayRandom; public int[] waves; public float[] points; }
        [Serializable] sealed class Manifest { public int version; public string world = ""; public WaveDef[] waves; public EmitterDef[] emitters; public EmitterDef[] movers; }

        sealed class Wave { public WaveDef def; public AudioClip clip, loop; public bool failed; }
        sealed class Emitter
        {
            public EmitterDef def; public bool mover, loops; public Vector3[] pts; public AudioSource src; public float min, max;
            public float wait; public bool playing, paused; public int last = -1, record = -1; public Wave wave;
        }

        readonly OriginalAudio audio;
        readonly string path;
        readonly List<Wave> waves = new List<Wave>();
        readonly List<Emitter> emitters = new List<Emitter>();
        readonly System.Random random = new System.Random();
        GameObject root; Coroutine loading; bool disposed, scaled, isolated;
        public int Emitters => emitters.Count;
        public int WavesLoaded { get; private set; }
        public int Playing { get; private set; }
        public bool Ready { get; private set; }

        /// The player for the bound track, or null when it has no sound file (a stock level, any other custom track, a packed track).
        public static UntamedWorldSound TryCreate(OriginalAudio audio)
        {
            try
            {
                var track = TrackMods.Bound;
                if (!audio || track == null || track.packed || string.IsNullOrEmpty(track.folder)) return null;
                string p = Path.Combine(track.folder, FileName);
                if (!File.Exists(p)) return null;
                var s = new UntamedWorldSound(audio, p);
                return s.Open() ? s : null;
            }
            catch (Exception e) { Debug.LogWarning("[untamed-sound] not loaded: " + e.Message); return null; }
        }

        UntamedWorldSound(OriginalAudio audio, string path) { this.audio = audio; this.path = path; }

        static float Rand(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);

        bool Open()
        {
            byte[] head = new byte[12]; Manifest m; long dataAt;
            using (var f = File.OpenRead(path))
            {
                if (f.Read(head, 0, 12) != 12 || Encoding.ASCII.GetString(head, 0, 6) != "UXSND1") { Debug.LogWarning("[untamed-sound] " + path + " is not a sound file of this importer"); return false; }
                int n = BitConverter.ToInt32(head, 8);
                if (n <= 0 || n > 16 << 20 || 12L + n > f.Length) { Debug.LogWarning("[untamed-sound] " + path + ": bad manifest size"); return false; }
                var json = new byte[n];
                if (f.Read(json, 0, n) != n) return false;
                m = JsonUtility.FromJson<Manifest>(Encoding.UTF8.GetString(json));
                dataAt = 12L + n;
                if (m == null || m.version != 1 || m.waves == null) { Debug.LogWarning("[untamed-sound] " + path + ": manifest version " + (m == null ? "?" : m.version.ToString())); return false; }
                foreach (var w in m.waves) if (w.offset < 0 || w.bytes <= 0 || dataAt + w.offset + w.bytes > f.Length) { Debug.LogWarning("[untamed-sound] " + path + ": the recording " + w.name + " lies outside the file"); return false; }
            }
            foreach (var w in m.waves) waves.Add(new Wave { def = w });
            root = new GameObject("Untamed world sound (" + m.world + ")");
            root.transform.SetParent(audio.transform, false);
            void Add(EmitterDef d, bool mover)
            {
                if (d == null || d.waves == null || d.waves.Length == 0) return;
                foreach (int i in d.waves) if (i < 0 || i >= waves.Count) return;
                var e = new Emitter { def = d, mover = mover, min = d.min, max = Mathf.Max(d.max, d.min) };
                e.loops = d.delay <= 0f && d.delayRandom <= 0f && d.waves.Length == 1;
                int np = d.points != null ? d.points.Length / 3 : 0;
                if (!mover && np >= 2) { e.pts = new Vector3[np]; for (int i = 0; i < np; i++) e.pts[i] = new Vector3(d.points[3 * i], d.points[3 * i + 1], d.points[3 * i + 2]); }
                else e.pts = new[] { new Vector3(d.x, d.y, d.z) };
                var go = new GameObject((mover ? "mover " : "emitter ") + d.name + " #" + d.id);
                go.transform.SetParent(root.transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false; s.dopplerLevel = 0f; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Linear; s.volume = 0f; s.loop = e.loops;
                OriginalReverb.Route(s, true);
                e.src = s;
                // the first play of a delayed emitter comes somewhere inside its first cycle, not all of them at the start
                e.wait = e.loops ? 0f : Rand(random, 0f, d.delay + d.delayRandom);
                emitters.Add(e);
            }
            if (m.emitters != null) foreach (var d in m.emitters) Add(d, false);
            if (m.movers != null) foreach (var d in m.movers) Add(d, true);
            if (emitters.Count == 0) { UnityEngine.Object.Destroy(root); root = null; return false; }
            var loopWaves = new HashSet<int>(); foreach (var e in emitters) if (e.loops) loopWaves.Add(e.def.waves[0]);
            var shotWaves = new HashSet<int>(); foreach (var e in emitters) if (!e.loops) foreach (int i in e.def.waves) shotWaves.Add(i);
            loading = audio.StartCoroutine(Load(dataAt, loopWaves, shotWaves));
            Debug.Log("[untamed-sound] " + m.world + ": " + (m.emitters != null ? m.emitters.Length : 0) + " emitters, " + (m.movers != null ? m.movers.Length : 0) + " movers, " + waves.Count + " recordings (" + path + ")");
            return true;
        }

        // ---- the recordings: the stream to a cached .mp3, Unity's decoder, the decoder delay cut; a loop cross-faded
        IEnumerator Load(long dataAt, HashSet<int> loopWaves, HashSet<int> shotWaves)
        {
            string dir = Path.Combine(ReflexInstall.CacheDir, "audio");
            Directory.CreateDirectory(dir);
            float[] buf = new float[0];
            for (int i = 0; i < waves.Count && !disposed; i++)
            {
                var w = waves[i];
                if (!loopWaves.Contains(i) && !shotWaves.Contains(i)) continue;
                string file = Path.Combine(dir, "uxsnd_" + (string.IsNullOrEmpty(w.def.md5) ? w.def.name + "_" + w.def.bytes : w.def.md5) + ".mp3");
                UnityWebRequest req = null;
                try
                {
                    if (!File.Exists(file) || new FileInfo(file).Length != w.def.bytes)
                    {
                        var b = new byte[w.def.bytes];
                        using (var f = File.OpenRead(path)) { f.Position = dataAt + w.def.offset; int got = 0; while (got < b.Length) { int n = f.Read(b, got, b.Length - got); if (n <= 0) break; got += n; } if (got != b.Length) throw new IOException("short read"); }
                        string tmp = file + ".tmp"; File.WriteAllBytes(tmp, b);
                        if (File.Exists(file)) File.Delete(file);
                        File.Move(tmp, file);
                    }
                    req = UnityWebRequestMultimedia.GetAudioClip(new Uri(file).AbsoluteUri, AudioType.MPEG);
                    ((DownloadHandlerAudioClip)req.downloadHandler).streamAudio = false;
                }
                catch (Exception e) { Debug.LogWarning("[untamed-sound] " + w.def.name + ": " + e.Message); w.failed = true; req?.Dispose(); continue; }
                yield return req.SendWebRequest();
                if (disposed) { req.Dispose(); yield break; }
                try
                {
                    if (req.result != UnityWebRequest.Result.Success) throw new IOException(req.error);
                    var raw = DownloadHandlerAudioClip.GetContent(req);
                    if (!raw) throw new IOException("no clip");
                    int ch = raw.channels, total = raw.samples;
                    int len = Mathf.Min(w.def.frames * 1152, total) - Mp3DecoderDelay;
                    if (len <= 0) { UnityEngine.Object.Destroy(raw); throw new IOException("an empty recording"); }
                    if (buf.Length < total * ch) buf = new float[total * ch];
                    raw.GetData(buf, 0);
                    if (shotWaves.Contains(i))
                    {
                        var one = new float[len * ch]; Array.Copy(buf, Mp3DecoderDelay * ch, one, 0, one.Length);
                        w.clip = AudioClip.Create(w.def.name, len, ch, raw.frequency, false); w.clip.SetData(one, 0);
                    }
                    if (loopWaves.Contains(i))
                    {
                        var lp = MakeLoop(buf, Mp3DecoderDelay, len, ch, out int n);
                        w.loop = AudioClip.Create(w.def.name + " (loop)", n, ch, raw.frequency, false); w.loop.SetData(lp, 0);
                    }
                    UnityEngine.Object.Destroy(raw);
                    WavesLoaded++;
                }
                catch (Exception e) { Debug.LogWarning("[untamed-sound] " + w.def.name + ": " + e.Message); w.failed = true; }
                req.Dispose();
            }
            Ready = true; loading = null;
            if (!disposed) Debug.Log("[untamed-sound] " + WavesLoaded + " recordings decoded");
        }

        /// A seamless loop of src[start, start + len) (interleaved, ch channels): its last x frames are cross-faded (equal power) into
        /// its first x, and the loop is what follows those first x: the end then runs into the start without a step. n: its frames.
        internal static float[] MakeLoop(float[] src, int start, int len, int ch, out int n)
        {
            int x = Mathf.Min(LoopCrossfade, len / 4);
            n = len - x;
            var o = new float[n * ch];
            Array.Copy(src, (start + x) * ch, o, 0, o.Length);
            for (int i = 0; i < x; i++)
            {
                float t = (i + 0.5f) / x, a = Mathf.Cos(t * Mathf.PI * 0.5f), b = Mathf.Sin(t * Mathf.PI * 0.5f);
                for (int c = 0; c < ch; c++) o[(n - x + i) * ch + c] = src[(start + len - x + i) * ch + c] * a + src[(start + i) * ch + c] * b;
            }
            return o;
        }

        // ---- per collected core result
        static bool Ended(AudioSource s) => !(AudioListener.pause && !s.ignoreListenerPause) && !s.isPlaying;

        /// The entity's position in the ambient export (record: the index it was found at last time), false when it is not there.
        static bool EntityPosition(OriginalAmbient.Frame f, int entityId, ref int record, out Vector3 p)
        {
            p = default;
            if (f == null || f.count <= 0) return false;
            const int S = OriginalAmbient.EntitySize;
            if (record < 0 || record >= f.count || BitConverter.ToInt32(f.entities, record * S + 4) != entityId)
            {
                record = -1;
                for (int i = 0; i < f.count; i++) if (BitConverter.ToInt32(f.entities, i * S + 4) == entityId) { record = i; break; }
                if (record < 0) return false;
            }
            int o = record * S + 48 + 48;   // rx_ambient_entity.matrix (row vectors): its translation
            p = new Vector3(BitConverter.ToSingle(f.entities, o), BitConverter.ToSingle(f.entities, o + 4), BitConverter.ToSingle(f.entities, o + 8));
            return true;
        }

        void Start(Emitter e, Wave w, AudioClip clip)
        {
            e.wave = w;
            var s = e.src;
            s.clip = clip; s.loop = e.loops;
            s.pitch = Mathf.Clamp(w.def.pitch + Rand(random, 0f, w.def.pitchRandom), 0.05f, 8f);
            s.minDistance = e.min; s.maxDistance = Mathf.Max(e.max, e.min + 0.01f);
            s.volume = 0f;
            s.timeSamples = e.loops ? random.Next(clip.samples) : 0;   // loops of one recording (three cars) do not run in step
            s.Play(); e.playing = true; e.paused = false;
        }

        public void Frame(OriginalAmbient.Frame ambient, float dt)
        {
            if (disposed || !root) return;
            if (!scaled)
            {   // MAP SCALE: once, when the world is running (a mover's position comes from the scaled world itself)
                scaled = true;
                float ms = Reflex.Port.RxCore.RxMapScale.Current;
                if (ms != 1f) foreach (var e in emitters) { e.min *= ms; e.max *= ms; if (!e.mover) for (int i = 0; i < e.pts.Length; i++) e.pts[i] *= ms; }
            }
            bool iso = audio.ReplayIsolated;
            if (iso != isolated)
            {   // the replay viewer: the paused world's voices wait where they are
                isolated = iso;
                foreach (var e in emitters)
                {
                    if (!e.playing) continue;
                    if (iso && !e.paused) { e.src.Pause(); e.paused = true; }
                    else if (!iso && e.paused) { e.src.UnPause(); e.paused = false; }
                }
            }
            if (iso) return;
            if (dt < 0f || float.IsNaN(dt)) dt = 0f;
            float gain = audio.ChannelGain(ReflexChannel.Effects);
            var L = audio.Listener;
            int live = 0;
            foreach (var e in emitters)
            {
                Vector3 at; bool there = true;
                if (e.mover) there = EntityPosition(ambient, e.def.entity, ref e.record, out at);
                else at = e.pts.Length > 1 ? OriginalLevelSound.Nearest(e.pts, L) : e.pts[0];
                if (there && !e.mover && e.pts.Length > 1 && audio.SecondListener)
                {   // SPLIT SCREEN: the point of the line nearest whichever listener is nearer to it
                    var L2 = audio.Listener2; var b = OriginalLevelSound.Nearest(e.pts, L2);
                    if ((b - L2).sqrMagnitude < (at - L).sqrMagnitude) at = b;
                }
                var heard = there ? audio.Hear(at) : default;
                float d = there ? (heard - L).magnitude : float.MaxValue;
                bool inRange = there && d < e.max;
                if (there) e.src.transform.position = heard;
                if (e.loops)
                {
                    var w = waves[e.def.waves[0]];
                    if (e.playing && (!there || d > e.max * RangeKeep)) { e.src.Stop(); e.playing = false; }
                    else if (!e.playing && inRange && w.loop) Start(e, w, w.loop);
                }
                else
                {
                    if (e.playing && Ended(e.src))
                    {
                        e.playing = false;
                        e.wait = e.def.delay + Rand(random, 0f, e.def.delayRandom);
                    }
                    if (!e.playing)
                    {
                        e.wait -= dt;
                        if (e.wait <= 0f)
                        {
                            // out of reach when its turn comes: the turn is skipped and the next one waited for
                            if (!inRange) e.wait = Mathf.Max(0.25f, e.def.delay + Rand(random, 0f, e.def.delayRandom));
                            else
                            {
                                int n = e.def.waves.Length, pick = n == 1 ? 0 : random.Next(n);
                                if (n > 1 && e.def.waves[pick] == (e.last >= 0 ? e.def.waves[e.last] : -1)) pick = (pick + 1 + random.Next(n - 1)) % n;
                                var w = waves[e.def.waves[pick]];
                                e.last = pick;
                                if (w.clip) Start(e, w, w.clip);
                                else e.wait = w.failed ? Mathf.Max(1f, e.def.delay) : 0.25f;   // not decoded yet: soon again
                            }
                        }
                    }
                }
                if (e.playing)
                {
                    live++;
                    e.src.volume = Mathf.Clamp01(gain * e.wave.def.volume);
                }
            }
            Playing = live;
        }

        public void Dispose()
        {
            disposed = true;
            if (loading != null && audio) audio.StopCoroutine(loading);
            loading = null;
            if (root) UnityEngine.Object.Destroy(root);
            root = null;
            foreach (var w in waves) { if (w.clip) UnityEngine.Object.Destroy(w.clip); if (w.loop) UnityEngine.Object.Destroy(w.loop); }
            waves.Clear(); emitters.Clear();
        }
    }
}
