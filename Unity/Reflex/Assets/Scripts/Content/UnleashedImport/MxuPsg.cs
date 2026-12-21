// MX Unleashed (PS2, 2004) .psg model read into the UnDxg object the PC .dxg reader fills, so the scenery converter takes either.
// The header is the PC file's, byte for byte, plus one block of quantisation scales:
//   "psg\0", u32 version (5), u32 nodes x { char[128] name, f32[16] matrix, f32[3] centre, f32[3] extent, f32 radius, i32 parent },
//   u32 textures x char[64], f32[8] scales ([0] position, [1] normal = 1/127, [2] u, [3] v = 1/2047), u8 groups, u8 skin flags, u8, u8,
//   groups x { f32 lod distance, u32 surfaces x surface },
//   skinned (flag bit 0 or more than one node): u32 palettes (bit 31 explicit, bit 30 zero) x { u32 n, u8[n] }, a palette byte per surface.
// A surface: u32 material, u32 flags (the PC bits: 1 position, 2 normal, 4 uv, 8 colour, 0x10 second uv), u32 nfloats, u8, f32[nfloats],
// u16 vertices, u16 strips, u32 length, then that many bytes of VIF1 codes. The codes fill one VU1 buffer after the other, each ended by
// MSCNT / MSCAL / MSCALF; a buffer's UNPACKs are
//   V4-32 x 1          the GIF tag (not needed)
//   V4-16 x n          x, y, z (signed, x scale[0]) and w: bit 15 = ADC (the triangle ending at this vertex is not drawn),
//                      bits 4-14 = palette slot + 1 (static models: 1)
//   V3-8  x n          normal (signed, x scale[1])
//   V2-16 x n          u, v (signed, x scale[2] / scale[3]; v from the top as on PC); a second one is the second set
//   V4-8  x n          colour R, G, B, A at half the PC file's values (the models both games have: PS2 = (PC + 1) / 2 in every
//                      channel, so 0x40 is the PC's 0x80 = 1.0 and alpha 0x80 its 255) (V4-5: 5:5:5:1)
// There is no index buffer: the vertices are stored in strip order, a buffer is one triangle strip with ADC restarts, and a strip that
// runs on into the next buffer repeats its last two vertices there. Odd triangles are turned (as PC strips).
// What comes out is what UnDxg.Parse gives for a PC file with float streams: slot 0 float3 positions (already scaled, so the surface
// has no quantisation), slot 1 float3 normals, slot 3 / 10 float2 uvs, slot 2 D3DCOLOR (B, G, R, A bytes, each doubled to
// the PC's scale, at most 255), slot 4 float1 palette slots on skinned models, and `indices` as one strip for UnDxg.StripTris:
// the drawn runs joined by repeated indices (StripTris drops those triangles) and padded so every run keeps its own winding.
using System;
using System.Collections.Generic;

namespace Reflex.Port.Content.UnleashedImport
{
    public static class MxuPsg
    {
        public static bool Is(byte[] b) => b != null && b.Length >= 12 && b[0] == (byte)'p' && b[1] == (byte)'s' && b[2] == (byte)'g' && b[3] == 0;

        sealed class R
        {
            public readonly byte[] b; public int o;
            public R(byte[] b) { this.b = b; }
            public void Need(long n) { if (n < 0 || o + n > b.Length) throw new UnValueError("MX Unleashed model: truncated at " + o); }
            public int U8() { Need(1); return b[o++]; }
            public int U16() { Need(2); int v = b[o] | b[o + 1] << 8; o += 2; return v; }
            public uint U32() { Need(4); uint v = BitConverter.ToUInt32(b, o); o += 4; return v; }
            public int I32() { Need(4); int v = BitConverter.ToInt32(b, o); o += 4; return v; }
            public float F32() { Need(4); float v = BitConverter.ToSingle(b, o); o += 4; return v; }
            public byte[] Raw(long n) { Need(n); var r = new byte[n]; Buffer.BlockCopy(b, o, r, 0, (int)n); o += (int)n; return r; }
            public string CStr(int n) { Need(n); string s = UnNum.CStr(b, o, n); o += n; return s; }
        }

        public static UnDxg Parse(byte[] b)
        {
            if (!Is(b)) throw new UnValueError("bad magic");
            var r = new R(b) { o = 4 };
            var m = new UnDxg { magic = "psg", version = r.U32() };
            uint nn = r.U32();
            r.Need(nn * 224L);
            for (uint i = 0; i < nn; i++)
            {
                var n = new UnDxgNode { name = r.CStr(128), matrix = new float[16] };
                for (int k = 0; k < 16; k++) n.matrix[k] = r.F32();
                r.o += 28;
                n.parent = r.I32();
                m.nodes.Add(n);
            }
            uint nt = r.U32();
            r.Need(nt * 64L);
            for (uint i = 0; i < nt; i++) m.textures.Add(r.CStr(64));
            var quant = new float[8];
            for (int i = 0; i < 8; i++) quant[i] = r.F32();
            int ngroups = r.U8(), fl = r.U8(); r.U8(); r.U8();
            bool skinned = (fl & 1) != 0 || m.nodes.Count > 1;
            for (int g = 0; g < ngroups; g++)
            {
                var grp = new UnDxgGroup { lodDist = r.F32() };
                uint ns = r.U32();
                for (uint s = 0; s < ns; s++) grp.surfaces.Add(Surface(r, quant, skinned));
                m.groups.Add(grp);
            }
            if (skinned)
            {
                uint cnt = r.U32();
                bool explicitPal = (cnt & 0x80000000) != 0, zero = (cnt & 0x40000000) != 0;
                cnt &= 0x3fffffff;
                m.palettes = new List<byte[]>();
                for (uint i = 0; i < cnt; i++) m.palettes.Add(r.Raw(r.U32()));
                foreach (var grp in m.groups)
                    foreach (var s in grp.surfaces)
                        s.palette = explicitPal ? r.U8() : zero ? 0 : (int?)null;
            }
            m.end = r.o;
            return m;
        }

        /// The vertices of one surface, buffer after buffer. A stream some buffer lacks is filled with its neutral value there.
        sealed class Streams
        {
            public int count;
            public readonly List<float> pos = new List<float>();
            public readonly List<int> slot = new List<int>();
            public List<float> nrm, uv, uv2; public List<byte> col;
            public readonly List<int> strip = new List<int>();

            public static void Fill<T>(ref List<T> l, int n, bool create, params T[] neutral)
            {
                if (l == null) { if (!create) return; l = new List<T>(); }
                int want = n * neutral.Length;
                while (l.Count < want) l.Add(neutral[l.Count % neutral.Length]);
            }

            /// The drawn vertices first..last (one run of the strip) whose first vertex is at an even (0) or odd (1) place of its
            /// buffer: joined to the strip so far through repeated indices, at a place of the same parity.
            public void Run(int first, int last, int parity)
            {
                if (strip.Count > 0) { strip.Add(strip[strip.Count - 1]); strip.Add(first); }
                if ((strip.Count & 1) != parity) strip.Add(first);
                for (int v = first; v <= last; v++) strip.Add(v);
            }
        }

        /// One VU1 buffer's UNPACKs: (offset, count) of the payloads kept; n = -1 where the buffer has none.
        struct Buf
        {
            public int pos, npos, nrm, nnrm, uv, nuv, uv2, nuv2, col, ncol; public bool col555;
            public static Buf Empty() => new Buf { npos = -1, nnrm = -1, nuv = -1, nuv2 = -1, ncol = -1 };
        }

        static UnDxgSurface Surface(R r, float[] quant, bool skinned)
        {
            var s = new UnDxgSurface { material = r.U32() };
            s.flags = r.U32();
            uint nf = r.U32(); r.U8();
            r.Need(nf * 4L); r.o += (int)nf * 4;
            r.U16(); r.U16();   // the stored vertex and strip counts: the packets say the same
            uint len = r.U32();
            r.Need(len);
            int o = r.o, end = r.o + (int)len;
            r.o = end;
            byte[] d = r.b;
            var v = new Streams(); var cur = Buf.Empty();
            while (o + 4 <= end)
            {
                int imm = d[o] | d[o + 1] << 8, num = d[o + 2], cmd = d[o + 3];
                o += 4;
                if ((cmd & 0x60) == 0x60)
                {
                    int vn = (cmd >> 2) & 3, vl = cmd & 3, n = num == 0 ? 256 : num;
                    int size = vl == 3 ? n * 2 : n * (vn + 1) * (32 >> vl) / 8;
                    int padded = (size + 3) & ~3;
                    if (o + padded > end) throw new UnValueError("MX Unleashed model: an UNPACK runs over its packet at " + o);
                    int fmt = cmd & 0xf;
                    if (fmt == 0xd && cur.npos < 0) { cur.pos = o; cur.npos = n; }
                    else if (fmt == 0xa && cur.nnrm < 0) { cur.nrm = o; cur.nnrm = n; }
                    else if (fmt == 0x5 && cur.nuv < 0) { cur.uv = o; cur.nuv = n; }
                    else if (fmt == 0x5 && cur.nuv2 < 0) { cur.uv2 = o; cur.nuv2 = n; }
                    else if ((fmt == 0xe || fmt == 0xf) && cur.ncol < 0) { cur.col = o; cur.ncol = n; cur.col555 = fmt == 0xf; }
                    o += padded;
                }
                else if (cmd == 0x14 || cmd == 0x15 || cmd == 0x17) { Flush(d, ref cur, v, quant); cur = Buf.Empty(); }   // MSCAL, MSCALF, MSCNT
                else if (cmd == 0x20) o += 4;                               // STMASK
                else if (cmd == 0x30 || cmd == 0x31) o += 16;               // STROW, STCOL
                else if (cmd == 0x4a) o += (num == 0 ? 256 : num) * 8;      // MPG
                else if (cmd == 0x50 || cmd == 0x51) o += (imm == 0 ? 65536 : imm) * 16;   // DIRECT, DIRECTHL
                else
                {
                    int c = cmd & 0x7f;   // NOP, STCYCL, OFFSET, BASE, ITOP, STMOD, MSKPATH3, MARK, FLUSHE, FLUSH, FLUSHA
                    if (!(c <= 7 || c == 0x10 || c == 0x11 || c == 0x13)) throw new UnValueError("MX Unleashed model: unknown VIF code 0x" + cmd.ToString("x") + " at " + (o - 4));
                }
            }
            if (o != end) throw new UnValueError("MX Unleashed model: the VIF codes do not end with their packet at " + o);
            Flush(d, ref cur, v, quant);

            int nv = v.count;
            if (nv > 65535) throw new UnValueError("MX Unleashed model: a surface of " + nv + " vertices");
            Streams.Fill(ref v.nrm, nv, false, 0f, 1f, 0f); Streams.Fill(ref v.uv, nv, false, 0f, 0f); Streams.Fill(ref v.uv2, nv, false, 0f, 0f);
            Streams.Fill(ref v.col, nv, false, (byte)128, (byte)128, (byte)128, (byte)255);
            s.nverts = nv;
            // no triangle at all: one that StripTris drops (an empty strip would make it draw the vertices in file order)
            s.indices = v.strip.Count > 0 ? v.strip.ToArray() : nv > 0 ? new int[3] : new int[0];
            var types = new int[16];
            for (int i = 0; i < 16; i++) types[i] = 2;
            void Floats(int slot, int type, List<float> l)
            {
                var raw = new byte[l.Count * 4];
                Buffer.BlockCopy(l.ToArray(), 0, raw, 0, raw.Length);
                types[slot] = type; s.attrs[slot] = new KeyValuePair<int, byte[]>(type, raw);
            }
            Floats(0, 0x32, v.pos);
            if (v.nrm != null) Floats(1, 0x32, v.nrm);
            if (v.col != null) { types[2] = 0x40; s.attrs[2] = new KeyValuePair<int, byte[]>(0x40, v.col.ToArray()); }
            if (v.uv != null) Floats(3, 0x22, v.uv);
            if (skinned)
            {
                var slots = new List<float>(nv);
                foreach (int k in v.slot) slots.Add(k);
                Floats(4, 0x12, slots);
                s.flags |= 0x40;
            }
            if (v.uv2 != null) Floats(10, 0x22, v.uv2);
            s.types = types;
            return s;
        }

        static void Flush(byte[] d, ref Buf c, Streams v, float[] quant)
        {
            int n = c.npos;
            if (n < 0) return;
            if ((c.nnrm >= 0 && c.nnrm != n) || (c.nuv >= 0 && c.nuv != n) || (c.nuv2 >= 0 && c.nuv2 != n) || (c.ncol >= 0 && c.ncol != n))
                throw new UnValueError("MX Unleashed model: a packet's streams differ in length");
            int first = v.count;
            // the streams this buffer brings: there from the surface's first vertex on (neutral values before)
            Streams.Fill(ref v.nrm, first, c.nnrm >= 0, 0f, 1f, 0f); Streams.Fill(ref v.uv, first, c.nuv >= 0, 0f, 0f); Streams.Fill(ref v.uv2, first, c.nuv2 >= 0, 0f, 0f);
            Streams.Fill(ref v.col, first, c.ncol >= 0, (byte)128, (byte)128, (byte)128, (byte)255);
            double ps = quant[0], ns = quant[1], us = quant[2], vs = quant[3];
            int run = -1;
            for (int i = 0; i < n; i++)
            {
                int p = c.pos + i * 8;
                for (int k = 0; k < 3; k++) v.pos.Add((float)((short)(d[p + k * 2] | d[p + k * 2 + 1] << 8) * ps));
                int w = d[p + 6] | d[p + 7] << 8;
                v.slot.Add(((w & 0x7fff) >> 4) - 1);
                if (c.nnrm >= 0) for (int k = 0; k < 3; k++) v.nrm.Add((float)((sbyte)d[c.nrm + i * 3 + k] * ns));
                if (c.nuv >= 0) { v.uv.Add((float)(S16(d, c.uv + i * 4) * us)); v.uv.Add((float)(S16(d, c.uv + i * 4 + 2) * vs)); }
                if (c.nuv2 >= 0) { v.uv2.Add((float)(S16(d, c.uv2 + i * 4) * us)); v.uv2.Add((float)(S16(d, c.uv2 + i * 4 + 2) * vs)); }
                if (c.ncol >= 0)
                {
                    int cr, cg, cb, ca;
                    if (c.col555) { int x = d[c.col + i * 2] | d[c.col + i * 2 + 1] << 8; cr = (x & 31) << 3; cg = ((x >> 5) & 31) << 3; cb = ((x >> 10) & 31) << 3; ca = (x >> 15) * 0x80; }
                    else { int q = c.col + i * 4; cr = d[q]; cg = d[q + 1]; cb = d[q + 2]; ca = d[q + 3]; }
                    v.col.Add((byte)Math.Min(cb * 2, 255)); v.col.Add((byte)Math.Min(cg * 2, 255)); v.col.Add((byte)Math.Min(cr * 2, 255)); v.col.Add((byte)Math.Min(ca * 2, 255));
                }
                if (i < 2) continue;
                bool draw = (w & 0x8000) == 0;
                if (draw && run < 0) run = i - 2;
                if (run >= 0 && (!draw || i == n - 1)) { v.Run(first + run, first + (draw ? i : i - 1), run & 1); run = -1; }
            }
            v.count += n;
            // the streams this buffer lacks
            Streams.Fill(ref v.nrm, v.count, false, 0f, 1f, 0f); Streams.Fill(ref v.uv, v.count, false, 0f, 0f); Streams.Fill(ref v.uv2, v.count, false, 0f, 0f);
            Streams.Fill(ref v.col, v.count, false, (byte)128, (byte)128, (byte)128, (byte)255);
        }

        static int S16(byte[] d, int o) => (short)(d[o] | d[o + 1] << 8);
    }
}
