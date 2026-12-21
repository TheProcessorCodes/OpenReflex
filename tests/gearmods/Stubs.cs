// TEST ONLY (tests/gearmods): the few game types KitPacks / RfxData name, as the game defines them, so the pack readers build on .NET.
using System;
using System.IO;
using System.Text;

namespace Reflex.Port.Content
{
    internal static class BikeMods
    {
        public const string NamespaceMark = "mod:";
        public static (string id, string db) Split(string db)
        {
            if (db == null || !db.StartsWith(NamespaceMark, StringComparison.Ordinal)) return (null, db);
            int e = db.LastIndexOf('>');
            return e < NamespaceMark.Length ? (null, db) : (db.Substring(NamespaceMark.Length, e - NamespaceMark.Length), db.Substring(e + 1));
        }
        public static string BaseDb(string db) => Split(db).db;
    }
    public static class ReflexAssetImport
    {
        public const string ExtractedMarker = "reflex-extracted-v1.txt";
        // (ReflexAssetImport.Segment / AssetPath: the import's own mapping)
        public static string Segment(string value)
        {
            var result = new StringBuilder();
            foreach (byte b in Encoding.UTF8.GetBytes(value ?? ""))
                if (b >= 65 && b <= 90 || b >= 97 && b <= 122 || b >= 48 && b <= 57 || b == 95 || b == 45) result.Append((char)b); else result.Append('%').Append(b.ToString("X2"));
            return result.ToString();
        }
        public static string AssetPath(string database, string package, string asset, string type) => "Assets/" + Segment(type) + "/" + Segment(database) + "/" + Segment(package) + "/" + Segment(asset) + "." + Segment(type);
    }
    // (RxFiles: the game's file layer over the packed game-files archive; here the plain file system)
    public static class RxFiles
    {
        public static Action EnsureCore;
        public static bool Exists(string path) => File.Exists(path);
        public static long Length(string path) => new FileInfo(path).Length;
        public static bool Packed(string path) => false;
        public static byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);
        public static void ReadAt(string path, long offset, byte[] buffer, int at, int count)
        {
            using (var f = File.OpenRead(path)) { f.Position = offset; int n = 0; while (n < count) { int r = f.Read(buffer, at + n, count - n); if (r <= 0) throw new EndOfStreamException(path); n += r; } }
        }
    }
}

namespace Reflex.Port.RxCore
{
    // (the core library's .rxmod reader: not loaded here, every archive reads as none)
    public static class RxArchiveNative
    {
        public static string LastError() => "no core library in the tests";
        public static IntPtr Open(string file) => IntPtr.Zero;
        public static string Meta(IntPtr a) => null;
        public static void Close(IntPtr a) { }
        public static bool Read(IntPtr a, int index, long offset, byte[] buffer, int at, int n) => false;
        public static void List(IntPtr a, out string[] paths, out long[] sizes, out bool[] refs) { paths = new string[0]; sizes = new long[0]; refs = new bool[0]; }
    }
}
