// MX vs ATV Untamed machines, the material side (core/plan/UNTAMED_VEHICLES.md): the disc's vehicle packages, the kit's material for a
// model's binding, and each material's maps baked for RXMOD.md's templates. Untamed's materials carry no constants (its part colours are
// set at run time from VehiclePartColor) and its programs mix up to ten textures; what each one does was read from the Xenos pixel
// programs (one of each family disassembled):
//   body        livery x the light map's R (TT: <chassis>_LM_PM1_PM2, buggy: the body combo); mud mask TT: Bodymud.R, buggy: the frame
//               combo's G; the sparkle mask TT: the light map's B, buggy: the body combo's G. A fresnel lookup, a base-coat noise and two
//               gradient lookups shape the highlight only.
//   frame (TT)  no colour map: usr_cage_color through c (2.3254 - 1.3254 c), lit by Bodymud.G + 0.3647; mud mask Mud_Frame_FrameParts.R
//   parts ...   a colour map (Frame_Parts / Frame_Frameparts), lit the same way; skid plates: x usr_skidplate_color through
//               c (1.6627 - 0.6627 c)
//   buggy       frame / engine / seat / skid: a colour map x the frame (seat: body) combo's R, mud the frame combo's B (seat: G);
//               frame parts and bumpers: usr_cage_color through c (1.6627 - 0.6627 c)
//   springs     the alpha sheet's colour x usr_coilover_spring_color, cut out by its alpha (reference 150)
//   alpha ...   brake discs, netting, lights: the alpha sheet as it is, cut out by its alpha
//   tyres       the diffuse x 0.784, the combo's R the sheen and G the mud mask, a DXN normal map
//   rims        mags: the diffuse with its alpha (reference 175); rim locks (TT): usr_rim_color_control through c (1.6627 - 0.6627 c),
//               cut out by the diffuse's alpha; rim colour (buggy): the rim's colour map x usr_rim_color_control
// Unity-free.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UntamedVehicles
    {
        internal sealed class Img { public int w, h; public byte[] px; }

        /// The disc's vehicle databases (each a <name>.xenon.database / .package pair in the level folder), opened on first use.
        internal sealed class Packs
        {
            readonly UxDisc _disc; readonly CancellationToken _cancel;
            readonly Dictionary<string, UxDiscLevel> _levels = new Dictionary<string, UxDiscLevel>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, Img> _textures = new Dictionary<string, Img>(StringComparer.OrdinalIgnoreCase);
            public Packs(UxDisc disc, CancellationToken cancel) { _disc = disc; _cancel = cancel; }
            public bool Has(string db) => _disc.volume.Find((_disc.directory.Length == 0 ? "" : _disc.directory + "/") + db + ".xenon.database") != null;
            public UxDiscLevel Level(string db)
            {
                if (_levels.TryGetValue(db, out var l)) return l;
                UxBin.Require(Has(db), _disc.volume.displayName + ": no " + db + ".xenon.database (the vehicles need the whole disc)");
                return _levels[db] = new UxDiscLevel(_disc.volume, _disc.directory, _disc.root, new UxLevelRow(db, db, "", "", db, "", "", ""), _cancel);
            }
            public List<UxDiscAsset> Of(string db, string pkg, string type) => Level(db).Find(type, pkg);
            public byte[] Read(string db, string pkg, string name, string type)
            {
                var l = Level(db); var a = l.TryGet(name, type, pkg);
                return a == null ? null : l.Read(a, _cancel);
            }
            /// A texture by name: the material's own package, then its database, then the other databases given.
            public Img Texture(string name, string pkg, params string[] dbs)
            {
                foreach (string db in dbs)
                {
                    if (db == null || !Has(db)) continue;
                    var l = Level(db);
                    var a = (pkg != null ? l.TryGet(name, "texture", pkg) : null) ?? l.TryGet(name, "texture");
                    if (a == null) continue;
                    string id = db + "\n" + a.package + "\n" + a.name;
                    if (_textures.TryGetValue(id, out var im)) return im;
                    var u = new UxTexture(l.Read(a, _cancel)).Rgba(0, 0, 0);
                    UxBin.Require(u.c == 4, name + ": not a four-channel image");
                    return _textures[id] = new Img { w = u.w, h = u.h, px = u.data };
                }
                return null;
            }
        }

        internal sealed class Mat
        {
            public string name, key, db, pkg; public List<string> textures = new List<string>();
            public bool alphaTest, twoSided; public int alphaRef;
        }

        /// AliveBikes.MaterialKey: the part of a material's name its kits share (digits dropped, cut before the second '_').
        internal static string MaterialKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int underscores = 0; var o = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                if (c >= '0' && c <= '9') continue;
                if (c == '_' && o.Length > 0 && o[o.Length - 1] == '_') continue;
                if (c == '_' && ++underscores == 2) break;
                o.Append(c);
            }
            return o.ToString();
        }

        internal static List<Mat> ReadMaterials(Packs px, string db, string pkg)
        {
            var o = new List<Mat>();
            if (db == null || pkg == null || !px.Has(db)) return o;
            var l = px.Level(db);
            foreach (var a in l.Find("material", pkg))
            {
                var m = UxMat.ReadMaterial(l.Read(a), true);
                var mat = new Mat { name = a.name, key = MaterialKey(a.name), db = db, pkg = pkg };
                if (m.passes.Count > 0)
                {
                    foreach (var t in m.passes[0].textures) if (!string.IsNullOrEmpty(t.Key)) mat.textures.Add(t.Key);
                    var st = UxMat.NamedStates(m.passes[0].states);
                    mat.alphaTest = st.Get("ALPHATESTENABLE") is long at && at != 0;
                    mat.alphaRef = st.Get("ALPHAREF") is long ar ? (int)ar : 0;
                    mat.twoSided = st.Get("CULLMODE") is long cm && cm == 0;
                }
                o.Add(mat);
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------ texture roles
        static bool IsUtility(string t)
        {
            string n = t.ToLowerInvariant();
            return n == "muda_normal" || n == "mud_c_color" || n == "numberplate_test" || n == "names_machines" || n.StartsWith("grey2", StringComparison.Ordinal)
                || n.StartsWith("white2grey", StringComparison.Ordinal) || n.StartsWith("black2white", StringComparison.Ordinal) || n.StartsWith("rhino_falloff", StringComparison.Ordinal)
                || n == "db_basecoat_noise" || n.StartsWith("ansitropic", StringComparison.Ordinal);
        }
        static bool IsNormal(string t) { string n = t.ToLowerInvariant(); return n != "muda_normal" && (n.EndsWith("_nrml", StringComparison.Ordinal) || n.EndsWith("_normal", StringComparison.Ordinal)); }
        static bool IsMask(string t) { string n = t.ToLowerInvariant(); return n.Contains("bodymud") || n.Contains("lm_pm") || n.Contains("mud_frame") || n.Contains("_combo"); }
        static string First(Mat m, Func<string, bool> ok) { foreach (string t in m.textures) if (ok(t)) return t; return null; }
        static string Nth(Mat m, Func<string, bool> ok, int n) { foreach (string t in m.textures) if (ok(t) && n-- == 0) return t; return null; }

        /// The family of program a material draws with, from its name and whether it carries a colour map.
        internal static string LookOf(Mat m)
        {
            string n = m.name.ToLowerInvariant(); bool colourMap = First(m, t => !IsUtility(t) && !IsNormal(t) && !IsMask(t)) != null;
            if (n.Contains("tire")) return "tyre";
            if (n.Contains("rimlock")) return "rimlock";
            if (n.Contains("rimcolor")) return "rimcolor";
            if (n.Contains("mag")) return "mag";
            if (n.Contains("body")) return "body";
            if (n.Contains("spring")) return "spring";
            if (n.Contains("skid")) return "skid";
            if (n.Contains("chrome")) return "chrome";
            if (n.Contains("alpha") || n.Contains("brkdisk") || n.Contains("netting")) return "cutout";
            return colourMap ? "parts" : "paint";
        }
        internal static string TemplateOf(string look)
        {
            switch (look)
            {
                case "body": return "plastic";
                case "tyre": return "tire";
                case "mag": case "rimlock": case "rimcolor": return "wheel";
                case "spring": case "cutout": return "chain";
                default: return "frame";
            }
        }

        /// Untamed's part colour curve: c (a - (a - 1) c), per channel.
        static double Curve(double c, double a) { c = Math.Max(0, Math.Min(1, c)); return Math.Max(0, Math.Min(1, c * (a - (a - 1) * c))); }

        /// The maps of one vehicle folder: each PNG written once (the same bytes under two names: one file).
        internal sealed class MapOut
        {
            public string folder; public UntamedVehicleResult res;
            readonly Dictionary<string, string> _written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, string> _byContent = new Dictionary<string, string>(StringComparer.Ordinal);
            public string Write(string entryName, Img img)
            {
                if (img == null) return null;
                string entry = "maps/" + Safe(entryName) + ".png";
                if (_written.TryGetValue(entry, out var at)) return at;
                var png = AliveBikeMaps.Png(img.w, img.h, img.px);
                string id; using (var sha = SHA256.Create()) id = BitConverter.ToString(sha.ComputeHash(png), 0, 12);
                if (_byContent.TryGetValue(id, out var same)) return _written[entry] = same;
                _byContent[id] = entry;
                Directory.CreateDirectory(Path.Combine(folder, "maps"));
                File.WriteAllBytes(Path.Combine(folder, entry.Replace('/', Path.DirectorySeparatorChar)), png);
                res.maps++; res.bytes += png.Length; _written[entry] = entry;
                return entry;
            }
        }
        internal static string Safe(string s)
        {
            var o = new StringBuilder();
            foreach (char c in s ?? "") o.Append(char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-' ? c : '_');
            return o.ToString();
        }

        /// One channel of a map at (u, v) of another map's pixel grid (nearest, wrapped).
        sealed class Chan
        {
            readonly Img _i; readonly int _c; readonly int _w, _h; readonly bool _same;
            public Chan(Img i, int c, int w, int h) { _i = i; _c = c; _w = w; _h = h; _same = i != null && i.w == w && i.h == h; }
            public bool Any => _i != null;
            public double At(int x, int y, double missing)
            {
                if (_i == null) return missing;
                if (_same) return _i.px[4 * (y * _w + x) + _c] / 255.0;
                int sx = (int)((x + 0.5) * _i.w / _w), sy = (int)((y + 0.5) * _i.h / _h);
                return _i.px[4 * (Math.Min(sy, _i.h - 1) * _i.w + Math.Min(sx, _i.w - 1)) + _c] / 255.0;
            }
        }
        static byte B(double v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255.0)));

        /// The mod.json entry of a material and its maps.
        internal static JObj MaterialEntry(Mat m, UntamedVehicleSource v, Packs px, MapOut o, List<string> notes)
        {
            string look = LookOf(m), template = TemplateOf(look);
            bool truck = v.family == "trophy";
            string[] dbs = { m.db, v.prefix + "s", v.prefix + "_GraphicKits", v.prefix + "Tires", v.prefix + "Bumpers", "VehicleSharedData" };
            Img T(string name) { if (name == null) return null; var i = px.Texture(name, m.pkg, dbs); if (i == null) notes.Add("material " + m.name + ": texture " + name + " not found"); return i; }

            string colourName = First(m, t => !IsUtility(t) && !IsNormal(t) && !IsMask(t));
            string lmName = First(m, t => t.ToLowerInvariant().Contains("lm_pm")), mudName = First(m, t => t.ToLowerInvariant().Contains("bodymud")),
                mudFrameName = First(m, t => t.ToLowerInvariant().Contains("mud_frame")), combo0 = Nth(m, t => t.ToLowerInvariant().Contains("_combo"), 0),
                combo1 = Nth(m, t => t.ToLowerInvariant().Contains("_combo"), 1);
            Img colour = T(colourName);
            // the light (ambient occlusion) term, the mud mask and the sheen, as the family's program reads them
            Img aoI = null, mudI = null, specI = null; int aoC = 0, mudC = 0, specC = 0; double aoAdd = 0, spec = 0.3;
            switch (look)
            {
                case "body":
                    if (truck) { aoI = T(lmName); aoC = 0; mudI = T(mudName); mudC = 0; specI = aoI; specC = 2; }
                    else { aoI = T(combo0); aoC = 0; mudI = T(combo1 ?? combo0); mudC = 1; specI = aoI; specC = 1; }
                    break;
                case "parts": case "paint": case "skid":
                    if (truck) { aoI = T(mudName); aoC = 1; aoAdd = 0.364706; mudI = T(mudFrameName); mudC = 0; }
                    else
                    {
                        bool seat = combo1 != null;
                        aoI = T(combo0); aoC = 0; mudI = T(combo1 ?? combo0); mudC = seat ? 1 : 2;
                    }
                    spec = look == "paint" ? 0.45 : 0.35;
                    break;
                case "spring": mudI = truck ? T(mudName) : T(combo0); mudC = truck ? 2 : 0; spec = 0.4; break;
                case "cutout": spec = 0.2; break;
                case "chrome": spec = 1.0; break;
                case "tyre": mudI = T(combo0); mudC = 1; specI = mudI; specC = 0; break;
                case "mag": case "rimcolor": mudI = T(combo0); mudC = 1; spec = 0.5; break;
                case "rimlock": mudI = T(combo0); mudC = 2; spec = 0.5; break;
            }
            Img size = colour ?? aoI ?? mudI;
            int w = size != null ? size.w : 4, h = size != null ? size.h : 4;
            var ao = new Chan(aoI, aoC, w, h); var mud = new Chan(mudI, mudC, w, h); var sp = new Chan(specI, specC, w, h);
            float[] tint = null; double curve = 0; double gain = 1;
            switch (look)
            {
                case "paint": tint = v.cageColor; curve = truck ? 2.3254 : 1.6627; break;
                case "skid": tint = v.skidColor; curve = 1.6627; break;
                case "spring": tint = v.springColor; break;
                case "rimlock": tint = v.rimColor; curve = 1.6627; break;
                case "rimcolor": tint = v.rimColor; break;
                case "tyre": gain = 0.784314; break;
            }
            double[] k = { 1, 1, 1 };
            if (tint != null) for (int c = 0; c < 3; c++) k[c] = curve > 0 ? Curve(tint[c], curve) : Math.Max(0, Math.Min(1, tint[c]));
            bool flat = look == "paint" || look == "rimlock" || look == "chrome" || colour == null;
            double[] flatRgb = look == "chrome" ? new[] { 0.78, 0.78, 0.80 } : new[] { 1.0, 1.0, 1.0 };
            bool cut = m.alphaTest && colour != null;
            var d = new byte[w * h * 4]; var s = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = 4 * (y * w + x);
                    double light = ao.Any ? Math.Min(1, ao.At(x, y, 1) + aoAdd) : 1;
                    for (int c = 0; c < 3; c++)
                    {
                        double b = flat ? flatRgb[c] : colour.px[i + c] / 255.0;
                        d[i + c] = B(b * k[c] * gain * light);
                    }
                    byte a = cut ? colour.px[i + 3] : (byte)255;
                    d[i + 3] = a;
                    double sv = sp.Any ? sp.At(x, y, spec) : spec;
                    s[i] = template == "plastic" ? (byte)0 : B(sv);
                    s[i + 1] = B(0.5 * mud.At(x, y, 0));
                    s[i + 2] = template == "chain" ? a : B(sv);
                    s[i + 3] = 255;
                }
            var e = new JObj().Set("template", template);
            string dn = o.Write(m.name + "_d", new Img { w = w, h = h, px = d }), sn = o.Write(m.name + "_s", new Img { w = w, h = h, px = s });
            e.Set("diffuse", dn).Set("sfx", sn);
            if (look == "tyre")
            {
                string nn = First(m, IsNormal); var n = T(nn);
                if (n != null) e.Set("normal", o.Write(nn + "_n", n));
            }
            if (m.alphaTest) e.Set("alphaTest", true).Set("alphaRef", (long)Math.Max(1, Math.Min(255, m.alphaRef)));
            if (m.twoSided) e.Set("twoSided", true);
            notes.Add("material " + m.name + " (" + m.db + "/" + m.pkg + ") [" + string.Join(", ", m.textures) + "] -> " + look + " / " + template + ": colour " + (flat ? "flat" : colourName)
                + (tint != null ? " x (" + tint[0].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " + tint[1].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " + tint[2].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ")" : "")
                + ", " + w + " x " + h + (m.alphaTest ? ", cut at " + m.alphaRef : "") + (m.twoSided ? ", two-sided" : ""));
            return e;
        }
    }
}
