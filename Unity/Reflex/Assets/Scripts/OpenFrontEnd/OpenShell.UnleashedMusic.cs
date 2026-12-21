// GAME LIBRARY  ·  MX vs ATV UNLEASHED  ·  SOUNDTRACK: the 20 songs of the player's Unleashed jukebox (data\Aud.pak, Data\Aud\Music:
// Content/UnleashedImport/UnleashedMusic.cs) on the import screens of OpenShell.UnleashedImport.cs, which calls in here:
//   scan      after the engine sounds: the songs music.pb lists and what Mods/Music/MX vs ATV Unleashed holds already (hashed: worker thread)
//   list      one row above the engine sounds ("SOUNDTRACK  ·  20 SONGS"), chosen unless every song is in the music folder already; blocked
//             (✕ and why) without the music folder, without an ffmpeg (the songs are encoded by the client's), or when a folder of that name
//             that the importer did not make is in the way. The music folder: ReflexCustomMusic.Folder (Mods/Music; -reflexMusicDir /
//             REFLEX_MUSIC_DIR for tests, so a test never writes into the production library the worktrees' Mods junction points at)
//   import    after the engine sounds (about a minute: every song decoded and encoded), then ReflexCustomMusic.Rescan() (main thread) so
//             OPTIONS > AUDIO > SOUNDTRACK (ALL SONGS, UNLEASHED SONGS ONLY) plays them from the next song on
using System;
using System.IO;
using System.Threading;
using Reflex.Port.Content;
using Reflex.Port.Content.UnleashedImport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The folder's soundtrack (null: none found, or not read), whether its row is chosen, the import's result.
        UnleashedMusicSource _unleashedMusic; bool _unleashedMusicChosen; ReflexGameMusicResult _unleashedMusicResult;
        const string UnleashedMusicLevel = "Music";

        /// The scan task (worker thread), after the engine sounds; musicFolder: MusicFolderOrNull read on the main thread.
        void UnleashedMusicScan(string dataDir, string musicFolder, CancellationToken token)
        {
            _unleashedMusic = null;
            token.ThrowIfCancellationRequested();
            try { _unleashedMusic = UnleashedMusic.Find(dataDir, musicFolder, token); }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { _unleashedMusic = null; Debug.LogWarning("[OpenReflex] Unleashed soundtrack: " + ex.Message); }
        }

        /// Why the row can't be chosen (null: it can). Main thread (the music folder and ffmpeg are looked up here).
        string UnleashedMusicBlocked
        {
            get
            {
                if (_unleashedMusic == null || _unleashedMusic.songs.Count == 0) return "No soundtrack was found (data\\" + UnleashedEngineSounds.PakName + ": " + UnleashedMusic.ListEntry + ")";
                if (!_unleashedMusic.Ok) return _unleashedMusic.problem;
                if (_unleashedMusic.status.inTheWay != null) return _unleashedMusic.status.inTheWay;
                if (MusicFolderOrNull() == null) return "The music folder (Mods/Music) was not found.";
                return FfmpegBinkSource.Relocate() == null ? UnleashedMusic.FfmpegMissing : null;
            }
        }
        bool UnleashedMusicWanted => _unleashedMusicChosen && UnleashedMusicBlocked == null;

        /// After a scan: chosen unless every song is in the music folder already.
        void UnleashedMusicPick()
        {
            Debug.Log("[OpenReflex] Unleashed soundtrack: " + (_unleashedMusic == null ? "not found" : $"{_unleashedMusic.songs.Count} songs, " + (UnleashedMusicBlocked ?? "ready")
                      + (_unleashedMusic.status.imported != null ? $" (imported: {_unleashedMusic.status.present} of {_unleashedMusic.songs.Count})" : "")));
            _unleashedMusicChosen = UnleashedMusicBlocked == null && !_unleashedMusic.Complete;
        }

        /// The list row (above the engine sounds); returns it when it can be chosen (null: not).
        VisualElement UnleashedMusicRow(VisualElement list, Action count)
        {
            if (_unleashedMusic == null || _unleashedMusic.songs.Count == 0) return null;
            var row = OuUi.Div("ou-cache-row", list);
            row.name = "ou-unleashed-music";
            var c = OuUi.Div("ou-cache-copy", row);
            var title = OuUi.Text("", "mxa-track-name ou-cache-name", c);
            string blocked = UnleashedMusicBlocked;
            var mu = _unleashedMusic; int all = mu.songs.Count;
            string state = mu.Complete ? $"IMPORTED (Mods/Music/{mu.status.imported})  ·  CHOOSE IT TO CHECK AND IMPORT IT AGAIN"
                         : mu.status.imported != null ? $"{mu.status.present} OF {all} SONGS AS IMPORTED IN Mods/Music/{mu.status.imported}  ·  CHOOSE IT TO PUT BACK THE MISSING ONES (SONGS YOU CHANGED STAY AS THEY ARE)"
                         : "READY";
            OuUi.Text(blocked ?? $"{all} SONGS ({mu.TotalSeconds / 60:0} MIN), CONVERTED ON THIS COMPUTER INTO THE MUSIC FOLDER (Mods/Music/{ReflexSongLibrary.Unleashed.folder}, ABOUT {OpenWorldCache.SizeText(mu.MusicBytes)}, A MINUTE OR SO): OPTIONS > AUDIO > SOUNDTRACK PLAYS THEM  ·  {state}",
                      blocked == null ? "ou-card-sub ou-cache-sub" : "mxa-error", c).style.whiteSpace = WhiteSpace.Normal;
            void Title() => title.text = (blocked == null ? (_unleashedMusicChosen ? "☑  " : "☐  ") : "✕  ") + $"SOUNDTRACK  ·  {all} {(all == 1 ? "SONG" : "SONGS")}";
            Title();
            if (blocked != null) return null;
            OuUi.Item(row, () => { _unleashedMusicChosen = !_unleashedMusicChosen; Title(); count(); });
            return row;
        }

        /// The import task (worker thread), after the engine sounds: the songs converted into the music folder. index: this step's place in
        /// the import's steps.
        void UnleashedMusicImport(UnleashedMusicSource src, string dataDir, string musicFolder, string ffmpeg, int index, int steps, CancellationToken token)
        {
            if (src == null) return;
            Debug.Log("[OpenReflex] Unleashed import: the soundtrack -> " + Path.Combine(musicFolder, ReflexSongLibrary.Unleashed.folder) + " (ffmpeg " + ffmpeg + ")");
            _unleashedMusicResult = UnleashedMusic.Import(src, dataDir, musicFolder, ffmpeg, ReflexAssetImport.FreeBytes, s => Debug.Log("[OpenReflex] " + s), (what, f) =>
                Interlocked.Exchange(ref _unleashedProgress, new UnleashedProgress { level = UnleashedMusicLevel, name = "MX vs ATV Unleashed soundtrack", stage = what, index = index, count = steps, track = f, overall = (index + f) / steps }), token);
            Debug.Log("[OpenReflex] Unleashed import " + _unleashedMusicResult + $" ({_unleashedMusicResult.bytes >> 20} MB, {_unleashedMusicResult.seconds:0.0} s)");
            UnleashedMusic.RefreshStatus(src, musicFolder);   // (hashes the songs: here, not on the main thread)
        }

        /// UpdateUnleashedImport when the import ended (main thread): the music folder read again; whether the soundtrack was cancelled.
        bool UnleashedMusicFinished()
        {
            var mr = _unleashedMusicResult;
            if (mr == null) return false;
            if (mr.Ok)
            {
                _unleashedMusicChosen = false;
                try { ReflexCustomMusic.Rescan(); } catch (Exception e) { Debug.LogWarning("[OpenReflex] Unleashed import, music: " + e.Message); }
            }
            return mr.state == ReflexGameMusicState.Cancelled;
        }

        /// The results' line (null: no soundtrack import ran).
        string UnleashedMusicLine()
        {
            var mr = _unleashedMusicResult; if (mr == null) return null;
            return mr.Ok ? "The Unleashed soundtrack is in your music: OPTIONS > AUDIO > SOUNDTRACK plays it." : "The soundtrack was not imported.";
        }

        /// The results' row.
        void UnleashedMusicResultRow(VisualElement list)
        {
            var mr = _unleashedMusicResult; if (mr == null) return;
            var row = OuUi.Div("ou-cache-row", list);
            row.name = "ou-unleashed-result-music";
            var c = OuUi.Div("ou-cache-copy", row);
            OuUi.Text((mr.Ok ? "✓  " : "✕  ") + "SOUNDTRACK  ·  " + (_unleashedMusic?.songs.Count ?? mr.written + mr.kept) + " SONGS", "mxa-track-name ou-cache-name", c);
            OuUi.Text(GameMusicDetail(mr, ReflexSongLibrary.SoundtrackUnleashed), mr.state == ReflexGameMusicState.Failed ? "mxa-error" : "ou-card-sub ou-cache-sub", c).style.whiteSpace = WhiteSpace.Normal;
        }
    }
}
