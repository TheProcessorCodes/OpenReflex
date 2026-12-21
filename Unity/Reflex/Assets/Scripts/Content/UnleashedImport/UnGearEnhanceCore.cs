// MX vs ATV Unleashed rider gear: the texture enhancer's Unity-free half (the contract is UnGearEnhance.cs, the GPU half UnGearEnhanceGpu.cs).
//
// Method (chosen on the disc's textures, see core/plan/UNLEASHED_IMPORT.md "Rider gear: texture enhancement"):
//   1. a learned 4x super-resolution network, Real-ESRGAN's SRVGGNetCompact "realesr-general-x4v3" with its "wdn" (denoise) twin blended
//      in at 0.5 (Real-ESRGAN's own DNI weight interpolation; BSD-3-Clause, see Assets/ThirdParty/RealESRGAN). It removes the DXT1 block
//      noise and redraws logos, text and panel edges sharp;
//   2. a low-frequency colour anchor: the difference between the source and the 4x4-box-averaged result, blurred (sigma 6 source pixels),
//      is added back, so flat panels and brand colours keep the source's exact average colour (the network alone drifts 1-3 of 255);
//   3. alpha upscaled on its own (bilinear; a 0/255-only mask is thresholded so cut-outs stay where they were).
// The image is run in tiles of at most MaxTile x MaxTile source pixels with a Halo of edge-replicated (at the texture border) or real
// (between tiles) pixels, so memory stays bounded; every Unleashed gear texture (512 x 256 at most) is one tile, with no seams.
// UnGearEnhancerCpu runs the network on the CPU (all cores); UnGearEnhancerClassic is the no-network fallback (deblock, bicubic, unsharp).
// Reference implementation: a Python script on the machine the method was chosen on (numbers in the plan doc).
using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

namespace Reflex.Port.Content.UnleashedImport
{
    /// The network's weights, read from the shipped .bytes file: "RXSR", int32 version (1), features, body convolutions, scale, value
    /// count, then the values as IEEE half floats in PyTorch order: per convolution its weights [out][in][3][3] and biases [out], then
    /// (all but the last) its PReLU slopes [features]. Layers: 3 -> F, Convs x (F -> F), F -> 3 * scale * scale (then pixel shuffle).
    public sealed class UnGearSrModel
    {
        public readonly int Features, Convs, Scale;
        public readonly int[] In, Out;
        public readonly float[][] Weights, Bias, Slope;   // Slope[last] is null
        public int Layers => Weights.Length;

        UnGearSrModel(int f, int c, int s)
        {
            Features = f; Convs = c; Scale = s;
            int n = c + 2;
            In = new int[n]; Out = new int[n]; Weights = new float[n][]; Bias = new float[n][]; Slope = new float[n][];
        }

        public static UnGearSrModel Parse(byte[] d)
        {
            if (d == null || d.Length < 24 || d[0] != 'R' || d[1] != 'X' || d[2] != 'S' || d[3] != 'R') throw new InvalidDataException("not an RXSR weight file");
            int version = I32(d, 4), f = I32(d, 8), c = I32(d, 12), s = I32(d, 16), count = I32(d, 20);
            if (version != 1 || f <= 0 || f > 256 || c < 0 || c > 128 || s < 1 || s > 8) throw new InvalidDataException("unsupported RXSR header");
            if (d.Length != 24 + count * 2) throw new InvalidDataException("RXSR size mismatch");
            var m = new UnGearSrModel(f, c, s);
            int p = 24;
            for (int l = 0; l < m.Layers; l++)
            {
                int cin = l == 0 ? 3 : f, cout = l == m.Layers - 1 ? 3 * s * s : f;
                m.In[l] = cin; m.Out[l] = cout;
                m.Weights[l] = Halfs(d, ref p, cout * cin * 9);
                m.Bias[l] = Halfs(d, ref p, cout);
                if (l < m.Layers - 1) m.Slope[l] = Halfs(d, ref p, cout);
            }
            if (p != d.Length) throw new InvalidDataException("RXSR value count mismatch");
            return m;
        }

        static int I32(byte[] d, int o) => d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24;

        static float[] Halfs(byte[] d, ref int p, int n)
        {
            if (p + n * 2 > d.Length) throw new InvalidDataException("RXSR truncated");
            var r = new float[n];
            for (int i = 0; i < n; i++, p += 2) r[i] = HalfToFloat((ushort)(d[p] | d[p + 1] << 8));
            return r;
        }

        public static float HalfToFloat(ushort h)
        {
            int sign = (h >> 15) & 1, exp = (h >> 10) & 31, man = h & 1023;
            float v;
            if (exp == 0) v = man * (1f / 16777216f);                       // subnormal: man * 2^-24
            else if (exp == 31) v = man == 0 ? float.PositiveInfinity : float.NaN;
            else v = (1f + man / 1024f) * (float)Math.Pow(2, exp - 15);
            return sign != 0 ? -v : v;
        }
    }

    /// Tiling, the colour anchor, alpha and byte conversion: what every network enhancer shares.
    public abstract class UnGearSrEnhancer : IUnGearEnhancer
    {
        /// Written into the piece's mod.json. GPU and CPU runs of the network give the same pixels (within float rounding), so they share it.
        public const string MethodId = "realesr-general-dn50-x4/1";
        public const int MaxTile = 512, Halo = 16;
        public const float AnchorSigma = 6f;

        protected readonly UnGearSrModel Model;
        protected UnGearSrEnhancer(UnGearSrModel model) { Model = model ?? throw new ArgumentNullException(nameof(model)); }

        public virtual string Id => MethodId;

        /// The network on one tile: in = 3 planes (rows top first) of pw x ph pixels, the tile's halo included. Returns the scaled-up interior
        /// only: 3 planes of (pw - 2 * halo) * scale x (ph - 2 * halo) * scale.
        protected abstract float[] RunTile(float[] chw, int pw, int ph, int halo);

        public virtual byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight)
        {
            UnGearEnhanceMath.Check(rgba, width, height);
            int s = Model.Scale, W = width * s, H = height * s;
            float[] src = UnGearEnhanceMath.Rgb(rgba, width, height);
            var hr = new float[W * H * 3];
            for (int y0 = 0; y0 < height; y0 += MaxTile)
                for (int x0 = 0; x0 < width; x0 += MaxTile)
                {
                    int tw = Math.Min(MaxTile, width - x0), th = Math.Min(MaxTile, height - y0);
                    float[] tile = UnGearEnhanceMath.TileChw(src, width, height, x0, y0, tw, th, Halo);
                    float[] o = RunTile(tile, tw + 2 * Halo, th + 2 * Halo, Halo);
                    int ow = tw * s, oh = th * s, plane = ow * oh;
                    for (int y = 0; y < oh; y++)
                    {
                        int d = ((y0 * s + y) * W + x0 * s) * 3, r = y * ow;
                        for (int x = 0; x < ow; x++, d += 3, r++) { hr[d] = o[r]; hr[d + 1] = o[plane + r]; hr[d + 2] = o[2 * plane + r]; }
                    }
                }
            UnGearEnhanceMath.Anchor(hr, src, width, height, s, AnchorSigma);
            outWidth = W; outHeight = H;
            return UnGearEnhanceMath.ToRgba(hr, UnGearEnhanceMath.Alpha(rgba, width, height, s), W, H);
        }
    }

    /// The network on the CPU, rows of every layer spread over all cores. Same pixels as the GPU (float rounding aside). About 1.2 million
    /// multiply-adds per source pixel: a 512 x 256 suit is 160 billion, so this is the slow path (see the plan doc for timings).
    public sealed class UnGearEnhancerCpu : UnGearSrEnhancer
    {
        readonly float[][] _w;          // per layer: [tap][in][out]
        readonly Vector<float>[][] _wv; // the same as vectors of out channels, when the runtime has SIMD vectors
        readonly int _threads;

        public UnGearEnhancerCpu(UnGearSrModel model, int threads = 0) : base(model)
        {
            _threads = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount);
            int n = model.Layers, vc = Vector<float>.Count;
            _w = new float[n][];
            bool vec = Vector.IsHardwareAccelerated;
            if (vec) _wv = new Vector<float>[n][];
            for (int l = 0; l < n; l++)
            {
                int ci = model.In[l], co = model.Out[l];
                var w = new float[9 * ci * co];
                var src = model.Weights[l];
                for (int o = 0; o < co; o++)
                    for (int i = 0; i < ci; i++)
                        for (int t = 0; t < 9; t++) w[(t * ci + i) * co + o] = src[(o * ci + i) * 9 + t];
                _w[l] = w;
                if (vec && co % vc == 0)
                {
                    var wv = new Vector<float>[w.Length / vc];
                    for (int j = 0; j < wv.Length; j++) wv[j] = new Vector<float>(w, j * vc);
                    _wv[l] = wv;
                }
            }
        }

        /// RunTile for another enhancer (the GPU one's fallback).
        public float[] RunTileOnCpu(float[] chw, int pw, int ph, int halo) => RunTile(chw, pw, ph, halo);

        protected override float[] RunTile(float[] chw, int pw, int ph, int halo)
        {
            int n = pw * ph;
            var a = new float[n * 3];   // pixel-major (HWC): one pixel's channels side by side
            for (int i = 0; i < n; i++) { a[i * 3] = chw[i]; a[i * 3 + 1] = chw[n + i]; a[i * 3 + 2] = chw[2 * n + i]; }
            var input = a;
            var opt = new ParallelOptions { MaxDegreeOfParallelism = _threads };
            for (int l = 0; l < Model.Layers; l++)
            {
                int ci = Model.In[l], co = Model.Out[l];
                var b = new float[n * co];
                int layer = l;
                var src = a;
                Parallel.For(0, ph, opt, y => ConvRow(layer, src, b, pw, ph, ci, co, y));
                a = b;
            }
            // pixel shuffle + the nearest-upsampled input (the network learns the residual), interior only
            int s = Model.Scale, iw = pw - 2 * halo, ih = ph - 2 * halo, ow = iw * s, oh = ih * s, plane = ow * oh, cs = 3 * s * s;
            var o2 = new float[plane * 3];
            for (int c = 0; c < 3; c++)
                for (int y = 0; y < oh; y++)
                {
                    int ly = y / s + halo, dy = y % s;
                    for (int x = 0; x < ow; x++)
                    {
                        int lx = x / s + halo, dx = x % s, p = ly * pw + lx;
                        o2[c * plane + y * ow + x] = a[p * cs + c * s * s + dy * s + dx] + input[p * 3 + c];
                    }
                }
            return o2;
        }

        void ConvRow(int l, float[] src, float[] dst, int pw, int ph, int ci, int co, int y)
        {
            float[] bias = Model.Bias[l], slope = Model.Slope[l];
            var wv = _wv != null ? _wv[l] : null;
            if (wv != null)
            {
                int vc = Vector<float>.Count, cv = co / vc;
                var acc = new Vector<float>[cv];
                var bv = new Vector<float>[cv];
                for (int j = 0; j < cv; j++) bv[j] = new Vector<float>(bias, j * vc);
                for (int x = 0; x < pw; x++)
                {
                    for (int j = 0; j < cv; j++) acc[j] = bv[j];
                    for (int ky = 0; ky < 3; ky++)
                    {
                        int yy = y + ky - 1; if (yy < 0 || yy >= ph) continue;
                        for (int kx = 0; kx < 3; kx++)
                        {
                            int xx = x + kx - 1; if (xx < 0 || xx >= pw) continue;
                            int ib = (yy * pw + xx) * ci, wb = (ky * 3 + kx) * ci * cv;
                            for (int i = 0; i < ci; i++, wb += cv)
                            {
                                var v = new Vector<float>(src[ib + i]);
                                for (int j = 0; j < cv; j++) acc[j] += wv[wb + j] * v;
                            }
                        }
                    }
                    int ob = (y * pw + x) * co;
                    for (int j = 0; j < cv; j++) acc[j].CopyTo(dst, ob + j * vc);
                    if (slope != null) for (int o = 0; o < co; o++) { float v = dst[ob + o]; if (v < 0) dst[ob + o] = v * slope[o]; }
                }
                return;
            }
            float[] w = _w[l];
            var sacc = new float[co];
            for (int x = 0; x < pw; x++)
            {
                Array.Copy(bias, sacc, co);
                for (int ky = 0; ky < 3; ky++)
                {
                    int yy = y + ky - 1; if (yy < 0 || yy >= ph) continue;
                    for (int kx = 0; kx < 3; kx++)
                    {
                        int xx = x + kx - 1; if (xx < 0 || xx >= pw) continue;
                        int ib = (yy * pw + xx) * ci, wb = (ky * 3 + kx) * ci * co;
                        for (int i = 0; i < ci; i++, wb += co)
                        {
                            float v = src[ib + i];
                            if (v == 0f) continue;
                            for (int o = 0; o < co; o++) sacc[o] += w[wb + o] * v;
                        }
                    }
                }
                int ob = (y * pw + x) * co;
                if (slope != null) for (int o = 0; o < co; o++) { float v = sacc[o]; dst[ob + o] = v < 0 ? v * slope[o] : v; }
                else Array.Copy(sacc, 0, dst, ob, co);
            }
        }
    }

    /// The fallback without the network: DXT1 deblocking (a small bilateral filter), a bicubic (Catmull-Rom) 4x upscale, then a mild unsharp
    /// mask. Fast (well under a second a texture) but clearly softer than the network; used only when the network cannot run.
    public sealed class UnGearEnhancerClassic : IUnGearEnhancer
    {
        public const string MethodId = "classic-bilateral-bicubic-x4/1";
        public string Id => MethodId;
        public const int Scale = 4;

        public byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight)
        {
            UnGearEnhanceMath.Check(rgba, width, height);
            float[] src = UnGearEnhanceMath.Rgb(rgba, width, height);
            float[] d = UnGearEnhanceMath.Bilateral(src, width, height, 2, 2f, 18f / 255f);
            int W = width * Scale, H = height * Scale;
            float[] up = UnGearEnhanceMath.Bicubic(d, width, height, Scale);
            float[] blur = (float[])up.Clone();
            UnGearEnhanceMath.GaussianReflect(blur, W, H, 1.2f * Scale / 2f);
            for (int i = 0; i < up.Length; i++) up[i] = Math.Min(1f, Math.Max(0f, up[i] + 0.6f * (up[i] - blur[i])));
            outWidth = W; outHeight = H;
            return UnGearEnhanceMath.ToRgba(up, UnGearEnhanceMath.Alpha(rgba, width, height, Scale), W, H);
        }
    }

    /// Small image helpers. Images are float RGB, pixel-major (HWC), 0..1, rows top first.
    public static class UnGearEnhanceMath
    {
        public static void Check(byte[] rgba, int width, int height)
        {
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192) throw new ArgumentException("bad texture size " + width + " x " + height);
            if (rgba == null || rgba.Length != width * height * 4) throw new ArgumentException("rgba must be width * height * 4 bytes");
        }

        public static float[] Rgb(byte[] rgba, int w, int h)
        {
            var r = new float[w * h * 3];
            for (int i = 0, n = w * h; i < n; i++) { r[i * 3] = rgba[i * 4] / 255f; r[i * 3 + 1] = rgba[i * 4 + 1] / 255f; r[i * 3 + 2] = rgba[i * 4 + 2] / 255f; }
            return r;
        }

        /// One tile with its halo as 3 planes; outside the texture the edge pixels repeat.
        public static float[] TileChw(float[] src, int w, int h, int x0, int y0, int tw, int th, int halo)
        {
            int pw = tw + 2 * halo, ph = th + 2 * halo, n = pw * ph;
            var t = new float[n * 3];
            for (int y = 0; y < ph; y++)
            {
                int sy = Math.Min(h - 1, Math.Max(0, y0 + y - halo));
                for (int x = 0; x < pw; x++)
                {
                    int sx = Math.Min(w - 1, Math.Max(0, x0 + x - halo)), s = (sy * w + sx) * 3, d = y * pw + x;
                    t[d] = src[s]; t[n + d] = src[s + 1]; t[2 * n + d] = src[s + 2];
                }
            }
            return t;
        }

        /// The colour anchor: hr += bilinear_up(gaussian(src - box_down(hr))), then clamp to 0..1.
        public static void Anchor(float[] hr, float[] src, int w, int h, int s, float sigma)
        {
            int W = w * s;
            var diff = new float[w * h * 3];
            float inv = 1f / (s * s);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float r = 0, g = 0, b = 0;
                    for (int dy = 0; dy < s; dy++)
                    {
                        int p = ((y * s + dy) * W + x * s) * 3;
                        for (int dx = 0; dx < s; dx++, p += 3) { r += hr[p]; g += hr[p + 1]; b += hr[p + 2]; }
                    }
                    int q = (y * w + x) * 3;
                    diff[q] = src[q] - r * inv; diff[q + 1] = src[q + 1] - g * inv; diff[q + 2] = src[q + 2] - b * inv;
                }
            GaussianReflect(diff, w, h, sigma);
            float[] up = Bilinear(diff, w, h, s, 3);
            for (int i = 0; i < hr.Length; i++) hr[i] = Math.Min(1f, Math.Max(0f, hr[i] + up[i]));
        }

        /// Separable gaussian (radius ceil(3 sigma)), mirrored at the borders the way OpenCV's BORDER_REFLECT does (fedcba|abcdef). In place.
        public static void GaussianReflect(float[] a, int w, int h, float sigma)
        {
            int r = (int)Math.Ceiling(sigma * 3);
            var k = new float[2 * r + 1];
            double sum = 0;
            for (int i = -r; i <= r; i++) sum += k[i + r] = (float)Math.Exp(-i * i / (2.0 * sigma * sigma));
            for (int i = 0; i < k.Length; i++) k[i] = (float)(k[i] / sum);
            var t = new float[a.Length];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (int d = -r; d <= r; d++)
                    {
                        int p = (y * w + Reflect(x + d, w)) * 3; float kv = k[d + r];
                        s0 += a[p] * kv; s1 += a[p + 1] * kv; s2 += a[p + 2] * kv;
                    }
                    int q = (y * w + x) * 3; t[q] = s0; t[q + 1] = s1; t[q + 2] = s2;
                }
            });
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (int d = -r; d <= r; d++)
                    {
                        int p = (Reflect(y + d, h) * w + x) * 3; float kv = k[d + r];
                        s0 += t[p] * kv; s1 += t[p + 1] * kv; s2 += t[p + 2] * kv;
                    }
                    int q = (y * w + x) * 3; a[q] = s0; a[q + 1] = s1; a[q + 2] = s2;
                }
            });
        }

        static int Reflect(int i, int n)
        {
            if (n == 1) return 0;
            while (i < 0 || i >= n) i = i < 0 ? -i - 1 : 2 * n - i - 1;
            return i;
        }

        /// Bilinear upscale by s with pixel centres ((x + 0.5) / s - 0.5), clamped at the edges. c channels, pixel-major.
        public static float[] Bilinear(float[] a, int w, int h, int s, int c)
        {
            int W = w * s, H = h * s;
            var r = new float[W * H * c];
            var x0 = new int[W]; var x1 = new int[W]; var fx = new float[W];
            for (int x = 0; x < W; x++) Coord(x, s, w, out x0[x], out x1[x], out fx[x]);
            for (int y = 0; y < H; y++)
            {
                Coord(y, s, h, out int y0, out int y1, out float fy);
                for (int x = 0; x < W; x++)
                {
                    int a00 = (y0 * w + x0[x]) * c, a01 = (y0 * w + x1[x]) * c, a10 = (y1 * w + x0[x]) * c, a11 = (y1 * w + x1[x]) * c, d = (y * W + x) * c;
                    for (int k = 0; k < c; k++)
                    {
                        float top = a[a00 + k] * (1 - fx[x]) + a[a01 + k] * fx[x], bot = a[a10 + k] * (1 - fx[x]) + a[a11 + k] * fx[x];
                        r[d + k] = top * (1 - fy) + bot * fy;
                    }
                }
            }
            return r;
        }

        static void Coord(int o, int s, int n, out int i0, out int i1, out float f)
        {
            float x = (o + 0.5f) / s - 0.5f;
            if (x < 0) x = 0; if (x > n - 1) x = n - 1;
            i0 = (int)Math.Floor(x); i1 = Math.Min(i0 + 1, n - 1); f = x - i0;
        }

        /// The scaled-up alpha: all opaque stays opaque; a 0/255-only mask is thresholded at half (cut-outs keep their place and hard edge);
        /// anything else is bilinear.
        public static byte[] Alpha(byte[] rgba, int w, int h, int s)
        {
            int n = w * h, W = w * s, H = h * s;
            var r = new byte[W * H];
            bool opaque = true, binary = true;
            for (int i = 0; i < n; i++) { byte a = rgba[i * 4 + 3]; if (a != 255) { opaque = false; if (a != 0) binary = false; } }
            if (opaque) { for (int i = 0; i < r.Length; i++) r[i] = 255; return r; }
            var a1 = new float[n];
            for (int i = 0; i < n; i++) a1[i] = rgba[i * 4 + 3];
            float[] up = Bilinear(a1, w, h, s, 1);
            for (int i = 0; i < r.Length; i++)
                r[i] = binary ? (byte)(up[i] >= 127.5f ? 255 : 0) : (byte)Math.Min(255, Math.Max(0, (int)Math.Floor(up[i] + 0.5f)));
            return r;
        }

        public static byte[] ToRgba(float[] rgb, byte[] alpha, int w, int h)
        {
            var r = new byte[w * h * 4];
            for (int i = 0, n = w * h; i < n; i++)
            {
                r[i * 4] = B(rgb[i * 3]); r[i * 4 + 1] = B(rgb[i * 3 + 1]); r[i * 4 + 2] = B(rgb[i * 3 + 2]); r[i * 4 + 3] = alpha[i];
            }
            return r;
        }

        static byte B(float v) { int i = (int)Math.Floor(v * 255f + 0.5f); return (byte)(i < 0 ? 0 : i > 255 ? 255 : i); }

        /// Edge-preserving smoothing for DXT1 block noise: weights exp(-d^2 / 2 ss^2) * exp(-c^2 / 2 sc^2), c = the summed absolute RGB step.
        public static float[] Bilateral(float[] a, int w, int h, int radius, float sigmaSpace, float sigmaColor)
        {
            var r = new float[a.Length];
            float gs = -0.5f / (sigmaSpace * sigmaSpace), gc = -0.5f / (sigmaColor * sigmaColor);
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int p = (y * w + x) * 3;
                    float s0 = 0, s1 = 0, s2 = 0, ws = 0;
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int yy = y + dy; if (yy < 0 || yy >= h) continue;
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int xx = x + dx; if (xx < 0 || xx >= w || dx * dx + dy * dy > radius * radius) continue;
                            int q = (yy * w + xx) * 3;
                            float c = Math.Abs(a[q] - a[p]) + Math.Abs(a[q + 1] - a[p + 1]) + Math.Abs(a[q + 2] - a[p + 2]);
                            float wt = (float)Math.Exp((dx * dx + dy * dy) * gs + c * c * gc);
                            s0 += a[q] * wt; s1 += a[q + 1] * wt; s2 += a[q + 2] * wt; ws += wt;
                        }
                    }
                    r[p] = s0 / ws; r[p + 1] = s1 / ws; r[p + 2] = s2 / ws;
                }
            });
            return r;
        }

        /// Catmull-Rom bicubic upscale by s (pixel centres as Bilinear, edges clamped), RGB.
        public static float[] Bicubic(float[] a, int w, int h, int s)
        {
            int W = w * s, H = h * s;
            var t = new float[W * h * 3];
            var r = new float[W * H * 3];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    float fx = (x + 0.5f) / s - 0.5f; int ix = (int)Math.Floor(fx); float u = fx - ix;
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (int k = -1; k <= 2; k++)
                    {
                        float wt = Cubic(k - u); int sx = Math.Min(w - 1, Math.Max(0, ix + k)), p = (y * w + sx) * 3;
                        s0 += a[p] * wt; s1 += a[p + 1] * wt; s2 += a[p + 2] * wt;
                    }
                    int q = (y * W + x) * 3; t[q] = s0; t[q + 1] = s1; t[q + 2] = s2;
                }
            });
            Parallel.For(0, H, y =>
            {
                float fy = (y + 0.5f) / s - 0.5f; int iy = (int)Math.Floor(fy); float v = fy - iy;
                for (int x = 0; x < W; x++)
                {
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (int k = -1; k <= 2; k++)
                    {
                        float wt = Cubic(k - v); int sy = Math.Min(h - 1, Math.Max(0, iy + k)), p = (sy * W + x) * 3;
                        s0 += t[p] * wt; s1 += t[p + 1] * wt; s2 += t[p + 2] * wt;
                    }
                    int q = (y * W + x) * 3; r[q] = s0; r[q + 1] = s1; r[q + 2] = s2;
                }
            });
            return r;
        }

        static float Cubic(float x)
        {
            x = Math.Abs(x);
            if (x < 1) return 1.5f * x * x * x - 2.5f * x * x + 1;
            if (x < 2) return -0.5f * x * x * x + 2.5f * x * x - 4 * x + 2;
            return 0;
        }

        /// An RGBA8 image reduced by a whole factor k (width and height multiples of k), for an enhancer's 4x brought down to a size cap
        /// (the Untamed gear: 4x then 1/2 is a net 2x, the layout kept): the colour by Lanczos-3 (separable, 6k taps, edges clamped,
        /// in the texture's own sRGB values as the enhancer works, results clamped to 0..255), the alpha by the k x k box average (a 0/255-only
        /// alpha thresholded at half again, so a cut-out keeps its place and hard edge). Same bytes on every run.
        public static byte[] Downscale(byte[] rgba, int width, int height, int k, out int outWidth, out int outHeight)
        {
            Check(rgba, width, height);
            if (k < 1 || width % k != 0 || height % k != 0) throw new ArgumentException("bad reduction " + k + " of " + width + " x " + height);
            int W = width / k, H = height / k;
            outWidth = W; outHeight = H;
            if (k == 1) return (byte[])rgba.Clone();
            // the taps: the same for every output pixel (a whole factor), from k * o - 3k + 1 to k * o + 4k - 2 around the block's centre
            int first = -3 * k + 1, n = 7 * k - 2;
            var wt = new float[n];
            double c = (k - 1) / 2.0, sum = 0;
            for (int j = 0; j < n; j++) sum += wt[j] = (float)Lanczos3((first + j - c) / k);
            for (int j = 0; j < n; j++) wt[j] = (float)(wt[j] / sum);
            var t = new float[height * W * 3];
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (int j = 0; j < n; j++)
                    {
                        int sx = Math.Min(width - 1, Math.Max(0, x * k + first + j)), p = (y * width + sx) * 4; float v = wt[j];
                        s0 += rgba[p] * v; s1 += rgba[p + 1] * v; s2 += rgba[p + 2] * v;
                    }
                    int q = (y * W + x) * 3; t[q] = s0; t[q + 1] = s1; t[q + 2] = s2;
                }
            });
            bool opaque = true, binary = true;
            for (int i = 3; i < rgba.Length; i += 4) { byte a = rgba[i]; if (a != 255) { opaque = false; if (a != 0) binary = false; } }
            var o = new byte[W * H * 4];
            Parallel.For(0, H, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (int j = 0; j < n; j++)
                    {
                        int sy = Math.Min(height - 1, Math.Max(0, y * k + first + j)), p = (sy * W + x) * 3; float v = wt[j];
                        s0 += t[p] * v; s1 += t[p + 1] * v; s2 += t[p + 2] * v;
                    }
                    int d = (y * W + x) * 4;
                    o[d] = B8(s0); o[d + 1] = B8(s1); o[d + 2] = B8(s2);
                    if (opaque) { o[d + 3] = 255; continue; }
                    int a = 0;
                    for (int dy = 0; dy < k; dy++) for (int dx = 0; dx < k; dx++) a += rgba[((y * k + dy) * width + x * k + dx) * 4 + 3];
                    o[d + 3] = binary ? (byte)(2 * a >= 255 * k * k ? 255 : 0) : (byte)((a + k * k / 2) / (k * k));
                }
            });
            return o;
        }

        static double Lanczos3(double x)
        {
            x = Math.Abs(x);
            if (x < 1e-9) return 1;
            if (x >= 3) return 0;
            double px = Math.PI * x;
            return 3 * Math.Sin(px) * Math.Sin(px / 3) / (px * px);
        }

        static byte B8(float v) { int i = (int)Math.Floor(v + 0.5f); return (byte)(i < 0 ? 0 : i > 255 ? 255 : i); }
    }

    /// How good gear textures are by the enhancer that made them (a gear import's "enhanced" Id, UnleashedGear / UntamedGear GearState):
    /// 0 none (the disc's size), 1 the classic fallback (UnGearEnhancerClassic: no network), 2 the network (UnGearSrEnhancer.MethodId: the
    /// GPU and the CPU run share it) or any other enhancer (a later method).
    public static class UnGearEnhancerRank
    {
        public static int Of(string id) => string.IsNullOrEmpty(id) ? 0 : id == UnGearEnhancerClassic.MethodId ? 1 : 2;

        /// An import whose textures `had` made is out of date on a machine that would enhance with `want`: `want` ranks higher, or is
        /// another method of the same rank (never when it ranks lower: a machine without a GPU does not offer a network import again).
        public static bool Outdated(string had, string want)
        {
            int rh = Of(had), rw = Of(want);
            return rh < rw || rh == rw && (had ?? "") != (want ?? "");
        }
    }
}
