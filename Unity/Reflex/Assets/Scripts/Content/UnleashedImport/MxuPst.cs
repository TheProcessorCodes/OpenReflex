// MX Unleashed (PS2, 2004) .pst texture decoded to the RGBA8 image UnDxt.Decode gives for a PC .dxt:
//   u16 2, u16 flag (2, or 0 on some effect textures), u32 format (0x28 = 8 bit, 256 colours; 0x2e = 4 bit, 16 colours),
//   colours x { R, G, B, A } (A 0x80 = opaque), u32 mips, mips x { u32 w, u32 h, u32 size, u32 0, pixels } smallest first.
// The 256 colour table is in the GS's CSM1 order (index bits 3 and 4 change places); the 16 colour one is in order. Pixels are stored
// row by row from the top, not swizzled; a 4 bit byte holds the left pixel in its low half.
// Out: the largest level, rows in stored order (as the PC decoder), alpha doubled to 0-255.
// The animated texture .atm is the PC .atx with .pst frames: u32 1, u32 frames, u32 0, then whole .pst files (Frames).
using System;
using System.Collections.Generic;

namespace Reflex.Port.Content.UnleashedImport
{
    public static class MxuPst
    {
        static uint Rd32(byte[] b, long p) => (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24);

        /// The PC .dxt starts with u32 2 as well, but has none of these two formats.
        public static bool Is(byte[] b) => b != null && b.Length >= 8 && b[0] == 2 && b[1] == 0 && (Rd32(b, 4) == 0x28 || Rd32(b, 4) == 0x2e);

        /// The end of the .pst that starts at `at` (-1: not a whole one), and its largest level.
        static long End(byte[] b, long at, out int bpp, out int w, out int h, out long data)
        {
            bpp = 0; w = 0; h = 0; data = 0;
            long size = b.Length;
            if (at < 0 || size - at < 8 || b[at] != 2 || b[at + 1] != 0) return -1;
            uint format = Rd32(b, at + 4);
            if (format != 0x28 && format != 0x2e) return -1;
            bpp = format == 0x28 ? 8 : 4;
            long p = at + 8 + (4L << bpp);
            if (size - p < 4) return -1;
            uint nm = Rd32(b, p); p += 4;
            if (nm == 0 || nm > 16) return -1;
            for (uint i = 0; i < nm; i++)
            {
                if (size - p < 16) return -1;
                uint mw = Rd32(b, p), mh = Rd32(b, p + 4), ms = Rd32(b, p + 8);
                p += 16;
                if (mw == 0 || mh == 0 || mw > 16384 || mh > 16384 || ms != (ulong)mw * mh * (uint)bpp / 8 || (ulong)(size - p) < ms) return -1;
                w = (int)mw; h = (int)mh; data = p;
                p += ms;
            }
            return p;
        }

        /// The frames of a PS2 animated texture (.atm), each a whole .pst for Decode; null where the bytes are not one (a PC .atx:
        /// its frames are .dxt files). A file cut short gives the whole frames before the cut, as the PC reader.
        public static List<byte[]> Frames(byte[] b)
        {
            if (b == null || b.Length < 20 || Rd32(b, 0) != 1 || End(b, 12, out _, out _, out _, out _) < 0) return null;
            uint count = Rd32(b, 4); long o = 12; var frames = new List<byte[]>();
            for (uint i = 0; i < count; i++)
            {
                long q = End(b, o, out _, out _, out _, out _);
                if (q < 0) break;
                var f = new byte[q - o]; Buffer.BlockCopy(b, (int)o, f, 0, f.Length); frames.Add(f); o = q;
            }
            return frames;
        }

        /// The .pst with each level's two sizes in the order Decode reads them (width, height). The disc stores a level as
        /// { u32 height, u32 width, ... }: the Xbox disc's .dxt of the same picture is 256 x 128 where the .pst says 128, 256 (track
        /// banners), 128 x 1024 where it says 1024, 128 (every ecosystem atlas: the trees, bushes and grasses and their billboards).
        /// Decode took the first for the width, so every picture that is not square came out as stripes: a tree's leaves and bark were
        /// noise ("faded, see-through" pines). Square pictures (most) are the same either way and come back as they are.
        /// MxuVolume applies this to every level (the nationals since MxuScenery 7, the free ride maps since 8, supercross since 9).
        public static byte[] Upright(byte[] b)
        {
            if (!Is(b) || End(b, 0, out int bpp, out _, out _, out _) < 0) return b;
            long p = 8 + (4L << bpp); uint nm = Rd32(b, p); p += 4;
            byte[] o = null;
            for (uint i = 0; i < nm; i++)
            {
                uint first = Rd32(b, p), second = Rd32(b, p + 4), size = Rd32(b, p + 8);
                if (first != second)
                {
                    if (o == null) o = (byte[])b.Clone();
                    Buffer.BlockCopy(b, (int)p + 4, o, (int)p, 4); Buffer.BlockCopy(b, (int)p, o, (int)p + 4, 4);
                }
                p += 16 + size;
            }
            return o ?? b;
        }

        /// null where the bytes are not a whole .pst (as UnDxt.Decode for a .dxt it cannot read).
        public static UnDxtImage Decode(byte[] b)
        {
            if (!Is(b) || End(b, 0, out int bpp, out int w, out int h, out long data) < 0) return null;
            int colours = 1 << bpp;
            var pal = new byte[colours * 4];
            for (int i = 0; i < colours; i++)
            {
                int k = bpp == 8 ? (i & 0xe7) | (i & 0x08) << 1 | (i & 0x10) >> 1 : i, c = 8 + k * 4;
                pal[i * 4] = b[c]; pal[i * 4 + 1] = b[c + 1]; pal[i * 4 + 2] = b[c + 2]; pal[i * 4 + 3] = (byte)Math.Min(b[c + 3] * 2, 255);
            }
            var img = new UnDxtImage { width = w, height = h, rgba = new byte[(long)w * h * 4] };
            var o = img.rgba; int count = w * h;
            for (int i = 0; i < count; i++)
            {
                int k = bpp == 8 ? b[data + i] : (b[data + (i >> 1)] >> ((i & 1) * 4)) & 15;
                o[i * 4] = pal[k * 4]; o[i * 4 + 1] = pal[k * 4 + 1]; o[i * 4 + 2] = pal[k * 4 + 2]; o[i * 4 + 3] = pal[k * 4 + 3];
            }
            return img;
        }
    }
}
