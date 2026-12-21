// GAME LIBRARY  ·  MX vs ATV UNTAMED  ·  ENGINE SOUNDS: the engine sets of the player's Untamed disc (Database/EngineAudioState: the 125 and
// 250 two-strokes, the 250F and 450F four-strokes, the 450 ATV; Database/EngineAudioMix: the trophy truck, buggy, sand rail, monster
// truck, Rhino and golf cart; Content/UntamedImport/UntamedEngineSounds.cs) on the import screens of
// OpenShell.UntamedImport.cs, which calls in here:
//   scan      after the rider gear: the sets the disc holds (UntamedEngineSounds.Find) and which are installed already
//   list      one row under the rider gear ("ENGINE SOUNDS  ·  5 SETS"), chosen when a set is not installed yet; blocked (✕ and why) without
//             the Reflex game files (the sets install beside them) or when a folder of a set's name that the importer did not make is in the way
//   import    after the soundtrack (a second or two): every set's recordings written into <game files>/UntamedEngineSounds/<SET>, then
//             UntamedEngineSets.Refresh() (main thread) so GARAGE > ENGINE SOUND lists "UNTAMED 125" .. "UNTAMED ATV 450"
//             and "UNTAMED TROPHY TRUCK" .. "UNTAMED GOLF CART", every one for every vehicle
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Reflex.Port.Content;
using Reflex.Port.Content.UntamedImport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The disc's engine sets (null: none found, or not read), whether their row is chosen, the import's results.
        UntamedEngineSoundsFound _untamedSounds; bool _untamedSoundsChosen; List<UntamedEngineSoundResult> _untamedSoundResults;
        /// Whether the running import holds the engine sounds (the progress screen's title).
        bool _untamedImportSounds;
        const string UntamedSoundsLevel = "EngineSounds";

        /// Where the sets install (the Reflex game files; REFLEX_UNTAMED_SOUNDS_DIR names another UntamedEngineSounds folder, tests: its
        /// parent), null with the reason. Main thread.
        static string UntamedSoundsContent(out string problem)
        {
            problem = null;
            string env = Environment.GetEnvironmentVariable(UntamedEngineSounds.TestFolderEnv);
            if (!string.IsNullOrEmpty(env))
            {
                string full = Path.GetFullPath(env).TrimEnd('/', '\\');
                if (string.Equals(Path.GetFileName(full), UntamedEngineSounds.Folder, StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(full);
                problem = UntamedEngineSounds.TestFolderEnv + " names " + env + ": the import installs only into a folder named " + UntamedEngineSounds.Folder;
                return null;
            }
            string dir = ReflexInstall.Dir;
            if (string.IsNullOrEmpty(dir)) { problem = "Needs your MX vs ATV Reflex game files: the engine sounds are installed beside them"; return null; }
            return dir;
        }

        /// The scan task (worker thread), after the rider gear: the sets on the disc; content: UntamedSoundsContent read on the main thread.
        void UntamedSoundsScan(UntamedSources found, string content, CancellationToken token)
        {
            _untamedSounds = null;
            try
            {
                // the first Database folder of the sources that holds the engine table
                UntamedEngineSoundsFound f = null;
                foreach (var (v, dir) in found.tracks.Select(t => (t.volume, t.directory)).Distinct().ToList())
                {
                    token.ThrowIfCancellationRequested();
                    f = UntamedEngineSounds.Find(v, dir, token);
                    if (f != null) break;
                }
                if (f != null) foreach (var s in f.sets) s.installed = content != null && UntamedEngineSounds.Installed(content, s);
                _untamedSounds = f;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { _untamedSounds = null; Debug.LogWarning("[OpenReflex] Untamed engine sounds: " + ex.Message); }
        }

        /// The sets that can be imported now (none blocked).
        List<UntamedEngineSoundSource> UntamedSoundsReady()
        {
            string content = UntamedSoundsContent(out _);
            return content == null || _untamedSounds == null ? new List<UntamedEngineSoundSource>() : _untamedSounds.sets.Where(s => UntamedEngineSounds.InstallProblem(content, s) == null).ToList();
        }
        /// Why the row can't be chosen (null: it can). Main thread.
        string UntamedSoundsBlocked
        {
            get
            {
                if (_untamedSounds == null) return "No engine sounds were found (Database/" + UntamedEngineSounds.Level + ")";
                if (_untamedSounds.sets.Count == 0) return _untamedSounds.problem ?? "No engine sounds were found (Database/" + UntamedEngineSounds.Level + ")";
                string content = UntamedSoundsContent(out string problem);
                if (content == null) return problem;
                return UntamedSoundsReady().Count == 0 ? _untamedSounds.sets.Select(s => UntamedEngineSounds.InstallProblem(content, s)).FirstOrDefault(p => p != null) : null;
            }
        }
        bool UntamedSoundsWanted => _untamedSoundsChosen && UntamedSoundsBlocked == null;

        /// After a scan: chosen when a set is not installed yet.
        void UntamedSoundsPick()
        {
            Debug.Log("[OpenReflex] Untamed engine sounds: " + (_untamedSounds == null ? "not found" : $"{_untamedSounds.sets.Count} sets ({string.Join(", ", _untamedSounds.sets.Select(s => s.set + " " + s.recordings))})" + (UntamedSoundsBlocked != null ? ": " + UntamedSoundsBlocked : "")));
            _untamedSoundsChosen = UntamedSoundsBlocked == null && _untamedSounds.sets.Any(s => !s.installed);
        }

        /// The list row (under the rider gear); returns it when it can be chosen (null: not).
        VisualElement UntamedSoundsRow(VisualElement list, Action count)
        {
            if (_untamedSounds == null) return null;
            var row = OuUi.Div("ou-cache-row", list);
            row.name = "ou-untamed-sounds";
            var c = OuUi.Div("ou-cache-copy", row);
            var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
            string blocked = UntamedSoundsBlocked;
            var sets = _untamedSounds.sets; int have = sets.Count(s => s.installed);
            string state = have == 0 ? "READY" : have == sets.Count ? "INSTALLED  ·  CHOOSE IT TO IMPORT IT AGAIN (REPLACES IT)" : $"{sets.Count - have} OF {sets.Count} NEW";
            OuUi.Text(blocked ?? $"{string.Join(", ", sets.Select(s => s.name))}  ·  UNTAMED'S OWN RECORDINGS  ·  ANY VEHICLE CAN PICK ONE IN GARAGE > ENGINE SOUND  ·  {sets.Sum(s => s.recordings)} RECORDINGS  ·  ABOUT {OpenWorldCache.SizeText(sets.Sum(s => s.bytes))}  ·  {state}",
                      blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
            void Title() => title.text = (blocked == null ? (_untamedSoundsChosen ? "☑  " : "☐  ") : "✕  ") + $"ENGINE SOUNDS  ·  {sets.Count} {(sets.Count == 1 ? "SET" : "SETS")}";
            Title();
            if (blocked != null) return null;
            OuUi.Item(row, () => { _untamedSoundsChosen = !_untamedSoundsChosen; Title(); count(); });
            return row;
        }

        /// The import task (worker thread): the chosen sets' recordings read from the disc and installed. index: its step of the import.
        void UntamedSoundsImport(UntamedEngineSoundsFound found, List<UntamedEngineSoundSource> sets, string content, int index, int steps, CancellationToken token)
        {
            if (found == null || sets == null || sets.Count == 0) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _untamedSoundResults = UntamedEngineSounds.Import(found, sets, content, p =>
            {
                int at = Math.Max(0, sets.FindIndex(s => s.set == p.set));
                float f = (at + (p.total > 0 ? p.done / (float)p.total : 1f)) / sets.Count;
                Interlocked.Exchange(ref _untamedProgress, new UntamedProgress { level = UntamedSoundsLevel, name = "MX vs ATV Untamed engine sounds", stage = $"the {sets[at].name} engine  ·  recording {Math.Min(p.done + 1, p.total)} of {p.total}", index = index, count = steps, track = f, overall = (index + f) / steps });
            }, token);
            foreach (var r in _untamedSoundResults)
                Debug.Log("[OpenReflex] Untamed engine sounds " + (r.ok ? "OK " : "FAILED ") + r.set.set + (r.ok ? $" -> {r.folder} ({r.recordings} recordings, {r.bytes >> 10} KB, {r.seconds:0.0} s of sound)" : ": " + r.error) + $" in {clock.Elapsed.TotalSeconds:0.0} s");
        }

        /// UpdateUntamedImport when the import ended (main thread): the installed sets listed again; whether one was cancelled.
        bool UntamedSoundsFinished()
        {
            var res = _untamedSoundResults;
            if (res == null) return false;
            if (res.Any(r => r.ok))
            {
                try { UntamedEngineSets.Refresh(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Untamed import, engine sounds: " + e.Message); }
                string content = UntamedSoundsContent(out _);
                if (content != null && _untamedSounds != null) foreach (var s in _untamedSounds.sets) s.installed = UntamedEngineSounds.Installed(content, s);
            }
            if (res.All(r => r.ok)) _untamedSoundsChosen = false;
            return res.Any(r => r.error == "Cancelled");
        }

        /// The results' line (null: no engine sound import ran).
        string UntamedSoundsLine()
        {
            var res = _untamedSoundResults; if (res == null) return null;
            int ok = res.Count(r => r.ok);
            return ok == res.Count ? $"{ok} Untamed engine {(ok == 1 ? "sound" : "sounds")} installed: GARAGE > ENGINE SOUND lists {(ok == 1 ? "it" : "them")} for every vehicle." : $"{ok} of {res.Count} engine sounds installed.";
        }

        /// The results' row.
        void UntamedSoundsResultRow(VisualElement list)
        {
            var res = _untamedSoundResults; if (res == null) return;
            int ok = res.Count(r => r.ok);
            var row = OuUi.Div("ou-cache-row", list);
            row.name = "ou-untamed-result-sounds";
            var c = OuUi.Div("ou-cache-copy", row);
            OuUi.Text((ok == res.Count ? "✓  " : "✕  ") + "ENGINE SOUNDS", "mxa-track-name ou-cache-name", c);
            OuUi.Text(string.Join(", ", res.Where(r => r.ok).Select(r => "UNTAMED " + r.set.name)) + $"  ·  {res.Sum(r => r.recordings)} RECORDINGS  ·  {OpenWorldCache.SizeText(res.Sum(r => r.bytes))}  ·  {UntamedEngineSounds.Folder}"
                      + (ok < res.Count ? "  ·  NOT INSTALLED: " + string.Join(", ", res.Where(r => !r.ok).Select(r => r.set.name + " (" + r.error + ")")) : ""),
                      ok == res.Count ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
        }
    }
}
