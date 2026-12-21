// Where Reflex's own start gate stands on an imported Unleashed race level: port of tools/unleashed/startgate.py.
//   startgate.rxgate   'RXSG' u32 version (1), f32 x, y, z (the drop bar's hinge line, level space), f32 dx, dy (0), dz (riding direction)
// A national's gate is the .scn's NatStartGate / NatDropGate, a supercross' THQsxgate / THQsxdropgate (and the *Split pair). Supermoto
// has no gate in the source: the bar goes 39 ft down the start chute of race.rxrace. The ground under the gate is read from the level's
// own terrain.rxheight, in single precision as numpy 2 computes it.
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UnleashedImport
{
    public static class UnStartGate
    {
        public static readonly string[] Gates = { "natstartgate", "thqsxgate", "thqsxgatesplit" };
        public static readonly string[] Drops = { "natdropgate", "thqsxdropgate", "thqsxdropgatesplit" };
        public static readonly string[] SourceModels = { "natstartgate", "thqsxgate", "thqsxgatesplit", "natdropgate", "thqsxdropgate", "thqsxdropgatesplit" };
        /// What a scene model is of the source's start gate: 1 the gate (its frame), 2 its drop bars, 0 neither. MX Unleashed (PS2)
        /// names its nationals' gates per track ("Nat15_Dropgate01", "Nat05_Startgate", "nat03dropgate2", "Nat12_Start_Gate") and has
        /// stadiums with the drop bars only ("THQsxdropgate01").
        public static int GatePart(string lowName, bool mxu)
        {
            if (!mxu) return Array.IndexOf(Gates, lowName) >= 0 ? 1 : Array.IndexOf(Drops, lowName) >= 0 ? 2 : 0;
            string n = lowName; int e = n.Length;
            while (e > 0 && n[e - 1] >= '0' && n[e - 1] <= '9') e--;
            n = n.Substring(0, e);
            if (n.StartsWith("nat", StringComparison.Ordinal))
            {
                int k = 3; while (k < n.Length && n[k] >= '0' && n[k] <= '9') k++;
                if (k > 3) { if (k < n.Length && n[k] == '_') k++; n = n.Substring(k); }
            }
            if (n == "startgate" || n == "start_gate" || Array.IndexOf(Gates, n) >= 0) return 1;
            if (n == "dropgate" || Array.IndexOf(Drops, n) >= 0) return 2;
            return 0;
        }

        const double Lift = 0.75;
        const double MxuGateReach = 120;   // ft from the course's start: a gate model further off is not this course's   // ft: the gate's steel base stands on the dirt

        /// races(track): the levels that race from a gate - supercross, nationals, supermoto.
        public static bool Races(string track) => Races0(UnTrackId.Family(track));
        static bool Races0(string track) => track.StartsWith("SX", StringComparison.Ordinal) || track.StartsWith("Nat", StringComparison.Ordinal) || track.StartsWith("SM", StringComparison.Ordinal);

        /// ground(folder): the height sampler of terrain.rxheight (numpy float32 arithmetic with the weights rounded to single).
        internal sealed class Ground
        {
            readonly byte[] _raw; readonly double _spacing, _half;
            public Ground(byte[] raw)
            {
                if (raw == null || raw.Length < 40 + 2048 * 2048 * 4) throw new UnValueError("terrain.rxheight is not the level's height grid");
                _raw = raw; _spacing = BitConverter.ToSingle(raw, 12); _half = 1023.5 * _spacing;
            }
            float G(int iz, int ix) => BitConverter.ToSingle(_raw, 40 + (iz * 2048 + ix) * 4);

            /// The grid values are numpy float32 scalars. A weight that comes from the position is a float64 scalar, so the products
            /// are double; a weight of a clamped coordinate (Python's own 2046.999 or 0) is a Python number, which numpy 2 rounds to
            /// single first and then multiplies in single precision.
            public double Sample(double x, double z)
            {
                double vx = (x + _half) / _spacing, vz = (_half - z) / _spacing;
                if (double.IsNaN(vx) || double.IsNaN(vz)) throw new UnValueError("cannot convert float NaN to integer");
                bool strongX = vx > 0 && vx < 2046.999, strongZ = vz > 0 && vz < 2046.999;   // min(2046.999, max(0, v)) kept the numpy value
                double gx = vx > 0 ? (vx < 2046.999 ? vx : 2046.999) : 0, gz = vz > 0 ? (vz < 2046.999 ? vz : 2046.999) : 0;
                int ix = (int)gx, iz = (int)gz; double fx = gx - ix, fz = gz - iz;
                double Row(int row, out bool single)
                {
                    float a = G(row, ix), b = G(row, ix + 1);
                    if (strongX) { single = false; return (double)a * (1 - fx) + (double)b * fx; }
                    single = true;
                    return (float)((double)(float)((double)a * (float)(1 - fx)) + (float)((double)b * (float)fx));
                }
                double Weigh(double v, bool single, double w, out bool outSingle)
                {
                    if (!single || strongZ) { outSingle = false; return v * w; }
                    outSingle = true; return (float)(v * (float)w);
                }
                double top = Weigh(Row(iz, out bool s0), s0, 1 - fz, out bool t0), bottom = Weigh(Row(iz + 1, out bool s1), s1, fz, out bool t1);
                return t0 && t1 ? (float)(top + bottom) : top + bottom;
            }
        }

        /// seat(x, z, look, sample): the bar's height - the gate's base clear of the highest ground under it (and of the top of a
        /// solid start slab: Slab).
        static double Seat(double x, double z, double[] look, Ground g, List<double[]> slab = null)
        {
            double sx = look[2], sz = -look[0], top = -1e9;
            for (int a = 0; a < 42; a++)
            {
                double across = a == 41 ? 41.0 : a * 2.0 + -41.0;           // np.linspace(-41, 41, 42)
                for (int b = 0; b < 6; b++)
                {
                    double along = b == 5 ? 2.0 : b * (11.0 / 5) + -9.0;    // np.linspace(-9, 2, 6)
                    double px = x + sx * across + look[0] * along, pz = z + sz * across + look[2] * along, v = g.Sample(px, pz);
                    if (v > top) top = v;
                    if (slab != null) foreach (var t in slab) { double h = Above(t, px, pz); if (h > top) top = h; }
                }
            }
            return top + Lift;
        }

        /// MX Unleashed: a level whose gate stands on the source's own concrete start slab ("nat03_start_slab": Racine, Nat03 / Nat22).
        /// The slab is solid scenery, level, and the riders stand on it; the terrain under it is a slot nobody sees. The PS2 disc has it as
        /// one model, the Xbox disc in pieces ("nat03_start_slab_a" .. "_n", solid through "nat03_start_slab_col.col").
        static bool HasSlab(UnIni scene)
        {
            foreach (var obj in scene.Sections)
            {
                if (!UnIni.Lower(obj.Name).StartsWith("model", StringComparison.Ordinal)) continue;
                string slt = UnIni.Lower(UnIni.Strip(obj.Get("slt") ?? ""));
                int at = slt.LastIndexOf("start_slab", StringComparison.Ordinal);
                if (at >= 0 && (at + 10 == slt.Length || at + 12 == slt.Length && slt[at + 10] == '_' && char.IsLetter(slt[at + 11]))) return true;
            }
            return false;
        }

        /// The upward-facing triangles of collision.rxcollision ('RXCO', u32 1, u32 chunks; per chunk u32 vertices, then x y z each)
        /// within reach ft of (x, z): 9 doubles each.
        static List<double[]> Slab(byte[] collision, double x, double z, double reach)
        {
            var o = new List<double[]>();
            if (collision == null || collision.Length < 12 || collision[0] != 'R' || collision[1] != 'X' || collision[2] != 'C' || collision[3] != 'O' || BitConverter.ToInt32(collision, 4) != 1) return o;
            int chunks = BitConverter.ToInt32(collision, 8), p = 12;
            for (int c = 0; c < chunks && p + 4 <= collision.Length; c++)
            {
                int k = BitConverter.ToInt32(collision, p); p += 4;
                for (int i = 0; i + 2 < k && p + 36 <= collision.Length; i += 3, p += 36)
                {
                    var t = new double[9]; for (int j = 0; j < 9; j++) t[j] = BitConverter.ToSingle(collision, p + 4 * j);
                    double ux = t[3] - t[0], uy = t[4] - t[1], uz = t[5] - t[2], vx = t[6] - t[0], vy = t[7] - t[1], vz = t[8] - t[2];
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (n < 1e-9 || Math.Abs(ny) < 0.9 * n) continue;
                    double mx = (t[0] + t[3] + t[6]) / 3 - x, mz = (t[2] + t[5] + t[8]) / 3 - z;
                    if (mx * mx + mz * mz < reach * reach) o.Add(t);
                }
                if (k % 3 != 0) p += (k % 3) * 12;
            }
            return o;
        }

        /// The height of triangle t over (x, z), or -1e9 when (x, z) is not under it.
        static double Above(double[] t, double x, double z)
        {
            double ax = t[3] - t[0], az = t[5] - t[2], bx = t[6] - t[0], bz = t[8] - t[2], px = x - t[0], pz = z - t[2];
            double d = ax * bz - bx * az; if (Math.Abs(d) < 1e-9) return -1e9;
            double u = (px * bz - bx * pz) / d, w = (ax * pz - px * az) / d;
            return u < 0 || w < 0 || u + w > 1 ? -1e9 : t[1] + u * (t[4] - t[1]) + w * (t[7] - t[1]);
        }

        /// How far a model's look vector leaves the horizontal (0 when it has none).
        static double Pitch(UnIniSection obj)
        {
            var l = UnNum.Floats(obj.Get("lookvector", "0,0,1") ?? "0,0,1");
            return l.Length < 3 ? 0 : Math.Abs(l[1]);
        }

        /// Where the start gate's bar stands (level x, z, as Write places it), or null: no gate. UnRace.Assets takes it to keep the
        /// riders behind the bar inside the start chute.
        public static double[] Bar(string sceneText, double cx, double cz, string track, byte[] race)
            => Locate(sceneText, cx, cz, track, race, out double x, out double z, out _, out _) ? new[] { x, z } : null;

        /// Where the bar's hinge line stands (level x, z) and the riding direction (look, unit, y 0), from the scene's gate or the
        /// course's start chute; false when the level has no gate.
        static bool Locate(string sceneText, double cx, double cz, string track, byte[] race, out double x, out double z, out double[] look, out string why)
        {
            x = z = 0; look = null; why = null;
            if (!Races(track) || race == null) return false;
            bool mxu = UnTrackId.IsMxu(track);
            var scn = UnIni.Parse(sceneText, true);
            UnIniSection gate = null, drop = null;
            foreach (var obj in scn.Sections)
            {
                string name = UnIni.Lower(UnIni.Strip(obj.Get("slt") ?? ""));
                if (!UnIni.Lower(obj.Name).StartsWith("model", StringComparison.Ordinal) || !obj.Has("position")) continue;
                int part = GatePart(name, mxu);
                if (part == 1 && gate == null) gate = obj;
                if (part == 2 && (drop == null || mxu && Pitch(obj) < Pitch(drop))) drop = obj;   // (MX Unleashed: of the bars, the one lying flat)
            }
            if (mxu && gate == null) gate = drop;
            if (gate != null)
            {
                var p = UnNum.Floats((drop ?? gate)["position"] ?? throw new UnValueError("Unleashed scene: empty gate position"));
                look = UnNum.Floats(gate.Get("lookvector", "0,0,1") ?? throw new UnValueError("Unleashed scene: empty gate LookVector"));
                if (p.Length < 3 || look.Length < 3) throw new UnValueError("Unleashed scene: the start gate's position or look vector is incomplete");
                look = new[] { look[0], 0.0, look[2] };   // (a longer vector would fail in Python's norm of the same length only; 3 are stored)
                double n = UnNum.Norm3(look[0], look[1], look[2]);
                if (n < .01) return false;
                look[0] /= n; look[1] /= n; look[2] /= n;
                if (mxu && race.Length >= 44 && race[0] == 'R' && race[1] == 'X' && race[2] == 'R' && race[3] == 'A')
                {
                    // MX Unleashed: the model is trusted where the course agrees with it. Some scenes keep a gate far from the start
                    // (Goblin Valley, Waimea: left for the course's own start below), some gates look across the chute (Doha, Foxpark).
                    double sx = BitConverter.ToSingle(race, 20), sz = BitConverter.ToSingle(race, 28), dx = BitConverter.ToSingle(race, 32), dz = BitConverter.ToSingle(race, 40);
                    double dn = UnNum.Norm3(dx, 0, dz);
                    if (UnNum.Norm3(p[0] - cx - sx, 0, p[2] - cz - sz) > MxuGateReach) gate = null;
                    else if (dn > .01 && (look[0] * dx + look[2] * dz) / dn < 0.7) { look[0] = dx / dn; look[2] = dz / dn; }
                }
                if (gate != null) { x = p[0] - cx; z = p[2] - cz; why = "the source gate " + gate["slt"]; return true; }
            }
            if (race.Length < 100 || race[0] != 'R' || race[1] != 'X' || race[2] != 'R' || race[3] != 'A') return false;
            var g = new double[6]; for (int i = 0; i < 6; i++) g[i] = BitConverter.ToSingle(race, 20 + i * 4);
            look = new[] { g[3], 0.0, g[5] };
            double m = UnNum.Norm3(look[0], look[1], look[2]);
            if (m < .01) return false;
            look[0] /= m; look[1] /= m; look[2] /= m;
            x = g[0] + look[0] * 39; z = g[2] + look[2] * 39; why = "no source gate: 39 ft down the start chute";
            return true;
        }

        // MX Unleashed: the source's gates stand on whatever the ground does there (a slope, a hill's side) and their models hide it;
        // Reflex's gate is one level steel frame, so on such ground it stood up to 8 ft clear of the dirt at one end (Nat09).
        // The converter gives it a level pad instead: the terrain under the gate and the riders behind it (Back..Front ft along
        // the riding direction from the bar, Half ft either side: UnGatePad) at one height, eased into the ground around. The
        // height is the median ground of the square around the bar (+-PadWindow ft along, the pad's width across): it cuts as
        // much as it fills on a slope. Seat then finds the pad and the gate stands Lift ft above it.
        const double PadWindow = 20, PadLevel = 0.1;

        /// The pad of an MX Unleashed race level's start gate (source coordinates, as UnTerrain.Sample takes them), or null: no gate,
        /// a PC level (its gates sit on the ground already), a gate on the source's start slab (HasSlab: Seat puts it on the slab), or
        /// the ground under the gate's frame is level within PadLevel ft (most supercross stadiums: a mound behind their gate stays).
        public static UnGatePad Pad(string sceneText, string track, UnTerrain terrain, byte[] race)
        {
            if (!UnTrackId.IsMxu(track) || terrain == null || HasSlab(UnIni.Parse(sceneText, true))) return null;
            if (!Locate(sceneText, terrain.centerX, terrain.centerZ, track, race, out double x, out double z, out double[] look, out _)) return null;
            double ox = x + terrain.centerX, oz = z + terrain.centerZ, dx = look[0], dz = look[2], sx = dz, sz = -dx;
            double At(double across, double along) => terrain.Sample(ox + sx * across + dx * along, oz + sz * across + dz * along);
            double lo = double.MaxValue, hi = double.MinValue;
            for (double a = -41; a <= 41; a += 2)   // (Seat's box: what the gate's frame stands over)
                for (double l = -9; l <= 2; l += 1) { double v = At(a, l); if (v < lo) lo = v; if (v > hi) hi = v; }
            if (hi - lo <= PadLevel) return null;
            var window = new List<double>();
            for (double a = -UnGatePad.Half; a <= UnGatePad.Half; a += 4)
                for (double l = -PadWindow; l <= PadWindow; l += 2) window.Add(At(a, l));
            window.Sort();
            int k = window.Count;
            double height = k % 2 == 1 ? window[k / 2] : (window[k / 2 - 1] + window[k / 2]) / 2;
            return new UnGatePad(ox, oz, dx, dz, height, lo, hi);
        }

        /// write(folder, scene_text, center, track): the report entry (level.json "start_gate"), or null; file = startgate.rxgate or null.
        /// collision: the level's collision.rxcollision (MX Unleashed: a gate on the source's start slab stands on its top).
        public static JObj Write(string sceneText, double cx, double cz, string track, byte[] terrainRxheight, byte[] race, out byte[] file, byte[] collision = null)
        {
            file = null;
            if (!Locate(sceneText, cx, cz, track, race, out double x, out double z, out double[] look, out string why)) return null;
            var slab = UnTrackId.IsMxu(track) && HasSlab(UnIni.Parse(sceneText, true)) ? Slab(collision, x, z, 80) : null;
            double[] at = { x, Seat(x, z, look, new Ground(terrainRxheight), slab), z };
            if (slab != null && slab.Count > 0) why += " on the source's start slab";
            foreach (double v in at) if (!UnNum.Finite(v)) throw new UnValueError("Invalid start gate position");
            file = new byte[32]; file[0] = (byte)'R'; file[1] = (byte)'X'; file[2] = (byte)'S'; file[3] = (byte)'G'; UnNum.PutI32(file, 4, 1);
            UnNum.PutF32(file, 8, at[0]); UnNum.PutF32(file, 12, at[1]); UnNum.PutF32(file, 16, at[2]); UnNum.PutF32(file, 20, look[0]); UnNum.PutF32(file, 24, 0); UnNum.PutF32(file, 28, look[2]);
            // x and z are numpy float64 scalars in the reference (round = rint(x * 100) / 100); the height is a Python float
            var position = new List<object> { UnNum.NpRound(at[0], 2), UnJson.Round(at[1], 2), UnNum.NpRound(at[2], 2) };
            return new JObj().Set("position", position).Set("direction", new List<object> { UnJson.Round(look[0], 4), UnJson.Round(look[2], 4) }).Set("source", why);
        }
    }

    /// A level pad for the start gate in the terrain (UnStartGate.Pad): UnTerrain.Sample lays it over the source's ground.
    public sealed class UnGatePad
    {
        /// The flat part: ft along the riding direction from the bar (the gate's frame and the riders in its slots), ft either side;
        /// the ease into the ground around it: Blend ft where the pad fills, CutBlend where it cuts into higher ground (a short bank,
        /// which keeps the rocks and posts beside a start on their ground).
        public const double Back = -14, Front = 4, Half = 44, Blend = 15, CutBlend = 8;
        /// The bar's hinge (source x, z), the riding direction (unit), the pad's height; the ground's lowest and highest under the gate's
        /// frame before.
        public readonly double x, z, dx, dz, height, groundLow, groundHigh;
        public UnGatePad(double x, double z, double dx, double dz, double height, double groundLow, double groundHigh)
        { this.x = x; this.z = z; this.dx = dx; this.dz = dz; this.height = height; this.groundLow = groundLow; this.groundHigh = groundHigh; }

        /// The ground at (px, pz) with the pad: the pad's height on it, eased (smoothstep) into the source ground within Blend ft
        /// (CutBlend where the ground is higher than the pad).
        public double Apply(double px, double pz, double ground)
        {
            double rx = px - x, rz = pz - z;
            if (rx * rx + rz * rz > 120 * 120) return ground;
            double along = rx * dx + rz * dz, across = Math.Abs(rx * dz - rz * dx), blend = ground > height ? CutBlend : Blend;
            double ea = along < Back ? Back - along : along > Front ? along - Front : 0, ec = across > Half ? across - Half : 0;
            if (ea >= blend || ec >= blend) return ground;
            double d = Math.Sqrt(ea * ea + ec * ec);
            if (d >= blend) return ground;
            double t = d / blend, w = 1 - t * t * (3 - 2 * t);
            return ground + w * (height - ground);
        }
    }
}
