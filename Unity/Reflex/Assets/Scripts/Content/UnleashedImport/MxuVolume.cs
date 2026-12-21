// MX Unleashed (2004): the disc as the converter's source, the PS2 disc (SLUS-20767) or the Xbox one. The game is the PC MX vs ATV
// Unleashed's predecessor on the same engine. Its track files are the PC ones: on the Xbox disc as they are (.dx.trn / .dxg / .dxt /
// .dxm), on the PS2 disc in PS2 dress (.ps2.trn / .psg / .pst / .psm; .scn / .toy / .tdf / .esb / .col as they are). One track of the
// disc is mounted as the two archives UnConvert asks a data folder for ("<id>.pak", "UI.pak": UnPakSource), every file under the name
// the PC game gives it, so the converter runs as it is; the readers (UnTrn, UnDxg, UnDxt) tell the PS2 bytes by their headers.
// Both discs give the same race line, terrain and start on every track, and the same collision on 40 of the 51 (the others: the two
// ports place a few solid objects differently); the look differs (DXT vs palette textures, the trees).
//
//   PS2 disc     ISO 9660 (2048-byte sectors); the root holds MX.PSR, the one archive with everything.
//   Xbox disc    XDVDFS (2048-byte sectors): "MICROSOFT*XBOX*MEDIA" at 0x10000 of the game partition, which starts at 0 (a trimmed
//                image) or at 0x18300000 / 0x2080000 / 0xFD90000 (a full one: video partition first). Then u32 root directory sector,
//                u32 bytes. A directory is a binary tree of entries at 4-byte steps: u16 left, u16 right (in 4-byte steps, 0: none;
//                0xFFFF: padding), u32 sector, u32 size, u8 attributes (0x10: a directory), u8 name length, name. The same
//                Tracks\<id>.res files as MX.PSR's, loose.
//   Xbox folder  the Xbox disc's files copied out as they are (default.xbe beside Tracks\, UI\ ...): read from the folder, the same
//                bytes as from the image. Xbox only: the PS2 disc's files are one MX.PSR, which nobody unpacks.
//   MX.PSR       u32 2, u32 count, u32 ?, u32 ?, u32 directory bytes, u32 ?; from 0x18 count x { u32 n, char name[n] ("Tracks\nat01.res"),
//                u32 size, u32 sector }; a file starts at sector * 2048 of the archive. Names repeat (the disc lays some files out
//                twice): the first is taken.
//   .res         u32 3, u32, u32, u32, u32 table bytes; u16 chunk[table bytes / 2] from 0x14 (0: none); then u32 count, u32 directory bytes,
//                count x { u32 n, char name[n] (some NUL-terminated inside n), u32 offset, u32 size }; then per chunk its zlib stream
//                (chunk[i] bytes, inflating to 0x6000) and one 0xFF byte. offset / size address the inflated bytes laid end to end.
//   a track      Tracks\<id>.res (the world: scene, terrain, models, textures, collision, vegetation) and Tracks\<id>_2.res (the race:
//                course .tdf, waypoints, shared bike / UI parts). ids: nat01..22, sx01..24, free06 / 07 / 09 / 10 / 11 (<id>_ss: the
//                split-screen cut of a free ride map, not a track of its own). Pictures: UI\trackpreview.res (ui\tex\<id>_preview_0n.pst).
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Reflex.Port.Content.UntamedImport;

namespace Reflex.Port.Content.UnleashedImport
{
    /// A .res archive, inflated.
    public sealed class MxuRes
    {
        public sealed class Entry { public string Name; public int Offset, Size; }
        public readonly List<Entry> Entries = new List<Entry>();
        public byte[] Blob;

        static uint U32(byte[] b, long o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        static InvalidDataException Bad(string what) => new InvalidDataException("MX Unleashed .res: " + what);

        public static MxuRes Parse(byte[] d)
        {
            if (d == null || d.Length < 0x20 || U32(d, 0) != 3) throw Bad("not a version 3 archive");
            long table = U32(d, 16);
            if ((table & 1) != 0 || 0x14 + table + 8 > d.Length) throw Bad("header outside the file");
            int chunks = (int)(table / 2);
            long p = 0x14 + table;
            uint count = U32(d, p); long dirLen = U32(d, p + 4);
            p += 8;
            long dirEnd = p + dirLen;
            if (dirEnd > d.Length || count > 1 << 20) throw Bad("directory outside the file");
            var r = new MxuRes();
            for (uint i = 0; i < count; i++)
            {
                if (p + 4 > dirEnd) throw Bad("directory entry outside the directory");
                long n = U32(d, p); p += 4;
                if (n > 512 || p + n + 8 > dirEnd) throw Bad("directory entry outside the directory");
                int len = (int)n; while (len > 0 && d[p + len - 1] == 0) len--;
                r.Entries.Add(new Entry { Name = UnPak.Latin1(d, (int)p, len), Offset = (int)U32(d, p + n), Size = (int)U32(d, p + n + 4) });
                p += n + 8;
            }
            var blob = new MemoryStream(chunks * 0x6000);
            long q = dirEnd;
            for (int i = 0; i < chunks; i++)
            {
                int c = d[0x14 + 2 * i] | d[0x15 + 2 * i] << 8;
                if (c == 0) continue;   // the table ends with an empty entry
                if (q + c > d.Length) throw Bad("chunk " + i + " outside the file");
                byte[] u = UxZlib.Decompress(d, (int)q, c);
                blob.Write(u, 0, u.Length);
                q += c + 1;
            }
            r.Blob = blob.ToArray();
            foreach (var e in r.Entries)
                if (e.Offset < 0 || e.Size < 0 || (long)e.Offset + e.Size > r.Blob.Length) throw Bad(e.Name + " lies outside the archive's data");
            return r;
        }

        public byte[] Read(Entry e) { var o = new byte[e.Size]; Buffer.BlockCopy(Blob, e.Offset, o, 0, e.Size); return o; }
    }

    /// The disc (the .iso file): the PS2 disc's MX.PSR or the Xbox disc's files, by their paths ("Tracks\nat01.res").
    public sealed class MxuVolume : IDisposable
    {
        public const string Archive = "MX.PSR";
        const int Sector = 2048;
        static readonly long[] XboxPartitions = { 0, 0x18300000, 0x2080000, 0xFD90000 };

        /// "PS2" or "Xbox": which disc this is.
        public string Platform { get; private set; } = "PS2";

        readonly FileStream _f;   // (null: an Xbox folder)
        readonly Dictionary<string, string> _loose = new Dictionary<string, string>(StringComparer.Ordinal);   // an Xbox folder: key -> file
        readonly object _lock = new object();
        long _psr; long _psrSize;
        readonly Dictionary<string, KeyValuePair<long, long>> _files = new Dictionary<string, KeyValuePair<long, long>>(StringComparer.Ordinal);   // key -> (offset in the iso, size)
        readonly List<string> _names = new List<string>();

        public string Path { get; }
        /// The disc's files as it spells them ("Tracks\nat01.res"), in directory order.
        public IReadOnlyList<string> Names => _names;

        MxuVolume(string path, FileStream f) { Path = path; _f = f; }

        static string Key(string name) => name.ToLowerInvariant().Replace('/', '\\');
        static uint U32(byte[] b, long o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        static InvalidDataException Bad(string what) => new InvalidDataException("MX Unleashed disc: " + what);

        /// The Xbox game's executable: a folder with it and Tracks\ is the Xbox disc's files (XboxFolder).
        public const string XboxExe = "default.xbe";

        /// InvalidDataException when the file is neither an Xbox (XDVDFS) image nor an ISO 9660 image with MX.PSR in its root, or the
        /// folder not the Xbox disc's files (XboxFolder).
        public static MxuVolume Open(string isoPath)
        {
            if (Directory.Exists(isoPath)) return OpenFolder(isoPath);
            var f = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var v = new MxuVolume(isoPath, f);
            try { if (!v.ReadXbox()) { v.ReadIso(); v.ReadPsr(); } }
            catch { f.Dispose(); throw; }
            return v;
        }

        /// Whether a folder holds the Xbox disc's files: default.xbe and Tracks\ beside it (cheap: no file is read).
        public static bool XboxFolder(string dir)
        {
            try { return Directory.Exists(dir) && File.Exists(System.IO.Path.Combine(dir, XboxExe)) && Directory.Exists(System.IO.Path.Combine(dir, "Tracks")); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { return false; }
        }

        static MxuVolume OpenFolder(string dir)
        {
            if (!XboxFolder(dir)) throw Bad("not the Xbox disc's files (no " + XboxExe + " with a Tracks folder beside it): " + dir);
            var v = new MxuVolume(dir, null) { Platform = "Xbox" };
            // the tracks and their pictures: Tracks\*.res, UI\trackpreview.res (any letter case: a copy made on another system)
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string top = System.IO.Path.GetFileName(sub);
                if (!string.Equals(top, "Tracks", StringComparison.OrdinalIgnoreCase) && !string.Equals(top, "UI", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (string file in Directory.GetFiles(sub))
                {
                    string name = top + "\\" + System.IO.Path.GetFileName(file), k = Key(name);
                    if (!k.EndsWith(".res", StringComparison.Ordinal) || v._loose.ContainsKey(k)) continue;
                    v._names.Add(name); v._loose[k] = file;
                }
            }
            return v;
        }

        /// Whether the file looks like this game's disc (cheap: the volume descriptor and the root directory), or the folder the Xbox disc's files.
        public static bool Is(string isoPath)
        {
            try { using (var v = Open(isoPath)) return v.Has("Tracks\\nat01.res") || v.Has("Tracks\\sx01.res"); }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { return false; }
        }

        byte[] At(long offset, long n)
        {
            if (offset < 0 || n < 0 || offset + n > _f.Length) throw Bad("a read past the end of the image");
            var b = new byte[n];
            lock (_lock)
            {
                _f.Seek(offset, SeekOrigin.Begin);
                int got = 0;
                while (got < b.Length) { int k = _f.Read(b, got, b.Length - got); if (k <= 0) throw new EndOfStreamException("truncated disc image: " + Path); got += k; }
            }
            return b;
        }

        /// The Xbox disc's files (false: not an XDVDFS image).
        bool ReadXbox()
        {
            foreach (long b in XboxPartitions)
            {
                if (b + 0x10000 + 28 > _f.Length) continue;
                byte[] vd = At(b + 0x10000, 28);
                if (Encoding.ASCII.GetString(vd, 0, 20) != "MICROSOFT*XBOX*MEDIA") continue;
                Platform = "Xbox";
                var seen = new HashSet<long>();
                Walk(b, U32(vd, 20), U32(vd, 24), "", seen);
                return true;
            }
            return false;
        }

        void Walk(long partition, long sector, long size, string path, HashSet<long> seen)
        {
            if (size == 0) return;
            if (size > 1 << 22 || !seen.Add(sector) || seen.Count > 4096) throw Bad("an Xbox directory this reader does not know");
            byte[] d = At(partition + sector * Sector, size);
            var todo = new Stack<int>(); todo.Push(0);
            var visited = new HashSet<int>();
            while (todo.Count > 0)
            {
                int o = todo.Pop() * 4;
                if (!visited.Add(o) || o + 14 > d.Length) continue;
                int left = d[o] | d[o + 1] << 8, right = d[o + 2] | d[o + 3] << 8;
                if (left == 0xFFFF) continue;
                long at = U32(d, o + 4), n = U32(d, o + 8); int attr = d[o + 12], nl = d[o + 13];
                if (o + 14 + nl > d.Length) throw Bad("an Xbox directory entry outside its directory");
                string name = path + UnPak.Latin1(d, o + 14, nl);
                if ((attr & 0x10) != 0) Walk(partition, at, n, name + "\\", seen);
                else if (partition + at * Sector + n <= _f.Length)
                {
                    _names.Add(name);
                    string k = Key(name); if (!_files.ContainsKey(k)) _files[k] = new KeyValuePair<long, long>(partition + at * Sector, n);
                }
                if (left != 0) todo.Push(left);
                if (right != 0) todo.Push(right);
            }
        }

        void ReadIso()
        {
            if (_f.Length < 17L * Sector) throw Bad("not an ISO 9660 image");
            byte[] pvd = At(16L * Sector, Sector);
            if (pvd[0] != 1 || pvd[1] != 'C' || pvd[2] != 'D' || pvd[3] != '0' || pvd[4] != '0' || pvd[5] != '1') throw Bad("not an ISO 9660 image");
            long lba = U32(pvd, 156 + 2), size = U32(pvd, 156 + 10);
            if (size > 1 << 20) throw Bad("root directory too large");
            byte[] dir = At(lba * Sector, size);
            for (int i = 0; i < dir.Length;)
            {
                int l = dir[i];
                if (l == 0) { i = (i / Sector + 1) * Sector; continue; }
                if (i + l > dir.Length || l < 34) break;
                int nl = dir[i + 32];
                string name = UnPak.Latin1(dir, i + 33, Math.Min(nl, l - 33));
                int semi = name.IndexOf(';'); if (semi >= 0) name = name.Substring(0, semi);
                if ((dir[i + 25] & 2) == 0 && string.Equals(name, Archive, StringComparison.OrdinalIgnoreCase))
                {
                    _psr = (long)U32(dir, i + 2) * Sector; _psrSize = U32(dir, i + 10);
                    if (_psr + _psrSize > _f.Length) throw Bad(Archive + " runs past the end of the image (an incomplete copy?)");
                    return;
                }
                i += l;
            }
            throw Bad("no " + Archive + " on the disc (not MX Unleashed?)");
        }

        void ReadPsr()
        {
            byte[] h = At(_psr, 0x18);
            uint count = U32(h, 4); long dirLen = U32(h, 16);
            if (count == 0 || count > 1 << 16 || dirLen > 1 << 24 || 0x18 + dirLen > _psrSize) throw Bad(Archive + " has no directory this reader knows");
            byte[] d = At(_psr + 0x18, dirLen);
            long p = 0;
            for (uint i = 0; i < count; i++)
            {
                if (p + 4 > d.Length) throw Bad(Archive + ": directory entry outside the directory");
                long n = U32(d, p); p += 4;
                if (n > 512 || p + n + 8 > d.Length) throw Bad(Archive + ": directory entry outside the directory");
                string name = UnPak.Latin1(d, (int)p, (int)n);
                long size = U32(d, p + n), at = (long)U32(d, p + n + 4) * Sector;
                p += n + 8;
                if (at + size > _psrSize) continue;   // the two <PAD> entries
                _names.Add(name);
                string k = Key(name);
                if (!_files.ContainsKey(k)) _files[k] = new KeyValuePair<long, long>(_psr + at, size);
            }
        }

        public bool Has(string name) => _files.ContainsKey(Key(name)) || _loose.ContainsKey(Key(name));
        /// A file's size in bytes (0: not there).
        public long Size(string name)
        {
            if (_loose.TryGetValue(Key(name), out string file)) { try { return new FileInfo(file).Length; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return 0; } }
            return _files.TryGetValue(Key(name), out var f) ? f.Value : 0;
        }

        public byte[] Read(string name)
        {
            if (_loose.TryGetValue(Key(name), out string file))
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (s.Length > int.MaxValue) throw Bad(name + " is too large");
                    var b = new byte[s.Length]; int got = 0;
                    while (got < b.Length) { int k = s.Read(b, got, b.Length - got); if (k <= 0) throw new EndOfStreamException("truncated file: " + file); got += k; }
                    return b;
                }
            if (!_files.TryGetValue(Key(name), out var f)) throw new FileNotFoundException("The MX Unleashed disc has no " + name, name);
            return At(f.Key, f.Value);
        }

        /// The disc's own track ids ("nat01", "sx01", "free06"), in directory order: Tracks\<id>.res with its Tracks\<id>_2.res.
        public List<string> TrackIds()
        {
            var ids = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string n in _names)
            {
                string k = Key(n);
                if (!k.StartsWith("tracks\\", StringComparison.Ordinal) || !k.EndsWith(".res", StringComparison.Ordinal)) continue;
                string id = k.Substring(7, k.Length - 11);
                if (id.EndsWith("_2", StringComparison.Ordinal) || id.EndsWith("_ss", StringComparison.Ordinal) || id.Contains("_ss_")) continue;
                if (Has("Tracks\\" + id + "_2.res") && seen.Add(id)) ids.Add(id);
            }
            return ids;
        }

        public void Dispose() => _f?.Dispose();

        // ------------------------------------------------------------------------------------------------------------ a track, mounted

        /// One track of the disc as the PC game's archives. Dispose unmounts.
        public sealed class TrackMount : UnPakSource.IMount, IDisposable
        {
            /// What UnConvert.ConvertLevel takes as its source data folder.
            public string Key { get; }
            readonly string _track, _sha;
            readonly List<KeyValuePair<string, Func<byte[]>>> _world = new List<KeyValuePair<string, Func<byte[]>>>(), _ui = new List<KeyValuePair<string, Func<byte[]>>>();

            internal TrackMount(MxuVolume v, string sourceId, string track)
            {
                _track = track;
                Key = "mxu:" + Guid.NewGuid().ToString("N");
                string id = sourceId.ToLowerInvariant();
                byte[] a = v.Read("Tracks\\" + id + ".res"), b = v.Read("Tracks\\" + id + "_2.res");
                using (var sha = SHA256.Create())
                {
                    sha.TransformBlock(a, 0, a.Length, null, 0); sha.TransformFinalBlock(b, 0, b.Length);
                    var sb = new StringBuilder(); foreach (byte x in sha.Hash) sb.Append(x.ToString("x2")); _sha = sb.ToString();
                }
                // every level's pictures the right way round (MxuPst.Upright), and its plants without the lone alpha reference
                // (MxuPsm.ToDxm's plantTest): the nationals since MxuScenery 7, the free ride maps since 8, the supercross levels since 9
                // (Denver's over-under table, the stadiums' banners, jumbotrons and blimps were striped)
                // the world first: the scenery's file table takes the first of a name both hold (col\template.cmt)
                foreach (var res in new[] { MxuRes.Parse(a), MxuRes.Parse(b) })
                    foreach (var e in res.Entries) Add(_world, res, e, id, track);
                if (v.Has("UI\\trackpreview.res"))
                {
                    var res = MxuRes.Parse(v.Read("UI\\trackpreview.res"));
                    string low = track.ToLowerInvariant(), stem = "ui\\tex\\" + id + "_preview_0";
                    foreach (var e in res.Entries)
                    {
                        string k = MxuVolume.Key(e.Name);
                        bool pic = k.EndsWith(".pst", StringComparison.Ordinal) || k.EndsWith(".dxt", StringComparison.Ordinal);   // (PS2 / Xbox)
                        if (!k.StartsWith(stem, StringComparison.Ordinal) || !pic || e.Size == 0) continue;
                        var entry = e;
                        _ui.Add(new KeyValuePair<string, Func<byte[]>>("Data\\UI\\Tex\\" + low + k.Substring(("ui\\tex\\" + id).Length, k.Length - ("ui\\tex\\" + id).Length - 4) + ".dxt", () => res.Read(entry)));
                    }
                }
                UnPakSource.Mount(Key, this);
            }

            /// The names one file of the track goes by: its own path, and the path and extension the PC game has for it.
            static void Add(List<KeyValuePair<string, Func<byte[]>>> list, MxuRes res, MxuRes.Entry e, string id, string track)
            {
                Func<byte[]> load = () => res.Read(e);
                string name = e.Name.Replace('/', '\\'), low = name.ToLowerInvariant();
                if (low.EndsWith(".pst", StringComparison.Ordinal)) load = () => MxuPst.Upright(res.Read(e));
                list.Add(new KeyValuePair<string, Func<byte[]>>(name, load));
                string dir = "tracks\\" + id + "\\";
                string rest = low.StartsWith(dir, StringComparison.Ordinal) ? name.Substring(dir.Length) : null;
                string pc = rest != null ? "Data\\Env\\" + track + "\\" + rest : name;
                // (under its own name too: the scene names its ecosystem file, "nat01.esb")
                if (rest != null) list.Add(new KeyValuePair<string, Func<byte[]>>(pc, load));
                // <id>.scn -> <track>.scn, <id>ai.tdf -> <track>AI.tdf, <id>.ps2.trn -> <track>.dx.trn
                if (rest != null && rest.IndexOf('\\') < 0)
                {
                    string r = rest.ToLowerInvariant();
                    if (r == id + ".ps2.trn") pc = "Data\\Env\\" + track + "\\" + track + ".dx.trn";
                    else if (r.StartsWith(id + ".", StringComparison.Ordinal)) pc = "Data\\Env\\" + track + "\\" + track + rest.Substring(id.Length);
                    else if (r == id + "ai.tdf") pc = "Data\\Env\\" + track + "\\" + track + "AI.tdf";
                    else if (r == id + "mr1.tdf") pc = "Data\\Env\\" + track + "\\" + track + "MR1.tdf";
                }
                string lp = pc.ToLowerInvariant();
                if (lp.EndsWith(".psg", StringComparison.Ordinal)) pc = pc.Substring(0, pc.Length - 4) + ".dxg";
                else if (lp.EndsWith(".pst", StringComparison.Ordinal)) pc = pc.Substring(0, pc.Length - 4) + ".dxt";
                else if (lp.EndsWith(".psm", StringComparison.Ordinal)) { pc = pc.Substring(0, pc.Length - 4) + ".dxm"; var raw = load; load = () => MxuPsm.ToDxm(raw(), true); }
                else if (lp.EndsWith(".atm", StringComparison.Ordinal)) pc = pc.Substring(0, pc.Length - 4) + ".atx";
                else if (lp.EndsWith(".ps2.cub", StringComparison.Ordinal)) pc = pc.Substring(0, pc.Length - 8) + ".cub";
                if (!string.Equals(pc, name, StringComparison.Ordinal)) list.Add(new KeyValuePair<string, Func<byte[]>>(pc, load));
            }

            public IEnumerable<string> Names => new[] { _track + ".pak", "UI.pak" };

            public UnPak Open(string name)
            {
                string n = System.IO.Path.GetFileName(name);
                if (string.Equals(n, _track + ".pak", StringComparison.OrdinalIgnoreCase)) return UnPak.Virtual(Key + "/" + n, _world);
                if (string.Equals(n, "UI.pak", StringComparison.OrdinalIgnoreCase)) return UnPak.Virtual(Key + "/" + n, _ui);
                return null;
            }

            public string Sha256(string name) => _sha;

            public void Dispose() => UnPakSource.Unmount(Key);
        }

        /// Mounts the disc's track sourceId ("nat01") as the converter's track ("MxuNat01"): convert with ConvertLevel(mount.Key, ...).
        public TrackMount Mount(string sourceId, string track) => new TrackMount(this, sourceId, track);
    }
}
