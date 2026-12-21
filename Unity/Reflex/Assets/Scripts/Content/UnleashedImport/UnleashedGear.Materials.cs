// MX vs ATV Unleashed rider gear, the material side (UnleashedGear.cs): a piece's texture decoded (UnDxt), sent through the enhancer
// (UnGearEnhance.cs) and written as its diffuse map, the flat SFX maps, the mod.json material entry, and the colourway names.
// Unleashed's gear materials (Data\Rider\Tex\<texture>.dxm) are two passes: the texture (alpha blended, but the gear textures are opaque
// DXT1) and the mud overlay (<Slot>_Mud, scrolled in by the game's MudAnimator: Reflex dirties its riders its own way). No specular or
// normal maps: Reflex's gear programs get a flat SFX map of the slot (the same values as UntamedGear.Materials.cs, where measured on
// Reflex's own gear) and their flat normal. Roles: jersey (Jersey_FNL; "plate": the name / number at the suit's second UV set), helmet,
// boots, goggles (Goggle_FNL: Unleashed paints its lens and strap into the one texture, so the whole of it is one opaque material).
// Unity-free.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UnleashedImport
{
    public static partial class UnleashedGear
    {
        internal sealed class Img { public int w, h; public byte[] px; }

        /// A piece's texture decoded at the disc's size (RGBA8, rows top first), or null with the reason.
        internal static (int w, int h, byte[] px)? Decode(UnPak pak, string texture, out string problem)
        {
            problem = null;
            string name = TexDir + texture + ".dxt";
            if (!pak.Has(name)) { problem = "its texture " + name + " is not in " + PakName; return null; }
            UnDxtImage img;
            try { img = UnDxt.Decode(pak.Read(name)); }
            catch (Exception e) when (e is IOException || e is IndexOutOfRangeException || e is ArgumentException) { img = null; }
            if (img == null || img.width < 4 || img.height < 4) { problem = "its texture " + name + " does not decode"; return null; }
            return (img.width, img.height, img.rgba);
        }

        /// The texture through the enhancer (the contract: a whole multiple of the size, the layout kept), always opaque (the disc's gear
        /// textures are; a stray alpha would cut holes in Reflex's programs). An enhancer that breaks the contract fails the piece.
        static Img Enhance((int w, int h, byte[] px) src, string slot, IUnGearEnhancer enhancer)
        {
            var o = new Img { w = src.w, h = src.h, px = (byte[])src.px.Clone() };
            if (enhancer != null)
            {
                var px = enhancer.Enhance(o.px, o.w, o.h, slot, out int ow, out int oh);
                if (px == null || ow < o.w || oh < o.h || ow % o.w != 0 || oh % o.h != 0 || ow / o.w != oh / o.h || px.Length != (long)ow * oh * 4)
                    throw new InvalidDataException("the texture enhancer " + enhancer.Id + " returned " + (px == null ? "nothing" : ow + " x " + oh + " (" + px.Length + " bytes)") + " for " + o.w + " x " + o.h);
                o = new Img { w = ow, h = oh, px = px };
            }
            for (int i = 3; i < o.px.Length; i += 4) o.px[i] = 255;
            return o;
        }

        // ------------------------------------------------------------------------------------------ maps
        /// The maps of one folder (maps/<name>.png), each written once; two names with the same bytes share one file.
        internal sealed class MapOut
        {
            public string folder; public UnleashedGearResult res;
            readonly Dictionary<string, string> _written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, string> _byContent = new Dictionary<string, string>(StringComparer.Ordinal);
            public string Write(string entryName, Img img)
            {
                string entry = "maps/" + Safe(entryName) + ".png";
                if (_written.TryGetValue(entry, out var at)) return at;
                var png = AliveBikeMaps.Png(img.w, img.h, img.px);
                string id; using (var sha = SHA256.Create()) id = BitConverter.ToString(sha.ComputeHash(png));
                if (_byContent.TryGetValue(id, out var same)) return _written[entry] = same;
                _byContent[id] = entry;
                Directory.CreateDirectory(Path.Combine(folder, "maps"));
                File.WriteAllBytes(Path.Combine(folder, entry.Replace('/', Path.DirectorySeparatorChar)), png);
                res.maps++; res.bytes += png.Length; _written[entry] = entry;
                return entry;
            }
        }
        static string Safe(string s)
        {
            var o = new StringBuilder();
            foreach (char c in s ?? "") o.Append(char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-' ? c : '_');
            return o.ToString();
        }
        static byte B(double v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255.0)));
        static Img Flat(byte r, byte g, byte b) { var px = new byte[8 * 8 * 4]; for (int i = 0; i < 64; i++) { px[4 * i] = r; px[4 * i + 1] = g; px[4 * i + 2] = b; px[4 * i + 3] = 255; } return new Img { w = 8, h = 8, px = px }; }

        /// The slot's flat SFX map (UntamedGear.Materials.cs: R the specular level, G the reflection, B the gloss).
        static Img Sfx(string slot)
        {
            switch (slot)
            {
                case "jersey": return Flat(B(0.09), 0, 255);
                case "boots": return Flat(B(0.25), 0, 112);
                case "goggles": return Flat(B(0.5), 0, 255);
                default: return Flat(B(0.5), 0, B(0.5));   // helmet
            }
        }

        /// The mod.json "materials" of a piece: its one material (the mesh's binding) with its maps; null: the piece is left out (noted).
        internal static JObj Materials(UnleashedGearPiece p, Part part, RiderRig rider, UnPak pak, MapOut o, IUnGearEnhancer enhancer, List<string> notes)
        {
            var src = Decode(pak, p.texture, out string problem);
            if (src == null) { notes.Add(p.texture + ": " + problem + " (left out)"); return null; }
            var img = Enhance(src.Value, p.slot, enhancer);
            var e = new JObj().Set("role", p.slot);
            e.Set("diffuse", o.Write(p.texture, img));
            e.Set("sfx", o.Write("sfx_" + p.slot, Sfx(p.slot)));
            bool plate = p.slot == "jersey" && part.uv1 != null;
            if (plate) e.Set("plate", true);
            notes.Add(p.texture + " -> " + p.slot + ", diffuse " + src.Value.w + " x " + src.Value.h + (img.w != src.Value.w ? " -> " + img.w + " x " + img.h : "") + (plate ? ", the name / number plate at uv1" : ""));
            return new JObj().Set(part.material, e);
        }

        // ------------------------------------------------------------------------------------------ colourway names
        static readonly string[] s_colours = { "Black", "White", "Grey", "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "Pink" };

        /// A colourway's name from its texture, from the texels the slot's surface shows (mask: UvMask; null: all of them), each put into
        /// one of ten colours by hue, saturation and value. Most gear is largely black, grey or white, so a colour leads when it covers at
        /// least 8 % ("Red / Black": the colour, then the larger of the next colour and the largest of black, white and grey); else the two
        /// largest plain ones ("Black / White"), a second one only when it covers 15 %.
        internal static string ColourName(byte[] px, int w, int h, bool[] mask)
        {
            var count = new int[s_colours.Length];
            for (int i = 0; i < w * h && 4 * i + 3 < px.Length; i++)
                if (mask == null || mask[i]) count[ColourOf(px[4 * i], px[4 * i + 1], px[4 * i + 2])]++;
            double total = count.Sum();
            if (total == 0) return "Plain";
            int[] By(int from, int to) => Enumerable.Range(from, to - from).OrderByDescending(k => count[k]).ThenBy(k => k).ToArray();
            var plain = By(0, 3); var colour = By(3, s_colours.Length);
            if (count[colour[0]] >= total * 0.08)
            {
                int second = count[colour[1]] >= total * 0.08 && count[colour[1]] >= count[plain[0]] * 0.5 ? colour[1] : plain[0];
                return count[second] >= total * 0.08 ? s_colours[colour[0]] + " / " + s_colours[second] : s_colours[colour[0]];
            }
            return count[plain[1]] >= total * 0.15 ? s_colours[plain[0]] + " / " + s_colours[plain[1]] : s_colours[plain[0]];
        }

        /// The texels a part's triangles cover in a w x h texture (its first UV set, rows top first; wrapped UVs taken modulo 1).
        internal static bool[] UvMask(Part part, int w, int h)
        {
            var m = new bool[w * h];
            for (int t = 0; t + 2 < part.tris.Length; t += 3)
            {
                double X(int k) => part.uv0[2 * part.tris[t + k]] * w - 0.5;
                double Y(int k) => part.uv0[2 * part.tris[t + k] + 1] * h - 0.5;
                double ax = X(0), ay = Y(0), bx = X(1), by = Y(1), cx = X(2), cy = Y(2);
                double area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
                int x0 = (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))), x1 = (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx)));
                int y0 = (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))), y1 = (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy)));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        bool inside;
                        if (Math.Abs(area) < 1e-9) inside = true;   // (a sliver: its box)
                        else
                        {
                            double s = (bx - ax) * (y - ay) - (by - ay) * (x - ax), u = (cx - bx) * (y - by) - (cy - by) * (x - bx), v = (ax - cx) * (y - cy) - (ay - cy) * (x - cx);
                            double e = -0.5 * Math.Abs(area) / Math.Max(1, Math.Sqrt(Math.Abs(area)));   // (half a texel of slack)
                            inside = area > 0 ? s >= e && u >= e && v >= e : s <= -e && u <= -e && v <= -e;
                        }
                        if (inside) m[((y % h + h) % h) * w + (x % w + w) % w] = true;
                    }
            }
            return m;
        }

        static int ColourOf(byte r8, byte g8, byte b8)
        {
            double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            double v = max, s = max <= 0 ? 0 : d / max;
            if (v < 0.22) return 0;
            if (s < 0.22) return v > 0.72 ? 1 : 2;
            double hue;
            if (d <= 0) hue = 0;
            else if (max == r) hue = 60 * (((g - b) / d) % 6);
            else if (max == g) hue = 60 * ((b - r) / d + 2);
            else hue = 60 * ((r - g) / d + 4);
            if (hue < 0) hue += 360;
            if (hue < 15 || hue >= 345) return 3;
            if (hue < 40) return 4;
            if (hue < 70) return 5;
            if (hue < 165) return 6;
            if (hue < 255) return 7;
            if (hue < 290) return 8;
            return 9;
        }
    }
}
