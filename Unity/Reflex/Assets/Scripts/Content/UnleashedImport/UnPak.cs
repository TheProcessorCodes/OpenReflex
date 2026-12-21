// MX vs ATV Unleashed (PC, 2006) .pak archive reader: port of the reference pak.py.
// Layout (little-endian, no compression): u32 count; count x 108-byte entries { char[100] path (NUL-terminated, backslash separated,
// bytes after the NUL are garbage), u32 offset (relative to the data base), u32 size }; data base = 4 + count * 108.
// Names match as pak.py matches them: lower-cased, '/' turned into '\'. When two entries share a folded name the later one wins
// (Python's dict comprehension), and Names lists every entry in table order with the archive's own spelling.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Reflex.Port.Content.UnleashedImport
{
    public sealed class UnPak : IDisposable
    {
        public const int EntrySize = 108, NameLen = 100;

        public sealed class Entry
        {
            public string Name;
            public uint Offset, Size;
            /// A virtual archive's entry: its bytes come from here (UnPak.Virtual), not from the file.
            public Func<byte[]> Load;
        }

        readonly FileStream _f;
        readonly object _lock = new object();
        readonly List<Entry> _entries = new List<Entry>();
        readonly List<string> _names = new List<string>();
        readonly Dictionary<string, Entry> _byName = new Dictionary<string, Entry>(StringComparer.Ordinal);
        long _base;

        public string Path { get; }
        public IReadOnlyList<Entry> Entries => _entries;
        /// Every entry's path in table order, spelled as the archive spells it ("Data\Env\SX01\...").
        public IEnumerable<string> Names => _names;

        UnPak(string path, FileStream f) { Path = path; _f = f; }

        /// An archive that is no .pak file: a table of names and where their bytes come from (MX Unleashed's PS2 disc presented as
        /// the PC game's archives, MxuVolume.cs). Later entries win over earlier ones with the same folded name, as in a .pak.
        public static UnPak Virtual(string path, IEnumerable<KeyValuePair<string, Func<byte[]>>> files)
        {
            var pak = new UnPak(path, null);
            foreach (var kv in files)
            {
                var e = new Entry { Name = kv.Key, Load = kv.Value };
                pak._entries.Add(e); pak._names.Add(e.Name); pak._byName[Key(e.Name)] = e;
            }
            return pak;
        }

        public static UnPak Open(string path)
        {
            var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var pak = new UnPak(path, f);
            try { pak.ReadToc(); }
            catch { f.Dispose(); throw; }
            return pak;
        }

        void ReadToc()
        {
            var head = new byte[4];
            ReadFully(head, 0, 4);
            uint count = BitConverter.ToUInt32(head, 0);
            long tocLen = (long)count * EntrySize;
            if (tocLen > _f.Length - 4) throw new InvalidDataException("not an Unleashed .pak (table larger than the file): " + Path);
            var toc = new byte[tocLen];
            ReadFully(toc, 0, toc.Length);
            _base = 4 + tocLen;
            for (int i = 0; i < count; i++)
            {
                int o = i * EntrySize, n = 0;
                while (n < NameLen && toc[o + n] != 0) n++;
                var e = new Entry
                {
                    Name = Latin1(toc, o, n),
                    Offset = BitConverter.ToUInt32(toc, o + NameLen),
                    Size = BitConverter.ToUInt32(toc, o + NameLen + 4),
                };
                _entries.Add(e);
                _names.Add(e.Name);
                _byName[Key(e.Name)] = e;
            }
        }

        /// latin-1: one byte, one char (no dependency on the runtime's code page tables).
        internal static string Latin1(byte[] b, int offset, int count)
        {
            var sb = new StringBuilder(count);
            for (int i = 0; i < count; i++) sb.Append((char)b[offset + i]);
            return sb.ToString();
        }

        /// pak.py: name.lower().replace("/", "\\"). Names are latin-1, so the invariant lower-casing equals Python's for them
        /// (U+00B5 and U+00FF stay as they are in both).
        public static string Key(string name) => name.ToLowerInvariant().Replace('/', '\\');

        public bool Has(string name) => _byName.ContainsKey(Key(name));

        public Entry Find(string name) => _byName.TryGetValue(Key(name), out var e) ? e : null;

        /// The entry's bytes; KeyNotFoundException when the name is absent (Python: KeyError). A read past the end of the file
        /// returns the bytes that are there, as Python's f.read does.
        public byte[] Read(string name)
        {
            if (!_byName.TryGetValue(Key(name), out var e)) throw new KeyNotFoundException(name);
            return Read(e);
        }

        public byte[] Read(Entry e)
        {
            if (e.Load != null) return e.Load();
            lock (_lock)
            {
                long at = _base + e.Offset;
                long avail = Math.Max(0, Math.Min(e.Size, _f.Length - at));
                var buf = new byte[avail];
                _f.Seek(at, SeekOrigin.Begin);
                ReadFully(buf, 0, buf.Length);
                return buf;
            }
        }

        void ReadFully(byte[] buf, int off, int len)
        {
            while (len > 0)
            {
                int n = _f.Read(buf, off, len);
                if (n <= 0) throw new EndOfStreamException("truncated .pak: " + Path);
                off += n; len -= n;
            }
        }

        public void Dispose() => _f?.Dispose();
    }

    /// The two games' track ids. MX Unleashed (PS2, 2004) ids carry MxuPrefix ("MxuNat01"), because the disc's own ids (nat01, sx01 ...)
    /// are the PC game's ids for other tracks.
    public static class UnTrackId
    {
        public const string MxuPrefix = "Mxu";
        public static bool IsMxu(string track) => track != null && track.StartsWith(MxuPrefix, StringComparison.Ordinal);
        /// The id the family rules read ("SX..", "Nat..", "FS0n" ...): a PC id as it is, an MX Unleashed id without its prefix
        /// ("MxuSX01" -> "SX01"). Only for the kind of track: the per-track tables are the PC game's and must not see these.
        public static string Family(string track) => IsMxu(track) ? track.Substring(MxuPrefix.Length) : track;
        public static bool IsSupercross(string track) => Family(track).StartsWith("SX", StringComparison.Ordinal);
    }

    /// Where the converter's archives come from: a data folder's <name>.pak files, or a mounted source that is not a folder (its
    /// "folder" is the key it was mounted under: MxuVolume mounts one track of the PS2 disc as "<id>.pak" and "UI.pak").
    public static class UnPakSource
    {
        public interface IMount
        {
            /// The archives' file names ("MxuNat01.pak", "UI.pak").
            IEnumerable<string> Names { get; }
            /// A new UnPak over the named archive (the caller disposes it), or null.
            UnPak Open(string name);
            /// What stands for the archive file's SHA-256 (lower-case hex).
            string Sha256(string name);
        }

        static readonly Dictionary<string, IMount> _mounts = new Dictionary<string, IMount>(StringComparer.Ordinal);

        public static void Mount(string key, IMount m) { lock (_mounts) _mounts[key] = m; }
        public static void Unmount(string key) { lock (_mounts) _mounts.Remove(key); }
        public static IMount Find(string dataDir) { lock (_mounts) return dataDir != null && _mounts.TryGetValue(dataDir, out var m) ? m : null; }

        /// The archive <name> of a source ("Nat04.pak"); FileNotFoundException when a mounted source has none.
        public static UnPak Open(string dataDir, string name)
        {
            var m = Find(dataDir);
            if (m == null) return UnPak.Open(System.IO.Path.Combine(dataDir, name));
            return m.Open(name) ?? throw new FileNotFoundException(name, name);
        }

        /// Every archive of a source, sorted by name (sorted(glob('*.pak'))), opened.
        public static List<UnPak> OpenAll(string dataDir)
        {
            var names = new List<string>(); var paks = new List<UnPak>();
            var m = Find(dataDir);
            if (m != null) names.AddRange(m.Names);
            else
                foreach (string f in Directory.GetFiles(dataDir))
                    if (f.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) && !System.IO.Path.GetFileName(f).StartsWith(".", StringComparison.Ordinal)) names.Add(f);   // glob('*.pak')
            names.Sort((a, b) => string.CompareOrdinal(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b)));
            try { foreach (string f in names) paks.Add(m != null ? m.Open(f) : UnPak.Open(f)); }
            catch { foreach (var p in paks) p.Dispose(); throw; }
            return paks;
        }
    }
}
