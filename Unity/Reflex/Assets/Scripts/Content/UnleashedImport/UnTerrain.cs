// The terrain side of tools/unleashed/import_library.py convert(): the source height grid, its resampling onto the level's 2048 x 2048
// grid (terrain.rxheight), the colour map (colour.rxcolour) and the start position / direction.
// The arithmetic is numpy's and Python's: doubles with one rounding per operation, np.clip = min(max()), astype(int) truncates, np.rint
// rounds half to even, astype('<f4') / struct 'f' round to the nearest single. np.linalg.norm of a short vector is the square root of
// the squares summed in order (checked against numpy 2.0.2 on 400,000 vectors).
using System;
using System.IO;
using System.Threading;

namespace Reflex.Port.Content.UnleashedImport
{
    public sealed class UnTerrain
    {
        public const int N = 2048;

        public UnTrn trn;
        /// The source vertex grid: w x h vertices, heights[z * w + x] in feet (node height * cell size), cell = the grid step.
        public int w, h; public double cell; public double[] heights;
        public double extentX, extentZ, centerX, centerZ;
        /// max(extent): the size scenery.py is given.
        public double maxExtent;
        /// The level grid's step (2, 4, 8 or 16) and its sample positions in source coordinates: column i at x[i], row j at z[j].
        public int spacing; public double[] x, z;
        /// MX Unleashed race levels: the start gate's level pad (UnStartGate.Pad), laid over the source's ground by Sample, or null.
        public UnGatePad pad;

        /// The heights of every leaf patch laid into one grid, as convert() does.
        public static UnTerrain Build(UnTrn trn, CancellationToken ct = default, int spacingLimit = 0)
        {
            var t = new UnTerrain { trn = trn };
            trn.GridSize(out t.w, out t.h);
            int w = t.w, h = t.h;
            t.cell = trn.cellSize;
            var heights = new double[(long)w * h];
            for (int i = 0; i < heights.Length; i++) heights[i] = double.NaN;
            var node = new double[289];
            foreach (var n in trn.nodes)
            {
                if (n.level != 0) continue;
                ct.ThrowIfCancellationRequested();
                trn.NodeHeights(n, node);
                for (int vz = 0; vz < 17; vz++)
                {
                    int row = (n.z + vz) * w + n.x;
                    for (int vx = 0; vx < 17; vx++) heights[row + vx] = node[vz * 17 + vx] * t.cell;
                }
            }
            foreach (double v in heights)
                if (double.IsNaN(v) || double.IsInfinity(v)) throw new UnValueError("Incomplete source height coverage");
            t.heights = heights;
            t.extentX = (w - 1) * t.cell; t.extentZ = (h - 1) * t.cell;
            t.centerX = t.extentX / 2; t.centerZ = t.extentZ / 2;
            t.maxExtent = Math.Max(t.extentX, t.extentZ);
            t.spacing = 0;
            foreach (int s in new[] { 2, 4, 8, 16 })
                if (t.maxExtent <= 2047 * s) { t.spacing = s; break; }
            if (t.spacing == 0) throw new UnValueError("Source exceeds supported terrain extent");
            // spacingLimit: the level keeps this step and covers only the middle of a larger source (an MX Unleashed national: its
            // track is the middle one of 5 x 5 patches, the other 24 one repeated backdrop)
            if (spacingLimit > 0 && t.spacing > spacingLimit) t.spacing = spacingLimit;
            double half = 1023.5 * t.spacing;
            t.x = new double[N]; t.z = new double[N];
            for (int i = 0; i < N; i++)
            {
                double a = (double)(i * t.spacing) - half;
                t.x[i] = a + t.centerX;
                double b = half - (double)(i * t.spacing);
                t.z[i] = b + t.centerZ;
            }
            return t;
        }

        /// convert()'s sample(x, z): bilinear height at a source position, clamped to the grid (and the gate's pad on it).
        public double Sample(double px, double pz)
        {
            double u = px / cell; if (u < 0) u = 0; if (u > w - 1) u = w - 1;       // np.clip(x / cell, 0, w - 1)
            double v = pz / cell; if (v < 0) v = 0; if (v > h - 1) v = h - 1;
            int ix = Math.Min((int)u, w - 2), iz = Math.Min((int)v, h - 2);
            double fx = u - ix, fz = v - iz;
            double gx = 1 - fx, gz = 1 - fz;
            int p = iz * w + ix;
            double a0 = heights[p] * gx, a1 = heights[p + 1] * fx;
            double a = a0 + a1;
            double b0 = heights[p + w] * gx, b1 = heights[p + w + 1] * fx;
            double b = b0 + b1;
            double ra = a * gz, rb = b * fz;
            return pad == null ? ra + rb : pad.Apply(px, pz, ra + rb);
        }

        /// terrain.rxheight: 'RXM1', u32 1, u32 2048, f32 spacing, f32 spawn[3], f32 direction[3], then the grid (rows north to south).
        public byte[] HeightFile(double[] spawn, double[] direction, CancellationToken ct = default)
        {
            var o = new byte[40 + N * N * 4];
            o[0] = (byte)'R'; o[1] = (byte)'X'; o[2] = (byte)'M'; o[3] = (byte)'1';
            PutU32(o, 4, 1); PutU32(o, 8, N); PutF32(o, 12, spacing);
            for (int i = 0; i < 3; i++) { PutF32(o, 16 + 4 * i, (float)spawn[i]); PutF32(o, 28 + 4 * i, (float)direction[i]); }
            int p = 40;
            for (int j = 0; j < N; j++)
            {
                ct.ThrowIfCancellationRequested();
                double pz = z[j];
                for (int i = 0; i < N; i++, p += 4) PutF32(o, p, (float)Sample(x[i], pz));
            }
            return o;
        }

        /// The level's colour map, 2048 x 2048 RGBA: the source colour map (decoded at 2048 x 2048 over the whole source grid) looked up
        /// at each level grid position. Not the file: colour.rxcolour = 'RXCM', u32 1, u32 2048 + these bytes.
        public byte[] Colour(byte[] trnBytes, CancellationToken ct = default)
        {
            var native = UnTrnColour.Parse(trnBytes) ?? throw new UnValueError("Source terrain colour decode failed");
            // (a level that covers only the middle of its source reads a finer picture of the source: see Build's spacingLimit)
            int P = 2047.0 * spacing < maxExtent ? 2 * N : N;
            byte[] pixels = native.ColorRgba(P, P, ct);
            var cx = new int[N]; var cz = new int[N];
            for (int i = 0; i < N; i++)
            {
                cx[i] = Index(Math.Round(x[i] / extentX * (P - 1), MidpointRounding.ToEven), P);
                cz[i] = Index(Math.Round(z[i] / extentZ * (P - 1), MidpointRounding.ToEven), P);
            }
            var o = new byte[N * N * 4];
            for (int j = 0; j < N; j++)
            {
                int src = cz[j] * P * 4, dst = j * N * 4;
                for (int i = 0; i < N; i++) Buffer.BlockCopy(pixels, src + cx[i] * 4, o, dst + i * 4, 4);
            }
            return o;
        }

        /// The colour map of a source without one (an MX Unleashed free ride map: its ground is drawn from tiled layers under
        /// map-wide masks, terrainscreenspacemesh.psm): the base layer's mean colour, then each further layer's mean colour by its
        /// mask's alpha. A mask spans the whole source (U = x / extent, V = 1 - z / extent). base / layers / masks: decoded pictures.
        public byte[] SplatColour(UnDxtImage ground, System.Collections.Generic.IList<UnDxtImage> layers, System.Collections.Generic.IList<UnDxtImage> masks, CancellationToken ct = default)
        {
            double[] Mean(UnDxtImage t)
            {
                double r = 0, g = 0, b = 0; int n = t.width * t.height;
                for (int i = 0; i < n; i++) { r += t.rgba[i * 4]; g += t.rgba[i * 4 + 1]; b += t.rgba[i * 4 + 2]; }
                return new[] { r / n, g / n, b / n };
            }
            double[] under = Mean(ground);
            var means = new double[layers.Count][];
            for (int k = 0; k < layers.Count; k++) means[k] = Mean(layers[k]);
            var o = new byte[N * N * 4];
            for (int j = 0; j < N; j++)
            {
                ct.ThrowIfCancellationRequested();
                double v = 1 - z[j] / extentZ;
                for (int i = 0; i < N; i++)
                {
                    double u = x[i] / extentX, r = under[0], g = under[1], b = under[2];
                    for (int k = 0; k < means.Length; k++)
                    {
                        var m = masks[k];
                        double fx = Math.Min(Math.Max(u, 0), 1) * (m.width - 1), fy = Math.Min(Math.Max(v, 0), 1) * (m.height - 1);
                        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, m.width - 1), y1 = Math.Min(y0 + 1, m.height - 1);
                        double tx = fx - x0, ty = fy - y0;
                        double a = ((m.rgba[(y0 * m.width + x0) * 4 + 3] * (1 - tx) + m.rgba[(y0 * m.width + x1) * 4 + 3] * tx) * (1 - ty)
                                  + (m.rgba[(y1 * m.width + x0) * 4 + 3] * (1 - tx) + m.rgba[(y1 * m.width + x1) * 4 + 3] * tx) * ty) / 255.0;
                        r += (means[k][0] - r) * a; g += (means[k][1] - g) * a; b += (means[k][2] - b) * a;
                    }
                    int p = (j * N + i) * 4;
                    o[p] = (byte)Math.Round(r); o[p + 1] = (byte)Math.Round(g); o[p + 2] = (byte)Math.Round(b); o[p + 3] = 255;
                }
            }
            return o;
        }

        /// The masks of SplatColour's layers on every second point of the level grid (size = N / 2 a side, rows as the grid's: row 0 is
        /// the far edge): R, G, B = the alpha of the first three masks (0 where there are fewer), A = 255. The game blends the tiled
        /// layers with these (terrain-style.json's own_masks).
        public byte[] SplatMasks(System.Collections.Generic.IList<UnDxtImage> masks, out int size, CancellationToken ct = default)
        {
            size = N / 2;
            var o = new byte[size * size * 4];
            for (int j = 0; j < size; j++)
            {
                ct.ThrowIfCancellationRequested();
                double v = 1 - z[j * 2] / extentZ;
                for (int i = 0; i < size; i++)
                {
                    double u = x[i * 2] / extentX; int p = (j * size + i) * 4;
                    for (int k = 0; k < 3 && k < masks.Count; k++)
                    {
                        var m = masks[k];
                        double fx = Math.Min(Math.Max(u, 0), 1) * (m.width - 1), fy = Math.Min(Math.Max(v, 0), 1) * (m.height - 1);
                        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, m.width - 1), y1 = Math.Min(y0 + 1, m.height - 1);
                        double tx = fx - x0, ty = fy - y0;
                        double a = (m.rgba[(y0 * m.width + x0) * 4 + 3] * (1 - tx) + m.rgba[(y0 * m.width + x1) * 4 + 3] * tx) * (1 - ty)
                                 + (m.rgba[(y1 * m.width + x0) * 4 + 3] * (1 - tx) + m.rgba[(y1 * m.width + x1) * 4 + 3] * tx) * ty;
                        o[p + k] = (byte)Math.Round(a);
                    }
                    o[p + 3] = 255;
                }
            }
            return o;
        }

        /// An MX Unleashed free ride map's ground sheets (UnGroundSheet) on its colour map (N x N RGBA, as Colour's). First the paint,
        /// in the scene's order: each grid point under a sheet takes the sheet's picture (times its vertex colour) by its alpha; the
        /// picture is read at the detail the grid can hold (a level whose texel is about a grid step: the rut lines of a foot are
        /// averaged, not picked). Then the light: each point is multiplied by the sheet of light over it, and the points no sheet
        /// covers (the map's rim) by the mean of the others.
        public void Sheets(byte[] colour, System.Collections.Generic.IList<UnGroundSheet> sheets, CancellationToken ct = default)
        {
            var light = new float[N * N];
            for (int i = 0; i < light.Length; i++) light[i] = -1;
            var levels = new System.Collections.Generic.Dictionary<byte[], System.Collections.Generic.List<float[]>>();
            // a picture's levels: premultiplied R, G, B and alpha (0-1), each half the one before (the picture repeats)
            System.Collections.Generic.List<float[]> Levels(UnGroundSheet s)
            {
                if (levels.TryGetValue(s.rgba, out var have)) return have;
                var list = new System.Collections.Generic.List<float[]>(); int w = s.width, h = s.height;
                var top = new float[w * h * 4];
                for (int i = 0; i < w * h; i++)
                {
                    float al = s.rgba[i * 4 + 3] / 255f;
                    top[i * 4] = s.rgba[i * 4] * al; top[i * 4 + 1] = s.rgba[i * 4 + 1] * al; top[i * 4 + 2] = s.rgba[i * 4 + 2] * al; top[i * 4 + 3] = al;
                }
                list.Add(top);
                while (w > 1 && h > 1 && (w & 1) == 0 && (h & 1) == 0)
                {
                    int nw = w / 2, nh = h / 2; var next = new float[nw * nh * 4]; var was = list[list.Count - 1];
                    for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++) for (int k = 0; k < 4; k++)
                        next[(y * nw + x) * 4 + k] = (was[(y * 2 * w + x * 2) * 4 + k] + was[(y * 2 * w + x * 2 + 1) * 4 + k] + was[((y * 2 + 1) * w + x * 2) * 4 + k] + was[((y * 2 + 1) * w + x * 2 + 1) * 4 + k]) * 0.25f;
                    list.Add(next); w = nw; h = nh;
                }
                return levels[s.rgba] = list;
            }
            for (int pass = 0; pass < 2; pass++)
                foreach (var s in sheets)
                {
                    if (s.light != (pass == 1)) continue;
                    ct.ThrowIfCancellationRequested();
                    var pics = s.light ? null : Levels(s);
                    for (int t = 0; t + 2 < s.indices.Length; t += 3)
                    {
                        int a = s.indices[t], b = s.indices[t + 1], c = s.indices[t + 2];
                        double ax = s.xz[a * 2] + centerX, az = s.xz[a * 2 + 1] + centerZ, bx = s.xz[b * 2] + centerX, bz = s.xz[b * 2 + 1] + centerZ, cx = s.xz[c * 2] + centerX, cz = s.xz[c * 2 + 1] + centerZ;
                        double det = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                        if (Math.Abs(det) < 1e-9) continue;
                        double x0 = Math.Min(ax, Math.Min(bx, cx)), x1 = Math.Max(ax, Math.Max(bx, cx)), z0 = Math.Min(az, Math.Min(bz, cz)), z1 = Math.Max(az, Math.Max(bz, cz));
                        // the picture's level: its texels a foot here against the grid's step
                        float[] pic = null; int pw = 0, ph = 0;
                        if (pics != null)
                        {
                            double uvArea = Math.Abs((s.uv[b * 2] - s.uv[a * 2]) * (s.uv[c * 2 + 1] - s.uv[a * 2 + 1]) - (s.uv[c * 2] - s.uv[a * 2]) * (s.uv[b * 2 + 1] - s.uv[a * 2 + 1]));
                            double texels = Math.Sqrt(uvArea * s.width * s.height / Math.Abs(det)) * spacing;
                            int level = texels > 1 ? (int)Math.Round(Math.Log(texels, 2), MidpointRounding.AwayFromZero) : 0;
                            if (level > pics.Count - 1) level = pics.Count - 1;
                            pic = pics[level]; pw = s.width >> level; ph = s.height >> level;
                        }
                        for (int j = 0; j < N; j++)
                        {
                            double pz = z[j];
                            if (pz < z0 || pz > z1) continue;
                            for (int i = 0; i < N; i++)
                            {
                                double px = x[i];
                                if (px < x0 || px > x1) continue;
                                double wa = ((bz - cz) * (px - cx) + (cx - bx) * (pz - cz)) / det, wb = ((cz - az) * (px - cx) + (ax - cx) * (pz - cz)) / det, wc = 1 - wa - wb;
                                if (wa < -1e-6 || wb < -1e-6 || wc < -1e-6) continue;
                                double u = s.uv[a * 2] * wa + s.uv[b * 2] * wb + s.uv[c * 2] * wc, v = s.uv[a * 2 + 1] * wa + s.uv[b * 2 + 1] * wb + s.uv[c * 2 + 1] * wc;
                                int at = j * N + i;
                                if (s.light)
                                {
                                    if (light[at] >= 0) continue;   // (a point on a seam: the first sheet's)
                                    double fx = Math.Min(Math.Max(u * s.width - 0.5, 0), s.width - 1), fy = Math.Min(Math.Max(v * s.height - 0.5, 0), s.height - 1);
                                    int tx0 = (int)fx, ty0 = (int)fy, tx1 = Math.Min(tx0 + 1, s.width - 1), ty1 = Math.Min(ty0 + 1, s.height - 1);
                                    double tx = fx - tx0, ty = fy - ty0;
                                    double al = (s.rgba[(ty0 * s.width + tx0) * 4 + 3] * (1 - tx) + s.rgba[(ty0 * s.width + tx1) * 4 + 3] * tx) * (1 - ty)
                                              + (s.rgba[(ty1 * s.width + tx0) * 4 + 3] * (1 - tx) + s.rgba[(ty1 * s.width + tx1) * 4 + 3] * tx) * ty;
                                    if (s.addColour)
                                        al += (s.rgba[(ty0 * s.width + tx0) * 4] * (1 - tx) + s.rgba[(ty0 * s.width + tx1) * 4] * tx) * (1 - ty)
                                            + (s.rgba[(ty1 * s.width + tx0) * 4] * (1 - tx) + s.rgba[(ty1 * s.width + tx1) * 4] * tx) * ty;
                                    light[at] = (float)(al / 255.0 * s.gain);
                                }
                                else
                                {
                                    double fx = u * pw - 0.5, fy = v * ph - 0.5, gx = Math.Floor(fx), gy = Math.Floor(fy), tx = fx - gx, ty = fy - gy;
                                    int tx0 = (int)(((gx % pw) + pw) % pw), ty0 = (int)(((gy % ph) + ph) % ph), tx1 = (tx0 + 1) % pw, ty1 = (ty0 + 1) % ph;
                                    double al = 0, r = 0, g = 0, bl = 0;
                                    void Tap(int qx, int qy, double w) { int q = (qy * pw + qx) * 4; r += pic[q] * w; g += pic[q + 1] * w; bl += pic[q + 2] * w; al += pic[q + 3] * w; }
                                    Tap(tx0, ty0, (1 - tx) * (1 - ty)); Tap(tx1, ty0, tx * (1 - ty)); Tap(tx0, ty1, (1 - tx) * ty); Tap(tx1, ty1, tx * ty);
                                    // (the vertex colour as the game draws the level's scenery: 255 = 1, and 0x80 = 1 for its alpha)
                                    double vr = (s.colors[a * 4] * wa + s.colors[b * 4] * wb + s.colors[c * 4] * wc) / 255.0, vg = (s.colors[a * 4 + 1] * wa + s.colors[b * 4 + 1] * wb + s.colors[c * 4 + 1] * wc) / 255.0;
                                    double vb = (s.colors[a * 4 + 2] * wa + s.colors[b * 4 + 2] * wb + s.colors[c * 4 + 2] * wc) / 255.0, va = (s.colors[a * 4 + 3] * wa + s.colors[b * 4 + 3] * wb + s.colors[c * 4 + 3] * wc) / 128.0;
                                    double k = Math.Min(1.0, va);   // premultiplied: colour = under x (1 - alpha) + picture
                                    double keep = 1 - Math.Min(1.0, al * va);
                                    colour[at * 4] = (byte)Math.Min(255.0, Math.Round(colour[at * 4] * keep + r * vr * k, MidpointRounding.ToEven));
                                    colour[at * 4 + 1] = (byte)Math.Min(255.0, Math.Round(colour[at * 4 + 1] * keep + g * vg * k, MidpointRounding.ToEven));
                                    colour[at * 4 + 2] = (byte)Math.Min(255.0, Math.Round(colour[at * 4 + 2] * keep + bl * vb * k, MidpointRounding.ToEven));
                                }
                            }
                        }
                    }
                }
            double sum = 0; long n = 0;
            foreach (float l in light) if (l >= 0) { sum += l; n++; }
            if (n == 0) return;
            float rim = (float)(sum / n);
            for (int i = 0; i < light.Length; i++)
            {
                float l = light[i] < 0 ? rim : light[i];
                for (int k = 0; k < 3; k++) colour[i * 4 + k] = (byte)Math.Min(255.0, Math.Round(colour[i * 4 + k] * l, MidpointRounding.ToEven));
            }
        }

        static int Index(double r, int n) => r < 0 ? 0 : r > n - 1 ? n - 1 : (int)r;

        public static byte[] ColourFile(byte[] colour) => Tagged("RXCM", colour);

        /// struct.pack('<4sII', tag, 1, 2048) + data.
        public static byte[] Tagged(string tag, byte[] data)
        {
            var o = new byte[12 + data.Length];
            for (int i = 0; i < 4; i++) o[i] = (byte)tag[i];
            PutU32(o, 4, 1); PutU32(o, 8, N);
            Buffer.BlockCopy(data, 0, o, 12, data.Length);
            return o;
        }

        /// The start: (px, pz) in source coordinates and the riding direction, from the course's start gate, else a .scn section whose
        /// name holds "start" and has a position, else the scene's default start. Returns spawn (level coordinates, 2 ft above the
        /// ground) and the normalised horizontal direction.
        public void Start(UnTdf course, string sceneText, out double[] spawn, out double[] direction)
        {
            double px, pz; double[] dir = { 0, 0, 1 };
            var gate = course?.Gate("start_gate");
            if (gate != null) { px = gate.pos[0]; pz = gate.pos[2]; dir = (double[])gate.normal.Clone(); }
            else
            {
                var scn = UnIni.Parse(sceneText);
                UnIniSection start = null;
                foreach (var s in scn.Sections)
                    if (UnIni.Lower(s.Name).Contains("start") && s.Has("position")) { start = s; break; }
                if (start != null) { var p = Floats3(start["position"]); px = p[0]; pz = p[2]; }
                else
                {
                    var info = scn["SceneInfo"];
                    var p = Floats3(info["DefaultStartPosition"]); px = p[0]; pz = p[2];
                    dir = Floats3(info["DefaultStartDirection"]);
                }
            }
            dir[1] = 0;
            double norm = Norm(dir);
            if (norm < .01) throw new UnValueError("Invalid authored start direction");
            direction = new[] { dir[0] / norm, dir[1] / norm, dir[2] / norm };
            spawn = new[] { px - centerX, Sample(px, pz) + 2, pz - centerZ };
        }

        /// map(float, text.split(',')) unpacked into three names.
        static double[] Floats3(string text)
        {
            if (text == null) throw new UnValueError("a start entry of the scene has no value");
            var parts = text.Split(',');
            if (parts.Length != 3) throw new UnValueError((parts.Length > 3 ? "too many values to unpack (expected 3)" : "not enough values to unpack (expected 3, got " + parts.Length + ")"));
            return new[] { UnJson.Float(parts[0]), UnJson.Float(parts[1]), UnJson.Float(parts[2]) };
        }

        /// np.linalg.norm of a short vector: sqrt of the squares added in order.
        public static double Norm(params double[] v)
        {
            double s = 0;
            for (int i = 0; i < v.Length; i++) { double q = v[i] * v[i]; s = s + q; }
            return Math.Sqrt(s);
        }

        internal static void PutU32(byte[] b, int p, uint v) { b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); b[p + 2] = (byte)(v >> 16); b[p + 3] = (byte)(v >> 24); }
        internal static void PutF32(byte[] b, int p, float v) => PutU32(b, p, (uint)BitConverter.SingleToInt32Bits(v));
    }
}
