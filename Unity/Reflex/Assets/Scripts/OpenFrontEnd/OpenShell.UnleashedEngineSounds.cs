// GAME LIBRARY  ·  MX vs ATV UNLEASHED  ·  ENGINE SOUNDS: the four bike engine sets of the player's Unleashed (data\Aud.pak: 50, 125, 250
// two-strokes, the 450F four-stroke; Content/UnleashedImport/UnleashedEngineSounds.cs) on the import screens of OpenShell.UnleashedImport.cs,
// which calls in here:
//   scan      after the rider gear: the sets Aud.pak holds (UnleashedEngineSounds.Find) and which are installed already
//   list      one row above the rider gear ("ENGINE SOUNDS  ·  4 SETS"), chosen when a set is not installed yet; blocked (✕ and why) without
//             the Reflex game files (the sets install beside them) or when a folder of a set's name that the importer did not make is in the way
//   import    first (a second or two): every set decoded and installed into <game files>/UnleashedEngineSounds/<SET>, then
//             UnleashedEngineSets.Refresh() (main thread) so GARAGE > ENGINE SOUND lists "UNLEASHED 50" .. "UNLEASHED 450F" for every bike
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Reflex.Port.Content;
using Reflex.Port.Content.UnleashedImport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The folder's engine sets (null: none found, or not read), whether their row is chosen, the import's results.
        List<UnleashedEngineSoundSource> _unleashedSounds; bool _unleashedSoundsChosen; List<UnleashedEngineSoundResult> _unleashedSoundResults;
        const string UnleashedSoundsLevel = "EngineSounds";

        /// Where the sets install (the Reflex game files; REFLEX_UNLEASHED_SOUNDS_DIR names another UnleashedEngineSounds folder, tests: its
        /// parent), null with the reason. Main thread.
        static string UnleashedSoundsContent(out string problem)
        {
            problem = null;
            string env = Environment.GetEnvironmentVariable(UnleashedEngineSounds.TestFolderEnv);
            if (!string.IsNullOrEmpty(env))
            {
                string full = Path.GetFullPath(env).TrimEnd('/', '\\');
                if (string.Equals(Path.GetFileName(full), UnleashedEngineSounds.Folder, StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(full);
                problem = UnleashedEngineSounds.TestFolderEnv + " names " + env + ": the import installs only into a folder named " + UnleashedEngineSounds.Folder;
                return null;
            }
            string dir = ReflexInstall.Dir;
            if (string.IsNullOrEmpty(dir)) { problem = "Needs your MX vs ATV Reflex game files: the engine sounds are installed beside them"; return null; }
            return dir;
        }

        /// The scan task (worker thread), after the rider gear: the sets in Aud.pak; content: UnleashedSoundsContent read on the main thread.
        void UnleashedSoundsScan(string dataDir, string content, CancellationToken token)
        {
            _unleashedSounds = null;
            token.ThrowIfCancellationRequested();
            try
            {
                using (var pak = UnleashedEngineSounds.OpenAud(dataDir)) _unleashedSounds = UnleashedEngineSounds.Find(pak);
                foreach (var s in _unleashedSounds) s.installed = content != null && UnleashedEngineSounds.Installed(content, s);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { _unleashedSounds = null; Debug.LogWarning("[OpenReflex] Unleashed engine sounds: " + ex.Message); }
        }

        /// The sets that can be imported now (none blocked).
        List<UnleashedEngineSoundSource> UnleashedSoundsReady()
        {
            string content = UnleashedSoundsContent(out _);
            return content == null || _unleashedSounds == null ? new List<UnleashedEngineSoundSource>() : _unleashedSounds.Where(s => UnleashedEngineSounds.InstallProblem(content, s) == null).ToList();
        }
        /// Why the row can't be chosen (null: it can). Main thread.
        string UnleashedSoundsBlocked
        {
            get
            {
                if (_unleashedSounds == null || _unleashedSounds.Count == 0) return "No engine sounds were found (data\\" + UnleashedEngineSounds.PakName + ")";
                string content = UnleashedSoundsContent(out string problem);
                if (content == null) return problem;
                return UnleashedSoundsReady().Count == 0 ? _unleashedSounds.Select(s => UnleashedEngineSounds.InstallProblem(content, s)).FirstOrDefault(p => p != null) : null;
            }
        }
        bool UnleashedSoundsWanted => _unleashedSoundsChosen && UnleashedSoundsBlocked == null;

        /// After a scan: chosen when a set is not installed yet.
        void UnleashedSoundsPick() => _unleashedSoundsChosen = UnleashedSoundsBlocked == null && _unleashedSounds.Any(s => !s.installed);

        /// The list row (above the rider gear); returns it when it can be chosen (null: not).
        VisualElement UnleashedSoundsRow(VisualElement list, Action count)
        {
            if (_unleashedSounds == null || _unleashedSounds.Count == 0) return null;
            var row = OuUi.Div("ou-cache-row", list);
            row.name = "ou-unleashed-sounds";
            var c = OuUi.Div("ou-cache-copy", row);
            var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
            string blocked = UnleashedSoundsBlocked;
            var sets = _unleashedSounds; int have = sets.Count(s => s.installed);
            string state = have == 0 ? "READY" : have == sets.Count ? "INSTALLED  ·  CHOOSE IT TO IMPORT IT AGAIN (REPLACES IT)" : $"{sets.Count - have} OF {sets.Count} NEW";
            OuUi.Text(blocked ?? $"{string.Join(", ", sets.Select(s => s.name))}  ·  UNLEASHED'S OWN RECORDINGS AND ENGINE STATE MACHINE  ·  ANY VEHICLE CAN PICK ONE IN GARAGE > ENGINE SOUND  ·  {sets.Sum(s => s.sounds.Count)} RECORDINGS  ·  ABOUT {OpenWorldCache.SizeText(sets.Sum(s => s.Bytes))}  ·  {state}",
                      blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
            void Title() => title.text = (blocked == null ? (_unleashedSoundsChosen ? "☑  " : "☐  ") : "✕  ") + $"ENGINE SOUNDS  ·  {sets.Count} {(sets.Count == 1 ? "SET" : "SETS")}";
            Title();
            if (blocked != null) return null;
            OuUi.Item(row, () => { _unleashedSoundsChosen = !_unleashedSoundsChosen; Title(); count(); });
            return row;
        }

        /// The import task (worker thread), first: the chosen sets decoded and installed.
        void UnleashedSoundsImport(List<UnleashedEngineSoundSource> sets, string dataDir, string content, int steps, CancellationToken token)
        {
            if (sets == null || sets.Count == 0) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using (var pak = UnleashedEngineSounds.OpenAud(dataDir))
                _unleashedSoundResults = UnleashedEngineSounds.Import(sets, pak, content, p =>
                {
                    int at = Math.Max(0, sets.FindIndex(s => s.set == p.set));
                    float f = (at + (p.total > 0 ? p.done / (float)p.total : 1f)) / sets.Count;
                    Interlocked.Exchange(ref _unleashedProgress, new UnleashedProgress { level = UnleashedSoundsLevel, name = "MX vs ATV Unleashed engine sounds", stage = $"the {sets[at].name} engine  ·  recording {Math.Min(p.done + 1, p.total)} of {p.total}", index = 0, count = steps, track = f, overall = f / steps });
                }, token);
            foreach (var r in _unleashedSoundResults)
                Debug.Log("[OpenReflex] Unleashed engine sounds " + (r.ok ? "OK " : "FAILED ") + r.set.set + (r.ok ? $" -> {r.folder} ({r.samples} recordings, {r.bytes >> 10} KB, {r.seconds:0.0} s of sound)" : ": " + r.error) + $" in {clock.Elapsed.TotalSeconds:0.0} s");
        }

        /// UpdateUnleashedImport when the import ended (main thread): the installed sets listed again; whether one was cancelled.
        bool UnleashedSoundsFinished()
        {
            var res = _unleashedSoundResults;
            if (res == null) return false;
            if (res.Any(r => r.ok)) { UnleashedEngineSets.Refresh(); string content = UnleashedSoundsContent(out _); if (content != null && _unleashedSounds != null) foreach (var s in _unleashedSounds) s.installed = UnleashedEngineSounds.Installed(content, s); }
            if (res.All(r => r.ok)) _unleashedSoundsChosen = false;
            return res.Any(r => r.error == "Cancelled");
        }

        /// The results' line (null: no engine sound import ran).
        string UnleashedSoundsLine()
        {
            var res = _unleashedSoundResults; if (res == null) return null;
            int ok = res.Count(r => r.ok);
            return ok == res.Count ? $"{ok} Unleashed engine {(ok == 1 ? "sound" : "sounds")} installed: GARAGE > ENGINE SOUND lists {(ok == 1 ? "it" : "them")} for every bike and ATV." : $"{ok} of {res.Count} engine sounds installed.";
        }

        /// The results' row.
        void UnleashedSoundsResultRow(VisualElement list)
        {
            var res = _unleashedSoundResults; if (res == null) return;
            int ok = res.Count(r => r.ok);
            var row = OuUi.Div("ou-cache-row", list);
            row.name = "ou-unleashed-result-sounds";
            var c = OuUi.Div("ou-cache-copy", row);
            OuUi.Text((ok == res.Count ? "✓  " : "✕  ") + "ENGINE SOUNDS", "mxa-track-name ou-cache-name", c);
            OuUi.Text(string.Join(", ", res.Where(r => r.ok).Select(r => "UNLEASHED " + r.set.name)) + $"  ·  {res.Sum(r => r.samples)} RECORDINGS  ·  {OpenWorldCache.SizeText(res.Sum(r => r.bytes))}  ·  {UnleashedEngineSounds.Folder}"
                      + (ok < res.Count ? "  ·  NOT INSTALLED: " + string.Join(", ", res.Where(r => !r.ok).Select(r => r.set.name + " (" + r.error + ")")) : ""),
                      ok == res.Count ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
        }
    }
}
