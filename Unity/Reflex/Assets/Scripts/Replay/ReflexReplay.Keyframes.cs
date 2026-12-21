// The replay's KEYFRAMES camera (ReflexReplay, after Open Unleashed's MxaReplay.Keyframes): camera keys set along the replay's
// timeline, flown through as it plays.
//   ADD     K / R3 (the UI's ADD KEY) at the moment shown, from the camera's view now (any camera: fly the FREE camera to the shot, or
//           take the director's), position, direction and lens; a key at the same moment (within 0.1 s) is replaced
//   DELETE  Shift+K / Delete / R3 on a key (the UI's DELETE KEY): the key at the moment shown (within 0.25 s)
//   CLEAR   the UI's CLEAR: every key
//   AIM     VIEW flies the keys' own directions; RIDER keeps the keys' path and aims at the followed rider
// Between keys the eye, the direction and the lens follow one smooth curve each (Hermite, the tangents central differences in time scaled
// by the segment: the camera flies through a key without stopping or turning there in a jerk; issue #135 "smoother keyframes": the
// direction and the lens used to ease in and out of every key, so the pan stopped dead at each one); the first and the last key ease
// in / out; before the first key / after the last it holds that key.
// The keys live in the replay's clock: a key that falls off the start of the recording goes with it; a new race clears them.
using System.Collections.Generic;
using UnityEngine;

namespace Reflex.Port.Replay
{
    public sealed partial class ReflexReplay
    {
        public struct CamKey { public float t; public Vector3 pos; public Quaternion rot; public float fov; }

        readonly List<CamKey> keys = new List<CamKey>();
        public IReadOnlyList<CamKey> Keys => keys;
        /// AIM: false = each key's own direction, true = always at the followed rider.
        public bool KeyAimRider { get; set; }
        /// The last key action, for the UI's note ("KEY 3 ADDED" ...); cleared by the UI.
        public string KeyNote { get; set; }

        /// The key at moment t (within tol seconds), -1 when none.
        public int KeyAt(float t, float tol)
        {
            int best = -1; float bd = tol;
            for (int i = 0; i < keys.Count; i++) { float d = Mathf.Abs(keys[i].t - t); if (d <= bd) { bd = d; best = i; } }
            return best;
        }

        /// A key at the moment shown from the camera's view now (replacing one within 0.1 s). Returns its index.
        public int AddKey()
        {
            if (!camera) return -1;
            var k = new CamKey { t = PlayTime, pos = camera.transform.position, rot = camera.transform.rotation, fov = camera.fieldOfView };
            int at = KeyAt(PlayTime, 0.1f);
            if (at >= 0) { keys[at] = k; KeyNote = $"KEY {at + 1} REPLACED"; return at; }
            int i = 0; while (i < keys.Count && keys[i].t < k.t) i++;
            keys.Insert(i, k);
            KeyNote = keys.Count == 1 ? "KEY 1 ADDED  ·  ADD ANOTHER AT A LATER MOMENT" : $"KEY {i + 1} OF {keys.Count} ADDED  ·  CAMERA: KEYFRAMES TO PLAY";
            return i;
        }

        /// Deletes the key at the moment shown (within 0.25 s). False when there is none.
        public bool DeleteKey()
        {
            int at = KeyAt(PlayTime, 0.25f);
            if (at < 0) { KeyNote = "NO KEY HERE"; return false; }
            keys.RemoveAt(at);
            KeyNote = $"KEY {at + 1} DELETED";
            return true;
        }

        /// R3: deletes the key here, else adds one.
        public void ToggleKey() { if (KeyAt(PlayTime, 0.25f) >= 0) DeleteKey(); else AddKey(); }

        public void ClearKeys() { if (keys.Count > 0) KeyNote = "KEYS CLEARED"; keys.Clear(); }

        /// (tests) the free camera at pos looking at look.
        internal void FreeCameraAt(Vector3 pos, Vector3 look)
        {
            SetCamera(Cam.Free);
            freePos = pos;
            var e = Quaternion.LookRotation(look - pos, Vector3.up).eulerAngles;
            freeYaw = e.y; freePitch = e.x > 180f ? e.x - 360f : e.x;
            CameraCut();
        }

        /// The keys outside the recording (its start moved on) go.
        void PruneKeys()
        {
            if (Buffer.Count == 0) return;
            keys.RemoveAll(k => k.t < Buffer.StartTime - 0.01f || k.t > Buffer.EndTime + 0.01f);
        }

        /// The keyframed camera at moment t: the eye, the direction and the lens on their curves through the keys.
        bool KeyframeView(float t, Vector3 subject, out Vector3 eye, out Quaternion rot, out float fov)
        {
            eye = default; rot = Quaternion.identity; fov = 55f;
            int n = keys.Count;
            if (n == 0) return false;
            if (n == 1 || t <= keys[0].t) { var k = keys[0]; eye = k.pos; rot = k.rot; fov = k.fov; }
            else if (t >= keys[n - 1].t) { var k = keys[n - 1]; eye = k.pos; rot = k.rot; fov = k.fov; }
            else
            {
                int i = 0; while (i < n - 2 && keys[i + 1].t < t) i++;
                CamKey a = keys[i], b = keys[i + 1];
                float h = Mathf.Max(1e-4f, b.t - a.t), u = Mathf.Clamp01((t - a.t) / h);
                float u2 = u * u, u3 = u2 * u;
                float h00 = 2 * u3 - 3 * u2 + 1, h10 = u3 - 2 * u2 + u, h01 = -2 * u3 + 3 * u2, h11 = u3 - u2;
                // the tangents: central differences in time, times the segment's length; the end keys: none (the camera eases in and
                // out of the first and the last key, as a move starts and ends)
                float Dt(int j) { int lo = Mathf.Max(0, j - 1), hi = Mathf.Min(n - 1, j + 1); return Mathf.Max(1e-4f, keys[hi].t - keys[lo].t); }
                bool End(int j) => j == 0 || j == n - 1;
                Vector3 Tan(int j) => End(j) ? Vector3.zero : (keys[j + 1].pos - keys[j - 1].pos) / Dt(j) * h;
                eye = h00 * a.pos + h10 * Tan(i) + h01 * b.pos + h11 * Tan(i + 1);
                // the direction: the same curve on the quaternions (each key turned to the side of the one before it: the short way), normalised
                Quaternion Q0(int j) { int lo = Mathf.Max(0, i - 1); Quaternion q = keys[lo].rot; for (int k = lo + 1; k <= j; k++) { var x = keys[k].rot; if (Quaternion.Dot(q, x) < 0f) x = new Quaternion(-x.x, -x.y, -x.z, -x.w); q = x; } return q; }
                Vector4 V(Quaternion q) => new Vector4(q.x, q.y, q.z, q.w);
                // the direction's and the lens' tangents are monotone (Fritsch-Carlson): a key between a turn and a hold (two equal keys) or at
                // a turn back gets none, and none is steeper than three times either side's slope, so they never swing past a key and back
                float Mono(float p0, float p1, float p2, float t0, float t1, float t2)
                {
                    float d0 = (p1 - p0) / Mathf.Max(1e-4f, t1 - t0), d1 = (p2 - p1) / Mathf.Max(1e-4f, t2 - t1);
                    if (d0 * d1 <= 0f) return 0f;
                    float m = (p2 - p0) / Mathf.Max(1e-4f, t2 - t0), lim = 3f * Mathf.Min(Mathf.Abs(d0), Mathf.Abs(d1));
                    return Mathf.Clamp(m, -lim, lim) * h;
                }
                Vector4 TanQ(int j)
                {
                    if (End(j)) return Vector4.zero;
                    Vector4 p0 = V(Q0(j - 1)), p1 = V(Q0(j)), p2 = V(Q0(j + 1));
                    float t0 = keys[j - 1].t, t1 = keys[j].t, t2 = keys[j + 1].t;
                    return new Vector4(Mono(p0.x, p1.x, p2.x, t0, t1, t2), Mono(p0.y, p1.y, p2.y, t0, t1, t2), Mono(p0.z, p1.z, p2.z, t0, t1, t2), Mono(p0.w, p1.w, p2.w, t0, t1, t2));
                }
                Vector4 r4 = h00 * V(Q0(i)) + h10 * TanQ(i) + h01 * V(Q0(i + 1)) + h11 * TanQ(i + 1);
                rot = r4.sqrMagnitude > 1e-8f ? new Quaternion(r4.x, r4.y, r4.z, r4.w).normalized : b.rot;
                float TanF(int j) => End(j) ? 0f : Mono(keys[j - 1].fov, keys[j].fov, keys[j + 1].fov, keys[j - 1].t, keys[j].t, keys[j + 1].t);
                fov = Mathf.Clamp(h00 * a.fov + h10 * TanF(i) + h01 * b.fov + h11 * TanF(i + 1), 5f, 110f);
            }
            if (KeyAimRider && (subject - eye).sqrMagnitude > 0.01f) rot = Quaternion.LookRotation(subject - eye, Vector3.up);
            return true;
        }
    }
}
