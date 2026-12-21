// MX vs ATV Untamed rider gear, the material side (UntamedGear.cs): the disc's gear databases, the colourway's material for a model's
// binding, and each material's maps as the client's gear programs read them (Content/ReflexRiderModel.RxGear.cs RxGearMaterial: the
// Reflex program of the material's role with the piece's diffuse, SFX and normal map in its slots).
//   which material  the model names one colourway in its bindings (Helmet_Bell_Red_Blk), the RiderGear row's material package carries
//                   another (Helmet_Bell_BlueSilver_Deuce_RH0007: Helmet_Bell_BlueSilver): the package's material of the same name, else
//                   of the same key (AliveBikes' rule: digits dropped, cut at the second '_'), else the package's only material of the same
//                   family (the name up to the first '_': every jersey colourway is one "Jersey_..." material on the one suit model), else
//                   the model package's own (a helmet's HelmetCloth). A helmet's GoggleStrap_Default is left to the worn goggles (the client
//                   takes their "strap" material, as with Alive's helmets); a goggles piece carries its strap so.
//   the textures    Untamed's gear programs (seen in the material's texture lists, in their slot order):
//                     helmet           mud mask, ramp, livery diffuse, metal flakes combo, ramp, MudA_Normal, the helmet's normal map
//                     jersey (suit)    mud mask, denim detail, rider name placeholder x 2, diffuse, MudA_Normal, Jersey_Normalmap
//                     boots            mud mask, ramp, diffuse, MudA_Normal, normal map
//                     goggles          frame: mud mask, diffuse; lens: mud mask, ramps and an anisotropic lookup (no colour map: alpha
//                                      blended, the client's clear lens program); strap: mud mask, the frame's diffuse
//                     chest protector  body: mud mask, diffuse (cut out by its alpha at 150), MudA_Normal, normal map; the clear plastic
//                                      and the pads: the same diffuse, alpha blended; the number plate: mud mask, the name placeholder
//                   kept: the diffuse and the normal map; not kept: mud masks and MudA_Normal (the client turns the gear's mud off), ramps,
//                   lookups, the metal flakes, the name placeholders and the denim detail (Reflex's programs have no slot for them).
//   the name / number  Untamed drew the rider's name over number at run time into the textures its materials name as placeholders
//                   (Ridername_Test_Texture, Chestprotectorname), as Reflex does (ReflexPlates.cs); the programs, disassembled:
//                     suit             tf2 (wrap: the colour) and tf3 (clamp: the alpha) both Ridername_Test_Texture, fetched at the SECOND
//                                      UV set (the vertex program's o6 = the second texcoord; the diffuse, mud mask and normal map at the
//                                      first): colour = lerp(diffuse x 0.8, plate.rgb, plate.a). Reflex's Jersey_FNL does the same with
//                                      Rider_NamNum_Plate (its sampler 2 at uv1 over the diffuse by its alpha). The suit's uv1 lays the
//                                      whole plate (0 .. 1) over the upper back (shoulders to mid back, 1.35 ft square), every other
//                                      vertex far outside it (the clamped alpha there: the plate's clear border). So the suit keeps its
//                                      uv1 (UntamedGear.Rig.cs writes it) and its material "plate": Reflex's jersey plate on it.
//                     chest protector  its number plate surface draws only Chestprotectorname (clamp) at the first UV set, alpha blended
//                                      (alpha = the plate's + 0.29: a faint clear panel): Reflex's protector back (MXRider_ChstprtBck,
//                                      Chestprt_bck_FNL) draws Rider_CP_NamNum_Plate the same way, alpha blended, without the panel. So it
//                                      is written with the role "number_plate" and "plate" (the client borrows Chestprt_bck_FNL).
//                   Which one carries the text is the client's (ReflexRiderModel.RxGear.cs RxPlateRule: an Untamed protector with a
//                   number plate, else the suit), as the game's own rule (a protector with a model, else the jersey).
//   the SFX map     Untamed has none. The client reads one per role (AliveBikes.GearSfx: R the shine, G the mud mask, B per role), so a
//                   flat neutral one is made: jersey R 0.09 (the stock folds' mean), B 1; helmet R = B 0.5 (every Untamed helmet diffuse is
//                   opaque: no gloss in its alpha), chest protector R = B 0.35; boots R 0.25, B 0.44; goggles frame R 0.5, strap R 0.1, B 1;
//                   G 0 everywhere.
//   the diffuse     opaque (alpha 255: the client's gear programs read no alpha of an opaque piece) unless the material is cut out at
//                   Untamed's reference. A chest protector is never cut: its alpha is a plastic / strap mask, no cut-out (Answer's plates
//                   0 .. 40, its straps 255; cut at its ALPHAREF 150 in Reflex's protector program the plates vanished), and its clear
//                   plastic, alpha blended in Untamed, is drawn opaque (the client's gear programs do not blend).
//   the enhancement  every diffuse goes through the import's texture enhancer (UnleashedImport/UnGearEnhance.cs, the Unleashed gear's:
//                   Real-ESRGAN 4x), then down by a whole factor (UnGearEnhanceMath.Downscale) so its long side stays within the slot's cap,
//                   the sizes Unleashed's gear ends at (EnhanceCap: suit 2048, helmet, boots and chest protector 1024, goggles 512): a
//                   net 4x where 4x fits, else 2x, else (at half the cap or more) the disc's size, not enhanced. The layout is kept (a whole
//                   factor). Normal maps stay at the disc's size (the network is not made for them; the UVs are shared, so a normal map
//                   smaller than its diffuse is fine), the flat SFX maps too. A cut-out keeps its cut-out (the enhancer's alpha, then the
//                   box average); every other diffuse is made opaque before it goes in.
// Unity-free.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UnleashedImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static partial class UntamedGear
    {
        internal sealed class Img { public int w, h; public byte[] px; }

        /// The disc's gear databases (each a <name>.xenon.database / .package pair in the level folder), opened on first use.
        internal sealed class Packs
        {
            public readonly UxDisc disc; readonly CancellationToken _cancel;
            readonly Dictionary<string, UxDiscLevel> _levels = new Dictionary<string, UxDiscLevel>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, Img> _textures = new Dictionary<string, Img>(StringComparer.OrdinalIgnoreCase);
            public Packs(UxDisc disc, CancellationToken cancel) { this.disc = disc; _cancel = cancel; }
            public CancellationToken Cancel => _cancel;
            public bool Has(string db) => disc.volume.Find((disc.directory.Length == 0 ? "" : disc.directory + "/") + db + ".xenon.database") != null;
            public bool HasPackage(string db, string pkg) => Has(db) && Level(db).assets.Any(a => string.Equals(a.package, pkg, StringComparison.Ordinal));
            public UxDiscLevel Level(string db)
            {
                if (_levels.TryGetValue(db, out var l)) return l;
                UxBin.Require(Has(db), disc.volume.displayName + ": no " + db + ".xenon.database (the rider gear needs the whole disc)");
                return _levels[db] = new UxDiscLevel(disc.volume, disc.directory, disc.root, new UxLevelRow(db, db, "", "", db, "", "", ""), _cancel);
            }
            public List<UxDiscAsset> Of(string db, string pkg, string type) => Level(db).Find(type, pkg);
            public byte[] Read(string db, string pkg, string name, string type)
            {
                var l = Level(db); var a = l.TryGet(name, type, pkg);
                return a == null ? null : l.Read(a, _cancel);
            }
            /// A texture by name: in the given packages first, then anywhere in their databases.
            public Img Texture(string name, params (string db, string pkg)[] where)
            {
                foreach (bool anyPackage in new[] { false, true })
                    foreach (var (db, pkg) in where)
                    {
                        if (db == null || !Has(db)) continue;
                        var l = Level(db);
                        var a = anyPackage ? l.TryGet(name, "texture") : pkg != null ? l.TryGet(name, "texture", pkg) : null;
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

        internal sealed class GMat
        {
            public string name, key, family, db, pkg; public readonly List<string> textures = new List<string>();
            public bool alphaTest, alphaBlend, twoSided; public int alphaRef;
        }

        /// AliveBikes.MaterialKey: the part of a material's name its colourways share (digits dropped, cut before the second '_').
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
        /// A material's family: its name up to the first '_', digits and a plural 's' dropped, case ignored (Goggle_ / Goggles_, Chstprt_,
        /// ChstprtAlpha_, GoggleLens_ ...).
        internal static string Family(string name)
        {
            string k = MaterialKey(name); int u = k.IndexOf('_'); if (u >= 0) k = k.Substring(0, u);
            k = k.ToLowerInvariant();
            return k.Length > 1 && k.EndsWith("s", StringComparison.Ordinal) ? k.Substring(0, k.Length - 1) : k;
        }

        internal static List<GMat> ReadMaterials(Packs px, string db, string pkg)
        {
            var o = new List<GMat>();
            if (db == null || pkg == null || !px.Has(db)) return o;
            var l = px.Level(db);
            foreach (var a in l.Find("material", pkg))
            {
                var m = UxMat.ReadMaterial(l.Read(a, px.Cancel), true);
                var mat = new GMat { name = a.name, key = MaterialKey(a.name), family = Family(a.name), db = db, pkg = pkg };
                if (m.passes.Count > 0)
                {
                    foreach (var t in m.passes[0].textures) if (!string.IsNullOrEmpty(t.Key)) mat.textures.Add(t.Key);
                    var st = UxMat.NamedStates(m.passes[0].states);
                    mat.alphaTest = st.Get("ALPHATESTENABLE") is long at && at != 0;
                    mat.alphaBlend = st.Get("ALPHABLENDENABLE") is long ab && ab != 0;
                    mat.alphaRef = st.Get("ALPHAREF") is long ar ? (int)ar : 0;
                    mat.twoSided = st.Get("CULLMODE") is long cm && cm == 0;   // (Xenos: 0 none, 2 / 6 one side)
                }
                o.Add(mat);
            }
            return o;
        }

        /// The colourway's material for a binding of the model (the file's header); null: none.
        internal static GMat Resolve(string binding, List<GMat> colour, List<GMat> own)
        {
            string key = MaterialKey(binding), fam = Family(binding);
            GMat m = colour.FirstOrDefault(x => string.Equals(x.name, binding, StringComparison.OrdinalIgnoreCase))
                  ?? colour.FirstOrDefault(x => string.Equals(x.key, key, StringComparison.OrdinalIgnoreCase));
            if (m == null) { var same = colour.Where(x => x.family == fam).ToList(); if (same.Count == 1) m = same[0]; }
            return m ?? own.FirstOrDefault(x => string.Equals(x.name, binding, StringComparison.OrdinalIgnoreCase));
        }

        // ------------------------------------------------------------------------------------------ texture roles
        static bool IsUtility(string t)
        {
            string n = t.ToLowerInvariant();
            return n.Contains("mud") || n.StartsWith("black2", StringComparison.Ordinal) || n.StartsWith("white2", StringComparison.Ordinal) || n.StartsWith("white_2", StringComparison.Ordinal)
                || n.StartsWith("grey2", StringComparison.Ordinal) || n.Contains("ridername") || n.Contains("name") && n.Contains("chest") || n.Contains("numberplate")
                || n.Contains("denim") || n.Contains("metal_flakes") || n.Contains("ansitropic") || n.Contains("anisotropic");
        }
        /// A placeholder of the run-time name / number texture (Ridername_Test_Texture, Chestprotectorname).
        static bool IsNamePlate(string t) { string n = t.ToLowerInvariant(); return n.Contains("ridername") || n.Contains("name") && n.Contains("chest"); }
        /// A chest protector's number plate binding / material (ChstrprtNmbrPlt_Fox_Racecage, ChstprtNumberPlate_XCR).
        internal static bool IsNumberPlate(string material) => material.IndexOf("NumberPlate", StringComparison.OrdinalIgnoreCase) >= 0 || material.IndexOf("NmbrPlt", StringComparison.OrdinalIgnoreCase) >= 0;
        static bool IsNormal(string t)
        {
            string n = t.ToLowerInvariant();
            return !n.Contains("mud") && (n.EndsWith("normalmap", StringComparison.Ordinal) || n.EndsWith("_normal", StringComparison.Ordinal) || n.EndsWith("_norm", StringComparison.Ordinal) || n.EndsWith("_nrml", StringComparison.Ordinal) || n.EndsWith("_nrm", StringComparison.Ordinal));
        }

        /// A material's role (the Reflex gear program it borrows: ReflexRiderModel.RxGearProgram). A chest protector's is its own
        /// ("chest_protector": the client has no program for it yet and borrows the helmet's hard plastic).
        internal static string RoleOf(GMat m, string slot)
        {
            string n = m.name.ToLowerInvariant();
            if (slot == "goggles") return n.Contains("lens") ? "lens" : n.Contains("strap") ? "strap" : "goggles";
            return slot;
        }

        /// The maps of one gear folder: each PNG written once (the same bytes under two names: one file).
        internal sealed class MapOut
        {
            public string folder; public UntamedGearResult res;
            /// What every diffuse goes through (the file's header "the enhancement"); null: written at the disc's size.
            public IUnGearEnhancer enhancer;
            readonly Dictionary<string, string> _written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, string> _byContent = new Dictionary<string, string>(StringComparer.Ordinal);
            /// The diffuse maps written, by their decoded texture (Packs.Texture's one copy) and cut-out: a texture several materials or
            /// colourways name is enhanced once.
            readonly Dictionary<(Img, bool), (string at, int w, int h)> _colour = new Dictionary<(Img, bool), (string, int, int)>();

            /// A diffuse map, enhanced (the file's header), opaque unless cut out; its entry and written size.
            public (string at, int w, int h) Colour(string entryName, Img src, string slot, bool cut)
            {
                if (_colour.TryGetValue((src, cut), out var done)) return done;
                var img = Enhance(src, slot, cut, enhancer);
                return _colour[(src, cut)] = (Write(entryName, img), img.w, img.h);
            }
            public string Write(string entryName, Img img)
            {
                if (img == null) return null;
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
        internal static string Safe(string s)
        {
            var o = new StringBuilder();
            foreach (char c in s ?? "") o.Append(char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-' ? c : '_');
            return o.ToString();
        }
        /// The longest side a slot's diffuse is enlarged to (the file's header "the enhancement").
        internal static int EnhanceCap(string slot) => slot == "jersey" ? 2048 : slot == "goggles" ? 512 : 1024;
        /// The net factor a w x h diffuse of the slot is enlarged by: 4, 2 or 1 (not enhanced).
        internal static int NetFactor(string slot, int w, int h)
        {
            int side = Math.Max(w, h), cap = EnhanceCap(slot);
            return side * 4 <= cap ? 4 : side * 2 <= cap ? 2 : 1;
        }

        /// A diffuse through the enhancer and down to its net factor (the file's header), opaque unless cut. The enhancer's contract
        /// (UnGearEnhance.cs: a whole multiple of the size, the same in both directions) is checked: one that breaks it fails the model.
        static Img Enhance(Img src, string slot, bool cut, IUnGearEnhancer enhancer)
        {
            var o = new Img { w = src.w, h = src.h, px = cut ? (byte[])src.px.Clone() : Opaque(src.px) };
            int net = NetFactor(slot, o.w, o.h);
            if (enhancer == null || net == 1) return o;
            var px = enhancer.Enhance(o.px, o.w, o.h, slot, out int ow, out int oh);
            if (px == null || ow < o.w || oh < o.h || ow % o.w != 0 || oh % o.h != 0 || ow / o.w != oh / o.h || px.Length != (long)ow * oh * 4)
                throw new InvalidDataException("the texture enhancer " + enhancer.Id + " returned " + (px == null ? "nothing" : ow + " x " + oh + " (" + px.Length + " bytes)") + " for " + o.w + " x " + o.h);
            // the enhancer's factor f brought down to the net one (the largest of net, net / 2 ... that divides f: an enhancer that enlarges
            // less than the net factor is kept as it is)
            int f = ow / o.w, keep = net;
            while (keep > 1 && (keep > f || f % keep != 0)) keep /= 2;
            if (f > keep) px = UnGearEnhanceMath.Downscale(px, ow, oh, f / keep, out ow, out oh);
            if (!cut) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            return new Img { w = ow, h = oh, px = px };
        }

        static byte B(double v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255.0)));
        static Img Flat(byte r, byte g, byte b) { var px = new byte[8 * 8 * 4]; for (int i = 0; i < 64; i++) { px[4 * i] = r; px[4 * i + 1] = g; px[4 * i + 2] = b; px[4 * i + 3] = 255; } return new Img { w = 8, h = 8, px = px }; }

        /// The alpha of an image: (min, mean, max) / 255.
        static (double min, double mean, double max) AlphaOf(Img i)
        {
            int lo = 255, hi = 0; long sum = 0; int n = i.w * i.h;
            for (int k = 0; k < n; k++) { int a = i.px[4 * k + 3]; lo = Math.Min(lo, a); hi = Math.Max(hi, a); sum += a; }
            return (lo / 255.0, sum / 255.0 / Math.Max(1, n), hi / 255.0);
        }

        /// The mod.json entry of one material of a piece and its maps (the file's header). parts: the mesh parts that draw it.
        internal static JObj MaterialEntry(GMat m, string slot, Packs px, MapOut o, List<string> notes, (string db, string pkg) model, Part[] parts)
        {
            string role = RoleOf(m, slot);
            string dn = m.textures.FirstOrDefault(t => !IsUtility(t) && !IsNormal(t)), nn = m.textures.FirstOrDefault(IsNormal);
            var where = new[] { (m.db, m.pkg), model, (m.db, (string)null), (model.db, (string)null) };
            Img T(string name) { if (name == null) return null; var i = px.Texture(name, where); if (i == null) notes.Add("material " + m.name + ": texture " + name + " not found"); return i; }
            var D = role == "lens" ? null : T(dn);
            var e = new JObj().Set("role", role);
            string prefix = m.pkg + ".";
            string about = "";
            // (a chest protector is never cut: its colour map's alpha is no cut-out but a plastic / strap mask - measured on Answer's: the plates
            // 0 .. 40, the straps and the unused space 255 - so cut at its material's ALPHAREF (150) the plates vanished in Reflex's protector
            // program, which does test the alpha; drawn opaque, as Untamed shows them)
            bool cut = slot != "chest_protector" && m.alphaTest;
            int alphaRef = cut ? Math.Max(1, Math.Min(255, m.alphaRef)) : 0;
            if (D != null)
            {
                var a = AlphaOf(D);
                var (at, ew, eh) = o.Colour(prefix + dn, D, slot, cut);
                about = string.Format(CultureInfo.InvariantCulture, ", diffuse {0} {1} x {2}{6} alpha {3:0.00} / {4:0.00} / {5:0.00}", dn, D.w, D.h, a.min, a.mean, a.max,
                    ew != D.w ? " -> " + ew + " x " + eh : "");
                e.Set("diffuse", at);
                // the SFX map (the file's header)
                Img S;
                switch (role)
                {
                    case "jersey": S = Flat(B(0.09), 0, 255); break;
                    case "boots": S = Flat(B(0.25), 0, 112); break;
                    case "goggles": S = Flat(B(0.5), 0, 255); break;
                    case "strap": S = Flat(B(0.1), 0, 255); break;
                    case "helmet": S = Flat(B(0.5), 0, B(0.5)); break;
                    default: S = Flat(B(0.35), 0, B(0.35)); break;
                }
                e.Set("sfx", o.Write("sfx_" + role, S));
            }
            else if (role != "lens") { notes.Add("material " + m.name + ": no colour map (" + string.Join(", ", m.textures) + "); left out"); return null; }
            if (nn != null && role != "lens")
            {
                var N = T(nn);
                if (N != null) e.Set("normal", o.Write(nn, new Img { w = N.w, h = N.h, px = Opaque(N.px) }));
            }
            if (cut) e.Set("alphaTest", true).Set("alphaRef", (long)alphaRef);
            if (role == "lens") e.Set("alphaBlend", true);
            if (m.twoSided) e.Set("twoSided", true);
            // the name / number (the file's header): a suit whose program draws the name placeholder at its second UV set, which the mesh has
            bool plate = role == "jersey" && m.textures.Any(IsNamePlate) && parts.Length > 0 && parts.All(x => x.uv1 != null);
            if (plate) e.Set("plate", true);
            notes.Add("material " + m.name + " (" + m.db + "/" + m.pkg + ") [" + string.Join(", ", m.textures) + "] -> " + role + about
                + (nn != null && role != "lens" ? ", normal " + nn : "") + (cut ? ", cut at " + alphaRef : m.alphaTest && role != "lens" ? ", opaque (cut at " + m.alphaRef + " in Untamed: a mask, not a cut-out)" : m.alphaBlend && role != "lens" ? ", opaque (blended in Untamed)" : "")
                + (m.twoSided ? ", two-sided" : "") + (plate ? ", the name / number plate at uv1" : ""));
            return e;
        }

        /// The mod.json entry of a chest protector's number plate (the file's header "the name / number"): no maps of its own, Reflex's
        /// chest protector plate drawn at its first UV set. m: Untamed's material of the binding (the notes; null: none resolved).
        internal static JObj NumberPlateEntry(GMat m, List<string> notes)
        {
            notes.Add("material " + (m != null ? m.name + " (" + m.db + "/" + m.pkg + ") [" + string.Join(", ", m.textures) + "]" : "(none of the colourway)") + " -> number_plate: the rider's name / number");
            return new JObj().Set("role", "number_plate").Set("plate", true);
        }
        static byte[] Opaque(byte[] px) { var o = (byte[])px.Clone(); for (int i = 3; i < o.Length; i += 4) o[i] = 255; return o; }
    }
}
