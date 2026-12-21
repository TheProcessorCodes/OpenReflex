// Replacing what the game library already holds (an imported track's Tracks/<level>.rxtrack, an Untamed track's folder, an Alive level's
// files, a packed archive): an import never fails because a file of it is open.
//   the game's own   every reader that keeps library files open registers here (Releasing: RxFiles' archive handles, TrackMods' package
//                    files of a custom track) and is asked to close what it holds in or under the path first; a stream nobody closed goes
//                    with the finalisers. The core's session holds nothing between rides (it is destroyed at the end of each one) and opens
//                    its archives so that they can be deleted (fmt_rxar.c: FILE_SHARE_DELETE).
//   other programs   still held after that: Windows' Restart Manager names the processes. Another Open Reflex game (a second copy, a
//                    release build, any Unity player) is closed and the change goes on; any other program (a Unity editor, a virus scanner
//                    that does not let go, an archiver) is never touched: the error names it.
// A file held for a moment (a virus scanner on a file just written, the search indexer) is waited for first. Nothing here uses Unity.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Reflex.Port.Content
{
    public static class LibraryFiles
    {
        /// Readers that keep library files open: called with a file or folder about to be replaced, moved or deleted, they close what they
        /// hold in or under it (and forget it: the next read opens it again). Called on the importer's worker thread.
        public static event Action<string> Releasing;
        public static Action<string> Log = s => { };

        /// Asks every reader of the game to let go of path (a file, or a folder and all in it).
        public static void ReleaseOwn(string path)
        {
            var hooks = Releasing;
            if (hooks == null || string.IsNullOrEmpty(path)) return;
            foreach (Action<string> h in hooks.GetInvocationList())
            {
                try { h(path); }
                catch (Exception e) { Log("[library] releasing " + path + ": " + e.Message); }
            }
        }

        /// dest replaced by source (the same folder or volume: renames). A copy installed before is replaced in one step where the file system
        /// can (File.Replace), else deleted and the new one renamed. shown: the file as the player knows it ("Tracks/UNL_Nat01.rxtrack").
        public static void ReplaceFile(string source, string dest, string shown) => Change(shown, () =>
        {
            if (!File.Exists(dest)) { File.Move(source, dest); return; }
            try { File.Replace(source, dest, null); return; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is PlatformNotSupportedException || e is NotSupportedException)
            {
                if (!File.Exists(source)) throw;                          // (the replacement is gone: nothing to put in)
            }
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(source, dest);
        }, dest);

        /// A folder of the library moved (set aside before it is replaced).
        public static void MoveFolder(string from, string to, string shown) => Change(shown, () => Directory.Move(from, to), from);

        /// A file of the library moved (set aside before it is replaced).
        public static void MoveFile(string from, string to, string shown) => Change(shown, () => File.Move(from, to), from);

        /// A file of the library deleted (nothing when it is not there).
        public static void DeleteFile(string path, string shown) => Change(shown, () => { if (File.Exists(path)) File.Delete(path); }, path);

        /// Throws unless every file in or under path can be opened alone now (nobody else has it open), after doing what Change does.
        public static void RequireFree(string path, string shown) => Change(shown, () =>
        {
            foreach (string f in Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : new[] { path })
            {
                try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
                catch (FileNotFoundException) { }
            }
        }, path);

        /// change (a replace, move or delete of paths): run once the game let go of paths, retried while a file of them stays in use: a short
        /// wait, the game's own readers again with the finalisers, then the processes holding them (another game closed). Throws an IOException
        /// that says who holds the file when that is any other program, or when the game itself does not let go.
        public static void Change(string shown, Action change, params string[] paths)
        {
            foreach (string p in paths) ReleaseOwn(p);
            int waits = 0, closings = 0; bool finalised = false;
            while (true)
            {
                try { change(); return; }
                catch (Exception e) when (InUse(e))
                {
                    if (waits < 3) { Thread.Sleep(150 * ++waits); continue; }
                    if (!finalised)
                    {   // (a stream of the game nobody closed: its finaliser closes the handle)
                        finalised = true;
                        foreach (string p in paths) ReleaseOwn(p);
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        continue;
                    }
                    var holders = Holders(paths);
                    var games = holders.Where(h => h.game).ToList();
                    if (games.Count > 0 && closings < 2)
                    {
                        closings++;
                        foreach (var h in games) Close(h, shown);
                        waits = 1;
                        continue;
                    }
                    throw new IOException(InUseMessage(shown, holders, e), e);
                }
            }
        }

        /// A sharing violation, a lock, a folder with an open file in it (access denied): what a holder causes. Not a missing file.
        static bool InUse(Exception e) =>
            e is UnauthorizedAccessException ||
            e is IOException && !(e is FileNotFoundException) && !(e is DirectoryNotFoundException) && !(e is PathTooLongException) && !(e is DriveNotFoundException) && !(e is EndOfStreamException);

        static string InUseMessage(string shown, List<Holder> holders, Exception e)
        {
            var self = holders.Where(h => h.self).ToList();
            var others = holders.Where(h => !h.self).ToList();
            var sb = new StringBuilder(shown);
            if (others.Count > 0)
                sb.Append(" is open in ").Append(string.Join(", ", others.Select(h => h.Describe))).Append(": close ").Append(others.Count == 1 ? "it" : "them").Append(" and import again");
            else if (self.Count > 0)
                sb.Append(" is still open in this game: restart the game and import it again");
            else
                sb.Append(" can't be replaced (is another program using it?): close it and import again");
            return sb.Append(" (").Append(e.Message).Append(')').ToString();
        }

        // ------------------------------------------------------------------------------------------------ who holds it (Windows)

        public sealed class Holder
        {
            public int pid; public long started; public string app, image;
            /// This process.
            public bool self;
            /// Another Open Reflex game (closed by Change).
            public bool game;
            public string Describe => (string.IsNullOrWhiteSpace(app) ? (image != null ? Path.GetFileName(image) : "a program") : app.Trim()) + " (process " + pid + (image != null ? ", " + image : "") + ")";
        }

        /// The processes that have a file in or under paths open (Restart Manager); empty where there is none (not Windows, Wine without it).
        public static List<Holder> Holders(params string[] paths)
        {
            var result = new List<Holder>();
            if (Path.DirectorySeparatorChar != '\\') return result;
            var files = new List<string>();
            foreach (string p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) files.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Take(4096 - files.Count));
                    else if (File.Exists(p)) files.Add(Path.GetFullPath(p));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            if (files.Count == 0) return result;
            try
            {
                int me = CurrentProcessId();
                foreach (var (pid, started, app) in RestartManagerList(files.ToArray()))
                {
                    var h = new Holder { pid = pid, started = started, app = app, self = pid == me };
                    h.image = ImageOf(pid);
                    h.game = !h.self && IsGame(h.image);
                    result.Add(h);
                }
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is Win32Error)
            {
                Log("[library] which program holds " + paths.FirstOrDefault() + " is not known: " + e.Message);
            }
            return result;
        }

        /// An Open Reflex game: OpenReflex.exe / Reflex.exe, or any Unity player (UnityPlayer.dll and <name>_Data beside it). Never a Unity
        /// editor (Unity.exe).
        public static bool IsGame(string image)
        {
            if (string.IsNullOrEmpty(image)) return false;
            string name = Path.GetFileNameWithoutExtension(image), dir = Path.GetDirectoryName(image);
            if (string.Equals(name, "Unity", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(name, "OpenReflex", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Reflex", StringComparison.OrdinalIgnoreCase)) return true;
            try { return dir != null && File.Exists(Path.Combine(dir, "UnityPlayer.dll")) && Directory.Exists(Path.Combine(dir, name + "_Data")); }
            catch (Exception) { return false; }
        }

        /// Ends another game that holds a library file (the same process as the Restart Manager found: its start time is checked).
        static void Close(Holder h, string shown)
        {
            if (h.self || !h.game) return;
            IntPtr p = OpenProcess(ProcessTerminate | ProcessQueryLimited | Synchronize, false, h.pid);
            if (p == IntPtr.Zero) { Log("[library] " + h.Describe + " holds " + shown + " and can't be opened to close it (error " + Marshal.GetLastWin32Error() + ")"); return; }
            try
            {
                if (!GetProcessTimes(p, out long created, out _, out _, out _) || created != h.started) return;   // (it ended; the number is another's now)
                Log("[library] " + shown + " is open in another Open Reflex game, " + h.Describe + ": closing it");
                if (!TerminateProcess(p, 1)) { Log("[library] closing " + h.Describe + " failed (error " + Marshal.GetLastWin32Error() + ")"); return; }
                WaitForSingleObject(p, 5000);
            }
            finally { CloseHandle(p); }
        }

        static string ImageOf(int pid)
        {
            IntPtr p = OpenProcess(ProcessQueryLimited, false, pid);
            if (p == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024); int n = sb.Capacity;
                return QueryFullProcessImageNameW(p, 0, sb, ref n) ? sb.ToString(0, n) : null;
            }
            finally { CloseHandle(p); }
        }

        sealed class Win32Error : Exception { public Win32Error(string what, int code) : base(what + " failed (error " + code + ")") { } }

        static IEnumerable<(int pid, long started, string app)> RestartManagerList(string[] files)
        {
            int rc = RmStartSession(out uint session, 0, new StringBuilder(Guid.NewGuid().ToString("N"), 64));
            if (rc != 0) throw new Win32Error("RmStartSession", rc);
            var list = new List<(int, long, string)>();
            try
            {
                rc = RmRegisterResources(session, (uint)files.Length, files, 0, null, 0, null);
                if (rc != 0) throw new Win32Error("RmRegisterResources", rc);
                uint count = 0, reasons = 0;
                RmProcessInfo[] info = null;
                for (int tries = 0; tries < 4; tries++)
                {
                    rc = RmGetList(session, out uint needed, ref count, info, ref reasons);
                    if (rc == 0) break;
                    if (rc != ErrorMoreData) throw new Win32Error("RmGetList", rc);
                    info = new RmProcessInfo[needed + 2]; count = (uint)info.Length;
                }
                if (rc != 0) throw new Win32Error("RmGetList", rc);
                for (int i = 0; i < count && info != null; i++)
                {
                    var u = info[i].process;
                    list.Add((u.processId, ((long)u.startHigh << 32) | u.startLow, info[i].appName));
                }
            }
            finally { RmEndSession(session); }
            return list;
        }

        const int ErrorMoreData = 234;
        const uint ProcessTerminate = 0x0001, ProcessQueryLimited = 0x1000, Synchronize = 0x00100000;

        [StructLayout(LayoutKind.Sequential)]
        struct RmUniqueProcess { public int processId; public uint startLow, startHigh; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct RmProcessInfo
        {
            public RmUniqueProcess process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string appName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string serviceShortName;
            public int applicationType; public uint appStatus, sessionId;
            [MarshalAs(UnmanagedType.Bool)] public bool restartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int RmStartSession(out uint session, int flags, StringBuilder key);
        [DllImport("rstrtmgr.dll", ExactSpelling = true)] static extern int RmEndSession(uint session);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int RmRegisterResources(uint session, uint nFiles, string[] files, uint nApps, RmUniqueProcess[] apps, uint nServices, string[] services);
        [DllImport("rstrtmgr.dll", ExactSpelling = true)]
        static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RmProcessInfo[] info, ref uint rebootReasons);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", ExactSpelling = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)] static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll", ExactSpelling = true)] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", ExactSpelling = true)] static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll", ExactSpelling = true)] static extern int GetCurrentProcessId();
        static int CurrentProcessId() => GetCurrentProcessId();
    }
}
