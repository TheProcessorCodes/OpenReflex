// tests/mxunleashed_import/models: the MX Unleashed (PS2) model / texture / material readers (MxuPsg, MxuPst, MxuPsm) outside Unity.
//   MxuModels.dll scan <extracted root>
//       every .psg through UnDxg.Parse (+ the streams and the triangle list as UnScenery takes them), every .pst through UnDxt.Decode, every .atm through MxuPst.Frames,
//       every .psm through MxuPsm.ToDxm + UnIni. Prints pass / fail counts; a 0 byte .pst must come back null. Exit 1 on a failure.
//   MxuModels.dll dump <extracted root> <step>
//       one line per every <step>th .psg and .pst (relative paths in ordinal order): counts, bounds and MD5 of the decoded streams.
//       pydump.py prints the same lines from the Python decoders (run.sh compares the two).
//   MxuModels.dll pc <extracted root> <pc reference root>
//       the models both have (<name>.psg / <name>.dxg): first LOD's bounds, triangle count, winding (against the vertex normals) and texture list,
//       PS2 through MxuPsg against the PC file through UnDxg.Parse. Exit 1 when the bounds or the winding of a model that is the same asset in both games differ.
//   MxuModels.dll psm <extracted root> <pc reference root>
//       the materials both have (<name>.psm / <name>.dxm): what UnScenery's PassState reads, MxuPsm.ToDxm's text against the PC file.
//       The mismatches are printed (the two games' materials are not always the same). Exit 1 under 30 materials with equal states.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Reflex.Port.Content.UnleashedImport;

static class Program
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 2 && args[0] == "scan") return Scan(args[1]);
        if (args.Length == 3 && args[0] == "dump") return Dump(args[1], int.Parse(args[2], Inv));
        if (args.Length == 3 && args[0] == "pc") return Pc(args[1], args[2]);
        if (args.Length == 3 && args[0] == "psm") return Psm(args[1], args[2]);
        Console.Error.WriteLine("usage: scan <root> | dump <root> <step> | pc <root> <pc root> | psm <root> <pc root>");
        return 2;
    }

    /// Relative paths ('/') of the files with this extension, in ordinal order.
    static List<string> Files(string root, string ext)
    {
        var l = new List<string>();
        foreach (string f in Directory.EnumerateFiles(root, "*" + ext, SearchOption.AllDirectories))
            if (f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) l.Add(Path.GetRelativePath(root, f).Replace('\\', '/'));
        l.Sort(StringComparer.Ordinal);
        return l;
    }

    // ---------------------------------------------------------------------------------------------- a surface as UnScenery takes it

    sealed class Surf
    {
        public double[] pos, uv, uv2, nrm, bones; public byte[] col; public int[] tris; public int count;
    }

    /// UnSceneryConverter.Streams / Colors / StripTris of one surface (the same calls, the same checks).
    static Surf Take(UnDxgSurface s)
    {
        var r = new Surf();
        if (!s.attrs.TryGetValue(0, out var a0)) throw new Exception("a surface without positions");
        r.pos = UnDxg.Decode(a0.Key, a0.Value, s.PosScale, out int n);
        if (n != 3) throw new Exception("positions of " + n + " components");
        r.count = r.pos.Length / 3;
        if (s.nverts != r.count) throw new Exception("nverts " + s.nverts + " but " + r.count + " positions");
        if (s.attrs.TryGetValue(3, out var a3))
        {
            r.uv = UnDxg.Decode(a3.Key, a3.Value, s.UvScale, out int un);
            if (un != 2 || r.uv.Length != r.count * 2) throw new Exception("texture coordinates do not match the positions");
        }
        if (s.attrs.TryGetValue(10, out var a10))
        {
            r.uv2 = UnDxg.Decode(a10.Key, a10.Value, s.UvScale, out int un);
            if (un != 2 || r.uv2.Length != r.count * 2) throw new Exception("second texture coordinates do not match the positions");
        }
        if (s.attrs.TryGetValue(1, out var a1)) { var nv = UnDxg.Decode(a1.Key, a1.Value, 1.0, out int nn); if (nn == 3 && nv.Length == r.count * 3) r.nrm = nv; }
        if (s.attrs.TryGetValue(2, out var a2) && a2.Key == 0x40)
        {
            if (a2.Value.Length != r.count * 4) throw new Exception("vertex colour count");
            r.col = a2.Value;
        }
        if (s.attrs.TryGetValue(4, out var a4))
        {
            r.bones = UnDxg.Decode(a4.Key, a4.Value, 1.0, out _);
            if (r.bones.Length != r.count) throw new Exception("bone indices do not match the positions");
        }
        r.tris = UnDxg.StripTris(s.indices, s.nverts);
        foreach (int ix in r.tris) if (ix < 0 || ix >= r.count) throw new Exception("an index outside the vertices");
        return r;
    }

    /// The node matrices in model space and the skinned positions, as UnSceneryConverter.DecodedModel places them.
    static void Skin(UnDxg mesh, UnDxgSurface surf, Surf s)
    {
        if (s.bones == null) return;
        var palettes = mesh.palettes; int pi = surf.palette ?? 0;
        byte[] palette = palettes != null && palettes.Count > 0 ? palettes[pi < palettes.Count ? pi : 0] : null;
        var matrices = new List<double[]>();
        foreach (var node in mesh.nodes)
        {
            var matrix = new double[16]; for (int i = 0; i < 16; i++) matrix[i] = node.matrix[i];
            if (node.parent >= 0) { if (node.parent >= matrices.Count) throw new Exception("a node before its parent"); matrix = UnNum.Mul4(matrix, matrices[node.parent]); }
            matrices.Add(matrix);
        }
        for (int i = 0; i < s.count; i++)
        {
            int slot = UnNum.Int(s.bones[i]);
            int nodeIndex = palette != null ? (slot >= 0 && slot < palette.Length ? palette[slot] : -1) : (slot >= 0 && slot < mesh.nodes.Count ? slot : -1);
            if (nodeIndex < 0 || nodeIndex >= matrices.Count) continue;
            var m = matrices[nodeIndex];
            double x = s.pos[i * 3], y = s.pos[i * 3 + 1], z = s.pos[i * 3 + 2];
            s.pos[i * 3] = UnNum.Chain4(x, m[0], y, m[4], z, m[8], 1.0, m[12]);
            s.pos[i * 3 + 1] = UnNum.Chain4(x, m[1], y, m[5], z, m[9], 1.0, m[13]);
            s.pos[i * 3 + 2] = UnNum.Chain4(x, m[2], y, m[6], z, m[10], 1.0, m[14]);
        }
    }

    // ---------------------------------------------------------------------------------------------- scan

    static int Scan(string root)
    {
        int ok = 0, bad = 0; long verts = 0, tris = 0, surfaces = 0, skinned = 0, noTris = 0;
        var flags = new SortedDictionary<uint, int>();
        foreach (string rel in Files(root, ".psg"))
        {
            try
            {
                byte[] b = File.ReadAllBytes(Path.Combine(root, rel));
                if (!MxuPsg.Is(b)) throw new Exception("not a PS2 model");
                var m = UnDxg.Parse(b);
                if (m.magic != "psg" || m.end != b.Length) throw new Exception("parsed to " + m.end + " of " + b.Length);
                if (m.palettes != null) skinned++;
                foreach (var g in m.groups)
                    foreach (var s in g.surfaces)
                    {
                        var t = Take(s);
                        if (s.material >= m.textures.Count) throw new Exception("a surface's material is not in the model");
                        if ((m.palettes != null) != (t.bones != null)) throw new Exception("bones without palettes");
                        foreach (double v in t.pos) if (double.IsNaN(v) || double.IsInfinity(v)) throw new Exception("a position that is not finite");
                        surfaces++; verts += t.count; tris += t.tris.Length / 3; if (t.tris.Length == 0) noTris++;
                        flags[s.flags] = flags.TryGetValue(s.flags, out int c) ? c + 1 : 1;
                    }
                ok++;
            }
            catch (Exception e) { bad++; Console.WriteLine("FAIL  " + rel + ": " + e.Message); }
        }
        Console.WriteLine("psg   " + ok + " parsed, " + bad + " failed   (" + surfaces + " surfaces, " + verts + " vertices, " + tris + " triangles, " + skinned + " skinned models, " + noTris + " surfaces without triangles)");
        Console.WriteLine("      surface flags: " + string.Join("  ", flags.Select(kv => "0x" + kv.Key.ToString("x") + " x " + kv.Value)));
        int fails = bad;

        ok = 0; bad = 0; int empty = 0; long pixels = 0, alpha = 0;
        foreach (string rel in Files(root, ".pst"))
        {
            byte[] b = File.ReadAllBytes(Path.Combine(root, rel));
            UnDxtImage img = null; string error = null;
            try { img = UnDxt.Decode(b); } catch (Exception e) { error = e.Message; }
            if (b.Length == 0 && img == null && error == null) { empty++; continue; }
            if (img == null || img.rgba.Length != (long)img.width * img.height * 4) { bad++; Console.WriteLine("FAIL  " + rel + ": " + (error ?? "not decoded")); continue; }
            ok++; pixels += (long)img.width * img.height;
            for (int i = 3; i < img.rgba.Length; i += 4) if (img.rgba[i] < 255) { alpha++; break; }
        }
        Console.WriteLine("pst   " + ok + " decoded, " + bad + " failed, " + empty + " empty files refused (null, as a bad .dxt)   (" + pixels + " pixels, " + alpha + " textures with alpha)");
        fails += bad;

        ok = 0; bad = 0; int frames = 0;
        foreach (string rel in Files(root, ".atm"))
        {
            byte[] b = File.ReadAllBytes(Path.Combine(root, rel));
            var list = MxuPst.Frames(b); long total = 12; bool good = list != null && list.Count > 0 && list.Count == BitConverter.ToUInt32(b, 4);
            if (good) foreach (var f in list) { total += f.Length; if (UnDxt.Decode(f) == null) good = false; }
            if (good && total == b.Length) { ok++; frames += list.Count; } else { bad++; Console.WriteLine("FAIL  " + rel + ": frames"); }
        }
        Console.WriteLine("atm   " + ok + " animated textures split and decoded, " + bad + " failed   (" + frames + " frames)");
        fails += bad;

        ok = 0; bad = 0; int passes = 0;
        foreach (string rel in Files(root, ".psm"))
        {
            try
            {
                var ini = UnIni.Parse(UnNum.Latin1(MxuPsm.ToDxm(File.ReadAllBytes(Path.Combine(root, rel)))), true);
                foreach (var s in ini.Sections)
                    if (s.Name.StartsWith("ShaderPass_", StringComparison.Ordinal) && !s.Name.Contains("Animator"))
                    {
                        passes++;
                        if (s.Has("microprogramname") && !string.IsNullOrEmpty(s.Get("microprogramname")) && !s.Has("vertexshadername")) throw new Exception("[" + s.Name + "] without a VertexShaderName");
                    }
                ok++;
            }
            catch (Exception e) { bad++; Console.WriteLine("FAIL  " + rel + ": " + e.Message); }
        }
        Console.WriteLine("psm   " + ok + " rewritten and read, " + bad + " failed   (" + passes + " passes)");
        fails += bad;
        Console.WriteLine(fails == 0 ? "SCAN PASS" : "SCAN FAIL (" + fails + ")");
        return fails == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------------------------------------- dump (against pydump.py)

    sealed class Md5
    {
        readonly IncrementalHash _h = IncrementalHash.CreateHash(HashAlgorithmName.MD5); public long n;
        public void F32(double[] v) { var b = new byte[v.Length * 4]; for (int i = 0; i < v.Length; i++) BitConverter.TryWriteBytes(new Span<byte>(b, i * 4, 4), (float)v[i]); Add(b); }
        public void I32(int[] v) { var b = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, b, 0, b.Length); Add(b); }
        public void Add(byte[] b) { _h.AppendData(b); n += b.Length; }
        public override string ToString() => n == 0 ? "-" : Convert.ToHexString(_h.GetHashAndReset()).ToLowerInvariant().Substring(0, 16);
    }

    static string F3(double v) => v.ToString("F3", Inv);

    static int Dump(string root, int step)
    {
        var o = new StringBuilder();
        var psg = Files(root, ".psg");
        for (int k = 0; k < psg.Count; k += step)
        {
            var m = UnDxg.Parse(File.ReadAllBytes(Path.Combine(root, psg[k])));
            Md5 pos = new Md5(), nrm = new Md5(), uv = new Md5(), uv2 = new Md5(), col = new Md5(), bone = new Md5(), tri = new Md5();
            double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            long verts = 0, tris = 0, surfaces = 0;
            foreach (var g in m.groups)
                foreach (var s in g.surfaces)
                {
                    var t = Take(s);
                    surfaces++; verts += t.count; tris += t.tris.Length / 3;
                    for (int i = 0; i < t.pos.Length; i++) { double v = (float)t.pos[i]; if (v < lo[i % 3]) lo[i % 3] = v; if (v > hi[i % 3]) hi[i % 3] = v; }
                    pos.F32(t.pos); tri.I32(t.tris);
                    if (t.nrm != null) nrm.F32(t.nrm);
                    if (t.uv != null) uv.F32(t.uv);
                    if (t.uv2 != null) uv2.F32(t.uv2);
                    if (t.col != null) col.Add(t.col);
                    if (t.bones != null) bone.F32(t.bones);
                }
            o.Append("psg ").Append(psg[k]).Append(" g=").Append(m.groups.Count).Append(" s=").Append(surfaces).Append(" v=").Append(verts).Append(" t=").Append(tris)
                .Append(" n=").Append(m.nodes.Count).Append(" tex=").Append(string.Join(",", m.textures)).Append(" pal=").Append(m.palettes == null ? "-" : string.Join("/", m.palettes.Select(p => Convert.ToHexString(p))));
            if (verts > 0) o.Append(" b=").Append(string.Join(",", lo.Concat(hi).Select(F3)));
            o.Append(" pos=").Append(pos).Append(" nrm=").Append(nrm).Append(" uv=").Append(uv).Append(" uv2=").Append(uv2).Append(" col=").Append(col).Append(" bone=").Append(bone).Append(" tri=").Append(tri).Append('\n');
        }
        var pst = Files(root, ".pst");
        for (int k = 0; k < pst.Count; k += step)
        {
            var img = UnDxt.Decode(File.ReadAllBytes(Path.Combine(root, pst[k])));
            o.Append("pst ").Append(pst[k]);
            if (img == null) o.Append(" none\n");
            else { var h = new Md5(); h.Add(img.rgba); o.Append(' ').Append(img.width).Append('x').Append(img.height).Append(" rgba=").Append(h).Append('\n'); }
        }
        Console.Write(o.ToString());
        return 0;
    }

    // ---------------------------------------------------------------------------------------------- against the PC models

    static Dictionary<string, string> ByName(string root, string ext)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string rel in Files(root, ext))
        {
            string n = Path.GetFileNameWithoutExtension(rel).ToLowerInvariant();
            if (!d.ContainsKey(n)) d[n] = Path.Combine(root, rel);
        }
        return d;
    }

    sealed class Shape { public double[] lo, hi; public long tris, verts, facing, faced, coloured; public double[] colour = new double[4]; public List<string> textures; public bool skinned; }

    static Shape ShapeOf(byte[] b)
    {
        var m = UnDxg.Parse(b);
        var r = new Shape { textures = m.textures.Select(t => t.ToLowerInvariant()).ToList(), skinned = m.palettes != null,
            lo = new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity }, hi = new[] { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity } };
        if (m.groups.Count == 0) return r;
        foreach (var s in m.groups[0].surfaces)
        {
            var t = Take(s); Skin(m, s, t);
            var p = t.pos;
            for (int i = 0; i + 2 < t.tris.Length; i += 3)
            {
                int a = t.tris[i] * 3, bb = t.tris[i + 1] * 3, c = t.tris[i + 2] * 3;
                double ux = p[bb] - p[a], uy = p[bb + 1] - p[a + 1], uz = p[bb + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                if (t.nrm != null)
                {
                    // does the triangle face the way its vertices' normals point?
                    double dot = nx * (t.nrm[a] + t.nrm[bb] + t.nrm[c]) + ny * (t.nrm[a + 1] + t.nrm[bb + 1] + t.nrm[c + 1]) + nz * (t.nrm[a + 2] + t.nrm[bb + 2] + t.nrm[c + 2]);
                    if (dot != 0) { r.faced++; if (dot > 0) r.facing++; }
                }
                // the bounds of what is drawn (a vertex no triangle uses does not count)
                foreach (int v in new[] { a, bb, c }) for (int k = 0; k < 3; k++) { if (p[v + k] < r.lo[k]) r.lo[k] = p[v + k]; if (p[v + k] > r.hi[k]) r.hi[k] = p[v + k]; }
            }
            r.tris += t.tris.Length / 3; r.verts += t.count;
            if (t.col != null) { r.coloured += t.count; for (int i = 0; i < t.col.Length; i++) r.colour[i & 3] += t.col[i]; }
        }
        return r;
    }

    static int Pc(string root, string pcRoot)
    {
        var ps = ByName(root, ".psg"); var pc = ByName(pcRoot, ".dxg");
        var shared = ps.Keys.Where(pc.ContainsKey).OrderBy(k => k, StringComparer.Ordinal).ToList();
        // The two games do not always hold the same model under a name (finish gates, rocks ... were redone): a model counts as the
        // same asset when the texture lists and the first LOD's triangle counts are equal, as nearly the same when the texture lists
        // are equal and the triangle counts within 5 % (the PS2 strips carry a few more or fewer degenerate triangles).
        int same = 0, sameOff = 0, near = 0, nearOff = 0, other = 0, errors = 0, skinned = 0, skinnedSame = 0, normSame = 0, normOpposite = 0, normUnclear = 0, colourBoth = 0, colourOff = 0, colourOne = 0; double[] colourA = new double[4], colourB = new double[4]; long facingA = 0, facedA = 0, facingB = 0, facedB = 0;
        foreach (string name in shared)
        {
            Shape a, b;
            try { a = ShapeOf(File.ReadAllBytes(ps[name])); b = ShapeOf(File.ReadAllBytes(pc[name])); }
            catch (Exception e) { errors++; Console.WriteLine("ERROR " + name + ": " + e.Message); continue; }
            if (a.skinned) skinned++;
            double size = 0, off = 0;
            for (int k = 0; k < 3; k++) { size = Math.Max(size, b.hi[k] - b.lo[k]); off = Math.Max(off, Math.Max(Math.Abs(a.lo[k] - b.lo[k]), Math.Abs(a.hi[k] - b.hi[k]))); }
            bool boundsOk = a.tris == 0 && b.tris == 0 || off <= Math.Max(0.02, size * 0.01);
            bool texOk = a.textures.SequenceEqual(b.textures);
            long dt = Math.Abs(a.tris - b.tris);
            string what = "PS2 " + string.Join(",", a.lo.Concat(a.hi).Select(F3)) + "   PC " + string.Join(",", b.lo.Concat(b.hi).Select(F3)) + "   triangles " + a.tris + " / " + b.tris;
            if (!texOk || dt > Math.Max(4, b.tris / 20)) { other++; if (Verbose) Console.WriteLine("OTHER " + name + ": " + what + (texOk ? "" : "   textures " + string.Join(",", a.textures) + " / " + string.Join(",", b.textures))); continue; }
            if (dt == 0)
            {
                same++; if (a.skinned) skinnedSame++;
                if (!boundsOk) { sameOff++; Console.WriteLine("BOUNDS " + name + ": off by " + F3(off) + " of " + F3(size) + "   " + what); }
            }
            else
            {
                near++;
                if (!boundsOk) { nearOff++; Console.WriteLine("NEAR  " + name + ": off by " + F3(off) + " of " + F3(size) + "   " + what); }
            }
            // winding: do the triangles face the way their vertex normals point, on the same side in both files? (only where both
            // files are clear about it: some PC models' normals are not)
            if (a.coloured > 0 && b.coloured > 0)
            {
                // the stored vertex colours (D3DCOLOR bytes B, G, R, A): the model's mean, per channel
                colourBoth++; double worst = 0;
                for (int k = 0; k < 4; k++) { double x = a.colour[k] / a.coloured, y = b.colour[k] / b.coloured; colourA[k] += x; colourB[k] += y; worst = Math.Max(worst, Math.Abs(x - y)); }
                if (worst > 16) { colourOff++; if (Verbose) Console.WriteLine("COLOUR " + name + ": mean B,G,R,A PS2 " + string.Join(",", a.colour.Select(v => F3(v / a.coloured))) + "   PC " + string.Join(",", b.colour.Select(v => F3(v / b.coloured)))); }
            }
            else if (a.coloured > 0 != b.coloured > 0) colourOne++;
            facingA += a.facing; facedA += a.faced; facingB += b.facing; facedB += b.faced;
            if (a.faced == 0 || b.faced == 0 || Math.Abs(a.facing * 2 - a.faced) * 5 < a.faced * 3 || Math.Abs(b.facing * 2 - b.faced) * 5 < b.faced * 3) normUnclear++;
            else { if ((a.facing * 2 >= a.faced) == (b.facing * 2 >= b.faced)) normSame++; else { normOpposite++; Console.WriteLine("NORMAL " + name + ": triangles facing their normals PS2 " + a.facing + " of " + a.faced + ", PC " + b.facing + " of " + b.faced); } }
        }
        Console.WriteLine("pc    " + shared.Count + " model names on both (" + skinned + " skinned), " + errors + " errors");
        Console.WriteLine("      same asset (equal textures and triangle count): " + same + " (" + skinnedSame + " skinned), bounds differ in " + sameOff);
        Console.WriteLine("      nearly (equal textures, triangles within 5 % or 4): " + near + ", bounds differ in " + nearOff);
        Console.WriteLine("      another model under the name (textures or triangle count differ): " + other + (Verbose ? "" : "   (MXU_VERBOSE=1 lists them)"));
        Console.WriteLine("      triangles facing the way their vertex normals point: PS2 " + facingA + " of " + facedA + ", PC " + facingB + " of " + facedB + "; per model the same side in " + normSame + ", the other in " + normOpposite + ", unclear (under 80 % either way) in " + normUnclear);
        Console.WriteLine("      vertex colours in both files of " + colourBoth + " (in one only: " + colourOne + "): mean B,G,R,A PS2 " + string.Join(",", colourA.Select(v => F3(v / Math.Max(1, colourBoth)))) + "   PC " + string.Join(",", colourB.Select(v => F3(v / Math.Max(1, colourBoth)))) + "; a model's mean off by more than 16 in " + colourOff);
        bool pass = errors == 0 && sameOff == 0 && normOpposite == 0 && same >= 30;
        Console.WriteLine(pass ? "PC PASS" : "PC FAIL");
        return pass ? 0 : 1;
    }

    static readonly bool Verbose = Environment.GetEnvironmentVariable("MXU_VERBOSE") == "1";

    // ---------------------------------------------------------------------------------------------- against the PC materials

    /// What UnSceneryConverter.PassState reads of one pass, texture apart (the same expressions).
    sealed class State
    {
        public bool blendOn, additive, test, clampU, clampV, uv1, texTransform; public string func; public int rf, cut; public string texture;

        static string Or(string v, string d) => string.IsNullOrEmpty(v) ? d : v;
        static bool Truth(string value, bool fallback)
        {
            string s = value != null ? UnIni.Lower(UnIni.Strip(value)) : "";
            char c = s.Length > 0 ? s[0] : '\0';
            return c == 't' || c == '1' || c == 'y' ? true : c == 'f' || c == '0' || c == 'n' ? false : fallback;
        }
        static double Number(string value, double fallback)
        {
            if (value == null) return fallback;
            int comma = value.IndexOf(',');
            return UnNum.TryFloat(comma < 0 ? value : value.Substring(0, comma), out double v) ? v : fallback;
        }

        public static State Of(UnIniSection shader, string name)
        {
            string Get(string k) => shader?.Get(k);
            var s = new State();
            s.texture = UnIni.Lower(Or(Get("texturemap_1"), name));
            s.texTransform = UnIni.Lower(Or(Get("vertexshadername"), "DXVPrelit.xvu")).Contains("textransform");
            s.blendOn = Truth(Get("alphablendenable"), false);
            s.additive = s.blendOn && UnIni.Lower(Get("destblend") ?? "") == "d3dblend_one";
            s.test = Truth(Get("alphatestenable"), true); s.func = UnIni.Lower(Or(Get("alphafunc"), "d3dcmp_greater")); s.rf = UnNum.Int(Number(Get("alpharef"), 0));
            s.cut = !s.test || s.func.EndsWith("always", StringComparison.Ordinal) ? 0 : s.func.EndsWith("never", StringComparison.Ordinal) ? 255
                : s.func.EndsWith("greaterequal", StringComparison.Ordinal) ? Math.Max(s.rf, 1) : Math.Min(s.rf + 1, 255);
            string tci = Get("texcoordindex_0") ?? ""; int bar = tci.IndexOf('|');
            s.clampU = UnIni.Lower(Get("addressu_0") ?? "").Contains("clamp"); s.clampV = UnIni.Lower(Get("addressv_0") ?? "").Contains("clamp");
            s.uv1 = (bar < 0 ? tci : tci.Substring(0, bar)).Contains("1");
            return s;
        }

        /// UnSceneryConverter.Material's choice of passes.
        public static List<State> Passes(UnIni recipe, string name)
        {
            var states = new List<State>();
            int total = Math.Max(1, UnNum.Int(Number(recipe.HasSection("General") && recipe.Section("General").Has("TotalShaderPasses") ? recipe.Section("General").Get("TotalShaderPasses") : "1", 1)));
            for (int n = 1; n <= total; n++)
            {
                string sec = "ShaderPass_" + n;
                if (!recipe.HasSection(sec)) { if (n == 1) states.Add(Of(null, name)); continue; }
                var shader = recipe.Section(sec);
                if (UnNum.Int(Number(shader.Get("enablethisshader"), 1)) == 0) continue;
                if (states.Count > 0 && Number(shader.Get("materialpassstart"), 0) > 0) continue;
                states.Add(Of(shader, name));
            }
            if (states.Count == 0) states.Add(Of(null, name));
            return states;
        }
    }

    static int Psm(string root, string pcRoot)
    {
        var ps = ByName(root, ".psm"); var pc = ByName(pcRoot, ".dxm");
        var shared = ps.Keys.Where(pc.ContainsKey).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var off = new SortedDictionary<string, int>(StringComparer.Ordinal); int equal = 0, errors = 0;
        var said = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (string name in shared)
        {
            List<State> a, b;
            try
            {
                var ia = UnIni.Parse(UnNum.Latin1(MxuPsm.ToDxm(File.ReadAllBytes(ps[name]))), true); var ib = UnIni.Parse(UnNum.Latin1(File.ReadAllBytes(pc[name])), true);
                a = State.Passes(ia, name); b = State.Passes(ib, name);
                // the D3D states both files say outright, pass by pass: the mapping itself (a state one file leaves to the default is
                // not counted here)
                foreach (var sa in ia.Sections)
                {
                    if (!sa.Name.StartsWith("ShaderPass_", StringComparison.Ordinal) || sa.Name.Contains("Animator") || !ib.HasSection(sa.Name)) continue;
                    var sb = ib.Section(sa.Name);
                    foreach (string key in Keys)
                    {
                        string x = sa.Get(key), y = sb.Get(key);
                        if (string.IsNullOrEmpty(x) || string.IsNullOrEmpty(y)) continue;
                        x = UnIni.Lower(x); y = UnIni.Lower(y);
                        if (key == "alphatestenable" || key == "alphablendenable" || key == "zwriteenable" || key == "fogenable") { x = x.Substring(0, 1); y = y.Substring(0, 1); }
                        var c = said.TryGetValue(key, out var have) ? have : said[key] = new int[2];
                        c[x == y ? 0 : 1]++;
                        if (x != y && Verbose) Console.WriteLine("SAID  " + name + " [" + sa.Name + "] " + key + ": " + x + " / " + y);
                    }
                }
            }
            catch (Exception e) { errors++; Console.WriteLine("ERROR " + name + ": " + e.Message); continue; }
            var diff = new List<string>();
            void D(string what, object x, object y) { if (!Equals(x, y)) diff.Add(what + " " + x + " / " + y); }
            D("passes", a.Count, b.Count);
            for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            {
                string p = a.Count > 1 || b.Count > 1 ? "pass " + (i + 1) + " " : "";
                D(p + "texture", a[i].texture, b[i].texture); D(p + "blend", a[i].blendOn, b[i].blendOn); D(p + "additive", a[i].additive, b[i].additive);
                D(p + "cutoff", a[i].cut, b[i].cut); D(p + "clampU", a[i].clampU, b[i].clampU); D(p + "clampV", a[i].clampV, b[i].clampV);
                D(p + "uv1", a[i].uv1, b[i].uv1); D(p + "texTransform", a[i].texTransform, b[i].texTransform);
            }
            if (diff.Count == 0) { equal++; continue; }
            foreach (string d in diff)
            {
                string kind = d.Substring(0, d.IndexOf(' ', d.StartsWith("pass ", StringComparison.Ordinal) && d[5] != 'e' ? 7 : 0));
                if (kind.StartsWith("pass ", StringComparison.Ordinal)) kind = kind.Substring(7);
                off[kind] = off.TryGetValue(kind, out int c) ? c + 1 : 1;
            }
            Console.WriteLine("DIFF  " + name + ": " + string.Join("; ", diff) + "   (PS2 / PC)");
        }
        Console.WriteLine("psm   " + shared.Count + " materials on both: " + equal + " with equal pass states, " + (shared.Count - equal - errors) + " differ, " + errors + " errors");
        Console.WriteLine("      differences by value: " + (off.Count == 0 ? "none" : string.Join(", ", off.Select(kv => kv.Key + " " + kv.Value))));
        Console.WriteLine("      states both files say outright (equal / different): " + string.Join(", ", Keys.Where(said.ContainsKey).Select(k => k + " " + said[k][0] + " / " + said[k][1])));
        bool pass = errors == 0 && equal >= 30;
        Console.WriteLine(pass ? "PSM PASS" : "PSM FAIL");
        return pass ? 0 : 1;
    }

    static readonly string[] Keys = { "vertexshadername", "alphablendenable", "srcblend", "destblend", "alphatestenable", "alphafunc", "alpharef", "zwriteenable", "fogenable", "cullmode", "addressu_0", "addressv_0", "magfilter_0", "minfilter_0", "mipfilter_0" };
}
