using UnityEngine;

namespace Reflex.Port.OriginalWorld
{
    // The pose of a machine .rxmod ("fit": "machine", core/plan/UNTAMED_VEHICLES.md "The rig"): a four-wheeled vehicle of its own size and
    // node tree (an imported Untamed trophy truck or buggy) in a Reflex machine's slot. Nothing of the slot's suspension nodes is used (the
    // core solves those for Reflex's authored arms): every mesh node is placed from five rigid frames, the frame and the four wheels.
    //
    //   the frame    the slot hierarchy's OBJ_Frame row of the pose (reflex_world_bike_pose). Not the simulation's body 0: that body's origin is
    //                the centre of mass (OBJ_Frame + MassProps_MainBodyCMOffset, the Pro 2's 0.5 ft ahead of the node; measured 2026-12-13),
    //                while the parameter file's attachment vectors are measured from OBJ_Frame. The core carries the node from the body.
    //   the wheels   the simulation's render bodies 1..4 (front left, front right, rear left, rear right) when the caller has them (the local
    //                vehicle: SetBodies before Apply); else the slot hierarchy's OBJ_FRT_LFT_Wheel / OBJ_FRT_RHT_Wheel / OBJ_BCK_LFT_Wheel /
    //                OBJ_BCK_RHT_Wheel rows (other riders, ghosts: the same orientation as the bodies, the front ones 0.06 ft off on a Pro 2).
    //                A wheel's rotation: its X is the axle (pointing right), the frame's rotation turned by the steering (about the frame's
    //                Y) and the spin (about X). Its rest (unsteered, any spin phase) is the frame's own rotation.
    //
    // Each mesh node has a holder transform at its rest origin, posed here; its surfaces (and the skins' bones) are children that keep the
    // mesh's own space. Rigid everywhere but an aim node with "stretch", whose holder is scaled along its axis (its local Z).
    [DisallowMultipleComponent]
    public sealed class RxMachinePose : MonoBehaviour
    {
        public enum Kind { Frame, Wheel, Hub, Axle, Aim, On }

        public struct Node
        {
            public Kind kind;
            public int wheel, a, b;          // Wheel / Hub: the wheel 0..3; Axle: its two wheels
            public int on, to;               // Aim / On: mesh node indices (evaluated before this one)
            public Vector3 origin;           // the node's rest origin, mesh space
            public Quaternion rest;          // the holder's rest rotation in mesh space (Aim: Z along origin -> tip; else identity)
            public Vector3 tip;              // Aim: the rest point it aims at, mesh space
            public bool stretch;
            public Quaternion axleRest;      // Axle: the rest frame's rotation
            public Vector3 axleMid;          // Axle: the rest midpoint
        }

        public Transform[] holders;          // per mesh node
        public Node[] rig;                   // per mesh node
        public int[] order;                  // evaluation order (a node's on / to before it)
        public Vector3 frameOrigin;          // the frame node's rest world matrix, mesh space
        public Quaternion frameRotation = Quaternion.identity;
        public Vector3[] wheelCentre = new Vector3[4];   // mesh space, rest
        public Vector3[] stand = new Vector3[4];         // mesh space: the wheel centres with the vehicle standing on the ground
        public int frameNode;                // the slot hierarchy's OBJ_Frame
        public int[] wheelNodes = { -1, -1, -1, -1 };    // the slot hierarchy's wheel nodes, front left, front right, rear left, rear right

        struct D { public Quaternion q; public Vector3 t; public Vector3 P(Vector3 p) => q * p + t; }
        D[] deltas; float[] scale;
        readonly Vector3[] bodyP = new Vector3[4]; readonly Quaternion[] bodyQ = new Quaternion[4]; bool haveBodies;
        readonly Vector3[] wp = new Vector3[4]; readonly Quaternion[] wq = new Quaternion[4];

        /// The simulation's five render bodies of this vehicle this frame (ReflexVehicleInfo.renderPosition / renderOrientation: xyzw per
        /// body), for the next Apply only.
        public void SetBodies(float[] position, float[] orientation, int bodies)
        {
            haveBodies = false;
            if (position == null || orientation == null || bodies < 5 || position.Length < 20 || orientation.Length < 20) return;
            for (int i = 0; i < 4; i++)
            {
                int o = (i + 1) * 4;
                bodyP[i] = new Vector3(position[o], position[o + 1], position[o + 2]);
                bodyQ[i] = new Quaternion(orientation[o], orientation[o + 1], orientation[o + 2], orientation[o + 3]);
                float n = bodyQ[i].x * bodyQ[i].x + bodyQ[i].y * bodyQ[i].y + bodyQ[i].z * bodyQ[i].z + bodyQ[i].w * bodyQ[i].w;
                if (!(n > 0.5f && n < 2f) || float.IsNaN(bodyP[i].x + bodyP[i].y + bodyP[i].z)) return;
            }
            haveBodies = true;
        }

        /// The driver's grips on the steering wheel ("hands": left, right), in the frame's space; null: the slot's rider holds its own.
        public Vector3[] hands;

        /// A driver on a machine mod: its own seat (another rider's - an online puppet, a ghost, a split-screen second rider -: the model's
        /// riderShift, the frame's axes, carried by the frame row of this pose; seat false: the local rider, whose rows OriginalWorldRuntime.
        /// ApplyRider shifts itself) and its hands on the mod's steering wheel, for the rider's next ApplyBoneMatrices. Any other vehicle:
        /// both cleared.
        public static void SeatRider(Reflex.Port.Content.ReflexBikeModel bike, OriginalRider rider, float[] bikeRows, bool seat = true)
        {
            if (!rider) return;
            var mp = bike != null && bike.pose ? bike.pose.machine : null;
            if (!mp || bikeRows == null || mp.frameNode < 0 || bikeRows.Length < (mp.frameNode + 1) * 16) { rider.seatShift = Vector3.zero; rider.handsOn = false; return; }
            var frame = OriginalBikePose.FromRows(bikeRows, mp.frameNode * 16);
            rider.seatShift = seat ? frame.MultiplyVector(bike.riderShift) : Vector3.zero;
            rider.handsOn = mp.hands != null;
            if (rider.handsOn) { rider.handLeft = frame.MultiplyPoint3x4(mp.hands[0]); rider.handRight = frame.MultiplyPoint3x4(mp.hands[1]); }
        }

        static bool Rigid(float[] m, int node, out Vector3 p, out Quaternion q)
        {
            var w = OriginalBikePose.FromRows(m, node * 16);
            p = w.GetColumn(3); q = Quaternion.identity;
            Vector3 f = w.GetColumn(2), u = w.GetColumn(1);
            if (f.sqrMagnitude < 1e-10f || u.sqrMagnitude < 1e-10f) return false;
            q = Quaternion.LookRotation(f, u); return true;
        }

        /// The pose from the slot hierarchy's rows (OriginalBikePose.Apply hands them over), world space.
        public bool Apply(float[] m, int count)
        {
            bool bodies = haveBodies; haveBodies = false;
            if (holders == null || rig == null || frameNode < 0 || frameNode >= count) return false;
            if (!Rigid(m, frameNode, out var fp, out var fq)) return false;
            // the frame's delta: the live OBJ_Frame times the inverse of the mesh's frame node at rest
            var frame = new D { q = fq * Quaternion.Inverse(frameRotation) }; frame.t = fp - frame.q * frameOrigin;
            for (int i = 0; i < 4; i++)
            {
                if (bodies) { wp[i] = bodyP[i]; wq[i] = bodyQ[i] * Quaternion.Inverse(frameRotation); }
                else if (wheelNodes[i] >= 0 && wheelNodes[i] < count && Rigid(m, wheelNodes[i], out var p, out var q)) { wp[i] = p; wq[i] = q * Quaternion.Inverse(frameRotation); }
                else { wp[i] = frame.P(stand[i]); wq[i] = frame.q; }
            }
            Solve(frame, false);
            return true;
        }

        /// No simulation (garage, menus, a results screen): the frame at rest in the parent's space (frameLocal: the slot hierarchy's
        /// OBJ_Frame rest matrix), the wheels at their stand points.
        public void Stand(Matrix4x4 frameLocal)
        {
            if (holders == null || rig == null) return;
            Vector3 f = frameLocal.GetColumn(2), u = frameLocal.GetColumn(1);
            var fq = f.sqrMagnitude > 1e-10f && u.sqrMagnitude > 1e-10f ? Quaternion.LookRotation(f, u) : Quaternion.identity;
            var frame = new D { q = fq * Quaternion.Inverse(frameRotation) }; frame.t = (Vector3)frameLocal.GetColumn(3) - frame.q * frameOrigin;
            for (int i = 0; i < 4; i++) { wp[i] = frame.P(stand[i]); wq[i] = frame.q; }
            Solve(frame, true);
        }

        void Solve(D frame, bool local)
        {
            int n = rig.Length;
            if (deltas == null || deltas.Length != n) { deltas = new D[n]; scale = new float[n]; }
            Vector3 up = frame.q * Vector3.up, right = frame.q * Vector3.right;
            foreach (int i in order)
            {
                ref var r = ref rig[i]; D d; float k = 1f;
                switch (r.kind)
                {
                    case Kind.Frame: d = frame; break;
                    case Kind.Wheel: d.q = wq[r.wheel]; d.t = wp[r.wheel] - d.q * wheelCentre[r.wheel]; break;
                    case Kind.Hub:
                    {   // the wheel's place and steering without its spin: the frame's rotation, its X turned onto the axle
                        Vector3 axle = wq[r.wheel] * Vector3.right;
                        d.q = Quaternion.FromToRotation(right, axle) * frame.q; d.t = wp[r.wheel] - d.q * wheelCentre[r.wheel];
                        break;
                    }
                    case Kind.Axle:
                    {
                        Vector3 x = wp[r.b] - wp[r.a], y = up - Vector3.Project(up, x);
                        if (x.sqrMagnitude < 1e-8f || y.sqrMagnitude < 1e-8f) { d = frame; break; }
                        var live = Quaternion.LookRotation(Vector3.Cross(x, y), y);
                        d.q = live * Quaternion.Inverse(r.axleRest); d.t = (wp[r.a] + wp[r.b]) * 0.5f - d.q * r.axleMid;
                        break;
                    }
                    case Kind.Aim:
                    {
                        var on = deltas[r.on];
                        Vector3 o = on.P(r.origin), was = on.q * (r.tip - r.origin), want = deltas[r.to].P(r.tip) - o;
                        if (was.sqrMagnitude < 1e-8f || want.sqrMagnitude < 1e-8f) { d = on; break; }
                        d.q = Quaternion.FromToRotation(was, want) * on.q; d.t = o - d.q * r.origin;
                        if (r.stretch) k = Mathf.Clamp(want.magnitude / was.magnitude, 0.25f, 4f);
                        break;
                    }
                    default: d = deltas[r.on]; break;
                }
                deltas[i] = d; scale[i] = k;
                var h = holders[i]; if (!h) continue;
                Vector3 p = d.P(r.origin); var q = d.q * r.rest;
                if (local) { h.localPosition = p; h.localRotation = q; } else h.SetPositionAndRotation(p, q);
                if (r.stretch || h.localScale.z != 1f) h.localScale = new Vector3(1f, 1f, k);
            }
        }
    }
}
