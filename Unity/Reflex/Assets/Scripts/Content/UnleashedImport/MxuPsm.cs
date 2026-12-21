// MX Unleashed (PS2, 2004) .psm material recipe rewritten as the PC .dxm text the scenery converter reads (UnScenery's PassState).
// Both are the same INI family ([General] TotalShaderPasses, [ShaderPass_N], [ShaderPass_N_Animator_K], TextureMap_N, NumAnimators,
// VertexAnimation, MaterialPassStart / End, EnableThisShader, ShaderRGBA ...): those lines stay. What differs is the render state of a
// [ShaderPass_N]: the PS2 file names the VU1 microprogram and GS register fields, the PC file a vertex shader and D3D render states.
// Each pass gets the D3D lines its PS2 keys stand for, written after the pass's own lines (a D3D key the pass already has is kept):
//   microProgramName Vu1Strip<X>.vuo             VertexShaderName = DXV<X>.xvu   (Prelit / Diffuse / ConstantColor [TexTransform], or as named)
//                    ...BackFaceCull...          CULLMODE = D3DCULL_CCW
//   alphaBlendingOnOff 0 / 1                     ALPHABLENDENABLE = FALSE / TRUE
//   inputColorA, inputColorB, inputAlphaC,       SRCBLEND, DESTBLEND: the GS equation (A - B) * C + D with A, B, D of 0 source, 1 frame,
//   inputColorD (or inputAlphaD), fixedAlphaValue  2 zero and C of 0 source alpha, 1 frame alpha, 2 the fixed value (0x80 = 1.0, as
//                                                BLENDCOLOR 0xAA000000), where a D3D factor pair says the same:
//                                                0,1,0,1 SRCALPHA / INVSRCALPHA   0,2,0,1 SRCALPHA / ONE   0,2,2,1 CONSTANTALPHA / ONE ...
//   alphaTestOnOff 0 / 1                         ALPHATESTENABLE = FALSE / TRUE
//   alphaTestMethod 0-7                          ALPHAFUNC = D3DCMP_NEVER, ALWAYS, LESS, LESSEQUAL, EQUAL, GREATEREQUAL, GREATER, NOTEQUAL
//                                                (NEVER with processingMethodWhenFailedInAlphaTest not 0 draws the colour and only keeps
//                                                the depth: ALPHATESTENABLE = FALSE, ZWRITEENABLE = FALSE)
//   alphaReferenceValue 0-128                    ALPHAREF = value x 2, at most 255
//   zWriteDisabled 1 / 0                         ZWRITEENABLE = FALSE / TRUE
//   depthTestOnOff, depthTestMethod 0-3          ZENABLE, ZFUNC = D3DCMP_NEVER, ALWAYS, LESSEQUAL, LESS (the GS depth grows towards the eye)
//   foggingOnOff 0 / 1                           FOGENABLE = FALSE / TRUE
//   wrapModeHorizontal / Vertical 0 / 1          ADDRESSU_0 / ADDRESSV_0 = D3DTADDRESS_WRAP / CLAMP
//   magFilter, minFilter 0-5                     MAGFILTER_0, MINFILTER_0, MIPFILTER_0 = D3DTEXF_POINT / LINEAR / NONE
//   TextureCoordinateIndex_N (kept)              TEXCOORDINDEX_<N-1> = the same set, where it is not 0
// A key with the GS context suffix (alphaBlendingOnOff_1 ..., the terrain materials) stands in where the plain key has no value.
// Not carried over (no D3D state the converter reads, or none that says the same): k / L (mip level bias), the blend equations with a
// negative or doubled term ((0 - Cs) * As + Cd "subtractive" and the like: ALPHABLENDENABLE alone is written), destination alpha test,
// processingMethodWhenFailedInAlphaTest other than with NEVER (the PC files test alpha the plain way there too), textureFunction,
// colorClampingMethod, the second GS context (.._2), and the [Prologue] / [Epilogue] / [FilterSection] / [FilterStream] sections
// (render targets and screen filters: copied as they are). Texture names keep their form (name, or name.tga).
// The text is read as UnIni reads it (first '=' or ':' splits, keys without case, the last of a repeated key counts) and written one
// option per line without indent, so no line can be taken as the continuation of the one above; a "; comment" after a value is dropped
// (the PC reader has no inline comments).
using System;
using System.Collections.Generic;
using System.Text;

namespace Reflex.Port.Content.UnleashedImport
{
    public static class MxuPsm
    {
        /// plantTest (every MX Unleashed level; an older converter kept the supercross levels without it): a blended pass that does not switch the alpha test
        /// on gets no ALPHAREF from its alphaReferenceValue. The ecosystem atlases are such passes (alphaBlendingOnOff = 1,
        /// alphaReferenceValue = 120, no alphaTestOnOff: every national's trees and bushes); the Xbox disc's file of the same material
        /// (fallddecidousmx.dxm) has ALPHABLENDENABLE alone. With the reference written the scenery read an alpha test at 240 of 255
        /// (its default for a missing ALPHATESTENABLE is on): the leaves were cut thin and lit as solids, dark from below, where the
        /// same tree from the Xbox disc is a blended hard-edged atlas, which the game draws as foliage.
        public static byte[] ToDxm(byte[] psm, bool plantTest = false)
        {
            string text = UnNum.Latin1(psm ?? new byte[0]);
            var o = new StringBuilder(text.Length + 256);
            Dictionary<string, string> pass = null;   // the open [ShaderPass_N]'s options (lower-case key -> value), null in other sections
            foreach (string raw in text.Split('\n'))
            {
                string line = UnIni.Strip(raw);
                if (line.Length == 0) { o.Append('\n'); continue; }
                if (line[0] == ';' || line[0] == '#') { o.Append(line).Append('\n'); continue; }
                int close = line[0] == '[' ? line.IndexOf(']', 1) : -1;
                if (close > 1)
                {
                    if (pass != null) State(pass, o, plantTest);
                    string name = line.Substring(1, close - 1);
                    pass = IsPass(name) ? new Dictionary<string, string>(StringComparer.Ordinal) : null;
                    o.Append('[').Append(name).Append("]\n");
                    continue;
                }
                int delim = -1;
                for (int i = 0; i < line.Length; i++) if (line[i] == '=' || line[i] == ':') { delim = i; break; }
                if (delim < 0) { o.Append(line).Append('\n'); continue; }   // an option without a value
                string key = UnIni.RStrip(line.Substring(0, delim)), value = line.Substring(delim + 1);
                int comment = value.IndexOf(';');
                if (comment >= 0) value = value.Substring(0, comment);
                value = UnIni.Strip(value);
                // Some disc materials quote a name (texture = "SX04_d"); the PC files never do.
                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"') value = UnIni.Strip(value.Substring(1, value.Length - 2));
                o.Append(key).Append(" = ").Append(value).Append('\n');
                if (pass != null) pass[UnIni.Lower(key)] = value;
            }
            if (pass != null) State(pass, o, plantTest);
            var bytes = new byte[o.Length];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)o[i];
            return bytes;
        }

        /// "ShaderPass_<digits>" (not its animators).
        static bool IsPass(string section)
        {
            const string head = "ShaderPass_";
            if (!section.StartsWith(head, StringComparison.Ordinal) || section.Length == head.Length) return false;
            for (int i = head.Length; i < section.Length; i++) if (section[i] < '0' || section[i] > '9') return false;
            return true;
        }

        static readonly string[] Cmp = { "D3DCMP_NEVER", "D3DCMP_ALWAYS", "D3DCMP_LESS", "D3DCMP_LESSEQUAL", "D3DCMP_EQUAL", "D3DCMP_GREATEREQUAL", "D3DCMP_GREATER", "D3DCMP_NOTEQUAL" };
        static readonly string[] ZCmp = { "D3DCMP_NEVER", "D3DCMP_ALWAYS", "D3DCMP_LESSEQUAL", "D3DCMP_LESS" };
        // GS minification 0 nearest, 1 linear, 2 nearest mip nearest, 3 nearest mip linear, 4 linear mip nearest, 5 linear mip linear
        static readonly string[] MinF = { "POINT", "LINEAR", "POINT", "POINT", "LINEAR", "LINEAR" }, MipF = { "NONE", "NONE", "POINT", "LINEAR", "POINT", "LINEAR" };

        /// The D3D lines of one pass.
        static void State(Dictionary<string, string> p, StringBuilder o, bool plantTest)
        {
            // the value of a GS key: its own, or the first context's
            string Raw(string k) => p.TryGetValue(k, out string v) && v.Length > 0 ? v : p.TryGetValue(k + "_1", out v) && v.Length > 0 ? v : null;
            int? Num(string k)
            {
                string v = Raw(k);
                if (v == null) return null;
                int comma = v.IndexOf(',');
                return UnNum.TryFloat(comma < 0 ? v : v.Substring(0, comma), out double d) && d >= -1e6 && d <= 1e6 ? (int)d : (int?)null;
            }
            void Put(string k, string v) { if (!p.ContainsKey(UnIni.Lower(k))) o.Append(k).Append(" = ").Append(v).Append('\n'); }
            void Flag(string d3d, int? v, bool invert = false) { if (v == 0 || v == 1) Put(d3d, (v == 1) != invert ? "TRUE" : "FALSE"); }

            string mp = UnIni.Lower(Raw("microprogramname") ?? "");
            if (mp.Length > 0)
            {
                bool tt = mp.Contains("textransform");
                string vs = mp.Contains("constantcolor") ? "DXVConstantColor" : mp.Contains("prelit") ? "DXVPrelit" : mp.Contains("diffuse") ? "DXVDiffuse" : null;
                if (vs != null) vs += tt ? "TexTransform.xvu" : ".xvu";
                else
                {
                    // the others (terrain, particles, env maps ...): the PC name is the PS2 one with the other prefix
                    string stem = Raw("microprogramname"); int dot = stem.LastIndexOf('.');
                    if (dot > 0) stem = stem.Substring(0, dot);
                    string low = UnIni.Lower(stem);
                    stem = low.StartsWith("vu1strip", StringComparison.Ordinal) ? stem.Substring(8) : low.StartsWith("vu1", StringComparison.Ordinal) ? stem.Substring(3) : stem;
                    vs = "DXV" + stem + ".xvu";
                }
                Put("VertexShaderName", vs);
                if (mp.Contains("backfacecull")) Put("CULLMODE", "D3DCULL_CCW");
            }

            Flag("ALPHABLENDENABLE", Num("alphablendingonoff"));
            int? a = Num("inputcolora"), b = Num("inputcolorb"), c = Num("inputalphac"), d = Num("inputcolord") ?? Num("inputalphad");
            if (a.HasValue && b.HasValue && c.HasValue && d.HasValue && a >= 0 && a <= 2 && b >= 0 && b <= 2 && c >= 0 && c <= 2 && d >= 0 && d <= 2)
            {
                // (A - B) * C + D as source x S + frame x D: each factor is 0, 1, C, 1 - C (or -C / 1 + C, which D3D factors cannot say)
                int Factor(int which) => (a == which ? 1 : 0) - (b == which ? 1 : 0) + (d == which ? 10 : 0);   // C's count + 10 x the constant
                string Name(int f)
                {
                    string alpha = c == 0 ? "SRCALPHA" : c == 1 ? "DESTALPHA" : "CONSTANTALPHA";
                    return f == 0 ? "D3DBLEND_ZERO" : f == 10 ? "D3DBLEND_ONE" : f == 1 ? "D3DBLEND_" + alpha : f == 9 ? "D3DBLEND_INV" + alpha : null;
                }
                string src = Name(Factor(0)), dst = Name(Factor(1));
                if (src != null && dst != null)
                {
                    Put("SRCBLEND", src); Put("DESTBLEND", dst);
                    int? fix = Num("fixedalphavalue");
                    if (c == 2 && fix.HasValue) Put("BLENDCOLOR", "0x" + Math.Max(0, Math.Min(fix.Value * 2, 255)).ToString("x2") + "000000");
                }
            }

            int? test = Num("alphatestonoff"), method = Num("alphatestmethod"), fail = Num("processingmethodwhenfailedinalphatest");
            bool depthOnly = test == 1 && method == 0 && fail.HasValue && fail != 0;
            if (depthOnly) Put("ALPHATESTENABLE", "FALSE");
            else
            {
                Flag("ALPHATESTENABLE", test);
                if (method >= 0 && method <= 7) Put("ALPHAFUNC", Cmp[method.Value]);
            }
            int? rf = Num("alphareferencevalue");
            if (rf.HasValue && !(plantTest && test == null && Num("alphablendingonoff") == 1)) Put("ALPHAREF", Math.Max(0, Math.Min(rf.Value * 2, 255)).ToString(System.Globalization.CultureInfo.InvariantCulture));

            if (depthOnly) Put("ZWRITEENABLE", "FALSE"); else Flag("ZWRITEENABLE", Num("zwritedisabled"), true);
            int? zt = Num("depthtestonoff"), zm = Num("depthtestmethod");
            if (zt == 0 || zt == 1) Put("ZENABLE", zt == 1 ? "D3DZB_TRUE" : "D3DZB_FALSE");
            if (zm >= 0 && zm <= 3) Put("ZFUNC", ZCmp[zm.Value]);
            Flag("FOGENABLE", Num("foggingonoff"));

            int? wu = Num("wrapmodehorizontal"), wv = Num("wrapmodevertical");
            if (wu == 0 || wu == 1) Put("ADDRESSU_0", wu == 1 ? "D3DTADDRESS_CLAMP" : "D3DTADDRESS_WRAP");
            if (wv == 0 || wv == 1) Put("ADDRESSV_0", wv == 1 ? "D3DTADDRESS_CLAMP" : "D3DTADDRESS_WRAP");
            int? mag = Num("magfilter"), min = Num("minfilter");
            if (mag == 0 || mag == 1) Put("MAGFILTER_0", mag == 1 ? "D3DTEXF_LINEAR" : "D3DTEXF_POINT");
            if (min >= 0 && min <= 5) { Put("MINFILTER_0", "D3DTEXF_" + MinF[min.Value]); Put("MIPFILTER_0", "D3DTEXF_" + MipF[min.Value]); }
            for (int n = 1; n <= 4; n++)
            {
                // the plain value: this key's _1 is the first texture, not a GS context
                if (p.TryGetValue("texturecoordinateindex_" + n, out string v) && UnNum.TryFloat(v, out double set) && set >= 1 && set <= 7)
                    Put("TEXCOORDINDEX_" + (n - 1), ((int)set).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }
}
