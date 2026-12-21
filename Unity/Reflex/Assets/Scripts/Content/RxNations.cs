// RxNations: the nation a rider shows (the GARAGE's NAME & NUMBER page, NATION row; the flag left of a name on the
// motocard and the results). The list (RxNationList.cs) and the flag atlas are made from flag-icons (MIT, https://github.com/lipis/flag-icons). A code is lower case ISO 3166-1 alpha-2, or one of
// gb-eng / gb-sct / gb-wls / gb-nir; "" is no nation (no flag).
using System;

namespace Reflex.Port.Content
{
    public static partial class RxNations
    {
        public static int Count => Codes.Length;
        public static string Code(int index) => index >= 0 && index < Codes.Length ? Codes[index] : "";
        public static string Name(int index) => index >= 0 && index < Names.Length ? Names[index] : "";

        /// A code's place in the list (its flag's cell in the atlas); -1: no nation, or one the list doesn't have.
        public static int IndexOf(string code)
        {
            if (string.IsNullOrEmpty(code)) return -1;
            code = code.Trim().ToLowerInvariant();
            return Array.IndexOf(Codes, code);
        }

        /// A code as the game keeps and sends it: a known one in lower case, anything else "".
        public static string Clean(string code) { int i = IndexOf(code); return i < 0 ? "" : Codes[i]; }

        /// A nation's name ("" for none / unknown).
        public static string NameOf(string code) => Name(IndexOf(code));

        /// Its flag's cell in the atlas, in pixels from the TOP left (x, y, width, height); false: no flag.
        public static bool Cell(string code, out int x, out int y)
        {
            int i = IndexOf(code);
            x = i < 0 ? 0 : (i % Columns) * CellWidth; y = i < 0 ? 0 : (i / Columns) * CellHeight;
            return i >= 0;
        }
    }
}
