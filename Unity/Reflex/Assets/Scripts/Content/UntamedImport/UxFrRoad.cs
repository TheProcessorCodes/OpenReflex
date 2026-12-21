// MX vs ATV Untamed converter: the road vehicles of a free ride world past the world's edge, and their wheels (issue #58 findings 2
// and 3, 2026-11-21). Reached only from UxFrLife on a free ride world with mesh ground; every other build never comes here.
//
// Finding 3, the far road. Untamed's car roads (animation splines) run out of the world onto the distant end-of-world models (kept, drawn
// only: --keep-far-scenery). Measured on Del Sol: outside the ground the spline's own key heights follow the far model's surface within
// 2.9 ft (0.0 .. 0.1 ft near the world's edge); the far model overlaps the last 150 ft of the ground, lying 0.8 .. 1.1 ft over it and fading
// in through its vertex colour (red / green 0 at its inner edge, 255 from about 100 ft further out), and the ground's own edge dips 5 .. 8 ft
// under it. The core stands a stop-logic vehicle on the mesh ground wherever it finds some, so a car sank 1 ft into the far model over the
// overlap, dropped 5 .. 8 ft at the ground's edge and popped up to the spline's height where the ground ends.
//   FarSurface   the far models' triangles in the game's frame, with the fade
//   Road         per position key of a spline: the height of the surface that is SEEN there (the far model where there is no ground; the
//                ground raised by the fade share of the far model's height over it where both are), and the runs of keys it holds for.
//                UxFrLife writes those heights into the shipped spline and names the runs to the core as spline times ("FarRoadFromN" /
//                "FarRoadToN"); inside a run the core keeps the spline's height (build_scene_anim_untamed.c). Keys with ground and no far
//                model keep Untamed's values: the core stands the vehicle on the ground there, as before.
// Finding 2, the wheels. A car's Untamed model keeps its wheels as nodes (VehicleWheel_FR / FL / BR / BL, the tyre and rim bound to each,
// modelled about the node's origin with the axle along the node's x). UxFrLife drew the mesh stage's baked rigid copy, cut into cells.
//   WheelModels  a moving stop-logic vehicle whose model has such nodes is drawn from the node-kept copy UxFrAnim ships (one entity
//                instead of the cells) and gets "WheelRadius" (ft, measured from the wheel's vertices and its node's scale); the core
//                turns the wheel nodes by the distance driven over that radius.
using System;
using System.Collections.Generic;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrRoad
    {
        public const int MAX_RUNS = 6;                  // source runs kept per spline (a turned copy may cut one in two: the core reads 8)
        public const string WHEEL_NODE = "VehicleWheel";
        /// A far model more than this over the ground under it does not cover the road (Del Sol's lies 0.8 .. 1.1 ft over the ground, 8 ft
        /// over the ground's own dipping edge).
        public const double FAR_OVER_GROUND_FT = 12.0;

        // ------------------------------------------------------------------------------------------------ Untamed surface groups
        /// One group of an Untamed (Xbox v4, big-endian) surface: its vertex positions (x, y, z per vertex), the red byte of its vertex
        /// colour (null: no colour) and its triangle-strip indices.
        public sealed class Group { public double[] pos; public byte[] red; public int[] strip; }
        public static List<Group> Groups(byte[] s)
        {
            UxBin.Require(s.Length >= 16 && UxBin.U32BE(s, 0) == 0x99bbcc00u && UxBin.U32BE(s, 4) == 4, "not an Untamed v4 surface");
            int count = (int)UxBin.U32BE(s, 8);
            long cursor = 12 + (long)count * 352 + 4;
            var o = new List<Group>();
            for (int g = 0; g < count; g++)
            {
                int q = 12 + g * 352;
                uint flags = UxBin.U32BE(s, q + 12), nv = UxBin.U32BE(s, q + 20), ib = UxBin.U32BE(s, q + 24), vb = UxBin.U32BE(s, q + 4 * 68);
                uint pal = (flags & 0xffff0000u) == 0x30000u ? UxBin.U32BE(s, q + 4 * 84) : 0;
                UxBin.Require(nv > 0 && vb % nv == 0 && cursor + pal + ib + vb <= s.Length, "surface group " + g + ": buffers");
                int stride = (int)(vb / nv), poff = -1, coff = -1;
                for (int dd = 0; dd < 20; dd++)
                {
                    int at = q + 28 + dd * 12;
                    if (UxBin.U16BE(s, at) == 255) break;
                    int offset = UxBin.U16BE(s, at + 2); uint typ = UxBin.U32BE(s, at + 4); int usage = s[at + 9], index = s[at + 10];
                    if (usage == 0 && index == 0 && typ == 0x1a2360u) poff = offset;        // POSITION, FLOAT16_4
                    if (usage == 10 && index == 0 && typ == 0x182886u) coff = offset;       // COLOR, D3DCOLOR (bytes A R G B)
                }
                cursor += pal;
                var gr = new Group { strip = new int[ib / 2] };
                for (int k = 0; k < gr.strip.Length; k++) gr.strip[k] = UxBin.U16BE(s, (int)cursor + 2 * k);
                cursor += ib;
                if (poff >= 0)
                {
                    gr.pos = new double[3 * nv]; if (coff >= 0) gr.red = new byte[nv];
                    for (int v = 0; v < nv; v++)
                    {
                        int at = (int)cursor + v * stride;
                        for (int k = 0; k < 3; k++) gr.pos[3 * v + k] = UxNp.HalfToFloat(UxBin.U16BE(s, at + poff + 2 * k));
                        if (coff >= 0) gr.red[v] = s[at + coff + 1];
                    }
                }
                cursor += vb;
                o.Add(gr);
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------------ the far models' surface
        public sealed class FarSurface
        {
            const double CELL = 64.0;
            readonly List<double[]> _tris = new List<double[]>();       // x, y, z, fade of three corners
            readonly Dictionary<long, List<int>> _grid = new Dictionary<long, List<int>>();
            public int Triangles => _tris.Count;
            public readonly List<object> models = new List<object>();
            static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

            /// The triangles of one far model (its Untamed surface) placed by m16 (row vectors, the game's frame).
            public void Add(string name, byte[] surface, double[] m)
            {
                int before = _tris.Count; bool colour = false;
                foreach (var g in Groups(surface))
                {
                    if (g.pos == null) continue;
                    int nv = g.pos.Length / 3; var w = new double[4 * nv];
                    for (int v = 0; v < nv; v++)
                    {
                        double x = g.pos[3 * v], y = g.pos[3 * v + 1], z = g.pos[3 * v + 2];
                        w[4 * v] = x * m[0] + y * m[4] + z * m[8] + m[12];
                        w[4 * v + 1] = x * m[1] + y * m[5] + z * m[9] + m[13];
                        w[4 * v + 2] = x * m[2] + y * m[6] + z * m[10] + m[14];
                        w[4 * v + 3] = g.red != null ? g.red[v] / 255.0 : 1.0;
                    }
                    if (g.red != null) colour = true;
                    for (int k = 0; k + 2 < g.strip.Length; k++)
                    {
                        int a = g.strip[k], b = g.strip[k + 1], c = g.strip[k + 2];
                        if (a == b || b == c || a == c || a >= nv || b >= nv || c >= nv) continue;
                        var t = new double[12];
                        Array.Copy(w, 4 * a, t, 0, 4); Array.Copy(w, 4 * b, t, 4, 4); Array.Copy(w, 4 * c, t, 8, 4);
                        double det = (t[6] - t[10]) * (t[0] - t[8]) + (t[8] - t[4]) * (t[2] - t[10]);
                        if (Math.Abs(det) < 1e-6) continue;                                 // on edge seen from above
                        int id = _tris.Count; _tris.Add(t);
                        int x0 = (int)Math.Floor(Math.Min(t[0], Math.Min(t[4], t[8])) / CELL), x1 = (int)Math.Floor(Math.Max(t[0], Math.Max(t[4], t[8])) / CELL);
                        int z0 = (int)Math.Floor(Math.Min(t[2], Math.Min(t[6], t[10])) / CELL), z1 = (int)Math.Floor(Math.Max(t[2], Math.Max(t[6], t[10])) / CELL);
                        for (int cx = x0; cx <= x1; cx++)
                            for (int cz = z0; cz <= z1; cz++)
                            {
                                long key = Key(cx, cz);
                                if (!_grid.TryGetValue(key, out var l)) _grid[key] = l = new List<int>();
                                l.Add(id);
                            }
                    }
                }
                models.Add(new JObj().Set("model", name).Set("triangles", (long)(_tris.Count - before)).Set("fade", colour ? "vertex colour (red)" : "none: 1"));
            }

            /// The far surface over (x, z) nearest the height `near` (NaN: the highest): its height and fade (0 .. 1).
            public bool At(double x, double z, double near, out double y, out double fade)
            {
                y = 0; fade = 0; bool hit = false; double best = double.MaxValue;
                if (!_grid.TryGetValue(Key((int)Math.Floor(x / CELL), (int)Math.Floor(z / CELL)), out var l)) return false;
                foreach (int id in l)
                {
                    var t = _tris[id];
                    double det = (t[6] - t[10]) * (t[0] - t[8]) + (t[8] - t[4]) * (t[2] - t[10]);
                    double u = ((t[6] - t[10]) * (x - t[8]) + (t[8] - t[4]) * (z - t[10])) / det;
                    double v = ((t[10] - t[2]) * (x - t[8]) + (t[0] - t[8]) * (z - t[10])) / det, w = 1 - u - v;
                    if (u < -1e-6 || v < -1e-6 || w < -1e-6) continue;
                    double hy = u * t[1] + v * t[5] + w * t[9], d = double.IsNaN(near) ? -hy : Math.Abs(hy - near);
                    if (d < best) { best = d; y = hy; fade = Math.Max(0.0, Math.Min(1.0, u * t[3] + v * t[7] + w * t[11])); hit = true; }
                }
                return hit;
            }
        }

        // ------------------------------------------------------------------------------------------------ the road over the far models
        /// What Road found for one spline: per source key of its first position track the height to write (NaN: Untamed's own), the keys
        /// of a far run, the keys' times.
        public sealed class Baked { public double[] y; public bool[] far; public double[] time; public JObj rec; }

        /// The first position track of an Untamed animation spline (big endian, version 11): the keys' times and places.
        public static void Keys(byte[] d, out double[] time, out double[] xyz)
        {
            int o = 8;
            uint U() { uint v = UxBin.U32BE(d, o); o += 4; return v; }
            U(); uint names = U();
            for (uint i = 0; i < names; i++) { int len = (int)U(); o += len; }
            o += 12;
            uint nPos = U(); U();
            o += 24;
            if (nPos < 1) { time = new double[0]; xyz = new double[0]; return; }
            uint pc = U(); U();
            time = new double[pc]; xyz = new double[3 * pc];
            for (int k = 0; k < pc; k++)
            {
                time[k] = UxBin.F32BE(d, o + 16 * k);
                for (int c = 0; c < 3; c++) xyz[3 * k + c] = UxBin.F32BE(d, o + 16 * k + 4 + 4 * c);
            }
        }

        /// The seen surface under the keys of a spline (moved by dx, lift, dz into the game's frame). ground(x, z): the ground grid, NaN
        /// where there is none.
        public static Baked Road(byte[] spline, double dx, double lift, double dz, Func<double, double, double> ground, FarSurface far)
        {
            Keys(spline, out double[] time, out double[] p);
            int n = time.Length;
            var b = new Baked { y = new double[n], far = new bool[n], time = time, rec = new JObj() };
            long noGround = 0, both = 0; double moved = 0, most = 0;
            for (int k = 0; k < n; k++)
            {
                double x = p[3 * k] + dx, y0 = p[3 * k + 1] + lift, z = p[3 * k + 2] + dz, g = ground(x, z);
                b.y[k] = double.NaN;
                if (!far.At(x, z, double.IsNaN(g) ? y0 : g, out double fy, out double fade)) continue;
                if (!double.IsNaN(g) && fy - g > FAR_OVER_GROUND_FT) continue;      // a far model high over the ground is not the road's cover
                double y = double.IsNaN(g) ? fy : g + fade * Math.Max(0.0, fy - g);
                b.y[k] = y; b.far[k] = true;
                if (double.IsNaN(g)) noGround++; else both++;
                moved += Math.Abs(y - y0); most = Math.Max(most, Math.Abs(y - y0));
            }
            // the runs (the loop's last key is its first again): the MAX_RUNS longest stay, the others go back to Untamed's values
            var runs = new List<(int from, int len)>();
            for (int k = 0; k < n;)
            {
                if (!b.far[k]) { k++; continue; }
                int e = k; while (e < n && b.far[e]) e++;
                runs.Add((k, e - k)); k = e;
            }
            long dropped = 0;
            if (runs.Count > MAX_RUNS)
            {
                var byLen = new List<(int from, int len)>(runs); byLen.Sort((u, v) => v.len != u.len ? v.len.CompareTo(u.len) : u.from.CompareTo(v.from));
                for (int i = MAX_RUNS; i < byLen.Count; i++) { dropped++; for (int k = byLen[i].from; k < byLen[i].from + byLen[i].len; k++) { b.far[k] = false; b.y[k] = double.NaN; } }
            }
            long kept = 0; foreach (bool f in b.far) if (f) kept++;
            b.rec.Set("keys", (long)n).Set("far_keys", kept).Set("far_keys_without_ground", noGround).Set("far_keys_over_ground", both).Set("runs", (long)Math.Min(runs.Count, MAX_RUNS))
                .Set("runs_dropped", dropped).Set("mean_height_change_ft", kept + dropped > 0 ? Math.Round(moved / (noGround + both), 2) : 0.0).Set("largest_height_change_ft", Math.Round(most, 2));
            return b;
        }

        /// The far runs of a (turned) copy of the spline as spline times: key k of the copy holds source key turn(k).
        public static List<(double from, double to)> Runs(Baked b, Func<int, int> turn)
        {
            var o = new List<(double, double)>(); int n = b.time.Length;
            for (int k = 0; k < n;)
            {
                if (!b.far[turn(k)]) { k++; continue; }
                int e = k; while (e + 1 < n && b.far[turn(e + 1)]) e++;
                if (e > k) o.Add((b.time[k], b.time[e]));
                k = e + 1;
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------------ wheels
        /// The wheel nodes of an Untamed model (names starting WHEEL_NODE) and the radius of the wheels (ft): the largest reach of the
        /// vertices bound to a wheel node across its axle (the node's x), times the node's scale. null when the model has no wheel
        /// node; why: when it has but cannot be used.
        public static JObj Wheels(byte[] model, byte[] surface, out string why)
        {
            why = null;
            if (model.Length < 172 || UxBin.U32BE(model, 0) != 0x88aabb00u || UxBin.U32BE(model, 4) != 4) return null;
            int count = (int)UxBin.U32BE(model, 12), namesSize = (int)UxBin.U32BE(model, 16), lods = (int)UxBin.U32BE(model, 20), binds = (int)UxBin.U32BE(model, 28);
            int pMat = 172, pRec = 172 + count * 64, pNames = 172 + count * 108, pBinds = pNames + namesSize + lods * 12;
            var wheel = new Dictionary<int, string>();
            for (int i = 1; i < count; i++)
            {
                int no = (int)UxBin.U32BE(model, pRec + 44 * i);
                string nm = UxBin.CStr(model, pNames + no, namesSize - no);
                if (nm.StartsWith(WHEEL_NODE, StringComparison.OrdinalIgnoreCase)) wheel[i] = nm;
            }
            if (wheel.Count == 0) return null;
            if (UxBin.U32BE(model, 8) != 0) { why = "a skinned model"; return null; }
            var groups = Groups(surface);
            double radius = 0, axle = 0, bottom = double.MaxValue; var names = new List<object>();
            double fz = 0, bz = 0; int fn = 0, bn = 0;      // the front (..._F*) and back (..._B*) wheel nodes' mean z in the model
            foreach (var kv in wheel)
            {
                int m = pMat + 64 * kv.Key;
                string tail = kv.Value.Substring(WHEEL_NODE.Length).TrimStart('_');
                if (tail.StartsWith("F", StringComparison.OrdinalIgnoreCase)) { fz += UxBin.F32BE(model, m + 56); fn++; }
                else if (tail.StartsWith("B", StringComparison.OrdinalIgnoreCase)) { bz += UxBin.F32BE(model, m + 56); bn++; }
                double sy = 0, sz = 0;
                for (int c = 0; c < 3; c++) { double a = UxBin.F32BE(model, m + 16 + 4 * c), b2 = UxBin.F32BE(model, m + 32 + 4 * c); sy += a * a; sz += b2 * b2; }
                double scale = Math.Sqrt(Math.Max(sy, sz));
                for (int bi = 0; bi < binds; bi++)
                {
                    if ((int)UxBin.U32BE(model, pBinds + 20 * bi + 8) != kv.Key) continue;
                    int gi = (int)UxBin.U32BE(model, pBinds + 20 * bi + 4);
                    if (gi < 0 || gi >= groups.Count || groups[gi].pos == null) continue;
                    var p = groups[gi].pos;
                    for (int v = 0; v < p.Length / 3; v++)
                    {
                        radius = Math.Max(radius, Math.Sqrt(p[3 * v + 1] * p[3 * v + 1] + p[3 * v + 2] * p[3 * v + 2]) * scale);
                        // the vertex's height in the model (the wheel node hangs on the root: its local matrix, row vectors)
                        bottom = Math.Min(bottom, p[3 * v] * UxBin.F32BE(model, m + 4) + p[3 * v + 1] * UxBin.F32BE(model, m + 20) + p[3 * v + 2] * UxBin.F32BE(model, m + 36) + UxBin.F32BE(model, m + 52));
                        axle = Math.Max(axle, Math.Abs(p[3 * v]) * scale);
                    }
                }
                names.Add(kv.Value);
            }
            if (!(radius > 0.2)) { why = "no vertices bound to its wheel nodes"; return null; }
            if (axle > radius) { why = "its wheels are wider than they are tall (the axle is not the node's x)"; return null; }
            // lift_ft: how far the tyres reach under the model's origin (0 when they do not): the vehicle stands that much over the surface
            // front_minus_z: the model's front faces -z (its front wheels behind its back ones)
            return new JObj().Set("nodes", names).Set("radius_ft", Math.Round(radius, 3)).Set("half_width_ft", Math.Round(axle, 3))
                .Set("lift_ft", bottom < 0 && bottom > -10 ? Math.Round(-bottom, 3) : 0.0).Set("front_minus_z", fn > 0 && bn > 0 && fz / fn < bz / bn);
        }

        /// How far the tyres of an Untamed vehicle model reach under its origin (ft; 0: no wheel nodes, or they do not): a parked
        /// vehicle is raised by it (UxFrLife.SplineEntities), a moving one by the core (WheelLift).
        public static double TyreLift(UxDiscLevel disc, string model, string surface, CancellationToken cancel = default)
        {
            try
            {
                if (string.IsNullOrEmpty(model) || !disc.HasExtract(model, "model") || !disc.HasExtract(surface ?? model, "surface")) return 0;
                var w = Wheels(disc.ReadExtract(model, "model", cancel), disc.ReadExtract(surface ?? model, "surface", cancel), out _);
                return w != null ? UxJson.Num(w.Get("lift_ft")) : 0;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return 0; }
        }

        static UxElem FloatProp(string name, double v)
        {
            var b = new byte[4]; UxBin.PutF32(b, 0, (float)v);
            return new UxElem("RSData", new List<UxAttr> { UxAttr.I32("version", 1), new UxAttr("namespace", UxCommon.NS_PREFIX + "FloatRSData"), new UxAttr("name", name) }, 0, 0, null,
                new List<UxElem> { new UxElem("Float", null, 5, 1, b) });
        }
        public static void AddRuns(UxElem rs, List<(double from, double to)> runs)
        {
            for (int i = 0; i < runs.Count && i < 8; i++)
            {
                rs.children.Add(FloatProp("FarRoadFrom" + (i + 1), runs[i].from));
                rs.children.Add(FloatProp("FarRoadTo" + (i + 1), runs[i].to));
            }
        }
        static long ElemId(UxElem e)
        {
            foreach (var a in e.attrs) if (a.name == "entityId" && a.raw != null && a.raw.Length >= 4) return UxBin.U32LE(a.raw, 0);
            return -1;
        }
        static void SetAttr(UxElem e, string name, string value)
        {
            foreach (var a in e.attrs) if (a.name == name) { a.type = 1; a.str = value; a.raw = null; return; }
            throw new UxException("UxFrRoad: attr " + name + " not on " + e.tag);
        }

        /// After UxFrAnim.Build: every moving stop-logic vehicle of splineRec (UxFrLife.SplineEntities' record) whose Untamed model has
        /// wheel nodes and whose node-kept copy was shipped (shipped(name, type), UxFrAnim.Shipped) becomes ONE entity on that copy: the
        /// first cell's element is replaced (same id, same class and spline properties, + WheelRadius), the other cells' are removed.
        /// A vehicle it cannot do this for stays on its rigid cells, with the reason in its record ("wheels").
        public static void WheelModels(UxDiscLevel disc, UxLevelRow lv, double lift, JObj levelDoc, UxEntities.Prototypes protos, IList<List<UxElem>> lists, List<object> splineRec,
            Func<string, string, string> shipped, CancellationToken cancel = default, IReadOnlyDictionary<string, string> materialMap = null)
        {
            if (splineRec == null) return;
            var (sx, sz) = UxCommon.SrcShift(lv);
            var src = new Dictionary<long, JObj>();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities"))) { var e = (JObj)eo; if (e.Get("id") != null) src[UxJson.Int(e.Get("id"))] = e; }
            var matName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if ((levelDoc.Get("closure") as JObj)?.Get("material") is JObj mc) foreach (var kv in mc.items) if (!matName.ContainsKey(kv.Key)) matName[kv.Key] = kv.Key;
            var wheelsOf = new Dictionary<string, (JObj w, string why)>(StringComparer.OrdinalIgnoreCase);
            foreach (object ro in splineRec)
            {
                cancel.ThrowIfCancellationRequested();
                var r = ro as JObj;
                if (r == null || (r.Get("made") as string) != "spline" || (r.Get("untamed_type") as string) != UxFrBehave.STOP_TYPE) continue;
                if (!(r.Get("ids") is List<object> ids) || ids.Count == 0 || !(r.Get("untamed_id") is long uid) || !src.TryGetValue(uid, out var e)) continue;
                string model = r.Get("model") as string;
                var props = e.Get("props") as JObj;
                if (string.IsNullOrEmpty(model) || props == null) continue;
                if (!wheelsOf.TryGetValue(model, out var wh))
                {
                    string surface = (props.Get("SurfaceAsset") as JObj)?.Get("asset") as string ?? model;
                    JObj w = null; string why = null;
                    try { if (disc.HasExtract(model, "model") && disc.HasExtract(surface, "surface")) w = Wheels(disc.ReadExtract(model, "model", cancel), disc.ReadExtract(surface, "surface", cancel), out why); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { why = ex.Message; }
                    wheelsOf[model] = wh = (w, why);
                }
                if (wh.w == null) { if (wh.why != null) r.Set("wheels", "not turned: " + wh.why); continue; }
                string mname = shipped(model, "model"), sname = shipped(model, "surface");
                if (mname == null || sname == null) { r.Set("wheels", "not turned: the node-kept copy of " + model + " was not shipped (UxFrAnim)"); continue; }
                // the cells' elements
                var at = new List<(List<UxElem> list, int i)>();
                foreach (object io in ids)
                {
                    long id = UxJson.Int(io);
                    foreach (var list in lists) for (int i = 0; i < list.Count; i++) if (ElemId(list[i]) == id) at.Add((list, i));
                }
                if (at.Count != ids.Count) { r.Set("wheels", "not turned: " + (ids.Count - at.Count) + " of its elements were not found"); continue; }
                var mats = new List<object>(); string missing = null;
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll)
                {
                    string mn = (m as JObj)?.Get("asset") as string ?? "";
                    if (matName.TryGetValue(mn, out string have)) mn = have; else missing = missing ?? mn;
                    // the cells' lists were re-pointed by --material-map / --glass-map before this (UxBuildTrack.MaterialMap): the new list
                    // takes the same base material (issue #60: Greenfield's combine and truck glass, Combine_Glass / OldtruckGlass, else unresolved)
                    if (materialMap != null && materialMap.TryGetValue(mn, out string mapped)) mn = mapped;
                    mats.Add(new JObj().Set("asset", mn).Set("type", "material"));
                }
                if (missing != null) { r.Set("wheels", "not turned: its material " + missing + " is not in the level's material closure"); continue; }
                double[] m16 = null;
                if (e.Get("matrix") is List<object> ml16 && ml16.Count == 16) { m16 = new double[16]; for (int i = 0; i < 16; i++) m16[i] = UxJson.Num(ml16[i]); }
                if (m16 == null) { r.Set("wheels", "not turned: no matrix"); continue; }
                var first = at[0];
                var oldRs = first.list[first.i].children[0];
                var sp = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", new JObj().Set("asset", mname).Set("type", "model")).Set("SurfaceAsset", new JObj().Set("asset", sname).Set("type", "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                var spec = new UxEntities.Spec { id = UxJson.Int(ids[0]), name = e.Get("name") as string ?? model, type = "ModelRSData", subscene = first.list == lists[0] ? "Base" : "FreeRide",
                    matrix = UxEntities.Lifted(m16, new[] { sx, 0.0, sz }, lift), props = sp };
                UxElem el;
                try { el = UxEntities.SpecToElem(spec, protos); }
                catch (UxException ex) { r.Set("wheels", "not turned: element: " + ex.Message); continue; }
                var rs = el.children[0];
                SetAttr(rs, "namespace", (string)oldRs.Attr("namespace"));
                var have0 = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in rs.children) have0.Add(c.Attr("name") as string ?? "");
                foreach (var c in oldRs.children)
                {   // the spline, stop and far road properties UxFrLife wrote on the cell
                    string cn = c.Attr("name") as string ?? "";
                    if (!have0.Contains(cn)) rs.children.Add(c);
                }
                double radius = UxJson.Num(wh.w.Get("radius_ft"));
                // issue #60: the core turns a wheel with its top toward the model's +z (ut_wheels_turn). A model whose front faces -z would roll
                // its wheels backward: Greenfield's combine (front wheels at z -6.4, back at +9.7), the only one of the 53 moving vehicles on the
                // ten worlds. Its wheels stand (no WheelRadius; WheelLift still puts its tyres on the ground), as its own LoopingAnimation
                // Combine_ARM holds them in their bind pose
                bool turn = !(wh.w.Get("front_minus_z") is bool fmz && fmz);
                if (turn) rs.children.Add(FloatProp("WheelRadius", radius));
                double wlift = UxJson.Num(wh.w.Get("lift_ft"));
                if (wlift > 0) rs.children.Add(FloatProp("WheelLift", wlift));
                // issue #60 finding 1: its Untamed LoopingAnimation, a node animation of this copy that UxFrAnim.Build converted (Greenfield's combine:
                // Combine_ARM turns the reel). The core plays it as the original does: 006ba690 sets the motion when the name is not Editor_Default,
                // and the stop logic samples it with its clip step, so it runs while the vehicle drives and stands while it stands
                string loop = (props.Get("LoopingAnimation") as JObj)?.Get("asset") as string;
                string lname = string.IsNullOrEmpty(loop) || string.Equals(loop, "Editor_Default", StringComparison.OrdinalIgnoreCase) ? null : shipped(loop, "anim");
                if (lname != null)
                    foreach (var c in rs.children)
                        if ((c.Attr("name") as string) == "LoopingAnimation" && c.children.Count > 0) SetAttr(c.children[0], "name", lname);
                first.list[first.i] = el;
                var gone = new HashSet<long>(); for (int i = 1; i < ids.Count; i++) gone.Add(UxJson.Int(ids[i]));
                foreach (var list in lists) list.RemoveAll(x => gone.Contains(ElemId(x)));
                r.Set("ids", new List<object> { ids[0] }).Set("cells_removed", (long)gone.Count).Set("model_asset", mname)
                    .Set("wheels", new JObj().Set("nodes", wh.w.Get("nodes")).Set("radius_ft", radius).Set("half_width_ft", wh.w.Get("half_width_ft")).Set("lift_ft", wlift)
                        .Set("how", turn ? "the node-kept copy of the model (UxFrAnim), one entity; the core turns the wheel nodes by the distance driven / WheelRadius"
                            : "the node-kept copy of the model (UxFrAnim), one entity; its wheels stand: the model's front faces -z and the core's wheel turn assumes +z"));
                if (lname != null)
                {
                    r.items.RemoveAll(kv => kv.Key == "node_anim_not_played");
                    r.Set("node_anim", loop + " plays on the node-kept copy (shipped as " + lname + ")");
                }
            }
        }

        /// Issue #61 finding 8, after UxFrAnim.Build: every moving spline-loop entity of splineRec (AnimEntitySplineAnimLoop, UxFrLife.SplineTypes[0])
        /// whose Untamed LoopingAnimation UxFrAnim converted for its node-kept copy (shipped(loop, "splineloop"): a node animation that moves,
        /// every node it drives on the copy; Sutherlin Valley's boats and biplane) becomes ONE entity on that copy playing it, as WheelModels
        /// does for the stop-logic vehicles: the first cell's element is replaced (same id, same class and spline properties, LoopingAnimation
        /// the converted anim), the other cells' are removed. The core plays it as the original does: AnimEntitySplineAnimLoop::vf5 (006ba690)
        /// sets the motion when its name is not Editor_Default, and the spline job (006bb010) samples it every update at LoopingSpeed.
        public static void LoopModels(UxLevelRow lv, double lift, JObj levelDoc, UxEntities.Prototypes protos, IList<List<UxElem>> lists, List<object> splineRec,
            Func<string, string, string> shipped, CancellationToken cancel = default, IReadOnlyDictionary<string, string> materialMap = null)
        {
            if (splineRec == null) return;
            var (sx, sz) = UxCommon.SrcShift(lv);
            var src = new Dictionary<long, JObj>();
            foreach (object eo in UxJson.Arr(levelDoc.Get("entities"))) { var e = (JObj)eo; if (e.Get("id") != null) src[UxJson.Int(e.Get("id"))] = e; }
            var matName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if ((levelDoc.Get("closure") as JObj)?.Get("material") is JObj mc) foreach (var kv in mc.items) if (!matName.ContainsKey(kv.Key)) matName[kv.Key] = kv.Key;
            foreach (object ro in splineRec)
            {
                cancel.ThrowIfCancellationRequested();
                var r = ro as JObj;
                if (r == null || (r.Get("made") as string) != "spline" || (r.Get("untamed_type") as string) != UxFrLife.SplineTypes[0]) continue;
                if (!(r.Get("ids") is List<object> ids) || ids.Count == 0 || !(r.Get("untamed_id") is long uid) || !src.TryGetValue(uid, out var e)) continue;
                var props = e.Get("props") as JObj;
                string model = r.Get("model") as string, loop = (props?.Get("LoopingAnimation") as JObj)?.Get("asset") as string;
                if (string.IsNullOrEmpty(model) || string.IsNullOrEmpty(loop)) continue;
                string lname = shipped(loop, "splineloop");
                if (lname == null) continue;                                       // not converted for a spline (UxFrAnim's spline_loops record says why)
                string mname = shipped(model, "model"), sname = shipped(model, "surface");
                if (mname == null || sname == null) { r.Set("node_anim", "not played: the node-kept copy of " + model + " was not shipped (UxFrAnim)"); continue; }
                var at = new List<(List<UxElem> list, int i)>();
                foreach (object io in ids)
                {
                    long id = UxJson.Int(io);
                    foreach (var list in lists) for (int i = 0; i < list.Count; i++) if (ElemId(list[i]) == id) at.Add((list, i));
                }
                if (at.Count != ids.Count) { r.Set("node_anim", "not played: " + (ids.Count - at.Count) + " of its elements were not found"); continue; }
                var mats = new List<object>(); string missing = null;
                if (props.Get("MaterialList") is List<object> mll) foreach (object m in mll)
                {
                    string mn = (m as JObj)?.Get("asset") as string ?? "";
                    if (matName.TryGetValue(mn, out string have)) mn = have; else missing = missing ?? mn;
                    if (materialMap != null && materialMap.TryGetValue(mn, out string mapped)) mn = mapped;     // as WheelModels (the cells' lists were re-pointed)
                    mats.Add(new JObj().Set("asset", mn).Set("type", "material"));
                }
                if (missing != null) { r.Set("node_anim", "not played: its material " + missing + " is not in the level's material closure"); continue; }
                double[] m16 = null;
                if (e.Get("matrix") is List<object> ml16 && ml16.Count == 16) { m16 = new double[16]; for (int i = 0; i < 16; i++) m16[i] = UxJson.Num(ml16[i]); }
                if (m16 == null) { r.Set("node_anim", "not played: no matrix"); continue; }
                var first = at[0];
                var oldRs = first.list[first.i].children[0];
                var sp = new JObj().Set("EnableTick", 1L).Set("ExportName", 0L).Set("RenderIntoStaticShadow", 0L).Set("RenderIntoVolumeShadow", 0L)
                    .Set("ModelAsset", new JObj().Set("asset", mname).Set("type", "model")).Set("SurfaceAsset", new JObj().Set("asset", sname).Set("type", "surface")).Set("MaterialList", mats)
                    .Set("AlwaysVisible", 0L).Set("CastsShadow", 0L).Set("GroupNumber", 0L).Set("LockScale", 0L);
                var spec = new UxEntities.Spec { id = UxJson.Int(ids[0]), name = e.Get("name") as string ?? model, type = "ModelRSData", subscene = first.list == lists[0] ? "Base" : "FreeRide",
                    matrix = UxEntities.Lifted(m16, new[] { sx, 0.0, sz }, lift), props = sp };
                UxElem el;
                try { el = UxEntities.SpecToElem(spec, protos); }
                catch (UxException ex) { r.Set("node_anim", "not played: element: " + ex.Message); continue; }
                var rs = el.children[0];
                SetAttr(rs, "namespace", (string)oldRs.Attr("namespace"));
                var have0 = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in rs.children) have0.Add(c.Attr("name") as string ?? "");
                foreach (var c in oldRs.children)
                {   // the spline properties UxFrLife wrote on the cell
                    string cn = c.Attr("name") as string ?? "";
                    if (!have0.Contains(cn)) rs.children.Add(c);
                }
                foreach (var c in rs.children)
                    if ((c.Attr("name") as string) == "LoopingAnimation" && c.children.Count > 0) SetAttr(c.children[0], "name", lname);
                first.list[first.i] = el;
                var gone = new HashSet<long>(); for (int i = 1; i < ids.Count; i++) gone.Add(UxJson.Int(ids[i]));
                foreach (var list in lists) list.RemoveAll(x => gone.Contains(ElemId(x)));
                r.items.RemoveAll(kv => kv.Key == "node_anim_not_played");
                r.Set("ids", new List<object> { ids[0] }).Set("cells_removed", (long)gone.Count).Set("model_asset", mname)
                    .Set("node_anim", loop + " plays on the node-kept copy (shipped as " + lname + "), one entity");
            }
        }
    }
}
